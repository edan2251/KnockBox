// 평가 기준선(2026-12-07): 같은 날 길찾기·구덩이·파편 개선 전의 연습 봇(적응 검사가 통과하던 판, 퇴행 분석용).
// 새 연습 봇과 비교하려고 테스트 어셈블리에 얼려 둔 사본이다. 게임 코드가 아니며, 비교 기준을 바꾸지 않도록 고치지 않는다.
using System;
using Knockbox.Simulation;
using UnityEngine;
using Knockbox.Game;

namespace Knockbox.Tests.EditMode.BotEval
{
    /// <summary>
    /// 난이도별 연습 봇 수치. 세 난이도는 같은 판단 규칙에 이 숫자만 바꿔 쓴다. 수치는 플레이로 정할 임시값이다.
    /// </summary>
    public struct LegacyV1BotProfile
    {
        /// <summary>상대를 보는 지연(틱). 사람의 시각 반응은 약 15~20틱이다. 봇은 이만큼 지난 상대 상태만 본다(입력 읽기 없음).</summary>
        public int ReactionTicks;
        /// <summary>판단할 때마다 반응 지연에 더하는 무작위 틱(0~이 값).</summary>
        public int ReactionJitter;
        /// <summary>새 행동을 고르는 간격(틱).</summary>
        public int ThinkTicks;
        /// <summary>조준 오차: 행동마다 64방향 조준을 ±이 칸 안에서 무작위로 비튼다(1칸 5.6°).</summary>
        public int AimError;
        /// <summary>상대 박치기를 잡기 자세로 받아내려는 정도(0~1).</summary>
        public float Catch;
        /// <summary>충전·잡기 자세·헛잡기처럼 빈 상대를 잡기로 벌하는 정도(0~1).</summary>
        public float Punish;
        /// <summary>다가가 박치기하는 정도(0~1). 낮으면 거리를 두고 자주 숨을 돌린다.</summary>
        public float Aggression;
        /// <summary>상대 움직임 예측(0 지금 본 자리 ~ 1 반응 지연과 박치기 비행 시간만큼 앞).</summary>
        public float Lead;
        /// <summary>판단 흔들림(점수에 더하는 무작위 폭). 크면 엉뚱한 행동을 자주 고른다.</summary>
        public float Noise;
        /// <summary>쓰는 박치기의 가장 높은 단계(1~3).</summary>
        public int MaxStage;
        /// <summary>던질 때 가장 가까이 박히는 쪽을 고른다. 거짓이면 박히는 방향 중 아무 데나.</summary>
        public bool AimThrows;
        /// <summary>잡은 뒤 던지기까지 기다리는 틱(최소~최대). 잡기 최대 유지 시간보다 짧아야 한다.</summary>
        public int ThrowWaitMin, ThrowWaitMax;
        /// <summary>벽 오르기·이단 점프로 상대를 쫓는다. 거짓이면 막혔을 때 한 번 뛰기만 한다.</summary>
        public bool Navigate;
        /// <summary>잡기 자세를 유지하는 최대 틱(받아내기를 기다리는 시간).</summary>
        public int StanceTicks;
        /// <summary>2단계: 가까이 떨어진 파편을 주워 상대에게 던지는 정도(0~1).</summary>
        public float Fragments;
        /// <summary>파편을 들고 던지기까지 기다리는 틱(최소~최대). 상대가 바로 앞이면 바로 던진다.</summary>
        public int ShotWaitMin, ShotWaitMax;
        /// <summary>날아오는 파편을 보면(반응 지연 뒤) 피하는 확률(0~1).</summary>
        public float Dodge;
        /// <summary>길이 막혀 한동안 나아가지 못하면 3단 박치기로 앞 벽을 뚫는다.</summary>
        public bool BreakWalls;
        /// <summary>
        /// 던지기 앞 수 읽기: 박힐 만한 방향 이만큼을 들고 있는 동안 한 틱에 하나씩 시뮬레이션 사본으로 끝까지 돌려 보고,
        /// 피해가 가장 빨리 들어가는 쪽으로 던진다(0이면 끔, 지형 판정 추정만 쓴다).
        /// </summary>
        public int LookaheadThrows;
        /// <summary>
        /// 3단계: 본 플레이어 습관(<see cref="LegacyV1BotHabits"/>)을 판단에 얼마나 싣는지(0~1). 0이면 습관을 기록만 하고 쓰지 않는다.
        /// </summary>
        public float Adapt;

        public static LegacyV1BotProfile For(BotDifficulty difficulty)
        {
            switch (difficulty)
            {
                case BotDifficulty.Easy:
                    return new LegacyV1BotProfile
                    {
                        ReactionTicks = 28, ReactionJitter = 8, ThinkTicks = 16, AimError = 4,
                        Catch = .15f, Punish = .2f, Aggression = .35f, Lead = 0f, Noise = .6f,
                        MaxStage = 2, AimThrows = false, ThrowWaitMin = 24, ThrowWaitMax = 42, Navigate = false, StanceTicks = 30,
                        Fragments = .2f, ShotWaitMin = 30, ShotWaitMax = 60, Dodge = .1f, BreakWalls = false, LookaheadThrows = 0,
                        Adapt = .2f,
                    };
                case BotDifficulty.Hard:
                    return new LegacyV1BotProfile
                    {
                        ReactionTicks = 11, ReactionJitter = 3, ThinkTicks = 4, AimError = 1,
                        Catch = .85f, Punish = .9f, Aggression = .8f, Lead = 1f, Noise = .12f,
                        MaxStage = 3, AimThrows = true, ThrowWaitMin = 6, ThrowWaitMax = 14, Navigate = true, StanceTicks = 70,
                        Fragments = .75f, ShotWaitMin = 6, ShotWaitMax = 16, Dodge = .8f, BreakWalls = true, LookaheadThrows = 5,
                        Adapt = 1f,
                    };
                default:
                    return new LegacyV1BotProfile
                    {
                        ReactionTicks = 18, ReactionJitter = 5, ThinkTicks = 9, AimError = 2,
                        Catch = .5f, Punish = .55f, Aggression = .6f, Lead = .5f, Noise = .3f,
                        MaxStage = 3, AimThrows = true, ThrowWaitMin = 12, ThrowWaitMax = 26, Navigate = true, StanceTicks = 50,
                        Fragments = .5f, ShotWaitMin = 14, ShotWaitMax = 32, Dodge = .45f, BreakWalls = true, LookaheadThrows = 2,
                        Adapt = .6f,
                    };
            }
        }
    }

    /// <summary>봇이 한 일의 횟수(검사·로그용, 판단에는 쓰지 않는다). Reset에서 0으로.</summary>
    public struct LegacyV1BotStats
    {
        /// <summary>파편을 주우러 간 횟수, 파편을 던진 횟수, 날아오는 파편을 피한 횟수, 벽 뚫기 박치기를 시작한 횟수.</summary>
        public int Fetches, Shots, Dodges, Breaches;
        /// <summary>던지기 앞 수 읽기로 돌려 본 방향 수와, 지형 추정 1순위 대신 다른 방향을 고른 횟수.</summary>
        public int Lookaheads, LookaheadSwitches;
        /// <summary>3단계: 충전 중 나를 향한 잡기 자세를 보고 박치기 대신 잡기 자세로 바꾼 횟수.</summary>
        public int Switches;
    }

    /// <summary>
    /// 봇이 본 플레이어 습관(3단계, 2026-12-07). 연습 세션 동안 Reset·맵 바꾸기·재대전을 넘어 이어지고, 새 연습 세션에서 지운다(ForgetHabits).
    /// 비율은 최근 쪽에 무게를 둔 이동 평균이다. 판단에는 난이도의 적응 정도(<see cref="LegacyV1BotProfile.Adapt"/>) × 표본 믿음만큼만 싣는다.
    /// </summary>
    public struct LegacyV1BotHabits
    {
        /// <summary>이동 상태에서 먼저 낸 행동의 비율: 박치기 충전, 잡기 자세로 기다림(10틱 넘게 유지), 한 걸음 잡기. 합은 1.</summary>
        public float Lunge, Stance, StepGrab;
        /// <summary>상대가 박치기로 출발한 거리의 평균(LungeSamples가 0이면 쓰지 않는다).</summary>
        public float LungeRange;
        /// <summary>봇이 충전하는 동안 상대가 잡기 자세를 잡은 비율(봇 충전을 받아내려는 습관).</summary>
        public float CatchOnCharge;
        public int Samples, LungeSamples, ChargeSamples;

        /// <summary>아무것도 보지 않은 상태(세 행동이 같은 비율).</summary>
        public static LegacyV1BotHabits Fresh => new LegacyV1BotHabits { Lunge = 1f / 3f, Stance = 1f / 3f, StepGrab = 1f / 3f, CatchOnCharge = .3f };

