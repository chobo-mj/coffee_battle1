namespace DisasterCoffee.Core;

/// <summary>
/// 경기 시작 전에 재난 전체를 만든다. 입력은 난수·설정·인원뿐이라 특정 참가자를 노릴 수 없다.
/// </summary>
public static class DisasterScheduler
{
    const double Grid = 32;          // 일반 이동으로 0.2초에 가는 거리
    const int Slice = 6;             // 0.2초
    public const double MinSafeArea = 0.20, MinSafeAreaHard = 0.12;
    public const double MinEscape = 0.90, MinEscapeHard = 0.80;

    public static List<Hazard> Create(Rng rng, MatchConfig cfg, int players)
    {
        var (w, h) = Rules.MapSize(players);
        int first = Rules.CountdownTicks, end = (cfg.DurationSeconds - 2) * Rules.Hz, length = end - first;
        var list = new List<Hazard> { Flood(rng, cfg, w, h, first, end) };
        HazardKind last = default;
        var repeat = 0;
        double t = first + 10;
        while (t < end)
        {
            var p = (t - first) / length;
            var (maxKinds, lo, hi) = p < .20 ? (1, 1.8, 2.6) : p < .45 ? (2, 1.6, 2.4) : p < .80 ? (2, 1.2, 2.0) : (3, .9, 1.5);
            var kinds = new List<HazardKind>();
            var count = p < .20 ? 1 : 1 + rng.Next(maxKinds);
            while (kinds.Count < count)
            {
                var k = (HazardKind)rng.Next(5);
                if (kinds.Contains(k) || (k == last && repeat >= 2)) continue;
                kinds.Add(k);
            }
            foreach (var k in kinds)
            {
                repeat = k == last ? repeat + 1 : 1;
                last = k;
                Add(rng, cfg, list, k, w, h, (int)t, end, p);
            }
            var pace = cfg.Difficulty switch { Difficulty.Easy => 1.3, Difficulty.Hard => .8, _ => 1 };
            t += Vary(rng, cfg, lo, hi) * pace * Rules.Hz;
        }
        list = [.. list.OrderBy(x => x.Warn)];
        return [.. list.Select((x, i) => x with { Id = i + 1 })];
    }

    /// <summary>운 요소가 낮으면 중간값 근처로, 높으면 전체 범위로 흔들린다.</summary>
    static double Vary(Rng rng, MatchConfig cfg, double lo, double hi) =>
        (lo + hi) / 2 + (rng.NextDouble() - .5) * (hi - lo) * cfg.Luck / 100.0;

