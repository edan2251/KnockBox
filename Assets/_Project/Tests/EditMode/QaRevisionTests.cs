using Knockbox.Game;
using Knockbox.Simulation;
using NUnit.Framework;

namespace Knockbox.Tests.EditMode
{
    /// <summary>
    /// 0.3.0 QA 반영(2026-12-09 사용자 결정, 잡기 수정 위에서만 켠다):
    /// 누를 때 잡기(자세 ReadyStartupTicks째 한 번 판정), 타이밍 받아내기(자세 자동 받아내기 없음, 떼서 잡기 뗀 틱 0 ~ 판정 끝),
    /// 싹쓸이 판정 구간(반경이 판정 구간 동안 몸 끝까지 줄어듦), 돌진 잡기 안 A(경로의 첫 대상만, 그 자리에서 멈춤),
    /// 던져진 경직 18과 조작 회복 뒤 공중 점프 감속, "던져진 비행" = 던진 힘, 맵 밖에서 멈춘 파편, 작은 상자 조각.
    /// 꺼진 설정(예전 기록)의 규칙은 CardEffectTests·GrabRevisionTests·GripControlsTests·ThrowSlamTests가 그대로 지킨다.
    /// </summary>
    public class QaRevisionTests
    {
        const float Floor = -8f;

        /// <summary>Main과 같은 조작·규칙(MatchRunner.CreateConfig의 QA 반영 값) + 파워업 카드.</summary>
        static SimConfig Config(bool qa = true, bool power = true, bool boxes = false, float sweepRadius = 0f)
        {
            var combat = BrawlParams.Combat(CombatParams.Default, revisedBalance: true, grip: true, slime: true, grabRevision: true, qaRevision: qa);
            combat.Destruct = DestructParams.Default;
            combat.Destruct.Cells = true;
            combat.Destruct.CursorCarry = true;
            combat.Destruct.BreakableBoxes = boxes;
            if (qa)
            {
                combat.Destruct.OffMapCrumbleTicks = 30;
                combat.Destruct.SmallChunkShards = boxes;
                combat.Destruct.SmallChunkMaxArea = 0.7f;
                combat.Destruct.SmallChunkMaxRadius = 0.6f;
                combat.Destruct.SmallChunkHullSlack = 0.1f;
            }
            combat.Rescue = BoundaryRescueParams.Default;
            var rules = RuleSet.Brawl;
            rules.ReleaseGrabAtBoundary = rules.Switches.GrabEnabled;
            rules.LandThrowsAtTopBoundary = true;
            rules.ThrowSlamOnly = true;
            var config = CardCollectionRules.Apply(new SimConfig(BrawlParams.Movement(MovementParams.Default), BrawlParams.Match(MatchParams.Default), combat, rules),
                cardDraft: true, powerCards: power);
            if (sweepRadius <= 0f)
                return config;
            // 싹쓸이 규칙 검사용 넓은 반경(CardEffectTests.WideSweep과 같다). 카드 설정을 적용한 뒤 바꾼다.
            var wide = config.Combat;
            wide.PowerCards.SweepRadius1 = sweepRadius;
            wide.PowerCards.SweepRadius2 = sweepRadius + 1f;
            return new SimConfig(config.Movement, config.Match, wide, config.Rules, config.Augments);
        }

        /// <summary>32×18 닫힌 상자(바닥 y −8). boundary면 경계(테두리 안쪽 ±15 × ±8)가 있는 맵.</summary>
        static ArenaDef Arena(SimConfig config, bool boundary = false)
        {
            var boxes = new[]
            {
                new ArenaBox(TerrainKind.Solid, -16f, -9f, 16f, Floor),
                new ArenaBox(TerrainKind.Solid, -16f, -9f, -15f, 9f),
                new ArenaBox(TerrainKind.Solid, 15f, -9f, 16f, 9f),
                new ArenaBox(TerrainKind.Solid, -16f, 8f, 16f, 9f),
            };
            // 경계 맵: 바닥만(테두리 띠 x ±15~16 위까지 이어진 바닥에 선수 경계 밖 파편이 멈출 수 있다).
            var arena = boundary
                ? new ArenaDef("qa_revision_boundary", 32, 18, true, new[] { boxes[0] }, new Vec2(-1f, Floor), new Vec2(0.5f, Floor))
                : new ArenaDef("qa_revision", boxes, new Vec2(-1f, Floor), new Vec2(0.5f, Floor));
            return TerrainDestruction.PrepareArena(arena, config);
        }

        static SimWorld World(SimConfig config, float x0, float x1, ArenaDef arena = null)
        {
            float y = Floor + config.HalfBody;
            var w = TestWorlds.CreateAt(new Vec2(x0, y), new Vec2(x1, y), config, arena ?? Arena(config));
            for (int i = 0; i < 5; i++)
                w.Step(default, default);
            return w;
        }

        static AugmentState Held(params int[] ids)
        {
            var held = new AugmentState();
            foreach (int id in ids) held.Add(id);
            return held;
        }

