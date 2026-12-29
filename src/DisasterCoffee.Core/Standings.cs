namespace DisasterCoffee.Core;

/// <summary>한 판의 게임. 게임마다 벌점 매기는 법만 다르고 담당을 정하는 규칙은 같다.</summary>
public interface IStanding
{
    /// <summary>참가자별 벌점. 클수록 커피 담당에 가깝다.</summary>
    IReadOnlyList<(string Id, int Damage)> Standing { get; }
}

public interface IRound : IStanding
{
    IReadOnlyList<RankEntry> Ranking(TieBreak? tie = null);
}

public static class Standings
{
    /// <summary>담당 경계에 걸려 7초 맞추기로 가려야 하는 참가자와 그들이 채울 담당 자리 수. 없으면 비어 있다.</summary>
    public static (IReadOnlyList<string> Ids, int Seats) Tie(IStanding round, int k)
    {
        var damages = round.Standing.Select(x => x.Damage).OrderDescending().ToArray();
        if (damages[k - 1] != damages[k]) return ([], 0);
        return ([.. round.Standing.Where(x => x.Damage == damages[k]).Select(x => x.Id)], k - damages.Count(d => d > damages[k]));
    }

    /// <summary>벌점 내림차순. 담당 경계의 동점은 7초 맞추기 결과로, 그래도 같으면 전용 난수로 가른다.</summary>
    public static List<(string Id, bool Penalty, bool Tied)> Order(IStanding round, int k, Rng tieRng, TieBreak? tie)
    {
        var order = round.Standing.ToList();
        tieRng.Shuffle(order);
        var tied = Tie(round, k).Ids;
        return [.. order.OrderByDescending(x => x.Damage).ThenByDescending(x => tie != null && tied.Contains(x.Id) ? tie.Miss(x.Id) : 0)
            .Select((x, i) => (x.Id, i < k, tied.Contains(x.Id)))];
    }
}