    static void Add(Rng rng, MatchConfig cfg, List<Hazard> list, HazardKind kind, double w, double h, int warn, int end, double p)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            // 뒤쪽 시도일수록 규모를 줄여 회피 가능한 패턴을 찾는다.
            var size = attempt < 4 ? 1 : 1 - (attempt - 3) * .18;
            var candidate = Make(rng, cfg, list[0], kind, w, h, warn, size, p);
            if (candidate.Any(x => x.End > end)) return;
            list.AddRange(candidate);
            if (IsFair(list, cfg, w, h, warn)) return;
            list.RemoveRange(list.Count - candidate.Count, candidate.Count);
        }
    }

    static List<Hazard> Make(Rng rng, MatchConfig cfg, Hazard flood, HazardKind kind, double w, double h, int warn, double size, double p)
    {
        var area = w * h / (960 * 640);
        var amount = size * (cfg.Difficulty switch { Difficulty.Easy => .8, Difficulty.Hard => 1.6, _ => 1.25 }) * (.8 + .5 * p);
        // 안전 구역이 줄어든 뒤에는 그 안에 떨어뜨린다. 구역은 이미 공개된 정보다.
        var zone = flood.ZoneAt(warn);
        double X() => rng.Range(zone.X0, zone.X1);
        double Y() => rng.Range(zone.Y0, zone.Y1);
        int Count(double lo, double hi) => Math.Max(1, (int)Math.Round(rng.Range(lo, hi) * area * amount));
        int start, n;
        var made = new List<Hazard>();
        switch (kind)
        {
            case HazardKind.Meteor:
                start = warn + 36;
                n = Count(3, 6);
                for (var i = 0; i < n; i++)
                    made.Add(new() { Kind = kind, Warn = warn, Start = start, End = start + 8, X = X(), Y = Y(), R = Vary(rng, cfg, 50, 85) });
                break;
            case HazardKind.Laser:
                start = warn + 30;
                n = Math.Min(3, Count(.7, 1.8));
                for (var i = 0; i < n; i++)
                    made.Add(new()
                    {
                        Kind = kind, Warn = warn, Start = start, End = start + (int)(Vary(rng, cfg, 1.2, 2.2) * Rules.Hz),
                        X = X(), Y = Y(), R = Vary(rng, cfg, 8, 12), Angle = rng.Range(0, Math.PI),
                        Omega = (rng.Next(2) * 2 - 1) * Vary(rng, cfg, 15, 60) * Math.PI / 180,
                    });
                break;
            case HazardKind.Lightning:
                start = warn + 24;
                n = Math.Min(5, Count(1.5, 3.2));
                for (var i = 0; i < n; i++)
                    made.Add(new() { Kind = kind, Warn = warn, Start = start, End = start + 6, X = X(), Y = Y(), R = Vary(rng, cfg, 15, 24), Angle = rng.Next(2) * Math.PI / 2 });
                break;
            case HazardKind.Floor:
                start = warn + 45;
                int cols = (int)Math.Round(w / Hazard.Cell), rows = (int)Math.Round(h / Hazard.Cell);
                var all = Enumerable.Range(0, cols * rows).ToList();
                rng.Shuffle(all);
                n = Math.Max(3, (int)(all.Count * Math.Min(.35, rng.Range(.12, .25) * amount)));
                made.Add(new()
                {
                    Kind = kind, Warn = warn, Start = start, End = start + (int)(Vary(rng, cfg, 2, 3.5) * Rules.Hz),
                    MapW = w, MapH = h, Cells = [.. all.Take(n).Order()],
                });
                break;
            default:
                start = warn + 30;
                var a = rng.Range(0, Math.PI * 2);
                var force = Vary(rng, cfg, 45, 70);
                made.Add(new() { Kind = kind, Warn = warn, Start = start, End = start + (int)(Vary(rng, cfg, 2, 3) * Rules.Hz), Angle = a, Fx = Math.Cos(a) * force, Fy = Math.Sin(a) * force });
                break;
        }
        return made;
    }

    /// <summary>후반부에 바깥에서 커피가 차올라 안전 구역이 줄어든다.</summary>
    static Hazard Flood(Rng rng, MatchConfig cfg, double w, double h, int first, int end)
    {
        var k = cfg.Difficulty switch { Difficulty.Easy => .62, Difficulty.Hard => .45, _ => .52 };
        var start = first + (end - first) / 2;
        double zw = w * k, zh = h * k;
        return new()
        {
            Kind = HazardKind.Flood, Warn = start - 90, Start = start, End = end, Full = first + (int)((end - first) * .9),
            MapW = w, MapH = h, W = zw, H = zh, X = rng.Range(0, w - zw), Y = rng.Range(0, h - zh),
        };
    }

    static bool IsFair(List<Hazard> hazards, MatchConfig cfg, double w, double h, int warn)
    {
        var (safe, escape) = Measure(hazards, w, h, warn);
        return cfg.Difficulty == Difficulty.Hard
            ? safe >= MinSafeAreaHard && escape >= MinEscapeHard
            : safe >= MinSafeArea && escape >= MinEscape;
    }

    /// <summary>
    /// 시간 확장 격자를 뒤에서부터 훑는다.
    /// Safe: 구역 대비 최소 안전 면적 비율. Escape: 예고 순간 안전한 칸 중, 걷기만으로 끝까지 무피해가 가능한 칸의 비율.
    /// </summary>
    public static (double Safe, double Escape) Measure(IReadOnlyList<Hazard> hazards, double w, double h, int from)
    {
        int cols = (int)(w / Grid), rows = (int)(h / Grid);
        var near = hazards.Where(x => x.Damages && x.Kind != HazardKind.Flood && x.End > from && x.Warn <= from).ToArray();
        if (near.Length == 0) return (1, 1);
        var gusts = hazards.Where(x => x.Kind == HazardKind.Gust && x.End > from && x.Warn <= from).ToArray();
        var zone = hazards.First(x => x.Kind == HazardKind.Flood);
        var slices = (near.Max(x => x.End) - from) / Slice + 1;
        var ok = new bool[cols * rows];
        var next = new bool[cols * rows];
        Array.Fill(next, true);
        var minSafe = 1.0;
        var escape = 1.0;
        for (var s = slices; s >= 0; s--)
        {
            var t = from + s * Slice;
            int inside = 0, safe = 0, good = 0;
            // 바람을 거슬러 걸으면 절반 속도이므로 두 조각에 한 칸만 움직인다고 본다.
            var canMove = s % 2 == 0 || !gusts.Any(g => g.IsActive(t));
            for (var j = 0; j < rows; j++)
                for (var i = 0; i < cols; i++)
                {
                    double x = (i + .5) * w / cols, y = (j + .5) * h / rows;
                    var c = j * cols + i;
                    ok[c] = false;
                    if (zone.Distance(x, y, t + Slice) < Rules.HurtRadius) continue;
                    inside++;
                    var free = true;
                    foreach (var n in near)
                    {
                        for (var k = 0; k < Slice && free; k += 2)
                            if (n.IsActive(t + k) && n.Distance(x, y, t + k) < Rules.Radius) free = false;
                        if (!free) break;
                    }
                    if (!free) continue;
                    safe++;
                    ok[c] = next[c] || (canMove && ((i > 0 && next[c - 1]) || (i < cols - 1 && next[c + 1]) || (j > 0 && next[c - cols]) || (j < rows - 1 && next[c + cols])));
                    if (ok[c]) good++;
                }
            if (inside > 0) minSafe = Math.Min(minSafe, (double)safe / inside);
            escape = safe > 0 ? (double)good / safe : 0;
            (ok, next) = (next, ok);
        }
        return (minSafe, escape);
    }
}
