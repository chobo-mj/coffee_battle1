namespace DisasterCoffee.Core;

/// <summary>탈것의 돌발 행동 하나. 속도 배율과 시간을 차례로 겪는다.</summary>
public sealed record Antic(string Text, params (double Speed, double Seconds)[] Steps)
{
    /// <summary>길 위의 장애물에 닿지 않는다.</summary>
    public bool Fly { get; init; }
    /// <summary>방해나 사고를 한 번 막아 주는 우산을 얻는다.</summary>
    public bool Shield { get; init; }
    /// <summary>아이템을 하나 주워 온다.</summary>
    public bool Find { get; init; }
    /// <summary>옆 길로 샌다.</summary>
    public bool Drift { get; init; }
}

/// <summary>
/// 능력치는 1~5. 똘끼(Quirk)를 뺀 다섯 개의 합은 모두 15로 같다.
/// Tune은 `Runner race`로 수천 판을 돌려 담당이 될 확률이 비슷해지게 맞춘 속도 보정이다.
/// </summary>
public sealed record Vehicle(string Key, string Name, int Speed, int Accel, int Stability, int Boost, int Luck, int Quirk, double Tune, string About, Antic[] Antics)
{
    public static readonly Vehicle[] All =
    [
        new("chair", "사무실 의자", 5, 4, 1, 3, 2, 4, 0.969, "가끔 제자리에서 빙글빙글", [new("빙글빙글~", (.2, 1.1)), new("의자 밀기!", (1.6, 1))]),
        new("snail", "거대 달팽이", 1, 2, 5, 4, 3, 1, 1.007, "부딪혀도 완전히 멈추지 않음", [new("쭈우욱!", (1.7, 1.5))]),
        new("robot", "로봇청소기", 3, 3, 2, 2, 5, 4, 1.077, "뒤로 가서 청소하다 아이템을 주움", [new("여기 먼지가!", (-.4, .8)) { Find = true }]),
        new("duck", "고무 오리", 3, 3, 1, 4, 4, 5, 1.004, "통통 튀어서 예측 불가", [new("통! 통!", (1.9, .5), (.3, .4), (1.9, .5)) { Fly = true }, new("삐익?", (.2, .9))]),
        new("banana", "바나나", 4, 5, 1, 4, 1, 5, 1.015, "앞으로도 뒤로도 미끄러짐", [new("미끄덩!", (2, .9)), new("미끄덩?", (-.6, .8))]),
        new("horse", "진짜 말", 5, 3, 3, 2, 2, 3, 0.976, "풀을 보면 식사하고 힘이 남", [new("풀이다!", (0, .8), (1.5, 1))]),
        new("cart", "마트 카트", 4, 2, 2, 3, 4, 3, 0.986, "바퀴가 말을 안 들어 옆길로 샘", [new("바퀴가 왜 이래!", (1.15, .8)) { Drift = true }, new("1+1 발견!", (.6, .8)) { Find = true }]),
        new("toilet", "변기", 2, 3, 4, 5, 1, 3, 0.988, "물을 내리면 급발진", [new("쏴아아!", (1.8, 1.2))]),
        new("carpet", "양탄자", 4, 3, 2, 2, 4, 2, 0.972, "장애물 위로 날아감", [new("둥실~", (1.15, 2.5)) { Fly = true }]),
        new("dog", "대형견", 3, 5, 2, 3, 2, 4, 1.005, "다람쥐를 보면 쫓아감", [new("다람쥐다!", (1.6, 1)) { Drift = true }, new("킁킁…", (.2, .9))]),
        new("washer", "세탁기", 2, 2, 5, 4, 2, 3, 1.002, "탈수 모드로 덜덜덜 질주", [new("탈수 시작!", (1.5, 1.6))]),
        new("bed", "침대", 3, 1, 5, 2, 4, 1, 1.023, "깜빡 졸다가 벌떡", [new("쿨쿨…", (.1, .8), (1.9, 1.2))]),
        new("stroller", "유모차", 3, 4, 4, 1, 3, 2, 0.994, "길을 비켜 주고 우산도 받음", [new("비켜 주세요~", (1.2, 1.5)) { Shield = true }]),
        new("rocket", "불량 로켓", 5, 1, 1, 5, 3, 5, 0.989, "점화가 될 때도, 안 될 때도", [new("점화 성공!", (2.2, .9)), new("점화 실패…", (.2, 1))]),
        new("fish", "붕어빵", 3, 3, 4, 3, 2, 2, 0.987, "뜨끈해지면 빨라짐", [new("다시 뜨끈!", (1.3, 2.5))]),
        new("ostrich", "타조", 5, 5, 2, 1, 2, 3, 0.998, "놀라면 땅에 머리를 박음", [new("머리 쏙!", (0, 1))]),
    ];
}
