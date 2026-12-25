using DisasterCoffee.Core;

namespace DisasterCoffee.Tests;

public sealed class RaceTests
{
    static RaceGame New(int n, int seed, int k = 1, AiLevel ai = AiLevel.Normal, bool go = true)
    {
        var g = new RaceGame(new() { Game = GameKind.Race, PenaltyCount = k, Ai = ai }, [.. Enumerable.Range(0, n).Select(i => $"p{i}")], [(byte)seed, (byte)(seed >> 8)]);
        g.ClosePicks();
        if (go) while (g.Tick < 0) g.Step();
        return g;
    }

    static List<string> Play(RaceGame g)
    {
        var log = new List<string>();
        while (!g.Decided)
        {
            for (var i = 0; i < g.Racers.Length; i++) g.AiStep(i);
            g.Step();
            log.AddRange(g.TakeEvents().Select(e => $"{g.Tick} {e}"));
        }
        return log;
    }

    [Fact]
    public void Vehicles_share_the_same_total()
    {
        Assert.Equal(16, Vehicle.All.Select(v => v.Key).Distinct().Count());
        Assert.All(Vehicle.All, v => Assert.Equal(15, v.Speed + v.Accel + v.Stability + v.Boost + v.Luck));
        Assert.All(Vehicle.All, v => Assert.All(new[] { v.Speed, v.Accel, v.Stability, v.Boost, v.Luck, v.Quirk }, x => Assert.InRange(x, 1, 5)));
    }

    [Theory, InlineData(2, 1), InlineData(10, 3), InlineData(50, 49)]
    public void Last_to_arrive_pay_and_the_same_seed_repeats(int n, int k)
    {
        for (var seed = 0; seed < 20; seed++)
        {
            var (a, b) = (New(n, seed, k, go: false), New(n, seed, k, go: false));
            Assert.Equal(Play(a), Play(b));
            Assert.Equal(a.Racers.Select(r => (r.X, r.Place)), b.Racers.Select(r => (r.X, r.Place)));
            var rank = a.Ranking();
            Assert.Equal(k, rank.Count(r => r.Penalty));
            Assert.True(rank.Where(r => r.Penalty).Min(r => r.Damage) > rank.Where(r => !r.Penalty).Max(r => r.Damage));
            Assert.InRange(a.Tick, 20 * Rules.Hz, RaceGame.LimitTicks);
        }
    }

    [Fact]
    public void Unpicked_seats_get_different_vehicles()
    {
        var g = new RaceGame(new() { Game = GameKind.Race }, [.. Enumerable.Range(0, 50).Select(i => $"p{i}")], [1]);
        Assert.True(g.Pick(0, 5) && g.Pick(0, 7));
        Assert.False(g.Pick(1, 16) || g.Pick(1, -1));
        g.ClosePicks();
        Assert.Equal(7, g.Racers[0].Ride);
        Assert.Equal(16, g.Racers.Take(16).Select(r => r.Ride).Distinct().Count());
        g.Step();
        Assert.False(g.Pick(0, 1));   // 출발 준비가 시작되면 못 바꾼다
    }

    [Theory, InlineData(-400, Fate.Spin, 0), InlineData(60, Fate.Run, 1.8), InlineData(300, Fate.Run, 1.4)]
    public void Start_boost_rewards_timing(int ms, Fate fate, double boost)
    {
        var g = New(2, 3);
        g.Start(0, ms);
        g.Start(0, 0);   // 처음 한 번만
        Assert.Equal(fate, g.Racers[0].Fate);
        Assert.Equal(boost, g.Racers[0].BoostUntil > g.Tick ? g.Racers[0].BoostSpeed : 0);
    }

    [Fact] // 한참 달린 뒤에 자리를 넘겨받은 AI가 지나간 시작 부스터까지 챙기지 않는다.
    public void Ai_taking_over_late_gets_no_start_boost()
    {
        var g = New(2, 3);
        while (g.Tick < 10 * Rules.Hz) g.Step();
        g.AiStep(0);
        Assert.Null(g.Racers[0].StartMs);
    }