        static InputFrame In(InputButtons buttons, int aim = 0) => new InputFrame(0, 0, buttons, AimDirections.Encode(aim));

        static int Count(SimWorld w, SimEventType type, int fighter)
        {
            int n = 0;
            for (int e = 0; e < w.Events.Count; e++)
                if (w.Events[e].Type == type && w.Events[e].Fighter == fighter) n++;
            return n;
        }

        const float LooseHalf = 0.2f;

        static void PutLoose(SimWorld w, int slot, Vec2 at)
        {
            ref var s = ref w.State;
            var f = new TerrainFragment { Mode = FragmentMode.Loose, Holder = -1, VertexCount = 4, Ticks = 100 };
            f.SetVertex(0, new Vec2(-LooseHalf, -LooseHalf));
            f.SetVertex(1, new Vec2(LooseHalf, -LooseHalf));
            f.SetVertex(2, new Vec2(LooseHalf, LooseHalf));
            f.SetVertex(3, new Vec2(-LooseHalf, LooseHalf));
            s.Terrain.SetFragment(slot, f);
            ref var body = ref PropState.Get(ref s.Props, w.Arena.FragmentBody(slot));
            body = new PropBody { Position = at, Rotation = new Vec2(1f, 0f), LastToucher = -1 };
            TerrainDestruction.Sync(s, w.Arena);
        }

        static int HeldCount(SimWorld w, int index)
        {
            int n = 0;
            for (int i = 0; i < TerrainState.FragmentCapacity; i++)
            {
                var f = w.State.Terrain.GetFragment(i);
                if (FragmentMode.InHand(f.Mode) && f.Holder == index) n++;
            }
            return n;
        }

        // ---- 설정 ----------------------------------------------------------------

        [Test]
        public void Config_OnlyOnTopOfGrabRevision_OffKeepsChecksum_OnSetsTheDecidedValues()
        {
            var revision = BrawlParams.Combat(CombatParams.Default, revisedBalance: true, grip: true, slime: true, grabRevision: true);
            var off = BrawlParams.Combat(CombatParams.Default, revisedBalance: true, grip: true, slime: true, grabRevision: true, qaRevision: false);
            Assert.AreEqual(new SimConfig(MovementParams.Default, MatchParams.Default, revision, RuleSet.Brawl).ComputeChecksum(),
                new SimConfig(MovementParams.Default, MatchParams.Default, off, RuleSet.Brawl).ComputeChecksum(), "꺼진 QA 반영은 체크섬에 없다(예전 기록 그대로)");
            var noRevision = BrawlParams.Combat(CombatParams.Default, revisedBalance: true, grip: true, slime: true, grabRevision: false, qaRevision: true);
            Assert.IsFalse(noRevision.Grip.PressGrab || noRevision.Grip.TimedCatch || noRevision.Grip.SweepWindow || noRevision.Grip.SweepOncePerPress,
                "잡기 수정 없이 켜지지 않음");
            Assert.AreEqual(30, noRevision.Grab.ThrownTicks);
            var on = BrawlParams.Combat(CombatParams.Default, revisedBalance: true, grip: true, slime: true, grabRevision: true, qaRevision: true);
            Assert.IsTrue(on.Grip.PressGrab && on.Grip.TimedCatch && on.Grip.SweepWindow && on.Grip.LungeGrabFirst && on.Grip.ThrowFlightArmed
                && on.Grip.SweepOncePerPress);
            Assert.AreEqual(0, on.Grip.CatchFromTick, "뗀 틱 0부터 받아냄");
            Assert.AreEqual(0.5f, on.Grip.ThrownAirJumpKeep, 1e-6f);
            Assert.AreEqual(18, on.Grab.ThrownTicks, "던져진 경직 30 → 18");
            Assert.AreNotEqual(new SimConfig(MovementParams.Default, MatchParams.Default, revision, RuleSet.Brawl).ComputeChecksum(),
                new SimConfig(MovementParams.Default, MatchParams.Default, on, RuleSet.Brawl).ComputeChecksum());
        }

        // ---- 5) 누를 때 잡기 -----------------------------------------------------------

        [Test]
        public void PressGrab_HoldingNextToOpponent_GrabsAtStanceTick3_WithoutRelease()
        {
            var config = Config();
            float h = config.HalfBody;
            var w = World(config, -6f, -6f + 2f * h + 0.3f);
            int heldAt = -1, judges = 0;
            for (int i = 0; i < 12 && heldAt < 0; i++)
            {
                w.Step(In(InputButtons.Grab), default);
                Assert.AreNotEqual(ActionState.Grab, w.State.Fighter0.Action, "떼지 않았으니 떼서 잡기가 아님");
                judges += Count(w, SimEventType.Grab, 1);
                if (w.State.Fighter1.Action == ActionState.Held) heldAt = i;
            }
            TestContext.WriteLine($"held at press tick {heldAt}");
            Assert.AreEqual(config.Combat.Grip.ReadyStartupTicks, heldAt, "자세 ReadyStartupTicks째(누른 틱 0부터) 한 번 판정");
            Assert.AreEqual(ActionState.Holding, w.State.Fighter0.Action, "잡기 성공과 같이 바로 들기");
            Assert.AreEqual(1, judges);
        }

