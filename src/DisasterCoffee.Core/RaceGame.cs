namespace DisasterCoffee.Core;

public enum Item : byte { None, Espresso, ColdBrew, Umbrella, Teleport, Ice, Meeting, Fog, Swap }

/// <summary>지금 겪고 있는 일. Run이 아니면 정해진 시간 동안 속도가 달라진다.</summary>
public enum Fate : byte { Run, Antic, Slip, Crash, Meeting, Backward, Ufo, Spin, Done }

/// <summary>화면에 알릴 일. 판정은 끝났고 보여주기만 한다.</summary>
public sealed record RaceEvent(string Kind, int? Who = null, int? Target = null, string? Text = null, int? Id = null, double? X = null, int? Lane = null);

public sealed record Prop(int Id, double X, int Lane);
/// <summary>아이템 상자 한 줄. 누가 먹어도 다른 사람 몫은 남는다.</summary>
public sealed record BoxRow(double X, int[] Lanes);

public sealed class Racer(string id, Rng ai)
{
    public string Id => id;
    public int Ride = -1;
    public double X, V;
    /// <summary>가려는 길과 지금 실제 위치.</summary>
    public int Lane;
    public double Y;
    public Fate Fate;
    public int FateUntil;
    public double FateSpeed = 1;
    public int Antic = -1, AnticStep;
    public double BoostSpeed = 1;
    public int BoostUntil, FogUntil, FlyUntil, SafeUntil, NextAntic;
    public bool Shield, Cheered;
    public Item Item;
    public int ItemCount;
    /// <summary>출발 신호와의 차이(ms). 처음 누른 한 번만 남는다.</summary>
    public int? StartMs;
    /// <summary>결승선을 넘은 시각(틱, 소수점 포함).</summary>
    public double? FinishedAt;
    public int Place;
    public double Form;
    public ulong Taken;

    internal readonly Rng Ai = ai;
    internal int AiThink, AiUse, AiCheer, AiStart;
}

/// <summary>
/// 경마. 5개의 길을 저절로 달리고, 길 바꾸기·시작 부스터·아이템·응원만 조작한다.
/// 결승선에 늦게 도착한 사람이 커피 담당이다. 상태는 30Hz 틱으로만 바뀐다.
/// </summary>
public sealed class RaceGame : IRound
{
    public const int Lanes = 5, CountdownTicks = 4 * Rules.Hz, LimitTicks = 100 * Rules.Hz;
    public const double Distance = 860, FinishRun = 80;
    /// <summary>시작 부스터: 이보다 일찍 누르면 헛바퀴, Perfect까지 최고, Good까지 보통.</summary>
    public const int EarlyMs = -60, PerfectMs = 150, GoodMs = 450;
    /// <summary>방해를 받은 뒤 다시 방해받지 않는 시간.</summary>
    const int SafeTicks = 3 * Rules.Hz;
    const int SlowLimit = 90;

    readonly MatchConfig config;
    readonly byte[] seed;
    readonly Rng itemRng, anticRng, eventRng;
    readonly List<(int Tick, string Kind)> plan = [];
    readonly List<RaceEvent> events = [];
    int nextId, slowTicks;
    (int Tick, int Lane)? ufo;

    public Racer[] Racers { get; }
    public IReadOnlyList<BoxRow> Boxes { get; }
    public IReadOnlyList<Prop> Cones { get; }
    public List<Prop> Ices { get; } = [];
    public double Finish { get; private set; } = Distance;
    public int Tick { get; private set; } = -CountdownTicks;
    /// <summary>담당이 아닌 사람이 모두 들어왔거나 제한 시간이 지났다.</summary>
    public bool Decided { get; private set; }
    /// <summary>담당이 갈리는 두 사람이 결승선 앞에서 붙었다. 모두에게 똑같이 느리게 보여준다.</summary>
    public bool Slow { get; private set; }

