namespace Knockbox.Simulation
{
    /// <summary>이동이 끝난 직후(몸 밀어내기 전) 두 파이터의 몸 접촉. 상호작용 판정의 몸 충돌에 쓴다.</summary>
    public struct BodyContact
    {
        public bool Touching;
        /// <summary>A → B 방향 단위 벡터. 위치가 완전히 같으면 (0, 1).</summary>
        public Vec2 Normal;
        public Vec2 Point;

        public static BodyContact Measure(in FighterState a, in FighterState b, SimConfig config)
        {
            float size = config.Movement.BodySize;
            float reach = size + config.Combat.Charge.ContactSlop;
            var d = b.Position - a.Position;
            var contact = new BodyContact
            {
                Touching = SimMath.Abs(d.X) < reach && SimMath.Abs(d.Y) < reach,
                Normal = SimMath.Normalize(d),
                Point = (a.Position + b.Position) * 0.5f,
            };
            if (contact.Normal.LengthSquared == 0f)
                contact.Normal = new Vec2(0f, 1f);
            return contact;
        }
    }

    /// <summary>몸 충돌 판정 결과.</summary>
    public enum BodyOutcome : byte
    {
        /// <summary>둘 다 위력 기준 미만: 밀어내기만.</summary>
        None,
        Clash,
        FirstWins,
        SecondWins,
    }

    /// <summary>같은 기준 잡기(2026-12-06, Grip.SharedReach)의 대상 등급. 높을수록 먼저 잡는다.</summary>
    public enum ReachClass : byte
    {
        None = 0,
        /// <summary>조준선에서 조금 벗어났지만 보정 범위 안.</summary>
        Assist = 1,
        /// <summary>조준선이 몸에 닿음.</summary>
        Direct = 2,
    }

    /// <summary>잡기 판정 구간의 대상 후보 하나: 등급, 손에 닿는 거리, 파편 자리(상대면 −1), 중심.</summary>
    public struct ReachCandidate
    {
        public ReachClass Class;
        public float Distance;
        public int Slot;
        public Vec2 Center;

        public static ReachCandidate None => new ReachCandidate { Slot = -1 };

        /// <summary>a가 b보다 먼저 잡히는지: 등급이 높은 쪽, 같은 등급이면 손에 먼저 닿는 쪽. 완전히 같으면 거짓(먼저 있던 쪽 유지).</summary>
        public static bool Beats(in ReachCandidate a, in ReachCandidate b) =>
            a.Class > b.Class || (a.Class == b.Class && a.Class != ReachClass.None && a.Distance < b.Distance);
    }

    /// <summary>
    /// 한 틱의 같은 기준 잡기에서 두 선수의 파편 후보(TerrainDestruction.FindReach가 채움)와 판정 결과(집을 자리, 없으면 −1, 그리고 잡기 방향).
    /// 시뮬레이션 한 틱 안에서만 쓰는 값이라 상태·체크섬에 들어가지 않는다.
    /// </summary>
    public struct FragmentReach
    {
        public ReachCandidate Fragment0, Fragment1;
        public int Picked0, Picked1;
        public Vec2 Aim0, Aim1;
        /// <summary>
        /// 싹쓸이 잡기(2026-12-08 카드 4단계): 잡기 판정 첫 틱에 반경 안에 있던 주인 없는 바닥 파편 자리 비트(TerrainDestruction.FindReach)와,
        /// 상호작용 판정이 실제로 잡게 한 자리 비트(줍기는 TerrainDestruction.PickUpReached). 상대에게 잡히거나 잡기 풀기면 잡지 않는다.
        /// </summary>
        public int Sweep0, Sweep1;
        public int Swept0, Swept1;
        /// <summary>
        /// 돌진 잡기 안 A(Grip.LungeGrabFirst, 2026-12-09 0.3.0 QA 반영, TerrainDestruction.FindLungeContacts가 채움): 포획 돌진이 이번 틱 경로에서
        /// 처음 닿은 조각 자리(없으면 −1)와 경로 위 위치(0 출발점 ~ 1 도착점), 출발점, 첫 접촉 틱에 싹쓸이 반경 안인 줍기 조건 조각 비트.
        /// LungeTaken은 상호작용 판정이 실제로 잡게 한 조각 비트(줍기는 TerrainDestruction.PickUpReached), LungeDone은 상호작용 판정이 이 선수의 포획 돌진을 처리했는지.
        /// </summary>
        public int LungeSlot0, LungeSlot1;
        public float LungeAt0, LungeAt1;
        public Vec2 LungeFrom0, LungeFrom1;
        public int LungeSweep0, LungeSweep1;
        public int LungeTaken0, LungeTaken1;
        public bool LungeDone0, LungeDone1;

        public static FragmentReach None => new FragmentReach
        {
            Fragment0 = ReachCandidate.None,
            Fragment1 = ReachCandidate.None,
            Picked0 = -1,
            Picked1 = -1,
            LungeSlot0 = -1,
            LungeSlot1 = -1,
        };
    }

    /// <summary>
    /// 전투 공통 규칙(03-combat.md 3절)과 모드 A 돌진(4절).
    /// BeginTick: 각 파이터가 자기 상태와 입력만 보고 행동을 바꾼다(경직 진행, 공격 종료, 가드·패링, 공격·충전 시작, 돌진 발사).
    /// Freeze: 히트스탑 중인 파이터는 위치, 속도, 행동 타이머가 멈추고 새로 누른 버튼만 기록한다.
    /// ResolveInteractions: 이동이 끝난 두 파이터의 스냅숏 하나로 양쪽 판정(공격 판정 원, 몸 충돌 위력)을 모두 계산한 뒤
    /// 결과를 동시에 적용한다. 어느 단계에서도 파이터 번호로 우선순위를 정하지 않는다. 서로 동시에 맞히면 클래시다.
    /// </summary>
    public static class FighterCombat
    {
        /// <summary>히트스탑 중인 틱. 타이머를 하나 줄이고, 새로 누른 버튼을 히트스탑이 끝난 뒤로 미룬다.</summary>
        public static void Freeze(ref FighterState f, in InputFrame input, SimConfig config)
        {
            f.HitstopTicks--;
            var pressed = InputFrame.Pressed(input.Buttons, f.PrevButtons);
            f.PendingPresses |= pressed;
            if ((pressed & InputButtons.Jump) != 0)
                f.JumpBuffer = config.Movement.JumpBufferTicks;
        }

        /// <summary>
        /// 행동 전환. 이번 틱에 새로 눌린 버튼(히트스탑 동안 눌러 둔 것 포함)을 돌려준다.
        /// 경직이 끝나는 틱과 공격이 끝나는 틱에는 바로 다음 행동을 할 수 있다.
        /// </summary>
        public static InputButtons BeginTick(ref FighterState f, in InputFrame input, SimConfig config, int index, int tick, SimEventBuffer events)
        {
            ref readonly var c = ref config.Combat;
            var pressed = InputFrame.Pressed(input.Buttons, f.PrevButtons) | f.PendingPresses;
            f.PendingPresses = InputButtons.None;

            if (f.ContactCooldown > 0)
                f.ContactCooldown--;
            if (f.BoundaryImmunityTicks > 0)
                f.BoundaryImmunityTicks--;
            if (f.BoxDamageTicks > 0 && --f.BoxDamageTicks == 0)
                f.BoxDamageSum = 0;
            if (f.AttackBuffer > 0)
                f.AttackBuffer--;
            if (f.GrabProtectTicks > 0)
                f.GrabProtectTicks--;
            // 헛잡기 후 손을 거두는 시간(Grip.WhiffMove). 히트스탑 중에는 다른 타이머처럼 멈춘다(Freeze).
            if (f.GrabLockTicks > 0)
                f.GrabLockTicks--;
            // 기록 호환(2026-11-11 폼 전투 제거): 가드 기능은 없지만 가드 비트를 누른 뒤 지난 틱은 체크섬에 들어가므로 계속 센다.
            // 현재 키보드의 E(가드 비트)가 이 값을 바꾼다. 2단계(기록 v10)에서 필드와 함께 제거한다.
            f.TicksSinceGuardPress = (pressed & InputButtons.Guard) != 0 ? 0 : SimMath.Min(f.TicksSinceGuardPress + 1, FighterState.TimerCap);

            switch (f.Action)
            {
                case ActionState.Hitstun:
                case ActionState.Stagger:
                case ActionState.Recoil:
                case ActionState.Thrown:
                    if (f.StunTicks > 0)
                    {
                        f.StunTicks--;
                        return pressed;
                    }
                    if (f.IsLaunched)
                        f.ComboHits = 0;
                    // 재그랩 보호(5.2): 던져졌거나 벽꽝을 맞은 뒤 회복하면 잠시 잡히지 않는다.
                    if (c.Body.Enabled && (f.Action == ActionState.Thrown || f.SplatDamageTaken > 0))
                        f.GrabProtectTicks = c.Body.RegrabProtectTicks;
                    f.SplatDamageTaken = 0;
                    f.RestartAction(ActionState.Airborne);
                    break;
                case ActionState.Attack:
                    if (f.ActionTick < config.GetAttack(f.AttackId).TotalTicks)
                    {
                        // 몸 폼(5.1): 주먹 후딜 중 누른 좌클릭은 잠시 저장했다가 끝나면 시작한다.
                        if ((pressed & InputButtons.Attack) != 0
                            && (!c.Body.SeparateChargeInput
                                || ((input.Buttons | pressed) & InputButtons.Charge) == 0))
                            f.AttackBuffer = c.Body.PunchBufferTicks;
                        return pressed;
                    }
                    f.AttackId = FighterState.NoAttack;
                    f.AttackHasHit = false;
                    f.AttackDir = Vec2.Zero;
                    f.RestartAction(ActionState.Airborne);
                    if (f.AttackBuffer > 0)
                    {
                        f.AttackBuffer = 0;
                        pressed |= InputButtons.Attack;
                    }
                    break;
                case ActionState.Charge:
                    // 헛잡기 후 손을 거두는 동안(Grip.WhiffMove)은 충전 중 좌클릭도 잡기 자세로 바꾸지 않고 잠깐 기억만 한다.
                    // 다 거둔 뒤에도 그 좌클릭을 누르고 있으면 그때 잡기 자세로 바꾼다(후딜 중 누른 좌클릭과 같은 규칙).
                    if (f.GrabLockTicks > 0 && config.GrabEnabled)
                        BufferSlimeGrab(ref f, input, pressed);
                    else if (config.GrabEnabled && ((pressed & InputButtons.Grab) != 0
                        || (c.Grip.WhiffMove && f.AttackBuffer > 0 && input.Held(InputButtons.Grab))))
                    {
                        // 준비·충전 중 우클릭: 취소하고 잡기로 전환(비용 없음, 5.2 받아내기 최우선).
                        if (c.Grip.Enabled)
                            StartGripReady(ref f, input, index, tick, events);
                        else
                        {
                            StartGrab(ref f, AimFacing(input), index, tick, events, config);
                            f.AttackDir = AimOrMove(f, input);
                        }
                        return pressed;
                    }
                    BodyCharge(ref f, input, config, index, tick, events);
                    return pressed;
                case ActionState.Grab:
                    // 헛잡기 후 이동(Grip.WhiffMove): 판정 구간이 끝나면 바로 이동 상태로 돌아간다. 손을 거두는 후딜 틱 동안은 잡기만 막는다.
                    // 끝나는 틱은 예전 후딜이 끝나는 틱과 같다(판정 끝 + WhiffRecoveryTicks).
                    if (c.Grip.WhiffMove && f.ActionTick >= c.Grab.StartupTicks + c.Grab.ActiveTicks)
                    {
                        f.AttackDir = Vec2.Zero;
                        f.GrabLockTicks = (byte)SimMath.Clamp(c.Grab.WhiffRecoveryTicks, 0, byte.MaxValue);
                        f.RestartAction(ActionState.Airborne);
                        break;
                    }
                    // 시작 → 활성 → 헛잡기 후딜. 잡으면 상호작용 판정이 Holding으로 바꾼다.
                    if (f.ActionTick < c.Grab.TotalWhiffTicks)
                    {
                        if (c.Grip.SlimeHandling)
                            BufferSlimeGrab(ref f, input, pressed);
                        return pressed;
                    }
                    f.AttackDir = Vec2.Zero;
                    f.RestartAction(ActionState.Airborne);
                    break;
                case ActionState.Holding:
                    // 몸 폼(5.2): 좌클릭을 누르는 순간(탭/홀드 구분 없음) 커서 방향으로 던진다.
                    // 잡는 순간 이미 눌려 있던 좌클릭은 눌림이 아니므로 무시된다(뗐다가 다시 눌러야 한다).
                    // 최대 유지 시간 동안 던지지 않으면 놓아준다(단계 C 피드백: 자동 던짐 대신 해제). 방향 0 = 놓기.
                    // 리워크 조작(Grip)은 좌클릭이 Grab 비트다. 잡을 때 누르고 있던 좌클릭은 떼었다 다시 눌러야 던진다.
                    if (!f.ThrowPending && (pressed & (c.Grip.Enabled ? InputButtons.Grab : InputButtons.Attack)) != 0)
                    {
                        f.ThrowPending = true;
                        f.ThrowDirection = AimOrMove(f, input);
                    }
                    else if (!f.ThrowPending && f.ActionTick >= c.Grab.MaxHoldTicks)
                    {
                        f.ThrowPending = true;
                        f.ThrowDirection = Vec2.Zero;
                    }
                    else if (!f.ThrowPending && c.Grip.SlimeHandling)
                    {
                        // 슬라임 조작: 던지기 전에는 조준이 들고 있는 상대를 몸 둘레로 돌릴 목표 방향이다(실제 위치는 KeepHeld가 AttackDir에 남긴다).
                        f.ThrowDirection = AimOrMove(f, input);
                    }
                    return pressed;
                case ActionState.GripReady:
                    GripReady(ref f, input, pressed, config, index, tick, events);
                    return pressed;
                case ActionState.Lunge:
                    // 돌진 잡기(2026-12-08 카드 4단계)의 박치기는 그 자체가 잡기라 좌클릭을 기억하지 않는다
                    // (끝난 뒤 잡기 자세로 들어가 모은 것을 놓지 않게). 던지기는 돌진이 끝난 뒤 새로 누른다.
                    if (c.Grip.SlimeHandling && !CaptureLunge(f, config))
                        BufferSlimeGrab(ref f, input, pressed);
                    return pressed;
                case ActionState.KO:
                case ActionState.Held:
                    return pressed;
            }

            // 대시 중(구 몸 폼 조작)에는 공격·잡기를 받지 않는다.
            if (f.Action == ActionState.Dash && f.DashTicksLeft > 0)
                return pressed;

            if (f.GrabLockTicks > 0)
            {
                // 헛잡기 후 손을 거두는 동안(Grip.WhiffMove): 잡기 자세·잡기는 막고 좌클릭만 기억한다(예전 후딜 중 기억과 같은 규칙).
                // 이동·점프·박치기 충전은 그대로 아래로 이어진다.
                if (config.GrabEnabled)
                    BufferSlimeGrab(ref f, input, pressed);
            }
            // 슬라임 조작: 잡기 후딜·박치기 중에 누른 좌클릭을 이어 준다. 아직 누르고 있으면 자세로, 이미 뗐으면 다음 틱에 바로 잡는다.
            else if (c.Grip.SlimeHandling && f.AttackBuffer > 0 && (pressed & InputButtons.Grab) == 0 && config.GrabEnabled)
            {
                StartGripReady(ref f, input, index, tick, events);
                return pressed;
            }
            else if ((pressed & InputButtons.Grab) != 0 && (pressed & InputButtons.Attack) == 0 && config.GrabEnabled)
            {
                if (c.Grip.Enabled)
                {
                    StartGripReady(ref f, input, index, tick, events);
                    return pressed;
                }
                // 몸 폼: 잡기 판정은 커서 방향(등 뒤도 잡을 수 있다).
                StartGrab(ref f, AimFacing(input), index, tick, events, config);
                f.AttackDir = AimOrMove(f, input);
                return pressed;
            }

            // 현재 몸 폼은 Shift 차징과 주먹을 분리한다. 동시에 누르면 차징이 우선하며,
            // 차징 중 좌클릭은 위의 Charge 분기에서 소비하므로 나중에 주먹으로 이어지지 않는다.
            if (c.Body.SeparateChargeInput && (pressed & InputButtons.Charge) != 0)
            {
                f.AttackBuffer = 0;
                StartCharge(ref f, AimFacing(input));
                return pressed;
            }
            // 리워크 조작(Grip)에는 주먹이 없다. Attack 비트(키보드 F 등)는 전투에서 무시한다.
            if ((pressed & InputButtons.Attack) != 0 && !c.Grip.Enabled)
            {
                if (c.Body.SeparateChargeInput)
                {
                    StartAttack(ref f, AimFacing(input), AttackIds.Punch, index, tick, events);
                    f.AttackDir = AimOrMove(f, input);
                }
                else
                {
                    // 탭/홀드 조작(현재 결합 입력과 구 기록): 다음 틱부터 BodyCharge가 주먹과 박치기를 가른다.
                    StartCharge(ref f, AimFacing(input));
                }
            }
            return pressed;
        }

