using System.Text;
using System.Text.Json;
using DisasterCoffee.Core;

namespace DisasterCoffee.Server;

public sealed record Profile(string Id, string Name, bool Enabled, int? Skin = null, int? Color = null);
public sealed record Settings(int Version, MatchConfig Config, List<Profile> Roster)
{
    /// <summary>기본 설정값을 바꾸면 올린다. 옛 파일은 명단만 이어 쓰고 설정은 새 기본값으로 시작한다.</summary>
    public const int Current = 2;
}
public sealed record HistoryRow(string Name, int Damage, bool Penalty, bool Tied, int Handovers, int? StopMs = null, int? Score = null, bool Auto = false, int? Total = null);
public sealed record HistoryEntry(string RoundId, DateTime AtUtc, string Status, MatchConfig Config, string Commit, string Seed, List<HistoryRow> Rows,
    int Round = 1, bool Rematch = false, string? PleadedBy = null, bool Replaced = false);

/// <summary>
/// 방장 PC의 로컬 파일 저장. 디스크가 느려도 경기가 멈추지 않게 쓰기는 따로 하고, 실패하면 될 때까지 다시 쓴다.
/// 저장하지 못한 것이 있으면 Warning에 이유를 남긴다.
/// </summary>
public sealed class Storage : IDisposable
{
    const int KeepDays = 30, RetryMs = 2000, WaitMs = 2000;
    const string SettingsFile = "settings.json", HistoryFile = "history.json";

    readonly string directory;
    readonly Lock gate = new(), disk = new();
    /// <summary>아직 파일에 쓰지 못한 가장 새 내용</summary>
    readonly Dictionary<string, object> pending = [];
    /// <summary>읽지 못했고 옆에 보관하지도 못한 파일. 덮어쓰면 원본을 잃으므로 이번에는 쓰지 않는다.</summary>
    readonly HashSet<string> untouched = [];
    /// <summary>내용을 읽었거나 보관했거나 직접 쓴 파일. 이것만 덮어쓴다.</summary>
    readonly HashSet<string> ours = [];
    /// <summary>내용이 깨져서 옆에 보관하고 새로 시작한 파일</summary>
    readonly HashSet<string> broken = [];
    readonly Timer writer;
    List<HistoryEntry> history = [];
    FileStream? owner;
    bool failed, closed;

    public Storage(string directory)
    {
        this.directory = directory;
        writer = new(_ => WritePending());
    }

    /// <summary>경고가 생기거나 사라졌을 때 부른다.</summary>
    public Action Changed { get; set; } = () => { };

    public string? Warning
    {
        get
        {
            lock (gate)
                return failed ? "파일 저장에 실패해서 계속 다시 시도하고 있어요. 이 안내가 사라지기 전에 프로그램을 끄면 바뀐 명단과 기록이 사라져요."
                    : untouched.Count > 0 ? $"{string.Join(", ", untouched)} 파일을 읽지 못했어요. 원본을 지키려고 이번에는 저장하지 않아요. 잠시 뒤에 프로그램을 껐다가 다시 켜 주세요."
                    : broken.Count > 0 ? $"{string.Join(", ", broken)} 내용이 깨져서 읽지 못했어요. 원본은 이름 뒤에 .broken을 붙여 보관했어요."
                    : null;
        }
    }
    public IReadOnlyList<HistoryEntry> History { get { lock (gate) return [.. history]; } }

