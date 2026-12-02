using System;
using System.Text;
using Knockbox.Simulation;
using NUnit.Framework;

namespace Knockbox.Tests.EditMode
{
    /// <summary>
    /// 2026-12-03 박힘 피해 규칙(RuleSet.ThrowSlamOnly): 던진 힘으로 벽·바닥·장외에 박힐 때만 거리와 상관없이 한 번 피해를 준다.
    /// 던지기·착지·튕김·두 번째 충돌·상자·구조물은 피해 0이다. 점프·뒤로 걷기를 회피로 따로 판정하지 않는다.
    /// </summary>
    public class ThrowSlamTests
    {
        const float Floor = 0f;

        static SimConfig Config(bool destruct, bool slam = true)
        {
            var combat = BrawlParams.Combat(CombatParams.Default, revisedBalance: true, grip: true);
            var rules = RuleSet.Brawl;
            if (destruct)
            {
                combat.Destruct = DestructParams.Default;
                combat.Rescue = BoundaryRescueParams.Default;
                rules.LandThrowsAtTopBoundary = true;
            }
            rules.ThrowSlamOnly = slam;
            return new SimConfig(MovementParams.Default, BrawlParams.Match(MatchParams.Default), combat, rules);
        }

        /// <summary>바닥·좌우 벽·천장이 닫힌 방. middleWall이면 시작 위치 바로 오른쪽(x 2~3)에 벽이 하나 더 있다.</summary>
        static ArenaDef Room(bool middleWall)
        {
            var boxes = new System.Collections.Generic.List<ArenaBox>
            {
                new ArenaBox(TerrainKind.Solid, -16f, -9f, 16f, Floor),
                new ArenaBox(TerrainKind.Solid, -16f, -9f, -15f, 9f),
                new ArenaBox(TerrainKind.Solid, 15f, -9f, 16f, 9f),
                new ArenaBox(TerrainKind.Solid, -16f, 8f, 16f, 9f),
            };
            if (middleWall) boxes.Add(new ArenaBox(TerrainKind.Solid, 2f, Floor, 3f, 4f));
            return new ArenaDef("Slam_room", boxes.ToArray(), new Vec2(-1f, Floor), new Vec2(0.5f, Floor));
        }

        /// <summary>경계 튕김 맵(BoundaryTests.Open과 같은 테두리, 바닥 발판만 넓게).</summary>
        static ArenaDef Open()
        {
            var sb = new StringBuilder("name: Open\nboundary: true\n---\n");
            for (int r = 0; r < 20; r++)
            {
                for (int c = 0; c < 36; c++)
                {
                    bool border = r == 0 || r == 19 || c == 0 || c == 35;
                    char ch = border ? '#' : r == 16 && c >= 2 && c <= 33 ? '#' : r == 15 && c == 14 ? '1' : r == 15 && c == 21 ? '2' : '.';
                    sb.Append(ch);
                }
                sb.Append('\n');
            }
            return ArenaParser.Parse(sb.ToString(), requireSymmetry: false);
        }

        static InputFrame Aim(InputButtons b, int aim) => new InputFrame(0, 0, b, AimDirections.Encode(aim));

        /// <summary>
        /// 0번이 1번을 잡아 throwAim 쪽으로 던지고 150틱 동안 1번의 체력 변화를 기록한다.
        /// 반환: 체력이 줄어든 횟수와 줄어든 합.
        /// </summary>
        static (int drops, int total, SimWorld world) ThrowAndWatch(SimConfig config, ArenaDef arena, float x0, float floorTop,
            Func<int, FighterState, InputFrame> victim, int throwAim = 0)
        {
            if (config.Combat.Destruct.Enabled) arena = TerrainDestruction.PrepareArena(arena, config);
            float y = floorTop + config.HalfBody;
            var w = new SimWorld(config, arena, SimState.CreateRound(config, arena, 1, new Vec2(x0, y), new Vec2(x0 + 1.3f, y), MatchPhase.Fighting));
            w.Step(Aim(InputButtons.Grab, 0), default);
            w.Step(Aim(InputButtons.None, 0), default);
            for (int i = 0; i < 20 && w.State.Fighter0.Action != ActionState.Holding; i++) w.Step(Aim(InputButtons.None, 0), default);
            Assert.AreEqual(ActionState.Holding, w.State.Fighter0.Action, "잡기 성공");
            w.Step(Aim(InputButtons.Grab, throwAim), default);
            Assert.AreEqual(ActionState.Thrown, w.State.Fighter1.Action, "던지기 성공");
            Assert.AreEqual(config.Combat.MaxHealth, w.State.Fighter1.Health, "던지기 자체는 피해 0");
            int drops = 0, total = 0, hp = w.State.Fighter1.Health;
            for (int t = 0; t < 150; t++)
            {
                w.Step(Aim(InputButtons.None, throwAim), victim(t, w.State.Fighter1));
                int now = w.State.Fighter1.Health;
                if (now < hp) { drops++; total += hp - now; }
                hp = now;
            }
            return (drops, total, w);
        }

