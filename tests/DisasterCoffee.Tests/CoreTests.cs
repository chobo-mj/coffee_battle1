using DisasterCoffee.Core;

namespace DisasterCoffee.Tests;

public class CoreTests
{
    static readonly byte[] Seed = [.. Enumerable.Range(0, 32).Select(i => (byte)i)];
    static string[] Ids(int n) => [.. Enumerable.Range(1, n).Select(i => $"Unit{i:00}")];
    static byte[] SeedOf(int i) => [.. BitConverter.GetBytes(i), .. new byte[28]];

    static World Empty(int n, MatchConfig? c = null, params Hazard[] hazards)
    {
        var w = new World(c ?? new(), Ids(n), Seed, [.. hazards]);
        for (var i = 0; i < n; i++) w.SetController(i, Controller.Human);
        while (!w.Playing) w.Step();
        return w;
    }
    static Hazard Everywhere(int start, int end) => new() { Id = start, Kind = HazardKind.Meteor, Warn = start, Start = start, End = end, R = 5000 };
    static void Place(World w, int i, double x, double y) { w.Actors[i].X = x; w.Actors[i].Y = y; }

    [Theory] // RULE-01
    [InlineData(30, 2, 1)] [InlineData(45, 10, 9)] [InlineData(60, 50, 1)] [InlineData(60, 50, 49)]
    public void Match_ends_on_time_with_exactly_K(int seconds, int n, int k)
    {
        var w = new World(new() { DurationSeconds = seconds, PenaltyCount = k }, Ids(n), Seed);
        while (!w.Finished) w.Step();
        Assert.Equal((seconds - 2) * Rules.Hz, w.Tick);
        var r = w.Ranking();
        Assert.Equal(k, r.Count(x => x.Penalty));
        Assert.Equal(r.Select(x => x.Damage).OrderDescending(), r.Select(x => x.Damage));
        var before = w.Actors.Sum(a => a.Damage);
        w.Step();
        Assert.Equal(before, w.Actors.Sum(a => a.Damage));
        Assert.Same(r, w.Ranking());
    }

    [Theory]
    [InlineData(1, 1, 60, 60)] [InlineData(51, 1, 60, 60)] [InlineData(5, 5, 60, 60)] [InlineData(5, 0, 60, 60)]
    [InlineData(5, 1, 61, 60)] [InlineData(5, 1, 60, 101)]
    public void Bad_config_is_rejected(int n, int k, int d, int luck) =>
        Assert.NotNull(new MatchConfig { PenaltyCount = k, DurationSeconds = d, Luck = luck }.Validate(n));

    [Fact]
    public void Series_uses_fixed_point_scores_and_total_ties()
    {
        Assert.NotNull(new MatchConfig { Rounds = 2 }.Validate(2));
        for (var n = 2; n <= 50; n++)
        {
            Assert.Equal(10000, Scoreboard.Points(GameKind.Race, 1, n));
            Assert.Equal(7000, Scoreboard.Points(GameKind.Race, n, n));
            for (var i = 1; i < n; i++)
                Assert.InRange(Math.Abs(Scoreboard.Points(GameKind.Race, i, n) - (10000 - 3000.0 * (i - 1) / (n - 1))), 0, .501);
        }
        var disaster = new Scoreboard(GameKind.Disaster, new Sample(10, 0), null);
        var race = new Scoreboard(GameKind.Race, new Sample(1, 2), disaster);
        var final = new Scoreboard(GameKind.Shape, new Sample(321, 322), race);
        Assert.Equal(7000, disaster.Get("a").Score);
        Assert.Equal(2, Standings.Tie(race, 1).Ids.Count);
        Assert.Equal(26679, final.Get("a").Total);
        Assert.Empty(Standings.Tie(final, 1).Ids);
        Assert.Equal("b", Standings.Order(final, 1, new(new byte[32], "tie"), null)[0].Id);
    }

    sealed class Sample(int a, int b) : IStanding
    {
        public IReadOnlyList<(string Id, int Damage)> Standing => [("a", a), ("b", b)];
    }

