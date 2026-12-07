using System;
using Knockbox.Simulation;
using UnityEngine;

namespace Knockbox.Game
{
    /// <summary>연습 봇 난이도(2026-12-07 사용자 결정: 쉬움·보통·어려움, 기본 보통).</summary>
    public enum BotDifficulty : byte
    {
        Easy,
        Normal,
        Hard,
    }

    /// <summary>
    /// 난이도별 연습 봇 수치(2026-12-07 재작성). 세 난이도는 같은 판단 구조(시뮬레이션 사본 탐색 + 상대 모델 + 결과 기억)에 이 숫자만 바꿔 쓴다.
    /// 강함은 반응 지연·생각 예산·읽는 상대 의도 수·배우는 빠르기·판단 흔들림·조준 오차·쓰는 기술 범위에서 나온다. 수치는 플레이로 정할 임시값이다.
    /// </summary>
    public struct BotProfile
    {
        /// <summary>상대를 보는 지연(틱). 봇은 이만큼 지난 상대 상태만 본다(입력·미래 읽기 없음).</summary>
        public int ReactionTicks;
        /// <summary>판단할 때마다 반응 지연에 더하는 무작위 틱(0~이 값).</summary>
        public int ReactionJitter;
        /// <summary>움직임 행동을 새로 고르는 최소 간격(틱).</summary>
        public int DecideTicks;
        /// <summary>한 틱의 생각 예산(사본 비용 단위, 1단위 ≈ 가벼운 맵 사본 한 틱). 클수록 많은 행동·상대 의도를 빨리 본다. 무거운 맵에서는 같은 예산으로 덜 돌린다.</summary>
        public int SearchTicks;
        /// <summary>한 번의 탐색이 끝나지 않아도 이 틱이 지나면 본 만큼으로 고른다.</summary>
        public int MaxBatchTicks;
        /// <summary>행동마다 사본으로 맞춰 보는 상대 의도의 최대 수(가능성 높은 순).</summary>
        public int Intents;
        /// <summary>판단 흔들림(피해 단위 온도). 값이 비슷한 행동 사이에서 무작위로 고르는 폭.</summary>
        public float Temperature;
        /// <summary>받는 피해의 무게(준 피해 1 대비). 크면 조심스럽다.</summary>
        public float Risk;
        /// <summary>조준 오차: 행동마다 64방향 조준을 ±이 칸 안에서 비튼다(1칸 5.6°).</summary>
        public int AimError;
        /// <summary>상대 움직임 예측(0 본 자리 ~ 1 반응 지연과 비행 시간만큼 앞).</summary>
        public float Lead;
        /// <summary>쓰는 박치기의 가장 높은 단계(1~3).</summary>
        public int MaxStage;
        /// <summary>미리 못 보고 날아오는 박치기를 보면 잡기 자세로 받는 확률(반사).</summary>
        public float Catch;
        /// <summary>충전 중 상대 잡기 자세·접근을 보면 잡기 자세·잡기로 바꾸는 확률(반사).</summary>
        public float Switch;
        /// <summary>상대가 멀 때 다가가 압박하는 정도(0~1, 상황 판단 점수의 크기).</summary>
        public float Aggression;
        /// <summary>빈틈(충전·자세·헛잡기)을 보면 잡으러 드는 정도(0~1, 상황 판단 점수).</summary>
        public float Punish;
        /// <summary>상황 판단 점수(0~1 남짓)를 피해 단위로 바꾸는 무게. 사본 값·결과 기억이 이 위에 더해진다.</summary>
        public float PriorWeight;
        /// <summary>던질 때 가장 가까이 박히는 쪽을 고른다. 거짓이면 박히는 방향 중 아무 데나.</summary>
        public bool AimThrows;
        /// <summary>잡은 뒤 던지기까지 기다리는 틱(최소~최대).</summary>
        public int ThrowWaitMin, ThrowWaitMax;
        /// <summary>떨어질 때 가까운 바닥 쪽으로 틀며 이단 점프로 버티기(2026-12-07부터 길찾기 격자·벽 오르기·오르는 이단 점프는 모든 난이도가 쓴다).</summary>
        public bool Navigate;
        /// <summary>잡기 자세를 유지하는 최대 틱.</summary>
        public int StanceTicks;
        /// <summary>떨어진 파편을 주워 던지는 정도(0~1, 줍기 값에 곱함).</summary>
        public float Fragments;
        /// <summary>파편을 들고 던지기까지 기다리는 틱(최소~최대).</summary>
        public int ShotWaitMin, ShotWaitMax;
        /// <summary>날아오는 파편을 보면 피하는 확률(0~1).</summary>
        public float Dodge;
        /// <summary>길이 막혀 한동안 나아가지 못하면 3단 박치기로 앞 벽을 뚫는다.</summary>
        public bool BreakWalls;
        /// <summary>던지기 방향 앞 수 읽기 후보 수(0이면 지형 추정만).</summary>
        public int LookaheadThrows;
        /// <summary>파편 조준 앞 수 읽기 후보 수(0이면 곧장 겨눔).</summary>
        public int LookaheadShots;
        /// <summary>상대 모델을 판단에 싣는 정도(0이면 사전 분포만, 1이면 배운 분포).</summary>
        public float Adapt;
        /// <summary>상대 모델이 옛 표본을 잊는 비율(클수록 방식 변화에 빨리 따라감).</summary>
        public float LearnRate;
        /// <summary>결과 기억을 판단에 싣는 정도(0이면 끔).</summary>
        public float Memory;
        /// <summary>결과 기억이 새 결과로 바뀌는 비율.</summary>
        public float MemoryRate;
        /// <summary>길찾기에 쓰는 조합 동작 묶음(BotMoveSkills.HopMask·WallMask·LungeMask). 쉬움은 점프·벽 오르기만, 보통·어려움은 공중 박치기까지.</summary>
        public int SkillMask;

