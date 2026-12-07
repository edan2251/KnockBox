using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using Knockbox.Game;
using Knockbox.Game.Maps;
using Knockbox.Simulation;
using UnityEditor;

namespace Knockbox.Tests.EditMode.BotEval
{
    /// <summary>평가할 봇 종류: 새 봇, 재작성 직전 봇(얼린 사본), 같은 날 개선 전 봇(얼린 사본).</summary>
    public enum BotKind : byte { New, Legacy, LegacyV1 }

    /// <summary>끄고 비교할 기능(제거 실험).</summary>
    [Flags]
    public enum Ablation : byte
    {
        None = 0,
        /// <summary>상대 모델(적응)을 끈다: 새 봇은 Adapt 0, 옛 봇은 Adapt 0.</summary>
        NoAdapt = 1,
        /// <summary>새 봇의 결과 기억을 끈다.</summary>
        NoMemory = 2,
        /// <summary>파편 줍기를 끈다.</summary>
        NoFragments = 4,
        /// <summary>새 봇: 사본 값을 쓰지 않는다(상황 판단 점수 + 결과 기억만).</summary>
        NoSearch = 8,
        /// <summary>새 봇: 조합 동작 간선을 쓰지 않는다(SkillMask 0).</summary>
        NoSkills = 16,
    }

    public struct Contestant
    {
        public BotKind Kind;
        public BotDifficulty Difficulty;
        public Ablation Off;

        public Contestant(BotKind kind, BotDifficulty difficulty, Ablation off = Ablation.None)
        {
            Kind = kind;
            Difficulty = difficulty;
            Off = off;
        }

        public override string ToString() => $"{Kind}/{Difficulty}{(Off == Ablation.None ? "" : "-" + Off)}";
    }

    /// <summary>한 판의 숫자(봇 기준). 셋째는 경기 시간을 셋으로 나눈 앞·가운데·뒤.</summary>
    public enum M
    {
        Dealt, Taken, Net, SelfFall, OppSelfFall,
        Dealt1, Dealt2, Dealt3, Taken1, Taken2, Taken3,
        BotLunge, BotLungeHit, BotCaught, BotGrab, BotCatch, BotThrow, ThrowDmg, FragThrow, FragHit, FragTaken,
        OppLunge, OppLungeHitBot, RoundsWon, RoundsLost,
        /// <summary>Switcher·Chaos: 방식이 바뀐 뒤 구간 앞 절반·뒤 절반의 순피해.</summary>
        SegNetEarly, SegNetLate,
        /// <summary>새 봇: 고른 행동의 예측과 실제 결과 차이의 절댓값 합, 그 결과 수(평균 = PredAbs / Outcomes).</summary>
        PredAbs, Outcomes,
        /// <summary>봇이 땅에 서 있지 않은 틱(공중·벽).</summary>
        BotAir,
        Ticks,
        Count,
    }

    /// <summary>
    /// 연습 봇 평가 도구(2026-12-07 재작성 평가). 지도·시드·상대 방식을 개발용과 검증용으로 나누고, 같은 조건에서 봇 종류·난이도·제거 실험을 비교한다.
    /// 개발용: 경기 맵 앞 7개, 시드 1~, 앞 다섯 방식. 검증용: 경기 맵 뒤 3개 + 만든 맵 4개, 시드 1000~, 뒤 네 방식(조정에 쓰지 않는다).
    /// </summary>
    public static class BotEvalHarness
    {
        const string Folder = "Assets/_Project/Data/Maps/Match";
        public const int DevMapCount = 7;
        public static readonly Style[] DevStyles = { Style.Lunger, Style.Stancer, Style.Catcher, Style.Grabber, Style.Kiter };
        public static readonly Style[] HeldOutStyles = { Style.Switcher, Style.Baiter, Style.Rusher, Style.Chaos };

        static SimConfig config;
        static List<ArenaDef> dev, heldOut;

        public static SimConfig Config => config ??= MainConfig();

        /// <summary>MatchRunner.PreviewConfig의 Main 갈래와 같은 조작·규칙.</summary>
        public static SimConfig MainConfig()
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

