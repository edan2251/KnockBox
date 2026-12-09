using System;

namespace Knockbox.Simulation
{
    /// <summary>
    /// SimConfig.GetAttack의 공격 번호. 0~3은 폼 시대의 시험 공격·휘두르기 번호였고, 5·6은 2026-12-03에 지운 무기(프라이팬·권총) 번호였다
    /// (번호는 체크섬에 들어가므로 비워 둔다).
    /// </summary>
    public static class AttackIds
    {
        /// <summary>몸 폼의 주먹(CR-004). 판정 원은 조준 방향(AttackDir) 기준으로 놓인다.</summary>
        public const int Punch = 4;
    }

    /// <summary>
    /// 몸 폼: 현재는 Attack 탭 = 주먹, 홀드 = 박치기(CombinedAttackInput).
    /// 구 기록의 별도 Charge 버튼과 대시가 있던 탭/홀드도 각각 유지한다. TapHoldTicks 뒤부터 박치기 충전을 센다.
    /// 기본값(0)은 몸 폼이 없는 설정이다(BrawlParams.Combat가 채운다).
    /// </summary>
    [Serializable]
    public struct BodyParams
    {
        /// <summary>새 Brawl 조작: Attack은 펀치, Charge는 박치기. false는 기존 입력 기록의 탭/홀드 규칙.</summary>
        public bool SeparateChargeInput;
        /// <summary>현재 좌클릭 탭/홀드: 무기도 짧게 떼면 사용하며 대시는 비활성화. false면 이전 기록 규칙.</summary>
        public bool CombinedAttackInput;
        /// <summary>박치기 준비 시간 T(틱), 구 입력의 탭/홀드 임계. 기본 8.</summary>
        public int TapHoldTicks;
        /// <summary>준비 T 뒤 실제로 충전해야 하는 최소 틱. 미달 해제는 취소하며, 0은 이전 기록의 즉시 돌진 규칙.</summary>
        public int MinLungeChargeTicks;
        /// <summary>주먹 후딜 중 누른 좌클릭을 저장해 두는 틱.</summary>
        public int PunchBufferTicks;
        public AttackDef Punch;
        /// <summary>잡은 상태(Holding)의 최대 이동 속도(5.2 "이동은 느리게").</summary>
        public float HoldMoveSpeed;
        /// <summary>벽꽝 추가 피해 = 충돌 속도 × 이 값(반올림). 던지기 기본 피해(Grab.ThrowDamage)와 따로.</summary>
        public float SplatDamagePerSpeed;
        /// <summary>한 번 날아가는 동안(회복 전까지) 받는 벽꽝 추가 피해 합의 상한.</summary>
        public int SplatDamageMax;
        /// <summary>벽꽝 경직(고정, 누적하지 않고 남은 경직과 큰 쪽).</summary>
        public int SplatHitstun;
        /// <summary>던져지거나 벽꽝을 맞고 회복한 뒤 잡히지 않는 틱(재그랩 보호).</summary>
        public int RegrabProtectTicks;
        /// <summary>잡은 상태의 점프 속도(0이면 점프 불가).</summary>
        public float HoldJumpSpeed;
        /// <summary>던져진 상태의 중력 배율(일직선으로 멀리 날아가게).</summary>
        public float ThrownGravityScale;
        /// <summary>받아내기 성공 뒤 자동 던짐 전 두 파이터 히트스탑(패링 느낌의 정지).</summary>
        public int CatchHitstop;
        /// <summary>표면 이동 실험(7절): 0 끔, 1 = D(붙기만), 2 = E(붙기 + 외곽 표면 달리기).</summary>
        public int SurfaceMode;
        /// <summary>붙은 채 표면 쪽으로 미는 속도(접촉 유지용, D 모드).</summary>
        public float SurfaceHoldPush;
        /// <summary>E: 떠 있는 지형 중력장 반경(몸 상자와 지형 사이 틈).</summary>
        public float FieldRadius;
        /// <summary>E: S로 놓고 떨어진 뒤 중력장·붙기를 무시하는 틱.</summary>
        public int SurfaceReleaseTicks;
        /// <summary>벽 기어오르기 속도(0이면 끔). 벽 쪽 + W.</summary>
        public float ClimbSpeed;
        /// <summary>모서리 잡기: 지형 윗면이 머리 위 이만큼 안에 있으면 잡고 올라간다.</summary>
        public float LedgeReach;
        /// <summary>모서리 오르기에 걸리는 틱(앞 60%는 위로, 나머지는 윗면 쪽으로).</summary>
        public int MantleTicks;

        public readonly bool Enabled => TapHoldTicks > 0;

        /// <summary>주먹: 선딜 3 / 활성 3 / 후딜 10, 데미지 8, 넉백 12(조준 방향에서 위로 20°).</summary>
        public static BodyParams Default => new BodyParams
        {
            TapHoldTicks = 8,
            PunchBufferTicks = 6,
            Punch = new AttackDef
            {
                StartupTicks = 3,
                ActiveTicks = 3,
                RecoveryTicks = 10,
                Damage = 8,
                KnockbackStrength = 12f,
                KnockbackDirection = new Vec2(0.9396926f, 0.34202015f),
                CircleCount = 2,
                Circle0 = new HitCircle(new Vec2(0.5f, 0f), new Vec2(1.0f, 0f), 0.3f),
                Circle1 = new HitCircle(new Vec2(0.35f, 0f), new Vec2(0.65f, 0f), 0.22f),
            },
            HoldMoveSpeed = 2.5f,
            SplatDamagePerSpeed = 0.5f,
            SplatDamageMax = 12,
            SplatHitstun = 18,
            RegrabProtectTicks = 45,
            HoldJumpSpeed = 12f,
            ThrownGravityScale = 0.2f,
            CatchHitstop = 8,
            SurfaceMode = 0,
            SurfaceHoldPush = 1f,
            FieldRadius = 2f,
            SurfaceReleaseTicks = 20,
            ClimbSpeed = 0f,
            LedgeReach = 0.45f,
            MantleTicks = 15,
        };

        public readonly void Visit<T>(ref T v) where T : struct, IStateVisitor
        {
            // false일 때는 기존 기록의 설정 체크섬을 그대로 유지한다.
            if (SeparateChargeInput)
                v.Value(nameof(SeparateChargeInput), true);
            if (CombinedAttackInput)
                // Hasher는 필드 이름을 해시하지 않는다. 별도 차징의 bool 1과 다른 바이트열이어야 한다.
                v.Value(nameof(CombinedAttackInput), 2);
            if (MinLungeChargeTicks > 0)
                v.Value(nameof(MinLungeChargeTicks), MinLungeChargeTicks);
            v.Value(nameof(TapHoldTicks), TapHoldTicks);
            v.Value(nameof(PunchBufferTicks), PunchBufferTicks);
            v.Begin(nameof(Punch));
            Punch.Visit(ref v);
            v.End();
            v.Value(nameof(HoldMoveSpeed), HoldMoveSpeed);
            v.Value(nameof(SplatDamagePerSpeed), SplatDamagePerSpeed);
            v.Value(nameof(SplatDamageMax), SplatDamageMax);
            v.Value(nameof(SplatHitstun), SplatHitstun);
            v.Value(nameof(RegrabProtectTicks), RegrabProtectTicks);
            v.Value(nameof(HoldJumpSpeed), HoldJumpSpeed);
            v.Value(nameof(ThrownGravityScale), ThrownGravityScale);
            v.Value(nameof(CatchHitstop), CatchHitstop);
            v.Value(nameof(SurfaceMode), SurfaceMode);
            v.Value(nameof(SurfaceHoldPush), SurfaceHoldPush);
            v.Value(nameof(FieldRadius), FieldRadius);
            v.Value(nameof(SurfaceReleaseTicks), SurfaceReleaseTicks);
            v.Value(nameof(ClimbSpeed), ClimbSpeed);
            v.Value(nameof(LedgeReach), LedgeReach);
            v.Value(nameof(MantleTicks), MantleTicks);
        }
    }

    /// <summary>
    /// 리워크 2단계 조작(2026-11-23): 좌클릭 = 잡기 자세·잡기·던지기, 우클릭 = 차징 박치기, 주먹 없음.
    /// 좌클릭을 누르면 잡기 자세(GripReady), 떼면 조준 쪽으로 한 걸음 들어가 잡는다. 자세 중 박치기로 들어온 상대는 받아내 붙잡는다.
    /// 붙잡은 뒤에는 새로 누른 좌클릭으로 조준 쪽에 던진다. 꺼져 있으면(기본) 설정 체크섬에 들어가지 않아 예전 기록·설정이 그대로다.
    /// 수치는 플레이로 정할 임시값이다.
    /// </summary>
    [Serializable]
    public struct GripParams
    {
        public bool Enabled;
        /// <summary>잡기 자세에서 걷는 최대 속도.</summary>
        public float ReadyMoveSpeed;
        /// <summary>자세에 들어간 뒤 받아내기가 켜지기까지의 틱(누르자마자 받는 것을 막는 짧은 준비).</summary>
        public int ReadyStartupTicks;
        /// <summary>자세를 유지할 수 있는 최대 틱. 넘으면 그대로 잡기를 시도한다. 0이면 제한 없음.</summary>
        public int ReadyMaxTicks;
        /// <summary>좌클릭을 떼며 들어가는 한 걸음의 시작 속도(땅에서만, 조준의 좌우 쪽).</summary>
        public float StepSpeed;
        /// <summary>
        /// 우클릭 박치기 단계(2026-11-24): 누른 뒤 Stage1Ticks 전에 떼면 취소, 그 뒤 Stage2·Stage3Ticks를 넘긴 단계의 속도로 출발한다.
        /// 단계가 연속 속도가 아니라 끊긴 값이라 손으로 고를 수 있고, AutoReleaseTicks까지 누르고 있으면 3단으로 나간다.
        /// </summary>
        public int Stage1Ticks;
        public int Stage2Ticks;
        public int Stage3Ticks;
        public int AutoReleaseTicks;
        public float Stage1Speed;
        public float Stage2Speed;
        public float Stage3Speed;
        /// <summary>
        /// 정사각 슬라임 조작(2026-11-26, 연습 빌드 참고본을 경기 구조에 맞춰 옮김). 켜면 잡기 자세·잡기 중에도 달리기·점프 그대로 움직이고,
        /// 잡기 후딜·박치기 중에 누른 좌클릭을 잠깐 기억했다가 이어 주며, 붙잡은 상대는 조준을 따라 몸 둘레를 돌고 그 자리에서 던진다.
        /// 땅에서 S + A/D는 최고 속도의 75%로 걷는다. 꺼져 있으면(기본) 설정 체크섬에 들어가지 않아 지금까지의 Grip 설정·기록이 그대로다.
        /// </summary>
        public bool SlimeHandling;
        /// <summary>
        /// 헛잡기 후 이동(2026-12-06 사용자 결정, 슬라임 조작 위에서만 켠다). 잡기 판정 구간이 끝나면 바로 이동 상태로 돌아가 달리기·점프·방향 전환·박치기 충전이 된다.
        /// 손을 거두는 Grab.WhiffRecoveryTicks 동안(FighterState.GrabLockTicks)은 잡기 자세·잡기·받아내기·파편 줍기만 막고, 그동안 누른 좌클릭은 지금처럼 잠깐 기억했다 이어 준다.
        /// 꺼져 있으면(기본) 설정 체크섬에 들어가지 않아 예전 기록은 예전 후딜 규칙(미끄러지며 멈춤)으로 재생된다.
        /// </summary>
        public bool WhiffMove;
        /// <summary>
        /// 상대·파편 같은 기준 잡기(2026-12-06 사용자 결정, 슬라임 조작 위에서만 켠다). 파편도 누르는 순간이 아니라 잡기 판정 구간에 상대와 같은 기준으로 고른다.
        /// 잡기 상자 안에서 조준선이 몸에 닿는 대상(직접)이 먼저, 둘 다면 손에 먼저 닿는(조준선 위로 가까운) 쪽. 직접이 없으면 조준선에서 AssistSlope 기울기만큼 벌린 범위(보정),
        /// 그 범위에도 없으면 잡지 못한다. 꺼져 있으면(기본) 설정 체크섬에 들어가지 않는다.
        /// </summary>
        public bool SharedReach;
        /// <summary>보정 범위: 조준선에서 떨어진 거리 ÷ 조준선 위 거리의 한도(0.2 ≈ 좌우 11°, 조준 2칸).</summary>
        public float AssistSlope;

