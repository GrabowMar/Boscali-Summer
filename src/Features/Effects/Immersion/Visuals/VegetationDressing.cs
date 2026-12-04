using System.Collections.Generic;
using NuclearOption.Effects;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Features.Immersion.Domain;

namespace BoscaliSummer.Features.Immersion.Visuals
{
    internal sealed class VegetationDressing
    {
        private static readonly int LushColor = Shader.PropertyToID("_ColorLush"), AltColor = Shader.PropertyToID("_ColorAltitude"),
            Hue = Shader.PropertyToID("_HueVariation"), Value = Shader.PropertyToID("_ValueVariation");

        private sealed class TreeStyle
        {
            internal TreeRenderer Renderer;
            internal Material Original, Owned;
            internal Mesh OriginalMesh, OwnedMesh;
            internal float Alt, Lush, Large, Small;
            internal float AppliedAlt, AppliedLush, AppliedLarge, AppliedSmall;
        }

        private sealed class GrassStyle
        {
            internal GrassRenderer Renderer;
            internal GrassRenderer.GrassConfig[] Original, Owned;
        }

        private readonly List<TreeStyle> trees = new List<TreeStyle>(2);
        private readonly List<GrassStyle> grass = new List<GrassStyle>(2);
        private Transform map;
        private bool forestEnabled, brushEnabled;

        internal int StyledForests => trees.Count;
        internal int StyledGrass => grass.Count;

        internal void Tick(Camera camera, bool forest, bool underbrush)
        {
            if (!forest && !underbrush && trees.Count == 0 && grass.Count == 0) return;
            MapSettings loaded = LevelInfo.i != null ? LevelInfo.i.LoadedMapSettings : null;
            Transform current = loaded != null ? loaded.transform : null;
            if (Application.isBatchMode || GameManager.IsHeadless || camera == null || current == null ||
                GameManager.gameState == GameState.Encyclopedia)
            {
                Reset();
                return;
            }
            if (map != current) { Reset(); map = current; }
            if (forest != forestEnabled)
            {
                if (forest) StyleForests(); else RestoreForests();
                forestEnabled = forest;
            }
            if (underbrush != brushEnabled)
            {
                if (underbrush) StyleGrass(); else RestoreGrass();
                brushEnabled = underbrush;
            }
        }

