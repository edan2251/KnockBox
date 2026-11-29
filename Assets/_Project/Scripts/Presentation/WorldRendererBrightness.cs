using System;
using System.Collections.Generic;
using UnityEngine;

namespace Knockbox.Presentation
{
    /// <summary>
    /// 지정한 월드 오브젝트만 감광한다. 원본 재질과 SpriteRenderer.color를 보존하므로
    /// UI 초상·피격 플래시·외곽선·알파에 누적 곱셈이 남지 않는다. 맵 생성 때만 대상을 수집한다.
    /// </summary>
    public sealed class WorldRendererBrightness : IDisposable
    {
        sealed class Target
        {
            public Renderer Renderer;
            public Material[] Dimmed;
        }
        sealed class Tint
        {
            public Material Material;
            public int Property;
            public Color Original;
        }
        readonly List<Target> targets = new List<Target>();
        readonly Dictionary<Material, Tint> variants = new Dictionary<Material, Tint>();
        readonly Dictionary<Material, Material> originalByVariant = new Dictionary<Material, Material>();
        static readonly int SpriteTint = Shader.PropertyToID("_Color");
        static readonly int ModelTint = Shader.PropertyToID("_BaseColor");
        public float Brightness { get; private set; } = 1;

        public void Rebuild(params Transform[] roots)
        {
            Dispose();
            foreach (var root in roots)
            {
                if (root == null) continue;
                foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
                {
                    var dimmed = renderer.sharedMaterials;
                    bool supported = false;
                    for (int i = 0; i < dimmed.Length; i++)
                    {
                        var material = dimmed[i];
                        if (material == null) continue;
                        int property = material.HasProperty(SpriteTint) ? SpriteTint
                            : material.HasProperty(ModelTint) ? ModelTint : 0;
                        if (property == 0) continue;
                        if (!variants.TryGetValue(material, out var tint))
                        {
                            tint = new Tint { Material = new Material(material)
                                { name = material.name + " (round preparation)", hideFlags = HideFlags.HideAndDontSave },
                                Property = property, Original = material.GetColor(property) };
                            variants.Add(material, tint);
                            originalByVariant.Add(tint.Material, material);
                        }
                        dimmed[i] = tint.Material;
                        supported = true;
                    }
                    if (supported) targets.Add(new Target { Renderer = renderer, Dimmed = dimmed });
                }
            }
        }

        public void SetBrightness(float value)
        {
            value = Mathf.Clamp01(value);
            bool wasNormal = Brightness == 1, normal = value == 1;
            // 밝기가 정확히 1이 되거나 1에서 내려갈 때는 작은 차이에도 재질을 교체한다.
            if (normal == wasNormal && Mathf.Approximately(value, Brightness)) return;
            Brightness = value;
            if (normal)
            {
                RestoreOriginalMaterials();
                return;
            }
            foreach (var tint in variants.Values)
            {
                var c = tint.Original;
                tint.Material.SetColor(tint.Property, PaletteAsset.Scaled(c, value));
            }
            if (!wasNormal) return;
            foreach (var target in targets)
                if (target.Renderer != null) target.Renderer.sharedMaterials = target.Dimmed;
        }

        void RestoreOriginalMaterials()
        {
            var slots = new List<Material>();
            foreach (var target in targets)
            {
                if (target.Renderer == null) continue;
                target.Renderer.GetSharedMaterials(slots);
                bool changed = false;
                for (int i = 0; i < slots.Count; i++)
                {
                    // 맵이 새로 지정한 슬롯은 보존하고 아직 감광 재질을 쓰는 슬롯만 복원한다.
                    if (slots[i] == null || !originalByVariant.TryGetValue(slots[i], out var original)) continue;
                    slots[i] = original;
                    changed = true;
                }
                if (changed) target.Renderer.SetSharedMaterials(slots);
            }
        }

        public void Dispose()
        {
            RestoreOriginalMaterials();
            Brightness = 1;
            targets.Clear();
            foreach (var tint in variants.Values)
            {
                if (tint.Material == null) continue;
                if (Application.isPlaying) UnityEngine.Object.Destroy(tint.Material);
                else UnityEngine.Object.DestroyImmediate(tint.Material);
            }
            variants.Clear();
            originalByVariant.Clear();
        }
    }
}
