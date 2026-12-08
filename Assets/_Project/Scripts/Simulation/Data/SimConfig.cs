using System;

namespace Knockbox.Simulation
{
    /// <summary>
    /// 이동 튜닝값(02-movement.md). 시간은 틱, 속도는 유닛/초, 가속도는 유닛/초².
    /// MovementTuning(ScriptableObject)이 이 구조체를 그대로 직렬화한다.
    /// CP1의 임시 이동은 일부만 쓰고, 나머지는 CP2에서 쓰기 시작한다.
    /// </summary>
    [Serializable]
    public struct MovementParams
    {
        public float BodySize;

        public float MaxRunSpeed;
        public float GroundAccel;
        public float GroundDecel;
        public float TurnAccelMultiplier;
        public float AirAccel;
        public float AirDecel;

        public float JumpSpeed;
        public float RiseGravity;
        public float FallGravityMultiplier;
        public float EarlyReleaseGravityMultiplier;
        public float ApexSpeedThreshold;
        public float ApexGravityMultiplier;
        public float ApexAirAccelMultiplier;
        public float MaxFallSpeed;
        public float FastFallMaxSpeed;
        public float FastFallGravityMultiplier;
        public int AirJumps;
        public float AirJumpSpeed;
        public int CoyoteTicks;
        public int JumpBufferTicks;

        public float WallSlideMaxSpeed;
        public float WallJumpSpeedX;
        public float WallJumpSpeedY;
        public int WallJumpInputLockTicks;
        public int WallCoyoteTicks;

        public float DashSpeed;
        public int DashTicks;
        public float DashEndSpeedRetention;
        public int DashCharges;
        public int DashCooldownTicks;
        public bool DashJumpCancelEnabled;
        public int DashJumpCancelMinTicks;

        public float SubstepMaxDistance;
        public float GroundProbeDistance;

        public static MovementParams Default => new MovementParams
        {
            BodySize = 0.9f,

            MaxRunSpeed = 11f,
            GroundAccel = 110f,
            GroundDecel = 80f,
            TurnAccelMultiplier = 1.5f,
            AirAccel = 70f,
            AirDecel = 25f,

            JumpSpeed = 22.9f,
            RiseGravity = 65f,
            FallGravityMultiplier = 1.6f,
            EarlyReleaseGravityMultiplier = 2.5f,
            ApexSpeedThreshold = 3f,
            ApexGravityMultiplier = 0.5f,
            ApexAirAccelMultiplier = 1.2f,
            MaxFallSpeed = 30f,
            FastFallMaxSpeed = 40f,
            FastFallGravityMultiplier = 1.4f,
            AirJumps = 1,
            AirJumpSpeed = 19f,
            CoyoteTicks = 6,
            JumpBufferTicks = 8,

            WallSlideMaxSpeed = 5f,
            WallJumpSpeedX = 13f,
            WallJumpSpeedY = 20f,
            WallJumpInputLockTicks = 7,
            WallCoyoteTicks = 5,

            DashSpeed = 26f,
            DashTicks = 8,
            DashEndSpeedRetention = 0.55f,
            DashCharges = 1,
            DashCooldownTicks = 18,
            DashJumpCancelEnabled = true,
            DashJumpCancelMinTicks = 3,

            SubstepMaxDistance = 0.2f,
            GroundProbeDistance = 0.02f,
        };

