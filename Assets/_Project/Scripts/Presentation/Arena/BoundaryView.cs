using Knockbox.Simulation;
using UnityEngine;

namespace Knockbox.Presentation
{
    /// <summary>
    /// 경계 연출(2026-11-26 개편, 08-visual-direction.md 5절·CR-002). 긴 빨간 경고선·물결을 없애고 단색·기하 도형으로만 알린다.
    /// - 평소: 테두리 칸 안쪽 면 바깥을 배경 바탕색으로 어둡게 덮는다(비네트). 안쪽 가장자리는 세 단계 띠와 바깥 어둠으로 끊어 짙어진다.
    ///   지형보다 뒤라 지형은 그대로 보이고, 부서진 테두리 틈이나 경기장 끝 너머만 보인다(경계가 경기장 끝인 맵도 테두리 벽 아래에 같은 비네트가 깔린다).
    ///   띠에는 맵 먼지 색을 조금 섞어 지형 그림자처럼 어두운 배경 위에서도 단계가 보인다.
    /// - 살아 있는 비네트(2026-11-28 사용자 선택 A + E, 도트 게임 방식). 띠 모양·위치는 움직이지 않고 색만 바뀐다. 모두 표시 전용이다.
    ///   A) 박자 파동(평소, 2026-11-28 사용자 선택 "A + E"): 박마다 바깥 어둠이 안쪽 띠들로 순간적으로 스며들어(단 사이 BeatSweepGap초) 짙어졌다가
    ///      가장 안쪽 띠까지 닿은 뒤 같은 시점에 단계적으로 풀린다("둥 ~ 둥 ~"). 밝은 파동은 타격 같은 경기 사건에서 쓴다.
    ///      박 간격은 긴장도(선수가 경계에 가까움·라운드/매치 포인트·낮은 체력)에 따라 BeatSlowPeriod에서 BeatFastPeriod까지 빨라지고 박도 세진다.
    ///      사건 파동이 지나가면 박을 그 순간에 다시 맞춘다(타격의 "쿵"과 비네트의 "둥"이 겹친다).
    /// - 등장(2026-11-28): 경기 맵의 테두리 벽이 커진 채로 들어와 자리 잡을 때(ArenaView.FrameAway) 비네트도 같은 배율로 함께 들어오고,
    ///   띠가 바깥 어둠부터 안쪽으로 한 단씩 끊어 나타난다. 자리 잡는 순간 첫 박이 친다. 나갈 때는 거꾸로.
    ///      경기 사건(타격·벽 충돌·지형 파괴·KO)마다 Pulse로 빠르고 밝은 파동이 한 번 지나간다.
    ///      경계에 닿은 점·물체가 경계를 지나간 점에서는 가장자리를 따라 색 물결이 양쪽으로 퍼진다.
    ///      선수가 경계에 가까워지면(날아오는 속도도 미리 본다) 그 선수 앞 가장자리가 선수 색으로 단계적으로 물들고 사건 파동도 선수 색이 된다.
    ///   E) 반짝이는 도트: 어둠 띠 속 먼지 도트가 계단식으로 깜빡이며 도트 격자를 따라 안쪽으로 떠오르다 사라진다.
    ///   ReduceMotion이면 순환 파동·도트를 끄고, 사건 파동은 이동 없이 한 번 밝아지기만 한다. 선수 색 변화는 정보라 남긴다.
    /// - 가까이 갈 때: 그 선수 앞 경계선 위에 짧은 막대(선수 색, 가까울수록 진하고 길게).
    /// - 닿을 때: 닿은 점에 짧은 막대가 번쩍였다 사라진다. 고리·파편·카메라 반동·찌그러짐은 MatchPresenter·FighterView가 함께 낸다.
    /// </summary>
    public sealed class BoundaryView : MonoBehaviour
    {
        public const float WarningDistance = 2f;
        public const float WarningMaxAlpha = 0.6f;
        const float WarningWidth = 0.08f;
        const float VignetteAlpha = 0.72f;
        const float VignetteReach = 40f;
        const float BandWidth = 0.22f;
        public const float OuterDarknessPixels = 21f;
        internal const float InnerBandsDepth = (Bands - 1) * BandWidth;
        const int FlashCount = 4;
        const float FlashLife = 0.28f;

        // 비네트 메시: 테두리 칸 안쪽 면(직사각형) 둘레의 표본점 × 띠(안·바깥 두 고리씩, 단계 경계가 또렷하다) + 도트 사각형.
        const float SampleSpacing = 0.5f;
        /// <summary>비네트 구간 수(0 가장 안쪽 옅은 띠 … 2 짙은 띠, 3 화면 가장자리까지 이어지는 구간). 검사용.</summary>
        public const int Bands = 4;
        const int OuterBlendStrip = Bands;
        const int OuterFillStrip = Bands + 1;
        const float OuterEffectScale = .35f;
        // 띠의 진하기(× VignetteAlpha)와 먼지 색을 섞는 비율(어두운 배경에서도 단계가 보이게).
        static readonly float[] BandAlpha = { .25f, .5f, .75f, 1f };
        static readonly float[] BandLift = { .1f, .07f, .04f, 0f };

