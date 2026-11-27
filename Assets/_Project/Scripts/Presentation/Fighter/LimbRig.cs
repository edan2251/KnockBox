using Knockbox.Simulation;
using UnityEngine;

namespace Knockbox.Presentation
{
    /// <summary>
    /// 팔다리(05-presentation.md 2절, 2026-11-23 리워크 1단계 시안). 2마디 IK로 그린다.
    /// 모양: 팔다리는 잉크 외곽선 캡슐 위에 몸 색 캡슐을 겹친 관(앞쪽 팔다리는 몸 색, 뒤쪽은 그늘 색), 손은 잉크 원, 발은 앞을 향한 잉크 신발.
    /// 두 다리는 몸 뒤에 그려 몸통 아래로 나온 부분만 보인다(앞다리가 뒷다리 위). 같은 팔다리의 외곽선을 먼저 모두 깔고 색을 위에 올려 관절에 이음매가 없다.
    /// 다리: 지상에서는 디딘 발을 월드에 고정한다. 기본 자세는 바라보는 쪽 발이 조금 앞에 선 엇갈린 자세라 어느 발이 앞발인지 읽힌다.
    /// 이상 위치에서 벗어나면 한 발씩 호를 그리며 내딛고(발끝이 살짝 들림), 움직이는 중에는 뒤처진 발을 일찍 든다.
    /// 디딘 발 쪽으로 체중 위치(SupportShift)와 내딛는 발의 높이(StepLift), 발을 디딘 순간(JustPlanted)을 몸통 연출(FighterView)에 알려 준다.
    /// 공중에서는 몸 쪽으로 접고 속도 반대로 끌린다. 벽 미끄러짐에서는 벽에 댄다.
    /// 팔: 대기 때 살짝 흔들리고, 달릴 때 다리와 반대로 흔든다.
    /// 길이는 몸 크기 비율(scale, Main 0.8)을 곱한 그림 단위, 굵기는 화면에서 읽히도록 월드 단위 그대로다.
    /// 발 위치는 시뮬레이션의 지형 상자로 직접 계산한다.
    /// </summary>
    public sealed class LimbRig : MonoBehaviour
    {
        /// <summary>손 목표를 직접 정할 때 팔을 그릴 층.</summary>
        public enum ArmLayers
        {
            /// <summary>앞팔은 몸 앞, 뒷팔은 몸 뒤.</summary>
            Natural,
            /// <summary>두 팔 모두 몸 앞(가드 때 교차).</summary>
            BothFront,
            /// <summary>두 팔 모두 몸 뒤(충전 때 젖힌 팔이 얼굴을 가로지르지 않게).</summary>
            BothBack,
        }

        // 길이(그림 단위, × scale).
        public const float LegUpper = 0.22f;
        public const float LegLower = 0.22f;
        public const float StepTrigger = 0.30f;
        public const float StepDuration = 6f / 60f;
        public const float StepHeight = 0.12f;
        const float ArmUpper = 0.32f;
        const float ArmLower = 0.32f;
        /// <summary>기본 자세: 앞발은 몸 중심에서 바라보는 쪽으로, 뒷발은 반대쪽으로 이만큼.</summary>
        const float StanceFront = 0.20f;
        const float StanceBack = 0.14f;
        /// <summary>움직이는 중 뒤처진 발을 드는 거리. StepTrigger보다 작게 해서 두 발이 번갈아 딛게 한다.</summary>
        const float TrailingTrigger = 0.10f;
        /// <summary>자세 폭이 바뀌었을 때(팔 벌리기) 발을 고쳐 딛는 거리.</summary>
        const float SettleTrigger = 0.06f;
        /// <summary>서 있을 때 앞발이 뒷발보다 최소 이만큼 앞에 있어야 한다(아니면 고쳐 딛는다).</summary>
        const float MinFootGap = 0.2f;
        /// <summary>다리 길이의 이 비율을 넘으면 디딘 발을 바로 든다.</summary>
        const float OverReach = 0.97f;
        // 굵기(월드 단위).
        const float LegThickness = 0.12f;
        const float LegFill = 0.06f;
        const float ArmThickness = 0.11f;
        const float ArmFill = 0.055f;
        const float HandSize = 0.15f;
        /// <summary>신발 길이·높이와 발목에서 신발 중심이 앞으로 나간 거리.</summary>
        const float FootLength = 0.25f;
        const float FootHeight = 0.12f;
        const float FootForward = 0.05f;
        /// <summary>내딛는 동안 발끝이 들리는 최대 각도.</summary>
        const float ToeLift = 22f;
        /// <summary>공중 발 스프링(강성·감쇠): 덜 감쇠되어 한 번 덜렁인다.</summary>
        const float AirFootStiffness = 320f;
        const float AirFootDamping = 15f;
        /// <summary>팔꿈치 해를 바꾸는 점수 차 문턱(그림 단위).</summary>
        const float ElbowHysteresis = 0.06f;

