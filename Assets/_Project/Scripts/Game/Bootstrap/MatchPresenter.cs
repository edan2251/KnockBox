using Knockbox.Presentation;
using Knockbox.Simulation;
using UnityEngine;

namespace Knockbox.Game
{
    /// <summary>
    /// MatchRunner의 상태와 이벤트를 연출 계층에 넘긴다. 연출은 상태를 읽기만 하고 시뮬레이션에 쓰지 않는다.
    /// 연출 시간은 시뮬레이션 시간((틱 + 보간 비율) / 60)으로 진행한다. 멈추면 연출도 멈추고,
    /// 캡처처럼 한 틱씩 진행해도 실제 플레이와 같은 모습이 나온다.
    /// 타격 연출(05-presentation.md 4절)은 여러 연출을 같은 순간에 겹친다: 번쩍임, 떨림, 파편, 고리, 흔들림, 확대, 효과음.
    /// </summary>
    [RequireComponent(typeof(MatchRunner))]
    public sealed class MatchPresenter : MonoBehaviour
    {
        const int EventQueueCapacity = 256;
        const float MaxFrameDt = 0.1f;
        const float Frame = 1f / 60f;
        const float PreparationBrightness = .65f;

        [SerializeField] PaletteAsset palette;
        [SerializeField] ShapeLibrary shapes;
        [SerializeField] SfxLibrary sfx;
        [SerializeField] bool showDebugLabels = true;

        [SerializeField] MatchRunner runner;
        [SerializeField] BackgroundView background;
        [SerializeField] PostFx postFx;
        [SerializeField] ArenaView arenaView;
        [SerializeField] PropView propView;
        [SerializeField] PropShadowView propShadows;
        [SerializeField] FighterShadowView fighterShadows;
        [SerializeField] BoundaryView boundaryView;
        [SerializeField] FighterView fighter0;
        [SerializeField] FighterView fighter1;
        [SerializeField] DustPool dust;
        [SerializeField] ImpactFx fx;
        /// <summary>리워크 3단계: 없어진 파괴 칸 숨김과 큰 파편 그림(비어 있으면 실행 중에 만든다).</summary>
        [SerializeField] TerrainBreakView terrainBreakView;
        uint shadowKey;
        [SerializeField] HudView hud;
        [SerializeField] SfxPlayer sfxPlayer;
        [SerializeField] CameraRig cameraRig;
        [SerializeField, Range(.5f, 2f), InspectorName("연결 상자 타격 강조")]
        [Tooltip("연결 상자가 깨질 때 화면 반동과 확대의 강도입니다. 충돌·피해·관통 감속에는 영향이 없습니다.")]
        float connectorImpact = 1f;
        [SerializeField] DebugStateLabels labels;
        /// <summary>디버그 글자(상태, 틱, 설정 줄). 빌드에서는 기본으로 숨기고 F12로 켠다(08 6절). 에디터는 켠 채 시작.</summary>
        bool debugText;
        bool fighterLabelsAllowed = true;
        [SerializeField] HitboxOverlay overlay;
        [SerializeField] AimLineView aimLine;
        [SerializeField] HelpOverlay help;
        [SerializeField] KoShatter koShatter;
        [SerializeField, Tooltip("세트 패자의 모놀리스 카드 선택 무대. 비어 있으면 기존 카드 선택 UI를 사용합니다.")]
        UI.CardPickStage cardPickStage;
        /// <summary>카드 선택 무대가 소품을 숨겼는지. 무대가 끝난 첫 프레임에 되살린다.</summary>
        bool stagePresented;
        readonly bool[] shattered = new bool[2];
        int countdownKey = -1;
        readonly WorldRendererBrightness worldBrightness = new WorldRendererBrightness();
        public float PreparedWorldBrightness => worldBrightness.Brightness;

        readonly SimEvent[] queue = new SimEvent[EventQueueCapacity];
        int queued;
        double lastSimTime;
        double fragmentRattleAt = double.PositiveInfinity;
        // 투척 점멸 도착의 "팟"(출발 "쉭"보다 BlinkPopDelay 늦게, 2026-12-09).
        double blinkPopAt = double.PositiveInfinity;
        const float BlinkPopDelay = .05f;
        /// <summary>투척 점멸 도착: 출발 자리 몸이 빠져나가는 시간·투명도, 도착 윤곽 투명도, 이동선이 번쩍이는 시간·굵기(몸 크기 배)·투명도.</summary>
        const float BlinkOriginLife = .22f, BlinkOriginAlpha = .7f, BlinkArriveAlpha = .5f, BlinkBeamLife = .14f, BlinkBeamWidth = .2f, BlinkBeamAlpha = .8f;
        // 묶음 던지기(2026-12-08 카드 4단계 연출 피드백): 한 프레임에 모인 선수별 조각 던지기를 모아 한 번의 큰 연출로 낸다(한 개면 예전과 같음).
        readonly float[] sweepAngleScratch = new float[ImpactFx.SweepFieldMaxPoints];
        readonly float[] sweepReachScratch = new float[ImpactFx.SweepFieldMaxPoints];
        readonly float[] sweepBaseReach = new float[ImpactFx.SweepFieldRays];
        int sweepOutlineCount, sweepOutlineReserve;
        // 범위 윤곽 다듬기(2026-12-08 "바닥에 딱 맞지 않는다" 피드백): 고른 광선 사이에서 실제 닿는 거리가 두 광선을 이은 직선과
        // 이만큼(칸) 넘게 다르면(바닥·벽과 원이 만나는 모서리, 상자 모서리의 끊김) 가운데 광선을 더 쏴서 꼭짓점을 넣는다.
        const float SweepOutlineTolerance = .01f;
        const int SweepOutlineDepth = 6;
        // 싹쓸이 빨아들이기(2026-12-08 사용자 요청 "상대도 같이"): 범위가 뜬 뒤 시간과 최대 거리, 그 범위로 잡힌 상대를 끌어올
        // 출발 그림 위치. 시뮬레이션은 잡는 틱에 상대를 손에 두므로, 그림만 시전 자리에서 손으로 범위와 같은 박자로 끌려온다.
        readonly float[] sweepAge = { ImpactFx.SweepFieldLife, ImpactFx.SweepFieldLife };
        readonly float[] sweepReach = new float[2];
        readonly bool[] sweepReeling = new bool[2];
        readonly bool[] sweepLanded = new bool[2];
        readonly Vector2[] sweepReelFrom = new Vector2[2];
        // 그물이 뜬 지 몇 초에 상대가 잡혔는가, 잡히기 전 마지막으로 그린 상대 위치(2026-12-09 싹쓸이 판정 구간: 구간 중간에 잡혀도 그물을 탄다).
        readonly float[] sweepReelCaught = new float[2];
        readonly Vector2[] sweepVictimLast = new Vector2[2];
        readonly int[] thrownShards = new int[2];
        readonly Vector2[] thrownAt = new Vector2[2];
        readonly Vector2[] thrownDir = new Vector2[2];
        int renderedRound;
        bool renderedResults, renderedPractice;
        const float FreeSpaceExitSeconds = .35f;
        double freeSpaceExitAt = -1;
        float freeSpaceBuild;
        Vector2 freeSpaceExitFighterScale;
        bool rebuildAfterFreeSpaceExit;
        SimWorld dismissedFreeSpace;
        /// <summary>지금 그려진 맵. 시뮬레이션의 현재 맵(라운드마다 바뀔 수 있다)과 다르면 다시 그린다.</summary>
        ArenaDef builtArena;

        // 디버그 글자 아래줄: 바뀔 때만 새로 만든다.
        string footer;
        string footerArena;
        SimConfig footerConfig;
        IInputSource footerP2;
        DummyBehavior footerDummy;
        string footerPreset;
        bool footerRecording;
        bool footerPlayback;

        public PaletteAsset Palette
        {
            get => palette;
            set => palette = value;
        }

        public FighterView Fighter(int index) => index == 0 ? fighter0 : fighter1;
        public ShapeLibrary Shapes => shapes;
        public DustPool Dust => dust;
        public ImpactFx Fx => fx;
        public CameraRig CameraRig => cameraRig;
        /// <summary>
        /// 옵션의 번쩍임 단계(2026-11-30): 0 끄기 · 1 하 · 2 중 · 3 상(기본). 상은 기존 그대로, 중은 화면 섬광·색수차를 절반으로,
        /// 하는 예전 "강한 섬광 줄이기 켬"(화면 섬광 없음·색수차 없음·경계 파동 줄임), 끄기는 하에 더해 KO 빛 번짐도 뺀다.
        /// </summary>
        public int FlashLevel { get; set; } = 3;
        /// <summary>옵션의 화면 흔들림 단계(0 끄기 ~ 3 상). 흔들림 배율은 CameraRig.ShakeScale, 여기서는 경계 파동 줄임만 정한다.</summary>
        public int ShakeLevel { get; set; } = 3;
        /// <summary>예전 강한 섬광 줄이기(CP6)와 같은 뜻: 번쩍임 하 이하. 켜면 하, 끄면 상.</summary>
        public bool ReduceFlash { get => FlashLevel <= 1; set => FlashLevel = value ? 1 : 3; }
        float FlashStrength => FlashLevel >= 3 ? 1f : FlashLevel == 2 ? .5f : 0f;
        public SfxPlayer SfxPlayer => sfxPlayer;
        public MusicPlayer Music { get; private set; }
        public OutputLimiter AudioOutput { get; private set; }
        public bool OverlayVisible => overlay != null && overlay.gameObject.activeSelf;

        /// <summary>현재 폼 표시 방식(10 문서 5.1, HOME). 연출만 바뀐다.</summary>
        public SfxLibrary Library => sfx;
        public HudView Hud => hud;
        public HelpOverlay Help => help;
        public KoShatter KoShatter => koShatter;
        public UI.CardPickStage CardPickStage => cardPickStage;
        /// <summary>지금 화면에 그린 맵(카드 선택 무대 중이면 선택 맵).</summary>
        public ArenaDef BuiltArena => builtArena;

        /// <summary>연출 물리(KO 파편)를 켜고 끈다. 시뮬레이션 결과와 무관해야 한다(CP8-5).</summary>
        public bool PresentationPhysics
        {
            get => koShatter == null || koShatter.PhysicsEnabled;
            set
            {
                if (koShatter != null)
                    koShatter.PhysicsEnabled = value;
            }
        }

        /// <summary>마지막 LateUpdate에서 쓴 연출 dt(초).</summary>
        public float LastDt { get; private set; }

        [SerializeField] bool authoredOwners;
        public bool AuthoredOwners => authoredOwners;

        void Awake()
        {
            runner ??= GetComponent<MatchRunner>();
            if (palette == null)
                palette = ScriptableObject.CreateInstance<PaletteAsset>();
            if (shapes == null)
                shapes = ScriptableObject.CreateInstance<ShapeLibrary>();
            shapes.Activate();

            background = Reuse(background, "Background");
            arenaView = Reuse(arenaView, "Arena");
            propView = Reuse(propView, "Props");
            propShadows = Reuse(propShadows, "PropShadows");
            propShadows.Setup(palette, ShapeLibrary.ActiveMaterial);
            fighterShadows = Reuse(fighterShadows, "FighterShadows");
            fighterShadows.Setup(palette, ShapeLibrary.ActiveMaterial);
            fighter0 = CreateFighter(0);
            fighter1 = CreateFighter(1);
            dust = Reuse(dust, "Dust");
            dust.Setup(palette, shapes);
            boundaryView = Reuse(boundaryView, "Boundary");
            boundaryView.Setup(palette, shapes);
            fx = Reuse(fx, "Impact_Fx");
            terrainBreakView = Reuse(terrainBreakView, "Terrain_Breaks");
            terrainBreakView.Setup(palette, shapes);
            fx.Setup(palette, shapes);
            koShatter = Reuse(koShatter, "KO_Shatter");
            koShatter.Setup(palette, shapes);
            hud = Reuse(hud, "Hud");
            hud.Setup(palette, shapes);
            sfxPlayer = Reuse(sfxPlayer, "Sfx");
            sfxPlayer.Setup(sfx);
            Music = sfxPlayer.GetComponent<MusicPlayer>() ?? sfxPlayer.gameObject.AddComponent<MusicPlayer>();
            // 최종 출력 리미터는 AudioListener와 같은 오브젝트에 있어야 전체 소리에 걸린다(F-2).
            var listener = Object.FindFirstObjectByType<AudioListener>();
            if (listener != null)
                AudioOutput = listener.GetComponent<OutputLimiter>() ?? listener.gameObject.AddComponent<OutputLimiter>();
            if (showDebugLabels)
            {
                labels = Reuse(labels, "Debug_Labels");
                // 파이터 위 상태 글자와 위 틱 줄은 어두운 배경 위(uiSub), 아래 설정 줄은 바닥 테두리 지형 위(ink).
                labels.Setup(palette.uiSub, palette.ink);
                debugText = Application.isEditor;
            }
            overlay = Reuse(overlay, "Hitbox_Overlay");
            overlay.Setup(palette, shapes);
            aimLine = Reuse(aimLine, "Aim_Line");
            aimLine.Setup(palette, shapes);
            overlay.gameObject.SetActive(false);
            help = Reuse(help, "Help");
            help.Setup(palette, shapes, runner.BrawlExperiment);
            help.Visible = false;

            var cam = cameraRig != null ? cameraRig.GetComponent<Camera>() : Camera.main;
            if (cam != null)
            {
                cam.backgroundColor = palette.bgBase;
                cameraRig = cam.GetComponent<CameraRig>() ?? cam.gameObject.AddComponent<CameraRig>();
            }
            postFx = Reuse(postFx, "Post_Fx");
            postFx.Setup(cam);

            runner.MatchBegan += OnMatchBegan;
            runner.Ticked += OnTicked;
            if (runner.World != null)
                OnMatchBegan(runner);
        }

        void OnDestroy()
        {
            worldBrightness.Dispose();
            // 연습 상대의 표시 색 덮어쓰기는 저장되지 않지만, 에디터에서 같은 팔레트 에셋이 다음 실행까지 남지 않게 지운다.
            if (palette != null)
            {
                palette.SetFighterDisplayOverride(0, null);
                palette.SetFighterDisplayOverride(1, null);
            }
            if (runner == null)
                return;
            runner.MatchBegan -= OnMatchBegan;
            runner.Ticked -= OnTicked;
        }

        void OnDisable() => worldBrightness.SetBrightness(1);

        T Reuse<T>(T existing, string name) where T : Component
        {
            if(existing != null)return existing;
            if(authoredOwners)throw new System.InvalidOperationException("Missing Main presentation reference: "+name);
            return Create<T>(name);
        }

        T Create<T>(string name) where T : Component
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            return go.AddComponent<T>();
        }

        FighterView CreateFighter(int index)
        {
            var view = Reuse(index == 0 ? fighter0 : fighter1, $"Fighter_{index + 1}");
            view.Setup(index, palette, shapes);
            return view;
        }

        /// <summary>시나리오가 정한 테마(0 A 민트, 1 B 사이언, 2 C 슬레이트). -1이면 맵 짝 파일이 정한다.</summary>
        public int ThemeOverride { get; set; } = -1;

        public int ThemeIndex(ArenaDef arena)
        {
            int theme = ThemeOverride >= 0 ? ThemeOverride : runner.GetMeta(arena.Name).Theme;
            return Mathf.Clamp(theme, 0, palette.ThemeCount - 1);
        }

        /// <summary>주 광원 위치: 맵 짝 파일, 없으면 기본값.</summary>
        public Vector2 LightPosition(ArenaDef arena)
        {
            var meta = runner.GetMeta(arena.Name);
            return meta.HasLight ? meta.Light : BackgroundView.DefaultLight(arena);
        }

        public ArenaTheme CurrentTheme { get; private set; }
        public BackgroundView Background => background;
        public PostFx PostFx => postFx;

        /// <summary>맵을 그린다: 테마, 배경(빛과 그림자), 지형, KO 파편 충돌, 카메라 맞춤, HUD 위치.</summary>
        void BuildArena(ArenaDef arena)
        {
            fragmentRattleAt = double.PositiveInfinity;
            blinkPopAt = double.PositiveInfinity;
            freeSpaceBuild = 0f;
            var meta = runner.GetMeta(arena.Name);
            // 리워크 3단계: 새 맵·라운드는 모든 칸이 있는 모양으로 그린다(그림자 포함).
            TerrainDestruction.ResetArena(arena);
            shadowKey = arena.PieceShapeKey;
            terrainBreakView.ResetCells();
            BuildScenery(arena, meta);
            propView.Build(arena, CurrentTheme, shapes);
            // 리워크 3단계(2026-11-25): 떨어진 조각의 구조물 예비 몸은 상자 대신 잘린 모양으로 그린다(TerrainBreakView). 그림자는 모양 그대로 진다.
            for (int k = 0; k < arena.FragmentBodyCount; k++)
                propView.HideBody(arena.FragmentBody(k), true);
            propShadows.SetArena(arena, LightPosition(arena));
            boundaryView.SetArena(arena);
            // 비네트 단계 선은 그 맵의 먼지 색(어두운 배경에서도 경계가 보이게).
            boundaryView.SetAccent(CurrentTheme.Mote(palette));
            koShatter.BuildArena(arena);
            if (cameraRig != null)
                cameraRig.FitArena(arena);
            hud.SetArena(arena);
            worldBrightness.Rebuild(arenaView.transform, propView.transform, terrainBreakView.transform, fighter0.transform, fighter1.transform);
        }