        // A) 박자 파동(평소): 박마다 단이 다음 짙은 단 쪽으로 이만큼(단 사이 진하기 차이의 비율) 짙어졌다가 BeatDecay 단계로 풀린다.
        /// <summary>박 간격(초): 긴장도 0이면 느린 박, 1이면 빠른 박. 검사용.</summary>
        public const float BeatSlowPeriod = 1.1f, BeatFastPeriod = .6f;
        const float BeatSweepGap = .05f;
        const float BeatShade = .6f;
        const float BeatWeak = .65f;
        // 박 뒤 경과 시간(초)까지의 세기: 들어오면 그대로 유지하다가 끊어서 풀린다(도트 게임식 계단 감쇠).
        static readonly float[] BeatDecayEnd = { .08f, .18f, .30f };
        static readonly float[] BeatDecayLevel = { 1f, .6f, .3f };
        // 등장: 띠마다 나타나기 시작하는 진행도(바깥 어둠부터)와 걸리는 폭, 끊는 단계 수.
        static readonly float[] RevealStart = { .65f, .45f, .25f, 0f };
        const float RevealSpan = .2f;
        const int RevealSteps = 3;
        // 사건 파동.
        const float PulseStep = .06f;
        const float PulseLift = .45f;
        const float PulseAfterglow = .2f;
        const float PulseLife = .5f;
        // 물결(경계에 닿음·물체가 지나감).
        const int RippleCount = 6;
        const float RippleSpeed = 12f;
        const float RippleWidth = 1.1f;
        const float RippleLife = .7f;
        const float RippleTint = .6f;
        const float ReducedRippleSpeed = .35f;
        // 위험 반응.
        const float ProximityDistance = 3.5f;
        const float ProximitySpread = 2.4f;
        const float ProximityLookAhead = .15f;
        const float ProximityTint = .5f;
        // E) 반짝이는 도트.
        /// <summary>도트 수(둘레 길이에 비례, 이 값까지). 검사용.</summary>
        public const int MaxDots = 64;
        const float DotSpacing = 2.5f;
        const float DotSize = .085f;
        const float DotGrid = .06f;
        const float DotAlpha = .55f;
        const float DotFadeDepth = .3f;

        readonly SpriteRenderer[] markers = new SpriteRenderer[8];
        readonly SpriteRenderer[] flashes = new SpriteRenderer[FlashCount];
        readonly float[] flashAge = new float[FlashCount];
        readonly bool[] flashAlongX = new bool[FlashCount];
        PaletteAsset palette;
        ArenaDef arena;
        ArenaDef vignetteArena;
        int nextFlash;
        Color accent;
        bool accentSet;

        GameObject vignetteObject;
        Mesh vignetteMesh;
        Material vignetteMaterial;
        Vector2[] samplePoint = new Vector2[0];
        Vector2[] sampleNormal = new Vector2[0];
        float[] sampleArc = new float[0];
        float[] outerJoin = new float[0];
        Vector3[] vertices = new Vector3[0];
        Color[] colors = new Color[0];
        int samples;
        float perimeter;
        int bandVertexCount;
        Vector2 vignetteHalfSize;
        Vector2 viewportHalfSize;
        Vector2Int viewportPixels;

        float beatPhase;
        float sinceBeat = 99f;
        float beatStrength;
        float matchTension;
        float entranceAway;
        bool showWarnings = true;
        float pulseAge = PulseLife;
        float pulseStrength;
        readonly float[] rippleArc = new float[RippleCount];
        readonly float[] rippleAge = new float[RippleCount];
        readonly float[] rippleStrength = new float[RippleCount];
        readonly Color[] rippleColor = new Color[RippleCount];
        int nextRipple;
        readonly Vector2[] bodies = new Vector2[2];
        readonly Vector2[] velocities = new Vector2[2];
        float bodyHalf;
        bool bodiesKnown;

        // 도트: 둘레 위 자리·법선, 처음 깊이(안쪽 면에서 바깥으로), 떠오르는 속도, 수명, 나이.
        int dots;
        readonly Vector2[] dotPoint = new Vector2[MaxDots];
        readonly Vector2[] dotNormal = new Vector2[MaxDots];
        readonly float[] dotDepth = new float[MaxDots];
        readonly float[] dotSpeed = new float[MaxDots];
        readonly float[] dotLife = new float[MaxDots];
        readonly float[] dotAge = new float[MaxDots];
        // 표시 전용 난수(시뮬레이션 난수와 무관).
        readonly System.Random random = new System.Random(7);
        readonly float[] reveal = new float[Bands];

        /// <summary>움직임 줄이기 설정(카메라·화면 효과와 같은 값). 순환 파동·도트를 끄고 사건 파동을 제자리 밝아짐으로 줄인다.</summary>
        public bool ReduceMotion { get; set; }
        /// <summary>지금 긴장도(0~1): 선수가 경계에 가까운 정도와 경기 긴장(SetMatchTension) 중 큰 쪽. 박이 빨라지고 세진다.</summary>
        public float Tension { get; private set; }
        /// <summary>지금 박 간격(초). 검사용.</summary>
        public float BeatPeriod => Mathf.Lerp(BeatSlowPeriod, BeatFastPeriod, Tension);
        /// <summary>지금 사건 파동 세기(0~1). 검사용.</summary>
        public float PulseLevel => pulseAge < PulseLife ? pulseStrength * (1f - pulseAge / PulseLife) : 0f;
        /// <summary>비네트 둘레 표본점 수. 검사용.</summary>
        public int VignetteSampleCount => samples;
        /// <summary>이 경기장의 도트 수. 검사용.</summary>
        public int DotCount => dots;
        public bool VignetteVisible => vignetteObject != null && vignetteObject.activeSelf;