        [System.Serializable] struct Limb
        {
            public SpriteRenderer Upper;
            public SpriteRenderer Lower;
            public SpriteRenderer End;
            public SpriteRenderer UpperFill;
            public SpriteRenderer LowerFill;
        }

        [SerializeField] Limb[] legs = new Limb[2];
        [SerializeField] Limb[] arms = new Limb[2];
        readonly Vector2[] feet = new Vector2[2];
        readonly Vector2[] drawnFeet = new Vector2[2];
        readonly Vector2[] drawnKnees = new Vector2[2];
        readonly Vector2[] hands = new Vector2[2];
        readonly Vector2[] drawnHands = new Vector2[2];
        readonly Vector2[] swingFrom = new Vector2[2];
        readonly Vector2[] swingTo = new Vector2[2];
        readonly float[] swingT = { -1f, -1f };
        readonly float[] plantedGround = new float[2];
        /// <summary>공중 발: 골반 기준 위치와 그 속도(덜렁이는 스프링). 몸통이 먼저 뜨고 발이 늦게 딸려 온다. 골반 기준이라 발이 몸 위로 튀지 않는다.</summary>
        readonly Vector2[] footOffset = new Vector2[2];
        readonly Vector2[] footVelocity = new Vector2[2];
        /// <summary>팔꿈치가 몸 바깥 기본 해 대신 반대 해(아래쪽)를 쓰는 중인지. 어깨 높이를 지날 때 튀지 않게 문턱을 둔다.</summary>
        readonly bool[] elbowFlipped = new bool[2];
        bool planted;
        float runPhase;
        float idleTime;
        bool handOverride;
        ArmLayers armLayers;
        Vector2 overrideFront;
        Vector2 overrideBack;
        /// <summary>뒤쪽(0)·앞쪽(1) 팔다리의 몸 색. Setup이 팔레트에서 채운다.</summary>
        readonly Color[] fills = new Color[2];

        /// <summary>IK 목표점(발목 중심).</summary>
        public Vector2 FootPosition(int side) => feet[side];
        /// <summary>실제로 그린 발목 중심. 목표에 닿지 못하면 목표와 다르다.</summary>
        public Vector2 DrawnFoot(int side) => drawnFeet[side];
        public Vector2 DrawnKnee(int side) => drawnKnees[side];
        public float LegRadius => LegThickness * 0.5f;
        public bool FootPlanted(int side) => planted && swingT[side] < 0f;
        /// <summary>디딘 발이 서 있는 지면 높이.</summary>
        public float FootGroundY(int side) => plantedGround[side];
        /// <summary>발목 중심에서 신발 바닥까지(신발 높이의 반).</summary>
        public float FootRadius => FootHeight * 0.5f;

        /// <summary>체중이 실린 위치의 몸 중심 기준 가로 거리(월드). 한 발만 디뎠으면 그 발, 두 발이면 가운데. 공중은 0.</summary>
        public float SupportShift { get; private set; }
        /// <summary>내딛는 발이 들린 정도(0~1, 호의 가운데에서 1).</summary>
        public float StepLift { get; private set; }
        /// <summary>이번 프레임에 내딛던 발이 땅에 닿았는지.</summary>
        public bool JustPlanted { get; private set; }
        /// <summary>기본 자세 폭 배율(팔 벌리기 때 넓게 버틴다). FighterView가 정한다.</summary>
        public float StanceWiden { get; set; } = 1f;

        /// <summary>팔다리를 만들고 색을 정한다. front는 앞쪽(바라보는 쪽) 팔다리, back은 뒤쪽 팔다리의 몸 색.</summary>
        public void Setup(ShapeLibrary shapes, Color ink, Color front, Color back)
        {
            fills[0] = back;
            fills[1] = front;
            for (int i = 0; i < 2; i++)
            {
                EnsureLimb(ref legs[i], shapes, ink, $"Leg{i}", true);
                EnsureLimb(ref arms[i], shapes, ink, $"Arm{i}", false);
            }
        }

