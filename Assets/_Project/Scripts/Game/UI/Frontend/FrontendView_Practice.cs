using System.Collections.Generic;
using System.Text.RegularExpressions;
using Knockbox.Presentation;
using Knockbox.Simulation;
using UnityEngine;
using UnityEngine.UI;
using static Knockbox.Game.UI.FrontendWidgets;
using static Knockbox.Game.UI.FrontendMotion;

namespace Knockbox.Game.UI
{
    /// <summary>
    /// 연습 모드 화면(2026-11-30 개편, 사용자 확정안). 런타임에 만들며 프리팹을 바꾸지 않는다. 시뮬레이션 상태는 읽기만 한다.
    /// - 왼쪽 위 체크리스트: 제목과 "[T] 맵 변경"(자유 연습에서만), 과제 줄(기술 이름·횟수, 아래 줄에 키·마우스 아이콘이 들어간 조작 안내),
    ///   아래에 "← [ , ]  ▪ ▪ ▪ ▪  [ . ] →" 진행도. 성공하면 횟수가 노랗게 튀고, 목표를 채우면 노란 띠가 한 번 지나가며 "2/2"가 노란색으로 남는다.
    ///   다른 기술을 쓰라는 부분(점프 중에·잡기 후 등)은 기술 이름 앞의 표시와 같은 청록 마름모·색으로 강조한다.
    /// - 위쪽 가운데: 로비와 같은 자리의 이름 줄("wombat / 나", 상대). 상대 이름은 자유 연습 동안 회색이고, 대결 시작 연출의 정점에서 P2 색이 된다.
    /// - 왼쪽 아래: 결과 공간과 같은 "[Esc] 나가기"(자유 연습에서만).
    /// 키 아이콘은 Kenney Input Prompts(CC0, docs/licenses/ASSET_RIGHTS.md)의 채움형이며 체크리스트 안에서만 쓴다.
    /// </summary>
    public sealed partial class FrontendView
    {
        /// <summary>연습 화면이 매 프레임 받는 값(FrontendController가 정한다).</summary>
        public struct PracticeHudState
        {
            /// <summary>연습 세션 중(자유 연습·대결). 거짓이면 모두 숨긴다.</summary>
            public bool Active;
            /// <summary>연습 자유 공간(맵 변경·이름 줄·Esc 안내를 보인다).</summary>
            public bool Free;
            /// <summary>체크리스트를 보일지(결과 공간·카드 선택에서는 숨긴다).</summary>
            public bool Checklist;
            public bool BotOn;
            public PracticeChecklist Progress;
            /// <summary>연습 세션(대결 시작 예약·연출 진행을 읽는다, 2026-12-02). 없으면 연출 없이 그린다.</summary>
            public PracticeSession Session;
        }

        const float ClPanelX = 40, ClPanelY = 40, ClBaseW = 420, ClHeaderH = 64, ClFooterH = 54, ClListPad = 6;
        const float ClNameH = 30, ClHintTop = 34, ClHintLine = 27, ClHintSidePad = 68, ClRowBottom = 10;
        const float ClFlipSeconds = .18f, ClSweepSeconds = .9f, ClTickPopSeconds = .3f;
        static Color ClFill => PaletteAsset.FrontendDefaults.PracticePanel;
        static Color ClEdge => PaletteAsset.FrontendDefaults.PracticeEdge;
        static Color ClDivider => PaletteAsset.FrontendDefaults.PracticeDivider;
        static Color ClSub => PaletteAsset.FrontendDefaults.PracticeSub;
        static Color ClDotIdle => PaletteAsset.FrontendDefaults.PracticeDotIdle;
        static Color ClDotClear => PaletteAsset.FrontendDefaults.PracticeDotClear;
        static readonly Regex ClToken = new Regex(@"\{([^}]*)\}");

        sealed class PracticeRow
        {
            public RectTransform Root;
            public Image Sweep;
            public Text Count;
            public float Height;
            public int Shown;
            /// <summary>마지막으로 오른 시각(그때마다 노란 띠가 한 번 지나간다).</summary>
            public float SweepAt = -10;
        }

        RectTransform practiceHud, clPanel, clList, clFooter;
        CanvasGroup practiceHudAlpha, clPanelAlpha, clListAlpha;
        Image clFillImage, clFooterLine;
        readonly Image[] clEdges = new Image[4];
        Text clTitle, clReset, practiceExitHint, practiceDoneBanner;
        /// <summary>"튜토리얼 완료" 배너가 보이는 시간(초): 튀어 오름 0.25, 머묾, 사라짐 0.4.</summary>
        const float DoneBannerSeconds = 2.2f;
        readonly Text[] practiceNames = new Text[2];
        readonly int[] practiceNameBase = new int[2];
        readonly Image[] clDots = new Image[PracticeChecklist.Pages.Length];
        readonly List<RectTransform> clPages = new List<RectTransform>();
        readonly List<List<PracticeRow>> clPageRows = new List<List<PracticeRow>>();
        List<PracticeRow> clRows = new List<PracticeRow>();
        readonly Dictionary<string, Texture2D> clIcons = new Dictionary<string, Texture2D>();
        PracticeHudState practiceState;
        // 접기(2026-11-30): 제목 줄만 남기고 목록·진행도를 접는다. 제목 줄을 누르거나 H 키.
        bool clCollapsed;
        float clCollapseAt = -10, clFullHeight = 300;
        Image clChevron;
        Text clCollapseKey;
        // 패널 너비(2026-11-30): 언어마다 가장 긴 제목 + [H] + "[T] 맵 변경"이 겹치지 않는 폭(최소 ClBaseW). 페이지마다 바뀌지 않는다.
        float clPanelW = ClBaseW;
        Image clHeaderLine;
        // 이번 접기·펴기의 시간. 처음 들어올 때는 맵이 다 올라온 뒤 조금 더 천천히 펼친다.
        float clFoldSeconds = ClCollapseSeconds;
        const float ClEntryOpenSeconds = .36f;
        // 연습에 들어와 맵이 다 구성되기를 기다리는 중(그동안 제목 줄만 보인다).
        bool clAwaitBuild;
        readonly float[] practiceNameFit = new float[2];
        const float ClCollapseSeconds = .22f;
        PracticeChecklist clShownProgress;
        int clShownPage = -1, clFlipDir;
        float clFlipAt = -10, practiceShownAt = -10;
        bool practiceShown;

