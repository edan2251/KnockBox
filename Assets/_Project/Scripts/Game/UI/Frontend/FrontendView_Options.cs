using System;
using System.Collections.Generic;
using Knockbox.Presentation;
using UnityEngine;
using UnityEngine.UI;
using static Knockbox.Game.UI.FrontendMotion;

namespace Knockbox.Game.UI
{
    /// <summary>
    /// 옵션 화면(2026-11-30 개편, 시안 3안 "다시 잡기"). 왼쪽은 묶음(화면·소리·접근성·조작)으로 나눈 세로 목록, 오른쪽은 실제 게임 장면을 담는 미리보기 테두리.
    /// - 언어·화면 모드·해상도는 펼침 목록, 효과음·배경음은 각각 10칸 블록과 0~100 숫자 입력을 사용한다.
    ///   화면 흔들림·번쩍임은 끄기·하·중·상 네 칸. 묶음마다 기본값 복원, 소리 묶음에 효과음 재생, 접근성 묶음에 화면 효과 재생.
    ///   상자는 기존 메뉴·지형처럼 각지게(2026-11-30 사용자 결정).
    /// - 미리보기는 메인 화면 공간(혼자 로비 월드)을 메인 카메라가 테두리 크기의 텍스처에 그리고(CameraRig.SetRenderTarget) Preview/Frame_view가 보여 준다.
    ///   그래서 구도·흔들림·섬광·후처리가 실제 게임 규칙 그대로 이 안에서만 일어난다. 그동안 화면 바탕은 빈 카메라가 지운다.
    /// - 해상도 목록이 열려 있는 동안만 근접 구도에서 경기 구도로 물러나고(UpdateCloseFraming), 마우스를 올린 해상도의 비율로 테두리가 바로 바뀐다. 지금 비율은 뒤에 남는다.
    /// - 화면 모드·해상도는 적용 → 10초 안에 유지하지 않으면 되돌림(OptionsSession). 뒤로는 게임 시작 메뉴와 같은 왼쪽 아래 "[Esc] 뒤로".
    /// 오브젝트는 Frontend 프리팹 Main_and_lobby/Options_panel 아래 실제 오브젝트이며(CreateOptionsLayout으로 한 번 만들어 저장), 실행 중에는 이름으로 찾아 쓴다.
    /// </summary>
    public sealed partial class FrontendView
    {
        public enum OptionsRow { None, Mode, Resolution, Language, Volume, Shake, Flash, Keys, MusicVolume }

        /// <summary>접근성 묶음의 재생을 눌렀다(FrontendController가 미리보기 장면에 효과를 낸다).</summary>
        public event Action OptionsPreviewPlay;
        [SerializeField] RectTransform optionsPanel;
        OptionsSession optionsSession;
        OptionsUi optionsUi;
        bool optionsViewport;
        RenderTexture previewTexture;
        Camera previewClearCamera;

        /// <summary>해상도 목록이 열려 있어 미리보기가 경기 구도여야 하는지.</summary>
        public bool OptionsGameView => Screen == FrontendScreen.Options && optionsUi != null && optionsUi.Open == OptionsRow.Resolution;
        /// <summary>음량 숫자를 입력하는 중(또는 이번 프레임에 끝냄). Esc는 입력만 취소하고 옵션을 닫지 않는다.</summary>
        public bool OptionsInputBusy => Screen == FrontendScreen.Options && optionsUi != null && optionsUi.InputBusy;

        public void BindOptionsSession(OptionsSession session)
        {
            optionsSession = session;
            if (optionsUi != null) optionsUi.Reset();
        }

        /// <summary>Esc: 열린 목록 닫기 → 적용 확인 중이면 이전 화면으로. 둘 다 아니면 false(옵션을 닫는다).</summary>
        public bool OptionsEscape()
        {
            if (optionsUi == null) return false;
            if (optionsUi.Open != OptionsRow.None) { optionsUi.Close(); return true; }
            if (optionsSession != null && optionsSession.Confirming) { optionsSession.Revert(); return true; }
            return false;
        }

        void BindOptions()
        {
            if (optionsPanel == null) return;
            optionsUi = new OptionsUi(this, optionsPanel);
        }

        void ShowOptions(bool on)
        {
            if (optionsPanel != null) optionsPanel.gameObject.SetActive(on);
            if (on && optionsUi != null) optionsUi.Reset();
        }

        /// <summary>절차식 화면(검사용)에도 같은 오브젝트를 만든다. Main은 프리팹에 저장된 오브젝트를 쓴다.</summary>
        void BuildOptions(RectTransform parent)
        {
            optionsPanel = FrontendWidgets.Rect(parent, "Options_panel", 0, 0, 1920, 1080);
            CreateOptionsLayout(optionsPanel, Theme, motionPresenter.Shapes.RoundedBody, motionPresenter.Shapes.Triangle);
            optionsPanel.gameObject.SetActive(false);
            BindOptions();
        }

        /// <summary>옵션 화면의 매 프레임: 값·색·목록·미리보기 테두리와 실제 카메라 영역(AnimateScreen에서).</summary>
        void AnimateOptions(float age)
        {
            if (optionsUi == null || optionsSession == null) return;
            optionsSession.Tick(Time.unscaledDeltaTime);
            optionsUi.Animate(age);
        }

        /// <summary>
        /// 미리보기 카메라: 옵션에서 연 공간이 있는 동안 메인 카메라를 테두리 크기(화면 픽셀)의 텍스처에 그리고, 화면 바탕은 빈 카메라가 지운다.
        /// 옵션을 떠나면(공간은 FrontendController가 바로 닫는다) 화면으로 되돌리고 텍스처를 놓는다.
        /// </summary>
        void UpdateOptionsViewport()
        {
            var rig = motionPresenter != null ? motionPresenter.CameraRig : null;
            if (rig == null || optionsUi == null) return;
            bool want = Screen == FrontendScreen.Options && MenuSpaceActive;
            if (want)
            {
                var size = optionsUi.PreviewPixels();
                if (previewTexture == null || previewTexture.width != size.x || previewTexture.height != size.y)
                {
                    rig.SetRenderTarget(null);
                    ReleasePreviewTexture();
                    previewTexture = new RenderTexture(size.x, size.y, 24, RenderTextureFormat.Default)
                        { name = "Options_preview", antiAliasing = Mathf.Max(1, QualitySettings.antiAliasing) };
                    previewTexture.Create();
                }
                rig.SetRenderTarget(previewTexture);
                EnsurePreviewClearCamera().enabled = true;
                optionsViewport = true;
            }
            else if (optionsViewport)
            {
                optionsViewport = false;
                motionPresenter.Fighter(0).EyeOpenLimit = 1f;
                rig.SetRenderTarget(null);
                if (previewClearCamera != null) previewClearCamera.enabled = false;
                ReleasePreviewTexture();
            }
            optionsUi.ShowTexture(optionsViewport ? previewTexture : null);
        }

        void ReleasePreviewTexture()
        {
            if (previewTexture == null) return;
            previewTexture.Release();
            Destroy(previewTexture);
            previewTexture = null;
        }

        /// <summary>메인 카메라가 텍스처에 그리는 동안 화면을 지우는 빈 카메라(아무것도 그리지 않음). 실행 중에만 만든다.</summary>
        Camera EnsurePreviewClearCamera()
        {
            if (previewClearCamera != null) return previewClearCamera;
            var go = new GameObject("Options_preview_clear_camera");
            go.transform.SetParent(transform, false);
            previewClearCamera = go.AddComponent<Camera>();
            previewClearCamera.clearFlags = CameraClearFlags.SolidColor;
            previewClearCamera.backgroundColor = Theme.background;
            previewClearCamera.cullingMask = 0;
            previewClearCamera.depth = -100;
            previewClearCamera.orthographic = true;
            return previewClearCamera;
        }

