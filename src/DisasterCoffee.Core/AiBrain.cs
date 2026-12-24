namespace DisasterCoffee.Core;

/// <summary>공개된 정보만 보고 다음 이동을 고른다. 참가자마다 하나씩 가진다.</summary>
public sealed class AiBrain
{
    static readonly (double X, double Y)[] Directions =
        [(0, 0), .. Enumerable.Range(0, 8).Select(i => (Math.Cos(i * Math.PI / 4), Math.Sin(i * Math.PI / 4)))];

    readonly Rng rng;
    readonly int reactionMin, reactionMax, period, horizon;
    readonly double mistake;
    readonly Dictionary<int, int> noticeAt = [];
    int nextDecision;
    double moveX, moveY, goalX = -1, goalY;
    int goalUntil;

    public AiBrain(Rng rng, AiLevel level)
    {
        this.rng = rng;
        (reactionMin, reactionMax, period, horizon, mistake) = level switch
        {
            AiLevel.Novice => (9, 14, 6, 12, .25),
            AiLevel.Expert => (4, 7, 5, 24, .05),
            _ => (6, 9, 4, 18, .12),
        };
        nextDecision = Rules.CountdownTicks + rng.Next(period);
    }

    public (double X, double Y, bool Dash) Decide(PublicObservation o)
    {
        foreach (var h in o.Hazards)
            if (!noticeAt.ContainsKey(h.Id)) noticeAt[h.Id] = o.Tick + reactionMin + rng.Next(reactionMax - reactionMin + 1);
        if (o.Tick < nextDecision) return (moveX, moveY, false);
        nextDecision = o.Tick + period;

        var known = o.Hazards.Where(h => noticeAt[h.Id] <= o.Tick).ToArray();
        PickGoal(o, known);

        Span<double> cost = stackalloc double[9];
        int best = 0, second = 1;
        for (var i = 0; i < 9; i++)
        {
            cost[i] = Cost(o, known, Directions[i], false) + rng.NextDouble() * .4;
            if (Directions[i] == (moveX, moveY)) cost[i] -= 3;   // 결정을 자주 뒤집으며 제자리에서 떨지 않게 한다
        }
        for (var i = 0; i < 9; i++)
            if (cost[i] < cost[best]) best = i;
        second = best == 0 ? 1 : 0;
        for (var i = 0; i < 9; i++)
            if (i != best && cost[i] < cost[second]) second = i;

        var dash = false;
        if (cost[best] > 50 && o.Tick >= o.Self.DashReady)
        {
            var bestDash = cost[best] - 10;
            for (var i = 1; i < 9; i++)
            {
                var c = Cost(o, known, Directions[i], true);
                if (c < bestDash) { bestDash = c; best = i; dash = true; }
            }
        }
        if (rng.NextDouble() < mistake) { best = second; dash = false; }
        (moveX, moveY) = Directions[best];
        return (moveX, moveY, dash);
    }

    /// <summary>위험이 없을 때 어슬렁거릴 곳. 안전 구역 안에서 고른다.</summary>
    void PickGoal(PublicObservation o, Hazard[] known)
    {
        var z = known.FirstOrDefault(h => h.Kind == HazardKind.Flood)?.ZoneAt(o.Tick + 90) ?? (0, 0, o.W, o.H);
        var outside = goalX < z.X0 + 30 || goalX > z.X1 - 30 || goalY < z.Y0 + 30 || goalY > z.Y1 - 30;
        if (o.Tick < goalUntil && !outside) return;
        goalX = rng.Range(z.X0 + 40, z.X1 - 40);
        goalY = rng.Range(z.Y0 + 40, z.Y1 - 40);
        goalUntil = o.Tick + 45 + rng.Next(60);
    }

    /// <summary>계속 가는 경우와, 조금 가다 멈추는 경우 중 나은 쪽의 비용.</summary>
    double Cost(PublicObservation o, Hazard[] known, (double X, double Y) dir, bool dash)
    {
        var cost = Cost(o, known, dir, dash, horizon);
        if (dir != (0, 0))
            for (var stop = 6; stop < horizon; stop += 6) cost = Math.Min(cost, Cost(o, known, dir, dash, stop));
        return cost;
    }

    double Cost(PublicObservation o, Hazard[] known, (double X, double Y) dir, bool dash, int stop)
    {
        double x = o.Self.X, y = o.Self.Y, cost = 0;
        const int step = 3;
        for (var t = step; t <= horizon; t += step)
        {
            var speed = t > stop ? 0 : dash && t <= Rules.DashTicks ? Rules.DashSpeed : Rules.Speed;
            double vx = dir.X * speed, vy = dir.Y * speed;
            foreach (var h in known)
                if (h.Kind == HazardKind.Gust && h.IsActive(o.Tick + t)) { vx += h.Fx; vy += h.Fy; }
            x = Math.Clamp(x + vx * step * Rules.Dt, Rules.Radius, o.W - Rules.Radius);
            y = Math.Clamp(y + vy * step * Rules.Dt, Rules.Radius, o.H - Rules.Radius);
            foreach (var h in known)
            {
                if (!h.Damages || o.Tick + t >= h.End) continue;
                if (o.Tick + t < h.Start)
                {
                    // 아슬아슬하게 빠져나오는 길보다 일찍 벗어나는 길을 고른다.
                    if (h.Distance(x, y, h.Start) < Rules.HurtRadius + 8) cost += 3;
                    continue;
                }
                var d = h.Distance(x, y, o.Tick + t) - Rules.HurtRadius;
                if (d < 0) cost += 100 + (horizon - t);
                else if (d < 14) cost += (14 - d) * .5;
            }
        }
        foreach (var h in known)
        {
            // 예고만 된 재난: 시작하기 전에 밖으로 나가도록, 깊이 들어가 있을수록 큰 비용을 준다.
            if (!h.Damages || h.Start <= o.Tick + horizon) continue;
            var d = h.Distance(x, y, h.Start) - Rules.HurtRadius - 8;
            if (d < 0) cost += 8 - d * .6;
        }
        double gx = goalX - x, gy = goalY - y;
        cost += Math.Sqrt(gx * gx + gy * gy) * .02;
        foreach (var a in o.Others)
        {
            if (a == o.Self || !a.Alive) continue;
            var d2 = (a.X - x) * (a.X - x) + (a.Y - y) * (a.Y - y);
            if (d2 < 40 * 40) cost += (40 - Math.Sqrt(d2)) * .05;
        }
        return cost;
    }
}
