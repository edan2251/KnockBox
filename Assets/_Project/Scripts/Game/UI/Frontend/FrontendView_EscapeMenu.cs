using System;
using Knockbox.Presentation;
using Knockbox.Simulation;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using static Knockbox.Game.UI.FrontendWidgets;

namespace Knockbox.Game.UI
{
    // 기존 Frontend의 로컬 메뉴. 네트워크 상태·시간은 변경하지 않는다.
    // 연습(2026-12-09 QA 반영)에서도 같은 메뉴를 쓴다. 자유 연습은 "계속 / 나가기", 봇 대결은 "계속 / 항복 / 나가기"이고
    // 메뉴가 열린 동안 시간을 멈추는 것은 FrontendController가 한다(runner.Running). 연습의 나가기는 한 번에, 항복은 두 번 눌러 확인한다.
    public sealed partial class FrontendView
    {
        public enum EscapeMenuKind { Online, PracticeFree, PracticeDuel }

        public event Action Surrender, LeaveMatch;
        public bool EscapeMenuOpen { get; private set; }
        /// <summary>지금 열린(또는 마지막으로 연) 메뉴의 종류. 버튼 구성과 확인 방식이 달라진다.</summary>
        public EscapeMenuKind EscapeKind { get; private set; }
        /// <summary>항복 버튼을 보일지(봇 대결에서 항복할 수 없는 순간이면 숨긴다). FrontendController가 매 프레임 정한다.</summary>
        public bool EscapeCanSurrender { get; set; } = true;
        public bool EscapeInputBlocked => EscapeMenuOpen || Time.frameCount - escapeClosedFrame <= 1;
        int escapeClosedFrame = -10, escapeConfirm, escapeHovered = -1;
        float escapeFade, escapeOpenedAt;
        RectTransform escapeRoot;
        CanvasGroup escapeGroup;
        Button[] escapeButtons;
        Text escapeWarning, matchNotice;
        Image escapeBlocker;
        SpriteRenderer escapeDim;
        readonly SortingGroup[] escapeFighters = new SortingGroup[2];
        Vector2 escapePosition;
        bool escapePlaced, escapeLeft;

        public void SetEscapeMenu(bool open, EscapeMenuKind kind)
        {
            if (open && !EscapeMenuOpen) EscapeKind = kind;
            SetEscapeMenu(open);
        }

        public void SetEscapeMenu(bool open)
        {
            EnsureEscapeMenu();
            if (EscapeMenuOpen == open) return;
            EscapeMenuOpen = open;
            escapeConfirm = 0; escapeHovered = -1;
            if (open) { escapeOpenedAt = Time.unscaledTime; escapePlaced = false; }
            else escapeClosedFrame = Time.frameCount;
        }

        public bool PointerOverEscapeMenu() => EscapeInputBlocked || escapeHovered >= 0;

        void EnsureEscapeMenu()
        {
            if (escapeRoot != null) return;
            escapeBlocker = Image(stage, "Escape_input_blocker", new Rect(0, 0, 1920, 1080), PaletteAsset.Transparent);
            escapeBlocker.raycastTarget = true;
            escapeRoot = Centered(Rect(stage, "Escape_menu", 0, 0, 350, 210));
            escapeRoot.pivot = new Vector2(0, 1);
            escapeGroup = escapeRoot.gameObject.AddComponent<CanvasGroup>();
            escapeButtons = new Button[3];
            string[] labels = { "계속 [Esc]", "항복", "메인으로 나가기" };
            for (int i = 0; i < 3; i++)
            {
                int index = i;
                var button = FrontendWidgets.Button(escapeRoot, "Action_" + i, new Rect(0, i * 52, 350, 48),
                    labels[i], Theme, PaletteAsset.Transparent, Theme.white, () => PressEscapeItem(index), 27);
                if (i == 0) FrontendButtonAudio.Bind(button, Knockbox.Presentation.Sfx.UiBack);
                button.transition = Selectable.Transition.None;
                button.GetComponentInChildren<Text>().alignment = TextAnchor.MiddleLeft;
                var hover = button.gameObject.AddComponent<FrontendHover>();
                hover.Hover = _ => escapeHovered = index;
                hover.Leave = () => { if (escapeHovered == index) escapeHovered = -1; };
                escapeButtons[i] = button;
            }
            escapeWarning = Text(escapeRoot, "Confirmation", new Rect(0, -44, 350, 40), "", Theme.textFont, 19, Theme.white, TextAnchor.MiddleLeft);
            matchNotice = Text(stage, "Match_end_notice", new Rect(510, 145, 900, 48), "", Theme.boldFont, 27, Theme.white);
            matchNotice.supportRichText = false;
            ReadableOnDivider(matchNotice, 2);
            escapeDim = ShapeLibrary.Create(motionPresenter.transform, "Escape_arena_dim", motionPresenter.Shapes.Square,
                SortingLayers.UI, 100, PaletteAsset.Transparent);
            for (int p = 0; p < 2; p++)
            {
                escapeFighters[p] = motionPresenter.Fighter(p).gameObject.AddComponent<SortingGroup>();
                escapeFighters[p].sortingLayerName = SortingLayers.UI;
                escapeFighters[p].sortingOrder = 101;
                escapeFighters[p].enabled = false;
            }
            escapeDim.gameObject.SetActive(false);
            escapeBlocker.gameObject.SetActive(false);
            escapeRoot.gameObject.SetActive(false);
            matchNotice.gameObject.SetActive(false);
        }

