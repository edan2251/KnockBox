using Knockbox.Presentation;
using Knockbox.Simulation;
using NUnit.Framework;
using UnityEngine;

namespace Knockbox.Tests.EditMode
{
    /// <summary>
    /// 2026-12-06 잡기 수정(사용자 결정, 슬라임 조작 위에서만 켠다):
    /// 1) 헛잡기 후 이동(Grip.WhiffMove): 잡기 판정이 끝나면 바로 달리기·점프·충전, 손을 거두는 후딜 틱 동안은 잡기 자세·잡기·받아내기만 막는다.
    /// 2) 상대·파편 같은 기준(Grip.SharedReach): 누르는 순간 파편을 줍지 않고, 잡기 판정 구간에 조준선 직접 → 보정 순서로 고른다.
    /// 3) 잡힌 표시(표시 전용): 잡힌 쪽 몸 채도가 살짝 빠지고 검은 외곽선이 잡은 선수 색으로(따로 띠 없음), 들어가고 나올 때 부드럽게.
    /// 4) 걷다가 짧게 잡기: 이동키를 조준 반대쪽으로 누르고 있으면 한 걸음이 달리기를 뒤집지 않는다(WhiffMove에 묶음).
    /// 5) 잡기 자세 입력 확인(표시 전용): 들어가는 순간 바깥 외곽선이 연두(#73F05C)로 약 0.12초 번쩍인다.
    /// 꺼진 설정(예전 기록)의 규칙은 SlimeHandlingTests·TerrainDestructionTests가 그대로 지킨다.
    /// </summary>
    public class GrabRevisionTests
    {
        const float Floor = -8f;

        static CombatParams Combat(bool revision, bool destruct = false)
        {
            var combat = BrawlParams.Combat(CombatParams.Default, revisedBalance: true, grip: true, slime: true, grabRevision: revision);
            if (destruct)
            {
                combat.Destruct = DestructParams.Default;
                combat.Destruct.CursorCarry = true;
                combat.Rescue = BoundaryRescueParams.Default;
            }
            return combat;
        }

        static SimConfig Config(bool revision = true, bool destruct = false) =>
            new SimConfig(MovementParams.Default, BrawlParams.Match(MatchParams.Default), Combat(revision, destruct), RuleSet.Brawl);

        /// <summary>평평한 Box 맵 바닥(가운데 기둥 x −1~1 앞까지). 상대는 멀리 둔다.</summary>
        static SimWorld Open(SimConfig config, float x0 = -14f)
        {
            float y = Floor + config.HalfBody;
            var w = TestWorlds.CreateAt(new Vec2(x0, y), new Vec2(12.5f, y), config);
            for (int i = 0; i < 4; i++)
                w.Step(default, default);
            return w;
        }

        /// <summary>파괴 시험 맵: 32×18 닫힌 상자(바닥 y −8).</summary>
        static ArenaDef DestructArena(SimConfig config) => TerrainDestruction.PrepareArena(new ArenaDef("grab_revision_test", new[]
        {
            new ArenaBox(TerrainKind.Solid, -16f, -9f, 16f, Floor),
            new ArenaBox(TerrainKind.Solid, -16f, -9f, -15f, 9f),
            new ArenaBox(TerrainKind.Solid, 15f, -9f, 16f, 9f),
            new ArenaBox(TerrainKind.Solid, -16f, 8f, 16f, 9f),
        }, new Vec2(-1f, Floor), new Vec2(0.5f, Floor)), config);

        static SimWorld World(SimConfig config, ArenaDef arena, float x0, float x1)
        {
            float y = Floor + config.HalfBody;
            return TestWorlds.CreateAt(new Vec2(x0, y), new Vec2(x1, y), config, arena);
        }