        public void Setup(PaletteAsset paletteAsset, ShapeLibrary shapes)
        {
            palette = paletteAsset;
            if (vignetteObject == null)
            {
                vignetteObject = new GameObject("Boundary_Vignette");
                vignetteObject.transform.SetParent(transform, false);
                vignetteMesh = new Mesh { name = "BoundaryVignette" };
                vignetteMesh.MarkDynamic();
                vignetteObject.AddComponent<MeshFilter>().sharedMesh = vignetteMesh;
                var renderer = vignetteObject.AddComponent<MeshRenderer>();
                // 다른 경계 그림과 같은 무광 스프라이트 재질에 흰 텍스처를 씌워 정점 색만 보이게 한다(SlimeBodyView와 같은 방식).
                var source = ShapeLibrary.ActiveMaterial;
                vignetteMaterial = source != null ? new Material(source) : new Material(Shader.Find("Sprites/Default"));
                vignetteMaterial.hideFlags = HideFlags.DontSave;
                vignetteMaterial.mainTexture = Texture2D.whiteTexture;
                renderer.sharedMaterial = vignetteMaterial;
                renderer.sortingLayerName = SortingLayers.Background;
                renderer.sortingOrder = 50;
            }
            vignetteObject.SetActive(false);
            for (int i = 0; i < markers.Length; i++)
            {
                if (markers[i] == null)
                    markers[i] = ShapeLibrary.Create(transform, "Boundary_Marker", shapes.Square, SortingLayers.Fx, 0, palette.flash);
                markers[i].enabled = false;
            }
            for (int i = 0; i < FlashCount; i++)
            {
                if (flashes[i] == null)
                    flashes[i] = ShapeLibrary.Create(transform, "Boundary_Flash", shapes.Square, SortingLayers.Fx, 1, palette.flash);
                flashes[i].enabled = false;
                flashAge[i] = FlashLife;
            }
        }

        public void SetArena(ArenaDef value)
        {
            arena = value;
            Clear();
        }

        /// <summary>경기 긴장(0~1): 라운드·매치 포인트, 낮은 체력 등. MatchPresenter가 경기 상태로 정한다.</summary>
        public void SetMatchTension(float value) => matchTension = Mathf.Clamp01(value);

        float FrameScale => 1f + entranceAway * ArenaView.FrameZoom;

        public void SetViewport(Vector2 halfSize, Vector2Int pixelSize)
        {
            if (viewportHalfSize == halfSize && viewportPixels == pixelSize) return;
            viewportHalfSize = halfSize;
            viewportPixels = pixelSize;
            if (vignetteArena != null) PlaceOuterBand();
        }

        internal static Vector2 InnerHalfSize(ArenaDef arena) => new Vector2(
            Mathf.Min(arena.BoundaryHalfWidth, arena.HalfWidth - 1f),
            Mathf.Min(arena.BoundaryHalfHeight, arena.HalfHeight - 1f));

        /// <summary>
        /// 등장·퇴장: 테두리 벽 틀이 제자리에서 떨어진 정도(ArenaView.FrameAway, 0 제자리 ~ 1 가장 멀리). 비네트는 같은 배율로 커져 있고
        /// 띠는 바깥 어둠부터 한 단씩 나타난다. 0이 되는 순간 첫 박이 친다. 그동안 접근 표시·도트는 숨긴다.
        /// </summary>
        public void SetEntrance(float away, bool showWarnings = true)
        {
            away = Mathf.Clamp01(away);
            bool scaleChanged = entranceAway != away;
            if (entranceAway > 0f && away <= 0f) Beat(1f);
            entranceAway = away;
            this.showWarnings = showWarnings;
            if (!showWarnings) bodiesKnown = false;
            if (away > 0f || !showWarnings)
            {
                StrongestWarning = 0f;
                foreach (var marker in markers)
                    if (marker != null) marker.enabled = false;
            }
            if (vignetteObject != null) vignetteObject.transform.localScale = Vector3.one * FrameScale;
            if (scaleChanged && vignetteArena != null && viewportHalfSize != Vector2.zero) PlaceOuterBand();
        }

        /// <summary>등장·퇴장 중인지(벽 틀이 아직 제자리가 아님). 검사용.</summary>
        public float EntranceAway => entranceAway;

        void Beat(float strength)
        {
            beatPhase = 0f;
            sinceBeat = 0f;
            beatStrength = strength;
        }

        /// <summary>띠에 섞고 파동·도트에 쓰는 색(맵 테마의 먼지 색). 정하지 않으면 팔레트 기본 먼지 색.</summary>
        public void SetAccent(Color color)
        {
            accent = color;
            accentSet = true;
        }

        public void Clear()
        {
            foreach (var m in markers)
                if (m != null) m.enabled = false;
            for (int i = 0; i < FlashCount; i++)
            {
                if (flashes[i] != null) flashes[i].enabled = false;
                flashAge[i] = FlashLife;
            }
            for (int i = 0; i < RippleCount; i++) rippleAge[i] = RippleLife;
            pulseAge = PulseLife;
            pulseStrength = 0f;
            bodiesKnown = false;
            vignetteArena = null;
            if (vignetteObject != null) vignetteObject.SetActive(false);
        }

