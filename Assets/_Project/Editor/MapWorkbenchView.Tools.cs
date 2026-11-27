using System;
using System.Collections.Generic;
using Knockbox.Game.Maps;
using Knockbox.Simulation;
using UnityEditor;
using UnityEngine;

namespace Knockbox.EditorTools
{
    public sealed partial class MapWorkbenchView
    {
        MapDefinition toolMap;
        Vector2? ropeStart;
        MapPhysicalBoxHandle ropeSource;
        readonly List<MapPhysicalBoxHandle> ropeHits = new List<MapPhysicalBoxHandle>();
        readonly List<MapPhysicalBoxHandle> ropeChoices = new List<MapPhysicalBoxHandle>();
        Vector2? overlapPoint;
        int overlapIndex;
        bool fixedPoint;
        MapRopeHandle rebindRope;
        bool rebindStart;
        internal MapBoxHandle CutTarget { get; private set; }
        internal Vector2? CutFirst { get; private set; }
        internal Vector2? CutSecond { get; private set; }
        internal Vector2[] Kept { get; private set; }
        internal Vector2[] Removed { get; private set; }
        bool keepLeft = true;
        internal bool Cutting => tool == Tool.Cut;
        internal bool Connecting => tool == Tool.Rope;
        internal Vector2? RopeStart => ropeStart;
        internal bool HasRopeChoice => overlapPoint.HasValue;

        string ToolHint => Connecting ? (HasRopeChoice ? "같은 위치에 상자가 여러 개 있습니다. 연결할 상자를 골라 주세요."
            : rebindRope != null ? "기존 로프를 연결할 상자나 고정점 위치를 클릭하세요."
            : ropeStart.HasValue && ropeSource == null ? "끝점으로 물리 상자·긴 기둥·연결 상자를 클릭하세요."
            : "두 점을 클릭하거나 시작점에서 끝점까지 드래그하세요. 지형과 빈 곳은 고정점입니다.")
            : !Cutting ? null : CutTarget == null ? "자를 지형이나 비석을 클릭하세요." : !CutFirst.HasValue ? "도형 경계의 첫 점을 클릭하세요."
            : !CutSecond.HasValue ? "자를 선의 두 번째 경계점을 클릭하세요." : "실선 부분을 남기고 빗금 부분을 잘라냅니다.";
        bool HasToolBar => (Cutting || Connecting) && dialog == Dialog.None && (!Compact || sheet == Sheet.None);
        Rect ToolBar => new Rect(CanvasRect.x + 6, CanvasRect.y + 6, Mathf.Max(1, Mathf.Min(368, CanvasRect.width - 12)), 38);

        void ChooseTool(Tool selectedTool, MapWorkbenchSession session)
        {
            ClearTool();
            tool = selectedTool;
            toolMap = session.Authoring.definition;
            if (Connecting)
            {
                bool hasBody = session.Authoring.physicsRoot != null
                    && session.Authoring.physicsRoot.GetComponentInChildren<MapPhysicalBoxHandle>() != null;
                localMessage = hasBody ? null : "이 맵에는 연결할 상자가 없습니다. 배치 도구에서 물리 상자·긴 기둥·연결 상자 중 하나를 먼저 놓으세요.";
            }
            if (Cutting && session.Selected != null && session.Selected.TryGetComponent<MapBoxHandle>(out var box) && box.Kind == TerrainKind.Solid)
                CutTarget = box;
        }

        void ClearTool()
        {
            tool = Tool.Select;
            showLightPresets = false;
            toolMap = null;
            ropeSource = null;
            rebindRope = null;
            ropeStart = null;
            fixedPoint = false;
            overlapPoint = null;
            ropeChoices.Clear();
            CutTarget = null;
            ResetCutPoints();
            localMessage = "";
        }

        void ResetCutPoints()
        {
            CutFirst = CutSecond = null;
            Kept = Removed = null;
            keepLeft = true;
        }

        internal MapPhysicalBoxHandle PreviewRopePoint(MapWorkbenchSession session, Vector2 world, float tolerance,
            out Vector2 point, out string label)
        {
            session.RopeBodiesAt(world, tolerance * .5f, ropeSource, ropeHits);
            var body = fixedPoint || ropeHits.Count == 0 ? null : ropeHits[0];
            if (HasRopeChoice) { world = overlapPoint.Value; body = ropeChoices[overlapIndex]; }
            point = session.RopePoint(body, world);
            label = body == null ? (ropeStart.HasValue && ropeSource == null ? "물리 상자를 선택하세요" : "고정점")
                : body == ropeSource ? "다른 상자를 선택하세요" : MapWorkbenchSession.RopeBodyLabel(body);
            if (!HasRopeChoice && !fixedPoint && ropeHits.Count > 1) label = "상자 " + ropeHits.Count + "개 겹침 · 클릭해 선택";
            return body;
        }

