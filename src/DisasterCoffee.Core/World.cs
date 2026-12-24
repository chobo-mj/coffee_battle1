namespace DisasterCoffee.Core;

public enum Controller { Human, Ai }

public sealed class Actor
{
    public required string Id { get; init; }
    public required int Index { get; init; }
    public Controller Controller { get; internal set; }
    public double X, Y;
    /// <summary>이번 틱에 실제로 움직인 속도(u/s).</summary>
    public double Vx, Vy;
    public int Hp = Rules.MaxHp, Damage;
    public int RespawnAt = -1, InvulnerableUntil, DashReady, DashUntil, PhaseUntil;
    /// <summary>부활 직후에는 다른 캐릭터와 부딪히지 않는다.</summary>
    public int GhostUntil;
    public bool Alive => RespawnAt < 0;
    public Dictionary<HazardKind, int> Causes { get; } = [];
    public int Handovers;

    internal double MoveX, MoveY, DirX, DirY, StartX, StartY, WantX, WantY;
    internal bool DashQueued, Touching, PhaseExtended;
    internal int Stuck;
    internal readonly double[] Push = new double[15];   // 최근 0.5초 동안 남에게 밀린 거리
    public double PushedRecently => Push.Sum();
}

/// <summary>AI에게 주는 정보. 이미 화면에 공개된 것만 담고, 미래 일정이나 시드는 넣지 않는다.</summary>
public sealed record PublicObservation(int Tick, double W, double H, Actor Self, IReadOnlyList<Hazard> Hazards, IReadOnlyList<Actor> Others);

public sealed record RankEntry(string Id, int Damage, bool Penalty, bool Tied, IReadOnlyDictionary<HazardKind, int> Causes, int Handovers);

/// <summary>순수 게임 시뮬레이션. 시계·네트워크·파일을 모르고 Step()마다 1/30초씩 진행한다.</summary>
public sealed class World
{
    readonly MatchConfig config;
    readonly List<Hazard> schedule;
    readonly List<Hazard> visible = [];
    readonly Rng spawnRng, tieRng;
    readonly AiBrain[] brains;
    int nextHazard;
    IReadOnlyList<RankEntry>? ranking;

    public double W { get; }
    public double H { get; }
    public int Tick { get; private set; }
    public int EndTick { get; }
    public Actor[] Actors { get; }
    /// <summary>예고됐거나 활성인 재난.</summary>
    public IReadOnlyList<Hazard> Visible => visible;
    public bool Finished => Tick >= EndTick;
    public bool Playing => Tick >= Rules.CountdownTicks && !Finished;
    public bool Finale => Tick >= EndTick - Rules.FinaleTicks;

    public World(MatchConfig config, IReadOnlyList<string> ids, byte[] seed)
        : this(config, ids, seed, DisasterScheduler.Create(new Rng(seed, "hazard"), config, ids.Count)) { }

    /// <summary>재난 일정을 직접 지정한다(테스트용).</summary>
    public World(MatchConfig config, IReadOnlyList<string> ids, byte[] seed, List<Hazard> schedule)
    {
        if (config.Validate(ids.Count) is { } error) throw new ArgumentException(error);
        this.config = config;
        this.schedule = schedule;
        (W, H) = Rules.MapSize(ids.Count);
        EndTick = (config.DurationSeconds - 2) * Rules.Hz;
        spawnRng = new Rng(seed, "spawn");
        tieRng = new Rng(seed, "tie");
        Actors = [.. ids.Select((id, i) => new Actor { Id = id, Index = i, Controller = Controller.Ai })];
        // AI 난수는 자리가 아니라 섞인 순번에 묶어 명단 순서에 따른 유불리를 없앤다.
        var order = Enumerable.Range(0, ids.Count).ToList();
        spawnRng.Shuffle(order);
        brains = [.. order.Select(n => new AiBrain(new Rng(seed, $"ai{n}"), config.Ai))];
        spawnRng.Shuffle(order);
        for (var i = 0; i < order.Count; i++)
        {
            // 화면 비율에 맞춘 타원 위 등간격 시작점
            var a = Math.PI * 2 * i / order.Count;
            var ring = order.Count > 12 && i % 2 == 1 ? .2 : .34;
            Actors[order[i]].X = W / 2 + Math.Cos(a) * W * ring;
            Actors[order[i]].Y = H / 2 + Math.Sin(a) * H * ring;
        }
    }