        /// <summary>
        /// 리워크 3단계: 공유 맵의 칸 상태를 그리는 상태로 맞추고(발 디딤 찾기도 같은 상태를 본다), 없어진 칸을 숨기고 파편을 그린다.
        /// 칸이 새로 깨지면 그 칸의 그림자를 빼고 배경 그림자를 다시 굽는다.
        /// </summary>
        // 유성 꼬리(2026-12-08 피드백 "유성 꼬리도 만들어주세요"): 0·1 = 던져진 선수, 2~ = 던진 조각 자리. 표시 전용.
        const float MeteorTrailSpacing = .2f;
        readonly Vector2[] meteorTrailFrom = new Vector2[2 + TerrainState.FragmentCapacity];
        readonly bool[] meteorTrailOn = new bool[2 + TerrainState.FragmentCapacity];

        /// <summary>
        /// 유성화 카드로 던진 상대(박힘 기준 속도 이상일 때만, 그때 박히면 터진다)와 던진 조각이 날아가는 동안 불씨를 남긴다.
        /// 지금 그리는 상태에서 매 프레임 판단하고 시뮬레이션은 읽기만 한다. 2장이면 불씨가 굵고 많다.
        /// </summary>
        void RenderMeteorTrails(SimWorld world, in SimState s, bool stage, float dt)
        {
            var config = world.Config;
            // 연출 시간이 흐르지 않는 프레임(일시정지)에는 불씨를 쌓지 않는다.
            bool allowed = !stage && config.Match.PowerCards && world.Arena != null && dt > 0f;
            for (int k = 0; k < 2; k++)
            {
                var f = s.GetFighter(k);
                float radius = allowed ? Augments.MeteorRadius(s.GetFighter(1 - k).Augments, config) : 0f;
                bool on = radius > 0f && f.Action == ActionState.Thrown
                    && SimMath.Length(f.Velocity) >= config.Combat.Grab.ThrownSplatSpeed;
                EmitMeteorTrail(k, on, Fighter(k).transform.localPosition, radius, V(f.Velocity), config.HalfBody * 2f, config);
            }
            for (int i = 0; i < TerrainState.FragmentCapacity; i++)
            {
                float radius = 0f;
                var center = Vector2.zero;
                var velocity = Vector2.zero;
                if (allowed && s.Terrain.Enabled)
                {
                    var f = s.Terrain.GetFragment(i);
                    if (f.Mode == FragmentMode.Shot && (f.Holder == 0 || f.Holder == 1) && terrainBreakView.TryFragmentCenter(i, out center))
                    {
                        radius = Augments.MeteorRadius(s.GetFighter(f.Holder).Augments, config);
                        int body = world.Arena.FragmentBody(i);
                        if (body < s.Props.Count)
                            velocity = V(PropState.At(s.Props, body).Velocity);
                    }
                }
                EmitMeteorTrail(2 + i, radius > 0f, center, radius, velocity, .7f, config);
            }
        }

        // 투척 점멸(2026-12-09 카드 5단계): 점멸 대기 중 투척물 꼬리. 처음엔 던진 사람과 잇는 옅은 점선이었고, 같은 날 피드백
        // ("점선이 늘어나는 게 예쁘지 않다, 유성화처럼 날아가는 꼬리를 빛나게, 플레이어 색으로 누가 던졌는지")로 유성 꼬리와 같은 방식의
        // 빛나는 선수 색 꼬리로 바꿨다. 0·1 = 던져진 선수, 2~ = 던진 조각 자리. 표시 전용.
        /// <summary>점멸 꼬리 불씨 간격(월드), 처음 색의 흰색 섞는 정도, 투명도.</summary>
        const float BlinkTrailSpacing = .18f, BlinkTrailHot = .3f, BlinkTrailAlpha = .7f;
        readonly Vector2[] blinkTrailFrom = new Vector2[2 + TerrainState.FragmentCapacity];
        readonly bool[] blinkTrailOn = new bool[2 + TerrainState.FragmentCapacity];

        /// <summary>
        /// 점멸 대기 중인 선수(TerrainDestruction.BlinkWaiting)의 묶음 투척물(던진 상대·파편)이 날아가는 동안 던진 사람 색으로 빛나는 꼬리를 남긴다.
        /// 지금 그리는 상태에서 매 프레임 판단하고 시뮬레이션은 읽기만 한다(카드 번호는 읽지 않고 상태 기록만 본다).
        /// </summary>
        void RenderBlinkTrails(SimWorld world, in SimState s, bool stage, float dt)
        {
            var config = world.Config;
            // 연출 시간이 흐르지 않는 프레임(일시정지)에는 꼬리를 쌓지 않는다.
            bool allowed = !stage && config.Match.PowerCards && world.Arena != null && dt > 0f;
            for (int k = 0; k < 2; k++)
            {
                // 선수 k가 던져진 쪽이면 던진 사람은 1 - k.
                var thrower = s.GetFighter(1 - k);
                bool on = allowed && TerrainDestruction.BlinkWaiting(thrower) && TerrainDestruction.BlinkHasOpponent(thrower)
                    && s.GetFighter(k).Action == ActionState.Thrown;
                EmitBlinkTrail(k, on, Fighter(k).transform.localPosition, V(s.GetFighter(k).Velocity), config.HalfBody * 2f, 1 - k);
            }
            for (int i = 0; i < TerrainState.FragmentCapacity; i++)
            {
                bool on = false;
                int owner = 0;
                var center = Vector2.zero;
                var velocity = Vector2.zero;
                if (allowed && s.Terrain.Enabled)
                {
                    var f = s.Terrain.GetFragment(i);
                    if (f.Mode == FragmentMode.Shot && (f.Holder == 0 || f.Holder == 1)
                        && TerrainDestruction.BlinkWaiting(s.GetFighter(f.Holder)) && TerrainDestruction.BlinkHasShot(s.GetFighter(f.Holder), i)
                        && terrainBreakView.TryFragmentCenter(i, out center))
                    {
                        on = true;
                        owner = f.Holder;
                        int body = world.Arena.FragmentBody(i);
                        if (body < s.Props.Count)
                            velocity = V(PropState.At(s.Props, body).Velocity);
                    }
                }
                EmitBlinkTrail(2 + i, on, center, velocity, .7f, owner);
            }
        }

        /// <summary>
        /// 점멸 꼬리 한 프레임: 지난 프레임 자리부터 지금 자리까지, 투척물 조금 뒤에서 밝은 선수 색 → 선수 색으로 식는 작은 불씨.
        /// 같은 날 "날아가는 개체가 너무 밝고 크게 빛난다" 피드백으로 투척물을 덮던 머리 빛을 빼고 불씨를 작고 옅게, 투척물 뒤에서 시작하게 했다.
        /// </summary>
        void EmitBlinkTrail(int source, bool on, Vector2 at, Vector2 velocity, float size, int owner)
        {
            if (!on)
            {
                blinkTrailOn[source] = false;
                return;
            }
            var from = blinkTrailOn[source] ? blinkTrailFrom[source] : at;
            blinkTrailOn[source] = true;
            blinkTrailFrom[source] = at;
            var color = palette.FighterBody(owner);
            var hot = Color.Lerp(color, palette.flash, BlinkTrailHot);
            var back = velocity.sqrMagnitude > 1e-4f ? -velocity.normalized : Vector2.zero;
            // 투척물 그림을 덮지 않게 몸 반쯤 뒤에서 찍는다.
            var behind = back * size * .45f;
            float distance = Vector2.Distance(from, at);
            int count = Mathf.Clamp(Mathf.CeilToInt(distance / BlinkTrailSpacing), 1, 3);
            for (int n = 0; n < count; n++)
            {
                var p = Vector2.Lerp(from, at, (n + 1f) / count) + behind + new Vector2(fx.Random(-.05f, .05f), fx.Random(-.05f, .05f)) * size;
                var drift = back * fx.Random(.3f, .9f);
                float s0 = size * fx.Random(.28f, .4f);
                fx.Puff(p, drift, s0, s0 * .2f, fx.Random(.14f, .2f), hot, color, color, BlinkTrailAlpha);
            }
        }

        void EmitMeteorTrail(int source, bool on, Vector2 at, float radius, Vector2 velocity, float size, SimConfig config)
        {
            if (!on)
            {
                meteorTrailOn[source] = false;
                return;
            }
            var from = meteorTrailOn[source] ? meteorTrailFrom[source] : at;
            meteorTrailOn[source] = true;
            meteorTrailFrom[source] = at;
            var core = PaletteAsset.CardFxColors.MeteorCore;
            var fire = PaletteAsset.CardFxColors.MeteorFire;
            // 2장(반경이 1장보다 크다)이면 불씨가 굵고 촘촘하다.
            float strength = Mathf.Clamp(radius / Mathf.Max(.01f, config.Combat.PowerCards.MeteorRadius1), 1f, 1.6f);
            var back = velocity.sqrMagnitude > 1e-4f ? -velocity.normalized : Vector2.zero;
            // 머리: 몸·조각을 감싸는 짧은 불덩이(매 프레임 새로 덮는다).
            fx.Puff(at, Vector2.zero, size * .9f * strength, size * 1.15f * strength, .07f, core, fire, palette.hit, .55f);
            float distance = Vector2.Distance(from, at);
            int count = Mathf.Clamp(Mathf.CeilToInt(distance / (MeteorTrailSpacing / strength)), 1, 4);
            for (int n = 0; n < count; n++)
            {
                var p = Vector2.Lerp(from, at, (n + 1f) / count) + new Vector2(fx.Random(-.08f, .08f), fx.Random(-.08f, .08f)) * size;
                var drift = back * fx.Random(.6f, 1.6f) + new Vector2(fx.Random(-.5f, .5f), fx.Random(-.5f, .5f));
                float s0 = size * fx.Random(.45f, .65f) * strength;
                fx.Puff(p, drift, s0, s0 * .25f, fx.Random(.2f, .3f) * strength, core, fire, palette.hit, 1f, 1.5f);
            }
            if (fx.Random(0f, 1f) < .25f * strength)
            {
                var smoke = PaletteAsset.CardFxColors.MeteorSmoke;
                fx.Puff(at + back * size * .6f, back + Vector2.up * .4f, size * .4f, size * 1.1f, fx.Random(.35f, .5f),
                    smoke, smoke, palette.uiEmpty, .35f, 1f, .05f);
            }
        }

        void RenderTerrainBreaks(SimWorld world, in SimState previous, in SimState current, float alpha, float dt)
        {
            var arena = world.Arena;
            if (arena.PieceCount > 0 && arena == builtArena && arena.PieceShapeKey != shadowKey)
            {
                shadowKey = arena.PieceShapeKey;
                var meta = runner.GetMeta(arena.Name);
                background.Build(arena, CurrentTheme, palette, shapes, meta.HasLight ? meta.Light : BackgroundView.DefaultLight(arena), meta.Shadow);
            }
            terrainBreakView.Render(arenaView, arena, previous, current, alpha, CurrentTheme.terrain, world.Config, dt,
                runner.LastStepInput(0), runner.LastStepInput(1), CurrentTheme.prop);
        }

        /// <summary>벽꽝 지점 바로 안쪽이 부서지는 지형 조각인지(그 경우 금은 TerrainBreakView가 그린다).</summary>
        bool OnBreakableTerrain(Vector2 point, Vector2 normal)
        {
            var arena = runner != null && runner.World != null ? runner.World.Arena : null;
            if (arena == null || arena.PieceCount == 0)
                return false;
            var inside = point - normal * 0.08f;
            for (int slot = 0; slot < arena.PieceCount; slot++)
            {
                int box = arena.PieceBox(slot);
                if (arena.IsRemoved(box)) continue;
                ref readonly var b = ref arena.GetBox(box);
                bool hit = b.IsPolygon ? b.Polygon.Contains(new Vec2(inside.x, inside.y), 0.02f)
                    : inside.x >= b.MinX - 0.02f && inside.x <= b.MaxX + 0.02f && inside.y >= b.MinY - 0.02f && inside.y <= b.MaxY + 0.02f;
                if (hit) return true;
            }
            return false;
        }

        // 같은 틱 같은 선수가 부서지는 지형에 금을 냈으면 그 벽꽝은 부서지는 지형 연출로 그린다(깨진 가장자리에 부딪힌 경우).
        int terrainImpactTick = -1, terrainImpactFighter = -2;
        readonly float[] lastBumpAt = { -1f, -1f };

        readonly int[] chargeStageHeard = new int[2];

        /// <summary>
        /// 리워크 박치기 단계(2026-11-24): 충전이 1·2·3단에 들어서는 순간 딸깍 소리(단계마다 높아짐). 3단은 낮은 울림을 더해 상대도 알아챈다.
        /// 상태를 읽기만 한다(같은 틱을 여러 프레임 그려도 한 번).
        /// </summary>
        void PlayChargeStages(in SimState s, SimConfig config)
        {
            if (!config.Combat.Grip.Enabled)
                return;
            for (int k = 0; k < 2; k++)
            {
                int stage = FighterCombat.LungeStage(s.GetFighter(k), config);
                if (stage > chargeStageHeard[k])
                {
                    var cue = stage == 1 ? Sfx.Charge1 : stage == 2 ? Sfx.Charge2 : Sfx.Charge3;
                    sfxPlayer.Play(cue, .35f + stage * .15f);
                }
                chargeStageHeard[k] = stage;
            }
        }

        /// <summary>테마, 배경(빛과 그림자), 지형 그림. 경기 맵과 표시 전용 무대 맵이 함께 쓴다.</summary>
        void BuildScenery(ArenaDef arena, in ArenaMeta meta)
        {
            builtArena = arena;
            var light = meta.HasLight ? meta.Light : BackgroundView.DefaultLight(arena);
            CurrentTheme = ThemeOverride >= 0 ? palette.Theme(Mathf.Clamp(ThemeOverride, 0, palette.ThemeCount - 1)) : meta.ResolveTheme(palette);
            // 결과 공간(2026-11-20): 배경은 승자 색의 색조로 바뀐다(재구성 연출로 서서히 들어온다). 지형·구조물 색은 맵 테마 그대로.
            var world = runner.World;
            if (ThemeOverride < 0 && world != null && world.InResultsSpace && arena == world.ResultsArena)
                CurrentTheme = palette.ResultsTheme(CurrentTheme, SimWorld.ResultsWinner(world.State.Match));
            background.Build(arena, CurrentTheme, palette, shapes, light, meta.Shadow);
            propShadows.SetMaterials(background.ShadowMaterial, background.SurfaceBackground);
            fighterShadows.SetMaterial(background.ShadowMaterial);
            // 캐릭터 그림자는 실험 경기에서만(CR-004 D/E 피드백). 이전 장면의 측정 테스트는 그대로 둔다.
            fighterShadows.SetLight(light, runner.BrawlExperiment ? meta.Shadow : 0f);
            background.ResetMotes();
            arenaView.Build(arena, CurrentTheme, palette, shapes, meta.Ceiling);
        }

        /// <summary>
        /// 카드 선택 무대처럼 시뮬레이션과 무관한 맵을 화면에만 그린다. 시뮬레이션의 현재 맵·소품 상태는 그대로이며
        /// 다음 라운드(또는 RestoreMatchArena)에서 경기 맵을 다시 그린다.
        /// </summary>
        public void BuildStageArena(ArenaDef arena, in ArenaMeta meta)
        {
            BuildScenery(arena, meta);
            koShatter.Clear();
            if (cameraRig != null)
                cameraRig.FitArena(arena);
            worldBrightness.Rebuild(arenaView.transform, propView.transform, terrainBreakView.transform, fighter0.transform, fighter1.transform);
        }

        /// <summary>무대가 같은 라운드 안에서 끝났을 때 시뮬레이션의 현재 맵으로 되돌린다.</summary>
        public void RestoreMatchArena()
        {
            if (runner.World != null && builtArena != runner.World.Arena)
                BuildArena(runner.World.Arena);
        }