        public static BotProfile For(BotDifficulty difficulty)
        {
            switch (difficulty)
            {
                case BotDifficulty.Easy:
                    return new BotProfile
                    {
                        ReactionTicks = 28, ReactionJitter = 8, DecideTicks = 16, SearchTicks = 10, MaxBatchTicks = 30, Intents = 1,
                        Temperature = 4f, Risk = .8f, AimError = 4, Lead = 0f, MaxStage = 2, Catch = .15f, Switch = .1f, Aggression = .35f, Punish = .2f, PriorWeight = 20f,
                        AimThrows = false, ThrowWaitMin = 24, ThrowWaitMax = 42, Navigate = false, StanceTicks = 30,
                        Fragments = .3f, ShotWaitMin = 30, ShotWaitMax = 60, Dodge = .1f, BreakWalls = false, LookaheadThrows = 0, LookaheadShots = 0,
                        Adapt = .3f, LearnRate = .05f, Memory = .3f, MemoryRate = .05f, SkillMask = BotMoveSkills.HopMask | BotMoveSkills.WallMask,
                    };
                case BotDifficulty.Hard:
                    return new BotProfile
                    {
                        ReactionTicks = 11, ReactionJitter = 3, DecideTicks = 3, SearchTicks = 36, MaxBatchTicks = 12, Intents = 3,
                        Temperature = .5f, Risk = 1.1f, AimError = 1, Lead = 1f, MaxStage = 3, Catch = .85f, Switch = .85f, Aggression = .8f, Punish = .9f, PriorWeight = 20f,
                        AimThrows = true, ThrowWaitMin = 6, ThrowWaitMax = 14, Navigate = true, StanceTicks = 70,
                        Fragments = .8f, ShotWaitMin = 6, ShotWaitMax = 16, Dodge = .8f, BreakWalls = true, LookaheadThrows = 5, LookaheadShots = 7,
                        Adapt = 1f, LearnRate = .15f, Memory = 1f, MemoryRate = .2f, SkillMask = BotMoveSkills.AllMasks,
                    };
                default:
                    return new BotProfile
                    {
                        ReactionTicks = 18, ReactionJitter = 5, DecideTicks = 8, SearchTicks = 22, MaxBatchTicks = 18, Intents = 2,
                        Temperature = 1.6f, Risk = 1f, AimError = 2, Lead = .5f, MaxStage = 3, Catch = .5f, Switch = .45f, Aggression = .6f, Punish = .55f, PriorWeight = 20f,
                        AimThrows = true, ThrowWaitMin = 12, ThrowWaitMax = 26, Navigate = true, StanceTicks = 50,
                        Fragments = .55f, ShotWaitMin = 14, ShotWaitMax = 32, Dodge = .45f, BreakWalls = true, LookaheadThrows = 2, LookaheadShots = 3,
                        Adapt = .7f, LearnRate = .1f, Memory = .7f, MemoryRate = .12f, SkillMask = BotMoveSkills.AllMasks,
                    };
            }
        }
    }

