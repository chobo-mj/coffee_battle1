# <img src="docs/images/icon.webp" width="40" alt=""> 재난 커피 (Disaster Coffee)

점심 커피 살 사람을 정하는 실시간 멀티플레이 게임입니다. **재난 커피, 도형 그리기, 경마** 중에서 고릅니다.

2~50명이 함께 할 수 있습니다. **방장 한 명만 프로그램을 실행**하고, 나머지는 설치 없이 브라우저로 들어옵니다.

## 사용법

> **방장이 접속을 열고 참가 주소를 보내야 다른 사람이 들어올 수 있습니다.** 모두 같은 사내망(같은 공유기)에 있어야 합니다.

### 방장: 서버 열고 주소 보내기

[최신 버전 ZIP](https://github.com/chobo-mj/coffee_battle1/releases/latest)을 받아 압축을 풀고 `DisasterCoffee.exe`를 실행하면 방장 화면이 열립니다.

**① [참가 접속 열기]** 를 누릅니다. Windows 방화벽 창이 뜨면 회사 정책에 맞게 허용합니다.

![방장 화면 위쪽의 참가 접속 열기 버튼](docs/images/1-open.webp)

**② [참가 주소 복사]** 를 눌러 메신저로 모두에게 보냅니다. 방장 창의 `127.0.0.1` 주소는 방장 PC에서만 열립니다.

![접속을 연 뒤 나타난 참가 주소와 복사 버튼](docs/images/2-copy.webp)

### 참가자: 받은 주소로 들어가기

받은 주소를 Edge나 Chrome에서 열면 이름을 쓰는 창이 나옵니다. **③ 이름**을 쓰고 **④ [들어가기]** 를 누릅니다.

![참가자에게 보이는 이름 입력 화면](docs/images/3-join.webp)

**⑤ [준비하기]** 를 누르고 기다립니다.

![참가자 대기실](docs/images/4-lobby.webp)

### 방장: 시작하기

들어온 사람이 명단에 나타납니다. 게임을 고르고 **⑥ [게임 시작]** 을 누릅니다.

![참가자가 모인 방장 화면과 게임 시작 버튼](docs/images/5-start.webp)

- 방장도 하려면 명단에 내 이름을 추가하고 **[방장도 참가]** 에서 고릅니다.
- 접속하지 않은 사람은 AI가 대신합니다.
- 접속이 안 되면 [실행방법.txt](docs/실행방법.txt)의 문제 해결을 보세요.

## 개발

.NET 10 SDK가 필요합니다. `tools/publish.sh`가 배포용 ZIP을 `artifacts`에 만듭니다.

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
