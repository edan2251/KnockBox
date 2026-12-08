using Knockbox.Simulation;
using UnityEngine;

namespace Knockbox.Presentation
{
    /// <summary>
    /// 파이터 그리기(05-presentation.md 1~4절): 둥근 몸 + 잉크 외곽선 + 평면 그림자, 눈, 팔다리,
    /// 스프링 몸 변형과 기울기, 대시 잔상. 직전 상태와 현재 상태를 보간해서 그린다.
    /// 전투: 흰색 번쩍임, 히트스탑 중 떨림(이때는 보간하지 않고 몸 변형도 멈춘다), 피격 경직 중 구르는 회전,
    /// 찡그린 눈, 공격 단계에 맞춘 주먹 팔, 가드 때 몸 앞에 교차한 팔, 패링 구간의 밝은 외곽선.
    /// 모드 A: 충전은 납작해지며 떨리고 단계마다 외곽선이 밝아지며 눈이 가늘어진다. 돌진은 위력에 비례하는 잔상을 남기고,
    /// 위력 6 이상이면 hazard 외곽선, 팔을 진행 방향으로 뻗는다.
    /// 모드 B: 앞손이 연출 전용 무기를 쥔다. 활성 틱에는 손잡이를 첫 판정 원, 무기 끝을 마지막 판정 원 중심에 맞춰
    /// 무기 끝의 궤적이 시뮬레이션 판정과 일치한다. 시작·후딜은 휴식 자세와 첫·끝 키프레임 사이를 보간한다.
    /// 잡기: 두 팔을 잡기 상자 쪽으로 뻗고, 붙잡는 동안 손이 상대 몸에 붙는다. 던져진 쪽은 구르며 잔상을 남긴다.
    /// 시간은 시뮬레이션 시간으로 받는다(dt). 그래서 캡처와 실제 플레이가 같은 모습이 된다.
    /// </summary>
    public sealed class FighterView : MonoBehaviour
    {
        /// <summary>머리 위 표시(HUD·사건 위치)의 기준점: 충돌 상자 중심보다 이만큼 위(월드). 몸 윗면은 이 점에서 예전과 같은 거리에 있다.</summary>
        public const float VisualLift = 0.2f;
        // 2026-11-23 리워크 1단계 시안. Pose의 원점은 충돌 상자 바닥 가운데(지면)이며 아래 값은 그림 단위(× 몸 크기 비율)다.
        // 몸은 예전과 같은 정사각 둥근 상자(2026-11-23 사용자 요청)를 0.9로 조금 줄여 아래로 다리 0.25가 드러나게 한다.
        // 몸 윗면 높이(1.15)는 예전과 같아 머리 위 이름·체력·표식 자리가 그대로다(VisualLift는 HUD 기준점으로 유지).
        const float GroundToCenter = 0.45f;
        const float BodyWidth = 0.90f;
        /// <summary>슬라임 몸의 눈 크기(월드, 두 선수 공통). P1의 기존 둥근 점 눈과 같다. UI 초상도 슬라임이면 이 눈을 쓴다.</summary>
        public static readonly Vector2 SlimeEyeSize = new Vector2(0.16f, 0.16f);
        const float BodyHeight = 0.90f;
        const float BodyCenterY = 0.70f;
        const float OutlinePad = 0.12f;
        const float EyeY = BodyCenterY + 0.10f;
        static readonly Vector2 Hip = new Vector2(0.2f, 0.31f);
        static readonly Vector2 Shoulder = new Vector2(0.43f, 0.82f);
        /// <summary>잡기 자세(리워크 2단계): 몸 가장자리(조준 방향)에서 손 묶음까지 더 내미는 거리(자세 → 잡기 활성), 두 손 사이 반 간격, 몸이 조준 쪽으로 기우는 각도(그림 단위·도).</summary>
        const float GripReachReady = 0.14f;
        const float GripReachFull = 0.32f;
        const float GripSpread = 0.17f;
        const float GripLean = 7f;
        /// <summary>팔 벌리기(받아내기 자세 시안)의 어깨 기준 손 위치(그림 단위).</summary>
        static readonly Vector2 OpenHand = new Vector2(0.50f, 0.16f);
        /// <summary>몸 그림을 숨겼는지(3D 시험 외형이 대신 그림). 잔상도 켜지 않는다.</summary>
        bool bodyHidden;
        /// <summary>그림을 돌리는 중력 각도(도). 시뮬레이션 GravityDir × 90을 부드럽게 따라간다.</summary>
        float gravityAngle;
        const float MaxTiltDegrees = 8f;
        /// <summary>체중 이동: 디딘 발 쪽으로 몸이 옮겨 가는 비율과 한도, 그쪽으로 기우는 각도(도/그림 단위).</summary>
        const float SupportFollow = 0.3f;
        const float SupportLimit = 0.05f;
        const float SupportLean = 9f;
        /// <summary>관성: 가속하면 몸이 뒤에 남고 멈추면 앞으로 쏠렸다 돌아온다(그림 단위 / 가속도). 덜 감쇠된 스프링이라 한 번 흔들린다.</summary>
        const float InertiaShift = 0.0008f;
        const float InertiaLimit = 0.07f;
        const float SwayStiffness = 220f;
        const float SwayDamping = 13f;
        /// <summary>발을 내딛는 동안 몸이 들리는 높이(그림 단위).</summary>
        const float StepBob = 0.03f;
        /// <summary>
        /// 몸 찌그러짐(착지·점프·충전·피격·속도 늘어남)을 그릴 때의 비율. 2026-11-23 사용자 의견("찌그러지니까 안 예쁘다")으로
        /// 예전 변형의 35%만 보인다. 스프링 계산은 그대로이고 그림만 줄인다. 1이면 예전과 같다.
        /// </summary>
        const float DeformScale = 0.35f;
        /// <summary>팔을 들면 몸이 따라 들리는 높이. 팔은 빠른 스프링, 몸은 느린 스프링이라 팔이 먼저 가고 몸이 따라온다. 몸 모양은 늘리지 않는다.</summary>
        const float RaiseLift = 0.04f;
        /// <summary>벽에 닿아 있을 때 몸 그림을 벽에서 떼는 거리(그림 1.12와 충돌 0.9의 차이만큼).</summary>
        const float WallClearance = 0.11f;
        // 착지 찌그러짐이 3프레임쯤에 처음 1로 돌아오고 8프레임 안팎에 거의 가라앉는 값.
        const float SpringStiffness = 900f;
        const float SpringDamping = 21f;
        const int GhostCount = 12;
        const int DashGhosts = 3;
        const float GhostLife = 0.25f;
        const float GhostAlpha = 0.4f;
        const float GhostInterval = 0.045f;
        /// <summary>돌진 잔상 간격과 길이(수명 = 기본 + 위력 × 비율).</summary>
        const float TrailInterval = 0.025f;
        const float TrailLifeBase = 0.06f;
        const float TrailLifePerPower = 0.011f;
        /// <summary>충전 2·3단계가 시작되는 충전 틱 비율.</summary>
        const float ChargeStage2 = 1f / 3f;
        /// <summary>피격 경직 중 회전 속도(도/초)를 속력에 곱하는 값.</summary>
        const float SpinPerSpeed = 38f;

        int index;
        PaletteAsset palette;
        [SerializeField] Transform pose;
        [SerializeField] SpriteRenderer body;
        [SerializeField] SpriteRenderer glow;
        const float GlowSize = 2.4f;
        const float BodyGlowAlpha = 0.16f;
        [SerializeField] SpriteRenderer outline;
        [SerializeField] SpriteRenderer[] eyes = new SpriteRenderer[2];
        [SerializeField] SpriteRenderer[] ghosts = new SpriteRenderer[GhostCount];
        readonly float[] ghostAge = new float[GhostCount];
        readonly float[] ghostLife = new float[GhostCount];
        // 포획 돌진(돌진 잡기, 2026-12-08 연출 피드백): 그 동안 남긴 잔상은 잡기 색(gripReady)으로 물들여 공격 돌진과 구분한다.
        readonly bool[] ghostGrab = new bool[GhostCount];
        const float CaptureGhostTint = .6f;
        [SerializeField] LimbRig rig;

