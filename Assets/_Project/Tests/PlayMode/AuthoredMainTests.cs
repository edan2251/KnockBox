using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using Knockbox.Game;
using Knockbox.Game.Maps;
using Knockbox.Game.Online;
using Knockbox.Game.UI;
using Knockbox.Presentation;
using Knockbox.Simulation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
#endif

namespace Knockbox.Tests.PlayMode
{
    [PrebuildSetup(typeof(AuthoredMainProbeSetup))]
    [PostBuildCleanup(typeof(AuthoredMainProbeSetup))]
    public class AuthoredMainTests
    {
        Scene loaded;
        MatchRunner runner;
        FrontendController controller;
        FrontendView View=>controller.View;
        IEnumerator Load(string path="Assets/_Project/Scenes/Main.unity")
        {
            yield return PlayModeSceneScope.OpenEmpty();
#if UNITY_EDITOR
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(path,new LoadSceneParameters(LoadSceneMode.Additive));
#else
            yield return SceneManager.LoadSceneAsync("Main",LoadSceneMode.Additive);
#endif
            loaded=SceneManager.GetSceneByPath(path);SceneManager.SetActiveScene(loaded);
            yield return null;PlayModeSceneScope.PinKoreanLanguage();
            yield return null;yield return null;
            runner=Object.FindFirstObjectByType<MatchRunner>();controller=runner.GetComponent<FrontendController>();
            Assert.IsTrue(View.IsAuthored);Assert.IsTrue(runner.GetComponent<MatchPresenter>().AuthoredOwners);
        }
        [UnityTearDown] public IEnumerator TearDown()
        {if(loaded.IsValid()&&loaded.isLoaded)yield return SceneManager.UnloadSceneAsync(loaded);yield return PlayModeSceneScope.OpenEmpty();}
        Button ButtonAt(string path)=>View.Stage.Find(Knockbox.Presentation.SceneObjectName.Path(path)).GetComponent<Button>();

        [UnityTest]
        public IEnumerator ActualMain_RendersAReleasedCrateShardFromTheMatchTick()
        {
            yield return Load();
            var config = runner.PreviewConfig(false);
            Assert.IsTrue(config.Combat.Destruct.BreakableBoxes);
            var box = new PropDef { Id = "crate", Kind = PropKind.LooseBox, HalfSize = new Vec2(.55f, .55f), AnchorProp = -1 };
            var map = new ArenaDef("CrateTest", new[] { new ArenaBox(TerrainKind.Solid, -12, -3, 12, -2) }, default, default)
                .WithProps(new[] { box });
            var arena = TerrainDestruction.PrepareArena(map, config);
            runner.StartPreparedOnlineMatch(config, new[] { arena }, 17);
            var state = SimState.CreateRound(config, arena, 17, new Vec2(0, 1.1f), new Vec2(7, 1), MatchPhase.Fighting);
            state.Fighter0.RestartAction(ActionState.Thrown);
            state.Fighter0.Velocity = new Vec2(0, -40);
            runner.World.State = state;
            Assert.IsTrue(runner.StepOnce());
            var presenter = runner.GetComponent<MatchPresenter>();
            presenter.RenderFrame();
            Assert.AreSame(arena, presenter.BuiltArena);
            int shard = Enumerable.Range(0, arena.FragmentBodyCount).First(i =>
                runner.World.State.Terrain.GetFragment(i).Mode == FragmentMode.Loose);
            Assert.AreEqual(TerrainFragment.BoxTint, runner.World.State.Terrain.GetFragment(shard).Tint);
            var fragments = Object.FindFirstObjectByType<TerrainBreakView>();
            Assert.IsTrue(fragments.TryFragmentCenter(shard, out _), "실제 경기 화면에 집을 수 있는 상자 파편이 그려진다");
        }

        // 비공개 음원이 없는 검사 PC에서도 실제 Main의 소스·게인·재생 시계를 검사한다.
        sealed class BattleMusicFixture : System.IDisposable
        {
            internal static readonly string[] Names = { "LowScramble", "BankShot", "Switchback" };
            internal readonly AudioClip[] Slots;
            readonly AudioClip[] saved;
            readonly AudioClip[] generated = new AudioClip[Names.Length];