        /// <summary>쉬는 정사각형 조각을 at에 놓는다(구조물 예비 몸 0).</summary>
        static void PlaceFragment(SimWorld w, ArenaDef arena, Vec2 at, float half)
        {
            ref var s = ref w.State;
            var f = new TerrainFragment { Mode = FragmentMode.Loose, Holder = -1, VertexCount = 4 };
            f.SetVertex(0, new Vec2(-half, -half));
            f.SetVertex(1, new Vec2(half, -half));
            f.SetVertex(2, new Vec2(half, half));
            f.SetVertex(3, new Vec2(-half, half));
            s.Terrain.SetFragment(0, f);
            ref var body = ref PropState.Get(ref s.Props, arena.FragmentBody(0));
            body = new PropBody { Position = at, Rotation = new Vec2(1f, 0f), LastToucher = -1 };
            TerrainDestruction.Sync(s, arena);
        }

        static InputFrame In(InputButtons buttons, int aimIndex, int moveX = 0) =>
            new InputFrame(moveX, 0, buttons, AimDirections.Encode(aimIndex));

        static bool Has(SimWorld w, SimEventType type)
        {
            for (int e = 0; e < w.Events.Count; e++)
                if (w.Events[e].Type == type) return true;
            return false;
        }

        /// <summary>좌클릭을 한 틱 눌렀다 떼고, 잡기 판정이 끝나 잡기가 아닌 상태가 될 때까지 진행한다(조준 aim, 이동 moveX).</summary>
        static void Whiff(SimWorld w, int aim = 0, int moveX = 0)
        {
            w.Step(In(InputButtons.Grab, aim, moveX), default);
            w.Step(In(InputButtons.None, aim, moveX), default);
            Assert.AreEqual(ActionState.Grab, w.State.Fighter0.Action);
            int guard = 0;
            while (w.State.Fighter0.Action == ActionState.Grab && guard++ < 60)
                w.Step(In(InputButtons.None, aim, moveX), default);
        }

        // ---- 설정 ----------------------------------------------------------------

        [Test]
        public void Revision_OffKeepsSlimeChecksum_OnChangesIt_AndNeedsSlime()
        {
            var slimeOnly = new SimConfig(MovementParams.Default, BrawlParams.Match(MatchParams.Default),
                BrawlParams.Combat(CombatParams.Default, revisedBalance: true, grip: true, slime: true), RuleSet.Brawl);
            Assert.AreEqual(slimeOnly.ComputeChecksum(), Config(false).ComputeChecksum(), "꺼진 잡기 수정은 설정 체크섬에 없다(예전 기록 그대로)");
            Assert.AreNotEqual(Config(false).ComputeChecksum(), Config(true).ComputeChecksum(), "켜면 설정이 달라 기록·접속이 섞이지 않음");
            var noSlime = BrawlParams.Combat(CombatParams.Default, revisedBalance: true, grip: true, slime: false, grabRevision: true);
            Assert.IsFalse(noSlime.Grip.WhiffMove || noSlime.Grip.SharedReach, "슬라임 조작 없이 켜지지 않음");
            var on = Config().Combat.Grip;
            Assert.IsTrue(on.WhiffMove && on.SharedReach);
            Assert.AreEqual(.2f, on.AssistSlope, 1e-6f, "보정 범위 좌우 약 11°(조준 2칸)");
        }

        // ---- 1) 헛잡기 후 이동 -------------------------------------------------------

        [Test]
        public void Whiff_KeepsRunning_CanJump_AndLocksGrabForTheRecoveryTicks()
        {
            var config = Config();
            var w = Open(config);
            for (int i = 0; i < 20; i++)
                w.Step(In(InputButtons.None, 0, moveX: 1), default);
            Whiff(w, moveX: 1);
            ref readonly var grab = ref config.Combat.Grab;
            var f = w.State.Fighter0;
            Assert.IsTrue(f.InMovementState, $"판정이 끝나면 바로 이동 상태 ({f.Action})");
            Assert.AreEqual(grab.WhiffRecoveryTicks, f.GrabLockTicks, "손을 거두는 시간은 예전 후딜과 같다");
            Assert.AreEqual(22, grab.WhiffRecoveryTicks, "Main 기본값 22틱(약 0.37초)");
            bool jumped = false;
            for (int i = 0; i < 12; i++)
            {
                w.Step(In(i == 3 ? InputButtons.Jump : InputButtons.None, 0, moveX: 1), default);
                jumped |= Has(w, SimEventType.Jump);
            }
            Assert.IsTrue(jumped, "손을 거두는 동안에도 점프");
            Assert.Greater(w.State.Fighter0.Velocity.X, config.Movement.MaxRunSpeed * .9f, "이동키를 누르고 있으면 계속 달린다");
        }

