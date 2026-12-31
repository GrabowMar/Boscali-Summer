using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fx;

namespace BoscaliSummer.Core.Effects.Immersion;

/// <summary>
/// Draws many small lamps as one cheap particle cloud for airfields and towns, and works out how dark the sky is, so that
/// their shared brightness fades in at dusk.
/// </summary>
internal static class LightPoints
{
    private static Material glow;
    private static Texture2D dotTexture;
    private static ParticleSystem.Particle[] buffer = new ParticleSystem.Particle[64];

    internal static Material Glow
    {
        get
        {
            if (glow != null && dotTexture != null) return glow;
            Material additive = GlowFx.Glow;
            if (additive == null) return null;
            if (glow != null) { Object.Destroy(glow); glow = null; }
            if (dotTexture != null) { Object.Destroy(dotTexture); dotTexture = null; }
            glow = new Material(additive) { name = "BoscaliLightPoint", hideFlags = HideFlags.HideAndDontSave };
            if (glow.HasProperty(ShaderIds.Blend)) glow.SetFloat(ShaderIds.Blend, 2f);
            if (glow.HasProperty(ShaderIds.DstBlend)) glow.SetFloat(ShaderIds.DstBlend, (float)BlendMode.One);
            const int res = 64;
            dotTexture = new Texture2D(res, res, TextureFormat.RGBA32, false)
                { name = "BoscaliLightPointTex", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
            var px = new Color32[res * res];
            for (int y = 0; y < res; y++)
                for (int x = 0; x < res; x++)
                {
                    float u = (x + .5f) / res * 2f - 1f, v = (y + .5f) / res * 2f - 1f, r2 = u * u + v * v;
                    float r = Mathf.Sqrt(r2);
                    float edge = 1f - Mathf.SmoothStep(0.82f, 1f, r);
                    // Tack-sharp incandescent bulb center + smooth Mie atmospheric halo.
                    float core = Mathf.Exp(-r2 * 22f);
                    float halo = 0.34f * Mathf.Exp(-r * 3.4f);
                    float a = Mathf.Clamp01((core + halo) * edge);
                    px[y * res + x] = new Color32(255, 255, 255, (byte)(a * 255f + 0.5f));
                }
            dotTexture.SetPixels32(px);
            dotTexture.Apply(false, true);
            if (glow.HasProperty(ShaderIds.BaseMap)) glow.SetTexture(ShaderIds.BaseMap, dotTexture);
            if (glow.HasProperty(ShaderIds.MainTex)) glow.SetTexture(ShaderIds.MainTex, dotTexture);
            Night(0f);
            return glow;
        }
    }

    internal static void Night(float level, float imcHaze = 0f)
    {
        if (glow == null) return;
        byte haloTier = FxBus.Profile.LightHaloTier;
        float gain = haloTier == 0 ? 2.4f : haloTier == 1 ? 2.75f : haloTier == 2 ? 3.05f : 3.30f;
        float hazeLift = haloTier >= 1 ? 1f + 0.25f * Mathf.Clamp01(imcHaze) : 1f;
        float lum = gain * hazeLift * level;
        var c = new Color(lum, lum, lum, Mathf.Clamp01(level));
        if (glow.HasProperty(ShaderIds.BaseColor)) glow.SetColor(ShaderIds.BaseColor, c);
        if (glow.HasProperty(ShaderIds.Color)) glow.SetColor(ShaderIds.Color, c);
    }

    internal static float NightLevel()
    {
        Light sun = RenderSettings.sun;
        if (sun == null) return 0f;
        float elevation = Vector3.Dot(-sun.transform.forward, Vector3.up);
        return Mathf.InverseLerp(.1f, -.07f, elevation);
    }

    internal static float CloudDim(float cameraAlt, float cloudTop, float cover)
    {
        if (cover <= .5f || cameraAlt <= cloudTop + 150f) return 1f;
        float c = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.5f, .95f, cover));
        float h = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(150f, 900f, cameraAlt - cloudTop));
        return 1f - .82f * c * h;
    }

    internal static float ImcGlow(float cover, float rain01)
    {
        if (cover <= .65f && rain01 <= .2f) return 0f;
        float dark = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.65f, .95f, cover));
        float wet = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.15f, .65f, rain01));
        return Mathf.Clamp01(dark * .25f + wet * .45f) * .55f;
    }

    internal static ParticleSystem Build(Transform parent, string name, List<Vector3> points, List<Color32> colors,
        float size, float minScreen, float maxScreen)
    {
        Material mat = Glow;
        if (mat == null || points.Count == 0) return null;
        var go = new GameObject(name) { hideFlags = HideFlags.DontSave };
        go.transform.SetParent(parent, false);
        ParticleSystem ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.playOnAwake = false;
        main.loop = false;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.startSpeed = 0f;
        main.startLifetime = 1e6f;
        main.maxParticles = points.Count;
        var emission = ps.emission;
        emission.enabled = false;
        var shape = ps.shape;
        shape.enabled = false;
        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = mat;
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.minParticleSize = minScreen;
        renderer.maxParticleSize = maxScreen;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        ps.Play();
        for (int i = 0; i < points.Count; i++)
            ps.Emit(new ParticleSystem.EmitParams
            {
                position = points[i], startColor = colors[i], startSize = size, startLifetime = 1e6f,
                applyShapeToPosition = false,
            }, 1);

        ps.Simulate(.001f, false, false, true);
        ps.Pause();
        return ps;
    }

    internal static void Recolor(ParticleSystem ps, Color32[] colors)
    {
        if (ps == null) return;
        if (buffer.Length < colors.Length) buffer = new ParticleSystem.Particle[colors.Length];
        int n = ps.GetParticles(buffer);
        for (int i = 0; i < n && i < colors.Length; i++) buffer[i].startColor = colors[i];
        ps.SetParticles(buffer, n);
    }

    internal static void Release()
    {
        if (glow != null) Object.Destroy(glow);
        if (dotTexture != null) Object.Destroy(dotTexture);
        glow = null;
        dotTexture = null;
    }
}

