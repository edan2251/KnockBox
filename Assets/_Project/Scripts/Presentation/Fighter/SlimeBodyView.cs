using Knockbox.Simulation;
using UnityEngine;

namespace Knockbox.Presentation
{
    /// <summary>
    /// 슬라임 몸에 넘기는 표정·색·연출 값(FighterView가 기존 캐릭터와 같은 규칙으로 정한다). 표시 전용.
    /// </summary>
    public struct SlimeLook
    {
        /// <summary>눈 뜬 정도(1 = 다 뜸, 깜박임 0.15, 충전 0.45)와 가로 배율.</summary>
        public float Open, Wide;
        /// <summary>찡그린 눈(맞아 날아감·KO·비틀거림·잡힘).</summary>
        public bool Hurt;
        /// <summary>표시 전용 시선(카드 무대 등). 0이면 커서·조준·바라보는 쪽을 본다.</summary>
        public Vector2 Gaze;
        /// <summary>
        /// 표시 전용 커서 방향(메뉴 화면 공간, 2026-11-30). 입력 조준이 없을 때 경기의 커서 시선과 같은 방식으로 눈만 그쪽을 본다(몸 기울기는 그대로).
        /// </summary>
        public Vector2 Cursor;
        /// <summary>표시 전용 기울기(도).</summary>
        public float Lean;
        /// <summary>손에 든 파편의 위치(몸 중심 기준, 없으면 0). 몸을 그쪽으로 늘여 감싼다.</summary>
        public Vector2 Carry;
        public Vector2 FragmentPull;
        /// <summary>눈을 숨긴 정도(0 = 보임, 1 = 눈 없음). 연습 더미(2026-12-02)는 찡그린 눈까지 숨긴다.</summary>
        public float EyeHide;
        /// <summary>
        /// 몸 아래부터 RiseColor로 물든 높이(0 = 없음, 1 = 몸 전체). 연습 상대가 대결 시작 때 P2 색으로 차오르는 연출(2026-12-02).
        /// 경계 위로 밝은 띠가 부드럽게 사라진다.
        /// </summary>
        public float Rise;
        public Color RiseColor;

        /// <summary>기본 표정(다 뜬 눈, 시선·기울기·파편 없음).</summary>
        public static SlimeLook Plain => new SlimeLook { Open = 1f, Wide = 1f };
    }

    /// <summary>
    /// 정사각 슬라임 몸(2026-11-26, 슬라임 조작 Combat.Grip.SlimeHandling): 둥근 사각 윤곽 하나를 메시로 그리고 외곽선·눈을 같이 그린다.
    /// 연습 빌드 참고본(PracticeSlimeVisual)의 윤곽 계산을 옮겨 경기 화면의 FighterView에 붙였다. 시뮬레이션 상태와 입력 의도를 읽기만 하며,
    /// 찌그러짐·구르기는 그림 윤곽만 바꾼다(충돌 상자 크기·위치는 그대로). 뿌리는 보간된 시뮬레이션 위치(FighterView 원점)에 있다.
    /// 그림체(2026-11-27 사용자 결정): 기존 캐릭터처럼 단색 몸에 또렷한 잉크 외곽선. 그늘 띠·광택은 넣지 않는다.
    /// 메시 가장자리(바깥 외곽선·잉크와 몸 경계·눈)는 화면 1픽셀 폭으로 번지게 해 확대·축소 모두 계단·흐림 없이 보인다.
    /// 눈은 두 선수 모두 P1의 둥근 점(FighterView.SlimeEyeSize)이고 깜박임·충전 실눈·피격 찡그림은 기존 규칙을 따른다. 평소에는 그 선수 입력의 커서 쪽을 본다.
    /// </summary>
    public sealed class SlimeBodyView
    {
        const int Count = 64;
        const int EyeCount = 16;
        // 정점 배치(고리마다 Count개): 0 바깥 외곽선, 1 안쪽 외곽선(잉크), 2 몸 부채꼴 테두리(몸 색, 잉크에서 1픽셀 안쪽), 3 바깥 번짐(투명 잉크).
        // 그다음 중심, 두 눈(중심+윤곽), 두 눈 번짐 고리.
        const int Outer = 0, InnerInk = Count, InnerFill = Count * 2, Feather = Count * 3, Center = Count * 4;
        const int EyeStart = Center + 1;
        const int EyeFeatherStart = EyeStart + 2 * (EyeCount + 1);
        // 그 뒤 물듦 두 영역(아래 꽉 찬 부분, 경계 위 밝은 띠): 각각 중심 1개 + 윤곽 RiseCap개. 몸 부채꼴 바로 뒤에 그린다.
        const int RiseCap = Count + 8;
        const int RiseSolid = EyeFeatherStart + 2 * EyeCount;
        const int RiseBand = RiseSolid + RiseCap + 1;
        const int VertexCount = RiseBand + RiseCap + 1;
        /// <summary>물듦 경계 위 밝은 띠의 두께(몸 반폭 비율)와 경계에서 흰색을 섞는 비율.</summary>
        const float RiseBandRatio = .32f, RiseGlowMix = .5f;
        /// <summary>카메라를 모를 때(검사·카메라 없음) 쓰는 가장자리 번짐 폭(월드, 1080p 경기 화면의 약 1픽셀).</summary>
        public const float FallbackPixel = .018f;
        readonly GameObject root;
        readonly Mesh mesh;
        readonly Material material;
        readonly MeshRenderer bodyRenderer;
        readonly int baseOrder;
        readonly float originalRim;
        /// <summary>눈 반지름(몸 반폭 기준 비율).</summary>
        readonly Vector2 eyeRadius;
        /// <summary>두 눈 사이 반 간격(몸 반폭 기준 비율).</summary>
        readonly float eyeSpacing;
        readonly bool linearColor = QualitySettings.activeColorSpace == ColorSpace.Linear;
        readonly Vector3[] points = new Vector3[VertexCount];
        readonly Color[] colors = new Color[VertexCount];
        readonly Vector2[] square = new Vector2[Count];
        readonly Vector2[] contour = new Vector2[Count];
        readonly Vector2[] riseRing = new Vector2[Count], riseA = new Vector2[Count * 2 + 8], riseB = new Vector2[Count * 2 + 8];
        Vector2 last;
        bool tracking;
        float travelAngle, angle, stretch, lean;
        float steering, floorPress, wallPress, wallStride, lift, landing, peel;
        int peelSide;
        float peelPlane;
        int previousWall;
        Vector2 look, reachDirection = Vector2.right;
        Vector2 fragmentThrust;
        /// <summary>눈을 몸 안으로 들이는 보정(눈마다, 부드럽게 따라감). 첫 프레임에는 바로 맞춘다.</summary>
        readonly Vector2[] eyeFit = new Vector2[2];
        bool eyeFitReady;
        /// <summary>
        /// 눈 보정이 따라가는 빠르기(1/초, 약 0.1초). 매 프레임 지금 윤곽에 바로 밀어 넣으면 구를 때 모서리가 지날 때마다 눈이 툭툭 튀었다
        /// (2026-11-27 사용자 피드백). 급히 눌릴 때 눈 가장자리가 잠깐 외곽선에 닿을 수 있다. 눈 중심이 잉크 안쪽 경계를 넘을 때만 바로 막는다.
        /// </summary>
        const float EyeFitRate = 10f;

