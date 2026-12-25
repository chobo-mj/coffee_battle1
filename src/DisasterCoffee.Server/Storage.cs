using System.Text.Json;
using DisasterCoffee.Core;

namespace DisasterCoffee.Server;

public sealed record Profile(string Id, string Name, bool Enabled, int? Skin = null, int? Color = null);
public sealed record Settings(int Version, MatchConfig Config, List<Profile> Roster)
{
    /// <summary>기본 설정값을 바꾸면 올린다. 옛 파일은 명단만 이어 쓰고 설정은 새 기본값으로 시작한다.</summary>
    public const int Current = 2;
}
public sealed record HistoryRow(string Name, int Damage, bool Penalty, bool Tied, int Handovers, int? StopMs = null, int? Score = null, bool Auto = false);
public sealed record HistoryEntry(string RoundId, DateTime AtUtc, string Status, MatchConfig Config, string Commit, string Seed, List<HistoryRow> Rows);

/// <summary>방장 PC의 로컬 파일 저장. 실패하면 메모리로만 동작하고 Warning에 이유를 남긴다.</summary>
public sealed class Storage(string directory)
{
    const int KeepDays = 30;
    readonly Lock gate = new();
    readonly HashSet<string> unsaved = [];
    List<HistoryEntry> history = [];
    string? broken;

    public string? Warning { get { lock (gate) return unsaved.Count > 0 ? "파일 저장에 실패했어요. 프로그램을 끄면 명단과 기록이 사라져요." : broken; } }
    public IReadOnlyList<HistoryEntry> History { get { lock (gate) return [.. history]; } }

    public Settings Load()
    {
        history = [.. (Read<List<HistoryEntry>>("history.json") ?? []).Where(h => h.AtUtc > DateTime.UtcNow.AddDays(-KeepDays))];
        return Read<Settings>("settings.json") is { Config: not null, Roster: not null } s ? s.Version < Settings.Current ? s with { Config = new() } : s : new(Settings.Current, new(), []);
    }

    public void Save(Settings settings) => Write("settings.json", settings);

    public void Add(HistoryEntry entry)
    {
        lock (gate)
        {
            if (history.Any(h => h.RoundId == entry.RoundId)) return;
            history.Insert(0, entry);
            Write("history.json", history);
        }
    }

    public void ClearHistory()
    {
        lock (gate)
        {
            history = [];
            Write("history.json", history);
        }
    }

    T? Read<T>(string name) where T : class
    {
        var path = Path.Combine(directory, name);
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllBytes(path), Json.Options) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            // 손상된 원본을 덮어쓰지 않도록 옆에 보관한다.
            try { File.Copy(path, path + ".broken", true); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
            broken = $"{name}을 읽지 못했어요. 원본은 {name}.broken 으로 보관했어요.";
            return null;
        }
    }

    void Write<T>(string name, T value)
    {
        lock (gate)
        {
            try
            {
                Directory.CreateDirectory(directory);
                var path = Path.Combine(directory, name);
                File.WriteAllBytes(path + ".tmp", JsonSerializer.SerializeToUtf8Bytes(value, Json.Options));
                File.Move(path + ".tmp", path, true);
                unsaved.Remove(name);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                unsaved.Add(name);
            }
        }
    }
}