        void PressEscapeItem(int index)
        {
            if (!EscapeMenuOpen) return;
            if (index == 0) { SetEscapeMenu(false); return; }
            if (index == 1 && !SurrenderShown) return;
            // 연습의 나가기는 기권패가 없어 한 번에 나간다(항복은 온라인과 같이 두 번 눌러 확인).
            bool confirm = EscapeKind == EscapeMenuKind.Online || index == 1;
            if (confirm && escapeConfirm != index) { escapeConfirm = index; return; }
            SetEscapeMenu(false);
            if (index == 1) Surrender?.Invoke(); else LeaveMatch?.Invoke();
        }

        bool SurrenderShown => EscapeKind == EscapeMenuKind.Online || EscapeKind == EscapeMenuKind.PracticeDuel && EscapeCanSurrender;

        // 캔버스 기준 위치. 우측 공간이 없으면 좌측, 최종 위치는 화면 안으로 제한한다.
        public static Vector2 EscapePosition(Vector2 head, Vector2 halfScreen, bool left, float width = 350, float height = 210)
        {
            float x = left ? head.x - width - 36 : head.x + 36;
            float y = head.y + 90;
            return new Vector2(Mathf.Clamp(x, -halfScreen.x + 24, halfScreen.x - width - 24),
                Mathf.Clamp(y, -halfScreen.y + height + 24, halfScreen.y - 68));
        }

        void PresentEscapeMenu()
        {
            bool hasWorld = motionRunner != null && motionRunner.FrontendWorld != null;
            float target = EscapeMenuOpen && hasWorld ? 1f : 0f;
            if (escapeFade != target)
            {
                escapeFade = Mathf.MoveTowards(escapeFade, target, Time.unscaledDeltaTime / .14f);
                if (motionPresenter && motionPresenter.AudioOutput)
                    motionPresenter.AudioOutput.EscapeMenuFocus = FrontendMotion.Smooth(escapeFade);
            }
            if (!hasWorld) return;
            var m = motionRunner.FrontendWorld.State.Match;
            if (escapeRoot == null && !m.Forfeited) return;
            EnsureEscapeMenu();
            bool showNotice = m.Forfeited && m.Phase == MatchPhase.KO && Screen == FrontendScreen.Hidden;
            matchNotice.gameObject.SetActive(showNotice);
            if (showNotice)
            {
                matchNotice.text = m.Departed ? Localization.T("상대가 나갔습니다 / 기권승") : Localization.F("{0} 항복", motionPresenter.PlayerName(m.ForfeitLoser));
                matchNotice.color = playerColors[m.RoundWinner];
            }
            bool visible = escapeFade > .001f;
            escapeRoot.gameObject.SetActive(visible);
            escapeBlocker.gameObject.SetActive(EscapeInputBlocked);
            escapeGroup.alpha = FrontendMotion.Smooth(escapeFade);
            escapeGroup.interactable = escapeGroup.blocksRaycasts = EscapeMenuOpen;
            escapeDim.gameObject.SetActive(visible);
            for (int p = 0; p < 2; p++) escapeFighters[p].enabled = visible && p == localSlot;
            motionPresenter.Hud.SetMenuFocus(localSlot, visible);
            if (!visible) return;
            var cam = Camera.main;
            if (cam == null) return;
            escapeDim.transform.position = new Vector3(cam.transform.position.x, cam.transform.position.y, 0);
            ShapeLibrary.SetSize(escapeDim, cam.orthographicSize * cam.aspect * 2.2f, cam.orthographicSize * 2.2f);
            escapeDim.color = PaletteAsset.WithAlpha(PaletteAsset.Black, .65f * FrontendMotion.Smooth(escapeFade));
            Vector2 head = ToStage(cam, motionPresenter.Fighter(localSlot).BodyCenter + Vector2.up * motionRunner.World.Config.HalfBody);
            var half = ((RectTransform)Canvas.transform).rect.size * .5f / stage.localScale.x;
            if (!escapePlaced || escapeHovered < 0)
            {
                escapeLeft = head.x + 386 > half.x - 24;
                escapePosition = EscapePosition(head, half, escapeLeft);
                escapePlaced = true;
            }
            float slide = 1 - FrontendMotion.Out(Mathf.Clamp01((Time.unscaledTime - escapeOpenedAt) / .18f));
            escapeRoot.anchoredPosition = escapePosition + Vector2.right * (escapeLeft ? 22 : -22) * slide;
            escapeWarning.text = Localization.T(escapeConfirm == 2 ? "지금 나가면 기권패로 처리됩니다" : escapeConfirm == 1 ? "이 경기를 항복할까요?" : "");
            bool online = EscapeKind == EscapeMenuKind.Online, surrender = SurrenderShown;
            for (int i = 0; i < 3; i++)
            {
                var button = escapeButtons[i];
                button.gameObject.SetActive((escapeConfirm == 0 || i == 0 || i == escapeConfirm) && (i != 1 || surrender));
                // 항복이 없으면 나가기가 항복 자리로 올라온다.
                int row = i == 2 && !surrender ? 1 : i;
                ((RectTransform)button.transform).anchoredPosition = new Vector2(0, -row * 52);
                button.GetComponentInChildren<Text>().text = Localization.T(i == 0 ? "계속 [Esc]" : i == 1 ? (escapeConfirm == 1 ? "항복 확인" : "항복")
                    : !online ? "나가기" : escapeConfirm == 2 ? "나가기 확인" : "메인으로 나가기");
                button.GetComponentInChildren<Text>().color = i == escapeHovered ? Color.Lerp(Theme.white, playerColors[localSlot], .6f) : Theme.white;
            }
        }

        void OnDisable()
        {
            if (escapeFade > 0f && motionPresenter && motionPresenter.AudioOutput)
                motionPresenter.AudioOutput.EscapeMenuFocus = 0f;
            escapeFade = 0f;
        }
    }
}
