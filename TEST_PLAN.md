# 테스트 및 출시 게이트

설계 기준이며 실행 결과 아님. 구현 단계마다 자동 테스트와 실제 Windows/브라우저 결과 분리 기록. 모든 테스트는 독자 테스트 명단(Unit01 등), 실제 사내 명단/로그/인증서 반출 금지.

## 기능/회귀 목록
| ID | 절차 | 합격 기준 |
|---|---|---|
| ENV-01 | W11 23H2/24H2에서 자체 포함 실행, 8080, 승인 NIC, 2 PC HTTP(S)/WS echo | 60초 echo 유지, RTT 표시, 주소 정확, 포트 해제, 외부 연결 0 |
| NET-01 | 2/10/50 슬롯, 중복 이름, K=N, 잘못된 코드를 입력 | 중복/범위 거절, roster 유지 |
| NET-02 | 타 슬롯 코드, actorId/score/위치 변조, 잘못된 seq/roundId, 초과 rate/size, Origin 변경 | 권한·검증 거절, 서버 유지, 점수 불변 |
| NET-03 | 연결 종료, 브라우저 강제종료·blur·F5, 1초 이상 heartbeat 없음 | AI 인계, 재접속 fullSync, 새 generation만 허용, 위치·피해 보존 |
| NET-04 | 느린 클라이언트, packet burst, 50 연결+5 관전, Start 중복 | bounded 큐, 다른 사용자 정상, 1 roundId |
| NET-05 | 결과 패킷 중복/유실, 경기 중 새 참가자, 호스트 중단 | 결과 멱등/fullSync, roster 변경 불가, 취소 기록 |
| RULE-01 | D=30/45/60, N=2/50, K=1/N-1, all AI, 최종 tick | 결과 확정≤D, 정확히 K, 타임아웃 추가 피해 없음 |
| RULE-02 | 2개 동시 피해, 45 tick 경계, hp=0/60 tick 부활 | 1점씩, 정확한 무적/부활, 누적 유지 |
| RULE-03 | 전원 0점, 경계 동점, 동점 없음, 동일 seed/input/version | 정확히 K, 동점 순열 재현, 점수 큰 사람 우선 |
| RULE-04 | 시작 후 설정 변경·seed/tie 공개 시도, 취소 | 거절, seed는 결과/취소 후만 공개, 무효 결과 명시 |
| PHY-01 | 정면/대각선 이동, 대시 연타, 30/60/144FPS | 동일 서버 속도/쿨다운/결과 |
| PHY-02 | 원 중심 동일, 50명 군집, 벽+외력, 대시 접촉 | 유한 좌표, 경계 이탈 없음, 밀림 상한 준수 |
| PHY-03 | 세 명이 한 슬롯을 벽 구석에 가둠; 자유 방향 이동 지속 | 24 tick 보호 발동, 15 tick phase, 환경 피해 유지, 교착 해소 가능한 방향으로 탈출 |
| PHY-04 | 모드별 100회 충돌 및 부활 겹침 | 충돌 피해 0, 대시 추가 임펄스 0, 부활 60 tick 비충돌 |
| DIS-01 | 5종 경고→활성→종료, 경계 케이스, 시각/판정 비교 | 경고 무피해, shape 일치, expiry 후 무효 |
| DIS-02 | 1000 시드 × 대표 N × D 및 난이도, 패턴 생성 | 상한/예고/경로 검사 적용, 실패시 fallback, 종료 넘어가는 재난 없음 |
| DIS-03 | 참가자 ID·순위·위치·조작 변경 | 동일 config/시드 동일 재난 패턴 |
| AI-01 | 비공개 재난만 변경, 동일 public observation/RNG | 행동 일치, 미래 정보 접근 없음 |
| AI-02 | all AI/혼합, 인계 중 대시, 사망 중 재접속 | 같은 물리/입력 검사, 전환 상태 보존/이중 입력 없음 |
| AI-03 | AI_SPEC의 슬롯 치환 및 사람 파일럿 및 시뮬레이션 | 편향 분석 보고, 잠정 기준/표본 근거, 미검증 시 출시 조건 명시 |
| UI-01 | 1366×768/1920×1080, 확대 100/150%, 한국어 20자 | 핵심 버튼/타이머/점수 가시성, 겹침/클리핑 없음 |
| UI-02 | 키보드, 입력 필드, blur, Space | 입력 상태 초기화, 기본 브라우저 스크롤 억제(게임 focus에서만) |
| UI-03 | 50명 집중, 색각/감소 모션, 기본 음소거 | 내 캐릭터 식별, 위험 구분, 사운드 없이 동일 정보 |
| UI-04 | 네트워크 끊김/만료/서버 정지/재접속 | 정확한 상태 및 안내, 결과 누락 없음 |
| UI-05 | 동점 K>1, 스킵 연출, 새 판 | 결과 동일, 이전 점수 리셋, 명단 유지 |
| STORE-01 | 저장 실패, 스키마 이전, 중복 결과, 프로그램 재실행 | 기존 데이터 보호, 복구/경고, 중복 없음 |
| DEP-01 | SDK 없는 깨끗한 PC, 네트워크 단절 상태에서 실행 | 정적 파일/폰트 로드, 외부 요청 0, 별도 설치 없이 동작 |
| DEP-02 | 포트 점유, 인증서 불가, 방화벽 차단, 중복 실행 | 원인 표시, 권한 우회 없음, 정상 종료 |