    public RaceGame(MatchConfig config, IReadOnlyList<string> ids, byte[] seed)
    {
        this.config = config;
        this.seed = seed;
        itemRng = new(seed, "race-item");
        anticRng = new(seed, "race-antic");
        eventRng = new(seed, "race-event");
        var form = new Rng(seed, "race-form");
        var track = new Rng(seed, "race-track");

        var boxes = new List<BoxRow>();
        var cones = new List<Prop>();
        for (var (x, row) = (70.0, 0); x < Distance - 60; x += 45, row++)
        {
            int[] lanes = [0, 1, 2, 3, 4];
            track.Shuffle(lanes);
            if (row % 2 == 0) boxes.Add(new(x, [.. lanes.Take(3).Order()]));
            else
            {
                var n = 1 + track.Next(3);
                foreach (var lane in lanes.Take(n)) cones.Add(new(nextId++, x + track.Range(-12, 12), lane));
            }
        }
        (Boxes, Cones) = (boxes, cones);

        string[] kinds = ["ufo", "backward", "runaway"];
        eventRng.Shuffle(kinds);
        for (var i = 0; i < kinds.Length; i++)
            if (i < 2 || eventRng.Next(2) == 0) plan.Add(((int)(eventRng.Range(8, 12) + i * 8.5) * Rules.Hz, kinds[i]));

        var grid = Enumerable.Range(0, ids.Count).ToArray();
        track.Shuffle(grid);
        Racers = [.. ids.Select((id, i) => new Racer(id, new(seed, $"race-ai|{i}")) { Lane = grid[i] % Lanes, Y = grid[i] % Lanes, Form = form.Range(.985, 1.015) })];
        foreach (var r in Racers)
        {
            var miss = config.Ai switch { AiLevel.Novice => 450, AiLevel.Normal => 260, _ => 140 };
            r.AiStart = (int)r.Ai.Range(-miss * .35, miss);
            r.AiCheer = (int)(r.Ai.Range(12, 32) * Rules.Hz);
        }
        Rank();
    }

    // ───────── 조작 ─────────

    public bool Pick(int i, int ride)
    {
        if (Tick > -CountdownTicks || ride < 0 || ride >= Vehicle.All.Length) return false;
        Racers[i].Ride = ride;
        return true;
    }

    /// <summary>고르기를 마감하고, 안 고른 자리는 아직 아무도 안 고른 탈것부터 무작위로 채운다.</summary>
    public void ClosePicks()
    {
        var deck = Enumerable.Range(0, Vehicle.All.Length).ToArray();
        new Rng(seed, "race-ride").Shuffle(deck);
        var free = deck.Where(v => Racers.All(r => r.Ride != v)).Concat(Enumerable.Repeat(deck, 4).SelectMany(d => d)).ToList();
        var next = 0;
        foreach (var r in Racers)
        {
            if (r.Ride < 0) r.Ride = free[next++];
            r.NextAntic = NextAntic(r, 0);
        }
    }

    public void Steer(int i, int direction)
    {
        var r = Racers[i];
        if (Tick >= 0 && r.Fate is Fate.Run or Fate.Antic or Fate.Backward) r.Lane = Math.Clamp(r.Lane + Math.Sign(direction), 0, Lanes - 1);
    }

    /// <summary>시작 부스터. ms는 출발 신호와의 차이다.</summary>
    public void Start(int i, int ms)
    {
        var r = Racers[i];
        if (r.StartMs != null || ms < -3000 || ms > GoodMs) return;
        r.StartMs = ms;
        if (Tick >= 0) Launch(r, i);
    }

    void Launch(Racer r, int i)
    {
        if (r.StartMs is not { } ms) return;
        if (ms < EarlyMs) Suffer(r, Fate.Spin, 0, 1);
        else Speedup(r, ms <= PerfectMs ? 1.8 : 1.4, ms <= PerfectMs ? 1.6 : 1);
        events.Add(new("start", i, Text: ms < EarlyMs ? "헛바퀴!" : ms <= PerfectMs ? "완벽한 출발!" : "좋은 출발!"));
    }

    public void Cheer(int i)
    {
        var r = Racers[i];
        if (Tick < 0 || r.Cheered || r.Fate == Fate.Done || Decided) return;
        r.Cheered = true;
        var ok = r.Fate is Fate.Run or Fate.Antic && r.FateSpeed > 0;
        if (ok) Speedup(r, 1.5, 2);
        events.Add(new("cheer", i, Text: ok ? "힘내라!" : "헛발질…"));
    }

