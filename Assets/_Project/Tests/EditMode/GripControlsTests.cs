using Knockbox.Game;
using Knockbox.Simulation;
using NUnit.Framework;

namespace Knockbox.Tests.EditMode
{
    /// <summary>
    /// 리워크 2단계 조작(Combat.Grip, 2026-11-23): 좌클릭(Grab 비트) = 잡기 자세 → 떼면 한 걸음 잡기, 자세 중 박치기 받아내 붙잡기,
    /// 붙잡은 뒤 새 좌클릭 = 조준 쪽 던지기. 우클릭(Charge 비트) = 차징 박치기. 주먹 없음. 꺼진 설정의 체크섬은 그대로.
    /// 기본 배치: Brawl 맵 바닥, P1(-2)이 오른쪽 P2를 겨눈다.
    /// </summary>
    public class GripControlsTests
    {
        static SimConfig Config(bool grip = true) =>
            new SimConfig(MovementParams.Default, BrawlParams.Match(MatchParams.Default),
                BrawlParams.Combat(CombatParams.Default, combinedAttackInput: !grip, revisedBalance: true, grip: grip), RuleSet.Brawl);

        static ArenaDef arena;
        static ArenaDef Arena => arena ??= ArenaFiles.LoadByName(MatchRunner.BrawlArenaName);

        static SimWorld World(SimConfig config, float x0 = -2f, float x1 = -0.9f)
        {
            float y = Arena.SpawnFoot0.Y + config.HalfBody;
            return TestWorlds.CreateAt(new Vec2(x0, y), new Vec2(x1, y), config, Arena);
        }

        static InputFrame In(InputButtons buttons, int aimIndex, int moveX = 0) => new InputFrame(moveX, 0, buttons, AimDirections.Encode(aimIndex));

        [Test]
        public void Disabled_KeepsEveryExistingConfigChecksum()
        {
            var plain = BrawlParams.Combat(CombatParams.Default, combinedAttackInput: true, revisedBalance: true);
            var withDefaultGrip = plain;
            withDefaultGrip.Grip = default;
            Assert.AreEqual(
                new SimConfig(MovementParams.Default, MatchParams.Default, plain, RuleSet.Brawl).ComputeChecksum(),
                new SimConfig(MovementParams.Default, MatchParams.Default, withDefaultGrip, RuleSet.Brawl).ComputeChecksum());
            Assert.AreNotEqual(Config(false).ComputeChecksum(), Config(true).ComputeChecksum(), "켜면 설정이 달라 기록·접속이 섞이지 않음");
        }

        [Test]
        public void LeftHold_EntersReadyStance_WalksSlowly_FollowsCursor()
        {
            var config = Config();
            var w = World(config, -4f, 3f);
            w.Step(In(InputButtons.Grab, 0), default);
            Assert.AreEqual(ActionState.GripReady, w.State.Fighter0.Action);
            for (int i = 0; i < 40; i++)
                w.Step(In(InputButtons.Grab, 32, moveX: 1), default);
            var f = w.State.Fighter0;
            Assert.AreEqual(ActionState.GripReady, f.Action, "누르고 있는 동안 자세 유지");
            Assert.AreEqual(-1, f.Facing, "바라보는 쪽은 조준(왼쪽)");
            Assert.Greater(f.Velocity.X, 0f, "이동키로 오른쪽으로 뒷걸음질");
            Assert.LessOrEqual(f.Velocity.X, config.Combat.Grip.ReadyMoveSpeed + 1e-3f, "자세 중에는 느리게");
            Assert.Less(f.AttackDir.X, -0.9f, "손 방향 = 커서");
        }

        [Test]
        public void Release_StepsInAndGrabs_ThenNewLeftClickThrowsTowardAim()
        {
            var config = Config();
            var w = World(config, -2.2f, -0.9f);
            w.Step(In(InputButtons.Grab, 0), default);
            w.Step(In(InputButtons.Grab, 0), default);
            w.Step(In(InputButtons.None, 0), default);
            Assert.AreEqual(ActionState.Grab, w.State.Fighter0.Action, "떼면 잡기");
            Assert.Greater(w.State.Fighter0.Velocity.X, 0f, "조준 쪽으로 한 걸음");
            for (int i = 0; i < 20 && w.State.Fighter0.Action != ActionState.Holding; i++)
                w.Step(In(InputButtons.None, 0), default);
            Assert.AreEqual(ActionState.Holding, w.State.Fighter0.Action);
            Assert.AreEqual(ActionState.Held, w.State.Fighter1.Action);
            // Attack(키보드 F)은 리워크 조작에서 아무것도 하지 않는다.
            w.Step(In(InputButtons.Attack, 8), default);
            Assert.AreEqual(ActionState.Holding, w.State.Fighter0.Action);
            w.Step(In(InputButtons.Grab, 8), default);
            Assert.AreEqual(ActionState.Thrown, w.State.Fighter1.Action, "새 좌클릭으로 던짐");
            var dir = SimMath.Normalize(w.State.Fighter1.Velocity);
            var aim = AimDirections.Direction(8);
            Assert.AreEqual(aim.X, dir.X, 0.05f);
            Assert.AreEqual(aim.Y, dir.Y, 0.05f);
        }

