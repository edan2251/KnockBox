using Knockbox.Game;
using Knockbox.Simulation;
using NUnit.Framework;

namespace Knockbox.Tests.EditMode
{
    /// <summary>
    /// 파워업 카드 효과의 판정 검사(2026-12-08 카드 개발 2단계~). 카드 뽑기·지급 흐름은 CardCollectionFlowTests가 맡고,
    /// 여기서는 보유 장수(0·1·2장)에 따른 판정 차이와 그 전 설정에 효과가 없는지를 본다.
    /// </summary>
    public class CardEffectTests
    {
        const float Floor = -8f;

        /// <summary>Main과 같은 조작·규칙(슬라임 조작, 보로노이 칸 파괴, 커서 들기, 박힘 피해 규칙) + 파워업 카드.</summary>
        static SimConfig PowerConfig(bool cursorCarry = true, bool power = true)
        {
            var combat = BrawlParams.Combat(CombatParams.Default, revisedBalance: true, grip: true, slime: true, grabRevision: true);
            combat.Destruct = DestructParams.Default;
            combat.Destruct.Cells = true;
            combat.Destruct.CursorCarry = cursorCarry;
            combat.Rescue = BoundaryRescueParams.Default;
            var rules = RuleSet.Brawl;
            rules.ReleaseGrabAtBoundary = rules.Switches.GrabEnabled;
            rules.LandThrowsAtTopBoundary = true;
            rules.ThrowSlamOnly = true;
            var config = new SimConfig(BrawlParams.Movement(MovementParams.Default), BrawlParams.Match(MatchParams.Default), combat, rules);
            return CardCollectionRules.Apply(config, cardDraft: true, powerCards: power);
        }

        /// <summary>
        /// 싹쓸이 규칙 검사용: 반경을 예전 기본값(1장 2·2장 3)으로 둔다. 2026-12-08 사용자 요청으로 기본 반경을 원래 잡기 거리 수준으로
        /// 줄였지만, 360도·벽 막힘·놓기 같은 규칙은 수치와 무관해 넓은 반경의 배치를 그대로 쓴다. 기본값은 SweepGrab_DefaultRadius_… 가 본다.
        /// </summary>
        static SimConfig WideSweep(SimConfig config)
        {
            var combat = config.Combat;
            combat.PowerCards.SweepRadius1 = 2f;
            combat.PowerCards.SweepRadius2 = 3f;
            return new SimConfig(config.Movement, config.Match, combat, config.Rules, config.Augments);
        }

        /// <summary>바닥(y −8 아래), 양옆 벽, 천장, 그리고 x 2~3에 바닥부터 y −3까지 얇은 벽.</summary>
        static ArenaDef WallArena(SimConfig config, bool wall = true)
        {
            var boxes = new System.Collections.Generic.List<ArenaBox>
            {
                new ArenaBox(TerrainKind.Solid, -16f, -9f, 16f, Floor),
                new ArenaBox(TerrainKind.Solid, -16f, -9f, -15f, 9f),
                new ArenaBox(TerrainKind.Solid, 15f, -9f, 16f, 9f),
                new ArenaBox(TerrainKind.Solid, -16f, 8f, 16f, 9f),
            };
            if (wall)
                boxes.Add(new ArenaBox(TerrainKind.Solid, 2f, Floor, 3f, -3f));
            return TerrainDestruction.PrepareArena(new ArenaDef("card_effect_test", boxes.ToArray(), new Vec2(-1f, Floor), new Vec2(0.5f, Floor)), config);
        }

        static SimWorld World(SimConfig config, ArenaDef arena, float x0, float x1)
        {
            float y = Floor + config.HalfBody;
            return TestWorlds.CreateAt(new Vec2(x0, y), new Vec2(x1, y), config, arena);
        }

        static AugmentState Held(params int[] ids)
        {
            var held = new AugmentState();
            foreach (int id in ids) held.Add(id);
            return held;
        }

        static AugmentState Cards(int card, int stacks) =>
            stacks == 2 ? Held(card, card) : stacks == 1 ? Held(card) : default;

        static int Count(SimWorld w, SimEventType type, int fighter)
        {
            int n = 0;
            for (int e = 0; e < w.Events.Count; e++)
                if (w.Events[e].Type == type && w.Events[e].Fighter == fighter) n++;
            return n;
        }

        // 거대화(1008) ----------------------------------------------------------------------------------------

        struct Run
        {
            public float TopSpeed, ReachTick, StopDistance, FallSpeed, JumpPeak;
        }

        /// <summary>선수 0이 땅에서 오른쪽으로 40틱 달린 뒤 손을 떼고 멈춘다. 그다음 높은 곳에서 떨어지고, 땅에서 점프한다.</summary>
        static Run Move(int giant)
        {
            var config = PowerConfig();
            var arena = WallArena(config, wall: false);
            var w = World(config, arena, -13f, 12f);
            w.State.Fighter0.Augments = Cards(CardCollectionRules.Giant, giant);
            for (int i = 0; i < 10; i++) w.Step(default, default);
            var run = new Run { ReachTick = -1 };
            var right = new InputFrame(1, 0, InputButtons.None);
            float[] speeds = new float[40];
            for (int i = 0; i < 40; i++)
            {
                w.Step(right, default);
                speeds[i] = w.State.Fighter0.Velocity.X;
                run.TopSpeed = SimMath.Max(run.TopSpeed, speeds[i]);
            }
            for (int i = 0; i < 40; i++)
                if (run.ReachTick < 0 && speeds[i] >= run.TopSpeed - 1e-4f) run.ReachTick = i;
            float released = w.State.Fighter0.Position.X;
            for (int i = 0; i < 60; i++) w.Step(default, default);
            Assert.AreEqual(0f, w.State.Fighter0.Velocity.X, 1e-4f, "손을 떼면 멈춤");
            run.StopDistance = w.State.Fighter0.Position.X - released;

            // 떨어지기: 높은 곳(바닥 위 10)에서 정지 상태로 놓고 12틱 뒤 낙하 속도.
            w.State.Fighter0.Position = new Vec2(-6f, Floor + 10f);
            w.State.Fighter0.Velocity = Vec2.Zero;
            w.State.Fighter0.Grounded = false;
            w.State.Fighter0.RestartAction(ActionState.Airborne);
            for (int i = 0; i < 12; i++) w.Step(default, default);
            run.FallSpeed = -w.State.Fighter0.Velocity.Y;
            for (int i = 0; i < 120 && !w.State.Fighter0.Grounded; i++) w.Step(default, default);
            Assert.IsTrue(w.State.Fighter0.Grounded);
            for (int i = 0; i < 10; i++) w.Step(default, default);

            // 점프: 점프 키를 계속 누른 채 가장 높은 곳.
            float ground = w.State.Fighter0.Position.Y;
            var jump = new InputFrame(0, 0, InputButtons.Jump);
            for (int i = 0; i < 90; i++)
            {
                w.Step(jump, default);
                run.JumpPeak = SimMath.Max(run.JumpPeak, w.State.Fighter0.Position.Y - ground);
            }
            return run;
        }

        [Test]
        public void Giant_Weight_SlowerRunAndAccel_LongerSlide_FasterFall_SameJumpHeight()
        {
            var p = PowerCardParams.Default;
            var r0 = Move(0);
            var r1 = Move(1);
            var r2 = Move(2);
            TestContext.WriteLine($"top {r0.TopSpeed}/{r1.TopSpeed}/{r2.TopSpeed} reach {r0.ReachTick}/{r1.ReachTick}/{r2.ReachTick} " +
                                  $"stop {r0.StopDistance}/{r1.StopDistance}/{r2.StopDistance} fall {r0.FallSpeed}/{r1.FallSpeed}/{r2.FallSpeed} jump {r0.JumpPeak}/{r1.JumpPeak}/{r2.JumpPeak}");
            Assert.AreEqual(r0.TopSpeed * p.GiantRunSpeed1, r1.TopSpeed, 1e-3f, "1장 최고 속도");
            Assert.AreEqual(r0.TopSpeed * p.GiantRunSpeed2, r2.TopSpeed, 1e-3f, "2장 최고 속도");
            Assert.Less(r0.ReachTick, r1.ReachTick, "가속이 느려 최고 속도에 늦게 닿음");
            Assert.Less(r1.ReachTick, r2.ReachTick);
            Assert.Greater(r1.StopDistance, r0.StopDistance, "감속이 느려 더 미끄러짐");
            Assert.Greater(r2.StopDistance, r1.StopDistance);
            Assert.Greater(r1.FallSpeed, r0.FallSpeed, "더 빨리 떨어짐");
            Assert.Greater(r2.FallSpeed, r1.FallSpeed);
            Assert.AreEqual(r0.JumpPeak, r1.JumpPeak, 1e-4f, "점프 높이는 그대로");
            Assert.AreEqual(r0.JumpPeak, r2.JumpPeak, 1e-4f, "점프 높이는 그대로");
        }

        /// <summary>선수 0이 3단 박치기로 가만히 선 선수 1을 친다. 맞은 틱의 선수 1 속도와 경직.</summary>
        static (Vec2 velocity, int stun) LungeHit(int giant)
        {
            var config = PowerConfig();
            var arena = WallArena(config, wall: false);
            var w = World(config, arena, -10f, -10f + config.HalfBody * 2f + 0.6f);
            w.State.Fighter1.Augments = Cards(CardCollectionRules.Giant, giant);
            for (int i = 0; i < 5; i++) w.Step(default, default);
            ref var s = ref w.State;
            s.Fighter0.RestartAction(ActionState.Lunge);
            s.Fighter0.LungeStage = 3;
            s.Fighter0.Velocity = new Vec2(config.Combat.Grip.Stage3Speed, 0f);
            s.Fighter0.Facing = 1;
            for (int i = 0; i < 20; i++)
            {
                w.Step(default, default);
                if (Count(w, SimEventType.Hit, 1) > 0)
                    return (w.State.Fighter1.Velocity, w.State.Fighter1.StunTicks);
            }
            Assert.Fail("박치기가 맞지 않음");
            return default;
        }

        [Test]
        public void Giant_TakesLessKnockback_FromLungeAndFragment_StunUnchanged()
        {
            var p = PowerCardParams.Default;
            var h0 = LungeHit(0);
            var h1 = LungeHit(1);
            var h2 = LungeHit(2);
            float k0 = SimMath.Length(h0.velocity);
            Assert.Greater(k0, 1f);
            Assert.AreEqual(k0 * p.GiantKnockback1, SimMath.Length(h1.velocity), k0 * 1e-4f, "박치기 1장");
            Assert.AreEqual(k0 * p.GiantKnockback2, SimMath.Length(h2.velocity), k0 * 1e-4f, "박치기 2장");
            Assert.AreEqual(h0.stun, h1.stun, "경직은 원래 넉백으로");
            Assert.AreEqual(h0.stun, h2.stun);

            // 파편 명중(투사체): 같은 넉백 14에 날아가는 속도만 줄어든다.
            var config = PowerConfig();
            var events = new SimEventBuffer();
            float[] speeds = new float[3];
            int[] stuns = new int[3];
            for (int n = 0; n < 3; n++)
            {
                var f = new FighterState { Health = 100, Augments = Cards(CardCollectionRules.Giant, n) };
                FighterCombat.ProjectileHit(ref f, 1, 6, new Vec2(1f, 0f), 14f, Vec2.Zero, config, 0, events, 8);
                speeds[n] = f.Velocity.X;
                stuns[n] = f.StunTicks;
            }
            Assert.AreEqual(14f, speeds[0], 1e-4f);
            Assert.AreEqual(14f * p.GiantKnockback1, speeds[1], 1e-4f);
            Assert.AreEqual(14f * p.GiantKnockback2, speeds[2], 1e-4f);
            Assert.AreEqual(stuns[0], stuns[2], "경직은 원래 넉백으로");
        }

        [Test]
        public void Giant_OldConfigsAndNoCards_KeepExactMovementAndKnockback()
        {
            // 파워업 카드가 꺼진 설정: 거대화 번호를 들고 있어도(상태를 직접 넣음) 효과가 없다.
            var old = PowerConfig(power: false);
            Assert.IsFalse(old.Match.PowerCards);
            var giant = Cards(CardCollectionRules.Giant, 2);
            var scratch = default(MovementParams);
            ref readonly var m = ref Augments.Movement(giant, old, ref scratch);
            Assert.AreEqual(old.Movement.MaxRunSpeed, m.MaxRunSpeed);
            Assert.AreEqual(old.Movement.GroundAccel, m.GroundAccel);
            Assert.AreEqual(old.Movement.FallGravityMultiplier, m.FallGravityMultiplier);
            Assert.AreEqual(1f, Augments.KnockbackScale(giant, old));
            Assert.AreEqual(0, Augments.MinedShards(Cards(CardCollectionRules.ShardMining, 2), old));
            Assert.AreEqual(1f, Augments.ShotSpeedScale(Cards(CardCollectionRules.SwellingShard, 2), old));
            Assert.AreEqual(1f, Augments.ShotScale(Cards(CardCollectionRules.SwellingShard, 2), 600, old));
            Assert.AreEqual(0, Augments.ShotDamageBonus(Cards(CardCollectionRules.SwellingShard, 2), 600, old));
            // 파워업 설정에서 카드가 없으면 설정 값 그대로.
            var power = PowerConfig();
            ref readonly var none = ref Augments.Movement(default, power, ref scratch);
            Assert.AreEqual(power.Movement.MaxRunSpeed, none.MaxRunSpeed);
            Assert.AreEqual(1f, Augments.KnockbackScale(default, power));
        }

        // 파편 채굴(1003) -------------------------------------------------------------------------------------

        static int Live(in TerrainState t)
        {
            int n = 0;
            for (int i = 0; i < TerrainState.FragmentCapacity; i++)
                if (t.GetFragment(i).Mode != FragmentMode.None) n++;
            return n;
        }

        /// <summary>선수 0이 얇은 벽(x 2) 앞에서 오른쪽으로 3단 박치기를 하고 150틱(멈춘 조각이 잠들 만큼). 그동안 선수 0이 만든 조각 수.</summary>
        static int MineInto(SimWorld w, int stage = 3)
        {
            var g = w.Config.Combat.Grip;
            ref var s = ref w.State;
            s.Fighter0.Position = new Vec2(2f - w.Config.HalfBody - 0.25f, Floor + w.Config.HalfBody);
            s.Fighter0.RestartAction(ActionState.Lunge);
            s.Fighter0.LungeStage = (byte)stage;
            s.Fighter0.Velocity = new Vec2(stage == 3 ? g.Stage3Speed : g.Stage2Speed, 0f);
            s.Fighter0.Facing = 1;
            s.Fighter0.HitstopTicks = 0;
            s.Fighter0.Grounded = true;
            s.Terrain.Cooldown0 = 0;
            int spawned = 0, breaks = 0;
            for (int i = 0; i < 150; i++)
            {
                w.Step(default, default);
                spawned += Count(w, SimEventType.FragmentSpawn, 0);
                breaks += Count(w, SimEventType.TerrainBreak, 0);
            }
            if (stage == 3)
                Assert.Greater(breaks, 0, "3단 박치기가 벽을 떼어 냄");
            return spawned;
        }

        [TestCase(0, 0)]
        [TestCase(1, 1)]
        [TestCase(2, 2)]
        public void ShardMining_Stage3Break_SpawnsOneShardPerStack_OncePerLunge(int stacks, int expected)
        {
            var config = PowerConfig();
            var arena = WallArena(config);
            var w = World(config, arena, -10f, -12f);
            w.State.Fighter0.Augments = Cards(CardCollectionRules.ShardMining, stacks);
            // 얇은 벽은 3단이 한 칸만 떼어 낸다: 1장은 그 칸 하나, 2장은 그 칸을 반으로 갈라 둘.
            Assert.AreEqual(expected, MineInto(w), "한 칸만 떼어 내면 1장 1개·2장 2개");
            Assert.AreEqual(expected, Live(w.State.Terrain), "채굴 파편은 멈춰 잠든 뒤에도 남아 있다(구멍에 끼어 부서지지 않음)");
            for (int i = 0; i < TerrainState.FragmentCapacity; i++)
            {
                var f = w.State.Terrain.GetFragment(i);
                if (f.Mode == FragmentMode.None) continue;
                // 떼어 낸 보로노이 칸 모양 그대로이고, 박치기한 쪽(벽 왼쪽)으로 나온다.
                Assert.GreaterOrEqual(f.VertexCount, 3);
                Assert.Less(PropState.At(w.State.Props, arena.FragmentBody(i)).Position.X, 2f, "박치기한 쪽으로 나옴");
            }
            // 2단은 지형을 떼어 내지 않으므로 채굴도 없다.
            var w2 = World(config, WallArena(config), -10f, -12f);
            w2.State.Fighter0.Augments = Cards(CardCollectionRules.ShardMining, 2);
            Assert.AreEqual(0, MineInto(w2, 2), "2단은 채굴 없음");
        }