        private void StyleForests()
        {
            ClimateProfile climate = MapClimate.Current();
            string biome = climate != null ? climate.profile : "";
            foreach (TreeRenderer renderer in Resources.FindObjectsOfTypeAll<TreeRenderer>())
            {
                if (!InMap(renderer)) continue;
                bool isNativeCustom = renderer.PositionData != null && renderer.PositionData.name == "forest_native";
                Material original = renderer.material;
                if (original == null || original.shader == null || original.shader.name != "Shader Graphs/TreeShader_Instanced" ||
                    !original.HasProperty(LushColor) || !original.HasProperty(AltColor) ||
                    !original.HasProperty(Hue) || !original.HasProperty(Value)) continue;
                RenderParams draw = renderer.renderParams;
                if (draw.material != null && draw.material != original) continue;
                Mesh originalMesh = renderer.mesh;
                Mesh ownedMesh = ForestClumpArt.Create(originalMesh);
                if (ownedMesh == null) continue;
                var style = new TreeStyle
                {
                    Renderer = renderer, Original = original,
                    OriginalMesh = originalMesh, OwnedMesh = ownedMesh,
                    Alt = renderer.AltIntensity, Lush = renderer.LushIntensity,
                    Large = renderer.LargeNoiseScale, Small = renderer.NoiseSmallScale
                };

                style.Owned = new Material(original) { name = "Boscali Forest Palette", hideFlags = HideFlags.HideAndDontSave };
                if (isNativeCustom && biome == "desert")
                {
                    style.Owned.SetColor(LushColor, Color.Lerp(original.GetColor(LushColor), new Color(.28f, .38f, .16f, 1f), .72f));
                    style.Owned.SetColor(AltColor, Color.Lerp(original.GetColor(AltColor), new Color(.32f, .34f, .20f, 1f), .68f));
                    style.Owned.SetVector(Hue, Vector4.Lerp(original.GetVector(Hue), new Vector4(-.03f, .025f, 0f, 0f), .7f));
                    style.Owned.SetVector(Value, Vector4.Lerp(original.GetVector(Value), new Vector4(.70f, 1.05f, 0f, 0f), .7f));
                }
                else if (isNativeCustom && biome == "tropical")
                {
                    style.Owned.SetColor(LushColor, Color.Lerp(original.GetColor(LushColor), new Color(.08f, .44f, .10f, 1f), .68f));
                    style.Owned.SetColor(AltColor, Color.Lerp(original.GetColor(AltColor), new Color(.14f, .38f, .12f, 1f), .58f));
                    style.Owned.SetVector(Hue, Vector4.Lerp(original.GetVector(Hue), new Vector4(-.04f, .035f, 0f, 0f), .7f));
                    style.Owned.SetVector(Value, Vector4.Lerp(original.GetVector(Value), new Vector4(.68f, 1.12f, 0f, 0f), .7f));
                }
                else
                {
                    style.Owned.SetColor(LushColor, Color.Lerp(original.GetColor(LushColor), new Color(.18f, .56f, .12f, 1f), .45f));
                    style.Owned.SetColor(AltColor, Color.Lerp(original.GetColor(AltColor), new Color(.22f, .44f, .16f, 1f), .35f));
                    style.Owned.SetVector(Hue, Vector4.Lerp(original.GetVector(Hue), new Vector4(-.055f, .04f, 0f, 0f), .7f));
                    style.Owned.SetVector(Value, Vector4.Lerp(original.GetVector(Value), new Vector4(.72f, 1.15f, 0f, 0f), .7f));
                }
                style.AppliedAlt = renderer.AltIntensity = style.Alt * 1.15f;
                style.AppliedLush = renderer.LushIntensity = style.Lush * .9f;
                style.AppliedLarge = renderer.LargeNoiseScale = style.Large * .65f;
                style.AppliedSmall = renderer.NoiseSmallScale = style.Small * .25f;
                renderer.material = style.Owned;
                renderer.mesh = style.OwnedMesh;
                if (draw.material == original) { draw.material = style.Owned; renderer.renderParams = draw; }
                trees.Add(style);
            }
        }

