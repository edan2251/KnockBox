using Knockbox.Game;
using Knockbox.Presentation;
using Knockbox.Simulation;
using NUnit.Framework;
using UnityEngine;

namespace Knockbox.Tests.EditMode
{
    /// <summary>
    /// 정사각 슬라임 조작(Combat.Grip.SlimeHandling, 2026-11-26): 연습 빌드 참고본의 조작·잡기 동작을 리워크 조작 위에 옮긴 규칙과
    /// 마우스 두 버튼 조합, 슬라임 윤곽(표시 전용)을 확인한다. 꺼진 설정은 지금까지의 Grip 체크섬 그대로다.
    /// 기본 배치: Brawl 맵 바닥.
    /// </summary>
    public class SlimeHandlingTests
    {
        static SimConfig Config(bool slime = true) =>
            new SimConfig(MovementParams.Default, BrawlParams.Match(MatchParams.Default),
                BrawlParams.Combat(CombatParams.Default, revisedBalance: true, grip: true, slime: slime), RuleSet.Brawl);

        static ArenaDef arena;
        static ArenaDef Arena => arena ??= ArenaFiles.LoadByName(MatchRunner.BrawlArenaName);

        static SimWorld World(SimConfig config, float x0 = -2f, float x1 = -0.9f)
        {
            float y = Arena.SpawnFoot0.Y + config.HalfBody;
            return TestWorlds.CreateAt(new Vec2(x0, y), new Vec2(x1, y), config, Arena);
        }

        /// <summary>평평한 Box 맵 바닥(달리기·점프 비교용, 가운데 기둥 x −1~1 앞까지). 상대는 멀리 둔다.</summary>
        static SimWorld Open(SimConfig config, float x0 = -14f)
        {
            float y = -8f + config.HalfBody;
            var w = TestWorlds.CreateAt(new Vec2(x0, y), new Vec2(12.5f, y), config);
            for (int i = 0; i < 4; i++)
                w.Step(default, default);
            return w;
        }

        static InputFrame In(InputButtons buttons, int aimIndex, int moveX = 0, int moveY = 0) =>
            new InputFrame(moveX, moveY, buttons, AimDirections.Encode(aimIndex));

        static int CountGrabStarts(SimWorld w)
        {
            int n = 0;
            for (int e = 0; e < w.Events.Count; e++)
                if (w.Events[e].Type == SimEventType.GrabStart && w.Events[e].Strength == 0f) n++;
            return n;
        }

        static bool Has(SimWorld w, SimEventType type)
        {
            for (int e = 0; e < w.Events.Count; e++)
                if (w.Events[e].Type == type) return true;
            return false;
        }

        // ---- 설정 ----------------------------------------------------------------

        [Test]
        public void Disabled_KeepsGripChecksum_EnabledChangesIt()
        {
            var grip = BrawlParams.Combat(CombatParams.Default, revisedBalance: true, grip: true);
            var explicitOff = grip;
            explicitOff.Grip.SlimeHandling = false;
            Assert.AreEqual(
                new SimConfig(MovementParams.Default, MatchParams.Default, grip, RuleSet.Brawl).ComputeChecksum(),
                new SimConfig(MovementParams.Default, MatchParams.Default, explicitOff, RuleSet.Brawl).ComputeChecksum());
            Assert.AreNotEqual(Config(false).ComputeChecksum(), Config(true).ComputeChecksum(), "켜면 설정이 달라 기록·접속이 섞이지 않음");
            var noGrip = BrawlParams.Combat(CombatParams.Default, revisedBalance: true, grip: false, slime: true);
            Assert.IsFalse(noGrip.Grip.SlimeHandling, "리워크 조작 없이 켜지지 않음");
        }

        // ---- 좌클릭: 짧게·길게 떼면 한 번 잡기 ------------------------------------------

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(8)]
        [TestCase(40)]
        public void LeftRelease_GrabsExactlyOnce_ShortOrLong(int holdTicks)
        {
            var w = World(Config(), -4f, 4f);
            int grabs = 0;
            for (int i = 0; i < holdTicks; i++)
            {
                w.Step(In(InputButtons.Grab, 0), default);
                grabs += CountGrabStarts(w);
                Assert.AreEqual(ActionState.GripReady, w.State.Fighter0.Action, "누르는 동안 잡기 자세");
            }
            for (int i = 0; i < 40; i++)
            {
                w.Step(In(InputButtons.None, 0), default);
                grabs += CountGrabStarts(w);
            }
            Assert.AreEqual(1, grabs, "떼면 앞잡기 한 번");
        }

        // ---- 움직이며 잡기: 멈추지 않음, 점프 유지 ----------------------------------------

        [Test]
        public void ReadyAndGrab_KeepRunSpeed_NoSuddenStop()
        {
            var config = Config();
            var w = Open(config);
            var plain = Open(config);
            for (int i = 0; i < 20; i++)
            {
                w.Step(In(InputButtons.None, 0, moveX: 1), default);
                plain.Step(In(InputButtons.None, 0, moveX: 1), default);
            }
            float max = config.Movement.MaxRunSpeed;
            float perTick = config.Movement.GroundDecel * SimConfig.Dt;
            Assert.AreEqual(max, w.State.Fighter0.Velocity.X, 1e-3f);
            float last = max;
            for (int i = 0; i < 10; i++)
            {
                w.Step(In(InputButtons.Grab, 0, moveX: 1), default);
                Assert.AreEqual(ActionState.GripReady, w.State.Fighter0.Action);
                float vx = w.State.Fighter0.Velocity.X;
                Assert.GreaterOrEqual(vx, last - perTick - 1e-3f, "잡기 자세로 바뀌어도 감속률보다 빨리 서지 않음");
                Assert.GreaterOrEqual(vx, max * .88f - 1e-3f, "잡기 자세는 최고 속도의 88%");
                last = vx;
            }
            Assert.AreEqual(max * .88f, last, 1e-3f);
            w.Step(In(InputButtons.None, 0, moveX: 1), default);
            Assert.AreEqual(ActionState.Grab, w.State.Fighter0.Action);
            for (int i = 0; i < 8; i++)
            {
                w.Step(In(InputButtons.None, 0, moveX: 1), default);
                var g = w.State.Fighter0;
                Assert.GreaterOrEqual(g.Velocity.X, last - 1e-3f, $"잡기 중에는 멈추지 않고 다시 빨라짐 (틱 {i}, {g.Action})");
                last = g.Velocity.X;
            }
        }

        [Test]
        public void WhiffRecovery_SlidesToStop_AndCannotJump()
        {
            var config = Config();
            var w = Open(config);
            for (int i = 0; i < 20; i++)
                w.Step(In(InputButtons.None, 0, moveX: 1), default);
            w.Step(In(InputButtons.Grab, 0, moveX: 1), default);
            w.Step(In(InputButtons.None, 0, moveX: 1), default);
            ref readonly var grab = ref config.Combat.Grab;
            while (w.State.Fighter0.ActionTick < grab.StartupTicks + grab.ActiveTicks)
                w.Step(In(InputButtons.None, 0, moveX: 1), default);
            Assert.AreEqual(ActionState.Grab, w.State.Fighter0.Action, "헛잡기 후딜");
            float before = w.State.Fighter0.Velocity.X;
            bool jumped = false;
            for (int i = 0; i < 12; i++)
            {
                w.Step(In(i == 3 ? InputButtons.Jump : InputButtons.None, 0, moveX: 1), default);
                jumped |= Has(w, SimEventType.Jump);
            }
            Assert.AreEqual(ActionState.Grab, w.State.Fighter0.Action);
            Assert.Less(w.State.Fighter0.Velocity.X, before * .2f, "후딜에는 미끄러지며 멈춤(헛잡기 빈틈)");
            Assert.IsFalse(jumped, "후딜에는 점프 없음");
        }

