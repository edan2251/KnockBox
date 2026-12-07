using System;
using Knockbox.Simulation;
using UnityEngine;

namespace Knockbox.Game
{
    /// <summary>
    /// 연습 봇 탐색(2026-12-07 재작성). 판단할 때마다 "묶음" 하나를 만든다: 지금 실제 상태의 사본에서 상대만 본 모습(반응 지연 전, 내다보기만큼 옮김)으로 바꾸고
    /// 무작위 흐름을 봇 시드로 바꾼 시작 상태, 그리고 (봇 행동, 상대 의도, 무게) 일거리 목록. 일거리 하나는 사본을 그 행동·의도의 입력 규칙으로 끝까지 돌려
    /// 값(준 피해 − Risk × 받은 피해 + 끝 상태)을 낸다. 한 틱에 SearchTicks 사본 틱까지만 돌리고 남으면 다음 틱에 이어 돌린다(사본 상태를 따로 둔다).
    /// 상대가 이미 충전·자세·박치기 중이면 의도는 "하던 대로" 하나다. 아니면 상대 모델에서 그 행동이 만들 봇 모습의 상황으로 의도 분포를 읽어
    /// 공격 의도(박치기·자세·잡기)와 나머지를 합친 움직임 하나 중 확률 높은 Intents개를 본다. 움직임 행동 × 움직임 의도는 돌리지 않고 0으로 둔다.
    /// </summary>
    public sealed partial class PracticeBot
    {
        /// <summary>의도 번호 6: 상대가 지금 하던 일을 그대로 이어 간다.</summary>
        const byte Continue = 6;
        const int MaxJobs = 40;

        struct Job
        {
            public BotOption Option;
            public byte Intent;
            public float Weight, Value;
            public int Horizon;
            /// <summary>하던 일을 잇는 상대(Continue)의 떼는·자세 푸는 틱 어긋남(배운 평균에서). 정확한 한 시점만 믿지 않도록 몇 갈래로 본다.</summary>
            public int Shift;
            public bool Done, Run;
        }

        /// <summary>사본에서 봇이 쓰는 입력 규칙의 상태(실제 실행도 같은 규칙을 쓴다).</summary>
        struct Drive
        {
            public BotOption Option;
            public int Age, Target, Hold;
            public float Preferred;
            public bool Pressed, Released, Done;
        }

        /// <summary>사본에서 상대가 쓰는 의도 입력 규칙의 상태.</summary>
        struct IntentDrive
        {
            public byte Kind;
            public int Age, Delay, Release, Hold, ContinueX;
            public bool Pressed;
        }

        readonly Job[] jobs = new Job[MaxJobs];
        int jobCount, jobNext;
        bool batchActive, batchReady;
        int batchStart, batchSituation;
        float batchDist;
        ActionState batchSeenAction, batchMyAction;
        // 첫 갈래(가장 그럴듯한 의도·평균 시점) 일거리 수, 하던 충전을 뗄 것으로 본 틱(묶음이 이보다 늦게 고르면 낡았다).
        int rank0Count, batchReleaseAt = int.MaxValue;
        ArenaDef batchArena;
        SimState snapshot, paused;
        bool rolling;
        int rollT, rollMyH, rollOppH;
        bool rollKoMe, rollKoOpp;
        Drive rollBot;
        IntentDrive rollOpp;
        SimWorld scratch, scratchSource;
        SimConfig scratchConfig;

        void CancelBatch()
        {
            batchActive = batchReady = rolling = false;
            jobCount = jobNext = 0;
        }

        /// <summary>판단 묶음을 쓸 수 있는 상태인가(경기·연습 중, 둘 다 움직일 수 있고 가까우며 위아래로 막히지 않음).</summary>
        bool CanSearch(SimWorld w, in FighterState me, in FighterState other)
        {
            var phase = w.State.Match.Phase;
            if (phase != MatchPhase.Fighting && phase != MatchPhase.Practice)
                return false;
            if (!me.InMovementState || !Moving(other) || CarriedFragment(w.State, fighter) >= 0)
                return false;
            var d = other.Position - me.Position;
            float dist = SimMath.Length(d);
            if (dist > 12.5f)
                return false;
            return !Walled(w.Arena, me, new Vector2(d.X, d.Y));
        }