        void ChooseRopePoint(MapWorkbenchSession session, Vector2 world, float tolerance)
        {
            overlapPoint = null;
            ropeChoices.Clear();
            session.RopeBodiesAt(world, tolerance * .5f, ropeSource, ropeChoices);
            localMessage = "";
            if (!fixedPoint && ropeChoices.Count > 1)
            {
                overlapPoint = world;
                overlapIndex = 0;
                return;
            }
            AcceptRopePoint(session, fixedPoint || ropeChoices.Count == 0 ? null : ropeChoices[0], world);
        }

        void AcceptRopePoint(MapWorkbenchSession session, MapPhysicalBoxHandle body, Vector2 world)
        {
            overlapPoint = null;
            ropeChoices.Clear();
            var point = session.RopePoint(body, world);
            if (rebindRope != null)
            {
                var r = rebindRope;
                var local = body != null ? point - (Vector2)body.transform.position : point;
                bool done;
                if (rebindStart) done = session.SetRopeAnchors(r, body, local, r.Target, r.LocalAnchor);
                else if (body != null) done = session.SetRopeAnchors(r, r.Source, r.Source != null ? r.SourceLocalAnchor : r.Anchor, body, local);
                else done = session.SetRopeAnchors(r, null, point, r.Source, r.SourceLocalAnchor);
                if (done) ClearTool(); else localMessage = session.Status;
                return;
            }
            if (!ropeStart.HasValue)
            {
                ropeSource = body;
                ropeStart = point;
                fixedPoint = false;
                localMessage = (body != null ? MapWorkbenchSession.RopeBodyLabel(body) : "고정점") + " 선택됨 · "
                    + (body != null ? "다른 상자나 고정점을 누르세요." : "연결할 물리 상자를 누르세요.");
                return;
            }
            if (session.ConnectRope(ropeSource, ropeStart.Value, body, point)) ClearTool();
            else localMessage = session.Status;
        }

        void BeginRebind(MapWorkbenchSession session, MapRopeHandle rope, bool start)
        {
            Escape();
            ChooseTool(Tool.Rope, session);
            rebindRope = rope;
            rebindStart = start;
            ropeSource = start ? rope.Target : rope.Source;
            sheet = Sheet.None;
            localMessage = ToolHint;
        }

        internal bool TryBoundaryPoint(MapAuthoring authoring, Vector2 world, float reach, out Vector2 nearest)
        {
            nearest = world;
            return CutTarget != null && MapTerrainCut.TryPickBoundary(CutTarget.Read(), world, reach,
                authoring.gridSnap, authoring.gridStep, out nearest);
        }

        void ChooseCutPoint(MapWorkbenchSession session, Vector2 world, float reach)
        {
            localMessage = "";
            if (CutTarget == null)
            {
                CutTarget = session.TerrainAt(world, solidOnly: true);
                if (CutTarget == null) { localMessage = "자를 고정 지형이나 비석 안쪽을 클릭하세요."; return; }
                session.Select(CutTarget.transform);
            }
            if (CutSecond.HasValue) return;
            if (!TryBoundaryPoint(session.Authoring, world, reach, out var point)) { localMessage = "도형의 테두리 가까이를 클릭하세요."; return; }
            if (!CutFirst.HasValue) { CutFirst = point; return; }
            CutSecond = point;
            PreviewCut();
        }

        void PreviewCut()
        {
            Kept = Removed = null;
            try
            {
                var shape = CutTarget.Read();
                var kept = MapTerrainCut.Preview(shape, CutFirst.Value, CutSecond.Value, keepLeft);
                var removed = MapTerrainCut.Preview(shape, CutFirst.Value, CutSecond.Value, !keepLeft);
                Kept = kept.vertices;
                Removed = removed.vertices;
                localMessage = "";
            }
            catch (Exception e) { localMessage = e.Message + " 두 점을 다시 지정하세요."; }
        }

