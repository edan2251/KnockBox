using System;
using System.IO;
using System.Linq;
using Knockbox.Game.Maps;
using UnityEditor;

namespace Knockbox.EditorTools
{
    public sealed partial class MapWorkbenchSession
    {
        public bool IsRegistered(MapDefinition map) => map != null && Authoring.catalog != null && Authoring.catalog.Maps.Contains(map);

        public bool SetRegistration(MapDefinition map, bool register) => Run(() =>
        {
            if (map == null || !AssetDatabase.IsMainAsset(map))
                throw new InvalidOperationException("등록할 경기 맵을 먼저 저장하세요.");
            if (Authoring.catalog == null || !AssetDatabase.IsMainAsset(Authoring.catalog))
                throw new InvalidOperationException("제작기에 저장된 정식 경기 목록을 연결하세요.");
            MapAuthoringOperations.SetRegistration(Authoring.catalog, map, register);
            string name = string.IsNullOrWhiteSpace(map.DisplayName) ? map.name : map.DisplayName;
            Status = register ? name + " · 새 방이나 연습을 시작할 때 사용합니다." : name + " · 경기 등록을 해제했습니다. 맵 파일은 보관됩니다.";
        });

        // Check when opening the confirmation and again at the file operation. The Inspector
        // can register a map or change a scene reference while the chooser is on screen.
        public string MapDeletionBlockReason(MapDefinition map)
        {
            if (map == null) return "목록에서 삭제할 맵을 다시 선택하세요.";
            string path = AssetDatabase.GetAssetPath(map);
            if (!path.StartsWith("Assets/", StringComparison.Ordinal) || !AssetDatabase.IsMainAsset(map))
                return "프로젝트에 저장된 독립 맵 파일을 선택하세요.";
            if (MapAuthoringOperations.ProtectedReason(map) != null)
                return "제작·검증의 기준이 되는 원본 맵입니다.";
            if (AssetDatabase.AssetPathToGUID(path) == SessionState.GetString(EntryMapGuid, "")
                || AssetDatabase.GetDependencies(MapAuthoringOperations.ScenePath, false).Contains(path))
                return "MapAuthoring 씬의 시작 맵입니다. 제작기에서 다른 시작 맵을 지정하고 씬을 저장한 뒤 삭제할 수 있습니다.";
            if (Authoring.catalog != null && Authoring.catalog.Maps.Contains(map))
                return Authoring.catalog.name + " 경기 목록에 등록되어 있습니다. 목록에서 뺀 뒤 삭제할 수 있습니다.";

            var owners = AssetDatabase.FindAssets("t:MapCatalog t:MapDefinition t:Scene t:Prefab", new[] { "Assets" });
            foreach (string id in owners)
            {
                string owner = AssetDatabase.GUIDToAssetPath(id);
                if (owner == path) continue;
                var type = AssetDatabase.GetMainAssetTypeAtPath(owner);
                // Check live map/catalog references as well as the saved dependencies.
                if (type == typeof(MapCatalog) && AssetDatabase.LoadAssetAtPath<MapCatalog>(owner).Maps.Contains(map))
                    return Path.GetFileNameWithoutExtension(owner) + " 경기 목록에 등록되어 있습니다. 목록에서 뺀 뒤 삭제할 수 있습니다.";
                if (type == typeof(MapDefinition) && AssetDatabase.LoadAssetAtPath<MapDefinition>(owner).ResultGlyphs == map)
                    return Path.GetFileNameWithoutExtension(owner) + " 맵이 점수 글자 틀로 사용하고 있습니다.";
                if (AssetDatabase.GetDependencies(owner, false).Contains(path))
                    return Path.GetFileNameWithoutExtension(owner) + "에서 사용하는 맵입니다. 해당 연결을 바꾸고 저장한 뒤 삭제할 수 있습니다.";
            }
            if (!AssetDatabase.IsOpenForEdit(map) || !File.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReadOnly) != 0)
                return "맵 파일의 쓰기 권한을 확인하세요.";
            return null;
        }

        public bool TrashMap(string guid, string confirmedPath) => Run(() =>
        {
            if (string.IsNullOrEmpty(guid) || string.IsNullOrEmpty(confirmedPath) || AssetDatabase.GUIDToAssetPath(guid) != confirmedPath)
                throw new InvalidOperationException("맵 파일이 이동되거나 변경됐습니다. 목록에서 다시 선택하세요.");
            var map = AssetDatabase.LoadAssetAtPath<MapDefinition>(confirmedPath);
            string reason = MapDeletionBlockReason(map);
            if (reason != null) throw new InvalidOperationException(reason);
            string name = string.IsNullOrWhiteSpace(map.DisplayName) ? map.name : map.DisplayName;
            bool current = Authoring.definition == map;
            if (!AssetDatabase.MoveAssetToTrash(confirmedPath))
                throw new IOException("휴지통으로 이동하지 못했습니다. 파일의 위치와 쓰기 권한을 확인하세요.");

            if (current)
            {
                Selected = null;
                Authoring.definition = null;
                MapAuthoringOperations.ClearGeometry(Authoring);
                MapAuthoringOperations.LoadReward(Authoring);
                Authoring.MarkLoaded();
                ShowThemeBackground(false);
                ResetHistory(false);
            }
            Status = name + " 맵을 휴지통으로 옮겼습니다.";
        });
    }
}
