using System.Text.Json.Serialization;

namespace DisasterCoffee.Core;

[JsonConverter(typeof(JsonStringEnumConverter<HazardKind>))]
public enum HazardKind { Meteor, Laser, Lightning, Floor, Gust, Flood }

/// <summary>
/// 재난 하나의 공개 정보. 모양은 틱만의 함수라서 서버 판정, AI 예측, 브라우저 렌더가 같은 식을 쓴다.
/// Warn~Start: 예고(무피해), [Start, End): 활성.
/// </summary>
public sealed record Hazard
{
    public const double Cell = 80;

    public int Id { get; init; }
    public required HazardKind Kind { get; init; }
    public required int Warn { get; init; }
    public required int Start { get; init; }
    public required int End { get; init; }

    /// <summary>Meteor/Laser/Lightning의 중심. Flood는 최종 안전 구역의 왼쪽 위.</summary>
    public double X { get; init; }
    public double Y { get; init; }
    /// <summary>Meteor 반지름, Laser/Lightning 반폭.</summary>
    public double R { get; init; }
    public double Angle { get; init; }
    /// <summary>Laser 회전 속도(rad/s).</summary>
    public double Omega { get; init; }
    /// <summary>Gust 외력(u/s).</summary>
    public double Fx { get; init; }
    public double Fy { get; init; }
    /// <summary>Floor의 위험 타일 번호(행 우선).</summary>
    public int[]? Cells { get; init; }
    public double MapW { get; init; }
    public double MapH { get; init; }
    /// <summary>Flood 최종 안전 구역 크기와 축소가 끝나는 틱.</summary>
    public double W { get; init; }
    public double H { get; init; }
    public int Full { get; init; }

    bool[]? cellMap;
    int Columns => (int)Math.Round(MapW / Cell);

    public bool Damages => Kind != HazardKind.Gust;
    public bool IsActive(int tick) => tick >= Start && tick < End;

    public double AngleAt(double tick) => Angle + Omega * Math.Max(0, tick - Start) * Rules.Dt;

    public (double X0, double Y0, double X1, double Y1) ZoneAt(double tick)
    {
        var k = Math.Clamp((tick - Start) / (Full - Start), 0, 1);
        return (X * k, Y * k, MapW + (X + W - MapW) * k, MapH + (Y + H - MapH) * k);
    }

    /// <summary>위험 영역 경계까지의 부호 있는 거리(음수면 영역 안). 활성 여부는 따지지 않는다.</summary>
    public double Distance(double x, double y, double tick)
    {
        switch (Kind)
        {
            case HazardKind.Meteor:
                return Math.Sqrt((x - X) * (x - X) + (y - Y) * (y - Y)) - R;
            case HazardKind.Laser:
            case HazardKind.Lightning:
                var a = AngleAt(tick);
                return Math.Abs((x - X) * Math.Sin(a) - (y - Y) * Math.Cos(a)) - R;
            case HazardKind.Floor:
                return FloorDistance(x, y);
            case HazardKind.Flood:
                // 몸 중심이 커피에 잠겨야 맞은 것으로 본다.
                var z = ZoneAt(tick);
                return Math.Min(Math.Min(x - z.X0, z.X1 - x), Math.Min(y - z.Y0, z.Y1 - y)) + Rules.HurtRadius;
            default:
                return double.MaxValue;
        }
    }

    double FloorDistance(double x, double y)
    {
        int cols = Columns, rows = (int)Math.Round(MapH / Cell);
        if (cellMap == null)
        {
            var map = new bool[cols * rows];
            foreach (var c in Cells!) map[c] = true;
            cellMap = map;
        }
        int cx = Math.Clamp((int)(x / Cell), 0, cols - 1), cy = Math.Clamp((int)(y / Cell), 0, rows - 1);
        if (cellMap[cy * cols + cx])
            return -Math.Min(Math.Min(x - cx * Cell, (cx + 1) * Cell - x), Math.Min(y - cy * Cell, (cy + 1) * Cell - y));
        var best = Cell;
        for (var j = Math.Max(0, cy - 1); j <= Math.Min(rows - 1, cy + 1); j++)
            for (var i = Math.Max(0, cx - 1); i <= Math.Min(cols - 1, cx + 1); i++)
            {
                if (!cellMap[j * cols + i]) continue;
                var dx = Math.Max(0, Math.Max(i * Cell - x, x - (i + 1) * Cell));
                var dy = Math.Max(0, Math.Max(j * Cell - y, y - (j + 1) * Cell));
                best = Math.Min(best, Math.Sqrt(dx * dx + dy * dy));
            }
        return best;
    }

    /// <summary>이번 틱에 맞았는가. 회전 레이저가 틱 사이로 건너뛰지 않게 반 틱 전도 본다.</summary>
    public bool Hits(double x, double y, int tick) =>
        Damages && IsActive(tick) &&
        (Distance(x, y, tick) < Rules.HurtRadius || (Omega != 0 && tick > Start && Distance(x, y, tick - 0.5) < Rules.HurtRadius));
}