    public void SetController(int index, Controller c)
    {
        var a = Actors[index];
        if (a.Controller == c) return;
        a.Controller = c;
        a.MoveX = a.MoveY = 0;
        a.DashQueued = false;
        if (Tick > 0) a.Handovers++;
    }

    /// <summary>사람 입력. 조작 주체가 사람이 아닐 때는 무시한다.</summary>
    public void SetInput(int index, double x, double y, bool dash)
    {
        var a = Actors[index];
        if (a.Controller != Controller.Human || !double.IsFinite(x) || !double.IsFinite(y)) return;
        Apply(a, x, y, dash);
    }

    static void Apply(Actor a, double x, double y, bool dash)
    {
        var len = Math.Sqrt(x * x + y * y);
        if (len > 1) { x /= len; y /= len; }
        a.MoveX = x;
        a.MoveY = y;
        a.DashQueued |= dash && a.Alive;
    }

    public void Step()
    {
        if (Finished) return;
        visible.RemoveAll(h => h.End <= Tick);
        while (nextHazard < schedule.Count && schedule[nextHazard].Warn <= Tick) visible.Add(schedule[nextHazard++]);

        if (Playing)
        {
            Think();
            foreach (var a in Actors)
                if (a.RespawnAt == Tick) Respawn(a);
            Move();
            Damage();
        }
        foreach (var a in Actors) a.DashQueued = false;
        Tick++;
    }

    void Think()
    {
        foreach (var a in Actors)
        {
            if (a.Controller != Controller.Ai || !a.Alive) continue;
            var (x, y, dash) = brains[a.Index].Decide(new PublicObservation(Tick, W, H, a, visible, Actors));
            Apply(a, x, y, dash);
        }
    }

    void Move()
    {
        double windX = 0, windY = 0;
        foreach (var h in visible)
            if (h.Kind == HazardKind.Gust && h.IsActive(Tick)) { windX += h.Fx; windY += h.Fy; }
        var wind = Math.Sqrt(windX * windX + windY * windY);
        if (wind > 70) { windX *= 70 / wind; windY *= 70 / wind; }

        foreach (var a in Actors)
        {
            a.StartX = a.X; a.StartY = a.Y;
            a.Vx = a.Vy = a.WantX = a.WantY = 0;
            a.Touching = false;
            a.Push[Tick % a.Push.Length] = 0;
            if (!a.Alive) continue;
            var moving = a.MoveX != 0 || a.MoveY != 0;
            if (moving && Tick >= a.DashUntil)
            {
                var len = Math.Sqrt(a.MoveX * a.MoveX + a.MoveY * a.MoveY);
                a.DirX = a.MoveX / len; a.DirY = a.MoveY / len;
            }
            if (a.DashQueued && Tick >= a.DashReady && (a.DirX != 0 || a.DirY != 0))
            {
                a.DashUntil = Tick + Rules.DashTicks;
                a.DashReady = Tick + Rules.DashCooldown;
            }
            var dashing = Tick < a.DashUntil;
            a.WantX = (dashing ? a.DirX * Rules.DashSpeed : a.MoveX * Rules.Speed) * Rules.Dt;
            a.WantY = (dashing ? a.DirY * Rules.DashSpeed : a.MoveY * Rules.Speed) * Rules.Dt;
        }

        // 한 번에 반지름 이상 움직이지 않도록 두 번에 나눠 적분한다.
        for (var sub = 0; sub < 2; sub++)
        {
            foreach (var a in Actors)
            {
                if (!a.Alive) continue;
                a.X += (a.WantX + windX * Rules.Dt) / 2;
                a.Y += (a.WantY + windY * Rules.Dt) / 2;
                Clamp(a);
            }
            if (config.Collision != CollisionMode.None)
                for (var i = 0; i < 3; i++) Collide();
        }
        foreach (var a in Actors)
        {
            if (!a.Alive) continue;
            LimitPush(a, windX * Rules.Dt, windY * Rules.Dt);
            Clamp(a);
            a.Vx = (a.X - a.StartX) * Rules.Hz;
            a.Vy = (a.Y - a.StartY) * Rules.Hz;
            CheckStuck(a);
        }
    }

