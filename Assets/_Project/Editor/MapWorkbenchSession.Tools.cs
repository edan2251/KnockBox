using System;
using System.Collections.Generic;
using System.Linq;
using Knockbox.Game.Maps;
using Knockbox.Presentation;
using Knockbox.Simulation;
using UnityEngine;

namespace Knockbox.EditorTools
{
    public sealed partial class MapWorkbenchSession
    {
        bool Mirrorable(Transform item)
        {
            if (item == null || !item.gameObject.activeInHierarchy) return false;
            if (item.parent == Authoring.terrainRoot) return item.GetComponent<MapBoxHandle>() != null;
            if (item.parent == Authoring.physicsRoot && item.TryGetComponent<MapPhysicalBoxHandle>(out var body))
                return !body.Read().HasGlyph;
            if (item.parent != Authoring.ropeRoot || !item.TryGetComponent<MapRopeHandle>(out var rope)) return false;
            return rope.Target != null && !rope.Target.Read().HasGlyph
                && (!rope.SourceIsBody || (rope.Source != null && !rope.Source.Read().HasGlyph));
        }

        public bool CanMirror => Selected != null && Mirrorable(Selected);
        public void ToggleMirrorSelection(Transform item)
        {
            EndDrag();
            if (!Mirrorable(item)) return;
            if (!CanMirror) selection.Clear();
            if (!selection.Remove(item)) selection.Add(item);
            Status = null;
        }

        public bool MirrorSelection() => CopySelection(true);
        public bool CopyUp() => CopySelection(false);
        bool CopySelection(bool mirror) => Run(() =>
        {
            RequireLoaded();
            if (selection.Count == 0 || !selection.All(Mirrorable))
                throw new InvalidOperationException("대칭 복사할 지형·상자·로프를 선택하세요.");
            var errors = Authoring.ValidatePlacement();
            if (errors.Count > 0) throw new InvalidOperationException(string.Join("\n", errors));
            var original = selection.ToArray();
            var terrain = original.Select(item => item.GetComponent<MapBoxHandle>()).Where(h => h != null).ToArray();
            var ropes = original.Select(item => item.GetComponent<MapRopeHandle>()).Where(h => h != null);
            var bodies = original.Select(item => item.GetComponent<MapPhysicalBoxHandle>()).Where(h => h != null)
                .Concat(MapRopeTools.BodiesOf(ropes)).Distinct().ToArray();
            var ropeCopies = new List<MapRope>();
            float height = 0;
            if (!mirror)
            {
                var bounds = terrain.Select(h => h.Read()).Concat(bodies.Select(h => h.Read().Bounds)).ToArray();
                height = bounds.Max(b => b.maxY) - bounds.Min(b => b.minY);
            }
            var bodyCopies = bodies.Length == 0 ? new List<MapPhysicalBox>() : MapPhysicalBoxTools.PlanCopies(Authoring, bodies, mirror, out ropeCopies, height);
            int skipped = 0;
            var groundCopies = new List<(MapBoxHandle source, MapBox bounds)>();
            if (mirror && terrain.Length > 0) groundCopies = MapMirrorTools.Plan(Authoring, terrain, out skipped);
            if (!mirror)
                foreach (var handle in terrain.OrderBy(h => h.Order))
                {
                    var shape = handle.Read().Copy();
                    shape.id = "box_" + Guid.NewGuid().ToString("N");
                    shape.minY += height;
                    shape.maxY += height;
                    if (shape.IsPolygon) for (int i = 0; i < shape.vertices.Length; i++) shape.vertices[i].y += height;
                    groundCopies.Add((handle, shape));
                }
            skipped += bodies.Length - bodyCopies.Count;
            if (groundCopies.Count + bodyCopies.Count == 0)
            { Status = "반대편에 같은 배치가 있어 복사할 대상이 없습니다."; return; }

            var copies = new List<Transform>();
            try
            {
                int order = Authoring.ReadOrderedBoxes().Length;
                foreach (var item in groundCopies) copies.Add(MapMirrorTools.CreateCopy(item.source, item.bounds, order++).transform);
                order = Authoring.ReadOrderedPhysicalBoxes().Length;
                foreach (var body in bodyCopies) copies.Add(MapPhysicalBoxTools.Create(Authoring, body, order++).transform);
                order = MapRopeTools.Handles(Authoring).Length;
                foreach (var rope in ropeCopies) copies.Add(MapRopeTools.Create(Authoring, rope, order++).transform);
                RefreshDraftObjectColors();
            }
            catch
            {
                for (int i = copies.Count - 1; i >= 0; i--) UnityEngine.Object.DestroyImmediate(copies[i].gameObject);
                throw;
            }
            var parents = copies.Select(item => item.parent).ToArray();
            void ShowCopies(bool show)
            {
                for (int i = 0; i < copies.Count; i++)
                {
                    copies[i].SetParent(show ? parents[i] : Authoring.transform, false);
                    copies[i].gameObject.SetActive(show);
                }
                selection.Clear();
                if (show) selection.AddRange(copies); else selection.AddRange(original);
            }
            selection.Clear();
            selection.AddRange(copies);
            refreshShadowTerrain = previewShadows && groundCopies.Count > 0;
            Record(new Edit { stored = copies.ToArray(), undo = () => ShowCopies(false), redo = () => ShowCopies(true) });
            Status = (mirror ? "대칭 복사" : "위로 복제") + $" · 지형 {groundCopies.Count}개, 상자 {bodyCopies.Count}개, 로프 {ropeCopies.Count}개"
                + (skipped == 0 ? "" : $" · 같은 위치 {skipped}개 건너뜀");
        });