    [Fact] // RULE-02
    public void Simultaneous_hazards_count_once_and_invulnerability_lasts_45_ticks()
    {
        var s = Rules.CountdownTicks + 10;
        var w = Empty(2, null, Everywhere(s, s + 500), Everywhere(s, s + 500) with { Id = 2 });
        while (w.Tick <= s) w.Step();
        Assert.Equal(1, w.Actors[0].Damage);
        while (w.Tick <= s + 44) w.Step();
        Assert.Equal(1, w.Actors[0].Damage);
        w.Step();
        Assert.Equal(2, w.Actors[0].Damage);
    }

    [Fact] // RULE-02
    public void Knockout_counts_once_and_respawns_with_full_hp()
    {
        var s = Rules.CountdownTicks + 10;
        var w = Empty(2, null, Everywhere(s, s + 91));
        while (w.Tick <= s + 90) w.Step();
        var a = w.Actors[0];
        Assert.Equal((0, 3, false), (a.Hp, a.Damage, a.Alive));
        while (w.Tick <= s + 90 + Rules.RespawnTicks) w.Step();
        Assert.Equal((3, 3, true), (a.Hp, a.Damage, a.Alive));
        Assert.True(a.InvulnerableUntil > w.Tick);
    }

    [Fact]
    public void Last_ten_seconds_count_each_hit_once()
    {
        var c = new MatchConfig { DurationSeconds = 30 };
        var s = 28 * 30 - Rules.FinaleTicks;
        var w = Empty(2, c, Everywhere(s - 60, s - 59), Everywhere(s, s + 1));
        while (w.Tick < s) w.Step();
        Assert.Equal(1, w.Actors[0].Damage);
        w.Step();
        Assert.Equal(2, w.Actors[0].Damage);
    }

    [Fact] // RULE-03
    public void All_zero_tie_is_random_uniform_and_reproducible()
    {
        var wins = new int[5];
        for (var i = 0; i < 2000; i++)
        {
            string Run()
            {
                var w = new World(new() { DurationSeconds = 30 }, Ids(5), SeedOf(i), []);
                while (!w.Finished) w.Step();
                Assert.All(w.Ranking(), x => Assert.True(x.Tied));
                return w.Ranking()[0].Id;
            }
            var id = Run();
            if (i < 20) Assert.Equal(id, Run());
            wins[Array.IndexOf(Ids(5), id)]++;
        }
        Assert.True(wins.Sum(x => (x - 400) * (x - 400) / 400.0) < 18.5, string.Join(",", wins)); // χ² 자유도 4, p=0.001
    }

    [Fact]
    public void Same_seed_and_version_reproduces_the_match()
    {
        string Run()
        {
            var w = new World(new(), Ids(20), Seed);
            while (!w.Finished) w.Step();
            return string.Join("|", w.Actors.Select(a => $"{a.X:R},{a.Y:R},{a.Damage}"));
        }
        Assert.Equal(Run(), Run());
    }

    [Fact] // PHY-01
    public void Diagonal_speed_equals_straight_speed_and_dash_obeys_cooldown()
    {
        var w = Empty(2);
        Place(w, 0, 100, 100); Place(w, 1, 600, 400);
        w.SetInput(0, 1, 1, false);
        w.Step();
        var a = w.Actors[0];
        Assert.Equal(Rules.Speed, Math.Sqrt(a.Vx * a.Vx + a.Vy * a.Vy), 6);
        var dashing = 0;
        for (var i = 0; i < Rules.DashCooldown; i++)
        {
            w.SetInput(0, i / 10 % 2 == 0 ? 1 : -1, 0, true);
            w.Step();
            if (Math.Abs(a.Vx) > Rules.Speed + 1) dashing++;
        }
        Assert.Equal(Rules.DashTicks, dashing);
    }

    [Theory, InlineData(1e-200, 0), InlineData(1e-170, 1e-170), InlineData(1e300, 1e300)] // 제곱하면 0이나 무한대가 되는 값
    public void Extreme_input_does_not_teleport(double x, double y)
    {
        var w = Empty(2);
        Place(w, 0, 100, 100); Place(w, 1, 600, 400);
        w.SetInput(0, x, y, true);
        w.Step();
        Assert.Equal((100, 100), (w.Actors[0].X, w.Actors[0].Y));
    }

