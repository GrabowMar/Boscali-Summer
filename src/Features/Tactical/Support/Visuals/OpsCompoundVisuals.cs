using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Assets;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Util;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Visuals
{
    internal sealed class OpsCompoundVisuals : MonoBehaviour, ISceneService
    {
        private const float ScanInterval = 2f;
        private const int ScanCap = 4096;

        private static readonly string[][] Kinds =
        {
            new[] { SupportNaming.Prefix + "Uplink:", "uplink" },
            new[] { SupportNaming.Prefix + "Cyber:Center:", "center" },
            new[] { SupportNaming.Prefix + "Cyber:Truck:", "truck" },
            new[] { SupportNaming.Prefix + "Cyber:Camp:", "camp" },
            new[] { SupportNaming.Prefix + "Cyber:Launcher:", "launcher" },
        };

        private sealed class Dressed
        {
            public GameObject Model;
            public readonly List<Renderer> Hidden = new List<Renderer>(16);
        }

        private readonly Dictionary<Unit, Dressed> dressed = new Dictionary<Unit, Dressed>();
        private readonly List<Unit> scratch = new List<Unit>();
        private float nextScan;
        private int prewarmKind;
        private static int prewarmedModels, missionBuiltModels;

        private static readonly Dictionary<string, KeyValuePair<Mesh, Material[]>> models = new Dictionary<string, KeyValuePair<Mesh, Material[]>>();
        private static readonly Dictionary<string, Material> palette = new Dictionary<string, Material>();

        public void ResetForScene()
        {
            foreach (var pair in dressed) Undress(pair.Value);
            dressed.Clear();
            nextScan = 0f;
        }

        private void OnDestroy()
        {
            ResetForScene();
            if (live == this) live = null;
        }

        private void Update()
        {
            if (Application.isBatchMode) return;
            PrewarmModels();
            if (Time.unscaledTime < nextScan) return;
            nextScan = Time.unscaledTime + ScanInterval;

            scratch.Clear();
            foreach (var pair in dressed)
                if (pair.Key == null || pair.Key.disabled) scratch.Add(pair.Key);
            foreach (Unit gone in scratch) { Undress(dressed[gone]); dressed.Remove(gone); }

            List<Unit> units = UnitRegistry.allUnits;
            if (units == null) return;
            for (int i = 0; i < units.Count && i < ScanCap; i++)
            {
                Unit unit = units[i];
                if (unit == null || unit.disabled || !(unit is GroundVehicle) || dressed.ContainsKey(unit)) continue;
                string name = unit.NetworkUniqueName;
                if (name == null || !name.StartsWith(SupportNaming.Prefix, StringComparison.Ordinal)) continue;
                for (int k = 0; k < Kinds.Length; k++)
                    if (name.StartsWith(Kinds[k][0], StringComparison.Ordinal)) { Dress(unit, Kinds[k][1]); break; }
            }
        }

        private void PrewarmModels()
        {
            if (MissionManager.IsRunning || GameManager.IsHeadless || prewarmKind >= Kinds.Length) return;
            string kind = Kinds[prewarmKind][1];
            if (models.ContainsKey(kind)) { prewarmKind++; return; }
            if (!Unpacking(kind).IsCompleted) return;
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null || !shader.isSupported) return;
            if (TryModel(kind, out _, out _, out _)) prewarmedModels++;
            prewarmKind++;
        }

        private void Dress(Unit unit, string kind)
        {
            if (!TryModel(kind, out Mesh mesh, out Material[] materials, out bool decoding) && decoding) return;
            var entry = new Dressed();
            dressed[unit] = entry;
            if (mesh == null) return;

            float ground = float.MaxValue;
            foreach (Renderer r in unit.GetComponentsInChildren<Renderer>(true))
            {
                if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
                if (r.enabled && r.gameObject.activeInHierarchy) ground = Mathf.Min(ground, r.bounds.min.y);
                if (r.forceRenderingOff) continue;
                r.forceRenderingOff = true;
                entry.Hidden.Add(r);
            }

            var model = new GameObject("OpsCompound_" + kind);
            model.transform.SetParent(unit.transform, false);

            if (ground < float.MaxValue) model.transform.localPosition = new Vector3(0f, ground - unit.transform.position.y, 0f);
            model.AddComponent<MeshFilter>().sharedMesh = mesh;
            model.AddComponent<MeshRenderer>().sharedMaterials = materials;
            entry.Model = model;
        }

        private static void Undress(Dressed entry)
        {
            if (entry.Model != null) Destroy(entry.Model);
            foreach (Renderer r in entry.Hidden) if (r != null) r.forceRenderingOff = false;
            entry.Hidden.Clear();
        }

        private static OpsCompoundVisuals live;
        private void Awake()
        {
            live = this;

            if (!Application.isBatchMode)
                foreach (string[] kind in Kinds) Unpacking(kind[1]);
        }

        public static Dictionary<string, object> Probe(Dictionary<string, object> args)
        {
            var rows = new List<object>();
            Unit framed = null;
            int want = args != null && args.TryGetValue("frame", out object f) ? Convert.ToInt32(f) : -1;
            if (live != null)
                foreach (var pair in live.dressed)
                {
                    if (pair.Key == null) continue;
                    if (rows.Count == want) framed = pair.Key;
                    DynamicMap map = SceneSingleton<DynamicMap>.i;
                    UnitMapIcon icon = null;
                    bool hasIcon = map != null && DynamicMap.TryGetMapIcon(pair.Key, out icon) && icon != null;
                    rows.Add(new Dictionary<string, object>
                    {
                        ["name"] = pair.Key.NetworkUniqueName,
                        ["model"] = pair.Value.Model != null ? pair.Value.Model.name : null,
                        ["hidden"] = pair.Value.Hidden.Count,
                        ["own"] = map != null && map.HQ == pair.Key.NetworkHQ,
                        ["icon"] = hasIcon,
                        ["iconShown"] = hasIcon && icon.gameObject.activeInHierarchy && icon.iconImage != null && icon.iconImage.enabled,
                        ["iconSize"] = pair.Key.definition != null ? pair.Key.definition.mapIconSize : -1f,
                    });
                }

            int controlIcons = 0, controlShown = 0;
            DynamicMap dm = SceneSingleton<DynamicMap>.i;
            if (dm != null && args != null && args.ContainsKey("openMap")) dm.Maximize();
            if (dm != null)
                foreach (MapIcon m in dm.mapIcons)
                {
                    if (!(m is UnitMapIcon u) || !(u.unit is GroundVehicle) || u.unit.NetworkHQ != dm.HQ || live != null && live.dressed.ContainsKey(u.unit)) continue;
                    controlIcons++;
                    if (u.gameObject.activeInHierarchy && u.iconImage != null && u.iconImage.enabled) controlShown++;
                }
            if (framed != null)
            {
                Vector3 center = framed.transform.position + Vector3.up * 2f;
                Vector3 eye = center + Quaternion.AngleAxis(140f, Vector3.up) * framed.transform.forward * 26f + Vector3.up * 16f;
                CameraStateManager camera = SceneSingleton<CameraStateManager>.i;
                camera.SetCameraPosition(eye.ToGlobalPosition(), Quaternion.LookRotation(center - eye));
                camera.cameraVelocity = Vector3.zero;
                camera.allowInputs = false;
                camera.SetDesiredFoV(50f, 50f);
                SceneSingleton<DynamicMap>.i?.Minimize();
            }
            return new Dictionary<string, object> { ["ok"] = true, ["count"] = rows.Count, ["dressed"] = rows,
                ["controlIcons"] = controlIcons, ["controlShown"] = controlShown,
                ["cachedModels"] = models.Count, ["prewarmedModels"] = prewarmedModels,
                ["missionBuiltModels"] = missionBuiltModels };
        }

        private sealed class Unpacked
        {
            public readonly List<Vector3> Positions = new List<Vector3>();
            public readonly List<Vector3> Normals = new List<Vector3>();
            public readonly List<Vector2> Uvs = new List<Vector2>();
            public List<int>[] Indices;
            public string[] Names;
            public string[] BaseMaps, NormalMaps, MaskMaps;
            public Color[] Linear;
            public float[] Smoothness, Metallic;
        }

        private static readonly Dictionary<string, Task<Unpacked>> unpacking = new Dictionary<string, Task<Unpacked>>();

        private static Task<Unpacked> Unpacking(string kind)
        {
            if (!unpacking.TryGetValue(kind, out Task<Unpacked> task))
                unpacking[kind] = task = Task.Run(() =>
                {
                    byte[] packed = EmbeddedResources.ReadAll(typeof(OpsCompoundVisuals).Assembly, "BoscaliSummer.Support.Compounds." + kind + ".opsc", 4 << 20);
                    return packed != null ? Unpack(packed) : null;
                });
            return task;
        }

        private static bool TryModel(string kind, out Mesh mesh, out Material[] materials, out bool decoding)
        {
            decoding = false;
            if (models.TryGetValue(kind, out var cached)) { mesh = cached.Key; materials = cached.Value; return mesh != null; }
            mesh = null;
            materials = null;
            Task<Unpacked> task = Unpacking(kind);
            if (!task.IsCompleted) { decoding = true; return false; }
            try
            {
                Unpacked data = task.Result;
                if (data != null)
                {
                    Build(data, kind, out mesh, out materials);
                    if (MissionManager.IsRunning) missionBuiltModels++;
                }
            }
            catch (Exception e)
            {
                Plugin.Logger?.LogWarning("[Support.Compounds] " + kind + " model unreadable: " + (e.InnerException ?? e).Message);
                mesh = null;
            }
            models[kind] = new KeyValuePair<Mesh, Material[]>(mesh, materials);
            return mesh != null;
        }

        private static Unpacked Unpack(byte[] packed)
        {
            using (var gz = new GZipStream(new MemoryStream(packed), CompressionMode.Decompress))
            using (var read = new BinaryReader(gz))
            {
                if (new string(read.ReadChars(4)) != "OPSC") throw new InvalidDataException("not an OPSC blob");
                int version = read.ReadInt32();
                if (version != 1 && version != 2) throw new InvalidDataException("unsupported OPSC version");
                int subs = read.ReadInt32();
                if (subs < 1 || subs > 32) throw new InvalidDataException("bad submesh count");
                var data = new Unpacked
                {
                    Indices = new List<int>[subs], Names = new string[subs], Linear = new Color[subs],
                    Smoothness = new float[subs], Metallic = new float[subs],
                    BaseMaps = new string[subs], NormalMaps = new string[subs], MaskMaps = new string[subs],
                };
                for (int s = 0; s < subs; s++)
                {
                    data.Names[s] = ReadName(read);
                    data.Linear[s] = new Color(read.ReadSingle(), read.ReadSingle(), read.ReadSingle());
                    data.Smoothness[s] = read.ReadSingle();
                    data.Metallic[s] = read.ReadSingle();
                    if (version == 2)
                    {
                        data.BaseMaps[s] = ReadName(read);
                        data.NormalMaps[s] = ReadName(read);
                        data.MaskMaps[s] = ReadName(read);
                    }
                    int vertices = read.ReadInt32(), count = read.ReadInt32();
                    if (vertices < 0 || count < 0 || data.Positions.Count + vertices > 1 << 20 || count > 3 << 20) throw new InvalidDataException("bad sizes");
                    int baseVertex = data.Positions.Count;
                    for (int v = 0; v < vertices; v++)
                    {
                        data.Positions.Add(new Vector3(read.ReadSingle(), read.ReadSingle(), read.ReadSingle()));
                        data.Normals.Add(new Vector3(read.ReadSingle(), read.ReadSingle(), read.ReadSingle()));
                        if (version == 2) data.Uvs.Add(new Vector2(read.ReadSingle(), read.ReadSingle()));
                    }
                    var list = new List<int>(count);
                    for (int t = 0; t < count; t++)
                    {
                        int index = read.ReadInt32();
                        if (index < 0 || index >= vertices) throw new InvalidDataException("bad vertex index");
                        list.Add(baseVertex + index);
                    }
                    data.Indices[s] = list;
                }
                return data;
            }
        }

        private static string ReadName(BinaryReader read)
        {
            int length = read.ReadInt32();
            if (length < 0 || length > 128) throw new InvalidDataException("bad name");
            byte[] bytes = read.ReadBytes(length);
            if (bytes.Length != length) throw new EndOfStreamException();
            return System.Text.Encoding.UTF8.GetString(bytes);
        }

        private static void Build(Unpacked data, string kind, out Mesh mesh, out Material[] materials)
        {
            int subs = data.Indices.Length;
            materials = new Material[subs];
            for (int s = 0; s < subs; s++) materials[s] = Palette(data.Names[s], data.Linear[s], data.Smoothness[s], data.Metallic[s], data.BaseMaps[s], data.NormalMaps[s], data.MaskMaps[s]);
            mesh = new Mesh { name = "OpsCompound_" + kind, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(data.Positions);
            mesh.SetNormals(data.Normals);
            if (data.Uvs.Count != 0) mesh.SetUVs(0, data.Uvs);
            mesh.subMeshCount = subs;
            for (int s = 0; s < subs; s++) mesh.SetTriangles(data.Indices[s], s, false);
            if (data.Uvs.Count != 0) mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
        }

        private static readonly Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>();

        private static Texture2D Texture(string name, bool linear, bool normal = false)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (textures.TryGetValue(name, out Texture2D known)) return known;
            byte[] bytes = EmbeddedResources.ReadAll(typeof(OpsCompoundVisuals).Assembly, "BoscaliSummer.Support.Compounds.Textures." + name, 4 << 20);
            if (bytes == null) throw new InvalidDataException("missing compound texture " + name);
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear) { name = name, wrapMode = TextureWrapMode.Repeat, anisoLevel = 4 };
            if (!texture.LoadImage(bytes, false)) { Destroy(texture); throw new InvalidDataException("bad compound texture " + name); }
            ModAssets.CompressGpu(texture, normal);
            textures[name] = texture;
            return texture;
        }

        private static Material Palette(string name, Color linear, float smoothness, float metallic, string baseMap, string normalMap, string maskMap)
        {
            if (palette.TryGetValue(name, out Material known)) return known;
            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var material = new Material(shader) { name = name };
            Color color = linear.gamma;
            material.color = color;
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", smoothness);
            if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", smoothness);
            if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", metallic);
            Texture2D albedo = Texture(baseMap, false), normal = Texture(normalMap, true, true), mask = Texture(maskMap, true);
            if (albedo != null)
            {
                material.mainTexture = albedo;
                if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", albedo);
            }
            if (normal != null)
            {
                material.SetTexture("_BumpMap", normal);
                material.EnableKeyword("_NORMALMAP");
            }
            if (mask != null)
            {
                material.SetTexture("_MetallicGlossMap", mask);
                material.EnableKeyword("_METALLICSPECGLOSSMAP");
                material.EnableKeyword("_METALLICGLOSSMAP");
                material.SetFloat("_Smoothness", 1f);
                if (material.HasProperty("_GlossMapScale")) material.SetFloat("_GlossMapScale", 1f);
                material.SetTexture("_OcclusionMap", mask);
                material.EnableKeyword("_OCCLUSIONMAP");
            }
            palette[name] = material;
            return material;
        }
    }
}