        public readonly void Visit<T>(ref T v) where T : struct, IStateVisitor
        {
            v.Value(nameof(BodySize), BodySize);
            v.Value(nameof(MaxRunSpeed), MaxRunSpeed);
            v.Value(nameof(GroundAccel), GroundAccel);
            v.Value(nameof(GroundDecel), GroundDecel);
            v.Value(nameof(TurnAccelMultiplier), TurnAccelMultiplier);
            v.Value(nameof(AirAccel), AirAccel);
            v.Value(nameof(AirDecel), AirDecel);
            v.Value(nameof(JumpSpeed), JumpSpeed);
            v.Value(nameof(RiseGravity), RiseGravity);
            v.Value(nameof(FallGravityMultiplier), FallGravityMultiplier);
            v.Value(nameof(EarlyReleaseGravityMultiplier), EarlyReleaseGravityMultiplier);
            v.Value(nameof(ApexSpeedThreshold), ApexSpeedThreshold);
            v.Value(nameof(ApexGravityMultiplier), ApexGravityMultiplier);
            v.Value(nameof(ApexAirAccelMultiplier), ApexAirAccelMultiplier);
            v.Value(nameof(MaxFallSpeed), MaxFallSpeed);
            v.Value(nameof(FastFallMaxSpeed), FastFallMaxSpeed);
            v.Value(nameof(FastFallGravityMultiplier), FastFallGravityMultiplier);
            v.Value(nameof(AirJumps), AirJumps);
            v.Value(nameof(AirJumpSpeed), AirJumpSpeed);
            v.Value(nameof(CoyoteTicks), CoyoteTicks);
            v.Value(nameof(JumpBufferTicks), JumpBufferTicks);
            v.Value(nameof(WallSlideMaxSpeed), WallSlideMaxSpeed);
            v.Value(nameof(WallJumpSpeedX), WallJumpSpeedX);
            v.Value(nameof(WallJumpSpeedY), WallJumpSpeedY);
            v.Value(nameof(WallJumpInputLockTicks), WallJumpInputLockTicks);
            v.Value(nameof(WallCoyoteTicks), WallCoyoteTicks);
            v.Value(nameof(DashSpeed), DashSpeed);
            v.Value(nameof(DashTicks), DashTicks);
            v.Value(nameof(DashEndSpeedRetention), DashEndSpeedRetention);
            v.Value(nameof(DashCharges), DashCharges);
            v.Value(nameof(DashCooldownTicks), DashCooldownTicks);
            v.Value(nameof(DashJumpCancelEnabled), DashJumpCancelEnabled);
            v.Value(nameof(DashJumpCancelMinTicks), DashJumpCancelMinTicks);
            v.Value(nameof(SubstepMaxDistance), SubstepMaxDistance);
            v.Value(nameof(GroundProbeDistance), GroundProbeDistance);
            v.Value("DropThroughTicks", 12); // 기록 호환용 고정값(2026-11-28 가시·단방향 발판·튕김판 삭제, 정리 2단계에서 제거)
            v.Value("BouncePadSpeed", 30f);
        }
    }

