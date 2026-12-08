using System;
using Knockbox.Game.Cards;
using Knockbox.Presentation;
using Knockbox.Simulation;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.U2D;
using UnityEngine.UI;

namespace Knockbox.Game.UI
{
    /// <summary>모놀리스(비석) 색. 프리팹에서 바꾸면 세 비석에 함께 적용된다.</summary>
    [Serializable]
    public struct MonolithStyle
    {
        public Color body, bodyLit, rim, rimLit, face, faceLit, iconFill, stripe, icon, iconOnFill;
        public Color nameBand, nameText, nameLit, panel, text, dimText, silhouette, silhouetteRim, silhouetteText;

        public static MonolithStyle Default => new MonolithStyle
        {
            body = PaletteAsset.MonolithDefaults.Body, bodyLit = PaletteAsset.MonolithDefaults.BodyLit,
            rim = PaletteAsset.MonolithDefaults.Rim, rimLit = PaletteAsset.MonolithDefaults.RimLit,
            face = PaletteAsset.MonolithDefaults.Face, faceLit = PaletteAsset.MonolithDefaults.FaceLit,
            iconFill = PaletteAsset.MonolithDefaults.IconFill, stripe = PaletteAsset.MonolithDefaults.Stripe,
            icon = PaletteAsset.MonolithDefaults.Icon, iconOnFill = PaletteAsset.MonolithDefaults.IconOnFill,
            nameBand = PaletteAsset.MonolithDefaults.NameBand, nameText = PaletteAsset.MonolithDefaults.NameText,
            nameLit = PaletteAsset.MonolithDefaults.NameLit, panel = PaletteAsset.MonolithDefaults.Panel,
            text = PaletteAsset.MonolithDefaults.NeutralText, dimText = PaletteAsset.MonolithDefaults.DimText,
            silhouette = PaletteAsset.MonolithDefaults.Silhouette, silhouetteRim = PaletteAsset.MonolithDefaults.SilhouetteRim,
            silhouetteText = PaletteAsset.MonolithDefaults.SilhouetteText,
        };

        /// <summary>호버한 비석의 아이콘 배경 등급색(일반 옥빛, 희귀 강철 파랑, 전설 벽돌 빨강). 플레이어 색으로 돌리지 않는다.</summary>
        public static Color RarityColor(AugmentRarity rarity) =>
            rarity == AugmentRarity.Legendary ? PaletteAsset.MonolithDefaults.RarityLegendary
            : rarity == AugmentRarity.Rare ? PaletteAsset.MonolithDefaults.RarityRare
            : PaletteAsset.MonolithDefaults.RarityCommon;

        /// <summary>등급색 위 발동 방식 무늬의 색(등급색과 같은 색상의 옅은 파스텔).</summary>
        public static Color RarityPatternColor(AugmentRarity rarity) =>
            rarity == AugmentRarity.Legendary ? PaletteAsset.MonolithDefaults.RarityLegendaryPattern
            : rarity == AugmentRarity.Rare ? PaletteAsset.MonolithDefaults.RarityRarePattern
            : PaletteAsset.MonolithDefaults.RarityCommonPattern;

        /// <summary>
        /// 점등(금색 계열) 색만 색상환에서 delta도 돌린다. 명도·채도는 그대로라 P1(delta 0)은 기존 색과 같고,
        /// 다른 플레이어가 고를 때 그 플레이어 색으로 켜진다(2026-11-17 CP7: 호버·흡수가 P1 색으로 고정되던 문제).
        /// </summary>
        public MonolithStyle WithLitHue(float delta)
        {
            var s = this;
            s.bodyLit = ShiftHue(bodyLit, delta); s.rimLit = ShiftHue(rimLit, delta); s.faceLit = ShiftHue(faceLit, delta);
            s.iconFill = ShiftHue(iconFill, delta); s.stripe = ShiftHue(stripe, delta); s.iconOnFill = ShiftHue(iconOnFill, delta);
            s.nameLit = ShiftHue(nameLit, delta);
            return s;
        }

        /// <summary>색상만 delta(0~1 한 바퀴) 돌린다. 알파·명도·채도 유지.</summary>
        public static Color ShiftHue(Color c, float delta)
        {
            if (Mathf.Approximately(delta, 0)) return c;
            Color.RGBToHSV(c, out float h, out float sat, out float v);
            var shifted = Color.HSVToRGB(Mathf.Repeat(h + delta, 1f), sat, v);
            shifted.a = c.a;
            return shifted;
        }

        /// <summary>P1 색을 기준으로 해당 플레이어 색까지의 색상 차이(0~1).</summary>
        public static float HueDelta(Color player1, Color player)
        {
            Color.RGBToHSV(player1, out float h0, out _, out _);
            Color.RGBToHSV(player, out float h, out _, out _);
            return h - h0;
        }
    }