        /// <summary>표본 수에 따른 믿음(0~1, 5개면 절반).</summary>
        public static float Confidence(int samples) => samples / (samples + 5f);
    }

    /// <summary>
    /// 연습 모드의 상대 봇(2026-12-07, 1단계). 플레이어와 같은 조작(이동·점프·좌클릭 잡기 자세/잡기/던지기·우클릭 박치기 1~3단·조준)만 입력으로 낸다.
    /// 세 층으로 나눈다.
    /// 감지: 상대 상태를 틱마다 기록해 두고 반응 지연만큼 지난 상태만 본다(입력을 몰래 읽지 않는다). 내 상태는 지금 것을 본다.
    /// 판단: 판단 간격마다 할 수 있는 행동(거리 두기·접근·물러나기·박치기 단계·잡기 자세·한 걸음 잡기)에 점수를 매겨 가장 높은 것을 고른다.
    /// 상대가 충전·잡기 자세·박치기를 시작하면 반응 지연 뒤 다시 판단한다. 상성: 박치기 > 걷기·충전, 상대를 향한 잡기 자세 > 박치기, 한 걸음 잡기 > 잡기 자세·충전.
    /// 실행: 고른 행동을 여러 틱 입력으로 푼다(충전 단계까지 누르고 떼기, 자세 유지, 던질 방향으로 돌린 뒤 누르기, 점프·벽 오르기 길찾기).
    /// 난이도(<see cref="BotDifficulty"/>)는 <see cref="LegacyV1BotProfile"/>의 숫자만 바꾼다.
    /// 시뮬레이션 상태를 읽기만 하며, 무작위는 SimRng(시드)라 같은 시드·같은 상황이면 같은 입력을 낸다.
    /// 2단계(같은 날): 떨어진 파편 줍기·던지기(상대 앞 자리 조준, 가는 길이 막히지 않았을 때), 날아오는 상대 파편 피하기(처음 본 틱부터 반응 지연 뒤),
    /// 길이 막히면 3단 박치기로 벽 뚫기, 던지기 앞 수 읽기(시뮬레이션 사본으로 방향 몇 개를 끝까지 돌려 봄, 사본은 공유 맵을 지금 상태로 되돌린다).
    /// 3단계(같은 날): 플레이어 습관(<see cref="LegacyV1BotHabits"/>)을 연습 세션 동안 기록해 난이도의 적응 정도만큼 판단을 기울인다.
    /// 박치기를 자주 하면 미끼 자세·받아내기를 늘리고 즐겨 출발하는 거리 바깥에 서며, 잡기 자세로 기다리면 자세 중에는 그 손 거리 밖에서 기다리고
    /// 한 걸음 잡기를 더 노리며, 봇 충전을 자세로 받으면 박치기를 줄이고 충전 중 그 자세를 보면 잡기 자세로 바꾼다. 카드는 등급 높은 것·없는 것을 고른다(<see cref="ChooseCard"/>).
    /// </summary>
    public sealed class LegacyV1PracticeBot : IInputSource
    {
        enum Plan : byte
        {
            /// <summary>거리 두기: 난이도의 선호 거리로 걷는다.</summary>
            Space,
            Approach,
            Retreat,
            Charge,
            Stance,
            Grab,
            /// <summary>떨어진 파편으로 걸어가 한 걸음 잡기로 줍는다.</summary>
            Fetch,
            /// <summary>날아오는 파편을 피한다(뛰거나 비켜 달림).</summary>
            Dodge,
        }

        const int History = 64;
        /// <summary>주우러 갈 파편의 최대 거리.</summary>
        const float FetchRange = 8f;
        /// <summary>던지기 앞 수 읽기로 한 방향을 돌려 보는 최대 틱.</summary>
        const int LookTicks = 50;
        /// <summary>던진 상대가 박힐 수 있다고 보는 최대 거리(던지기 속도 48 × 던져짐 30틱의 약 4분의 3).</summary>
        const float ThrowReach = 18f;
        const float ThrowStep = .4f;

        readonly Func<SimWorld> world;
        readonly int fighter;
        readonly uint seed;
        readonly FighterState[] seen = new FighterState[History];
        int newestTick, count;
        InputFrame last;

        BotDifficulty difficulty = BotDifficulty.Normal;
        LegacyV1BotProfile profile = LegacyV1BotProfile.For(BotDifficulty.Normal);
        SimRng rng;

        Plan plan;
        int planTicks, planAge, thinkIn, reaction, aimError, stage, chargeTarget;
        bool planStarted, planReleased, switchChecked;
        ActionState lastSeenAction;
        int lastSeenHealth, breather;
        bool lungeAnswered;
        // 실행 층
        InputButtons prevButtons;
        int jumpHold, stuck, lastMoveX;
        // 던지기
        int throwWait = -1;
        Vec2 throwDir;
        bool throwPressed;
        // 던지기 앞 수 읽기: 후보 방향(지형 추정 순서), 다음에 돌려 볼 번호, 가장 좋은 점수.
        readonly Vec2[] throwCandidates = new Vec2[8];
        readonly float[] candidateScores = new float[8];
        int candidateCount, candidateNext;
        float candidateBest;
        SimWorld scratch, scratchSource;
        SimConfig scratchConfig;
        // 2단계: 파편
        int fetchSlot = -1, shotWait = -1, shotPressedAt = -1;
        // 상대 파편을 처음 본 틱(던져진 동안만, 아니면 −1)과 이미 피할지 정한 파편.
        readonly int[] shotSeenAt = new int[TerrainState.FragmentCapacity];
        int shotAnswered;
        int dodgeX;
        // 상대가 파편을 들고 있는 것을 처음 본 틱(아니면 −1). 반응 지연이 지나면 겨누는 상대로 본다.
        int carrySeenAt = -1;
        // 벽 뚫기: 45틱마다 가로로 나아간 거리를 잰다.
        int progressTick, noProgress;
        float progressX;
        LegacyV1BotStats stats;
        // 3단계: 습관(Reset을 넘어 이어진다). 바로 앞 틱의 두 선수 행동으로 행동이 바뀌는 순간을 센다.
        const float HabitRate = .2f;
        const int StepGrabTicks = 10;
        LegacyV1BotHabits habits = LegacyV1BotHabits.Fresh;
        int habitTick = int.MinValue, habitStanceAt = -1;
        ActionState habitOther, habitMe;
        bool habitOtherMoving, habitStanced;
        bool abortChecked;

        /// <summary>한 일의 횟수(검사·로그용).</summary>
        public LegacyV1BotStats Stats => stats;

        /// <summary>지금까지 본 플레이어 습관(검사·로그용).</summary>
        public LegacyV1BotHabits Habits => habits;

        /// <summary>새 연습 세션: 본 습관을 지운다(Reset은 습관을 남긴다).</summary>
        public void ForgetHabits()
        {
            habits = LegacyV1BotHabits.Fresh;
            habitTick = int.MinValue;
            habitStanceAt = -1;
        }

        public LegacyV1PracticeBot(Func<SimWorld> world, int fighter, uint seed)
        {
            this.world = world;
            this.fighter = fighter;
            this.seed = seed;
            Reset();
        }

        /// <summary>난이도. 바꾸면 다음 판단부터 새 수치를 쓴다(무작위 흐름은 Reset에서만 처음으로 돌아간다).</summary>
        public BotDifficulty Difficulty
        {
            get => difficulty;
            set
            {
                difficulty = value;
                profile = LegacyV1BotProfile.For(value);
                thinkIn = 0;
            }
        }

        /// <summary>지금 수치. 검사·조정에서 난이도 수치를 바꿔 볼 때만 직접 넣는다(난이도를 다시 정하면 그 난이도 값으로 돌아간다).</summary>
        public LegacyV1BotProfile Profile
        {
            get => profile;
            set => profile = value;
        }

        /// <summary>새 경기·맵: 기록과 계획을 처음 상태로. 시드는 난이도마다 다르게 섞는다.</summary>
        public void Reset()
        {
            rng = new SimRng(seed * 2654435761u + 0x9E37u * (uint)(difficulty + 1));
            count = 0;
            newestTick = int.MinValue;
            last = default;
            plan = Plan.Space;
            planTicks = thinkIn = 0;
            reaction = profile.ReactionTicks;
            aimError = 0;
            planStarted = planReleased = switchChecked = false;
            lastSeenAction = ActionState.Idle;
            lastSeenHealth = 0;
            breather = 0;
            lungeAnswered = false;
            prevButtons = InputButtons.None;
            jumpHold = stuck = lastMoveX = 0;
            throwWait = -1;
            throwPressed = false;
            candidateCount = candidateNext = 0;
            ResetFragments();
            progressTick = noProgress = 0;
            stats = default;
        }

