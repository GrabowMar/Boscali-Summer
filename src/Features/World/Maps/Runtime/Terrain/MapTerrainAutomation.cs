using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using BoscaliSummer.Features.Maps.Domain;
using NuclearOption.Effects;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Maps.Runtime.Terrain
{
    /// <summary>
    /// Gate G-T1 of kit docs/map-overhaul/R8-GPU-TERRAIN-DEM.md (R8.4.2 step 1), called from the <c>maps-terrain-gt1</c> sim
    /// scenario through the "call" op, never by the game. Puts a MapTerrain on the live map from a generator folder's
    /// height.r16, hides the mesh ground, renders probe frames (magenta clear) and reports per-camera cull numbers. Each step
    /// logs one <c>[Maps] terrain ...</c> line and returns the same numbers.
    /// </summary>
    public static class MapTerrainAutomation
    {
        private static readonly Dictionary<string, Color32[]> frames = new Dictionary<string, Color32[]>();

        // Mono's Process.WorkingSet64 reads 0 in the game: ask Windows.
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct MemoryCounters
        {
            public uint cb, PageFaultCount;
            public UIntPtr PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage, QuotaPeakNonPagedPoolUsage, QuotaNonPagedPoolUsage, PagefileUsage, PeakPagefileUsage;
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "K32GetProcessMemoryInfo")]
        private static extern bool GetProcessMemoryInfo(IntPtr process, out MemoryCounters counters, uint size);

        /// <summary>Working set, its peak and the private commit, in MiB.</summary>
        internal static (long now, long peak, long commit) Memory()
        {
            var counters = new MemoryCounters { cb = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(MemoryCounters)) };
            if (!GetProcessMemoryInfo(GetCurrentProcess(), out counters, counters.cb)) return (0, 0, 0);
            const long MiB = 1024 * 1024;
            return ((long)counters.WorkingSetSize.ToUInt64() / MiB, (long)counters.PeakWorkingSetSize.ToUInt64() / MiB, (long)counters.PagefileUsage.ToUInt64() / MiB);
        }

        public static Dictionary<string, object> Step(Dictionary<string, object> args)
        {
            string Text(string key, string fallback) => args != null && args.TryGetValue(key, out object v) && v != null ? v.ToString() : fallback;
            float Number(string key, float fallback) => args != null && args.TryGetValue(key, out object v) && v != null ? Convert.ToSingle(v, CultureInfo.InvariantCulture) : fallback;
            string what = Text("do", "stats");
            var said = new Dictionary<string, object> { ["do"] = what };
            GameObject live = MapCatalog.Loaded()?.Live != null ? MapCatalog.Loaded().Live.gameObject : null;
            MapTerrain terrain = live != null ? live.GetComponent<MapTerrain>() : null;
            switch (what)
            {
                case "start":
                {
                    if (live == null) throw new InvalidOperationException("no mod map is live");
                    said["unsupported"] = MapTerrain.Unsupported() ?? "";
                    string folder = Text("source", "");
                    MapManifest map = MapManifest.Parse(File.ReadAllText(Path.Combine(folder, "map.json")));
                    byte[] r16 = File.ReadAllBytes(Path.Combine(folder, "height.r16"));
                    if (terrain != null) Object.Destroy(terrain);
                    terrain = live.AddComponent<MapTerrain>();
                    (double nodesMs, double uploadMs) = terrain.Configure(r16, map.res, map.cell, map.heightFloor, map.heightSpan);
                    said["res"] = map.res;
                    said["cell"] = map.cell;
                    said["maxDepth"] = terrain.MaxDepth;
                    said["nodes"] = terrain.NodeCount;
                    said["nodesMs"] = nodesMs;
                    said["uploadMs"] = uploadMs;
                    said["lowest"] = terrain.LowestHeight;
                    // How well this height field matches the bundle's mesh colliders (the same generator run or not).
                    var random = new System.Random(81);
                    var misses = new List<float>();
                    float half = map.res * map.cell * .5f;
                    for (int n = 0; n < 2000; n++)
                    {
                        float x = (float)(random.NextDouble() * 2 - 1) * (half - 500f), z = (float)(random.NextDouble() * 2 - 1) * (half - 500f);
                        float h = Bilinear(r16, map, x, z);
                        if (h < 5f) continue;
                        Vector3 from = new GlobalPosition(x, 9000f, z).ToLocalPosition();
                        if (Physics.Raycast(from, Vector3.down, out RaycastHit hit, 12000f, 1 << PhysicsLayers.Statics, QueryTriggerInteraction.Ignore))
                            misses.Add(Math.Abs(hit.point.y - Datum.LocalSeaY - h));
                    }
                    misses.Sort();
                    said["meshMatchPoints"] = misses.Count;
                    said["meshMatchP50"] = misses.Count > 0 ? misses[misses.Count / 2] : -1f;
                    said["meshMatchP95"] = misses.Count > 0 ? misses[(int)(misses.Count * .95f)] : -1f;
                    break;
                }
                case "mesh":   // the baked mesh ground on or off (colliders stay)
                {
                    bool on = Number("on", 1f) > 0f;
                    Transform ground = live != null ? live.transform.Find("Terrain") : null;
                    int count = 0;
                    if (ground != null)
                        foreach (Renderer renderer in ground.GetComponentsInChildren<Renderer>(true)) { renderer.forceRenderingOff = !on; count++; }
                    said["renderers"] = count;
                    break;
                }
                case "gpu":
                    if (terrain != null) terrain.enabled = Number("on", 1f) > 0f;
                    said["enabled"] = terrain != null && terrain.enabled;
                    break;
                case "late":
                    MapTerrain.LateDraw = Number("on", 1f) > 0f;
                    said["late"] = MapTerrain.LateDraw;
                    break;
                case "shadows":   // the ShadowCaster pass on or off
                    if (terrain != null) terrain.Material.SetShaderPassEnabled("ShadowCaster", Number("on", 1f) > 0f);
                    said["casting"] = terrain != null && terrain.Material.GetShaderPassEnabled("ShadowCaster");
                    break;
                case "stats":
                    if (terrain == null) break;
                    int i = 0;
                    foreach (MapTerrainCull cull in terrain.Cameras)
                    {
                        string c = "cam" + i++ + "_";
                        said[c + "name"] = cull.Camera != null ? cull.Camera.name : "gone";
                        said[c + "visible"] = cull.Visible;
                        said[c + "overflow"] = cull.Overflow;
                        said[c + "eps"] = cull.PixelError;
                        said[c + "epsMax"] = cull.MaxPixelError;
                        said[c + "frames"] = cull.Frames;
                        said[c + "cullMs"] = cull.Frames > 0 ? cull.CullMs / cull.Frames : 0.0;
                        said[c + "cullMaxMs"] = cull.CullMaxMs;
                        if (Number("reset", 0f) > 0f) { cull.Frames = 0; cull.CullMs = cull.CullMaxMs = 0; }
                    }
                    said["cameras"] = i;
                    said["late"] = MapTerrain.LateDraw;
                    said["shadowDistance"] = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline is UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset urp ? urp.shadowDistance : -1f;
                    (long now, long peak, long commit) = Memory();
                    said["workingSetMiB"] = now;
                    said["peakWorkingSetMiB"] = peak;
                    said["frameMs"] = Time.smoothDeltaTime * 1000f;
                    break;
                case "shift":   // one floating-origin shift, as the game makes it when the camera strays
                {
                    Vector3 before = Datum.originPosition;
                    Stopwatch clock = Stopwatch.StartNew();
                    FloatingOrigin.Instance.OriginShift(new Vector3(Number("x", 8192f), 0f, Number("z", 8192f)));
                    said["shiftMs"] = clock.Elapsed.TotalMilliseconds;
                    said["originBefore"] = Vec(before);
                    said["originAfter"] = Vec(Datum.originPosition);
                    break;
                }
                case "render":
                    Render(args, said, Text("name", "frame"), Text("diff", ""), Number);
                    break;
                case "info":
                    Info(live, said);
                    break;
                case "probe":
                    Probe(live, terrain, said, (int)Number("n", 10000f), (int)Number("seed", 7f));
                    break;
                case "grass":
                    Grass(live, terrain, said, (int)Number("n", 100f), (int)Number("seed", 11f));
                    break;
                case "donor":   // T4: the game's ground material as a black box on a flat quad
                    MapTerrainLookProbe.Donor(args, said, Text, Number);
                    break;
                case "renderer":   // T4: decal technique and renderer features
                    MapTerrainLookProbe.Renderer(said);
                    break;
                case "scorch":   // T4: a scorch decal and a blast-map scar at a map point
                    MapTerrainLookProbe.Scorch(said, Number("x", 0f), Number("z", 0f), Number("size", 60f), Number("blast", 0f));
                    break;
                case "look":   // T4: set GPU terrain material floats by name for tuning sweeps
                    foreach (KeyValuePair<string, object> pair in args ?? new Dictionary<string, object>())
                        if (pair.Key != "do" && terrain != null && terrain.Material.HasProperty(pair.Key))
                        {
                            terrain.Material.SetFloat(pair.Key, Convert.ToSingle(pair.Value, CultureInfo.InvariantCulture));
                            said[pair.Key] = terrain.Material.GetFloat(pair.Key);
                        }
                    break;
                default:
                    said["ok"] = false;
                    break;
            }
            MapCatalog.Log?.LogInfo("[Maps] terrain " + string.Join(", ", said.Select(q => q.Key + " " + (q.Value is float f ? f.ToString("G6", CultureInfo.InvariantCulture)
                : q.Value is double d ? d.ToString("F3", CultureInfo.InvariantCulture) : q.Value))));
            return said;
        }

        /// <summary>R8.4.1 T3: how the live map's ground is set up (collider, render mode, the grass proxy) and what it costs.</summary>
        private static void Info(GameObject live, Dictionary<string, object> said)
        {
            MapEntry entry = MapCatalog.Loaded();
            if (live == null || entry == null) throw new InvalidOperationException("no mod map is live");
            Transform holder = live.transform.Find(MapTerrainCollider.Name);
            var collider = holder != null ? holder.GetComponent<TerrainCollider>() : null;
            said["gpuBundle"] = entry.Field != null;
            said["mode"] = MapTerrain.Mode;
            said["collider"] = collider != null;
            said["colliderEnabled"] = collider != null && collider.enabled && collider.gameObject.activeInHierarchy;
            said["colliderLayer"] = holder != null ? holder.gameObject.layer : -1;
            said["colliderGround"] = collider != null && GameAssets.i != null && collider.sharedMaterial == GameAssets.i.terrainMaterial;
            said["colliderBuildMs"] = entry.ColliderMs;
            said["colliderVertices"] = collider != null ? collider.terrainData.heightmapResolution : 0;
            said["colliderWorkingSetMiB"] = entry.ColliderWorkingSetMiB;   // Profiler.GetRuntimeMemorySizeLong reads 0 outside development builds
            said["mipLimit"] = QualitySettings.globalTextureMipmapLimit;
            if (entry.HeightTexture != null && entry.Field != null)   // what the GPU holds of the base field
            {
                AsyncGPUReadbackRequest back = AsyncGPUReadback.Request(entry.HeightTexture, 0);
                back.WaitForCompletion();
                said["heightReadback"] = back.hasError ? "failed" : "ok";
                if (!back.hasError)
                {
                    var gpu = back.GetData<ushort>();
                    int same = 0, n = 0;
                    for (int i = 0; i < gpu.Length && i < entry.Field.Samples.Length; i += 997, n++) if (gpu[i] == entry.Field.Samples[i]) same++;
                    said["heightGpuMatches"] = n > 0 ? same / (float)n : 0f;
                }
            }
            said["meshColliders"] = live.GetComponentsInChildren<MeshCollider>(true).Count(c => GameAssets.i != null && c.sharedMaterial == GameAssets.i.terrainMaterial);
            MapTerrain terrain = live.GetComponent<MapTerrain>();
            said["gpu"] = terrain != null && terrain.enabled;
            said["fallbackHidden"] = terrain != null ? terrain.Fallback.Count(r => r != null && r.forceRenderingOff) : 0;
            Transform ground = live.transform.Find("Terrain");
            said["fallbackChunks"] = ground != null ? ground.childCount : 0;
            var heights = live.GetComponentInChildren<TerrainHeightMap>(true);
            said["grassActive"] = heights != null && heights.IsActive;
            said["proxy"] = live.transform.Find("TerrainHeightProxy") != null;
            said["proxyBakes"] = MapTerrainHeightBake.Bakes;
            said["proxyBakeMs"] = MapTerrainHeightBake.Bakes > 0 ? MapTerrainHeightBake.BakeMs / MapTerrainHeightBake.Bakes : 0.0;
            said["origin"] = Vec(Datum.originPosition);
            (long now, long peak, long commit) = Memory();
            said["workingSetMiB"] = now;
            said["peakWorkingSetMiB"] = peak;
        }

        /// <summary>
        /// R8.1.11 render vs collider: <paramref name="n"/> random land points, the drawn surface's H (the GPU probe kernel, else
        /// the same bilinear on the CPU) against a ray down onto the TerrainCollider; then the same on strips and roads. Also
        /// which collider a plain Statics ray meets first, and which grid triangulation the collider holds.
        /// </summary>
        private static void Probe(GameObject live, MapTerrain terrain, Dictionary<string, object> said, int n, int seed)
        {
            MapEntry entry = MapCatalog.Loaded();
            TerrainField field = entry?.Field ?? throw new InvalidOperationException("the live map has no GPU terrain field");
            var collider = live.transform.Find(MapTerrainCollider.Name)?.GetComponent<TerrainCollider>() ?? throw new InvalidOperationException("no TerrainCollider");
            var random = new System.Random(seed);
            float half = field.Res * field.Cell * .5f - 100f;
            var land = new List<Vector2>();
            for (int tries = 0; land.Count < n && tries < n * 100; tries++)
            {
                float x = (float)(random.NextDouble() * 2 - 1) * half, z = (float)(random.NextDouble() * 2 - 1) * half;
                if (field.Height(x, z) > .5f) land.Add(new Vector2(x, z));
            }
            var flat = new List<Vector2>();   // pads, runways and roads
            foreach (MapManifest.Strip strip in entry.Manifest.strips ?? new MapManifest.Strip[0])
            {
                float a = strip.heading * Mathf.Deg2Rad;
                for (int k = 0; k < 40; k++)
                {
                    float along = ((float)random.NextDouble() - .5f) * strip.length * .9f, across = ((float)random.NextDouble() - .5f) * strip.width * .8f;
                    flat.Add(new Vector2(strip.x + Mathf.Sin(a) * along + Mathf.Cos(a) * across, strip.z + Mathf.Cos(a) * along - Mathf.Sin(a) * across));
                }
            }
            int strips = flat.Count;
            foreach (MapManifest.Way way in entry.Manifest.roads ?? new MapManifest.Way[0])
                for (int i = 0; way?.points != null && i + 5 < way.points.Length && flat.Count < strips + 2000; i += 3)
                {
                    float f = (float)random.NextDouble();
                    var p = new Vector2(Mathf.Lerp(way.points[i], way.points[i + 3], f), Mathf.Lerp(way.points[i + 2], way.points[i + 5], f));
                    if (field.Height(p.x, p.y) > .5f) flat.Add(p);
                }
            Vector2[] all = land.Concat(flat).ToArray();
            Stopwatch clock = Stopwatch.StartNew();
            float[] gpu = terrain != null ? terrain.Probe(all) : null;
            said["probeMs"] = clock.Elapsed.TotalMilliseconds;
            said["probe"] = gpu != null ? "gpu" : "cpu";
            float top = field.Floor + field.Span + 200f;
            var landMiss = new List<float>();
            var stripMiss = new List<float>();
            var roadMiss = new List<float>();
            var swne = new List<float>();
            var nwse = new List<float>();
            float cpuGpu = 0f, worst = -1f;
            Vector2 worstAt = default;
            int firstTerrain = 0, noHit = 0;
            for (int k = 0; k < all.Length; k++)
            {
                Vector2 p = all[k];
                float h = gpu != null ? gpu[k] : field.Height(p.x, p.y);
                cpuGpu = Math.Max(cpuGpu, Math.Abs(h - field.Height(p.x, p.y)));
                Vector3 from = new GlobalPosition(p.x, top, p.y).ToLocalPosition();
                if (Physics.Raycast(from, Vector3.down, out RaycastHit first, top - field.Floor + 100f, 1 << PhysicsLayers.Statics, QueryTriggerInteraction.Ignore) && first.collider == collider)
                    firstTerrain++;
                if (!collider.Raycast(new Ray(from, Vector3.down), out RaycastHit hit, top - field.Floor + 100f)) { noHit++; continue; }
                float y = hit.point.y - Datum.LocalSeaY, miss = Math.Abs(y - h);
                (k < land.Count ? landMiss : k < land.Count + strips ? stripMiss : roadMiss).Add(miss);
                swne.Add(Math.Abs(y - field.Triangle(p.x, p.y, true)));
                nwse.Add(Math.Abs(y - field.Triangle(p.x, p.y, false)));
                if (k < land.Count && miss > worst) { worst = miss; worstAt = p; }
            }
            said["landPoints"] = land.Count;
            said["flatPoints"] = flat.Count;
            said["stripPoints"] = strips;
            said["noHit"] = noHit;
            said["firstHitTerrainShare"] = all.Length > 0 ? firstTerrain / (float)all.Length : 0f;
            Stats(said, "land", landMiss);
            Stats(said, "strip", stripMiss);
            Stats(said, "road", roadMiss);
            Stats(said, "triSWNE", swne);
            Stats(said, "triNWSE", nwse);
            said["gpuVsCpuMax"] = cpuGpu;
            said["landWorstAt"] = string.Format(CultureInfo.InvariantCulture, "{0:0} {1:0}", worstAt.x, worstAt.y);
        }

        private static void Stats(Dictionary<string, object> said, string name, List<float> values)
        {
            values.Sort();
            said[name + "P50"] = values.Count > 0 ? values[values.Count / 2] : -1f;
            said[name + "P99"] = values.Count > 0 ? values[Math.Min(values.Count - 1, (int)(values.Count * .99f))] : -1f;
            said[name + "Max"] = values.Count > 0 ? values[values.Count - 1] : -1f;
        }

        /// <summary>
        /// R8.1.11 grass seating: bakes the game's TerrainHeightMap window where the grass has it now (the proxy fills it), reads
        /// it back and decodes it as the game's MinMax range, then compares <paramref name="n"/> land texels with H. Both row
        /// orders are reported; the right one is far closer.
        /// </summary>
        private static void Grass(GameObject live, MapTerrain terrain, Dictionary<string, object> said, int n, int seed)
        {
            MapEntry entry = MapCatalog.Loaded();
            TerrainField field = entry?.Field ?? throw new InvalidOperationException("the live map has no GPU terrain field");
            var heights = live.GetComponentInChildren<TerrainHeightMap>(true);
            var detail = live.GetComponentInChildren<DetailRenderer>(true);
            said["active"] = heights != null && heights.IsActive;
            if (heights == null || detail == null || !heights.IsActive) return;
            Vector2Int index = detail.WindowIndex;
            var cmd = new CommandBuffer { name = "TerrainGrassProbe" };
            heights.BakeWindow(cmd, index);
            Graphics.ExecuteCommandBuffer(cmd);
            cmd.Release();
            AsyncGPUReadbackRequest request = AsyncGPUReadback.Request(heights.heightMap);
            request.WaitForCompletion();
            if (request.hasError) throw new InvalidOperationException("the grass height window could not be read back");
            ushort[] texels = request.GetData<ushort>().ToArray();
            int res = heights.heightMap.width, size = detail.windowSize;
            float cx = index.x * detail.windowSnapping, cz = index.y * detail.windowSnapping, min = heights.height.Min, range = heights.height.GetRange();
            said["window"] = string.Format(CultureInfo.InvariantCulture, "{0:0} {1:0} {2} m {3} px", cx, cz, size, res);
            said["proxyCentre"] = string.Format(CultureInfo.InvariantCulture, "{0:0} {1:0}", MapTerrainHeightBake.LastCentre.x, MapTerrainHeightBake.LastCentre.y);
            var random = new System.Random(seed);
            var points = new List<(int px, int py)>();
            for (int tries = 0; points.Count < n && tries < n * 200; tries++)
            {
                int px = (int)(res * (.1 + .8 * random.NextDouble())), py = (int)(res * (.1 + .8 * random.NextDouble()));
                float x = cx - size * .5f + (px + .5f) * size / res, z = cz - size * .5f + (py + .5f) * size / res, zFlip = cz + size * .5f - (py + .5f) * size / res;
                if (field.Height(x, z) > 1f && field.Height(x, zFlip) > 1f) points.Add((px, py));
            }
            var where = points.Select(q => new Vector2(cx - size * .5f + (q.px + .5f) * size / res, cz - size * .5f + (q.py + .5f) * size / res))
                .Concat(points.Select(q => new Vector2(cx - size * .5f + (q.px + .5f) * size / res, cz + size * .5f - (q.py + .5f) * size / res))).ToArray();
            float[] h = terrain != null ? terrain.Probe(where) : null;
            said["probe"] = h != null ? "gpu" : "cpu";
            var up = new List<float>();
            var flip = new List<float>();
            var cpu = new List<float>();
            for (int k = 0; k < points.Count; k++)
            {
                float baked = texels[points[k].py * res + points[k].px] / 65535f * range + min;
                up.Add(Math.Abs(baked - (h != null ? h[k] : field.Height(where[k].x, where[k].y))));
                flip.Add(Math.Abs(baked - (h != null ? h[points.Count + k] : field.Height(where[points.Count + k].x, where[points.Count + k].y))));
                cpu.Add(Math.Abs(baked - field.Height(where[k].x, where[k].y)));
            }
            said["points"] = points.Count;
            Stats(said, "rowsNorth", up);
            Stats(said, "rowsSouth", flip);
            Stats(said, "rowsNorthCpu", cpu);
            said["heightMin"] = min;
            said["heightRange"] = range;
        }

        private static string Vec(Vector3 v) => string.Format(CultureInfo.InvariantCulture, "{0:0.##} {1:0.##} {2:0.##}", v.x, v.y, v.z);

        private static float Bilinear(byte[] r16, MapManifest map, float x, float z)
        {
            float H(int i, int j) => (r16[2 * (j * map.res + i)] | (r16[2 * (j * map.res + i) + 1] << 8)) / 65535f * map.heightSpan + map.heightFloor;
            float tx = Mathf.Clamp((x + map.res * map.cell * .5f) / map.cell - .5f, 0, map.res - 1), tz = Mathf.Clamp((z + map.res * map.cell * .5f) / map.cell - .5f, 0, map.res - 1);
            int i0 = Math.Min((int)tx, map.res - 2), j0 = Math.Min((int)tz, map.res - 2);
            float fx = tx - i0, fz = tz - j0;
            return Mathf.Lerp(Mathf.Lerp(H(i0, j0), H(i0 + 1, j0), fx), Mathf.Lerp(H(i0, j0 + 1), H(i0 + 1, j0 + 1), fx), fz);
        }

        /// <summary>One frame from a probe camera at map pose (x, y above sea, z, heading, pitch, fov), cleared magenta, with
        /// the main camera's layers: counts magenta pixels under and over the horizon line, saves a PNG, and diffs against an
        /// earlier frame by name.</summary>
        private static void Render(Dictionary<string, object> args, Dictionary<string, object> said, string name, string diff, Func<string, float, float> Number)
        {
            int w = (int)Number("w", 1920f), h = (int)Number("h", 1080f);
            Camera main = Camera.main;
            var go = new GameObject("TerrainProbeCamera");
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
            var texture = new Texture2D(w, h, TextureFormat.RGBA32, false);
            try
            {
                Camera camera = go.AddComponent<Camera>();
                if (main != null) camera.CopyFrom(main);
                camera.enabled = false;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.magenta;
                camera.targetTexture = rt;
                camera.fieldOfView = Number("fov", 50f);
                float heading = Number("heading", 0f), pitch = Number("pitch", 5f);
                camera.transform.SetPositionAndRotation(new GlobalPosition(Number("x", 0f), Number("y", 500f), Number("z", 0f)).ToLocalPosition(),
                    Quaternion.Euler(pitch, heading, 0f));
                Stopwatch clock = Stopwatch.StartNew();
                camera.Render();
                said["renderMs"] = clock.Elapsed.TotalMilliseconds;
                RenderTexture.active = rt;
                texture.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                texture.Apply();
                RenderTexture.active = null;
                Color32[] pixels = texture.GetPixels32();
                Vector3 far = camera.transform.position + new Vector3(Mathf.Sin(heading * Mathf.Deg2Rad), 0f, Mathf.Cos(heading * Mathf.Deg2Rad)) * 1e6f;
                int horizon = Mathf.Clamp(Mathf.FloorToInt(camera.WorldToViewportPoint(far).y * h), 0, h);   // rows below it see ground
                // A crack is clear colour with drawn ground above it in its column (row 0 is the bottom). Magenta under
                // the horizon line alone also counts the sky past the far plane, so it is reported but not the gate.
                int below = 0, holes = 0;
                for (int x = 0; x < w; x++)
                {
                    bool ground = false;
                    for (int y = h - 1; y >= 0; y--)
                    {
                        Color32 p = pixels[y * w + x];
                        bool clear = p.r >= 200 && p.g <= 60 && p.b >= 200;
                        if (!clear) ground = true;
                        else
                        {
                            if (ground) holes++;
                            if (y < horizon) below++;
                        }
                    }
                }
                said["horizonRow"] = horizon;
                said["magentaBelow"] = below;
                said["holes"] = holes;
                said["meanLuma"] = pixels.Average(p => (p.r + p.g + p.b) / 765f);
                if (diff.Length > 0 && frames.TryGetValue(diff, out Color32[] other) && other.Length == pixels.Length)
                {
                    double sum = 0;
                    int changed = 0;
                    for (int n = 0; n < pixels.Length; n++)
                    {
                        int delta = Math.Abs(pixels[n].r - other[n].r) + Math.Abs(pixels[n].g - other[n].g) + Math.Abs(pixels[n].b - other[n].b);
                        sum += delta / 3.0;
                        if (delta > 30) changed++;
                    }
                    said["diffMean"] = sum / pixels.Length;
                    said["diffChangedShare"] = changed / (float)pixels.Length;
                }
                frames[name] = pixels;
                string folder = Path.Combine(BepInEx.Paths.GameRootPath, "terrain-probe");
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(Path.Combine(folder, name + ".png"), texture.EncodeToPNG());
                said["png"] = Path.Combine(folder, name + ".png");
            }
            finally
            {
                Object.Destroy(go);
                rt.Release();
                Object.Destroy(rt);
                Object.Destroy(texture);
            }
        }
    }
}