        // 2026-12-09 0.3.0 QA 반영(사용자 결정). 잡기 수정(SharedReach) 위에서만 켜고, 켜졌을 때만 체크섬에 넣어 그 전 기록·설정은 그대로다.
        /// <summary>
        /// 누를 때 잡기: 잡기 자세 ReadyStartupTicks째 틱에 한 번, 떼서 잡기와 같은 상자·ClassifyReach·파편 고르기로 판정한다(사건 "잡기 판정").
        /// 잡으면 들기(떼도 들고 있고 새로 누르면 던짐), 못 잡으면 자세가 그대로 이어지고 벌칙이 없다.
        /// </summary>
        public bool PressGrab;
        /// <summary>
        /// 타이밍 받아내기: 잡기 자세 유지 중의 자동 받아내기(IsCatchReady)를 없애고, 떼서 잡기의 CatchFromTick ~ 판정 끝 틱과
        /// 누를 때 잡기의 판정 틱에만 날아오는 박치기를 받아낸다. 받아낸 뒤는 지금처럼 들기.
        /// </summary>
        public bool TimedCatch;
        /// <summary>떼서 잡기에서 받아내기가 켜지는 틱(뗀 틱 0부터). TimedCatch일 때만 쓴다.</summary>
        public int CatchFromTick;
        /// <summary>싹쓸이 잡기 판정 구간: 잡기 판정 구간(누를 때는 자세의 같은 길이) 내내, 반경이 가득 → 몸 가장자리로 줄며 처음 무언가 닿는 틱에 모두 잡는다.</summary>
        public bool SweepWindow;
        /// <summary>돌진 잡기 안 A: 경로에서 처음 닿은 유효 대상 하나를 잡고 그 자리에서 돌진을 끝낸다. 싹쓸이는 첫 접촉 틱에 그 자리에서 한 번.</summary>
        public bool LungeGrabFirst;
        /// <summary>
        /// 싹쓸이 한 번(2026-12-09 사용자 결정): 잡기를 누른 채 누를 때 잡기의 판정(자세 ReadyStartupTicks째)을 지난 뒤 떼면, 뗀 잡기는
        /// 잡기 판정만 하고 싹쓸이 구간을 다시 열지 않는다(한 번 누름에 싹쓸이 판정 한 번). 누를 때 잡기 판정 전에 떼면 뗀 잡기가 싹쓸이한다.
        /// </summary>
        public bool SweepOncePerPress;
        /// <summary>
        /// "던져진 비행" 판정(벽 파괴·파편 생성·관통·점멸 첫 충돌)을 행동(Thrown)이 아니라 던진 힘(ThrowSlamArmed) 기준으로 본다.
        /// 그리고 조작이 돌아온 뒤 공중 점프를 하면 던진 방향 속도를 ThrownAirJumpKeep배로 줄인다.
        /// </summary>
        public bool ThrowFlightArmed;
        public float ThrownAirJumpKeep;

        public static GripParams Default => new GripParams
        {
            Enabled = true,
            ReadyMoveSpeed = 4.5f,
            ReadyStartupTicks = 3,
            ReadyMaxTicks = 0,
            StepSpeed = 9f,
            Stage1Ticks = 14,
            Stage2Ticks = 26,
            Stage3Ticks = 46,
            AutoReleaseTicks = 90,
            Stage1Speed = 30f,
            Stage2Speed = 35f,
            Stage3Speed = 41f,
        };

        public readonly void Visit<T>(ref T v) where T : struct, IStateVisitor
        {
            // Hasher는 이름을 해시하지 않는다. 다른 조건부 묶음과 겹치지 않는 표지값.
            v.Value(nameof(Enabled), 0x6721);
            v.Value(nameof(ReadyMoveSpeed), ReadyMoveSpeed);
            v.Value(nameof(ReadyStartupTicks), ReadyStartupTicks);
            v.Value(nameof(ReadyMaxTicks), ReadyMaxTicks);
            v.Value(nameof(StepSpeed), StepSpeed);
            v.Value(nameof(Stage1Ticks), Stage1Ticks);
            v.Value(nameof(Stage2Ticks), Stage2Ticks);
            v.Value(nameof(Stage3Ticks), Stage3Ticks);
            v.Value(nameof(AutoReleaseTicks), AutoReleaseTicks);
            v.Value(nameof(Stage1Speed), Stage1Speed);
            v.Value(nameof(Stage2Speed), Stage2Speed);
            v.Value(nameof(Stage3Speed), Stage3Speed);
            // 켜졌을 때만 해시한다(꺼진 슬라임 조작은 지금까지의 Grip 설정 체크섬 그대로). 다른 조건부 값과 겹치지 않는 표지값.
            if (SlimeHandling)
                v.Value(nameof(SlimeHandling), 0x5113);
            // 2026-12-06 잡기 수정: 켜졌을 때만 해시한다(그 전 기록·설정 체크섬 그대로). 다른 조건부 값과 겹치지 않는 표지값.
            if (WhiffMove)
                v.Value(nameof(WhiffMove), 0x3A51);
            if (SharedReach)
                v.Value(nameof(SharedReach), 0x3A52);
            // 보정 기울기는 켜졌거나 0이 아니면 넣는다(설정에 다른 값이 있으면 체크섬도 달라야 한다. 예전 설정은 0이라 그대로).
            if (SharedReach || AssistSlope != 0f)
                v.Value(nameof(AssistSlope), AssistSlope);
            // 2026-12-09 0.3.0 QA 반영: 켜졌을 때만 해시한다(그 전 기록·설정 체크섬 그대로). 다른 조건부 값과 겹치지 않는 표지값.
            if (PressGrab)
                v.Value(nameof(PressGrab), 0x3A53);
            if (TimedCatch)
            {
                v.Value(nameof(TimedCatch), 0x3A54);
                v.Value(nameof(CatchFromTick), CatchFromTick);
            }
            if (SweepWindow)
                v.Value(nameof(SweepWindow), 0x3A55);
            if (LungeGrabFirst)
                v.Value(nameof(LungeGrabFirst), 0x3A56);
            if (SweepOncePerPress)
                v.Value(nameof(SweepOncePerPress), 0x3A58);
            if (ThrowFlightArmed)
            {
                v.Value(nameof(ThrowFlightArmed), 0x3A57);
                v.Value(nameof(ThrownAirJumpKeep), ThrownAirJumpKeep);
            }
        }
    }

    /// <summary>
    /// 경계 구조 튕김(2026-11-26 Rescue Pop): 경기장 밖으로 나가면 속도와 상관없는 고정 피해 Damage, 짧은 히트스탑 Hitstop만(경직 없음),
    /// 아래 경계는 일정한 속도 PopSpeed로 위로, 좌우 경계는 안쪽으로 InwardSpeed(+ 살짝 위로 SideLiftSpeed, 2026-11-28) 튕기고 곧바로 공중 조작(공중 점프·대시 회복), 피해 면역 ImmunityTicks,
    /// 면역 중 다시 닿으면 피해 없이 다시 띄움. 위 경계는 경계 피해 없이 TopPushSpeed로 밀어 내린다. 던져진 몸의 명중 시점은 경기 규칙에 따른다.
    /// 켜지면(파괴 지형 경기) 기존 경계 튕김 대신 쓴다.
    /// 꺼져 있으면(기본) 설정 체크섬에 들어가지 않는다.
    /// </summary>
    [Serializable]
    public struct BoundaryRescueParams
    {
        public bool Enabled;
        public int Damage;
        public float PopSpeed;
        /// <summary>좌우 경계에서 안쪽으로 튕기는 가로 속도(2026-11-28: 6 → 18, 아래 경계의 PopSpeed 높이와 비슷한 거리를 날아간다).</summary>
        public float InwardSpeed;
        public float TopPushSpeed;
        /// <summary>좌우 경계에서 튕길 때 함께 주는 작은 위쪽 속도(바로 떨어지지 않고 살짝 호를 그리게, 2026-11-28).</summary>
        public float SideLiftSpeed;
        /// <summary>
        /// 구조물(물리 상자·연결된 상자)과 지형 조각은 경계에 막히거나 부스러지지 않고 경기장 밖으로 날아간다(2026-11-28 사용자 요청).
        /// 경기장 끝에서 ObjectExitMargin 넘게 옆·아래로 나간 몸은 거둔다(PropPhysics.RetireOutside, 조각은 TerrainDestruction이 거둠). 위로 나간 몸은 중력으로 돌아온다.
        /// </summary>
        public bool ObjectsLeave;
        public int Hitstop;
        public int ImmunityTicks;

        public static BoundaryRescueParams Default => new BoundaryRescueParams
        {
            Enabled = true,
            Damage = 5,
            PopSpeed = 28f,
            InwardSpeed = 18f,
            TopPushSpeed = 6f,
            SideLiftSpeed = 8f,
            ObjectsLeave = true,
            Hitstop = 4,
            ImmunityTicks = 60,
        };

        public readonly void Visit<T>(ref T v) where T : struct, IStateVisitor
        {
            v.Value(nameof(Enabled), Enabled);
            v.Value(nameof(Damage), Damage);
            v.Value(nameof(PopSpeed), PopSpeed);
            v.Value(nameof(InwardSpeed), InwardSpeed);
            v.Value(nameof(TopPushSpeed), TopPushSpeed);
            v.Value(nameof(SideLiftSpeed), SideLiftSpeed);
            v.Value(nameof(ObjectsLeave), ObjectsLeave);
            v.Value(nameof(Hitstop), Hitstop);
            v.Value(nameof(ImmunityTicks), ImmunityTicks);
        }
    }

    /// <summary>
    /// 고정 피해(2026-12-03 사용자 결정): 박힘 규칙(<see cref="RuleSet.ThrowSlamOnly"/>)이 켜진 경기에서 체력 손실을 단계·종류별 고정값으로 정한다.
    /// 박힘 Slam, 박치기 1·2·3단 Lunge1·Lunge2·Lunge3, 파편 명중 Fragment. 거리·속도와 상관없이 이 값만큼 체력이 깎인다.
    /// 밀려나는 힘·경직·히트스탑·타격 연출은 예전처럼 속도·크기로 계산한 "타격 세기"를 쓴다(손맛 유지).
    /// 규칙이 꺼진 설정에서는 쓰지 않고 설정 체크섬에도 들어가지 않는다(<see cref="SimConfig"/>의 Visit에서 규칙이 켜졌을 때만 해시).
    /// </summary>
    [Serializable]
    public struct FixedDamageParams
    {
        public int Slam;
        public int Lunge1;
        public int Lunge2;
        public int Lunge3;
        public int Fragment;

