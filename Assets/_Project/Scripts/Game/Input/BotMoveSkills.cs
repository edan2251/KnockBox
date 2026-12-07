using Knockbox.Simulation;

namespace Knockbox.Game
{
    /// <summary>
    /// 연습 봇의 조합 동작(2026-12-08): 점프·이단 점프 시점, 벽 기어오르기 → 벽 점프 → 이단 점프, 점프 → 공중 박치기 → 이단 점프를
    /// 몇 가지 정해진 입력 규칙(프로그램)으로 묶는다. 규칙은 자기 몸 상태(벽에 닿음·정점·박치기 끝남)에 반응하므로
    /// 길찾기 격자가 간선을 찾을 때(혼자 움직이는 몸 시뮬레이션)와 봇이 실제로 실행할 때 같은 입력이 나온다.
    /// 몸 시뮬레이션은 경기와 같은 코드(FighterCombat.BeginTick → FighterMovement.Integrate → ResolveContacts)를 상대·구조물·지형 파괴 없이 돌린다.
    /// </summary>
    public static class BotMoveSkills
    {
        /// <summary>방향(좌우)마다의 동작 수. 프로그램 번호 = 동작 × 2 + (오른쪽이면 1).</summary>
        public const int Variants = 10;
        public const int Count = Variants * 2;
        public const byte None = 255;
        /// <summary>한 동작을 돌려 보는 최대 틱(그 안에 내려서지 못하면 간선이 아니다).</summary>
        public const int MaxTicks = 150;

        /// <summary>동작 묶음(난이도별로 쓸 묶음을 고른다).</summary>
        public const int HopMask = 1, WallMask = 2, LungeMask = 4, AllMasks = 7;

        // 뛰기: (오른쪽 입력을 시작하는 틱, 이단 점프 틱 −1 없음). 2026-12-08 색 맵 2(T자 발판)에서 기둥 → T 위, 발판 → 기둥이 되는 조합을 포함하도록 골랐다.
        static readonly int[] HopDelay = { 0, 0, 0, 8, 8, 14 };
        static readonly int[] HopAir = { -1, 9, 16, -1, 14, 20 };
        // 벽 오르기 뒤 벽 점프에서 이단 점프까지의 틱.
        static readonly int[] WallAway = { 6, 12 };
        // 공중 박치기 조준(64방향 번호, 오른쪽 기준): 56°, 79°.
        static readonly int[] LungeAim = { 10, 14 };

        public static int Direction(int prog) => (prog & 1) != 0 ? 1 : -1;
        public static int Variant(int prog) => prog >> 1;

        /// <summary>동작의 종류 묶음(HopMask·WallMask·LungeMask).</summary>
        public static int Kind(int prog)
        {
            int v = Variant(prog);
            return v < HopDelay.Length ? HopMask : v < HopDelay.Length + WallAway.Length ? WallMask : LungeMask;
        }

        /// <summary>같은 시간이면 덜 위험한 동작을 고르도록 더하는 비용(칸 단위).</summary>
        public static float Penalty(int prog)
        {
            int kind = Kind(prog);
            return kind == HopMask ? 1f : kind == WallMask ? 2.5f : 3f;
        }

        /// <summary>실행 중인 동작의 상태(시뮬레이션과 실제 실행이 같은 값을 거친다).</summary>
        public struct Run
        {
            public int Tick;
            public byte Phase;
            public byte Count;
        }

