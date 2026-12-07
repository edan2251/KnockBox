using Knockbox.Presentation;
using UnityEngine;
using UnityEngine.UI;

namespace Knockbox.Game.UI
{
    /// <summary>
    /// 로비의 머리 위 표시(2026-11-19): 선수 색 "P1"/"P2" 글자와 아래를 가리키는 작은 삼각형. 모놀리스 카드 선택의 "P1 선택 중" 표시
    /// (CardPickBanner)와 같은 글꼴·외곽선·삼각형 모양을 쓴다. 준비 전에는 삼각형 속이 비어 있고, 준비하면 한 번 톡 차오른다.
    /// 판정과 무관한 화면 전용 표시이며, 결과 공간의 준비 고리(ReadyMarkers)는 그대로 둔다.
    /// </summary>
    public sealed class LobbyHeadMarkers
    {
        const float CanvasUnitsPerWorld = 100f;
        const float HeadGap = .42f;
        const float PopSeconds = .26f;
        const float BobHeight = .05f, BobSeconds = 1.6f;
        static readonly Vector2 PointerSize = new Vector2(40, 30);

        readonly Transform[] roots = new Transform[2];
        readonly Text[] labels = new Text[2];
        // 2026-11-19 2차: 이름 위의 준비 상태 줄("[R] 준비"·"준비 전"·"준비 완료"). 눈이 가는 캐릭터 위에서 바로 읽히게 한다.
        readonly Text[] statuses = new Text[2];
        readonly RectTransform[] pointers = new RectTransform[2];
        readonly Image[] holes = new Image[2];
        readonly RectTransform[] fills = new RectTransform[2];
        readonly CanvasGroup[] groups = new CanvasGroup[2];
        readonly float[] changedAt = { -10f, -10f };
        readonly bool[] ready = new bool[2];
        readonly bool[] shown = new bool[2];
        // 닉네임(2026-11-21): 긴 이름은 이 폭(캔버스 단위)에 맞춰 줄인다. 머리 위 글자가 화면을 가로지르지 않게 한다.
        const float MaxLabelWidth = 340f;
        readonly string[] names = { "P1", "P2" };
        readonly float[] labelFit = { 1f, 1f };
        /// <summary>표시 전체 배율(2026-11-21: 메인 화면의 근접 구도에서 글자가 화면을 덮지 않게 줄인다). 기본 1.</summary>
        public float Scale { get; set; } = 1f;
        /// <summary>머리와 표시 사이에 더 띄우는 거리(월드 단위, 메인 화면의 근접 구도에서 캐릭터와 겹치지 않게). 기본 0.</summary>
        public float ExtraGap { get; set; }

        readonly FrontendTheme theme;
        readonly ShapeLibrary shapes;

        // 상태 줄 뒤의 점 세 개 물결(2026-12-07 연습 "준비 중"): 메인 로비 "상대를 기다리는 중"과 같은 방식(차례로 튀는 물결, 사인 양의 반쪽).
        const float DotSize = 11f, DotGap = 20f, DotLead = 14f, DotBounce = 10f, DotWaveSeconds = 1.1f;
        readonly Image[][] dots = new Image[2][];

        /// <summary>
        /// 머리 위 고르기 줄(2026-12-07 연습 봇 난이도): 상태 줄 자리에 "◀ 쉬움 보통 어려움 ▶", 그 위에 작은 조작 안내.
        /// 칸마다 제 색(Colors)이 있고, 고른 칸만 그 색으로 크게, 나머지는 흐린 회색이다(2026-12-07: 난이도 = 카드 등급색). 바꿀 때 고른 칸이 톡 커지고 그쪽 화살표가 밀려난다.
        /// </summary>
        public struct Choice
        {
            public string[] Options;
            public int Selected;
            public string Hint;
            /// <summary>칸마다 골랐을 때의 글자색(Options와 같은 순서). 화살표는 고른 칸의 색이다.</summary>
            public Color[] Colors;
            /// <summary>줄이 나타난 시각(Time.unscaledTime). 이때부터 톡 튀어나온다.</summary>
            public float Appear;
            /// <summary>마지막으로 고른 칸을 바꾼 시각(Time.unscaledTime)과 방향(−1 왼쪽, +1 오른쪽, 0 없음).</summary>
            public float ChangedAt;
            public int Step;
        }