        /// <summary>현재 보이는 접근 표시의 가장 진한 불투명도(테스트·캡처 확인용).</summary>
        public float StrongestWarning { get; private set; }

        /// <summary>두 캐릭터 몸 가운데 위치로 비네트·접근 표시를 갱신한다.</summary>
        public void Render(Vector2 body0, Vector2 body1, float half) => Render(body0, body1, half, Vector2.zero, Vector2.zero);

        /// <param name="velocity0">선수 속도(위험 반응이 날아오는 쪽을 조금 미리 본다).</param>
        public void Render(Vector2 body0, Vector2 body1, float half, Vector2 velocity0, Vector2 velocity1, int absentSlot = -1)
        {
            StrongestWarning = 0f;
            if (arena == null || !arena.HasBoundary)
            {
                foreach (var m in markers) m.enabled = false;
                if (vignetteObject != null) vignetteObject.SetActive(false);
                vignetteArena = null;
                bodiesKnown = false;
                return;
            }
            if (vignetteArena != arena)
                PlaceVignette();
            bodies[0] = body0;
            bodies[1] = body1;
            velocities[0] = velocity0;
            velocities[1] = velocity1;
            bodyHalf = half;
            bodiesKnown = showWarnings;
            float bx = arena.BoundaryHalfWidth, by = arena.BoundaryHalfHeight;
            float near = 0f;
            for (int k = 0; k < 2; k++)
            {
                if (k == absentSlot) continue;
                var b = k == 0 ? body0 : body1;
                float gap = Mathf.Min(bx - half - Mathf.Abs(b.x), by - half - Mathf.Abs(b.y));
                near = Mathf.Max(near, Mathf.Clamp01(1f - gap / ProximityDistance));
            }
            Tension = Mathf.Max(near, matchTension);
            for (int k = 0; k < 2; k++)
            {
                var p = k == 0 ? body0 : body1;
                var color = palette.FighterBody(k);
                if (entranceAway > 0f || !showWarnings)
                {
                    for (int side = 0; side < 4; side++) markers[k * 4 + side].enabled = false;
                    continue;
                }
                Mark(k * 4 + 0, bx - half - p.x, new Vector2(bx, p.y), false, color);
                Mark(k * 4 + 1, bx - half + p.x, new Vector2(-bx, p.y), false, color);
                Mark(k * 4 + 2, by - half - p.y, new Vector2(p.x, by), true, color);
                Mark(k * 4 + 3, by - half + p.y, new Vector2(p.x, -by), true, color);
            }
        }

        /// <summary>
        /// 경기 사건의 박자: 타격·벽 충돌·지형 파괴·KO 때 밝은 색 파동이 바깥에서 안쪽으로 한 번 지나간다(0~1).
        /// </summary>
        public void Pulse(float strength)
        {
            strength = Mathf.Clamp01(strength);
            if (strength <= 0f) return;
            pulseStrength = Mathf.Max(PulseLevel, strength);
            pulseAge = 0f;
            // 박을 이 사건에 다시 맞춘다: 밝은 사건 파동이 이번 박이고, 다음 평소 박은 한 박 뒤다.
            beatPhase = 0f;
            sinceBeat = 99f;
        }

        void PlaceVignette()
        {
            vignetteArena = arena;
            // 비네트는 항상 테두리 칸 안쪽 면에서 시작한다(2026-11-28). 원래 경계가 있던 맵은 경계와 같은 자리이고,
            // 테두리 벽을 깨는 맵(경계가 경기장 끝)은 벽 아래에 같은 띠가 깔려 있다가 벽이 깨진 틈으로 드러난다.
            vignetteHalfSize = InnerHalfSize(arena);
            BuildSamples(vignetteHalfSize.x, vignetteHalfSize.y);
            dots = Mathf.Clamp(Mathf.RoundToInt(perimeter / DotSpacing), 0, MaxDots);
            int strips = OuterFillStrip + 1;
            bandVertexCount = samples * strips * 2;
            int count = bandVertexCount + MaxDots * 4;
            if (vertices.Length != count)
            {
                vertices = new Vector3[count];
                colors = new Color[count];
            }
            var triangles = new int[samples * strips * 6 + MaxDots * 6];
            int t = 0;
            for (int band = 0; band < strips; band++)
            {
                int inner = band * 2 * samples, outer = inner + samples;
                float near = Mathf.Min(band, Bands - 1) * BandWidth;
                float far = Mathf.Min(band + 1, Bands - 1) * BandWidth;
                for (int i = 0; i < samples; i++)
                {
                    int j = (i + 1) % samples;
                    triangles[t++] = inner + i; triangles[t++] = inner + j; triangles[t++] = outer + j;
                    triangles[t++] = inner + i; triangles[t++] = outer + j; triangles[t++] = outer + i;
                    vertices[inner + i] = samplePoint[i] + sampleNormal[i] * near;
                    vertices[outer + i] = samplePoint[i] + sampleNormal[i] * far;
                }
            }
            PlaceOuterBand();
            for (int d = 0; d < MaxDots; d++)
            {
                int v = bandVertexCount + d * 4;
                triangles[t++] = v; triangles[t++] = v + 1; triangles[t++] = v + 2;
                triangles[t++] = v; triangles[t++] = v + 2; triangles[t++] = v + 3;
            }
            for (int d = 0; d < dots; d++)
            {
                SpawnDot(d);
                dotAge[d] = (float)random.NextDouble() * dotLife[d]; // 처음부터 고르게 퍼져 있게.
            }
            vignetteMesh.Clear();
            UpdateVignette();
            vignetteMesh.vertices = vertices;
            vignetteMesh.uv = new Vector2[count];
            vignetteMesh.colors = colors;
            vignetteMesh.triangles = triangles;
            var bounds = (vignetteHalfSize + Vector2.one * VignetteReach) * 2f;
            vignetteMesh.bounds = new Bounds(Vector3.zero, new Vector3(bounds.x, bounds.y, 1f));
            vignetteObject.SetActive(true);
        }