        public Mesh Mesh => mesh;
        public GameObject Root => root;
        /// <summary>그린 구르기 각도(도, 반시계 양수). 검사용.</summary>
        public float RollAngle => angle;
        /// <summary>바깥 윤곽 점 수(정점 0 ~ Count−1). 검사용.</summary>
        public const int ContourCount = Count;
        /// <summary>안쪽(몸 색) 윤곽의 첫 정점, 두 눈 정점의 첫 번호와 개수. 검사용.</summary>
        public const int InnerRingStart = InnerFill, EyeVertexStart = EyeStart, EyeVertexCount = 2 * (EyeCount + 1);
        /// <summary>검사용: 1픽셀 폭(월드)을 고정한다(검사 환경에 남은 카메라와 무관하게). 경기에서는 비워 두고 주 카메라로 잰다.</summary>
        public float? PixelOverride { get; set; }
        /// <summary>물듦 두 영역(아래 꽉 찬 부분·경계 위 띠)의 첫 정점과 전체 정점 수. 검사용.</summary>
        public const int RiseVertexStart = RiseSolid, RiseVertexCount = 2 * (RiseCap + 1);
        /// <summary>바깥 번짐 고리의 첫 정점. 검사용.</summary>
        public const int FeatherRingStart = Feather;

        /// <param name="eyeRadius">눈 반지름(몸 반폭 기준 비율).</param>
        /// <param name="eyeSpacing">두 눈 사이 반 간격(몸 반폭 기준 비율).</param>
        public SlimeBodyView(Transform parent, SpriteRenderer reference, SpriteRenderer outlineReference, Vector2 eyeRadius, float eyeSpacing)
        {
            this.eyeRadius = eyeRadius;
            this.eyeSpacing = eyeSpacing;
            root = new GameObject("SlimeBody");
            root.transform.SetParent(parent, false);
            root.SetActive(false);
            mesh = new Mesh { name = "SlimeBodySilhouette" };
            mesh.MarkDynamic();
            root.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = root.AddComponent<MeshRenderer>();
            // 저장된 몸 스프라이트와 같은 무광 재질에 흰 텍스처를 씌워 정점 색만 보이게 한다.
            var source = reference.sharedMaterial != null ? reference.sharedMaterial : ShapeLibrary.ActiveMaterial;
            material = source != null ? new Material(source) : new Material(Shader.Find("Sprites/Default"));
            material.hideFlags = HideFlags.DontSave;
            material.mainTexture = Texture2D.whiteTexture;
            originalRim = Mathf.Max(0f, (outlineReference.size.x - reference.size.x) * .5f);
            renderer.sharedMaterial = material;
            renderer.sortingLayerID = reference.sortingLayerID;
            renderer.sortingOrder = reference.sortingOrder;
            bodyRenderer = renderer;
            baseOrder = reference.sortingOrder;
            var triangles = new int[(Count * 7 + EyeCount * 6 + RiseCap * 2) * 3];
            int next = 0;
            void Triangle(int a, int b, int c)
            {
                triangles[next++] = a; triangles[next++] = b; triangles[next++] = c;
            }
            // 두 고리 사이 띠(같은 번호끼리 잇는다).
            void Strip(int from, int to)
            {
                for (int i = 0; i < Count; i++)
                {
                    int j = (i + 1) % Count;
                    Triangle(from + i, from + j, to + j);
                    Triangle(from + i, to + j, to + i);
                }
            }
            // 같은 메시 안에서는 나중 삼각형이 위에 그려진다: 바깥 번짐 → 몸(중심 부채꼴) → 잉크 안쪽 번짐 → 잉크 외곽선 → 눈 번짐 → 눈.
            // 외곽선을 몸 뒤에 그리면 어깨를 늘인 오목한 곳에서 부채꼴이 외곽선을 덮는다.
            Strip(Feather, Outer);
            for (int i = 0; i < Count; i++)
            {
                float a = i * Mathf.PI * 2f / Count;
                float x = Mathf.Cos(a), y = Mathf.Sin(a);
                // 둥근 사각(초타원): 지수가 작을수록 모서리가 각진다.
                square[i] = new Vector2(Mathf.Sign(x) * Mathf.Pow(Mathf.Abs(x), .32f),
                    Mathf.Sign(y) * Mathf.Pow(Mathf.Abs(y), .32f));
            }
            for (int i = 0; i < Count; i++)
                Triangle(Center, InnerFill + i, InnerFill + (i + 1) % Count);
            // 물듦: 몸 색 위, 잉크 안쪽 번짐·외곽선 아래(가장자리는 잉크가 덮는다). 쓰지 않을 때는 중심 한 점으로 접힌다.
            foreach (int region in new[] { RiseSolid, RiseBand })
                for (int i = 0; i < RiseCap; i++)
                    Triangle(region, region + 1 + i, region + 1 + (i + 1) % RiseCap);
            // 잉크 안쪽 번짐도 잉크 외곽선 아래에 깐다(붙잡기 이음면처럼 접힌 곳에서 삐져나온 조각을 외곽선이 덮는다).
            Strip(InnerInk, InnerFill);
            Strip(Outer, InnerInk);
            for (int e = 0; e < 2; e++)
            {
                int ring = EyeStart + e * (EyeCount + 1) + 1, feather = EyeFeatherStart + e * EyeCount;
                for (int i = 0; i < EyeCount; i++)
                {
                    int j = (i + 1) % EyeCount;
                    Triangle(feather + i, feather + j, ring + j);
                    Triangle(feather + i, ring + j, ring + i);
                }
            }
            for (int e = 0; e < 2; e++)
            {
                int center = EyeStart + e * (EyeCount + 1);
                for (int i = 0; i < EyeCount; i++)
                    Triangle(center, center + 1 + i, center + 1 + (i + 1) % EyeCount);
            }
            mesh.vertices = points;
            mesh.uv = new Vector2[points.Length];
            mesh.triangles = triangles;
        }

