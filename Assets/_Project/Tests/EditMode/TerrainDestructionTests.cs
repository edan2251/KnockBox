using Knockbox.Game;
using Knockbox.Simulation;
using NUnit.Framework;

namespace Knockbox.Tests.EditMode
{
    /// <summary>
    /// 리워크 3단계 경기장 부분 파괴(2026-11-25 방사형 금·물리 조각): 맵 준비, 잘리지 않은 조각이 이동을 바꾸지 않음,
    /// 정면 투척(금이 퍼지고 쐐기가 떨어져 틈이 열리고 몸이 빠져나감, 조각은 구조물 물리로 굴러 쉼), 같은 투척은 0.02 옮겨도 같은 결과,
    /// 위·아래로 비껴 맞으면 금 방향이 다름, 벽에 붙어 출발한 박치기도 금을 냄, 같은 자리 반복 충격은 그 금을 늘린 뒤 그 금을 따라 갈라짐,
    /// 어떤 충격도 떨어진 조각보다 훨씬 큰 지형을 지우지 않음, 조각 집기·새 눌림 던지기·명중, 동시 집기 주인 하나, 라운드 초기화, 결정론과 저장·복원.
    /// 2026-11-26 행동 역할: 1단은 충격 연출만, 2단은 금만, 3단은 길 열기, 던지기는 큰 조각. Brawl 실제 지형(오른쪽 발판 끝 얇은 벽·가운데 기둥)으로도 확인한다.
    /// 시험 맵: 32×18 닫힌 상자, 바닥 위 x 2~3에 높이 5 벽(파괴 대상, 밑면은 바닥에 얹힘), 가장자리 바닥·벽·천장은 파괴하지 않는다.
    /// </summary>
    public class TerrainDestructionTests
    {
        const float Floor = -8f;
        const float WallTop = -3f;

        static SimConfig Config(bool destruct = true, bool cursorCarry = false)
        {
            var combat = BrawlParams.Combat(CombatParams.Default, revisedBalance: true, grip: true, slime: cursorCarry);
            if (destruct)
            {
                combat.Destruct = DestructParams.Default;
                combat.Destruct.CursorCarry = cursorCarry;
                combat.Rescue = BoundaryRescueParams.Default;
            }
            return new SimConfig(MovementParams.Default, BrawlParams.Match(MatchParams.Default), combat, RuleSet.Brawl);
        }

        static ArenaDef BaseArena() => new ArenaDef("destruct_test", new[]
        {
            new ArenaBox(TerrainKind.Solid, -16f, -9f, 16f, Floor),
            new ArenaBox(TerrainKind.Solid, -16f, -9f, -15f, 9f),
            new ArenaBox(TerrainKind.Solid, 15f, -9f, 16f, 9f),
            new ArenaBox(TerrainKind.Solid, -16f, 8f, 16f, 9f),
            new ArenaBox(TerrainKind.Solid, 2f, Floor, 3f, WallTop),
        }, new Vec2(-1f, Floor), new Vec2(0.5f, Floor));

        static ArenaDef Arena(SimConfig config) => TerrainDestruction.PrepareArena(BaseArena(), config);

        static SimWorld World(SimConfig config, ArenaDef arena, float x0, float x1)
        {
            float y = Floor + config.HalfBody;
            return TestWorlds.CreateAt(new Vec2(x0, y), new Vec2(x1, y), config, arena);
        }

        static InputFrame In(InputButtons buttons, int aimIndex, int moveX = 0) => new InputFrame(moveX, 0, buttons, AimDirections.Encode(aimIndex));

        static bool Has(SimWorld w, SimEventType type)
        {
            for (int e = 0; e < w.Events.Count; e++)
                if (w.Events[e].Type == type) return true;
            return false;
        }

        static int FragmentCount(in TerrainState t)
        {
            int n = 0;
            for (int i = 0; i < TerrainState.FragmentCapacity; i++) if (t.GetFragment(i).Mode != FragmentMode.None) n++;
            return n;
        }

        static bool Solid(SimWorld w, ArenaDef arena, Vec2 at, float half = 0.03f)
        {
            TerrainDestruction.Sync(w.State, arena);
            return TerrainCollision.OverlapsSolid(at, half, arena);
        }

        /// <summary>남아 있는 파괴 지형의 넓이 합.</summary>
        static float TerrainArea(SimWorld w, ArenaDef arena)
        {
            TerrainDestruction.Sync(w.State, arena);
            float total = 0f;
            for (int slot = 0; slot < arena.PieceCount; slot++)
            {
                int box = arena.PieceBox(slot);
                if (arena.IsRemoved(box)) continue;
                var b = arena.GetBox(box);
                if (!b.IsPolygon) { total += (b.MaxX - b.MinX) * (b.MaxY - b.MinY); continue; }
                float a = 0f;
                for (int i = 0; i < b.Polygon.Count; i++) a += ConvexPolygon.Cross(b.Polygon.Point(i), b.Polygon.Point((i + 1) % b.Polygon.Count));
                total += a * 0.5f;
            }
            return total;
        }

        static float FragmentArea(in TerrainState t)
        {
            float a = 0f;
            for (int i = 0; i < TerrainState.FragmentCapacity; i++)
                if (t.GetFragment(i).Mode != FragmentMode.None) a += TerrainDestruction.FragmentArea(t.GetFragment(i));
            return a;
        }

        /// <summary>P1이 잡아 오른쪽 벽 가운데로 던진다(정면, 속도 48). 벽이 깨지는 틱까지 진행한다.</summary>
        static SimWorld ThrowIntoWall(SimConfig config, ArenaDef arena, float startX = -1.3f)
        {
            var w = World(config, arena, startX, startX + 1.3f);
            w.Step(In(InputButtons.Grab, 0), default);
            w.Step(In(InputButtons.None, 0), default);
            for (int i = 0; i < 20 && w.State.Fighter0.Action != ActionState.Holding; i++)
                w.Step(In(InputButtons.None, 0), default);
            Assert.AreEqual(ActionState.Holding, w.State.Fighter0.Action);
            w.Step(In(InputButtons.Grab, 0), default);
            Assert.AreEqual(ActionState.Thrown, w.State.Fighter1.Action);
            bool broke = false;
            for (int i = 0; i < 30 && !broke; i++)
            {
                w.Step(In(InputButtons.None, 0), default);
                broke = Has(w, SimEventType.TerrainBreak);
            }
            Assert.IsTrue(broke, "정면으로 던져진 몸이 벽을 깸");
            return w;
        }

        /// <summary>속도에 맞는 박치기 출발 단계(실제 조작은 출발 때 FighterState.LungeStage에 기록한다).</summary>
        static byte StageOf(SimConfig config, float speed)
        {
            ref readonly var g = ref config.Combat.Grip;
            return (byte)(speed >= g.Stage3Speed - 0.5f ? 3 : speed >= g.Stage2Speed - 0.5f ? 2 : 1);
        }

        /// <summary>P1을 벽 왼쪽 가까이에 두고 오른쪽으로 박치기 중(속도 speed, 그 속도의 출발 단계)으로 만든 뒤 멈출 때까지 진행한다. 충격 연출(TerrainBump) 수를 돌려준다.</summary>
        static int LungeInto(SimWorld w, float speed, float height = 0f)
        {
            ref var s = ref w.State;
            s.Fighter0.Position = new Vec2(2f - w.Config.HalfBody - 0.25f, Floor + w.Config.HalfBody + height);
            s.Fighter0.RestartAction(ActionState.Lunge);
            s.Fighter0.LungeStage = StageOf(w.Config, speed);
            s.Fighter0.Velocity = new Vec2(speed, 0f);
            s.Fighter0.Facing = 1;
            s.Fighter0.HitstopTicks = 0;
            s.Fighter0.Grounded = height <= 0f;
            s.Terrain.Cooldown0 = 0;
            int bumps = 0;
            for (int i = 0; i < 50; i++)
            {
                w.Step(default, default);
                for (int e = 0; e < w.Events.Count; e++)
                    if (w.Events[e].Type == SimEventType.TerrainBump) bumps++;
            }
            return bumps;
        }

        /// <summary>LungeInto와 같고, 그동안 생긴 부스러기 넓이 합을 돌려준다(쌓인 조각을 부수는 부스러기는 빼고).</summary>
        static float LungeIntoCountingDebris(SimWorld w, float speed, float height)
        {
            ref var s = ref w.State;
            s.Fighter0.Position = new Vec2(2f - w.Config.HalfBody - 0.25f, Floor + w.Config.HalfBody + height);
            s.Fighter0.RestartAction(ActionState.Lunge);
            s.Fighter0.LungeStage = StageOf(w.Config, speed);
            s.Fighter0.Velocity = new Vec2(speed, 0f);
            s.Fighter0.Facing = 1;
            s.Fighter0.HitstopTicks = 0;
            s.Fighter0.Grounded = height <= 0f;
            float debris = 0f;
            for (int i = 0; i < 50; i++)
            {
                w.Step(default, default);
                for (int e = 0; e < w.Events.Count; e++)
                    if (w.Events[e].Type == SimEventType.FragmentDebris && w.Events[e].Fighter == SimEvent.NoFighter)
                        debris += w.Events[e].Strength;
            }
            return debris;
        }

        static int ImpactCount(in TerrainState t)
        {
            int n = 0;
            for (int i = 0; i < TerrainState.ImpactCapacity; i++) if (t.GetImpact(i).Alive) n++;
            return n;
        }

