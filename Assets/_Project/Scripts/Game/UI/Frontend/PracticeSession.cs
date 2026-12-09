using Knockbox.Simulation;
using Knockbox.Presentation;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Knockbox.Game.UI
{
    /// <summary>
    /// 연습 한 번(2026-11-30 연습 모드 개편)의 화면 쪽 상태: 연습 상대(허수아비·봇), 체크리스트 진행도, 페이지 자동 넘김, 연습 단축키.
    /// 연습 자유 공간 월드가 열리면 시작하고, 그 월드가 다른 월드로 바뀌면(메뉴로 나가 새 월드가 열림) 끝난다. 맵 바꾸기(T)는 세션이 직접 새 월드를
    /// 열므로 진행도가 이어진다. 대결·결과 공간은 같은 월드 안이라 세션이 이어진다. 판정·기록과 무관하다.
    /// 단축키: R 대결 시작(봇이 꺼져 있으면 켜고 시작), B 봇 켜기/끄기, T 맵 변경(자유 연습에서만), , . 페이지 넘김.
    /// 봇 난이도 고르기(2026-12-07 사용자 결정, 같은 날 수정): R 예약 뒤 두 선수가 서면 입력을 비우고 상대가 먼저 봇으로 진화를 마친다:
    /// 깨어남(눈이 없을 때만) → 아래부터 P2 색으로 차오르며 떨림 → 제자리에서 뛰어 정점에서 다 물들며 번쩍임·고리·파편 → 착지.
    /// 착지하는 순간 봇 머리 위에 "‹ 쉬움 보통 어려움 ›"(카드 등급색)이 뜬다(내 머리 위는 "준비 중" + 점 물결). A/D·←/→·1/2/3·마우스 휠·클릭으로 고르고
    /// R(또는 고른 칸 클릭)로 확정하면 두 선수가 함께 뛰어 빠지는 도약으로 대결에 간다. T·Esc는 취소(색이 빠져 더미로 돌아가고 입력을 돌려준다).
    /// 기본 보통, 확정한 값은 세션 동안 기억한다. 결과 공간의 "[R] 재대전"도 같은 진화·고르기를 거친다(확정하면 기존 준비 흐름).
    /// 상대 외형(2026-12-02 사용자 확정안): 자유 연습의 상대는 맵 공통 회색 몸이다. 봇이 꺼져 있으면 눈이 없고, 켜면 눈을 뜬다.
    /// R은 예약이다. 두 선수가 땅 위에 서서 잡기·피격·KO 재등장이 아닐 때 위의 진화·고르기를 열고, 확정하면 로비 퇴장과 같은 박자의 도약
    /// → 낙하가 끝나면 준비 비트를 보내 기존 경기 재구성·카운트다운으로 이어진다. 시뮬레이션·기록은 바꾸지 않는다(연출 길이만큼 준비가 늦어진다).
    /// 결과 공간(2026-12-02 사용자 결정): 조작이 잠긴 마지막 DevolveSeconds 동안 P2 색이 위에서부터 빠진 뒤 눈이 감겨 사라지고,
    /// 조작이 풀리는 틱에 봇을 더미 입력으로 바꾼다(봇은 결과 공간에서 움직이지 않는다). 재대전이 시작되면 이 세션이 끈 봇을 다시 켠다.
    /// </summary>
    public sealed class PracticeSession
    {
        /// <summary>보고 있는 페이지를 다 끝낸 뒤 다음 페이지로 넘어가기까지(노란 띠가 지나가는 것을 본 뒤).</summary>
        public const float AutoAdvanceSeconds = 1.1f;
        const uint BotSeed = 0xB07u;
        /// <summary>B로 눈을 뜨고 감는 시간(초).</summary>
        public const float EyeSeconds = .2f;
        /// <summary>진화: 깨어남(눈이 없을 때만), 제자리 점프 전에 차오르는 시간(초). 2026-12-07 사용자 요청으로 0.3·0.35초에서 줄였다.</summary>
        public const float WakeSeconds = .22f, ChargeSeconds = .18f;
        /// <summary>도약 박자(틱, 60Hz). 로비 퇴장(FrontendView_Lobby)과 같다: 눌림 끝, 정점, 낙하 끝, 전체.</summary>
        public const float JumpSquashTicks = 7, JumpApexTicks = 24, JumpFallTicks = 58, JumpTotalTicks = CardCollectionRules.LobbyExitTicks;
        /// <summary>연습 맵이 다 올라온 뒤에만 연출을 시작한다(FrontendView의 연습 맵 구성 40틱).</summary>
        const int MinPracticeTicks = 40;
        /// <summary>결과 공간의 "봇 → 더미" 연출(초): P2 색이 빠지는 시간, 이어서 눈이 감겨 사라지는 시간.</summary>
        public const float DrainSeconds = .6f, EyeCloseSeconds = .25f, DevolveSeconds = DrainSeconds + EyeCloseSeconds;
        /// <summary>
        /// 진화의 제자리 점프(틱, 점프 시작이 0): 눌림 끝, 정점(다 물들며 번쩍임), 착지, 착지 눌림 끝. 착지하는 순간 고르기 줄이 뜬다.
        /// 대결로 나가는 도약(7·24틱)보다 빠르다(2026-12-07 사용자 요청).
        /// </summary>
        public const float HopSquashTicks = 5, HopApexTicks = 17, HopLandTicks = 30, HopEndTicks = 36;
        /// <summary>취소하면 P2 색이 빠지는 시간(초).</summary>
        public const float CancelDrainSeconds = .35f;
        /// <summary>고르기 칸 순서(왼쪽부터).</summary>
        public static readonly BotDifficulty[] Difficulties = { BotDifficulty.Easy, BotDifficulty.Normal, BotDifficulty.Hard };

        readonly MatchRunner runner;
        readonly SfxPlayer sound;
        readonly PracticeBot bot;
        readonly DummyInputSource dummy = new DummyInputSource();
        SimWorld world;
        float advanceAt = -1;
        int advanceFrom = -1;
        bool duelQueued, readySent, devolveCue, devolved;
        float introAge = -1, eyes;
        // 난이도 고르기(2026-12-07). chooseAge는 조작을 받을 수 있을 때만 흐른다.
        bool choosing, choiceInResults, resultsConfirmed, chooseWake, choiceShownCue, wakePulse, cancelPending;
        float chooseAge = -1f, choiceShownAt = -10f, pickChangedAt = -10f, drainRise, drainAge = -1f;
        int pickStep;
        BotDifficulty pick = BotDifficulty.Normal;

        public PracticeSession(MatchRunner runner, SfxPlayer sound = null)
        {
            this.runner = runner;
            this.sound = sound;
            bot = new PracticeBot(() => runner.World, 1, BotSeed);
            runner.Ticked += Observe;
        }

        public PracticeChecklist Checklist { get; private set; } = new PracticeChecklist();

        /// <summary>이 연습 세션에서 체크리스트를 모두 끝낸 시각(Time.unscaledTime, 아직이면 음수). "튜토리얼 완료" 배너가 읽는다.</summary>
        public float CompletedAt { get; private set; } = -10f;

        /// <summary>연습 세션 중(자유 연습과 그 뒤의 대결·결과 공간).</summary>
        public bool Active => world != null && runner.World == world;

        /// <summary>연습 자유 공간(대결 전).</summary>
        public bool Free => Active && world.InPractice;

        /// <summary>연습 상대가 움직이는 봇인지(디버그 F6로 바꾼 예전 봇도 그대로 따른다).</summary>
        public bool BotOn => runner.PracticeOpponent is PracticeBot || runner.PracticeOpponent is BrawlBot;

        /// <summary>
        /// 연습 봇 난이도(2026-12-07, 기본 보통). 세션이 살아 있는 동안 유지하고, 바꾸면 켜져 있는 봇의 다음 판단부터 적용된다.
        /// 대결 시작·재대전의 고르기로 정한다(에디터·개발 빌드는 디버그 F1로도 순환).
        /// </summary>
        public BotDifficulty Difficulty
        {
            get => bot.Difficulty;
            set => bot.Difficulty = value;
        }

        /// <summary>R을 눌러 대결 시작을 기다리는 중(두 선수가 설 때까지).</summary>
        public bool DuelQueued => duelQueued;

        /// <summary>난이도를 고르는 중(자유 연습의 대결 시작 전, 또는 결과 공간의 재대전 전).</summary>
        public bool Choosing => choosing;

        /// <summary>결과 공간에서 난이도를 확정하고 재대전 준비를 보낸 뒤(결과 공간을 떠날 때까지).</summary>
        public bool ResultsConfirmed => resultsConfirmed && InResults;

        /// <summary>고르기 줄이 보이는지: 진화한 봇이 제자리 점프에서 착지하는 순간부터 확정·취소까지.</summary>
        public bool ChoiceShown => choosing && HopTick >= HopLandTicks;

        /// <summary>진화의 제자리 점프 박자(틱, 점프 시작이 0, 그 전은 음수). 고르는 중이 아니면 −1000.</summary>
        public float HopTick => choosing ? (chooseAge - ChooseWakeSeconds - ChargeSeconds) * 60f : -1000f;

        /// <summary>점프 전에 차오르는 진행(0~1, 떨림 세기).</summary>
        public float MorphCharge => choosing ? Mathf.Clamp01((chooseAge - ChooseWakeSeconds) / ChargeSeconds) : 0f;

        /// <summary>고르기 줄이 나타난 시각(Time.unscaledTime).</summary>
        public float ChoiceShownAt => choiceShownAt;

        /// <summary>지금 고른 칸(확정 전). 확정하면 Difficulty가 된다.</summary>
        public BotDifficulty Pick => pick;

        /// <summary>마지막으로 칸을 바꾼 시각(Time.unscaledTime)과 방향(−1, +1, 0).</summary>
        public float PickChangedAt => pickChangedAt;
        public int PickStep => pickStep;

        /// <summary>내 머리 위를 "준비 중"으로 둘 때: 대결 예약(자유 연습)과 난이도를 고르는 중. 확정한 뒤에는 기존 "준비 완료".</summary>
        public bool Preparing => Active && (duelQueued || choosing);

        /// <summary>난이도의 한국어 이름(번역 원문).</summary>
        public static string DifficultyName(BotDifficulty difficulty)
            => difficulty == BotDifficulty.Easy ? "쉬움" : difficulty == BotDifficulty.Hard ? "어려움" : "보통";

        float ChooseWakeSeconds => chooseWake ? WakeSeconds : 0f;

        /// <summary>난이도 글자색(2026-12-07 사용자 결정): 쉬움 = 카드 일반, 보통 = 희귀, 어려움 = 전설 등급색.</summary>
        public static Color DifficultyColor(BotDifficulty difficulty) => MonolithStyle.RarityColor(
            difficulty == BotDifficulty.Easy ? AugmentRarity.Common : difficulty == BotDifficulty.Hard ? AugmentRarity.Legendary : AugmentRarity.Rare);

        /// <summary>상대가 깨어나며 출렁일 때 한 번 참(화면이 몸을 출렁이게 한다).</summary>
        public bool ConsumeWakePulse()
        {
            bool pulse = wakePulse;
            wakePulse = false;
            return pulse;
        }

        /// <summary>대결로 나가는 도약 중(자유 연습에서 난이도를 확정한 뒤, 경기가 시작되기 전).</summary>
        public bool Evolving => introAge >= 0f;

        /// <summary>연출 시작 뒤 지난 시간(초, 연출이 없으면 −1).</summary>
        public float IntroAge => introAge;

        /// <summary>대결로 나가는 도약 박자(틱, 눌림 시작이 0, 확정하자마자 뛴다). 연출이 없으면 −1.</summary>
        public float JumpTick => introAge < 0f ? -1f : introAge * 60f;

        /// <summary>
        /// 상대가 봇으로 진화를 마쳤는지(이름·색이 실제 P2): 고르는 중 제자리 점프 정점 뒤, 대결로 나가는 도약, 결과 공간에서 확정한 뒤.
        /// </summary>
        public bool Evolved => Active && ((choosing && HopTick >= HopApexTicks) || Evolving || ResultsConfirmed);

        /// <summary>연습 대결이 끝난 뒤의 결과 공간.</summary>
        public bool InResults => Active && world.InResultsSpace;

        /// <summary>
        /// 결과 공간의 "봇 → 더미" 연출이 시작된 뒤 지난 시간(초, 시뮬레이션 틱 기준). 조작이 풀리는 틱에 DevolveSeconds가 되도록 그만큼 앞서 시작한다.
        /// 결과 공간이 아니면 −1, 시작 전이면 음수.
        /// </summary>
        public float DevolveAge => InResults
            ? (world.State.Match.PhaseTick - world.FreeSpaceUnlockTick) / 60f + DevolveSeconds : -1f;

        /// <summary>연습 상대(P2)를 그리는 값. 표시 전용.</summary>
        public struct OpponentLook
        {
            /// <summary>맵 공통 회색 몸(자유 연습). 거짓이면 실제 P2 색.</summary>
            public bool Gray;
            /// <summary>FighterView.EyeShow(0 눈 없음, 1 평소, 1 초과 크게 뜸).</summary>
            public float Eyes;
            /// <summary>아래부터 P2 색으로 물든 높이(0~1).</summary>
            public float Rise;
            /// <summary>몸 뒤 후광이 커지고 밝아진 정도(0~1).</summary>
            public float GlowBoost;
        }

        public OpponentLook Look
        {
            get
            {
                if (InResults)
                {
                    // 봇 → 더미: P2 색이 위에서부터 빠지고(아래부터 물들던 진화의 반대), 다 빠지면 눈이 감겨 사라진다.
                    float age = DevolveAge;
                    if (age < 0f) return new OpponentLook { Eyes = 1f };
                    if (age < DevolveSeconds || !(choosing || resultsConfirmed || drainAge >= 0f))
                    {
                        float drain = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(age / DrainSeconds));
                        float open = 1f - Mathf.Clamp01((age - DrainSeconds) / EyeCloseSeconds);
                        return new OpponentLook { Gray = true, Rise = 1f - drain, Eyes = open };
                    }
                    // 재대전 난이도 고르기: 더미가 다시 깨어나 봇으로 진화하고, 확정하면 그대로 결과 공간을 떠난다.
                    if (resultsConfirmed) return new OpponentLook { Eyes = 1f };
                    return ChoiceOrRestLook();
                }
                if (!Free) return new OpponentLook { Eyes = 1f };
                if (!Evolving) return ChoiceOrRestLook();
                return new OpponentLook { Eyes = 1f };
            }
        }

        /// <summary>고르는 중이면 진화하는(다 물든 뒤에는 실제 P2) 모습, 아니면 회색 몸(취소했으면 남은 색이 빠지는 중)과 지금 눈.</summary>
        OpponentLook ChoiceOrRestLook()
        {
            if (choosing)
            {
                ChoiceLook(out float rise, out float eyeShow);
                if (rise >= 1f) return new OpponentLook { Eyes = 1f };
                return new OpponentLook { Gray = true, Eyes = eyeShow, Rise = rise, GlowBoost = rise };
            }
            float rest = drainAge >= 0f ? drainRise * (1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(drainAge / CancelDrainSeconds))) : 0f;
            return new OpponentLook { Gray = true, Eyes = eyes, Rise = rest, GlowBoost = rest };
        }

        /// <summary>
        /// 고르는 중의 모습: 깨어남(눈이 없을 때만) → 아래부터 차오름(처음은 천천히, 정점 직전까지 꾸준히) → 제자리 점프 정점에서 다 물듦(1).
        /// </summary>
        void ChoiceLook(out float rise, out float eyeShow)
        {
            float wake = ChooseWakeSeconds;
            eyeShow = chooseWake ? WakeEyes(chooseAge / WakeSeconds) : 1f;
            if (HopTick >= HopApexTicks) { rise = 1f; eyeShow = 1f; return; }
            float t = Mathf.Clamp01((chooseAge - wake) / (ChargeSeconds + HopApexTicks / 60f));
            rise = Mathf.Clamp01(Mathf.SmoothStep(0f, 1f, t * .85f) / Mathf.SmoothStep(0f, 1f, .85f) * .97f);
        }

        /// <summary>깨어나는 눈: 빠르게 크게(1.25배) 떴다가 평소 크기로 돌아온다.</summary>
        static float WakeEyes(float t)
        {
            t = Mathf.Clamp01(t);
            if (t < .5f) { float k = t / .5f; return 1.25f * (1f - (1f - k) * (1f - k) * (1f - k)); }
            return Mathf.Lerp(1.25f, 1f, Mathf.SmoothStep(0f, 1f, (t - .5f) / .5f));
        }

        /// <summary>매 프레임: 새 연습 월드가 열리면 시작(진행도 새로), 다른 월드로 바뀌면 끝.</summary>
        public void Track()
        {
            var w = runner.World;
            if (world != null && w != world) { world = null; advanceAt = -1; }
            if (world == null && w != null && w.InPractice)
            {
                world = w;
                // 새 연습 세션: 봇이 본 플레이어 습관을 지운다(세션 안의 재대전·맵 바꾸기에는 이어진다).
                bot.ForgetHabits();
                Checklist = new PracticeChecklist();
                Checklist.Progressed += OnProgressed;
                CompletedAt = -10f;
                advanceAt = -1;
                eyes = BotOn ? 1f : 0f;
                devolveCue = devolved = false;
            }
            // 대결이 시작됐거나(자유 연습이 아님) 세션이 끝나면 예약·연출을 지운다. 결과 공간의 고르기는 결과 공간을 떠날 때 지운다.
            if (!Free) ClearDuelStart();
            if (!InResults) ClearResultsChoice();
            SyncHeld();
        }

        void ClearDuelStart()
        {
            duelQueued = false;
            introAge = -1f;
            readySent = false;
            if (!choiceInResults) choosing = false;
        }

        void ClearResultsChoice()
        {
            if (choiceInResults) { choosing = false; choiceInResults = false; }
            resultsConfirmed = false;
        }

        /// <summary>고르는 중·도약 연출·결과 공간 확정 뒤에는 두 선수의 전투 입력을 비운다(A/D를 고르기에 쓴다).</summary>
        void SyncHeld() => runner.PracticeInputHeld = Active && (choosing || (Free && Evolving) || ResultsConfirmed);

        /// <summary>대결 시작 연출을 시작할 수 있는 자세: 땅 위에서 서 있거나 걷는 중(잡기·피격·충전·공중·KO 재등장이 아님).</summary>
        static bool Settled(in FighterState f) =>
            f.Grounded && !SimWorld.AwayInResults(f) && !f.IsLaunched && f.HitstopTicks == 0
            && (f.Action == ActionState.Idle || f.Action == ActionState.Run);

        void Observe(MatchRunner r)
        {
            if (!Active) return;
            Checklist.Observe(r.EventWorld, r.LastStepInput(0));
        }

        void OnProgressed(int page, int task, bool done)
        {
            if (done) sound?.Play(Checklist.PageDone(page) ? Sfx.SetPoint : Sfx.Score, .45f);
            // 모든 쪽을 처음 끝낸 순간 "튜토리얼 완료"를 잠깐 띄운다(2026-12-09 QA 반영, 화면이 CompletedAt을 읽는다).
            if (done && CompletedAt < 0 && Checklist.AllDone) CompletedAt = Time.unscaledTime;
            if (!done || !Checklist.PageDone(page)) return;
            advanceFrom = page;
            advanceAt = Time.unscaledTime + AutoAdvanceSeconds;
        }

        /// <summary>페이지를 넘긴다(직접 넘기면 기다리던 자동 넘김은 취소).</summary>
        public void Flip(int step)
        {
            if (!Active) return;
            advanceAt = -1;
            Checklist.Flip(step);
        }

        public void SetBot(bool on) => SetBot(on, true);

        void SetBot(bool on, bool feedback)
        {
            if (!Active || on == BotOn) return;
            if (on) bot.Reset();
            runner.PracticeOpponent = on ? bot : dummy;
            if (feedback) sound?.Play(Sfx.UiConfirm, .35f);
            // 체크리스트 5쪽 "봇 켜기": 직접(B) 켤 때만 센다(대결 연출이 켜는 것은 세지 않는다).
            if (on && feedback) Checklist.Mark(PracticeChecklist.BotPage, PracticeChecklist.BotToggle);
        }

        /// <summary>T: 다른 경기 맵으로 자유 연습을 처음 상태로 다시 연다. 진행도·연습 상대는 그대로.</summary>
        public void ChangeMap()
        {
            if (!Free || !runner.ChangePracticeMap()) return;
            sound?.Play(Sfx.UiConfirm, .4f);
            world = runner.World;
            if (BotOn) bot.Reset();
        }

        /// <summary>
        /// 봇 대결의 Esc 메뉴 "나가기"와 연습 결과 공간의 Esc(2026-12-09 QA 반영): 결과 처리 없이 자유 연습으로 돌아간다.
        /// 맵 바꾸기처럼 세션이 새 월드를 직접 열어 체크리스트 진행도는 이어진다. 연습 상대는 대결 때 그대로(결과 공간에서 끈 봇은 다시 켠다). 돌아갔으면 참.
        /// </summary>
        public bool ReturnToFree()
        {
            if (!Active || Free || !runner.ReturnToPracticeSpace()) return false;
            world = runner.World;
            ClearDuelStart();
            ClearResultsChoice();
            // 결과 공간에서 이 세션이 끈 봇은 다시 켠다(대결 전과 같은 상대로 돌아간다).
            bool restoreBot = devolved;
            devolveCue = devolved = false;
            drainAge = -1f;
            if (restoreBot) SetBot(true, false);
            else if (BotOn) bot.Reset();
            eyes = BotOn ? 1f : 0f;
            sound?.Play(Sfx.UiBack, .45f);
            SyncHeld();
            return true;
        }

        /// <summary>
        /// R: 대결 시작 예약. 예약 중에 다시 누르면 취소. 두 선수가 서면 난이도 고르기가 열리고, 고르는 중의 R은 확정이다.
        /// 확정하면 진화 연출을 이어 가고 정점에서 봇을 켠다(움직이지 않는 상대와는 대결하지 않는다). 연출이 시작된 뒤에는 받지 않는다.
        /// </summary>
        public void StartDuel()
        {
            if (!Free || Evolving) return;
            if (choosing) { ConfirmChoice(); return; }
            duelQueued = !duelQueued;
            sound?.Play(duelQueued ? Sfx.Ready : Sfx.UiBack, .5f);
        }

        void BeginChoice(bool results)
        {
            choosing = true;
            choiceInResults = results;
            chooseAge = 0f;
            chooseWake = eyes < .5f;
            choiceShownCue = false;
            choiceShownAt = -10f;
            drainAge = -1f;
            cancelPending = false;
            pick = bot.Difficulty;
            pickChangedAt = -10f;
            pickStep = 0;
            wakePulse = chooseWake;
            if (chooseWake) sound?.Play(Sfx.CardWake, .5f);
            SyncHeld();
        }

        /// <summary>결과 공간의 재대전(R·O): 조작이 풀린 뒤 더미가 다시 깨어나 봇으로 진화하고 난이도 고르기를 연다. 열었으면 참.</summary>
        public bool BeginResultsChoice()
        {
            if (!InResults || choosing || resultsConfirmed || DevolveAge < DevolveSeconds) return false;
            eyes = 0f;
            BeginChoice(true);
            return true;
        }

        /// <summary>고른 칸을 바꾼다(끝에서 더 가면 그대로).</summary>
        public void StepPick(int step)
        {
            if (!ChoiceShown || step == 0) return;
            int index = System.Array.IndexOf(Difficulties, pick);
            int next = Mathf.Clamp(index + step, 0, Difficulties.Length - 1);
            if (next == index) { sound?.Play(Sfx.UiError, .25f); return; }
            SetPick(next, step);
        }

        /// <summary>칸 번호(왼쪽부터 0)로 고른다.</summary>
        public void SelectPick(int index)
        {
            if (!ChoiceShown || index < 0 || index >= Difficulties.Length) return;
            int current = System.Array.IndexOf(Difficulties, pick);
            if (index != current) SetPick(index, index > current ? 1 : -1);
        }

        void SetPick(int index, int step)
        {
            pick = Difficulties[index];
            pickChangedAt = Time.unscaledTime;
            pickStep = step;
            sound?.Play(Sfx.UiFocus, .4f);
        }

        /// <summary>
        /// 확정: 고른 난이도를 봇에 적용한다. 자유 연습은 두 선수가 함께 뛰어 빠지는 도약으로 가고(준비 비트는 낙하 끝에),
        /// 결과 공간은 결과 공간을 떠날 때까지 입력을 비운다(준비는 화면이 기존 흐름으로 보낸다). 고르기 줄이 보이기 전에는 받지 않는다.
        /// </summary>
        public bool ConfirmChoice()
        {
            if (!ChoiceShown) return false;
            Difficulty = pick;
            choosing = false;
            sound?.Play(Sfx.Ready, .5f);
            // 체크리스트 5쪽 "대결 시작": 난이도를 확정한 순간 센다(완료 소리·튜토리얼 완료는 OnProgressed).
            Checklist.Mark(PracticeChecklist.BotPage, PracticeChecklist.BotDuel);
            if (choiceInResults)
            {
                choiceInResults = false;
                resultsConfirmed = true;
            }
            else
            {
                introAge = 0f;
                readySent = false;
                eyes = 1f;
            }
            SyncHeld();
            return true;
        }

        /// <summary>
        /// T·Esc: 예약·고르기를 취소한다. 차오른 색이 빠지고(눈은 봇이 꺼져 있으면 감긴다) 입력을 돌려준다. 진화 중(줄이 뜨기 전)이면
        /// 착지할 때 취소한다(점프 도중 끊지 않게). 취소했거나 취소를 예약했으면 참.
        /// </summary>
        public bool CancelChoice()
        {
            if (!Active) return false;
            if (choosing && !ChoiceShown)
            {
                cancelPending = true;
                return true;
            }
            if (choosing)
            {
                ChoiceLook(out drainRise, out float open);
                drainAge = 0f;
                eyes = Mathf.Min(1f, open);
                choosing = false;
                choiceInResults = false;
            }
            else if (duelQueued && Free) duelQueued = false;
            else if (ResultsConfirmed)
            {
                drainRise = 1f;
                drainAge = 0f;
                eyes = 1f;
                resultsConfirmed = false;
            }
            else return false;
            sound?.Play(Sfx.UiBack, .5f);
            SyncHeld();
            return true;
        }

        /// <summary>예약을 확인하고 연출을 진행한다. 연출 시간은 조작을 받을 수 있을 때만 흐른다(Esc 메뉴 동안 멈춤).</summary>
        void UpdateDuelStart(bool input)
        {
            if (!Free) { ClearDuelStart(); return; }
            if (duelQueued && !Evolving)
            {
                var s = runner.World.State;
                if (s.Match.PhaseTick >= MinPracticeTicks && Settled(s.Fighter0) && Settled(s.Fighter1))
                {
                    duelQueued = false;
                    BeginChoice(false);
                }
            }
            if (!Evolving) return;
            if (input) introAge += Time.unscaledDeltaTime;
            SetBot(true, false);
            // 낙하가 끝나면 준비 비트를 보낸다. 받지 못했으면(메뉴가 막는 중) 다음 프레임에 다시 보낸다.
            if (!readySent && JumpTick >= JumpTotalTicks)
            {
                int slot = runner.LocalPlayerSlot;
                readySent = runner.IsReadyToggled(slot) || runner.ToggleReady(slot);
            }
        }

        /// <summary>
        /// 결과 공간: 연출이 시작되면 소리를 내고(색·눈은 Look), 연출이 끝나 조작이 풀리는 틱에 봇을 더미 입력으로 바꾼다.
        /// 결과 공간을 떠나 재대전이 시작되면 이 세션이 끈 봇만 다시 켠다(디버그로 바꾼 상대는 건드리지 않는다).
        /// </summary>
        void UpdateResultsOpponent()
        {
            if (InResults)
            {
                float age = DevolveAge;
                if (!devolveCue && age >= 0f)
                {
                    devolveCue = true;
                    if (BotOn) sound?.Play(Sfx.UiBack, .4f);
                }
                if (!devolved && age >= DevolveSeconds && BotOn)
                {
                    devolved = true;
                    SetBot(false, false);
                }
                return;
            }
            devolveCue = false;
            if (!devolved || Free) return;
            devolved = false;
            SetBot(true, false);
        }

        /// <summary>
        /// 진화·고르는 시간을 흘리고(조작을 받을 수 있을 때만), 차오르기 시작할 때 소리를 낸다. 취소 뒤 색 빠짐도 여기서 흐른다.
        /// 고르는 동안의 칸 이동: A/D·←/→, 1/2/3(숫자패드 포함), 마우스 휠(위 = 왼쪽), 결과 공간의 T 취소. R·Esc·클릭은 화면(FrontendController)이 넘긴다.
        /// </summary>
        void UpdateChoice(bool input)
        {
            float dt = Time.unscaledDeltaTime;
            if (drainAge >= 0f && !choosing)
            {
                drainAge += dt;
                if (drainAge >= CancelDrainSeconds) drainAge = -1f;
            }
            if (!choosing || !input) return;
            float wake = ChooseWakeSeconds;
            bool charging = chooseAge >= wake;
            chooseAge += dt;
            if (!charging && chooseAge >= wake) sound?.Play(Sfx.Charge1, .45f);
            if (!choiceShownCue && ChoiceShown)
            {
                // 진화 도중 누른 취소는 착지할 때 한다(줄은 뜨지 않는다).
                if (cancelPending) { CancelChoice(); return; }
                choiceShownCue = true;
                choiceShownAt = Time.unscaledTime;
            }
            var k = Keyboard.current;
            if (k != null)
            {
                if (k.aKey.wasPressedThisFrame || k.leftArrowKey.wasPressedThisFrame) StepPick(-1);
                if (k.dKey.wasPressedThisFrame || k.rightArrowKey.wasPressedThisFrame) StepPick(1);
                if (k.digit1Key.wasPressedThisFrame || k.numpad1Key.wasPressedThisFrame) SelectPick(0);
                if (k.digit2Key.wasPressedThisFrame || k.numpad2Key.wasPressedThisFrame) SelectPick(1);
                if (k.digit3Key.wasPressedThisFrame || k.numpad3Key.wasPressedThisFrame) SelectPick(2);
                // 자유 연습의 T는 Update가 받는다(취소한 같은 프레임에 맵을 바꾸지 않게).
                if (choiceInResults && k.tKey.wasPressedThisFrame) { CancelChoice(); return; }
            }
            var mouse = Mouse.current;
            if (mouse != null)
            {
                float wheel = mouse.scroll.ReadValue().y;
                if (wheel > .01f) StepPick(-1);
                else if (wheel < -.01f) StepPick(1);
            }
        }

        /// <param name="input">조작을 받을 수 있는지(메뉴·이름 입력·Esc 메뉴가 아님).</param>
        /// <param name="resultsInput">결과 공간에서 조작을 받을 수 있는지(재대전 난이도 고르기).</param>
        public void Update(bool input, bool resultsInput = false)
        {
            Track();
            if (!Active) return;
            UpdateResultsOpponent();
            UpdateChoice(choiceInResults ? resultsInput : input);
            UpdateDuelStart(input);
            SyncHeld();
            if (Free && !Evolving && !choosing) eyes = Mathf.MoveTowards(eyes, BotOn ? 1f : 0f, Time.unscaledDeltaTime / EyeSeconds);
            else if (Evolving) eyes = 1f;
            else if (InResults && !choosing && !resultsConfirmed) eyes = Mathf.MoveTowards(eyes, 0f, Time.unscaledDeltaTime / EyeSeconds);
            if (advanceAt > 0 && Time.unscaledTime >= advanceAt)
            {
                advanceAt = -1;
                if (Checklist.CurrentPage == advanceFrom)
                {
                    int next = Checklist.NextUnfinished(advanceFrom);
                    if (next >= 0) Checklist.ShowPage(next);
                }
            }
            var k = Keyboard.current;
            if (!input || k == null) return;
            if (k.commaKey.wasPressedThisFrame) Flip(-1);
            if (k.periodKey.wasPressedThisFrame) Flip(1);
            if (!Free) return;
            if (k.rKey.wasPressedThisFrame) StartDuel();
            // 예약·고르기·연출 중에는 상대와 맵을 바꾸지 않는다(예약·고르는 중의 T는 취소, 2026-12-07 사용자 요청으로 B에서 옮김).
            if (duelQueued || choosing || Evolving)
            {
                if (!Evolving && k.tKey.wasPressedThisFrame) CancelChoice();
                return;
            }
            if (k.bKey.wasPressedThisFrame) SetBot(!BotOn);
            if (k.tKey.wasPressedThisFrame) ChangeMap();
        }
    }
}
