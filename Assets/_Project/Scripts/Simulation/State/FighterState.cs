using System;

namespace Knockbox.Simulation
{
    /// <summary>
    /// 파이터의 행동 상태. Idle~Dash는 이동 규칙이 정하는 상태(조작 가능), 나머지는 전투 상태다.
    /// 경직 계열(Hitstun, GuardStun, Stagger, Recoil)은 StunTicks가 끝날 때까지 조작할 수 없다.
    /// </summary>
    /// <remarks>번호는 체크섬과 기록에 들어간다. 2026-11-11 폼 전투 제거로 빠진 8 Guard, 10 GuardStun, 16 LandingLag, 21 Shoot 자리는 비워 둔다.</remarks>
    public enum ActionState : byte
    {
        Idle = 0,
        Run = 1,
        Airborne = 2,
        WallSlide = 3,
        /// <summary>벽 기어오르기(CR-004: 벽 쪽 + W). 이동 상태다.</summary>
        Climb = 4,
        /// <summary>모서리를 잡고 끌어올라 윗면에 서는 중(CR-004 "영차"). 위치는 정해진 경로를 따른다.</summary>
        Mantle = 5,
        Dash = 6,
        Attack = 7,
        Hitstun = 9,
        /// <summary>비틀거림. 폼 시대에는 패링당한 쪽이 들어갔다. 지금은 들어가는 경로가 없지만 번호·잡기 규칙 호환을 위해 남는다.</summary>
        Stagger = 11,
        /// <summary>클래시 반동.</summary>
        Recoil = 12,
        KO = 13,
        /// <summary>공격 버튼(또는 차징 버튼)을 누르고 있는 동안 충전. 행동 틱이 충전 틱이다.</summary>
        Charge = 14,
        /// <summary>충전을 풀어 날아가는 돌진(박치기).</summary>
        Lunge = 15,
        /// <summary>잡기: 시작 → 활성(잡기 상자) → 헛잡기 후딜. 행동 틱으로 단계를 나눈다.</summary>
        Grab = 17,
        /// <summary>상대를 붙잡고 있음.</summary>
        Holding = 18,
        /// <summary>붙잡혀 있음(움직일 수 없음).</summary>
        Held = 19,
        /// <summary>던져진 상태. 피격 경직과 같은 규칙이고 벽꽝 기준이 낮다.</summary>
        Thrown = 20,
        /// <summary>
        /// 잡기 자세(리워크 2단계, Combat.Grip): 좌클릭을 누르고 있는 동안. 손·상체는 커서(AttackDir)를 향하고 이동키로 천천히 걷는다.
        /// 박치기로 들어온 상대를 받아내 붙잡고, 좌클릭을 떼면 한 걸음 들어가 잡는다. 지운 옛 번호와 겹치지 않게 22를 쓴다.
        /// </summary>
        GripReady = 22,
    }

    /// <summary>
    /// 파이터 한 명의 상태. 배열이나 참조 필드 없이 값만 둔다.
    /// 필드를 추가하면 반드시 Visit에도 추가한다(체크섬 범위 테스트가 잡아낸다).
    /// </summary>
    [Serializable]
    public struct FighterState
    {
        public const int NoBox = -1;
        public const int OnFighter = -2;
        /// <summary>GroundBox: 구조물 강체 위(어느 구조물인지는 OnProp).</summary>
        public const int OnPropBox = -3;
        public const int TimerCap = 1000;

        public Vec2 Position;
        /// <summary>유닛/초.</summary>
        public Vec2 Velocity;
        /// <summary>-1 왼쪽, 1 오른쪽.</summary>
        public sbyte Facing;
        public ActionState Action;
        /// <summary>
        /// 투척 점멸(2026-12-09 카드 5단계): 점멸 대기 중인 투척 묶음에 든 파편 자리 비트(TerrainState.FragmentCapacity 8칸). 던질 때 그때 손을 떠나는(당기는) 파편으로 정하고,
        /// 그 파편이 부서지거나 손에서 떨어지면 뺀다. 대기가 끝나면 0. Action 뒤 정렬 빈자리라 상태 크기(스냅숏)는 그대로이고, 0이 아닐 때만 체크섬에 넣는다(기존 기록 유지).
        /// </summary>
        public byte BlinkShots;
        /// <summary>현재 행동에 들어온 뒤 지난 틱 수.</summary>
        public int ActionTick;
        /// <summary>직전 틱의 버튼. 눌림/뗌 계산용.</summary>
        public InputButtons PrevButtons;

