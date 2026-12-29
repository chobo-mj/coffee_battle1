namespace DisasterCoffee.Core;

/// <summary>모든 점수를 0.01점 단위로 한 번만 반올림한다. 순위와 화면에 같은 합계를 쓴다.</summary>
public sealed class Scoreboard : IStanding
{
    public sealed record Entry(string Id, int Score, int Total);

    public static int Points(GameKind game, int damage, int count) => game switch
    {
        GameKind.Disaster => 10000 - 300 * damage,
        GameKind.Race => 10000 - (int)Math.Round(3000m * (damage - 1) / (count - 1), MidpointRounding.AwayFromZero),
        GameKind.Shape => 10000 - damage,
        _ => throw new ArgumentOutOfRangeException(nameof(game)),
    };

    public IReadOnlyList<Entry> Rows { get; }
    public IReadOnlyList<(string Id, int Damage)> Standing { get; }

    public Scoreboard(GameKind game, IStanding round, Scoreboard? previous)
    {
        var input = round.Standing;
        Rows = [.. input.Select(row =>
        {
            var score = Points(game, row.Damage, input.Count);
            return new Entry(row.Id, score, score + (previous?.Get(row.Id).Total ?? 0));
        })];
        // Standings는 큰 값이 불리하므로 합계의 부호만 뒤집는다. 명단 순서는 시드 재현용으로 보존한다.
        Standing = [.. Rows.Select(x => (x.Id, -x.Total))];
    }

    public Entry Get(string id) => Rows.Single(x => x.Id == id);
}
