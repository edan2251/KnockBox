using System;
using Knockbox.Simulation;
using UnityEngine;

namespace Knockbox.Game
{
    /// <summary>
    /// 연습 봇 판단·실행(2026-12-07 재작성). 판단: 탐색 묶음이 다 되면 행동마다 상대 의도 확률로 가중한 사본 값 + 압박·위치 가산 + 결과 기억의 고침을 내고
    /// 난이도 온도로 흔들어(같은 시드면 같은 흔들림) 고른다. 묶음을 쓸 수 없는 상황(멀다, 위아래로 막힘, 파편을 듦)은 길찾기·줍기 규칙으로 고른다.
    /// 실행: 고른 행동을 사본과 같은 입력 규칙으로 풀되 걷기는 길찾기 격자·구덩이 막기·벽 오르기를 거친다. 던지기·파편·피하기·벽 뚫기는 이전 봇의 규칙을 그대로 쓴다.
    /// </summary>
    public sealed partial class PracticeBot
    {
        /// <summary>주우러 갈 파편의 최대 거리(길찾기를 하는 난이도는 돌아서라도 멀리 간다).</summary>
        const float FetchRange = 8f, FetchRangeNavigate = 14f;
        /// <summary>파편을 든 동안 지키는 던지기 거리(칸): 가까우면 물러나며 들고 가서 던진다.</summary>
        const float ShootNear = 6f, ShootFar = 10f;
        /// <summary>조준 후보(곧장 겨눈 칸에서 몇 칸 위·아래). 떨어지는 만큼 위쪽을 먼저 본다.</summary>
        static readonly int[] ShotOffsets = { 0, 1, 2, -1, 3, 4, -2 };
        /// <summary>던지기 앞 수 읽기로 한 방향을 돌려 보는 최대 틱.</summary>
        const int LookTicks = 50;
        /// <summary>던진 상대가 박힐 수 있다고 보는 최대 거리.</summary>
        const float ThrowReach = 18f;
        const float ThrowStep = .4f;

        InputButtons prevButtons;
        int jumpHold, stuck, lastMoveX;
        /// <summary>돌아가는 길로 정한 기둥의 x(격자가 길을 못 찾을 때 쓰는 이전 방식). 없으면 NaN.</summary>
        float detourX = float.NaN;
        int detourTicks;
        // 길찾기 격자 경유 칸(같은 시작·목표 칸이면 몇 틱 동안 다시 찾지 않는다).
        int navStart = -1, navGoal = -1, navAge;
        bool navHas;
        Vec2 navWaypoint;
        // 길이 줄지 않음 감지: 남은 경로 비용의 최소가 오래 그대로면 그동안 해 본 첫 간선을 잠시 금지하고 다시 찾는다(되지 않는 점프를 되풀이하지 않게).
        float navCost, navBest = float.MaxValue;
        int navStall, triedCount;
        readonly int[] tried = new int[8];
        const int NavStallTicks = 120, NavBanTicks = 900;
        // 던지기
        int throwWait = -1;
        Vec2 throwDir;
        bool throwPressed;
        readonly Vec2[] throwCandidates = new Vec2[8];
        readonly float[] candidateScores = new float[8];
        int candidateCount, candidateNext;
        float candidateBest;
        // 파편
        int fetchSlot = -1, shotWait = -1, shotPressedAt = -1;
        int shotNext, carryTicks;
        float shotBest;
        byte shotAim;
        readonly int[] shotSeenAt = new int[TerrainState.FragmentCapacity];
        /// <summary>줍기 시간이 다 되도록 잡지 못한 파편 자리: 이 틱까지 다시 고르지 않는다(2026-12-09 QA 반영).</summary>
        readonly int[] fetchBanUntil = new int[TerrainState.FragmentCapacity];
        const int FetchBanTicks = 180;
        int shotAnswered;
        int dodgeX;
        int carrySeenAt = -1;
        // 벽 뚫기
        int progressTick, noProgress;
        float progressX;
        // 지금 실행 중인 행동의 입력 규칙(탐색 사본과 같은 규칙).
        Drive drive;
        // 조합 동작 간선 실행: 출발 칸에서 확인한 뒤 끝날(내려설) 때까지 그 동작의 입력을 낸다.
        bool skillActive;
        byte skillProg = BotMoveSkills.None;
        BotMoveSkills.Run skillRun;
        int skillWait, skillFrom = -1, skillTo = -1;
        FighterState skillFar;
        readonly SimEventBuffer skillEvents = new SimEventBuffer(64);
        /// <summary>출발 칸에서 확인이 되지 않으면 이만큼 기다린 뒤 그 간선을 금지한다.</summary>
        const int SkillWaitTicks = 40;

        void ResetAct()
        {
            prevButtons = InputButtons.None;
            jumpHold = stuck = lastMoveX = 0;
            detourX = float.NaN;
            navStart = navGoal = -1;
            navHas = false;
            navBest = float.MaxValue;
            navStall = triedCount = 0;
            nav.ClearBans();
            throwWait = -1;
            throwPressed = false;
            candidateCount = candidateNext = 0;
            ResetFragments();
            progressTick = noProgress = 0;
            skillActive = false;
            skillProg = BotMoveSkills.None;
            skillWait = 0;
            skillFrom = skillTo = -1;
        }

        void ResetFragments()
        {
            fetchSlot = shotWait = shotPressedAt = -1;
            shotNext = carryTicks = 0;
            shotBest = 0f;
            shotAim = 0;
            for (int i = 0; i < shotSeenAt.Length; i++) shotSeenAt[i] = -1;
            for (int i = 0; i < fetchBanUntil.Length; i++) fetchBanUntil[i] = int.MinValue;
            shotAnswered = 0;
            dodgeX = 0;
            carrySeenAt = -1;
        }

        /// <summary>상대가 파편을 든 것을 반응 지연만큼 전부터 봤다(겨누는 상대).</summary>
        bool TheyAim => carrySeenAt >= 0 && newestTick - carrySeenAt >= reaction;

        // 판단 ------------------------------------------------------------------

