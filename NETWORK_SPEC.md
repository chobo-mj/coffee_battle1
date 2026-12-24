# 네트워크 및 세션 명세 v1

## 접속
Kestrel 기본 8080, 승인된 로컬 NIC의 IPv4에 bind. 방장 화면에 실제 주소 표시; 로컬 화면/제어는 WPF. 다른 PC는 Edge/Chrome으로 접속. HTTPS/WSS는 승인된 IP SAN 또는 사내 DNS 이름을 포함한 신뢰 인증서 사용. HTTP/WS는 사내 정책 허용 시에만 사용하며 네트워크 도청/변조 방지는 불가. 상세 배포 조건은 DEPLOYMENT 참조. 인터넷 접속 또는 CDN 없음. HTTP 및 WS 같은 origin.
- GET / : 로비/게임 페이지, /assets/* 정적 파일, GET /health : 일반 상태와 protocolVersion만 공개(인명/설정/주소 제외).
- POST /api/join : 초대 코드 및 슬롯별 일회성 claim 코드 (JSON). 서버가 슬롯을 연결하고 세션+resume token 발급. 이름 선택만으로 타인 캐릭터 제어 불가.
- GET /ws : WS upgrade; Origin과 Host allowlist 검증. 첫 메시지 hello에 session token (URL query 금지), 5초 내 실패 시 close. 인증 전 상태 미공개.
- 네트워크 참가자에게 방장 API 없음. 관전자도 승인된 관전 코드 필요, 최대 5명. 신규 roster 추가는 대기실에서만.

## 메시지 표
JSON UTF-8, envelope {v:1,type,roundId,seq,payload}, client seq는 connectionGeneration별 증가. server snapshot seq는 roundId별 증가. ID는 문자열, tick은 정수, 좌표는 논리 월드 단위 숫자. 불필요 null 생략.
| 방향/type | payload 예시 필드 | 처리 원칙 |
|---|---|---|
| C→S hello | token, protocolVersion | 인증/버전 확인, generation 생성 |
| C→S ready | ready | Lobby에서 자기 슬롯만 |
| C→S input | moveX,moveY(-1..1),dashPressed:boolean | Playing, 최신 seq만, normalized vector; dash edge 중복 무시 |
| C→S controlMode | mode human/auto | 본인만, AI_SPEC 인계 상태 적용 |
| C→S ping | clientNonce | pong으로 RTT 추정 |
| S→C welcome | participantId, generation, currentRoundId, permissions | 접속 성공 후 fullSync |
| S→C lobby | slots[id,name,status,ready],config | Lobby에서 변경 시 |
| S→C roundStart | lockedConfig,commit,worldSize,serverStartTick,deadline | roster 고정 시 1회 |
| S→C snapshot | serverTick, remainingMs, actors[], hazards[], ackInputSeq | 최신 상태 20Hz; actors에 id,x,y,vx,vy,hp,damage,control,respawnTicks,shieldTicks,phaseTicks |
| S→C fullSync | phase, config, latestSnapshot, commit, result(optional) | 신규 연결/재연결 시 전체 |
| S→C roundResult | resultId, scores, penaltyIds, tie, seed, configHash, status | 정확히 한 결과, 중복 수신 멱등 |
| S→C error/pong | code, message 또는 clientNonce | 안전한 메시지, 토큰/스택 미표시 |

재난 snapshot에는 이미 공개된 예고 위치/geometry, start/end tick, 현재 방향만 포함. 미래 재난 목록, AI 내부 RNG, 시드 미포함. 대기실 join 실패는 INVALID_CODE / SLOT_TAKEN / ROOM_LOCKED / PROTOCOL_MISMATCH. 중도 신규 접속은 기존 슬롯 resume 또는 새 관전자만. protocolVersion 불일치 시 명확히 재접속 안내.
서버에서 mode/actor ownership는 세션으로 결정하며 payload에 있는 actorId, position, score, hit 요청은 허용하지 않는다.

## 연결·인계
입력 전송 30Hz 이하(상태 변화 즉시, 동일 입력 heartbeat 10Hz 이상). 입력 유효기간 300ms: 마지막 유효 입력이 오래되면 중립, dash clear. WS 종료 감지 즉시 또는 마지막 heartbeat 1초 경과 시 AI 자동 인계. Browser blur/visibilitychange/pagehide에서는 중립 입력+가능하면 auto 요청. 단순 키 입력이 없는 중립 heartbeat가 유지되면 5초 후 AI 자동 시작(설정·규칙 공개), direct 복구는 본인 explicit 버튼/유효 이동 입력으로 다음 tick부터. 세션별 하나의 입력 주체; 늦은 generation 패킷 폐기. AI에서 사람으로 전환 시 hp/position/score/cooldown 유지, 키 입력 중립으로 초기화.
Resume token은 128비트 이상 CSPRNG, 운영 중 세션당 유효 토큰 하나, 성공 후 교체(회전의 응답 분실은 host가 재발급 가능). 재접속 backoff 0.25/0.5/1/2초(+jitter), 만료/재발급 필요 시 안내. 저장은 sessionStorage 또는 메모리, URL/localStorage 장기 저장 금지. Host는 경기 후에만 재발급/추방 가능; 경기 중 연결 차단 필요 시 무효 처리.

## 송신·검증·실패
- 서버 30Hz, snapshot 20Hz, client requestAnimationFrame 60FPS 목표. 100ms 보간 버퍼, 최신 tick 차로 타이머, 입력 직후 로컬 방향 애니메이션; M2는 판정 예측 없이 보간(나중에 reconciliation 선택). 250ms 이상 스냅샷 없음이면 연결 지연 표시, 보외 최대 100ms.
- 한 연결당 input 최대 45/s, 일반 메시지 10/s, 개인 code 실패 5회/분 제한 + 전역 제한. 클라이언트 WS 메시지 최대 4KiB, snapshot 최대 64KiB, 유한 값/문자열 길이/JSON depth 제한. 잘못된 메시지는 폐기/반복 시 close. 입력 큐는 슬롯별 마지막 axis와 중복 제거 dash edge 1개.
- snapshot 송신 큐 1(최신값 덮어쓰기), 제어/결과 큐 최대 16; 느린 소비자는 2초 초과 시 연결 취소, AI. 결과는 fullSync로 복구. 오래된 seq/roundId/generation 거부.
- 50명 + 관전자 5명 목표, 인증 전 연결 수 10 및 전체 연결 제한. 브라우저 WS가 회사 보안에 막히면 정책 담당과 협의; 임의 터널링/방화벽 우회 금지. 필요시 승인된 HTTP polling fallback 별도 설계(이 PR은 미구현).
- 이름 1~20 표시 문자, trim/NFC, 제어문자 제외; textContent 사용. CSP self-only, no external assets, frame-ancestors none, no eval. 시크릿 로그 금지. HTTP는 민감 정보 미수집, 전송 암호화 없음 명시.