        /// <summary>한 틱의 탐색: 묶음이 없으면 만들고, 예산만큼 일거리를 돌린다. 상황이 크게 바뀌면 묶음을 버린다.</summary>
        void Search(SimWorld w)
        {
            var me = w.State.GetFighter(fighter);
            var other = Seen(reaction);
            if (batchActive && !batchReady)
            {
                float dist = SimMath.Length(other.Position - me.Position);
                bool stale = w.Arena != batchArena || ActionGroup(other.Action) != ActionGroup(batchSeenAction)
                             || ActionGroup(me.Action) != ActionGroup(batchMyAction) || Math.Abs(dist - batchDist) > 2.5f;
                if (stale)
                    CancelBatch();
            }
            if (!batchActive)
            {
                if (!CanSearch(w, me, other) || sinceDecide < profile.DecideTicks / 2)
                    return;
                StartBatch(w, me, other);
            }
            if (batchReady)
                return;
            var sim = Scratch(w);
            if (sim == null || !batchActive)
            {
                CancelBatch();
                return;
            }
            float budget = profile.SearchTicks;
            try
            {
                if (rolling)
                    sim.State = paused;
                while (budget > 0 && jobNext < jobCount)
                {
                    ref var job = ref jobs[jobNext];
                    if (!job.Run)
                    {
                        job.Done = true;
                        jobNext++;
                        continue;
                    }
                    if (!rolling)
                        BeginRollout(sim, job);
                    bool finished = RollSteps(sim, job, ref budget);
                    if (finished)
                    {
                        job.Value = ScoreRollout(sim.State, w.Config);
                        if (Trace != null) traceJobs.Append($" [{job.Option}/{job.Intent}{(job.Shift != 0 ? "@" + job.Shift : "")} t{rollT} {sim.State.GetFighter(fighter).Action}/{sim.State.GetFighter(1 - fighter).Action} {job.Value:0.0}]");
                        job.Done = true;
                        rolling = false;
                        stats.Rollouts++;
                        jobNext++;
                    }
                }
                if (rolling)
                    paused = sim.State;
            }
            finally
            {
                TerrainDestruction.Sync(w.State, w.Arena);
            }
            // 모든 행동의 첫 갈래를 봤으면 반쯤 지나서는 고른다(늦게 고를수록 묶음 시작 상태와 멀어진다), 다 봤거나 최대 틱이면 그때.
            int age = newestTick - batchStart;
            if (jobNext >= jobCount || age >= profile.MaxBatchTicks || jobNext >= rank0Count && age >= profile.MaxBatchTicks / 2)
                batchReady = true;
        }

        /// <summary>묶음 무효화에 쓰는 행동 묶음: 이동, 충전, 잡기 자세, 그 밖(박치기·잡기·경직 등).</summary>
        static int ActionGroup(ActionState a) =>
            a <= ActionState.Dash ? 0 : a == ActionState.Charge ? 1 : a == ActionState.GripReady ? 2 : 3;