        public static FixedDamageParams Default => new FixedDamageParams
        {
            Slam = 12,
            Lunge1 = 6,
            Lunge2 = 8,
            Lunge3 = 12,
            Fragment = 8,
        };

        /// <summary>박치기 단계(1~3)의 고정 피해. 단계가 0이면 -1(고정값 없음).</summary>
        public readonly int ForLungeStage(int stage)
        {
            if (stage <= 0) return -1;
            if (stage >= 3) return Lunge3;
            return stage == 2 ? Lunge2 : Lunge1;
        }

        public readonly void Visit<T>(ref T v) where T : struct, IStateVisitor
        {
            v.Value(nameof(Slam), Slam);
            v.Value(nameof(Lunge1), Lunge1);
            v.Value(nameof(Lunge2), Lunge2);
            v.Value(nameof(Lunge3), Lunge3);
            v.Value(nameof(Fragment), Fragment);
        }
    }

    /// <summary>
    /// 파워업 카드 8종의 효과 수치(2026-12-08 카드 개발 1단계, 플레이테스트로 조정할 시작값).
    /// 카드 수치는 판정에 들어가므로 설정 체크섬에 묶어야 하는데, 기존 FixedDamageParams처럼 이 묶음도 CombatParams.Visit에는 넣지 않고
    /// SimConfig.Visit이 파워업 카드 설정(<see cref="MatchParams.PowerCards"/>)이 켜졌을 때만 해시한다(그 전 기록의 설정 체크섬 유지).
    /// 값은 CardCollectionRules.Apply(powerCards: true)가 채운다. 튜닝 에셋을 거치지 않으므로 기본값 0은 "카드 효과 없음"이다.
    /// </summary>
    [Serializable]
    public struct PowerCardParams
    {
        /// <summary>거대화 1장·2장의 최대 체력(기본 최대 체력 대신). 몸 크기는 바꾸지 않는다(2026-12-08 사용자 결정).</summary>
        public int GiantMaxHealth1;
        public int GiantMaxHealth2;
        /// <summary>
        /// 거대화의 무게감(2026-12-08 카드 2단계). 받는 밀림 배율(박치기·파편·구조물에 맞아 날아가는 속도, 경직 시간은 그대로),
        /// 땅에서 가속·감속 배율, 최고 이동 속도 배율, 떨어질 때 중력 배율. 던져질 때 날아가는 속도·점프 높이·박치기 속도는 그대로다. 0은 효과 없음.
        /// </summary>
        public float GiantKnockback1;
        public float GiantKnockback2;
        public float GiantGroundAccel1;
        public float GiantGroundAccel2;
        public float GiantRunSpeed1;
        public float GiantRunSpeed2;
        public float GiantFallGravity1;
        public float GiantFallGravity2;
        /// <summary>
        /// 파편 채굴(2026-12-08 카드 2단계, 같은 날 피드백 "파괴된 만큼"): 3단 박치기가 떼어 낸 보로노이 칸마다 하나씩 부스러기 대신 주울 수 있는 조각으로 남긴다.
        /// 한 번에 남기는 최대 수(1장·2장, 큰 칸부터). 조각 자리는 모두 8개라 넘치면 가장 오래 쉰 조각이 자리를 내준다.
        /// </summary>
        public int MineShards1;
        public int MineShards2;
        /// <summary>
        /// 파워업 카드 경기에서 구멍(원래 지형 자리) 안에 멈춘 조각이 부서지기까지 생긴 뒤 지나야 하는 틱(2026-12-08 피드백: 곧 부서짐).
        /// 그 전 설정은 이 값 없이 예전 기준이다.
        /// </summary>
        public int RestCrumbleTicks;
        /// <summary>
        /// 팽창 파편(2026-12-08 카드 2단계, 같은 날 피드백으로 단계별 확대·피해): 던지는 속도 배율(던진 사람이 카드를 가졌을 때),
        /// 한 단계 커지는 비행 틱(1장·2장), 단계마다 더하는 크기 배율과 체력 피해. 크기 = 1 + 단계 × SwellStepScale,
        /// 피해 = 파편 고정 피해 + 단계 × SwellStepDamage. 상한 없이 날아가는 동안 계속 커진다(비행은 ShotMaxTicks까지).
        /// </summary>
        public float SwellSpeed;
        public int SwellStepTicks1;
        public int SwellStepTicks2;
        public float SwellStepScale;
        public int SwellStepDamage;
        /// <summary>
        /// 유성화(2026-12-08 카드 3단계): 던진 상대가 박히는 순간, 던진 파편이 지형에 닿거나 상대를 직접 맞힌 순간 그 자리에서 한 번 폭발한다.
        /// 폭발 피해(체력, 박힘·직격 피해에 더함), 폭발 반경(1장·2장, 칸 단위), 반경 안 상대를 밀어내는 넉백(박힘·직격으로 이미 맞은 상대는 밀지 않음).
        /// 반경 안 지형 칸은 부스러기로 부서진다. 던진 사람은 면역. 고정 피해 묶음(FixedDamageParams)에 두지 않은 이유: 그 묶음은 박힘 규칙 설정마다
        /// 해시되므로 필드를 더하면 카드 전 기록의 설정 체크섬이 바뀐다. 이 묶음은 파워업 설정에서만 해시된다.
        /// </summary>
        public int MeteorDamage;
        public float MeteorRadius1;
        public float MeteorRadius2;
        public float MeteorKnockback;
        /// <summary>
        /// 관통 투척(2026-12-08 카드 3단계): 던진 상대·파편이 지나는 길의 부술 수 있는 지형을 연달아 뚫는다. 통로 폭 배율(1장·2장).
        /// 던져진 상대는 몸 통로(몸 반 크기) × 배율, 파편은 판정 반지름 × 배율에 걸친 칸을 떼어 낸다. 0은 효과 없음.
        /// </summary>
        public float PierceWidth1;
        public float PierceWidth2;
        /// <summary>
        /// 유성화 폭발 키우기(2026-12-08 피드백, 카드 시너지): 관통 투척과 함께면 폭발을 비행이 끝나는 곳으로 미루고, 그때까지 뚫은 벽(지형 덩어리)마다
        /// 반경 +MeteorWallRadius·피해 +MeteorWallDamage(최대 MeteorWallsMax개, 파편은 3개까지 센다). 팽창 파편과 함께면 팽창 단계마다 반경 +MeteorSwellRadius.
        /// 합친 반경은 MeteorRadiusMax까지(Main 36×20 맵을 한 번에 날리지 않게). 모두 플레이테스트로 정할 시작값.
        /// </summary>
        public float MeteorWallRadius;
        public int MeteorWallDamage;
        public int MeteorWallsMax;
        public float MeteorSwellRadius;
        public float MeteorRadiusMax;
        /// <summary>
        /// 싹쓸이 잡기(2026-12-08 카드 4단계): 잡기 판정 첫 틱에 몸 가장자리에서 이 거리(칸, 1장·2장) 안의 상대와 주인 없는 바닥 파편을 모두 잡는다.
        /// 거리는 몸 중심 사이에서 두 반 크기(상대는 몸, 파편은 꼭짓점 거리)를 뺀 값이다. 0은 효과 없음.
        /// </summary>
        public float SweepRadius1;
        public float SweepRadius2;
        /// <summary>
        /// 돌진 잡기(2026-12-08 카드 4단계): 박치기 출발 속도 배율(1장·2장)과, 몸 반 크기에 더하는 포획 여유(칸). 경로가 이 폭 안에 닿은 상대·파편을 잡는다.
        /// </summary>
        public float LungeGrabSpeed1;
        public float LungeGrabSpeed2;
        public float LungeGrabReach;
        /// <summary>
        /// 다중 들기(2026-12-08 카드 4단계 기반): 여럿을 들 때 몸 둘레에서 서로 벌려 드는 간격(64방향 칸, 순서마다)과,
        /// 한 번에 던질 때 조준에서 벌어지는 부채꼴의 최대 칸(1칸 = 5.625도). 순서는 든 상대 → 파편 자리 순이다.
        /// </summary>
        public int HoldSpreadSteps;
        public int HoldThrowFanSteps;
        /// <summary>
        /// 투척 점멸(2026-12-09 카드 5단계): 도착 뒤 행동 불가 틱(지속 효과, 길이), 도착 자리 찾기 간격(칸)과 충돌점에서 날아온 쪽으로 찾는 최대 거리(칸, 몸 반 크기 밖으로).
        /// 같은 거리에서는 진행 방향 축 → 옆으로 +, − 순서로 고른다. 찾는 범위 안에 몸이 들어갈 빈자리가 없으면 점멸을 쓰고 제자리.
        /// </summary>
        public int BlinkLockTicks;
        public float BlinkSearchStep;
        public float BlinkSearchReach;

        public static PowerCardParams Default => new PowerCardParams
        {
            GiantMaxHealth1 = 125,
            GiantMaxHealth2 = 150,
            // 2026-12-08 사용자 피드백("조금 더 무거워도"): 0.85/0.75 → 0.75/0.6, 0.8/0.65 → 0.65/0.5, 0.92/0.85 → 0.88/0.8, 1.15/1.25 → 1.3/1.5.
            GiantKnockback1 = .75f,
            GiantKnockback2 = .6f,
            GiantGroundAccel1 = .65f,
            GiantGroundAccel2 = .5f,
            GiantRunSpeed1 = .88f,
            GiantRunSpeed2 = .8f,
            GiantFallGravity1 = 1.3f,
            GiantFallGravity2 = 1.5f,
            MineShards1 = 3,
            MineShards2 = 5,
            RestCrumbleTicks = 300,
            SwellSpeed = .75f,
            // 2026-12-08 세 번째 피드백("더 빨리 커져도"): 18/12틱(0.3/0.2초) → 12/8틱(0.2/0.13초).
            SwellStepTicks1 = 12,
            SwellStepTicks2 = 8,
            SwellStepScale = .5f,
            SwellStepDamage = 2,
            // 카드 3단계(2026-12-08) 시작값: 폭발 피해 6은 Notion 결정, 반경 1.5/2.2·넉백 10은 플레이테스트로 정할 시작값.
            MeteorDamage = 6,
            MeteorRadius1 = 1.5f,
            MeteorRadius2 = 2.2f,
            MeteorKnockback = 10f,
            PierceWidth1 = 1f,
            PierceWidth2 = 1.5f,
            MeteorWallRadius = .4f,
            MeteorWallDamage = 1,
            MeteorWallsMax = 3,
            MeteorSwellRadius = .25f,
            MeteorRadiusMax = 4f,
            // 카드 4단계(2026-12-08) 시작값: 싹쓸이 반경 2.0/3.0·돌진 잡기 2장 출발 속도 ×1.2는 카드 개발 안내 6절 계획값, 나머지는 플레이테스트로 정할 값.
            // 2026-12-08 사용자 요청("360도 메리트가 너무 강하다, 원래 잡기 거리 아니면 살짝 큰 범위로"): 예전 2·3에서 줄임.
            // 1장은 Main 잡기 상자가 앞으로 닿는 거리(BrawlParams 상자 중심 0.6 + 폭 절반 0.44 − 몸 반 크기 0.36), 2장은 조금 큰 1.0.
            SweepRadius1 = .68f,
            SweepRadius2 = 1f,
            LungeGrabSpeed1 = 1f,
            LungeGrabSpeed2 = 1.2f,
            LungeGrabReach = .2f,
            HoldSpreadSteps = 7,
            HoldThrowFanSteps = 1,
            // 카드 5단계(2026-12-09) 시작값: 행동 불가 6틱은 카드 개발 안내 6절 계획값, 찾기 간격·거리는 플레이테스트로 정할 값.
            BlinkLockTicks = 6,
            BlinkSearchStep = .25f,
            BlinkSearchReach = 1.5f,
        };