    /// <summary>봇이 한 일의 횟수(검사·로그용, 판단에는 쓰지 않는다). Reset에서 0으로.</summary>
    public struct BotStats
    {
        /// <summary>파편을 주우러 간 횟수, 파편을 던진 횟수, 날아오는 파편을 피한 횟수, 벽 뚫기 박치기를 시작한 횟수.</summary>
        public int Fetches, Shots, Dodges, Breaches;
        /// <summary>던지기 앞 수 읽기로 돌려 본 방향 수와, 지형 추정 1순위 대신 다른 방향을 고른 횟수.</summary>
        public int Lookaheads, LookaheadSwitches;
        /// <summary>파편 조준 앞 수 읽기로 날려 본 조준 수와, 그중 맞은 조준 수.</summary>
        public int ShotLooks, ShotLookHits;
        /// <summary>충전 중 상대 잡기 자세·접근을 보고 잡기 자세·잡기로 바꾼 횟수.</summary>
        public int Switches;
        /// <summary>맞충전에서 먼저 뗀(또는 자세로 바꾼) 수.</summary>
        public int Races;
        /// <summary>탐색 묶음 수, 돌린 (행동, 상대 의도) 사본 수, 돌린 사본 틱 합, 탐색으로 고른 횟수.</summary>
        public int Batches, Rollouts, RolloutTicks, Decisions;
        /// <summary>결과 기억이 고친 판단(기억 없이는 다른 행동을 골랐을 판단) 수, 결과 기억 갱신 수.</summary>
        public int MemoryFlips, Outcomes;
        /// <summary>결과를 잰 행동마다 |실제 − 예측|의 합(예측 품질, 평균 = PredictionError / Outcomes).</summary>
        public float PredictionError;
        /// <summary>길찾기 격자 경유 칸을 따라 움직인 틱.</summary>
        public int NavTicks;
        /// <summary>길이 줄지 않아 금지한 길찾기 간선 묶음 수.</summary>
        public int NavBans;
        /// <summary>조합 동작 간선을 실행한 횟수, 출발 자리에서 확인이 되지 않아 금지한 횟수, 실행 중 끊긴 횟수.</summary>
        public int Skills, SkillFails, SkillAborts;
    }