        static void StartAttack(ref FighterState f, int moveX, int attackId, int index, int tick, SimEventBuffer events)
        {
            // 공격을 시작하는 틱은 아직 조작 가능한 상태이므로 입력 쪽을 바라본다. 공격 중에는 바꾸지 않는다.
            if (moveX != 0)
                f.Facing = (sbyte)moveX;
            f.AttackId = attackId;
            f.AttackHasHit = false;
            f.AttackDir = Vec2.Zero;
            f.AttackFromAir = !f.Grounded;
            f.DashTicksLeft = 0;
            f.RestartAction(ActionState.Attack);
            events.Add(new SimEvent(tick, SimEventType.AttackStart, index, f.Position, new Vec2(f.Facing, 0f), attackId));
        }

        /// <param name="pressJudged">누를 때 잡기의 판정을 이미 거친 자세에서 뗀 잡기인가(Grip.SweepOncePerPress면 이 잡기는 싹쓸이를 다시 열지 않는다).</param>
        static void StartGrab(ref FighterState f, int moveX, int index, int tick, SimEventBuffer events, SimConfig config, bool pressJudged = false)
        {
            if (moveX != 0)
                f.Facing = (sbyte)moveX;
            f.DashTicksLeft = 0;
            f.ThrowPending = false;
            f.AttackBuffer = 0;
            f.AttackDir = Vec2.Zero;
            f.RestartAction(ActionState.Grab);
            // 싹쓸이 한 번(Grip.SweepOncePerPress, 2026-12-09 사용자 결정): 잡기 중에는 쓰지 않는 AttackHasHit(공격 행동에서만 읽음)에
            // "누를 때 잡기 판정을 이미 거침"을 남긴다. 상태 필드를 늘리지 않는다. 꺼진 설정은 건드리지 않아 예전 기록 그대로다.
            if (config.Combat.Grip.SweepOncePerPress)
                f.AttackHasHit = pressJudged;
            events.Add(new SimEvent(tick, SimEventType.GrabStart, index, f.Position, new Vec2(f.Facing, 0f), 0f));
        }

        static void StartCharge(ref FighterState f, int moveX)
        {
            if (moveX != 0)
                f.Facing = (sbyte)moveX;
            f.DashTicksLeft = 0;
            f.RestartAction(ActionState.Charge);
        }

        /// <summary>잡기 자세에 들어간다(리워크 조작). 손이 향하는 방향(AttackDir)은 매 틱 조준을 따른다.</summary>
        static void StartGripReady(ref FighterState f, in InputFrame input, int index, int tick, SimEventBuffer events)
        {
            int facing = AimFacing(input);
            if (facing != 0)
                f.Facing = (sbyte)facing;
            f.DashTicksLeft = 0;
            f.ThrowPending = false;
            f.AttackBuffer = 0;
            f.AttackDir = AimOrMove(f, input);
            f.RestartAction(ActionState.GripReady);
            events.Add(new SimEvent(tick, SimEventType.GrabStart, index, f.Position, f.AttackDir, 1f));
        }

        /// <summary>
        /// 잡기 자세 한 틱: 손은 조준을 따라가고(바라보는 쪽도), 몸은 이동키로 천천히 걷는다(FighterMovement).
        /// 좌클릭을 떼거나 최대 유지 시간이 지나면 조준 쪽으로 한 걸음 들어가며 잡기(시작 → 활성 → 헛잡기)로 넘어간다. 우클릭은 차징으로 바꾼다.
        /// </summary>
        static void GripReady(ref FighterState f, in InputFrame input, InputButtons pressed, SimConfig config, int index, int tick, SimEventBuffer events)
        {
            ref readonly var grip = ref config.Combat.Grip;
            int facing = AimFacing(input);
            if (facing != 0)
                f.Facing = (sbyte)facing;
            f.AttackDir = AimOrMove(f, input);
            if ((pressed & InputButtons.Charge) != 0)
            {
                StartCharge(ref f, facing);
                return;
            }
            bool expired = grip.ReadyMaxTicks > 0 && f.ActionTick >= grip.ReadyMaxTicks;
            if (input.Held(InputButtons.Grab) && !expired)
                return;
            var dir = f.AttackDir;
            // 누를 때 잡기의 판정 틱(자세 ReadyStartupTicks째)은 이 틱 입력 처리 뒤에 온다. 그래서 그보다 늦게 뗐을 때만 판정을 거친 것이다.
            bool pressJudged = grip.PressGrab && f.ActionTick > grip.ReadyStartupTicks;
            StartGrab(ref f, facing, index, tick, events, config, pressJudged);
            f.AttackDir = dir;
            if (f.Grounded && grip.StepSpeed > 0f)
            {
                // 한 걸음: 조준의 좌우 쪽으로 짧게 들어간다(잡기 중 땅 감속이 곧 멈춘다). 이미 그쪽으로 더 빠르면 그대로 둔다.
                float side = dir.X > SimMath.Epsilon ? 1f : dir.X < -SimMath.Epsilon ? -1f : f.Facing;
                // 헛잡기 후 이동(Grip.WhiffMove, 2026-12-06): 이동키를 조준 반대쪽으로 누르고 있으면 한 걸음이 달리기를 뒤집지 않는다
                // (걷다가 등 뒤를 짧게 잡아도 멈칫하지 않게). 이동키가 없거나 조준 쪽이면 예전처럼 한 걸음 들어간다.
                bool keepRun = grip.WhiffMove && input.MoveX != 0 && input.MoveX != (int)side;
                if (!keepRun && f.Velocity.X * side < grip.StepSpeed)
                    f.Velocity.X = side * grip.StepSpeed;
            }
        }

        /// <summary>슬라임 조작의 좌클릭 기억 틱(연습 빌드와 같은 6틱). 누르고 있는 동안은 계속 새로 기억한다.</summary>
        const int SlimeGrabBufferTicks = 6;

        /// <summary>
        /// 슬라임 조작: 잡기를 받을 수 없는 행동(잡기 후딜·박치기) 중 좌클릭을 누르면 AttackBuffer(리워크 조작에는 주먹이 없어 비어 있음)에 기억한다.
        /// 누르고 있는 동안은 기억을 새로 하고, 뗀 뒤에는 짧게만 남는다. 상태 필드를 늘리지 않아 스냅숏 크기가 그대로다.
        /// </summary>
        static void BufferSlimeGrab(ref FighterState f, in InputFrame input, InputButtons pressed)
        {
            if ((pressed & InputButtons.Grab) != 0 || (f.AttackBuffer > 0 && input.Held(InputButtons.Grab)))
                f.AttackBuffer = SlimeGrabBufferTicks;
        }

        /// <summary>
        /// 잡기 자세에서 받아내기가 켜져 있는지(리워크 조작). 타이밍 받아내기(Grip.TimedCatch, 2026-12-09)에서는 자세 유지만으로는 받아내지 않는다.
        /// </summary>
        public static bool IsCatchReady(in FighterState f, SimConfig config) =>
            config.Combat.Grip.Enabled && !config.Combat.Grip.TimedCatch && f.Action == ActionState.GripReady && f.ActionTick >= config.Combat.Grip.ReadyStartupTicks;

        /// <summary>
        /// 누를 때 잡기(Grip.PressGrab, 2026-12-09 0.3.0 QA 반영)의 판정 틱: 잡기 자세 ReadyStartupTicks째 한 틱.
        /// 떼서 잡기와 같은 상자·ClassifyReach·파편 고르기로 판정하며 사건 "잡기 판정"이다. 헛잡기 후 손을 거두는 동안은 자세에 들어가지 못한다.
        /// </summary>
        public static bool IsPressJudge(in FighterState f, SimConfig config) =>
            config.Combat.Grip.PressGrab && f.Action == ActionState.GripReady && f.ActionTick == config.Combat.Grip.ReadyStartupTicks;

        /// <summary>잡기 판정을 하는 틱: 떼서 잡기의 판정 구간, 또는 누를 때 잡기의 판정 틱.</summary>
        public static bool IsGrabJudging(in FighterState f, SimConfig config) => IsGrabActive(f, config) || IsPressJudge(f, config);

        /// <summary>
        /// 날아오는 박치기를 받아내는 틱. 예전 규칙은 잡기 판정 구간과 자세 유지(IsCatchReady).
        /// 타이밍 받아내기(Grip.TimedCatch, 2026-12-09 사용자 결정)는 떼서 잡기의 CatchFromTick(뗀 틱 0부터) ~ 판정 끝, 그리고 누를 때 잡기의 판정 틱만.
        /// </summary>
        public static bool IsCatching(in FighterState f, SimConfig config)
        {
            ref readonly var grip = ref config.Combat.Grip;
            if (!grip.TimedCatch)
                return IsGrabActive(f, config) || IsCatchReady(f, config);
            if (f.Action == ActionState.Grab)
                return f.ActionTick >= grip.CatchFromTick && f.ActionTick < config.Combat.Grab.StartupTicks + config.Combat.Grab.ActiveTicks;
            return IsPressJudge(f, config);
        }

        /// <summary>조준(없으면 이동 입력)의 좌우. 0이면 바꾸지 않는다.</summary>
        static int AimFacing(in InputFrame input)
        {
            if (AimDirections.TryGet(input.Aim, out var aim))
                return aim.X > SimMath.Epsilon ? 1 : aim.X < -SimMath.Epsilon ? -1 : 0;
            return input.MoveX;
        }

        /// <summary>조준 방향. 조준이 없으면 8방향 입력, 그것도 없으면 바라보는 쪽.</summary>
        public static Vec2 AimOrMove(in FighterState f, in InputFrame input)
        {
            if (AimDirections.TryGet(input.Aim, out var aim))
                return aim;
            return input.MoveX == 0 && input.MoveY == 0 ? new Vec2(f.Facing, 0f) : SimMath.Normalize(new Vec2(input.MoveX, input.MoveY));
        }

        /// <summary>
        /// 몸 폼 차징. 행동 틱 = 누른 뒤 지난 틱. 별도 Charge 입력의 구 기록은 T 전에 떼면 취소한다.
        /// 좌클릭은 T 전에 떼면 선딜 진행분을 이어받아 주먹. T 이후는 뗀 틱의 조준으로 박치기(충전은 T부터 센다).
        /// 현재 규칙은 최소 충전에 못 미친 해제를 공격 없이 취소한다. 최대 충전 뒤 유지 시간이 지나면 자동 발사.
        /// </summary>
        static void BodyCharge(ref FighterState f, in InputFrame input, SimConfig config, int index, int tick, SimEventBuffer events)
        {
            ref readonly var c = ref config.Combat;
            int t = c.Body.TapHoldTicks;
            int facing = AimFacing(input);
            if (facing != 0)
                f.Facing = (sbyte)facing;
            if (c.Grip.Enabled)
            {
                // 리워크 박치기 단계: 누르고 있으면 모으고(최대 유지 뒤 자동 출발), 1단 전에 떼면 취소, 그 뒤는 단계 속도로 출발.
                if (input.Held(InputButtons.Charge) && f.ActionTick < c.Grip.AutoReleaseTicks)
                    return;
                if (f.ActionTick < c.Grip.Stage1Ticks)
                {
                    f.RestartAction(ActionState.Airborne);
                    f.AttackDir = Vec2.Zero;
                    f.AttackBuffer = 0;
                    return;
                }
                Launch(ref f, input, config, index, tick, events);
                return;
            }
            bool held = input.Held(c.Body.SeparateChargeInput ? InputButtons.Charge : InputButtons.Attack);
            if (held && f.ActionTick < t + c.Charge.FullChargeTicks + c.Charge.FullChargeHoldTicks)
                return;
            if (f.ActionTick < t)
            {
                if (c.Body.SeparateChargeInput)
                {
                    f.RestartAction(ActionState.Airborne);
                    return;
                }
                int elapsed = f.ActionTick;
                StartAttack(ref f, 0, AttackIds.Punch, index, tick, events);
                f.AttackDir = AimOrMove(f, input);
                f.ActionTick = SimMath.Min(elapsed, config.GetAttack(AttackIds.Punch).StartupTicks);
                return;
            }
            if (ChargeTicks(f, config) < c.Body.MinLungeChargeTicks)
            {
                f.RestartAction(ActionState.Airborne);
                f.AttackDir = Vec2.Zero;
                f.AttackBuffer = 0;
                return;
            }
            Launch(ref f, input, config, index, tick, events);
        }

        /// <summary>몸 폼이 최소 충전까지 마쳐 해제하면 박치기가 나가는지. 연출과 봇의 대응에 쓴다.</summary>
        public static bool IsLungeReady(in FighterState f, SimConfig config) =>
            f.Action == ActionState.Charge
            && f.ActionTick >= (config.Combat.Grip.Enabled ? config.Combat.Grip.Stage1Ticks
                : config.Combat.Body.TapHoldTicks + config.Combat.Body.MinLungeChargeTicks);

        /// <summary>
        /// 리워크 박치기 단계(2026-11-24): 충전 중이면 지금 떼었을 때 나갈 단계(0 = 취소, 1·2·3). 리워크 조작이 아니면 0.
        /// 연출(단계 소리·자세)과 출발 속도가 같은 값을 쓴다.
        /// </summary>
        public static int LungeStage(in FighterState f, SimConfig config)
        {
            ref readonly var g = ref config.Combat.Grip;
            if (!g.Enabled || f.Action != ActionState.Charge)
                return 0;
            return f.ActionTick >= g.Stage3Ticks ? 3 : f.ActionTick >= g.Stage2Ticks ? 2 : f.ActionTick >= g.Stage1Ticks ? 1 : 0;
        }