        public readonly void Visit<T>(ref T v) where T : struct, IStateVisitor
        {
            v.Value(nameof(GiantMaxHealth1), GiantMaxHealth1);
            v.Value(nameof(GiantMaxHealth2), GiantMaxHealth2);
            v.Value(nameof(GiantKnockback1), GiantKnockback1);
            v.Value(nameof(GiantKnockback2), GiantKnockback2);
            v.Value(nameof(GiantGroundAccel1), GiantGroundAccel1);
            v.Value(nameof(GiantGroundAccel2), GiantGroundAccel2);
            v.Value(nameof(GiantRunSpeed1), GiantRunSpeed1);
            v.Value(nameof(GiantRunSpeed2), GiantRunSpeed2);
            v.Value(nameof(GiantFallGravity1), GiantFallGravity1);
            v.Value(nameof(GiantFallGravity2), GiantFallGravity2);
            v.Value(nameof(MineShards1), MineShards1);
            v.Value(nameof(MineShards2), MineShards2);
            v.Value(nameof(RestCrumbleTicks), RestCrumbleTicks);
            v.Value(nameof(SwellSpeed), SwellSpeed);
            v.Value(nameof(SwellStepTicks1), SwellStepTicks1);
            v.Value(nameof(SwellStepTicks2), SwellStepTicks2);
            v.Value(nameof(SwellStepScale), SwellStepScale);
            v.Value(nameof(SwellStepDamage), SwellStepDamage);
            v.Value(nameof(MeteorDamage), MeteorDamage);
            v.Value(nameof(MeteorRadius1), MeteorRadius1);
            v.Value(nameof(MeteorRadius2), MeteorRadius2);
            v.Value(nameof(MeteorKnockback), MeteorKnockback);
            v.Value(nameof(PierceWidth1), PierceWidth1);
            v.Value(nameof(PierceWidth2), PierceWidth2);
            v.Value(nameof(MeteorWallRadius), MeteorWallRadius);
            v.Value(nameof(MeteorWallDamage), MeteorWallDamage);
            v.Value(nameof(MeteorWallsMax), MeteorWallsMax);
            v.Value(nameof(MeteorSwellRadius), MeteorSwellRadius);
            v.Value(nameof(MeteorRadiusMax), MeteorRadiusMax);
            v.Value(nameof(SweepRadius1), SweepRadius1);
            v.Value(nameof(SweepRadius2), SweepRadius2);
            v.Value(nameof(LungeGrabSpeed1), LungeGrabSpeed1);
            v.Value(nameof(LungeGrabSpeed2), LungeGrabSpeed2);
            v.Value(nameof(LungeGrabReach), LungeGrabReach);
            v.Value(nameof(HoldSpreadSteps), HoldSpreadSteps);
            v.Value(nameof(HoldThrowFanSteps), HoldThrowFanSteps);
            v.Value(nameof(BlinkLockTicks), BlinkLockTicks);
            v.Value(nameof(BlinkSearchStep), BlinkSearchStep);
            v.Value(nameof(BlinkSearchReach), BlinkSearchReach);
        }
    }

    /// <summary>
    /// 리워크 3단계 경기장 부분 파괴(2026-11-25 방사형 금·물리 조각으로 개편). 켜진 설정이면 경기 맵의 단단한 지형(바깥 테두리 제외)이
    /// 던져진 몸·박치기의 충격(벽을 미는 속도 성분의 제곱)만큼 맞은 점에서 금 여러 갈래가 부채꼴로 퍼진다. 같은 자리를 다시 맞으면 금이 길어지고,
    /// 이웃한 두 갈래 사이 쐐기 전체가 금 안에 들어오면 그 쐐기가 떨어져 구조물 물리로 구르는 조각이 된다(이미 보이던 금으로만 갈라짐).
    /// 꺼져 있으면(기본) 설정 체크섬에 들어가지 않는다. 수치는 플레이로 정할 임시값이다.
    /// </summary>
    [Serializable]
    public struct DestructParams
    {
        public bool Enabled;
        /// <summary>
        /// 충격의 금 길이(맞은 면부터, 2026-11-26 행동별): 던져진 몸은 ThrowReach × (속도 ÷ 던지기 속도), 맞아 날아가는 몸은 KnockReach × (속도 ÷ 던지기 속도),
        /// 박치기는 단계 속도에서 LungeReach1·2·3(사이는 직선). 물리 속도의 제곱 대신 행동별 값이라 손맛을 수치로 맞춘다.
        /// 여기에 각도 배율 AngleFloor + (1 − AngleFloor) × cos(진행 방향과 벽 안쪽 사이)를 곱한다(정면 1, 45° 0.85, 비껴 스침 0.5).
        /// 같은 자리를 다시 맞으면 그만큼 더한다. MinReach 미만이면 금이 없다.
        /// </summary>
        public float ThrowReach;
        public float KnockReach;
        /// <summary>
        /// 행동 역할(2026-11-26): 1단 박치기·느린 넉백은 충격 연출만(지형·금·내구도 그대로), 2단 박치기·빠른 넉백(KnockCrackSpeed 이상)은 금만,
        /// 3단 박치기는 길 열기(얇은 벽·금 간 자리를 뚫고 잔해는 부스러기, 두꺼운 새 벽은 깊은 금과 얕은 패임 OpenDentRatio),
        /// 던져진 몸은 가장 확실한 파괴(큰 조각, 패임 CraterDepthRatio). 지형 분리와 집을 수 있는 조각은 3단·던지기만 만든다.
        /// </summary>
        public float KnockCrackSpeed;
        public float OpenDentRatio;
        /// <summary>
        /// 뚫기(2026-11-26): 3단 박치기·던져진 몸이 거의 정면(벽 법선과 진행 방향 cos ≥ PierceCos)으로 얇은 지형(몸이 지나는 띠 안 두께 ThinPierce 이하)이나
        /// 이미 금 간 자리(그 자리 금 길이 PierceCrackReach 이상)를 맞으면, 진행 방향으로 반폭 PierceHalfWidth(몸 반 크기보다 조금 넓게)인 띠를
        /// 맞은 면에서 PierceDepth까지 떼어 내 몸이 실제로 지나갈 길을 연다. 던지기 잔해는 넓이 PierceChunkArea쯤씩 집을 수 있는 조각.
        /// </summary>
        public float PierceCos;
        public float PierceCrackReach;
        public float ThinPierce;
        public float PierceHalfWidth;
        public float PierceDepth;
        public float PierceChunkArea;
        /// <summary>
        /// 보로노이 칸(2026-11-26): 켜면 금 갈래·쐐기 대신, 맵 준비 때 단단한 지형 전부를 맞닿은 묶음마다 넓이 CellArea쯤의 보로노이 칸으로
        /// 미리 나눠 두고 칸 단위로 떨어짐을 정한다. 3단 박치기·던지기만 지형을 바꾼다(1·2단·넉백은 연출만).
        /// 금(숨은 상태)은 없다(2026-11-26 개편): 센 충격은 매번 눈에 보이게 칸을 떼어 낸다. 얇거나, 맞은 점 CellWeakRadius 안에
        /// 이미 떨어진 칸이 있으면(패인 자리) 정면 충격이 뚫고, 아니면 CellDentDepth 깊이까지 패인다.
        /// </summary>
        public bool Cells;
        public float CellArea;
        public float CellWeakRadius;
        public float CellDentDepth;
        public float LungeReach1, LungeReach2, LungeReach3;
        public float AngleFloor;
        public float MinReach;
        /// <summary>금 길이 상한(한 자리).</summary>
        public float MaxReach;
        /// <summary>먼저 생긴 금의 맞은 점에서 이 거리 안에 맞으면 새 금 대신 그 금이 길어진다.</summary>
        public float JoinRadius;
        /// <summary>갈래 수 = RaysMin + 2 × ⌊금 길이 ÷ RayReachStep⌋ (양쪽 고르게 한 쌍씩, 최대 RaysMax·7). 같은 자리를 다시 맞으면 쌓인 길이로 다시 센다.</summary>
        public int RaysMin;
        public int RaysMax;
        public float RayReachStep;
        /// <summary>부채꼴 반 폭(7.5° 단위) = SpreadMin + 금 길이 ÷ SpreadReachStep (최대 SpreadMax). 세게 맞을수록 넓다.</summary>
        public int SpreadMin;
        public int SpreadMax;
        public float SpreadReachStep;
        /// <summary>부채꼴 방향 = 벽 안쪽 + 진행 방향의 벽면 성분 × TravelBias(위에서 맞으면 아래로, 아래에서 맞으면 위로 기운다).</summary>
        public float TravelBias;
        /// <summary>금 갈래가 나오는 점을 맞은 점에서 벽 바깥으로 이만큼 물린다. 금이 맞은 점 둘레의 면에서 퍼져 시작하고, 떨어진 쐐기 입구가 몸이 지날 만큼 넓다.</summary>
        public float ApexBack;
        /// <summary>떨어지는 한 번의 덩어리 넓이 상한(넘으면 가운데 쪽 쐐기만).</summary>
        public float MaxChunkArea;
        /// <summary>이보다 작은 덩어리는 부스러기 연출만, 이 이상이면 물리 조각.</summary>
        public float FragmentMinArea;
        /// <summary>
        /// 큼직한 조각(2026-11-26): 맞은 점 가까운 뾰족한 끝(금이 나오는 점에서 ApexBack + TipDepth 안)은 으스러져 부스러기가 되고,
        /// 나머지는 이어진 쐐기를 넓이 ChunkTargetArea쯤씩 묶어 최대 MaxChunks개 조각으로 떨어진다(경계는 모두 보이던 금 갈래).
        /// </summary>
        public float TipDepth;
        public float ChunkTargetArea;
        public int MaxChunks;
        /// <summary>결과 화면 점수 숫자·콜론이 이 금 길이(행동별, 각도 전) 이상의 몸에 닿으면 산산조각 난다.</summary>
        public float ScoreBreakReach;
        /// <summary>
        /// 패임(2026-11-26): 쐐기가 통째로 떨어지지 못하는 두꺼운·긴 지형도, 금 길이 CraterMinReach 이상이면 가로 금(맞은 점에서 부채꼴 방향으로
        /// ApexBack + 금 길이 × CraterDepthRatio)까지 가운데 쐐기들이 떨어져 나간다. 그래서 센 충격·쌓인 금은 어떤 지형이든 파고 들어간다.
        /// </summary>
        public float CraterMinReach;
        public float CraterDepthRatio;
        /// <summary>
        /// 피로(2026-11-26): 충격마다 조각에 금 길이 × FatigueGain만큼 쌓이고, 그 조각의 새 금은 쌓인 값 × FatigueCarry만큼 길게 시작한다.
        /// 같은 자리가 아니어도 한 지형을 여러 번 치면 결국 깨진다.
        /// </summary>
        public float FatigueGain;
        public float FatigueCarry;
        /// <summary>남는 지형이 이보다 작으면 함께 부스러진다(큰 부분은 절대 지우지 않는다).</summary>
        public float MinKeepArea;
        /// <summary>뚫린 뒤 던져진 몸이 지니는 속도 비율(구멍으로 빠져나감).</summary>
        public float PassThroughKeep;
        /// <summary>지형을 떼어 냈지만 뚫지 못하고 튕긴 몸의 반동 비율(부수는 데 힘을 씀, 2026-11-26).</summary>
        public float DentBounceKeep;
        /// <summary>조각 처음 속도 = 친 몸 속도 × Inherit + 맞은 점에서 바깥으로 Pop + 위로 Lift. 회전 = 맞은 점 기준 돌림 × Spin.</summary>
        public float Inherit;
        public float Pop;
        public float Lift;
        public float Spin;
        /// <summary>몸 중심에서 이 거리 안의 쉬는 조각을 잡기 버튼으로 집는다.</summary>
        public float PickupRadius;
        /// <summary>떨어져 날아가던 조각이 이 속력 아래로 느려지면 다시 쉬는 조각(Loose)이 된다.</summary>
        public float SettleSpeed;
        /// <summary>
        /// 커서 회전 도입 전의 조각 던지기: 잡기를 누르면 ShotWindupTicks 동안 손에서 당겼다가(그동안 맞으면 떨어뜨림) 조준 방향으로
        /// ShotSpeed의 거의 일직선(중력 ShotGravity)으로 날아간다. 구조물 물리로 굴러다니지 않는 한 번 쓰는 투사체다:
        /// 지형·구조물·다른 조각·경계·상대 중 어디에든 처음 닿으면 가루가 되어 사라진다. 상대에게는 넓이에 따른 피해
        /// (넓이 × ShotDamagePerArea, ShotDamageMin~Max)와 ShotKnockback 넉백. ShotMaxTicks가 지나도 사라진다.
        /// </summary>
        public int ShotWindupTicks;
        public float ShotSpeed;
        public float ShotGravity;
        /// <summary>현재 경기의 파편은 상대 잡기의 커서 회전·휘두르기·발사 속도·중력을 공유한다. 이전 기록은 고정 선딜을 쓴다.</summary>
        public bool CursorCarry;
        /// <summary>제작기의 일반 물리 상자에도 지형 칸 파괴를 적용하는 규칙 버전.</summary>
        public bool BreakableBoxes;
        public float ShotDamagePerArea;
        public int ShotDamageMin;
        public int ShotDamageMax;
        public float ShotKnockback;
        public int ShotMaxTicks;
        /// <summary>박치기·날아가는 몸이 떨어진 조각을 부술 때(피해 없음) 그 몸이 받는 짧은 히트스탑(타격감).</summary>
        public int SmashHitstop;
        /// <summary>
        /// 맵 밖 파편(2026-12-09 0.3.0 QA 반영): 선수 경계 밖에서 멈춘(놓임·느림) 조각을 이 틱만큼 지나면 부스러뜨린다. 0이면 끔.
        /// 파워업 설정에서만 동작하고, 켜졌을 때만 체크섬에 넣어 그 전 기록은 예전 그대로다.
        /// </summary>
        public int OffMapCrumbleTicks;
        /// <summary>
        /// 작은 상자 조각(2026-12-09 0.3.0 QA 반영): 상자가 갈라질 때 넓이 FragmentMinArea~SmallChunkMaxArea, 반지름 SmallChunkMaxRadius 이하,
        /// 볼록 껍질과 넓이 차이 SmallChunkHullSlack 이내이고 아무 데도 묶이지 않은 덩어리는 구조물 대신 파편으로 만든다. 켜졌을 때만 체크섬에 넣는다.
        /// </summary>
        public bool SmallChunkShards;
        public float SmallChunkMaxArea;
        public float SmallChunkMaxRadius;
        public float SmallChunkHullSlack;