        void ResetFragments()
        {
            fetchSlot = shotWait = shotPressedAt = -1;
            for (int i = 0; i < shotSeenAt.Length; i++) shotSeenAt[i] = -1;
            shotAnswered = 0;
            dodgeX = 0;
            carrySeenAt = -1;
        }

        /// <summary>상대가 파편을 든 것을 반응 지연만큼 전부터 봤다(겨누는 상대: 잡기 자세를 못 잡으니 박치기에 약하다).</summary>
        bool TheyAim => carrySeenAt >= 0 && newestTick - carrySeenAt >= reaction;

        public InputFrame Poll(int tick)
        {
            var w = world();
            if (w == null)
                return default;
            int now = w.State.Tick;
            // 같은 틱을 두 번 물으면(입력 라우터가 다시 부름) 같은 답을 준다.
            if (count > 0 && now == newestTick)
                return last;
            Record(now, w.State.GetFighter(1 - fighter));
            Observe(now, w);
            last = Decide(w, w.State.GetFighter(fighter));
            prevButtons = last.Buttons;
            return last;
        }

        // 감지 ------------------------------------------------------------------

        void Record(int tick, in FighterState other)
        {
            // 틱이 이어지지 않으면(새 경기·맵·라운드 재구성) 기록을 새로 시작한다.
            if (count == 0 || tick != newestTick + 1)
            {
                count = 0;
                plan = Plan.Space;
                planTicks = thinkIn = 0;
                throwWait = -1;
                ResetFragments();
                progressTick = noProgress = 0;
            }
            newestTick = tick;
            seen[Slot(tick)] = other;
            count = Math.Min(count + 1, History);
        }

        static int Slot(int tick) => ((tick % History) + History) % History;

        /// <summary>
        /// 습관 기록(3단계). 지금 상태를 보지만 바로 반응하는 데는 쓰지 않고 다음 판단의 기울기에만 쓴다.
        /// 이동 상태에서 시작한 행동 하나를 표본 하나로 센다: 충전 = 박치기, 잡기 자세를 10틱 이하로 잡았다 놓음 = 한 걸음 잡기, 더 길면 기다림.
        /// 박치기로 출발한 거리, 봇이 충전하는 동안 상대가 잡기 자세를 잡았는지도 센다. 틱이 이어지지 않으면 그 순간만 새로 본다.
        /// </summary>
        void Observe(int tick, SimWorld w)
        {
            var other = w.State.GetFighter(1 - fighter);
            var me = w.State.GetFighter(fighter);
            if (tick == habitTick + 1)
            {
                if (other.Action != habitOther)
                {
                    if (other.Action == ActionState.Charge && habitOtherMoving)
                        Sample(0);
                    if (other.Action == ActionState.GripReady)
                        habitStanceAt = habitOtherMoving ? tick : -1;
                    if (habitOther == ActionState.GripReady && habitStanceAt >= 0)
                    {
                        Sample(tick - habitStanceAt <= StepGrabTicks ? 2 : 1);
                        habitStanceAt = -1;
                    }
                    if (other.Action == ActionState.Lunge)
                    {
                        float d = SimMath.Sqrt((other.Position - me.Position).LengthSquared);
                        habits.LungeRange = habits.LungeSamples == 0 ? d : Mathf.Lerp(habits.LungeRange, d, HabitRate);
                        habits.LungeSamples++;
                    }
                }
                if (me.Action == ActionState.Charge)
                {
                    if (habitMe != ActionState.Charge)
                        habitStanced = false;
                    if (other.Action == ActionState.GripReady)
                        habitStanced = true;
                }
                else if (habitMe == ActionState.Charge)
                {
                    habits.CatchOnCharge = Mathf.Lerp(habits.CatchOnCharge, habitStanced ? 1f : 0f, HabitRate);
                    habits.ChargeSamples++;
                }
            }
            else
                habitStanceAt = -1;
            habitTick = tick;
            habitOther = other.Action;
            habitOtherMoving = other.InMovementState;
            habitMe = me.Action;
        }

        /// <summary>행동 표본 하나(0 박치기, 1 기다림, 2 한 걸음 잡기).</summary>
        void Sample(int kind)
        {
            habits.Lunge = Mathf.Lerp(habits.Lunge, kind == 0 ? 1f : 0f, HabitRate);
            habits.Stance = Mathf.Lerp(habits.Stance, kind == 1 ? 1f : 0f, HabitRate);
            habits.StepGrab = Mathf.Lerp(habits.StepGrab, kind == 2 ? 1f : 0f, HabitRate);
            habits.Samples++;
        }

        /// <summary>습관 기울기(0~1): 박치기를 자주 하는 상대, 잡기 자세로 기다리는 상대, 봇 충전을 자세로 받는 상대. 적응 정도 × 표본 믿음을 곱했다.</summary>
        float Lunger => profile.Adapt * LegacyV1BotHabits.Confidence(habits.Samples) * Mathf.Clamp01((habits.Lunge - 1f / 3f) * 1.5f);
        float Stancer => profile.Adapt * LegacyV1BotHabits.Confidence(habits.Samples) * Mathf.Clamp01((habits.Stance - 1f / 3f) * 1.5f);
        float Catcher => profile.Adapt * LegacyV1BotHabits.Confidence(habits.ChargeSamples) * Mathf.Clamp01((habits.CatchOnCharge - .3f) / .5f);

        /// <summary>delay틱 전의 상대(기록이 짧으면 가장 오래된 것).</summary>
        FighterState Seen(int delay) => seen[Slot(newestTick - Math.Min(Math.Max(delay, 0), count - 1))];

        /// <summary>본 상대의 자리를 반응 지연·더할 틱만큼 앞으로 내다본다(난이도의 Lead 비율). 붙잡힘·KO 등은 내다보지 않는다.</summary>
        Vec2 Predict(in FighterState other, int extraTicks)
        {
            if (!Moving(other) || profile.Lead <= 0f)
                return other.Position;
            float t = (reaction + extraTicks) * profile.Lead / SimConfig.TickRate;
            return other.Position + other.Velocity * t;
        }

        static bool Moving(in FighterState f) =>
            f.Action != ActionState.Held && f.Action != ActionState.Holding && f.Action != ActionState.KO && !f.Arriving;

        /// <summary>내가 조작할 수 있는 상태(이동·충전·자세·잡기·붙잡음·박치기). 그 밖(경직·붙잡힘·KO)은 버튼을 모두 뗀다.</summary>
        static bool Controllable(in FighterState f) =>
            f.InMovementState || f.Action == ActionState.Charge || f.Action == ActionState.GripReady
            || f.Action == ActionState.Grab || f.Action == ActionState.Holding || f.Action == ActionState.Lunge;

        // 판단 ------------------------------------------------------------------

