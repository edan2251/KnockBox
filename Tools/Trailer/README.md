# KnockBox 트레일러 촬영

〈Cliffside Feint〉 확정본은 `Builds/Trailers/CliffsideFeint/`에 보관한다. 같은 트레일러를 다른 언어로 찍을 때는 그 폴더의 `KnockBox_Cliffside_Feint_Production.zip`을 풀고 동봉한 `재촬영_안내.md`를 따른다. 패키지에 확정 당시 플레이어, 19테이크의 입력과 카메라, 편집 프로젝트가 함께 있다. 아래 일반 촬영 예시는 새 장면을 찍을 때 쓴다.

확정본의 언어별 출력 도구는 `localize_trailer.py`다. `TrailerLanguage.cs`는 촬영 플레이어에서 언어와 표시 이름을 고정하며, 기본 출력은 출시 빌드의 실제 문구를 따른다. `TrailerText.json`에는 모놀리스 세 개의 설명·효과 줄 번역 초안이 있다. 팀에서 승인한 문구로 찍을 때만 이 파일이나 수정한 사본을 `--text`로 지정한다.

일반 촬영은 게임 프로젝트 루트에서 Windows Mono 빌드 하나를 지정한다. 준비 도구는 별도 플레이어를 만들고 촬영 전용 어셈블리를 그 사본의 Unity 시작 목록에 등록한다.

## 촬영

스토어용 메뉴 촬영에는 `--tour --store-tour --capture-name wombat --hud --stride 2`를 쓴다. 메인 메뉴와 게임 시작 화면에 머문 뒤 지정한 경기장에서 연습하고 대결에 들어간다. `store.csv`의 `captureSeed`는 촬영 설정이고 `practiceSeed`는 게임이 연습에 들어갈 때 실제로 생성한 시드다. `--fixed-view X Y SIZE`는 긴 투척의 출발점과 충돌 위치를 한 화면에 담을 때 쓴다. 타격 흔들림은 게임 카메라를 따른다. [스토어 미디어 촬영 규격](../../docs/team/store_page/CODEX_STORE_MEDIA_PROMPT.md)

Python 3, 해당 버전의 Unity 설치 폴더와 Windows Mono 빌드가 필요하다. 첫 명령은 설치된 Unity C# 컴파일러를 사용한다.

```powershell
python Tools/Trailer/shoot.py prepare --source Builds/Release/KnockBox_0.3.0_Windows
python Tools/Trailer/shoot.py take --out LocalOnly/TrailerPilot/my-well --map Match_01_Well --seed 987 --frames 900 --p1 practice --p2 rush --lens 3.75
```

각 입력원은 실제 경기의 `MatchRunner.Player1Input`과 `Player2Input`으로 들어간다. `practice`, `easy`, `hard`는 연습 봇, `rush`는 기존 `BrawlBot`이다. 경기 맵은 Main의 `PrepareMatchArenas`가 준비한다. 시드, 맵, 시작 카드 및 선택적 시작 좌표는 첫 틱 전에만 설정한다.