        /// <summary>두꺼운 벽(x 2~7)의 높이 y에 3단 박치기. 부순 틱의 (조각 수, 최소 넓이 이상인 떼어 낸 칸 수, 떼어 낸 넓이).</summary>
        static (int shards, int cells, float area) MineThick(int stacks, float y)
        {
            var config = PowerConfig();
            var boxes = new[]
            {
                new ArenaBox(TerrainKind.Solid, -16f, -9f, 16f, Floor),
                new ArenaBox(TerrainKind.Solid, -16f, -9f, -15f, 9f),
                new ArenaBox(TerrainKind.Solid, 15f, -9f, 16f, 9f),
                new ArenaBox(TerrainKind.Solid, -16f, 8f, 16f, 9f),
                new ArenaBox(TerrainKind.Solid, 2f, Floor, 7f, 0f),
            };
            var arena = TerrainDestruction.PrepareArena(new ArenaDef("card_effect_thick", boxes, new Vec2(-1f, Floor), new Vec2(0.5f, Floor)), config);
            var w = World(config, arena, -10f, -12f);
            w.State.Fighter0.Augments = Cards(CardCollectionRules.ShardMining, stacks);
            var g = config.Combat.Grip;
            ref var s = ref w.State;
            s.Fighter0.Position = new Vec2(2f - config.HalfBody - 0.25f, y);
            s.Fighter0.RestartAction(ActionState.Lunge);
            s.Fighter0.LungeStage = 3;
            s.Fighter0.Velocity = new Vec2(g.Stage3Speed, 0f);
            s.Fighter0.Facing = 1;
            s.Fighter0.HitstopTicks = 0;
            s.Fighter0.Grounded = false;
            for (int i = 0; i < 20; i++)
            {
                w.Step(default, default);
                int shards = 0, cells = 0;
                float area = 0f;
                for (int e = 0; e < w.Events.Count; e++)
                {
                    var ev = w.Events[e];
                    if (ev.Type == SimEventType.TerrainBreak) area += ev.Strength;
                    if (ev.Type == SimEventType.FragmentSpawn) shards++;
                    if (ev.Type == SimEventType.FragmentDebris && ev.Fighter == SimEvent.NoFighter && ev.Strength >= config.Combat.Destruct.FragmentMinArea) cells++;
                }
                if (area > 0f)
                    return (shards, cells + shards, area);
            }
            Assert.Fail("3단 박치기가 두꺼운 벽을 떼어 내지 않음");
            return default;
        }

        [Test]
        public void ShardMining_EveryRemovedCellBecomesAShard_UpToMaximum()
        {
            var p = PowerCardParams.Default;
            // 칸 배치에 따라 한 번에 떼어 내는 칸 수가 달라, 여러 칸을 떼어 내는 높이를 고른다.
            float y = 0f;
            for (int k = 0; k < 14 && y == 0f; k++)
                if (MineThick(0, Floor + 1f + k * 0.5f).cells >= 2) y = Floor + 1f + k * 0.5f;
            Assert.AreNotEqual(0f, y, "여러 칸을 떼어 내는 높이가 있음");
            var none = MineThick(0, y);
            var one = MineThick(1, y);
            var two = MineThick(2, y);
            TestContext.WriteLine($"cells {none.cells}/{one.cells}/{two.cells} area {none.area}/{one.area}/{two.area} shards {none.shards}/{one.shards}/{two.shards}");
            Assert.GreaterOrEqual(none.cells, 2, "두꺼운 벽은 여러 칸을 떼어 냄");
            Assert.AreEqual(none.cells, two.cells, "카드는 떼어 내는 칸 수를 바꾸지 않음");
            Assert.AreEqual(0, none.shards);
            Assert.AreEqual(System.Math.Min(one.cells, p.MineShards1), one.shards, "1장: 칸마다 하나(최대 MineShards1)");
            Assert.AreEqual(System.Math.Min(two.cells, p.MineShards2), two.shards, "2장: 칸마다 하나(최대 MineShards2)");
        }

        [Test]
        public void ShardMining_OwnLungePassesThroughShardsInsteadOfSmashing()
        {
            for (int stacks = 0; stacks < 2; stacks++)
            {
                var config = PowerConfig();
                var arena = WallArena(config, wall: false);
                var w = World(config, arena, -10f, -12f);
                w.State.Fighter0.Augments = Cards(CardCollectionRules.ShardMining, stacks);
                ref var s = ref w.State;
                var f = new TerrainFragment { Mode = FragmentMode.Loose, Holder = -1, VertexCount = 4, Ticks = 100 };
                f.SetVertex(0, new Vec2(-.2f, -.2f));
                f.SetVertex(1, new Vec2(.2f, -.2f));
                f.SetVertex(2, new Vec2(.2f, .2f));
                f.SetVertex(3, new Vec2(-.2f, .2f));
                s.Terrain.SetFragment(0, f);
                ref var body = ref PropState.Get(ref s.Props, arena.FragmentBody(0));
                body = new PropBody { Position = new Vec2(-8.5f, Floor + config.HalfBody), Rotation = new Vec2(1f, 0f), LastToucher = -1 };
                TerrainDestruction.Sync(s, arena);
                s.Fighter0.RestartAction(ActionState.Lunge);
                s.Fighter0.LungeStage = 3;
                s.Fighter0.Velocity = new Vec2(config.Combat.Grip.Stage3Speed, 0f);
                s.Fighter0.Facing = 1;
                int smashes = 0;
                for (int i = 0; i < 20; i++)
                {
                    w.Step(default, default);
                    smashes += Count(w, SimEventType.FragmentSmash, 0);
                }
                if (stacks == 0)
                {
                    Assert.Greater(smashes, 0, "카드 없으면 3단 박치기가 조각을 부숨");
                    Assert.AreEqual(FragmentMode.None, w.State.Terrain.GetFragment(0).Mode);
                }
                else
                {
                    Assert.AreEqual(0, smashes, "채굴 카드: 자기 박치기는 조각을 부수지 않음");
                    Assert.AreEqual(FragmentMode.Loose, w.State.Terrain.GetFragment(0).Mode);
                    Assert.Greater(w.State.Fighter0.Position.X, -8f, "조각에 막히지 않고 지나감");
                }
            }
        }

        [Test]
        public void ShardMining_FullSlots_OldestRestingFragmentGivesWay()
        {
            var config = PowerConfig();
            var arena = WallArena(config);
            var w = World(config, arena, -10f, -12f);
            w.State.Fighter0.Augments = Cards(CardCollectionRules.ShardMining, 1);
            int slots = System.Math.Min(TerrainState.FragmentCapacity, arena.FragmentBodyCount);
            Assert.Greater(slots, 1);
            ref var s = ref w.State;
            // 모든 자리를 쉬는 정사각형 조각으로 채운다(왼쪽 바닥 위에 한 줄). 자리 3이 가장 오래 쉬었다.
            for (int i = 0; i < slots; i++)
            {
                var f = new TerrainFragment { Mode = FragmentMode.Loose, Holder = -1, VertexCount = 4, Ticks = (short)(i == 3 ? 900 : 100 + i) };
                f.SetVertex(0, new Vec2(-.2f, -.2f));
                f.SetVertex(1, new Vec2(.2f, -.2f));
                f.SetVertex(2, new Vec2(.2f, .2f));
                f.SetVertex(3, new Vec2(-.2f, .2f));
                s.Terrain.SetFragment(i, f);
                ref var body = ref PropState.Get(ref s.Props, arena.FragmentBody(i));
                body = new PropBody { Position = new Vec2(-14.5f + i * 0.5f, Floor + 0.2f), Rotation = new Vec2(1f, 0f), LastToucher = -1 };
            }
            TerrainDestruction.Sync(s, arena);
            Assert.AreEqual(1, MineInto(w));
            var mined = w.State.Terrain.GetFragment(3);
            Assert.AreNotEqual(FragmentMode.None, mined.Mode);
            Assert.Less((int)mined.Ticks, 200, "가장 오래 쉰 자리 3에 새 채굴 파편");
            for (int i = 0; i < slots; i++)
            {
                if (i == 3) continue;
                var f = w.State.Terrain.GetFragment(i);
                Assert.AreEqual(FragmentMode.Loose, f.Mode, "다른 조각은 그대로");
                Assert.AreEqual(4, f.VertexCount);
                Assert.GreaterOrEqual((int)f.Ticks, 250);
            }
        }

        /// <summary>
        /// 2026-12-08 사용자 피드백: 구멍(원래 지형 자리)으로 천천히 떨어지는 조각이 공중에서 부서졌다. 파워업 카드 경기는 정말 멈춘(잠든) 조각만 부순다.
        /// 그 전 설정은 예전 기준(느리면 부숨) 그대로다.
        /// </summary>
        [TestCase(true, true)]
        [TestCase(false, false)]
        public void Fragment_SlowlyFallingThroughHole_CrumblesOnlyInOldConfigs(bool power, bool survives)
        {
            var config = PowerConfig(power: power);
            var arena = WallArena(config);
            var w = World(config, arena, -10f, -12f);
            MineInto(w);
            ref var s = ref w.State;
            s.Fighter0.Position = new Vec2(-10f, Floor + config.HalfBody);
            s.Fighter0.Velocity = Vec2.Zero;
            for (int i = 0; i < TerrainState.FragmentCapacity; i++)
                Assert.AreEqual(FragmentMode.None, s.Terrain.GetFragment(i).Mode, "카드 없이 3단 박치기: 조각 없음");
            // 원래 벽 자리 중 뚫린 곳을 찾는다.
            var at = Vec2.Zero;
            bool found = false;
            for (int yi = 0; yi < 50 && !found; yi++)
                for (int xi = 0; xi < 5 && !found; xi++)
                {
                    var p = new Vec2(2.3f + xi * 0.1f, -3.4f - yi * 0.1f);
                    if (p.Y > Floor + 0.4f && !TerrainCollision.OverlapsSolid(p, 0.3f, arena)) { at = p; found = true; }
                }
            Assert.IsTrue(found, "3단 박치기가 벽에 구멍을 냄");
            var f = new TerrainFragment { Mode = FragmentMode.Loose, Holder = -1, VertexCount = 4, Ticks = 20 };
            f.SetVertex(0, new Vec2(-.2f, -.2f));
            f.SetVertex(1, new Vec2(.2f, -.2f));
            f.SetVertex(2, new Vec2(.2f, .2f));
            f.SetVertex(3, new Vec2(-.2f, .2f));
            s.Terrain.SetFragment(0, f);
            ref var body = ref PropState.Get(ref s.Props, arena.FragmentBody(0));
            body = new PropBody { Position = at, Rotation = new Vec2(1f, 0f), Velocity = new Vec2(0f, -1f), LastToucher = -1 };
            TerrainDestruction.Sync(s, arena);
            w.Step(default, default);
            Assert.AreEqual(survives, w.State.Terrain.GetFragment(0).Mode != FragmentMode.None, "느리게 떨어지는 조각");
            if (!power)
                return;
            // 파워업 설정: 구멍 바닥에 멈춰 잠들어도 생긴 지 RestCrumbleTicks가 지나야 부서진다.
            for (int i = 0; i < 120; i++) w.Step(default, default);
            var rest = w.State.Terrain.GetFragment(0);
            Assert.AreEqual(FragmentMode.Loose, rest.Mode, "잠들어도 아직 남음");
            Assert.IsTrue(PropPhysics.Asleep(PropState.At(w.State.Props, arena.FragmentBody(0)), config.Combat.Props), "구멍 바닥에 멈춤");
            int lived = rest.Ticks;
            for (int i = 0; i < config.Combat.PowerCards.RestCrumbleTicks; i++)
            {
                w.Step(default, default);
                if (w.State.Terrain.GetFragment(0).Mode == FragmentMode.None) break;
                lived++;
            }
            Assert.AreEqual(FragmentMode.None, w.State.Terrain.GetFragment(0).Mode, "오래 쉬면 부서짐");
            Assert.AreEqual(config.Combat.PowerCards.RestCrumbleTicks, lived, "RestCrumbleTicks에 부서짐");
        }

        // 팽창 파편(1004) -------------------------------------------------------------------------------------

        const float ShotHalf = .3f;

        /// <summary>선수 holder가 at에서 오른쪽으로 던진 조각(자리 0)을 놓는다. 실제 던지기(Launch)와 같은 몸 상태.</summary>
        static void PlaceShot(SimWorld w, Vec2 at, int holder)
        {
            ref var s = ref w.State;
            var arena = w.Arena;
            var f = new TerrainFragment { Mode = FragmentMode.Shot, Holder = (sbyte)holder, VertexCount = 4 };
            f.SetVertex(0, new Vec2(-ShotHalf, -ShotHalf));
            f.SetVertex(1, new Vec2(ShotHalf, -ShotHalf));
            f.SetVertex(2, new Vec2(ShotHalf, ShotHalf));
            f.SetVertex(3, new Vec2(-ShotHalf, ShotHalf));
            s.Terrain.SetFragment(0, f);
            ref var body = ref PropState.Get(ref s.Props, arena.FragmentBody(0));
            body = new PropBody
            {
                Position = at, Rotation = new Vec2(1f, 0f), Velocity = new Vec2(w.Config.Combat.Grab.ThrowSpeed, 0f), LastToucher = holder,
                SleepTicks = w.Config.Combat.Props.SleepTicks, HitCooldown0 = 2, HitCooldown1 = 2,
            };
            TerrainDestruction.Sync(s, arena);
        }

        [Test]
        public void SwellingShard_FliesAtThreeQuarterSpeed_AndGrowsInSteps()
        {
            var config = PowerConfig();
            var p = config.Combat.PowerCards;
            var one = Cards(CardCollectionRules.SwellingShard, 1);
            var two = Cards(CardCollectionRules.SwellingShard, 2);
            Assert.AreEqual(1f, Augments.ShotScale(one, 0, config));
            Assert.AreEqual(1f, Augments.ShotScale(one, p.SwellStepTicks1 - 1, config), "단계 전까지는 그대로");
            Assert.AreEqual(1f + p.SwellStepScale, Augments.ShotScale(one, p.SwellStepTicks1, config), 1e-5f, "한 단계");
            Assert.AreEqual(1f + 5f * p.SwellStepScale, Augments.ShotScale(one, 5 * p.SwellStepTicks1, config), 1e-5f, "상한 없이 계속");
            Assert.AreEqual(1f + 9f * p.SwellStepScale, Augments.ShotScale(one, 9 * p.SwellStepTicks1, config), 1e-5f);
            Assert.Less(p.SwellStepTicks2, p.SwellStepTicks1);
            Assert.AreEqual(1f, Augments.ShotScale(one, p.SwellStepTicks2, config));
            Assert.AreEqual(1f + p.SwellStepScale, Augments.ShotScale(two, p.SwellStepTicks2, config), 1e-5f, "2장은 더 빨리 커짐");
            Assert.AreEqual(3 * p.SwellStepDamage, Augments.ShotDamageBonus(one, 3 * p.SwellStepTicks1, config), "단계마다 피해");
            Assert.AreEqual(0, Augments.ShotDamageBonus(default, 600, config), "카드 없으면 0");

            var arena = WallArena(config, wall: false);
            float[] travelled = new float[2];
            for (int n = 0; n < 2; n++)
            {
                var w = World(config, arena, -13f, 13f);
                w.State.Fighter0.Augments = Cards(CardCollectionRules.SwellingShard, n);
                var start = new Vec2(-10f, Floor + 3f);
                PlaceShot(w, start, 0);
                for (int i = 0; i < 20; i++) w.Step(default, default);
                Assert.AreEqual(FragmentMode.Shot, w.State.Terrain.GetFragment(0).Mode, "아직 날아가는 중");
                travelled[n] = PropState.At(w.State.Props, arena.FragmentBody(0)).Position.X - start.X;
                float expected = n == 0 ? 1f : Augments.ShotScale(w.State.Fighter0.Augments, w.State.Terrain.GetFragment(0).Ticks, config);
                if (n == 1) Assert.Greater(expected, 1f);
                Assert.AreEqual(expected, TerrainDestruction.ShotScale(w.State, 0, config), 1e-5f, "판정·표시 크기 배율");
            }
            Assert.AreEqual(travelled[0] * p.SwellSpeed, travelled[1], 1e-3f, "던지는 속도 75%");
        }

        /// <summary>
        /// 던진 조각이 FlyTicks만큼 날았을 때 다음 틱 진로 바로 옆(위로 off)에 선수 1을 놓고 한 틱. 맞았는지와 체력 손실, 맞은 틱의 비행 틱.
        /// </summary>
        static (bool hit, int damage, int ticks) SideHit(int stacks, float off)
        {
            var config = PowerConfig();
            var arena = WallArena(config, wall: false);
            var w = World(config, arena, -13f, 13f);
            w.State.Fighter0.Augments = Cards(CardCollectionRules.SwellingShard, stacks);
            PlaceShot(w, new Vec2(-12f, Floor + 10f), 0);
            for (int i = 0; i < 60; i++)
            {
                var body = PropState.At(w.State.Props, arena.FragmentBody(0));
                if (w.State.Terrain.GetFragment(0).Ticks >= FlyTicks)
                {
                    ref var target = ref w.State.Fighter1;
                    target.Position = body.Position + body.Velocity * SimConfig.Dt + new Vec2(0f, off);
                    target.Velocity = Vec2.Zero;
                    target.RestartAction(ActionState.Airborne);
                    target.Grounded = false;
                    int before = target.Health;
                    int ticks = w.State.Terrain.GetFragment(0).Ticks + 1;
                    w.Step(default, default);
                    return (Count(w, SimEventType.FragmentHit, 1) > 0, before - w.State.Fighter1.Health, ticks);
                }
                w.Step(default, default);
            }
            Assert.Fail("조각이 FlyTicks만큼 날지 않음");
            return default;
        }

        const int FlyTicks = 30;

        static float Reach(int stacks)
        {
            for (int k = 0; k < 150; k++)
                if (!SideHit(stacks, k * 0.02f).hit)
                    return k * 0.02f;
            Assert.Fail("3 떨어져도 맞음");
            return 0f;
        }

        [Test]
        public void SwellingShard_SwollenShotHitsWiderAndHarder()
        {
            var config = PowerConfig();
            var p = config.Combat.PowerCards;
            var two = Cards(CardCollectionRules.SwellingShard, 2);
            // 기본 판정 반지름(정사각형 반 0.3): 꼭짓점 거리 × 0.6. 30틱 날면 2장은 두 단계(2배) 커져 있다.
            float r = SimMath.Sqrt(2f) * ShotHalf * .6f;
            int ticks = SideHit(2, 3f).ticks;
            float scale = Augments.ShotScale(two, ticks, config);
            TestContext.WriteLine($"ticks {ticks} scale {scale}");
            Assert.GreaterOrEqual(scale, 1f + 2f * p.SwellStepScale);
            // 진로 옆으로 얼마나 떨어져도 맞는지(0.02 간격) 잰다. 커진 반지름만큼 더 멀리서 맞아야 한다.
            float plainReach = Reach(0), swollenReach = Reach(2);
            TestContext.WriteLine($"reach {plainReach} → {swollenReach}");
            Assert.Greater(swollenReach - plainReach, r * (scale - 1f) * .5f, "커진 파편은 더 멀리 있는 상대도 맞힘");
            var plain = SideHit(0, 0f);
            var swollen = SideHit(2, 0f);
            Assert.IsTrue(plain.hit && swollen.hit);
            Assert.AreEqual(config.Combat.FixedDamage.Fragment, plain.damage, "고정 피해");
            int stage = Augments.ShotStage(two, swollen.ticks, config);
            Assert.GreaterOrEqual(stage, 1);
            Assert.AreEqual(config.Combat.FixedDamage.Fragment + stage * p.SwellStepDamage, swollen.damage, "단계마다 피해가 커짐");
        }