        public bool Grounded;
        /// <summary>딛고 선 지형 상자 번호. NoBox, 또는 상대 머리 위면 OnFighter.</summary>
        public int GroundBox;
        /// <summary>지금 닿은 벽 쪽. -1 왼쪽 벽, 1 오른쪽 벽, 0 없음.</summary>
        public sbyte WallSide;
        /// <summary>마지막으로 닿았던 벽 쪽(벽 코요테용).</summary>
        public sbyte LastWallSide;
        public int TicksSinceGrounded;
        public int TicksSinceWall;

        /// <summary>남은 점프 버퍼 틱. 0이면 없음.</summary>
        public int JumpBuffer;
        /// <summary>점프로 올라가는 중이라 버튼을 떼면 조기 해제 중력을 받는다.</summary>
        public bool JumpCutEligible;
        public int AirJumpsLeft;

        public int DashCharges;
        public int DashCooldown;
        public int DashTicksLeft;
        public Vec2 DashDirection;
        public bool DashFromGround;

        public int WallJumpLockTicks;
        /// <summary>벽 점프 직후 무시하는 입력 방향(떠난 벽 쪽).</summary>
        public sbyte WallJumpLockDirection;
        /// <summary>
        /// 유성화 + 관통 투척(2026-12-08 피드백 "마지막 벽에서 폭발"): 이 비행에서 박힘·폭발을 미루고 뚫고 지나간 벽 수(위 2비트, 최대 3)와
        /// 마지막으로 뚫은 지형 덩어리 자리 + 1(아래 6비트). 같은 덩어리를 여러 번 파도 한 벽으로 센다(카드 연결 규칙의 기록 "뚫은 벽 수").
        /// 비행이 끝나는 곳의 폭발이 벽 수만큼 커진다(TerrainDestruction.ResolveBlasts). 던질 때·폭발할 때·폭발에 맞았을 때 0. 앞 칸 뒤 정렬 빈자리라 상태 크기(스냅숏)는 그대로이고,
        /// 0이 아닐 때만 체크섬에 넣는다(기존 기록 유지).
        /// </summary>
        public byte PierceWalls;
        /// <summary>
        /// 다중 들기(2026-12-08 카드 4단계): 상대가 파편과 한 묶음으로 던져지는 중이면 1. 잡은 쪽이 상대를 든 채 파편과 함께 던지기를 누를 때 정하고,
        /// 붙잡힘·던져짐이 끝나면 0. 1인 동안 같은 묶음의 파편은 이 상대를 맞히지 않는다(같은 묶음끼리는 부딪히지 않음).
        /// PierceWalls 뒤 정렬 빈자리라 상태 크기(스냅숏)는 그대로이고, 0이 아닐 때만 체크섬에 넣는다(기존 기록 유지).
        /// </summary>
        public byte BundleThrown;
        /// <summary>
        /// 투척 점멸(2026-12-09 카드 5단계, 카드 연결 규칙의 기록 "점멸 대기"와 지속 효과 "도착 행동 불가"). 비트 7 점멸 대기(투척 묶음당 하나),
        /// 비트 6 그 묶음에 던진 상대가 들었음, 아래 6비트는 도착 행동 불가의 시작 틱(틱 % 63 + 1, 0은 없음). 길이는 PowerCardParams.BlinkLockTicks라 저장하지 않는다(규칙 11).
        /// 값의 뜻·갱신은 TerrainDestruction.Blink.cs가 맡는다. BundleThrown 뒤 정렬 빈자리라 상태 크기(스냅숏)는 그대로이고, 0이 아닐 때만 체크섬에 넣는다(기존 기록 유지).
        /// </summary>
        public byte Blink;