        void PlaceOuterBand()
        {
            var blendWidth = Vector2.zero;
            var taperWidth = Vector2.one * BandWidth;
            if (viewportPixels.x > 0 && viewportPixels.y > 0 && viewportHalfSize.x > 0f && viewportHalfSize.y > 0f)
            {
                var half = viewportHalfSize / FrameScale;
                var unitsPerPixel = new Vector2(2f * half.x / viewportPixels.x, 2f * half.y / viewportPixels.y);
                var margin = half - vignetteHalfSize - Vector2.one * InnerBandsDepth;
                // 등장 중 화면에 걸린 때도 보이는 바깥 폭은 같은 픽셀 수를 쓴다.
                float pixels = Mathf.Clamp(Mathf.Min(margin.x / unitsPerPixel.x, margin.y / unitsPerPixel.y), 0f, OuterDarknessPixels);
                var available = Vector2.one * (VignetteReach - InnerBandsDepth);
                taperWidth = Vector2.Min(unitsPerPixel * pixels, available);
                blendWidth = Vector2.Min(Vector2.Max(Vector2.zero, margin - taperWidth), available - taperWidth);
            }
            int outside = (Bands - 1) * 2 * samples;
            int blend = OuterBlendStrip * 2 * samples;
            int fill = OuterFillStrip * 2 * samples;
            // 여분과 21px 구간을 같은 그라데이션으로 이으며, 카메라 흔들림 때도 화면 밖까지 채운다.
            for (int i = 0; i < samples; i++)
            {
                var normal = sampleNormal[i];
                var start = samplePoint[i] + normal * InnerBandsDepth;
                var bridge = Vector2.Scale(normal, blendWidth);
                var span = bridge + Vector2.Scale(normal, taperWidth);
                float depth = span.magnitude;
                outerJoin[i] = depth > 0f ? bridge.magnitude / depth : 0f;
                vertices[blend + i] = start;
                vertices[outside + i] = vertices[blend + samples + i] = start + bridge;
                vertices[outside + samples + i] = vertices[fill + i] = start + span;
                vertices[fill + samples + i] = samplePoint[i] + normal * VignetteReach;
            }
        }

        /// <summary>안쪽 면 둘레를 반시계로 돈다. 모서리는 대각 법선(크기 √2)이라 바깥 고리도 직각 모서리가 된다.</summary>
        void BuildSamples(float ex, float ey)
        {
            int nx = Mathf.Max(1, Mathf.CeilToInt(2f * ex / SampleSpacing)), ny = Mathf.Max(1, Mathf.CeilToInt(2f * ey / SampleSpacing));
            samples = 2 * nx + 2 * ny;
            if (samplePoint.Length != samples)
            {
                samplePoint = new Vector2[samples];
                sampleNormal = new Vector2[samples];
                sampleArc = new float[samples];
                outerJoin = new float[samples];
            }
            int n = 0;
            void Edge(Vector2 from, Vector2 to, int steps, Vector2 cornerNormal, Vector2 normal)
            {
                for (int s = 0; s < steps; s++)
                {
                    samplePoint[n] = Vector2.Lerp(from, to, s / (float)steps);
                    sampleNormal[n] = s == 0 ? cornerNormal : normal;
                    n++;
                }
            }
            Edge(new Vector2(-ex, -ey), new Vector2(ex, -ey), nx, new Vector2(-1f, -1f), Vector2.down);
            Edge(new Vector2(ex, -ey), new Vector2(ex, ey), ny, new Vector2(1f, -1f), Vector2.right);
            Edge(new Vector2(ex, ey), new Vector2(-ex, ey), nx, new Vector2(1f, 1f), Vector2.up);
            Edge(new Vector2(-ex, ey), new Vector2(-ex, -ey), ny, new Vector2(-1f, 1f), Vector2.left);
            float arc = 0f;
            for (int i = 0; i < samples; i++)
            {
                sampleArc[i] = arc;
                arc += Vector2.Distance(samplePoint[i], samplePoint[(i + 1) % samples]);
            }
            perimeter = arc;
        }

