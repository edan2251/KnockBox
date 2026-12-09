using System;
using Knockbox.Simulation;

namespace Knockbox.Game.UI
{
    /// <summary>
    /// 연습 체크리스트(2026-11-30 연습 모드 개편): 페이지별 과제와 진행 횟수, 그리고 확정된 시뮬레이션 결과로 내 성공만 세는 규칙.
    /// - 지금 펼친 페이지의 과제만 센다(보지 않는 페이지는 진행하지 않는다).
    /// - 연습 자유 공간과 대결의 싸움 단계에서만 센다(카운트다운·KO 연출·결과 공간은 세지 않는다).
    /// - 행위자 이벤트는 선수 번호가 나(P1)일 때, 피해자 이벤트(잡힘·던져짐)는 피해자가 상대일 때만 센다. 두 명뿐이라 그때 행위자는 나다.
    /// - 진행도는 시뮬레이션 밖(화면 계층)에 있어 맵 바꾸기·대결과 무관하게 연습을 나갈 때까지 남는다.
    /// 판정·기록과 무관한 화면 전용 집계이며 시뮬레이션 상태를 읽기만 한다.
    /// </summary>
    public sealed class PracticeChecklist
    {
        /// <summary>과제 하나: 기술 이름, 조작 안내(토큰: {A} 키 아이콘, {LMB}/{RMB} 마우스, {@이름} 다른 기술 강조), 목표 횟수.</summary>
        public readonly struct Task
        {
            public readonly string Name, Hint;
            public readonly int Target;
            public Task(string name, string hint, int target) { Name = name; Hint = hint; Target = target; }
        }

        public readonly struct Page
        {
            public readonly string Title;
            public readonly Task[] Tasks;
            public Page(string title, params Task[] tasks) { Title = title; Tasks = tasks; }
        }

        // 과제 번호(페이지, 순서). Count가 아래 판정과 같은 순서를 쓴다.
        public const int Move = 0, Jump = 1, AirJump = 2, Climb = 3;
        public const int QuickLunge = 0, StrongLunge = 1;
        public const int GrabReady = 0, Grab = 1, Throw = 2;
        public const int WallBreak = 0, FragmentThrow = 1;
        public const int BotToggle = 0, BotDuel = 1;
        public const int BasicsPage = 0, LungePage = 1, GrabPage = 2, TerrainPage = 3, BotPage = 4;

        /// <summary>사용자가 정한 과제 목록(2026-11-30). 문구의 가운데 점 대신 "/"를 쓴다.</summary>
        public static readonly Page[] Pages =
        {
            new Page("기본 조작",
                new Task("이동", "{A} / {D}로 좌우 이동", 1),
                new Task("점프", "{Space}로 점프", 1),
                new Task("이단점프", "{@점프} 중에 {Space} 한 번 더", 1),
                new Task("벽타기", "벽에 붙어서 {A}+{W} 또는 {D}+{W}", 1)),
            new Page("박치기",
                new Task("빠른 박치기", "{RMB} 짧게 누른 뒤 떼기", 2),
                new Task("강한 박치기", "{RMB} 길게 누른 뒤 떼기", 2)),
            new Page("잡기 / 던지기",
                new Task("잡기 준비", "{LMB} 길게 누르기", 1),
                new Task("잡기", "주변에서 {LMB} 누르기, 또는 누른 채 다가가 떼기", 1),
                new Task("던지기", "{@잡기} 후 {LMB} 다시 누르기", 2)),
            new Page("지형 파괴 / 파편",
                new Task("벽 파괴", "벽에 상대를 {@던지기} 또는 {@강한 박치기}", 3),
                new Task("파편 던지기", "상대를 벽에 {@던지기}한 뒤, 떨어진 파편을 {@잡기} 후 {@던지기}", 2)),
            // 5쪽(2026-12-09 QA 반영): B·R은 시뮬레이션 사건이 아니라 PracticeSession이 Mark로 직접 센다.
            new Page("봇과 대결",
                new Task("봇 켜기", "{B}로 연습 상대 봇 켜기 / 끄기", 1),
                new Task("대결 시작", "{R}로 난이도를 고른 뒤 {R}로 시작", 1)),
        };

        /// <summary>땅에서 걸은 것으로 볼 연속 틱(0.5초)과 벽을 탄 것으로 볼 연속 틱(0.3초).</summary>
        public const int WalkTicks = 30, ClimbTicks = 18;
        /// <summary>걷기로 볼 가로 속도(유닛/초).</summary>
        public const float WalkSpeed = 1f;
        /// <summary>던진 상대가 벽을 깬 것을 내 던지기로 볼 시간(틱). 던져진 상태가 끝난 직후의 충돌까지 포함한다.</summary>
        public const int ThrowBreakWindow = 60;

        readonly int[][] counts;
        int walk, climb;
        int lastLungeTick = -1, lastThrowTick = -1;
        int countedLungeBreak = -1, countedThrowBreak = -1;
        int lastTick = -1;

        public PracticeChecklist()
        {
            counts = new int[Pages.Length][];
            for (int p = 0; p < Pages.Length; p++) counts[p] = new int[Pages[p].Tasks.Length];
        }

        /// <summary>지금 펼친 페이지(이 페이지의 과제만 센다).</summary>
        public int CurrentPage { get; private set; }

        /// <summary>과제 하나가 오르면(페이지, 과제, 목표를 채웠는지). 화면이 하이라이트·자동 넘김에 쓴다.</summary>
        public event Action<int, int, bool> Progressed;