        public int Health;
        /// <summary>남은 히트스탑 틱. 0보다 크면 이 파이터는 위치, 속도, 행동 타이머가 멈춘다.</summary>
        public int HitstopTicks;
        /// <summary>경직 계열 상태의 남은 틱.</summary>
        public int StunTicks;
        /// <summary>지금 이어지는 연속 명중 횟수. 피격 경직이 풀리면 0.</summary>
        public int ComboHits;
        /// <summary>진행 중인 공격 번호(SimConfig.GetAttack). 공격 중이 아니면 NoAttack.</summary>
        public int AttackId;
        /// <summary>이번 공격이 이미 상대에게 닿았다(한 번 휘두를 때 같은 상대는 한 번만).</summary>
        public bool AttackHasHit;
        /// <summary>이번 공격을 공중에서 시작했다(착지 경직 판정).</summary>
        public bool AttackFromAir;
        /// <summary>마지막으로 가드 비트를 누른 뒤 지난 틱. 가드 기능은 제거됐지만 기록 체크섬 호환을 위해 센다(2단계에서 제거).</summary>
        public int TicksSinceGuardPress;
        /// <summary>히트스탑 동안 새로 누른 버튼. 히트스탑이 끝난 첫 틱에 눌림으로 처리한다.</summary>
        public InputButtons PendingPresses;
        /// <summary>이번 돌진이 지형에 튕긴 횟수.</summary>
        public int LungeBounces;
        /// <summary>남은 몸 충돌 판정 대기 틱(같은 두 파이터 사이 판정은 10틱에 한 번). 두 파이터가 같은 값을 갖는다.</summary>
        public int ContactCooldown;
        /// <summary>붙잡은 쪽이 이번 틱에 던지기로 했다. 상호작용 판정에서 상대에게 적용한다.</summary>
        public bool ThrowPending;
        /// <summary>던질 방향(월드, 단위 벡터).</summary>
        public Vec2 ThrowDirection;
        /// <summary>남은 경계 튕김 면역 틱(CR-002). 면역 동안 경계는 피해 없이 반사 × 0.5.</summary>
        public int BoundaryImmunityTicks;
        /// <summary>서 있는 구조물 강체: 0 없음, 1 + 몸 번호(CP14). 기본값 0이 "없음"이 되도록 1을 더한다.</summary>
        public int OnProp;
        /// <summary>상자 피해 상한(CP16): 첫 상자 피해 뒤 남은 창 틱과 그동안 받은 상자 피해 합.</summary>
        public int BoxDamageTicks;
        public int BoxDamageSum;