        [Test]
        public void Lock_BlocksReadyUntilTheOldRecoveryEnds_ThenHeldClickStartsReady()
        {
            // 예전 후딜(미끄러지며 멈춤)과 같은 입력으로, 잡기 자세가 다시 시작되는 틱이 같아야 한다.
            int ReadyTick(SimConfig config, bool checkLock)
            {
                var w = Open(config, -6f);
                w.Step(In(InputButtons.Grab, 0), default);
                w.Step(In(InputButtons.None, 0), default);
                w.Step(In(InputButtons.None, 0), default);
                for (int t = 0; t < 60; t++)
                {
                    w.Step(In(InputButtons.Grab, 0), default);
                    var f = w.State.Fighter0;
                    if (f.Action == ActionState.GripReady)
                    {
                        if (checkLock) Assert.AreEqual(0, f.GrabLockTicks);
                        return t;
                    }
                    if (checkLock && f.Action != ActionState.Grab)
                    {
                        Assert.Greater(f.GrabLockTicks, 0, "잡기 자세가 아니면 아직 손을 거두는 중");
                        Assert.IsFalse(FighterCombat.IsCatchReady(f, config), "손을 거두는 동안 받아내기 없음");
                    }
                }
                return -1;
            }
            int before = ReadyTick(Config(false), false);
            int after = ReadyTick(Config(true), true);
            Assert.Greater(before, 0);
            Assert.AreEqual(before, after, "다시 잡을 수 있는 틱은 예전 후딜이 끝나는 틱과 같다");
        }

        [Test]
        public void Lock_TapEarly_IsForgotten_LikeTheOldRecovery()
        {
            var config = Config();
            var w = Open(config, -6f);
            Whiff(w);
            w.Step(In(InputButtons.Grab, 0), default);
            w.Step(In(InputButtons.None, 0), default);
            for (int i = 0; i < 40; i++)
            {
                w.Step(In(InputButtons.None, 0), default);
                Assert.AreNotEqual(ActionState.GripReady, w.State.Fighter0.Action, "오래 전에 뗀 짧은 클릭은 나중에 잡기 자세가 되지 않음");
            }
        }

        [Test]
        public void Lock_ChargeIsAllowed_ButLeftClickInChargeWaitsForTheLock()
        {
            var config = Config();
            var w = Open(config, -6f);
            Whiff(w);
            Assert.Greater(w.State.Fighter0.GrabLockTicks, 10);
            w.Step(In(InputButtons.Charge, 0), default);
            Assert.AreEqual(ActionState.Charge, w.State.Fighter0.Action, "손을 거두는 동안 박치기 충전");
            int guard = 0;
            while (w.State.Fighter0.GrabLockTicks > 0 && guard++ < 40)
            {
                w.Step(In(InputButtons.Charge | InputButtons.Grab, 0), default);
                if (w.State.Fighter0.GrabLockTicks > 0)
                    Assert.AreEqual(ActionState.Charge, w.State.Fighter0.Action, "충전 중 좌클릭으로 손 거두기를 건너뛰지 못함");
            }
            Assert.AreEqual(ActionState.GripReady, w.State.Fighter0.Action, "다 거둔 틱에 아직 누르고 있던 좌클릭으로 잡기 자세");
        }

        [Test]
        public void Lock_BlocksGrabbingANearbyOpponent()
        {
            var config = Config();
            var w = Open(config, -6f);
            Whiff(w, aim: 32);  // 상대 반대쪽(왼쪽)으로 헛잡기.
            // 상대를 바로 앞에 둔다.
            w.State.Fighter1.Position = new Vec2(w.State.Fighter0.Position.X + config.HalfBody * 2.2f, w.State.Fighter0.Position.Y);
            w.State.Fighter1.Velocity = Vec2.Zero;
            for (int i = 0; i < 6; i++)
            {
                w.Step(In(i % 2 == 0 ? InputButtons.Grab : InputButtons.None, 0), default);
                Assert.AreNotEqual(ActionState.Held, w.State.Fighter1.Action, "손을 거두는 동안 잡지 못함");
            }
        }