        public static DestructParams Default => new DestructParams
        {
            Enabled = true,
            ThrowReach = 2.4f,
            KnockReach = 1.1f,
            KnockCrackSpeed = 32f,
            OpenDentRatio = 0.25f,
            PierceCos = 0.7f,
            PierceCrackReach = 1.0f,
            ThinPierce = 1.3f,
            PierceHalfWidth = 0.65f,
            PierceDepth = 2.6f,
            PierceChunkArea = 0.6f,
            Cells = false,
            CellArea = 0.8f,
            CellWeakRadius = 0.9f,
            CellDentDepth = 1.0f,
            LungeReach1 = 0.9f,
            LungeReach2 = 1.6f,
            LungeReach3 = 2.2f,
            AngleFloor = 0.5f,
            MinReach = 0.25f,
            MaxReach = 4f,
            JoinRadius = 1.1f,
            RaysMin = 3,
            RaysMax = 7,
            RayReachStep = 0.6f,
            SpreadMin = 7,
            SpreadMax = 10,
            SpreadReachStep = 0.8f,
            TravelBias = 0.6f,
            ApexBack = 0.7f,
            MaxChunkArea = 2.6f,
            FragmentMinArea = 0.12f,
            TipDepth = 0.35f,
            ChunkTargetArea = 0.45f,
            MaxChunks = 3,
            ScoreBreakReach = 1.2f,
            CraterMinReach = 1.0f,
            CraterDepthRatio = 0.55f,
            FatigueGain = 0.5f,
            FatigueCarry = 0.6f,
            MinKeepArea = 0.06f,
            PassThroughKeep = 0.5f,
            DentBounceKeep = 0.4f,
            Inherit = 0.25f,
            Pop = 3f,
            Lift = 3.5f,
            Spin = 2.2f,
            PickupRadius = 1.1f,
            SettleSpeed = 6f,
            ShotWindupTicks = 6,
            ShotSpeed = 30f,
            ShotGravity = 8f,
            ShotDamagePerArea = 9f,
            ShotDamageMin = 4,
            ShotDamageMax = 10,
            ShotKnockback = 14f,
            ShotMaxTicks = 90,
            SmashHitstop = 3,
        };

        public readonly void Visit<T>(ref T v) where T : struct, IStateVisitor
        {
            // 2026-11-26 행동별 금 길이: 칸 방식(0x6E72)·두 점 절단(0x6E73)·에너지 방식(0x6E74)과 다른 표지값.
            v.Value(nameof(Enabled), 0x6E76);
            v.Value(nameof(ThrowReach), ThrowReach);
            v.Value(nameof(KnockReach), KnockReach);
            v.Value(nameof(KnockCrackSpeed), KnockCrackSpeed);
            v.Value(nameof(OpenDentRatio), OpenDentRatio);
            v.Value(nameof(PierceCos), PierceCos);
            v.Value(nameof(PierceCrackReach), PierceCrackReach);
            v.Value(nameof(ThinPierce), ThinPierce);
            v.Value(nameof(PierceHalfWidth), PierceHalfWidth);
            v.Value(nameof(PierceDepth), PierceDepth);
            v.Value(nameof(PierceChunkArea), PierceChunkArea);
            // 보로노이 칸 시안(2026-11-26). 파괴 설정이 켜진 경기만 해시하므로 파괴 없는 기록은 그대로다.
            v.Value(nameof(Cells), Cells);
            v.Value(nameof(CellArea), CellArea);
            v.Value(nameof(CellWeakRadius), CellWeakRadius);
            v.Value(nameof(CellDentDepth), CellDentDepth);
            v.Value(nameof(LungeReach1), LungeReach1);
            v.Value(nameof(LungeReach2), LungeReach2);
            v.Value(nameof(LungeReach3), LungeReach3);
            v.Value(nameof(AngleFloor), AngleFloor);
            v.Value(nameof(MinReach), MinReach);
            v.Value(nameof(MaxReach), MaxReach);
            v.Value(nameof(JoinRadius), JoinRadius);
            v.Value(nameof(RaysMin), RaysMin);
            v.Value(nameof(RaysMax), RaysMax);
            v.Value(nameof(RayReachStep), RayReachStep);
            v.Value(nameof(SpreadMin), SpreadMin);
            v.Value(nameof(SpreadMax), SpreadMax);
            v.Value(nameof(SpreadReachStep), SpreadReachStep);
            v.Value(nameof(TravelBias), TravelBias);
            v.Value(nameof(ApexBack), ApexBack);
            v.Value(nameof(MaxChunkArea), MaxChunkArea);
            v.Value(nameof(FragmentMinArea), FragmentMinArea);
            v.Value(nameof(TipDepth), TipDepth);
            v.Value(nameof(ChunkTargetArea), ChunkTargetArea);
            v.Value(nameof(MaxChunks), MaxChunks);
            v.Value(nameof(ScoreBreakReach), ScoreBreakReach);
            v.Value(nameof(CraterMinReach), CraterMinReach);
            v.Value(nameof(CraterDepthRatio), CraterDepthRatio);
            v.Value(nameof(FatigueGain), FatigueGain);
            v.Value(nameof(FatigueCarry), FatigueCarry);
            v.Value(nameof(MinKeepArea), MinKeepArea);
            v.Value(nameof(PassThroughKeep), PassThroughKeep);
            v.Value(nameof(DentBounceKeep), DentBounceKeep);
            v.Value(nameof(Inherit), Inherit);
            v.Value(nameof(Pop), Pop);
            v.Value(nameof(Lift), Lift);
            v.Value(nameof(Spin), Spin);
            v.Value(nameof(PickupRadius), PickupRadius);
            v.Value(nameof(SettleSpeed), SettleSpeed);
            v.Value(nameof(ShotWindupTicks), ShotWindupTicks);
            v.Value(nameof(ShotSpeed), ShotSpeed);
            v.Value(nameof(ShotGravity), ShotGravity);
            v.Value(nameof(ShotDamagePerArea), ShotDamagePerArea);
            v.Value(nameof(ShotDamageMin), ShotDamageMin);
            v.Value(nameof(ShotDamageMax), ShotDamageMax);
            v.Value(nameof(ShotKnockback), ShotKnockback);
            v.Value(nameof(ShotMaxTicks), ShotMaxTicks);
            if (CursorCarry) v.Value(nameof(CursorCarry), true);
                if (BreakableBoxes) v.Value(nameof(BreakableBoxes), true);
            v.Value(nameof(SmashHitstop), SmashHitstop);
            // 2026-12-09 0.3.0 QA 반영: 켜졌을 때만 해시한다.
            if (OffMapCrumbleTicks != 0) v.Value(nameof(OffMapCrumbleTicks), OffMapCrumbleTicks);
            if (SmallChunkShards)
            {
                v.Value(nameof(SmallChunkShards), true);
                v.Value(nameof(SmallChunkMaxArea), SmallChunkMaxArea);
                v.Value(nameof(SmallChunkMaxRadius), SmallChunkMaxRadius);
                v.Value(nameof(SmallChunkHullSlack), SmallChunkHullSlack);
            }
        }
    }