        /// <summary>
        /// 카드 선택 무대의 한 프레임: 선택 맵을 세워 두고 고르는 패자만 보이게 한다. 경기 소품·KO 조각·월드 HUD는 숨긴다(상단 승점·하단 획득 목록은 FrontendView가 그대로 보인다).
        /// FrontendView의 화면 처리 뒤에 불러 같은 프레임의 기존 퇴장 표시를 덮는다. 판정 상태는 바꾸지 않는다.
        /// floorProgress는 바닥 재구성 진행도(배경도 이에 맞춰 서서히 켜짐), pickerVisible이 거짓이면 패자를 숨기고(위에서 떨어지기 전),
        /// light는 조명 밝기(0~1), pulseElapsed는 켜진 뒤 밝기 펄스 경과초(-1 없음), exit(0~1)은 확정 뒤 퇴장 진행도(전투 맵 퇴장처럼 지형이 빠지고 배경이 꺼짐)다.
        /// </summary>
        public void PresentCardPickStage(int picker, float floorProgress, bool pickerVisible, float light, float pulseElapsed, float exit)
        {
            stagePresented = true;
            light = Mathf.Clamp01(light);
            exit = Mathf.Clamp01(exit);
            if (exit > 0) arenaView.PresentTransition(exit, false);
            else arenaView.PresentTransition(Mathf.Clamp01(floorProgress), true);
            float opacity = exit > 0 ? 1 - UI.FrontendMotion.Smooth(exit) : UI.FrontendMotion.Out(Mathf.Clamp01(floorProgress));
            background.SetTransitionOpacity(opacity);
            background.SetRoundLightLevel(light);
            background.SetRoundLightPulse(light >= 1 ? pulseElapsed : -1);
            background.SetShadowVisibility(light * (1 - exit));
            worldBrightness.SetBrightness(Mathf.Lerp(PreparationBrightness, 1, light));
            propView.gameObject.SetActive(false);
            propShadows.gameObject.SetActive(false);
            // 리워크 3단계(2026-11-26): 전투 맵의 금·떨어진 조각도 선택 무대에서는 숨긴다.
            terrainBreakView.gameObject.SetActive(false);
            koShatter.gameObject.SetActive(false);
            fighter0.transform.localScale = Vector3.one * (picker == 0 && pickerVisible ? 1 : .0001f);
            fighter1.transform.localScale = Vector3.one * (picker == 1 && pickerVisible ? 1 : .0001f);
            hud.gameObject.SetActive(false);
            // 캐릭터 그림자는 숨긴 승자 자리에도 그려지므로 선택 장면에서는 끈다(비석 그림자는 무대가 그린다).
            fighterShadows.gameObject.SetActive(false);
            aimLine.gameObject.SetActive(false);
            boundaryView.gameObject.SetActive(false);
            fx.gameObject.SetActive(true);
            dust.gameObject.SetActive(true);
        }

        void OnMatchBegan(MatchRunner r)
        {
            if (freeSpaceExitAt >= 0)
            {
                rebuildAfterFreeSpaceExit = true;
                queued = 0;
                return;
            }
            ResetMatchPresentation(r);
        }

        void ResetMatchPresentation(MatchRunner r)
        {
            dismissedFreeSpace = null;
            BuildArena(r.World.Arena);
            postFx.ResetEffects();
            shattered[0] = shattered[1] = false;
            countdownKey = -1;
            fighter0.ResetPose();
            fighter1.ResetPose();
            dust.Clear();
            fx.Clear();
            propView.ResetFeedback();
            overlay.ClearPower();
            if (cameraRig != null)
                cameraRig.ResetEffects();
            renderedRound = r.World.State.Match.Round;
            renderedResults = r.World.InFreeSpace || r.World.InLobbyExit;
            renderedPractice = r.World.InPractice;
            queued = 0;
            lastSimTime = SimTime();
        }

        internal void BeginFreeSpaceExit()
        {
            if (freeSpaceExitAt >= 0 || builtArena == null) return;
            freeSpaceExitAt = Time.unscaledTimeAsDouble;
            freeSpaceExitFighterScale = new Vector2(fighter0.transform.localScale.x, fighter1.transform.localScale.x);
            GetComponent<UI.FrontendController>()?.View?.HideResultSign();
            lobbyMarkers?.Hide();
            for (int slot = 0; slot < 2; slot++)
                readyMarkers?.Render(false, slot, Vector2.zero, false, Time.unscaledTime);
        }

        // 화면에 그려진 맵만 잠시 보관한다. 방 나가기와 재대전 판정은 기존 틱에 진행한다.
        bool PresentFreeSpaceExit(SimWorld world)
        {
            float t = Mathf.Clamp01((float)(Time.unscaledTimeAsDouble - freeSpaceExitAt) / FreeSpaceExitSeconds);
            bool reverseEntry = freeSpaceBuild < 1f;
            float progress = reverseEntry ? freeSpaceBuild * (1f - t) : t;
            float opacity = reverseEntry ? UI.FrontendMotion.Out(progress) : 1f - UI.FrontendMotion.Smooth(t);
            float roundLight = reverseEntry ? 0f : UI.FrontendView.RoundLight(MatchPhase.KO, true, 1f, t);
            float fighterScale = 1f - UI.FrontendMotion.Out(t);
            PresentFrontendStage(progress, reverseEntry, opacity, freeSpaceExitFighterScale.x * fighterScale,
                freeSpaceExitFighterScale.y * fighterScale, 0f, false, roundLight, animateFreeSpaceBoundary: true);
            float dt = Mathf.Min(Time.unscaledDeltaTime, MaxFrameDt);
            if (cameraRig != null) boundaryView.SetViewport(cameraRig.ViewportHalfSize, cameraRig.ViewportPixels);
            boundaryView.Tick(dt);
            dust.Tick(dt);
            fx.Tick(dt, cameraRig != null ? (Vector2)cameraRig.transform.position : Vector2.zero);
            postFx.Tick(dt);
            if (t < 1f) return true;

            freeSpaceExitAt = -1;
            if (rebuildAfterFreeSpaceExit)
            {
                rebuildAfterFreeSpaceExit = false;
                ResetMatchPresentation(runner);
            }
            else if (world.InFreeSpace)
            {
                // 연습 결과에서 나가면 월드가 메뉴 뒤에 남을 수 있다.
                dismissedFreeSpace = world;
            }
            return dismissedFreeSpace == world;
        }

        /// <summary>틱마다 이벤트를 모아 두었다가 LateUpdate에서 연출로 소비한다.</summary>
        void OnTicked(MatchRunner r)
        {
            var events = r.EventWorld.Events;
            for (int i = 0; i < events.Count && queued < EventQueueCapacity; i++)
                queue[queued++] = events[i];
        }

        double SimTime() => (runner.World.State.Tick + (double)runner.RenderAlpha) / SimConfig.TickRate;

        /// <summary>디버그 글자를 끄면 측정(CP3-5)에서 글자 갱신 할당이 빠진다.</summary>
        public void SetDebugLabels(bool visible)
        {
            if (labels != null)
                labels.gameObject.SetActive(visible);
        }

        /// <summary>파이터 위 상태 글자만 켜고 끈다(위·아래 설정 줄은 그대로). 봇 영상은 끈다.</summary>
        public void SetFighterLabels(bool visible) => fighterLabelsAllowed = visible;

        public bool DebugTextVisible => debugText;

        /// <summary>F12: 디버그 글자 전체. 꺼져 있어도 입력 기록·재생 중에는 설정 줄(REC·REPLAY)이 보인다.</summary>
        public void SetDebugText(bool visible) => debugText = visible;

        /// <summary>F3 판정 오버레이.</summary>
        public void SetOverlay(bool visible)
        {
            if (overlay != null)
                overlay.gameObject.SetActive(visible);
        }

        void LateUpdate() => RenderFrame();

        /// <summary>한 프레임 연출. LateUpdate가 부르며, 측정 테스트가 직접 부를 수도 있다.</summary>
        public void RenderFrame()
        {
            var world = runner.World;
            if (world == null || (dismissedFreeSpace == world && world.InFreeSpace)) return;
            double now = SimTime();
            float dt = Mathf.Clamp((float)(now - lastSimTime), 0f, MaxFrameDt);
            lastSimTime = now;
            LastDt = dt;

            // 재대결이 확정되면(1라운드 Countdown, 경기 시작 선택(2026-12-05)을 켠 설정은 그 선택 단계) 결과 공간 퇴장 연출을 먼저 보인다.
            if (freeSpaceExitAt < 0 && renderedResults && builtArena == world.ResultsArena
                && world.ResultsArena != null && (world.State.Match.Phase == MatchPhase.Countdown || world.State.Match.InOpening))
            {
                if (runner.FrontendWorld.InResultsSpace) return;
                BeginFreeSpaceExit();
            }
            if (freeSpaceExitAt >= 0 && PresentFreeSpaceExit(world)) return;

            // 이전 프레임의 연출 오프셋은 IK/그림자 계산 전에 제거한다.
            fighter0.transform.localScale = fighter1.transform.localScale = Vector3.one;
            if (now >= fragmentRattleAt)
            {
                sfxPlayer.Play(Sfx.FragLand, .22f);
                fragmentRattleAt = double.PositiveInfinity;
            }
            if (now >= blinkPopAt)
            {
                sfxPlayer.Play(Sfx.Dash, .5f, 2f);
                blinkPopAt = double.PositiveInfinity;
            }
            for (int i = 0; i < queued; i++)
                Consume(queue[i]);
            queued = 0;
            PresentShardThrows();

            var previous = runner.PreviousState;
            var current = world.State;
            float alpha = runner.RenderAlpha;
            // 결과 공간에서 새 경기로 나간 순간도 새 라운드로 본다. 1라운드에 끝난 경기(검수 단축키)는 재시작 뒤에도
            // 라운드 번호가 1로 같아, 번호만 비교하면 결과 공간 맵을 계속 그렸다(2026-11-16 CP1 버그).
            // 로비 → 첫 경기 전환(LobbyExit)도 로비 맵을 그대로 그린다. 1라운드 Countdown이 되면 새 경기로 보고 경기 맵을 만든다.
            bool inResults = world.InFreeSpace || world.InLobbyExit;
            bool leftResults = renderedResults && !inResults;
            renderedResults = inResults;
            // 연습 자유 공간 → 대결(2026-11-30): 라운드 번호는 1로 같지만 두 선수가 시작 위치로 옮겨지고 지형이 처음 상태로 돌아가므로 새 경기로 본다.
            bool leftPractice = renderedPractice && !world.InPractice;
            renderedPractice = world.InPractice;
            leftResults |= leftPractice;
            if (current.Match.Round != renderedRound || leftResults)
            {
                // 새 라운드(또는 새 경기): 시작 위치로 순간 이동했으므로 보간하지 않고 발을 새로 디딘다.
                // 맵 순환(CP12)이면 맵도 바뀌었다.
                renderedRound = current.Match.Round;
                runner.ClearDisplayCorrection();
                if (leftResults)
                    for (int k = 0; k < 2; k++)
                        if (shattered[k]) Fighter(k).SetShattered(false);
                propView.ResetFeedback();
                if (world.Arena != builtArena)
                {
                    BuildArena(world.Arena);
                    fx.Clear();
                    dust.Clear();
                }
                fighter0.ResetPose();
                fighter1.ResetPose();
                koShatter.Clear();
                shattered[0] = shattered[1] = false;
                ClearSweepReel();
                alpha = 1f;
            }
            // 결과 공간: 같은 라운드 안에서 경기 맵이 결과 공간 맵으로 바뀐다. 새 경기(라운드 변경)는 위에서 다시 그린다.
            if (inResults && world.Arena != builtArena)
            {
                BuildArena(world.Arena);
                fx.Clear();
                dust.Clear();
                fighter0.ResetPose();
                fighter1.ResetPose();
                koShatter.Clear();
                for (int k = 0; k < 2; k++)
                {
                    if (shattered[k]) Fighter(k).SetShattered(false);
                    shattered[k] = false;
                }
                alpha = 1f;
            }
            // 카드 선택 무대: 화면에만 선택 맵을 그리고 패자를 표시 전용 상태로 세운다(시뮬레이션 상태는 읽기만 한다).
            bool stage = cardPickStage != null && cardPickStage.BeginFrame();
            if (!stage && stagePresented)
            {
                propView.gameObject.SetActive(true);
                terrainBreakView.gameObject.SetActive(true);
                stagePresented = false;
            }
            var draw0Previous = previous.Fighter0; var draw0 = current.Fighter0;
            var draw1Previous = previous.Fighter1; var draw1 = current.Fighter1;
            if (stage && cardPickStage.TryGetFighter(0, out var stand0)) draw0Previous = draw0 = stand0;
            if (stage && cardPickStage.TryGetFighter(1, out var stand1)) draw1Previous = draw1 = stand1;
            TerrainDestruction.Sync(current, world.Arena);
            propView.TickFeedback(dt);
            propView.Render(previous.Props, current.Props, alpha);
            RenderTerrainBreaks(world, previous, current, alpha, dt);
            var confirmed = runner.FrontendWorld;
            PlayChargeStages(confirmed.State, confirmed.Config);
            // 정사각 슬라임 캐릭터(2026-11-26): 슬라임 조작 경기(로비·결과·카드 무대 포함)는 같은 FighterView가 슬라임 윤곽으로 그린다.
            bool slime = world.Config.Combat.Grip.SlimeHandling;
            help?.SetSlimeControls(world.Config.Combat.Grip.SlimeHandling);
            fighter0.SetSlime(slime);
            fighter1.SetSlime(slime);
            fighter0.Render(draw0Previous, draw0, alpha, dt, world.Arena, world.Config);
            fighter1.Render(draw1Previous, draw1, alpha, dt, world.Arena, world.Config);
            UpdateSweepReel(current, stage, dt);
            if (slime)
            {
                Vector2 delta = fighter1.transform.localPosition - fighter0.transform.localPosition;
                var carry0 = stage ? default : terrainBreakView.HeldPose(0);
                var carry1 = stage ? default : terrainBreakView.HeldPose(1);
                fighter0.RenderSlime(draw0, draw1, dt, world.Config, delta, stage ? default : runner.LastStepInput(0),
                    carry0.Offset, carry0.Pull);
                fighter1.RenderSlime(draw1, draw0, dt, world.Config, -delta, stage ? default : runner.LastStepInput(1),
                    carry1.Offset, carry1.Pull);
            }
            ApplyPredictionCorrection(stage, current);
            RenderMeteorTrails(world, current, stage, dt);
            RenderBlinkTrails(world, current, stage, dt);
            // 빨려 드는 끝은 몸 그림 가운데(충돌 상자보다 VisualLift 위)라 다 들어가면 몸에 가려진다.
            fx.FollowSweepField(0, (Vector2)fighter0.transform.localPosition + new Vector2(0f, FighterView.VisualLift));
            fx.FollowSweepField(1, (Vector2)fighter1.transform.localPosition + new Vector2(0f, FighterView.VisualLift));
            aimLine.Render(runner, alpha);
            if (world.InFreeSpace || world.InPractice) UpdateResultsKnockout(current, world.Config);
            else UpdateKnockout(current, world.Config);
            UpdateCountdownSound(confirmed.State, confirmed.Config);
            dust.Tick(dt);
            koShatter.Tick(dt);
            background.Tick(dt);
            if (cameraRig != null)
            {
                cameraRig.Tick(dt);
                postFx.ReduceMotion = cameraRig.ReduceMotion || ReduceFlash;
            }
            postFx.Strength = FlashStrength;
            boundaryView.ReduceMotion = (cameraRig != null && cameraRig.ReduceMotion) || ReduceFlash || ShakeLevel <= 1;
            // 카메라와 같은 확정 타격 사건에서 얻은 광원 위치를 세 종류의 그림자에 같은 프레임에 적용한다.
            var movingLight = background.BaseLightPosition + (cameraRig != null ? cameraRig.LightOffset : Vector2.zero);
            background.SetLight(movingLight);
            propShadows.SetLight(movingLight);
            fighterShadows.SetLight(movingLight, runner.BrawlExperiment ? runner.GetMeta(world.Arena.Name).Shadow : 0);
            propShadows.Render(propView, current.Props);
            // 실제로 그린 몸 윤곽(슬라임 외곽선 포함)에 맞춘 그림자.
            fighterShadows.Render(fighter0, fighter1);
            postFx.Tick(dt);
            fx.Tick(dt, cameraRig != null ? (Vector2)cameraRig.transform.position : Vector2.zero);

            Vector2 body0 = fighter0.transform.localPosition;
            Vector2 body1 = fighter1.transform.localPosition;
            var frontend = GetComponent<UI.FrontendController>();
            hud.Render(current, body0 + new Vector2(0f, FighterView.VisualLift), body1 + new Vector2(0f, FighterView.VisualLift),
                world.Config.Match, Augments.MaxHealth(current.Fighter0.Augments, world.Config), Augments.MaxHealth(current.Fighter1.Augments, world.Config), dt);
            hud.SetFlow = !world.Config.Rules.LegacyMatch;
            hud.RenderAugments(body0 + new Vector2(0f, FighterView.VisualLift), body1 + new Vector2(0f, FighterView.VisualLift));
            if (labels != null && labels.gameObject.activeSelf)
            {
                bool recordingOrReplay = runner.Recording != null || runner.Playback != null;
                labels.SetVisibility(debugText, debugText || recordingOrReplay, debugText && fighterLabelsAllowed);
                labels.Render(current, body0, body1, Footer(world));
            }
            if (overlay.gameObject.activeSelf)
                overlay.Render(current, world.Config, dt);
            if (frontend != null && frontend.View != null) frontend.View.PresentMatchFrame();
            else worldBrightness.SetBrightness(1);
            // 벽과 비네트의 배율·띠 투명도를 같은 프레임에 적용한다.
            if (cameraRig != null) boundaryView.SetViewport(cameraRig.ViewportHalfSize, cameraRig.ViewportPixels);
            boundaryView.SetMatchTension(MatchTension(current, world.Config));
            boundaryView.Render(V(current.Fighter0.Position), V(current.Fighter1.Position), world.Config.HalfBody,
                V(current.Fighter0.Velocity), V(current.Fighter1.Velocity), runner.AbsentSlot);
            RippleObjectsLeaving(world.Arena, previous.Props, current.Props);
            boundaryView.Tick(dt);
            if (stage) cardPickStage.Present();
            RenderReadyMarkers(current, world.Config);
            RenderLobbyMarkers(current, world);
        }