        public void PracticeHud(in PracticeHudState state) => practiceState = state;

        void BuildPracticeHud()
        {
            if (practiceHud != null) return;
            practiceHud = Rect(stage, "Practice_hud", 0, 0, 1920, 1080);
            practiceHudAlpha = practiceHud.gameObject.AddComponent<CanvasGroup>();
            // 연습 화면은 단축키로만 다룬다. 패널 위에서도 마우스 클릭이 그대로 게임에 간다(2026-11-30).
            practiceHudAlpha.blocksRaycasts = false;
            practiceHudAlpha.interactable = false;

            // 체크리스트 패널(각진 상자: 반투명 바탕 + 1.5px 테두리 선 네 개). 테두리를 상자 전체 크기의 불투명 판으로 깔면
            // 바탕의 반투명이 그 판만 비쳐 실제로는 불투명해진다(2026-11-30 수정).
            clPanel = Rect(practiceHud, "Checklist", ClPanelX, ClPanelY, clPanelW, 300);
            clPanelAlpha = clPanel.gameObject.AddComponent<CanvasGroup>();
            clFillImage = Image(clPanel, "Fill", new Rect(0, 0, clPanelW, 300), ClFill);
            string[] edgeNames = { "Edge_top", "Edge_bottom", "Edge_left", "Edge_right" };
            for (int i = 0; i < clEdges.Length; i++) clEdges[i] = Image(clPanel, edgeNames[i], new Rect(0, 0, 1.5f, 1.5f), ClEdge);
            clTitle = Text(clPanel, "Title", new Rect(22, 0, 250, ClHeaderH), "", Theme.boldFont, 28, Theme.white, TextAnchor.MiddleLeft);
            clTitle.horizontalOverflow = HorizontalWrapMode.Overflow;
            clReset = Text(clPanel, "Map_change", new Rect(clPanelW - 22 - 190, 0, 190, ClHeaderH), "", Theme.textFont, 18, Theme.white, TextAnchor.MiddleRight);
            clReset.supportRichText = true;
            SetMapChangeLabel();
            // 접기 표시: 제목 뒤 삼각형 + [H](H 키로 접고 편다). 접힌 동안 아래 내용은 상자 밖으로 잘린다.
            clPanel.gameObject.AddComponent<RectMask2D>();
            clChevron = Image(clPanel, "Collapse_mark", new Rect(0, ClHeaderH * .5f - 5, 10, 10), ClSub, motionPresenter.Shapes.Triangle);
            clChevron.rectTransform.pivot = new Vector2(.5f, .5f);
            clCollapseKey = Text(clPanel, "Collapse_key", new Rect(0, 0, 40, ClHeaderH), "[H]", Theme.textFont, 15, ClSub, TextAnchor.MiddleLeft);
            clCollapseKey.horizontalOverflow = HorizontalWrapMode.Overflow;
            clHeaderLine = Image(clPanel, "Header_line", new Rect(0, ClHeaderH, clPanelW, 1.5f), ClDivider);
            clList = Rect(clPanel, "Tasks", 0, ClHeaderH, clPanelW, 10);
            clListAlpha = clList.gameObject.AddComponent<CanvasGroup>();
            clListAlpha.blocksRaycasts = false;
            clFooterLine = Image(clPanel, "Footer_line", new Rect(0, 0, clPanelW, 1.5f), ClDivider);
            clFooter = Rect(clPanel, "Progress", 0, 0, clPanelW, ClFooterH);
            BuildPracticeFooter();
            BuildPracticePages();

            for (int p = 0; p < 2; p++)
            {
                var label = points != null ? points.Label(p) : null;
                practiceNames[p] = Text(practiceHud, "P" + (p + 1) + "_practice_name", new Rect(0, 0, 65, 55), "",
                    label != null ? label.font : Theme.boldFont, label != null ? label.fontSize : 30, playerColors[p]);
                practiceNames[p].horizontalOverflow = HorizontalWrapMode.Overflow;
                practiceNames[p].rectTransform.pivot = new Vector2(.5f, .5f);
                if (label != null) practiceNames[p].rectTransform.sizeDelta = label.rectTransform.rect.size;
                ReadableRing(practiceNames[p], 2.5f);
            }
            // 불투명한 흰 글자(반투명 글자는 외곽선이 비쳐 탁해 보이고, 회색은 밝은 바닥 위에서 외곽선만 보인다).
            practiceExitHint = Text(practiceHud, "Practice_exit_hint", new Rect(44, 1006, 420, 44), "[Esc] 나가기", Theme.textFont, 26,
                Theme.white, TextAnchor.MiddleLeft);
            ReadableRing(practiceExitHint, 1.5f); // 8방향 고른 둘레(기본 외곽선은 가는 글꼴 사이로 번져 탁해 보인다).
            // "튜토리얼 완료"(2026-12-09 QA 반영): 모든 쪽을 처음 끝낸 순간 화면 위쪽 가운데에 잠깐 떠오른다.
            practiceDoneBanner = Text(practiceHud, "Tutorial_complete", new Rect(460, 190, 1000, 90), "", Theme.boldFont, 56,
                playerColors[0], TextAnchor.MiddleCenter);
            practiceDoneBanner.horizontalOverflow = HorizontalWrapMode.Overflow;
            practiceDoneBanner.rectTransform.pivot = new Vector2(.5f, .5f);
            ReadableRing(practiceDoneBanner, 2.5f);
            practiceDoneBanner.gameObject.SetActive(false);
            practiceHud.SetAsLastSibling();
            practiceHud.gameObject.SetActive(false);
        }

