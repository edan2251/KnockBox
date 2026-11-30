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
    /// </summary>
    public sealed class PracticeSession
    {
        /// <summary>보고 있는 페이지를 다 끝낸 뒤 다음 페이지로 넘어가기까지(노란 띠가 지나가는 것을 본 뒤).</summary>
        public const float AutoAdvanceSeconds = 1.1f;
        const uint BotSeed = 0xB07u;

        readonly MatchRunner runner;
        readonly SfxPlayer sound;
        readonly BrawlBot bot;
        readonly DummyInputSource dummy = new DummyInputSource();
        SimWorld world;
        float advanceAt = -1;
        int advanceFrom = -1;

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
            }
        }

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

        public void SetBot(bool on)
        {
            if (!Active || on == BotOn) return;
            if (on) bot.Reset();
            runner.PracticeOpponent = on ? bot : dummy;
            sound?.Play(Sfx.UiConfirm, .35f);
        }

        /// <summary>T: 다른 경기 맵으로 자유 연습을 처음 상태로 다시 연다. 진행도·연습 상대는 그대로.</summary>
        public void ChangeMap()
        {
            if (!Free || !runner.ChangePracticeMap()) return;
            sound?.Play(Sfx.UiConfirm, .4f);
            world = runner.World;
            if (BotOn) bot.Reset();
        }

        /// <summary>R: 대결 시작. 봇이 꺼져 있으면 켜고 시작한다(움직이지 않는 상대와는 대결하지 않는다).</summary>
        public void StartDuel()
        {
            if (!Free) return;
            sound?.Play(Sfx.Ready, .5f);
            SetBot(true);
            int slot = runner.LocalPlayerSlot;
            if (!runner.IsReadyToggled(slot)) runner.ToggleReady(slot);
        }

        /// <param name="input">조작을 받을 수 있는지(메뉴·이름 입력·Esc 메뉴가 아님).</param>
        public void Update(bool input)
        {
            Track();
            if (!Active) return;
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
            if (k.bKey.wasPressedThisFrame) SetBot(!BotOn);
            if (k.tKey.wasPressedThisFrame) ChangeMap();
            if (k.rKey.wasPressedThisFrame) StartDuel();
        }
    }
}