        /// <summary>폼 시대의 공격 에너지. 에너지 규칙은 제거됐고 시작값(설정의 Energy.Max)만 기록 체크섬 호환을 위해 남는다(2단계에서 제거).</summary>
        public int Energy;
        /// <summary>증강 획득 목록(CP23). 경기 끝까지 유지.</summary>
        public AugmentState Augments;
        /// <summary>
        /// 조준 공격의 방향(CR-004 몸 폼의 주먹, 단위 벡터). 0이면 바라보는 쪽 기준(이전 공격). 판정 원과 넉백을 이 방향 기준으로 놓는다.
        /// </summary>
        public Vec2 AttackDir;
        /// <summary>주먹 후딜 중 누른 좌클릭을 저장해 둔 남은 틱(CR-004 5.1). 0이면 없음.</summary>
        public int AttackBuffer;
        /// <summary>남은 재그랩 보호 틱(CR-004 5.2). 0보다 크면 잡히지 않는다.</summary>
        public int GrabProtectTicks;
        /// <summary>이번에 날아가는 동안 받은 벽꽝 추가 피해 합(상한 검사용). 회복하면 0.</summary>
        public int SplatDamageTaken;
        /// <summary>붙은 표면(CR-004 7절): SurfaceNone, SurfaceWallRight(오른쪽에 벽), SurfaceWallLeft, SurfaceCeiling.</summary>
        public sbyte Surface;
        /// <summary>붙은 표면이 외곽 프레임인지(달리기는 외곽에서만).</summary>
        public bool SurfaceOuter;
        /// <summary>표면 달리기 방향 기억: +1 반시계(바닥 → 오른벽 위 → 천장 왼쪽 → 왼벽 아래), -1 시계, 0 없음.</summary>
        public sbyte SurfaceCirc;
        /// <summary>직전 틱의 좌우 키 집합(1 A, 2 D, 3 둘 다). 집합이 바뀔 때만 방향을 다시 정한다.</summary>
        public byte SurfaceKeys;
        /// <summary>중력 방향(CR-004 E, SpiderMovement): 0 아래, 1 오른쪽, 2 위, 3 왼쪽.</summary>
        public sbyte GravityDir;
        /// <summary>지금 중력을 준 떠 있는 지형 조각 + 1(0 없음). 같은 조각 안에서 중력이 바뀌면 모서리를 감아 돈다.</summary>
        public int GravityPiece;
        /// <summary>남은 중력장 무시 틱(S로 놓고 떨어진 직후).</summary>
        public int GravityLock;
        /// <summary>모서리 오르기 남은 틱(0이면 아님)과 출발·도착 위치(먼저 위로, 그다음 윗면 쪽으로).</summary>
        public int MantleTicks;
        public Vec2 MantleFrom;
        public Vec2 MantleTo;
        /// <summary>
        /// 결과 공간에서 입장·재등장으로 떨어지는 중(착지 전). 조작을 받지 않고 상대와의 공격·밀어내기 판정에서 빠진다.
        /// 결과 공간 밖에서는 늘 거짓이며, 참일 때만 체크섬에 넣는다(기존 기록·기대 체크섬 유지, 2026-11-16).
        /// </summary>
        public bool Arriving;
        /// <summary>
        /// 리워크(2026-11-26, 잡기 조작): 던지기 피해는 던지는 순간이 아니라 던져진 상태가 끝날 때(경직이 풀리거나 다른 상태로 바뀜) 들어간다.
        /// 그래서 치명적인 던지기도 날아가 벽을 깨고 부딪힌 뒤 KO된다. 0이 아닐 때만 체크섬에 넣는다(기존 기록·기대 체크섬 유지).
        /// 박힘 피해 규칙(RuleSet.ThrowSlamOnly)에서는 박힐 때 줄 피해이고, SlamDirection과 함께 지워진다.
        /// </summary>
        public byte PendingThrowDamage;
        /// <summary>
        /// 리워크(2026-11-26, 잡기 조작): 지금 박치기가 출발한 단계(1·2·3). 출발 뒤 감속해도 벽 파괴 역할(충격 연출·약점·길 열기)이 단계를 따르게 한다.
        /// 잡기 조작에서만 쓰고, 0이 아닐 때만 체크섬에 넣는다(기존 기록 유지).
        /// </summary>
        public byte LungeStage;
        /// <summary>
        /// 헛잡기 후 손을 거두는 남은 틱(2026-12-06, Combat.Grip.WhiffMove). 0보다 크면 잡기 자세·잡기·받아내기·파편 줍기를 할 수 없다(이동·점프·충전은 된다).
        /// LungeStage 뒤 정렬 빈자리에 두어 상태 크기(온라인 스냅숏)가 그대로다. 0이 아닐 때만 체크섬에 넣는다(기존 기록 유지).
        /// </summary>
        public byte GrabLockTicks;
        /// <summary>
        /// 박힘 피해 규칙(2026-12-03, RuleSet.ThrowSlamOnly): 던진 힘이 남은 방향(단위 벡터, 0이면 없음).
        /// 던질 때 정하고, 박혀 피해를 받거나 이 방향 속도가 박힘 기준 아래로 떨어지거나 다른 공격에 맞거나 잡히면 지운다.
        /// 점프·대시 입력은 따로 보지 않는다(속도만 본다). 0이 아닐 때만 체크섬에 넣는다(기존 기록 유지).
        /// </summary>
        public Vec2 SlamDirection;