    void Clamp(Actor a)
    {
        a.X = Math.Clamp(a.X, Rules.Radius, W - Rules.Radius);
        a.Y = Math.Clamp(a.Y, Rules.Radius, H - Rules.Radius);
    }

    bool Solid(Actor a) => a.Alive && Tick >= a.PhaseUntil && Tick >= a.GhostUntil;

    void Collide()
    {
        var (strength, impulse) = config.Collision switch
        {
            CollisionMode.Weak => (.35, 20.0),
            CollisionMode.Strong => (.85, 60.0),
            _ => (.65, 40.0),
        };
        var n = Actors.Length;
        for (var i = 0; i < n; i++)
        {
            // 처리 순서를 틱마다 돌려 앞 번호가 유리해지지 않게 한다.
            var a = Actors[(i + Tick) % n];
            if (!Solid(a)) continue;
            for (var j = i + 1; j < n; j++)
            {
                var b = Actors[(j + Tick) % n];
                if (!Solid(b)) continue;
                double dx = b.X - a.X, dy = b.Y - a.Y, d2 = dx * dx + dy * dy;
                const double min = Rules.Radius * 2;
                if (d2 >= min * min) continue;
                a.Touching = b.Touching = true;
                var d = Math.Sqrt(d2);
                if (d < 1e-6)
                {
                    var t = (a.Index + b.Index) * 2.399963;
                    dx = Math.Cos(t) * (a.Index < b.Index ? 1 : -1); dy = Math.Sin(t) * (a.Index < b.Index ? 1 : -1); d = 1;
                    d2 = 0;
                }
                var depth = min - Math.Sqrt(d2) - .5;
                if (depth <= 0) continue;
                dx /= d; dy /= d;
                var closing = (a.WantX - b.WantX) * dx + (a.WantY - b.WantY) * dy > 0;
                var c = (depth * strength + (closing ? impulse * Rules.Dt / 6 : 0)) / 2;
                a.X -= dx * c; a.Y -= dy * c;
                b.X += dx * c; b.Y += dy * c;
            }
        }
    }

    /// <summary>자기 힘으로 간 만큼과 바람은 빼고, 남에게 밀린 거리만 틱당 4u, 0.5초당 12u로 제한한다.</summary>
    void LimitPush(Actor a, double windX, double windY)
    {
        double nx = a.X - a.StartX - windX, ny = a.Y - a.StartY - windY;
        var want = Math.Sqrt(a.WantX * a.WantX + a.WantY * a.WantY);
        double ox = 0, oy = 0;
        if (want > 0)
        {
            double ux = a.WantX / want, uy = a.WantY / want;
            var along = Math.Clamp(nx * ux + ny * uy, 0, want);
            ox = ux * along; oy = uy * along;
        }
        double px = nx - ox, py = ny - oy, push = Math.Sqrt(px * px + py * py);
        if (!a.Touching || push < 1e-9) return;
        var allowed = Math.Min(push, Math.Max(0, Math.Min(4, 12 - a.PushedRecently)));
        a.Push[Tick % a.Push.Length] = allowed;
        a.X = a.StartX + windX + ox + px / push * allowed;
        a.Y = a.StartY + windY + oy + py / push * allowed;
    }

    void CheckStuck(Actor a)
    {
        var want = Math.Sqrt(a.WantX * a.WantX + a.WantY * a.WantY);
        var input = Math.Sqrt(a.MoveX * a.MoveX + a.MoveY * a.MoveY);
        var moved = want > 0 ? ((a.X - a.StartX) * a.WantX + (a.Y - a.StartY) * a.WantY) / want : 0;
        a.Stuck = input >= .5 && a.Touching && moved < want * .25 ? a.Stuck + 1 : 0;
        if (a.Stuck >= Rules.StuckTicks)
        {
            a.Stuck = 0;
            a.PhaseUntil = Tick + 1 + Rules.PhaseTicks;
            a.PhaseExtended = false;
        }
        else if (a.PhaseUntil == Tick + 1 && !a.PhaseExtended && Overlaps(a))
        {
            // 통과가 끝나는 순간 겹쳐 있으면 한 번만 조금 더 봐준다.
            a.PhaseUntil += Rules.PhaseGraceTicks;
            a.PhaseExtended = true;
        }
    }