        Vector2 scale = Vector2.one;
        Vector2 scaleVelocity;
        bool holdImpulseFrame;
        float tilt;
        float wallShift;
        float blinkIn;
        float blinkLeft;
        float ghostEmitLeft;
        float ghostEmitTimer;
        int ghostNext;
        FxRandom random;
        Vector2 eyeSize;
        float flashLeft;
        float outlineFlashLeft;
        float shake;
        float spin;
        float wobbleTime;
        float trailTimer;
        float celebrateTime;
        bool shattered;
        float sway, swayVelocity;
        float armsOpen, armsOpenVelocity;
        float raise, raiseVelocity, raiseTarget;
        /// <summary>잡기 자세의 손 방향(조준을 빠르게 따라감)과 뻗은 정도(스프링). 손이 먼저, 몸통 기울기는 느리게 따라온다.</summary>
        Vector2 gripAim = Vector2.right;
        float gripReach, gripReachVelocity;
        /// <summary>정사각 슬라임 몸(슬라임 조작 경기). 켜져 있으면 몸·외곽선·눈 스프라이트와 팔다리 대신 이 윤곽을 그린다.</summary>
        SlimeBodyView slime;
        bool slimeActive;
        /// <summary>이번 프레임 Render가 정한 연출 오프셋(떨림·기쁨 점프)과 순간 변형(착지·피격·출발). 슬라임 윤곽에 넘긴다.</summary>
        Vector2 slimeOffset, slimeDeform = Vector2.one;
        /// <summary>UpdateEyes가 정한 눈 뜬 정도와 찡그림(슬라임 눈에 그대로 쓴다).</summary>
        float slimeEyeOpen = 1f;
        bool slimeEyeHurt;
        float slimeEyeHide;
        float shownGlowBoost;
        /// <summary>
        /// 잡힌 표시(2026-12-06 사용자 결정): 0 = 평소, 1 = 잡힘. 잡혀 있는 동안 몸 채도가 살짝 빠지고, 검은 외곽선이 잡은 선수 색으로 바뀐다
        /// (따로 띠를 더 그리지 않는다). 잡힐 때·던져지거나 놓일 때 모두 부드럽게 바뀐다(표시 전용, 시뮬레이션은 읽기만 한다).
        /// </summary>
        float heldMark;
        Color heldMarkColor;
        /// <summary>잡힌 표시가 다 나타나는 시간과 사라지는 시간(초).</summary>
        const float HeldMarkIn = .12f, HeldMarkOut = .22f;
        /// <summary>잡혀 있을 때 몸 색에서 빼는 채도 비율(밝기는 그대로).</summary>
        const float HeldDesaturation = .4f;
        /// <summary>
        /// 잡기 자세에 들어가면 외곽선을 연두색으로 밝힌다. 짧게 누르면 한 번 밝아졌다가
        /// 원래 색으로 돌아오고, 자세를 유지하는 동안에는 같은 연두색의 명도가 오르내린다.
        /// </summary>
        float gripFlashLeft;
        public const float GripFlashHold = .12f, GripFlashFade = .2f, GripFlashSeconds = GripFlashHold + GripFlashFade;

        /// <summary>
        /// 눈을 보이는 정도(표시 전용, 2026-12-02 연습 상대). 0이면 눈 없음(맞아도 찡그린 눈을 그리지 않는다), 1이면 평소,
        /// 1보다 크면 깨어나는 순간 크게 뜬 눈. 기본 1.
        /// </summary>
        public float EyeShow { get; set; } = 1f;
        /// <summary>몸 아래부터 RiseColor로 물든 높이(0~1, 표시 전용). 후광도 같은 비율로 그 색에 가까워진다. 기본 0.</summary>
        public float Rise { get; set; }
        public Color RiseColor { get; set; }
        /// <summary>몸 뒤 후광을 키우고 밝히는 정도(0~1, 표시 전용). 연습 상대가 물드는 동안 차오른다. 기본 0.</summary>
        public float GlowBoost { get; set; }

        /// <summary>몸을 위로 한 번 늘였다 되돌린다(표시 전용, 연습 상대가 깨어날 때 출렁임).</summary>
        public void Pulse(float amount) => Impulse(new Vec2(0f, 1f), amount);

        public LimbRig Rig => rig;
        /// <summary>슬라임 몸으로 그리는 중인지.</summary>
        public bool SlimeActive => slimeActive;
        /// <summary>슬라임 윤곽(켜진 적이 없으면 null). 검사용.</summary>
        public SlimeBodyView Slime => slime;

        /// <summary>
        /// 슬라임 몸으로 그릴지 정한다(MatchPresenter가 매 프레임 설정을 보고 부른다). 끄면 기존 몸·팔다리 그림으로 돌아간다.
        /// </summary>
        public void SetSlime(bool value)
        {
            if (slimeActive == value)
                return;
            slimeActive = value;
            if (value)
            {
                // 슬라임은 두 선수 모두 P1의 둥근 점 눈(2026-11-27 사용자 결정). 몸 반폭 비율로 옮긴다.
                slime ??= new SlimeBodyView(transform, body, outline, SlimeEyeSize / BodyWidth, 0.17f * 2f / BodyWidth);
                slime.Reset();
                return;
            }
            slime.Show(false);
            slime.Reset();
            body.enabled = outline.enabled = !bodyHidden;
            foreach (var eye in eyes) eye.enabled = !bodyHidden;
            rig.gameObject.SetActive(!shattered);
        }

        /// <summary>
        /// 슬라임 몸 한 프레임. Render 뒤에 부른다(상대 상태·맞닿은 거리가 필요하다). 시뮬레이션 상태는 읽기만 한다.
        /// </summary>
        /// <param name="contactDelta">상대 그림 위치 − 내 그림 위치(붙잡기 이음면).</param>
        /// <param name="movement">이번 틱에 시뮬레이션이 받은 이 선수의 입력(벽·바닥을 누르는 의도, 표시 전용).</param>
        /// <param name="carry">손에 든 파편의 위치(몸 중심 기준, 없으면 0).</param>
        /// <param name="fragmentPull">조준 방향에 이번 프레임의 파편 당김 정도를 곱한 값.</param>
        public void RenderSlime(in FighterState self, in FighterState other, float dt, SimConfig config, Vector2 contactDelta, in InputFrame movement,
            Vector2 carry = default, Vector2 fragmentPull = default)
        {
            if (!slimeActive)
                return;
            body.enabled = outline.enabled = false;
            foreach (var eye in eyes) eye.enabled = false;
            rig.gameObject.SetActive(false);
            bool visible = !shattered && !bodyHidden;
            slime.Show(visible);
            if (!visible)
                return;
            // 몸 색은 기존 캐릭터와 같은 규칙(UpdateColors: 번쩍임·KO·평소)을 그대로 쓴다.
            var style = new SlimeLook
            {
                Open = slimeEyeOpen,
                Wide = 1f,
                Hurt = slimeEyeHurt,
                Gaze = LookTarget.HasValue ? LookTarget.Value - (Vector2)transform.position : Vector2.zero,
                Cursor = CursorTarget.HasValue ? CursorTarget.Value - (Vector2)transform.position : Vector2.zero,
                Lean = stageLean,
                Carry = carry,
                FragmentPull = fragmentPull,
                EyeHide = slimeEyeHide,
                Rise = Rise,
                RiseColor = RiseColor,
            };
            slime.Render(transform.localPosition, self, other, self.HitstopTicks > 0 ? 0f : dt, config,
                body.color, outline.color, palette.ink, contactDelta, movement, spin, slimeDeform, slimeOffset, style);
        }

        void OnDestroy() => slime?.Dispose();
        public Vector2 BodyScale => scale;
        public SpriteRenderer Body => body;
        /// <summary>몸 그림의 월드 중심(떨림·변형 포함).</summary>
        public Vector2 BodyCenter => body.transform.position;

        /// <summary>그림자 윤곽 점 수의 최대값(슬라임 외곽선 고리).</summary>
        public const int ShadowOutlineCapacity = SlimeBodyView.ContourCount;
        /// <summary>스프라이트 몸 그림자의 모서리 둥글기(외곽선 반폭 비율)와 모서리마다 넣는 점 수.</summary>
        const float ShadowCornerRatio = .3f;
        const int ShadowCornerSteps = 4;

