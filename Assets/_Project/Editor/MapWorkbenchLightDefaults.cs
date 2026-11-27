using System;
using System.Collections.Generic;
using System.Linq;
using Knockbox.Game.Maps;
using Knockbox.Game.UI;
using UnityEditor;
using UnityEngine;

namespace Knockbox.EditorTools
{
    internal static class MapWorkbenchLightDefaults
    {
        internal static string Label(MapUsage usage) => usage switch
        {
            MapUsage.Lobby => "메인 · 로비",
            MapUsage.Match => "인게임",
            MapUsage.Reward => "모놀리스",
            MapUsage.Results => "결과",
            _ => throw new ArgumentOutOfRangeException(nameof(usage))
        };

        // Main directly references one lobby, reward and results map, the selected arena and its rotation.
        // Read only direct references. Digits referenced by the results map are themselves map assets.
        // Opening Main just to inspect its components would activate another scene's global light.
        internal static Vector2 Position(MapUsage preset, MapDefinition edited, Vector2 editedFoot, bool? reward = null)
        {
            var source = StageMap(preset, edited);
            var light = source.ReadAuthoredLight();
            if (preset != MapUsage.Reward) return light;
            var foot = (reward ?? edited.IsRewardMap) ? editedFoot : source.LoserStand;
            return CardPickLayout.FixedLight(foot, 0, light.y, light.x);
        }

        internal static MapDefinition StageMap(MapUsage preset, MapDefinition edited = null)
        {
            var paths = AssetDatabase.GetDependencies(MapAuthoringOperations.MainPath, false);
            MapDefinition source = null;
            if (preset == MapUsage.Match)
            {
                var catalog = Unique(References<MapCatalog>(paths), "정식 경기 목록");
                if (catalog != null && catalog.Maps.Count > 0)
                {
                    source = catalog.Maps.Contains(edited) ? edited : catalog.Maps[0];
                    if (source == null || source.Usage != MapUsage.Match)
                        throw new InvalidOperationException("정식 경기 목록의 기본 경기장을 확인하세요.");
                }
            }
            if (source == null)
                source = Unique(References<MapDefinition>(paths).Where(map => map.Usage == preset), "같은 용도의 맵");
            if (source == null)
                throw new InvalidOperationException("Main에 이 용도의 맵이 연결되어 있는지 확인하세요.");

            return source;
        }

        static IEnumerable<T> References<T>(string[] paths) where T : UnityEngine.Object =>
            paths.Where(path => AssetDatabase.GetMainAssetTypeAtPath(path) == typeof(T))
                .Select(AssetDatabase.LoadAssetAtPath<T>);

        static T Unique<T>(IEnumerable<T> candidates, string label) where T : UnityEngine.Object
        {
            var matches = candidates.Take(2).ToArray();
            if (matches.Length > 1)
                throw new InvalidOperationException("Main에 " + label + "이 여러 개 연결되어 있습니다. 기본으로 쓸 연결을 확인하세요.");
            return matches.FirstOrDefault();
        }
    }
}
