using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Visuals;

// Snow on the game's own terrain: finds the terrain's materials and drives them with the weather. The wet ground is RainScreen's.
internal sealed class TerrainRainDressing : IClientEffect
{
    private struct Surface { public MeshRenderer Renderer; public int Slot; }

    private const float SnowLineWidth = 150f;
    private readonly List<Transform> pending = new List<Transform>(1024);
    private readonly List<Surface> surfaces = new List<Surface>(256);
    private readonly List<Material> slots = new List<Material>(16);
    private readonly TerrainSnow snow = new TerrainSnow();
    private readonly List<Material> terrainMaterials = new List<Material>(4);
    private Transform map;
    private int inspected;
    private float snowCover, snowLine = float.MaxValue;
    private int snowMaterialsFrom = -1;

    internal int SurfaceCount => surfaces.Count;

    public string EffectId => "terrain-rain";
    public void ReleaseFx() => Reset();
    public void DescribeFx(IDictionary<string, object> state)
    {
        state["fx.terrain-rain.surfaces"] = surfaces.Count;
        state["fx.terrain-rain.snow"] = snowCover;
    }

    internal float SnowCover => snowCover;

    /// <param name="rain">Rain or snowfall at the camera, 0..1.</param>
    /// <param name="groundHeight">Of the ground below the camera, metres above the sea.</param>
    internal void Update(Transform mapRoot, float rain, float seaLevelC, float groundHeight, float deltaTime)
    {
        if (Application.isBatchMode && !Application.isEditor) { Reset(); return; }
        if (map != mapRoot)
        {
            Reset();
            map = mapRoot;
            if (map != null) pending.Add(map);
        }
        if (map == null) return;
        snowLine = AtmosphericSurfaceMath.SnowLine(seaLevelC);
        float groundC = seaLevelC - 0.0065f * Mathf.Max(0f, groundHeight);
        // Skip hierarchy discovery and 65k height raycasts completely on warm, dry summer maps.
        if (snowCover <= 0.001f && rain <= 0.001f && snowLine > 6500f && surfaces.Count == 0) return;
        Discover();
        if (surfaces.Count == 0) return;
        snowCover = AtmosphericSurfaceMath.AdvanceSnow(snowCover, NuclearAftermath.Active ? 0f : Mathf.Clamp01(rain) * WeatherClimate.Snow(groundC), groundC, deltaTime);
        TickSnow();
    }

    private void TickSnow()
    {
        if (snowMaterialsFrom != surfaces.Count)
        {
            snowMaterialsFrom = surfaces.Count;
            terrainMaterials.Clear();
            foreach (Surface s in surfaces)
            {
                if (s.Renderer == null || s.Renderer.forceRenderingOff) continue;
                s.Renderer.GetSharedMaterials(slots);
                Material m = s.Slot < slots.Count ? slots[s.Slot] : null;
                if (m != null && !terrainMaterials.Contains(m)) terrainMaterials.Add(m);
                slots.Clear();
            }
        }
        snow.Tick(terrainMaterials, snowCover, snowLine, SnowLineWidth);
    }

    private void Discover()
    {
        for (int budget = 0; budget < 128 && pending.Count > 0 && inspected < 8192; budget++)
        {
            int last = pending.Count - 1;
            Transform node = pending[last]; pending.RemoveAt(last); inspected++;
            if (node == null) continue;

            int children = Mathf.Min(node.childCount, 1024 - pending.Count);
            for (int pass = 0; pass < 2; pass++)
                for (int i = children - 1; i >= 0; i--)
                {
                    Transform child = node.GetChild(i);
                    bool terrainBranch = child.name.StartsWith("terrain", System.StringComparison.OrdinalIgnoreCase);
                    if (terrainBranch == (pass == 1)) pending.Add(child);
                }
            var renderer = node.GetComponent<MeshRenderer>();
            var filter = node.GetComponent<MeshFilter>();
            if (renderer == null || renderer.forceRenderingOff || filter == null || filter.sharedMesh == null) continue;
            renderer.GetSharedMaterials(slots);
            for (int i = 0; i < slots.Count && i < 16 && i < filter.sharedMesh.subMeshCount; i++)
            {
                Material source = slots[i];
                // Game 0.35 maps use TerrainShader2; the mod's own map bundles keep TerrainShader.
                if (source == null || source.shader == null || !source.shader.name.StartsWith("Shader Graphs/TerrainShader", System.StringComparison.Ordinal)) continue;
                surfaces.Add(new Surface { Renderer = renderer, Slot = i });
                if (surfaces.Count == 256) { pending.Clear(); return; }
            }
            slots.Clear();
        }
        if (inspected >= 8192) pending.Clear();
    }