        /// <summary>이전 저장 부품(잉크 관만 있던 팔다리)은 그대로 쓰고, 없는 색 관과 신발 모양만 보탠다.</summary>
        void EnsureLimb(ref Limb limb, ShapeLibrary shapes, Color ink, string name, bool leg)
        {
            if (limb.Upper == null) limb.Upper = ShapeLibrary.CreateSliced(transform, name + "Upper", shapes.LimbCapsule, SortingLayers.LimbBack, 0, ink);
            if (limb.Lower == null) limb.Lower = ShapeLibrary.CreateSliced(transform, name + "Lower", shapes.LimbCapsule, SortingLayers.LimbBack, 0, ink);
            if (limb.UpperFill == null) limb.UpperFill = ShapeLibrary.CreateSliced(transform, name + "UpperFill", shapes.LimbCapsule, SortingLayers.LimbBack, 1, ink);
            if (limb.LowerFill == null) limb.LowerFill = ShapeLibrary.CreateSliced(transform, name + "LowerFill", shapes.LimbCapsule, SortingLayers.LimbBack, 1, ink);
            if (limb.End == null)
                limb.End = leg ? ShapeLibrary.CreateSliced(transform, name + "End", shapes.LimbCapsule, SortingLayers.LimbBack, 2, ink)
                    : ShapeLibrary.Create(transform, name + "End", shapes.Circle, SortingLayers.LimbBack, 2, ink);
            limb.Upper.color = limb.Lower.color = limb.End.color = ink;
            // 에디터에서 보탠 부품도 기존 잉크 관과 같은 무광 재질을 쓴다(기본 Lit 재질은 2D 조명 없이 검게 그려진다).
            limb.UpperFill.sharedMaterial = limb.LowerFill.sharedMaterial = limb.End.sharedMaterial = limb.Upper.sharedMaterial;
            // 첫 그리기 전(저장된 씬) 색. 그릴 때 앞·뒤에 맞춰 다시 정한다.
            limb.UpperFill.color = limb.LowerFill.color = fills[0];
            if (leg)
            {
                // 발은 원에서 앞을 향한 신발 캡슐로 바뀌었다(크기는 sr.size, 배율 1).
                limb.End.sprite = shapes.LimbCapsule;
                limb.End.drawMode = SpriteDrawMode.Sliced;
                float k = Mathf.Min(1f, FootHeight / CapsuleBorder);
                limb.End.transform.localScale = new Vector3(k, k, 1f);
                limb.End.size = new Vector2(FootLength, FootHeight) / k;
            }
            else
                ShapeLibrary.SetSize(limb.End, HandSize, HandSize);
        }

        /// <summary>순간 이동(라운드 시작, 시나리오 시작) 뒤에는 발을 새로 디딘다.</summary>
        public void ResetPose()
        {
            planted = false;
            handOverride = false;
            footVelocity[0] = footVelocity[1] = Vector2.zero;
            elbowFlipped[0] = elbowFlipped[1] = false;
            SupportShift = 0f;
            StepLift = 0f;
            JustPlanted = false;
        }

        /// <summary>이번 프레임의 손 목표를 직접 정한다(공격, 가드, 충전, 돌진). front는 바라보는 쪽 팔.</summary>
        public void SetHands(Vector2 front, Vector2 back, ArmLayers layers)
        {
            handOverride = true;
            overrideFront = front;
            overrideBack = back;
            armLayers = layers;
        }

        public void ClearHands() => handOverride = false;

        public Vector2 Hand(int side) => hands[side];

        /// <summary>실제로 그린 손 중심(팔 길이가 모자라면 목표와 다르다). 무기 손잡이 위치로 쓴다.</summary>
        public Vector2 DrawnHand(int side) => drawnHands[side];