        /// <summary>"← [ , ]  ▪ ▪ ▪ ▪  [ . ] →": 키 안내만(누르는 단추가 아니다, 2026-11-30). 글자는 아이콘 없이 글자로.</summary>
        void BuildPracticeFooter()
        {
            const float dot = 9, gap = 10;
            int pages = PracticeChecklist.Pages.Length;
            float dotsW = pages * dot + (pages - 1) * gap;
            float mid = clPanelW * .5f;
            for (int i = 0; i < pages; i++)
                clDots[i] = Image(clFooter, "Page_" + (i + 1), new Rect(mid - dotsW * .5f + i * (dot + gap), (ClFooterH - dot) * .5f, dot, dot), ClDotIdle);
            for (int side = -1; side <= 1; side += 2)
            {
                float w = 92;
                float x = side < 0 ? mid - dotsW * .5f - 22 - w : mid + dotsW * .5f + 22;
                var hit = Rect(clFooter, side < 0 ? "Previous_page" : "Next_page", x, 4, w, ClFooterH - 8);
                // 화살표(줄기 + 머리)는 바깥쪽, 키 글자는 안쪽.
                float arrowX = side < 0 ? 2 : w - 2 - 20;
                Image(hit, "Arrow_shaft", new Rect(arrowX + (side < 0 ? 6 : 0), (ClFooterH - 8) * .5f - 1.25f, 14, 2.5f), ClSub);
                var head = Image(hit, "Arrow_head", new Rect(arrowX + (side < 0 ? 0 : 10), (ClFooterH - 8) * .5f - 5, 10, 10), ClSub,
                    motionPresenter != null ? motionPresenter.Shapes.Triangle : null);
                head.rectTransform.pivot = new Vector2(.5f, .5f);
                head.rectTransform.anchoredPosition += new Vector2(5, -5);
                head.rectTransform.localRotation = Quaternion.Euler(0, 0, side < 0 ? 90 : -90);
                var key = Text(hit, "Key", new Rect(side < 0 ? 28 : 0, 0, w - 28, ClFooterH - 8), side < 0 ? "[ , ]" : "[ . ]",
                    Theme.textFont, 17, ClSub, side < 0 ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight);
                key.horizontalOverflow = HorizontalWrapMode.Overflow;
            }
        }

        Texture2D PracticeIcon(string name)
        {
            if (clIcons.TryGetValue(name, out var tex)) return tex;
            tex = Resources.Load<Texture2D>("UI/InputPrompts/" + name);
            clIcons[name] = tex;
            return tex;
        }

        /// <summary>안내 토큰을 아이콘으로: 글자 키는 채움형 키캡, Space는 넓은 키, 마우스는 누를 버튼이 뚫린 그림. 128칸 그림의 실제 모양만 잘라 쓴다.</summary>
        bool PracticeKeyIcon(string token, out Texture2D tex, out UnityEngine.Rect uv, out Vector2 size)
        {
            uv = new UnityEngine.Rect(16 / 128f, 16 / 128f, 96 / 128f, 96 / 128f); size = new Vector2(22, 22); tex = null;
            switch (token)
            {
                case "LMB": case "RMB":
                    tex = PracticeIcon(token == "LMB" ? "mouse_left" : "mouse_right");
                    uv = new UnityEngine.Rect(30 / 128f, 1 - 108 / 128f, 68 / 128f, 88 / 128f); size = new Vector2(17, 22);
                    break;
                case "Space":
                    tex = PracticeIcon("keyboard_space");
                    uv = new UnityEngine.Rect(16 / 128f, 1 - 92 / 128f, 96 / 128f, 56 / 128f); size = new Vector2(38, 22);
                    break;
                default:
                    if (token.Length == 1) tex = PracticeIcon("keyboard_" + token.ToLowerInvariant());
                    break;
            }
            return tex != null;
        }

