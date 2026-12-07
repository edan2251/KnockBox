using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Knockbox.Game;
using NUnit.Framework;

namespace Knockbox.Tests.EditMode.BotEval
{
    /// <summary>
    /// 봇 평가 실행기(검사가 아니라 숫자를 뽑는 도구, Explicit). temporaryCachePath의 bot_eval_cmd.txt 명령을 줄마다 실행해
    /// bot_eval_out.txt에 차례로 덧붙이고 끝에 DONE을 쓴다. 명령:
    ///   styles 종류 난이도 제거 dev|held 묶음 틱 [방식,...]
    ///   pair 종류 난이도 제거A 제거B dev|held 묶음 틱 [방식,...]   (같은 시드에서 A와 B의 차이, 묶음별 부호)
    ///   h2h 종류A 난이도A 제거A 종류B 난이도B 제거B dev|held 묶음 틱
    ///   cost 종류 난이도 dev|held 틱   (봇 Poll 시간 분포, Chaos·Kiter 상대)
    /// 종류: New·Legacy·LegacyV1, 난이도: Easy·Normal·Hard, 제거: None 또는 NoAdapt+NoMemory 같은 조합.
    /// </summary>
    [Explicit("평가 실행기")]
    public class BotEvalMeasure
    {
        static string Cache => UnityEngine.Application.temporaryCachePath;

