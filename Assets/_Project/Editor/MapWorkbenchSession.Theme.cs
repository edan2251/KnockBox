using Knockbox.Game.Maps;
using Knockbox.Game.UI;
using Knockbox.Presentation;
using Knockbox.Simulation;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Knockbox.EditorTools
{
    public sealed partial class MapWorkbenchSession
    {
        MapThemeSettings themeDraft, savedTheme;
        ArenaTheme previewPalette;
        BackgroundView themeBackground;
        PropShadowView propShadowPreview, lastShadowTarget;
        MapDefinition shadowMap;
        ResultGlyphLibrary shadowGlyphs;
        Material shadowMaterial, surfaceMaterial;
        Vector2 lastShadowLight;
        readonly List<MapPhysicalBoxHandle> shadowHandles = new List<MapPhysicalBoxHandle>();
        readonly List<MapPhysicalBox> shadowBoxes = new List<MapPhysicalBox>();
        readonly List<PropDef> shadowBodies = new List<PropDef>();
        bool showThemeBackground, previewShadows, refreshShadowTerrain, previewMotes;
        int lastMoteFrame = -1;
        Transform lightHandle;
        Vector2 savedLight, bakedLight;

        public MapThemeMode ThemeMode => themeDraft.mode;
        public MapThemePreset ThemePreset => themeDraft.preset;
        public ArenaTheme PreviewPalette => previewPalette;
        public MapThemeSettings CopyTheme() => themeDraft.Copy();
        public bool LightSelected => lightHandle != null && Selected == lightHandle;
        Vector2 LightFoot => Authoring.rewardStand != null ? (Vector2)Authoring.rewardStand.position : Authoring.definition.LoserStand;
        public Vector2 LightPosition => lightHandle != null ? (Vector2)lightHandle.position : SavedLightPosition();

        Vector2 SavedLightPosition() => Authoring.definition != null && Usage == MapUsage.Reward
            ? CardPickLayout.FixedLight(LightFoot, 0, savedLight.y, savedLight.x) : savedLight;

        public Transform LightHandle
        {
            get
            {
                if (Authoring.definition == null) return null;
                if (lightHandle != null) return lightHandle;
                var obj = new GameObject("Workbench_Light");
                if (obj.scene != Authoring.gameObject.scene) SceneManager.MoveGameObjectToScene(obj, Authoring.gameObject.scene);
                lightHandle = obj.transform;
                ResetLightHandle();
                obj.hideFlags = HideFlags.HideInHierarchy | HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild;
                return lightHandle;
            }
        }

        void ResetLightHandle()
        {
            if (lightHandle == null) return;
            bool followStand = Authoring.definition != null && Usage == MapUsage.Reward && Authoring.rewardStand != null;
            lightHandle.SetParent(followStand ? Authoring.rewardStand : Authoring.transform, false);
            lightHandle.position = SavedLightPosition();
        }

        public void PlaceLight(Vector2 world)
        {
            if (MapWorkbench.TrialActive || LightHandle == null || !MapDefinition.Finite(world.x) || !MapDefinition.Finite(world.y)) return;
            Select(LightHandle);
            SetProperties(Snapped(LightHandle, world), Vector2.one, 0);
        }

        public bool ApplyDefaultLight(MapUsage preset) => Run(() =>
        {
            RequireLoaded();
            var position = MapWorkbenchLightDefaults.Position(preset, Authoring.definition, LightFoot, Usage == MapUsage.Reward);
            if (!MapDefinition.Finite(position.x) || !MapDefinition.Finite(position.y))
                throw new System.InvalidOperationException("원본 맵의 조명 좌표를 확인하세요.");
            bool same = LightPosition.Equals(position);
            Select(LightHandle);
            SetProperties(position, Vector2.one, 0);
            var label = MapWorkbenchLightDefaults.Label(preset);
            var message = same ? $"이미 {label} 기본 위치입니다." : $"{label} 기본 위치를 적용했습니다.";
            Status = $"{message}  X {position.x:0.###}   Y {position.y:0.###}";
        });

        public bool CancelLightDrag()
        {
            if (dragged == null || dragged != lightHandle) return false;
            dragStart.Apply(dragged);
            dragged = null;
            return true;
        }

        void ResetThemeDraft()
        {
            shadowMap = null;
            themeDraft = Authoring.definition?.Metadata().MapTheme?.Copy() ?? new MapThemeSettings();
            savedLight = Authoring.definition != null ? Authoring.definition.ReadAuthoredLight() : Vector2.zero;
            ResetLightHandle();
            MarkThemeSaved();
            RefreshThemePreview();
        }

        void MarkThemeSaved()
        {
            savedTheme = themeDraft.Copy();
            if (Authoring.definition != null) savedLight = Authoring.definition.ReadAuthoredLight();
        }

        void ApplyThemeDraft(MapDefinition draft)
        {
            if (!themeDraft.SameSettings(savedTheme)) draft.SetMapTheme(themeDraft);
            if (lightHandle != null && (!LightPosition.Equals(SavedLightPosition()) || Usage != Authoring.definition.Usage))
                draft.SetAuthoredLight(draft.IsRewardMap ? LightPosition - LightFoot : LightPosition);
        }

        public bool SetTheme(MapThemeSettings settings) => Run(() =>
        {
            RequireLoaded();
            if (settings == null) throw new System.ArgumentNullException(nameof(settings));
            var errors = settings.Validate();
            if (errors.Count != 0) throw new System.ArgumentException(string.Join("\n", errors));
            if (settings.SameSettings(themeDraft)) return;
            var before = themeDraft;
            var after = settings.Copy();
            UseTheme(after);
            Record(new Edit { undo = () => UseTheme(before), redo = () => UseTheme(after) });
        });

        void UseTheme(MapThemeSettings value)
        {
            themeDraft = value;
            RefreshThemePreview();
        }

        void RefreshThemePreview()
        {
            if (Authoring.definition == null || Authoring.palette == null) return;
            previewPalette = themeDraft.Resolve(Authoring.palette, Authoring.definition.Metadata().Theme);
            RefreshDraftObjectColors();
            if (showThemeBackground) RefreshThemeBackground();
        }

        void RefreshDraftObjectColors()
        {
            if (Authoring.terrainRoot != null && Authoring.shapes != null && Authoring.definition != null)
                MapAuthoringOperations.RefreshPreviewColors(Authoring, previewPalette);
        }

        public void ShowThemeBackground(bool show, bool shadows = false, bool motes = false)
        {
            previewMotes = motes;
            if (showThemeBackground == show && previewShadows == shadows)
            {
                if (show && themeBackground != null)
                {
                    themeBackground.SetMoteVisibility(motes ? 1 : 0);
                    if (motes && lastMoteFrame != Time.frameCount)
                    {
                        lastMoteFrame = Time.frameCount;
                        themeBackground.Tick(Time.unscaledDeltaTime);
                    }
                    if (refreshShadowTerrain || (dragged == null && !bakedLight.Equals(LightPosition))) RefreshThemeBackground();
                    else if (!themeBackground.LightPosition.Equals(LightPosition)) themeBackground.SetLight(LightPosition);
                    if (previewShadows && propShadowPreview != null) RefreshPlacementShadows(propShadowPreview, themeBackground.ShadowMaterial, themeBackground.SurfaceBackground);
                }
                return;
            }
            showThemeBackground = show;
            previewShadows = shadows;
            if (show) RefreshThemeBackground();
            else if (themeBackground != null) themeBackground.gameObject.SetActive(false);
        }

        void RefreshThemeBackground()
        {
            refreshShadowTerrain = false;
            // The preview lives with the Play scene. The game renderer owns its temporary sprites and materials.
            if (!Application.isPlaying) return;
            var map = Authoring.definition;
            if (map == null || Authoring.shapes == null || Authoring.palette == null || map.Validate().Count != 0)
            {
                if (themeBackground != null) themeBackground.gameObject.SetActive(false);
                return;
            }
            if (themeBackground == null)
            {
                var root = new GameObject("Workbench_Background") { hideFlags = HideFlags.DontSave };
                root.transform.SetParent(Authoring.transform, false);
                themeBackground = root.AddComponent<BackgroundView>();
            }
            themeBackground.gameObject.SetActive(true);
            var meta = map.Metadata();
            var arena = map.ToArena();
            if (previewShadows)
            {
                // While a placement is incomplete, keep the saved terrain and project the live box silhouettes over it.
                MapDefinition layout = null;
                try
                {
                    layout = MapAuthoringOperations.Draft(Authoring);
                    ApplyWorkbenchDraft(layout);
                    if (layout.Validate().Count == 0) arena = layout.ToArena();
                }
                catch (System.InvalidOperationException) { /* Keep the last saved terrain. */ }
                finally { if (layout != null) Object.DestroyImmediate(layout); }
            }
            bakedLight = LightPosition;
            themeBackground.Build(arena, previewPalette, Authoring.palette, Authoring.shapes, bakedLight, meta.Shadow);
            themeBackground.SetShadowVisibility(previewShadows ? 1 : 0);
            themeBackground.SetMoteVisibility(previewMotes ? 1 : 0);
            if (previewShadows && propShadowPreview == null)
            {
                var owner = new GameObject("Workbench_Prop_Shadows");
                owner.transform.SetParent(themeBackground.transform, false);
                propShadowPreview = owner.AddComponent<PropShadowView>();
            }
            if (propShadowPreview != null)
            {
                propShadowPreview.gameObject.SetActive(previewShadows);
                if (previewShadows) RefreshPlacementShadows(propShadowPreview, themeBackground.ShadowMaterial, themeBackground.SurfaceBackground);
            }
        }

        // One renderer owns the preview mesh. Read existing handles directly, including the current drag or resize.
        public void RefreshPlacementShadows(PropShadowView target, Material material, Material background = null)
        {
            var map = Authoring.definition;
            if (map == null) { target.Clear(); shadowMap = null; return; }
            bool mapChanged = shadowMap != map;
            if (mapChanged) shadowGlyphs = map.ResultGlyphs != null ? new ResultGlyphLibrary(map.ResultGlyphs) : null;
            shadowHandles.Clear();
            if (Authoring.physicsRoot != null) Authoring.physicsRoot.GetComponentsInChildren(false, shadowHandles);
            bool changed = mapChanged || shadowHandles.Count != shadowBoxes.Count || target != lastShadowTarget
                || material != shadowMaterial || background != surfaceMaterial || !lastShadowLight.Equals(LightPosition);
            for (int i = 0; i < shadowHandles.Count; i++)
            {
                var handle = shadowHandles[i];
                var box = handle.Read();
                if (i >= shadowBoxes.Count)
                {
                    shadowBoxes.Add(box);
                    shadowBodies.Add(box.ToProp(handle.Order, shadowGlyphs));
                }
                else if (mapChanged || !shadowBoxes[i].Equals(box))
                {
                    shadowBoxes[i] = box;
                    shadowBodies[i] = box.ToProp(handle.Order, shadowGlyphs);
                    changed = true;
                }
            }
            int count = shadowHandles.Count;
            if (shadowBoxes.Count > count)
            {
                shadowBoxes.RemoveRange(count, shadowBoxes.Count - count);
                shadowBodies.RemoveRange(count, shadowBodies.Count - count);
            }
            if (!changed) return;
            shadowMap = map;
            lastShadowTarget = target;
            shadowMaterial = material;
            surfaceMaterial = background;
            lastShadowLight = LightPosition;
            target.RenderPlacement(shadowBodies, map.Columns, map.Rows, lastShadowLight, material, background);
        }
    }
}