        public const int NoAttack = -1;
        public const sbyte SurfaceNone = 0;
        public const sbyte SurfaceWallRight = 1;
        public const sbyte SurfaceWallLeft = 2;
        public const sbyte SurfaceCeiling = 3;
        /// <summary>방향을 정할 때만 쓰는 외곽 바닥(붙기 상태가 아니라 서 있음).</summary>
        public const sbyte SurfaceFloor = 4;

        /// <summary>이동 규칙이 행동을 정하는 상태(조작 가능).</summary>
        public readonly bool InMovementState => Action <= ActionState.Dash;

        public readonly bool IsStunned =>
            Action == ActionState.Hitstun || Action == ActionState.Stagger
            || Action == ActionState.Recoil || Action == ActionState.Thrown;

        /// <summary>날아가는 경직(지형에 부딪히면 벽꽝·튕김).</summary>
        public readonly bool IsLaunched => Action == ActionState.Hitstun || Action == ActionState.Thrown;


        public void SetAction(ActionState action)
        {
            if (Action == action)
                return;
            Action = action;
            ActionTick = 0;
        }

        /// <summary>같은 상태라도 처음부터 다시 시작한다(연속 피격 등).</summary>
        public void RestartAction(ActionState action)
        {
            Action = action;
            ActionTick = 0;
        }