## 성능·부하(초기 목표, CPU/램/OS/브라우저 버전 함께 기록)
- Headless runner: 2,10,30,50 actors, 100경기 반복, 시드 재현. Warm-up 10판 제외. 전체 실행 시간, P50/P95/P99 server tick processing, missed ticks, allocation, peak memory, 누적 CPU.
- LoadRunner: 실제 WS 50 참가자 + 5 관전자, 30/45/60초 각 10판; 20Hz snapshot, input 최대 30Hz, 연결 교체 분당 10회, slow receiver 1명. 동일 PC 지표와 2대 이상 LAN(최대 인원은 synthetic+사람 구분) 지표 분리. RTT 0/30/80/150ms 및 1%/3% 손실 근사, WS stall 시험. 실제 회사 네트워크 지연은 별도 측정.
- 초기 게이트: 50명 정상 LAN 기준 tick processing P95≤10ms/P99≤25ms, snapshot 간격 P95≤100ms, RTT P95≤100ms(호스트 연결 상태 양호), 렌더 FPS median≥55 / 1% low≥30, 서버 프로세스 peak working set 목표≤350MB, GC stall/queue 급증 없음.
- 30분 반복(최소 30판) 메모리 추세 확인: warm-up 이후 idle working set 지속 증가≤50MB 목표, handles/sockets 증가 지속 없음. 총 snapshot 평균 크기와 송신 Mbps 측정; 50명에서 50Mbps 이하 초기 목표. 불필요 정적 자산/압축 과다 CPU 사용 금지.
- 결과 확정 서버 monotonic elapsed≤D, 정상 연결 UI 수신≤D+250ms 목표. 서버 내부 결과는 D-2초에 고정; 장애 네트워크에서 제때 표시 못할 수 있으며 재접속 복구. 정상 운영 중 결과 중복 0; OS sleep/심각 stall은 무효 처리.

## 명령 및 기록 템플릿
M1 이후 목표 명령: dotnet restore --locked-mode, dotnet build -c Release --no-restore, dotnet test -c Release --no-build. headless/load CLI는 구현 후 실제 옵션을 명시. 오프라인 복원은 DEPLOYMENT의 local source 경로 사용. 테스트 결과에 git sha, config hash, seed/runner 버전, OS 사양, 실행 명령, pass/fail/skip, 측정 결과와 사유 기록.
## 릴리스 게이트
M0 승인 네트워크/패키징, RULE/NET/PHY/DIS/AI 기능 자동 테스트 100% 통과, UI 및 DEP 실제 Windows 확인, 50명 부하 목표 검증, AI 공정성 표본/한계 명시, 비밀/실명 유출 검사, 오프라인 패키지 검증. 치명/높음 버그(결과 조작·중복·충돌 피해·회피 불능·데이터 손실) 0. 구체적인 회사 정책 승인 없이는 배포하지 않는다. 실제 Windows 사내 환경 시험 전에는 사내 정상 작동 보장하지 않는다.