        static float StageSpeed(int stage, in GripParams g) => stage >= 3 ? g.Stage3Speed : stage == 2 ? g.Stage2Speed : g.Stage1Speed;

        /// <summary>충전 진행 틱(탭/홀드 임계 T 이후부터). 연출의 충전 단계에 쓴다.</summary>
        public static int ChargeTicks(in FighterState f, SimConfig config) =>
            SimMath.Max(0, f.ActionTick - config.Combat.Body.TapHoldTicks);

        /// <summary>
        /// 돌진 발사: 충전 틱(행동 틱)에 따라 18 → 34, 방향은 이번 틱의 8방향 입력(중립이면 바라보는 쪽).
        /// 몸 폼(CR-004)은 조준 방향, 충전은 탭/홀드 임계 뒤부터 센다.
        /// </summary>
        static void Launch(ref FighterState f, in InputFrame input, SimConfig config, int index, int tick, SimEventBuffer events)
        {
            // 증강(5.4): 즉발 돌진은 고정 속도, 속도 배율은 충전형·즉발 모두에 곱한다.
            // 지금의 카드 세 장은 효과가 없어 두 값이 바뀌지 않는다(폼 시대 증강 카탈로그는 설정 해시용으로 남아 있다).
            var aug = Augments.Compute(f.Augments, config);
            // 리워크(2026-11-26): 출발 단계를 남긴다(벽 파괴 역할이 감속과 상관없이 단계를 따른다).
            if (config.Combat.Grip.Enabled)
                f.LungeStage = (byte)SimMath.Max(1, LungeStage(f, config));
            float baseSpeed = config.Combat.Grip.Enabled ? StageSpeed(LungeStage(f, config), config.Combat.Grip)
                : aug.InstantLunge ? config.Combat.Charge.InstantLungeSpeed : config.Combat.Charge.LungeSpeed(ChargeTicks(f, config));
            // 돌진 잡기(2026-12-08 카드 4단계): 2장은 출발 속도 배율(카드가 없으면 1이라 그대로).
            float speed = baseSpeed * aug.LungeSpeedMul * Augments.LungeLaunchScale(f.Augments, config);
            if (aug.InstantLunge)
                events.Add(new SimEvent(tick, SimEventType.AugmentActive, index, f.Position, Vec2.Zero, aug.LaunchSlotOwner));
            if (aug.LungeSpeedMul != 1f)
                events.Add(new SimEvent(tick, SimEventType.AugmentActive, index, f.Position, Vec2.Zero, AugmentCatalog.LungeSpeed));
            var direction = AimOrMove(f, input);
            int facing = AimFacing(input);
            if (facing != 0)
                f.Facing = (sbyte)facing;
            f.Velocity = direction * speed;
            f.LungeBounces = 0;
            f.JumpCutEligible = false;
            if (f.Velocity.Y > 0f)
            {
                f.Grounded = false;
                f.GroundBox = FighterState.NoBox;
            }
            f.RestartAction(ActionState.Lunge);
            events.Add(new SimEvent(tick, SimEventType.LungeStart, index, f.Position, direction, speed));
        }

        /// <summary>공격 판정이 활성 틱인지.</summary>
        public static bool IsHitboxActive(in FighterState f, SimConfig config)
        {
            if (f.Action != ActionState.Attack || f.AttackId == FighterState.NoAttack)
                return false;
            ref readonly var attack = ref config.GetAttack(f.AttackId);
            int k = f.ActionTick - attack.StartupTicks;
            return k >= 0 && k < attack.ActiveTicks;
        }

        /// <summary>활성 판정 원의 월드 위치. 활성 첫 틱에 Start, 가운데에 Mid, 마지막 틱에 End.</summary>
        public static Vec2 CircleCenter(in FighterState f, in AttackDef attack, in HitCircle circle)
        {
            int k = f.ActionTick - attack.StartupTicks;
            float t = attack.ActiveTicks > 1 ? (float)k / (attack.ActiveTicks - 1) : 0f;
            return f.Position + AttackOffset(f, circle.At(t));
        }

        /// <summary>
        /// 공격 기준 좌표(앞 +x, 위 +y) → 월드 오프셋. 조준 공격(AttackDir)은 x축을 조준 방향으로 돌리고 y축은 화면 위쪽에 가까운 수직으로 잡아
        /// 좌우 대칭이 그대로 유지된다. 그 외는 바라보는 쪽으로 좌우만 뒤집는다.
        /// </summary>
        public static Vec2 AttackOffset(in FighterState f, Vec2 local)
        {
            var d = f.AttackDir;
            if (d.X == 0f && d.Y == 0f)
                return new Vec2(local.X * f.Facing, local.Y);
            var up = d.X >= 0f ? new Vec2(-d.Y, d.X) : new Vec2(d.Y, -d.X);
            return d * local.X + up * local.Y;
        }

        /// <summary>몸 충돌의 공격성 가중치: 돌진은 LungeAggression, 대시는 튜닝 값(CR-003 기본 0), 그 외 0.</summary>
        public static float Aggression(in FighterState f, SimConfig config)
        {
            if (f.Action == ActionState.Lunge)
                return config.Combat.Charge.LungeAggression;
            if (f.Action == ActionState.Dash && f.DashTicksLeft > 0)
                return config.Combat.Charge.DashAggression;
            return 0f;
        }

        /// <summary>법선 쪽 속도 × 가중치. 상대에게서 멀어지는 속도는 0.</summary>
        public static float Power(in FighterState f, Vec2 towardOther, SimConfig config) =>
            SimMath.Max(0f, Vec2.Dot(f.Velocity, towardOther)) * Aggression(f, config);

        /// <summary>공격을 받을 수 있는지. KO, 그리고 연속 명중 상한에 닿은 피격 경직 중에는 맞지 않는다.</summary>
        public static bool CanBeHit(in FighterState f, SimConfig config) =>
            f.Action != ActionState.KO && !(f.IsLaunched && f.ComboHits >= config.Combat.MaxComboHits);

        /// <summary>잡을 수 있는지. 피격 경직, 던져지는 중, KO, 이미 붙잡힌 상대는 잡히지 않는다. 비틀거림은 잡힌다.</summary>
        public static bool CanBeGrabbed(in FighterState f) =>
            f.Action != ActionState.Hitstun && f.Action != ActionState.Thrown && f.Action != ActionState.KO
            && f.Action != ActionState.Held && f.Action != ActionState.Holding && f.GrabProtectTicks == 0;

        /// <summary>잡기 상자가 활성인 틱인지.</summary>
        public static bool IsGrabActive(in FighterState f, SimConfig config)
        {
            if (f.Action != ActionState.Grab)
                return false;
            ref readonly var g = ref config.Combat.Grab;
            return f.ActionTick >= g.StartupTicks && f.ActionTick < g.StartupTicks + g.ActiveTicks;
        }

        /// <summary>잡기 시작 또는 판정 중(헛잡기 후딜 전). 이때 잡히면 잡기 풀기가 된다.</summary>
        public static bool IsGrabbing(in FighterState f, SimConfig config) =>
            f.Action == ActionState.Grab && f.ActionTick < config.Combat.Grab.StartupTicks + config.Combat.Grab.ActiveTicks;

        /// <summary>잡기 상자(몸 앞 0.65, 폭 0.7, 높이 0.9)의 월드 중심.</summary>
        public static Vec2 GrabBoxCenter(in FighterState f, SimConfig config)
        {
            // 몸 폼(CR-004): 잡기를 시작한 틱의 커서 방향(AttackDir) 쪽. 그 외는 바라보는 쪽.
            var d = f.AttackDir;
            if (d.X != 0f || d.Y != 0f)
                return f.Position + d * config.Combat.Grab.BoxOffset;
            return new Vec2(f.Position.X + config.Combat.Grab.BoxOffset * f.Facing, f.Position.Y);
        }

        static bool GrabTouches(in FighterState grabber, in FighterState target, SimConfig config)
        {
            ref readonly var g = ref config.Combat.Grab;
            var center = GrabBoxCenter(grabber, config);
            float half = config.HalfBody;
            return SimMath.Abs(target.Position.X - center.X) < g.BoxWidth * 0.5f + half
                && SimMath.Abs(target.Position.Y - center.Y) < g.BoxHeight * 0.5f + half;
        }

        static bool TouchesBody(in FighterState attacker, SimConfig config, Vec2 target, out Vec2 point)
        {
            ref readonly var attack = ref config.GetAttack(attacker.AttackId);
            float half = config.HalfBody;
            for (int i = 0; i < attack.UsedCircles; i++)
            {
                var circle = attack.GetCircle(i);
                var center = CircleCenter(attacker, attack, circle);
                var closest = new Vec2(
                    SimMath.Clamp(center.X, target.X - half, target.X + half),
                    SimMath.Clamp(center.Y, target.Y - half, target.Y + half));
                if ((closest - center).LengthSquared <= circle.Radius * circle.Radius)
                {
                    point = closest;
                    return true;
                }
            }
            point = default;
            return false;
        }

        static bool CirclesTouch(in FighterState a, in FighterState b, SimConfig config, out Vec2 point)
        {
            ref readonly var attackA = ref config.GetAttack(a.AttackId);
            ref readonly var attackB = ref config.GetAttack(b.AttackId);
            for (int i = 0; i < attackA.UsedCircles; i++)
            {
                var circleA = attackA.GetCircle(i);
                var centerA = CircleCenter(a, attackA, circleA);
                for (int j = 0; j < attackB.UsedCircles; j++)
                {
                    var circleB = attackB.GetCircle(j);
                    var centerB = CircleCenter(b, attackB, circleB);
                    float reach = circleA.Radius + circleB.Radius;
                    if ((centerB - centerA).LengthSquared <= reach * reach)
                    {
                        point = (centerA + centerB) * 0.5f;
                        return true;
                    }
                }
            }
            point = default;
            return false;
        }

        /// <summary>
        /// 상호작용 판정. 이동 후 스냅숏에서 양쪽 공격을 모두 계산한다.
        /// 공격 판정 원: 판정 원끼리 닿거나 서로의 몸을 동시에 맞히면 클래시, 한쪽만 맞히면 받는 쪽 상태에 따라 패링·가드·명중.
        /// 몸 충돌(모드 A): 위력이 둘 다 기준 미만이면 밀어내기만, 둘 다 기준 이상이고 차이가 작으면 클래시, 그 외 높은 쪽 승리.
        /// 결과가 서로 배타적이므로 스냅숏에서 계산해 적용하면 동시 적용과 같다.
        /// </summary>
        /// <remarks>
        /// 순서: 던지기(붙잡은 쪽이 놓기로 한 경우) → 판정 원 → 몸 충돌 → 잡기. 앞 단계에서 결과가 나면 뒤 단계는 하지 않으므로
        /// 상성표(03-combat.md 2절)의 "공격이 닿으면 공격 승, 아니면 잡힘"이 그대로 성립한다.
        /// </remarks>
        public static void ResolveInteractions(ref FighterState a, ref FighterState b, bool frozenA, bool frozenB, in BodyContact contact, SimConfig config, ArenaDef arena, int tick, SimEventBuffer events)
        {
            var reach = FragmentReach.None;
            ResolveInteractions(ref a, ref b, frozenA, frozenB, contact, config, arena, tick, events, ref reach);
        }

        /// <param name="reach">
        /// 같은 기준 잡기(Grip.SharedReach): 이번 틱 두 선수의 파편 후보(TerrainDestruction.FindReach). 잡기 단계에서 상대 대신 파편을 고르면
        /// Picked0·Picked1에 그 자리를 남기고(줍기는 TerrainDestruction.PickUpReached), 앞 단계에서 결과가 나 잡기 단계를 건너뛰면 파편도 줍지 않는다.
        /// </param>
        public static void ResolveInteractions(ref FighterState a, ref FighterState b, bool frozenA, bool frozenB, in BodyContact contact, SimConfig config, ArenaDef arena, int tick, SimEventBuffer events,
            ref FragmentReach reach)
        {
            if (a.ThrowPending)
            {
                Throw(ref a, ref b, 1, config, arena, tick, events);
                return;
            }
            if (b.ThrowPending)
            {
                Throw(ref b, ref a, 0, config, arena, tick, events);
                return;
            }
            if (config.Combat.Body.Enabled)
            {
                // 돌진 잡기(2026-12-08 카드 4단계): 상대를 잡은 포획 돌진이 끝났으면(속도·시간·벽) 든 채로 들기 상태가 된다.
                FinishCapture(ref a, b, config);
                FinishCapture(ref b, a, config);
                // 잡은 채로 움직이면 잡힌 쪽이 따라온다(5.2). 포획 돌진 중에도 같다.
                if (HoldsOpponent(a, config) && b.Action == ActionState.Held)
                {
                    KeepHeld(ref a, ref b, config, arena);
                    // 포획 돌진은 잡은 상대와 몸 충돌·잡기 판정을 하지 않는다(직접 피해 없음, 카드 4단계).
                    if (a.Action == ActionState.Lunge)
                        return;
                }
                else if (HoldsOpponent(b, config) && a.Action == ActionState.Held)
                {
                    KeepHeld(ref b, ref a, config, arena);
                    if (b.Action == ActionState.Lunge)
                        return;
                }
                // 받아내기(5.2): 잡기 판정이 박치기 중인 상대와 겹치면 잡기 성공. 같은 틱의 박치기 타격보다 먼저 처리한다.
                // 포획 돌진(돌진 잡기)도 박치기라 받아낼 수 있다(받아내기 규칙 그대로).
                if (Catch(ref a, ref b, frozenA, frozenB, config, arena, tick, events))
                    return;
                // 돌진 잡기: 박치기 명중 처리 자리를 포획이 차지한다(카드 연결 규칙 9). 경로에 닿은 상대를 피해 없이 잡고 돌진은 이어진다.
                // 안 A(Grip.LungeGrabFirst, 2026-12-09): 경로에서 처음 닿은 대상 하나를 잡고 그 자리에서 돌진을 끝낸다.
                if (config.Combat.Grip.LungeGrabFirst
                    ? ResolveLungeCaptureFirst(ref a, ref b, frozenA, frozenB, config, arena, tick, events, ref reach)
                    : ResolveLungeCapture(ref a, ref b, frozenA, frozenB, config, arena, tick, events))
                    return;
            }
            var snapA = a;
            var snapB = b;
            if (ResolveHitboxes(ref a, ref b, snapA, snapB, frozenA, frozenB, config, tick, events))
                return;
            if (!frozenA && !frozenB && contact.Touching && ResolveBodies(ref a, ref b, snapA, snapB, contact, config, tick, events))
                return;
            if (config.Combat.Grip.SharedReach)
                ResolveSharedReach(ref a, ref b, snapA, snapB, frozenA, frozenB, true, config, arena, tick, events, ref reach);
            else
                ResolveGrabs(ref a, ref b, snapA, snapB, frozenA, frozenB, config, arena, tick, events);
        }