        readonly Vector2[] ropePath = new Vector2[RopePath.Segments + 1];
        readonly List<MapPhysicalBoxHandle> bodies = new List<MapPhysicalBoxHandle>();
        readonly List<MapRopeHandle> connections = new List<MapRopeHandle>();
        MapRopeHandle movingRope;
        bool movingStart;
        Vector2 ropeGrabOffset;
        MapRope beforeRopeMove;

        public MapPhysicalBoxHandle BodyAt(Vector2 point)
        {
            if (Authoring.physicsRoot == null) return null;
            Authoring.physicsRoot.GetComponentsInChildren(false, bodies);
            foreach (var body in bodies) if (Contains(body.Read().Bounds, point)) return body;
            return null;
        }

        internal static string RopeBodyLabel(MapPhysicalBoxHandle body) =>
            (body.Connector ? "연결 상자 " : body.PlayerPassThrough ? "긴 기둥 " : "물리 상자 ") + (body.Order + 1);

        // Exact hits win over the screen-space margin. At a shared edge the author chooses the body.
        public void RopeBodiesAt(Vector2 point, float radius, MapPhysicalBoxHandle source, List<MapPhysicalBoxHandle> hits)
        {
            hits.Clear();
            if (Authoring.physicsRoot == null) return;
            Authoring.physicsRoot.GetComponentsInChildren(false, bodies);
            float closest = Mathf.Max(0, radius) * Mathf.Max(0, radius);
            foreach (var body in bodies)
            {
                var bounds = body.Read().Bounds;
                float x = Mathf.Clamp(point.x, bounds.minX, bounds.maxX) - point.x;
                float y = Mathf.Clamp(point.y, bounds.minY, bounds.maxY) - point.y;
                float distance = x * x + y * y;
                if (distance > closest + .000001f) continue;
                if (distance < closest - .000001f) hits.Clear();
                closest = Mathf.Min(closest, distance);
                hits.Add(body);
            }
            if (hits.Count > 1)
            {
                hits.Remove(source);
                hits.Sort((a, b) => b.Order.CompareTo(a.Order));
            }
        }

        public Vector2 RopePoint(MapPhysicalBoxHandle body, Vector2 world)
        {
            if (Authoring.gridSnap) world = MapPlacementSnap.SnapPosition(world, Authoring.gridStep);
            if (body == null) return world;
            var bounds = body.Read().Bounds;
            return new Vector2(Mathf.Clamp(world.x, bounds.minX, bounds.maxX), Mathf.Clamp(world.y, bounds.minY, bounds.maxY));
        }