        InputFrame Decide(SimWorld w, in FighterState me)
        {
            planAge++;
            var other = Seen(reaction);
            var target = Predict(other, 0);
            var delta = new Vector2(target.X - me.Position.X, target.Y - me.Position.Y);
            if (breather > 0)
                breather--;
            // 상대가 맞는 것을 보면(반응 지연 뒤) 공격성이 낮을수록 잠깐 물러나 숨을 돌린다.
            if (lastSeenHealth > 0 && other.Health < lastSeenHealth && rng.NextFloat01() > profile.Aggression)
                breather = rng.Range(20, 46);
            lastSeenHealth = other.Health;

            if (!Controllable(me) || me.HitstopTicks > 0 && me.Action != ActionState.Holding)
            {
                if (!Controllable(me))
                    EndPlan();
                jumpHold = 0;
                return new InputFrame(0, 0, InputButtons.None, Aim(delta, 0));
            }
            if (me.Action == ActionState.Holding)
                return Throw(w, me);
            throwWait = -1;
            WatchShots(w, me);
            int carried = CarriedFragment(w.State, fighter);
            if (carried >= 0)
                return Shoot(w, me, other, delta, carried);
            shotWait = shotPressedAt = -1;
            TrackProgress(me, delta);

            // 상대 행동이 바뀌는 것을 보면 곧 다시 판단한다(그래도 반응 지연만큼 늦다).
            if (other.Action != lastSeenAction)
            {
                if (other.Action == ActionState.Charge || other.Action == ActionState.GripReady || other.Action == ActionState.Lunge
                    || other.IsLaunched || other.GrabLockTicks > 0)
                    thinkIn = Math.Min(thinkIn, 1);
                if (other.Action != ActionState.Lunge)
                    lungeAnswered = false;
                lastSeenAction = other.Action;
            }
            // 박치기가 날아오는 것을 봤다: 받아낼지 한 번 정하고, 받으면 상대 쪽으로 잡기 자세를 잡는다(이미 자세면 그대로).
            if (other.Action == ActionState.Lunge && !lungeAnswered && me.InMovementState && plan != Plan.Stance)
            {
                lungeAnswered = true;
                // 박치기를 자주 하는 상대에게는 받아낼 준비가 되어 있다(적응).
                if (Incoming(me, other, out _) && rng.NextFloat01() < profile.Catch + (1f - profile.Catch) * Lunger * .5f)
                    StartPlan(Plan.Stance, 16);
            }

            // 날아오는 상대 파편(처음 본 뒤 반응 지연이 지남): 한 파편에 한 번 피할지 정한다.
            if (me.InMovementState && plan != Plan.Dodge && plan != Plan.Charge && ThreatShot(w, me, out int shot, out var shotAt, out var shotVelocity))
            {
                shotAnswered |= 1 << shot;
                if (rng.NextFloat01() < profile.Dodge)
                    StartDodge(me, shotAt, shotVelocity);
            }
            // 파편을 겨누는 상대 앞에서는 가끔 뛰어 겨냥을 흐트러뜨린다(날아온 뒤 피하기에는 반응 지연이 길다).
            if (TheyAim && me.Grounded && me.InMovementState && jumpHold == 0 && (prevButtons & InputButtons.Jump) == 0
                && (plan == Plan.Approach || plan == Plan.Space || plan == Plan.Retreat) && rng.NextFloat01() < profile.Dodge * .04f)
            {
                jumpHold = 10;
                stats.Dodges++;
            }
            // 길이 막혀 한동안 나아가지 못했고 앞이 경기장 끝이 아닌 벽이면 3단 박치기로 뚫는다.
            if (noProgress > 0 && profile.BreakWalls && profile.MaxStage >= 3 && me.Grounded && me.InMovementState
                && (plan == Plan.Approach || plan == Plan.Space) && WallAhead(w, me, Math.Sign(delta.x)))
            {
                noProgress = 0;
                stage = 3;
                chargeTarget = ChargeTarget(w.Config, 3);
                StartPlan(Plan.Charge, w.Config.Combat.Grip.AutoReleaseTicks);
                stats.Breaches++;
            }

            if (plan == Plan.Charge || plan == Plan.Stance || plan == Plan.Grab || plan == Plan.Fetch || plan == Plan.Dodge)
            {
                if (!PlanFinished(me))
                    return Execute(w, me, other, delta);
                EndPlan();
            }
            // 박치기·잡기 동작 중에는 새 행동을 고르지 않는다(끝나자마자 고른다).
            if (!me.InMovementState)
                return new InputFrame(0, 0, InputButtons.None, Aim(delta, 0));
            if (--thinkIn <= 0 || planTicks <= 0)
                Choose(w, me, other, delta);
            planTicks--;
            return Execute(w, me, other, delta);
        }

        /// <summary>박치기 중인 상대가 나에게 다가온다(가까워지는 속도 &gt; 6). arrive는 닿기까지 남은 틱 추정.</summary>
        static bool Incoming(in FighterState me, in FighterState other, out float arrive)
        {
            arrive = float.MaxValue;
            var to = me.Position - other.Position;
            float d = SimMath.Sqrt(to.LengthSquared);
            if (d < 1e-3f)
                return true;
            float closing = Vec2.Dot(other.Velocity, to) / d;
            if (closing <= 6f)
                return false;
            arrive = (d - 1f) / (closing / SimConfig.TickRate);
            return arrive < 30f;
        }

        void Choose(SimWorld w, in FighterState me, in FighterState other, Vector2 delta)
        {
            var cfg = w.Config;
            reaction = profile.ReactionTicks + rng.Range(0, profile.ReactionJitter + 1);
            thinkIn = profile.ThinkTicks + rng.Range(0, profile.ThinkTicks / 2 + 1);
            aimError = profile.AimError > 0 ? rng.Range(-profile.AimError, profile.AimError + 1) : 0;
            float dist = delta.magnitude;
            if (!Moving(other) || other.Action == ActionState.KO)
            {
                StartPlan(Plan.Space, thinkIn);
                return;
            }
            bool charging = other.Action == ActionState.Charge;
            int theirStage = FighterCombat.LungeStage(other, cfg);
            bool stance = other.Action == ActionState.GripReady;
            bool stanceFacing = stance && Vec2.Dot(other.AttackDir, me.Position - other.Position) > 0f;
            bool launched = other.IsLaunched;
            ref readonly var grab = ref cfg.Combat.Grab;
            bool whiff = other.GrabLockTicks > 0 || other.Action == ActionState.Grab && other.ActionTick >= grab.StartupTicks + grab.ActiveTicks;
            bool grabbable = FighterCombat.CanBeGrabbed(other);
            float grabRange = GrabReach(cfg);
            float noise = profile.Noise * .6f;

            float space = .15f + (1f - profile.Aggression) * .2f;
            bool aiming = TheyAim;
            float lunger = Lunger, stancer = Stancer, catcher = Catcher;
            // 파편을 겨누는 상대에게 걸어 들어가면 바로 앞에서 맞는다(측정: 어려움이 더 맞음). 박치기 거리에서 들어간다(아래 박치기 점수).
            float approach = profile.Aggression * Mathf.Clamp01((dist - grabRange) / 4f) + (launched ? .25f : 0f) + (dist > 9f ? .4f : 0f);
            float retreat = breather > 0 ? .5f : 0f;
            float stanceScore = 0f, grabScore = 0f;
            if (charging)
            {
                // 충전을 봤다: 닿을 거리면 잡기 자세로 받을 준비(받아내기를 덜 하는 난이도는 물러난다).
                float threat = LungeReach(cfg, Math.Max(theirStage, 1)) + (theirStage >= 1 ? 1f : 2f);
                if (dist < threat)
                {
                    stanceScore += profile.Catch * (theirStage >= 1 ? 1.1f : .7f);
                    retreat += (1f - profile.Catch) * .5f;
                }
            }
            // 미끼: 자세로 기다려 상대 박치기를 받는다(박치기를 자주 하는 상대에게 더). 파편을 겨누는 상대에게는 자세가 과녁이라 하지 않는다.
            else if (!aiming && dist > 2f && dist < Mathf.Max(6f, habits.LungeSamples > 0 ? habits.LungeRange + 1.5f : 0f))
                stanceScore += profile.Catch * .15f + lunger * .6f;
            // 잡기 자세로 기다리는 습관의 상대가 자세를 잡고 있으면 그 손이 닿는 거리에서 물러나 자세가 풀리기를 기다린다(풀며 내미는 잡기에 걸리지 않게).
            if (stancer > 0f && stance && dist > grabRange && dist < grabRange * 1.8f)
                retreat += stancer * .5f;
            if (grabbable && dist < grabRange && Mathf.Abs(delta.y) < 1.1f)
            {
                grabScore = profile.Punish * (stance || charging || whiff ? 1.3f : .55f * (1f + stancer));
                // 서로 잡으면 잡기 풀기라 손해다.
                if (other.Action == ActionState.Grab && !whiff)
                    grabScore *= .2f;
            }

            int bestStage = 0;
            float bestLunge = 0f;
            for (int s = 1; s <= profile.MaxStage; s++)
            {
                float reach = LungeReach(cfg, s);
                float near = s == 1 ? 1.4f : LungeReach(cfg, s - 1) * (s == 3 ? .7f : .8f);
                float score = 0f;
                if (dist > near && dist < reach * .92f)
                    score = profile.Aggression * (s == 1 ? .75f : s == 2 ? .7f : .65f);
                if (stanceFacing)
                    score *= .05f + .25f * (1f - profile.Punish);
                // 봇 충전을 잡기 자세로 받는 상대에게는 박치기를 아낀다(적응). 헛잡았거나 날아가는 빈틈은 그대로 노린다.
                if (!whiff && !launched)
                    score *= 1f - .7f * catcher;
                if (score > 0f && (launched || whiff))
                    score += .3f;
                // 파편을 든 상대는 잡기 자세로 받지 못한다.
                if (score > 0f && aiming)
                    score += .25f * profile.Aggression;
                // 충전 중인 상대에게 충전으로 맞서면 먼저 떼는 쪽이 이긴다(이미 모은 상대가 유리). 받아내기·잡기가 낫다.
                if (charging)
                    score *= theirStage >= 1 ? .15f : .35f;
                score += rng.NextFloat01() * noise;
                if (score > bestLunge)
                {
                    bestLunge = score;
                    bestStage = s;
                }
            }

            // 파편 줍기: 나보다 상대가 가깝지 않은 쉬는 파편이 가까이 있고 상대가 바로 앞이 아니면.
            float fetch = 0f;
            int fetchCandidate = -1;
            if (profile.Fragments > 0f && FindLoose(w, me, other, out fetchCandidate, out float fetchDistance))
                fetch = profile.Fragments * (1f - fetchDistance / FetchRange) * (dist > 4f ? 1f : .3f) * (charging || launched ? .4f : 1f);
            if (fetch > 0f) fetch += rng.NextFloat01() * noise;

            space += rng.NextFloat01() * noise;
            approach += rng.NextFloat01() * noise;
            retreat += rng.NextFloat01() * noise * .5f;
            if (stanceScore > 0f) stanceScore += rng.NextFloat01() * noise;
            if (grabScore > 0f) grabScore += rng.NextFloat01() * noise;

            var pick = Plan.Space;
            float best = space;
            if (approach > best) { best = approach; pick = Plan.Approach; }
            if (retreat > best) { best = retreat; pick = Plan.Retreat; }
            if (stanceScore > best) { best = stanceScore; pick = Plan.Stance; }
            if (grabScore > best) { best = grabScore; pick = Plan.Grab; }
            if (fetch > best) { best = fetch; pick = Plan.Fetch; }
            if (bestStage > 0 && bestLunge > best) { pick = Plan.Charge; }

            switch (pick)
            {
                case Plan.Charge:
                    stage = bestStage;
                    chargeTarget = ChargeTarget(cfg, bestStage);
                    StartPlan(Plan.Charge, cfg.Combat.Grip.AutoReleaseTicks);
                    break;
                case Plan.Stance:
                    StartPlan(Plan.Stance, rng.Range(profile.StanceTicks / 2, profile.StanceTicks + 1));
                    break;
                case Plan.Grab:
                    StartPlan(Plan.Grab, 4);
                    break;
                case Plan.Fetch:
                    fetchSlot = fetchCandidate;
                    StartPlan(Plan.Fetch, 90);
                    stats.Fetches++;
                    break;
                default:
                    StartPlan(pick, thinkIn);
                    break;
            }
        }

