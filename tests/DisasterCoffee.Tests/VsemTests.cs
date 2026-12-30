using DisasterCoffee.Core;

namespace DisasterCoffee.Tests;

public class VsemTests
{
    static ShapeGame Game(int seed, AiLevel ai = AiLevel.Expert, bool hide = false) =>
        new(new() { Game = GameKind.Shape, Shape = Shape.Vsem, Ai = ai, HideTicks = hide },
            ["a", "b", "c", "d"], BitConverter.GetBytes(seed));

    [Fact]
    public void Questions_cover_every_scale_and_replay_from_seed()
    {
        var found = new HashSet<(int, int)>();
        var heights = new HashSet<int>();
        var tilts = new HashSet<int>();
        var longer = false;
        var shorter = false;
        for (var i = 0; i < 500; i++)
        {
            var q = Game(i).Vsem!;
            Assert.Equal(q, Game(i, hide: true).Vsem);
            Assert.InRange(q.TargetNm / q.ToNm(1000), .2, .8);
            Assert.InRange(q.DrawHeight, 620, 710);
            Assert.Equal((double)q.ScaleNm, q.ToNm(1000.0 / q.Divisor), 8);
            var limit = q.ToNm(50) + q.TargetNm * .1;
            Assert.Equal(limit, q.ZeroErrorNm, 8);
            Assert.Equal(5000, q.Score(q.TargetNm + limit / 2));
            Assert.Equal(0, q.Score(q.TargetNm - limit));
            Assert.Equal(0, q.Score(q.TargetNm + limit + 1));
            heights.Add(q.DrawHeight);
            Assert.InRange(Math.Abs(q.TiltDegrees), 9, 18);
            tilts.Add(q.TiltDegrees);
            found.Add((q.Divisor, q.ScaleNm));
            longer |= q.TargetNm > q.ScaleNm;
            shorter |= q.TargetNm < q.ScaleNm;
        }
        Assert.Equal(20, tilts.Count);
        Assert.True(longer && shorter && heights.Count > 50);
        Assert.True(found.SetEquals([(2, 1000), (2, 700), (2, 500), (2, 400),
            (3, 500), (3, 400), (3, 300), (3, 200), (4, 100), (4, 150), (4, 200), (4, 250)]));
    }

    [Theory]
    [InlineData(200, 70)]
    [InlineData(500, 100)]
    [InlineData(800, 130)]
    public void Tolerance_adapts_to_target_and_not_bar_width(int target, int limit)
    {
        foreach (var (divisor, nm) in new[] { (2, 500), (3, 300), (4, 250) })
        {
            var q = new VsemQuestion(divisor, nm, target * divisor * nm / 1000, 670, -12);
            Assert.Equal(q.ToNm(limit), q.ZeroErrorNm, 8);
            Assert.Equal(9000, q.Score(q.ToNm(target + limit / 10.0)));
            Assert.Equal(0, q.Score(q.ToNm(target - limit)));
            Assert.Equal(0, q.Score(q.ToNm(target + limit)));
        }
    }

    [Fact]
    public void Endpoints_stay_above_scale_and_score_uses_question_tolerance()
    {
        var g = Game(13);
        var q = g.Vsem!;
        Assert.False(g.Submit(0, [(10, q.DrawHeight), (20, 1)]));
        Assert.False(g.Submit(0, [(10, 30), (20, q.DrawHeight + 1)]));
        Assert.False(g.Submit(0, [(10, 30), (double.NaN, 0)]));
        Assert.False(g.Submit(0, [(10, 30), (1001, 20)]));
        Assert.False(g.Submit(0, [(10, 30), (12, 30)]));
        var scale = 1000.0 / q.Divisor;
        var target = scale * q.TargetNm / q.ScaleNm;
        Assert.True(g.Submit(0, [(10, 200), (10 + target, 200)]));
        Assert.False(g.Submit(0, [(10, 200), (50, 200)]));
        Assert.Equal(10000, g.ScoreOf(0));
        Assert.Equal((double)q.TargetNm, g.LengthNmOf(0));
        var tolerance = 50 + target / 10;
        Assert.True(g.Submit(1, [(800, 100), (800 - target + tolerance / 2, 100)]));
        Assert.Equal(5000, g.ScoreOf(1));
        for (var i = 2; i < 4; i++)
        {
            Assert.True(g.Submit(i, [(20, 100), (20 + target + (i == 2 ? tolerance : -tolerance), 100)]));
            Assert.Equal(0, g.ScoreOf(i));
        }
    }

    [Fact]
    public void Expert_mean_is_near_ninety_and_all_levels_submit_legal_lines()
    {
        var means = new List<double>();
        foreach (var level in Enum.GetValues<AiLevel>())
        {
            var scores = new List<double>();
            for (var seed = 0; seed < 500; seed++)
            {
                var game = Game(seed, level, seed % 2 == 1);
                for (var i = 0; i < 4; i++)
                {
                    Assert.False(game.AiStep(i, 3999));
                    Assert.True(game.AiStep(i, 9000));
                    scores.Add(game.ScoreOf(i) / 100.0);
                }
            }
            means.Add(scores.Average());
            Console.WriteLine($"VSEM {level} {means[^1]:F2}");
        }
        Assert.InRange(means[2], 89, 91);
        Assert.True(means[0] < means[1] && means[1] < means[2]);
    }
}