- `--cards1 1005 1006 --cards2 1003`은 P1에게 싹쓸이 잡기와 유성화, P2에게 파편 채굴을 지급한다. 게임의 기존 보유 한도 검사를 통과해야 한다.
- `--spawn X1 Y1 X2 Y2`는 두 선수의 시작 중심점이다. 해당 맵에서 겹침이 없는 지점을 선택한다. 생략하면 맵 스폰을 사용한다.
- `--lens 3.65`는 두 선수가 가까울 때의 직교 카메라 반높이다. 멀어지면 구도가 넓어진다. `--lens 0`은 기본 경기장 구도, `--hud`는 월드 HUD를 쓴다.
- `--stride 4`는 네 틱당 한 장을 저장하는 구도 조사용이다. 편집 원본에는 기본값 1을 사용한다.
- 재촬영할 때는 원래의 `shot.json`과 같은 맵·시드·카드·시작 좌표를 지정하고 `--replay <원본 폴더>/inputs.csv`를 추가한다. 새 출력 폴더를 사용한다.
- `--tour --frames 2750 --stride 30 --width 960 --height 540`은 Main의 스플래시, 메뉴, 연습 개시, 모놀리스와 시상식 검수 화면을 남긴다. 시상식 확인에는 게임의 항복 입력을 사용한다. 이 모드의 스틸은 플레이어 창 해상도를 따른다.
- `--tour --preferred-card 1009`는 보유·부여 치트 없이 실제 선택 화면에서 투척 점멸이 들어 있는 선택지를 고른다. 선택지가 다른 경우 해당 경기에서 제시된 카드를 고른다.
- `--match-point`는 경기 시작 시 양쪽을 세트 4대4, 라운드 1대1로 맞춘다. `--ceremony`를 더하면 실제 Main 시상식 캔버스와 카메라로 캐릭터·점수 낙하를 기록한다.
- `--capture-from 779`는 해당 프레임부터 이미지를 저장한다. 앞선 입력과 시뮬레이션은 그대로 실행된다. `master_takes.py`는 첫 이미지에 맞춰 효과음을 자르고, 원래의 프레임 번호를 `shot.json`의 `first_media_frame`에 남긴다.
- `--hold-after-land 43`은 두 선수의 실제 착지를 기다리고, 서로를 조준한 채 43틱을 보낸 뒤 두 봇에 입력을 넘긴다. 공중 스폰은 `--spawn`으로 정한다.
- `--story-point --ceremony --preferred-card 1009`는 세트 4대3, 해당 세트의 라운드 1대1에서 시작한다. 승패는 경기에서 결정된다. 선호 카드는 실제 선택지에 있을 때 해당 모놀리스를 고른다. `phases.csv`에 점수, 선택권과 선택지가 기록된다.
- `--scout-seeds 36`은 연속 시드를 같은 조건으로 진행해 경기 이벤트를 비교한다. `--story-point --rehearse-podium --replay <경기>/inputs.csv`는 시상식 조작이 풀린 뒤의 점프와 몸통박치기 입력을 시험해 재촬영에 쓸 `directed.csv`를 만든다. 해당 입력은 `TrailerDirection.cs`에서 실제 플레이어 입력 경로로 보낸다.

0부터 시작하는 촬영 프레임 번호를 기준으로 이미지와 `events.csv`, `sounds.csv`, `inputs.csv`를 대조한다. 시뮬레이션의 이벤트 틱도 별도 열에 있다. `complete.txt`는 지정한 프레임 수가 끝났을 때 생성된다.

## 원본과 편집

원본 MP4 변환에는 NumPy와 H.264 인코더가 포함된 FFmpeg가 필요하다. 원본에는 게임이 실제로 선택한 효과음을 프레임·볼륨·피치에 맞춰 섞는다. BGM은 편집 프로젝트의 독립 트랙이다.

```powershell
python Tools/Trailer/master_takes.py --out LocalOnly/TrailerPilot/rushes LocalOnly/TrailerPilot/my-well
```

편집의 기준은 HyperFrames의 `index.html`이다. 테스트 편집 ZIP에는 채택한 원본 영상 세 개, BGM, 편집 도구와 사용한 HyperFrames 소스가 들어 있다. Node 24 이상과 FFmpeg가 있으면 폴더에서 다음 명령으로 같은 컷을 출력할 수 있다.

```powershell
python tools/render.py . KnockBox_Pilot.mp4
```

FFmpeg가 PATH에 없는 PC에서는 `--ffmpeg "C:\도구\ffmpeg.exe"`를 추가한다. 오프라인 출력기는 연속된 원속도 컷, 영상별 게임음, 한 음악 트랙과 가장자리 오디오 페이드를 지원한다. 표준 HyperFrames CLI 환경에서는 `npm install`, `npm run preview`, `npm run render`를 사용한다. 편집 폴더는 HyperFrames 0.10.27을 지정한다.

`TrailerTake.cs`는 실시간 경기와 카메라·음향 기록을 연결한다. `shoot.py`는 촬영 사본과 각 실행의 설정을 준비한다. `master_takes.py`는 틱별 촬영물을 원본 MP4로 묶는다. `compile_timeline.mjs`와 `render.py`는 HyperFrames의 공식 타이밍 해석 결과를 FFmpeg 컷과 오디오 믹스로 옮긴다.

본편 편집 ZIP은 장면별 프레임을 `picture-edit.json`, 음악 4곡의 원본 구간을 `music-edit.json`에 둔다. 영상 볼륨이 0인 구성에서는 출력기가 컷을 순서대로 인코딩하고, 전체 길이의 음악·효과음 트랙을 독립적으로 믹스한다. ZIP의 `README.md`에 엔드카드 교체, 음악 편집, 효과음 이벤트 조정과 재출력 명령이 있다.

확정 편집 패키지에서 `picture/picture.json`은 컷·마커·음향 배치를 담고, `rushes`는 촬영 원본과 게임 입력을 담는다. 한국어본 전체를 다시 출력할 때는 패키지의 `README.md`를 따른다.
