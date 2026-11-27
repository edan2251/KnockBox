using System;
using System.Collections.Generic;
using System.Linq;
using Knockbox.Game.Maps;
using Knockbox.Simulation;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Knockbox.EditorTools
{
    /// <summary>Play 작업실의 배치, 되돌리기와 명시적 에셋 저장을 담당한다.</summary>
    [InitializeOnLoad]
    public sealed partial class MapWorkbenchSession
    {
        const string ReturnMap = "Knockbox.Workbench.OriginalCleanMap";
        const string EntryMapGuid = "Knockbox.Workbench.OriginalMapGuid";
        const string NeedsRefresh = "Knockbox.Workbench.RefreshSavedMap";
        readonly List<Edit> history = new List<Edit>();
        readonly Func<bool> confirmDiscard;
        readonly Func<string> chooseCopyPath;
        int cursor, savedCursor;
        string assetBaseline;
        Vector2 grabOffset;
        Vector2 fixedCorner, resizeDirection;
        bool resizing;
        Transform dragged;
        Values dragStart;

        public MapAuthoring Authoring { get; }
        readonly List<Transform> selection = new List<Transform>();
        public IReadOnlyList<Transform> Selection => selection;
        public bool IsSelected(Transform item) => selection.Contains(item);
        public Transform Selected
        {
            get => selection.Count == 0 ? null : selection[selection.Count - 1];
            private set
            {
                selection.Clear();
                if (value != null) selection.Add(value);
            }
        }
        public string Status { get; private set; }
        public string SavedLabel { get; private set; }
        public bool SaveFailed { get; private set; }
        public bool Dirty => savedCursor != cursor || (dragged != null && !dragStart.Equals(new Values(dragged)))
            || (movingRope != null && !beforeRopeMove.Equals(movingRope.Read())) || groupMoved;
        public bool CanUndo => cursor > 0;
        public bool CanRedo => cursor < history.Count;
        public bool CanResize => selection.Count == 1 && Selected != null && (Selected.GetComponent<MapBoxHandle>() != null || CanEditMass);
        public bool CanEditMass => selection.Count == 1 && Selected != null && Selected.GetComponent<MapPhysicalBoxHandle>() != null;
        public bool CanDelete => CanResize || CanMirror || (selection.Count == 1 && Selected != null && Selected.GetComponent<MapRopeHandle>() != null);

        struct Edit
        {
            public Action undo, redo;
            public Transform[] stored;
        }

        readonly struct Values : IEquatable<Values>
        {
            readonly Vector3 position, scale;
            readonly float mass;
            public Values(Transform item)
            {
                position = item.position;
                scale = item.localScale;
                var box = item.GetComponent<MapPhysicalBoxHandle>();
                mass = box != null ? box.Mass : 0;
            }
            public void Apply(Transform item)
            {
                item.position = position;
                item.localScale = scale;
                if (!item.TryGetComponent<MapPhysicalBoxHandle>(out var box)) return;
                box.Mass = mass;
                RefreshOutline(box);
            }
            public bool Equals(Values other) => position.Equals(other.position) && scale.Equals(other.scale) && mass.Equals(other.mass);
        }

        static MapWorkbenchSession() => EditorApplication.playModeStateChanged += HandlePlayMode;

        static MapAuthoring InAuthoringScene()
        {
            var scene = SceneManager.GetActiveScene();
            if (scene.path != MapAuthoringOperations.ScenePath || !scene.isLoaded) return null;
            foreach (var root in scene.GetRootGameObjects())
            {
                var authoring = root.GetComponentInChildren<MapAuthoring>(true);
                if (authoring != null) return authoring;
            }
            return null;
        }

        static void HandlePlayMode(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.ExitingEditMode)
            {
                var original = InAuthoringScene();
                string guid = original != null && original.definition != null
                    ? AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(original.definition)) : "";
                SessionState.SetString(EntryMapGuid, guid);
                SessionState.EraseString(ReturnMap);
                SessionState.EraseBool(NeedsRefresh);
                SessionState.SetString(ReturnMap, CleanReturnPath(original));
            }
            if (change != PlayModeStateChange.EnteredEditMode) return;
            SessionState.EraseString(EntryMapGuid);
            string path = SessionState.GetString(ReturnMap, "");
            bool refresh = SessionState.GetBool(NeedsRefresh, false);
            SessionState.EraseString(ReturnMap);
            SessionState.EraseBool(NeedsRefresh);
            var restored = InAuthoringScene();
            if (refresh && restored != null)
            {
                // Unity has restored the original scene. Rebuild only a previously clean placement whose own asset was saved.
                try { RefreshSavedPlacement(restored, path); }
                catch (Exception e) { Debug.LogWarning("저장한 맵을 편집 배치에 다시 불러오지 못했습니다. " + e.Message, restored); }
            }
        }

        public static string CleanReturnPath(MapAuthoring original)
        {
            if (original == null || original.definition == null || original.LoadedId != original.definition.Id
                || original.ValidatePlacement().Count != 0 || MapAuthoringOperations.HasUnsavedPlacement(original)) return "";
            return AssetDatabase.GetAssetPath(original.definition);
        }

        public static bool RefreshSavedPlacement(MapAuthoring restored, string cleanPath)
        {
            if (string.IsNullOrEmpty(cleanPath) || restored == null || restored.definition == null
                || restored.LoadedId != restored.definition.Id || AssetDatabase.GetAssetPath(restored.definition) != cleanPath) return false;
            MapAuthoringOperations.Open(restored);
            return true;
        }

        public MapWorkbenchSession(MapAuthoring authoring, Func<bool> confirmDiscard = null, Func<string> chooseCopyPath = null)
        {
            if (authoring == null) throw new ArgumentNullException(nameof(authoring));
            Authoring = authoring;
            this.chooseCopyPath = chooseCopyPath ?? MapAuthoringOperations.ChooseCopyPath;
            this.confirmDiscard = confirmDiscard ?? (() => EditorUtility.DisplayDialog("맵 불러오기",
                "현재 작업실의 미저장 변경을 버리고 선택한 맵을 불러올까요?", "불러오기", "취소"));
            ResetHistory(authoring.definition == null || authoring.LoadedId != authoring.definition.Id
                || authoring.ValidatePlacement().Count != 0 || MapAuthoringOperations.HasUnsavedPlacement(authoring));
            Status = Dirty ? "편집 씬의 배치를 열었습니다. 변경 내용을 확인한 뒤 저장하세요." : null;
        }

        static void RefreshOutline(MapPhysicalBoxHandle box)
        {
            if (!box.Connector) return;
            var authoring = box.GetComponentInParent<MapAuthoring>();
            Knockbox.Presentation.ConnectorBoxVisual.Apply(box.GetComponent<SpriteRenderer>(), authoring.shapes, true, box.transform.localScale);
        }

        void ResetHistory(bool dirty)
        {
            DiscardRedo();
            for (int i = 0; i < cursor; i++) ReleaseHidden(history[i]);
            history.Clear();
            cursor = 0;
            savedCursor = dirty ? -1 : 0;
            assetBaseline = Authoring.definition != null ? EditorJsonUtility.ToJson(Authoring.definition) : null;
            ReleaseNewMap();
            ResetStageDraft();
            UpdateSavedLabel();
            ResetThemeDraft();
        }

        void UpdateSavedLabel()
        {
            SaveFailed = false;
            var map = Authoring.definition;
            if (map == null) { SavedLabel = ""; return; }
            string path = AssetDatabase.GetAssetPath(map);
            SavedLabel = "저장됨 · 버전 " + map.Revision;
            if (System.IO.File.Exists(path))
                SavedLabel += " · " + System.IO.File.GetLastWriteTime(path).ToString("HH:mm");
        }

        void DiscardRedo()
        {
            for (int i = cursor; i < history.Count; i++) ReleaseHidden(history[i]);
            if (cursor < history.Count) history.RemoveRange(cursor, history.Count - cursor);
            if (savedCursor > cursor) savedCursor = -1;
        }

        void ReleaseHidden(Edit edit)
        {
            if (edit.stored == null) return;
            foreach (var unused in edit.stored)
                if (unused != null && !unused.gameObject.activeSelf && unused.parent == Authoring.transform)
                    UnityEngine.Object.DestroyImmediate(unused.gameObject);
        }

        void Record(Edit edit)
        {
            DiscardRedo();
            history.Add(edit);
            cursor++;
            SaveFailed = false;
            Status = null;
        }

        public void UndoEdit()
        {
            if (MapWorkbench.TrialActive) return;
            EndDrag();
            if (!CanUndo) return;
            history[--cursor].undo();
            refreshShadowTerrain = previewShadows;
            RefreshDraftObjectColors();
            Status = "이전 배치로 되돌렸습니다.";
        }

        public void RedoEdit()
        {
            if (MapWorkbench.TrialActive) return;
            EndDrag();
            if (!CanRedo) return;
            history[cursor++].redo();
            refreshShadowTerrain = previewShadows;
            RefreshDraftObjectColors();
            Status = "변경을 다시 적용했습니다.";
        }

        public void Select(Transform item)
        {
            EndDrag();
            Status = null;
            Selected = item != null && item.gameObject.activeInHierarchy && item.GetComponentInParent<MapAuthoring>() == Authoring
                && (item == lightHandle || item == Authoring.spawn0 || item == Authoring.spawn1 || item == Authoring.rewardStand
                    || item.GetComponent<MapBoxHandle>() != null || item.GetComponent<MapPhysicalBoxHandle>() != null
                    || item.GetComponent<MapRopeHandle>() != null) ? item : null;
        }

        public Transform Pick(Vector2 world, float radius)
        {
            foreach (var marker in new[] { Authoring.spawn0, Authoring.spawn1, Authoring.rewardStand })
                if (marker != null && marker.gameObject.activeInHierarchy && Vector2.Distance(marker.position, world) <= radius) return marker;
            if (Authoring.definition != null && Vector2.Distance(LightPosition, world) <= radius) return LightHandle;
            if (Authoring.ropeRoot != null)
                foreach (var rope in Authoring.ropeRoot.GetComponentsInChildren<MapRopeHandle>())
                    if (!rope.SourceIsBody && Vector2.Distance(rope.Anchor, world) <= radius) return rope.transform;
            if (Authoring.physicsRoot != null)
                foreach (var box in Authoring.physicsRoot.GetComponentsInChildren<MapPhysicalBoxHandle>())
                    if (Contains(box.Read().Bounds, world)) return box.transform;
            var line = RopeAt(world, radius);
            if (line != null) return line.transform;
            return TerrainAt(world)?.transform;
        }

        internal MapBoxHandle TerrainAt(Vector2 world, bool solidOnly = false)
        {
            foreach (var box in Authoring.GetComponentsInChildren<MapBoxHandle>())
                if ((!solidOnly || box.Kind == TerrainKind.Solid) && Contains(box.Read(), world)) return box;
            return null;
        }

        static bool Contains(MapBox box, Vector2 p)
        {
            if (p.x < box.minX || p.x > box.maxX || p.y < box.minY || p.y > box.maxY) return false;
            return !box.IsPolygon || box.ToBox().Polygon.Contains(new Vec2(p.x, p.y));
        }

        public void BeginDrag(Vector2 world)
        {
            if (MapWorkbench.TrialActive) return;
            EndDrag();
            if (selection.Count > 1) { BeginGroupDrag(world); return; }
            if (Selected == null || Selected.GetComponent<MapRopeHandle>() != null) return;
            dragged = Selected;
            dragStart = new Values(dragged);
            grabOffset = (Vector2)dragged.position - world;
        }

        public void Drag(Vector2 world)
        {
            if (!MapWorkbench.TrialActive && groupItems != null) { MoveGroup(world); return; }
            if (!MapWorkbench.TrialActive && movingRope != null) { MoveRopePoint(world); return; }
            if (!MapWorkbench.TrialActive && dragged != null && !resizing) dragged.position = Snapped(dragged, world + grabOffset);
        }

        public void BeginResize(Vector2 oppositeCorner)
        {
            if (MapWorkbench.TrialActive) return;
            EndDrag();
            if (!CanResize || !MapDefinition.Finite(oppositeCorner.x) || !MapDefinition.Finite(oppositeCorner.y)) return;
            dragged = Selected;
            dragStart = new Values(dragged);
            fixedCorner = oppositeCorner;
            var delta = (Vector2)dragged.position - fixedCorner;
            resizeDirection = new Vector2(Mathf.Sign(delta.x), Mathf.Sign(delta.y));
            resizing = true;
        }

        public void Resize(Vector2 movingCorner)
        {
            if (MapWorkbench.TrialActive || !resizing || dragged == null
                || !MapDefinition.Finite(movingCorner.x) || !MapDefinition.Finite(movingCorner.y)) return;
            if (Authoring.gridSnap) movingCorner = MapPlacementSnap.SnapPosition(movingCorner, Authoring.gridStep);
            // Crossing the fixed corner clamps that axis; a cut polygon keeps its original winding.
            var size = Vector2.Max(Vector2.one * .1f, Vector2.Scale(movingCorner - fixedCorner, resizeDirection));
            dragged.position = fixedCorner + Vector2.Scale(size * .5f, resizeDirection);
            dragged.localScale = new Vector3(size.x, size.y, 1);
            if (dragged.TryGetComponent<MapPhysicalBoxHandle>(out var box)) RefreshOutline(box);
        }

        Vector2 Snapped(Transform item, Vector2 position)
        {
            Vector3 p = Authoring.gridSnap ? MapPlacementSnap.SnapPosition(position, Authoring.gridStep) : (Vector3)position;
            if (item.TryGetComponent<MapPhysicalBoxHandle>(out var box) && Authoring.boxTopSnap
                && MapPlacementSnap.TrySnapBoxTop(Authoring, box, p, item.localScale, out var stacked)) return stacked;
            if (Authoring.boxTopSnap && item.parent == Authoring.rewardRoot
                && MapPlacementSnap.TrySnapSteleBottom(Authoring, p, item.localScale, out var grounded)) return grounded;
            if ((item == Authoring.spawn0 || item == Authoring.spawn1 || item == Authoring.rewardStand) && Authoring.spawnEdgeSnap
                && MapPlacementSnap.TrySnapFoot(Authoring, p, out var feet)) return feet;
            return p;
        }

        public void EndDrag()
        {
            if (movingRope != null) FinishRopeDrag();
            if (groupItems != null) FinishGroupDrag();
            resizing = false;
            if (dragged == null) return;
            var item = dragged;
            dragged = null;
            RecordChange(item, dragStart);
        }

        void RecordChange(Transform item, Values before)
        {
            var after = new Values(item);
            if (before.Equals(after)) return;
            Record(new Edit { undo = () => { before.Apply(item); Selected = item; }, redo = () => { after.Apply(item); Selected = item; } });
        }

        public void SetProperties(Vector2 position, Vector2 size, float mass)
        {
            if (MapWorkbench.TrialActive) return;
            EndDrag();
            if (Selected == null) return;
            if (!MapDefinition.Finite(position.x) || !MapDefinition.Finite(position.y)
                || (CanResize && (!MapDefinition.Finite(size.x) || !MapDefinition.Finite(size.y) || size.x <= 0 || size.y <= 0))
                || (CanEditMass && (!MapDefinition.Finite(mass) || mass <= 0)))
            { Status = "유효한 좌표와 0보다 큰 크기·질량을 입력하세요."; return; }
            var before = new Values(Selected);
            Selected.position = position;
            if (CanResize) Selected.localScale = new Vector3(size.x, size.y, 1);
            if (CanEditMass)
            {
                var box = Selected.GetComponent<MapPhysicalBoxHandle>();
                box.Mass = mass;
                RefreshOutline(box);
            }
            RecordChange(Selected, before);
        }

        public void AddTerrain(Vector2 position) => Run(() =>
        {
            RequireLoaded();
            Vector2 center = Authoring.gridSnap ? (Vector2)MapPlacementSnap.SnapPosition(position, Authoring.gridStep) : position;
            var created = MapAuthoringOperations.AddBox(Authoring, center).transform;
            TrackAdded(created);
        });

        public void AddPhysical(Vector2 position, MapPhysicalBoxPreset preset) => Run(() =>
        {
            RequireLoaded();
            if (Usage != MapUsage.Match) throw new InvalidOperationException("경기 맵에서 물리 상자를 추가하세요.");
            var created = MapPhysicalBoxTools.CreatePreset(Authoring, preset, position).transform;
            created.position = Snapped(created, position);
            TrackAdded(created);
        });

        void TrackAdded(Transform item)
        {
            RefreshDraftObjectColors();
            var parent = item.parent;
            var previous = Selected;
            Selected = item;
            Record(new Edit
            {
                stored = new[] { item },
                undo = () => { item.SetParent(Authoring.transform, false); item.gameObject.SetActive(false); Selected = previous; },
                redo = () => { item.SetParent(parent, false); item.gameObject.SetActive(true); Selected = item; }
            });
        }

        void RequireLoaded()
        {
            if (Authoring.definition == null || Authoring.LoadedId != Authoring.definition.Id)
                throw new InvalidOperationException("목록에서 맵을 불러오세요.");
        }

        bool Run(Action action)
        {
            if (MapWorkbench.TrialActive) { Status = "시험을 마치고 편집으로 돌아오세요."; return false; }
            EndDrag();
            try { action(); return true; }
            catch (Exception e) { Status = e.Message; return false; }
        }

        public bool Save()
        {
            bool saved = Run(() =>
            {
                RequireLoaded();
                var map = Authoring.definition;
                string notice = null;
                if (map == newDraft)
                {
                    string stem = Knockbox.Presentation.SceneObjectName.FileStem(Title);
                    var path = AssetDatabase.GenerateUniqueAssetPath(MapAuthoringOperations.Folder + "/Map_" + stem + ".asset");
                    MapAuthoringOperations.DuplicateTo(Authoring, path, ApplyWorkbenchDraft, Title);
                    // Keep undo history and scene handles when the first file acquires its permanent ID.
                    ReleaseNewMap();
                    map = Authoring.definition;
                }
                else
                {
                    string path = AssetDatabase.GetAssetPath(map);
                    if (string.IsNullOrEmpty(path)) throw new InvalidOperationException("임시 맵입니다. 사본 저장으로 맵 파일을 만드세요.");
                    if (EditorJsonUtility.ToJson(map) != assetBaseline)
                        throw new InvalidOperationException("작업 중 원본 맵이 변경되었습니다. 현재 배치를 사본으로 저장하거나 원본을 다시 불러오세요.");
                    if (map.Usage != Usage && (Authoring.catalog != null && Authoring.catalog.Maps.Contains(map)
                        || AssetDatabase.GetDependencies(MapAuthoringOperations.MainPath, false).Contains(path)))
                        throw new InvalidOperationException("게임에서 이 용도로 사용하는 맵입니다. 바꾼 용도는 사본으로 저장하세요.");
                    notice = MapAuthoringOperations.Save(Authoring, ApplyWorkbenchDraft);
                }
                assetBaseline = EditorJsonUtility.ToJson(map);
                savedCursor = cursor;
                if (AssetDatabase.GetAssetPath(map) == SessionState.GetString(ReturnMap, ""))
                    SessionState.SetBool(NeedsRefresh, true);
                MarkThemeSaved();
                UpdateSavedLabel();
                Status = notice ?? (map.DisplayName + " · " + SavedLabel);
            });
            SaveFailed = !saved;
            return saved;
        }

        public bool SaveAs()
        {
            var original = Authoring.definition;
            if (!Run(() => { RequireLoaded(); MapAuthoringOperations.DuplicateTo(Authoring, chooseCopyPath(), ApplyWorkbenchDraft,
                newDraft != null || Title != original.DisplayName ? Title : null); }))
            { SaveFailed = true; return false; }
            if (Authoring.definition == original) { Status = "사본 저장을 취소했습니다."; return false; }
            ResetHistory(false);
            Status = "사본을 저장했습니다. " + Authoring.definition.DisplayName;
            return true;
        }

        public bool Load(MapDefinition map)
        {
            if (MapWorkbench.TrialActive) return false;
            EndDrag();
            if (map == null) { Status = "불러올 맵을 선택하세요."; return false; }
            if (Dirty && !confirmDiscard())
            { Status = "불러오기를 취소했습니다."; return false; }
            return Run(() =>
            {
                var errors = map.Validate();
                bool incompleteReward = errors.Count > 0 && CanCompleteReward(map);
                if (errors.Count > 0 && !incompleteReward) throw new InvalidOperationException(string.Join("\n", errors));
                Undo.IncrementCurrentGroup();
                int group = Undo.GetCurrentGroup();
                var original = Authoring.definition;
                try
                {
                    Authoring.definition = map;
                    MapAuthoringOperations.Open(Authoring, incompleteReward);
                }
                catch
                {
                    Undo.RevertAllDownToGroup(group);
                    Authoring.definition = original;
                    throw;
                }
                Selected = null;
                ResetHistory(incompleteReward);
                Status = incompleteReward ? "비석 배치를 완성한 뒤 저장하세요." : "불러왔습니다. " + map.DisplayName;
            });
        }
    }
}