        /// <summary>조작 안내 한 줄을 단어·아이콘 단위로 흘려 놓는다(넘치면 다음 줄). 놓은 줄 수를 돌려준다.</summary>
        int LayoutPracticeHint(Transform parent, string hint, float left, float top)
        {
            float x = 0, y = 0;
            int lines = 1;
            void Place(RectTransform r, float w, float h)
            {
                if (x > 0 && x + w > (clPanelW - ClHintSidePad)) { x = 0; y += ClHintLine; lines++; }
                r.anchoredPosition = new Vector2(left + x, -(top + y + (ClHintLine - h) * .5f));
                r.sizeDelta = new Vector2(w, h);
                x += w;
            }
            float space = 5;
            int at = 0;
            foreach (Match m in ClToken.Matches(hint + "{}"))
            {
                string plain = hint.Substring(at, Mathf.Min(m.Index, hint.Length) - at);
                at = Mathf.Min(m.Index + m.Length, hint.Length);
                // 글자: 띄어쓰기마다 끊어 넘칠 때 줄을 바꾼다. 일본어·중국어는 띄어쓰기가 없어 글자 하나씩 끊는다.
                var words = Localization.WordSpaced ? plain.Split(' ') : CjkUnits(plain);
                for (int i = 0; i < words.Length; i++)
                {
                    bool cjk = !Localization.WordSpaced;
                    if (!cjk && i > 0) x += space;
                    if (words[i].Length == 0) { if (cjk) x += space; continue; }
                    var t = Text(parent, "Hint_text", new UnityEngine.Rect(0, 0, 10, ClHintLine), words[i], Theme.textFont, 16, ClSub, TextAnchor.MiddleLeft);
                    t.horizontalOverflow = HorizontalWrapMode.Overflow;
                    Localization.BindFont(t, Theme);
                    Place(t.rectTransform, t.preferredWidth, ClHintLine);
                }
                if (m.Groups[1].Value.Length == 0) break;
                string token = m.Groups[1].Value;
                if (token[0] == '@')
                {
                    // 다른 기술 강조: 기술 이름 앞의 표시와 같은 청록 마름모 + 같은 색 글자.
                    var group = Rect(parent, "Skill_ref", 0, 0, 10, ClHintLine);
                    var mark = Image(group, "Mark", new UnityEngine.Rect(1, ClHintLine * .5f - 2.5f, 5, 5), Energy());
                    mark.rectTransform.localRotation = Quaternion.Euler(0, 0, 45);
                    var t = Text(group, "Name", new UnityEngine.Rect(10, 0, 10, ClHintLine), token.Substring(1), Theme.boldFont, 16, Energy(), TextAnchor.MiddleLeft);
                    t.horizontalOverflow = HorizontalWrapMode.Overflow;
                    Localization.BindFont(t, Theme);
                    t.rectTransform.sizeDelta = new Vector2(t.preferredWidth, ClHintLine);
                    Place(group, 10 + t.preferredWidth, ClHintLine);
                }
                else if (PracticeKeyIcon(token, out var tex, out var uv, out var size))
                {
                    var r = Rect(parent, "Key_" + token, 0, 0, size.x, size.y);
                    var icon = r.gameObject.AddComponent<RawImage>();
                    icon.texture = tex; icon.uvRect = uv; icon.raycastTarget = false;
                    x += 1;
                    Place(r, size.x, size.y);
                    x += 3;
                }
                else
                {
                    var t = Text(parent, "Key_" + token, new UnityEngine.Rect(0, 0, 10, ClHintLine), "[" + token + "]", Theme.textFont, 16, Theme.white, TextAnchor.MiddleLeft);
                    Localization.BindFont(t, Theme);
                    Place(t.rectTransform, t.preferredWidth, ClHintLine);
                }
            }
            return lines;
        }

        Color Energy() => motionPresenter.Palette.energy;

        /// <summary>띄어쓰기 없는 글을 글자 하나씩(띄어쓰기는 빈 칸으로 남겨 간격이 된다).</summary>
        static string[] CjkUnits(string plain)
        {
            var units = new List<string>();
            foreach (char c in plain) units.Add(c == ' ' ? "" : c.ToString());
            return units.ToArray();
        }

        /// <summary>
        /// 네 페이지의 과제 줄을 처음에 모두 만들어 둔다(화면을 묶을 때 한 번). 페이지를 넘기면 그 페이지 묶음만 켠다(실행 중에 UI 오브젝트를 새로 만들지 않는다).
        /// </summary>
        void BuildPracticePages()
        {
            ResizePracticePanel();
            for (int page = 0; page < PracticeChecklist.Pages.Length; page++)
            {
                var root = Rect(clList, "Page_" + (page + 1), 0, 0, clPanelW, 10);
                var rows = new List<PracticeRow>();
                var tasks = PracticeChecklist.Pages[page].Tasks;
                float y = ClListPad;
                for (int t = 0; t < tasks.Length; t++)
                {
                    var row = new PracticeRow { Root = Rect(root, "Task_" + (t + 1), 0, y, clPanelW, 10) };
                    row.Sweep = Image(row.Root, "Success_sweep", new UnityEngine.Rect(8, 2, clPanelW - 16, 10), playerColors[0]);
                    var mark = Image(row.Root, "Skill_mark", new UnityEngine.Rect(22, ClNameH * .5f + 4 - 3.5f, 7, 7), Energy());
                    mark.rectTransform.localRotation = Quaternion.Euler(0, 0, 45);
                    var name = Text(row.Root, "Name", new UnityEngine.Rect(38, 4, 260, ClNameH), Localization.T(tasks[t].Name), Theme.boldFont, 21, Theme.white, TextAnchor.MiddleLeft);
                    name.horizontalOverflow = HorizontalWrapMode.Overflow;
                    row.Count = Text(row.Root, "Count", new UnityEngine.Rect(clPanelW - 22 - 70, 4, 70, ClNameH), "", Theme.boldFont, 18, ClSub, TextAnchor.MiddleRight);
                    row.Count.rectTransform.pivot = new Vector2(1, .5f);
                    row.Count.rectTransform.anchoredPosition = new Vector2(clPanelW - 22, -(4 + ClNameH * .5f));
                    int lines = LayoutPracticeHint(row.Root, Localization.T(tasks[t].Hint), 38, ClHintTop);
                    row.Height = ClHintTop + lines * ClHintLine + ClRowBottom;
                    row.Root.sizeDelta = new Vector2(clPanelW, row.Height);
                    row.Sweep.rectTransform.sizeDelta = new Vector2(clPanelW - 16, row.Height - 4);
                    row.Sweep.transform.SetAsFirstSibling();
                    rows.Add(row);
                    y += row.Height;
                }
                root.sizeDelta = new Vector2(clPanelW, y + ClListPad);
                root.gameObject.SetActive(false);
                clPages.Add(root);
                clPageRows.Add(rows);
            }
        }

