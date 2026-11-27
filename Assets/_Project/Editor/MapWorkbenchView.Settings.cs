using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Knockbox.Game.Maps;
using Knockbox.Game.UI;
using UnityEngine;

namespace Knockbox.EditorTools
{
    public sealed partial class MapWorkbenchView
    {
        readonly Dictionary<string,string> form = new Dictionary<string,string>();
        List<(string message, Transform target)> issues;
        MapUsage formUsage;
        RewardRiseOrder riseOrder;
        static readonly string[] RiseLabels = { "자동 · 높이순", "1 → 2 → 3", "1 → 3 → 2", "2 → 1 → 3", "2 → 3 → 1", "3 → 1 → 2", "3 → 2 → 1" };
        MapPhysicalBoxPreset? formRole;
        Vector2 formScroll;
        float formContentHeight;
        string formError;
        bool gridSnap, boxSnap, footSnap;
        internal Action<Vector2> FocusPosition;
        MapAuthoring cardPreview;
        Renderer[] steleRenderers;
        bool previousMirror;
        int previousHover;
        CardPickEntrance entrancePreview;
        RewardStageSettings previewTiming;
        Vector3[] stoneOrigins;
        int[] stoneOrder;
        float playbackStart;
        internal bool PreviewLampOn { get; private set; } = true;
        internal float? PreviewFootHeight { get; private set; } = 0f;
        public bool RewardPreviewing => cardPreview != null;

        void StartCardPreview(MapWorkbenchSession session)
        {
            previewTiming = session.RewardTiming;
            try
            {
                previewTiming.loserDropAt = Decimal("선수 낙하 시작"); previewTiming.riseAt = Decimal("첫 비석 등장");
                previewTiming.riseStagger = Decimal("비석 사이 간격"); previewTiming.riseSeconds = Decimal("비석 상승 시간");
                previewTiming.lightOnDelay = Decimal("마지막 비석 후 점등"); previewTiming.riseOrder = riseOrder;
                if (!MapWorkbenchSession.ValidRewardTiming(previewTiming)) throw new ArgumentException("시점과 간격은 0 이상, 상승 시간은 0.15초 이상으로 입력하세요.");
            }
            catch (ArgumentException e) { formError = e.Message; return; }
            var a = session.Authoring;
            cardPreview = a;
            previousMirror = a.rewardPreviewMirror;
            previousHover = a.rewardPreviewHover;
            steleRenderers = a.RewardHandles().Select(h => h.GetComponent<Renderer>()).Where(r => r != null && r.enabled).ToArray();
            foreach (var r in steleRenderers) r.enabled = false;
            a.rewardPreviewMirror = false;
            a.rewardPreviewHover = -1;
            session.ShowThemeBackground(false);
            MapRewardPreview.Refresh(a, true);
            ResetPlayback();
        }

        void ResetPlayback()
        {
            entrancePreview = null;
            PreviewFootHeight = 0;
            PreviewLampOn = true;
        }

        void PlayEntrance()
        {
            MapRewardPreview.Refresh(cardPreview, true);
            var views = Enumerable.Range(0, MapRewardPreview.Count(cardPreview)).Select(i => MapRewardPreview.View(cardPreview, i)).ToArray();
            stoneOrigins = views.Select(v => v.transform.position).ToArray();
            float foot = cardPreview.rewardStand.position.x * (cardPreview.rewardPreviewMirror ? -1 : 1);
            stoneOrder = new int[views.Length];
            for (int i = 0; i < views.Length; i++)
                for (int j = 0; j < views.Length; j++)
                    if (i != j && CardPickLayout.RisesBefore(previewTiming.riseOrder, views[j].Height, Mathf.Abs(stoneOrigins[j].x - foot), j,
                        views[i].Height, Mathf.Abs(stoneOrigins[i].x - foot), i)) stoneOrder[i]++;
            entrancePreview = new CardPickEntrance(previewTiming);
            playbackStart = Time.realtimeSinceStartup;
        }

