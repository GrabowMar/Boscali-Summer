using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Features.World.Domain;
using Object = UnityEngine.Object;
using BoscaliSummer.Core.Effects;

namespace BoscaliSummer.Features.World.Runtime;

internal sealed class MapTerrain : MonoBehaviour
{
    private const string BundleFile = "terrain-gpu.bundle";
    private static readonly int HeightId = Shader.PropertyToID("_BS_Height"), GridId = Shader.PropertyToID("_BS_Grid"),
        RangeId = Shader.PropertyToID("_BS_HeightRange"), TreeId = Shader.PropertyToID("_BS_Tree"), NodesId = Shader.PropertyToID("_BS_Nodes");
    private static AssetBundle bundle;
    private static Shader shader;
    private static ComputeShader kernels;
    private static string loadProblem;
    private static ConfigEntry<string> mode;

    internal static bool LateDraw;

    private readonly Dictionary<Camera, MapTerrainCull> cameras = new Dictionary<Camera, MapTerrainCull>();
    private readonly List<Camera> evictKeys = new List<Camera>();
    private MapEntry ownerEntry;
    private Texture2D height;
    private bool ownsHeight;
    private Material material, margin;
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
            kernels = bundle != null ? bundle.LoadAsset<ComputeShader>("Assets/Map/Terrain/TerrainCull.compute") : null;
            if (bundle == null) loadProblem = BundleFile + " is missing";
            else if (shader == null || !shader.isSupported) loadProblem = "BoscaliTerrain.shader is unsupported";
            else if (kernels == null || new[] { "CSReset", "CSSelect", "CSNextPass", "CSLodMap", "CSSeams" }.Any(k => !kernels.HasKernel(k)))
                loadProblem = "TerrainCull.compute lacks a kernel";
        }
        return loadProblem;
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
        float[] nodes = TerrainQuadtree.BuildNodes(heights, res, MaxDepth);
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
        kernels.SetBuffer(kernel, "_ProbeIn", input);
        kernels.SetBuffer(kernel, "_ProbeOut", output);
        kernels.SetInt("_ProbeCount", points.Length);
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
        Material groundMat = entry.GroundMaterial != null
            ? entry.GroundMaterial
            : terrain.Fallback.Select(r => r.sharedMaterial).FirstOrDefault(m => m != null && m.name.StartsWith("BoscaliMapTerrain", StringComparison.Ordinal));
        double ms;
        try
        {
            ms = terrain.Configure(entry.HeightTexture, entry.Nodes, info.res, info.cell, info.floor, info.span);
            terrain.Dress(groundMat, info);
            terrain.DressMargin(map);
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

    internal void Dress(Material ground, MapManifest.TerrainInfo info)
    {
        if (ground == null) throw new InvalidOperationException("the fallback chunks carry no dressed ground material");
        Texture Copy(string from, string to, Texture fallback)
        {
            Texture texture = MapGround.GroundTexture(ownerEntry, ground, from);
            material.SetTexture(to, texture != null ? texture : fallback);
            return texture;
        }
        Texture macroTex = Copy("_macro_basecolor", "_BS_Macro", Texture2D.grayTexture);
        // Use the map's own sampler for repeating ground detail at shallow viewing angles.
        // TerrainLook clamps the whole-map colour separately. Leave all stock assets alone.
        if (macroTex != null && ownerEntry?.GroundMaterial == ground &&
            macroTex == ownerEntry.Bundle.LoadAsset<Texture2D>("macro"))
        {
            macroTex.wrapMode = TextureWrapMode.Repeat;
            macroTex.filterMode = FilterMode.Trilinear;
            macroTex.anisoLevel = 8;
        }
        if (material.HasProperty("_BS_HasIce"))
            material.SetFloat("_BS_HasIce", MacroHasIceAlpha(macroTex) ? 1f : 0f);
        // Optional for compatibility with the earlier shared terrain bundle and the isolated shader probes.
        if (material.HasProperty("_BS_Climate"))
        {
            string biome = ownerEntry?.Manifest?.biome;
            material.SetVector("_BS_Climate", new Vector4(biome == "desert" ? 1f : 0f,
                biome == "tropical" ? 1f : 0f, biome == "arctic" ? 1f : 0f, 0f));
        }
        Texture macroNormal = Copy("_macro_normal", "_BS_MacroNormal", Texture2D.normalTexture);
        // The terrain masks span a whole map. They need a clamped anisotropic sampler
        // so their detail survives grazing angles without wrapping a coastline.
        if (macroNormal != null && ownerEntry?.GroundMaterial == ground &&
            macroNormal == ownerEntry.Bundle.LoadAsset<Texture2D>("macro_normal"))
        {
            macroNormal.wrapMode = TextureWrapMode.Clamp;
            macroNormal.filterMode = FilterMode.Trilinear;
            macroNormal.anisoLevel = 8;
        }
        Copy("_macro_ao", "_BS_MacroAO", Texture2D.whiteTexture);
        foreach (string cover in new[] { "grass", "rock", "lush", "fields" })
            Copy("_splat_" + cover, "_BS_Splat" + char.ToUpperInvariant(cover[0]) + cover.Substring(1), Texture2D.blackTexture);
        foreach (KeyValuePair<string, (string[] albedo, string[] normal)> slot in MapGround.SkinSlots)
        {
            string name = "_BS_" + char.ToUpperInvariant(slot.Key[0]) + slot.Key.Substring(1);
            Copy(MapGround.Sample + slot.Value.albedo[0] + MapGround.SampleEnd, name, Texture2D.grayTexture);
            Copy(MapGround.Sample + slot.Value.normal[0] + MapGround.SampleEnd, name + "N", Texture2D.normalTexture);
        }
        if (ownerEntry != null && ownerEntry.GroundDetailScale > 0f) material.SetFloat("_BS_DetailScale", ownerEntry.GroundDetailScale);
        else if (ground.HasProperty("_detail_scale")) material.SetFloat("_BS_DetailScale", ground.GetVector("_detail_scale").x);
        float[] holes = info.holes ?? new float[0];
        var boxes = new Vector4[16];
        int count = Math.Min(8, holes.Length / 5);
        for (int k = 0; k < count; k++)
        {
            float yaw = holes[5 * k + 4] * Mathf.Deg2Rad;
            boxes[2 * k] = new Vector4(holes[5 * k], holes[5 * k + 1], holes[5 * k + 2], holes[5 * k + 3]);
            boxes[2 * k + 1] = new Vector4(Mathf.Cos(yaw), Mathf.Sin(yaw), 0f, 0f);
        }
        material.SetVectorArray("_BS_Holes", boxes);
        material.SetFloat("_BS_HoleCount", count);
    }

    // An ice cap's margin past the map edge (BuildMapBundle.BuildIceMargin: UV1 holds the mirrored survey position)
    // takes the terrain's own look, so the ice runs on without a seam. Other maps keep their plain far mesh.
    private void DressMargin(Transform map)
    {
        Transform far = map.Find("Far");
        if (far == null || !far.TryGetComponent(out MeshFilter filter) || !far.TryGetComponent(out MeshRenderer renderer) ||
            filter.sharedMesh == null || !filter.sharedMesh.HasVertexAttribute(VertexAttribute.TexCoord1)) return;
        margin = new Material(material) { name = "BoscaliTerrainMargin" };
        margin.EnableKeyword("BS_ICE_MARGIN");
        margin.SetTexture(HeightId, height);
        margin.SetVector(GridId, grid);
        margin.SetVector(RangeId, range);
        renderer.sharedMaterial = margin;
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

    private void LateUpdate()
    {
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
    }
}