        /// <summary>
        /// 두 선수 사이 판정을 하지 않는 틱(결과 공간의 재등장 낙하 등)의 같은 기준 잡기: 상대는 후보에서 빼고 파편만 고른다.
        /// </summary>
        public static void ResolveFragmentReach(ref FighterState a, ref FighterState b, bool frozenA, bool frozenB, SimConfig config, int tick, ref FragmentReach reach)
        {
            if (!config.Combat.Grip.SharedReach)
                return;
            var snapA = a;
            var snapB = b;
            ResolveSharedReach(ref a, ref b, snapA, snapB, frozenA, frozenB, false, config, null, tick, null, ref reach);
        }

        /// <summary>
        /// 같은 기준 잡기(2026-12-06, Grip.SharedReach): 잡기 판정 구간인 선수는 상대와 파편 후보 중 먼저 잡히는 쪽(ReachCandidate.Beats, 같으면 상대)을 고른다.
        /// 상대를 고른 경우는 예전 잡기 규칙 그대로(서로 잡거나 잡기 중인 상대를 잡으면 잡기 풀기, 그때는 파편도 줍지 않음).
        /// 둘이 같은 조각을 고르면 예전 줍기 규칙처럼 가까운 쪽, 같으면 틱 홀짝. 진 쪽은 이번 틱에 아무것도 잡지 않고 판정 구간을 이어 간다.
        /// 파편을 고른 선수는 잡기를 끝내고 이동 상태로 돌아간다(헛잡기 아님).
        /// </summary>
        static void ResolveSharedReach(ref FighterState a, ref FighterState b, in FighterState snapA, in FighterState snapB, bool frozenA, bool frozenB, bool opponents,
            SimConfig config, ArenaDef arena, int tick, SimEventBuffer events, ref FragmentReach reach)
        {
            // 잡기 판정(떼서 잡기의 판정 구간·누를 때 잡기의 판정 틱)과 싹쓸이 판정 구간(Grip.SweepWindow면 판정 구간 내내)은 따로 본다.
            // 예전 설정은 싹쓸이가 판정 첫 틱에만 있어 둘이 같다.
            bool judgeA = !frozenA && IsGrabJudging(snapA, config);
            bool judgeB = !frozenB && IsGrabJudging(snapB, config);
            // 싹쓸이 잡기(2026-12-08 카드 4단계, 사건 "잡기 판정"): 반경 안의 상대와 바닥 파편을 모두 잡는다. 카드가 없으면 0.
            float sweepA = frozenA ? 0f : GrabSweepNow(snapA, config);
            float sweepB = frozenB ? 0f : GrabSweepNow(snapB, config);
            bool activeA = judgeA || sweepA > 0f;
            bool activeB = judgeB || sweepB > 0f;
            if (!activeA && !activeB)
                return;
            if (events != null && sweepA > 0f && GrabSweepStarts(snapA, config))
                events.Add(new SimEvent(tick, SimEventType.SweepGrab, 0, snapA.Position, Vec2.Zero, config.HalfBody + sweepA));
            if (events != null && sweepB > 0f && GrabSweepStarts(snapB, config))
                events.Add(new SimEvent(tick, SimEventType.SweepGrab, 1, snapB.Position, Vec2.Zero, config.HalfBody + sweepB));
            var opponentA = activeA && opponents && CanBeGrabbed(snapB) ? OpponentReach(snapA, snapB, sweepA, judgeA, config, arena) : ReachCandidate.None;
            var opponentB = activeB && opponents && CanBeGrabbed(snapA) ? OpponentReach(snapB, snapA, sweepB, judgeB, config, arena) : ReachCandidate.None;
            var fragmentA = judgeA ? reach.Fragment0 : ReachCandidate.None;
            var fragmentB = judgeB ? reach.Fragment1 : ReachCandidate.None;
            // 싹쓸이로 파편을 잡는 쪽은 상대와 파편 중 하나를 고르지 않는다(반경 안의 상대도 함께 잡는다).
            int sweptA = activeA ? reach.Sweep0 : 0;
            int sweptB = activeB ? reach.Sweep1 : 0;
            bool takeA = sweptA == 0 && ReachCandidate.Beats(fragmentA, opponentA);
            bool takeB = sweptB == 0 && ReachCandidate.Beats(fragmentB, opponentB);
            bool aGrabs = !takeA && opponentA.Class != ReachClass.None;
            bool bGrabs = !takeB && opponentB.Class != ReachClass.None;
            if (aGrabs || bGrabs)
            {
                // 잡기 풀기면 둘 다 아무것도 잡지 않는다(파편도). 상대에게 잡힌 쪽도 파편을 줍지 않는다.
                if ((aGrabs && bGrabs) || (aGrabs && IsGrabbing(snapB, config)) || (bGrabs && IsGrabbing(snapA, config)))
                {
                    GrabBreak(ref a, ref b, snapA, snapB, config, tick, events);
                    return;
                }
                if (aGrabs)
                {
                    Hold(ref a, ref b, 1, config, arena, tick, events);
                    reach.Swept0 = sweptA;
                    reach.Aim0 = GrabAim(snapA);
                }
                else
                {
                    Hold(ref b, ref a, 0, config, arena, tick, events);
                    reach.Swept1 = sweptB;
                    reach.Aim1 = GrabAim(snapB);
                }
                return;
            }
            if (takeA && takeB && fragmentA.Slot == fragmentB.Slot)
            {
                if (FirstIsCloser(snapA.Position, snapB.Position, fragmentA.Center, tick)) takeB = false; else takeA = false;
            }
            // 싹쓸이와 한 조각 줍기가 같은 조각을 노리면 예전 줍기 규칙처럼 가까운 쪽(같으면 틱 홀짝). 진 한 조각 줍기는 판정 구간을 이어 간다.
            // 둘 다 싹쓸이로 같은 조각을 노리는 경우는 줍는 곳(TerrainDestruction.PickUpReached)에서 같은 규칙으로 가른다.
            if (sweptA != 0 && takeB && (sweptA & (1 << fragmentB.Slot)) != 0)
            {
                if (FirstIsCloser(snapA.Position, snapB.Position, fragmentB.Center, tick)) takeB = false; else sweptA &= ~(1 << fragmentB.Slot);
            }
            if (sweptB != 0 && takeA && (sweptB & (1 << fragmentA.Slot)) != 0)
            {
                if (FirstIsCloser(snapB.Position, snapA.Position, fragmentA.Center, tick)) takeA = false; else sweptB &= ~(1 << fragmentA.Slot);
            }
            if (takeA)
                TakeFragment(ref a, fragmentA.Slot, ref reach.Picked0, ref reach.Aim0);
            if (takeB)
                TakeFragment(ref b, fragmentB.Slot, ref reach.Picked1, ref reach.Aim1);
            if (sweptA != 0)
            {
                TakeFragment(ref a, -1, ref reach.Picked0, ref reach.Aim0);
                reach.Swept0 = sweptA;
            }
            if (sweptB != 0)
            {
                TakeFragment(ref b, -1, ref reach.Picked1, ref reach.Aim1);
                reach.Swept1 = sweptB;
            }
        }

        /// <summary>같은 조각을 노리는 두 선수 중 첫째가 가까운지(같으면 틱 홀짝, 두 PC가 같은 결과).</summary>
        internal static bool FirstIsCloser(Vec2 first, Vec2 second, Vec2 center, int tick)
        {
            float d1 = (first - center).LengthSquared, d2 = (second - center).LengthSquared;
            return d1 < d2 || (d1 == d2 && (tick & 1) == 0);
        }

        static void TakeFragment(ref FighterState f, int slot, ref int picked, ref Vec2 aim)
        {
            aim = GrabAim(f);
            if (slot >= 0)
                picked = slot;
            f.AttackDir = Vec2.Zero;
            f.RestartAction(ActionState.Airborne);
        }

        /// <param name="sweep">싹쓸이 잡기 반경(몸 가장자리에서, 0이면 없음). 그 안이면 방향과 상관없이 잡는다.</param>
        /// <param name="judge">잡기 판정 틱인지(아니면 싹쓸이 반경만 본다: 싹쓸이 판정 구간의 나머지 틱).</param>
        static ReachCandidate OpponentReach(in FighterState grabber, in FighterState target, float sweep, bool judge, SimConfig config, ArenaDef arena)
        {
            if (sweep > 0f && InSweep(grabber.Position, target.Position, config.HalfBody, sweep, config, arena))
                return new ReachCandidate { Class = ReachClass.Direct, Distance = 0f, Slot = -1, Center = target.Position };
            if (!judge)
                return ReachCandidate.None;
            var reachClass = ClassifyReach(grabber, target.Position, config.HalfBody, config, out float distance);
            return new ReachCandidate { Class = reachClass, Distance = distance, Slot = -1, Center = target.Position };
        }

        // 카드 4단계(2026-12-08): 다중 들기 기반·싹쓸이 잡기·돌진 잡기 ------------------------------------------------

        /// <summary>
        /// 대상(중심 center, 반 크기 radius)이 몸 가장자리에서 sweep 안인지(중심 사이 거리 ≤ 몸 반 크기 + sweep + radius),
        /// 그리고 벽 너머가 아닌지(2026-12-08 사용자 결정, SweepSees). 경기장이 없으면 거리만 본다.
        /// </summary>
        internal static bool InSweep(Vec2 from, Vec2 center, float radius, float sweep, SimConfig config, ArenaDef arena)
        {
            float reach = config.HalfBody + sweep + radius;
            return (center - from).LengthSquared <= reach * reach && SweepSees(from, center, radius, arena);
        }

        /// <summary>
        /// 싹쓸이 잡기의 벽 막힘(2026-12-08 사용자 결정 "판정도 벽에 막히게"): 몸 중심에서 대상 중심까지의 선이 지형에 막히지 않으면 닿는다.
        /// 바닥에 놓인 조각은 선이 바닥 굴곡을 스칠 수 있어, 중심이 막히면 대상 윗점(중심 + 위로 radius)까지의 선도 본다.
        /// 표시(SweepReach로 그린 범위)와 같은 지형 교차(Projectiles.SegmentTerrain)를 쓴다.
        /// </summary>
        internal static bool SweepSees(Vec2 from, Vec2 center, float radius, ArenaDef arena)
        {
            if (arena == null)
                return true;
            if (Projectiles.SegmentTerrain(from, center - from, arena) >= 1f)
                return true;
            var top = new Vec2(center.X, center.Y + radius);
            return Projectiles.SegmentTerrain(from, top - from, arena) >= 1f;
        }

        /// <summary>
        /// 싹쓸이 범위 표시용: from에서 dir(단위 벡터) 쪽으로 지형에 막히기 전까지 닿는 거리(최대 max). 판정과 같은 지형 교차를 쓴다.
        /// </summary>
        public static float SweepReach(Vec2 from, Vec2 dir, float max, ArenaDef arena)
        {
            if (arena == null)
                return max;
            float t = Projectiles.SegmentTerrain(from, dir * max, arena);
            return t >= 1f ? max : max * SimMath.Max(0f, t);
        }

        /// <summary>
        /// 이 틱이 사건 "잡기 판정"(잡기 판정 첫 틱, 또는 포획 돌진이 출발한 틱)이면 싹쓸이 잡기 반경, 아니면 0.
        /// 돌진 잡기의 박치기는 잡기이므로 출발 틱이 잡기 판정이다(그래서 싹쓸이도 출발할 때 한 번 끌어온다).
        /// 2026-12-09 0.3.0 QA 반영: 싹쓸이 판정 구간(Grip.SweepWindow)이면 잡기는 판정 구간 내내(GrabSweepNow),
        /// 돌진 잡기 안 A(Grip.LungeGrabFirst)면 포획 돌진은 출발 틱이 아니라 첫 접촉 틱에 펼친다(ResolveLungeCaptureFirst, 여기서는 0).
        /// </summary>
        public static float SweepNow(in FighterState f, SimConfig config)
        {
            if (f.Action == ActionState.Lunge)
                return !config.Combat.Grip.LungeGrabFirst && f.ActionTick == 0 && CaptureLunge(f, config) ? Augments.SweepRadius(f.Augments, config) : 0f;
            return GrabSweepNow(f, config);
        }

        /// <summary>
        /// 잡기의 싹쓸이 반경(몸 가장자리에서). 예전 규칙은 판정 첫 틱에만 가득. 싹쓸이 판정 구간(Grip.SweepWindow)이면 판정 구간(누를 때 잡기는
        /// 자세의 같은 길이) 내내, 구간 안 k번째 틱(0부터)에 가득 × (구간 길이 − k) ÷ 구간 길이로 몸 가장자리 쪽으로 준다. 저장하지 않고 행동 틱으로 계산한다.
        /// </summary>
        public static float GrabSweepNow(in FighterState f, SimConfig config)
        {
            // 싹쓸이 한 번(Grip.SweepOncePerPress): 누를 때 잡기의 판정이 이미 싹쓸이한 자세에서 뗀 잡기는 다시 싹쓸이하지 않는다(잡기 판정은 그대로).
            if (config.Combat.Grip.SweepOncePerPress && f.Action == ActionState.Grab && f.AttackHasHit)
                return 0f;
            if (!config.Combat.Grip.SweepWindow)
                return f.Action == ActionState.Grab && f.ActionTick == config.Combat.Grab.StartupTicks ? Augments.SweepRadius(f.Augments, config) : 0f;
            int k = SweepWindowTick(f, config);
            if (k < 0)
                return 0f;
            float full = Augments.SweepRadius(f.Augments, config);
            int n = SimMath.Max(1, config.Combat.Grab.ActiveTicks);
            return full * (n - k) / n;
        }

        /// <summary>싹쓸이 사건(연출)을 남기는 틱: 판정 구간의 첫 틱.</summary>
        public static bool GrabSweepStarts(in FighterState f, SimConfig config) =>
            !config.Combat.Grip.SweepWindow || SweepWindowTick(f, config) == 0;

        /// <summary>싹쓸이 판정 구간 안 몇째 틱(0부터, 밖이면 −1): 잡기는 판정 구간, 누를 때 잡기는 자세 ReadyStartupTicks부터 같은 길이.</summary>
        static int SweepWindowTick(in FighterState f, SimConfig config)
        {
            ref readonly var g = ref config.Combat.Grab;
            int k;
            if (f.Action == ActionState.Grab)
                k = f.ActionTick - g.StartupTicks;
            else if (config.Combat.Grip.PressGrab && f.Action == ActionState.GripReady)
                k = f.ActionTick - config.Combat.Grip.ReadyStartupTicks;
            else
                return -1;
            return k >= 0 && k < g.ActiveTicks ? k : -1;
        }

        /// <summary>돌진 잡기의 포획 돌진 중인가(박치기 명중 처리 자리를 포획이 차지함). 상태로 저장하지 않고 행동과 카드로 매번 판단한다.</summary>
        public static bool CaptureLunge(in FighterState f, SimConfig config) =>
            f.Action == ActionState.Lunge && Augments.LungeCaptures(f.Augments, config);

        /// <summary>상대를 붙잡고 있는가: 들기 상태, 또는 상대를 잡은 채 포획 돌진 중.</summary>
        public static bool HoldsOpponent(in FighterState f, SimConfig config) =>
            f.Action == ActionState.Holding || CaptureLunge(f, config);