        void UpdateEntrance()
        {
            if (entrancePreview == null || Event.current.type != EventType.Repaint) return;
            float time = Time.realtimeSinceStartup - playbackStart;
            if (time >= entrancePreview.FinishedAt(stoneOrder.Length))
            { ResetPlayback(); MapRewardPreview.Refresh(cardPreview, true); return; }
            var color = cardPreview.palette.FighterBody(cardPreview.rewardPreviewMirror ? 1 : 0);
            PreviewFootHeight = entrancePreview.Loser(time, out float height, out _) ? height : (float?)null;
            PreviewLampOn = entrancePreview.Light(time, stoneOrder.Length, out _) > 0;
            for (int i = 0; i < stoneOrder.Length; i++)
            {
                var view = MapRewardPreview.View(cardPreview, i);
                var pose = entrancePreview.Monolith(time, stoneOrder[i], view.Height);
                view.transform.position = stoneOrigins[i] + new Vector3(pose.jitterX, pose.offsetY);
                view.SetEntrance(pose.energy, color, pose.contentFront);
                int option = cardPreview.rewardPreviewMirror ? stoneOrder.Length - 1 - i : i;
                int hover = PreviewLampOn ? cardPreview.rewardPreviewHover : -1;
                CardPickLayout.HoverTargets(option, hover, -1, hover >= 0, out float lit, out float silhouette);
                view.Present(lit, silhouette, false);
            }
        }

        internal void EndCardPreview()
        {
            if (cardPreview == null) return;
            MapRewardPreview.Clear(cardPreview);
            cardPreview.rewardPreviewMirror = previousMirror;
            cardPreview.rewardPreviewHover = previousHover;
            foreach (var r in steleRenderers) if (r != null) r.enabled = true;
            cardPreview = null;
            ResetPlayback();
            suppressedFrame = Time.frameCount;
        }

        void DrawCardPreview(MapWorkbenchSession session)
        {
            if (session.Usage != MapUsage.Reward || Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape)
            { EndCardPreview(); if (Event.current.isKey) Event.current.Use(); return; }
            Fill(new Rect(0, 0, Width, Mobile ? 88 : 52), Background);
            float w = Mobile ? (Width - 24) / 4 : Mathf.Min(80, (Width - 32) / 8);
            float x = 6;
            float y = 8;
            bool changed = false;
            for (int i = 0; i < 2; i++)
            {
                if (Button(new Rect(x, y, w, 30), i == 0 ? "P1 시점" : "P2 시점", selected: cardPreview.rewardPreviewMirror == (i == 1)))
                { cardPreview.rewardPreviewMirror = i == 1; changed = true; }
                x += w + 3;
            }
            if (Button(new Rect(x, y, w, 30), "등장 재생")) PlayEntrance();
            x += w + 3;
            if (Mobile) { x = 6; y = 48; }
            for (int i = -1; i < MapDefinition.RewardSteleCount; i++)
            {
                if (Button(new Rect(x, y, w, 30), i < 0 ? "모두 끄기" : (i + 1) + "번 점등", selected: cardPreview.rewardPreviewHover == i))
                { cardPreview.rewardPreviewHover = i; changed = true; }
                x += w + 3;
            }
            if (changed) { ResetPlayback(); MapRewardPreview.Refresh(cardPreview, true); }
            UpdateEntrance();
            if (Button(new Rect(Width - w - 6, 8, w, 30), "편집 복귀", primary: true)) EndCardPreview();
        }
        static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        static readonly MapUsage[] Purposes = { MapUsage.Match, MapUsage.Lobby, MapUsage.Reward, MapUsage.Results };
        static readonly string[] PurposeLabels = { "경기장", "로비", "모놀리스", "결과" };
        static readonly string[] RoleLabels = { "물리 상자", "긴 기둥", "연결 상자" };

        void Number(string key, float value) => form[key] = value.ToString("R", Invariant);
        float Decimal(string key)
        {
            if (float.TryParse(form[key], NumberStyles.Float, Invariant, out float n) && MapDefinition.Finite(n)) return n;
            throw new ArgumentException(key + "에 숫자를 입력하세요.");
        }
        int Integer(string key)
        {
            if (int.TryParse(form[key], NumberStyles.Integer, Invariant, out int n)) return n;
            throw new ArgumentException(key + "에 정수를 입력하세요.");
        }
        float? Optional(string key) => string.IsNullOrWhiteSpace(form[key]) ? null : Decimal(key);

