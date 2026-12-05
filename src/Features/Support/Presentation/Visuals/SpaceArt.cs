using System.Collections.Generic;
using System;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Visuals;

/// <summary>Loads, caches, and instantiates baked 3D launchpad, satellite, rocket, ASAT, and rod prefabs from space-models.bundle.</summary>
internal static class SpaceModelArt
{
    private const string BundleName = "BoscaliSummer.Support.space-models.bundle";
    private const int MaxBundleBytes = 32 << 20;

    private static readonly string[] AssetNames =
    {
        "Pad_Tier1", "Pad_Tier2", "Pad_Tier3",
        "Sat_Optical", "Sat_Radar", "Sat_Kinetic",
        "Asat_Ground", "Slv_Orbital", "Asat_Air",
        "Rod_Penetrator", "Rod_CraterSpike"
    };

    private static readonly Dictionary<string, GameObject> prefabs = new(StringComparer.Ordinal);
    private static bool loaded;
    private static bool bundleLogged;

    internal static string SatPrefab(BirdKind kind) => kind switch
    {
        BirdKind.Optical => "Sat_Optical",
        BirdKind.Radar => "Sat_Radar",
        _ => "Sat_Kinetic"
    };

    internal static string PadPrefab(int tier) => Mathf.Clamp(tier, 1, SpaceProgression.MaxPadTier) switch
    {
        1 => "Pad_Tier1",
        2 => "Pad_Tier2",
        _ => "Pad_Tier3"
    };

    internal static GameObject Prefab(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        if (prefabs.TryGetValue(name, out GameObject cached)) return cached;
        if (!loaded)
        {
            loaded = true;
            AssetBundle bundle = AssetStore.Bundle(BundleName, MaxBundleBytes);
            if (bundle != null)
            {
                foreach (string assetName in AssetNames)
                {
                    GameObject loadedGo = bundle.LoadAsset<GameObject>(assetName);
                    if (loadedGo != null)
                    {
                        AssetStore.UseGameShaders(loadedGo);
                        ApplyEmissiveMaterials(loadedGo);
                        prefabs[assetName] = loadedGo;
                    }
                }
                if (!bundleLogged)
                {
                    bundleLogged = true;
                    Debug.Log("[SpaceModelArt] Loaded " + prefabs.Count + " prefabs from " + BundleName);
                }
            }
        }
        prefabs.TryGetValue(name, out GameObject found);
        return found;
    }

    internal static GameObject Spawn(string prefabName, Transform parent, string instanceName = null, bool stripColliders = true)
    {
        GameObject src = Prefab(prefabName);
        if (src == null) return null;
        GameObject go = parent != null
            ? UnityEngine.Object.Instantiate(src, parent, false)
            : UnityEngine.Object.Instantiate(src);
        go.name = string.IsNullOrEmpty(instanceName) ? prefabName : instanceName;
        if (stripColliders)
            foreach (Collider col in go.GetComponentsInChildren<Collider>(true))
                UnityEngine.Object.Destroy(col);
        AssetStore.UseGameShaders(go);
        ApplyEmissiveMaterials(go);
        return go;
    }

    private static void ApplyEmissiveMaterials(GameObject root)
    {
        if (root == null) return;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null) continue;
            Material[] mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                Material m = mats[i];
                if (m == null || !m.name.StartsWith("Space_PlasmaCore", StringComparison.Ordinal)) continue;
                m.EnableKeyword("_EMISSION");
                if (m.HasProperty(ShaderIds.EmissionColor)) m.SetColor(ShaderIds.EmissionColor, new Color(2.8f, 1.35f, 0.38f, 1f));
            }
        }
    }
}

internal static class SatelliteModels
{
    internal const int Foil = 0, Cells = 1, Frame = 2, Dark = 3;