        InputFrame Decide(SimWorld w, in FighterState me)
        {
            planAge++;
            sinceDecide++;
            var other = Seen(reaction);
            var target = Predict(other, 0);
            var delta = new Vector2(target.X - me.Position.X, target.Y - me.Position.Y);

            if (!Controllable(me) || me.HitstopTicks > 0 && me.Action != ActionState.Holding)
            {
                if (skillActive)
                    AbortSkill();
                if (!Controllable(me))
                    EndPlan();
                jumpHold = 0;
                return Out(new InputFrame(0, 0, InputButtons.None, Aim(delta, 0)));
            }
            if (me.Action == ActionState.Holding)
                return Out(Throw(w, me));
            throwWait = -1;
            WatchShots(w, me);
            int carried = CarriedFragment(w.State, fighter);
            if (carried >= 0)
                return Out(Shoot(w, me, other, delta, carried));
            shotWait = shotPressedAt = -1;
            shotNext = carryTicks = 0;
            shotBest = 0f;
            shotAim = 0;
            TrackProgress(me, delta);

            if (other.Action != lastSeenAction)
            {
                if (other.Action != ActionState.Lunge)
                    lungeAnswered = false;
                lastSeenAction = other.Action;
            }
            // 반사: 충전을 못 보고 날아오는 박치기(짧은 충전)를 봤다 — 받아낼지 한 번 정한다.
            if (other.Action == ActionState.Lunge && !lungeAnswered && me.InMovementState && plan != Plan.Stance)
            {
                lungeAnswered = true;
                if (Incoming(me, other, out _) && rng.NextFloat01() < profile.Catch)
                {
                    drive = NewDrive(BotOption.Stance, w.Config);
                    drive.Hold = 16;
                    StartPlan(Plan.Stance, 16);
                }
            }
            // 반사: 날아오는 상대 파편(처음 본 뒤 반응 지연이 지남).
            if (me.InMovementState && plan != Plan.Dodge && plan != Plan.Charge && ThreatShot(w, me, out int shot, out var shotAt, out var shotVelocity))
            {
                shotAnswered |= 1 << shot;
                if (rng.NextFloat01() < profile.Dodge)
                    StartDodge(me, shotAt, shotVelocity);
            }
            if (TheyAim && me.Grounded && me.InMovementState && jumpHold == 0 && (prevButtons & InputButtons.Jump) == 0
                && (plan == Plan.Approach || plan == Plan.Space || plan == Plan.Retreat) && rng.NextFloat01() < profile.Dodge * .04f)
            {
                jumpHold = 10;
                stats.Dodges++;
            }
            // 조합 동작 실행 중: 반사로 다른 행동(자세·피하기 등)을 시작했거나 몸이 끊겼으면 그만두고, 아니면 동작이 끝날 때까지 그 입력을 낸다.
            if (skillActive)
            {
                var skillInput = StepSkill(w, me);
                if (skillActive)
                    return Out(skillInput);
            }
            // 길이 막혀 한동안 나아가지 못했고 앞이 경기장 끝이 아닌 벽이면 3단 박치기로 뚫는다.
            // 앞을 막은 것이 상자(움직이는 구조물)면 난이도와 상관없이 낼 수 있는 가장 센 박치기로 밀어낸다(상자 요새에 갇히지 않게).
            // (상자에 끼어 선 몸은 바닥에 있어도 공중 상태일 수 있어, 상자는 세로로 거의 멈췄는지로 본다.)
            if (noProgress > 0 && me.InMovementState && (plan == Plan.Approach || plan == Plan.Space))
            {
                int dir = Math.Sign(delta.x);
                if (me.Grounded && profile.BreakWalls && profile.MaxStage >= 3 && WallAhead(w, me, dir))
                {
                    noProgress = 0;
                    StartCharge(w.Config, 3);
                    stats.Breaches++;
                }
                else if ((me.Grounded || SimMath.Abs(me.Velocity.Y) < .1f) && CrateAhead(w, me, dir))
                {
                    noProgress = 0;
                    StartCharge(w.Config, Math.Min(3, profile.MaxStage));
                    stats.Breaches++;
                }
            }

            if (plan == Plan.Charge || plan == Plan.Stance || plan == Plan.Grab || plan == Plan.Fetch || plan == Plan.Dodge)
            {
                if (!PlanFinished(me))
                    return Out(Execute(w, me, other, delta));
                // 줍기 시간(150틱)이 다 되도록 잡기를 시작하지 못했고 파편이 그대로면, 그 파편은 몇 초 동안 다시 고르지 않는다.
                if (plan == Plan.Fetch && !planStarted && !planReleased && fetchSlot >= 0 && LooseAt(w, fetchSlot, out _))
                    fetchBanUntil[fetchSlot] = newestTick + FetchBanTicks;
                EndPlan();
            }
            if (!me.InMovementState)
                return Out(new InputFrame(0, 0, InputButtons.None, Aim(delta, 0)));
            // 묶음이 본 상대 충전의 떼는 틱이 이미 지났으면(아직 보지 못했을 뿐 박치기가 나갔을 것) 그 묶음은 낡았다: 버리고 새로 본다.
            // (시작할 때 이미 뗄 때였으면 사본이 곧바로 떼므로 낡지 않았다 — 되풀이해 버리지 않게.)
            if (batchActive && batchReleaseAt != int.MaxValue && batchReleaseAt > batchStart + 2 && newestTick - batchReleaseAt > 2)
                CancelBatch();
            if (batchReady && sinceDecide >= profile.DecideTicks)
                ChooseFromBatch(w, me, other, delta);
            else if (planTicks <= 0 && (!batchActive || newestTick - batchStart > profile.MaxBatchTicks + 6))
                ChooseFallback(w, me, other, delta);
            planTicks--;
            return Out(Execute(w, me, other, delta));
        }

