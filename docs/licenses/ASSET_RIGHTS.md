# 리소스 공유 전 확인할 권리

**현재 UI 폰트 3개는 재배포 허용 근거를 확인했습니다.** 폰트와 고지는 함께 보관합니다. LocalOnly 모델과 외부 게임 참고자료는 공개 저장소에 넣지 않습니다.

2026-11-06 확인한 내용입니다. 작업 원칙은 [WORKING_RULES](../ai_docs/WORKING_RULES.md), 리소스 연결 방법은 [아트 안내](../team/ART_WORKFLOW.md)를 봅니다. 아래에서 공식 원문 확인, 로컬 코드 확인, 미확인을 구분합니다.

<a id="1-폰트-파일과-고지를-함께-선택하기"></a>

## 1. 폰트와 고지

다음 파일과 각 `.meta`는 현재 UI에 필요합니다. 이번 이관에서 폰트 내용이나 버전을 바꾸지 않았습니다.


`Assets/_Project/Resources/UI/Paperlogy_4Regular.ttf`

현재 버전: 1.001

함께 둘 고지: [Paperlogy_OFL.txt](Paperlogy_OFL.txt)


`Assets/_Project/Resources/UI/Paperlogy_7Bold.ttf`

현재 버전: 1.001

함께 둘 고지: [Paperlogy_OFL.txt](Paperlogy_OFL.txt)


`Assets/_Project/Resources/UI/HSJiptokki_Black_.ttf`

현재 버전: 1.000

함께 둘 고지: 아래 제작자 조건과 출처를 담은 이 문서


폰트만 빼면 UI 참조가 깨집니다. 반대로 고지를 뒤 커밋으로 미루지도 않습니다. **빌드에는 docs가 자동 포함되지 않으므로**, 게임을 배포할 때는 배포 담당자가 필요한 고지를 함께 제공합니다.

### Paperlogy: SIL OFL 1.1 확인

제작자 페이지와 실제 TTF의 라이선스 메타데이터를 확인했습니다. 수정·임베딩·재배포가 허용됩니다. 글꼴 자체의 단독 판매는 금지되며, 재배포할 때 저작권과 OFL 고지를 보존해야 합니다. 폰트를 수정할 때는 이름 관련 조건도 확인합니다. 이 조건이 게임 전체의 라이선스를 OFL로 바꾼다는 뜻은 아닙니다.