        [Test]
        public void JumpThenGrabInAir_KeepsJumpArc_AndJumpWorksInReady()
        {
            var config = Config();
            var w = Open(config);
            var plain = Open(config);
            Assert.IsTrue(w.State.Fighter0.Grounded);
            w.Step(In(InputButtons.Jump, 0), default);
            plain.Step(In(InputButtons.Jump, 0), default);
            Assert.IsFalse(w.State.Fighter0.Grounded);
            for (int i = 0; i < 6; i++)
            {
                var b = i < 3 ? InputButtons.Jump | InputButtons.Grab : InputButtons.Jump;
                w.Step(In(b, 16, moveX: 1), default);
                plain.Step(In(InputButtons.Jump, 16, moveX: 1), default);
                Assert.AreEqual(plain.State.Fighter0.Velocity.Y, w.State.Fighter0.Velocity.Y, 1e-3f, "공중 잡기 자세·잡기에서 점프 높이가 잘리지 않음");
                Assert.AreEqual(plain.State.Fighter0.Velocity.X, w.State.Fighter0.Velocity.X, 1e-3f);
            }
            Assert.AreEqual(ActionState.Grab, w.State.Fighter0.Action, "공중에서 떼면 잡기");

            var ground = Open(config);
            ground.Step(In(InputButtons.Grab, 0), default);
            ground.Step(In(InputButtons.Grab | InputButtons.Jump, 0), default);
            Assert.AreEqual(ActionState.GripReady, ground.State.Fighter0.Action);
            Assert.IsTrue(Has(ground, SimEventType.Jump), "잡기 자세 중 점프");
        }

        // ---- 잡기가 먹히지 않음: 후딜 중 누른 좌클릭 ------------------------------------

        [Test]
        public void ClickDuringWhiffRecovery_HeldThrough_StartsReady_ThenGrabs()
        {
            var config = Config();
            var w = World(config, -6f, 6f);
            w.Step(In(InputButtons.Grab, 0), default);
            w.Step(In(InputButtons.None, 0), default);
            Assert.AreEqual(ActionState.Grab, w.State.Fighter0.Action);
            // 헛잡기 후딜 중에 눌러 끝날 때까지 누르고 있는다.
            w.Step(In(InputButtons.None, 0), default);
            int guard = 0;
            while (w.State.Fighter0.Action == ActionState.Grab && guard++ < 60)
                w.Step(In(InputButtons.Grab, 0), default);
            w.Step(In(InputButtons.Grab, 0), default);
            Assert.AreEqual(ActionState.GripReady, w.State.Fighter0.Action, "후딜이 끝나면 잡기 자세로 이어짐");
            int grabs = 0;
            for (int i = 0; i < 4; i++)
            {
                w.Step(In(InputButtons.None, 0), default);
                grabs += CountGrabStarts(w);
            }
            Assert.AreEqual(1, grabs, "떼면 잡기");
        }

        [Test]
        public void TapEarlyInRecovery_OnlyBuffersBriefly()
        {
            var config = Config();
            var w = World(config, -6f, 6f);
            w.Step(In(InputButtons.Grab, 0), default);
            w.Step(In(InputButtons.None, 0), default);
            w.Step(In(InputButtons.Grab, 0), default);
            w.Step(In(InputButtons.None, 0), default);
            int grabs = 0;
            for (int i = 0; i < 60; i++)
            {
                w.Step(In(InputButtons.None, 0), default);
                grabs += CountGrabStarts(w);
            }
            Assert.AreEqual(0, grabs, "오래 전에 뗀 짧은 클릭은 나중에 잡기로 나가지 않음");
            Assert.AreNotEqual(ActionState.GripReady, w.State.Fighter0.Action);
        }

        // ---- 위·아래·대각선 잡기, 들고 돌기, 던지기 ---------------------------------------

        [TestCase(8)]
        [TestCase(16)]
        [TestCase(24)]
        [TestCase(40)]
        [TestCase(48)]
        [TestCase(56)]
        public void Capture_KeepsActualBearing(int aim)
        {
            var config = Config();
            var events = new SimEventBuffer();
            var direction = AimDirections.Direction(aim);
            var a = new FighterState { Action = ActionState.Grab, ActionTick = config.Combat.Grab.StartupTicks,
                AttackDir = direction, Facing = 1, Health = config.Combat.MaxHealth };
            var b = new FighterState { Position = direction * .96f, Action = ActionState.Airborne,
                Facing = -1, Health = config.Combat.MaxHealth };
            FighterCombat.ResolveInteractions(ref a, ref b, false, false, config, 0, events);
            Assert.AreEqual(ActionState.Holding, a.Action);
            Assert.AreEqual(ActionState.Held, b.Action);
            Assert.Greater(Vec2.Dot(SimMath.Normalize(b.Position - a.Position), direction), .999f, "잡은 쪽(위·아래·대각선)에 붙음");
        }

        static void HoldTick(ref FighterState a, ref FighterState b, int aim, SimConfig config, SimEventBuffer events,
            ArenaDef terrain = null, bool throwNow = false)
        {
            a.ActionTick++;
            a.PrevButtons = InputButtons.None;
            FighterCombat.BeginTick(ref a, In(throwNow ? InputButtons.Grab : InputButtons.None, aim), config, 0, a.ActionTick, events);
            FighterCombat.ResolveInteractions(ref a, ref b, false, false, default, config, terrain, a.ActionTick, events);
        }

        [Test]
        public void Holding_SpinsFullCircleSnug_AndThrowsFromHeldPosition()
        {
            var config = Config();
            var events = new SimEventBuffer();
            var a = new FighterState { Action = ActionState.Holding, AttackDir = new Vec2(1, 0), Facing = 1 };
            var b = new FighterState { Action = ActionState.Held, Position = new Vec2(.8f, 0), Health = config.Combat.MaxHealth };
            float body = config.Movement.BodySize;
            for (int i = 2; i <= AimDirections.Count; i += 2)
            {
                HoldTick(ref a, ref b, i, config, events);
                Assert.AreEqual(ActionState.Held, b.Action);
                Assert.Greater(Vec2.Dot(SimMath.Normalize(b.Position), AimDirections.Direction(i)), .999f, "조준을 따라 몸 둘레를 돔");
                float distance = SimMath.Length(b.Position);
                Assert.That(distance, Is.InRange(body * .85f, body * 1.2f), "몸에 바짝 붙어 있음");
            }
            // 오른쪽에 든 채 왼쪽을 겨누고 던지면, 몸을 뚫지 않고 둘레로 휘둘러 왼쪽에 닿았을 때 놓는다(반 바퀴 8틱 안).
            HoldTick(ref a, ref b, 32, config, events, throwNow: true);
            int ticks = 1;
            while (b.Action == ActionState.Held && ticks < 12)
            {
                Assert.That(SimMath.Length(b.Position), Is.InRange(body * .85f, body * 1.2f), "휘두르는 동안에도 몸 둘레에 있음(뚫지 않음)");
                HoldTick(ref a, ref b, 32, config, events);
                ticks++;
            }
            Assert.AreEqual(ActionState.Thrown, b.Action);
            Assert.LessOrEqual(ticks, 9, "반 바퀴 휘두르기는 8틱 안팎");
            Assert.Less(b.Position.X, 0f, "왼쪽에서 놓음");
            Assert.Less(b.Velocity.X, -40f, "조준 쪽(왼쪽)으로 날아감");
            Assert.AreEqual(0, a.AttackBuffer);
        }

        [TestCase(32, 0)]
        [TestCase(0, 32)]
        [TestCase(0, 40)]
        [TestCase(32, 56)]
        public void ReverseThrowOnFloor_SwingsOverTheTop_ThrowsTowardAim(int heldAt, int aim)
        {
            var config = Config();
            var events = new SimEventBuffer();
            var floor = new ArenaDef("Floor", new[] { new ArenaBox(TerrainKind.Solid, -12f, -1f, 12f, 0f) }, Vec2.Zero, Vec2.Zero);
            float half = config.HalfBody, body = config.Movement.BodySize;
            var dir = AimDirections.Direction(heldAt);
            var a = new FighterState { Action = ActionState.Holding, AttackDir = dir, ThrowDirection = dir, Position = new Vec2(0f, half), Facing = (sbyte)(dir.X < 0 ? -1 : 1) };
            var b = new FighterState { Action = ActionState.Held, Position = a.Position + dir * (body * .86f), Health = config.Combat.MaxHealth };
            HoldTick(ref a, ref b, aim, config, events, floor, throwNow: true);
            int ticks = 1;
            while (b.Action == ActionState.Held && ticks < 12)
            {
                Assert.IsFalse(TerrainCollision.OverlapsSolid(b.Position, half, floor), "바닥을 뚫고 돌지 않음");
                HoldTick(ref a, ref b, aim, config, events, floor);
                ticks++;
            }
            Assert.AreEqual(ActionState.Thrown, b.Action);
            var want = AimDirections.Direction(aim);
            float along = Vec2.Dot(SimMath.Normalize(b.Velocity), want);
            Assert.Greater(along, .7f, $"조준 쪽으로 날아감({b.Velocity.X:F1},{b.Velocity.Y:F1})");
            Assert.Greater(Vec2.Dot(b.Position - a.Position, want), 0f, "조준 쪽에서 놓음(내 몸을 지나지 않음)");
        }