    [Fact]
    public void Cheer_works_once_and_fails_while_stopped()
    {
        var g = New(2, 3);
        g.Cheer(0);
        Assert.True(g.Racers[0].BoostUntil > g.Tick);
        var until = g.Racers[0].BoostUntil;
        g.Step();
        g.Cheer(0);
        Assert.Equal(until, g.Racers[0].BoostUntil);
        (g.Racers[1].Fate, g.Racers[1].FateSpeed, g.Racers[1].FateUntil) = (Fate.Meeting, 0, 999);
        g.Cheer(1);
        Assert.True(g.Racers[1].Cheered && g.Racers[1].BoostUntil == 0);
    }

    [Fact]
    public void Meeting_is_short_and_nobody_is_bothered_twice_in_a_row()
    {
        var g = New(4, 5);
        g.Racers[2].Shield = true;
        foreach (var i in new[] { 0, 1 })
        {
            (g.Racers[i].Item, g.Racers[i].ItemCount) = (Item.Meeting, 1);
        }
        g.Use(0);
        Assert.Equal([Fate.Run, Fate.Meeting, Fate.Run, Fate.Meeting], g.Racers.Select(r => r.Fate));
        Assert.False(g.Racers[2].Shield);                      // 우산이 대신 사라졌다
        Assert.InRange(g.Racers[1].FateUntil - g.Tick, 1, 2 * Rules.Hz);
        g.Use(1);
        Assert.Equal(Item.Meeting, g.Racers[1].Item);          // 멈춰 있을 때는 못 쓴다
        while (g.Tick < g.Racers[3].FateUntil) g.Step();
        (g.Racers[0].Item, g.Racers[0].ItemCount) = (Item.Meeting, 1);
        g.Use(0);
        Assert.NotEqual(Fate.Meeting, g.Racers[3].Fate);       // 3초 동안은 보호받는다
        Assert.Equal(Fate.Meeting, g.Racers[2].Fate);          // 우산을 쓴 사람은 다음에는 걸린다
    }

    [Fact]
    public void Swap_picks_anyone_regardless_of_rank()
    {
        var hits = new int[5];
        for (var seed = 0; seed < 600; seed++)
        {
            var g = New(5, seed);
            for (var i = 0; i < 5; i++) g.Racers[i].X = 100 + i * 50;
            (g.Racers[0].Item, g.Racers[0].ItemCount) = (Item.Swap, 1);
            g.Use(0);
            var who = Array.FindIndex(g.Racers, r => r.X == 100);
            hits[who]++;
            Assert.Equal(100 + who * 50, g.Racers[0].X);
        }
        Assert.Equal(0, hits[0]);
        Assert.All(hits.Skip(1), h => Assert.InRange(h, 110, 190));
    }

    [Fact]
    public void Cones_stop_and_dodging_pays()
    {
        var g = New(2, 9);
        var cone = g.Cones[0];
        var r = g.Racers[0];
        (r.X, r.V, r.Lane, r.Y, r.NextAntic) = (cone.X - 2, 20, cone.Lane, cone.Lane, 9999);
        for (var i = 0; i < 6; i++) g.Step();
        Assert.Equal(Fate.Crash, r.Fate);
        var o = g.Racers[1];
        var free = Enumerable.Range(0, RaceGame.Lanes).First(l => g.Cones.All(c => c.Lane != l || Math.Abs(c.X - cone.X) > 20));
        (o.X, o.V, o.Lane, o.Y, o.NextAntic) = (cone.X - 2, 20, free, free, 9999);
        for (var i = 0; i < 6; i++) g.Step();
        Assert.Equal(Fate.Run, o.Fate);
    }

    /// <summary>탈것마다 담당이 될 확률이 크게 다르지 않아야 고르는 재미가 있다. 수치는 Runner race로 맞춘다.</summary>
    [Fact]
    public void No_vehicle_is_hopeless()
    {
        var (runs, last) = (new int[16], new int[16]);
        for (var seed = 0; seed < 3000; seed++)
        {
            var g = New(8, seed, go: false);
            Play(g);
            foreach (var r in g.Racers) { runs[r.Ride]++; if (r.Place == 8) last[r.Ride]++; }
        }
        for (var v = 0; v < 16; v++) Assert.InRange(last[v] * 8.0 / runs[v], .65, 1.5);
    }
}