        public bool ConnectRope(MapPhysicalBoxHandle a, Vector2 start, MapPhysicalBoxHandle b, Vector2 end) => CreateRope(a, start, b, end, true);
        bool CreateRope(MapPhysicalBoxHandle a, Vector2 start, MapPhysicalBoxHandle b, Vector2 end, bool snap) => Run(() =>
        {
            RequireLoaded();
            if (Usage != MapUsage.Match) throw new InvalidOperationException("경기 맵에서 로프를 연결하세요.");
            if (MapRopeTools.Handles(Authoring).Length >= GraphRope.Capacity) throw new InvalidOperationException("로프를 더 추가할 수 없습니다.");
            if (!MapDefinition.Finite(start.x) || !MapDefinition.Finite(start.y) || !MapDefinition.Finite(end.x) || !MapDefinition.Finite(end.y))
                throw new InvalidOperationException("맵에서 연결할 위치를 다시 선택하세요.");
            if (a == null && b == null) throw new InvalidOperationException("고정점끼리는 연결할 수 없습니다. 끝점을 물리 상자에 붙이세요.");
            if (a != null && a == b) throw new InvalidOperationException("다른 상자 또는 고정점을 클릭하세요.");
            if ((a != null && a.transform.parent != Authoring.physicsRoot) || (b != null && b.transform.parent != Authoring.physicsRoot))
                throw new InvalidOperationException("현재 맵에 있는 상자를 선택하세요.");
            if (b == null) { (a, b) = (b, a); (start, end) = (end, start); }
            if (snap) { start = RopePoint(a, start); end = RopePoint(b, end); }
            var rope = new MapRope
            {
                id = "rope_" + Guid.NewGuid().ToString("N"), graph = true, mode = RopeBreakMode.Unbreakable,
                sourceBoxId = a != null ? a.Id : null, boxId = b.Id, anchor = start,
                sourceLocalAnchor = a != null ? start - (Vector2)a.transform.position : Vector2.zero,
                localAnchor = end - (Vector2)b.transform.position, length = Mathf.Max(.05f, Vector2.Distance(start, end))
            };
            var created = MapRopeTools.Create(Authoring, rope, MapRopeTools.Handles(Authoring).Length);
            TrackAdded(created.transform);
            Status = (a != null ? RopeBodyLabel(a) : "고정점") + " → " + RopeBodyLabel(b) + " 연결 완료 · 양끝 손잡이로 위치를 조정하세요.";
        });

        public bool AutoConnect()
        {
            var chosen = SelectedBodies;
            if (chosen.Length == 1 && selection.Count == 1)
            {
                var p = chosen[0].Read();
                Vector2 top = p.center + Vector2.up * (p.size.y * .5f);
                return CreateRope(null, top + Vector2.up * 4, chosen[0], top, false);
            }
            if (chosen.Length != 2 || selection.Count != 2) { Status = "상자를 하나 또는 두 개 선택하세요."; return false; }
            var a = chosen[0].Read();
            var b = chosen[1].Read();
            MapRopeTools.FacingAnchors(a, b, out var start, out var end);
            return CreateRope(chosen[0], a.center + start, chosen[1], b.center + end, false);
        }