        [Test]
        public void PressGrab_Miss_StanceContinuesWithoutPenalty_OnlyOneJudgment_ReleaseStillGrabs()
        {
            var config = Config();
            float h = config.HalfBody;
            var w = World(config, -6f, 10f);
            for (int i = 0; i < 8; i++)
                w.Step(In(InputButtons.Grab), default);
            Assert.AreEqual(ActionState.GripReady, w.State.Fighter0.Action, "빗나가도 자세 유지(헛잡기 후딜 없음)");
            // 판정 틱이 지난 뒤 상대가 붙어도 누르고 있는 동안은 잡지 않는다(판정은 한 번).
            var s = w.State;
            s.Fighter1.Position = new Vec2(s.Fighter0.Position.X + 2f * h + 0.3f, s.Fighter0.Position.Y);
            s.Fighter1.Velocity = Vec2.Zero;
            w.State = s;
            for (int i = 0; i < 4; i++)
                w.Step(In(InputButtons.Grab), default);
            Assert.AreNotEqual(ActionState.Held, w.State.Fighter1.Action);
            Assert.AreEqual(ActionState.GripReady, w.State.Fighter0.Action);
            // 떼면 예전처럼 떼서 잡기.
            w.Step(In(InputButtons.None), default);
            Assert.AreEqual(ActionState.Grab, w.State.Fighter0.Action);
            for (int i = 0; i < 20 && w.State.Fighter0.Action != ActionState.Holding; i++)
                w.Step(In(InputButtons.None), default);
            Assert.AreEqual(ActionState.Holding, w.State.Fighter0.Action);
            Assert.AreEqual(ActionState.Held, w.State.Fighter1.Action);
        }

        [Test]
        public void PressGrab_IsTheGrabJudgment_SweepCardFiresOnceAtStanceTick3()
        {
            var config = Config(sweepRadius: 2f);
            var w = World(config, -6f, 10f);
            w.State.Fighter0.Augments = Held(CardCollectionRules.SweepGrab);
            int sweeps = 0, firstSweep = -1;
            for (int i = 0; i < 20; i++)
            {
                w.Step(In(InputButtons.Grab), default);
                int n = Count(w, SimEventType.SweepGrab, 0);
                if (n > 0 && firstSweep < 0) firstSweep = i;
                sweeps += n;
            }
            Assert.AreEqual(1, sweeps, "누를 때 잡기의 판정이 싹쓸이를 일으킨다(한 번)");
            Assert.AreEqual(config.Combat.Grip.ReadyStartupTicks, firstSweep);
        }

        /// <summary>
        /// 싹쓸이 한 번(Grip.SweepOncePerPress, 2026-12-09 사용자 결정). 진단에서 잡기를 누른 채 움직이다 떼면 싹쓸이 사건이 두 번 났다
        /// (누를 때 잡기 판정 = 자세 3틱째 누른 자리, 뗀 잡기 판정 첫 틱 = 약 0.1초 뒤 옮겨 간 자리, "그물이 생긴 뒤 원 전체가 한 번 슉 옮겨 간다").
        /// 이제 누를 때 잡기 판정을 지난 뒤 뗀 잡기는 다시 싹쓸이하지 않는다. 판정 전에 떼면 뗀 잡기가 싹쓸이한다. 꺼진 설정은 예전처럼 두 번. 틱별 위치를 출력한다.
        /// </summary>
        [TestCase(6, true, 1, TestName = "SweepOncePerPress_HoldPastPressJudge_ThenRelease_SweepsOnce")]
        [TestCase(6, false, 2, TestName = "SweepOncePerPress_Off_HoldPastPressJudge_ThenRelease_SweepsTwice")]
        [TestCase(3, true, 1, TestName = "SweepOncePerPress_ReleaseOnThePressJudgeTick_ReleaseGrabSweeps")]
        [TestCase(2, true, 1, TestName = "SweepOncePerPress_ReleaseBeforePressJudge_ReleaseGrabSweeps")]
        public void SweepOncePerPress_PressMoveRelease(int holdSteps, bool once, int expectedSweeps)
        {
            var config = Config(sweepRadius: 2f);
            Assert.IsTrue(config.Combat.Grip.SweepOncePerPress, "Main과 같은 QA 반영 설정은 켜져 있다");
            if (!once)
            {
                var combat = config.Combat;
                combat.Grip.SweepOncePerPress = false;
                config = new SimConfig(config.Movement, config.Match, combat, config.Rules, config.Augments);
            }
            var w = World(config, -6f, 10f);
            w.State.Fighter0.Augments = Held(CardCollectionRules.SweepGrab);
            var ticks = new System.Collections.Generic.List<int>();
            int grabbing = -1;
            for (int i = 0; i < 24; i++)
            {
                // holdSteps 동안 누른 채 오른쪽으로, 그 뒤 떼고 계속 오른쪽으로.
                w.Step(new InputFrame(1, 0, i < holdSteps ? InputButtons.Grab : InputButtons.None, 0), default);
                if (grabbing < 0 && w.State.Fighter0.Action == ActionState.Grab) grabbing = i;
                bool swept = Count(w, SimEventType.SweepGrab, 0) > 0;
                if (swept) ticks.Add(i);
                TestContext.WriteLine($"step {i,2} {w.State.Fighter0.Action,-10} tick {w.State.Fighter0.ActionTick,2} x {w.State.Fighter0.Position.X:0.000}"
                    + (swept ? "  SweepGrab" : ""));
            }
            Assert.AreEqual(expectedSweeps, ticks.Count);
            Assert.GreaterOrEqual(grabbing, 0, "뗀 잡기는 그대로 일어난다");
            int stanceJudge = config.Combat.Grip.ReadyStartupTicks;
            int releaseJudge = grabbing + config.Combat.Grab.StartupTicks;
            if (holdSteps > stanceJudge)
            {
                Assert.AreEqual(stanceJudge, ticks[0], "누를 때 잡기의 판정 틱에 싹쓸이");
                if (expectedSweeps == 2) Assert.AreEqual(releaseJudge, ticks[1], "꺼진 설정: 뗀 잡기 판정 첫 틱에 한 번 더");
            }
            else
                Assert.AreEqual(releaseJudge, ticks[0], "누를 때 잡기 판정 전에 뗐으면 뗀 잡기가 싹쓸이");
        }