        static InputFrame Idle(int t, FighterState f) => default;
        static InputFrame Jump(int t, FighterState f) =>
            f.InMovementState ? new InputFrame(0, 0, (t & 1) == 0 ? InputButtons.Jump : InputButtons.None, 0) : default;
        static InputFrame HoldBack(int t, FighterState f) => f.InMovementState ? new InputFrame(-1, 0, InputButtons.None, 0) : default;

        static Func<int, FighterState, InputFrame> Victim(string kind) =>
            kind == "jump" ? Jump : kind == "back" ? HoldBack : (Func<int, FighterState, InputFrame>)Idle;

        [TestCase(true, -1.3f, "idle", 0, TestName = "Slam_NearWall")]
        [TestCase(false, -12f, "idle", 0, TestName = "Slam_FarWall")]
        [TestCase(false, -12f, "jump", 0, TestName = "Slam_FarWall_VictimJumps")]
        [TestCase(false, -12f, "back", 0, TestName = "Slam_FarWall_VictimHoldsBack")]
        [TestCase(false, -13f, "idle", 3, TestName = "Slam_FarWall_UpAngle")]
        [TestCase(false, -13f, "jump", 3, TestName = "Slam_FarWall_UpAngle_VictimJumps")]
        [TestCase(false, -1.3f, "idle", 48, TestName = "Slam_ThrowIntoFloor")]
        public void ThrowIntoWallOrFloor_DealsSlamDamageExactlyOnce(bool middleWall, float x0, string victim, int aim)
        {
            var config = Config(false);
            var (drops, total, _) = ThrowAndWatch(config, Room(middleWall), x0, Floor, Victim(victim), aim);
            Assert.AreEqual(1, drops, "피해는 한 번");
            Assert.AreEqual(config.Combat.FixedDamage.Slam, total, "거리와 상관없이 같은 피해");
        }

        [Test]
        public void ThrowIntoBreakableWall_DealsSlamDamageOnce_AndFragmentsDealNothing()
        {
            var config = Config(true);
            var (drops, total, _) = ThrowAndWatch(config, Room(true), -1.3f, Floor, Idle);
            Assert.AreEqual(1, drops);
            Assert.AreEqual(config.Combat.FixedDamage.Slam, total);
        }

        [Test]
        public void ThrowIntoSideBoundary_DealsSlamDamageInsteadOfBoundaryDamage()
        {
            var config = Config(true);
            var arena = Open();
            var (drops, total, _) = ThrowAndWatch(config, arena, 6f, arena.SpawnFoot0.Y, Idle);
            Assert.AreEqual(1, drops);
            Assert.AreEqual(config.Combat.FixedDamage.Slam, total, "던져서 장외에 박히면 장외 피해(5) 대신 박힘 피해 한 번");
        }

        [Test]
        public void OrdinaryBoundaryContact_KeepsBoundaryDamage()
        {
            var config = Config(true);
            var arena = Open();
            float x = arena.BoundaryHalfWidth - config.HalfBody - .05f;
            var w = TestWorlds.CreateAt(new Vec2(-6f, 2f), new Vec2(x, 2f), config, arena);
            w.State.Fighter1.Velocity = new Vec2(12f, 0f);
            w.Step(default, default);
            Assert.AreEqual(config.Combat.MaxHealth - config.Combat.Rescue.Damage, w.State.Fighter1.Health);
        }

        [Test]
        public void OldRule_StillUsesPreviousDamageOnTheFarWall()
        {
            // 규칙이 꺼진 설정(예전 기록)은 예전 피해 그대로: 먼 벽에서는 착지 피해만 받는다.
            var config = Config(false, slam: false);
            var (drops, total, _) = ThrowAndWatch(config, Room(false), -12f, Floor, Idle);
            Assert.AreEqual(1, drops);
            Assert.AreEqual(config.Combat.Grab.ThrowDamage, total);
        }