        /// <summary>
        /// 그림자를 드리울 몸 윤곽(월드 좌표, 볼록에 가까운 고리). 슬라임이면 실제 바깥 외곽선, 아니면 몸 외곽선 둥근 상자를 Pose 변형 그대로 근사한다.
        /// 깨진(KO 파편) 몸이나 숨은 슬라임은 0을 돌려 그림자를 드리우지 않는다. 2026-11-28: 예전에는 충돌 상자보다 큰 정사각형을 원점에 세워
        /// 둥근 모서리 밖으로 그림자 끝이 삐져나왔다.
        /// </summary>
        public int ShadowOutline(Vector2[] buffer)
        {
            if (shattered || buffer == null) return 0;
            if (slimeActive) return slime != null ? slime.CopyOutline(buffer) : 0;
            int count = 4 * ShadowCornerSteps;
            if (buffer.Length < count) return 0;
            float hx = (BodyWidth + OutlinePad) * .5f, hy = (BodyHeight + OutlinePad) * .5f;
            float r = Mathf.Min(hx, hy) * ShadowCornerRatio;
            int n = 0;
            for (int corner = 0; corner < 4; corner++)
            {
                float sx = corner == 0 || corner == 3 ? 1f : -1f, sy = corner < 2 ? 1f : -1f;
                var c = new Vector2(sx * (hx - r), BodyCenterY + sy * (hy - r));
                for (int s = 0; s < ShadowCornerSteps; s++)
                {
                    float a = (corner + s / (float)(ShadowCornerSteps - 1)) * Mathf.PI * .5f;
                    buffer[n++] = pose.TransformPoint(new Vector3(c.x + Mathf.Cos(a) * r, c.y + Mathf.Sin(a) * r, 0f));
                }
            }
            return n;
        }

        /// <summary>KO 파편으로 깨진 동안 몸과 팔다리를 숨긴다.</summary>
        public void SetShattered(bool value)
        {
            shattered = value;
            pose.gameObject.SetActive(!value);
            rig.gameObject.SetActive(!value);
        }

        public bool Shattered => shattered;

        /// <summary>이긴 쪽이 통통 튀며 기뻐한다(KO 연출, 연출 전용 오프셋).</summary>
        public bool Celebrating { get; set; }

        /// <summary>
        /// 표시 전용 대기 연출(카드 선택 무대): 바라볼 월드 지점, 기울기(도, 양수는 반시계), 숨쉬기 크기(세로 비율).
        /// 시뮬레이션 상태가 아니며 ResetPose에서 지운다.
        /// </summary>
        public Vector2? LookTarget { get; set; }
        /// <summary>
        /// 표시 전용 마우스 커서 지점(메뉴 화면 공간: 게임 시작·코드로 참가·옵션). 입력 조준이 잠긴 동안에도 경기처럼 눈이 커서를 따라간다.
        /// LookTarget과 달리 몸을 기울이지 않는다. ResetPose에서 지운다.
        /// </summary>
        public Vector2? CursorTarget { get; set; }
        public float StageLean { get; set; }
        public float StageBreath { get; set; }
        float stageLean, breathTime;
        Vector2 look;

        /// <summary>몸 전체 흰색 번쩍임(초).</summary>
        public void Flash(float duration) => flashLeft = Mathf.Max(flashLeft, duration);

        /// <summary>외곽선만 번쩍임(클래시).</summary>
        public void FlashOutline(float duration) => outlineFlashLeft = Mathf.Max(outlineFlashLeft, duration);

        public void Setup(int fighter, PaletteAsset paletteAsset, ShapeLibrary shapes)
        {
            index = fighter;
            palette = paletteAsset;
            random = new FxRandom(0x9E37u + (uint)fighter * 7919u);
            blinkIn = random.Range(1.5f, 3.5f);

            if (pose == null)
            {
            pose = new GameObject("Pose").transform;
            pose.SetParent(transform, false);

            // 몸 둘레의 은은한 빛 번짐(08 5절 "캐릭터 몸의 밝은 부분 정도만 살짝"): 지형 뒤가 아니라 팔다리 뒤에 둔다.
            glow = ShapeLibrary.Create(pose, "Glow", shapes.SoftCircle, SortingLayers.LimbBack, -20, palette.FighterBody(fighter));
            outline = ShapeLibrary.CreateSliced(pose, "Outline", shapes.RoundedOutline, SortingLayers.Fighter, 0, palette.ink);
            body = ShapeLibrary.CreateSliced(pose, "Body", shapes.RoundedBody, SortingLayers.Fighter, 1, palette.FighterBody(fighter));

            // 모양으로도 구분: P1은 둥근 점, P2는 가로로 긴 캡슐.
            for (int i = 0; i < 2; i++)
            {
                eyes[i] = fighter == 0
                    ? ShapeLibrary.Create(pose, $"Eye{i}", shapes.Circle, SortingLayers.Fighter, 2, palette.ink)
                    : ShapeLibrary.CreateSliced(pose, $"Eye{i}", shapes.EyeCapsule, SortingLayers.Fighter, 2, palette.ink);
            }

            }
            // 저장된 부품(Main의 Fighter_1·2)도 같은 배치를 쓴다: Pose 원점은 지면, 몸은 그 위 BodyCenterY.
            pose.localPosition = new Vector3(0f, -GroundToCenter, 0f);
            glow.transform.localPosition = outline.transform.localPosition = body.transform.localPosition = new Vector3(0f, BodyCenterY, 0f);
            ShapeLibrary.SetSize(glow, GlowSize, GlowSize);
            ShapeLibrary.SetSize(outline, BodyWidth + OutlinePad, BodyHeight + OutlinePad);
            ShapeLibrary.SetSize(body, BodyWidth, BodyHeight);
            eyeSize = fighter == 0 ? new Vector2(0.16f, 0.16f) : new Vector2(0.24f, 0.1f);
            for (int i = 0; i < 2; i++)
            {
                eyes[i].transform.localPosition = new Vector3(i == 0 ? -0.17f : 0.17f, EyeY, 0f);
                ShapeLibrary.SetSize(eyes[i], eyeSize.x, eyeSize.y);
            }
            glow.sprite = Application.isPlaying ? shapes.SoftCircle : shapes.Circle;
            for (int i = 0; i < GhostCount; i++)
            {
                // 잔상은 팔다리보다도 뒤에 그린다.
                if(ghosts[i] == null) ghosts[i] = ShapeLibrary.CreateSliced(transform.parent, $"Ghost{fighter}_{i}", shapes.RoundedBody, SortingLayers.LimbBack, -10, palette.FighterBody(fighter));
                ShapeLibrary.SetSize(ghosts[i], BodyWidth, BodyHeight);
                ghosts[i].enabled = false;
                ghostAge[i] = ghostLife[i] = GhostLife;
            }

            if(rig == null) rig = new GameObject("Limbs").AddComponent<LimbRig>();
            rig.transform.SetParent(transform, false);
            rig.Setup(shapes, palette.ink, palette.FighterBody(fighter), palette.FighterShade(fighter));

        }

        /// <summary>몸 그림(스프라이트·팔다리)을 보이거나 숨긴다. 3D 시험 외형이 이 파이터를 대신 그릴 때 숨긴다(CR-004).</summary>
        public void SetBodyVisible(bool visible)
        {
            bodyHidden = !visible;
            foreach (var r in GetComponentsInChildren<Renderer>(true))
                r.enabled = visible;
        }

        /// <summary>순간 이동 뒤(라운드·시나리오 시작) 변형과 발 위치를 처음 상태로.</summary>
        public void ResetPose()
        {
            scale = Vector2.one;
            scaleVelocity = Vector2.zero;
            tilt = 0f;
            wallShift = 0f;
            ghostEmitLeft = 0f;
            flashLeft = 0f;
            outlineFlashLeft = 0f;
            shake = 0f;
            spin = 0f;
            trailTimer = 0f;
            celebrateTime = 0f;
            Celebrating = false;
            LookTarget = null;
            CursorTarget = null;
            StageLean = stageLean = 0f;
            StageBreath = breathTime = 0f;
            look = Vector2.zero;
            sway = swayVelocity = 0f;
            armsOpen = armsOpenVelocity = 0f;
            raise = raiseVelocity = 0f;
            gripReach = gripReachVelocity = 0f;
            gripAim = Vector2.right;
            heldMark = 0f;
            gripFlashLeft = 0f;
            SetShattered(false);
            for (int i = 0; i < GhostCount; i++)
            {
                ghostAge[i] = ghostLife[i] = GhostLife;
                ghosts[i].enabled = false;
            }
            rig.ResetPose();
            slime?.Reset();
            slimeOffset = Vector2.zero;
            slimeDeform = Vector2.one;
        }