    [Fact] // PHY-02
    public void Fifty_actors_in_one_point_stay_finite_and_inside_with_limited_push()
    {
        var w = Empty(50, new() { Collision = CollisionMode.Strong }, new Hazard { Id = 1, Kind = HazardKind.Gust, Warn = 90, Start = 91, End = 900, Fx = 70 });
        for (var i = 0; i < 50; i++) Place(w, i, w.W - 12, 12);
        for (var t = 0; t < 300; t++)
        {
            var before = w.Actors.Select(a => (a.X, a.Y)).ToArray();
            w.Step();
            foreach (var a in w.Actors)
            {
                Assert.True(double.IsFinite(a.X) && double.IsFinite(a.Y));
                Assert.InRange(a.X, 12, w.W - 12);
                Assert.InRange(a.Y, 12, w.H - 12);
                Assert.True(a.PushedRecently <= 12 + 1e-6);
                var d = Math.Sqrt(Math.Pow(a.X - before[a.Index].X, 2) + Math.Pow(a.Y - before[a.Index].Y, 2));
                Assert.True(d <= 4 + 70 * Rules.Dt + 1e-6);
            }
        }
        Assert.All(w.Actors, a => Assert.Equal(0, a.Damage));
    }

    [Fact] // PHY-03
    public void Player_trapped_in_a_corner_escapes()
    {
        var w = Empty(4, new() { Collision = CollisionMode.Strong });
        Place(w, 0, 12, 12); Place(w, 1, 36, 12); Place(w, 2, 12, 36); Place(w, 3, 30, 30);
        for (var t = 0; t < 90; t++)
        {
            w.SetInput(0, 1, 1, false);
            w.SetInput(1, -1, 0, false); w.SetInput(2, 0, -1, false); w.SetInput(3, -1, -1, false);
            w.Step();
        }
        Assert.True(w.Actors[0].X > 60 && w.Actors[0].Y > 60, $"{w.Actors[0].X},{w.Actors[0].Y}");
    }

    [Theory] // PHY-04
    [InlineData(CollisionMode.None)] [InlineData(CollisionMode.Weak)] [InlineData(CollisionMode.Normal)] [InlineData(CollisionMode.Strong)]
    public void Dashing_into_someone_never_hurts_and_push_is_symmetric(CollisionMode mode)
    {
        var w = Empty(2, new() { Collision = mode });
        Place(w, 0, 300, 200); Place(w, 1, 340, 200);
        for (var t = 0; t < 10; t++) { w.SetInput(0, 1, 0, true); w.SetInput(1, -1, 0, true); w.Step(); }
        Assert.All(w.Actors, a => Assert.Equal(0, a.Damage));
        Assert.Equal(640, w.Actors[0].X + w.Actors[1].X, 6);
    }

    [Fact] // DIS-01
    public void Warning_is_harmless_and_hitbox_matches_shape()
    {
        var h = new Hazard { Id = 1, Kind = HazardKind.Meteor, Warn = 100, Start = 136, End = 144, X = 200, Y = 200, R = 50 };
        Assert.False(h.Hits(200, 200, 135));
        Assert.True(h.Hits(200, 200, 136));
        Assert.True(h.Hits(200, 200, 143));
        Assert.False(h.Hits(200, 200, 144));
        Assert.True(h.Hits(259, 200, 136));
        Assert.False(h.Hits(261, 200, 136));
        var f = new Hazard { Id = 2, Kind = HazardKind.Floor, Warn = 0, Start = 0, End = 9, MapW = 720, MapH = 480, Cells = [10] }; // (1,1)칸
        Assert.True(f.Hits(120, 120, 0));
        Assert.True(f.Hits(75, 120, 0));
        Assert.False(f.Hits(69, 120, 0));
        Assert.Equal(-40, f.Distance(120, 120, 0));
    }