        InputFrame Out(InputFrame f)
        {
            prevButtons = f.Buttons;
            return f;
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

        void NewThought()
        {
            reaction = profile.ReactionTicks + rng.Range(0, profile.ReactionJitter + 1);
            aimError = profile.AimError > 0 ? rng.Range(-profile.AimError, profile.AimError + 1) : 0;
            sinceDecide = 0;
        }

        /// <summary>
        /// 묶음으로 고르기: 행동 o의 값 = Σ(의도 무게 × 사본 값) / 본 무게 + 가산(압박·물러남의 소극성·기술 실행 위험) + Memory × 결과 기억 고침,
        /// 그리고 줍기(배운 명중률 × 명중 피해 − 걸어갈 거리). 온도로 흔든 뒤(검벨 잡음, 봇 무작위 흐름) 가장 높은 것.
        /// </summary>
        void ChooseFromBatch(SimWorld w, in FighterState me, in FighterState other, Vector2 delta)
        {
            var cfg = w.Config;
            NewThought();
            int batchStartForTrace = batchStart, jobsDone = jobNext, jobsAll = jobCount;
            traceText.Clear();
            Span<float> sum = stackalloc float[BotOutcomeMemory.Options];
            Span<float> seenW = stackalloc float[BotOutcomeMemory.Options];
            Span<float> allW = stackalloc float[BotOutcomeMemory.Options];
            Span<int> horizon = stackalloc int[BotOutcomeMemory.Options];
            Span<float> prior = stackalloc float[BotOutcomeMemory.Options];
            Prior(w, me, other, delta, prior);
            for (int i = 0; i < jobCount; i++)
            {
                ref readonly var j = ref jobs[i];
                int o = (int)j.Option;
                allW[o] += j.Weight;
                horizon[o] = Math.Max(horizon[o], j.Horizon);
                if (j.Done || !j.Run)
                {
                    sum[o] += j.Run ? j.Weight * j.Value : 0f;
                    seenW[o] += j.Weight;
                }
            }
            float dist = delta.magnitude;
            float preferred = 5.5f - 2f * profile.Aggression;
            float best = float.MinValue, bestPlain = float.MinValue;
            int pick = -1, pickPlain = -1;
            float pickPredicted = 0f;
            for (int o = 0; o < BotOutcomeMemory.Options; o++)
            {
                if (allW[o] <= 0f) continue;
                bool move = o <= (int)BotOption.Retreat;
                if (!move && seenW[o] < allW[o] * .5f) continue;
                float ev = seenW[o] > 0f && UseSearch ? sum[o] / seenW[o] : 0f;
                float v = ev + profile.PriorWeight * prior[o] + Heuristic((BotOption)o, dist, preferred, me, w.Arena);
                int s = OptionSituation((BotOption)o, dist, delta.y);
                float corrected = v + profile.Memory * memory.Correction((BotOption)o, s);
                float noise = Gumbel() * profile.Temperature;
                if (Trace != null) traceText.Append($" {(BotOption)o}={ev:0.0}{(v - ev >= 0 ? "+" : "")}{v - ev:0.0}m{corrected - v:0.0}({seenW[o]:0.00}/{allW[o]:0.00})");
                if (v + noise > bestPlain) { bestPlain = v + noise; pickPlain = o; }
                if (corrected + noise > best) { best = corrected + noise; pick = o; pickPredicted = ev; }
            }
            // 줍기: 배운 명중률 × 명중 피해(난이도 비율) − 거리 비용. 상대가 멀면 조금 더.
            float fetchRange = profile.Navigate ? FetchRangeNavigate : FetchRange;
            if (profile.Fragments > 0f && FindLoose(w, me, other, fetchRange, out int candidate, out float fetchDistance))
            {
                float fetch = profile.Fragments * (memory.ShotHit * memory.ShotDamage * 1.3f - fetchDistance * .12f) + (dist > 7f ? .6f : 0f)
                              + profile.Memory * memory.Correction(BotOption.Fetch, OptionSituation(BotOption.Fetch, dist, delta.y));
                if (fetch + Gumbel() * profile.Temperature > best)
                {
                    fetchSlot = candidate;
                    StartPlan(Plan.Fetch, 150);
                    stats.Fetches++;
                    CancelBatch();
                    return;
                }
            }
            CancelBatch();
            if (pick < 0)
            {
                ChooseFallback(w, me, other, delta);
                return;
            }
            stats.Decisions++;
            if (pick != pickPlain) stats.MemoryFlips++;
            if (Trace != null)
            {
                Trace($"t{newestTick} d{dist:0.0} seen {other.Action} me {me.Action} jobs {jobsDone}/{jobsAll} age {newestTick - batchStartForTrace} ->{(BotOption)pick} |{traceText}\n      {traceJobs}");
                traceText.Clear();
                traceJobs.Clear();
            }
            var option = (BotOption)pick;
            Begin(option, cfg);
            BeginOutcome(option, OptionSituation(option, dist, delta.y), pickPredicted, Math.Max(horizon[pick], 20), w, me);
        }

        /// <summary>판단 기록(조정·검사용). 넣으면 묶음으로 고를 때마다 행동별 값(사본 값+가산, 기억 고침, 본 무게/전체 무게)을 한 줄로 낸다.</summary>
        public Action<string> Trace;
        readonly System.Text.StringBuilder traceText = new System.Text.StringBuilder(), traceJobs = new System.Text.StringBuilder();

        /// <summary>사본이 보지 않는 가산: 멀면 다가가는 압박, 물러남의 소극성, 기술 실행 위험, 옆 경계 쪽으로 물러남.</summary>
        float Heuristic(BotOption o, float dist, float preferred, in FighterState me, ArenaDef arena)
        {
            if (o != BotOption.Retreat)
                return 0f;
            float edge = SideLimit(arena) - Math.Abs(me.Position.X);
            return edge < 4f ? -(4f - edge) * .4f : 0f;
        }

        /// <summary>
        /// 상황 판단 점수(사전 선호, 0~1.3 남짓): 이전 봇의 검증된 규칙(2026-12-07 기준선에서 Kiter·박치기 상대에 강했다)을 행동별 점수로 옮기고,
        /// 그 습관 계수(박치기·자세·받아내기 습관)는 상대 모델의 의도 비율에서 읽는다. 사본 값(짧은 지평이라 아무 일 없음 = 0으로 낙관적)과
        /// 결과 기억이 이 위에서 고친다: 사본이 받아냄·명중을 뚜렷이 보면 그쪽으로 바뀐다.
        /// </summary>
        void Prior(SimWorld w, in FighterState me, in FighterState other, Vector2 delta, Span<float> prior)
        {
            var cfg = w.Config;
            prior.Clear();
            float dist = delta.magnitude;
            bool charging = other.Action == ActionState.Charge;
            int theirStage = FighterCombat.LungeStage(other, cfg);
            bool stance = other.Action == ActionState.GripReady;
            bool stanceFacing = stance && Vec2.Dot(other.AttackDir, me.Position - other.Position) > 0f;
            bool launched = other.IsLaunched;
            ref readonly var grab = ref cfg.Combat.Grab;
            bool whiff = other.GrabLockTicks > 0 || other.Action == ActionState.Grab && other.ActionTick >= grab.StartupTicks + grab.ActiveTicks;
            bool grabbable = FighterCombat.CanBeGrabbed(other);
            float grabRange = GrabReach(cfg);
            bool walled = Walled(w.Arena, me, delta);
            bool aiming = TheyAim;
            // 습관(0~1): 공격 의도 가운데 박치기·자세 몫, 봇 충전에 자세로 받는 몫. 표본이 적으면 약하게.
            float conf = Math.Min(1f, model.Samples / 30f) * profile.Adapt;
            float l = model.Rate(BotIntent.Lunge), st = model.Rate(BotIntent.Stance), g = model.Rate(BotIntent.Grab);
            float attacks = l + st + g + 1e-3f;
            float lunger = conf * Mathf.Clamp01((l / attacks - 1f / 3f) * 1.5f);
            float stancer = conf * Mathf.Clamp01((st / attacks - 1f / 3f) * 1.5f);
            float cl = model.Rate(BotPosture.Charging, BotIntent.Lunge), cs = model.Rate(BotPosture.Charging, BotIntent.Stance), cg = model.Rate(BotPosture.Charging, BotIntent.Grab);
            float catcher = conf * Mathf.Clamp01((cs / (cl + cs + cg + 1e-3f) - .3f) / .5f);

            float space = .15f + (1f - profile.Aggression) * .2f;
            float approach = profile.Aggression * Mathf.Clamp01((dist - grabRange) / 4f) + (launched ? .25f : 0f) + (dist > 9f ? .4f : 0f) + (walled ? .6f : 0f);
            float retreat = 0f, stanceScore = 0f, grabScore = 0f;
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
            else if (!aiming && dist > 2f && dist < Math.Max(6f, LungeReach(cfg, 2) + 1.5f))
                stanceScore += profile.Catch * .15f + lunger * .6f;
            // 잡기 자세로 기다리는 상대가 자세를 잡고 있으면 그 손이 닿는 거리에서 물러나 자세가 풀리기를 기다린다.
            if (stancer > 0f && stance && dist > grabRange && dist < grabRange * 1.8f)
                retreat += stancer * .5f;
            if (grabbable && dist < grabRange * 1.15f && Mathf.Abs(delta.y) < 1.1f)
            {
                grabScore = profile.Punish * (stance || charging || whiff ? 1.3f : .55f * (1f + stancer));
                // 서로 잡으면 잡기 풀기라 손해다.
                if (other.Action == ActionState.Grab && !whiff)
                    grabScore *= .2f;
            }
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
                // 충전 중인 상대에게 충전으로 맞서면 먼저 떼는 쪽이 이긴다(이미 모은 상대가 유리).
                if (charging)
                    score *= theirStage >= 1 ? .15f : .35f;
                prior[(int)BotOption.Lunge1 + s - 1] = walled ? 0f : score;
            }
            prior[(int)BotOption.Space] = space;
            prior[(int)BotOption.Approach] = approach;
            prior[(int)BotOption.Retreat] = retreat;
            prior[(int)BotOption.Stance] = walled ? 0f : stanceScore;
            prior[(int)BotOption.StepGrab] = grabScore;
        }

        static int OptionSituation(BotOption o, float dist, float dy)
        {
            var p = o == BotOption.Lunge1 || o == BotOption.Lunge2 || o == BotOption.Lunge3 ? BotPosture.Charging
                : o == BotOption.Stance ? BotPosture.Stance : BotPosture.Neutral;
            return BotOpponentModel.Situation(dist, dy, p);
        }

        /// <summary>표준 검벨 잡음(봇 무작위 흐름).</summary>
        float Gumbel()
        {
            float u = Mathf.Clamp(rng.NextFloat01(), 1e-6f, 1f - 1e-6f);
            return -Mathf.Log(-Mathf.Log(u));
        }

        void Begin(BotOption option, SimConfig cfg)
        {
            drive = NewDrive(option, cfg);
            switch (option)
            {
                case BotOption.Lunge1:
                case BotOption.Lunge2:
                case BotOption.Lunge3:
                    StartCharge(cfg, option - BotOption.Lunge1 + 1);
                    break;
                case BotOption.Stance:
                    drive.Hold = rng.Range(profile.StanceTicks / 2, profile.StanceTicks + 1);
                    StartPlan(Plan.Stance, drive.Hold + 4);
                    break;
                case BotOption.StepGrab:
                    StartPlan(Plan.Grab, 34);
                    break;
                case BotOption.Approach:
                    StartPlan(Plan.Approach, profile.DecideTicks + 6);
                    break;
                case BotOption.Retreat:
                    StartPlan(Plan.Retreat, profile.DecideTicks + 6);
                    break;
                default:
                    StartPlan(Plan.Space, profile.DecideTicks + 6);
                    break;
            }
        }