        void StartBatch(SimWorld w, in FighterState me, in FighterState seenOther)
        {
            var cfg = w.Config;
            var other = seenOther;
            // 본 모습을 반응 지연 × 내다보기만큼 앞으로(지형에 박히지 않을 때만). 충전·자세 중이면 그만큼 오래 누르고 있었다고 본다.
            if (profile.Lead > 0f && other.InMovementState)
            {
                var ahead = other.Position + other.Velocity * (reaction * profile.Lead / SimConfig.TickRate);
                if (!TerrainCollision.OverlapsSolid(ahead, cfg.HalfBody - .05f, w.Arena))
                    other.Position = ahead;
            }
            if (other.Action == ActionState.Charge || other.Action == ActionState.GripReady)
                other.ActionTick += (int)(reaction * Math.Max(profile.Lead, .5f));
            batchReleaseAt = other.Action == ActionState.Charge ? newestTick + Math.Max(0, (int)model.ReleaseTick - other.ActionTick) : int.MaxValue;
            snapshot = w.State;
            snapshot.Rng = new SimRng((seed ^ 0x5BD1E995u) + (uint)newestTick * 0x9E3779B9u);
            if (fighter == 0) snapshot.Fighter1 = other;
            else snapshot.Fighter0 = other;

            var d = other.Position - me.Position;
            float dist = SimMath.Length(d), dy = d.Y;
            batchActive = true;
            batchReady = rolling = false;
            batchStart = newestTick;
            batchDist = dist;
            batchSeenAction = seenOther.Action;
            batchMyAction = me.Action;
            batchArena = w.Arena;
            batchSituation = BotOpponentModel.Situation(dist, dy, BotPosture.Neutral);
            jobCount = jobNext = 0;
            stats.Batches++;
            traceJobs.Clear();

            float reach = GrabReach(cfg);
            bool committed = !other.InMovementState;
            // 할 만한 행동.
            Span<byte> options = stackalloc byte[9];
            int n = 0;
            options[n++] = (byte)BotOption.Space;
            if (dist > reach) options[n++] = (byte)BotOption.Approach;
            options[n++] = (byte)BotOption.Retreat;
            int stages = 0;
            for (int s = 1; s <= profile.MaxStage && stages < 2; s++)
            {
                float far = LungeReach(cfg, s) * 1.12f, near = s == 1 ? 1.2f : LungeReach(cfg, s - 1) * .7f;
                if (dist <= far && dist >= near)
                {
                    options[n++] = (byte)((int)BotOption.Lunge1 + s - 1);
                    stages++;
                }
            }
            if (dist < 9f) options[n++] = (byte)BotOption.Stance;
            if (dist < reach * 2.4f && Math.Abs(dy) < 1.6f) options[n++] = (byte)BotOption.StepGrab;

            // 행동마다(그 행동이 만들 봇 모습의 상황으로) 상대 의도 목록을 정하고 가능성 높은 의도부터 일거리를 늘어놓는다.
            Span<byte> intents = stackalloc byte[4];
            Span<float> weights = stackalloc float[4];
            Span<int> shifts = stackalloc int[4];
            shifts.Clear();
            rank0Count = int.MaxValue;
            for (int rank = 0; rank < 4; rank++)
            {
                if (rank == 1) rank0Count = jobCount;
                for (int i = 0; i < n; i++)
                {
                    var o = (BotOption)options[i];
                    bool moveOption = o == BotOption.Space || o == BotOption.Approach || o == BotOption.Retreat;
                    // 떼는 시점 갈래는 시점이 결과를 가르는 행동(자세·박치기·잡기)만. 걷기는 평균 시점 하나.
                    int k = committed ? Committed(intents, weights, shifts, moveOption ? 1 : profile.Intents, other.Action == ActionState.GripReady) : Intents(o, dist, dy, intents, weights);
                    if (rank >= k || jobCount >= MaxJobs) continue;
                    bool passive = intents[rank] <= (byte)BotIntent.Retreat;
                    jobs[jobCount++] = new Job
                    {
                        Option = o, Intent = intents[rank], Weight = weights[rank], Shift = shifts[rank],
                        Horizon = Math.Min(80, Horizon(o, intents[rank], cfg, other) + Math.Max(0, shifts[rank])),
                        // 움직임 × 움직임은 아무 일도 일어나지 않는다고 본다(돌리지 않음, 값 0).
                        Run = !(moveOption && passive),
                    };
                }
            }
            if (rank0Count == int.MaxValue) rank0Count = jobCount;
        }

        /// <summary>
        /// 하던 일(충전·자세·공중)을 잇는 상대: 같은 의도를 떼는(자세 푸는) 틱만 다르게 몇 갈래 — 배운 평균 .5, 배운 편차만큼 이르게·늦게 각 .25(난이도의 Intents 수까지).
        /// 한 시점만 보면 값이 받아냄/맞음 둘 중 하나로 갈려 실제 시점이 조금만 달라도 반대가 됐다. 한결같은 상대(편차 2.5틱 미만)는 한 갈래만 본다.
        /// </summary>
        int Committed(Span<byte> intents, Span<float> weights, Span<int> shifts, int variants, bool stance)
        {
            float spread = stance ? model.StanceSpread : model.ReleaseSpread;
            int k = spread < 2.5f ? 1 : Math.Max(1, Math.Min(3, variants));
            int step = Math.Min(12, Math.Max(2, (int)(spread * 1.2f + .5f)));
            for (int i = 0; i < k; i++)
            {
                intents[i] = Continue;
                shifts[i] = i == 0 ? 0 : i == 1 ? -step : step;
                weights[i] = k == 1 ? 1f : i == 0 ? (k == 2 ? .6f : .5f) : (k == 2 ? .4f : .25f);
            }
            return k;
        }