        /// <summary>
        /// 그림자용: 마지막으로 그린 바깥 외곽선 고리를 월드 좌표로 buffer에 담는다(ContourCount개). 몸이 숨었으면 0.
        /// 찌그러짐·구르기·잡기 늘어남이 그대로 들어가 그림자가 보이는 윤곽과 맞는다(2026-11-28).
        /// </summary>
        public int CopyOutline(Vector2[] buffer)
        {
            if (!root.activeInHierarchy || buffer == null || buffer.Length < Count) return 0;
            var t = root.transform;
            for (int i = 0; i < Count; i++) buffer[i] = t.TransformPoint(points[Outer + i]);
            return Count;
        }

        public void Show(bool show)
        {
            if (root.activeSelf != show) root.SetActive(show);
        }

        public void Reset()
        {
            tracking = false;
            angle = travelAngle = stretch = lean = 0f;
            look = Vector2.zero;
            fragmentThrust = Vector2.zero;
            eyeFit[0] = eyeFit[1] = Vector2.zero;
            eyeFitReady = false;
            steering = floorPress = wallPress = wallStride = lift = landing = peel = 0f;
            previousWall = peelSide = 0;
        }

        /// <summary>확정된 이동 사건에만 반응한다(버퍼에 남거나 거절된 점프에는 반응하지 않는다).</summary>
        public void OnMovementEvent(in SimEvent e)
        {
            switch (e.Type)
            {
                case SimEventType.Jump:
                case SimEventType.AirJump:
                    lift = 1f;
                    landing = 0f;
                    break;
                case SimEventType.WallJump:
                    lift = .65f;
                    landing = 0f;
                    break;
                case SimEventType.Land:
                    lift = 0f;
                    peel = 0f;
                    landing = Mathf.Lerp(.4f, 1f, Mathf.Clamp01(e.Strength / 24f));
                    break;
                case SimEventType.FragmentThrow:
                    fragmentThrust = new Vector2(e.Direction.X, e.Direction.Y).normalized;
                    break;
            }
        }

        public void Dispose()
        {
            if (Application.isPlaying)
            {
                Object.Destroy(mesh);
                Object.Destroy(material);
            }
            else
            {
                Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(material);
            }
        }

        /// <summary>표정·그늘 없이 그린다(검사·단순 호출용).</summary>
        public void Render(Vector2 position, in FighterState f, in FighterState other, float dt,
            SimConfig config, Color fill, Color rim, Color eyes, Vector2 contactDelta, in InputFrame movement,
            float spin, Vector2 deform, Vector2 offset) =>
            Render(position, f, other, dt, config, fill, rim, eyes, contactDelta, movement, spin, deform, offset, SlimeLook.Plain);