        public void OnEvent(in SimEvent e)
        {
            if (slimeActive)
                slime.OnMovementEvent(e);
            switch (e.Type)
            {
                case SimEventType.Land:
                    // 착지: 가로 1.3 × 세로 0.7에서 튕기며 복원(세게 떨어질수록 조금 더).
                    float impact = Mathf.Clamp01(e.Strength / 30f);
                    scale = new Vector2(Mathf.Lerp(1.12f, 1.3f, impact), Mathf.Lerp(0.88f, 0.7f, impact));
                    scaleVelocity = Vector2.zero;
                    holdImpulseFrame = true;
                    break;
                case SimEventType.Jump:
                case SimEventType.AirJump:
                case SimEventType.WallJump:
                    scale = new Vector2(0.8f, 1.25f);
                    scaleVelocity = Vector2.zero;
                    holdImpulseFrame = true;
                    break;
                case SimEventType.Dash:
                    ghostEmitLeft = DashGhosts;
                    ghostEmitTimer = 0f;
                    break;
                case SimEventType.LungeStart:
                    scale = new Vector2(1.25f, 0.82f);
                    scaleVelocity = Vector2.zero;
                    holdImpulseFrame = true;
                    trailTimer = 0f;
                    break;
                case SimEventType.Hit:
                    // 맞은 쪽: 4프레임 흰색, 히트스탑 동안 데미지에 비례해 떨림, 넉백 방향으로 찌그러짐.
                    Flash(4f / 60f);
                    shake = Mathf.Max(shake, Mathf.Min(0.035f + e.Strength * 0.004f, 0.12f));
                    Impulse(e.Direction, 0.25f);
                    break;
                case SimEventType.GrabStart when e.Strength >= 1f:
                    // 잡기 자세에 들어감(리워크 조작): 입력이 받아들여졌음을 바깥 외곽선 연두 번쩍임으로 보인다.
                    gripFlashLeft = GripFlashSeconds;
                    break;
                case SimEventType.ConnectorBreak:
                    // 연결 상자를 깬 쪽이 충격 방향으로 짧게 눌렸다 복귀한다. 위치·공격 틱은 그대로다.
                    Impulse(e.Direction, -.18f);
                    FlashOutline(4f / 60f);
                    break;
                case SimEventType.WallSplat:
                    // 부딪힌 면에 납작하게 붙는다.
                    Flash(4f / 60f);
                    shake = Mathf.Max(shake, 0.09f);
                    Impulse(new Vec2(e.Direction.Y, e.Direction.X), 0.35f);
                    break;
                case SimEventType.KO:
                    Flash(6f / 60f);
                    shake = Mathf.Max(shake, 0.12f);
                    break;
                case SimEventType.Grab:
                    // 손이 붙는 순간 짧은 번쩍임(붙잡힌 쪽).
                    Flash(2f / 60f);
                    break;
                case SimEventType.BoundaryHit:
                    // 닿은 면에 몸이 눌리고 강한 경계 충돌이면 짧게 번쩍인다.
                    if (e.IsStrongBoundaryHit) Flash(3f / 60f);
                    Impulse(new Vec2(e.Direction.Y, e.Direction.X), e.IsStrongBoundaryHit ? 0.32f : 0.18f);
                    break;
                case SimEventType.FragmentSmash:
                    // 떨어진 조각을 부숨(2026-11-26): 피해 없이 진행 방향으로 살짝 눌리는 타격감.
                    shake = Mathf.Max(shake, 0.035f);
                    Impulse(e.Direction, 0.2f);
                    break;
                case SimEventType.Throw:
                    Impulse(e.Direction, 0.3f);
                    trailTimer = 0f;
                    break;
                case SimEventType.ThrowBlink when e.Strength > 0f:
                    // 투척 점멸 도착(2026-12-09): 날아온 방향(출발 → 도착)으로 늘었다가 튕기며 자리 잡는다. Direction은 출발 - 도착이다.
                    Impulse(new Vec2(-e.Direction.X, -e.Direction.Y), 0.32f);
                    break;
            }
        }

        /// <summary>direction 쪽으로 늘어나고 옆으로 줄어드는 변형을 이번 프레임에 그대로 보여 준다.</summary>
        void Impulse(Vec2 direction, float amount)
        {
            bool horizontal = Mathf.Abs(direction.X) >= Mathf.Abs(direction.Y);
            scale = horizontal ? new Vector2(1f + amount, 1f - amount * 0.8f) : new Vector2(1f - amount * 0.8f, 1f + amount);
            scaleVelocity = Vector2.zero;
            holdImpulseFrame = true;
        }

        public void Render(in FighterState previous, in FighterState current, float alpha, float dt, ArenaDef arena, SimConfig config)
        {
            // 히트스탑 중에는 보간하지 않고 멈춘 순간을 그대로 보여 준다.
            bool frozen = current.HitstopTicks > 0;
            if (frozen)
                alpha = 1f;
            else
                shake = 0f;
            var position = new Vector2(
                Mathf.LerpUnclamped(previous.Position.X, current.Position.X, alpha),
                Mathf.LerpUnclamped(previous.Position.Y, current.Position.Y, alpha));
            transform.localPosition = new Vector3(position.x, position.y, 0f);

            if (!frozen)
            {
                UpdateSquash(current, dt, config);
                UpdateTilt(current, dt, config);
                UpdateSpin(current, dt);
            }
            // 벽에 붙으면 몸 그림만 살짝 떼어 외곽선이 벽에 묻히지 않게 한다(시뮬레이션 위치는 그대로).
            float wallTarget = current.WallSide != 0 && current.Action != ActionState.Hitstun ? -current.WallSide * WallClearance : 0f;
            wallShift = Mathf.Lerp(wallShift, wallTarget, 1f - Mathf.Exp(-30f * dt));
            // 히트스탑 떨림, 또는 충전이 쌓일수록 커지는 떨림.
            float tremble = shake;
            if (!frozen && Charging(current, config) && dt > 0f)
                tremble = 0.008f + 0.022f * ChargeProgress(current, config);
            var jitter = tremble > 0f ? new Vector2(random.Range(-1f, 1f), random.Range(-1f, 1f)) * tremble : Vector2.zero;
            // 이긴 쪽 기쁨: 제자리에서 통통 튄다.
            float hop = 0f;
            if (Celebrating)
            {
                celebrateTime += dt;
                hop = Mathf.Abs(Mathf.Sin(celebrateTime * 9f)) * 0.45f;
            }
            // 몸 크기(CR-004: 0.72면 0.8배)와 중력 방향(거미식 표면 이동: 발이 붙은 면 쪽)으로 그림 전체를 맞춘다.
            float size = config.Movement.BodySize / 0.9f;
            float up = current.GravityDir * 90f;
            gravityAngle = Mathf.LerpAngle(gravityAngle, up, frozen ? 0f : 1f - Mathf.Exp(-25f * dt));
            if (!frozen && dt > 0f)
                UpdateBodyFollow(previous, current, size, dt);
            stageLean = Mathf.Lerp(stageLean, StageLean, 1f - Mathf.Exp(-8f * dt));
            float breath = 0f;
            if (StageBreath > 0f)
            {
                breathTime += dt;
                breath = Mathf.Sin(breathTime * Mathf.PI * 2f / 2.6f) * StageBreath;
            }
            var shown = Vector2.one + (scale - Vector2.one) * DeformScale;
            // 슬라임 몸: 떨림(충전·히트스탑)·기쁨 점프와 순간 변형을 윤곽 쪽에 그대로 넘긴다(위치·판정은 그대로).
            slimeOffset = new Vector2(jitter.x, jitter.y + hop) * size;
            slimeDeform = new Vector2(shown.x * (1f - breath * .5f), shown.y * (1f + breath));
            var poseScale = new Vector3(shown.x * size * (1f - breath * .5f), shown.y * size * (1f + breath), 1f);
            // Pose 원점은 지면(충돌 상자 바닥 가운데)이라 착지·충전 찌그러짐과 기울기가 발에서 시작한다.
            // 체중 이동(sway)은 디딘 발 쪽·관성 쪽으로 몸을 옮기고, 내딛는 동안 몸이 살짝 들린다.
            float lift = (rig.StepLift * StepBob + raise * RaiseLift) * size;
            var gravity = Quaternion.Euler(0f, 0f, gravityAngle);
            var ground = gravity * new Vector3(wallShift + jitter.x + sway * size, (-GroundToCenter + jitter.y + hop) * size + lift, 0f);
            float baseAngle = gravityAngle + tilt + stageLean;
            var rotation = Quaternion.Euler(0f, 0f, baseAngle + spin);
            // 구르기(spin)는 발이 아니라 몸 중심을 축으로 돈다.
            var pivot = new Vector3(0f, BodyCenterY * poseScale.y, 0f);
            pose.localPosition = ground + Quaternion.Euler(0f, 0f, baseAngle) * pivot - rotation * pivot;
            pose.localScale = poseScale;
            pose.localRotation = rotation;

            UpdateColors(current, dt, alpha, config);
            UpdateEyes(current, dt);
            UpdateGhosts(current, dt, config);

            Vector2 hip0 = pose.TransformPoint(new Vector3(-Hip.x, Hip.y, 0f));
            Vector2 hip1 = pose.TransformPoint(new Vector3(Hip.x, Hip.y, 0f));
            // 잡기 자세에서 아래로 손을 내밀면 팔 뿌리를 몸 옆면을 따라 내려 발아래까지 닿게 한다(팔은 몸 뒤에 그려 보이지 않는다).
            bool gripPose = current.Action == ActionState.GripReady || (current.Action == ActionState.Grab && config.Combat.Grip.Enabled);
            float shoulderY = Shoulder.y - (gripPose ? 0.40f * Mathf.Max(0f, -gripAim.y) : 0f);
            Vector2 shoulder0 = pose.TransformPoint(new Vector3(-Shoulder.x, shoulderY, 0f));
            Vector2 shoulder1 = pose.TransformPoint(new Vector3(Shoulder.x, shoulderY, 0f));
            UpdateHandPose(current, position, shoulder0, shoulder1, alpha, size, config);
            rig.UpdateRig(hip0, hip1, shoulder0, shoulder1, position, current, arena, config.HalfBody, size, dt);
            // 다음 프레임의 몸 따라오기 목표: 두 손 목표가 어깨보다 얼마나 들렸는지(서 있을 때만).
            float handRise = ((rig.Hand(0).y + rig.Hand(1).y) - (shoulder0.y + shoulder1.y)) * 0.5f / size;
            raiseTarget = current.Grounded ? Mathf.Clamp01((handRise + 0.30f) / 0.44f) : 0f;
        }

