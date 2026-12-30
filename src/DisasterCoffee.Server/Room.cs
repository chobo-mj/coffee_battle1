using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DisasterCoffee.Core;

namespace DisasterCoffee.Server;

public enum Phase { Lobby, Playing, Result }

/// <summary>캐릭터 종류와 옷 색. 똑같이 고른 사람이 있으면 Prop(머리 장식) 번호로 구분한다. 0은 장식 없음.</summary>
public sealed record Look(int Skin, int Color, int Prop)
{
    /// <summary>art.js의 SKINS, COLORS, PROPS 개수와 같아야 한다.</summary>
    public const int Skins = 15, Colors = 5, Props = 10;
}

public sealed class Slot
{
    public required string Id { get; init; }
    public required string Name { get; set; }
    public required string Code { get; set; }
    public bool Enabled { get; set; } = true;
    public Look Look { get; set; } = new(0, 0, 0);
    public string? Token { get; set; }
    public Client? Client { get; set; }
    /// <summary>방장에게 보이는 신호일 뿐, 직접 플레이 여부에는 영향을 주지 않는다.</summary>
    public bool Ready { get; set; }
    /// <summary>본인이 자동 플레이를 골랐다. 끄기 전에는 키를 눌러도 돌아오지 않는다.</summary>
    public bool Auto { get; set; }
    public long LastSeen { get; set; }
    public long LastMoved { get; set; }
}

/// <summary>방 하나의 모든 상태. 네트워크 스레드와 게임 루프는 gate를 잡고만 접근한다.</summary>
public sealed partial class Room(Storage storage)
{
    public const int MaxSpectators = 5;
    const string CodeAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    readonly Lock gate = new();
    readonly List<Slot> slots = [];
    readonly HashSet<Client> watchers = [];   // 관전자와 방장
    MatchConfig config = new();
    Match? match;
    object? lastResult;

    public string HostKey { get; } = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
    public string SpectatorCode { get; } = NewCode();
    /// <summary>방장 화면에 보여줄 LAN 공개 상태. 웹 서버 쪽에서 채운다.</summary>
    public Func<object> NetworkInfo { get; set; } = () => new { };

    /// <summary>테스트에서 같은 경기를 다시 만들 때만 바꾼다.</summary>
    public Func<byte[]> NewSeed { get; set; } = () => RandomNumberGenerator.GetBytes(32);

    /// <summary>동점 안내와 3초 세기를 보여준 뒤 타이머가 흐르기 시작한다.</summary>
    const int TieLeadMs = 6000;
    /// <summary>네트워크 지연 보정 한도. 이보다 이른 시각을 보내면 서버 시계 기준으로 자른다.</summary>
    const int TieLagMs = 300;

    /// <summary>
    /// 게임 루프가 이만큼(ms) 돌지 못했으면 서버가 멈췄던 것으로 본다(절전, 과부하 등).
    /// 멈춘 동안 온 입력은 깨어난 뒤 CatchUpMs 안에 모두 처리되고, VoidStallMs를 넘게 멈췄으면 그 판은 무효다.
    /// </summary>
    const int StallMs = 100, CatchUpMs = 500, VoidStallMs = 2000;

    /// <summary>도형 그리기에서 안내와 3초 세기를 보여주는 시간.</summary>
    const int DrawingLeadMs = 5000;
    /// <summary>10초에 딱 맞춰 낸 그림이 도착하기를 기다리는 시간.</summary>
    const int DrawingGraceMs = 800;
    /// <summary>마지막에 낸 사람도 자기 점수를 볼 수 있게 결과로 넘어가기 전에 머무는 시간.</summary>
    const int DrawingShowMs = 2500;

    /// <summary>경마에서 탈것을 고르는 시간과, 모두 고른 뒤 바꿀 수 있게 남겨 두는 시간.</summary>
    const int PickMs = 20000, PickedMs = 2500;
    /// <summary>막판 접전을 보여주는 속도.</summary>
    const double SlowMotion = .35;
    /// <summary>담당이 정해진 순간을 보여주는 시간.</summary>
    const int RaceShowMs = 2500;

    sealed record Match(string RoundId, IRound Game, Slot[] Slots, byte[] Seed, string Commit, MatchConfig Config, long StartedAt)
    {
        /// <summary>재난 커피일 때만 있다.</summary>
        public World? World => Game as World;
        /// <summary>도형 그리기일 때만 있다.</summary>
        public ShapeGame? Drawing => Game as ShapeGame;
        public double DrawingMs(long now) => Ms(StartedAt, now) - DrawingLeadMs;
        /// <summary>도형 그리기를 마감한 시각. 그 뒤로는 그림을 받지 않는다.</summary>
        public double? DrawingClosedMs;
        /// <summary>경마일 때만 있다.</summary>
        public RaceGame? Race => Game as RaceGame;
        public double PickLeftMs = PickMs;
        /// <summary>탈것 고르기를 마감한 시각. 여기서부터 출발 신호까지 센다.</summary>
        public long? RaceAt;
        /// <summary>출발 신호부터 지난 시간. 출발 전에는 음수다.</summary>
        public double RaceMs(long now) => Ms(RaceAt!.Value, now) - RaceGame.CountdownTicks * 1000 / Rules.Hz;
        public long RaceClock;
        /// <summary>느린 화면을 반영해 지금까지 진행했어야 하는 틱 수.</summary>
        public double RaceDue;
        public long? RaceDecidedAt;
        public int Announced;
        /// <summary>경기가 끝난 순간 AI가 맡고 있던 자리. 통계에서 본인 실력으로 치지 않는다.</summary>
        public bool[] Auto = [];
        public Scoreboard? Board;
        public TieBreak? Tie;
        public long TieAt;
        /// <summary>7초 타이머의 현재 값. 시작 전에는 음수다.</summary>
        public double TieMs(long now) => Ms(TieAt, now) - TieLeadMs;
        /// <summary>그림 마감이나 순위 확정으로 승부가 이미 끝났다. 동점이면 7초 맞추기로 다시 이어진다.</summary>
        public bool Settled => Tie == null && (DrawingClosedMs != null || RaceDecidedAt != null);
    }