        // ── 배치(1920×1080 기준) ────────────────────────────────────────────────
        const float ListX = 120, ListY = 196, ListW = 760, ListH = 740, RowW = 720, RowH = 64, GroupH = 40, GroupGap = 28, ControlX = 400, ControlW = 296;
        static readonly Vector2 PreviewCenter = new Vector2(1380, 496), PreviewMax = new Vector2(816, 520);
        const float ApplyBarY = 788;
        static readonly string[] GroupNames = { "화면", "소리", "접근성", "조작" };
        static readonly string[] GroupIds = { "Group_screen", "Group_sound", "Group_accessibility", "Group_controls" };
        static readonly string[] LevelNames = { "끄기", "하", "중", "상" };
        const float RoundedMultiplier = .72f; // rounded_r12를 모서리 반경 약 8px로(지금은 쓰지 않음)
        const float GaugeW = 216, BlockPitch = 22, GaugeLeftSlack = 24;

        /// <summary>
        /// 옵션 화면 오브젝트를 만든다(프리팹에 한 번 저장하는 용도와 절차식 검사 화면 공용). 이름은 실행 중 연결에 쓰므로 바꾸면 OptionsUi도 함께 고친다.
        /// 색은 대부분 실행 중 상태에 따라 다시 칠한다. 위치·크기·글꼴은 저장된 오브젝트에서 고칠 수 있다.
        /// </summary>
        public static void CreateOptionsLayout(RectTransform panel, FrontendTheme theme, Sprite rounded, Sprite triangle)
        {
            var bg = theme.background;
            // 2026-11-30 사용자 결정: 둥근 상자 대신 기존 메뉴 채움·입력칸·지형과 같은 각진 상자. rounded는 쓰지 않는다(인자는 호환용).
            rounded = null;
            Image Img(Transform p, string n, float x, float y, float w, float h, Color c, Sprite s = null)
            {
                var image = FrontendWidgets.Image(p, n, new Rect(x, y, w, h), c, s);
                if (s == rounded && s != null) { image.type = Image.Type.Sliced; image.pixelsPerUnitMultiplier = RoundedMultiplier; }
                return image;
            }
            Text Txt(Transform p, string n, float x, float y, float w, float h, string v, bool bold, int size, Color c, TextAnchor a = TextAnchor.MiddleLeft)
                => FrontendWidgets.Text(p, n, new Rect(x, y, w, h), v, bold ? theme.boldFont : theme.textFont, size, c, a);
            Button Btn(Image image) { image.raycastTarget = true; var b = image.gameObject.AddComponent<Button>(); b.transition = Selectable.Transition.None; b.targetGraphic = image; return b; }

            // 미리보기(목록보다 뒤): 테두리 밖을 덮는 띠 네 장, 테두리 안 덮개, 지금 비율(뒤), 테두리 선·모서리, 비율 글자.
            var preview = FrontendWidgets.Rect(panel, "Preview", 0, 0, 1920, 1080);
            foreach (var n in new[] { "Band_top", "Band_bottom", "Band_left", "Band_right" }) Img(preview, n, 0, 0, 10, 10, bg);
            // 지금 비율 테두리는 장면 뒤(장면과 겹치는 부분은 가려지고 바깥으로 남는 부분만 보인다).
            var ghost = FrontendWidgets.Rect(preview, "Ghost", 0, 0, 1920, 1080);
            foreach (var n in new[] { "Top", "Bottom", "Left", "Right" }) Img(ghost, n, 0, 0, 10, 2, theme.placeholder);
            Txt(ghost, "Label", 0, 0, 240, 32, "", false, 20, theme.placeholder, TextAnchor.LowerRight);
            // 장면은 목표 비율 크기로 그리고(Frame_view), 부드럽게 크기가 바뀌는 테두리 창(Frame_clip)이 잘라 보인다.
            var clip = FrontendWidgets.Rect(preview, "Frame_clip", 0, 0, 10, 10);
            clip.gameObject.AddComponent<RectMask2D>();
            var frameView = FrontendWidgets.Rect(clip, "Frame_view", 0, 0, 10, 10).gameObject.AddComponent<RawImage>();
            frameView.raycastTarget = false; frameView.color = PaletteAsset.Neutral;
            Img(preview, "Frame_veil", 0, 0, 10, 10, bg);
            var line = FrontendWidgets.Rect(preview, "Frame_line", 0, 0, 1920, 1080);
            foreach (var n in new[] { "Top", "Bottom", "Left", "Right" }) Img(line, n, 0, 0, 10, 2, theme.white);
            var corners = FrontendWidgets.Rect(preview, "Corners", 0, 0, 1920, 1080);
            for (int i = 0; i < 4; i++)
            {
                var corner = FrontendWidgets.Rect(corners, "Corner_" + i, 0, 0, 44, 44);
                Img(corner, "H", 0, 0, 44, 5, theme.white);
                Img(corner, "V", 0, 0, 5, 44, theme.white);
            }
            // 해상도 목록과 같은 형식: 크기는 흰 글자, 비율은 옆에 어둡게(리치 텍스트).
            Txt(preview, "Ratio_label", 0, 0, 400, 32, "", false, 24, theme.white);

            Txt(panel, "Title", ListX, 96, 480, 60, "옵션", true, 40, theme.white);

            // 목록: 세로 스크롤(내용이 영역보다 길 때만 스크롤 막대).
            var list = FrontendWidgets.Rect(panel, "List", ListX, ListY, ListW, ListH);
            list.gameObject.AddComponent<RectMask2D>();
            var listHit = list.gameObject.AddComponent<Image>(); listHit.color = PaletteAsset.Transparent; listHit.raycastTarget = true;
            var content = FrontendWidgets.Rect(list, "Content", 0, 0, ListW, 10);
            var scroll = list.gameObject.AddComponent<ScrollRect>();
            scroll.content = content; scroll.horizontal = false; scroll.movementType = ScrollRect.MovementType.Clamped; scroll.scrollSensitivity = 40;
            var bar = Img(panel, "Scrollbar", 868, 204, 4, 720, theme.button, rounded);
            Img(bar.transform, "Thumb", 0, 0, 4, 560, PaletteAsset.Scaled(theme.placeholder, .6f), rounded);

            float y = 0;
            Transform Group(int g)
            {
                if (g > 0) y += GroupGap;
                var group = FrontendWidgets.Rect(content, GroupIds[g], 0, y, RowW, GroupH);
                Txt(group, "Name", 24, 0, 300, GroupH, GroupNames[g], false, 22, theme.placeholder);
                var reset = Btn(Img(group, "Reset", RowW - 24 - 160, 0, 160, GroupH, PaletteAsset.Transparent));
                Txt(reset.transform, "Label", 0, 0, 160, GroupH, "기본값 복원", false, 22, theme.white, TextAnchor.MiddleRight);
                // 묶음의 재생: 소리 = 효과음 한 번(지금 음량), 접근성 = 화면 효과 한 번(지금 단계). 값 열에 맞춘 작은 사각 버튼.
                if (g == 1 || g == 2) HeaderButton(group, "Play", "재생", 96);
                y += GroupH;
                return group;
            }
            void HeaderButton(Transform group, string name, string label, float w)
            {
                var b = Btn(Img(group, name, ControlX, 4, w, 32, theme.input));
                var icon = Img(b.transform, "Icon", 12, 10, 12, 12, theme.white, triangle);
                icon.rectTransform.pivot = new Vector2(.5f, .5f); icon.rectTransform.anchoredPosition += new Vector2(6, -6);
                icon.rectTransform.localRotation = Quaternion.Euler(0, 0, -90);
                Txt(b.transform, "Label", 32, 0, w - 36, 32, label, false, 20, theme.white);
            }
            RectTransform Row(string id, string label)
            {
                var row = Img(content, id, 0, y, RowW, RowH, PaletteAsset.Transparent, rounded);
                row.raycastTarget = true;
                Txt(row.transform, "Label", 24, 0, 360, RowH, label, true, 30, theme.white);
                y += RowH;
                return row.rectTransform;
            }
            void Field(RectTransform row)
            {
                var field = Btn(Img(row, "Field", ControlX, 8, ControlW, 48, theme.input, rounded));
                Txt(field.transform, "Value", 20, 0, 230, 48, "", false, 26, theme.white);
                Txt(field.transform, "Sub", 150, 0, 102, 48, "", false, 22, theme.placeholder, TextAnchor.MiddleRight);
                var chevron = Img(field.transform, "Chevron", 266, 18, 16, 12, theme.white, triangle);
                chevron.rectTransform.localRotation = Quaternion.Euler(0, 0, 180);
                chevron.rectTransform.pivot = new Vector2(.5f, .5f);
                chevron.rectTransform.anchoredPosition += new Vector2(8, -6);
            }
            void Levels(RectTransform row)
            {
                var levels = Img(row, "Levels", ControlX, 10, ControlW, 44, theme.input, rounded);
                for (int i = 0; i < 4; i++)
                {
                    var cell = Btn(Img(levels.transform, "Level_" + i, i * 74, 0, 74, 44, PaletteAsset.Transparent));
                    Img(cell.transform, "Fill", 3, 3, 68, 38, theme.white, rounded);
                    Txt(cell.transform, "Label", 0, 0, 74, 44, LevelNames[i], false, 22, theme.white, TextAnchor.MiddleCenter);
                }
            }

            // 언어는 묶음 밖 맨 위(기본값 복원과 무관한 사람이 고른 값).
            Field(Row("Row_language", "언어"));
            y += GroupGap;
            Group(0);
            Field(Row("Row_mode", "화면 모드"));
            Field(Row("Row_resolution", "해상도"));
            Group(1);
            void VolumeRow(string name, string label)
            {
                var volume = Row(name, label);
                // 10칸 블록(10%씩, DOOM·SuperTuxKart의 칸 게이지 참고). 누르는 곳은 칸 사이·왼쪽 바깥까지 포함한 영역 하나(Hit):
                // 마우스 가로 위치로 칸을 정하므로 칸 사이를 누르면 왼쪽 칸, 첫 칸보다 왼쪽은 0이다.
                var gauge = FrontendWidgets.Rect(volume, "Gauge", ControlX, 20, GaugeW, 24);
                Img(gauge, "Hit", -GaugeLeftSlack, -10, GaugeW + GaugeLeftSlack + 6, 44, PaletteAsset.Transparent).raycastTarget = true;
                for (int i = 0; i < 10; i++) Img(gauge, "Block_" + i, i * BlockPitch, 0, BlockPitch - 4, 24, theme.button);
                // 숫자를 누르면 0~100을 직접 입력(Enter·바깥 누름 확정, Esc 취소).
                var valueBox = Img(volume, "Value", ControlX + GaugeW + 8, 12, ControlW - GaugeW - 8, 40, PaletteAsset.Transparent);
                valueBox.raycastTarget = true;
                var valueText = Txt(valueBox.transform, "Text", 0, 0, ControlW - GaugeW - 8, 40, "", false, 26, theme.white, TextAnchor.MiddleRight);
                valueText.supportRichText = false;
                var input = valueBox.gameObject.AddComponent<InputField>();
                input.textComponent = valueText; input.targetGraphic = valueBox; input.transition = Selectable.Transition.None;
                input.lineType = InputField.LineType.SingleLine; input.characterLimit = 3;
                input.caretColor = theme.white; input.customCaretColor = true;
            }
            VolumeRow("Row_volume", "효과음");
            VolumeRow("Row_music", "배경음");
            Group(2);
            Levels(Row("Row_shake", "화면 흔들림"));
            Levels(Row("Row_flash", "번쩍임"));
            Group(3);
            var keys = Row("Row_keys", "키 변경");
            Txt(keys, "Note", ControlX, 0, ControlW, RowH, "준비 중", false, 22, theme.placeholder, TextAnchor.MiddleRight);
            content.sizeDelta = new Vector2(ListW, y);

            // 펼침 목록: 바깥을 누르면 닫히는 투명 판 + 목록(항목은 실행 중 Item_template을 복제).
            var blocker = Btn(Img(panel, "Popover_blocker", -2000, -2000, 5920, 5080, PaletteAsset.Transparent));
            blocker.gameObject.SetActive(false);
            var popover = Img(panel, "Popover", ListX + ControlX, 0, ControlW, 64, PaletteAsset.FrontendDefaults.Button, rounded);
            popover.raycastTarget = true;
            var shadow = popover.gameObject.AddComponent<Shadow>(); shadow.effectColor = PaletteAsset.FrontendDefaults.PopoverShadow; shadow.effectDistance = new Vector2(0, -8);
            var item = Btn(Img(popover.transform, "Item_template", 8, 8, ControlW - 16, 48, PaletteAsset.Transparent, rounded));
            Img(item.transform, "Mark", 10, 20, 8, 8, theme.white, rounded);
            Txt(item.transform, "Value", 32, 0, 180, 48, "", false, 24, theme.white);
            Txt(item.transform, "Sub", 150, 0, ControlW - 16 - 162, 48, "", false, 20, theme.placeholder, TextAnchor.MiddleRight);
            item.gameObject.SetActive(false);
            popover.gameObject.SetActive(false);

            // 적용 줄(미리보기 아래): 적용 대기 → 적용·취소, 확인 중 → 유지·이전 화면과 남은 시간.
            var applyBar = FrontendWidgets.Rect(panel, "Apply_bar", PreviewCenter.x - PreviewMax.x / 2, ApplyBarY, PreviewMax.x, 48);
            Txt(applyBar, "Info_title", 0, 0, 200, 48, "새 화면 유지", true, 26, theme.white);
            Txt(applyBar, "Info", 0, 0, 480, 48, "", false, 24, theme.placeholder);
            var cancel = Btn(Img(applyBar, "Cancel", PreviewMax.x - 128 - 16 - 160, 0, 160, 48, PaletteAsset.Transparent));
            Txt(cancel.transform, "Label", 0, 0, 160, 48, "취소", false, 26, theme.white, TextAnchor.MiddleRight);
            var apply = Btn(Img(applyBar, "Apply", PreviewMax.x - 128, 0, 128, 48, theme.white, rounded));
            Txt(apply.transform, "Label", 0, 0, 128, 48, "적용", true, 26, theme.ink, TextAnchor.MiddleCenter);
            Img(applyBar, "Progress", 0, 52, PreviewMax.x, 3, theme.white, rounded);
            applyBar.gameObject.SetActive(false);
        }

