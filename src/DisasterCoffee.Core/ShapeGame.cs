namespace DisasterCoffee.Core;

/// <summary>도형 그리기. 10초 안에 한 번에 그린 선이 정해진 도형에 가까울수록 점수가 높고, 가장 낮은 사람이 담당이 된다.</summary>
public sealed class ShapeGame : IRound
{
    /// <summary>종이 한 변의 길이. 좌표는 0~Size 정수다.</summary>
    public const int Size = 1000;
    public const int DrawMs = 10000;
    public const int MaxPoints = 400;
    /// <summary>점을 찍거나 살짝 그은 것은 실수로 보고 받지 않는다. 각도기는 4도쯤이다.</summary>
    public double MinLength => Vsem != null ? 10 : config.Shape == Shape.Angle ? 30 : 150;
    /// <summary>각도기: 가운데에서 끝점까지의 길이.</summary>
    const double Arm = 400;
    const double MinRadius = 80, MinLine = 400;
    /// <summary>직선이 아닌 도형에서 AI가 받을 수 있는 가장 높은 점수(1이 만점).</summary>
    const double AiBest = .9;
    const int FullScore = 10000, Samples = 96;

    readonly MatchConfig config;
    readonly Rng tieRng;
    readonly (int Ms, (double X, double Y)[] Stroke)[] ai;
    readonly int[] scores;
    readonly (double X, double Y)[]?[] strokes, ideals;
    readonly double[] angles;
    IReadOnlyList<RankEntry>? ranking;

    public IReadOnlyList<string> Ids { get; }
    /// <summary>움직이는 캔버스가 처음 움직이는 방향(라디안). 모두에게 같다.</summary>
    public double Phase { get; }
    /// <summary>각도기: 제시한 각도(도).</summary>
    public int Target { get; }
    public VsemQuestion? Vsem { get; }
    public IReadOnlyList<(string Id, int Damage)> Standing => [.. Ids.Select((id, i) => (id, FullScore - scores[i]))];

    public ShapeGame(MatchConfig config, IReadOnlyList<string> ids, byte[] seed)
    {
        if (config.Validate(ids.Count) is { } error) throw new ArgumentException(error);
        this.config = config;
        Ids = ids;
        tieRng = new Rng(seed, "tie");
        if (config.Shape == Shape.Vsem) Vsem = VsemQuestion.Create(new Rng(seed, "vsem"));
        Phase = new Rng(seed, "canvas").Range(0, Math.Tau);
        // 0, 360, 720도 근처는 움직이지 않은 것과 비슷하므로 내지 않는다.
        var pick = new Rng(seed, "angle");
        do Target = 1 + pick.Next(config.AngleMax - 1); while (Math.Abs(Math.IEEERemainder(Target, 360)) < 10);
        var rng = new Rng(seed, "shape-ai");
        ai = [.. ids.Select(_ => (4000 + rng.Next(5000), AiStroke(rng)))];
        scores = new int[ids.Count];
        angles = new double[ids.Count];
        strokes = new (double, double)[]?[ids.Count];
        ideals = new (double, double)[]?[ids.Count];
    }

    public bool Drawn(int i) => strokes[i] != null;
    /// <summary>100분의 1점 단위. 그리지 않았으면 0점.</summary>
    public int ScoreOf(int i) => scores[i];
    /// <summary>각도기: 돌린 각도(도). 다른 도형이거나 돌리지 않았으면 null.</summary>
    public double? AngleOf(int i) => config.Shape == Shape.Angle && Drawn(i) ? Math.Round(angles[i], 1) : null;
    /// <summary>결과 화면에 보여줄 x, y가 번갈아 나오는 좌표.</summary>
    public int[]? StrokeOf(int i) => Flat(strokes[i]);
    /// <summary>그린 선에 가장 잘 맞는 반듯한 도형. 점수가 왜 그런지 겹쳐 보여준다.</summary>
    public int[]? IdealOf(int i) => Flat(ideals[i]);
    static int[]? Flat((double X, double Y)[]? p) => p?.SelectMany(q => new[] { (int)Math.Round(q.X), (int)Math.Round(q.Y) }).ToArray();
    public double? LengthNmOf(int i) => Vsem is { } q && strokes[i] is [var a, var b]
        ? Math.Round(q.ToNm(double.Hypot(b.X - a.X, b.Y - a.Y)), 2) : null;
    public bool AllDrawn => strokes.All(s => s != null);