        static TerrainImpact OnlyImpact(in TerrainState t)
        {
            for (int i = 0; i < TerrainState.ImpactCapacity; i++) if (t.GetImpact(i).Alive) return t.GetImpact(i);
            Assert.Fail("금이 없음");
            return default;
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

        static void ClearFragments(SimWorld w, ArenaDef arena, SimConfig config)
        {
            ref var s = ref w.State;
            for (int k = 0; k < arena.FragmentBodyCount; k++)
            {
                s.Terrain.SetFragment(k, new TerrainFragment { Mode = FragmentMode.None, Holder = -1 });
                ref var body = ref PropState.Get(ref s.Props, arena.FragmentBody(k));
                body = new PropBody { Position = arena.FragmentPark(k), Rotation = new Vec2(1f, 0f), LastToucher = -1, SleepTicks = config.Combat.Props.SleepTicks };
            }
            TerrainDestruction.Sync(s, arena);
        }

        [Test]
        public void Disabled_LeavesArenaAndChecksumsUnchanged()
        {
            var arena = BaseArena();
            var off = Config(false);
            Assert.AreSame(arena, TerrainDestruction.PrepareArena(arena, off), "꺼진 설정은 맵을 바꾸지 않는다");
            Assert.IsFalse(World(off, arena, -1f, 4f).State.Terrain.Enabled);
            var plain = new SimConfig(MovementParams.Default, BrawlParams.Match(MatchParams.Default),
                BrawlParams.Combat(CombatParams.Default, revisedBalance: true, grip: true), RuleSet.Brawl);
            Assert.AreEqual(plain.ComputeChecksum(), off.ComputeChecksum(), "꺼진 파괴 설정은 설정 체크섬에 없다");
            Assert.AreNotEqual(off.ComputeChecksum(), Config(true).ComputeChecksum());
        }

        [Test]
        public void Prepare_MakesEverySolidAPiece_KeepsBoxNumbers_AddsEdgeBoundary_AndReservesSleepingFragmentBodies()
        {
            var config = Config();
            var arena = Arena(config);
            // 2026-11-26: 바깥 테두리·바닥·천장까지 선수가 닿는 단단한 지형은 모두 부서진다. 원래 상자 번호는 그대로다.
            Assert.AreEqual(5, arena.PieceSourceCount, "테두리 넷과 벽 하나 모두 파괴 지형");
            Assert.AreEqual(TerrainState.PieceCapacity, arena.PieceCount);
            for (int slot = 0; slot < 5; slot++)
                Assert.AreEqual(slot, arena.PieceBox(slot), "원래 지형 자리는 원래 상자 번호");
            Assert.AreEqual(4, arena.PieceSlot(4));
            Assert.IsTrue(arena.HasBoundary, "테두리가 부서져도 밖으로 나가지 않게 경계가 생긴다");
            Assert.AreEqual(0f, arena.BoundaryInset, "원래 경계가 없던 맵은 경기장 끝");
            Assert.AreEqual(TerrainState.FragmentCapacity, arena.FragmentBodyCount, "조각용 구조물 예비 몸");
            var w = World(config, arena, -1f, -4f);
            Assert.IsTrue(w.State.Terrain.Enabled);
            Assert.AreEqual(arena.DynamicPropCount, w.State.Props.Count);
            for (int k = 0; k < arena.FragmentBodyCount; k++)
            {
                var b = PropState.At(w.State.Props, arena.FragmentBody(k));
                Assert.Less(b.Position.Y, -arena.HalfHeight - 10f, "쓰지 않는 예비 몸은 경기장 밖에서 잔다");
                Assert.IsTrue(PropPhysics.Asleep(b, config.Combat.Props));
            }
            Assert.IsTrue(Solid(w, arena, new Vec2(2.5f, -5f)), "처음 모양은 원래 벽");
            Assert.AreSame(arena, TerrainDestruction.PrepareArena(arena, config), "두 번 옮기지 않는다");
        }

        [Test]
        public void UncutPieces_DoNotChangeMovement()
        {
            var config = Config();
            var whole = World(config, BaseArena(), -3f, -10f);
            var pieces = World(config, Arena(config), -3f, -10f);
            for (int t = 0; t < 400; t++)
            {
                int move = (t / 50) % 2 == 0 ? 1 : -1;
                var input = new InputFrame(move, 0, t % 37 == 5 ? InputButtons.Jump : InputButtons.None, 0);
                whole.Step(input, default);
                pieces.Step(input, default);
                var a = whole.State.Fighter0;
                var c = pieces.State.Fighter0;
                Assert.AreEqual(a.Position.X, c.Position.X, 1e-5f, "tick " + t);
                Assert.AreEqual(a.Position.Y, c.Position.Y, 1e-5f, "tick " + t);
                Assert.AreEqual(a.Grounded, c.Grounded, "tick " + t);
            }
        }

        /// <summary>P2를 벽 왼쪽 가운데 높이(바닥에 붙어) 정면으로 던져진 상태(속도 48)로 둔다.</summary>
        static void ThrownAtWall(SimWorld w, float speed = 48f)
        {
            ref var s = ref w.State;
            s.Fighter1.Position = new Vec2(2f - w.Config.HalfBody - 0.3f, Floor + w.Config.HalfBody);
            s.Fighter1.RestartAction(ActionState.Thrown);
            s.Fighter1.StunTicks = 30;
            s.Fighter1.HitstopTicks = 0;
            s.Fighter1.Velocity = new Vec2(speed, 0f);
            s.Terrain.Cooldown1 = 0;
        }

        [Test]
        public void CenterThrow_PiercesTheThinWallAtOnce_TheBodyFliesThrough_AndChunksSettle()
        {
            // 2026-11-26 행동 역할: 던지기는 가장 확실한 파괴. 두께 1 벽은 첫 정면 던지기에 몸이 지날 구멍이 뚫리고, 큰 조각이 떨어진다.
            var config = Config();
            var arena = Arena(config);
            var w = ThrowIntoWall(config, arena);
            var impact = OnlyImpact(w.State.Terrain);
            Assert.GreaterOrEqual((int)impact.Rays, 5, "센 정면 충격은 금 갈래가 많다");
            bool through = w.State.Fighter1.Position.X > 3f + config.HalfBody;
            for (int i = 0; i < 40 && !through; i++)
            {
                w.Step(default, default);
                through = w.State.Fighter1.Position.X > 3f + config.HalfBody;
            }
            Assert.IsTrue(through, "첫 던지기에 얇은 벽을 뚫고 빠져나감");
            Assert.GreaterOrEqual(FragmentCount(w.State.Terrain), 1, "던지기는 집을 수 있는 조각을 떨어뜨린다");
            Assert.IsTrue(Solid(w, arena, new Vec2(2.5f, WallTop - 0.3f)), "몸 높이 띠 위쪽 벽은 그대로 벽 역할");
            // 조각은 구조물 물리로 굴러 떨어지고, 잠시 뒤 바닥에서 쉰다(지형 속에 박히지 않음).
            for (int i = 0; i < 240; i++)
                w.Step(default, default);
            for (int k = 0; k < arena.FragmentBodyCount; k++)
            {
                if (w.State.Terrain.GetFragment(k).Mode == FragmentMode.None) continue;
                var b = PropState.At(w.State.Props, arena.FragmentBody(k));
                Assert.Less(SimMath.Length(b.Velocity), 1.5f, "조각 " + k + "은 멈춰 쉰다");
                Assert.Less(b.Position.Y, WallTop, "조각 " + k + "은 바닥 쪽으로 떨어졌다");
                Assert.Greater(b.Position.Y, Floor - 0.05f, "조각 " + k + "은 바닥을 뚫지 않는다");
            }
        }

        [Test]
        public void SameThrow_ShiftedByTwoHundredths_HasTheSameOutcome()
        {
            // Codex 1: 같은 투척인데 0.02 옮기면 한쪽만 벽꽝 피해·멈춤을 받던 문제. 이동 전에 판정해 늘 같은 결과(피해·떼어 낸 넓이).
            var config = Config();
            int? health = null;
            float? left = null;
            foreach (float shift in new[] { -0.02f, 0f, 0.02f })
            {
                var arena = Arena(config);
                var w = ThrowIntoWall(config, arena, -1.3f + shift);
                for (int i = 0; i < 40; i++)
                    w.Step(default, default);
                float area = TerrainArea(w, arena);
                if (health == null) { health = w.State.Fighter1.Health; left = area; continue; }
                Assert.AreEqual(health.Value, w.State.Fighter1.Health, "옮김 " + shift + ": 같은 피해");
                Assert.AreEqual(left.Value, area, 0.05f, "옮김 " + shift + ": 같은 만큼 깨짐");
            }
        }

        [Test]
        public void LethalThrow_FliesFirst_ThenKnocksOutWhenTheFlightEnds()
        {
            // 2026-11-26: 잡기 조작의 던지기 피해는 비행이 끝날 때 들어간다(치명적인 던지기도 날아가 부딪힌 뒤 KO).
            var config = Config();
            var arena = Arena(config);
            var w = World(config, arena, -1.3f, 0f);
            w.State.Fighter1.Health = 1;
            w.Step(In(InputButtons.Grab, 0), default);
            w.Step(In(InputButtons.None, 0), default);
            for (int i = 0; i < 20 && w.State.Fighter0.Action != ActionState.Holding; i++)
                w.Step(In(InputButtons.None, 0), default);
            w.Step(In(InputButtons.Grab, 0), default);
            Assert.AreEqual(ActionState.Thrown, w.State.Fighter1.Action, "던진 틱에는 날아간다");
            float startX = w.State.Fighter1.Position.X;
            Assert.AreEqual(1, w.State.Fighter1.Health, "피해는 아직");
            Assert.AreEqual(MatchPhase.Fighting, w.State.Match.Phase);
            for (int i = 0; i < 60 && w.State.Match.Phase == MatchPhase.Fighting; i++)
                w.Step(default, default);
            // 벽꽝(던져진 몸 피해)이 먼저 KO를 낼 수도 있다. 어느 쪽이든 날아간 뒤에 KO된다.
            Assert.AreEqual(0, w.State.Fighter1.Health);
            Assert.AreEqual(MatchPhase.KO, w.State.Match.Phase, "날아가 부딪힌 뒤 KO");
            Assert.Greater(w.State.Fighter1.Position.X, startX + 1f, "KO 전에 날아갔다");
        }

        [Test]
        public void UpwardAndDownwardGlances_TiltTheCracksTheirOwnWay()
        {
            // Codex 4: 위·아래 대칭 각도로 같은 점을 맞히면 금 방향도 위·아래로 갈린다.
            var config = Config();
            float tiltUp = 0f, tiltDown = 0f;
            foreach (int sign in new[] { 1, -1 })
            {
                var arena = Arena(config);
                var w = World(config, arena, -6f, -10f);
                ref var s = ref w.State;
                s.Fighter1.Position = new Vec2(2f - config.HalfBody - 0.05f, -5.5f);
                s.Fighter1.RestartAction(ActionState.Thrown);
                s.Fighter1.StunTicks = 30;
                s.Fighter1.Velocity = new Vec2(38f, 20f * sign);
                s.Fighter1.Grounded = false;
                for (int i = 0; i < 4 && ImpactCount(w.State.Terrain) == 0; i++)
                    w.Step(default, default);
                var fan = TerrainDestruction.Direction(OnlyImpact(w.State.Terrain).Dir);
                if (sign > 0) tiltUp = fan.Y; else tiltDown = fan.Y;
            }
            Assert.Greater(tiltUp, 0.1f, "위로 날아가며 맞으면 금이 위로 기운다");
            Assert.Less(tiltDown, -0.1f, "아래로 날아가며 맞으면 금이 아래로 기운다");
        }

        [Test]
        public void LungeLaunchedRightAgainstTheWall_Stage1OnlyBumps_Stage2And3Crack_Stage3Longer()
        {
            // Codex 2: 벽 바로 앞에서 출발한 박치기는 출발 틱에 벽에 닿아 흔적이 없던 문제. 2026-11-26 역할: 1단은 충격 연출만(금 없음).
            var config = Config();
            var g = config.Combat.Grip;
            float reach2 = 0f, reach3 = 0f;
            foreach (int hold in new[] { g.Stage1Ticks + 2, g.Stage2Ticks + 2, g.Stage3Ticks + 2 })
            {
                var arena = Arena(config);
                var w = World(config, arena, 2f - config.HalfBody - 0.3f, -10f);
                for (int t = 0; t < hold; t++)
                    w.Step(In(InputButtons.Charge, 0), default);
                bool cracked = false, bumped = false;
                for (int t = 0; t < 6 && !cracked; t++)
                {
                    w.Step(In(InputButtons.None, 0), default);
                    cracked |= Has(w, SimEventType.TerrainCrack);
                    bumped |= Has(w, SimEventType.TerrainBump);
                }
                if (hold < g.Stage2Ticks)
                {
                    Assert.IsTrue(bumped, "1단: 부딪힌 연출");
                    Assert.IsFalse(cracked, "1단: 금 없음");
                    Assert.AreEqual(0, ImpactCount(w.State.Terrain));
                    continue;
                }
                Assert.IsTrue(cracked, "모은 틱 " + hold + ": 벽에 붙어 출발해도 금이 감");
                float reach = OnlyImpact(w.State.Terrain).ReachLength;
                if (hold < g.Stage3Ticks) reach2 = reach; else reach3 = reach;
            }
            Assert.Greater(reach3, reach2, "3단이 2단보다 금이 길다");
        }

        [Test]
        public void RepeatedStage2OnOneSpot_GrowsOneCrack_NeverSeparates_ThenStage3OpensIt()
        {
            // 2026-11-26 역할: 2단을 몇 번 반복해도 금만 길어진다(지형 분리·조각 없음). 그 금 자리를 3단이 맞으면 길이 열린다.
            var config = Config();
            var arena = Arena(config);
            var w = World(config, arena, -6f, -10f);
            float before = TerrainArea(w, arena);
            float stage2 = config.Combat.Grip.Stage2Speed;
            LungeInto(w, stage2, 1.6f);
            Assert.AreEqual(1, ImpactCount(w.State.Terrain));
            float first = OnlyImpact(w.State.Terrain).ReachLength;
            Assert.Greater(first, 0f);
            LungeInto(w, stage2, 1.6f);
            Assert.AreEqual(1, ImpactCount(w.State.Terrain), "같은 자리는 새 금이 아니라 그 금이 길어진다");
            Assert.Greater(OnlyImpact(w.State.Terrain).ReachLength, first);
            for (int hit = 0; hit < 8; hit++)
                LungeInto(w, stage2, 1.6f);
            Assert.AreEqual(before, TerrainArea(w, arena), 1e-3f, "2단 반복은 금만(지형 그대로)");
            Assert.AreEqual(0, FragmentCount(w.State.Terrain), "2단은 조각을 만들지 않는다");
            Assert.IsTrue(Solid(w, arena, new Vec2(2.5f, Floor + config.HalfBody + 1.6f), 0.1f));
            LungeInto(w, config.Combat.Grip.Stage3Speed, 1.6f);
            Assert.Greater(before - TerrainArea(w, arena), 0.5f, "금 자리를 3단이 맞으면 떨어져 나간다");
            Assert.IsFalse(Solid(w, arena, new Vec2(2.5f, Floor + config.HalfBody + 1.6f), 0.3f), "몸 높이에 구멍");
            Assert.AreEqual(0, FragmentCount(w.State.Terrain), "3단 잔해는 부스러기(집을 조각은 던지기만)");
        }

        [Test]
        public void NoImpactRemovesFarMoreTerrainThanItThrowsOut()
        {
            // Codex 3: 다른 곳을 먼저 부순 뒤 멀쩡한 큰 부분까지 통째로 사라지던 문제. 남는 큰 부분은 절대 지우지 않는다.
            var config = Config();
            var arena = Arena(config);
            var w = World(config, arena, -6f, -10f);
            ref readonly var d = ref config.Combat.Destruct;
            float[] heights = { 0f, 2.2f, 0.9f, 3.4f, 0f, 1.6f, 2.8f, 0.4f, 3.9f, 1.2f };
            foreach (float h in heights)
            {
                // 조각 자리가 차서 오래된 조각이 부서지는 것과 섞이지 않게, 충격마다 조각을 치우고 잰다.
                ClearFragments(w, arena, config);
                float before = TerrainArea(w, arena);
                float debris = LungeIntoCountingDebris(w, config.Combat.Grip.Stage3Speed, h);
                float lost = before - TerrainArea(w, arena);
                float thrown = FragmentArea(w.State.Terrain);
                // 남는 큰 부분을 버리던 문제(사라진 넓이가 떨어진 조각의 약 6배)를 잡는다. 사라진 넓이는 조각 + 부스러기(으스러진 끝·작은 나머지)와 같아야 한다.
                Assert.Less(lost - thrown - debris, 0.1f,
                    "높이 " + h + ": 사라진 지형 " + lost + " vs 떨어진 조각 " + thrown);
            }
        }

        /// <summary>P0이 앞(-5.4)의 조각을 집고 새 눌림으로 당긴 뒤 던질 때까지 진행한다(던진 틱까지).</summary>
        static void PickUpAndThrow(SimWorld w, ArenaDef arena, SimConfig config, int aim = 0)
        {
            PlaceFragment(w, arena, new Vec2(-5.4f, Floor + 0.3f), 0.3f);
            w.Step(In(InputButtons.Grab, 0), default);
            Assert.AreEqual(FragmentMode.Held, w.State.Terrain.GetFragment(0).Mode, "잡기 버튼으로 집음");
            w.Step(In(InputButtons.None, 0), default);
            w.Step(In(InputButtons.Grab, 0), default);
            Assert.AreEqual(FragmentMode.Windup, w.State.Terrain.GetFragment(0).Mode, "새 눌림으로 당김");
            for (int i = 0; i < config.Combat.Destruct.ShotWindupTicks; i++)
                w.Step(In(InputButtons.None, aim), default);
            Assert.AreEqual(FragmentMode.Shot, w.State.Terrain.GetFragment(0).Mode, "당김이 끝나면 던짐");
        }

        [Test]
        public void Fragment_PickUpThenNewClickThrows_AndHitsTheOpponent()
        {
            var config = Config();
            var arena = Arena(config);
            var w = World(config, arena, -6f, -1f);
            PlaceFragment(w, arena, new Vec2(-5.4f, Floor + 0.3f), 0.3f);
            w.Step(In(InputButtons.Grab, 0), default);
            Assert.AreEqual(FragmentMode.Held, w.State.Terrain.GetFragment(0).Mode, "잡기 버튼으로 집음");
            Assert.AreNotEqual(ActionState.GripReady, w.State.Fighter0.Action, "집은 눌림은 잡기 자세가 되지 않는다");
            Assert.Less(PropState.At(w.State.Props, arena.FragmentBody(0)).Position.Y, -arena.HalfHeight - 10f, "든 조각의 몸은 물리에서 빠진다");
            for (int i = 0; i < 5; i++)
                w.Step(In(InputButtons.Grab, 0), default);
            Assert.AreEqual(FragmentMode.Held, w.State.Terrain.GetFragment(0).Mode, "누르고 있던 버튼은 던지기가 아님");

            w = World(config, arena, -6f, -1f);
            PickUpAndThrow(w, arena, config);
            int before = w.State.Fighter1.Health;
            bool hit = false;
            for (int i = 0; i < 40 && !hit; i++)
            {
                w.Step(In(InputButtons.None, 0), default);
                hit = Has(w, SimEventType.FragmentHit);
            }
            Assert.IsTrue(hit, "던진 조각이 상대를 맞힘");
            Assert.IsTrue(Has(w, SimEventType.Hit), "맞은 연출·경직");
            Assert.AreEqual(before - config.Combat.Destruct.ShotDamageMin, w.State.Fighter1.Health, "작은 조각은 최소 피해");
            Assert.AreEqual(FragmentMode.None, w.State.Terrain.GetFragment(0).Mode, "맞힌 조각은 가루가 됨(여러 번 맞히지 않음)");
        }

        /// <summary>half 크기 조각을 집어 던져 1번을 맞힌다. 반환: 체력 손실, Hit 사건 세기, 히트스탑, 경직, 가로 속도.</summary>
        static (int loss, float impact, int hitstop, int stun, float vx) ThrowFragmentAt(SimConfig config, float half)
        {
            var arena = Arena(config);
            var w = World(config, arena, -6f, -1f);
            PlaceFragment(w, arena, new Vec2(-5.4f, Floor + half), half);
            w.Step(In(InputButtons.Grab, 0), default);
            w.Step(In(InputButtons.None, 0), default);
            w.Step(In(InputButtons.Grab, 0), default);
            for (int i = 0; i < config.Combat.Destruct.ShotWindupTicks; i++)
                w.Step(In(InputButtons.None, 0), default);
            int before = w.State.Fighter1.Health;
            for (int i = 0; i < 40; i++)
            {
                w.Step(In(InputButtons.None, 0), default);
                for (int e = 0; e < w.Events.Count; e++)
                {
                    if (w.Events[e].Type != SimEventType.Hit || w.Events[e].Fighter != 1) continue;
                    var f = w.State.Fighter1;
                    return (before - f.Health, w.Events[e].Strength, f.HitstopTicks, f.StunTicks, f.Velocity.X);
                }
            }
            Assert.Fail("던진 조각이 상대를 맞히지 않음");
            return default;
        }

        [TestCase(0.3f)]
        [TestCase(0.6f)]
        public void Fragment_UnderSlamRule_TakesFixedHealth_ButKeepsSizeBasedFeel(float half)
        {
            // 2026-12-03 고정 피해: 박힘 규칙 경기에서 파편은 크기와 상관없이 체력 8. 히트스탑·연출 세기·밀림·경직은 크기 기준 그대로.
            var old = Config();
            var rules = RuleSet.Brawl;
            rules.LandThrowsAtTopBoundary = true;
            rules.ThrowSlamOnly = true;
            var slam = new SimConfig(old.Movement, old.Match, old.Combat, rules);
            var before = ThrowFragmentAt(old, half);
            var now = ThrowFragmentAt(slam, half);
            Assert.AreEqual(slam.Combat.FixedDamage.Fragment, now.loss, "크기와 상관없는 고정 피해");
            Assert.AreEqual(before.loss, (int)now.impact, "Hit 사건 세기는 크기로 계산한 예전 피해");
            Assert.AreEqual(before.hitstop, now.hitstop);
            Assert.AreEqual(before.stun, now.stun);
            Assert.AreEqual(before.vx, now.vx, 1e-4f);
        }

        [Test]
        public void Fragment_Shot_FliesNearlyStraight_AndTurnsToDustOnTheFirstWall_WithoutBreakingIt()
        {
            var config = Config();
            var arena = Arena(config);
            var w = World(config, arena, -6f, 10f);
            PickUpAndThrow(w, arena, config);
            int body = arena.FragmentBody(0);
            float startY = PropState.At(w.State.Props, body).Position.Y, lowest = startY;
            bool shattered = false;
            for (int i = 0; i < 60 && !shattered; i++)
            {
                w.Step(default, default);
                shattered = Has(w, SimEventType.FragmentShatter);
                if (!shattered)
                {
                    Assert.AreEqual(FragmentMode.Shot, w.State.Terrain.GetFragment(0).Mode, "닿기 전엔 계속 날아감");
                    lowest = SimMath.Min(lowest, PropState.At(w.State.Props, body).Position.Y);
                }
            }
            Assert.IsTrue(shattered, "벽(x 2)에 처음 닿아 가루가 됨");
            Assert.Less(startY - lowest, 0.35f, "7칸을 날아가는 동안 거의 일직선");
            Assert.AreEqual(FragmentMode.None, w.State.Terrain.GetFragment(0).Mode, "튕기거나 바닥에 남지 않음");
            Assert.IsFalse(Has(w, SimEventType.TerrainBreak), "조각은 지형을 부수지 않음");
            Assert.IsTrue(Solid(w, arena, new Vec2(2.5f, Floor + 0.6f), 0.1f), "벽 그대로");
        }

        [TestCase(0, -1, 0)]
        [TestCase(60, 0, 1)]
        public void Fragment_ShatterUsesTheStruckFaceForDebris(int aim, int nx, int ny)
        {
            var config = Config();
            var arena = Arena(config);
            var w = World(config, arena, -6f, 10f);
            PickUpAndThrow(w, arena, config, aim);
            for (int tick = 0; tick < 30; tick++)
            {
                w.Step(default, default);
                for (int i = 0; i < w.Events.Count; i++)
                {
                    ref readonly var e = ref w.Events[i];
                    if (e.Type != SimEventType.FragmentShatter) continue;
                    Assert.AreEqual(nx, e.SurfaceNormal.X, .001f);
                    Assert.AreEqual(ny, e.SurfaceNormal.Y, .001f);
                    Assert.AreEqual(ny == 0 ? 2f : Floor, ny == 0 ? e.Position.X : e.Position.Y, .001f);
                    Assert.Greater(e.Direction.X, .8f, "화면은 입사 방향과 맞은 면 방향을 각각 받는다");
                    return;
                }
            }
            Assert.Fail("첫 접촉에 파편이 깨져야 한다");
        }

        [Test]
        public void Fragment_LegacyThrowMatchesRecordedConfigAndState()
        {
            var config = Config();
            var arena = Arena(config);
            var w = World(config, arena, -6f, 10f);
            PickUpAndThrow(w, arena, config);
            Assert.AreEqual(4085673559u, config.ComputeChecksum());
            Assert.AreEqual(607422445u, w.ComputeChecksum());
        }

        [TestCase(6)]
        [TestCase(22)]
        [TestCase(32)]
        public void Fragment_MatchesOpponentCarryAndLaunchWithTheSameCursor(int throwAim)
        {
            var config = Config(cursorCarry: true);
            var arena = Arena(config);
            var rock = World(config, arena, -6f, 10f);
            PlaceFragment(rock, arena, rock.State.Fighter0.Position + new Vec2(.7f, 0f), .3f);
            rock.Step(In(InputButtons.Grab, 0), default);
            Assert.AreEqual(AimDirections.Encode(0), rock.State.Terrain.GetFragment(0).CarryAim);

            var opponent = World(config, Arena(config), -6f, -5f);
            opponent.Step(In(InputButtons.Grab, 0), default);
            for (int t = 0; t < 20 && opponent.State.Fighter0.Action != ActionState.Holding; t++)
                opponent.Step(In(InputButtons.None, 0), default);
            Assert.AreEqual(ActionState.Holding, opponent.State.Fighter0.Action);

            for (int tick = 1; tick <= 3; tick++)
            {
                var up = In(InputButtons.None, 16);
                rock.Step(up, default);
                opponent.Step(up, default);
                var held = rock.State.Terrain.GetFragment(0);
                Assert.AreEqual(AimDirections.Encode(tick * 2), held.CarryAim);
                var offset = held.CarryPosition - rock.State.Fighter0.Position;
                Assert.Greater(Vec2.Dot(SimMath.Normalize(offset), opponent.State.Fighter0.AttackDir), .999f);
            }
            for (int tick = 0; tick < 12; tick++)
            {
                // 클릭 뒤 커서를 되돌려도 두 대상은 클릭한 쪽까지 같은 속도로 휘둘러진다.
                var input = tick == 0 ? In(InputButtons.Grab, throwAim) : In(InputButtons.None, 0);
                rock.Step(input, default);
                opponent.Step(input, default);
                var frag = rock.State.Terrain.GetFragment(0);
                bool launched = Has(opponent, SimEventType.Throw);
                Assert.AreEqual(launched, Has(rock, SimEventType.FragmentThrow), "두 대상이 같은 틱에 손을 떠남");
                if (!launched)
                {
                    Assert.AreEqual(FragmentMode.Windup, frag.Mode);
                    Assert.AreEqual(AimDirections.Encode(throwAim), frag.TargetAim);
                    Assert.Greater(Vec2.Dot(AimDirections.Direction(AimDirections.Index(frag.CarryAim)), opponent.State.Fighter0.AttackDir), .999f);
                    Assert.Greater(frag.CarryPosition.Y, rock.State.Fighter0.Position.Y, "머리 위로 휘두름");
                    continue;
                }
                Assert.AreEqual(throwAim == 6, tick == 0, "이미 조준에 닿아 있으면 클릭한 틱에 놓음");
                Assert.AreEqual(FragmentMode.Shot, frag.Mode);
                var shot = PropState.At(rock.State.Props, arena.FragmentBody(0));
                var carried = opponent.State.Fighter1;
                Assert.AreEqual(carried.Velocity, shot.Velocity);
                Assert.AreEqual(opponent.State.Fighter0.Facing, rock.State.Fighter0.Facing);
                Assert.AreEqual(config.Combat.Grab.ThrowSpeed, SimMath.Length(shot.Velocity), .001f);
                Assert.Greater(Vec2.Dot(shot.Position - rock.State.Fighter0.Position, shot.Velocity), 0f);
                if (throwAim != 32)
                {
                    for (int t = 0; t < 4; t++)
                    {
                        rock.Step(default, default);
                        opponent.Step(default, default);
                        var flying = PropState.At(rock.State.Props, arena.FragmentBody(0)).Position - shot.Position;
                        var travelled = opponent.State.Fighter1.Position - carried.Position;
                        Assert.AreEqual(travelled.X, flying.X, .001f);
                        Assert.AreEqual(travelled.Y, flying.Y, .001f);
                    }
                }
                return;
            }
            Assert.Fail("휘두르기가 끝나면 파편과 상대가 모두 발사되어야 함");
        }

        [Test]
        public void Fragment_CursorSwingAtWall_ReleasesOnTheOpenSideAndShattersOnce()
        {
            var config = Config(cursorCarry: true);
            var arena = Arena(config);
            var rock = World(config, arena, 1.5f, -8f);
            PlaceFragment(rock, arena, rock.State.Fighter0.Position + new Vec2(-.7f, 0f), .3f);
            rock.Step(In(InputButtons.Grab, 32), default);
            rock.Step(In(InputButtons.None, 32), default);
            int launches = 0, impacts = 0;
            for (int t = 0; t < 18; t++)
            {
                rock.Step(In(t == 0 ? InputButtons.Grab : InputButtons.None, 0), default);
                var frag = rock.State.Terrain.GetFragment(0);
                if (frag.CarryAim != 0)
                    Assert.IsFalse(Solid(rock, arena, frag.CarryPosition, .25f));
                for (int e = 0; e < rock.Events.Count; e++)
                {
                    ref readonly var ev = ref rock.Events[e];
                    if (ev.Type == SimEventType.FragmentThrow)
                    {
                        launches++;
                        Assert.Less(ev.Position.X, 2f);
                        Assert.Greater(Vec2.Dot(ev.Position - rock.State.Fighter0.Position, ev.Direction), 0f);
                    }
                    if (ev.Type == SimEventType.FragmentShatter)
                    {
                        impacts++;
                        Assert.AreEqual(2f, ev.Position.X, .001f);
                        Assert.Less(ev.SurfaceNormal.X, -.99f);
                    }
                }
            }
            Assert.AreEqual(1, launches);
            Assert.AreEqual(1, impacts);
        }

        [Test]
        public void Fragment_SwingRestoresMidTurnAndDropsFromTheHandOnInterrupt()
        {
            var config = Config(cursorCarry: true);
            var arena = Arena(config);
            var w = World(config, arena, 10f, -6f);
            PlaceFragment(w, arena, w.State.Fighter1.Position + new Vec2(.7f, 0f), .3f);
            w.Step(default, In(InputButtons.Grab, 0));
            w.Step(default, In(InputButtons.None, 0));
            w.Step(default, In(InputButtons.Grab, 32));
            var held = w.State.Terrain.GetFragment(0);
            Assert.AreEqual(FragmentMode.Windup, held.Mode);
            Assert.AreEqual(1, held.Holder);
            var snapshot = Knockbox.Game.Online.FusionWorldSnapshot.Capture(w.State).Restore();
            var copy = new SimWorld(config, Arena(config), snapshot);
            for (int t = 0; t < 16; t++)
            {
                var input = In(InputButtons.None, 0);
                w.Step(default, input);
                copy.Step(default, input);
                Assert.AreEqual(w.ComputeChecksum(), copy.ComputeChecksum());
            }
            var interrupted = new SimWorld(config, arena, snapshot);
            interrupted.State.Fighter1.RestartAction(ActionState.Hitstun);
            interrupted.State.Fighter1.StunTicks = 12;
            interrupted.Step(default, default);
            Assert.AreEqual(FragmentMode.Loose, interrupted.State.Terrain.GetFragment(0).Mode);
            Assert.AreEqual(held.CarryPosition, PropState.At(interrupted.State.Props, arena.FragmentBody(0)).Position);
            Assert.IsFalse(Has(interrupted, SimEventType.FragmentThrow));
        }

        [Test]
        public void Fragment_HitDuringWindup_DropsIt()
        {
            var config = Config();
            var arena = Arena(config);
            var w = World(config, arena, -6f, 10f);
            PlaceFragment(w, arena, new Vec2(-5.4f, Floor + 0.3f), 0.3f);
            w.Step(In(InputButtons.Grab, 0), default);
            w.Step(In(InputButtons.None, 0), default);
            w.Step(In(InputButtons.Grab, 0), default);
            Assert.AreEqual(FragmentMode.Windup, w.State.Terrain.GetFragment(0).Mode);
            ref var s = ref w.State;
            s.Fighter0.RestartAction(ActionState.Hitstun);
            s.Fighter0.StunTicks = 20;
            w.Step(default, default);
            Assert.AreEqual(FragmentMode.Loose, w.State.Terrain.GetFragment(0).Mode, "당기다 맞으면 떨어뜨림");
        }

        [Test]
        public void Fragment_StrongBodySmashesALooseFragment_WithoutDamage_AndAShortHitstop()
        {
            var config = Config();
            var arena = Arena(config);
            var w = World(config, arena, -12f, 10f);
            PlaceFragment(w, arena, new Vec2(-3f, Floor + 0.3f), 0.3f);
            ref var s = ref w.State;
            s.Fighter0.Position = new Vec2(-6f, Floor + config.HalfBody);
            s.Fighter0.RestartAction(ActionState.Lunge);
            s.Fighter0.LungeStage = 3;
            s.Fighter0.Velocity = new Vec2(config.Combat.Grip.Stage3Speed, 0f);
            s.Fighter0.HitstopTicks = 0;
            int health0 = s.Fighter0.Health, health1 = s.Fighter1.Health;
            bool smashed = false;
            for (int i = 0; i < 20 && !smashed; i++)
            {
                w.Step(default, default);
                smashed = Has(w, SimEventType.FragmentSmash);
            }
            Assert.IsTrue(smashed, "3단 박치기가 쉬는 조각을 부숨");
            Assert.AreEqual(FragmentMode.None, w.State.Terrain.GetFragment(0).Mode);
            Assert.GreaterOrEqual(w.State.Fighter0.HitstopTicks, config.Combat.Destruct.SmashHitstop - 1, "부순 몸은 짧게 멈춤(타격감)");
            Assert.LessOrEqual(w.State.Fighter0.HitstopTicks, config.Combat.Destruct.SmashHitstop);
            Assert.AreEqual(health0, w.State.Fighter0.Health, "피해 없음");
            Assert.AreEqual(health1, w.State.Fighter1.Health);
        }

        [Test]
        public void SameTickPickUp_HasExactlyOneOwner()
        {
            var config = Config();
            var arena = Arena(config);
            for (int parity = 0; parity < 2; parity++)
            {
                var w = World(config, arena, -6f, -4f);
                w.State.Tick += parity;
                PlaceFragment(w, arena, new Vec2(-5f, Floor + 0.3f), 0.3f);
                w.Step(In(InputButtons.Grab, 0), In(InputButtons.Grab, 32));
                var f = w.State.Terrain.GetFragment(0);
                Assert.AreEqual(FragmentMode.Held, f.Mode);
                Assert.That((int)f.Holder, Is.EqualTo(0).Or.EqualTo(1));
            }
        }

        [Test]
        public void OuterWallBreaks_AndFlyingOutBouncesOffTheArenaEdgeWithDamage()
        {
            // 2026-11-26: 바깥 테두리도 부서지고, 경기장 끝에 경계가 있어 밖으로 나가면 피해를 입고 튕겨 들어온다.
            var config = Config();
            var arena = Arena(config);
            var w = World(config, arena, -6f, 10f);
            float wallLeft = 15f;
            bool bounced = false;
            int damage = 0;
            for (int attempt = 0; attempt < 4 && !bounced; attempt++)
            {
                ref var s = ref w.State;
                s.Fighter1.Position = new Vec2(wallLeft - config.HalfBody - 0.3f, Floor + config.HalfBody);
                s.Fighter1.RestartAction(ActionState.Thrown);
                s.Fighter1.StunTicks = 30;
                s.Fighter1.HitstopTicks = 0;
                s.Fighter1.BoundaryImmunityTicks = 0;
                s.Fighter1.Velocity = new Vec2(48f, 0f);
                s.Terrain.Cooldown1 = 0;
                for (int i = 0; i < 40 && !bounced; i++)
                {
                    w.Step(default, default);
                    for (int e = 0; e < w.Events.Count; e++)
                        if (w.Events[e].Type == SimEventType.BoundaryHit && w.Events[e].Fighter == 1) { bounced = true; damage = (int)w.Events[e].Strength; }
                }
                for (int i = 0; i < 30; i++)
                    w.Step(default, default);
                // 경계에 닿은 조각은 부스러지므로 뚫린 틈에 쌓여 길을 막지 않는다(치우지 않는다).
                for (int k = 0; k < arena.FragmentBodyCount; k++)
                {
                    if (w.State.Terrain.GetFragment(k).Mode == FragmentMode.None) continue;
                    Assert.Less(PropState.At(w.State.Props, arena.FragmentBody(k)).Position.X, arena.BoundaryHalfWidth - 0.3f, "경계 쪽 틈에 남은 조각 없음");
                }
            }
            Assert.IsTrue(bounced, "테두리가 뚫린 뒤 경기장 끝 경계에 닿는다");
            Assert.Greater(damage, 0, "경계에 닿으면 피해");
            Assert.LessOrEqual(w.State.Fighter1.Position.X, arena.HalfWidth - config.HalfBody + 0.01f, "경기장 밖으로 나가지 않는다");
        }

        [Test]
        public void ResultsScoreDigit_ShattersIntoItsColor_WhenAThrownBodyHitsIt()
        {
            // 2026-11-26: 결과 화면의 점수 숫자도 부서진다(실제 결과 맵).
            var stage = UnityEditor.AssetDatabase.LoadAssetAtPath<Knockbox.Game.Maps.MapDefinition>("Assets/_Project/Data/Maps/Results/Results_Stage.asset");
            var combat = BrawlParams.Combat(CombatParams.Default, revisedBalance: true, grip: true);
            combat.Destruct = DestructParams.Default;
            var original = new SimConfig(MovementParams.Default, BrawlParams.Match(MatchParams.Default), combat, RuleSet.Brawl);
            var config = CardCollectionRules.Apply(original, resultsSpace: true, resultsCeremonyTicks: 0, resultsPropReleaseTick: stage.ResultsStage.signDropTick);
            var match = config.Match;
            match.IntroCountdownTicks = 6; match.CountdownTicks = 6; match.KoTicks = 6;
            config = new SimConfig(config.Movement, match, config.Combat, config.Rules, config.Augments);
            var arenas = new[] { BaseArena(), stage.ToArena() };
            TerrainDestruction.PrepareArenas(arenas, config);
            Assert.Greater(arenas[1].PieceCount, 0, "결과 공간 바닥·시상대도 파괴 지형");
            var w = new SimWorld(config, arenas, SimState.CreateMatch(config, arenas, 7u, MatchPhase.Countdown));
            for (int i = 0; i < 100 && w.State.Match.Phase != MatchPhase.Fighting; i++) w.Step(default, default);
            ref var m = ref w.State.Match;
            m.SetScore1 = w.Config.Match.SetsToWinMatch - 1; m.Score1 = w.Config.Match.RoundsToWinSet - 1; m.SetScore0 = 2; w.State.Fighter0.Health = 0;
            for (int i = 0; i < 200 && w.State.Match.Phase != MatchPhase.MatchEnd; i++) w.Step(default, default);
            Assert.AreEqual(MatchPhase.MatchEnd, w.State.Match.Phase);
            while (w.State.Match.PhaseTick < w.FreeSpaceUnlockTick + 150) w.Step(default, default);
            var results = w.ResultsArena;
            int digit = -1;
            for (int b = 0; b < results.DynamicPropCount; b++)
            {
                var def = results.GetProp(results.DynamicProp(b));
                if (def.ScoreSlot == 2 && !w.State.Props.IsDestroyed(b)) digit = b;
            }
            Assert.GreaterOrEqual(digit, 0, "P2 점수 숫자가 걸려 있다");
            var at = PropState.At(w.State.Props, digit).Position;
            ref var f = ref w.State.Fighter0;
            f.Position = at + new Vec2(-1.6f, 0f);
            f.RestartAction(ActionState.Thrown);
            f.StunTicks = 30;
            f.HitstopTicks = 0;
            f.Arriving = false;
            f.Velocity = new Vec2(48f, 0f);
            bool shattered = false;
            for (int i = 0; i < 20 && !shattered; i++)
            {
                w.Step(default, default);
                shattered = w.State.Props.IsDestroyed(digit);
            }
            Assert.IsTrue(shattered, "던져진 몸이 닿은 점수 숫자가 부서진다");
            int tinted = 0;
            for (int k = 0; k < TerrainState.FragmentCapacity; k++)
            {
                var frag = w.State.Terrain.GetFragment(k);
                if (frag.Mode != FragmentMode.None && frag.Tint == 2) tinted++;
            }
            Assert.Greater(tinted, 0, "그 숫자 색(P2) 조각이 흩어진다");
        }

        /// <summary>긴 블록(가로 7, 두께 2)이 있는 맵.</summary>
        static ArenaDef LongBlockArena(SimConfig config) => TerrainDestruction.PrepareArena(new ArenaDef("long_block", new[]
        {
            new ArenaBox(TerrainKind.Solid, -16f, -9f, 16f, Floor),
            new ArenaBox(TerrainKind.Solid, 2f, Floor, 9f, Floor + 2f),
        }, new Vec2(-1f, Floor), new Vec2(0.5f, Floor)), config);

        [Test]
        public void ThickTerrain_HitFromTheSide_GetsDugIntoAndThrowsChunks()
        {
            // 2026-11-26: 쐐기가 통째로 떨어질 수 없는 두꺼운·긴 지형도 센 충격·쌓인 금이면 가로 금까지 패여 나간다(전에는 금만 길어졌다).
            var config = Config();
            var arena = LongBlockArena(config);
            var w = World(config, arena, -6f, -12f);
            float before = TerrainArea(w, arena);
            for (int hit = 0; hit < 6; hit++)
                LungeInto(w, config.Combat.Grip.Stage3Speed, 0.6f);
            float lost = before - TerrainArea(w, arena);
            Assert.Greater(lost, 1.0f, "옆에서 친 긴 블록이 패여 나간다");
            Assert.IsFalse(Solid(w, arena, new Vec2(2.15f, Floor + 1.05f), 0.05f), "맞은 면이 파였다");
        }

        [Test]
        public void ScatteredStage1Hits_LeaveNothing_ScatteredStage2Hits_OnlyCrack()
        {
            // 2026-11-26 역할: 1단은 몇 번을 어디에 쳐도 지형·금·내구도가 그대로(충격 연출만). 2단은 금·피로만 쌓고 스스로 떨어지지 않는다.
            var config = Config();
            var arena = Arena(config);
            var w = World(config, arena, -6f, -10f);
            float before = TerrainArea(w, arena);
            float[] heights = { 0.6f, 2.2f, 3.4f, 1.4f, 2.8f, 0.6f, 2.2f, 3.4f, 1.4f, 2.8f };
            int bumps = 0;
            foreach (float h in heights)
                bumps += LungeInto(w, config.Combat.Grip.Stage1Speed, h);
            Assert.Greater(bumps, 0, "1단은 부딪힌 연출");
            Assert.AreEqual(0, ImpactCount(w.State.Terrain), "1단은 금을 남기지 않는다");
            Assert.AreEqual(0, (int)w.State.Terrain.GetPiece(4).Fatigue, "1단은 내구도를 깎지 않는다");
            Assert.AreEqual(before, TerrainArea(w, arena), 1e-3f, "1단 반복: 지형 그대로");
            foreach (float h in heights)
                LungeInto(w, config.Combat.Grip.Stage2Speed, h);
            Assert.Greater(ImpactCount(w.State.Terrain), 0, "2단은 금");
            Assert.Greater((int)w.State.Terrain.GetPiece(4).Fatigue, 0, "2단은 피로가 쌓인다");
            Assert.AreEqual(before, TerrainArea(w, arena), 1e-3f, "2단 반복: 금만, 떨어지지 않음");
            Assert.AreEqual(0, FragmentCount(w.State.Terrain));
        }

        [Test]
        public void WeakThenStrongHit_AtTheSameSpot_Breaks()
        {
            var config = Config();
            var arena = Arena(config);
            var w = World(config, arena, -6f, -10f);
            float before = TerrainArea(w, arena);
            // 2026-11-26 역할: 약한(1단 속도) 충격은 흔적이 없고, 이어진 3단은 그대로 길을 연다(약한 충격이 방해하지 않는다).
            LungeInto(w, 20f, 1.6f);
            Assert.AreEqual(before, TerrainArea(w, arena), 1e-3f, "약한 충격은 지형 그대로");
            Assert.AreEqual(0, ImpactCount(w.State.Terrain), "약한 충격은 금도 없음");
            LungeInto(w, config.Combat.Grip.Stage3Speed, 1.6f);
            Assert.Greater(before - TerrainArea(w, arena), 0.2f, "이어진 센 충격은 깨뜨린다");
        }

        [Test]
        public void ManyBreaks_KeepWorking_NoCutLimit()
        {
            // 2026-11-26: 조각을 자른 선 목록(최대 넷) 대신 모양으로 저장해, 여러 번 깨진 조각도 계속 깨진다.
            var config = Config();
            var arena = LongBlockArena(config);
            var w = World(config, arena, -6f, -12f);
            float previous = TerrainArea(w, arena);
            int breaksWithProgress = 0;
            for (int hit = 0; hit < 12; hit++)
            {
                LungeInto(w, config.Combat.Grip.Stage3Speed, 0.2f + (hit % 3) * 0.8f);
                ClearFragments(w, arena, config);
                float area = TerrainArea(w, arena);
                if (previous - area > 0.1f) breaksWithProgress++;
                previous = area;
            }
            Assert.GreaterOrEqual(breaksWithProgress, 5, "여러 번 깨진 뒤에도 계속 깨진다");
        }

        [Test]
        public void Fuzz_RandomThrowsAndLunges_KeepPiecesValid_AreaMonotonic_AndDeterministic()
        {
            // 2026-11-26 자체 QA: 무작위 위치·각도·세기의 던져짐·박치기 200번. 조각 모양은 늘 볼록하고(시계 방향·겹친 점 없음),
            // 남은 지형 넓이는 줄기만 하며, 조각·선수 위치에 NaN이 없고, 같은 순서면 두 월드가 같은 체크섬이다.
            var config = Config();
            var arenaA = TerrainDestruction.PrepareArena(BaseArena(), config);
            var arenaB = TerrainDestruction.PrepareArena(BaseArena(), config);
            var a = World(config, arenaA, -10f, -12f);
            var b = World(config, arenaB, -10f, -12f);
            uint seed = 12345u;
            float Next() { seed = seed * 1664525u + 1013904223u; return (seed >> 8) * (1f / 16777216f); }
            float previous = TerrainArea(a, arenaA);
            for (int round = 0; round < 200; round++)
            {
                float x = -14f + Next() * 28f, y = Floor + 0.5f + Next() * 15f;
                float angle = Next() * 6.2831853f, speed = 18f + Next() * 32f;
                bool lunge = Next() < 0.5f;
                var velocity = new Vec2(speed * (float)System.Math.Cos(angle), speed * (float)System.Math.Sin(angle));
                foreach (var w in new[] { a, b })
                {
                    ref var s = ref w.State;
                    s.Fighter1.Position = new Vec2(x, y);
                    s.Fighter1.RestartAction(lunge ? ActionState.Lunge : ActionState.Thrown);
                    s.Fighter1.StunTicks = 30;
                    s.Fighter1.HitstopTicks = 0;
                    s.Fighter1.Grounded = false;
                    s.Fighter1.BoundaryImmunityTicks = 0;
                    s.Fighter1.Health = 100;
                    s.Fighter0.Health = 100;
                    s.Fighter1.Velocity = velocity;
                    s.Terrain.Cooldown1 = 0;
                    for (int t = 0; t < 12; t++)
                        w.Step(default, default);
                }
                Assert.AreEqual(a.ComputeChecksum(), b.ComputeChecksum(), "결정론 round " + round);
                TerrainDestruction.Sync(a.State, arenaA);
                for (int slot = 0; slot < arenaA.PieceCount; slot++)
                {
                    var piece = a.State.Terrain.GetPiece(slot);
                    if (!piece.Alive || piece.VertexCount == 0) continue;
                    Assert.GreaterOrEqual((int)piece.VertexCount, 3);
                    for (int v = 0; v < piece.VertexCount; v++)
                    {
                        var p0 = piece.Vertex(v);
                        var p1 = piece.Vertex((v + 1) % piece.VertexCount);
                        var p2 = piece.Vertex((v + 2) % piece.VertexCount);
                        Assert.Greater(ConvexPolygon.Cross(p1 - p0, p2 - p1), 0f, "조각 " + slot + " 볼록(반시계) round " + round);
                    }
                }
                float area = TerrainArea(a, arenaA);
                Assert.LessOrEqual(area, previous + 0.02f, "지형은 늘지 않는다 round " + round);
                previous = area;
                for (int k = 0; k < arenaA.FragmentBodyCount; k++)
                {
                    var body = PropState.At(a.State.Props, arenaA.FragmentBody(k));
                    Assert.IsFalse(float.IsNaN(body.Position.X) || float.IsNaN(body.Position.Y), "조각 위치 NaN");
                }
                Assert.IsFalse(float.IsNaN(a.State.Fighter1.Position.X) || float.IsNaN(a.State.Fighter1.Position.Y), "선수 위치 NaN");
            }
            Assert.Less(previous, TerrainArea(World(config, TerrainDestruction.PrepareArena(BaseArena(), config), -10f, -12f), TerrainDestruction.PrepareArena(BaseArena(), config)) - 2f,
                "200번 치면 지형이 눈에 띄게 깨진다");
        }

        [Test]
        public void NextRound_RestoresTheArena()
        {
            var config = Config();
            var arena = Arena(config);
            var w = ThrowIntoWall(config, arena);
            var s = w.State;
            SimState.StartNextRound(ref s, config, arena);
            Assert.IsTrue(s.Terrain.Enabled);
            Assert.AreEqual(0, s.Terrain.GetPiece(4).VertexCount, "벽(자리 4)이 처음 모양");
            Assert.AreEqual(0, s.Terrain.GetPiece(4).Fatigue, "피로도 처음으로");
            Assert.IsFalse(s.Terrain.GetPiece(5).Alive, "나뉜 조각 자리는 빔");
            Assert.AreEqual(0, FragmentCount(s.Terrain));
            Assert.AreEqual(0, ImpactCount(s.Terrain));
            w.State = s;
            Assert.IsTrue(Solid(w, arena, new Vec2(2.5f, Floor + 0.5f)), "벽이 원래 모양으로 돌아옴");
            for (int k = 0; k < arena.FragmentBodyCount; k++)
                Assert.Less(PropState.At(s.Props, arena.FragmentBody(k)).Position.Y, -arena.HalfHeight - 10f, "조각 몸은 다시 쉬는 자리로");
        }

        [Test]
        public void SameInputs_SameChecksums_AndSaveRestoreReplaysDestruction()
        {
            var config = Config();
            var arena = Arena(config);
            var a = ThrowIntoWall(config, arena);
            var b = ThrowIntoWall(config, arena);
            Assert.AreEqual(a.ComputeChecksum(), b.ComputeChecksum());
            var saved = a.State;
            InputFrame Input(int t) => In(t % 20 == 3 ? InputButtons.Grab : t % 29 == 7 ? InputButtons.Charge : InputButtons.None, (t * 5) % 64, t % 40 < 20 ? 1 : -1);
            for (int t = 0; t < 160; t++)
                a.Step(Input(t), default);
            uint end = a.ComputeChecksum();
            a.State = saved;
            for (int t = 0; t < 160; t++)
                a.Step(Input(t), default);
            Assert.AreEqual(end, a.ComputeChecksum(), "저장 → 복원 → 같은 입력이면 같은 결과(공유 맵의 조각 모양·예비 몸 모양도 다시 맞춘다)");
        }

        // Brawl 실제 지형(2026-11-26 행동 역할 검증) ------------------------------------------------------------
        // 오른쪽 발판 끝 얇은 벽: 상자 4(x 11~12, y -5~-1, 발판 상자 6 위). 가운데 두꺼운 기둥: 상자 2(x -1~1, y -1~3, 위 T자 상자 1 밑).

        const int ThinWall = 0, Pillar = 1;

        struct Outcome
        {
            public bool Through;
            public int Bumps, Cracks, Breaks;
        }

        static ArenaDef BrawlArena(SimConfig config) => TerrainDestruction.PrepareArena(ArenaFiles.LoadByName("Brawl"), config);

        static SimWorld BrawlWorld(SimConfig config, ArenaDef arena) =>
            TestWorlds.CreateAt(new Vec2(7f, -5f + config.HalfBody), new Vec2(-8f, -5f + config.HalfBody), config, arena);

        static int BoxOf(int target) => target == ThinWall ? 4 : 2;

        /// <summary>대상 왼쪽 면 바로 앞. 얇은 벽은 발판 위에 서서, 기둥은 공중(y 0.6).</summary>
        static Vec2 FrontOf(SimConfig config, int target) =>
            target == ThinWall ? new Vec2(11f - config.HalfBody - 0.3f, -5f + config.HalfBody) : new Vec2(-1f - config.HalfBody - 0.3f, 0.6f);

        static float FarSide(int target) => target == ThinWall ? 12f : 1f;

        /// <summary>선수 index가 대상 앞에서 오른쪽으로 stage단 박치기로 출발한 상태(다른 선수는 바닥 왼쪽 끝)에서 60틱.</summary>
        static Outcome BrawlLunge(SimWorld w, int index, int stage, int target)
        {
            var config = w.Config;
            var g = config.Combat.Grip;
            ref var s = ref w.State;
            ref var f = ref index == 0 ? ref s.Fighter0 : ref s.Fighter1;
            ref var other = ref index == 0 ? ref s.Fighter1 : ref s.Fighter0;
            other.Position = new Vec2(-14f, -9f + config.HalfBody);
            other.Health = 100;
            f.Health = 100;
            f.Position = FrontOf(config, target);
            f.RestartAction(ActionState.Lunge);
            f.LungeStage = (byte)stage;
            f.Velocity = new Vec2(stage == 3 ? g.Stage3Speed : stage == 2 ? g.Stage2Speed : g.Stage1Speed, 0f);
            f.Facing = 1;
            f.HitstopTicks = 0;
            f.Grounded = target == ThinWall;
            if (index == 0) s.Terrain.Cooldown0 = 0; else s.Terrain.Cooldown1 = 0;
            return Run(w, index, target);
        }

        /// <summary>선수 index가 대상 앞에서 오른쪽으로 던져진 상태(던지기 속도)에서 60틱.</summary>
        static Outcome BrawlThrown(SimWorld w, int index, int target)
        {
            var config = w.Config;
            ref var s = ref w.State;
            ref var f = ref index == 0 ? ref s.Fighter0 : ref s.Fighter1;
            ref var other = ref index == 0 ? ref s.Fighter1 : ref s.Fighter0;
            other.Position = new Vec2(-14f, -9f + config.HalfBody);
            other.Health = 100;
            f.Health = 100;
            f.Position = FrontOf(config, target);
            f.RestartAction(ActionState.Thrown);
            f.StunTicks = 30;
            f.HitstopTicks = 0;
            f.Grounded = false;
            f.Velocity = new Vec2(config.Combat.Grab.ThrowSpeed, 0f);
            if (index == 0) s.Terrain.Cooldown0 = 0; else s.Terrain.Cooldown1 = 0;
            return Run(w, index, target);
        }

        static Outcome Run(SimWorld w, int index, int target)
        {
            var o = new Outcome();
            for (int i = 0; i < 60; i++)
            {
                w.Step(default, default);
                o.Through |= w.State.GetFighter(index).Position.X > FarSide(target) + w.Config.HalfBody;
                for (int e = 0; e < w.Events.Count; e++)
                {
                    var type = w.Events[e].Type;
                    if (type == SimEventType.TerrainBump) o.Bumps++;
                    else if (type == SimEventType.TerrainCrack) o.Cracks++;
                    else if (type == SimEventType.TerrainBreak) o.Breaks++;
                }
            }
            return o;
        }

        /// <summary>이 원래 지형이 맞기 전 그대로인가(한 조각, 처음 모양).</summary>
        static bool Untouched(in TerrainState t, int source)
        {
            int alive = 0;
            for (int i = 0; i < TerrainState.PieceCapacity; i++)
                if (t.GetPiece(i).Alive && t.GetPiece(i).Source == source) alive++;
            return alive == 1 && t.GetPiece(source).Alive && t.GetPiece(source).VertexCount == 0;
        }

        static float LongestCrack(in TerrainState t)
        {
            float reach = 0f;
            for (int i = 0; i < TerrainState.ImpactCapacity; i++)
                if (t.GetImpact(i).Alive) reach = SimMath.Max(reach, t.GetImpact(i).ReachLength);
            return reach;
        }

        [TestCase(ThinWall)]
        [TestCase(Pillar)]
        public void Brawl_RepeatedStage1LeavesNothing_RepeatedStage2OnlyCracks(int target)
        {
            var config = Config();
            var arena = BrawlArena(config);
            var w = BrawlWorld(config, arena);
            int source = arena.PieceSlot(BoxOf(target));
            int bumps = 0;
            for (int hit = 0; hit < 4; hit++)
            {
                var o = BrawlLunge(w, 0, 1, target);
                Assert.IsFalse(o.Through, "1단은 지나가지 못함");
                bumps += o.Bumps;
            }
            Assert.Greater(bumps, 0, "1단: 부딪힌 연출");
            Assert.AreEqual(0, ImpactCount(w.State.Terrain), "1단 반복: 금 없음");
            Assert.IsTrue(Untouched(w.State.Terrain, source), "1단 반복: 지형 그대로");
            Assert.AreEqual(0, (int)w.State.Terrain.GetPiece(source).Fatigue, "1단 반복: 내구도 그대로");
            float reach = 0f;
            for (int hit = 0; hit < 4; hit++)
            {
                var o = BrawlLunge(w, 0, 2, target);
                Assert.IsFalse(o.Through, "2단은 지나가지 못함");
                Assert.Greater(o.Cracks, 0);
                Assert.AreEqual(0, o.Breaks, "2단은 지형을 떼지 않는다");
                Assert.AreEqual(1, ImpactCount(w.State.Terrain), "같은 자리 2단은 금 하나가 길어진다");
                Assert.GreaterOrEqual(OnlyImpact(w.State.Terrain).ReachLength, reach);
                reach = OnlyImpact(w.State.Terrain).ReachLength;
            }
            Assert.Greater(reach, config.Combat.Destruct.PierceCrackReach, "다시 노릴 만한 금(다음 3단·던지기가 뚫는 길이)");
            Assert.IsTrue(Untouched(w.State.Terrain, source), "2단 반복: 금만, 지형 그대로");
            Assert.AreEqual(0, FragmentCount(w.State.Terrain));
        }

        [Test]
        public void Brawl_Stage2CrackOnThePillar_IsUsedByTheOpponentsStage3OrThrow()
        {
            var config = Config();
            // 대조: 금 없는 두꺼운 기둥은 3단 한 번에 길이 열리지 않는다(깊은 금 + 얕은 패임).
            var arena = BrawlArena(config);
            var w = BrawlWorld(config, arena);
            float before = TerrainArea(w, arena);
            Assert.IsFalse(BrawlLunge(w, 1, 3, Pillar).Through, "금 없는 기둥은 3단 한 번에 안 뚫림");
            float dent = before - TerrainArea(w, arena);
            Assert.Greater(dent, 0.2f, "얕게 패임");
            Assert.Less(dent, 2f, "통째로 뚫리지는 않음");
            Assert.GreaterOrEqual(LongestCrack(w.State.Terrain), 2f, "깊은 금");

            // P1이 2단으로 낸 금 자리를 P2의 3단이 뚫고 지나간다.
            arena = BrawlArena(config);
            w = BrawlWorld(config, arena);
            Assert.IsFalse(BrawlLunge(w, 0, 2, Pillar).Through);
            Assert.IsTrue(BrawlLunge(w, 1, 3, Pillar).Through, "상대가 낸 금 자리를 3단으로 뚫고 지나감");
            Assert.AreEqual(0, FragmentCount(w.State.Terrain), "3단 잔해는 부스러기");
            Assert.IsTrue(Solid(w, arena, new Vec2(0f, 2.5f)), "기둥 윗부분은 남아 T자를 받친다");
            Assert.IsTrue(Solid(w, arena, new Vec2(0f, 3.5f)), "T자 윗판은 그대로");

            // 같은 금 자리로 P1이 P2를 던져도 뚫린다.
            arena = BrawlArena(config);
            w = BrawlWorld(config, arena);
            BrawlLunge(w, 0, 2, Pillar);
            Assert.IsTrue(BrawlThrown(w, 1, Pillar).Through, "금 간 자리로 던져진 상대는 기둥을 뚫고 나감");
        }

        [Test]
        public void Brawl_Stage3OpensAPassableHole_ThinWallAtOnce_PillarOnTheSecondHit()
        {
            var config = Config();
            float half = config.HalfBody;
            var arena = BrawlArena(config);
            var w = BrawlWorld(config, arena);
            Assert.IsTrue(BrawlLunge(w, 0, 3, ThinWall).Through, "얇은 벽은 3단 한 번에 뚫고 지나감");
            Assert.AreEqual(0, FragmentCount(w.State.Terrain), "3단 잔해는 부스러기(열린 길을 막지 않음)");
            Assert.IsFalse(Solid(w, arena, new Vec2(11.5f, -5f + half), 0.3f), "몸 높이에 구멍");
            Assert.IsTrue(Solid(w, arena, new Vec2(11.5f, -1.5f)), "벽 윗부분은 남음");
            // 열린 길은 걸어서도 지난다(발판 위에서 오른쪽으로 걸으면 구멍을 지나 발판 끝 너머로).
            ref var s = ref w.State;
            s.Fighter1.Position = new Vec2(9.5f, -5f + half);
            s.Fighter1.RestartAction(ActionState.Idle);
            s.Fighter1.Velocity = Vec2.Zero;
            s.Fighter1.Grounded = true;
            bool walked = false;
            for (int i = 0; i < 90 && !walked; i++)
            {
                w.Step(default, In(InputButtons.None, 0, 1));
                walked = w.State.Fighter1.Position.X > 12f + half;
            }
            Assert.IsTrue(walked, "3단으로 연 길을 걸어서 통과");

            arena = BrawlArena(config);
            w = BrawlWorld(config, arena);
            Assert.IsFalse(BrawlLunge(w, 0, 3, Pillar).Through, "두꺼운 기둥은 첫 3단에 패이기만");
            Assert.IsTrue(BrawlLunge(w, 0, 3, Pillar).Through, "같은 자리 두 번째 3단에 길이 열림");
            Assert.IsFalse(Solid(w, arena, new Vec2(0f, 0.6f), 0.4f), "기둥 가운데 몸 높이가 비었다");
            Assert.IsTrue(BrawlLunge(w, 1, 1, Pillar).Through, "열린 길은 상대의 1단도 지나간다");
        }

        [Test]
        public void Brawl_Throws_PierceTheThinWallAtOnce_DigThenPierceThePillar_AndEitherPlayerCanGrabTheChunks()
        {
            var config = Config();
            var arena = BrawlArena(config);
            var w = BrawlWorld(config, arena);
            Assert.IsTrue(BrawlThrown(w, 1, ThinWall).Through, "얇은 벽은 첫 정면 던지기에 뚫림");
            Assert.GreaterOrEqual(FragmentCount(w.State.Terrain), 1, "던지기는 큰 조각");

            // 두 선수 모두 같은 조각을 집을 수 있다(던진 쪽도, 던져진 쪽도).
            for (int i = 0; i < 180; i++)
                w.Step(default, default);
            int slot = -1;
            for (int k = 0; k < arena.FragmentBodyCount && slot < 0; k++)
                if (w.State.Terrain.GetFragment(k).Mode == FragmentMode.Loose) slot = k;
            Assert.GreaterOrEqual(slot, 0, "쉬는 조각이 경기장 안에 남음");
            var at = PropState.At(w.State.Props, arena.FragmentBody(slot)).Position;
            Assert.Less(SimMath.Abs(at.X), arena.HalfWidth - 1f, "경계 안");
            var saved = w.State;
            for (int index = 0; index < 2; index++)
            {
                w.State = saved;
                ref var s = ref w.State;
                ref var f = ref index == 0 ? ref s.Fighter0 : ref s.Fighter1;
                ref var other = ref index == 0 ? ref s.Fighter1 : ref s.Fighter0;
                other.Position = new Vec2(-14f, -9f + config.HalfBody);
                f.Position = new Vec2(at.X - 0.9f, at.Y + 0.4f);
                f.RestartAction(ActionState.Airborne);
                f.Velocity = Vec2.Zero;
                f.HitstopTicks = 0;
                f.StunTicks = 0;
                for (int t = 0; t < 20; t++)
                    w.Step(default, default);
                if (index == 0) w.Step(In(InputButtons.Grab, 0), default);
                else w.Step(default, In(InputButtons.Grab, 0));
                bool held = false;
                for (int k = 0; k < arena.FragmentBodyCount; k++)
                {
                    var frag = w.State.Terrain.GetFragment(k);
                    held |= frag.Mode == FragmentMode.Held && frag.Holder == index;
                }
                Assert.IsTrue(held, "P" + (index + 1) + "도 조각을 집는다");
            }

            arena = BrawlArena(config);
            w = BrawlWorld(config, arena);
            float before = TerrainArea(w, arena);
            Assert.IsFalse(BrawlThrown(w, 1, Pillar).Through, "두꺼운 기둥은 첫 던지기에 깊게 패이기만");
            Assert.Greater(before - TerrainArea(w, arena), 0.8f, "깊게 패임");
            Assert.GreaterOrEqual(LongestCrack(w.State.Terrain), 2f, "깊은 금");
            Assert.GreaterOrEqual(FragmentCount(w.State.Terrain), 1, "큰 조각");
            Assert.IsTrue(BrawlThrown(w, 1, Pillar).Through, "같은 자리 두 번째 던지기에 뚫림");
        }

        [Test]
        public void Brawl_SameSequence_SameResult_AndNextRoundRestoresTerrainAndFragments()
        {
            var config = Config();
            SimWorld Play(out ArenaDef arena)
            {
                arena = BrawlArena(config);
                var w = BrawlWorld(config, arena);
                BrawlLunge(w, 0, 2, Pillar);
                BrawlThrown(w, 1, Pillar);
                BrawlLunge(w, 1, 3, ThinWall);
                BrawlThrown(w, 0, Pillar);
                BrawlLunge(w, 0, 1, ThinWall);
                return w;
            }
            var a = Play(out var arenaA);
            var b = Play(out var arenaB);
            Assert.AreEqual(a.ComputeChecksum(), b.ComputeChecksum(), "같은 입력이면 같은 파괴 결과");
            Assert.AreEqual(TerrainArea(a, arenaA), TerrainArea(b, arenaB), 1e-5f);
            Assert.IsFalse(Untouched(a.State.Terrain, arenaA.PieceSlot(2)), "기둥이 깨졌다");
            Assert.IsFalse(Untouched(a.State.Terrain, arenaA.PieceSlot(4)), "얇은 벽이 깨졌다");

            var s = a.State;
            SimState.StartNextRound(ref s, config, arenaA);
            for (int box = 0; box < 10; box++)
                Assert.IsTrue(Untouched(s.Terrain, arenaA.PieceSlot(box)), "상자 " + box + " 처음 모양");
            Assert.AreEqual(0, FragmentCount(s.Terrain), "조각 없음");
            Assert.AreEqual(0, ImpactCount(s.Terrain), "금 없음");
            a.State = s;
            Assert.IsTrue(Solid(a, arenaA, new Vec2(0f, 0.6f), 0.4f), "기둥 복구");
            Assert.IsTrue(Solid(a, arenaA, new Vec2(11.5f, -4.5f), 0.3f), "얇은 벽 복구");
            for (int k = 0; k < arenaA.FragmentBodyCount; k++)
                Assert.Less(PropState.At(s.Props, arenaA.FragmentBody(k)).Position.Y, -arenaA.HalfHeight - 10f, "조각 몸은 다시 쉬는 자리로");
        }

        // 경계 구조 튕김(2026-11-26, CombatParams.Rescue) ---------------------------------------------------------

        /// <summary>경계(경기장 끝 안쪽 1칸)가 있고 가운데 아래에만 작은 바닥이 있는 맵.</summary>
        static ArenaDef OpenArena() => new ArenaDef("open_bounds", 32, 18, true,
            new[] { new ArenaBox(TerrainKind.Solid, -4f, -9f, 4f, -6f) }, new Vec2(-1f, -6f), new Vec2(1f, -6f));

        /// <summary>P2를 at에서 velocity로 던져진 상태로 보내 처음 경계에 닿을 때까지 진행한다. 닿은 사건을 돌려준다(없으면 Type None).</summary>
        static SimEvent SendToBoundary(SimWorld w, Vec2 at, Vec2 velocity, bool resetImmunity = true)
        {
            ref var s = ref w.State;
            s.Fighter1.Position = at;
            s.Fighter1.RestartAction(ActionState.Thrown);
            s.Fighter1.StunTicks = 30;
            s.Fighter1.HitstopTicks = 0;
            s.Fighter1.Grounded = false;
            if (resetImmunity) s.Fighter1.BoundaryImmunityTicks = 0;
            s.Fighter1.Health = 100;
            s.Fighter1.Velocity = velocity;
            for (int i = 0; i < 60; i++)
            {
                w.Step(default, default);
                for (int e = 0; e < w.Events.Count; e++)
                    if (w.Events[e].Type == SimEventType.BoundaryHit && w.Events[e].Fighter == 1)
                        return w.Events[e];
            }
            return default;
        }

        static float RiseAfterPop(SimWorld w)
        {
            float start = w.State.Fighter1.Position.Y, top = start;
            for (int i = 0; i < 90 && (i < 3 || w.State.Fighter1.Velocity.Y > 0f); i++)
            {
                w.Step(default, default);
                top = SimMath.Max(top, w.State.Fighter1.Position.Y);
            }
            return top - start;
        }

        /// <summary>오른쪽 경계에서 튕긴 뒤 안쪽(왼쪽)으로 날아간 거리(가로 속도가 다할 때까지).</summary>
        static float InwardAfterPop(SimWorld w)
        {
            float start = w.State.Fighter1.Position.X, least = start;
            for (int i = 0; i < 90 && (i < 3 || w.State.Fighter1.Velocity.X < 0f); i++)
            {
                w.Step(default, default);
                least = SimMath.Min(least, w.State.Fighter1.Position.X);
            }
            return start - least;
        }

        [Test]
        public void Rescue_SideBoundary_FixedDamage_NoStun_SameDistanceAtAnySpeed_AndBouncesInward()
        {
            var config = Config();
            ref readonly var r = ref config.Combat.Rescue;
            float? distance = null;
            foreach (float speed in new[] { 20f, 48f })
            {
                var w = TestWorlds.CreateAt(new Vec2(-2f, -6f + config.HalfBody), new Vec2(2f, -6f + config.HalfBody), config, OpenArena());
                var hit = SendToBoundary(w, new Vec2(13f, 0f), new Vec2(speed, 0f));
                Assert.AreEqual(SimEventType.BoundaryHit, hit.Type, "속도 " + speed + ": 오른쪽 경계에 닿음");
                Assert.AreEqual(r.Damage, (int)hit.Strength, "속도와 상관없는 고정 피해");
                Assert.AreEqual(100 - r.Damage, w.State.Fighter1.Health);
                Assert.AreEqual(0, w.State.Fighter1.StunTicks, "긴 경직 없음");
                Assert.AreEqual(ActionState.Airborne, w.State.Fighter1.Action, "곧바로 공중 조작 상태");
                Assert.LessOrEqual(w.State.Fighter1.HitstopTicks, r.Hitstop, "짧은 히트스탑만");
                // 2026-11-28 사용자 요청: 옆 경계는 위로 띄우지 않고 반대쪽(안쪽)으로 튕긴다(살짝 위로).
                Assert.AreEqual(-r.InwardSpeed, w.State.Fighter1.Velocity.X, 1e-3f, "안쪽으로 튕김");
                Assert.AreEqual(r.SideLiftSpeed, w.State.Fighter1.Velocity.Y, 1e-3f, "위로는 살짝만");
                Assert.Less(r.SideLiftSpeed, r.InwardSpeed, "위보다 옆으로 더 크게");
                Assert.AreEqual(config.Movement.AirJumps, w.State.Fighter1.AirJumpsLeft, "공중 점프 회복");
                float travel = InwardAfterPop(w);
                if (distance == null) distance = travel;
                else Assert.AreEqual(distance.Value, travel, 0.05f, "튕겨 나가는 거리는 부딪힌 속도와 상관없음");
            }
            Assert.That(distance.Value, Is.InRange(3f, 9f), "경계에서 충분히 떨어지게 안쪽으로");
        }

        [Test]
        public void Rescue_ThePoppedPlayerCanSteer_AndAHitDuringImmunity_PopsWithoutDamage()
        {
            var config = Config();
            float[] x = new float[2];
            for (int k = 0; k < 2; k++)
            {
                var w = TestWorlds.CreateAt(new Vec2(-2f, -6f + config.HalfBody), new Vec2(2f, -6f + config.HalfBody), config, OpenArena());
                SendToBoundary(w, new Vec2(13f, 0f), new Vec2(40f, 0f));
                // 안쪽(왼쪽)으로 튕겨 나가는 중에 반대(오른쪽)로 누르면 곧바로 꺾인다.
                for (int i = 0; i < 16; i++)
                    w.Step(default, k == 0 ? default : In(InputButtons.None, 0, 1));
                x[k] = w.State.Fighter1.Position.X;
                if (k == 1)
                {
                    // 면역 중 다시 경계로.
                    Assert.Greater(w.State.Fighter1.BoundaryImmunityTicks, 0);
                    var again = SendToBoundary(w, new Vec2(13.5f, 1f), new Vec2(30f, 0f), resetImmunity: false);
                    Assert.AreEqual(SimEventType.BoundaryHit, again.Type);
                    Assert.AreEqual(0, (int)again.Strength, "면역 중엔 피해 없음");
                    Assert.AreEqual(100, w.State.Fighter1.Health);
                    Assert.AreEqual(-config.Combat.Rescue.InwardSpeed, w.State.Fighter1.Velocity.X, 1e-3f, "그래도 다시 안쪽으로 튕김");
                }
            }
            Assert.Greater(x[1], x[0] + 0.3f, "튕겨 나간 직후 공중에서 방향 조작");
        }

        [Test]
        public void Rescue_BottomPopsUp_TopPushesDownWithoutDamage()
        {
            var config = Config();
            var w = TestWorlds.CreateAt(new Vec2(-2f, -6f + config.HalfBody), new Vec2(2f, -6f + config.HalfBody), config, OpenArena());
            var bottom = SendToBoundary(w, new Vec2(10f, -5f), new Vec2(0f, -30f));
            Assert.AreEqual(SimEventType.BoundaryHit, bottom.Type, "아래 경계");
            Assert.AreEqual(config.Combat.Rescue.Damage, (int)bottom.Strength);
            Assert.AreEqual(config.Combat.Rescue.PopSpeed, w.State.Fighter1.Velocity.Y, 1e-3f, "아래 경계는 위로 구조");
            Assert.That(RiseAfterPop(w), Is.InRange(4f, 8f), "주변 발판으로 돌아갈 만큼 높게");

            w = TestWorlds.CreateAt(new Vec2(-2f, -6f + config.HalfBody), new Vec2(2f, -6f + config.HalfBody), config, OpenArena());
            var top = SendToBoundary(w, new Vec2(0f, 6.5f), new Vec2(0f, 40f));
            Assert.AreEqual(SimEventType.BoundaryHit, top.Type, "위 경계");
            Assert.AreEqual(0, (int)top.Strength, "위 경계는 피해 없음");
            Assert.AreEqual(100, w.State.Fighter1.Health);
            Assert.LessOrEqual(w.State.Fighter1.Velocity.Y, -config.Combat.Rescue.TopPushSpeed + 1e-3f, "부드럽게 아래로");
            Assert.AreEqual(0, w.State.Fighter1.BoundaryImmunityTicks, "위 경계는 면역도 쓰지 않음");
        }

        [Test]
        public void Rescue_PhysicsBoxesFlyOutOfTheArena_AndAreRetiredOutside()
        {
            // 2026-11-28 사용자 요청: 구조물은 경계에 막히지 않고 경기장 밖으로 날아간다. 밖으로 멀리 나가면 거둔다(그 자리에 재움).
            foreach (bool leave in new[] { true, false })
            {
                var combat = Config().Combat;
                combat.Rescue.ObjectsLeave = leave;
                var config = new SimConfig(MovementParams.Default, BrawlParams.Match(MatchParams.Default), combat, RuleSet.Brawl);
                var box = new PropDef { Kind = PropKind.LooseBox, Center = new Vec2(10f, 0f), HalfSize = new Vec2(.5f, .5f), AnchorProp = -1, StartAwake = true };
                var arena = OpenArena().WithProps(new[] { box });
                var w = TestWorlds.CreateAt(new Vec2(-2f, -6f + config.HalfBody), new Vec2(2f, -6f + config.HalfBody), config, arena);
                PropState.Get(ref w.State.Props, 0).Velocity = new Vec2(30f, 6f);
                float most = 0f;
                for (int i = 0; i < 60; i++)
                {
                    w.Step(default, default);
                    most = SimMath.Max(most, PropState.At(w.State.Props, 0).Position.X);
                }
                var body = PropState.At(w.State.Props, 0);
                if (leave)
                {
                    Assert.Greater(most, arena.HalfWidth + PropPhysics.ObjectExitMargin, "경계를 지나 경기장 밖으로 날아감");
                    Assert.IsTrue(PropPhysics.Asleep(body, config.Combat.Props), "밖으로 나간 몸은 거둬 재운다");
                    float x = body.Position.X;
                    for (int i = 0; i < 30; i++) w.Step(default, default);
                    Assert.AreEqual(x, PropState.At(w.State.Props, 0).Position.X, 1e-5f, "거둔 몸은 더 움직이지 않는다");
                }
                else
                    Assert.LessOrEqual(most, arena.BoundaryHalfWidth + .05f, "끈 설정은 예전처럼 경계가 막는다");
            }
        }

        [Test]
        public void Rescue_IsOffInConfigsWithoutDestruction_SoOldMatchesKeepTheirBounce()
        {
            var plain = Config(false);
            Assert.IsFalse(plain.Combat.Rescue.Enabled);
            var w = TestWorlds.CreateAt(new Vec2(-2f, -6f + plain.HalfBody), new Vec2(2f, -6f + plain.HalfBody), plain, OpenArena());
            SendToBoundary(w, new Vec2(13f, 0f), new Vec2(48f, 0f));
            Assert.Greater(w.State.Fighter1.StunTicks, 0, "파괴 없는 경기는 예전 경계 튕김(경직 있음)");
        }

        // 보로노이 칸(2026-11-26, DestructParams.Cells) ------------------------------------------------------------

        static SimConfig CellConfig()
        {
            var combat = BrawlParams.Combat(CombatParams.Default, revisedBalance: true, grip: true);
            combat.Destruct = DestructParams.Default;
            combat.Destruct.Cells = true;
            combat.Rescue = BoundaryRescueParams.Default;
            return new SimConfig(MovementParams.Default, BrawlParams.Match(MatchParams.Default), combat, RuleSet.Brawl);
        }

        static int CellsWithStage(in TerrainState t, ArenaDef arena, int stage)
        {
            int n = 0;
            for (int c = 0; c < arena.CellCount; c++) if (t.GetCell(c) == stage) n++;
            return n;
        }

        static int DamagedCells(in TerrainState t, ArenaDef arena) => arena.CellCount - CellsWithStage(t, arena, 0);

        static float PolygonArea(ConvexPolygon p)
        {
            float a = 0f;
            for (int i = 0; i < p.Count; i++) a += ConvexPolygon.Cross(p.Point(i), p.Point((i + 1) % p.Count));
            return a * 0.5f;
        }

        static float CellArea(ArenaDef arena, int cell)
        {
            float a = 0f;
            for (int k = arena.CellPartFirst(cell); k < arena.CellPartFirst(cell) + arena.CellPartCount(cell); k++)
                a += PolygonArea(arena.GetBox(arena.PartBox(k)).Polygon);
            return a;
        }

        /// <summary>바닥 위 y 0~1에 2×1 타일 여섯 개(x −6~6)를 이어 붙인 발판 맵.</summary>
        static ArenaDef TileRowArena(SimConfig config)
        {
            var boxes = new System.Collections.Generic.List<ArenaBox> { new ArenaBox(TerrainKind.Solid, -16f, -9f, 16f, Floor) };
            for (int k = 0; k < 6; k++)
                boxes.Add(new ArenaBox(TerrainKind.Solid, -6f + 2f * k, 0f, -4f + 2f * k, 1f));
            return TerrainDestruction.PrepareArena(new ArenaDef("tile_row", boxes.ToArray(), new Vec2(-1f, Floor), new Vec2(0.5f, Floor)), config);
        }

        /// <summary>선수 0이 at에서 velocity로 출발한 3단 박치기(또는 다른 행동). 60틱 진행하고 가장 높이 오른 몸 가운데 높이를 돌려준다.</summary>
        static float Launch(SimWorld w, ActionState action, int stage, Vec2 at, Vec2 velocity, int ticks = 60)
        {
            ref var s = ref w.State;
            s.Fighter0.Position = at;
            s.Fighter0.RestartAction(action);
            s.Fighter0.LungeStage = (byte)stage;
            s.Fighter0.StunTicks = action == ActionState.Lunge ? 0 : 30;
            s.Fighter0.Velocity = velocity;
            s.Fighter0.HitstopTicks = 0;
            s.Fighter0.Grounded = false;
            s.Fighter0.Health = 100;
            s.Terrain.Cooldown0 = 0;
            float top = at.Y;
            for (int i = 0; i < ticks; i++)
            {
                w.Step(default, default);
                top = SimMath.Max(top, w.State.Fighter0.Position.Y);
            }
            return top;
        }

        [Test]
        public void Cells_CoverEveryTerrainBoxExactly_AreTheSameOnBothPCs_AndFitTheState()
        {
            var config = CellConfig();
            var a = BrawlArena(config);
            var b = BrawlArena(config);
            Assert.AreEqual(10, a.PieceSourceCount, "Brawl의 단단한 상자 열 개(테두리·바닥·천장 포함) 모두 칸으로 나뉨");
            for (int box = 0; box < 10; box++)
                Assert.AreEqual(box, a.PieceBox(a.PieceSlot(box)), "상자 번호 " + box + " 그대로");
            Assert.LessOrEqual(a.CellCount, TerrainState.CellCapacity);
            Assert.AreEqual(a.PartCount, b.PartCount);
            for (int k = 0; k < a.PartCount; k++)
            {
                var pa = a.GetBox(a.PartBox(k)).Polygon;
                var pb = b.GetBox(b.PartBox(k)).Polygon;
                Assert.AreEqual(pa.Count, pb.Count, "조각 " + k + " 두 PC 같은 모양");
                for (int i = 0; i < pa.Count; i++)
                    Assert.AreEqual(pa.Point(i), pb.Point(i), "조각 " + k + " 두 PC 같은 꼭짓점");
            }
            for (int src = 0; src < a.PieceSourceCount; src++)
            {
                var box = a.PieceSource(src);
                float boxArea = (box.MaxX - box.MinX) * (box.MaxY - box.MinY);
                float sum = 0f;
                for (int k = 0; k < a.SourcePartCount(src); k++)
                    sum += PolygonArea(a.GetBox(a.PartBox(a.SourcePart(src, k))).Polygon);
                Assert.AreEqual(boxArea, sum, boxArea * 0.01f, "상자 " + src + "를 조각이 빈틈없이 덮음");
            }
            for (int c = 0; c < a.CellCount; c++)
            {
                float area = CellArea(a, c);
                Assert.Greater(area, 0.15f, "칸 " + c + "은 덩어리");
                Assert.Less(area, 2.5f, "칸 " + c + "은 몸 크기쯤");
            }
            Assert.AreNotEqual(a.SourceRegion(a.PieceSlot(4)), a.SourceRegion(a.PieceSlot(6)), "발판 위에 선 벽은 이음매로 남음(크기가 다른 직각 맞닿음)");
        }

        [Test]
        public void Cells_ConnectedTiles_AreOneRegion_AndCellsCrossTileBorders()
        {
            var config = CellConfig();
            var arena = TileRowArena(config);
            int region = arena.SourceRegion(arena.PieceSlot(1));
            for (int box = 2; box <= 6; box++)
                Assert.AreEqual(region, arena.SourceRegion(arena.PieceSlot(box)), "이어진 타일 " + box + "는 같은 영역");
            int crossing = 0;
            for (int c = 0; c < arena.CellCount; c++)
            {
                if (arena.CellRegion(c) != region) continue;
                int first = arena.CellPartFirst(c);
                int src = arena.PartSource(first);
                for (int k = first + 1; k < first + arena.CellPartCount(c); k++)
                    if (arena.PartSource(k) != src) { crossing++; break; }
            }
            Assert.Greater(crossing, 0, "칸이 타일 경계를 넘어 이어짐");
        }

        [Test]
        public void Cells_Stage3UnderATileBorder_OpensAHoleAcrossTiles_WithoutDeletingWholeTiles()
        {
            var config = CellConfig();
            float half = config.HalfBody;
            var arena = TileRowArena(config);
            var w = World(config, arena, -12f, 12f);
            float top = Launch(w, ActionState.Lunge, 3, new Vec2(0f, -half - 0.35f), new Vec2(0f, config.Combat.Grip.Stage3Speed));
            Assert.Greater(top, 1f + half, "타일 경계 밑에서 3단 → 위로 뚫고 나감");
            Assert.IsFalse(Solid(w, arena, new Vec2(0f, 0.5f), 0.3f), "구멍");
            Assert.IsTrue(Solid(w, arena, new Vec2(-1.85f, 0.5f), 0.05f) && Solid(w, arena, new Vec2(1.85f, 0.5f), 0.05f), "양쪽 타일은 통째로 사라지지 않음");
            int lostLeft = 0, lostRight = 0;
            for (int c = 0; c < arena.CellCount; c++)
            {
                if (w.State.Terrain.GetCell(c) != TerrainState.CellRemoved) continue;
                for (int k = arena.CellPartFirst(c); k < arena.CellPartFirst(c) + arena.CellPartCount(c); k++)
                {
                    var box = arena.PieceSource(arena.PartSource(k));
                    if (box.MaxX <= 0.01f) lostLeft++; else lostRight++;
                }
            }
            Assert.Greater(lostLeft, 0);
            Assert.Greater(lostRight, 0, "구멍이 타일 경계에 갇히지 않음");
        }

        [TestCase(ThinWall)]
        [TestCase(Pillar)]
        public void Cells_Stage1Stage2AndKnockback_NeverChangeTerrain(int target)
        {
            var config = CellConfig();
            var arena = BrawlArena(config);
            var w = BrawlWorld(config, arena);
            int bumps = 0;
            for (int hit = 0; hit < 3; hit++)
            {
                var o1 = BrawlLunge(w, 0, 1, target);
                var o2 = BrawlLunge(w, 0, 2, target);
                Assert.IsFalse(o1.Through || o2.Through);
                bumps += o1.Bumps + o2.Bumps;
            }
            // 빠른 넉백(맞아 날아가는 몸)도 연출만.
            ref var s = ref w.State;
            s.Fighter1.Position = FrontOf(config, target);
            s.Fighter1.RestartAction(ActionState.Hitstun);
            s.Fighter1.StunTicks = 30;
            s.Fighter1.HitstopTicks = 0;
            s.Fighter1.Grounded = false;
            s.Fighter1.Velocity = new Vec2(45f, 0f);
            s.Terrain.Cooldown1 = 0;
            for (int i = 0; i < 40; i++)
                w.Step(default, default);
            Assert.Greater(bumps, 0, "부딪힌 연출은 남");
            Assert.AreEqual(0, DamagedCells(w.State.Terrain, arena), "1·2단·넉백은 금도 없음");
            Assert.AreEqual(0, FragmentCount(w.State.Terrain));
        }

        [Test]
        public void Cells_Stage3AndThrows_OpenPaths_ThickPillarOnTheSecondHit()
        {
            var config = CellConfig();
            var arena = BrawlArena(config);
            var w = BrawlWorld(config, arena);
            Assert.IsTrue(BrawlLunge(w, 0, 3, ThinWall).Through, "얇은 벽: 3단 한 번에 길");
            Assert.AreEqual(0, FragmentCount(w.State.Terrain), "3단은 부스러기");
            Assert.IsTrue(Solid(w, arena, new Vec2(8f, -5.5f), 0.05f), "벽 밑 발판은 그대로(통로가 바닥 칸을 먹지 않음)");

            arena = BrawlArena(config);
            w = BrawlWorld(config, arena);
            Assert.IsTrue(BrawlThrown(w, 1, ThinWall).Through, "얇은 벽: 첫 던지기에 뚫림");
            Assert.GreaterOrEqual(FragmentCount(w.State.Terrain), 1, "던지기는 칸 모양 큰 조각");

            arena = BrawlArena(config);
            w = BrawlWorld(config, arena);
            Assert.IsFalse(BrawlLunge(w, 0, 3, Pillar).Through, "기둥: 첫 3단은 패임");
            Assert.Greater(CellsWithStage(w.State.Terrain, arena, TerrainState.CellRemoved), 0, "패임");
            Assert.AreEqual(0, DamagedCells(w.State.Terrain, arena) - CellsWithStage(w.State.Terrain, arena, TerrainState.CellRemoved),
                "금(숨은 상태)은 없음: 칸은 멀쩡하거나 떨어짐");
            Assert.IsTrue(BrawlLunge(w, 0, 3, Pillar).Through, "같은 자리 두 번째 3단에 길");
            Assert.IsTrue(BrawlLunge(w, 1, 1, Pillar).Through, "열린 길은 상대 1단도 지나감");

            arena = BrawlArena(config);
            w = BrawlWorld(config, arena);
            Assert.IsFalse(BrawlThrown(w, 1, Pillar).Through, "기둥: 첫 던지기는 깊은 패임");
            Assert.GreaterOrEqual(FragmentCount(w.State.Terrain), 1, "큰 조각");
            Assert.IsTrue(BrawlThrown(w, 1, Pillar).Through, "같은 자리 두 번째 던지기에 뚫림");
        }

        [Test]
        public void Cells_EveryStrongHitCarvesVisibly_EvenAtAnAngle_WithoutHiddenState()
        {
            var config = CellConfig();
            var arena = BrawlArena(config);
            var w = BrawlWorld(config, arena);
            BrawlLunge(w, 0, 3, Pillar);
            int removed = CellsWithStage(w.State.Terrain, arena, TerrainState.CellRemoved);
            Assert.Greater(removed, 0, "첫 3단도 눈에 보이게 패임");
            Assert.AreEqual(removed, DamagedCells(w.State.Terrain, arena), "떨어지지 않은 칸은 모두 멀쩡(금 없음)");
            // 45° 아래에서 비스듬히 같은 자리로(정면이 아니라 뚫기 조건은 아님).
            float half = config.HalfBody;
            var g = config.Combat.Grip;
            Launch(w, ActionState.Lunge, 3, new Vec2(-1f - half - 1.1f, 0.6f - 1.1f), new Vec2(g.Stage3Speed * 0.7071f, g.Stage3Speed * 0.7071f));
            int removedAfter = CellsWithStage(w.State.Terrain, arena, TerrainState.CellRemoved);
            Assert.Greater(removedAfter, removed, "비스듬한 센 충격도 칸을 떼어 냄(헛치지 않음)");
            Assert.AreEqual(removedAfter, DamagedCells(w.State.Terrain, arena));
        }

        // 한 비행에 파괴 한 번 · 패임 반동 · 뚫기 피해 · 구멍 안 조각(2026-11-26) ---------------------------------------

        static int RemovedInRegion(in TerrainState t, ArenaDef arena, int box)
        {
            int region = arena.SourceRegion(arena.PieceSlot(box)), n = 0;
            for (int c = 0; c < arena.CellCount; c++)
                if (arena.CellRegion(c) == region && t.GetCell(c) == TerrainState.CellRemoved) n++;
            return n;
        }

        [Test]
        public void Cells_AThrownBodyBreaksOnlyOnce_TheBounceOffADentDoesNotBreakTheFloor()
        {
            var config = CellConfig();
            float half = config.HalfBody;
            // 바닥(0)과 위쪽 두꺼운 판(1, 두께 2: 첫 던지기는 패임).
            var arena = TerrainDestruction.PrepareArena(new ArenaDef("launch_once", new[]
            {
                new ArenaBox(TerrainKind.Solid, -16f, -9f, 16f, Floor),
                new ArenaBox(TerrainKind.Solid, -6f, 2f, 6f, 4f),
            }, new Vec2(-10f, Floor), new Vec2(10f, Floor)), config);
            var w = TestWorlds.CreateAt(new Vec2(-12f, Floor + half), new Vec2(12f, Floor + half), config, arena);
            ref var s = ref w.State;
            s.Fighter1.Position = new Vec2(0f, -2f);
            s.Fighter1.RestartAction(ActionState.Thrown);
            s.Fighter1.StunTicks = 30;
            s.Fighter1.HitstopTicks = 0;
            s.Fighter1.Grounded = false;
            s.Fighter1.Velocity = new Vec2(0f, config.Combat.Grab.ThrowSpeed);
            s.Terrain.Cooldown1 = 0;
            float bounce = 0f;
            bool broke = false;
            for (int i = 0; i < 120; i++)
            {
                w.Step(default, default);
                if (Has(w, SimEventType.TerrainBreak) && !broke)
                {
                    broke = true;
                    // 같은 틱에 튕긴다(벽꽝). 반동은 패임으로 약해짐.
                    bounce = -w.State.Fighter1.Velocity.Y;
                }
            }
            Assert.IsTrue(broke, "위 판에 패임");
            Assert.Greater(RemovedInRegion(w.State.Terrain, arena, 1), 0);
            Assert.AreEqual(0, RemovedInRegion(w.State.Terrain, arena, 0), "튕겨 나와 떨어진 바닥은 부수지 않음(한 비행에 한 번)");
            Assert.Less(bounce, config.Combat.Grab.ThrowSpeed * config.Combat.WallSplatRestitution * 0.6f, "부수는 데 힘을 써 반동이 약함");
            Assert.AreEqual(0, s.Terrain.Cooldown1, "비행이 끝나면 다시 부술 수 있음");
        }

        [Test]
        public void Pierce_ThrownBodyTakesTheSameImpactDamageAsASplat()
        {
            var config = Config();
            var arena = Arena(config);
            var w = World(config, arena, -6f, -1f);
            ThrownAtWall(w);
            w.State.Fighter1.PendingThrowDamage = 0;
            w.State.Fighter1.Health = 100;
            bool pierced = false;
            for (int i = 0; i < 6 && !pierced; i++)
            {
                w.Step(default, default);
                pierced = Has(w, SimEventType.TerrainBreak);
            }
            Assert.IsTrue(pierced);
            int expected = SimMath.Min(config.Combat.Body.SplatDamageMax, (int)(48f * config.Combat.Body.SplatDamagePerSpeed + 0.5f));
            Assert.AreEqual(expected, w.State.Fighter1.SplatDamageTaken, "벽을 뚫어도 벽꽝만큼 아픔");
            Assert.AreEqual(100 - expected, w.State.Fighter1.Health);
        }

        [Test]
        public void Fragment_RestingInsideAHole_Crumbles_ButOneOnOpenGroundStays()
        {
            var config = CellConfig();
            var arena = Arena(config);
            var w = World(config, arena, -12f, 12f);
            ref var s = ref w.State;
            // 벽(상자 4, x 2~3) 칸을 모두 떨어뜨려 원래 벽 자리를 빈 구멍으로.
            int wall = arena.PieceSlot(4);
            for (int k = 0; k < arena.SourcePartCount(wall); k++)
                s.Terrain.SetCell(arena.PartCell(arena.SourcePart(wall, k)), TerrainState.CellRemoved);
            PlaceFragment(w, arena, new Vec2(2.5f, Floor + 0.3f), 0.3f);
            var inHole = s.Terrain.GetFragment(0);
            var body0 = PropState.At(s.Props, arena.FragmentBody(0));
            s.Terrain.SetFragment(1, inHole);
            ref var body1 = ref PropState.Get(ref s.Props, arena.FragmentBody(1));
            body1 = body0;
            body1.Position = new Vec2(-6f, Floor + 0.3f);
            TerrainDestruction.Sync(s, arena);
            for (int i = 0; i < 30; i++)
                w.Step(default, default);
            Assert.AreEqual(FragmentMode.None, w.State.Terrain.GetFragment(0).Mode, "원래 지형 자리(구멍)에 멈춘 조각은 부스러짐");
            Assert.AreEqual(FragmentMode.Loose, w.State.Terrain.GetFragment(1).Mode, "빈 바닥 위 조각은 남아 집을 수 있음");
        }

        [Test]
        public void Cells_DentChunks_PopBackOutOfTheHole()
        {
            var config = CellConfig();
            var arena = BrawlArena(config);
            var w = BrawlWorld(config, arena);
            Assert.IsFalse(BrawlThrown(w, 1, Pillar).Through, "기둥 첫 던지기는 패임");
            int loose = 0;
            for (int k = 0; k < arena.FragmentBodyCount; k++)
            {
                if (w.State.Terrain.GetFragment(k).Mode != FragmentMode.Loose) continue;
                loose++;
                var at = PropState.At(w.State.Props, arena.FragmentBody(k)).Position;
                Assert.IsFalse(Solid(w, arena, at, 0.05f), "조각이 지형 안에 끼지 않음");
            }
            Assert.GreaterOrEqual(loose, 1, "패임 조각은 구멍 밖으로 튀어나와 집을 수 있게 남음");
        }

        [Test]
        public void Cells_WalkingAcrossABrokenPlatform_DoesNotSnagOnSeams()
        {
            // 칸이 떨어진 상자는 원래 상자 대신 조각들이 충돌을 맡는다. 남은 조각 이음매 위에서 걸리거나 떨어지면 안 된다.
            var config = CellConfig();
            float half = config.HalfBody;
            var arena = BrawlArena(config);
            var w = BrawlWorld(config, arena);
            ref var s = ref w.State;
            int source = arena.PieceSlot(6);
            // 발판 왼쪽 끝 칸 하나만 떨어뜨려 상자를 조각으로 바꾼다.
            int edgeCell = -1;
            for (int k = 0; k < arena.SourcePartCount(source); k++)
            {
                var poly = arena.GetBox(arena.PartBox(arena.SourcePart(source, k))).Polygon;
                if (poly.Contains(new Vec2(5.2f, -5.5f))) edgeCell = arena.PartCell(arena.SourcePart(source, k));
            }
            Assert.GreaterOrEqual(edgeCell, 0);
            s.Terrain.SetCell(edgeCell, TerrainState.CellRemoved);
            TerrainDestruction.Sync(s, arena);
            Assert.IsTrue(arena.Removed.Get(source), "칸이 떨어진 상자는 조각으로 바뀜");
            s.Fighter0.Position = new Vec2(7f, -5f + half);
            s.Fighter1.Position = new Vec2(-14f, -9f + half);
            foreach (int dirSign in new[] { 1, -1 })
            {
                for (int i = 0; i < 70; i++)
                {
                    w.Step(In(InputButtons.None, 0, dirSign), default);
                    float x = w.State.Fighter0.Position.X;
                    if (x > 6.8f && x < 10.4f)
                        Assert.AreEqual(-5f + half, w.State.Fighter0.Position.Y, 0.03f, "이음매 위에서도 발판 높이 그대로(x " + x + ")");
                }
                if (dirSign > 0) Assert.Greater(w.State.Fighter0.Position.X, 10f, "오른쪽 벽 앞까지 걸림 없이");
                else Assert.Less(w.State.Fighter0.Position.X, 7f, "왼쪽으로 걸림 없이");
            }
        }

        [Test]
        public void Cells_SameSequence_SameResult_AndNextRoundRestoresEveryCell()
        {
            var config = CellConfig();
            SimWorld Play(out ArenaDef arena)
            {
                arena = BrawlArena(config);
                var w = BrawlWorld(config, arena);
                BrawlLunge(w, 0, 3, Pillar);
                BrawlThrown(w, 1, Pillar);
                BrawlLunge(w, 1, 3, ThinWall);
                BrawlThrown(w, 0, Pillar);
                return w;
            }
            var a = Play(out var arenaA);
            var b = Play(out var arenaB);
            Assert.AreEqual(a.ComputeChecksum(), b.ComputeChecksum(), "같은 입력이면 같은 칸 결과");
            Assert.Greater(CellsWithStage(a.State.Terrain, arenaA, TerrainState.CellRemoved), 0);
            var s = a.State;
            SimState.StartNextRound(ref s, config, arenaA);
            Assert.AreEqual(0, DamagedCells(s.Terrain, arenaA), "새 라운드: 모든 칸 멀쩡");
            Assert.AreEqual(0, FragmentCount(s.Terrain));
            a.State = s;
            TerrainDestruction.Sync(s, arenaA);
            for (int src = 0; src < arenaA.PieceSourceCount; src++)
                Assert.IsFalse(arenaA.Removed.Get(src), "원래 상자 " + src + "가 다시 충돌");
            Assert.IsTrue(Solid(a, arenaA, new Vec2(0f, 0.6f), 0.4f), "기둥 복구");
        }

        [Test]
        public void Cells_Fuzz_RandomStrongHits_StayDeterministic_InsideTheArena_AndOnlyLoseTerrain()
        {
            // 무작위 위치·각도의 3단 박치기·던져짐 150번(외곽 포함). 두 월드 같은 체크섬, 떨어진 칸은 늘기만, NaN 없음, 선수는 경기장 안.
            var config = CellConfig();
            var arenaA = BrawlArena(config);
            var arenaB = BrawlArena(config);
            var a = BrawlWorld(config, arenaA);
            var b = BrawlWorld(config, arenaB);
            uint seed = 777u;
            float Next() { seed = seed * 1664525u + 1013904223u; return (seed >> 8) * (1f / 16777216f); }
            int removed = 0;
            for (int round = 0; round < 150; round++)
            {
                float x = -16f + Next() * 32f, y = -8f + Next() * 16f;
                float angle = Next() * 6.2831853f;
                bool lunge = Next() < 0.5f;
                float speed = lunge ? config.Combat.Grip.Stage3Speed : 48f;
                var velocity = new Vec2(speed * (float)System.Math.Cos(angle), speed * (float)System.Math.Sin(angle));
                foreach (var w in new[] { a, b })
                {
                    ref var s = ref w.State;
                    if (TerrainCollision.OverlapsSolid(new Vec2(x, y), config.HalfBody, w == a ? arenaA : arenaB))
                        continue;
                    s.Fighter1.Position = new Vec2(x, y);
                    s.Fighter1.RestartAction(lunge ? ActionState.Lunge : ActionState.Thrown);
                    s.Fighter1.LungeStage = (byte)(lunge ? 3 : 0);
                    s.Fighter1.StunTicks = 30;
                    s.Fighter1.HitstopTicks = 0;
                    s.Fighter1.Grounded = false;
                    s.Fighter1.Health = 100;
                    s.Fighter0.Health = 100;
                    s.Fighter1.Velocity = velocity;
                    s.Terrain.Cooldown1 = 0;
                    for (int t = 0; t < 14; t++)
                        w.Step(default, default);
                }
                Assert.AreEqual(a.ComputeChecksum(), b.ComputeChecksum(), "결정론 round " + round);
                int now = CellsWithStage(a.State.Terrain, arenaA, TerrainState.CellRemoved);
                Assert.GreaterOrEqual(now, removed, "떨어진 칸은 되살아나지 않음");
                removed = now;
                foreach (var f in new[] { a.State.Fighter0, a.State.Fighter1 })
                {
                    Assert.IsFalse(float.IsNaN(f.Position.X) || float.IsNaN(f.Position.Y), "선수 위치 NaN");
                    Assert.LessOrEqual(SimMath.Abs(f.Position.X), arenaA.HalfWidth + 0.01f, "선수는 경기장 안 round " + round);
                    Assert.LessOrEqual(SimMath.Abs(f.Position.Y), arenaA.HalfHeight + 0.01f, "선수는 경기장 안 round " + round);
                }
                for (int k = 0; k < arenaA.FragmentBodyCount; k++)
                {
                    var body = PropState.At(a.State.Props, arenaA.FragmentBody(k));
                    Assert.IsFalse(float.IsNaN(body.Position.X) || float.IsNaN(body.Position.Y), "조각 위치 NaN");
                }
            }
            Assert.Greater(removed, 10, "150번 치면 칸이 눈에 띄게 떨어짐");
        }
    }
}