    internal static Mesh Body(BirdKind kind)
    {
        var k = new Kit();
        switch (kind)
        {
            case BirdKind.Optical:
                k.Box(Foil, new Vector3(0f, 2.2f, 0f), new Vector3(2.8f, 2.4f, 2.8f));
                k.Tube(Frame, new Vector3(0f, 1f, 0f), new Vector3(0f, -5.5f, 0f), 1.45f, 20);
                k.Tube(Dark, new Vector3(0f, -5.5f, 0f), new Vector3(0f, -5.56f, 0f), 1.38f, 20);
                k.Tube(Frame, new Vector3(0f, -5.5f, 0f), new Vector3(0f, -7.2f, 0.4f), 1.6f, 20, false);
                k.Box(Frame, new Vector3(0f, 3.6f, 0f), new Vector3(1.6f, 0.4f, 1.6f));
                Dish(k, new Vector3(0.9f, 3.4f, 1.6f), new Vector3(0.5f, 0.3f, 1f), 1.1f);
                break;
            case BirdKind.Radar:
                k.Box(Foil, new Vector3(0f, 1.2f, 0f), new Vector3(3f, 2.6f, 3.4f));
                k.Box(Frame, new Vector3(0f, -0.3f, 0f), new Vector3(0.5f, 0.6f, 0.5f));
                Quaternion tilt = Quaternion.AngleAxis(25f, Vector3.forward);
                k.Box(Dark, new Vector3(0.4f, -0.8f, 0f), new Vector3(2.6f, 0.22f, 15f), tilt);
                for (int i = -3; i <= 3; i++)
                    k.Box(Frame, new Vector3(0.4f, -0.66f, i * 2.1f), new Vector3(2.7f, 0.08f, 0.12f), tilt);
                k.Box(Frame, new Vector3(0f, 2.65f, 0f), new Vector3(2.2f, 0.3f, 2.6f));
                Dish(k, new Vector3(-0.8f, 2.9f, -1.4f), new Vector3(-0.3f, 1f, -0.4f), 0.8f);
                break;
            default:
                k.Tube(Foil, new Vector3(0f, 3.2f, 0f), new Vector3(0f, -0.6f, 0f), 1.7f, 6);
                k.Tube(Frame, new Vector3(0f, -0.6f, 0f), new Vector3(0f, -1.0f, 0f), 1.5f, 6);
                for (int i = 0; i < 7; i++)
                {
                    float a = i * Mathf.PI / 3f;
                    var p = i == 6 ? Vector3.zero : new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 0.82f;
                    k.Tube(Dark, p + new Vector3(0f, -1f, 0f), p + new Vector3(0f, -6.4f, 0f), 0.34f, 8);
                    k.Cone(Dark, p + new Vector3(0f, -6.4f, 0f), p + new Vector3(0f, -7.4f, 0f), 0.34f, 8);
                }
                k.Tube(Frame, new Vector3(0f, -3.6f, 0f), new Vector3(0f, -3.9f, 0f), 1.4f, 12);
                k.Cone(Dark, new Vector3(0f, 3.2f, 0f), new Vector3(0f, 4.6f, 0f), 0.75f, 12);
                break;
        }
        return k.Build("BoscaliBird:" + kind);
    }

    internal static Mesh Wings(BirdKind kind)
    {
        var k = new Kit();
        int panels = kind == BirdKind.Radar ? 4 : kind == BirdKind.Optical ? 3 : 2;
        float root = kind == BirdKind.Kinetic ? 1.75f : 1.5f, width = kind == BirdKind.Radar ? 2.6f : 2.2f, length = 2.5f, gap = 0.12f;
        for (int side = -1; side <= 1; side += 2)
        {
            k.Box(Frame, new Vector3(side * (root + 0.6f), 0f, 0f), new Vector3(1.2f, 0.09f, 0.09f));
            for (int i = 0; i < panels; i++)
            {
                float x = side * (root + 1.2f + gap + i * (length + gap) + length * 0.5f);
                k.Panel(new Vector3(x, 0f, 0f), new Vector2(length, width), 0.05f);
            }
        }
        return k.Build("BoscaliWings:" + kind);
    }