        /// <param name="hips">왼쪽(0)·오른쪽(1) 엉덩이 월드 위치.</param>
        /// <param name="shoulders">왼쪽(0)·오른쪽(1) 어깨 월드 위치.</param>
        /// <param name="scale">몸 크기 비율(그림 단위 → 월드). Main 0.8.</param>
        public void UpdateRig(Vector2 hip0, Vector2 hip1, Vector2 shoulder0, Vector2 shoulder1, Vector2 center, in FighterState f, ArenaDef arena, float halfBody, float scale, float dt)
        {
            int facing = f.Facing >= 0 ? 1 : -1;
            float vx = f.Velocity.X;
            float footY = center.y - halfBody;
            idleTime += dt;
            JustPlanted = false;

            if (f.Grounded)
                UpdateGroundFeet(center, hip0, hip1, footY, vx, facing, scale, arena, dt);
            else
                UpdateAirFeet(hip0, hip1, f, scale, arena, dt);

            UpdateHands(shoulder0, shoulder1, f, facing, scale, dt);
            UpdateSupport(center, f.Grounded);

            // 앞쪽(바라보는 쪽) 팔은 몸 앞에, 뒤쪽은 몸 뒤에 그린다. 다리는 둘 다 몸 뒤(앞다리가 위).
            int front = facing > 0 ? 1 : 0;
            for (int side = 0; side < 2; side++)
            {
                bool isFront = side == front;
                Vector2 hip = side == 0 ? hip0 : hip1;
                Vector2 shoulder = side == 0 ? shoulder0 : shoulder1;
                // 무릎은 앞으로, 팔꿈치는 몸 바깥쪽으로 굽는다(몸 앞을 가로지르지 않게).
                float legUpper = LegUpper * scale, legLower = LegLower * scale;
                var knee = TwoBoneIK.Solve(hip, feet[side], legUpper, legLower, facing, out var foot);
                // 발이 엉덩이보다 한참 뒤에 있으면 앞으로 굽힌 무릎이 아래로 꺾여 지면을 뚫는다. 그때는 반대로 굽힌다.
                if (GroundQuery.SurfaceBelow(arena, knee.x, hip.y, out float kneeGround) && knee.y < kneeGround + LegThickness * 0.5f)
                {
                    var other = TwoBoneIK.Solve(hip, feet[side], legUpper, legLower, -facing, out _);
                    if (other.y > knee.y)
                        knee = other;
                }
                drawnFeet[side] = foot;
                drawnKnees[side] = knee;
                float toe = swingT[side] >= 0f && planted ? Mathf.Sin(Mathf.Clamp01(swingT[side]) * Mathf.PI) * ToeLift * facing : 0f;
                DrawLeg(legs[side], hip, knee, foot, facing, toe, isFront ? 3 : 0, fills[isFront ? 1 : 0]);

                // 팔꿈치는 몸 바깥쪽으로 굽는다. 팔을 들거나 뻗으면 바깥쪽 해가 위로 솟으므로 "낮고 바깥쪽" 점수가 좋은 해를 쓰되,
                // 두 해의 점수가 문턱 이상 벌어질 때만 바꾼다(팔이 어깨 높이를 지나는 순간 팔꿈치가 튀지 않게).
                float outward = side == 0 ? -1f : 1f;
                var basic = TwoBoneIK.Solve(shoulder, hands[side], ArmUpper * scale, ArmLower * scale, outward, out var hand);
                var alt = TwoBoneIK.Solve(shoulder, hands[side], ArmUpper * scale, ArmLower * scale, -outward, out _);
                float Score(Vector2 e) => e.y - 0.6f * (e.x - shoulder.x) * outward;
                float gap = Score(basic) - Score(alt);
                if (elbowFlipped[side] ? gap < -ElbowHysteresis * scale : gap > ElbowHysteresis * scale)
                    elbowFlipped[side] = !elbowFlipped[side];
                var elbow = elbowFlipped[side] ? alt : basic;
                drawnHands[side] = hand;
                // 늘어뜨린 팔(손 목표 없음)은 둘 다 몸 뒤: 어깨 뿌리가 얼굴 옆을 가로지르지 않고 몸 옆에서 나온 것처럼 보인다.
                string armLayer = !handOverride ? SortingLayers.LimbBack
                    : armLayers == ArmLayers.Natural ? (isFront ? SortingLayers.LimbFront : SortingLayers.LimbBack)
                    : armLayers == ArmLayers.BothFront ? SortingLayers.LimbFront : SortingLayers.LimbBack;
                // 몸 뒤 층에서는 뒷팔을 다리보다 아래(0~2)에, 앞팔은 다리 위(6~8)에 둔다.
                int armOrder = armLayer == SortingLayers.LimbFront ? (isFront ? 3 : 0) : (isFront ? 6 : 0);
                if (armLayer == SortingLayers.LimbBack && !isFront) armOrder = -3;
                DrawTube(arms[side], shoulder, elbow, hand, ArmThickness, ArmFill, armLayer, armOrder, fills[isFront ? 1 : 0]);
                arms[side].End.transform.position = new Vector3(hand.x, hand.y, 0f);
                arms[side].End.transform.rotation = Quaternion.identity;
            }
        }