        /// <summary>오른쪽으로 달리다 조준 aim으로 좌클릭을 holdTicks 틱 누르고 뗀다. 그 뒤 40틱 동안 가장 느렸던 오른쪽 속도.</summary>
        static float SlowestWhileTapping(SimConfig config, int aim, int holdTicks)
        {
            var w = Open(config);
            for (int i = 0; i < 30; i++)
                w.Step(In(InputButtons.None, aim, moveX: 1), default);
            Assert.AreEqual(config.Movement.MaxRunSpeed, w.State.Fighter0.Velocity.X, 1e-3f);
            float slowest = float.MaxValue;
            for (int t = 0; t < 40; t++)
            {
                w.Step(In(t < holdTicks ? InputButtons.Grab : InputButtons.None, aim, moveX: 1), default);
                slowest = System.Math.Min(slowest, w.State.Fighter0.Velocity.X);
            }
            return slowest;
        }

        [TestCase(32, 1)] [TestCase(24, 1)] [TestCase(32, 5)] [TestCase(0, 1)] [TestCase(16, 1)]
        public void WalkingTap_DoesNotStopTheRun_EvenAimingBehind(int aim, int holdTicks)
        {
            var config = Config();
            float slowest = SlowestWhileTapping(config, aim, holdTicks);
            // 잡기 자세 틱은 최고 속도의 88%(2026-11-26 결정)까지만 줄어든다. 뒤로 튀거나 멈추지 않는다.
            Assert.Greater(slowest, config.Movement.MaxRunSpeed * .85f, "걷다가 짧게 잡아도 멈칫하지 않는다");
        }

        [Test]
        public void WalkingTap_OldRules_StillStepTowardTheAim()
        {
            // 꺼진 설정(예전 기록)은 예전처럼 조준 쪽으로 한 걸음(속도 9) 들어가 달리기가 뒤집힌다.
            Assert.Less(SlowestWhileTapping(Config(false), 32, 1), 0f);
            // 이동키 없이 뒤를 잡으면 수정 뒤에도 한 걸음 들어간다.
            var config = Config();
            var w = Open(config, -6f);
            w.Step(In(InputButtons.Grab, 32), default);
            w.Step(In(InputButtons.None, 32), default);
            Assert.AreEqual(-config.Combat.Grip.StepSpeed, w.State.Fighter0.Velocity.X, 1.5f);
        }

        // ---- 2) 상대·파편 같은 기준 ----------------------------------------------------

        [Test]
        public void ClassifyReach_DirectThenAssistThenNone_AndNeverBehind()
        {
            var config = Config();
            float half = config.HalfBody;
            var grabber = new FighterState { Position = Vec2.Zero, Facing = 1, AttackDir = new Vec2(1f, 0f) };
            float ahead = config.Combat.Grab.BoxOffset;
            Assert.AreEqual(ReachClass.Direct, FighterCombat.ClassifyReach(grabber, new Vec2(ahead, half * .9f), half, config, out float direct));
            Assert.AreEqual(ahead - half, direct, 1e-5f, "손에 닿는 거리 = 조준선 위 거리 − 반폭");
            float assistEdge = half + ahead * config.Combat.Grip.AssistSlope;
            Assert.AreEqual(ReachClass.Assist, FighterCombat.ClassifyReach(grabber, new Vec2(ahead, assistEdge - .01f), half, config, out _));
            Assert.AreEqual(ReachClass.None, FighterCombat.ClassifyReach(grabber, new Vec2(ahead, assistEdge + .02f), half, config, out _),
                "상자 안이어도 보정 범위 밖이면 잡지 못함");
            Assert.AreEqual(ReachClass.None, FighterCombat.ClassifyReach(grabber, new Vec2(-.05f, 0f), half, config, out _), "등 뒤는 없음");
            Assert.AreEqual(ReachClass.None, FighterCombat.ClassifyReach(grabber, new Vec2(ahead + 3f, 0f), half, config, out _), "손이 닿지 않는 거리");
            // 대각선 조준도 같은 규칙(조준선 기준).
            var diagonal = grabber;
            diagonal.AttackDir = SimMath.Normalize(new Vec2(1f, 1f));
            var onLine = diagonal.AttackDir * ahead;
            Assert.AreEqual(ReachClass.Direct, FighterCombat.ClassifyReach(diagonal, onLine, half, config, out _));

            var directFar = new ReachCandidate { Class = ReachClass.Direct, Distance = 1f };
            var assistNear = new ReachCandidate { Class = ReachClass.Assist, Distance = .1f };
            var directNear = new ReachCandidate { Class = ReachClass.Direct, Distance = .5f };
            Assert.IsTrue(ReachCandidate.Beats(directFar, assistNear), "직접 걸린 대상이 먼저");
            Assert.IsTrue(ReachCandidate.Beats(directNear, directFar), "둘 다 직접이면 손에 먼저 닿는 쪽");
            Assert.IsFalse(ReachCandidate.Beats(directNear, directNear), "완전히 같으면 먼저 있던 쪽(상대) 유지");
            Assert.IsFalse(ReachCandidate.Beats(ReachCandidate.None, ReachCandidate.None));
        }