        /// <summary>싹쓸이 한 번이어도 뗀 잡기의 잡기 판정은 그대로다(누를 때 판정에서 빗나간 뒤 붙은 상대를 떼서 잡는다).</summary>
        [Test]
        public void SweepOncePerPress_ReleaseGrabStillGrabs_AfterAMissedPressJudge()
        {
            var config = Config(sweepRadius: 0.4f);
            float h = config.HalfBody;
            var w = World(config, -6f, 10f);
            w.State.Fighter0.Augments = Held(CardCollectionRules.SweepGrab);
            for (int i = 0; i < 8; i++)
                w.Step(In(InputButtons.Grab), default);
            var s = w.State;
            s.Fighter1.Position = new Vec2(s.Fighter0.Position.X + 2f * h + 0.3f, s.Fighter0.Position.Y);
            s.Fighter1.Velocity = Vec2.Zero;
            w.State = s;
            int sweeps = 0;
            for (int i = 0; i < 20 && w.State.Fighter0.Action != ActionState.Holding; i++)
            {
                w.Step(In(InputButtons.None), default);
                sweeps += Count(w, SimEventType.SweepGrab, 0);
            }
            Assert.AreEqual(0, sweeps, "뗀 잡기는 싹쓸이를 다시 열지 않는다");
            Assert.AreEqual(ActionState.Holding, w.State.Fighter0.Action);
            Assert.AreEqual(ActionState.Held, w.State.Fighter1.Action);
        }

        // ---- 6) 타이밍 받아내기 ----------------------------------------------------------

        [Test]
        public void TimedCatch_Window_IsReleaseTick0ToEndOfActive_PlusPressJudgeTick_NoStanceAutoCatch()
        {
            var config = Config();
            var g = config.Combat.Grab;
            var f = new FighterState();
            f.RestartAction(ActionState.GripReady);
            f.ActionTick = config.Combat.Grip.ReadyStartupTicks + 5;
            Assert.IsFalse(FighterCombat.IsCatching(f, config), "자세 유지만으로는 받아내지 않음");
            Assert.IsFalse(FighterCombat.IsCatchReady(f, config));
            f.ActionTick = config.Combat.Grip.ReadyStartupTicks;
            Assert.IsTrue(FighterCombat.IsCatching(f, config), "누를 때 잡기의 판정 틱은 받아냄");
            f.RestartAction(ActionState.Grab);
            for (int t = 0; t < g.StartupTicks + g.ActiveTicks + 3; t++)
            {
                f.ActionTick = t;
                Assert.AreEqual(t < g.StartupTicks + g.ActiveTicks, FighterCombat.IsCatching(f, config), "뗀 틱 " + t);
            }
            var old = Config(qa: false);
            f.RestartAction(ActionState.GripReady);
            f.ActionTick = old.Combat.Grip.ReadyStartupTicks + 5;
            Assert.IsTrue(FighterCombat.IsCatching(f, old), "꺼진 설정은 예전처럼 자세 자동 받아내기");
        }