        /// <summary>저장된 옵션 오브젝트를 이름으로 찾아 쓰는 실행 중 상태. 색·글자·위치를 매 프레임 상태에 맞춘다.</summary>
        sealed class OptionsUi
        {
            sealed class Row
            {
                public OptionsRow Id; public RectTransform Rect; public Image Background; public Text Label;
                public Button Field; public Image FieldImage; public Text Value, Sub; public Image Chevron;
                public Button[] Levels; public Image[] LevelFill; public Text[] LevelLabel; public Image LevelsBack;
                public Image[] Blocks; public RectTransform Gauge, GaugeHit; public bool GaugeHovered; public InputField ValueField; public Image ValueBox; public Text Note;
                public bool Hovered, WasEditing;
            }
            sealed class HeaderButton { public Button Button; public Image Back, Icon; public Text Label; public bool Hovered; }
            sealed class Group { public Button Reset; public Text ResetLabel, Name; public HeaderButton Action; }

            readonly FrontendView view;
            readonly RectTransform panel, preview, frameLine, ghost, corners, applyBar, popover, itemTemplate, list, content, scrollbar, thumb;
            readonly Image[] bands = new Image[4], lineSides = new Image[4], ghostSides = new Image[4];
            readonly Image veil;
            readonly RawImage frameView;
            readonly RectTransform frameClip;
            readonly Text ghostLabel, ratioLabel, title, info, infoTitle, cancelLabel, applyLabel;
            readonly RectTransform[] cornerRects = new RectTransform[4];
            readonly Image[] cornerParts = new Image[8];
            readonly Button blocker, cancel, apply;
            readonly Image applyImage, progress, popoverImage;
            readonly ScrollRect scroll;
            readonly List<Row> rows = new List<Row>();
            readonly Group[] groups = new Group[4];
            readonly List<Button> items = new List<Button>();
            readonly List<Vector2Int> itemSizes = new List<Vector2Int>();
            readonly CanvasGroup listAlpha, previewAlpha;
            static Font cjkFont;
            public OptionsRow Open { get; private set; }
            Row draggedGauge;
            int inputEndedFrame = -1;
            /// <summary>음량 숫자를 입력하는 중이거나 이번 프레임에 끝냈다.</summary>
            public bool InputBusy
            {
                get
                {
                    if (inputEndedFrame >= 0 && inputEndedFrame >= Time.frameCount - 1) return true;
                    foreach (var row in rows)
                        if (row.ValueField != null && row.ValueField.isFocused) return true;
                    return false;
                }
            }
            Vector2Int? hoverSize;
            int hoverItem = -1;
            string shownRatio;
            float ratioChangedAt = -10, tickAt = -10;
            // frame = 지금 보이는 테두리(크기가 부드럽게 따라감), targetFrame = 고른·마우스를 올린 비율의 테두리.
            Rect frame, targetFrame;
            Vector2 frameSize = -Vector2.one, frameVelocity;
            const float FrameSeconds = .16f;