        // 유성화(1006)·관통 투척(1007) ------------------------------------------------------------------------

        /// <summary>바닥·양옆 벽·천장에 더해 extra 지형을 둔 칸 맵.</summary>
        static ArenaDef Arena(SimConfig config, params ArenaBox[] extra)
        {
            var boxes = new System.Collections.Generic.List<ArenaBox>
            {
                new ArenaBox(TerrainKind.Solid, -16f, -9f, 16f, Floor),
                new ArenaBox(TerrainKind.Solid, -16f, -9f, -15f, 9f),
                new ArenaBox(TerrainKind.Solid, 15f, -9f, 16f, 9f),
                new ArenaBox(TerrainKind.Solid, -16f, 8f, 16f, 9f),
            };
            boxes.AddRange(extra);
            return TerrainDestruction.PrepareArena(new ArenaDef("card_effect_throws", boxes.ToArray(), new Vec2(-1f, Floor), new Vec2(0.5f, Floor)), config);
        }

        /// <summary>얇은 벽 두 겹(x 2~3, x 6~7, 바닥부터 y −3).</summary>
        static ArenaDef TwoWalls(SimConfig config) => Arena(config,
            new ArenaBox(TerrainKind.Solid, 2f, Floor, 3f, -3f), new ArenaBox(TerrainKind.Solid, 6f, Floor, 7f, -3f));

        /// <summary>두꺼운 벽(x 2~7, 바닥부터 y 0): 던져진 몸이 뚫지 못하고 박힌다.</summary>
        static ArenaDef ThickWall(SimConfig config) => Arena(config, new ArenaBox(TerrainKind.Solid, 2f, Floor, 7f, 0f));

        /// <summary>선수 1을 at에서 오른쪽으로 던져진 상태로 만든다(FighterCombat.Throw의 박힘 규칙 부분과 같은 값).</summary>
        static void ThrowRight(SimWorld w, Vec2 at)
        {
            var config = w.Config;
            ref var v = ref w.State.Fighter1;
            v.Position = at;
            v.Velocity = new Vec2(config.Combat.Grab.ThrowSpeed, 0f);
            v.PendingThrowDamage = (byte)config.Combat.FixedDamage.Slam;
            v.SlamDirection = new Vec2(1f, 0f);
            v.StunTicks = config.Combat.Grab.ThrownTicks;
            v.ComboHits = 1;
            v.RestartAction(ActionState.Thrown);
            v.Grounded = false;
            v.GroundBox = FighterState.NoBox;
            v.HitstopTicks = 0;
            w.State.Terrain.Cooldown1 = 0;
        }

        static int Rules(SimWorld w, SimEventType type, int fighter = -2)
        {
            int n = 0;
            for (int e = 0; e < w.Events.RuleCount; e++)
                if (w.Events.Rule(e).Type == type && (fighter == -2 || w.Events.Rule(e).Fighter == fighter)) n++;
            return n;
        }

        static int CountAll(SimWorld w, SimEventType type)
        {
            int n = 0;
            for (int e = 0; e < w.Events.Count; e++)
                if (w.Events[e].Type == type) n++;
            return n;
        }

        static float Removed(SimWorld w)
        {
            float area = 0f;
            for (int e = 0; e < w.Events.Count; e++)
                if (w.Events[e].Type == SimEventType.TerrainBreak) area += w.Events[e].Strength;
            return area;
        }

        struct Flight
        {
            public int SlamTickLoss, BlastTickLoss, TotalLoss, Slams, Blasts, Spawns;
            public float BlastRadius, MaxX, Y1, Y2;
            public Vec2 BlastAt;
        }

        const float ThrowHeight = 3.5f;