        /// <summary>
        /// 포획 돌진이 경로에서 상대를 잡는가. 지형에 막힌 뒤(튕김)로는 새로 잡지 않는다(Main은 벽에서 돌진이 끝난다).
        /// 출발 틱에 싹쓸이 반경이 있으면 그 안의 상대도 잡는다.
        /// </summary>
        static bool CapturesOpponent(in FighterState lunger, in FighterState target, SimConfig config, ArenaDef arena)
        {
            if (!CaptureLunge(lunger, config) || !CanBeGrabbed(target))
                return false;
            float sweep = SweepNow(lunger, config);
            if (sweep > 0f && InSweep(lunger.Position, target.Position, config.HalfBody, sweep, config, arena))
                return true;
            if (lunger.LungeBounces > 0)
                return false;
            float reach = config.HalfBody * 2f + config.Combat.PowerCards.LungeGrabReach;
            var d = target.Position - lunger.Position;
            return SimMath.Abs(d.X) <= reach && SimMath.Abs(d.Y) <= reach;
        }

        /// <summary>포획 돌진 판정: 서로 잡거나 잡기 중인 상대를 잡으면 잡기 풀기(예전 잡기 규칙), 아니면 잡은 쪽이 피해 없이 붙잡는다.</summary>
        static bool ResolveLungeCapture(ref FighterState a, ref FighterState b, bool frozenA, bool frozenB, SimConfig config, ArenaDef arena, int tick, SimEventBuffer events)
        {
            // 잡기 판정 첫 틱의 싹쓸이 사건은 ResolveSharedReach가 남긴다. 여기서는 포획 돌진이 출발한 틱만.
            float sweepA = frozenA || !CaptureLunge(a, config) ? 0f : SweepNow(a, config);
            float sweepB = frozenB || !CaptureLunge(b, config) ? 0f : SweepNow(b, config);
            if (events != null && sweepA > 0f)
                events.Add(new SimEvent(tick, SimEventType.SweepGrab, 0, a.Position, Vec2.Zero, config.HalfBody + sweepA));
            if (events != null && sweepB > 0f)
                events.Add(new SimEvent(tick, SimEventType.SweepGrab, 1, b.Position, Vec2.Zero, config.HalfBody + sweepB));
            bool aTakes = !frozenA && CapturesOpponent(a, b, config, arena);
            bool bTakes = !frozenB && CapturesOpponent(b, a, config, arena);
            if (!aTakes && !bTakes)
                return false;
            if ((aTakes && bTakes) || (aTakes && IsGrabbing(b, config)) || (bTakes && IsGrabbing(a, config)))
            {
                var snapA = a;
                var snapB = b;
                GrabBreak(ref a, ref b, snapA, snapB, config, tick, events);
                return true;
            }
            if (aTakes)
                Capture(ref a, ref b, 1, config, arena, tick, events);
            else
                Capture(ref b, ref a, 0, config, arena, tick, events);
            return true;
        }

        /// <summary>
        /// 돌진 잡기 안 A(Grip.LungeGrabFirst, 2026-12-09 0.3.0 QA 반영): 포획 돌진이 이번 틱 경로에서 처음 닿은 유효 대상 하나(상대, 또는
        /// TerrainDestruction.FindLungeContacts가 찾은 조각 중 경로에서 먼저인 것, 같으면 상대)를 잡고 그 자리에서 돌진을 끝낸다(곧바로 들기).
        /// 이 첫 접촉 틱이 사건 "잡기 판정"이라 싹쓸이 잡기가 있으면 닿은 자리에서 반경 그물이 한 번 펼쳐져 반경 안의 상대·바닥 조각도 함께 잡는다.
        /// 서로 잡거나 잡기 중인 상대를 잡으면 잡기 풀기(예전 규칙). 상대를 잡았거나 잡기 풀기면 참(박치기 명중 자리를 차지, 규칙 9).
        /// 조각만 잡았으면 거짓(돌진이 끝나 뒤 판정에 박치기로 나서지 않는다). 잡은 조각은 reach.LungeTaken으로 넘겨 PickUpReached가 든다.
        /// </summary>
        static bool ResolveLungeCaptureFirst(ref FighterState a, ref FighterState b, bool frozenA, bool frozenB, SimConfig config, ArenaDef arena, int tick,
            SimEventBuffer events, ref FragmentReach reach)
        {
            var snapA = a;
            var snapB = b;
            bool lungeA = !frozenA && CaptureLunge(snapA, config);
            bool lungeB = !frozenB && CaptureLunge(snapB, config);
            if (!lungeA && !lungeB)
                return false;
            reach.LungeDone0 |= lungeA;
            reach.LungeDone1 |= lungeB;
            FirstContact(snapA, snapB, lungeA, reach.LungeFrom0, reach.LungeSlot0, reach.LungeAt0, config, arena, out bool oppA, out bool fragA, out float sweepA);
            FirstContact(snapB, snapA, lungeB, reach.LungeFrom1, reach.LungeSlot1, reach.LungeAt1, config, arena, out bool oppB, out bool fragB, out float sweepB);
            if (!oppA && !fragA && !oppB && !fragB)
                return false;
            if (events != null && sweepA > 0f)
                events.Add(new SimEvent(tick, SimEventType.SweepGrab, 0, snapA.Position, Vec2.Zero, config.HalfBody + sweepA));
            if (events != null && sweepB > 0f)
                events.Add(new SimEvent(tick, SimEventType.SweepGrab, 1, snapB.Position, Vec2.Zero, config.HalfBody + sweepB));
            if ((oppA && oppB) || (oppA && IsGrabbing(snapB, config)) || (oppB && IsGrabbing(snapA, config)))
            {
                GrabBreak(ref a, ref b, snapA, snapB, config, tick, events);
                return true;
            }
            if (oppA || fragA)
            {
                if (oppA)
                    Capture(ref a, ref b, 1, config, arena, tick, events);
                EndCaptureLunge(ref a, oppA);
                reach.LungeTaken0 = (fragA ? 1 << reach.LungeSlot0 : 0) | (sweepA > 0f ? reach.LungeSweep0 : 0);
            }
            // 상대가 B를 잡았으면 B는 붙잡혀 돌진이 끝났다.
            if (!oppA && (oppB || fragB))
            {
                if (oppB)
                    Capture(ref b, ref a, 0, config, arena, tick, events);
                EndCaptureLunge(ref b, oppB);
                reach.LungeTaken1 = (fragB ? 1 << reach.LungeSlot1 : 0) | (sweepB > 0f ? reach.LungeSweep1 : 0);
            }
            return oppA || oppB;
        }

        /// <summary>
        /// 안 A의 첫 접촉: 상대가 닿았는지(지금 자리의 포획 상자, 튕긴 뒤로는 아님)와 경로 위 위치, 조각 후보(slot, at)를 비교해 먼저 닿은 쪽을 고른다.
        /// 닿았으면 싹쓸이 반경(가득)을 돌려주고 그 안의 상대도 잡는다.
        /// </summary>
        static void FirstContact(in FighterState lunger, in FighterState target, bool active, Vec2 from, int slot, float at, SimConfig config, ArenaDef arena,
            out bool opponent, out bool fragment, out float sweep)
        {
            opponent = fragment = false;
            sweep = 0f;
            if (!active)
                return;
            bool touch = false;
            float touchAt = 0f;
            if (CanBeGrabbed(target) && lunger.LungeBounces == 0)
            {
                float reach = config.HalfBody * 2f + config.Combat.PowerCards.LungeGrabReach;
                var d = target.Position - lunger.Position;
                touch = SimMath.Abs(d.X) <= reach && SimMath.Abs(d.Y) <= reach;
                var path = lunger.Position - from;
                float pathSq = path.LengthSquared;
                touchAt = pathSq > 0f ? SimMath.Clamp(Vec2.Dot(target.Position - from, path) / pathSq, 0f, 1f) : 0f;
            }
            bool shard = slot >= 0;
            if (!touch && !shard)
                return;
            bool opponentFirst = touch && (!shard || touchAt <= at);
            sweep = Augments.SweepRadius(lunger.Augments, config);
            opponent = opponentFirst || (sweep > 0f && CanBeGrabbed(target) && InSweep(lunger.Position, target.Position, config.HalfBody, sweep, config, arena));
            fragment = shard && !opponentFirst;
        }

        /// <summary>안 A: 잡은 자리에서 돌진을 끝낸다. 상대를 잡았으면 곧바로 들기, 조각만이면 이동 상태(든 조각은 던지기 입력을 기다린다).</summary>
        static void EndCaptureLunge(ref FighterState f, bool holding)
        {
            f.Velocity = Vec2.Zero;
            f.ThrowPending = false;
            f.RestartAction(holding ? ActionState.Holding : ActionState.Airborne);
        }

        /// <summary>포획: 상대를 피해·밀림 없이 붙잡아 몸 둘레의 닿은 쪽에 붙이고, 잡은 쪽은 남은 돌진을 이어 간다.</summary>
        static void Capture(ref FighterState lunger, ref FighterState victim, int victimIndex, SimConfig config, ArenaDef arena, int tick, SimEventBuffer events)
        {
            victim.StunTicks = 0;
            victim.ComboHits = 0;
            EnterStun(ref victim, ActionState.Held);
            victim.Velocity = Vec2.Zero;
            lunger.ThrowPending = false;
            lunger.AttackBuffer = 0;
            var onward = SimMath.Normalize(lunger.Velocity);
            if (onward.LengthSquared == 0f)
                onward = new Vec2(lunger.Facing, 0f);
            int index = SeatCarry(lunger, ref victim.Position, onward, config.HalfBody, config, arena);
            lunger.AttackDir = lunger.ThrowDirection = AimDirections.Direction(index);
            events?.Add(new SimEvent(tick, SimEventType.Grab, victimIndex, victim.Position, lunger.AttackDir, 0f));
        }

        /// <summary>
        /// 포획 돌진이 끝남(속도·시간이 다하거나 벽에 멈춤): 잡은 상대가 있으면 든 채로 들기 상태가 되어 던지기 입력을 기다린다.
        /// 돌진 잡기 카드를 가진 선수가 이동 상태인데 상대가 붙잡혀 있는 경우는 포획 돌진이 막 끝난 때뿐이다(그 밖의 잡기는 들기 상태에서 끝난다).
        /// </summary>
        static void FinishCapture(ref FighterState f, in FighterState other, SimConfig config)
        {
            if (other.Action != ActionState.Held || !f.InMovementState || !Augments.LungeCaptures(f.Augments, config))
                return;
            f.RestartAction(ActionState.Holding);
            f.ThrowPending = false;
        }

        /// <summary>잡기 방향: 잡기를 시작한 틱의 조준(AttackDir), 없으면 바라보는 쪽.</summary>
        static Vec2 GrabAim(in FighterState f) =>
            f.AttackDir.X != 0f || f.AttackDir.Y != 0f ? f.AttackDir : new Vec2(f.Facing, 0f);

        /// <summary>
        /// 같은 기준 잡기의 대상 등급(2026-12-06). 대상(중심 center, 반폭 radius)이 잡기 상자에 닿고, 몸 중심에서 잡기 방향으로 그은 조준선이
        /// 대상에 닿으면 Direct, 조준선에서 떨어진 거리가 radius + 조준선 위 거리 × Grip.AssistSlope 안이면 Assist, 그 밖은 None.
        /// distance는 손에 닿는 거리(조준선 위 거리 − radius)이고 작을수록 먼저 닿는다. 등 뒤(조준선 위 거리 0 이하)는 None.
        /// </summary>
        public static ReachClass ClassifyReach(in FighterState grabber, Vec2 center, float radius, SimConfig config, out float distance)
        {
            distance = 0f;
            ref readonly var g = ref config.Combat.Grab;
            var box = GrabBoxCenter(grabber, config);
            if (SimMath.Abs(center.X - box.X) >= g.BoxWidth * 0.5f + radius || SimMath.Abs(center.Y - box.Y) >= g.BoxHeight * 0.5f + radius)
                return ReachClass.None;
            var aim = GrabAim(grabber);
            var offset = center - grabber.Position;
            float along = Vec2.Dot(offset, aim);
            if (along <= 0f)
                return ReachClass.None;
            float across = SimMath.Abs(offset.X * aim.Y - offset.Y * aim.X);
            distance = along - radius;
            if (across <= radius)
                return ReachClass.Direct;
            return across <= radius + along * config.Combat.Grip.AssistSlope ? ReachClass.Assist : ReachClass.None;
        }

        public static void ResolveInteractions(ref FighterState a, ref FighterState b, bool frozenA, bool frozenB, SimConfig config, int tick, SimEventBuffer events)
            => ResolveInteractions(ref a, ref b, frozenA, frozenB, default, config, null, tick, events);

        /// <summary>
        /// 잡기: 활성 잡기 상자가 잡을 수 있는 상대에게 닿으면 붙잡는다. 서로 닿거나, 상대가 잡기 시작·판정 중이면 잡기 풀기.
        /// </summary>
        static void ResolveGrabs(ref FighterState a, ref FighterState b, in FighterState snapA, in FighterState snapB, bool frozenA, bool frozenB, SimConfig config, ArenaDef arena, int tick, SimEventBuffer events)
        {
            bool aGrabs = !frozenA && IsGrabActive(snapA, config) && CanBeGrabbed(snapB) && GrabTouches(snapA, snapB, config);
            bool bGrabs = !frozenB && IsGrabActive(snapB, config) && CanBeGrabbed(snapA) && GrabTouches(snapB, snapA, config);
            if (!aGrabs && !bGrabs)
                return;
            if ((aGrabs && bGrabs) || (aGrabs && IsGrabbing(snapB, config)) || (bGrabs && IsGrabbing(snapA, config)))
            {
                GrabBreak(ref a, ref b, snapA, snapB, config, tick, events);
                return;
            }
            if (aGrabs)
                Hold(ref a, ref b, 1, config, arena, tick, events);
            else
                Hold(ref b, ref a, 0, config, arena, tick, events);
        }

        /// <summary>
        /// 받아내기(CR-004 5.2): 활성 잡기 상자가 박치기(Lunge) 중인 상대에 닿으면 붙잡는다. 위력 조건은 없다.
        /// 잡은 쪽은 제자리, 잡힌 쪽은 속도 0(9절 임시안). 한 파이터는 잡기와 박치기를 동시에 할 수 없으므로 양쪽 성공은 없다.
        /// </summary>
        static bool Catch(ref FighterState a, ref FighterState b, bool frozenA, bool frozenB, SimConfig config, ArenaDef arena, int tick, SimEventBuffer events)
        {
            bool aCatches = !frozenA && IsCatching(a, config) && b.Action == ActionState.Lunge && CanBeGrabbed(b) && GrabTouches(a, b, config);
            bool bCatches = !frozenB && IsCatching(b, config) && a.Action == ActionState.Lunge && CanBeGrabbed(a) && GrabTouches(b, a, config);
            if (aCatches)
                CatchLunge(ref a, ref b, 1, config, arena, tick, events);
            else if (bCatches)
                CatchLunge(ref b, ref a, 0, config, arena, tick, events);
            else
                return false;
            return true;
        }