        [Test]
        public void AlignedThrow_ReleasesSameTick_FromHeldPosition()
        {
            var config = Config();
            var events = new SimEventBuffer();
            var a = new FighterState { Action = ActionState.Holding, AttackDir = new Vec2(1, 0), ThrowDirection = new Vec2(1, 0), Facing = 1 };
            var b = new FighterState { Action = ActionState.Held, Position = new Vec2(.62f, 0), Health = config.Combat.MaxHealth };
            HoldTick(ref a, ref b, 0, config, events);
            var held = b.Position;
            HoldTick(ref a, ref b, 0, config, events, throwNow: true);
            Assert.AreEqual(ActionState.Thrown, b.Action, "이미 그쪽을 들고 있으면 바로 던짐");
            Assert.That((b.Position - held).LengthSquared, Is.LessThan(.0000001f), "등 뒤로 옮기지 않고 그 자리에서");
            Assert.Greater(b.Velocity.X, 0f);
        }

        [Test]
        public void CarryBlockedByLowCeiling_StaysAttached_NoGap()
        {
            var config = Config();
            var events = new SimEventBuffer();
            var terrain = new ArenaDef("LowCeiling", new[]
            {
                new ArenaBox(TerrainKind.Solid, -12f, -1f, 12f, 0f),
                new ArenaBox(TerrainKind.Solid, 1f, 1.0f, 8f, 2f),
            }, Vec2.Zero, Vec2.Zero);
            float half = config.HalfBody, body = config.Movement.BodySize;
            var a = new FighterState { Action = ActionState.Holding, AttackDir = new Vec2(0, 1), ThrowDirection = new Vec2(0, 1), Facing = 1, Position = new Vec2(-1f, half) };
            var b = new FighterState { Action = ActionState.Held, Position = new Vec2(-1f, half + body * .86f), Health = config.Combat.MaxHealth };
            for (int t = 0; t <= 60; t++)
            {
                a.Position.X += 4f / 60f;
                a.ActionTick = 0; // 최대 유지 시간(놓기)과 무관하게 걷는 동안만 본다.
                HoldTick(ref a, ref b, 16, config, events, terrain);
                Assert.AreEqual(ActionState.Held, b.Action);
                Assert.LessOrEqual(SimMath.Length(b.Position - a.Position), body * 1.2f, $"천장 아래로 걸어가도 떨어져 남지 않음(틱 {t})");
                Assert.IsFalse(TerrainCollision.OverlapsSolid(b.Position, half, terrain), "지형에 묻히지 않음");
            }
        }

        [Test]
        public void WalkingIntoWallWhileCarrying_DoesNotPassThroughHeldBody()
        {
            var config = Config();
            var events = new SimEventBuffer();
            var terrain = new ArenaDef("Wall", new[]
            {
                new ArenaBox(TerrainKind.Solid, -12f, -1f, 12f, 0f),
                new ArenaBox(TerrainKind.Solid, 2f, 0f, 3f, 6f),
            }, Vec2.Zero, Vec2.Zero);
            float half = config.HalfBody, body = config.Movement.BodySize;
            var a = new FighterState { Action = ActionState.Holding, AttackDir = new Vec2(1, 0), ThrowDirection = new Vec2(1, 0), Facing = 1, Position = new Vec2(-1f, half) };
            var b = new FighterState { Action = ActionState.Held, Position = new Vec2(-1f + body * .86f, half), Health = config.Combat.MaxHealth };
            for (int t = 0; t <= 40; t++)
            {
                a.Position.X = Mathf.Min(2f - half, a.Position.X + 4f / 60f);
                HoldTick(ref a, ref b, 0, config, events, terrain);
                Assert.GreaterOrEqual(SimMath.Length(b.Position - a.Position), body * .8f, $"벽으로 밀고 가도 몸이 겹치지 않음(틱 {t})");
                Assert.IsFalse(TerrainCollision.OverlapsSolid(b.Position, half, terrain));
            }
            Assert.Greater(b.Position.Y, a.Position.Y + half, "벽에 막히면 위로 넘겨 듦");
        }

        [Test]
        public void ReverseThrowInWorld_DoesNotShoveThrower()
        {
            var config = Config();
            var w = Open(config, -10f);
            var s = w.State;
            s.Fighter1.Position = new Vec2(s.Fighter0.Position.X + 1.2f, s.Fighter0.Position.Y);
            w.State = s;
            w.Step(In(InputButtons.Grab, 0), default);
            w.Step(In(InputButtons.None, 0), default);
            for (int i = 0; i < 20 && w.State.Fighter0.Action != ActionState.Holding; i++) w.Step(In(InputButtons.None, 0), default);
            for (int i = 0; i < 30; i++) w.Step(In(InputButtons.None, 0), default); // 잡으며 들어간 걸음이 멈출 때까지
            Assert.AreEqual(ActionState.Holding, w.State.Fighter0.Action);
            float x = w.State.Fighter0.Position.X;
            w.Step(In(InputButtons.Grab, 32), default);
            for (int i = 0; i < 20; i++) w.Step(In(InputButtons.None, 32), default);
            Assert.AreEqual(ActionState.Thrown, w.State.Fighter1.Action);
            Assert.Less(w.State.Fighter1.Position.X, w.State.Fighter0.Position.X, "왼쪽으로 날아감");
            Assert.AreEqual(x, w.State.Fighter0.Position.X, .05f, "던진 쪽이 밀려나지 않음");
        }

        [Test]
        public void BlockedSpin_DoesNotCrossWall_AndCanStillThrow()
        {
            var config = Config();
            var events = new SimEventBuffer();
            var terrain = new ArenaDef("CarryWall", new[] { new ArenaBox(TerrainKind.Solid, 1.05f, -4f, 1.20f, 4f) },
                Vec2.Zero, Vec2.Zero);
            var a = new FighterState { Action = ActionState.Holding, AttackDir = new Vec2(0, 1), Facing = 1 };
            var b = new FighterState { Action = ActionState.Held, Position = new Vec2(0, .85f), Health = config.Combat.MaxHealth };
            for (int i = 0; i < 20; i++)
                HoldTick(ref a, ref b, 0, config, events, terrain);
            Assert.AreEqual(ActionState.Held, b.Action);
            Assert.LessOrEqual(b.Position.X + config.HalfBody, 1.05001f, "벽을 넘어 돌지 않음");
            var held = b.Position;
            HoldTick(ref a, ref b, 0, config, events, terrain, true);
            Assert.AreEqual(ActionState.Thrown, b.Action);
            Assert.That((b.Position - held).LengthSquared, Is.LessThan(.0000001f));
            Assert.Greater(b.Velocity.X, 0f);
        }