        static SimWorld Incoming(SimConfig config, int stanceTick)
        {
            float y = Floor + config.HalfBody;
            var w = TestWorlds.CreateAt(new Vec2(-2f, y), new Vec2(-0.7f, y), config, Arena(config));
            var s = w.State;
            s.Fighter0.RestartAction(ActionState.GripReady);
            s.Fighter0.ActionTick = stanceTick;
            s.Fighter0.AttackDir = new Vec2(1f, 0f);
            s.Fighter0.PrevButtons = InputButtons.Grab;
            s.Fighter1.Facing = -1;
            s.Fighter1.RestartAction(ActionState.Lunge);
            s.Fighter1.Velocity = new Vec2(-30f, 0f);
            w.State = s;
            return w;
        }

        [Test]
        public void TimedCatch_HeldStanceIsHit_ButReleasingIntoTheLungeCatches()
        {
            var config = Config();
            int late = config.Combat.Grip.ReadyStartupTicks + 5;
            var held = Incoming(config, late);
            held.Step(In(InputButtons.Grab), default);
            Assert.AreEqual(0, Count(held, SimEventType.LungeCaught, 1), "자세만 유지하면 받아내지 않음");

            var released = Incoming(config, late);
            released.Step(In(InputButtons.None), default);
            Assert.AreEqual(1, Count(released, SimEventType.LungeCaught, 1), "뗀 틱 0에 받아냄");
            Assert.AreEqual(ActionState.Held, released.State.Fighter1.Action);
            Assert.AreEqual(config.Combat.MaxHealth, released.State.Fighter0.Health, "같은 틱 박치기 타격 무효");
        }

        // ---- 7) 싹쓸이 판정 구간 -----------------------------------------------------------

        [Test]
        public void SweepWindow_RadiusShrinksFromFullToBodyEdge_AcrossTheGrabActiveTicks()
        {
            var config = Config(sweepRadius: 2f);
            var g = config.Combat.Grab;
            var f = new FighterState { Augments = Held(CardCollectionRules.SweepGrab) };
            float full = Augments.SweepRadius(f.Augments, config);
            Assert.Greater(full, 0f);
            f.RestartAction(ActionState.Grab);
            float last = float.MaxValue;
            for (int t = 0; t < g.StartupTicks + g.ActiveTicks + 2; t++)
            {
                f.ActionTick = t;
                float r = FighterCombat.GrabSweepNow(f, config);
                if (t < g.StartupTicks || t >= g.StartupTicks + g.ActiveTicks)
                {
                    Assert.AreEqual(0f, r, "판정 구간 밖 " + t);
                    continue;
                }
                if (t == g.StartupTicks) Assert.AreEqual(full, r, 1e-6f, "첫 틱 가득");
                Assert.Less(r, last, "틱마다 줄어듦 " + t);
                Assert.Greater(r, 0f);
                last = r;
            }
            // 누를 때 잡기 자세도 같은 길이의 구간.
            f.RestartAction(ActionState.GripReady);
            f.ActionTick = config.Combat.Grip.ReadyStartupTicks;
            Assert.AreEqual(full, FighterCombat.GrabSweepNow(f, config), 1e-6f);
            f.ActionTick = config.Combat.Grip.ReadyStartupTicks + g.ActiveTicks;
            Assert.AreEqual(0f, FighterCombat.GrabSweepNow(f, config));
            // 꺼진 설정은 판정 첫 틱 한 번만.
            var old = Config(qa: false, sweepRadius: 2f);
            f.RestartAction(ActionState.Grab);
            f.ActionTick = old.Combat.Grab.StartupTicks + 1;
            Assert.AreEqual(0f, FighterCombat.GrabSweepNow(f, old));
        }

        /// <summary>
        /// 떼서 잡기의 판정 구간 window째 틱(0부터) 직전에 등 뒤 몸 끝 사이 gap에 상대를 옮겨 놓고, 판정 구간이 끝날 때 잡혔는지.
        /// 반경(2)은 판정 구간 9틱 동안 몸 끝까지 줄어든다(3째 1.33, 4째 1.11, 5째 0.89).
        /// </summary>
        static bool SweptAt(SimConfig config, int window, float gap)
        {
            float h = config.HalfBody;
            var w = World(config, -6f, 10f);
            w.State.Fighter0.Augments = Held(CardCollectionRules.SweepGrab);
            w.Step(In(InputButtons.Grab), default);
            w.Step(In(InputButtons.None), default);
            Assert.AreEqual(ActionState.Grab, w.State.Fighter0.Action);
            while (w.State.Fighter0.ActionTick < config.Combat.Grab.StartupTicks + window - 1)
                w.Step(In(InputButtons.None), default);
            var s = w.State;
            s.Fighter1.Position = new Vec2(s.Fighter0.Position.X - 2f * h - gap, s.Fighter0.Position.Y);
            s.Fighter1.Velocity = Vec2.Zero;
            w.State = s;
            for (int i = 0; i < 14 && w.State.Fighter0.Action == ActionState.Grab; i++)
                w.Step(In(InputButtons.None), default);
            return w.State.Fighter1.Action == ActionState.Held;
        }