        /// <summary>
        /// 이번 틱 입력. 반드시 출발 전 틱에 점프·박치기 버튼을 떼고 있어야 한다(첫 틱 누름이 새 누름이어야 함).
        /// </summary>
        public static InputFrame Input(int prog, ref Run run, in FighterState f, SimConfig config)
        {
            int d = Direction(prog);
            int v = Variant(prog);
            int t = run.Tick++;
            byte face = AimDirections.Encode(d > 0 ? 0 : AimDirections.Count / 2);
            if (v < HopDelay.Length)
            {
                int air = HopAir[v];
                var b = t == air ? InputButtons.None : InputButtons.Jump;
                return new InputFrame(t >= HopDelay[v] ? d : 0, 0, b, face);
            }
            v -= HopDelay.Length;
            if (v < WallAway.Length)
            {
                switch (run.Phase)
                {
                    case 0:
                        // 벽 쪽으로 뛰고, 벽에 닿기 전 정점이면 이단 점프로 더 높이 붙는다.
                        if (f.WallSide == d)
                        {
                            run.Phase = 1;
                            run.Count = 0;
                            goto case 1;
                        }
                        if (t == 12)
                            return new InputFrame(d, 0, InputButtons.None, face);
                        return new InputFrame(d, 0, InputButtons.Jump, face);
                    case 1:
                        // 기어오르기: 더 오르지 못하면(처마 밑·벽 끝) 벽 점프.
                        if (f.WallSide == d && f.Velocity.Y > .5f)
                            run.Count = 0;
                        else if (++run.Count > 2)
                        {
                            run.Phase = 2;
                            run.Count = 0;
                            return new InputFrame(-d, 0, InputButtons.Jump, face);
                        }
                        return new InputFrame(d, 1, InputButtons.None, face);
                    case 2:
                        // 벽에서 떨어져 나가다 이단 점프하고 다시 벽 쪽(처마 위)으로 돈다.
                        if (++run.Count >= WallAway[v])
                        {
                            run.Phase = 3;
                            return new InputFrame(d, 0, InputButtons.None, face);
                        }
                        return new InputFrame(-d, 0, InputButtons.Jump, face);
                    default:
                        return new InputFrame(d, 0, InputButtons.Jump, face);
                }
            }
            v -= WallAway.Length;
            byte aim = AimDirections.Encode(d > 0 ? LungeAim[v] : AimDirections.Count / 2 - LungeAim[v]);
            switch (run.Phase)
            {
                case 0:
                    // 점프해 정점 가까이에서 충전을 시작한다.
                    if (t > 3 && f.Velocity.Y < 2f)
                    {
                        run.Phase = 1;
                        run.Count = 0;
                        return new InputFrame(d, 0, InputButtons.Charge, aim);
                    }
                    return new InputFrame(d, 0, InputButtons.Jump, aim);
                case 1:
                    // 가장 짧은 충전으로 뗀다(1단 박치기).
                    if (++run.Count <= config.Combat.Body.MinLungeChargeTicks)
                        return new InputFrame(d, 0, InputButtons.Charge, aim);
                    run.Phase = 2;
                    return new InputFrame(d, 0, InputButtons.None, aim);
                case 2:
                    // 박치기가 끝나면 이단 점프.
                    if (f.Action == ActionState.Lunge || f.Action == ActionState.Charge || !f.InMovementState)
                        return new InputFrame(d, 0, InputButtons.None, aim);
                    run.Phase = 3;
                    return new InputFrame(d, 0, InputButtons.Jump, aim);
                default:
                    return new InputFrame(d, 0, InputButtons.Jump, aim);
            }
        }

        /// <summary>동작이 끝나 내려섰다(처음 몇 틱은 아직 출발 바닥 위다).</summary>
        public static bool Landed(in Run run, in FighterState f) =>
            run.Tick > 4 && f.Grounded && f.InMovementState && f.Action != ActionState.Mantle;