    /// <summary>
    /// 연습 모드의 상대 봇(2026-12-07 재작성: 탐색형 효용 AI). 플레이어와 같은 조작(이동·점프·좌클릭 잡기 자세/잡기/던지기·우클릭 박치기 1~3단·조준)만 입력으로 낸다.
    /// 감지: 상대 상태를 틱마다 기록해 두고 반응 지연만큼 지난 상태만 본다(입력·무작위 흐름·미래를 몰래 읽지 않는다).
    /// 상대 모델(<see cref="BotOpponentModel"/>): 본 상대가 상황(거리·높이·봇 모습)마다 고른 의도(가만·접근·후퇴·박치기·잡기 자세·잡기)를 세고, 옛 표본을 잊어 방식 변화에 따라간다.
    /// 판단: 할 만한 행동(거리 두기·박치기 1~3단·잡기 자세·한 걸음 잡기 등)마다 상대가 할 법한 의도 몇 개를 맞세워 결정론 시뮬레이션 사본으로 끝까지 돌려 보고
    /// (사본의 상대는 본 모습, 사본의 무작위 흐름은 봇 시드로 바꿈), 의도 확률로 가중한 값(준 피해 − 받은 피해 + 끝 상태)에
    /// 상황 판단 점수(이전 봇의 검증된 행동별 규칙, 습관 계수는 상대 모델에서 읽음, × PriorWeight)와 결과 기억의 고침을 더해 고른다.
    /// 상대가 하던 충전·자세를 이어 할 때는 배운 떼는·푸는 틱과 그 흩어짐으로 몇 갈래(앞·뒤로 어긋난 시점)를 함께 본다.
    /// 사본 틱 예산을 틱마다 나눠 써 프레임 튐을 막고, 다 못 보면 본 만큼으로 고른다.
    /// 결과 기억(<see cref="BotOutcomeMemory"/>): 한 행동의 실제 결과와 예측의 차이를 행동 × 상황에 쌓아 다음 판단을 고친다. 던지기·파편 피해와 명중률도 배운다.
    /// 실행: 고른 행동을 사본에서 쓴 것과 같은 입력 규칙으로 푼다. 길찾기 격자(<see cref="BotNavGrid"/>)로 발판·구덩이·부서진 지형을 돌아가고, 걷기·점프로 안 되는 곳은 미리 돌려 본 조합 동작(<see cref="BotMoveSkills"/>: 대각선 이단 점프, 벽 오르기 → 벽 점프, 공중 박치기 → 이단 점프)으로 오른다.
    /// 반사: 미리 못 본 박치기 받기, 날아오는 파편 피하기, 충전 중 상대 자세 보고 바꾸기, 막히면 벽 뚫기. 잡으면 던질 방향을 사본으로 돌려 본다.
    /// 난이도(<see cref="BotDifficulty"/>)는 <see cref="BotProfile"/>의 숫자만 바꾼다. 같은 시드·같은 상황이면 같은 입력을 낸다.
    /// 상대 모델·결과 기억은 연습 세션 동안 Reset·맵 바꾸기·재대전을 넘어 이어지고, 새 세션에서 지운다(<see cref="ForgetHabits"/>).
    /// </summary>
    public sealed partial class PracticeBot : IInputSource
    {
        enum Plan : byte
        {
            /// <summary>거리 두기: 선호 거리로 걷는다.</summary>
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
        /// <summary>
        /// 한 틱에 조합 동작 찾기에 쓰는 시간 추정(µs, BotNavGrid.SkillTickCost로 몸 시뮬레이션 틱 수로 바꾼다, 2026-12-08).
        /// 길을 못 찾은 목표가 있으면 많이(그 목표 쪽 출발 칸부터), 아니면 조금씩만 돌려 평소 프레임 비용을 지킨다.
        /// </summary>
        const float SkillMicrosDemand = 250f, SkillMicrosIdle = 40f;

        readonly Func<SimWorld> world;
        readonly int fighter;
        readonly uint seed;
        readonly FighterState[] seen = new FighterState[History];
        readonly FighterState[] mine = new FighterState[History];
        readonly BotPosture[] posture = new BotPosture[History];
        int newestTick, count;
        InputFrame last;

        BotDifficulty difficulty = BotDifficulty.Normal;
        BotProfile profile = BotProfile.For(BotDifficulty.Normal);
        SimRng rng;

        readonly BotOpponentModel model = new BotOpponentModel();
        readonly BotOutcomeMemory memory = new BotOutcomeMemory();
        readonly BotNavGrid nav = new BotNavGrid();

        Plan plan;
        int planTicks, planAge, reaction, aimError, stage, chargeTarget, sinceDecide;
        bool planStarted, planReleased, switchChecked, abortChecked, raceChecked, lungeAnswered;
        ActionState lastSeenAction;
        BotStats stats;

        /// <summary>한 일의 횟수(검사·로그용).</summary>
        public BotStats Stats => stats;

        /// <summary>상대 모델(검사·로그용, 읽기만).</summary>
        public BotOpponentModel Model => model;

        /// <summary>결과 기억(검사·로그용, 읽기만).</summary>
        public BotOutcomeMemory Memory => memory;

        /// <summary>새 연습 세션: 상대 모델과 결과 기억을 지운다(Reset은 남긴다).</summary>
        public void ForgetHabits()
        {
            model.Clear();
            memory.Clear();
        }

        public PracticeBot(Func<SimWorld> world, int fighter, uint seed)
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
                profile = BotProfile.For(value);
                ApplyRates();
                sinceDecide = 1000;
            }
        }

        /// <summary>지금 수치. 검사·조정에서 난이도 수치를 바꿔 볼 때만 직접 넣는다(난이도를 다시 정하면 그 난이도 값으로 돌아간다).</summary>
        public BotProfile Profile
        {
            get => profile;
            set
            {
                profile = value;
                ApplyRates();
            }
        }

        void ApplyRates()
        {
            model.LearnRate = profile.LearnRate;
            memory.Rate = profile.MemoryRate;
        }

        /// <summary>새 경기·맵: 기록과 계획을 처음 상태로(상대 모델·결과 기억은 남긴다). 시드는 난이도마다 다르게 섞는다.</summary>
        public void Reset()
        {
            rng = new SimRng(seed * 2654435761u + 0x9E37u * (uint)(difficulty + 1));
            ApplyRates();
            count = 0;
            newestTick = int.MinValue;
            last = default;
            stats = default;
            ResetPlans();
        }