        public readonly void Visit<T>(ref T v) where T : struct, IStateVisitor
        {
            v.Value("Position.X", Position.X);
            v.Value("Position.Y", Position.Y);
            v.Value("Velocity.X", Velocity.X);
            v.Value("Velocity.Y", Velocity.Y);
            v.Value(nameof(Facing), (int)Facing);
            v.Value(nameof(Action), (int)Action);
            v.Value(nameof(ActionTick), ActionTick);
            v.Value(nameof(PrevButtons), (int)PrevButtons);
            v.Value(nameof(Grounded), Grounded);
            v.Value(nameof(GroundBox), GroundBox);
            v.Value(nameof(WallSide), (int)WallSide);
            v.Value(nameof(LastWallSide), (int)LastWallSide);
            v.Value(nameof(TicksSinceGrounded), TicksSinceGrounded);
            v.Value(nameof(TicksSinceWall), TicksSinceWall);
            v.Value(nameof(JumpBuffer), JumpBuffer);
            v.Value(nameof(JumpCutEligible), JumpCutEligible);
            v.Value(nameof(AirJumpsLeft), AirJumpsLeft);
            v.Value(nameof(DashCharges), DashCharges);
            v.Value(nameof(DashCooldown), DashCooldown);
            v.Value(nameof(DashTicksLeft), DashTicksLeft);
            v.Value("DashDirection.X", DashDirection.X);
            v.Value("DashDirection.Y", DashDirection.Y);
            v.Value(nameof(DashFromGround), DashFromGround);
            v.Value(nameof(WallJumpLockTicks), WallJumpLockTicks);
            v.Value(nameof(WallJumpLockDirection), (int)WallJumpLockDirection);
            v.Value("DropThroughTicks", 0); // 기록 호환용 고정값(2026-11-28 가시·단방향 발판·튕김판 삭제, 정리 2단계에서 제거)
            v.Value("DropThroughBox", NoBox);
            v.Value(nameof(Health), Health);
            v.Value(nameof(HitstopTicks), HitstopTicks);
            v.Value(nameof(StunTicks), StunTicks);
            v.Value(nameof(ComboHits), ComboHits);
            v.Value(nameof(AttackId), AttackId);
            v.Value(nameof(AttackHasHit), AttackHasHit);
            v.Value(nameof(AttackFromAir), AttackFromAir);
            v.Value("ParryTicks", 0); // 기록 호환용 고정값(폼 시대 패링 구간, 2단계에서 제거)
            v.Value(nameof(TicksSinceGuardPress), TicksSinceGuardPress);
            v.Value(nameof(PendingPresses), (int)PendingPresses);
            v.Value(nameof(LungeBounces), LungeBounces);
            v.Value(nameof(ContactCooldown), ContactCooldown);
            v.Value(nameof(ThrowPending), ThrowPending);
            v.Value("ThrowDirection.X", ThrowDirection.X);
            v.Value("ThrowDirection.Y", ThrowDirection.Y);
            v.Value("SpikeImmunityTicks", 0); // 기록 호환용 고정값(2026-11-28 가시·단방향 발판·튕김판 삭제, 정리 2단계에서 제거)
            v.Value(nameof(BoundaryImmunityTicks), BoundaryImmunityTicks);
            v.Value(nameof(OnProp), OnProp);
            v.Value(nameof(BoxDamageTicks), BoxDamageTicks);
            v.Value(nameof(BoxDamageSum), BoxDamageSum);
            v.Value("Form", (int)FighterForm.Body); // 기록 호환용 고정값(2026-11-11 폼 전투 제거, 2단계에서 제거)
            v.Value("OwnedForms", 16); // 기록 호환용 고정값(몸 폼 비트 1 << 4)
            v.Value(nameof(Energy), Energy);
            v.Value("EnergyRegenDelay", 0); // 기록 호환용 고정값(2단계에서 제거)
            v.Value("ActionPaid", false); // 기록 호환용 고정값(2단계에서 제거)
            v.Value("ShotPending", false); // 기록 호환용 고정값(폼 시대 바위 발사)
            v.Begin(nameof(Augments));
            Augments.Visit(ref v);
            v.End();
            v.Value("ShotDirection.X", 0f); // 기록 호환용 고정값
            v.Value("ShotDirection.Y", 0f);
            v.Value("AttackDir.X", AttackDir.X);
            v.Value("AttackDir.Y", AttackDir.Y);
            v.Value(nameof(AttackBuffer), AttackBuffer);
            v.Value(nameof(GrabProtectTicks), GrabProtectTicks);
            v.Value(nameof(SplatDamageTaken), SplatDamageTaken);
            v.Value(nameof(Surface), (int)Surface);
            v.Value(nameof(SurfaceOuter), SurfaceOuter);
            v.Value(nameof(SurfaceCirc), (int)SurfaceCirc);
            v.Value(nameof(SurfaceKeys), (int)SurfaceKeys);
            v.Value(nameof(GravityDir), (int)GravityDir);
            v.Value(nameof(GravityPiece), GravityPiece);
            v.Value(nameof(GravityLock), GravityLock);
            v.Value(nameof(MantleTicks), MantleTicks);
            v.Value("MantleFrom.X", MantleFrom.X);
            v.Value("MantleFrom.Y", MantleFrom.Y);
            v.Value("MantleTo.X", MantleTo.X);
            v.Value("MantleTo.Y", MantleTo.Y);
            if (Arriving)
                v.Value(nameof(Arriving), true);
            if (PendingThrowDamage != 0)
                v.Value(nameof(PendingThrowDamage), (int)PendingThrowDamage);
            if (LungeStage != 0)
                v.Value(nameof(LungeStage), (int)LungeStage);
            if (GrabLockTicks != 0)
                v.Value(nameof(GrabLockTicks), (int)GrabLockTicks);
            if (PierceWalls != 0)
                v.Value(nameof(PierceWalls), (int)PierceWalls);
            if (BundleThrown != 0)
                v.Value(nameof(BundleThrown), (int)BundleThrown);
            if (Blink != 0)
                v.Value(nameof(Blink), (int)Blink);
            if (BlinkShots != 0)
                v.Value(nameof(BlinkShots), (int)BlinkShots);
            if (SlamDirection.X != 0f || SlamDirection.Y != 0f)
            {
                v.Value("SlamDirection.X", SlamDirection.X);
                v.Value("SlamDirection.Y", SlamDirection.Y);
            }
        }
    }
}