        public bool SetRopeAnchors(MapRopeHandle rope, MapPhysicalBoxHandle source, Vector2 start,
            MapPhysicalBoxHandle target, Vector2 end) => Run(() =>
        {
            RequireLoaded();
            if (rope == null || rope.transform.parent != Authoring.ropeRoot || target == null || target == source
                || target.transform.parent != Authoring.physicsRoot || source != null && source.transform.parent != Authoring.physicsRoot)
                throw new InvalidOperationException("끝점에는 같은 맵의 다른 물리 상자를 선택하세요.");
            if (!rope.Graph && source != null) throw new InvalidOperationException("이전 형식의 로프는 고정점에서 시작합니다.");
            if (target.Read().HasGlyph || source != null && source.Read().HasGlyph || rope.Target != null && rope.Target.Read().HasGlyph)
                throw new InvalidOperationException("결과 점수 발판 전용 로프입니다.");
            bool Valid(MapPhysicalBoxHandle body, Vector2 offset)
            {
                if (!MapDefinition.Finite(offset.x) || !MapDefinition.Finite(offset.y)) return false;
                if (body == null) return true;
                var half = body.Read().size * .5f;
                return Mathf.Abs(offset.x) <= half.x + .0001f && Mathf.Abs(offset.y) <= half.y + .0001f;
            }
            if (!Valid(source, start) || !Valid(target, end))
                throw new ArgumentException("상자 연결점은 중심에서 잰 좌표이며 상자 면 안에 있어야 합니다.");
            var oldSource = rope.Source;
            var oldTarget = rope.Target;
            var before = rope.Read();
            if (source == oldSource && target == oldTarget && start.Equals(source != null ? rope.SourceLocalAnchor : rope.Anchor)
                && end.Equals(rope.LocalAnchor) && !MapRopeTools.NeedsLengthFit(rope)) return;
            var after = before;
            after.sourceBoxId = source != null ? source.Id : null;
            after.boxId = target.Id;
            after.anchor = source != null ? (Vector2)source.transform.position + start : start;
            after.sourceLocalAnchor = source != null ? start : Vector2.zero;
            after.localAnchor = end;
            after.length = Mathf.Max(before.length, .05f, Vector2.Distance(after.anchor, (Vector2)target.transform.position + end));
            if (before.Equals(after) && oldTarget == target && oldSource == source) return;
            void Apply(MapRope shape, MapPhysicalBoxHandle a, MapPhysicalBoxHandle b)
            { rope.Initialize(shape, rope.Order, b, a); Selected = rope.transform; }
            Apply(after, source, target);
            Record(new Edit { undo = () => Apply(before, oldSource, oldTarget), redo = () => Apply(after, source, target) });
        });

        public bool AlignRope(MapRopeHandle rope, bool facing)
        {
            if (rope == null || rope.Target == null || facing && rope.Source == null) { Status = "연결할 상자를 먼저 지정하세요."; return false; }
            var target = rope.Target.Read();
            Vector2 start = rope.Source != null ? rope.SourceLocalAnchor : rope.Anchor;
            Vector2 end = Vector2.up * (target.size.y * .5f);
            if (facing) MapRopeTools.FacingAnchors(rope.Source.Read(), target, out start, out end);
            return SetRopeAnchors(rope, rope.Source, start, rope.Target, end);
        }

        internal MapRopeHandle RopeAt(Vector2 point, float radius)
        {
            if (Authoring.ropeRoot == null) return null;
            Authoring.ropeRoot.GetComponentsInChildren(false, connections);
            float best = radius * radius;
            MapRopeHandle nearest = null;
            foreach (var rope in connections)
            {
                RopePath.Fill(rope.Anchor, rope.Connection, rope.Length, ropePath);
                for (int i = 1; i < ropePath.Length; i++)
                {
                    var delta = ropePath[i] - ropePath[i - 1];
                    float fraction = delta.sqrMagnitude == 0 ? 0 : Mathf.Clamp01(Vector2.Dot(point - ropePath[i - 1], delta) / delta.sqrMagnitude);
                    float distance = (point - (ropePath[i - 1] + delta * fraction)).sqrMagnitude;
                    if (distance <= best) { best = distance; nearest = rope; }
                }
            }
            return nearest;
        }

        public bool BeginRopeDrag(Vector2 world, float radius)
        {
            if (MapWorkbench.TrialActive || Selected == null || !Selected.TryGetComponent<MapRopeHandle>(out var rope)) return false;
            RopeHandlePositions(rope, radius, out var startHandle, out var endHandle);
            float start = Vector2.Distance(world, startHandle), end = Vector2.Distance(world, endHandle);
            if (Mathf.Min(start, end) > radius) return false;
            EndDrag();
            movingRope = rope;
            beforeRopeMove = rope.Read();
            movingStart = start <= end;
            ropeGrabOffset = (movingStart ? rope.Anchor : rope.Connection) - world;
            return true;
        }