    /// <summary>경기 흐름 설정(06-match-and-tools.md 1절).</summary>
    [Serializable]
    public struct MatchParams
    {
        public int CountdownTicks;
        /// <summary>첫 라운드의 소개와 재조립 시간. 0이면 과거 CountdownTicks 규칙을 유지한다.</summary>
        public int IntroCountdownTicks;
        public readonly int CountdownForRound(int round) => round == 1 && IntroCountdownTicks > 0 ? IntroCountdownTicks : CountdownTicks;
        public int KoTicks;
        public int RoundsToWin;
        /// <summary>MatchEnd에 들어온 뒤 이만큼 지나야 버튼으로 새 경기를 시작한다(연타로 결과 화면을 넘기지 않게).</summary>
        public int MatchEndMinTicks;
        /// <summary>세트 승리에 필요한 라운드 승수(3라운드 중 2선승, D-049).</summary>
        public int RoundsToWinSet;
        /// <summary>경기 승리에 필요한 세트 수(D-052).</summary>
        public int SetsToWinMatch;
        /// <summary>한 선수의 경기당 선택 상한(D-054).</summary>
        public int MaxPicks;
        /// <summary>선택 단계(초기 폼·세트 패자 선택)에서 이만큼 고르지 않으면 시드 난수로 정한다(진행이 멈추지 않게).</summary>
        public int PickTimeoutTicks;
        /// <summary>선택이 끝난 뒤 다음 단계로 가기 전 잠깐 멈추는 틱(연출용, 결과는 표시하지 않음).</summary>
        public int PickHoldTicks;
        /// <summary>
        /// 온라인 재대결(CR-004 온라인 2단계): 켜면 MatchEnd에서 두 선수가 같은 틱에 공격 버튼을 누르고 있어야 새 경기를 시작한다
        /// (한 명만 눌러도 시작하던 규칙 대신). 상태를 따로 두지 않는다. 로컬 경기는 끔.
        /// </summary>
        public bool RematchBothHold;
        /// <summary>CR-005 카드 획득 시연. 몸 폼으로 시작하고 능력 없는 카드 3개만 제시한다.</summary>
        public bool CollectCardsOnly;
        /// <summary>
        /// 결과 공간(2026-11-16 게임 흐름 CP1): 켜면 MatchEnd가 결과 공간 맵의 자유 조작이 되고, 맵 목록의 마지막이 결과 공간 맵이다.
        /// 재대결은 준비 비트(SimWorld.ReadyButton) 유지로 정한다. 끈 설정은 기존 MatchEnd 규칙 그대로.
        /// </summary>
        public bool ResultsSpace;
        /// <summary>
        /// 로비(2026-11-16 게임 흐름 CP3): 켜면 맵 목록의 마지막이 로비 맵이며(결과 공간 맵보다 뒤), 온라인 경기는 Lobby 단계에서 시작한다.
        /// 낙하·준비·재등장 수치는 결과 공간 값을 함께 쓴다.
        /// </summary>
        public bool LobbySpace;
        /// <summary>결과 공간·로비: 단계에 들어온 뒤 이 틱까지 맵을 재구성하고, 그 뒤 두 선수가 자리 위에서 떨어진다.</summary>
        public int ResultsDropTick;
        /// <summary>결과 공간: 이 틱부터 재대결 준비를 받는다.</summary>
        public int ResultsUnlockTick;
        /// <summary>결과 공간: KO 뒤 재등장까지의 틱.</summary>
        public int ResultsRespawnTicks;
        /// <summary>결과 공간: 자리 위 몇 유닛에서 떨어지는지(맵 경계 안으로 줄인다).</summary>
        public float ResultsDropHeight;
        /// <summary>
        /// 로비 → 첫 경기 전환(2026-11-19, MatchPhase.LobbyExit)의 틱 수. 0이면 예전처럼 둘 다 준비한 틱에 바로 1라운드로 간다.
        /// </summary>
        public int LobbyExitTicks;
        /// <summary>
        /// 결과 발표(2026-11-20): 0보다 크면 결과 공간의 조작 잠금이 이 단계 틱까지다(ResultsUnlockTick 대신, 로비는 그대로).
        /// 두 선수는 처음부터 자기 자리(승자는 시상대 위)에 서 있고, 빈 시상대 상승·하늘에서 낙하·결과 글자 낙하는 화면 연출이다.
        /// 0이면 그 전 결과 공간 규칙(승자는 시상대 위, 패자는 낙하, ResultsUnlockTick에 풀림).
        /// </summary>
        public int ResultsCeremonyTicks;
        /// <summary>
        /// 결과 공간 물리(2026-11-20 점수 숫자 발판): 0보다 크면 결과 공간 맵의 물리 상자·로프가 이 단계 틱부터 중력·로프로 움직인다.
        /// 0이면 결과 공간(MatchEnd)에서는 물리를 진행하지 않는다(그 전 규칙).
        /// </summary>
        public int ResultsPropReleaseTick;
        /// <summary>
        /// 카드 뽑기(2026-12-05 모놀리스 개편): 켜면 선택이 시작될 때 고르는 선수마다 카드 목록에서 서로 다른 후보를 최대 3장 뽑는다
        /// (등급 가중치 비율로, 그 선수가 이미 가진 중복 불가 카드는 빼고, 뽑힌 순서가 곧 비석 순서). 상태 난수(SimState.Rng)를 쓴다.
        /// 끈 설정(그 전 기록)은 카드 목록 전체를 번호 순서로 제시한다.
        /// </summary>
        public bool DrawCards;
        /// <summary>
        /// 카드 뽑기의 등급별 가중치(일반·희귀·전설). 0이면 그 등급은 나오지 않는다. 확률 = 가중치 / 남은 후보 가중치 합.
        /// 세 값이 같으면 등급과 무관하게 같은 확률이다(파워업 카드 설정, 2026-12-09 CardCollectionRules.PowerRarityOdds).
        /// </summary>
        public int CommonWeight;
        public int RareWeight;
        public int LegendaryWeight;
        /// <summary>
        /// 경기 시작 선택(2026-12-05 모놀리스 개편): 켜면 새 경기(StartNewMatch)의 1라운드 전에 두 선수가 차례로 카드를 1장씩 고른다(SetPick 단계, MatchState.OpeningLeft).
        /// 첫 선택자는 경기마다 번갈아 바뀐다(MatchState.OpeningFirst). 끈 설정은 바로 1라운드로 간다.
        /// </summary>
        public bool OpeningPick;
        /// <summary>
        /// 파워업 카드 8종(2026-12-08 카드 개발 1단계): 켜면 카드 목록이 <see cref="CardCollectionRules.PowerCards"/>(번호 1003~)이고,
        /// 카드별 최대 장수(AugmentDef.MaxStacks)를 후보 뽑기와 지급 양쪽에서 검사하며, 카드 효과 수치(CombatParams.PowerCards)를 쓴다.
        /// 끈 설정(그 전 기록)은 시험 카드 목록과 중복 속성만 본다. 카드 뽑기(DrawCards)와 함께만 켠다.
        /// </summary>
        public bool PowerCards;