    /// <summary>보조 스킬: 잡기와 던지기(03-combat.md 6절). 두 모드 공통.</summary>
    [Serializable]
    public struct GrabParams
    {
        public int StartupTicks;
        public int ActiveTicks;
        /// <summary>헛잡기 후딜.</summary>
        public int WhiffRecoveryTicks;
        /// <summary>잡기 상자 중심의 몸 앞 거리.</summary>
        public float BoxOffset;
        public float BoxWidth;
        public float BoxHeight;
        /// <summary>붙잡은 상대를 고정하는 몸 앞 거리.</summary>
        public float HoldOffset;
        public int MaxHoldTicks;
        public float ThrowSpeed;
        public int ThrowDamage;
        /// <summary>던져진 상태(피격 경직과 같은 규칙) 틱.</summary>
        public int ThrownTicks;
        /// <summary>중립 던지기 방향(바라보는 쪽 기준). 설정을 만들 때 정규화한다.</summary>
        public Vec2 NeutralThrowDirection;
        /// <summary>뒤로 던질 때 상대를 등 뒤로 옮기는 거리.</summary>
        public float BackThrowOffset;
        public float ThrownSplatSpeed;
        public int ThrownSplatDamage;
        /// <summary>잡기 풀기: 서로 반대로 튕기는 속도, 반동, 히트스탑.</summary>
        public float TechSpeed;
        public int TechRecoilTicks;
        public int TechHitstop;

        public readonly int TotalWhiffTicks => StartupTicks + ActiveTicks + WhiffRecoveryTicks;

        public static GrabParams Default => new GrabParams
        {
            StartupTicks = 5,
            ActiveTicks = 3,
            WhiffRecoveryTicks = 22,
            BoxOffset = 0.65f,
            BoxWidth = 0.7f,
            BoxHeight = 0.9f,
            HoldOffset = 0.8f,
            MaxHoldTicks = 20,
            ThrowSpeed = 28f,
            ThrowDamage = 6,
            ThrownTicks = 24,
            NeutralThrowDirection = new Vec2(0.8660254f, 0.5f),
            BackThrowOffset = 0.95f,
            ThrownSplatSpeed = 12f,
            ThrownSplatDamage = 10,
            TechSpeed = 10f,
            TechRecoilTicks = 12,
            TechHitstop = 6,
        };

        public readonly void Visit<T>(ref T v) where T : struct, IStateVisitor
        {
            v.Value(nameof(StartupTicks), StartupTicks);
            v.Value(nameof(ActiveTicks), ActiveTicks);
            v.Value(nameof(WhiffRecoveryTicks), WhiffRecoveryTicks);
            v.Value(nameof(BoxOffset), BoxOffset);
            v.Value(nameof(BoxWidth), BoxWidth);
            v.Value(nameof(BoxHeight), BoxHeight);
            v.Value(nameof(HoldOffset), HoldOffset);
            v.Value(nameof(MaxHoldTicks), MaxHoldTicks);
            v.Value(nameof(ThrowSpeed), ThrowSpeed);
            v.Value(nameof(ThrowDamage), ThrowDamage);
            v.Value(nameof(ThrownTicks), ThrownTicks);
            v.Value("NeutralThrowDirection.X", NeutralThrowDirection.X);
            v.Value("NeutralThrowDirection.Y", NeutralThrowDirection.Y);
            v.Value(nameof(BackThrowOffset), BackThrowOffset);
            v.Value(nameof(ThrownSplatSpeed), ThrownSplatSpeed);
            v.Value(nameof(ThrownSplatDamage), ThrownSplatDamage);
            v.Value(nameof(TechSpeed), TechSpeed);
            v.Value(nameof(TechRecoilTicks), TechRecoilTicks);
            v.Value(nameof(TechHitstop), TechHitstop);
        }
    }

    /// <summary>모드 B: 무기 휘두르기(03-combat.md 5절).</summary>
    [Serializable]
    public struct SwingModeParams
    {
        public AttackDef Forward;
        public AttackDef Up;
        public AttackDef Down;
        /// <summary>대시 시작 뒤 이 틱이 지나면 공격으로 대시를 캔슬할 수 있다(대시의 관성을 실은 공격).</summary>
        public bool DashAttackCancelEnabled;
        public int DashAttackCancelMinTicks;
        /// <summary>공중에서 시작한 공격 도중 착지하면 이만큼 조작할 수 없다.</summary>
        public int LandingLagTicks;
        /// <summary>참이면 보 폼은 앞 휘두르기 하나만 쓴다(CR-003 CP20). CP16까지의 모드 B 시험은 거짓으로 둔다.</summary>
        public bool ForwardOnly;

        public static SwingModeParams Default => new SwingModeParams
        {
            ForwardOnly = true,
            Forward = AttackDef.SwingForward,
            Up = AttackDef.SwingUp,
            Down = AttackDef.SwingDown,
            DashAttackCancelEnabled = true,
            DashAttackCancelMinTicks = 4,
            LandingLagTicks = 4,
        };

        public readonly void Visit<T>(ref T v) where T : struct, IStateVisitor
        {
            v.Begin(nameof(Forward));
            Forward.Visit(ref v);
            v.End();
            v.Begin(nameof(Up));
            Up.Visit(ref v);
            v.End();
            v.Begin(nameof(Down));
            Down.Visit(ref v);
            v.End();
            v.Value(nameof(DashAttackCancelEnabled), DashAttackCancelEnabled);
            v.Value(nameof(DashAttackCancelMinTicks), DashAttackCancelMinTicks);
            v.Value(nameof(LandingLagTicks), LandingLagTicks);
            v.Value(nameof(ForwardOnly), ForwardOnly);
        }
    }

    /// <summary>모드 A: 돌진 충돌(03-combat.md 4절). 위력 = max(0, 속도·법선) × 공격성 가중치.</summary>
    [Serializable]
    public struct ChargeModeParams
    {
        /// <summary>충전 중 지상(과 공중) 최대 이동 속도.</summary>
        public float ChargeMoveMaxSpeed;
        /// <summary>충전 중 공중 최대 낙하 속도(살짝 떠 있음).</summary>
        public float ChargeFallMaxSpeed;
        /// <summary>이보다 짧게 누르고 떼면 최소 돌진.</summary>
        public int MinChargeTicks;
        public int FullChargeTicks;
        /// <summary>최대 충전 뒤 이만큼 더 누르고 있으면 자동 발사.</summary>
        public int FullChargeHoldTicks;
        public float LungeMinSpeed;
        public float LungeMaxSpeed;
        /// <summary>즉발 돌진 증강(5.4)의 발사 속도(속도 배율이 곱해진다).</summary>
        public float InstantLungeSpeed;
        public float LungeGravityMultiplier;
        /// <summary>속도가 이보다 작아지면 돌진이 끝난다.</summary>
        public float LungeEndSpeed;
        public int LungeMaxTicks;
        public float LungeBounceRestitution;
        public int LungeMaxBounces;
        /// <summary>돌진 감속(유닛/초²). 0이면 감속 없음(CP16 규칙). CR-004: 짧고 빠른 박치기.</summary>
        public float LungeDrag;
        /// <summary>
        /// 0보다 크면 튕김을 다 쓴 돌진이 지형에 부딪힐 때 반사 대신 멈추고 법선 쪽으로 이 속도만큼 작은 반동을 받는다(CR-004 5.1 "벽에 닿음: 종료").
        /// 0이면 CP16 규칙(속도를 그대로 두고 돌진만 끝냄).
        /// </summary>
        public float LungeStopRecoil;
        /// <summary>LungeStopRecoil로 멈출 때 남기는 접선 속도 비율.</summary>
        public float LungeStopKeep;
        public float LungeAggression;
        public float DashAggression;
        /// <summary>위력이 이 이상이어야 피해를 준다.</summary>
        public float PowerThreshold;
        /// <summary>둘 다 기준 이상이고 위력 차이가 이보다 작으면 클래시.</summary>
        public float ClashPowerMargin;
        /// <summary>같은 두 파이터 사이의 몸 충돌 판정 간격.</summary>
        public int ContactCooldownTicks;
        /// <summary>몸이 이 거리 안이면 닿은 것으로 본다(밀어내기로 딱 붙은 상태 포함).</summary>
        public float ContactSlop;
        public float DamagePerPower;
        public int MinDamage;
        public int MaxDamage;
        public float KnockbackPerPower;
        public float MinKnockback;
        /// <summary>이긴 쪽 속도 배율(살짝 튕겨 나옴).</summary>
        public float WinnerVelocityScale;
        /// <summary>패링당한 돌진의 반사 배율.</summary>
        public float ParryReflectScale;
        /// <summary>클래시 반동 속도 = max(ClashSpeed, 큰 위력 × 이 값).</summary>
        public float ClashSpeedPerPower;

        public static ChargeModeParams Default => new ChargeModeParams
        {
            ChargeMoveMaxSpeed = 3f,
            ChargeFallMaxSpeed = 4f,
            MinChargeTicks = 4,
            FullChargeTicks = 36,
            FullChargeHoldTicks = 24,
            LungeMinSpeed = 18f,
            LungeMaxSpeed = 34f,
            InstantLungeSpeed = 26f,
            LungeGravityMultiplier = 0.3f,
            LungeEndSpeed = 12f,
            LungeMaxTicks = 30,
            LungeBounceRestitution = 0.6f,
            LungeMaxBounces = 2,
            LungeAggression = 1f,
            // CR-003 4.4: 이동 대시의 몸통 공격성은 끈다(에너지 없이 피해를 주는 구멍). CP16까지 0.6.
            DashAggression = 0f,
            PowerThreshold = 6f,
            ClashPowerMargin = 4f,
            ContactCooldownTicks = 10,
            ContactSlop = 0.05f,
            DamagePerPower = 0.6f,
            MinDamage = 4,
            MaxDamage = 24,
            KnockbackPerPower = 0.9f,
            MinKnockback = 10f,
            WinnerVelocityScale = -0.25f,
            ParryReflectScale = 0.8f,
            ClashSpeedPerPower = 0.35f,
        };

        /// <summary>충전 틱 → 돌진 속도(18 → 34 선형, MinChargeTicks 미만은 최소).</summary>
        public readonly float LungeSpeed(int chargeTicks)
        {
            float ratio = chargeTicks < MinChargeTicks ? 0f : SimMath.Min(chargeTicks, FullChargeTicks) / (float)FullChargeTicks;
            return LungeMinSpeed + (LungeMaxSpeed - LungeMinSpeed) * ratio;
        }