        /// <summary>행동 o를 할 때 상대 의도 후보(무게 내림차순, 합 1)와 그 수.</summary>
        int Intents(BotOption o, float dist, float dy, Span<byte> intents, Span<float> weights)
        {
            var p = o == BotOption.Lunge1 || o == BotOption.Lunge2 || o == BotOption.Lunge3 ? BotPosture.Charging
                : o == BotOption.Stance ? BotPosture.Stance : BotPosture.Neutral;
            int s = BotOpponentModel.Situation(dist, dy, p);
            float adapt = profile.Adapt;
            // 표본 창(15틱)마다의 확률을 판단 시간(약 30틱) 안에 할 확률로 늘린다.
            float lunge = Math.Min(.9f, model.P(s, BotIntent.Lunge, adapt) * 2f);
            float stance = Math.Min(.9f, model.P(s, BotIntent.Stance, adapt) * 2f);
            float grab = Math.Min(.9f, model.P(s, BotIntent.Grab, adapt) * 2f);
            float sum = lunge + stance + grab;
            if (sum > .9f)
            {
                lunge *= .9f / sum;
                stance *= .9f / sum;
                grab *= .9f / sum;
                sum = .9f;
            }
            float hold = model.P(s, BotIntent.Hold, adapt), adv = model.P(s, BotIntent.Advance, adapt), ret = model.P(s, BotIntent.Retreat, adapt);
            byte move = adv >= hold && adv >= ret ? (byte)BotIntent.Advance : ret > hold ? (byte)BotIntent.Retreat : (byte)BotIntent.Hold;
            intents[0] = move; weights[0] = 1f - sum;
            intents[1] = (byte)BotIntent.Lunge; weights[1] = lunge;
            intents[2] = (byte)BotIntent.Stance; weights[2] = stance;
            intents[3] = (byte)BotIntent.Grab; weights[3] = grab;
            // 무게 내림차순(넷뿐이라 삽입 정렬).
            for (int i = 1; i < 4; i++)
                for (int j = i; j > 0 && weights[j] > weights[j - 1]; j--)
                {
                    (weights[j], weights[j - 1]) = (weights[j - 1], weights[j]);
                    (intents[j], intents[j - 1]) = (intents[j - 1], intents[j]);
                }
            int k = 1;
            while (k < Math.Min(4, profile.Intents) && weights[k] >= .07f) k++;
            float total = 0f;
            for (int i = 0; i < k; i++) total += weights[i];
            for (int i = 0; i < k; i++) weights[i] = total > 0f ? weights[i] / total : 1f / k;
            return k;
        }

        int Delay => Math.Min(30, Math.Max(6, (int)(model.Response + .5f)));

        int Horizon(BotOption o, byte intent, SimConfig cfg, in FighterState other)
        {
            int mineH;
            switch (o)
            {
                case BotOption.Lunge1: case BotOption.Lunge2: case BotOption.Lunge3:
                    mineH = ChargeTarget(cfg, o - BotOption.Lunge1 + 1) + 26;
                    break;
                case BotOption.Stance:
                    mineH = Math.Min(profile.StanceTicks, 45) + 12;
                    break;
                case BotOption.StepGrab:
                    mineH = 34;
                    break;
                default:
                    mineH = 24;
                    break;
            }
            int theirs;
            if (intent == Continue)
                theirs = other.Action == ActionState.Charge ? Math.Max(0, (int)model.ReleaseTick - other.ActionTick) + 22
                    : other.Action == ActionState.GripReady ? 30 : 20;
            else if (intent == (byte)BotIntent.Lunge)
                theirs = Delay + (int)model.ReleaseTick + 20;
            else if (intent >= (byte)BotIntent.Stance)
                theirs = Delay + 30;
            else
                theirs = 0;
            return Math.Min(80, Math.Max(mineH, theirs));
        }