        /// <summary>틱이 끊기면(새 경기·맵·라운드 재구성) 판단 상태를 처음으로.</summary>
        void ResetPlans()
        {
            plan = Plan.Space;
            planTicks = planAge = 0;
            sinceDecide = 1000;
            reaction = profile.ReactionTicks;
            aimError = stage = chargeTarget = 0;
            planStarted = planReleased = switchChecked = abortChecked = raceChecked = lungeAnswered = false;
            lastSeenAction = ActionState.Idle;
            ResetAct();
            ResetObserve();
            ResetOutcomes();
            CancelBatch();
        }

        public InputFrame Poll(int tick)
        {
            var w = world();
            if (w == null)
                return default;
            int now = w.State.Tick;
            // 같은 틱을 두 번 물으면(입력 라우터가 다시 부름) 같은 답을 준다.
            if (count > 0 && now == newestTick)
                return last;
            var me = w.State.GetFighter(fighter);
            Record(now, w.State.GetFighter(1 - fighter), me);
            nav.Bind(w.Arena, w.Config, true);
            nav.SkillMask = profile.SkillMask;
            nav.SetTemplate(me);
            NoteEvents(w);
            ObserveOpponent();
            TrackOutcomes(w, me);
            Search(w);
            last = Decide(w, me);
            nav.Step(3);
            nav.StepSkills(nav.SkillDemand ? SkillMicrosDemand : SkillMicrosIdle);
            return last;
        }

        // 감지 ------------------------------------------------------------------

        void Record(int tick, in FighterState other, in FighterState me)
        {
            // 틱이 이어지지 않으면 기록을 새로 시작한다.
            if (count == 0 || tick != newestTick + 1)
            {
                count = 0;
                ResetPlans();
            }
            newestTick = tick;
            int slot = Slot(tick);
            seen[slot] = other;
            mine[slot] = me;
            posture[slot] = PostureOf(me);
            count = Math.Min(count + 1, History);
        }

        static int Slot(int tick) => ((tick % History) + History) % History;

        /// <summary>상대가 반응하는 봇의 모습.</summary>
        static BotPosture PostureOf(in FighterState me)
        {
            switch (me.Action)
            {
                case ActionState.Charge: return BotPosture.Charging;
                case ActionState.GripReady: return BotPosture.Stance;
                case ActionState.Lunge:
                case ActionState.Grab:
                case ActionState.Hitstun:
                case ActionState.Thrown:
                case ActionState.Recoil:
                case ActionState.Stagger:
                    return BotPosture.Exposed;
                default:
                    return me.GrabLockTicks > 0 ? BotPosture.Exposed : BotPosture.Neutral;
            }
        }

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

        // 상대 모델에 넣기 ----------------------------------------------------------

        const int WindowTicks = 15;
        int obsStanceAt = -1, obsStanceSit, obsWindow, obsWindowSit;
        float obsClosing;
        int myChangeAt = int.MinValue;
        BotPosture myLast;

        void ResetObserve()
        {
            obsStanceAt = -1;
            obsWindow = 0;
            obsClosing = 0f;
            myChangeAt = int.MinValue;
            myLast = BotPosture.Neutral;
        }