    /// <summary>처음 낸 그림 하나만 받는다.</summary>
    public bool Submit(int i, IReadOnlyList<(double X, double Y)> points)
    {
        if (strokes[i] != null || points.Count > MaxPoints) return false;
        if (Vsem is { } q)
        {
            if (points is not [var a, var b] || !q.Inside(a) || !q.Inside(b)) return false;
            var distance = double.Hypot(b.X - a.X, b.Y - a.Y);
            if (distance < MinLength) return false;
            strokes[i] = [a, b];
            ideals[i] = q.Ideal(a, b, distance);
            scores[i] = q.Score(q.ToNm(distance));
            return true;
        }
        if (points.Count < 3 || Resample(points) is not { } even) return false;
        strokes[i] = even;
        var (score, ideal) = Grade(even);
        scores[i] = (int)Math.Round(FullScore * Math.Clamp(score, 0, 1));
        ideals[i] = ideal;
        if (config.Shape == Shape.Angle)
        {
            var turned = Turned(even);
            angles[i] = Math.Abs(turned) * 360 / Math.Tau;
            strokes[i] = Dial(turned);
        }
        return true;
    }

    (double Score, (double, double)[] Ideal) Grade((double X, double Y)[] even) =>
        config.Shape == Shape.Angle ? ScoreAngle(even) : config.Shape == Shape.Line ? ScoreLine(even) : ScoreClosed(even, config.Shape == Shape.Square);

    public bool AiStep(int i, double elapsedMs) => elapsedMs >= ai[i].Ms && Submit(i, ai[i].Stroke);

    public IReadOnlyList<RankEntry> Ranking(TieBreak? tie = null) => ranking ??=
        [.. Standings.Order(this, config.PenaltyCount, tieRng, tie).Select(x =>
            new RankEntry(x.Id, FullScore - scores[Ids.ToList().IndexOf(x.Id)], x.Penalty, x.Tied, new Dictionary<HazardKind, int>(), 0))];

    /// <summary>빠르게 그린 곳과 느리게 그린 곳이 똑같이 반영되도록 선 위에 같은 간격으로 점을 다시 찍는다. 너무 짧으면 null.</summary>
    (double X, double Y)[]? Resample(IReadOnlyList<(double X, double Y)> p)
    {
        var at = new double[p.Count];
        for (var i = 1; i < p.Count; i++) at[i] = at[i - 1] + double.Hypot(p[i].X - p[i - 1].X, p[i].Y - p[i - 1].Y);
        if (!(at[^1] >= MinLength)) return null;
        var even = new (double X, double Y)[Samples];
        for (int n = 0, i = 1; n < Samples; n++)
        {
            var d = at[^1] * n / (Samples - 1);
            while (i < p.Count - 1 && at[i] < d) i++;
            var t = at[i] > at[i - 1] ? Math.Clamp((d - at[i - 1]) / (at[i] - at[i - 1]), 0, 1) : 0;
            even[n] = (p[i - 1].X + (p[i].X - p[i - 1].X) * t, p[i - 1].Y + (p[i].Y - p[i - 1].Y) * t);
        }
        return even;
    }

    /// <summary>중심에서 잰 거리. 원이면 보통 거리, angle만큼 돌아간 정사각형이면 변까지의 거리라서 반듯한 도형 위에서는 늘 같다.</summary>
    static double Reach(double x, double y, bool square, double angle) => !square ? double.Hypot(x, y)
        : Math.Max(Math.Abs(x * Math.Cos(angle) + y * Math.Sin(angle)), Math.Abs(y * Math.Cos(angle) - x * Math.Sin(angle)));

    static (double Uneven, double Radius) Fit((double X, double Y)[] p, double cx, double cy, bool square, double angle)
    {
        double sum = 0, squares = 0;
        foreach (var (x, y) in p)
        {
            var d = Reach(x - cx, y - cy, square, angle);
            sum += d;
            squares += d * d;
        }
        var r = sum / p.Length;
        return (Math.Sqrt(Math.Max(0, squares / p.Length - r * r)) / r, r);
    }