    public void Use(int i)
    {
        var r = Racers[i];
        if (Tick < 0 || Decided || r.Item == Item.None || r.Fate is not (Fate.Run or Fate.Antic)) return;
        var item = r.Item;
        if (--r.ItemCount == 0) r.Item = Item.None;
        int? target = null;
        switch (item)
        {
            case Item.Espresso: Speedup(r, 1.7, 1.5); break;
            case Item.ColdBrew: Speedup(r, 1.25, 4); break;
            case Item.Umbrella: r.Shield = true; break;
            case Item.Teleport: Move(r, r.X + (itemRng.Next(4) == 0 ? -30 : 45)); break;
            case Item.Ice:
                var ice = new Prop(nextId++, Math.Max(0, r.X - 4), (int)Math.Round(r.Y));
                Ices.Add(ice);
                events.Add(new("ice", Id: ice.Id, X: ice.X, Lane: ice.Lane));
                break;
            case Item.Meeting:
                foreach (var o in Racers)
                    if (o != r && Bother(o)) Suffer(o, Fate.Meeting, 0, 1, safe: true);
                break;
            case Item.Fog:
                foreach (var o in Racers)
                    if (o != r && Bother(o)) { o.FogUntil = Tick + 2 * Rules.Hz; o.SafeUntil = o.FogUntil + SafeTicks; }
                break;
            case Item.Swap:
                // 순위나 사람을 보지 않고 아직 달리는 사람 중 아무나 한 명.
                var others = Racers.Where(o => o != r && o.FinishedAt == null && Tick >= o.SafeUntil).ToArray();
                if (others.Length == 0) break;
                var other = others[itemRng.Next(others.Length)];
                target = Array.IndexOf(Racers, other);
                if (!Bother(other)) break;
                (r.X, other.X) = (other.X, r.X);
                other.SafeUntil = Tick + SafeTicks;
                break;
        }
        events.Add(new("item", i, target, item.ToString()));
    }

    // ───────── 시간 ─────────

    public void Step()
    {
        if (Decided) return;
        Tick++;
        if (Tick < 0) return;
        if (Tick == 0) for (var i = 0; i < Racers.Length; i++) Launch(Racers[i], i);
        Happen();
        for (var i = 0; i < Racers.Length; i++) Drive(Racers[i], i);
        Rank();
        var k = config.PenaltyCount;
        Decided = Racers.Count(r => r.FinishedAt != null) >= Racers.Length - k || Tick >= LimitTicks;
        var edge = Racers.Where(r => r.Place >= Racers.Length - k).OrderBy(r => r.Place).Take(2).ToArray();
        Slow = !Decided && slowTicks < SlowLimit && edge.Length == 2 && Finish - edge[0].X < 30 && edge[0].X - edge[1].X < 25;
        if (Slow) slowTicks++;
    }

    void Happen()
    {
        if (ufo is { } u && Tick >= u.Tick)
        {
            ufo = null;
            for (var i = 0; i < Racers.Length; i++)
            {
                var r = Racers[i];
                if ((int)Math.Round(r.Y) != u.Lane || r.FinishedAt != null || !Withstand(r)) continue;
                Move(r, r.X + eventRng.Range(-50, 5));
                Suffer(r, Fate.Ufo, 0, 1.3, safe: true);
            }
            events.Add(new("beam", Lane: u.Lane));
        }
        if (plan.Count == 0 || Tick < plan[0].Tick) return;
        var kind = plan[0].Kind;
        plan.RemoveAt(0);
        if (Racers.Any(r => r.FinishedAt != null)) return;
        switch (kind)
        {
            case "ufo":
                ufo = (Tick + 2 * Rules.Hz, eventRng.Next(Lanes));
                events.Add(new("ufo", Lane: ufo.Value.Lane));
                break;
            case "backward":
                foreach (var r in Racers) Suffer(r, Fate.Backward, -.5, 1.5);
                events.Add(new("backward"));
                break;
            case "runaway":
                Finish += FinishRun;
                events.Add(new("runaway", X: Finish));
                break;
        }
    }