        /// <summary>받아내기 결과: 리워크 조작은 붙잡아 들고 있다가 새 좌클릭으로 던진다. 그 밖은 기존처럼 바로 뒤로 던진다.</summary>
        static void CatchLunge(ref FighterState catcher, ref FighterState lunger, int lungerIndex, SimConfig config, ArenaDef arena, int tick, SimEventBuffer events)
        {
            if (!config.Combat.Grip.Enabled)
            {
                CatchAndThrow(ref catcher, ref lunger, lungerIndex, config, arena, tick, events);
                return;
            }
            var onward = SimMath.Normalize(lunger.Velocity);
            // 날아온 쪽을 바라보고 붙잡는다.
            if (onward.X > SimMath.Epsilon)
                catcher.Facing = -1;
            else if (onward.X < -SimMath.Epsilon)
                catcher.Facing = 1;
            Hold(ref catcher, ref lunger, lungerIndex, config, arena, tick, events, catching: true);
            events.Add(new SimEvent(tick, SimEventType.LungeCaught, lungerIndex, lunger.Position, onward, 0f));
            int stop = config.Combat.Body.CatchHitstop;
            catcher.HitstopTicks = SimMath.Max(catcher.HitstopTicks, stop);
            lunger.HitstopTicks = SimMath.Max(lunger.HitstopTicks, stop);
        }

        /// <summary>
        /// 받아내기 성공(단계 C 피드백): 붙잡고 바로 박치기의 진행 방향 그대로 등 뒤로 넘겨 내던진다(내 쪽으로 오는 반동을 이용하는 패링 느낌).
        /// 날아온 쪽을 바라보고 잡으므로 뒤로 던지기가 되어 잡힌 쪽은 등 뒤로 옮겨진 뒤 날아간다. 두 파이터 모두 짧은 히트스탑으로 멈췄다가 날아간다.
        /// </summary>
        static void CatchAndThrow(ref FighterState catcher, ref FighterState lunger, int lungerIndex, SimConfig config, ArenaDef arena, int tick, SimEventBuffer events)
        {
            var onward = SimMath.Normalize(lunger.Velocity);
            if (onward.LengthSquared == 0f)
                onward = SimMath.Normalize(catcher.Position - lunger.Position);
            if (onward.LengthSquared == 0f)
                onward = new Vec2(-catcher.Facing, 0f);
            // 날아온 쪽(진행 방향의 반대)을 바라보고 잡는다.
            if (onward.X > SimMath.Epsilon)
                catcher.Facing = -1;
            else if (onward.X < -SimMath.Epsilon)
                catcher.Facing = 1;
            Hold(ref catcher, ref lunger, lungerIndex, config, arena, tick, events);
            events.Add(new SimEvent(tick, SimEventType.LungeCaught, lungerIndex, lunger.Position, onward, 0f));
            catcher.ThrowDirection = onward;
            Throw(ref catcher, ref lunger, lungerIndex, config, arena, tick, events);
            int stop = config.Combat.Body.CatchHitstop;
            catcher.HitstopTicks = SimMath.Max(catcher.HitstopTicks, stop);
            lunger.HitstopTicks = SimMath.Max(lunger.HitstopTicks, stop);
        }

        /// <summary>잡힌 쪽을 잡은 쪽 몸 앞에 다시 놓는다(잡은 쪽이 이동했을 때).</summary>
        static void KeepHeld(ref FighterState grabber, ref FighterState victim, SimConfig config, ArenaDef arena)
        {
            if (config.Combat.Grip.SlimeHandling)
            {
                CarryFighter(ref grabber, ref victim, false, config, arena);
                return;
            }
            victim.Position = new Vec2(grabber.Position.X + config.Combat.Grab.HoldOffset * grabber.Facing, grabber.Position.Y);
            victim.Velocity = Vec2.Zero;
            if (arena != null)
            {
                TerrainCollision.ResolveX(ref victim.Position, grabber.Facing, config.HalfBody, arena, grabber.Position.X);
                TerrainCollision.ClampToBoundary(ref victim.Position, config.HalfBody, arena);
            }
        }

        /// <summary>들고 돌기 속도(틱당 칸, 64칸 = 한 바퀴): 평소 2칸(32틱 한 바퀴), 던지려고 휘두를 때 4칸(반 바퀴 8틱).</summary>
        const int CarryTurnSteps = 2;
        const int ThrowSwingSteps = 4;
        /// <summary>휘두르던 상대가 조준과 이만큼(칸) 안에 들어오면 놓는다(11.25도).</summary>
        const int ThrowReleaseSteps = 2;

        static bool CarryFighter(ref FighterState holder, ref FighterState victim, bool throwing, SimConfig config, ArenaDef arena)
        {
            int current = ClosestCarryAim(holder.AttackDir);
            bool ready = TurnCarry(holder, ref victim.Position, ref current, ClosestCarryAim(holder.ThrowDirection),
                config.HalfBody, throwing, config, arena);
            holder.AttackDir = AimDirections.Direction(current);
            victim.Velocity = Vec2.Zero;
            return ready;
        }

        internal static int SeatCarry(in FighterState holder, ref Vec2 position, Vec2 fallbackAim, float half, SimConfig config, ArenaDef arena)
        {
            var incoming = position - holder.Position;
            int index = ClosestCarryAim(incoming.LengthSquared > .000001f ? incoming : fallbackAim);
            if (TryCarryPoint(ref position, CarryPoint(holder.Position, index, config.HalfBody + half), half, config, arena))
                return index;
            return Reseat(holder, ref position, index, index, half, config, arena);
        }

        /// <summary>
        /// 상대와 파편을 몸 둘레의 64방향 중 현재 자리에서 조준 쪽으로 돌린다. 벽·발판·경계에 막히면 더 돌지 않는다.
        /// 지금 자리가 막히면(낮은 천장 아래로 걸어감, 벽으로 밀고 감) 잡은 쪽 몸에서 열린 가장 가까운 자리로 옮기고,
        /// 둘레 어디에도 자리가 없으면 예전 규칙처럼 몸 앞에 붙인다. 잡힌 쪽이 제자리에 남아 둘이 멀어지거나 겹치지 않는다.
        /// </summary>
        /// <returns>목표에 충분히 가까워졌거나 지형에 막혀 지금 자리에서 놓을 수 있는지.</returns>
        internal static bool TurnCarry(in FighterState holder, ref Vec2 position, ref int current, int target,
            float half, bool throwing, SimConfig config, ArenaDef arena)
        {
            float reach = config.HalfBody + half;
            if (!TryCarryPoint(ref position, CarryPoint(holder.Position, current, reach), half, config, arena))
                current = Reseat(holder, ref position, current, target, half, config, arena);
            int left = TurnPath(current, target, throwing, out int sign);
            int steps = throwing ? ThrowSwingSteps : CarryTurnSteps;
            bool turned = false;
            for (int i = 0; i < steps && i < left; i++)
            {
                int next = (current + sign + AimDirections.Count) % AimDirections.Count;
                if (!TryCarryPoint(ref position, CarryPoint(holder.Position, next, reach), half, config, arena))
                    break;
                current = next;
                turned = true;
            }
            return !turned || TurnPath(current, target, throwing, out _) <= ThrowReleaseSteps;
        }

        /// <summary>
        /// 도는 방향과 남은 칸 수. 보통은 짧은 쪽, overTop이면 90도(16칸)보다 크게 돌 때 바로 아래(48번 칸)를 지나지 않는 쪽(= 머리 위로 넘김).
        /// 목표가 그대로면 진행해도 계속 같은 쪽이라 틱마다 방향이 뒤바뀌지 않는다.
        /// </summary>
        static int TurnPath(int current, int target, bool overTop, out int sign)
        {
            int count = AimDirections.Count;
            int delta = TurnDelta(current, target);
            sign = delta < 0 ? -1 : 1;
            if (!overTop || SimMath.Abs(delta) <= count / 4)
                return SimMath.Abs(delta);
            int ccw = (target - current + count) % count;
            int toBottom = (count * 3 / 4 - current + count) % count;
            bool ccwPassesBottom = toBottom > 0 && toBottom < ccw;
            sign = ccwPassesBottom ? -1 : 1;
            return ccwPassesBottom ? count - ccw : ccw;
        }

        /// <summary>from → to로 도는 가장 짧은 칸 수(−32 ~ 32, 정반대는 +32).</summary>
        static int TurnDelta(int from, int to)
        {
            int delta = (to - from + AimDirections.Count * 3 / 2) % AimDirections.Count - AimDirections.Count / 2;
            return delta == -AimDirections.Count / 2 ? AimDirections.Count / 2 : delta;
        }

        /// <summary>
        /// 지금 자리가 막혔을 때: 잡은 쪽 몸 중심에서 쓸어 보아 열린 가장 가까운 자리(조준 쪽 먼저)를 찾는다. 없으면 몸 앞(예전 붙잡기 위치).
        /// </summary>
        static int Reseat(in FighterState holder, ref Vec2 position, int current, int target, float half, SimConfig config, ArenaDef arena)
        {
            int preferred = TurnDelta(current, target) < 0 ? -1 : 1;
            for (int k = 1; k <= AimDirections.Count / 2; k++)
            {
                for (int s = 0; s < 2; s++)
                {
                    int index = (current + (s == 0 ? preferred : -preferred) * k + AimDirections.Count) % AimDirections.Count;
                    var candidate = holder.Position;
                    if (TryCarryPoint(ref candidate, CarryPoint(holder.Position, index, config.HalfBody + half), half, config, arena))
                    {
                        position = candidate;
                        return index;
                    }
                }
            }
            position = new Vec2(holder.Position.X + config.Combat.Grab.HoldOffset * holder.Facing, holder.Position.Y);
            if (arena != null)
            {
                TerrainCollision.ResolveX(ref position, holder.Facing, half, arena, holder.Position.X);
                TerrainCollision.ClampToBoundary(ref position, half, arena);
                if (arena.BoxAndBoundaryRules && TerrainCollision.OverlapsSolid(position, half, arena))
                    position = holder.Position;
            }
            return holder.Facing < 0 ? AimDirections.Count / 2 : 0;
        }

        internal static int ClosestCarryAim(Vec2 direction)
        {
            int best = 0;
            float score = float.MinValue;
            for (int i = 0; i < AimDirections.Count; i++)
            {
                float dot = Vec2.Dot(AimDirections.Direction(i), direction);
                if (dot > score) { best = i; score = dot; }
            }
            return best;
        }

        /// <summary>들고 있는 자리: 정면·위·아래는 몸에 바짝(몸 폭 0.86배), 대각선은 모서리끼리 닿을 만큼 조금 더 멀리.</summary>
        static Vec2 CarryPoint(Vec2 center, int index, float reach)
        {
            var dir = AimDirections.Direction(index);
            float corner = 1f - SimMath.Max(SimMath.Abs(dir.X), SimMath.Abs(dir.Y));
            return center + dir * (reach * (.86f + .94f * corner));
        }

        /// <summary>
        /// 지형 이동 판정을 그대로 써서 얇은 벽·경사·단방향 발판·경계가 들고 도는 자리를 막게 한다. 못 가면 false(자리는 그대로).
        /// </summary>
        static bool TryCarryPoint(ref Vec2 position, Vec2 target, float half, SimConfig config, ArenaDef arena)
        {
            if (arena != null)
            {
                var test = position;
                var velocity = (target - position) * (1f / SimConfig.Dt);
                MoveContacts contacts = default;
                TerrainCollision.Move(ref test, ref velocity, half, arena,
                    config.Movement.SubstepMaxDistance, ref contacts);
                if ((test - target).LengthSquared > .000025f || TerrainCollision.OverlapsSolid(target, half, arena))
                    return false;
            }
            position = target;
            return true;
        }

        /// <summary>붙잡기: 상대를 몸 앞 0.8에 고정하고 둘 다 멈춘다.</summary>
        /// <param name="catching">박치기 받아내기(잡은 쪽도 그 자리에 멈춘다). 슬라임 조작의 보통 잡기는 달리던 속도를 그대로 둔다.</param>
        static void Hold(ref FighterState grabber, ref FighterState victim, int victimIndex, SimConfig config, ArenaDef arena, int tick, SimEventBuffer events,
            bool catching = false)
        {
            ref readonly var g = ref config.Combat.Grab;
            bool slime = config.Combat.Grip.SlimeHandling;
            grabber.RestartAction(ActionState.Holding);
            if (!slime || catching)
                grabber.Velocity = Vec2.Zero;
            grabber.ThrowPending = false;
            victim.StunTicks = 0;
            victim.ComboHits = 0;
            EnterStun(ref victim, ActionState.Held);
            victim.Velocity = Vec2.Zero;
            if (slime)
            {
                // 잡힌 쪽은 실제로 닿은 쪽(위·아래·대각선 포함)에 붙는다. 앞에 기억해 둔 좌클릭은 지워 던진 뒤 다시 잡지 않는다.
                grabber.AttackBuffer = 0;
                int index = SeatCarry(grabber, ref victim.Position, grabber.AttackDir, config.HalfBody, config, arena);
                grabber.AttackDir = grabber.ThrowDirection = AimDirections.Direction(index);
                events.Add(new SimEvent(tick, SimEventType.Grab, victimIndex, victim.Position, grabber.AttackDir, 0f));
                return;
            }
            victim.Position = new Vec2(grabber.Position.X + g.HoldOffset * grabber.Facing, grabber.Position.Y);
            if (arena != null)
            {
                TerrainCollision.ResolveX(ref victim.Position, grabber.Facing, config.HalfBody, arena, grabber.Position.X);
                TerrainCollision.ClampToBoundary(ref victim.Position, config.HalfBody, arena);
            }
            events.Add(new SimEvent(tick, SimEventType.Grab, victimIndex, victim.Position, new Vec2(grabber.Facing, 0f), 0f));
        }

        // 막혔을 때 조준이 반대편이면 몸을 관통하지 않도록 실제로 들고 있는 방향에서 놓는다.
        internal static Vec2 ReleaseDirection(Vec2 aim, Vec2 bearing) =>
            Vec2.Dot(aim, bearing) <= 0f || Vec2.Dot(SimMath.Normalize(aim), bearing) > .98f ? bearing : aim;