        [Test]
        public void SweepWindow_EachTickChecksTheShrunkNet_FromTheCurrentBody()
        {
            var config = Config(sweepRadius: 2f);
            Assert.IsTrue(SweptAt(config, 0, 1.6f), "첫 틱 가득한 반경(2) 안");
            Assert.IsFalse(SweptAt(config, 4, 1.6f), "구간 중간에는 줄어든 반경 밖");
            Assert.IsTrue(SweptAt(config, 4, 0.6f), "구간 중간에 줄어든 반경 안으로 들어온 상대도 잡힘(틱마다 판정)");
            var old = Config(qa: false, sweepRadius: 2f);
            Assert.IsFalse(SweptAt(old, 4, 0.6f), "꺼진 설정은 판정 첫 틱 한 번만");
        }

        // ---- 8) 돌진 잡기 안 A -----------------------------------------------------------

        struct Dash
        {
            public bool Captured, HoldingAtCapture;
            public int Shards, Sweeps, LaunchTick, SweepTick, CaptureTick, Hits;
            public ActionState After;
        }

        /// <summary>선수 0이 돌진 잡기로 1단 박치기(오른쪽). shardAt·opponentAt은 몸 가운데 x(NaN이면 없음).</summary>
        static Dash LungeGrab(SimConfig config, AugmentState cards, float shardAt, float opponentAt)
        {
            float h = config.HalfBody;
            var w = World(config, -8f, float.IsNaN(opponentAt) ? 12f : opponentAt);
            w.State.Fighter0.Augments = cards;
            if (!float.IsNaN(shardAt)) PutLoose(w, 0, new Vec2(shardAt, Floor + LooseHalf));
            var d = new Dash { LaunchTick = -1, SweepTick = -1, CaptureTick = -1 };
            for (int i = 0; i < 20; i++) w.Step(In(InputButtons.Charge), default);
            for (int i = 0; i < 60; i++)
            {
                w.Step(In(InputButtons.None), default);
                if (Count(w, SimEventType.LungeStart, 0) > 0) d.LaunchTick = i;
                if (Count(w, SimEventType.SweepGrab, 0) > 0) { d.Sweeps++; d.SweepTick = i; }
                d.Hits += Count(w, SimEventType.Hit, 1);
                if (!d.Captured && w.State.Fighter1.Action == ActionState.Held)
                {
                    d.Captured = true;
                    d.CaptureTick = i;
                    d.HoldingAtCapture = w.State.Fighter0.Action == ActionState.Holding;
                }
                if (i > 0 && w.State.Fighter0.Action != ActionState.Lunge) break;
            }
            d.After = w.State.Fighter0.Action;
            d.Shards = HeldCount(w, 0);
            return d;
        }

        [Test]
        public void LungeGrab_TakesOnlyTheFirstTargetOnThePath_AndStopsThere()
        {
            var config = Config();
            float h = config.HalfBody;
            var card = Held(CardCollectionRules.LungeGrab);
            // 조각이 먼저: 조각만 들고 그 자리에서 멈춘다. 뒤의 상대는 잡지 않는다.
            var shardFirst = LungeGrab(config, card, -8f + h + 0.6f, -8f + 2f * h + 1.5f);
            Assert.AreEqual(1, shardFirst.Shards, "경로의 첫 대상(조각)");
            Assert.IsFalse(shardFirst.Captured, "두 번째 대상(상대)은 잡지 않음");
            Assert.AreNotEqual(ActionState.Lunge, shardFirst.After, "첫 대상에서 돌진이 멈춤");
            Assert.AreEqual(0, shardFirst.Hits, "멈춘 돌진은 상대를 치지 않음");
            // 상대가 먼저: 상대를 잡고 곧바로 들기, 뒤의 조각은 줍지 않는다.
            var opponentFirst = LungeGrab(config, card, -8f + 2f * h + 3f, -8f + 2f * h + 0.8f);
            Assert.IsTrue(opponentFirst.Captured);
            Assert.IsTrue(opponentFirst.HoldingAtCapture, "잡는 틱에 바로 들기 상태");
            Assert.AreEqual(0, opponentFirst.Shards, "뒤의 조각은 그대로");
            Assert.AreEqual(0, opponentFirst.Hits);
        }

        [Test]
        public void Rule09_LungeGrabWithSweep_NetSpreadsAtFirstContact_NotAtLaunch()
        {
            var config = Config(sweepRadius: 2f);
            float h = config.HalfBody;
            var cards = Held(CardCollectionRules.LungeGrab, CardCollectionRules.SweepGrab);
            // 경로 앞의 조각에 처음 닿는 자리에서 싹쓸이가 펼쳐져, 그 반경 안(출발 자리 바로 뒤)의 상대도 함께 잡는다. 잡기는 한 번.
            var d = LungeGrab(config, cards, -8f + h + 1.2f, -8f - 2f * h - 0.2f);
            TestContext.WriteLine($"launch {d.LaunchTick} sweep {d.SweepTick} capture {d.CaptureTick} shards {d.Shards} sweeps {d.Sweeps}");
            Assert.AreEqual(1, d.Sweeps, "싹쓸이는 첫 닿음에서 한 번");
            Assert.Greater(d.SweepTick, d.LaunchTick, "출발할 때가 아니라 닿는 틱");
            Assert.IsTrue(d.Captured, "닿은 자리의 반경 안 상대");
            Assert.AreEqual(d.SweepTick, d.CaptureTick);
            Assert.AreEqual(1, d.Shards);
            Assert.AreEqual(0, d.Hits);
            // 경로에 아무것도 없으면 싹쓸이도 없다(빈 돌진).
            var empty = LungeGrab(config, cards, float.NaN, -8f - 2f * h - 0.2f);
            Assert.AreEqual(0, empty.Sweeps);
            Assert.IsFalse(empty.Captured);
        }