        [Test]
        public void GrabInWorld_ThenSpinAndThrow_ThrowClickDoesNotRegrab()
        {
            var config = Config();
            var w = World(config, -2.2f, -0.9f);
            w.Step(In(InputButtons.Grab, 0), default);
            w.Step(In(InputButtons.None, 0), default);
            for (int i = 0; i < 20 && w.State.Fighter0.Action != ActionState.Holding; i++)
                w.Step(In(InputButtons.None, 0), default);
            Assert.AreEqual(ActionState.Holding, w.State.Fighter0.Action);
            // 위로 돌린다.
            for (int i = 0; i < 12; i++)
                w.Step(In(InputButtons.None, 16), default);
            var up = w.State.Fighter1.Position - w.State.Fighter0.Position;
            Assert.Greater(up.Y, config.HalfBody, "위로 들어 올림");
            w.Step(In(InputButtons.Grab, 16), default);
            Assert.AreEqual(ActionState.Thrown, w.State.Fighter1.Action, "새 좌클릭으로 던짐");
            Assert.Greater(w.State.Fighter1.Velocity.Y, 0f);
            int grabs = 0;
            for (int i = 0; i < 6; i++)
            {
                w.Step(In(InputButtons.Grab, 16), default);
                grabs += CountGrabStarts(w);
            }
            for (int i = 0; i < 6; i++)
            {
                w.Step(In(InputButtons.None, 16), default);
                grabs += CountGrabStarts(w);
            }
            Assert.AreEqual(0, grabs, "던질 때 누른 좌클릭을 떼도 다시 잡지 않음");
        }

        // ---- S + A/D 걷기 ---------------------------------------------------------

        [TestCase(-1)]
        [TestCase(1)]
        public void CrouchWalk_Is75Percent_JumpAndReleaseRestore(int direction)
        {
            var config = Config();
            var w = Open(config, -10f * direction);
            var standard = Open(Config(false), -10f * direction);
            float max = config.Movement.MaxRunSpeed;
            for (int i = 0; i < 20; i++)
            {
                w.Step(In(InputButtons.None, 0, moveX: direction, moveY: -1), default);
                standard.Step(In(InputButtons.None, 0, moveX: direction, moveY: -1), default);
            }
            Assert.IsTrue(w.State.Fighter0.Grounded);
            Assert.AreEqual(max * .75f, w.State.Fighter0.Velocity.X * direction, 1e-3f);
            Assert.AreEqual(max, standard.State.Fighter0.Velocity.X * direction, 1e-3f, "슬라임 조작이 아니면 그대로");
            for (int i = 0; i < 6; i++)
                w.Step(In(InputButtons.None, 0, moveX: direction), default);
            Assert.AreEqual(max, w.State.Fighter0.Velocity.X * direction, 1e-3f, "S를 떼면 최고 속도");
            w.Step(In(InputButtons.Jump, 0, moveX: direction, moveY: -1), default);
            Assert.IsTrue(Has(w, SimEventType.Jump), "S + 점프는 (단방향 발판이 아니면) 점프 그대로");
            Assert.AreEqual(max, w.State.Fighter0.Velocity.X * direction, 1e-3f);
        }

        // ---- 결정론 ---------------------------------------------------------------

        [Test]
        public void SameInputs_SameChecksums_AndSaveRestoreReplays()
        {
            var config = Config();
            var inputs = new InputFrame[400];
            var rng = new RandomInputGenerator(77u, 10);
            for (int i = 0; i < inputs.Length; i++)
            {
                var r = rng.Next();
                var b = r.Buttons;
                if ((b & InputButtons.Attack) != 0) b = (b & ~InputButtons.Attack) | InputButtons.Charge;
                inputs[i] = new InputFrame(r.MoveX, r.MoveY, b, (byte)(1 + i * 5 % 64));
            }
            var a = World(config, -1.6f, -0.6f);
            var b2 = World(config, -1.6f, -0.6f);
            SimState saved = default;
            for (int i = 0; i < inputs.Length; i++)
            {
                if (i == 200) saved = a.State;
                a.Step(inputs[i], inputs[(i * 11) % inputs.Length]);
                b2.Step(inputs[i], inputs[(i * 11) % inputs.Length]);
                Assert.AreEqual(a.ComputeChecksum(), b2.ComputeChecksum(), "tick " + i);
            }
            uint end = a.ComputeChecksum();
            a.State = saved;
            for (int i = 200; i < inputs.Length; i++)
                a.Step(inputs[i], inputs[(i * 11) % inputs.Length]);
            Assert.AreEqual(end, a.ComputeChecksum(), "저장 → 복원 → 다시 진행");
        }

        // ---- 마우스 두 버튼 조합(입력 계층) ----------------------------------------------

        [Test]
        public void Chord_RightPressDuringReady_GrabsOnce_ReleaseDoesNotGrabAgain()
        {
            var config = Config();
            var w = World(config, -6f, 6f);
            var chord = new GripChord();
            InputFrame Poll(bool left, bool right, int aim = 0)
            {
                var buttons = (left ? InputButtons.Grab : 0) | (right ? InputButtons.Charge : 0);
                buttons = chord.Apply(buttons, w.State.Fighter0.Action == ActionState.GripReady);
                return In(buttons, aim);
            }
            int grabs = 0;
            for (int i = 0; i < 10; i++)
                w.Step(Poll(true, false), default);
            Assert.AreEqual(ActionState.GripReady, w.State.Fighter0.Action);
            var chordFrame = Poll(true, true);
            Assert.IsFalse(chordFrame.Held(InputButtons.Grab), "우클릭 순간 좌클릭을 뗀 것으로 보냄");
            Assert.IsFalse(chordFrame.Held(InputButtons.Charge), "박치기로 가지 않음");
            w.Step(chordFrame, default);
            grabs += CountGrabStarts(w);
            Assert.AreEqual(ActionState.Grab, w.State.Fighter0.Action, "자세 중 우클릭 = 앞잡기");
            for (int i = 0; i < 30; i++) { w.Step(Poll(true, true), default); grabs += CountGrabStarts(w); }
            for (int i = 0; i < 4; i++) { w.Step(Poll(true, false), default); grabs += CountGrabStarts(w); }
            for (int i = 0; i < 30; i++) { w.Step(Poll(false, false), default); grabs += CountGrabStarts(w); }
            Assert.AreEqual(1, grabs, "좌클릭을 떼도 다시 잡지 않음");
            Assert.AreNotEqual(ActionState.Charge, w.State.Fighter0.Action);
            Assert.AreNotEqual(ActionState.Lunge, w.State.Fighter0.Action);
            // 다음 좌클릭은 평소대로.
            w.Step(Poll(true, false), default);
            Assert.AreEqual(ActionState.GripReady, w.State.Fighter0.Action);
        }

        [Test]
        public void Chord_RightHoldOutsideReady_IsTheBodyLunge()
        {
            var config = Config();
            var w = World(config, -6f, 6f);
            var chord = new GripChord();
            for (int i = 0; i < 30; i++)
            {
                var buttons = chord.Apply(InputButtons.Charge, w.State.Fighter0.Action == ActionState.GripReady);
                Assert.IsTrue((buttons & InputButtons.Charge) != 0);
                w.Step(In(buttons, 0), default);
            }
            Assert.AreEqual(ActionState.Charge, w.State.Fighter0.Action);
            w.Step(In(chord.Apply(InputButtons.None, false), 0), default);
            Assert.AreEqual(ActionState.Lunge, w.State.Fighter0.Action, "자세 밖 우클릭 홀드 = 박치기");
        }

        // ---- 슬라임 윤곽(표시 전용) -------------------------------------------------------

        sealed class View : System.IDisposable
        {
            public readonly GameObject Root;
            public readonly SlimeBodyView Slime;
            public View()
            {
                Root = new GameObject("SlimeTestFighter");
                var body = new GameObject("Body").AddComponent<SpriteRenderer>();
                var outline = new GameObject("Outline").AddComponent<SpriteRenderer>();
                body.transform.SetParent(Root.transform, false);
                outline.transform.SetParent(Root.transform, false);
                body.drawMode = outline.drawMode = SpriteDrawMode.Sliced;
                body.size = new Vector2(.9f, .9f);
                outline.size = new Vector2(1.02f, 1.02f);
                // 1080p 경기 화면의 1픽셀로 고정(다른 검사가 남긴 카메라에 따라 윤곽 두께가 달라지지 않게).
                Slime = new SlimeBodyView(Root.transform, body, outline, new Vector2(.18f, .18f), .38f) { PixelOverride = SlimeBodyView.FallbackPixel };
            }
            public void Dispose()
            {
                Slime.Dispose();
                Object.DestroyImmediate(Root);
            }
        }