        public readonly int RarityWeight(AugmentRarity rarity) =>
            rarity == AugmentRarity.Common ? CommonWeight : rarity == AugmentRarity.Rare ? RareWeight : rarity == AugmentRarity.Legendary ? LegendaryWeight : 0;

        public static MatchParams Default => new MatchParams
        {
            CountdownTicks = 90,
            KoTicks = 60,
            RoundsToWin = 5,
            MatchEndMinTicks = 60,
            RoundsToWinSet = 2,
            SetsToWinMatch = 5,
            MaxPicks = 4,
            PickTimeoutTicks = 900,
            PickHoldTicks = 20,
        };

        public readonly void Visit<T>(ref T v) where T : struct, IStateVisitor
        {
            v.Value(nameof(CountdownTicks), CountdownTicks);
            v.Value(nameof(KoTicks), KoTicks);
            v.Value(nameof(RoundsToWin), RoundsToWin);
            v.Value(nameof(MatchEndMinTicks), MatchEndMinTicks);
            v.Value(nameof(RoundsToWinSet), RoundsToWinSet);
            v.Value(nameof(SetsToWinMatch), SetsToWinMatch);
            v.Value(nameof(MaxPicks), MaxPicks);
            v.Value(nameof(PickTimeoutTicks), PickTimeoutTicks);
            v.Value(nameof(PickHoldTicks), PickHoldTicks);
            // 켤 때만 넣는다: 끈 설정의 체크섬(기존 입력 기록·재생 기준)은 그대로.
            if (RematchBothHold)
                v.Value(nameof(RematchBothHold), true);
            if (CollectCardsOnly)
                v.Value(nameof(CollectCardsOnly), true);
            if (IntroCountdownTicks != 0)
                v.Value(nameof(IntroCountdownTicks), IntroCountdownTicks);
            if (ResultsSpace)
                v.Value(nameof(ResultsSpace), true);
            if (LobbySpace)
                v.Value(nameof(LobbySpace), true);
            if (ResultsSpace || LobbySpace)
            {
                v.Value(nameof(ResultsDropTick), ResultsDropTick);
                v.Value(nameof(ResultsUnlockTick), ResultsUnlockTick);
                v.Value(nameof(ResultsRespawnTicks), ResultsRespawnTicks);
                v.Value(nameof(ResultsDropHeight), ResultsDropHeight);
            }
            if (LobbyExitTicks != 0)
                v.Value(nameof(LobbyExitTicks), LobbyExitTicks);
            // 결과 발표·결과 공간 물리는 결과 공간이 켜졌을 때만 동작하므로 그때만 넣는다(결과 공간을 끈 설정의 해시는 그대로).
            if (ResultsSpace && ResultsCeremonyTicks != 0)
                v.Value(nameof(ResultsCeremonyTicks), ResultsCeremonyTicks);
            if (ResultsSpace && ResultsPropReleaseTick != 0)
                v.Value(nameof(ResultsPropReleaseTick), ResultsPropReleaseTick);
            // 모놀리스 개편(2026-12-05)은 켤 때만 넣는다(그 전 설정의 체크섬은 그대로).
            if (DrawCards)
            {
                v.Value(nameof(DrawCards), true);
                v.Value(nameof(CommonWeight), CommonWeight);
                v.Value(nameof(RareWeight), RareWeight);
                v.Value(nameof(LegendaryWeight), LegendaryWeight);
            }
            if (OpeningPick)
                v.Value(nameof(OpeningPick), true);
            if (PowerCards)
                v.Value(nameof(PowerCards), true);
        }
    }