        void StartCharge(SimConfig cfg, int s)
        {
            stage = s;
            chargeTarget = ChargeTarget(cfg, s);
            drive = NewDrive((BotOption)((int)BotOption.Lunge1 + s - 1), cfg);
            StartPlan(Plan.Charge, cfg.Combat.Grip.AutoReleaseTicks);
        }

        /// <summary>묶음을 쓸 수 없을 때(멀다·위아래로 막힘·첫 묶음 전): 줍기가 낫거나, 멀거나 막혔으면 길찾기로 다가가고, 아니면 거리 두기.</summary>
        void ChooseFallback(SimWorld w, in FighterState me, in FighterState other, Vector2 delta)
        {
            NewThought();
            float dist = delta.magnitude;
            bool walled = Walled(w.Arena, me, delta);
            float fetchRange = profile.Navigate ? FetchRangeNavigate : FetchRange;
            if (profile.Fragments > 0f && Moving(other) && FindLoose(w, me, other, fetchRange, out int candidate, out float fetchDistance))
            {
                float fetch = profile.Fragments * (memory.ShotHit * memory.ShotDamage * 1.3f - fetchDistance * .12f) + (walled || dist > 7f ? .8f : 0f);
                if (fetch + Gumbel() * profile.Temperature * .5f > .5f)
                {
                    fetchSlot = candidate;
                    StartPlan(Plan.Fetch, 150);
                    stats.Fetches++;
                    return;
                }
            }
            if (!Moving(other) || other.Action == ActionState.KO)
                StartPlan(Plan.Space, profile.DecideTicks + 4);
            else if (walled || dist > 6.5f)
                StartPlan(Plan.Approach, profile.DecideTicks + 4);
            else
                StartPlan(Plan.Space, profile.DecideTicks + 4);
            drive = NewDrive(plan == Plan.Approach ? BotOption.Approach : BotOption.Space, w.Config);
        }

        void StartPlan(Plan next, int ticks)
        {
            plan = next;
            planTicks = ticks;
            planAge = 0;
            planStarted = planReleased = switchChecked = abortChecked = raceChecked = false;
            detourX = float.NaN;
        }

        void EndPlan()
        {
            plan = Plan.Space;
            planTicks = 0;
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
                    return planReleased ? me.Action != ActionState.GripReady : planStarted ? planAge > 8 && me.Action != ActionState.GripReady : planTicks <= 0;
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
                        if (planStarted || !me.InMovementState || (prevButtons & InputButtons.Charge) != 0)
                            return new InputFrame(0, 0, InputButtons.None, Aim(delta, aimError));
                        planStarted = true;
                        return new InputFrame(0, 0, InputButtons.Charge, Aim(delta, aimError));
                    }
                    planStarted = true;
                    // 반사: 충전 중 상대가 나를 향해 잡기 자세를 잡은 것을 봤다 — 박치기를 내주지 않고 잡기(닿으면)·잡기 자세로 바꾼다(한 번만 정한다).
                    if (!abortChecked && other.Action == ActionState.GripReady && me.GrabLockTicks == 0 && (prevButtons & InputButtons.Grab) == 0
                        && Vec2.Dot(other.AttackDir, me.Position - other.Position) > 0f)
                    {
                        abortChecked = true;
                        if (rng.NextFloat01() < profile.Switch)
                        {
                            stats.Switches++;
                            if (delta.magnitude < GrabReach(cfg) * 1.1f)
                            {
                                drive = NewDrive(BotOption.StepGrab, cfg);
                                StartPlan(Plan.Grab, 4);
                            }
                            else
                            {
                                drive = NewDrive(BotOption.Stance, cfg);
                                drive.Hold = rng.Range(profile.StanceTicks / 2, profile.StanceTicks + 1);
                                StartPlan(Plan.Stance, drive.Hold + 4);
                            }
                            planStarted = true;
                            return new InputFrame(0, 0, InputButtons.Charge | InputButtons.Grab, Aim(delta, aimError));
                        }
                    }
                    // 반사: 충전 중 상대가 걸어서 바로 앞에 붙으면 잡기 자세로 바꿔 잡는다(한 번만 정한다).
                    float dist = delta.magnitude;
                    if (!switchChecked && dist < GrabReach(cfg) * .85f && other.Action != ActionState.Lunge && me.GrabLockTicks == 0
                        && (prevButtons & InputButtons.Grab) == 0)
                    {
                        switchChecked = true;
                        if (rng.NextFloat01() < profile.Switch)
                        {
                            stats.Switches++;
                            drive = NewDrive(BotOption.StepGrab, cfg);
                            StartPlan(Plan.Grab, 4);
                            planStarted = true;
                            return new InputFrame(0, 0, InputButtons.Charge | InputButtons.Grab, Aim(delta, aimError));
                        }
                    }
                    // 반사: 맞충전 — 상대도 충전 중이면 먼저 떼는 쪽이 이긴다. 본 상대 충전(반응 지연만큼 지난 것)과 배운 떼는 틱으로
                    // 상대가 내 목표보다 먼저 뗄 것 같으면, 지금 단계로 닿으면 바로 떼고 아니면 잡기 자세로 바꿔 받는다(한 번만 정한다).
                    if (!raceChecked && other.Action == ActionState.Charge && me.Action == ActionState.Charge)
                    {
                        raceChecked = true;
                        int theirLeft = Math.Max(0, (int)model.ReleaseTick - (other.ActionTick + reaction));
                        int myLeft = chargeTarget - me.ActionTick;
                        int myStage = FighterCombat.LungeStage(me, cfg);
                        if (myLeft > theirLeft && rng.NextFloat01() < profile.Switch)
                        {
                            stats.Races++;
                            if (myStage >= 1 && dist <= LungeReach(cfg, myStage) * 1.05f)
                                chargeTarget = me.ActionTick;
                            else if (me.GrabLockTicks == 0 && (prevButtons & InputButtons.Grab) == 0)
                            {
                                drive = NewDrive(BotOption.Stance, cfg);
                                drive.Hold = rng.Range(profile.StanceTicks / 2, profile.StanceTicks + 1);
                                StartPlan(Plan.Stance, drive.Hold + 4);
                                planStarted = true;
                                return new InputFrame(0, 0, InputButtons.Charge | InputButtons.Grab, Aim(delta, aimError));
                            }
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
                    bool close = delta.magnitude < GrabReach(cfg) * .9f && FighterCombat.CanBeGrabbed(other) && other.Action != ActionState.Lunge;
                    bool release = close || planTicks <= 0 && !lunging;
                    return new InputFrame(0, 0, release ? InputButtons.None : InputButtons.Grab, aim);
                }
                case Plan.Grab:
                {
                    planTicks--;
                    // 한 걸음 잡기: 손이 닿을 때까지 걸어 붙고, 좌클릭을 한 틱 누르고(자세) 다음 틱에 뗀다(조준 쪽으로 들어가 잡음).
                    var lead = Predict(other, 4);
                    var toLead = new Vector2(lead.X - me.Position.X, lead.Y - me.Position.Y);
                    byte aim = Aim(toLead, aimError / 2);
                    if (me.Action == ActionState.GripReady)
                    {
                        planReleased = true;
                        return new InputFrame(0, 0, InputButtons.None, aim);
                    }
                    if (me.Action == ActionState.Charge)
                        return new InputFrame(0, 0, InputButtons.None, aim);
                    if (planStarted)
                        return new InputFrame(0, 0, InputButtons.None, aim);
                    if (me.InMovementState && toLead.magnitude < GrabReach(cfg) * .9f && Mathf.Abs(toLead.y) < 1.1f
                        && (prevButtons & InputButtons.Grab) == 0 && me.GrabLockTicks == 0)
                    {
                        planStarted = true;
                        planAge = 0;
                        return new InputFrame(0, 0, InputButtons.Grab, aim);
                    }
                    var walk = Move(w, me, delta, Math.Sign(delta.x), 0f);
                    return new InputFrame(walk.MoveX, walk.MoveY, walk.Buttons, aim);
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
                    var route = Steer(w, me, at, to, out _);
                    var walk = Move(w, me, to, Mathf.Abs(route.x) < .3f ? 0 : Math.Sign(route.x), route.y);
                    return new InputFrame(walk.MoveX, walk.MoveY, walk.Buttons, aim);
                }
                case Plan.Dodge:
                {
                    planTicks--;
                    return Move(w, me, delta, dodgeX, 0f);
                }
                case Plan.Approach:
                {
                    var route = Steer(w, me, new Vec2(me.Position.X + delta.x, me.Position.Y + delta.y), delta, out bool detour);
                    return Move(w, me, delta, detour ? (Mathf.Abs(route.x) < .3f ? 0 : Math.Sign(route.x)) : Math.Sign(delta.x), route.y);
                }
                case Plan.Retreat:
                {
                    int away = delta.x > 0f ? -1 : 1;
                    if (me.WallSide == away || NearSide(w.Arena, me, away))
                        planTicks = Math.Min(planTicks, 0);
                    return Move(w, me, delta, me.WallSide == away || NearSide(w.Arena, me, away) ? 0 : away, 0f);
                }
                default:
                {
                    float preferred = 5.5f - 2f * profile.Aggression;
                    float dist = delta.magnitude;
                    var route = Steer(w, me, new Vec2(me.Position.X + delta.x, me.Position.Y + delta.y), delta, out bool detour);
                    if (detour)
                        return Move(w, me, delta, Mathf.Abs(route.x) < .3f ? 0 : Math.Sign(route.x), route.y);
                    int dir = dist > preferred + .8f ? Math.Sign(delta.x) : dist < preferred - .8f ? -Math.Sign(delta.x) : 0;
                    if (dir != 0 && (me.WallSide == dir || NearSide(w.Arena, me, dir)) && dist < preferred)
                        dir = 0;
                    return Move(w, me, delta, dir, dist > preferred + 3f ? delta.y : 0f);
                }
            }
        }