        /// <param name="position">이번 프레임에 그린 시뮬레이션 위치(구르기 진행 거리).</param>
        /// <param name="contactDelta">붙잡기 중 상대 몸까지의 그린 위치 차이(맞닿는 면).</param>
        /// <param name="movement">이번 틱에 시뮬레이션이 받은 이동키(벽·바닥 누름 의도). 없으면 기본값.</param>
        /// <param name="spin">피격 구르기 각도(도). 던져지거나 맞아 날아가는 동안만 쓴다.</param>
        /// <param name="deform">FighterView 스프링의 착지·피격·출발 늘어남(그림 비율). 이동 중이 아닐 때만 윤곽에 곱한다.</param>
        /// <param name="offset">떨림·기쁨 점프 같은 연출 오프셋(뿌리 위치).</param>
        public void Render(Vector2 position, in FighterState f, in FighterState other, float dt,
            SimConfig config, Color fill, Color rim, Color eyes, Vector2 contactDelta, in InputFrame movement,
            float spin, Vector2 deform, Vector2 offset, in SlimeLook style)
        {
            root.transform.localPosition = new Vector3(offset.x, offset.y, 0f);
            float half = config.HalfBody;
            float rimWidth = originalRim * (config.Movement.BodySize / .9f);
            if (linearColor) { fill = fill.linear; rim = rim.linear; eyes = eyes.linear; }
            bool holding = f.Action == ActionState.Holding && other.Action == ActionState.Held;
            bool held = f.Action == ActionState.Held && other.Action == ActionState.Holding;
            bool coupled = (holding || held) && contactDelta.sqrMagnitude > .0001f;
            bool grounded = f.Grounded && !held;
            bool wall = f.WallSide != 0 && !grounded && !held;
            Vector2 motion = tracking ? position - last : Vector2.zero;
            if (motion.sqrMagnitude > half * half * 4f) { Reset(); motion = Vector2.zero; }
            // 잡기 자세(GripReady)는 시뮬레이션 상태다. 커서 방향은 매 틱 AttackDir에 들어가 두 선수 모두(온라인 상대 포함) 같은 손 방향을 그린다.
            bool ready = f.Action == ActionState.GripReady;
            bool locomotion = f.InMovementState;
            // 잡기 자세·잡기(손 뻗는 구간)도 달리기 그대로 움직이므로 굴러간다(미끄러지듯 보이지 않게).
            bool rolling = locomotion || ready || (f.Action == ActionState.Grab && FighterCombat.IsGrabbing(f, config));
            int supportedWall = wall ? f.WallSide : 0;
            bool wallContact = f.WallSide != 0 && !held;
            if (tracking && dt > 0f && previousWall != 0 && !wall && !grounded && locomotion
                && f.Surface == FighterState.SurfaceNone)
            {
                peel = 1f;
                peelSide = previousWall;
                peelPlane = last.x + peelSide * half;
            }
            if (wall || grounded || !locomotion || f.Surface == FighterState.SurfaceCeiling) peel = 0f;
            if (dt > 0f) previousWall = supportedWall;
            last = position;
            tracking = true;

            // 입력·접촉 단서는 윤곽과 눈에만 쓴다.
            float groundIntent = grounded ? movement.MoveX : 0f;
            steering = Mathf.Lerp(steering, groundIntent, 1f - Mathf.Exp(-42f * dt));
            floorPress = Mathf.Lerp(floorPress, grounded && movement.MoveY < 0 ? 1f : 0f,
                1f - Mathf.Exp(-(movement.MoveY < 0 ? 42f : 23f) * dt));
            float vy = f.Velocity.Y;
            float along = wall ? Mathf.Clamp(vy / 5f, -1f, 1f) : 0f;
            wallStride = Mathf.Lerp(wallStride, along, 1f - Mathf.Exp(-24f * dt));
            bool pressingWall = wallContact && movement.MoveX == f.WallSide;
            bool climbing = wall && (f.Action == ActionState.Climb || (f.Surface != FighterState.SurfaceNone && vy > .35f)
                || (ready && vy > .35f));
            // 기어오르는 동안에도 맞닿은 면은 눌린 채로 둔다(멈췄을 때만이 아니라).
            wallPress = wallContact
                ? Mathf.Lerp(wallPress, pressingWall || climbing ? 1f : 0f, 1f - Mathf.Exp(-34f * dt)) : 0f;
            // 박치기 충전 단계마다 몸이 조금씩 낮아진다(기존 FighterView 충전 연출과 같은 뜻).
            int chargeStage = FighterCombat.LungeStage(f, config);
            // FighterView 스프링의 충전 찌그러짐(deform)이 함께 걸리므로 여기서는 조금만 더한다.
            float chargeSquash = chargeStage > 0 ? .02f + .012f * chargeStage : 0f;
            float floorSquash = grounded && (f.InMovementState || ready)
                ? Mathf.Max(.11f * floorPress, locomotion ? .15f * landing : 0f)
                : grounded && f.Action == ActionState.Charge ? chargeSquash : 0f;
            bool canThrow = !coupled && (locomotion || f.Action == ActionState.Charge);
            if (!canThrow) fragmentThrust = Vector2.zero;
            var pull = canThrow ? style.FragmentPull : Vector2.zero;
            if (grounded) floorSquash += .18f * pull.magnitude;
            // 발 또는 벽 쪽은 붙여 두고 몸의 자유로운 쪽으로 힘을 싣고 내민다.
            Vector2 throwShift = half * (.65f * fragmentThrust - .45f * pull);
            float takeoff = !grounded && !wall && locomotion ? lift : 0f;
            float wallSquash = wallContact && (locomotion || ready) ? .11f * wallPress : 0f;
            float sway = grounded && locomotion ? steering : 0f;

            float advance = wall ? -motion.y * f.WallSide : -motion.x;
            if (rolling && Mathf.Abs(advance) > .0001f && (wall || grounded))
                travelAngle += advance * 90f / (4.4f * half); // 최고 속도에서도 구르는 게 읽히는 비율.
            else
                // 멈추면 가장 가까운 면으로 제자리에서 돌아온다(위치는 그대로, 45도 이하).
                travelAngle = Mathf.MoveTowards(travelAngle, Mathf.Round(travelAngle / 90f) * 90f, 440f * dt);
            float step = Mathf.Floor(travelAngle / 90f);
            float fraction = travelAngle / 90f - step;
            // 면마다 잠시 머물고, 넘어가는 절반은 빠르게.
            float weighted = step * 90f + 90f * Mathf.SmoothStep(0f, 1f, fraction);
            angle = Mathf.Lerp(angle, weighted, 1f - Mathf.Exp(-40f * dt));
            if (Mathf.Abs(travelAngle) > 720f)
            {
                float turns = Mathf.Round(travelAngle / 360f) * 360f;
                travelAngle -= turns; angle -= turns;
            }

            Vector2 aim = new Vector2(f.AttackDir.X, f.AttackDir.Y);
            if (aim.sqrMagnitude < .0001f) aim = new Vector2(f.Facing < 0 ? -1f : 1f, 0f);
            aim.Normalize();
            bool carrying = !coupled && style.Carry.sqrMagnitude > .0001f;
            // 헛잡기 후 이동(2026-12-06, Grip.WhiffMove): 달리는 동안에도 손을 거두는 후딜 틱만큼 잡기 후딜과 같은 어깨 모양으로 늘인 몸을 거둔다
            // (손 방향 reachDirection은 잡기 때 값 그대로, 늘어남은 0으로 줄어든다).
            bool retracting = f.GrabLockTicks > 0 && locomotion && !carrying;
            float targetStretch = 0f;
            if (f.Action == ActionState.Grab)
            {
                ref readonly var grab = ref config.Combat.Grab;
                if (f.ActionTick < grab.StartupTicks + grab.ActiveTicks)
                    targetStretch = Mathf.Clamp01((f.ActionTick + 1f) / Mathf.Max(1, grab.StartupTicks)) * .66f;
                reachDirection = aim;
            }
            else if (coupled)
            {
                reachDirection = contactDelta.normalized;
                targetStretch = holding ? .5f : 0f;
            }
            else if (ready)
            {
                reachDirection = aim;
                targetStretch = .56f;
            }
            else if (carrying)
            {
                // 파편을 든 쪽으로 두 어깨를 늘여 감싼다(팔 대신).
                reachDirection = style.Carry.normalized;
                targetStretch = config.Combat.Destruct.CursorCarry ? .5f : .24f;
            }
            else if (fragmentThrust.sqrMagnitude > .0001f)
            {
                reachDirection = fragmentThrust.normalized;
                targetStretch = .65f * fragmentThrust.magnitude;
            }
            else if (f.Action == ActionState.Charge && FighterCombat.IsLungeReady(f, config))
            {
                reachDirection = aim;
                targetStretch = .10f;
            }
            stretch = Mathf.Lerp(stretch, targetStretch, 1f - Mathf.Exp(-(targetStretch > stretch ? 38f : 26f) * dt));

            // 눈은 조준을 읽을 만큼만 따라간다(잡기 자세·충전·잡기는 조준, 그 밖은 바라보는 쪽, 표시 전용 시선이 있으면 그쪽).
            bool aiming = ready || f.Action == ActionState.Grab || f.Action == ActionState.Charge || f.Action == ActionState.Holding;
            Vector2 facingAim = coupled && !holding ? reachDirection : aiming ? aim : new Vector2(f.Facing < 0 ? -1f : 1f, 0f);
            if (style.Gaze.sqrMagnitude > .0001f) facingAim = style.Gaze.normalized;
            // 몸 기울기는 겨누거나 잡고 잡힐 때만(가만히 서 있을 때 비뚤어 보이지 않게). 잡힌 쪽은 잡은 쪽 반대로 들려 기운다.
            float leanTarget = aiming || coupled || style.Gaze.sqrMagnitude > .0001f
                ? (held ? 0f : -10f) * facingAim.x + 7f * facingAim.y : 0f;
            if (held && coupled) leanTarget += 14f * reachDirection.x;
            lean = Mathf.Lerp(lean, leanTarget, 1f - Mathf.Exp(-17f * dt));
            // 잡은 쪽 몸이 잡힌 쪽 앞에 그려져 두 어깨로 쥔 것이 보인다.
            int order = baseOrder + (holding ? 1 : 0);
            if (bodyRenderer.sortingOrder != order) bodyRenderer.sortingOrder = order;
            float tumbling = f.IsStunned || f.Action == ActionState.KO ? spin : 0f;
            float shapeAngle = coupled ? Mathf.DeltaAngle(0f, angle - Mathf.Round(angle / 90f) * 90f) * .24f + lean
                : angle + lean * .30f + tumbling + style.Lean;
            float radians = shapeAngle * Mathf.Deg2Rad;
            float cs = Mathf.Cos(radians), sn = Mathf.Sin(radians);
            float extend = Mathf.Max(Mathf.Abs(cs), Mathf.Abs(sn));
            // 피격·출발 같은 순간 변형은 이동 중이 아닐 때만(이동 중 찌그러짐은 아래 접촉 규칙이 맡는다).
            Vector2 impulse = locomotion || coupled ? Vector2.one : deform;
            // 그림 윤곽만 접촉면에 맞춘다(충돌 상자는 그대로). 먼 모서리는 지키고 받치는 면만 살짝 눌린다.
            float reach = half * 1.04f;
            float baseTop = float.MinValue;
            float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
            Vector2 across = new Vector2(-reachDirection.y, reachDirection.x);
            bool shoulders = holding || ready || carrying || f.Action == ActionState.Grab || retracting;
            for (int i = 0; i < Count; i++)
            {
                var s = square[i];
                var v = new Vector2(cs * s.x - sn * s.y, sn * s.x + cs * s.y) * reach;
                v = new Vector2(v.x * impulse.x, v.y * impulse.y);
                baseTop = Mathf.Max(baseTop, v.y);
                float forward = Mathf.Clamp01(Vector2.Dot(v.normalized, reachDirection));
                float lobe = forward * forward * forward;
                float flank = Vector2.Dot(v.normalized, across);
                // 잡은 상대를 뾰족한 하나가 아니라 두 어깨로 감싼다.
                // 잡기 자세는 두 어깨를 크게 벌린 컵 모양(가운데는 덜 나옴), 잡기는 어깨를 모으는 집게 모양.
                float tip = ready ? .22f + 1.7f * Mathf.Abs(flank) : shoulders ? .48f + 1.15f * Mathf.Abs(flank) : .92f;
                v += reachDirection * (half * stretch * tip * lobe)
                    + across * (half * stretch * (ready ? 1.1f : f.Action == ActionState.Grab || retracting ? .35f : shoulders ? .61f : .22f) * lobe * flank);
                contour[i] = v;
                minX = Mathf.Min(minX, v.x); maxX = Mathf.Max(maxX, v.x);
                minY = Mathf.Min(minY, v.y); maxY = Mathf.Max(maxY, v.y);
            }
            // 구르는 동안 대각선 모서리에서 높이가 튀지 않도록 바닥에 닿는 쪽만 조금 눌러 높이를 거의 일정하게 둔다.
            float corner = Mathf.InverseLerp(1f, .7071f, extend);
            float squash = half * (.065f * corner);
            float wallX = f.WallSide < 0 ? -half : half;
            float maxHeight = reach * 2f * impulse.y - squash;
            Vector2 center = Vector2.zero;
            if (grounded) center.y = -half + reach * impulse.y - squash;
            if (wall) center.x = wallX - f.WallSide * (reach - squash);
            for (int i = 0; i < Count; i++)
            {
                var v = contour[i];
                if (grounded)
                    v.y = Mathf.Max(-half, v.y - (f.Action == ActionState.Grab || shoulders ? baseTop : maxY) - half + maxHeight);
                if (wall)
                    v.x = f.WallSide > 0 ? Mathf.Min(wallX, v.x - minX + wallX - maxHeight)
                        : Mathf.Max(wallX, v.x - maxX + wallX + maxHeight);
                if (grounded && (locomotion || floorSquash > 0f))
                {
                    float above = v.y + half;
                    float height = Mathf.Clamp01(above / (reach * 2f));
                    float front = Mathf.Clamp01(.5f + v.x * sway / (2f * reach));
                    v.x *= 1f + floorSquash * (1f - height) * .95f;
                    v.x += half * .14f * sway * front * height;
                    v.y = -half + above * (1f - floorSquash);
                }
                if (wallContact && (locomotion || ready))
                {
                    // 벽을 누르면 맞닿은 면만 눌린다: 벽면은 제자리, 반대쪽 면도 그대로 두고 벽에 가까운 쪽만 벽으로 눌려 벽을 따라 퍼진다.
                    // (연습 빌드는 몸 전체 폭을 벽 쪽으로 줄였다. 2026-11-26 지시 "닿은 면만"에 맞춰 먼 면은 움직이지 않게 바꿨다.)
                    float away = Mathf.Max(0f, (wallX - v.x) * f.WallSide);
                    float freeSide = Mathf.Clamp01(away / (reach * 2f));
                    float leading = Mathf.Clamp01(.5f + v.y * wallStride / (2f * reach));
                    v.x = wallX - f.WallSide * away * (1f - 2.2f * wallSquash * (1f - freeSide));
                    if (wall) v.y += half * .19f * wallStride * freeSide * leading;
                    // 바닥 모서리는 가라앉지 않게 하고 벽을 따라 젤을 밀어낸다.
                    v.y *= 1f + .72f * wallSquash * (1f - freeSide);
                    if (grounded) v.y = Mathf.Max(-half, v.y);
                }
                if (takeoff > 0f)
                {
                    float upper = Mathf.Clamp01(.5f + v.y / (2f * reach));
                    v.x *= 1f - .07f * takeoff;
                    v.y += half * .19f * takeoff * upper * upper;
                }
                if (peel > .001f)
                {
                    float trailing = Mathf.Clamp01(.5f + v.x * peelSide / (2f * reach));
                    float lower = Mathf.Clamp01(.5f - v.y / (2f * reach));
                    float room = Mathf.Max(0f, (peelPlane - position.x - v.x) * peelSide);
                    v.x += peelSide * Mathf.Min(room, half * .32f * peel * trailing * trailing * lower);
                }
                if (coupled)
                {
                    // 두 몸이 맞닿는 이음면: 잡은 쪽은 어깨로 감싸고 잡힌 쪽은 납작하게 눌려 누가 잡았는지 읽힌다.
                    float projected = Vector2.Dot(v, reachDirection);
                    float seam = contactDelta.magnitude * .5f + half * .02f;
                    float face = Mathf.Clamp01(Vector2.Dot(v.normalized, reachDirection));
                    float stretchLimit = holding ? .36f : .18f;
                    v += reachDirection * (Mathf.Clamp(seam + half * .09f - projected, 0f, half * stretchLimit)
                        * face * face * face * face * face * face);
                    // 잡은 쪽 어깨(옆 모서리)는 이음면을 조금 넘어 상대를 쥐고, 잡힌 쪽 그 자리는 안으로 눌린다.
                    float flankSide = Mathf.Abs(Vector2.Dot(v.normalized, new Vector2(-reachDirection.y, reachDirection.x)));
                    float pinch = half * .5f * flankSide * flankSide;
                    v -= reachDirection * Mathf.Max(0f, Vector2.Dot(v, reachDirection) - (holding ? seam + pinch : seam - pinch * .7f));
                    if (grounded) v.y = Mathf.Max(-half, v.y);
                    if (wall) v.x = f.WallSide > 0 ? Mathf.Min(wallX, v.x) : Mathf.Max(wallX, v.x);
                }
                if (throwShift != Vector2.zero)
                {
                    float free = grounded ? Mathf.Clamp01((v.y + half) / (2f * half))
                        : wall ? Mathf.Clamp01((wallX - v.x) * f.WallSide / (2f * half)) : 1f;
                    v += throwShift * free;
                }
                points[Outer + i] = v;
            }
            if (coupled) Unfold();

            center.y += half * (.05f * takeoff - floorSquash);
            center.x += f.WallSide * half * wallSquash + (wall ? 0f : half * .03f * sway);
            center += throwShift * (grounded || wall ? .5f : 1f);
            fragmentThrust = Vector2.MoveTowards(fragmentThrust, Vector2.zero, dt / .14f);
            // 화면 1픽셀(월드). 모든 가장자리를 이 폭으로 번지게 해 확대해도 흐려지지 않고 축소해도 계단이 지지 않는다.
            float px = Mathf.Min(PixelSize(), half * .2f);
            var feather = rim; feather.a = 0f;
            for (int i = 0; i < Count; i++)
            {
                Vector2 p = points[i];
                Vector2 tangent = points[(i + 1) % Count] - points[(i + Count - 1) % Count];
                Vector2 inward = tangent.sqrMagnitude > .0000001f
                    ? new Vector2(-tangent.y, tangent.x).normalized : (center - p).normalized;
                // 붙잡기 이음면처럼 윤곽을 한 면으로 눌러 펴면 점 순서가 뒤집혀 안쪽 방향이 바깥을 가리킨다(잉크·몸 색이 밖으로 삐져나옴).
                // 그럴 때는 몸 중심 쪽을 안쪽으로 쓴다.
                if (Vector2.Dot(inward, (center - p).normalized) < .25f) inward = (center - p).normalized;
                Vector2 ink = p + inward * rimWidth;
                points[InnerInk + i] = ink;
                points[InnerFill + i] = ink + inward * px;
                points[Feather + i] = p - inward * px;
                colors[Outer + i] = rim;
                colors[InnerInk + i] = rim;
                colors[Feather + i] = feather;
                colors[InnerFill + i] = fill;
            }
            points[Center] = center;
            colors[Center] = fill;
            // 붙잡은 쪽 어깨 끝은 외곽선 두께보다 가늘어 안쪽 고리가 반대편으로 넘어간다. 넘어간 점은 이웃 가운데로 들인다.
            if (coupled)
                for (int ring = InnerInk; ring <= InnerFill; ring += Count)
                    for (int i = 0; i < Count; i++)
                        if (!InsideOuter(points[ring + i]))
                            points[ring + i] = ((Vector2)points[ring + (i + Count - 1) % Count] + (Vector2)points[ring + (i + 1) % Count]) * .5f;

            // 눈: 카드 무대 시선 → 잡혔으면 잡은 쪽 → 이 선수 입력의 커서(평소에도 살짝 따라온다) → 조준·바라보는 쪽.
            // 몸 기울기(lean)는 위의 facingAim만 따른다(서 있을 때 커서 때문에 몸이 비뚤어지지 않게).
            bool dazed = f.IsStunned || f.Action == ActionState.KO;
            Vector2 cursor = !dazed && AimDirections.TryGet(movement.Aim, out var cursorDir)
                ? new Vector2(cursorDir.X, cursorDir.Y) : Vector2.zero;
            if (!dazed && cursor.sqrMagnitude <= .0001f && style.Cursor.sqrMagnitude > .0001f) cursor = style.Cursor.normalized;
            Vector2 eyeAim = style.Gaze.sqrMagnitude > .0001f ? style.Gaze.normalized
                : coupled && !holding ? reachDirection
                : cursor.sqrMagnitude > .0001f ? cursor : facingAim;
            var gaze = new Vector2(eyeAim.x * .26f, eyeAim.y * .24f);
            if (locomotion && grounded && movement.MoveX != 0 && style.Gaze.sqrMagnitude <= .0001f)
                // 달리는 쪽을 보되 커서 시선과 같은 폭까지만(앞 눈이 앞 모서리에 덜 눌린다).
                gaze.x = Mathf.Lerp(gaze.x, .26f * movement.MoveX, .82f);
            if (locomotion && wall) gaze.y = Mathf.Lerp(gaze.y, .36f * wallStride, .75f * Mathf.Abs(wallStride));
            look = Vector2.Lerp(look, gaze, 1f - Mathf.Exp(-(locomotion ? 36f : 15f) * dt));
            bool hurt = held || style.Hurt;
            Vector2 eyeCenter = center + (held ? new Vector2(-look.x * .22f, .17f - look.y * .18f)
                : new Vector2(look.x, .20f + look.y)) * half;
            // 1을 넘는 값은 연습 더미가 깨어날 때 눈을 크게 떴다 돌아오는 연출에만 쓴다.
            float open = Mathf.Clamp(style.Open, .08f, 1.3f), wide = Mathf.Max(.5f, style.Wide);
            RenderRise(style, half);
            var eyeColor = eyes;
            eyeColor.a *= 1f - Mathf.Clamp01(style.EyeHide);
            Vector2 eyeSize = hurt ? new Vector2(.135f, .11f) : new Vector2(eyeRadius.x * wide, eyeRadius.y);
            for (int e = 0; e < 2; e++)
            {
                int start = EyeStart + e * (EyeCount + 1);
                Vector2 want = eyeCenter + new Vector2(e == 0 ? -eyeSpacing : eyeSpacing, (e == 0 ? -1f : 1f) * lean * .003f) * half;
                // 몸 안으로 들이는 보정은 부드럽게 따라간다(바로 밀어 넣지 않는다). 안전선: 눈 중심은 늘 잉크 안쪽.
                Vector2 fit = KeepInside(want, eyeSize * half, half, half * .05f) - want;
                eyeFit[e] = eyeFitReady ? Vector2.Lerp(eyeFit[e], fit, 1f - Mathf.Exp(-EyeFitRate * dt)) : fit;
                Vector2 p = KeepInside(want + eyeFit[e], Vector2.zero, half, 0f);
                points[start] = p;
                colors[start] = eyeColor;
                for (int i = 0; i < EyeCount; i++)
                {
                    float a = i * Mathf.PI * 2f / EyeCount;
                    float ex = Mathf.Cos(a), ey = Mathf.Sin(a);
                    // 찡그린 눈(잡힘·피격·KO): 기울어진 가는 눈. 그 밖은 기존 눈 모양에 깜박임·실눈을 곱한다.
                    points[start + i + 1] = p + (hurt
                        ? new Vector2(ex * .135f, ey * .045f + (e == 0 ? .060f : -.060f) * ex)
                        : new Vector2(ex * eyeRadius.x * wide, ey * eyeRadius.y * open)) * half;
                    colors[start + i + 1] = eyeColor;
                }
                // 눈 가장자리 1픽셀 번짐(윤곽이 반시계라 접선을 오른쪽으로 돌리면 바깥).
                var clear = eyeColor; clear.a = 0f;
                int ring = start + 1, edge = EyeFeatherStart + e * EyeCount;
                for (int i = 0; i < EyeCount; i++)
                {
                    Vector2 q = points[ring + i];
                    Vector2 tangent = (Vector2)points[ring + (i + 1) % EyeCount] - (Vector2)points[ring + (i + EyeCount - 1) % EyeCount];
                    Vector2 outward = tangent.sqrMagnitude > 1e-10f ? new Vector2(tangent.y, -tangent.x).normalized : (q - p).normalized;
                    points[edge + i] = q + outward * px;
                    colors[edge + i] = clear;
                }
            }
            eyeFitReady = true;
            lift *= Mathf.Exp(-12f * dt);
            landing *= Mathf.Exp(-16f * dt);
            peel *= Mathf.Exp(-15f * dt);
            mesh.vertices = points;
            mesh.colors = colors;
            mesh.bounds = new Bounds(Vector3.zero, new Vector3(half * 6f, half * 6f, 1f));
        }