        static Vector3[] Render(View v, in FighterState f, float dt, SimConfig config, InputFrame movement = default,
            Vector2 position = default, Vector2 deform = default)
        {
            var other = new FighterState { Action = ActionState.Idle };
            v.Slime.Render(position, f, other, dt, config, default, default, default, Vector2.zero, movement, 0f,
                deform == default ? Vector2.one : deform, Vector2.zero);
            return v.Slime.Mesh.vertices;
        }

        const int Count = 64;

        static (float minX, float maxX, float minY, float maxY) Bounds(Vector3[] p)
        {
            float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
            for (int i = 0; i < Count; i++)
            {
                minX = Mathf.Min(minX, p[i].x); maxX = Mathf.Max(maxX, p[i].x);
                minY = Mathf.Min(minY, p[i].y); maxY = Mathf.Max(maxY, p[i].y);
            }
            return (minX, maxX, minY, maxY);
        }

        /// <summary>벽면(x = wall)에 붙은 윤곽 점들의 세로 길이.</summary>
        static float ContactSpan(Vector3[] p, float wall)
        {
            float lo = float.MaxValue, hi = float.MinValue;
            for (int i = 0; i < Count; i++)
                if (Mathf.Abs(p[i].x - wall) < .004f) { lo = Mathf.Min(lo, p[i].y); hi = Mathf.Max(hi, p[i].y); }
            return hi >= lo ? hi - lo : 0f;
        }

        /// <summary>윤곽 점의 가로 평균(몸이 어느 쪽으로 몰렸는지).</summary>
        static float MidX(Vector3[] p)
        {
            float sum = 0f;
            for (int i = 0; i < Count; i++) sum += p[i].x;
            return sum / Count;
        }

        [Test]
        public void Slime_WallPress_SquashesOnlyTouchingFace_ClimbKeepsIt_BothSides()
        {
            var config = Config();
            float half = config.HalfBody;
            foreach (int side in new[] { -1, 1 })
            {
                using var v = new View();
                var wall = new FighterState { Action = ActionState.Airborne, WallSide = (sbyte)side, Facing = (sbyte)side };
                var freePoints = Render(v, wall, .5f, config);
                var free = Bounds(freePoints);
                float freeFace = ContactSpan(freePoints, side * half);
                var pressedPoints = Render(v, wall, .12f, config, new InputFrame(side, 0, InputButtons.None));
                var pressed = Bounds(pressedPoints);
                Assert.AreEqual(side * half, side > 0 ? pressed.maxX : pressed.minX, .001f, "벽에 닿은 면은 제자리");
                Assert.AreEqual(side > 0 ? free.minX : free.maxX, side > 0 ? pressed.minX : pressed.maxX, half * .03f, "반대쪽 면은 그대로");
                Assert.Greater(ContactSpan(pressedPoints, side * half), freeFace + half * .04f, "닿은 면이 눌려 벽을 따라 퍼짐");
                Assert.Greater(Mathf.Abs(MidX(pressedPoints) - MidX(freePoints)), half * .03f, "벽 가까운 쪽 몸이 벽으로 눌림");
                wall.Action = ActionState.Climb;
                wall.Velocity = new Vec2(side, 4.4f);
                var climbingPoints = Render(v, wall, .15f, config, new InputFrame(side, 1, InputButtons.None));
                var climbing = Bounds(climbingPoints);
                Assert.AreEqual(side * half, side > 0 ? climbing.maxX : climbing.minX, .001f, "기어오르는 동안 벽에 붙음");
                Assert.Greater(ContactSpan(climbingPoints, side * half), freeFace + half * .04f, "기어오르는 동안 눌린 채");

                // 땅에서 벽 쪽으로 A/D만: 바닥은 그대로, 벽 쪽 면만 눌림.
                v.Slime.Reset();
                var ground = new FighterState { Action = ActionState.Run, Grounded = true, WallSide = (sbyte)side, Facing = (sbyte)side };
                var baselinePoints = Render(v, ground, .5f, config);
                var baseline = Bounds(baselinePoints);
                var cornerPoints = Render(v, ground, .1f, config, new InputFrame(side, 0, InputButtons.None));
                var corner = Bounds(cornerPoints);
                Assert.AreEqual(-half, corner.minY, .001f, "바닥 면은 제자리");
                Assert.AreEqual(side * half, side > 0 ? corner.maxX : corner.minX, .001f, "벽에 닿은 면은 제자리");
                Assert.AreEqual(side > 0 ? baseline.minX : baseline.maxX, side > 0 ? corner.minX : corner.maxX, half * .03f, "반대쪽 면은 그대로");
                Assert.Greater(ContactSpan(cornerPoints, side * half), ContactSpan(baselinePoints, side * half) + half * .03f, "닿은 면만 눌림");
            }
        }

        [Test]
        public void Slime_WallRollDirection_IsOppositeOnLeftAndRight()
        {
            var config = Config();
            float right, left;
            using (var v = new View())
            {
                var wall = new FighterState { Action = ActionState.Climb, WallSide = 1, Velocity = new Vec2(1, 4.4f) };
                for (int i = 0; i < 10; i++) Render(v, wall, 1f / 60f, config, new InputFrame(1, 1, InputButtons.None), new Vector2(0f, i * .07f));
                right = v.Slime.RollAngle;
            }
            using (var v = new View())
            {
                var wall = new FighterState { Action = ActionState.Climb, WallSide = -1, Velocity = new Vec2(-1, 4.4f) };
                for (int i = 0; i < 10; i++) Render(v, wall, 1f / 60f, config, new InputFrame(-1, 1, InputButtons.None), new Vector2(0f, i * .07f));
                left = v.Slime.RollAngle;
            }
            Assert.Greater(Mathf.Abs(right), 1f);
            Assert.Less(right * left, 0f, "왼쪽·오른쪽 벽의 구르는 방향이 반대");
        }

        [Test]
        public void Slime_RollingOnFloor_HeightBarelyBounces_StopRecoversInPlace()
        {
            var config = Config();
            float half = config.HalfBody;
            using var v = new View();
            var run = new FighterState { Action = ActionState.Run, Grounded = true, Facing = 1, Velocity = new Vec2(11f, 0f) };
            var neutral = Bounds(Render(v, run, .5f, config));
            float neutralHeight = neutral.maxY - neutral.minY;
            float minTop = float.MaxValue, maxTop = float.MinValue;
            Vector2 p = Vector2.zero;
            for (int i = 0; i < 60; i++)
            {
                p.x += 11f / 60f;
                var b = Bounds(Render(v, run, 1f / 60f, config, new InputFrame(1, 0, InputButtons.None), p));
                Assert.AreEqual(-half, b.minY, .001f, "구르는 동안 바닥에 붙음");
                minTop = Mathf.Min(minTop, b.maxY); maxTop = Mathf.Max(maxTop, b.maxY);
            }
            Assert.Less(maxTop - minTop, half * .12f, "모서리에서 높이가 크게 튀지 않음");
            Assert.Less(maxTop, -half + neutralHeight + half * .08f);
            // 멈추면 같은 자리에서 정사각으로 돌아온다(그림 중심이 옆으로 미끄러지지 않음).
            var idle = run;
            idle.Action = ActionState.Idle;
            idle.Velocity = Vec2.Zero;
            for (int i = 0; i < 90; i++)
                Render(v, idle, 1f / 60f, config, default, p);
            var settled = Bounds(v.Slime.Mesh.vertices);
            Assert.AreEqual(0f, (settled.minX + settled.maxX) * .5f, half * .02f, "제자리에서 회복");
            Assert.AreEqual(neutral.maxX - neutral.minX, settled.maxX - settled.minX, half * .02f);
            float roll = v.Slime.RollAngle;
            Assert.AreEqual(0f, roll - Mathf.Round(roll / 90f) * 90f, .5f, "가까운 면으로 섬");
        }