        [Test]
        public void Press_DoesNotPickUpAFragment_ReleaseTakesTheOneInAim()
        {
            var config = Config(destruct: true);
            var arena = DestructArena(config);
            var w = World(config, arena, -6f, 10f);
            PlaceFragment(w, arena, new Vec2(-4.6f, Floor + .2f), .2f);
            w.Step(In(InputButtons.Grab, 0), default);
            Assert.AreEqual(FragmentMode.Loose, w.State.Terrain.GetFragment(0).Mode, "누르는 순간에는 줍지 않는다");
            Assert.AreEqual(ActionState.GripReady, w.State.Fighter0.Action, "파편이 가까워도 잡기 자세가 된다");
            w.Step(In(InputButtons.None, 0), default);
            bool picked = false;
            for (int i = 0; i < config.Combat.Grab.StartupTicks + config.Combat.Grab.ActiveTicks && !picked; i++)
            {
                w.Step(In(InputButtons.None, 0), default);
                picked = w.State.Terrain.GetFragment(0).Mode == FragmentMode.Held;
                if (picked) Assert.IsTrue(Has(w, SimEventType.FragmentPickup));
            }
            Assert.IsTrue(picked, "손을 뻗는 동안 조준 쪽 파편을 줍는다");
            var f = w.State.Fighter0;
            Assert.AreEqual(0, (int)w.State.Terrain.GetFragment(0).Holder);
            Assert.IsTrue(f.InMovementState, "주우면 잡기를 끝낸다(헛잡기 아님)");
            Assert.AreEqual(0, f.GrabLockTicks, "주운 경우 손 거두기 제한 없음");
        }

        [Test]
        public void FragmentBehind_DoesNotStealTheClick_OpponentInAimIsGrabbed()
        {
            var config = Config(destruct: true);
            var arena = DestructArena(config);
            var w = World(config, arena, -6f, -6f + config.HalfBody * 2.4f);
            // 예전에는 누르는 순간 등 뒤의 가까운 파편이 클릭을 가져갔다.
            PlaceFragment(w, arena, new Vec2(-6.8f, Floor + .2f), .2f);
            w.Step(In(InputButtons.Grab, 0), default);
            w.Step(In(InputButtons.None, 0), default);
            bool held = false;
            for (int i = 0; i < config.Combat.Grab.StartupTicks + config.Combat.Grab.ActiveTicks && !held; i++)
            {
                w.Step(In(InputButtons.None, 0), default);
                held = w.State.Fighter1.Action == ActionState.Held;
            }
            Assert.IsTrue(held, "조준 쪽 상대를 잡는다");
            Assert.AreEqual(ActionState.Holding, w.State.Fighter0.Action);
            Assert.AreEqual(FragmentMode.Loose, w.State.Terrain.GetFragment(0).Mode, "등 뒤 파편은 그대로");
        }