        static Vector2 V(Vec2 v) => new Vector2(v.X, v.Y);

        /// <summary>두 발로 서서 움직이는 중(체중 이동·관성 흔들림·팔 벌리기를 보이는 상태).</summary>
        static bool OnFeet(in FighterState f) => f.Grounded && (f.Action == ActionState.Idle || f.Action == ActionState.Run);

        /// <summary>
        /// 몸통이 발과 팔을 따라오는 스프링들. sway: 디딘 발 쪽 + 관성(가속하면 뒤에 남고 멈추면 앞으로 쏠렸다 돌아옴).
        /// armsOpen: 팔 벌리기(빠름, 살짝 넘침). raise: 팔이 들린 만큼 몸이 들림(느림 → 팔이 먼저, 몸이 나중, 몸 모양은 그대로).
        /// 시뮬레이션 상태를 읽기만 하고 바꾸지 않는다.
        /// </summary>
        void UpdateBodyFollow(in FighterState previous, in FighterState f, float size, float dt)
        {
            float target = 0f;
            bool onFeet = OnFeet(f);
            bool grip = f.Action == ActionState.GripReady || (f.Action == ActionState.Grab && f.AttackDir.X * f.AttackDir.X + f.AttackDir.Y * f.AttackDir.Y > 0f);
            if (onFeet || (grip && f.Grounded))
            {
                float accel = (f.Velocity.X - previous.Velocity.X) * 60f;
                target = Mathf.Clamp(-accel * InertiaShift, -InertiaLimit, InertiaLimit)
                    + Mathf.Clamp(rig.SupportShift / size * SupportFollow, -SupportLimit, SupportLimit);
            }
            // 잡기 자세·잡기: 손은 조준을 빠르게 따라가고(gripAim), 뻗는 정도는 살짝 넘치는 스프링. 몸은 조준 쪽 앞발에 무게를 싣는다.
            float reachTarget = 0f;
            if (grip)
            {
                var aim = new Vector2(f.AttackDir.X, f.AttackDir.Y);
                if (aim.sqrMagnitude < 1e-6f) aim = new Vector2(f.Facing, 0f);
                aim.Normalize();
                gripAim = Vector2.Lerp(gripAim, aim, 1f - Mathf.Exp(-28f * dt)).normalized;
                reachTarget = f.Action == ActionState.GripReady ? GripReachReady : GripReachFull;
                if (f.Grounded)
                    target += gripAim.x * 0.05f;
            }
            const float open = 0f;
            int steps = Mathf.Clamp(Mathf.CeilToInt(dt / (1f / 240f)), 1, 16);
            float h = dt / steps;
            for (int i = 0; i < steps; i++)
            {
                swayVelocity += ((target - sway) * SwayStiffness - swayVelocity * SwayDamping) * h;
                sway += swayVelocity * h;
                armsOpenVelocity += ((open - armsOpen) * 380f - armsOpenVelocity * 22f) * h;
                armsOpen += armsOpenVelocity * h;
                raiseVelocity += ((raiseTarget - raise) * 90f - raiseVelocity * 12f) * h;
                raise += raiseVelocity * h;
                gripReachVelocity += ((reachTarget - gripReach) * 520f - gripReachVelocity * 26f) * h;
                gripReach += gripReachVelocity * h;
            }
            // 팔 벌리기·잡기 자세에서는 발을 한 발씩 넓게 고쳐 디뎌 버틴다.
            rig.StanceWiden = 1f + 0.45f * open + (grip && f.Grounded ? 0.3f : 0f);
        }

        static float ChargeProgress(in FighterState f, SimConfig config)
        {
            // 리워크 박치기 단계(2026-11-24): 1단부터 3단까지 몸이 점점 낮아지고 떨린다(3단에서 가장 낮음).
            ref readonly var g = ref config.Combat.Grip;
            if (g.Enabled)
                return Mathf.Clamp01((f.ActionTick - g.Stage1Ticks) / (float)Mathf.Max(1, g.Stage3Ticks - g.Stage1Ticks));
            return Mathf.Clamp01(FighterCombat.ChargeTicks(f, config) / (float)config.Combat.Charge.FullChargeTicks);
        }

        /// <summary>충전 연출을 보일지. 몸 폼은 실제 돌진 가능한 최소 충전에 닿으면 눌리고 색이 바뀐다.</summary>
        static bool Charging(in FighterState f, SimConfig config) =>
            f.Action == ActionState.Charge && FighterCombat.IsLungeReady(f, config);

        /// <summary>충전 단계 1~3: 1/3 전, 최대 충전 전, 최대 충전.</summary>
        public static int ChargeStage(in FighterState f, SimConfig config)
        {
            // 리워크 조작: 외곽선 단계가 실제 출발 단계(1·2·3단)와 같다.
            if (config.Combat.Grip.Enabled)
                return Mathf.Max(1, FighterCombat.LungeStage(f, config));
            float k = ChargeProgress(f, config);
            return k >= 1f ? 3 : k >= ChargeStage2 ? 2 : 1;
        }

        /// <summary>코드 참가 미리보기. 다음 Render에서 실제 슬롯 색으로 복원된다.</summary>
        /// <summary>눈 뜬 정도의 상한(0~1, 표시 전용). 옵션에서 효과음을 끄면 미리보기 선수가 눈을 감는다(2026-11-30). 기본 1.</summary>
        public float EyeOpenLimit { get; set; } = 1f;

        public void SetMenuTint(Color color)
        {
            body.color = color;
            glow.color = PaletteAsset.WithAlpha(color, BodyGlowAlpha);
            // 슬라임 몸은 이번 프레임에 이미 그렸으므로(MatchPresenter → 화면 처리 순서) 몸 색만 바로 다시 칠한다.
            if (slimeActive) slime.SetFill(color);
        }

        /// <summary>잡힌 표시의 보이는 정도(0~1, 부드럽게 들어가고 나오는 곡선). 검사용으로도 읽는다.</summary>
        public float HeldShade => heldMark * heldMark * (3f - 2f * heldMark);

        /// <summary>잡기 자세 입력 확인 번쩍임의 세기(처음 GripFlashHold 동안 1, 그 뒤 부드럽게 0으로). 검사용으로도 읽는다.</summary>
        public float GripFlashShade
        {
            get
            {
                float t = Mathf.Clamp01(gripFlashLeft / GripFlashFade);
                return t * t * (3f - 2f * t);
            }
        }