        bool ApplyInfo(MapWorkbenchSession session) => session.SetMapInfo(form["맵 이름"], Integer("가로 칸"), Integer("세로 칸"), formUsage);

        void AfterFormChange(MapWorkbenchSession session, Func<bool> apply, Action next)
        {
            try { if (apply()) next(); else formError = session.Status; }
            catch (ArgumentException e) { formError = e.Message; }
        }

        bool ApplyRopeFields(MapWorkbenchSession s, MapRopeHandle rope) => s.SetRopeAnchors(rope, rope.Source,
            new Vector2(Decimal("시작 X"), Decimal("시작 Y")), rope.Target, new Vector2(Decimal("끝 X"), Decimal("끝 Y")));

        void OpenForm(Dialog next, MapWorkbenchSession s)
        {
            if (!ApplyFields(s)) return;
            ClearTool();
            dialog = next;
            GUI.FocusControl(null);
            form.Clear();
            formScroll = Vector2.zero;
            formContentHeight = 1;
            formError = "";
            var a = s.Authoring;
            switch (next)
            {
                case Dialog.NewMap:
                case Dialog.MapSettings:
                    formUsage = next == Dialog.MapSettings ? s.Usage : MapUsage.Match;
                    form["맵 이름"] = next == Dialog.MapSettings ? s.Title ?? "" : "";
                    if (next == Dialog.NewMap) TemplateSize();
                    else { Number("가로 칸", s.Columns); Number("세로 칸", s.Rows); }
                    break;
                case Dialog.Snap:
                    (gridSnap, boxSnap, footSnap) = (a.gridSnap, a.boxTopSnap, a.spawnEdgeSnap);
                    Number("격자 간격", a.gridStep); Number("밑면 스냅 거리", a.boxTopSnapDistance); Number("발 스냅 거리", a.spawnSnapDistance);
                    break;
                case Dialog.Stage:
                    if (s.Usage == MapUsage.Reward)
                    {
                        var r = s.RewardTiming;
                        riseOrder = r.riseOrder;
                        Number("선수 낙하 시작", r.loserDropAt); Number("첫 비석 등장", r.riseAt); Number("비석 사이 간격", r.riseStagger);
                        Number("비석 상승 시간", r.riseSeconds); Number("마지막 비석 후 점등", r.lightOnDelay);
                    }
                    else
                    {
                        var r = s.ResultTiming;
                        Number("시상대 상승 시작", r.podiumRumbleTick); Number("승자 낙하 시작", r.winnerDropTick); Number("패자 낙하 시작", r.loserDropTick);
                        Number("선수 낙하 시간", r.fighterFallTicks); Number("점수 낙하 시작", r.signDropTick); Number("조작 시작", r.unlockTick);
                    }
                    break;
                case Dialog.Bodies:
                    var bodies = s.SelectedBodies;
                    var roles = bodies.Select(b => b.Connector ? MapPhysicalBoxPreset.Connector : b.PlayerPassThrough ? MapPhysicalBoxPreset.TallPillar : MapPhysicalBoxPreset.Box).Distinct().ToArray();
                    formRole = roles.Length == 1 ? roles[0] : (MapPhysicalBoxPreset?)null;
                    void Shared(string key, IEnumerable<float> numbers)
                    {
                        var distinct = numbers.Distinct().Take(2).ToArray();
                        if (distinct.Length == 1) Number(key, distinct[0]); else form[key] = "";
                    }
                    Shared("질량", bodies.Select(b => b.Mass)); Shared("폭", bodies.Select(b => b.transform.localScale.x));
                    Shared("높이", bodies.Select(b => b.transform.localScale.y));
                    Shared("관통 감속 (%)", bodies.Where(b => b.Connector).Select(b => b.ConnectorSpeedLoss * 100));
                    break;
                case Dialog.Rope:
                    var rope = s.Selected.GetComponent<MapRopeHandle>();
                    var start = rope.SourceIsBody ? rope.SourceLocalAnchor : rope.Anchor;
                    Number("시작 X", start.x); Number("시작 Y", start.y); Number("끝 X", rope.LocalAnchor.x); Number("끝 Y", rope.LocalAnchor.y);
                    break;
                case Dialog.Check: issues = s.CheckPlacement(); break;
            }
        }