        UI.LobbyHeadMarkers lobbyMarkers;
        bool lobbyMarkersVisible, lobbyReady0, lobbyReady1, lobbyMarkersSolo, lobbyCanReady, lobbyShowOther = true;
        int lobbyLocalSlot;
        string lobbyReadyLabel = "[R] 준비";
        readonly Vector2[] markerHeads = new Vector2[2];
        readonly bool[] markerShown = new bool[2];
        // 머리 위 이름(2026-11-21 닉네임): 화면(FrontendController)이 내 닉네임·상대가 보낸 닉네임으로 매 프레임 정한다. 비어 있으면 P1/P2.
        readonly string[] playerNames = { "P1", "P2" };

        /// <summary>화면에 쓰는 선수 이름(닉네임, 없으면 P1/P2). 로비·경기 점수판·카드 선택·결과 머리 위가 같은 이름을 쓴다.</summary>
        public string PlayerName(int slot) => playerNames[slot == 1 ? 1 : 0];

        public void SetPlayerNames(string p1, string p2)
        {
            playerNames[0] = string.IsNullOrEmpty(p1) ? "P1" : p1;
            playerNames[1] = string.IsNullOrEmpty(p2) ? "P2" : p2;
            if (hud != null) hud.SetNames(playerNames[0], playerNames[1]);
        }

        /// <summary>메인 화면에서 이름을 고치는 동안 그 선수의 머리 위 이름 글자만 숨긴다(-1이면 모두 보임). 삼각형은 남는다.</summary>
        public int HiddenLobbyName { get; set; } = -1;

        /// <summary>머리 위 표시 전체의 투명도(메인 화면 공간이 닫힐 때 빠르게 사라진다). 기본 1.</summary>
        public float LobbyMarkerFade { get; set; } = 1f;
        public Color? MenuPreviewColor { get; set; }

        /// <summary>머리 위 이름 글자의 월드 가운데·크기(보이는 동안만). 메인 화면의 이름 고치기 자리에 쓴다.</summary>
        public bool TryGetLobbyName(int slot, out Vector3 center, out Vector2 size, out float fontWorldHeight)
        {
            center = default; size = default; fontWorldHeight = 0f;
            return lobbyMarkers != null && lobbyMarkersVisible && lobbyMarkers.TryGetLabel(slot, out center, out size, out fontWorldHeight);
        }

        /// <summary>
        /// 로비의 머리 위 "준비 상태 + P1/P2 + 삼각형" 표시(2026-11-19). 화면(FrontendController)이 내 준비 의도와 상대의 확정 입력으로 매 프레임 정한다.
        /// 내 머리 위는 "[R] 준비"(아직 준비할 수 없으면 흐리게), 상대는 "준비 전", 준비하면 "준비 완료". 혼자 기다릴 때는 상태 줄을 띄우지 않는다.
        /// </summary>
        /// <param name="readyLabel">내 선수의 준비 안내(로비 "[R] 준비", 결과 공간 "[R] 재대전").</param>
        /// <param name="showOther">상대 머리 위에 "준비 전"을 띄울지(연습 결과 공간은 한쪽 준비로 다시 시작하므로 띄우지 않는다).</param>
        public void SetLobbyMarkers(bool visible, bool readyP1, bool readyP2, int localSlot = 0, bool canReady = false, bool solo = true,
            string readyLabel = "[R] 준비", bool showOther = true)
        {
            lobbyReadyLabel = readyLabel; lobbyShowOther = showOther;
            lobbyMarkersVisible = visible;
            lobbyReady0 = readyP1;
            lobbyReady1 = readyP2;
            lobbyLocalSlot = localSlot; lobbyCanReady = canReady; lobbyMarkersSolo = solo;
        }

        // 연습 자유 공간의 머리 위 안내(2026-11-30): 내 머리 위 "[R] 대결 시작", 상대 머리 위 "[B] 봇 켜기/끄기". 상대 이름은 봇을 켜기 전까지 회색.
        bool practiceMarkers, practiceOpponentActive;
        readonly string[] practiceStatus = { "", "" };
        readonly float[] practiceStatusFade = { 1f, 1f };

        /// <summary>회색 이름(연습의 움직이지 않는 허수아비). 화면 상단 이름 줄도 같은 색을 쓴다.</summary>
        public static Color InactiveNameColor => PaletteAsset.FrontendDefaults.InactiveName;

        /// <summary>
        /// 연습 자유 공간의 머리 위 안내. 켜져 있으면 SetLobbyMarkers의 준비 상태 대신 이 글자를 쓴다(이름·삼각형은 같다).
        /// 상대가 잡혀 있거나 날아가는 동안은 상대의 안내 줄만 흐려진다(이름은 그대로).
        /// </summary>
        public void SetPracticeMarkers(bool active, string localStatus = "", string opponentStatus = "", bool opponentActive = false)
        {
            practiceMarkers = active;
            practiceStatus[0] = localStatus ?? "";
            practiceStatus[1] = opponentStatus ?? "";
            practiceOpponentActive = opponentActive;
            if (active) lobbyMarkersVisible = true;
        }

        // 연습 봇 난이도 고르기(2026-12-07): 내 머리 위는 "준비 중" + 점 물결, 상대 머리 위 상태 줄 자리는 고르기 줄.
        bool practiceWaiting;
        UI.LobbyHeadMarkers.Choice? practiceChoice;

        /// <summary>
        /// 연습 대결 준비(자유 연습의 R 예약·난이도 고르기, 결과 공간의 재대전 난이도 고르기). waiting이면 내 머리 위 상태 줄을 "준비 중"과 점 세 개 물결로 바꾸고,
        /// choice가 있으면 상대 머리 위 상태 줄 자리에 고르기 줄을 띄운다. 연습 안내(SetPracticeMarkers)·결과 공간 표시(SetLobbyMarkers) 모두에 겹친다.
        /// </summary>
        public void SetPracticeChoice(bool waiting, UI.LobbyHeadMarkers.Choice? choice = null)
        {
            practiceWaiting = waiting;
            practiceChoice = choice;
        }

        /// <summary>화면 좌표가 상대 머리 위 고르기 줄의 어느 칸 위인지(없으면 −1).</summary>
        public int HitPracticeChoice(Vector2 screen)
        {
            if (lobbyMarkers == null || !practiceChoice.HasValue || !lobbyMarkersVisible) return -1;
            var cam = cameraRig != null ? cameraRig.GetComponent<Camera>() : Camera.main;
            return lobbyMarkers.HitChoice(1 - lobbyLocalSlot, screen, cam);
        }

        static bool PracticeStatusHidden(in FighterState f) =>
            f.Action == ActionState.Held || f.Action == ActionState.Thrown || f.Arriving || f.IsLaunched;

        void RenderLobbyMarkers(in SimState s, SimWorld world)
        {
            bool frontendMenuSpace = GetComponent<UI.FrontendController>()?.View?.MenuSpaceActive == true;
            if (lobbyMarkers == null)
            {
                if (!lobbyMarkersVisible) return;
                lobbyMarkers = new UI.LobbyHeadMarkers(transform, shapes, palette, UI.FrontendTheme.Load());
            }
            // 둘 다 준비해 퇴장 전환이 시작되면 몸을 누르는 동안 빠르게 사라진다.
            float fade = world.InLobbyExit ? 1f - UI.FrontendMotion.Out(UI.FrontendMotion.Range(s.Match.PhaseTick + runner.RenderAlpha, 0f, 7f)) : 1f;
            fade *= Mathf.Clamp01(LobbyMarkerFade);
            float half = world.Config.Movement.BodySize * 0.5f;
            for (int k = 0; k < 2; k++)
            {
                var view = Fighter(k);
                // 비어 있는 자리(혼자 로비의 P2)·KO로 조각난 동안·낙하 전(숨김)에는 표시도 숨긴다.
                markerShown[k] = lobbyMarkersVisible && s.GetFighter(k).Action != ActionState.KO && view.transform.localScale.x > .5f;
                markerHeads[k] = view.BodyCenter + new Vector2(0f, half);
            }
            // 이름·상태 글자는 언제나 자기 머리 바로 위에 둔다(2026-11-20 사용자 지시: 가까이 서도 서로 밀어내지 않는다).
            for (int k = 0; k < 2; k++)
            {
                bool ready = k == 0 ? lobbyReady0 : lobbyReady1;
                string status = ""; Color statusColor = PaletteAsset.Neutral;
                if (practiceMarkers)
                {
                    ready = false;
                    float target = PracticeStatusHidden(s.GetFighter(k)) ? 0f : 1f;
                    practiceStatusFade[k] = Mathf.MoveTowards(practiceStatusFade[k], target, Time.unscaledDeltaTime / .18f);
                    status = practiceStatus[k];
                    // 다 보일 때는 불투명(반투명 글자는 외곽선이 비쳐 탁해 보인다). 흐려질 때만 투명도를 쓴다.
                    statusColor = PaletteAsset.WithAlpha(PaletteAsset.Scaled(PaletteAsset.Neutral, .92f), practiceStatusFade[k]);
                }
                else if (!lobbyMarkersSolo)
                {
                    if (ready) { status = UI.Localization.T("준비 완료"); statusColor = palette.FighterBody(k); }
                    // 내 준비 안내("[R] 준비"·"[R] 재대전")는 준비할 수 있게 되면 천천히 숨 쉬듯 밝아졌다 어두워져 눈길을 끈다.
                    else if (k == lobbyLocalSlot) { status = UI.Localization.T(lobbyReadyLabel); statusColor = PaletteAsset.WithAlpha(PaletteAsset.Neutral, lobbyCanReady ? .72f + .28f * (.5f + .5f * Mathf.Sin(Time.unscaledTime * Mathf.PI * 2f / 1.4f)) : .45f); }
                    else if (lobbyShowOther) { status = UI.Localization.T("준비 전"); statusColor = PaletteAsset.WithAlpha(PaletteAsset.Neutral, .55f); }
                }
                bool dots = false;
                if (practiceWaiting && k == lobbyLocalSlot)
                {
                    ready = false;
                    status = UI.Localization.T("준비 중", "대결");
                    statusColor = PaletteAsset.Scaled(PaletteAsset.Neutral, .92f);
                    dots = true;
                }
                lobbyMarkers.SetChoice(k, k != lobbyLocalSlot ? practiceChoice : null);
                lobbyMarkers.SetName(k, k == HiddenLobbyName ? "" : playerNames[k]);
                lobbyMarkers.SetColor(k, k == 0 && frontendMenuSpace ? MenuPreviewColor ?? palette.FighterBody(k)
                    : practiceMarkers && k == 1 && !practiceOpponentActive ? InactiveNameColor : palette.FighterBody(k));
                // 메인 화면의 근접 구도에서는 화면에 보이는 크기가 평소의 약 3배가 되게 줄이고, 머리에서 더 띄운다(2026-11-21).
                float close = cameraRig != null ? cameraRig.CloseWeight : 0f;
                lobbyMarkers.Scale = cameraRig != null ? cameraRig.FramingScale * Mathf.Lerp(1f, 3f, close) : 1f;
                lobbyMarkers.ExtraGap = Mathf.Lerp(0f, .2f, close);
                lobbyMarkers.Render(markerShown[k], k, markerHeads[k], ready, fade, Time.unscaledTime, status, statusColor, dots);
            }
        }

        ReadyMarkers readyMarkers;
        bool readyMarkersVisible, ready0, ready1;

        /// <summary>결과 공간의 머리 위 준비 표식. 화면(FrontendController)이 확정 입력과 내 준비 의도로 매 프레임 정한다.</summary>
        public void SetReadyMarkers(bool visible, bool readyP1, bool readyP2)
        {
            readyMarkersVisible = visible;
            ready0 = readyP1;
            ready1 = readyP2;
        }

        void RenderReadyMarkers(in SimState s, SimConfig config)
        {
            if (readyMarkers == null)
            {
                if (!readyMarkersVisible) return;
                readyMarkers = new ReadyMarkers(transform, shapes, palette);
            }
            float half = config.Movement.BodySize * 0.5f;
            for (int k = 0; k < 2; k++)
            {
                var view = Fighter(k);
                // KO로 조각난 동안과 낙하 전(숨김)에는 표식도 숨긴다.
                bool shown = readyMarkersVisible && s.GetFighter(k).Action != ActionState.KO && view.transform.localScale.x > .5f;
                readyMarkers.Render(shown, k, view.BodyCenter + new Vector2(0f, half), k == 0 ? ready0 : ready1, Time.unscaledTime);
            }
        }

        /// <summary>
        /// 결과 공간의 KO: 점수는 없고 그 선수만 히트스탑(ResultsRespawnTicks) 동안 멈춘다. 경기 KO와 같은 순간(KoHitstop)에 조각나고,
        /// 재등장(KO가 풀림)하면 몸을 되돌린다. 상태만 보고 정하므로 틱을 건너뛰어도 한 번만 일어난다.
        /// </summary>
        void UpdateResultsKnockout(in SimState s, SimConfig config)
        {
            fighter0.Celebrating = fighter1.Celebrating = false;
            for (int k = 0; k < 2; k++)
            {
                var f = s.GetFighter(k);
                var view = Fighter(k);
                if (f.Action != ActionState.KO)
                {
                    if (shattered[k])
                    {
                        shattered[k] = false;
                        view.SetShattered(false);
                        view.ResetPose();
                    }
                    continue;
                }
                if (shattered[k] || config.Match.ResultsRespawnTicks - f.HitstopTicks < config.Combat.KoHitstop)
                    continue;
                shattered[k] = true;
                var center = view.BodyCenter;
                koShatter.Shatter(center, palette.FighterBody(k), new Vector2(f.Velocity.X, f.Velocity.Y));
                if (koShatter.PhysicsEnabled)
                    view.SetShattered(true);
                fx.RingBurst(center, palette.FighterBody(k), 0.6f, 4f, 0.3f);
                fx.Shards(center, Vector2.up, 360f, 10, palette.FighterBody(k), 11f, 0.22f, 0.7f);
                dust.Burst(center, 4, 3f, 0f);
                AddTrauma(0.5f);
                sfxPlayer.Play(Sfx.KoScatter, .75f);
            }
        }

        /// <summary>시뮬레이션 렌더링 후 적용하는 화면 전용 이동. 지형/파이터의 판정 위치는 바꾸지 않는다.</summary>
        public void PresentFrontendStage(float progress, bool entering, float opacity, float scale0, float scale1, float rise, bool combat, bool roundLightOn = true, bool keepBackdrop = false)
            => PresentFrontendStage(progress, entering, opacity, scale0, scale1, rise, combat, roundLightOn ? 1f : 0f, keepBackdrop);