    void Drive(Racer r, int i)
    {
        var ride = Vehicle.All[r.Ride];
        if (r.Fate != Fate.Run && Tick >= r.FateUntil) Recover(r, ride);
        if (r.Fate == Fate.Run && Tick >= r.NextAntic)
        {
            r.Antic = anticRng.Next(ride.Antics.Length);
            r.AnticStep = -1;
            var a = ride.Antics[r.Antic];
            r.Fate = Fate.Antic;
            Recover(r, ride);
            if (a.Fly) r.FlyUntil = Tick + (int)(a.Steps.Sum(s => s.Seconds) * Rules.Hz);
            if (a.Shield) r.Shield = true;
            if (a.Find && r.Item == Item.None) Give(r, ride);
            if (a.Drift) r.Lane = r.Lane == 0 ? 1 : r.Lane == Lanes - 1 ? Lanes - 2 : r.Lane + (anticRng.Next(2) == 0 ? -1 : 1);
        }

        var speed = (19.2 + ride.Speed * .6) * ride.Tune * r.Form;
        // 달팽이는 무슨 일이 있어도 조금씩은 간다.
        var fate = r.Fate == Fate.Run ? 1 : ride.Key == "snail" && r.Fate != Fate.Backward ? Math.Max(r.FateSpeed, .4) : r.FateSpeed;
        var target = r.Fate == Fate.Done ? 0 : speed * fate * (Tick < r.BoostUntil && fate > 0 ? r.BoostSpeed : 1);
        var change = (target > r.V ? Tick < r.BoostUntil || fate > 1 ? 70 : 8 + 7 * ride.Accel : r.Fate == Fate.Done ? 14 : 60) * Rules.Dt;
        r.V += Math.Clamp(target - r.V, -change, change);
        var from = r.X;
        r.X = Math.Max(0, r.X + r.V * Rules.Dt);
        r.Y += Math.Clamp(r.Lane - r.Y, -6 * Rules.Dt, 6 * Rules.Dt);
        if (r.Fate == Fate.Done) return;

        if (r.X >= Finish)
        {
            r.FinishedAt = Tick - 1 + (Finish - from) / (r.X - from);
            r.Fate = Fate.Done;
            r.FateUntil = int.MaxValue;
            return;
        }
        var lane = (int)Math.Round(r.Y);
        bool Passed(double x) => x > from && x <= r.X;
        for (var b = 0; b < Boxes.Count; b++)
            if (Passed(Boxes[b].X) && Boxes[b].Lanes.Contains(lane) && (r.Taken >> b & 1) == 0 && r.Item == Item.None)
            {
                r.Taken |= 1UL << b;
                Give(r, ride);
            }
        if (Tick < r.FlyUntil || r.Fate is Fate.Slip or Fate.Crash or Fate.Ufo) return;
        if (Cones.Any(c => c.Lane == lane && Passed(c.X)) && Withstand(r)) Suffer(r, Fate.Crash, 0, .8);
        else if (Ices.Find(p => p.Lane == lane && Passed(p.X)) is { } ice)
        {
            Ices.Remove(ice);
            events.Add(new("melt", Id: ice.Id));
            if (Bother(r)) Suffer(r, Fate.Slip, .25, 1.1, safe: true);
        }
    }

    /// <summary>돌발 행동의 다음 단계로 넘어가거나 원래대로 달린다.</summary>
    void Recover(Racer r, Vehicle ride)
    {
        if (r.Fate == Fate.Antic && ++r.AnticStep < ride.Antics[r.Antic].Steps.Length)
        {
            var (s, seconds) = ride.Antics[r.Antic].Steps[r.AnticStep];
            r.FateSpeed = s;
            r.FateUntil = Tick + (int)(seconds * Rules.Hz);
            return;
        }
        r.Fate = Fate.Run;
        r.FateSpeed = 1;
        r.NextAntic = NextAntic(r, Tick);
    }

    /// <summary>똘끼가 높을수록 자주 온다. 5면 약 6초, 1이면 약 18초마다.</summary>
    int NextAntic(Racer r, int now) => now + (int)(anticRng.Range(.6, 1.4) * (21 - 3 * Vehicle.All[r.Ride].Quirk) * Rules.Hz);

    void Speedup(Racer r, double speed, double seconds)
    {
        r.BoostSpeed = Tick < r.BoostUntil ? Math.Max(speed, r.BoostSpeed) : speed;
        r.BoostUntil = Tick + (int)(seconds * (.76 + .08 * Vehicle.All[r.Ride].Boost) * Rules.Hz);
    }

    void Suffer(Racer r, Fate fate, double speed, double seconds, bool safe = false)
    {
        if (r.Fate == Fate.Done) return;
        // 안정성은 넘어져 있는 시간을 줄인다. 전원에게 같은 벌칙은 그대로 겪는다.
        var steady = fate is Fate.Slip or Fate.Crash ? 1.3 - .1 * Vehicle.All[r.Ride].Stability : 1;
        (r.Fate, r.FateSpeed, r.FateUntil) = (fate, speed, Tick + (int)(seconds * steady * Rules.Hz));
        if (safe) r.SafeUntil = r.FateUntil + SafeTicks;
    }

    /// <summary>다른 사람의 방해가 통하는가. 우산이 있으면 우산이 대신 사라진다.</summary>
    bool Bother(Racer r) => r.FinishedAt == null && Tick >= r.SafeUntil && r.Fate != Fate.Ufo && Withstand(r);

    bool Withstand(Racer r)
    {
        if (!r.Shield) return true;
        r.Shield = false;
        events.Add(new("block", Array.IndexOf(Racers, r)));
        return false;
    }