        /// <summary>
        /// 혼자 움직이는 몸 한 틱(경기의 StepFighter + ResolveContacts와 같은 순서, 상대는 멀리 둔 몸).
        /// 박치기가 지형에 부딪히면(실제 경기에서는 지형이 금 가거나 깨진다) 거짓.
        /// </summary>
        public static bool Step(ref FighterState f, in InputFrame input, in FighterState far, SimConfig config, ArenaDef arena, SimEventBuffer events)
        {
            f.ActionTick++;
            var pressed = FighterCombat.BeginTick(ref f, input, config, 0, 0, events);
            FighterMovement.Integrate(ref f, input, pressed, config, arena, 0, 0, events, out var scratch);
            bool lunging = f.Action == ActionState.Lunge;
            FighterMovement.ResolveContacts(ref f, far, scratch, config, arena, 0, 0, events);
            f.PrevButtons = input.Buttons;
            events.Clear();
            if (scratch.Contacts.HitBoundary)
                return false;
            if (lunging && (scratch.Contacts.HitWall != 0 || scratch.Contacts.HitCeiling))
                return false;
            return true;
        }

        /// <summary>
        /// 동작 한 틱을 돌린다: 1 내려섰다, −1 실패(지형 경계에 닿음·체력이 줆·박치기가 지형에 부딪힘·maxTicks 넘음), 0 아직 진행 중.
        /// 지나간 범위를 min·max에 넓힌다. 여러 틱(프레임)에 나눠 돌릴 수 있다.
        /// </summary>
        public static int Advance(int prog, ref Run run, ref FighterState f, int health, in FighterState far, SimConfig config, ArenaDef arena,
            SimEventBuffer events, ref Vec2 min, ref Vec2 max, int maxTicks = MaxTicks)
        {
            if (run.Tick >= maxTicks)
                return -1;
            var input = Input(prog, ref run, f, config);
            if (!Step(ref f, input, far, config, arena, events) || f.Health < health)
                return -1;
            min = new Vec2(SimMath.Min(min.X, f.Position.X), SimMath.Min(min.Y, f.Position.Y));
            max = new Vec2(SimMath.Max(max.X, f.Position.X), SimMath.Max(max.Y, f.Position.Y));
            return Landed(run, f) ? 1 : 0;
        }

        /// <summary>
        /// 동작을 끝까지 돌려 본다. 참이면 내려선 몸이 landed에, 걸린 틱이 ticks에 있다(실패 조건은 Advance).
        /// </summary>
        public static bool Simulate(int prog, in FighterState start, in FighterState far, SimConfig config, ArenaDef arena, SimEventBuffer events,
            out FighterState landed, out int ticks, ref Vec2 min, ref Vec2 max, int maxTicks = MaxTicks)
        {
            var f = start;
            var run = default(Run);
            int result;
            while ((result = Advance(prog, ref run, ref f, start.Health, far, config, arena, events, ref min, ref max, maxTicks)) == 0) { }
            landed = f;
            ticks = run.Tick;
            return result > 0;
        }

        /// <summary>
        /// 실제 몸에서 동작 시뮬레이션의 출발 상태(봇 자신의 몸을 복사해 지운 것): 멈춘 채 서 있고, 버튼은 뗀 상태.
        /// </summary>
        public static FighterState Rest(in FighterState me, Vec2 position, SimConfig config, ArenaDef arena)
        {
            var f = me;
            f.Position = position;
            f.Velocity = Vec2.Zero;
            f.RestartAction(ActionState.Idle);
            f.HitstopTicks = 0;
            f.MantleTicks = 0;
            f.DashTicksLeft = 0;
            f.JumpBuffer = 0;
            f.WallJumpLockTicks = 0;
            f.AirJumpsLeft = config.Movement.AirJumps;
            f.DashCharges = config.Movement.DashCharges;
            f.GrabLockTicks = 0;
            f.ThrowPending = false;
            f.PrevButtons = InputButtons.None;
            f.WallSide = 0;
            f.TicksSinceWall = FighterState.TimerCap;
            f.Health = config.Combat.MaxHealth;
            f.GroundBox = TerrainCollision.ProbeGround(position, config.HalfBody, arena, config.Movement.GroundProbeDistance);
            f.Grounded = f.GroundBox != FighterState.NoBox;
            f.TicksSinceGrounded = f.Grounded ? 0 : FighterState.TimerCap;
            return f;
        }
    }
}