        [Test]
        public void OpponentOffAim_LosesToAFragmentOnTheAimLine()
        {
            var config = Config(destruct: true);
            var arena = DestructArena(config);
            float half = config.HalfBody;
            var w = World(config, arena, -6f, 10f);
            PlaceFragment(w, arena, new Vec2(-4.6f, Floor + .2f), .2f);
            // 상대는 조준선(오른쪽)에서 위로 비껴 있다(상자 안이지만 조준선에서 떨어짐, 공중에 둠).
            w.State.Fighter1.Position = new Vec2(-5.3f, w.State.Fighter0.Position.Y + half * 2.1f);
            w.State.Fighter1.Velocity = Vec2.Zero;
            w.Step(In(InputButtons.Grab, 0), default);
            w.Step(In(InputButtons.None, 0), default);
            bool picked = false;
            for (int i = 0; i < config.Combat.Grab.StartupTicks + config.Combat.Grab.ActiveTicks && !picked; i++)
            {
                w.Step(In(InputButtons.None, 0), default);
                picked = w.State.Terrain.GetFragment(0).Mode == FragmentMode.Held;
                Assert.AreNotEqual(ActionState.Held, w.State.Fighter1.Action, "조준선에 직접 걸린 파편이 먼저");
            }
            Assert.IsTrue(picked);
        }

        [Test]
        public void SameFragment_SameTick_HasExactlyOneOwner()
        {
            var config = Config(destruct: true);
            var arena = DestructArena(config);
            for (int parity = 0; parity < 2; parity++)
            {
                // 둘이 같은 거리에서 서로 마주 보고 가운데 조각을 같은 틱에 잡는다(상대는 그 조각 너머라 조각이 손에 먼저 닿는다).
                var w = World(config, arena, -6f, -3.2f);
                w.State.Tick += parity;
                PlaceFragment(w, arena, new Vec2(-4.6f, Floor + .2f), .2f);
                w.Step(In(InputButtons.Grab, 0), In(InputButtons.Grab, 32));
                w.Step(In(InputButtons.None, 0), In(InputButtons.None, 32));
                for (int i = 0; i < config.Combat.Grab.StartupTicks + config.Combat.Grab.ActiveTicks; i++)
                {
                    w.Step(In(InputButtons.None, 0), In(InputButtons.None, 32));
                    if (w.State.Terrain.GetFragment(0).Mode == FragmentMode.Held) break;
                }
                var f = w.State.Terrain.GetFragment(0);
                Assert.AreEqual(FragmentMode.Held, f.Mode);
                Assert.That((int)f.Holder, Is.EqualTo(0).Or.EqualTo(1));
            }
        }

        [Test]
        public void SharedReach_SameInputs_SameState()
        {
            var config = Config(destruct: true);
            var arena = DestructArena(config);
            uint Run()
            {
                var w = World(config, arena, -6f, -3f);
                PlaceFragment(w, arena, new Vec2(-4.6f, Floor + .2f), .2f);
                for (int t = 0; t < 120; t++)
                {
                    var b0 = t % 40 < 3 ? InputButtons.Grab : InputButtons.None;
                    var b1 = t % 33 < 4 ? InputButtons.Grab : InputButtons.None;
                    w.Step(In(b0, (t / 7) % 64, t % 50 < 25 ? 1 : -1), In(b1, 32 - (t / 9) % 16, t % 30 < 15 ? -1 : 1));
                }
                return w.ComputeChecksum();
            }
            Assert.AreEqual(Run(), Run());
        }

        // ---- 3) 잡힌 표시 -------------------------------------------------------------

        [Test]
        public void Desaturate_KeepsHueAndBrightness()
        {
            var purple = new Color(.8f, .29f, 1f, .7f);
            var shaded = FighterView.Desaturate(purple, .4f);
            Color.RGBToHSV(purple, out float h0, out float s0, out float v0);
            Color.RGBToHSV(shaded, out float h1, out float s1, out float v1);
            Assert.AreEqual(h0, h1, 1e-3f);
            Assert.AreEqual(v0, v1, 1e-3f);
            Assert.AreEqual(s0 * .6f, s1, 1e-3f);
            Assert.AreEqual(purple.a, shaded.a);
            Assert.AreEqual(purple, FighterView.Desaturate(purple, 0f));
        }