        /// <summary>둘레 위 아무 자리(모서리 제외)에 새 도트를 둔다: 짙은 띠~어둠 속에서 시작해 안쪽으로 떠오른다.</summary>
        void SpawnDot(int d)
        {
            int i = random.Next(samples);
            int j = (i + 1) % samples;
            if (sampleNormal[j].x != 0f && sampleNormal[j].y != 0f) j = i; // 다음 점이 모서리면 이 점에 둔다.
            dotPoint[d] = Vector2.Lerp(samplePoint[i], samplePoint[j], (float)random.NextDouble());
            dotNormal[d] = sampleNormal[j].x != 0f && sampleNormal[j].y != 0f ? sampleNormal[(j + 1) % samples] : sampleNormal[j];
            dotDepth[d] = .5f + 1.3f * (float)random.NextDouble();
            dotSpeed[d] = .15f + .2f * (float)random.NextDouble();
            dotLife[d] = 2.2f + 1.8f * (float)random.NextDouble();
            dotAge[d] = 0f;
        }

        /// <summary>그 점에서 가장 가까운 비네트 둘레 표본점 번호(비네트가 없으면 −1).</summary>
        public int NearestVignetteSample(Vector2 point)
        {
            int best = -1;
            float bestDistance = float.MaxValue;
            for (int i = 0; i < samples; i++)
            {
                float d = (samplePoint[i] - point).sqrMagnitude;
                if (d < bestDistance) { bestDistance = d; best = i; }
            }
            return best;
        }

        /// <summary>단계 띠 band의 안쪽 가장자리 위치(이 물체 기준). 검사용.</summary>
        public Vector2 BandInner(int sample, int band) => vertices[band * 2 * samples + sample];
        /// <summary>단계 띠의 바깥 가장자리 위치. 검사용.</summary>
        public Vector2 BandOuter(int sample, int band) => vertices[(band * 2 + 1) * samples + sample];
        /// <summary>단계 띠의 색(메시에 넣은 값). 검사용.</summary>
        public Color BandColor(int sample, int band) => colors[band * 2 * samples + sample];
        /// <summary>띠의 바깥 가장자리 색. 검사용.</summary>
        public Color BandOuterColor(int sample, int band) => colors[(band * 2 + 1) * samples + sample];
        /// <summary>도트의 가운데 위치와 색. 검사용.</summary>
        public Vector2 DotCenter(int dot) => (vertices[bandVertexCount + dot * 4] + vertices[bandVertexCount + dot * 4 + 2]) * .5f;
        public Color DotColor(int dot) => colors[bandVertexCount + dot * 4];

        /// <summary>경계에 닿은 순간: 닿은 점에 짧은 막대가 번쩍였다 사라진다(그 선수 색).</summary>
        public void Hit(Vector2 point, Vector2 normal) => Hit(point, normal, palette.flash);

        /// <param name="strength">파동과 물결의 세기. 강한 경계 충돌은 1, 면역 중이거나 일반 이동으로 위 경계에 닿으면 0.4.</param>
        public void Hit(Vector2 point, Vector2 normal, Color color, float strength = 1f)
        {
            int i = nextFlash;
            nextFlash = (nextFlash + 1) % FlashCount;
            flashAge[i] = 0f;
            flashAlongX[i] = Mathf.Abs(normal.y) > Mathf.Abs(normal.x);
            flashes[i].enabled = true;
            flashes[i].color = color;
            flashes[i].transform.localPosition = point;
            Ripple(point, color, strength);
            Pulse(.7f * Mathf.Clamp01(strength));
            Tick(0f);
        }

        /// <summary>물체(상자·조각)가 경계를 지나 밖으로 나간 자리: 사건 파동 없이 작은 색 물결만.</summary>
        public void Cross(Vector2 point, Color color, float strength = .4f) => Ripple(point, color, strength);

        void Ripple(Vector2 point, Color color, float strength)
        {
            int at = NearestVignetteSample(point);
            if (at < 0) return;
            int r = nextRipple;
            nextRipple = (nextRipple + 1) % RippleCount;
            rippleArc[r] = sampleArc[at];
            rippleAge[r] = 0f;
            rippleStrength[r] = Mathf.Clamp01(strength);
            rippleColor[r] = color;
        }

        public void Tick(float dt)
        {
            for (int i = 0; i < FlashCount; i++)
            {
                if (flashAge[i] >= FlashLife)
                    continue;
                flashAge[i] += dt;
                float t = Mathf.Clamp01(flashAge[i] / FlashLife);
                if (t >= 1f)
                {
                    flashes[i].enabled = false;
                    continue;
                }
                float length = Mathf.Lerp(0.8f, 1.8f, 1f - (1f - t) * (1f - t));
                float width = Mathf.Lerp(0.2f, 0.06f, t);
                var c = flashes[i].color;
                c.a = 0.9f * (1f - t);
                flashes[i].color = c;
                ShapeLibrary.SetSize(flashes[i], flashAlongX[i] ? length : width, flashAlongX[i] ? width : length);
            }
            if (dt > 0f)
            {
                sinceBeat += dt;
                if (!ReduceMotion && entranceAway <= 0f)
                {
                    beatPhase += dt / BeatPeriod;
                    if (beatPhase >= 1f) Beat(Mathf.Lerp(BeatWeak, 1f, Tension));
                }
                if (pulseAge < PulseLife) pulseAge += dt;
                for (int i = 0; i < RippleCount; i++)
                    if (rippleAge[i] < RippleLife) rippleAge[i] += dt;
                for (int d = 0; d < dots; d++)
                {
                    dotAge[d] += dt;
                    if (dotAge[d] >= dotLife[d]) SpawnDot(d);
                }
            }
            if (vignetteArena != null && vignetteObject != null && vignetteObject.activeSelf)
            {
                UpdateVignette();
                vignetteMesh.vertices = vertices;
                vignetteMesh.colors = colors;
            }
        }