            public OptionsUi(FrontendView view, RectTransform panel)
            {
                this.view = view; this.panel = panel;
                T Find<T>(string path) where T : Component
                {
                    var t = panel.Find(path);
                    if (t == null) throw new InvalidOperationException("Options_panel에 " + path + "이(가) 없습니다.");
                    return typeof(T) == typeof(RectTransform) ? (T)(Component)t : t.GetComponent<T>();
                }
                preview = Find<RectTransform>("Preview");
                string[] sides = { "Top", "Bottom", "Left", "Right" }, bandNames = { "Band_top", "Band_bottom", "Band_left", "Band_right" };
                for (int i = 0; i < 4; i++)
                {
                    bands[i] = Find<Image>("Preview/" + bandNames[i]);
                    lineSides[i] = Find<Image>("Preview/Frame_line/" + sides[i]);
                    ghostSides[i] = Find<Image>("Preview/Ghost/" + sides[i]);
                    cornerRects[i] = Find<RectTransform>("Preview/Corners/Corner_" + i);
                    cornerParts[i * 2] = Find<Image>("Preview/Corners/Corner_" + i + "/H");
                    cornerParts[i * 2 + 1] = Find<Image>("Preview/Corners/Corner_" + i + "/V");
                }
                veil = Find<Image>("Preview/Frame_veil");
                frameView = Find<RawImage>("Preview/Frame_clip/Frame_view");
                frameClip = Find<RectTransform>("Preview/Frame_clip");
                ghost = Find<RectTransform>("Preview/Ghost"); ghostLabel = Find<Text>("Preview/Ghost/Label");
                frameLine = Find<RectTransform>("Preview/Frame_line"); corners = Find<RectTransform>("Preview/Corners");
                ratioLabel = Find<Text>("Preview/Ratio_label");
                title = Find<Text>("Title");
                list = Find<RectTransform>("List"); content = Find<RectTransform>("List/Content"); scroll = list.GetComponent<ScrollRect>();
                scrollbar = Find<RectTransform>("Scrollbar"); thumb = Find<RectTransform>("Scrollbar/Thumb");
                blocker = Find<Button>("Popover_blocker");
                popover = Find<RectTransform>("Popover"); popoverImage = popover.GetComponent<Image>();
                itemTemplate = Find<RectTransform>("Popover/Item_template");
                applyBar = Find<RectTransform>("Apply_bar");
                info = Find<Text>("Apply_bar/Info"); infoTitle = Find<Text>("Apply_bar/Info_title");
                cancel = Find<Button>("Apply_bar/Cancel"); cancelLabel = Find<Text>("Apply_bar/Cancel/Label");
                apply = Find<Button>("Apply_bar/Apply"); applyImage = apply.GetComponent<Image>(); applyLabel = Find<Text>("Apply_bar/Apply/Label");
                progress = Find<Image>("Apply_bar/Progress");
                listAlpha = Ensure<CanvasGroup>(list.gameObject); previewAlpha = Ensure<CanvasGroup>(preview.gameObject);

                for (int g = 0; g < 4; g++)
                {
                    var group = new Group
                    {
                        Name = Find<Text>("List/Content/" + GroupIds[g] + "/Name"),
                        Reset = Find<Button>("List/Content/" + GroupIds[g] + "/Reset"),
                        ResetLabel = Find<Text>("List/Content/" + GroupIds[g] + "/Reset/Label"),
                    };
                    var action = panel.Find("List/Content/" + GroupIds[g] + "/Play");
                    if (action != null)
                    {
                        var a = new HeaderButton { Button = action.GetComponent<Button>(), Back = action.GetComponent<Image>(),
                            Icon = action.Find("Icon").GetComponent<Image>(), Label = action.Find("Label").GetComponent<Text>() };
                        var actionHover = Ensure<FrontendHover>(action.gameObject);
                        actionHover.Hover = _ => a.Hovered = true; actionHover.Leave = () => a.Hovered = false;
                        group.Action = a;
                        int groupIndex = g;
                        FrontendButtonAudio.Bind(a.Button, Sfx.Count); // 미리듣기 소리만 재생한다.
                        Bind(a.Button, () =>
                        {
                            Close();
                            if (groupIndex == (int)OptionsGroup.Sound) view.motionPresenter.SfxPlayer.Play(Sfx.HitStrong);
                            else view.OptionsPreviewPlay?.Invoke();
                        });
                    }
                    int index = g;
                    Bind(group.Reset, () => { Close(); view.optionsSession?.ResetGroup((OptionsGroup)index); tickAt = Time.unscaledTime; });
                    groups[g] = group;
                }
                Row AddRow(OptionsRow id, string name)
                {
                    var rect = Find<RectTransform>("List/Content/" + name);
                    var row = new Row { Id = id, Rect = rect, Background = rect.GetComponent<Image>(), Label = rect.Find("Label").GetComponent<Text>() };
                    var hover = Ensure<FrontendHover>(rect.gameObject);
                    hover.Hover = _ => row.Hovered = true; hover.Leave = () => row.Hovered = false;
                    var field = rect.Find("Field");
                    if (field != null)
                    {
                        row.Field = field.GetComponent<Button>(); row.FieldImage = field.GetComponent<Image>();
                        row.Value = field.Find("Value").GetComponent<Text>(); row.Sub = field.Find("Sub").GetComponent<Text>(); row.Chevron = field.Find("Chevron").GetComponent<Image>();
                        Bind(row.Field, () => Toggle(id));
                    }
                    var levels = rect.Find("Levels");
                    if (levels != null)
                    {
                        row.LevelsBack = levels.GetComponent<Image>();
                        row.Levels = new Button[4]; row.LevelFill = new Image[4]; row.LevelLabel = new Text[4];
                        for (int i = 0; i < 4; i++)
                        {
                            var cell = levels.Find("Level_" + i);
                            row.Levels[i] = cell.GetComponent<Button>(); row.LevelFill[i] = cell.Find("Fill").GetComponent<Image>(); row.LevelLabel[i] = cell.Find("Label").GetComponent<Text>();
                            int level = i;
                            Bind(row.Levels[i], () =>
                            {
                                Close();
                                if (id == OptionsRow.Shake) view.optionsSession?.SetShake(level); else view.optionsSession?.SetFlash(level);
                                tickAt = Time.unscaledTime;
                            });
                        }
                    }
                    var gauge = rect.Find("Gauge");
                    if (gauge != null)
                    {
                        var blocks = new List<Image>();
                        for (Transform b; (b = gauge.Find("Block_" + blocks.Count)) != null;) blocks.Add(b.GetComponent<Image>());
                        row.Blocks = blocks.ToArray();
                        row.Gauge = (RectTransform)gauge;
                        row.GaugeHit = (RectTransform)gauge.Find("Hit");
                        var gaugeHover = Ensure<FrontendHover>(row.GaugeHit.gameObject);
                        gaugeHover.Hover = _ => row.GaugeHovered = true; gaugeHover.Leave = () => row.GaugeHovered = false;
                        var value = rect.Find("Value");
                        row.ValueField = value.GetComponent<InputField>(); row.ValueBox = value.GetComponent<Image>();
                        row.Note = row.ValueField.textComponent;
                        row.ValueField.onValidateInput = (text, index, ch) => char.IsDigit(ch) ? ch : '\0';
                        row.ValueField.onEndEdit.RemoveAllListeners();
                        row.ValueField.onEndEdit.AddListener(text =>
                        {
                            inputEndedFrame = Time.frameCount;
                            if (row.ValueField.wasCanceled || view.optionsSession == null) return;
                            if (int.TryParse(text, out int typed)) SetAudioLevel(row, view.optionsSession, Mathf.Clamp(typed, 0, 100) / 100f);
                        });
                    }
                    var note = rect.Find("Note");
                    if (note != null) row.Note = note.GetComponent<Text>();
                    rows.Add(row);
                    return row;
                }
                AddRow(OptionsRow.Language, "Row_language"); AddRow(OptionsRow.Mode, "Row_mode"); AddRow(OptionsRow.Resolution, "Row_resolution");
                AddRow(OptionsRow.Volume, "Row_volume"); AddRow(OptionsRow.MusicVolume, "Row_music");
                AddRow(OptionsRow.Shake, "Row_shake"); AddRow(OptionsRow.Flash, "Row_flash"); AddRow(OptionsRow.Keys, "Row_keys");
                Bind(blocker, Close);
                FrontendButtonAudio.Bind(blocker, Sfx.UiBack);
                FrontendButtonAudio.Bind(cancel, Sfx.UiBack);
                Bind(cancel, () => { var s = view.optionsSession; if (s == null) return; if (s.Confirming) s.Revert(); else s.CancelPending(); });
                Bind(apply, () => { var s = view.optionsSession; if (s == null) return; if (s.Confirming) s.Keep(); else s.ApplyDisplay(); });
                var popHover = Ensure<FrontendHover>(popover.gameObject);
                popHover.Leave = () => { hoverItem = -1; hoverSize = null; };
            }

