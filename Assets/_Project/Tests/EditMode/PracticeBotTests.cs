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
    /// 연습 봇(PracticeBot, 2026-12-07 1단계)을 Main과 같은 조작·규칙(좌클릭 잡기 자세·잡기·던지기, 우클릭 박치기 1~3단, 슬라임 조작,
    /// 헛잡기 후 이동·같은 기준 잡기, 파괴 지형, 경계 구조 튕김, 박힘 피해)에서 점검한다.
    /// 불변식(이탈·NaN·지형 속·300틱 갇힘 없음)과 기술 사용, 반응 지연(입력 읽기 없음), 같은 시드 같은 결과, 난이도 차이.
    /// </summary>
    public class PracticeBotTests
    {
        const string Folder = "Assets/_Project/Data/Maps/Match";

        static IEnumerable<string> MapPaths() =>
            AssetDatabase.FindAssets("t:MapDefinition", new[] { Folder }).Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p);

        /// <summary>MatchRunner.PreviewConfig의 Main 갈래와 같은 조작·규칙(이동·경기 수치는 기본 튜닝).</summary>
        static SimConfig MainConfig()
        {
            var combat = BrawlParams.Combat(CombatParams.Default, revisedBalance: true, grip: true, slime: true, grabRevision: true);
            combat.Destruct = DestructParams.Default;
            combat.Destruct.Cells = true;
            combat.Destruct.CursorCarry = true;
            combat.Rescue = BoundaryRescueParams.Default;
            var rules = RuleSet.Brawl;
            rules.ReleaseGrabAtBoundary = rules.Switches.GrabEnabled;
            rules.LandThrowsAtTopBoundary = true;
            rules.ThrowSlamOnly = true;
            return new SimConfig(BrawlParams.Movement(MovementParams.Default), BrawlParams.Match(MatchParams.Default), combat, rules);
        }

        static ArenaDef Arena(string path, SimConfig config) =>
            TerrainDestruction.PrepareArena(AssetDatabase.LoadAssetAtPath<MapDefinition>(path).ToArena(), config);

        static PracticeBot Bot(System.Func<SimWorld> world, int fighter, uint seed, BotDifficulty difficulty)
        {
            var bot = new PracticeBot(world, fighter, seed) { Difficulty = difficulty };
            bot.Reset();
            return bot;
        }

        struct Tally
        {
            public int Lunges, Stage3, Hits, Grabs, Throws, Moving, Ticks, Rounds;
            public int Dealt0, Dealt1;
            /// <summary>2단계: 생긴 파편, 주운 파편, 던진 파편, 파편 명중(선수 둘 합), 던져 박힌 피해 합(P1).</summary>
            public int Spawned, Pickups, FragmentThrows, FragmentHits, SlamDamage0;
            public BotStats Bot0, Bot1;
            /// <summary>P1이 상대를 던진 횟수(P1 기준 던지기 사건).</summary>
            public int Throws0;
            public readonly int Bot0Throws() => Throws0;
            public string Problem;
        }

        /// <summary>두 봇의 한 경기. 불변식 위반은 Problem에 처음 것만 남긴다.</summary>
        static uint Fight(SimConfig config, ArenaDef arena, uint seed, BotDifficulty d0, BotDifficulty d1, int ticks, ref Tally tally,
            System.Func<BotProfile, BotProfile> tune0 = null)
        {
            SimWorld world = null;
            var p1 = Bot(() => world, 0, 300u + seed * 17u, d0);
            var p2 = Bot(() => world, 1, 700u + seed * 31u, d1);
            if (tune0 != null) p1.Profile = tune0(p1.Profile);
            world = TestWorlds.Create(MatchPhase.Countdown, seed, config, arena);
            int h0 = world.State.Fighter0.Health, h1 = world.State.Fighter1.Health;
            string where = $"{arena.Name} 시드 {seed} {d0}/{d1}";
            for (int t = 0; t < ticks; t++)
            {
                int tick = world.State.Tick;
                bool thrown1 = world.State.Fighter1.Action == ActionState.Thrown;
                var a = p1.Poll(tick);
                var b = p2.Poll(tick);
                world.Step(a, b);
                ref readonly var s = ref world.State;
                for (int i = 0; i < world.Events.Count; i++)
                {
                    var e = world.Events[i];
                    switch (e.Type)
                    {
                        case SimEventType.OutOfBounds:
                            tally.Problem ??= $"{where} t{t}: 경기장 이탈";
                            break;
                        case SimEventType.LungeStart:
                            tally.Lunges++;
                            if (s.GetFighter(e.Fighter).LungeStage >= 3) tally.Stage3++;
                            break;
                        case SimEventType.Hit: tally.Hits++; break;
                        case SimEventType.Grab: tally.Grabs++; break;
                        case SimEventType.Throw:
                            tally.Throws++;
                            if (e.Fighter == 1) tally.Throws0++; // 던지기 사건의 선수는 던져진 쪽
                            break;
                        case SimEventType.FragmentSpawn: tally.Spawned++; break;
                        case SimEventType.FragmentPickup: tally.Pickups++; break;
                        case SimEventType.FragmentThrow: tally.FragmentThrows++; break;
                        case SimEventType.FragmentHit: tally.FragmentHits++; break;
                        case SimEventType.RoundEnd: tally.Rounds++; break;
                    }
                }
                // 체력이 줄면 상대가 준 피해로 센다(라운드 재구성으로 느는 것은 세지 않는다).
                if (s.Fighter0.Health < h0) tally.Dealt1 += h0 - s.Fighter0.Health;
                if (s.Fighter1.Health < h1)
                {
                    tally.Dealt0 += h1 - s.Fighter1.Health;
                    // 던져진 몸이 박힌 피해(던져진 동안 또는 그 틱에 박혀 상태가 바뀜).
                    if (thrown1 || s.Fighter1.Action == ActionState.Thrown)
                        tally.SlamDamage0 += h1 - s.Fighter1.Health;
                }
                h0 = s.Fighter0.Health;
                h1 = s.Fighter1.Health;
                if (s.Match.Phase != MatchPhase.Fighting)
                    continue;
                tally.Ticks++;
                if (a.MoveX != 0 || b.MoveX != 0) tally.Moving++;
                tally.Problem ??= Check(s.Fighter0, 0, config, arena, where, t) ?? Check(s.Fighter1, 1, config, arena, where, t);
            }
            tally.Bot0 = Add(tally.Bot0, p1.Stats);
            tally.Bot1 = Add(tally.Bot1, p2.Stats);
            return world.ComputeChecksum();
        }

        static BotStats Add(BotStats a, BotStats b) => new BotStats
        {
            Fetches = a.Fetches + b.Fetches, Shots = a.Shots + b.Shots, Dodges = a.Dodges + b.Dodges, Breaches = a.Breaches + b.Breaches,
            Lookaheads = a.Lookaheads + b.Lookaheads, LookaheadSwitches = a.LookaheadSwitches + b.LookaheadSwitches, Switches = a.Switches + b.Switches,
            ShotLooks = a.ShotLooks + b.ShotLooks, ShotLookHits = a.ShotLookHits + b.ShotLookHits,
        };

        static string Check(in FighterState f, int index, SimConfig config, ArenaDef arena, string where, int t)
        {
            if (float.IsNaN(f.Position.X) || float.IsNaN(f.Position.Y) || float.IsInfinity(f.Position.X) || float.IsInfinity(f.Position.Y))
                return $"{where} t{t}: P{index + 1} NaN {f.Position}";
            if (SimMath.Abs(f.Position.X) > arena.HalfWidth || SimMath.Abs(f.Position.Y) > arena.HalfHeight)
                return $"{where} t{t}: P{index + 1} 경기장 밖 {f.Position}";
            // 모서리 오르기(Mantle)는 시작·끝 자리만 비었는지 보고 그 사이는 지형을 지나가는 기존 이동이라(기운 파괴 칸 옆에서 몇 틱 겹침),
            // 오르는 동안이 아니라 끝난 자리(다음 상태)를 본다.
            if (f.Action != ActionState.Mantle && TerrainCollision.OverlapsSolid(f.Position, config.HalfBody - 0.03f, arena))
                return $"{where} t{t}: P{index + 1} 지형 속 {f.Position} {f.Action}";
            bool free = f.Action == ActionState.Idle || f.Action == ActionState.Run || f.Action == ActionState.Airborne
                        || f.Action == ActionState.WallSlide || f.Action == ActionState.Climb || f.Action == ActionState.KO;
            if (!free && f.ActionTick >= 300)
                return $"{where} t{t}: P{index + 1} {f.Action}에 300틱 갇힘";
            return null;
        }

        [TestCase(BotDifficulty.Easy)]
        [TestCase(BotDifficulty.Normal)]
        [TestCase(BotDifficulty.Hard)]
        public void PracticeBotMatches_KeepInvariants_AndUseTheirMoves(BotDifficulty difficulty)
        {
            var config = MainConfig();
            var tally = new Tally();
            uint seed = 1;
            foreach (var path in MapPaths())
                Fight(config, Arena(path, config), seed++, difficulty, difficulty, 2400, ref tally);
            string report = $"[Knockbox][PracticeBot] {difficulty}: 싸움 {tally.Ticks / 60f:F0}초, 라운드 {tally.Rounds}, 박치기 {tally.Lunges}(3단 {tally.Stage3}), 명중 {tally.Hits}, "
                            + $"잡기 {tally.Grabs}, 던지기 {tally.Throws}, 이동 입력 {100f * tally.Moving / System.Math.Max(1, tally.Ticks):F0}% / "
                            + $"파편 생김 {tally.Spawned}·주움 {tally.Pickups}·던짐 {tally.FragmentThrows}·명중 {tally.FragmentHits}, "
                            + $"봇: 주우러 감 {tally.Bot0.Fetches + tally.Bot1.Fetches}, 피함 {tally.Bot0.Dodges + tally.Bot1.Dodges}, "
                            + $"벽 뚫기 {tally.Bot0.Breaches + tally.Bot1.Breaches}, 앞 수 읽기 {tally.Bot0.Lookaheads + tally.Bot1.Lookaheads}"
                            + $"(바꿈 {tally.Bot0.LookaheadSwitches + tally.Bot1.LookaheadSwitches}), 파편 조준 읽기 {tally.Bot0.ShotLooks + tally.Bot1.ShotLooks}(맞음 {tally.Bot0.ShotLookHits + tally.Bot1.ShotLookHits}), 봇 던짐 {tally.Bot0.Shots + tally.Bot1.Shots}";
            TestContext.WriteLine(report);
            UnityEngine.Debug.Log(report);
            Assert.IsNull(tally.Problem, tally.Problem);
            Assert.Greater(tally.Lunges, 20, "박치기를 쓴다");
            Assert.Greater(tally.Grabs, 2, "잡는다");
            Assert.Greater(tally.Throws, 1, "잡으면 던진다");
            Assert.Greater(tally.Moving, tally.Ticks / 4, "가만히 서 있지 않는다");
            if (difficulty != BotDifficulty.Easy)
                Assert.Greater(tally.Stage3, 0, "보통·어려움은 3단 박치기도 쓴다");
        }

        [Test]
        public void ShotThreatens_OnlyShotsPassingNearSoon()
        {
            var me = new Vec2(0f, 0f);
            Assert.IsTrue(PracticeBot.ShotThreatens(me, new Vec2(-10f, .3f), new Vec2(48f, 0f), 1.4f, .6f, out float t), "정면으로 오는 파편");
            Assert.AreEqual(10f / 48f, t, 1e-3f);
            Assert.IsFalse(PracticeBot.ShotThreatens(me, new Vec2(-10f, 3f), new Vec2(48f, 0f), 1.4f, .6f, out _), "머리 위로 지나감");
            Assert.IsFalse(PracticeBot.ShotThreatens(me, new Vec2(10f, 0f), new Vec2(48f, 0f), 1.4f, .6f, out _), "멀어지는 파편");
            Assert.IsFalse(PracticeBot.ShotThreatens(me, new Vec2(-40f, 0f), new Vec2(48f, 0f), 1.4f, .6f, out _), "0.6초 안에 오지 않음");
        }

        /// <summary>던지기 앞 수 읽기는 사본만 돌린다: 봇이 묻는 동안 실제 월드 상태(체크섬)가 바뀌지 않고, 같은 시드면 같은 경기다.</summary>
        [Test]
        public void Lookahead_DoesNotChangeTheRealWorld()
        {
            var config = MainConfig();
            int looked = 0;
            foreach (var path in MapPaths().Take(4))
            {
                var arena = Arena(path, config);
                SimWorld world = null;
                var p1 = Bot(() => world, 0, 41u, BotDifficulty.Hard);
                var p2 = Bot(() => world, 1, 43u, BotDifficulty.Hard);
                world = TestWorlds.Create(MatchPhase.Countdown, 9u, config, arena);
                for (int t = 0; t < 1500; t++)
                {
                    uint before = world.ComputeChecksum();
                    var a = p1.Poll(world.State.Tick);
                    var b = p2.Poll(world.State.Tick);
                    Assert.AreEqual(before, world.ComputeChecksum(), $"{arena.Name} t{t}: 봇이 실제 상태를 바꿨다");
                    world.Step(a, b);
                }
                looked += p1.Stats.Lookaheads + p2.Stats.Lookaheads;
            }
            Assert.Greater(looked, 0, "어려움은 던지기 앞 수 읽기를 한다");
        }

        /// <summary>
        /// 앞 수 읽기를 켠 어려움은 끈 어려움보다 던진 상대를 더 잘 박는다(던지기 한 번당 박힘 피해, 같은 시드·맵).
        /// </summary>
        [Test]
        public void LookaheadThrows_LandMoreSlamDamagePerThrow()
        {
            var config = MainConfig();
            var on = new Tally();
            var off = new Tally();
            uint seed = 60;
            for (int round = 0; round < 2; round++)
                foreach (var path in MapPaths())
                {
                    Fight(config, Arena(path, config), seed, BotDifficulty.Hard, BotDifficulty.Normal, 2400, ref on);
                    Fight(config, Arena(path, config), seed, BotDifficulty.Hard, BotDifficulty.Normal, 2400, ref off,
                        p => { p.LookaheadThrows = 0; return p; });
                    seed++;
                }
            float perOn = on.SlamDamage0 / (float)System.Math.Max(1, on.Bot0Throws());
            float perOff = off.SlamDamage0 / (float)System.Math.Max(1, off.Bot0Throws());
            string report = $"[Knockbox][PracticeBot] 앞 수 읽기 켬: 던짐 {on.Bot0Throws()} 박힘 피해 {on.SlamDamage0} ({perOn:F2}/번, 바꿈 {on.Bot0.LookaheadSwitches}) / "
                            + $"끔: 던짐 {off.Bot0Throws()} 박힘 피해 {off.SlamDamage0} ({perOff:F2}/번)";
            TestContext.WriteLine(report);
            UnityEngine.Debug.Log(report);
            Assert.Greater(on.Bot0.Lookaheads, 0);
            Assert.Greater(perOn, perOff, "앞 수 읽기가 박힘을 늘린다");
        }

        /// <summary>
        /// 파편을 오래 겨누는 상대(사람처럼 들고 기다림): 어려움은 쉬움보다 피해를 덜 받는다.
        /// 2026-12-07 3단계에서 기준을 바꿈: 처음에는 "어려움이 더 뛰어 피한다"였으나(그때 5 : 2), 3단계 뒤 어려움은 겨누는 상대에게 박치기로 파고들어
        /// 일찍 던지게 만들어 뛰어 피하기가 거의 없다(0 : 2). 뛰어 피한 횟수는 보고에만 남긴다.
        /// </summary>
        [Test]
        public void AimedFragment_HardTakesLessDamageThanEasy()
        {
            var config = MainConfig();
            System.Func<BotProfile, BotProfile> holder = p => { p.Fragments = 1f; p.ShotWaitMin = 150; p.ShotWaitMax = 200; return p; };
            var hard = new Tally();
            var easy = new Tally();
            uint seed = 90;
            for (int round = 0; round < 2; round++)
                foreach (var path in MapPaths())
                {
                    Fight(config, Arena(path, config), seed, BotDifficulty.Normal, BotDifficulty.Hard, 2400, ref hard, holder);
                    Fight(config, Arena(path, config), seed, BotDifficulty.Normal, BotDifficulty.Easy, 2400, ref easy, holder);
                    seed++;
                }
            string report = $"[Knockbox][PracticeBot] 파편 겨누는 상대: 어려움 상대 — 주움 {hard.Pickups}·던짐 {hard.FragmentThrows}·명중 {hard.FragmentHits}·피함 {hard.Bot1.Dodges}·받은 피해 {hard.Dealt0} / "
                            + $"쉬움 상대 — 주움 {easy.Pickups}·던짐 {easy.FragmentThrows}·명중 {easy.FragmentHits}·피함 {easy.Bot1.Dodges}·받은 피해 {easy.Dealt0}";
            TestContext.WriteLine(report);
            UnityEngine.Debug.Log(report);
            Assert.Greater(hard.Bot0.Fetches, 0, "오래 겨누는 봇이 파편을 줍는다");
            Assert.Less(hard.Dealt0, easy.Dealt0, "어려움이 피해를 덜 받는다");
        }

        [Test]
        public void SameSeed_SameMatch()
        {
            var config = MainConfig();
            var arena = Arena(MapPaths().First(), config);
            var a = new Tally();
            var b = new Tally();
            uint first = Fight(config, arena, 5u, BotDifficulty.Normal, BotDifficulty.Hard, 1800, ref a);
            uint second = Fight(config, arena, 5u, BotDifficulty.Normal, BotDifficulty.Hard, 1800, ref b);
            Assert.AreEqual(first, second, "같은 시드·난이도면 같은 경기");
        }

        [Test]
        public void HardDealsMoreDamageThanEasy()
        {
            var config = MainConfig();
            int hard = 0, easy = 0;
            uint seed = 11;
            foreach (var path in MapPaths())
            {
                var arena = Arena(path, config);
                // 양쪽 자리를 바꿔 한 번씩.
                var t = new Tally();
                Fight(config, arena, seed, BotDifficulty.Hard, BotDifficulty.Easy, 1800, ref t);
                hard += t.Dealt0;
                easy += t.Dealt1;
                t = new Tally();
                Fight(config, arena, seed + 100u, BotDifficulty.Easy, BotDifficulty.Hard, 1800, ref t);
                hard += t.Dealt1;
                easy += t.Dealt0;
                seed++;
            }
            string report = $"[Knockbox][PracticeBot] 어려움 대 쉬움 준 피해 {hard} : {easy}";
            TestContext.WriteLine(report);
            UnityEngine.Debug.Log(report);
            Assert.Greater(hard, easy * 3 / 2, report);
        }

        /// <summary>
        /// 입력 읽기 없음: 상대가 충전을 시작해도 봇의 입력은 반응 지연(난이도의 최소 지연) 전까지 충전하지 않은 경우와 같다.
        /// 지연 뒤에는 대응한다(입력이 달라진다).
        /// </summary>
        [TestCase(BotDifficulty.Easy)]
        [TestCase(BotDifficulty.Normal)]
        [TestCase(BotDifficulty.Hard)]
        public void SeesOpponentOnlyAfterReactionDelay(BotDifficulty difficulty)
        {
            var config = MainConfig();
            var arena = Arena(MapPaths().First(), config);
            const int chargeAt = 50;
            var profile = BotProfile.For(difficulty);
            var calm = Run(config, arena, difficulty, -1, chargeAt + 120);
            var charge = Run(config, arena, difficulty, chargeAt, chargeAt + 120);
            for (int t = 0; t < chargeAt + profile.ReactionTicks; t++)
                Assert.AreEqual(calm[t], charge[t], $"틱 {t}: 반응 지연 전에 상대 충전에 반응함");
            bool reacted = false;
            for (int t = chargeAt + profile.ReactionTicks; t < calm.Length && !reacted; t++)
                reacted = calm[t] != charge[t];
            Assert.IsTrue(reacted, "지연 뒤에는 충전에 대응한다");
        }

        /// <summary>P2(봇)와 P1(가만히 서 있다가 chargeAt부터 우클릭을 누르고 있음, −1이면 계속 가만히)의 봇 입력.</summary>
        static InputFrame[] Run(SimConfig config, ArenaDef arena, BotDifficulty difficulty, int chargeAt, int ticks)
        {
            SimWorld world = null;
            var bot = Bot(() => world, 1, 99u, difficulty);
            world = TestWorlds.Create(MatchPhase.Fighting, 3u, config, arena);
            var frames = new InputFrame[ticks];
            for (int t = 0; t < ticks; t++)
            {
                int tick = world.State.Tick;
                var opponent = chargeAt >= 0 && t >= chargeAt ? new InputFrame(0, 0, InputButtons.Charge, AimInput.Quantize(new UnityEngine.Vector2(1f, 0f))) : default;
                frames[t] = bot.Poll(tick);
                world.Step(opponent, frames[t]);
            }
            return frames;
        }

        /// <summary>
        /// 일정 간격으로 박치기하는 상대(LungePracticeBot)를 10개 맵에서 30초씩: 어려움은 쉬움보다 덜 맞고, 받아내기·잡기로 더 자주 붙잡는다.
        /// (받아내기만 세지 않는다. 상대가 충전하는 동안 걸어 들어가 잡는 것도 맞는 대응이다: 잡기 &gt; 충전.)
        /// </summary>
        [Test]
        public void HardAnswersLungesBetterThanEasy()
        {
            var config = MainConfig();
            var hard = AgainstLunger(config, BotDifficulty.Hard);
            var easy = AgainstLunger(config, BotDifficulty.Easy);
            string report = $"[Knockbox][PracticeBot] 박치기 상대: 어려움 맞음 {hard.hit}·받아내기 {hard.caught}·잡기 {hard.grabbed}, "
                            + $"쉬움 맞음 {easy.hit}·받아내기 {easy.caught}·잡기 {easy.grabbed}";
            TestContext.WriteLine(report);
            UnityEngine.Debug.Log(report);
            Assert.Less(hard.hit, easy.hit, report);
            Assert.Greater(hard.caught + hard.grabbed, easy.caught + easy.grabbed, report);
            Assert.Greater(hard.caught, 0, "어려움은 박치기를 받아내기도 한다");
        }

        // 길찾기: 발판을 사이에 둔 위아래 대치 ------------------------------------------

        /// <summary>
        /// 떠 있는 발판(가운데 12칸, 두께 1칸) 위에 가만히 선 상대와 그 바로 아래 바닥의 봇(2026-12-07 사용자 보고: 위아래로 발판을 끼고 영원히 대치).
        /// 봇은 발판 끝으로 돌아가 올라가 상대 가까이 간다. 발판을 거꾸로 두어(봇이 위, 상대가 아래) 내려가는 쪽도 본다.
        /// </summary>
        [TestCase(BotDifficulty.Normal, false)]
        [TestCase(BotDifficulty.Hard, false)]
        [TestCase(BotDifficulty.Normal, true)]
        [TestCase(BotDifficulty.Hard, true)]
        public void PlatformBetween_BotGoesAroundToReachOpponent(BotDifficulty difficulty, bool botOnTop)
        {
            var config = MainConfig();
            var arena = TestWorlds.Grid("Shelf", @"
                ################################
                #..............................#
                #..............................#
                #..............................#
                #..............................#
                #..............................#
                #..............................#
                #..............................#
                #..............................#
                #..............................#
                #.........############.........#
                #..............................#
                #..............................#
                #..............................#
                #..............................#
                #..............................#
                #..1........................2..#
                ################################");
            arena = TerrainDestruction.PrepareArena(arena, config);
            float half = config.HalfBody;
            var top = new Vec2(0f, -1f + half);
            var bottom = new Vec2(.3f, -8f + half);
            var world = TestWorlds.CreateAt(botOnTop ? bottom : top, botOnTop ? top : bottom, config, arena);
            var w = world;
            var bot = Bot(() => w, 1, 5u, difficulty);
            int reached = -1, blocked = 0;
            for (int t = 0; t < 900 && reached < 0; t++)
            {
                int tick = world.State.Tick;
                world.Step(default, bot.Poll(tick));
                var a = world.State.Fighter0;
                var b = world.State.Fighter1;
                float dx = b.Position.X - a.Position.X, dy = b.Position.Y - a.Position.Y;
                if (System.Math.Abs(dy) < 1.2f && System.Math.Abs(dx) < 6.5f) reached = t;
                if (System.Math.Abs(dx) < 3f && System.Math.Abs(dy) > 3f) blocked++;
            }
            string report = $"[Knockbox][PracticeBot] 발판 사이 대치({difficulty}, 봇 {(botOnTop ? "위" : "아래")}): 닿은 틱 {reached}, 바로 위아래에 머문 틱 {blocked}";
            TestContext.WriteLine(report);
            UnityEngine.Debug.Log(report);
            Assert.GreaterOrEqual(reached, 0, report);
            Assert.Less(reached, 360, report);
        }

        /// <summary>
        /// 처마가 있는 T자 발판 위에 가만히 선 상대와 아래 발판의 봇(2026-12-08 사용자 보고, 색 맵 2와 같은 높이: 발판 위 9칸, T 기둥이 처마 밑을 막음).
        /// 곧게 오르는 점프·이단 점프로는 처마 밑에 머리를 박거나 기둥 위에 멈춘다(이전 봇은 기둥 위에서 영영 대치).
        /// 봇은 조합 동작(기둥 위에서 대각선 점프 + 이단 점프, 공중 박치기 + 이단 점프 등)을 길찾기 간선으로 찾아 T 위에 오른다. 양쪽 시작을 본다.
        /// </summary>
        [TestCase(BotDifficulty.Easy, false)]
        [TestCase(BotDifficulty.Normal, false)]
        [TestCase(BotDifficulty.Hard, false)]
        [TestCase(BotDifficulty.Hard, true)]
        public void TeePlatform_BotCombinesMovesToReachOpponentOnTop(BotDifficulty difficulty, bool mirrored)
        {
            var config = MainConfig();
            var arena = TestWorlds.Grid("Tee", @"
                ################################
                #..............................#
                #..............................#
                #..............................#
                #..........##########..........#
                #..............##..............#
                #..............##..............#
                #..............##..............#
                #..............##..............#
                #...#......................#...#
                #...#......................#...#
                #...#......................#...#
                #...#......................#...#
                #...#######..........#######...#
                #..............................#
                #..............................#
                #..1........................2..#
                ################################");
            arena = TerrainDestruction.PrepareArena(arena, config);
            float half = config.HalfBody, side = mirrored ? -1f : 1f;
            var opponent = new Vec2(side * 2.5f, 5f + half);
            var start = new Vec2(-side * 6.5f, -3f + half);
            var world = TestWorlds.CreateAt(opponent, start, config, arena);
            var w = world;
            var bot = Bot(() => w, 1, 5u, difficulty);
            int reached = -1;
            for (int t = 0; t < 600 && reached < 0; t++)
            {
                world.Step(default, bot.Poll(world.State.Tick));
                var me = world.State.Fighter1;
                if (me.Grounded && me.Position.Y > 5f) reached = t;
            }
            var stats = bot.Stats;
            var end = world.State.Fighter1.Position;
            string report = $"[Knockbox][PracticeBot] T자 발판({difficulty}, {(mirrored ? "오른쪽" : "왼쪽")} 시작): T 위에 선 틱 {reached}, 조합 동작 {stats.Skills}회(확인 실패 {stats.SkillFails}, 끊김 {stats.SkillAborts}), 끝 위치 ({end.X:0.0},{end.Y:0.0})";
            TestContext.WriteLine(report);
            UnityEngine.Debug.Log(report);
            Assert.GreaterOrEqual(reached, 0, report);
            Assert.Greater(stats.Skills, 0, report);
        }

        // 상대 모델·결과 기억 ------------------------------------------------------

        /// <summary>
        /// 상대 모델 단위 검사: 한 상황에서 본 의도의 확률이 오르고, 상대가 바꾸면(같은 상황에서 다른 의도) 잊고 따라가며, Adapt 0이면 사전 분포, Clear로 처음으로.
        /// 다른 상황은 봇 모습이 같으면 그 모습 전체 분포에 기댄다.
        /// </summary>
        [Test]
        public void OpponentModel_LearnsSituationalIntent_AndReadaptsWhenStyleChanges()
        {
            var m = new BotOpponentModel { LearnRate = .15f };
            int charging = BotOpponentModel.Situation(4f, 0f, BotPosture.Charging);
            int neutral = BotOpponentModel.Situation(4f, 0f, BotPosture.Neutral);
            float prior = m.P(charging, BotIntent.Stance, 1f);
            for (int i = 0; i < 12; i++) m.Observe(charging, BotIntent.Stance);
            for (int i = 0; i < 12; i++) m.Observe(neutral, BotIntent.Advance);
            float learned = m.P(charging, BotIntent.Stance, 1f);
            Assert.Greater(learned, .6f, "충전에 자세로 받는 상대");
            Assert.Less(m.P(neutral, BotIntent.Stance, 1f), .2f, "평소에는 자세를 잡지 않는다(상황별)");
            Assert.AreEqual(prior, m.P(charging, BotIntent.Stance, 0f), 1e-5f, "Adapt 0이면 사전 분포");
            int otherBand = BotOpponentModel.Situation(7f, 0f, BotPosture.Charging);
            Assert.Greater(m.P(otherBand, BotIntent.Stance, 1f), prior, "본 적 없는 거리도 같은 봇 모습 분포에 기댄다");
            for (int i = 0; i < 12; i++) m.Observe(charging, BotIntent.Lunge);
            Assert.Less(m.P(charging, BotIntent.Stance, 1f), learned * .5f, "방식을 바꾸면 잊는다");
            Assert.Greater(m.P(charging, BotIntent.Lunge, 1f), .5f, "새 방식을 따라간다");
            m.Clear();
            Assert.AreEqual(prior, m.P(charging, BotIntent.Stance, 1f), 1e-5f);
        }

        /// <summary>결과 기억 단위 검사: 같은 행동·상황에서 예측보다 결과가 나쁘면 고침이 음수로 쌓이고, 표본이 없는 상황은 행동 전체 고침에 일부 기댄다.</summary>
        [Test]
        public void OutcomeMemory_CorrectsPredictionsFromOwnResults()
        {
            var mem = new BotOutcomeMemory { Rate = .2f };
            int s = BotOpponentModel.Situation(4f, 0f, BotPosture.Charging);
            Assert.AreEqual(0f, mem.Correction(BotOption.Lunge2, s));
            for (int i = 0; i < 10; i++) mem.Learn(BotOption.Lunge2, s, -8f, 4f);
            Assert.Less(mem.Correction(BotOption.Lunge2, s), -8f, "예측 4, 실제 −8: 고침이 −12 가까이");
            int far = BotOpponentModel.Situation(10f, 0f, BotPosture.Charging);
            Assert.Less(mem.Correction(BotOption.Lunge2, far), 0f, "본 적 없는 상황도 행동 전체 고침에 기댄다");
            Assert.AreEqual(0f, mem.Correction(BotOption.Stance, s), "다른 행동은 그대로");
            for (int i = 0; i < 20; i++) mem.Learn(BotOption.Lunge2, s, 6f, 4f);
            Assert.Greater(mem.Correction(BotOption.Lunge2, s), 0f, "결과가 좋아지면 다시 따라간다");
            mem.Clear();
            Assert.AreEqual(0f, mem.Correction(BotOption.Lunge2, s));
        }

        /// <summary>
        /// 실제 대전에서 상대 모델이 채워진다: 박치기 상대에게서는 박치기, 잡기 자세 상대에게서는 잡기 자세 비율이 사전 분포보다 높다.
        /// 모델·기억은 Reset을 넘어 남고 ForgetHabits로 지운다(새 연습 세션).
        /// </summary>
        [Test]
        public void Model_ReadsLungerAndStancer_FromPlay_AndSurvivesReset()
        {
            var config = MainConfig();
            var arena = Arena(MapPaths().First(), config);
            var lunger = AgainstPattern(config, arena, BotDifficulty.Hard, 1f, Pattern.Lunger, 1800, 5u);
            var stancer = AgainstPattern(config, arena, BotDifficulty.Hard, 1f, Pattern.Stancer, 1800, 5u);
            var l = lunger.bot.Model;
            var st = stancer.bot.Model;
            string report = $"[Knockbox][PracticeBot] 모델: 박치기 상대 박치기 {l.Rate(BotIntent.Lunge):F2}·자세 {l.Rate(BotIntent.Stance):F2}·표본 {l.Samples}·떼는 틱 {l.ReleaseTick:F0}, "
                            + $"자세 상대 박치기 {st.Rate(BotIntent.Lunge):F2}·자세 {st.Rate(BotIntent.Stance):F2}·표본 {st.Samples}·유지 {st.StanceHold:F0}, "
                            + $"결과 기억 갱신 {lunger.bot.Stats.Outcomes}/{stancer.bot.Stats.Outcomes}";
            TestContext.WriteLine(report);
            UnityEngine.Debug.Log(report);
            Assert.Greater(l.Rate(BotIntent.Lunge), .15f, report);
            Assert.Greater(l.Rate(BotIntent.Lunge), l.Rate(BotIntent.Stance), report);
            Assert.Greater(st.Rate(BotIntent.Stance), .25f, report);
            Assert.Greater(st.Rate(BotIntent.Stance), st.Rate(BotIntent.Lunge), report);
            Assert.Greater(lunger.bot.Stats.Outcomes, 10, "자기 결과를 기억에 넣는다");
            int samples = l.Samples;
            lunger.bot.Reset();
            Assert.AreEqual(samples, lunger.bot.Model.Samples, "Reset은 모델을 남긴다");
            lunger.bot.ForgetHabits();
            Assert.AreEqual(0, lunger.bot.Model.Samples, "새 연습 세션은 모델을 지운다");
            Assert.AreEqual(0, lunger.bot.Memory.Updates, "새 연습 세션은 결과 기억을 지운다");
        }

        /// <summary>
        /// 적응이 실제로 도움이 된다: 어려움 봇이 받아내는 상대(Catcher)·박치기 상대(Lunger)를 맵 4개에서 1800틱씩 상대할 때
        /// 순피해(준 − 받은)의 합이 상대 모델 켬(Adapt 1)이 끔(Adapt 0)보다 크다. 결과 기억·사본 탐색은 둘 다 켠 채로 같은 시드.
        /// 근거(2026-12-07 평가 도구 BotEval pair None/NoAdapt, 개발 맵 7개 × 시드 묶음 3개, 2400틱): 켬이 30초당 박치기 상대 +8.4(묶음 3개 모두 +),
        /// 받아내는 상대 +10.7, 잡기 자세 상대 +5.7. 이 검사는 그 축소판이라 크기 대신 방향(켬 &gt; 끔)만 본다.
        /// </summary>
        [Test]
        public void Adaptation_ImprovesNetDamageAgainstHabitualOpponents()
        {
            var config = MainConfig();
            int netOn = 0, netOff = 0;
            var lines = new System.Text.StringBuilder();
            uint seed = 11;
            foreach (var path in MapPaths().Take(4))
            {
                var arena = Arena(path, config);
                foreach (var pattern in new[] { Pattern.Catcher, Pattern.Lunger })
                {
                    var on = AgainstPattern(config, arena, BotDifficulty.Hard, 1f, pattern, 1800, seed);
                    var off = AgainstPattern(config, arena, BotDifficulty.Hard, 0f, pattern, 1800, seed);
                    netOn += on.dealt - on.taken;
                    netOff += off.dealt - off.taken;
                    lines.Append($" {arena.Name}/{pattern} {on.dealt - on.taken}:{off.dealt - off.taken}");
                }
                seed++;
            }
            string report = $"[Knockbox][PracticeBot] 적응 켬/끔 순피해 합 {netOn}/{netOff} |{lines}";
            TestContext.WriteLine(report);
            UnityEngine.Debug.Log(report);
            Assert.Greater(netOn, netOff, report);
        }

        /// <summary>
        /// 숨은 정보 없음: 실제 상태의 무작위 흐름(Rng)만 다른 두 월드에서 봇은 같은 입력을 낸다(사본은 봇 시드의 무작위 흐름을 쓴다).
        /// 두 월드를 같은 입력으로 진행하되 틱마다 둘째 월드를 첫째 상태에 Rng만 바꿔 맞춘다(사건 목록도 같은 입력의 진행에서 나온다).
        /// </summary>
        [Test]
        public void Bot_DoesNotReadTheRealRandomStream()
        {
            var config = MainConfig();
            foreach (var path in MapPaths().Take(3))
            {
                var arena = Arena(path, config);
                SimWorld a = null, b = null;
                var botA = Bot(() => a, 1, 77u, BotDifficulty.Hard);
                var botB = Bot(() => b, 1, 77u, BotDifficulty.Hard);
                var opp = Bot(() => a, 0, 78u, BotDifficulty.Normal);
                a = TestWorlds.Create(MatchPhase.Fighting, 4u, config, arena);
                b = new SimWorld(config, arena, a.State);
                for (int t = 0; t < 900; t++)
                {
                    b.State = a.State;
                    b.State.Rng = new SimRng(a.State.Rng.State ^ 0xDEADBEEFu);
                    int tick = a.State.Tick;
                    var ia = botA.Poll(tick);
                    var ib = botB.Poll(tick);
                    Assert.AreEqual(ia, ib, $"{arena.Name} t{t}: 무작위 흐름에 따라 입력이 달라졌다");
                    var io = opp.Poll(tick);
                    b.Step(io, ib);
                    a.Step(io, ia);
                }
                Assert.Greater(botA.Stats.Rollouts, 0, "사본 탐색을 했다");
            }
        }

        enum Pattern { Lunger, Stancer, Catcher }

        /// <summary>제 조작으로 움직이는 상태(던져짐·붙잡힘·경직이 아님).</summary>
        static bool SelfMoving(ActionState a) =>
            a == ActionState.Idle || a == ActionState.Run || a == ActionState.Airborne || a == ActionState.WallSlide || a == ActionState.Climb
            || a == ActionState.GripReady || a == ActionState.Grab || a == ActionState.Charge || a == ActionState.Lunge;

        /// <summary>
        /// P1 고정 습관 상대와 P2 봇(난이도 수치에 적응 정도만 바꿈). Lunger는 LungePracticeBot, Stancer는 봇을 향해 잡기 자세를 70틱 잡고 떼고 20틱 쉬기를 되풀이한다.
        /// Catcher는 봇에게 걸어가다 봇이 8틱 넘게 충전하거나 박치기하면 봇을 향해 잡기 자세로 받는다(사람의 받아내기 습관).
        /// botCaught: 봇이 박치기하다 잡힘, botCatches: 봇이 상대 박치기를 받아냄, botHit: 봇이 맞음. dealt: 봇이 준 피해(상대가 스스로 경계에 닿은 피해 뺌).
        /// </summary>
        static (PracticeBot bot, int botLunges, int botCaught, int botCatches, int botHit, int dealt, int taken, int botGrabs) AgainstPattern(SimConfig config, ArenaDef arena,
            BotDifficulty difficulty, float adapt, Pattern pattern, int ticks, uint seed, bool fragments = true)
        {
            SimWorld world = null;
            var bot = Bot(() => world, 1, 41u + seed, difficulty);
            var profile = bot.Profile;
            profile.Adapt = adapt;
            if (!fragments)
                profile.Fragments = 0f;
            bot.Profile = profile;
            var lunger = new LungePracticeBot(() => world, 0);
            world = TestWorlds.Create(MatchPhase.Fighting, seed, config, arena);
            int lunges = 0, caught = 0, catches = 0, hit = 0, dealt = 0, taken = 0, grabs = 0;
            int h0 = world.State.Fighter0.Health, h1 = world.State.Fighter1.Health;
            for (int t = 0; t < ticks; t++)
            {
                var me = world.State.Fighter0.Action;
                var them = world.State.Fighter1.Action;
                int tick = world.State.Tick;
                InputFrame p1;
                if (pattern == Pattern.Lunger)
                    p1 = lunger.Poll(tick);
                else if (pattern == Pattern.Catcher)
                {
                    var f0 = world.State.Fighter0;
                    var f1 = world.State.Fighter1;
                    var to = new UnityEngine.Vector2(f1.Position.X - f0.Position.X, f1.Position.Y - f0.Position.Y);
                    bool threat = f1.Action == ActionState.Charge && f1.ActionTick >= 8 || f1.Action == ActionState.Lunge;
                    int walk = !threat && UnityEngine.Mathf.Abs(to.x) > 3f ? System.Math.Sign(to.x) : 0;
                    p1 = new InputFrame(walk, 0, threat ? InputButtons.Grab : InputButtons.None, AimInput.Quantize(to));
                }
                else
                {
                    var f0 = world.State.Fighter0;
                    var f1 = world.State.Fighter1;
                    var aim = AimInput.Quantize(new UnityEngine.Vector2(f1.Position.X - f0.Position.X, f1.Position.Y - f0.Position.Y));
                    p1 = new InputFrame(0, 0, t % 90 < 70 ? InputButtons.Grab : InputButtons.None, aim);
                }
                world.Step(p1, bot.Poll(tick));
                for (int i = 0; i < world.Events.Count; i++)
                {
                    var e = world.Events[i];
                    if (e.Type == SimEventType.LungeStart && e.Fighter == 1) lunges++;
                    else if (e.Type == SimEventType.Hit && e.Fighter == 1) hit++;
                    else if (e.Type == SimEventType.Grab && e.Fighter == 1 && them == ActionState.Lunge) caught++;
                    else if (e.Type == SimEventType.Grab && e.Fighter == 0 && me == ActionState.Lunge) catches++;
                    else if (e.Type == SimEventType.Grab && e.Fighter == 0) grabs++;
                }
                // 준 피해는 봇이 만든 것만 센다: 스크립트 상대가 스스로(던져지거나 맞지 않은 채) 아래·옆 경계에 닿은 피해는 뺀다(2026-12-07,
                // 구덩이를 피하는 봇은 그 스크립트 상대를 구덩이로 덜 끌고 들어가 그 몫이 켬·끔에 우연히 갈렸다).
                bool selfFall = false;
                for (int i = 0; i < world.Events.Count; i++)
                    if (world.Events[i].Type == SimEventType.BoundaryHit && world.Events[i].Fighter == 0 && SelfMoving(me))
                        selfFall = true;
                if (world.State.Fighter0.Health < h0 && !selfFall) dealt += h0 - world.State.Fighter0.Health;
                if (world.State.Fighter1.Health < h1) taken += h1 - world.State.Fighter1.Health;
                h0 = world.State.Fighter0.Health; h1 = world.State.Fighter1.Health;
            }
            return (bot, lunges, caught, catches, hit, dealt, taken, grabs);
        }

        /// <summary>
        /// 카드 고르기: 보통·어려움은 높은 등급, 같은 등급이면 아직 없는 카드를 고르고, 쉬움은 기존 자동 선택(뽑은 수 % 선택지 수)이다. 같은 상태면 같은 답.
        /// </summary>
        [Test]
        public void ChooseCard_PrefersRarityThenNewCards()
        {
            var basis = MainConfig();
            var cards = new[]
            {
                new AugmentDef { Id = CardCollectionRules.FirstCardId, Name = "a", Rarity = AugmentRarity.Common, MaxStacks = 4 },
                new AugmentDef { Id = CardCollectionRules.FirstCardId + 1, Name = "b", Rarity = AugmentRarity.Rare, MaxStacks = 4 },
                new AugmentDef { Id = CardCollectionRules.FirstCardId + 2, Name = "c", Rarity = AugmentRarity.Common, MaxStacks = 4 },
            };
            var config = new SimConfig(basis.Movement, basis.Match, basis.Combat, basis.Rules, cards);
            var world = TestWorlds.Create(MatchPhase.Fighting, 1u, config);
            var bot = Bot(() => world, 1, 7u, BotDifficulty.Normal);
            for (int i = 0; i < 3; i++) world.State.Match.SetOption(i, PickOption.AugmentBase + cards[i].Id);
            Assert.AreEqual(1, bot.ChooseCard(world, 1), "높은 등급");
            Assert.AreEqual(1, bot.ChooseCard(world, 1), "같은 상태면 같은 답");
            world.State.Match.SetOption(1, PickOption.AugmentBase + cards[2].Id);
            world.State.Match.SetOption(2, 0);
            world.State.Fighter1.Augments.Add(cards[0].Id);
            Assert.AreEqual(1, bot.ChooseCard(world, 1), "같은 등급이면 아직 없는 카드");
            bot.Difficulty = BotDifficulty.Easy;
            Assert.AreEqual(world.State.Match.GetPicks(1) % 2, bot.ChooseCard(world, 1), "쉬움은 기존 자동 선택");
            Assert.AreEqual(bot.ChooseCard(world, 1), FrontendInputSource.AutomaticOption(world, bot, 1), "자동 선택 경로가 봇의 답을 쓴다");
        }

        static (int hit, int caught, int grabbed) AgainstLunger(SimConfig config, BotDifficulty difficulty)
        {
            int hit = 0, caught = 0, grabbed = 0;
            uint seed = 1;
            foreach (var path in MapPaths())
            {
                var arena = Arena(path, config);
                SimWorld world = null;
                var lunger = new LungePracticeBot(() => world, 0);
                var bot = Bot(() => world, 1, 41u + seed, difficulty);
                world = TestWorlds.Create(MatchPhase.Fighting, seed++, config, arena);
                for (int t = 0; t < 1800; t++)
                {
                    var before = world.State.Fighter0.Action;
                    int tick = world.State.Tick;
                    world.Step(lunger.Poll(tick), bot.Poll(tick));
                    for (int i = 0; i < world.Events.Count; i++)
                    {
                        var e = world.Events[i];
                        if (e.Type == SimEventType.Hit && e.Fighter == 1)
                            hit++;
                        else if (e.Type == SimEventType.Grab && e.Fighter == 0)
                        {
                            if (before == ActionState.Lunge) caught++;
                            else grabbed++;
                        }
                    }
                }
            }
            return (hit, caught, grabbed);
        }
    }
}
