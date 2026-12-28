using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Visuals;

/// <summary>
/// Wets the nearest visible ground in rain with dark soil, puddles and glints that dry slowly, and tracks snow cover; works
/// on the game's terrain meshes, not on the mod's GPU-drawn ground.
/// </summary>
internal sealed class TerrainRainDressing : IClientEffect
{
    private struct Surface
    {
        public MeshRenderer Renderer; public Mesh Mesh; public int Slot; public uint Indices;
        public float Wet, LastRain, LastTime, NextSample, SnowLine; public bool Initialized;
    }

    private readonly WeatherField historyField = new WeatherField();
    private readonly List<Transform> pending = new List<Transform>(1024);
    private readonly List<Surface> surfaces = new List<Surface>(256);
    private readonly List<Material> slots = new List<Material>(16);
    private readonly int[] nearest = new int[8];
    private readonly float[] distances = new float[8];
    private readonly Plane[] planes = new Plane[6];
    private readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();
    private readonly TerrainSnow snow = new TerrainSnow();
    private readonly List<Material> terrainMaterials = new List<Material>(4);
    private Transform map;
    private Material material;
    private int inspected;
    private float wetness;
    private float snowCover, snowLine = float.MaxValue;
    private int snowMaterialsFrom = -1;
    private const float SnowLineWidth = 150f;
    private Vector3 sunDirection = Vector3.up;
    private Color sunColor = Color.black;
    private Color skyColor = Color.black;
    private float fogDensity;
    private float rippleTime;
    private float nextSelect;
    private static readonly int WetnessId = Shader.PropertyToID("_Wetness");
    private static readonly int RainId = Shader.PropertyToID("_Rain");
    private static readonly int SunDirId = Shader.PropertyToID("_SunDir");
    private static readonly int SkyColorId = Shader.PropertyToID("_SkyColor");
    private static readonly int FogDensityId = Shader.PropertyToID("_FogDensity");
    private static readonly int RippleTimeId = Shader.PropertyToID("_RippleTime");
    private static readonly int WetFadeId = Shader.PropertyToID("_WetFade");

    internal int SurfaceCount => surfaces.Count;

    public string EffectId => "terrain-rain";
    public void ReleaseFx() => Reset();
    public void DescribeFx(IDictionary<string, object> state)
    {
        state["fx.terrain-rain.surfaces"] = surfaces.Count;
        state["fx.terrain-rain.wetness"] = wetness;
        state["fx.terrain-rain.snow"] = snowCover;
    }

    internal float Wetness => wetness;
    internal float SnowCover => snowCover;

    internal void SetLighting(Vector3 sunDirWorld, Color sun, Color sky, float fog, float time)
    {
        sunDirection = sunDirWorld.sqrMagnitude > 0.0001f ? sunDirWorld.normalized : Vector3.up;
        sunColor = sun;
        skyColor = sky;
        fogDensity = Mathf.Max(0f, fog);
        rippleTime = time;
    }