        static Color Linear(Color color) => QualitySettings.activeColorSpace == ColorSpace.Linear ? color.linear : color;

        /// <summary>슬라임 몸 하나를 만들어 body(번호 fighter)로 검사하고 지운다.</summary>
        static void WithSlimeView(int fighter, System.Action<FighterView, PaletteAsset, Mesh, SimConfig> body)
        {
            var palette = ScriptableObject.CreateInstance<PaletteAsset>();
            var shapes = ScriptableObject.CreateInstance<ShapeLibrary>();
            var root = new GameObject("SlimeViewTest");
            try
            {
                var view = new GameObject(fighter == 0 ? "P1" : "P2").AddComponent<FighterView>();
                view.transform.SetParent(root.transform, false);
                view.Setup(fighter, palette, shapes);
                view.SetSlime(true);
                view.Slime.PixelOverride = SlimeBodyView.FallbackPixel;
                body(view, palette, view.GetComponentInChildren<MeshFilter>(true).sharedMesh, Config());
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(palette);
                Object.DestroyImmediate(shapes);
            }
        }

        static readonly ArenaDef ViewFloor = new ArenaDef("SlimeViewFloor", new[] { new ArenaBox(TerrainKind.Solid, -40f, -40f, 40f, -39f) }, Vec2.Zero, Vec2.Zero);

        static void Frame(FighterView view, SimConfig config, in FighterState self, in FighterState other)
        {
            const float dt = 1f / 60f;
            view.Render(self, self, 1f, dt, ViewFloor, config);
            view.RenderSlime(self, other, dt, config, Vector2.zero, default);
        }

        static void AssertRim(Color expected, Mesh mesh, string message)
        {
            // 메시 바깥 고리(0번부터)가 잉크 외곽선이다.
            var rim = mesh.colors[0];
            expected = Linear(expected);
            Assert.AreEqual(expected.r, rim.r, 1e-3f, message);
            Assert.AreEqual(expected.g, rim.g, 1e-3f, message);
            Assert.AreEqual(expected.b, rim.b, 1e-3f, message);
        }

        [Test]
        public void HeldMark_FadesIn_Desaturates_TintsTheOutline_AndFadesOutAfterRelease() => WithSlimeView(1, (view, palette, mesh, config) =>
        {
            var held = new FighterState { Action = ActionState.Held, Facing = 1, Health = 100 };
            var holder = new FighterState { Action = ActionState.Holding, Facing = 1, Health = 100 };
            var thrown = new FighterState { Action = ActionState.Thrown, Facing = 1, Health = 100, StunTicks = 20 };
            int vertices = mesh.vertexCount;
            Color.RGBToHSV(palette.FighterBody(1), out _, out float plainSaturation, out _);

            Frame(view, config, held, holder);
            Assert.That(view.HeldShade, Is.GreaterThan(0f).And.LessThan(.5f), "잡히는 순간 한 번에 바뀌지 않는다");
            for (int i = 0; i < 12; i++) Frame(view, config, held, holder);
            Assert.AreEqual(1f, view.HeldShade, 1e-4f, "약 0.12초 안에 다 나타남");
            Color.RGBToHSV(view.Body.color, out _, out float heldSaturation, out _);
            Assert.AreEqual(plainSaturation * .6f, heldSaturation, 1e-3f, "잡혀 있으면 채도가 살짝 빠진다");
            AssertRim(palette.FighterBody(0), mesh, "검은 외곽선이 잡은 선수(P1) 색이 된다");
            Assert.AreEqual(vertices, mesh.vertexCount, "띠를 더 그리지 않는다(같은 메시)");

            Frame(view, config, thrown, default);
            Assert.That(view.HeldShade, Is.GreaterThan(.5f).And.LessThan(1f), "던져지는 순간 바로 사라지지 않는다");
            for (int i = 0; i < 20; i++) Frame(view, config, thrown, default);
            Assert.AreEqual(0f, view.HeldShade, 1e-4f, "약 0.22초 안에 다 사라짐");
            AssertRim(palette.ink, mesh, "검은 외곽선으로 돌아옴");
            Assert.AreEqual(palette.FighterBody(1), view.Body.color, "원래 몸 색으로 돌아옴");
        });