    public Phase Phase { get; private set; }

    public void Load()
    {
        storage.Changed = Changed;
        var s = storage.Load();
        if (s.Config.Validate(50) == null) config = NormalizeConfig(s.Config);
        // 직접 고친 파일에 같은 사람이 두 번 있으면 결과를 만들 때 구분할 수 없다.
        foreach (var p in s.Roster.OfType<Profile>().Take(50))
            if (p.Id is { Length: > 0 } && NormalizeName(p.Name) is { } name && !Taken(name, null) && !slots.Exists(x => x.Id == p.Id))
                Add(new() { Id = p.Id, Name = name, Code = NewCode(), Enabled = p.Enabled }, p.Skin, p.Color);
    }

    void Add(Slot slot, int? skin = null, int? color = null)
    {
        // 고르지 않았으면 아무도 쓰지 않는 조합을 준다. 최대 50명이고 조합은 75가지라 늘 남는다.
        var free = Enumerable.Range(0, Look.Skins * Look.Colors).Select(n => (Skin: n % Look.Skins, Color: (n + n / Look.Skins) % Look.Colors))
            .First(x => !slots.Any(s => (s.Look.Skin, s.Look.Color) == x));
        slots.Add(slot);
        if (!Dress(slot, skin ?? -1, color ?? -1)) Dress(slot, free.Skin, free.Color);
    }

    /// <summary>모습을 바꾼다. 먼저 고른 사람은 그대로 두고, 나중에 똑같이 고른 사람에게 남는 장식을 달아 준다.</summary>
    bool Dress(Slot slot, int skin, int color)
    {
        if (skin is < 0 or >= Look.Skins || color is < 0 or >= Look.Colors) return false;
        var taken = slots.Where(s => s != slot && s.Look.Skin == skin && s.Look.Color == color).Select(s => s.Look.Prop).ToList();
        // 장식까지 다 쓰면(똑같은 모습 12명째) 가장 적게 쓴 장식을 다시 쓴다.
        slot.Look = new(skin, color, Enumerable.Range(0, Look.Props + 1).MinBy(p => taken.Count(t => t == p)));
        return true;
    }

    static string NewId() => Guid.NewGuid().ToString("N")[..12];
    static string NewCode() => RandomNumberGenerator.GetString(CodeAlphabet, 6);

