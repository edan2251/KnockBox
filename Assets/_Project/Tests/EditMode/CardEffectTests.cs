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

        // 묶음 결정론 ----------------------------------------------------------------------------------------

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
