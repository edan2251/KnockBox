using System;
using Knockbox.Simulation;

namespace Knockbox.Game
{
    /// <summary>UI 클릭을 기존 선택 버튼 비트로 전달한다. 온라인도 락스텝에 입력이 확정된 뒤에만 획득한다.</summary>
    public sealed class FrontendInputSource : IInputSource
    {
        readonly Func<SimWorld> world;
        readonly Func<bool> blocked;
        readonly IInputSource combat;
        readonly int player;
        readonly bool automaticPick;
        int queued = -1, queuedRound = -1, observedRound = -1;
        MatchPhase observedPhase = MatchPhase.MatchEnd;
        InputButtons awaitingRelease, lastRaw;
        SimWorld readyWorld;
        int readyRound = -1;
        readonly Func<bool> pointerOverButton;
        MatchCommand command;
        public IInputSource Combat => combat;

        /// <summary>
        /// 참이면 연습 자유 공간·결과 공간에서 전투 입력을 비운다(준비 비트는 그대로). 연습 대결 시작 연출(2026-12-02)과 봇 난이도 고르기(2026-12-07) 동안 두 선수를 세워 둔다.
        /// 누르고 있던 버튼은 풀린 뒤 한 번 뗄 때까지 막는다.
        /// </summary>
        public Func<bool> Held { get; set; }

        /// <summary>
        /// 참이면 자동 카드 선택을 미룬다. 연습 대결에서 모놀리스 무대가 봇의 고민(비석 훑기)을 보여 준 뒤 직접 고른다(2026-12-02).
        /// 무대가 없으면 참이 되지 않아 기존 자동 선택(120틱)이 그대로 돈다.
        /// </summary>
        public Func<MatchState, bool> PickPaced { get; set; }

        /// <summary>자동 선택이 고르는 선택지 번호. 연습 봇의 고민 연출도 같은 카드로 끝나야 해서 공개한다.</summary>
        public static int AutomaticOption(in MatchState m, int player) => m.GetPicks(player) % m.OptionCount;

        /// <summary>자동 선택이 실제로 고르는 선택지 번호: 연습 봇이면 봇의 카드 고르기(2026-12-07 3단계), 아니면 기존 자동 선택.</summary>
        public static int AutomaticOption(SimWorld w, IInputSource combat, int player) =>
            combat is PracticeBot bot ? bot.ChooseCard(w, player) : AutomaticOption(w.State.Match, player);

        public bool RequestMatchCommand(MatchCommand value)
        {
            var w = world();
            if (w == null || value == MatchCommand.None || !SimWorld.CanForfeit(w.State.Match, w.Config.Match)) return false;
            command = value;
            return true;
        }

        /// <param name="pointerOverButton">결과 공간의 화면 버튼 위인지. 버튼을 누른 클릭은 뗄 때까지 공격·잡기로 보내지 않는다.</param>
        public FrontendInputSource(Func<SimWorld> world, Func<bool> blocked, IInputSource combat, int player, bool automaticPick = false,
            Func<bool> pointerOverButton = null)
        {
            this.world = world; this.blocked = blocked; this.combat = combat;
            this.player = player; this.automaticPick = automaticPick; this.pointerOverButton = pointerOverButton;
        }

        /// <summary>결과 공간에서 다시하기 준비를 켰는지(이 선수의 의도, 확정 전).</summary>
        public bool ReadyToggled
        {
            get
            {
                var w = world();
                return w != null && readyWorld == w && readyRound == w.State.Match.Round && FreeInput(w);
            }
        }

        /// <summary>준비 비트로 다음 단계를 정하는 자유 공간(결과 공간·로비·연습 자유 공간, 2026-11-30).</summary>
        static bool FreeInput(SimWorld w) => w.InFreeSpace || w.InPractice;

        /// <summary>결과 공간의 다시하기 준비를 켜고 끈다. 켜진 동안 준비 비트를 계속 보낸다(KO·공격과 무관). 연습 자유 공간은 잠금 없이 바로 받는다.</summary>
        public bool ToggleReady()
        {
            var w = world();
            if (w == null || blocked() || !FreeInput(w) || (!w.InPractice && w.State.Match.PhaseTick < w.FreeSpaceUnlockTick)) return false;
            if (ReadyToggled) { readyWorld = null; readyRound = -1; }
            else { readyWorld = w; readyRound = w.State.Match.Round; }
            return true;
        }