/// <summary>Lights windows and street lamps on the map's buildings at night, block by block around the camera; a destroyed building goes dark.</summary>
internal sealed class CityLights
{
    private const float Cell = 3000f, Reach = 30000f, Drop = 36000f;
    private const int BuildsPerTick = 2, MaxPerChunk = 900, MaxLive = 24000;
    private static readonly Color32 Window = new Color32(255, 196, 120, 255), CoolWindow = new Color32(205, 220, 255, 255),
        Sodium = new Color32(255, 150, 55, 255);

    private sealed class Chunk
    {
        public Vector3 Center;
        public readonly List<MapBuilding> Buildings = new List<MapBuilding>();
        public GameObject Root;
        public ParticleSystemRenderer Renderer;
        public System.Action MarkDirty;
        public int Lights;
        public bool Dirty;
    }

    private readonly Dictionary<long, Chunk> chunks = new Dictionary<long, Chunk>();
    private readonly List<MapBuilding> buildingScratch = new List<MapBuilding>(128);
    private readonly HashSet<int> indexedIds = new HashSet<int>();
    private readonly HashSet<int> subscribedIds = new HashSet<int>();
    private readonly List<(MapBuilding Building, System.Action Handler)> subscriptions = new List<(MapBuilding, System.Action)>(256);
    private readonly HashSet<Transform> scannedRoots = new HashSet<Transform>();
    private readonly List<Vector3> buildPoints = new List<Vector3>(MaxPerChunk);
    private readonly List<Color32> buildColors = new List<Color32>(MaxPerChunk);
    private bool indexed, dayHidden;
    private int indexedScene = -1;
    private int subscribedScene = -1;
    private int live;

    internal int Lights => live;

