using System;
using System.Collections.Generic;
using System.Diagnostics;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Features.World.Domain;
using Object = UnityEngine.Object;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.World.Runtime;

/// <summary>
/// Draws the ground of the mod's maps on the GPU for each camera, brings back the coarse mesh if that fails, and clears the
/// water for a camera below the surface.
/// </summary>
internal sealed class MapTerrain : MonoBehaviour
{
    private const string BundleFile = "terrain-gpu.bundle";
    private static readonly string[] RequiredKernelNames = { "CSReset", "CSSelect", "CSNextPass", "CSLodMap", "CSSeams" };
    private static readonly Dictionary<string, int> LayerPropertyIds = new Dictionary<string, int>(32, StringComparer.Ordinal);
    private static readonly int HeightId = Shader.PropertyToID("_BS_Height"), GridId = Shader.PropertyToID("_BS_Grid"),
        RangeId = Shader.PropertyToID("_BS_HeightRange"), TreeId = Shader.PropertyToID("_BS_Tree"), NodesId = Shader.PropertyToID("_BS_Nodes"),
        SeaId = Shader.PropertyToID("_BS_Sea"), SkyId = Shader.PropertyToID("_BS_Sky"),
        ProbeInId = Shader.PropertyToID("_ProbeIn"), ProbeOutId = Shader.PropertyToID("_ProbeOut"), ProbeCountId = Shader.PropertyToID("_ProbeCount"),
        HasIceId = Shader.PropertyToID("_BS_HasIce"), NativeId = Shader.PropertyToID("_BS_Native"), DetailScaleId = Shader.PropertyToID("_BS_DetailScale"),
        AirlessId = Shader.PropertyToID("_BS_Airless"), ClimateId = Shader.PropertyToID("_BS_Climate"), HolesId = Shader.PropertyToID("_BS_Holes"), HoleCountId = Shader.PropertyToID("_BS_HoleCount"),
        HalfId = Shader.PropertyToID("_BS_Half"), FarColourId = Shader.PropertyToID("_BS_FarColour"), FarNormalId = Shader.PropertyToID("_BS_FarNormal");
    private static AssetBundle bundle;
    private static Shader shader, seaShader, marginShader;
    private static ComputeShader kernels;
    private static string loadProblem;
    private static ConfigEntry<string> mode;

    internal static bool LateDraw;
    internal static Vector3 WaterColour = new Vector3(.012f, .30f, .52f);   // linear, seen sideways just under the surface at noon
    internal static float WaterDensity = .0065f;
    internal static float SeeDepth = 21f;   // metres of water that let the floor show from above: BS_SEE_FLOOR in Underwater.hlsl
    private static MeshRenderer sheet;
    private static Transform knownSheet;
    private static Vector3 sheetHome;
    internal static bool HoldsSheet => sheet != null;

    /// <summary>Where the game laid its sheet. This class and the sea shader both move it, so whichever sees it first notes the place for both.</summary>
    internal static Vector3 SheetHome(Transform found)
    {
        if (found != knownSheet) (knownSheet, sheetHome) = (found, found.localPosition);
        return sheetHome;
    }

    private readonly Dictionary<Camera, MapTerrainCull> cameras = new Dictionary<Camera, MapTerrainCull>();
    private readonly List<Camera> evictKeys = new List<Camera>();
    private MapEntry ownerEntry;
    private Texture2D height;
    private bool ownsHeight;
    private Material material, margin, sea;
    private Vector4 grid, range;
    private Light sun;

    internal ComputeShader Kernels => kernels;
    internal Material Material => material;
    internal int KernelReset, KernelSelect, KernelNext, KernelLodMap, KernelSeams;
    internal GraphicsBuffer Nodes, Indices;
    internal Vector4 Tree;
    internal int MaxDepth, NodeCount;
    internal float LowestHeight, MidHeight, HeightExtent, MapMetres;
    internal IEnumerable<MapTerrainCull> Cameras => cameras.Values;
    internal Renderer[] Fallback = new Renderer[0];

    internal static void BindMode(ConfigEntry<string> entry) => mode = entry;

