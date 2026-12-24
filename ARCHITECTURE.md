# 시스템 아키텍처

## 구조 선택
단일 Windows 방장 프로세스 안에 WPF UI와 ASP.NET Core Kestrel을 호스팅한다. C# .NET 10 LTS 후보(정확 SDK는 M0 고정), 외부 실행 서버/DB 없음. Canvas 2D와 plain JavaScript ES modules를 로컬 정적 자산으로 포함. 게임 로직은 C# 서버 권한 방식, 브라우저는 입력 전송·보간·시각화 전용. 1차는 외부 물리엔진 없이 원형 충돌을 직접 구현한다(50명 목표, 단순성과 재현성 우선).

```mermaid
flowchart LR
  H[WPF Host UI] --> C[Application / Room commands]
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

## 제안 폴더
- src/DisasterCoffee.Host: WPF, 서버 lifecycle, UI dispatcher, publish 대상
- src/DisasterCoffee.Server: Kestrel, wwwroot/app, HTTP/WS 라우팅, 세션·rate limit, snapshot broadcaster
- src/DisasterCoffee.Application: RoomService, roster/session command, MatchCoordinator, HistoryService 및 저장소 포트
- src/DisasterCoffee.Core: World, fixed tick, Physics, Damage, Score, Disaster 추상화, AI 관측 인터페이스, RNG
- src/DisasterCoffee.Storage: JSON settings/profiles/history, atomic write, schema migration
- tests/{Core,Server,Integration,Simulation}: 각각 순수 단위·프로토콜·E2E·headless
- tools/NetworkCheck 및 tools/LoadRunner: M0 진단 및 M6 부하 검증. 내부 실측값 공개 repo 반출 금지.

Host→Server/Application/Storage, Server→Application→Core, Storage→Application 포트. Core는 WPF/HTTP/IO 미참조. 하나의 RoundWorld는 한 게임 루프가 독점 소유하며 외부에 불변 DTO를 반환한다.

## 파이프라인과 시간
룸 상태 Idle→Lobby→Countdown→Playing→Result→Lobby. 취소는 Aborted(당첨 없음). Starting은 내부 전이만 허용하고 중복 클릭은 무시. 실제 시작 시 monotonic clock T0, roster/config 확정, 난수 commit. 30Hz tick에서 (1) 세션/입력 큐 소모 (2) 재난 예고/활성 및 외력 샘플 (3) AI 공개 관측·입력 결정 (4) 이동/충돌/길막 (5) 환경 피해/부활 (6) 점수 (7) 불변 snapshot 작성. 20Hz 송신은 최신 snapshot만 유지하고 시뮬레이션을 기다리지 않도록 한다. 30→20 전송은 누적 phase 기준.
입력은 tick 경계에서 적용, 최대 3개 catch-up tick, 지연 시 stale 입력 폐기. 심각한 stall로 시뮬레이션 공정성 훼손 시 Aborted; 단조 deadline을 넘겨 추가 피해를 계산하지 않는다. 결과는 60초 이하로 확정되는 정상 실행이 목표이며 프로세스 정지/OS 정지는 보장 불가. 복구 시 무효 처리.

## 모델
- ParticipantProfile: uuid, displayName, enabled, createdAt; 같은 이름 표시 금지(정규화 후 비교).
- LobbySlot: participantId, joinState, ready, controller, connectionGeneration; 자리 없는 사람도 roster에 포함 가능.
- MatchConfig: roundId, duration, penaltyCount K, collisionMode, disasterDifficulty, luckLevel, aiMode, roster IDs, rulesVersion.
- ActorState: id, position/velocity, hp, damageTotal, respawnAtTick, invulnerableUntilTick, dashReadyTick, controller, phaseUntilTick.
- HazardState: id, kind, warning/active/end tick, public geometry, public motion.
- RoundResult: roundId, locked config hash, seed disclosure/commit, rank, K ids, damage cause counters, duration, status, utc timestamp. 개인을 특정하는 실제 이름은 운영 PC 내부에만 저장.
- Command envelope: type, roundId, session identity derived from server, generation, seq, receivedTick, payload.

## 경계 및 신뢰
WS 클라이언트는 자기 슬롯 입력만 가능. 서버에서 세션·순번·현재 상태 검증. 로컬 WPF에만 방장 설정 권한; HTTP admin endpoint 미노출. 게임 중 방장도 시드, 물리, 점수 변경 불가. 호스트 OS를 완전히 신뢰할 수 없는 경우 악의적 바이너리 수정이나 반복 취소는 기술적으로 방지 불가; 취소 기록과 시드 공개로 투명성을 높인다. 참가자 간 충돌을 허용하므로 간접 방해를 전부 제거할 수는 없다.

## 저장·수명
LocalAppData/DisasterCoffee 아래 versioned settings.json, profiles.json, history.jsonl(또는 원자 교체 가능한 구조), 임시/백업 파일은 같은 폴더에만 생성. 회사 정책상 디스크 쓰기가 금지되면 M0 결정 후 메모리 모드 사용, 종료 후 기록 없음 표시. 세션 코드/토큰/키는 메모리 또는 승인된 인증서 저장소만. 저장은 게임 루프 외부 작업; 결과 roundId로 멱등성 보장. 시작 중 오류는 UI에 원인, 재시도/종료; 종료 시 WS close, loop cancel, 저장 flush(최대 3초), 포트 해제. 실행 중 중복 인스턴스는 안내 후 활성 인스턴스 이동 또는 종료.