        /// <summary>
        /// 목표로 가는 걷기 방향(가로)과 오를 높이(세로). 높이 차가 작고 가는 길이 트였으면 곧장, 아니면 길찾기 격자의 다음 경유 칸,
        /// 격자가 아직 없거나 길이 없으면 이전 방식(위아래로 막혔을 때 가장 가까운 트인 기둥)으로 간다. detour: 곧장 가지 않는다.
        /// </summary>
        void NoteTried(int from, int to)
        {
            for (int i = 0; i < triedCount; i += 2)
                if (tried[i] == from && tried[i + 1] == to)
                    return;
            if (triedCount >= tried.Length)
                return;
            tried[triedCount++] = from;
            tried[triedCount++] = to;
        }

        /// <summary>남은 경로 비용이 NavStallTicks 동안 줄지 않았으면 그동안 해 본 첫 간선을 금지하고 참(다시 찾는다).</summary>
        bool TrackNavProgress()
        {
            if (navCost < navBest - .5f)
            {
                navBest = navCost;
                navStall = 0;
                triedCount = 0;
                NoteTried(nav.LastStart, nav.LastNext);
                return false;
            }
            if (++navStall < NavStallTicks)
                return false;
            for (int i = 0; i < triedCount; i += 2)
                nav.Ban(tried[i], tried[i + 1], newestTick + NavBanTicks);
            stats.NavBans++;
            navBest = float.MaxValue;
            navStall = triedCount = 0;
            return true;
        }

        /// <summary>사본 값을 판단에 쓴다(끄면 상황 판단 점수와 결과 기억만, 평가의 제거 실험용).</summary>
        public bool UseSearch = true;

        /// <summary>조정·검사용 상태 한 줄(계획, 길찾기 경유 칸).</summary>
        public string DebugState => $"plan {plan} nav {navHas} wp ({navWaypoint.X:0.0},{navWaypoint.Y:0.0}) ready {nav.Ready} skill {nav.LastSkill}/{skillActive}/{skillWait} edges {nav.SkillEdges} q {nav.SkillQueued}";

        Vector2 Steer(SimWorld w, in FighterState me, Vec2 target, Vector2 delta, out bool detour)
        {
            detour = false;
            var arena = w.Arena;
            // 곧장 가기: 높이가 비슷하고 가는 길이 트였으며 사이에 바닥이 이어진다(구덩이 너머의 상대는 길찾기로, 2026-12-08 섬 맵).
            if (Mathf.Abs(delta.y) < 1.5f && LineClear(arena, me.Position, target) && nav.FloorBetween(me.Position, target))
            {
                navHas = false;
                detourX = float.NaN;
                return delta;
            }
            if (nav.Ready)
            {
                nav.Now = newestTick;
                int start = nav.CellOf(me.Position, out _, out _), goal = nav.CellOf(target, out _, out _);
                if (start != navStart || goal != navGoal || ++navAge > 12)
                {
                    navStart = start;
                    navGoal = goal;
                    navAge = 0;
                    navHas = nav.NextWaypoint(me.Position, target, out navWaypoint, out navCost);
                    if (navHas) NoteTried(nav.LastStart, nav.LastNext);
                }
                if (navHas && TrackNavProgress())
                {
                    navStart = -1;
                    navHas = nav.NextWaypoint(me.Position, target, out navWaypoint, out navCost);
                }
                if (!navHas)
                {
                    navBest = float.MaxValue;
                    navStall = triedCount = 0;
                }
                if (navHas)
                {
                    detour = true;
                    stats.NavTicks++;
                    if (nav.LastSkill != BotMoveSkills.None)
                        return LaunchSkill(w, me);
                    skillWait = 0;
                    float dx = navWaypoint.X - me.Position.X, dy = navWaypoint.Y - me.Position.Y;
                    // 뛰어오르는 간선(격자는 출발 칸 기둥으로 곧게 오른 뒤 옆으로 간다고 본다): 머리 위가 막혔으면 출발 칸 기둥으로 먼저 걷고,
                    // 트였지만 경유 칸까지 곧은 길이 막혔으면 곧게 오른다(천장 모서리 밑에서 옆으로 뛰어 머리를 박지 않게, 2026-12-07 우물).
                    if (dy > 1f && nav.LastStart >= 0)
                    {
                        if (!ColumnClear(arena, me.Position.X, me.Position.Y, navWaypoint.Y, w.Config.HalfBody * .95f))
                        {
                            var column = nav.Center(nav.LastStart % nav.Columns, nav.LastStart / nav.Columns);
                            float cx = column.X - me.Position.X;
                            if (Mathf.Abs(cx) > .2f)
                                return new Vector2(cx, 0f);
                        }
                        else if (me.Position.Y < navWaypoint.Y - .3f && !LineClear(arena, me.Position, navWaypoint))
                            return new Vector2(0f, dy);
                    }
                    return new Vector2(Mathf.Abs(dx) < .25f ? 0f : dx, dy);
                }
            }
            return Route(w, me, delta, out detour);
        }


