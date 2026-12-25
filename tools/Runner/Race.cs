using DisasterCoffee.Core;

/// <summary>전원 AI 경마를 많이 돌려 탈것별 유불리와 경기 시간을 본다.</summary>
static class RaceSimulation
{
    public static int Run(int games)
    {
        foreach (var n in new[] { 4, 10, 30 }) One(games * 10 / n, n);
        return 0;
    }

    static void One(int games, int n)
    {
        var rides = Vehicle.All;
        var (runs, last, place) = (new int[rides.Length], new int[rides.Length], new double[rides.Length]);
        var (length, firsts, gaps, ties) = (new List<double>(), new List<double>(), new List<double>(), 0);
        var ids = Enumerable.Range(1, n).Select(i => $"Unit{i:00}").ToArray();
        var gate = new object();
        Parallel.For(0, games, g =>
        {
            var race = new RaceGame(new() { Game = GameKind.Race }, ids, [.. BitConverter.GetBytes(g * 7919 + n), .. new byte[28]]);
            race.ClosePicks();
            while (!race.Decided)
            {
                for (var i = 0; i < n; i++) race.AiStep(i);
                race.Step();
                race.TakeEvents();
            }
            lock (gate)
            {
                length.Add(race.Tick / 30.0);
                firsts.Add(race.Racers.Where(r => r.FinishedAt != null).DefaultIfEmpty().Min(r => r?.FinishedAt ?? 3000) / 30);
                gaps.Add(race.Finish - race.Racers.Single(r => r.Place == n).X);
                if (Standings.Tie(race, 1).Ids.Count > 0) ties++;
                foreach (var r in race.Racers)
                {
                    runs[r.Ride]++;
                    place[r.Ride] += (r.Place - 1.0) / (n - 1);
                    if (r.Place == n) last[r.Ride]++;
                }
            }
        });
        length.Sort(); firsts.Sort(); gaps.Sort();
        Console.WriteLine($"\n{n}명 {games}판: 1등 {firsts[games / 2]:0.0}초, 확정 {length[games / 2]:0.0}초 (최대 {length[^1]:0.0}), 꼴찌가 남긴 거리 {gaps[games / 2]:0.0}, 동점 {ties}");
        for (var v = 0; v < rides.Length; v++)
            Console.WriteLine($"  {rides[v].Key,-9} 평균 등수 {place[v] / runs[v]:0.000}  담당 {last[v] * 100.0 * n / runs[v]:0}% (100%면 공평)");
    }
}
