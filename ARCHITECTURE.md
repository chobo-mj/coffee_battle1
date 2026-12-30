# 시스템 아키텍처

## 구조 선택
단일 방장 프로세스(콘솔 EXE) 안에 ASP.NET Core Kestrel을 호스팅하고, 방장 화면은 127.0.0.1에만 열리는 웹 페이지로 제공한다(WPF 대신 선택: 배포 구조가 단순하고 개발 환경에서 전부 자동 검증할 수 있다). C# .NET 10 LTS(global.json), 외부 실행 서버/DB 없음. Canvas 2D와 plain JavaScript ES modules를 로컬 정적 자산으로 포함. 게임 로직은 C# 서버 권한 방식, 브라우저는 입력 전송·보간·시각화 전용. 1차는 외부 물리엔진 없이 원형 충돌을 직접 구현한다(50명 목표, 단순성과 재현성 우선).

```mermaid
flowchart LR
  H[Host page, loopback only] --> C[Application / Room commands]
  B[Browser clients] <-->|WS + JSON| S[Kestrel]
  S --> C
  C --> E[Single writer simulation 30Hz]
  E --> A[AI policy]
  E --> D[Disaster registry]
  E --> P[Physics / damage / scoring]
  E --> Q[Immutable snapshot]
  Q --> S
  Q --> H
  C --> R[Local persistence]
```

## 폴더
- src/DisasterCoffee.Core: 순수 시뮬레이션. `World`(고정 틱·이동·충돌·피해·순위), `DisasterScheduler`(재난 생성·회피 가능성 검사), `Hazard`(도형과 판정), `AiBrain`, `Rng`, `ShapeGame`(도형 채점), `RaceGame`·`Vehicle`(경마 규칙과 탈것 표)
- src/DisasterCoffee.Server: `Room`(명단·세션·경기 루프·방송), `WebServer`(Kestrel·정적 파일·WS 검증), `Client`(송신 큐), `Storage`(로컬 JSON), `Pause`(게임 루프 타이머), `wwwroot`(화면과 이미지, EXE에 내장)
- tests/DisasterCoffee.Tests: Core 단위·시드 검증, 실제 Kestrel+WebSocket 통합 테스트
- tools/Runner: `sim` 전원 AI 통계, `race` 경마 탈것 균형, `load` 50명 부하. tools/art: 이미지 아틀라스 제작. tools/publish.sh: 배포 ZIP

의존 방향은 Server→Core 하나뿐이고 Core는 HTTP/IO를 모른다. 경기 상태는 Room의 잠금 안에서만 바뀐다.

## 파이프라인과 시간
규칙 버전 7의 VsemQuestion은 독립 RNG로 막대 길이와 단위, 목표, 금지 영역 경계, 기울기를 결정한다. ShapeGame이 끝점과 점수를 검증한다. 클라이언트는 서버 문제에 따라 막대를 회전해 그리고 재접속해도 같은 문제를 받는다. Windows의 HostWindow는 실행 전 열려 있던 창을 제외한 새 Edge 방장 창만 최대화한다.

서버의 단계는 Lobby→Playing→Result→Lobby다. Playing에는 카운트다운과 동점 판정이 포함된다. Room.Series는 명단을 잠그고 첫 설정과 각 라운드의 Scoreboard를 보관한다. Scoreboard는 게임별 값을 0.01점 단위로 환산하고 슬롯별로 더한다. 마지막 라운드에서만 누적 점수로 동점 판정과 담당 결정을 한다. Result에는 감상·최종 발표·재경기 투표가 포함된다. 단조 시계와 같은 잠금으로 전환하며 가결되거나 방장 단독 재경기가 확인되면 합계를 비우고 재경기 첫 판으로 간다. 진행 중인 승부는 메모리에서만 유지하고 완료한 각 라운드와 조르기 여부는 history.json에 남긴다. 취소는 Aborted(당첨 없음). Starting은 내부 전이만 허용하고 중복 클릭은 무시. 실제 시작 시 monotonic clock T0, roster/config 확정, 난수 commit. 30Hz tick에서 (1) 세션/입력 큐 소모 (2) 재난 예고/활성 및 외력 샘플 (3) AI 공개 관측·입력 결정 (4) 이동/충돌/길막 (5) 환경 피해/부활 (6) 점수 (7) 불변 snapshot 작성. 송신도 30Hz이며 연결마다 최신 snapshot만 유지해 시뮬레이션이 기다리지 않는다.
입력은 tick 경계에서 적용, 최대 3개 catch-up tick, 지연 시 stale 입력 폐기. 심각한 stall로 시뮬레이션 공정성 훼손 시 Aborted; 단조 deadline을 넘겨 추가 피해를 계산하지 않는다. 루프는 4ms마다 깨어나며, Windows의 Thread.Sleep은 그 두세 배를 쉬므로 고해상도 타이머를 쓴다. 루프가 0.1초 넘게 돌지 못했으면 서버가 멈췄던 것으로 본다: 멈춘 시간은 참가자가 조용했거나 늦은 시간으로 세지 않고, 깨어난 뒤 0.5초 동안 밀린 입력을 받아 준다. 승부가 나기 전에 2초 넘게 멈추면 어느 게임이든(7초 맞추기 포함) 무효다. 결과는 60초 이하로 확정되는 정상 실행이 목표이며 프로세스 정지/OS 정지는 보장 불가. 복구 시 무효 처리.