            static T Ensure<T>(GameObject go) where T : Component => go.TryGetComponent<T>(out var c) ? c : go.AddComponent<T>();
            static void Bind(Button button, UnityEngine.Events.UnityAction action) { button.onClick.RemoveAllListeners(); button.onClick.AddListener(action); }

            public void Reset()
            {
                Close();
                scroll.verticalNormalizedPosition = 1;
                shownRatio = null; ratioChangedAt = -10; tickAt = -10;
                frameSize = -Vector2.one; frameVelocity = Vector2.zero;
                draggedGauge = null;
                foreach (var row in rows) { row.Hovered = false; row.GaugeHovered = false; row.WasEditing = false; }
            }

            public void Close()
            {
                Open = OptionsRow.None; hoverItem = -1; hoverSize = null;
                popover.gameObject.SetActive(false); blocker.gameObject.SetActive(false);
            }

            void Toggle(OptionsRow id)
            {
                if (Open == id) { Close(); return; }
                var session = view.optionsSession;
                if (session == null || (session.Confirming && id != OptionsRow.Language)) return;
                Close();
                Open = id;
                BuildItems(id, session);
                blocker.gameObject.SetActive(true); popover.gameObject.SetActive(true);
                blocker.transform.SetAsLastSibling(); popover.SetAsLastSibling();
            }

            void BuildItems(OptionsRow id, OptionsSession session)
            {
                foreach (var b in items) if (b != null) UnityEngine.Object.Destroy(b.gameObject);
                items.Clear(); itemSizes.Clear();
                var labels = new List<string>(); var subs = new List<string>();
                if (id == OptionsRow.Mode)
                {
                    foreach (var mode in session.DisplayModes) { labels.Add(ModeLabel(mode)); subs.Add(""); }
                }
                else if (id == OptionsRow.Language) foreach (var l in GameSettings.Languages) { labels.Add(l); subs.Add(""); }
                else
                {
                    // 화면 안에 들어가는 만큼만(큰 해상도부터). 지금 값은 꼭 넣는다.
                    var row = RowOf(id);
                    float top = -RowLocalBottom(row) + 8;
                    int fit = Mathf.Max(3, Mathf.FloorToInt((1040 - top - 16) / 48f));
                    foreach (var size in session.Resolutions)
                    {
                        if (itemSizes.Count >= fit - 1 && size != session.PendingSize) continue;
                        itemSizes.Add(size); labels.Add(size.x + " × " + size.y); subs.Add(GameSettings.RatioLabel(size.x, size.y));
                    }
                }
                for (int i = 0; i < labels.Count; i++)
                {
                    var copy = UnityEngine.Object.Instantiate(itemTemplate.gameObject, popover, false);
                    copy.name = "Item_" + i; copy.SetActive(true);
                    var rect = (RectTransform)copy.transform;
                    rect.anchoredPosition = new Vector2(8, -8 - i * 48);
                    var value = rect.Find("Value").GetComponent<Text>();
                    value.text = labels[i];
                    if (id == OptionsRow.Language && i >= 2) value.font = CjkFont(value.font);
                    else if (id == OptionsRow.Mode) value.font = Localization.FontFor(value.font, view.Theme, labels[i]);
                    rect.Find("Sub").GetComponent<Text>().text = subs[i];
                    var button = copy.GetComponent<Button>();
                    int index = i;
                    Bind(button, () => Pick(id, index));
                    var hover = Ensure<FrontendHover>(copy);
                    hover.Hover = _ => { hoverItem = index; hoverSize = id == OptionsRow.Resolution ? itemSizes[index] : (Vector2Int?)null; };
                    hover.Leave = () => { if (hoverItem == index) { hoverItem = -1; hoverSize = null; } };
                    items.Add(button);
                }
                popover.sizeDelta = new Vector2(popover.sizeDelta.x, labels.Count * 48 + 16);
            }