        // ---- 9) 던져진 경직 --------------------------------------------------------------

        static float AirJumpAlongThrow(SimConfig config)
        {
            var w = World(config, -6f, 10f);
            var s = w.State;
            s.Fighter0.Position = new Vec2(-6f, 0f);
            s.Fighter0.Grounded = false;
            s.Fighter0.RestartAction(ActionState.Airborne);
            s.Fighter0.Velocity = new Vec2(16f, 0f);
            s.Fighter0.PendingThrowDamage = 10;
            s.Fighter0.SlamDirection = new Vec2(1f, 0f);
            s.Fighter0.AirJumpsLeft = 1;
            s.Fighter0.TicksSinceGrounded = 100;
            s.Fighter0.TicksSinceWall = 100;
            s.Fighter0.WallSide = 0;
            w.State = s;
            w.Step(new InputFrame(0, 0, InputButtons.Jump), default);
            Assert.Greater(w.State.Fighter0.Velocity.Y, 0f, "공중 점프");
            return w.State.Fighter0.Velocity.X;
        }

        [Test]
        public void Thrown_AirJumpAfterControlReturns_HalvesSpeedAlongTheThrow()
        {
            var config = Config();
            var combat = config.Combat;
            combat.Grip.ThrownAirJumpKeep = 1f;
            var keep = new SimConfig(config.Movement, config.Match, combat, config.Rules, config.Augments);
            float cut = AirJumpAlongThrow(config), full = AirJumpAlongThrow(keep);
            TestContext.WriteLine($"cut {cut} full {full}");
            Assert.Greater(full, 8f);
            Assert.AreEqual(full * 0.5f, cut, 0.6f, "던진 방향 속도 × 0.5");
        }

        [Test]
        public void Thrown_SlamAfterControlReturns_CountsAsThrownFlight_AndFiresThrowSlam()
        {
            var config = Config();
            var f = new FighterState { PendingThrowDamage = 10, SlamDirection = new Vec2(1f, 0f) };
            f.RestartAction(ActionState.Airborne);
            Assert.IsTrue(TerrainDestruction.ThrownFlight(f, config), "조작이 돌아와도 던진 힘이 남으면 던져진 비행");
            Assert.IsFalse(TerrainDestruction.ThrownFlight(f, Config(qa: false)), "꺼진 설정은 던져짐 상태만");
            f.RestartAction(ActionState.Lunge);
            Assert.IsFalse(TerrainDestruction.ThrownFlight(f, config), "박치기 중이면 박치기");

            var w = World(config, 10f, -10f);
            var s = w.State;
            s.Fighter0.Position = new Vec2(12f, Floor + config.HalfBody + 2f);
            s.Fighter0.Grounded = false;
            s.Fighter0.RestartAction(ActionState.Airborne);
            s.Fighter0.Velocity = new Vec2(30f, 0f);
            s.Fighter0.PendingThrowDamage = 10;
            s.Fighter0.SlamDirection = new Vec2(1f, 0f);
            w.State = s;
            bool slam = false;
            for (int i = 0; i < 30 && !slam; i++)
            {
                w.Step(default, default);
                for (int e = 0; e < w.Events.RuleCount; e++)
                    slam |= w.Events.Rule(e).Type == SimEventType.ThrowSlam && w.Events.Rule(e).Fighter == 0;
            }
            Assert.IsTrue(slam, "조작 회복 뒤 벽에 박혀도 유성화가 읽는 박힘 사건");
        }

        // ---- 10) 맵 밖 파편 --------------------------------------------------------------

        static int OffMapShard(SimConfig config, float x, int ticks)
        {
            var w = World(config, -6f, -3f, Arena(config, boundary: true));
            Assert.IsTrue(w.Arena.HasBoundary);
            PutLoose(w, 0, new Vec2(x, Floor + LooseHalf));
            for (int i = 0; i < ticks; i++) w.Step(default, default);
            return w.State.Terrain.GetFragment(0).Mode;
        }