        /// <summary>밝기(HSV 명도)는 두고 채도만 amount 비율만큼 뺀다. 알파는 그대로.</summary>
        public static Color Desaturate(Color color, float amount)
        {
            if (amount <= 0f) return color;
            Color.RGBToHSV(color, out float h, out float s, out float v);
            var result = Color.HSVToRGB(h, s * (1f - Mathf.Clamp01(amount)), v);
            result.a = color.a;
            return result;
        }

        /// <summary>충전 강조 색: 평소 energySoft·energy, 돌진 잡기를 가지면 잡기 색 계열(포획 돌진 외곽선·잔상과 같은 색).</summary>
        void ChargeColors(in FighterState f, SimConfig config, out Color soft, out Color main)
        {
            if (Augments.LungeCaptures(f.Augments, config))
            {
                main = palette.gripReady;
                soft = PaletteAsset.Scaled(palette.gripReady, .8f);
                return;
            }
            soft = palette.energySoft;
            main = palette.energy;
        }

        public static float GripReadyBrightness(float seconds) => .85f + .15f * Mathf.Cos(2f * Mathf.PI * seconds / .7f);

        void UpdateColors(in FighterState f, float dt, float alpha, SimConfig config)
        {
            // 물드는 동안 슬라임 몸은 바탕색 위에 아래부터 새 색을 그리고, 스프라이트 몸(슬라임이 아닌 경기)은 색을 섞는다.
            float rise = Mathf.Clamp01(Rise);
            // 잡힌 표시: 잡혀 있으면 잡은 선수 색을 기억하고(풀린 뒤 사라지는 동안에도 같은 색), 표시 정도를 부드럽게 옮긴다.
            bool heldNow = f.Action == ActionState.Held;
            if (heldNow)
                heldMarkColor = palette.FighterBody(1 - index);
            if (dt > 0f)
                heldMark = Mathf.MoveTowards(heldMark, heldNow ? 1f : 0f, dt / (heldNow ? HeldMarkIn : HeldMarkOut));
            var bodyColor = Desaturate(palette.FighterBody(index), HeldDesaturation * HeldShade);
            var risen = rise > 0f ? Color.Lerp(bodyColor, RiseColor, rise) : bodyColor;
            body.color = flashLeft > 0f ? palette.flash : f.Action == ActionState.KO ? palette.FighterShade(index) : slimeActive ? bodyColor : risen;
            // 우선순위: 번쩍임 > 위험(위력 6 이상) > 충전 단계 > 기본.
            Color line;
            float power = Mathf.Sqrt(f.Velocity.X * f.Velocity.X + f.Velocity.Y * f.Velocity.Y) * FighterCombat.Aggression(f, config);
            if (outlineFlashLeft > 0f)
                line = palette.flash;
            else if (power >= config.Combat.Charge.PowerThreshold)
                // 포획 돌진은 피해가 없으므로 위험색(빨강) 대신 잡기 색으로 "잡으러 온다"를 알린다.
                line = FighterCombat.CaptureLunge(f, config) ? palette.gripReady : palette.hit;
            else if (Charging(f, config))
            {
                int stage = ChargeStage(f, config);
                // 08 5절: 1단계 energySoft → 2단계 energy → 3단계(최대 충전)는 흰색과 energy 사이로 깜박인다.
                // 돌진 잡기를 가지면(2026-12-08 사용자 요청) 같은 단계를 잡기 색(gripReady)으로: 1단계는 조금 어둡게, 3단계는 흰색과 깜박임.
                ChargeColors(f, config, out var soft, out var main);
                line = stage == 1 ? soft : stage == 2 ? main : (f.ActionTick / 4) % 2 == 0 ? palette.flash : main;
            }
            else
                line = palette.ink;
            // 흰 번쩍임이 아니면: 잡힌 동안 외곽선을 잡은 선수 색으로 옮기고, 그 위에 잡기 자세 입력 확인(연두)을 겹친다.
            if (outlineFlashLeft <= 0f)
            {
                line = Color.Lerp(line, heldMarkColor, HeldShade);
                if (f.Action == ActionState.GripReady)
                {
                    float seconds = Mathf.Max(0f, (f.ActionTick - 1 + alpha) * SimConfig.Dt - GripFlashHold);
                    line = PaletteAsset.Scaled(palette.gripReady, GripReadyBrightness(seconds));
                }
                else if (f.Action != ActionState.Hitstun && f.Action != ActionState.Held && f.Action != ActionState.KO &&
                         f.Action != ActionState.Lunge && !Charging(f, config))
                    line = Color.Lerp(line, palette.gripReady, GripFlashShade);
            }
            outline.color = line;
            // 글로: 평소 몸 색, 번쩍일 때 흰색, 충전 2·3단계는 에너지 색으로 조금 더 밝게.
            if (flashLeft > 0f)
                glow.color = PaletteAsset.WithAlpha(palette.flash, 0.4f);
            else if (Charging(f, config) && ChargeStage(f, config) >= 2)
            {
                ChargeColors(f, config, out _, out var main);
                glow.color = PaletteAsset.WithAlpha(main, 0.3f);
            }
            else
                glow.color = PaletteAsset.WithAlpha(risen, f.Action == ActionState.KO ? 0f : BodyGlowAlpha * (1f + 1.2f * Mathf.Clamp01(GlowBoost)));
            float boost = Mathf.Clamp01(GlowBoost);
            if (boost != shownGlowBoost)
            {
                shownGlowBoost = boost;
                float size = GlowSize * (1f + .35f * boost);
                ShapeLibrary.SetSize(glow, size, size);
            }
            flashLeft = Mathf.Max(0f, flashLeft - dt);
            outlineFlashLeft = Mathf.Max(0f, outlineFlashLeft - dt);
            gripFlashLeft = Mathf.Max(0f, gripFlashLeft - dt);
        }