## 모델
- ParticipantProfile: uuid, displayName, enabled, createdAt; 같은 이름 표시 금지(정규화 후 비교).
- LobbySlot: participantId, joinState, ready, controller, connectionGeneration; 자리 없는 사람도 roster에 포함 가능.
- MatchConfig: roundId, duration, penaltyCount K, collisionMode, disasterDifficulty, luckLevel, aiMode, roster IDs, rulesVersion.
- ActorState: id, position/velocity, hp, damageTotal, respawnAtTick, invulnerableUntilTick, dashReadyTick, controller, phaseUntilTick.
- HazardState: id, kind, warning/active/end tick, public geometry, public motion.
- RoundResult: roundId, locked config hash, seed disclosure/commit, rank, K ids, damage cause counters, duration, status, utc timestamp. 개인을 특정하는 실제 이름은 운영 PC 내부에만 저장.
- Command envelope: type, roundId, session identity derived from server, generation, seq, receivedTick, payload.

## 경계 및 신뢰
WS 클라이언트는 자기 슬롯 입력만 가능. 서버에서 세션·순번·현재 상태 검증. 방장 명령은 127.0.0.1 서버에서 방장 키로 인증한 연결만 가능하고, 참가자용 서버에는 방장 화면 자체가 없다. 게임 중 방장도 시드, 물리, 점수 변경 불가. 호스트 OS를 완전히 신뢰할 수 없는 경우 악의적 바이너리 수정이나 반복 취소는 기술적으로 방지 불가; 취소 기록과 시드 공개로 투명성을 높인다. 참가자 간 충돌을 허용하므로 간접 방해를 전부 제거할 수는 없다.

## 저장·수명
LocalAppData/DisasterCoffee 아래 settings.json(설정+명단), history.json(원자 교체 저장), running.lock(이 폴더를 쓰는 프로그램이 하나뿐이라는 표시), 임시/백업 파일은 같은 폴더에만 생성. 회사 정책상 디스크 쓰기가 금지되면 M0 결정 후 메모리 모드 사용, 종료 후 기록 없음 표시. 세션 코드/토큰/키는 메모리 또는 승인된 인증서 저장소만. 저장은 게임 루프 외부 작업; 결과 roundId로 멱등성 보장. 쓰지 못하면 방장 화면에 알리고 2초마다 다시 쓴다. 다른 프로그램이 잡고 있어 2초 안에 읽지 못한 파일과 켠 뒤에 나타난 파일(늦게 연결된 드라이브 등)은 읽은 적이 없으므로 그 실행 동안 덮어쓰지 않는다. 손으로 고친 파일은 빠지거나 겹친 줄만 건너뛰고 읽으며, JSON이 깨졌으면 .broken으로 옆에 보관하고 새로 시작한다. 시작 중 오류는 UI에 원인, 재시도/종료; 종료 시 loop cancel, WS close(안내를 보내고 0.1초 뒤), 저장 flush(최대 2초), 포트 해제. 같은 저장 폴더로 하나 더 켜면 이미 켜져 있다고 안내하고 종료한다(둘이 같은 파일에 쓰면 서로의 기록을 지운다).