        void UpdateSupport(Vector2 center, bool grounded)
        {
            StepLift = 0f;
            if (!grounded || !planted)
            {
                SupportShift = 0f;
                return;
            }
            float sum = 0f;
            int count = 0;
            for (int side = 0; side < 2; side++)
            {
                if (swingT[side] >= 0f)
                {
                    StepLift = Mathf.Max(StepLift, Mathf.Sin(Mathf.Clamp01(swingT[side]) * Mathf.PI));
                    continue;
                }
                sum += feet[side].x;
                count++;
            }
            SupportShift = count > 0 ? sum / count - center.x : 0f;
        }

        float IdealX(int side, Vector2 center, int facing, float scale)
        {
            bool isFront = side == (facing > 0 ? 1 : 0);
            return center.x + (isFront ? StanceFront : -StanceBack) * facing * scale * StanceWiden;
        }

        void UpdateGroundFeet(Vector2 center, Vector2 hip0, Vector2 hip1, float footY, float vx, int facing, float scale, ArenaDef arena, float dt)
        {
            float lead = Mathf.Clamp(vx * 0.04f, -0.38f, 0.38f) * scale;
            if (!planted)
            {
                for (int side = 0; side < 2; side++)
                {
                    float x = IdealX(side, center, facing, scale);
                    plantedGround[side] = Ground(arena, x, footY);
                    feet[side] = new Vector2(x, plantedGround[side] + FootRadius);
                    swingT[side] = -1f;
                }
                planted = true;
                return;
            }

            for (int side = 0; side < 2; side++)
            {
                if (swingT[side] < 0f)
                    continue;
                swingT[side] += dt / StepDuration;
                float t = Mathf.Clamp01(swingT[side]);
                // 처음에 빨리 들고 끝에 살며시 내려놓는다.
                float e = 1f - (1f - t) * (1f - t);
                var p = Vector2.Lerp(swingFrom[side], swingTo[side], e);
                p.y += Mathf.Sin(t * Mathf.PI) * StepHeight * scale;
                feet[side] = p;
                if (swingT[side] >= 1f)
                {
                    swingT[side] = -1f;
                    feet[side] = swingTo[side];
                    plantedGround[side] = swingTo[side].y - FootRadius;
                    JustPlanted = true;
                }
            }

            // 디딘 발이 다리 길이 끝에 닿으면 다른 발이 내딛는 중이어도 바로 든다(그대로 두면 IK가 발을 지면에서 띄운다).
            float reach = (LegUpper + LegLower) * scale * OverReach;
            for (int side = 0; side < 2; side++)
            {
                Vector2 hip = side == 0 ? hip0 : hip1;
                if (swingT[side] < 0f && (feet[side] - hip).magnitude > reach)
                    StartStep(side, center, footY, vx, lead, facing, scale, arena);
            }

            // 평소에는 한 번에 한 발만, 이상 위치에서 가장 많이 벗어난 발부터 내딛는다.
            // 움직이는 중에는 뒤처진 발을 일찍 들어 두 발이 번갈아 딛게 한다. 자세 폭이 바뀌면 조금만 벗어나도 고쳐 딛는다.
            if (swingT[0] >= 0f || swingT[1] >= 0f)
                return;
            bool moving = Mathf.Abs(vx) > 1f;
            // 서 있는데 두 발이 겹치거나 엇갈렸으면(감속 중 마지막 걸음이 몰린 경우) 엇갈린 기본 자세로 고쳐 딛는다.
            int frontSide = facing > 0 ? 1 : 0;
            bool bunched = (feet[frontSide].x - feet[1 - frontSide].x) * facing < MinFootGap * scale;
            float trigger = !moving && (bunched || Mathf.Abs(StanceWiden - 1f) > 0.05f) ? SettleTrigger : StepTrigger;
            int worst = -1;
            float worstExcess = 0f;
            for (int side = 0; side < 2; side++)
            {
                float deviation = feet[side].x - IdealX(side, center, facing, scale);
                bool behind = moving && Mathf.Sign(deviation) == -Mathf.Sign(vx);
                float excess = Mathf.Abs(deviation) - (behind ? TrailingTrigger : trigger) * scale;
                if (excess > worstExcess)
                {
                    worstExcess = excess;
                    worst = side;
                }
            }
            if (worst >= 0)
                StartStep(worst, center, footY, vx, lead, facing, scale, arena);
        }