    /// <summary>자리를 옮긴다. 결승선은 반드시 달려서 넘게 한다.</summary>
    void Move(Racer r, double x) => r.X = Math.Clamp(x, 0, Finish - 2);

    /// <summary>모두를 괴롭히는 아이템은 사람이 많을수록 드물게 나온다. 순위는 확률에 영향을 주지 않는다.</summary>
    void Give(Racer r, Vehicle ride)
    {
        var all = Math.Min(1, 6.0 / Racers.Length);
        (Item Item, double Weight)[] table = [(Item.Espresso, 1.4), (Item.ColdBrew, 1.4), (Item.Umbrella, 1), (Item.Teleport, 1), (Item.Ice, 1.2), (Item.Meeting, .8 * all), (Item.Fog, .8 * all), (Item.Swap, .6)];
        var roll = itemRng.NextDouble() * table.Sum(t => t.Weight);
        r.Item = table[^1].Item;
        foreach (var (item, weight) in table)
            if ((roll -= weight) < 0) { r.Item = item; break; }
        r.ItemCount = itemRng.NextDouble() < .1 * ride.Luck ? 2 : 1;
        r.AiUse = Tick + (int)(r.Ai.Range(.4, 4) * Rules.Hz);
    }

    void Rank()
    {
        foreach (var r in Racers) r.Place = 1 + Racers.Count(o => Ahead(o, r));
    }

    static bool Ahead(Racer a, Racer b) =>
        a.FinishedAt is { } t ? b.FinishedAt is not { } u || t < u : b.FinishedAt == null && a.X > b.X;

    public List<RaceEvent> TakeEvents()
    {
        var list = events.ToList();
        events.Clear();
        return list;
    }

    // ───────── 자동 플레이 ─────────

    /// <summary>화면에 보이는 앞길만 보고 고른다. 돌발 사건 순서나 난수는 모른다.</summary>
    public void AiStep(int i)
    {
        var r = Racers[i];
        if (Decided || r.FinishedAt != null) return;
        // 누르려던 순간이 지난 뒤에 넘겨받았으면 시작 부스터는 없다.
        if (r.StartMs == null && Tick * 1000 / Rules.Hz - r.AiStart is >= 0 and < 100) Start(i, r.AiStart);
        if (Tick < 0) return;
        if (r.Item != Item.None && Tick >= r.AiUse)
        {
            Use(i);
            r.AiUse = Tick + Rules.Hz;
        }
        if (Tick >= r.AiCheer && r.Fate == Fate.Run) Cheer(i);
        if (Tick < r.AiThink || Tick < r.FogUntil) return;
        var (wait, blind) = config.Ai switch { AiLevel.Novice => (.7, .55), AiLevel.Normal => (.4, .3), _ => (.2, .08) };
        r.AiThink = Tick + (int)(r.Ai.Range(.6, 1.4) * wait * Rules.Hz);
        if (r.Ai.NextDouble() < blind) return;

        double Score(int lane)
        {
            var s = -.4 * Math.Abs(lane - r.Lane);
            if (Cones.Concat(Ices).Any(p => p.Lane == lane && p.X > r.X && p.X < r.X + 40)) s -= 3;
            if (r.Item == Item.None && Boxes.Any(b => b.X > r.X && b.X < r.X + 45 && b.Lanes.Contains(lane))) s += 2;
            if (ufo is { } u && u.Lane == lane) s -= 4;
            return s;
        }
        var best = Enumerable.Range(0, Lanes).MaxBy(Score);
        if (best != r.Lane) Steer(i, best - r.Lane);
    }

    // ───────── 결과 ─────────

    /// <summary>벌점은 등수 그대로다. 클수록 담당에 가깝다.</summary>
    public IReadOnlyList<(string Id, int Damage)> Standing => [.. Racers.Select(r => (r.Id, r.Place))];

    public IReadOnlyList<RankEntry> Ranking(TieBreak? tie = null) =>
        [.. Standings.Order(this, config.PenaltyCount, new(seed, "tie"), tie).Select(x =>
            new RankEntry(x.Id, Racers.First(r => r.Id == x.Id).Place, x.Penalty, x.Tied, new Dictionary<HazardKind, int>(), 0))];

    /// <summary>기록(ms). 끝까지 못 들어왔으면 없다.</summary>
    public int? TimeOf(int i) => Racers[i].FinishedAt is { } t ? (int)Math.Round(t * 1000 / Rules.Hz) : null;
}