            static Font CjkFont(Font fallback)
            {
                if (cjkFont == null)
                    cjkFont = Font.CreateDynamicFontFromOSFont(new[] { "Yu Gothic UI", "Microsoft YaHei UI", "Meiryo", "Microsoft YaHei", "Malgun Gothic" }, 26);
                return cjkFont != null ? cjkFont : fallback;
            }

            void Pick(OptionsRow id, int index)
            {
                var session = view.optionsSession;
                if (session != null)
                {
                    if (id == OptionsRow.Mode) session.ChooseDisplayMode(session.DisplayModes[index]);
                    else if (id == OptionsRow.Language) session.SetLanguage(index);
                    else if (index < itemSizes.Count) session.ChooseSize(itemSizes[index]);
                }
                Close();
            }

            Row RowOf(OptionsRow id) { foreach (var r in rows) if (r.Id == id) return r; return null; }

            /// <summary>행 아래끝의 패널 좌표(위가 0, 아래로 음수).</summary>
            float RowLocalBottom(Row row)
            {
                var corners4 = new Vector3[4];
                (row.Field != null ? (RectTransform)row.Field.transform : row.Rect).GetWorldCorners(corners4);
                return panel.InverseTransformPoint(corners4[0]).y;
            }

            /// <summary>
            /// 미리보기 텍스처 크기: 보이는 해상도 그대로(세로 2160 넘으면 비율 유지 축소). 바깥 어둠 띠 같은 픽셀 단위 구도가
            /// 실제 그 해상도의 게임과 같아지도록 테두리 크기가 아니라 해상도 크기로 그린 뒤 줄여 보인다.
            /// </summary>
            public Vector2Int PreviewPixels()
            {
                var size = hoverSize ?? view.optionsSession.PendingSize;
                float scale = Mathf.Min(1f, 2160f / Mathf.Max(1, size.y));
                return new Vector2Int(Mathf.Clamp(Mathf.RoundToInt(size.x * scale), 16, 8192), Mathf.Clamp(Mathf.RoundToInt(size.y * scale), 16, 8192));
            }

            /// <summary>화면 좌표를 미리보기 그림(Frame_view) 안의 0~1 위치로(그림 밖이면 0~1 밖).</summary>
            public bool ScreenToPreview(Vector2 screen, out Vector2 viewport)
            {
                var rect = frameView.rectTransform;
                viewport = default;
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, screen, null, out var local)) return false;
                var r = rect.rect;
                viewport = new Vector2((local.x - r.xMin) / Mathf.Max(1f, r.width), (local.y - r.yMin) / Mathf.Max(1f, r.height));
                return true;
            }

            public void ShowTexture(Texture texture)
            {
                frameView.texture = texture;
                frameView.enabled = texture != null;
                Place(frameClip, frame);
                // 테두리 창 안에서 목표 비율 그림을 가운데에 둔다(창이 커지면 바깥은 바탕, 작아지면 잘린다).
                Place(frameView, new Rect(targetFrame.x - frame.x, targetFrame.y - frame.y, targetFrame.width, targetFrame.height));
            }

            static Rect FrameFor(Vector2Int size)
            {
                float r = size.y > 0 ? size.x / (float)size.y : 16f / 9f;
                float w = PreviewMax.x, h = w / r;
                if (h > PreviewMax.y) { h = PreviewMax.y; w = h * r; }
                return new Rect(PreviewCenter.x - w / 2, PreviewCenter.y - h / 2, w, h);
            }

            static void Place(Graphic g, Rect r) => Place(g.rectTransform, r);
            static void Place(RectTransform t, Rect r)
            {
                t.anchorMin = t.anchorMax = t.pivot = new Vector2(0, 1);
                t.localRotation = Quaternion.identity;
                t.anchoredPosition = new Vector2(r.x, -r.y); t.sizeDelta = new Vector2(r.width, r.height);
            }
            static void Outline(Image[] sides, Rect r, float width)
            {
                Place(sides[0], new Rect(r.x, r.y - width, r.width, width));
                Place(sides[1], new Rect(r.x, r.yMax, r.width, width));
                Place(sides[2], new Rect(r.x - width, r.y - width, width, r.height + 2 * width));
                Place(sides[3], new Rect(r.xMax, r.y - width, width, r.height + 2 * width));
            }

