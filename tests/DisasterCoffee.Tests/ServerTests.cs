using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using DisasterCoffee.Core;
using DisasterCoffee.Server;

// 서버 테스트는 실제 시간에 맞춰 신호를 보내므로 CPU를 많이 쓰는 Core 테스트와 동시에 돌리지 않는다.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace DisasterCoffee.Tests;

/// <summary>실제 Kestrel과 실제 웹소켓으로 확인한다.</summary>
public sealed class ServerTests : IAsyncLifetime
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "dc-" + Guid.NewGuid().ToString("N"));
    readonly int port = FreePort();
    readonly CancellationTokenSource stop = new();
    Storage storage = null!;
    Room room = null!;
    WebServer server = null!;
    Thread loop = null!;

    static int FreePort()
    {
        using var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        return ((IPEndPoint)l.LocalEndpoint).Port;
    }

    public async Task InitializeAsync()
    {
        room = new Room(storage = new Storage(dir));
        room.Load();
        server = new WebServer(room, port, null, null);
        await server.StartLocal();
        loop = new Thread(() => room.Loop(stop.Token));
        loop.Start();
    }

    public async Task DisposeAsync()
    {
        stop.Cancel();
        loop.Join();
        await server.Stop();
        storage.Dispose();
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
    }

    sealed class Bot(ClientWebSocket ws) : IDisposable
    {
        public byte[]? Snapshot;
        public async Task Send(object m) => await ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(m), WebSocketMessageType.Text, true, default);
        public async Task Raw(string s) => await ws.SendAsync(Encoding.UTF8.GetBytes(s), WebSocketMessageType.Text, true, default);

        /// <summary>조건에 맞는 JSON 메시지를 기다린다. 연결이 닫히면 null.</summary>
        public async Task<JsonElement?> Wait(string type, Func<JsonElement, bool>? match = null, int ms = 5000)
        {
            using var limit = new CancellationTokenSource(ms);
            var buffer = new byte[256 * 1024];
            while (true)
            {
                var n = 0;
                WebSocketReceiveResult r;
                try
                {
                    do { r = await ws.ReceiveAsync(new ArraySegment<byte>(buffer, n, buffer.Length - n), limit.Token); n += r.Count; } while (!r.EndOfMessage);
                }
                catch (WebSocketException) { return null; }
                if (r.MessageType == WebSocketMessageType.Close) return null;
                if (r.MessageType == WebSocketMessageType.Binary) { Snapshot = buffer[..n]; if (type == "snapshot") return default(JsonElement); continue; }
                var m = JsonDocument.Parse(buffer.AsMemory(0, n)).RootElement.Clone();
                if (m.GetProperty("type").GetString() == type && (match == null || match(m))) return m;
            }
        }
        /// <summary>서버가 강제로 끊지 않고 닫기 인사를 보냈는가</summary>
        public WebSocketCloseStatus? Closed => ws.CloseStatus;
        public void Dispose() => ws.Dispose();
    }

    async Task<Bot> Open(string? origin = null)
    {
        var ws = new ClientWebSocket();
        ws.Options.SetRequestHeader("Origin", origin ?? $"http://127.0.0.1:{port}");
        await ws.ConnectAsync(new($"ws://127.0.0.1:{port}/ws"), default);
        return new(ws);
    }

    async Task<Bot> Hello(object hello)
    {
        var b = await Open();
        await b.Send(hello);
        return b;
    }
    Task<Bot> Join(string code) => Hello(new { type = "hello", v = 1, code });
    Task<Bot> Host() => Hello(new { type = "hello", v = 1, hostKey = room.HostKey });

    async Task<(Bot Host, string[] Codes, string[] Ids)> Roster(int n)
    {
        var h = await Host();
        await h.Send(new { type = "add", names = string.Join("\n", Enumerable.Range(1, n).Select(i => $"Unit{i:00}")) });
        var s = (await h.Wait("host", m => m.GetProperty("slots").GetArrayLength() == n))!.Value.GetProperty("slots");
        return (h, [.. s.EnumerateArray().Select(x => x.GetProperty("code").GetString()!)], [.. s.EnumerateArray().Select(x => x.GetProperty("id").GetString()!)]);
    }
    static string Error(JsonElement? m) => m!.Value.GetProperty("code").GetString()!;
    HistoryEntry Saved()
    {
        Assert.True(storage.Flush());
        using var s = new Storage(dir);
        s.Load();
        return Assert.Single(s.History);
    }

    /// <summary>게임 루프를 한 번 세운다. 절전이나 과부하로 서버가 멈춘 것과 같다.</summary>
    Task Stall(Bot host, int ms)
    {
        room.NetworkInfo = () => { Thread.Sleep(Interlocked.Exchange(ref ms, 0)); return new { }; };
        return host.Send(new { type = "refresh" });
    }

    /// <summary>화면 앞에 있는 참가자처럼 신호를 계속 보낸다.</summary>
    static async Task Beat(int ms, params Bot[] bots)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < ms) { foreach (var x in bots) await x.Send(new { type = "input", x = 0, y = 0, dash = false }); await Task.Delay(Math.Clamp((int)(ms - clock.ElapsedMilliseconds), 1, 100)); }
    }
    static object Circle(int r) => new { type = "draw", points = Enumerable.Range(0, 60).SelectMany(i => new[] { (int)(500 + r * Math.Cos(i * Math.Tau / 59)), (int)(500 + r * Math.Sin(i * Math.Tau / 59)) }) };

    /// <summary>세 사람이 들어온 도형 그리기를 시작해 그릴 수 있을 때까지 간다.</summary>
    async Task<(Bot Host, Bot[] Bots, string[] Ids)> Drawing()
    {
        var (h, codes, ids) = await Roster(3);
        await h.Send(new { type = "config", config = new { game = "Shape" } });
        await h.Wait("host", m => m.GetProperty("config").GetProperty("game").GetString() == "Shape");
        var bots = new Bot[3];
        for (var i = 0; i < 3; i++) await (bots[i] = await Join(codes[i])).Wait("welcome");
        await h.Send(new { type = "start" });
        await Beat((await bots[0].Wait("start"))!.Value.GetProperty("startIn").GetInt32() + 300, bots);
        return (h, bots, ids);
    }

    [Theory]
    [InlineData(true), InlineData(false)]
    public async Task Gallery_majority_and_rematch_are_server_owned(bool accept)
    {
        var (h, bots, ids) = await Drawing();
        async Task<string> Complete()
        {
            await bots[0].Send(Circle(30));
            await bots[1].Send(Circle(220));
            await bots[2].Send(Circle(250));
            var result = (await h.Wait("result"))!.Value;
            Assert.Equal(ids[0], result.GetProperty("ranking")[0].GetProperty("id").GetString());
            return result.GetProperty("roundId").GetString()!;
        }
        var roundId = await Complete();
        Task Act(int i, string action) => bots[i].Send(new { type = "review", roundId, action });
        await Act(1, "extend");
        await Act(2, "extend");
        var extended = (await h.Wait("review", m => m.GetProperty("extended").GetBoolean()))!.Value;
        Assert.InRange(extended.GetProperty("remaining").GetInt32(), 35000, 40000);
        Assert.NotNull(room.Start());
        await Act(0, "skip");
        await Act(1, "skip");
        await h.Wait("review", m => m.GetProperty("skips").GetArrayLength() == 2);
        await Act(2, "skip");
        await h.Wait("review", m => m.GetProperty("summary").GetBoolean());
        await Act(1, "plead");
        await Act(0, "plead");
        var vote = (await h.Wait("review", m => m.GetProperty("voting").GetBoolean()))!.Value;
        Assert.Equal(2, vote.GetProperty("needed").GetInt32());
        room.BackToLobby();
        Assert.Equal(Phase.Result, room.Phase);
        await Act(0, "yes");
        await Act(1, "yes");
        await Act(1, "yes");
        await h.Wait("review", m => m.GetProperty("yes").GetInt32() == 1);
        await Act(2, accept ? "yes" : "no");
        if (accept)
        {
            var next = (await h.Wait("start"))!.Value;
            Assert.NotEqual(roundId, next.GetProperty("roundId").GetString());
            await Beat(next.GetProperty("startIn").GetInt32() + 200, bots);
            roundId = await Complete();
            for (var i = 0; i < 3; i++) await Act(i, "skip");
            var summary = (await h.Wait("review", m => m.GetProperty("summary").GetBoolean()))!.Value;
            Assert.False(summary.GetProperty("canPlead").GetBoolean());
            await Act(0, "plead");
        }
        else await h.Wait("review", m => m.GetProperty("rejected").GetBoolean());
        Assert.True(storage.Flush());
        using var reopened = new Storage(dir);
        reopened.Load();
        var player = Stats.From(reopened.History).Single(p => p.Name == "Unit01");
        Assert.Equal(1, player.Kneels);
        Assert.Equal(1, player.Coffees);
        Assert.Equal(accept ? 2 : 1, player.Scores[(int)GameKind.Shape]!.Count);
        Assert.Equal(accept, reopened.History.Last().Replaced);
    }

    [Fact]
    public async Task Three_rounds_lock_roster_and_only_last_awards_coffee()
    {
        var (h, codes, ids) = await Roster(2);
        using var a = await Join(codes[0]);
        using var b = await Join(codes[1]);
        await a.Wait("welcome");
        await b.Wait("welcome");
        await h.Send(new { type = "config", config = new { game = "Shape", rounds = 3 } });
        for (var i = 1; i <= 3; i++)
        {
            await h.Send(new { type = "start" });
            await Beat((await h.Wait("start"))!.Value.GetProperty("startIn").GetInt32() + 200, a, b);
            await a.Send(Circle(i == 3 ? 200 : 30));
            await b.Send(Circle(i == 3 ? 30 : 200));
            var result = (await h.Wait("result"))!.Value;
            var rows = result.GetProperty("ranking").EnumerateArray().ToArray();
            Assert.Equal(i == 3 ? 1 : 0, rows.Count(x => x.GetProperty("penalty").GetBoolean()));
            Assert.Equal(ids[0], rows[0].GetProperty("id").GetString());
            Assert.All(rows, x => Assert.Equal(x.GetProperty("total").GetInt32(), x.GetProperty("scores").EnumerateArray().Sum(v => v.GetInt32())));
            var roundId = result.GetProperty("roundId").GetString();
            foreach (var bot in new[] { a, b }) await bot.Send(new { type = "review", roundId, action = "skip" });
            if (i == 3) break;
            await h.Wait("lobby", m => m.GetProperty("phase").GetString() == "Lobby");
            Assert.NotNull(room.AddPlayers("Other"));
            Assert.NotNull(room.SetConfig(JsonSerializer.SerializeToElement(new { rounds = 1 })));
            Assert.Null(room.SetConfig(JsonSerializer.SerializeToElement(new { game = "Race" })));
            Assert.Null(room.SetConfig(JsonSerializer.SerializeToElement(new { game = "Shape" })));
        }
        Assert.Equal(3, storage.History.Count);
        Assert.Equal(1, Stats.From(storage.History).Sum(p => p.Coffees));
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task Solo_host_can_extend_skip_and_confirm_one_rematch(bool seated)
    {
        var (h, _, ids) = await Roster(2);
        var cfg = new MatchConfig { Game = GameKind.Shape, Shape = Shape.Vsem };
        var seed = Enumerable.Range(0, 100).Select(BitConverter.GetBytes).First(bytes =>
        {
            var g = new ShapeGame(cfg, ids, bytes);
            g.AiStep(0, 9000);
            g.AiStep(1, 9000);
            return g.ScoreOf(0) < g.ScoreOf(1);
        });
        room.NewSeed = () => seed;
        if (seated)
        {
            await h.Send(new { type = "play", id = ids[0] });
            await h.Send(new { type = "auto", on = true });
        }
        await h.Send(new { type = "config", config = new { game = "Shape", shape = "Vsem", moveCanvas = true } });
        await h.Send(new { type = "start" });
        var start = (await h.Wait("start"))!.Value;
        Assert.False(start.GetProperty("config").GetProperty("moveCanvas").GetBoolean());
        Assert.False(start.GetProperty("config").GetProperty("hideTicks").GetBoolean());
        // 안내 5초 + AI 제출 최대 9초 + 마감 연출 2.5초.
        var result = (await h.Wait("result", null, 20000))!.Value;
        Assert.Equal(ids[0], result.GetProperty("ranking")[0].GetProperty("id").GetString());
        Assert.Equal(start.GetProperty("vsem").GetRawText(), result.GetProperty("vsem").GetRawText());
        Assert.All(storage.History.Single().Rows, row => Assert.True(row.Auto));
        var roundId = result.GetProperty("roundId").GetString();
        using var watcher = await Join(room.SpectatorCode);
        await watcher.Wait("review");
        await watcher.Send(new { type = "review", roundId, action = "skip" });
        await h.Send(new { type = "review", roundId, action = "extend" });
        await h.Wait("review", m => m.GetProperty("extended").GetBoolean());
        await h.Send(new { type = "review", roundId, action = "skip" });
        await h.Wait("review", m => m.GetProperty("summary").GetBoolean());
        await h.Send(new { type = "review", roundId, action = "soloPlead" });
        var replay = (await h.Wait("start"))!.Value;
        Assert.NotEqual(roundId, replay.GetProperty("roundId").GetString());
        Assert.Equal("Unit01", storage.History.Single().PleadedBy);
        Assert.True(storage.History.Single().Replaced);
        var nextId = replay.GetProperty("roundId").GetString();
        await h.Wait("result", null, 20000);
        await h.Send(new { type = "review", roundId = nextId, action = "skip" });
        var end = (await h.Wait("review", m => m.GetProperty("summary").GetBoolean()))!.Value;
        Assert.False(end.GetProperty("canPlead").GetBoolean());
        await h.Send(new { type = "review", roundId = nextId, action = "soloPlead" });
        await h.Send(new { type = "lobby" });
        await h.Wait("lobby", m => m.GetProperty("phase").GetString() == "Lobby");
    }

    [Fact]
    public async Task Vsem_rejects_forbidden_area_and_host_cannot_bypass_vote()
    {
        var (h, codes, ids) = await Roster(2);
        using var b = await Join(codes[1]);
        await b.Wait("welcome");
        await h.Send(new { type = "play", id = ids[0] });
        await h.Send(new { type = "config", config = new { game = "Shape", shape = "Vsem", hideTicks = true } });
        await h.Send(new { type = "start" });
        var start = (await h.Wait("start"))!.Value;
        var q = start.GetProperty("vsem").Deserialize<VsemQuestion>(Json.Options)!;
        Assert.InRange(Math.Abs(q.TiltDegrees), 9, 18);
        Assert.Equal(q, (await b.Wait("start"))!.Value.GetProperty("vsem").Deserialize<VsemQuestion>(Json.Options));
        Assert.True(start.GetProperty("config").GetProperty("hideTicks").GetBoolean());
        await Beat(start.GetProperty("startIn").GetInt32() + 200, h, b);
        var length = (int)Math.Round(1000.0 * q.TargetNm / q.ScaleNm / q.Divisor);
        await h.Send(new { type = "draw", points = new[] { 0, 200, length, q.DrawHeight } });
        await h.Send(new { type = "draw", points = new[] { 0, 100, 30, 100 } });
        Assert.Equal(0, (await h.Wait("drawn"))!.Value.GetProperty("score").GetInt32());
        Assert.False((await b.Wait("drawn"))!.Value.TryGetProperty("lengthNm", out _));
        await b.Send(new { type = "draw", points = new[] { 0, 100, length, 100 } });
        var roundId = (await h.Wait("result"))!.Value.GetProperty("roundId").GetString();
        foreach (var bot in new[] { h, b }) await bot.Send(new { type = "review", roundId, action = "skip" });
        await h.Wait("review", m => m.GetProperty("summary").GetBoolean());
        await h.Send(new { type = "review", roundId, action = "soloPlead" });
        await h.Send(new { type = "review", roundId, action = "plead" });
        await b.Wait("review", m => m.GetProperty("voting").GetBoolean());
        Assert.False(storage.History.Single().Replaced);
    }

    [Fact] // NET-01
    public async Task Roster_rules_and_wrong_codes()
    {
        var (h, codes, _) = await Roster(50);
        Assert.Equal(50, codes.Distinct().Count());
        await h.Send(new { type = "add", names = "Unit51" });
        Assert.Contains("50명", (await h.Wait("reply", m => m.TryGetProperty("error", out _)))!.Value.GetProperty("error").GetString());
        Assert.NotNull(room.AddPlayers("unit01"));
        Assert.Null(Room.NormalizeName("가\u202E나"));
        Assert.Null(Room.NormalizeName(new string('가', 21)));
        Assert.Equal("가나", Room.NormalizeName("  가나 "));
    }

    [Fact] // 코드만 대입을 막는다. 며칠 치 옛 방장 창이 한꺼번에 다시 붙어도 새 방장 창이 막히면 안 된다.
    public async Task Guessing_codes_is_limited_without_locking_out_others()
    {
        var (_, codes, _) = await Roster(2);
        async Task<string> Try(object hello) { using var b = await Hello(hello); return Error(await b.Wait("error")); }
        for (var i = 0; i < 6; i++) Assert.Equal("INVALID_CODE", await Try(new { type = "hello", v = 1, hostKey = "old" }));
        using var player = await Join(codes[0]);
        var token = (await player.Wait("welcome"))!.Value.GetProperty("token").GetString();

        for (var i = 0; i < 3; i++) Assert.Equal("INVALID_CODE", await Try(new { type = "hello", v = 1, code = "ZZZZZZ" }));
        // 다른 것을 곁들여도 틀린 코드는 틀린 코드로 센다.
        Assert.Equal("INVALID_CODE", await Try(new { type = "hello", v = 1, code = "ZZZZZZ", token }));
        Assert.Equal("INVALID_CODE", await Try(new { type = "hello", v = 1, code = "ZZZZZZ", name = "새사람" }));
        Assert.Equal("TOO_MANY_TRIES", await Try(new { type = "hello", v = 1, code = codes[1] }));
        Assert.Equal("TOO_MANY_TRIES", await Try(new { type = "hello", v = 1, code = room.SpectatorCode, token }));

        using var host = await Host();
        Assert.NotNull(await host.Wait("welcome"));
        using var again = await Hello(new { type = "hello", v = 1, token });
        Assert.NotNull(await again.Wait("welcome"));
        using var named = await Hello(new { type = "hello", v = 1, name = "새사람" });
        Assert.NotNull(await named.Wait("welcome"));
    }

    [Fact] // 공용 주소로 들어와 이름과 직접/자동을 고른다. 방장도 한 자리를 맡아 뛴다.
    public async Task Join_by_name_and_host_plays()
    {
        var (h, _, ids) = await Roster(2);
        using var a = await Hello(new { type = "hello", v = 1, name = " unit01 ", auto = false });
        Assert.Equal(ids[0], (await a.Wait("welcome"))!.Value.GetProperty("id").GetString());
        using var b = await Hello(new { type = "hello", v = 1, name = "새사람", auto = true });
        Assert.NotNull(await b.Wait("welcome"));
        Assert.Equal("NAME_TAKEN", Error(await (await Hello(new { type = "hello", v = 1, name = "Unit01" })).Wait("error")));
        Assert.Equal("BAD_NAME", Error(await (await Hello(new { type = "hello", v = 1, name = "  " })).Wait("error")));

        await h.Send(new { type = "play", id = ids[0] });
        Assert.Contains("이미", (await h.Wait("reply", m => m.TryGetProperty("error", out _)))!.Value.GetProperty("error").GetString());
        await h.Send(new { type = "play", id = ids[1] });
        await h.Wait("host", m => m.GetProperty("me").GetString() == ids[1]);
        Assert.Equal("NAME_TAKEN", Error(await (await Hello(new { type = "hello", v = 1, name = "Unit02" })).Wait("error")));

        await h.Send(new { type = "start" });
        await h.Wait("snapshot");
        await h.Wait("snapshot");
        bool Ai(int i) => (h.Snapshot![4 + i * 9 + 4] & 2) != 0;
        Assert.False(Ai(0));   // 준비를 누르지 않아도 직접 고른 사람은 직접 뛴다
        Assert.False(Ai(1));   // 방장
        Assert.True(Ai(2));    // 자동을 고른 사람
        Assert.Equal("ROOM_LOCKED", Error(await (await Hello(new { type = "hello", v = 1, name = "지각생" })).Wait("error")));
        await h.Send(new { type = "abort" });
    }

    [Fact] // 강제로 끊으면 Windows에서 거절 이유가 사라질 수 있다.
    public async Task Rejection_reason_arrives_before_a_clean_close()
    {
        using var b = await Join("ZZZZZZ");
        Assert.Equal("INVALID_CODE", Error(await b.Wait("error")));
        Assert.Null(await b.Wait("never"));
        Assert.Equal(WebSocketCloseStatus.NormalClosure, b.Closed);
    }

    [Fact] // 연달아 바꾼 설정이 서로를 되돌리지 않는다.
    public async Task Quick_setting_changes_are_merged()
    {
        var (h, _, _) = await Roster(3);
        await h.Send(new { type = "config", config = new { durationSeconds = 30 } });
        await h.Send(new { type = "config", config = new { difficulty = "Hard" } });
        var state = await h.Wait("host", m => m.GetProperty("config").GetProperty("difficulty").GetString() == "Hard");
        Assert.Equal(30, state!.Value.GetProperty("config").GetProperty("durationSeconds").GetInt32());
    }

    [Fact] // NET-02
    public async Task Players_cannot_use_host_powers_or_foreign_origin()
    {
        var (_, codes, _) = await Roster(3);
        using var p = await Join(codes[0]);
        Assert.NotNull(await p.Wait("welcome"));
        await p.Send(new { type = "start" });
        await p.Send(new { type = "add", names = "Hacker" });
        await p.Send(new { type = "ping", t = 1, rtt = 0 });
        await p.Wait("pong");
        Assert.Equal(Phase.Lobby, room.Phase);
        Assert.Equal("SLOT_TAKEN", Error(await (await Join(codes[0])).Wait("error")));
        await Assert.ThrowsAsync<WebSocketException>(() => Open("http://evil.example"));
        using var bad = await Hello(new { type = "hello", v = 1, hostKey = "nope" });
        Assert.Equal("INVALID_CODE", Error(await bad.Wait("error")));
        using var old = await Hello(new { type = "hello", v = 99, code = codes[1] });
        Assert.Equal("PROTOCOL_MISMATCH", Error(await old.Wait("error")));
        using var junk = await Join(codes[2]);
        await junk.Wait("welcome");
        await junk.Raw("{\"type\":\"input\",\"x\":\"a\"");
        Assert.Null(await junk.Wait("never"));
        using var http = new HttpClient();
        var req = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{port}/") { Headers = { Host = "evil.example" } };
        Assert.Equal(HttpStatusCode.BadRequest, (await http.SendAsync(req)).StatusCode);
    }

    [Fact] // NET-03, NET-04
    public async Task Input_moves_only_me_and_reconnect_keeps_position()
    {
        var (h, codes, _) = await Roster(4);
        var p = await Join(codes[1]);
        var token = (await p.Wait("welcome"))!.Value.GetProperty("token").GetString();
        await p.Send(new { type = "ready", ready = true });
        await h.Wait("host", m => m.GetProperty("slots")[1].GetProperty("ready").GetBoolean());
        // 설정이 바뀌어도 준비 완료는 풀리지 않는다.
        await h.Send(new { type = "config", config = new { game = "Race" } });
        Assert.True((await h.Wait("host", m => m.GetProperty("config").GetProperty("game").GetString() == "Race"))!.Value.GetProperty("slots")[1].GetProperty("ready").GetBoolean());
        await h.Send(new { type = "config", config = new { game = "Disaster" } });
        await h.Send(new { type = "start" });
        await h.Send(new { type = "start" });
        var start = (await p.Wait("start"))!.Value;
        Assert.Contains("이미", (await h.Wait("reply", m => m.TryGetProperty("error", out _)))!.Value.GetProperty("error").GetString());
        Assert.False(start.TryGetProperty("seed", out _));

        async Task<(int Tick, double X, bool Ai)> See(Bot b, int minTick)
        {
            while (true)
            {
                await b.Wait("snapshot");
                var s = b.Snapshot!;
                var tick = BitConverter.ToUInt16(s, 1);
                if (tick >= minTick) return (tick, BitConverter.ToUInt16(s, 4 + 9) / 10.0, (s[4 + 9 + 4] & 2) != 0);
            }
        }
        // 브라우저처럼 카운트다운 동안에도 중립 입력을 계속 보낸다.
        for (var i = 0; i < 31; i++) { await p.Send(new { type = "input", x = 0, y = 0, dash = false }); await Task.Delay(100); }
        var before = await See(p, 91);
        Assert.False(before.Ai);
        var after = before;
        while (after.X > before.X - 40 && after.Tick < before.Tick + 90)
        {
            await p.Send(new { type = "input", x = -1, y = 0, dash = false, actorId = "other", score = 0 });
            after = await See(p, after.Tick + 1);
            Assert.False(after.Ai);
        }
        Assert.True(after.X <= before.X - 40, $"{before.X}->{after.X}");
        p.Dispose();
        await Task.Delay(200);
        var gone = await See(h, 0);
        while (!gone.Ai) gone = await See(h, 0);
        using var again = await Hello(new { type = "hello", v = 1, token });
        Assert.NotNull(await again.Wait("start"));
        Assert.NotNull(await again.Wait("hazards"));
        await again.Send(new { type = "input", x = 0, y = 1, dash = false });
        var back = await See(again, 0);
        while (back.Ai) back = await See(again, 0);

        Assert.NotNull(room.AddPlayers("Late"));
        await h.Send(new { type = "abort" });
        var r = (await h.Wait("result"))!.Value;
        Assert.Equal(0, r.GetProperty("ranking").GetArrayLength());
        Assert.Contains("무효", r.GetProperty("voidReason").GetString());
    }

    [Fact] // 탭을 복제하면 두 화면이 같은 토큰을 쓴다. 말없이 끊으면 서로 다시 붙으며 끝없이 밀어낸다.
    public async Task Duplicated_tab_tells_the_old_one_to_step_back()
    {
        var (_, codes, _) = await Roster(2);
        using var old = await Join(codes[0]);
        var token = (await old.Wait("welcome"))!.Value.GetProperty("token").GetString();
        using var tab = await Hello(new { type = "hello", v = 1, token });
        Assert.Equal("REPLACED", Error(await old.Wait("error")));
        Assert.Null(await old.Wait("never"));                  // 안내를 보낸 뒤 서버가 닫는다
        await tab.Send(new { type = "ping", t = 1, rtt = 0 });
        Assert.NotNull(await tab.Wait("pong"));
    }

    [Fact] // 방장 화면은 새로고침한 뒤에야 캐릭터를 다시 맡는다. 그때 경기를 다시 받아야 고르고 그릴 수 있다.
    public async Task Host_retaking_a_character_gets_the_match_again()
    {
        var (h, _, ids) = await Roster(3);
        await h.Send(new { type = "config", config = new { game = "Race" } });
        await h.Send(new { type = "play", id = ids[0] });
        await h.Send(new { type = "start" });
        await h.Wait("start");
        h.Dispose();
        await Task.Delay(200);
        using var again = await Host();
        await again.Wait("start");
        await again.Send(new { type = "play", id = ids[0] });
        await again.Wait("host", m => m.TryGetProperty("me", out var me) && me.GetString() == ids[0]);
        Assert.NotNull(await again.Wait("start"));
        await again.Send(new { type = "abort" });
    }

    [Fact] // 동점이면 7초 맞추기로 가른다. 누른 시각은 서버가 확인하고, 자동 자리는 AI가 누른다.
    public async Task Tie_is_settled_by_the_seven_second_game()
    {
        var (h, codes, ids) = await Roster(3);
        await h.Send(new { type = "config", config = new { durationSeconds = 30, difficulty = "Easy", ai = "Expert" } });
        await h.Wait("host", m => m.GetProperty("config").GetProperty("ai").GetString() == "Expert");
        // 전원 자동이면 경기가 시드만으로 정해지므로, 셋 다 동점이 되는 시드를 미리 찾는다.
        var cfg = new MatchConfig { DurationSeconds = 30, Difficulty = Difficulty.Easy, Ai = AiLevel.Expert };
        for (var n = 0; ; n++)
        {
            var seed = new byte[32];
            BitConverter.TryWriteBytes(seed, n);
            var w = new World(cfg, ids, seed);
            while (!w.Finished) w.Step();
            if (Standings.Tie(w, 1).Ids.Count < 3) continue;
            room.NewSeed = () => seed;
            break;
        }
        using var a = await Join(codes[0]);
        using var b = await Join(codes[1]);
        foreach (var x in new[] { a, b }) { await x.Wait("welcome"); await x.Send(new { type = "auto", on = true }); }
        await h.Wait("lobby", m => m.GetProperty("slots").EnumerateArray().Count(s => s.GetProperty("auto").GetBoolean()) == 2);
        await h.Send(new { type = "start" });
        var t = (await a.Wait("tiebreak", null, 32000))!.Value;
        var began = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(3, t.GetProperty("players").GetArrayLength());
        Assert.Equal(1, t.GetProperty("penalty").GetInt32());
        var wait = t.GetProperty("startIn").GetInt32();
        foreach (var x in new[] { a, b }) await x.Send(new { type = "auto", on = false });
        async Task At(int ms) { while (began.ElapsedMilliseconds < wait + ms) { foreach (var x in new[] { a, b }) await x.Send(new { type = "input", x = 0, y = 0, dash = false }); await Task.Delay(Math.Clamp((int)(wait + ms - began.ElapsedMilliseconds), 1, 100)); } }
        await At(300);
        await b.Send(new { type = "stop", ms = 300 });     // 시작 직후의 실수는 무시된다
        await At(5000);
        await b.Send(new { type = "stop", ms = 7000 });    // 아직 5초인데 7초라고 우겨도 통하지 않는다
        await At(7050);
        await a.Send(new { type = "stop", ms = 7001 });    // 지연 범위 안이면 본인 화면의 값을 인정한다
        await a.Send(new { type = "stop", ms = 7000 });    // 두 번째부터는 무시한다
        Assert.Equal(7001, (await a.Wait("stopped", m => m.GetProperty("id").GetString() == ids[0]))!.Value.GetProperty("ms").GetInt32());
        Assert.False((await b.Wait("stopped", m => m.GetProperty("id").GetString() == ids[0]))!.Value.TryGetProperty("ms", out _));
        var r = (await h.Wait("result", null, 8000))!.Value.GetProperty("ranking").EnumerateArray().ToArray();
        Assert.Equal(ids[1], r[0].GetProperty("id").GetString());
        Assert.InRange(r[0].GetProperty("stopMs").GetInt32(), 4900, 5500);
        Assert.Equal([true, false, false], r.Select(x => x.GetProperty("penalty").GetBoolean()));
        Assert.InRange(r.Single(x => x.GetProperty("id").GetString() == ids[2]).GetProperty("stopMs").GetInt32(), 6800, 7200);
        Assert.All(Saved().Rows, x => Assert.True(x.Auto));     // 7초 맞추기만 직접 했을 뿐 경기는 AI가 뛰었다
    }

    [Fact] // 7초 맞추기 동안에는 동점자만 신호를 보낸다. 그사이 조용한 사람이 자동 플레이로 기록되면 통계에서 빠진다.
    public async Task Playing_by_hand_counts_even_when_others_settle_a_tie()
    {
        var (h, bots, _) = await Drawing();
        var (a, b, c) = (bots[0], bots[1], bots[2]);
        await a.Send(Circle(300));
        await b.Send(Circle(30));                              // 너무 작아서 둘 다 0점
        await c.Send(Circle(30));
        await Beat(2000, a, b, c);
        await Beat((await b.Wait("tiebreak"))!.Value.GetProperty("startIn").GetInt32() + 1200, b, c);
        foreach (var x in new[] { b, c }) await x.Send(new { type = "stop", ms = 1200 });
        await h.Wait("result");
        Assert.All(Saved().Rows, x => Assert.False(x.Auto));
    }

    [Theory] // 서버가 2초 넘게 멈췄다 깨어나면 어느 게임이든 무효다. 그대로 이어 가면 멈춘 동안 한 일이 AI의 것으로 바뀐다.
    [InlineData("Disaster"), InlineData("Shape"), InlineData("Race"), InlineData("Tie")]
    public async Task A_long_stall_voids_the_match(string game)
    {
        Bot h;
        if (game == "Tie")
        {
            (h, var bots, _) = await Drawing();
            foreach (var x in bots) await x.Send(Circle(30));  // 너무 작아서 모두 0점
            await Beat(2000, bots);
            await h.Wait("tiebreak");
        }
        else
        {
            (h, _, _) = await Roster(3);
            await h.Send(new { type = "config", config = new { game } });
            await h.Send(new { type = "start" });
            Assert.Equal(game, (await h.Wait("start"))!.Value.GetProperty("config").GetProperty("game").GetString());
        }
        await Stall(h, 2300);
        Assert.Equal("서버 지연으로 무효", (await h.Wait("result"))!.Value.GetProperty("voidReason").GetString());
        Assert.Equal("서버 지연으로 무효", Saved().Status);
    }

    [Fact] // 이미 승부가 난 뒤에 멈춘 것은 결과를 바꾸지 않는다.
    public async Task A_stall_after_the_decision_keeps_the_result()
    {
        var (h, bots, ids) = await Drawing();
        for (var i = 0; i < 3; i++) await bots[i].Send(Circle(i == 1 ? 30 : 300));
        await bots[2].Wait("drawn", m => m.GetProperty("id").GetString() == ids[2]);
        await Task.Delay(100);
        await Stall(h, 2300);
        var r = (await h.Wait("result"))!.Value;
        Assert.False(r.TryGetProperty("voidReason", out _));
        Assert.Equal(ids[1], r.GetProperty("ranking")[0].GetProperty("id").GetString());
    }

    [Fact] // 서버가 잠깐 멈춘 것은 참가자 탓이 아니다. 그동안 도착한 그림과 누른 시각을 그대로 인정한다.
    public async Task A_short_stall_is_not_held_against_players()
    {
        var (h, bots, ids) = await Drawing();
        var (a, b, c) = (bots[0], bots[1], bots[2]);
        await a.Send(Circle(300));
        await b.Send(Circle(30));
        await Beat(9300, a, b, c);
        await Stall(h, 1700);                                  // 9.6초부터 11.3초까지. 그림은 10.8초까지만 받는다.
        await Beat(400, a, b, c);
        await c.Send(Circle(30));                              // 10초에 딱 맞춰 냈다
        Assert.NotNull(await c.Wait("drawn", m => m.GetProperty("id").GetString() == ids[2]));

        await Beat((await b.Wait("tiebreak"))!.Value.GetProperty("startIn").GetInt32() + 6000, b, c);
        await c.Send(new { type = "stop", ms = 6000 });
        await Beat(600, b);
        await Stall(h, 1500);                                  // 6.6초부터 8.1초까지
        await Beat(400, b);
        await b.Send(new { type = "stop", ms = 7000 });
        var r = (await h.Wait("result"))!.Value.GetProperty("ranking").EnumerateArray().ToArray();
        Assert.Equal(ids[2], r[0].GetProperty("id").GetString());
        Assert.Equal(7000, r[1].GetProperty("stopMs").GetInt32());
    }

    [Fact] // 경마: 고르기 → 출발 → 결승. 조작은 정해진 때만 통하고, 순위는 서버가 정한다.
    public async Task Race_runs_from_picking_to_result()
    {
        var (h, codes, ids) = await Roster(3);
        await h.Send(new { type = "config", config = new { game = "Race" } });
        await h.Wait("host", m => m.GetProperty("config").GetProperty("game").GetString() == "Race");
        using var a = await Join(codes[0]);
        var token = (await a.Wait("welcome"))!.Value.GetProperty("token").GetString();
        await h.Send(new { type = "start" });
        var start = (await a.Wait("start"))!.Value;
        Assert.Equal(16, start.GetProperty("vehicles").GetArrayLength());
        Assert.False(start.TryGetProperty("startIn", out _));
        await a.Send(new { type = "pick", value = 99 });                      // 없는 탈것
        await a.Send(new { type = "steer", value = 1 });                      // 아직 달리기 전
        await a.Send(new { type = "pick", value = 3 });
        Assert.Equal(3, (await a.Wait("picked"))!.Value.GetProperty("ride").GetInt32());
        var rides = (await a.Wait("rides", null, 8000))!.Value;               // 사람이 모두 골랐으니 20초를 다 기다리지 않는다
        Assert.Equal(3, rides.GetProperty("rides")[0].GetInt32());
        await Task.Delay(rides.GetProperty("startIn").GetInt32() + 100);
        await a.Send(new { type = "boost", value = 60 });
        var began = await a.Wait("race", m => m.GetProperty("list").EnumerateArray().Any(e => e.GetProperty("kind").GetString() == "start" && e.GetProperty("who").GetInt32() == 0));
        Assert.Contains(began!.Value.GetProperty("list").EnumerateArray(), e => e.TryGetProperty("text", out var t) && t.GetString()!.Contains("출발"));
        await a.Send(new { type = "cheer" });
        await a.Wait("race", m => m.GetProperty("list").EnumerateArray().Any(e => e.GetProperty("kind").GetString() == "cheer" && e.GetProperty("who").GetInt32() == 0));
        await a.Wait("snapshot");
        Assert.Equal((2, 3), (a.Snapshot![0], a.Snapshot[3]));
        Assert.Equal(7 + 3 * 8, a.Snapshot.Length);
        a.Dispose();                                                          // 끊기면 AI가 이어서 달린다
        using var again = await Hello(new { type = "hello", v = 1, token });
        var back = (await again.Wait("start"))!.Value;
        Assert.True(back.GetProperty("startIn").GetInt32() < 0 && back.GetProperty("actors")[0].GetProperty("ride").GetInt32() == 3);
        var r = (await h.Wait("result", null, 110_000))!.Value.GetProperty("ranking").EnumerateArray().ToArray();
        Assert.Equal([3, 2, 1], r.Select(x => x.GetProperty("damage").GetInt32()));
        Assert.True(r[0].GetProperty("penalty").GetBoolean() && r[2].GetProperty("timeMs").GetInt32() > 20_000);
        // 나머지가 모두 들어온 순간 끝나므로 꼴찌는 기록이 없다. 아주 가끔 그 순간(1/30초)에 함께 들어온다.
        Assert.True(!r[0].TryGetProperty("timeMs", out var last) || last.GetInt32() >= r[1].GetProperty("timeMs").GetInt32() - 34, last.ToString());
        Assert.Contains(r, x => x.GetProperty("ride").GetProperty("key").GetString() == "duck");
        h.Dispose();
    }

    [Fact] // 도형 그리기: 서버가 채점하고, 안 그린 사람은 0점, 빠진 사람은 AI가 그린다.
    public async Task Shape_game_runs_from_start_to_result()
    {
        var (h, codes, ids) = await Roster(3);
        await h.Send(new { type = "config", config = new { game = "Shape", shape = "Angle", moveCanvas = true } });   // 각도기에서는 종이가 움직이지 않는다
        Assert.False((await h.Wait("host", m => m.GetProperty("config").GetProperty("shape").GetString() == "Angle"))!.Value.GetProperty("config").GetProperty("moveCanvas").GetBoolean());
        await h.Send(new { type = "config", config = new { shape = "Circle", hideLine = true } });
        await h.Wait("host", m => m.GetProperty("config").GetProperty("hideLine").GetBoolean());
        using var a = await Join(codes[0]);
        using var b = await Join(codes[1]);
        await a.Wait("welcome");
        var token = (await b.Wait("welcome"))!.Value.GetProperty("token").GetString();
        var circle = Enumerable.Range(0, 60).SelectMany(i => new[] { (int)(500 + 300 * Math.Cos(i * Math.Tau / 59)), (int)(500 + 300 * Math.Sin(i * Math.Tau / 59)) }).ToArray();
        await h.Send(new { type = "start" });
        var start = (await a.Wait("start"))!.Value;
        Assert.True(start.GetProperty("config").GetProperty("hideLine").GetBoolean());
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var wait = start.GetProperty("startIn").GetInt32();
        await a.Send(new { type = "draw", points = circle });                         // 시작 전에는 받지 않는다
        while (clock.ElapsedMilliseconds < wait + 500) { foreach (var x in new[] { a, b }) await x.Send(new { type = "input", x = 0, y = 0, dash = false }); await Task.Delay(100); }
        await a.Send(new { type = "draw", points = new[] { 5, 5, 6, 6, 2000, 7 } });    // 종이 밖
        await a.Send(new { type = "draw", points = circle });
        var mine = (await a.Wait("drawn"))!.Value;
        Assert.Equal(ids[0], mine.GetProperty("id").GetString());
        Assert.InRange(mine.GetProperty("score").GetInt32(), 9950, 10000);              // 내 점수는 바로 알지만
        Assert.False((await b.Wait("drawn"))!.Value.TryGetProperty("score", out _));    // 남의 점수는 결과에서 안다
        using var again = await Hello(new { type = "hello", v = 1, token });
        Assert.True((await again.Wait("start"))!.Value.GetProperty("actors")[0].GetProperty("drawn").GetBoolean());
        var beat = Task.Run(async () => { while (clock.ElapsedMilliseconds < wait + 11000) { await again.Send(new { type = "input", x = 0, y = 0, dash = false }); await Task.Delay(100); } });
        var r = (await h.Wait("result", null, 15000))!.Value.GetProperty("ranking").EnumerateArray().ToArray();
        Assert.Equal(ids[1], r[0].GetProperty("id").GetString());
        Assert.Equal(0, r[0].GetProperty("score").GetInt32());
        Assert.False(r[0].TryGetProperty("stroke", out _));
        Assert.Equal(ids[0], r[2].GetProperty("id").GetString());
        Assert.InRange(r[2].GetProperty("score").GetInt32(), 9950, 10000);
        Assert.InRange(r[1].GetProperty("score").GetInt32(), 1, 9949);
        Assert.Equal([true, false, false], r.Select(x => x.GetProperty("penalty").GetBoolean()));
        await beat;
    }

    [Fact] // NET-05, RULE-04, STORE-01
    public async Task Full_match_result_is_verifiable_saved_and_resent()
    {
        var (h, codes, ids) = await Roster(5);
        await h.Send(new { type = "config", config = new { durationSeconds = 30, penaltyCount = 2, difficulty = "Hard", collision = "Normal", ai = "Normal", luck = 60 } });
        await h.Wait("host", m => m.GetProperty("config").GetProperty("durationSeconds").GetInt32() == 30);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await h.Send(new { type = "start" });
        var start = (await h.Wait("start"))!.Value;
        Assert.NotNull(room.SetConfig(JsonSerializer.SerializeToElement(new { luck = 10 })));
        var r = (await h.Wait("result", null, 50000))!.Value;
        Assert.Equal(2, r.GetProperty("ranking").EnumerateArray().Count(x => x.GetProperty("penalty").GetBoolean()));
        var cfg = new MatchConfig { DurationSeconds = 30, PenaltyCount = 2, Difficulty = Difficulty.Hard, Collision = CollisionMode.Normal, Ai = AiLevel.Normal };
        var seed = Convert.FromHexString(r.GetProperty("seed").GetString()!);
        Assert.Equal(start.GetProperty("commit").GetString(), MatchConfig.Commit(r.GetProperty("roundId").GetString()!, cfg.Hash(ids), seed));
        // 전원 AI 경기이므로 공개된 시드로 다시 돌리면 결과가 같아야 한다.
        var replay = new World(cfg, ids, seed);
        while (!replay.Finished) replay.Step();
        var tie = new TieBreak(Standings.Tie(replay, cfg.PenaltyCount).Ids, seed, cfg.Ai);
        for (var ms = 0; ms < TieBreak.LimitMs; ms += 33)
            for (var i = 0; i < tie.Ids.Count; i++) tie.AiStep(i, ms);
        Assert.True(clock.Elapsed.TotalSeconds < (tie.Ids.Count > 0 ? 44 : 30), $"{clock.Elapsed}");
        Assert.Equal(replay.Ranking(tie).Select(x => x.Id), r.GetProperty("ranking").EnumerateArray().Select(x => x.GetProperty("id").GetString()));

        using var late = await Join(codes[0]);
        Assert.Equal(r.GetProperty("roundId").GetString(), (await late.Wait("result"))!.Value.GetProperty("roundId").GetString());
        Assert.True(storage.Flush());
        using var reopened = new Storage(dir);
        Assert.Equal(5, reopened.Load().Roster.Count);
        Assert.All(Assert.Single(reopened.History).Rows, x => Assert.True(x.Auto));
    }

    [Fact]
    public void Personal_scores_include_auto_and_skip_missing_values()
    {
        static HistoryEntry Entry(GameKind game, int? score, bool auto = false) =>
            new("r", DateTime.UtcNow, "완료", new() { Game = game }, "", "",
                [new("Unit", 1, false, false, 0, Score: score, Auto: auto), new("Other", 2, true, false, 0)]);
        var stats = Stats.From([Entry(GameKind.Race, 7000), Entry(GameKind.Race, 10000, true),
            Entry(GameKind.Race, null), Entry(GameKind.Shape, 6234), Entry(GameKind.Disaster, null)]);
        var scores = stats.Single(p => p.Name == "Unit").Scores;
        Assert.Equal(new ScoreRange(2, 10000, 7000, 8500), scores[(int)GameKind.Race]);
        Assert.Equal(new ScoreRange(1, 6234, 6234, 6234), scores[(int)GameKind.Shape]);
        Assert.Null(scores[(int)GameKind.Disaster]);
    }

    [Fact] // 커피는 모두 세고, 자동 플레이로 끝난 판은 1등과 실력에서 뺀다. 벌점이 같으면 함께 1등이다.
    public void Stats_count_wins_coffees_and_skill()
    {
        static HistoryEntry Entry(GameKind game, params HistoryRow[] rows) => new("r", DateTime.UtcNow, "완료", new() { Game = game }, "", "", [.. rows]);
        static HistoryRow Row(string name, int damage, bool penalty = false, bool auto = false) => new(name, damage, penalty, false, 0, Auto: auto);
        var stats = Stats.From([
            Entry(GameKind.Disaster, Row("나", 9, true), Row("다", 2), Row("가", 2)),
            Entry(GameKind.Race, Row("다", 3, true), Row("가", 2), Row("나", 1, auto: true)),
            Entry(GameKind.Disaster),   // 무효가 된 판
        ]);
        Assert.Equal(["가", "다", "나"], stats.Select(p => p.Name));
        var (a, c, b) = (stats[0], stats[1], stats[2]);
        Assert.Equal((2, 1, 0), (a.Played, a.Wins, a.Coffees));
        Assert.Equal((2, 1, 1), (c.Played, c.Wins, c.Coffees));
        Assert.Equal((2, 0, 1), (b.Played, b.Wins, b.Coffees));
        Assert.Equal((new Skill(1, 75), null, new Skill(1, 50)), (a.Skills[0], a.Skills[1], a.Skills[2]));
        Assert.Equal((new Skill(1, 0), null, null), (b.Skills[0], b.Skills[1], b.Skills[2]));
    }

    [Fact] // 기본값이 바뀌기 전에 저장된 파일은 명단만 이어 쓰고, 그 뒤로 고친 설정은 유지한다.
    public void Old_settings_start_from_the_new_defaults_once()
    {
        using var file = new Storage(Path.Combine(dir, "old"));
        var old = new MatchConfig { DurationSeconds = 30, Ai = AiLevel.Novice };
        file.Save(new(1, old, [new("a", "가", true)]));
        Assert.True(file.Flush());
        var s = file.Load();
        Assert.Equal(new MatchConfig(), s.Config);
        Assert.Single(s.Roster);
        file.Save(new(Settings.Current, old, s.Roster));
        Assert.True(file.Flush());
        Assert.Equal(old, file.Load().Config);
    }

    [Fact] // 처음에는 모두 다른 모습이고, 똑같이 고르면 나중에 고른 사람에게만 장식이 달린다. 고른 모습은 저장된다.
    public async Task Same_look_gets_a_prop_and_choice_is_saved()
    {
        var (h, codes, _) = await Roster(50);
        static string Key(JsonElement s) => s.GetProperty("look").GetRawText();
        await h.Send(new { type = "refresh" });
        var state = (await h.Wait("host", m => m.GetProperty("slots").GetArrayLength() == 50))!.Value;
        Assert.Equal(50, state.GetProperty("slots").EnumerateArray().Select(Key).Distinct().Count());

        var bots = new List<Bot>();
        for (var i = 0; i < 3; i++)
        {
            bots.Add(await Join(codes[i]));
            await bots[i].Send(new { type = "look", skin = 14, color = 3 });
            var n = i;
            var look = (await bots[i].Wait("lobby", m => m.GetProperty("slots")[n].GetProperty("look") is var l && l.GetProperty("skin").GetInt32() == 14 && l.GetProperty("color").GetInt32() == 3))!.Value.GetProperty("slots")[n].GetProperty("look");
            Assert.Equal(i, look.GetProperty("prop").GetInt32());
        }
        await bots[0].Send(new { type = "look", skin = 15, color = 0 });   // 없는 캐릭터는 무시한다.
        await bots[0].Send(new { type = "look", skin = 3, color = 1 });
        Assert.NotNull(await bots[0].Wait("lobby", m => m.GetProperty("slots")[0].GetProperty("look").GetProperty("skin").GetInt32() == 3));
        Assert.True(storage.Flush());
        using var saved = new Storage(dir);
        Assert.Equal([(3, 1), (14, 3), (14, 3)], saved.Load().Roster.Take(3).Select(p => (p.Skin!.Value, p.Color!.Value)));
        foreach (var b in bots) b.Dispose();
    }

    [Fact] // STORE-01
    public void Broken_file_is_kept_and_unwritable_folder_warns()
    {
        var d = Path.Combine(dir, "x");
        Directory.CreateDirectory(d);
        File.WriteAllText(Path.Combine(d, "settings.json"), "{oops");
        using var s = new Storage(d);
        Assert.Empty(s.Load().Roster);
        Assert.NotNull(s.Warning);
        Assert.Equal("{oops", File.ReadAllText(Path.Combine(d, "settings.json.broken")));

        var changes = 0;
        var folder = Path.Combine(d, "settings.json", "sub");  // 파일 아래에는 폴더를 만들 수 없다
        using var blocked = new Storage(folder) { Changed = () => Interlocked.Increment(ref changes) };
        Assert.True(blocked.Acquire());                        // 쓸 수 없는 폴더에서도 켜지기는 한다
        blocked.Save(new(1, new(), [new("a", "가", true)]));
        Assert.True(SpinWait.SpinUntil(() => blocked.Warning != null, 5000));
        Assert.Contains("실패", blocked.Warning);
        File.Delete(Path.Combine(d, "settings.json"));
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref changes) == 2, 5000));   // 다시 부르지 않아도 스스로 저장하고 경고를 거둔다
        Assert.Null(blocked.Warning);
        Assert.Contains("\"id\":\"a\"", File.ReadAllText(Path.Combine(folder, "settings.json")));
    }

    [Fact] // 직접 고친 파일은 알아볼 수 있는 데까지 읽는다. 빠진 줄 하나 때문에 켜지지 않거나 방장 화면이 막히면 안 된다.
    public void Hand_edited_files_are_read_as_far_as_possible()
    {
        var d = Path.Combine(dir, "edited");
        Directory.CreateDirectory(d);
        void Put(string name, string text, bool bom = false) => File.WriteAllText(Path.Combine(d, name), text, new UTF8Encoding(bom));
        string Entry(string id, string rows) => $$"""{"roundId":"{{id}}","atUtc":"{{DateTime.UtcNow:O}}","status":"완료","config":{},"commit":"","seed":"","rows":{{rows}}}""";
        Put("history.json", $"[null,{Entry("1", "null")},{Entry("2", "[null]")},{Entry("3", """[{"name":null}]""")},{Entry("4", """[{"name":"가","penalty":true},{"name":"나"}]""")}]");
        // 메모장 등으로 저장하면 앞에 표시(BOM)가 붙을 수 있다.
        Put("settings.json", """{"version":2,"config":{},"roster":[null,{"id":"a","name":"가"},{"id":"a","name":"나"},{"id":"b","name":"가"},{"id":"c"},{"name":"라"},{"id":"d","name":"다"}]}""", true);
        using (var s = new Storage(d))
        {
            var edited = new Room(s);
            edited.Load();
            Assert.Null(s.Warning);
            Assert.Equal("4", Assert.Single(s.History).RoundId);
            Assert.Equal(2, Stats.From(s.History).Count);
            Assert.Null(edited.AddPlayers("마"));
        }
        using (var s = new Storage(d)) Assert.Equal(["가", "다", "마"], s.Load().Roster.Select(p => p.Name));

        Put("history.json", "[");
        Put("settings.json", "");
        using var both = new Storage(d);
        Assert.Empty(both.Load().Roster);
        Assert.Contains("history.json, settings.json", both.Warning);
        Assert.Equal("[", File.ReadAllText(Path.Combine(d, "history.json.broken")));
    }

    [Fact] // STORE-01: 백신 등이 잡고 있어 읽지 못한 파일을 빈 내용으로 덮어쓰면 명단과 기록을 모두 잃는다.
    public void Files_that_cannot_be_read_are_left_alone()
    {
        var d = Path.Combine(dir, "held");
        static HistoryEntry Entry(string id) => new(id, DateTime.UtcNow, "완료", new(), "", "", []);
        using (var first = new Storage(d))
        {
            first.Save(new(Settings.Current, new(), [new("a", "가", true)]));
            first.Add(Entry("1"));
        }
        string Text(string name) => File.ReadAllText(Path.Combine(d, name));
        var (settings, history) = (Text("settings.json"), Text("history.json"));
        using var s = new Storage(d);
        using (File.Open(Path.Combine(d, "settings.json"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        using (File.Open(Path.Combine(d, "history.json"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Empty(s.Load().Roster);
        Assert.Contains("읽지 못했어요", s.Warning);
        s.Save(new(Settings.Current, new(), []));
        s.Add(Entry("2"));
        Assert.True(s.Flush());
        Assert.Equal((settings, history), (Text("settings.json"), Text("history.json")));
        s.ClearHistory();                                      // 모두 지우라고 하면 지운다
        Assert.True(s.Flush());
        Assert.Equal("[]", Text("history.json"));
        Assert.Equal(settings, Text("settings.json"));
    }

    [Fact] // STORE-01: 켤 때는 없던 파일이 나중에 나타나면(늦게 연결된 드라이브 등) 읽은 적 없는 내용이므로 덮어쓰지 않는다.
    public void Files_that_appear_later_are_not_overwritten()
    {
        var d = Path.Combine(dir, "late");
        var changes = 0;
        using var s = new Storage(d) { Changed = () => Interlocked.Increment(ref changes) };
        Assert.Empty(s.Load().Roster);
        Directory.CreateDirectory(d);
        File.WriteAllText(Path.Combine(d, "settings.json"), "원본");
        s.Save(new(Settings.Current, new(), [new("a", "가", true)]));
        s.Add(new("1", DateTime.UtcNow, "완료", new(), "", "", []));
        Assert.True(s.Flush());
        Assert.Equal("원본", File.ReadAllText(Path.Combine(d, "settings.json")));
        Assert.Contains("\"roundId\":\"1\"", File.ReadAllText(Path.Combine(d, "history.json")));   // 없던 파일은 새로 쓴다
        Assert.Contains("settings.json 파일을 읽지 못했어요", s.Warning);
        Assert.Equal(1, Volatile.Read(ref changes));
        Assert.Equal(2, Directory.GetFiles(d).Length);         // 쓰다 만 임시 파일도 남기지 않는다
    }

    [Fact] // DEP-02: 둘이 같은 파일에 쓰면 나중에 쓴 쪽이 다른 쪽의 기록을 지운다.
    public void One_folder_belongs_to_one_program()
    {
        using var first = new Storage(dir);
        using var second = new Storage(dir);
        Assert.True(first.Acquire());
        Assert.False(second.Acquire());
        first.Dispose();
        Assert.True(second.Acquire());
    }

    [Fact]
    public async Task Spectators_are_limited_to_five()
    {
        var seats = new List<Bot>();
        for (var i = 0; i < 5; i++)
        {
            seats.Add(await Join(room.SpectatorCode));
            Assert.NotNull(await seats[i].Wait("welcome"));
        }
        Assert.Equal("SPECTATORS_FULL", Error(await (await Join(room.SpectatorCode)).Wait("error")));
        seats.ForEach(s => s.Dispose());
    }
}
