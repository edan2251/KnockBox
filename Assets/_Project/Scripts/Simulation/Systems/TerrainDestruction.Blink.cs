namespace Knockbox.Simulation
{
    /// <summary>
    /// 투척 점멸(1009, 2026-12-09 카드 5단계). 카드 연결 규칙의 사건 "투척 시작"(대기 시작)과 "투척물 첫 충돌"(위치 이동)에 반응한다.
    /// - 투척 시작: 던진 사람(주인, 규칙 1)이 카드를 가졌으면 그 던지기로 손을 떠나는 것 전부(던진 상대 + 당기는 파편들, 4단계 다중 들기 묶음)를
    ///   한 묶음으로 기록한다(FighterState.Blink 비트 7·6, BlinkShots). 새 던지기는 이전 묶음의 대기를 덮어쓴다.
    /// - 첫 충돌: 묶음의 투척물이 지형·경계·구조물·상대에 처음 닿으면 그 자리마다 판정용 사건 ThrowContact를 남긴다. 관통으로 벽을 뚫고 계속 나는 투척물도 첫 벽에서 남긴다.
    ///   충돌 없이 사라지거나(최대 비행 시간) 맵 밖으로 나간 투척물은 남기지 않는다.
    /// - 처리 단계(규칙 14): 유성 폭발 모음(ResolveBlasts) 다음, 던진 힘 정리 앞(ResolveBlinks). 같은 틱의 직격·박힘·폭발·지형 파괴가 끝난 뒤
    ///   후보 중 먼저 닿은 것(Strength 작은 것), 동률이면 던진 상대 → 파편 자리 순(Amount)으로 하나를 골라, 묶음당 한 번 던진 사람을 옮긴다(규칙 6).
    ///   도착 자리는 충돌점의 날아온 쪽에서 기본 몸 크기가 들어가는 가장 가까운 빈자리(FindBlinkSpot)이고, 없으면 점멸만 쓰고 제자리다.
    /// - 도착 뒤: 속도 0, 하던 행동을 멈추고 PowerCardParams.BlinkLockTicks 동안 입력을 받지 않는다(지속 효과 "시작 틱 + 길이", 규칙 11). 재잡기 보호는 그대로 둔다.
    /// - 대기 해제: 던진 사람이 맞거나(경직 계열)·잡히거나·KO이거나, 묶음의 투척물이 모두 사라짐. KO가 나면 두 선수의 기록을 모두 지운다(라운드 끝은 선수를 새로 만든다).
    /// - 카드 효과가 만든 사건은 다른 카드를 다시 일으키지 않는다(규칙 7): 점멸 도착(ThrowBlink)은 연출 전용이고 판정이 읽지 않는다.
    /// 기존 파일에 두지 않은 이유: 대기·충돌 후보·도착 찾기·행동 불가가 파편 비행·몸 이동·구조물 접촉에 걸쳐 있어, 투척 카드 파일(Throws)과 나눠 한곳에 모았다.
    /// </summary>
    public static partial class TerrainDestruction
    {
        /// <summary>FighterState.Blink 비트 7: 점멸 대기(투척 묶음 하나).</summary>
        public const byte BlinkPending = 0x80;
        /// <summary>FighterState.Blink 비트 6: 대기 중인 묶음에 던진 상대가 들었다.</summary>
        public const byte BlinkOpponent = 0x40;
        /// <summary>FighterState.Blink 아래 6비트: 도착 행동 불가의 시작 틱(틱 % 63 + 1, 0은 없음).</summary>
        public const byte BlinkLockMask = 0x3F;
        const int BlinkLockPeriod = 63;
        /// <summary>ThrowContact의 동률 순서: 던진 상대는 0, 파편은 자리 + 1.</summary>
        const int BlinkOrderBody = 0;

        // 투척 시작 -----------------------------------------------------------------------------------------

        /// <summary>
        /// 파편 던지기 입력(ThrowOrKeepAll·ThrowOrKeep)에서 부른다. 지금 손을 떠나는(당기는) 파편들로 새 점멸 대기 묶음을 연다(이전 묶음의 대기는 덮어쓴다).
        /// 같은 입력으로 들고 있던 상대도 던지면 FighterCombat.Throw가 BeginBlinkThrow로 이 묶음에 상대를 더한다.
        /// </summary>
        static void BeginBlinkBundle(ref SimState s, int index, ArenaDef arena, SimConfig config)
        {
            ref var f = ref index == 0 ? ref s.Fighter0 : ref s.Fighter1;
            if (!Augments.ThrowBlinks(f.Augments, config))
                return;
            int mask = 0;
            for (int i = 0; i < TerrainState.FragmentCapacity && i < arena.FragmentBodyCount; i++)
            {
                var frag = s.Terrain.GetFragment(i);
                if (frag.Mode == FragmentMode.Windup && frag.Holder == index)
                    mask |= 1 << i;
            }
            f.Blink = (byte)((f.Blink & BlinkLockMask) | BlinkPending);
            f.BlinkShots = (byte)mask;
        }

        /// <summary>
        /// 상대를 던지는 순간(FighterCombat.Throw). 다중 들기 묶음(victim.BundleThrown: 같은 던지기 입력이 파편과 함께 이미 묶음을 열었다)이면
        /// 그 묶음에 상대를 더하고(그 묶음이 이미 점멸을 썼으면 더하지 않는다: 묶음당 한 번), 아니면 상대 하나로 새 묶음을 연다.
        /// </summary>
        public static void BeginBlinkThrow(ref FighterState thrower, in FighterState victim, SimConfig config)
        {
            if (!Augments.ThrowBlinks(thrower.Augments, config))
                return;
            if (victim.BundleThrown != 0)
            {
                if ((thrower.Blink & BlinkPending) != 0)
                    thrower.Blink |= BlinkOpponent;
                return;
            }
            thrower.Blink = (byte)((thrower.Blink & BlinkLockMask) | BlinkPending | BlinkOpponent);
            thrower.BlinkShots = 0;
        }

        // 묶음에 든 투척물 ------------------------------------------------------------------------------------

        /// <summary>점멸 대기 중인가(연출: 던진 사람과 투척물을 잇는 선).</summary>
        public static bool BlinkWaiting(in FighterState thrower) => (thrower.Blink & BlinkPending) != 0;

        /// <summary>대기 중인 묶음에 파편 자리 slot이 들었는가.</summary>
        public static bool BlinkHasShot(in FighterState thrower, int slot) =>
            BlinkWaiting(thrower) && slot >= 0 && slot < TerrainState.FragmentCapacity && (thrower.BlinkShots & (1 << slot)) != 0;

        /// <summary>대기 중인 묶음에 던진 상대가 들었는가.</summary>
        public static bool BlinkHasOpponent(in FighterState thrower) =>
            (thrower.Blink & (BlinkPending | BlinkOpponent)) == (BlinkPending | BlinkOpponent);

        static bool BlinkTracksShot(in SimState s, int slot, int holder) =>
            (holder == 0 || holder == 1) && BlinkHasShot(s.GetFighter(holder), slot);

        /// <summary>선수 body가 상대(던진 사람)의 점멸 대기 묶음에 든 던져진 몸인가.</summary>
        public static bool BlinkTracksBody(in SimState s, int body) =>
            (body == 0 || body == 1) && BlinkHasOpponent(s.GetFighter(1 - body)) && s.GetFighter(body).Action != ActionState.Held;

        // 첫 충돌 후보 ------------------------------------------------------------------------------------------

        static void NoteBlinkContact(int tick, int thrower, Vec2 point, Vec2 direction, float when, int order, SimEventBuffer events) =>
            events.AddRule(new SimEvent(tick, SimEventType.ThrowContact, thrower, point, SimMath.Normalize(direction), SimMath.Clamp(when, 0f, 1f))
            {
                Amount = order,
            });

        /// <summary>이 틱 이동(from → velocity × Dt)에서 point에 닿은 때(0~1): 진행 방향으로 몸 가장자리가 point에 닿기까지의 비율.</summary>
        static float BodyContactTime(Vec2 from, Vec2 velocity, Vec2 point, float half)
        {
            var step = velocity * SimConfig.Dt;
            float travel = SimMath.Length(step);
            if (travel < 1e-5f)
                return 0f;
            return (Vec2.Dot(point - from, step * (1f / travel)) - half) / travel;
        }

        /// <summary>
        /// 처리 단계 3(선수 이동·접촉) 뒤: 던져진 몸 body가 이번 이동에서 지형·경계에 닿았으면(착지·천장·벽·경계) 첫 충돌 후보로 남긴다.
        /// 접촉점은 닿은 면 쪽 몸 가장자리, 닿은 때는 막힌 이동 거리 ÷ 원래 이동 거리.
        /// </summary>
        public static void NoteBlinkMove(in SimState s, int body, in FighterState before, in MoveContacts contacts, SimConfig config, SimEventBuffer events)
        {
            if (!config.Match.PowerCards || !BlinkTracksBody(s, body))
                return;
            if (!contacts.Landed && !contacts.HitCeiling && contacts.HitWall == 0 && !contacts.HitBoundary)
                return;
            var f = s.GetFighter(body);
            int sx = contacts.HitWall != 0 ? contacts.HitWall : contacts.BoundaryX;
            int sy = contacts.Landed ? -1 : contacts.HitCeiling ? 1 : contacts.BoundaryY;
            // 이동 접촉은 중력 방향으로 돈 좌표다(CR-004 E). 그 밖의 설정은 그대로(g = 0).
            var side = SpiderMovement.ToWorld(new Vec2(sx, sy), f.GravityDir);
            var point = f.Position + side * config.HalfBody;
            var step = before.Velocity * SimConfig.Dt;
            float travel = SimMath.Length(step);
            float when = travel > 1e-5f ? SimMath.Length(f.Position - before.Position) / travel : 0f;
            var direction = travel > 1e-5f ? before.Velocity : side;
            NoteBlinkContact(s.Tick, 1 - body, point, direction, when, BlinkOrderBody, events);
        }

        /// <summary>
        /// 처리 단계 3의 구조물 접촉(PropInteraction): 던져진 몸이 구조물에 닿았다(겹침 깊이 depth). 닿은 때는 끝에서 겹친 만큼 앞으로 당긴다.
        /// tracked는 Resolve가 이동 전에 BlinkTracksBody로 정한다.
        /// </summary>
        internal static void NoteBlinkProp(int tick, int body, in FighterState before, Vec2 point, float depth, SimEventBuffer events)
        {
            var step = before.Velocity * SimConfig.Dt;
            float travel = SimMath.Length(step);
            float when = travel > 1e-5f ? 1f - depth / travel : 1f;
            NoteBlinkContact(tick, 1 - body, point, travel > 1e-5f ? before.Velocity : point - before.Position, when, BlinkOrderBody, events);
        }

        // 도착 --------------------------------------------------------------------------------------------------

        /// <summary>
        /// 처리 단계 6 다음(유성 폭발 모음 뒤, 던진 힘 정리 앞). 행동 불가 기록을 정리하고, 대기 해제 조건을 본 뒤, 이번 틱 후보가 있으면 하나를 골라 옮긴다.
        /// 선수 0 → 1 순(규칙 14). 파워업 카드 설정이 아니면 아무것도 하지 않는다.
        /// </summary>
        public static void ResolveBlinks(ref SimState s, SimConfig config, ArenaDef arena, SimEventBuffer events)
        {
            if (!config.Match.PowerCards)
                return;
            ResolveBlink(ref s, 0, config, arena, events);
            ResolveBlink(ref s, 1, config, arena, events);
        }

        static void ResolveBlink(ref SimState s, int t, SimConfig config, ArenaDef arena, SimEventBuffer events)
        {
            ref var f = ref t == 0 ? ref s.Fighter0 : ref s.Fighter1;
            if ((f.Blink & BlinkLockMask) != 0 && BlinkLockElapsed(f.Blink, s.Tick) >= config.Combat.PowerCards.BlinkLockTicks)
                f.Blink = (byte)(f.Blink & ~BlinkLockMask);
            if ((f.Blink & BlinkPending) == 0)
            {
                EndBlinkWait(ref f);
                return;
            }
            // 대기 해제: 던진 사람이 맞음(경직 계열)·잡힘·KO. 같은 틱에 첫 충돌이 있어도 해제가 먼저다.
            if (f.IsStunned || f.Action == ActionState.Held || f.Action == ActionState.KO || f.Health <= 0)
            {
                EndBlinkWait(ref f);
                return;
            }
            int pick = -1;
            for (int e = 0; e < events.RuleCount; e++)
            {
                ref readonly var ev = ref events.Rule(e);
                if (ev.Type != SimEventType.ThrowContact || ev.Tick != s.Tick || ev.Fighter != t)
                    continue;
                if (pick < 0)
                {
                    pick = e;
                    continue;
                }
                ref readonly var best = ref events.Rule(pick);
                if (ev.Strength < best.Strength || (ev.Strength == best.Strength && ev.Amount < best.Amount))
                    pick = e;
            }
            if (pick >= 0)
            {
                EndBlinkWait(ref f);
                var contact = events.Rule(pick);
                ArriveBlink(ref s, t, contact.Position, contact.Direction, config, arena, events);
                return;
            }
            // 묶음에 남은 투척물: 당기는 중이거나 날아가는 파편, 던져져 날아가는 상대. 모두 사라지면 대기를 끝낸다.
            int live = 0;
            for (int i = 0; i < TerrainState.FragmentCapacity && arena != null && i < arena.FragmentBodyCount; i++)
            {
                if ((f.BlinkShots & (1 << i)) == 0)
                    continue;
                var frag = s.Terrain.GetFragment(i);
                if (frag.Holder == t && (frag.Mode == FragmentMode.Windup || frag.Mode == FragmentMode.Shot))
                    live |= 1 << i;
            }
            f.BlinkShots = (byte)live;
            if ((f.Blink & BlinkOpponent) != 0)
            {
                var victim = s.GetFighter(1 - t);
                if (victim.Action != ActionState.Thrown && !FighterCombat.ThrowSlamArmed(victim, config))
                    f.Blink = (byte)(f.Blink & ~BlinkOpponent);
            }
            if (f.BlinkShots == 0 && (f.Blink & BlinkOpponent) == 0)
                f.Blink = (byte)(f.Blink & ~BlinkPending);
        }

        static void EndBlinkWait(ref FighterState f)
        {
            f.Blink = (byte)(f.Blink & BlinkLockMask);
            f.BlinkShots = 0;
        }

        /// <summary>KO가 나면 두 선수의 점멸 기록(대기·행동 불가)을 모두 지운다(지속 효과는 KO·라운드 끝에 지움, 규칙 11).</summary>
        public static void ClearBlink(ref FighterState f)
        {
            f.Blink = 0;
            f.BlinkShots = 0;
        }

        /// <summary>
        /// 던진 사람 t를 첫 충돌점 쪽으로 옮긴다. 빈자리가 없으면 제자리(점멸은 이미 썼다). 옮겼으면 속도 0, 하던 행동을 멈추고(들고 있는 것은 그대로) 행동 불가를 시작한다.
        /// 도착 피해는 없다. 연출 사건 ThrowBlink를 남긴다.
        /// </summary>
        static void ArriveBlink(ref SimState s, int t, Vec2 contact, Vec2 direction, SimConfig config, ArenaDef arena, SimEventBuffer events)
        {
            ref var f = ref t == 0 ? ref s.Fighter0 : ref s.Fighter1;
            var from = f.Position;
            var spot = Vec2.Zero;
            bool moved = arena != null && FindBlinkSpot(s, t, contact, direction, config, arena, out spot);
            if (moved)
            {
                f.Position = spot;
                f.Velocity = Vec2.Zero;
                if (f.Action != ActionState.Holding)
                {
                    f.RestartAction(ActionState.Airborne);
                    f.ThrowPending = false;
                    f.AttackId = FighterState.NoAttack;
                    f.AttackHasHit = false;
                    f.AttackDir = Vec2.Zero;
                }
                f.AttackBuffer = 0;
                f.DashTicksLeft = 0;
                f.JumpCutEligible = false;
                f.MantleTicks = 0;
                f.Grounded = false;
                f.GroundBox = FighterState.NoBox;
                f.OnProp = 0;
                f.Surface = FighterState.SurfaceNone;
                f.Blink = (byte)((f.Blink & ~BlinkLockMask) | BlinkLockStart(s.Tick));
            }
            // 연출(충돌점 섬광 → 등장)이 쓰도록 충돌점도 도착 위치 기준으로 실어 보낸다(사건은 상태가 아니라 체크섬과 무관).
            events.Add(new SimEvent(s.Tick, SimEventType.ThrowBlink, t, f.Position, from - f.Position, moved ? 1f : 0f)
            {
                SurfaceNormal = contact - f.Position,
            });
        }

        /// <summary>
        /// 도착 자리: 충돌점에서 날아온 쪽으로 몸 반 크기만큼 물러난 점을 기준으로, 날아온 쪽(뒤로 0~BlinkSearchReach)과 옆(±BlinkSearchReach)을
        /// BlinkSearchStep 간격 격자로 보며 기준에서 가장 가까운 빈자리를 고른다. 같은 거리면 뒤로 적게 간 것 → 옆 + → 옆 − 순(고정 순서, 규칙 14·16).
        /// 몸 크기는 기본 몸(거대화도 같다). 지형·부서지는 상자·경기장 끝 경계와 겹치거나 상대 몸과 겹치는 자리는 빈자리가 아니다.
        /// </summary>
        static bool FindBlinkSpot(in SimState s, int t, Vec2 contact, Vec2 direction, SimConfig config, ArenaDef arena, out Vec2 spot)
        {
            ref readonly var p = ref config.Combat.PowerCards;
            float half = config.HalfBody;
            var back = SimMath.Normalize(direction) * -1f;
            if (back.LengthSquared == 0f)
            {
                back = SimMath.Normalize(s.GetFighter(t).Position - contact);
                if (back.LengthSquared == 0f)
                    back = new Vec2(0f, 1f);
            }
            var side = new Vec2(-back.Y, back.X);
            float step = SimMath.Max(.05f, p.BlinkSearchStep);
            int reach = SimMath.Max(0, (int)(SimMath.Max(0f, p.BlinkSearchReach) / step + .5f));
            var origin = contact + back * (half + .02f);
            var other = s.GetFighter(1 - t).Position;
            for (int key = 0; key <= 2 * reach * reach; key++)
            {
                for (int a = 0; a <= reach; a++)
                {
                    int rest = key - a * a;
                    if (rest < 0)
                        break;
                    int b = SimMath.RoundToInt(SimMath.Sqrt(rest));
                    if (b * b != rest || b > reach)
                        continue;
                    if (BlinkFree(s, origin + back * (a * step) + side * (b * step), half, other, arena, out spot))
                        return true;
                    if (b != 0 && BlinkFree(s, origin + back * (a * step) - side * (b * step), half, other, arena, out spot))
                        return true;
                }
            }
            spot = default;
            return false;
        }

        static bool BlinkFree(in SimState s, Vec2 at, float half, Vec2 other, ArenaDef arena, out Vec2 spot)
        {
            spot = at;
            float bx = arena.HasBoundary ? arena.BoundaryHalfWidth : arena.HalfWidth;
            float by = arena.HasBoundary ? arena.BoundaryHalfHeight : arena.HalfHeight;
            if (SimMath.Abs(at.X) > bx - half || SimMath.Abs(at.Y) > by - half)
                return false;
            if (SimMath.Abs(at.X - other.X) < 2f * half && SimMath.Abs(at.Y - other.Y) < 2f * half)
                return false;
            return !TerrainCollision.OverlapsSolid(at, half, arena) && !BoxAt(s, arena, at, half);
        }

        // 행동 불가(지속 효과) --------------------------------------------------------------------------------------

        static byte BlinkLockStart(int tick) => (byte)(tick % BlinkLockPeriod + 1);

        /// <summary>도착 행동 불가가 시작된 뒤 지난 틱(기록이 없으면 의미 없음). 시작 틱을 63으로 나눈 나머지로 저장하므로 길이는 62틱까지.</summary>
        static int BlinkLockElapsed(byte blink, int tick) =>
            ((tick % BlinkLockPeriod) - ((blink & BlinkLockMask) - 1) + BlinkLockPeriod) % BlinkLockPeriod;

        /// <summary>도착 뒤 행동 불가 중인가(도착 다음 틱부터 BlinkLockTicks틱).</summary>
        public static bool BlinkLocked(in FighterState f, int tick, SimConfig config)
        {
            if ((f.Blink & BlinkLockMask) == 0)
                return false;
            int elapsed = BlinkLockElapsed(f.Blink, tick);
            return elapsed >= 1 && elapsed <= config.Combat.PowerCards.BlinkLockTicks;
        }

        /// <summary>
        /// 처리 단계 1 앞(StepFighters 처음): 행동 불가 중인 선수의 이동·버튼 입력을 비운다(조준은 든 조각 방향에만 쓰이므로 둔다).
        /// 실제 입력은 PrevButtons에 그대로 남아, 누르고 있던 버튼이 풀리는 틱에 새 눌림으로 잡히지 않는다.
        /// </summary>
        public static void BlinkLockInputs(in SimState s, ref InputFrame p0, ref InputFrame p1, SimConfig config)
        {
            if (!config.Match.PowerCards)
                return;
            if (BlinkLocked(s.Fighter0, s.Tick, config))
                p0 = new InputFrame(0, 0, InputButtons.None, p0.Aim, p0.Command);
            if (BlinkLocked(s.Fighter1, s.Tick, config))
                p1 = new InputFrame(0, 0, InputButtons.None, p1.Aim, p1.Command);
        }
    }
}