    /// <summary>
    /// 시뮬레이션 설정. 라운드 시작 시점에 튜닝 데이터에서 만들고 그 뒤로 바뀌지 않는다.
    /// </summary>
    public sealed class SimConfig
    {
        public const int TickRate = 60;
        public const float Dt = 1f / TickRate;

        public readonly MovementParams Movement;
        public readonly MatchParams Match;
        public readonly CombatParams Combat;
        /// <summary>시작 폼과 기능 스위치(CR-003, 10 문서 5.1).</summary>
        public readonly RuleSet Rules;
        /// <summary>증강 목록(CP23). 기본은 대표 증강 4개(AugmentCatalog), 테스트는 전용 증강을 더한 목록을 쓴다.</summary>
        public readonly AugmentDef[] Augments;
        public readonly float HalfBody;

        /// <summary>
        /// 기본 이동·경기 수치에 현재 몸 폼 전투(BrawlParams.Combat, 좌클릭 즉시 주먹)와 규칙(RuleSet.Brawl).
        /// 2026-11-11 폼 전투 제거 전에는 Test 폼(시험 공격, 가드 켬)이었다.
        /// </summary>
        public SimConfig(in MovementParams movement, in MatchParams match)
            : this(movement, match, BrawlParams.Combat(CombatParams.Default), RuleSet.Brawl)
        {
        }

        public SimConfig(in MovementParams movement, in MatchParams match, in CombatParams combat, in RuleSet rules)
            : this(movement, match, combat, rules, null)
        {
        }

        public SimConfig(in MovementParams movement, in MatchParams match, in CombatParams combat, in RuleSet rules, AugmentDef[] augments)
        {
            Augments = augments ?? AugmentCatalog.CreateDefault();
            Movement = movement;
            Match = match;
            Combat = combat;
            Combat.TestAttack = Prepare(combat.TestAttack);
            Combat.Swing.Forward = Prepare(combat.Swing.Forward);
            Combat.Swing.Up = Prepare(combat.Swing.Up);
            Combat.Swing.Down = Prepare(combat.Swing.Down);
            if (combat.Body.Enabled)
                Combat.Body.Punch = Prepare(combat.Body.Punch);
            Combat.Grab.NeutralThrowDirection = SimMath.Normalize(combat.Grab.NeutralThrowDirection);
            Rules = rules;
            HalfBody = movement.BodySize * 0.5f;
        }