    /// <summary>가장 잘 맞는 원이나 정사각형을 찾아, 거기서 벗어난 만큼과 한 바퀴에 모자라거나 넘친 만큼 깎는다.</summary>
    static (double, (double, double)[]) ScoreClosed((double X, double Y)[] p, bool square)
    {
        double mx = p.Average(q => q.X), my = p.Average(q => q.Y), size = Fit(p, mx, my, false, 0).Radius;
        (double Uneven, double Radius) best = (double.MaxValue, 0);
        double cx = mx, cy = my, angle = 0;
        for (var start = 0; start < (square ? 6 : 1); start++)
        {
            double x = mx, y = my, a = start * Math.PI / 12;
            var here = Fit(p, x, y, square, a);
            for (var step = .2; step > .0005;)
            {
                var moved = false;
                foreach (var (dx, dy, da) in (ReadOnlySpan<(double, double, double)>)[(1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1)])
                {
                    double nx = x + dx * step * size, ny = y + dy * step * size, na = a + da * step;
                    // 중심이 멀리 달아나면 직선도 아주 큰 원의 일부가 되어 버린다.
                    if (double.Hypot(nx - mx, ny - my) > size) continue;
                    var next = Fit(p, nx, ny, square, na);
                    if (next.Uneven >= here.Uneven) continue;
                    (here, x, y, a, moved) = (next, nx, ny, na, true);
                }
                if (!moved) step /= 2;
            }
            if (here.Uneven < best.Uneven) (best, cx, cy, angle) = (here, x, y, a);
        }
        var turned = 0.0;
        for (var i = 1; i < p.Length; i++)
            turned += Math.IEEERemainder(Math.Atan2(p[i].Y - cy, p[i].X - cx) - Math.Atan2(p[i - 1].Y - cy, p[i - 1].X - cx), Math.Tau);
        // 10도까지 모자라거나 겹친 것은 봐준다.
        var gap = Math.Max(0, Math.Abs(Math.Tau - Math.Abs(turned)) - Math.PI / 18) / Math.Tau;
        var corners = square ? 4 : 48;
        var ideal = Enumerable.Range(0, corners + 1).Select(i =>
        {
            var a = angle + Math.PI / 4 + Math.Tau * i / corners;
            var d = best.Radius * (square ? Math.Sqrt(2) : 1);
            return (cx + d * Math.Cos(a), cy + d * Math.Sin(a));
        }).ToArray();
        return (best.Radius < MinRadius ? 0 : 1 - (square ? 4 : 3) * best.Uneven - 1.5 * gap, ideal);
    }

    /// <summary>가장 잘 맞는 직선에서 벗어난 만큼과 되돌아간 만큼 깎는다. 짧은 선은 쉬우므로 받지 않는다.</summary>
    static (double, (double, double)[]) ScoreLine((double X, double Y)[] p)
    {
        double mx = p.Average(q => q.X), my = p.Average(q => q.Y);
        double xx = p.Sum(q => (q.X - mx) * (q.X - mx)), yy = p.Sum(q => (q.Y - my) * (q.Y - my)), xy = p.Sum(q => (q.X - mx) * (q.Y - my));
        var a = Math.Atan2(2 * xy, xx - yy) / 2;
        double ux = Math.Cos(a), uy = Math.Sin(a);
        var along = p.Select(q => (q.X - mx) * ux + (q.Y - my) * uy).ToArray();
        double from = along.Min(), to = along.Max(), length = to - from;
        var off = Math.Sqrt(p.Average(q => Math.Pow((q.Y - my) * ux - (q.X - mx) * uy, 2)));
        var walked = Enumerable.Range(1, p.Length - 1).Sum(i => double.Hypot(p[i].X - p[i - 1].X, p[i].Y - p[i - 1].Y));
        return (length < MinLine ? 0 : 1 - 20 * off / length - Math.Max(0, walked / length - 1.05),
            [(mx + from * ux, my + from * uy), (mx + to * ux, my + to * uy)]);
    }

    /// <summary>오른쪽을 보던 선을 끝점이 지나간 길을 따라 돌린 각도(라디안). 두 바퀴도 이어서 센다.</summary>
    static double Turned((double X, double Y)[] p)
    {
        double turned = 0;
        foreach (var (x, y) in p) turned += Math.IEEERemainder(Math.Atan2(y - 500, x - 500) - turned, Math.Tau);
        return turned;
    }