        /// <summary>
        /// 공격: 시작 동안 앞손을 뒤로 젖히고, 활성 동안 판정 원을 향해 뻗고, 후딜 동안 제자리로 돌아온다.
        /// 가드: 두 팔을 몸 앞에 교차한다.
        /// </summary>
        void UpdateHandPose(in FighterState f, Vector2 position, Vector2 shoulder0, Vector2 shoulder1, float alpha, float size, SimConfig config)
        {
            int facing = f.Facing >= 0 ? 1 : -1;
            Vector2 front = facing > 0 ? shoulder1 : shoulder0;
            Vector2 back = facing > 0 ? shoulder0 : shoulder1;
            if (f.Action == ActionState.Climb || f.Action == ActionState.Mantle)
            {
                // 기어오르기: 두 손으로 벽 위쪽을 번갈아 짚는다. 모서리 오르기: 두 손으로 윗면을 짚고 몸을 끌어올린다(CR-004).
                bool mantle = f.Action == ActionState.Mantle;
                bool swap = !mantle && (f.ActionTick / 8) % 2 == 1;
                var high = new Vector2(facing * 0.42f, mantle ? 0.55f : 0.5f);
                var low = new Vector2(facing * 0.42f, mantle ? 0.5f : 0.15f);
                rig.SetHands(front + (swap ? low : high), back + (swap ? high : low), LimbRig.ArmLayers.BothFront);
                return;
            }
            if (f.Action == ActionState.Charge)
            {
                // 충전: 팔을 뒤로 젖힌다(충전이 쌓일수록 더).
                float charge = ChargeProgress(f, config);
                rig.SetHands(front + new Vector2(-facing * (0.2f + 0.14f * charge), -0.1f), back + new Vector2(-facing * (0.28f + 0.1f * charge), -0.12f), LimbRig.ArmLayers.BothBack);
                return;
            }
            if (f.Action == ActionState.GripReady || (f.Action == ActionState.Grab && config.Combat.Grip.Enabled))
            {
                // 리워크 잡기 자세·잡기: 두 손을 한 묶음으로 조준 쪽에 내민다. 머리 위·정면·발아래가 한 원 위의 연속 동작이다.
                // 앞손은 상대 아랫모서리를 받치는 쪽, 뒷손은 옆면을 감싸는 쪽(조준에 수직으로 벌림). 헛잡기 후딜에는 거둬들인다.
                float extend = 1f;
                if (f.Action == ActionState.Grab)
                {
                    ref readonly var g = ref config.Combat.Grab;
                    float gt = Mathf.Max(0f, f.ActionTick - 1 + alpha);
                    if (gt >= g.StartupTicks + g.ActiveTicks)
                        extend = 1f - Smooth((gt - g.StartupTicks - g.ActiveTicks) / g.WhiffRecoveryTicks);
                }
                // 손 묶음은 몸 중심에서 조준 쪽 몸 가장자리 너머에 둔다(위면 머리 위, 아래면 발아래).
                var bodyCenter = (Vector2)pose.TransformPoint(new Vector3(0f, BodyCenterY, 0f));
                float edge = BodyWidth * 0.5f / Mathf.Max(Mathf.Abs(gripAim.x), Mathf.Abs(gripAim.y));
                var n = new Vector2(-gripAim.y, gripAim.x) * facing;
                var reach = (edge + Mathf.Max(0f, gripReach)) * size * extend;
                var hands = bodyCenter + gripAim * reach;
                var spread = n * (GripSpread * size * Mathf.Clamp01(0.4f + gripReach / GripReachReady * 0.6f));
                var rest0 = front + LimbRig.IdleHand(facing > 0 ? 1 : 0, rig.IdleTime) * size;
                var rest1 = back + LimbRig.IdleHand(facing > 0 ? 0 : 1, rig.IdleTime) * size;
                var frontHand = hands - spread + gripAim * (0.03f * size);
                var backHand = hands + spread - gripAim * (0.04f * size);
                // 팔은 몸 뒤에 그려 손과 몸 밖으로 나온 부분만 보인다(어깨 뿌리가 얼굴을 가로지르지 않게).
                rig.SetHands(Vector2.Lerp(rest0, frontHand, extend), Vector2.Lerp(rest1, backHand, extend), LimbRig.ArmLayers.BothBack);
                return;
            }
            if (f.Action == ActionState.Grab)
            {
                // 잡기: 두 팔을 잡기 상자 쪽으로 뻗는다(시작 동안 점점, 헛잡기 후딜 동안 거둬들임).
                ref readonly var g = ref config.Combat.Grab;
                float gt = Mathf.Max(0f, f.ActionTick - 1 + alpha);
                float reach = gt < g.StartupTicks ? Smooth(gt / g.StartupTicks)
                    : gt < g.StartupTicks + g.ActiveTicks ? 1f
                    : 1f - Smooth((gt - g.StartupTicks - g.ActiveTicks) / g.WhiffRecoveryTicks);
                var center = FighterCombat.GrabBoxCenter(f, config) - f.Position;
                var box = position + new Vector2(center.X, center.Y + 0.1f);
                var restFront = front + new Vector2(facing * 0.16f, -0.38f);
                var restBack = back + new Vector2(-facing * 0.16f, -0.38f);
                rig.SetHands(Vector2.Lerp(restFront, box + new Vector2(0.05f * facing, 0.18f), reach),
                    Vector2.Lerp(restBack, box + new Vector2(0f, -0.12f), reach), LimbRig.ArmLayers.BothFront);
                return;
            }
            if (f.Action == ActionState.Holding)
            {
                // 붙잡기: 두 손을 상대 몸 가까운 쪽에 붙인다(상대는 몸 앞 0.8).
                ref readonly var g = ref config.Combat.Grab;
                var victimEdge = position + new Vector2((g.HoldOffset - config.HalfBody + 0.02f) * facing, 0.1f);
                rig.SetHands(victimEdge + new Vector2(0f, 0.2f), victimEdge + new Vector2(0f, -0.15f), LimbRig.ArmLayers.BothFront);
                return;
            }
            if (f.Action == ActionState.Held)
            {
                // 붙잡힘: 팔을 위로 버둥거린다.
                float wave = Mathf.Sin(wobbleTime * 24f) * 0.08f;
                rig.SetHands(front + new Vector2(facing * 0.1f, 0.3f + wave), back + new Vector2(-facing * 0.1f, 0.3f - wave), LimbRig.ArmLayers.Natural);
                return;
            }
            if (f.Action == ActionState.Lunge)
            {
                // 돌진: 두 팔을 진행 방향으로 뻗는다. 포획 돌진은 두 손을 위아래로 벌려 붙잡으러 가는 모양.
                var v = new Vector2(f.Velocity.X, f.Velocity.Y);
                var dir = v.sqrMagnitude > 1e-4f ? v.normalized : new Vector2(facing, 0f);
                if (FighterCombat.CaptureLunge(f, config))
                {
                    var side = new Vector2(-dir.y, dir.x) * (dir.x >= 0f ? 1f : -1f);
                    rig.SetHands(front + dir * 0.6f + side * 0.3f, back + dir * 0.55f - side * 0.3f, LimbRig.ArmLayers.Natural);
                    return;
                }
                rig.SetHands(front + dir * 0.55f, back + dir * 0.5f + new Vector2(0f, -0.08f), LimbRig.ArmLayers.Natural);
                return;
            }
            if (f.Action != ActionState.Attack || f.AttackId == FighterState.NoAttack)
            {
                if (armsOpen > 0.01f && OnFeet(f))
                {
                    // 팔 벌리기(받아내기 자세 시안): 늘어뜨린 손에서 바깥 위로 벌린다. 스프링이 살짝 넘쳐 팔이 먼저 튀어 나간다.
                    Vector2 Open(Vector2 shoulder, int side) => Vector2.LerpUnclamped(
                        shoulder + LimbRig.IdleHand(side, rig.IdleTime) * size,
                        shoulder + new Vector2((side == 0 ? -1f : 1f) * OpenHand.x, OpenHand.y) * size, armsOpen);
                    int frontSide = facing > 0 ? 1 : 0;
                    rig.SetHands(Open(frontSide == 1 ? shoulder1 : shoulder0, frontSide), Open(frontSide == 1 ? shoulder0 : shoulder1, 1 - frontSide), LimbRig.ArmLayers.BothBack);
                    return;
                }
                rig.ClearHands();
                return;
            }
            ref readonly var attack = ref config.GetAttack(f.AttackId);
            var c = attack.Circle0;
            // 직전 틱과 현재 틱 사이(alpha = 1이면 현재 틱).
            float t = Mathf.Max(0f, f.ActionTick - 1 + alpha);
            var rest = front + new Vector2(facing * 0.16f, -0.38f);
            var wind = front + new Vector2(-facing * 0.14f, -0.14f);
            int last = attack.StartupTicks + attack.ActiveTicks;
            float k = Mathf.Clamp01((Mathf.Min(t, last - 1) - attack.StartupTicks) / Mathf.Max(attack.ActiveTicks - 1, 1));
            var offset = Vector2.Lerp(new Vector2(c.Start.X, c.Start.Y), new Vector2(c.End.X, c.End.Y), k);
            // 조준 공격(CR-004 주먹)은 조준 방향 기준, 그 외는 바라보는 쪽으로 뒤집는다.
            var world = FighterCombat.AttackOffset(f, new Vec2(offset.x, offset.y));
            var strike = position + new Vector2(world.X, world.Y);
            Vector2 hand;
            if (t < attack.StartupTicks)
                hand = Vector2.Lerp(rest, wind, Smooth(t / attack.StartupTicks));
            else if (t < last)
                hand = strike;
            else
                hand = Vector2.Lerp(strike, rest, Smooth((t - last) / Mathf.Max(attack.RecoveryTicks, 1)));
            rig.SetHands(hand, back + new Vector2(-facing * 0.22f, -0.22f), LimbRig.ArmLayers.Natural);
        }

        static float Smooth(float x)
        {
            x = Mathf.Clamp01(x);
            return x * x * (3f - 2f * x);
        }

        /// <summary>피격 경직 중에는 속도에 비례해 구르듯 회전한다. 끝나면 가까운 바로 선 자세로 돌아온다.</summary>
        void UpdateSpin(in FighterState f, float dt)
        {
            if (f.IsLaunched)
            {
                float speed = Mathf.Sqrt(f.Velocity.X * f.Velocity.X + f.Velocity.Y * f.Velocity.Y);
                float direction = f.Velocity.X > 0.01f ? -1f : f.Velocity.X < -0.01f ? 1f : -f.Facing;
                spin += direction * speed * SpinPerSpeed * dt;
                return;
            }
            spin = Mathf.Repeat(spin + 180f, 360f) - 180f;
            spin = Mathf.Lerp(spin, 0f, 1f - Mathf.Exp(-16f * dt));
        }

