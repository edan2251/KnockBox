using System;
using System.Collections.Generic;
using System.Linq;
using Knockbox.Game.Maps;
using UnityEngine;

namespace Knockbox.EditorTools
{
    public sealed partial class MapWorkbenchSession
    {
        Transform[] groupItems;
        Vector3[] groupStart;
        Vector2 groupPointer;
        bool groupMoved;

        void RestoreSelection(IEnumerable<Transform> items)
        {
            selection.Clear();
            selection.AddRange(items.Where(t => t != null && t.gameObject.activeInHierarchy));
        }

        void BeginGroupDrag(Vector2 pointer)
        {
            var ropes = selection.Select(t => t.GetComponent<MapRopeHandle>()).Where(r => r != null);
            var moving = selection.Where(t => t.GetComponent<MapRopeHandle>() == null)
                .Concat(MapRopeTools.BodiesOf(ropes).Select(b => b.transform)).ToHashSet();
            foreach (var r in MapRopeTools.Handles(Authoring))
                if (!r.SourceIsBody && r.Target != null && moving.Contains(r.Target.transform)) moving.Add(r.transform);
            groupItems = moving.ToArray();
            groupStart = groupItems.Select(t => t.position).ToArray();
            groupPointer = pointer;
        }

        void MoveGroup(Vector2 pointer)
        {
            var delta = pointer - groupPointer;
            if (Authoring.gridSnap) delta = MapPlacementSnap.SnapPosition(delta, Authoring.gridStep);
            for (int i = 0; i < groupItems.Length; i++) groupItems[i].position = groupStart[i] + (Vector3)delta;
            groupMoved = delta != Vector2.zero;
        }

        void FinishGroupDrag()
        {
            var items = groupItems;
            var before = groupStart;
            groupItems = null;
            groupStart = null;
            if (!groupMoved) return;
            groupMoved = false;
            var after = items.Select(t => t.position).ToArray();
            var selected = selection.ToArray();
            void Apply(Vector3[] positions)
            {
                for (int i = 0; i < items.Length; i++) items[i].position = positions[i];
                RestoreSelection(selected);
            }
            Record(new Edit { undo = () => Apply(before), redo = () => Apply(after) });
            refreshShadowTerrain = previewShadows;
        }

        MapRopeHandle[] IncidentRopes()
        {
            var ids = selection.Select(t => t.GetComponent<MapPhysicalBoxHandle>()).Where(b => b != null).Select(b => b.Id).ToHashSet();
            return MapRopeTools.Handles(Authoring).Where(r => !selection.Contains(r.transform)
                && (ids.Contains(r.Read().boxId) || r.SourceIsBody && ids.Contains(r.Read().sourceBoxId))).ToArray();
        }
        public int AttachedRopeCount => IncidentRopes().Length;
        public void DeleteSelected() => DeleteSelection(false);
        public bool DeleteSelection(bool includeAttached) => Run(() =>
        {
            RequireLoaded();
            if (!CanDelete) throw new InvalidOperationException("삭제할 지형·상자·로프를 선택하세요.");
            var attached = IncidentRopes();
            if (attached.Length > 0 && !includeAttached) throw new InvalidOperationException($"연결된 로프 {attached.Length}개도 함께 삭제할지 확인하세요.");
            var original = selection.ToArray();
            var removed = original.Concat(attached.Select(r => r.transform)).ToHashSet();
            foreach (var item in removed)
            {
                if (item.TryGetComponent<MapBoxHandle>(out var terrain) && terrain.Id == Podium && Usage == MapUsage.Results)
                    throw new InvalidOperationException("시상대 지정을 먼저 해제하세요.");
                if (item.TryGetComponent<MapPhysicalBoxHandle>(out var body) && body.Read().HasGlyph
                    || item.TryGetComponent<MapRopeHandle>(out var rope) && (rope.Target != null && rope.Target.Read().HasGlyph || rope.Source != null && rope.Source.Read().HasGlyph))
                    throw new InvalidOperationException("결과 점수 발판과 전용 로프는 결과 공간 설정에서 관리합니다.");
            }
            var places = removed.Select(t => (item: t, parent: t.parent, sibling: t.GetSiblingIndex())).OrderBy(e => e.sibling).ToArray();
            var orders = new List<(Transform item, int oldOrder, int newOrder, Action<int> set)>();
            void Collect<T>(Transform root, Func<T,int> order, Func<T,Action<int>> setter) where T : Component
            {
                if (root == null) return;
                int next = 0;
                foreach (var h in root.GetComponentsInChildren<T>(true).OrderBy(order))
                {
                    if (removed.Contains(h.transform)) continue;
                    if (order(h) != next) orders.Add((h.transform, order(h), next, setter(h)));
                    next++;
                }
            }
            Collect<MapBoxHandle>(Authoring.terrainRoot, h => h.Order, h => h.SetOrder);
            Collect<MapBoxHandle>(Authoring.rewardRoot, h => h.Order, h => h.SetOrder);
            Collect<MapPhysicalBoxHandle>(Authoring.physicsRoot, h => h.Order, h => h.SetOrder);
            Collect<MapRopeHandle>(Authoring.ropeRoot, h => h.Order, h => h.SetOrder);
            void Apply(bool remove)
            {
                foreach (var e in places)
                {
                    e.item.SetParent(remove ? Authoring.transform : e.parent, false);
                    if (!remove) e.item.SetSiblingIndex(e.sibling);
                    e.item.gameObject.SetActive(!remove);
                }
                foreach (var entry in orders) entry.set(remove ? entry.newOrder : entry.oldOrder);
                RestoreSelection(remove ? Array.Empty<Transform>() : original);
                refreshShadowTerrain = previewShadows;
            }
            DiscardRedo();
            Apply(true);
            Record(new Edit { stored = removed.ToArray(), undo = () => Apply(false), redo = () => Apply(true) });
            Status = $"선택 {original.Length}개와 연결된 로프 {attached.Length}개를 삭제했습니다.";
        });