        void StartPlan(Plan next, int ticks)
        {
            plan = next;
            planTicks = ticks;
            planAge = 0;
            planStarted = planReleased = switchChecked = abortChecked = false;
        }

        void EndPlan()
        {
            plan = Plan.Space;
            planTicks = 0;
            thinkIn = 0;
        }

        /// <summary>여러 틱짜리 행동이 끝났는지: 시작한 뒤 그 상태를 벗어났거나, 몇 틱 안에 시작하지 못했다.</summary>
        bool PlanFinished(in FighterState me)
        {
            switch (plan)
            {
                case Plan.Charge:
                    return planStarted ? me.Action != ActionState.Charge : planAge > 3;
                case Plan.Stance:
                    return planStarted ? me.Action != ActionState.GripReady : planAge > 3;
                case Plan.Grab:
                    return planReleased ? me.Action != ActionState.GripReady : planAge > 6;
                case Plan.Fetch:
                    return planReleased ? me.Action != ActionState.GripReady && me.Action != ActionState.Grab : planTicks <= 0;
                case Plan.Dodge:
                    return planTicks <= 0;
                default:
                    return false;
            }
        }

        // 실행 ------------------------------------------------------------------

        InputFrame Execute(SimWorld w, in FighterState me, in FighterState other, Vector2 delta)
        {
            var cfg = w.Config;
            switch (plan)
            {
                case Plan.Charge:
                {
                    planTicks--;
                    if (me.Action != ActionState.Charge)
                    {
                        // 아직 충전 전: 이동 상태에서 우클릭을 새로 누른다(직전 틱에 떼어 있어야 눌림이 된다).
                        if (planStarted || !me.InMovementState || (prevButtons & InputButtons.Charge) != 0)
                            return new InputFrame(0, 0, InputButtons.None, Aim(delta, aimError));
                        planStarted = true;
                        return new InputFrame(0, 0, InputButtons.Charge, Aim(delta, aimError));
                    }
                    planStarted = true;
                    // 상대가 나를 향해 잡기 자세로 기다리는 것을 봤으면 박치기를 내주지 않고 좌클릭으로 충전을 잡기 자세로 바꾼다(단계와 무관, 한 번만 정한다).
                    // 손이 닿으면 한 걸음 잡기(잡기 > 잡기 자세), 멀면 자세로 맞선다. 바탕 확률은 응징의 3분의 1, 봇 충전을 자세로 받는 습관이 보이면 더 자주(적응).
                    if (!abortChecked && other.Action == ActionState.GripReady && me.GrabLockTicks == 0 && (prevButtons & InputButtons.Grab) == 0
                        && Vec2.Dot(other.AttackDir, me.Position - other.Position) > 0f)
                    {
                        abortChecked = true;
                        if (rng.NextFloat01() < profile.Punish * .3f + Catcher * .7f)
                        {
                            stats.Switches++;
                            if (delta.magnitude < GrabReach(cfg) * 1.1f)
                                StartPlan(Plan.Grab, 4);
                            else
                                StartPlan(Plan.Stance, rng.Range(profile.StanceTicks / 2, profile.StanceTicks + 1));
                            planStarted = true;
                            return new InputFrame(0, 0, InputButtons.Charge | InputButtons.Grab, Aim(delta, aimError));
                        }
                    }
                    // 충전 중 상대가 걸어서 바로 앞에 붙으면(박치기 아님) 좌클릭으로 잡기 자세로 바꿔 잡는다(한 번만 정한다).
                    float dist = delta.magnitude;
                    if (!switchChecked && dist < GrabReach(cfg) * .85f && other.Action != ActionState.Lunge && me.GrabLockTicks == 0
                        && (prevButtons & InputButtons.Grab) == 0)
                    {
                        switchChecked = true;
                        if (rng.NextFloat01() < profile.Punish)
                        {
                            StartPlan(Plan.Grab, 4);
                            planStarted = true;
                            return new InputFrame(0, 0, InputButtons.Charge | InputButtons.Grab, Aim(delta, aimError));
                        }
                    }
                    // 떼는 틱의 조준으로 출발한다: 비행 시간만큼 앞을 내다본 자리.
                    var lead = Predict(other, 8);
                    var toLead = new Vector2(lead.X - me.Position.X, lead.Y - me.Position.Y);
                    bool hold = me.ActionTick < chargeTarget;
                    return new InputFrame(0, 0, hold ? InputButtons.Charge : InputButtons.None, Aim(toLead, aimError));
                }
                case Plan.Stance:
                {
                    planTicks--;
                    byte aim = Aim(delta, aimError);
                    if (me.Action != ActionState.GripReady)
                    {
                        if (planStarted || (prevButtons & InputButtons.Grab) != 0 || !me.InMovementState)
                            return new InputFrame(0, 0, InputButtons.None, aim);
                        planStarted = true;
                        return new InputFrame(0, 0, InputButtons.Grab, aim);
                    }
                    planStarted = true;
                    bool lunging = other.Action == ActionState.Lunge || other.Action == ActionState.Charge && FighterCombat.LungeStage(other, cfg) >= 1;
                    // 상대가 바로 앞에서 빈틈을 보이거나(걷기·충전) 기다린 시간이 다 되면 떼어 한 걸음 잡는다.
                    bool close = delta.magnitude < GrabReach(cfg) * .9f && FighterCombat.CanBeGrabbed(other) && other.Action != ActionState.Lunge;
                    bool release = close || planTicks <= 0 && !lunging;
                    return new InputFrame(0, 0, release ? InputButtons.None : InputButtons.Grab, aim);
                }
                case Plan.Grab:
                {
                    planTicks--;
                    // 한 걸음 잡기: 좌클릭을 한 틱 누르고(자세) 다음 틱에 뗀다(조준 쪽으로 들어가 잡음).
                    var lead = Predict(other, 4);
                    byte aim = Aim(new Vector2(lead.X - me.Position.X, lead.Y - me.Position.Y), aimError / 2);
                    if (me.Action == ActionState.GripReady)
                    {
                        planReleased = true;
                        return new InputFrame(0, 0, InputButtons.None, aim);
                    }
                    // 충전에서 자세로 바꾸려던 좌클릭이 먹히지 않았다: 우클릭을 떼어 충전을 끝낸다(1단 전이면 취소).
                    if (me.Action == ActionState.Charge)
                        return new InputFrame(0, 0, InputButtons.None, aim);
                    if (!planStarted && me.InMovementState && (prevButtons & InputButtons.Grab) == 0 && me.GrabLockTicks == 0)
                    {
                        planStarted = true;
                        return new InputFrame(0, 0, InputButtons.Grab, aim);
                    }
                    return new InputFrame(0, 0, InputButtons.None, aim);
                }
                case Plan.Fetch:
                {
                    planTicks--;
                    if (!LooseAt(w, fetchSlot, out var at))
                    {
                        planTicks = Math.Min(planTicks, 0);
                        return new InputFrame(0, 0, InputButtons.None, Aim(delta, 0));
                    }
                    var to = new Vector2(at.X - me.Position.X, at.Y - me.Position.Y);
                    byte aim = Aim(to, 0);
                    // 잡기 자세가 되면 뗀다: 조준(파편) 쪽으로 한 걸음 잡기 — 상대와 같은 기준으로 파편을 줍는다.
                    if (me.Action == ActionState.GripReady || planStarted)
                    {
                        if (me.Action == ActionState.GripReady) planReleased = true;
                        return new InputFrame(0, 0, InputButtons.None, aim);
                    }
                    if (me.InMovementState && to.magnitude < GrabReach(cfg) * .85f && Mathf.Abs(to.y) < 1.1f
                        && (prevButtons & InputButtons.Grab) == 0 && me.GrabLockTicks == 0)
                    {
                        planStarted = true;
                        return new InputFrame(0, 0, InputButtons.Grab, aim);
                    }
                    var walk = Move(w, me, to, Mathf.Abs(to.x) < .3f ? 0 : Math.Sign(to.x), to.y);
                    return new InputFrame(walk.MoveX, walk.MoveY, walk.Buttons, aim);
                }
                case Plan.Dodge:
                {
                    planTicks--;
                    return Move(w, me, delta, dodgeX, 0f);
                }
                case Plan.Approach:
                    return Move(w, me, delta, Math.Sign(delta.x), delta.y);
                case Plan.Retreat:
                {
                    int away = delta.x > 0f ? -1 : 1;
                    // 등 뒤가 벽이면 더 물러나지 않는다.
                    if (me.WallSide == away)
                        planTicks = Math.Min(planTicks, 0);
                    return Move(w, me, delta, away, 0f);
                }
                default:
                {
                    // 거리 두기: 공격성이 높을수록 가까이(약 3.5~5칸) 선다.
                    float preferred = 5.5f - 2f * profile.Aggression;
                    // 박치기를 자주 하는 상대에게는 그 상대가 즐겨 출발하는 거리 바로 바깥에 선다(적응).
                    float lunger = Lunger;
                    if (lunger > 0f && habits.LungeSamples > 0)
                        preferred = Mathf.Lerp(preferred, Mathf.Min(habits.LungeRange + 1.2f, 8f), Mathf.Clamp01(lunger * 1.5f));
                    float dist = delta.magnitude;
                    int dir = dist > preferred + .8f ? Math.Sign(delta.x) : dist < preferred - .8f ? -Math.Sign(delta.x) : 0;
                    if (dir != 0 && me.WallSide == dir && dist < preferred)
                        dir = 0;
                    return Move(w, me, delta, dir, dist > preferred + 3f ? delta.y : 0f);
                }
            }
        }

