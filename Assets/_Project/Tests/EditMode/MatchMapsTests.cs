using System.Collections.Generic;
using System.Linq;
using Knockbox.Game;
using Knockbox.Game.Maps;
using Knockbox.Simulation;
using NUnit.Framework;
using UnityEditor;

namespace Knockbox.Tests.EditMode
{
    /// <summary>
    /// 경기 맵 10종(2026-11-28, `Data/Maps/Match`): 제작기 검증 통과, 경기와 같은 파괴 칸 준비(칸 용량 안), 시작 위치 착지,
    /// 봇 둘의 60초 대결 불변식(NaN·지형 속·경기장 이탈·300틱 갇힘 없음), 같은 시드 같은 결과. 닫힌 맵은 바깥 벽·바닥·천장이 있고,
    /// 열린 맵(공중 섬)만 경계를 켠다.
    /// </summary>
    public class MatchMapsTests
    {
        const string Folder = "Assets/_Project/Data/Maps/Match";
        const int FightTicks = 3600;

        static IEnumerable<string> MapPaths() =>
            AssetDatabase.FindAssets("t:MapDefinition", new[] { Folder }).Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p);

        static MapDefinition Load(string path) => AssetDatabase.LoadAssetAtPath<MapDefinition>(path);

        /// <summary>Main과 같은 갈래: 잡기 조작, 파괴 지형(보로노이 칸), 경계 구조 튕김.</summary>
        static SimConfig Config()
        {
            var combat = BrawlParams.Combat(CombatParams.Default, revisedBalance: true, grip: true);
            combat.Destruct = DestructParams.Default;
            combat.Destruct.Cells = true;
            combat.Rescue = BoundaryRescueParams.Default;
            return new SimConfig(MovementParams.Default, BrawlParams.Match(MatchParams.Default), combat, RuleSet.Brawl);
        }

        [Test]
        public void TenMatchMaps_HaveUniqueIds_AndAreMatchMaps()
        {
            var maps = MapPaths().Select(Load).ToArray();
            Assert.AreEqual(10, maps.Length, "경기 맵 10종");
            Assert.AreEqual(maps.Length, maps.Select(m => m.Id).Distinct().Count(), "맵 ID 중복 없음");
            foreach (var m in maps)
                Assert.AreEqual(MapUsage.Match, m.Usage, m.name);
        }

        [TestCaseSource(nameof(MapPaths))]
        public void MatchMap_Validates_PreparesCells_AndSpawnsOnGround(string path)
        {
            var map = Load(path);
            var config = Config();
            var errors = map.Validate();
            Assert.IsEmpty(errors, string.Join("\n", errors));
            var arena = TerrainDestruction.PrepareArena(map.ToArena(), config);
            Assert.Greater(arena.CellCount, 0, "파괴 칸");
            Assert.LessOrEqual(arena.CellCount, TerrainState.CellCapacity);
            bool closed = !arena.HasBoundary;
            if (closed)
            {
                // 닫힌 맵: 경기장 끝 네 변이 모두 단단한 지형으로 막힘.
                float hw = arena.HalfWidth, hh = arena.HalfHeight;
                Assert.IsTrue(TerrainCollision.OverlapsSolid(new Vec2(-hw + 0.5f, 0f), 0.2f, arena), "왼쪽 벽");
                Assert.IsTrue(TerrainCollision.OverlapsSolid(new Vec2(hw - 0.5f, 0f), 0.2f, arena), "오른쪽 벽");
                Assert.IsTrue(TerrainCollision.OverlapsSolid(new Vec2(0f, -hh + 0.5f), 0.2f, arena), "바닥");
                Assert.IsTrue(TerrainCollision.OverlapsSolid(new Vec2(0f, hh - 0.5f), 0.2f, arena), "천장");
            }
            var world = TestWorlds.Create(MatchPhase.Fighting, 1, config, arena);
            for (int i = 0; i < 40; i++)
                world.Step(default, default);
            Assert.IsTrue(world.State.Fighter0.Grounded && world.State.Fighter1.Grounded, "두 선수가 시작 위치 바닥에 섬");
            Assert.AreEqual(world.State.Fighter0.Position.X, -world.State.Fighter1.Position.X, 1e-4f, "시작 위치 좌우 대칭");
        }

        [TestCaseSource(nameof(MapPaths))]
        public void MatchMap_BotFight_KeepsInvariants_AndIsDeterministic(string path)
        {
            var map = Load(path);
            var config = Config();
            uint a = Fight(map, config, 3u, out string problem, out int rounds);
            Assert.IsNull(problem, problem);
            uint b = Fight(map, config, 3u, out _, out _);
            Assert.AreEqual(a, b, "같은 시드 같은 결과");
            TestContext.WriteLine(map.name + ": 라운드 " + rounds);
        }

        static uint Fight(MapDefinition map, SimConfig config, uint seed, out string problem, out int rounds)
        {
            problem = null;
            rounds = 0;
            var arena = TerrainDestruction.PrepareArena(map.ToArena(), config);
            var world = TestWorlds.Create(MatchPhase.Countdown, seed, config, arena);
            var p1 = new BrawlBot(() => world, 0, 300u + seed * 17u);
            var p2 = new BrawlBot(() => world, 1, 700u + seed * 31u);
            for (int t = 0; t < FightTicks && problem == null; t++)
            {
                int tick = world.State.Tick;
                world.Step(p1.Poll(tick), p2.Poll(tick));
                for (int i = 0; i < world.Events.Count; i++)
                {
                    var e = world.Events[i];
                    if (e.Type == SimEventType.OutOfBounds) problem = $"{map.name} t{t}: 경기장 이탈";
                    else if (e.Type == SimEventType.RoundEnd) rounds++;
                }
                ref readonly var s = ref world.State;
                if (s.Match.Phase != MatchPhase.Fighting)
                    continue;
                problem = problem ?? Check(s.Fighter0, 0, config, arena, map.name, t) ?? Check(s.Fighter1, 1, config, arena, map.name, t);
            }
            return world.ComputeChecksum();
        }

        static string Check(in FighterState f, int index, SimConfig config, ArenaDef arena, string name, int t)
        {
            if (float.IsNaN(f.Position.X) || float.IsNaN(f.Position.Y) || float.IsInfinity(f.Position.X) || float.IsInfinity(f.Position.Y))
                return $"{name} t{t}: P{index + 1} NaN {f.Position}";
            if (SimMath.Abs(f.Position.X) > arena.HalfWidth || SimMath.Abs(f.Position.Y) > arena.HalfHeight)
                return $"{name} t{t}: P{index + 1} 경기장 밖 {f.Position}";
            if (TerrainCollision.OverlapsSolid(f.Position, config.HalfBody - 0.03f, arena))
                return $"{name} t{t}: P{index + 1} 지형 속 {f.Position} {f.Action}";
            bool free = f.Action == ActionState.Idle || f.Action == ActionState.Run || f.Action == ActionState.Airborne
                        || f.Action == ActionState.WallSlide || f.Action == ActionState.KO;
            if (!free && f.ActionTick >= 300)
                return $"{name} t{t}: P{index + 1} {f.Action}에 300틱 갇힘";
            return null;
        }
    }
}