        void BeginRollout(SimWorld sim, in Job job)
        {
            sim.State = snapshot;
            rolling = true;
            rollT = 0;
            rollKoMe = rollKoOpp = false;
            rollMyH = snapshot.GetFighter(fighter).Health;
            rollOppH = snapshot.GetFighter(1 - fighter).Health;
            var cfg = sim.Config;
            rollBot = NewDrive(job.Option, cfg);
            var other = snapshot.GetFighter(1 - fighter);
            rollOpp = new IntentDrive
            {
                Kind = job.Intent,
                Delay = job.Intent == Continue ? 1000 : Delay,
                Release = Math.Max(cfg.Combat.Grip.Stage1Ticks + 1, Math.Max((int)model.ReleaseTick, other.ActionTick + 1) + job.Shift),
                Hold = Math.Max(8, Math.Max((int)model.StanceHold, other.ActionTick + 1) + job.Shift),
                ContinueX = Math.Abs(other.Velocity.X) > 2f ? Math.Sign(other.Velocity.X) : 0,
            };
        }

        Drive NewDrive(BotOption o, SimConfig cfg)
        {
            var d = new Drive { Option = o, Preferred = 5.5f - 2f * profile.Aggression, Hold = Math.Max(10, profile.StanceTicks / 2 + 10) };
            if (o >= BotOption.Lunge1 && o <= BotOption.Lunge3)
                d.Target = ChargeTarget(cfg, o - BotOption.Lunge1 + 1);
            return d;
        }

