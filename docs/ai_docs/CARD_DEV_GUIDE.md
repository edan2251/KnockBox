# 파워업 카드 개발 안내

카드 하나를 검토하거나 만들 때 새 세션이 **이 문서와 그 카드의 Notion 페이지만 읽고** 시작하기 위한 안내입니다. 규칙의 원본은 [현재 작업 규칙](WORKING_RULES.md), 현재 동작의 원본은 [현행 개발 명세](CURRENT_DEV_SPEC.md)의 "파워업 카드" 부분입니다. 이 문서는 그 둘을 복제하지 않고 순서와 위치만 적습니다. (2026-12-08 작성, 1~2단계 구현 기준)

**카드끼리의 연결은 Notion ["카드 연결 규칙"](https://app.notion.com/p/430815213e95815dab59daba0b2d930c)을 따릅니다.** 카드는 다른 카드를 모르고 공용 대상·속성·기록·사건으로만 이어지며, 조합 전용 동작은 그 페이지의 "예외 목록"(사용자 승인)에 있는 것만 만듭니다. 새 카드를 검토·구현할 때 그 페이지의 2층 목록(카드 연결표 포함)에 이 카드 줄을 먼저 맞춥니다.

## 1. 어디에 무엇이 있나

| 무엇 | 위치 |
| --- | --- |
| 카드 기획(입력) | Notion "KnockBox 파워업 카드 기획" › 카드 목록(`collection://42e81521-3e95-8120-87a6-000bff25ed7b`). 템플릿 "새 카드 기획"의 양식을 따른다 |
| 카드끼리 연결 규칙 | Notion ["카드 연결 규칙"](https://app.notion.com/p/430815213e95815dab59daba0b2d930c) — 1층 핵심 규칙 16개, 2층 공용 목록(대상·속성·기록·사건·교체 자리·처리 단계·카드 연결표), 예외 목록, 정할 것 |
| 남은 단계 계획 | 이 문서 [6절](#6-남은-단계-계획) — 3단계 유성화·관통, 4단계 싹쓸이·돌진 잡기, 5단계 투척 점멸 |
| 구현 결과(현재 동작) | [현행 개발 명세](CURRENT_DEV_SPEC.md) "효과 계산(2단계)" 목록 |
| 진행 기록·승인 범위 | [PROGRESS](progress/PROGRESS.md) "현재 승인 범위" 맨 위에 새 항목 |
| 사용자 확인 절차 | [플레이테스트](../team/PLAYTEST.md) "파워업 카드 ○단계 확인" |

## 2. 코드 지도

| 할 일 | 파일 · 이름 |
| --- | --- |
| 카드 등록(번호·이름·등급·최대 장수) | `Simulation/Data/CardCollectionRules.cs` `PowerCards`, 번호 상수(`ShardMining = 1003` …). 새 카드는 **끝에** 붙이고 번호는 바꾸지 않는다 |
| 카드 수치 | `Simulation/Data/CombatParams.cs` `PowerCardParams`(값 `Default`, 체크섬 `Visit`에 새 필드도 반드시 추가) |
| 효과 계산 | `Simulation/Systems/Augments.cs` — `CardStacks(held, id, config)`(파워업 설정이 아니면 0)를 기준으로 `MaxHealth`·`KnockbackScale`·`Movement`·`MinedShards`·`ShotStage` 같은 함수를 둔다. **효과는 상태에 저장하지 않고 보유 장수로 매번 계산한다** |
| 효과를 쓰는 곳(지금까지) | 이동 `FighterMovement`, 피격·밀림 `FighterCombat`, 파편·지형 `TerrainDestruction(.Cells)`, 구조물 접촉 `PropInteraction`, 체력 `SimState`·`MatchFlow` |
| 비석 표시 | `Data/Cards/CardFaceCatalog.asset`(제목·설명·효과 줄·강화 줄·극성·발동 방식). Notion 속성과 1:1: 비석 설명 = `description`, 효과 줄 = `effects`(+ 1, − 2, 무표시 0), 강화 줄 = `upgradeEffects`, 발동 방식 = `activation`(상시 0, 조건 유지 1, 순간 2). 움직이는 아이콘 = `iconAnimation`(`Prefabs/CardPick/Icons`의 Animator 프리팹, 2026-12-09) |
| 번역 | `Game/UI/Localization.cs` "파워업 카드" 줄 — 지금은 **카드 이름만** 번역표에 있다(설명·효과 줄은 한국어 그대로) |
| 연출(판정과 무관) | `Presentation/…`, `Game/UI/HudView.cs` 등. 시뮬레이션 사건(event)만 읽어 그린다(연결 규칙 15). 유성 꼬리·거대화 착지 먼지처럼 계속 그리는 표시는 상태(`Augments` 계산값)를 읽는다 — 연결 규칙 페이지의 예외 목록(2026-12-08 사용자 승인). 새 예외는 같은 목록에 승인받아 올린다 |
| 연습 치트 | `Game/Debug/DebugHotkeys.cs` 모놀리스 치트 — 선택 화면에서 1·2·3 그 비석을 다음 카드로(Shift 이전), 0 선택 시간 멈춤 |
| 검사 | EditMode `Tests/EditMode/CardEffectTests.cs`(카드별 0·1·2장 판정 + 연결 규칙마다 하나인 `RuleNN_…` 검사, [6절](#규칙-단위-검사)), `CardCollectionFlowTests.cs`(뽑기·지급·치트), `CardPickStageTests.cs`(비석) |

## 3. 지켜야 할 것 (카드 작업에서 자주 걸리는 것)

- **결정론:** 틱·난수 소비 순서를 바꾸지 않는다. 카드 효과에 난수를 쓰지 않는다. 여러 대상은 선수 0 → 1, 파편은 슬롯 번호순으로 처리한다. 판정에 Unity 물리를 쓰지 않는다.
- **옛 기록:** 모든 효과는 `config.Match.PowerCards`가 켜진 경기에서만(`CardStacks`가 0을 돌려주므로 대개 자동). 그 전 설정의 체크섬·리플레이 기대값은 바꾸지 않는다.
- **수치 변경:** `PowerCardParams` 값을 바꾸면 파워업 설정의 체크섬이 바뀐다. 배포 전(보존할 파워업 리플레이·온라인 테스트 기록 없음)이라 지금은 호환 분기 없이 바꾼다. 보존할 기록이 생기면 사용자와 정한 뒤 호환 분기와 접속 버전(`FusionPredictionPolicy`의 `-cards1` → `-cards2`)을 함께 올린다.
- **새 상태 값:** 선수·파편에 칸을 더하면 0일 때 체크섬에 넣지 않는다. 상태 크기가 늘면 `FusionWorldSnapshot.ByteCount`와 관련 검사, 접속 버전을 함께 고친다.
- **파편 자리**는 맵당 8개(`TerrainState.FragmentCapacity`), 카드 칸은 선수당 5칸(`AugmentState.Capacity`). 늘리는 것은 별도 결정.
- **비석 문구·발동 방식**은 Notion 속성이 기준이다. 게임 문구를 바꾸면 Notion 속성도 같이 고친다.
- 커밋·푸시·브랜치는 하지 않는다(사용자가 Fork에서). 열린 Unity 프로젝트를 배치 모드로 돌리지 않는다.

## 4. 카드 하나의 흐름

1. **검토(코드 수정 없음):** Notion 페이지를 읽고 기존 규칙과의 충돌, "정할 것", 시작값 제안을 답한다. 결정은 사용자가 Notion에 적는다(상태 "확정").
2. **구현:** 수치는 `PowerCardParams`, 계산은 `Augments`(카드 번호는 여기서만 읽는다, 연결 규칙 3), 적용은 해당 시스템. `CardEffectTests`에 0·1·2장 비교 검사를 더하고, 이 카드가 새로 걸리는 연결 규칙이 있으면 그 규칙의 `RuleNN_…` 검사에 장면을 더한다(두 카드씩 짝지은 검사는 만들지 않는다). Notion 카드 연결표의 이 카드 줄이 실제 코드와 맞는지 확인한다.
3. **검사:** 컴파일 → 관련 검사(`CardEffectTests`·`CardCollectionFlowTests`·`CardPickStageTests` + 건드린 시스템의 검사, 예: 지형은 `TerrainDestructionTests`) → 카드 마무리 때 한 번 EditMode 전체. 기존 실패 `PresentationRulesTests.PresentationCode_HasNoHardcodedColors`(`SlimeBodyView.cs:636`)는 카드 작업과 무관.
4. **플레이테스트:** [플레이테스트](../team/PLAYTEST.md)에 확인할 장면을 적고 사용자가 Play로 확인. 피드백은 같은 구현 세션에서 반영한다.
5. **마무리:** Notion 카드 페이지(상태 "구현됨", 효과·수치표·변경 기록, 비석 속성), [현행 개발 명세](CURRENT_DEV_SPEC.md), [PROGRESS](progress/PROGRESS.md)를 갱신한다. 사용자가 커밋하면 세션을 끝낸다.

**Unity MCP:** 모든 세션이 `D:\KnockBox`에 열린 에디터 하나를 함께 쓴다.

- 컴파일·검사는 **구현 세션만** 돌린다. 검토·기획 세션은 Unity를 쓰지 않는다. 두 세션이 동시에 검사를 돌리지 않는다.
- 처음 쓸 때 `mcpforunity://instances`로 연결된 프로젝트가 `D:\KnockBox`인지 확인한다. 원본 `D:/BrawlGame/Project_Brawl`도 열려 있으면 `set_active_instance`로 KnockBox를 고른다.
- 검사 전에 사용자가 Play 중이 아니고 씬 편집을 저장했는지 확인한다(PlayMode 검사는 씬을 다시 연다).
- 연결이 끊기면 `get_test_job`을 다시 조회한다. 작업이 멈춰 남았으면 `run_tests`의 `clear_stuck`을 쓴다. 에디터가 응답하지 않으면 사용자에게 알린다.
- 배치 모드 Unity는 쓰지 않는다. Play 확인은 사용자가 한다.

## 5. 세션 지시문 예시 (복사해서 쓰기)

**검토 세션** — 동시에 여러 개 가능, 코드 수정 없음:

> `docs/ai_docs/CARD_DEV_GUIDE.md`를 읽고 Notion 카드 목록의 "카드명" 페이지를 검토해 주세요. 코드는 고치지 말고, 기존 규칙과 충돌하는 곳, 정해야 할 것, 시작값 제안만 짧게 답해 주세요.

**구현 세션** — 한 번에 하나만:

> `docs/ai_docs/CARD_DEV_GUIDE.md`(6절의 ○단계 포함)와 Notion 카드 목록의 "카드명" 페이지를 읽고 구현해 주세요. 승인 범위는 이 카드(들)의 효과·비석·검사·문서입니다. 끝나면 Notion 페이지와 PROGRESS를 갱신하고, 커밋은 하지 마세요.

**수치 조정** — 구현 세션에 바로:

> 팽창 파편 1장 단계 시간 12틱 → 10틱으로 바꿔 주세요.

## 6. 남은 단계 계획

2026-12-08 계획 초안을 옮긴 것이다. **Notion 카드 페이지의 결정이 이 표와 다르면 Notion을 따른다.** 거리 값은 추정이라 구현 전에 Main 맵에서 박치기·던지기 실측으로 다시 맞춘다.

| 단계 | 카드 | 핵심 | 새 상태 |
| --- | --- | --- | --- |
| 1·2 (끝) | 공통 기반, 거대화·파편 채굴·팽창 파편 | 카드 등록·상한·체력·비석 Ⅱ, 효과 3장 | 없음 |
| 3 (끝) | 유성화(1006), 관통 투척(1007) | 투척물 확장 | 선수 `PierceWalls` 1바이트(정렬 빈자리), 파편은 던진 뒤 안 쓰는 `TargetAim` 재사용 |
| 4 (끝) | 싹쓸이 잡기(1005), 돌진 잡기(1010) | 다중 들기 기반 위에 | 선수 `BundleThrown` 1바이트(정렬 빈자리). "포획 돌진 중"은 저장하지 않고 행동(박치기)과 카드로 매번 판단 |
| 5 (끝) | 투척 점멸(1009) | 모든 투척 경로가 끝난 뒤 | 선수 `Blink`·`BlinkShots` 2바이트(정렬 빈자리, 상태 크기 그대로). 대기 묶음·행동 불가 시작 틱을 담는다 |

3·4·5단계는 구현을 마쳤다(5단계 2026-12-09). 현재 동작은 [현행 개발 명세](CURRENT_DEV_SPEC.md)가 원본이고, 아래 3-1·3-2·4-0~4-2는 계획 당시 기록이다(유성화는 "투척물 비행 끝"에 반응하도록 연결 규칙 6에 맞춰 바뀌었다. 4단계에서 바뀐 점: 포획 돌진 표시를 저장하지 않음, 던질 때 부채꼴은 조준 ±1칸(5.6°), 헛잡기도 잡기 판정 사건은 남김(연출만), 같은 사람이 함께 던진 조각끼리는 닿지 않음). 5단계 구현에서 정한 점: 처리 단계는 유성 폭발 모음 뒤·던진 힘 정리 앞(`ResolveBlinks`), 첫 충돌은 판정용 사건 `ThrowContact`로 모아 고르고, 관통 투척물은 첫 벽에서, 맵 밖으로 나감·최대 비행 시간은 충돌이 아님, 도착 자리는 기본 몸 크기로 충돌점 진입 쪽 격자(0.25 간격, 1.5까지)에서 가장 가까운 빈자리.

**3-1 유성화:** 던진 상대는 박힘이 성립하는 순간(`FighterCombat.TryThrowSlam` 호출부)에만 폭발 — 박힘 12 + 폭발 6, 박힘은 한 던지기에 한 번이라 폭발도 한 번. 파편은 지형에 닿은 자리에서 폭발(반경 안 상대 6), 상대 직격이면 8 + 6. 던진 사람 면역. 반경 안 일반 지형 칸을 부수고 부스러기만 남긴다. 같은 틱에 한 선수에게 겹친 폭발은 가장 큰 것 1회(박힘·직격은 따로 더함). 폭발 피해 `PowerCardParams.MeteorDamage`, 새 사건 `MeteorBlast`(연출은 이 사건만 그린다, 롤백 때 겹치지 않는지 확인). 시작값: 반경 1.5 / 2.2.

**3-2 관통 투척:** 파편은 새로 만들지 않는다. 던진 사람(`TerrainFragment.Holder`)이 카드를 가졌으면 `StepShot`의 "지형에 닿으면 가루" 대신 그 자리 지형을 부수고 계속 난다(`Impact`가 몸 크기 대신 파편 반지름을 받게). 던져진 상대는 "한 비행에 파괴 기회 한 번"(`SpendLaunch`)을 이 비행만 풀고 벽마다 `PassThroughKeep`만큼 감속, 박힘 피해는 첫 번째만. 고정 경계·부서지지 않는 지형·최대 비행 시간에서 멈춘다. 2장은 통로 폭 ×1.5. 유성+관통(2026-12-08 피드백으로 바뀜): 벽마다 터지지 않고 비행이 끝나는 곳에서 한 번, 뚫은 벽(같은 지형 덩어리는 1) 수만큼 커진다.

**4-0 다중 들기:** 여러 파편이 같은 `Holder`를 가리킨다(`HeldBy` 첫 하나 찾기 → 목록 처리). 상대를 잡은 채 파편도 든다. 던지기 한 번에 모두 던진다(파편은 조준 ±8° 부채꼴). 피격·KO·라운드 끝·잡기 풀기 때 모두 놓는다.
**4-1 싹쓸이 잡기:** 잡기 판정 첫 틱에 반경(몸 가장자리 + 2.0 / 3.0) 안의 상대와 주인 없는 바닥 파편을 모두 잡는다. 헛잡기면 아무것도 끌려오지 않는다. 날아오는 파편·상대 손의 파편 제외. 벽 너머(몸 중심 → 대상 선이 지형에 막힘)도 제외(2026-12-08 사용자 결정, 범위 표시도 벽에서 멈춤).
**4-2 돌진 잡기:** 박치기 발사(`Launch`) 때 포획 돌진 표시. 첫 이동 구간부터 경로의 상대·주인 없는 파편을 잡는다. 직접 피해 0, 3단이면 지형은 부순다(채굴도 발동). 돌진이 끝나면 들고 있고 던지기 입력으로 던진다. 상대 잡기 자세로 받아낼 수 있다. 2장은 출발 속도 +20%. 싹쓸이와 함께면 시작 때 한 번 끌어오고 경로에서 새로 닿은 대상만 더한다.

**5 투척 점멸:** 던질 때 점멸 대기(묶음당 1). 그 묶음의 첫 유효 충돌(지형·상대·구조물) 틱에 던진 사람을 충돌 지점 진입 쪽 빈자리로(빈자리 없으면 소모하고 제자리). 같은 틱 여러 충돌은 먼저 닿은 순, 동률이면 던진 상대 → 파편 슬롯순. 도착 뒤 속도 0, 6틱 행동 불가, 재잡기 보호 유지. 피격·잡힘·KO·새 투척이면 대기 해제. 연출: 던진 사람과 투척물을 잇는 옅은 선, 도착 섬광.

### 규칙 단위 검사

카드 조합마다 검사를 늘리지 않고 Notion ["카드 연결 규칙"](https://app.notion.com/p/430815213e95815dab59daba0b2d930c)의 규칙마다 검사 하나를 둔다(`CardEffectTests`의 "카드 연결 규칙 검사" 묶음, 이름 `RuleNN_…`의 번호는 1층 규칙 번호). 새 카드는 자기 0·1·2장 검사를 따로 두고, 새로 걸리는 규칙이 있으면 그 규칙 검사에 장면을 더한다. 아래 "예전 조합 장면"은 그 장면을 어느 규칙 검사에 넣을지다.

| 규칙 | 검사 | 지금 | 예전 조합 장면 |
| --- | --- | --- | --- |
| 1 대상과 주인 | `Meteor_ThrowersCardsDecide_NotTheOtherPlayers`, `Rule01_MinedByOne_SweptAndThrownByTheOther_BlastBelongsToThrower` | 있음 | A가 채굴한 파편을 B가 싹쓸이로 들어 던짐 → 생성 개수는 A, 폭발은 B |
| 2 주는 쪽·받는 쪽 | `GiantPlusMeteor_SlamAndBlastEighteen`, `Meteor_SameTickBlasts_…_GiantPushedLess` | 있음 | 거대화+유성: 150에서 18, 밀림 감소 |
| 3 카드 번호는 `Augments`에서만 | `Rule03_CardIdsAreReadOnlyInAugments`(소스 검사) | 있음 | — |
| 5 쌓이는 값의 상한·하한 | `Rule05_StackingValuesHaveCaps_MeteorRadiusAndWalls` | 있음 | 새 누적 값이 생기면 그 상한을 더한다(팽창 크기는 Notion "정할 것") |
| 6 순간 발동은 발동 단위당 1회, 같은 대상은 같은 규칙 | `Rule06_MeteorFiresOnceWhereFlightEnds_ThrownAndShardAlike`, `Rule06_MeteorPiercePlusBlink_…`, `Rule06_BlinkManyTargetsInBundle_…` | 있음 | 유성+관통 벽 두 겹(비행 끝 1회) · 유성+관통+점멸(점멸은 첫 충돌, 유성은 비행 끝, `Rule06_MeteorPiercePlusBlink_BlinkAtFirstWall_BlastWhereFlightEnds`) · 점멸 여러 대상(묶음당 1회, `Rule06_BlinkManyTargetsInBundle_OnlyOncePerBundle`) |
| 7 연쇄는 한 단계 | `Rule07_CardEffectsDoNotChain`, `Rule07_LungeGrabMining_ShardsFromItsOwnBreakAreNotCaptured` | 있음 | 돌진 잡기+채굴: 3단 포획 돌진도 채굴(2026-12-08 사용자 결정), 그 돌진이 판 조각은 들지 않음 |
| 8 같은 틱 겹침 | `Rule08_SameTick_LargestBlastOnce_KnockbackOnce`, `Rule08_BundleShardsBlastSameTick_DamageOnce` | 있음 | 싹쓸이 파편 3개가 같은 벽에 동시에(유성) → 피해 1회 |
| 9 교체 자리 하나 | `Rule09_LungeHitSlot_CaptureTakesThePlace_SweepJoinsAtLaunch_NoDoubleGrab` | 있음 | 돌진 잡기+싹쓸이(출발 때 한 번 끌어옴, 중복 포획 없음) |
| 10 휴면 | — | 휴면을 만드는 카드 때 | — |
| 11 지속 효과 | `Rule11_BlinkRecords_ClearedOnKnockout`, `ThrowBlink_Arrival_LocksInputForLockTicks_ThenRecordClears` | 있음 | 점멸 도착 행동 불가: "시작 틱 + 길이"로 기록, 길이만큼 지나면·KO면 지움(라운드 끝은 선수를 새로 만듦) |
| 12 누적 카운터 | — | 첫 카운터 카드 때 | — |
| 13 생성물 한도 | `ShardMining_FullSlots_OldestRestingFragmentGivesWay`, `Rule13_MultiHold_HitOrKnockout_ReleasesEverything` | 있음 | 다중 들기 중 피격·KO·라운드 끝 → 모두 놓음 |
| 14 처리 순서 | `Rule14_BlinkSameTickContacts_EarliestFirst_TiesOpponentThenSlot`, 묶음 결정론(`StageTwoCards_…`~`StageFiveCards_RollbackSevenFrames_StaysInSync`) | 있음 | 같은 틱 점멸 후보: 먼저 닿은 것 → 던진 상대 → 파편 자리순. 순서 표는 Notion 2층 "처리 단계" |
| 16 결정론·옛 기록 | `StateChecksumTests`, `…_OldConfigs_…`, 롤백 7프레임 | 있음 | — |

규칙 4(효과는 저장하지 않음)와 15(연출은 사건만)는 코드 검토로 확인한다.

**상태 크기가 바뀌는 단계(3-2, 4, 5)의 추가 검사:** 전체 EditMode, `StateChecksumTests`·`SimulationRulesTests`·`SyncTestTests`·`DeterminismTests`·`BrawlInputCompatibilityTests`·`RopeGraphReplayTests`, Fusion 스냅숏 크기·`Fusion*` 검사, 카드를 가진 상태의 7프레임 롤백 리플레이 체크섬(`CardCollectionFlowTests.Draft_ReplayAndRollbackSevenFrames_ExactChecksum` 방식). 마지막에 두 PC 온라인 대전은 사용자가 확인한다(자동 검사와 구분해 보고).

**범위 밖(후속):** 연습 봇은 새 카드를 모른다. 등급·확률은 나중에 정한다.