            internal BattleMusicFixture(MusicPlayer player, float testSeconds = 0)
            {
                var trackNames = (string[])typeof(MusicPlayer).GetField("BattleTracks",
                    BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
                CollectionAssert.AreEqual(Names, trackNames);
                Slots = (AudioClip[])typeof(MusicPlayer).GetField("battleClips",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(player);
                saved = (AudioClip[])Slots.Clone();
                Assert.AreEqual(Names.Length, Slots.Length);
                for (int i = 0; i < Slots.Length; i++)
                {
                    if (File.Exists(Path.Combine(Application.dataPath, "_Project/LocalOnly/Resources/KnockboxMusic", Names[i] + ".wav")))
                        Assert.IsNotNull(Slots[i], Names[i] + " 정식 파일을 Resources에서 읽어야 한다");
                    if (!Slots[i] || testSeconds > 0)
                    {
                        int samples = 48000 * 14;
                        if (testSeconds > 0) samples = Mathf.RoundToInt(48000 * testSeconds);
                        Slots[i] = generated[i] = AudioClip.Create(Names[i], samples, 1, 48000, false);
                    }
                    Assert.AreEqual(Names[i], Slots[i].name);
                }
            }

            public void Dispose()
            {
                saved.CopyTo(Slots, 0);
                foreach (var clip in generated) if (clip) Object.Destroy(clip);
            }
        }

        // Give the real nickname UI a disposable build profile. The editor/player's active preference is never written.
        sealed class NicknameProfile : System.IDisposable
        {
            static readonly MethodInfo loadForBuild = typeof(GameSettings).GetMethod("LoadForBuild", BindingFlags.Static | BindingFlags.NonPublic);
            static readonly FieldInfo controllerSettings = typeof(FrontendController).GetField("settings", BindingFlags.Instance | BindingFlags.NonPublic);
            readonly string buildId = "AuthoredMainTest_" + System.Guid.NewGuid().ToString("N");
            readonly FrontendController owner;
            readonly GameSettings previous;
            readonly string key;

            public NicknameProfile(FrontendController owner)
            {
                this.owner = owner;
                previous = (GameSettings)controllerSettings.GetValue(owner);
                var isolated = Reload();
                key = (string)typeof(GameSettings).GetField("nicknameKey", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(isolated);
                isolated.Nickname = "";
                Bind(isolated);
            }

            public GameSettings Reload() => (GameSettings)loadForBuild.Invoke(null, new object[] { buildId });

            void Bind(GameSettings profile)
            {
                controllerSettings.SetValue(owner, profile);
                owner.View.Nickname = profile.Nickname;
                owner.GetComponent<OnlineMatch>().LocalName = profile.Nickname;
            }

            public void Dispose()
            {
                if (owner != null) Bind(previous);
                PlayerPrefs.DeleteKey(key);
                PlayerPrefs.Save();
            }
        }

        [UnityTest]
        public IEnumerator ActualMain_JoinPreviewAndNameEditing_KeepCodeAndSlotSeparate()
        {
            yield return Load();
            using (var profile = new NicknameProfile(controller))
            {
                var presenter=runner.GetComponent<MatchPresenter>();
                ButtonAt("Main_and_lobby/Menu/Start_game").onClick.Invoke();
                yield return new WaitForSecondsRealtime(2f);
                ButtonAt("Main_and_lobby/Menu/Join_room").onClick.Invoke();
                yield return new WaitForSecondsRealtime(.4f);
                Assert.AreEqual(FrontendScreen.Join, View.Screen);
                Assert.AreEqual(0, runner.LocalPlayerSlot, "미리보기는 실제 슬롯을 바꾸지 않는다");
                Assert.AreEqual("P2", presenter.PlayerName(0));
                Assert.AreEqual(presenter.Palette.FighterBody(1), presenter.MenuPreviewColor.Value);
                View.CodeInput.text="ABCDEFGH";
                View.Stage.Find("Main_nickname_hit").GetComponent<Button>().onClick.Invoke();
                yield return null; yield return null;
                var field=View.Stage.Find("Main_nickname_input").GetComponent<InputField>();
                Assert.IsTrue(field.isFocused); Assert.IsFalse(View.CodeInput.isFocused);
                field.text="보라선수";field.ProcessEvent(Event.KeyboardEvent("return"));field.DeactivateInputField();
                yield return null;yield return null;
                Assert.AreEqual("보라선수", presenter.PlayerName(0));Assert.AreEqual("ABCDEFGH",View.CodeInput.text);
                Assert.AreEqual("보라선수", profile.Reload().Nickname);
                Assert.IsFalse(runner.GetComponent<OnlineLobby>().Busy); Assert.AreEqual(FrontendScreen.Join,View.Screen);
                View.Stage.Find("Main_nickname_hit").GetComponent<Button>().onClick.Invoke();yield return null;yield return null;
                field.text="취소";field.ProcessEvent(Event.KeyboardEvent("escape"));field.DeactivateInputField();yield return null;
                Assert.AreEqual("보라선수", presenter.PlayerName(0)); Assert.AreEqual(FrontendScreen.Join,View.Screen);
                ButtonAt("Main_and_lobby/Room/Back").onClick.Invoke();
                yield return new WaitForSecondsRealtime(.4f);
                Assert.AreEqual(presenter.Palette.FighterBody(0),presenter.MenuPreviewColor.Value);
            }
        }

        [UnityTest]
        public IEnumerator ActualMain_OneRoundEach_IsInsideNextSetCircle_AndNextSetClearsBoth()
        {
            yield return Load();runner.GetComponent<OnlineLobby>().StartPractice();Idle();Until(MatchPhase.Fighting);
            runner.World.State.Match.SetScore0=2;runner.World.State.Match.SetScore1=1;
            runner.World.State.Match.Score0=runner.World.State.Match.Score1=1;
            yield return null;yield return new WaitForEndOfFrame();
            var root=View.Points.Root;
            foreach(int p in new[]{0,1})
            {
                var inner=root.Find("Round_"+p+"_0").GetComponent<RectTransform>();
                Assert.IsTrue(inner.gameObject.activeSelf);
                var set=root.Find("Set_"+p+"_"+(p==0?2:1)).GetComponent<RectTransform>();
                Assert.AreEqual(set.anchoredPosition,inner.anchoredPosition);
                Assert.IsFalse(root.Find("Round_"+p+"_1").gameObject.activeSelf);
            }
            runner.World.State.Fighter1.Health=0;runner.StepOnce();Until(MatchPhase.SetPick);
            yield return null;yield return new WaitForEndOfFrame();
            Assert.AreEqual(3,runner.World.State.Match.SetScore0);
            Assert.IsFalse(root.Find("Round_0_0").gameObject.activeSelf);
            Assert.IsFalse(root.Find("Round_1_0").gameObject.activeSelf);
            Assert.AreEqual(runner.GetComponent<MatchPresenter>().Palette.FighterBody(0),root.Find("Set_0_2").GetComponent<Image>().color);
        }
        static void CaptureEvidence(string name)
        {
            string root=System.Environment.GetEnvironmentVariable("KNOCKBOX_TASK_OUTPUT");
            if(string.IsNullOrEmpty(root))return;
            string path=Path.Combine(root,"Evidence",name+"-"+System.Guid.NewGuid().ToString("N")+".png");
            var texture=ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(path,texture.EncodeToPNG());Object.Destroy(texture);
        }
        static void AssertBoundaryFollowsFrame(MatchPresenter presenter)
        {
            var edge = presenter.GetComponentInChildren<BoundaryView>(true);
            var arena = presenter.GetComponentInChildren<ArenaView>(true);
            Assert.IsTrue(edge.VignetteVisible && edge.gameObject.activeInHierarchy);
            Assert.That(edge.EntranceAway, Is.GreaterThan(0f).And.LessThan(1f));
            Assert.AreEqual(arena.BorderRoot.localScale, edge.transform.Find("Boundary_Vignette").localScale);
        }
        static void AssertOuterDarknessWidth(MatchPresenter presenter, string space)
        {
            var edge = presenter.GetComponentInChildren<BoundaryView>(true);
            Assert.IsTrue(edge.VignetteVisible && edge.gameObject.activeInHierarchy);
            var vignette = edge.transform.Find("Boundary_Vignette");
            var camera = presenter.CameraRig.GetComponent<Camera>();
            Vector3 Project(Vector2 point)
            {
                int sample = edge.NearestVignetteSample(point);
                return camera.WorldToViewportPoint(vignette.TransformPoint(edge.BandInner(sample, BoundaryView.Bands - 1)));
            }
            float halfWidth = presenter.BuiltArena.HalfWidth;
            float halfHeight = presenter.BuiltArena.HalfHeight;
            float left = Mathf.Max(0f, Project(Vector2.left * halfWidth).x) * camera.pixelWidth;
            float right = Mathf.Max(0f, 1f - Project(Vector2.right * halfWidth).x) * camera.pixelWidth;
            float top = Mathf.Max(0f, 1f - Project(Vector2.up * halfHeight).y) * camera.pixelHeight;
            Assert.AreEqual(21f, left, .75f, "왼쪽의 바깥 어둠 폭(픽셀)");
            Assert.AreEqual(21f, right, .75f, "오른쪽의 바깥 어둠 폭(픽셀)");
            Assert.AreEqual(21f, top, .75f, "위쪽의 바깥 어둠 폭(픽셀)");
            TestContext.WriteLine($"{space} outer darkness: left={left:F2}px top={top:F2}px right={right:F2}px");
        }
        void Idle()
        {
            runner.Running=false;runner.Player1Input=runner.RouteFrontendInput(new IdleInputSource(),0);
            runner.Player2Input=runner.RouteFrontendInput(new IdleInputSource(),1,true);
        }
        void Until(MatchPhase phase)
        {
            // 연습(2026-11-30 개편)은 점수 없는 연습 자유 공간에서 시작한다. 경기 단계를 기다리는 검사는 대결 시작(P1 준비)부터 한다.
            if(runner.World.InPractice&&phase!=MatchPhase.Practice)Assert.IsTrue(runner.ToggleReady(0),"연습 자유 공간에서 대결 시작");
            // 새 경기는 경기 시작 선택(2026-12-05)부터 연다. 그 단계를 기다리는 검사가 아니면 차례인 선수가 첫 후보를 고르게 한다.
            for(int i=0;i<2000&&!Reached(phase);i++){ResolveOpening();runner.StepOnce();}
            Assert.AreEqual(phase,runner.World.State.Match.Phase);Assert.IsFalse(runner.World.State.Match.InOpening,"경기 시작 선택이 아닌 단계");
        }
        bool Reached(MatchPhase phase)=>runner.World.State.Match.Phase==phase&&!runner.World.State.Match.InOpening;
        void ResolveOpening(){var m=runner.World.State.Match;if(m.InOpening)runner.RequestCardSelection(m.Picker,0);}
        void AdvanceWithPresentation(MatchPresenter presenter, int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                Assert.IsTrue(runner.StepOnce());
                presenter.RenderFrame();
            }
        }

        /// <summary>2026-11-28 사용자 버그: 연습에서 Esc로 메인 화면에 나온 뒤 메인 화면의 Esc가 방금 나온 연습으로 되돌아갔다.</summary>
        [UnityTest]
        public IEnumerator ActualMain_EscFromPracticeGoesToMain_AndEscOnMainStaysOnMain()
        {
            yield return Load();
            var lobby=runner.GetComponent<OnlineLobby>();
            lobby.StartPractice();yield return null;yield return null;
            Assert.IsFalse(lobby.IsOpen,"연습 중");
            yield return PressEscape();
            Assert.IsTrue(lobby.IsOpen,"연습 중 Esc는 메인 화면으로");
            Assert.AreEqual(FrontendScreen.Main,View.Screen);
            Assert.Zero(runner.GetComponent<MatchPresenter>().AudioOutput.EscapeMenuFocus);
            yield return PressEscape();
            Assert.IsTrue(lobby.IsOpen,"메인 화면의 Esc는 방금 나온 연습으로 되돌아가지 않는다");
            Assert.AreEqual(FrontendScreen.Main,View.Screen);
            Assert.IsFalse(runner.Running,"연습은 멈춘 채");
            yield return PressEscape();
            Assert.IsTrue(lobby.IsOpen,"몇 번 눌러도 메인 화면");
        }

        static IEnumerator PressEscape()
        {
            // 프로젝트 입력 설정은 Game 창에 초점이 있을 때만 키보드를 받는다. 검사 동안만 두 값을 바꿔 초점과 상관없이 Esc가 들어가게 하고 끝나면 되돌린다.
            // (설정 물체를 바꿔 끼우면 입력 시스템이 원래 물체를 지운다. 값만 바꾼다.)
            var settings=InputSystem.settings;
            var previousEditorInput=settings.editorInputBehaviorInPlayMode;var previousBackground=settings.backgroundBehavior;
            settings.editorInputBehaviorInPlayMode=InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            settings.backgroundBehavior=InputSettings.BackgroundBehavior.IgnoreFocus;
            var previousKeyboard=Keyboard.current;var keyboard=InputSystem.AddDevice<Keyboard>();
            try
            {
                keyboard.MakeCurrent();
                InputSystem.QueueStateEvent(keyboard,new KeyboardState(Key.Escape));yield return null;
                InputSystem.QueueStateEvent(keyboard,new KeyboardState());yield return null;yield return null;
            }
            finally
            {
                InputSystem.RemoveDevice(keyboard);
                if(previousKeyboard!=null&&previousKeyboard.added)previousKeyboard.MakeCurrent();
                settings.editorInputBehaviorInPlayMode=previousEditorInput;settings.backgroundBehavior=previousBackground;
            }
        }

        /// <summary>
        /// 연습 모드 개편(2026-11-30): 연습은 경기 맵의 연습 자유 공간에서 시작하고(점수판 숨김, 체크리스트·이름 줄·Esc 안내),
        /// 봇 켜기는 상대 입력과 이름만 바꾸며, 맵 변경은 다른 맵으로 다시 열어도 진행도가 남고, 대결 시작은 봇을 켜고 1라운드로 간다.
        /// 2026-12-02: 자유 연습의 상대는 회색이고, R은 예약이다. 두 선수가 서면 진화 연출(입력 비움)을 거쳐 정점에서 봇을 켜고,
        /// 낙하가 끝나면 1라운드로 간다. 대결의 상대는 실제 P2 색이다.
        /// 2026-12-07: 두 선수가 서면 상대가 먼저 봇으로 진화(제자리 점프 정점에서 번쩍임)한 뒤 착지하면 머리 위에 난이도 고르기 줄(카드 등급색)이 뜨고,
        /// 진화 도중의 취소는 착지할 때 해 입력을 돌려주며,
        /// R로 확정한 난이도가 봇과 이름("봇 (어려움)")에 들어간다.
        /// </summary>
        [UnityTest]
        public IEnumerator ActualMain_PracticeSpace_BotMapChangeKeepsProgress_DuelStartsRoundOne()
        {
            yield return Load();
            runner.GetComponent<OnlineLobby>().StartPractice();runner.Running=false;
            yield return null;yield return new WaitForEndOfFrame();
            var practice=controller.Practice;
            Assert.IsTrue(runner.World.InPractice,"연습 자유 공간에서 시작");
            Assert.IsTrue(practice.Active&&practice.Free);
            Assert.AreEqual(FrontendScreen.Hidden,View.Screen);
            var hud=View.Stage.Find(Knockbox.Presentation.SceneObjectName.Path("Practice_hud"));
            Assert.IsTrue(hud!=null&&hud.gameObject.activeInHierarchy,"연습 화면");
            Assert.AreEqual("기본 조작",hud.Find("Checklist/Title").GetComponent<Text>().text);
            Assert.IsTrue(hud.Find("Practice_exit_hint").gameObject.activeSelf,"[Esc] 나가기");
            Assert.IsFalse(View.Points.Root.gameObject.activeInHierarchy,"점수판은 대결 때만");
            Assert.AreEqual(FrontendController.PracticeDummyName,runner.GetComponent<MatchPresenter>().PlayerName(1));
            Assert.Greater(hud.Find("Checklist/Tasks/Page_1/Task_1").GetComponentsInChildren<RawImage>().Length,0,"조작 안내에 키 아이콘");

            // 실제 점프 한 번: 그 줄에 노란 띠가 한 번 지나가고(중간 횟수도 같은 띠), 목표를 채운 횟수만 노란색이 된다.
            var jumps=new InputFrame[runner.World.State.Tick+40];
            for(int i=runner.World.State.Tick+10;i<runner.World.State.Tick+14;i++)jumps[i]=new InputFrame(0,0,InputButtons.Jump);
            runner.Player1Input=runner.RouteFrontendInput(new FrameArrayInputSource(jumps),0);
            for(int i=0;i<30;i++)runner.StepOnce();
            yield return null;
            Assert.AreEqual(1,practice.Checklist.Count(PracticeChecklist.BasicsPage,PracticeChecklist.Jump),"내 점프를 셌다");
            var jumpRow=hud.Find("Checklist/Tasks/Page_1/Task_2");
            Assert.Greater(jumpRow.Find("Success_sweep").GetComponent<Image>().color.a,0f,"성공한 줄에 노란 띠");
            Assert.AreEqual(runner.GetComponent<MatchPresenter>().Palette.FighterBody(0),jumpRow.Find("Count").GetComponent<Text>().color,"다 채운 횟수는 노란색");
            Assert.AreNotEqual(runner.GetComponent<MatchPresenter>().Palette.FighterBody(0),hud.Find("Checklist/Tasks/Page_1/Task_1/Count").GetComponent<Text>().color,"아직인 횟수는 회색");
            Assert.IsNull(hud.Find("Checklist/Tasks/Page_1/Task_1/Current_top"),"지금 할 과제 테두리는 없다");
            // 접기·펴기: 제목 줄만 남았다가 다시 펼쳐진다.
            var panel=(RectTransform)hud.Find("Checklist");
            // 처음 들어오면 맵 구성(40틱)이 끝난 뒤에 펼쳐진다. 구성이 끝나기 전에는 제목 줄만 보인다.
            Assert.AreEqual(64f,panel.rect.height,.5f,"맵 구성 중에는 접힌 채");
            for(int i=0;i<20;i++)runner.StepOnce();
            yield return new WaitForSecondsRealtime(.6f);
            float fullHeight=panel.rect.height;
            Assert.Greater(fullHeight,64f+100f,"들어온 뒤 펼쳐져 있다");
            View.TogglePracticeChecklist();yield return new WaitForSecondsRealtime(.35f);
            Assert.IsTrue(View.PracticeChecklistCollapsed);
            Assert.AreEqual(64f,panel.rect.height,.5f,"접으면 제목 줄만");
            View.TogglePracticeChecklist();yield return new WaitForSecondsRealtime(.35f);
            Assert.AreEqual(fullHeight,panel.rect.height,.5f,"다시 펼침");
            // 위쪽 이름은 확대하지 않고 큰 글꼴로 그린다(흐림 방지).
            var topName=hud.Find("P1_practice_name").GetComponent<Text>();
            Assert.AreEqual(1f,topName.rectTransform.localScale.x,.02f);

            practice.SetBot(true);yield return null;
            Assert.IsInstanceOf<PracticeBot>(runner.PracticeOpponent);
            Assert.AreEqual(BotDifficulty.Normal,practice.Difficulty,"기본 난이도는 보통");
            Assert.AreEqual(FrontendController.PracticeBotTitle(BotDifficulty.Normal),runner.GetComponent<MatchPresenter>().PlayerName(1));

            var list=practice.Checklist;
            string before=runner.World.Arena.Name;
            practice.ChangeMap();runner.Running=false;yield return null;
            Assert.IsTrue(runner.World.InPractice);
            if(SimState.RotationCount(runner.World.Config,Enumerable.Range(0,runner.World.ArenaCount).Select(runner.World.GetArena).ToArray())>1)
                Assert.AreNotEqual(before,runner.World.Arena.Name,"T: 다른 맵");
            Assert.AreSame(list,practice.Checklist,"맵을 바꿔도 진행도는 그대로");
            Assert.IsInstanceOf<PracticeBot>(runner.PracticeOpponent,"연습 상대도 그대로");

            practice.SetBot(false);
            var palette=runner.GetComponent<MatchPresenter>().Palette;
            yield return null;
            Assert.AreEqual(PaletteAsset.FrontendDefaults.PracticeOpponent,palette.FighterBody(1),"자유 연습의 상대는 맵 공통 회색");
            practice.StartDuel();
            Assert.IsTrue(practice.DuelQueued,"R은 대결 시작 예약");
            Assert.IsNotInstanceOf<PracticeBot>(runner.PracticeOpponent,"봇은 연출 정점에서 켠다");
            // 두 선수가 땅에 서고 맵이 다 올라오면 난이도 고르기가 열리고 두 선수의 전투 입력을 비운다.
            for(int i=0;i<300&&!practice.Choosing;i++){runner.StepOnce();yield return null;}
            Assert.IsTrue(practice.Choosing,"두 선수가 서면 난이도 고르기");
            Assert.IsTrue(runner.PracticeInputHeld,"고르는 동안 입력을 비운다");
            Assert.IsFalse(practice.Evolving,"확정 전에는 도약 연출이 아니다");
            Assert.IsFalse(practice.ChoiceShown,"진화를 마치기(제자리 점프 착지) 전에는 고르기 줄이 없다");
            // 진화 도중의 T·Esc 취소는 착지할 때 한다(줄은 뜨지 않고 더미로 돌아간다).
            Assert.IsTrue(practice.CancelChoice(),"T·Esc 취소");
            Assert.IsTrue(practice.Choosing,"점프 도중에는 끊지 않는다");
            float cancelBy=Time.realtimeSinceStartup+3f;
            while(practice.Choosing&&Time.realtimeSinceStartup<cancelBy) yield return null;
            Assert.IsFalse(practice.Choosing||practice.DuelQueued,"착지하면 취소");Assert.IsFalse(runner.PracticeInputHeld,"취소하면 입력을 돌려준다");
            Assert.IsNotInstanceOf<PracticeBot>(runner.PracticeOpponent,"취소하면 봇을 켜지 않는다");
            Assert.AreEqual(FrontendController.PracticeDummyName,runner.GetComponent<MatchPresenter>().PlayerName(1),"취소하면 다시 더미");
            Assert.IsTrue(runner.World.InPractice);
            practice.StartDuel();
            for(int i=0;i<300&&!practice.Choosing;i++){runner.StepOnce();yield return null;}
            Assert.IsTrue(practice.Choosing);
            float shownBy=Time.realtimeSinceStartup+3f;
            while(!practice.ChoiceShown&&Time.realtimeSinceStartup<shownBy) yield return null;
            Assert.IsTrue(practice.ChoiceShown,"봇으로 진화해 착지하면 고르기 줄");
            Assert.IsTrue(practice.Evolved,"고르기 전에 진화를 마친다");
            yield return null;yield return new WaitForEndOfFrame();
            var row=runner.GetComponent<MatchPresenter>().transform.Find("Lobby_head_marker_P2/Choice_row");
            Assert.IsNotNull(row,"상대 머리 위 고르기 줄");Assert.IsTrue(row.gameObject.activeInHierarchy);
            Assert.AreEqual(3,Enumerable.Range(0,3).Count(i=>row.Find("Choice_"+i).gameObject.activeSelf));
            // 고른 칸만 카드 등급색, 나머지는 흐린 회색(2026-12-07).
            void CheckPickColors(int selected)
            {
                for(int i=0;i<3;i++)
                {
                    var c=row.Find("Choice_"+i).GetComponent<Text>().color;var rarity=PracticeSession.DifficultyColor(PracticeSession.Difficulties[i]);
                    if(i==selected){Assert.AreEqual(rarity.r,c.r,.01f);Assert.AreEqual(rarity.g,c.g,.01f);Assert.AreEqual(rarity.b,c.b,.01f,"고른 난이도 글자는 카드 등급색");}
                    else{Assert.That(c.a,Is.LessThan(.6f),"고르지 않은 칸은 흐리다");Assert.That(Mathf.Abs(c.r-c.g)+Mathf.Abs(c.g-c.b),Is.LessThan(.05f),"고르지 않은 칸은 회색");}
                }
            }
            CheckPickColors(1);
            Assert.AreEqual(palette.p2Body,palette.FighterBody(1),"고르는 동안 상대는 이미 실제 P2 색");
            Assert.AreEqual(BotDifficulty.Normal,practice.Pick,"보통에서 시작");
            Assert.AreEqual(Localization.T(FrontendController.PracticeBotName),runner.GetComponent<MatchPresenter>().PlayerName(1),"고르는 동안 봇 이름에 난이도를 붙이지 않는다(고르기 줄과 겹침)");
            practice.StepPick(1);Assert.AreEqual(BotDifficulty.Hard,practice.Pick);
            yield return null;
            Assert.AreEqual(Localization.T(FrontendController.PracticeBotName),runner.GetComponent<MatchPresenter>().PlayerName(1),"칸을 바꿔도 이름은 \"봇\" 그대로");
            yield return new WaitForEndOfFrame();
            CheckPickColors(2);
            practice.StepPick(1);Assert.AreEqual(BotDifficulty.Hard,practice.Pick,"끝에서는 그대로");
            Assert.AreEqual(BotDifficulty.Normal,practice.Difficulty,"확정 전에는 봇 난이도 그대로");
            practice.StartDuel();
            Assert.IsTrue(practice.Evolving,"R로 확정하면 대결 시작 연출");
            Assert.AreEqual(BotDifficulty.Hard,practice.Difficulty,"확정한 난이도");
            Assert.IsTrue(runner.PracticeInputHeld,"연출 동안 입력을 비운다");
            Assert.IsTrue(runner.World.InPractice,"연출 동안은 아직 연습 자유 공간");
            float until=Time.realtimeSinceStartup+5f;
            while(runner.World.InPractice&&Time.realtimeSinceStartup<until){runner.StepOnce();yield return null;}
            Assert.IsInstanceOf<PracticeBot>(runner.PracticeOpponent,"봇을 끈 채 대결을 시작하면 봇을 켠다");
            Assert.AreEqual(BotDifficulty.Hard,((PracticeBot)runner.PracticeOpponent).Difficulty);
            Assert.IsTrue(runner.World.State.Match.InOpening,"연습 대결도 경기 시작 선택부터");Assert.AreEqual(0,runner.World.State.Match.Picker,"첫 경기는 P1부터");
            Assert.AreEqual(1,runner.World.State.Match.Round);
            for(int i=0;i<2000&&runner.World.State.Match.InOpening;i++){ResolveOpening();runner.StepOnce();}
            Assert.AreEqual(MatchPhase.Countdown,runner.World.State.Match.Phase,"두 선수가 고르면 1라운드");
            yield return null;
            Assert.IsTrue(practice.Active&&!practice.Free,"대결도 같은 연습 세션");
            Assert.IsFalse(runner.PracticeInputHeld,"대결이 시작되면 입력을 돌려준다");
            Assert.IsFalse(hud.Find("Practice_exit_hint").gameObject.activeSelf);
            Assert.IsTrue(hud.Find("Checklist").gameObject.activeSelf,"대결 중에도 체크리스트");
            Assert.AreEqual(palette.p2Body,palette.FighterBody(1),"대결의 상대는 실제 P2 색");
            Assert.AreEqual(FrontendController.PracticeBotTitle(BotDifficulty.Hard),runner.GetComponent<MatchPresenter>().PlayerName(1),"점수판 이름에 난이도");
        }

        [UnityTest]
        public IEnumerator ActualMain_PracticeResults_BotFadesToDummy_ThenRematchWakesBot()
        {
            // 연습 결과 공간(2026-12-02): 조작이 잠긴 마지막 0.85초 동안 P2 색이 빠지고 눈이 감겨 사라진 뒤, 조작이 풀리는 틱에 더미가 된다.
            // 결과 공간에서 재대전이 시작되면 봇을 다시 켜고 실제 P2 색으로 돌아온다.
            yield return Load();
            runner.GetComponent<OnlineLobby>().StartPractice();runner.Running=false;
            yield return null;yield return new WaitForEndOfFrame();
            var practice=controller.Practice;var presenter=runner.GetComponent<MatchPresenter>();var palette=presenter.Palette;var view=presenter.Fighter(1);
            practice.SetBot(true);Assert.IsInstanceOf<PracticeBot>(runner.PracticeOpponent);
            Until(MatchPhase.Fighting);
            runner.World.State.Match.SetScore0=runner.World.Config.Match.SetsToWinMatch-1;
            runner.World.State.Match.Score0=runner.World.Config.Match.RoundsToWinSet-1;
            runner.World.State.Fighter1.Health=0;
            Until(MatchPhase.MatchEnd);yield return null;
            Assert.IsTrue(runner.World.InResultsSpace);Assert.IsTrue(practice.InResults,"결과 공간도 같은 연습 세션");
            int unlock=runner.World.FreeSpaceUnlockTick;
            int start=unlock-Mathf.RoundToInt(PracticeSession.DevolveSeconds*SimConfig.TickRate);
            while(runner.World.State.Match.PhaseTick<start-2)runner.StepOnce();
            yield return null;yield return null;
            Assert.IsInstanceOf<PracticeBot>(runner.PracticeOpponent,"결과 발표 동안은 봇");
            Assert.AreEqual(palette.p2Body,palette.FighterBody(1),"결과 발표 동안은 실제 P2 색");Assert.AreEqual(1f,view.EyeShow);
            int drained=start+Mathf.CeilToInt(PracticeSession.DrainSeconds*SimConfig.TickRate)+1;
            while(runner.World.State.Match.PhaseTick<drained){runner.StepOnce();yield return null;}
            Assert.AreEqual(PaletteAsset.FrontendDefaults.PracticeOpponent,palette.FighterBody(1),"P2 색이 빠져 회색");
            Assert.That(view.Rise,Is.LessThan(.05f));Assert.That(view.EyeShow,Is.GreaterThan(.5f),"색이 다 빠진 뒤에 눈이 감긴다");
            Assert.IsInstanceOf<PracticeBot>(runner.PracticeOpponent,"연출 동안은 아직 봇(조작 잠금이라 움직이지 않는다)");
            uint before=runner.World.ComputeChecksum();presenter.RenderFrame();Assert.AreEqual(before,runner.World.ComputeChecksum(),"연출은 시뮬레이션을 바꾸지 않는다");
            while(runner.World.State.Match.PhaseTick<unlock){runner.StepOnce();yield return null;}
            yield return null;
            Assert.IsNotInstanceOf<PracticeBot>(runner.PracticeOpponent,"조작이 풀리면 더미");
            Assert.AreEqual(0f,view.EyeShow,1e-4f,"눈이 사라졌다");
            Assert.AreEqual(PaletteAsset.FrontendDefaults.PracticeOpponent,palette.FighterBody(1));
            Assert.AreEqual(FrontendController.PracticeDummyName,presenter.PlayerName(1));
            // 재대전 난이도 고르기(2026-12-07): 더미가 다시 깨어나 봇으로 진화하고(제자리 점프·번쩍임), 확정하면 입력을 비운 채 기존 준비로 간다.
            Assert.IsTrue(practice.BeginResultsChoice(),"결과 공간의 재대전도 난이도 고르기부터");
            Assert.IsTrue(practice.Choosing);Assert.IsTrue(runner.PracticeInputHeld,"결과 공간에서도 고르는 동안 입력을 비운다");
            float shownBy=Time.realtimeSinceStartup+3f;
            while(!practice.ChoiceShown&&Time.realtimeSinceStartup<shownBy) yield return null;
            Assert.IsTrue(practice.ChoiceShown,"결과 공간의 고르기 줄");
            yield return null;
            Assert.AreEqual(palette.p2Body,palette.FighterBody(1),"다시 봇으로 진화했다");Assert.AreEqual(1f,view.EyeShow,"다시 깨어난다");
            Assert.AreEqual(Localization.T(FrontendController.PracticeBotName),presenter.PlayerName(1),"고르는 동안은 난이도 없는 이름");
            // 줄이 뜬 뒤의 취소는 바로: 색이 빠져 더미로 돌아간다. 다시 열 수 있다.
            Assert.IsTrue(practice.CancelChoice());Assert.IsFalse(practice.Choosing);Assert.IsFalse(runner.PracticeInputHeld);
            yield return null;
            Assert.AreEqual(PaletteAsset.FrontendDefaults.PracticeOpponent,palette.FighterBody(1),"취소하면 회색 더미로");
            Assert.AreEqual(FrontendController.PracticeDummyName,presenter.PlayerName(1));
            Assert.IsTrue(practice.BeginResultsChoice());
            shownBy=Time.realtimeSinceStartup+3f;
            while(!practice.ChoiceShown&&Time.realtimeSinceStartup<shownBy) yield return null;
            Assert.IsTrue(practice.ChoiceShown);
            practice.SelectPick(0);Assert.AreEqual(BotDifficulty.Easy,practice.Pick);
            Assert.IsTrue(practice.ConfirmChoice());
            Assert.IsTrue(practice.ResultsConfirmed);Assert.IsTrue(runner.PracticeInputHeld,"확정 뒤 결과 공간을 떠날 때까지 세워 둔다");
            Assert.AreEqual(BotDifficulty.Easy,practice.Difficulty);
            // 재대전
            Assert.IsTrue(runner.ToggleReady(0));
            for(int i=0;i<10&&runner.World.State.Match.Phase==MatchPhase.MatchEnd;i++)runner.StepOnce();
            Assert.IsTrue(runner.World.State.Match.InOpening,"재대전도 경기 시작 선택부터");
            yield return null;
            Assert.IsInstanceOf<PracticeBot>(runner.PracticeOpponent,"재대전은 봇과 한다");
            Assert.AreEqual(palette.p2Body,palette.FighterBody(1));Assert.AreEqual(1f,view.EyeShow);
            Assert.AreEqual(FrontendController.PracticeBotTitle(BotDifficulty.Easy),presenter.PlayerName(1),"고른 난이도로 재대전");
            Assert.IsFalse(practice.ResultsConfirmed);Assert.IsFalse(runner.PracticeInputHeld,"재대전이 시작되면 입력을 돌려준다");
        }
        [UnityTest]
        public IEnumerator ActualMain_PracticeUsesEveryRegisteredArenaOncePerCycle()
        {
            yield return Load();
            runner.GetComponent<OnlineLobby>().StartPractice();
            Idle();
            var registered = runner.MapCatalog.Maps.Select(map => map.MatchName).ToArray();
            Assert.IsNotEmpty(registered);
            string previous = null;
            for (int cycle = 0; cycle < 2; cycle++)
            {
                var played = new string[registered.Length];
                for (int round = 0; round < played.Length; round++)
                {
                    string map = runner.World.Arena.Name;
                    if (played.Length > 1) Assert.AreNotEqual(previous, map);
                    previous = played[round] = map;
                    runner.World.State.Match.SetPhase(MatchPhase.RoundTransition);
                    runner.StepOnce();
                }
                CollectionAssert.AreEquivalent(registered, played);
            }
        }

        [UnityTest]
        public IEnumerator ActualMain_BoundaryContactCarriesTheFighterColorToTheOuterVignette()
        {
            yield return Load();
            runner.GetComponent<OnlineLobby>().StartPractice();
            var config = runner.World.Config;
            var available = runner.PrepareMatchArenas(config);
            var well = available.Single(arena => arena.Name == "map:f4021ff1d92b524a8ef1dfb4833216b8");
            var arenas = new[] { well }.Concat(available.Skip(SimState.RotationCount(config, available))).ToArray();
            runner.Begin(config, arenas, SimState.CreateMatch(config, arenas, 1u, MatchPhase.Countdown));
            Idle();
            var presenter = runner.GetComponent<MatchPresenter>();
            presenter.ReduceFlash = false;
            presenter.CameraRig.ReduceMotion = false;
            var edge = presenter.GetComponentInChildren<BoundaryView>(true);
            const int outer = BoundaryView.Bands - 1;
            Until(MatchPhase.Fighting);
            AdvanceWithPresentation(presenter, 40);
            Assert.AreSame(well, presenter.BuiltArena);
            AssertOuterDarknessWidth(presenter, "Well arena");
            yield return null;
            Assert.AreEqual(FrontendScreen.Hidden, View.Screen);
            yield return new WaitForEndOfFrame();
            CaptureEvidence("well-before-contact");

            // 실제 우물 맵의 오른쪽 벽을 뚫고 경계에 닿게 한다.
            bool playedWallBreak = false;
            void RecordWallBreak(AudioClip clip, float gain, float pitch) { if (clip.name == "wallBreak") playedWallBreak = true; }
            presenter.SfxPlayer.Played += RecordWallBreak;
            var thrown = runner.World.State.Fighter0;
            thrown.Position = new Vec2(well.HalfWidth - 1f - config.HalfBody - .6f, 1f);
            thrown.Velocity = new Vec2(config.Combat.Grab.ThrowSpeed, 0f);
            thrown.RestartAction(ActionState.Thrown);
            thrown.HitstopTicks = 0;
            thrown.StunTicks = 45;
            thrown.Grounded = false;
            runner.World.State.Fighter0 = thrown;
            bool broke = false, contacted = false;
            Vector2 contact = Vector2.zero;
            for (int i = 0; i < 24 && !contacted; i++)
            {
                AdvanceWithPresentation(presenter, 1);
                var events = runner.World.Events;
                for (int n = 0; n < events.Count; n++)
                {
                    var e = events[n];
                    if (e.Fighter != 0) continue;
                    if (e.Type == SimEventType.TerrainBreak) broke = true;
                    if (e.Type != SimEventType.BoundaryHit) continue;
                    contacted = true;
                    contact = new Vector2(e.Position.X, e.Position.Y);
                    Assert.Greater(e.Strength, 0f);
                }
            }
            Assert.IsTrue(broke && contacted, "외벽이 깨지고 P1이 경계에 닿는다");
            presenter.SfxPlayer.Played -= RecordWallBreak;
            Assert.IsTrue(playedWallBreak, "벽이 실제로 깨진 충돌에서 파괴음이 재생된다");

            // 처음의 사건 파동이 바깥 구간에서 지나간 뒤에 국소 색만 비교한다.
            AdvanceWithPresentation(presenter, 8);
            int near = edge.NearestVignetteSample(contact + Vector2.up * 1.75f);
            int opposite = edge.NearestVignetteSample(new Vector2(-contact.x, contact.y + 1.75f));
            var player = presenter.Palette.FighterBody(0);
            if (QualitySettings.activeColorSpace == ColorSpace.Linear) player = player.linear;
            float DistanceToPlayer(Color c) => Mathf.Abs(c.r - player.r) + Mathf.Abs(c.g - player.g) + Mathf.Abs(c.b - player.b);
            float outerTint = DistanceToPlayer(edge.BandOuterColor(opposite, outer)) - DistanceToPlayer(edge.BandOuterColor(near, outer));
            float innerTint = DistanceToPlayer(edge.BandOuterColor(opposite, outer - 1)) - DistanceToPlayer(edge.BandOuterColor(near, outer - 1));
            Assert.Greater(outerTint, .005f, "접촉 근처의 화면 끝까지 P1 색이 닿는다");
            Assert.Less(outerTint, innerTint, "가장 바깥 구간에서는 선수 색이 더 옅다");
            yield return new WaitForEndOfFrame();
            CaptureEvidence("arena-boundary-hit");

            // 열린 틈으로 잡힌 P2를 옮긴다. P1은 같은 틱에 아직 경계에 닿지 않는다.
            AdvanceWithPresentation(presenter, SimConfig.TickRate);
            var world = runner.World;
            var holder = world.State.Fighter0;
            var held = world.State.Fighter1;
            held.Position = new Vec2(contact.x - config.HalfBody - .04f, contact.y);
            held.Velocity = Vec2.Zero;
            held.Grounded = false;
            held.RestartAction(ActionState.Held);
            holder.Position = held.Position - new Vec2(config.Movement.BodySize * .86f, 0f);
            holder.Velocity = new Vec2(4f, 0f);
            holder.Grounded = false;
            holder.AttackDir = holder.ThrowDirection = new Vec2(1f, 0f);
            holder.RestartAction(ActionState.Holding);
            world.State.Fighter0 = holder;
            world.State.Fighter1 = held;
            AdvanceWithPresentation(presenter, 1);

            Assert.IsTrue(world.State.Fighter0.InMovementState);
            Assert.AreEqual(holder.Health, world.State.Fighter0.Health);
            Assert.AreEqual(ActionState.Airborne, world.State.Fighter1.Action);
            Assert.AreEqual(held.Health - config.Combat.Rescue.Damage, world.State.Fighter1.Health);
            Assert.AreEqual(-config.Combat.Rescue.InwardSpeed, world.State.Fighter1.Velocity.X, 1e-4f);
            var flash = edge.GetComponentsInChildren<SpriteRenderer>().Single(s => s.name == "Boundary_Flash" && s.enabled);
            var p2 = presenter.Palette.FighterBody(1);
            Assert.AreEqual(new Vector3(p2.r, p2.g, p2.b), new Vector3(flash.color.r, flash.color.g, flash.color.b));
            AdvanceWithPresentation(presenter, 8);
            Assert.AreEqual(holder.Health, world.State.Fighter0.Health);
            Assert.Less(world.State.Fighter1.Position.X, held.Position.X, "경계에서 튕겨 나와 경기장 안쪽으로 이동한다");
            yield return new WaitForEndOfFrame();
            CaptureEvidence("arena-grab-boundary-hit");
            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator ActualMain_BindsSavedUI_LobbyPracticeAndCardAcquisitionReuseObjects()
        {
            yield return Load();using var pointer=PlayModeSceneScope.SuspendPointerInput();
            // 2026-11-17: Main의 카드 선택은 모놀리스 무대다(기존 카드 화면 검사는 정리). 세부 선택 연출은 ActualMain_MonolithPick_*에서 확인한다.
#if UNITY_EDITOR
            var profile=UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.Rendering.VolumeProfile>("Assets/_Project/Prefabs/Frontend/PostFxProfile.asset");
            Assert.True(profile.TryGet<UnityEngine.Rendering.Universal.ChromaticAberration>(out var originalAberration));
            float assetIntensity=originalAberration.intensity.value;
            // 사용자 저장 번쩍임 단계(중이면 세기 0.5, 하 이하면 꺼짐)와 무관하게 원본 프로필이 바뀌지 않는지만 본다.
            var post=runner.GetComponent<MatchPresenter>().PostFx;
            float savedStrength=post.Strength;bool savedReduce=post.ReduceMotion;post.Strength=1f;post.ReduceMotion=false;
            post.Pulse(.6f,.2f);post.Tick(.05f);
            Assert.That(post.Aberration,Is.GreaterThan(.4f));Assert.AreEqual(assetIntensity,originalAberration.intensity.value);post.ResetEffects();
            post.Strength=savedStrength;post.ReduceMotion=savedReduce;
#endif
            var originalObjects=View.GetComponentsInChildren<Transform>(true).ToArray();
            var logo=View.Stage.Find(Knockbox.Presentation.SceneObjectName.Path("Main_and_lobby/Menu/Logo"));var p0=View.Portrait(0);var p1=View.Portrait(1);
            Assert.AreEqual(FrontendScreen.Main,View.Screen);
            Assert.AreEqual(MatchRunner.RegisteredMapsName,runner.ArenaName);
            // 2026-11-16: Main은 결과 공간 맵과 로비 맵을 경기 맵 목록 끝에 붙인다(순환에는 들어가지 않음).
            Assert.NotNull(runner.World.ResultsArena,"Main에는 결과 공간 맵이 연결되어 있어야 함");
            Assert.NotNull(runner.World.LobbyArena,"Main에는 로비 맵이 연결되어 있어야 함");
            Assert.AreEqual(runner.MapCatalog.Maps.Count+2,runner.World.ArenaCount);
            Assert.NotNull(runner.MapCatalog.Find(runner.World.Arena.Name),"현재 경기 맵은 등록된 정의 중 하나여야 함");
            ButtonAt("Main_and_lobby/Menu/Join_room").onClick.Invoke();yield return null;
            Assert.AreEqual(FrontendScreen.Join,View.Screen);Assert.IsTrue(View.CodeInput.gameObject.activeInHierarchy);
            ButtonAt("Main_and_lobby/Room/Back").onClick.Invoke();yield return null;Assert.AreEqual(FrontendScreen.Main,View.Screen);
            // 2026-11-21: 코드 입력에서 연 메인 화면 공간이 닫히는 중에 누른 연습은 다 닫힌 뒤 시작된다.
            ButtonAt("Main_and_lobby/Menu/Practice").onClick.Invoke();
            for(float until=Time.realtimeSinceStartup+2f;View.Screen!=FrontendScreen.Hidden&&Time.realtimeSinceStartup<until;)yield return null;
            Idle();yield return null;
            // 2026-11-17: 연습·재시작·온라인 경기는 VS 소개 없이 바로 경기 맵 재구성과 3·2·1·GO로 시작한다.
            Assert.AreEqual(FrontendScreen.Hidden,View.Screen);Assert.AreEqual(0,View.IntroRevealTick);
            for(int i=0;i<80;i++)runner.StepOnce();yield return null;
            for(int r=0;r<2;r++)
            {
                Until(MatchPhase.Fighting);runner.World.State.Fighter0.Health=0;runner.StepOnce();
                Until(r==0?MatchPhase.RoundTransition:MatchPhase.SetPick);
            }
            yield return null;
            Assert.AreEqual(FrontendScreen.Hidden,View.Screen,"카드 선택은 경기 화면 위 모놀리스 무대");
            Assert.AreSame(p0,View.Portrait(0));Assert.AreSame(p1,View.Portrait(1));
            // 후보 순서는 선수별 뽑기로 섞인다(2026-12-05). 셋째 후보의 카드를 상태에서 읽는다.
            int chosenCard=PickOption.AugmentOf(runner.World.State.Match.GetOption(2));
            controller.ChooseCard(2);controller.ChooseCard(0);
            runner.StepOnce();runner.StepOnce();yield return null;
            Assert.AreEqual(2,runner.World.State.Fighter0.Augments.Count,"경기 시작 선택 1장 + 세트 패배 1장");Assert.AreEqual(chosenCard,runner.World.State.Fighter0.Augments.Get(1));
            Until(MatchPhase.Fighting);yield return null;
            Assert.AreEqual(FrontendScreen.Hidden,View.Screen);Assert.AreEqual(1,runner.World.State.Match.SetScore1);
            Assert.AreSame(logo,View.Stage.Find(Knockbox.Presentation.SceneObjectName.Path("Main_and_lobby/Menu/Logo")));
            var after=View.GetComponentsInChildren<Transform>(true);
            foreach(var item in originalObjects)Assert.Contains(item,after,"Every authored UI object is reused.");
            foreach(var added in after.Except(originalObjects))Assert.IsTrue((added.name.EndsWith("Input Caret") || added.name.EndsWith("Input_Caret")),"Only Unity's InputField caret may be created: "+added.name);
            LogAssert.NoUnexpectedReceived();
        }
        [UnityTest]
        public IEnumerator ActualMain_MonolithPick_LoserFacesMonoliths_ClickAcquiresCard_ThenArenaReturns([Values(0,1)] int picker)
        {
            yield return Load();using var pointer=PlayModeSceneScope.SuspendPointerInput();
            var presenter=runner.GetComponent<MatchPresenter>();var stage=presenter.CardPickStage;
            Assert.NotNull(stage,"Main에 모놀리스 선택 무대가 배치되어 있어야 함");Assert.IsTrue(stage.UsesMonoliths);
            var catalog=stage.Catalog;Assert.NotNull(catalog);
            ButtonAt("Main_and_lobby/Menu/Practice").onClick.Invoke();Idle();yield return null;
            for(int i=0;i<80;i++)runner.StepOnce();yield return null;
            for(int r=0;r<2;r++)
            {
                Until(MatchPhase.Fighting);
                if(picker==0)runner.World.State.Fighter0.Health=0;else runner.World.State.Fighter1.Health=0;
                runner.StepOnce();Until(r==0?MatchPhase.RoundTransition:MatchPhase.SetPick);
            }
            yield return null;yield return new WaitForEndOfFrame();
            var m=runner.World.State.Match;
            Assert.AreEqual(picker,m.Picker);
            // 진입 연출(솟아오름): 시작 직후에는 비석이 땅속에 있고 고를 수 없으며, 선택 중 표시도 아직 없다.
            Assert.IsTrue(stage.Active);Assert.IsFalse(stage.EntranceSettled,"선택 단계 시작은 진입 연출 중");
            for(int i=0;i<stage.MonolithCount;i++)
            {
                Assert.Less(stage.Pose(i).offsetY+stage.Monolith(i).Height,0,"비석은 아직 땅속");
                Assert.IsFalse(stage.Monolith(i).Hit.interactable,"솟는 동안은 고를 수 없다");
            }
            Assert.IsFalse(stage.Banner.Visible,"선택 중 표시는 비석이 다 선 뒤에 튀어나온다");
            uint beforeEntrance=runner.World.ComputeChecksum();presenter.RenderFrame();Assert.AreEqual(beforeEntrance,runner.World.ComputeChecksum(),"진입 연출은 시뮬레이션을 바꾸지 않는다");
            // 승자 화면 전송 경로(실제 온라인에서는 Fusion 비신뢰 RPC). 네트워크 없이 같은 규칙 객체를 끼워 넣는다.
            var sentHover=new System.Collections.Generic.List<(ushort round,ushort sequence,sbyte option)>();
            var relay=new Knockbox.Game.Online.CardHoverRelay((r,q,o)=>sentHover.Add((r,q,o)));
            // P2가 고르는 경우는 온라인 상대의 화면으로 본다. 전송 경로가 있으면 연습 봇 고민 연출(2026-12-02) 대신 받은 호버를 보인다.
            if(picker==1)stage.HoverRelay=relay;
            // P1이 고르면 기운이 다 걷힐 때까지, P2(연습 상대 자동 선택 120틱)면 조작 가능해진 뒤 자동 선택 전(110틱)까지 진행한다.
            int entranceTicks=picker==0?Mathf.CeilToInt(stage.Entrance.FinishedAt(stage.MonolithCount)*SimConfig.TickRate)+1:110;
            for(int i=0;i<200&&runner.World.State.Match.PhaseTick<entranceTicks;i++)runner.StepOnce();
            yield return null;yield return new WaitForEndOfFrame();
            m=runner.World.State.Match;Assert.AreEqual(-1,m.PickedAt);
            Assert.IsTrue(stage.EntranceSettled,"진입 연출이 끝나면 고를 수 있다");
            for(int i=0;i<stage.MonolithCount;i++)Assert.AreEqual(0,stage.Pose(i).offsetY,1e-4f,"비석이 바닥에 섰다");
            Assert.AreEqual(FrontendScreen.Hidden,View.Screen,"기존 카드 화면 대신 경기 화면 위의 선택 무대");
            Assert.IsTrue(stage.Active);Assert.AreEqual(picker,stage.Picker);
            Assert.AreSame(stage.Arena,presenter.BuiltArena,"선택 맵을 화면에만 그린다");
            Assert.AreNotSame(stage.Arena,runner.World.Arena,"시뮬레이션의 맵은 그대로");
            float side=picker==0?-1:1;
            Assert.That(presenter.Fighter(picker).transform.localPosition.x*side,Is.GreaterThan(5),"패자는 자기 프로필 쪽에 선다");
            Assert.That(presenter.Fighter(1-picker).transform.localScale.x,Is.LessThan(.01f),"승자는 나오지 않는다");
            var screenOrder=new System.Collections.Generic.List<(float x,int option)>();
            for(int i=0;i<stage.MonolithCount;i++)
            {
                var view=stage.Monolith(i);int option=stage.OptionOf(i);
                Assert.That((view.transform.position.x-presenter.Fighter(picker).transform.position.x)*-side,Is.GreaterThan(8),"모놀리스는 패자의 반대편(패자에게서 떨어진 쪽)");
                Assert.IsTrue(catalog.TryGet(PickOption.AugmentOf(m.GetOption(option)),out var face));
                Assert.AreEqual(face.title,view.Title.text);
                screenOrder.Add((view.transform.position.x,option));
                // 실제 화면 좌표의 UI 레이캐스트가 모놀리스 클릭 영역에 닿는다(앞 화면 UI가 가리지 않음).
                var point=Camera.main.WorldToScreenPoint(view.transform.TransformPoint(new Vector3(0,(view.FaceBottom+view.PanelTop)*.5f,0)));
                var hits=new System.Collections.Generic.List<UnityEngine.EventSystems.RaycastResult>();
                UnityEngine.EventSystems.EventSystem.current.RaycastAll(new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current){position=point},hits);
                Assert.That(hits.Count,Is.GreaterThan(0));Assert.AreSame(view.Hit.gameObject,hits[0].gameObject);
                Assert.AreEqual(picker==runner.LocalPlayerSlot,view.Hit.interactable,"고르는 사람의 화면에서만 클릭");
            }
            CollectionAssert.AreEqual(new[]{0,1,2},screenOrder.OrderBy(o=>o.x).Select(o=>o.option).ToArray(),"화면 왼쪽부터 선택지 순서");
            uint before=runner.World.ComputeChecksum();presenter.RenderFrame();Assert.AreEqual(before,runner.World.ComputeChecksum());
            var banner=stage.Banner;Assert.NotNull(banner);Assert.IsTrue(banner.Visible,"누가 고르는 중인지 표시");
            Assert.AreEqual(presenter.PlayerName(picker)+" 선택 중",banner.Label.text,"닉네임(없으면 P1/P2)이 선택 중 표시에 쓰인다");Assert.AreEqual(presenter.Palette.FighterBody(picker),banner.LabelColor);
            Assert.IsFalse(banner.HasBackgroundPlate,"라벨은 배경 판 없이 글자와 화살표만");Assert.IsTrue(banner.TimerVisible,"남은 초는 라벨 옆 작은 글자");
            var inventory=View.Stage.Find(Knockbox.Presentation.SceneObjectName.Path("Acquired_cards")).gameObject;
            Assert.IsTrue(inventory.activeSelf,"선택 장면에서도 양쪽이 고른 카드 목록(하단)이 보인다");
            Assert.IsTrue(View.Points.Root.gameObject.activeSelf,"선택 장면에서도 상단 승점 표시가 보인다");
            // 고정 광원: 고르는 패자 바로 위(같은 x, 화면 위쪽). 선택 맵 배경과 그림자를 이 위치로 굽는다.
            Assert.That(Mathf.Abs(stage.LightPosition.x-presenter.Fighter(picker).transform.localPosition.x),Is.LessThan(.01f),"광원은 패자와 같은 x");
            Assert.That(stage.LightPosition.y,Is.GreaterThan(9),"광원은 화면 위쪽");
            Assert.AreEqual(stage.MonolithCount,stage.ShadowCount,"비석 셋 모두 그림자를 드리운다");
            Assert.AreSame(presenter.Background.ShadowMaterial,stage.GetComponentInChildren<MeshRenderer>(true).sharedMaterial,"비석 그림자는 경기 그림자와 같은 재질(진하기 0.65)");
            var lightBefore=presenter.Background.BaseLightPosition;
            var offBody=Knockbox.Presentation.PaletteAsset.MonolithDefaults.Body;// 어두워지기 전 돌 색
            // 원근: 가장 높은 비석(앞)보다 낮은 비석(뒤)이 꺼진 상태에서 더 어둡다.
            var byHeight=Enumerable.Range(0,stage.MonolithCount).OrderBy(i=>stage.Monolith(i).Height).ToArray();
            System.Func<Color,float> sum=c=>c.r+c.g+c.b;
            Assert.Less(sum(stage.Monolith(byHeight[0]).BodyColor),sum(stage.Monolith(byHeight[2]).BodyColor),"뒤(낮은) 비석은 앞(높은) 비석보다 어둡다");
            Assert.AreEqual(0,stage.Monolith(byHeight[2]).Depth,1e-5f,"가장 높은 비석은 보정 없음");            for(int i=0;i<stage.MonolithCount;i++){Assert.AreEqual(0,stage.Lit(i));Assert.That(stage.Silhouette(i),Is.GreaterThan(.95f),"처음부터 카드 내용은 어둡게");}
            Assert.That(Vector2.Distance(stage.LightPosition,presenter.Background.BaseLightPosition),Is.LessThan(.01f),"평소에는 위쪽 기준 광원");
            int middle=Enumerable.Range(0,stage.MonolithCount).First(i=>stage.OptionOf(i)==1);
            int rightOf=Enumerable.Range(0,stage.MonolithCount).First(i=>stage.OptionOf(i)==2);
            Assert.AreSame(stage.Monolith(rightOf).Hit,stage.Monolith(middle).Hit.navigation.selectOnRight,"키보드 좌우 이동은 화면 순서");
            stage.HoverRelay=relay;
            uint beforeHover=runner.World.ComputeChecksum();
            // 키보드 선택(=호버)
            UnityEngine.EventSystems.EventSystem.current.SetSelectedGameObject(stage.Monolith(middle).Hit.gameObject);
            yield return new WaitForSecondsRealtime(.7f);yield return new WaitForEndOfFrame();
            if(picker==0)
            {
                Assert.AreEqual(middle,stage.Hovered);Assert.That(stage.Lit(middle),Is.GreaterThan(.95f));
                Assert.That(stage.Monolith(middle).BandScale,Is.GreaterThan(1.05f),"호버한 이름 띠는 커진다");
                for(int i=0;i<stage.MonolithCount;i++)if(i!=middle)
                {
                    Assert.AreEqual(0,stage.Lit(i));Assert.That(stage.Silhouette(i),Is.GreaterThan(.95f),"호버하지 않은 것은 거의 검은 실루엣");
                    var c=stage.Monolith(i).BodyColor;Assert.That(c.r+c.g+c.b,Is.LessThan((offBody.r+offBody.g+offBody.b)*.35f),"어두워지는 폭이 크다");
                }
                Assert.That(stage.Monolith(middle).GlowHeight,Is.GreaterThan(stage.Monolith(middle).Height*.95f),"면과 몸체 발광이 아래에서 위로 다 찼다");
                Assert.AreEqual(presenter.Palette.FighterBody(picker),stage.Monolith(middle).TitleColor,"이름은 고르는 플레이어 색(2026-12-05)");
                Assert.That(Vector2.Distance(presenter.Background.BaseLightPosition,lightBefore),Is.LessThan(.001f),"호버해도 광원은 움직이지 않는다");
                Assert.AreEqual(stage.MonolithCount,stage.ShadowCount,"호버해도 비석 셋 모두 그림자를 드리운다");
                Assert.NotNull(presenter.Fighter(picker).LookTarget,"패자의 눈이 호버를 따라간다");Assert.AreNotEqual(0,presenter.Fighter(picker).StageLean);
                Assert.That(sentHover.Count,Is.GreaterThan(0),"고르는 쪽은 호버를 보낸다");
                Assert.AreEqual(1,sentHover[sentHover.Count-1].option,"모놀리스 칸이 아니라 선택지 번호로 보낸다");Assert.AreEqual(CardPickStage.PickKey(runner.World.State.Tick,runner.World.State.Match.PhaseTick),sentHover[sentHover.Count-1].round,"선택 단계는 시작 틱으로 구분");
                Assert.LessOrEqual(sentHover.Count,1+(int)(.8f/Knockbox.Game.Online.CardHoverRelay.RepeatSeconds)+2,"바뀌지 않으면 0.25초마다만 다시 보낸다");
                Assert.AreEqual(beforeHover,runner.World.ComputeChecksum(),"호버와 전송은 시뮬레이션 상태를 바꾸지 않는다");
                UnityEngine.EventSystems.EventSystem.current.SetSelectedGameObject(null);
                yield return new WaitForSecondsRealtime(.5f);yield return null;
                Assert.AreEqual(-1,stage.Hovered);Assert.That(stage.Lit(middle),Is.LessThan(.05f));Assert.AreEqual(0,stage.Monolith(middle).GlowHeight,"꺼질 때 발광이 빠진다");
                Assert.AreEqual(-1,sentHover[sentHover.Count-1].option,"호버를 떼면 '없음'을 보낸다");
                Assert.That(stage.Silhouette(0)+stage.Silhouette(1)+stage.Silhouette(2),Is.GreaterThan(2.9f),"한 번 호버한 뒤에는 모두 그림만 어두운 상태");
                Assert.IsNull(presenter.Fighter(picker).LookTarget);
            }
            else
            {
                Assert.AreEqual(-1,stage.Hovered,"고르지 않는 쪽 화면에서는 로컬 호버를 받지 않는다");
                Assert.AreEqual(0,stage.Lit(middle));
                Assert.AreEqual(0,sentHover.Count,"내가 고르지 않으면 보내지 않는다");
                // 상대(패자)의 호버를 받으면 승자 화면에도 같은 점등·광원·시선이 나온다.
                ushort sequence=0;
                ushort pickKey=(ushort)CardPickStage.PickKey(runner.World.State.Tick,runner.World.State.Match.PhaseTick);
                for(int i=0;i<5;i++){relay.Receive(pickKey,++sequence,1,Time.realtimeSinceStartupAsDouble);yield return new WaitForSecondsRealtime(.18f);}
                yield return new WaitForEndOfFrame();
                Assert.AreEqual(middle,stage.RemoteHovered);Assert.That(stage.Lit(middle),Is.GreaterThan(.95f));
                for(int i=0;i<stage.MonolithCount;i++)if(i!=middle)Assert.That(stage.Silhouette(i),Is.GreaterThan(.95f));
                Assert.That(Vector2.Distance(presenter.Background.BaseLightPosition,lightBefore),Is.LessThan(.001f),"받은 호버는 점등·어두워짐·눈에만 쓰고 광원은 그대로");
                Assert.AreEqual(stage.MonolithCount,stage.ShadowCount);Assert.NotNull(presenter.Fighter(picker).LookTarget);
                Assert.AreEqual(beforeHover,runner.World.ComputeChecksum(),"받은 호버도 시뮬레이션 상태를 바꾸지 않는다");
                // 소식이 끊기면 0.75초 뒤 호버 없음으로 돌아간다.
                yield return new WaitForSecondsRealtime(1.1f);yield return null;
                Assert.AreEqual(-1,stage.RemoteHovered);Assert.That(stage.Lit(middle),Is.LessThan(.05f));
            }
            if(picker==0)
            {
                Assert.AreEqual(FrontendScreen.Hidden,View.Screen);Assert.IsTrue(stage.Active);
                int target=Enumerable.Range(0,stage.MonolithCount).First(i=>stage.OptionOf(i)==2);
                int other=Enumerable.Range(0,stage.MonolithCount).First(i=>stage.OptionOf(i)==0);
                int targetCard=PickOption.AugmentOf(runner.World.State.Match.GetOption(2));
                stage.Monolith(target).Hit.onClick.Invoke();stage.Monolith(other).Hit.onClick.Invoke();
                runner.StepOnce();runner.StepOnce();yield return null;
                Assert.AreEqual(2,runner.World.State.Fighter0.Augments.Count,"경기 시작 1장 + 이번 1장, 두 번째 클릭은 무시");
                Assert.AreEqual(targetCard,runner.World.State.Fighter0.Augments.Get(1));
                Assert.IsFalse(stage.Monolith(target).Hit.interactable,"확정 뒤에는 다시 고를 수 없음");
                // 확정 연출: 패자가 고른 비석을 내리찍어 땅에 박는다(표시 전용, 시뮬레이션 상태는 그대로).
                int pickedAt=runner.World.State.Match.PickedAt;
                int hold=runner.World.Config.Match.PickHoldTicks;
                var timing=stage.Confirm;Assert.NotNull(timing,"확정되면 고른 비석으로 시간표를 만든다");
                int landed=Mathf.CeilToInt(timing.FloorTime*60)+1;// 비석이 바닥 끝까지 박히고 패자가 착지한 직후
                for(int i=0;i<hold&&runner.World.State.Match.PhaseTick-pickedAt<landed;i++)runner.StepOnce();
                yield return null;yield return new WaitForEndOfFrame();
                Assert.AreEqual(target,stage.ConfirmedMonolith,"고른 비석에 확정 연출");
                Assert.Less(stage.Pose(target).offsetY,-1f,"내리찍힌 비석이 땅에 박힌다");
                Assert.AreEqual(0,stage.Pose(other).offsetY,1e-4f,"고르지 않은 비석은 그대로");
                uint confirmBefore=runner.World.ComputeChecksum();presenter.RenderFrame();Assert.AreEqual(confirmBefore,runner.World.ComputeChecksum());
                yield return null;// 다음 단계 판정이 LateUpdate(화면 처리) 순서와 맞도록 한 프레임 넘긴다.
            }
            else
            {
                // 연습 상대(P2)는 기존 자동 선택으로 고른다. 내 화면에서는 클릭할 수 없다.
                for(int i=0;i<240&&runner.World.State.Match.PickedAt<0;i++)runner.StepOnce();
                yield return null;
                Assert.AreEqual(2,runner.World.State.Match.Picks1,"경기 시작 1장 + 이번 1장");Assert.AreEqual(2,runner.World.State.Fighter1.Augments.Count);
            }
            Until(MatchPhase.Fighting);yield return null;
            Assert.IsFalse(stage.Active);Assert.IsFalse(stage.Monolith(0).gameObject.activeInHierarchy);
            Assert.AreSame(runner.World.Arena,presenter.BuiltArena,"다음 라운드는 경기 맵으로 재구성");
            Assert.AreEqual(FrontendScreen.Hidden,View.Screen);
            Assert.That(presenter.Fighter(1-picker).transform.localScale.x,Is.GreaterThan(.99f));
            Assert.IsTrue(inventory.activeSelf,"경기로 돌아오면 보유 카드 표시를 되살린다");Assert.IsFalse(banner.Visible);
            Assert.IsNull(presenter.Fighter(picker).LookTarget);Assert.AreEqual(0,presenter.Fighter(picker).StageBreath);
            LogAssert.NoUnexpectedReceived();
        }
        [UnityTest]
        public IEnumerator ActualMain_PracticeMonolithCheat_RerollsChosenSlotWithRarityAndPattern()
        {
            // 연습 모놀리스 치트(2026-12-05): 내가 고르는 화면에서만 1·2·3 다시 뽑기, 4·5·6 등급, 7·8·9 무늬.
            yield return Load();using var pointer=PlayModeSceneScope.SuspendPointerInput();
            var presenter=runner.GetComponent<MatchPresenter>();var stage=presenter.CardPickStage;
            var hotkeys=runner.GetComponent<DebugHotkeys>();
            Assert.NotNull(hotkeys,"Main의 디버그 단축키");
            ButtonAt("Main_and_lobby/Menu/Practice").onClick.Invoke();Idle();yield return null;
            for(int i=0;i<80;i++)runner.StepOnce();yield return null;
            for(int r=0;r<2;r++)
            {
                Until(MatchPhase.Fighting);
                runner.World.State.Fighter0.Health=0;
                runner.StepOnce();Until(r==0?MatchPhase.RoundTransition:MatchPhase.SetPick);
            }
            yield return null;yield return new WaitForEndOfFrame();
            Assert.AreEqual(0,runner.World.State.Match.Picker,"P1이 세트를 져서 고른다");
            Assert.IsFalse(hotkeys.PracticeReroll(0),"비석이 다 서기 전에는 치트가 닫혀 있다");
            int entranceTicks=Mathf.CeilToInt(stage.Entrance.FinishedAt(stage.MonolithCount)*SimConfig.TickRate)+1;
            for(int i=0;i<300&&runner.World.State.Match.PhaseTick<entranceTicks;i++)runner.StepOnce();
            yield return null;yield return new WaitForEndOfFrame();
            Assert.IsTrue(hotkeys.PracticeCheatOpen(out _),"연습에서 내가 고르는 화면");
            var before=runner.World.State.Match;
            hotkeys.SetPracticeCheat(AugmentRarity.Legendary,Knockbox.Game.Cards.CardActivation.WhileCondition);
            Assert.IsTrue(hotkeys.PracticeReroll(1));
            int middle=Enumerable.Range(0,stage.MonolithCount).First(i=>stage.OptionOf(i)==1);
            Assert.AreEqual(AugmentRarity.Legendary,stage.Monolith(middle).Rarity,"정한 등급(카드에 없으면 화면에서만)");
            Assert.AreEqual(Knockbox.Game.Cards.CardActivation.WhileCondition,stage.Monolith(middle).Activation,"정한 무늬");
            var after=runner.World.State.Match;
            Assert.AreEqual(before.GetOption(0),after.GetOption(0),"다른 비석은 그대로");Assert.AreEqual(before.GetOption(2),after.GetOption(2));
            Assert.AreEqual(3,new[]{after.Option0,after.Option1,after.Option2}.Distinct().Count(),"다른 비석과 겹치지 않는다");
            int left=Enumerable.Range(0,stage.MonolithCount).First(i=>stage.OptionOf(i)==0);
            var leftActivation=stage.Monolith(left).Activation;
            hotkeys.SetPracticeCheat(null,Knockbox.Game.Cards.CardActivation.Always);
            Assert.IsTrue(hotkeys.PracticeReroll(0));
            // 2026-12-09부터 파워업 카드 등급이 Notion 기준(일반·희귀·전설)이라 바뀐 카드의 설정 등급과 비교한다.
            Assert.IsTrue(Augments.TryGet(runner.World.Config,PickOption.AugmentOf(runner.World.State.Match.GetOption(0)),out var leftCard));
            Assert.AreEqual(leftCard.Rarity,stage.Monolith(left).Rarity,"무작위 등급이면 카드의 실제 등급");
            Assert.AreEqual(Knockbox.Game.Cards.CardActivation.Always,stage.Monolith(left).Activation);
            Assert.AreEqual(AugmentRarity.Legendary,stage.Monolith(middle).Rarity,"앞서 바꾼 비석은 그대로");
            hotkeys.SetPracticeCheat(null,null);
            yield return null;yield return new WaitForEndOfFrame();
            Assert.AreEqual(AugmentRarity.Legendary,stage.Monolith(middle).Rarity,"다음 프레임에도 치트 표시 유지");
            // 2026-12-09: 무늬를 정하지 않으면 무작위가 아니라 카드의 발동 방식 그대로.
            Assert.IsTrue(hotkeys.PracticeReroll(0));
            Assert.IsTrue(stage.Catalog.TryGet(PickOption.AugmentOf(runner.World.State.Match.GetOption(0)),out var leftFace));
            Assert.AreEqual(leftFace.activation,stage.Monolith(left).Activation,"정하지 않은 무늬는 카드의 발동 방식");
            // 0번: 선택 시간 멈춤. 켜 두면 남은 시간(PhaseTick)이 흐르지 않고, 끄면 다시 흐른다.
            hotkeys.PracticePickTimerPaused=true;
            int frozen=runner.World.State.Match.PhaseTick;
            for(int i=0;i<runner.World.Config.Match.PickTimeoutTicks+30;i++)runner.StepOnce();
            Assert.AreEqual(frozen,runner.World.State.Match.PhaseTick,"선택 시간이 멈춘다");
            Assert.AreEqual(-1,runner.World.State.Match.PickedAt,"시간 초과 자동 선택이 일어나지 않는다");
            hotkeys.PracticePickTimerPaused=false;
            for(int i=0;i<10;i++)runner.StepOnce();
            Assert.AreEqual(frozen+10,runner.World.State.Match.PhaseTick,"끄면 다시 흐른다");
            hotkeys.PracticePickTimerPaused=true;
            int card=PickOption.AugmentOf(runner.World.State.Match.GetOption(1));
            controller.ChooseCard(1);runner.StepOnce();runner.StepOnce();yield return null;
            Assert.AreEqual(card,runner.World.State.Fighter0.Augments.Get(runner.World.State.Fighter0.Augments.Count-1),"다시 뽑은 카드를 실제로 얻는다");
            Assert.IsFalse(hotkeys.PracticeReroll(0),"고른 뒤에는 치트가 닫힌다");
            int pickedAt=runner.World.State.Match.PickedAt;int phaseTick=runner.World.State.Match.PhaseTick;
            for(int i=0;i<5;i++)runner.StepOnce();
            Assert.AreEqual(phaseTick+5,runner.World.State.Match.PhaseTick,"고른 뒤 확정 연출 시간은 멈춤과 무관하게 흐른다");
            Assert.AreEqual(pickedAt,runner.World.State.Match.PickedAt);
            hotkeys.PracticePickTimerPaused=false;
            Assert.IsFalse(runner.TryPracticeReplaceOption(0,CardCollectionRules.FirstCardId),"확정 뒤에는 선택지를 바꾸지 않는다");
        }

        [UnityTest]
        public IEnumerator ActualMain_PracticeBotPick_GlancesEachMonolith_ThenDwellsAndChoosesAutomaticCard()
        {
            // 연습 대결에서 봇이 고를 때(2026-12-02): 진입이 끝나면 비석을 무작위로 4번(연달아 같은 비석 없음) 0.3~0.6초씩 밝히고,
            // 5번째로 고를 비석에서 5초 머문 뒤 자동 선택과 같은 카드로 확정한다(2026-12-07: 연습 봇이면 봇의 카드 고르기 — 등급·없는 카드 우선).
            yield return Load();using var pointer=PlayModeSceneScope.SuspendPointerInput();
            var presenter=runner.GetComponent<MatchPresenter>();var stage=presenter.CardPickStage;
            Assert.NotNull(stage);Assert.IsTrue(stage.UsesMonoliths);
            ButtonAt("Main_and_lobby/Menu/Practice").onClick.Invoke();Idle();yield return null;
            for(int i=0;i<80;i++)runner.StepOnce();yield return null;
            for(int r=0;r<2;r++)
            {
                Until(MatchPhase.Fighting);
                runner.World.State.Fighter1.Health=0;
                runner.StepOnce();Until(r==0?MatchPhase.RoundTransition:MatchPhase.SetPick);
            }
            yield return null;yield return new WaitForEndOfFrame();
            var m=runner.World.State.Match;
            Assert.AreEqual(1,m.Picker);Assert.IsTrue(stage.Active);Assert.IsNull(stage.HoverRelay,"로컬 연습에는 호버 전송 경로가 없다");
            int final=FrontendInputSource.AutomaticOption(runner.World,runner.PracticeOpponent,1);
            int finalIndex=Enumerable.Range(0,stage.MonolithCount).First(i=>stage.OptionOf(i)==final);
            int used=Enumerable.Range(0,stage.MonolithCount).Count(i=>stage.OptionOf(i)>=0);
            Assert.That(used,Is.GreaterThan(1));
            float settled=stage.Entrance.SettledAt(used);
            int longest=Mathf.CeilToInt((settled+CardPickStage.BotGlanceCount*CardPickStage.BotGlanceMaxSeconds+CardPickStage.BotDwellSeconds)*SimConfig.TickRate);
            Assert.Less(longest+30,runner.World.Config.Match.PickTimeoutTicks,"가장 길게 고민해도 선택 시간 초과 전에 끝난다");
            var seen=new System.Collections.Generic.List<(int index,int tick)>();
            for(int i=0;i<runner.World.Config.Match.PickTimeoutTicks&&runner.World.State.Match.PickedAt<0;i++)
            {
                runner.StepOnce();yield return null;
                if(runner.World.State.Match.PickedAt>=0)break;
                Assert.AreEqual(-1,runner.World.State.Match.PickedAt,"고민하는 동안은 자동 선택(120틱)으로 고르지 않는다");
                int hovered=stage.RemoteHovered;
                if(hovered>=0&&(seen.Count==0||seen[seen.Count-1].index!=hovered))seen.Add((hovered,runner.World.State.Match.PhaseTick));
                if(hovered>=0)Assert.AreEqual(hovered,stage.Hovered,"봇의 호버는 상대 호버처럼 비석을 밝힌다");
            }
            var after=runner.World.State.Match;
            Assert.AreEqual(CardPickStage.BotGlanceCount+1,seen.Count,"무작위 4번(연달아 같은 비석 없음) + 고를 비석 1번");
            Assert.AreEqual(finalIndex,seen[seen.Count-1].index,"5번째로 본 비석을 고른다");
            Assert.AreEqual(Mathf.CeilToInt(settled*SimConfig.TickRate),seen[0].tick,2,"진입이 끝나면 바로 보기 시작한다");
            for(int i=1;i<seen.Count;i++)
                Assert.That(seen[i].tick-seen[i-1].tick,Is.InRange(Mathf.FloorToInt(CardPickStage.BotGlanceMinSeconds*SimConfig.TickRate)-2,
                    Mathf.CeilToInt(CardPickStage.BotGlanceMaxSeconds*SimConfig.TickRate)+2),"한 비석을 0.3~0.6초 본다");
            Assert.AreEqual(CardPickStage.BotDwellSeconds*SimConfig.TickRate,after.PickedAt-seen[seen.Count-1].tick,3,"고를 비석에서 5초 머문 뒤 확정(대체 자동 선택 전)");
            Assert.AreEqual(2,after.Picks1,"경기 시작 1장 + 이번 1장");Assert.AreEqual(2,runner.World.State.Fighter1.Augments.Count);
            Assert.AreEqual(PickOption.AugmentOf(m.GetOption(final)),runner.World.State.Fighter1.Augments.Get(1),"자동 선택(봇의 카드 고르기)과 같은 카드");
            LogAssert.NoUnexpectedReceived();
        }
        [UnityTest]
        public IEnumerator ActualMain_GrabMissThenCatchAndThrowPlayTheirOwnSounds()
        {
            yield return Load();
            runner.GetComponent<OnlineLobby>().StartPractice();
            var arena = ArenaFiles.LoadByName(MatchRunner.BrawlArenaName);
            var config = runner.World.Config;
            var available = runner.PrepareMatchArenas(config);
            var arenas = new[] { arena }.Concat(available.Skip(SimState.RotationCount(config, available))).ToArray();
            float floor = arena.SpawnFoot0.Y + config.HalfBody;
            runner.Begin(config, arenas, SimState.CreateRound(config, arena, 1,
                new Vec2(-2, floor), new Vec2(4, floor), MatchPhase.Fighting));
            Idle();
            runner.InputDelayTicks = 0;
            var release = new InputFrame(0, 0, InputButtons.None, AimDirections.Encode(0));
            var frames = Enumerable.Repeat(release, 110).ToArray();
            var grab = new InputFrame(0, 0, InputButtons.Grab, AimDirections.Encode(0));
            for (int i = 0; i < 3; i++) frames[i] = frames[70 + i] = grab;
            frames[99] = grab; // 잡힌 뒤 다시 좌클릭하면 던진다.
            runner.Player1Input = new FrameArrayInputSource(frames);
            runner.Player2Input = new IdleInputSource();
            var presenter = runner.GetComponent<MatchPresenter>();
            var clips = new System.Collections.Generic.List<string>();
            void Record(AudioClip clip, float gain, float pitch) => clips.Add(clip.name);
            presenter.SfxPlayer.Played += Record;
            try
            {
                AdvanceWithPresentation(presenter, 1);
                Assert.AreEqual(ActionState.GripReady, runner.World.State.Fighter0.Action);
                AdvanceWithPresentation(presenter, 3);
                Assert.AreEqual(ActionState.Grab, runner.World.State.Fighter0.Action);
                AdvanceWithPresentation(presenter, 61);
                CollectionAssert.DoesNotContain(clips, "grab", "상대가 닿지 않은 잡기");
                yield return null;
                runner.World.State.Fighter1.Position = runner.World.State.Fighter0.Position + new Vec2(1.1f, 0);
                AdvanceWithPresentation(presenter, 30);
                Assert.AreEqual(ActionState.Holding, runner.World.State.Fighter0.Action);
                Assert.AreEqual(1, clips.Count(c => c == "grab"));
                AdvanceWithPresentation(presenter, 12);
                Assert.AreEqual(1, clips.Count(c => c == "throw"));

                yield return new WaitForSecondsRealtime(.2f);
                clips.Clear();
                presenter.PresentDisplayEvent(new SimEvent(runner.World.State.Tick, SimEventType.TerrainBump,
                    0, runner.World.State.Fighter0.Position, new Vec2(-1, 0), 12f));
                CollectionAssert.AreEqual(new[] { "guard" }, clips, "일반 벽 접촉에는 접촉음만 재생한다");
            }
            finally { presenter.SfxPlayer.Played -= Record; }
        }

        [UnityTest]
        public IEnumerator ActualMain_IndependentAudioControlsAndRotationAfterMonolith()
        {
            yield return Load();
            using var pointer = PlayModeSceneScope.SuspendPointerInput();
            var presenter = runner.GetComponent<MatchPresenter>();
            ButtonAt("Main_and_lobby/Menu/Options").onClick.Invoke();
            yield return new WaitForSecondsRealtime(.7f);
            var settings = new GameSettings();
            var original = (OptionsSession)typeof(FrontendController).GetField("options", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(controller);
            var content = View.Stage.Find("Main_and_lobby/Options_panel/List/Content");
            var fxInput = content.Find("Row_volume/Value").GetComponent<InputField>();
            var musicInput = content.Find("Row_music/Value").GetComponent<InputField>();
            // 같은 프레임에 시험 세션을 분리해 사용자의 PlayerPrefs를 쓰지 않는다.
            View.BindOptionsSession(new OptionsSession(settings, presenter));
            float recordedGain = -1f;
            void RecordGain(AudioClip clip, float gain, float pitch) => recordedGain = gain;
            presenter.SfxPlayer.Played += RecordGain;
            try
            {
                var voices = presenter.Music.GetComponents<AudioSource>();
                musicInput.onEndEdit.Invoke("100");
                var menuVoice = voices.First(v => v.clip && v.isPlaying && v.volume > 0f);
                float fullMusic = menuVoice.volume;
                fxInput.onEndEdit.Invoke("50"); musicInput.onEndEdit.Invoke("50");
                Assert.That(menuVoice.volume, Is.EqualTo(.2f * fullMusic).Within(.00001f));
                Assert.IsTrue(voices.Where(v => v.priority == 128).All(v => Mathf.Abs(v.volume - .2f) < .00001f));
                fxInput.onEndEdit.Invoke("0");
                musicInput.onEndEdit.Invoke("73");
                Assert.AreEqual(0, settings.Volume);
                Assert.AreEqual(.73f, settings.MusicVolume, .001f);
                Assert.IsTrue(voices.Any(v => v.clip && v.isPlaying && v.volume > 0f), "효과음 0에서도 메뉴 음악을 들을 수 있다");
                Assert.IsTrue(voices.Where(v => v.priority == 128).All(v => v.volume == 0f));
                Assert.IsTrue(presenter.SfxPlayer.Play(Sfx.UiError, .5f));
                Assert.AreEqual(0f, recordedGain, "녹화용 재생 알림에도 음소거를 반영한다");
                fxInput.onEndEdit.Invoke("61");
                musicInput.onEndEdit.Invoke("0");
                Assert.IsTrue(voices.Where(v => v.clip).All(v => v.volume == 0f));
                float fxGain = GameSettings.GainAtVolume(.61f);
                Assert.IsTrue(voices.Where(v => v.priority == 128).All(v => Mathf.Abs(v.volume - fxGain) < .001f));
                Assert.IsTrue(presenter.SfxPlayer.Play(Sfx.FragPick, .4f));
                Assert.AreEqual(.4f * SfxMaster.Gain * fxGain, recordedGain, .0001f);
                presenter.PresentDisplayEvent(new SimEvent { Type = SimEventType.Jump, Fighter = 0 });
                Assert.AreEqual(.63f * SfxMaster.Gain * fxGain, recordedGain, .0001f);
            }
            finally
            {
                presenter.SfxPlayer.Played -= RecordGain;
                View.BindOptionsSession(original);
            }
            settings.ResetSound();
            settings.ApplyEffects(presenter);
            using var battleMusic = new BattleMusicFixture(presenter.Music);
            View.Stage.Find("Menu_esc_back").GetComponent<Button>().onClick.Invoke();
            yield return null;
            ButtonAt("Main_and_lobby/Menu/Practice").onClick.Invoke();
            Idle(); yield return null;
            Until(MatchPhase.Fighting);
            yield return null; yield return new WaitForSecondsRealtime(.75f);
            var music = presenter.Music.GetComponents<AudioSource>();
            var action = music.Single(v => battleMusic.Slots.Contains(v.clip) && v.isPlaying && v.volume > 0f);
            var firstClip = action.clip;
            var calm = music.Single(v => v.clip && v.clip.name == "SingularityCalm" && v.isPlaying);
            Assert.Greater(action.volume, 0f);
            Assert.AreEqual(0f, calm.volume);
            int before = action.timeSamples;
            for (int round = 0; round < 2; round++)
            {
                Until(MatchPhase.Fighting);
                runner.World.State.Fighter0.Health = 0;
                runner.StepOnce();
                Until(round == 0 ? MatchPhase.RoundTransition : MatchPhase.SetPick);
                if (round == 0)
                {
                    yield return null; yield return new WaitForSecondsRealtime(.2f);
                    Assert.AreEqual(firstClip, action.clip);
                    Assert.Greater(action.timeSamples, before, "한 세트의 일반 라운드는 곡이 그대로 이어진다");
                }
            }
            yield return null; yield return new WaitForSecondsRealtime(.7f);
            Assert.AreEqual(0f, action.volume);
            Assert.Greater(calm.volume, 0f);
            Assert.IsFalse(action.isPlaying, "세트 카드에 들어가면 이전 전투곡이 페이드아웃된다");
            Assert.Greater(calm.timeSamples, 0, "모놀리스에서 Calm이 재생된다");
            for (int i = 0; i < 200; i++) runner.StepOnce();
            controller.ChooseCard(0);
            Until(MatchPhase.Fighting);
            yield return null; yield return new WaitForSecondsRealtime(.6f);
            var next = music.Single(v => battleMusic.Slots.Contains(v.clip) && v.isPlaying && v.volume > 0f);
            Assert.AreNotEqual(firstClip, next.clip, "재대결 없이 같은 경기의 다음 GO에서 다른 곡이 시작된다");
            Assert.AreEqual(0f, calm.volume);
            Assert.That(next.time, Is.InRange(0f, 2f));
        }

        static AsyncOperation LaunchMain()
        {
#if UNITY_EDITOR
            return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/_Project/Scenes/Main.unity", new LoadSceneParameters(LoadSceneMode.Single));
#else
            return SceneManager.LoadSceneAsync("Main", LoadSceneMode.Single);
#endif
        }

        [UnityTest]
        public IEnumerator ActualMain_StartupSplashFadesWithMusicAndPlaysOnce()
        {
            yield return LaunchMain();
            yield return null;
            controller = Object.FindFirstObjectByType<FrontendController>();
            var presenter = controller.GetComponent<MatchPresenter>();
            var cover = View.Canvas.transform.Find("Startup_Splash").GetComponent<CanvasGroup>();
            var mark = cover.transform.Find("Team_Logo").GetComponent<Image>();
            var start = ButtonAt("Main_and_lobby/Menu/Start_game");
            Assert.IsTrue(cover.gameObject.activeSelf);
            Assert.AreEqual("Wombat_Splash", mark.sprite.name);
            Assert.AreEqual(1f, cover.alpha);
            int effects = 0;
            void Heard(AudioClip clip, float volume, float pitch) => effects++;
            presenter.SfxPlayer.Played += Heard;
            presenter.Music.SetVolume(.5f);
            var introClip = Resources.Load<AudioClip>("KnockboxMusic/DarkMenuIntro");
            AudioSource intro = null;
            bool peak = false, heardFade = false;
            double deadline = Time.realtimeSinceStartupAsDouble + 8;
            while (cover.gameObject.activeSelf && Time.realtimeSinceStartupAsDouble < deadline)
            {
                Assert.IsFalse(start.IsInteractable());
                if (introClip && !intro)
                    intro = presenter.Music.GetComponents<AudioSource>().FirstOrDefault(v => v.clip == introClip);
                float opacity = mark.canvasRenderer.GetAlpha();
                peak |= opacity > .99f;
                if (!peak && opacity < .9f && intro) Assert.AreEqual(0f, intro.volume);
                if (peak && intro && intro.volume > .001f && intro.volume < .06f) heardFade = true;
                if (cover.alpha < .99f) Assert.AreEqual(0f, opacity, "메뉴가 나타나기 전에 로고가 사라진다");
                yield return null;
            }
            Assert.IsTrue(peak);
            Assert.IsFalse(cover.gameObject.activeSelf);
            Assert.IsTrue(start.IsInteractable());
            Assert.IsTrue(ButtonAt("Main_and_lobby/Menu/Options").IsInteractable());
            Assert.IsTrue(ButtonAt("Main_and_lobby/Menu/Quit").IsInteractable());
            yield return null;
            Assert.AreEqual(0, effects, "로고와 첫 메뉴 등장에는 효과음이 없다");
            presenter.SfxPlayer.Played -= Heard;
            if (introClip)
            {
                Assert.IsTrue(heardFade);
                Assert.Greater(intro.timeSamples, 0);
                int before = intro.timeSamples;
                start.onClick.Invoke();
                yield return new WaitForSecondsRealtime(.1f);
                Assert.IsTrue(View.StartMenuOpen);
                Assert.Greater(intro.timeSamples, before, "게임 시작을 눌러도 같은 음악이 이어진다");
            }
            yield return LaunchMain();
            yield return null;
            controller = Object.FindFirstObjectByType<FrontendController>();
            Assert.IsFalse(View.Canvas.transform.Find("Startup_Splash").gameObject.activeSelf);
            Assert.AreEqual(FrontendScreen.Main, View.Screen);
        }

        [UnityTest]
        public IEnumerator ActualMain_MenuIntroAndBodyLoop()
        {
            yield return Load();
            using var pointer = PlayModeSceneScope.SuspendPointerInput();
            var introClip = Resources.Load<AudioClip>("KnockboxMusic/DarkMenuIntro");
            if (!introClip) Assert.Ignore("Dark Sci Fi 원본을 준비한 PC에서 검사한다.");
            var voices = runner.GetComponent<MatchPresenter>().Music.GetComponents<AudioSource>();
            var intro = voices.Single(v => v.clip == introClip);
            var loop = voices.Single(v => v.clip && v.clip.name == "DarkMenuLoop");
            Assert.IsFalse(intro.loop);
            Assert.IsTrue(loop.loop);
            Assert.AreEqual(512000, introClip.samples);
            Assert.AreEqual(2560000, loop.clip.samples);
            yield return new WaitForSecondsRealtime(introClip.length + .5f);
            Assert.IsFalse(intro.isPlaying);
            Assert.IsTrue(loop.isPlaying);
            Assert.Greater(loop.timeSamples, 0);
            loop.timeSamples = loop.clip.samples - loop.clip.frequency / 5;
            yield return new WaitForSecondsRealtime(.5f);
            Assert.Less(loop.timeSamples, loop.clip.frequency * 2, "메뉴 본문은 도입 없이 반복한다");
        }

        [UnityTest]
        public IEnumerator ActualMain_ShuffleCarriesAcrossDuels()
        {
            yield return Load();
            using var pointer = PlayModeSceneScope.SuspendPointerInput();
            var music = runner.GetComponent<MatchPresenter>().Music;
            var voices = music.GetComponents<AudioSource>();
            using var fixtures = new BattleMusicFixture(music);
            var order = new AudioClip[fixtures.Slots.Length * 2];
            for (int match = 0; match < order.Length; match++)
            {
                ButtonAt("Main_and_lobby/Menu/Practice").onClick.Invoke();
                Idle(); yield return null;
                Until(MatchPhase.Fighting);
                yield return null; yield return new WaitForSecondsRealtime(.7f);
                var combat = voices.Single(v => fixtures.Slots.Contains(v.clip) && v.isPlaying && v.volume > 0f);
                order[match] = combat.clip;
                Assert.IsFalse(combat.loop);
                if (match > 0) Assert.AreNotEqual(order[match - 1], order[match]);
                if (match + 1 < order.Length)
                {
                    runner.GetComponent<OnlineLobby>().CancelAndOpen();
                    yield return null; yield return new WaitForSecondsRealtime(.7f);
                    Assert.AreEqual(FrontendScreen.Main, View.Screen);
                }
            }
            CollectionAssert.AreEquivalent(fixtures.Slots, order.Take(3));
            CollectionAssert.AreEquivalent(fixtures.Slots, order.Skip(3));
        }

        [UnityTest]
        public IEnumerator Music_LongBattleCrossfadesTwoShufflesWithoutRematch()
        {
            var owner = new GameObject("Test_Battle_Playlist");
            try
            {
                var music = owner.AddComponent<MusicPlayer>();
                music.SetScene(MusicScene.Menu);
                using var fixtures = new BattleMusicFixture(music, 1.8f);
                var voices = music.GetComponents<AudioSource>();
                music.SetScene(MusicScene.Battle);
                var reserved = voices.Single(v => v.clip && fixtures.Slots.Contains(v.clip)).clip;
                music.SetScene(MusicScene.Cards); // 예약 시각 전에 카드 화면으로 돌아간 경우
                yield return new WaitForSecondsRealtime(.55f);
                music.SetScene(MusicScene.Battle);
                var heard = new System.Collections.Generic.List<AudioClip>();
                bool overlap = false;
                double deadline = Time.realtimeSinceStartupAsDouble + 18;
                while (heard.Count < 6 && Time.realtimeSinceStartupAsDouble < deadline)
                {
                    yield return null;
                    var playing = voices.Where(v => v.isPlaying && v.volume > .001f && fixtures.Slots.Contains(v.clip))
                        .OrderByDescending(v => v.volume).ToArray();
                    if (playing.Length == 0) continue;
                    overlap |= playing.Length == 2;
                    if (playing[0].clip != heard.LastOrDefault()) heard.Add(playing[0].clip);
                }
                Assert.AreEqual(6, heard.Count);
                Assert.AreEqual(reserved, heard[0], "아직 재생되지 않은 예약은 다음 GO에 유지한다");
                Assert.IsTrue(overlap, "한 곡이 끝날 때 두 전투 소스가 겹쳐야 한다");
                CollectionAssert.AreEquivalent(fixtures.Slots, heard.Take(3));
                CollectionAssert.AreEquivalent(fixtures.Slots, heard.Skip(3));
                Assert.AreNotEqual(heard[2], heard[3], "순서표 경계에서도 같은 곡을 연달아 쓰지 않는다");
            }
            finally { Object.Destroy(owner); }
        }

        [UnityTest]
        public IEnumerator Music_MissingTracksKeepOneCalmVoiceAndSkipEmptySlots()
        {
            var owner = new GameObject("Test_Battle_Music");
            try
            {
                var music = owner.AddComponent<MusicPlayer>();
                music.SetScene(MusicScene.Menu);
                using var fixtures = new BattleMusicFixture(music);
                var only = fixtures.Slots[1];
                System.Array.Clear(fixtures.Slots, 0, fixtures.Slots.Length);
                var voices = music.GetComponents<AudioSource>();
                music.SetScene(MusicScene.Battle);
                yield return new WaitForSecondsRealtime(.6f);
                var calm = voices.Single(v => v.isPlaying && v.volume > 0f);
                Assert.AreEqual("SingularityCalm", calm.clip.name);
                int before = calm.timeSamples;
                music.SetScene(MusicScene.Cards);
                yield return new WaitForSecondsRealtime(.5f);
                Assert.Greater(calm.timeSamples, before);
                Assert.AreEqual(1, voices.Count(v => v.isPlaying && v.volume > 0f));
                fixtures.Slots[1] = only;
                for (int match = 0; match < 2; match++)
                {
                    music.SetScene(MusicScene.Menu);
                    music.SetScene(MusicScene.Battle);
                    yield return new WaitForSecondsRealtime(.6f);
                    Assert.AreEqual(only, voices.Single(v => v.isPlaying && v.volume > 0f).clip);
                }
            }
            finally { Object.Destroy(owner); }
        }

        /// <summary>메인 메뉴 두 쪽(2026-11-16 CP3): 게임 시작·옵션·게임 종료 → 게임 시작 → 방 만들기·코드로 참가·연습·뒤로.</summary>
        [UnityTest]
        public IEnumerator ActualMain_MenuPages_StartOpensRoomChoicesAndBackReturns()
        {
            yield return Load();
            Assert.AreEqual(FrontendScreen.Main,View.Screen);Assert.IsFalse(View.StartMenuOpen);
            var start=ButtonAt("Main_and_lobby/Menu/Start_game");var create=ButtonAt("Main_and_lobby/Menu/Create_room");
            Assert.IsTrue(start.gameObject.activeInHierarchy);Assert.IsTrue(ButtonAt("Main_and_lobby/Menu/Options").gameObject.activeInHierarchy);
            Assert.IsTrue(ButtonAt("Main_and_lobby/Menu/Quit").gameObject.activeInHierarchy);Assert.IsFalse(create.gameObject.activeInHierarchy);
            start.onClick.Invoke();yield return null;
            Assert.IsTrue(View.StartMenuOpen);Assert.IsTrue(create.gameObject.activeInHierarchy);Assert.IsFalse(start.gameObject.activeInHierarchy);
            ButtonAt("Main_and_lobby/Menu/Join_room").onClick.Invoke();yield return null;Assert.AreEqual(FrontendScreen.Join,View.Screen);
            ButtonAt("Main_and_lobby/Room/Back").onClick.Invoke();yield return null;
            Assert.AreEqual(FrontendScreen.Main,View.Screen);Assert.IsTrue(View.StartMenuOpen,"코드 입력에서 돌아오면 게임 시작 메뉴 유지");
            View.Stage.Find("Menu_esc_back").GetComponent<Button>().onClick.Invoke();yield return null;
            Assert.IsFalse(View.StartMenuOpen);Assert.IsTrue(start.gameObject.activeInHierarchy);
            LogAssert.NoUnexpectedReceived();
        }
        [UnityTest]
        public IEnumerator ActualMain_BorderlessDisplayAppliesAndReverts()
        {
            yield return Load();
            using var pointer = PlayModeSceneScope.SuspendPointerInput();
            ButtonAt("Main_and_lobby/Menu/Options").onClick.Invoke();
            yield return null;
            var original = (OptionsSession)typeof(FrontendController).GetField("options", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(controller);
            var initialMode = Screen.fullScreenMode;
            int initialWidth = Screen.width, initialHeight = Screen.height;
            var settings = new GameSettings { DisplayMode = FullScreenMode.Windowed, Width = 1024, Height = 576 };
            var session = new OptionsSession(settings, null);
            View.BindOptionsSession(session);
            var panel = View.Stage.Find("Main_and_lobby/Options_panel");
            var field = panel.Find("List/Content/Row_mode/Field");
            int initialLanguage = Localization.Language;
            try
            {
                settings.ApplyDisplay();
                yield return WaitForDisplayMode(FullScreenMode.Windowed);
                field.GetComponent<Button>().onClick.Invoke();
                yield return null;
                var items = panel.Find("Popover").GetComponentsInChildren<Button>();
                var labels = items.Select(b => b.transform.Find("Value").GetComponent<Text>().text).ToArray();
                CollectionAssert.AreEqual(GameSettings.SupportsExclusiveFullscreen
                    ? new[] { "전체 화면", "테두리 없는 창", "창 모드" } : new[] { "테두리 없는 창", "창 모드" }, labels);
                Assert.Greater(items[System.Array.IndexOf(labels, "창 모드")].transform.Find("Mark").GetComponent<Image>().color.a, 0f);
                items[System.Array.IndexOf(labels, "테두리 없는 창")].onClick.Invoke();
                yield return null;
                Assert.AreEqual(FullScreenMode.Windowed, settings.DisplayMode);
                Assert.AreEqual("테두리 없는 창", field.Find("Value").GetComponent<Text>().text);
                StringAssert.Contains("테두리 없는 창", panel.Find("Apply_bar/Info").GetComponent<Text>().text);
                panel.Find("Apply_bar/Apply").GetComponent<Button>().onClick.Invoke();
                Assert.AreEqual(FullScreenMode.FullScreenWindow, settings.DisplayMode);
                yield return WaitForDisplayMode(FullScreenMode.FullScreenWindow);
                Assert.IsTrue(session.Confirming);
                panel.Find("Apply_bar/Cancel").GetComponent<Button>().onClick.Invoke();
                yield return WaitForDisplayMode(FullScreenMode.Windowed);
                Assert.AreEqual(FullScreenMode.Windowed, settings.DisplayMode);
                Assert.IsFalse(session.Confirming);
                Assert.AreEqual("창 모드", field.Find("Value").GetComponent<Text>().text);

                if (GameSettings.SupportsExclusiveFullscreen)
                {
                    session.ChooseSize(GameSettings.NativeSize);
                    session.ChooseDisplayMode(FullScreenMode.ExclusiveFullScreen);
                    session.ApplyDisplay();
                    yield return WaitForDisplayMode(FullScreenMode.ExclusiveFullScreen);
                    session.Revert();
                    yield return WaitForDisplayMode(FullScreenMode.Windowed);
                }

                Localization.SetLanguage(System.Array.IndexOf(Localization.Codes(), "zh-Hans"));
                field.GetComponent<Button>().onClick.Invoke();
                var translated = panel.Find("Popover").GetComponentsInChildren<Text>().Single(t => t.text == "无边框窗口");
                Assert.AreSame(Resources.Load<Font>(Localization.Current.TextFont), translated.font);
            }
            finally
            {
                Localization.SetLanguage(initialLanguage);
                session.Close();
                View.BindOptionsSession(original);
                if (!Application.isEditor) Screen.SetResolution(initialWidth, initialHeight, initialMode);
            }
        }

        static IEnumerator WaitForDisplayMode(FullScreenMode expected)
        {
            yield return null;
            if (Application.isEditor) yield break;
            float deadline = Time.realtimeSinceStartup + 5f;
            while (Screen.fullScreenMode != expected && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.AreEqual(expected, Screen.fullScreenMode);
        }

        /// <summary>
        /// 옵션(2026-11-30 개편): 메인 → 옵션(묶음 목록·조작 안내 없음) → 미리보기 공간이 열리면 메인 카메라는 테두리 크기 텍스처에 그린다.
        /// 해상도 목록을 열면 경기 구도, Esc 한 번은 목록만 닫고, "[Esc] 뒤로"는 메인으로 돌아가 카메라를 화면으로 되돌린다.
        /// 값(단계·음량·유지)은 사용자 저장 설정을 바꾸므로 누르지 않는다.
        /// </summary>
        [UnityTest]
        public IEnumerator ActualMain_Options_PreviewRendersInFrame_ListOpensGameView_BackReturns()
        {
            yield return Load();using var pointer=PlayModeSceneScope.SuspendPointerInput();
            ButtonAt("Main_and_lobby/Menu/Options").onClick.Invoke();yield return null;
            Assert.AreEqual(FrontendScreen.Options,View.Screen);
            var panel=View.Stage.Find(Knockbox.Presentation.SceneObjectName.Path("Main_and_lobby/Options_panel"));
            foreach(var row in new[]{"Row_mode","Row_resolution","Row_language","Row_volume","Row_shake","Row_flash","Row_keys"})
                Assert.IsTrue(panel.Find("List/Content/"+row).gameObject.activeInHierarchy,row);
            foreach(var group in new[]{"Group_screen","Group_sound","Group_accessibility","Group_controls"})
                Assert.IsNotNull(panel.Find("List/Content/"+group+"/Reset"),group+" 기본값 복원");
            Assert.IsNotNull(panel.Find("List/Content/Group_accessibility/Play"),"접근성 재생은 하나");
            Assert.IsNull(panel.Find("List/Content/Group_screen/Preview"),"화면 묶음에는 미리보기 버튼이 없다(해상도 목록이 경기 구도를 연다)");
            Assert.IsNotNull(panel.Find("List/Content/Group_sound/Play"),"소리 묶음의 효과음 재생");
            Assert.IsNotNull(panel.Find("List/Content/Row_volume/Value").GetComponent<InputField>(),"숫자를 눌러 0~100 입력");
            Assert.IsNotNull(panel.Find("List/Content/Row_volume/Gauge/Block_9"),"효과음 10칸");
            Assert.IsNotNull(panel.Find("List/Content/Row_music/Gauge/Block_9"),"배경음 10칸");
            Assert.IsNotNull(panel.Find("List/Content/Row_music/Value").GetComponent<InputField>(),"배경음 숫자 입력");
            Assert.IsNull(panel.Find("List/Content/Row_volume/Gauge/Block_10"));
            Assert.AreEqual(0,panel.Find("List/Content/Row_language").GetSiblingIndex(),"언어는 맨 위 별도 항목");
            Assert.IsNull(panel.Find("Controls_guide"),"조작 안내는 옵션에서 뺐다");
            Assert.AreEqual(4,panel.Find("List/Content/Row_shake/Levels").childCount,"끄기·하·중·상");
            Assert.IsFalse(ButtonAt("Main_and_lobby/Menu/Start_game").gameObject.activeInHierarchy,"옵션 동안 메뉴는 숨김");
            var cam=runner.GetComponent<MatchPresenter>().CameraRig.GetComponent<Camera>();
            for(int i=0;i<120&&!(View.MenuSpaceActive&&cam.targetTexture!=null);i++)yield return null;
            Assert.IsTrue(View.Stage.Find("Menu_esc_back").gameObject.activeInHierarchy,"옵션도 왼쪽 아래 [Esc] 뒤로");
            Assert.IsTrue(View.MenuSpaceActive,"옵션 미리보기 공간");
            Assert.IsNotNull(cam.targetTexture,"미리보기 동안 메인 카메라는 고른 해상도 비율의 텍스처에 그린다");
            var frame=(RectTransform)panel.Find("Preview/Frame_clip/Frame_view");
            Assert.AreEqual(frame.rect.width/frame.rect.height,cam.aspect,.02f,"카메라 비율 = 테두리 비율");
            Assert.AreSame(cam.targetTexture,frame.GetComponent<RawImage>().texture);

            panel.Find("List/Content/Row_resolution/Field").GetComponent<Button>().onClick.Invoke();yield return null;
            Assert.IsTrue(View.OptionsGameView,"해상도 목록이 열린 동안 경기 구도");
            Assert.IsTrue(panel.Find("Popover").gameObject.activeSelf);
            Assert.Greater(panel.Find("Popover").childCount,1,"해상도 항목");
            Assert.IsTrue(View.OptionsEscape(),"Esc 한 번은 목록만 닫는다");
            Assert.IsFalse(panel.Find("Popover").gameObject.activeSelf);
            Assert.IsFalse(View.OptionsGameView);Assert.AreEqual(FrontendScreen.Options,View.Screen);

            View.Stage.Find("Menu_esc_back").GetComponent<Button>().onClick.Invoke();yield return null;yield return null;
            Assert.AreEqual(FrontendScreen.Main,View.Screen);
            Assert.IsNull(cam.targetTexture,"옵션을 떠나면 카메라는 다시 화면에 그린다");
            Assert.IsFalse(View.MenuSpaceActive,"옵션 공간은 바로 닫힌다");
            LogAssert.NoUnexpectedReceived();
        }
        /// <summary>
        /// 메인 화면(2026-11-21): 게임 시작 → 왼쪽에 실제 로비 공간(혼자 로비 월드, 조작 잠김)이 열리고 선수가 떨어져 착지한다.
        /// 머리 위 이름을 눌러 그 자리에서 고치고(확정·Esc 취소), 뒤로 가면 공간이 닫힌 뒤 숨은 연습 월드로 돌아온다.
        /// 다시 게임 시작 → 연습은 공간이 닫힌 뒤 연습 경기를 시작한다. 닉네임은 독립된 검사 프로필에서 확인한다.
        /// </summary>
        [UnityTest]
        public IEnumerator ActualMain_StartMenuOpensLobbySpace_NicknameEdits_BackAndPracticeLeave()
        {
            yield return Load();using var pointer=PlayModeSceneScope.SuspendPointerInput();
            using (var profile = new NicknameProfile(controller))
            {
                var presenter=runner.GetComponent<MatchPresenter>();
                Assert.IsFalse(View.MenuSpaceActive,"첫 화면에는 공간이 없다");
                ButtonAt("Main_and_lobby/Menu/Start_game").onClick.Invoke();yield return null;yield return null;
                Assert.IsTrue(View.MenuSpaceActive);Assert.IsTrue(runner.World.InLobby);Assert.AreEqual(1,runner.AbsentSlot);
                Assert.AreEqual(FrontendScreen.Main,View.Screen,"메뉴의 혼자 로비는 로비 화면이 아니다");Assert.IsTrue(runner.MenuInputBlocked);
                var space=runner.World;
                yield return new WaitForSecondsRealtime(2.4f);
                Assert.AreSame(space,runner.World,"열려 있는 동안 공간을 다시 만들지 않는다");Assert.IsTrue(space.State.Fighter0.Grounded,"선수가 떨어져 착지");
                var hit=View.Stage.Find("Main_nickname_hit");Assert.IsTrue(hit.gameObject.activeInHierarchy,"이름을 누를 자리");
                var field=View.Stage.Find("Main_nickname_input").GetComponent<InputField>();
                hit.GetComponent<Button>().onClick.Invoke();yield return null;yield return null;
                Assert.IsTrue(field.isFocused);Assert.IsTrue(View.NameInputBusy);
                field.text="검사이름";field.DeactivateInputField();yield return null;
                Assert.AreEqual("검사이름",profile.Reload().Nickname);Assert.AreEqual("검사이름",presenter.PlayerName(0));
                Assert.AreEqual("검사이름",View.Points.Label(0).text,"경기 점수판도 같은 이름");
                hit.GetComponent<Button>().onClick.Invoke();yield return null;yield return null;
                field.text="취소될이름";field.ProcessEvent(Event.KeyboardEvent("escape"));field.DeactivateInputField();yield return null;
                Assert.AreEqual("검사이름",presenter.PlayerName(0),"Esc는 고치기만 취소");Assert.IsTrue(View.StartMenuOpen,"Esc가 메뉴 뒤로로 번지지 않는다");
                View.Stage.Find("Menu_esc_back").GetComponent<Button>().onClick.Invoke();yield return null;
                Assert.IsFalse(View.StartMenuOpen);Assert.AreEqual(FrontendView.SpaceExit.Back,View.CurrentSpaceExit);
                yield return new WaitForSecondsRealtime(.9f);
                Assert.IsFalse(View.MenuSpaceActive);Assert.AreEqual(MatchPhase.Countdown,runner.World.State.Match.Phase);Assert.IsFalse(runner.Running);
                ButtonAt("Main_and_lobby/Menu/Start_game").onClick.Invoke();yield return new WaitForSecondsRealtime(1.2f);
                ButtonAt("Main_and_lobby/Menu/Practice").onClick.Invoke();yield return null;
                Assert.AreEqual(FrontendView.SpaceExit.Practice,View.CurrentSpaceExit);Assert.AreEqual(FrontendScreen.Main,View.Screen);
                yield return new WaitForSecondsRealtime(1.5f);
                Assert.AreEqual(FrontendScreen.Hidden,View.Screen,"공간이 닫힌 뒤 연습");Assert.IsFalse(View.MenuSpaceActive);
                Assert.AreEqual(MatchPhase.Practice,runner.World.State.Match.Phase,"연습 자유 공간(2026-11-30 개편)");Assert.IsTrue(runner.Running);
            }
            LogAssert.NoUnexpectedReceived();
        }
        /// <summary>방장 혼자 로비(2026-11-16 CP3): 로비 맵에서 P1만 떨어져 움직이고, P2 자리는 그리지 않는다.</summary>
        [UnityTest]
        public IEnumerator ActualMain_SoloLobby_HostLandsAloneOnLobbyMap()
        {
            yield return Load();
            var presenter=runner.GetComponent<MatchPresenter>();
            var config=runner.CreateConfig();var arenas=runner.PrepareMatchArenas(config);
            Assert.IsTrue(config.Match.LobbySpace,"Main에는 로비 맵이 연결되어 있어야 함");
            runner.StartSoloLobby(config,arenas,3u);runner.Running=false;runner.MenuInputBlocked=false;
            Assert.AreEqual(1,runner.AbsentSlot);Assert.IsTrue(runner.World.InLobby);
            for(int i=0;i<CardCollectionRules.RebuildTicks/2;i++)runner.StepOnce();
            yield return null;
            AssertBoundaryFollowsFrame(presenter);
            for(int i=0;i<config.Match.ResultsUnlockTick+5;i++)runner.StepOnce();
            yield return null;yield return null;
            Assert.IsFalse(runner.World.State.Fighter0.Arriving,"P1 착지");Assert.IsTrue(runner.World.State.Fighter0.Grounded);
            Assert.AreSame(runner.World.LobbyArena,presenter.BuiltArena,"로비 맵을 그림");
            Assert.That(presenter.Fighter(1).transform.localScale.x,Is.LessThan(.01f),"빈 P2 자리는 그리지 않음");
            Assert.That(presenter.Fighter(0).transform.localScale.x,Is.GreaterThan(.9f));
            LogAssert.NoUnexpectedReceived();
        }
        IEnumerator CheckSoloRoomVignetteBeat(MatchPresenter presenter)
        {
            bool wasRunning = runner.Running;
            bool reducedFlash = presenter.ReduceFlash;
            bool reducedMotion = presenter.CameraRig.ReduceMotion;
            runner.Running = false;
            presenter.ReduceFlash = false;
            presenter.CameraRig.ReduceMotion = false;
            try
            {
                var edge = presenter.GetComponentInChildren<BoundaryView>(true);
                int top = edge.NearestVignetteSample(Vector2.up * presenter.BuiltArena.HalfHeight);
                const int outer = BoundaryView.Bands - 1;
                float OuterAlpha() => edge.BandOuterColor(top, outer).a;
                float InnerAlpha() => edge.BandColor(top, 0).a;
                edge.ReduceMotion = true;
                edge.Tick(0f);
                float outerRest = OuterAlpha(), innerRest = InnerAlpha();
                AdvanceWithPresentation(presenter, 1);
                for (int i = 0; i < 30 && OuterAlpha() > outerRest; i++) AdvanceWithPresentation(presenter, 1);
                Assert.AreEqual(outerRest, OuterAlpha());
                yield return new WaitForEndOfFrame();
                CaptureEvidence("solo-room-beat-01-rest");

                for (int i = 0; i < 70 && OuterAlpha() <= outerRest; i++) AdvanceWithPresentation(presenter, 1);
                Assert.Greater(OuterAlpha(), outerRest);
                Assert.AreEqual(innerRest, InnerAlpha());
                yield return new WaitForEndOfFrame();
                CaptureEvidence("solo-room-beat-02-outside");

                AdvanceWithPresentation(presenter, 10);
                Assert.Greater(InnerAlpha(), innerRest);
                yield return new WaitForEndOfFrame();
                CaptureEvidence("solo-room-beat-03-inside");
                AdvanceWithPresentation(presenter, 18);
                Assert.AreEqual(outerRest, OuterAlpha());
                Assert.AreEqual(innerRest, InnerAlpha());
            }
            finally
            {
                presenter.ReduceFlash = reducedFlash;
                presenter.CameraRig.ReduceMotion = reducedMotion;
                runner.Running = wasRunning;
            }
        }

        /// <summary>
        /// 로비 입장 A안 화면 확인(2026-11-17, 실제 Photon). 실제 Main의 방 만들기로 혼자 로비에 착지한 뒤 손님이 들어와도
        /// 방장 화면은 로비 화면 그대로, 맵 입장 연출(지형 솟음)이 다시 돌지 않고, P1은 한 프레임도 사라지지 않으며 P2만 나타난다.
        /// </summary>
        [UnityTest, Explicit("Uses the locally configured Photon app and two real NetworkRunners.")]
        public IEnumerator ActualMain_OnlineHostLobby_GuestJoinKeepsSceneAndP1()
        {
            yield return Load();
            var presenter=runner.GetComponent<MatchPresenter>();
            var online=runner.GetComponent<OnlineMatch>();var lobby=runner.GetComponent<OnlineLobby>();
            var arenaView=(Knockbox.Presentation.ArenaView)typeof(MatchPresenter).GetField("arenaView",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).GetValue(presenter);
            GameObject guest=null;FusionTransport guestWire=null;
            try
            {
                lobby.CreateRoom();
                double until=Time.realtimeSinceStartupAsDouble+45;
                while(string.IsNullOrEmpty(lobby.RoomCode)&&Time.realtimeSinceStartupAsDouble<until)yield return null;
                Assert.IsFalse(string.IsNullOrEmpty(lobby.RoomCode),"방 생성");
                Assert.IsTrue(runner.InSoloLobby);
                until=Time.realtimeSinceStartupAsDouble+3;
                while(Time.realtimeSinceStartupAsDouble<until)yield return null;
                Assert.IsFalse(runner.World.State.Fighter0.Arriving,"P1 혼자 착지");
                Assert.AreEqual(FrontendScreen.Lobby,View.Screen);
                AssertOuterDarknessWidth(presenter, "Lobby");
                yield return CheckSoloRoomVignetteBeat(presenter);
                int began=0;runner.MatchBegan+=_=>began++;
                // 손님: 방장과 같은 설정·맵(직렬화 값 복사)을 가진 화면 없는 실행기.
                guest=new GameObject("LobbyJoin_Guest");guest.SetActive(false);
                var gr=guest.AddComponent<MatchRunner>();
                JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(runner),gr);
                guest.SetActive(true);gr.FrontendEnabled=true;
                var gm=guest.AddComponent<OnlineMatch>();
                var joining=FusionConnection.JoinAsync(lobby.RoomCode);
                until=Time.realtimeSinceStartupAsDouble+45;
                while(!joining.IsCompleted&&Time.realtimeSinceStartupAsDouble<until)yield return null;
                Assert.IsTrue(joining.IsCompleted&&!joining.IsFaulted,"손님 참가");
                guestWire=joining.Result;
                gm.StartSession(guestWire,false,0);
                float minP1=1,maxP2=0;bool screenKept=true,sceneSettled=true;
                until=Time.realtimeSinceStartupAsDouble+5;
                while(Time.realtimeSinceStartupAsDouble<until&&(gm.Prediction==null||gm.Prediction.Journal.World.State.Tick<150))
                {
                    yield return new WaitForEndOfFrame();
                    Assert.IsFalse(online.Ended,online.Session?.EndDetail);Assert.IsFalse(gm.Ended,gm.Session?.EndDetail);
                    minP1=Mathf.Min(minP1,presenter.Fighter(0).transform.localScale.x);
                    maxP2=Mathf.Max(maxP2,presenter.Fighter(1).transform.localScale.x);
                    screenKept&=View.Screen==FrontendScreen.Lobby;
                    sceneSettled&=arenaView.TransitionSettled;
                }
                Debug.Log($"[Knockbox][test] 로비 입장 화면: began={began} screenKept={screenKept} sceneSettled={sceneSettled} minP1={minP1:0.00} maxP2={maxP2:0.00} carry={online.Prediction?.Journal.Carry.Has} driven={runner.PredictionDriven}");
                Assert.IsNotNull(online.Prediction);Assert.IsTrue(runner.PredictionDriven,"공유 로비로 넘어감");
                Assert.IsTrue(online.Prediction.Journal.Carry.Has,"P1 이어 감");
                Assert.AreEqual(0,began,"방장 월드를 다시 시작하지 않음");
                Assert.IsTrue(screenKept,"방장 화면은 로비 화면 그대로(대기·메뉴 화면을 거치지 않음)");
                Assert.IsTrue(sceneSettled,"맵 입장 연출(지형 솟음)을 다시 돌리지 않음");
                Assert.That(minP1,Is.GreaterThan(.9f),"P1이 사라졌다 다시 나타나지 않음");
                Assert.That(maxP2,Is.GreaterThan(.9f),"P2가 나타남");
                AssertOuterDarknessWidth(presenter, "Shared lobby");
                yield return new WaitForEndOfFrame();
                CaptureEvidence("room-lobby-outer-darkness");
                TestContext.WriteLine($"minP1={minP1:0.00} maxP2={maxP2:0.00} carry=({online.Prediction.Journal.Carry.Position.X:0.00},{online.Prediction.Journal.Carry.Position.Y:0.00})");

                var lobbyArena = presenter.BuiltArena;
                var keyboard = InputSystem.AddDevice<Keyboard>();
                try
                {
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Escape));
                    yield return null; yield return new WaitForEndOfFrame();
                    Assert.AreEqual(FrontendScreen.Main, View.Screen);
                    Assert.AreSame(lobbyArena, presenter.BuiltArena, "Esc 뒤에도 퇴장 중에는 로비 맵을 그린다");
                    yield return new WaitForSecondsRealtime(.10f);
                    AssertBoundaryFollowsFrame(presenter);
                    yield return new WaitForSecondsRealtime(.32f);
                    Assert.AreSame(runner.World.Arena, presenter.BuiltArena);
                    Assert.AreNotSame(lobbyArena, presenter.BuiltArena);
                }
                finally { InputSystem.RemoveDevice(keyboard); }
            }
            finally
            {
                if(guest!=null)Object.Destroy(guest);
                guestWire?.Dispose();
                lobby.CancelAndOpen();
            }
            double cleanup=Time.realtimeSinceStartupAsDouble+10;
            while(Object.FindObjectsByType<Fusion.NetworkRunner>(FindObjectsSortMode.None).Length>0&&Time.realtimeSinceStartupAsDouble<cleanup)yield return null;
        }
        bool PodiumButtonFontRestored()=>ButtonAt("Shared_VS_and_cards/Ready_for_rematch").GetComponentInChildren<Text>(true).text!="O  다시하기";

        [UnityTest, Explicit("Uses the configured Photon app and two real NetworkRunners.")]
        public IEnumerator ActualMain_OnlineHostSurrender_Rematch_ThenHostDeparture() { yield return OnlineEnding(0); }

        [UnityTest, Explicit("Uses the configured Photon app and two real NetworkRunners.")]
        public IEnumerator ActualMain_OnlineGuestSurrender_Rematch_ThenGuestDeparture() { yield return OnlineEnding(1); }

        IEnumerator OnlineEnding(int exitingSlot)
        {
            yield return Load();
            var online=runner.GetComponent<OnlineMatch>();var lobby=runner.GetComponent<OnlineLobby>();
            GameObject guest=null;FusionTransport wire=null;
            try
            {
                lobby.CreateRoom();
                double until=Time.realtimeSinceStartupAsDouble+40;
                while(string.IsNullOrEmpty(lobby.RoomCode)&&Time.realtimeSinceStartupAsDouble<until)yield return null;
                Assert.IsFalse(string.IsNullOrEmpty(lobby.RoomCode));
                guest=new GameObject("Ending_Guest");guest.SetActive(false);
                var gr=guest.AddComponent<MatchRunner>();JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(runner),gr);
                guest.SetActive(true);gr.FrontendEnabled=true;
                var gm=guest.AddComponent<OnlineMatch>();
                var joining=FusionConnection.JoinAsync(lobby.RoomCode);
                until=Time.realtimeSinceStartupAsDouble+40;
                while(!joining.IsCompleted&&Time.realtimeSinceStartupAsDouble<until)yield return null;
                Assert.IsTrue(joining.IsCompleted&&!joining.IsFaulted);wire=joining.Result;gm.StartSession(wire,false,0);
                until=Time.realtimeSinceStartupAsDouble+15;
                while((gm.Prediction==null||gr.FrontendWorld.State.Match.PhaseTick<gr.FrontendWorld.FreeSpaceUnlockTick+5)
                    &&Time.realtimeSinceStartupAsDouble<until)yield return null;
                Assert.IsTrue(runner.ToggleReady(0));Assert.IsTrue(gr.ToggleReady(1));
                until=Time.realtimeSinceStartupAsDouble+15;
                while(gr.FrontendWorld.State.Match.Phase!=MatchPhase.Fighting&&Time.realtimeSinceStartupAsDouble<until)yield return null;
                Assert.AreEqual(MatchPhase.Fighting,gr.FrontendWorld.State.Match.Phase);
                Assert.AreEqual(runner.FrontendWorld.Config.ComputeChecksum(),runner.World.Config.ComputeChecksum(),"이어 간 방장 월드도 합의한 온라인 재대결 설정을 사용한다");
                var presenter = runner.GetComponent<MatchPresenter>();
                var output = presenter.AudioOutput;
                var processedMix = typeof(OutputLimiter).GetField("previousWet", BindingFlags.Instance | BindingFlags.NonPublic);
                yield return new WaitForSecondsRealtime(.55f);
                var battleMusic = presenter.Music.GetComponents<AudioSource>()
                    .Single(s => s.priority == 32 && s.clip && s.isPlaying && s.volume > 0f);
                Assert.IsTrue(battleMusic.clip.name == "SingularityCalm" || BattleMusicFixture.Names.Contains(battleMusic.clip.name));
                int musicPosition = battleMusic.timeSamples;
                Assert.Zero(output.EscapeMenuFocus);
                yield return PressEscape();
                Assert.IsTrue(View.EscapeMenuOpen);
                int tick=gr.FrontendWorld.State.Tick;
                Assert.IsTrue(runner.MenuInputBlocked);Assert.IsFalse(gr.MenuInputBlocked);
                yield return new WaitForSecondsRealtime(.3f);
                Assert.Greater(gr.FrontendWorld.State.Tick,tick+5,"온라인 메뉴는 경기 시간을 멈추지 않는다");
                Assert.AreEqual(1f, output.EscapeMenuFocus);
                Assert.Greater((float)processedMix.GetValue(output), .5f, "실제 리스너의 오디오 콜백에 메뉴 효과가 적용된다");
                Assert.Greater(battleMusic.timeSamples, musicPosition, "Esc 메뉴에서도 전투 음악이 이어진다");
                if (exitingSlot == 0) yield return PressEscape();
                else View.Stage.Find("Escape_menu/Action_0").GetComponent<Button>().onClick.Invoke();
                yield return new WaitForSecondsRealtime(.25f);
                Assert.IsFalse(View.EscapeMenuOpen);
                Assert.Zero(output.EscapeMenuFocus, "Esc와 계속 버튼 모두 원음을 복원한다");
                Assert.Zero((float)processedMix.GetValue(output));
                var leaving=exitingSlot==0?online:gm;
                Assert.IsTrue(leaving.RequestMatchCommand(MatchCommand.Surrender));
                until=Time.realtimeSinceStartupAsDouble+10;
                while(!gr.FrontendWorld.InResultsSpace&&Time.realtimeSinceStartupAsDouble<until)yield return null;
                Assert.IsTrue(gr.FrontendWorld.InResultsSpace);Assert.IsTrue(runner.FrontendWorld.InResultsSpace);
                Assert.AreEqual(1-exitingSlot,SimWorld.ResultsWinner(gr.FrontendWorld.State.Match));
                Assert.AreEqual(runner.FrontendWorld.State.Match.SetScore0,gr.FrontendWorld.State.Match.SetScore0);
                Assert.AreEqual(runner.FrontendWorld.State.Match.SetScore1,gr.FrontendWorld.State.Match.SetScore1);
                until=Time.realtimeSinceStartupAsDouble+8;
                while(gr.FrontendWorld.State.Match.PhaseTick<gr.FrontendWorld.FreeSpaceUnlockTick+5&&Time.realtimeSinceStartupAsDouble<until)yield return null;
                Assert.IsTrue(runner.ToggleReady(0));Assert.IsTrue(gr.ToggleReady(1));
                until=Time.realtimeSinceStartupAsDouble+12;
                while(gr.FrontendWorld.State.Match.Phase!=MatchPhase.Fighting&&Time.realtimeSinceStartupAsDouble<until)yield return null;
                Assert.AreEqual(MatchPhase.Fighting,gr.FrontendWorld.State.Match.Phase);Assert.IsFalse(gr.FrontendWorld.State.Match.Forfeited);
                Assert.IsTrue(leaving.RequestMatchCommand(MatchCommand.Leave));
                until=Time.realtimeSinceStartupAsDouble+6;
                if(exitingSlot==0)
                {
                    while(online.Active&&Time.realtimeSinceStartupAsDouble<until)yield return null;
                    Assert.IsFalse(online.Active,"방장은 상대가 확정 종료 입력을 수신한 뒤 메인으로");
                    Assert.IsTrue(gm.PeerDeparture);StringAssert.Contains("기권승",gm.EndNotice);
                    Assert.AreEqual(5,gr.FrontendWorld.State.Match.SetScore1);
                }
                else
                {
                    while(!gm.DepartureDelivered&&Time.realtimeSinceStartupAsDouble<until)yield return null;
                    Assert.IsTrue(gm.DepartureDelivered);Assert.IsTrue(online.PeerDeparture);
                    Assert.AreEqual(5,runner.FrontendWorld.State.Match.SetScore0);
                    gm.LeaveToPractice();
                    until=Time.realtimeSinceStartupAsDouble+6;
                    while(online.Active&&Time.realtimeSinceStartupAsDouble<until)yield return null;
                    Assert.IsFalse(online.Active,"남은 쪽은 짧은 결과 알림 뒤 메인으로");
                }
            }
            finally { if(guest!=null)Object.Destroy(guest);wire?.Dispose();lobby.CancelAndOpen(); }
            double cleanup=Time.realtimeSinceStartupAsDouble+10;
            while(Object.FindObjectsByType<Fusion.NetworkRunner>(FindObjectsSortMode.None).Length>0&&Time.realtimeSinceStartupAsDouble<cleanup)yield return null;
        }
        /// <summary>결과 공간(2026-11-16 게임 흐름 CP1): 경기 끝 → 결과 공간 맵·낙하·체력바 숨김 → O 토글(연습: 표시 중 다시 누르면 취소) → 새 경기, X → 메인.</summary>
        [UnityTest]
        public IEnumerator ActualMain_ResultsSpace_PodiumReadyToggle_ThenRematchOrX()
        {
            yield return Load();runner.GetComponent<OnlineLobby>().StartPractice();Idle();
            var presenter=runner.GetComponent<MatchPresenter>();
            Assert.NotNull(runner.World.ResultsArena);
            Until(MatchPhase.Fighting);
            yield return null;
            presenter.CameraRig.ResetEffects();
            yield return null;
            AssertOuterDarknessWidth(presenter, "Match");
            void FinishMatch()
            {
                Until(MatchPhase.Fighting);
                runner.World.State.Match.SetScore0=runner.World.Config.Match.SetsToWinMatch-1;
                runner.World.State.Match.Score0=runner.World.Config.Match.RoundsToWinSet-1;
                runner.World.State.Fighter1.Health=0;
                Until(MatchPhase.MatchEnd);
            }
            FinishMatch();yield return null;
            Assert.AreEqual(FrontendScreen.Podium,View.Screen);Assert.IsTrue(runner.World.InResultsSpace);
            for (int i = 0; i < CardCollectionRules.RebuildTicks / 2; i++) runner.StepOnce();
            yield return null;
            Assert.Less(runner.World.State.Match.PhaseTick, runner.World.FreeSpaceUnlockTick);
            AssertBoundaryFollowsFrame(presenter);
            // 결과 발표(2026-11-20)가 끝나 조작이 풀리는 틱(Main은 결과 맵의 unlockTick)까지.
            for(int i=0;i<runner.World.FreeSpaceUnlockTick+5;i++)runner.StepOnce();
            yield return null;yield return null;
            Assert.AreSame(runner.World.Arena,presenter.BuiltArena,"결과 공간 맵을 그림");
            Assert.IsFalse(runner.World.State.Fighter0.Arriving||runner.World.State.Fighter1.Arriving,"두 선수 모두 착지");
            Assert.IsTrue(View.PodiumReadyVisible);
            presenter.CameraRig.ResetEffects();
            yield return null;
            AssertOuterDarknessWidth(presenter, "Results");
            yield return new WaitForEndOfFrame();
            CaptureEvidence("matched-vignette-results");
            // 결과 발표부터 화면의 O/X 대신 머리 위 "[R] 재대전"과 왼쪽 아래 "[Esc] 나가기"를 쓴다. 숨긴 버튼의 처리는 R·Esc와 같으므로 그 이벤트로 부른다.
            var ready=ButtonAt("Shared_VS_and_cards/Ready_for_rematch");
            Assert.IsFalse(ready.gameObject.activeInHierarchy,"결과 발표 화면에는 O 버튼 대신 머리 위 [R] 재대전");
            // 연습: 켠 뒤 짧은 표시 중 다시 누르면 취소된다.
            ready.onClick.Invoke();yield return null;ready.onClick.Invoke();
            yield return new WaitForSecondsRealtime(.75f);for(int i=0;i<5;i++)runner.StepOnce();yield return null;
            Assert.AreEqual(MatchPhase.MatchEnd,runner.World.State.Match.Phase,"취소한 준비는 보내지 않음");
            ready.onClick.Invoke();
            yield return new WaitForSecondsRealtime(.75f);yield return null;for(int i=0;i<3;i++)runner.StepOnce();yield return null;
            Assert.IsTrue(runner.World.State.Match.InOpening,"결과 공간 재대결도 경기 시작 선택부터");Assert.AreEqual(0,runner.World.State.Match.SetScore0);
            Assert.AreNotEqual(FrontendScreen.Podium,View.Screen);
            // 1라운드에 끝난 경기도 재시작하면 등록된 경기 맵으로 시뮬레이션과 화면이 함께 돌아온다(2026-11-16 CP1 버그).
            Assert.AreEqual(1,runner.World.State.Match.Round);
            Assert.AreNotSame(runner.World.ResultsArena,runner.World.Arena);
            Assert.NotNull(runner.MapCatalog.Find(runner.World.Arena.Name),"재경기 맵은 등록 목록의 맵");
            Assert.AreSame(runner.World.ResultsArena, presenter.BuiltArena, "재대전이 확정된 뒤 이전 결과 공간을 퇴장시킨다");
            yield return new WaitForSecondsRealtime(.10f);
            AssertBoundaryFollowsFrame(presenter);
            yield return new WaitForSecondsRealtime(.32f);
            // 퇴장 뒤에는 경기 시작 선택(2026-12-05) 무대가 서고, 두 선수가 고르면 경기 맵으로 다시 그린다.
            Assert.AreSame(presenter.CardPickStage.Arena,presenter.BuiltArena,"결과 공간 퇴장 뒤 경기 시작 선택 무대");
            for(int i=0;i<2000&&runner.World.State.Match.InOpening;i++){ResolveOpening();runner.StepOnce();}
            for(float until=Time.realtimeSinceStartup+3f;presenter.BuiltArena!=runner.World.Arena&&Time.realtimeSinceStartup<until;)yield return null;
            Assert.AreSame(runner.World.Arena,presenter.BuiltArena,"화면도 경기 맵을 다시 그림");
            Assert.IsFalse(ready.gameObject.activeInHierarchy,"결과 공간 버튼은 새 경기로 돌아오면 숨김");
            Assert.AreEqual(PodiumButtonFontRestored(),true,"기존 결과 화면 버튼 글자 크기를 되돌림");
            FinishMatch();for(int i=0;i<runner.World.FreeSpaceUnlockTick+5;i++)runner.StepOnce();
            yield return null;yield return null;
            ButtonAt("Shared_VS_and_cards/Return_to_menu").onClick.Invoke();yield return null;
            Assert.AreEqual(FrontendScreen.Main,View.Screen);
            yield return new WaitForSecondsRealtime(.10f);
            AssertBoundaryFollowsFrame(presenter);
            yield return new WaitForSecondsRealtime(.32f);
            Assert.IsFalse(presenter.GetComponentInChildren<BoundaryView>(true).gameObject.activeInHierarchy);
            LogAssert.NoUnexpectedReceived();
        }
        [UnityTest]
        public IEnumerator SavedSceneUIEdits_SurviveRuntimeMotionAndLobbyRoundTrip()
        {
#if UNITY_EDITOR
            string path=UnityEditor.SessionState.GetString(AuthoredMainProbeSetup.UIKey,"");
            Assert.IsTrue(File.Exists(path),"Persistence fixture must be prepared before Play.");
            yield return Load(path);
#else
            Assert.Ignore("Editor persistence probe.");yield break;
#endif
            using var pointer=PlayModeSceneScope.SuspendPointerInput();
            yield return new WaitForSecondsRealtime(.6f);yield return new WaitForEndOfFrame();
            CaptureEvidence("authored-main-edited-ui");
            var text=View.Stage.Find(Knockbox.Presentation.SceneObjectName.Path("Main_and_lobby/Menu/Logo")).GetComponent<Text>();
            Assert.AreEqual(91,text.fontSize);Assert.That(Vector2.Distance(new Vector2(37,-19),text.rectTransform.anchoredPosition),Is.LessThan(.01f));
            Assert.AreEqual(new Vector2(982,161),text.rectTransform.sizeDelta);Assert.AreEqual(View.Theme.selectedLeft,text.color);
            Assert.AreEqual(Vector3.one*1.1f,text.rectTransform.localScale);Assert.Less(Quaternion.Angle(Quaternion.Euler(0,0,2),text.rectTransform.localRotation),.001f);
            ButtonAt("Main_and_lobby/Menu/Join_room").onClick.Invoke();yield return null;
            ButtonAt("Main_and_lobby/Room/Back").onClick.Invoke();yield return new WaitForSecondsRealtime(.6f);yield return new WaitForEndOfFrame();
            Assert.AreEqual(91,text.fontSize);Assert.That(Vector2.Distance(new Vector2(37,-19),text.rectTransform.anchoredPosition),Is.LessThan(.01f));
            Assert.AreEqual(View.Theme.selectedLeft,text.color);LogAssert.NoUnexpectedReceived();
        }
        [UnityTest]
        public IEnumerator AuthoringTestHandoff_UsesRegisteredTrialInMainWithoutChangingDefault()
        {
#if UNITY_EDITOR
            const string key="Knockbox.MapAuthoring.TestMap";
            const string path="Assets/_Project/Data/Maps/BrawlTrial.asset";
            UnityEditor.SessionState.SetString(key,UnityEditor.AssetDatabase.AssetPathToGUID(path));
            try
            {
                yield return Load();
                Assert.IsTrue(runner.IsAuthoringPreview);Assert.AreEqual("map:brawl-authoring-trial",runner.World.Arena.Name);
                var saved = UnityEditor.AssetDatabase.LoadAssetAtPath<MapDefinition>(path).ToArena();
                Assert.AreEqual(0x483E0206u, saved.ComputeChecksum(), "저장한 원본");
                var expected = TerrainDestruction.PrepareArena(saved, runner.World.Config);
                Assert.AreEqual(expected.ComputeChecksum(), runner.World.Arena.ComputeChecksum(), "Main의 경기와 같은 파괴 지형");
            }
            finally { UnityEditor.SessionState.EraseString(key); }
#else
            Assert.Ignore("Editor map handoff.");yield break;
#endif
        }
        [UnityTest]
        public IEnumerator AuthoringRewardTrial_UsesChosenCopyAndLetsP1Pick()
        {
#if UNITY_EDITOR
            const string key = "Knockbox.MapAuthoring.TestMap";
            string guid = UnityEditor.SessionState.GetString(AuthoredMainProbeSetup.RewardKey, "");
            var reward = UnityEditor.AssetDatabase.LoadAssetAtPath<MapDefinition>(UnityEditor.AssetDatabase.GUIDToAssetPath(guid));
            Assert.IsNotNull(reward);
            UnityEditor.SessionState.SetString(key, guid);
            try
            {
                yield return Load();
                var stage = runner.GetComponent<MatchPresenter>().CardPickStage;
                Assert.AreEqual(MapUsage.Reward, runner.PreviewUsage);
                Assert.AreEqual(MatchPhase.SetPick, runner.World.State.Match.Phase);
                Assert.IsTrue(stage.Active);
                Assert.AreEqual(reward.MatchName, stage.Arena.Name);
                Assert.AreNotEqual(reward.MatchName, runner.World.Arena.Name);
                Assert.AreEqual(0, stage.Picker);
                // 후보 순서는 선수별 뽑기로 섞인다(2026-12-05). 둘째 비석의 카드를 상태에서 읽는다.
                int chosen = PickOption.AugmentOf(runner.World.State.Match.GetOption(1));
                controller.ChooseCard(1);
                runner.StepOnce();
                runner.StepOnce();
                Assert.AreEqual(1, runner.World.State.Fighter0.Augments.Count);
                Assert.AreEqual(chosen, runner.World.State.Fighter0.Augments.Get(0));
            }
            finally { UnityEditor.SessionState.EraseString(key); }
#else
            Assert.Ignore("Editor map handoff.");yield break;
#endif
        }
        [UnityTest]
        public IEnumerator SavedEditedMap_RunsInActualMain_VisibleTerrainEqualsSimulation()
        {
#if UNITY_EDITOR
            yield return Load(UnityEditor.SessionState.GetString(AuthoredMainProbeSetup.MapKey,""));
            uint expected=uint.Parse(UnityEditor.SessionState.GetString(AuthoredMainProbeSetup.HashKey,""),System.Globalization.NumberStyles.HexNumber);
            Assert.AreEqual(expected,runner.World.Arena.ComputeChecksum());Assert.AreNotEqual(0x483E0206u,expected);
            runner.GetComponent<OnlineLobby>().StartPractice();Idle();Until(MatchPhase.Fighting);
            yield return null;yield return new WaitForEndOfFrame();
            var arena=runner.GetComponentInChildren<ArenaView>();var definition=runner.World.Arena;
            var expectedTheme=runner.GetMeta(definition.Name).ResolveTheme(runner.GetComponent<MatchPresenter>().Palette);
            for(int i=0;i<definition.BoxCount;i++)
            {
                // 2026-11-24 리워크 3단계: 아직 쓰지 않은(없어진) 파괴 조각 자리는 지형이 아니며 숨겨 둔다. 실제 지형인 상자는 모두 같은 자리에 그려져야 한다.
                if(definition.IsRemoved(i)){Assert.IsFalse(arena.GetComponentsInChildren<Transform>().Any(t=>t.name=="Terrain_box_"+i+"_"+definition.GetBox(i).Kind),"없어진 조각 자리는 보이지 않는다");continue;}
                var box=definition.GetBox(i);var parent=arena.GetComponentsInChildren<Transform>().First(t=>t.name=="Terrain_box_"+i+"_"+box.Kind);
                var bounds=parent.GetComponentInChildren<SpriteRenderer>().bounds;
                Assert.AreEqual(expectedTheme.terrain,parent.GetComponentInChildren<SpriteRenderer>().color,"저장한 테마가 실제 경기 지형에 적용");
                Assert.AreEqual(box.MinX,bounds.min.x,.00001f);Assert.AreEqual(box.MaxX,bounds.max.x,.00001f);
                Assert.AreEqual(box.MinY,bounds.min.y,.00001f);Assert.AreEqual(box.MaxY,bounds.max.y,.00001f);
            }
            Assert.IsTrue(runner.GetComponent<MatchPresenter>().Hud.GetComponentsInChildren<SpriteRenderer>().Any(s=>s.name=="Bar0Fill"&&s.enabled));
            LogAssert.NoUnexpectedReceived();
#else
            Assert.Ignore("Editor persistence probe.");yield break;
#endif
        }
    }
}