        /// <summary>
        /// 몸 아래부터 물든 영역(2026-12-02 연습 상대 진화). 몸 색 윤곽(안쪽 고리)을 수평선으로 잘라 아래는 꽉 채우고,
        /// 경계 위 띠는 밝은 색에서 투명으로 옅어진다. 높이는 메시의 위아래(그린 윤곽의 최저·최고점) 기준이다.
        /// 영역마다 중심에서 부채꼴로 채우므로 거의 볼록한 윤곽(서 있거나 뛰는 몸)을 전제로 한다.
        /// </summary>
        void RenderRise(in SlimeLook style, float half)
        {
            float rise = Mathf.Clamp01(style.Rise);
            if (rise <= 0f)
            {
                CollapseRise(RiseSolid);
                CollapseRise(RiseBand);
                return;
            }
            var color = linearColor ? style.RiseColor.linear : style.RiseColor;
            color.a = 1f;
            var glow = Color.Lerp(color, linearColor ? Color.white.linear : Color.white, RiseGlowMix);
            float low = float.MaxValue, high = float.MinValue;
            for (int i = 0; i < Count; i++)
            {
                Vector2 p = points[InnerFill + i];
                riseRing[i] = p;
                low = Mathf.Min(low, p.y);
                high = Mathf.Max(high, p.y);
            }
            float band = half * RiseBandRatio;
            float level = Mathf.Lerp(low - band, high, rise);
            int solid = ClipY(riseRing, Count, level, true, riseA);
            WriteRise(RiseSolid, riseA, solid, level, band, color, glow, false);
            int above = ClipY(riseRing, Count, level, false, riseA);
            int strip = ClipY(riseA, above, level + band, true, riseB);
            WriteRise(RiseBand, riseB, strip, level, band, color, glow, true);
        }