    [Fact] // DIS-02
    public void Thousand_seeds_respect_limits()
    {
        int[] sizes = [2, 10, 12, 13, 30, 31, 50];
        Parallel.For(0, 1000, i =>
        {
            var n = sizes[i % sizes.Length];
            var cfg = new MatchConfig { DurationSeconds = 30 + 15 * (i % 3), Difficulty = (Difficulty)(i / 3 % 3), Luck = i % 101 };
            var list = DisasterScheduler.Create(new Rng(SeedOf(i), "hazard"), cfg, n);
            var (w, h) = Rules.MapSize(n);
            Assert.True(list.Count > 5);
            foreach (var x in list)
            {
                Assert.True(x.Start - x.Warn >= 24, "예고 0.8초 이상");
                Assert.True(x.End > x.Start && x.End <= (cfg.DurationSeconds - 2) * 30 && x.Warn >= 90);
            }
            var hard = cfg.Difficulty == Difficulty.Hard;
            foreach (var t in list.Where(x => x.Damages && x.Kind != HazardKind.Flood).Select(x => x.Warn).Distinct())
            {
                var (safe, escape) = DisasterScheduler.Measure(list, w, h, t);
                Assert.True(safe >= (hard ? DisasterScheduler.MinSafeAreaHard : DisasterScheduler.MinSafeArea), $"seed {i} t {t} safe {safe}");
                Assert.True(escape >= (hard ? DisasterScheduler.MinEscapeHard : DisasterScheduler.MinEscape), $"seed {i} t {t} escape {escape}");
            }
        });
    }

    [Fact] // DIS-03
    public void Hazards_do_not_depend_on_who_plays_or_how()
    {
        string Run(string prefix, bool human)
        {
            var w = new World(new(), [.. Ids(10).Select(x => prefix + x)], Seed);
            if (human) w.SetController(3, Controller.Human);
            var log = new HashSet<string>();
            while (!w.Finished)
            {
                if (human) w.SetInput(3, 1, 0, true);
                w.Step();
                foreach (var h in w.Visible) log.Add($"{h.Id}{h.Kind}{h.Warn}{h.X:R}{h.Y:R}");
            }
            return string.Join("\n", log);
        }
        Assert.Equal(Run("a", false), Run("b", true));
    }

    [Fact] // AI-01
    public void Ai_ignores_hazards_that_are_not_public_yet()
    {
        var early = Everywhere(200, 201) with { R = 60, X = 300, Y = 200, Warn = 160 };
        string Run(params Hazard[] future)
        {
            var w = new World(new(), Ids(6), Seed, [early, .. future]);
            while (w.Tick < 400) w.Step();
            return string.Join("|", w.Actors.Select(a => $"{a.X:R},{a.Y:R}"));
        }
        Assert.Equal(Run(), Run(Everywhere(500, 520) with { Warn = 400, Id = 9 }));
    }

    [Fact] // AI-02
    public void Handover_keeps_state_and_clears_input()
    {
        var w = Empty(2);
        Place(w, 0, 100, 100); Place(w, 1, 600, 400);
        w.SetInput(0, 1, 0, true);
        w.Step();
        var a = w.Actors[0];
        var (x, cd) = (a.X, a.DashReady);
        w.SetController(0, Controller.Ai);
        w.SetInput(0, 1, 0, true);
        w.SetController(0, Controller.Human);
        Assert.Equal((x, cd), (a.X, a.DashReady));
        for (var i = 0; i < 10; i++) w.Step();
        x = a.X;
        w.Step();
        Assert.Equal(x, a.X);
    }

    [Fact]
    public void Better_ai_takes_less_damage()
    {
        double Avg(AiLevel l) => Enumerable.Range(0, 40).AsParallel().Average(i =>
        {
            var w = new World(new() { Ai = l }, Ids(10), SeedOf(i));
            while (!w.Finished) w.Step();
            return w.Actors.Average(a => a.Damage);
        });
        double n = Avg(AiLevel.Novice), m = Avg(AiLevel.Normal), e = Avg(AiLevel.Expert);
        Assert.True(n > m && m > e, $"{n:0.00} {m:0.00} {e:0.00}");
    }