        static List<string> MatchPaths() =>
            AssetDatabase.FindAssets("t:MapDefinition", new[] { Folder }).Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p).ToList();

        static ArenaDef Load(string path) => TerrainDestruction.PrepareArena(AssetDatabase.LoadAssetAtPath<MapDefinition>(path).ToArena(), Config);

        /// <summary>개발용 맵(경기 맵 앞 7개). 맵 정의는 파괴 상태를 공유하므로 판마다 새로 만든다(Fresh).</summary>
        public static List<string> DevMaps() => MatchPaths().Take(DevMapCount).ToList();

        /// <summary>검증용 맵 이름: 경기 맵 뒤 3개 + 만든 맵 4개("gen:시드").</summary>
        public static List<string> HeldOutMaps()
        {
            var list = MatchPaths().Skip(DevMapCount).ToList();
            for (int i = 0; i < 4; i++) list.Add("gen:" + (9001 + i * 37));
            return list;
        }

        /// <summary>2026-12-06에 새로 들어온 맵 3개(경기 목록 밖, 봇 조정에 쓰지 않은 맵: 도달 측정용).</summary>
        public static List<string> NewMaps() => new List<string>
        {
            "Assets/_Project/Data/Maps/Map_Color_2.asset",
            "Assets/_Project/Data/Maps/Map_Color_3.asset",
            "Assets/_Project/Data/Maps/Map_Test_1.asset",
        };

        /// <summary>맵 이름(경로 또는 gen:시드)으로 새 맵 정의를 만든다.</summary>
        public static ArenaDef Fresh(string name) =>
            name.StartsWith("gen:", StringComparison.Ordinal) ? TerrainDestruction.PrepareArena(Generate(uint.Parse(name.Substring(4))), Config) : Load(name);