        public readonly void Visit<T>(ref T v) where T : struct, IStateVisitor
        {
            v.Value(nameof(ChargeMoveMaxSpeed), ChargeMoveMaxSpeed);
            v.Value(nameof(ChargeFallMaxSpeed), ChargeFallMaxSpeed);
            v.Value(nameof(MinChargeTicks), MinChargeTicks);
            v.Value(nameof(FullChargeTicks), FullChargeTicks);
            v.Value(nameof(FullChargeHoldTicks), FullChargeHoldTicks);
            v.Value(nameof(LungeMinSpeed), LungeMinSpeed);
            v.Value(nameof(LungeMaxSpeed), LungeMaxSpeed);
            v.Value(nameof(InstantLungeSpeed), InstantLungeSpeed);
            v.Value(nameof(LungeGravityMultiplier), LungeGravityMultiplier);
            v.Value(nameof(LungeEndSpeed), LungeEndSpeed);
            v.Value(nameof(LungeMaxTicks), LungeMaxTicks);
            v.Value(nameof(LungeBounceRestitution), LungeBounceRestitution);
            v.Value(nameof(LungeMaxBounces), LungeMaxBounces);
            v.Value(nameof(LungeDrag), LungeDrag);
            v.Value(nameof(LungeStopRecoil), LungeStopRecoil);
            v.Value(nameof(LungeStopKeep), LungeStopKeep);
            v.Value(nameof(LungeAggression), LungeAggression);
            v.Value(nameof(DashAggression), DashAggression);
            v.Value(nameof(PowerThreshold), PowerThreshold);
            v.Value(nameof(ClashPowerMargin), ClashPowerMargin);
            v.Value(nameof(ContactCooldownTicks), ContactCooldownTicks);
            v.Value(nameof(ContactSlop), ContactSlop);
            v.Value(nameof(DamagePerPower), DamagePerPower);
            v.Value(nameof(MinDamage), MinDamage);
            v.Value(nameof(MaxDamage), MaxDamage);
            v.Value(nameof(KnockbackPerPower), KnockbackPerPower);
            v.Value(nameof(MinKnockback), MinKnockback);
            v.Value(nameof(WinnerVelocityScale), WinnerVelocityScale);
            v.Value(nameof(ParryReflectScale), ParryReflectScale);
            v.Value(nameof(ClashSpeedPerPower), ClashSpeedPerPower);
        }
    }

    /// <summary>
    /// 공격 판정 원 하나. 위치는 파이터 중심 기준이고 x는 바라보는 방향이다.
    /// 활성 구간 동안 Start → Mid → End를 꺾은선으로 따라간다(휘두르는 호를 삼각함수 없이 근사).
    /// </summary>
    [Serializable]
    public struct HitCircle
    {
        /// <summary>활성 첫 틱의 위치.</summary>
        public Vec2 Start;
        /// <summary>활성 구간 가운데의 위치.</summary>
        public Vec2 Mid;
        /// <summary>활성 마지막 틱의 위치.</summary>
        public Vec2 End;
        public float Radius;

        public HitCircle(Vec2 start, Vec2 mid, Vec2 end, float radius)
        {
            Start = start;
            Mid = mid;
            End = end;
            Radius = radius;
        }

        /// <summary>직선으로 움직이는 원(가운데 = 두 끝의 중간).</summary>
        public HitCircle(Vec2 start, Vec2 end, float radius)
            : this(start, (start + end) * 0.5f, end, radius)
        {
        }

        /// <summary>활성 진행도 t(0 = 첫 틱, 1 = 마지막 틱)의 위치.</summary>
        public readonly Vec2 At(float t)
        {
            if (t <= 0.5f)
                return Start + (Mid - Start) * (t * 2f);
            return Mid + (End - Mid) * ((t - 0.5f) * 2f);
        }

        public readonly void Visit<T>(ref T v) where T : struct, IStateVisitor
        {
            v.Value("Start.X", Start.X);
            v.Value("Start.Y", Start.Y);
            v.Value("Mid.X", Mid.X);
            v.Value("Mid.Y", Mid.Y);
            v.Value("End.X", End.X);
            v.Value("End.Y", End.Y);
            v.Value(nameof(Radius), Radius);
        }
    }

    /// <summary>
    /// 공격 하나의 데이터. 시작 → 활성 → 후딜 틱, 데미지, 넉백, 판정 원(최대 3개).
    /// 넉백 방향은 바라보는 방향 기준 단위 벡터이며 SimConfig를 만들 때 정규화한다(삼각함수를 쓰지 않는다).
    /// </summary>
    [Serializable]
    public struct AttackDef
    {
        public const int MaxCircles = 3;

        public int StartupTicks;
        public int ActiveTicks;
        public int RecoveryTicks;
        public int Damage;
        public float KnockbackStrength;
        public Vec2 KnockbackDirection;
        public int CircleCount;
        public HitCircle Circle0;
        public HitCircle Circle1;
        public HitCircle Circle2;
        /// <summary>0보다 크면 명중했을 때 공격자 vy를 이 값으로 바꾸고 공중 점프·대시를 회복한다(내려찍기 포고 튕김).</summary>
        public float PogoSpeed;

        public readonly int TotalTicks => StartupTicks + ActiveTicks + RecoveryTicks;

        /// <summary>실제로 쓰는 판정 원 개수(0~3). 설정 값은 그대로 두고 쓸 때 자른다(설정 체크섬이 모든 값을 덮게).</summary>
        public readonly int UsedCircles => SimMath.Clamp(CircleCount, 0, MaxCircles);

        public readonly HitCircle GetCircle(int index) => index == 0 ? Circle0 : index == 1 ? Circle1 : Circle2;

        /// <summary>
        /// 테스트용 공격(CP4): 앞으로 뻗는 주먹. 시작 5 / 활성 4 / 후딜 14, 데미지 12, 넉백 14 앞쪽 위 30°.
        /// 프레임 수와 넉백은 모드 B의 앞 휘두르기와 같게 두어 공통 규칙을 현실적인 값으로 시험한다.
        /// </summary>
        public static AttackDef TestJab => new AttackDef
        {
            StartupTicks = 5,
            ActiveTicks = 4,
            RecoveryTicks = 14,
            Damage = 12,
            KnockbackStrength = 14f,
            KnockbackDirection = new Vec2(0.8660254f, 0.5f),
            CircleCount = 2,
            Circle0 = new HitCircle(new Vec2(0.55f, 0.05f), new Vec2(0.95f, 0.05f), 0.3f),
            Circle1 = new HitCircle(new Vec2(0.35f, 0.05f), new Vec2(0.6f, 0.05f), 0.22f),
        };

        // 모드 B 기술. 판정 원 3개는 무기를 따라 손잡이 쪽(0.45)부터 끝(1.15)까지 놓이고,
        // 어깨 근처 회전축을 도는 호의 세 각도(시작·가운데·끝)를 키프레임으로 쓴다(값은 미리 계산한 상수).

        /// <summary>앞 휘두르기: 5/4/14, 데미지 12, 넉백 14 앞쪽 위 30°. 머리 위 앞(70°)에서 앞 아래(-25°)로.</summary>
        public static AttackDef SwingForward => new AttackDef
        {
            StartupTicks = 5,
            ActiveTicks = 4,
            RecoveryTicks = 14,
            Damage = 12,
            KnockbackStrength = 14f,
            KnockbackDirection = new Vec2(0.8660254f, 0.5f),
            CircleCount = 3,
            Circle0 = new HitCircle(new Vec2(0.504f, 0.673f), new Vec2(0.773f, 0.404f), new Vec2(0.758f, 0.06f), 0.22f),
            Circle1 = new HitCircle(new Vec2(0.624f, 1.002f), new Vec2(1.102f, 0.524f), new Vec2(1.075f, -0.088f), 0.24f),
            Circle2 = new HitCircle(new Vec2(0.743f, 1.331f), new Vec2(1.431f, 0.643f), new Vec2(1.392f, -0.236f), 0.26f),
        };

        /// <summary>위 휘두르기: 5/4/16, 데미지 10, 넉백 16 위 80°. 앞(20°)에서 머리 위(90°)를 지나 뒤(160°)로.</summary>
        public static AttackDef SwingUp => new AttackDef
        {
            StartupTicks = 5,
            ActiveTicks = 4,
            RecoveryTicks = 16,
            Damage = 10,
            KnockbackStrength = 16f,
            KnockbackDirection = new Vec2(0.1736482f, 0.9848078f),
            CircleCount = 3,
            Circle0 = new HitCircle(new Vec2(0.573f, 0.454f), new Vec2(0.15f, 0.75f), new Vec2(-0.273f, 0.454f), 0.22f),
            Circle1 = new HitCircle(new Vec2(0.902f, 0.574f), new Vec2(0.15f, 1.1f), new Vec2(-0.602f, 0.574f), 0.24f),
            Circle2 = new HitCircle(new Vec2(1.231f, 0.693f), new Vec2(0.15f, 1.45f), new Vec2(-0.931f, 0.693f), 0.26f),
        };

        /// <summary>
        /// 아래 내려찍기(공중 전용): 6/5/16, 데미지 10, 넉백 12 아래 앞 -70°. 앞 위(40°)에서 바로 아래(-90°)로.
        /// 명중하면 공격자 vy = 18(포고 튕김), 공중 점프·대시 회복.
        /// </summary>
        public static AttackDef SwingDown => new AttackDef
        {
            StartupTicks = 6,
            ActiveTicks = 5,
            RecoveryTicks = 16,
            Damage = 10,
            KnockbackStrength = 12f,
            KnockbackDirection = new Vec2(0.3420201f, -0.9396926f),
            CircleCount = 3,
            Circle0 = new HitCircle(new Vec2(0.645f, 0.389f), new Vec2(0.69f, -0.125f), new Vec2(0.3f, -0.35f), 0.22f),
            Circle1 = new HitCircle(new Vec2(0.913f, 0.614f), new Vec2(0.993f, -0.3f), new Vec2(0.3f, -0.7f), 0.24f),
            Circle2 = new HitCircle(new Vec2(1.181f, 0.839f), new Vec2(1.296f, -0.475f), new Vec2(0.3f, -1.05f), 0.26f),
            PogoSpeed = 18f,
        };

        public readonly void Visit<T>(ref T v) where T : struct, IStateVisitor
        {
            v.Value(nameof(StartupTicks), StartupTicks);
            v.Value(nameof(ActiveTicks), ActiveTicks);
            v.Value(nameof(RecoveryTicks), RecoveryTicks);
            v.Value(nameof(Damage), Damage);
            v.Value(nameof(KnockbackStrength), KnockbackStrength);
            v.Value("KnockbackDirection.X", KnockbackDirection.X);
            v.Value("KnockbackDirection.Y", KnockbackDirection.Y);
            v.Value(nameof(CircleCount), CircleCount);
            v.Begin(nameof(Circle0));
            Circle0.Visit(ref v);
            v.End();
            v.Begin(nameof(Circle1));
            Circle1.Visit(ref v);
            v.End();
            v.Begin(nameof(Circle2));
            Circle2.Visit(ref v);
            v.End();
            v.Value(nameof(PogoSpeed), PogoSpeed);
        }
    }

    /// <summary>
    /// 전투 공통 규칙의 튜닝값(03-combat.md 3절). 시간은 틱, 속도는 유닛/초.
    /// CombatTuning(ScriptableObject)이 이 구조체를 그대로 직렬화한다.
    /// </summary>
    [Serializable]
    public struct CombatParams
    {
        public int MaxHealth;

        // 히트스탑: 일반 명중은 clamp(Base + 데미지 × PerDamage, Min, Max).
        public float HitstopBase;
        public float HitstopPerDamage;
        public int HitstopMin;
        public int HitstopMax;
        public int ClashHitstop;
        public int ParryHitstop;
        public int WallSplatHitstop;
        public int KoHitstop;

        // 넉백과 피격 경직: 경직 = clamp(round(넉백 × PerKnockback), Min, Max).
        public float HitstunPerKnockback;
        public int HitstunMin;
        public int HitstunMax;
        public float ComboKnockbackDecay;
        public float ComboHitstunDecay;
        /// <summary>연속으로 맞을 수 있는 최대 횟수. 이만큼 맞은 파이터는 경직이 풀릴 때까지 공격에 맞지 않는다.</summary>
        public int MaxComboHits;