        static SimConfig PropConfig(bool slam)
        {
            var rules = RuleSet.Brawl;
            rules.ThrowSlamOnly = slam;
            return new SimConfig(MovementParams.Default, MatchParams.Default, CombatParams.Default, rules);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void BoxHit_DealsNoDamageUnderSlamRule(bool slam)
        {
            var config = PropConfig(slam);
            float half = config.HalfBody;
            var first = new PropDef { Kind = PropKind.LooseBox, Center = new Vec2(0f, 3f), HalfSize = new Vec2(.5f, 1f), AnchorProp = -1 };
            var second = new PropDef { Kind = PropKind.LooseBox, Center = new Vec2(1f + 1.5f * half, 3f), HalfSize = first.HalfSize, AnchorProp = -1 };
            var arena = BoundaryTests.Open().WithProps(new[] { first, second });
            var w = TestWorlds.CreateAt(new Vec2(.25f, 3f), new Vec2(12f, 3f), config, arena);
            PropState.Get(ref w.State.Props, 1).Velocity = new Vec2(-24f, 0f);
            var snapshot = w.State;
            PropInteraction.Resolve(ref w.State, arena, config, snapshot.Fighter0, snapshot.Fighter1, false, false, w.Events, w.PropScratch);
            Assert.AreEqual(1, w.Events.Count);
            Assert.AreEqual(SimEventType.BoxHit, w.Events[0].Type);
            Assert.AreEqual(ActionState.Hitstun, w.State.Fighter0.Action, "밀림·경직은 그대로");
            if (slam)
            {
                Assert.AreEqual(0f, w.Events[0].Strength);
                Assert.AreEqual(config.Combat.MaxHealth, w.State.Fighter0.Health);
            }
            else
                Assert.Less(w.State.Fighter0.Health, config.Combat.MaxHealth);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void StructureHit_DealsNoDamageUnderSlamRule(bool slam)
        {
            var config = PropConfig(slam);
            var block = new PropDef { Kind = PropKind.Hanging, Group = 0, Center = new Vec2(0f, 3f), HalfSize = new Vec2(1f, 0.5f), HasAnchor = true, Anchor = new Vec2(0f, 8f), AnchorProp = -1 };
            var arena = BoundaryTests.Open().WithProps(new[] { block });
            var w = TestWorlds.CreateAt(new Vec2(2.2f, 3f), new Vec2(14f, -8f), config, arena);
            ref var body = ref PropState.Get(ref w.State.Props, 0);
            body.Velocity = new Vec2(16f, 0f);
            body.SleepTicks = 0;
            bool found = false;
            for (int t = 0; t < 10 && !found; t++)
            {
                w.Step(default, default);
                for (int e = 0; e < w.Events.Count; e++)
                {
                    if (w.Events[e].Type != SimEventType.PropHit) continue;
                    found = true;
                    if (slam) Assert.AreEqual(0f, w.Events[e].Strength);
                }
            }
            Assert.IsTrue(found, "구조물이 캐릭터를 침");
            Assert.AreEqual(ActionState.Hitstun, w.State.Fighter0.Action);
            if (slam) Assert.AreEqual(config.Combat.MaxHealth, w.State.Fighter0.Health);
            else Assert.Less(w.State.Fighter0.Health, config.Combat.MaxHealth);
        }

        [Test]
        public void RuleSet_FormatRoundTripsTheSlamFlag()
        {
            var rules = RuleSet.Brawl;
            rules.LandThrowsAtTopBoundary = true;
            rules.ThrowSlamOnly = true;
            string text = rules.Format();
            StringAssert.EndsWith(" throw-slam", text);
            Assert.IsTrue(RuleSet.TryParse(text, out var parsed));
            Assert.IsTrue(parsed.ThrowSlamOnly);
            Assert.IsTrue(parsed.LandThrowsAtTopBoundary);
            Assert.AreEqual(text, parsed.Format());
            rules.ThrowSlamOnly = false;
            StringAssert.DoesNotContain("throw-slam", rules.Format());
            Assert.IsTrue(RuleSet.TryParse(rules.Format(), out parsed));
            Assert.IsFalse(parsed.ThrowSlamOnly);
        }

        [Test]
        public void ConfigChecksum_ChangesOnlyWhenTheSlamFlagIsOn()
        {
            var off = Config(true, slam: false);
            var on = Config(true, slam: true);
            Assert.AreNotEqual(off.ComputeChecksum(), on.ComputeChecksum());
            var rules = RuleSet.Brawl;
            rules.LandThrowsAtTopBoundary = true;
            Assert.AreEqual(off.ComputeChecksum(), new SimConfig(off.Movement, off.Match, off.Combat, rules).ComputeChecksum(),
                "꺼진 규칙은 예전 설정 체크섬 그대로");
        }

        [Test]
        public void FixedDamage_DefaultsAreTheAgreedValues()
        {
            // 2026-12-03 사용자 결정: 박힘 12, 박치기 1단 6·2단 8·3단 12, 파편 8.
            var d = FixedDamageParams.Default;
            Assert.AreEqual(12, d.Slam);
            Assert.AreEqual(6, d.ForLungeStage(1));
            Assert.AreEqual(8, d.ForLungeStage(2));
            Assert.AreEqual(12, d.ForLungeStage(3));
            Assert.AreEqual(-1, d.ForLungeStage(0), "단계 없는 돌진은 고정값 없음");
            Assert.AreEqual(8, d.Fragment);
            Assert.AreEqual(d.Slam, CombatParams.Default.FixedDamage.Slam);
        }

        struct LungeResult
        {
            public int HealthLoss, Stage, Hitstop, Stun;
            public float Impact;
            public Vec2 Velocity;
        }

        /// <summary>0번이 hold틱 동안 박치기를 모았다가 떼어 gap만큼 떨어진 1번을 친다. 첫 명중의 결과.</summary>
        static LungeResult LungeAt(SimConfig config, int hold, float gap)
        {
            var arena = Room(false);
            float y = Floor + config.HalfBody;
            float x0 = -8f, x1 = x0 + config.Movement.BodySize + gap;
            var w = new SimWorld(config, arena, SimState.CreateRound(config, arena, 1, new Vec2(x0, y), new Vec2(x1, y), MatchPhase.Fighting));
            for (int t = 0; t < hold + 60; t++)
            {
                int hp = w.State.Fighter1.Health;
                w.Step(Aim(t < hold ? InputButtons.Charge : InputButtons.None, 0), default);
                for (int e = 0; e < w.Events.Count; e++)
                {
                    if (w.Events[e].Type != SimEventType.Hit || w.Events[e].Fighter != 1) continue;
                    var f = w.State.Fighter1;
                    return new LungeResult
                    {
                        HealthLoss = hp - f.Health, Stage = w.State.Fighter0.LungeStage, Hitstop = f.HitstopTicks, Stun = f.StunTicks,
                        Impact = w.Events[e].Strength, Velocity = f.Velocity,
                    };
                }
            }
            Assert.Fail("박치기가 맞지 않음");
            return default;
        }

        [TestCase(16, 0.3f, 1)]
        [TestCase(16, 2f, 1)]
        [TestCase(30, 0.3f, 2)]
        [TestCase(30, 2f, 2)]
        [TestCase(50, 0.3f, 3)]
        [TestCase(50, 2f, 3)]
        public void LungeDamage_IsFixedPerStage_AndKeepsTheSpeedBasedFeel(int hold, float gap, int stage)
        {
            var slamConfig = Config(false);
            var now = LungeAt(slamConfig, hold, gap);
            var before = LungeAt(Config(false, slam: false), hold, gap);
            Assert.AreEqual(stage, now.Stage, "출발 단계");
            Assert.AreEqual(slamConfig.Combat.FixedDamage.ForLungeStage(stage), now.HealthLoss, "거리와 상관없이 단계 고정 피해");
            Assert.AreNotEqual(now.HealthLoss, before.HealthLoss, "예전 규칙은 속도로 계산한 피해");
            Assert.AreEqual(before.HealthLoss, (int)now.Impact, "Hit 사건 세기(연출)는 예전 피해와 같은 타격 세기");
            Assert.AreEqual(before.Hitstop, now.Hitstop, "히트스탑 그대로");
            Assert.AreEqual(before.Stun, now.Stun, "경직 그대로");
            Assert.AreEqual(before.Velocity.X, now.Velocity.X, 1e-4f, "밀려나는 힘 그대로");
            Assert.AreEqual(before.Velocity.Y, now.Velocity.Y, 1e-4f, "밀려나는 힘 그대로");
        }

        [Test]
        public void SlamState_IsHashedOnlyWhileArmed()
        {
            var w = TestWorlds.CreateAt(new Vec2(-3f, 1f), new Vec2(3f, 1f), Config(false));
            uint before = w.State.ComputeChecksum();
            w.State.Fighter1.SlamDirection = new Vec2(1f, 0f);
            Assert.AreNotEqual(before, w.State.ComputeChecksum());
            w.State.Fighter1.SlamDirection = Vec2.Zero;
            Assert.AreEqual(before, w.State.ComputeChecksum());
        }
    }
}