            public void Animate(float age)
            {
                var session = view.optionsSession;
                var settings = session.Settings;
                var yellow = view.playerColors[view.localSlot];
                var ink = view.ink;
                var white = view.Theme.white;
                var sub = view.Theme.placeholder;
                float now = Time.unscaledTime;

                // 등장: 목록과 미리보기가 짧게 밀려 들어온다(메뉴 버튼과 같은 감속).
                float entry = Out(Range(age, 0, .32f));
                listAlpha.alpha = entry; previewAlpha.alpha = 1;
                list.anchoredPosition = new Vector2(ListX + 60 * (1 - entry), -ListY);
                title.color = PaletteAsset.WithAlpha(white, entry);

                // 미리보기 테두리: 마우스를 올린 해상도 → 고른(적용 대기) 해상도 순서로 비율을 정한다.
                var shown = hoverSize ?? session.PendingSize;
                string ratio = GameSettings.RatioLabel(shown.x, shown.y);
                if (ratio != shownRatio) { if (shownRatio != null) ratioChangedAt = now; shownRatio = ratio; }
                targetFrame = FrameFor(shown);
                // 테두리 크기는 목표로 부드럽게(약 0.16초, 가운데 고정). 처음 열 때는 바로 맞춘다.
                if (frameSize.x < 0) { frameSize = targetFrame.size; frameVelocity = Vector2.zero; }
                frameSize = Vector2.SmoothDamp(frameSize, targetFrame.size, ref frameVelocity, FrameSeconds, Mathf.Infinity, Time.unscaledDeltaTime);
                if ((frameSize - targetFrame.size).sqrMagnitude < .01f) { frameSize = targetFrame.size; frameVelocity = Vector2.zero; }
                frame = new Rect(PreviewCenter.x - frameSize.x / 2, PreviewCenter.y - frameSize.y / 2, frameSize.x, frameSize.y);
                Place(veil, frame);
                veil.color = PaletteAsset.WithAlpha(view.Theme.background, view.MenuSpaceActive ? 1 - view.spaceSceneOpacity : 1);
                Place(bands[0], Rect.MinMaxRect(-4000, -4000, 5920, frame.y));
                Place(bands[1], Rect.MinMaxRect(-4000, frame.yMax, 5920, 5080));
                Place(bands[2], Rect.MinMaxRect(-4000, frame.y, frame.x, frame.yMax));
                Place(bands[3], Rect.MinMaxRect(frame.xMax, frame.y, 5920, frame.yMax));
                float sinceRatio = now - ratioChangedAt, sinceTick = now - tickAt;
                Outline(lineSides, frame, 2);
                foreach (var s in lineSides) s.color = PaletteAsset.WithAlpha(white, .35f);
                // 모서리는 테두리를 그대로 따라가고(비율 변화에 따로 튀지 않음), 값을 바꿀 때만 한 번 살짝 조였다 풀린다.
                float off = 12 * Mathf.Sin(Mathf.PI * Range(sinceTick, 0, .26f));
                for (int i = 0; i < 4; i++)
                {
                    bool right = i == 1 || i == 3, bottom = i >= 2;
                    float x = right ? frame.xMax + off : frame.x - off, y = bottom ? frame.yMax + off : frame.y - off;
                    Place(cornerParts[i * 2], new Rect(right ? x - 44 : x, bottom ? y - 5 : y, 44, 5));
                    Place(cornerParts[i * 2 + 1], new Rect(right ? x - 5 : x, bottom ? y - 44 : y, 5, 44));
                    cornerParts[i * 2].color = cornerParts[i * 2 + 1].color = white;
                }
                // 지금 비율(뒤에 남김): 마우스를 올린 비율이 다르거나, 고른 비율이 실제 창과 다를 때.
                Vector2Int? ghostSize = null;
                string currentRatio = GameSettings.RatioLabel(settings.DisplaySize.x, settings.DisplaySize.y);
                string pendingRatio = GameSettings.RatioLabel(session.PendingSize.x, session.PendingSize.y);
                if (hoverSize.HasValue && ratio != pendingRatio) ghostSize = session.PendingSize;
                else if (!hoverSize.HasValue && pendingRatio != currentRatio) ghostSize = settings.DisplaySize;
                ghost.gameObject.SetActive(ghostSize.HasValue);
                if (ghostSize.HasValue)
                {
                    var g = FrameFor(ghostSize.Value);
                    Outline(ghostSides, g, 2);
                    foreach (var s in ghostSides) s.color = PaletteAsset.WithAlpha(sub, .7f);
                    // 글자는 두 테두리와 모서리 표시보다 위(조여 들어오는 모서리와 겹치지 않게).
                    Place(ghostLabel, new Rect(g.xMax - 240, Mathf.Min(g.y, frame.y) - 76, 240, 32));
                    ghostLabel.text = Localization.F("지금 {0}", GameSettings.RatioLabel(ghostSize.Value.x, ghostSize.Value.y));
                }
                // 비율 글자: 경기 구도인 동안, 또는 비율이 막 바뀐 뒤 잠깐.
                float ratioAlpha = Open == OptionsRow.Resolution ? .9f : .9f * (1 - Range(sinceRatio, 1.2f, 1.6f));
                SetText(ratioLabel, shown.x + " × " + shown.y + "  <size=20><color=#" + ColorUtility.ToHtmlStringRGBA(PaletteAsset.WithAlpha(sub, ratioAlpha)) + ">" + ratio + "</color></size>");
                // 테두리 밖 왼쪽 위(장면의 선수·바닥을 가리지 않게). 오른쪽 위는 지금 비율 글자.
                Place(ratioLabel, new Rect(frame.x, Mathf.Min(frame.y, ghostSize.HasValue ? FrameFor(ghostSize.Value).y : frame.y) - 76, 400, 32));
                ratioLabel.color = PaletteAsset.WithAlpha(white, ratioAlpha);

                // 목록 행: 마우스가 올라간 행(펼친 행 포함)은 메인 메뉴와 같은 노랑 채움 + 진한 글자.
                foreach (var row in rows)
                {
                    bool disabled = row.Id == OptionsRow.Keys;
                    bool lit = !disabled && (row.Hovered || Open == row.Id) && (Open == OptionsRow.None || Open == row.Id);
                    row.Background.color = lit ? yellow : PaletteAsset.Transparent;
                    var fg = lit ? ink : white;
                    row.Label.color = disabled ? PaletteAsset.WithAlpha(white, .45f) : fg;
                    if (row.Field != null)
                    {
                        row.FieldImage.color = lit ? PaletteAsset.WithAlpha(ink, .14f) : view.Theme.input;
                        row.Value.color = fg; row.Chevron.color = fg;
                        row.Sub.color = lit ? PaletteAsset.WithAlpha(ink, .6f) : sub;
                        row.Chevron.rectTransform.localRotation = Quaternion.Euler(0, 0, Open == row.Id ? 0 : 180);
                        bool locked = session.Confirming && row.Id != OptionsRow.Language;
                        row.Field.interactable = !locked;
                        if (locked) row.Value.color = PaletteAsset.WithAlpha(fg, .45f);
                    }
                    switch (row.Id)
                    {
                        case OptionsRow.Mode: SetText(row.Value, ModeLabel(session.PendingMode)); SetText(row.Sub, ""); break;
                        case OptionsRow.Resolution:
                            SetText(row.Value, session.PendingSize.x + " × " + session.PendingSize.y);
                            SetText(row.Sub, pendingRatio); break;
                        case OptionsRow.Language:
                            SetText(row.Value, GameSettings.Languages[Mathf.Clamp(settings.Language, 0, GameSettings.Languages.Length - 1)]);
                            row.Value.font = settings.Language >= 2 ? CjkFont(view.Theme.textFont) : view.Theme.textFont;
                            SetText(row.Sub, ""); break;
                        case OptionsRow.Volume:
                        case OptionsRow.MusicVolume:
                            HandleGauge(row, session);
                            float audioLevel = AudioLevel(row, settings);
                            int volume = Mathf.RoundToInt(audioLevel * 100), filled = Mathf.RoundToInt(audioLevel * row.Blocks.Length);
                            int hoverLevel = row.GaugeHovered && draggedGauge == null ? LevelAt(row) : -1;
                            for (int i = 0; i < row.Blocks.Length; i++)
                            {
                                bool on = i < filled;
                                // 마우스가 가리키는 칸까지 옅게 미리 보여 준다(누르면 그만큼 채워진다).
                                bool hint = !on && i < hoverLevel;
                                row.Blocks[i].color = on ? (lit ? ink : yellow)
                                    : hint ? (lit ? PaletteAsset.WithAlpha(ink, .4f) : PaletteAsset.WithAlpha(yellow, .35f))
                                    : (lit ? PaletteAsset.WithAlpha(ink, .18f) : view.Theme.button);
                            }
                            // 숫자: 평소에는 값(0도 숫자 0), 누르면 입력칸(지금 값을 전부 선택).
                            bool editing = row.ValueField.isFocused;
                            if (editing && !row.WasEditing)
                            {
                                row.ValueField.text = volume.ToString();
                                row.ValueField.selectionAnchorPosition = 0; row.ValueField.selectionFocusPosition = row.ValueField.text.Length;
                            }
                            if (!editing && row.ValueField.text != volume.ToString()) row.ValueField.text = volume.ToString();
                            row.WasEditing = editing;
                            row.ValueBox.color = editing ? (lit ? PaletteAsset.WithAlpha(ink, .14f) : view.Theme.input) : PaletteAsset.Transparent;
                            row.Note.color = fg;
                            row.ValueField.selectionColor = PaletteAsset.WithAlpha(lit ? ink : yellow, .35f);
                            break;
                        case OptionsRow.Shake: case OptionsRow.Flash:
                            int level = row.Id == OptionsRow.Shake ? settings.ShakeLevel : settings.FlashLevel;
                            row.LevelsBack.color = lit ? PaletteAsset.WithAlpha(ink, .14f) : view.Theme.input;
                            for (int i = 0; i < 4; i++)
                            {
                                bool on = i == level;
                                row.LevelFill[i].color = on ? (lit ? ink : yellow) : PaletteAsset.Transparent;
                                row.LevelLabel[i].color = on ? (lit ? yellow : ink) : (lit ? PaletteAsset.WithAlpha(ink, .72f) : white);
                                row.LevelLabel[i].font = on ? view.Theme.boldFont : view.Theme.textFont;
                            }
                            break;
                        case OptionsRow.Keys: row.Note.color = PaletteAsset.WithAlpha(sub, .8f); break;
                    }
                }
                for (int g = 0; g < 4; g++)
                {
                    bool changed = session.GroupChanged((OptionsGroup)g);
                    groups[g].Reset.interactable = changed;
                    groups[g].ResetLabel.color = PaletteAsset.WithAlpha(white, changed ? .9f : .35f);
                    groups[g].Name.color = sub;
                    var a = groups[g].Action;
                    if (a != null)
                    {
                        // 장면이 다 열린 뒤에만 누를 수 있다. 마우스를 올리거나 켜진 미리보기는 메인 메뉴와 같은 노랑 채움.
                        bool ready = g == (int)OptionsGroup.Sound || (view.MenuSpaceActive && view.spaceSceneOpacity > .99f);
                        bool hot = ready && a.Hovered;
                        a.Button.interactable = ready;
                        a.Back.color = hot ? yellow : view.Theme.input;
                        a.Label.color = a.Icon.color = hot ? ink : PaletteAsset.WithAlpha(white, ready ? .9f : .35f);
                    }
                }
                // 펼침 목록: 행 바로 아래. 마우스가 올라간 항목은 한 단계 밝게, 지금 값은 노란 점.
                if (Open != OptionsRow.None)
                {
                    var row = RowOf(Open);
                    popover.anchoredPosition = new Vector2(ListX + ControlX + (list.anchoredPosition.x - ListX), RowLocalBottom(row) - 8);
                    popoverImage.color = PaletteAsset.FrontendDefaults.Button;
                    for (int i = 0; i < items.Count; i++)
                    {
                        bool current = Open == OptionsRow.Mode ? session.DisplayModes[i] == session.PendingMode
                            : Open == OptionsRow.Language ? i == settings.Language
                            : i < itemSizes.Count && itemSizes[i] == session.PendingSize;
                        items[i].image.color = i == hoverItem ? PaletteAsset.Scaled(PaletteAsset.FrontendDefaults.Button, 1.45f) : PaletteAsset.Transparent;
                        items[i].transform.Find("Mark").GetComponent<Image>().color = current ? yellow : PaletteAsset.Transparent;
                    }
                }
                // 스크롤 막대: 내용이 목록 영역보다 길 때만.
                float overflow = content.sizeDelta.y - list.sizeDelta.y;
                scrollbar.gameObject.SetActive(overflow > 1);
                if (overflow > 1)
                {
                    float ratioShown = list.sizeDelta.y / content.sizeDelta.y, h = scrollbar.sizeDelta.y * ratioShown;
                    thumb.sizeDelta = new Vector2(thumb.sizeDelta.x, h);
                    thumb.anchoredPosition = new Vector2(0, -(scrollbar.sizeDelta.y - h) * (1 - scroll.verticalNormalizedPosition));
                }
                // 적용 줄.
                bool pending = session.HasPending, confirming = session.Confirming;
                applyBar.gameObject.SetActive(pending || confirming);
                if (pending || confirming)
                {
                    infoTitle.gameObject.SetActive(confirming);
                    var p = session.PendingSize;
                    if (confirming)
                    {
                        SetText(info, Localization.F("/ {0}초 후 이전 화면", Mathf.Max(0, Mathf.CeilToInt(session.ConfirmLeft))));
                        info.rectTransform.anchoredPosition = new Vector2(164, 0);
                        SetText(cancelLabel, Localization.T("이전 화면")); SetText(applyLabel, Localization.T("유지"));
                        progress.gameObject.SetActive(true);
                        progress.rectTransform.sizeDelta = new Vector2(PreviewMax.x * Mathf.Clamp01(session.ConfirmLeft / OptionsSession.ConfirmSeconds), 3);
                        progress.color = PaletteAsset.WithAlpha(yellow, .7f);
                    }
                    else
                    {
                        string mode = session.PendingMode != settings.DisplayMode ? " / " + ModeLabel(session.PendingMode) : "";
                        SetText(info, Localization.F("{0} 적용 전", pendingRatio + " / " + p.x + " × " + p.y + mode));
                        info.rectTransform.anchoredPosition = Vector2.zero;
                        SetText(cancelLabel, Localization.T("취소")); SetText(applyLabel, Localization.T("적용"));
                        progress.gameObject.SetActive(false);
                    }
                    info.color = sub; infoTitle.color = white; cancelLabel.color = white;
                    applyImage.color = yellow; applyLabel.color = ink;
                }
            }