        [Test]
        public void OffMapShard_StoppedOutsideThePlayerBoundary_CrumblesAfterHalfASecond()
        {
            var config = Config();
            float outside = config.Combat.Rescue.ObjectsLeave ? 15.5f : 14.5f;
            Assume.That(config.Combat.Rescue.ObjectsLeave, "경계와 부딪히지 않는 경기(ObjectsLeave)에서 맵 가장자리에 남는 파편");
            Assert.AreEqual(FragmentMode.Loose, OffMapShard(config, outside, 10), "멈춘 직후는 그대로");
            Assert.AreEqual(FragmentMode.None, OffMapShard(config, outside, 70), "약 0.5초 멈춰 있으면 부스러짐");
            Assert.AreEqual(FragmentMode.Loose, OffMapShard(config, 0f, 70), "경계 안의 파편은 그대로");
            Assert.AreEqual(FragmentMode.Loose, OffMapShard(Config(power: false), outside, 70), "파워업 카드 경기에서만");
            Assert.AreEqual(FragmentMode.Loose, OffMapShard(Config(qa: false), outside, 70), "꺼진 설정은 예전 그대로");
        }

        // ---- 11) 작은 상자 조각 ----------------------------------------------------------

        static PropDef Box(int index, Vec2 center, Vec2 half) => new PropDef
        {
            Id = "box" + index, Kind = PropKind.LooseBox, Group = index, Center = center, HalfSize = half,
            Mass = half.X * half.Y * 4f, StartAwake = true, AnchorProp = -1,
        };

        struct Split
        {
            public int Shards, Bodies;
        }

        /// <summary>던져진 몸이 위에서 상자를 내리친 직후의 파편 수와 남은 상자 몸 수.</summary>
        static Split StrikeBox(SimConfig config, Vec2 half, bool rope, float x = 0f)
        {
            var floor = new ArenaBox(TerrainKind.Solid, -25f, -3f, 25f, -2f);
            var def = new ArenaDef("qa_box", new[] { floor }, default, default).WithProps(new[] { Box(0, default, half) });
            if (rope)
                def = def.WithGraphRopes(new[] { new GraphRope { Id = "rope", Body = 0,
                    Joint = new PropJoint { Kind = PropJointKind.Rope, OtherBody = -1, LocalAnchor = new Vec2(0f, half.Y), WorldAnchor = new Vec2(0f, half.Y + 2f), Length = 2f } } });
            var arena = TerrainDestruction.PrepareArena(def, config);
            var s = SimState.CreateRound(config, arena, 17, new Vec2(x, half.Y + 0.6f), new Vec2(8, 2), MatchPhase.Fighting);
            s.Fighter0.Position = new Vec2(x, half.Y + 0.6f);
            s.Fighter0.RestartAction(ActionState.Thrown);
            s.Fighter0.Velocity = new Vec2(0f, -40f);
            TerrainDestruction.BeforeFighters(ref s, config, arena, new SimEventBuffer());
            var r = new Split();
            for (int i = 0; i < TerrainState.FragmentCapacity && i < arena.FragmentBodyCount; i++)
                if (s.Terrain.GetFragment(i).Mode != FragmentMode.None) r.Shards++;
            for (int i = 0; i < s.Props.Count; i++)
                if (arena.IsBoxBody(i) && !s.Props.IsDestroyed(i)) r.Bodies++;
            return r;
        }

        [Test]
        public void SmallChunks_OfASplitBox_BecomeShards_TiedBoxesAndOldConfigsStayProps()
        {
            var on = Config(boxes: true);
            var off = Config(qa: false, boxes: true);
            Assert.IsTrue(on.Combat.Destruct.SmallChunkShards && !off.Combat.Destruct.SmallChunkShards);
            int converted = 0;
            foreach (var half in new[] { new Vec2(.55f, .55f), new Vec2(.8f, .45f), new Vec2(1.2f, .4f), new Vec2(.7f, .7f), new Vec2(1f, .25f), new Vec2(1.3f, .3f) })
            foreach (float x in new[] { 0f, 0.35f })
            {
                var a = StrikeBox(on, half, rope: false, x);
                var b = StrikeBox(off, half, rope: false, x);
                TestContext.WriteLine($"half {half.X},{half.Y} x {x}: on shards {a.Shards} bodies {a.Bodies} / off shards {b.Shards} bodies {b.Bodies}");
                Assert.GreaterOrEqual(a.Shards, b.Shards);
                Assert.LessOrEqual(a.Bodies, b.Bodies);
                Assert.AreEqual(b.Bodies - a.Bodies, a.Shards - b.Shards, "구조물이 된 덩어리 하나가 파편 하나로");
                converted += b.Bodies - a.Bodies;
                var tiedOn = StrikeBox(on, half, rope: true, x);
                var tiedOff = StrikeBox(off, half, rope: true, x);
                Assert.AreEqual(tiedOff.Bodies, tiedOn.Bodies, "줄에 묶인 상자는 그대로 구조물");
                Assert.AreEqual(tiedOff.Shards, tiedOn.Shards);
            }
            Assert.Greater(converted, 0, "작은 덩어리가 실제로 파편이 되는 경우가 있어야 함");
        }
    }
}