        /// <summary>선수 0이 카드를 가진 채 선수 1을 (x −1, 바닥 위 3.5)에서 오른쪽으로 던졌다. 70틱 동안의 박힘·폭발·체력, 두 벽 자리(x 2.5·6.5)를 지난 높이.</summary>
        static Flight ThrowInto(SimConfig config, ArenaDef arena, AugmentState thrower, AugmentState victimCards = default)
        {
            var w = World(config, arena, -12f, -10f);
            w.State.Fighter0.Augments = thrower;
            w.State.Fighter1.Augments = victimCards;
            w.State.Fighter1.Health = Augments.MaxHealth(victimCards, config);
            for (int i = 0; i < 3; i++) w.Step(default, default);
            ThrowRight(w, new Vec2(-1f, Floor + ThrowHeight));
            int start = w.State.Fighter1.Health;
            var flight = new Flight { Y1 = float.NaN, Y2 = float.NaN };
            for (int i = 0; i < 70; i++)
            {
                int before = w.State.Fighter1.Health;
                var was = w.State.Fighter1.Position;
                w.Step(default, default);
                flight.Spawns += CountAll(w, SimEventType.FragmentSpawn);
                var now = w.State.Fighter1.Position;
                flight.MaxX = SimMath.Max(flight.MaxX, now.X);
                if (float.IsNaN(flight.Y1) && now.X >= 2.5f && was.X < 2.5f) flight.Y1 = now.Y;
                if (float.IsNaN(flight.Y2) && now.X >= 6.5f && was.X < 6.5f) flight.Y2 = now.Y;
                if (Rules(w, SimEventType.ThrowSlam, 1) > 0)
                {
                    flight.Slams++;
                    flight.SlamTickLoss = before - w.State.Fighter1.Health;
                }
                for (int e = 0; e < w.Events.RuleCount; e++)
                {
                    var ev = w.Events.Rule(e);
                    if (ev.Type != SimEventType.MeteorBlast) continue;
                    flight.Blasts++;
                    flight.BlastTickLoss = before - w.State.Fighter1.Health;
                    flight.BlastRadius = ev.Strength;
                    flight.BlastAt = ev.Position;
                    Assert.AreEqual(0, ev.Fighter, "폭발은 던진 사람 것");
                    Assert.AreEqual(1, ev.Target, "박힌 상대");
                }
            }
            flight.TotalLoss = start - w.State.Fighter1.Health;
            return flight;
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void Meteor_ThrownOpponentSlams_ExplodesOnceAtWall(int stacks)
        {
            var config = PowerConfig();
            var p = config.Combat.PowerCards;
            var arena = ThickWall(config);
            var f = ThrowInto(config, arena, Cards(CardCollectionRules.Meteor, stacks));
            TestContext.WriteLine($"stacks {stacks} slam loss {f.SlamTickLoss} total {f.TotalLoss} blasts {f.Blasts} at {f.BlastAt}");
            Assert.AreEqual(1, f.Slams, "한 번 박힘");
            int expected = config.Combat.FixedDamage.Slam + (stacks > 0 ? p.MeteorDamage : 0);
            Assert.AreEqual(expected, f.SlamTickLoss, "박힘 12 + 폭발 6");
            Assert.AreEqual(expected, f.TotalLoss, "그 뒤 더 다치지 않음");
            Assert.AreEqual(stacks > 0 ? 1 : 0, f.Blasts, "던지기 한 번에 폭발 한 번");
            if (stacks == 0)
                return;
            Assert.AreEqual(stacks == 2 ? p.MeteorRadius2 : p.MeteorRadius1, f.BlastRadius, 1e-6f, "장수별 반경");
            Assert.AreEqual(2f, f.BlastAt.X, 1f, "박힌 면에서 폭발");
        }

        [Test]
        public void Meteor_BlastBreaksTerrainInRadius_TwoStacksWider()
        {
            float[] areas = new float[3];
            for (int stacks = 1; stacks <= 2; stacks++)
            {
                var config = PowerConfig();
                var arena = ThickWall(config);
                var w = World(config, arena, -12f, -10f);
                w.State.Fighter0.Augments = Cards(CardCollectionRules.Meteor, stacks);
                w.Step(default, default);
                var center = new Vec2(2f, Floor + 3f);
                Assert.IsTrue(TerrainCollision.OverlapsSolid(center + new Vec2(0.6f, 0f), 0.1f, arena), "처음엔 단단한 벽");
                w.Events.Clear();
                w.Events.AddRule(new SimEvent(w.State.Tick, SimEventType.MeteorBlast, 0, center, new Vec2(1f, 0f), stacks == 2 ? config.Combat.PowerCards.MeteorRadius2 : config.Combat.PowerCards.MeteorRadius1));
                TerrainDestruction.ResolveBlasts(ref w.State, config, arena, w.Events);
                areas[stacks] = Removed(w);
                Assert.IsFalse(TerrainCollision.OverlapsSolid(center + new Vec2(0.6f, 0f), 0.1f, arena), "폭발 자리 벽이 부서짐");
                Assert.IsTrue(TerrainCollision.OverlapsSolid(center + new Vec2(3f, 0f), 0.1f, arena), "반경 밖은 그대로");
                Assert.AreEqual(0, Count(w, SimEventType.FragmentSpawn, 0) + Count(w, SimEventType.FragmentSpawn, SimEvent.NoFighter), "부스러기만, 조각 없음");
            }
            TestContext.WriteLine($"removed {areas[1]} / {areas[2]}");
            Assert.Greater(areas[1], 0f);
            Assert.Greater(areas[2], areas[1], "2장은 더 넓게 부순다");
        }

        [Test]
        public void Meteor_SameTickBlasts_HitOnce_ThrowerImmune_GiantPushedLess()
        {
            var p = PowerCardParams.Default;
            float[] push = new float[2];
            for (int giant = 0; giant < 2; giant++)
            {
                var config = PowerConfig();
                var arena = WallArena(config, wall: false);
                var w = World(config, arena, -3f, -1f);
                w.State.Fighter0.Augments = Cards(CardCollectionRules.Meteor, 1);
                w.State.Fighter1.Augments = Cards(CardCollectionRules.Giant, giant * 2);
                w.Step(default, default);
                int hp0 = w.State.Fighter0.Health, hp1 = w.State.Fighter1.Health;
                w.Events.Clear();
                // 파편 셋이 선수 0과 1 사이 바닥에 함께 터짐(선수 0도 반경 안).
                for (int k = 0; k < 3; k++)
                    w.Events.AddRule(new SimEvent(w.State.Tick, SimEventType.MeteorBlast, 0, new Vec2(-2f + k * 0.1f, Floor), new Vec2(1f, 0f), p.MeteorRadius1) { Amount = p.MeteorDamage });
                TerrainDestruction.ResolveBlasts(ref w.State, config, arena, w.Events);
                Assert.AreEqual(hp0, w.State.Fighter0.Health, "던진 사람 면역");
                Assert.AreEqual(hp1 - p.MeteorDamage, w.State.Fighter1.Health, "겹친 폭발은 한 번");
                Assert.AreEqual(1, Count(w, SimEventType.Hit, 1), "명중 한 번");
                Assert.Greater(w.State.Fighter1.Velocity.X, 0f, "폭발 중심에서 밀려남");
                push[giant] = SimMath.Length(w.State.Fighter1.Velocity);
            }
            Assert.AreEqual(p.MeteorKnockback, push[0], 1e-3f);
            Assert.AreEqual(p.MeteorKnockback * p.GiantKnockback2, push[1], 1e-3f, "거대화 밀림 감소");

            // 직격으로 이미 맞은 상대: 같은 틱 다른 폭발이 겹쳐도 체력만 한 번 깎고 더 밀지 않는다.
            var c2 = PowerConfig();
            var a2 = WallArena(c2, wall: false);
            var w2 = World(c2, a2, -6f, -1f);
            w2.Step(default, default);
            int hp = w2.State.Fighter1.Health;
            w2.Events.Clear();
            w2.Events.AddRule(new SimEvent(w2.State.Tick, SimEventType.MeteorBlast, 0, w2.State.Fighter1.Position, new Vec2(1f, 0f), p.MeteorRadius1) { Target = 1, Amount = p.MeteorDamage });
            w2.Events.AddRule(new SimEvent(w2.State.Tick, SimEventType.MeteorBlast, 0, w2.State.Fighter1.Position + new Vec2(-0.5f, 0f), new Vec2(1f, 0f), p.MeteorRadius1) { Amount = p.MeteorDamage });
            TerrainDestruction.ResolveBlasts(ref w2.State, c2, a2, w2.Events);
            Assert.AreEqual(hp - p.MeteorDamage, w2.State.Fighter1.Health);
            Assert.AreEqual(0, Count(w2, SimEventType.Hit, 1), "직격 상대는 폭발로 다시 밀리지 않음");
        }

        /// <summary>선수 holder가 (x −3, 바닥 위 1.6)에서 얇은 벽(x 2)으로 파편을 던지고, 선수 1은 벽 앞 바닥(x 1)에 서 있다.</summary>
        static (int loss, int blasts, int owner, Vec2 push, bool wallBroken) ShardAtWall(AugmentState cards0, AugmentState cards1)
        {
            var config = PowerConfig();
            var arena = WallArena(config);
            var w = World(config, arena, -12f, 1f);
            w.State.Fighter0.Augments = cards0;
            w.State.Fighter1.Augments = cards1;
            w.Step(default, default);
            int before = w.State.Fighter1.Health;
            PlaceShot(w, new Vec2(-3f, Floor + 1.6f), 0);
            int blasts = 0, owner = -1;
            for (int i = 0; i < 20; i++)
            {
                w.Step(default, default);
                Assert.AreEqual(0, Count(w, SimEventType.FragmentHit, 1), "선수 1을 직접 맞히지 않음");
                for (int e = 0; e < w.Events.RuleCount; e++)
                    if (w.Events.Rule(e).Type == SimEventType.MeteorBlast) { blasts++; owner = w.Events.Rule(e).Fighter; }
                if (w.State.Terrain.GetFragment(0).Mode == FragmentMode.None) break;
            }
            Assert.AreEqual(FragmentMode.None, w.State.Terrain.GetFragment(0).Mode, "벽에 닿아 끝남");
            bool broken = !TerrainCollision.OverlapsSolid(new Vec2(2.3f, Floor + 1.5f), 0.1f, arena);
            return (before - w.State.Fighter1.Health, blasts, owner, w.State.Fighter1.Velocity, broken);
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void Meteor_ShardHitsWall_BlastsOpponentInRadius(int stacks)
        {
            var p = PowerCardParams.Default;
            var r = ShardAtWall(Cards(CardCollectionRules.Meteor, stacks), default);
            TestContext.WriteLine($"stacks {stacks} loss {r.loss} blasts {r.blasts} push {r.push} broken {r.wallBroken}");
            Assert.AreEqual(stacks > 0 ? 1 : 0, r.blasts);
            Assert.AreEqual(stacks > 0 ? p.MeteorDamage : 0, r.loss, "반경 안 상대 6");
            Assert.AreEqual(stacks > 0, r.wallBroken, "폭발만 벽을 부순다(던진 파편 자체는 지형을 부수지 않음)");
            if (stacks > 0)
            {
                Assert.AreEqual(0, r.owner);
                Assert.Less(r.push.X, 0f, "폭발 중심(벽)에서 멀어지는 쪽으로 밀림");
            }
        }

        [Test]
        public void Meteor_ThrowersCardsDecide_NotTheOtherPlayers()
        {
            // 선수 1(맞는 쪽)이 유성화를 가져도 선수 0이 던진 파편은 터지지 않는다.
            var none = ShardAtWall(default, Cards(CardCollectionRules.Meteor, 2));
            Assert.AreEqual(0, none.blasts);
            Assert.AreEqual(0, none.loss);
        }

        [TestCase(0)]
        [TestCase(1)]
        public void Meteor_ShardDirectHit_EightPlusSix(int stacks)
        {
            var config = PowerConfig();
            var p = config.Combat.PowerCards;
            var arena = WallArena(config, wall: false);
            var w = World(config, arena, -12f, 10f);
            w.State.Fighter0.Augments = Cards(CardCollectionRules.Meteor, stacks);
            w.Step(default, default);
            ref var target = ref w.State.Fighter1;
            target.Position = new Vec2(-1f, Floor + 3f);
            target.Velocity = Vec2.Zero;
            target.RestartAction(ActionState.Airborne);
            target.Grounded = false;
            int before = target.Health;
            PlaceShot(w, new Vec2(-3f, Floor + 3f), 0);
            int hits = 0, blasts = 0;
            for (int i = 0; i < 10 && hits == 0; i++)
            {
                w.Step(default, default);
                hits += Count(w, SimEventType.FragmentHit, 1);
                for (int e = 0; e < w.Events.RuleCount; e++)
                {
                    var ev = w.Events.Rule(e);
                    if (ev.Type != SimEventType.MeteorBlast) continue;
                    blasts++;
                    Assert.AreEqual(1, ev.Target, "직격 상대 표시");
                }
            }
            Assert.AreEqual(1, hits, "직격");
            Assert.AreEqual(stacks > 0 ? 1 : 0, blasts);
            Assert.AreEqual(config.Combat.FixedDamage.Fragment + (stacks > 0 ? p.MeteorDamage : 0), before - w.State.Fighter1.Health, "직격 8 + 폭발 6");
        }

        struct Bore
        {
            public bool Passed, Wall1Open, Wall2Open;
            public float Removed, BlastRadius;
            public int Blasts, BlastDamage, Spawns;
            public Vec2 BlastAt;
        }

        /// <summary>선수 0이 (x −3, 바닥 위 3.5)에서 얇은 벽 두 겹 쪽으로 파편을 던진다. 벽 구멍은 파편이 그 벽 자리(x 2.5·6.5)를 지난 높이에서 본다.</summary>
        static Bore ShardThroughWalls(AugmentState cards)
        {
            var config = PowerConfig();
            var arena = TwoWalls(config);
            var w = World(config, arena, -12f, 12f);
            w.State.Fighter0.Augments = cards;
            w.Step(default, default);
            PlaceShot(w, new Vec2(-3f, Floor + ThrowHeight), 0);
            var bore = new Bore();
            float y1 = Floor + ThrowHeight, y2 = Floor + ThrowHeight;
            float last = -3f;
            // 관통 파편은 바깥벽까지 뚫고 경계·비행 시간(ShotMaxTicks)에서 끝난다.
            for (int i = 0; i < config.Combat.Destruct.ShotMaxTicks + 5; i++)
            {
                w.Step(default, default);
                bore.Removed += Removed(w);
                bore.Blasts += Rules(w, SimEventType.MeteorBlast);
                bore.Spawns += CountAll(w, SimEventType.FragmentSpawn);
                for (int e = 0; e < w.Events.RuleCount; e++)
                {
                    var ev = w.Events.Rule(e);
                    if (ev.Type != SimEventType.MeteorBlast) continue;
                    bore.BlastRadius = ev.Strength;
                    bore.BlastAt = ev.Position;
                    bore.BlastDamage = ev.Amount;
                }
                var f = w.State.Terrain.GetFragment(0);
                if (f.Mode == FragmentMode.Shot)
                {
                    var at = PropState.At(w.State.Props, arena.FragmentBody(0)).Position;
                    if (at.X > 7.5f) bore.Passed = true;
                    if (at.X >= 2.5f && last < 2.5f) y1 = at.Y;
                    if (at.X >= 6.5f && last < 6.5f) y2 = at.Y;
                    last = at.X;
                }
                else break;
            }
            Assert.AreEqual(FragmentMode.None, w.State.Terrain.GetFragment(0).Mode, "비행이 끝남");
            Assert.AreEqual(0, w.State.Terrain.GetFragment(0).TargetAim, "비행이 끝나면 관통 벽 수를 지움");
            bore.Wall1Open = !TerrainCollision.OverlapsSolid(new Vec2(2.5f, y1), 0.1f, arena);
            bore.Wall2Open = !TerrainCollision.OverlapsSolid(new Vec2(6.5f, y2), 0.1f, arena);
            return bore;
        }

        [Test]
        public void Pierce_Shard_BoresThroughWalls_TwoStacksWider()
        {
            var none = ShardThroughWalls(default);
            var one = ShardThroughWalls(Cards(CardCollectionRules.PierceThrow, 1));
            var two = ShardThroughWalls(Cards(CardCollectionRules.PierceThrow, 2));
            TestContext.WriteLine($"removed {none.Removed}/{one.Removed}/{two.Removed} passed {none.Passed}/{one.Passed}/{two.Passed}");
            Assert.IsFalse(none.Passed, "카드 없으면 첫 벽에서 가루");
            Assert.IsFalse(none.Wall1Open);
            Assert.AreEqual(0f, none.Removed);
            Assert.IsTrue(one.Passed && one.Wall1Open && one.Wall2Open, "1장: 두 벽을 뚫고 지나감");
            Assert.IsTrue(two.Passed && two.Wall1Open && two.Wall2Open, "2장: 두 벽을 뚫고 지나감");
            Assert.Greater(two.Removed, one.Removed, "2장은 통로가 넓다");
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void Pierce_ThrownOpponent_PassesWalls_SlamDamageOnce(int stacks)
        {
            var config = PowerConfig();
            var arena = TwoWalls(config);
            var f = ThrowInto(config, arena, Cards(CardCollectionRules.PierceThrow, stacks));
            float y1 = float.IsNaN(f.Y1) ? Floor + ThrowHeight : f.Y1;
            float y2 = float.IsNaN(f.Y2) ? y1 : f.Y2;
            bool wall1 = !TerrainCollision.OverlapsSolid(new Vec2(2.5f, y1), 0.1f, arena);
            bool wall2 = !TerrainCollision.OverlapsSolid(new Vec2(6.5f, y2), 0.1f, arena);
            TestContext.WriteLine($"stacks {stacks} maxX {f.MaxX} loss {f.TotalLoss} slams {f.Slams} walls {wall1}/{wall2}");
            Assert.AreEqual(1, f.Slams, "박힘은 첫 벽 한 번");
            Assert.AreEqual(config.Combat.FixedDamage.Slam, f.TotalLoss, "박힘 피해 한 번");
            Assert.IsTrue(wall1, "첫 벽은 늘 뚫림(얇은 벽)");
            if (stacks == 0)
            {
                Assert.IsFalse(wall2, "카드 없으면 한 비행에 파괴 한 번: 두 번째 벽은 그대로");
                Assert.Less(f.MaxX, 6.5f);
            }
            else
            {
                Assert.IsTrue(wall2, "관통: 두 번째 벽도 뚫음");
                Assert.Greater(f.MaxX, 7.2f, "두 벽을 지나감");
            }
        }

        [Test]
        public void MeteorPlusPierce_ExplodesOnceWhereFlightEnds_GrowsPerWall()
        {
            var config = PowerConfig();
            var p = config.Combat.PowerCards;
            var both = Held(CardCollectionRules.Meteor, CardCollectionRules.PierceThrow);
            // 던진 상대: 벽마다 박힘·폭발을 미루고, 비행이 끝나는 곳에서 뚫은 벽만큼 커진 폭발 한 번 + 미뤄 둔 박힘 12.
            var arena = TwoWalls(config);
            var f = ThrowInto(config, arena, both);
            int walls = SimMath.RoundToInt((f.BlastRadius - p.MeteorRadius1) / p.MeteorWallRadius);
            TestContext.WriteLine($"thrown: slams {f.Slams} blasts {f.Blasts} at {f.BlastAt} radius {f.BlastRadius} walls {walls} loss {f.TotalLoss} maxX {f.MaxX}");
            Assert.AreEqual(1, f.Blasts, "폭발은 한 번");
            Assert.LessOrEqual(f.Slams, 1);
            Assert.Greater(f.BlastAt.X, 6.5f, "첫 벽이 아니라 두 번째 벽 뒤에서 폭발");
            Assert.AreEqual(2, walls, "두 벽을 센다");
            Assert.AreEqual(Augments.MeteorBlastRadius(p.MeteorRadius1, 0, walls, config), f.BlastRadius, 1e-5f);
            // 폭발 틱에 미뤄 둔 박힘과 폭발 피해가 함께 들어간다(그 뒤 폭발로 뚫린 바닥 아래로 떨어져 경계 피해를 더 받을 수 있다).
            Assert.AreEqual(config.Combat.FixedDamage.Slam + Augments.MeteorBlastDamage(walls, config), f.BlastTickLoss, "박힘 12 + 폭발 6 + 벽마다 1");
            Assert.Greater(f.MaxX, 7.2f, "두 벽을 지나감");
            // 던진 파편: 지형에서 터지지 않고 계속 뚫다가 끝나는 곳에서 한 번, 뚫은 벽만큼 크게.
            var shard = ShardThroughWalls(both);
            TestContext.WriteLine($"shard: blasts {shard.Blasts} at {shard.BlastAt} radius {shard.BlastRadius} damage {shard.BlastDamage}");
            Assert.AreEqual(1, shard.Blasts, "파편 하나에 폭발 한 번");
            Assert.IsTrue(shard.Passed && shard.Wall2Open);
            Assert.Greater(shard.BlastAt.X, 7f, "두 벽을 지난 뒤 폭발");
            Assert.LessOrEqual(SimMath.Abs(shard.BlastAt.X), 16.01f, "바깥벽까지 뚫어도 맵 끝에서 터짐(맵 밖에서 터지지 않음)");
            Assert.LessOrEqual(SimMath.Abs(shard.BlastAt.Y), 9.01f);
            Assert.GreaterOrEqual(shard.BlastRadius, p.MeteorRadius1 + 2f * p.MeteorWallRadius - 1e-5f, "두 벽 이상 센 만큼 큼");
            Assert.GreaterOrEqual(shard.BlastDamage, p.MeteorDamage + 2 * p.MeteorWallDamage);
        }

        [Test]
        public void MeteorPlusPierce_ThickWall_OneChunkCountsOnce_BlastsWhereItStops()
        {
            // 두꺼운 벽(x 2~7)은 한 번에 PierceDepth만큼씩 여러 번 파고 들어가지만 같은 지형 덩어리라 한 벽으로 센다(카드 연결 규칙의 기록 "뚫은 벽 수").
            // 힘이 다한 곳(벽 안)에서 박힘 + 커진 폭발이 한 번.
            var config = PowerConfig();
            var p = config.Combat.PowerCards;
            var f = ThrowInto(config, ThickWall(config), Held(CardCollectionRules.Meteor, CardCollectionRules.PierceThrow));
            int walls = SimMath.RoundToInt((f.BlastRadius - p.MeteorRadius1) / p.MeteorWallRadius);
            TestContext.WriteLine($"slams {f.Slams} blasts {f.Blasts} at {f.BlastAt} radius {f.BlastRadius} walls {walls} blast tick {f.BlastTickLoss} total {f.TotalLoss}");
            Assert.AreEqual(1, f.Blasts);
            Assert.AreEqual(1, walls, "같은 덩어리는 한 벽(던진 파편과 같은 규칙)");
            Assert.AreEqual(Augments.MeteorBlastRadius(p.MeteorRadius1, 0, walls, config), f.BlastRadius, 1e-5f);
            Assert.AreEqual(config.Combat.FixedDamage.Slam + Augments.MeteorBlastDamage(walls, config), f.BlastTickLoss);
            Assert.Greater(f.BlastAt.X, 2f, "벽 안으로 파고든 뒤 폭발");
        }

        // 카드 연결 규칙(Notion "카드 연결 규칙") 검사 — 규칙마다 하나 ----------------------------------------------------------
        // 두 카드씩 짝지은 조합 검사를 늘리지 않고 공용 규칙이 지켜지는지를 본다. 이름의 번호는 Notion 1층 규칙 번호다.
        // 규칙 10~12(휴면·지속 효과·누적 카운터)는 해당하는 카드가 생길 때 여기에 하나씩 더한다. 규칙 9·13은 카드 4단계(돌진 잡기·다중 들기)에서 더했다.
        // 규칙 16(결정론·옛 기록)은 아래 묶음 결정론 검사와 StateChecksumTests가 맡는다.

        [Test]
        public void Rule03_CardIdsAreReadOnlyInAugments()
        {
            // 판정·표시 코드는 카드 번호 대신 Augments가 계산한 값(장수·반경·배율)을 읽는다. 카드 정의(CardCollectionRules)와 Augments만 예외.
            string root = System.IO.Path.Combine(UnityEngine.Application.dataPath, "_Project", "Scripts");
            var card = new System.Text.RegularExpressions.Regex(@"CardCollectionRules\.(ShardMining|SwellingShard|SweepGrab|Meteor|PierceThrow|Giant|ThrowBlink|LungeGrab)\b");
            var found = new System.Collections.Generic.List<string>();
            foreach (string path in System.IO.Directory.GetFiles(root, "*.cs", System.IO.SearchOption.AllDirectories))
            {
                string name = System.IO.Path.GetFileName(path);
                if (name == "Augments.cs" || name == "CardCollectionRules.cs")
                    continue;
                string[] lines = System.IO.File.ReadAllLines(path);
                for (int i = 0; i < lines.Length; i++)
                {
                    string code = lines[i].TrimStart();
                    if (!code.StartsWith("//") && card.IsMatch(code))
                        found.Add($"{name}:{i + 1}");
                }
            }
            Assert.IsEmpty(found, "Augments 밖에서 카드 번호를 읽음: " + string.Join(", ", found));
        }

        [Test]
        public void Rule05_StackingValuesHaveCaps_MeteorRadiusAndWalls()
        {
            var config = PowerConfig();
            var p = config.Combat.PowerCards;
            Assert.AreEqual(0f, Augments.MeteorBlastRadius(0f, 5, 3, config), "유성화가 없으면 폭발 없음");
            Assert.AreEqual(p.MeteorRadius1, Augments.MeteorBlastRadius(p.MeteorRadius1, 0, 0, config));
            Assert.AreEqual(p.MeteorRadius1 + 3 * p.MeteorSwellRadius, Augments.MeteorBlastRadius(p.MeteorRadius1, 3, 0, config), 1e-5f, "팽창 단계마다");
            Assert.AreEqual(p.MeteorRadius2 + p.MeteorWallsMax * p.MeteorWallRadius, Augments.MeteorBlastRadius(p.MeteorRadius2, 0, 99, config), 1e-5f, "벽 수 상한");
            Assert.AreEqual(p.MeteorRadiusMax, Augments.MeteorBlastRadius(p.MeteorRadius2, 11, 3, config), 1e-5f, "합친 반경 상한");
            Assert.AreEqual(p.MeteorDamage, Augments.MeteorBlastDamage(0, config));
            Assert.AreEqual(p.MeteorDamage + p.MeteorWallsMax * p.MeteorWallDamage, Augments.MeteorBlastDamage(99, config), "피해도 벽 수 상한");
        }

        /// <summary>바닥만 있는 칸 맵(32 × 18). 양옆·위는 경기장 끝(x ±16, y 9) 경계다.</summary>
        static ArenaDef OpenArena(SimConfig config) => TerrainDestruction.PrepareArena(new ArenaDef("card_rules_open",
            new[] { new ArenaBox(TerrainKind.Solid, -16f, -9f, 16f, Floor) }, new Vec2(-1f, Floor), new Vec2(0.5f, Floor)), config);

        static int MeteorBlasts(SimWorld w, ref Vec2 at)
        {
            int n = 0;
            for (int e = 0; e < w.Events.RuleCount; e++)
                if (w.Events.Rule(e).Type == SimEventType.MeteorBlast) { n++; at = w.Events.Rule(e).Position; }
            return n;
        }

        [Test]
        public void Rule06_MeteorFiresOnceWhereFlightEnds_ThrownAndShardAlike()
        {
            // 유성화는 "투척물 비행 끝"에 반응한다(규칙 1·6): 던진 상대는 비행을 끝내는 박힘(지형·경계), 던진 파편은 지형·경계에 닿음·맵 밖으로 나감·최대 비행 시간.
            var config = PowerConfig();
            var p = config.Combat.PowerCards;
            var meteor = Cards(CardCollectionRules.Meteor, 1);
            var arena = OpenArena(config);
            var at = Vec2.Zero;

            // 던진 상대가 경기장 끝 경계에 박힘: 박힘 12 + 폭발 6, 폭발 한 번.
            var w = World(config, arena, -12f, -10f);
            w.State.Fighter0.Augments = meteor;
            for (int i = 0; i < 3; i++) w.Step(default, default);
            ThrowRight(w, new Vec2(10f, Floor + ThrowHeight));
            int slams = 0, blasts = 0, blastLoss = 0;
            for (int i = 0; i < 40; i++)
            {
                int before = w.State.Fighter1.Health;
                w.Step(default, default);
                slams += Rules(w, SimEventType.ThrowSlam, 1);
                int n = MeteorBlasts(w, ref at);
                if (n > 0) blastLoss = before - w.State.Fighter1.Health;
                blasts += n;
            }
            TestContext.WriteLine($"thrown into boundary: slams {slams} blasts {blasts} at {at} loss {blastLoss}");
            Assert.AreEqual(1, slams, "경계에 박힘");
            Assert.AreEqual(1, blasts, "경계 박힘에서 한 번 폭발");
            Assert.AreEqual(config.Combat.FixedDamage.Slam + p.MeteorDamage, blastLoss);
            Assert.Greater(at.X, 14f, "경계 쪽에서 폭발");

            // 던진 파편이 지형 없이 맵 밖으로 나감: 맵 끝에서 한 번.
            w = World(config, arena, -12f, -10f);
            w.State.Fighter0.Augments = meteor;
            w.Step(default, default);
            PlaceShot(w, new Vec2(10f, Floor + ThrowHeight), 0);
            blasts = 0;
            for (int i = 0; i < 30 && w.State.Terrain.GetFragment(0).Mode == FragmentMode.Shot; i++)
            {
                w.Step(default, default);
                blasts += MeteorBlasts(w, ref at);
            }
            TestContext.WriteLine($"shard leaves map: blasts {blasts} at {at}");
            Assert.AreEqual(FragmentMode.None, w.State.Terrain.GetFragment(0).Mode, "맵 끝에서 비행이 끝남");
            Assert.AreEqual(1, blasts);
            Assert.AreEqual(arena.HalfWidth, at.X, 0.01f, "맵 끝에서 폭발");

            // 던진 파편이 최대 비행 시간을 넘김: 그 자리에서 한 번.
            w = World(config, arena, -12f, -10f);
            w.State.Fighter0.Augments = meteor;
            w.Step(default, default);
            PlaceShot(w, new Vec2(0f, Floor + ThrowHeight), 0);
            var shot = w.State.Terrain.GetFragment(0);
            shot.Ticks = (short)(config.Combat.Destruct.ShotMaxTicks + 1);
            w.State.Terrain.SetFragment(0, shot);
            w.Step(default, default);
            blasts = MeteorBlasts(w, ref at);
            TestContext.WriteLine($"shard timeout: blasts {blasts} at {at}");
            Assert.AreEqual(FragmentMode.None, w.State.Terrain.GetFragment(0).Mode);
            Assert.AreEqual(1, blasts, "최대 비행 시간에 한 번");
            Assert.AreEqual(0f, at.X, 1f, "그 자리에서");
        }

        [Test]
        public void Rule07_CardEffectsDoNotChain()
        {
            var config = PowerConfig();
            var p = config.Combat.PowerCards;
            var mining = Cards(CardCollectionRules.ShardMining, 2);

            // 폭발이 부순 지형: 던진 사람이 채굴을 가져도 조각이 생기지 않는다(부스러기만).
            var arena = ThickWall(config);
            var w = World(config, arena, -12f, -10f);
            w.State.Fighter0.Augments = Held(CardCollectionRules.Meteor, CardCollectionRules.ShardMining, CardCollectionRules.ShardMining);
            w.Step(default, default);
            w.Events.Clear();
            w.Events.AddRule(new SimEvent(w.State.Tick, SimEventType.MeteorBlast, 0, new Vec2(2f, Floor + 3f), new Vec2(1f, 0f), p.MeteorRadius2) { Amount = p.MeteorDamage });
            TerrainDestruction.ResolveBlasts(ref w.State, config, arena, w.Events);
            Assert.Greater(Removed(w), 0f, "폭발이 지형을 부숨");
            Assert.AreEqual(0, CountAll(w, SimEventType.FragmentSpawn), "폭발로 부서진 지형에서 채굴 없음");

            // 관통이 부순 지형: 채굴을 가진 쪽이 던져도(파편), 던져진 쪽이 가져도(몸) 조각 수는 채굴이 없을 때와 같다.
            var pierce = Cards(CardCollectionRules.PierceThrow, 1);
            var shardPlain = ShardThroughWalls(pierce);
            var shardMiner = ShardThroughWalls(Held(CardCollectionRules.PierceThrow, CardCollectionRules.ShardMining, CardCollectionRules.ShardMining));
            Assert.AreEqual(shardPlain.Spawns, shardMiner.Spawns, "파편 관통에서 채굴 없음");
            Assert.AreEqual(shardPlain.Removed, shardMiner.Removed, 1e-4f);
            var bodyPlain = ThrowInto(config, TwoWalls(config), pierce);
            var bodyMiner = ThrowInto(config, TwoWalls(config), pierce, mining);
            TestContext.WriteLine($"spawns shard {shardPlain.Spawns}/{shardMiner.Spawns} body {bodyPlain.Spawns}/{bodyMiner.Spawns}");
            Assert.AreEqual(bodyPlain.Spawns, bodyMiner.Spawns, "던져진 몸 관통에서 채굴 없음");

            // 폭발에 맞아 끝난 관통 비행은 미뤄 둔 유성을 터뜨리지 않는다(폭발이 다른 유성을 터뜨리지 않음).
            var open = Arena(config);
            var w3 = World(config, open, -12f, -10f);
            w3.State.Fighter0.Augments = Held(CardCollectionRules.Meteor, CardCollectionRules.PierceThrow);
            for (int i = 0; i < 3; i++) w3.Step(default, default);
            ThrowRight(w3, new Vec2(-1f, Floor + ThrowHeight));
            w3.State.Fighter1.PierceWalls = (byte)((2 << 6) | 1);
            w3.Events.Clear();
            w3.Events.AddRule(new SimEvent(w3.State.Tick, SimEventType.MeteorBlast, 0, w3.State.Fighter1.Position + new Vec2(0.5f, 0f), new Vec2(1f, 0f), p.MeteorRadius1) { Amount = p.MeteorDamage });
            TerrainDestruction.ResolveBlasts(ref w3.State, config, open, w3.Events);
            Assert.AreEqual(1, Rules(w3, SimEventType.MeteorBlast), "그 틱에 미뤄 둔 폭발이 따라 나지 않음");
            Assert.AreEqual(0, w3.State.Fighter1.PierceWalls, "폭발에 맞으면 관통 기록을 지움");
            int later = 0;
            for (int i = 0; i < 30; i++)
            {
                w3.Step(default, default);
                later += Rules(w3, SimEventType.MeteorBlast);
            }
            Assert.AreEqual(0, later, "뒤에도 미뤄 둔 폭발이 나지 않음");
        }

        [Test]
        public void Rule08_SameTick_LargestBlastOnce_KnockbackOnce()
        {
            var config = PowerConfig();
            var p = config.Combat.PowerCards;
            var arena = WallArena(config, wall: false);

            // 같은 틱 폭발 둘: 가장 큰 피해 하나만, 그 폭발 중심에서 한 번 밀림.
            var w = World(config, arena, -6f, -1f);
            w.State.Fighter0.Augments = Cards(CardCollectionRules.Meteor, 1);
            w.Step(default, default);
            int hp = w.State.Fighter1.Health;
            var at = w.State.Fighter1.Position;
            w.Events.Clear();
            w.Events.AddRule(new SimEvent(w.State.Tick, SimEventType.MeteorBlast, 0, at + new Vec2(-0.5f, 0f), new Vec2(1f, 0f), p.MeteorRadius1) { Amount = p.MeteorDamage });
            w.Events.AddRule(new SimEvent(w.State.Tick, SimEventType.MeteorBlast, 0, at + new Vec2(0.5f, 0f), new Vec2(-1f, 0f), p.MeteorRadius1) { Amount = p.MeteorDamage + 3 });
            TerrainDestruction.ResolveBlasts(ref w.State, config, arena, w.Events);
            Assert.AreEqual(hp - (p.MeteorDamage + 3), w.State.Fighter1.Health, "가장 큰 폭발 하나");
            Assert.AreEqual(1, Count(w, SimEventType.Hit, 1), "명중 한 번");
            Assert.Less(w.State.Fighter1.Velocity.X, 0f, "고른 폭발(오른쪽) 중심에서 밀림");

            // 같은 틱에 다른 공격에 이미 맞았으면 폭발은 체력만 깎고 다시 밀지 않는다.
            var w2 = World(config, arena, -6f, -1f);
            w2.State.Fighter0.Augments = Cards(CardCollectionRules.Meteor, 1);
            w2.Step(default, default);
            hp = w2.State.Fighter1.Health;
            w2.State.Fighter1.Velocity = new Vec2(5f, 2f);
            at = w2.State.Fighter1.Position;
            w2.Events.Clear();
            w2.Events.AddRule(new SimEvent(w2.State.Tick, SimEventType.Hit, 1, at, new Vec2(1f, 0f), 8f));
            w2.Events.AddRule(new SimEvent(w2.State.Tick, SimEventType.MeteorBlast, 0, at + new Vec2(0.5f, 0f), new Vec2(-1f, 0f), p.MeteorRadius1) { Amount = p.MeteorDamage });
            TerrainDestruction.ResolveBlasts(ref w2.State, config, arena, w2.Events);
            Assert.AreEqual(hp - p.MeteorDamage, w2.State.Fighter1.Health, "출처가 다른 피해는 더함");
            Assert.AreEqual(new Vec2(5f, 2f).X, w2.State.Fighter1.Velocity.X, 1e-6f, "밀림은 한 틱에 한 번");
            Assert.AreEqual(new Vec2(5f, 2f).Y, w2.State.Fighter1.Velocity.Y, 1e-6f);
            Assert.AreEqual(1, Count(w2, SimEventType.Hit, 1), "폭발로 새 명중 없음");
        }

        [TestCase(0)]
        [TestCase(2)]
        public void MeteorPlusSwell_ShardBlastGrowsWithStage(int swell)
        {
            // 멀리서(x −12) 벽(x 2)으로 던진 파편: 팽창 카드가 있으면 날아간 단계만큼 폭발이 크다.
            var config = PowerConfig();
            var p = config.Combat.PowerCards;
            var arena = WallArena(config);
            var w = World(config, arena, -14f, 12f);
            var cards = swell > 0 ? Held(CardCollectionRules.Meteor, CardCollectionRules.SwellingShard, CardCollectionRules.SwellingShard)
                : Cards(CardCollectionRules.Meteor, 1);
            w.State.Fighter0.Augments = cards;
            w.Step(default, default);
            PlaceShot(w, new Vec2(-12f, Floor + 1.6f), 0);
            float radius = 0f;
            int ticks = 0, blasts = 0;
            for (int i = 0; i < config.Combat.Destruct.ShotMaxTicks + 5; i++)
            {
                var before = w.State.Terrain.GetFragment(0);
                w.Step(default, default);
                for (int e = 0; e < w.Events.RuleCount; e++)
                    if (w.Events.Rule(e).Type == SimEventType.MeteorBlast) { blasts++; radius = w.Events.Rule(e).Strength; ticks = before.Ticks + 1; }
                if (w.State.Terrain.GetFragment(0).Mode == FragmentMode.None) break;
            }
            int stage = Augments.ShotStage(cards, ticks, config);
            TestContext.WriteLine($"swell {swell} ticks {ticks} stage {stage} radius {radius}");
            Assert.AreEqual(1, blasts);
            Assert.AreEqual(Augments.MeteorBlastRadius(p.MeteorRadius1, stage, 0, config), radius, 1e-5f);
            if (swell > 0)
                Assert.Greater(radius, p.MeteorRadius1 + p.MeteorSwellRadius - 1e-5f, "팽창한 만큼 큰 폭발");
            else
                Assert.AreEqual(p.MeteorRadius1, radius, 1e-5f);
        }

        [Test]
        public void GiantPlusMeteor_SlamAndBlastEighteen()
        {
            var config = PowerConfig();
            var giant = Cards(CardCollectionRules.Giant, 2);
            Assert.AreEqual(150, Augments.MaxHealth(giant, config));
            var f = ThrowInto(config, ThickWall(config), Cards(CardCollectionRules.Meteor, 1), giant);
            Assert.AreEqual(config.Combat.FixedDamage.Slam + config.Combat.PowerCards.MeteorDamage, f.TotalLoss, "체력 150에서 18");
        }

        [Test]
        public void MeteorPierce_OldConfigs_NoEffect()
        {
            var old = PowerConfig(power: false);
            var both = Held(CardCollectionRules.Meteor, CardCollectionRules.Meteor, CardCollectionRules.PierceThrow, CardCollectionRules.PierceThrow);
            Assert.AreEqual(0f, Augments.MeteorRadius(both, old));
            Assert.AreEqual(0f, Augments.PierceWidth(both, old));
            // 그 전 설정에서는 판정용 박힘 사건도 남기지 않는다(유성 폭발 없음).
            var arena = ThickWall(old);
            var w = World(old, arena, -12f, -10f);
            w.State.Fighter0.Augments = both;
            w.Step(default, default);
            ThrowRight(w, new Vec2(-1f, Floor + ThrowHeight));
            int blasts = 0, slams = 0;
            for (int i = 0; i < 40; i++)
            {
                w.Step(default, default);
                slams += Rules(w, SimEventType.ThrowSlam);
                blasts += Rules(w, SimEventType.MeteorBlast);
            }
            Assert.AreEqual(0, slams);
            Assert.AreEqual(0, blasts);
            Assert.AreEqual(0, w.State.Fighter1.PierceWalls, "관통 벽 수를 세지 않음");
        }

        // 카드 4단계(2026-12-08): 다중 들기 기반, 싹쓸이 잡기(1005), 돌진 잡기(1010) ---------------------------------------------

        const float LooseHalf = 0.2f;

        /// <summary>쉬는 정사각형 조각(반 크기 0.2)을 자리 slot의 at에 놓는다.</summary>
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

        /// <summary>선수 holder가 at에서 오른쪽으로 던진 조각을 자리 slot에 놓는다(PlaceShot과 같은 몸 상태).</summary>
        static void PlaceShotAt(SimWorld w, int slot, Vec2 at, int holder)
        {
            ref var s = ref w.State;
            var f = new TerrainFragment { Mode = FragmentMode.Shot, Holder = (sbyte)holder, VertexCount = 4 };
            f.SetVertex(0, new Vec2(-ShotHalf, -ShotHalf));
            f.SetVertex(1, new Vec2(ShotHalf, -ShotHalf));
            f.SetVertex(2, new Vec2(ShotHalf, ShotHalf));
            f.SetVertex(3, new Vec2(-ShotHalf, ShotHalf));
            s.Terrain.SetFragment(slot, f);
            ref var body = ref PropState.Get(ref s.Props, w.Arena.FragmentBody(slot));
            body = new PropBody
            {
                Position = at, Rotation = new Vec2(1f, 0f), Velocity = new Vec2(w.Config.Combat.Grab.ThrowSpeed, 0f), LastToucher = holder,
                SleepTicks = w.Config.Combat.Props.SleepTicks, HitCooldown0 = 2, HitCooldown1 = 2,
            };
            TerrainDestruction.Sync(s, w.Arena);
        }

        static InputFrame AimIn(InputButtons buttons, int aim) => new InputFrame(0, 0, buttons, AimDirections.Encode(aim));

        static void StepAs(SimWorld w, int index, InputFrame input)
        {
            if (index == 0) w.Step(input, default);
            else w.Step(default, input);
        }

        /// <summary>선수 index가 든 조각 수(손에 든 것과 당기는 것).</summary>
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

        /// <summary>선수 index가 조준 aim으로 좌클릭을 한 틱 눌렀다 떼고, 잡기 판정이 끝날 때까지 진행한다. 그동안 싹쓸이 사건 수.</summary>
        static int GrabOnce(SimWorld w, int index, int aim)
        {
            int sweeps = 0;
            StepAs(w, index, AimIn(InputButtons.Grab, aim));
            sweeps += Count(w, SimEventType.SweepGrab, index);
            for (int guard = 0; guard < 60; guard++)
            {
                StepAs(w, index, AimIn(InputButtons.None, aim));
                sweeps += Count(w, SimEventType.SweepGrab, index);
                var a = w.State.GetFighter(index).Action;
                if (a != ActionState.Grab && a != ActionState.GripReady) break;
            }
            return sweeps;
        }

        struct Release
        {
            public int Throws, ShardHitsOnOther;
            public bool OtherThrown;
            /// <summary>던진 조각이 던진 사람 출발 위치에서 조준(오른쪽)으로 가장 멀리 간 거리.</summary>
            public float ShotTravel;
        }

        /// <summary>선수 index가 조준 aim으로 새로 눌러 든 것을 모두 던지고 ticks틱 진행한다.</summary>
        static Release ThrowAll(SimWorld w, int index, int aim, int ticks)
        {
            var r = new Release();
            float from = w.State.GetFighter(index).Position.X;
            for (int i = 0; i < ticks; i++)
            {
                StepAs(w, index, AimIn(i == 0 ? InputButtons.Grab : InputButtons.None, aim));
                for (int k = 0; k < TerrainState.FragmentCapacity && k < w.Arena.FragmentBodyCount; k++)
                    if (w.State.Terrain.GetFragment(k).Mode == FragmentMode.Shot)
                        r.ShotTravel = SimMath.Max(r.ShotTravel, PropState.At(w.State.Props, w.Arena.FragmentBody(k)).Position.X - from);
                r.Throws += Count(w, SimEventType.FragmentThrow, index);
                r.ShardHitsOnOther += Count(w, SimEventType.FragmentHit, 1 - index);
                r.OtherThrown |= w.State.GetFighter(1 - index).Action == ActionState.Thrown;
            }
            return r;
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void SweepGrab_GrabsOpponentBehindAndShardsInRadius_ThenThrowsAllAtOnce(int stacks)
        {
            var config = WideSweep(PowerConfig());
            var p = config.Combat.PowerCards;
            float h = config.HalfBody;
            // 상대는 등 뒤(조준 반대쪽) 몸 가장자리에서 1.5, 조각 둘은 조준 쪽 바닥에 가장자리에서 1.0(1장 반경 안)·3.0(2장 반경 안). 잡기 자세에서 몸이 0.4쯤 나간다.
            var w = World(config, WallArena(config, wall: false), -6f, -6f - 2f * h - 1.5f);
            w.State.Fighter0.Augments = Cards(CardCollectionRules.SweepGrab, stacks);
            for (int i = 0; i < 5; i++) w.Step(default, default);
            PutLoose(w, 0, new Vec2(-6f + h + 1.0f, Floor + LooseHalf));
            PutLoose(w, 1, new Vec2(-6f + h + 3.0f, Floor + LooseHalf));
            int hp = w.State.Fighter1.Health;
            int sweeps = GrabOnce(w, 0, 0);
            Assert.AreEqual(stacks > 0 ? 1 : 0, sweeps, "잡기 판정에서 한 번 끌어옴");
            Assert.AreEqual(stacks > 0, w.State.Fighter1.Action == ActionState.Held, "등 뒤 상대도 반경 안이면 잡음");
            if (stacks == 0)
            {
                Assert.LessOrEqual(HeldCount(w, 0), 1, "카드 없으면 예전처럼 하나만");
                return;
            }
            Assert.AreEqual(ActionState.Holding, w.State.Fighter0.Action);
            Assert.AreEqual(stacks, HeldCount(w, 0), "1장 반경 2·2장 반경 3 안의 조각을 모두 듦");
            Assert.AreEqual(hp, w.State.Fighter1.Health, "잡기만으로는 피해 없음");
            w.Step(AimIn(InputButtons.None, 0), default);
            if (stacks == 2)
                Assert.AreNotEqual(w.State.Terrain.GetFragment(0).TargetAim, w.State.Terrain.GetFragment(1).TargetAim, "여럿은 몸 둘레에 벌려 듦");
            Assert.AreEqual(Augments.SweepRadius(Cards(CardCollectionRules.SweepGrab, stacks), config), stacks == 2 ? p.SweepRadius2 : p.SweepRadius1);

            // 새 좌클릭 한 번에 상대와 조각을 모두 던진다. 함께 던진 조각은 그 상대를 맞히지 않는다.
            var r = ThrowAll(w, 0, 0, 40);
            Assert.IsTrue(r.OtherThrown, "들고 있던 상대도 같은 눌림으로 던짐");
            Assert.AreEqual(stacks, r.Throws, "든 조각을 모두 던짐");
            Assert.Greater(r.ShotTravel, 4f, "함께 던진 조각끼리 손에서 부딪혀 끝나지 않고 날아감");
            Assert.AreEqual(0, r.ShardHitsOnOther, "함께 던진 상대는 그 조각에 맞지 않음");
            Assert.AreEqual(0, HeldCount(w, 0));
        }

        /// <summary>
        /// 2026-12-08 사용자 결정 "판정도 벽에 막히게": 반경 안이어도 몸 중심에서 대상까지 지형이 막으면 끌어오지 않는다.
        /// 표시(FighterCombat.SweepReach)도 같은 지형 교차로 벽 앞까지만 닿는다.
        /// </summary>
        [Test]
        public void SweepGrab_WallBlocksReach_OnlyThingsInSightAreSwept()
        {
            var config = WideSweep(PowerConfig());
            float h = config.HalfBody;
            // 2장(반경 3). 오른쪽 벽은 몸 가장자리에서 1.2~1.5, 왼쪽 벽은 −1.2~−1.5(바닥부터 높이 3).
            // 조각 A는 오른쪽 벽 앞(가장자리 0.8), 조각 B는 오른쪽 벽 뒤(1.9), 상대는 왼쪽 벽 뒤(가장자리 1.6).
            const float x = -6f;
            var arena = Arena(config,
                new ArenaBox(TerrainKind.Solid, x + h + 1.2f, Floor, x + h + 1.5f, Floor + 3f),
                new ArenaBox(TerrainKind.Solid, x - h - 1.5f, Floor, x - h - 1.2f, Floor + 3f));
            var w = World(config, arena, x, x - 2f * h - 1.6f);
            w.State.Fighter0.Augments = Cards(CardCollectionRules.SweepGrab, 2);
            for (int i = 0; i < 5; i++) w.Step(default, default);
            PutLoose(w, 0, new Vec2(x + h + 0.8f, Floor + LooseHalf));
            PutLoose(w, 1, new Vec2(x + h + 1.9f, Floor + LooseHalf));
            Assert.AreEqual(1, GrabOnce(w, 0, 0), "잡기 판정에서 한 번 끌어옴");
            Assert.AreNotEqual(ActionState.Held, w.State.Fighter1.Action, "벽 뒤 상대는 반경 안이어도 잡지 않음");
            Assert.AreEqual(1, HeldCount(w, 0), "벽 앞 조각만 듦");
            Assert.AreEqual(FragmentMode.Loose, w.State.Terrain.GetFragment(1).Mode, "벽 뒤 조각은 그대로");

            // 표시와 판정이 같은 지형 교차: 오른쪽으로는 벽 앞까지, 위로는 반경 끝까지 닿는다.
            var at = w.State.Fighter0.Position;
            float full = h + config.Combat.PowerCards.SweepRadius2;
            float right = FighterCombat.SweepReach(at, new Vec2(1f, 0f), full, w.Arena);
            Assert.AreEqual(x + h + 1.2f - at.X, right, 1e-3f, "벽 면에서 멈춤");
            Assert.AreEqual(full, FighterCombat.SweepReach(at, new Vec2(0f, 1f), full, w.Arena), 1e-5f, "막힘이 없으면 반경 끝까지");
        }

        /// <summary>
        /// 2026-12-08 사용자 요청 "360도 메리트가 너무 강하다, 원래 잡기 거리나 살짝 큰 범위로": 1장은 Main 잡기 상자가 앞으로 닿는
        /// 거리(몸 가장자리에서 BoxOffset + BoxWidth/2 − 몸 반 크기 = 0.68), 2장은 그보다 조금 큰 1.0. 예전 반경 안이던 가장자리 1.5의 등 뒤 상대는 더 잡지 않는다.
        /// </summary>
        [Test]
        public void SweepGrab_DefaultRadius_IsAboutGrabReach_AndNoLongerReachesFarBehind()
        {
            var config = PowerConfig();
            var p = config.Combat.PowerCards;
            ref readonly var g = ref config.Combat.Grab;
            float h = config.HalfBody;
            Assert.AreEqual(g.BoxOffset + g.BoxWidth * .5f - h, p.SweepRadius1, 1e-4f, "1장 = 원래 잡기 거리");
            Assert.AreEqual(1f, p.SweepRadius2, 1e-4f, "2장 = 조금 큰 범위");

            foreach (var (gap, caught) in new[] { (1.5f, false), (0.05f, true) })
            {
                var w = World(config, WallArena(config, wall: false), -6f, -6f - 2f * h - gap);
                w.State.Fighter0.Augments = Cards(CardCollectionRules.SweepGrab, 2);
                for (int i = 0; i < 5; i++) w.Step(default, default);
                Assert.AreEqual(1, GrabOnce(w, 0, 0), "잡기 판정에서 한 번");
                Assert.AreEqual(caught, w.State.Fighter1.Action == ActionState.Held, $"등 뒤 가장자리 {gap}");
            }
        }

        [Test]
        public void SweepGrab_WhiffStillSweeps_OnlyOnceAtJudgeTick_AndOldConfigsDoNothing()
        {
            var config = PowerConfig();
            var w = World(config, WallArena(config, wall: false), -6f, 10f);
            w.State.Fighter0.Augments = Cards(CardCollectionRules.SweepGrab, 1);
            for (int i = 0; i < 5; i++) w.Step(default, default);
            Assert.AreEqual(1, GrabOnce(w, 0, 0), "잡은 것이 없어도 잡기 판정 첫 틱에 한 번(연출 사건)");
            Assert.AreNotEqual(ActionState.Holding, w.State.Fighter0.Action, "잡은 것 없음(헛잡기 규칙은 그대로)");
            Assert.AreEqual(0, HeldCount(w, 0));

            var two = Held(CardCollectionRules.SweepGrab, CardCollectionRules.SweepGrab, CardCollectionRules.LungeGrab, CardCollectionRules.LungeGrab);
            foreach (var old in new[] { PowerConfig(power: false), PowerConfig(cursorCarry: false) })
            {
                Assert.IsFalse(Augments.HoldsMany(two, old), "다중 들기 없음");
                Assert.AreEqual(0f, Augments.SweepRadius(two, old));
                Assert.IsFalse(Augments.LungeCaptures(two, old));
                Assert.AreEqual(0, Augments.LungeHitSlotOwner(two, old));
                Assert.AreEqual(1f, Augments.LungeLaunchScale(two, old));
            }
            // 그 전 설정: 등 뒤 상대를 잡지 않는다.
            var off = PowerConfig(power: false);
            float h = off.HalfBody;
            var w2 = World(off, WallArena(off, wall: false), -6f, -6f - 2f * h - 1.5f);
            w2.State.Fighter0.Augments = two;
            for (int i = 0; i < 5; i++) w2.Step(default, default);
            Assert.AreEqual(0, GrabOnce(w2, 0, 0));
            Assert.AreNotEqual(ActionState.Held, w2.State.Fighter1.Action);
        }

        struct Dash
        {
            public float LaunchSpeed, Reach;
            public bool Captured, HeldAfter;
            public int HpLoss, Shards, Hits;
        }

        /// <summary>
        /// 선수 0이 1단 박치기(오른쪽)를 한다. 앞에 조각 하나(몸 가장자리에서 0.6)와 상대(가장자리 사이 1.5).
        /// 박치기가 끝날 때까지의 출발 속도, 상대를 포획했는지, 끝난 뒤 들기 상태인지, 상대 체력 감소, 든 조각 수.
        /// </summary>
        static Dash LungeInto(int stacks, bool opponentAhead = true)
        {
            var config = PowerConfig();
            float h = config.HalfBody;
            var w = World(config, WallArena(config, wall: false), -8f, opponentAhead ? -8f + 2f * h + 1.5f : 12f);
            w.State.Fighter0.Augments = Cards(CardCollectionRules.LungeGrab, stacks);
            for (int i = 0; i < 5; i++) w.Step(default, default);
            PutLoose(w, 0, new Vec2(-8f + h + 0.6f, Floor + LooseHalf));
            int hp = w.State.Fighter1.Health;
            var d = new Dash();
            for (int i = 0; i < 20; i++) w.Step(AimIn(InputButtons.Charge, 0), default);
            float start = w.State.Fighter0.Position.X;
            w.Step(AimIn(InputButtons.None, 0), default);
            Assert.AreEqual(ActionState.Lunge, w.State.Fighter0.Action);
            for (int e = 0; e < w.Events.Count; e++)
                if (w.Events[e].Type == SimEventType.LungeStart) d.LaunchSpeed = w.Events[e].Strength;
            for (int i = 0; i < 60 && w.State.Fighter0.Action == ActionState.Lunge; i++)
            {
                w.Step(AimIn(InputButtons.None, 0), default);
                d.Captured |= w.State.Fighter1.Action == ActionState.Held;
                d.Hits += Count(w, SimEventType.Hit, 1);
            }
            d.Reach = w.State.Fighter0.Position.X - start;
            w.Step(AimIn(InputButtons.None, 0), default);
            d.HeldAfter = w.State.Fighter0.Action == ActionState.Holding && w.State.Fighter1.Action == ActionState.Held;
            d.HpLoss = hp - w.State.Fighter1.Health;
            d.Shards = HeldCount(w, 0);
            if (d.HeldAfter)
            {
                // 박치기가 끝난 뒤 새 좌클릭으로 모두 던진다.
                var r = ThrowAll(w, 0, 0, 40);
                Assert.IsTrue(r.OtherThrown);
                Assert.AreEqual(d.Shards, r.Throws);
                Assert.AreEqual(0, r.ShardHitsOnOther, "함께 던진 상대는 그 조각에 맞지 않음");
            }
            return d;
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void LungeGrab_CapturesOpponentAndShardsOnPath_NoDamage_HoldsAfter(int stacks)
        {
            var p = PowerCardParams.Default;
            var d = LungeInto(stacks);
            TestContext.WriteLine($"stacks {stacks} speed {d.LaunchSpeed} captured {d.Captured} heldAfter {d.HeldAfter} loss {d.HpLoss} shards {d.Shards} hits {d.Hits}");
            if (stacks == 0)
            {
                Assert.IsFalse(d.Captured, "카드 없으면 박치기는 예전처럼 부딪힘");
                Assert.AreEqual(0, d.Shards);
                return;
            }
            Assert.IsTrue(d.Captured, "경로의 상대를 붙잡음");
            Assert.IsTrue(d.HeldAfter, "박치기가 끝나면 든 채로 들기 상태");
            Assert.AreEqual(0, d.HpLoss, "직접 피해 없음");
            Assert.AreEqual(0, d.Hits, "박치기 명중 없음(포획이 그 자리를 차지)");
            Assert.AreEqual(1, d.Shards, "경로의 조각도 듦");
            var one = LungeInto(1, opponentAhead: false);
            var two = LungeInto(2, opponentAhead: false);
            Assert.AreEqual(one.LaunchSpeed * p.LungeGrabSpeed2, two.LaunchSpeed, 1e-3f, "2장은 출발 속도 1.2배");
            Assert.AreEqual(one.LaunchSpeed, LungeInto(0, opponentAhead: false).LaunchSpeed, 1e-3f, "1장은 출발 속도 그대로");
            Assert.Greater(two.Reach, one.Reach, "2장은 더 멀리");
        }

        [Test]
        public void Rule09_LungeHitSlot_CaptureTakesThePlace_SweepJoinsAtLaunch_NoDoubleGrab()
        {
            var config = WideSweep(PowerConfig());
            float h = config.HalfBody;
            Assert.AreEqual(CardCollectionRules.LungeGrab, Augments.LungeHitSlotOwner(Cards(CardCollectionRules.LungeGrab, 1), config), "자리를 돌진 잡기가 차지");
            Assert.AreEqual(0, Augments.LungeHitSlotOwner(Cards(CardCollectionRules.SweepGrab, 2), config), "자리를 쓰지 않는 카드는 자리 주인이 아님");

            // 돌진 잡기 + 싹쓸이: 박치기 출발이 "잡기 판정"이라 출발할 때 등 뒤 반경 안의 상대와 조각도 끌어온다. 잡기는 한 번만.
            var w = World(config, WallArena(config, wall: false), -6f, -6f - 2f * h - 1.5f);
            w.State.Fighter0.Augments = Held(CardCollectionRules.LungeGrab, CardCollectionRules.SweepGrab);
            for (int i = 0; i < 5; i++) w.Step(default, default);
            PutLoose(w, 0, new Vec2(-6f - h - 1.0f, Floor + LooseHalf));
            for (int i = 0; i < 20; i++) w.Step(AimIn(InputButtons.Charge, 0), default);
            int grabs = 0, sweeps = 0, hits = 0;
            for (int i = 0; i < 60; i++)
            {
                w.Step(AimIn(InputButtons.None, 0), default);
                grabs += Count(w, SimEventType.Grab, 1);
                sweeps += Count(w, SimEventType.SweepGrab, 0);
                hits += Count(w, SimEventType.Hit, 1);
                if (w.State.Fighter0.Action != ActionState.Lunge && i > 0) break;
            }
            Assert.AreEqual(1, sweeps, "출발할 때 한 번 끌어옴");
            Assert.AreEqual(1, grabs, "상대 포획은 한 번");
            Assert.AreEqual(0, hits);
            Assert.AreEqual(ActionState.Held, w.State.Fighter1.Action);
            Assert.AreEqual(1, HeldCount(w, 0), "등 뒤 반경 안 조각도 듦");
        }

        [Test]
        public void Rule13_MultiHold_HitOrKnockout_ReleasesEverything()
        {
            var config = WideSweep(PowerConfig());
            float h = config.HalfBody;

            // 피격: 든 조각을 모두 떨어뜨리고 상대도 풀려난다.
            var w = World(config, WallArena(config, wall: false), -6f, -6f - 2f * h - 1.5f);
            w.State.Fighter0.Augments = Cards(CardCollectionRules.SweepGrab, 2);
            for (int i = 0; i < 5; i++) w.Step(default, default);
            PutLoose(w, 1, new Vec2(-6f + h + 1.0f, Floor + LooseHalf));
            PutLoose(w, 2, new Vec2(-6f + h + 2.0f, Floor + LooseHalf));
            GrabOnce(w, 0, 0);
            Assert.AreEqual(2, HeldCount(w, 0));
            Assert.AreEqual(ActionState.Held, w.State.Fighter1.Action);
            // 상대가 아닌 쪽(던져진 조각)에 맞는다(잡힌 상대는 칠 수 없다).
            PlaceShotAt(w, 0, w.State.Fighter0.Position - new Vec2(1.2f, 0f), 1);
            bool hit = false;
            for (int i = 0; i < 10 && !hit; i++)
            {
                w.Step(default, default);
                hit = Count(w, SimEventType.FragmentHit, 0) > 0;
            }
            Assert.IsTrue(hit, "던진 조각에 맞음");
            w.Step(default, default);
            Assert.AreEqual(0, HeldCount(w, 0), "맞으면 든 조각을 모두 떨어뜨림");
            Assert.AreNotEqual(ActionState.Held, w.State.Fighter1.Action, "잡혀 있던 상대도 풀려남");

            // KO: 쓰러진 선수가 든 상대·조각을 모두 놓는다.
            var k = World(config, WallArena(config, wall: false), -6f, -6f - 2f * h - 1.5f);
            k.State.Fighter0.Augments = Cards(CardCollectionRules.SweepGrab, 2);
            for (int i = 0; i < 5; i++) k.Step(default, default);
            PutLoose(k, 1, new Vec2(-6f + h + 1.0f, Floor + LooseHalf));
            GrabOnce(k, 0, 0);
            Assert.AreEqual(1, HeldCount(k, 0));
            k.State.Fighter0.Health = 0;
            k.Step(default, default);
            Assert.AreEqual(MatchPhase.KO, k.State.Match.Phase);
            Assert.AreEqual(0, HeldCount(k, 0), "KO면 든 조각을 놓음");
            Assert.AreEqual(FragmentMode.Loose, k.State.Terrain.GetFragment(1).Mode);
            Assert.AreNotEqual(ActionState.Held, k.State.Fighter1.Action, "KO면 잡힌 상대를 놓음");

            // 라운드 끝: 새 라운드는 조각과 선수를 처음부터 만든다(든 것이 남지 않음).
            int round = k.State.Match.Round;
            for (int i = 0; i < 3000 && !(k.State.Match.Round != round && k.State.Match.Phase == MatchPhase.Fighting); i++)
                k.Step(default, default);
            if (k.State.Match.Round != round)
            {
                Assert.AreEqual(0, HeldCount(k, 0) + HeldCount(k, 1), "새 라운드에 든 조각 없음");
                Assert.AreNotEqual(ActionState.Held, k.State.Fighter1.Action);
                Assert.AreNotEqual(ActionState.Holding, k.State.Fighter0.Action);
            }
            else
                TestContext.WriteLine($"새 라운드까지 진행하지 못함(단계 {k.State.Match.Phase}): 라운드 시작 초기화는 TerrainDestruction.Init이 맡는다");
        }

        [Test]
        public void Rule01_MinedByOne_SweptAndThrownByTheOther_BlastBelongsToThrower()
        {
            // A(선수 0)가 채굴로 만든 조각을 B(선수 1)가 싹쓸이로 들어 유성화로 던지면 폭발은 B 것이다(대상과 주인, 규칙 1).
            var config = WideSweep(PowerConfig());
            float h = config.HalfBody;
            var arena = WallArena(config);
            var w = World(config, arena, -10f, -12f);
            w.State.Fighter0.Augments = Cards(CardCollectionRules.ShardMining, 1);
            w.State.Fighter1.Augments = Held(CardCollectionRules.SweepGrab, CardCollectionRules.Meteor);
            Assert.AreEqual(1, MineInto(w), "A가 조각 하나를 캠");
            int slot = -1;
            for (int i = 0; i < TerrainState.FragmentCapacity; i++)
                if (w.State.Terrain.GetFragment(i).Mode == FragmentMode.Loose) slot = i;
            Assert.GreaterOrEqual(slot, 0);
            var shard = PropState.At(w.State.Props, arena.FragmentBody(slot)).Position;
            ref var a = ref w.State.Fighter0;
            a.Position = new Vec2(-12f, Floor + h);
            a.Velocity = Vec2.Zero;
            a.RestartAction(ActionState.Airborne);
            ref var b = ref w.State.Fighter1;
            b.Position = new Vec2(shard.X - h - 1.0f, Floor + h);
            b.Velocity = Vec2.Zero;
            b.RestartAction(ActionState.Airborne);
            for (int i = 0; i < 10; i++) w.Step(default, default);
            int hp = w.State.Fighter0.Health;
            GrabOnce(w, 1, 0);
            Assert.AreEqual(1, HeldCount(w, 1), "B가 A의 조각을 듦");
            int blastsB = 0, blastsA = 0;
            for (int i = 0; i < 40; i++)
            {
                StepAs(w, 1, AimIn(i == 0 ? InputButtons.Grab : InputButtons.None, 0));
                for (int e = 0; e < w.Events.RuleCount; e++)
                {
                    var ev = w.Events.Rule(e);
                    if (ev.Type != SimEventType.MeteorBlast) continue;
                    if (ev.Fighter == 1) blastsB++; else blastsA++;
                }
            }
            Assert.AreEqual(1, blastsB, "던진 B의 유성화로 벽에서 한 번 터짐");
            Assert.AreEqual(0, blastsA, "캔 A의 것이 아님");
            Assert.AreEqual(hp, w.State.Fighter0.Health, "멀리 있는 A는 맞지 않음");
        }

        [Test]
        public void Rule07_LungeGrabMining_ShardsFromItsOwnBreakAreNotCaptured()
        {
            // 돌진 잡기의 3단 포획 돌진도 지형을 부수고 채굴이 반응한다(2026-12-08 사용자 결정). 그 박치기가 판 조각은 같은 박치기가 들지 않는다.
            var config = PowerConfig();
            var w = World(config, WallArena(config), -10f, -12f);
            w.State.Fighter0.Augments = Held(CardCollectionRules.LungeGrab, CardCollectionRules.ShardMining);
            Assert.AreEqual(1, MineInto(w), "포획 돌진도 채굴");
            Assert.AreEqual(0, HeldCount(w, 0), "방금 판 조각은 들지 않음(연쇄 한 단계)");
            Assert.AreEqual(1, Live(w.State.Terrain));
        }

        [Test]
        public void Rule08_BundleShardsBlastSameTick_DamageOnce()
        {
            // 싹쓸이로 든 조각 셋이 유성화로 같은 틱에 같은 벽에서 터지면 피해는 한 번(같은 틱 겹침, 규칙 8).
            // 칸 지형은 면이 고르지 않아 셋을 거의 같은 높이(0.05 간격)에 겹쳐 같은 칸 면에 닿게 한다.
            var config = PowerConfig();
            var p = config.Combat.PowerCards;
            var w = World(config, WallArena(config), -12f, 1f);
            w.State.Fighter0.Augments = Held(CardCollectionRules.SweepGrab, CardCollectionRules.Meteor);
            w.Step(default, default);
            int hp = w.State.Fighter1.Health;
            for (int k = 0; k < 3; k++)
                PlaceShotAt(w, k, new Vec2(-3f, Floor + 1.6f + k * 0.05f), 0);
            int sameTick = 0, total = 0;
            for (int i = 0; i < 20; i++)
            {
                int before = w.State.Fighter1.Health;
                w.Step(default, default);
                int blasts = Rules(w, SimEventType.MeteorBlast, 0);
                total += blasts;
                int loss = before - w.State.Fighter1.Health;
                Assert.LessOrEqual(loss, p.MeteorDamage, "한 틱 폭발 피해는 한 번");
                Assert.LessOrEqual(Count(w, SimEventType.Hit, 1), 1, "한 틱 명중(밀림)도 한 번");
                if (blasts >= 2 && sameTick == 0)
                {
                    sameTick = blasts;
                    Assert.AreEqual(p.MeteorDamage, loss, "같은 틱에 겹친 폭발: 피해 한 번");
                }
            }
            Assert.AreEqual(3, total, "조각마다 터짐(발동 단위는 조각 하나)");
            Assert.AreEqual(3, sameTick, "셋이 같은 틱에 터짐");
            Assert.AreEqual(p.MeteorDamage, hp - w.State.Fighter1.Health, "피해는 한 번");
        }

        // 카드 5단계(2026-12-09): 투척 점멸(1009) ----------------------------------------------------------------------------

        static ref FighterState Fighter(SimWorld w, int index) => ref index == 0 ? ref w.State.Fighter0 : ref w.State.Fighter1;

        /// <summary>선수 thrower가 점멸 대기 묶음을 가진 상태로 만든다(투척 시작 사건을 거치지 않는 규칙 검사용).</summary>
        static void ArmBlink(SimWorld w, int thrower, bool opponent, int shots)
        {
            ref var f = ref Fighter(w, thrower);
            f.Blink = (byte)(TerrainDestruction.BlinkPending | (opponent ? TerrainDestruction.BlinkOpponent : 0));
            f.BlinkShots = (byte)shots;
        }

        static void Contact(SimWorld w, int thrower, Vec2 at, Vec2 direction, float when, int order) =>
            w.Events.AddRule(new SimEvent(w.State.Tick, SimEventType.ThrowContact, thrower, at, direction, when) { Amount = order });

        struct BlinkTrace
        {
            public int Blinks, Moves, Contacts, Blasts, BlinkTick, BlastTick;
            public Vec2 ArrivedAt, BlastAt, VelocityAtArrival;
        }

        static void Trace(SimWorld w, ref BlinkTrace t, int tick)
        {
            t.Contacts += Rules(w, SimEventType.ThrowContact, 0);
            for (int e = 0; e < w.Events.Count; e++)
            {
                var ev = w.Events[e];
                if (ev.Type != SimEventType.ThrowBlink || ev.Fighter != 0) continue;
                t.Blinks++;
                if (ev.Strength > 0f) t.Moves++;
                t.BlinkTick = tick;
                t.ArrivedAt = w.State.Fighter0.Position;
                t.VelocityAtArrival = w.State.Fighter0.Velocity;
                Assert.AreEqual(ev.Position.X, w.State.Fighter0.Position.X, 1e-5f, "연출 사건 위치 = 도착 위치");
            }
            for (int e = 0; e < w.Events.RuleCount; e++)
            {
                var ev = w.Events.Rule(e);
                if (ev.Type != SimEventType.MeteorBlast) continue;
                t.Blasts++;
                t.BlastTick = tick;
                t.BlastAt = ev.Position;
            }
        }

        /// <summary>
        /// 실제 조작: 선수 0이 앞의 조각을 들고 오른쪽 벽(x 2~3)으로 던진다. 카드가 있으면 투척 시작에서 대기 묶음이 열리고,
        /// 조각이 벽에 처음 닿은 틱에 던진 사람이 벽 앞(날아온 쪽)에 나타난다. 카드가 없거나 그 전 설정이면 아무 일도 없다.
        /// </summary>
        [TestCase(1, true, true)]
        [TestCase(0, true, false)]
        [TestCase(1, false, false)]
        public void ThrowBlink_ThrownShardHitsWall_ThrowerAppearsOnApproachSide(int stacks, bool power, bool blinks)
        {
            var config = PowerConfig(power: power);
            float h = config.HalfBody;
            var w = World(config, WallArena(config), -4f, -12f);
            w.State.Fighter0.Augments = Cards(CardCollectionRules.ThrowBlink, stacks);
            for (int i = 0; i < 5; i++) w.Step(default, default);
            PutLoose(w, 0, new Vec2(-4f + h + 0.3f, Floor + LooseHalf));
            GrabOnce(w, 0, 0);
            Assert.AreEqual(1, HeldCount(w, 0), "조각 하나를 듦");
            var trace = new BlinkTrace();
            bool armed = false;
            for (int i = 0; i < 40; i++)
            {
                StepAs(w, 0, AimIn(i == 0 ? InputButtons.Grab : InputButtons.None, 0));
                armed |= TerrainDestruction.BlinkWaiting(w.State.Fighter0);
                Trace(w, ref trace, i);
            }
            TestContext.WriteLine($"stacks {stacks} power {power}: armed {armed} contacts {trace.Contacts} blinks {trace.Blinks} moves {trace.Moves} at {trace.ArrivedAt}");
            if (!blinks)
            {
                Assert.IsFalse(armed, "대기 묶음 없음");
                Assert.AreEqual(0, trace.Contacts, "판정용 첫 충돌 사건 없음");
                Assert.AreEqual(0, trace.Blinks);
                Assert.AreEqual(0, w.State.Fighter0.Blink);
                return;
            }
            Assert.IsTrue(armed, "투척 시작에서 대기");
            Assert.AreEqual(1, trace.Blinks, "묶음당 한 번");
            Assert.AreEqual(1, trace.Moves, "옮김");
            Assert.Less(trace.ArrivedAt.X, 2f - h + 1e-3f, "벽 앞(날아온 쪽)");
            Assert.Greater(trace.ArrivedAt.X, 2f - h - config.Combat.PowerCards.BlinkSearchReach - 0.5f, "충돌점 가까이");
            Assert.AreEqual(0f, trace.VelocityAtArrival.X, 1e-6f, "도착하면 속도 0");
            Assert.AreEqual(0f, trace.VelocityAtArrival.Y, 1e-6f);
            Assert.IsFalse(TerrainDestruction.BlinkWaiting(w.State.Fighter0), "대기는 끝남");
        }

        [Test]
        public void ThrowBlink_Arrival_LocksInputForLockTicks_ThenRecordClears()
        {
            var config = PowerConfig();
            var p = config.Combat.PowerCards;
            var w = World(config, WallArena(config), -12f, 12f);
            w.State.Fighter0.Augments = Cards(CardCollectionRules.ThrowBlink, 1);
            w.Step(default, default);
            PlaceShotAt(w, 0, new Vec2(-3f, Floor + 1.6f), 0);
            ArmBlink(w, 0, false, 1);
            var trace = new BlinkTrace();
            for (int i = 0; i < 30 && trace.Blinks == 0; i++)
            {
                w.Step(default, default);
                Trace(w, ref trace, i);
            }
            Assert.AreEqual(1, trace.Moves, "벽에 닿은 틱에 옮김");
            Assert.AreNotEqual(0, w.State.Fighter0.Blink & TerrainDestruction.BlinkLockMask, "행동 불가 시작 틱 기록(규칙 11)");
            Assert.AreEqual(0, w.State.Fighter0.BlinkShots);

            // 도착 다음 틱부터 BlinkLockTicks 동안 이동·버튼 입력이 없다(왼쪽으로 가려 해도 x 그대로). 그 뒤 다시 움직인다.
            var left = new InputFrame(-1, 0, InputButtons.None);
            float x = w.State.Fighter0.Position.X;
            int locked = 0;
            for (int i = 0; i < p.BlinkLockTicks + 4; i++)
            {
                bool isLocked = TerrainDestruction.BlinkLocked(w.State.Fighter0, w.State.Tick + 1, config);
                w.Step(left, default);
                if (isLocked)
                {
                    locked++;
                    Assert.AreEqual(x, w.State.Fighter0.Position.X, 1e-5f, $"행동 불가 {locked}틱째: 입력 없음");
                }
            }
            Assert.AreEqual(p.BlinkLockTicks, locked, "행동 불가 길이 = BlinkLockTicks");
            Assert.Less(w.State.Fighter0.Position.X, x - 1e-3f, "풀리면 다시 움직임");
            Assert.AreEqual(0, w.State.Fighter0.Blink, "행동 불가가 끝나면 기록을 지움");
        }

        [Test]
        public void ThrowBlink_NoFreeSpot_SpentAndStays()
        {
            var config = PowerConfig();
            float h = config.HalfBody;
            var arena = OpenArena(config);
            var w = World(config, arena, -12f, 10f);
            w.Step(default, default);
            var at = new Vec2(0f, Floor + 4f);
            var origin = at - new Vec2(h + .02f, 0f);

            // 찾는 범위를 0으로 줄이고 기준 자리에 상대 몸을 두면 빈자리가 없다: 점멸만 쓰고 제자리.
            var combat = config.Combat;
            combat.PowerCards.BlinkSearchReach = 0f;
            var narrow = new SimConfig(config.Movement, config.Match, combat, config.Rules, config.Augments);
            w.State.Fighter1.Position = origin;
            var from = w.State.Fighter0.Position;
            ArmBlink(w, 0, false, 1);
            w.Events.Clear();
            Contact(w, 0, at, new Vec2(1f, 0f), 0f, 1);
            TerrainDestruction.ResolveBlinks(ref w.State, narrow, arena, w.Events);
            Assert.AreEqual(1, Count(w, SimEventType.ThrowBlink, 0), "점멸을 씀(연출 사건)");
            Assert.AreEqual(from.X, w.State.Fighter0.Position.X, 1e-6f, "제자리");
            Assert.AreEqual(from.Y, w.State.Fighter0.Position.Y, 1e-6f);
            Assert.AreEqual(0, w.State.Fighter0.Blink, "대기도 행동 불가도 없음");

            // 기본 범위: 상대 몸을 피해 옆 빈자리로.
            ArmBlink(w, 0, false, 1);
            w.Events.Clear();
            Contact(w, 0, at, new Vec2(1f, 0f), 0f, 1);
            TerrainDestruction.ResolveBlinks(ref w.State, config, arena, w.Events);
            var spot = w.State.Fighter0.Position;
            Assert.AreNotEqual(from.X, spot.X, "옮김");
            Assert.IsTrue(SimMath.Abs(spot.X - origin.X) >= 2f * h - 1e-4f || SimMath.Abs(spot.Y - origin.Y) >= 2f * h - 1e-4f, "상대 몸과 겹치지 않음");
            Assert.LessOrEqual(SimMath.Abs(spot.Y - origin.Y), config.Combat.PowerCards.BlinkSearchReach + 1e-4f, "찾는 범위 안");
        }

        [Test]
        public void Rule14_BlinkSameTickContacts_EarliestFirst_TiesOpponentThenSlot()
        {
            var config = PowerConfig();
            float h = config.HalfBody;
            var arena = OpenArena(config);
            var w = World(config, arena, -12f, 12f);
            w.Step(default, default);
            var right = new Vec2(1f, 0f);
            Vec2 Spot(Vec2 at) => at - right * (h + .02f);

            // 같은 때(0.5): 던진 상대(순서 0) → 파편 자리 0(순서 1) → 자리 2(순서 3).
            ArmBlink(w, 0, true, 0b101);
            w.Events.Clear();
            Contact(w, 0, new Vec2(-4f, 0f), right, .5f, 3);
            Contact(w, 0, new Vec2(0f, 0f), right, .5f, 0);
            Contact(w, 0, new Vec2(4f, 0f), right, .5f, 1);
            Contact(w, 1, new Vec2(8f, 0f), right, 0f, 0); // 다른 선수의 후보는 고르지 않는다(선수 1은 대기도 없음).
            TerrainDestruction.ResolveBlinks(ref w.State, config, arena, w.Events);
            Assert.AreEqual(1, Count(w, SimEventType.ThrowBlink, 0), "한 번");
            Assert.AreEqual(0, Count(w, SimEventType.ThrowBlink, 1));
            Assert.AreEqual(Spot(new Vec2(0f, 0f)).X, w.State.Fighter0.Position.X, 1e-4f, "동률이면 던진 상대");

            // 먼저 닿은 것(때가 작은 것)이 순서보다 먼저다.
            ArmBlink(w, 0, true, 0b101);
            w.Events.Clear();
            Contact(w, 0, new Vec2(-4f, 2f), right, .5f, 0);
            Contact(w, 0, new Vec2(4f, 2f), right, .2f, 3);
            TerrainDestruction.ResolveBlinks(ref w.State, config, arena, w.Events);
            Assert.AreEqual(Spot(new Vec2(4f, 2f)).X, w.State.Fighter0.Position.X, 1e-4f, "먼저 닿은 파편");
            Assert.AreEqual(Spot(new Vec2(4f, 2f)).Y, w.State.Fighter0.Position.Y, 1e-4f);
        }

        /// <summary>
        /// 규칙 6: 점멸은 "투척물 첫 충돌", 유성화는 "투척물 비행 끝"에 반응한다. 유성화 + 관통 + 점멸이면 첫 벽에서 점멸, 비행이 끝나는 곳에서 폭발이 따로 난다.
        /// 던진 상대와 던진 파편 모두 같다.
        /// </summary>
        [Test]
        public void Rule06_MeteorPiercePlusBlink_BlinkAtFirstWall_BlastWhereFlightEnds()
        {
            var config = PowerConfig();
            float h = config.HalfBody;
            var three = Held(CardCollectionRules.Meteor, CardCollectionRules.PierceThrow, CardCollectionRules.ThrowBlink);

            // 던진 상대.
            var w = World(config, TwoWalls(config), -12f, -10f);
            w.State.Fighter0.Augments = three;
            for (int i = 0; i < 3; i++) w.Step(default, default);
            ThrowRight(w, new Vec2(-1f, Floor + ThrowHeight));
            ArmBlink(w, 0, true, 0);
            var body = new BlinkTrace();
            for (int i = 0; i < 70; i++)
            {
                w.Step(default, default);
                Trace(w, ref body, i);
            }
            TestContext.WriteLine($"thrown: blink {body.Blinks}@{body.BlinkTick} at {body.ArrivedAt} blast {body.Blasts}@{body.BlastTick} at {body.BlastAt}");
            Assert.AreEqual(1, body.Moves, "점멸 한 번");
            Assert.AreEqual(1, body.Blasts, "폭발 한 번");
            Assert.Less(body.ArrivedAt.X, 2f - h + 1e-3f, "첫 벽 앞으로 점멸");
            Assert.Greater(body.ArrivedAt.X, -1f);
            Assert.Greater(body.BlastAt.X, 6.5f, "폭발은 두 번째 벽 뒤(비행 끝)");
            Assert.Less(body.BlinkTick, body.BlastTick, "첫 충돌이 비행 끝보다 먼저");

            // 던진 파편.
            var config2 = PowerConfig();
            var w2 = World(config2, TwoWalls(config2), -12f, 12f);
            w2.State.Fighter0.Augments = three;
            w2.Step(default, default);
            PlaceShot(w2, new Vec2(-3f, Floor + ThrowHeight), 0);
            ArmBlink(w2, 0, false, 1);
            var shard = new BlinkTrace();
            for (int i = 0; i < config2.Combat.Destruct.ShotMaxTicks + 5 && w2.State.Terrain.GetFragment(0).Mode != FragmentMode.None; i++)
            {
                w2.Step(default, default);
                Trace(w2, ref shard, i);
            }
            TestContext.WriteLine($"shard: blink {shard.Blinks}@{shard.BlinkTick} at {shard.ArrivedAt} blast {shard.Blasts}@{shard.BlastTick} at {shard.BlastAt}");
            Assert.AreEqual(1, shard.Moves, "점멸 한 번");
            Assert.AreEqual(1, shard.Blasts, "폭발 한 번");
            Assert.Less(shard.ArrivedAt.X, 2f - h + 1e-3f, "관통해도 첫 벽에서 점멸");
            Assert.Greater(shard.ArrivedAt.X, -3f);
            Assert.Greater(shard.BlastAt.X, 7f, "폭발은 비행 끝");
            Assert.Less(shard.BlinkTick, shard.BlastTick);
        }

        [Test]
        public void Rule06_BlinkManyTargetsInBundle_OnlyOncePerBundle()
        {
            // 다중 들기 묶음(던진 상대 + 파편 셋)이 서로 다른 틱에 닿아도 점멸은 묶음당 한 번(규칙 1·6). 옮긴 뒤에는 후보도 남기지 않는다.
            var config = PowerConfig();
            float h = config.HalfBody;
            var w = World(config, WallArena(config), -12f, -10f);
            w.State.Fighter0.Augments = Cards(CardCollectionRules.ThrowBlink, 1);
            for (int i = 0; i < 3; i++) w.Step(default, default);
            ThrowRight(w, new Vec2(-1f, Floor + ThrowHeight));
            PlaceShotAt(w, 0, new Vec2(-3f, Floor + 1.6f), 0);
            PlaceShotAt(w, 1, new Vec2(-5f, Floor + 1.0f), 0);
            PlaceShotAt(w, 2, new Vec2(-7f, Floor + 2.2f), 0);
            ArmBlink(w, 0, true, 0b111);
            var trace = new BlinkTrace();
            int contactsAfter = 0;
            for (int i = 0; i < 60; i++)
            {
                w.Step(default, default);
                if (trace.Blinks > 0) contactsAfter += Rules(w, SimEventType.ThrowContact, 0);
                Trace(w, ref trace, i);
            }
            TestContext.WriteLine($"bundle: contacts {trace.Contacts} blinks {trace.Blinks}@{trace.BlinkTick} at {trace.ArrivedAt}");
            Assert.AreEqual(1, trace.Blinks, "묶음당 한 번");
            Assert.AreEqual(0, contactsAfter, "옮긴 뒤 같은 묶음의 충돌은 후보가 아님");
            Assert.Less(trace.ArrivedAt.X, 2f - h + 1e-3f, "가장 먼저 닿은 것(던진 상대)이 닿은 벽 앞");
            Assert.AreEqual(0, w.State.Fighter0.BlinkShots);
            Assert.IsFalse(TerrainDestruction.BlinkWaiting(w.State.Fighter0));
        }

        [Test]
        public void ThrowBlink_Cancels_WhenThrowerHit_OrProjectilesVanishWithoutContact()
        {
            var config = PowerConfig();
            var arena = OpenArena(config);

            // 던진 사람이 맞음(경직): 같은 틱에 첫 충돌이 있어도 해제가 먼저.
            var w = World(config, arena, -12f, 10f);
            w.Step(default, default);
            var from = w.State.Fighter0.Position;
            ArmBlink(w, 0, false, 1);
            w.State.Fighter0.RestartAction(ActionState.Hitstun);
            w.State.Fighter0.StunTicks = 10;
            w.Events.Clear();
            Contact(w, 0, new Vec2(0f, 0f), new Vec2(1f, 0f), 0f, 1);
            TerrainDestruction.ResolveBlinks(ref w.State, config, arena, w.Events);
            Assert.AreEqual(0, Count(w, SimEventType.ThrowBlink, 0), "맞으면 점멸 없음");
            Assert.AreEqual(from.X, w.State.Fighter0.Position.X, 1e-6f);
            Assert.AreEqual(0, w.State.Fighter0.Blink, "대기 해제");

            // 파편이 지형 없이 맵 밖으로 나감(유성화가 없으면 맵 밖에서 최대 비행 시간까지 난다): 첫 충돌이 없고 대기가 끝난다.
            var w2 = World(config, arena, -12f, -10f);
            w2.Step(default, default);
            PlaceShot(w2, new Vec2(10f, Floor + ThrowHeight), 0);
            ArmBlink(w2, 0, false, 1);
            var trace = new BlinkTrace();
            for (int i = 0; i < config.Combat.Destruct.ShotMaxTicks + 5; i++)
            {
                w2.Step(default, default);
                Trace(w2, ref trace, i);
            }
            Assert.AreEqual(FragmentMode.None, w2.State.Terrain.GetFragment(0).Mode, "비행이 끝남");
            Assert.AreEqual(0, trace.Contacts, "맵 밖으로 나간 것은 충돌이 아님");
            Assert.AreEqual(0, trace.Blinks);
            Assert.IsFalse(TerrainDestruction.BlinkWaiting(w2.State.Fighter0), "투척물이 모두 사라지면 대기 해제");

            // 최대 비행 시간을 넘김: 그 자리에서 사라지고 점멸 없음.
            var w3 = World(config, arena, -12f, -10f);
            w3.Step(default, default);
            PlaceShot(w3, new Vec2(0f, Floor + ThrowHeight), 0);
            var shot = w3.State.Terrain.GetFragment(0);
            shot.Ticks = (short)(config.Combat.Destruct.ShotMaxTicks + 1);
            w3.State.Terrain.SetFragment(0, shot);
            ArmBlink(w3, 0, false, 1);
            var trace3 = new BlinkTrace();
            for (int i = 0; i < 3; i++)
            {
                w3.Step(default, default);
                Trace(w3, ref trace3, i);
            }
            Assert.AreEqual(0, trace3.Blinks);
            Assert.IsFalse(TerrainDestruction.BlinkWaiting(w3.State.Fighter0));
        }

        [Test]
        public void ThrowBlink_NewThrowReplacesBundle_MultiHoldJoinsOnce()
        {
            var config = PowerConfig();
            var card = Cards(CardCollectionRules.ThrowBlink, 1);
            var victim = new FighterState();

            // 새 던지기(상대 하나)는 이전 묶음의 대기를 덮어쓴다. 행동 불가 기록은 그대로.
            var thrower = new FighterState { Augments = card, Blink = (byte)(TerrainDestruction.BlinkPending | 5), BlinkShots = 0b11 };
            TerrainDestruction.BeginBlinkThrow(ref thrower, victim, config);
            Assert.AreEqual(TerrainDestruction.BlinkPending | TerrainDestruction.BlinkOpponent | 5, thrower.Blink);
            Assert.AreEqual(0, thrower.BlinkShots, "이전 파편은 묶음에서 빠짐");

            // 다중 들기 묶음(같은 입력이 파편과 함께 이미 묶음을 열었다): 상대를 더한다.
            victim.BundleThrown = 1;
            thrower = new FighterState { Augments = card, Blink = TerrainDestruction.BlinkPending, BlinkShots = 0b11 };
            TerrainDestruction.BeginBlinkThrow(ref thrower, victim, config);
            Assert.AreEqual(TerrainDestruction.BlinkPending | TerrainDestruction.BlinkOpponent, thrower.Blink);
            Assert.AreEqual(0b11, thrower.BlinkShots, "파편은 그대로 한 묶음");

            // 그 묶음이 이미 점멸을 썼으면 더하지 않는다(묶음당 한 번).
            thrower = new FighterState { Augments = card };
            TerrainDestruction.BeginBlinkThrow(ref thrower, victim, config);
            Assert.AreEqual(0, thrower.Blink);

            // 카드가 없으면 아무것도 하지 않는다.
            victim.BundleThrown = 0;
            thrower = new FighterState();
            TerrainDestruction.BeginBlinkThrow(ref thrower, victim, config);
            Assert.AreEqual(0, thrower.Blink);
        }

        [Test]
        public void Rule11_BlinkRecords_ClearedOnKnockout()
        {
            var config = PowerConfig();
            var w = World(config, OpenArena(config), -6f, 6f);
            w.Step(default, default);
            w.State.Fighter0.Blink = (byte)(TerrainDestruction.BlinkPending | 3);
            w.State.Fighter0.BlinkShots = 1;
            w.State.Fighter1.Blink = (byte)(TerrainDestruction.BlinkPending | TerrainDestruction.BlinkOpponent | 7);
            w.State.Fighter1.Health = 0;
            w.Step(default, default);
            Assert.AreEqual(MatchPhase.KO, w.State.Match.Phase);
            Assert.AreEqual(0, w.State.Fighter0.Blink, "KO면 대기·행동 불가 기록을 지움");
            Assert.AreEqual(0, w.State.Fighter0.BlinkShots);
            Assert.AreEqual(0, w.State.Fighter1.Blink);
        }

        [Test]
        public void ThrowBlink_OldConfigs_NoEffect()
        {
            var card = Cards(CardCollectionRules.ThrowBlink, 1);
            foreach (var old in new[] { PowerConfig(power: false), PowerConfig(cursorCarry: false, power: false) })
            {
                Assert.IsFalse(Augments.ThrowBlinks(card, old));
                var arena = OpenArena(old);
                var w = World(old, arena, -12f, 10f);
                w.Step(default, default);
                var from = w.State.Fighter0.Position;
                ArmBlink(w, 0, false, 1);
                w.Events.Clear();
                Contact(w, 0, new Vec2(0f, 0f), new Vec2(1f, 0f), 0f, 1);
                TerrainDestruction.ResolveBlinks(ref w.State, old, arena, w.Events);
                Assert.AreEqual(0, Count(w, SimEventType.ThrowBlink, 0));
                Assert.AreEqual(from.X, w.State.Fighter0.Position.X, 1e-6f);
            }
            Assert.IsTrue(Augments.ThrowBlinks(card, PowerConfig()));
        }

        // 묶음 결정론 ----------------------------------------------------------------------------------------

        [Test]
        public void StageFiveCards_RollbackSevenFrames_StaysInSync()
        {
            var config = PowerConfig();
            var arena = TerrainDestruction.PrepareArena(ArenaFiles.LoadByName(MatchRunner.BrawlArenaName), config);
            var w = TestWorlds.Create(MatchPhase.Fighting, 29u, config, arena);
            w.State.Fighter0.Augments = Held(CardCollectionRules.ThrowBlink, CardCollectionRules.Meteor, CardCollectionRules.PierceThrow, CardCollectionRules.SweepGrab);
            w.State.Fighter1.Augments = Held(CardCollectionRules.ThrowBlink, CardCollectionRules.LungeGrab, CardCollectionRules.Meteor);
            // 선수 1이 던진 파편이 날아가는 점멸 대기 상태에서 시작한다(봇은 조각을 거의 던지지 않는다).
            PlaceShot(w, new Vec2(-14f, 2f), 1);
            ArmBlink(w, 1, false, 1);
            var sync = new SyncTest<SimWorld>(w, 7);
            IInputSource p1 = new BrawlChaserBot(() => w, 0, 10), p2 = new BrawlBot(() => w, 1, 0xE55u);
            int blinks = 0, throws = 0;
            for (int t = 0; t < 2400; t++)
            {
                sync.Advance(p1.Poll(t), p2.Poll(t));
                blinks += Count(w, SimEventType.ThrowBlink, 0) + Count(w, SimEventType.ThrowBlink, 1);
                throws += Count(w, SimEventType.Throw, 0) + Count(w, SimEventType.Throw, 1);
            }
            TestContext.WriteLine($"blinks {blinks} throws {throws} phase {w.State.Match.Phase}");
            Assert.Greater(blinks, 0, "점멸이 일어남");
            Assert.AreEqual(0, sync.MismatchCount, sync.FirstMismatch?.ToString());
        }

        [Test]
        public void StageFourCards_RollbackSevenFrames_StaysInSync()
        {
            var config = PowerConfig();
            var arena = TerrainDestruction.PrepareArena(ArenaFiles.LoadByName(MatchRunner.BrawlArenaName), config);
            var w = TestWorlds.Create(MatchPhase.Fighting, 23u, config, arena);
            w.State.Fighter0.Augments = Held(CardCollectionRules.SweepGrab, CardCollectionRules.SweepGrab, CardCollectionRules.LungeGrab, CardCollectionRules.Meteor);
            w.State.Fighter1.Augments = Held(CardCollectionRules.LungeGrab, CardCollectionRules.LungeGrab, CardCollectionRules.SweepGrab, CardCollectionRules.ShardMining);
            PlaceShot(w, new Vec2(-14f, 2f), 1);
            var sync = new SyncTest<SimWorld>(w, 7);
            IInputSource p1 = new BrawlChaserBot(() => w, 0, 10), p2 = new BrawlBot(() => w, 1, 0xD44u);
            int sweeps = 0, grabs = 0, pickups = 0, throws = 0;
            for (int t = 0; t < 2400; t++)
            {
                sync.Advance(p1.Poll(t), p2.Poll(t));
                sweeps += Count(w, SimEventType.SweepGrab, 0) + Count(w, SimEventType.SweepGrab, 1);
                grabs += Count(w, SimEventType.Grab, 0) + Count(w, SimEventType.Grab, 1);
                pickups += Count(w, SimEventType.FragmentPickup, 0) + Count(w, SimEventType.FragmentPickup, 1);
                throws += Count(w, SimEventType.FragmentThrow, 0) + Count(w, SimEventType.FragmentThrow, 1);
            }
            TestContext.WriteLine($"sweep {sweeps} grab {grabs} pickup {pickups} throw {throws} phase {w.State.Match.Phase}");
            Assert.Greater(grabs + sweeps, 0, "잡기가 일어남");
            Assert.AreEqual(0, sync.MismatchCount, sync.FirstMismatch?.ToString());
        }

        [Test]
        public void StageThreeCards_RollbackSevenFrames_StaysInSync()
        {
            var config = PowerConfig();
            var arena = TerrainDestruction.PrepareArena(ArenaFiles.LoadByName(MatchRunner.BrawlArenaName), config);
            var w = TestWorlds.Create(MatchPhase.Fighting, 17u, config, arena);
            w.State.Fighter0.Augments = Held(CardCollectionRules.Meteor, CardCollectionRules.PierceThrow, CardCollectionRules.PierceThrow, CardCollectionRules.Giant);
            w.State.Fighter1.Augments = Held(CardCollectionRules.Meteor, CardCollectionRules.Meteor, CardCollectionRules.PierceThrow, CardCollectionRules.SwellingShard);
            // 선수 1이 던진(유성 2장·관통 1장) 파편이 날아가는 상태에서 시작한다(봇은 파편을 거의 던지지 않는다).
            PlaceShot(w, new Vec2(-14f, 2f), 1);
            var sync = new SyncTest<SimWorld>(w, 7);
            IInputSource p1 = new BrawlChaserBot(() => w, 0, 10), p2 = new BrawlBot(() => w, 1, 0xC33u);
            int blasts = 0, breaks = 0;
            for (int t = 0; t < 2400; t++)
            {
                sync.Advance(p1.Poll(t), p2.Poll(t));
                blasts += Count(w, SimEventType.MeteorBlast, 0) + Count(w, SimEventType.MeteorBlast, 1);
                breaks += Count(w, SimEventType.TerrainBreak, SimEvent.NoFighter);
            }
            TestContext.WriteLine($"blasts {blasts} carve {breaks} phase {w.State.Match.Phase}");
            Assert.Greater(blasts, 0, "유성 폭발이 일어남");
            Assert.AreEqual(0, sync.MismatchCount, sync.FirstMismatch?.ToString());
        }

        [Test]
        public void StageTwoCards_RollbackSevenFrames_StaysInSync()
        {
            var config = PowerConfig();
            var arena = TerrainDestruction.PrepareArena(ArenaFiles.LoadByName(MatchRunner.BrawlArenaName), config);
            var w = TestWorlds.Create(MatchPhase.Fighting, 11u, config, arena);
            w.State.Fighter0.Augments = Held(CardCollectionRules.Giant, CardCollectionRules.Giant, CardCollectionRules.ShardMining, CardCollectionRules.SwellingShard);
            w.State.Fighter1.Augments = Held(CardCollectionRules.Giant, CardCollectionRules.ShardMining, CardCollectionRules.ShardMining, CardCollectionRules.SwellingShard, CardCollectionRules.SwellingShard);
            // 선수 1이 던진(팽창 2장) 조각이 날아가는 상태에서 시작한다(봇은 조각을 거의 던지지 않는다).
            PlaceShot(w, new Vec2(-14f, 2f), 1);
            var sync = new SyncTest<SimWorld>(w, 7);
            IInputSource p1 = new BrawlChaserBot(() => w, 0, 10), p2 = new BrawlBot(() => w, 1, 0xB22u);
            int spawns = 0, throws = 0, hits = 0, shots = 0;
            for (int t = 0; t < 2400; t++)
            {
                var a = p1.Poll(t);
                var b = p2.Poll(t);
                sync.Advance(a, b);
                spawns += Count(w, SimEventType.FragmentSpawn, 0) + Count(w, SimEventType.FragmentSpawn, 1);
                throws += Count(w, SimEventType.FragmentThrow, 0) + Count(w, SimEventType.FragmentThrow, 1);
                hits += Count(w, SimEventType.Hit, 0) + Count(w, SimEventType.Hit, 1);
                shots += Count(w, SimEventType.FragmentHit, 0) + Count(w, SimEventType.FragmentShatter, 1);
            }
            TestContext.WriteLine($"spawn {spawns} throw {throws} hit {hits} shot end {shots} phase {w.State.Match.Phase}");
            Assert.Greater(shots, 0, "던진 조각이 맞거나 부서짐");
            Assert.AreEqual(0, sync.MismatchCount, sync.FirstMismatch?.ToString());
        }
    }
}