        // When a joint sits on the touching faces of two boxes, both handles still need a hit region.
        public static void RopeHandlePositions(MapRopeHandle rope, float radius, out Vector2 start, out Vector2 end)
        {
            start = rope.Anchor;
            end = rope.Connection;
            var delta = end - start;
            if (delta.sqrMagnitude >= 4 * radius * radius) return;
            var center = (start + end) * .5f;
            var offset = (delta.sqrMagnitude > .0000001f ? delta.normalized : Vector2.right) * radius;
            start = center - offset;
            end = center + offset;
        }

        void MoveRopePoint(Vector2 world)
        {
            var rope = movingRope;
            var body = movingStart ? rope.Source : rope.Target;
            if (!MapDefinition.Finite(world.x) || !MapDefinition.Finite(world.y)) return;
            var position = RopePoint(body, world + ropeGrabOffset);
            if (!movingStart && body != null) rope.LocalAnchor = position - (Vector2)body.transform.position;
            else if (body != null) rope.SourceLocalAnchor = position - (Vector2)body.transform.position;
            else rope.transform.position = position;
            rope.Length = Mathf.Max(beforeRopeMove.length, Vector2.Distance(rope.Anchor, rope.Connection));
        }

        void FinishRopeDrag()
        {
            var rope = movingRope;
            movingRope = null;
            var before = beforeRopeMove;
            var after = rope.Read();
            if (before.Equals(after)) return;
            void Apply(MapRope shape) { rope.Initialize(shape, rope.Order, rope.Target, rope.Source); Selected = rope.transform; }
            Record(new Edit { undo = () => Apply(before), redo = () => Apply(after) });
        }

        public bool SetLength(MapRopeHandle rope, float length) => Run(() =>
        {
            if (rope == null || rope.transform.parent != Authoring.ropeRoot) throw new InvalidOperationException("로프를 선택하세요.");
            float minimum = Mathf.Max(.05f, Vector2.Distance(rope.Anchor, rope.Connection));
            if (!MapDefinition.Finite(length) || length < minimum - .0001f)
                throw new InvalidOperationException("두 끝 사이 거리 이상으로 입력하세요. 최소 " + minimum.ToString("0.###"));
            float original = rope.Length;
            if (original.Equals(length)) return;
            void Apply(float value) { rope.Length = value; Selected = rope.transform; }
            Apply(length);
            Record(new Edit { undo = () => Apply(original), redo = () => Apply(length) });
        });

        public void FitShortRopes() => Run(() =>
        {
            var shortRopes = MapRopeTools.Handles(Authoring).Where(MapRopeTools.NeedsLengthFit).ToArray();
            if (shortRopes.Length == 0) { Status = "길이가 부족한 로프가 없습니다."; return; }
            var original = shortRopes.Select(r => r.Length).ToArray();
            var fit = shortRopes.Select(r => Mathf.Max(.05f, Vector2.Distance(r.Anchor, r.Connection))).ToArray();
            void Apply(float[] values) { for (int i = 0; i < shortRopes.Length; i++) shortRopes[i].Length = values[i]; }
            Apply(fit);
            Record(new Edit { undo = () => Apply(original), redo = () => Apply(fit) });
        });

        public bool Cut(MapBoxHandle handle, Vector2 first, Vector2 second, bool keepLeft) => Run(() =>
        {
            RequireLoaded();
            if (handle == null || !handle.gameObject.activeInHierarchy
                || (handle.transform.parent != Authoring.terrainRoot && handle.transform.parent != Authoring.rewardRoot))
                throw new InvalidOperationException("이 맵의 고정 지형 또는 비석을 선택하세요.");
            var before = handle.Read();
            var after = MapTerrainCut.Preview(before, first, second, keepLeft);
            MapTerrainCut.Preview(before, first, second, !keepLeft);
            void Apply(MapBox shape) { handle.Initialize(shape, handle.Order); Selected = handle.transform; }
            Apply(after);
            Record(new Edit { undo = () => Apply(before), redo = () => Apply(after) });
        });
    }
}