        void TemplateSize()
        {
            try
            {
                var template = MapWorkbenchLightDefaults.StageMap(formUsage);
                Number("가로 칸", template.Columns); Number("세로 칸", template.Rows);
                formError = "";
            }
            catch (Exception e) { formError = e.Message; Number("가로 칸", 36); Number("세로 칸", 20); }
        }

        void ShowSaveError(MapWorkbenchSession s)
        {
            OpenForm(Dialog.Check, s);
            if (issues == null || issues.Count == 0) { dialog = Dialog.Message; messageScroll = Vector2.zero; }
        }

        void DrawBodyActions(MapWorkbenchSession s, float y, float w)
        {
            var bodies = s.SelectedBodies;
            if (bodies.Length == 0 || bodies.Length != s.Selection.Count) return;
            if (Button(new Rect(16, y, w, 30), bodies.Length > 1 ? "상자 일괄 속성" : "상자 역할 · 속성")) OpenForm(Dialog.Bodies, s);
            if (s.Usage == MapUsage.Match && bodies.Length <= 2 && Button(new Rect(16, y + 36, w, 30),
                bodies.Length == 1 ? "윗면에 로프 달기" : "마주 보는 면 연결") && ApplyFields(s)) s.AutoConnect();
        }

        void DrawForm(MapWorkbenchSession s, float w, float h, Action frameAll)
        {
            var current = dialog;
            var wrap = new GUIStyle(text) { wordWrap = true, alignment = TextAnchor.MiddleLeft };
            var errorStyle = new GUIStyle(wrap);
            errorStyle.normal.textColor = new Color32(255, 184, 150, 255);
            float errorHeight = string.IsNullOrEmpty(formError) ? 0 : Mathf.Min(62, errorStyle.CalcHeight(new GUIContent(formError), w - 32) + 6);
            var area = new Rect(16, 50, w - 32, Mathf.Max(1, h - 108 - errorHeight));
            float inside = Mathf.Max(1, area.width - 18);
            float y = 0;
            formScroll = GUI.BeginScrollView(area, formScroll, new Rect(0, 0, inside, formContentHeight));
            void Note(string value)
            {
                float line = Mathf.Max(26, wrap.CalcHeight(new GUIContent(value), inside));
                Label(new Rect(0, y, inside, line), value, wrap);
                y += line + 8;
            }
            void Field(string key, int length = 24)
            {
                float label = Mathf.Min(160, inside * .52f);
                Label(new Rect(0, y, label - 4, 30), key, text);
                form[key] = TextField(new Rect(label, y, inside - label, 30), "workbench-form-" + key, form[key], length);
                y += 36;
            }
            void Toggle(string label, ref bool enabled)
            {
                if (Button(new Rect(0, y, inside, 30), label + (enabled ? " 켜짐" : " 꺼짐"), selected: enabled)) enabled = !enabled;
                y += 36;
            }
            bool Row(string label, bool active = true)
            {
                bool click = Button(new Rect(0, y, inside, 30), label, active);
                y += 36;
                return click;
            }
            void Close() { dialog = Dialog.None; suppressedFrame = Time.frameCount; GUI.FocusControl(null); localMessage = ""; }
            switch (current)
            {
                case Dialog.NewMap:
                case Dialog.MapSettings:
                    Field("맵 이름", 64);
                    float cell = (inside - 12) / 4;
                    for (int i = 0; i < Purposes.Length; i++)
                        if (Button(new Rect(i * (cell + 4), y, cell, 30), PurposeLabels[i], selected: formUsage == Purposes[i]))
                        { formUsage = Purposes[i]; if (current == Dialog.NewMap) TemplateSize(); }
                    y += 42;
                    Field("가로 칸"); Field("세로 칸");
                    if (current == Dialog.NewMap) Note("선택한 장면의 게임 배치에서 시작합니다. 첫 저장 때 별도 맵 파일을 만듭니다.");
                    else
                    {
                        if ((formUsage == MapUsage.Reward || formUsage == MapUsage.Results) && Row("장면 연출"))
                            AfterFormChange(s, () => ApplyInfo(s), () => OpenForm(Dialog.Stage, s));
                        if (Row("배치 검사")) AfterFormChange(s, () => ApplyInfo(s), () => OpenForm(Dialog.Check, s));
                    }
                    break;
                case Dialog.Snap:
                    Toggle("격자 스냅", ref gridSnap); Field("격자 간격");
                    Toggle("상자 밑면 스냅", ref boxSnap); Field("밑면 스냅 거리");
                    Toggle("선수 발 스냅", ref footSnap); Field("발 스냅 거리");
                    break;
                case Dialog.Stage:
                    if (s.Usage == MapUsage.Reward)
                    {
                        int count = s.Authoring.RewardHandles().Length;
                        if (Row($"비석 추가  ·  {count} / 3", count < MapDefinition.RewardSteleCount))
                        { if (!s.AddStele()) formError = s.Status; }
                        if (Row("카드 미리보기", count > 0)) StartCardPreview(s);
                        Note("등장 순서 · P1 시점에서 왼쪽부터 1, 2, 3번");
                        float optionWidth = (inside - 12) / 4;
                        for (int i = 0; i < RiseLabels.Length; i++)
                            if (Button(new Rect(i % 4 * (optionWidth + 4), y + i / 4 * 33, optionWidth, 29), RiseLabels[i], selected: (int)riseOrder == i)) riseOrder = (RewardRiseOrder)i;
                        y += 72;
                        Note("진입 연출 시간 (초)");
                        Field("선수 낙하 시작"); Field("첫 비석 등장"); Field("비석 사이 간격"); Field("비석 상승 시간"); Field("마지막 비석 후 점등");
                    }
                    else
                    {
                        var ground = s.Selected != null ? s.Selected.GetComponent<MapBoxHandle>() : null;
                        var podium = s.Authoring.terrainRoot.GetComponentsInChildren<MapBoxHandle>().FirstOrDefault(g => g.Id == s.Podium);
                        Note("시상대   " + (podium != null ? podium.name : "지정 안 됨"));
                        if (Row("선택 지형을 시상대로 지정", ground != null && ground.transform.parent == s.Authoring.terrainRoot)) s.SetPodium(ground);
                        if (Row("시상대 지정 해제", podium != null)) s.SetPodium(null);
                        Note("결과 진입 후 시점입니다. 60틱이 1초입니다.");
                        Field("시상대 상승 시작"); Field("승자 낙하 시작"); Field("패자 낙하 시작"); Field("선수 낙하 시간"); Field("점수 낙하 시작"); Field("조작 시작");
                    }
                    break;
                case Dialog.Bodies:
                    Note(s.Selection.Count > 1 ? "서로 다른 값은 빈칸입니다. 입력한 속성을 선택한 상자에 함께 적용합니다." : "역할을 바꿔도 현재 배치와 연결한 로프는 유지됩니다.");
                    float third = (inside - 8) / 3;
                    for (int i = 0; i < RoleLabels.Length; i++)
                        if (Button(new Rect(i * (third + 4), y, third, 30), RoleLabels[i], selected: formRole == (MapPhysicalBoxPreset)i,
                            controlName: "workbench-body-role-" + i)) formRole = (MapPhysicalBoxPreset)i;
                    y += 42;
                    Field("질량"); Field("폭"); Field("높이");
                    if (formRole == MapPhysicalBoxPreset.Connector || formRole == null) Field("관통 감속 (%)");
                    break;
                case Dialog.Rope:
                    var rope = s.Selected.GetComponent<MapRopeHandle>();
                    Note(rope.Source != null ? "시작 · " + MapWorkbenchSession.RopeBodyLabel(rope.Source) + " 중심 기준" : "시작 · 고정점의 맵 좌표");
                    Field("시작 X"); Field("시작 Y");
                    if (Row("시작점 교체")) AfterFormChange(s, () => ApplyRopeFields(s, rope), () => BeginRebind(s, rope, true));
                    Note(rope.Target != null ? "끝 · " + MapWorkbenchSession.RopeBodyLabel(rope.Target) + " 중심 기준" : "끝 · 상자를 지정하세요");
                    Field("끝 X"); Field("끝 Y");
                    if (Row("끝점 교체")) AfterFormChange(s, () => rope.Target == null || ApplyRopeFields(s, rope), () => BeginRebind(s, rope, false));
                    if (Row("끝점을 윗면 중앙으로", rope.Target != null)) AfterFormChange(s, () => ApplyRopeFields(s, rope) && s.AlignRope(rope, false), Close);
                    if (Row("양끝을 마주 보는 면으로", rope.Source != null && rope.Target != null)) AfterFormChange(s, () => s.AlignRope(rope, true), Close);
                    break;
                case Dialog.Check:
                    if (issues.Count == 0) Note("배치 검사를 통과했습니다.");
                    foreach (var issue in issues)
                    {
                        Note(issue.message);
                        if (issue.target == null || !Row("위치 보기 · " + issue.target.name)) continue;
                        s.Select(issue.target);
                        Vector2 point = issue.target.TryGetComponent<MapRopeHandle>(out var line) ? (line.Anchor + line.Connection) * .5f : (Vector2)issue.target.position;
                        FocusPosition?.Invoke(point);
                        sheet = Sheet.None;
                        Close();
                    }
                    break;
                case Dialog.DeleteSelection:
                    Note($"선택한 대상 {s.Selection.Count}개를 삭제할까요?");
                    Note($"함께 삭제되는 추가 로프 {s.AttachedRopeCount}개");
                    break;
            }
            GUI.EndScrollView();
            if (dialog != current) return;
            formContentHeight = Mathf.Max(1, y);
            if (errorHeight > 0) Label(new Rect(16, area.yMax + 2, w - 32, errorHeight), formError, errorStyle);
            string label = current == Dialog.NewMap ? "맵 만들기" : current == Dialog.Check ? "검사 완료" : current == Dialog.DeleteSelection ? "함께 삭제" : "적용";
            if (!Button(new Rect(w - 140, h - 48, 124, 32), label, primary: true)) return;
            try
            {
                bool ok;
                switch (current)
                {
                    case Dialog.NewMap: ok = s.CreateMap(formUsage, form["맵 이름"], Integer("가로 칸"), Integer("세로 칸")); break;
                    case Dialog.MapSettings: ok = ApplyInfo(s); break;
                    case Dialog.Snap: ok = s.SetSnapping(gridSnap, Decimal("격자 간격"), boxSnap, Decimal("밑면 스냅 거리"), footSnap, Decimal("발 스냅 거리")); break;
                    case Dialog.Stage when s.Usage == MapUsage.Reward:
                        ok = s.SetRewardTiming(Decimal("선수 낙하 시작"), Decimal("첫 비석 등장"), Decimal("비석 사이 간격"), Decimal("비석 상승 시간"), Decimal("마지막 비석 후 점등"), riseOrder); break;
                    case Dialog.Stage:
                        ok = s.SetResultsTiming(Integer("시상대 상승 시작"), Integer("승자 낙하 시작"), Integer("패자 낙하 시작"), Integer("선수 낙하 시간"), Integer("점수 낙하 시작"), Integer("조작 시작")); break;
                    case Dialog.Bodies:
                        ok = s.SetBodyProperties(formRole, Optional("질량"), formRole == null || formRole == MapPhysicalBoxPreset.Connector ? Optional("관통 감속 (%)") : null,
                            Optional("폭"), Optional("높이")); break;
                    case Dialog.Rope:
                        var rope = s.Selected.GetComponent<MapRopeHandle>();
                        ok = ApplyRopeFields(s, rope); break;
                    case Dialog.DeleteSelection: ok = s.DeleteSelection(true); break;
                    default: ok = true; break;
                }
                if (!ok) { formError = s.Status; return; }
                Close();
                if (current == Dialog.NewMap || current == Dialog.MapSettings) { sheet = Sheet.None; maps = null; frameAll?.Invoke(); }
            }
            catch (ArgumentException e) { formError = e.Message; }
        }
    }
}
