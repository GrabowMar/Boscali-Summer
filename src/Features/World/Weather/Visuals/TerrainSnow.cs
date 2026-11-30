using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Features.Weather.Visuals
{
    // Snow baked into the native terrain material's whole-map textures, so the game's terrain shader draws it
    // everywhere with its own lighting and fog. Swaps textures on the shared material and puts the originals back;
    // a texture something else already swapped (the SA-74 char) is left alone.
    internal sealed class TerrainSnow
    {
        private sealed class Ground
        {
            internal Material Material; internal string Property; internal Texture Original; internal Texture Rock;
            internal RenderTexture Baked; internal bool Cover;
        }

        private static readonly string[] Maps = { "_macro_basecolor", "_splat_grass", "_splat_fields", "_splat_lush" };
        private const int Grid = 256, RaysPerFrame = 2048;
        private static readonly int MainTexId = Shader.PropertyToID("_MainTex");
        private static readonly int HeightId = Shader.PropertyToID("_SnowHeight");
        private static readonly int RockId = Shader.PropertyToID("_SnowRock");
        private static readonly int RockMaskId = Shader.PropertyToID("_SnowRockMask");
        private static readonly int SizeId = Shader.PropertyToID("_SnowSize");
        private static readonly int SnowId = Shader.PropertyToID("_Snow");

        private readonly List<Ground> grounds = new List<Ground>();
        private readonly HashSet<Material> seen = new HashSet<Material>();
        private readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();
        private readonly float[] heights = new float[Grid * Grid];
        private Texture2D heightTexture;
        private Material bake;
        private Vector2 span;
        private int raysDone;
        private float highest = float.MinValue;
        private float bakedCover = -1f, bakedLine = float.NaN, nextBake;

        // cover: fresh-fall 0..1; line: snow line global Y; width: line transition metres.
        internal void Tick(IReadOnlyList<Material> materials, float cover, float line, float width)
        {
            Vector2 frame = TheaterFrame.Resolve();
            if (frame != span) { Release(); span = frame; }
            foreach (Material material in materials) Adopt(material);
            if (grounds.Count == 0 || !SampleHeights()) return;

            bool none = cover <= 0.001f && line - width > highest;
            if (none) { Restore(); return; }
            if (Time.unscaledTime < nextBake ||
                (Mathf.Abs(cover - bakedCover) < 0.01f && Mathf.Abs(line - bakedLine) < 20f)) return;
            Shader shader = CanopyShaderBundle.GetTerrainSnowShader();
            if (shader == null) return;
            if (bake == null) bake = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            nextBake = Time.unscaledTime + 1f;
            bakedCover = cover; bakedLine = line;
            bake.SetTexture(HeightId, heightTexture);
            var commands = new CommandBuffer { name = "Boscali terrain snow" };
            for (int i = grounds.Count - 1; i >= 0; i--)
            {
                Ground ground = grounds[i];
                Texture current = ground.Material != null ? ground.Material.GetTexture(ground.Property) : null;
                if (current != ground.Original && (current != ground.Baked || ground.Baked == null)) { Drop(i); continue; }
                if (ground.Baked == null && !Allocate(ground)) { Drop(i); continue; }
                // The block is copied when the draw is recorded, so every ground keeps its own inputs.
                properties.Clear();
                properties.SetTexture(MainTexId, ground.Original);
                properties.SetTexture(RockId, ground.Rock != null ? ground.Rock : Texture2D.blackTexture);
                properties.SetVector(RockMaskId, RockMask(ground.Rock));
                properties.SetVector(SizeId, new Vector4(1f / ground.Baked.width, 1f / ground.Baked.height, span.x, span.y));
                properties.SetVector(SnowId, new Vector4(cover, line, width, ground.Cover ? 1f : 0f));
                commands.SetRenderTarget(ground.Baked);
                commands.SetViewport(new Rect(0f, 0f, ground.Baked.width, ground.Baked.height));
                commands.DrawProcedural(Matrix4x4.identity, bake, 0, MeshTopology.Triangles, 3, 1, properties);
                ground.Material.SetTexture(ground.Property, ground.Baked);
            }
            Graphics.ExecuteCommandBuffer(commands);
            commands.Release();
        }

        private void Adopt(Material material)
        {
            if (material == null || !seen.Add(material)) return;
            Texture rock = material.HasProperty("_splat_rock") ? material.GetTexture("_splat_rock") : null;
            foreach (string property in Maps)
            {
                Texture original = material.HasProperty(property) ? material.GetTexture(property) : null;
                if (original == null || original is RenderTexture || original.width < 16) continue;
                grounds.Add(new Ground { Material = material, Property = property, Original = original, Rock = rock,
                    Cover = property != "_macro_basecolor" });
            }
        }

        private static bool Allocate(Ground ground)
        {
            int limit = ground.Cover ? 2048 : 4096;
            Texture original = ground.Original;
            ground.Baked = new RenderTexture(Mathf.Min(limit, original.width), Mathf.Min(limit, original.height), 0, RenderTextureFormat.ARGB32,
                ground.Cover ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.sRGB)
            {
                name = "Boscali snow " + original.name, useMipMap = true, autoGenerateMips = true,
                wrapMode = original.wrapMode, filterMode = FilterMode.Trilinear, anisoLevel = Mathf.Max(original.anisoLevel, 4),
                hideFlags = HideFlags.HideAndDontSave
            };
            if (ground.Baked.Create()) return true;
            Object.Destroy(ground.Baked);
            ground.Baked = null;
            return false;
        }

        // Single-channel splats can arrive as Alpha8 (weight in a) or R8/RGBA (weight in r).
        private static Vector4 RockMask(Texture rock)
        {
            if (rock == null) return Vector4.zero;
            return rock is Texture2D t && t.format == TextureFormat.Alpha8 ? new Vector4(0f, 0f, 0f, 1f) : new Vector4(1f, 0f, 0f, 0f);
        }

        // Global ground height on the macro texture's grid (uv = global xz / span + 0.5), a few thousand rays a frame.
        private bool SampleHeights()
        {
            if (raysDone >= heights.Length) return true;
            for (int end = Mathf.Min(heights.Length, raysDone + RaysPerFrame); raysDone < end; raysDone++)
            {
                int x = raysDone % Grid, z = raysDone / Grid;
                var top = new GlobalPosition(((x + 0.5f) / Grid - 0.5f) * span.x, 12000f, ((z + 0.5f) / Grid - 0.5f) * span.y);
                float h = Physics.Raycast(top.ToLocalPosition(), Vector3.down, out RaycastHit hit, 14000f,
                    PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore) ? hit.point.y - Datum.LocalSeaY : 0f;
                heights[raysDone] = h;
                highest = Mathf.Max(highest, h);
            }
            if (raysDone < heights.Length) return false;
            heightTexture = new Texture2D(Grid, Grid, TextureFormat.RFloat, false, true)
            {
                name = "Boscali snow heights", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            heightTexture.SetPixelData(heights, 0);
            heightTexture.Apply(false, true);
            return true;
        }

        private void Drop(int index)
        {
            Ground ground = grounds[index];
            if (ground.Material != null && ground.Baked != null && ground.Material.GetTexture(ground.Property) == ground.Baked)
                ground.Material.SetTexture(ground.Property, ground.Original);
            if (ground.Baked != null) Object.Destroy(ground.Baked);
            grounds.RemoveAt(index);
        }

        // Originals back and render targets freed; adopted materials and the height grid stay for the next snowfall.
        private void Restore()
        {
            foreach (Ground ground in grounds)
            {
                if (ground.Material != null && ground.Baked != null && ground.Material.GetTexture(ground.Property) == ground.Baked)
                    ground.Material.SetTexture(ground.Property, ground.Original);
                if (ground.Baked != null) Object.Destroy(ground.Baked);
                ground.Baked = null;
            }
            bakedCover = -1f; bakedLine = float.NaN;
        }

        internal void Release()
        {
            Restore();
            grounds.Clear(); seen.Clear();
            if (heightTexture != null) Object.Destroy(heightTexture);
            if (bake != null) Object.Destroy(bake);
            heightTexture = null; bake = null;
            raysDone = 0; highest = float.MinValue; nextBake = 0f;
        }
    }
}
