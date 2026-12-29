using DisasterCoffee.Core;

namespace DisasterCoffee.Server;

/// <summary>한 게임의 실력. Score는 이긴 상대의 비율 평균이라 100이면 늘 1등, 0이면 늘 꼴찌다.</summary>
public sealed record Skill(int Played, int Score);
/// <summary>Skills는 GameKind 순서이고, 직접 해 본 적 없는 게임은 null이다.</summary>
public sealed record PlayerStats(string Name, int Played, int Wins, int Coffees, Skill?[] Skills, int Kneels, ScoreRange?[] Scores);
public sealed record ScoreRange(int Count, int High, int Low, double Average);

public static class Stats
{
    /// <summary>커피와 판수는 모두 세고, 1등과 실력은 직접 플레이한 판만 센다.</summary>
    public static List<PlayerStats> From(IEnumerable<HistoryEntry> history) =>
        [.. history.SelectMany(h => h.Rows.Select(r => (h.Config.Game, h.PleadedBy, h.Replaced, Row: r, Beaten: Beaten(h.Rows, r), First: h.Rows.All(x => x.Damage >= r.Damage))))
            .GroupBy(x => x.Row.Name)
            .Select(g => new PlayerStats(g.Key, g.Count(), g.Count(x => x.First && !x.Row.Auto), g.Count(x => x.Row.Penalty && !x.Replaced),
                [.. Enum.GetValues<GameKind>().Select(k => g.Where(x => x.Game == k && !x.Row.Auto).ToList() is { Count: > 0 } own
                    ? new Skill(own.Count, (int)Math.Round(own.Average(x => x.Beaten) * 100)) : null)],
                g.Count(x => x.PleadedBy == x.Row.Name),
                [.. Enum.GetValues<GameKind>().Select(k => Range(g.Where(x => x.Game == k).Select(x => x.Row.Score).OfType<int>().ToArray()))]))
            .OrderByDescending(p => p.Wins).ThenBy(p => p.Coffees).ThenBy(p => p.Name, StringComparer.Ordinal)];

    static ScoreRange? Range(int[] scores) => scores.Length == 0 ? null :
        new(scores.Length, scores.Max(), scores.Min(), scores.Average());

    /// <summary>이긴 상대의 비율. 벌점이 같으면 반만 이긴 것으로 친다.</summary>
    static double Beaten(List<HistoryRow> rows, HistoryRow me) =>
        (rows.Count(x => x.Damage > me.Damage) + (rows.Count(x => x.Damage == me.Damage) - 1) / 2.0) / (rows.Count - 1);
}