    internal void Reset()
    {
        snow.Release();
        terrainMaterials.Clear(); snowMaterialsFrom = -1;
        map = null; snowCover = 0f; snowLine = float.MaxValue; inspected = 0;
        pending.Clear(); surfaces.Clear(); slots.Clear();
    }
}

internal sealed class TerrainSnow
{
    private sealed class Ground
    {
        internal Material Material; internal int PropertyId; internal Texture Original; internal Texture Rock;
        internal RenderTexture Baked; internal bool Cover;
    }

    // The mod's own maps bake snow into these whole-map textures. Game 0.35's TerrainShader2 has none of them; it snows from
    // its own _snowmask, so Tick drives that shader's _snow_level instead.
    private static readonly int MacroBaseColorId = Shader.PropertyToID("_macro_basecolor");
    private static readonly int[] MapIds =
    {
        MacroBaseColorId,
        Shader.PropertyToID("_splat_grass"),
        Shader.PropertyToID("_splat_fields"),
        Shader.PropertyToID("_splat_lush"),
    };
    private static readonly int SplatRockId = Shader.PropertyToID("_splat_rock");
    private const int Grid = 256, RaysPerFrame = 512;
    private static readonly int HeightId = Shader.PropertyToID("_SnowHeight");
    private static readonly int RockId = Shader.PropertyToID("_SnowRock");
    private static readonly int RockMaskId = Shader.PropertyToID("_SnowRockMask");
    private static readonly int SizeId = Shader.PropertyToID("_SnowSize");
    private static readonly int SnowId = Shader.PropertyToID("_Snow");
    private static readonly int SnowLevelId = Shader.PropertyToID("_snow_level");
    private static readonly int SnowMaskId = Shader.PropertyToID("_snowmask");

    private readonly List<Ground> grounds = new List<Ground>();
    private readonly HashSet<Material> seen = new HashSet<Material>();
    private readonly Dictionary<Material, float> native = new Dictionary<Material, float>();
    private readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();
    private readonly float[] heights = new float[Grid * Grid];
    private Texture2D heightTexture;
    private Material bake;
    private CommandBuffer commands;
    private Vector2 span;
    private int raysDone;
    private float highest = float.MinValue;
    private float bakedCover = -1f, bakedLine = float.NaN, nextBake;

    internal void Tick(IReadOnlyList<Material> materials, float cover, float line, float width)
    {
        Vector2 frame = TheaterFrame.Resolve();
        if (frame != span) { Release(); span = frame; }
        float level = AtmosphericSurfaceMath.NativeSnowLevel(cover, line);
        foreach (Material material in materials)
        {
            Adopt(material);
            if (material == null || !material.HasProperty(SnowMaskId) || !material.HasProperty(SnowLevelId)) continue;
            if (!native.ContainsKey(material)) native[material] = material.GetFloat(SnowLevelId);
            if (Mathf.Abs(material.GetFloat(SnowLevelId) - level) > 0.001f) material.SetFloat(SnowLevelId, level);
        }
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
        if (commands == null) commands = new CommandBuffer { name = "Boscali terrain snow" };
        else commands.Clear();
        bool drew = false;
        for (int i = grounds.Count - 1; i >= 0; i--)
        {
            Ground ground = grounds[i];
            Texture current = ground.Material != null ? ground.Material.GetTexture(ground.PropertyId) : null;
            if (current != ground.Original && (current != ground.Baked || ground.Baked == null)) { Drop(i); continue; }
            if (ground.Baked == null && !Allocate(ground)) { Drop(i); continue; }
            properties.Clear();
            properties.SetTexture(ShaderIds.MainTex, ground.Original);
            properties.SetTexture(RockId, ground.Rock != null ? ground.Rock : Texture2D.blackTexture);
            properties.SetVector(RockMaskId, RockMask(ground.Rock));
            properties.SetVector(SizeId, new Vector4(1f / ground.Baked.width, 1f / ground.Baked.height, span.x, span.y));
            properties.SetVector(SnowId, new Vector4(cover, line, width, ground.Cover ? 1f : 0f));
            commands.SetRenderTarget(ground.Baked);
            commands.SetViewport(new Rect(0f, 0f, ground.Baked.width, ground.Baked.height));
            commands.DrawProcedural(Matrix4x4.identity, bake, 0, MeshTopology.Triangles, 3, 1, properties);
            commands.GenerateMips(ground.Baked);
            ground.Material.SetTexture(ground.PropertyId, ground.Baked);
            drew = true;
        }
        if (drew) Graphics.ExecuteCommandBuffer(commands);
        commands.Clear();
    }