        [Test]
        public void Run_Commands()
        {
            string cmdPath = Path.Combine(Cache, "bot_eval_cmd.txt");
            string outPath = Path.Combine(Cache, "bot_eval_out.txt");
            File.WriteAllText(outPath, "");
            BotEvalHarness.PriorOverride = -1f;
            foreach (var raw in File.ReadAllLines(cmdPath))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                var watch = System.Diagnostics.Stopwatch.StartNew();
                string result;
                try { result = Execute(line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)); }
                catch (Exception e) { result = "ERROR " + e; }
                File.AppendAllText(outPath, $"> {line}  ({watch.Elapsed.TotalSeconds:0}s)\n{result}\n");
            }
            File.AppendAllText(outPath, "DONE\n");
        }

        static Ablation Abl(string s) =>
            s == "None" ? Ablation.None : s.Split('+').Aggregate(Ablation.None, (a, x) => a | (Ablation)Enum.Parse(typeof(Ablation), x));

        static Contestant C(string kind, string difficulty, string off) =>
            new Contestant((BotKind)Enum.Parse(typeof(BotKind), kind), (BotDifficulty)Enum.Parse(typeof(BotDifficulty), difficulty), Abl(off));

        static (IList<string> maps, uint seed, Style[] styles) Set(string which) =>
            which == "dev" ? (BotEvalHarness.DevMaps(), 1u, BotEvalHarness.DevStyles) : (BotEvalHarness.HeldOutMaps(), 1000u, BotEvalHarness.HeldOutStyles);

        static Style[] StylesArg(string[] a, int index, Style[] fallback) =>
            a.Length > index ? a[index].Split(',').Select(x => (Style)Enum.Parse(typeof(Style), x)).ToArray() : fallback;

        static string Execute(string[] a)
        {
            var sb = new StringBuilder();
            switch (a[0])
            {
                case "styles":
                {
                    var bot = C(a[1], a[2], a[3]);
                    var (maps, seed, styles) = Set(a[4]);
                    int groups = int.Parse(a[5]), ticks = int.Parse(a[6]);
                    foreach (var style in StylesArg(a, 7, styles))
                        sb.AppendLine(BotEvalHarness.Row($"{style,-8} {bot} |", BotEvalHarness.Styles(bot, style, maps, seed, groups, ticks)));
                    break;
                }
                case "pair":
                {
                    var on = C(a[1], a[2], a[3]);
                    var off = C(a[1], a[2], a[4]);
                    var (maps, seed, styles) = Set(a[5]);
                    int groups = int.Parse(a[6]), ticks = int.Parse(a[7]);
                    foreach (var style in StylesArg(a, 8, styles))
                    {
                        var sOn = BotEvalHarness.Styles(on, style, maps, seed, groups, ticks);
                        var sOff = BotEvalHarness.Styles(off, style, maps, seed, groups, ticks);
                        sb.AppendLine(BotEvalHarness.Row($"{style,-8} {on} |", sOn));
                        sb.AppendLine(BotEvalHarness.Row($"{style,-8} {off} |", sOff));
                        foreach (var k in new[] { M.Net, M.Dealt, M.Taken, M.Dealt3, M.Taken3 })
                        {
                            var x = sOn.Per30Groups(k);
                            var y = sOff.Per30Groups(k);
                            var d = x.Zip(y, (p, q) => p - q).ToArray();
                            sb.AppendLine($"    {style} {k}: A-B {d.Average():0.##} per group [{string.Join(", ", d.Select(v => v.ToString("0.#")))}]");
                        }
                    }
                    break;
                }
                case "h2h":
                {
                    var x = C(a[1], a[2], a[3]);
                    var y = C(a[4], a[5], a[6]);
                    var (maps, seed, _) = Set(a[7]);
                    var r = BotEvalHarness.HeadToHead(x, y, maps, seed, int.Parse(a[8]), int.Parse(a[9]));
                    sb.AppendLine($"{x} vs {y} ({a[7]}): {r}");
                    break;
                }
                case "cost":
                {
                    var bot = C(a[1], a[2], "None");
                    var (maps, seed, _) = Set(a[3]);
                    int ticks = int.Parse(a[4]);
                    var ms = new List<double>();
                    foreach (var style in new[] { Style.Chaos, Style.Kiter })
                        BotEvalHarness.Styles(bot, style, maps, seed, 1, ticks, ms);
                    sb.AppendLine($"{bot} {BotEvalHarness.Percentiles(ms)}");
                    break;
                }
                case "simcost":
                {
                    // 맵마다 시뮬레이션 한 틱 비용(무작위 입력)과 맵 특징.
                    foreach (var name in BotEvalHarness.DevMaps().Concat(BotEvalHarness.HeldOutMaps()))
                    {
                        var arena = BotEvalHarness.Fresh(name);
                        TestWorlds.RandomInputs(7u, 1200, out var r1, out var r2);
                        var w = TestWorlds.Create(Knockbox.Simulation.MatchPhase.Fighting, 3u, BotEvalHarness.Config, arena);
                        for (int t = 0; t < 200; t++) w.Step(r1[t], r2[t]);
                        var sw = new System.Diagnostics.Stopwatch();
                        double awake = 0;
                        int sleepAt = BotEvalHarness.Config.Combat.Props.SleepTicks;
                        for (int t = 200; t < 1200; t++)
                        {
                            for (int k = 0; k < w.State.Props.Count; k++)
                                if (Knockbox.Simulation.PropState.At(w.State.Props, k).SleepTicks < sleepAt) awake++;
                            sw.Start();
                            w.Step(r1[t], r2[t]);
                            sw.Stop();
                        }
                        sb.AppendLine($"{arena.Name,-14} {sw.Elapsed.TotalMilliseconds:0.0} us/tick, awake {awake / 1000:0.0}, boxes {arena.BoxCount}, props {arena.PropCount}, dynamic {arena.DynamicPropCount}, ropes {arena.GraphRopeCount}, graph {arena.HasPropGraph}, connectors {arena.HasRopeConnectors}");
                    }
                    break;
                }
                case "spikes":
                {
                    // 가장 느린 Poll 30개와 그 틱에 돌린 사본 틱·던지기/파편 앞 수 읽기·묶음 수.
                    var bot = C(a[1], a[2], "None");
                    var (maps, seed, _) = Set(a[3]);
                    int ticks = int.Parse(a[4]);
                    var rows = new List<(double ms, string what)>();
                    var sw = new System.Diagnostics.Stopwatch();
                    for (int i = 0; i < maps.Count; i++)
                    {
                        Knockbox.Simulation.SimWorld world = null;
                        var src = BotEvalHarness.Make(bot, () => world, 1, 41u + (uint)i, out var nb);
                        var opp = new ScriptedOpponent(() => world, 0, Style.Chaos, seed + (uint)i);
                        world = TestWorlds.Create(Knockbox.Simulation.MatchPhase.Fighting, seed + (uint)i, BotEvalHarness.Config, BotEvalHarness.Fresh(maps[i]));
                        for (int t = 0; t < ticks; t++)
                        {
                            int tick = world.State.Tick;
                            var p1 = opp.Poll(tick);
                            var before = nb.Stats;
                            long alloc0 = GC.GetAllocatedBytesForCurrentThread();
                            int gc0 = GC.CollectionCount(0);
                            sw.Restart();
                            var p2 = src.Poll(tick);
                            sw.Stop();
                            long alloc = GC.GetAllocatedBytesForCurrentThread() - alloc0;
                            int gcs = GC.CollectionCount(0) - gc0;
                            var after = nb.Stats;
                            rows.Add((sw.Elapsed.TotalMilliseconds, $"map {i} t{t}: roll {after.RolloutTicks - before.RolloutTicks} look {after.Lookaheads - before.Lookaheads} shot {after.ShotLooks - before.ShotLooks} batch {after.Batches - before.Batches} act {world.State.Fighter1.Action} | alloc {alloc / 1024}KB gc {gcs}"));
                            world.Step(p1, p2);
                        }
                    }
                    foreach (var r in rows.OrderByDescending(r => r.ms).Take(30))
                        sb.AppendLine($"{r.ms:0.000} ms {r.what}");
                    break;
                }
                case "set":
                    if (a[1] == "prior") BotEvalHarness.PriorOverride = float.Parse(a[2], System.Globalization.CultureInfo.InvariantCulture);
                    sb.AppendLine($"prior override {BotEvalHarness.PriorOverride}");
                    break;
                case "permap":
                {
                    // permap 종류,종류 난이도 방식 dev|held 묶음 틱: 맵마다 순피해(30초당) 비교.
                    var kinds = a[1].Split(',');
                    var style = (Style)Enum.Parse(typeof(Style), a[3]);
                    var (maps, seed, _) = Set(a[4]);
                    int groups = int.Parse(a[5]), ticks = int.Parse(a[6]);
                    for (int i = 0; i < maps.Count; i++)
                    {
                        var line = new StringBuilder($"{style} map {i,-2}");
                        foreach (var k in kinds)
                        {
                            var c = C(k, a[2], "None");
                            double net = 0, t = 0;
                            for (int g = 0; g < groups; g++)
                            {
                                var m = BotEvalHarness.RunStyle(maps[i], c, style, ticks, seed + (uint)(i + 100 * g));
                                net += m[(int)M.Net];
                                t += m[(int)M.Ticks];
                            }
                            line.Append($" {k}={net * 1800 / t:0.0}");
                        }
                        sb.AppendLine(line.ToString());
                    }
                    break;
                }
                case "trace":
                {
                    // trace 난이도 방식 맵번호 틱: 판단 기록과 실제 사건(박치기·맞음·잡기)을 시간순으로.
                    var bot = C("New", a[1], "None");
                    int mi = int.Parse(a[3]), ticks = int.Parse(a[4]);
                    var maps = BotEvalHarness.DevMaps();
                    Knockbox.Simulation.SimWorld world = null;
                    BotEvalHarness.Make(bot, () => world, 1, 41u + (uint)mi, out var nb);
                    IInputSource opp = a[2] == "Legacy"
                        ? BotEvalHarness.Make(C("Legacy", a[1], "None"), () => world, 0, 7u + (uint)mi, out _)
                        : new ScriptedOpponent(() => world, 0, (Style)Enum.Parse(typeof(Style), a[2]), 1u + (uint)mi);
                    world = TestWorlds.Create(Knockbox.Simulation.MatchPhase.Fighting, 1u + (uint)mi, BotEvalHarness.Config, BotEvalHarness.Fresh(maps[mi]));
                    nb.Trace = line => sb.AppendLine("  " + line);
                    for (int t = 0; t < ticks; t++)
                    {
                        int tick = world.State.Tick;
                        var p1 = opp.Poll(tick);
                        var p2 = nb.Poll(tick);
                        var a0 = world.State.GetFighter(0).Action;
                        var a1 = world.State.GetFighter(1).Action;
                        world.Step(p1, p2);
                        var b0 = world.State.GetFighter(0).Action;
                        var b1 = world.State.GetFighter(1).Action;
                        if (t % 60 == 0)
                        {
                            var f0 = world.State.GetFighter(0);
                            var f1 = world.State.GetFighter(1);
                            sb.AppendLine($"t{tick} POS opp ({f0.Position.X:0.0},{f0.Position.Y:0.0}) {f0.Action} bot ({f1.Position.X:0.0},{f1.Position.Y:0.0}) {f1.Action} wall {f1.WallSide} navTicks {nb.Stats.NavTicks} batches {nb.Stats.Batches} {nb.DebugState}");
                        }
                        if (a0 != b0) sb.AppendLine($"t{tick} OPP {a0}->{b0}");
                        if (a1 != b1) sb.AppendLine($"t{tick} BOT {a1}->{b1}");
                        var ev = world.Events;
                        for (int i = 0; i < ev.Count; i++)
                            if (ev[i].Type != Knockbox.Simulation.SimEventType.Land && ev[i].Type != Knockbox.Simulation.SimEventType.Jump && ev[i].Type != Knockbox.Simulation.SimEventType.PropHit)
                                sb.AppendLine($"t{tick} EV {ev[i].Type} f{ev[i].Fighter}");
                    }
                    break;
                }
                case "calib":
                {
                    // 실제 월드 한 틱 시간과 특징(상자 수, 연결 그래프, 깨어 있는 물체, 파편 상태별 수, 두 사람 거리)을 CSV로(사본 비용 모형 맞추기).
                    var bot = C(a[1], a[2], "None");
                    int ticks = int.Parse(a[3]);
                    var maps = BotEvalHarness.DevMaps().Concat(BotEvalHarness.HeldOutMaps()).ToList();
                    var csv = new StringBuilder("map,us,boxes,graph,awake,loose,flying,held,dist,cells" + "\n");
                    var sw = new System.Diagnostics.Stopwatch();
                    int sleepAt = BotEvalHarness.Config.Combat.Props.SleepTicks;
                    for (int rep = 0; rep < 2; rep++)
                    for (int i = 0; i < maps.Count; i++)
                    {
                        Knockbox.Simulation.SimWorld world = null;
                        var src = BotEvalHarness.Make(bot, () => world, 1, 41u + (uint)i, out var nb);
                        var opp = new ScriptedOpponent(() => world, 0, rep == 0 ? Style.Chaos : Style.Lunger, 7u + (uint)i);
                        var arena = BotEvalHarness.Fresh(maps[i]);
                        world = TestWorlds.Create(Knockbox.Simulation.MatchPhase.Fighting, 7u + (uint)i, BotEvalHarness.Config, arena);
                        for (int t = 0; t < ticks; t++)
                        {
                            int tick = world.State.Tick;
                            var p1 = opp.Poll(tick);
                            var p2 = src.Poll(tick);
                            ref readonly var st = ref world.State;
                            int awake = 0, loose = 0, flying = 0, held = 0;
                            for (int k = 0; k < st.Props.Count; k++)
                                if (Knockbox.Simulation.PropState.At(st.Props, k).SleepTicks < sleepAt) awake++;
                            for (int f = 0; f < Knockbox.Simulation.TerrainState.FragmentCapacity; f++)
                            {
                                var fr = st.Terrain.GetFragment(f);
                                if (fr.Mode == Knockbox.Simulation.FragmentMode.Loose) loose++;
                                else if (fr.Mode == Knockbox.Simulation.FragmentMode.Flying || fr.Mode == Knockbox.Simulation.FragmentMode.Shot) flying++;
                                else if (fr.Mode != Knockbox.Simulation.FragmentMode.None) held++;
                            }
                            float d = Knockbox.Simulation.SimMath.Length(st.GetFighter(0).Position - st.GetFighter(1).Position);
                            sw.Restart();
                            world.Step(p1, p2);
                            sw.Stop();
                            if (rep == 1 || t > 120)
                                csv.Append($"{i},{sw.Elapsed.TotalMilliseconds * 1000:0.0},{arena.BoxCount},{(arena.HasPropGraph ? 1 : 0)},{awake},{loose},{flying},{held},{d:0.0},{(arena.HasCells ? 1 : 0)}" + "\n");
                        }
                    }
                    File.WriteAllText(Path.Combine(Cache, "bot_eval_calib.csv"), csv.ToString());
                    sb.AppendLine("calib written");
                    break;
                }
                default:
                    sb.AppendLine("unknown command " + a[0]);
                    break;
            }
            return sb.ToString();
        }
    }
}
