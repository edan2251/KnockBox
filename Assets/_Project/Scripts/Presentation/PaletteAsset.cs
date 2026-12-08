using System;
using UnityEngine;

namespace Knockbox.Presentation
{
    /// <summary>
    /// 맵 테마 하나(08-visual-direction.md 2절). 빛 색은 배경만 물들이고, 고정 지형은 밝게, 움직이는 구조물은 같은 계열의 어둡고 탁한 색.
    /// </summary>
    [Serializable]
    public struct ArenaTheme
    {
        public string name;
        [Tooltip("광원이 배경을 비추는 색(지형과 반대쪽 계열)")] public Color light;
        [Tooltip("고정 지형(밟아도 안전)")] public Color terrain;
        [Tooltip("움직이는 구조물과 줄(CP13부터)")] public Color prop;
        public bool backgroundGradient;
        public Color gradientTop, gradientBottom, highlight;
        public bool separateMote;
        public Color mote;
        public float gradientCurve;

        public ArenaTheme(string name, Color light, Color terrain, Color prop) : this()
        {
            this.name = name;
            this.light = light;
            this.terrain = terrain;
            this.prop = prop;
        }

        public Color Highlight(PaletteAsset palette) => backgroundGradient ? highlight : palette.energySoft;
        public Color Mote(PaletteAsset palette) => backgroundGradient ? (separateMote ? mote : highlight) : palette.mote;
        public Color BackgroundAt(float height01) => backgroundGradient
            ? Color.Lerp(gradientBottom, gradientTop, Mathf.Pow(Mathf.Clamp01(height01), gradientCurve)) : light;
    }

    /// <summary>
    /// 색 토큰(08-visual-direction.md 2절, 사용자 팔레트에서 추출, D-021). 연출 코드는 색을 직접 쓰지 않고 여기서만 읽는다.
    /// 값은 08 6절의 검사 기준(대비, 흑백 구분)을 지키는 범위에서 조정할 수 있다.
    /// </summary>
    [CreateAssetMenu(menuName = "Knockbox/Palette", fileName = "Palette")]
    public sealed class PaletteAsset : ScriptableObject
    {
        // Shared defaults for editable frontend themes; keep authored RGB values in one palette.
        public static Color Neutral => Color.white;
        public static Color Transparent => Color.clear;
        public static Color Black => Color.black;
        /// <summary>새 맵의 선택형 색상 프리셋. 기존 Palette 에셋의 3개 테마는 바꾸지 않는다.</summary>
        /// <summary>
        /// 카드 효과 연출의 고정 역할색(맵 테마·플레이어와 무관). 유성화(2026-12-08 피드백 "그냥 번쩍이는 고리라서 타격의 느낌"):
        /// 피격 빨강·섬광 흰색만으로는 폭발로 읽히지 않아 불덩이가 식어 가는 단계(뜨거운 노랑 → 주황 → 연기)를 둔다.
        /// </summary>
        public static class CardFxColors
        {
            public static Color MeteorCore => Hex(0xFFE9A3);
            public static Color MeteorFire => Hex(0xFF8A1F);
            public static Color MeteorSmoke => Hex(0x3B3542);
        }

