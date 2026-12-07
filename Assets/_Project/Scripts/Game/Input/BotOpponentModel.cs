using System;

namespace Knockbox.Game
{
    /// <summary>봇이 상대에게서 읽는 의도(다음 반 초쯤 하는 일). 앞 셋은 공격하지 않는 움직임이다.</summary>
    public enum BotIntent : byte
    {
        Hold,
        Advance,
        Retreat,
        Lunge,
        Stance,
        Grab,
    }

    /// <summary>상대가 반응하는 봇의 모습: 평소, 충전 중, 잡기 자세, 빈틈(박치기·헛잡기 뒤, 날아감).</summary>
    public enum BotPosture : byte
    {
        Neutral,
        Charging,
        Stance,
        Exposed,
    }

    /// <summary>
    /// 상대 모델(2026-12-07 연습 봇 재작성). 상황(거리 4단 × 봇 모습 4 × 같은 높이 여부 2 = 32칸)마다 상대가 고른 의도의 횟수를 센다.
    /// 정해 둔 습관 목록이 아니라 "이 상황에서 이 상대는 무엇을 하는가"를 그대로 세며, 새 표본마다 옛 표본을 LearnRate만큼 잊어
    /// 상대가 방식을 바꾸면 따라 바뀐다. 표본이 적은 칸은 같은 봇 모습 전체 → 전체 → 사전 분포 순으로 기댄다.
    /// 상대가 충전을 떼는 틱, 잡기 자세를 유지하는 틱, 봇 모습이 바뀐 뒤 반응까지 걸리는 틱도 이동 평균으로 배운다.
    /// 봇은 반응 지연만큼 지난 상대 모습만 넣는다(입력·미래를 보지 않는다).
    /// </summary>
    public sealed class BotOpponentModel
    {
        public const int Bands = 4, Postures = 4, Levels = 2, Situations = Bands * Postures * Levels, Intents = 6;

        /// <summary>아무것도 보지 않은 상대의 의도 분포.</summary>
        static readonly float[] Prior = { .25f, .3f, .1f, .15f, .1f, .1f };

        readonly float[] cell = new float[Situations * Intents];
        readonly float[] cellN = new float[Situations];
        readonly float[] posture = new float[Postures * Intents];
        readonly float[] postureN = new float[Postures];
        readonly float[] global = new float[Intents];
        float globalN;

        /// <summary>새 표본 하나가 옛 표본을 잊게 하는 비율(0~1). 클수록 빨리 바뀐다.</summary>
        public float LearnRate = .12f;

        /// <summary>상대가 충전을 떼는 행동 틱(박치기 단계), 잡기 자세 유지 틱, 봇 모습이 바뀐 뒤 반응까지 틱(이동 평균).</summary>
        public float ReleaseTick, StanceHold, Response;

        /// <summary>떼는 틱·자세 유지 틱이 평균에서 벗어나는 정도(평균 절대 편차의 이동 평균). 한결같은 상대는 0에 가깝다(사본이 한 시점만 본다).</summary>
        public float ReleaseSpread, StanceSpread;

        /// <summary>받은 의도 표본 수(잊음과 무관한 누적).</summary>
        public int Samples { get; private set; }

        public BotOpponentModel() => Clear();

        public void Clear()
        {
            Array.Clear(cell, 0, cell.Length);
            Array.Clear(cellN, 0, cellN.Length);
            Array.Clear(posture, 0, posture.Length);
            Array.Clear(postureN, 0, postureN.Length);
            Array.Clear(global, 0, global.Length);
            globalN = 0f;
            ReleaseTick = 20f;
            StanceHold = 40f;
            ReleaseSpread = 8f;
            StanceSpread = 12f;
            Response = 14f;
            Samples = 0;
        }

        public static int Band(float distance) => distance < 2.6f ? 0 : distance < 5.5f ? 1 : distance < 9f ? 2 : 3;

        public static int Situation(float distance, float dy, BotPosture p) =>
            (Band(distance) * Postures + (int)p) * Levels + (Math.Abs(dy) < 1.6f ? 0 : 1);

        public static BotPosture PostureOf(int situation) => (BotPosture)(situation / Levels % Postures);

        /// <summary>상황 s에서 상대가 의도 i를 골랐다.</summary>
        public void Observe(int s, BotIntent i)
        {
            Samples++;
            float keep = 1f - LearnRate;
            Decay(cell, s * Intents, ref cellN[s], keep, (int)i);
            int p = (int)PostureOf(s);
            Decay(posture, p * Intents, ref postureN[p], keep, (int)i);
            Decay(global, 0, ref globalN, 1f - LearnRate * .5f, (int)i);
        }

        static void Decay(float[] counts, int at, ref float n, float keep, int hit)
        {
            for (int k = 0; k < Intents; k++) counts[at + k] *= keep;
            counts[at + hit] += 1f;
            n = n * keep + 1f;
        }

        public void ObserveRelease(int actionTick)
        {
            float t = Math.Max(1, actionTick);
            ReleaseSpread += (Math.Abs(t - ReleaseTick) - ReleaseSpread) * .3f;
            ReleaseTick += (t - ReleaseTick) * .3f;
        }

        public void ObserveStance(int ticks)
        {
            float t = Math.Max(1, ticks);
            StanceSpread += (Math.Abs(t - StanceHold) - StanceSpread) * .3f;
            StanceHold += (t - StanceHold) * .3f;
        }