        private void StyleGrass()
        {
            foreach (GrassRenderer renderer in Resources.FindObjectsOfTypeAll<GrassRenderer>())
            {
                if (!InMap(renderer)) continue;
                Material material = renderer.grassMaterial;
                Mesh mesh = renderer.grassMesh;
                Texture2D[] textures = renderer.mainTextures;
                GrassRenderer.GrassConfig[] original = renderer.config;
                if (material == null || material.shader == null || material.shader.name != "Instanced/GrassInstancedShader" ||
                    mesh == null || mesh.name != "grassclump1_onesided" || original == null || original.Length != 3 ||
                    textures == null || textures.Length != 2 || textures[0] == null || textures[1] == null ||
                    textures[0].name != "grass1_b" || textures[1].name != "shrub1_b") continue;
                var dominant = original[0];
                var shrub = original[2];
                if (dominant.MainTextureIndex != 0 || shrub.MainTextureIndex != 1 ||
                    dominant.LushTextureIndex != shrub.LushTextureIndex ||
                    !VegetationRules.CanRedistribute(dominant.LushMultiplier, dominant.LushExponent, dominant.LushThreshold,
                        shrub.LushMultiplier, shrub.LushExponent, shrub.LushThreshold) ||
                    !float.IsFinite(dominant.ViewRadius) || dominant.ViewRadius <= 0f ||
                    !float.IsFinite(shrub.ViewRadius) || shrub.ViewRadius < dominant.ViewRadius ||
                    !float.IsFinite(original[1].ViewRadius) || original[1].ViewRadius < dominant.ViewRadius ||
                    !float.IsFinite(shrub.ScaleMin) || !float.IsFinite(shrub.ScaleMax) || shrub.ScaleMin <= 0f || shrub.ScaleMax < shrub.ScaleMin ||
                    !float.IsFinite(shrub.Y_Scale) || shrub.Y_Scale <= 0f) continue;
                var owned = (GrassRenderer.GrassConfig[])original.Clone();

                shrub.LushMultiplier = VegetationRules.ShrubMultiplier;
                shrub.ViewRadius = Mathf.Min(shrub.ViewRadius, dominant.ViewRadius);
                shrub.ScaleMin = Mathf.Min(shrub.ScaleMin, VegetationRules.ShrubMinScale);
                shrub.Y_Scale *= VegetationRules.ShrubHeightFactor;
                owned[2] = shrub;
                var middle = owned[1];
                middle.ViewRadius = dominant.ViewRadius;
                owned[1] = middle;
                renderer.config = owned;
                if (!Upload(renderer, owned)) { renderer.config = original; continue; }
                grass.Add(new GrassStyle { Renderer = renderer, Original = original, Owned = owned });
            }
            if (grass.Count != 0 && SceneSingleton<TerrainHeightMap>.i != null) SceneSingleton<TerrainHeightMap>.i.SetDirty();
        }

        private bool InMap(Component component) => component != null && component.gameObject.scene.IsValid() &&
            component.transform.IsChildOf(map);

        private static bool Upload(GrassRenderer renderer, GrassRenderer.GrassConfig[] values)
        {
            if (!renderer.IsActive) return true;
            GraphicsBuffer buffer = renderer.configBuffer;
            if (buffer == null || !buffer.IsValid() || buffer.count != values.Length || buffer.stride != GrassRenderer.GrassConfig.Size)
                return false;
            buffer.SetData(values);
            return true;
        }

        private void RestoreForests()
        {
            foreach (TreeStyle style in trees)
            {
                TreeRenderer renderer = style.Renderer;
                if (renderer != null)
                {
                    if (renderer.material == style.Owned) renderer.material = style.Original;
                    if (renderer.mesh == style.OwnedMesh) renderer.mesh = style.OriginalMesh;
                    RenderParams draw = renderer.renderParams;
                    if (draw.material == style.Owned) { draw.material = style.Original; renderer.renderParams = draw; }

                    if (renderer.AltIntensity == style.AppliedAlt) renderer.AltIntensity = style.Alt;
                    if (renderer.LushIntensity == style.AppliedLush) renderer.LushIntensity = style.Lush;
                    if (renderer.LargeNoiseScale == style.AppliedLarge) renderer.LargeNoiseScale = style.Large;
                    if (renderer.NoiseSmallScale == style.AppliedSmall) renderer.NoiseSmallScale = style.Small;
                }
                if (style.Owned != null) UnityEngine.Object.Destroy(style.Owned);
                if (style.OwnedMesh != null) UnityEngine.Object.Destroy(style.OwnedMesh);
            }
            trees.Clear();
        }

        private void RestoreGrass()
        {
            bool changed = false;
            foreach (GrassStyle style in grass)
            {
                GrassRenderer renderer = style.Renderer;
                if (renderer == null || !ReferenceEquals(renderer.config, style.Owned)) continue;
                renderer.config = style.Original;
                Upload(renderer, style.Original);
                changed = true;
            }
            grass.Clear();
            if (changed && SceneSingleton<TerrainHeightMap>.i != null) SceneSingleton<TerrainHeightMap>.i.SetDirty();
        }

        internal void Reset()
        {
            RestoreForests();
            RestoreGrass();
            map = null;
            forestEnabled = brushEnabled = false;
        }
    }
}