        void CollapseRise(int start)
        {
            Vector3 c = points[Center];
            var clear = colors[Center]; clear.a = 0f;
            for (int i = 0; i <= RiseCap; i++)
            {
                points[start + i] = c;
                colors[start + i] = clear;
            }
        }

        /// <param name="bandFade">참이면 경계(level)에서 밝은 색, 띠 위끝(level + band)에서 투명. 높이에 선형이라 삼각형 보간이 정확하다.</param>
        void WriteRise(int start, Vector2[] ring, int n, float level, float band, Color color, Color glow, bool bandFade)
        {
            if (n < 3)
            {
                CollapseRise(start);
                return;
            }
            n = Mathf.Min(n, RiseCap);
            Vector2 middle = Vector2.zero;
            for (int i = 0; i < n; i++) middle += ring[i];
            middle /= n;
            points[start] = middle;
            colors[start] = RiseColorAt(middle.y, level, band, color, glow, bandFade);
            for (int i = 0; i < RiseCap; i++)
            {
                // 남는 자리는 마지막 점을 되풀이해 넓이 없는 삼각형이 된다(마지막 → 첫 점 삼각형이 닫는다).
                Vector2 p = ring[Mathf.Min(i, n - 1)];
                points[start + 1 + i] = p;
                colors[start + 1 + i] = RiseColorAt(p.y, level, band, color, glow, bandFade);
            }
        }