        public MapPhysicalBoxHandle[] SelectedBodies => selection.Select(t => t.GetComponent<MapPhysicalBoxHandle>())
            .Where(b => b != null && !b.Read().HasGlyph).ToArray();

        public bool SetBodyProperties(MapPhysicalBoxPreset? role, float? mass, float? lossPercent, float? width = null, float? height = null) => Run(() =>
        {
            RequireLoaded();
            var selected = selection.ToArray();
            var bodies = SelectedBodies;
            if (bodies.Length == 0 || bodies.Length != selected.Length) throw new InvalidOperationException("물리 상자만 선택하세요.");
            if (role.HasValue && !Enum.IsDefined(typeof(MapPhysicalBoxPreset), role.Value)) throw new ArgumentException("상자 역할을 선택하세요.");
            if (mass.HasValue && (!MapDefinition.Finite(mass.Value) || mass <= 0)
                || lossPercent.HasValue && (!MapDefinition.Finite(lossPercent.Value) || lossPercent < 0 || lossPercent > 100)
                || width.HasValue && (!MapDefinition.Finite(width.Value) || width <= 0)
                || height.HasValue && (!MapDefinition.Finite(height.Value) || height <= 0))
                throw new ArgumentException("질량과 크기는 양수, 관통 감속은 0~100%로 입력하세요.");
            var before = bodies.Select(b => b.Read()).ToArray();
            var after = (MapPhysicalBox[])before.Clone();
            for (int i = 0; i < after.Length; i++)
            {
                if (role.HasValue) { after[i].connector = role == MapPhysicalBoxPreset.Connector; after[i].playerPassThrough = role == MapPhysicalBoxPreset.TallPillar; }
                if (mass.HasValue) after[i].mass = mass.Value;
                if (width.HasValue) after[i].size.x = width.Value;
                if (height.HasValue) after[i].size.y = height.Value;
                if (lossPercent.HasValue && after[i].connector) after[i].connectorSpeedLoss = lossPercent.Value / 100f;
            }
            if (before.SequenceEqual(after)) return;
            void Apply(MapPhysicalBox[] data)
            {
                for (int i = 0; i < bodies.Length; i++) bodies[i].Initialize(data[i], bodies[i].Order);
                RefreshDraftObjectColors();
                RestoreSelection(selected);
            }
            Apply(after);
            Record(new Edit { undo = () => Apply(before), redo = () => Apply(after) });
        });

        public bool SetSnapping(bool grid, float step, bool boxes, float boxDistance, bool feet, float footDistance) => Run(() =>
        {
            if (!MapDefinition.Finite(step) || step < .001f || !MapDefinition.Finite(boxDistance) || boxDistance < .01f
                || !MapDefinition.Finite(footDistance) || footDistance < .01f)
                throw new ArgumentException("격자 간격은 0.001 이상, 스냅 거리는 0.01 이상으로 입력하세요.");
            var a = Authoring;
            (a.gridSnap, a.gridStep, a.boxTopSnap, a.boxTopSnapDistance, a.spawnEdgeSnap, a.spawnSnapDistance) =
                (grid, step, boxes, boxDistance, feet, footDistance);
            Status = "작업실 스냅 설정을 적용했습니다.";
        });
    }
}