        /// <summary>
        /// 반응 지연만큼 지난 상대 모습(vt)이 바뀌는 순간을 의도 표본으로 센다. 상황은 그때 두 선수 거리·높이와 그 조금 전(4~18틱) 봇의 가장 두드러진 모습이다
        /// (상대는 봇 모습을 보고 반응하므로). 충전 시작 = 박치기, 잡기 자세를 10틱 이하로 잡았다 놓음 = 잡기, 더 길면 잡기 자세.
        /// 그 밖의 움직임은 15틱 창마다 가까워진 속도로 접근·후퇴·가만으로 센다. 봇 모습이 바뀐 뒤 상대 공격 시작까지 틱은 반응 시간으로 배운다.
        /// </summary>
        void ObserveOpponent()
        {
            var nowPosture = posture[Slot(newestTick)];
            if (nowPosture != myLast)
            {
                myChangeAt = newestTick;
                myLast = nowPosture;
            }
            int vt = newestTick - reaction;
            if (count <= reaction + 20)
                return;
            var cur = seen[Slot(vt)];
            var prev = seen[Slot(vt - 1)];
            var meThen = mine[Slot(vt)];
            float dist = SimMath.Length(cur.Position - meThen.Position);
            float dy = cur.Position.Y - meThen.Position.Y;
            int sit = BotOpponentModel.Situation(dist, dy, SalientPosture(vt));
            if (cur.Action != prev.Action)
            {
                bool fromFree = prev.InMovementState;
                if (cur.Action == ActionState.Charge && fromFree)
                {
                    model.Observe(sit, BotIntent.Lunge);
                    Responded(vt);
                    obsWindow = 0;
                }
                if (prev.Action == ActionState.Charge && cur.Action == ActionState.Lunge)
                    model.ObserveRelease(prev.ActionTick);
                if (cur.Action == ActionState.GripReady && (fromFree || prev.Action == ActionState.Charge))
                {
                    obsStanceAt = vt;
                    obsStanceSit = sit;
                    Responded(vt);
                    obsWindow = 0;
                }
                if (prev.Action == ActionState.GripReady && obsStanceAt >= 0)
                {
                    int held = vt - obsStanceAt;
                    model.Observe(obsStanceSit, held <= 10 ? BotIntent.Grab : BotIntent.Stance);
                    if (held > 10) model.ObserveStance(held);
                    obsStanceAt = -1;
                }
                if (cur.Action == ActionState.Grab && fromFree)
                {
                    model.Observe(sit, BotIntent.Grab);
                    obsWindow = 0;
                }
            }
            if (cur.InMovementState && meThen.InMovementState | meThen.Action == ActionState.Charge | meThen.Action == ActionState.GripReady)
            {
                if (obsWindow == 0)
                {
                    obsWindowSit = sit;
                    obsClosing = 0f;
                }
                var to = meThen.Position - cur.Position;
                float d = SimMath.Length(to);
                if (d > 1e-3f) obsClosing += Vec2.Dot(cur.Velocity, to) / d;
                if (++obsWindow >= WindowTicks)
                {
                    float closing = obsClosing / obsWindow;
                    model.Observe(obsWindowSit, closing > 1.5f ? BotIntent.Advance : closing < -1.5f ? BotIntent.Retreat : BotIntent.Hold);
                    obsWindow = 0;
                }
            }
            else
                obsWindow = 0;
        }

        /// <summary>t보다 4~18틱 앞 봇의 가장 두드러진 모습(충전 &gt; 잡기 자세 &gt; 빈틈 &gt; 평소).</summary>
        BotPosture SalientPosture(int t)
        {
            var best = BotPosture.Neutral;
            int rank = 0;
            for (int k = 4; k <= 18 && k < count; k++)
            {
                var p = posture[Slot(t - k)];
                int r = p == BotPosture.Charging ? 3 : p == BotPosture.Stance ? 2 : p == BotPosture.Exposed ? 1 : 0;
                if (r > rank)
                {
                    rank = r;
                    best = p;
                }
            }
            return best;
        }

        void Responded(int vt)
        {
            int lag = vt - myChangeAt;
            if (myChangeAt != int.MinValue && lag > 0 && lag < 40)
                model.ObserveResponse(lag);
        }

        // 결과 기억에 넣기 ----------------------------------------------------------

        /// <summary>고른 행동 하나의 결과 재기: 봇 체력은 시작·끝 틱의 실제 값, 상대 체력은 반응 지연 뒤 본 값으로(같은 틱 기준) 잰다.</summary>
        struct Outcome
        {
            public BotOption Option;
            public int Situation, Start, End, Round, MyStart, OppStart;
            public float Predicted;
            public bool Live, OppCaptured;
        }

        readonly Outcome[] outcomes = new Outcome[6];
        // 던지기·파편 결과(던진 틱과 그때 본 상대 체력).
        int throwAt = int.MinValue, thrownAt = int.MinValue, shotAt = int.MinValue, myThrownHealth, throwOppHealth;
        bool shotHit;
        int shotDamage;

        void ResetOutcomes()
        {
            for (int i = 0; i < outcomes.Length; i++) outcomes[i].Live = false;
            throwAt = thrownAt = shotAt = int.MinValue;
        }