    internal static Material[] Materials()
    {
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
        if (unlit == null) unlit = Shader.Find("Unlit/Color");
        return new[]
        {
            Make(lit, unlit, "BoscaliSatFoil", new Color(1f, 0.76f, 0.34f), 0.55f, 0.55f, FoilTexture()),
            Make(lit, unlit, "BoscaliSatCells", new Color(0.6f, 0.68f, 0.95f), 0.25f, 0.78f, CellTexture()),
            Make(lit, unlit, "BoscaliSatFrame", new Color(0.86f, 0.87f, 0.88f), 0.05f, 0.42f, null),
            Make(lit, unlit, "BoscaliSatDark", new Color(0.13f, 0.135f, 0.15f), 0.4f, 0.6f, null),
        };
    }

    private static Material Make(Shader lit, Shader unlit, string name, Color colour, float metallic, float smoothness, Texture2D map)
    {
        var m = new Material(lit != null ? lit : unlit) { name = name };
        m.SetColor(ShaderIds.BaseColor, colour);
        if (m.HasProperty(ShaderIds.Color)) m.SetColor(ShaderIds.Color, colour);
        if (m.HasProperty(ShaderIds.Metallic)) m.SetFloat(ShaderIds.Metallic, metallic);
        if (m.HasProperty(ShaderIds.Smoothness)) m.SetFloat(ShaderIds.Smoothness, smoothness);
        if (map != null && m.HasProperty(ShaderIds.BaseMap)) m.SetTexture(ShaderIds.BaseMap, map);
        return m;
    }

    private static void Dish(Kit k, Vector3 at, Vector3 facing, float radius)
    {
        Vector3 n = facing.normalized;
        k.Cone(Frame, at + n * 0.35f, at, radius, 16);
        k.Tube(Frame, at, at - n * 0.5f, 0.08f, 6);
        k.Tube(Dark, at + n * 0.35f, at + n * 0.75f, 0.06f, 6);
    }

    private static Texture2D CellTexture()
    {
        const int res = 128, cell = 32;
        var t = new Texture2D(res, res, TextureFormat.RGBA32, true) { name = "BoscaliSatCellsTex", wrapMode = TextureWrapMode.Repeat };
        var px = new Color[res * res];
        for (int y = 0; y < res; y++)
            for (int x = 0; x < res; x++)
            {
                int cx = x % cell, cy = y % cell;
                bool gap = cx < 2 || cy < 2;
                bool bar = cy == cell / 2 || cy == cell / 2 + 1;
                float shade = 0.85f + 0.15f * Mathf.PerlinNoise(x / 9f + (x / cell) * 3.1f, y / 9f);
                px[y * res + x] = gap ? new Color(0.62f, 0.64f, 0.68f) : bar ? new Color(0.26f, 0.3f, 0.42f) : new Color(0.07f * shade, 0.11f * shade, 0.27f * shade);
            }
        t.SetPixels(px);
        t.Apply(true, true);
        return t;
    }

    private static Texture2D FoilTexture()
    {
        const int res = 128;
        var t = new Texture2D(res, res, TextureFormat.RGBA32, true) { name = "BoscaliSatFoilTex", wrapMode = TextureWrapMode.Repeat };
        var px = new Color[res * res];
        for (int y = 0; y < res; y++)
            for (int x = 0; x < res; x++)
            {
                float u = x / (float)res * 6f, v = y / (float)res * 6f;
                float fold = Mathf.PerlinNoise(u, v) * 0.6f + Mathf.PerlinNoise(u * 2.7f + 5f, v * 2.7f) * 0.4f;
                float crease = 1f - Mathf.Abs(Mathf.PerlinNoise(u * 1.9f + 11f, v * 1.9f + 3f) * 2f - 1f);
                float b = 0.62f + 0.38f * fold + 0.25f * Mathf.Pow(crease, 8f);
                px[y * res + x] = new Color(b, b, b, 1f);
            }
        t.SetPixels(px);
        t.Apply(true, true);
        return t;
    }

    internal sealed class Kit
    {
        private readonly List<Vector3> verts = new List<Vector3>();
        private readonly List<Vector3> normals = new List<Vector3>();
        private readonly List<Vector2> uvs = new List<Vector2>();
        private readonly List<int>[] tris = { new List<int>(), new List<int>(), new List<int>(), new List<int>() };