        /// <summary>
        /// 박이 치면 화면 가장자리(3)부터 BeatSweepGap초 간격으로 안쪽까지 짙어진다.
        /// 가장 안쪽에 닿은 뒤 모든 띠가 동시에 풀린다. ReduceMotion이면 짙어지지 않는다.
        /// </summary>
        float ShadeAt(int band)
        {
            if (ReduceMotion || sinceBeat < (Bands - 1 - band) * BeatSweepGap) return 0f;
            float t = sinceBeat - (Bands - 1) * BeatSweepGap;
            for (int k = 0; k < BeatDecayEnd.Length; k++)
                if (t < BeatDecayEnd[k]) return BeatShade * beatStrength * BeatDecayLevel[k];
            return 0f;
        }

        /// <summary>등장 중 띠 band가 보이는 비율(바깥 어둠부터 한 단씩, RevealSteps 단계로 끊는다).</summary>
        float RevealAt(int band)
        {
            if (entranceAway <= 0f) return 1f;
            float t = Mathf.Clamp01((1f - entranceAway - RevealStart[band]) / RevealSpan);
            return Mathf.Floor(t * RevealSteps) / RevealSteps;
        }

        /// <summary>
        /// 띠 band가 이번 프레임에 받는 사건 파동 밝기: 바깥 어둠(3)부터 가장 안쪽 띠(0)까지 빠르고 밝게 한 번 지나가며 지나간 단에 잔광을 남긴다
        /// (ReduceMotion이면 모든 단이 함께 밝아졌다 사라진다).
        /// </summary>
        float WaveAt(int band)
        {
            float lift = 0f;
            if (pulseAge < PulseLife)
            {
                if (ReduceMotion)
                    lift = Mathf.Max(lift, PulseLift * .5f * PulseLevel);
                else
                {
                    int lit = Bands - 1 - Mathf.FloorToInt(pulseAge / PulseStep);
                    float p = lit == band ? PulseLift : lit == band - 1 ? PulseAfterglow : 0f;
                    lift = Mathf.Max(lift, p * pulseStrength);
                }
            }
            return lift;
        }

        void UpdateVignette()
        {
            // MonoBehaviour 필드 초기화에서는 색 공간을 읽을 수 없어 여기서 읽는다.
            bool linearColor = QualitySettings.activeColorSpace == ColorSpace.Linear;
            var baseColor = palette.bgBase;
            var lift = accentSet ? accent : palette.mote;
            float bx = arena.BoundaryHalfWidth, by = arena.BoundaryHalfHeight;
            float rippleSpeed = RippleSpeed * (ReduceMotion ? ReducedRippleSpeed : 1f);
            float wave0 = WaveAt(0), wave1 = WaveAt(1), wave2 = WaveAt(2), wave3 = WaveAt(3);
            float shade0 = ShadeAt(0), shade1 = ShadeAt(1), shade2 = ShadeAt(2), shade3 = ShadeAt(3);
            for (int band = 0; band < Bands; band++) reveal[band] = RevealAt(band);
            for (int i = 0; i < samples; i++)
            {
                var p = samplePoint[i];
                var normal = sampleNormal[i];

                // 위험 반응: 이 표본점이 속한 변 쪽 경계까지 선수의 거리(지금과 조금 뒤 중 가까운 쪽)와, 변을 따라 떨어진 거리. 3단계로 끊는다.
                float near = 0f;
                Color nearColor = baseColor;
                if (bodiesKnown)
                {
                    for (int k = 0; k < 2; k++)
                    {
                        float w = SideProximity(bodies[k], p, normal, bx, by);
                        if (velocities[k] != Vector2.zero)
                            w = Mathf.Max(w, SideProximity(bodies[k] + velocities[k] * ProximityLookAhead, p, normal, bx, by));
                        if (w > near) { near = w; nearColor = palette.FighterBody(k); }
                    }
                    near = Mathf.Round(near * 3f) / 3f;
                }

                // 물결: 닿은 점에서 둘레를 따라 양쪽으로 퍼지는 색 띠. 4단계로 끊는다.
                float ripple = 0f;
                Color waveColor = baseColor;
                for (int r = 0; r < RippleCount; r++)
                {
                    if (rippleAge[r] >= RippleLife) continue;
                    float d = Mathf.Abs(sampleArc[i] - rippleArc[r]);
                    d = Mathf.Min(d, perimeter - d);
                    float x = (d - rippleAge[r] * rippleSpeed) / RippleWidth;
                    float fade = 1f - rippleAge[r] / RippleLife;
                    float w = Mathf.Exp(-x * x) * fade * fade * rippleStrength[r];
                    if (w > ripple) { ripple = w; waveColor = rippleColor[r]; }
                }
                ripple = Mathf.Round(ripple * 4f) / 4f;

                var waveTint = Color.Lerp(lift, nearColor, near);
                for (int band = 0; band < Bands; band++)
                {
                    float wave = band == 0 ? wave0 : band == 1 ? wave1 : band == 2 ? wave2 : wave3;
                    var c = Color.Lerp(baseColor, lift, BandLift[band]);
                    bool outer = band == Bands - 1;
                    if (!outer)
                        c = Color.Lerp(c, nearColor, ProximityTint * near);
                    c = Color.Lerp(c, waveColor, RippleTint * ripple * (outer ? OuterEffectScale : 1f));
                    c = Color.Lerp(c, waveTint, wave);
                    if (linearColor) c = c.linear;
                    float shade = band == 0 ? shade0 : band == 1 ? shade1 : band == 2 ? shade2 : shade3;
                    float alpha = outer
                        ? Mathf.Lerp(VignetteAlpha, 1f, shade * OuterEffectScale)
                        : VignetteAlpha * Mathf.Lerp(BandAlpha[band], BandAlpha[band + 1], shade);
                    c.a = reveal[band] * alpha;
                    int a = band * 2 * samples + i;
                    colors[a] = colors[a + samples] = c;
                }
                int outside = (Bands - 1) * 2 * samples + i;
                int blend = OuterBlendStrip * 2 * samples + i;
                int fill = OuterFillStrip * 2 * samples + i;
                var start = colors[outside - samples];
                var end = colors[outside + samples];
                colors[blend] = start;
                colors[blend + samples] = colors[outside] = Color.Lerp(start, end, outerJoin[i]);
                colors[fill] = colors[fill + samples] = end;
            }

            // E) 반짝이는 도트: 도트 격자에 맞춰 안쪽으로 떠오르고, 밝기는 4단계로 깜빡인다. 안쪽 면에 가까워지면 사라진다.
            var dotColor = lift;
            if (linearColor) dotColor = dotColor.linear;
            float boost = PulseLevel * .5f;
            for (int d = 0; d < MaxDots; d++)
            {
                int v = bandVertexCount + d * 4;
                float alpha = 0f;
                Vector2 at = Vector2.zero;
                if (d < dots && !ReduceMotion && entranceAway <= 0f)
                {
                    float depth = dotDepth[d] - dotSpeed[d] * dotAge[d];
                    depth = Mathf.Round(depth / DotGrid) * DotGrid;
                    float twinkle = Mathf.Round(Mathf.Sin(Mathf.PI * Mathf.Clamp01(dotAge[d] / dotLife[d])) * 3f) / 3f;
                    alpha = Mathf.Clamp01((twinkle + boost) * DotAlpha * Mathf.Clamp01(depth / DotFadeDepth));
                    at = dotPoint[d] + dotNormal[d] * depth;
                    at = new Vector2(Mathf.Round(at.x / DotGrid) * DotGrid, Mathf.Round(at.y / DotGrid) * DotGrid);
                }
                float h = DotSize * .5f;
                vertices[v] = new Vector3(at.x - h, at.y - h, 0f);
                vertices[v + 1] = new Vector3(at.x + h, at.y - h, 0f);
                vertices[v + 2] = new Vector3(at.x + h, at.y + h, 0f);
                vertices[v + 3] = new Vector3(at.x - h, at.y + h, 0f);
                var c = dotColor;
                c.a = alpha;
                colors[v] = colors[v + 1] = colors[v + 2] = colors[v + 3] = c;
            }
        }