- 저작권: `Copyright © 2024 PT&` / 피티앤.
- 제작 정보: 리디자인 이주임, 기획 김도균. 로컬 메타데이터는 Gmarket Sans와 Montserrat 기반을 명시하고, 공식 페이지는 일본어 M PLUS 2 추가도 설명합니다.
- [제작자 배포 페이지](https://freesentation.blog/paperlogyfont)
- [공식 1.001 배포 ZIP](https://github.com/Freesentation/paperlogy/raw/refs/heads/main/Paperlogy-1.001.zip)
- [SIL 공식 OFL 전문](https://openfontlicense.org/open-font-license-official-text/)

공식 ZIP에는 TTF 9개만 있고 별도 라이선스 텍스트는 없었습니다. 그래서 [Paperlogy_OFL.txt](Paperlogy_OFL.txt)에 실제 폰트의 저작권 고지와 공식 OFL 전문을 함께 보관했습니다.

### HS집토끼체 Black: 제작자 조건 확인

제작자 원문은 상업적 사용과 폰트 파일의 수정·복제·배포를 허용하며, **폰트 파일의 유료 판매는 금지**합니다. 게임 임베딩뿐 아니라 TTF를 무료 공개 저장소에 넣을 근거도 확인했습니다.

원문의 사용범위 표에서 OFL 항목은 X로 표시되어 있습니다. 바로 아래 각주는 이것이 판매 금지를 뜻하며 수정·공유·복제 금지가 아니라고 설명합니다. **이 폰트를 SIL OFL 1.1로 분류하거나 Paperlogy의 OFL을 적용하지 않습니다.**

- 저작권: `Copyright ⓒ Rabbit's Typo Factory All Rights Reserved.`
- 제작: 토끼네활자공장, 최현석 / Hyun S. Choi. 위 정보와 버전 1.000은 실제 TTF에서 확인했습니다.
- [제작자 배포 글](https://blog.naver.com/hp0/222895286224), [직접 확인한 모바일 원문](https://m.blog.naver.com/hp0/222895286224)
- [눈누 보조 안내](https://noonnu.cc/font_page/1092). 최종 근거는 보조 요약표가 아니라 제작자 원문입니다.

**미확인:** 제작자 글에는 2025년·2026년 일부 한글 글리프 수정 안내가 있지만, 현재 파일과 최신 업로드의 동일성은 비교하지 않았습니다. 이번에 업데이트하지 않았습니다. 글자 문제가 생기면 파일과 GUID를 보존하며 별도 변경으로 검수합니다.

<a id="2-box2d-참고-코드-고지-포함하기"></a>

## 2. Box2D 참고 코드 고지

`Assets/_Project/Scripts/Simulation/Systems/PropPhysics.cs`는 Box2D v3의 다각형 클리핑과 접촉 풀이 수식을 이 프로젝트에 맞게 다시 썼다고 주석에 기록합니다. 실제 어느 커밋을 참고했는지는 특정하지 못했습니다. 고지가 빠지지 않도록 [Box2D_MIT.txt](Box2D_MIT.txt)에 출처와 MIT 전문을 보관했습니다.

- [Box2D 공식 저장소](https://github.com/erincatto/box2d)
- 확인한 v3.0.0 원본: [manifold.c](https://github.com/erincatto/box2d/blob/v3.0.0/src/manifold.c), [contact_solver.c](https://github.com/erincatto/box2d/blob/v3.0.0/src/contact_solver.c)
- 두 파일의 표기: `SPDX-FileCopyrightText: 2023 Erin Catto`, `SPDX-License-Identifier: MIT`.

이 고지는 Box2D 패키지를 새로 설치했다는 뜻이 아닙니다. 게임 판정은 기존 Simulation 코드가 담당합니다.

<a id="3-프로젝트에서-만든-자료-구분하기"></a>

## 3. 자체 제작 자료

다음은 **로컬 코드에서 제작 경로를 확인한 자료**입니다. 프로젝트의 모든 권리를 일괄 보증한다는 뜻은 아닙니다.


공용 도형 PNG 8개

제작 경로: `Assets/_Project/Editor/SpriteFactory.cs`

새 작업 시 확인할 점: 여러 곳에서 쓰므로 새 아트로 덮어쓰지 않기


효과음 WAV 17개

제작 경로: `Tools/sfx_synth.py`의 고정 시드 합성

새 작업 시 확인할 점: 현재는 외부 샘플을 읽지 않음. 새 효과음의 출처는 별도 기록


맵 배경·그림자·UI 패널

제작 경로: BackgroundView, ProjectedShadowMesh, FrontendGraphic

새 작업 시 확인할 점: 연출 참고와 외부 파일 복제를 구분


경기 캐릭터·UI 초상

제작 경로: 도형 조합, FighterView/LimbRig, 저장 UI Image

새 작업 시 확인할 점: 외부 3D 시험 모델과 구분


프로젝트 전체의 공개 소스 라이선스는 아직 정하지 않았습니다. 팀이 별도로 결정하며, 폰트·Box2D의 개별 고지는 그 결정과 관계없이 유지합니다.

<a id="4-공개-저장소에서-제외한-자료-확인하기"></a>

## 4. 공유 제외 자료

아래 자료는 삭제하지 않았습니다. 원본 위치와 백업에 남겨 두며, Git만으로 복구된다고 가정하지 않습니다.


`Assets/_Project/LocalOnly/`의 모델·설정

제외 이유: Gang Beast Rigged 업로더의 CC BY 표기는 있으나 원작 게임 캐릭터 권리는 미확인. 폴더의 SOURCE.md도 내부 시험 전용으로 명시


기존 incoming의 GangBeast_Test

제외 이유: 위 시험 모델의 외부 원본


기존 incoming의 UI 참고 이미지·미사용 폰트 굵기

제외 이유: 게임 실행에 필요한 자료가 아님. 사용 중인 세 폰트는 위 조건을 따로 확인


`References/rounds/` 등 외부 게임 캡처·영상

제외 이유: 연출 참고용이며 재배포용 게임 에셋이 아님


개인 Recordings·Captures·빌드·로그

제외 이유: 개인 검수·재현 자료. 로그에는 참가 코드 같은 세션 정보가 포함될 수 있음


LocalOnly 외형은 `MatchPresenter.CreateTestModel()`이 에디터에서만 읽는 선택 기능입니다. 설정이 없거나 사용하지 않으면 기존 2D 캐릭터가 유지됩니다. LocalOnly를 빼더라도 공유하는 FighterModel 관련 코드를 임의 삭제하지 않습니다.

Unity 패키지는 패키지 자체의 라이선스와 고지를 따릅니다. 캐시 대신 `Packages/manifest.json`과 `packages-lock.json`으로 의존성을 보존합니다. 상용 에셋을 새로 도입하면 구매자·팀 이용 범위·소스 파일 재배포 조건을 확인합니다.

<a id="photon-sdk"></a>

## 5. Photon Fusion SDK

2026-11-13 확인: 현재 로컬 SDK는 Photon Fusion **2.1.4 Stable Build 2500**이다. [공식 약관](https://www.photonengine.com/terms/licenseterms)의 7.1·10.2와 로컬 패키지를 확인했지만 SDK 원본 전체를 공개 Git 저장소에 재배포해도 된다는 명시적 근거는 확인하지 못했다. 게임 개발·실행을 위한 SDK 이용과 공개 소스 재배포를 같은 허가로 단정하지 않는다.

SDK를 Git에 넣는 것 자체가 기술적으로 금지되는 것은 아니다. [Photon 공식 SDK 안내](https://doc.photonengine.com/fusion/v2/getting-started/sdk-download)도 업데이트 전 전체 프로젝트의 소스 관리 백업을 권장한다. SDK 코드·DLL·meta를 포함하면 clone/pull로 같은 버전을 받아 PC마다 다시 임포트할 필요가 없다. 다만 권한 있는 팀원의 소스 관리와 불특정 다수에게 공개하는 원본 재배포는 구분하며, 이 문서에서 공개 배포가 허용되거나 금지된다고 단정하지 않는다.

2026-11-13 사용자가 다른 PC에서 SDK를 다시 설치하지 않도록 **SDK 원본과 meta를 저장소에 포함하고 App ID는 제외**하라고 명시했다. 이에 기존 로컬 설치·Git 제외 정책을 바꾸고, 설치된 동일 버전의 코드·DLL·네이티브 플러그인·심볼·Hub 리소스·번들 설치 원본·고지를 함께 커밋 대상으로 관리한다. 프로젝트 NetworkProjectConfig도 공유하며 PhotonAppSettings.asset과 meta는 계속 로컬 설정이다. 새 PC는 clone/pull 후 [앱 연결 순서](../ai_docs/ONLINE_MULTIPLAYER.md#기본-접속과-새-pc-설정)를 따른다. SDK 원본은 변경하지 않았으며 스테이징·커밋·푸시·저장소 공개 범위 변경은 수행하지 않았다.

SDK에 포함된 NanoSockets·WebSocket 등의 개별 MIT 고지가 SDK 전체에 대한 공개 재배포 허가를 대신하지 않는다. 해당 원본 고지는 SDK와 함께 포함하며 SDK 전체를 MIT로 분류하지 않는다. 버전·배포 범위를 변경할 때에도 제공사 약관과 개별 고지를 유지한다.

<a id="kenney-input-prompts"></a>

## 5-1. Kenney Input Prompts (연습 체크리스트 키 아이콘)

2026-11-30 사용자 승인으로 내려받았다. 연습 체크리스트 안의 키·마우스 안내에만 쓴다.

- 이름·제작: Input Prompts 1.5A, Kenney (www.kenney.nl). 원본: https://kenney.nl/assets/input-prompts (받은 날 2026-11-30, `kenney_input-prompts_1.5.zip`).
- 라이선스: CC0 1.0. 원문은 [Kenney_InputPrompts_License.txt](Kenney_InputPrompts_License.txt)에 그대로 보관했다. 상업·개인 사용과 수정·재배포가 허용되고 출처 표기는 필수가 아니다(권장).
- 프로젝트에 넣은 파일(`Assets/_Project/Resources/UI/InputPrompts/`, Keyboard & Mouse/Double 128×128 채움형): `keyboard_a`·`keyboard_d`·`keyboard_w`·`keyboard_space`는 원본 그대로, `mouse_left`·`mouse_right`는 빨간 강조 버튼을 투명(뚫린 자리)으로 바꿨다(흰 본체는 그대로). 나머지 1,500여 개 파일과 ZIP은 프로젝트·저장소에 넣지 않았다.
- 원본 SHA-256(받은 그대로): keyboard_a `1c0cd66c…be0`, keyboard_d `9d042503…425`, keyboard_space `7f25e4d9…6f4`, keyboard_w `80afe8ad…bcb6f`, mouse_left(수정 전) `b008b398…c94c`, mouse_right(수정 전) `2bb942eb…c2b`, License.txt `ca2f58f8…bb5a`.
- 공개 저장소 포함: CC0라 원본·수정본 모두 넣을 수 있다. 크레딧은 필수가 아니지만 배포 고지에 'Kenney' 표기를 권장한다.

<a id="cjk-fonts"></a>

## 5-2. 일본어·중국어 글꼴 (언어 설정)

2026-11-30 사용자 지시("저희 게임과 어울릴만한거로 찾아서 다운받아서 사용")로 내려받았다. 모두 SIL OFL 1.1이며 원본 그대로(수정 없음) `Assets/_Project/Resources/UI/`에 두었다. 일본어 본문은 기존 Paperlogy(일본어 글자는 M PLUS 2 바탕)를 그대로 쓴다.

- `MochiyPopOne-Regular.ttf` (일본어 제목 글꼴 자리): https://github.com/google/fonts/tree/main/ofl/mochiypopone, 고지 [MochiyPopOne_OFL.txt](MochiyPopOne_OFL.txt). SHA-256 `9e009430…92c6`.
- `ZCOOLKuaiLe-Regular.ttf` (중국어 제목 글꼴 자리): https://github.com/google/fonts/tree/main/ofl/zcoolkuaile, 고지 [ZCOOLKuaiLe_OFL.txt](ZCOOLKuaiLe_OFL.txt). SHA-256 `812a6fc1…b71d`.
- `NotoSansSC-Regular.otf`, `NotoSansSC-Bold.otf` (중국어 본문·굵은 글자): https://github.com/notofonts/noto-cjk (Sans/SubsetOTF/SC), 고지 [NotoSansSC_OFL.txt](NotoSansSC_OFL.txt). SHA-256 `faa6c9df…d5ea9`, `c6cb5a93…67c0`.
- OFL은 게임 포함·재배포를 허용하고 글꼴 단독 판매를 금지한다. 재배포 시 고지를 함께 둔다. 네 파일 합계 약 23MB.

## 6. 새 외부 자료를 추가할 때 남길 정보

1. 이름·제작자·원본 URL·받은 날짜와 버전을 적습니다.
2. 라이선스 원문을 보관하고, 수정 여부를 적습니다.
3. 게임에 넣어 배포해도 되는지와 **원본 파일을 공개 팀 저장소에 올려도 되는지**를 따로 확인합니다.
4. 필요한 크레딧과 고지를 자료와 함께 추가합니다.

무료 다운로드라는 사실만으로 재배포가 허용되는 것은 아닙니다. 확인하지 못한 조건은 미확인으로 남기고 개발자에게 전달합니다.

<a id="game-audio"></a>

## 게임 음원

- Juhani Junkala (SubspaceAudio)의 *512 Sound Effects (8-bit style)*에서 편집한 효과음 44개와 Vitalezzz의 *Singularity* 두 편곡은 CC0다. 효과음은 길이·피치·필터·레이어를 조정했고, 던지기·벽 파괴에는 고역을 낮춘 편집본을 사용한다. [효과음 제작자](https://opengameart.org/content/512-sound-effects-8-bit-style) · [Singularity 제작자](https://opengameart.org/content/singularity-0)
- tinytunatunes의 *Free Dark Sci Fi Indie Game Music Pack*은 무료·상업 게임에 사용하고 편집·반복할 수 있다. 독립 음원 파일과 다른 에셋 팩으로 재배포하는 것은 금지되어 있다. Unity 빌드에는 게임 데이터로 포함하고, 공개 저장소에는 가져오기 도구를 둔다. [제작자 이용 조건과 무료 다운로드](https://tinytunatunes.itch.io/free-dark-sci-fi-indie-game-music-pack-5-tracks)

새 개발·빌드 PC에서는 제작자 페이지의 **main menu** 24비트 WAV를 받은 뒤 프로젝트 루트에서 Python 3.12 이상으로 실행한다. Combat도 보관할 때는 두 번째 인자로 해당 WAV 경로를 넣는다.

```powershell
python Tools/import_dark_music.py "Main menu.wav"
```

도구는 `Assets/_Project/LocalOnly/Resources/KnockboxMusic/`에 메뉴 도입·반복 본문을 만든다. 메뉴 파일이 없는 PC는 CC0 *Singularity Calm*을 사용한다. *Dark Sci Fi – Combat*, *DarkDnB_1*, *Simple Action Beat*은 `LocalOnly/Audio/Archive/`에서 청음용으로 보관한다. [DarkDnB_1 제작자](https://opengameart.org/content/royalty-free-game-music-loops) · [Simple Action Beat 제작자](https://opengameart.org/content/simple-action-beat)

2026-12-08 팀의 Suno Pro 계정에서 선택한 세 전투곡의 공식 MP3를 곡마다 한 번씩 내려받았다. 구독 중 내려받은 곡의 게임 사용 조건은 Suno의 유료 구독 안내를 따른다. 곡과 버전은 공식 페이지에서 확인할 수 있다. [Low Scramble](https://suno.com/song/249b0c88-ae00-41ab-9ab6-98973236191c) · [Bank Shot](https://suno.com/song/189d1169-bb06-4f0f-a682-dc497e427e9b) · [Switchback](https://suno.com/song/c58a39e8-ea0b-439e-a141-6d18c9832cbd) · [Suno의 게임 이용 권리 안내](https://help.suno.com/en/articles/9601665-what-rights-do-i-have-with-a-paid-subscription)

원본은 `LocalOnly/Audio/Suno/`에 보관한다. 같은 폴더의 `downloads.json`에는 공식 곡 주소와 원본 해시가 있다. 다른 작업 PC에서는 이 폴더를 복사한 뒤 FFmpeg가 설치된 환경에서 `python Tools/import_suno_music.py`를 실행한다. 이 도구는 앞뒤 여백을 다듬고 곡 사이의 체감 음량을 맞춘 뒤 `Assets/_Project/LocalOnly/Resources/KnockboxMusic/`에 `LowScramble.wav`, `BankShot.wav`, `Switchback.wav`를 만든다. 이 로컬 리소스는 게임에 포함되며 Git으로 원본 음원을 공유하지 않는다. [가져오기 도구](../../Tools/import_suno_music.py) · [경기 흐름 청음실](../../Tools/bgm-preview.html)