        const float ChoiceFont = 44f, ChoiceGap = 34f, ArrowGap = 26f, ChoiceY = 112f, HintY = 168f;
        static readonly Vector2 ArrowSize = new Vector2(24, 20);
        readonly Choice?[] choices = new Choice?[2];
        readonly Text[][] choiceItems = new Text[2][];
        readonly Image[][] choiceArrows = new Image[2][];
        readonly Text[] choiceHints = new Text[2];
        readonly RectTransform[] choiceRows = new RectTransform[2];

        public LobbyHeadMarkers(Transform parent, ShapeLibrary shapes, PaletteAsset palette, FrontendTheme theme)
        {
            this.theme = theme;
            this.shapes = shapes;
            for (int p = 0; p < 2; p++)
            {
                var color = palette.FighterBody(p);
                var root = new GameObject("Lobby_head_marker_P" + (p + 1), typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(CanvasGroup));
                root.transform.SetParent(parent, false);
                var canvas = root.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.WorldSpace;
                canvas.sortingLayerName = SortingLayers.Fx;
                canvas.sortingOrder = 12;
                root.GetComponent<CanvasScaler>().dynamicPixelsPerUnit = 3;
                var rect = (RectTransform)root.transform;
                rect.sizeDelta = new Vector2(300, 160);
                rect.localScale = Vector3.one / CanvasUnitsPerWorld;
                roots[p] = root.transform;
                groups[p] = root.GetComponent<CanvasGroup>();
                groups[p].interactable = groups[p].blocksRaycasts = false;
                labels[p] = Label(root.transform, theme != null ? theme.titleFont : null, "P" + (p + 1), color);
                statuses[p] = Label(root.transform, theme != null ? theme.boldFont : null, "", PaletteAsset.Neutral);
                // 언어 글꼴은 글자 내용에 맞춰 자동(영문 이름·부호는 원래 글꼴, 2026-11-30).
                Localization.BindFont(labels[p], theme);
                Localization.BindFont(statuses[p], theme);
                statuses[p].fontSize = 46;
                Place(statuses[p].rectTransform, new Vector2(0, 112), new Vector2(360, 60));
                var pointer = new GameObject("Pointer", typeof(RectTransform)).GetComponent<RectTransform>();
                pointer.SetParent(root.transform, false);
                Place(pointer, new Vector2(0, -6), PointerSize);
                pointer.localRotation = Quaternion.Euler(0, 0, 180);
                pointers[p] = pointer;
                Triangle(pointer, "Edge", shapes.Triangle, color, Vector2.zero, PointerSize, true);
                // 속이 빈 삼각형: 같은 모양의 어두운 속을 안쪽에 둔다. 준비하면 선수 색 채움이 그 위로 차오른다.
                var inner = PointerSize * .52f;
                var innerAt = new Vector2(0, -PointerSize.y * .08f);
                holes[p] = Triangle(pointer, "Hollow", shapes.Triangle, PaletteAsset.MonolithDefaults.LabelOutline, innerAt, inner, false);
                fills[p] = Triangle(pointer, "Fill", shapes.Triangle, color, innerAt, inner, false).rectTransform;
                fills[p].localScale = Vector3.zero;
                root.SetActive(false);
            }
        }