        public static class MapThemeDefaults
        {
            public static Color LagoonTop => Hex(0x0B3442);
            public static Color LagoonBottom => Hex(0x050D1C);
            public static Color LagoonTerrain => Hex(0x7CD8CC);
            public static Color LagoonProp => Hex(0x244B56);
            public static Color LagoonHighlight => Hex(0xBAF5E8);
            public static ArenaTheme Preset(MapThemePreset preset)
            {
                switch (preset)
                {
                    case MapThemePreset.Violet:
                        return Gradient(Hex(0x291D46), Hex(0x0A1023), Hex(0xAEBFF1), Hex(0x414D70), Hex(0xD8C9FF));
                    case MapThemePreset.Sunset:
                        return Gradient(Hex(0x452531), Hex(0x140F24), Hex(0xF6C39B), Hex(0x694553), Hex(0xFFE5B5));
                    case MapThemePreset.Forest:
                        return Gradient(Hex(0x14362F), Hex(0x07151D), Hex(0xAFD2A1), Hex(0x365748), Hex(0xD6F0AF));
                    default:
                        return Gradient(LagoonTop, LagoonBottom, LagoonTerrain, LagoonProp, LagoonHighlight);
                }
            }
            static ArenaTheme Gradient(Color top, Color bottom, Color ground, Color props, Color accent) =>
                new ArenaTheme("Map_Theme", top, ground, props)
                { backgroundGradient = true, gradientTop = top, gradientBottom = bottom, gradientCurve = 1f, highlight = accent };
        }
        public static class FrontendDefaults
        {
            public static Color Background => Hex(0x030512);
            public static Color Ink => Hex(0x020304);
            public static Color Floor => Hex(0x22263B);
            public static Color Input => Hex(0x161A2A);
            public static Color Placeholder => Hex(0x8C949E);
            public static Color Button => Hex(0x232737);
            public static Color Status => Hex(0xC4CAD2);
            public static Color Back => Hex(0xB6BCC6);
            public static Color Hint => Hex(0xBEC1CA);
            public static Color Inventory => new Color32(15,17,28,235);
            public static Color EmptyScore => new Color32(75,83,100,230);
            public static Color Left => Hex(0x49391E);
            public static Color Right => Hex(0x3A164D);
            public static Color SelectedLeft => Hex(0x574423);
            public static Color SelectedRight => Hex(0x4A1B63);
            /// <summary>옵션 펼침 목록 아래 그림자.</summary>
            public static Color PopoverShadow => new Color32(0, 0, 0, 128);
            // 연습 체크리스트(2026-11-30): 각진 반투명 상자와 회색 안내 글자·진행 점.
            public static Color PracticePanel => new Color32(11, 13, 24, 242);
            public static Color PracticeEdge => Hex(0x2A2F42);
            public static Color PracticeDivider => Hex(0x232737);
            public static Color PracticeSub => Hex(0x8C949E);
            public static Color PracticeDotIdle => Hex(0x3A4058);
            public static Color PracticeDotClear => Hex(0xC9CEDA);
            /// <summary>움직이지 않는 연습 상대(허수아비)의 이름: 봇을 켜거나 대결을 시작하기 전까지 회색.</summary>
            public static Color InactiveName => Hex(0xA8ADB8);
            /// <summary>
            /// 연습 자유 공간의 상대(더미·봇) 몸과 몸 뒤 후광, 그 몸에서 나오는 효과의 회색(2026-12-02). 모든 맵에 같은 값을 쓴다.
            /// 대결을 시작하면 이 색에서 실제 P2 색으로 아래부터 물든다.
            /// </summary>
            public static Color PracticeOpponent => Hex(0xB9BEC8);
        }
        /// <summary>모놀리스 카드 선택(꺼진 상태)의 기본 색. 에셋 필드가 아니므로 팔레트 버전과 무관하다.</summary>
        public static class MonolithDefaults
        {
            public static Color Body => Hex(0x272C42);
            public static Color BodyLit => Hex(0x5A5238);
            public static Color Rim => Hex(0x737CA0);
            public static Color RimLit => Hex(0xFFE08A);
            public static Color Face => Hex(0x323851);
            public static Color FaceLit => Hex(0x6E6440);
            public static Color IconFill => Hex(0xF4C64E);
            public static Color Stripe => new Color32(255, 236, 170, 90);
            public static Color Icon => Hex(0xC9CED8);
            public static Color IconOnFill => Hex(0x2A2210);
            public static Color NameBand => Hex(0x141726);
            public static Color NameText => Hex(0xE8EAED);
            public static Color NameLit => Hex(0xFFD54A);
            public static Color Panel => Hex(0x0A0C15);
            public static Color Positive => Hex(0xA6E35F);
            public static Color Negative => Hex(0xFF5A63);
            /// <summary>급한 남은 초가 바뀌는 순간의 번쩍임.</summary>
            public static Color NegativeFlash => Hex(0xFFE3E5);
            public static Color NeutralText => Hex(0xF2F3F5);
            public static Color DimText => Hex(0xC5C9D3);
            public static Color Silhouette => Hex(0x06070B);
            public static Color SilhouetteRim => Hex(0x2B3044);
            public static Color SilhouetteText => Hex(0x5E6475);
            public static Color HitArea => Color.clear;
            public static Color LabelOutline => new Color32(5, 6, 12, 220);
            /// <summary>진입 기운의 밝은 쪽(플레이어 색과 섞어 카드 면 발광에 쓴다).</summary>
            public static Color EnergyHighlight => Hex(0xFFFFFF);
            /// <summary>
            /// 호버한 비석의 아이콘 배경 등급색(2026-12-05 사용자 확정): 일반 옥빛, 희귀 강철 파랑, 전설 벽돌 빨강. 플레이어 색으로 돌리지 않는다.
            /// 어두운 비석(남색)에 묻히도록 채도·밝기를 낮췄고, 희귀는 에너지 청록, 전설은 피격 빨강과 구분한다.
            /// </summary>
            public static Color RarityCommon => Hex(0x4F8C78);
            public static Color RarityRare => Hex(0x4A78A8);
            public static Color RarityLegendary => Hex(0xA8483F);
            /// <summary>등급색 위의 아이콘(세 등급색 모두에서 읽히는 진한 남색).</summary>
            public static Color IconOnRarity => Hex(0x11141E);
            /// <summary>
            /// 등급색 위에서 움직이는 발동 방식 무늬(2026-12-06 사용자 요청: 흰 줄무늬보다 배경에 어우러지는 띠 색). 흰색 대신 등급색마다
            /// 같은 색상(hue)의 밝은 파스텔을 옅게 얹어 채도가 빠진 회색빛 줄이 아니라 바탕과 한 계열의 무늬로 보이게 한다.
            /// </summary>
            public static Color RarityCommonPattern => new Color32(0x7B, 0xD4, 0xB7, PatternAlpha);
            public static Color RarityRarePattern => new Color32(0x73, 0xAB, 0xE6, PatternAlpha);
            public static Color RarityLegendaryPattern => new Color32(0xEB, 0x7F, 0x75, PatternAlpha);
            const byte PatternAlpha = 92;
        }
        /// <summary>토큰 구성이 바뀌면 올린다. ProjectSetup이 낮은 버전의 에셋을 새 기본값으로 바꾼다.</summary>
        public const int CurrentVersion = 2;
        /// <summary>
        /// 에셋의 토큰 버전. 초기값을 두지 않는다: 이 필드가 없던 예전 에셋은 0으로 읽혀야 업그레이드 대상으로 잡힌다
        /// (필드 초기값이 있으면 저장 안 된 필드에 그 값이 들어간다).
        /// </summary>
        public int version;