        /// <summary>사본을 budget 틱까지 돌린다. 끝났으면(지평·라운드 끝·양쪽 다 하던 일이 끝남) 참.</summary>
        bool RollSteps(SimWorld sim, in Job job, ref float budget)
        {
            var cfg = sim.Config;
            var phase = snapshot.Match.Phase;
            while (budget > 0)
            {
                ref readonly var s = ref sim.State;
                var me = s.GetFighter(fighter);
                var op = s.GetFighter(1 - fighter);
                var lead = op.Position + op.Velocity * (8f * profile.Lead / SimConfig.TickRate);
                byte aim = AimInput.Quantize(new Vector2(lead.X - me.Position.X, lead.Y - me.Position.Y));
                var mineIn = Script(ref rollBot, me, op, cfg, aim, aim);
                var theirsIn = IntentInput(ref rollOpp, op, me, cfg);
                budget -= StepCost(s, sim.Arena, cfg);
                if (fighter == 0) sim.Step(mineIn, theirsIn);
                else sim.Step(theirsIn, mineIn);
                rollT++;
                stats.RolloutTicks++;
                var events = sim.Events;
                bool hit = false;
                for (int i = 0; i < events.Count; i++)
                {
                    if (events[i].Type == SimEventType.KO)
                    {
                        if (events[i].Fighter == fighter) rollKoMe = true;
                        else rollKoOpp = true;
                    }
                    else if (events[i].Type == SimEventType.Hit)
                        hit = true;
                }
                if (rollKoMe || rollKoOpp || sim.State.Match.Phase != phase)
                    return true;
                // 박치기가 맞았으면 피해가 들어갔다(뒤따르는 박힘 피해는 날아가는 쪽 보너스로 셈한다).
                if (hit)
                    return true;
                // 붙잡혔거나 붙잡았으면 결과가 정해졌다(값의 끝 보너스가 배운 던지기 피해로 셈한다).
                var held0 = sim.State.GetFighter(fighter).Action;
                if (held0 == ActionState.Holding || held0 == ActionState.Held)
                    return true;
                if (rollT >= job.Horizon)
                    return true;
                // 둘 다 하던 일을 끝내고 다시 움직이는 상태면 일찍 끝낸다(남은 일이 없다).
                var me2 = sim.State.GetFighter(fighter);
                var op2 = sim.State.GetFighter(1 - fighter);
                bool theirsDone = job.Intent == Continue ? rollT > 20 : rollOpp.Age > rollOpp.Delay + 25 || job.Intent <= (byte)BotIntent.Retreat;
                if (rollBot.Done && theirsDone && me2.InMovementState && op2.InMovementState && rollT >= 12)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 사본 끝 상태의 값(피해 단위): 상대가 잃은 체력 − Risk × 봇이 잃은 체력, 봇이 붙잡고 있으면 + 배운 던지기 피해, 붙잡혔으면 − 배운 던져짐 피해,
        /// 날아가는 쪽 ±0.8, 헛잡은 손이 닿는 거리 ±0.6, 옆 경계 가까이 −(최대 1), KO ±25.
        /// </summary>
        float ScoreRollout(in SimState s, SimConfig cfg)
        {
            var me = s.GetFighter(fighter);
            var op = s.GetFighter(1 - fighter);
            return EndValue(rollOppH - op.Health, rollMyH - me.Health, me, op, cfg, scratch != null ? scratch.Arena : null)
                   + (rollKoOpp ? 25f : 0f) - (rollKoMe ? 25f * profile.Risk : 0f);
        }

        float EndValue(int dealt, int taken, in FighterState me, in FighterState op, SimConfig cfg, ArenaDef arena)
        {
            float v = dealt - profile.Risk * taken + EndBonus(me, op);
            float reach = GrabReach(cfg) * 1.4f;
            float d = SimMath.Length(op.Position - me.Position);
            if (op.GrabLockTicks > 0 && d < reach) v += .6f;
            if (me.GrabLockTicks > 0 && d < reach) v -= .6f;
            if (arena != null)
            {
                float edge = SideLimit(arena) - Math.Abs(me.Position.X);
                if (edge < 2.5f) v -= (2.5f - edge) / 2.5f;
            }
            return v;
        }

        /// <summary>끝 상태 보너스(결과 기억의 실제 결과에도 같은 것을 쓴다).</summary>
        float EndBonus(in FighterState me, in FighterState op)
        {
            float v = 0f;
            if (me.Action == ActionState.Holding) v += memory.ThrowDamage * .9f;
            if (op.Action == ActionState.Holding) v -= profile.Risk * memory.ThrownDamage * .9f;
            if (op.IsLaunched) v += .8f;
            if (me.IsLaunched) v -= .8f * profile.Risk;
            return v;
        }

        // 입력 규칙 ---------------------------------------------------------------

        /// <summary>
        /// 봇 행동의 입력 규칙(사본과 실제가 같이 쓴다). aim은 상대 쪽, lungeAim은 박치기를 뗄 때 쓰는 조준. 움직임은 걷기 방향만 내고,
        /// 실제 실행에서는 길찾기·구덩이 막기를 거친다(Execute). 끝나면 d.Done.
        /// </summary>
        static InputFrame Script(ref Drive d, in FighterState me, in FighterState op, SimConfig cfg, byte aim, byte lungeAim)
        {
            d.Age++;
            var to = op.Position - me.Position;
            float dist = SimMath.Length(to);
            int toward = to.X >= 0f ? 1 : -1;
            var prev = me.PrevButtons;
            switch (d.Option)
            {
                case BotOption.Lunge1:
                case BotOption.Lunge2:
                case BotOption.Lunge3:
                {
                    if (me.Action != ActionState.Charge)
                    {
                        if (!d.Pressed && me.InMovementState && (prev & InputButtons.Charge) == 0)
                        {
                            d.Pressed = true;
                            return new InputFrame(0, 0, InputButtons.Charge, aim);
                        }
                        if (d.Pressed && (d.Released || d.Age > 4) && me.Action != ActionState.Lunge)
                            d.Done = true;
                        return new InputFrame(0, 0, InputButtons.None, aim);
                    }
                    bool hold = me.ActionTick < d.Target;
                    if (!hold) d.Released = true;
                    return new InputFrame(0, 0, hold ? InputButtons.Charge : InputButtons.None, hold ? aim : lungeAim);
                }
                case BotOption.Stance:
                {
                    if (me.Action != ActionState.GripReady)
                    {
                        if (!d.Pressed && me.InMovementState && (prev & InputButtons.Grab) == 0 && me.GrabLockTicks == 0)
                        {
                            d.Pressed = true;
                            return new InputFrame(0, 0, InputButtons.Grab, aim);
                        }
                        if (d.Pressed && d.Age > 3 && me.Action != ActionState.Grab)
                            d.Done = true;
                        return new InputFrame(0, 0, InputButtons.None, aim);
                    }
                    bool lunging = op.Action == ActionState.Lunge || op.Action == ActionState.Charge && op.ActionTick >= cfg.Combat.Grip.Stage1Ticks;
                    bool close = dist < GrabReach(cfg) * .9f && FighterCombat.CanBeGrabbed(op) && op.Action != ActionState.Lunge;
                    bool release = close || d.Age >= d.Hold && !lunging;
                    if (release) d.Released = true;
                    return new InputFrame(0, 0, release ? InputButtons.None : InputButtons.Grab, aim);
                }
                case BotOption.StepGrab:
                {
                    if (d.Pressed)
                    {
                        if (me.Action != ActionState.GripReady && me.Action != ActionState.Grab && d.Age > 2)
                            d.Done = true;
                        return new InputFrame(0, 0, InputButtons.None, aim);
                    }
                    if (me.Action == ActionState.GripReady)
                    {
                        d.Pressed = true;
                        return new InputFrame(0, 0, InputButtons.None, aim);
                    }
                    if (me.InMovementState && dist < GrabReach(cfg) * .85f && Math.Abs(to.Y) < 1.1f && (prev & InputButtons.Grab) == 0 && me.GrabLockTicks == 0)
                    {
                        d.Pressed = true;
                        return new InputFrame(0, 0, InputButtons.Grab, aim);
                    }
                    if (d.Age > 30) d.Done = true;
                    return Walk(me, toward, aim);
                }
                case BotOption.Approach:
                    if (d.Age >= 20) d.Done = true;
                    return Walk(me, toward, aim);
                case BotOption.Retreat:
                    if (d.Age >= 20) d.Done = true;
                    return Walk(me, -toward, aim);
                default:
                {
                    if (d.Age >= 20) d.Done = true;
                    int dir = dist > d.Preferred + .8f ? toward : dist < d.Preferred - .8f ? -toward : 0;
                    return Walk(me, dir, aim);
                }
            }
        }

        /// <summary>사본용 걷기: dir 쪽으로, 그쪽 벽에 붙었으면 위(벽 오르기)·점프.</summary>
        static InputFrame Walk(in FighterState me, int dir, byte aim)
        {
            bool wall = dir != 0 && me.WallSide == dir;
            bool jump = wall && me.Grounded && (me.PrevButtons & InputButtons.Jump) == 0;
            return new InputFrame(dir, wall ? 1 : 0, jump ? InputButtons.Jump : InputButtons.None, aim);
        }

        /// <summary>
        /// 사본의 상대 의도 입력. 충전 중이면 배운 떼는 틱까지 누르고 봇 쪽으로 떼고, 잡기 자세면 배운 유지 틱(자세 의도면 계속)까지 누른다.
        /// 반응 시간(Delay) 전에는 하던 움직임을 잇고, 뒤에는 의도대로: 가만·접근·후퇴 걷기, 박치기(충전 시작), 잡기 자세, 걸어 붙어 한 걸음 잡기.
        /// </summary>
        static InputFrame IntentInput(ref IntentDrive d, in FighterState op, in FighterState me, SimConfig cfg)
        {
            d.Age++;
            var to = me.Position - op.Position;
            byte aim = AimInput.Quantize(new Vector2(to.X, to.Y));
            int toward = to.X >= 0f ? 1 : -1;
            var prev = op.PrevButtons;
            if (op.Action == ActionState.Charge)
                return new InputFrame(0, 0, op.ActionTick < d.Release ? InputButtons.Charge : InputButtons.None, aim);
            if (op.Action == ActionState.GripReady)
            {
                bool keep = d.Kind == (byte)BotIntent.Stance && d.Age >= d.Delay || op.ActionTick < d.Hold;
                if (d.Kind == (byte)BotIntent.Grab && d.Age >= d.Delay) keep = false;
                return new InputFrame(0, 0, keep ? InputButtons.Grab : InputButtons.None, aim);
            }
            if (!op.InMovementState)
                return new InputFrame(0, 0, InputButtons.None, aim);
            if (d.Age < d.Delay)
                return Walk(op, d.ContinueX, aim);
            switch (d.Kind)
            {
                case (byte)BotIntent.Advance:
                    return Walk(op, toward, aim);
                case (byte)BotIntent.Retreat:
                    return Walk(op, -toward, aim);
                case (byte)BotIntent.Lunge:
                    if (!d.Pressed && (prev & InputButtons.Charge) == 0)
                    {
                        d.Pressed = true;
                        return new InputFrame(0, 0, InputButtons.Charge, aim);
                    }
                    return new InputFrame(0, 0, InputButtons.None, aim);
                case (byte)BotIntent.Stance:
                    if (!d.Pressed && (prev & InputButtons.Grab) == 0 && op.GrabLockTicks == 0)
                    {
                        d.Pressed = true;
                        return new InputFrame(0, 0, InputButtons.Grab, aim);
                    }
                    return new InputFrame(0, 0, InputButtons.None, aim);
                case (byte)BotIntent.Grab:
                {
                    float dist = SimMath.Length(to);
                    if (!d.Pressed && dist < GrabReach(cfg) * .85f && Math.Abs(to.Y) < 1.1f && (prev & InputButtons.Grab) == 0 && op.GrabLockTicks == 0)
                    {
                        d.Pressed = true;
                        return new InputFrame(0, 0, InputButtons.Grab, aim);
                    }
                    return d.Pressed ? new InputFrame(0, 0, InputButtons.None, aim) : Walk(op, toward, aim);
                }
                case Continue:
                    return Walk(op, d.ContinueX, aim);
                default:
                    return new InputFrame(0, 0, InputButtons.None, aim);
            }
        }

        ArenaDef costArena;
        float costBase, costPerProp;

        /// <summary>
        /// 사본 한 틱의 비용 단위(결정론적 추정, 1단위 ≈ 실제 월드 20µs). 2026-12-07 맵 14개·약 4.9만 틱을 재서 맞춘 선형 모형:
        /// 3 + 0.09·지형 상자 + 깨어 있는 물체 × (줄 연결 그래프 맵 21, 아니면 11.6) + 날아가는 파편 10.5 + 떨어진 파편 5.5 + 손에 든 파편 20 (µs).
        /// 생각 예산(SearchTicks)은 이 단위로 쓴다: 무거운 맵·장면에서는 같은 예산으로 덜 돌려 프레임 시간을 지킨다(벽시계를 쓰지 않아 같은 시드면 같은 판단).
        /// </summary>
        float StepCost(in SimState s, ArenaDef arena, SimConfig cfg)
        {
            if (arena != costArena)
            {
                costArena = arena;
                costBase = .15f + arena.BoxCount * .0045f;
                costPerProp = arena.HasPropGraph ? 1.05f : .58f;
            }
            int sleepAt = cfg.Combat.Props.SleepTicks;
            float cost = costBase;
            for (int k = 0; k < s.Props.Count; k++)
                if (PropState.At(s.Props, k).SleepTicks < sleepAt) cost += costPerProp;
            if (s.Terrain.Enabled)
                for (int f = 0; f < TerrainState.FragmentCapacity; f++)
                {
                    int mode = s.Terrain.GetFragment(f).Mode;
                    if (mode == FragmentMode.None) continue;
                    cost += mode == FragmentMode.Loose ? .28f : mode == FragmentMode.Flying || mode == FragmentMode.Shot ? .53f : 1f;
                }
            return cost;
        }

        /// <summary>앞 수 읽기용 사본(같은 설정·같은 맵 배열). 월드나 설정이 바뀌면 새로 만든다(그때 진행 중인 묶음은 버린다).</summary>
        SimWorld Scratch(SimWorld w)
        {
            if (scratch != null && scratchSource == w && scratchConfig == w.Config)
                return scratch;
            CancelBatch();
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
    }
}