        /// <param name="headTop">선수 몸 위쪽 끝(월드 좌표).</param>
        /// <param name="fade">0이면 보이지 않는다(로비 퇴장 시작에 빠르게 사라진다).</param>
        /// <param name="status">이름 위의 준비 상태 줄. 비우면 숨긴다.</param>
        /// <param name="statusDots">상태 줄 뒤에 점 세 개 물결을 붙인다(연습 "준비 중").</param>
        public void Render(bool visible, int fighter, Vector2 headTop, bool isReady, float fade, float now, string status = "", Color statusColor = default,
            bool statusDots = false)
        {
            var root = roots[fighter];
            bool on = visible && fade > .001f;
            if (root.gameObject.activeSelf != on) root.gameObject.SetActive(on);
            if (!on)
            {
                shown[fighter] = false;
                return;
            }
            if (!shown[fighter])
            {
                // 다시 보일 때(재합류·재등장)는 지금 상태로 바로 시작한다. 이전 준비의 톡 연출을 다시 틀지 않는다.
                shown[fighter] = true;
                ready[fighter] = isReady;
                changedAt[fighter] = -10f;
            }
            else if (isReady != ready[fighter])
            {
                ready[fighter] = isReady;
                changedAt[fighter] = now;
            }
            float t = Mathf.Clamp01((now - changedAt[fighter]) / PopSeconds);
            float fill = isReady ? FrontendMotion.OutBack(t, 2.4f) : 1f - FrontendMotion.Out(t);
            float pop = 1f + (isReady ? .32f : .1f) * Mathf.Sin(t * Mathf.PI);
            float bob = Mathf.Sin(now * Mathf.PI * 2f / BobSeconds + fighter * 1.7f) * BobHeight;
            root.position = new Vector3(headTop.x, headTop.y + (HeadGap + bob) * Scale + ExtraGap, root.position.z);
            root.localScale = Vector3.one / CanvasUnitsPerWorld * Scale;
            groups[fighter].alpha = fade;
            pointers[fighter].localScale = Vector3.one * pop;
            var line = statuses[fighter];
            var choice = choices[fighter];
            line.text = choice.HasValue ? "" : status ?? "";
            line.color = statusColor;
            line.rectTransform.localScale = Vector3.one * (1f + (isReady ? .18f : .06f) * Mathf.Sin(t * Mathf.PI));
            bool withDots = statusDots && !choice.HasValue && line.text.Length > 0;
            float dotsWidth = withDots ? DotLead + 2 * DotGap + DotSize : 0f;
            line.rectTransform.anchoredPosition = new Vector2(-dotsWidth * .5f, ChoiceY);
            RenderDots(fighter, withDots, line, statusColor, now);
            RenderChoice(fighter, choice, now);
            labels[fighter].rectTransform.anchoredPosition = new Vector2(0, 46);
            labels[fighter].rectTransform.localScale = Vector3.one * labelFit[fighter];
            fills[fighter].localScale = Vector3.one * Mathf.Max(0f, fill);
            holes[fighter].enabled = fill < .98f;
        }

        /// <summary>고르기 줄을 켜거나(값) 끈다(null). 켜져 있으면 상태 줄 대신 보인다.</summary>
        public void SetChoice(int fighter, Choice? choice) => choices[fighter] = choice;

        /// <summary>
        /// 화면 좌표가 고르기 줄의 어느 칸 위인지(칸 번호). 화살표는 그쪽 옆 칸(끝 칸의 화살표는 −1). 줄이 없거나 빗나가면 −1.
        /// </summary>
        public int HitChoice(int fighter, Vector2 screen, Camera camera)
        {
            var choice = choices[fighter];
            var items = choiceItems[fighter];
            if (!choice.HasValue || items == null || !roots[fighter].gameObject.activeInHierarchy || choiceRows[fighter] == null
                || !choiceRows[fighter].gameObject.activeSelf) return -1;
            for (int i = 0; i < items.Length; i++)
                if (items[i].gameObject.activeSelf && RectTransformUtility.RectangleContainsScreenPoint(items[i].rectTransform, screen, camera))
                    return i;
            int last = choice.Value.Options.Length - 1;
            for (int side = 0; side < 2; side++)
            {
                if (!RectTransformUtility.RectangleContainsScreenPoint(choiceArrows[fighter][side].rectTransform, screen, camera)) continue;
                int next = choice.Value.Selected + (side == 0 ? -1 : 1);
                // 끝 칸의 흐린 화살표는 아무것도 하지 않는다(고른 칸 클릭 = 확정과 헷갈리지 않게).
                return next < 0 || next > last ? -1 : next;
            }
            return -1;
        }