    /// <summary>
    /// 모놀리스 한 개. 화면 안에 윗부분이 보이는 비석이다. 윤곽은 맵 편집기의 상자 하나(크기 조절 + 두점자르기)로 만든 볼록 다각형을
    /// SetOutline으로 받는다(받지 않으면 아래 윤곽 값으로 만든 기본 비석). 외곽선·카드 면·이름 띠·패널은 그 윤곽을 안쪽으로 줄이고
    /// 높이로 잘라 만들어 몸체에 새겨진 한 덩어리로 보인다(그림자 투영도 같은 윤곽).
    /// 카드 면이 몸체 대부분을 차지하며 위에서 아래로 그림 → 이름 띠 → 어두운 텍스트 패널이다.
    /// 점등은 면과 몸체의 발광이 마스크로 아래에서 위로 차오르고, 꺼질 때 위에서 아래로 빠진다. 판정과 무관한 표시 전용 오브젝트이며 원점은 바닥 가운데다.
    /// 점등(호버)한 비석(2026-12-05): 몸체 발광은 고르는 플레이어 색 계열로 은은하게, 외곽선·이름 글자는 플레이어 색, 이름 띠·설명 바탕은 어두운 색 그대로,
    /// 아이콘 배경은 카드 등급색이고 그 위(아이콘 뒤)에 발동 방식 무늬가 계속 움직인다(확정 연출 중에도).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MonolithView : MonoBehaviour
    {
        public const float CanvasUnitsPerWorld = 100f;
        const int RimOrder = 3, BodyOrder = 4, GlowOrder = 5, FaceOrder = 6, FaceGlowOrder = 7, FillOrder = 8;
        const int PartOrder = 9, StripeOrder = 10, IconOrder = 11, TextOrder = 13, StripeCount = 16;
        /// <summary>발동 방식 무늬의 움직임(유닛/초). 표시 전용 실제 시간. 고리의 변은 사선과 같은 속도로 나아간다(<see cref="RingPeriod"/>).</summary>
        public const float StripeFlowSpeed = .45f;
        const int RingCount = 3;
        // 무늬 밀도(2026-12-05 사용자 확인: 순간 발동의 퍼지는 고리가 적당): 세 무늬 모두 같은 선 굵기(RingWidth)로,
        // 아이콘 배경에서 칠해진 평균 면적이 고리(약 4%)와 비슷하게 맞춘다. 사선 간격은 고리의 45° 변 사이 간격과 같은 1.33.
        // 사선·갈매기도 고리처럼 중심에서 멀수록 옅어지므로(EdgeFade) 가장 진한 곳은 고리와 같은 불투명도(1)로 둔다.
        // 선 굵기는 2026-12-06 사용자 요청으로 0.1 → 0.16 → 0.2. 세 무늬가 같은 굵기라 서로의 밀도 비율은 그대로다(사선은 stripeWidth).
        // 띠 하나는 한 색이라 가운데가 중심에 가까운 긴 사선이 더 진하게 쌓인다. 사선만 조금 낮춰 세 무늬의 밀도를 맞춘다.
        const float RingWidth = .2f, StripeAlpha = .74f, ChevronAlpha = 1f;
        /// <summary>조건 유지 갈매기(∧) 무늬 팔의 기울기(세로/가로, 2026-12-05 사용자 확정 그림 기준 약 27°).</summary>
        const float ChevronSlope = .5f;
        /// <summary>그림 영역 그늘: 바깥 변의 검정 투명도와, 그늘이 끝나는 안쪽 다각형의 크기(가운데 기준 배율).</summary>
        const float ShadeAlpha = .22f, ShadeInner = .45f;
        // 무늬 박자(2026-12-05 사용자 선택 1·3·4·5): 정박으로만 흐르면 심심해 완급·비석별 박자·호버 힘주기·반짝임을 더한다. 모두 표시 전용 실제 시간.
        /// <summary>
        /// 1. 꿈틀 흐름(2026-12-06 사용자 요청 "슉 갔다가 움직이다가 슉"): DashEverySeconds초마다 줄 간격의 DashSpacings만큼 나아가는데, 그중 DashShare를
        /// 순간적으로(시간 상수 DashSeconds) 슉 나아가고 나머지는 멈추지 않고 천천히 기어간다. 같은 날 "1.2박자(약 3.6초)마다"는 느리고 정적이라는 확인으로
        /// "1초마다 한 번"으로 바꿨다(평균 속도는 줄 간격 0.6배/초, 사선 기준 속도의 약 1.8배). 세 무늬가 같은 시간을 써 함께 움직인다.
        /// </summary>
        const float DashEverySeconds = 1f, DashSpacings = .6f, DashShare = .8f, DashSeconds = .14f;
        /// <summary>3. 비석별 박자: 자리(<see cref="RhythmSlot"/>)마다 빠르기와 시작 시점이 조금씩 다르다.</summary>
        static readonly float[] RhythmSpeed = { 1f, .88f, 1.13f }, RhythmOffset = { 0f, 1.3f, 2.2f };
        /// <summary>4. 호버 힘주기: 점등이 시작되면 무늬가 이만큼(박자 수) 빠르게 한 번 더 나아가고(지수 감속) 평소대로 돌아간다. 되풀이는 꿈틀 흐름(1)이 맡는다.</summary>
        const float SurgeBeats = .9f, SurgeRate = 4f, SurgeLitThreshold = .05f;
        /// <summary>5. 반짝임: 몇 초마다 작은 빛이 그림 영역을 가로지르며 가까운 선 조각을 밝힌다.</summary>
        const float SparkleEvery = 4.2f, SparkleSeconds = .9f, SparkleRadius = .45f, SparkleBoost = 1.6f, SparkleLength = .9f;

        [Header("기본 윤곽(유닛) - 맵 편집기 윤곽이 없을 때만 쓴다")]
        [SerializeField, Min(3f), Tooltip("비석 아랫변 폭. 캐릭터 몸(0.72)의 8~9배 안팎")] float width = 6.2f;
        [SerializeField, Min(8f), Tooltip("비석 높이. 화면 높이(약 19.4)의 75~85%")] float height = 15.4f;
        [SerializeField, Range(0f, .2f), Tooltip("위로 갈수록 한쪽에서 줄이는 비율(폭 기준)")] float taper = .035f;
        [SerializeField, Range(0f, 2f), Tooltip("위 두 모서리 깎기")] float topChamfer = .95f;
        [SerializeField, Range(0f, .3f), Tooltip("배경과 구분되는 외곽선 두께")] float rimWidth = .12f;
        [Header("카드 면(유닛, 바닥 기준)")]
        [SerializeField, Range(.1f, 1f), Tooltip("몸체 가장자리에서 카드 면까지")] float faceInset = .38f;
        [SerializeField, Range(0f, 1.2f), Tooltip("카드 면 네 모서리 깎기")] float faceChamfer = .5f;
        [SerializeField] float faceBottom = .7f;
        [SerializeField, Tooltip("카드 면 위로 남기는 몸체(유닛). 작을수록 면이 몸체를 더 차지한다")] float faceTopMargin = 1.35f;
        [SerializeField] float panelTop = 5.6f;
        [SerializeField] float bandGap = .25f;
        [SerializeField] float bandHeight = 1.4f;
        [SerializeField] float iconGap = .25f;
        [Header("텍스트 패널(유닛)")]
        [SerializeField, Tooltip("패널 위·아래 여백")] float panelPadding = .35f;
        [SerializeField, Tooltip("설명 한 줄 간격")] float descriptionPitch = .54f;
        [SerializeField, Tooltip("효과 한 줄 간격")] float effectPitch = .6f;
        [SerializeField, Tooltip("설명과 효과 사이")] float descriptionGap = .25f;
        [Header("점등")]
        [SerializeField, Range(1f, 1.3f), Tooltip("켜질 때 이름 띠 확대")] float bandHoverScale = 1.08f;
        [SerializeField, Min(.2f), Tooltip("상시 적용 사선 무늬 간격(줄에 수직)")] float stripeSpacing = 1.33f;
        [SerializeField, Range(0f, .4f), Tooltip("상시 적용 사선 무늬 굵기(0이면 무늬 없음)")] float stripeWidth = .2f;
        [SerializeField, Range(0f, 1f), Tooltip("다른 비석을 호버했을 때 어두워지는 정도")] float silhouetteDepth = .92f;
        [SerializeField] MonolithStyle style = MonolithStyle.Default;
        // 표시에 쓰는 색: 저장된 style에서 점등 색만 고르는 플레이어 색으로 돌린 것.
        MonolithStyle shown = MonolithStyle.Default;
        float litHue;
        bool shownReady;
        // 호버한 비석의 외곽선·이름 글자 색(고르는 플레이어 색), 아이콘 배경 등급, 발동 방식 무늬.
        Color playerColor = PaletteAsset.MonolithDefaults.RimLit;
        bool hasPlayerColor;
        AugmentRarity rarity;
        CardActivation activation;
        Vector2[] fillArea;
        // 무늬 조각: 프리팹의 사선 무늬 칸(stripes) 뒤에 필요한 만큼 실행 중에 더한다(표시 전용, 저장하지 않는다).
        readonly System.Collections.Generic.List<SpriteRenderer> pattern = new System.Collections.Generic.List<SpriteRenderer>();
        int patternUsed;
        [Header("부품(프리팹에 저장)")]
        [SerializeField] SpriteRenderer rim, body, bodyGlow, face, faceGlow, iconFill, nameBand, panel;
        [SerializeField] SpriteRenderer[] stripes = new SpriteRenderer[StripeCount];
        [SerializeField] SpriteRenderer[] iconParts = new SpriteRenderer[4];
        [SerializeField] SpriteRenderer iconSprite;
        [SerializeField] SpriteMask lightMask;
        /// <summary>
        /// 움직이는 아이콘(2026-12-09, CardFace.iconAnimation): 카드 프리팹을 아이콘 자리에 실행 중에 복제한다(저장하지 않는다).
        /// 조각 스프라이트는 모양만 쓰는 재질(Knockbox/SpriteFlatTint)로 도형 아이콘과 같은 색을 칠하고, 비석이 켜져 있는 동안만 재생한다.
        /// </summary>
        GameObject iconRig, iconRigSource;
        SpriteRenderer[] iconRigParts = Array.Empty<SpriteRenderer>();
        Animator iconRigAnimator;
        bool iconRigPlaying;
        static Material flatTintMaterial;
        static readonly System.Collections.Generic.Dictionary<GameObject, Rect> iconRigFrames = new System.Collections.Generic.Dictionary<GameObject, Rect>();
        /// <summary>아이콘 아트 캔버스 한 변(512픽셀, 100픽셀/유닛). 움직이는 아이콘은 이 틀(움직이는 범위가 더 크면 그 범위)을 아이콘 칸에 맞춘다.</summary>
        public const float IconArtFrame = 5.12f;
        /// <summary>
        /// 무늬만 그림 영역(아이콘 배경) 모양 안에서 보이게 하는 마스크(2026-12-06 사용자 요청: 띠가 바깥 테두리 밑으로 들어가는 느낌).
        /// 그림 영역 조각(Icon_fill)의 자식으로 같은 모양 스프라이트를 쓰며, 저장된 프리팹에 없으면 실행 중에 만든다.
        /// 발광 마스크(lightMask)는 무늬 순서를 빼고 발광 부품만, 이 마스크는 무늬 순서만 맡는다(스프라이트 마스크는 겹치면 합쳐 보이기 때문).
        /// </summary>
        SpriteMask fillMask;
        /// <summary>
        /// 그림 영역 가장자리를 살짝 어둡게 하는 그늘(2026-12-06 사용자 요청: 단색 바탕이 평평해 어색함). 그림 영역 조각(Icon_fill)의 자식으로
        /// 같은 모양의 띠 메시를 실행 중에 만들고, 바깥 변에서 안쪽으로 옅어지는 그러데이션 텍스처를 입힌다. 그림 영역처럼 발광 마스크 안에서만 보인다.
        /// </summary>
        SpriteRenderer fillShade;
        Vector2[] shadeFor;
        /// <summary>갈매기 한 줄을 한 조각으로 그리는 스프라이트(꼭짓점은 맞붙여 자른 모양). 그림 영역 폭이 바뀌면 다시 만든다.</summary>
        Sprite chevronSprite;
        float chevronSpriteWidth;
        Sprite bandSprite;
        [SerializeField] Canvas canvas;
        [SerializeField] Text title, description;
        [SerializeField] Text[] effects = new Text[CardFaceCatalog.EffectMaxLines];
        [SerializeField, Tooltip("보유 개수 표시용 빈 칸(후속)")] Text countSlot;
        [SerializeField] Button hit;

        readonly Color[] effectBase = new Color[CardFaceCatalog.EffectMaxLines];
        Vector2[] outline, authored;
        bool listening;
        float bandBaseScale = 1, titleFit = 1, depth;
        // 진입 연출: 플레이어 색 기운(0~1)과 카드 내용이 드러나는 경계(로컬 높이, 이 위만 보임). 기본은 기운 없음·내용 모두 보임.
        float energy;
        Color energyColor = PaletteAsset.MonolithDefaults.EnergyHighlight;
        float contentFront = float.NegativeInfinity;

        /// <summary>
        /// 진입 연출 상태. energy는 플레이어 색 기운이 아래에서 차오른 정도(0~1, 이미 이징한 값), color는 그 색,
        /// contentFront는 카드 내용(아이콘·이름 띠·패널·글자)이 보이는 경계 높이다. +무한이면 빈 비석, -무한이면 모두 보인다.
        /// </summary>
        public void SetEntrance(float energyFill, Color color, float front)
        {
            energy = Mathf.Clamp01(energyFill);
            energyColor = color;
            contentFront = front;
        }
        public float Energy => energy;
        /// <summary>
        /// 카드 내용이 보이는 정도(0 빈 비석 ~ 1). y는 그 내용의 아랫변이다. 걷히는 기운이 아랫변을 지나야 보이기 시작하므로
        /// 아직 기운이 남은 자리 위에 내용이 겹쳐 보이지 않는다.
        /// </summary>
        public float ContentVisible(float y) => float.IsPositiveInfinity(contentFront) ? 0 : float.IsNegativeInfinity(contentFront) ? 1
            : Smooth(Mathf.Clamp01((y - contentFront) / .6f));
        public float IconContentY => IconBottom;
        public Color BodyGlowColor => bodyGlow.color;

        /// <summary>
        /// 원근 보정: 0이면 그대로, 클수록 꺼진 상태 색을 어둡게 한다(뒤에 있는 작은 비석). 켜지는 만큼 보정이 빠져 호버한 비석은 늘 밝다.
        /// </summary>
        /// <summary>점등 색의 색상 회전(MonolithStyle.HueDelta). 0이면 저장된 색 그대로.</summary>
        public void SetLitHue(float delta)
        {
            litHue = delta;
            shown = style.WithLitHue(delta);
            shownReady = true;
        }
        public float LitHue => litHue;

        /// <summary>점등했을 때 외곽선과 이름 글자 색(고르는 플레이어 색). 부르지 않으면 점등 금색을 쓴다.</summary>
        public void SetPlayerColor(Color color)
        {
            playerColor = color;
            hasPlayerColor = true;
        }
        public AugmentRarity Rarity => rarity;
        public CardActivation Activation => activation;
        public Color RimColor => rim.color;
        /// <summary>이번 프레임에 그린 무늬 조각 수(0이면 무늬 없음).</summary>
        public int PatternCount => patternUsed;
        public Vector2 PatternPartPosition(int index) => pattern[index].transform.localPosition;

        public void SetDepth(float amount) => depth = Mathf.Clamp01(amount);
        public float Depth => depth;

        public event Action Clicked;
        public float Width => Bounds(CurrentOutline).width;
        public float Height => Bounds(CurrentOutline).yMax;
        /// <summary>맵 편집기에서 만든 윤곽을 쓰는지(아니면 기본 윤곽 값).</summary>
        public bool UsesAuthoredOutline => authored != null;
        public float FaceBottom => faceBottom;
        public float FaceTop => Height - faceTopMargin;
        public float PanelTop => panelTop;
        public float BandBottom => panelTop + bandGap;
        public float BandTop => BandBottom + bandHeight;
        public float IconBottom => BandTop + iconGap;
        public float FaceCenterY => (faceBottom + FaceTop) * .5f;
        public Button Hit => hit;
        public Text Title => title;
        public Text Description => description;
        public Text Effect(int line) => effects[line];
        public Canvas Canvas => canvas;
        public bool IconPartVisible(int part) => iconParts[part].enabled;
        public bool IconSpriteVisible => iconSprite.enabled;
        /// <summary>움직이는 아이콘이 있는지, 지금 재생 중인지, 조각 색, 뿌리(검사용).</summary>
        public bool IconAnimationVisible => iconRig != null && iconRig.activeSelf;
        public bool IconAnimationPlaying => IconAnimationVisible && iconRigPlaying;
        public GameObject IconAnimationSource => iconRig != null ? iconRigSource : null;
        public Color IconAnimationColor => iconRigParts.Length > 0 ? iconRigParts[0].color : PaletteAsset.Transparent;
        public Transform IconAnimationRoot => iconRig != null ? iconRig.transform : null;
        public Color BodyColor => body.color;
        public Color FillColor => iconFill.color;
        public Color TitleColor => title.color;
        public float BandScale => nameBand.transform.localScale.y / Mathf.Max(.0001f, bandBaseScale);
        /// <summary>발광이 차오른 높이(바닥 기준 유닛). 0이면 꺼짐.</summary>
        public float GlowHeight => lightMask != null && lightMask.enabled ? lightMask.transform.localScale.y : 0;
        public RectTransform HitArea => hit.GetComponent<RectTransform>();
        public bool Built => body != null && rim != null && bodyGlow != null && iconFill != null && lightMask != null
            && canvas != null && title != null && hit != null && countSlot != null && stripes != null && stripes.Length > 0 && stripes[0] != null;
        /// <summary>몸체 윤곽(로컬, 반시계, 원점은 바닥 가운데). 그림자 투영에 쓴다.</summary>
        public Vector2[] Outline => CurrentOutline;
        Vector2[] CurrentOutline => authored ?? (outline ??= Band(width, height, taper, 0, 0, height, 0, topChamfer));

        /// <summary>
        /// 맵 편집기 상자에서 온 윤곽(로컬, 반시계, 원점은 바닥 가운데)을 쓴다. null이면 기본 윤곽으로 돌아간다.
        /// 몸체·카드 면·발광·그림자·클릭 영역이 모두 이 윤곽을 따른다.
        /// </summary>
        public void SetOutline(Vector2[] local)
        {
            authored = local == null ? null : Clean(local);
            outline = null;
            Layout();
        }

        void Awake() => Listen();

        void Listen()
        {
            if (listening || hit == null) return;
            listening = true;
            hit.onClick.AddListener(() => Clicked?.Invoke());
        }

        /// <summary>
        /// 몸체 가장자리에서 inset만큼 안쪽, bottom~top 높이의 볼록 다각형(반시계). 아래 모서리는 bottomCut, 위 모서리는 topCut만큼 깎는다.
        /// 몸체(inset 0)·외곽선(음수 inset)·카드 면·이름 띠·패널이 모두 이 함수를 써서 가장자리 기울기가 같다.
        /// </summary>
        public static Vector2[] Band(float width, float height, float taper, float inset, float bottom, float top, float bottomCut, float topCut)
        {
            float Half(float y) => width * .5f - taper * width * (y / height) - inset;
            float limit = Mathf.Min((top - bottom) * .45f, Half(top) * .9f);
            bottomCut = Mathf.Clamp(bottomCut, 0, limit);
            topCut = Mathf.Clamp(topCut, 0, limit);
            var points = new System.Collections.Generic.List<Vector2>(8);
            if (bottomCut > .0001f)
            {
                points.Add(new Vector2(-Half(bottom) + bottomCut, bottom));
                points.Add(new Vector2(Half(bottom) - bottomCut, bottom));
                points.Add(new Vector2(Half(bottom + bottomCut), bottom + bottomCut));
            }
            else
            {
                points.Add(new Vector2(-Half(bottom), bottom));
                points.Add(new Vector2(Half(bottom), bottom));
            }
            if (topCut > .0001f)
            {
                points.Add(new Vector2(Half(top - topCut), top - topCut));
                points.Add(new Vector2(Half(top) - topCut, top));
                points.Add(new Vector2(-Half(top) + topCut, top));
                points.Add(new Vector2(-Half(top - topCut), top - topCut));
            }
            else
            {
                points.Add(new Vector2(Half(top), top));
                points.Add(new Vector2(-Half(top), top));
            }
            if (bottomCut > .0001f) points.Add(new Vector2(-Half(bottom + bottomCut), bottom + bottomCut));
            return points.ToArray();
        }

        /// <summary>패널 안에 설명 최대 줄 수와 효과 최대 줄 수가 여백과 함께 들어가는지(남는 높이). 카드 문구 규칙과 배치를 검사에 쓴다.</summary>
        public float PanelSlack => (panelTop - (faceBottom + .18f)) - (panelPadding * 2 + descriptionPitch * CardFaceCatalog.DescriptionMaxLines
            + descriptionGap + effectPitch * CardFaceCatalog.EffectMaxLines);

        /// <summary>프리팹을 만들거나 Sandbox처럼 저장된 부품이 없을 때 부품을 만든다. 이미 있으면 다시 배치만 한다.</summary>
        public void Build(ShapeLibrary shapes, FrontendTheme theme)
        {
            if (Built) { Layout(); return; }
            var t = transform;
            rim = Convex(t, "Rim", shapes, RimOrder);
            body = Convex(t, "Body", shapes, BodyOrder);
            bodyGlow = Convex(t, "Body_glow", shapes, GlowOrder);
            face = Convex(t, "Face", shapes, FaceOrder);
            faceGlow = Convex(t, "Face_glow", shapes, FaceGlowOrder);
            iconFill = Convex(t, "Icon_fill", shapes, FillOrder);
            nameBand = Convex(t, "Name_band", shapes, PartOrder);
            panel = Convex(t, "Text_panel", shapes, PartOrder);
            var pattern = Group(t, "Icon_stripes");
            for (int i = 0; i < stripes.Length; i++)
                stripes[i] = ShapeLibrary.Create(pattern, "Stripe_" + i, shapes.Square, SortingLayers.Terrain, StripeOrder, style.stripe);
            foreach (var glow in new[] { bodyGlow, faceGlow, iconFill }) glow.maskInteraction = SpriteMaskInteraction.VisibleInsideMask;
            foreach (var stripe in stripes) stripe.maskInteraction = SpriteMaskInteraction.VisibleInsideMask;
            var maskObject = new GameObject("Light_mask", typeof(SpriteMask));
            maskObject.transform.SetParent(t, false);
            lightMask = maskObject.GetComponent<SpriteMask>();
            lightMask.sprite = shapes.Square;
            var icon = Group(t, "Icon");
            for (int i = 0; i < iconParts.Length; i++)
                iconParts[i] = ShapeLibrary.Create(icon, "Icon_part_" + i, shapes.Square, SortingLayers.Terrain, IconOrder, style.icon);
            iconSprite = ShapeLibrary.Create(icon, "Icon_sprite", null, SortingLayers.Terrain, IconOrder, PaletteAsset.Neutral);

            var canvasObject = new GameObject("Face_text", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasObject.transform.SetParent(t, false);
            canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingLayerName = SortingLayers.Terrain;
            canvas.sortingOrder = TextOrder;
            canvasObject.GetComponent<CanvasScaler>().dynamicPixelsPerUnit = 3;
            var hitImage = UiImage(canvas.transform, "Click_area");
            hitImage.color = PaletteAsset.MonolithDefaults.HitArea;
            hitImage.raycastTarget = true;
            hit = hitImage.gameObject.AddComponent<Button>();
            hit.transition = Selectable.Transition.None;
            hit.targetGraphic = hitImage;
            hitImage.gameObject.AddComponent<FrontendHover>();
            title = UiText(canvas.transform, "Name", theme.titleFont, 78, TextAnchor.MiddleCenter, style.nameText);
            description = UiText(canvas.transform, "Description", theme.textFont, 40, TextAnchor.UpperCenter, style.text);
            for (int i = 0; i < effects.Length; i++)
                effects[i] = UiText(canvas.transform, "Effect_line_" + i, theme.boldFont, 40, TextAnchor.MiddleCenter, style.text);
            countSlot = UiText(canvas.transform, "Count_slot", theme.boldFont, 34, TextAnchor.MiddleRight, style.text);
            countSlot.text = "";
            Layout();
            Listen();
        }

        public FrontendHover Hover => hit != null ? hit.GetComponent<FrontendHover>() : null;

        /// <summary>윤곽·카드 면·글자 영역을 값에 맞춰 다시 만든다. 실행 때도 다시 부르므로 편집기에서는 미리보기용이다.</summary>
        [ContextMenu("윤곽 값으로 다시 배치")]
        public void Layout()
        {
            if (!Built) return;
            outline = null;
            var shape = CurrentOutline;
            float h = Height, w = Width, faceTop = FaceTop;
            ApplyPolygon(rim, ClipY(Offset(shape, rimWidth), 0, h + rimWidth * 2));
            ApplyPolygon(body, shape);
            ApplyPolygon(bodyGlow, shape);
            var faceShape = Corners(ClipY(Offset(shape, -faceInset), faceBottom, faceTop), faceChamfer, true, true);
            ApplyPolygon(face, faceShape);
            ApplyPolygon(faceGlow, faceShape);
            var inner = Offset(shape, -(faceInset + .16f));
            var fillShape = Corners(ClipY(inner, IconBottom, faceTop - .16f), faceChamfer * .7f, false, true);
            ApplyPolygon(iconFill, fillShape);
            fillArea = fillShape;
            ApplyPolygon(nameBand, ClipY(Offset(shape, -rimWidth * .5f), BandBottom, BandTop));
            ApplyPolygon(panel, Corners(ClipY(inner, faceBottom + .18f, panelTop), faceChamfer * .6f, true, false));
            bandBaseScale = nameBand.transform.localScale.y;
            foreach (var stripe in stripes) if (stripe != null) stripe.enabled = false;

            var root = (RectTransform)canvas.transform;
            root.localScale = Vector3.one / CanvasUnitsPerWorld;
            root.localPosition = Vector3.zero;
            root.localRotation = Quaternion.identity;
            root.pivot = new Vector2(.5f, 0);
            root.sizeDelta = new Vector2(w + rimWidth * 2, h + rimWidth) * CanvasUnitsPerWorld;
            // 호버·클릭은 카드 면이 아니라 비석 전체(윗부분 포함)에서 받는다.
            Area(hit.GetComponent<RectTransform>(), 0, h + rimWidth, w + rimWidth * 2);
            Area(title.rectTransform, BandBottom, BandTop, Inner(BandTop) * 2 - .2f);
            float textWidth = Inner(panelTop) * 2 - .55f;
            float descriptionTop = panelTop - panelPadding;
            Area(description.rectTransform, descriptionTop - descriptionPitch * CardFaceCatalog.DescriptionMaxLines, descriptionTop, textWidth);
            float effectTop = descriptionTop - descriptionPitch * CardFaceCatalog.DescriptionMaxLines - descriptionGap;
            for (int i = 0; i < effects.Length; i++)
                Area(effects[i].rectTransform, effectTop - effectPitch * (i + 1), effectTop - effectPitch * i, textWidth);
            Area(countSlot.rectTransform, faceTop - .8f, faceTop - .2f, Inner(faceTop) * 2 - .7f);
            if (PanelSlack < 0)
                Debug.LogWarning($"[Knockbox] {name}: 텍스트 패널이 설명 {CardFaceCatalog.DescriptionMaxLines}줄·효과 {CardFaceCatalog.EffectMaxLines}줄보다 낮습니다.");
        }

        /// <summary>카드 면 안쪽(가장자리에서 faceInset) 높이 y에서 가운데(0)를 기준으로 쓸 수 있는 반폭.</summary>
        float Inner(float y) => HalfWidthAt(Offset(CurrentOutline, -faceInset), y);

        static Rect Bounds(Vector2[] poly)
        {
            Vector2 min = poly[0], max = poly[0];
            foreach (var p in poly) { min = Vector2.Min(min, p); max = Vector2.Max(max, p); }
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        /// <summary>반시계 볼록 다각형의 변을 d만큼 바깥(음수면 안쪽)으로 옮긴다. 옆변 기울기는 그대로다.</summary>
        public static Vector2[] Offset(Vector2[] poly, float d)
        {
            int n = poly.Length;
            var result = new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                var a0 = poly[(i + n - 1) % n]; var a1 = poly[i]; var b1 = poly[(i + 1) % n];
                var e0 = (a1 - a0).normalized; var e1 = (b1 - a1).normalized;
                var n0 = new Vector2(e0.y, -e0.x); var n1 = new Vector2(e1.y, -e1.x);
                // 두 변을 d만큼 옮긴 직선의 교점.
                var p0 = a0 + n0 * d; var p1 = a1 + n1 * d;
                float cross = e0.x * e1.y - e0.y * e1.x;
                if (Mathf.Abs(cross) < 1e-6f) { result[i] = a1 + n1 * d; continue; }
                float t = ((p1.x - p0.x) * e1.y - (p1.y - p0.y) * e1.x) / cross;
                result[i] = p0 + e0 * t;
            }
            return Clean(result);
        }

        /// <summary>볼록 다각형에서 bottom~top 높이만 남긴다.</summary>
        public static Vector2[] ClipY(Vector2[] poly, float bottom, float top) =>
            Clip(Clip(poly, Vector2.up, bottom), Vector2.down, -top);

        /// <summary>법선 normal 쪽(dot(normal, p) ≥ offset)만 남긴다.</summary>
        static Vector2[] Clip(Vector2[] poly, Vector2 normal, float offset)
        {
            var result = new System.Collections.Generic.List<Vector2>(poly.Length + 2);
            for (int i = 0; i < poly.Length; i++)
            {
                var p = poly[i]; var q = poly[(i + 1) % poly.Length];
                float dp = Vector2.Dot(normal, p) - offset, dq = Vector2.Dot(normal, q) - offset;
                if (dp >= 0) result.Add(p);
                if ((dp >= 0) != (dq >= 0)) result.Add(p + (q - p) * (dp / (dp - dq)));
            }
            return Clean(result.ToArray());
        }

        /// <summary>아래(또는 위) 끝의 거의 직각인 모서리를 cut만큼 깎는다.</summary>
        static Vector2[] Corners(Vector2[] poly, float cut, bool bottom, bool top)
        {
            if (cut <= .0001f || poly.Length < 3) return poly;
            var box = Bounds(poly);
            var planes = new System.Collections.Generic.List<(Vector2 n, float o)>();
            for (int i = 0; i < poly.Length; i++)
            {
                var v = poly[i];
                bool atBottom = bottom && Mathf.Abs(v.y - box.yMin) < 1e-3f, atTop = top && Mathf.Abs(v.y - box.yMax) < 1e-3f;
                if (!atBottom && !atTop) continue;
                var a = (poly[(i + poly.Length - 1) % poly.Length] - v); var b = (poly[(i + 1) % poly.Length] - v);
                if (Vector2.Angle(a, b) > 110f) continue;
                float c = Mathf.Min(cut, a.magnitude * .45f, b.magnitude * .45f);
                var p = v + a.normalized * c; var q = v + b.normalized * c;
                var n = new Vector2(-(q - p).y, (q - p).x).normalized;
                if (Vector2.Dot(n, v - p) > 0) n = -n;
                planes.Add((n, Vector2.Dot(n, p)));
            }
            foreach (var plane in planes) poly = Clip(poly, plane.n, plane.o);
            return poly;
        }

        /// <summary>높이 y에서 가운데(0) 기준으로 양쪽 모두 들어가는 반폭.</summary>
        static float HalfWidthAt(Vector2[] poly, float y)
        {
            float left = float.MinValue, right = float.MaxValue;
            bool hit = false;
            for (int i = 0; i < poly.Length; i++)
            {
                var p = poly[i]; var q = poly[(i + 1) % poly.Length];
                if ((p.y - y) * (q.y - y) > 0 || Mathf.Abs(q.y - p.y) < 1e-6f) continue;
                float x = p.x + (q.x - p.x) * ((y - p.y) / (q.y - p.y));
                hit = true;
                if (x < 0) left = Mathf.Max(left, x); else right = Mathf.Min(right, x);
            }
            if (!hit) return 0;
            if (left == float.MinValue) left = -right;
            if (right == float.MaxValue) right = -left;
            return Mathf.Max(0, Mathf.Min(-left, right));
        }

        /// <summary>겹친 점과 한 직선 위의 점을 지운다.</summary>
        static Vector2[] Clean(Vector2[] poly)
        {
            var list = new System.Collections.Generic.List<Vector2>(poly);
            bool changed = true;
            while (changed && list.Count > 3)
            {
                changed = false;
                for (int i = 0; i < list.Count && list.Count > 3; i++)
                {
                    var a = list[(i + list.Count - 1) % list.Count]; var v = list[i]; var b = list[(i + 1) % list.Count];
                    if ((v - a).sqrMagnitude < 1e-8f || Mathf.Abs((v.x - a.x) * (b.y - a.y) - (v.y - a.y) * (b.x - a.x)) < 1e-6f)
                    { list.RemoveAt(i); changed = true; break; }
                }
            }
            return list.ToArray();
        }


        /// <summary>
        /// 발동 방식 무늬를 아이콘 배경(그림 영역) 안에만 그린다. 시간 time(초)으로 움직이며 조각은 영역 다각형에 잘라 붙인다.
        /// 상시 적용: 45° 사선 줄무늬가 한 방향으로 흐름. 조건 유지: 위를 향한 갈매기(∧) 줄이 위로 흐름(2026-12-05 점 격자에서 교체).
        /// 순간 발동: 아이콘 중심에서 동심 마름모 고리가 퍼지며 옅어짐. 발광 마스크 안에서만 보이므로 점등이 차오른 만큼 드러난다.
        /// </summary>
        /// <summary>CardPickStage가 정하는 비석 자리(0부터). 무늬 박자를 비석마다 조금씩 어긋나게 하는 데만 쓴다.</summary>
        public int RhythmSlot { get; set; }
        float surgeBase, surgeStart = float.NegativeInfinity, previousLit;
        float sparkleTime = -1;

        /// <summary>한 박자(초): 사선 한 칸이 흐르는 시간. 고리도 이 간격으로 나온다.</summary>
        float Beat => stripeSpacing > 0 ? stripeSpacing / StripeFlowSpeed : 1f;

        /// <summary>
        /// 실제 시간을 무늬 시간으로 바꾼다: 비석별 빠르기·시작 시점(3) → 1.2박자(약 3.6초)마다 슉 나아갔다 기어가는 꿈틀 흐름(1) → 호버 시작 힘주기(4).
        /// 한 바퀴의 실제 시간마다 무늬 시간도 정확히 그만큼 지나므로 평균 속도는 사선 기준 그대로다.
        /// </summary>
        public float PatternTime(float now)
        {
            int slot = ((RhythmSlot % RhythmSpeed.Length) + RhythmSpeed.Length) % RhythmSpeed.Length;
            float speed = RhythmSpeed[slot], t = now * speed + RhythmOffset[slot];
            float cycle = DashEverySeconds, rounds = Mathf.Floor(t / cycle), within = t / cycle - rounds;
            // 슉: 바퀴 첫머리에 지수 감속으로 거의 다 나아가는 몫(끝에서 정확히 1이 되게 나눈다). 기어감: 바퀴 내내 일정하게.
            float sharp = cycle / speed / DashSeconds;
            float dash = (1 - Mathf.Exp(-sharp * within)) / (1 - Mathf.Exp(-sharp));
            return DashSpacings * Beat * (rounds + (1 - DashShare) * within + DashShare * dash) + surgeBase + Surge(now);
        }

        float Surge(float now)
        {
            float since = now - surgeStart;
            return since >= 0 ? -SurgeBeats * Beat * Mathf.Exp(-since * SurgeRate) : 0;
        }

        void NoteHover(float lit, float now)
        {
            // 점등이 막 시작되는 순간(호버 시작) 한 번 힘을 준다. 직전 힘주기는 끝까지 간 셈으로 쌓아 무늬가 뒤로 튀지 않게 한다.
            if (lit > SurgeLitThreshold && previousLit <= SurgeLitThreshold)
            {
                surgeBase += Surge(now) + SurgeBeats * Beat;
                surgeStart = now;
            }
            previousLit = lit;
        }

        /// <summary>반짝임이 지금 있는 곳과 밝히는 정도(없으면 false). 비석 자리마다 다른 시점·방향이며 상태 없는 해시로 정한다.</summary>
        bool Sparkle(out Vector2 point)
        {
            point = default;
            if (sparkleTime < 0 || fillArea == null || fillArea.Length < 3) return false;
            float every = SparkleEvery + RhythmSlot * .7f, t = sparkleTime + RhythmSlot * 1.9f;
            int index = Mathf.FloorToInt(t / every);
            float since = t - index * every;
            if (since >= SparkleSeconds) return false;
            float angle = Hash(index * 3 + 1, RhythmSlot) * Mathf.PI * 2, side = (Hash(index * 3 + 2, RhythmSlot) - .5f);
            var box = Bounds(fillArea);
            var dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            float span = Mathf.Max(box.width, box.height) * .6f;
            var start = new Vector2(0, IconCenter) + new Vector2(-dir.y, dir.x) * side * box.width * .5f - dir * span;
            point = start + dir * (2 * span * Smooth(since / SparkleSeconds));
            return true;
        }

        static float Hash(int a, int b)
        {
            float v = Mathf.Sin(a * 12.9898f + b * 78.233f) * 43758.5453f;
            return v - Mathf.Floor(v);
        }

        void PlacePattern(float time, Color color)
        {
            patternUsed = 0;
            sparkleOn = Sparkle(out sparklePoint);
            var area = fillArea;
            if (area != null && area.Length >= 3 && color.a > 0)
            {
                if (activation == CardActivation.WhileCondition) PlaceChevrons(area, time, color);
                else if (activation == CardActivation.OnTrigger) PlaceRings(area, time, color);
                else PlaceStripes(area, time, color);
            }
            if (pattern.Count == 0)
                foreach (var stripe in stripes) if (stripe != null) pattern.Add(stripe);
            for (int i = patternUsed; i < pattern.Count; i++) pattern[i].enabled = false;
        }

        void PlaceStripes(Vector2[] area, float time, Color color)
        {
            if (stripeWidth <= 0) return;
            var dir = new Vector2(1, 1).normalized;
            var normal = new Vector2(-dir.y, dir.x);
            float lo = float.MaxValue, hi = float.MinValue;
            foreach (var p in area) { float d = Vector2.Dot(p, normal); lo = Mathf.Min(lo, d); hi = Mathf.Max(hi, d); }
            // 줄 간격 한 칸만큼 미끄러지면 처음 모양과 같아 끊김 없이 한 방향으로 흐른다.
            float shift = Mathf.Repeat(time * StripeFlowSpeed, stripeSpacing);
            float reach = RingReach(area);
            for (float d = lo - stripeSpacing + shift; d < hi; d += stripeSpacing)
            {
                if (!Clip(area, normal * d, dir, out var a, out var b) || (b - a).magnitude < .2f) continue;
                PlaceLine(a, b, stripeWidth, color, StripeAlpha, reach, true, true);
            }
        }

        /// <summary>
        /// 조건 유지: 위를 향한 갈매기(∧) 줄을 세로로 반복하고 꼭짓점 방향(위)으로 흘린다. 팔은 사선과 같은 굵기·투명도이고,
        /// 팔에 수직인 줄 간격과 흐르는 속도를 사선 무늬(<see cref="stripeSpacing"/>, <see cref="StripeFlowSpeed"/>)와 같게 둬 밀도와 박자를 맞춘다.
        /// </summary>
        void PlaceChevrons(Vector2[] area, float time, Color color)
        {
            if (stripeSpacing <= 0) return;
            var box = Bounds(area);
            float cos = 1f / Mathf.Sqrt(1 + ChevronSlope * ChevronSlope);
            float step = stripeSpacing / cos;
            float width = box.width * .5f + 1f, drop = width * ChevronSlope;
            float rise = Mathf.Repeat(time * StripeFlowSpeed / cos, step);
            float reach = RingReach(area);
            var sprite = ChevronSprite(width);
            float half = RingWidth * .5f / cos, height = drop + half * 2;
            var right = new Vector2(width, -drop).normalized;
            var left = new Vector2(-right.x, right.y);
            for (float y = box.yMin - step + rise; y < box.yMax + drop + step; y += step)
            {
                var apex = new Vector2(box.center.x, y);
                // 2026-12-06: 두 팔을 따로 그리면 꼭짓점에서 겹친 칸이 두 번 칠해지고 위쪽은 비어 상자 두 개가 겹친 것처럼 보였다.
                // 이제 꼭짓점을 맞붙여 자른 갈매기 한 줄을 한 조각으로 그리고, 바깥 끝은 그림 영역 마스크가 테두리에 맞춰 자른다.
                if (!ArmInside(area, apex, right, width / right.x, out var ra, out var rb)) continue;
                ArmInside(area, apex, left, width / right.x, out var la, out var lb);
                float shown = ChevronAlpha * EdgeFade((ra + rb) * .5f, reach);
                if (shown > .01f)
                {
                    var part = NextPart();
                    part.sprite = sprite;
                    part.transform.localPosition = apex + new Vector2(0, -drop * .5f);
                    part.transform.localRotation = Quaternion.identity;
                    ShapeLibrary.SetSize(part, width * 2, height);
                    part.color = Fade(color, Mathf.Min(1, shown));
                }
                Glint(ra, rb, RingWidth, color, shown);
                Glint(la, lb, RingWidth, color, shown);
            }
        }

        /// <summary>꼭짓점에서 dir 방향 팔(길이 length)이 그림 영역 안에 있는 구간.</summary>
        static bool ArmInside(Vector2[] area, Vector2 apex, Vector2 dir, float length, out Vector2 a, out Vector2 b)
        {
            a = b = apex;
            if (!Clip(area, apex, dir, out var p, out var q)) return false;
            float t0 = Mathf.Max(0, Vector2.Dot(p - apex, dir)), t1 = Mathf.Min(length, Vector2.Dot(q - apex, dir));
            if (t1 - t0 < .05f) return false;
            a = apex + dir * t0; b = apex + dir * t1;
            return true;
        }

        /// <summary>
        /// 갈매기 한 줄(∧): 띠 중심선이 꼭짓점(0,0)에서 만나 좌우로 width만큼, 기울기 ChevronSlope로 내려간다. 위·아래 모서리는 세로선에서 맞붙어(마이터)
        /// 겹치거나 비는 곳이 없다. 꼭짓점 정규화 상자(-0.5~0.5)에 넣고 조각의 크기(가로 2·width, 세로 내려간 높이+띠 세로 두께)로 늘인다.
        /// </summary>
        Sprite ChevronSprite(float width)
        {
            if (chevronSprite != null && Mathf.Approximately(chevronSpriteWidth, width)) return chevronSprite;
            if (chevronSprite != null) { if (Application.isPlaying) Destroy(chevronSprite); else DestroyImmediate(chevronSprite); }
            float cos = 1f / Mathf.Sqrt(1 + ChevronSlope * ChevronSlope), half = RingWidth * .5f / cos;
            float drop = width * ChevronSlope, height = drop + half * 2;
            Vector2 N(float x, float y) => new Vector2(x / (width * 2), (y + drop * .5f) / height);
            var points = new[]
            {
                N(0, half), N(width, -drop + half), N(width, -drop - half), N(0, -half), N(-width, -drop - half), N(-width, -drop + half),
            };
            chevronSprite = MeshSprite(Texture2D.whiteTexture, points, null, new ushort[] { 0, 1, 2, 0, 2, 3, 0, 3, 4, 0, 4, 5 }, "Chevron_band");
            chevronSpriteWidth = width;
            return chevronSprite;
        }

        /// <summary>
        /// 정규화 꼭짓점(-0.5~0.5)으로 메시 스프라이트를 만든다. ConvexTerrainSprite와 같이 Unity 6000.3 에디트 모드에서 OverrideGeometry가 거부되므로
        /// 정점 채널을 직접 채운다. 표시 전용이며 저장하지 않는다.
        /// </summary>
        static Sprite MeshSprite(Texture2D texture, Vector2[] points, Vector2[] uvs, ushort[] indices, string name)
        {
            var sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), Vector2.one * .5f, texture.width, 0, SpriteMeshType.FullRect);
            sprite.name = name;
            sprite.hideFlags = HideFlags.HideAndDontSave;
            sprite.SetVertexCount(points.Length);
            var positions = new NativeArray<Vector3>(points.Length, Allocator.Temp);
            var uv = new NativeArray<Vector2>(points.Length, Allocator.Temp);
            var triangles = new NativeArray<ushort>(indices, Allocator.Temp);
            try
            {
                for (int i = 0; i < points.Length; i++) { positions[i] = points[i]; uv[i] = uvs != null ? uvs[i] : Vector2.one * .5f; }
                sprite.SetVertexAttribute(VertexAttribute.Position, positions);
                sprite.SetVertexAttribute(VertexAttribute.TexCoord0, uv);
                sprite.SetIndices(triangles);
            }
            finally { positions.Dispose(); uv.Dispose(); triangles.Dispose(); }
            return sprite;
        }