    static (double, double) Around(double angle, double radius) => (500 + radius * Math.Cos(angle), 500 + radius * Math.Sin(angle));

    /// <summary>1도 어긋날 때마다 2점을 깎는다. 어느 쪽으로 돌려도 된다.</summary>
    (double, (double, double)[]) ScoreAngle((double X, double Y)[] p)
    {
        var turned = Turned(p);
        var target = Target * Math.Tau / 360 * (turned < 0 ? -1 : 1);
        return (1 - Math.Abs(turned - target) * 360 / Math.Tau / 50, [(500, 500), Around(target, Arm)]);
    }

    /// <summary>처음 선, 돌린 선, 돌린 만큼 감긴 호를 한 줄로 이은 그림.</summary>
    static (double, double)[] Dial(double turned) =>
        [Around(0, Arm), (500, 500), Around(turned, Arm), .. Enumerable.Range(0, 61).Select(i => turned * (60 - i) / 60).Select(a => Around(a, 100 + 12 * Math.Abs(a)))];

    /// <summary>너무 잘 그린 그림(직선 빼고)은 버리고 다시 그린다.</summary>
    (double, double)[] AiStroke(Rng rng)
    {
        if (Vsem != null) return Vsem.AiStroke(rng, config.Ai);
        while (true)
        {
            var stroke = config.Shape == Shape.Angle ? Turn(rng) : Wobbly(rng);
            if (config.Shape == Shape.Line || Grade(Resample(stroke)!).Score <= AiBest) return stroke;
        }
    }

    /// <summary>각도기를 비슷하게 돌린 끝점의 길</summary>
    (double, double)[] Turn(Rng rng)
    {
        var off = config.Ai switch { AiLevel.Novice => 25, AiLevel.Normal => 16, _ => 10 } * (config.HideLine ? 1.4 : 1) * rng.Range(.2, 1);
        var made = Target + (Target < 45 || rng.Next(2) == 0 ? off : -off);
        var way = rng.Next(2) == 0 ? 1 : -1;
        return [.. Enumerable.Range(0, 120).Select(i => Around(way * made * i / 119 * Math.Tau / 360, Arm))];
    }

    /// <summary>AI가 그릴 삐뚤빼뚤한 도형. 방해 설정이 켜지면 사람처럼 더 흔들린다.</summary>
    (double, double)[] Wobbly(Rng rng)
    {
        var shake = (config.Shape, config.Ai) switch
            {
                (Shape.Line, AiLevel.Novice) => .1, (Shape.Line, AiLevel.Normal) => .06, (Shape.Line, _) => .03,
                (Shape.Circle, AiLevel.Novice) => .16, (Shape.Circle, AiLevel.Normal) => .11, (Shape.Circle, _) => .07,
                (_, AiLevel.Novice) => .12, (_, AiLevel.Normal) => .085, _ => .055,
            }
            * (config.HideLine ? 1.4 : 1) * (config.MoveCanvas ? 1.6 : 1) * rng.Range(.5, 1.5);
        var waves = Enumerable.Range(1, 5).Select(n => (N: n * .5 + .5, Size: shake * rng.Range(.2, 1) / Math.Sqrt(n), At: rng.Range(0, Math.Tau))).ToArray();
        double Wave(double a) => waves.Sum(w => w.Size * Math.Sin(w.N * a + w.At));
        double radius = rng.Range(220, 330), from = rng.Range(0, Math.Tau), turn = Math.Tau * (1 + shake * rng.Range(-1, 1)), tilt = rng.Range(-.15, .15);
        return [.. Enumerable.Range(0, 120).Select(i =>
        {
            var t = i / 119.0;
            double x, y;
            if (config.Shape == Shape.Line) (x, y) = ((t * 2 - 1) * radius, Wave(t * Math.Tau) * radius * .3);
            else
            {
                double a = turn * t, r = radius * (1 + Wave(a)) / (config.Shape == Shape.Square ? Reach(Math.Cos(from + a), Math.Sin(from + a), true, 0) : 1);
                (x, y) = (r * Math.Cos(from + a), r * Math.Sin(from + a));
            }
            return (500 + x * Math.Cos(tilt) - y * Math.Sin(tilt), 500 + x * Math.Sin(tilt) + y * Math.Cos(tilt));
        })];
    }
}
