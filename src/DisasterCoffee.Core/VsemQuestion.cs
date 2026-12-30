namespace DisasterCoffee.Core;

/// <summary>한 라운드에 모두가 보는 기준 막대와 목표. 거리 단위는 nm, 좌표는 종이 한 변 1000 기준.</summary>
public sealed record VsemQuestion(int Divisor, int ScaleNm, int TargetNm, int DrawHeight, int TiltDegrees)
{
    static readonly int[][] Scales = [[1000, 700, 500, 400], [500, 400, 300, 200], [100, 150, 200, 250]];

    public static VsemQuestion Create(Rng rng)
    {
        var index = rng.Next(Scales.Length);
        var scale = Scales[index][rng.Next(4)];
        // 막대와 독립적으로 캔버스 폭 20~80%를 5 nm 단위로 출제한다.
        var divisor = index + 2;
        var fifth = scale * divisor / 5;
        var target = fifth + 5 * rng.Next(3 * fifth / 5 + 1);
        var height = 620 + rng.Next(91);
        var tilt = (rng.Next(2) == 0 ? -1 : 1) * (9 + rng.Next(10));
        return new(divisor, scale, target, height, tilt);
    }

    public double ToNm(double distance) => distance * Divisor * ScaleNm / ShapeGame.Size;
    double ToUnits(double nm) => nm * ShapeGame.Size / (Divisor * ScaleNm);

    // 폭의 절반이 목표일 때 10% 오차를 기준으로 짧은 문제는 7%, 긴 문제는 13%까지 조절한다.
    public double ZeroErrorNm => ToNm(ShapeGame.Size * .05) + TargetNm / 10.0;
    public int Score(double nm) =>
        (int)Math.Round(10000 * Math.Max(0, 1 - Math.Abs(nm - TargetNm) / ZeroErrorNm));

    public bool Inside((double X, double Y) p) =>
        p.X is >= 0 and <= ShapeGame.Size && p.Y >= 0 && p.Y < DrawHeight;

    public (double X, double Y)[] Ideal((double X, double Y) a, (double X, double Y) b, double distance)
    {
        var ratio = ToUnits(TargetNm) / distance;
        return [a, (a.X + (b.X - a.X) * ratio, a.Y + (b.Y - a.Y) * ratio)];
    }

    public (double X, double Y)[] AiStroke(Rng rng, AiLevel level)
    {
        // 고급의 평균 오차는 해당 문제 허용 오차의 10%. 사람과 같은 정수 좌표를 제출해 같은 방식으로 채점한다.
        var spread = level switch { AiLevel.Novice => .8, AiLevel.Normal => .5, _ => .2 };
        var length = ToUnits(TargetNm + ZeroErrorNm * rng.Range(-spread, spread));
        var tilt = rng.Range(-.4, .4);
        var dx = Math.Round(length * Math.Cos(tilt));
        var dy = Math.Round(length * Math.Sin(tilt));
        var x = Math.Round((ShapeGame.Size - dx) / 2);
        var y = Math.Round((DrawHeight - dy) / 2);
        return [(x, y), (x + dx, y + dy)];
    }
}
