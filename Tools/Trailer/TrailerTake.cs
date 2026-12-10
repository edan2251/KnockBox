using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Knockbox.Game;
using Knockbox.Game.Online;
using Knockbox.Game.UI;
using Knockbox.Simulation;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Knockbox.Trailer
{
    // Compiled only into the dedicated capture player, outside the shipped assemblies.
    public sealed class TrailerTake : MonoBehaviour
    {
        [Serializable]
        public sealed class Shot
        {
            public string map, output, p1 = "practice", p2 = "practice", replay, captureName;
            public int seed = 1, frames = 900, stride = 1, width = 1920, height = 1080;
            public int[] cards1, cards2;
            public float[] spawn, fixedView;
            public float lens = 5f;
            public bool hud, tour, storeTour, matchPoint, ceremony, storyPoint, rehearsePodium;
            public int captureFrom, preferredCard, holdAfterLand, scoutSeeds;
        }

        Shot shot;
        MatchRunner runner;
        MatchPresenter presenter;
        StreamWriter events, inputs, sounds, phases;
        RenderTexture target;
        Texture2D pixels;
        Camera cameraToRecord;
        UniversalRenderPipeline.SingleCameraRequest request;
        int frame = -1;
        Vector2 focus;
        float size;
        static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        public static void Boot()
        {
            string[] args = Environment.GetCommandLineArgs();
            int at = Array.IndexOf(args, "-knockbox-take");
            if (at < 0 || at + 1 >= args.Length) return;
            var host = new GameObject("Trailer_Capture");
            var take = host.AddComponent<TrailerTake>();
            try
            {
                take.shot = JsonUtility.FromJson<Shot>(File.ReadAllText(args[at + 1]));
                Application.runInBackground = true;
                Time.captureFramerate = 60;
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = -1;
                host.hideFlags = HideFlags.DontSave;
            }
            catch (Exception e) { take.Fail(e); }
        }

        IEnumerator Start()
        {
            if (shot == null) yield break;
            // Main builds its authored presenter and in-game UI in Awake/Start.
            yield return null;
            if (!string.IsNullOrEmpty(shot.captureName))
            {
                var ui = FindFirstObjectByType<FrontendController>();
                var field = typeof(FrontendController).GetField("settings", BindingFlags.NonPublic | BindingFlags.Instance);
                if (ui != null && field?.GetValue(ui) is GameSettings settings)
                {
                    settings.Nickname = shot.captureName;
                    settings.Language = Localization.Korean;
                    ui.View.Nickname = shot.captureName;
                    Localization.SetLanguage(settings.Language);
                    ui.View.ApplyLanguage();
                }
            }
            if (shot.tour) { yield return Tour(); yield break; }
            if (shot.ceremony)
            {
                var main = FindFirstObjectByType<MatchRunner>();
                for (int i = 0; i < 330; i++) yield return null;
                main.GetComponent<OnlineLobby>().StartPractice();
                for (int i = 0; i < 120; i++) yield return null;
            }
            try { Begin(); }
            catch (Exception e) { Fail(e); yield break; }
            if (shot.scoutSeeds > 0 || shot.rehearsePodium)
            {
                try
                {
                    if (shot.rehearsePodium)
                    {
                        var c=runner.World.Config;
                        TrailerDirection.Rehearse(runner,runner.PrepareMatchArenas(c),shot.frames,shot.output);
                        File.WriteAllText(Path.Combine(shot.output,"complete.txt"),"rehearsed");
                        Application.Quit(0);
                    }
                    else Survey();
                }
                catch (Exception e) { Fail(e); }
                yield break;
            }
            var end = new WaitForEndOfFrame();
            for (frame = 0; frame < shot.frames; frame++)
            {
                try
                {
                    if (!runner.StepOnce()) throw new InvalidOperationException("Local input tick did not advance");
                    RecordTick();
                    SetLens();
                }
                catch (Exception e) { Fail(e); yield break; }
                yield return end;
                try { if (CaptureThisFrame()) SaveFrame(); }
                catch (Exception e) { Fail(e); yield break; }
                // One authoritative tick, one pass through Main's actual LateUpdate, one capture.
                yield return null;
            }
            presenter.SfxPlayer.Played -= Sound;
            events.Dispose(); inputs.Dispose(); sounds.Dispose(); phases?.Dispose();
            File.WriteAllText(Path.Combine(shot.output, "complete.txt"), frame.ToString(IC));
            Application.Quit(0);
        }

        bool CaptureThisFrame() => frame >= shot.captureFrom && (frame - shot.captureFrom) % shot.stride == 0;

        // Inspect the real frontend on its own run. The podium here uses the ordinary surrender command.
        IEnumerator Tour()
        {
            runner = FindFirstObjectByType<MatchRunner>();
            var lobby = runner.GetComponent<OnlineLobby>();
            var ui = runner.GetComponent<FrontendController>();
            int practiceAt = shot.storeTour ? 560 : 330;
            int readyAt = shot.storeTour ? 1500 : 365;
            IInputSource practiceInput = null;
            uint practiceSeed = 0;
            if (shot.storeTour)
            {
                Screen.SetResolution(shot.width, shot.height, FullScreenMode.Windowed);
                runner.RandomizeSeed = false;
                runner.Seed = (uint)shot.seed;
            }
            var end = new WaitForEndOfFrame();
            Directory.CreateDirectory(Path.Combine(shot.output, "frames"));
            using (var phases = Open("phases.csv", "frame,tick,phase,phaseTick,picker,selectedAt,offer0,offer1,offer2"))
            using (var store = shot.storeTour ? Open("store.csv", "frame,screen,map,captureSeed,practiceSeed,phase,ready,bot,page,walk,jump,doubleJump,climb,action1,action2,sets1,sets2") : null)
            {
                bool ready = false, surrendered = false;
                for (frame = 0; frame < shot.frames; frame++)
                {
                    if (shot.storeTour && frame == 365) ui.View.SetMenuPage(true);
                    if (frame == practiceAt)
                    {
                        if (shot.storeTour)
                            runner.ArenaName = runner.MapCatalog.Maps.First(m => m.name == shot.map || m.Id == shot.map).MatchName;
                        lobby.StartPractice();
                        // The game creates a separate, clock-seeded local practice world.
                        // Read it before its first step, without replacing its state or touching player preferences.
                        if (shot.storeTour) practiceSeed = runner.World.State.Rng.State;
                    }
                    if (frame > practiceAt && runner.World != null)
                    {
                        runner.Running = false;
                        if (shot.storeTour && frame == 775)
                        {
                            practiceInput = runner.Player1Input;
                            var start = runner.World.State.Tick;
                            var moves = new InputFrame[start + 90];
                            for (int i = 0; i < 88; i++)
                                moves[start + i] = new InputFrame(i < 54 ? 1 : 0, 0,
                                    i == 55 || i == 66 ? InputButtons.Jump : InputButtons.None, AimDirections.Encode(0));
                            runner.Player1Input = new FrameArrayInputSource(moves);
                            ui.Practice.SetBot(true);
                            if (ui.View.PracticeChecklistCollapsed) ui.View.TogglePracticeChecklist();
                        }
                        if (shot.storeTour && frame == 865)
                            runner.Player1Input = new PracticeBot(() => runner.World, 0, (uint)shot.seed + 17);
                        if (shot.storeTour && frame == readyAt - 1)
                        {
                            runner.Player1Input = practiceInput;
                            ui.Practice.SetBot(false);
                        }
                        if (!ready && runner.World.InPractice && frame > readyAt) ready = runner.ToggleReady(0);
                        var m = runner.World.State.Match;
                        if (m.InOpening && m.PhaseTick > 150 && m.PickedAt < 0)
                        {
                            int selected = 0;
                            for (int i = 0; i < m.OptionCount; i++)
                                if (PickOption.AugmentOf(m.GetOption(i)) == shot.preferredCard) selected = i;
                            runner.RequestCardSelection(m.Picker, selected);
                        }
                        if (!surrendered && m.Phase == MatchPhase.Fighting && m.PhaseTick > 20)
                            surrendered = runner.RequestMatchCommand(MatchCommand.Surrender);
                        runner.StepOnce();
                    }
                    yield return end;
                    if (CaptureThisFrame())
                    {
                        SaveScreen();
                        if (store != null)
                        {
                            var w = runner.World;
                            var check = ui.Practice.Checklist;
                            store.WriteLine(string.Join(",", frame, ui.View.Screen, w?.Arena.Name, runner.Seed, practiceSeed,
                                w?.State.Match.Phase, ready, ui.Practice.BotOn, check.CurrentPage,
                                check.Count(0,0), check.Count(0,1), check.Count(0,2), check.Count(0,3),
                                w?.State.Fighter0.Action, w?.State.Fighter1.Action, w?.State.Match.SetScore0, w?.State.Match.SetScore1));
                        }
                        if (runner.World != null)
                        {
                            var m = runner.World.State.Match;
                            phases.WriteLine(string.Join(",", frame, runner.World.State.Tick, m.Phase, m.PhaseTick,
                                m.Picker, m.PickedAt, m.Option0, m.Option1, m.Option2));
                        }
                    }
                    yield return null;
                }
            }
            File.WriteAllText(Path.Combine(shot.output, "complete.txt"), frame.ToString(IC));
            Application.Quit(0);
        }

        void Begin()
        {
            runner = FindFirstObjectByType<MatchRunner>();
            presenter = runner.GetComponent<MatchPresenter>();
            var ui = runner.GetComponent<FrontendController>();
            if (ui != null && !shot.ceremony)
            {
                ui.enabled = false;
                if (ui.View != null) ui.View.gameObject.SetActive(false);
            }
            var auto = runner.GetComponent<AutoPlayDebug>();
            if (auto != null) auto.enabled = false;
            var map = runner.MapCatalog.Maps.First(m => m.name == shot.map || m.Id == shot.map);
            var config = runner.PreviewConfig(true);
            runner.ArenaName = map.MatchName;
            var arenas = runner.PrepareMatchArenas(config);
            if (arenas[0].Name != map.MatchName || SimState.RotationCount(config, arenas) != 1)
                throw new InvalidOperationException("Main did not prepare the requested match arena");
            var seed = (uint)shot.seed;
            var initial = Initial(config, arenas, seed);
            runner.Begin(config, arenas, initial);
            runner.Running = false;
            runner.MenuInputBlocked = false;
            runner.PracticeInputHeld = false;
            runner.InputDelayTicks = 0;
            if (string.IsNullOrEmpty(shot.replay))
            {
                runner.Player1Input = Driver(() => runner.World, 0, shot.p1, seed + 17);
                runner.Player2Input = Driver(() => runner.World, 1, shot.p2, seed + 113);
            }
            else
            {
                var a = new List<InputFrame>();
                var b = new List<InputFrame>();
                foreach (string row in File.ReadLines(shot.replay).Skip(1))
                {
                    string[] v = row.Split(',');
                    a.Add(ReadInput(v, 2)); b.Add(ReadInput(v, 6));
                }
                if (a.Count < shot.frames) throw new InvalidDataException("Playback ends before the shot");
                runner.Player1Input = new FrameArrayInputSource(a.ToArray());
                runner.Player2Input = new FrameArrayInputSource(b.ToArray());
            }
            presenter.SetDebugLabels(false);
            presenter.SetFighterLabels(false);
            presenter.SetDebugText(false);
            presenter.SetOverlay(false);
            if (presenter.Help != null) presenter.Help.Visible = false;
            if (presenter.Hud != null) presenter.Hud.gameObject.SetActive(shot.hud);
            if (shot.hud && !string.IsNullOrEmpty(shot.captureName))
                presenter.Hud.SetNames(shot.captureName, "P2");
            Directory.CreateDirectory(Path.Combine(shot.output, "frames"));
            events = Open("events.csv", "frame,time,tick,event,fighter,target,x,y,strength,amount");
            inputs = Open("inputs.csv", "frame,tick,p1x,p1y,p1buttons,p1aim,p2x,p2y,p2buttons,p2aim,x1,y1,x2,y2,hp1,hp2,action1,action2");
            sounds = Open("sounds.csv", "frame,time,clip,gain,pitch");
            if (shot.storyPoint || shot.holdAfterLand > 0)
                phases = Open("phases.csv","frame,phase,phaseTick,sets0,sets1,rounds0,rounds1,picker,selectedAt,offer0,offer1,offer2");
            presenter.SfxPlayer.Played += Sound;
            target = new RenderTexture(shot.width, shot.height, 24, RenderTextureFormat.ARGB32);
            target.Create();
            cameraToRecord = presenter.CameraRig.GetComponent<Camera>();
            request = new UniversalRenderPipeline.SingleCameraRequest { destination = target };
            if (!RenderPipeline.SupportsRenderRequest(cameraToRecord, request))
                throw new InvalidOperationException("Main camera does not support the URP capture request");
            pixels = new Texture2D(shot.width, shot.height, TextureFormat.RGB24, false);
            Debug.Log("[Trailer] " + map.DisplayName + " / " + SystemInfo.graphicsDeviceName + " / " + shot.width + "x" + shot.height);
        }

        static void Dress(ref FighterState f, int[] ids, SimConfig config)
        {
            if (ids == null) return;
            foreach (int id in ids)
            {
                int before = f.Augments.Count;
                Augments.Grant(ref f, id, config);
                if (before == f.Augments.Count) throw new ArgumentException("Unavailable starting card: " + id);
            }
            f.Health = Augments.MaxHealth(f.Augments, config);
        }

        SimState Initial(SimConfig config, ArenaDef[] arenas, uint seed)
        {
            var initial = shot.spawn != null && shot.spawn.Length == 4
                ? SimState.CreateRound(config, arenas[0], seed, new Vec2(shot.spawn[0], shot.spawn[1]),
                    new Vec2(shot.spawn[2], shot.spawn[3]), MatchPhase.Fighting)
                : SimState.CreateMatch(config, arenas, seed, MatchPhase.Fighting);
            Dress(ref initial.Fighter0, shot.cards1, config);
            Dress(ref initial.Fighter1, shot.cards2, config);
            if (shot.matchPoint || shot.storyPoint)
            {
                var rules = config.Match;
                initial.Match.SetScore0 = rules.SetsToWinMatch - 1;
                initial.Match.SetScore1 = rules.SetsToWinMatch - (shot.storyPoint ? 2 : 1);
                initial.Match.Score0 = initial.Match.Score1 = rules.RoundsToWinSet - 1;
                initial.Match.Set = initial.Match.SetScore0 + initial.Match.SetScore1 + 1;
                initial.Match.Round = (initial.Match.Set - 1) * rules.RoundsToWinSet
                    + initial.Match.Score0 + initial.Match.Score1 + 1;
            }
            return initial;
        }

        IInputSource Driver(Func<SimWorld> world, int slot, string name, uint seed)
        {
            IInputSource source;
            if (name == "rush") source = new BrawlBot(world, slot, seed);
            else
            {
                var bot = new PracticeBot(world, slot, seed);
                if (name == "hard") bot.Difficulty = BotDifficulty.Hard;
                else if (name == "easy") bot.Difficulty = BotDifficulty.Easy;
                else if (name != "practice") throw new ArgumentException("Unknown driver " + name);
                source=bot;
            }
            return shot.storyPoint || shot.holdAfterLand > 0
                ? new TrailerDirection(world,source,slot,shot.holdAfterLand,shot.preferredCard) : source;
        }

        void Survey()
        {
            var config = runner.World.Config;
            var arenas = runner.PrepareMatchArenas(config);
            using (var log = Open("scout.csv","seed,firstKO,pick,offered,blink,meteor,shardThrow,final,winner"))
            {
                for (uint seed=(uint)shot.seed; seed<(uint)shot.seed+shot.scoutSeeds; seed++)
                {
                    var initial = Initial(config,arenas,seed);
                    var w = new SimWorld(config,arenas,initial);
                    var a=Driver(()=>w,0,shot.p1,seed+17);
                    var b=Driver(()=>w,1,shot.p2,seed+113);
                    int ko=-1,pick=-1,offered=0,blink=-1,meteor=-1,shard=-1,final=-1,winner=-1;
                    for (int t=0;t<shot.frames;t++)
                    {
                        w.Step(a.Poll(t),b.Poll(t));
                        for(int i=0;i<w.Events.Count;i++)
                        {
                            var e=w.Events[i];
                            if(e.Type==SimEventType.KO && ko<0) ko=t;
                            if(e.Type==SimEventType.PickStart && pick<0)
                            {
                                pick=t;
                                var m=w.State.Match;
                                for(int j=0;j<m.OptionCount;j++)
                                    if(PickOption.AugmentOf(m.GetOption(j))==shot.preferredCard) offered=1;
                            }
                            if(e.Type==SimEventType.ThrowBlink && blink<0) blink=t;
                            if(e.Type==SimEventType.MeteorBlast && meteor<0 && pick>=0) meteor=t;
                            if(e.Type==SimEventType.FragmentThrow && shard<0) shard=t;
                            if(e.Type==SimEventType.MatchEnd){final=t;winner=e.Fighter;}
                        }
                        if(final>=0 || (pick>=0 && offered==0)) break;
                    }
                    log.WriteLine(string.Join(",",seed,ko,pick,offered,blink,meteor,shard,final,winner)); log.Flush();
                }
            }
            events.Dispose(); inputs.Dispose(); sounds.Dispose(); phases?.Dispose();
            File.WriteAllText(Path.Combine(shot.output,"complete.txt"),"survey");
            Application.Quit(0);
        }

        static InputFrame ReadInput(string[] v, int i) =>
            new InputFrame(int.Parse(v[i]), int.Parse(v[i+1]), (InputButtons)int.Parse(v[i+2]), byte.Parse(v[i+3]));

        StreamWriter Open(string name, string header)
        {
            var stream = new StreamWriter(Path.Combine(shot.output, name));
            stream.WriteLine(header);
            return stream;
        }
        static string F(float value) => value.ToString("0.######", IC);
        static string Pack(InputFrame f) => string.Join(",", f.MoveX, f.MoveY, (byte)f.Buttons, f.Aim);

        void RecordTick()
        {
            ref var state = ref runner.World.State;
            var a = state.Fighter0; var b = state.Fighter1;
            if (phases != null)
            {
                var m=state.Match;
                phases.WriteLine(string.Join(",",frame,m.Phase,m.PhaseTick,m.SetScore0,m.SetScore1,m.Score0,m.Score1,m.Picker,m.PickedAt,m.Option0,m.Option1,m.Option2));
            }
            inputs.WriteLine(string.Join(",", frame, state.Tick, Pack(runner.LastStepInput(0)), Pack(runner.LastStepInput(1)),
                F(a.Position.X), F(a.Position.Y), F(b.Position.X), F(b.Position.Y), a.Health, b.Health, a.Action, b.Action));
            var buffer = runner.World.Events;
            for (int i = 0; i < buffer.Count; i++)
            {
                var e = buffer[i];
                events.WriteLine(string.Join(",", frame, F(frame / 60f), e.Tick, e.Type, e.Fighter, e.Target,
                    F(e.Position.X), F(e.Position.Y), F(e.Strength), e.Amount));
            }
        }
        void Sound(AudioClip clip, float gain, float pitch)
        {
            if (frame >= 0) sounds.WriteLine(string.Join(",", frame, F(frame / 60f), clip.name, F(gain), F(pitch)));
        }

        void SetLens()
        {
            if (shot.fixedView != null && shot.fixedView.Length == 3)
            {
                presenter.CameraRig.SetCloseFraming(new Vector2(shot.fixedView[0], shot.fixedView[1]), shot.fixedView[2], 1);
                return;
            }
            if (shot.lens <= 0) return;
            if (runner.World.State.Match.Phase == MatchPhase.MatchEnd)
            {
                presenter.CameraRig.SetCloseFraming(Vector2.zero, 1f, 0f);
                return;
            }
            var a = runner.World.State.Fighter0.Position;
            var b = runner.World.State.Fighter1.Position;
            float aspect = shot.width / (float)shot.height;
            var wanted = new Vector2((a.X + b.X) * .5f, (a.Y + b.Y) * .5f + .65f);
            float span = Mathf.Max(Mathf.Abs(a.X - b.X) * .5f / aspect, Mathf.Abs(a.Y - b.Y) * .5f);
            float wantedSize = Mathf.Max(shot.lens, span + 2.4f);
            focus = frame == 0 ? wanted : Vector2.Lerp(focus, wanted, .14f);
            size = frame == 0 ? wantedSize : Mathf.Lerp(size, wantedSize, wantedSize > size ? .24f : .055f);
            // Allow room for impact knockback and respect the authored camera's hit shake.
            var rig = presenter.CameraRig;
            float boundX = Mathf.Max(0, rig.ArenaHalfWidth - size * aspect + .7f);
            float boundY = Mathf.Max(0, rig.ArenaHalfHeight - size + .7f);
            var center = new Vector2(Mathf.Clamp(focus.x, -boundX, boundX), Mathf.Clamp(focus.y, -boundY, boundY));
            rig.SetCloseFraming(center, size, 1);
        }

        void SaveFrame()
        {
            if (shot.ceremony)
            {
                SaveScreen();
                return;
            }
            var last = RenderTexture.active;
            try
            {
                if (presenter.Hud != null) presenter.Hud.gameObject.SetActive(shot.hud);
                RenderPipeline.SubmitRenderRequest(cameraToRecord, request);
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, shot.width, shot.height), 0, 0, false);
                pixels.Apply(false, false);
                byte[] data = pixels.EncodeToJPG(95);
                File.WriteAllBytes(Path.Combine(shot.output, "frames", frame.ToString("D5", IC) + ".jpg"), data);
            }
            finally { RenderTexture.active = last; }
        }
        void SaveScreen()
        {
            var texture = ScreenCapture.CaptureScreenshotAsTexture();
            try
            {
                File.WriteAllBytes(Path.Combine(shot.output, "frames", frame.ToString("D5", IC) + ".jpg"), texture.EncodeToJPG(95));
            }
            finally { Destroy(texture); }
        }
        void Fail(Exception e)
        {
            Debug.LogException(e);
            if (shot != null && Directory.Exists(shot.output)) File.WriteAllText(Path.Combine(shot.output, "failed.txt"), e.ToString());
            Application.Quit(2);
        }
    }
}
