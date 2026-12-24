# 오프라인 빌드, 배포 및 운영

## 개발 목표와 배포 형태
Windows 11 23H2/24H2 x64, 자체 포함형 DisasterCoffee.exe. 참가 PC는 승인된 Edge/Chrome 브라우저만 필요. 별도 서버 설치/관리자 권한 요구하지 않는 것을 목표로 하며 Windows 방화벽 및 보안 제품 정책은 회사 승인 필요.
.NET 10 LTS 후보는 M0에서 SDK 및 WPF/Kestrel 조합을 검증하고 global.json, packages.lock.json, source 라이선스 명세를 고정. 실제 빌드 시 호환성·정책이 다른 경우 승인 후 변경. 런타임에서 NuGet/npm/인터넷 접속 금지. HTML/JS/CSS/이미지/폰트는 파일로 번들 및 자체 포함; CDN 금지.

## M0 빠른 진단
기존 8080 투표 프로그램 사용 경험을 참고해 포트/HTTP 검사를 간단히 진행. 별도 NetworkCheck PoC에서 승인된 NIC 선택, 다른 PC 1대에서 /health 및 WS echo 60초, RTT, 브라우저 표시, HTTPS 인증서 가능 여부, self-contained 실행/저장 경로를 시험.
공개 가능한 결과 코드는 회사 정책에 따라 확정한다: P(포트), H(HTTP/HTTPS), W(WS), T(TLS), F(로컬 쓰기), X(EXE) 각 A=성공, B=실패, C=정책상 불가, D=미검사. 실제 IP, 회사 명, 로그 원본은 반출하지 않는다. 실패 시 허용된 조치 후 재검사; WS 차단은 승인된 HTTPS/WSS 또는 별도 승인 polling 설계, 저장 불가 시 메모리 모드, 실행 차단은 승인된 배포 방식 요청. 임의 우회 금지.

## 빌드 절차 예시(프로젝트 생성 이후)
연결 가능한 개발 PC에서 고정 SDK 설치, restore/build/test 및 필요한 runtime pack/패키지를 승인된 오프라인 NuGet feed로 보관. 라이선스 검토, 해시 확인. 폐쇄망에서 빌드 자체까지 필요한 경우 승인된 경로의 nuget.config는 clear + local source만. 런타임 실행만 한다면 최종 검증 ZIP/EXE만 반입.
```powershell
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet test -c Release --no-build
dotnet publish src/DisasterCoffee.Host/DisasterCoffee.Host.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishTrimmed=false -o artifacts/win-x64
```
위 명령은 아직 실행하지 않았다. publish 시 runtime-specific restore 소스 검증 필요; 오프라인에서는 승인된 local nuget.config와 runtime-specific restore 후 --no-restore publish. WPF/ASP.NET trim 비활성, 정적 자산은 embedded resource 또는 동일 publish ZIP에 포함. single-file은 native 라이브러리 self-extraction이 발생할 수 있으므로 정책 확인. 단일 EXE 불가/임시 추출 차단 시 self-contained folder publish ZIP을 공식 대안으로 한다. 무조건 한 파일만 반입 가능하다는 보장은 없다.
패키지: DisasterCoffee-win-x64-vX.Y.Z.zip, SHA256 체크섬, README/실행 및 운영 안내, 라이선스. 서명 요구 시 승인된 인증서/절차 사용. 공개 repo에 인증서/비밀키/실사용 데이터 금지. 릴리스 PR/태그 후 CI는 Windows runner, 테스트/패키징 포함; 사내 실행 환경 테스트는 별도.

## 실행 및 운영
1. 승인된 폴더에서 실행, 방장 로컬 설정 파일 경로 확인.
2. 승인된 LAN NIC 선택→8080 시작. 다른 PC가 접속 가능한 실제 주소를 복사. 기본은 루프백 또는 명시 선택된 NIC에만 bind, 자동 외부 노출/라우터 포트포워딩 금지.
3. HTTPS는 회사 발급/신뢰된 인증서 및 IP SAN 또는 사내 DNS 이름 사용. 주소 예: https://192.168.0.10:8080 (예시 주소, 해당 IP 인증서 필요). 참가 PC에서 HTTPS 인증서 검증 통과 후 WSS.
4. 인증서가 없고 정책이 HTTP 허용하면 http://192.168.0.10:8080 + ws. 브라우저 인증서 경고 무시/검증 해제 금지. HTTP는 평문이므로 참여 코드도 노출 가능, 민감 자료/사번/비밀번호 금지, 승인 LAN에서만 제한 운영. 참가자별 일회성 코드 전달, 방장 관리자 화면은 로컬 WPF로만.
5. 명단 입력 및 개별 claim code 전달→참가자 ready→AI 포함 확인→게임 시작→결과. 방장 PC 절전/재시작은 경기 무효 요인이므로 점심시간 운영 중 정상 상태 유지.
6. 종료 시 서버 정지, 모든 socket 해제, 로컬 저장 확인. 참가자 브라우저에 종료 표시. 기록 보관 기간 기본 30일(잠정), 로컬 삭제/무저장 옵션 제공.

## 오류 대응
- 8080 사용 중: 점유 앱 확인 안내, 승인 받은 대체 포트 선택(방화벽 자동 수정 금지).
- 다른 PC 접속 불가: 올바른 NIC/주소, 승인 네트워크/방화벽 정책 확인. 보안 프로그램 비활성화 금지.
- HTTP OK/WS 실패: 프록시/보안 정책 담당에 확인, 허용된 대체 설계 없으면 진행 중단.
- HTTPS 실패: 인증서 만료/SAN/신뢰 확인, 임의 self-signed 배포/검증 우회 금지.
- 파일 저장 실패: 원본 보존, 메모리 모드/권한 승인 안내.
- 50명에서 성능 기준 실패: 프로파일링, snapshot 크기/전송 개선 후 재검증, 실제 지원 인원을 공개하고 제한. 자동으로 목표를 낮추지 않는다.