        void BeginOutcome(BotOption o, int situation, float predicted, int horizon, SimWorld w, in FighterState me)
        {
            for (int i = 0; i < outcomes.Length; i++)
            {
                if (outcomes[i].Live) continue;
                outcomes[i] = new Outcome
                {
                    Option = o, Situation = situation, Predicted = predicted, Start = newestTick, End = newestTick + horizon,
                    Round = w.State.Match.Round, MyStart = me.Health, Live = true,
                };
                return;
            }
        }

        /// <summary>끝난 결과를 기억에 넣는다. 라운드가 바뀌었거나 체력이 늘었으면(재구성) 버린다.</summary>
        void TrackOutcomes(SimWorld w, in FighterState me)
        {
            int vt = newestTick - reaction;
            for (int i = 0; i < outcomes.Length; i++)
            {
                ref var o = ref outcomes[i];
                if (!o.Live) continue;
                if (w.State.Match.Round != o.Round || newestTick - o.Start > 200)
                {
                    o.Live = false;
                    continue;
                }
                if (!o.OppCaptured && vt >= o.Start)
                {
                    o.OppStart = seen[Slot(o.Start)].Health;
                    o.OppCaptured = true;
                }
                if (!o.OppCaptured || vt < o.End)
                    continue;
                var meEnd = mine[Slot(o.End)];
                var oppEnd = seen[Slot(o.End)];
                o.Live = false;
                if (meEnd.Health > o.MyStart || oppEnd.Health > o.OppStart)
                    continue;
                float actual = (o.OppStart - oppEnd.Health) - profile.Risk * (o.MyStart - meEnd.Health) + EndBonus(meEnd, oppEnd);
                memory.Learn(o.Option, o.Situation, actual, o.Predicted);
                stats.Outcomes++;
                stats.PredictionError += Math.Abs(actual - o.Predicted);
            }
            // 던지기: 던진 뒤 60틱 동안 상대가 잃은 체력(반응 지연 뒤 본 값).
            if (throwAt != int.MinValue && vt >= throwAt + 60)
            {
                memory.LearnThrow(Math.Max(0, throwOppHealth - seen[Slot(throwAt + 60)].Health));
                throwAt = int.MinValue;
            }
            else if (throwAt != int.MinValue && vt == throwAt)
                throwOppHealth = seen[Slot(throwAt)].Health;
            if (thrownAt != int.MinValue && newestTick >= thrownAt + 60)
            {
                memory.LearnThrown(Math.Max(0, myThrownHealth - me.Health));
                thrownAt = int.MinValue;
            }
            if (shotAt != int.MinValue && newestTick >= shotAt + 60 + reaction)
            {
                memory.LearnShot(shotHit, shotDamage);
                shotAt = int.MinValue;
            }
        }

        /// <summary>
        /// 봇이 본 사건: 지형이 부서지면 길찾기 격자를 다시 만들고, 봇 자신의 던지기·던져짐·파편 던지기의 결과 재기를 시작한다.
        /// 상대에 관한 사건(파편 명중)은 결과 재기에만 쓰고 그 재기는 반응 지연 뒤에 끝난다.
        /// </summary>
        void NoteEvents(SimWorld w)
        {
            var ev = w.Events;
            for (int i = 0; i < ev.Count; i++)
            {
                ref readonly var e = ref ev[i];
                switch (e.Type)
                {
                    case SimEventType.TerrainBreak:
                    case SimEventType.TerrainCrack:
                        nav.MarkDirty();
                        break;
                    case SimEventType.Throw:
                        if (e.Fighter == 1 - fighter)
                            throwAt = newestTick;
                        else if (e.Fighter == fighter)
                        {
                            thrownAt = newestTick;
                            myThrownHealth = w.State.GetFighter(fighter).Health;
                        }
                        break;
                    case SimEventType.FragmentThrow:
                        if (e.Fighter == fighter)
                        {
                            shotAt = newestTick;
                            shotHit = false;
                            shotDamage = 0;
                        }
                        break;
                    case SimEventType.FragmentHit:
                        if (e.Fighter == 1 - fighter && shotAt != int.MinValue)
                        {
                            shotHit = true;
                            var d = w.Config.Combat.Destruct;
                            shotDamage = Math.Max(shotDamage, Math.Min(d.ShotDamageMax, Math.Max(d.ShotDamageMin, (int)(e.Strength * d.ShotDamagePerArea))));
                        }
                        break;
                }
            }
        }
    }
}