        static bool InsideInner(Vector3[] p, Vector2 q)
        {
            bool inside = false;
            int start = SlimeBodyView.InnerRingStart, n = SlimeBodyView.ContourCount;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                Vector2 a = p[start + i], b = p[start + j];
                if ((a.y > q.y) != (b.y > q.y) && q.x < (b.x - a.x) * (q.y - a.y) / (b.y - a.y) + a.x)
                    inside = !inside;
            }
            return inside;
        }

        [Test]
        public void Slime_EyesStayInsideBody_WhenPressedStretchedOrAiming()
        {
            var config = Config();
            var states = new[]
            {
                (new FighterState { Action = ActionState.Run, Grounded = true, Facing = 1, WallSide = 1 }, new InputFrame(1, 0, InputButtons.None)),
                (new FighterState { Action = ActionState.Airborne, Facing = -1, WallSide = -1 }, new InputFrame(-1, 0, InputButtons.None)),
                (new FighterState { Action = ActionState.GripReady, Grounded = true, Facing = 1, AttackDir = new Vec2(1, 0) }, default(InputFrame)),
                (new FighterState { Action = ActionState.GripReady, Grounded = true, Facing = -1, AttackDir = new Vec2(-.707f, .707f) }, default(InputFrame)),
                (new FighterState { Action = ActionState.GripReady, Facing = 1, AttackDir = new Vec2(0, -1) }, default(InputFrame)),
                (new FighterState { Action = ActionState.Grab, ActionTick = 4, Grounded = true, Facing = 1, AttackDir = new Vec2(0, 1) }, default(InputFrame)),
                // 커서를 따라가는 눈(왼쪽 아래 끝까지)도 몸 안.
                (new FighterState { Action = ActionState.Idle, Grounded = true, Facing = 1 }, new InputFrame(0, 0, InputButtons.None, AimDirections.Encode(40))),
                (new FighterState { Action = ActionState.Run, Grounded = true, Facing = 1, WallSide = 1 }, new InputFrame(1, 0, InputButtons.None, AimDirections.Encode(8))),
            };
            foreach (var (state, input) in states)
            {
                using var v = new View();
                Vector3[] p = null;
                for (int i = 0; i < 40; i++) p = Render(v, state, 1f / 60f, config, input);
                for (int k = 0; k < SlimeBodyView.EyeVertexCount; k++)
                    Assert.IsTrue(InsideInner(p, p[SlimeBodyView.EyeVertexStart + k]), $"{state.Action} 벽 {state.WallSide} 조준 ({state.AttackDir.X:F1},{state.AttackDir.Y:F1}): 눈이 몸 안");
            }
        }

        [Test]
        public void Slime_ReadyStance_OpensTwoShouldersTowardAim()
        {
            var config = Config();
            float half = config.HalfBody;
            using var v = new View();
            var idle = new FighterState { Action = ActionState.Idle, Grounded = true, Facing = 1 };
            var plain = Bounds(Render(v, idle, .5f, config));
            var ready = idle;
            ready.Action = ActionState.GripReady;
            ready.AttackDir = new Vec2(1, 0);
            Vector3[] p = null;
            for (int i = 0; i < 40; i++) p = Render(v, ready, 1f / 60f, config);
            float rimAt(float y)
            {
                float best = float.MinValue;
                for (int i = 0; i < Count; i++) if (Mathf.Abs(p[i].y - y) < half * .2f) best = Mathf.Max(best, p[i].x);
                return best;
            }
            var b = Bounds(p);
            float mid = (b.minY + b.maxY) * .5f;
            Assert.Greater(b.maxX, plain.maxX + half * .1f, "조준 쪽으로 몸을 내밂");
            Assert.Greater(rimAt(b.maxY - half * .25f), rimAt(mid) + half * .04f, "위 어깨가 가운데보다 더 나옴(벌린 두 팔)");
            Assert.Greater(rimAt(b.minY + half * .25f), rimAt(mid) + half * .04f, "아래 어깨도");
        }

        [Test]
        public void Slime_LandingAndCrouch_KeepBottomPlanted_RootNeverMoves()
        {
            var config = Config();
            float half = config.HalfBody;
            using var v = new View();
            var idle = new FighterState { Action = ActionState.Idle, Grounded = true, Facing = 1 };
            var neutral = Render(v, idle, .5f, config);
            float top = Bounds(neutral).maxY;
            var crouch = Bounds(Render(v, idle, .1f, config, new InputFrame(0, -1, InputButtons.None)));
            Assert.Less(crouch.maxY, top - half * .1f, "S를 누르면 낮아짐");
            Assert.AreEqual(-half, crouch.minY, .001f, "바닥은 제자리");
            Render(v, idle, .5f, config);
            v.Slime.OnMovementEvent(new SimEvent { Type = SimEventType.Land, Strength = 24f });
            var landed = Bounds(Render(v, idle, .016f, config));
            Assert.Less(landed.maxY, top - half * .1f, "착지하면 눌림");
            Assert.AreEqual(-half, landed.minY, .001f);
            Assert.AreEqual(Vector3.zero, v.Slime.Root.transform.localPosition, "찌그러짐은 그림 윤곽만(위치 그대로)");
        }

        [TestCase(1)]
        [TestCase(-1)]
        public void Slime_FragmentThrowsLoadAndExtendInTheAimDirection(int side)
        {
            var config = Config();
            using var v = new View();
            var idle = new FighterState { Action = ActionState.Idle, Grounded = true, Facing = 1 };
            var look = SlimeLook.Plain;
            look.Carry = Vector2.right;
            v.Slime.Render(Vector2.zero, idle, default, .1f, config, default, default, default,
                Vector2.zero, default, 0f, Vector2.one, Vector2.zero, look);
            var held = v.Slime.Mesh.vertices;
            look.FragmentPull = Vector2.right * side;
            v.Slime.Render(Vector2.zero, idle, default, .1f, config, default, default, default,
                Vector2.zero, default, 0f, Vector2.one, Vector2.zero, look);
            var loaded = v.Slime.Mesh.vertices;
            Assert.Less(Bounds(loaded).maxY, Bounds(held).maxY - config.HalfBody * .1f);
            Assert.Less((MidX(loaded) - MidX(held)) * side, -config.HalfBody * .10f);

            v.Slime.OnMovementEvent(new SimEvent { Type = SimEventType.FragmentThrow, Direction = new Vec2(side * 30f, 0f) });
            var released = Render(v, idle, 1f / 60f, config);
            Assert.Greater((MidX(released) - MidX(loaded)) * side, .25f * config.HalfBody);
            Assert.AreEqual(-config.HalfBody, Bounds(released).minY, .001f);
            for (int i = 0; i < 30; i++) Render(v, idle, 1f / 60f, config);
            Assert.AreEqual(0f, MidX(v.Slime.Mesh.vertices), .005f);
        }

        static Vector2 EyeCenter(Vector3[] p) =>
            ((Vector2)p[SlimeBodyView.EyeVertexStart] + (Vector2)p[SlimeBodyView.EyeVertexStart + SlimeBodyView.EyeVertexCount / 2]) * .5f;

        /// <summary>
        /// 달리며 구를 때·벽을 기어오를 때 눈이 툭툭 튀지 않는다(2026-11-27 사용자 피드백 "이동하면서 눈이 부자연스럽게 떨림").
        /// 눈 두 개 각각의 몸 중심 기준 프레임 간 가속(2차 차분) 최댓값을 잰다. 매끄러운 움직임은 작고, 매 프레임 윤곽에 밀려 들어가면 크다.
        /// </summary>
        [Test]
        public void Slime_EyesDoNotJitter_WhileRollingOrClimbing()
        {
            var config = Config();
            float half = config.HalfBody;
            float Measure(FighterState f, InputFrame input, Vector2 velocity)
            {
                using var v = new View();
                var history = new System.Collections.Generic.List<Vector3[]>();
                Vector2 position = Vector2.zero;
                for (int i = 0; i < 150; i++)
                {
                    position += velocity / 60f;
                    var p = Render(v, f, 1f / 60f, config, input, position);
                    if (i >= 30) history.Add(p);
                }
                float worst = 0f;
                foreach (int eye in new[] { 0, SlimeBodyView.EyeVertexCount / 2 })
                    for (int i = 1; i + 1 < history.Count; i++)
                    {
                        // 몸 중심(부채꼴 중심 정점) 기준 눈 위치: 몸과 함께 움직이는 건 떨림이 아니다.
                        Vector2 Rel(Vector3[] q) => (Vector2)q[SlimeBodyView.EyeVertexStart + eye] - (Vector2)q[SlimeBodyView.EyeVertexStart - 1];
                        Vector2 a = Rel(history[i - 1]), b = Rel(history[i]), c = Rel(history[i + 1]);
                        worst = Mathf.Max(worst, (a - 2f * b + c).magnitude);
                    }
                return worst;
            }
            var run = new FighterState { Action = ActionState.Run, Grounded = true, Facing = 1, Velocity = new Vec2(11f, 0f) };
            float rolling = Measure(run, new InputFrame(1, 0, InputButtons.None, AimDirections.Encode(0)), new Vector2(11f, 0f));
            float rollingLookBack = Measure(run, new InputFrame(1, 0, InputButtons.None, AimDirections.Encode(40)), new Vector2(11f, 0f));
            var climb = new FighterState { Action = ActionState.Climb, WallSide = 1, Facing = 1, Velocity = new Vec2(1f, 4.4f) };
            float climbing = Measure(climb, new InputFrame(1, 1, InputButtons.None, AimDirections.Encode(16)), new Vector2(0f, 4.4f));
            Debug.Log($"[EyeJitter] rolling {rolling / half:F4} lookBack {rollingLookBack / half:F4} climbing {climbing / half:F4} (몸 반폭 비율)");
            Assert.Less(rolling, half * .02f, "달리며 구를 때 눈이 튀지 않음");
            Assert.Less(rollingLookBack, half * .02f, "뒤를 보며 구를 때도");
            Assert.Less(climbing, half * .02f, "벽을 기어오를 때도");
        }

        [Test]
        public void Slime_EyesFollowCursor_BodyStaysUpright_DazedIgnoresIt()
        {
            var config = Config();
            float half = config.HalfBody;
            var idle = new FighterState { Action = ActionState.Idle, Grounded = true, Facing = 1 };
            Vector3[] Look(in FighterState f, int aim)
            {
                using var v = new View();
                Vector3[] p = null;
                for (int i = 0; i < 40; i++) p = Render(v, f, 1f / 60f, config, new InputFrame(0, 0, InputButtons.None, AimDirections.Encode(aim)));
                return p;
            }
            var up = Look(idle, 16);
            var down = Look(idle, 48);
            var left = Look(idle, 32);
            var right = Look(idle, 0);
            Assert.Greater(EyeCenter(up).y, EyeCenter(down).y + half * .2f, "커서가 위면 눈이 위로");
            Assert.Greater(EyeCenter(right).x, EyeCenter(left).x + half * .2f, "커서 쪽으로 눈이 옆으로");
            // 몸 윤곽은 커서와 무관(서 있을 때 기울지 않는다).
            for (int i = 0; i < Count; i++)
                Assert.AreEqual((Vector2)up[i], (Vector2)down[i], "가만히 서 있으면 커서가 몸을 기울이지 않음");
            // 맞아 날아가는 동안은 커서를 보지 않는다.
            var stunned = idle;
            stunned.Action = ActionState.Hitstun;
            stunned.StunTicks = 20;
            Assert.AreEqual(EyeCenter(Look(stunned, 16)).y, EyeCenter(Look(stunned, 48)).y, 1e-4f, "비틀거릴 때는 커서와 무관");
        }

        /// <summary>
        /// 연습 상대 진화(2026-12-02): 아래부터 RiseColor로 물든 영역은 수평 경계 아래만 덮고 경계 위 띠는 투명으로 옅어진다.
        /// 다 물들면 몸 윤곽 꼭대기까지 덮는다. 눈을 숨기면 찡그린 눈까지 투명하다.
        /// </summary>
        [Test]
        public void Slime_Rise_FillsFromBottom_AndEyeHideHidesHurtEyes()
        {
            var config = Config();
            using var v = new View();
            var idle = new FighterState { Action = ActionState.Idle, Grounded = true, Facing = 1 };
            var style = SlimeLook.Plain;
            style.Rise = .5f;
            style.RiseColor = Color.red;
            style.EyeHide = 1f;
            style.Hurt = true;
            v.Slime.Render(Vector2.zero, idle, default, .5f, config, Color.white, Color.black, Color.black, Vector2.zero, default, 0f, Vector2.one, Vector2.zero, style);
            var p = v.Slime.Mesh.vertices;
            var c = v.Slime.Mesh.colors;
            float low = float.MaxValue, high = float.MinValue;
            for (int i = 0; i < Count; i++)
            {
                low = Mathf.Min(low, p[SlimeBodyView.InnerRingStart + i].y);
                high = Mathf.Max(high, p[SlimeBodyView.InnerRingStart + i].y);
            }
            int half = SlimeBodyView.RiseVertexCount / 2;
            float solidTop = float.MinValue, bandTop = float.MinValue;
            for (int i = 0; i < half; i++)
            {
                solidTop = Mathf.Max(solidTop, p[SlimeBodyView.RiseVertexStart + i].y);
                bandTop = Mathf.Max(bandTop, p[SlimeBodyView.RiseVertexStart + half + i].y);
                Assert.AreEqual(1f, c[SlimeBodyView.RiseVertexStart + i].a, "아래 물든 부분은 불투명");
                Assert.AreEqual(Color.red.r, c[SlimeBodyView.RiseVertexStart + i].r, 1e-4f);
            }
            Assert.Greater(solidTop, low + (high - low) * .2f, "절반쯤 물들면 아래쪽이 덮인다");
            Assert.Less(solidTop, high - (high - low) * .2f, "위쪽은 아직 바탕색");
            Assert.Greater(bandTop, solidTop, "경계 위로 옅어지는 띠");
            for (int k = 0; k < SlimeBodyView.EyeVertexCount; k++)
                Assert.AreEqual(0f, c[SlimeBodyView.EyeVertexStart + k].a, "눈을 숨기면 찡그린 눈도 보이지 않는다");

            style.Rise = 1f;
            style.EyeHide = 0f;
            v.Slime.Render(Vector2.zero, idle, default, 0f, config, Color.white, Color.black, Color.black, Vector2.zero, default, 0f, Vector2.one, Vector2.zero, style);
            p = v.Slime.Mesh.vertices;
            c = v.Slime.Mesh.colors;
            solidTop = high = float.MinValue;
            for (int i = 0; i < Count; i++) high = Mathf.Max(high, p[SlimeBodyView.InnerRingStart + i].y);
            for (int i = 0; i < half; i++) solidTop = Mathf.Max(solidTop, p[SlimeBodyView.RiseVertexStart + i].y);
            Assert.AreEqual(high, solidTop, 1e-4f, "다 물들면 꼭대기까지");
            Assert.AreEqual(1f, c[SlimeBodyView.EyeVertexStart].a, "눈을 보이면 다시 그린다");
        }

        [Test]
        public void Slime_PixelWorldSize_FollowsCameraZoom()
        {
            Assert.AreEqual(.01f, SlimeBodyView.PixelWorldSize(5f, 1000, 1f), 1e-6f);
            Assert.AreEqual(.005f, SlimeBodyView.PixelWorldSize(2.5f, 1000, 1f), 1e-6f, "가까이 가면 번짐 폭도 그만큼 줄어 늘 1픽셀");
            Assert.AreEqual(.005f, SlimeBodyView.PixelWorldSize(5f, 1000, 2f), 1e-6f, "몸을 키운 배율 반영");
            Assert.AreEqual(SlimeBodyView.FallbackPixel, SlimeBodyView.PixelWorldSize(5f, 0, 1f));
        }

        [Test]
        public void Slime_Edges_AreFeathered_InkMeetsBodyThroughOnePixel()
        {
            var config = Config();
            using var v = new View();
            var idle = new FighterState { Action = ActionState.Idle, Grounded = true, Facing = 1 };
            var style = SlimeLook.Plain;
            v.Slime.Render(Vector2.zero, idle, default, .5f, config, Color.white, Color.black, Color.black, Vector2.zero, default, 0f, Vector2.one, Vector2.zero, style);
            var p = v.Slime.Mesh.vertices;
            var c = v.Slime.Mesh.colors;
            for (int i = 0; i < Count; i++)
            {
                Assert.AreEqual(0f, c[SlimeBodyView.FeatherRingStart + i].a, "바깥 번짐 고리는 투명");
                Assert.IsTrue(InsideInner(p, Vector2.zero), "중심은 몸 안");
                float inkToBody = Vector2.Distance(p[SlimeBodyView.ContourCount + i], p[SlimeBodyView.InnerRingStart + i]);
                Assert.Greater(inkToBody, 0f, "잉크와 몸 색 사이에 번짐 띠");
                Assert.Less(inkToBody, config.HalfBody * .21f);
            }
        }

        [Test]
        public void Slime_FlatBody_NoShadeOrGloss_MenuTintRepaintsAtOnce()
        {
            var config = Config();
            using var v = new View();
            var idle = new FighterState { Action = ActionState.Idle, Grounded = true, Facing = 1 };
            v.Slime.Render(Vector2.zero, idle, default, .5f, config, Color.white, Color.black, Color.black, Vector2.zero, default, 0f, Vector2.one, Vector2.zero, SlimeLook.Plain);
            var c = v.Slime.Mesh.colors;
            for (int i = 0; i < Count; i++)
                Assert.AreEqual(Color.white, c[SlimeBodyView.InnerRingStart + i], "몸은 단색(그늘 띠·광택 없음, 기존 캐릭터와 같음)");
            // 2026-12-02: 연습 상대가 아래부터 물드는 두 영역이 뒤에 붙었다. 쓰지 않을 때는 투명하게 접혀 몸 색을 바꾸지 않는다.
            Assert.AreEqual(SlimeBodyView.EyeVertexStart + SlimeBodyView.EyeVertexCount + 2 * (SlimeBodyView.EyeVertexCount / 2 - 1)
                + SlimeBodyView.RiseVertexCount, c.Length, "정점은 윤곽 고리·중심·눈·눈 번짐·물듦 영역뿐");
            for (int i = 0; i < SlimeBodyView.RiseVertexCount; i++)
                Assert.AreEqual(0f, c[SlimeBodyView.RiseVertexStart + i].a, "물들지 않으면 물듦 영역은 투명");
            // 코드 참가 미리보기: 그린 뒤에 정한 색이 같은 프레임에 몸에 보인다(윤곽·외곽선은 그대로).
            var before = v.Slime.Mesh.vertices;
            v.Slime.SetFill(Color.red);
            c = v.Slime.Mesh.colors;
            for (int i = 0; i < Count; i++)
            {
                Assert.AreEqual(Color.red, c[SlimeBodyView.InnerRingStart + i]);
                Assert.AreEqual(Color.black, c[i], "외곽선 색은 그대로");
            }
            CollectionAssert.AreEqual(before, v.Slime.Mesh.vertices, "윤곽은 그대로");
        }

        /// <summary>
        /// 붙잡을 때 이음면 위·아래(잡은 쪽 어깨 끝)에 점 두 개가 보이던 문제(2026-11-27 사용자 피드백): 윤곽이 한 점에서 되돌아 접히고
        /// 가는 어깨 끝에서 잉크·몸 색 고리가 바깥 윤곽 밖으로 넘어갔다. 잡은 쪽·잡힌 쪽, 옆·위 방향 모두 접힘 없이 안쪽 고리가 윤곽 안.
        /// </summary>
        [Test]
        public void Slime_HoldingSeam_NoFoldNoInkOrBodyOutside()
        {
            var config = Config();
            foreach (var reach in new[] { new Vector2(1, 0), new Vector2(0, 1), new Vector2(-1, 0) })
                foreach (bool holder in new[] { true, false })
                {
                    using var v = new View();
                    var me = new FighterState { Action = holder ? ActionState.Holding : ActionState.Held, Grounded = holder && reach.y <= 0, Facing = 1, AttackDir = new Vec2(reach.x, reach.y) };
                    var other = new FighterState { Action = holder ? ActionState.Held : ActionState.Holding };
                    Vector2 delta = (holder ? reach : -reach) * config.HalfBody * 2f * .86f;
                    for (int i = 0; i < 40; i++)
                        v.Slime.Render(Vector2.zero, me, other, 1f / 60f, config, Color.white, Color.black, Color.black, delta, default, 0f, Vector2.one, Vector2.zero, SlimeLook.Plain);
                    var p = v.Slime.Mesh.vertices;
                    string label = $"{(holder ? "잡은 쪽" : "잡힌 쪽")} {reach}";
                    for (int i = 0; i < Count; i++)
                    {
                        Vector2 a = p[(i + Count - 1) % Count], b = p[i], c = p[(i + 1) % Count];
                        Assert.GreaterOrEqual(Vector2.Dot(b - a, c - b), 0f, $"{label}: 윤곽이 {i}에서 되돌아 접힘");
                        for (int ring = 1; ring <= 2; ring++)
                        {
                            Vector2 q = p[ring * Count + i];
                            bool inside = false;
                            for (int k = 0, j = Count - 1; k < Count; j = k++)
                            {
                                Vector2 e0 = p[k], e1 = p[j];
                                if ((e0.y > q.y) != (e1.y > q.y) && q.x < (e1.x - e0.x) * (q.y - e0.y) / (e1.y - e0.y) + e0.x) inside = !inside;
                            }
                            Assert.IsTrue(inside, $"{label}: {(ring == 1 ? "잉크" : "몸 색")} 고리 {i}가 외곽선 밖");
                        }
                    }
                }
        }

        [Test]
        public void Slime_BothPlayers_HaveRoundEyes_AndMenuTintReachesSlime()
        {
            var palette = ScriptableObject.CreateInstance<PaletteAsset>();
            var shapes = ScriptableObject.CreateInstance<ShapeLibrary>();
            var config = Config();
            var floor = new ArenaDef("SlimeEyes", new[] { new ArenaBox(TerrainKind.Solid, -40f, -40f, 40f, -39f) }, Vec2.Zero, Vec2.Zero);
            var root = new GameObject("SlimeEyesTest");
            try
            {
                for (int player = 0; player < 2; player++)
                {
                    var view = new GameObject("P" + player).AddComponent<FighterView>();
                    view.transform.SetParent(root.transform, false);
                    view.Setup(player, palette, shapes);
                    view.SetSlime(true);
                    var idle = new FighterState { Action = ActionState.Idle, Grounded = true, Facing = 1, Health = 100 };
                    view.Render(idle, idle, 1f, .5f, floor, config);
                    view.RenderSlime(idle, default, .5f, config, Vector2.zero, default);
                    var mesh = view.GetComponentInChildren<MeshFilter>(true).sharedMesh;
                    var p = mesh.vertices;
                    float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
                    for (int k = 1; k < SlimeBodyView.EyeVertexCount / 2; k++)
                    {
                        var q = p[SlimeBodyView.EyeVertexStart + k];
                        minX = Mathf.Min(minX, q.x); maxX = Mathf.Max(maxX, q.x); minY = Mathf.Min(minY, q.y); maxY = Mathf.Max(maxY, q.y);
                    }
                    Assert.AreEqual(maxX - minX, maxY - minY, (maxX - minX) * .05f, $"P{player + 1} 눈은 둥근 점");
                    // 기존 눈 크기(몸 폭 0.9 기준)를 이 설정의 몸 크기 비율로 옮긴다.
                    Assert.AreEqual(FighterView.SlimeEyeSize.x * config.HalfBody * 2f / .9f, maxX - minX, .01f, $"P{player + 1} 눈 크기는 P1 기존 눈과 같은 비율");
                    // 코드 참가 미리보기(FrontendView): 슬라임을 그린 뒤 색을 정해도 슬라임 몸에 바로 칠해진다.
                    view.SetMenuTint(Color.green);
                    Assert.AreEqual(Color.green, mesh.colors[SlimeBodyView.InnerRingStart], $"P{player + 1} 미리보기 색");
                }
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(palette);
                Object.DestroyImmediate(shapes);
            }
        }
    }
}