    [Fact]
    public void Seven_second_game_ranks_the_farthest_first()
    {
        var seed = new byte[32];
        var t = new TieBreak(["a", "b", "c", "d"], seed, AiLevel.Normal);
        Assert.False(t.Stop(0, 999));
        Assert.True(t.Stop(0, 7003));
        Assert.False(t.Stop(0, 7000));
        Assert.True(t.Stop(1, 1000));
        Assert.False(t.AiStep(2, 6000));
        Assert.True(t.AiStep(2, 9000));     // 늦게 넘겨받으면 그 시각이 기록된다
        Assert.False(t.Finished(9999));
        Assert.True(t.Finished(10000));
        Assert.Equal([3, 6000, 2000, 7000], new[] { "a", "b", "c", "d" }.Select(t.Miss));
        for (var n = 0; n < 200; n++)
        {
            seed[0] = (byte)n;
            var ai = new TieBreak(["x"], seed, AiLevel.Expert);
            Assert.True(ai.AiStep(0, 7200));
            Assert.InRange(ai.Miss("x"), 0, 200);
        }
    }

    static double DrawScore(Shape shape, Func<double, (double, double)> at, double turns = 1)
    {
        var g = new ShapeGame(new() { Game = GameKind.Shape, Shape = shape }, ["a", "b"], new byte[32]);
        return g.Submit(0, [.. Enumerable.Range(0, 200).Select(i => at(Math.Tau * turns * i / 199))]) ? g.ScoreOf(0) / 100.0 : -1;
    }
    static (double, double) Oval(double a, double rx, double ry) => (500 + rx * Math.Cos(a), 500 + ry * Math.Sin(a));
    /// <summary>tilt만큼 기울어진 직사각형 위의 점</summary>
    static (double, double) Box(double a, double w, double h, double tilt)
    {
        var k = 1 / Math.Max(Math.Abs(Math.Cos(a)), Math.Abs(Math.Sin(a)));
        double x = w * k * Math.Cos(a), y = h * k * Math.Sin(a);
        return (500 + x * Math.Cos(tilt) - y * Math.Sin(tilt), 500 + x * Math.Sin(tilt) + y * Math.Cos(tilt));
    }

    [Fact]
    public void Circle_score_rewards_round_closed_strokes()
    {
        double Score(Func<double, (double, double)> at, double turns = 1) => DrawScore(Shape.Circle, at, turns);
        Assert.InRange(Score(a => Oval(a, 300, 300)), 99.5, 100);
        Assert.InRange(Score(a => Oval(-a, 100, 100)), 99.5, 100);                        // 방향, 크기,
        Assert.InRange(Score(a => Oval(a + .3 * Math.Sin(a), 200, 200)), 99, 100);        // 빠르기는 상관없다
        double oval = Score(a => Oval(a, 300, 260)), square = Score(a => Box(a, 250, 250, 0)), flat = Score(a => Oval(a, 300, 150));
        Assert.True(95 > oval && oval > square && square > flat, $"{oval} {square} {flat}");
        Assert.InRange(Score(a => Oval(a, 300, 300), .75), 50, 75);
        Assert.Equal(0, Score(a => Oval(a, 300, 300), 2));
        Assert.Equal(0, Score(a => Oval(a, 60, 60)));                                     // 너무 작은 원
        Assert.InRange(Score(a => (100 + a * 100, 500)), 0, 5);                           // 직선
        Assert.Equal(-1, Score(a => (500 + a, 500)));                                     // 실수로 찍은 점
    }

    [Fact]
    public void Square_score_rewards_equal_sides_and_right_angles()
    {
        double Score(Func<double, (double, double)> at) => DrawScore(Shape.Square, at);
        foreach (var tilt in new[] { 0, .2, .7, 1.3 }) Assert.InRange(Score(a => Box(a, 250, 250, tilt)), 98.5, 100);   // 기울여도 정사각형이다
        double box = Score(a => Box(a, 280, 240, .1)), circle = Score(a => Oval(a, 280, 280)), wide = Score(a => Box(a, 300, 150, 0));
        double diamond = Score(a => { var (x, y) = Box(a, 250, 250, .785); return (x, 500 + (y - 500) * .7); });     // 각도가 틀어진 마름모
        Assert.True(90 > box && box > circle && circle > wide && diamond < 75, $"{box} {circle} {wide} {diamond}");
    }