        /// <summary>
        /// 첫 간선이 조합 동작인 길: 출발 칸 가운데로 걸어가 멈추고, 지금 몸 그대로 그 동작을 돌려 봐서 도착 칸(같은 줄 ±1칸)에 내려서면 시작한다.
        /// 확인이 SkillWaitTicks 동안 되지 않으면(밀림·남은 속도·버튼) 그 간선을 금지하고 다시 찾는다.
        /// </summary>
        Vector2 LaunchSkill(SimWorld w, in FighterState me)
        {
            int from = nav.LastStart, to = nav.LastNext;
            byte prog = nav.LastSkill;
            if (from != skillFrom || to != skillTo || prog != skillProg)
            {
                skillFrom = from;
                skillTo = to;
                skillProg = prog;
                skillWait = 0;
            }
            var launch = nav.Center(from % nav.Columns, from / nav.Columns);
            float dx = launch.X - me.Position.X;
            if (Mathf.Abs(dx) > .4f || !me.Grounded || !me.InMovementState)
                return new Vector2(dx, 0f);
            if (++skillWait > SkillWaitTicks)
            {
                nav.Ban(from, to, newestTick + NavBanTicks);
                stats.SkillFails++;
                skillWait = 0;
                navStart = -1;
                return new Vector2(0f, 0f);
            }
            if ((prevButtons & (InputButtons.Jump | InputButtons.Charge | InputButtons.Grab)) != 0 || skillWait % 3 != 1)
                return new Vector2(Mathf.Abs(dx) < .1f ? 0f : dx, 0f);
            // 지금 몸으로 돌려 본다(상대는 멀리 둔다: 동작 시뮬레이션과 같은 조건).
            skillFar = me;
            skillFar.Position = new Vec2(1e4f, 1e4f);
            var start = me;
            start.PrevButtons = prevButtons;
            var min = me.Position;
            var max = me.Position;
            int expected = nav.SkillTicks(from, to);
            if (BotMoveSkills.Simulate(prog, start, skillFar, w.Config, w.Arena, skillEvents, out var landed, out _, ref min, ref max,
                    expected < 0 ? BotMoveSkills.MaxTicks : Math.Min(BotMoveSkills.MaxTicks, expected + 20)))
            {
                int at = nav.StandBelow(landed.Position);
                if (at >= 0 && at / nav.Columns == to / nav.Columns && Math.Abs(at % nav.Columns - to % nav.Columns) <= 1)
                {
                    skillActive = true;
                    skillRun = default;
                    skillWait = 0;
                    stats.Skills++;
                    return new Vector2(0f, 0f);
                }
            }
            return new Vector2(Mathf.Abs(dx) < .1f ? 0f : dx, 0f);
        }

        /// <summary>실행 중인 조합 동작의 이번 틱 입력. 내려섰거나 끊겼으면 skillActive를 끈다(그때 돌려준 입력은 쓰지 않는다).</summary>
        InputFrame StepSkill(SimWorld w, in FighterState me)
        {
            bool moving = me.InMovementState || me.Action == ActionState.Charge || me.Action == ActionState.Lunge;
            bool reflex = plan == Plan.Charge || plan == Plan.Stance || plan == Plan.Grab || plan == Plan.Dodge;
            if (!moving || reflex || skillRun.Tick >= BotMoveSkills.MaxTicks)
            {
                AbortSkill();
                return default;
            }
            if (BotMoveSkills.Landed(skillRun, me))
            {
                skillActive = false;
                navStart = -1;
                return default;
            }
            return BotMoveSkills.Input(skillProg, ref skillRun, me, w.Config);
        }

        void AbortSkill()
        {
            skillActive = false;
            navStart = -1;
            stats.SkillAborts++;
        }