        /// <summary>roundLight는 조명 밝기(0~1). 꺼질 때 이징한 값을 넘기면 서서히 어두워지고, 1이 되면 빛 영역이 열린다.</summary>
        /// <param name="healthBars">월드 HUD(체력바·점수 점) 표시. 생략하면 combat을 따른다. 결과 공간은 조작 중에도 숨긴다.</param>
        public void PresentFrontendStage(float progress, bool entering, float opacity, float scale0, float scale1, float rise, bool combat,
            float roundLight, bool keepBackdrop = false, bool? healthBars = null, bool animateFreeSpaceBoundary = false)
        {
            roundLight = Mathf.Clamp01(roundLight);
            bool roundLightOn = roundLight >= 1;
            arenaView.PresentTransition(progress, entering);
            float away = entering ? 1 - UI.FrontendMotion.Out(progress) : progress * progress;
            propView.transform.localPosition = propShadows.transform.localPosition = Vector3.up * (entering ? 1 : -1) * away * ((builtArena ?? runner.World.Arena).Rows + 3);
            // 리워크 3단계(2026-11-26): 금은 그 금이 있는 지형 조각과, 떨어진 조각은 구조물과 함께 빠지고 들어온다.
            terrainBreakView.FollowTransition(arenaView, propView.transform.localPosition);
            background.SetTransitionOpacity(keepBackdrop ? 1 : opacity);
            background.SetRoundLightLevel(roundLight);
            var frontend = GetComponent<UI.FrontendController>();
            bool worldVisible = animateFreeSpaceBoundary || frontend == null || frontend.View == null || frontend.View.Screen == UI.FrontendScreen.Hidden
                || frontend.View.Screen == UI.FrontendScreen.Podium || frontend.View.Screen == UI.FrontendScreen.Lobby;
            worldBrightness.SetBrightness(entering && worldVisible ? Mathf.Lerp(PreparationBrightness, 1, roundLight) : 1);
            bool shadowsReady = roundLightOn && (entering ? arenaView.TransitionSettled : progress <= 0);
            background.SetShadowVisibility(shadowsReady ? 1 : 0);
            propShadows.gameObject.SetActive(shadowsReady);
            var center0 = fighter0.BodyCenter; var center1 = fighter1.BodyCenter;
            fighter0.transform.localScale = Vector3.one * Mathf.Max(.0001f, scale0);
            fighter1.transform.localScale = Vector3.one * Mathf.Max(.0001f, scale1);
            // 아직 등장하지 않아 그림이 숨은 선수(로비·결과 공간의 낙하 대기 등)는 그림자도 드리우지 않는다(2026-11-21: 이어 간 로비 장면에서
            // 화면 위에서 기다리는 손님 선수의 그림자가 긴 띠로 보였다).
            if (scale0 < .01f || scale1 < .01f)
                fighterShadows.Render(fighter0, fighter1, scale0 >= .01f, scale1 >= .01f);
            if (runner.World.State.Match.Phase == MatchPhase.KO)
            {
                fighter0.transform.position += (Vector3)(center0 - fighter0.BodyCenter);
                fighter1.transform.position += (Vector3)(center1 - fighter1.BodyCenter);
            }
            fighter0.transform.localPosition += Vector3.up * rise;
            fighter1.transform.localPosition += Vector3.up * rise;
            hud.FrontendFlow = runner.World.Config.Match.IntroCountdownTicks > 0;
            hud.gameObject.SetActive(healthBars ?? combat);
            fighterShadows.gameObject.SetActive(combat || (entering && shadowsReady));
            // 떨어지며 등장하는 중(낙하 대기 포함)인 내 선수의 조준선은 그리지 않는다(2026-11-21: 등장 전 자리에 점선이 먼저 보였다).
            aimLine.gameObject.SetActive(combat && !runner.World.State.GetFighter(runner.LocalPlayerSlot).Arriving);
            if (animateFreeSpaceBoundary && freeSpaceExitAt < 0)
                freeSpaceBuild = entering ? progress : 1f;
            bool followFrame = animateFreeSpaceBoundary || !runner.World.InFreeSpace;
            float frameAway = followFrame ? ArenaView.FrameAway(progress, entering) : 0f;
            boundaryView.SetEntrance(frameAway, !animateFreeSpaceBoundary || combat);
            boundaryView.gameObject.SetActive(followFrame ? frameAway < 1f : combat);
            fx.gameObject.SetActive(opacity > .05f);
            dust.gameObject.SetActive(opacity > .05f);
            // 라운드/세트/최종 경기 종료에 공통 적용. 낙하한 조각이 그 자리에서 작은 먼지로 사라진다.
            if (!entering && progress > 0)
                koShatter.PresentDissolve(progress);
            koShatter.gameObject.SetActive(koShatter.Active);
        }

        /// <summary>
        /// KO 히트스탑 뒤 패자는 조각나고 승자는 점수로 바뀌기 전까지 통통 뛴다.
        /// 상태만 보고 정하므로 틱을 건너뛰어도 한 번만 일어난다.
        /// </summary>
        void UpdateKnockout(in SimState s, SimConfig config)
        {
            bool celebrate = s.Match.Phase == MatchPhase.KO && s.Match.PhaseTick >= config.Combat.KoHitstop
                && (!CardCollectionRules.HasCountIn(config.Match) || s.Match.PhaseTick < 97);
            fighter0.Celebrating = celebrate && s.Match.RoundWinner == 0;
            fighter1.Celebrating = celebrate && s.Match.RoundWinner == 1;
            if (s.Match.Phase != MatchPhase.KO || s.Match.PhaseTick < config.Combat.KoHitstop)
                return;
            for (int k = 0; k < 2; k++)
            {
                var f = s.GetFighter(k);
                if (f.Action != ActionState.KO || shattered[k])
                    continue;
                shattered[k] = true;
                var view = Fighter(k);
                var center = view.BodyCenter;
                koShatter.Shatter(center, palette.FighterBody(k), new Vector2(f.Velocity.X, f.Velocity.Y));
                if (koShatter.PhysicsEnabled)
                    view.SetShattered(true);
                fx.RingBurst(center, palette.FighterBody(k), 0.6f, 4f, 0.3f);
                fx.Shards(center, Vector2.up, 360f, 10, palette.FighterBody(k), 11f, 0.22f, 0.7f);
                dust.Burst(center, 4, 3f, 0f);
                AddTrauma(0.5f);
                sfxPlayer.Play(Sfx.KoScatter, .75f);
            }
        }

        /// <summary>
        /// 경계 비네트 박자의 경기 긴장(2026-11-28, 표시 전용): 매치 포인트 0.6, 라운드 포인트 0.35, 체력 30% 이하 0.4 중 큰 쪽. 전투 중에만.
        /// 선수가 경계에 가까운 긴장은 BoundaryView가 위치로 더한다.
        /// </summary>
        static float MatchTension(in SimState s, SimConfig config)
        {
            ref readonly var m = ref s.Match;
            if (m.Phase != MatchPhase.Fighting) return 0f;
            ref readonly var rules = ref config.Match;
            float tension = 0f;
            for (int k = 0; k < 2; k++)
            {
                bool roundPoint = rules.RoundsToWinSet > 1 && m.GetScore(k) >= rules.RoundsToWinSet - 1;
                bool setPoint = rules.RoundsToWinSet <= 1 || roundPoint;
                bool matchPoint = setPoint && (rules.SetsToWinMatch <= 1 || m.GetSetScore(k) >= rules.SetsToWinMatch - 1);
                if (matchPoint) tension = Mathf.Max(tension, .6f);
                else if (roundPoint) tension = Mathf.Max(tension, .35f);
                if (s.GetFighter(k).Health <= Augments.MaxHealth(s.GetFighter(k).Augments, config) * .3f) tension = Mathf.Max(tension, .4f);
            }
            return tension;
        }

        /// <summary>
        /// 구조물·조각이 경계를 지나 밖으로 나간 프레임에 그 자리 비네트에 작은 색 물결을 낸다(2026-11-28, 표시 전용).
        /// 한 프레임에 크게 옮겨진 몸(조각을 쉬는 자리로 치움, 새 라운드)은 지나간 것으로 보지 않는다.
        /// </summary>
        void RippleObjectsLeaving(ArenaDef arena, in PropState before, in PropState after)
        {
            if (arena == null || !arena.HasBoundary || before.Count != after.Count)
                return;
            float bx = arena.BoundaryHalfWidth, by = arena.BoundaryHalfHeight;
            for (int i = 0; i < after.Count; i++)
            {
                if (after.IsDestroyed(i) && before.IsDestroyed(i))
                    continue;
                var from = V(PropState.At(before, i).Position);
                var to = V(PropState.At(after, i).Position);
                if ((to - from).sqrMagnitude > 9f)
                    continue;
                bool wasInside = Mathf.Abs(from.x) <= bx && Mathf.Abs(from.y) <= by;
                bool isInside = Mathf.Abs(to.x) <= bx && Mathf.Abs(to.y) <= by;
                if (wasInside && !isInside)
                    boundaryView.Cross(new Vector2(Mathf.Clamp(to.x, -bx, bx), Mathf.Clamp(to.y, -by, by)), CurrentTheme.Mote(palette));
            }
        }

        /// <summary>카운트다운: READY가 뜰 때 짧은 신호음, GO가 뜰 때 높은 신호음.</summary>
        void UpdateCountdownSound(in SimState s, SimConfig config)
        {
            if (CardCollectionRules.HasCountIn(config.Match))
            {
                int start = config.Match.CountdownForRound(s.Match.Round) - CardCollectionRules.CountInTicks;
                int beat = s.Match.Phase == MatchPhase.Countdown && s.Match.PhaseTick >= start
                    ? Mathf.Min(3, (s.Match.PhaseTick - start) / CardCollectionRules.CountBeatTicks) : -1;
                if (beat != countdownKey && beat >= 0)
                    sfxPlayer.Play(beat == 3 ? Sfx.Go : Sfx.Countdown, .8f);
                countdownKey = beat;
                return;
            }
            int key = s.Match.Phase != MatchPhase.Countdown ? -1
                : s.Match.PhaseTick >= config.Match.CountdownForRound(s.Match.Round) - (config.Match.IntroCountdownTicks > 0 ? 10 : HudView.GoTicks) ? 1 : 0;
            if (key == countdownKey)
                return;
            countdownKey = key;
            if (key == 0)
                sfxPlayer.Play(Sfx.Countdown);
            else if (key == 1)
                sfxPlayer.Play(Sfx.Go);
        }

        string Footer(SimWorld world)
        {
            var p2 = runner.PracticeOpponent;
            var dummy = p2 is DummyInputSource d ? d.Behavior : DummyBehavior.Idle;
            bool recording = runner.Recording != null;
            bool playback = runner.Playback != null;
            if (footer == null || !ReferenceEquals(world.Arena.Name, footerArena) || !ReferenceEquals(world.Config, footerConfig)
                || !ReferenceEquals(p2, footerP2) || dummy != footerDummy
                || !ReferenceEquals(runner.PresetName, footerPreset) || recording != footerRecording || playback != footerPlayback)
            {
                footerPreset = runner.PresetName;
                footerRecording = recording;
                footerPlayback = playback;
                footerArena = world.Arena.Name;
                footerConfig = world.Config;
                footerP2 = p2;
                footerDummy = dummy;
                var sw = world.Config.Rules.Switches;
                footer = $"{footerArena} / Body{(sw.GrabEnabled ? " +grab" : "")}{(world.Config.Combat.Body.SurfaceMode == 1 ? " / surface D" : world.Config.Combat.Body.SurfaceMode == 2 ? " / surface E" : "")} / {footerPreset} / P2 {InputSourceName(p2)}"
                         + (recording ? " / REC" : "") + (playback ? " / REPLAY" : "");
            }
            return footer;
        }

        public static string InputSourceName(IInputSource source)
        {
            switch (source)
            {
                case KeyboardInputSource _: return "keyboard";
                case GamepadInputSource _: return "gamepad";
                case DummyInputSource d: return "dummy " + d.Behavior;
                case BrawlBot _: return "brawl bot";
                case PracticeBot practice: return "practice bot " + practice.Difficulty;
                case LungePracticeBot _: return "lunge practice";
                case MouseAimInputSource _: return "mouse";
                case FrameArrayInputSource _: return "scenario";
                default: return source == null ? "none" : "idle";
            }
        }

        static Vector2 V(Vec2 v) => new Vector2(v.X, v.Y);

        /// <summary>
        /// 화면 전용 장면(카드 선택 등)이 경기와 같은 사건 연출(먼지·소리·흔들림·파이터 반응)을 내게 한다. 시뮬레이션 사건 목록에는 넣지 않는다.
        /// </summary>
        public void PresentDisplayEvent(in SimEvent e) => Consume(e);

        /// <summary>
        /// 연습 상대가 다 물드는 순간(2026-12-02 대결 시작 연출): 몸 번쩍임, 그 색의 고리와 파편, 효과음. 화면 전용이며 판정과 무관하다.
        /// </summary>
        public void PresentEvolveBurst(int fighter, Color color)
        {
            var view = Fighter(fighter);
            if (view == null) return;
            view.Flash(6f / 60f);
            Vector2 center = view.BodyCenter;
            fx.RingBurst(center, color, 0.7f, 4.5f, 0.32f);
            fx.Shards(center, Vector2.up, 360f, 10, color, 10f, 0.22f, 0.5f);
            sfxPlayer.Play(Sfx.CardAbsorb, .55f);
        }

        /// <summary>
        /// Client 예측 보정 완화를 그림에만 더한다(<see cref="MatchRunner.DisplayCorrection"/>). 피격·던져짐·KO·재등장·잡기로 바뀐 선수의 남은 보정은
        /// <see cref="MatchRunner.UpdateDisplayCorrection"/>가 바로 지운다(붙잡기 중에는 두 선수가 같은 시점으로 보인다).
        /// </summary>
        void ApplyPredictionCorrection(bool clear, in SimState current)
        {
            if (clear || !runner.PredictionDriven) { runner.ClearDisplayCorrection(); return; }
            runner.UpdateDisplayCorrection(current, Time.unscaledDeltaTime);
            var c0 = runner.DisplayCorrection(0); var c1 = runner.DisplayCorrection(1);
            if (c0 != Vector2.zero) fighter0.transform.localPosition += (Vector3)c0;
            if (c1 != Vector2.zero) fighter1.transform.localPosition += (Vector3)c1;
            if (current.Terrain.Enabled && (c0 != Vector2.zero || c1 != Vector2.zero))
                terrainBreakView.OffsetCarried(current.Terrain, c0, c1);
        }

        /// <summary>화면에서만 지형 상자 하나를 옮긴다(결과 공간의 시상대 상승). 판정 위치는 그대로다.</summary>
        public void OffsetTerrainBox(int boxIndex, float dy) => arenaView.OffsetBox(boxIndex, dy);

        /// <summary>맵 재구성 연출과 무관하게 지형 상자 하나를 제자리 + 오프셋에 둔다(결과 공간 시상대). 그림자도 같이 옮긴다.</summary>
        public void PlaceTerrainBox(int boxIndex, float dx, float dy)
        {
            arenaView.PlaceBox(boxIndex, dx, dy);
            background.SetMovingOccluder(boxIndex, new Vector2(dx, dy));
        }

        /// <summary>시상대 그림자 이동을 되돌린다.</summary>
        public void ClearMovingTerrainShadow() => background.SetMovingOccluder(-1, Vector2.zero);

        /// <summary>구조물 그림(결과 글자 몸체를 숨기고 위치만 읽는다).</summary>
        public PropView Props => propView;

        /// <summary>
        /// 화면에서만 선수의 크기를 바꾼다(로비 퇴장의 눌림·늘어남, 2026-11-19). 발이 같은 높이에 남도록 몸 가운데 기준을 보정한다. 판정과 무관하다.
        /// </summary>
        public void ScaleFighterVisual(int fighter, float scaleX, float scaleY, float halfBody)
        {
            var view = Fighter(fighter).transform;
            var s = view.localScale;
            view.localScale = new Vector3(s.x * scaleX, s.y * scaleY, s.z);
            view.localPosition += Vector3.up * (scaleY - 1f) * halfBody;
        }

        /// <summary>화면에서만 두 선수의 바닥 그림자를 숨긴다(로비 퇴장에서 선수가 튀어 올라 떠난 뒤 그림자가 바닥에 남지 않게).</summary>
        public void HideFighterShadows() => fighterShadows.gameObject.SetActive(false);

        /// <summary>조작 없이 서 있는 연출(연습 대결 시작의 도약 전)에서도 두 선수의 바닥 그림자를 드리운다.</summary>
        public void ShowFighterShadows() => fighterShadows.gameObject.SetActive(true);

        /// <summary>화면에서 옮긴 선수 그림(낙하를 화면 위에서 시작하게 올린 것 등)에 맞춰 그림자를 다시 그린다. 숨은 선수는 드리우지 않는다.</summary>
        public void RefreshFighterShadows()
        {
            fighterShadows.Render(fighter0, fighter1,
                fighter0.transform.localScale.y >= .01f, fighter1.transform.localScale.y >= .01f);
        }

        /// <summary>화면에서만 선수를 위아래로 옮긴다(시상대와 함께 솟음·자동 점프). 판정 위치는 그대로다.</summary>
        public void OffsetFighterVisual(int fighter, float dy)
        {
            if (dy != 0f) Fighter(fighter).transform.localPosition += Vector3.up * dy;
        }

        /// <summary>화면에서만 선수를 옮긴다(메인 화면에서 뒤로 갈 때 왼쪽으로 뛰어 나감, 2026-11-21). 판정 위치는 그대로다.</summary>
        public void OffsetFighterVisual(int fighter, Vector2 delta)
        {
            if (delta != Vector2.zero) Fighter(fighter).transform.localPosition += (Vector3)delta;
        }