        void RenderDots(int fighter, bool on, Text line, Color color, float now)
        {
            if (dots[fighter] == null)
            {
                if (!on) return;
                dots[fighter] = new Image[3];
                for (int i = 0; i < 3; i++)
                {
                    var go = new GameObject("Status_dot_" + i, typeof(RectTransform), typeof(Image));
                    go.transform.SetParent(roots[fighter], false);
                    var image = go.GetComponent<Image>();
                    image.sprite = shapes != null ? shapes.Circle : null;
                    image.raycastTarget = false;
                    var edge = go.AddComponent<Outline>();
                    edge.effectColor = PaletteAsset.MonolithDefaults.LabelOutline;
                    edge.effectDistance = new Vector2(2, -2);
                    Place(image.rectTransform, Vector2.zero, Vector2.one * DotSize);
                    dots[fighter][i] = image;
                }
            }
            float right = line.rectTransform.anchoredPosition.x + line.preferredWidth * line.rectTransform.localScale.x * .5f;
            for (int i = 0; i < 3; i++)
            {
                var dot = dots[fighter][i];
                if (dot.gameObject.activeSelf != on) dot.gameObject.SetActive(on);
                if (!on) continue;
                // 점마다 차례로 늦게 튄다(사인 양의 반쪽만 써서 바닥에서 잠깐 쉰다).
                float hop = Mathf.Max(0f, Mathf.Sin(now / DotWaveSeconds * Mathf.PI * 2f - i * 1.1f));
                dot.rectTransform.anchoredPosition = new Vector2(right + DotLead + i * DotGap + DotSize * .5f, ChoiceY - 13f + hop * DotBounce);
                dot.color = PaletteAsset.WithAlpha(color, color.a * (.35f + .65f * hop));
            }
        }

