# 재난 커피 (Disaster Coffee)

점심 커피 살 사람을 정하는 실시간 멀티플레이 웹 게임입니다. 쏟아지는 재난을 피하고, 30~60초 뒤 **벌점이 가장 많은 사람**이 커피를 삽니다. 방장이 도형 그리기나 말도 안 되는 경마로 바꿀 수도 있습니다.

- 2~50명, 방장 PC 한 대에서 EXE만 실행하면 나머지는 브라우저로 접속합니다. 인터넷이 필요 없습니다.
- 접속하지 않은 사람과 끊긴 사람은 AI가 대신 뜁니다.
- 원두 운석, 에스프레소 광선, 번개, 바닥 붕괴, 돌풍. 후반에는 커피가 차올라 안전 구역이 줄고 마지막 10초는 벌점이 2배입니다.
- 이동과 판정은 모두 서버가 합니다. 시작할 때 약속값을 공개하고 끝나면 시드를 공개해 조작 여부를 확인할 수 있습니다.

## 실행

[docs/실행방법.txt](docs/실행방법.txt)를 보세요. Windows용 ZIP은 GitHub Actions의 `Windows 빌드` 결과에서 받거나 직접 만들 수 있습니다.

```bash
tools/publish.sh          # artifacts/DisasterCoffee-win-x64-v1.6.0.zip
```

## 개발

.NET 10 SDK가 필요합니다.

```bash
dotnet run --project src/DisasterCoffee.Server
```
```bash
dotnet test -c Release
```
```bash
dotnet run -c Release --project tools/Runner -- sim 200
```
```bash
dotnet run -c Release --project tools/Runner -- load "<방장 주소>" 50 30 2
```

`sim`은 전원 AI 경기의 피해 분포와 자리별 편차를, `load`는 50명 접속 시 전송량과 수신 간격을 잽니다.
이미지는 `tools/art/build.py`가 생성 원본을 투명 처리해 아틀라스 한 장으로 묶은 것이고, 소리는 `tools/sound/build.py`가 CC0 녹음을 겹치고 생성한 배경음을 반복되게 다듬은 것입니다.

설계 문서는 [PLAN.md](PLAN.md)에서 시작하세요. 라이선스는 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)에 있습니다.
