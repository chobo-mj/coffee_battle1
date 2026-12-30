using System.Security.Cryptography;
using System.Text;

namespace DisasterCoffee.Core;

public enum GameKind { Disaster, Shape, Race }
public enum Shape { Circle, Square, Line, Angle, Vsem }
public enum Difficulty { Easy, Normal, Hard }
public enum CollisionMode { None, Weak, Normal, Strong }
public enum AiLevel { Novice, Normal, Expert }

public sealed record MatchConfig
{
    public const string RulesVersion = "7";

    public int Rounds { get; init; } = 1;

    public GameKind Game { get; init; } = GameKind.Disaster;
    public int DurationSeconds { get; init; } = 60;
    public int PenaltyCount { get; init; } = 1;
    public Difficulty Difficulty { get; init; } = Difficulty.Hard;
    public CollisionMode Collision { get; init; } = CollisionMode.Strong;
    public AiLevel Ai { get; init; } = AiLevel.Expert;
    public int Luck { get; init; } = 60;
    /// <summary>도형 그리기: 그릴 도형.</summary>
    public Shape Shape { get; init; } = Shape.Circle;
    /// <summary>각도기: 제시할 각도의 범위. 360 또는 720.</summary>
    public int AngleMax { get; init; } = 360;
    /// <summary>도형 그리기: 그리는 동안 선을 숨긴다.</summary>
    public bool HideLine { get; init; }
    /// <summary>도형 그리기: 종이가 계속 움직인다.</summary>
    public bool MoveCanvas { get; init; }
    public bool HideTicks { get; init; }

    /// <summary>문제가 없으면 null, 있으면 사용자에게 보여줄 이유.</summary>
    public string? Validate(int players) =>
        players is < 2 or > 50 ? "참가자는 2~50명이어야 해요." :
        Rounds is not (1 or 3) ? "단판승부 또는 세판승부를 골라 주세요." :
        DurationSeconds is not (30 or 45 or 60) ? "게임 시간은 30/45/60초만 가능해요." :
        PenaltyCount < 1 || PenaltyCount >= players ? "커피 담당 수는 1명 이상, 참가자 수보다 적어야 해요." :
        Luck is < 0 or > 100 ? "운 요소는 0~100이어야 해요." :
        AngleMax is not (360 or 720) ? "각도 범위는 360도나 720도만 가능해요." :
        !Enum.IsDefined(Game) || !Enum.IsDefined(Shape) || !Enum.IsDefined(Difficulty) || !Enum.IsDefined(Collision) || !Enum.IsDefined(Ai) ? "알 수 없는 설정값이에요." : null;

    public string Hash(IEnumerable<string> rosterIds) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
        $"v{RulesVersion}|{Rounds}|{Game}|{Shape}|{AngleMax}|{HideLine}|{MoveCanvas}|{HideTicks}|{DurationSeconds}|{PenaltyCount}|{Difficulty}|{Collision}|{Ai}|{Luck}|{string.Join(',', rosterIds)}")));

    /// <summary>시작 전에 공개하는 약속값. 끝난 뒤 seed를 공개하면 누구나 다시 계산해 확인할 수 있다.</summary>
    public static string Commit(string roundId, string configHash, byte[] seed) => Convert.ToHexStringLower(
        SHA256.HashData(Encoding.UTF8.GetBytes($"{roundId}|{configHash}|{Convert.ToHexStringLower(seed)}")));
}

public static class Rules
{
    public const int Hz = 30;
    public const double Dt = 1.0 / Hz;
    public const double Radius = 12, HurtRadius = 10;
    public const double Speed = 160, DashSpeed = 400;
    public const int DashTicks = 6, DashCooldown = 75;
    public const int MaxHp = 3, HitInvulnerable = 45, RespawnTicks = 45, RespawnInvulnerable = 30;
    public const int CountdownTicks = 3 * Hz;
    public const int FinaleTicks = 10 * Hz;   // 마지막 10초 연출
    public const int StuckTicks = 24, PhaseTicks = 15, PhaseGraceTicks = 6;

    public static (double W, double H) MapSize(int players) =>
        players <= 12 ? (720, 480) : players <= 30 ? (960, 640) : (1200, 800);
}