        static Color RiseColorAt(float y, float level, float band, Color color, Color glow, bool bandFade)
        {
            if (!bandFade) return color;
            float t = Mathf.Clamp01((y - level) / Mathf.Max(.0001f, band));
            var c = Color.Lerp(glow, color, t);
            c.a = 1f - t;
            return c;
        }

        /// <summary>다각형을 수평선 y로 자른다(Sutherland–Hodgman). below면 아래쪽, 아니면 위쪽을 남긴다.</summary>
        static int ClipY(Vector2[] source, int n, float y, bool below, Vector2[] target)
        {
            int m = 0;
            for (int i = 0; i < n && m < target.Length - 1; i++)
            {
                Vector2 a = source[i], b = source[(i + 1) % n];
                bool inA = below ? a.y <= y : a.y >= y;
                bool inB = below ? b.y <= y : b.y >= y;
                if (inA) target[m++] = a;
                if (inA != inB && m < target.Length) target[m++] = Vector2.Lerp(a, b, (y - a.y) / (b.y - a.y));
            }
            return m;
        }

        /// <summary>
        /// 이미 그린 이번 프레임의 몸 색만 바꾼다(코드 참가 미리보기처럼 Render 뒤에 몸 색을 정하는 화면용). 윤곽·눈은 그대로.
        /// </summary>
        public void SetFill(Color fill)
        {
            if (linearColor) fill = fill.linear;
            for (int i = 0; i < Count; i++) colors[InnerFill + i] = fill;
            colors[Center] = fill;
            mesh.colors = colors;
        }

