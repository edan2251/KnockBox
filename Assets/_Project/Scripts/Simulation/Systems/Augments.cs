namespace Knockbox.Simulation
{
    /// <summary>
    /// 증강 적용 결과(10-forms-and-growth.md 5.3). 획득 목록과 설정에서 매번 계산한다(상태 아님).
    /// 단계 ①(가산)·②(배율)는 더하기·곱하기라 순서와 무관하고, ③(플래그)·④(슬롯)는 Priority → Id로 승자를 정해 획득 순서에 의존하지 않는다.
    /// </summary>
    public struct AugmentEffects
    {
        public float LungeSpeedMul;
        public int LungeCostAdd;
        public int ShotCostAdd;
        public int SwingCostAdd;
        public int ShotStartupAdd;
        /// <summary>-1 바꾸지 않음, 0 반사 불가, 1 반사 가능.</summary>
        public int Reflectable;
        /// <summary>가위 발사 방식 슬롯을 차지한 증강 번호(-1 없음).</summary>
        public int LaunchSlotOwner;
        /// <summary>휴면(무의미 조합)인 칸 비트(AugmentState 칸 번호).</summary>
        public int DormantSlots;
        /// <summary>슬롯 경쟁에서 져서 슬롯 효과만 꺼진 칸 비트.</summary>
        public int SlotLostSlots;

        public readonly bool InstantLunge => LaunchSlotOwner >= 0;
    }

    /// <summary>증강의 후보 제시, 부여, 효과 계산, 트리거(CP23).</summary>
    public static class Augments
    {
        public static bool TryGet(SimConfig config, int id, out AugmentDef def)
        {
            var catalog = config.Augments;
            for (int i = 0; i < catalog.Length; i++)
            {
                if (catalog[i].Id == id)
                {
                    def = catalog[i];
                    return true;
                }
            }
            def = default;
            return false;
        }

        /// <summary>다른 칸(같은 증강의 중복 칸은 제외)의 Targets·Removes 합.</summary>
        static void OtherAspects(in AugmentState held, int slot, int id, SimConfig config, out AugmentAspect targets, out AugmentAspect removes)
        {
            targets = AugmentAspect.None;
            removes = AugmentAspect.None;
            for (int i = 0; i < held.Count; i++)
            {
                int other = held.Get(i);
                if (i == slot || other == id || !TryGet(config, other, out var d))
                    continue;
                targets |= d.Targets;
                removes |= d.Removes;
            }
        }

        public static AugmentEffects Compute(in AugmentState held, SimConfig config)
        {
            var e = new AugmentEffects { LungeSpeedMul = 1f, Reflectable = -1, LaunchSlotOwner = -1 };
            if (held.Count == 0)
                return e;
            // 휴면: 다른 증강이 이 증강의 수정 대상을 없애면 효과가 없다.
            for (int i = 0; i < held.Count; i++)
            {
                int id = held.Get(i);
                if (!TryGet(config, id, out var d))
                {
                    e.DormantSlots |= 1 << i;
                    continue;
                }
                OtherAspects(held, i, id, config, out _, out var removes);
                if ((d.Targets & removes) != 0)
                    e.DormantSlots |= 1 << i;
            }
            int flagPriority = int.MinValue, flagId = int.MaxValue;
            int slotPriority = int.MinValue, slotId = int.MaxValue;
            for (int i = 0; i < held.Count; i++)
            {
                if ((e.DormantSlots & (1 << i)) != 0)
                    continue;
                TryGet(config, held.Get(i), out var d);
                // ① 가산
                AddStat(ref e, d.AddStat, d.Add);
                // ② 배율(중복 칸마다 한 번씩 곱해 거듭제곱)
                if (d.MulStat == AugmentStat.LungeSpeed)
                    e.LungeSpeedMul *= d.Mul;
                // ③ 플래그: Priority가 높은 쪽, 같으면 Id가 작은 쪽
                if (d.Flag == AugmentFlag.ProjectileReflectable && Wins(d.Priority, d.Id, flagPriority, flagId))
                {
                    flagPriority = d.Priority;
                    flagId = d.Id;
                    e.Reflectable = d.FlagValue ? 1 : 0;
                }
                // ④ 슬롯: 하나만 활성
                if (d.Slot == AugmentSlot.ScissorsLaunch && Wins(d.Priority, d.Id, slotPriority, slotId))
                {
                    slotPriority = d.Priority;
                    slotId = d.Id;
                    e.LaunchSlotOwner = d.Id;
                }
            }
            // 슬롯에서 진 칸 표시(진 쪽의 다른 효과는 위에서 이미 적용됐다).
            for (int i = 0; i < held.Count; i++)
            {
                if ((e.DormantSlots & (1 << i)) != 0 || !TryGet(config, held.Get(i), out var d))
                    continue;
                if (d.Slot != AugmentSlot.None && d.Id != e.LaunchSlotOwner)
                    e.SlotLostSlots |= 1 << i;
            }
            return e;
        }

        static void AddStat(ref AugmentEffects e, AugmentStat stat, float add)
        {
            int n = SimMath.RoundToInt(add);
            switch (stat)
            {
                case AugmentStat.LungeCost: e.LungeCostAdd += n; break;
                case AugmentStat.ShotCost: e.ShotCostAdd += n; break;
                case AugmentStat.SwingCost: e.SwingCostAdd += n; break;
                case AugmentStat.ShotStartup: e.ShotStartupAdd += n; break;
            }
        }

        static bool Wins(int priority, int id, int bestPriority, int bestId) =>
            priority > bestPriority || (priority == bestPriority && id < bestId);

        /// <summary>
        /// 카드 한 장을 획득 목록에 더한다(5칸이 차면 더하지 않음). 파워업 카드 설정(2026-12-08)은 후보 뽑기와 같은 기준으로
        /// 최대 장수·중복 불가를 한 번 더 검사해, 상한에 닿은 카드는 지급하지 않는다. 그 전 설정은 검사 없이 더한다(기록 재현).
        /// </summary>
        public static void Grant(ref FighterState f, int id, SimConfig config)
        {
            if (config.Match.PowerCards && (!TryGet(config, id, out var def) || !MatchFlow.CanHoldMore(def, f.Augments, config.Match)))
                return;
            f.Augments.Add(id);
        }

        /// <summary>
        /// 보유 카드에 따른 최대 체력. 파워업 카드 설정의 거대화(2026-12-08)는 1장·2장마다 정한 최대 체력을 쓰고, 그 밖에는 기본 최대 체력이다.
        /// 라운드 시작(SimState.StartNextRound)과 경기 시작 선택이 끝날 때(MatchFlow) 체력을 이 값으로 맞춘다. 표시(체력바)도 이 값을 읽는다.
        /// </summary>
        public static int MaxHealth(in AugmentState held, SimConfig config)
        {
            int health = config.Combat.MaxHealth;
            if (!config.Match.PowerCards)
                return health;
            int giant = held.Stacks(CardCollectionRules.Giant);
            ref readonly var p = ref config.Combat.PowerCards;
            if (giant >= 2 && p.GiantMaxHealth2 > 0) return p.GiantMaxHealth2;
            if (giant >= 1 && p.GiantMaxHealth1 > 0) return p.GiantMaxHealth1;
            return health;
        }

        // 파워업 카드 효과(2026-12-08 카드 2단계) ---------------------------------------------------------------
        // 모두 보유 장수와 설정에서 매번 계산한다(상태 없음). 파워업 카드 설정이 아니면 장수를 0으로 보아 효과가 없다.
        // 수치가 0이면(설정에 값이 없음) 효과 없음으로 본다.

        /// <summary>파워업 카드 설정에서 그 카드를 몇 장 가졌는지(그 밖의 설정은 0).</summary>
        public static int CardStacks(in AugmentState held, int cardId, SimConfig config) =>
            config.Match.PowerCards ? held.Stacks(cardId) : 0;

        static float ByStacks(int stacks, float one, float two)
        {
            float value = stacks >= 2 ? two : stacks == 1 ? one : 0f;
            return value > 0f ? value : 1f;
        }

        /// <summary>거대화: 받는 밀림(맞아 날아가는 속도) 배율. 던져질 때 날아가는 속도에는 쓰지 않는다.</summary>
        public static float KnockbackScale(in AugmentState held, SimConfig config)
        {
            int giant = CardStacks(held, CardCollectionRules.Giant, config);
            return giant == 0 ? 1f : ByStacks(giant, config.Combat.PowerCards.GiantKnockback1, config.Combat.PowerCards.GiantKnockback2);
        }

        /// <summary>
        /// 거대화의 이동 수치: 땅 가속·감속, 최고 이동 속도, 떨어질 때 중력을 바꾼 사본을 scratch에 채워 그것을 돌려준다.
        /// 거대화가 없으면 설정 값 그대로(복사 없음)를 돌려준다. 점프·대시·공중 가속·박치기는 그대로다.
        /// </summary>
        public static ref readonly MovementParams Movement(in AugmentState held, SimConfig config, ref MovementParams scratch)
        {
            int giant = CardStacks(held, CardCollectionRules.Giant, config);
            if (giant == 0)
                return ref config.Movement;
            ref readonly var p = ref config.Combat.PowerCards;
            scratch = config.Movement;
            float accel = ByStacks(giant, p.GiantGroundAccel1, p.GiantGroundAccel2);
            scratch.GroundAccel *= accel;
            scratch.GroundDecel *= accel;
            scratch.MaxRunSpeed *= ByStacks(giant, p.GiantRunSpeed1, p.GiantRunSpeed2);
            scratch.FallGravityMultiplier *= ByStacks(giant, p.GiantFallGravity1, p.GiantFallGravity2);
            return ref scratch;
        }

        /// <summary>파편 채굴: 3단 박치기가 떼어 낸 칸 중 부스러기 대신 조각으로 남길 최대 수(칸마다 하나).</summary>
        public static int MinedShards(in AugmentState held, SimConfig config)
        {
            int mining = CardStacks(held, CardCollectionRules.ShardMining, config);
            ref readonly var p = ref config.Combat.PowerCards;
            return mining >= 2 ? p.MineShards2 : mining == 1 ? p.MineShards1 : 0;
        }

        /// <summary>파편 채굴 장수. 채굴 카드를 가진 선수의 박치기는 조각을 통과하고(TerrainDestruction.MinerLunge), 2장은 큰 칸을 나눠 더 캔다.</summary>
        public static int MiningStacks(in AugmentState held, SimConfig config) => CardStacks(held, CardCollectionRules.ShardMining, config);

        /// <summary>거대화 장수(표시 전용: 착지 먼지·흔들림 크기). 판정은 MaxHealth·KnockbackScale·Movement를 쓴다.</summary>
        public static int GiantStacks(in AugmentState held, SimConfig config) => CardStacks(held, CardCollectionRules.Giant, config);

        /// <summary>팽창 파편: 던진 파편의 속도 배율(던진 사람이 카드를 가졌을 때).</summary>
        public static float ShotSpeedScale(in AugmentState held, SimConfig config) =>
            CardStacks(held, CardCollectionRules.SwellingShard, config) == 0 ? 1f : ByStacks(1, config.Combat.PowerCards.SwellSpeed, 0f);

        /// <summary>
        /// 팽창 파편: 날아간 틱 ticks에서의 단계(0부터). 1장은 SwellStepTicks1, 2장은 SwellStepTicks2마다 한 단계 커진다. 상한 없음.
        /// </summary>
        public static int ShotStage(in AugmentState held, int ticks, SimConfig config)
        {
            int swell = CardStacks(held, CardCollectionRules.SwellingShard, config);
            ref readonly var p = ref config.Combat.PowerCards;
            int step = swell >= 2 ? p.SwellStepTicks2 : swell == 1 ? p.SwellStepTicks1 : 0;
            return step > 0 && ticks > 0 ? ticks / step : 0;
        }

        /// <summary>팽창 파편: 판정·표시 크기 배율 = 1 + 단계 × SwellStepScale(카드가 없으면 1).</summary>
        public static float ShotScale(in AugmentState held, int ticks, SimConfig config) =>
            1f + ShotStage(held, ticks, config) * config.Combat.PowerCards.SwellStepScale;

        /// <summary>팽창 파편: 맞힌 상대에게 더하는 체력 피해 = 단계 × SwellStepDamage(카드가 없으면 0).</summary>
        public static int ShotDamageBonus(in AugmentState held, int ticks, SimConfig config) =>
            ShotStage(held, ticks, config) * config.Combat.PowerCards.SwellStepDamage;

        /// <summary>유성화(카드 3단계): 던진 사람이 가진 장수의 폭발 반경(1장 MeteorRadius1, 2장 MeteorRadius2). 카드가 없으면 0(폭발 없음).</summary>
        public static float MeteorRadius(in AugmentState held, SimConfig config)
        {
            int meteor = CardStacks(held, CardCollectionRules.Meteor, config);
            ref readonly var p = ref config.Combat.PowerCards;
            return meteor >= 2 ? p.MeteorRadius2 : meteor == 1 ? p.MeteorRadius1 : 0f;
        }

        /// <summary>
        /// 유성화 폭발 반경(2026-12-08 시너지): 기본 반경(radius, 장수로 정함) + 팽창 단계 × MeteorSwellRadius + 뚫은 벽 수(최대 MeteorWallsMax) × MeteorWallRadius,
        /// 최대 MeteorRadiusMax(기본 반경이 더 크면 기본 반경). 기본 반경이 0이면 0(폭발 없음).
        /// </summary>
        public static float MeteorBlastRadius(float radius, int swellStage, int walls, SimConfig config)
        {
            if (radius <= 0f)
                return 0f;
            ref readonly var p = ref config.Combat.PowerCards;
            float grown = radius + SimMath.Max(0, swellStage) * p.MeteorSwellRadius + SimMath.Clamp(walls, 0, p.MeteorWallsMax) * p.MeteorWallRadius;
            return SimMath.Min(grown, SimMath.Max(radius, p.MeteorRadiusMax));
        }

        /// <summary>유성화 폭발 피해: MeteorDamage + 뚫은 벽 수(최대 MeteorWallsMax) × MeteorWallDamage.</summary>
        public static int MeteorBlastDamage(int walls, SimConfig config)
        {
            ref readonly var p = ref config.Combat.PowerCards;
            return p.MeteorDamage + SimMath.Clamp(walls, 0, p.MeteorWallsMax) * p.MeteorWallDamage;
        }

        /// <summary>관통 투척(카드 3단계): 던진 사람이 가진 장수의 통로 폭 배율(1장 PierceWidth1, 2장 PierceWidth2). 카드가 없으면 0(관통 없음).</summary>
        public static float PierceWidth(in AugmentState held, SimConfig config)
        {
            int pierce = CardStacks(held, CardCollectionRules.PierceThrow, config);
            ref readonly var p = ref config.Combat.PowerCards;
            return pierce >= 2 ? p.PierceWidth2 : pierce == 1 ? p.PierceWidth1 : 0f;
        }

        // 카드 4단계(2026-12-08): 다중 들기 기반, 싹쓸이 잡기, 돌진 잡기 ---------------------------------------------

        /// <summary>
        /// 다중 들기 기반이 켜지는 설정: 파워업 카드 경기이면서 슬라임 조작·같은 기준 잡기·커서 들기(Main). 여럿을 들면 몸 둘레 자리(CarryAim)가 필요하다.
        /// 이 설정이 아니면 싹쓸이 잡기·돌진 잡기는 효과가 없다.
        /// </summary>
        static bool MultiHoldConfig(SimConfig config) =>
            config.Match.PowerCards && config.Combat.Grip.SlimeHandling && config.Combat.Grip.SharedReach && config.Combat.Destruct.CursorCarry;

        /// <summary>
        /// 공용 속성 "들 수 있는 수"(카드 연결 규칙 2층): 참이면 상대와 파편 여럿을 함께 든다(파편 자리 수까지). 거짓이면 예전처럼 하나만 든다.
        /// 싹쓸이 잡기·돌진 잡기가 이 속성을 켠다. 든 것을 놓는 때(피격·KO·라운드 끝)와 던지는 방법은 다중 들기 기반이 정한다.
        /// </summary>
        public static bool HoldsMany(in AugmentState held, SimConfig config) =>
            MultiHoldConfig(config)
            && (held.Stacks(CardCollectionRules.SweepGrab) > 0 || held.Stacks(CardCollectionRules.LungeGrab) > 0);

        /// <summary>싹쓸이 잡기(공용 속성 "잡기 범위"): 잡기 판정 첫 틱에 몸 가장자리에서 모두 잡는 거리(1장 SweepRadius1, 2장 SweepRadius2). 없으면 0.</summary>
        public static float SweepRadius(in AugmentState held, SimConfig config)
        {
            if (!MultiHoldConfig(config))
                return 0f;
            int sweep = held.Stacks(CardCollectionRules.SweepGrab);
            ref readonly var p = ref config.Combat.PowerCards;
            return sweep >= 2 ? p.SweepRadius2 : sweep == 1 ? p.SweepRadius1 : 0f;
        }

        /// <summary>
        /// 교체 자리 "박치기 명중 처리"(카드 연결 규칙 9). 자리를 쓰는 카드를 우선순위 높은 순(같으면 번호 작은 순)으로 적고, 가진 카드 중 첫 번째가 켜진다.
        /// 지금은 돌진 잡기 하나뿐이다. 자리를 다툴 카드가 생기면 LungeHitSlotCount를 늘리고 이 목록에 우선순위대로 더한다
        /// (시뮬레이션 규칙상 정적 배열 대신 switch로 적는다).
        /// </summary>
        const int LungeHitSlotCount = 1;

        static int LungeHitSlot(int rank)
        {
            switch (rank)
            {
                case 0: return CardCollectionRules.LungeGrab;
                default: return 0;
            }
        }

        /// <summary>"박치기 명중 처리" 자리를 차지한 카드 번호(없으면 0).</summary>
        public static int LungeHitSlotOwner(in AugmentState held, SimConfig config)
        {
            if (!MultiHoldConfig(config))
                return 0;
            for (int i = 0; i < LungeHitSlotCount; i++)
                if (held.Stacks(LungeHitSlot(i)) > 0)
                    return LungeHitSlot(i);
            return 0;
        }

        /// <summary>돌진 잡기: 박치기 명중 처리가 피해 대신 포획으로 바뀌었는가(자리를 이 카드가 차지함).</summary>
        public static bool LungeCaptures(in AugmentState held, SimConfig config) =>
            LungeHitSlotOwner(held, config) == CardCollectionRules.LungeGrab;

        /// <summary>돌진 잡기(공용 속성 "박치기 출발 속도"): 1장 LungeGrabSpeed1, 2장 LungeGrabSpeed2. 카드가 없으면 1.</summary>
        public static float LungeLaunchScale(in AugmentState held, SimConfig config)
        {
            if (!MultiHoldConfig(config))
                return 1f;
            int grab = held.Stacks(CardCollectionRules.LungeGrab);
            ref readonly var p = ref config.Combat.PowerCards;
            return grab == 0 ? 1f : ByStacks(grab, p.LungeGrabSpeed1, p.LungeGrabSpeed2);
        }

        // 카드 5단계(2026-12-09): 투척 점멸 ----------------------------------------------------------------------------

        /// <summary>
        /// 투척 점멸(1009): 던질 때 점멸 대기를 거는가(중복 불가 카드라 1장만, 장수에 따른 차이 없음). 파워업 카드 설정이 아니면 거짓.
        /// 대기·첫 충돌·도착은 TerrainDestruction.Blink.cs가 공용 사건 "투척 시작"·"투척물 첫 충돌"로 처리한다.
        /// </summary>
        public static bool ThrowBlinks(in AugmentState held, SimConfig config) =>
            CardStacks(held, CardCollectionRules.ThrowBlink, config) > 0;

        /// <summary>
        /// 사건에 반응하는 트리거(④): 고정 순서 Priority 높은 순 → Id 작은 순. 한 틱 안에서 트리거가 새 트리거를 일으키지 않는다(연쇄 깊이 상한 1).
        /// 지금 효과는 에너지 환급뿐이다. 환급은 OnEnergyRefund 사건이지만 깊이 상한 때문에 여기서 다시 처리하지 않는다.
        /// </summary>
        public static void RunTriggers(ref FighterState f, int index, AugmentTrigger trigger, SimConfig config, int tick, SimEventBuffer events)
        {
            var e = Compute(f.Augments, config);
            int used = 0;
            for (int n = 0; n < f.Augments.Count; n++)
            {
                // 아직 쓰지 않은 칸 중 다음 순서: Priority 높은 순, Id 작은 순, 칸 번호 작은 순.
                int pick = -1, bestPriority = int.MinValue, bestId = int.MaxValue;
                for (int i = 0; i < f.Augments.Count; i++)
                {
                    if ((used & (1 << i)) != 0 || (e.DormantSlots & (1 << i)) != 0 || !TryGet(config, f.Augments.Get(i), out var d) || d.Trigger != trigger)
                        continue;
                    if (pick < 0 || Wins(d.Priority, d.Id, bestPriority, bestId))
                    {
                        pick = i;
                        bestPriority = d.Priority;
                        bestId = d.Id;
                    }
                }
                if (pick < 0)
                    break;
                used |= 1 << pick;
                TryGet(config, f.Augments.Get(pick), out var chosen);
                Fire(ref f, index, chosen, config, tick, events);
            }
        }

        static void Fire(ref FighterState f, int index, in AugmentDef d, SimConfig config, int tick, SimEventBuffer events)
        {
            events.Add(new SimEvent(tick, SimEventType.AugmentActive, index, f.Position, Vec2.Zero, d.Id));
        }
    }
}