        /// <summary>휘두르기가 끝난 위치에서 잡기 설정의 속도로 상대를 던진다.</summary>
        static void Throw(ref FighterState thrower, ref FighterState victim, int victimIndex, SimConfig config, ArenaDef arena, int tick, SimEventBuffer events)
        {
            ref readonly var g = ref config.Combat.Grab;
            bool slime = config.Combat.Grip.SlimeHandling;
            if (slime && thrower.Action == ActionState.Holding && victim.Action == ActionState.Held
                && (thrower.ThrowDirection.X != 0f || thrower.ThrowDirection.Y != 0f))
            {
                // 슬라임 조작: 클릭한 조준 쪽으로 몸 둘레를 빠르게 휘둘러(틱당 4칸) 그 방향에 닿으면 놓는다.
                // 실제로 들고 있는 방향으로 날아가므로 상대가 던진 쪽 몸을 뚫고 지나가지 않는다. 벽에 막혀 더 못 돌면 그 자리 방향으로 놓는다.
                if (!CarryFighter(ref thrower, ref victim, true, config, arena))
                    return;
            }
            var direction = thrower.ThrowDirection;
            if (slime && (direction.X != 0f || direction.Y != 0f))
                direction = ReleaseDirection(direction, thrower.AttackDir);
            thrower.ThrowPending = false;
            thrower.RestartAction(ActionState.Airborne);
            if (victim.Action != ActionState.Held)
                return;
            if (direction.X == 0f && direction.Y == 0f)
            {
                // 놓기(몸 폼의 최대 유지 시간 초과): 피해·속도 없이 둘 다 풀려난다.
                victim.Velocity = Vec2.Zero;
                victim.RestartAction(ActionState.Airborne);
                events.Add(new SimEvent(tick, SimEventType.GrabRelease, victimIndex, victim.Position, Vec2.Zero, 0f));
                return;
            }
            // 슬라임 조작은 휘둘러 닿은 자리에서 그대로 던진다(등 뒤로 옮기지 않는다).
            if (slime)
                thrower.AttackBuffer = 0;
            else if (direction.X * thrower.Facing < 0f)
            {
                victim.Position = new Vec2(thrower.Position.X - g.BackThrowOffset * thrower.Facing, thrower.Position.Y);
                if (arena != null)
                {
                    TerrainCollision.ResolveX(ref victim.Position, -thrower.Facing, config.HalfBody, arena, thrower.Position.X);
                    TerrainCollision.ClampToBoundary(ref victim.Position, config.HalfBody, arena);
                }
            }
            // 투척 점멸(카드 5단계): 던진 상대를 점멸 대기 묶음에 넣는다(다중 들기로 파편과 함께면 같은 묶음).
            TerrainDestruction.BeginBlinkThrow(ref thrower, victim, config);
            victim.Velocity = direction * g.ThrowSpeed;
            int throwDamage = g.ThrowDamage;
            victim.PierceWalls = 0;
            if (config.Rules.ThrowSlamOnly)
            {
                // 2026-12-03 박힘 피해 규칙: 던지기 자체는 피해 0. 던진 힘으로 박힐 때만 한 번 준다(TryThrowSlam).
                victim.PendingThrowDamage = (byte)SimMath.Clamp(config.Combat.FixedDamage.Slam, 0, 255);
                victim.SlamDirection = SimMath.Normalize(direction);
                throwDamage = 0;
            }
            // 리워크(2026-11-26): 잡기 조작에서는 피해를 비행이 끝날 때 준다(SettleThrowDamage). 기존 조작은 던지는 순간 그대로.
            else if (config.Combat.Grip.Enabled)
                victim.PendingThrowDamage = (byte)SimMath.Clamp(g.ThrowDamage, 0, 255);
            else
                victim.Health = SimMath.Max(0, victim.Health - g.ThrowDamage);
            victim.StunTicks = g.ThrownTicks;
            // 던지기를 연속 명중의 첫 타로 센다(이어지는 공격은 감쇠를 받고 상한에 걸린다).
            victim.ComboHits = 1;
            EnterStun(ref victim, ActionState.Thrown);
            events.Add(new SimEvent(tick, SimEventType.Throw, victimIndex, victim.Position, direction, throwDamage));
        }

        /// <summary>박힘 피해 규칙에서 던진 힘이 남아 있는가(아직 박히지 않음).</summary>
        public static bool ThrowSlamArmed(in FighterState f, SimConfig config) =>
            config.Rules.ThrowSlamOnly && f.PendingThrowDamage != 0 && (f.SlamDirection.X != 0f || f.SlamDirection.Y != 0f);

        /// <summary>
        /// 박힘 피해 규칙(2026-12-03): 던진 힘으로 면(지형·무거운 구조물·경계)에 박혔으면 남은 던지기 피해를 한 번 주고 던진 힘을 지운다.
        /// normal은 면에서 선수 쪽 법선, speed는 그 면으로 다가온 속도. 던진 방향 쪽 면이고 박힘 기준(ThrownSplatSpeed) 이상일 때만.
        /// 준 피해를 돌려준다(아니면 0). 연출·반동·경직은 부른 쪽이 기존대로 정한다.
        /// </summary>
        public static int TryThrowSlam(ref FighterState f, Vec2 normal, float speed, SimConfig config)
        {
            if (!ThrowSlamArmed(f, config) || speed < config.Combat.Grab.ThrownSplatSpeed || Vec2.Dot(normal, f.SlamDirection) >= 0f)
                return 0;
            int damage = f.PendingThrowDamage;
            EndThrowSlam(ref f);
            f.Health = SimMath.Max(0, f.Health - damage);
            // 재그랩 보호(5.2)가 벽꽝을 맞았는지로 판단하므로 기존 합계에도 더한다.
            f.SplatDamageTaken += damage;
            return damage;
        }

        /// <summary>
        /// 위와 같고, 파워업 카드 경기(2026-12-08 카드 3단계)에서 박혔으면 판정용 사건 ThrowSlam을 남긴다(유성화 폭발이 같은 틱 끝에 읽는다).
        /// 지형·무거운 구조물·경계(RescuePop)에 박힌 경우 이 판을 부른다. 경계 박힘도 비행을 끝내는 박힘이다(카드 연결 규칙 6, 2026-12-08).
        /// </summary>
        public static int TryThrowSlam(ref FighterState f, Vec2 normal, float speed, SimConfig config, int index, int tick, SimEventBuffer events)
        {
            int damage = TryThrowSlam(ref f, normal, speed, config);
            if (damage > 0 && config.Match.PowerCards && events != null)
                events.AddRule(new SimEvent(tick, SimEventType.ThrowSlam, index, f.Position, normal, damage));
            return damage;
        }

        /// <summary>던진 힘을 지운다(피해 없음).</summary>
        public static void EndThrowSlam(ref FighterState f)
        {
            f.PendingThrowDamage = 0;
            f.SlamDirection = Vec2.Zero;
        }

        /// <summary>
        /// 박힘 피해 규칙: 틱 끝에 던진 방향 속도가 박힘 기준 아래로 떨어졌거나(멈춤·방향 바뀜·감속) 잡혔거나 KO면 던진 힘을 지운다.
        /// 점프·대시 입력은 따로 판정하지 않는다. 속도가 그대로면 조작이 풀린 뒤에도 박힐 수 있다.
        /// 히트스탑 동안은 속도가 멈춰 있지 않으므로 그대로 둔다.
        /// </summary>
        public static void UpdateThrowSlam(ref FighterState f, SimConfig config)
        {
            if (!ThrowSlamArmed(f, config))
                return;
            if (f.Action == ActionState.Held || f.Action == ActionState.KO
                || Vec2.Dot(f.Velocity, f.SlamDirection) < config.Combat.Grab.ThrownSplatSpeed)
                EndThrowSlam(ref f);
        }

        /// <summary>
        /// 리워크(2026-11-26): 던져진 비행이 끝났으면(던져짐 상태를 벗어남: 경직이 풀리거나 다른 상태로 바뀜) 미뤄 둔 던지기 피해를 준다.
        /// 선수 이동·전투 판정 뒤, KO 확인 전에 부른다. 박힘 피해 규칙에서는 아무것도 하지 않는다(UpdateThrowSlam).
        /// </summary>
        public static void SettleThrowDamage(ref FighterState f, int index, SimConfig config, int tick, SimEventBuffer events)
        {
            // 다중 들기(카드 4단계): 들려 있거나 던져진 비행이 끝나면 묶음 투척 표시를 지운다(그 뒤의 조각은 다시 맞힌다).
            if (f.BundleThrown != 0 && f.Action != ActionState.Held && f.Action != ActionState.Thrown)
                f.BundleThrown = 0;
            if (config.Rules.ThrowSlamOnly)
            {
                UpdateThrowSlam(ref f, config);
                return;
            }
            if (f.PendingThrowDamage == 0 || f.Action == ActionState.Thrown)
                return;
            int damage = f.PendingThrowDamage;
            f.PendingThrowDamage = 0;
            f.Health = SimMath.Max(0, f.Health - damage);
            events.Add(new SimEvent(tick, SimEventType.ThrowLanded, index, f.Position, Vec2.Zero, damage));
        }

        /// <summary>
        /// 남은 붙잡힘 풀기(2026-11-28): 잡은 쪽이 상대가 아닌 것(던진 조각·구조물)에 맞아 붙잡기가 끝났는데 잡힌 쪽만 Held로 남으면
        /// 라운드 끝까지 움직이지 못했다(잡힌 쪽은 스스로 풀리는 시간이 없다). 틱 끝에 상대가 잡고 있지 않으면 피해·속도 없이 놓아준다.
        /// 잡은 쪽만 남는 경우(Holding)는 최대 유지 시간에 스스로 풀린다.
        /// </summary>
        public static void ReleaseOrphanHold(ref FighterState held, in FighterState other, int index, int tick, SimEventBuffer events) =>
            ReleaseOrphanHold(ref held, other, index, null, tick, events);

        /// <param name="config">있으면 상대를 잡은 채 포획 돌진 중인 잡은 쪽(돌진 잡기, 카드 4단계)도 잡고 있는 것으로 본다.</param>
        public static void ReleaseOrphanHold(ref FighterState held, in FighterState other, int index, SimConfig config, int tick, SimEventBuffer events)
        {
            if (held.Action != ActionState.Held || other.Action == ActionState.Holding || (config != null && CaptureLunge(other, config)))
                return;
            held.Velocity = Vec2.Zero;
            held.RestartAction(ActionState.Airborne);
            events.Add(new SimEvent(tick, SimEventType.GrabRelease, index, held.Position, Vec2.Zero, 0f));
        }

        /// <summary>잡기 풀기: 둘 다 반대로 10만큼 튕기고 12틱 반동, 히트스탑 6.</summary>
        static void GrabBreak(ref FighterState a, ref FighterState b, in FighterState snapA, in FighterState snapB, SimConfig config, int tick, SimEventBuffer events)
        {
            ref readonly var g = ref config.Combat.Grab;
            var n = SimMath.Normalize(snapB.Position - snapA.Position);
            if (n.LengthSquared == 0f)
                n = new Vec2(0f, 1f);
            a.Velocity = -n * g.TechSpeed;
            b.Velocity = n * g.TechSpeed;
            a.StunTicks = g.TechRecoilTicks;
            b.StunTicks = g.TechRecoilTicks;
            EnterStun(ref a, ActionState.Recoil);
            EnterStun(ref b, ActionState.Recoil);
            a.HitstopTicks = g.TechHitstop;
            b.HitstopTicks = g.TechHitstop;
            events.Add(new SimEvent(tick, SimEventType.GrabBreak, SimEvent.NoFighter, (snapA.Position + snapB.Position) * 0.5f, n, g.TechSpeed));
        }

        static bool ResolveHitboxes(ref FighterState a, ref FighterState b, in FighterState snapA, in FighterState snapB, bool frozenA, bool frozenB, SimConfig config, int tick, SimEventBuffer events)
        {
            bool activeA = !frozenA && !snapA.AttackHasHit && IsHitboxActive(snapA, config);
            bool activeB = !frozenB && !snapB.AttackHasHit && IsHitboxActive(snapB, config);
            if (!activeA && !activeB)
                return false;

            Vec2 pointAB = default, pointBA = default;
            bool aHitsB = activeA && CanBeHit(snapB, config) && TouchesBody(snapA, config, snapB.Position, out pointAB);
            bool bHitsA = activeB && CanBeHit(snapA, config) && TouchesBody(snapB, config, snapA.Position, out pointBA);
            // 돌진 → 근접 활성 판정(4.1): 돌진 위력이 임계 이상이면 돌진이 이긴다. 근접공격은 중단되고 피해를 받으며 돌진은 계속된다.
            // 임계 미만이면 돌진은 공격성이 없는 것으로 보고 아래 규칙대로 판정이 그대로 맞는다. 한 파이터는 돌진과 근접공격을 동시에 할 수 없다.
            if (bHitsA && !frozenA && OverpowersMelee(snapA, snapB, config, out float powerA))
            {
                LungeBreaksMelee(ref a, ref b, snapA, snapB, powerA, pointBA, 1, config, tick, events);
                return true;
            }
            if (aHitsB && !frozenB && OverpowersMelee(snapB, snapA, config, out float powerB))
            {
                LungeBreaksMelee(ref b, ref a, snapB, snapA, powerB, pointAB, 0, config, tick, events);
                return true;
            }
            if (activeA && activeB && CirclesTouch(snapA, snapB, config, out var clashPoint))
            {
                Clash(ref a, ref b, snapA, snapB, clashPoint, config.Combat.ClashSpeed, config, tick, events);
                return true;
            }
            if (aHitsB && bHitsA)
            {
                Clash(ref a, ref b, snapA, snapB, (pointAB + pointBA) * 0.5f, config.Combat.ClashSpeed, config, tick, events);
                return true;
            }
            if (aHitsB)
            {
                HitboxStrike(ref a, ref b, snapA, snapB, pointAB, 1, config, tick, events);
                return true;
            }
            if (bHitsA)
            {
                HitboxStrike(ref b, ref a, snapB, snapA, pointBA, 0, config, tick, events);
                return true;
            }
            return false;
        }

        /// <summary>돌진 중이고 근접공격 쪽으로의 위력이 임계 이상인지.</summary>
        static bool OverpowersMelee(in FighterState lunger, in FighterState melee, SimConfig config, out float power)
        {
            power = 0f;
            // 포획 돌진(돌진 잡기)은 상대에게 직접 피해를 주지 않는다.
            if (lunger.Action != ActionState.Lunge || CaptureLunge(lunger, config))
                return false;
            var toward = melee.Position - lunger.Position;
            toward = toward.LengthSquared > 0f ? SimMath.Normalize(toward) : new Vec2(0f, 1f);
            power = Power(lunger, toward, config);
            return power >= config.Combat.Charge.PowerThreshold;
        }

        /// <summary>돌진이 근접공격을 이김: 몸 충돌 승리와 같은 피해·넉백을 주되, 돌진은 튕겨 나오지 않고 계속된다.</summary>
        static void LungeBreaksMelee(ref FighterState lunger, ref FighterState melee, in FighterState snapLunger, in FighterState snapMelee,
            float power, Vec2 point, int meleeIndex, SimConfig config, int tick, SimEventBuffer events)
        {
            ref readonly var p = ref config.Combat.Charge;
            var toward = SimMath.Normalize(snapMelee.Position - snapLunger.Position);
            BodyStrikeValues(snapLunger.Velocity, toward, power, p, out int damage, out var direction, out float knockback);
            var strike = new Strike { Damage = damage, Direction = direction, Knockback = knockback, Point = point };
            FixLungeDamage(ref strike, snapLunger, config);
            events.Add(new SimEvent(tick, SimEventType.AttackInterrupted, meleeIndex, snapMelee.Position, direction, power));
            ApplyStrike(ref lunger, ref melee, snapLunger, snapMelee, strike, meleeIndex, config, tick, events);
            melee.AttackId = FighterState.NoAttack;
            melee.AttackHasHit = false;
            // 한 돌진은 이긴 상대를 다시 치지 않는다(계속 날아가도 같은 돌진으로 두 번 맞히지 않게, S-152).
            lunger.ContactCooldown = SimMath.Max(p.ContactCooldownTicks, p.LungeMaxTicks);
            melee.ContactCooldown = lunger.ContactCooldown;
        }