    internal static string Mode
    {
        get
        {
            if (mode == null && Plugin.Settings?.File != null)
            {
                mode = Plugin.Settings.File.Bind("Maps", "Terrain", "auto", new ConfigDescription(
                    "How the ground of the mod's maps is drawn: auto (the GPU terrain when this machine runs it), gpu (always; an error " +
                    "is logged when it cannot), mesh (the coarse fallback mesh, for bug reports). Collision is the same in every mode.",
                    new AcceptableValueList<string>("auto", "gpu", "mesh")));
                ConfigMenu.HideLazy(mode);
            }
            return mode != null ? mode.Value : "auto";
        }
    }

    internal static string Unsupported()
    {
        if (!SystemInfo.supportsComputeShaders) return "no compute shaders";
        if (SystemInfo.maxComputeBufferInputsVertex < 2) return "fewer than 2 vertex-stage buffers";
        if (bundle == null && loadProblem == null)
        {
            bundle = AssetStore.OpenBundle(MapCatalog.Prefix + BundleFile, 16 * 1024 * 1024);
            shader = bundle != null ? bundle.LoadAsset<Shader>("Assets/Map/Terrain/BoscaliTerrain.shader") : null;
            seaShader = bundle != null ? bundle.LoadAsset<Shader>("Assets/Map/Terrain/SeaFromBelow.shader") : null;
            marginShader = bundle != null ? bundle.LoadAsset<Shader>("Assets/Map/Terrain/Margin.shader") : null;
            kernels = bundle != null ? bundle.LoadAsset<ComputeShader>("Assets/Map/Terrain/TerrainCull.compute") : null;
            if (bundle == null) loadProblem = BundleFile + " is missing";
            else if (shader == null || !shader.isSupported) loadProblem = "BoscaliTerrain.shader is unsupported";
            else if (kernels == null || !HasAllKernels(kernels))
                loadProblem = "TerrainCull.compute lacks a kernel";
        }
        return loadProblem;
    }

    internal static void Close()
    {
        if (bundle != null) AssetStore.UnloadBundle(bundle, MapCatalog.Prefix + BundleFile, true);
        bundle = null;
        shader = seaShader = marginShader = null;
        kernels = null;
        loadProblem = null;
    }

    private static bool HasAllKernels(ComputeShader cs)
    {
        for (int i = 0; i < RequiredKernelNames.Length; i++)
            if (!cs.HasKernel(RequiredKernelNames[i])) return false;
        return true;
    }