        /// <summary>선수(position)가 이 표본점이 속한 변의 경계에 얼마나 가까운지(0~1).</summary>
        float SideProximity(Vector2 position, Vector2 sample, Vector2 normal, float bx, float by)
        {
            float w = 0f;
            if (normal.x != 0f && Mathf.Sign(position.x) == Mathf.Sign(normal.x))
                w = Mathf.Max(w, Proximity(bx - bodyHalf - Mathf.Abs(position.x), sample.y - position.y));
            if (normal.y != 0f && Mathf.Sign(position.y) == Mathf.Sign(normal.y))
                w = Mathf.Max(w, Proximity(by - bodyHalf - Mathf.Abs(position.y), sample.x - position.x));
            return w;
        }

        /// <param name="gap">선수 몸과 그 변 경계 사이 거리.</param>
        /// <param name="along">변을 따라 잰 선수와 표본점 사이 거리.</param>
        static float Proximity(float gap, float along)
        {
            float near = Mathf.Clamp01(1f - gap / ProximityDistance);
            if (near <= 0f) return 0f;
            float x = along / ProximitySpread;
            return near * near * Mathf.Exp(-x * x);
        }

        void Mark(int index, float distance, Vector2 at, bool alongX, Color color)
        {
            var sr = markers[index];
            if (distance >= WarningDistance)
            {
                sr.enabled = false;
                return;
            }
            float near = Mathf.Clamp01(1f - distance / WarningDistance);
            float alpha = WarningMaxAlpha * near;
            StrongestWarning = Mathf.Max(StrongestWarning, alpha);
            sr.enabled = true;
            sr.color = PaletteAsset.WithAlpha(color, alpha);
            sr.transform.localPosition = at;
            float length = Mathf.Lerp(0.6f, 1.3f, near);
            ShapeLibrary.SetSize(sr, alongX ? length : WarningWidth, alongX ? WarningWidth : length);
        }

        void OnDestroy()
        {
            if (vignetteMesh != null)
            {
                if (Application.isPlaying) Destroy(vignetteMesh); else DestroyImmediate(vignetteMesh);
            }
            if (vignetteMaterial != null)
            {
                if (Application.isPlaying) Destroy(vignetteMaterial); else DestroyImmediate(vignetteMaterial);
            }
        }
    }
}