        /// <summary>지금 페이지 묶음만 켜고 상자 높이를 그 페이지에 맞춘다. 줄의 표시 횟수는 지금 진행도로 맞춘다(연출 없이).</summary>
        void ShowPracticePage(PracticeChecklist progress)
        {
            int page = progress.CurrentPage;
            for (int i = 0; i < clPages.Count; i++) clPages[i].gameObject.SetActive(i == page);
            clRows = clPageRows[page];
            for (int t = 0; t < clRows.Count; t++) { clRows[t].Shown = progress.Count(page, t); clRows[t].SweepAt = -10; }
            clTitle.text = Localization.T(PracticeChecklist.Pages[page].Title);
            // 접기 표시는 제목 바로 뒤에 둔다(제목 길이가 페이지마다 다르다).
            float after = 22 + clTitle.preferredWidth + 14;
            clChevron.rectTransform.anchoredPosition = new Vector2(after + 5, -ClHeaderH * .5f);
            clCollapseKey.rectTransform.anchoredPosition = new Vector2(after + 16, 0);
            float listH = clPages[page].sizeDelta.y;
            clList.sizeDelta = new Vector2(clPanelW, listH);
            clFullHeight = ClHeaderH + listH + ClFooterH;
            clFooterLine.rectTransform.anchoredPosition = new Vector2(0, -(ClHeaderH + listH));
            clFooter.anchoredPosition = new Vector2((clPanelW - ClBaseW) * .5f, -(ClHeaderH + listH)); // 진행도 줄은 기본 폭으로 만들어 가운데에 둔다
        }

