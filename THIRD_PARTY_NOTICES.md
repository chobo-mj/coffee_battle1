# 사용한 외부 자산과 라이선스

| 항목 | 용도 | 라이선스 |
|---|---|---|
| .NET 10 / ASP.NET Core | 실행 환경(EXE에 포함) | MIT |
| Jua 글꼴 (우아한형제들, `@fontsource/jua` 5.3.1) | 화면 글꼴 | SIL OFL 1.1, 전문: `src/DisasterCoffee.Server/wwwroot/assets/jua-LICENSE.txt` |
| 게임 이미지 전체 | 캐릭터·장식·재난·탈것·아이템·배경·프로그램 아이콘 | 이 프로젝트를 위해 FLUX.2 [klein] 4B(Apache 2.0) 모델로 생성. 기존 캐릭터나 상표를 쓰지 않음 |
| 감상·재경기 음악과 효과음 | gallery, plead, sparkle, kneel | 이 프로젝트용으로 OpenAI Sound에서 생성한 연주곡 2곡과 효과음 2개. 음량·시작과 끝을 다듬어 OGG Vorbis로 인코딩 |
| 배경음 4곡 | 대기실·경기·마지막 10초·경마 | 이 프로젝트를 위해 ACE-Step 1.5 XL turbo(MIT) 모델로 생성 |
| 효과음 | 타격·재난·경마·결과 | CC0 1.0 녹음(Kenney, OpenGameArt, Freesound 등. npm `game-sound-effects` 0.2.5에 모인 것)을 `tools/sound/build.py`로 겹쳐 만듦 |

테스트에만 쓰는 패키지: xunit(Apache 2.0), Microsoft.NET.Test.Sdk(MIT). 배포물에는 들어가지 않는다.
