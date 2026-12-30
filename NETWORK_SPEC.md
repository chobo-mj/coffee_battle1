# 네트워크 및 세션 명세 v1

## 접속
Kestrel 기본 8080, 승인된 로컬 NIC의 IPv4에 bind. 방장 화면에 실제 주소 표시; 방장 화면은 127.0.0.1 전용. 다른 PC는 Edge/Chrome으로 접속. HTTPS/WSS는 승인된 IP SAN 또는 사내 DNS 이름을 포함한 신뢰 인증서 사용(TLS 1.2 이상만). HTTP/WS는 사내 정책 허용 시에만 사용하며 네트워크 도청/변조 방지는 불가. 상세 배포 조건은 DEPLOYMENT 참조. 인터넷 접속 또는 CDN 없음. HTTP 및 WS 같은 origin.
- GET / : 로비/게임 페이지, /assets/* 정적 파일, GET /health : 일반 상태와 protocolVersion만 공개(인명/설정/주소 제외).
- GET /ws : WS upgrade; Origin과 Host 검증. 첫 메시지 hello에 이름(+직접/자동), 개인 코드, 재접속 토큰 또는 방장 키를 담는다(URL query 금지), 5초 내 실패 시 close. 인증 전 상태 미공개. 이름 선택만으로 타인 캐릭터 제어 불가.
- 기본 접속은 공용 주소에서 이름을 넣는 방식이다. 명단에 있는 이름이면 그 자리로, 없으면 새 자리로 들어간다. 접속 중인 이름은 NAME_TAKEN, 경기 중에는 ROOM_LOCKED(이름만으로 남의 캐릭터를 가져갈 수 없다), 50명이 차면 ROOM_FULL. 이름은 본인 확인 수단이 아니므로 사칭은 방장이 내보내기로 처리한다.
- 방장 연결은 play 명령으로 빈 자리 하나를 맡아 직접 뛸 수 있다. 규칙과 판정은 다른 참가자와 같다. 경기 중에 다시 맡으면(새로고침) host와 전체 상태를 다시 보내 뛰는 사람 화면으로 바꾼다.
- 재접속 링크(경기 중 복귀용)와 관전 링크는 `주소/#코드`. # 뒤는 서버로 전송되지 않아 로그에 남지 않는다. 관전자는 토큰이 없으므로 주소에 코드를 남겨 새로고침해도 돌아온다. 이미 열린 탭에 링크를 붙여 넣으면 화면이 스스로 다시 읽는다.
- 참가 코드는 그 자리가 비어 있을 때만 다시 쓸 수 있다(탭을 닫아도 본인이 복귀 가능). 접속 중이면 SLOT_TAKEN.
- 같은 토큰으로 다시 들어오면(탭 복제, 끊긴 줄 모르는 재접속) 새 연결만 살린다. 이전 연결에는 REPLACED를 보내고 0.1초 뒤 닫는다. 이 안내를 받은 화면은 다시 접속하지 않는다.
- 방장 화면(/host)은 127.0.0.1 전용 서버에만 있고, 실행할 때마다 바뀌는 128비트 키가 필요하다. 참가자용 서버는 방장이 고른 NIC에 따로 열린다.
- 네트워크 참가자에게 방장 API 없음. 관전자도 승인된 관전 코드 필요, 최대 5명. 이름으로 신규 참가는 승부가 시작되기 전과 최종 결과에서 방장이 대기실로 복귀한 뒤에만 가능하다. 세 판 사이에도 본인 토큰이나 재접속 링크는 유효하다.

## 메시지 표
제어 메시지는 JSON UTF-8 `{type, ...}`, 위치 스냅샷은 이진. WS가 순서를 보장하므로 seq는 두지 않는다. 불필요 null 생략.
| 방향/type | 필드 | 처리 원칙 |
|---|---|---|
| C→S hello | v, code / token / hostKey | 인증·버전 확인 |
| C→S ready | ready | 경기 중이 아닐 때 자기 자리만 |
| C→S look | skin(0..14), color(0..4) | 경기 중이 아닐 때 자기 자리만. 범위 밖은 무시. 장식(prop)은 서버가 정해 lobby/host/start/result의 look에 담는다 |
| C→S input | x, y(-1..1), dash | 경기 중 자기 캐릭터만, 벡터 정규화. 길이 0.001 미만은 멈춤 |
| C→S auto | on | 본인 자동/직접 전환 |
| C→S stop | ms | 7초 맞추기에서 자기 타이머 정지. 서버 시계 기준 [-300ms, 0]으로 자르고 첫 번째만 인정. 서버가 멈췄다 깨어난 직후에는 멈춘 시간만큼 더 이른 값도 받는다 |
| C→S config (VSEM) | game=Shape, shape=Vsem, hideTicks | 기본 false. 서버는 moveCanvas를 false로 고정 |
| C→S draw | points(x, y 번갈아, 0~1000 정수) | 도형 그리기에서 자기 그림, 시작 뒤 첫 유효 제출만 인정. Vsem은 금지 영역 위의 두 끝점만 허용. 점수는 서버가 계산 |
| C→S pick / steer / boost / use / cheer | value(탈것 번호, 방향 ±1, 출발 신호와의 차이 ms) | 경마 조작. pick은 고르는 동안, 나머지는 달리는 동안만. boost는 stop과 같은 범위로 자르고 첫 번째만 인정 |
| C→S ping | t, rtt | pong으로 RTT 추정 |
| S→C welcome | role, id, name, token | 접속 성공 후 전체 상태(lobby, start, hazards 또는 result) 전송. 방장에게는 그보다 host를 먼저 |
| S→C lobby | phase, slots, config, series | 변경 시. 끊긴 사이에 무효가 된 판은 result가 오지 않으므로, phase가 Lobby면 화면이 경기를 정리한다 |
| S→C start | roundId, commit, config, w, h, startTick, endTick, actors | 경기 시작 또는 재접속 |
| S→C hazards | list | 예고가 시작된 재난의 전체 도형. 이후 움직임은 양쪽이 같은 식으로 계산 |
| S→C 이진 스냅샷 | [1][tick u16][n u8] + 참가자당 9바이트(x, y, 상태 비트, hp, 피격 횟수, 대시, 부활) | 30Hz, 최신 것만 유지. 50명 454바이트 |
| S→C start(도형) | config, startIn, drawMs, minLength, target(각도기), vsem(divisor, scaleNm, targetNm, drawHeight, tiltDegrees, zeroErrorNm), phase, actors(drawn) | 도형 그리기 시작 또는 재접속 |
| S→C drawn | id, score/angle 및 Vsem의 stroke/lengthNm(본인에게만) | 누군가 그림을 냈을 때. 남의 점수는 결과의 score, stroke, ideal, angle(각도기), lengthNm(Vsem)로만 공개. result에 vsem도 포함 |
| S→C start(경마) | pickIn, startIn(고르기가 끝났으면), vehicles, lanes, finish, boxes, cones, ices, actors(ride) | 경마 시작 또는 재접속. 돌발 사건 일정은 보내지 않는다 |
| S→C picked / rides | id, ride / rides, startIn | 누가 무엇을 골랐는지, 마감과 출발까지 남은 시간 |
| S→C race | list(kind, who, target, text, id, x, lane) | 아이템·응원·돌발 사건처럼 화면에 보여줄 일 |
| S→C 이진 스냅샷(경마) | [2][tick i16][n u8][느린 화면/확정 비트][결승선 u16] + 참가자당 8바이트(x u16, 길, 겪는 일, 돌발 행동, 상태 비트, 아이템, 등수) | 30Hz(느린 화면에서는 약 10Hz). 50명 407바이트 |
| S→C tiebreak | startIn, target, limit, ignore, penalty, players | 담당 경계 동점일 때, 재접속 시 재전송 |
| S→C stopped | id, ms(본인에게만) | 누군가 멈췄을 때 |
| S→C result | roundId, round, rounds, rematch, games, ranking, seed, commit, configHash, voidReason | 누적 하위부터 전송. score, scores, total은 0.01점 단위. 마지막 판만 penalty 확정 |
| C→S review | roundId, action | skip, extend, plead, soloPlead, yes, no 중 하나. soloPlead는 다른 참가자가 없는 방장이 꼴찌이거나 전원 미접속인 경우에만 허용. 현재 자리·라운드·단계·시간 검증. 요청자와 관전자는 투표 불가 |
| S→C review | roundId, remaining, summary, skips, extended, participants, canPlead, voting, voters, voted, yes, needed, rejected | 남은 ms와 감상·발표·투표 상태. 재접속 시 result와 함께 복구. 개인별 찬반은 보내지 않는다 |
| 방장 config | rounds | 1 또는 3. 세 판 사이에는 rounds, penaltyCount, 명단을 바꿀 수 없다. lobby와 host의 series는 다음 라운드와 누적 점수를 담는다 |
| S→C error/pong/closed | code 또는 t | 토큰/스택 미표시. closed는 서버 종료 안내이며 0.1초 뒤 연결을 닫는다 |

재난 snapshot에는 이미 공개된 예고 위치/geometry, start/end tick, 현재 방향만 포함. 미래 재난 목록, AI 내부 RNG, 시드 미포함. 대기실 join 실패는 INVALID_CODE / SLOT_TAKEN / ROOM_LOCKED / PROTOCOL_MISMATCH, 들어온 뒤에 끊는 이유는 REMOVED(내보냄) / REPLACED(다른 창). 중도 신규 접속은 기존 슬롯 resume 또는 새 관전자만. protocolVersion 불일치 시 명확히 재접속 안내.
서버에서 mode/actor ownership는 세션으로 결정하며 payload에 있는 actorId, position, score, hit 요청은 허용하지 않는다.

## 연결·인계
입력 전송 30Hz 이하(상태 변화 즉시, 동일 입력 heartbeat 10Hz 이상). 입력 유효기간 300ms: 마지막 유효 입력이 오래되면 중립, dash clear. WS 종료 감지 즉시 또는 마지막 heartbeat 1초 경과 시 AI 자동 인계(서버가 멈췄던 시간은 세지 않는다). Browser blur/visibilitychange/pagehide에서는 중립 입력+가능하면 auto 요청. 단순 키 입력이 없는 중립 heartbeat가 유지되면 5초 후 AI 자동 시작(설정·규칙 공개), direct 복구는 본인 explicit 버튼/유효 이동 입력으로 다음 tick부터. 세션별 하나의 입력 주체; 늦은 generation 패킷 폐기. AI에서 사람으로 전환 시 hp/position/score/cooldown 유지, 키 입력 중립으로 초기화.
Resume token은 128비트 CSPRNG, 자리당 유효 토큰 하나, 코드로 새로 들어올 때 교체. 재접속 backoff 0.25/0.5/1/2초(+jitter), 만료/재발급 필요 시 안내. 저장은 sessionStorage 또는 메모리, URL/localStorage 장기 저장 금지. Host는 경기 후에만 재발급/추방 가능; 경기 중 연결 차단 필요 시 무효 처리.

## 송신·검증·실패
- 서버 30Hz, snapshot 30Hz, client requestAnimationFrame 60FPS 목표. 약 53ms 보간 버퍼, 최신 tick 차로 타이머, 입력 직후 로컬 방향 애니메이션; M2는 판정 예측 없이 보간(나중에 reconciliation 선택). 250ms 이상 스냅샷 없음이면 연결 지연 표시(재난 커피와 경마, 다시 오고 0.7초 뒤 지운다), 보외 최대 100ms.
- 한 연결당 메시지 평균 60/s. 틀린 개인·관전 코드는 PC(IP)마다 1분에 5번까지이고 넘으면 맞는 코드도 TOO_MANY_TRIES로 거절한다. 128비트인 방장 키와 토큰, 그리고 이름은 세지 않고 막지도 않는다(전에 열어 둔 방장 창들이 새 방장 창을 막으면 안 된다). hello에 여럿을 담으면 방장 키, 코드, 토큰, 이름 순서로 하나만 본다. 클라이언트 WS 메시지 최대 4KiB(넘으면 연결을 끊으므로 명단 붙여넣기는 화면이 먼저 크기를 잰다), snapshot 최대 64KiB, 유한 값/문자열 길이/JSON depth 제한. 잘못된 메시지는 폐기/반복 시 close. 입력 큐는 슬롯별 마지막 axis와 중복 제거 dash edge 1개.
- snapshot 송신 큐 1(최신값 덮어쓰기), 제어/결과 큐 최대 256; 느린 소비자는 2초 초과 시 연결 취소, AI. 결과는 fullSync로 복구. 오래된 seq/roundId/generation 거부.
- 50명 + 관전자 5명 목표, 전체 연결 80개 제한. 브라우저 WS가 회사 보안에 막히면 정책 담당과 협의; 임의 터널링/방화벽 우회 금지. 필요시 승인된 HTTP polling fallback 별도 설계(이 PR은 미구현).
- 이름 1~20 표시 문자, trim, 제어문자 제외. NFC는 화면이 보내기 전에 맞춘다(서버는 InvariantGlobalization이라 Normalize가 동작하지 않는다). textContent 사용. CSP self-only, no external assets, frame-ancestors none, no eval. 시크릿 로그 금지. HTTP는 민감 정보 미수집, 전송 암호화 없음 명시.
