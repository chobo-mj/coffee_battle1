namespace DisasterCoffee.Core;

/// <summary>담당 경계에서 동점인 사람끼리 하는 7초 맞추기. 7초에서 먼 사람이 담당이 된다.</summary>
public sealed class TieBreak
{
    public const int TargetMs = 7000, LimitMs = 10000;
    /// <summary>경기 끝에 대시를 누르던 손이 실수로 멈추지 않게, 시작 직후 입력은 버린다.</summary>
    public const int IgnoreMs = 1000;

    readonly int[] aiStops;
    readonly int?[] stops;

    public IReadOnlyList<string> Ids { get; }

    public TieBreak(IReadOnlyList<string> ids, byte[] seed, AiLevel level)
    {
        Ids = ids;
        stops = new int?[ids.Count];
        var rng = new Rng(seed, "tiebreak");
        var spread = level switch { AiLevel.Novice => 900, AiLevel.Normal => 400, _ => 200 };
        // 두 난수의 합이라 7초 근처가 가장 잦고 spread를 넘지 않는다.
        aiStops = [.. ids.Select(_ => TargetMs + (int)Math.Round(spread * (rng.NextDouble() + rng.NextDouble() - 1)))];
    }

    public int IndexOf(string id) => Ids.TakeWhile(x => x != id).Count() is var i && i < Ids.Count ? i : -1;
    public int? StopOf(int i) => stops[i];
    public bool Finished(double elapsedMs) => elapsedMs >= LimitMs || stops.All(s => s != null);

    /// <summary>처음 누른 한 번만 기록한다.</summary>
    public bool Stop(int i, int ms)
    {
        if (stops[i] != null || ms < IgnoreMs || ms >= LimitMs) return false;
        stops[i] = ms;
        return true;
    }

    /// <summary>AI가 맡은 자리. 정해 둔 시각이 이미 지난 뒤에 넘겨받았다면 지금 누른 것으로 한다. 서버가 멈춰서(stalledMs) 지나친 것은 제때 누른 것으로 친다.</summary>
    public bool AiStep(int i, double elapsedMs, double stalledMs = 0) =>
        elapsedMs >= aiStops[i] && Stop(i, elapsedMs - aiStops[i] < 200 + stalledMs ? aiStops[i] : (int)elapsedMs);

    /// <summary>7초와의 차이. 끝까지 누르지 않으면 가장 먼 7초로 친다.</summary>
    public int Miss(string id) => stops[IndexOf(id)] is { } ms ? Math.Abs(ms - TargetMs) : TargetMs;
}