        // 같은 접촉이 한 틱에 균열과 파괴를 함께 내면 파괴음의 첫 타격만 남긴다.
        bool BreakAtSameImpact(in SimEvent crack)
        {
            for (int i = 0; i < queued; i++)
                if (queue[i].Type == SimEventType.TerrainBreak && queue[i].Tick == crack.Tick
                    && queue[i].Fighter == crack.Fighter && queue[i].Position.X == crack.Position.X
                    && queue[i].Position.Y == crack.Position.Y) return true;
            return false;
        }

        /// <summary>
        /// 싹쓸이 범위가 뜬 순간: 이 사건까지 진행한 상태에서 상대가 그 선수에게 잡혀 있으면(범위 안에서 잡힘) 지난 프레임에 그린
        /// 상대 위치를 출발점으로 기억한다. 표시 전용.
        /// </summary>
        void BeginSweepReel(int holder, float reach)
        {
            if (holder != 0 && holder != 1)
                return;
            var state = runner.World.State;
            sweepAge[holder] = 0f;
            sweepReach[holder] = reach;
            sweepLanded[holder] = false;
            sweepReeling[holder] = state.GetFighter(1 - holder).Action == ActionState.Held
                && FighterCombat.HoldsOpponent(state.GetFighter(holder), runner.World.Config);
            sweepReelCaught[holder] = 0f;
            sweepVictimLast[holder] = Fighter(1 - holder).transform.localPosition;
            if (sweepReeling[holder])
                sweepReelFrom[holder] = sweepVictimLast[holder];
        }

        /// <summary>선수 holder의 싹쓸이 그물이 아직 오므라드는 중이고 상대를 끌어온 적이 없는가(그동안 잡힌 상대는 그물을 타고 온다).</summary>
        bool SweepNetOpen(int holder) =>
            (holder == 0 || holder == 1) && sweepAge[holder] < ImpactFx.SweepFieldLife && !sweepLanded[holder];

        /// <summary>
        /// 싹쓸이 빨아들이기의 상대 그림(2026-12-08): 잡힌 상대를 출발점(잡히기 전 마지막으로 그린 자리)에서 손(이번 프레임에 그린 실제 위치)으로
        /// 그물과 같은 박자(ImpactFx.SweepRide)로 옮겨 그물이 다 오므라드는 순간 닿게 한다. 손에 닿는 순간 원래 잡기 연출(번쩍·고리·흔들림·소리)을 낸다. 끌려오는 동안 풀리면
        /// 바로 실제 위치로 돌아간다. 범위가 끝날 때 무언가 모았으면 잡기 색 작은 고리로 마무리한다. 판정·상태와 무관하다.
        /// </summary>
        void UpdateSweepReel(in SimState current, bool stage, float dt)
        {
            for (int k = 0; k < 2; k++)
            {
                if (sweepAge[k] >= ImpactFx.SweepFieldLife)
                    continue;
                var holder = Fighter(k);
                var victim = Fighter(1 - k);
                // 싹쓸이 판정 구간(2026-12-09): 그물이 오므라드는 중에 잡힌 상대도 잡히기 전 자리에서 그물을 타고 온다.
                if (!sweepReeling[k] && !sweepLanded[k] && !stage)
                {
                    if (current.GetFighter(1 - k).Action == ActionState.Held
                        && FighterCombat.HoldsOpponent(current.GetFighter(k), runner.World.Config))
                    {
                        sweepReeling[k] = true;
                        sweepReelFrom[k] = sweepVictimLast[k];
                        sweepReelCaught[k] = sweepAge[k];
                    }
                    else
                        sweepVictimLast[k] = victim.transform.localPosition;
                }
                sweepAge[k] += dt;
                if (sweepReeling[k])
                {
                    if (stage || current.GetFighter(1 - k).Action != ActionState.Held)
                        sweepReeling[k] = false;
                    else
                    {
                        Vector2 target = victim.transform.localPosition;
                        float pull = ImpactFx.SweepRide(sweepAge[k], sweepReelCaught[k]);
                        if (pull >= 1f)
                        {
                            sweepReeling[k] = false;
                            sweepLanded[k] = true;
                            holder.Flash(2f * Frame);
                            fx.RingBurst(target + new Vector2(0f, FighterView.VisualLift), palette.flash, 0.2f, 1.0f, 0.12f);
                            AddTrauma(0.14f);
                            sfxPlayer.Play(Sfx.Grab);
                        }
                        else
                        {
                            // 잡힌 자리에서 지금 손 위치로 당긴다(손이 움직였으면 그쪽으로 늘어나며 끌려온다).
                            var drawn = Vector2.LerpUnclamped(sweepReelFrom[k], target, pull);
                            victim.transform.localPosition = new Vector3(drawn.x, drawn.y, victim.transform.localPosition.z);
                        }
                    }
                }
                if (sweepAge[k] >= ImpactFx.SweepFieldLife && !stage && (sweepLanded[k] || terrainBreakView.SweptCount(k) > 0))
                {
                    Vector2 at = holder.transform.localPosition;
                    fx.RingBurst(at + new Vector2(0f, FighterView.VisualLift), palette.gripReady, 0.35f, 1.25f, 0.14f);
                    if (!sweepLanded[k])
                        sfxPlayer.Play(Sfx.FragPick, .45f, 1.15f);
                }
            }
        }

        /// <summary>
        /// 싹쓸이 범위 윤곽: from에서 고른 SweepFieldRays 방향으로 판정과 같은 지형 교차(FighterCombat.SweepReach)를 쏘고, 이웃 광선 사이가
        /// 직선으로 이어지지 않는 곳(원이 바닥·벽과 만나는 모서리, 상자 모서리 너머로 끊기는 곳)만 광선을 반씩 더 쏴서 꼭짓점을 넣는다.
        /// 평평한 바닥·벽과 원호는 더 쏘지 않는다. 결과는 sweepAngleScratch·sweepReachScratch(각도 오름차순), 반환값은 점 수. 표시 전용.
        /// </summary>
        int BuildSweepOutline(Vec2 from, float max, ArenaDef arena)
        {
            int n = ImpactFx.SweepFieldRays;
            float step = 2f * Mathf.PI / n;
            for (int k = 0; k < n; k++)
                sweepBaseReach[k] = SweepRay(from, k * step, max, arena);
            sweepOutlineCount = 0;
            for (int k = 0; k < n; k++)
            {
                AddSweepPoint(k * step, sweepBaseReach[k]);
                // 남은 기본 광선 자리는 남겨 두고 다듬는다.
                sweepOutlineReserve = n - k - 1;
                RefineSweepOutline(from, max, arena, k * step, sweepBaseReach[k], (k + 1) * step, sweepBaseReach[(k + 1) % n], SweepOutlineDepth);
            }
            return sweepOutlineCount;
        }

        static float SweepRay(Vec2 from, float angle, float max, ArenaDef arena) =>
            FighterCombat.SweepReach(from, new Vec2(Mathf.Cos(angle), Mathf.Sin(angle)), max, arena);

        void AddSweepPoint(float angle, float reach)
        {
            if (sweepOutlineCount >= ImpactFx.SweepFieldMaxPoints)
                return;
            sweepAngleScratch[sweepOutlineCount] = angle;
            sweepReachScratch[sweepOutlineCount] = reach;
            sweepOutlineCount++;
        }

        void RefineSweepOutline(Vec2 from, float max, ArenaDef arena, float a0, float r0, float a1, float r1, int depth)
        {
            if (depth <= 0 || sweepOutlineCount >= ImpactFx.SweepFieldMaxPoints - sweepOutlineReserve)
                return;
            float am = (a0 + a1) * .5f;
            float rm = SweepRay(from, am, max, arena);
            // 가운데 광선이 두 끝점을 이은 직선과 만나는 거리.
            var p0 = new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * r0;
            var p1 = new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * r1;
            var dm = new Vector2(Mathf.Cos(am), Mathf.Sin(am));
            var span = p1 - p0;
            float cross = dm.x * span.y - dm.y * span.x;
            float chord = Mathf.Abs(cross) < 1e-6f ? (r0 + r1) * .5f
                : Vector2.Dot(dm, p0 + span * (-(dm.x * p0.y - dm.y * p0.x) / cross));
            if (Mathf.Abs(rm - chord) <= SweepOutlineTolerance)
                return;
            RefineSweepOutline(from, max, arena, a0, r0, am, rm, depth - 1);
            if (sweepOutlineCount >= ImpactFx.SweepFieldMaxPoints - sweepOutlineReserve)
                return;
            AddSweepPoint(am, rm);
            RefineSweepOutline(from, max, arena, am, rm, a1, r1, depth - 1);
        }

        void ClearSweepReel()
        {
            for (int k = 0; k < 2; k++)
            {
                sweepAge[k] = ImpactFx.SweepFieldLife;
                sweepReeling[k] = sweepLanded[k] = false;
            }
        }