        static Texture2D shadeTexture;

        /// <summary>그늘 그러데이션: 가로(u) 0이 바깥 변(진함), 1이 안쪽(투명). 끝으로 갈수록 빠르게 진해지는 곡선.</summary>
        static Texture2D ShadeTexture()
        {
            if (shadeTexture != null) return shadeTexture;
            const int size = 32;
            shadeTexture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "Monolith_fill_shade", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave,
            };
            var pixels = new Color[size * size];
            for (int x = 0; x < size; x++)
            {
                float u = x / (size - 1f);
                var shade = Fade(PaletteAsset.Neutral, (1 - u) * (1 - u));
                for (int y = 0; y < size; y++) pixels[y * size + x] = shade;
            }
            shadeTexture.SetPixels(pixels);
            shadeTexture.Apply();
            return shadeTexture;
        }

        void EnsureShade()
        {
            if (fillShade == null)
            {
                var existing = iconFill.transform.Find("Icon_shade");
                fillShade = existing != null ? existing.GetComponent<SpriteRenderer>() : null;
                if (fillShade == null)
                {
                    fillShade = ShapeLibrary.Create(iconFill.transform, "Icon_shade", null, SortingLayers.Terrain, PartOrder, PaletteAsset.Transparent);
                    fillShade.transform.localPosition = Vector3.zero;
                }
                fillShade.maskInteraction = SpriteMaskInteraction.VisibleInsideMask;
            }
            if (shadeFor == fillArea && fillShade.sprite != null) return;
            shadeFor = fillArea;
            if (fillArea == null || fillArea.Length < 3) { fillShade.sprite = null; return; }
            // 그림 영역 조각과 같은 정규화 좌표(경계 상자 기준)에서 바깥 다각형과 가운데 쪽으로 줄인 다각형 사이를 띠로 잇는다.
            var box = Bounds(fillArea);
            int n = fillArea.Length;
            var points = new Vector2[n * 2];
            var uvs = new Vector2[n * 2];
            var indices = new ushort[n * 6];
            for (int i = 0; i < n; i++)
            {
                var p = new Vector2((fillArea[i].x - box.center.x) / box.width, (fillArea[i].y - box.center.y) / box.height);
                points[i] = p; uvs[i] = new Vector2(0, .5f);
                points[i + n] = p * ShadeInner; uvs[i + n] = new Vector2(1, .5f);
                int j = (i + 1) % n;
                indices[i * 6] = (ushort)i; indices[i * 6 + 1] = (ushort)j; indices[i * 6 + 2] = (ushort)(j + n);
                indices[i * 6 + 3] = (ushort)i; indices[i * 6 + 4] = (ushort)(j + n); indices[i * 6 + 5] = (ushort)(i + n);
            }
            if (fillShade.sprite != null && fillShade.sprite.name == "Fill_shade")
            { if (Application.isPlaying) Destroy(fillShade.sprite); else DestroyImmediate(fillShade.sprite); }
            fillShade.sprite = MeshSprite(ShadeTexture(), points, uvs, indices, "Fill_shade");
            fillShade.transform.localScale = Vector3.one;
        }

        /// <summary>
        /// 순간 발동 고리 하나가 중심에서 그림 영역 끝까지 퍼지는 시간(초). 2026-12-05 사용자 요청으로 고리의 45° 변이
        /// 변에 수직으로 사선 무늬와 같은 속도(<see cref="StripeFlowSpeed"/>)로 나아가게 한다(예전 1.6초는 약 5.5배 빨랐다).
        /// 마름모 반지름(가로+세로 거리)이 r만큼 커지면 변은 r/√2 움직인다.
        /// </summary>
        public float RingPeriod => RingReach(fillArea) / (StripeFlowSpeed * Mathf.Sqrt(2f));

        float RingReach(Vector2[] area)
        {
            var center = new Vector2(0, IconCenter);
            float reach = 0;
            if (area != null) foreach (var p in area) reach = Mathf.Max(reach, Mathf.Abs(p.x - center.x) + Mathf.Abs(p.y - center.y));
            return reach;
        }

        /// <summary>
        /// 사선·갈매기 조각이 아이콘 중심에서 멀수록 옅어지는 정도(2026-12-05 사용자 요청: 끝으로 갈수록 옅어지는 고리와 맞춘다).
        /// 고리와 같은 거리(가로+세로)와 같은 곡선(1 - Smooth(거리/끝까지 거리))을 띠 하나의 가운데에 적용한다(띠 하나는 한 색).
        /// </summary>
        float EdgeFade(Vector2 point, float reach)
        {
            if (reach <= 0) return 1;
            float distance = Mathf.Abs(point.x) + Mathf.Abs(point.y - IconCenter);
            return 1 - Smooth(Mathf.Clamp01(distance / reach));
        }

        void PlaceRings(Vector2[] area, float time, Color color)
        {
            var center = new Vector2(0, IconCenter);
            float reach = RingReach(area);
            if (reach <= 0) return;
            float period = reach / (StripeFlowSpeed * Mathf.Sqrt(2f));
            for (int k = 0; k < RingCount; k++)
            {
                float age = Mathf.Repeat(time / period + k / (float)RingCount, 1f);
                float r = age * reach;
                if (r < .05f) continue;
                // 나오며 드러나고 퍼지며 옅어진다.
                float alpha = Smooth(Mathf.Clamp01(age / .15f)) * (1 - Smooth(age));
                var top = center + new Vector2(0, r);
                var right = center + new Vector2(r, 0);
                var bottom = center - new Vector2(0, r);
                var left = center - new Vector2(r, 0);
                RingCornerSide(area, top, right, color, alpha);
                RingCornerSide(area, right, bottom, color, alpha);
                RingCornerSide(area, bottom, left, color, alpha);
                RingCornerSide(area, left, top, color, alpha);
            }
        }

        /// <summary>
        /// 고리의 한 변. 네 변을 바람개비처럼 모두 진행 방향 뒤로 굵기의 반만큼 밀어 놓아, 90° 모서리에서 띠끼리 겹치거나 비지 않고 각진 모서리가 된다
        /// (겹치면 그 칸만 두 번 칠해져 상자처럼 보였다, 2026-12-06).
        /// </summary>
        void RingCornerSide(Vector2[] area, Vector2 from, Vector2 to, Color color, float alpha)
        {
            var back = (to - from).normalized * (RingWidth * .5f);
            RingSide(area, from - back, to - back, color, alpha);
        }

        void RingSide(Vector2[] area, Vector2 from, Vector2 to, Color color, float alpha, float fadeReach = 0)
        {
            var dir = to - from;
            float length = dir.magnitude;
            if (length < 1e-4f || alpha <= .01f) return;
            dir /= length;
            if (!Clip(area, from, dir, out var a, out var b)) return;
            // 직선을 다각형으로 자른 구간과 변(0~length)의 겹침. 다각형에서 잘린 끝만 테두리 밑으로 넘겨 그린다(꼭짓점·모서리 끝은 그대로).
            float t0 = Mathf.Max(0, Vector2.Dot(a - from, dir)), t1 = Mathf.Min(length, Vector2.Dot(b - from, dir));
            if (t1 - t0 < .05f) return;
            PlaceLine(from + dir * t0, from + dir * t1, RingWidth, color, alpha, fadeReach, t0 > 1e-4f, t1 < length - 1e-4f);
        }

        bool sparkleOn;
        Vector2 sparklePoint;

        /// <summary>
        /// 띠 하나를 한 조각으로 놓는다(2026-12-06: 짧은 조각으로 나누던 것은 조각마다 진하기가 달라 상자처럼 보여 한 띠로 바꿨다).
        /// fadeReach가 있으면 띠 가운데가 중심에서 먼 만큼 옅다. 그림 영역 가장자리에서 잘린 끝(extendA·extendB)은 굵기만큼 더 늘여
        /// 그림 영역 모양 마스크(<see cref="fillMask"/>)가 테두리 선에 딱 맞춰 자르게 한다(띠가 테두리 밑으로 들어가는 느낌).
        /// 반짝임이 가까우면 그 자리에 짧은 밝은 띠를 하나 더 얹는다.
        /// </summary>
        void PlaceLine(Vector2 a, Vector2 b, float width, Color color, float alpha, float fadeReach, bool extendA, bool extendB)
        {
            var delta = b - a;
            float length = delta.magnitude;
            if (length < 1e-4f) return;
            var dir = delta / length;
            float shown = fadeReach > 0 ? alpha * EdgeFade((a + b) * .5f, fadeReach) : alpha;
            if (extendA) a -= dir * width;
            if (extendB) b += dir * width;
            length = (b - a).magnitude;
            var rotation = Quaternion.Euler(0, 0, Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg);
            if (shown > .01f) PlaceBand((a + b) * .5f, rotation, length, width, Fade(color, Mathf.Min(1, shown)));
            Glint(a, b, width, color, shown);
        }

        /// <summary>반짝임: 띠(a~b) 위에서 반짝임 점과 가장 가까운 곳에 짧은 띠를 얹는다(같은 색끼리라 겹쳐도 그 자리만 밝아진다).</summary>
        void Glint(Vector2 a, Vector2 b, float width, Color color, float shown)
        {
            if (!sparkleOn) return;
            var delta = b - a;
            float length = delta.magnitude;
            if (length < 1e-4f) return;
            var dir = delta / length;
            var rotation = Quaternion.Euler(0, 0, Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg);
            float along = Mathf.Clamp(Vector2.Dot(sparklePoint - a, dir), 0, length);
            float near = (a + dir * along - sparklePoint).magnitude / SparkleRadius;
            float glint = Mathf.Max(shown, .35f) * SparkleBoost * Mathf.Exp(-near * near);
            if (glint <= .01f) return;
            float glintLength = Mathf.Min(SparkleLength, length);
            along = Mathf.Clamp(along, glintLength * .5f, length - glintLength * .5f);
            PlaceBand(a + dir * along, rotation, glintLength, width, Fade(color, Mathf.Min(1, glint)));
        }

        void PlaceBand(Vector2 middle, Quaternion rotation, float length, float width, Color color)
        {
            var part = NextPart();
            part.sprite = bandSprite;
            part.transform.localPosition = middle;
            part.transform.localRotation = rotation;
            ShapeLibrary.SetSize(part, length, width);
            part.color = color;
        }

        void EnsureFillMask()
        {
            if (fillMask == null)
            {
                var existing = iconFill.transform.Find("Fill_mask");
                fillMask = existing != null ? existing.GetComponent<SpriteMask>() : null;
                if (fillMask == null)
                {
                    var maskObject = new GameObject("Fill_mask", typeof(SpriteMask));
                    maskObject.transform.SetParent(iconFill.transform, false);
                    fillMask = maskObject.GetComponent<SpriteMask>();
                }
                int layer = SortingLayer.NameToID(SortingLayers.Terrain);
                // 범위는 뒤(제외)~앞(포함): 무늬(StripeOrder)만.
                fillMask.isCustomRangeActive = true;
                fillMask.backSortingLayerID = fillMask.frontSortingLayerID = layer;
                // 앞을 먼저 정한다: 뒤가 앞보다 크면 Unity가 뒤를 앞에 맞춰 줄인다.
                fillMask.frontSortingOrder = StripeOrder;
                fillMask.backSortingOrder = StripeOrder - 1;
                // 발광 마스크는 무늬보다 아래 순서(몸체·면 발광, 그림 영역 색)만.
                lightMask.isCustomRangeActive = true;
                lightMask.backSortingLayerID = lightMask.frontSortingLayerID = layer;
                lightMask.frontSortingOrder = StripeOrder - 1;
                lightMask.backSortingOrder = RimOrder - 1;
            }
        }

        SpriteRenderer NextPart()
        {
            if (pattern.Count == 0)
                foreach (var stripe in stripes) if (stripe != null) pattern.Add(stripe);
            if (bandSprite == null && pattern.Count > 0 && pattern[0].sprite != chevronSprite) bandSprite = pattern[0].sprite;
            if (patternUsed >= pattern.Count)
            {
                var first = stripes.Length > 0 ? stripes[0] : null;
                var parent = first != null ? first.transform.parent : transform;
                var made = ShapeLibrary.Create(parent, "Pattern_" + pattern.Count, bandSprite,
                    SortingLayers.Terrain, StripeOrder, PaletteAsset.MonolithDefaults.RarityCommonPattern);
                made.maskInteraction = SpriteMaskInteraction.VisibleInsideMask;
                pattern.Add(made);
            }
            var part = pattern[patternUsed++];
            part.enabled = true;
            // 프리팹의 예전 사선 칸 중 GameObject가 꺼진 채 저장된 것(Stripe_1)이 있어, 렌더러만 켜면 그 조각은 그려지지 않았다(2026-12-05).
            if (!part.gameObject.activeSelf) part.gameObject.SetActive(true);
            return part;
        }

        /// <summary>직선(점 origin, 방향 dir)을 반시계 볼록 다각형으로 자른다(Cyrus-Beck).</summary>
        static bool Clip(Vector2[] poly, Vector2 origin, Vector2 dir, out Vector2 a, out Vector2 b)
        {
            float t0 = -1000, t1 = 1000;
            for (int i = 0; i < poly.Length; i++)
            {
                var p = poly[i]; var e = poly[(i + 1) % poly.Length] - p;
                var inward = new Vector2(-e.y, e.x);
                float num = Vector2.Dot(inward, origin - p), den = Vector2.Dot(inward, dir);
                if (Mathf.Abs(den) < 1e-6f) { if (num < 0) { a = b = origin; return false; } continue; }
                float t = -num / den;
                if (den > 0) t0 = Mathf.Max(t0, t); else t1 = Mathf.Min(t1, t);
            }
            a = origin + dir * t0; b = origin + dir * t1;
            return t1 > t0;
        }

        /// <summary>
        /// 카드 데이터로 표면을 채운다. 줄 수·글자 수는 CardFaceCatalog 규칙이 보장하고, 폭을 넘는 줄은 줄여서 넘치지 않게 한다.
        /// upgrade(고르는 선수가 이미 가진 카드, 2026-12-08)면 이름 뒤에 " Ⅱ"를 붙이고 효과 줄 대신 2장 강화 줄을 보여 준다.
        /// </summary>
        public void Bind(in CardFace card, ShapeLibrary shapes, AugmentRarity cardRarity = AugmentRarity.Common, bool upgrade = false)
        {
            rarity = cardRarity;
            activation = card.activation;
            title.text = Knockbox.Game.UI.Localization.T(card.title) + (upgrade ? CardFaceCatalog.UpgradeSuffix : "");
            description.text = card.description ?? "";
            var lines = CardFaceCatalog.ShownEffects(card, upgrade);
            int count = lines?.Length ?? 0;
            for (int i = 0; i < effects.Length; i++)
            {
                bool used = i < count;
                effects[i].gameObject.SetActive(used);
                if (!used) continue;
                effects[i].text = lines[i].text;
                effectBase[i] = LineColor(lines[i].polarity);
                effects[i].color = effectBase[i];
                FitWidth(effects[i]);
            }
            FitWidth(title);
            FitWidth(description);
            bool animated = card.iconAnimation != null;
            bool art = !animated && card.iconSprite != null;
            iconSprite.enabled = art;
            float iconSize = Mathf.Min(FaceTop - .4f - IconBottom, Inner(FaceTop) * 2) - .6f;
            ShowIconAnimation(animated ? card.iconAnimation : null, iconSize);
            if (art)
            {
                iconSprite.sprite = card.iconSprite;
                iconSprite.transform.localPosition = new Vector3(0, IconCenter, 0);
                ShapeLibrary.SetSize(iconSprite, iconSize, iconSize);
            }
            DrawIcon(art || animated ? (CardIconShape?)null : card.icon, shapes, iconSize / 3f);
            Present(0, 0, false);
        }

        /// <summary>
        /// 움직이는 아이콘을 아이콘 칸에 둔다(source가 없으면 지운다). 같은 프리팹이면 다시 만들지 않는다.
        /// 크기는 아트 캔버스(<see cref="IconArtFrame"/>)와 움직이는 범위 중 큰 쪽을 아이콘 칸(size)에 맞추고, 움직이는 범위의 가운데를 아이콘 중심에 둔다.
        /// </summary>
        void ShowIconAnimation(GameObject source, float size)
        {
            if (iconRigSource != source || (source != null && iconRig == null))
            {
                if (iconRig != null) { if (Application.isPlaying) Destroy(iconRig); else DestroyImmediate(iconRig); }
                iconRig = null;
                iconRigParts = Array.Empty<SpriteRenderer>();
                iconRigAnimator = null;
                iconRigSource = source;
                if (source == null) return;
                iconRig = Instantiate(source, iconSprite.transform.parent, false);
                iconRig.name = "Icon_animation";
                foreach (var t in iconRig.GetComponentsInChildren<Transform>(true)) t.gameObject.hideFlags = HideFlags.DontSave;
                iconRigParts = iconRig.GetComponentsInChildren<SpriteRenderer>(true);
                var material = FlatTintMaterial;
                foreach (var part in iconRigParts)
                {
                    if (material != null) part.sharedMaterial = material;
                    part.sortingLayerName = SortingLayers.Terrain;
                    part.sortingOrder = IconOrder;
                    part.maskInteraction = SpriteMaskInteraction.None;
                    part.color = style.icon;
                }
                iconRigAnimator = iconRig.GetComponent<Animator>();
                if (iconRigAnimator != null)
                {
                    iconRigAnimator.updateMode = AnimatorUpdateMode.UnscaledTime;
                    iconRigAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                }
                iconRigPlaying = true;
                PlayIconAnimation(false);
            }
            if (iconRig == null) return;
            iconRig.transform.localRotation = Quaternion.identity;
            var frame = IconRigFrame(source, iconRig, iconRigAnimator);
            float scale = size / Mathf.Max(IconArtFrame, Mathf.Max(frame.width, frame.height));
            iconRig.transform.localScale = new Vector3(scale, scale, 1);
            iconRig.transform.localPosition = new Vector3(-frame.center.x * scale, IconCenter - frame.center.y * scale, 0);
        }

        /// <summary>재생(play)하거나 첫 프레임 자세로 멈춘다. 켤 때마다 처음부터 재생한다.</summary>
        void PlayIconAnimation(bool play)
        {
            if (iconRigPlaying == play) return;
            iconRigPlaying = play;
            if (iconRigAnimator == null || iconRigAnimator.runtimeAnimatorController == null) return;
            iconRigAnimator.Rebind();
            iconRigAnimator.speed = 1;
            iconRigAnimator.Update(0);
            if (!play) iconRigAnimator.speed = 0;
        }

        /// <summary>
        /// 움직이는 아이콘의 움직이는 범위(프리팹 뿌리 기준 로컬 좌표). 클립을 처음부터 끝까지 표본으로 돌려 조각 스프라이트 경계를 합친다.
        /// 프리팹마다 한 번만 재고 첫 프레임으로 되돌린다.
        /// </summary>
        static Rect IconRigFrame(GameObject source, GameObject rig, Animator animator)
        {
            if (iconRigFrames.TryGetValue(source, out var cached)) return cached;
            var root = rig.transform;
            var savedPosition = root.localPosition; var savedRotation = root.localRotation; var savedScale = root.localScale;
            root.localPosition = Vector3.zero; root.localRotation = Quaternion.identity; root.localScale = Vector3.one;
            float xMin = float.MaxValue, yMin = float.MaxValue, xMax = float.MinValue, yMax = float.MinValue;
            void Measure()
            {
                foreach (var part in rig.GetComponentsInChildren<SpriteRenderer>(true))
                {
                    if (part.sprite == null) continue;
                    var b = part.sprite.bounds;
                    for (int c = 0; c < 4; c++)
                    {
                        var corner = new Vector3((c & 1) == 0 ? b.min.x : b.max.x, (c & 2) == 0 ? b.min.y : b.max.y, 0);
                        var p = root.InverseTransformPoint(part.transform.TransformPoint(corner));
                        xMin = Mathf.Min(xMin, p.x); xMax = Mathf.Max(xMax, p.x); yMin = Mathf.Min(yMin, p.y); yMax = Mathf.Max(yMax, p.y);
                    }
                }
            }
            Measure();
            var clips = animator != null && animator.runtimeAnimatorController != null ? animator.runtimeAnimatorController.animationClips : null;
            if (clips != null && clips.Length > 0)
            {
                var clip = clips[0];
                for (float t = 0; t <= clip.length + .0001f; t += 1f / 30f) { clip.SampleAnimation(rig, t); Measure(); }
                clip.SampleAnimation(rig, 0);
            }
            root.localPosition = savedPosition; root.localRotation = savedRotation; root.localScale = savedScale;
            var frame = xMin <= xMax ? Rect.MinMaxRect(xMin, yMin, xMax, yMax) : new Rect(-IconArtFrame * .5f, -IconArtFrame * .5f, IconArtFrame, IconArtFrame);
            iconRigFrames[source] = frame;
            return frame;
        }

        /// <summary>모양만 쓰는 스프라이트 재질(Resources/Presentation/SpriteFlatTint). 없으면 null(원래 재질 그대로).</summary>
        static Material FlatTintMaterial
        {
            get
            {
                if (flatTintMaterial != null) return flatTintMaterial;
                var shader = Resources.Load<Shader>("Presentation/SpriteFlatTint");
                if (shader == null) return null;
                return flatTintMaterial = new Material(shader) { name = "Monolith_icon_flat_tint", hideFlags = HideFlags.HideAndDontSave };
            }
        }

        float IconCenter => (IconBottom + FaceTop - .16f) * .5f;

        /// <summary>
        /// 상태 표시. lit(0~1)은 점등 진행도로, 면과 몸체의 발광이 아래에서 위로 차오른다(줄어들 때는 위에서 아래로 빠진다).
        /// 발광이 지나간 자리부터 텍스트 → 이름 → 그림 순서로 켜지며, 그림 영역은 황금색으로 차고 이름은 노란 강조색이 된다. 텍스트 패널은 어두운 바탕을 유지한다.
        /// silhouette(0~1)은 다른 비석을 호버한 뒤 이 비석을 거의 검은 실루엣으로 만든다(글자는 흐리게 읽힌다). chosen이면 켜 둔다.
        /// </summary>
        public void Present(float lit, float silhouette, bool chosen)
        {
            if (chosen) { lit = 1; silhouette = 0; }
            if (!shownReady) SetLitHue(litHue);
            var style = shown;
            var box = Bounds(CurrentOutline);
            float litGlow = Out(Mathf.Clamp01(lit)) * (box.yMax + rimWidth), energyGlow = energy * (box.yMax + rimWidth);
            float glow = Mathf.Max(litGlow, energyGlow);
            // 진입 기운이 점등보다 높이 차 있으면 발광을 플레이어 색으로 칠한다(그림 영역·글자 점등은 점등 값만 따른다).
            bool energized = energyGlow > litGlow + .001f;
            lightMask.enabled = glow > .001f;
            bodyGlow.enabled = faceGlow.enabled = lightMask.enabled;
            // 2026-12-06 사용자 요청: 진입 기운이 차오를 때(등장)와 고른 비석이 플레이어 색으로 덮일 때(선택)는 그림 영역(바탕·그늘·무늬)을
            // 그리지 않아 카드 면 발광 한 면으로 보인다.
            iconFill.enabled = lightMask.enabled && !energized;
            EnsureFillMask();
            fillMask.enabled = lightMask.enabled;
            fillMask.sprite = iconFill.sprite;
            EnsureShade();
            fillShade.enabled = iconFill.enabled && fillShade.sprite != null;
            fillShade.color = Fade(PaletteAsset.Black, ShadeAlpha);
            var rarityColor = MonolithStyle.RarityColor(rarity);
            var accent = hasPlayerColor ? playerColor : style.rimLit;
            if (lightMask.enabled)
            {
                lightMask.transform.localPosition = new Vector3(box.center.x, glow * .5f, 0);
                lightMask.transform.localScale = new Vector3(box.width + rimWidth * 2 + .2f, glow, 1);
            }
            float Passed(float y, float span) => Smooth(Mathf.Clamp01((litGlow - y) / span));
            float textOn = Passed(faceBottom + 1f, 2f), nameOn = Passed(BandBottom, bandHeight), iconOn = Passed(IconCenter - 1f, 2f);
            // 실루엣 어두워짐과 원근 어두워짐을 합친다. 원근은 켜질수록 빠진다.
            float far = depth * (1 - Out(Mathf.Clamp01(lit)));
            float dim = 1 - (1 - silhouette * silhouetteDepth) * (1 - far);
            Color Dark(Color c) => Color.Lerp(c, style.silhouette, dim);
            body.color = Dark(style.body);
            bodyGlow.color = style.bodyLit;
            face.color = Dark(style.face);
            faceGlow.color = style.faceLit;
            iconFill.color = rarityColor;
            var patternColor = MonolithStyle.RarityPatternColor(rarity);
            if (energized)
            {
                var energyBody = energyColor;
                energyBody.a = .92f;
                bodyGlow.color = energyBody;
                faceGlow.color = iconFill.color = Color.Lerp(energyColor, PaletteAsset.MonolithDefaults.EnergyHighlight, .28f);
                patternColor = PaletteAsset.Transparent;
            }
            // 무늬는 발광 마스크 안에서만 보이므로 발광이 없으면 그리지 않는다. 시간은 실제 시간이라 확정 연출 중에도 계속 움직인다.
            float now = Time.unscaledTime;
            NoteHover(lit, now);
            sparkleTime = energized ? -1 : now;
            // 무늬는 발광 마스크 대신 그림 영역 마스크 안에 있으므로, 발광이 그림 영역을 덮어 올라가는 만큼 함께 드러난다.
            var fill = fillArea != null && fillArea.Length >= 3 ? Bounds(fillArea) : new Rect(0, 0, 1, 1);
            patternColor.a *= Smooth(Mathf.Clamp01((glow - fill.yMin) / Mathf.Max(.01f, fill.height)));
            if (lightMask.enabled) PlacePattern(PatternTime(now), patternColor);
            else PlacePattern(0, PaletteAsset.Transparent);
            sparkleTime = -1;
            panel.color = Dark(style.panel);
            rim.color = Color.Lerp(Color.Lerp(style.rim, style.silhouetteRim, Mathf.Max(silhouette, far * .8f)), accent, Out(lit) * .85f);
            nameBand.color = Dark(style.nameBand);
            var s0 = nameBand.transform.localScale;
            nameBand.transform.localScale = new Vector3(s0.x, bandBaseScale * (1 + (bandHoverScale - 1) * nameOn), 1);
            for (int i = 0; i < iconParts.Length; i++)
            {
                if (!iconParts[i].enabled) continue;
                // 그림 조각은 꺼진 회색 → 실루엣(검정) → 켜지면 등급색 위의 진한 색이 된다.
                iconParts[i].color = Color.Lerp(Color.Lerp(style.icon, style.silhouette, Mathf.Max(silhouette, far * .7f)), PaletteAsset.MonolithDefaults.IconOnRarity, iconOn);
            }
            if (iconSprite.enabled)
                iconSprite.color = Color.Lerp(Color.Lerp(PaletteAsset.Neutral, style.silhouette, silhouette), PaletteAsset.Neutral, iconOn);
            // 움직이는 아이콘: 도형 아이콘과 같은 색. 비석이 켜져 있는 동안만 재생하고, 꺼지면 첫 프레임 자세로 멈춘다.
            if (iconRig != null)
            {
                var rigColor = Color.Lerp(Color.Lerp(style.icon, style.silhouette, Mathf.Max(silhouette, far * .7f)), PaletteAsset.MonolithDefaults.IconOnRarity, iconOn);
                foreach (var part in iconRigParts) if (part != null) part.color = rigColor;
                PlayIconAnimation(lit > .001f);
            }
            // 글자는 읽혀야 하므로 원근 보정을 절반만 준다.
            float textDim = Mathf.Max(silhouette, far * .5f);
            var dimText = Color.Lerp(style.dimText, style.silhouetteText, textDim);
            title.color = Color.Lerp(Color.Lerp(style.nameText, style.silhouetteText, textDim), hasPlayerColor ? playerColor : style.nameLit, nameOn);
            title.transform.localScale = Vector3.one * titleFit * (1 + (bandHoverScale - 1) * nameOn);
            description.color = Color.Lerp(dimText, style.text, textOn);
            for (int i = 0; i < effects.Length; i++)
                if (effects[i].gameObject.activeSelf)
                    effects[i].color = Color.Lerp(Color.Lerp(effectBase[i], style.silhouetteText, Mathf.Max(silhouette * .85f, far * .4f)), effectBase[i], textOn);
            // 진입 연출: 빈 비석에서 기운이 걷힌 자리부터 카드 내용이 드러난다(위에서 아래로).
            float iconShow = ContentVisible(IconBottom), bandShow = ContentVisible(BandBottom - .1f), panelShow = ContentVisible(faceBottom);
            for (int i = 0; i < iconParts.Length; i++) if (iconParts[i].enabled) iconParts[i].color = Fade(iconParts[i].color, iconShow);
            if (iconSprite.enabled) iconSprite.color = Fade(iconSprite.color, iconShow);
            foreach (var part in iconRigParts) if (part != null) part.color = Fade(part.color, iconShow);
            nameBand.color = Fade(nameBand.color, bandShow);
            title.color = Fade(title.color, bandShow);
            panel.color = Fade(panel.color, panelShow);
            description.color = Fade(description.color, panelShow);
            countSlot.color = Fade(countSlot.color, panelShow);
            for (int i = 0; i < effects.Length; i++) if (effects[i].gameObject.activeSelf) effects[i].color = Fade(effects[i].color, panelShow);
        }

        static Color Fade(Color c, float visible) { c.a *= visible; return c; }

        public void SetInteractable(bool value) => hit.interactable = value;

        public static Color LineColor(CardLinePolarity polarity) =>
            polarity == CardLinePolarity.Positive ? PaletteAsset.MonolithDefaults.Positive
            : polarity == CardLinePolarity.Negative ? PaletteAsset.MonolithDefaults.Negative
            : PaletteAsset.MonolithDefaults.NeutralText;

        void FitWidth(Text text)
        {
            float available = text.rectTransform.rect.width;
            float preferred = text.preferredWidth;
            float fit = preferred > available && preferred > 0 ? available / preferred : 1;
            if (text == title) titleFit = fit;
            text.rectTransform.localScale = Vector3.one * fit;
        }

        void DrawIcon(CardIconShape? shape, ShapeLibrary shapes, float unit)
        {
            // 2026-12-06: 예전에는 면 색 도형을 덮어 아이콘을 깎았는데(멀리 던지기 고리 아래 절반, 맷집 홈) 그 자리의 등급색·무늬까지 가렸다.
            // 이제 덮는 조각 없이 깎인 모양을 직접 그려 아이콘 사이로 바탕과 무늬가 그대로 보인다.
            for (int i = 0; i < iconParts.Length; i++) iconParts[i].enabled = false;
            if (shape == null) return;
            float cx = 0, cy = IconCenter;
            switch (shape.Value)
            {
                case CardIconShape.Burst:
                    // 한 방: 원 하나와 바깥으로 뻗은 삼각형 셋.
                    Part(0, shapes.Circle, cx, cy, 1.5f, 1.5f, 0, unit);
                    Part(1, shapes.Triangle, cx, cy + 1.25f, .7f, .8f, 0, unit);
                    Part(2, shapes.Triangle, cx - 1.1f, cy - .65f, .7f, .8f, 120, unit);
                    Part(3, shapes.Triangle, cx + 1.1f, cy - .65f, .7f, .8f, -120, unit);
                    break;
                case CardIconShape.Shield:
                    // 맷집: 홈(폭 0.26)을 사이에 둔 두 사각형과 아래로 향한 삼각형. 홈은 삼각형 밑변에서 멈춘다.
                    Part(0, shapes.Square, cx - .565f, cy + .35f, .87f, 1.5f, 0, unit);
                    Part(1, shapes.Square, cx + .565f, cy + .35f, .87f, 1.5f, 0, unit);
                    Part(2, shapes.Triangle, cx, cy - .85f, 2.0f, 1.0f, 180, unit);
                    break;
                case CardIconShape.Arc:
                    // 멀리 던지기: 위 반원 고리와 화살촉, 고리 끝의 반원 점. 반원의 기준점은 원래 도형의 중심(아래 변)이다.
                    Part(0, UpperHalf(shapes.Ring), cx - .25f, cy - .35f, 2.6f, 1.3f, 0, unit);
                    Part(2, shapes.Triangle, cx + 1.05f, cy + .65f, .75f, .75f, -45, unit);
                    Part(3, UpperHalf(shapes.Circle), cx - 1.5f, cy - .35f, .35f, .175f, 0, unit);
                    break;
            }
        }

        static readonly System.Collections.Generic.Dictionary<Sprite, Sprite> upperHalves = new System.Collections.Generic.Dictionary<Sprite, Sprite>();

        /// <summary>스프라이트의 위 절반. 기준점은 원래 스프라이트의 가운데(새 스프라이트의 아래 변 가운데)다. 같은 텍스처를 쓰고 새 에셋은 만들지 않는다.</summary>
        static Sprite UpperHalf(Sprite sprite)
        {
            if (upperHalves.TryGetValue(sprite, out var half) && half != null) return half;
            var rect = sprite.textureRect;
            half = Sprite.Create(sprite.texture, new Rect(rect.x, rect.y + rect.height * .5f, rect.width, rect.height * .5f),
                new Vector2(.5f, 0), sprite.pixelsPerUnit, 0, SpriteMeshType.FullRect);
            half.name = sprite.name + "_upper_half";
            half.hideFlags = HideFlags.DontSave;
            return upperHalves[sprite] = half;
        }

        void Part(int index, Sprite sprite, float x, float y, float w, float h, float angle, float unit)
        {
            var part = iconParts[index];
            part.sprite = sprite;
            part.enabled = true;
            part.sortingOrder = IconOrder;
            part.color = style.icon;
            float cy = IconCenter;
            part.transform.localPosition = new Vector3(x * unit, cy + (y - cy) * unit, 0);
            part.transform.localRotation = Quaternion.Euler(0, 0, angle);
            ShapeLibrary.SetSize(part, w * unit, h * unit);
        }

        static SpriteRenderer Convex(Transform parent, string name, ShapeLibrary shapes, int order)
        {
            var sr = ShapeLibrary.Create(parent, name, shapes.Square, SortingLayers.Terrain, order, PaletteAsset.Neutral);
            sr.gameObject.AddComponent<ConvexTerrainSprite>();
            return sr;
        }

        static Transform Group(Transform parent, string name)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            return t;
        }

        /// <summary>로컬 다각형을 ConvexTerrainSprite(경계 상자 기준 정규화 꼭짓점)로 그린다.</summary>
        static void ApplyPolygon(SpriteRenderer sr, Vector2[] points)
        {
            Vector2 min = points[0], max = points[0];
            foreach (var p in points) { min = Vector2.Min(min, p); max = Vector2.Max(max, p); }
            var size = Vector2.Max(max - min, Vector2.one * .001f);
            var center = (min + max) * .5f;
            var normalized = new Vector2[points.Length];
            for (int i = 0; i < points.Length; i++) normalized[i] = (points[i] - center) / size;
            sr.transform.localPosition = center;
            sr.transform.localRotation = Quaternion.identity;
            sr.transform.localScale = new Vector3(size.x, size.y, 1);
            sr.GetComponent<ConvexTerrainSprite>().SetNormalized(normalized);
        }

        static void Area(RectTransform rect, float bottom, float top, float w)
        {
            rect.anchorMin = rect.anchorMax = new Vector2(.5f, 0);
            rect.pivot = new Vector2(.5f, .5f);
            rect.anchoredPosition = new Vector2(0, (bottom + top) * .5f) * CanvasUnitsPerWorld;
            rect.sizeDelta = new Vector2(w, top - bottom) * CanvasUnitsPerWorld;
            rect.localScale = Vector3.one;
        }

        static float Smooth(float t) => t * t * (3 - 2 * t);
        static float Out(float t) => 1 - (1 - t) * (1 - t) * (1 - t);

        static Image UiImage(Transform parent, string name)
        {
            var go = new GameObject(SceneObjectName.Normalize(name), typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            return go.GetComponent<Image>();
        }

        static Text UiText(Transform parent, string name, Font font, int size, TextAnchor anchor, Color color)
        {
            var go = new GameObject(SceneObjectName.Normalize(name), typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var text = go.GetComponent<Text>();
            text.font = font;
            text.fontSize = size;
            text.alignment = anchor;
            text.color = color;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.lineSpacing = 1.05f;
            text.raycastTarget = false;
            return text;
        }
    }
}