        public void Quad(int sub, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward, float uvPerMetre = 0.6f)
        {
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), outward) < 0f) { (b, d) = (d, b); }
            Vector3 u = (b - a).normalized, w = (d - a).normalized, n = outward.normalized;
            int i = verts.Count;
            foreach (Vector3 p in new[] { a, b, c, d })
            {
                verts.Add(p); normals.Add(n);
                uvs.Add(new Vector2(Vector3.Dot(p - a, u), Vector3.Dot(p - a, w)) * uvPerMetre);
            }
            tris[sub].AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
        }

        public void Tri(int sub, Vector3 a, Vector3 b, Vector3 c, Vector3 outward)
        {
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), outward) < 0f) { (b, c) = (c, b); }
            int i = verts.Count;
            Vector3 n = outward.normalized;
            foreach (Vector3 p in new[] { a, b, c }) { verts.Add(p); normals.Add(n); uvs.Add(new Vector2(p.x + p.z, p.y) * 0.6f); }
            tris[sub].AddRange(new[] { i, i + 1, i + 2 });
        }

        public void Box(int sub, Vector3 centre, Vector3 size) => Box(sub, centre, size, Quaternion.identity);

        public void Box(int sub, Vector3 centre, Vector3 size, Quaternion rotation)
        {
            Vector3 h = size * 0.5f;
            Vector3 P(float x, float y, float z) => centre + rotation * new Vector3(x * h.x, y * h.y, z * h.z);
            Vector3 R(Vector3 v) => rotation * v;
            Quad(sub, P(-1, 1, -1), P(1, 1, -1), P(1, 1, 1), P(-1, 1, 1), R(Vector3.up));
            Quad(sub, P(-1, -1, -1), P(1, -1, -1), P(1, -1, 1), P(-1, -1, 1), R(Vector3.down));
            Quad(sub, P(1, -1, -1), P(1, 1, -1), P(1, 1, 1), P(1, -1, 1), R(Vector3.right));
            Quad(sub, P(-1, -1, -1), P(-1, 1, -1), P(-1, 1, 1), P(-1, -1, 1), R(Vector3.left));
            Quad(sub, P(-1, -1, 1), P(1, -1, 1), P(1, 1, 1), P(-1, 1, 1), R(Vector3.forward));
            Quad(sub, P(-1, -1, -1), P(1, -1, -1), P(1, 1, -1), P(-1, 1, -1), R(Vector3.back));
        }

        public void Panel(Vector3 centre, Vector2 size, float thick)
        {
            float hx = size.x * 0.5f, hz = size.y * 0.5f, hy = thick * 0.5f;
            Vector3 P(float x, float y, float z) => centre + new Vector3(x * hx, y * hy, z * hz);
            Quad(Cells, P(-1, 1, -1), P(1, 1, -1), P(1, 1, 1), P(-1, 1, 1), Vector3.up, 1f / 1.6f);
            Quad(Frame, P(-1, -1, -1), P(1, -1, -1), P(1, -1, 1), P(-1, -1, 1), Vector3.down);
            Quad(Frame, P(1, -1, -1), P(1, 1, -1), P(1, 1, 1), P(1, -1, 1), Vector3.right);
            Quad(Frame, P(-1, -1, -1), P(-1, 1, -1), P(-1, 1, 1), P(-1, -1, 1), Vector3.left);
            Quad(Frame, P(-1, -1, 1), P(1, -1, 1), P(1, 1, 1), P(-1, 1, 1), Vector3.forward);
            Quad(Frame, P(-1, -1, -1), P(1, -1, -1), P(1, 1, -1), P(-1, 1, -1), Vector3.back);
        }

        public void Tube(int sub, Vector3 a, Vector3 b, float radius, int sides, bool caps = true)
        {
            Vector3 axis = (b - a).normalized;
            Vector3 side = Vector3.Cross(axis, Mathf.Abs(axis.y) > 0.9f ? Vector3.forward : Vector3.up).normalized;
            Vector3 up = Vector3.Cross(side, axis);
            for (int i = 0; i < sides; i++)
            {
                float a0 = i * 2f * Mathf.PI / sides, a1 = (i + 1) * 2f * Mathf.PI / sides;
                Vector3 r0 = (side * Mathf.Cos(a0) + up * Mathf.Sin(a0)) * radius, r1 = (side * Mathf.Cos(a1) + up * Mathf.Sin(a1)) * radius;
                Quad(sub, a + r0, a + r1, b + r1, b + r0, (r0 + r1).normalized);
                if (!caps) continue;
                Tri(sub, a, a + r0, a + r1, -axis);
                Tri(sub, b, b + r0, b + r1, axis);
            }
        }

        public void Cone(int sub, Vector3 baseCentre, Vector3 tip, float radius, int sides)
        {
            Vector3 axis = (tip - baseCentre).normalized;
            Vector3 side = Vector3.Cross(axis, Mathf.Abs(axis.y) > 0.9f ? Vector3.forward : Vector3.up).normalized;
            Vector3 up = Vector3.Cross(side, axis);
            for (int i = 0; i < sides; i++)
            {
                float a0 = i * 2f * Mathf.PI / sides, a1 = (i + 1) * 2f * Mathf.PI / sides;
                Vector3 r0 = (side * Mathf.Cos(a0) + up * Mathf.Sin(a0)) * radius, r1 = (side * Mathf.Cos(a1) + up * Mathf.Sin(a1)) * radius;
                Vector3 outward = Vector3.Cross(r1 - r0, tip - (baseCentre + r0));
                if (Vector3.Dot(outward, r0 + r1) < 0f) outward = -outward;
                Tri(sub, baseCentre + r0, baseCentre + r1, tip, outward);
                Tri(sub, baseCentre, baseCentre + r0, baseCentre + r1, -axis);
            }
        }

        public Mesh Build(string name)
        {
            var mesh = new Mesh { name = name };
            mesh.SetVertices(verts);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = tris.Length;
            for (int i = 0; i < tris.Length; i++) mesh.SetTriangles(tris[i], i);
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}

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
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null || !shader.isSupported) return;
        if (TryModel(kind, out _, out _)) prewarmedModels++;
        prewarmKind++;
    }

    private void Dress(Unit unit, string kind)
    {
        TryModel(kind, out Mesh mesh, out Material[] materials);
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
    private void Awake() => live = this;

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
            if (SceneSingleton<DynamicMap>.i != null) SceneSingleton<DynamicMap>.i.Minimize();
        }
        return new Dictionary<string, object> { ["ok"] = true, ["count"] = rows.Count, ["dressed"] = rows,
            ["controlIcons"] = controlIcons, ["controlShown"] = controlShown,
            ["cachedModels"] = models.Count, ["prewarmedModels"] = prewarmedModels,
            ["missionBuiltModels"] = missionBuiltModels };
    }

    private static bool TryModel(string kind, out Mesh mesh, out Material[] materials)
    {
        if (models.TryGetValue(kind, out var cached)) { mesh = cached.Key; materials = cached.Value; return mesh != null; }
        mesh = null;
        materials = null;
        AssetBundle bundle = AssetStore.Bundle("BoscaliSummer.Support.ops-compounds.bundle", 32 << 20);
        GameObject prefab = bundle == null ? null : bundle.LoadAsset<GameObject>("OpsCompound_" + kind);
        if (prefab != null)
        {
            AssetStore.UseGameShaders(prefab);
            mesh = prefab.GetComponent<MeshFilter>().sharedMesh;
            materials = prefab.GetComponent<MeshRenderer>().sharedMaterials;
            if (MissionManager.IsRunning) missionBuiltModels++;
        }
        else Plugin.Logger?.LogWarning("[Support.Compounds] " + kind + " model missing");
        models[kind] = new KeyValuePair<Mesh, Material[]>(mesh, materials);
        return mesh != null;
    }
}