        void AnimatePracticeHud()
        {
            if (practiceHud == null) return;
            var s = practiceState;
            bool on = s.Active && s.Progress != null;
            if (on != practiceShown)
            {
                practiceShown = on; practiceShownAt = Time.unscaledTime;
                if (!on) clShownPage = -1;
                // 연습에 들어오면 제목 줄만 보인 채 밀려 들어오고, 맵이 다 구성된 뒤에 펼쳐진다(접어 둔 상태였으면 접힌 채).
                else if (!clCollapsed) { clAwaitBuild = true; clCollapseAt = float.MaxValue; clFoldSeconds = ClEntryOpenSeconds; }
            }
            practiceHud.gameObject.SetActive(on);
            if (!on) return;
            if (clAwaitBuild)
            {
                // 맵 구성 연출(PracticeBuildTicks)이 끝나면 펼친다. 대결로 넘어갔거나 그 사이 H를 눌렀으면 바로 그 상태로.
                var w = motionRunner.World;
                if (clCollapsed || !w.InPractice || w.State.Match.PhaseTick + motionRunner.RenderAlpha >= PracticeBuildTicks)
                {
                    clAwaitBuild = false;
                    if (!clCollapsed) clCollapseAt = Time.unscaledTime;
                }
            }
            float now = Time.unscaledTime;
            var progress = s.Progress;

            // 체크리스트: 들어올 때 왼쪽에서 살짝 밀려 들어온다. 결과 공간·카드 선택에서는 숨긴다.
            clPanel.gameObject.SetActive(s.Checklist);
            if (s.Checklist)
            {
                float enter = Out(Range(now - practiceShownAt, 0, .32f));
                clPanelAlpha.alpha = enter;
                clPanel.anchoredPosition = new Vector2(ClPanelX - 24 * (1 - enter), -ClPanelY);
                if (clShownPage != progress.CurrentPage || clShownProgress != progress)
                {
                    if (clShownProgress != progress) clShownPage = -1;
                    clShownProgress = progress;
                    clFlipDir = clShownPage < 0 ? 0 : (progress.CurrentPage - clShownPage + PracticeChecklist.Pages.Length) % PracticeChecklist.Pages.Length == 1 ? 1 : -1;
                    clShownPage = progress.CurrentPage;
                    clFlipAt = now;
                    ShowPracticePage(progress);
                }
                // 접기·펴기: 상자 높이가 제목 줄 높이와 전체 높이 사이를 부드럽게 오간다(내용은 상자 밖으로 잘림).
                float fold = Out(Range(now - clCollapseAt, 0, clFoldSeconds));
                float open = clCollapsed ? 1 - fold : fold;
                float total = Mathf.Lerp(ClHeaderH, clFullHeight, open);
                clPanel.sizeDelta = new Vector2(clPanelW, total);
                clFillImage.rectTransform.sizeDelta = new Vector2(clPanelW, total);
                PlaceEdges(total);
                clChevron.rectTransform.localRotation = Quaternion.Euler(0, 0, 180 * (1 - open));
                float flip = clFlipDir == 0 ? 1 : Out(Range(now - clFlipAt, 0, ClFlipSeconds));
                clListAlpha.alpha = flip;
                clList.anchoredPosition = new Vector2(14 * clFlipDir * (1 - flip), -ClHeaderH);
                clReset.gameObject.SetActive(s.Free);
                int page = progress.CurrentPage;
                for (int t = 0; t < clRows.Count; t++)
                {
                    var row = clRows[t];
                    int count = progress.Count(page, t);
                    var task = PracticeChecklist.Pages[page].Tasks[t];
                    bool done = progress.IsDone(page, t);
                    if (count != row.Shown)
                    {
                        row.Shown = count;
                        row.SweepAt = now;
                    }
                    row.Count.text = count + "/" + task.Target;
                    // 숫자는 목표를 다 채웠을 때만 노랗게 바뀌며 한 번 튄다.
                    float sinceSweep = now - row.SweepAt;
                    row.Count.color = done ? playerColors[0] : ClSub;
                    float pop = done && sinceSweep < ClTickPopSeconds ? 1 + .34f * Mathf.Sin(sinceSweep / ClTickPopSeconds * Mathf.PI) : 1;
                    row.Count.rectTransform.localScale = Vector3.one * pop;
                    // 오를 때마다(중간 횟수 포함): 노란 띠가 0.2초 동안 왼쪽에서 채워지고 0.9초 안에 사라진다.
                    float sweepIn = Out(Range(sinceSweep, 0, .2f));
                    float sweepAlpha = sinceSweep < ClSweepSeconds ? .24f * (1 - Smooth(Range(sinceSweep, .2f, ClSweepSeconds))) : 0;
                    row.Sweep.color = PaletteAsset.WithAlpha(playerColors[0], sweepAlpha);
                    row.Sweep.rectTransform.localScale = new Vector3(sweepIn, 1, 1);
                }
                for (int i = 0; i < clDots.Length; i++)
                    clDots[i].color = i == page ? playerColors[0] : progress.PageDone(i) ? ClDotClear : ClDotIdle;
            }

            // 위쪽 가운데 이름 줄(자유 연습): 로비의 상단 두 자리와 같은 위치·크기. 상대 이름은 회색 몸과 같이 회색이고,
            // 대결 시작 연출에서 다 물드는 순간(정점) P2 색으로 바뀐다(2026-12-02, 봇을 켜도 회색).
            // 대결 시작 연출에서는 로비 퇴장과 같은 박자로 두 이름이 좌우로 벌어지며 점수판 "P1"/"P2" 자리(1배 크기)에 멈추고,
            // 그 사이 점수판의 빈 세트·라운드 점이 드러난다(PresentPracticeEvolution → RenderLobbyReveal). 경기가 시작되면 점수판 이름이 이어 받는다.
            // 예약·연출 중에는 로비의 준비 완료처럼 "/ 나"를 떼어 점수판 이름과 같은 글자로 둔다.
            bool evolved = s.Session != null && s.Session.Evolved;
            bool leaving = s.Session != null && (s.Session.Evolving || s.Session.Preparing);
            float spread = s.Session != null && s.Session.Evolving ? Smooth(Range(s.Session.JumpTick, ExitApex - 2, ExitFallEnd - 2)) : 0;
            for (int p = 0; p < 2; p++)
            {
                var name = practiceNames[p];
                name.gameObject.SetActive(s.Free);
                if (!s.Free) continue;
                Vector2 target = ScoreLabelCenter(p);
                Vector2 start = target + Vector2.right * (p == 0 ? LobbySlotSpread : -LobbySlotSpread);
                name.rectTransform.anchoredPosition = Vector2.Lerp(start, target, spread);
                string text = p == localSlot && !leaving ? Localization.F("{0} / 나", motionPresenter.PlayerName(p)) : motionPresenter.PlayerName(p);
                if (name.text != text)
                {
                    name.text = text;
                    if (practiceNameBase[p] == 0) practiceNameBase[p] = name.fontSize;
                    practiceNameFit[p] = FrontendScoreView.FitFontSize(name, practiceNameBase[p], FrontendScoreView.MaxNameWidth);
                }
                // 1.3배는 글꼴 크기로 키운다(그려진 글자를 늘리면 흐려진다).
                SetCrispSize(name, practiceNameFit[p] * Mathf.Lerp(LobbyNameScale, 1, spread));
                name.color = p == localSlot || evolved ? playerColors[p] : MatchPresenter.InactiveNameColor;
            }
            // 난이도를 고르는 동안의 Esc는 고르기 취소라 나가기 안내를 숨긴다.
            practiceExitHint.gameObject.SetActive(s.Free && !(s.Session != null && (s.Session.Evolving || s.Session.Choosing)));
            float doneAge = s.Session != null && s.Session.CompletedAt >= 0 ? now - s.Session.CompletedAt : -1;
            bool banner = doneAge >= 0 && doneAge < DoneBannerSeconds;
            practiceDoneBanner.gameObject.SetActive(banner);
            if (banner)
            {
                practiceDoneBanner.text = Localization.T("튜토리얼 완료");
                float rise = Out(Range(doneAge, 0, .25f));
                float fade = 1 - Smooth(Range(doneAge, DoneBannerSeconds - .4f, DoneBannerSeconds));
                practiceDoneBanner.color = PaletteAsset.WithAlpha(playerColors[0], rise * fade);
                practiceDoneBanner.rectTransform.anchoredPosition = new Vector2(960, -235 + 18 * (1 - rise));
                practiceDoneBanner.rectTransform.localScale = Vector3.one * (1.25f - .25f * rise);
            }
        }

        // ── 대결 시작 연출: 더미가 봇으로 진화(2026-12-02, 2026-12-07 고르기 전에 진화) ─────────────────