        [TestCase(0)]
        [TestCase(1)]
        public void GripReady_ShortTapFlashesOnlyTheOutlineGreen_ThenReturns(int fighter) => WithSlimeView(fighter, (view, palette, mesh, config) =>
        {
            Assert.AreEqual(new Color32(0x73, 0xF0, 0x5C, 0xFF), (Color32)palette.gripReady);
            var ready = new FighterState { Action = ActionState.GripReady, Facing = 1, Health = 100, AttackDir = new Vec2(1f, 0f) };
            var idle = new FighterState { Action = ActionState.Idle, Facing = 1, Health = 100 };
            Frame(view, config, idle, default);
            var plainBody = view.Body.color;
            // 예전 잡기 시작(세기 0)은 번쩍이지 않는다.
            view.OnEvent(new SimEvent(0, SimEventType.GrabStart, fighter, Vec2.Zero, new Vec2(1f, 0f), 0f));
            Frame(view, config, idle, default);
            AssertRim(palette.ink, mesh, "잡기 자세가 아니면 그대로");

            view.OnEvent(new SimEvent(1, SimEventType.GrabStart, fighter, Vec2.Zero, new Vec2(1f, 0f), 1f));
            Frame(view, config, ready, default);
            AssertRim(palette.gripReady, mesh, "들어가는 순간 바깥 외곽선이 연두");
            Assert.AreEqual(plainBody, view.Body.color, "몸 색은 그대로(외곽선만)");
            // 처음 0.12초(7프레임째까지)는 연두 그대로 머문다.
            for (int i = 0; i < 6; i++) Frame(view, config, ready, default);
            AssertRim(palette.gripReady, mesh, "0.12초 동안 연두 그대로");
            for (int i = 0; i < 2; i++) Frame(view, config, idle, default);
            Assert.That(view.GripFlashShade, Is.GreaterThan(0f).And.LessThan(1f), "그 뒤 부드럽게 돌아온다");
            for (int i = 0; i < 12; i++) Frame(view, config, idle, default);
            Assert.AreEqual(0f, view.GripFlashShade, 1e-4f, "모두 약 0.32초 뒤 끝남");
            AssertRim(palette.ink, mesh, "원래 외곽선 색");
        });

        [Test]
        public void GripFlash_LaysOverTheFadingHeldOutline() => WithSlimeView(1, (view, palette, mesh, config) =>
        {
            // 잡혀 있다 풀려 외곽선이 아직 잡은 선수 색에서 돌아오는 중에 잡기 자세에 들어가도 연두가 위에 보인다.
            var held = new FighterState { Action = ActionState.Held, Facing = 1, Health = 100 };
            var ready = new FighterState { Action = ActionState.GripReady, Facing = 1, Health = 100, AttackDir = new Vec2(1f, 0f) };
            for (int i = 0; i < 12; i++) Frame(view, config, held, default);
            view.OnEvent(new SimEvent(1, SimEventType.GrabStart, 1, Vec2.Zero, new Vec2(1f, 0f), 1f));
            Frame(view, config, ready, default);
            Assert.Greater(view.HeldShade, 0f, "잡힌 표시는 아직 사라지는 중");
            AssertRim(palette.gripReady, mesh, "연두가 위에 겹친다");
            for (int i = 1; i <= 28; i++) { ready.ActionTick = i; Frame(view, config, ready, default); }
            AssertRim(PaletteAsset.Scaled(palette.gripReady, .70f), mesh, "누르는 동안 같은 연두색의 어두운 지점");
            ready.ActionTick = 49;
            Frame(view, config, ready, default);
            AssertRim(palette.gripReady, mesh, "한 주기 후 다시 밝아진다");
            ready.RestartAction(ActionState.Idle);
            Frame(view, config, ready, default);
            AssertRim(palette.ink, mesh, "손을 떼면 원래 외곽선");
        });
    }
}