        void StartStep(int side, Vector2 center, float footY, float vx, float lead, int facing, float scale, ArenaDef arena)
        {
            // 내딛는 동안 몸이 갈 거리만큼 앞에 딛어야 빨리 달릴 때도 발이 다리 길이 안에 남는다.
            float travel = vx * StepDuration;
            float targetX = IdealX(side, center, facing, scale) + travel + lead;
            swingFrom[side] = feet[side];
            // 신발 바닥이 지면에 닿게 발목을 신발 높이의 반만큼 올린다.
            swingTo[side] = new Vector2(targetX, Ground(arena, targetX, footY) + FootRadius);
            swingT[side] = 0f;
        }

        static float Ground(ArenaDef arena, float x, float footY) =>
            GroundQuery.SurfaceBelow(arena, x, footY + 0.05f, out float y) && y > footY - 0.6f ? y : footY;

        void UpdateAirFeet(Vector2 hip0, Vector2 hip1, in FighterState f, float scale, ArenaDef arena, float dt)
        {
            if (planted)
            {
                // 땅을 떠나는 순간: 디뎠던 자리에서 출발해 골반 쪽으로 늦게 접힌다.
                footOffset[0] = feet[0] - hip0;
                footOffset[1] = feet[1] - hip1;
                footVelocity[0] = footVelocity[1] = Vector2.zero;
            }
            planted = false;
            float legReach = (LegUpper + LegLower) * scale;
            int steps = Mathf.Clamp(Mathf.CeilToInt(dt / (1f / 240f)), 1, 16);
            float h = steps > 0 ? dt / steps : 0f;
            for (int side = 0; side < 2; side++)
            {
                Vector2 hip = side == 0 ? hip0 : hip1;
                Vector2 target;
                if (f.Action == ActionState.WallSlide && f.WallSide != 0
                    && GroundQuery.WallSurface(arena, hip.x, hip.y, f.WallSide, out float wallX))
                {
                    target = new Vector2(wallX - f.WallSide * (0.02f + FootRadius), hip.y - (0.18f - side * 0.12f) * scale);
                }
                else
                {
                    // 몸 쪽으로 접고 속도 반대로 끌린다.
                    float dragX = Mathf.Clamp(-f.Velocity.X * 0.015f, -0.22f, 0.22f) * scale;
                    float dragY = Mathf.Clamp(-f.Velocity.Y * 0.004f, -0.06f, 0.1f) * scale;
                    target = hip + new Vector2(dragX + (side == 0 ? -0.04f : 0.04f) * scale, -0.3f * scale + dragY);
                }
                // 몸통이 먼저 뜨고 발은 골반 기준 스프링으로 늦게 딸려 오며 한 번 덜렁인다.
                // 발은 다리 길이 안, 골반보다 조금 아래에 머문다(몸통 뒤로 숨지 않게).
                var want = target - hip;
                for (int i = 0; i < steps; i++)
                {
                    footVelocity[side] += ((want - footOffset[side]) * AirFootStiffness - footVelocity[side] * AirFootDamping) * h;
                    footOffset[side] += footVelocity[side] * h;
                }
                if (footOffset[side].magnitude > legReach)
                    footOffset[side] = footOffset[side].normalized * legReach;
                if (footOffset[side].y > -0.12f * scale && f.Action != ActionState.WallSlide)
                {
                    footOffset[side].y = -0.12f * scale;
                    if (footVelocity[side].y > 0f) footVelocity[side].y = 0f;
                }
                feet[side] = hip + footOffset[side];
            }
        }

        void UpdateHands(Vector2 shoulder0, Vector2 shoulder1, in FighterState f, int facing, float scale, float dt)
        {
            float speed = Mathf.Abs(f.Velocity.X);
            runPhase += speed * dt * 2.2f;
            int front = facing > 0 ? 1 : 0;
            if (handOverride)
            {
                hands[front] = overrideFront;
                hands[1 - front] = overrideBack;
                return;
            }
            for (int side = 0; side < 2; side++)
            {
                Vector2 shoulder = side == 0 ? shoulder0 : shoulder1;
                hands[side] = shoulder + RestHand(side, f, facing) * scale;
            }
        }