        /// <summary>결과 공간: 일반 전투 입력에 준비 비트를 더한다. 단계에 들어올 때 누르고 있던 버튼과 화면 버튼 클릭은 뗄 때까지 막는다.</summary>
        InputFrame ResultsFrame(SimWorld w, int tick, bool entered)
        {
            var m = w.State.Match;
            if (automaticPick && w.Config.Match.RematchBothHold && !w.InPractice && m.PhaseTick >= w.FreeSpaceUnlockTick + 15 && !ReadyToggled) ToggleReady();
            var frame = combat?.Poll(tick) ?? default;
            var raw = frame.Buttons;
            // 연습 결과 공간의 재대전 난이도 고르기(2026-12-07)도 A/D를 고르기에 쓰므로 같은 방식으로 비운다.
            if ((w.InPractice || w.InResultsSpace) && Held != null && Held())
            {
                awaitingRelease |= raw;
                lastRaw = raw;
                return ReadyToggled ? new InputFrame(0, 0, SimWorld.ReadyButton) : default;
            }
            // 결과 공간의 조작 잠금 동안 누르기 시작한 버튼도 잠금이 풀린 뒤 한 번 뗄 때까지 막는다(2026-11-20: 발표 중 누르고 있던 키가 풀리는 순간 펀치·잡기로 나가지 않게).
            if (entered || (w.InResultsSpace && m.PhaseTick < w.FreeSpaceUnlockTick)) awaitingRelease = raw;
            else
            {
                const InputButtons pointerButtons = InputButtons.Attack | InputButtons.Grab | InputButtons.Charge;
                if (pointerOverButton != null && pointerOverButton()) awaitingRelease |= raw & ~lastRaw & pointerButtons;
                awaitingRelease &= raw;
            }
            lastRaw = raw;
            frame.Buttons &= ~(awaitingRelease | SimWorld.ReadyButton);
            if (ReadyToggled) frame.Buttons |= SimWorld.ReadyButton;
            return frame;
        }

        public bool Choose(int option)
        {
            var w = world();
            if (w == null || !w.Config.Match.CollectCardsOnly || w.State.Match.Phase != MatchPhase.SetPick
                || w.State.Match.Picker != player || w.State.Match.PickedAt >= 0
                || option < 0 || option >= w.State.Match.OptionCount || queued >= 0) return false;
            queued = option;
            queuedRound = w.State.Match.Round;
            return true;
        }

        public InputFrame Poll(int tick)
        {
            var w = world();
            if (w == null) return default;
            if (command != MatchCommand.None)
            {
                if (SimWorld.CanForfeit(w.State.Match, w.Config.Match))
                    return new InputFrame(0, 0, InputButtons.None, 0, command);
                command = MatchCommand.None;
            }
            if (blocked())
            {
                // 누르고 있던 포인터 버튼은 메뉴를 닫은 뒤 실제로 뗄 때까지 다시 보내지 않는다.
                var raw = combat?.Poll(tick) ?? default;
                awaitingRelease |= raw.Buttons; lastRaw = raw.Buttons;
                observedRound = -1; queued = -1; readyRound = -1; readyWorld = null;
                return default;
            }
            if (!w.Config.Match.CollectCardsOnly) return combat?.Poll(tick) ?? default;
            var m = w.State.Match;
            bool entered = observedPhase != m.Phase || observedRound != m.Round;
            observedPhase = m.Phase; observedRound = m.Round;
            if (FreeInput(w))
            {
                queued = -1;
                return ResultsFrame(w, tick, entered);
            }
            if (m.Phase == MatchPhase.MatchEnd)
            {
                queued = -1;
                // O 클릭은 기존 Attack 홀드로 유지한다. 확정된 양쪽 PrevButtons가 준비 표시와 재시작의 근거다.
                // 전투 중 누른 마우스/키는 결과 화면을 넘길 수 없다.
                // 오프라인은 어느 한쪽 입력만으로 재시작하므로 연습 봇이 자동 준비하면 사용자의 O를 건너뛴다.
                if (automaticPick && w.Config.Match.RematchBothHold && m.PhaseTick >= w.Config.Match.MatchEndMinTicks + 15) ReadyForRematch();
                return readyWorld == w && readyRound == m.Round && m.PhaseTick >= w.Config.Match.MatchEndMinTicks
                    ? new InputFrame(0, 0, InputButtons.Attack) : default;
            }
            readyRound = -1; readyWorld = null;
            if (m.Phase != MatchPhase.SetPick)
            {
                queued = -1;
                if (m.Phase != MatchPhase.Fighting && m.Phase != MatchPhase.MatchEnd) return default;
                var frame = combat?.Poll(tick) ?? default;
                if (pointerOverButton?.Invoke() == true)
                    awaitingRelease |= frame.Buttons & (InputButtons.Attack | InputButtons.Grab | InputButtons.Charge);
                // 화면을 넘길 때 누르고 있던 버튼은 실제로 뗀 뒤 다시 눌러야 한다.
                if (entered) { awaitingRelease = frame.Buttons; return default; }
                awaitingRelease &= frame.Buttons;
                frame.Buttons &= ~awaitingRelease;
                return frame;
            }
            if (entered) return default;
            if (m.Picker != player || m.PickedAt >= 0) { queued = -1; return default; }
            int automaticAt = CardCollectionRules.HasCountIn(w.Config.Match) ? 120 : 45;
            if (automaticPick && m.PhaseTick >= automaticAt && queued < 0 && !(PickPaced?.Invoke(m) ?? false)) Choose(AutomaticOption(w, combat, player));
            if (queued < 0 || queuedRound != m.Round) return default;
            int choice = queued;
            queued = -1;
            return new InputFrame(0, 0, MatchFlow.OptionButton(choice));
        }

        public bool ReadyForRematch()
        {
            var w = world();
            if (w == null || blocked() || !w.Config.Match.CollectCardsOnly || w.State.Match.Phase != MatchPhase.MatchEnd
                || w.State.Match.PhaseTick < w.Config.Match.MatchEndMinTicks || (readyWorld == w && readyRound == w.State.Match.Round)) return false;
            readyWorld = w; readyRound = w.State.Match.Round;
            return true;
        }
    }
}