    [Fact]
    public void Line_score_rewards_straight_long_strokes()
    {
        double Score(Func<double, (double, double)> at) => DrawScore(Shape.Line, t => at(t / Math.Tau));
        Assert.InRange(Score(t => (200 + 600 * t, 300 + 400 * t)), 99.9, 100);             // 기울기는 상관없다
        Assert.InRange(Score(t => (500, 900 - 800 * t)), 99.9, 100);
        double slight = Score(t => (200 + 600 * t, 500 + 10 * Math.Sin(Math.PI * t))), bent = Score(t => (200 + 600 * t, 500 + 60 * Math.Sin(Math.PI * t)));
        Assert.True(slight is > 80 and < 97 && bent < 50, $"{slight} {bent}");
        Assert.Equal(0, Score(t => (400 + 200 * t, 500)));                                 // 너무 짧은 선
        Assert.InRange(Score(t => (200 + 600 * Math.Sin(Math.PI * t), 500)), 0, 10);       // 갔다가 되돌아온 선
    }

    [Theory, InlineData(360), InlineData(720)]
    public void Angle_score_counts_the_whole_turn_either_way(int max)
    {
        var targets = new HashSet<int>();
        for (var n = 0; n < 200; n++)
        {
            var g = new ShapeGame(new() { Game = GameKind.Shape, Shape = Shape.Angle, AngleMax = max }, ["a", "b", "c", "d", "e"], [(byte)n]);
            targets.Add(g.Target);
            bool Turn(int i, double degrees) => g.Submit(i, [.. Enumerable.Range(0, 200).Select(k => degrees * k / 199 * Math.Tau / 360).Select(a => (Math.Round(500 + 400 * Math.Cos(a)), Math.Round(500 + 400 * Math.Sin(a))))]);
            Assert.False(Turn(0, 2));                                // 실수로 건드린 것
            Assert.True(Turn(0, g.Target) && Turn(1, -g.Target) && Turn(2, g.Target + 10) && Turn(3, g.Target + 360));
            Assert.InRange(g.ScoreOf(0), 9960, 10000);
            Assert.InRange(g.ScoreOf(1), 9960, 10000);
            Assert.InRange(g.ScoreOf(2), 7960, 8040);
            Assert.Equal(0, g.ScoreOf(3));                           // 한 바퀴 더 돈 것은 다른 각도다
            Assert.InRange(g.AngleOf(2)!.Value, g.Target + 9.8, g.Target + 10.2);
        }
        Assert.All(targets, t => Assert.True(t % 360 is >= 10 and <= 350 && t < max, $"{t}"));
        Assert.Equal(max == 720, targets.Any(t => t > 360));
    }

    [Theory, InlineData(Shape.Circle), InlineData(Shape.Square), InlineData(Shape.Line), InlineData(Shape.Angle)]
    public void Shape_game_penalizes_the_lowest_and_ai_gets_better_with_level(Shape shape)
    {
        double Mean(AiLevel ai, bool hard = false) => Enumerable.Range(0, 40).SelectMany(n =>
        {
            var g = new ShapeGame(new() { Game = GameKind.Shape, Shape = shape, Ai = ai, HideLine = hard, MoveCanvas = hard && shape != Shape.Angle }, [.. Enumerable.Range(0, 10).Select(i => $"p{i}")], [(byte)n]);
            for (var i = 0; i < 10; i++) { Assert.False(g.AiStep(i, 3999)); Assert.True(g.AiStep(i, 9000)); }
            Assert.True(g.AllDrawn);
            var r = g.Ranking();
            Assert.Same(r, g.Ranking());
            Assert.Equal(1, r.Count(x => x.Penalty));
            Assert.Equal(g.Ids.Select((_, i) => g.ScoreOf(i)).Min(), 10000 - r[0].Damage);
            if (shape != Shape.Line) Assert.All(g.Ids.Select((_, i) => g.ScoreOf(i)), s => Assert.InRange(s, 0, 9000));   // AI는 90점을 넘지 않는다
            return g.Ids.Select((_, i) => g.ScoreOf(i) / 100.0);
        }).Average();
        double novice = Mean(AiLevel.Novice), normal = Mean(AiLevel.Normal), expert = Mean(AiLevel.Expert), hard = Mean(AiLevel.Normal, true);
        Assert.True(novice < normal && normal < expert && hard < normal && normal is > 65 and < 92, $"{novice} {normal} {expert} {hard}");
        Console.WriteLine($"AI 평균 {shape} {novice:0} {normal:0} {expert:0} 방해 {hard:0}");
    }
}