    internal void Tick(Vector3 eye, bool enabled, float night)
    {
        if (!enabled || Datum.origin == null) { Reset(); return; }
        int activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle;
        if (subscribedScene != activeScene) { UnsubscribeAll(); subscribedScene = activeScene; }
        if (indexed && indexedScene != activeScene) Reset();
        bool isNight = night > .01f;
        if (!isNight)
        {
            if (!indexed || dayHidden) return;
            foreach (Chunk c in chunks.Values)
            {
                if (c.Renderer != null && c.Renderer.enabled) c.Renderer.enabled = false;
            }
            dayHidden = true;
            return;
        }
        dayHidden = false;
        if (!indexed) Index();
        ref readonly VisualProfile vp = ref FxBus.Profile;
        int maxLive = vp.CityLightCap > 0 ? Mathf.Min(vp.CityLightCap, MaxLive) : MaxLive;
        float reach = vp.CityLightReachM > 1000f ? vp.CityLightReachM : Reach;
        float drop = reach + 6000f;
        float reachSq = reach * reach;
        float dropSq = drop * drop;

        int budget = BuildsPerTick;
        foreach (Chunk c in chunks.Values)
        {
            float d = (c.Center - eye).sqrMagnitude;
            if (c.Root != null && (d > dropSq || c.Dirty || live > maxLive + MaxPerChunk)) Clear(c);
            if (c.Root != null) { if (c.Renderer != null && c.Renderer.enabled != night > .01f) c.Renderer.enabled = night > .01f; continue; }
            if (night <= .01f || d > reachSq || budget <= 0 || live >= maxLive) continue;
            budget--;
            Build(c);
        }
    }

    private void Index()
    {
        if (Datum.origin == null) return;
        indexed = true;
        indexedScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle;
        if (subscribedScene != indexedScene) { UnsubscribeAll(); subscribedScene = indexedScene; }
        indexedIds.Clear();
        scannedRoots.Clear();

        void ScanRoot(Transform root)
        {
            if (root == null || !scannedRoots.Add(root)) return;
            buildingScratch.Clear();
            root.GetComponentsInChildren(false, buildingScratch);
            for (int i = 0; i < buildingScratch.Count; i++)
            {
                MapBuilding b = buildingScratch[i];
                if (b == null) continue;
                int id = b.GetInstanceID();
                if (!indexedIds.Add(id)) continue;
                Vector3 p = b.transform.GlobalPosition().AsVector3();
                long key = ((long)Mathf.FloorToInt(p.x / Cell) << 32) ^ (uint)Mathf.FloorToInt(p.z / Cell);
                if (!chunks.TryGetValue(key, out Chunk c))
                {
                    c = new Chunk { Center = new Vector3((Mathf.Floor(p.x / Cell) + .5f) * Cell, p.y, (Mathf.Floor(p.z / Cell) + .5f) * Cell) };
                    c.MarkDirty = () => c.Dirty = true;
                    chunks[key] = c;
                }
                c.Buildings.Add(b);
                if (subscribedIds.Add(id))
                {
                    b.onBuildingDestroy += c.MarkDirty;
                    subscriptions.Add((b, c.MarkDirty));
                }
            }
        }

        Transform datumRoot = Datum.origin.root != null ? Datum.origin.root : Datum.origin;
        ScanRoot(Datum.origin);
        if (datumRoot != Datum.origin) ScanRoot(datumRoot);

        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        MapSettings loaded = level != null ? level.LoadedMapSettings : null;
        if (loaded != null)
        {
            if (!loaded.transform.IsChildOf(datumRoot)) ScanRoot(loaded.transform);
            if (loaded.transform.root != null && loaded.transform.root != loaded.transform && !loaded.transform.root.IsChildOf(datumRoot))
                ScanRoot(loaded.transform.root);
        }
        if (level != null)
        {
            if (!level.transform.IsChildOf(datumRoot)) ScanRoot(level.transform);
            if (level.transform.root != null && level.transform.root != level.transform && !level.transform.root.IsChildOf(datumRoot))
                ScanRoot(level.transform.root);
        }
        if (FactionRegistry.airbaseLookup != null)
        {
            foreach (Airbase airbase in FactionRegistry.airbaseLookup.Values)
            {
                if (airbase == null) continue;
                if (!airbase.transform.IsChildOf(datumRoot)) ScanRoot(airbase.transform);
            }
        }
        buildingScratch.Clear();
        indexedIds.Clear();
        scannedRoots.Clear();
    }

