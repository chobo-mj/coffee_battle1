using System.Diagnostics;
using DisasterCoffee.Core;

namespace DisasterCoffee.Server;

public sealed partial class Room
{
    sealed class Series(MatchConfig first, bool rematch, string[] hosts)
    {
        public MatchConfig First { get; } = first;
        public bool Rematch { get; } = rematch;
        public string[] Hosts { get; } = hosts;
        public List<(GameKind Game, Scoreboard Scores)> Completed { get; } = [];
        public bool Final => Completed.Count == First.Rounds;
    }

    sealed class Review(string roundId, string last, long now)
    {
        public string RoundId { get; } = roundId;
        public string Last { get; } = last;
        public long Until = now + 20 * Stopwatch.Frequency;
        public bool Extended, Summary, Rejected;
        public HashSet<string> Skips { get; } = [];
        public string[]? Voters;
        public Dictionary<string, bool> Ballots { get; } = [];
        public bool Voting => Voters != null && !Rejected;
        public int Needed => (Voters?.Length ?? 0) / 2 + 1;
        public int Yes => Ballots.Values.Count(x => x);
    }

    Series? series;
    Review? review;

    object? SeriesState() => series is { } s ? new
    {
        s.Rematch, round = Math.Min(s.Completed.Count + 1, s.First.Rounds),
        scores = s.Completed.LastOrDefault().Scores?.Rows
    } : null;

    // 자동 조작을 선택해도 직접 감상·투표할 수 있다. 접속하지 않은 AI와 관전자는 제외한다.
    IEnumerable<string> Connected() => slots.Where(s => s.Enabled && s.Client != null).Select(s => s.Id);

    object ReviewState(Review r) => new
    {
        type = "review", r.RoundId, r.Summary, r.Extended, skips = Connected().Where(r.Skips.Contains), participants = Connected().Count(),
        remaining = Math.Max(0, (int)Ms(Stopwatch.GetTimestamp(), r.Until)),
        canPlead = r.Summary && !series!.Rematch && r.Voters == null,
        r.Voting, r.Voters, voted = r.Voters?.Where(r.Ballots.ContainsKey), r.Yes, r.Needed, r.Rejected,
    };

    public void ReviewAction(Client client, string? roundId, string action)
    {
        lock (gate)
        {
            if (review is not { } r || r.RoundId != roundId) return;
            var host = client.Role == Role.Host && watchers.Contains(client);
            var slot = client.Slot;
            if (slot == null ? !host : slot.Client != client) return;
            var now = Stopwatch.GetTimestamp();
            if ((!r.Summary || r.Voting) && now >= r.Until) return;
            var id = slot?.Id;
            var empty = host && id == null && !Connected().Any();
            switch (action)
            {
                case "skip" when !r.Summary && empty:
                    r.Until = now;
                    break;
                case "skip" when !r.Summary && id != null:
                    if (!r.Skips.Add(id)) return;
                    break;
                case "extend" when !r.Summary && !r.Extended:
                    r.Extended = true;
                    r.Until += 20 * Stopwatch.Frequency;
                    if (id != null) r.Skips.Remove(id);
                    break;
                // 방장 혼자일 때만 확인 창을 거친 전용 명령을 받는다. 다른 참가자가 돌아왔으면 다시 투표해야 한다.
                case "soloPlead" when host && r.Summary && !series!.Rematch && r.Voters == null &&
                    (empty || id == r.Last && !Connected().Any(x => x != id)):
                    Restart(r);
                    return;
                case "plead" when r.Summary && id == r.Last && !series!.Rematch && r.Voters == null:
                    r.Voters = [.. Connected().Where(x => x != id)];
                    r.Until = now + 20 * Stopwatch.Frequency;
                    storage.RecordPlea(r.RoundId, slot!.Name, false);
                    break;
                case "yes" or "no" when id != null && r.Voting && r.Voters!.Contains(id):
                    if (!r.Ballots.TryAdd(id, action == "yes")) return;
                    break;
                default: return;
            }
            Changed();
            AdvanceReview(r, now);
        }
    }

    void AdvanceReview(Review r, long now)
    {
        if (!r.Summary)
        {
            if (now < r.Until && (r.Skips.Count == 0 || !Connected().All(r.Skips.Contains))) return;
            if (!series!.Final)
            {
                ToLobby();
                return;
            }
            r.Summary = true;
            Changed();
        }
        else if (r.Voting)
        {
            if (r.Yes >= r.Needed) Restart(r);
            else if (now >= r.Until || r.Voters!.Length - r.Ballots.Count + r.Yes < r.Needed)
            {
                r.Rejected = true;
                Changed();
            }
        }
    }

    void Restart(Review r)
    {
        storage.RecordPlea(r.RoundId, slots.Single(s => s.Id == r.Last).Name, true);
        config = series!.First;
        series = new(config, true, series.Hosts);
        ToLobby();
        Save();
        Start();
    }

    void ToLobby()
    {
        review = null;
        lastResult = null;
        Phase = Phase.Lobby;
        Changed();
    }
}