        /// <summary>길찾기: moveX 쪽으로 걷고, 목표가 높거나 막히면 점프(이단 점프)·벽 오르기(벽 쪽 + W, 끝에서 모서리 오르기).</summary>
        InputFrame Move(SimWorld w, in FighterState me, Vector2 delta, int moveX, float rise)
        {
            byte aim = Aim(delta, 0);
            if (!me.InMovementState)
                return new InputFrame(0, 0, InputButtons.None, aim);
            // 아래에 있는 상대: 발판 위에서 가로로 거의 같으면 한쪽 끝으로 걸어 내려간다.
            if (moveX == 0 && rise < -2f && me.Grounded)
                moveX = lastMoveX != 0 ? lastMoveX : (me.Position.X > 0f ? -1 : 1);
            if (moveX != 0)
                lastMoveX = moveX;
            if (moveX != 0 && me.Grounded && Mathf.Abs(me.Velocity.X) < .6f)
                stuck++;
            else if (me.Grounded || moveX == 0)
                stuck = 0;
            bool up = rise > 1.3f;
            bool wall = me.WallSide != 0 && me.WallSide == moveX;
            int moveY = 0;
            if (profile.Navigate && wall && (up || stuck > 4))
                moveY = 1;
            bool jump = false;
            bool released = (prevButtons & InputButtons.Jump) == 0;
            if (jumpHold > 0)
            {
                jumpHold--;
                jump = true;
            }
            else if (moveY == 0 && me.Grounded && released && (up || stuck > 6))
            {
                jumpHold = up ? 14 : 8;
                jump = true;
            }
            else if (profile.Navigate && !me.Grounded && released && me.WallSide == 0 && me.AirJumpsLeft > 0 && me.Velocity.Y < 1f && rise > 1f)
            {
                jumpHold = 10;
                jump = true;
            }
            return new InputFrame(moveX, moveY, jump ? InputButtons.Jump : InputButtons.None, aim);
        }

        /// <summary>붙잡은 상대: 잠깐 들고 있으며 던질 쪽으로 돌린 뒤 좌클릭으로 던진다. 박힘 피해는 던진 몸이 면·경계에 박혀야 들어간다.</summary>
        InputFrame Throw(SimWorld w, in FighterState me)
        {
            EndPlan();
            if (throwWait < 0)
            {
                int max = Math.Min(profile.ThrowWaitMax, w.Config.Combat.Grab.MaxHoldTicks - 8);
                throwWait = rng.Range(Math.Min(profile.ThrowWaitMin, max), max + 1);
                throwDir = PickThrow(w, me);
                throwPressed = false;
                candidateNext = 0;
                candidateBest = -1f;
            }
            // 앞 수 읽기: 기다리는 동안 한 틱에 한 방향씩 끝까지 돌려 보고, 피해가 더 빨리·크게 들어가는 쪽으로 바꾼다.
            if (!throwPressed && candidateNext < Math.Min(candidateCount, profile.LookaheadThrows))
            {
                var candidate = throwCandidates[candidateNext];
                float score = LookThrow(w, candidate);
                stats.Lookaheads++;
                if (score > candidateBest)
                {
                    if (candidateNext > 0 && score > 0f) stats.LookaheadSwitches++;
                    candidateBest = score;
                    throwDir = candidate;
                }
                candidateNext++;
            }
            byte aim = AimInput.Quantize(new Vector2(throwDir.X, throwDir.Y));
            if (--throwWait > 0 || throwPressed || (prevButtons & InputButtons.Grab) != 0)
                return new InputFrame(0, 0, InputButtons.None, aim);
            throwPressed = true;
            return new InputFrame(0, 0, InputButtons.Grab, aim);
        }

        /// <summary>
        /// 던질 방향: 32방향마다 들고 있는 자리에서 그 쪽으로 나아가 처음 닿는 지형·경계까지의 거리를 잰다.
        /// 조준 잘하는 난이도는 가장 가까이 박히는 쪽(흔들림 약간), 아니면 박히는 방향 중 아무 데나. 지형 판정만 보고 구조물은 보지 않는다.
        /// </summary>
        Vec2 PickThrow(SimWorld w, in FighterState me)
        {
            var arena = w.Arena;
            float half = w.Config.HalfBody;
            float hold = w.Config.Movement.BodySize + .1f;
            // 점수가 낮은 순(가까이 박히는 순)으로 앞 수 읽기 후보를 모은다.
            candidateCount = 0;
            var scores = candidateScores;
            for (int i = 0; i < AimDirections.Count; i += 2)
            {
                var d = AimDirections.Direction(i);
                float distance = SlamDistance(arena, me.Position + d * hold, d, half);
                if (distance < 0f)
                    continue;
                float score = profile.AimThrows ? distance + rng.NextFloat01() * profile.Noise * 6f : rng.NextFloat01();
                int at = candidateCount;
                while (at > 0 && scores[at - 1] > score) at--;
                if (at >= throwCandidates.Length)
                    continue;
                int last = Math.Min(candidateCount, throwCandidates.Length - 1);
                for (int k = last; k > at; k--)
                {
                    scores[k] = scores[k - 1];
                    throwCandidates[k] = throwCandidates[k - 1];
                }
                scores[at] = score;
                throwCandidates[at] = d;
                candidateCount = Math.Min(candidateCount + 1, throwCandidates.Length);
            }
            if (candidateCount == 0)
                return new Vec2(me.Position.X >= 0f ? 1f : -1f, .3f);
            return throwCandidates[0];
        }

        /// <summary>start에서 direction으로 나아가 지형에 닿거나 경계를 넘기까지의 거리. 시작 자리가 막혔거나 ThrowReach 안에 없으면 −1.</summary>
        static float SlamDistance(ArenaDef arena, Vec2 start, Vec2 direction, float half)
        {
            float body = half * .9f;
            if (TerrainCollision.OverlapsSolid(start, body, arena))
                return -1f;
            for (float s = ThrowStep; s <= ThrowReach; s += ThrowStep)
            {
                var p = start + direction * s;
                if (TerrainCollision.OverlapsSolid(p, body, arena))
                    return s;
                if (SimMath.Abs(p.X) > arena.BoundaryHalfWidth - half || SimMath.Abs(p.Y) > arena.BoundaryHalfHeight - half)
                    return s;
            }
            return -1f;
        }

