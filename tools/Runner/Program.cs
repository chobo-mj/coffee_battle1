using System.Diagnostics;
using DisasterCoffee.Core;

if (args is ["sim", ..]) return Simulation.Run(args.Length > 1 ? int.Parse(args[1]) : 200);
if (args is ["race", ..]) return RaceSimulation.Run(Arg(1, 2000));
if (args is ["load", var url, ..]) return await Load.Run(url, Arg(2, 50), Arg(3, 30), Arg(4, 2));
Console.Error.WriteLine("Runner sim [판수=200]\nRunner race [판수=2000]\nRunner load <방장 주소(#키 포함)> [참가자=50] [초=30] [판수=2]");
return 1;

int Arg(int i, int fallback) => args.Length > i ? int.Parse(args[i]) : fallback;

static class Simulation
{
    /// <summary>전원 AI 경기를 많이 돌려 재미(피해 분포·동점)와 공정성(자리별 당첨 편차), 틱 시간을 본다.</summary>
    public static int Run(int games)
    {
        Console.WriteLine($"조합별 {games}판, 전원 AI({new MatchConfig().Ai}), K=1");
        Console.WriteLine("  N   D 난이도  재난수 평균피해 최소/최대  경계동점%  자리편차χ²(자유도)  틱P99(ms)");
        foreach (var d in new[] { Difficulty.Easy, Difficulty.Normal, Difficulty.Hard })
            foreach (var n in new[] { 2, 10, 30, 50 })
                One(games, n, 60, d);
        One(games, 10, 30, Difficulty.Normal);
        One(games, 10, 45, Difficulty.Normal);
        return 0;
    }

    static void One(int games, int n, int seconds, Difficulty difficulty)
    {
        var cfg = new MatchConfig { DurationSeconds = seconds, Difficulty = difficulty };
        var ids = Enumerable.Range(1, n).Select(i => $"Unit{i:00}").ToArray();
        var wins = new int[n];
        double damage = 0, min = 0, max = 0, hazards = 0;
        var ties = 0;
        var times = new List<double>();
        var gate = new object();
        Parallel.For(0, games, g =>
        {
            var seed = BitConverter.GetBytes(g * 7919 + n).Concat(new byte[28]).ToArray();
            var w = new World(cfg, ids, seed);
            var local = new List<double>();
            var seen = 0;
            while (!w.Finished)
            {
                var t = Stopwatch.GetTimestamp();
                w.Step();
                local.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds);
                seen = Math.Max(seen, w.Visible.Count == 0 ? 0 : w.Visible.Max(h => h.Id));
            }
            var r = w.Ranking();
            lock (gate)
            {
                wins[Array.IndexOf(ids, r[0].Id)]++;
                damage += r.Average(x => x.Damage); min += r[^1].Damage; max += r[0].Damage; hazards += seen;
                if (r[0].Tied) ties++;
                times.AddRange(local);
            }
        });
        times.Sort();
        var expected = (double)games / n;
        var chi = wins.Sum(x => (x - expected) * (x - expected) / expected);
        Console.WriteLine($"{n,3} {seconds,3} {difficulty,-7} {hazards / games,5:0.0} {damage / games,7:0.00} {min / games,6:0.0}/{max / games,-5:0.0} {100.0 * ties / games,7:0.0} {chi,12:0.0}({n - 1}) {times[(int)(times.Count * .99)],12:0.000}");
    }
}