        void Consume(in SimEvent e)
        {
            if (e.Fighter == 0)
                fighter0.OnEvent(e);
            else if (e.Fighter == 1)
                fighter1.OnEvent(e);

            float half = runner.World.Config.HalfBody;
            var feet = new Vector2(e.Position.X, e.Position.Y - half);
            // 몸 그림은 충돌 상자보다 VisualLift만큼 위에 있으므로 몸에 생기는 연출은 그만큼 올린다.
            var onBody = V(e.Position) + new Vector2(0f, FighterView.VisualLift);
            bool reduceMotion = cameraRig != null && cameraRig.ReduceMotion;
            switch (e.Type)
            {
                case SimEventType.Land:
                {
                    // 먼지 원 2~4개(세게 떨어질수록 많이).
                    // 거대화(2026-12-08 카드 2단계): 쿵 — 먼지를 더 넓게, 센 착지는 화면을 살짝 더 흔들고 소리를 크게(표시 전용).
                    int giant = e.Fighter == 0 || e.Fighter == 1
                        ? Augments.GiantStacks(runner.World.State.GetFighter(e.Fighter).Augments, runner.World.Config) : 0;
                    dust.Burst(feet, (e.Strength > 20f ? 4 : e.Strength > 10f ? 3 : 2) + giant, (1.5f + e.Strength * 0.05f) * (1f + .25f * giant), 0f);
                    if (e.Strength > 24f && cameraRig != null)
                        cameraRig.AddTrauma(0.18f + .06f * giant);
                    else if (giant > 0 && e.Strength > 12f && cameraRig != null)
                        cameraRig.AddTrauma(0.05f * giant);
                    sfxPlayer.Play(Sfx.Land, Mathf.Clamp01(0.4f + e.Strength / 40f + .15f * giant));
                    break;
                }
                case SimEventType.Jump:
                    dust.Burst(feet, 2, 1.2f, 0f);
                    sfxPlayer.Play(Sfx.Jump);
                    break;
                case SimEventType.AirJump:
                    dust.Burst(feet, 2, 0.8f, 0f);
                    sfxPlayer.Play(Sfx.Jump, 0.8f);
                    break;
                case SimEventType.WallJump:
                    dust.Burst(new Vector2(e.Position.X - e.Direction.X * half, e.Position.Y), 3, 1.2f, e.Direction.X);
                    sfxPlayer.Play(Sfx.Jump);
                    break;
                case SimEventType.Dash:
                    dust.Burst(new Vector2(e.Position.X, e.Position.Y - half), 2, 1.6f, -e.Direction.X);
                    sfxPlayer.Play(Sfx.Dash);
                    break;
                case SimEventType.LungeStart:
                    // 돌진 발사: 뒤로 먼지, 바람 소리, 약한 흔들림(빠를수록 조금 더).
                    dust.Burst(new Vector2(e.Position.X, e.Position.Y - half), 3, 2f, -e.Direction.X);
                    AddTrauma(0.05f + e.Strength * 0.003f);
                    sfxPlayer.Play(Sfx.Dash);
                    if ((e.Fighter == 0 || e.Fighter == 1) && Augments.LungeCaptures(runner.World.State.GetFighter(e.Fighter).Augments, runner.World.Config))
                    {
                        // 돌진 잡기(2026-12-08 연출 피드백): 발사 순간부터 잡기 색(gripReady) 고리와 앞으로 뻗는 줄로 "잡으러 가는 돌진"을 알린다.
                        // 외곽선·잔상·벌린 두 손은 FighterView가 같은 색으로 맡는다.
                        var ahead = V(e.Direction).sqrMagnitude > 1e-4f ? V(e.Direction).normalized : Vector2.right;
                        var reach = onBody + ahead * half;
                        fx.RingBurst(reach, palette.gripReady, 0.2f, 1.2f, 0.14f);
                        fx.Shards(reach, ahead, 22f, 5, palette.gripReady, 13f, 0.07f, 0.2f);
                        sfxPlayer.Play(Sfx.Grab, .4f, 1.3f);
                    }
                    break;
                case SimEventType.AugmentActive:
                    hud.ShowAugment(e.Fighter, Augments.TryGet(runner.World.Config, (int)e.Strength, out var augment) ? augment.Name : "AUG");
                    break;
                case SimEventType.LungeStun:
                case SimEventType.AttackInterrupted:
                    // 돌진이 무기에 맞아 끊김 / 근접공격이 돌진에 짐: 위험색 작은 고리.
                    fx.RingBurst(V(e.Position), palette.hit, 0.3f, 1.1f, 0.18f);
                    break;
                case SimEventType.PowerCheck:
                    overlay.ShowPower(e.Fighter, e.Strength);
                    break;
                case SimEventType.LungeCaught:
                {
                    // 받아내기 성공(2026-12-09 0.3.0 QA 반영: "받아내기 연출을 더 분명하게"): 같은 틱의 잡기 연출 위에
                    // 패링 색 별 섬광·고리, 받아낸 쪽 외곽선 번쩍임, 짧은 확대(멈칫하는 느낌)와 화면 펄스, 패링 소리를 더한다. 판정과 무관한 연출만.
                    int catcher = 1 - e.Fighter;
                    fx.Star(onBody, 8, 1.2f);
                    fx.RingBurst(onBody, palette.energy, 0.25f, 1.6f, 0.18f);
                    fx.Glow(onBody, palette.flash, 2.8f, 0.5f, 0.2f);
                    if (catcher == 0 || catcher == 1)
                        Fighter(catcher).FlashOutline(5f * Frame);
                    AddTrauma(0.3f, e.Direction.X);
                    Punch(0.018f, 6f * Frame);
                    postFx.Pulse(0.2f, 0.12f);
                    sfxPlayer.Play(Sfx.Parry);
                    break;
                }
                case SimEventType.Grab:
                {
                    // 손이 붙는 순간: 양쪽 짧은 번쩍임, 작은 고리, 약한 흔들림.
                    int grabber = 1 - e.Fighter;
                    // 싹쓸이로 잡혀 끌려오는 중이면(그물이 오므라드는 동안 잡힌 것 포함, 2026-12-09) 손에 닿는 순간(UpdateSweepReel)으로 미룬다.
                    if ((grabber == 0 || grabber == 1) && (sweepReeling[grabber] || SweepNetOpen(grabber)))
                        break;
                    Fighter(grabber).Flash(2f * Frame);
                    fx.RingBurst(onBody, palette.flash, 0.2f, 1.0f, 0.12f);
                    AddTrauma(0.12f);
                    sfxPlayer.Play(Sfx.Grab);
                    break;
                }
                case SimEventType.Throw:
                    // 던지기: 크게 휘두르는 바람 소리와 흔들림. 던져진 쪽은 잔상(FighterView).
                    dust.Burst(new Vector2(e.Position.X, e.Position.Y - half), 3, 2f, -e.Direction.X);
                    fx.Shards(onBody, V(e.Direction), 50f, 4, palette.FighterBody(1 - e.Fighter), 9f, 0.18f, 0.35f);
                    AddTrauma(0.22f);
                    sfxPlayer.Play(Sfx.Throw);
                    break;
                case SimEventType.GrabBreak:
                    // 잡기 풀기: 불꽃과 고리, 양쪽 외곽선 번쩍임.
                    fx.Sparks(onBody, 8, 11f);
                    fx.RingBurst(onBody, palette.energy, 0.3f, 1.4f, 0.18f);
                    fighter0.FlashOutline(3f * Frame);
                    fighter1.FlashOutline(3f * Frame);
                    AddTrauma(0.2f);
                    sfxPlayer.Play(Sfx.GrabTech, .7f);
                    break;

                case SimEventType.Hit:
                {
                    // 맞은 쪽 4프레임·때린 쪽 3프레임 번쩍임, 파편 6~10개(hit 빨강 위주 + 공격자 몸 색 일부, 08 5절), 흰 고리,
                    // 데미지 비례 흔들림, 15 이상이면 확대와 약한 색수차.
                    int attacker = 1 - e.Fighter;
                    float damage = e.Strength;
                    Fighter(attacker).Flash(3f * Frame);
                    int shards = Mathf.Clamp(6 + Mathf.RoundToInt(damage / 4f), 6, 10);
                    fx.Shards(onBody, V(e.Direction), 75f, shards - shards / 3, palette.hit, 8f + damage * 0.35f, 0.24f);
                    fx.Shards(onBody, V(e.Direction), 60f, shards / 3, palette.FighterBody(attacker), 8f + damage * 0.35f, 0.24f);
                    fx.RingBurst(onBody, palette.flash, 0.3f, 1.5f + damage * 0.04f);
                    fx.Glow(onBody, palette.flash, 2.2f + damage * 0.06f, 0.45f, 0.2f);
                    AddTrauma(CameraRig.DamageTrauma(damage), e.Direction.X);
                    // 살아 있는 비네트(2026-11-28): 타격마다 피해에 비례해 가장자리가 한 번 조여진다(경기의 박자).
                    boundaryView.Pulse(Mathf.Clamp01(damage / 25f) * 0.8f);
                    if (damage >= 15f)
                    {
                        Punch(0.015f, 6f * Frame);
                        postFx.Pulse(0.25f, 0.15f);
                    }
                    sfxPlayer.Play(damage >= 15f ? Sfx.HitStrong : Sfx.HitWeak);
                    break;
                }
                case SimEventType.PropHit:
                case SimEventType.BoxHit:
                {
                    // 구조물에 맞음(CP14): 명중과 같은 크기의 연출, 파편은 hit 빨강과 구조물 색.
                    float damage = e.Strength;
                    int shards = Mathf.Clamp(6 + Mathf.RoundToInt(damage / 4f), 6, 10);
                    fx.Shards(onBody, V(e.Direction), 75f, shards - shards / 3, palette.hit, 8f + damage * 0.35f, 0.24f);
                    fx.Shards(onBody, V(e.Direction), 60f, shards / 3, CurrentTheme.prop, 8f + damage * 0.35f, 0.24f);
                    fx.RingBurst(onBody, palette.flash, 0.3f, 1.5f + damage * 0.04f);
                    fx.Glow(onBody, palette.flash, 2.2f + damage * 0.06f, 0.45f, 0.2f);
                    AddTrauma(CameraRig.DamageTrauma(damage), e.Direction.X);
                    sfxPlayer.Play(damage >= 15f ? Sfx.HitStrong : Sfx.HitWeak);
                    break;
                }
                case SimEventType.ConnectorContact:
                    if (propView.OnConnectorEvent(e, runner.World.State.Props, palette.flash))
                    {
                        float touch = Mathf.InverseLerp(1.5f,12,e.Strength);
                        dust.Burst(V(e.Position),2,1.1f+touch,0);
                        fx.RingBurst(V(e.Position),palette.energySoft,.12f,.45f+touch*.3f,.12f);
                        AddTrauma(.025f+touch*.055f,e.Direction.X);
                        sfxPlayer.Play(Sfx.Prop, .3f + touch * .3f);
                    }
                    break;
                case SimEventType.ConnectorBreak:
                    if (propView.OnConnectorEvent(e, runner.World.State.Props, palette.flash))
                    {
                        var body = PropState.At(runner.World.State.Props,e.PropIndex);
                        var size = V(runner.World.Arena.GetProp(runner.World.Arena.DynamicProp(e.PropIndex)).HalfSize)*2;
                        float strength = Mathf.InverseLerp(8,38,e.Strength);
                        fx.ConnectorShatter(V(e.Position),size,Mathf.Atan2(body.Rotation.Y,body.Rotation.X)*Mathf.Rad2Deg,
                            V(body.Velocity),V(e.Direction),PropView.ConnectorColor);
                        fx.RingBurst(V(e.Position),palette.flash,.18f,2.2f+strength*.5f,.18f);
                        fx.Glow(V(e.Position),palette.flash,2.4f,.5f,.12f);
                        fx.Star(V(e.Position),6,1.3f+strength*.45f);
                        fx.Sparks(V(e.Position),6,8+strength*3);
                        float emphasis = Mathf.Clamp(connectorImpact, .5f, 2f);
                        AddTrauma((.48f+strength*.12f)*emphasis,e.Direction.X);
                        if (cameraRig != null)
                            cameraRig.Kick(V(e.Direction),(.1f+strength*.05f)*emphasis,
                                (.018f+strength*.008f)*emphasis,.18f);
                        sfxPlayer.Play(Sfx.Joint, .7f);
                        sfxPlayer.Play(Sfx.Prop, .45f + strength * .2f);
                    }
                    break;
                case SimEventType.TerrainBump:
                {
                    // 2026-11-26: 1단 박치기·느린 넉백은 지형을 바꾸지 않는다. 부딪힌 감각만 짧은 둔탁음과 아주 가벼운 먼지로(같은 선수는 0.15초에 한 번).
                    int k = Mathf.Clamp(e.Fighter, 0, 1);
                    if (Time.unscaledTime - lastBumpAt[k] < 0.15f) break;
                    lastBumpAt[k] = Time.unscaledTime;
                    float hard = Mathf.InverseLerp(10f, 35f, e.Strength);
                    dust.Burst(V(e.Position), 1 + (int)(hard * 1.5f), 0.7f + hard * 0.4f, 0f);
                    sfxPlayer.Play(Sfx.WallTap, .25f + hard * .25f);
                    AddTrauma(0.03f + hard * 0.04f, -e.Direction.X);
                    break;
                }
                case SimEventType.TerrainCrack:
                {
                    terrainImpactTick = e.Tick;
                    terrainImpactFighter = e.Fighter;
                    // 리워크 3단계(2026-11-25): 금이 퍼짐. 돌가루와 금 길이에 비례한 둔탁한 소리. 흰 섬광은 쓰지 않는다(퍼지는 금이 가려지지 않게).
                    // 먼지는 벽 안쪽으로 조금 물려 작게(2026-11-26: 날아간 몸·착지를 가리지 않게).
                    float reach = Mathf.InverseLerp(0.2f, 3f, e.Strength);
                    dust.Burst(V(e.Position) + V(e.Direction) * 0.3f, 1 + (int)(reach * 2), 0.9f + reach * 0.6f, 0f);
                    fx.Shards(V(e.Position), -V(e.Direction), 70f, 3 + (int)(reach * 4), CurrentTheme.terrain, 6f + reach * 4f, 0.1f + reach * 0.05f, 0.45f);
                    AddTrauma(0.08f + reach * 0.16f, -e.Direction.X);
                    if (!BreakAtSameImpact(e)) sfxPlayer.Play(Sfx.WallCrack, .35f + reach * .35f);
                    break;
                }
                case SimEventType.TerrainBreak:
                {
                    // 쐐기가 떨어짐: 떨어진 넓이에 비례한 먼지·돌가루와 흔들림, 둔탁한 소리.
                    float amount = Mathf.InverseLerp(0.1f, 2.5f, e.Strength);
                    // 먼지는 줄이고 벽 안쪽으로 물린다(던지기가 가장 멋진 순간에 상대의 착지를 가리지 않게). 파괴감은 돌가루·흔들림·소리가 맡는다.
                    dust.Burst(V(e.Position) + V(e.Direction) * 0.4f, 2 + (int)(amount * 3), 1.2f + amount * 1.2f, 0f);
                    fx.Shards(V(e.Position), V(e.Direction), 90f, 7 + (int)(amount * 10), CurrentTheme.terrain, 9f + amount * 6f, 0.14f + amount * 0.1f, 0.5f);
                    AddTrauma(0.22f + amount * 0.4f, e.Direction.X);
                    boundaryView.Pulse(0.3f + amount * 0.4f);
                    sfxPlayer.Play(Sfx.WallBreak, .7f + amount * .3f);
                    break;
                }
                case SimEventType.FragmentDebris:
                {
                    // 작은 쐐기·밀려난 조각은 돌가루로 부서진다.
                    float amount = Mathf.InverseLerp(0.02f, 0.6f, e.Strength);
                    dust.Burst(V(e.Position), 1 + (int)(amount * 2), 0.9f + amount * 0.6f, 0f);
                    fx.Shards(V(e.Position), V(e.Direction).sqrMagnitude > 1e-4f ? V(e.Direction).normalized : Vector2.up, 160f, 3 + (int)(amount * 6), CurrentTheme.terrain, 6f + amount * 4f, 0.08f + amount * 0.08f, 0.6f);
                    break;
                }
                case SimEventType.FragmentHit:
                {
                    // 몸의 타격 연출에 돌이 부서지는 소리와 역방향으로 튀는 조각을 겹친다.
                    float amount = Mathf.InverseLerp(0.1f, 1f, e.Strength);
                    fx.Shards(V(e.Position), -V(e.Direction), 90f, 4 + Mathf.RoundToInt(amount * 3f), CurrentTheme.terrain,
                        6f + amount * 3f, .16f + .06f * amount, .32f);
                    sfxPlayer.Play(Sfx.FragHit, .48f + .20f * amount);
                    break;
                }
                case SimEventType.FragmentShatter:
                {
                    var at = V(e.Position);
                    var normal = V(e.SurfaceNormal).normalized;
                    if (normal.sqrMagnitude < .0001f)
                    {
                        // 비행 시간이 끝나 공중에서 흩어진 조각.
                        fx.Shards(at, -V(e.Direction), 100f, 4, CurrentTheme.terrain, 3f, .10f, .26f);
                        break;
                    }
                    float amount = Mathf.InverseLerp(.1f, 1.3f, e.Strength);
                    var incoming = V(e.Direction);
                    float direct = Mathf.Clamp01(-Vector2.Dot(incoming, normal));
                    float slide = Vector2.Dot(incoming, new Vector2(normal.y, -normal.x));
                    float weight = (.35f + .65f * amount) * (.5f + .5f * direct);
                    var contact = at + normal * .06f;
                    var rim = Color.Lerp(CurrentTheme.terrain, palette.flash, .45f);
                    fx.RingBurst(contact, rim, .18f, .9f + 1.1f * weight, .14f);
                    if (FlashStrength > 0f)
                        fx.Glow(contact, rim, 1.1f + weight, (.20f + .16f * weight) * FlashStrength, .10f);
                    dust.Burst(contact, 3 + Mathf.RoundToInt(amount * 3f), 2.5f + 2.5f * weight,
                        Mathf.Abs(slide) > .55f ? slide : 0f, normal);
                    fx.FragmentImpact(at, normal, incoming, amount, CurrentTheme.terrain);
                    cameraRig?.Kick(-normal, .06f + .12f * weight, .012f * weight, .14f);
                    AddTrauma(.13f + .20f * weight, -normal.x);
                    sfxPlayer.Play(Sfx.FragShatter, .68f + .32f * weight);
                    fragmentRattleAt = System.Math.Min(fragmentRattleAt, lastSimTime + .065);
                    break;
                }
                case SimEventType.FragmentSmash:
                {
                    // 몸이 떨어진 조각을 부숨(피해 없음): 짧은 흔들림·작은 고리·단단한 소리(시뮬레이션은 SmashHitstop만큼 멈춤).
                    float amount = Mathf.InverseLerp(0.1f, 1f, e.Strength);
                    fx.RingBurst(V(e.Position), CurrentTheme.terrain, 0.25f, 0.9f + amount * 0.4f, 0.16f);
                    AddTrauma(0.08f + amount * 0.06f, e.Direction.X);
                    sfxPlayer.Play(Sfx.FragShatter, .55f + amount * .2f);
                    break;
                }
                case SimEventType.SweepGrab:
                {
                    // 싹쓸이 잡기(2026-12-08 카드 4단계, 같은 날 사용자 요청으로 Rounds 스킬처럼 → "디테일이 너무 많다" 피드백으로 A안):
                    // 몸 중심에서 끌어오는 거리(Strength = 몸 반 크기 + 반경)까지, 판정과 같은 지형 교차(FighterCombat.SweepReach)로
                    // 벽에 막히는 데까지만 잡기 색 반투명 원판과 테두리 한 줄을 시전 자리에 팡 띄웠다가 몸으로 빨아들인다
                    // (같은 날 피드백으로 펼침 제거·빨아들이기). 범위로 잡힌 상대·조각도 같은 박자로 끌려온다. 판정과 무관한 연출만.
                    // 2026-12-09 "그물이 생긴 뒤 원 전체가 한 번 슉 옮겨 간다" 피드백: 잡기를 누른 채 움직이다 떼면 누를 때 잡기의 판정(자세 3틱째)과
                    // 뗀 뒤 떼서 잡기의 판정 첫 틱에 사건이 두 번 나서(약 0.1초 뒤 옮겨 간 자리) 두 번째 사건이 그물을 새 자리에 다시 띄웠다.
                    // 같은 날 사용자 결정으로 판정도 한 번이 됐다(Grip.SweepOncePerPress, QaRevisionTests.SweepOncePerPress_…). 그 스위치가 꺼진
                    // 설정(예전 기록)도 앞 그물이 아직 오므라드는 중이면 그 그물을 이어 간다(그 사이 잡힌 상대는 열린 그물을 타고, 조각은 앞 사건 기준).
                    if (fx.SweepFieldAlive(e.Fighter))
                        break;
                    var at = V(e.Position);
                    var arena = runner.World.Arena;
                    float body = runner.World.Config.HalfBody;
                    int points = BuildSweepOutline(e.Position, e.Strength, arena);
                    fx.SweepField(e.Fighter, at, body, e.Strength, sweepAngleScratch, sweepReachScratch, points, palette.gripReady);
                    terrainBreakView.MarkSweep(e.Fighter, e.Tick, e.Strength);
                    BeginSweepReel(e.Fighter, e.Strength);
                    sfxPlayer.Play(Sfx.Dash, .45f, 1.35f);
                    break;
                }
                case SimEventType.ThrowBlink:
                {
                    // 투척 점멸(2026-12-09 카드 5단계, 같은 날 "1+2"로 보강 → "게임이랑 어울리는 그래픽으로" → "잔상으로 이동하는 것보다
                    // 이동한 선이 번쩍이는 게 낫다" 피드백): 판정과 무관한 연출만.
                    // 순서: 충돌점 선수 색 고리 → 출발 자리 몸이 줄며 빠져나감 + 출발 → 도착 선이 한 번에 번쩍임(살짝 밝은 선수 색 가는 띠가
                    // 가늘어지며 사라짐, 몸 뒤) + "쉭" → 도착 자리로 큰 몸 윤곽이 모이고 몸이 날아온 방향으로 늘었다 튕김(FighterView) + "팟"(조금 늦게).
                    // 빈자리가 없어 제자리면 작은 고리 하나(실패 연출은 따로 정하지 않음).
                    var at = V(e.Position);
                    var origin = at + V(e.Direction);
                    var contact = at + V(e.SurfaceNormal);
                    var color = palette.FighterBody(e.Fighter);
                    float body = runner.World.Config.HalfBody * 2f;
                    if (e.Strength <= 0f)
                    {
                        fx.RingBurst(at, color, body * .3f, body * 1.2f, .14f);
                        break;
                    }
                    var lift = new Vector2(0f, FighterView.VisualLift);
                    var from = origin + lift;
                    var to = at + lift;
                    var size = new Vector2(body, body);
                    var hot = Color.Lerp(color, palette.flash, .2f);
                    // 1) 충돌점: 선수 색 고리(조각 자체의 부딪힘 연출은 따로 나온다).
                    fx.RingBurst(contact, color, body * .2f, body * 1.1f, .14f);
                    // 2) 출발 자리: 몸 모양이 진하게 남았다가 줄어들며 빠져나간다.
                    fx.Stamp(from, size, BlinkOriginLife, color, BlinkOriginAlpha, 1f, .4f);
                    // 3) 이동선: 출발 → 도착이 한 번에 그어져 번쩍였다가 가늘어진다. 같은 날 "선이 너무 튄다" 피드백으로 넓은 빛·흰 심·양 끝 빛을 빼고
                    //    살짝 밝은 선수 색 가는 띠 하나만, 몸 뒤(잔상 층)에 그린다.
                    fx.Beam(from, to, body * BlinkBeamWidth, BlinkBeamLife, hot, BlinkBeamAlpha);
                    sfxPlayer.Play(Sfx.Dash, .45f, 1.15f);
                    // 4) 도착: 큰 몸 윤곽이 몸 자리로 모이고(몸 늘림은 FighterView.OnEvent), 조금 늦게 "팟".
                    fx.Stamp(to, size, .14f, color, BlinkArriveAlpha, 1.6f, 1f, .04f);
                    blinkPopAt = System.Math.Min(blinkPopAt, lastSimTime + BlinkPopDelay);
                    break;
                }
                case SimEventType.MeteorBlast:
                {
                    // 유성화(2026-12-08 카드 3단계): 실제 폭발 반경(Strength)까지 부풀었다가 식는 불덩이. 판정과 무관한 연출만.
                    // 같은 날 피드백("그냥 번쩍이는 고리라서 타격의 느낌")으로 고리 두 개 대신 섬광 → 불덩이 → 충격파 → 불티·연기 → 화면 순서로 쌓았다.
                    var at = V(e.Position);
                    float radius = e.Strength;
                    var normal = V(e.SurfaceNormal);
                    var up = normal.sqrMagnitude > 1e-4f ? normal : V(e.Direction).sqrMagnitude > 1e-4f ? -V(e.Direction) : Vector2.up;
                    var core = PaletteAsset.CardFxColors.MeteorCore;
                    var fire = PaletteAsset.CardFxColors.MeteorFire;
                    var smoke = PaletteAsset.CardFxColors.MeteorSmoke;
                    // 1) 섬광: 반경 크기의 흰 원이 한두 프레임.
                    fx.Puff(at, Vector2.zero, radius * 1.1f, radius * 1.4f, .07f, palette.flash, palette.flash, core);
                    if (FlashStrength > 0f)
                        fx.Glow(at, fire, radius * 3.2f, .6f * FlashStrength, .32f);
                    // 2) 불덩이: 가운데 큰 덩이와 둘레 덩이들이 반경(지름 2R)까지 부풀며 노랑 → 주황 → 빨강으로 식는다.
                    fx.Puff(at, Vector2.zero, radius * .6f, radius * 2f, .4f, core, fire, palette.hit, 1f, 1.5f);
                    int blobs = 6 + Mathf.RoundToInt(radius * 2f);
                    for (int b = 0; b < blobs; b++)
                    {
                        float angle = (b + fx.Random(0f, .8f)) / blobs * Mathf.PI * 2f;
                        var dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                        fx.Puff(at + dir * radius * fx.Random(.2f, .45f), dir * radius * fx.Random(2.2f, 3.6f), radius * .3f,
                            radius * fx.Random(.75f, 1.05f), fx.Random(.3f, .45f), core, fire, palette.hit, 1f, 2f, fx.Random(0f, .04f));
                    }
                    // 3) 충격파: 얇은 고리 하나가 반경 바깥까지 빠르게.
                    fx.RingBurst(at, palette.flash, radius * .5f, radius * 2.4f, .18f);
                    // 4) 불티(중력으로 떨어짐)와 연기(불덩이가 식은 뒤 천천히 오름).
                    fx.Shards(at, up, 150f, 12 + Mathf.RoundToInt(radius * 2f), fire, 10f + radius * 2f, .11f, .6f);
                    fx.Shards(at, up, 110f, 6, core, 14f, .07f, .35f);
                    for (int k = 0; k < 6; k++)
                    {
                        var offset = new Vector2(fx.Random(-.6f, .6f), fx.Random(-.3f, .5f)) * radius;
                        fx.Puff(at + offset, up * fx.Random(.4f, 1f) + new Vector2(fx.Random(-.4f, .4f), 0f), radius * .45f,
                            radius * fx.Random(1.1f, 1.5f), fx.Random(.9f, 1.3f), smoke, smoke, palette.uiEmpty, .5f, 1.1f, fx.Random(.1f, .18f));
                    }
                    dust.Burst(at, 6, 3.2f, 0f);
                    // 5) 화면: 확대 펀치, 큰 흔들림, 낮게 깐 파괴음.
                    Punch(.035f, 10f * Frame);
                    cameraRig?.Kick(-up, .26f, .03f, .22f);
                    AddTrauma(.5f, e.Direction.X);
                    sfxPlayer.Play(Sfx.WallBreak, 1f, .72f);
                    sfxPlayer.Play(Sfx.HitStrong, .75f, .78f);
                    sfxPlayer.Play(Sfx.FragShatter, .55f, .6f);
                    break;
                }
                case SimEventType.FragmentLand:
                    dust.Burst(V(e.Position), 2, 1.1f, 0f);
                    sfxPlayer.Play(Sfx.FragLand, .3f);
                    break;
                case SimEventType.FragmentPickup:
                    dust.Burst(V(e.Position), 2, 1f, 0f);
                    sfxPlayer.Play(Sfx.FragPick, .52f);
                    break;
                case SimEventType.FragmentThrow:
                    // 조각마다 손끝 부스러기는 바로, 흔들림·소리는 PresentShardThrows가 선수별로 모아 한 번만.
                    fx.Shards(V(e.Position), -V(e.Direction), 55f, 3, CurrentTheme.terrain, 2.3f, .065f, .15f);
                    if (e.Fighter == 0 || e.Fighter == 1)
                    {
                        thrownShards[e.Fighter]++;
                        thrownAt[e.Fighter] += V(e.Position);
                        thrownDir[e.Fighter] += V(e.Direction);
                    }
                    break;
                case SimEventType.ThrowLanded:
                {
                    // 리워크(2026-11-26): 던지기 피해가 비행 끝에 들어감. 맞은 자리에 짧은 명중 연출(피해 숫자·체력바는 상태를 따른다).
                    var at = V(e.Position);
                    // 착지한 상대가 보여야 하므로 먼지 없이 짧은 빛만.
                    fx.Glow(at, palette.hit, 1.6f + e.Strength * 0.05f, 0.35f, 0.14f);
                    AddTrauma(0.12f + e.Strength * 0.01f);
                    sfxPlayer.Play(e.Strength >= 15f ? Sfx.HitStrong : Sfx.HitWeak, 0.8f);
                    break;
                }
                case SimEventType.JointBreak:
                    // 줄·경첩이 끊어짐(CP15): 연결점에서 작은 섬광과 먼지, 짧은 끊어지는 소리.
                    fx.Glow(V(e.Position), palette.flash, 1.6f, 0.4f, 0.15f);
                    fx.Shards(V(e.Position), Vector2.down, 140f, 4, CurrentTheme.prop, 6f, 0.12f, 0.35f);
                    AddTrauma(0.12f);
                    sfxPlayer.Play(Sfx.Joint);
                    break;
                case SimEventType.PropStrike:
                    // 돌진이 구조물을 침: 먼지, 작은 고리, 둔탁한 소리, 위력 비례 흔들림.
                    dust.Burst(V(e.Position), 3, 1.6f, 0f);
                    fx.RingBurst(V(e.Position), palette.energySoft, 0.22f, 0.9f + e.Strength * 0.02f, 0.16f);
                    AddTrauma(0.06f + e.Strength * 0.006f);
                    sfxPlayer.Play(Sfx.Prop, .5f);
                    break;
                case SimEventType.BoxKnockout:
                    // 상자가 기둥에서 빠짐(CP16): 상자 중심에서 먼지와 구조물 색 파편, 둔탁한 소리, 위력 비례 흔들림.
                    dust.Burst(V(e.Position), 5, 2.2f, 0f);
                    fx.Shards(V(e.Position), V(e.Direction), 70f, 4, CurrentTheme.prop, 7f, 0.16f, 0.4f);
                    AddTrauma(0.1f + e.Strength * 0.006f);
                    sfxPlayer.Play(Sfx.Prop, .8f);
                    break;
                case SimEventType.PropImpact:
                    // 구조물이 세게 부딪힘(09 6절): 작은 먼지와 둔탁한 소리. 속도 비례(5 → 작게, 20 이상 → 크게).
                {
                    float strength = Mathf.InverseLerp(5f, 20f, e.Strength);
                    dust.Burst(V(e.Position), 2 + Mathf.RoundToInt(strength * 3f), 1.2f + strength, 0f);
                    AddTrauma(0.02f + strength * 0.06f);
                    sfxPlayer.Play(Sfx.Prop, .35f + strength * .4f);
                    break;
                }
                case SimEventType.Clash:
                    // 접점의 별 모양 폭발과 불꽃, 양쪽 외곽선 번쩍임, 중간 흔들림, 금속성 소리.
                    fx.Star(onBody, 8, 1.1f);
                    fx.Sparks(onBody, 12, 15f);
                    fx.RingBurst(onBody, palette.energy, 0.2f, 1.2f, 0.15f);
                    fx.Glow(onBody, palette.flash, 2.6f, 0.5f, 0.22f);
                    fx.Glow(onBody, palette.energy, 3.6f, 0.3f, 0.3f);
                    fighter0.FlashOutline(4f * Frame);
                    fighter1.FlashOutline(4f * Frame);
                    AddTrauma(0.3f);
                    sfxPlayer.Play(Sfx.Clash);
                    break;
                case SimEventType.WallSplat:
                {
                    // 금 간 자국, 먼지 폭발, 강한 흔들림, 확대, 묵직한 충돌음, 작은 지형 파편.
                    var point = V(e.Position);
                    var normal = V(e.Direction);
                    // 리워크 3단계(2026-11-25): 부서지는 지형에 부딪히면 진짜 금이 그려지므로 그림 금·흰 섬광을 빼고(금이 가려지지 않게) 흙먼지만 키운다.
                    bool breakable = OnBreakableTerrain(point, normal) || (e.Tick == terrainImpactTick && e.Fighter == terrainImpactFighter);
                    if (!breakable)
                        fx.Crack(point, normal);
                    dust.Burst(point, breakable ? 6 : 4, 2.6f, Mathf.Abs(normal.x) > 0.5f ? normal.x : 0f);
                    fx.Shards(point, normal, 110f, 6, CurrentTheme.terrain, 7f, 0.15f, 0.55f);
                    if (!breakable)
                    {
                        fx.RingBurst(point, palette.flash, 0.3f, 1.8f, 0.2f);
                        fx.Glow(point, palette.flash, 2.8f, 0.35f, 0.22f);
                    }
                    AddTrauma(0.5f, e.Direction.X);
                    Punch(0.02f, 8f * Frame);
                    postFx.Pulse(0.25f, 0.15f);
                    boundaryView.Pulse(0.5f);
                    sfxPlayer.Play(Sfx.WallSplat);
                    break;
                }
                case SimEventType.BoundaryHit:
                {
                    // 경계(2026-11-26 개편): 닿은 점에만 그 선수 색의 짧은 막대·작은 고리, 몸은 FighterView가 찌그러뜨린다. 긴 빨간 물결 없음.
                    // 던지기로 상단에 부딪히면 경계 자체의 피해가 0이어도 강한 연출을 쓴다.
                    var point = V(e.Position);
                    bool strong = e.IsStrongBoundaryHit;
                    var who = palette.FighterBody(Mathf.Clamp(e.Fighter, 0, 1));
                    // 닿은 점에서 가장자리를 따라 선수 색 물결이 퍼지고 비네트가 조여진다.
                    var inward = V(e.Direction);
                    boundaryView.Hit(point, inward, who, strong ? 1f : 0.4f);
                    fx.RingBurst(point, who, 0.2f, strong ? 1.5f : 0.8f, strong ? 0.24f : 0.16f);
                    fx.Glow(point, palette.flash, strong ? 1.8f : 1f, strong ? 0.32f : 0.14f, 0.16f);
                    // 경계 타격감(2026-11-28): 경계가 선수를 안쪽으로 뱉어 내는 느낌. 선수 색 파편·먼지가 안쪽으로 튀고,
                    // 카메라는 바깥으로 한 번 밀렸다 돌아오며, 강한 충돌에는 살짝 확대·화면 맥박과 둔탁한 타격음을 겹친다.
                    fx.Shards(point, inward, 70f, strong ? 7 : 3, who, strong ? 9f : 6f, strong ? 0.18f : 0.12f, 0.4f);
                    var dustNormal = e.TopThrowImpact ? inward : Vector2.up;
                    dust.Burst(point, strong ? 4 : 2, 1.6f, Mathf.Abs(inward.x) > 0.5f ? inward.x : 0f, dustNormal);
                    AddTrauma(strong ? 0.22f : 0.04f, -inward.x);
                    if (cameraRig != null)
                        cameraRig.Kick(-inward, strong ? 0.12f : 0.04f, strong ? 0.012f : 0f, strong ? 0.22f : 0.12f);
                    if (strong)
                    {
                        Punch(0.012f, 5f * Frame);
                        postFx.Pulse(0.2f, 0.12f);
                        sfxPlayer.Play(Sfx.HitWeak, 0.5f);
                    }
                    sfxPlayer.Play(Sfx.Boundary, strong ? 0.85f : 0.4f);
                    break;
                }
                case SimEventType.BounceRebound:
                    // 경직·돌진 중 지형에 튕김: 먼지, 작은 고리, 세기 비례 흔들림.
                    dust.Burst(V(e.Position), 3, 1.4f, Mathf.Abs(e.Direction.X) > 0.5f ? e.Direction.X : 0f);
                    fx.RingBurst(V(e.Position), palette.uiSub, 0.2f, 0.8f + e.Strength * 0.02f, 0.16f);
                    AddTrauma(0.04f + e.Strength * 0.006f);
                    sfxPlayer.Play(Sfx.Land, 0.6f);
                    break;
                case SimEventType.KO:
                {
                    // 큰 폭발. 히트스탑 20틱 뒤 진 쪽 몸이 조각난다(UpdateKnockout).
                    var center = Fighter(e.Fighter).BodyCenter;
                    fx.RingBurst(center, palette.flash, 0.5f, 4.5f, 0.35f);
                    if (FlashLevel > 0) fx.Glow(center, palette.flash, 6f, 0.5f, 0.4f);
                    fx.Shards(center, Vector2.up, 360f, 10, palette.FighterBody(e.Fighter), 12f, 0.26f, 0.6f);
                    if (!reduceMotion && FlashLevel >= 2)
                        fx.ScreenFlash(false, FlashStrength);
                    AddTrauma(0.6f, e.Direction.X);
                    Punch(0.03f, 12f * Frame);
                    postFx.Pulse(0.6f, 0.25f);
                    boundaryView.Pulse(1f);
                    sfxPlayer.Play(Sfx.KO);
                    break;
                }
            }
        }