    private void Build(Chunk c)
    {
        c.Dirty = false;
        buildPoints.Clear();
        buildColors.Clear();
        foreach (MapBuilding b in c.Buildings)
        {
            if (b == null || !b.gameObject.activeInHierarchy || b.hitPoints <= 0f || buildPoints.Count >= MaxPerChunk) continue;
            Vector3 p = b.transform.GlobalPosition().AsVector3() - c.Center;
            uint h = Hash(p);
            float r = Mathf.Clamp(b.radius, 4f, 60f);
            int windows = 1 + (int)(h % 3u) + (r > 20f ? 2 : 0);
            float top = Mathf.Clamp(r * 1.1f, 5f, 45f);
            for (int i = 0; i < windows; i++)
            {
                uint k = h * 2654435761u + (uint)i * 40503u;
                float a = (k & 1023u) / 1023f * Mathf.PI * 2f, y = 2.5f + ((k >> 10) & 255u) / 255f * (top - 2.5f);
                buildPoints.Add(p + new Vector3(Mathf.Cos(a) * r * .55f, y, Mathf.Sin(a) * r * .55f));
                buildColors.Add(((k >> 18) & 7u) == 0u ? CoolWindow : Window);
            }
            if (h % 10u < 3u)
            {
                float a = (h >> 8 & 1023u) / 1023f * Mathf.PI * 2f;
                buildPoints.Add(p + new Vector3(Mathf.Cos(a) * (r + 5f), 7f, Mathf.Sin(a) * (r + 5f)));
                buildColors.Add(Sodium);
            }
        }
        c.Root = new GameObject("BoscaliCityLights") { hideFlags = HideFlags.DontSave };
        c.Root.transform.SetParent(Datum.origin, false);
        c.Root.transform.localPosition = c.Center;
        ParticleSystem lights = LightPoints.Build(c.Root.transform, "Lights", buildPoints, buildColors, 2f, .0016f, .005f);
        c.Renderer = lights != null ? lights.GetComponent<ParticleSystemRenderer>() : null;
        c.Lights = buildPoints.Count;
        live += c.Lights;
        buildPoints.Clear();
        buildColors.Clear();
    }

    private static uint Hash(Vector3 p)
    {
        unchecked
        {
            uint h = (uint)Mathf.RoundToInt(p.x * 3f) * 73856093u ^ (uint)Mathf.RoundToInt(p.z * 3f) * 19349663u;
            h ^= h >> 13;
            h *= 0x5bd1e995u;
            return h ^ (h >> 15);
        }
    }

    private void Clear(Chunk c)
    {
        if (c.Root != null) Object.Destroy(c.Root);
        c.Root = null;
        live -= c.Lights;
        c.Lights = 0;
    }

    internal void Reset()
    {
        UnsubscribeAll();
        foreach (Chunk c in chunks.Values) if (c.Root != null) Object.Destroy(c.Root);
        chunks.Clear();
        indexed = false;
        dayHidden = false;
        indexedScene = -1;
        live = 0;
    }

    private void UnsubscribeAll()
    {
        for (int i = 0; i < subscriptions.Count; i++)
        {
            (MapBuilding building, System.Action handler) = subscriptions[i];
            if (building != null) building.onBuildingDestroy -= handler;
        }
        subscriptions.Clear();
        subscribedIds.Clear();
    }
}
