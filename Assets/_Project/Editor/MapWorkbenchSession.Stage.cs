using System;
using System.Collections.Generic;
using System.Linq;
using Knockbox.Game.Maps;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Knockbox.EditorTools
{
    public sealed partial class MapWorkbenchSession
    {
        MapDefinition newDraft;
        public string Title { get; private set; }
        public int Columns { get; private set; }
        public int Rows { get; private set; }
        public MapUsage Usage { get; private set; }
        public string Podium { get; private set; }
        RewardStageSettings rewardTiming;
        bool standInitialized;
        ResultsStageSettings resultTiming;
        public RewardStageSettings RewardTiming => rewardTiming.Clone();
        public ResultsStageSettings ResultTiming => resultTiming.Copy();

        void ResetStageDraft()
        {
            var map = Authoring.definition;
            Title = map?.DisplayName;
            Columns = map != null ? map.Columns : 36;
            Rows = map != null ? map.Rows : 20;
            Usage = map != null ? map.Usage : MapUsage.Match;
            standInitialized = Authoring.LoadedReward;
            Podium = map?.PodiumBoxId;
            rewardTiming = map != null ? map.Reward.Clone() : new RewardStageSettings();
            resultTiming = map != null ? map.ResultsStage.Copy() : new ResultsStageSettings();
        }

        public bool CreateMap(MapUsage usage, string title, int width, int height)
        {
            if (MapWorkbench.TrialActive) return false;
            return Run(() =>
            {
                CheckInfo(title, width, height, usage);
                var template = MapWorkbenchLightDefaults.StageMap(usage);
                var copy = Object.Instantiate(template);
                try
                {
                    copy.name = title.Trim();
                    copy.MakeEditableCopy(Guid.NewGuid().ToString("N"), copy.name);
                    if (!Load(copy)) throw new InvalidOperationException(Status);
                    newDraft = copy;
                    Columns = width;
                    Rows = height;
                    savedCursor = -1;
                    SavedLabel = "";
                    Status = "새 맵을 열었습니다. 저장하면 맵 목록에 추가됩니다.";
                }
                finally { if (Authoring.definition != copy) Object.DestroyImmediate(copy); }
            });
        }

        static void CheckInfo(string title, int width, int height, MapUsage usage)
        {
            if (string.IsNullOrWhiteSpace(title) || width < 4 || height < 4 || !Enum.IsDefined(typeof(MapUsage), usage))
                throw new ArgumentException("맵 이름과 4 이상인 가로·세로 칸 수를 입력하세요.");
        }

        public bool SetMapInfo(string title, int width, int height, MapUsage usage) => Run(() =>
        {
            RequireLoaded();
            CheckInfo(title, width, height, usage);
            var before = (Title, Columns, Rows, Usage, Podium);
            var after = (title.Trim(), width, height, usage, usage == Usage || usage == MapUsage.Results ? Podium : "");
            if (before.Equals(after)) return;
            var dormantSteles = Array.Empty<MapBox>();
            if (usage == MapUsage.Reward && !standInitialized && Authoring.RewardHandles().Length == 0)
            {
                var source = Authoring.definition;
                dormantSteles = Enumerable.Range(0, source.SteleCount).Select(i => source.Stele(i).ToBox()).ToArray();
                foreach (var stone in dormantSteles) stone.ToBox();
            }
            // Keep the same stele handles across undo, including any cuts or repositioning.
            void Apply((string name, int width, int height, MapUsage usage, string podium) info)
            {
                bool changed = Usage != info.usage;
                (Title, Columns, Rows, Usage, Podium) = info;
                if (!changed) return;
                bool reward = Usage == MapUsage.Reward;
                if (reward)
                {
                    MapAuthoringOperations.EnsureRewardObjects(Authoring);
                    if (!standInitialized)
                    {
                        Authoring.rewardStand.position = dormantSteles.Length > 0 ? (Vector3)Authoring.definition.LoserStand : Authoring.spawn0.position;
                        for (int i = 0; i < dormantSteles.Length; i++) MapAuthoringOperations.CreateStele(Authoring, dormantSteles[i], i);
                        standInitialized = true;
                    }
                }
                Authoring.MarkRewardLoaded(reward);
                if (Authoring.rewardRoot != null) Authoring.rewardRoot.gameObject.SetActive(reward);
                if (Authoring.rewardStand != null) Authoring.rewardStand.gameObject.SetActive(reward);
                if (Selected != null && !Selected.gameObject.activeInHierarchy) Selected = null;
                if (lightHandle != null) lightHandle.SetParent(reward ? Authoring.rewardStand : Authoring.transform, true);
                refreshShadowTerrain = previewShadows;
            }
            // Establish the light in the old coordinate system before changing its reference foot.
            _ = LightHandle;
            Apply(after);
            Record(new Edit { undo = () => Apply(before), redo = () => Apply(after) });
        });

        public bool AddStele() => Run(() =>
        {
            RequireLoaded();
            if (Usage != MapUsage.Reward || !Authoring.LoadedReward) throw new InvalidOperationException("모놀리스 맵을 선택하세요.");
            if (Authoring.RewardHandles().Length >= MapDefinition.RewardSteleCount) throw new InvalidOperationException("비석 세 개가 모두 배치되어 있습니다.");
            TrackAdded(MapAuthoringOperations.AppendStele(Authoring).transform);
        });

        static bool CanCompleteReward(MapDefinition map)
        {
            if (!map.IsRewardMap || map.SteleCount >= MapDefinition.RewardSteleCount) return false;
            var layout = Object.Instantiate(map);
            try
            {
                // Open the existing geometry only when the world itself is sound and each remaining outline is drawable.
                layout.MakeEditableCopy(map.Id, map.DisplayName);
                layout.SaveReward(false, Array.Empty<RewardStele>(), map.LoserStand);
                if (layout.Validate().Count > 0) return false;
                for (int i = 0; i < map.SteleCount; i++)
                {
                    var stone = map.Stele(i);
                    if (stone.vertices == null || stone.vertices.Length < 3) return false;
                    stone.ToBox().ToBox();
                }
                return true;
            }
            catch (ArgumentException) { return false; }
            finally { Object.DestroyImmediate(layout); }
        }

        public bool SetPodium(MapBoxHandle terrain) => Run(() =>
        {
            RequireLoaded();
            if (Usage != MapUsage.Results || terrain != null && (terrain.transform.parent != Authoring.terrainRoot || !terrain.isActiveAndEnabled))
                throw new InvalidOperationException("결과 맵의 지형을 선택하세요.");
            var before = Podium;
            var after = terrain != null ? terrain.Id : "";
            if (before == after) return;
            Podium = after;
            Record(new Edit { undo = () => Podium = before, redo = () => Podium = after });
        });

        internal static bool ValidRewardTiming(RewardStageSettings r) =>
            Enum.IsDefined(typeof(RewardRiseOrder), r.riseOrder) && r.riseSeconds >= .15f &&
            new[] { r.loserDropAt, r.riseAt, r.riseStagger, r.riseSeconds, r.lightOnDelay }.All(x => MapDefinition.Finite(x) && x >= 0);

        public bool SetRewardTiming(float drop, float rise, float stagger, float duration, float lightDelay, RewardRiseOrder order) => Run(() =>
        {
            RequireLoaded();
            var before = rewardTiming;
            var after = before.Clone();
            after.riseOrder = order;
            (after.loserDropAt, after.riseAt, after.riseStagger, after.riseSeconds, after.lightOnDelay) = (drop, rise, stagger, duration, lightDelay);
            if (Usage != MapUsage.Reward || !ValidRewardTiming(after)) throw new ArgumentException("시점과 간격은 0 이상, 상승 시간은 0.15초 이상으로 입력하세요.");
            if (JsonUtility.ToJson(before) == JsonUtility.ToJson(after)) return;
            rewardTiming = after;
            Record(new Edit { undo = () => rewardTiming = before, redo = () => rewardTiming = after });
        });

        public bool SetResultsTiming(int podium, int winner, int loser, int fall, int sign, int unlock) => Run(() =>
        {
            RequireLoaded();
            if (Usage != MapUsage.Results || podium < 0 || winner < 0 || loser < 0 || fall < 1 || sign < 0 || unlock < 1)
                throw new ArgumentException("장면 시점은 0 이상, 선수 낙하 시간과 조작 시작은 1틱 이상으로 입력하세요.");
            var before = resultTiming;
            var after = before.Copy();
            (after.podiumRumbleTick, after.winnerDropTick, after.loserDropTick, after.fighterFallTicks, after.signDropTick, after.unlockTick) = (podium, winner, loser, fall, sign, unlock);
            if (JsonUtility.ToJson(before) == JsonUtility.ToJson(after)) return;
            resultTiming = after;
            Record(new Edit { undo = () => resultTiming = before, redo = () => resultTiming = after });
        });

        void ApplyWorkbenchDraft(MapDefinition draft)
        {
            if (Title != draft.DisplayName || Columns != draft.Columns || Rows != draft.Rows || Usage != draft.Usage || Podium != draft.PodiumBoxId)
                draft.SetAuthoringInfo(Title, Columns, Rows, Usage, Podium);
            if (Usage == MapUsage.Reward && Authoring.LoadedReward)
                draft.SaveReward(true, Authoring.ReadSteles(), Authoring.rewardStand.position);
            var r = draft.Reward;
            r.riseOrder = rewardTiming.riseOrder;
            (r.loserDropAt, r.riseAt, r.riseStagger, r.riseSeconds, r.lightOnDelay) =
                (rewardTiming.loserDropAt, rewardTiming.riseAt, rewardTiming.riseStagger, rewardTiming.riseSeconds, rewardTiming.lightOnDelay);
            draft.SetResultsStage(resultTiming);
            ApplyThemeDraft(draft);
        }

        public List<(string message, Transform target)> CheckPlacement()
        {
            var report = new List<(string, Transform)>();
            MapDefinition draft = null;
            try
            {
                RequireLoaded();
                var handles = Authoring.GetComponentsInChildren<Transform>();
                foreach (var message in Authoring.ValidatePlacement())
                    report.Add((message, handles.FirstOrDefault(t => message.EndsWith(": " + t.name, StringComparison.Ordinal))));
                if (report.Count > 0) return report;
                draft = MapAuthoringOperations.Draft(Authoring);
                ApplyWorkbenchDraft(draft);
                var targets = new Dictionary<string, Transform>();
                foreach (var t in handles)
                {
                    string id = t == Authoring.spawn0 ? "@P1" : t == Authoring.spawn1 ? "@P2" :
                        t.GetComponent<MapBoxHandle>()?.Id ?? t.GetComponent<MapPhysicalBoxHandle>()?.Id ?? t.GetComponent<MapRopeHandle>()?.Id;
                    if (!string.IsNullOrEmpty(id)) targets[id] = t;
                }
                var locations = new Dictionary<string,string>();
                var errors = draft.Validate(.72f, (message, id) => locations[message] = id);
                foreach (var error in errors)
                {
                    Transform item = null;
                    if (locations.TryGetValue(error, out var id) && id != null) targets.TryGetValue(id, out item);
                    report.Add((error, item));
                }
            }
            catch (Exception e) { report.Add((e.Message, null)); }
            finally { if (draft != null) Object.DestroyImmediate(draft); }
            return report;
        }

        void ReleaseNewMap()
        {
            if (newDraft == null || newDraft == Authoring.definition) return;
            Object.DestroyImmediate(newDraft);
            newDraft = null;
        }

        internal void CloseWorkspace()
        {
            if (newDraft != null) { Object.DestroyImmediate(newDraft); newDraft = null; }
        }
    }
}