        [Header("공통")]
        [Tooltip("배경 바탕, 그림자 영역")] public Color bgBase = Hex(0x030512);
        [Tooltip("캐릭터 외곽선, 팔다리, 눈")] public Color ink = Hex(0x020304);
        public Color p1Body = Hex(0xFFD466);
        public Color p1Shade = Hex(0xD1AE54);
        public Color p2Body = Hex(0xCB49FF);
        public Color p2Shade = Hex(0xAD1FFF);
        [Tooltip("섬광, 글자")] public Color flash = Hex(0xFFFFFF);
        [Tooltip("피격 파편, 체력 감소분, 가시, 돌진 위험 외곽선. 다른 용도로 쓰지 않는다")] public Color hit = Hex(0xFF0A14);
        [Tooltip("메인 색: 충전 단계, 패링 고리, 클래시 빛, 승리 표시")] public Color energy = Hex(0x14F0DB);
        [Tooltip("충전 1단계, UI 강조")] public Color energySoft = Hex(0x3DE0CF);
        [Tooltip("잡기 자세 입력 확인: 들어가는 순간 바깥 외곽선이 한 번 번쩍이는 색(2026-12-06)")] public Color gripReady = Hex(0x73F05C);
        [Tooltip("빛줄기 속 먼지 입자")] public Color mote = Hex(0x5CC2D6);
        [Tooltip("보조 글자, 먼지")] public Color uiSub = Hex(0x8C949E);
        [Tooltip("빈 점수 점, 체력 바 바탕")] public Color uiEmpty = Hex(0x667885);

        [Header("맵 테마 (D-022)")]
        public ArenaTheme[] themes =
        {
            new ArenaTheme("A mint", Hex(0x330947), Hex(0x11C1B3), Hex(0x225857)),
            new ArenaTheme("B cyan", Hex(0x330947), Hex(0x0AB2E6), Hex(0x1E4859)),
            new ArenaTheme("C slate", Hex(0x033642), Hex(0x8C949E), Hex(0x574F3E)),
        };

        public int ThemeCount => themes != null ? themes.Length : 0;

