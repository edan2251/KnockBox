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
    /// 상대 외형(2026-12-02 사용자 확정안): 자유 연습의 상대는 맵 공통 회색 몸이다. 봇이 꺼져 있으면 눈이 없고, 켜면 눈을 뜬다.
    /// R은 예약이다. 두 선수가 땅 위에 서서 잡기·피격·KO 재등장이 아닐 때 대결 시작 연출("더미가 봇으로 진화")을 시작하고,
    /// 그동안 두 선수의 전투 입력을 비운다: 깨어남(눈이 없을 때만) → 아래부터 P2 색으로 차오름 → 로비 퇴장과 같은 박자의 도약(정점에서 다 물듦)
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
        /// <summary>대결 시작 연출: 깨어남(눈이 없을 때만), 점프 전에 차오르는 시간(초).</summary>
        public const float WakeSeconds = .3f, ChargeSeconds = .35f;
        /// <summary>도약 박자(틱, 60Hz). 로비 퇴장(FrontendView_Lobby)과 같다: 눌림 끝, 정점, 낙하 끝, 전체.</summary>
        public const float JumpSquashTicks = 7, JumpApexTicks = 24, JumpFallTicks = 58, JumpTotalTicks = CardCollectionRules.LobbyExitTicks;
        /// <summary>연습 맵이 다 올라온 뒤에만 연출을 시작한다(FrontendView의 연습 맵 구성 40틱).</summary>
        const int MinPracticeTicks = 40;
        /// <summary>결과 공간의 "봇 → 더미" 연출(초): P2 색이 빠지는 시간, 이어서 눈이 감겨 사라지는 시간.</summary>
        public const float DrainSeconds = .6f, EyeCloseSeconds = .25f, DevolveSeconds = DrainSeconds + EyeCloseSeconds;

        readonly MatchRunner runner;
        readonly SfxPlayer sound;
        readonly BrawlBot bot;
        readonly DummyInputSource dummy = new DummyInputSource();
        SimWorld world;
        float advanceAt = -1;
        int advanceFrom = -1;
        bool duelQueued, introWake, readySent, devolveCue, devolved;
        float introAge = -1, eyes;

        public PracticeSession(MatchRunner runner, SfxPlayer sound = null)
        {
            this.runner = runner;
            this.sound = sound;
            bot = new BrawlBot(() => runner.World, 1, BotSeed);
            runner.Ticked += Observe;
        }

        public PracticeChecklist Checklist { get; private set; } = new PracticeChecklist();

        /// <summary>연습 세션 중(자유 연습과 그 뒤의 대결·결과 공간).</summary>
        public bool Active => world != null && runner.World == world;

        /// <summary>연습 자유 공간(대결 전).</summary>
        public bool Free => Active && world.InPractice;

        /// <summary>연습 상대가 움직이는 봇인지(디버그 F6로 바꾼 상대도 그대로 따른다).</summary>
        public bool BotOn => runner.PracticeOpponent is BrawlBot;

        /// <summary>R을 눌러 대결 시작을 기다리는 중(두 선수가 설 때까지).</summary>
        public bool DuelQueued => duelQueued;

        /// <summary>대결 시작 연출 중(입력을 비운 뒤, 경기가 시작되기 전).</summary>
        public bool Evolving => introAge >= 0f;

        /// <summary>연출 시작 뒤 지난 시간(초, 연출이 없으면 −1).</summary>
        public float IntroAge => introAge;

        /// <summary>이번 연출이 깨어남(눈 뜨기)으로 시작했는지.</summary>
        public bool IntroWake => introWake;

        /// <summary>도약이 시작되는 연출 시각(초): 깨어남 + 점프 전 차오름.</summary>
        public float JumpStartSeconds => (introWake ? WakeSeconds : 0f) + ChargeSeconds;

        /// <summary>도약 박자(틱, 눌림 시작이 0). 연출이 없으면 −1, 도약 전이면 음수.</summary>
        public float JumpTick => introAge < 0f ? -1f : (introAge - JumpStartSeconds) * 60f;

        /// <summary>도약 정점을 지나 실제 P2로 물든 뒤(이름·색이 바뀐다).</summary>
        public bool Evolved => Evolving && JumpTick >= JumpApexTicks;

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
                    float drain = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(age / DrainSeconds));
                    float open = 1f - Mathf.Clamp01((age - DrainSeconds) / EyeCloseSeconds);
                    return new OpponentLook { Gray = true, Rise = 1f - drain, Eyes = open };
                }
                if (!Free) return new OpponentLook { Eyes = 1f };
                if (!Evolving) return new OpponentLook { Gray = true, Eyes = eyes };
                if (Evolved) return new OpponentLook { Eyes = 1f };
                float wake = introWake ? WakeSeconds : 0f;
                float eyeShow = introWake ? WakeEyes(introAge / WakeSeconds) : 1f;
                // 점프 전에 차오르기 시작해 정점에서 다 물든다(처음은 천천히, 정점 직전까지 꾸준히 오른다).
                float t = Mathf.Clamp01((introAge - wake) / (ChargeSeconds + JumpApexTicks / 60f));
                float rise = Mathf.SmoothStep(0f, 1f, t * .85f) / Mathf.SmoothStep(0f, 1f, .85f);
                rise = Mathf.Clamp01(rise);
                return new OpponentLook { Gray = true, Eyes = eyeShow, Rise = rise, GlowBoost = rise };
            }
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
                Checklist = new PracticeChecklist();
                Checklist.Progressed += OnProgressed;
                advanceAt = -1;
                eyes = BotOn ? 1f : 0f;
                devolveCue = devolved = false;
            }
            // 대결이 시작됐거나(자유 연습이 아님) 세션이 끝나면 예약·연출을 지운다.
            if (!Free) ClearDuelStart();
        }

        void ClearDuelStart()
        {
            duelQueued = false;
            introAge = -1f;
            readySent = false;
            runner.PracticeInputHeld = false;
        }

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
        /// R: 대결 시작 예약. 다시 누르면 취소(연출이 시작된 뒤에는 취소하지 않는다). 두 선수가 서면 진화 연출을 시작하고,
        /// 정점에서 봇을 켠다(움직이지 않는 상대와는 대결하지 않는다).
        /// </summary>
        public void StartDuel()
        {
            if (!Free || Evolving) return;
            duelQueued = !duelQueued;
            sound?.Play(duelQueued ? Sfx.Ready : Sfx.UiBack, .5f);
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
                    introAge = 0f;
                    introWake = eyes < .5f;
                    readySent = false;
                    runner.PracticeInputHeld = true;
                }
            }
            if (!Evolving) return;
            if (input) introAge += Time.unscaledDeltaTime;
            if (Evolved) SetBot(true, false);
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

        /// <param name="input">조작을 받을 수 있는지(메뉴·이름 입력·Esc 메뉴가 아님).</param>
        public void Update(bool input)
        {
            Track();
            if (!Active) return;
            UpdateResultsOpponent();
            UpdateDuelStart(input);
            if (Free && !Evolving) eyes = Mathf.MoveTowards(eyes, BotOn ? 1f : 0f, Time.unscaledDeltaTime / EyeSeconds);
            else if (Evolving) eyes = 1f;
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
            // 예약·연출 중에는 상대와 맵을 바꾸지 않는다.
            if (duelQueued || Evolving) return;
            if (k.bKey.wasPressedThisFrame) SetBot(!BotOn);
            if (k.tKey.wasPressedThisFrame) ChangeMap();
        }
    }
}