    private void Adopt(Material material)
    {
        if (material == null || !seen.Add(material)) return;
        Texture rock = material.HasProperty(SplatRockId) ? material.GetTexture(SplatRockId) : null;
        for (int i = 0; i < MapIds.Length; i++)
        {
            int propId = MapIds[i];
            Texture original = material.HasProperty(propId) ? material.GetTexture(propId) : null;
            if (original == null || original is RenderTexture || original.width < 16) continue;
            grounds.Add(new Ground { Material = material, PropertyId = propId, Original = original, Rock = rock,
                Cover = propId != MacroBaseColorId });
        }
    }

    private static bool Allocate(Ground ground)
    {
        int limit = FxBus.Scales.RenderTargets < CloudCacheBudget.FullScaleThreshold ? 1024 : 2048;
        Texture original = ground.Original;
        ground.Baked = new RenderTexture(Mathf.Min(limit, original.width), Mathf.Min(limit, original.height), 0, RenderTextureFormat.ARGB32,
            ground.Cover ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.sRGB)
        {
            name = "Boscali snow " + original.name, useMipMap = true, autoGenerateMips = false,
            wrapMode = original.wrapMode, filterMode = FilterMode.Trilinear, anisoLevel = Mathf.Max(original.anisoLevel, 4),
            hideFlags = HideFlags.HideAndDontSave
        };
        if (!FxRtPool.Own(ground.Baked))
        {
            Object.Destroy(ground.Baked);
            ground.Baked = null;
            return false;
        }
        if (ground.Baked.Create()) return true;
        FxRtPool.Disown(ground.Baked);
        Object.Destroy(ground.Baked);
        ground.Baked = null;
        return false;
    }

    private static Vector4 RockMask(Texture rock)
    {
        if (rock == null) return Vector4.zero;
        return rock is Texture2D t && t.format == TextureFormat.Alpha8 ? new Vector4(0f, 0f, 0f, 1f) : new Vector4(1f, 0f, 0f, 0f);
    }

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
        if (ground.Material != null && ground.Baked != null && ground.Material.GetTexture(ground.PropertyId) == ground.Baked)
            ground.Material.SetTexture(ground.PropertyId, ground.Original);
        if (ground.Baked != null)
        {
            FxRtPool.Disown(ground.Baked);
            ground.Baked.Release();
            Object.Destroy(ground.Baked);
        }
        grounds.RemoveAt(index);
    }

    private void Restore()
    {
        foreach (Ground ground in grounds)
        {
            if (ground.Material != null && ground.Baked != null && ground.Material.GetTexture(ground.PropertyId) == ground.Baked)
                ground.Material.SetTexture(ground.PropertyId, ground.Original);
            if (ground.Baked != null)
            {
                FxRtPool.Disown(ground.Baked);
                ground.Baked.Release();
                Object.Destroy(ground.Baked);
            }
            ground.Baked = null;
        }
        bakedCover = -1f; bakedLine = float.NaN;
    }

    internal void Release()
    {
        Restore();
        foreach (KeyValuePair<Material, float> pair in native)
            if (pair.Key != null) pair.Key.SetFloat(SnowLevelId, pair.Value);
        native.Clear();
        grounds.Clear(); seen.Clear();
        if (commands != null)
        {
            commands.Release();
            commands = null;
        }
        if (heightTexture != null) Object.Destroy(heightTexture);
        if (bake != null) Object.Destroy(bake);
        heightTexture = null; bake = null;
        raysDone = 0; highest = float.MinValue; nextBake = 0f;
    }
}