        /// <summary>길찾기: moveX 쪽으로 걷고, 목표가 높거나 막히면 점프(이단 점프)·벽 오르기(벽 쪽 + W, 끝에서 모서리 오르기).</summary>
        InputFrame Move(SimWorld w, in FighterState me, Vector2 delta, int moveX, float rise)
        {
            // 이번 틱에 확인한 조합 동작: 확인한 몸 그대로 첫 입력을 낸다(다음 틱부터는 Decide가 잇는다).
            if (skillActive && skillRun.Tick == 0)
                return BotMoveSkills.Input(skillProg, ref skillRun, me, w.Config);
            byte aim = Aim(delta, 0);
            if (!me.InMovementState)
                return new InputFrame(0, 0, InputButtons.None, aim);
            // 아래에 있는 상대: 발판 위에서 가로로 거의 같으면 한쪽 끝으로 걸어 내려간다.
            if (moveX == 0 && rise < -2f && me.Grounded)
                moveX = lastMoveX != 0 ? lastMoveX : (me.Position.X > 0f ? -1 : 1);
            // 구덩이(2026-12-07): 앞 발밑이 아래 경계까지 비었으면 건너편 바닥이 가까울 때만 뛰어 건너고 아니면 멈춘다.
            // 떨어지는 중 아래가 비었으면(길찾기 난이도) 가까운 바닥 쪽으로 틀고 이단 점프를 쓴다.
            var arena = w.Arena;
            float half = w.Config.HalfBody;
            bool pitJump = false;
            // (지금 선 자리 아래도 비었으면 경계 바닥 위다: 막지 않는다.)
            if (me.Grounded && moveX != 0 && !GroundBelow(arena, me.Position.X + moveX * (half + .4f), me.Position.Y, BottomDepth(arena, me.Position.Y))
                && GroundBelow(arena, me.Position.X, me.Position.Y, half + 1f))
            {
                bool across = false;
                for (float d = 1.5f; d <= 4.5f && !across; d += .5f)
                    across = GroundBelow(arena, me.Position.X + moveX * d, me.Position.Y + 1f, 3.5f)
                             && !TerrainCollision.OverlapsSolid(new Vec2(me.Position.X + moveX * d, me.Position.Y + 1f), half * .9f, arena);
                if (across)
                    pitJump = true;
                else
                    moveX = 0;
            }
            bool falling = profile.Navigate && !me.Grounded && me.WallSide == 0 && me.Velocity.Y < 0f
                           && !GroundBelow(arena, me.Position.X, me.Position.Y, BottomDepth(arena, me.Position.Y));
            if (falling)
            {
                int save = SafeSide(arena, me.Position, half);
                if (save != 0)
                    moveX = save;
            }
            if (moveX != 0)
                lastMoveX = moveX;
            if (moveX != 0 && me.Grounded && Mathf.Abs(me.Velocity.X) < .6f)
                stuck++;
            else if (me.Grounded || moveX == 0)
                stuck = 0;
            bool up = rise > 1.3f;
            bool wall = me.WallSide != 0 && me.WallSide == moveX;
            int moveY = 0;
            // 벽 오르기·이단 점프로 오르기는 모든 난이도가 쓴다(쉬움이 구덩이·우물 아래에 영영 갇히지 않게, 2026-12-07).
            // 떨어질 때 가까운 바닥 쪽으로 트는 구조(falling)는 길찾기 난이도만.
            if (wall && (up || stuck > 4))
                moveY = 1;
            bool jump = false;
            bool released = (prevButtons & InputButtons.Jump) == 0;
            if (jumpHold > 0)
            {
                jumpHold--;
                jump = true;
            }
            else if (moveY == 0 && me.Grounded && released && (up || stuck > 6 || pitJump))
            {
                jumpHold = up || pitJump ? 14 : 8;
                jump = true;
            }
            else if (!me.Grounded && released && me.WallSide == 0 && me.AirJumpsLeft > 0 && me.Velocity.Y < 1f && (rise > 1f || falling))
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
                float score = profile.AimThrows ? distance + rng.NextFloat01() * profile.AimError * 1.5f : rng.NextFloat01();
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
                sim.State.Rng = new SimRng((seed ^ 0x2545F491u) + (uint)newestTick * 0x9E3779B9u);
                int health = sim.State.GetFighter(target).Health;
                var phase = sim.State.Match.Phase;
                byte aim = AimInput.Quantize(new Vector2(direction.X, direction.Y));
                var press = new InputFrame(0, 0, InputButtons.Grab, aim);
                var hold = new InputFrame(0, 0, InputButtons.None, aim);
                var idle = default(InputFrame);
                int first = -1, lost = 0;
                float budget = profile.SearchTicks;
                for (int t = 0; t < LookTicks && budget > 0f; t++)
                {
                    budget -= StepCost(sim.State, sim.Arena, sim.Config);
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

        /// <summary>
        /// 파편 조준 앞 수 읽기(2026-12-07): 사본에서 이 조준으로 던져(누르고 그 조준을 유지) 파편이 상대에게 맞으면 빨리 맞을수록 높은 점수, 아니면 0.
        /// 사본의 상대는 실제 상태가 아니라 본 모습(반응 지연 전)을 반응 지연 × 내다보기만큼 앞으로 옮긴 자리에서 시작해,
        /// 내다보기가 절반 이상인 난이도면 본 대로 가로로 계속 달린다고 본다(입력을 몰래 읽지 않는다).
        /// </summary>
        float LookShot(SimWorld w, in FighterState seen, byte aim)
        {
            var sim = Scratch(w);
            if (sim == null)
                return 0f;
            int target = 1 - fighter;
            int slot = CarriedFragment(w.State, fighter);
            if (slot < 0)
                return 0f;
            float score = 0f;
            try
            {
                sim.State = w.State;
                sim.State.Rng = new SimRng((seed ^ 0x68E31DA4u) + (uint)newestTick * 0x9E3779B9u);
                var them = seen;
                var ahead = them.Position + them.Velocity * (reaction * profile.Lead / SimConfig.TickRate);
                if (!TerrainCollision.OverlapsSolid(ahead, w.Config.HalfBody - .05f, w.Arena))
                    them.Position = ahead;
                if (target == 0) sim.State.Fighter0 = them;
                else sim.State.Fighter1 = them;
                var phase = sim.State.Match.Phase;
                int run = profile.Lead >= .5f && Mathf.Abs(them.Velocity.X) > 1f ? Math.Sign(them.Velocity.X) : 0;
                var press = new InputFrame(0, 0, InputButtons.Grab, aim);
                var hold = new InputFrame(0, 0, InputButtons.None, aim);
                var theirs = new InputFrame(run, 0, InputButtons.None, 0);
                float budget = profile.SearchTicks;
                for (int t = 0; t < LookTicks && budget > 0f; t++)
                {
                    budget -= StepCost(sim.State, sim.Arena, sim.Config);
                    var mine = t == 0 ? press : hold;
                    if (fighter == 0) sim.Step(mine, theirs);
                    else sim.Step(theirs, mine);
                    for (int i = 0; i < sim.Events.Count; i++)
                    {
                        var e = sim.Events[i];
                        if (e.Type == SimEventType.FragmentHit && e.Fighter == target)
                            return score = 100f - t;
                    }
                    var mode = sim.State.Terrain.GetFragment(slot).Mode;
                    if (sim.State.Match.Phase != phase || mode != FragmentMode.Shot && !FragmentMode.InHand(mode))
                        break;
                }
            }
            finally
            {
                TerrainDestruction.Sync(w.State, w.Arena);
            }
            return score;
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

        /// <summary>
        /// range 안의 가장 가까운 쉬는 파편(상대가 나보다 0.5칸 넘게 가까운 것은 뺀다).
        /// 2026-12-09 QA 반영: 선수 경계 밖(가지 못하는 자리)의 파편, 줍다가 시간이 다 된 지 얼마 안 된 파편은 빼고,
        /// 길 찾기 난이도(Navigate)는 길 격자에 길이 있을 때만 고른다(길 격자가 준비되기 전에는 고르지 않는다).
        /// </summary>
        bool FindLoose(SimWorld w, in FighterState me, in FighterState other, float range, out int slot, out float distance)
        {
            slot = -1;
            distance = float.MaxValue;
            var arena = w.Arena;
            for (int i = 0; i < TerrainState.FragmentCapacity; i++)
            {
                if (!LooseAt(w, i, out var at))
                    continue;
                if (fetchBanUntil[i] > newestTick)
                    continue;
                if (nav.Ready ? !nav.Inside(at)
                    : arena.HasBoundary && (Math.Abs(at.X) > arena.BoundaryHalfWidth || Math.Abs(at.Y) > arena.BoundaryHalfHeight))
                    continue;
                float mine = SimMath.Length(at - me.Position);
                // 아래 경계 가까이(구덩이 바닥) 떨어진 파편은 주우러 가지 않는다.
                if (at.Y < -(w.Arena.HasBoundary ? w.Arena.BoundaryHalfHeight : w.Arena.HalfHeight) + 1.5f)
                    continue;
                if (mine > range || mine >= distance || SimMath.Length(at - other.Position) < mine - .5f)
                    continue;
                if (profile.Navigate)
                {
                    if (!nav.Ready) continue;
                    nav.Now = newestTick;
                    if (nav.PathCost(me.Position, at) == float.MaxValue) continue;
                }
                slot = i;
                distance = mine;
            }
            return slot >= 0;
        }

        /// <summary>
        /// 파편을 든 동안: 던지기 거리(ShootNear~ShootFar)를 지키며(가까우면 물러나 들고 감, 지형 너머면 돌아감) 상대 앞 자리(날아가는 시간만큼)를 조준한다.
        /// 조준 앞 수 읽기(LookaheadShots)가 있으면 한 틱에 후보 하나씩 날려 보고 맞는 조준을 찾았을 때 그쪽으로, 없으면 가는 길이 지형에 막히지 않았을 때 곧장 겨눠
        /// 기다린 시간이 지나면 새 좌클릭으로 던진다. 상대가 바로 앞이면 바로 던지고, 오래 들고만 있으면(3초) 곧장 겨눠 던진다.
        /// 누른 뒤 당기는 동안에는 고른 조준을 그대로 둔다(던지기 수 세기는 손을 떠날 때).
        /// </summary>
        InputFrame Shoot(SimWorld w, in FighterState me, in FighterState other, Vector2 delta, int slot)
        {
            if (plan != Plan.Space && plan != Plan.Approach && plan != Plan.Retreat)
                StartPlan(Plan.Space, (profile.DecideTicks + 4));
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
            carryTicks++;
            // 누른 뒤 당기는 동안은 고른 조준을 그대로 둔다.
            if (frag.Mode != FragmentMode.Held && shotPressedAt >= 0 && shotAim != 0)
                return new InputFrame(0, 0, InputButtons.None, shotAim);
            // 누른 뒤에도 손에 그대로 있으면(눌림이 먹히지 않음) 잠시 뒤 다시 누른다.
            if (shotPressedAt >= 0 && frag.Mode == FragmentMode.Held && newestTick - shotPressedAt > 20)
                shotPressedAt = -1;
            bool canPress = frag.Mode == FragmentMode.Held && shotPressedAt < 0 && (prevButtons & InputButtons.Grab) == 0 && me.InMovementState;
            bool fire = false;
            byte fireAim = aim;
            int looks = Math.Min(ShotOffsets.Length, profile.LookaheadShots);
            if (canPress && dist < 3f)
                fire = true;
            else if (canPress && looks > 0 && Moving(other) && dist < 16f)
            {
                // 조준 앞 수 읽기: 한 틱에 후보 하나. 다 보고 맞는 조준이 없으면 처음부터 다시(그사이 서로 움직였다).
                if (shotNext >= looks)
                {
                    shotNext = 0;
                    shotBest = 0f;
                }
                int up = toLead.x >= 0f ? 1 : -1;
                byte candidate = AimDirections.Encode(AimDirections.Index(AimInput.Quantize(toLead)) + up * ShotOffsets[shotNext]);
                float score = LookShot(w, other, candidate);
                stats.ShotLooks++;
                if (score > 0f) stats.ShotLookHits++;
                if (score > shotBest)
                {
                    shotBest = score;
                    shotAim = candidate;
                }
                shotNext++;
                if (shotBest > 0f && shotWait <= 0)
                {
                    fire = true;
                    fireAim = shotAim;
                }
            }
            else if (canPress && looks == 0 && shotWait <= 0 && dist < 16f && LineClear(w.Arena, me.Position, lead))
                fire = true;
            // 오래 들고만 있으면 곧장 겨눠 던진다.
            if (!fire && canPress && carryTicks > 180 && shotWait <= 0 && dist < 16f && LineClear(w.Arena, me.Position, lead))
                fire = true;
            if (fire)
            {
                shotPressedAt = newestTick;
                shotAim = fireAim;
                stats.Shots++;
                return new InputFrame(0, 0, InputButtons.Grab, fireAim);
            }
            planTicks--;
            if (planTicks <= 0)
                StartPlan(Plan.Space, (profile.DecideTicks + 4));
            // 거리 두기: 던지기 좋은 거리를 지킨다(가까우면 들고 물러남). 지형 너머의 상대는 돌아서 다가간다.
            var route = Route(w, me, delta, out bool detour);
            int dir = detour ? (Mathf.Abs(route.x) < .3f ? 0 : Math.Sign(route.x))
                : dist > ShootFar ? Math.Sign(delta.x) : dist < ShootNear ? -Math.Sign(delta.x) : 0;
            if (!detour && dir != 0 && (me.WallSide == dir || NearSide(w.Arena, me, dir)) && dist < ShootFar)
                dir = 0;
            var walk = Move(w, me, delta, dir, detour ? route.y : dist > ShootFar ? delta.y : 0f);
            return new InputFrame(walk.MoveX, walk.MoveY, walk.Buttons & ~InputButtons.Grab, shotBest > 0f ? shotAim : aim);
        }

        // 길찾기: 위아래로 지형이 가로막은 목표 ------------------------------------------

        /// <summary>목표(delta)와 높이 차가 1.5칸 넘고 그 사이를 지형이 막는다(발판을 사이에 둔 위아래 대치).</summary>
        static bool Walled(ArenaDef arena, in FighterState me, Vector2 delta) =>
            Mathf.Abs(delta.y) > 1.5f && !LineClear(arena, me.Position, new Vec2(me.Position.X + delta.x, me.Position.Y + delta.y));

        /// <summary>
        /// 목표(delta)로 가는 길(2026-12-07). 위아래로 지형이 막고 있으면 양옆으로 훑어 몸이 위아래로 지나갈 수 있는 가장 가까운 기둥(발판 끝 바깥)을 거친다:
        /// 기둥에 닿기 전에는 높이를 0으로 돌려(천장에 머리를 박지 않게) 걷기만 하고, 닿으면 그 자리에서 원래 높이로 오르내린다(점프·이단 점프, 내려갈 때는 걸어 떨어짐).
        /// 오르거나 내려가 길이 트이면 평소처럼 곧장 간다. detour: 지금 돌아가는 중. 기둥이 없으면 delta를 그대로 돌려준다.
        /// </summary>
        Vector2 Route(SimWorld w, in FighterState me, Vector2 delta, out bool detour)
        {
            detour = false;
            if (!Walled(w.Arena, me, delta))
            {
                detourX = float.NaN;
                return delta;
            }
            if (float.IsNaN(detourX) || --detourTicks <= 0)
            {
                detourX = FindColumn(w.Arena, me.Position, new Vec2(me.Position.X + delta.x, me.Position.Y + delta.y), w.Config.HalfBody);
                detourTicks = 90;
            }
            if (float.IsNaN(detourX))
                return delta;
            detour = true;
            float dx = detourX - me.Position.X;
            return Mathf.Abs(dx) > .4f ? new Vector2(dx, 0f) : new Vector2(0f, delta.y);
        }

        /// <summary>
        /// from 높이에서 양옆으로 0.5칸씩 14칸까지 걸어가며(벽을 만나면 그쪽은 그만) from 높이와 to 높이 사이가 몸 하나만큼 트인 첫 기둥을 찾는다.
        /// 두 쪽 중 (걸어갈 거리 + 기둥에서 목표까지 가로 거리)가 짧은 쪽. 없으면 NaN.
        /// </summary>
        static float FindColumn(ArenaDef arena, Vec2 from, Vec2 to, float half)
        {
            float r = half * .95f, limit = SideLimit(arena) - half - .5f;
            float best = float.NaN, bestCost = float.MaxValue;
            for (int side = -1; side <= 1; side += 2)
                for (float off = 0f; off <= 14f; off += .5f)
                {
                    float x = from.X + side * off;
                    if (Mathf.Abs(x) > limit || off > 0f && TerrainCollision.OverlapsSolid(new Vec2(x, from.Y + .05f), r, arena))
                        break;
                    if (!ColumnClear(arena, x, from.Y, to.Y, r))
                        continue;
                    float cost = off + Mathf.Abs(to.X - x);
                    if (cost < bestCost)
                    {
                        bestCost = cost;
                        best = x;
                    }
                    break;
                }
            return best;
        }

        /// <summary>아래 끝(경계가 있으면 닿으면 다치는 아래 경계선, 없으면 맵 아래 끝)까지 y에서의 깊이.</summary>
        static float BottomDepth(ArenaDef arena, float y) => y + (arena.HasBoundary ? arena.BoundaryHalfHeight : arena.HalfHeight);

        /// <summary>x에서 y부터 depth만큼 아래로 내려가며 지형이 있는가(0.5칸씩, 반지름 0.3의 점).</summary>
        static bool GroundBelow(ArenaDef arena, float x, float y, float depth)
        {
            for (float s = 0f; s <= depth; s += .5f)
                if (TerrainCollision.OverlapsSolid(new Vec2(x, y - s), .3f, arena))
                    return true;
            return false;
        }

        /// <summary>떨어지는 중: 양옆 0.5칸씩 6칸까지 아래 4칸 안에 바닥이 있는 가장 가까운 쪽(−1·1), 없으면 0.</summary>
        static int SafeSide(ArenaDef arena, Vec2 at, float half)
        {
            float limit = SideLimit(arena) - half;
            for (float off = .5f; off <= 6f; off += .5f)
                for (int side = -1; side <= 1; side += 2)
                {
                    float x = at.X + side * off;
                    if (Mathf.Abs(x) < limit && GroundBelow(arena, x, at.Y, 4f))
                        return side;
                }
            return 0;
        }

        /// <summary>몸 중심이 갈 수 있는 가로 끝(경계가 있으면 닿으면 다치는 경계선, 없으면 맵 끝).</summary>
        static float SideLimit(ArenaDef arena) => arena.HasBoundary ? arena.BoundaryHalfWidth : arena.HalfWidth;

        /// <summary>dir 쪽으로 2칸 더 가면 옆 경계(또는 맵 끝)에서 1칸 안이다: 물러나다 경계에 닿지 않게 멈춘다.</summary>
        static bool NearSide(ArenaDef arena, in FighterState me, int dir) =>
            dir != 0 && Mathf.Abs(me.Position.X + dir * 2f) > SideLimit(arena) - 1f;

        /// <summary>x에서 y0과 y1 사이를 반지름 r의 몸이 지형에 닿지 않고 지나갈 수 있다(0.5칸씩).</summary>
        static bool ColumnClear(ArenaDef arena, float x, float y0, float y1, float r)
        {
            float span = Mathf.Abs(y1 - y0), dir = Mathf.Sign(y1 - y0);
            for (float s = 0f; s < span; s += .5f)
                if (TerrainCollision.OverlapsSolid(new Vec2(x, y0 + dir * s), r, arena))
                    return false;
            return !TerrainCollision.OverlapsSolid(new Vec2(x, y1), r, arena);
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

        /// <summary>dir 쪽 몸 앞(가로 3칸, 세로 1.3칸 안)에 부서지지 않은 상자(파편이 아닌 움직이는 구조물)의 중심이 있는가.</summary>
        static bool CrateAhead(SimWorld w, in FighterState me, int dir)
        {
            if (dir == 0)
                return false;
            var arena = w.Arena;
            ref readonly var props = ref w.State.Props;
            int fragFrom = arena.FragmentBodyCount > 0 ? arena.FragmentBody(0) : int.MaxValue;
            int fragTo = arena.FragmentBodyCount > 0 ? arena.FragmentBody(arena.FragmentBodyCount - 1) : int.MinValue;
            for (int k = 0; k < props.Count; k++)
            {
                if (k >= fragFrom && k <= fragTo || props.IsDestroyed(k))
                    continue;
                var at = PropState.At(props, k).Position;
                float ahead = (at.X - me.Position.X) * dir;
                if (ahead > 0f && ahead < 3f && SimMath.Abs(at.Y - me.Position.Y) < 1.3f)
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
