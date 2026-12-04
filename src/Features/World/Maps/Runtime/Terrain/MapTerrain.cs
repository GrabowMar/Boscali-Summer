using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using BoscaliSummer.Features.Maps.Domain;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Maps.Runtime.Terrain
{
    /// <summary>
    /// The GPU quadtree terrain (kit docs/map-overhaul/R8-GPU-TERRAIN-DEM.md R8.1): every game camera that sees the Statics
    /// layer gets its own cull (TerrainCull.compute) at <c>beginCameraRendering</c> and one indirect draw of 16x16-quad
    /// patches with <c>BoscaliTerrain.shader</c>. Map space throughout; the floating origin enters only as a shader vector.
    /// </summary>
    internal sealed class MapTerrain : MonoBehaviour
    {
        private const string BundleFile = "terrain-gpu.bundle";
        private static readonly int HeightId = Shader.PropertyToID("_BS_Height"), GridId = Shader.PropertyToID("_BS_Grid"),
            RangeId = Shader.PropertyToID("_BS_HeightRange"), TreeId = Shader.PropertyToID("_BS_Tree"), NodesId = Shader.PropertyToID("_BS_Nodes");
        private static AssetBundle bundle;
        private static Shader shader;
        private static ComputeShader kernels;
        private static string loadProblem;

        /// <summary>R8.1.5's alternative: queue the draw in LateUpdate instead of inside beginCameraRendering.</summary>
        internal static bool LateDraw;

        private readonly Dictionary<Camera, MapTerrainCull> cameras = new Dictionary<Camera, MapTerrainCull>();
        private Texture2D height;
        private bool ownsHeight;
        private Material material;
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

        /// <summary>Null when the shader and kernels loaded and this GPU can run them, else why not (R8.1.10).</summary>
        internal static string Unsupported()
        {
            if (!SystemInfo.supportsComputeShaders) return "no compute shaders";
            if (SystemInfo.maxComputeBufferInputsVertex < 2) return "fewer than 2 vertex-stage buffers";
            if (bundle == null && loadProblem == null)
            {
                byte[] bytes = MapCatalog.ReadAsset(BundleFile, 16 * 1024 * 1024, out _);
                bundle = bytes != null ? AssetBundle.LoadFromMemory(bytes) : null;
                shader = bundle != null ? bundle.LoadAsset<Shader>("Assets/Map/Terrain/BoscaliTerrain.shader") : null;
                kernels = bundle != null ? bundle.LoadAsset<ComputeShader>("Assets/Map/Terrain/TerrainCull.compute") : null;
                if (bundle == null) loadProblem = BundleFile + " is missing";
                else if (shader == null || !shader.isSupported) loadProblem = "BoscaliTerrain.shader is unsupported";
                else if (kernels == null || new[] { "CSReset", "CSSelect", "CSNextPass", "CSLodMap", "CSSeams" }.Any(k => !kernels.HasKernel(k)))
                    loadProblem = "TerrainCull.compute lacks a kernel";
            }
            return loadProblem;
        }

        /// <summary>Uploads the base field (R16, row 0 south, <paramref name="res"/>² texels of <paramref name="cell"/> m) and its
        /// quadtree. Returns (node build ms, upload ms).</summary>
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

        /// <summary>The baked path (R8.1.9): the bundle's <c>height</c> texture (not destroyed here) and <c>nodes</c>. Returns upload ms.</summary>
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

        /// <summary>The drawn surface's height function H at map points, evaluated by the GPU (TerrainCull.compute CSProbe, the
        /// shader's own BS_Height); null when the kernel bundle predates the probe.</summary>
        internal float[] Probe(Vector2[] points)
        {
            if (!kernels.HasKernel("CSProbe") || points.Length == 0) return null;
            int kernel = kernels.FindKernel("CSProbe");
            using (var input = new GraphicsBuffer(GraphicsBuffer.Target.Structured, points.Length, 8))
            using (var output = new GraphicsBuffer(GraphicsBuffer.Target.Structured, points.Length, 4))
            {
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
        }

        /// <summary>The fallback chunks this terrain hides while it draws, shown again if it stops.</summary>
        internal Renderer[] Fallback = new Renderer[0];

        private static ConfigEntry<string> mode;

        /// <summary>[Maps] Terrain (R8.1.10): auto draws the GPU terrain where it can, gpu insists (and logs why not), mesh keeps
        /// the bake's coarse fallback chunks. Bound on first use, when the plugin's config file exists.</summary>
        internal static string Mode
        {
            get
            {
                if (mode == null && Chainloader.PluginInfos.TryGetValue(BoscaliSummer.Core.Plugin.PluginGuid, out PluginInfo plugin) && plugin.Instance != null)
                {
                    mode = plugin.Instance.Config.Bind("Maps", "Terrain", "auto", new ConfigDescription(
                        "How the ground of the mod's maps is drawn: auto (the GPU terrain when this machine runs it), gpu (always; an error " +
                        "is logged when it cannot), mesh (the coarse fallback mesh, for bug reports). Collision is the same in every mode.",
                        new AcceptableValueList<string>("auto", "gpu", "mesh")));
                    BoscaliSummer.Core.Config.ConfigMenu.HideLazy(mode);
                }
                return mode != null ? mode.Value : "auto";
            }
        }

        /// <summary>On the live copy of a GPU-terrain map: draws its ground here and hides the fallback chunks, unless
        /// <see cref="Mode"/> or this machine says otherwise (the chunks then stay).</summary>
        internal static void AttachLive(MapEntry entry, Transform map)
        {
            if (map.GetComponent<MapTerrain>() != null) return;
            MapManifest.TerrainInfo info = entry.Manifest.terrain;
            if (!Wanted(out string why))
            {
                MapCatalog.Log?.LogInfo("[Maps] " + entry.Manifest.displayName + " draws its fallback ground mesh: " + why + ".");
                return;
            }
            var terrain = map.gameObject.AddComponent<MapTerrain>();
            Transform chunks = map.Find("Terrain");
            terrain.Fallback = chunks != null ? chunks.GetComponentsInChildren<Renderer>(true) : new Renderer[0];
            double ms;
            try
            {
                ms = terrain.Configure(entry.HeightTexture, entry.Nodes, info.res, info.cell, info.floor, info.span);
                terrain.Dress(terrain.Fallback.Select(r => r.sharedMaterial).FirstOrDefault(m => m != null && m.name.StartsWith("BoscaliMapTerrain", StringComparison.Ordinal)), info);
            }
            catch (Exception error)
            {
                Object.Destroy(terrain);
                MapCatalog.Log?.LogError("[Maps] " + entry.Manifest.displayName + " keeps its fallback ground mesh: the GPU terrain did not start: " + error.Message);
                return;
            }
            foreach (Renderer chunk in terrain.Fallback) chunk.forceRenderingOff = true;
            MapCatalog.Log?.LogInfo("[Maps] " + entry.Manifest.displayName + " draws the GPU terrain (" + terrain.NodeCount + " nodes, uploaded in " +
                ms.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + " ms); " + terrain.Fallback.Length + " fallback chunks hidden.");
        }

        /// <summary>Whether a GPU-terrain map should be drawn by this class here, with the reason when not.</summary>
        internal static bool Wanted(out string why)
        {
            string setting = Mode;
            why = setting == "mesh" ? "[Maps] Terrain = mesh" : GameManager.IsHeadless ? "headless" : Unsupported();
            if (why != null && setting == "gpu") MapCatalog.Log?.LogError("[Maps] Terrain = gpu, but the GPU terrain cannot run: " + why);
            return why == null;
        }

        /// <summary>16x16 quads over the 17x17 grid, clockwise seen from above; SV_VertexID is the grid index.</summary>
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

        /// <summary>
        /// R8.4.1 T4: the look takes the very textures MapGround.Dress gave the fallback chunks' copy of the game's ground
        /// material (map colour, normal and occlusion, cover weights, and each ground slot's skins, the game's own where the
        /// map sets none), so both paths follow the game's look; and the vault portals' hole boxes.
        /// </summary>
        internal void Dress(Material ground, MapManifest.TerrainInfo info)
        {
            if (ground == null) throw new InvalidOperationException("the fallback chunks carry no dressed ground material");
            void Copy(string from, string to, Texture fallback) =>
                material.SetTexture(to, ground.HasProperty(from) && ground.GetTexture(from) != null ? ground.GetTexture(from) : fallback);
            Copy("_macro_basecolor", "_BS_Macro", Texture2D.grayTexture);
            Copy("_macro_normal", "_BS_MacroNormal", Texture2D.normalTexture);
            Copy("_macro_ao", "_BS_MacroAO", Texture2D.whiteTexture);
            foreach (string cover in new[] { "grass", "rock", "lush", "fields" })
                Copy("_splat_" + cover, "_BS_Splat" + char.ToUpperInvariant(cover[0]) + cover.Substring(1), Texture2D.blackTexture);
            foreach (KeyValuePair<string, (string[] albedo, string[] normal)> slot in MapGround.SkinSlots)
            {
                string name = "_BS_" + char.ToUpperInvariant(slot.Key[0]) + slot.Key.Substring(1);
                Copy(MapGround.Sample + slot.Value.albedo[0] + MapGround.SampleEnd, name, Texture2D.grayTexture);
                Copy(MapGround.Sample + slot.Value.normal[0] + MapGround.SampleEnd, name + "N", Texture2D.normalTexture);
            }
            if (ground.HasProperty("_detail_scale")) material.SetFloat("_BS_DetailScale", ground.GetVector("_detail_scale").x);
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
            Stopwatch clock = Stopwatch.StartNew();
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
                double ms = clock.Elapsed.TotalMilliseconds;
                cull.Frames++;
                cull.CullMs += ms;
                cull.CullMaxMs = Math.Max(cull.CullMaxMs, ms);
            }
            catch (Exception error)
            {
                MapCatalog.Log?.LogError("[Maps] GPU terrain stopped: " + error);
                enabled = false;
                foreach (Renderer chunk in Fallback) if (chunk != null) chunk.forceRenderingOff = false;   // the coarse ground comes back
            }
        }

        private void LateUpdate()
        {
            if (LateDraw)
                foreach (MapTerrainCull cull in cameras.Values)
                    if (cull.Camera != null && cull.Camera.isActiveAndEnabled && Time.frameCount - cull.LastFrame <= 2) cull.Draw();
            Evict(false);
        }

        // At most 4 camera states, each dropped after 120 frames unseen (R8.1.5).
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
            foreach (var pair in cameras.Where(p => p.Value.Camera == null || Time.frameCount - p.Value.LastFrame > 120 || (makeRoom && !stale && p.Value == oldest)).ToList())
            {
                cameras.Remove(pair.Key);
                pair.Value.Dispose();
            }
        }

        private void OnDestroy()
        {
            foreach (MapTerrainCull cull in cameras.Values) cull.Dispose();
            cameras.Clear();
            Nodes?.Dispose();
            Indices?.Dispose();
            if (height != null && ownsHeight) Object.Destroy(height);
            if (material != null) Object.Destroy(material);
        }
    }
}
