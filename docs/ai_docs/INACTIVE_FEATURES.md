# 미사용 기능 보존

## 제거한 기능 — 무기·총알 · 2026-12-03

2026-11-09부터 보류하던 무기·총알(프라이팬·권총·탄약·줍기·투척·벽꿍 낙하)을 2026-12-03 사용자 결정("무기관련 코드 다 없애주세요")으로 **삭제**했습니다.

- **지운 것:** `Simulation/Systems/BrawlWeapons.cs`, `Simulation/Data/BrawlWeaponParams.cs`, `Simulation/State/BrawlWeaponState.cs`, `Presentation/Fighter/BrawlWeaponView.cs`와 .meta, 검사 `BrawlWeaponTests`·`BrawlWeaponThrowTests`·`BrawlWeaponPresentationTests`. `CombatParams.Weapons`, `SimState.Weapon`, `AttackIds.Pan/Pistol`(번호 5·6은 비워 둠), 무기 사건 7종, `MatchRunner`의 무기·무기 투척 설정 후보, `FighterView`에 남아 있던 폼 시대 막대 무기 그림 코드.
- **체크섬:** 무기가 꺼진 설정·상태는 원래 무기 값을 해시하지 않았으므로 현재·과거 무기 없는 기록의 설정·상태 체크섬은 그대로입니다. 온라인 스냅숏 크기는 9936 → 9884(박힘 피해 방향 추가와 함께)로 바뀌어 접속 버전 문자열이 달라집니다.
- **더 이상 재생하지 않는 기록:** 무기가 켜진 설정의 기록. 기준 파일 `Tools/ReplayCheck/reference/brawl-v7-before-feedback*`, `brawl-v8-before-balance*`는 지우거나 덮어쓰지 않고 남겼지만, 이를 재생하던 검사는 지웠습니다. 기록 형식 번호(`InputRecording.WeaponsVersion = 7`)는 v7 읽기에 쓰이므로 그대로입니다.
- **씬·프리팹(같은 날 사용자 승인):** `Prefabs/Frontend/WeaponVisual.prefab`과 .meta를 지우고, Main에서 그 인스턴스 `Brawl_Weapon`과 `MatchPresenter`의 `brawlWeaponView` 저장값을 뺐다. 이어서 Main·Frontend 프리팹의 숨긴 `WeaponOutline`/`WeaponFill` 스프라이트 오브젝트 각 4개(GameObject·Transform·SpriteRenderer)와 부모 자식 목록 항목, `FighterView`의 옛 저장값도 지웠다. 남긴 것: 프로젝트 정렬 층 `Weapon`, `LocalOnly`의 옛 검증 씬.

[선분-상자 교차](../../Assets/_Project/Scripts/Simulation/Systems/Projectiles.cs)

연결부 판정이 쓰는 `SegmentBox`만 남아 있습니다. 바위 폼 투사체 시스템은 2026-11-11 폼 전투와 함께 제거했습니다(아래 "제거한 기능").

## 제거한 기능 — 폼 전투 · 2026-11-11

사용자 결정으로 가위·바위·보 폼 전투(초기 폼 선택, 폼 전환, 에너지, 가드·패링, 바위 투사체, 보 휘두르기, 시험 공격 폼)와 캐릭터 외형 후보(CharacterSample)를 **삭제**했습니다. 보류가 아니라 폐기이며, 폼 시대의 시나리오·입력 기록·기대 체크섬도 보존하지 않습니다.

- **남긴 것:** 몸(Body) 폼의 주먹·차징 박치기·잡기·던지기, 현재 Brawl·카드 흐름, 맵 제작기, 온라인 락스텝, 현재 규칙의 기록(v5~v9 몸 폼 기록 포함)과 읽기 코드.
- **기록 호환용 고정값(1단계):** 기존 몸 폼 기록과 온라인 설정 대조를 지키려고, 체크섬에 들어가던 폼 시대 자리는 같은 값으로 해시에 남겼습니다. 상태의 `Form`(4)·`OwnedForms`(16)·`ParryTicks`·`EnergyRegenDelay`·`ActionPaid`·`ShotPending`·`ShotDirection`·`FormChoice0/1`(−1), 설정의 시작 폼·가드·에너지 스위치, `CombatParams`의 `TestAttack`·`Swing`·`Energy`·`Rock`·가드 수치, 빈 투사체 풀, 증강 카탈로그, 열거형 번호(Body=4, SetPick=7, `ActionState`의 빈 번호 8·10·16·21), 입력 비트 Guard·SwitchForm입니다. 목록은 `StateChecksumTests.LegacyHashSlots`와 각 코드 주석에 있습니다.
- **2단계(별도 승인):** 기록 형식 v10·온라인 프로토콜 10으로 올리면서 위 고정값을 걷어냅니다. 이때 기존 몸 폼 기록과 기준 리플레이는 더 이상 재생할 수 없습니다.