        /// <summary>지난 프레임의 연출 시각(초, 연출이 없으면 −1). 한 번만 내는 효과(깨어남·차오름 소리·도약·정점)를 건너지 않게 잰다.</summary>
        float evolutionShownAge = -1;
        bool evolutionLooking;

        /// <summary>
        /// 연습 대결로 나가는 도약(판정 위치는 그대로, 그림에만 더한다). 난이도를 확정한 뒤(상대는 이미 봇으로 진화함)
        /// 로비 퇴장과 같은 도약(PoseExitJump, 두 선수 함께) → 낙하 후반부터 연습 맵이 빠진다.
        /// 낙하가 끝나면 세션이 준비 비트를 보내고 기존 경기 재구성·카운트다운이 이어진다. 그동안 두 선수는 서로를 본다.
        /// </summary>
        void PresentPracticeEvolution(SimWorld w, PracticeSession session)
        {
            float age = session.IntroAge, jump = session.JumpTick;
            float beforeJump = evolutionShownAge < 0 ? float.NegativeInfinity : evolutionShownAge;
            evolutionShownAge = age;
            var dummy = motionPresenter.Fighter(1);
            var player = motionPresenter.Fighter(0);
            // 머리 위 표시는 시작하자마자 빠르게 사라진다.
            motionPresenter.LobbyMarkerFade = 1 - Out(Range(age, 0, .15f));
            // 무대는 그대로 두다가 낙하 후반(로비와 같은 42틱)부터 빠진다.
            float leave = Range(jump, LobbySceneLeaveStart, PracticeSession.JumpTotalTicks);
            motionPresenter.PresentFrontendStage(leave, false, 1 - Smooth(leave), 1, 1, 0, false,
                RoundLight(MatchPhase.KO, true, 1f, leave), false, false);
            motionPresenter.Background.SetRoundLightPulse(-1);
            // 조준선·체력 막대는 숨기고(조작 없음), 뛰기 전까지는 바닥 그림자를 그대로 둔다(뛰면 PoseExitJump가 숨긴다).
            if (jump < PracticeSession.JumpSquashTicks) motionPresenter.ShowFighterShadows();
            // 서로를 본다(깨어난 더미는 P1을, P1은 더미를).
            player.LookTarget = dummy.BodyCenter;
            dummy.LookTarget = player.BodyCenter;
            evolutionLooking = true;
            PoseExitJump(w, jump, -1);
            // 점수판의 빈 세트·라운드 점이 로비 퇴장과 같은 박자로 드러난다(이름은 연습 이름 줄이 그 자리로 옮겨 맡는다).
            points.RenderLobbyReveal(Range(jump, ExitApex + 4, ExitFallEnd + 8));
            if (beforeJump * 60f < PracticeSession.JumpSquashTicks && jump >= PracticeSession.JumpSquashTicks)
                for (int k = 0; k < 2; k++)
                {
                    var f = w.State.GetFighter(k);
                    motionPresenter.PresentDisplayEvent(new SimEvent(w.State.Tick, SimEventType.Jump, k, f.Position, new Vec2(0, 12f), 0f));
                }
        }

        /// <summary>진화의 제자리 점프 높이(칸).</summary>
        const float MorphHopHeight = 2.2f;
        /// <summary>지난 프레임의 제자리 점프 박자(한 번만 내는 점프·번쩍임·착지 효과를 건너지 않게). 진화 중이 아니면 NaN.</summary>
        float morphShownTick = float.NaN;

        /// <summary>
        /// 난이도 고르기 전의 진화(2026-12-07 사용자 요청: 고르기 전에 봇으로 진화를 마치고 뛰어서 팡 터지는 것까지). 자유 연습·결과 공간 모두.
        /// 깨어남은 화면(ApplyPracticeLook)이 몸을 출렁이고, 여기서는 차오를수록 잘게 떨림 → 제자리 점프(눌림·튀어 오름) →
        /// 정점에서 번쩍임·P2 색 고리·파편 → 착지(먼지·소리, 살짝 눌림)를 그린다. 판정 위치는 그대로다. session이 없거나 고르는 중이 아니면 끝낸다.
        /// </summary>
        void PresentPracticeMorph(SimWorld w, PracticeSession session)
        {
            if (session == null || !session.Choosing)
            {
                morphShownTick = float.NaN;
                return;
            }
            float hop = session.HopTick;
            float before = float.IsNaN(morphShownTick) ? (hop < PracticeSession.HopSquashTicks ? float.NegativeInfinity : hop) : morphShownTick;
            morphShownTick = hop;
            bool Crossed(float at) => before < at && hop >= at;
            if (hop < 0)
            {
                // 점프 전: 차오를수록 몸이 잘게 떨린다(색이 차오르는 힘을 참는 느낌).
                float charge = session.MorphCharge, t = Time.unscaledTime;
                float amplitude = .035f * charge * charge;
                motionPresenter.OffsetFighterVisual(1, new Vector2(Mathf.Sin(t * 83f) * amplitude, Mathf.Sin(t * 61f) * amplitude * .35f));
                return;
            }
            float squashEnd = PracticeSession.HopSquashTicks, apex = PracticeSession.HopApexTicks;
            float land = PracticeSession.HopLandTicks, end = PracticeSession.HopEndTicks;
            float squash = Range(hop, 0, squashEnd), rise = Range(hop, squashEnd, apex), fall = Range(hop, apex, land), settle = Range(hop, land, end);
            float y = hop < squashEnd ? 0 : hop < apex ? MorphHopHeight * Out(rise) : hop < land ? MorphHopHeight * (1 - In(fall)) : 0;
            float stretch = hop < squashEnd ? -.16f * Out(squash) : hop < apex ? .14f * (1 - rise) : hop < land ? .08f * fall
                : -.12f * Mathf.Sin(settle * Mathf.PI);
            motionPresenter.ScaleFighterVisual(1, 1 - stretch * .7f, 1 + stretch, w.Config.HalfBody);
            motionPresenter.OffsetFighterVisual(1, y);
            var f = w.State.Fighter1;
            if (Crossed(squashEnd))
                motionPresenter.PresentDisplayEvent(new SimEvent(w.State.Tick, SimEventType.Jump, 1, f.Position, new Vec2(0, 12f), 0f));
            if (Crossed(apex))
                motionPresenter.PresentEvolveBurst(1, motionPresenter.Palette.p2Body);
            if (Crossed(land))
                motionPresenter.PresentDisplayEvent(new SimEvent(w.State.Tick, SimEventType.Land, 1, f.Position, Vec2.Zero, 18f));
        }