            static void SetText(Text text, string value) { if (text.text != value) text.text = value; }

            static string ModeLabel(FullScreenMode mode) => Localization.T(mode switch
            {
                FullScreenMode.ExclusiveFullScreen => "전체 화면",
                FullScreenMode.Windowed => "창 모드",
                _ => "테두리 없는 창"
            });

            static float AudioLevel(Row row, GameSettings settings) => row.Id == OptionsRow.MusicVolume ? settings.MusicVolume : settings.Volume;

            static void SetAudioLevel(Row row, OptionsSession session, float value)
            {
                if (row.Id == OptionsRow.MusicVolume) session.SetMusicVolume(value);
                else session.SetVolume(value);
            }

            /// <summary>마우스 가로 위치의 칸 단계(0~칸 수): 첫 칸 왼쪽은 0, 칸 사이는 왼쪽 칸.</summary>
            int LevelAt(Row row)
            {
                var mouse = UnityEngine.InputSystem.Mouse.current;
                if (mouse == null) return -1;
                RectTransformUtility.ScreenPointToLocalPointInRectangle(row.Gauge, mouse.position.ReadValue(), null, out var local);
                float x = local.x + row.Gauge.pivot.x * row.Gauge.rect.width;
                return x < 0 ? 0 : Mathf.Clamp(Mathf.FloorToInt(x / BlockPitch) + 1, 1, row.Blocks.Length);
            }

            /// <summary>
            /// 음량 칸 입력: 누르면 그 위치의 칸까지, 누른 채 끌면 따라가며(왼쪽 끝 밖까지 끌면 끔, 오른쪽 끝 밖이면 100).
            /// 저장은 OptionsSession이 잠깐 미뤄 한 번만 한다.
            /// </summary>
            void HandleGauge(Row row, OptionsSession session)
            {
                var mouse = UnityEngine.InputSystem.Mouse.current;
                if (mouse == null) return;
                int steps = row.Blocks.Length;
                if (draggedGauge == null && mouse.leftButton.wasPressedThisFrame && row.GaugeHovered && Open == OptionsRow.None
                    && RectTransformUtility.RectangleContainsScreenPoint(row.GaugeHit, mouse.position.ReadValue(), null)) draggedGauge = row;
                if (draggedGauge == row && mouse.leftButton.isPressed)
                {
                    int level = LevelAt(row);
                    if (level >= 0 && Mathf.Abs(level / (float)steps - AudioLevel(row, session.Settings)) > .001f) SetAudioLevel(row, session, level / (float)steps);
                }
                if (!mouse.leftButton.isPressed) draggedGauge = null;
            }
        }
    }
}