    /// <summary>표시 문자 1~20자, 제어 문자 금지. 잘못된 이름이면 null. 서버의 Normalize는 InvariantGlobalization이라 아무 일도 하지 않으므로 NFC로 맞추는 일은 화면이 보내기 전에 한다.</summary>
    public static string? NormalizeName(string? raw)
    {
        if (raw is null || raw.Length > 200) return null;
        var name = raw.Trim();
        if (name.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.LineSeparator)) return null;
        return new StringInfo(name).LengthInTextElements is >= 1 and <= 20 ? name : null;
    }

    // ───────── 접속 ─────────

    /// <summary>방장 키, 코드, 재접속 토큰, 이름 중 하나로 입장한다. 여럿을 보내면 이 순서로 하나만 본다. 실패하면 오류 코드를 돌려준다.</summary>
    public string? Join(Client client, string? code, string? token, string? hostKey, string? name = null, bool auto = false)
    {
        lock (gate)
        {
            if (hostKey != null)
            {
                if (!client.ViaLoopback || !Same(hostKey, HostKey)) return "INVALID_CODE";
                client.Role = Role.Host;
                watchers.Add(client);
                client.Send(new { type = "welcome", role = "host" });
                client.Send(HostState(client));   // 경기나 결과를 그리려면 내 캐릭터부터 알아야 한다
                SendFullSync(client);
                return null;
            }
            if (code != null && Same(code, SpectatorCode))
            {
                if (watchers.Count(w => w.Role == Role.Spectator) >= MaxSpectators) return "SPECTATORS_FULL";
                client.Role = Role.Spectator;
                watchers.Add(client);
                client.Send(new { type = "welcome", role = "spectator" });
                SendFullSync(client);
                return null;
            }
            Slot? slot;
            if (code != null)
            {
                slot = slots.Find(s => Same(code, s.Code));
                if (slot == null) return "INVALID_CODE";
                if (slot.Client != null) return "SLOT_TAKEN";
                token = null;
            }
            else if (token != null)
            {
                slot = slots.Find(s => s.Token != null && Same(token, s.Token));
                if (slot == null) return "EXPIRED";
            }
            else if (name != null)
            {
                if (NormalizeName(name) is not { } n) return "BAD_NAME";
                slot = slots.Find(s => string.Equals(s.Name, n, StringComparison.OrdinalIgnoreCase));
                if (slot?.Client != null) return "NAME_TAKEN";
                // 경기 중에는 이름만으로 남의 캐릭터를 가져갈 수 없다. 본인은 토큰이나 재접속 링크로 돌아온다.
                if (series != null) return "ROOM_LOCKED";
                if (slot == null)
                {
                    if (slots.Count >= 50) return "ROOM_FULL";
                    Add(slot = new() { Id = NewId(), Name = n, Code = NewCode() });
                    Save();
                }
            }
            else return "INVALID_CODE";
            if (!slot.Enabled) return "NOT_PLAYING";
            if (slot.Client is { } old)
            {
                // 같은 토큰으로 다시 오면 새 연결만 살린다. 이유를 알려야 밀려난 화면이 다시 붙어 새 화면을 밀어내지 않는다.
                old.Send(new { type = "error", code = "REPLACED" });
                old.CloseSoon();
            }
            if (token == null) slot.Token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
            slot.Client = client;
            if (token == null) slot.Auto = auto;
            slot.LastSeen = slot.LastMoved = Stopwatch.GetTimestamp();
            client.Slot = slot;
            client.Send(new { type = "welcome", role = "player", id = slot.Id, name = slot.Name, token = slot.Token });
            SendFullSync(client);
            Changed();
            return null;
        }
    }

    static bool Same(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

    public void Leave(Client client)
    {
        lock (gate)
        {
            var watching = watchers.Remove(client);
            var playing = Release(client);
            if (!watching || playing) Changed();
        }
    }

    /// <summary>연결이 맡고 있던 자리를 비우고 AI에게 넘긴다.</summary>
    bool Release(Client client)
    {
        if (client.Slot is not { } slot || slot.Client != client) return false;
        client.Slot = null;
        slot.Client = null;
        slot.Ready = false;
        SetController(slot, Controller.Ai);
        return true;
    }

    /// <summary>방장이 방장 화면에서 직접 뛸 캐릭터를 고른다. id가 없으면 그만둔다.</summary>
    public string? HostPlay(Client client, string? id)
    {
        lock (gate)
        {
            if (id != null && client.Slot?.Id == id) return null;
            if (series != null && (client.Slot != null || id == null || !series.Hosts.Contains(id)))
                return "승부 중에는 방장 자리를 바꿀 수 없어요.";
            var slot = id == null ? null : slots.Find(s => s.Id == id && s.Enabled);
            if (id != null && slot == null) return "명단에 없는 참가자예요.";
            if (slot?.Client != null) return "이미 다른 사람이 접속한 이름이에요.";
            Release(client);
            if (slot != null)
            {
                slot.Client = client;
                slot.Token = null;
                if (series == null) slot.Auto = false;
                slot.Ready = true;
                slot.LastSeen = slot.LastMoved = Stopwatch.GetTimestamp();
                client.Slot = slot;
                if (match != null || review != null)
                {
                    // 새로고침한 방장 화면은 구경하는 사람으로 경기를 받았으므로, 이제 뛰는 사람으로 다시 보낸다.
                    client.Send(HostState(client));
                    SendFullSync(client);
                }
            }
            Changed();
            return null;
        }
    }

    // ───────── 참가자 명령 ─────────

    public void SetLook(Client client, int skin, int color)
    {
        lock (gate)
        {
            if (client.Slot is not { } s || s.Client != client || Phase == Phase.Playing) return;
            if ((s.Look.Skin, s.Look.Color) == (skin, color) || !Dress(s, skin, color)) return;
            Save();
            Changed();
        }
    }

    public void SetReady(Client client, bool ready)
    {
        lock (gate)
        {
            if (client.Slot is not { } s || s.Client != client || Phase == Phase.Playing) return;
            s.Ready = ready;
            Changed();
        }
    }

    public void Input(Client client, double x, double y, bool dash)
    {
        lock (gate)
        {
            if (client.Slot is not { } s || s.Client != client || match == null) return;
            var i = Array.IndexOf(match.Slots, s);
            if (i < 0) return;
            var now = Stopwatch.GetTimestamp();
            s.LastSeen = now;
            if (x != 0 || y != 0)
            {
                s.LastMoved = now;
                if (!s.Auto) SetController(s, Controller.Human);
            }
            match.World?.SetInput(i, x, y, dash);
        }
    }

    /// <summary>7초 맞추기에서 내 타이머를 멈춘다. 본인 화면의 값을 쓰되 서버 시계로 확인한다.</summary>
    public void StopTimer(Client client, int ms)
    {
        lock (gate)
        {
            if (client.Slot is not { Auto: false } s || s.Client != client || match is not { Tie: { } tie } m) return;
            var i = tie.IndexOf(s.Id);
            var now = Stopwatch.GetTimestamp();
            var latest = (int)m.TieMs(now);
            if (i >= 0 && tie.Stop(i, Math.Clamp(ms, latest - TieLagMs - (int)Stalled(now), latest))) Stopped(tie, i);
        }
    }

    /// <summary>도형 그리기에서 내 그림을 낸다. 점수는 서버가 매기고, 다른 사람의 점수는 결과에서 공개한다.</summary>
    public void Draw(Client client, int[] xy)
    {
        lock (gate)
        {
            if (client.Slot is not { Auto: false } s || s.Client != client || match is not { Drawing: { } drawing, Tie: null } m) return;
            var i = Array.IndexOf(m.Slots, s);
            if (i < 0 || xy.Length % 2 != 0 || xy.Length > 2 * ShapeGame.MaxPoints || m.DrawingMs(Stopwatch.GetTimestamp()) < 0 || m.DrawingClosedMs != null || xy.Any(v => v is < 0 or > ShapeGame.Size)) return;
            if (drawing.Submit(i, [.. xy.Chunk(2).Where(p => p.Length == 2).Select(p => ((double)p[0], (double)p[1]))])) Drawn(m, drawing, i);
        }
    }

    /// <summary>경마의 조작. 고르기는 시작 전에, 나머지는 달리는 동안만 통한다.</summary>
    public void RaceAct(Client client, string action, int value)
    {
        lock (gate)
        {
            if (client.Slot is not { Auto: false } s || s.Client != client || match is not { Race: { } race, Tie: null } m) return;
            var i = Array.IndexOf(m.Slots, s);
            if (i < 0) return;
            var now = Stopwatch.GetTimestamp();
            s.LastSeen = now;
            if (action == "pick")
            {
                if (m.RaceAt == null && race.Pick(i, value)) Broadcast(new { type = "picked", s.Id, ride = value });
                return;
            }
            if (m.RaceAt == null) return;
            switch (action)
            {
                case "boost": race.Start(i, Math.Clamp(value, (int)m.RaceMs(now) - TieLagMs - (int)Stalled(now), (int)m.RaceMs(now))); break;
                case "steer": race.Steer(i, value); break;
                case "use": race.Use(i); break;
                case "cheer": race.Cheer(i); break;
            }
        }
    }

    /// <summary>멈췄다는 사실만 모두에게 알리고, 기록은 본인에게만 먼저 알린다.</summary>
    void Stopped(TieBreak tie, int i)
    {
        foreach (var c in Everyone())
            c.Send(new { type = "stopped", id = tie.Ids[i], ms = c.Slot?.Id == tie.Ids[i] ? tie.StopOf(i) : null });
    }

    public void SetAuto(Client client, bool auto)
    {
        lock (gate)
        {
            if (client.Slot is not { } s || s.Client != client) return;
            s.Auto = auto;
            s.LastSeen = s.LastMoved = Stopwatch.GetTimestamp();
            SetController(s, auto ? Controller.Ai : Controller.Human);
            Changed();
        }
    }

    void SetController(Slot s, Controller c)
    {
        if (match is not { Tie: null }) return;   // 7초 맞추기 때는 이미 경기가 끝났다
        var i = Array.IndexOf(match.Slots, s);
        if (i >= 0) match.World?.SetController(i, c);
    }

    // ───────── 방장 명령 (오류가 있으면 사용자에게 보여줄 문장을 돌려준다) ─────────

    public string? AddPlayers(string text)
    {
        lock (gate)
        {
            if (series != null) return "승부 중에는 명단을 바꿀 수 없어요.";
            var errors = new List<string>();
            foreach (var line in text.Split(['\n', ',', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (NormalizeName(line) is not { } name) errors.Add("이름은 1~20자여야 해요.");
                else if (Taken(name, null)) errors.Add($"'{name}'은 이미 있어요.");
                else if (slots.Count >= 50) { errors.Add("최대 50명까지예요."); break; }
                else Add(new() { Id = NewId(), Name = name, Code = NewCode() });
            }
            RosterChanged();
            return errors.Count == 0 ? null : string.Join(" ", errors.Distinct().Take(3));
        }
    }

    bool Taken(string name, Slot? except) =>
        slots.Any(s => s != except && string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));

    public string? EditPlayer(string id, string? name, bool? enabled, bool remove, bool newCode)
    {
        lock (gate)
        {
            if (series != null) return "승부 중에는 명단을 바꿀 수 없어요.";
            if (slots.Find(s => s.Id == id) is not { } slot) return "없는 참가자예요.";
            if (name != null)
            {
                if (NormalizeName(name) is not { } n) return "이름은 1~20자여야 해요.";
                if (Taken(n, slot)) return $"'{n}'은 이미 있어요.";
                slot.Name = n;
            }
            if (enabled is { } e) slot.Enabled = e;
            if (newCode) slot.Code = NewCode();
            if (remove) slots.Remove(slot);
            if (remove || newCode || !slot.Enabled)
            {
                slot.Token = null;
                slot.Ready = false;
                if (slot.Client is { } c)
                {
                    Release(c);
                    if (c.Role != Role.Host) c.Send(new { type = "error", code = "REMOVED" });
                }
            }
            RosterChanged();
            return null;
        }
    }

    void RosterChanged()
    {
        Save();
        Changed();
    }

    void Save() => storage.Save(new(Settings.Current, config, [.. slots.Select(s => new Profile(s.Id, s.Name, s.Enabled, s.Look.Skin, s.Look.Color))]));

    static MatchConfig NormalizeConfig(MatchConfig value) =>
        value.Shape is Shape.Angle or Shape.Vsem ? value with { MoveCanvas = false } : value;

    /// <summary>보낸 항목만 바꾼다. 전체를 받으면 연달아 누른 변경이 서로를 되돌린다.</summary>
    public string? SetConfig(JsonElement change)
    {
        lock (gate)
        {
            if (Phase != Phase.Lobby) return "경기 중에는 설정을 바꿀 수 없어요.";
            var merged = JsonSerializer.SerializeToNode(config, Json.Options)!;
            foreach (var p in change.EnumerateObject()) merged[p.Name] = JsonNode.Parse(p.Value.GetRawText());
            var next = NormalizeConfig(merged.Deserialize<MatchConfig>(Json.Options)!);
            if (next.Validate(50) is { } error) return error;
            if (series != null && (config.Rounds != next.Rounds || config.PenaltyCount != next.PenaltyCount))
                return "승부 중에는 판수와 담당 인원을 바꿀 수 없어요.";
            if (next == config) return null;
            config = next;
            RosterChanged();
            return null;
        }
    }

    public string? Start()
    {
        lock (gate)
        {
            if (Phase != Phase.Lobby) return Phase == Phase.Playing ? "이미 경기 중이에요." : "대기실에서 시작해 주세요.";
            var playing = slots.Where(s => s.Enabled).ToArray();
            if (config.Validate(playing.Length) is { } error) return error;
            series ??= new(config, false, [.. playing.Where(s => s.Client?.Role == Role.Host).Select(s => s.Id)]);
            var ids = playing.Select(s => s.Id).ToArray();
            var seed = NewSeed();
            var roundId = Guid.NewGuid().ToString("N");
            IRound game = config.Game switch
            {
                GameKind.Shape => new ShapeGame(config, ids, seed),
                GameKind.Race => new RaceGame(config, ids, seed),
                _ => new World(config, ids, seed),
            };
            var now = Stopwatch.GetTimestamp();
            for (var i = 0; i < playing.Length; i++)
            {
                playing[i].LastSeen = now;
                playing[i].LastMoved = now + Stopwatch.Frequency * 3;
                if (playing[i] is { Client: not null, Auto: false }) (game as World)?.SetController(i, Controller.Human);
            }
            match = new(roundId, game, playing, seed, MatchConfig.Commit(roundId, config.Hash(ids), seed), config, now);
            Phase = Phase.Playing;
            lastResult = null;
            Publish();   // 시작 알림보다 먼저 간다
            Broadcast(RoundStart(match));
            return null;
        }
    }

    public string? Abort(string reason)
    {
        lock (gate)
        {
            if (match == null) return "진행 중인 경기가 없어요.";
            Finish(reason);
            return null;
        }
    }

    public void BackToLobby()
    {
        lock (gate)
        {
            if (review is not { Summary: true, Voting: false }) return;
            series = null;
            ToLobby();
        }
    }

    public void ClearHistory()
    {
        lock (gate)
        {
            if (series != null) return;
            storage.ClearHistory();
            Changed();
        }
    }

    // ───────── 게임 루프 ─────────

    /// <summary>전용 스레드에서 돈다. 단조 시계 기준으로 밀린 틱을 최대 3개씩 따라잡는다.</summary>
    public void Loop(CancellationToken stop)
    {
        using var pause = new Pause();
        while (!stop.IsCancellationRequested)
        {
            Tick();
            pause.Wait(4);
        }
        lock (gate)
        {
            if (match != null) Finish("서버 종료로 무효");
            // 안내를 보내고 바로 닫는다. 그냥 두면 웹 서버가 연결이 끊어지기를 3초까지 기다린다.
            foreach (var c in Everyone())
            {
                c.Send(new { type = "closed" });
                c.CloseSoon();
            }
        }
    }

    /// <summary>루프가 이번 바퀴를 시작한 시각. 이번 바퀴의 판단은 모두 이 시각으로 하므로, 도는 중에 멈춰도 다음 바퀴가 알아채고 처리한다.</summary>
    long tickedAt = Stopwatch.GetTimestamp();
    /// <summary>마지막으로 멈췄다가 깨어난 시각과 그때 멈췄던 시간(ms)</summary>
    long wokeAt;
    double sleptMs;

    static double Ms(long from, long to) => Stopwatch.GetElapsedTime(from, to).TotalMilliseconds;

    /// <summary>
    /// 서버가 멈췄다가 막 깨어났으면 멈췄던 시간(ms), 아니면 0. 그동안 온 입력은 아직 처리되지 않았을 수 있고,
    /// 늦어진 것이 참가자 탓이 아니므로 그만큼 더 기다리거나 더 이른 시각을 믿어 준다.
    /// </summary>
    double Stalled(long now) => Ms(tickedAt, now) is > StallMs and var asleep ? asleep : Ms(wokeAt, now) < CatchUpMs ? sleptMs : 0;

    void Tick()
    {
        lock (gate)
        {
            var now = Stopwatch.GetTimestamp();
            var (gap, before) = (Ms(tickedAt, now), tickedAt);
            tickedAt = now;
            if (gap > StallMs)
            {
                (wokeAt, sleptMs) = (now, gap);
                // 신호를 읽지 못한 것은 서버이므로, 멈춘 시간을 참가자가 조용했던 시간으로 세지 않는다.
                long Later(long seen) => Math.Max(seen, Math.Min(now, seen + now - before));
                foreach (var s in slots) (s.LastSeen, s.LastMoved) = (Later(s.LastSeen), Later(s.LastMoved));
            }
            if (review is { } r) AdvanceReview(r, now);
            if (changed && Ms(publishedAt, now) >= PublishMs) Publish();
            if (match is not { } m) return;
            // 경기 전부터 멈춰 있던 시간은 빼고 본다.
            if (!m.Settled && Math.Min(gap, Ms(m.StartedAt, now)) > VoidStallMs)
            {
                Finish("서버 지연으로 무효");
                return;
            }
            if (m.Tie != null)
            {
                TieTick(m, m.Tie);
                return;
            }
            if (m.Drawing != null)
            {
                DrawingTick(m, m.Drawing);
                return;
            }
            if (m.Race != null)
            {
                RaceTick(m, m.Race);
                return;
            }
            var world = m.World!;
            var due = (int)(Stopwatch.GetElapsedTime(m.StartedAt, now).TotalSeconds * Rules.Hz);
            if (due - world.Tick > 2 * Rules.Hz)
            {
                Finish("서버 지연으로 무효");
                return;
            }
            var steps = Math.Min(3, due - world.Tick);
            if (steps <= 0) return;
            CheckConnections(m, world);
            for (var i = 0; i < steps && !world.Finished; i++) world.Step();

            var fresh = world.Visible.Where(h => h.Id > m.Announced).ToArray();
            if (fresh.Length > 0)
            {
                m.Announced = fresh.Max(h => h.Id);
                Broadcast(new { type = "hazards", list = fresh });
            }
            var data = Snapshot(world);
            foreach (var c in Everyone()) c.SendSnapshot(data);
            if (world.Finished) FinishOrTie(m);
        }
    }

    void FinishOrTie(Match m)
    {
        // 7초 맞추기 동안에는 동점자만 신호를 보내므로 그 전에 적어 둔다.
        m.Auto = [.. m.Slots.Select((s, i) => Away(s, tickedAt) || m.World?.Actors[i].Controller == Controller.Ai)];
        m.Board = new(m.Config.Game, m.Game, series!.Completed.LastOrDefault().Scores);
        var tied = series.Completed.Count + 1 == m.Config.Rounds ? Standings.Tie(m.Board, m.Config.PenaltyCount).Ids : [];
        if (tied.Count == 0)
        {
            Finish(null);
            return;
        }
        m.Tie = new(tied, m.Seed, m.Config.Ai);
        m.TieAt = Stopwatch.GetTimestamp();
        foreach (var s in m.Slots) s.LastSeen = m.TieAt;
        foreach (var c in Everyone()) c.Send(TieState(m, m.Tie, c));
    }

    /// <summary>끊겼거나 자동 플레이라서 AI가 대신해야 하는 자리인가 (7초 맞추기, 도형 그리기, 경마)</summary>
    static bool Away(Slot s, long now) => s.Client == null || s.Auto || Ms(s.LastSeen, now) > 3000;

    /// <summary>냈다는 사실만 모두에게 알리고, 점수는 본인에게만 먼저 알린다.</summary>
    void Drawn(Match m, ShapeGame drawing, int i)
    {
        foreach (var c in Everyone()) c.Send(DrawnBy(m, drawing, i, c));
    }

    static object DrawnBy(Match m, ShapeGame drawing, int i, Client c) => c.Slot == m.Slots[i]
        ? new { type = "drawn", m.Slots[i].Id, score = drawing.ScoreOf(i), angle = drawing.AngleOf(i),
            lengthNm = drawing.LengthNmOf(i), stroke = drawing.Vsem != null ? drawing.StrokeOf(i) : null }
        : new { type = "drawn", m.Slots[i].Id };

    void DrawingTick(Match m, ShapeGame drawing)
    {
        var ms = m.DrawingMs(tickedAt);
        if (m.DrawingClosedMs is { } closed)
        {
            if (ms > closed + DrawingShowMs) FinishOrTie(m);
            return;
        }
        for (var i = 0; i < m.Slots.Length; i++)
            if (Away(m.Slots[i], tickedAt) && drawing.AiStep(i, ms)) Drawn(m, drawing, i);
        if (drawing.AllDrawn || ms - Stalled(tickedAt) > ShapeGame.DrawMs + DrawingGraceMs) m.DrawingClosedMs = ms;
    }

    void RaceTick(Match m, RaceGame race)
    {
        var now = tickedAt;
        if (m.RaceAt == null)
        {
            var ms = Ms(m.StartedAt, now);
            // 사람이 모두 골랐으면 더 기다리지 않는다.
            if (!m.Slots.Where((s, i) => !Away(s, now) && race.Racers[i].Ride < 0).Any()) m.PickLeftMs = Math.Min(m.PickLeftMs, ms + PickedMs);
            if (ms - Stalled(now) < m.PickLeftMs) return;
            race.ClosePicks();
            m.RaceAt = m.RaceClock = now;
            Broadcast(new { type = "rides", rides = race.Racers.Select(r => r.Ride), startIn = (int)-m.RaceMs(Stopwatch.GetTimestamp()) });
            return;
        }
        if (m.RaceDecidedAt is { } decided)
        {
            if (Ms(decided, now) > RaceShowMs) FinishOrTie(m);
            return;
        }
        m.RaceDue += Stopwatch.GetElapsedTime(m.RaceClock, now).TotalSeconds * Rules.Hz * (race.Slow ? SlowMotion : 1);
        m.RaceClock = now;
        var behind = m.RaceDue - (race.Tick + RaceGame.CountdownTicks);
        if (behind > 2 * Rules.Hz)
        {
            Finish("서버 지연으로 무효");
            return;
        }
        var steps = Math.Min(3, (int)behind);
        if (steps <= 0) return;
        for (var n = 0; n < steps; n++)
        {
            for (var i = 0; i < m.Slots.Length; i++)
                if (Away(m.Slots[i], now)) race.AiStep(i);
            race.Step();
        }
        var events = race.TakeEvents();
        if (events.Count > 0) Broadcast(new { type = "race", list = events });
        var data = RaceSnapshot(race, [.. m.Slots.Select(s => Away(s, now))]);
        foreach (var c in Everyone()) c.SendSnapshot(data);
        if (race.Decided) m.RaceDecidedAt = now;
    }

    void TieTick(Match m, TieBreak tie)
    {
        var (ms, stalled) = (m.TieMs(tickedAt), Stalled(tickedAt));
        for (var i = 0; i < tie.Ids.Count; i++)
        {
            var s = Array.Find(m.Slots, s => s.Id == tie.Ids[i])!;
            if (Away(s, tickedAt) && tie.AiStep(i, ms, stalled)) Stopped(tie, i);
        }
        // 제한 시간 직전에 누른 값이 지연 때문에 버려지지 않게 조금 더 기다린다.
        if (tie.Finished(ms - TieLagMs - stalled)) Finish(null);
    }

    void CheckConnections(Match m, World world)
    {
        for (var i = 0; i < m.Slots.Length; i++)
        {
            var s = m.Slots[i];
            if (world.Actors[i].Controller != Controller.Human) continue;
            var silent = Stopwatch.GetElapsedTime(s.LastSeen, tickedAt).TotalSeconds;
            var idle = Stopwatch.GetElapsedTime(s.LastMoved, tickedAt).TotalSeconds;
            if (silent > 1 || idle > 5) world.SetController(i, Controller.Ai);
            else if (silent > .3) world.SetInput(i, 0, 0, false);
        }
    }

    /// <summary>void 이유가 있으면 당첨자 없이 끝낸다. 결과는 여기서 딱 한 번 만들어진다.</summary>
    void Finish(string? voidReason)
    {
        var m = match!;
        match = null;
        var names = m.Slots.ToDictionary(s => s.Id, s => s.Name);
        var seed = Convert.ToHexStringLower(m.Seed);
        var active = series!;
        var round = active.Completed.Count + 1;
        var final = round == m.Config.Rounds;
        IReadOnlyList<RankEntry> ranking = [];
        if (voidReason == null)
        {
            var board = m.Board!;
            active.Completed.Add((m.Config.Game, board));
            var details = m.Game.Ranking().ToDictionary(x => x.Id);
            ranking = [.. Standings.Order(board, m.Config.PenaltyCount, new(m.Seed, "tie"), m.Tie)
                .Select(x => details[x.Id] with { Penalty = final && x.Penalty, Tied = final && x.Tied })];
            review = new(m.RoundId, ranking[0].Id, Stopwatch.GetTimestamp());
        }
        else if (active.Completed.Count == 0 && !active.Rematch) series = null;

        int? StopOf(RankEntry r) => r.Tied ? m.Tie?.StopOf(m.Tie.IndexOf(r.Id)) : null;
        int IndexOf(RankEntry r) => Array.FindIndex(m.Slots, s => s.Id == r.Id);
        var rows = ranking.Select(r => new HistoryRow(names[r.Id], r.Damage, r.Penalty, r.Tied, r.Handovers, StopOf(r),
            m.Board!.Get(r.Id).Score, m.Auto[IndexOf(r)], m.Board.Get(r.Id).Total)).ToList();
        storage.Add(new(m.RoundId, DateTime.UtcNow, voidReason ?? "완료", m.Config, m.Commit, seed, rows, round, active.Rematch));
        Phase = voidReason == null ? Phase.Result : Phase.Lobby;
        object result = new
        {
            type = "result",
            roundId = m.RoundId,
            voidReason,
            seed,
            commit = m.Commit,
            configHash = m.Config.Hash(m.Slots.Select(s => s.Id)),
            game = m.Config.Game, round, m.Config.Rounds, active.Rematch,
            games = active.Completed.Select(x => x.Game).ToArray(),
            vsem = m.Drawing?.Vsem,
            target = m.Drawing is { } d && m.Config.Shape == Shape.Angle ? d.Target : (int?)null,
            ranking = ranking.Select(r => new
            {
                r.Id, name = names[r.Id], m.Slots[IndexOf(r)].Look,
                r.Damage, r.Penalty, r.Tied, r.Causes, r.Handovers, stopMs = StopOf(r),
                ride = m.Race is { } race ? Vehicle.All[race.Racers[IndexOf(r)].Ride] is var v ? new { v.Key, v.Name } : null : null, timeMs = m.Race?.TimeOf(IndexOf(r)),
                score = m.Board!.Get(r.Id).Score, total = m.Board.Get(r.Id).Total,
                scores = active.Completed.Select(x => x.Scores.Get(r.Id).Score).ToArray(),
                lengthNm = m.Drawing?.LengthNmOf(IndexOf(r)),
                stroke = m.Drawing?.StrokeOf(IndexOf(r)), ideal = m.Drawing?.IdealOf(IndexOf(r)), angle = m.Drawing?.AngleOf(IndexOf(r)),
            }).ToArray(),
        };
        if (voidReason == null) lastResult = result;
        Broadcast(result);
        if (review != null) Broadcast(ReviewState(review));
        Changed();
    }

    /// <summary>
    /// 이진 스냅샷: [1][tick u16][n u8] 뒤에 참가자당 9바이트
    /// [x*10 u16][y*10 u16][상태 비트][hp][피격 횟수][대시 대기 틱][부활 남은 틱].
    /// </summary>
    public static byte[] Snapshot(World w)
    {
        var data = new byte[4 + w.Actors.Length * 9];
        data[0] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(1), (ushort)w.Tick);
        data[3] = (byte)w.Actors.Length;
        var o = 4;
        foreach (var a in w.Actors)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(o), (ushort)Math.Round(a.X * 10));
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(o + 2), (ushort)Math.Round(a.Y * 10));
            data[o + 4] = (byte)((a.Alive ? 1 : 0) | (a.Controller == Controller.Ai ? 2 : 0) | (w.Tick < a.InvulnerableUntil ? 4 : 0)
                | (w.Tick < a.DashUntil ? 8 : 0) | (w.Tick < a.PhaseUntil ? 16 : 0));
            data[o + 5] = (byte)a.Hp;
            data[o + 6] = (byte)Math.Min(255, a.Damage);
            data[o + 7] = (byte)Math.Clamp(a.DashReady - w.Tick, 0, 255);
            data[o + 8] = (byte)Math.Clamp(a.RespawnAt - w.Tick, 0, 255);
            o += 9;
        }
        return data;
    }

    /// <summary>
    /// 경마 이진 스냅샷: [2][tick i16][n u8][느린 화면 1, 확정 2][결승선*10 u16] 뒤에 참가자당 8바이트
    /// [x*20 u16][길*50 u8][겪는 일 u8][돌발 행동 번호 u8][상태 비트][아이템 | 개수*16][등수].
    /// </summary>
    public static byte[] RaceSnapshot(RaceGame g, bool[] ai)
    {
        var data = new byte[7 + g.Racers.Length * 8];
        data[0] = 2;
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(1), (short)g.Tick);
        data[3] = (byte)g.Racers.Length;
        data[4] = (byte)((g.Slow ? 1 : 0) | (g.Decided ? 2 : 0));
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(5), (ushort)Math.Round(g.Finish * 10));
        for (var i = 0; i < g.Racers.Length; i++)
        {
            var (r, o) = (g.Racers[i], 7 + i * 8);
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(o), (ushort)Math.Round(r.X * 20));
            data[o + 2] = (byte)Math.Round(r.Y * 50);
            data[o + 3] = (byte)r.Fate;
            data[o + 4] = (byte)Math.Max(0, r.Antic);
            data[o + 5] = (byte)((g.Tick < r.BoostUntil ? 1 : 0) | (r.Shield ? 2 : 0) | (g.Tick < r.FogUntil ? 4 : 0) | (g.Tick < r.FlyUntil ? 8 : 0)
                | (r.Cheered ? 16 : 0) | (g.Tick < r.SafeUntil ? 32 : 0) | (ai[i] ? 64 : 0));
            data[o + 6] = (byte)((int)r.Item | r.ItemCount << 4);
            data[o + 7] = (byte)r.Place;
        }
        return data;
    }

    // ───────── 알림 ─────────

    IEnumerable<Client> Everyone() => slots.Where(s => s.Client != null).Select(s => s.Client!).Union(watchers);

    void Broadcast(object message)
    {
        foreach (var c in Everyone()) c.Send(message);
    }

    static object RoundStart(Match m) => m.Race is { } race ? new
    {
        type = "start",
        roundId = m.RoundId,
        commit = m.Commit,
        config = m.Config,
        pickIn = (int)(m.PickLeftMs - Ms(m.StartedAt, Stopwatch.GetTimestamp())),
        startIn = m.RaceAt == null ? (int?)null : (int)-m.RaceMs(Stopwatch.GetTimestamp()),
        vehicles = Vehicle.All.Select(v => new { v.Key, v.Name, v.About, stats = new[] { v.Speed, v.Accel, v.Stability, v.Boost, v.Luck, v.Quirk }, antics = v.Antics.Select(a => a.Text) }),
        lanes = RaceGame.Lanes,
        finish = race.Finish,
        race.Boxes, race.Cones, race.Ices,
        actors = m.Slots.Select((s, i) => new { s.Id, s.Name, s.Look, ride = race.Racers[i].Ride }),
    } : m.Drawing is { } drawing ? (object)new
    {
        type = "start",
        roundId = m.RoundId,
        commit = m.Commit,
        config = m.Config,
        startIn = (int)-m.DrawingMs(Stopwatch.GetTimestamp()),
        drawMs = ShapeGame.DrawMs,
        minLength = drawing.MinLength,
        drawing.Vsem,
        target = drawing.Target,
        phase = drawing.Phase,
        actors = m.Slots.Select((s, i) => new { s.Id, s.Name, s.Look, drawn = drawing.Drawn(i) }),
    } : (object)new
    {
        type = "start",
        roundId = m.RoundId,
        commit = m.Commit,
        config = m.Config,
        w = m.World!.W,
        h = m.World.H,
        startTick = Rules.CountdownTicks,
        endTick = m.World.EndTick,
        actors = m.Slots.Select(s => new { s.Id, s.Name, s.Look }),
    };

    static object TieState(Match m, TieBreak tie, Client client) => new
    {
        type = "tiebreak",
        startIn = (int)-m.TieMs(Stopwatch.GetTimestamp()),
        target = TieBreak.TargetMs,
        limit = TieBreak.LimitMs,
        ignore = TieBreak.IgnoreMs,
        penalty = Standings.Tie(m.Board!, m.Config.PenaltyCount).Seats,
        players = tie.Ids.Select((id, i) => new { id, stopped = tie.StopOf(i) != null, ms = client.Slot?.Id == id ? tie.StopOf(i) : null }),
    };

    void SendFullSync(Client client)
    {
        client.Send(LobbyState());
        if (match is { } m)
        {
            client.Send(RoundStart(m));
            if (m.Drawing is { } d && Array.IndexOf(m.Slots, client.Slot) is >= 0 and var i && d.Drawn(i)) client.Send(DrawnBy(m, d, i, client));
            if (m.World != null) client.Send(new { type = "hazards", list = m.World.Visible });
            if (m.Tie != null) client.Send(TieState(m, m.Tie, client));
        }
        else if (lastResult != null && review != null)
        {
            client.Send(lastResult);
            client.Send(ReviewState(review));
        }
    }

    object LobbyState() => new
    {
        type = "lobby",
        phase = Phase,
        series = SeriesState(),
        config,
        slots = slots.Where(s => s.Enabled).Select(s => new { s.Id, s.Name, s.Look, connected = s.Client != null, s.Ready, s.Auto }),
    };

    object HostState(Client host) => new
    {
        type = "host",
        me = host.Slot?.Id,
        phase = Phase,
        series = SeriesState(),
        config,
        slots = slots.Select(s => new { s.Id, s.Name, s.Look, s.Code, s.Enabled, connected = s.Client != null, s.Ready, s.Auto, rtt = s.Client?.Rtt ?? -1 }),
        spectatorCode = SpectatorCode,
        spectators = watchers.Count(w => w.Role == Role.Spectator),
        network = NetworkInfo(),
        warning = storage.Warning,
        history = storage.History.Take(50),
        stats = Stats.From(storage.History),
    };

    const int PublishMs = 50;
    bool changed;
    long publishedAt;

    /// <summary>바뀐 상태는 모아서 보낸다. 50명이 한꺼번에 들어올 때 매번 보내면 전송이 밀려 2초 제한에 걸린 연결이 끊긴다.</summary>
    public void Changed()
    {
        lock (gate) changed = true;
    }

    void Publish()
    {
        lock (gate)
        {
            (changed, publishedAt) = (false, Stopwatch.GetTimestamp());
            Broadcast(LobbyState());
            if (review != null) Broadcast(ReviewState(review));
            foreach (var w in watchers)
                if (w.Role == Role.Host) w.Send(HostState(w));
        }
    }
}