        public void ObserveResponse(int ticks) => Response += (Math.Min(Math.Max(ticks, 3), 40) - Response) * .2f;

        /// <summary>상황 s에서 의도 i의 확률. adapt(0~1)는 배운 분포와 사전 분포 사이(0이면 사전 분포만).</summary>
        public float P(int s, BotIntent i, float adapt)
        {
            int k = (int)i, p = (int)PostureOf(s);
            float g = (global[k] + 3f * Prior[k]) / (globalN + 3f);
            float q = (posture[p * Intents + k] + 4f * g) / (postureN[p] + 4f);
            float c = (cell[s * Intents + k] + 3f * q) / (cellN[s] + 3f);
            return adapt * c + (1f - adapt) * Prior[k];
        }

        /// <summary>상황 s의 표본 무게(잊은 만큼 줄어든 수).</summary>
        public float Weight(int s) => cellN[s];

        /// <summary>전체 분포에서 의도 i의 비율(보고·검사용).</summary>
        public float Rate(BotIntent i) => globalN <= 0f ? Prior[(int)i] : global[(int)i] / globalN;

        /// <summary>봇 모습 p 전체에서 의도 i의 비율(보고·검사용).</summary>
        public float Rate(BotPosture p, BotIntent i) => postureN[(int)p] <= 0f ? Prior[(int)i] : posture[(int)p * Intents + (int)i] / postureN[(int)p];
    }

    /// <summary>봇이 고를 수 있는 행동(결과 기억의 칸).</summary>
    public enum BotOption : byte
    {
        Space,
        Approach,
        Retreat,
        Lunge1,
        Lunge2,
        Lunge3,
        Stance,
        StepGrab,
        Fetch,
    }

    /// <summary>
    /// 결과 기억(2026-12-07): 봇이 한 행동의 실제 결과(준 피해 − 받은 피해 + 끝 상태)와 고를 때의 예측(시뮬레이션 사본 기대값)의 차이를
    /// 행동 × 상황 칸에 이동 평균으로 쌓아, 다음에 같은 상황에서 그 행동의 값을 고친다(예측이 틀리는 상대·맵을 스스로 겪고 고침).
    /// 칸 표본이 적으면 행동 전체의 차이에 기댄다. 던지기·파편의 실제 피해와 명중률도 여기서 배운다(값 계산에 쓴다).
    /// </summary>
    public sealed class BotOutcomeMemory
    {
        public const int Options = 9;

        readonly float[] residual = new float[Options * BotOpponentModel.Situations];
        readonly float[] weight = new float[Options * BotOpponentModel.Situations];
        readonly float[] optionResidual = new float[Options];
        readonly float[] optionWeight = new float[Options];

        /// <summary>새 결과가 옛 기억을 바꾸는 비율(0~1).</summary>
        public float Rate = .15f;

        /// <summary>던진 뒤 상대가 잃은 체력, 던져진 뒤 봇이 잃은 체력, 파편 명중률·명중 피해(이동 평균).</summary>
        public float ThrowDamage, ThrownDamage, ShotHit, ShotDamage;

        public int Updates { get; private set; }

        public BotOutcomeMemory() => Clear();

        public void Clear()
        {
            Array.Clear(residual, 0, residual.Length);
            Array.Clear(weight, 0, weight.Length);
            Array.Clear(optionResidual, 0, optionResidual.Length);
            Array.Clear(optionWeight, 0, optionWeight.Length);
            ThrowDamage = 9f;
            ThrownDamage = 9f;
            ShotHit = .3f;
            ShotDamage = 8f;
            Updates = 0;
        }

        public void Learn(BotOption o, int s, float actual, float predicted)
        {
            float error = Math.Max(-30f, Math.Min(30f, actual - predicted));
            int k = (int)o * BotOpponentModel.Situations + s;
            residual[k] += (error - residual[k]) * Math.Max(Rate, 1f / (weight[k] + 1f));
            weight[k] = Math.Min(weight[k] + 1f, 50f);
            optionResidual[(int)o] += (error - optionResidual[(int)o]) * Math.Max(Rate * .5f, 1f / (optionWeight[(int)o] + 1f));
            optionWeight[(int)o] = Math.Min(optionWeight[(int)o] + 1f, 50f);
            Updates++;
        }

        /// <summary>행동 o의 값 고침(칸 표본 믿음 × 칸 차이 + 나머지 × 행동 전체 차이 × 행동 표본 믿음).</summary>
        public float Correction(BotOption o, int s)
        {
            int k = (int)o * BotOpponentModel.Situations + s;
            float trust = weight[k] / (weight[k] + 2f);
            float broad = optionWeight[(int)o] / (optionWeight[(int)o] + 4f);
            return trust * residual[k] + (1f - trust) * broad * optionResidual[(int)o];
        }

        public float Samples(BotOption o, int s) => weight[(int)o * BotOpponentModel.Situations + s];

        public void LearnThrow(int damage) => ThrowDamage += (damage - ThrowDamage) * .25f;

        public void LearnThrown(int damage) => ThrownDamage += (damage - ThrownDamage) * .25f;

        public void LearnShot(bool hit, int damage)
        {
            ShotHit += ((hit ? 1f : 0f) - ShotHit) * .2f;
            if (hit) ShotDamage += (damage - ShotDamage) * .3f;
        }
    }
}