        static void HitboxStrike(ref FighterState attacker, ref FighterState defender, in FighterState snapAttacker, in FighterState snapDefender, Vec2 point, int defenderIndex, SimConfig config, int tick, SimEventBuffer events)
        {
            ref readonly var attack = ref config.GetAttack(snapAttacker.AttackId);
            var direction = AttackOffset(snapAttacker, attack.KnockbackDirection);
            attacker.AttackHasHit = true;
            var strike = new Strike
            {
                Damage = attack.Damage,
                Direction = direction,
                Knockback = attack.KnockbackStrength,
                Point = point,
            };
            ApplyStrike(ref attacker, ref defender, snapAttacker, snapDefender, strike, defenderIndex, config, tick, events);
            // 적중 트리거 증강(5.4).
            if (attacker.Augments.Count > 0)
                Augments.RunTriggers(ref attacker, 1 - defenderIndex, AugmentTrigger.OnMeleeHit, config, tick, events);
            if (attack.PogoSpeed > 0f)
            {
                // 내려찍기 포고 튕김: 히트스탑이 끝나면 위로 튀어 오르고 공중 점프·대시를 되찾는다.
                attacker.Velocity.Y = attack.PogoSpeed;
                attacker.Grounded = false;
                attacker.GroundBox = FighterState.NoBox;
                attacker.AirJumpsLeft = config.Movement.AirJumps;
                attacker.DashCharges = config.Movement.DashCharges;
                attacker.JumpCutEligible = false;
            }
        }

        /// <summary>
        /// 모드 A 몸 충돌(03-combat.md 4절). n = A → B, 위력A = max(0, A.vel·n) × 가중치A, 위력B = max(0, B.vel·(-n)) × 가중치B.
        /// 같은 두 파이터 사이의 판정은 결과가 난 뒤 10틱 동안 다시 하지 않는다.
        /// </summary>
        /// <summary>결과(클래시·명중·가드·패링)가 났으면 true.</summary>
        static bool ResolveBodies(ref FighterState a, ref FighterState b, in FighterState snapA, in FighterState snapB, in BodyContact contact, SimConfig config, int tick, SimEventBuffer events)
        {
            ref readonly var p = ref config.Combat.Charge;
            if (snapA.ContactCooldown > 0 || snapB.ContactCooldown > 0)
                return false;
            var n = contact.Normal;
            float powerA = Power(snapA, n, config);
            float powerB = Power(snapB, -n, config);
            if (powerA <= 0f && powerB <= 0f)
                return false;
            events.Add(new SimEvent(tick, SimEventType.PowerCheck, 0, snapA.Position, n, powerA));
            events.Add(new SimEvent(tick, SimEventType.PowerCheck, 1, snapB.Position, -n, powerB));

            switch (JudgeBodies(powerA, powerB, p))
            {
                case BodyOutcome.Clash:
                    float speed = SimMath.Max(config.Combat.ClashSpeed, SimMath.Max(powerA, powerB) * p.ClashSpeedPerPower);
                    Clash(ref a, ref b, snapA, snapB, contact.Point, speed, config, tick, events);
                    a.ContactCooldown = p.ContactCooldownTicks;
                    b.ContactCooldown = p.ContactCooldownTicks;
                    return true;
                case BodyOutcome.FirstWins:
                    return BodyStrike(ref a, ref b, snapA, snapB, n, powerA, contact.Point, 1, config, tick, events);
                case BodyOutcome.SecondWins:
                    return BodyStrike(ref b, ref a, snapB, snapA, -n, powerB, contact.Point, 0, config, tick, events);
            }
            return false;
        }

        /// <summary>
        /// 둘 다 위력 6 미만이면 밀어내기만, 둘 다 6 이상이고 차이가 4 미만이면 클래시, 그 외 위력이 높은 쪽 승리.
        /// 위력이 같으면 앞의 두 규칙 중 하나에 걸리므로 번호로 승자를 정하는 일이 없다.
        /// </summary>
        public static BodyOutcome JudgeBodies(float powerA, float powerB, in ChargeModeParams p)
        {
            bool strongA = powerA >= p.PowerThreshold;
            bool strongB = powerB >= p.PowerThreshold;
            if (!strongA && !strongB)
                return BodyOutcome.None;
            if (strongA && strongB && SimMath.Abs(powerA - powerB) < p.ClashPowerMargin)
                return BodyOutcome.Clash;
            return powerA > powerB ? BodyOutcome.FirstWins : BodyOutcome.SecondWins;
        }

        /// <summary>
        /// 이긴 쪽 W가 진 쪽 L에게 주는 것: 데미지 clamp(round(위력 × 0.6), 4, 24),
        /// 넉백 방향 normalize(0.5 × normalize(W.vel) + 0.5 × n(W → L)), 세기 max(10, 위력 × 0.9).
        /// </summary>
        public static void BodyStrikeValues(Vec2 winnerVelocity, Vec2 towardLoser, float power, in ChargeModeParams p, out int damage, out Vec2 direction, out float knockback)
        {
            damage = SimMath.Clamp(SimMath.RoundToInt(power * p.DamagePerPower), p.MinDamage, p.MaxDamage);
            direction = SimMath.Normalize(SimMath.Normalize(winnerVelocity) * 0.5f + towardLoser * 0.5f);
            if (direction.LengthSquared == 0f)
                direction = towardLoser;
            knockback = SimMath.Max(p.MinKnockback, power * p.KnockbackPerPower);
        }

        static bool BodyStrike(ref FighterState winner, ref FighterState loser, in FighterState snapWinner, in FighterState snapLoser, Vec2 towardLoser, float power, Vec2 point, int loserIndex, SimConfig config, int tick, SimEventBuffer events)
        {
            ref readonly var p = ref config.Combat.Charge;
            // 포획 돌진(돌진 잡기, 박치기 명중 처리 자리)은 잡을 수 없는 상대(경직·보호 중)에게 닿아도 피해·밀림을 주지 않는다.
            if (!CanBeHit(snapLoser, config) || CaptureLunge(snapWinner, config))
                return false;
            BodyStrikeValues(snapWinner.Velocity, towardLoser, power, p, out int damage, out var direction, out float knockback);
            var strike = new Strike
            {
                Damage = damage,
                Direction = direction,
                Knockback = knockback,
                Point = point,
                Body = true,
                ContactNormal = towardLoser,
            };
            FixLungeDamage(ref strike, snapWinner, config);
            ApplyStrike(ref winner, ref loser, snapWinner, snapLoser, strike, loserIndex, config, tick, events);
            winner.ContactCooldown = p.ContactCooldownTicks;
            loser.ContactCooldown = p.ContactCooldownTicks;
            return true;
        }

        /// <summary>한쪽이 다른 쪽을 친 결과. 판정 원 공격과 몸 충돌이 같은 적용 규칙을 쓴다.</summary>
        struct Strike
        {
            public int Damage;
            public Vec2 Direction;
            public float Knockback;
            public Vec2 Point;
            /// <summary>몸 충돌(돌진·대시)이면 이긴 쪽이 튕겨 나오고 돌진이 끝난다.</summary>
            public bool Body;
            /// <summary>몸 충돌의 접촉 법선(이긴 쪽 → 진 쪽).</summary>
            public Vec2 ContactNormal;
            /// <summary>
            /// 타격 세기(2026-12-03 고정 피해): 0보다 크면 히트스탑과 Hit 사건 세기(연출)를 Damage 대신 이 값으로 정한다.
            /// 0이면 Damage가 체력 손실과 타격 세기를 겸한다(규칙이 꺼진 기존 동작).
            /// </summary>
            public int Impact;
        }

        /// <summary>
        /// 박힘 규칙 경기(2026-12-03): 박치기의 체력 손실을 출발 단계 고정값(1단 6·2단 8·3단 12)으로 바꾼다.
        /// 속도로 계산한 값은 타격 세기(Impact)로 남겨 히트스탑·연출이 예전과 같게 한다. 넉백·경직은 위력 그대로다.
        /// </summary>
        static void FixLungeDamage(ref Strike strike, in FighterState lunger, SimConfig config)
        {
            if (!config.Rules.ThrowSlamOnly)
                return;
            int fixedDamage = config.Combat.FixedDamage.ForLungeStage(lunger.LungeStage);
            if (fixedDamage < 0)
                return;
            strike.Impact = strike.Damage;
            strike.Damage = fixedDamage;
        }

        /// <summary>명중 적용(2026-11-11 폼 전투 제거로 가드·패링 결과는 없다).</summary>
        static void ApplyStrike(ref FighterState attacker, ref FighterState defender, in FighterState snapAttacker, in FighterState snapDefender, in Strike strike, int defenderIndex, SimConfig config, int tick, SimEventBuffer events)
        {
            ref readonly var c = ref config.Combat;
            int impact = strike.Impact > 0 ? strike.Impact : strike.Damage;
            int hitstop = HitstopFor(impact, c);
            // 명중: 넉백은 속도를 대체한다. 경직이 풀리기 전에 다시 맞으면 넉백 × 0.85^n, 경직 × 0.8^n.
            int n = snapDefender.IsLaunched ? snapDefender.ComboHits : 0;
            float knockback = strike.Knockback * SimMath.Pow(c.ComboKnockbackDecay, n);
            // 거대화(2026-12-08): 맞아 날아가는 속도만 줄인다(경직은 원래 넉백으로 정한다).
            defender.Velocity = strike.Direction * (knockback * Augments.KnockbackScale(defender.Augments, config));
            defender.Health = SimMath.Max(0, defender.Health - strike.Damage);
            // 박힘 피해 규칙: 다른 공격에 맞으면 던진 힘이 끝난다(이후 박혀도 던지기 피해 없음).
            if (config.Rules.ThrowSlamOnly)
                EndThrowSlam(ref defender);
            defender.StunTicks = HitstunFor(knockback, n, c);
            defender.ComboHits = n + 1;
            EnterStun(ref defender, ActionState.Hitstun);
            attacker.HitstopTicks = hitstop;
            defender.HitstopTicks = hitstop;
            if (strike.Body)
                Rebound(ref attacker, snapAttacker, config);
            AddHit(new SimEvent(tick, SimEventType.Hit, defenderIndex, strike.Point, strike.Direction, impact), config, events);
        }

        /// <summary>
        /// 투사체(파편)에 맞음(CP19): 명중·연속 명중 감쇠·경직. 쏜 쪽은 멀리 있으므로 히트스탑은 맞은 쪽만.
        /// damage는 타격 세기(히트스탑·Hit 사건 세기)이고, healthDamage가 0 이상이면 체력은 그만큼만 깎는다(2026-12-03 고정 피해).
        /// </summary>
        public static void ProjectileHit(ref FighterState defender, int defenderIndex, int damage, Vec2 direction, float knockback, Vec2 point,
            SimConfig config, int tick, SimEventBuffer events, int healthDamage = -1)
        {
            ref readonly var c = ref config.Combat;
            int hitstop = HitstopFor(damage, c);
            bool lunging = defender.Action == ActionState.Lunge;
            int n = defender.IsLaunched ? defender.ComboHits : 0;
            float k = knockback * SimMath.Pow(c.ComboKnockbackDecay, n);
            // 거대화(2026-12-08): 맞아 날아가는 속도만 줄인다(경직은 원래 넉백으로 정한다).
            defender.Velocity = direction * (k * Augments.KnockbackScale(defender.Augments, config));
            defender.Health = SimMath.Max(0, defender.Health - (healthDamage >= 0 ? healthDamage : damage));
            if (config.Rules.ThrowSlamOnly)
                EndThrowSlam(ref defender);
            defender.StunTicks = HitstunFor(k, n, c);
            defender.ComboHits = n + 1;
            EnterStun(ref defender, ActionState.Hitstun);
            defender.HitstopTicks = hitstop;
            AddHit(new SimEvent(tick, SimEventType.Hit, defenderIndex, point, direction, damage), config, events);
            if (lunging)
            {
                // 돌진 중에 맞으면(4.1): 돌진이 끊기고 관성을 잃은 채 짧게 기절한다.
                defender.Velocity = defender.Velocity * c.Rock.LungeStunVelocityScale;
                defender.ComboHits = 0;
                defender.StunTicks = c.Rock.LungeStunTicks;
                EnterStun(ref defender, ActionState.Stagger);
                events.Add(new SimEvent(tick, SimEventType.LungeStun, defenderIndex, defender.Position, direction, c.Rock.LungeStunTicks));
            }
        }

        /// <summary>
        /// 맞음 사건. 파워업 카드 경기는 판정 목록에도 넣는다: 같은 틱 끝의 유성 폭발이 "이번 틱에 이미 맞아 밀렸는지"를 읽어
        /// 밀림을 한 틱에 한 번만 준다(카드 연결 규칙 8, 2026-12-08). 그 밖의 경기는 예전처럼 연출 목록에만.
        /// </summary>
        static void AddHit(in SimEvent e, SimConfig config, SimEventBuffer events)
        {
            if (config.Match.PowerCards)
                events.AddRule(e);
            else
                events.Add(e);
        }

        /// <summary>몸 충돌에서 이긴 쪽: 속도 × -0.25로 살짝 튕겨 나오고 돌진(대시)이 끝난다.</summary>
        static void Rebound(ref FighterState winner, in FighterState snapWinner, SimConfig config)
        {
            winner.Velocity = snapWinner.Velocity * config.Combat.Charge.WinnerVelocityScale;
            winner.DashTicksLeft = 0;
            if (winner.Action == ActionState.Lunge || winner.Action == ActionState.Dash)
                winner.RestartAction(ActionState.Airborne);
        }

        static void Clash(ref FighterState a, ref FighterState b, in FighterState snapA, in FighterState snapB, Vec2 point, float speed, SimConfig config, int tick, SimEventBuffer events)
        {
            ref readonly var c = ref config.Combat;
            var n = SimMath.Normalize(snapB.Position - snapA.Position);
            if (n.LengthSquared == 0f)
                n = new Vec2(0f, 1f);
            a.Velocity = -n * speed;
            b.Velocity = n * speed;
            a.StunTicks = c.RecoilTicks;
            b.StunTicks = c.RecoilTicks;
            EnterStun(ref a, ActionState.Recoil);
            EnterStun(ref b, ActionState.Recoil);
            a.HitstopTicks = c.ClashHitstop;
            b.HitstopTicks = c.ClashHitstop;
            events.Add(new SimEvent(tick, SimEventType.Clash, SimEvent.NoFighter, point, n, speed));
        }

        /// <summary>경직 계열 상태로 들어간다. 진행 중이던 공격, 충전·돌진, 패링 구간, 대시를 끊는다. StunTicks는 부르는 쪽이 정한다.</summary>
        internal static void EnterStun(ref FighterState f, ActionState action)
        {
            f.RestartAction(action);
            f.ThrowPending = false;
            f.AttackId = FighterState.NoAttack;
            f.AttackHasHit = false;
            f.DashTicksLeft = 0;
            f.JumpCutEligible = false;
            if (f.Velocity.Y > 0f)
            {
                f.Grounded = false;
                f.GroundBox = FighterState.NoBox;
            }
        }

        /// <summary>일반 명중 히트스탑: clamp(4 + 데미지 × 0.25, 4, 12), 반올림.</summary>
        public static int HitstopFor(int damage, in CombatParams c) =>
            SimMath.Clamp(SimMath.RoundToInt(c.HitstopBase + damage * c.HitstopPerDamage), c.HitstopMin, c.HitstopMax);

        /// <summary>피격 경직: clamp(round(넉백 × 1.1), 8, 45) × 0.8^n, 반올림(최소 1). 넉백은 이미 감쇠한 값.</summary>
        public static int HitstunFor(float knockback, int comboIndex, in CombatParams c)
        {
            int stun = SimMath.Clamp(SimMath.RoundToInt(knockback * c.HitstunPerKnockback), c.HitstunMin, c.HitstunMax);
            return SimMath.Max(1, SimMath.RoundToInt(stun * SimMath.Pow(c.ComboHitstunDecay, comboIndex)));
        }
    }
}