        void DrawToolActions(MapWorkbenchSession session)
        {
            if (!HasToolBar) return;
            var bar = ToolBar;
            Fill(bar, Panel);
            if (Connecting)
            {
                DrawRopeActions(session, bar);
                return;
            }
            bool ready = CutSecond.HasValue;
            float w = (bar.width - 20) / 4;
            var r = new Rect(bar.x + 4, bar.y + 4, w, 30);
            if (ready)
            {
                if (Button(r, "남길 쪽")) { keepLeft = !keepLeft; PreviewCut(); }
                r.x += w + 4;
                if (Button(r, "다시 지정")) { ResetCutPoints(); localMessage = ""; }
                r.x += w + 4;
                if (Button(r, "절단 적용", active: Kept != null, primary: true)
                    && session.Cut(CutTarget, CutFirst.Value, CutSecond.Value, keepLeft)) ClearTool();
            }
            else
            {
                Label(new Rect(r.x + 4, r.y, 2 * w - 4, r.height),
                    CutTarget == null ? "자를 지형 선택" : CutFirst.HasValue ? "두 번째 점 선택" : "첫 번째 점 선택", strong);
                r.x = bar.xMax - 2 * w - 8;
                var authoring = session.Authoring;
                if (Button(r, authoring.gridSnap ? "스냅 켜짐" : "스냅 꺼짐", selected: authoring.gridSnap))
                    authoring.gridSnap = !authoring.gridSnap;
            }
            r.x = bar.xMax - w - 4;
            if (Button(r, "취소")) ClearTool();
        }

        void DrawRopeActions(MapWorkbenchSession session, Rect bar)
        {
            float w = (bar.width - 20) / 4;
            var r = new Rect(bar.x + 4, bar.y + 4, w, 30);
            if (HasRopeChoice)
            {
                Label(new Rect(r.x + 2, r.y, w + 2, r.height), MapWorkbenchSession.RopeBodyLabel(ropeChoices[overlapIndex]), strong);
                r.x += w + 4;
                if (Button(r, "다음 상자")) overlapIndex = (overlapIndex + 1) % ropeChoices.Count;
                r.x += w + 4;
                if (Button(r, "상자 확정", primary: true)) AcceptRopePoint(session, ropeChoices[overlapIndex], overlapPoint.Value);
            }
            else
            {
                Label(new Rect(r.x + 2, r.y, w + 2, r.height), rebindRope != null ? (rebindStart ? "시작점 교체" : "끝점 교체") : ropeStart.HasValue ? "② 끝점" : "① 시작점", strong);
                r.x += w + 4;
                if (Button(r, "자동 연결", selected: !fixedPoint)) { fixedPoint = false; localMessage = ""; }
                r.x += w + 4;
                if (Button(r, "고정점", active: rebindRope != null ? rebindStart || rebindRope.Source != null : !ropeStart.HasValue || ropeSource != null, selected: fixedPoint))
                { fixedPoint = true; localMessage = "클릭한 위치에 로프를 고정합니다."; }
            }
            r.x = bar.xMax - w - 4;
            if (Button(r, "취소")) ClearTool();
        }

        void DrawRopeProperties(MapWorkbenchSession session, MapRopeHandle rope, float w)
        {
            Label(new Rect(16, 46, w, 24), rope.SourceIsBody ? "상자 ↔ 상자 로프" : "고정점 ↔ 상자 로프", strong);
            Label(new Rect(16, 74, w, 22), rope.name, small);
            Label(new Rect(16, 108, w, 24), "양끝 거리   " + Vector2.Distance(rope.Anchor, rope.Connection).ToString("0.###"), text);
            Label(new Rect(16, 140, 46, 28), "길이", strong);
            Input(new Rect(60, 140, w - 44, 28), 4);
            if (Button(new Rect(16, 180, w, 30), "길이 적용", active: pendingFields)) ApplyFields(session);
            if (Button(new Rect(16, 218, w, 30), "현재 거리로 맞춤"))
            {
                pendingFields = false;
                inspected = null;
                session.SetLength(rope, Mathf.Max(.05f, Vector2.Distance(rope.Anchor, rope.Connection)));
            }
            if (Button(new Rect(16, 256, w, 30), "짧은 줄 모두 늘리기"))
            { pendingFields = false; inspected = null; session.FitShortRopes(); }
            if (Button(new Rect(16, 294, w, 30), "로프 삭제")) { pendingFields = false; session.DeleteSelected(); }
        }
    }
}