        void RenderChoice(int fighter, Choice? value, float now)
        {
            if (!value.HasValue)
            {
                if (choiceRows[fighter] != null && choiceRows[fighter].gameObject.activeSelf) choiceRows[fighter].gameObject.SetActive(false);
                return;
            }
            var choice = value.Value;
            int count = choice.Options != null ? choice.Options.Length : 0;
            EnsureChoice(fighter, count);
            var row = choiceRows[fighter];
            if (!row.gameObject.activeSelf) row.gameObject.SetActive(true);
            float appear = Mathf.Clamp01((now - choice.Appear) / .26f);
            row.localScale = Vector3.one * Mathf.Max(0f, Mathf.Lerp(.55f, 1f, FrontendMotion.OutBack(appear, 2.2f)));
            row.GetComponent<CanvasGroup>().alpha = FrontendMotion.Out(appear * 1.6f);
            float pop = Mathf.Sin(Mathf.Clamp01((now - choice.ChangedAt) / .24f) * Mathf.PI);
            var items = choiceItems[fighter];
            var dim = PaletteAsset.WithAlpha(PaletteAsset.Scaled(PaletteAsset.Neutral, .92f), .5f);
            float total = 0f;
            for (int i = 0; i < items.Length; i++)
            {
                var item = items[i];
                bool on = i < count;
                if (item.gameObject.activeSelf != on) item.gameObject.SetActive(on);
                if (!on) continue;
                if (item.text != choice.Options[i]) item.text = choice.Options[i];
                bool selected = i == choice.Selected;
                float scale = selected ? 1.18f + .12f * pop : .9f;
                item.rectTransform.localScale = Vector3.one * scale;
                item.color = selected ? ItemColor(choice, i) : dim;
                item.rectTransform.sizeDelta = new Vector2(item.preferredWidth + ChoiceGap * .5f, ChoiceFont * 1.4f);
                total += item.preferredWidth * scale + (i > 0 ? ChoiceGap : 0f);
            }
            float x = -total * .5f;
            for (int i = 0; i < count; i++)
            {
                var item = items[i];
                float width = item.preferredWidth * item.rectTransform.localScale.x;
                item.rectTransform.anchoredPosition = new Vector2(x + width * .5f, 0f);
                x += width + ChoiceGap;
            }
            // 화살표: 끝 칸에서는 그쪽 화살표가 흐려진다. 바꾼 쪽 화살표가 바깥으로 잠깐 밀려난다.
            for (int side = 0; side < 2; side++)
            {
                var arrow = choiceArrows[fighter][side];
                int dir = side == 0 ? -1 : 1;
                float push = choice.Step == dir ? 10f * pop : 0f;
                arrow.rectTransform.anchoredPosition = new Vector2(dir * (total * .5f + ArrowGap + ArrowSize.y * .5f + push), 0f);
                bool end = side == 0 ? choice.Selected <= 0 : choice.Selected >= count - 1;
                arrow.color = end ? PaletteAsset.WithAlpha(dim, .2f) : PaletteAsset.WithAlpha(ItemColor(choice, choice.Selected), .9f);
            }
            var hint = choiceHints[fighter];
            if (hint.text != (choice.Hint ?? "")) hint.text = choice.Hint ?? "";
            hint.color = PaletteAsset.WithAlpha(PaletteAsset.Scaled(PaletteAsset.Neutral, .92f), .78f);
            hint.rectTransform.anchoredPosition = new Vector2(0f, HintY - ChoiceY);
        }

        static Color ItemColor(in Choice choice, int index) =>
            choice.Colors != null && index >= 0 && index < choice.Colors.Length ? choice.Colors[index] : PaletteAsset.Neutral;

        void EnsureChoice(int fighter, int count)
        {
            if (choiceRows[fighter] != null && choiceItems[fighter].Length >= count) return;
            if (choiceRows[fighter] != null) Object.Destroy(choiceRows[fighter].gameObject);
            var row = new GameObject("Choice_row", typeof(RectTransform), typeof(CanvasGroup)).GetComponent<RectTransform>();
            row.SetParent(roots[fighter], false);
            Place(row, new Vector2(0, ChoiceY), new Vector2(10, 10));
            var group = row.GetComponent<CanvasGroup>();
            group.interactable = group.blocksRaycasts = false;
            choiceRows[fighter] = row;
            var items = new Text[Mathf.Max(count, 3)];
            for (int i = 0; i < items.Length; i++)
            {
                items[i] = Label(row, theme != null ? theme.boldFont : null, "", PaletteAsset.Neutral);
                items[i].gameObject.name = "Choice_" + i;
                items[i].fontSize = (int)ChoiceFont;
                Localization.BindFont(items[i], theme);
                Place(items[i].rectTransform, Vector2.zero, new Vector2(200, ChoiceFont * 1.4f));
            }
            choiceItems[fighter] = items;
            var arrows = new Image[2];
            for (int side = 0; side < 2; side++)
            {
                var arrow = Triangle(row, side == 0 ? "Arrow_left" : "Arrow_right", shapes != null ? shapes.Triangle : null, PaletteAsset.Neutral,
                    Vector2.zero, ArrowSize, true);
                // 삼각형 모양은 위를 가리킨다. 왼쪽 화살표는 90도, 오른쪽은 −90도 돌린다.
                arrow.rectTransform.localRotation = Quaternion.Euler(0, 0, side == 0 ? 90 : -90);
                arrows[side] = arrow;
            }
            choiceArrows[fighter] = arrows;
            var hint = Label(row, theme != null ? theme.boldFont : null, "", PaletteAsset.Neutral);
            hint.gameObject.name = "Choice_hint";
            hint.fontSize = 28;
            Localization.BindFont(hint, theme);
            Place(hint.rectTransform, new Vector2(0, HintY - ChoiceY), new Vector2(400, 40));
            choiceHints[fighter] = hint;
        }