        /// <summary>
        /// 옵션 미리보기의 재생(2026-11-30): KO와 같은 화면 효과(빛 번짐·화면 섬광·흔들림·확대·색수차·경계 파동)를 지금 단계로 한 번 보여 준다.
        /// 그림·소리만 바꾸며 월드·판정에는 쓰지 않는다.
        /// </summary>
        public void PreviewImpact(Vector2 at)
        {
            fx.RingBurst(at, palette.flash, 0.5f, 4.5f, 0.35f);
            if (FlashLevel > 0) fx.Glow(at, palette.flash, 6f, 0.5f, 0.4f);
            dust.Burst(at, 6, 1.6f, 0f);
            if ((cameraRig == null || !cameraRig.ReduceMotion) && FlashLevel >= 2)
                fx.ScreenFlash(false, FlashStrength);
            AddTrauma(0.6f);
            Punch(0.03f, 12f * Frame);
            postFx.Pulse(0.6f, 0.25f);
            boundaryView.Pulse(1f);
            sfxPlayer.Play(Sfx.KoScatter, .8f);
        }

        /// <summary>
        /// 이번 프레임에 모은 조각 던지기를 선수별로 낸다. 한 개는 예전 그대로(흔들림 0.10, 던지는 소리).
        /// 여러 개(다중 들기 묶음 던지기)는 개수에 비례해 바깥으로 퍼지는 고리·앞쪽 파편·큰 흔들림·짧은 확대, 소리는 한 번만 낮고 묵직하게.
        /// </summary>
        void PresentShardThrows()
        {
            for (int k = 0; k < 2; k++)
            {
                int count = thrownShards[k];
                if (count == 0)
                    continue;
                var at = thrownAt[k] / count;
                var dir = thrownDir[k];
                thrownShards[k] = 0;
                thrownAt[k] = thrownDir[k] = Vector2.zero;
                if (count == 1)
                {
                    AddTrauma(.10f, dir.x);
                    sfxPlayer.Play(Sfx.FragThrow, .8f);
                    continue;
                }
                var ahead = dir.sqrMagnitude > 1e-4f ? dir.normalized : Vector2.right;
                float weight = Mathf.InverseLerp(2f, 8f, count);
                fx.RingBurst(at, palette.flash, 0.3f, 1.4f + 1.4f * weight, 0.16f);
                fx.Shards(at, ahead, 40f + 25f * weight, 4 + count, CurrentTheme.terrain, 11f + 4f * weight, .09f, .3f);
                AddTrauma(.16f + .14f * weight, dir.x);
                Punch(.012f + .012f * weight, 6f * Frame);
                sfxPlayer.Play(Sfx.FragThrow, 1f, Mathf.Lerp(.9f, .72f, weight));
                sfxPlayer.Play(Sfx.Throw, .55f, .85f);
            }
        }

        void AddTrauma(float amount, float horizontalDirection = 0)
        {
            if (cameraRig != null)
                cameraRig.AddTrauma(amount, horizontalDirection);
        }

        void Punch(float amount, float duration)
        {
            if (cameraRig != null)
                cameraRig.Punch(amount, duration);
        }
    }
}