        public ArenaTheme Theme(int index) => themes[Mathf.Clamp(index, 0, themes.Length - 1)];

        // Fixed role colors shared by authoring and runtime, independent of the map theme.
        public static Color ConnectorBoxColor => new Color(1f, .82f, .46f, 1f);
        public static Color PassThroughPropColor => new Color32(34, 34, 34, 130);
        public static Color ConnectorFillColor => new Color32(34, 34, 34, 130);
        public static Color RopeColor => new Color32(85, 85, 85, 255);

        public Color FighterBody(int fighter) => displayOverride[fighter == 0 ? 0 : 1] ?? (fighter == 0 ? p1Body : p2Body);
        public Color FighterShade(int fighter)
        {
            int k = fighter == 0 ? 0 : 1;
            if (displayOverride[k] is Color color) return Scaled(color, ShadeRatio);
            return k == 0 ? p1Shade : p2Shade;
        }

        /// <summary>표시 전용 선수 색 덮어쓰기의 그늘 비율(KO 몸·무기 채움).</summary>
        const float ShadeRatio = .82f;
        [System.NonSerialized] readonly Color?[] displayOverride = new Color?[2];

        /// <summary>
        /// 화면에서만 이 선수의 몸 색을 바꾼다(연습 상대의 회색 → P2 색 물들기, 2026-12-02). 몸·후광·잔상·파편·경계 표시가 같은 색을 따른다.
        /// null이면 원래 색. 저장되지 않으며 판정과 무관하다. 연출(FrontendController)이 매 프레임 정하고, 연습 자유 공간이 아니면 null로 둔다.
        /// 원래 P1·P2 색은 p1Body·p2Body 필드로 읽는다.
        /// </summary>
        public void SetFighterDisplayOverride(int fighter, Color? color) => displayOverride[fighter == 0 ? 0 : 1] = color;

        /// <summary>
        /// 결과 공간 테마(2026-11-20): 맵 테마의 지형·구조물 색은 그대로 두고, 배경 그라데이션과 빛 먼지를 승자 색의 색조로 바꾼다
        /// (위는 어둡고 진한 승자 색, 아래는 거의 검정에 가까운 같은 색조). 선수와 지형이 배경에 묻히지 않게 밝기를 낮춘다.
        /// </summary>
        public ArenaTheme ResultsTheme(ArenaTheme mapTheme, int winner)
        {
            Color.RGBToHSV(FighterBody(winner), out float h, out float s, out _);
            var theme = mapTheme;
            theme.name = mapTheme.name + "_results_winner" + winner;
            theme.backgroundGradient = true;
            theme.gradientTop = Color.HSVToRGB(h, Mathf.Clamp01(s * .95f), .23f);
            theme.gradientBottom = Color.HSVToRGB(h, Mathf.Clamp01(s * .9f), .07f);
            theme.gradientCurve = mapTheme.backgroundGradient ? mapTheme.gradientCurve : 1f;
            theme.light = theme.gradientTop;
            theme.highlight = Color.HSVToRGB(h, Mathf.Clamp01(s * .55f), .9f);
            return theme;
        }

        /// <summary>색의 밝기만 배율로 바꾼 것(알파 유지). 상자마다 다른 밝기, 이음매·축 같은 어두운 면(CP13).</summary>
        public static Color Scaled(Color color, float scale)
        {
            color.r *= scale;
            color.g *= scale;
            color.b *= scale;
            return color;
        }

        /// <summary>색에서 알파만 바꾼 것(투명한 색도 토큰에서 만든다).</summary>
        public static Color WithAlpha(Color color, float alpha)
        {
            color.a = alpha;
            return color;
        }

        /// <summary>
        /// TextMesh(내장 글꼴 셰이더)는 정점 색을 색 공간에 맞게 바꾸지 않아 Linear 프로젝트에서 밝게 바랜다.
        /// 글자 색은 이 함수를 거쳐 스프라이트와 같은 색으로 보이게 한다.
        /// </summary>
        public static Color ForText(Color color) => QualitySettings.activeColorSpace == ColorSpace.Linear ? color.linear : color;

        /// <summary>메시 정점 색도 TextMesh와 같이 색 공간 변환 없이 셰이더로 간다. 직접 만든 메시는 이 함수를 거친다.</summary>
        public static Color ForVertex(Color color) => ForText(color);

        static Color Hex(int rgb) => new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
    }
}