        void UpdateSquash(in FighterState f, float dt, SimConfig config)
        {
            // 이동 속도에 따라 진행 방향으로 최대 1.25 늘어난다.
            float vx = Mathf.Abs(f.Velocity.X), vy = Mathf.Abs(f.Velocity.Y);
            float stretch = 1f + 0.25f * Mathf.Clamp01((Mathf.Max(vx, vy) - 6f) / 20f);
            var target = vx >= vy ? new Vector2(stretch, 1f / stretch) : new Vector2(1f / stretch, stretch);
            if (Charging(f, config))
            {
                // 충전: 납작해진다.
                float k = ChargeProgress(f, config);
                target = new Vector2(1f + 0.16f * k, 1f - 0.2f * k);
            }

            // 사건이 일어난 프레임에는 찌그러진 모양을 그대로 보여 준다.
            if (holdImpulseFrame)
            {
                holdImpulseFrame = false;
                return;
            }
            // 스프링-댐퍼. 큰 dt에서도 안정하게 잘게 나눠 적분한다.
            int steps = Mathf.Clamp(Mathf.CeilToInt(dt / (1f / 240f)), 1, 16);
            float h = dt / steps;
            for (int i = 0; i < steps; i++)
            {
                var accel = (target - scale) * SpringStiffness - scaleVelocity * SpringDamping;
                scaleVelocity += accel * h;
                scale += scaleVelocity * h;
            }
        }

        void UpdateTilt(in FighterState f, float dt, SimConfig config)
        {
            float maxRunSpeed = config.Movement.MaxRunSpeed;
            wobbleTime += dt;
            float target;
            switch (f.Action)
            {
                case ActionState.Charge:
                    target = f.Facing * 6f;
                    break;
                case ActionState.Lunge:
                    target = -Mathf.Clamp(f.Velocity.X / config.Combat.Charge.LungeMaxSpeed, -1f, 1f) * 14f;
                    break;
                case ActionState.WallSlide:
                    target = 0f;
                    break;
                case ActionState.Stagger:
                    // 비틀거림: 좌우로 크게 흔들린다.
                    target = Mathf.Sin(wobbleTime * 19f) * 14f;
                    break;
                case ActionState.Recoil:
                    // 클래시 반동: 상대 반대쪽으로 젖힌다.
                    target = f.Facing * 12f;
                    break;
                case ActionState.Attack:
                    target = -f.Facing * 7f;
                    break;
                case ActionState.GripReady:
                    // 잡기 자세: 손이 향하는 쪽으로 몸통이 조금 따라 기운다(손보다 느린 기울기 스프링).
                    target = -gripAim.x * GripLean;
                    break;
                default:
                    target = -Mathf.Clamp(f.Velocity.X / maxRunSpeed, -1f, 1f) * MaxTiltDegrees;
                    // 체중이 실린 발 쪽으로 조금 기운다.
                    if (OnFeet(f))
                        target -= Mathf.Clamp(rig.SupportShift / (config.Movement.BodySize / 0.9f), -0.3f, 0.3f) * SupportLean;
                    break;
            }
            tilt = Mathf.Lerp(tilt, target, 1f - Mathf.Exp(-12f * dt));
        }

        void UpdateEyes(in FighterState f, float dt)
        {
            blinkIn -= dt;
            if (blinkIn <= 0f)
            {
                blinkLeft = 0.1f;
                blinkIn = random.Range(2.2f, 4f);
            }
            blinkLeft = Mathf.Max(0f, blinkLeft - dt);
            float open = blinkLeft > 0f ? 0.15f : 1f;
            float wide = 1f;
            // 맞았을 때는 찡그린 납작한 선.
            if (f.IsLaunched || f.Action == ActionState.KO || f.Action == ActionState.Stagger || f.Action == ActionState.Held)
            {
                open = 0.035f / eyeSize.y;
                wide = 1.35f;
            }
            else if (f.Action == ActionState.Charge)
            {
                open = Mathf.Min(open, 0.45f);
            }
            open = Mathf.Min(open, Mathf.Clamp01(EyeOpenLimit));
            // 연습 상대의 눈(2026-12-02): 0~1은 감긴 정도의 상한, 1을 넘으면(깨어나는 순간) 평소 눈을 그만큼 크게 뜬다.
            float show = Mathf.Max(0f, EyeShow);
            bool hurtNow = f.IsLaunched || f.Action == ActionState.KO || f.Action == ActionState.Stagger || f.Action == ActionState.Held;
            if (show < 1f) open = Mathf.Min(open, show);
            else if (!hurtNow) open *= show;
            slimeEyeHide = 1f - Mathf.Clamp01(show * 4f);
            // 슬라임 몸도 같은 깜박임·실눈·찡그림을 쓴다.
            slimeEyeOpen = open;
            slimeEyeHurt = hurtNow;

            // 바라보는 쪽과 속도 쪽을 본다.
            float lookX = f.Facing * 0.08f + Mathf.Clamp(f.Velocity.X * 0.004f, -0.04f, 0.04f);
            float lookY = Mathf.Clamp(f.Velocity.Y * 0.004f, -0.06f, 0.06f);
            if (LookTarget.HasValue)
            {
                // 표시 전용 시선: 목표 쪽으로 눈동자를 옮기고 부드럽게 따라간다.
                var toward = (LookTarget.Value - (Vector2)pose.TransformPoint(new Vector3(0f, EyeY, 0f))).normalized;
                look = Vector2.Lerp(look, new Vector2(toward.x * 0.1f, toward.y * 0.07f), 1f - Mathf.Exp(-12f * dt));
                lookX = look.x;
                lookY = look.y;
            }
            else look = new Vector2(lookX, lookY);
            for (int i = 0; i < 2; i++)
            {
                float side = i == 0 ? -0.17f : 0.17f;
                eyes[i].transform.localPosition = new Vector3(side + lookX, EyeY + lookY, 0f);
                ShapeLibrary.SetSize(eyes[i], eyeSize.x * wide, eyeSize.y * open);
                eyes[i].color = PaletteAsset.WithAlpha(palette.ink, 1f - slimeEyeHide);
            }
        }

        void EmitGhost(float life, bool grab = false)
        {
            ghostGrab[ghostNext] = grab;
            var ghost = ghosts[ghostNext];
            ghost.transform.position = body.transform.position;
            ghost.transform.rotation = pose.rotation;
            ShapeLibrary.SetSize(ghost, BodyWidth * pose.localScale.x, BodyHeight * pose.localScale.y);
            ghost.enabled = !bodyHidden;
            ghostAge[ghostNext] = 0f;
            ghostLife[ghostNext] = life;
            ghostNext = (ghostNext + 1) % GhostCount;
        }

        void UpdateGhosts(in FighterState f, float dt, SimConfig config)
        {
            // 돌진: 위력에 비례하는 길이의 잔상. 던져진 쪽: 빠르게 나는 동안 잔상(시간이 흐를 때만).
            float speedNow = Mathf.Sqrt(f.Velocity.X * f.Velocity.X + f.Velocity.Y * f.Velocity.Y);
            bool thrownTrail = f.Action == ActionState.Thrown && speedNow > 8f;
            if ((f.Action == ActionState.Lunge || thrownTrail) && f.HitstopTicks == 0 && dt > 0f)
            {
                trailTimer -= dt;
                if (trailTimer <= 0f)
                {
                    float power = f.Action == ActionState.Lunge ? speedNow * FighterCombat.Aggression(f, config) : speedNow * 0.6f;
                    EmitGhost(TrailLifeBase + power * TrailLifePerPower, FighterCombat.CaptureLunge(f, config));
                    trailTimer = TrailInterval;
                }
            }
            if (ghostEmitLeft > 0f)
            {
                ghostEmitTimer -= dt;
                if (ghostEmitTimer <= 0f)
                {
                    EmitGhost(GhostLife);
                    ghostEmitLeft -= 1f;
                    ghostEmitTimer = GhostInterval;
                }
            }
            var plain = palette.FighterBody(index);
            var grabbing = Color.Lerp(plain, palette.gripReady, CaptureGhostTint);
            for (int i = 0; i < GhostCount; i++)
            {
                if (!ghosts[i].enabled)
                    continue;
                ghostAge[i] += dt;
                if (ghostAge[i] >= ghostLife[i])
                {
                    ghosts[i].enabled = false;
                    continue;
                }
                var color = ghostGrab[i] ? grabbing : plain;
                color.a = GhostAlpha * (1f - ghostAge[i] / ghostLife[i]);
                ghosts[i].color = color;
            }
        }
    }
}