    internal void Update(Transform mapRoot, Camera camera, float rain, float deltaTime,
        WeatherField field = null, float missionTime = 0f, float? forcedRain = null,
        float? seaLevelC = null, bool snowEnabled = false, bool wetEnabled = true)
    {
        if (Application.isBatchMode && !Application.isEditor) { Reset(); return; }
        if (map != mapRoot)
        {
            Reset();
            map = mapRoot;
            if (map != null) pending.Add(map);
        }
        if (map == null || camera == null) return;

        wetness = Mathf.MoveTowards(wetness, Mathf.Clamp01(rain),
            Mathf.Max(0f, deltaTime) * (rain > wetness ? 1f / 35f : 1f / 180f));
        Discover();
        if (surfaces.Count == 0) return;
        if (wetEnabled && material == null)
        {
            Shader shader = CanopyShaderBundle.GetTerrainShader();
            if (shader != null) material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        }
        // Snow samples the same nearest surfaces as the wet pass, so it runs on its own when the wet pass is off.
        bool wet = wetEnabled && material != null;
        if (!wet && !snowEnabled) return;
        float drawRange = AtmosphericSurfaceMath.GroundDrawRange(camera.transform.position.y - Datum.LocalSeaY);

        bool select = Time.unscaledTime >= nextSelect;
        if (select)
        {
            nextSelect = Time.unscaledTime + 1f / 30f;
            GeometryUtility.CalculateFrustumPlanes(camera, planes);
            for (int i = 0; i < 8; i++) { nearest[i] = -1; distances[i] = float.MaxValue; }
        }
        for (int i = 0; select && i < surfaces.Count; i++)
        {
            var s = surfaces[i];
            if (s.Renderer == null || s.Mesh == null || !s.Renderer.enabled || s.Renderer.forceRenderingOff ||
                !s.Renderer.gameObject.activeInHierarchy || !s.Renderer.isVisible ||
                (camera.cullingMask & (1 << s.Renderer.gameObject.layer)) == 0) continue;
            Bounds bounds = s.Renderer.bounds;
            float distance = bounds.SqrDistance(camera.transform.position);
            if (distance >= drawRange * drawRange || !GeometryUtility.TestPlanesAABB(planes, bounds)) continue;
            for (int j = 0; j < 8; j++)
            {
                if (distance >= distances[j]) continue;
                for (int k = 7; k > j; k--) { distances[k] = distances[k - 1]; nearest[k] = nearest[k - 1]; }
                distances[j] = distance; nearest[j] = i; break;
            }
        }
        if (nearest[0] < 0) return;
        properties.SetVector(SunDirId, new Vector4(sunDirection.x, sunDirection.y, sunDirection.z, 0f));
        properties.SetColor(ShaderIds.SunColor, sunColor);
        properties.SetColor(SkyColorId, skyColor);
        properties.SetFloat(FogDensityId, fogDensity);
        properties.SetFloat(RippleTimeId, rippleTime);
        properties.SetVector(WetFadeId, new Vector4(drawRange * 0.65f, drawRange, 0f, 0f));
        uint indexBudget = 300000;
        int sampleBudget = 2;
        if (field != null) wetness = 0f;
        for (int i = 0; i < 8 && nearest[i] >= 0; i++)
        {
            var s = surfaces[nearest[i]];
            if (s.Renderer == null || s.Mesh == null || distances[i] >= drawRange * drawRange) continue;
            if (field != null && field.IsBuilt)
            {
                if ((!s.Initialized || missionTime >= s.NextSample || missionTime < s.LastTime) && sampleBudget-- > 0)
                {
                    GlobalPosition origin = s.Renderer.transform.GlobalPosition();
                    Vector3 offset = s.Renderer.bounds.center - s.Renderer.transform.position;
                    float gx = origin.x + offset.x, gz = origin.z + offset.z;
                    WeatherPoint point = field.Sample(gx, gz);
                    if (!s.Initialized || missionTime < s.LastTime)
                    {
                        float start = Mathf.Max(field.Key.Epoch, missionTime - 180f);
                        float oldRain = 0f;
                        if (wet && start < missionTime)
                        {
                            historyField.Build(field.Key, start, field.HalfX, field.HalfZ, field.HourOfDay, moving: field.Key.Dynamic);
                            oldRain = forcedRain ?? Mathf.Clamp01(historyField.Sample(gx, gz).RainRate / 20f);
                        }
                        s.Wet = AtmosphericSurfaceMath.AdvanceWetness(0f, oldRain, missionTime - start);
                        s.Initialized = true;
                    }
                    else
                    {
                        float elapsed = Mathf.Max(0f, missionTime - s.LastTime);
                        s.Wet = AtmosphericSurfaceMath.AdvanceWetness(s.Wet, s.LastRain, elapsed);
                    }
                    s.LastRain = forcedRain ?? Mathf.Clamp01(point.RainRate / 20f);
                    s.SnowLine = AtmosphericSurfaceMath.SnowLine(point.Temperature);
                    s.LastTime = missionTime;
                    s.NextSample = missionTime + 1f + (nearest[i] % 4) * 0.25f;
                    surfaces[nearest[i]] = s;
                }
                wetness = Mathf.Max(wetness, s.Wet);
                if (i == 0 && s.Initialized && snowEnabled)
                {
                    snowLine = s.SnowLine;
                    float groundC = 0.5f + 0.0065f * (s.SnowLine - s.Renderer.bounds.center.GlobalY());
                    snowCover = AtmosphericSurfaceMath.AdvanceSnow(snowCover, s.LastRain * WeatherClimate.Snow(groundC), groundC, deltaTime);
                }
            }

            if (!wet) continue;
            float liquid = seaLevelC.HasValue
                ? 1f - WeatherClimate.Snow(seaLevelC.Value - 0.0065f * Mathf.Max(0f, s.Renderer.bounds.center.GlobalY())) : 1f;
            float surfaceWet = (field != null ? s.Wet : wetness) * liquid;
            if (surfaceWet <= 0.001f) continue;
            if (s.Indices > indexBudget) continue;
            indexBudget -= s.Indices;
            properties.SetFloat(WetnessId, surfaceWet);
            properties.SetFloat(RainId, (field != null ? s.LastRain : Mathf.Clamp01(rain)) * liquid);
            Graphics.DrawMesh(s.Mesh, s.Renderer.localToWorldMatrix, material,
                s.Renderer.gameObject.layer, camera, s.Slot, properties,
                ShadowCastingMode.Off, false, null, LightProbeUsage.Off);
        }
        TickSnow(snowEnabled && field != null);
    }

    private void TickSnow(bool enabled)
    {
        if (!enabled || snowLine == float.MaxValue) { snow.Release(); return; }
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
                surfaces.Add(new Surface { Renderer = renderer, Mesh = filter.sharedMesh, Slot = i, Indices = filter.sharedMesh.GetIndexCount(i) });
                if (surfaces.Count == 256) { pending.Clear(); return; }
            }
            slots.Clear();
        }
        if (inspected >= 8192) pending.Clear();
    }

    internal void Reset()
    {
        if (material != null) Object.Destroy(material);
        snow.Release();
        terrainMaterials.Clear(); snowMaterialsFrom = -1;
        material = null; map = null; wetness = 0f; snowCover = 0f; snowLine = float.MaxValue; inspected = 0;
        pending.Clear(); surfaces.Clear(); slots.Clear();
        nextSelect = 0f;
    }
}

/// <summary>
/// Shows snow on high ground, creeping down to the snow line as it falls, through the snow level of the game's terrain
/// shader or baked into older terrain textures; undone on release.
/// </summary>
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
        const int limit = 2048;
        Texture original = ground.Original;
        ground.Baked = new RenderTexture(Mathf.Min(limit, original.width), Mathf.Min(limit, original.height), 0, RenderTextureFormat.ARGB32,
            ground.Cover ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.sRGB)
        {
            name = "Boscali snow " + original.name, useMipMap = true, autoGenerateMips = true,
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