    /// <summary>
    /// 이 폴더를 혼자 쓴다고 표시한다. 이미 다른 재난 커피가 쓰고 있으면 false. 둘이 같은 파일에 쓰면 서로의 기록을 지운다.
    /// 방금 끈 프로그램이 마무리하는 중일 수 있어 조금 기다려 본다.
    /// </summary>
    public bool Acquire()
    {
        for (var until = Environment.TickCount64 + WaitMs; ; Thread.Sleep(100))
        {
            try
            {
                Directory.CreateDirectory(directory);
                owner = new(Path.Combine(directory, "running.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                return true;
            }
            catch (IOException e) when ((e.HResult & 0xFFFF) == (OperatingSystem.IsWindows() ? 32 : OperatingSystem.IsLinux() ? 11 : 35))   // 다른 프로그램이 쓰는 중
            {
                if (Environment.TickCount64 >= until) return false;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return true;   // 쓸 수 없는 폴더다. 메모리로만 동작하고 저장할 때 알린다.
            }
        }
    }

    public Settings Load()
    {
        // 직접 고치다 빠진 곳이 있는 판은 건너뛴다. 통계를 만들 수 없다.
        var saved = (Read<List<HistoryEntry>>(HistoryFile) ?? [])
            .Where(h => h is { Config: not null, Rows: not null } && h.Rows.All(r => r?.Name != null) && h.AtUtc > DateTime.UtcNow.AddDays(-KeepDays)).ToList();
        lock (gate) history = saved;
        return Read<Settings>(SettingsFile) is { Config: not null, Roster: not null } s ? s.Version < Settings.Current ? s with { Config = new() } : s : new(Settings.Current, new(), []);
    }

    public void Save(Settings settings) => Queue(SettingsFile, settings);

    public void RecordPlea(string roundId, string name, bool accepted)
    {
        lock (gate)
        {
            var i = history.FindIndex(h => h.RoundId == roundId);
            if (i < 0) return;
            history[i] = history[i] with { PleadedBy = name, Replaced = accepted };
            Queue(HistoryFile, history.ToList());
        }
    }

    public void Add(HistoryEntry entry)
    {
        lock (gate)
        {
            if (history.Any(h => h.RoundId == entry.RoundId)) return;
            history.Insert(0, entry);
            Queue(HistoryFile, history.ToList());
        }
    }

    public void ClearHistory()
    {
        lock (gate)
        {
            history = [];
            untouched.Remove(HistoryFile);   // 모두 지우라고 했으므로 지킬 원본이 없다
            ours.Add(HistoryFile);
            Queue(HistoryFile, history.ToList());
        }
    }

    T? Read<T>(string name) where T : class
    {
        var path = Path.Combine(directory, name);
        byte[] data;
        // 백신이나 방금 끈 프로그램이 잠깐 잡고 있을 수 있다. 못 읽었다고 새 파일로 시작하면 원본을 덮어쓰게 된다.
        for (var until = Environment.TickCount64 + WaitMs; ; Thread.Sleep(100))
        {
            try
            {
                if (!File.Exists(path)) return null;
                data = File.ReadAllBytes(path);
                break;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (Environment.TickCount64 < until) continue;
                lock (gate) untouched.Add(name);
                return null;
            }
        }
        try
        {
            // 메모장 등으로 고쳐 저장하면 맨 앞에 붙는 표시(BOM)는 빼고 읽는다.
            var bom = Encoding.UTF8.Preamble;
            var value = JsonSerializer.Deserialize<T>(data.AsSpan(data.AsSpan().StartsWith(bom) ? bom.Length : 0), Json.Options);
            lock (gate) ours.Add(name);
            return value;
        }
        catch (JsonException)
        {
            // 손상된 원본을 덮어쓰지 않도록 옆에 보관한다.
            try
            {
                File.Copy(path, path + ".broken", true);
                lock (gate) { broken.Add(name); ours.Add(name); }
            }
            catch (Exception x) when (x is IOException or UnauthorizedAccessException)
            {
                lock (gate) untouched.Add(name);
            }
            return null;
        }
    }

    void Queue(string name, object value)
    {
        lock (gate)
        {
            if (closed || untouched.Contains(name)) return;
            pending[name] = value;
            writer.Change(0, Timeout.Infinite);
        }
    }

    /// <summary>밀린 내용을 파일에 쓴다. 남은 것이 없으면 true.</summary>
    bool WritePending()
    {
        bool left;
        string? before, after;
        lock (disk)
        {
            before = Warning;
            KeyValuePair<string, object>[] work;
            lock (gate) work = [.. pending];
            var ok = true;
            foreach (var (name, value) in work)
            {
                if (!Write(name, value)) { ok = false; continue; }
                lock (gate)
                    if (pending.TryGetValue(name, out var latest) && latest == value) pending.Remove(name);
            }
            lock (gate)
            {
                failed = !ok;
                left = pending.Count > 0;
                if (left && !closed) writer.Change(ok ? 0 : RetryMs, Timeout.Infinite);
            }
            after = Warning;
        }
        if (after != before) Changed();
        return !left;
    }

    bool Write(string name, object value)
    {
        try
        {
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, name);
            bool mine;
            lock (gate) mine = ours.Contains(name);
            if (!mine && File.Exists(path))
            {
                // 켤 때는 없던 파일이 나타났다(늦게 연결된 드라이브 등). 읽은 적 없는 내용이므로 덮어쓰지 않는다.
                lock (gate) untouched.Add(name);
                return true;
            }
            // 쓰다가 PC가 꺼져도 옛 파일이나 새 파일 중 하나는 온전히 남게 한다.
            using (var file = File.Create(path + ".tmp"))
            {
                JsonSerializer.Serialize(file, value, value.GetType(), Json.Options);
                file.Flush(true);
            }
            File.Move(path + ".tmp", path, mine);
            lock (gate) ours.Add(name);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>밀린 저장을 지금 끝낸다. 막혀 있으면 잠시 다시 시도해 보고, 끝내 못 쓰면 false.</summary>
    public bool Flush()
    {
        for (var until = Environment.TickCount64 + WaitMs; ; Thread.Sleep(100))
        {
            if (WritePending()) return true;
            if (Environment.TickCount64 >= until) return false;
        }
    }

    /// <summary>밀린 저장을 끝내고 폴더를 놓아준다.</summary>
    public void Dispose()
    {
        if (closed) return;
        Flush();
        lock (gate)
        {
            closed = true;
            pending.Clear();
        }
        writer.Dispose();
        owner?.Dispose();
    }
}