        /// <summary>
        /// 던지기 앞 수 읽기: 지금 상태의 사본에서 이 방향으로 바로 던지고(상대는 손을 놓음) LookTicks까지(단계가 바뀌면 거기까지) 돌려,
        /// 상대가 잃은 체력 합(튕겨 또 박힌 것 포함) × 100 − 처음 피해까지 걸린 틱, 피해가 없으면 0.
        /// 사본은 공유 맵 정의를 함께 쓰므로 끝나면 지금 상태로 되돌린다.
        /// </summary>
        float LookThrow(SimWorld w, Vec2 direction)
        {
            var sim = Scratch(w);
            if (sim == null)
                return 0f;
            int target = 1 - fighter;
            float score = 0f;
            try
            {
                sim.State = w.State;
                int health = sim.State.GetFighter(target).Health;
                var phase = sim.State.Match.Phase;
                byte aim = AimInput.Quantize(new Vector2(direction.X, direction.Y));
                var press = new InputFrame(0, 0, InputButtons.Grab, aim);
                var hold = new InputFrame(0, 0, InputButtons.None, aim);
                var idle = default(InputFrame);
                int first = -1, lost = 0;
                for (int t = 0; t < LookTicks; t++)
                {
                    var mine = t == 0 ? press : hold;
                    if (fighter == 0) sim.Step(mine, idle);
                    else sim.Step(idle, mine);
                    lost = health - sim.State.GetFighter(target).Health;
                    if (lost > 0 && first < 0)
                        first = t;
                    if (sim.State.Match.Phase != phase)
                        break;
                }
                if (lost > 0)
                    score = lost * 100f - first;
            }
            finally
            {
                TerrainDestruction.Sync(w.State, w.Arena);
            }
            return score;
        }

        /// <summary>앞 수 읽기용 사본(같은 설정·같은 맵 배열). 월드나 설정이 바뀌면 새로 만든다.</summary>
        SimWorld Scratch(SimWorld w)
        {
            if (scratch != null && scratchSource == w && scratchConfig == w.Config)
                return scratch;
            var arenas = new ArenaDef[w.ArenaCount];
            for (int i = 0; i < arenas.Length; i++) arenas[i] = w.GetArena(i);
            try
            {
                scratch = new SimWorld(w.Config, arenas, w.State);
            }
            catch (ArgumentException)
            {
                scratch = null;
            }
            scratchSource = w;
            scratchConfig = w.Config;
            return scratch;
        }

        // 파편 --------------------------------------------------------------------

        /// <summary>이 선수가 손에 든(당기는 중 포함) 파편 자리, 없으면 −1.</summary>
        static int CarriedFragment(in SimState s, int index)
        {
            for (int i = 0; i < TerrainState.FragmentCapacity; i++)
            {
                var f = s.Terrain.GetFragment(i);
                if (FragmentMode.InHand(f.Mode) && f.Holder == index)
                    return i;
            }
            return -1;
        }

        /// <summary>쉬는(놓인·거의 멈춘) 파편이면 그 위치.</summary>
        static bool LooseAt(SimWorld w, int slot, out Vec2 at)
        {
            at = default;
            var arena = w.Arena;
            if (slot < 0 || slot >= TerrainState.FragmentCapacity || slot >= arena.FragmentBodyCount)
                return false;
            if (w.State.Terrain.GetFragment(slot).Mode != FragmentMode.Loose)
                return false;
            ref readonly var body = ref PropState.At(w.State.Props, arena.FragmentBody(slot));
            if (SimMath.Length(body.Velocity) >= w.Config.Combat.Destruct.SettleSpeed * 1.5f)
                return false;
            at = body.Position;
            return true;
        }

        /// <summary>FetchRange 안의 가장 가까운 쉬는 파편(상대가 나보다 0.5칸 넘게 가까운 것은 뺀다).</summary>
        static bool FindLoose(SimWorld w, in FighterState me, in FighterState other, out int slot, out float distance)
        {
            slot = -1;
            distance = float.MaxValue;
            for (int i = 0; i < TerrainState.FragmentCapacity; i++)
            {
                if (!LooseAt(w, i, out var at))
                    continue;
                float mine = SimMath.Length(at - me.Position);
                if (mine > FetchRange || mine >= distance || SimMath.Length(at - other.Position) < mine - .5f)
                    continue;
                slot = i;
                distance = mine;
            }
            return slot >= 0;
        }

        /// <summary>
        /// 파편을 든 동안: 거리를 두며 상대 앞 자리(파편이 날아가는 시간만큼)를 조준하고, 기다린 시간이 지나거나 상대가 바로 앞이면
        /// 가는 길이 지형에 막히지 않았을 때 새 좌클릭으로 던진다(던지기 수 세기는 손을 떠날 때).
        /// </summary>
        InputFrame Shoot(SimWorld w, in FighterState me, in FighterState other, Vector2 delta, int slot)
        {
            if (plan != Plan.Space && plan != Plan.Approach && plan != Plan.Retreat)
                StartPlan(Plan.Space, profile.ThinkTicks);
            var cfg = w.Config;
            if (shotWait < 0)
                shotWait = rng.Range(profile.ShotWaitMin, profile.ShotWaitMax + 1);
            shotWait--;
            var frag = w.State.Terrain.GetFragment(slot);
            float speed = cfg.Combat.Destruct.CursorCarry ? cfg.Combat.Grab.ThrowSpeed : cfg.Combat.Destruct.ShotSpeed;
            float dist = delta.magnitude;
            int travel = (int)(dist / Math.Max(1f, speed) * SimConfig.TickRate) + 6;
            var lead = Predict(other, travel);
            var toLead = new Vector2(lead.X - me.Position.X, lead.Y - me.Position.Y);
            byte aim = Aim(toLead, aimError);
            // 누른 뒤에도 손에 그대로 있으면(눌림이 먹히지 않음) 잠시 뒤 다시 누른다.
            if (shotPressedAt >= 0 && frag.Mode == FragmentMode.Held && newestTick - shotPressedAt > 20)
                shotPressedAt = -1;
            if (frag.Mode == FragmentMode.Held && shotPressedAt < 0 && (prevButtons & InputButtons.Grab) == 0 && me.InMovementState
                && (shotWait <= 0 || dist < 3f) && dist < 16f && LineClear(w.Arena, me.Position, lead))
            {
                shotPressedAt = newestTick;
                stats.Shots++;
                return new InputFrame(0, 0, InputButtons.Grab, aim);
            }
            planTicks--;
            if (planTicks <= 0)
                StartPlan(Plan.Space, profile.ThinkTicks);
            // 거리 두기: 던지기 좋은 거리(5~8칸)를 지킨다.
            int dir = dist > 8f ? Math.Sign(delta.x) : dist < 5f ? -Math.Sign(delta.x) : 0;
            if (dir != 0 && me.WallSide == dir && dist < 8f)
                dir = 0;
            var walk = Move(w, me, delta, dir, dist > 8f ? delta.y : 0f);
            return new InputFrame(walk.MoveX, walk.MoveY, walk.Buttons & ~InputButtons.Grab, aim);
        }

        /// <summary>a에서 b까지 지형에 막히지 않는가(파편 반지름쯤의 점으로 0.5칸씩).</summary>
        static bool LineClear(ArenaDef arena, Vec2 a, Vec2 b)
        {
            var d = b - a;
            float length = SimMath.Length(d);
            if (length < 1e-3f)
                return true;
            var step = d / length;
            for (float s = .8f; s < length - .5f; s += .5f)
                if (TerrainCollision.OverlapsSolid(a + step * s, .2f, arena))
                    return false;
            return true;
        }

        /// <summary>
        /// 상대가 파편을 던지기 시작한 틱을 적는다(당기기·날아감 동안, 당기기는 눈에 보이는 예고 동작이다). 다른 상태가 되면 지운다.
        /// 날아가는 파편은 반응 지연보다 빨리 닿으므로, 사람처럼 당기는 모습을 보고 피한다.
        /// </summary>
        void WatchShots(SimWorld w, in FighterState me)
        {
            int other = 1 - fighter;
            int carried = CarriedFragment(w.State, other);
            if (carried >= 0 && w.State.Terrain.GetFragment(carried).Mode == FragmentMode.Held)
            {
                if (carrySeenAt < 0) carrySeenAt = newestTick;
            }
            else carrySeenAt = -1;
            for (int i = 0; i < shotSeenAt.Length; i++)
            {
                var f = w.State.Terrain.GetFragment(i);
                bool theirs = (f.Mode == FragmentMode.Shot || f.Mode == FragmentMode.Windup) && f.Holder == other;
                if (!theirs)
                {
                    shotSeenAt[i] = -1;
                    shotAnswered &= ~(1 << i);
                }
                else if (shotSeenAt[i] < 0)
                    shotSeenAt[i] = newestTick;
            }
        }