        /// <summary>
        /// 검증용 맵 만들기(32 × 18, 경계 맵): 바닥(구덩이 0~2개, 너비 2~4, 시작 자리 밖), 떠 있는 발판 2~4개(4~10칸), 바닥 기둥 0~2개.
        /// </summary>
        public static ArenaDef Generate(uint seed)
        {
            var rng = new SimRng(seed * 2654435761u + 17u);
            const int cols = 32, rows = 18;
            var g = new char[rows, cols];
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                    g[r, c] = r == 0 || r == rows - 1 || c == 0 || c == cols - 1 ? '#' : '.';
            for (int c = 1; c < cols - 1; c++) g[16, c] = '#';
            int pits = rng.Range(0, 3);
            for (int i = 0; i < pits; i++)
            {
                int width = rng.Range(2, 5), at = rng.Range(7, cols - 7 - width);
                for (int c = at; c < at + width; c++) g[16, c] = '.';
            }
            int platforms = rng.Range(2, 5);
            for (int i = 0; i < platforms; i++)
            {
                int length = rng.Range(4, 11), row = rng.Range(5, 13), at = rng.Range(2, cols - 2 - length);
                for (int c = at; c < at + length; c++) g[row, c] = '#';
            }
            int pillars = rng.Range(0, 3);
            for (int i = 0; i < pillars; i++)
            {
                int height = rng.Range(2, 4), at = rng.Range(8, cols - 9);
                for (int r = 15; r > 15 - height; r--) g[r, at] = '#';
            }
            for (int r = 13; r <= 15; r++)
            {
                g[r, 3] = g[r, 4] = g[r, 27] = g[r, 28] = '.';
            }
            g[16, 3] = g[16, 4] = g[16, 27] = g[16, 28] = '#';
            g[15, 3] = '1';
            g[15, 28] = '2';
            var sb = new StringBuilder();
            sb.Append("name: Gen").Append(seed).Append('\n').Append("boundary: true\n").Append(ArenaParser.Separator).Append('\n');
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++) sb.Append(g[r, c]);
                sb.Append('\n');
            }
            return ArenaParser.Parse(sb.ToString(), requireSymmetry: false);
        }

        /// <summary>새 봇 수치를 제거 실험에 맞춘다(상대 모델 Adapt, 결과 기억 Memory, 파편 Fragments).</summary>
        /// <summary>조정 실험용: 0 이상이면 새 봇의 상황 판단 무게를 이 값으로(set prior 명령).</summary>
        public static float PriorOverride = -1f;

        public static Func<BotProfile, Ablation, BotProfile> TuneNew = (p, off) =>
        {
            if ((off & Ablation.NoAdapt) != 0) p.Adapt = 0f;
            if ((off & Ablation.NoFragments) != 0) p.Fragments = 0f;
            if ((off & Ablation.NoMemory) != 0) p.Memory = 0f;
            if ((off & Ablation.NoSkills) != 0) p.SkillMask = 0;
            if (PriorOverride >= 0f) p.PriorWeight = PriorOverride;
            return p;
        };

        /// <summary>봇 하나와 그 통계 읽기(새 봇만 결과 통계를 낸다).</summary>
        public static IInputSource Make(Contestant c, Func<SimWorld> w, int fighter, uint seed, out PracticeBot asNew)
        {
            asNew = null;
            switch (c.Kind)
            {
                case BotKind.New:
                {
                    var b = new PracticeBot(w, fighter, seed) { Difficulty = c.Difficulty };
                    b.Reset();
                    b.Profile = TuneNew(b.Profile, c.Off);
                    b.UseSearch = (c.Off & Ablation.NoSearch) == 0;
                    asNew = b;
                    return b;
                }
                case BotKind.Legacy:
                {
                    var b = new LegacyPracticeBot(w, fighter, seed) { Difficulty = c.Difficulty };
                    b.Reset();
                    var p = b.Profile;
                    if ((c.Off & Ablation.NoAdapt) != 0) p.Adapt = 0f;
                    if ((c.Off & Ablation.NoFragments) != 0) p.Fragments = 0f;
                    b.Profile = p;
                    return b;
                }
                default:
                {
                    var b = new LegacyV1PracticeBot(w, fighter, seed) { Difficulty = c.Difficulty };
                    b.Reset();
                    var p = b.Profile;
                    if ((c.Off & Ablation.NoAdapt) != 0) p.Adapt = 0f;
                    if ((c.Off & Ablation.NoFragments) != 0) p.Fragments = 0f;
                    b.Profile = p;
                    return b;
                }
            }
        }

        /// <summary>제 조작으로 움직이는 상태(던져짐·붙잡힘·경직이 아님).</summary>
        public static bool SelfMoving(ActionState a) =>
            a == ActionState.Idle || a == ActionState.Run || a == ActionState.Airborne || a == ActionState.WallSlide || a == ActionState.Climb
            || a == ActionState.GripReady || a == ActionState.Grab || a == ActionState.Charge || a == ActionState.Lunge;

        /// <summary>
        /// 스크립트 상대(P1)와 봇(P2) 한 판. 준 피해는 봇이 만든 것만(상대가 스스로 경계에 닿은 피해 뺌), 받은 피해는 전부(스스로 떨어진 것은 SelfFall에도).
        /// pollMs가 있으면 봇 Poll 시간(ms)을 모은다.
        /// </summary>
        public static double[] RunStyle(string map, Contestant bot, Style style, int ticks, uint seed, List<double> pollMs = null, IInputSource reuse = null)
        {
            var m = new double[(int)M.Count];
            var arena = Fresh(map);
            SimWorld world = null;
            PracticeBot nb = reuse as PracticeBot;
            var b = reuse ?? Make(bot, () => world, 1, 41u + seed, out nb);
            var stats0 = nb != null ? nb.Stats : default;
            var opp = new ScriptedOpponent(() => world, 0, style, seed);
            world = TestWorlds.Create(MatchPhase.Fighting, seed, Config, arena);
            if (reuse is PracticeBot pb) pb.Reset();
            int h0 = world.State.Fighter0.Health, h1 = world.State.Fighter1.Health;
            int throwUntil = -1;
            int segment = ScriptedOpponent.SwitchTicks;
            bool segmented = style == Style.Switcher;
            var sw = pollMs != null ? new Stopwatch() : null;
            for (int t = 0; t < ticks; t++)
            {
                int third = t * 3 / ticks;
                var oppAct = world.State.Fighter0.Action;
                var botAct = world.State.Fighter1.Action;
                if (!world.State.Fighter1.Grounded) m[(int)M.BotAir]++;
                int tick = world.State.Tick;
                var p1 = opp.Poll(tick);
                sw?.Restart();
                var p2 = b.Poll(tick);
                if (sw != null)
                {
                    sw.Stop();
                    pollMs.Add(sw.Elapsed.TotalMilliseconds);
                }
                world.Step(p1, p2);
                bool oppSelf = false, botSelf = false;
                for (int i = 0; i < world.Events.Count; i++)
                {
                    var e = world.Events[i];
                    switch (e.Type)
                    {
                        case SimEventType.LungeStart:
                            m[(int)(e.Fighter == 1 ? M.BotLunge : M.OppLunge)]++;
                            break;
                        case SimEventType.Hit:
                            if (e.Fighter == 0 && botAct == ActionState.Lunge) m[(int)M.BotLungeHit]++;
                            if (e.Fighter == 1 && oppAct == ActionState.Lunge) m[(int)M.OppLungeHitBot]++;
                            break;
                        case SimEventType.Grab:
                            if (e.Fighter == 1 && botAct == ActionState.Lunge) m[(int)M.BotCaught]++;
                            else if (e.Fighter == 0 && oppAct == ActionState.Lunge) m[(int)M.BotCatch]++;
                            else if (e.Fighter == 0) m[(int)M.BotGrab]++;
                            break;
                        case SimEventType.Throw:
                            if (e.Fighter == 0)
                            {
                                m[(int)M.BotThrow]++;
                                throwUntil = t + 90;
                            }
                            break;
                        case SimEventType.RoundEnd:
                            if (e.Fighter == 1) m[(int)M.RoundsWon]++;
                            else if (e.Fighter == 0) m[(int)M.RoundsLost]++;
                            break;
                        case SimEventType.FragmentThrow:
                            if (e.Fighter == 1) m[(int)M.FragThrow]++;
                            break;
                        case SimEventType.FragmentHit:
                            if (e.Fighter == 0) m[(int)M.FragHit]++;
                            else if (e.Fighter == 1) m[(int)M.FragTaken]++;
                            break;
                        case SimEventType.BoundaryHit:
                            if (e.Fighter == 0 && SelfMoving(oppAct)) oppSelf = true;
                            if (e.Fighter == 1 && SelfMoving(botAct)) botSelf = true;
                            break;
                    }
                }
                ref readonly var s = ref world.State;
                double segSign = 0;
                if (segmented && t >= segment)
                    segSign = (t % segment) < segment / 2 ? -1 : 1;
                if (s.Fighter0.Health < h0)
                {
                    int d = h0 - s.Fighter0.Health;
                    if (oppSelf) m[(int)M.OppSelfFall] += d;
                    else
                    {
                        m[(int)M.Dealt] += d;
                        m[(int)M.Dealt1 + third] += d;
                        if (throwUntil >= t) m[(int)M.ThrowDmg] += d;
                        if (segSign < 0) m[(int)M.SegNetEarly] += d;
                        else if (segSign > 0) m[(int)M.SegNetLate] += d;
                    }
                }
                if (s.Fighter1.Health < h1)
                {
                    int d = h1 - s.Fighter1.Health;
                    m[(int)M.Taken] += d;
                    m[(int)M.Taken1 + third] += d;
                    if (botSelf) m[(int)M.SelfFall] += d;
                    if (segSign < 0) m[(int)M.SegNetEarly] -= d;
                    else if (segSign > 0) m[(int)M.SegNetLate] -= d;
                }
                h0 = s.Fighter0.Health;
                h1 = s.Fighter1.Health;
            }
            m[(int)M.Net] = m[(int)M.Dealt] - m[(int)M.Taken];
            if (nb != null)
            {
                m[(int)M.PredAbs] = nb.Stats.PredictionError - stats0.PredictionError;
                m[(int)M.Outcomes] = nb.Stats.Outcomes - stats0.Outcomes;
            }
            m[(int)M.Ticks] = ticks;
            return m;
        }

        public struct H2H
        {
            public int Games, WinsA, WinsB, MatchesA, MatchesB, DamageA, DamageB, SelfA, SelfB;
            public int Decided => WinsA + WinsB;
            public double RateA => Decided == 0 ? .5 : (double)WinsA / Decided;

            /// <summary>A가 이긴 비율의 윌슨 95% 신뢰 구간.</summary>
            public (double lo, double hi) Wilson()
            {
                double n = Decided;
                if (n == 0) return (0, 1);
                double p = WinsA / n, z = 1.96, d = 1 + z * z / n;
                double c = (p + z * z / (2 * n)) / d, h = z * Math.Sqrt(p * (1 - p) / n + z * z / (4 * n * n)) / d;
                return (c - h, c + h);
            }

            public override string ToString()
            {
                var (lo, hi) = Wilson();
                return $"games {Games}: rounds A:B {WinsA}:{WinsB} (A {RateA:P1}, 95% CI {lo:P1}~{hi:P1}), matches {MatchesA}:{MatchesB}, damage dealt {DamageA}:{DamageB}, self boundary {SelfA}:{SelfB}";
            }
        }

        /// <summary>A 대 B 경기(맵마다 자리를 바꿔 두 번, Countdown부터 경기가 끝나거나 ticks까지).</summary>
        public static H2H HeadToHead(Contestant a, Contestant b, IList<string> maps, uint seedBase, int groups, int ticks)
        {
            var r = new H2H();
            for (int g = 0; g < groups; g++)
                for (int i = 0; i < maps.Count; i++)
                    for (int side = 0; side < 2; side++)
                    {
                        uint seed = seedBase + (uint)(i + 100 * g);
                        SimWorld world = null;
                        int aSlot = side;
                        var p0 = Make(aSlot == 0 ? a : b, () => world, 0, 300u + seed * 17u, out _);
                        var p1 = Make(aSlot == 1 ? a : b, () => world, 1, 700u + seed * 31u, out _);
                        world = TestWorlds.Create(MatchPhase.Countdown, seed, Config, Fresh(maps[i]));
                        int h0 = world.State.Fighter0.Health, h1 = world.State.Fighter1.Health;
                        r.Games++;
                        for (int t = 0; t < ticks; t++)
                        {
                            var act0 = world.State.Fighter0.Action;
                            var act1 = world.State.Fighter1.Action;
                            int tick = world.State.Tick;
                            world.Step(p0.Poll(tick), p1.Poll(tick));
                            bool self0 = false, self1 = false, ended = false;
                            for (int k = 0; k < world.Events.Count; k++)
                            {
                                var e = world.Events[k];
                                if (e.Type == SimEventType.RoundEnd && e.Fighter >= 0 && e.Fighter < 2) { if (e.Fighter == aSlot) r.WinsA++; else r.WinsB++; }
                                if (e.Type == SimEventType.MatchEnd && e.Fighter >= 0 && e.Fighter < 2) { if (e.Fighter == aSlot) r.MatchesA++; else r.MatchesB++; ended = true; }
                                if (e.Type == SimEventType.BoundaryHit && e.Fighter == 0 && SelfMoving(act0)) self0 = true;
                                if (e.Type == SimEventType.BoundaryHit && e.Fighter == 1 && SelfMoving(act1)) self1 = true;
                            }
                            ref readonly var s = ref world.State;
                            int d0 = Math.Max(0, h0 - s.Fighter0.Health), d1 = Math.Max(0, h1 - s.Fighter1.Health);
                            if (d0 > 0) { if (self0) { if (aSlot == 0) r.SelfA += d0; else r.SelfB += d0; } else if (aSlot == 0) r.DamageB += d0; else r.DamageA += d0; }
                            if (d1 > 0) { if (self1) { if (aSlot == 1) r.SelfA += d1; else r.SelfB += d1; } else if (aSlot == 1) r.DamageB += d1; else r.DamageA += d1; }
                            h0 = s.Fighter0.Health;
                            h1 = s.Fighter1.Health;
                            if (ended) break;
                        }
                    }
            return r;
        }

        /// <summary>여러 판의 합(맵·시드 묶음별 합을 따로 받아 평균·표준편차를 낸다).</summary>
        public sealed class Sum
        {
            public readonly List<double[]> Groups = new List<double[]>();

            public void Add(int group, double[] m)
            {
                while (Groups.Count <= group) Groups.Add(new double[(int)M.Count]);
                for (int i = 0; i < m.Length; i++) Groups[group][i] += m[i];
            }

            public double Total(M k) => Groups.Sum(g => g[(int)k]);

            /// <summary>30초(1800틱)당 값.</summary>
            public double Per30(M k) => Total(M.Ticks) <= 0 ? 0 : Total(k) * 1800.0 / Total(M.Ticks);

            /// <summary>묶음별 30초당 값의 표준편차.</summary>
            public double Sd30(M k)
            {
                var v = Groups.Select(g => g[(int)M.Ticks] <= 0 ? 0 : g[(int)k] * 1800.0 / g[(int)M.Ticks]).ToList();
                if (v.Count < 2) return 0;
                double mean = v.Average();
                return Math.Sqrt(v.Sum(x => (x - mean) * (x - mean)) / (v.Count - 1));
            }

            /// <summary>묶음별 30초당 값.</summary>
            public double[] Per30Groups(M k) => Groups.Select(g => g[(int)M.Ticks] <= 0 ? 0 : g[(int)k] * 1800.0 / g[(int)M.Ticks]).ToArray();
        }

        public static readonly M[] ReportKeys =
        {
            M.Net, M.Dealt, M.Taken, M.SelfFall, M.Dealt1, M.Dealt3, M.Taken1, M.Taken3, M.BotLunge, M.BotLungeHit, M.BotCaught, M.BotGrab, M.BotCatch,
            M.BotThrow, M.ThrowDmg, M.FragThrow, M.FragHit, M.FragTaken, M.OppLunge, M.OppLungeHitBot, M.RoundsWon, M.RoundsLost, M.SegNetEarly, M.SegNetLate,
            M.PredAbs, M.Outcomes, M.BotAir,
        };

        public static string Row(string label, Sum s)
        {
            var sb = new StringBuilder(label);
            foreach (var k in ReportKeys)
                sb.Append($" {k}={s.Per30(k):0.##}[{s.Sd30(k):0.##}]");
            return sb.ToString();
        }

        /// <summary>방식 하나를 맵 × 시드 묶음으로 돌린다. 묶음 g의 시드는 seedBase + 맵 번호 + 100g.</summary>
        public static Sum Styles(Contestant bot, Style style, IList<string> maps, uint seedBase, int groups, int ticks, List<double> pollMs = null)
        {
            var sum = new Sum();
            for (int g = 0; g < groups; g++)
                for (int i = 0; i < maps.Count; i++)
                    sum.Add(g, RunStyle(maps[i], bot, style, ticks, seedBase + (uint)(i + 100 * g), pollMs));
            return sum;
        }

        public static string Percentiles(List<double> ms)
        {
            if (ms.Count == 0) return "no polls";
            var v = ms.OrderBy(x => x).ToArray();
            double P(double q) => v[Math.Min(v.Length - 1, (int)(q * v.Length))];
            return $"polls {v.Length}: mean {v.Average() * 1000:0} us, p50 {P(.5) * 1000:0} us, p99 {P(.99):0.000} ms, p99.9 {P(.999):0.000} ms, max {v[v.Length - 1]:0.000} ms, >1ms {100.0 * v.Count(x => x > 1) / v.Length:0.00}%, >2ms {100.0 * v.Count(x => x > 2) / v.Length:0.000}%";
        }

        public static void Write(string file, string text)
        {
            System.IO.File.WriteAllText(System.IO.Path.Combine(UnityEngine.Application.temporaryCachePath, file), text);
            NUnit.Framework.TestContext.WriteLine(text);
        }
    }
}