        public int Count(int page, int task) => counts[page][task];
        public bool IsDone(int page, int task) => counts[page][task] >= Pages[page].Tasks[task].Target;

        public bool PageDone(int page)
        {
            for (int t = 0; t < counts[page].Length; t++) if (!IsDone(page, t)) return false;
            return true;
        }

        public bool AllDone
        {
            get
            {
                for (int p = 0; p < Pages.Length; p++) if (!PageDone(p)) return false;
                return true;
            }
        }

        /// <summary>지금 페이지에서 아직 끝나지 않은 첫 과제(없으면 -1).</summary>
        public int CurrentTask
        {
            get
            {
                for (int t = 0; t < counts[CurrentPage].Length; t++) if (!IsDone(CurrentPage, t)) return t;
                return -1;
            }
        }

        public void Flip(int step)
        {
            int n = Pages.Length;
            CurrentPage = ((CurrentPage + step) % n + n) % n;
            walk = climb = 0;
        }

        public void ShowPage(int page)
        {
            CurrentPage = Math.Max(0, Math.Min(Pages.Length - 1, page));
            walk = climb = 0;
        }

        /// <summary>from 다음부터 순서대로 찾은, 아직 끝나지 않은 페이지(모두 끝났으면 -1).</summary>
        public int NextUnfinished(int from)
        {
            for (int k = 1; k <= Pages.Length; k++)
            {
                int p = (from + k) % Pages.Length;
                if (!PageDone(p)) return p;
            }
            return -1;
        }

        /// <summary>
        /// 확정된 한 틱을 본다(MatchRunner.Ticked 뒤). 같은 틱을 두 번 넘기면 한 번만 센다.
        /// </summary>
        /// <param name="input">이 틱에 P1으로 들어간 입력(걷기 판정에 이동 입력을 쓴다).</param>
        public void Observe(SimWorld world, in InputFrame input)
        {
            if (world == null) return;
            ref readonly var s = ref world.State;
            if (s.Tick == lastTick) return;
            lastTick = s.Tick;
            var phase = s.Match.Phase;
            if (phase != MatchPhase.Practice && phase != MatchPhase.Fighting)
            {
                walk = climb = 0;
                return;
            }
            var me = s.Fighter0;
            var events = world.Events;
            for (int i = 0; i < events.Count; i++)
            {
                ref readonly var e = ref events[i];
                switch (e.Type)
                {
                    case SimEventType.LungeStart when e.Fighter == 0:
                        lastLungeTick = s.Tick;
                        if (me.LungeStage >= 3) Add(LungePage, StrongLunge);
                        else if (me.LungeStage >= 1) Add(LungePage, QuickLunge);
                        break;
                    case SimEventType.Jump when e.Fighter == 0: Add(BasicsPage, Jump); break;
                    case SimEventType.AirJump when e.Fighter == 0: Add(BasicsPage, AirJump); break;
                    // 세기 1 = 잡기 자세(GripReady). 세기 0은 한 걸음 잡기로 들어가는 순간이다.
                    case SimEventType.GrabStart when e.Fighter == 0 && e.Strength >= 1f: Add(GrabPage, GrabReady); break;
                    case SimEventType.Grab when e.Fighter == 1: Add(GrabPage, Grab); break;
                    case SimEventType.Throw when e.Fighter == 1:
                        lastThrowTick = s.Tick;
                        Add(GrabPage, Throw);
                        break;
                    case SimEventType.FragmentThrow when e.Fighter == 0: Add(TerrainPage, FragmentThrow); break;
                    case SimEventType.TerrainBreak:
                        // 한 번의 박치기·던지기에서 칸이 여러 번 깨져도 한 번만 센다.
                        if (e.Fighter == 0 && me.LungeStage >= 3 && me.Action != ActionState.Thrown && lastLungeTick >= 0 && countedLungeBreak != lastLungeTick)
                        {
                            countedLungeBreak = lastLungeTick;
                            Add(TerrainPage, WallBreak);
                        }
                        else if (e.Fighter == 1 && lastThrowTick >= 0 && s.Tick - lastThrowTick <= ThrowBreakWindow && countedThrowBreak != lastThrowTick)
                        {
                            countedThrowBreak = lastThrowTick;
                            Add(TerrainPage, WallBreak);
                        }
                        break;
                }
            }
            // 이동: 땅 위에서 이동 입력과 같은 쪽으로 걷는 상태가 0.5초 이어짐.
            bool walking = me.Grounded && input.MoveX != 0 && Math.Abs(me.Velocity.X) >= WalkSpeed && Math.Sign(me.Velocity.X) == Math.Sign(input.MoveX);
            walk = walking ? walk + 1 : 0;
            if (walk == WalkTicks) Add(BasicsPage, Move);
            // 벽타기: 벽 쪽 이동 + 위 입력으로 오르는 상태(Climb)가 0.3초 이어짐.
            climb = me.Action == ActionState.Climb ? climb + 1 : 0;
            if (climb == ClimbTicks) Add(BasicsPage, Climb);
        }

        /// <summary>시뮬레이션 사건이 아닌 과제(봇 켜기·대결 시작)를 화면 쪽에서 센다. 다른 과제와 같이 지금 펼친 페이지만 센다.</summary>
        public void Mark(int page, int task) => Add(page, task);

        void Add(int page, int task)
        {
            if (page != CurrentPage || IsDone(page, task)) return;
            counts[page][task]++;
            Progressed?.Invoke(page, task, IsDone(page, task));
        }
    }
}