        /// <summary>
        /// 처음 본 지 반응 지연이 지났고 아직 정하지 않은 상대 파편이 곧 내 몸 가까이 지나가는가.
        /// 날아가는 파편은 지금 속도로, 당기는 파편은 정해 둔 던질 방향(손 자리에서 던지기 속도)으로 잰다.
        /// </summary>
        bool ThreatShot(SimWorld w, in FighterState me, out int slot, out Vec2 at, out Vec2 velocity)
        {
            slot = -1;
            at = velocity = default;
            var arena = w.Arena;
            for (int i = 0; i < shotSeenAt.Length && i < arena.FragmentBodyCount; i++)
            {
                if (shotSeenAt[i] < 0 || (shotAnswered & (1 << i)) != 0 || newestTick - shotSeenAt[i] < reaction)
                    continue;
                var frag = w.State.Terrain.GetFragment(i);
                ref readonly var body = ref PropState.At(w.State.Props, arena.FragmentBody(i));
                Vec2 from = body.Position, v = body.Velocity;
                if (frag.Mode == FragmentMode.Windup)
                {
                    if (frag.TargetAim == 0)
                        continue;
                    var cfg = w.Config;
                    float speed = cfg.Combat.Destruct.CursorCarry ? cfg.Combat.Grab.ThrowSpeed : cfg.Combat.Destruct.ShotSpeed;
                    from = TerrainDestruction.HandPosition(w.State.GetFighter(1 - fighter), frag, cfg);
                    v = AimDirections.Direction(AimDirections.Index(frag.TargetAim)) * speed;
                }
                if (!ShotThreatens(me.Position, from, v, w.Config.HalfBody + .9f, .8f, out _))
                    continue;
                slot = i;
                at = from;
                velocity = v;
                return true;
            }
            return false;
        }

        /// <summary>직선으로 나아가는 점(at, velocity 초당)이 horizon초 안에 target에서 radius 안을 지나가는가. arrive는 가장 가까워지는 시각(초).</summary>
        public static bool ShotThreatens(Vec2 target, Vec2 at, Vec2 velocity, float radius, float horizon, out float arrive)
        {
            arrive = 0f;
            float speedSq = velocity.LengthSquared;
            if (speedSq < 1f)
                return false;
            var rel = target - at;
            arrive = Vec2.Dot(rel, velocity) / speedSq;
            if (arrive <= 0f || arrive > horizon)
                return false;
            var miss = rel - velocity * arrive;
            return miss.LengthSquared < radius * radius;
        }

        /// <summary>피하기: 위·아래에서 오면 떨어질 자리 반대쪽으로 달리고, 옆에서 오면 제자리에서 뛴다.</summary>
        void StartDodge(in FighterState me, Vec2 at, Vec2 velocity)
        {
            StartPlan(Plan.Dodge, 14);
            stats.Dodges++;
            if (SimMath.Abs(velocity.Y) > SimMath.Abs(velocity.X))
            {
                dodgeX = me.Position.X >= at.X ? 1 : -1;
                jumpHold = 0;
            }
            else
            {
                dodgeX = 0;
                jumpHold = me.Grounded && (prevButtons & InputButtons.Jump) == 0 ? 12 : 0;
            }
        }

        // 벽 뚫기 ------------------------------------------------------------------

        /// <summary>45틱마다 상대 쪽으로 가로 거리가 3칸 넘게 남았는데 1칸도 못 나아갔는지 잰다.</summary>
        void TrackProgress(in FighterState me, Vector2 delta)
        {
            if (++progressTick < 45)
                return;
            progressTick = 0;
            bool trying = plan == Plan.Approach || plan == Plan.Space;
            noProgress = trying && Mathf.Abs(delta.x) > 3f && Mathf.Abs(me.Position.X - progressX) < 1f ? noProgress + 1 : 0;
            progressX = me.Position.X;
        }

        /// <summary>dir 쪽 2.4칸 안에 지형이 있고 그 자리가 경기장 끝(경계)이 아닌가.</summary>
        static bool WallAhead(SimWorld w, in FighterState me, int dir)
        {
            if (dir == 0)
                return false;
            var arena = w.Arena;
            float half = w.Config.HalfBody;
            for (float s = .4f; s <= 2.4f; s += .4f)
            {
                var p = me.Position + new Vec2(dir * s, 0f);
                if (SimMath.Abs(p.X) > arena.BoundaryHalfWidth - half - .5f)
                    return false;
                if (TerrainCollision.OverlapsSolid(p, half * .8f, arena))
                    return true;
            }
            return false;
        }

        // 도움 ------------------------------------------------------------------

        /// <summary>조준 값(1~64) + 오차 칸. 방향이 없으면 0.</summary>
        static byte Aim(Vector2 delta, int error)
        {
            byte aim = AimInput.Quantize(delta);
            return aim == 0 || error == 0 ? aim : AimDirections.Encode(AimDirections.Index(aim) + error);
        }

        /// <summary>한 걸음 잡기가 닿는 몸 중심 거리(잡기 상자 앞 끝 + 몸 반폭 + 한 걸음 조금).</summary>
        /// <summary>
        /// 카드 선택(3단계): 등급이 높은 카드, 같은 등급이면 아직 없는 카드, 그래도 같으면 기존 자동 선택 순서에 가까운 카드.
        /// 쉬움은 기존 자동 선택 그대로다. 지금 카드는 능력이 없는 시험 카드라 등급만 본다(능력이 생기면 여기서 습관과 맞춘다).
        /// 확정 상태(선택지·보유 카드)만 읽고 무작위를 쓰지 않아, 한 선택 단계 동안 몇 번 물어도 같은 답이다. 선택지 번호(0부터)를 낸다.
        /// </summary>
        public int ChooseCard(SimWorld w, int player)
        {
            var m = w.State.Match;
            int n = m.OptionCount;
            if (n <= 0)
                return 0;
            int fallback = m.GetPicks(player) % n;
            if (difficulty == BotDifficulty.Easy)
                return fallback;
            var held = w.State.GetFighter(player).Augments;
            int best = fallback, bestScore = int.MinValue;
            for (int i = 0; i < n; i++)
            {
                int option = m.GetOption(i);
                if (!PickOption.IsAugment(option))
                    continue;
                int id = PickOption.AugmentOf(option);
                int rarity = 0;
                var defs = w.Config.Augments;
                for (int k = 0; k < defs.Length; k++)
                    if (defs[k].Id == id) { rarity = (int)defs[k].Rarity; break; }
                int score = rarity * 100 + (held.Stacks(id) == 0 ? 10 : 0) - ((i - fallback + n) % n);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = i;
                }
            }
            return best;
        }

        public static float GrabReach(SimConfig config)
        {
            ref readonly var g = ref config.Combat.Grab;
            return g.BoxOffset + g.BoxWidth * .5f + config.HalfBody + .3f;
        }

        /// <summary>박치기 단계의 대략 닿는 몸 중심 거리: 출발 속도에서 틱마다 감속해 끝날 때까지 간 거리 + 몸 크기(지형·증강은 보지 않음).</summary>
        public static float LungeReach(SimConfig config, int stage)
        {
            ref readonly var g = ref config.Combat.Grip;
            ref readonly var c = ref config.Combat.Charge;
            float v = g.Enabled ? (stage >= 3 ? g.Stage3Speed : stage == 2 ? g.Stage2Speed : g.Stage1Speed) : c.LungeMaxSpeed;
            float dt = 1f / SimConfig.TickRate;
            float d = 0f;
            for (int t = 0; t < Math.Max(1, c.LungeMaxTicks); t++)
            {
                d += v * dt;
                v = Math.Max(0f, v - c.LungeDrag * dt);
                if (v < c.LungeEndSpeed)
                    break;
            }
            return d + config.Movement.BodySize;
        }

        /// <summary>단계 s로 나가도록 우클릭을 누르고 있을 행동 틱(그 단계 구간의 앞쪽 3분의 1, 3단은 진입 + 3틱).</summary>
        public static int ChargeTarget(SimConfig config, int stage)
        {
            ref readonly var g = ref config.Combat.Grip;
            if (!g.Enabled)
                return config.Combat.Body.TapHoldTicks + config.Combat.Body.MinLungeChargeTicks + 4;
            if (stage >= 3)
                return Math.Min(g.Stage3Ticks + 3, g.AutoReleaseTicks - 1);
            if (stage == 2)
                return g.Stage2Ticks + (g.Stage3Ticks - g.Stage2Ticks) / 3;
            return g.Stage1Ticks + (g.Stage2Ticks - g.Stage1Ticks) / 3;
        }
    }
}
