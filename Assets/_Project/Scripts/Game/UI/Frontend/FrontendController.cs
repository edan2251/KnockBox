using Knockbox.Game.Online;
using Knockbox.Presentation;
using Knockbox.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace Knockbox.Game.UI
{
    /// <summary>로비 상태와 확정된 시뮬레이션을 화면으로 연결한다. 카드 획득·단계 진행은 SimWorld만 결정한다.</summary>
    [DefaultExecutionOrder(100)]
    [RequireComponent(typeof(MatchRunner),typeof(OnlineMatch),typeof(OnlineLobby))]
    public sealed class FrontendController : MonoBehaviour
    {
        [SerializeField] MatchRunner runner;
        [SerializeField] MatchPresenter presenter;
        [SerializeField] OnlineMatch online;
        [SerializeField] OnlineLobby lobby;
        MusicScene scoreScene = MusicScene.Menu;
        bool peerPresent, readySpace;
        int lastReadyMask;
        int arenaBuildBeat = -1;
        string lastRoomError;
        bool joinEntry, createEntry, joinQueued;
        int submittedRound=-1, submittedPicker=-1;
        int shownSlot=-1;
        // 연습은 한 번의 O로 즉시 재시작하므로, 전송 전에 짧게 준비 표시를 보여준다. 온라인은 확정 입력을 그대로 표시한다.
        const float PracticeReadyFeedbackSeconds = .65f;
        SimWorld practiceReadyWorld;
        int practiceReadyRound = -1;
        float practiceReadyAt;
        bool practiceReadySent;
        // 온라인 연결이 끝나면(상대가 나감·끊김·어긋남) 이유를 잠깐 보여준 뒤 메인으로 돌아간다(2026-11-16 게임 흐름 CP2, 시간은 임시값).
        const float EndedNoticeSeconds = 3.5f;
        // 로비에서 끝난 경우(방장이 방을 닫음 등)는 로비 상단에 짧게 알린 뒤 메인으로(2026-11-19).
        const float LobbyEndedNoticeSeconds = 1.6f;
        // 방장 화면: 손님이 로비에서 나가 혼자 기다리게 되면 잠깐 알린다.
        const float PeerLeftNoticeSeconds = 2.4f;
        float peerLeftAt = -10;
        float endedAt = -1;
        bool resultsPreviewPending;
        // 옵션(CP6, 2026-11-30 개편): 메인 메뉴에서 열고 닫는다. 값 변경·화면 적용 확인은 OptionsSession이 맡는다.
        // 옵션 동안에도 메인 화면 공간(혼자 로비 월드)을 열어 오른쪽 미리보기에 그린다.
        bool optionsOpen;
        GameSettings settings;
        OptionsSession options;
        // 메인 화면의 로비 공간(2026-11-21): 게임 시작 메뉴·코드 입력·방 만들기 대기 동안 여는 혼자 로비 월드(기록·전송 없음, 조작 잠김).
        // 방을 만들면 이 월드가 그대로 방장의 혼자 로비가 된다(OnlineMatch가 이어 감). 로비 맵이 없는 설정(Sandbox 등)은 열지 않는다.
        SimWorld spaceWorld;
        bool spaceAvailable;
        // 옵션 미리보기로 연 공간: 옵션을 떠나면 퇴장 연출 없이 바로 닫는다(미리보기 텍스처가 사라진 뒤 장면이 화면 전체로 한 번 보이지 않게).
        bool spaceForOptions;
        // 뒤로로 공간이 닫히는 중에 연습을 누르면(빠른 반복) 다 닫힌 뒤 바로 연습을 시작한다.
        bool practiceQueued;
        // Esc로 멈춘 연습 월드(같은 월드일 때만 Esc로 이어 간다).
        [field: SerializeField] public FrontendView View { get; private set; }
        // 연습 모드(2026-11-30 개편): 연습 상대·체크리스트 진행도·연습 단축키(R 대결, B 봇, T 맵 변경, , . 페이지).
        PracticeSession practice;
        /// <summary>연습 세션(테스트·검수용 읽기).</summary>
        public PracticeSession Practice => practice;
        public static bool UseFrontendForThisRun => !Application.isBatchMode
            && !AutoPlayDebug.HasArg(ReplayCheck.Arg) && !AutoPlayDebug.HasArg("-autobots");
        static bool startupSplashShown;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStartupSplash() => startupSplashShown = false;

        void Start()
        {
            if (!UseFrontendForThisRun) { if(View!=null)View.gameObject.SetActive(false); enabled=false; return; }
            runner ??=GetComponent<MatchRunner>();presenter ??=GetComponent<MatchPresenter>();
            online ??=GetComponent<OnlineMatch>();lobby ??=GetComponent<OnlineLobby>();
            runner.FrontendEnabled=true;
            if(!online.Active) {runner.StartNewMatch();runner.Running=false;runner.MenuInputBlocked=true;}
            if (View != null && View.IsAuthored) View.BindAuthored(runner,presenter);
            else if(gameObject.scene.name=="Main") throw new System.InvalidOperationException("Main requires an authored FrontendView reference.");
            else { View=gameObject.AddComponent<FrontendView>(); View.Build(runner,presenter); }
            View.BindButtonSounds();
            View.CreateRoom+=()=>{joinEntry=false;createEntry=true;lobby.CreateRoom();LeaveSpaceForRoom(FrontendView.SpaceExit.Room);};
            View.OpenJoin+=()=>{joinEntry=true;createEntry=false;};
            View.JoinRoom+=Join;
            View.Practice+=()=>{joinEntry=false;createEntry=false;if(!LeaveSpaceForPractice())lobby.StartPractice();};
            View.Back+=()=>{
#if UNITY_EDITOR
                if (runner.IsAuthoringPreview) { runner.ExitAuthoringPreview(); return; }
#endif
                if (runner.World?.InFreeSpace == true && (View.Screen == FrontendScreen.Lobby || View.Screen == FrontendScreen.Podium))
                    presenter.BeginFreeSpaceExit();
                joinQueued=false;joinEntry=false;createEntry=false;lobby.CancelAndOpen();
            };
            View.CopyCode+=()=>GUIUtility.systemCopyBuffer=lobby.RoomCode;
            View.Rematch+=ReadyForRematch;
            online.ReturnedToSoloLobby+=()=>{peerLeftAt=Time.unscaledTime;presenter.SfxPlayer.Play(Sfx.UiBack, .5f);};
            runner.PointerOverFrontendButton=()=>View.PointerOverPodiumButton() || View.PointerOverEscapeMenu();
            practice=new PracticeSession(runner, presenter.SfxPlayer);
            View.Surrender+=()=>{if(online.Active)online.RequestMatchCommand(MatchCommand.Surrender);else runner.RequestMatchCommand(MatchCommand.Surrender);};
            // 연습 Esc 메뉴(2026-12-09 QA 반영): 봇 대결의 나가기는 결과 처리 없이 자유 연습으로, 자유 연습의 나가기는 지금까지의 Esc처럼 메인으로.
            View.LeaveMatch+=()=>{
                if(online.Active)online.RequestMatchCommand(MatchCommand.Leave);
                else if(practice.Active && !practice.Free) practice.ReturnToFree();
                else if(practice.Active){if(!lobby.IsOpen)lobby.TogglePracticeMenu();}
                else lobby.CancelAndOpen();
            };
            View.Quit+=QuitGame;
            settings=GameSettings.Load();settings.Apply(presenter);
            // 언어(2026-11-30): 설정의 언어로 화면 글자를 바꾼다. 옵션에서 바꾸면 매 프레임 확인해 바로 반영한다.
            Localization.SetLanguage(settings.Language);View.ApplyLanguage();
            options=new OptionsSession(settings,presenter);
            View.Options+=()=>{optionsOpen=true;options.Open();View.BindOptionsSession(options);};
            View.OptionsBack+=OptionsBack;
            View.OptionsPreviewPlay+=PlayOptionsPreview;
            View.NicknameEdited+=value=>{settings.SaveNickname(value);View.Nickname=settings.Nickname;online.LocalName=settings.Nickname;};
            View.Nickname=settings.Nickname;
            spaceAvailable=!runner.IsAuthoringPreview && runner.CreateConfig().Match.LobbySpace;
            presenter.SetDebugLabels(false);
            if(presenter.Help!=null)presenter.Help.Visible=false;
            // 시험할 맵의 용도에 따라 로컬 연습·혼자 로비·P1 카드 선택·P1 승리 결과로 들어간다.
            if(runner.IsAuthoringRehearsal || runner.PreviewUsage==Knockbox.Game.Maps.MapUsage.Lobby)lobby.StartLobbyPreview();
            else if(runner.IsAuthoringPreview)
            {
                lobby.StartPractice();
                resultsPreviewPending=runner.PreviewUsage==Knockbox.Game.Maps.MapUsage.Results;
#if UNITY_EDITOR
                if(runner.PreviewUsage==Knockbox.Game.Maps.MapUsage.Reward)runner.EnterAuthoringRewardPick();
#endif
            }
            else if (!startupSplashShown && View.IsAuthored && !online.Active && lobby.IsOpen
                && gameObject.scene.name == "Main" && gameObject.scene == SceneManager.GetSceneAt(0))
            {
                startupSplashShown = true;
                View.BeginStartupSplash(presenter.Music);
            }
        }

        void Join()
        {
            if(joinQueued || lobby.Busy || online.Active || View.SpaceExiting) return;
            lobby.JoinCode=View.CodeInput.text;
            if (!string.IsNullOrWhiteSpace(lobby.JoinCode))
            {
                presenter.SfxPlayer.Play(Sfx.UiConfirm, .45f);
                LeaveSpaceForRoom(FrontendView.SpaceExit.Join);
            }
            else presenter.SfxPlayer.Play(Sfx.UiError, .5f);
            // 참가는 접속 직후 월드가 교체된다. 방 만들기처럼 도약·낙하를 끝까지 보여준 다음 요청한다.
            joinQueued=View.CurrentSpaceExit==FrontendView.SpaceExit.Join;
            if(!joinQueued) lobby.Join();
        }

        /// <summary>
        /// 방 만들기·참가(2026-11-21 2차): 처음 메인 화면에서 로비로 넘어가던 것처럼 선수가 한 번 튀어 올랐다가 아래로 떨어져 나가고
        /// 넓은 로비 구도로 물러난다. 방 만들기는 이어서 같은 장면에 선수가 다시 떨어지고(방이 열리면 이 월드가 혼자 로비),
        /// 참가는 공유 로비가 장면을 이어 받는다(연결이 안 되면 다시 떨어진다).
        /// </summary>
        void LeaveSpaceForRoom(FrontendView.SpaceExit kind)
        {
            if(spaceWorld==null || runner.World!=spaceWorld || View.SpaceExiting || View.SpaceFighterAway) return;
            View.BeginSpaceExit(kind);
            if(kind==FrontendView.SpaceExit.Join) runner.KeepLobbySceneOnNextBegin=true;
        }

        /// <summary>
        /// 메인 화면 공간 월드의 설정: Main 설정 그대로에 선수가 떨어지기 시작하는 틱만 앞당긴다(2026-11-21: 게임 시작 뒤 캐릭터가 늦게 나옴).
        /// 기록·전송하지 않는 로컬 월드이며, 방장 혼자 로비로 이어질 수 있는 월드(방 만들기 뒤 다시 떨어뜨림·대기 화면)에는 쓰지 않는다.
        /// </summary>
        SimConfig SpaceConfig()
        {
            var config=runner.CreateConfig();
            var match=config.Match;
            match.ResultsDropTick=FrontendView.MenuDropTick;
            return new SimConfig(config.Movement,match,config.Combat,config.Rules,config.Augments);
        }

        /// <summary>같은 로비 장면(이어 간 장면)에 선수만 다시 떨어뜨린다. 기록·전송 없는 로컬 혼자 로비 월드다.</summary>
        void RedropSpace()
        {
            if(runner.PredictionDriven) return;
            // 방 만들기 뒤 다시 떨어뜨린 월드는 방장 혼자 로비로 이어지므로 Main 설정 그대로다.
            var config=runner.CreateConfig();
            runner.KeepLobbySceneOnNextBegin=false;
            runner.StartSoloLobby(config,runner.PrepareMatchArenas(config),(uint)System.Environment.TickCount|1u);
            runner.MarkLobbyContinued(-1);
            spaceWorld=runner.World;
            View.SpaceFighterAway=false;
        }

        /// <summary>게임 시작 메뉴의 연습: 로비 공간이 열려 있으면 로비 → 경기와 같은 퇴장 뒤 연습을 시작한다(그동안 누름은 무시).</summary>
        bool LeaveSpaceForPractice()
        {
            if(View.CurrentSpaceExit==FrontendView.SpaceExit.Back){practiceQueued=true;return true;}
            if(View.SpaceExiting) return true;
            if(spaceWorld==null || runner.World!=spaceWorld) return false;
            View.BeginSpaceExit(FrontendView.SpaceExit.Practice);
            return true;
        }

        /// <summary>
        /// 메인 화면의 로비 공간(2026-11-21): 게임 시작 메뉴·코드 입력·방 만들기 대기에서는 혼자 로비 월드를 열고(바닥·조명·낙하는 로비 입장 연출),
        /// 첫 화면으로 돌아가면 선수가 왼쪽으로 뛰어 나가고 공간이 걷힌 뒤 원래의 숨은 연습 월드로 되돌린다.
        /// 닫는 동안 다시 게임 시작을 누르면 다 닫힌 다음 새로 연다(중복 생성·되감기 없음). 방장이 되면 월드를 넘기고, 손님은 선수만 나간 뒤 공유 로비가 장면을 이어 간다.
        /// </summary>
        void UpdateMenuSpace()
        {
            if(spaceWorld!=null && runner.World!=spaceWorld) ReleaseSpace();
            // 방장: 선수가 다시 떨어진 뒤에는 이 월드가 그대로 혼자 로비다(손님은 공유 로비로 월드가 바뀔 때 놓는다).
            if(spaceWorld!=null && online.Active && online.Session.LocalSlot==0 && !View.SpaceExiting && !View.SpaceFighterAway){ReleaseSpace();return;}
            if(View.SpaceExitFinished)
            {
                var kind=View.CurrentSpaceExit;
                if(kind==FrontendView.SpaceExit.Practice){ReleaseSpace();lobby.StartPractice();return;}
                if(kind==FrontendView.SpaceExit.Back && practiceQueued){ReleaseSpace();lobby.StartPractice();return;}
                if(kind==FrontendView.SpaceExit.Back){ReleaseSpace();runner.StartNewMatch();runner.Running=false;}
                else if(kind==FrontendView.SpaceExit.Room){View.ClearSpaceExit();RedropSpace();}
                else if(kind==FrontendView.SpaceExit.Join)
                {
                    View.ClearSpaceExit();View.SpaceFighterAway=true;
                    if(joinQueued){joinQueued=false;lobby.Join();}
                }
            }
            // 참가가 안 되었으면(코드 오류·연결 실패·돌아가기) 같은 장면에 선수를 다시 떨어뜨린다.
            if(spaceWorld!=null && View.SpaceFighterAway && !online.Active && !lobby.Busy) RedropSpace();
            bool want=spaceAvailable && !online.Active && !lobby.Reopening && lobby.IsOpen
                && ((View.Screen==FrontendScreen.Main && View.StartMenuOpen && !optionsOpen) || View.Screen==FrontendScreen.Join || View.Screen==FrontendScreen.Waiting
                    || (View.Screen==FrontendScreen.Options && optionsOpen));
            if(spaceWorld==null && want && !View.SpaceExiting)
            {
                // 게임 시작 메뉴에서 연 공간만 빨리 떨어지는 설정을 쓴다. 방 만들기 대기·코드 입력에서 연 공간은 방장 혼자 로비로
                // 이어질 수 있으므로 Main 설정 그대로다(온라인으로 이어지는 월드에 다른 설정이 섞이지 않게).
                var config=View.Screen==FrontendScreen.Main||View.Screen==FrontendScreen.Options?SpaceConfig():runner.CreateConfig();
                runner.KeepLobbySceneOnNextBegin=false;
                runner.StartSoloLobby(config,runner.PrepareMatchArenas(config),(uint)System.Environment.TickCount|1u);
                spaceWorld=runner.World;
                spaceForOptions=View.Screen==FrontendScreen.Options;
            }
            else if(spaceWorld!=null && !want && !online.Active && spaceForOptions){ReleaseSpace();runner.StartNewMatch();runner.Running=false;}
            else if(spaceWorld!=null && !want && !online.Active && !View.SpaceExiting) View.BeginSpaceExit(FrontendView.SpaceExit.Back);
            View.MenuSpaceActive=spaceWorld!=null;
            // 열려 있는 동안 월드는 계속 돈다(코드 입력에서 돌아가기가 멈춰도 다시 돈다). 닫는 동안은 멈춘 그림에서 퇴장만 그린다.
            if(spaceWorld!=null && !online.Active) runner.Running=!View.SpaceExiting || View.CurrentSpaceExit==FrontendView.SpaceExit.Room || View.CurrentSpaceExit==FrontendView.SpaceExit.Join;
        }

        void ReleaseSpace()
        {
            spaceWorld=null;
            spaceForOptions=false;
            joinQueued=false;
            practiceQueued=false;
            View.SpaceFighterAway=false;
            View.ClearSpaceExit();
            View.MenuSpaceActive=false;
        }

        /// <summary>
        /// 이름(2026-11-21 닉네임): 내 자리는 저장한 닉네임, 상대 자리는 온라인 상대가 보낸 닉네임(없으면 P1/P2).
        /// 로비 머리 위·경기 점수판·카드 선택 표시·결과 머리 위가 같은 이름을 쓴다. 판정·기록과 무관하다.
        /// </summary>
        void UpdateNames(int slot)
        {
            online.LocalName=settings.Nickname;
            string mine=GameSettings.DisplayName(settings.Nickname,!online.Active && View.MenuSpaceActive ? View.MenuPreviewSlot : slot);
            string theirs=online.Active && !string.IsNullOrEmpty(online.PeerName)?online.PeerName
                : practice!=null && practice.Active ? PracticeOpponentName() : GameSettings.SlotName(1-slot);
            presenter.SetPlayerNames(slot==0?mine:theirs,slot==0?theirs:mine);
            View.Points?.SetNames(presenter.PlayerName(0),presenter.PlayerName(1));
        }

        /// <summary>
        /// 연습 상대(P2)의 외형(2026-12-02): 자유 연습에서는 맵 공통 회색 몸·후광(효과도 같은 색), 눈은 봇이 켜져 있을 때만.
        /// 대결 시작 연출 동안 아래부터 P2 색으로 물들고, 대결·결과 공간과 연습 밖에서는 원래 색으로 돌려 둔다. 렌더(LateUpdate) 전에 정한다.
        /// </summary>
        void ApplyPracticeLook()
        {
            var view=presenter.Fighter(1);
            var palette=presenter.Palette;
            if(view==null||palette==null)return;
            bool practiceOn=practice.Active && !lobby.IsOpen && !online.Active;
            var look=practiceOn?practice.Look:new PracticeSession.OpponentLook{Eyes=1f};
            if(practice.ConsumeWakePulse()&&practiceOn)view.Pulse(.24f);
            // 난이도를 고르는 동안 두 선수가 서로를 본다(도약 연출이 이어 받는다). 끝나면 이 화면이 정한 시선만 돌려놓는다.
            var player=presenter.Fighter(0);
            if(practiceOn&&practice.Choosing&&player!=null)
            {
                player.LookTarget=view.BodyCenter;view.LookTarget=player.BodyCenter;choiceLooking=true;
            }
            else if(choiceLooking)
            {
                choiceLooking=false;
                if(!practice.Evolving&&player!=null){player.LookTarget=null;view.LookTarget=null;}
            }
            palette.SetFighterDisplayOverride(1,look.Gray?PaletteAsset.FrontendDefaults.PracticeOpponent:(Color?)null);
            view.EyeShow=look.Eyes;
            view.Rise=look.Gray?look.Rise:0f;
            view.RiseColor=palette.p2Body;
            view.GlowBoost=look.Gray?look.GlowBoost:0f;
        }

        /// <summary>연습 상대 이름(2026-11-30): 가만히 있는 허수아비와 움직이는 봇.</summary>
        public const string PracticeDummyName="더미", PracticeBotName="봇";
        bool choiceLooking;

        /// <summary>
        /// 연습 상대 이름: 봇이 켜져 있거나 고르기 전에 진화를 마쳤으면 "봇 (난이도)", 아니면 "더미".
        /// 난이도를 고르는 동안은 머리 위 고르기 줄과 겹치므로 난이도 없이 "봇"만 쓴다(2026-12-07 사용자 요청).
        /// </summary>
        string PracticeOpponentName()
        {
            if(!practice.BotOn && !practice.Evolved) return Localization.T(PracticeDummyName);
            return practice.Choosing ? Localization.T(PracticeBotName) : PracticeBotTitle(practice.Difficulty);
        }

        /// <summary>봇 이름과 난이도(2026-12-07, 예: "봇 (어려움)"). 머리 위·위쪽 이름 줄·점수판이 같은 글자를 쓴다.</summary>
        public static string PracticeBotTitle(BotDifficulty difficulty)
            => Localization.T(PracticeBotName)+" ("+Localization.T(PracticeSession.DifficultyName(difficulty))+")";

        /// <summary>
        /// 연습 결과 공간의 재대전(R·O, 2026-12-07): 처음 누르면 난이도 고르기를 열고(그 입력은 여기서 끝), 고르는 중이면 확정한 뒤 기존 준비 흐름으로 간다.
        /// 준비 표시 중에 다시 누르면 기존처럼 준비를 취소하고 확정도 되돌린다. 온라인·양쪽 준비 설정에는 쓰지 않는다. 입력을 여기서 끝냈으면 참.
        /// </summary>
        bool PracticeRematchChoice(int slot)
        {
            if (!practice.InResults || online.Active || runner.World.Config.Match.RematchBothHold) return false;
            if (practice.Choosing) return !practice.ConfirmChoice();
            if (practiceReadyWorld != null && !practiceReadySent) { practice.CancelChoice(); return false; }
            if (practice.ResultsConfirmed || runner.IsReadyToggled(slot)) return false;
            return practice.BeginResultsChoice();
        }

        /// <summary>고르기 줄의 확정(고른 칸 클릭): 자유 연습은 R과 같고, 결과 공간은 재대전 준비와 같다.</summary>
        void ConfirmPracticeChoice()
        {
            if (practice.InResults) TogglePodiumReady();
            else practice.StartDuel();
        }

        /// <summary>고르기 줄 클릭: 다른 칸은 고르고, 이미 고른 칸은 확정한다.</summary>
        void ClickPracticeChoice()
        {
            var mouse=Mouse.current;
            if(!practice.ChoiceShown||mouse==null||!mouse.leftButton.wasPressedThisFrame) return;
            int hit=presenter.HitPracticeChoice(mouse.position.ReadValue());
            if(hit<0) return;
            if(PracticeSession.Difficulties[hit]==practice.Pick) ConfirmPracticeChoice();
            else practice.SelectPick(hit);
        }

        /// <summary>옵션의 Esc·"[Esc] 뒤로": 열린 목록 닫기 → 적용 확인 중이면 이전 화면으로 → 옵션 닫기.</summary>
        void OptionsBack()
        {
            if(!optionsOpen) return;
            if(!View.OptionsEscape()) CloseOptions();
        }

        /// <summary>옵션을 닫는다: 확인 중인 화면은 이전 값으로, 적용 안 한 값은 버린다. 공간은 메인 첫 화면으로 돌아가며 닫힌다.</summary>
        void CloseOptions()
        {
            options.Close();
            optionsOpen=false;
        }

        void OnApplicationQuit() => options?.FlushSave();

        /// <summary>접근성 재생: 미리보기 장면의 선수 자리에 KO와 같은 화면 효과를 지금 단계로 한 번(그림·소리만).</summary>
        void PlayOptionsPreview()
        {
            if(spaceWorld==null || runner.World!=spaceWorld || View.SpaceExiting) return;
            presenter.PreviewImpact(presenter.Fighter(0).BodyCenter);
        }

        /// <summary>게임 종료: 온라인 방에 있으면 먼저 나간다. 에디터에서는 Play를 끝낸다.</summary>
        void QuitGame()
        {
            if(online.Active)lobby.CancelAndOpen();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying=false;
#else
            Application.Quit();
#endif
        }

        void ReadyForRematch()
        {
            if (View.Screen == FrontendScreen.Podium) { TogglePodiumReady(); return; }
            if (!View.RematchVisible || practiceReadyWorld != null) return;
            if (online.Active || runner.World.Config.Match.RematchBothHold)
            {
                runner.RequestRematch(runner.LocalPlayerSlot);
                return;
            }
            practiceReadyWorld = runner.World;
            practiceReadyRound = runner.World.State.Match.Round;
            practiceReadyAt = Time.unscaledTime;
            practiceReadySent = false;
        }

        /// <summary>
        /// 결과 공간의 다시하기 준비(R 키·O 버튼): 한 번 누르면 켜지고 다시 누르면 꺼진다.
        /// 온라인은 바로 준비 비트를 켜고 끈다. 연습은 켜는 즉시 재시작되므로 기존처럼 짧게 준비 표시를 보여준 뒤 보낸다(그 사이 다시 누르면 취소).
        /// </summary>
        void TogglePodiumReady()
        {
            if (!View.PodiumReadyVisible) return;
            int slot = runner.LocalPlayerSlot;
            if (runner.IsAuthoringRehearsal && runner.World.InLobby) { runner.ToggleReady(slot); return; }
            if (online.Active || runner.World.Config.Match.RematchBothHold)
            {
                runner.ToggleReady(slot);
                return;
            }
            if (PracticeRematchChoice(slot)) return;
            if (practiceReadyWorld != null && !practiceReadySent) { practiceReadyWorld = null; practiceReadyRound = -1; return; }
            if (runner.IsReadyToggled(slot)) { runner.ToggleReady(slot); return; }
            practiceReadyWorld = runner.World;
            practiceReadyRound = runner.World.State.Match.Round;
            practiceReadyAt = Time.unscaledTime;
            practiceReadySent = false;
        }

        void UpdatePracticeReady()
        {
            if (practiceReadyWorld == null) return;
            if (runner.World != practiceReadyWorld || runner.World.State.Match.Phase != MatchPhase.MatchEnd
                || runner.World.State.Match.Round != practiceReadyRound || lobby.IsOpen || online.Active)
            {
                practiceReadyWorld = null; practiceReadyRound = -1;
                return;
            }
            if (!practiceReadySent && Time.unscaledTime - practiceReadyAt >= PracticeReadyFeedbackSeconds)
                practiceReadySent = runner.World.InFreeSpace ? runner.ToggleReady(runner.LocalPlayerSlot) : runner.RequestRematch(runner.LocalPlayerSlot);
        }

        /// <summary>
        /// 연결이 끝난 쪽(상대가 X로 나감·연결 끊김 등)도 이유를 보여준 뒤 스스로 메인으로 돌아간다. 내가 나간 쪽은 이미 바로 메인이다.
        /// 경기 중 종료는 중앙의 제목·안내·돌아가기만 표시하며, 돌아가기를 누르면 바로 돌아간다.
        /// </summary>
        void ReturnToMainAfterSessionEnded()
        {
            if(!online.Ended && !online.PeerDeparture){endedAt=-1;return;}
            if(endedAt<0){endedAt=Time.unscaledTime;return;}
            if(Time.unscaledTime-endedAt<(EndedInLobby?LobbyEndedNoticeSeconds:EndedNoticeSeconds))return;
            endedAt=-1;joinEntry=false;createEntry=false;
            lobby.CancelAndOpen();
        }

        /// <summary>
        /// 이번 선택 단계에 카드 선택을 이미 보냈는지. 온라인 확정 전에 두 번째 카드를 보내지 않게 한다.
        /// 경기 시작 선택은 같은 라운드에서 두 사람이 차례로 고르므로 라운드와 고르는 사람을 함께 본다.
        /// </summary>
        public bool CardSubmitted => runner != null && runner.FrontendWorld != null && SubmittedFor(runner.FrontendWorld.State.Match);

        bool SubmittedFor(in MatchState m) => submittedRound == m.Round && submittedPicker == m.Picker;

        /// <summary>모놀리스 선택 무대가 고른 선택지를 FrontendInputSource.Choose 경로로 보낸다.</summary>
        public void ChooseCard(int index)
        {
            var m=runner.FrontendWorld.State.Match;
            if(SubmittedFor(m))return;
            if(runner.RequestCardSelection(runner.LocalPlayerSlot,index))
            {
                presenter.SfxPlayer.Play(Sfx.CardTouch, .55f);
                submittedRound=m.Round;submittedPicker=m.Picker;
            }
        }

        /// <summary>연결이 로비(혼자·공유 로비 또는 퇴장 전환)에서 끝났는지.</summary>
        bool EndedInLobby => online.Ended && runner.World != null && (runner.World.InLobby || runner.World.InLobbyExit);

        bool practiceMenuPaused, practiceMenuResume;

        /// <summary>
        /// 연습 Esc 메뉴가 열린 동안 시뮬레이션을 멈추고(runner.Running = false), 닫히면 연 순간의 상태로 되돌린다(디버그 멈춤은 그대로).
        /// 메인 메뉴로 나갔으면 메뉴가 Running을 정하므로 건드리지 않는다.
        /// </summary>
        void PausePracticeForMenu(bool practiceMenu)
        {
            if (practiceMenu && View.EscapeMenuOpen)
            {
                if (practiceMenuPaused) return;
                practiceMenuPaused = true;
                practiceMenuResume = runner.Running;
                runner.Running = false;
            }
            else if (practiceMenuPaused && !View.EscapeMenuOpen)
            {
                practiceMenuPaused = false;
                if (!lobby.IsOpen) runner.Running = practiceMenuResume;
            }
        }

        void LeaveFreeSpace()
        {
            presenter.BeginFreeSpaceExit();
            joinEntry = createEntry = false;
            lobby.CancelAndOpen();
        }

        // 모놀리스 선택(경기 화면 위)은 선택 단계의 음악을 사용한다.
        void UpdateScore(FrontendScreen screen, in MatchState match, in MatchParams timing)
        {
            bool countdown = screen == FrontendScreen.Hidden && match.Phase == MatchPhase.Countdown;
            bool countIn = countdown && CardCollectionRules.HasCountIn(timing);
            if (screen == FrontendScreen.Hidden && match.Phase == MatchPhase.SetPick)
                scoreScene = MusicScene.Cards;
            else if (screen == FrontendScreen.Hidden && match.Phase != MatchPhase.Practice)
            {
                bool go = countIn && match.PhaseTick >= timing.CountdownForRound(match.Round) - CardCollectionRules.GoTicks;
                if ((!countdown && match.Phase != MatchPhase.RoundTransition) || go) scoreScene = MusicScene.Battle;
            }
            else if (screen != FrontendScreen.Versus) scoreScene = MusicScene.Menu;
            presenter.Music?.SetScene(scoreScene);

            int beat = -1;
            if (countIn)
            {
                int elapsed = match.PhaseTick - (match.Round == 1 ? View.IntroRevealTick : 0);
                beat = elapsed < 0 ? -1 : elapsed < CardCollectionRules.RebuildTicks ? 0 : 1;
                int sinceBeat = beat == 1 ? elapsed - CardCollectionRules.RebuildTicks : elapsed;
                if (beat >= 0 && beat != arenaBuildBeat && sinceBeat < 12)
                    presenter.SfxPlayer.Play(beat == 0 ? Sfx.StageRise : Sfx.StageStop, .4f);
            }
            arenaBuildBeat = beat;
        }

        void Update()
        {
            if(View==null || runner.World==null || View.StartupSplashActive)return;
            var keyboard=Keyboard.current;
            if (online.DepartureDelivered)
            {
                View.SetEscapeMenu(false); joinEntry=false; createEntry=false; lobby.CancelAndOpen();
            }
            bool battleMenu = online.Active && !online.Ended && !online.DeparturePending && !online.PeerDeparture
                && SimWorld.CanForfeit(runner.FrontendWorld.State.Match, runner.FrontendWorld.Config.Match)
                && View.Screen != FrontendScreen.Lobby && View.Screen != FrontendScreen.Waiting;
            // 연습 Esc 메뉴(2026-12-09 QA 반영): 자유 연습은 계속/나가기, 봇 대결은 계속/항복/나가기. 열린 동안 시간을 멈춘다(Ctrl+P와 같은 방식, 결정론과 무관).
            bool practiceMenu = !online.Active && !lobby.IsOpen && practice.Active && View.Screen == FrontendScreen.Hidden
                && spaceWorld == null && !View.SpaceExiting;
            View.EscapeCanSurrender = online.Active || SimWorld.CanForfeit(runner.FrontendWorld.State.Match, runner.FrontendWorld.Config.Match);
            if (!battleMenu && !practiceMenu && View.EscapeMenuOpen) View.SetEscapeMenu(false);
            // 로비의 나가기는 Esc 하나(2026-11-19). 방장은 방을 닫고 메인으로(손님도 메인으로 돌아간다),
            // 손님은 메인으로 가고 방장은 같은 로비에서 같은 코드로 다시 기다린다. 둘 다 준비해 퇴장 전환이 시작된 뒤에는 받지 않는다.
            bool roomLobby=View.Screen==FrontendScreen.Lobby && (online.Active||lobby.Reopening) && !online.Ended;
            // 결과 공간의 나가기도 Esc(2026-11-20: 화면 한쪽의 "[Esc] 나가기"). 기존 결과 공간 나가기(X)와 같은 동작이다.
            // 닉네임을 고치는 중의 Esc는 고치기만 취소한다(입력칸이 처리, 메뉴는 움직이지 않음).
            bool escape=keyboard!=null && keyboard.escapeKey.wasPressedThisFrame && !View.NameInputBusy && !View.OptionsInputBusy;
#if UNITY_EDITOR
            if (escape && runner.IsAuthoringPreview) { runner.ExitAuthoringPreview(); return; }
            if (runner.IsAuthoringRehearsal && runner.World.InLobby && !runner.IsReadyToggled(1))
                runner.ToggleReady(1);
#endif
            // 연습 대결 예약·난이도 고르기 중의 Esc는 그 취소만 한다(2026-12-07, 연습·결과 공간을 나가지 않는다).
            if (escape && !online.Active && !View.EscapeMenuOpen && practice.Active && (practice.Choosing || practice.DuelQueued) && practice.CancelChoice())
                escape = false;
            if (escape && (battleMenu || roomLobby || View.Screen == FrontendScreen.Podium || optionsOpen || joinEntry || createEntry || View.StartMenuOpen || practice.Active))
                presenter.SfxPlayer.Play(Sfx.UiBack, .45f);
            if(escape && battleMenu) View.SetEscapeMenu(!View.EscapeMenuOpen, FrontendView.EscapeMenuKind.Online);
            else if(escape && practiceMenu)
                View.SetEscapeMenu(!View.EscapeMenuOpen, practice.Free ? FrontendView.EscapeMenuKind.PracticeFree : FrontendView.EscapeMenuKind.PracticeDuel);
            // 연습 결과 공간의 Esc는 자유 연습으로 돌아간다(2026-12-09, 체크리스트 진행도 유지). 그 밖의 결과 공간은 지금처럼 나간다.
            else if(escape && View.Screen==FrontendScreen.Podium && !online.Ended)
            {
                if(online.Active || !practice.Active || !practice.ReturnToFree()) LeaveFreeSpace();
            }
            else if(escape && roomLobby)
            {
                if(!runner.World.InLobbyExit && !runner.FrontendWorld.InLobbyExit) LeaveFreeSpace();
            }
            else if(escape && !online.Active)
            {
                if(optionsOpen) OptionsBack();
                else if(View.CurrentSpaceExit==FrontendView.SpaceExit.Practice) {}
                else if(joinEntry||createEntry||lobby.Busy) {joinQueued=false;joinEntry=false;createEntry=false;lobby.CancelAndOpen();}
                else if(View.Screen==FrontendScreen.Main&&View.StartMenuOpen) View.SetMenuPage(false);
                // 연습 중 Esc는 메인 화면(메뉴)으로 나간다. 메인 화면의 Esc는 언제나 아무것도 하지 않는다: 처음 켠 화면(2026-11-21: 숨은 연습 월드가
                // 바로 시작되던 문제)도, 연습에서 나온 화면도 마찬가지다(2026-11-28 사용자 요청: 메인에서 Esc를 누르면 방금 나온 연습으로 되돌아가던 것을
                // 버그로 판단). 연습은 메뉴의 연습으로 다시 시작한다. 메인 화면 공간이 있는 동안도 마찬가지.
                else if(spaceWorld==null && !View.SpaceExiting && !lobby.IsOpen)
                    lobby.TogglePracticeMenu();
            }
            PausePracticeForMenu(practiceMenu);
            if(joinEntry && View.CodeSubmitPressed && !View.NameInputBusy && !lobby.Busy && !online.Active)Join();
            if((View.Screen==FrontendScreen.Podium||View.Screen==FrontendScreen.Lobby) && keyboard!=null && keyboard.rKey.wasPressedThisFrame)TogglePodiumReady();
            ReturnToMainAfterSessionEnded();
            if(optionsOpen && (!lobby.IsOpen||online.Active))CloseOptions();
            if(settings.Language!=Localization.Language){Localization.SetLanguage(settings.Language);View.ApplyLanguage();}
            UpdateMenuSpace();
            // 연습 단축키는 경기 화면에서만 받는다(메뉴·이름 고치기·Esc 메뉴 중에는 받지 않는다).
            bool practiceKeys=!lobby.IsOpen && !online.Active && View.Screen==FrontendScreen.Hidden && !View.NameInputBusy && !View.EscapeMenuOpen && !runner.MenuInputBlocked;
            bool podiumKeys=!lobby.IsOpen && !online.Active && View.Screen==FrontendScreen.Podium && !View.NameInputBusy && !View.EscapeMenuOpen && !runner.MenuInputBlocked;
            practice.Update(practiceKeys,podiumKeys);
            if(practiceKeys||podiumKeys) ClickPracticeChoice();
            ApplyPracticeLook();
            // H: 연습 체크리스트 접기·펴기(자유 연습·대결 모두).
            if(practiceKeys && practice.Active && keyboard!=null && keyboard.hKey.wasPressedThisFrame) View.TogglePracticeChecklist();
            int slot=runner.LocalPlayerSlot;
            if(slot!=shownSlot){shownSlot=slot;View.SetLocalSlot(slot);}
            UpdateNames(slot);
            var m=runner.FrontendWorld.State.Match;
            // 선택 단계를 벗어나면 보낸 기록을 지운다(재대결의 같은 라운드 번호에서 다시 고를 수 있게).
            if(m.Phase!=MatchPhase.SetPick){submittedRound=-1;submittedPicker=-1;}
            FrontendScreen desired;
            var session=online.Session;
            // 방장이 혼자 기다리는 로컬 로비와 둘이 들어온 공유 로비는 같은 로비 화면이다(2026-11-16 CP3).
            // 메뉴가 열려 있는 동안의 혼자 로비 월드는 메인 화면의 로비 공간이다(2026-11-21). 로비 화면은 방을 만든 뒤(손님이 나가 같은 코드로
            // 다시 여는 동안 포함)·로비 맵 시험에서만.
            bool soloLobby=(session==null || session.State==SessionState.WaitingPeer) && runner.AbsentSlot>=0 && runner.World.InLobby
                && (online.Active || lobby.Reopening || !lobby.IsOpen) && spaceWorld==null;
            if(resultsPreviewPending && runner.World.State.Match.Phase==MatchPhase.Fighting) resultsPreviewPending=!runner.TryDebugMatchWin(0);
            if(online.PeerDeparture || (online.Ended && !EndedInLobby)) desired=FrontendScreen.Ended;
            else if(soloLobby) desired=FrontendScreen.Lobby;
            else if(EndedInLobby) desired=FrontendScreen.Lobby;
            else if(session!=null && session.State!=SessionState.Running) desired=FrontendScreen.Waiting;
            else if(!online.Active && lobby.IsOpen) desired=optionsOpen?FrontendScreen.Options:joinQueued||lobby.Busy?FrontendScreen.Waiting:joinEntry?FrontendScreen.Join:createEntry?FrontendScreen.Waiting:FrontendScreen.Main;
            else if(runner.FrontendWorld.InLobby || runner.FrontendWorld.InLobbyExit || runner.World.InLobbyExit) desired=FrontendScreen.Lobby;
            else if(m.Phase==MatchPhase.Countdown && m.Round==1 && m.PhaseTick<View.IntroRevealTick) desired=FrontendScreen.Versus;
            else if(m.Phase==MatchPhase.MatchEnd) desired=runner.FrontendWorld.InResultsSpace?FrontendScreen.Podium:FrontendScreen.Result;
            else desired=FrontendScreen.Hidden;
            UpdateScore(desired, m, runner.FrontendWorld.Config.Match);
            // Binding the authored prefab opens Main before a direct trial starts. Compare with what is actually visible.
            if(desired!=View.Screen)
            {
                View.Show(desired);
                if (desired == FrontendScreen.Ended) presenter.SfxPlayer.Play(Sfx.UiError, .55f);
            }
            runner.MenuInputBlocked=View.EscapeInputBlocked || online.DeparturePending || online.PeerDeparture || (!(online.Active||lobby.Reopening)&&lobby.IsOpen);
            // 메인 화면 공간에서 방을 만들거나 참가하는 동안은 예전 방 패널을 띄우지 않는다(오류가 나면 이유를 보여 준다).
            View.HideRoomPanel=spaceWorld!=null && View.Screen==FrontendScreen.Waiting && (joinQueued||lobby.Busy||online.Active);
            UpdatePracticeReady();
            // 과거 리플레이/개발 시나리오는 원래 HUD와 선택 화면을 사용한다.
            bool oldReplay=!runner.World.Config.Match.CollectCardsOnly && !lobby.IsOpen;
            View.Canvas.enabled=!oldReplay;
            if(oldReplay) {View.Show(FrontendScreen.Hidden);presenter.SetReadyMarkers(false,false,false);presenter.SetLobbyMarkers(false,false,false);return;}
            View.Inventory(runner.FrontendWorld.State.Fighter0.Augments,runner.FrontendWorld.State.Fighter1.Augments);
            View.Score(m.SetScore0,m.SetScore1);
            if(desired==FrontendScreen.Ended)
                View.MatchEnded(online.PeerDeparture || session.Reason==EndReason.PeerLeft
                    ? Localization.T("상대가 게임을 종료했습니다") : online.EndNotice);
            else if(desired==FrontendScreen.Join||desired==FrontendScreen.Waiting)
            {
                string title=Localization.T(joinEntry?"코드로 참가":"방 만들기");
                string message=Localization.T(lobby.StatusMessage);
                bool canCopy=session!=null&&session.State==SessionState.WaitingPeer;
                if(canCopy)message=Localization.T("상대를 기다리는 중…");
                else if(session!=null&&session.State==SessionState.Connecting)message=Localization.T("상대와 연결하는 중…");
                else if(session!=null&&session.State==SessionState.Ended){title=Localization.T("경기 종료");message=online.EndNotice;}
                View.Room(title,lobby.RoomCode,message,joinQueued||lobby.Busy,canCopy);
            }
            bool podium=desired==FrontendScreen.Podium, lobbyScreen=desired==FrontendScreen.Lobby;
            bool localReady=(podium||lobbyScreen) && (runner.IsReadyToggled(slot) || (practiceReadyWorld!=null && !practiceReadySent));
            if(podium)
                View.Podium(SimWorld.ResultsWinner(m),m.SetScore0,m.SetScore1,online.Active,localReady);
            // 준비 표시: 내 쪽은 누른 즉시(의도), 상대는 확정된 입력으로 표시한다.
            var confirmed=runner.FrontendWorld.State;
            bool ready0=slot==0?localReady:(confirmed.Fighter0.PrevButtons&SimWorld.ReadyButton)!=0;
            bool ready1=slot==1?localReady:(confirmed.Fighter1.PrevButtons&SimWorld.ReadyButton)!=0;
            bool hasPeer = lobbyScreen && session != null && session.State == SessionState.Running;
            if (hasPeer && !peerPresent) presenter.SfxPlayer.Play(Sfx.PeerEnter, .45f);
            peerPresent = hasPeer;
            bool showReady = lobbyScreen || podium;
            int mask = (ready0 ? 1 : 0) | (ready1 ? 2 : 0);
            if (showReady && readySpace && mask != lastReadyMask)
                presenter.SfxPlayer.Play((mask & ~lastReadyMask) != 0 ? Sfx.Ready : Sfx.UiBack, .5f);
            readySpace = showReady;
            lastReadyMask = mask;
            string error = !lobby.Busy && !online.Active && lobby.IsOpen ? lobby.StatusMessage : "";
            if (!string.IsNullOrEmpty(error) && error != lastRoomError) presenter.SfxPlayer.Play(Sfx.UiError, .5f);
            lastRoomError = error;
            if(lobbyScreen)
            {
                View.Lobby(soloLobby,localReady);
                bool host=session!=null?session.LocalSlot==0:lobby.Reopening;
                string notice="";
                if(EndedInLobby) notice=session!=null&&session.LocalSlot==1&&session.Reason==EndReason.PeerLeft?Localization.T("방장이 방을 닫았습니다"):EndMessage(session);
                else if(soloLobby&&Time.unscaledTime-peerLeftAt<PeerLeftNoticeSeconds) notice=Localization.T("상대가 나갔습니다 / 같은 코드로 다시 들어올 수 있어요");
                View.LobbyHud(new FrontendView.LobbyHudState
                {
                    Solo=soloLobby, Reopening=lobby.Reopening,
                    ShowCode=host&&soloLobby&&session!=null&&session.State==SessionState.WaitingPeer&&!string.IsNullOrEmpty(lobby.RoomCode),
                    Code=lobby.RoomCode, Ready0=ready0, Ready1=ready1, Notice=notice,
                });
            }
            // 머리 위 준비 표식: 로비는 "P1/P2 + 삼각형"(2026-11-19, 혼자 기다릴 때도 내 머리 위). 결과 발표가 켜진 결과 공간(2026-11-20)도
            // 조작이 풀리면 같은 표시로 내 머리 위 "[R] 재대전"·상대 "준비 전"(연습은 상대 상태 없음)을 띄운다. 그 전 설정은 기존 고리.
            var fw=runner.FrontendWorld;
            bool ceremony=podium && fw.InResultsSpace && fw.Config.Match.ResultsCeremonyTicks>0;
            bool resultsOpen=podium && fw.InFreeSpace && fw.State.Match.PhaseTick>=fw.FreeSpaceUnlockTick;
            presenter.SetReadyMarkers(resultsOpen && !ceremony, ready0, ready1);
            if(ceremony) presenter.SetLobbyMarkers(resultsOpen && !online.Ended, ready0, ready1, slot, View.PodiumReadyVisible, false, "[R] 재대전", online.Active);
            // 메인 화면 공간(2026-11-21)의 선수 머리 위에는 이름(닉네임)과 삼각형만 띄운다.
            else if(View.MenuSpaceShowsName && !lobbyScreen) presenter.SetLobbyMarkers(true, false, false, slot, false, true);
            else presenter.SetLobbyMarkers(lobbyScreen && !EndedInLobby, ready0, ready1, slot, View.PodiumReadyVisible, soloLobby);
            // 연습 화면(2026-11-30): 자유 연습에서는 내 머리 위 "[R] 대결 시작", 상대 머리 위 "[B] 봇 켜기/끄기"(봇을 켜기 전 상대 이름은 회색).
            bool practiceOn=practice.Active && !lobby.IsOpen && !online.Active;
            bool practiceFree=practiceOn && practice.Free && desired==FrontendScreen.Hidden;
            if(practiceFree)
            {
                presenter.SetLobbyMarkers(true,false,false,slot,false,false);
                // R 예약 중에는 "준비 완료"(다시 누르면 취소), 상대 안내는 숨긴다(예약·연출 중에는 B를 받지 않는다).
                // 상대 이름은 자유 연습 동안 회색이고, 대결 시작 연출의 정점에서 P2 색으로 바뀐다(2026-12-02).
                bool waiting=practice.DuelQueued||practice.Evolving||practice.Choosing;
                presenter.SetPracticeMarkers(true,Localization.T(waiting?"준비 완료":"[R] 대결 시작"),
                    waiting?"":Localization.T(practice.BotOn?"[B] 봇 끄기":"[B] 봇 켜기"),practice.Evolved);
            }
            else presenter.SetPracticeMarkers(false);
            // 연습 대결 준비(2026-12-07): 예약·고르는 중에는 내 머리 위 "준비 중" + 점 물결, 상대가 봇으로 진화해 착지하면 그 머리 위에 난이도 고르기 줄.
            bool preparing=practiceOn && practice.Preparing && (practiceFree || (podium && practice.InResults));
            LobbyHeadMarkers.Choice? choice=null;
            if(preparing && practice.ChoiceShown)
                choice=new LobbyHeadMarkers.Choice
                {
                    Options=DifficultyLabels(), Selected=System.Array.IndexOf(PracticeSession.Difficulties,practice.Pick),
                    Hint=Localization.T("[R] 시작   [T] 취소"), Colors=DifficultyColors(),
                    Appear=practice.ChoiceShownAt, ChangedAt=practice.PickChangedAt, Step=practice.PickStep,
                };
            presenter.SetPracticeChoice(preparing,choice);
            View.PracticeHud(new FrontendView.PracticeHudState
            {
                Active=practiceOn, Free=practiceFree, BotOn=practice.BotOn, Progress=practice.Checklist, Session=practice,
                Checklist=desired==FrontendScreen.Hidden && m.Phase!=MatchPhase.SetPick && m.Phase!=MatchPhase.MatchEnd,
            });
            if(desired==FrontendScreen.Result)
                View.Result(m.SetScore0>=m.SetScore1?0:1,m.SetScore0,m.SetScore1,online.Active,
                    (runner.FrontendWorld.State.Fighter0.PrevButtons&InputButtons.Attack)!=0 || (practiceReadyWorld!=null && slot==0),
                    (runner.FrontendWorld.State.Fighter1.PrevButtons&InputButtons.Attack)!=0 || (practiceReadyWorld!=null && slot==1));
        }

        readonly string[] difficultyLabels=new string[3];
        Color[] difficultyColors;

        /// <summary>고르기 칸 색(2026-12-07 사용자 결정): 쉬움 = 카드 일반, 보통 = 희귀, 어려움 = 전설 등급색.</summary>
        Color[] DifficultyColors()
        {
            if(difficultyColors!=null) return difficultyColors;
            difficultyColors=new Color[PracticeSession.Difficulties.Length];
            for(int i=0;i<difficultyColors.Length;i++) difficultyColors[i]=PracticeSession.DifficultyColor(PracticeSession.Difficulties[i]);
            return difficultyColors;
        }

        /// <summary>고르기 칸 글자(지금 언어). 매 프레임 새 배열을 만들지 않는다.</summary>
        string[] DifficultyLabels()
        {
            for(int i=0;i<difficultyLabels.Length;i++) difficultyLabels[i]=Localization.T(PracticeSession.DifficultyName(PracticeSession.Difficulties[i]));
            return difficultyLabels;
        }

        public static string EndMessage(LockstepSession session) => Localization.T(session==null?"연결이 끊겨 경기가 종료됐습니다":
            session.Reason==EndReason.PeerLeft || session.Reason==EndReason.Timeout?"연결이 끊겨 경기가 종료됐습니다":
            session.Reason==EndReason.Rejected?"서로 같은 버전의 게임으로 접속해주세요.":
            session.Reason==EndReason.Desync?"경기 상태가 달라 진행을 멈췄습니다.":"연결이 종료되었습니다.");
    }
}