        /// <summary>잡기 켜기/끄기. 꺼져 있으면 잡기 입력을 무시한다.</summary>
        public bool GrabEnabled => Rules.Switches.GrabEnabled;

        public static SimConfig CreateDefault() => new SimConfig(MovementParams.Default, MatchParams.Default);

        /// <summary>공격 번호(AttackIds) → 데이터.</summary>
        public ref readonly AttackDef GetAttack(int id)
        {
            switch (id)
            {
                case AttackIds.Punch: return ref Combat.Body.Punch;
                // 폼 시대의 시험 공격(TestAttack)은 설정 해시에만 남는 데이터다. 알 수 없는 번호(지운 무기 포함)는 주먹으로 본다.
                default: return ref Combat.Body.Punch;
            }
        }

        /// <summary>넉백 방향을 정규화하고 활성 틱을 1 이상으로 맞춘다. 판정 원 개수는 쓸 때 자른다(AttackDef.UsedCircles).</summary>
        static AttackDef Prepare(AttackDef attack)
        {
            attack.KnockbackDirection = SimMath.Normalize(attack.KnockbackDirection);
            attack.ActiveTicks = SimMath.Max(attack.ActiveTicks, 1);
            return attack;
        }

        /// <summary>입력 기록에 넣어 재생 시 같은 설정인지 확인하는 데 쓴다.</summary>
        public uint ComputeChecksum()
        {
            var h = Hasher.Create();
            Visit(ref h);
            return h.Hash;
        }

        public void Visit<T>(ref T v) where T : struct, IStateVisitor
        {
            v.Begin(nameof(Movement));
            Movement.Visit(ref v);
            v.End();
            v.Begin(nameof(Match));
            Match.Visit(ref v);
            v.End();
            v.Begin(nameof(Combat));
            Combat.Visit(ref v);
            v.End();
            // 기록 호환용 고정값(2026-11-11 폼 전투 제거): 시작 폼 Body(4), P2 시작 폼 Body(4), 시작 보유 폼 0. 2단계(기록 v10)에서 제거.
            v.Value("StartForm", (int)FighterForm.Body);
            v.Value("StartFormP2", (int)FighterForm.Body);
            v.Value("OwnedForms", 0);
            v.Value("LegacyMatch", Rules.LegacyMatch);
            v.Value("AugmentCount", Augments.Length);
            for (int i = 0; i < Augments.Length; i++)
            {
                v.Begin("Augment");
                Augments[i].Visit(ref v);
                v.End();
            }
            v.Value("GuardEnabled", false); // 기록 호환용 고정값
            v.Value(nameof(GrabEnabled), GrabEnabled);
            v.Value("EnergyEnabled", false); // 기록 호환용 고정값
            if (Rules.ReleaseGrabAtBoundary)
                v.Value(nameof(Rules.ReleaseGrabAtBoundary), true);
            if (Rules.LandThrowsAtTopBoundary)
                v.Value(nameof(Rules.LandThrowsAtTopBoundary), true);
            if (Rules.ThrowSlamOnly)
            {
                v.Value(nameof(Rules.ThrowSlamOnly), true);
                // 고정 피해(2026-12-03)는 박힘 규칙에서만 쓰므로 규칙이 켜졌을 때만 해시한다(규칙 없는 기록의 설정 체크섬 유지).
                v.Begin(nameof(Combat.FixedDamage));
                Combat.FixedDamage.Visit(ref v);
                v.End();
            }
            if (Match.PowerCards)
            {
                // 파워업 카드 수치(2026-12-08)는 카드 설정에서만 쓰므로 그때만 해시한다(그 전 기록의 설정 체크섬 유지).
                v.Begin(nameof(Combat.PowerCards));
                Combat.PowerCards.Visit(ref v);
                v.End();
            }
        }
    }
}