    bool Overlaps(Actor a)
    {
        foreach (var b in Actors)
            if (b != a && b.Alive && (b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y) < Rules.Radius * Rules.Radius * 4) return true;
        return false;
    }

    void Damage()
    {
        foreach (var a in Actors)
        {
            if (!a.Alive || Tick < a.InvulnerableUntil) continue;
            foreach (var h in visible)
            {
                if (!h.Hits(a.X, a.Y, Tick)) continue;
                var amount = Finale ? 2 : 1;
                a.Hp--;
                if (a.Hp == 0)
                {
                    // 쓰러져 있는 동안은 안전하므로 벌점을 더해 '일부러 쓰러지기'가 이득이 되지 않게 한다.
                    amount++;
                    a.RespawnAt = Tick + Rules.RespawnTicks;
                    a.DashUntil = 0;
                    a.Stuck = 0;
                }
                a.Damage += amount;
                a.Causes[h.Kind] = a.Causes.GetValueOrDefault(h.Kind) + amount;
                a.InvulnerableUntil = Tick + Rules.HitInvulnerable;
                break;
            }
        }
    }

    void Respawn(Actor a)
    {
        double bestX = W / 2, bestY = H / 2, best = double.MinValue;
        var zone = visible.FirstOrDefault(h => h.Kind == HazardKind.Flood)?.ZoneAt(Tick + 60) ?? (0, 0, W, H);
        for (var i = 0; i < 24; i++)
        {
            var x = spawnRng.Range(Math.Max(20, zone.X0), Math.Min(W - 20, zone.X1));
            var y = spawnRng.Range(Math.Max(20, zone.Y0), Math.Min(H - 20, zone.Y1));
            var room = 60.0;
            foreach (var h in visible)
                if (h.Damages) room = Math.Min(room, h.Distance(x, y, Tick + 30));
            if (room > best) (best, bestX, bestY) = (room, x, y);
            if (room >= 60) break;
        }
        a.X = bestX; a.Y = bestY;
        a.Hp = Rules.MaxHp;
        a.RespawnAt = -1;
        a.MoveX = a.MoveY = 0;
        a.InvulnerableUntil = a.GhostUntil = Tick + Rules.RespawnInvulnerable;
    }

    /// <summary>담당 경계에 걸려 7초 맞추기로 가려야 하는 참가자. 없으면 비어 있다.</summary>
    public IReadOnlyList<string> TieGroup()
    {
        var damages = Actors.Select(a => a.Damage).OrderDescending().ToArray();
        var k = config.PenaltyCount;
        return damages[k - 1] != damages[k] ? [] : [.. Actors.Where(a => a.Damage == damages[k]).Select(a => a.Id)];
    }

    /// <summary>누적 피해 내림차순. 담당 경계의 동점은 7초 맞추기 결과로, 그래도 같으면 전용 난수로 가른다. 여러 번 불러도 결과는 하나다.</summary>
    public IReadOnlyList<RankEntry> Ranking(TieBreak? tie = null)
    {
        if (!Finished) throw new InvalidOperationException("아직 경기 중");
        if (ranking != null) return ranking;
        var order = Actors.ToList();
        tieRng.Shuffle(order);
        var tied = TieGroup();
        order = [.. order.OrderByDescending(a => a.Damage).ThenByDescending(a => tie != null && tied.Contains(a.Id) ? tie.Miss(a.Id) : 0)];
        return ranking = [.. order.Select((a, i) => new RankEntry(a.Id, a.Damage, i < config.PenaltyCount, tied.Contains(a.Id), a.Causes, a.Handovers))];
    }
}