        /// <summary>머리 위 이름(닉네임, 없으면 P1/P2). 비우면 이름 글자만 숨기고 삼각형은 남는다(메인 화면에서 이름을 고치는 동안).</summary>
        public void SetName(int fighter, string name)
        {
            name ??= "";
            if (names[fighter] == name) return;
            names[fighter] = name;
            var label = labels[fighter];
            label.text = name;
            float width = name.Length == 0 ? 0f : label.preferredWidth;
            labelFit[fighter] = width > MaxLabelWidth ? MaxLabelWidth / width : 1f;
        }

        public void SetColor(int fighter, Color color)
        {
            labels[fighter].color = color;
            pointers[fighter].Find("Edge").GetComponent<Image>().color = color;
            fills[fighter].GetComponent<Image>().color = color;
        }

        /// <summary>
        /// 이름 글자의 월드 가운데와 크기(보이는 동안만). 메인 화면에서 이름 위에 누를 자리·입력칸을 겹치는 데 쓴다.
        /// 크기의 높이는 글꼴 크기 기준이라 글자가 없어도 입력칸 높이를 정할 수 있다.
        /// </summary>
        public bool TryGetLabel(int fighter, out Vector3 center, out Vector2 size, out float fontWorldHeight)
        {
            var label = labels[fighter];
            center = default; size = default; fontWorldHeight = 0f;
            if (!roots[fighter].gameObject.activeInHierarchy) return false;
            var rect = label.rectTransform;
            center = rect.TransformPoint(Vector3.zero);
            float scale = rect.parent.lossyScale.y; // 이름 맞춤 축소 전 글꼴 크기(입력칸은 원래 크기로 쓴다)
            fontWorldHeight = label.fontSize * scale;
            float width = names[fighter].Length == 0 ? 0f : label.preferredWidth * labelFit[fighter];
            size = new Vector2(width * rect.parent.lossyScale.x, label.fontSize * 1.2f * scale);
            return true;
        }

        public void Hide()
        {
            for (int p = 0; p < 2; p++) Render(false, p, Vector2.zero, false, 0, 0);
        }

        static Text Label(Transform parent, Font font, string value, Color color)
        {
            var go = new GameObject("Label", typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var text = go.GetComponent<Text>();
            text.font = font != null ? font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = 54;
            text.alignment = TextAnchor.MiddleCenter;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            text.text = value;
            text.color = color;
            var outline = go.AddComponent<Outline>();
            outline.effectColor = PaletteAsset.MonolithDefaults.LabelOutline;
            outline.effectDistance = new Vector2(3, -3);
            Place(text.rectTransform, new Vector2(0, 46), new Vector2(240, 70));
            return text;
        }

        static Image Triangle(Transform parent, string name, Sprite sprite, Color color, Vector2 at, Vector2 size, bool outline)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var image = go.GetComponent<Image>();
            image.sprite = sprite;
            image.color = color;
            image.raycastTarget = false;
            if (outline)
            {
                var edge = go.AddComponent<Outline>();
                edge.effectColor = PaletteAsset.MonolithDefaults.LabelOutline;
                edge.effectDistance = new Vector2(3, -3);
            }
            Place(image.rectTransform, at, size);
            return image;
        }

        static void Place(RectTransform rect, Vector2 center, Vector2 size)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
            rect.anchoredPosition = center;
            rect.sizeDelta = size;
        }
    }
}