        /// <summary>손 목표를 직접 정하지 않을 때의 어깨 기준 손 위치(그림 단위).</summary>
        Vector2 RestHand(int side, in FighterState f, int facing)
        {
            float outward = side == 0 ? -1f : 1f;
            bool isFront = side == (facing > 0 ? 1 : 0);
            if (f.Action == ActionState.Dash)
            {
                // 뒷팔은 진행 반대로 끌리고, 앞팔은 몸 옆에 붙인다(몸 앞을 가로지르지 않게).
                return isFront
                    ? new Vector2(outward * 0.14f, -0.38f)
                    : new Vector2(-f.DashDirection.X * 0.5f + outward * 0.05f, -0.1f - f.DashDirection.Y * 0.25f);
            }
            if (f.Action == ActionState.WallSlide)
                return new Vector2(f.WallSide * 0.45f, 0.12f + side * 0.08f);
            if (!f.Grounded)
                return new Vector2(outward * 0.36f, -0.14f + Mathf.Clamp(-f.Velocity.Y * 0.012f, -0.18f, 0.24f));
            if (Mathf.Abs(f.Velocity.X) > 0.5f)
            {
                // 앞팔과 뒷팔이 반대 위상으로 흔든다. 손은 몸 바깥쪽에 둔다.
                float swing = Mathf.Sin(runPhase + side * Mathf.PI);
                return new Vector2(outward * 0.12f + facing * swing * 0.22f, -0.54f + Mathf.Abs(swing) * 0.08f);
            }
            return IdleHand(side, idleTime);
        }

        /// <summary>서 있을 때 손(어깨 기준, 그림 단위). 팔꿈치를 조금 굽혀 몸 옆에 늘어뜨린다.</summary>
        public static Vector2 IdleHand(int side, float time)
        {
            float outward = side == 0 ? -1f : 1f;
            return new Vector2(outward * 0.12f, -0.56f + Mathf.Sin(time * 2.4f + side * 1.3f) * 0.02f);
        }

        public float IdleTime => idleTime;

        void DrawLeg(in Limb limb, Vector2 hip, Vector2 knee, Vector2 foot, int facing, float toe, int order, Color fill)
        {
            DrawTube(limb, hip, knee, foot, LegThickness, LegFill, SortingLayers.LimbBack, order, fill);
            // 신발: 발목에서 바라보는 쪽으로 조금 나간 캡슐. 내딛는 동안 발끝이 들린다.
            var rotation = Quaternion.Euler(0f, 0f, toe);
            var center = (Vector2)(rotation * new Vector3(FootForward * facing, 0f, 0f)) + foot;
            limb.End.transform.position = new Vector3(center.x, center.y, 0f);
            limb.End.transform.rotation = rotation;
        }

        static void DrawTube(in Limb limb, Vector2 root, Vector2 joint, Vector2 end, float thickness, float fillThickness, string layer, int order, Color fill)
        {
            Place(limb.Upper, root, joint, thickness, layer, order);
            Place(limb.Lower, joint, end, thickness, layer, order);
            Place(limb.UpperFill, root, joint, fillThickness, layer, order + 1);
            Place(limb.LowerFill, joint, end, fillThickness, layer, order + 1);
            limb.UpperFill.color = limb.LowerFill.color = fill;
            limb.End.sortingLayerName = layer;
            limb.End.sortingOrder = order + 2;
        }

        /// <summary>캡슐 스프라이트의 9-슬라이스 테두리 합(위+아래). 이보다 가는 관은 이 굵기로 그려 줄여야 둥근 끝이 유지된다.</summary>
        const float CapsuleBorder = 0.13f;

        static void Place(SpriteRenderer sr, Vector2 a, Vector2 b, float thickness, string layer, int order)
        {
            Vector2 d = b - a;
            float length = d.magnitude;
            sr.transform.position = new Vector3((a.x + b.x) * 0.5f, (a.y + b.y) * 0.5f, 0f);
            sr.transform.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
            float k = Mathf.Min(1f, thickness / CapsuleBorder);
            sr.transform.localScale = new Vector3(k, k, 1f);
            sr.size = new Vector2(length + thickness, thickness) / k;
            sr.sortingLayerName = layer;
            sr.sortingOrder = order;
        }
    }
}