        /// <summary>
        /// 붙잡은 쪽 어깨 끝(이음면 위·아래)에서 어깨 벌림과 이음면 누름이 겹쳐 윤곽이 한 점에서 되돌아 접힌다.
        /// 그 자리에서 잉크·몸 색이 외곽선 밖으로 1~2픽셀 튀어나와 점 두 개로 보였다(2026-11-27 사용자 피드백). 되돌아가는 점을 이웃의 가운데로 옮겨 편다.
        /// </summary>
        void Unfold()
        {
            for (int pass = 0; pass < 4; pass++)
            {
                bool changed = false;
                for (int i = 0; i < Count; i++)
                {
                    Vector2 a = points[Outer + (i + Count - 1) % Count], b = points[Outer + i], c = points[Outer + (i + 1) % Count];
                    Vector2 d1 = b - a, d2 = c - b;
                    if (d1.sqrMagnitude < 1e-10f || d2.sqrMagnitude < 1e-10f || Vector2.Dot(d1, d2) >= 0f) continue;
                    points[Outer + i] = (a + c) * .5f;
                    changed = true;
                }
                if (!changed) return;
            }
        }

        bool InsideOuter(Vector2 q)
        {
            bool inside = false;
            for (int i = 0, j = Count - 1; i < Count; j = i++)
            {
                Vector2 a = points[Outer + i], b = points[Outer + j];
                if ((a.y > q.y) != (b.y > q.y) && q.x < (b.x - a.x) * (q.y - a.y) / (b.y - a.y) + a.x) inside = !inside;
            }
            return inside;
        }

        /// <summary>화면 1픽셀의 월드 크기(이 몸의 크기 배율 반영). 직교 카메라가 없으면 FallbackPixel.</summary>
        float PixelSize()
        {
            if (PixelOverride.HasValue) return PixelOverride.Value;
            var cam = Camera.main;
            float scale = Mathf.Abs(root.transform.lossyScale.y);
            return cam != null && cam.orthographic ? PixelWorldSize(cam.orthographicSize, cam.pixelHeight, scale) : FallbackPixel;
        }

        /// <summary>직교 카메라 높이 절반(orthographicSize)과 화면 세로 픽셀에서 1픽셀의 월드 크기. 값이 없으면 FallbackPixel.</summary>
        public static float PixelWorldSize(float orthographicSize, int pixelHeight, float scale)
        {
            if (pixelHeight <= 0 || orthographicSize <= 0f || scale < 1e-5f) return FallbackPixel;
            return 2f * orthographicSize / pixelHeight / scale;
        }

        /// <summary>눈이 외곽선에 걸리지 않게 안쪽 윤곽 안으로 옮긴다(벽에 눌리거나 늘어나 몸이 좁아졌을 때).</summary>
        Vector2 KeepInside(Vector2 p, Vector2 radius, float half, float margin)
        {
            float left = float.MaxValue, right = float.MinValue, low = float.MaxValue, high = float.MinValue;
            // 안쪽 윤곽의 변과 눈 중심을 지나는 가로·세로 선의 교점(늘어난 쪽은 점 간격이 넓어 점만 보면 놓친다).
            for (int i = 0; i < Count; i++)
            {
                Vector2 a = points[InnerFill + i], b = points[InnerFill + (i + 1) % Count];
                if ((a.y - p.y) * (b.y - p.y) <= 0f && Mathf.Abs(b.y - a.y) > 1e-6f)
                {
                    float x = Mathf.Lerp(a.x, b.x, (p.y - a.y) / (b.y - a.y));
                    left = Mathf.Min(left, x); right = Mathf.Max(right, x);
                }
                if ((a.x - p.x) * (b.x - p.x) <= 0f && Mathf.Abs(b.x - a.x) > 1e-6f)
                {
                    float y = Mathf.Lerp(a.y, b.y, (p.x - a.x) / (b.x - a.x));
                    low = Mathf.Min(low, y); high = Mathf.Max(high, y);
                }
            }
            if (left < right)
                p.x = Mathf.Clamp(p.x, Mathf.Min(left + radius.x + margin, (left + right) * .5f), Mathf.Max(right - radius.x - margin, (left + right) * .5f));
            if (low < high)
                p.y = Mathf.Clamp(p.y, Mathf.Min(low + radius.y + margin, (low + high) * .5f), Mathf.Max(high - radius.y - margin, (low + high) * .5f));
            return p;
        }
    }
}
