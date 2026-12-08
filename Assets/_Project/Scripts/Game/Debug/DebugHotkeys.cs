using Knockbox.Presentation;
using Knockbox.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Knockbox.Game
{
    /// <summary>
    /// 디버그 단축키(06-match-and-tools.md 4절) 중 지금 있는 기능만: F3 판정 오버레이,
    /// F4 표면 이동 모드 순환(라운드 리셋), F5 라운드 리셋(튜닝 재적용),
    /// F6 P2 입력원 순환(키보드 오른쪽 → 게임패드 → 허수아비 → 봇 → 박치기 연습 봇), `[` `]` 허수아비 행동 바꾸기,
    /// F7 흔들림 줄이기, F8 SyncTest, F2 맵 순환, F9 입력 기록 시작·중지, F10 마지막 기록 재생,
    /// F11 전투 튜닝 프리셋(기본 ↔ 더 빠르게), `~` 도움말, O/P P1/P2 즉사, Ctrl+P 일시정지, Ctrl+O 한 틱 진행.
    /// F1 연습 봇 난이도 순환(쉬움 → 보통 → 어려움, 2026-12-07, 난이도 화면이 생기기 전 검수용).
    /// 연습 모놀리스 치트(2026-12-05, 연습에서 내가 고르는 모놀리스 화면만): 1·2·3 화면 왼쪽부터 그 비석을 카드 목록의 다음 카드로 바꾸기
    /// (2026-12-08부터, Shift+1·2·3은 이전 카드. 그 전에는 무작위 다시 뽑기),
    /// 4·5·6 다음 뽑기 등급 일반·희귀·전설(같은 키를 다시 누르면 무작위 등급), 7·8·9 다음 뽑기 무늬 상시 적용·조건 유지·순간 발동(다시 누르면 무작위 무늬),
    /// 0 선택 시간 멈춤 켜기·끄기(켜 두면 연습의 내 선택 화면마다 비석이 다 선 뒤 고를 때까지 남은 시간이 멈춘다).
    /// 에디터와 개발 빌드에서만 동작한다.
    /// </summary>
    [RequireComponent(typeof(MatchRunner))]
    public sealed class DebugHotkeys : MonoBehaviour
    {
        MatchRunner runner;
        MatchPresenter presenter;
        CameraRig cameraRig;
        readonly DummyInputSource dummy = new DummyInputSource();
        BrawlBot brawlBot;
        LungePracticeBot practiceBot;
        // 연습 모놀리스 치트: 다음 뽑기의 등급·무늬(null이면 그 카드의 실제 등급·발동 방식, 2026-12-09부터 무늬도 무작위 대신 카드 값).
        AugmentRarity? cheatRarity;
        bool pickTimerPaused;
        Knockbox.Game.Cards.CardActivation? cheatPattern;

        void Awake()
        {
            runner = GetComponent<MatchRunner>();
            presenter = GetComponent<MatchPresenter>();
            // 명령줄 자동 진행(-autobots, -ticksperframe N). 인수가 없으면 스스로 꺼진다(CP24).
            if (GetComponent<AutoPlayDebug>() == null)
                gameObject.AddComponent<AutoPlayDebug>();
            // CR-004 D/E 지표: 플레이하는 동안 라운드마다 한 줄만 남긴다.
            var metrics = new SurfaceMetrics();
            runner.Ticked += metrics.OnTicked;
            brawlBot = new BrawlBot(() => runner.World, 1, 0xB07u);
            practiceBot = new LungePracticeBot(() => runner.World, 1);
        }

        void Start()
        {
            // 빌드에서는 처음 실행할 때 도움말을 열어 둔다(06-match-and-tools.md 6절).
            if (presenter != null && presenter.Help != null && !Application.isEditor)
                presenter.Help.Visible = true;
        }

        void Update()
        {
            if (!Debug.isDebugBuild && !Application.isEditor)
                return;
            if (runner.MenuInputBlocked) return;
            var k = Keyboard.current;
            if (k == null)
                return;
            if (cameraRig == null && Camera.main != null)
                cameraRig = Camera.main.GetComponent<CameraRig>();

            if (k.f12Key.wasPressedThisFrame && presenter != null)
                presenter.SetDebugText(!presenter.DebugTextVisible);
            if (k.backquoteKey.wasPressedThisFrame && presenter != null && presenter.Help != null)
                presenter.Help.Visible = !presenter.Help.Visible;
            if (k.f2Key.wasPressedThisFrame)
            {
                // 맵 순환(Rotation) → 맵 하나에 고정 → ... (04-arena.md 6절: F2는 디버그용 맵 고정)
                string[] arenas = runner.ArenaChoices();
                int index = System.Array.IndexOf(arenas, runner.ArenaName);
                runner.ArenaName = arenas[(index + 1) % arenas.Length];
                RestartKeepingDummy();
                Debug.Log($"[Knockbox] 맵: {runner.ArenaName}");
            }
            if (k.f11Key.wasPressedThisFrame)
            {
                runner.CyclePreset();
                RestartKeepingDummy();
                Debug.Log($"[Knockbox] 튜닝 프리셋: {runner.PresetName}");
            }
            if (k.f9Key.wasPressedThisFrame)
                ToggleRecording();
            if (k.f10Key.wasPressedThisFrame)
                PlayLatestRecording();
            if (k.f4Key.wasPressedThisFrame && runner.BrawlExperiment)
            {
                // CR-004 실험 경기: 표면 이동 모드 순환(끔 → D 붙기 → E 붙기 + 외곽 달리기).
                runner.SurfaceMode = (runner.SurfaceMode + 1) % 3;
                RestartKeepingDummy();
                Debug.Log($"[Knockbox] 표면 이동: {SurfaceModeName(runner.SurfaceMode)}");
            }
            if (k.f3Key.wasPressedThisFrame && presenter != null)
                presenter.SetOverlay(!presenter.OverlayVisible);
            if (k.f5Key.wasPressedThisFrame)
                RestartKeepingDummy();
            if (k.f6Key.wasPressedThisFrame)
                CycleP2Input();
            if (k.f1Key.wasPressedThisFrame)
                CyclePracticeDifficulty();
            if (runner.PracticeOpponent is DummyInputSource current)
            {
                int step = (k.rightBracketKey.wasPressedThisFrame ? 1 : 0) - (k.leftBracketKey.wasPressedThisFrame ? 1 : 0);
                if (step != 0)
                {
                    current.Behavior = DummyInputSource.Cycle(current.Behavior, step);
                    Debug.Log($"[Knockbox] 허수아비 행동: {current.Behavior}");
                }
            }
            if (k.f7Key.wasPressedThisFrame && cameraRig != null)
            {
                cameraRig.ReduceMotion = !cameraRig.ReduceMotion;
                Debug.Log($"[Knockbox] 흔들림 줄이기 {(cameraRig.ReduceMotion ? "켬" : "끔")}");
            }
            if (k.f8Key.wasPressedThisFrame)
            {
                bool enable = runner.SyncTest == null;
                runner.SetSyncTest(enable);
                Debug.Log($"[Knockbox] SyncTest {(enable ? "켬" : "끔")}");
            }
            bool control = k.leftCtrlKey.isPressed || k.rightCtrlKey.isPressed;
            if (control && k.pKey.wasPressedThisFrame)
                runner.Running = !runner.Running;
            if (control && k.oKey.wasPressedThisFrame && !runner.Running)
                runner.StepOnce();
            if (!control && k.oKey.wasPressedThisFrame) runner.TryDebugKnockout(0);
            if (!control && k.pKey.wasPressedThisFrame) runner.TryDebugKnockout(1);
            // K: P1 경기 승리, L: P2 경기 승리(로컬 검수용, 결과 화면까지 바로 간다).
            if (!control && k.kKey.wasPressedThisFrame) runner.TryDebugMatchWin(0);
            if (!control && k.lKey.wasPressedThisFrame) runner.TryDebugMatchWin(1);
            if (!control) PracticePickCheat(k);
            // 선택 시간 멈춤은 연습의 내 선택 화면(진입 연출이 다 끝난 뒤, 고르기 전)에서만 적용한다. 그 밖에서는 평소처럼 흐른다.
            runner.PracticePickTimerHeld = pickTimerPaused && PickTimerHoldReady();
        }

        void PracticePickCheat(Keyboard k)
        {
            if (!PracticeCheatOpen(out var stage)) return;
            if (k.digit0Key.wasPressedThisFrame)
            {
                pickTimerPaused = !pickTimerPaused;
                Debug.Log("[Knockbox] 연습 치트: 선택 시간 " + (pickTimerPaused ? "멈춤" : "다시 흐름"));
            }
            var rarityKeys = new[] { k.digit4Key, k.digit5Key, k.digit6Key };
            for (int i = 0; i < rarityKeys.Length; i++)
            {
                if (!rarityKeys[i].wasPressedThisFrame) continue;
                var chosen = (AugmentRarity)i;
                cheatRarity = cheatRarity == chosen ? (AugmentRarity?)null : chosen;
                Debug.Log("[Knockbox] 연습 치트: 다음 뽑기 등급 " + (cheatRarity.HasValue ? cheatRarity.Value.ToString() : "무작위"));
            }
            var patternKeys = new[] { k.digit7Key, k.digit8Key, k.digit9Key };
            for (int i = 0; i < patternKeys.Length; i++)
            {
                if (!patternKeys[i].wasPressedThisFrame) continue;
                var chosen = (Knockbox.Game.Cards.CardActivation)i;
                cheatPattern = cheatPattern == chosen ? (Knockbox.Game.Cards.CardActivation?)null : chosen;
                Debug.Log("[Knockbox] 연습 치트: 다음 뽑기 무늬 " + (cheatPattern.HasValue ? cheatPattern.Value.ToString() : "무작위"));
            }
            // 1·2·3: 그 비석을 카드 목록의 다음 카드로(Shift를 누르고 있으면 이전 카드). 원하는 카드가 나올 때까지 같은 키를 누른다.
            bool back = k.leftShiftKey.isPressed || k.rightShiftKey.isPressed;
            var rerollKeys = new[] { k.digit1Key, k.digit2Key, k.digit3Key };
            for (int i = 0; i < rerollKeys.Length; i++)
            {
                if (rerollKeys[i].wasPressedThisFrame) PracticeReroll(i, back ? -1 : 1);
            }
        }

        /// <summary>
        /// 연습 모놀리스 치트: i번째(화면 왼쪽부터) 비석을 카드 목록의 다음 카드(step -1이면 이전 카드)로 바꿔 상태와 비석 표시를 함께 바꾼다.
        /// 2026-12-08 사용자 피드백("원하는 카드를 받고 싶다", 카드를 바로 주는 판은 시연에 어울리지 않음)으로 무작위 다시 뽑기에서 바꿨다.
        /// </summary>
        public bool PracticeReroll(int optionIndex, int step = 1)
        {
            if (!PracticeCheatOpen(out var stage)) return false;
            var world = runner.World;
            var m = world.State.Match;
            int card = PracticeCheatNextCard(world.Config, m, world.State.GetFighter(m.Picker).Augments, optionIndex, cheatRarity, step);
            if (card < 0 || !runner.TryPracticeReplaceOption(optionIndex, card)) return false;
            bool known = Augments.TryGet(world.Config, card, out var def);
            var shownRarity = cheatRarity ?? (known ? def.Rarity : AugmentRarity.Common);
            // 무늬를 정하지 않으면 카드의 발동 방식(CardFace.activation) 그대로 보인다(2026-12-09: 전에는 무작위라 카드와 다른 무늬가 나왔다).
            stage.ShowPracticeCheat(optionIndex, shownRarity, cheatPattern);
            Debug.Log("[Knockbox] 연습 치트: " + (optionIndex + 1) + "번 비석 → " + (known ? def.Name : "카드") + "(" + card + "), 등급 " + shownRarity
                + ", 무늬 " + (cheatPattern.HasValue ? cheatPattern.Value.ToString() : "카드 발동 방식"));
            return true;
        }

        /// <summary>연습 세션의 월드에서 내가 고를 수 있는 모놀리스 화면일 때만 치트가 열린다(온라인·기록·재생은 MatchRunner가 다시 막는다).</summary>
        public bool PracticeCheatOpen(out UI.CardPickStage stage)
        {
            stage = presenter != null ? presenter.CardPickStage : null;
            var practice = GetComponent<UI.FrontendController>()?.Practice;
            return (Application.isEditor || Debug.isDebugBuild) && practice != null && practice.Active && stage != null && stage.LocalPickOpen;
        }

        /// <summary>선택 시간 멈춤(숫자키 0)을 켜고 끈다.</summary>
        public bool PracticePickTimerPaused
        {
            get => pickTimerPaused;
            set { pickTimerPaused = value; runner.PracticePickTimerHeld = value && PickTimerHoldReady(); }
        }

        /// <summary>
        /// 선택 시간을 붙잡아도 되는지: 연습의 내 선택 화면이고 비석 진입 연출이 다 끝났을 때. 비석 연출은 경과 틱으로 그려서,
        /// 조작이 열리자마자(마지막 비석의 색이 아직 걷히는 중) 붙잡으면 비석이 반쯤 차오른 채 굳었다(2026-12-06).
        /// </summary>
        bool PickTimerHoldReady() => PracticeCheatOpen(out var stage) && stage.EntranceFinished;

        /// <summary>다음 뽑기 등급·무늬를 정한다(null이면 무작위). 숫자키 4~9와 같다.</summary>
        public void SetPracticeCheat(AugmentRarity? rarity, Knockbox.Game.Cards.CardActivation? pattern)
        {
            cheatRarity = rarity;
            cheatPattern = pattern;
        }

        /// <summary>
        /// 연습 모놀리스 치트의 바꿀 카드(2026-12-08, 2026-12-05의 무작위 다시 뽑기를 바꿈): 이 비석의 지금 카드 다음(step -1이면 이전)부터
        /// 카드 목록(설정의 카드 순서, 파워업 카드면 카드 번호 순)을 돌며 처음 맞는 카드. 더 가질 수 없는 카드(카드별 최대 장수)와
        /// 다른 비석에 이미 있는 카드는 건너뛴다. rarity를 정하면 그 등급 카드만 돌고, 그 등급의 다른 카드가 없으면 아무 등급이나 돈다
        /// (그때 등급은 화면에서만 바꿔 보인다). 바꿀 카드가 없으면 지금 카드(표시만 다시), 지금 카드도 가질 수 없으면 -1.
        /// </summary>
        public static int PracticeCheatNextCard(SimConfig config, in MatchState m, in AugmentState held, int optionIndex, AugmentRarity? rarity, int step = 1)
        {
            var cards = config.Augments;
            var match = config.Match;
            int n = cards.Length;
            if (n == 0 || optionIndex < 0 || optionIndex >= m.OptionCount) return -1;
            int current = PickOption.AugmentOf(m.GetOption(optionIndex));
            int origin = -1;
            for (int i = 0; i < n; i++)
                if (cards[i].Id == current) origin = i;
            int dir = step < 0 ? -1 : 1;
            if (origin < 0) origin = dir > 0 ? -1 : n;
            // 단계: 0 = 정한 등급, 1 = 아무 등급. 지금 카드는 마지막에만(바꿀 카드가 없을 때).
            for (int pass = rarity.HasValue ? 0 : 1; pass < 2; pass++)
            {
                for (int k = 1; k <= n; k++)
                {
                    var card = cards[((origin + dir * k) % n + n) % n];
                    if (card.Id == current || !CardCollectionRules.IsCard(card.Id) || !MatchFlow.CanHoldMore(card, held, match)) continue;
                    if (pass == 0 && card.Rarity != rarity.Value) continue;
                    if (OfferedElsewhere(m, card.Id, optionIndex)) continue;
                    return card.Id;
                }
            }
            for (int i = 0; i < n; i++)
                if (cards[i].Id == current && CardCollectionRules.IsCard(current) && MatchFlow.CanHoldMore(cards[i], held, match)) return current;
            return -1;
        }

        static bool OfferedElsewhere(in MatchState m, int id, int optionIndex)
        {
            for (int i = 0; i < m.OptionCount; i++)
                if (i != optionIndex && m.GetOption(i) == PickOption.AugmentBase + id) return true;
            return false;
        }

        /// <summary>
        /// F9: 기록 중이 아니면 새 경기를 시작하며 기록을 시작하고(기록은 경기 시작 상태에서만 가능), 기록 중이면 멈추고 Replays/에 저장한다.
        /// </summary>
        void ToggleRecording()
        {
            if (runner.Recording == null)
            {
                RestartKeepingDummy();
                runner.StartRecording(runner.World.Config.Rules.Format());
                Debug.Log(runner.Recording != null ? "[Knockbox] 입력 기록 시작" : "[Knockbox] 입력 기록을 시작하지 못함");
                return;
            }
            var recording = runner.StopRecording();
            string path = ReplayFiles.Save(recording);
            Debug.Log($"[Knockbox] 입력 기록 저장({recording.Count}틱): {path}");
        }

        /// <summary>F10: Replays/의 가장 최근 기록을 처음부터 재생한다. 끝나면 F5로 평소 경기로 돌아간다.</summary>
        void PlayLatestRecording()
        {
            string path = ReplayFiles.FindLatest();
            if (path == null)
            {
                Debug.Log("[Knockbox] 재생할 입력 기록이 없음(F9로 기록)");
                return;
            }
            if (runner.PlayRecording(ReplayFiles.Load(path)))
                Debug.Log($"[Knockbox] 입력 기록 재생: {path}");
        }

        public static string SurfaceModeName(int mode) => mode == 1 ? "D (stick)" : mode == 2 ? "E (spider: free surface + terrain gravity)" : "off";

        /// <summary>새 경기는 P2를 기본 장치로 되돌리므로, 허수아비를 쓰고 있었다면 다시 붙인다.</summary>
        void RestartKeepingDummy()
        {
            var p2 = runner.PracticeOpponent;
            runner.StartNewMatch();
            if (p2 is DummyInputSource)
                runner.PracticeOpponent = p2;
            else if (p2 is BrawlBot bb)
            {
                bb.Reset();
                runner.PracticeOpponent = bb;
            }
            else if (p2 is LungePracticeBot pb)
            {
                pb.Reset();
                runner.PracticeOpponent = pb;
            }
            else if (p2 is PracticeBot practiceOpponent)
            {
                practiceOpponent.Reset();
                runner.PracticeOpponent = practiceOpponent;
            }
        }

        /// <summary>
        /// F1: 연습 봇 난이도를 쉬움 → 보통 → 어려움으로 순환한다(2026-12-07). 난이도 고르는 화면이 정해질 때까지의 검수용이며,
        /// 연습 세션이 열려 있을 때만 바뀐다(봇이 꺼져 있어도 다음에 켤 봇의 난이도가 바뀐다).
        /// </summary>
        void CyclePracticeDifficulty()
        {
            var practice = GetComponent<UI.FrontendController>()?.Practice;
            if (practice == null || !practice.Active) return;
            practice.Difficulty = (BotDifficulty)(((int)practice.Difficulty + 1) % 3);
            Debug.Log($"[Knockbox] 연습 봇 난이도: {practice.Difficulty}");
        }

        void CycleP2Input()
        {
            var current = runner.PracticeOpponent;
            IInputSource next;
            if (current is KeyboardInputSource)
                next = GamepadInputSource.Available(0) ? new GamepadInputSource(0) : (IInputSource)dummy;
            else if (current is GamepadInputSource)
                next = dummy;
            else if (current is DummyInputSource)
            {
                brawlBot.Reset();
                next = brawlBot;
            }
            else if (current is BrawlBot)
            {
                // 박치기 받아내기 연습 상대(CR-004 단계 C).
                practiceBot.Reset();
                next = practiceBot;
            }
            else
                next = new KeyboardInputSource(KeyboardLayout.Right);
            runner.PracticeOpponent = next;
            Debug.Log($"[Knockbox] P2 입력원: {MatchPresenter.InputSourceName(next)}");
        }
    }
}