        [Test]
        public void ReadyStance_CatchesLungeAndHolds_ThrowNeedsANewClick()
        {
            var config = Config();
            var w = World(config, -2f, -0.7f);
            var s = w.State;
            s.Fighter0.RestartAction(ActionState.GripReady);
            s.Fighter0.ActionTick = config.Combat.Grip.ReadyStartupTicks;
            s.Fighter0.AttackDir = new Vec2(1f, 0f);
            s.Fighter1.Facing = -1;
            s.Fighter1.RestartAction(ActionState.Lunge);
            s.Fighter1.Velocity = new Vec2(-30f, 0f);
            s.Fighter0.PrevButtons = InputButtons.Grab;
            w.State = s;
            w.Step(In(InputButtons.Grab, 0), default);
            bool caught = false;
            for (int e = 0; e < w.Events.Count; e++)
                caught |= w.Events[e].Type == SimEventType.LungeCaught;
            Assert.IsTrue(caught, "자세 중 박치기를 받아냄");
            Assert.AreEqual(ActionState.Holding, w.State.Fighter0.Action, "바로 던지지 않고 붙잡음");
            Assert.AreEqual(ActionState.Held, w.State.Fighter1.Action);
            Assert.AreEqual(config.Combat.MaxHealth, w.State.Fighter0.Health, "같은 틱 박치기 타격 무효");
            for (int i = 0; i < config.Combat.Body.CatchHitstop + 4; i++)
                w.Step(In(InputButtons.Grab, 0), default);
            Assert.AreEqual(ActionState.Holding, w.State.Fighter0.Action, "누르고 있던 좌클릭은 던지기가 아님");
            w.Step(In(InputButtons.None, 0), default);
            w.Step(In(InputButtons.Grab, 0), default);
            Assert.AreEqual(ActionState.Thrown, w.State.Fighter1.Action);
        }

        [Test]
        public void RightClick_ChargesAndLunges_NoPunch()
        {
            var config = Config();
            var w = World(config, -4f, 4f);
            int hold = config.Combat.Body.TapHoldTicks + config.Combat.Body.MinLungeChargeTicks + 2;
            for (int i = 0; i < hold; i++)
                w.Step(In(InputButtons.Charge, 0), default);
            Assert.AreEqual(ActionState.Charge, w.State.Fighter0.Action);
            w.Step(In(InputButtons.None, 0), default);
            Assert.AreEqual(ActionState.Lunge, w.State.Fighter0.Action);

            var quiet = World(config, -4f, 4f);
            for (int i = 0; i < 10; i++)
                quiet.Step(In(i == 0 ? InputButtons.Attack : InputButtons.None, 0), default);
            Assert.AreNotEqual(ActionState.Attack, quiet.State.Fighter0.Action, "주먹 없음");
            Assert.AreNotEqual(ActionState.Charge, quiet.State.Fighter0.Action);
        }

        [TestCase(10, 0f)]
        [TestCase(20, 30f)]
        [TestCase(34, 35f)]
        [TestCase(52, 41f)]
        public void RightClickStages_CancelOrLaunchAtTheStageSpeed(int holdTicks, float expectedSpeed)
        {
            // 2026-11-24 박치기 단계: 14틱 전 취소, 14~25 1단(30), 26~45 2단(35), 46~ 3단(41).
            var config = Config();
            var w = World(config, -6f, 6f);
            for (int i = 0; i < holdTicks; i++)
                w.Step(In(InputButtons.Charge, 0), default);
            w.Step(In(InputButtons.None, 0), default);
            var f = w.State.Fighter0;
            if (expectedSpeed == 0f)
            {
                Assert.AreNotEqual(ActionState.Lunge, f.Action, "짧게 떼면 취소");
                return;
            }
            Assert.AreEqual(ActionState.Lunge, f.Action);
            bool started = false;
            for (int e = 0; e < w.Events.Count; e++)
                if (w.Events[e].Type == SimEventType.LungeStart) { started = true; Assert.AreEqual(expectedSpeed, w.Events[e].Strength, 1e-3f); }
            Assert.IsTrue(started);
        }

        [Test]
        public void HoldingPastTheLimit_LaunchesStageThree()
        {
            var config = Config();
            var w = World(config, -6f, 6f);
            for (int i = 0; i < config.Combat.Grip.AutoReleaseTicks + 2 && w.State.Fighter0.Action != ActionState.Lunge; i++)
                w.Step(In(InputButtons.Charge, 0), default);
            Assert.AreEqual(ActionState.Lunge, w.State.Fighter0.Action, "최대 유지 뒤 자동 출발");
        }

        [Test]
        public void SameInputs_SameChecksums_AndSaveRestoreReplays()
        {
            var config = Config();
            var inputs = new InputFrame[300];
            var rng = new RandomInputGenerator(91u, 12);
            for (int i = 0; i < inputs.Length; i++)
            {
                var r = rng.Next();
                // 무작위 생성기는 Charge 비트를 만들지 않으므로 Attack을 우클릭(Charge)으로 옮긴다.
                var b = r.Buttons;
                if ((b & InputButtons.Attack) != 0) b = (b & ~InputButtons.Attack) | InputButtons.Charge;
                inputs[i] = new InputFrame(r.MoveX, r.MoveY, b, (byte)(1 + i * 7 % 64));
            }
            var a = World(config, -3f, 3f);
            var b2 = World(config, -3f, 3f);
            SimState saved = default;
            for (int i = 0; i < inputs.Length; i++)
            {
                if (i == 150) saved = a.State;
                a.Step(inputs[i], inputs[(i * 13) % inputs.Length]);
                b2.Step(inputs[i], inputs[(i * 13) % inputs.Length]);
                Assert.AreEqual(a.ComputeChecksum(), b2.ComputeChecksum(), "tick " + i);
            }
            uint end = a.ComputeChecksum();
            a.State = saved;
            for (int i = 150; i < inputs.Length; i++)
                a.Step(inputs[i], inputs[(i * 13) % inputs.Length]);
            Assert.AreEqual(end, a.ComputeChecksum(), "저장 → 복원 → 다시 진행");
        }
    }
}