    internal (double nodesMs, double uploadMs) Configure(byte[] r16, int res, float cell, float floor, float span)
    {
        string problem = Unsupported();
        if (problem != null) throw new InvalidOperationException("GPU terrain unsupported: " + problem);
        if (r16 == null || r16.Length != res * res * 2) throw new ArgumentException("the height field is not res x res R16");
        Stopwatch clock = Stopwatch.StartNew();
        var heights = new float[res * res];
        for (int i = 0; i < heights.Length; i++) heights[i] = (r16[2 * i] | (r16[2 * i + 1] << 8)) / 65535f * span + floor;
        MapMetres = res * cell;
        MaxDepth = TerrainQuadtree.MaxDepth(MapMetres);
        NodeCount = TerrainQuadtree.NodeCount(MaxDepth);
        float[] nodes = TerrainQuadtree.BuildNodes(heights, res, MaxDepth, cell);
        double nodesMs = clock.Elapsed.TotalMilliseconds;
        var texture = new Texture2D(res, res, TextureFormat.R16, false, true) { name = "TerrainHeight", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        texture.LoadRawTextureData(r16);
        texture.Apply(false, true);
        ownsHeight = true;
        return (nodesMs, Configure(texture, nodes, res, cell, floor, span));
    }

    internal double Configure(Texture2D heightTexture, float[] nodes, int res, float cell, float floor, float span)
    {
        string problem = Unsupported();
        if (problem != null) throw new InvalidOperationException("GPU terrain unsupported: " + problem);
        Stopwatch clock = Stopwatch.StartNew();
        MapMetres = res * cell;
        MaxDepth = TerrainQuadtree.MaxDepth(MapMetres);
        NodeCount = TerrainQuadtree.NodeCount(MaxDepth);
        if (heightTexture == null || nodes == null || nodes.Length != NodeCount * 3)
            throw new ArgumentException("the terrain needs a height texture and " + NodeCount + " nodes");
        LowestHeight = nodes[0];
        MidHeight = (nodes[0] + nodes[1]) * .5f;
        HeightExtent = nodes[1] - nodes[0] + 2f;
        Tree = new Vector4(-MapMetres * .5f + cell * .5f, -MapMetres * .5f + cell * .5f, MapMetres, MaxDepth);
        grid = new Vector4(Tree.x, Tree.y, cell, res);
        range = new Vector4(floor, span, 0f, 0f);
        height = heightTexture;
        Nodes = new GraphicsBuffer(GraphicsBuffer.Target.Structured, NodeCount, 12) { name = "TerrainNodes" };
        Nodes.SetData(nodes);
        Indices = new GraphicsBuffer(GraphicsBuffer.Target.Index, TerrainQuadtree.PatchQuads * TerrainQuadtree.PatchQuads * 6, 2) { name = "TerrainPatch" };
        Indices.SetData(PatchIndices());
        material = new Material(shader) { name = "BoscaliTerrain" };
        KernelReset = kernels.FindKernel("CSReset");
        KernelSelect = kernels.FindKernel("CSSelect");
        KernelNext = kernels.FindKernel("CSNextPass");
        KernelLodMap = kernels.FindKernel("CSLodMap");
        KernelSeams = kernels.FindKernel("CSSeams");
        return clock.Elapsed.TotalMilliseconds;
    }

    internal float[] Probe(Vector2[] points)
    {
        if (!kernels.HasKernel("CSProbe") || points.Length == 0) return null;
        int kernel = kernels.FindKernel("CSProbe");
        using var input = new GraphicsBuffer(GraphicsBuffer.Target.Structured, points.Length, 8);
        using var output = new GraphicsBuffer(GraphicsBuffer.Target.Structured, points.Length, 4);
        input.SetData(points);
        kernels.SetTexture(kernel, HeightId, height);
        kernels.SetVector(GridId, grid);
        kernels.SetVector(RangeId, range);
        kernels.SetBuffer(kernel, ProbeInId, input);
        kernels.SetBuffer(kernel, ProbeOutId, output);
        kernels.SetInt(ProbeCountId, points.Length);
        kernels.Dispatch(kernel, (points.Length + 63) / 64, 1, 1);
        var result = new float[points.Length];
        output.GetData(result);
        return result;
    }

    internal static void AttachLive(MapEntry entry, Transform map)
    {
        if (map.GetComponent<MapTerrain>() != null) return;
        MapManifest.TerrainInfo info = entry.Manifest.terrain;
        if (!Wanted(out string why))
        {
            EnsureLazyFallback(entry, map);
            MapCatalog.Log?.LogInfo("[Maps] " + entry.Manifest.displayName + " draws its fallback ground mesh: " + why + ".");
            return;
        }
        var terrain = map.gameObject.AddComponent<MapTerrain>();
        terrain.ownerEntry = entry;
        Transform chunks = map.Find("Terrain");
        terrain.Fallback = chunks != null ? chunks.GetComponentsInChildren<Renderer>(true) : new Renderer[0];
        Material groundMat = entry.GroundMaterial;
        if (groundMat == null)
        {
            for (int i = 0; i < terrain.Fallback.Length; i++)
            {
                Material m = terrain.Fallback[i] != null ? terrain.Fallback[i].sharedMaterial : null;
                if (m != null && m.name.StartsWith("BoscaliMapTerrain", StringComparison.Ordinal))
                {
                    groundMat = m;
                    break;
                }
            }
        }
        double ms;
        try
        {
            ms = terrain.Configure(entry.HeightTexture, entry.Nodes, info.res, info.cell, info.floor, info.span);
            terrain.Dress(groundMat, info);
            if (map.Find("Horizon") is Transform horizon)
                terrain.DressMargin(horizon, entry.Bundle.LoadAsset<Texture2D>("horizon_colour"), entry.Bundle.LoadAsset<Texture2D>("horizon_normal"), entry.Manifest.sizeX, entry.Manifest.sizeY);
        }
        catch (Exception error)
        {
            Object.Destroy(terrain);
            EnsureLazyFallback(entry, map);
            MapCatalog.Log?.LogError("[Maps] " + entry.Manifest.displayName + " keeps its fallback ground mesh: the GPU terrain did not start: " + error.Message);
            return;
        }
        foreach (Renderer chunk in terrain.Fallback) chunk.forceRenderingOff = true;
        MapCatalog.Log?.LogInfo("[Maps] " + entry.Manifest.displayName + " draws the GPU terrain (" + terrain.NodeCount + " nodes, uploaded in " +
            ms.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + " ms); " + terrain.Fallback.Length + " fallback chunks hidden.");
    }

    private static void EnsureLazyFallback(MapEntry entry, Transform map)
    {
        if (entry == null || entry.Field == null || entry.GroundMaterial == null || map == null) return;
        Transform terrain = map.Find("Terrain");
        if (terrain == null || terrain.childCount > 0) return;
        TerrainField field = entry.Field;
        int stride = entry.Manifest.terrain != null && entry.Manifest.terrain.fallbackStride > 0
            ? entry.Manifest.terrain.fallbackStride : 16;
        int cells = field.Res / stride;
        if (cells < 4) return;
        const int blocksPerSide = 4;
        int blockCells = Math.Max(1, cells / blocksPerSide);
        float half = field.Res * field.Cell * .5f;
        int created = 0;
        for (int bz = 0; bz < cells; bz += blockCells)
            for (int bx = 0; bx < cells; bx += blockCells)
            {
                int nx = Math.Min(blockCells, cells - bx);
                int nz = Math.Min(blockCells, cells - bz);
                int vx = nx + 1, vz = nz + 1;
                var verts = new Vector3[vx * vz];
                var norms = new Vector3[vx * vz];
                var uvs = new Vector2[vx * vz];
                int ox = bx * stride, oz = bz * stride;
                for (int j = 0; j < vz; j++)
                    for (int i = 0; i < vx; i++)
                    {
                        int sx = Math.Min(ox + i * stride, field.Res - 1);
                        int sz = Math.Min(oz + j * stride, field.Res - 1);
                        int at = j * vx + i;
                        verts[at] = new Vector3((sx - ox) * field.Cell, field.Texel(sx, sz), (sz - oz) * field.Cell);
                        float dx = field.Texel(sx + stride, sz) - field.Texel(sx - stride, sz);
                        float dz = field.Texel(sx, sz + stride) - field.Texel(sx, sz - stride);
                        norms[at] = new Vector3(-dx, 2f * stride * field.Cell, -dz).normalized;
                        uvs[at] = new Vector2((sx + .5f) / field.Res, (sz + .5f) / field.Res);
                    }
                var tris = new int[nx * nz * 6];
                for (int j = 0, t = 0; j < nz; j++)
                    for (int i = 0; i < nx; i++, t += 6)
                    {
                        int a = j * vx + i, b = a + 1, c = a + vx, d = c + 1;
                        tris[t] = a; tris[t + 1] = c; tris[t + 2] = d;
                        tris[t + 3] = a; tris[t + 4] = d; tris[t + 5] = b;
                    }
                var mesh = new Mesh { name = "fallback_" + bx + "_" + bz, hideFlags = HideFlags.DontUnloadUnusedAsset };
                mesh.vertices = verts;
                mesh.normals = norms;
                mesh.uv = uvs;
                mesh.triangles = tris;
                mesh.RecalculateBounds();
                mesh.UploadMeshData(true);
                entry.Owned.Add(mesh);
                var go = new GameObject(mesh.name) { layer = PhysicsLayers.Statics };
                go.transform.SetParent(terrain, false);
                go.transform.localPosition = new Vector3(-half + (ox + .5f) * field.Cell, 0f, -half + (oz + .5f) * field.Cell);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                MeshRenderer mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = entry.GroundMaterial;
                mr.renderingLayerMask |= 3;
                created++;
            }
        MapCatalog.Log?.LogInfo("[Maps] Built " + created + " lazy CPU fallback chunks (stride " + stride + ") for " + entry.Manifest.displayName + ".");
    }

    internal static bool Wanted(out string why)
    {
        string setting = Mode;
        why = setting == "mesh" ? "[Maps] Terrain = mesh" : GameManager.IsHeadless ? "headless" : Unsupported();
        if (why != null && setting == "gpu") MapCatalog.Log?.LogError("[Maps] Terrain = gpu, but the GPU terrain cannot run: " + why);
        return why == null;
    }

    private static ushort[] PatchIndices()
    {
        const int q = TerrainQuadtree.PatchQuads, v = q + 1;
        var indices = new ushort[q * q * 6];
        for (int y = 0, k = 0; y < q; y++)
            for (int x = 0; x < q; x++, k += 6)
            {
                ushort a = (ushort)(y * v + x), b = (ushort)(a + 1), c = (ushort)(a + v), d = (ushort)(c + 1);
                indices[k] = a; indices[k + 1] = c; indices[k + 2] = d;
                indices[k + 3] = a; indices[k + 4] = d; indices[k + 5] = b;
            }
        return indices;
    }

    private static int GetLayerPropertyId(string key)
    {
        if (!LayerPropertyIds.TryGetValue(key, out int id))
        {
            id = Shader.PropertyToID(key);
            LayerPropertyIds[key] = id;
        }
        return id;
    }

    internal void Dress(Material ground, MapManifest.TerrainInfo info)
    {
        if (ground == null) throw new InvalidOperationException("the fallback chunks carry no dressed ground material");
        foreach (KeyValuePair<string, Texture> layer in ownerEntry.GroundTextures)
            material.SetTexture(GetLayerPropertyId(layer.Key), layer.Value);
        ownerEntry.GroundTextures.TryGetValue("_BS_Macro", out Texture macroTex);
        // Use the map's own sampler for repeating ground detail at shallow viewing angles.
        // TerrainLook clamps the whole-map colour separately. Leave all stock assets alone.
        if (macroTex != null)
        {
            macroTex.wrapMode = TextureWrapMode.Repeat;
            macroTex.filterMode = FilterMode.Trilinear;
            macroTex.anisoLevel = 8;
        }
        bool airless = !string.IsNullOrEmpty(ownerEntry.Manifest.space);   // the picture's alpha is then no ice but the land's shadows, and the painted colour is meant as it is
        material.SetFloat(AirlessId, airless ? 1f : 0f);
        material.SetFloat(HasIceId, !airless && MacroHasIceAlpha(macroTex) ? 1f : 0f);
        material.SetFloat(NativeId, ownerEntry.GroundNative ? 1f : 0f);
        if (ownerEntry.Manifest.detailScale > 0f) material.SetFloat(DetailScaleId, ownerEntry.Manifest.detailScale);
        string biome = airless ? null : ownerEntry.Manifest.biome;
        ownerEntry.GroundTextures.TryGetValue("_BS_MacroNormal", out Texture macroNormal);
        // The terrain masks span a whole map. They need a clamped anisotropic sampler
        // so their detail survives grazing angles without wrapping a coastline.
        if (macroNormal != null && macroNormal != Texture2D.normalTexture)
        {
            macroNormal.wrapMode = TextureWrapMode.Clamp;
            macroNormal.filterMode = FilterMode.Trilinear;
            macroNormal.anisoLevel = 8;
        }
        float[] holes = info.holes ?? new float[0];
        const int most = 24;   // _BS_Holes in TerrainLook.hlsl holds two vectors for each; BuildVault.cs refuses more
        var boxes = new Vector4[2 * most];
        int count = Math.Min(most, holes.Length / 5);
        bool limestone = false;   // a round hole is a cave's window
        for (int k = 0; k < count; k++)
        {
            float yaw = holes[5 * k + 4] * Mathf.Deg2Rad;
            boxes[2 * k] = new Vector4(holes[5 * k], holes[5 * k + 1], Mathf.Abs(holes[5 * k + 2]), holes[5 * k + 3]);
            limestone |= holes[5 * k + 2] < 0f;
            boxes[2 * k + 1] = new Vector4(Mathf.Cos(yaw), Mathf.Sin(yaw), holes[5 * k + 2] < 0f ? 1f : 0f, 0f);
        }
        material.SetVector(ClimateId, new Vector4(biome == "desert" ? 1f : 0f,
            biome == "tropical" ? 1f : 0f, biome == "arctic" ? 1f : 0f, limestone ? 1f : 0f));
        material.SetVectorArray(HolesId, boxes);
        material.SetFloat(HoleCountId, count);
    }

    // The country beyond the border (mapgen/backdrop.py) has a cheap shader and two pictures of its own; without them it keeps its plain material.
    internal void DressMargin(Transform horizon, Texture2D colour, Texture2D normal, float sizeX, float sizeZ)
    {
        if (marginShader == null || colour == null || normal == null) return;
        if (margin != null) Object.Destroy(margin);
        margin = new Material(marginShader) { name = "BoscaliTerrainMargin" };
        margin.SetTexture(HeightId, height);
        margin.SetVector(GridId, grid);
        margin.SetVector(RangeId, range);
        margin.SetVector(HalfId, new Vector4(sizeX * .5f, sizeZ * .5f));
        margin.SetTexture(FarColourId, colour);
        margin.SetTexture(FarNormalId, normal);
        margin.SetFloat(AirlessId, material.GetFloat(AirlessId));
        foreach (Renderer part in horizon.GetComponentsInChildren<Renderer>(true))
        {
            part.sharedMaterial = margin;
            part.renderingLayerMask |= 3;
        }
    }

    private static bool MacroHasIceAlpha(Texture macro)
    {
        if (macro == null) return false;
        if (macro is Texture2D t2d)
        {
            TextureFormat fmt = t2d.format;
            if (fmt == TextureFormat.DXT1 || fmt == TextureFormat.DXT1Crunched ||
                fmt == TextureFormat.RGB24 || fmt == TextureFormat.BC6H)
                return false;
        }
        return GraphicsFormatUtility.HasAlphaChannel(macro.graphicsFormat);
    }

    internal void Bind(MaterialPropertyBlock props)
    {
        props.SetTexture(HeightId, height);
        props.SetVector(GridId, grid);
        props.SetVector(RangeId, range);
        props.SetVector(TreeId, Tree);
        props.SetBuffer(NodesId, Nodes);
    }

    private void OnEnable() => RenderPipelineManager.beginCameraRendering += OnBeginCamera;
    private void OnDisable() => RenderPipelineManager.beginCameraRendering -= OnBeginCamera;

    private void OnBeginCamera(ScriptableRenderContext context, Camera camera)
    {
        bool wanted = camera.cameraType == CameraType.Game || camera.cameraType == CameraType.Reflection;
        if (Nodes == null || !wanted || (camera.cullingMask & (1 << PhysicsLayers.Statics)) == 0) return;
        if (CaveView.Buried(camera)) return;
        long startTicks = Stopwatch.GetTimestamp();
        try
        {
            if (!cameras.TryGetValue(camera, out MapTerrainCull cull))
            {
                if (cameras.Count >= 4) Evict(true);
                cameras.Add(camera, cull = new MapTerrainCull(this, camera, material));
            }
            if (sun == null || !sun.isActiveAndEnabled) sun = RenderSettings.sun;
            float shadowDistance = GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp ? urp.shadowDistance : 0f;
            cull.Cull(context, Datum.originPosition, sun != null ? sun.transform.forward : Vector3.down, shadowDistance);
            if (!LateDraw) cull.Draw();
            DrawSeaFromBelow(camera);
            cull.LastFrame = Time.frameCount;
            double ms = (Stopwatch.GetTimestamp() - startTicks) * (1000.0 / Stopwatch.Frequency);
            cull.Frames++;
            cull.CullMs += ms;
            cull.CullMaxMs = Math.Max(cull.CullMaxMs, ms);
        }
        catch (Exception error)
        {
            MapCatalog.Log?.LogError("[Maps] GPU terrain stopped: " + error);
            enabled = false;
            if (Fallback.Length == 0) EnsureLazyFallback(ownerEntry, transform);
            foreach (Renderer chunk in Fallback) if (chunk != null) chunk.forceRenderingOff = false;
        }
    }

    private static float Day()
    {
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        return level != null && level.sun != null ? Mathf.Clamp(.1f - 3f * level.sun.transform.forward.y, .02f, 1f) : 1f;
    }

    /// <summary>The game fogs out everything past 30 m under water. These maps have reefs, blue holes and a fault trench down there, so a
    /// camera below the surface sees about 250 m, bluer and darker with the depth. The game takes its own fog back when the camera surfaces.</summary>
    private static void ClearWater(CameraStateManager view)
    {
        float depth = Datum.LocalSeaY - view.transform.position.y, day = Day();
        depth /= 1f + .004f * depth;   // the fade is BS_Daylight's (Underwater.hlsl)
        RenderSettings.fogDensity = WaterDensity;
        RenderSettings.fogColor = new Color(WaterColour.x * Mathf.Exp(-.11f * depth) * day, WaterColour.y * Mathf.Exp(-.018f * depth) * day,
            WaterColour.z * Mathf.Exp(-.006f * depth) * day).gamma;
    }

    /// <summary>The game lays an opaque sheet 2 m under its waves, so no deeper floor ever shows. On these maps it lies where the water turns
    /// opaque, as dark as the deep, and out of a diver's sight.</summary>
    private static void SinkSheet(bool diving)
    {
        if (sheet == null)
        {
            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            Transform found = level != null && level.ocean != null ? level.ocean.transform.Find("oceanUnderlay") : null;
            if (found == null || !found.TryGetComponent(out sheet)) return;
            SheetHome(found);
            var deep = new MaterialPropertyBlock();
            deep.SetColor(ShaderIds.BaseColor, new Color(.02f, .12f, .19f));
            deep.SetFloat(ShaderIds.Smoothness, 0f);
            sheet.SetPropertyBlock(deep);
        }
        if (sheet.transform.localPosition.y != -SeeDepth) sheet.transform.localPosition = new Vector3(sheetHome.x, -SeeDepth, sheetHome.z);
        sheet.forceRenderingOff = diving || WeatherState.Airless;
    }

    // The game draws no water from below: its sky, the clouds and the islands above would show straight through.
    private void DrawSeaFromBelow(Camera camera)
    {
        if (seaShader == null || WeatherState.Airless || camera.transform.position.y >= Datum.LocalSeaY) return;
        if (sea == null) sea = new Material(seaShader) { name = "BoscaliSeaFromBelow" };
        sea.SetVector(SeaId, new Vector4(Datum.originPosition.x, Datum.LocalSeaY, Datum.originPosition.z, 0f));
        sea.SetVector(SkyId, new Vector4(.55f, .85f, 1f, 1f) * (1.4f * Day()));
        var render = new RenderParams(sea)
        {
            camera = camera, layer = PhysicsLayers.Statics, renderingLayerMask = 3, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false,
            worldBounds = new Bounds(camera.transform.position, Vector3.one * 1000f),
        };
        Graphics.RenderPrimitives(in render, MeshTopology.Triangles, 3);
    }

    private void LateUpdate()
    {
        CameraStateManager view = SceneSingleton<CameraStateManager>.i;
        bool diving = view != null && view.IsUnderwater();
        if (diving) ClearWater(view);
        SinkSheet(diving);
        if (LateDraw)
            foreach (MapTerrainCull cull in cameras.Values)
                if (cull.Camera != null && cull.Camera.isActiveAndEnabled && Time.frameCount - cull.LastFrame <= 2) cull.Draw();
        Evict(false);
    }

    private void Evict(bool makeRoom)
    {
        MapTerrainCull oldest = null;
        bool stale = false;
        foreach (MapTerrainCull cull in cameras.Values)
        {
            stale |= cull.Camera == null || Time.frameCount - cull.LastFrame > 120;
            if (oldest == null || cull.LastFrame < oldest.LastFrame) oldest = cull;
        }
        if (!stale && !(makeRoom && oldest != null)) return;
        evictKeys.Clear();
        foreach (KeyValuePair<Camera, MapTerrainCull> pair in cameras)
        {
            MapTerrainCull cull = pair.Value;
            if (cull.Camera == null || Time.frameCount - cull.LastFrame > 120 || (makeRoom && !stale && cull == oldest))
                evictKeys.Add(pair.Key);
        }
        for (int i = 0; i < evictKeys.Count; i++)
        {
            Camera key = evictKeys[i];
            if (cameras.TryGetValue(key, out MapTerrainCull cull))
            {
                cameras.Remove(key);
                cull.Dispose();
            }
        }
        evictKeys.Clear();
    }

    private void OnDestroy()
    {
        foreach (MapTerrainCull cull in cameras.Values) cull.Dispose();
        cameras.Clear();
        Nodes?.Dispose();
        Indices?.Dispose();
        if (height != null && ownsHeight) Object.Destroy(height);
        if (material != null) Object.Destroy(material);
        if (margin != null) Object.Destroy(margin);
        if (sea != null) Object.Destroy(sea);
        if (sheet == null) return;
        sheet.transform.localPosition = sheetHome;
        sheet.SetPropertyBlock(null);
        sheet.forceRenderingOff = false;
        sheet = null;
    }
}