        /// <summary>연출이 끝나면(대결 시작·취소) 표시 전용 시선을 돌려놓는다.</summary>
        void EndPracticeEvolution()
        {
            evolutionShownAge = -1;
            if (!evolutionLooking) return;
            evolutionLooking = false;
            motionPresenter.Fighter(0).LookTarget = null;
            motionPresenter.Fighter(1).LookTarget = null;
        }

        /// <summary>체크리스트를 접거나 편다(H 키). 연습을 나갔다 와도 마지막 상태를 유지한다.</summary>
        public void TogglePracticeChecklist()
        {
            float now = Time.unscaledTime;
            // 움직이는 도중에 다시 누르면 지금 높이에서 되돌아간다.
            float progress = clAwaitBuild ? 0 : Range(now - clCollapseAt, 0, clFoldSeconds);
            clAwaitBuild = false;
            clCollapsed = !clCollapsed;
            clFoldSeconds = ClCollapseSeconds;
            clCollapseAt = progress < 1 ? now - (1 - progress) * ClCollapseSeconds : now;
        }

        /// <summary>
        /// 지금 언어의 네 페이지 제목 중 가장 긴 것으로 패널 너비를 정한다: 여백 + 제목 + 접기 표시·[H] + 간격 + "[T] 맵 변경" + 여백.
        /// 한국어는 기본 폭(420) 그대로다. 과제 줄 안내의 최대 너비도 이 폭을 따른다.
        /// </summary>
        void ResizePracticePanel()
        {
            string shown = clTitle.text;
            float title = 0;
            foreach (var page in PracticeChecklist.Pages)
            {
                clTitle.text = Localization.T(page.Title);
                title = Mathf.Max(title, clTitle.preferredWidth);
            }
            clTitle.text = shown;
            SetMapChangeLabel();
            float need = 22 + title + 14 + 16 + clCollapseKey.preferredWidth + 28 + clReset.preferredWidth + 22;
            clPanelW = Mathf.Max(ClBaseW, Mathf.Ceil(need));
            var reset = clReset.rectTransform;
            reset.sizeDelta = new Vector2(Mathf.Max(190, clReset.preferredWidth), reset.sizeDelta.y);
            reset.anchoredPosition = new Vector2(clPanelW - 22 - reset.sizeDelta.x, reset.anchoredPosition.y);
            clHeaderLine.rectTransform.sizeDelta = new Vector2(clPanelW, clHeaderLine.rectTransform.sizeDelta.y);
            clFooterLine.rectTransform.sizeDelta = new Vector2(clPanelW, clFooterLine.rectTransform.sizeDelta.y);
            clList.sizeDelta = new Vector2(clPanelW, clList.sizeDelta.y);
        }

        /// <summary>테두리 선 네 개를 상자 높이에 맞춘다.</summary>
        void PlaceEdges(float height)
        {
            const float t = 1.5f;
            Place(clEdges[0], 0, 0, clPanelW, t);
            Place(clEdges[1], 0, height - t, clPanelW, t);
            Place(clEdges[2], 0, 0, t, height);
            Place(clEdges[3], clPanelW - t, 0, t, height);
            static void Place(Image image, float x, float y, float w, float h)
            {
                image.rectTransform.anchoredPosition = new Vector2(x, -y);
                image.rectTransform.sizeDelta = new Vector2(w, h);
            }
        }

        /// <summary>
        /// 밝고 어두운 바탕 위에서 읽히는 글자 둘레(8방향, <see cref="TextRingOutline"/>). 기본 Outline(대각선 4방향)은 두께 2~3px에서
        /// 굵은 글자의 모서리가 계단처럼 깨져 보인다(2026-11-30 상단 이름).
        /// </summary>
        void ReadableRing(Text text, float width)
        {
            var ring = text.gameObject.AddComponent<TextRingOutline>();
            ring.effectColor = Theme.background;
            ring.Width = width;
        }

        public bool PracticeChecklistCollapsed => clCollapsed;

        /// <summary>
        /// 글자를 원하는 크기(소수)로 선명하게: 가까운 정수 글꼴 크기로 그리고 남는 차이만 확대한다.
        /// 그려진 글자를 크게 늘리면(localScale) 글자 그림이 흐려진다(2026-11-30 상단 이름 흐림).
        /// </summary>
        static void SetCrispSize(Text text, float size, float extraScale = 1f)
        {
            int whole = Mathf.Max(1, Mathf.RoundToInt(size));
            if (text.fontSize != whole) text.fontSize = whole;
            text.rectTransform.localScale = Vector3.one * (size / whole * extraScale);
        }

    }
}