        // 벽꽝과 튕김
        public float WallSplatSpeed;
        public int WallSplatDamage;
        public float WallSplatRestitution;
        public int WallSplatHitstun;
        public float BounceRestitution;
        /// <summary>법선 속도가 이보다 작으면 튕기지 않고 그냥 닿는다(바닥에서 잔떨림 방지).</summary>
        public float BounceMinSpeed;

        // 가드와 패링: 2026-11-11 폼 전투 제거로 동작은 없다. 설정 해시(기록·온라인 설정 대조)에 들어가므로 데이터만 남긴다(2단계에서 제거).
        // StaggerTicks·StaggerPushSpeed도 패링 전용이었다.
        public int ParryWindowTicks;
        public int ParryCooldownTicks;
        public float GuardMaxSpeed;
        public float GuardDamageMultiplier;
        public float GuardKnockbackMultiplier;
        public int GuardStunTicks;
        public float GuardHitstopMultiplier;
        public int StaggerTicks;
        public float StaggerPushSpeed;

        // 클래시
        public float ClashSpeed;
        public int RecoilTicks;

        /// <summary>공격 중 공중 조작 배율. 지상에서는 입력 가속 없이 감속만 한다.</summary>
        public float AttackAirControlMultiplier;

        // 경계 튕김(03-combat.md 3절, CR-002): 화면 경계에 닿으면 피해, 반사, 경직, 히트스탑, 면역.
        public int BoundaryBaseDamage;
        public float BoundaryDamagePerSpeed;
        public int BoundaryMinDamage;
        public int BoundaryMaxDamage;
        public float BoundaryRestitution;
        public float BoundaryMinReboundSpeed;
        public int BoundaryHitstun;
        public int BoundaryHitstop;
        public int BoundaryImmunityTicks;
        public float BoundaryImmuneRestitution;

        /// <summary>폼 시대 시험 공격. 동작은 없고 설정 해시 호환용 데이터다(2단계에서 제거).</summary>
        public AttackDef TestAttack;
        /// <summary>돌진 수치. 몸 폼의 박치기가 쓴다.</summary>
        public ChargeModeParams Charge;
        /// <summary>폼 시대 보(휘두르기). 동작은 없고 설정 해시 호환용 데이터다(2단계에서 제거).</summary>
        public SwingModeParams Swing;
        public GrabParams Grab;
        /// <summary>구조물 물리와 캐릭터 상호작용(09-props-physics.md, CP14).</summary>
        public PropParams Props;
        /// <summary>폼 시대 공격 에너지. 규칙은 없고 Max가 파이터 상태의 고정 시작값으로만 쓰인다(체크섬 호환, 2단계에서 제거).</summary>
        public EnergyParams Energy;
        /// <summary>폼 시대 바위 투사체 수치. 투사체(던진 파편) 피격의 돌진 중 경직(LungeStunVelocityScale·LungeStunTicks)만 동작에 쓰이고 나머지는 해시 호환용이다.</summary>
        public RockParams Rock;
        /// <summary>몸 폼(CR-004). 기본은 꺼짐(0).</summary>
        public BodyParams Body;
        /// <summary>리워크 2단계 조작(잡기 자세·좌클릭 잡기/던지기·우클릭 박치기). 구 기록·기본 설정에서는 꺼짐.</summary>
        public GripParams Grip;
        /// <summary>리워크 3단계 경기장 부분 파괴와 파편. 구 기록·기본 설정에서는 꺼짐.</summary>
        public DestructParams Destruct;
        /// <summary>경계 구조 튕김(2026-11-26). 구 기록·기본 설정에서는 꺼짐(기존 경계 튕김).</summary>
        public BoundaryRescueParams Rescue;
        /// <summary>박힘 규칙 경기의 고정 피해(2026-12-03). CombatParams.Visit에는 넣지 않고 SimConfig.Visit이 규칙이 켜졌을 때만 해시한다.</summary>
        public FixedDamageParams FixedDamage;
        /// <summary>파워업 카드 수치(2026-12-08). CombatParams.Visit에는 넣지 않고 SimConfig.Visit이 파워업 카드 설정에서만 해시한다.</summary>
        public PowerCardParams PowerCards;

        public static CombatParams Default => new CombatParams
        {
            MaxHealth = 100,

            HitstopBase = 4f,
            HitstopPerDamage = 0.25f,
            HitstopMin = 4,
            HitstopMax = 12,
            ClashHitstop = 8,
            ParryHitstop = 10,
            WallSplatHitstop = 6,
            KoHitstop = 20,

            HitstunPerKnockback = 1.1f,
            HitstunMin = 8,
            HitstunMax = 45,
            ComboKnockbackDecay = 0.85f,
            ComboHitstunDecay = 0.8f,
            MaxComboHits = 3,

            WallSplatSpeed = 14f,
            WallSplatDamage = 6,
            WallSplatRestitution = 0.45f,
            WallSplatHitstun = 18,
            BounceRestitution = 0.35f,
            BounceMinSpeed = 2f,

            ParryWindowTicks = 6,
            ParryCooldownTicks = 24,
            GuardMaxSpeed = 3f,
            GuardDamageMultiplier = 0.2f,
            GuardKnockbackMultiplier = 0.35f,
            GuardStunTicks = 10,
            GuardHitstopMultiplier = 0.5f,
            StaggerTicks = 28,
            StaggerPushSpeed = 8f,

            ClashSpeed = 8f,
            RecoilTicks = 12,

            AttackAirControlMultiplier = 0.5f,

            BoundaryBaseDamage = 3,
            BoundaryDamagePerSpeed = 0.25f,
            BoundaryMinDamage = 3,
            BoundaryMaxDamage = 15,
            BoundaryRestitution = 1.1f,
            BoundaryMinReboundSpeed = 14f,
            BoundaryHitstun = 14,
            BoundaryHitstop = 5,
            BoundaryImmunityTicks = 60,
            BoundaryImmuneRestitution = 0.5f,

            TestAttack = AttackDef.TestJab,
            Charge = ChargeModeParams.Default,
            Swing = SwingModeParams.Default,
            Grab = GrabParams.Default,
            Props = PropParams.Default,
            Energy = EnergyParams.Default,
            Rock = RockParams.Default,
            FixedDamage = FixedDamageParams.Default,
        };

        public readonly void Visit<T>(ref T v) where T : struct, IStateVisitor
        {
            v.Value(nameof(MaxHealth), MaxHealth);
            v.Value(nameof(HitstopBase), HitstopBase);
            v.Value(nameof(HitstopPerDamage), HitstopPerDamage);
            v.Value(nameof(HitstopMin), HitstopMin);
            v.Value(nameof(HitstopMax), HitstopMax);
            v.Value(nameof(ClashHitstop), ClashHitstop);
            v.Value(nameof(ParryHitstop), ParryHitstop);
            v.Value(nameof(WallSplatHitstop), WallSplatHitstop);
            v.Value(nameof(KoHitstop), KoHitstop);
            v.Value(nameof(HitstunPerKnockback), HitstunPerKnockback);
            v.Value(nameof(HitstunMin), HitstunMin);
            v.Value(nameof(HitstunMax), HitstunMax);
            v.Value(nameof(ComboKnockbackDecay), ComboKnockbackDecay);
            v.Value(nameof(ComboHitstunDecay), ComboHitstunDecay);
            v.Value(nameof(MaxComboHits), MaxComboHits);
            v.Value(nameof(WallSplatSpeed), WallSplatSpeed);
            v.Value(nameof(WallSplatDamage), WallSplatDamage);
            v.Value(nameof(WallSplatRestitution), WallSplatRestitution);
            v.Value(nameof(WallSplatHitstun), WallSplatHitstun);
            v.Value(nameof(BounceRestitution), BounceRestitution);
            v.Value(nameof(BounceMinSpeed), BounceMinSpeed);
            v.Value(nameof(ParryWindowTicks), ParryWindowTicks);
            v.Value(nameof(ParryCooldownTicks), ParryCooldownTicks);
            v.Value(nameof(GuardMaxSpeed), GuardMaxSpeed);
            v.Value(nameof(GuardDamageMultiplier), GuardDamageMultiplier);
            v.Value(nameof(GuardKnockbackMultiplier), GuardKnockbackMultiplier);
            v.Value(nameof(GuardStunTicks), GuardStunTicks);
            v.Value(nameof(GuardHitstopMultiplier), GuardHitstopMultiplier);
            v.Value(nameof(StaggerTicks), StaggerTicks);
            v.Value(nameof(StaggerPushSpeed), StaggerPushSpeed);
            v.Value(nameof(ClashSpeed), ClashSpeed);
            v.Value(nameof(RecoilTicks), RecoilTicks);
            v.Value(nameof(AttackAirControlMultiplier), AttackAirControlMultiplier);
            // 기록 호환용 고정값(2026-11-28 가시·단방향 발판·튕김판 삭제, 정리 2단계에서 제거)
            v.Value("SpikeDamage", 15);
            v.Value("SpikeBounceSpeed", 20f);
            v.Value("SpikeHitstun", 20);
            v.Value("SpikeImmunityTicks", 45);
            v.Value(nameof(BoundaryBaseDamage), BoundaryBaseDamage);
            v.Value(nameof(BoundaryDamagePerSpeed), BoundaryDamagePerSpeed);
            v.Value(nameof(BoundaryMinDamage), BoundaryMinDamage);
            v.Value(nameof(BoundaryMaxDamage), BoundaryMaxDamage);
            v.Value(nameof(BoundaryRestitution), BoundaryRestitution);
            v.Value(nameof(BoundaryMinReboundSpeed), BoundaryMinReboundSpeed);
            v.Value(nameof(BoundaryHitstun), BoundaryHitstun);
            v.Value(nameof(BoundaryHitstop), BoundaryHitstop);
            v.Value(nameof(BoundaryImmunityTicks), BoundaryImmunityTicks);
            v.Value(nameof(BoundaryImmuneRestitution), BoundaryImmuneRestitution);
            v.Begin(nameof(TestAttack));
            TestAttack.Visit(ref v);
            v.End();
            v.Begin(nameof(Charge));
            Charge.Visit(ref v);
            v.End();
            v.Begin(nameof(Swing));
            Swing.Visit(ref v);
            v.End();
            v.Begin(nameof(Grab));
            Grab.Visit(ref v);
            v.End();
            v.Begin(nameof(Props));
            Props.Visit(ref v);
            v.End();
            v.Begin(nameof(Energy));
            Energy.Visit(ref v);
            v.End();
            v.Begin(nameof(Rock));
            Rock.Visit(ref v);
            v.End();
            v.Begin(nameof(Body));
            Body.Visit(ref v);
            v.End();
            // 2026-12-03 무기 코드 삭제: 무기가 꺼진 설정은 원래 이 자리에 아무것도 넣지 않았으므로 체크섬이 그대로다.
            if (Grip.Enabled)
            {
                v.Begin(nameof(Grip));
                Grip.Visit(ref v);
                v.End();
            }
            if (Destruct.Enabled)
            {
                v.Begin(nameof(Destruct));
                Destruct.Visit(ref v);
                v.End();
            }
            if (Rescue.Enabled)
            {
                v.Begin(nameof(Rescue));
                Rescue.Visit(ref v);
                v.End();
            }
        }
    }
}
