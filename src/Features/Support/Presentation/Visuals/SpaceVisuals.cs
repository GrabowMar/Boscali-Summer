using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Visuals;

internal static class SpaceBundleCache
{
    private const int MaxBundleBytes = 32 << 20;
    private static readonly Dictionary<string, GameObject> prefabs = new Dictionary<string, GameObject>(StringComparer.Ordinal);
    private static bool loaded;

    internal static GameObject Spawn(string prefabName, Transform parent, string instanceName)
    {
        if (!loaded)
        {
            loaded = true;
            Load("BoscaliSummer.Support.space-models.bundle", "Pad_Tier1", "Sat_Optical", "Sat_Radar", "Asat_Ground");
            Load("BoscaliSummer.Support.ops-compounds.bundle", "OpsCompound_uplink");
        }
        if (string.IsNullOrEmpty(prefabName) || !prefabs.TryGetValue(prefabName, out GameObject src) || src == null) return null;
        GameObject go = parent != null ? UnityEngine.Object.Instantiate(src, parent, false) : UnityEngine.Object.Instantiate(src);
        go.name = string.IsNullOrEmpty(instanceName) ? prefabName : instanceName;
        foreach (Collider c in go.GetComponentsInChildren<Collider>(true)) if (c != null) UnityEngine.Object.Destroy(c);
        AssetStore.UseGameShaders(go);
        ApplyEmissive(go);
        return go;
    }

    private static void Load(string bundleName, params string[] names)
    {
        AssetBundle bundle = AssetStore.Bundle(bundleName, MaxBundleBytes);
        if (bundle == null) return;
        for (int i = 0; i < names.Length; i++)
        { GameObject go = bundle.LoadAsset<GameObject>(names[i]); if (go == null) continue; AssetStore.UseGameShaders(go); ApplyEmissive(go); prefabs[names[i]] = go; }
    }

    private static void ApplyEmissive(GameObject root)
    {
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null) continue;
            foreach (Material mat in r.sharedMaterials)
            {
                if (mat == null || !mat.name.StartsWith("Space_PlasmaCore", StringComparison.Ordinal)) continue;
                mat.EnableKeyword("_EMISSION");
                if (mat.HasProperty(ShaderIds.EmissionColor)) mat.SetColor(ShaderIds.EmissionColor, new Color(2.8f, 1.35f, 0.38f, 1f));
            }
        }
    }
}

/// <summary>Lightweight sky satellite visuals, ASAT kill flashes, and sweep pulses without secondary render cameras.</summary>
internal sealed class SpaceVisuals : MonoBehaviour
{
    private const float DisplayRange = 60000f, ApparentSize = 0.0042f, GlintSize = 0.0022f;
    private const float KillFlashSeconds = 6f, SweepPulseSeconds = 3.5f;

    internal static SpaceVisuals Active { get; private set; }

    private sealed class SkyOrbiter { public int SiteId; public byte Side; public Transform Root, Wings; public MeshRenderer Glint; public Vector3 Direction; }
    private sealed class KillFlash { public MeshRenderer Renderer; public Vector3 Dir; public float Born; }
    private sealed class SweepPulse { public MeshRenderer Renderer; public float WorldX, WorldY, WorldZ, MaxRadius, Born; public bool IsMti; }

    private readonly List<SkyOrbiter> orbiters = new List<SkyOrbiter>(4);
    private readonly List<KillFlash> flashes = new List<KillFlash>(4);
    private readonly List<SweepPulse> sweepPulses = new List<SweepPulse>(4);
    private readonly Dictionary<int, bool> lastSatAlive = new Dictionary<int, bool>(4);
    private readonly Dictionary<int, Vector3> lastSatDir = new Dictionary<int, Vector3>(4);
    private readonly HashSet<int> seenIds = new HashSet<int>();
    private Mesh glintMesh;
    private Material fallbackSatMaterial;
    private MaterialPropertyBlock propBlock;
    private float failedUntil;

    internal static SpaceVisuals Ensure(GameObject host)
    {
        if (host == null) return null;
        if (host.TryGetComponent(out SpaceVisuals existing)) { Active = existing; return existing; }
        Active = host.AddComponent<SpaceVisuals>();
        return Active;
    }

    internal static void ComputeOrbitalGroundPoint(byte side, float gameTime, out float wx, out float wz)
    {
        Vector2 span = TheaterFrame.Resolve();
        ComputeOrbitUv(side, gameTime, out float u, out float v, out _);
        wx = (u - 0.5f) * span.x; wz = (0.5f - v) * span.y;
    }

    private static void ComputeOrbitUv(byte side, float gameTime, out float u, out float v, out float altKm)
    {
        bool primary = side <= 1;
        altKm = primary ? 540f : 620f;
        float incRad = (primary ? 58f : 102f) * Mathf.Deg2Rad;
        float theta = (gameTime / (primary ? 140f : 165f)) * (Mathf.PI * 2f) + side * 1.45f;
        float along = Mathf.Sin(theta), cross = Mathf.Cos(theta * 0.5f) * 0.22f;
        float ux = Mathf.Cos(incRad), uy = Mathf.Sin(incRad);
        u = Mathf.Repeat(0.5f + along * ux * 0.42f - cross * uy + 0.08f * (side - 1), 1f);
        v = Mathf.Clamp(0.5f + along * uy * 0.36f + cross * ux, 0.08f, 0.92f);
    }

    private static Vector3 ComputeSkyDirection(byte side, float gameTime, GlobalPosition eye, Vector2 span)
    {
        ComputeOrbitUv(side, gameTime, out float u, out float v, out float altKm);
        Vector3 delta = new Vector3((u - 0.5f) * span.x - eye.x, 1000f * altKm - eye.y, (0.5f - v) * span.y - eye.z);
        return delta.sqrMagnitude > 1f ? delta.normalized : new Vector3(0.2f, 1f, 0.2f).normalized;
    }

    internal void TriggerKillFlash(byte enemySide)
    {
        if (Application.isBatchMode || GameManager.IsHeadless) return;
        Vector3 dir = new Vector3(0.25f, 0.92f, 0.28f).normalized;
        for (int i = 0; i < orbiters.Count; i++) if (orbiters[i].Side == enemySide) { dir = orbiters[i].Direction; break; }
        MeshRenderer r = CreateQuadRenderer("BoscaliSatKillFlash");
        if (r != null) flashes.Add(new KillFlash { Renderer = r, Dir = dir, Born = Time.unscaledTime });
    }

    internal void TriggerSweepPulse(float worldX, float worldZ, float radiusM, bool isMti)
    {
        if (Application.isBatchMode || GameManager.IsHeadless || Datum.origin == null) return;
        float y = Datum.LocalSeaY + 12f;
        if (PathfindingAgent.RaycastTerrain(new GlobalPosition(worldX, 0f, worldZ), out RaycastHit hit)) y = hit.point.y + 12f;
        MeshRenderer r = CreateQuadRenderer(isMti ? "BoscaliGmtiPulse" : "BoscaliReconPulse");
        if (r == null) return;
        r.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
        sweepPulses.Add(new SweepPulse { Renderer = r, WorldX = worldX, WorldY = y, WorldZ = worldZ, MaxRadius = Mathf.Clamp(radiusM * 0.28f, 600f, 3500f), Born = Time.unscaledTime, IsMti = isMti });
    }

    private void Awake() => Active = this;
    private void OnEnable() => RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
    private void OnDisable() => RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
    private void OnDestroy()
    {
        ResetForScene();
        if (fallbackSatMaterial != null) Destroy(fallbackSatMaterial);
        if (glintMesh != null) Destroy(glintMesh);
        fallbackSatMaterial = null; glintMesh = null;
        if (ReferenceEquals(Active, this)) Active = null;
    }
    internal void ResetForScene()
    {
        for (int i = 0; i < orbiters.Count; i++) if (orbiters[i].Root != null) Destroy(orbiters[i].Root.gameObject);
        for (int i = 0; i < flashes.Count; i++) if (flashes[i].Renderer != null) Destroy(flashes[i].Renderer.gameObject);
        for (int i = 0; i < sweepPulses.Count; i++) if (sweepPulses[i].Renderer != null) Destroy(sweepPulses[i].Renderer.gameObject);
        orbiters.Clear(); flashes.Clear(); sweepPulses.Clear(); lastSatAlive.Clear(); lastSatDir.Clear(); seenIds.Clear(); failedUntil = 0f;
    }

    private void OnBeginCameraRendering(ScriptableRenderContext context, Camera cam)
    {
        if (cam == null || cam != MainCamera()) return;
        Vector3 eye = cam.transform.position;
        for (int i = 0; i < orbiters.Count; i++)
            if (orbiters[i].Root != null && orbiters[i].Root.gameObject.activeSelf) orbiters[i].Root.position = eye + orbiters[i].Direction * DisplayRange;
        for (int i = 0; i < flashes.Count; i++)
            if (flashes[i].Renderer != null) flashes[i].Renderer.transform.position = eye + flashes[i].Dir * DisplayRange;
    }

    private void LateUpdate()
    {
        if (Application.isBatchMode || GameManager.IsHeadless || Time.unscaledTime < failedUntil) return;
        try { UpdateSky(); UpdateSweepPulses(); }
        catch (Exception ex) { failedUntil = Time.unscaledTime + 2f; ModLog.WarnOnce("SpaceVisuals.LateUpdate", ex); }
    }

    private void UpdateSky()
    {
        if (!WarState.Available || !MissionManager.IsRunning)
        {
            for (int i = 0; i < orbiters.Count; i++) if (orbiters[i].Root != null && orbiters[i].Root.gameObject.activeSelf) orbiters[i].Root.gameObject.SetActive(false);
            return;
        }
        Camera cam = MainCamera();
        if (cam == null) return;

        IReadOnlyList<WarOpsSiteView> sites = WarState.OpsSites;
        byte localSide = WarState.LocalSide;
        float gameTime = WarState.GameTime;
        Vector2 span = TheaterFrame.Resolve();
        GlobalPosition eye = cam.transform.position.ToGlobalPosition();
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        float dusk = Mathf.Clamp01((level != null ? 1f - Mathf.InverseLerp(0.02f, 0.4f, level.GetAmbientLight()) : 0f) * 1.6f);
        Vector3 toSun = level != null && level.sun != null ? -level.sun.transform.forward : Vector3.up;

        seenIds.Clear();
        for (int i = 0; i < sites.Count; i++)
        {
            WarOpsSiteView site = sites[i];
            if (site.Kind != WarOpsSiteKind.Satellite) continue;
            seenIds.Add(site.Id);
            bool wasAlive = lastSatAlive.TryGetValue(site.Id, out bool prev) && prev;
            lastSatAlive[site.Id] = site.Alive;

            if (!site.Alive)
            {
                if (wasAlive)
                {
                    Vector3 d = lastSatDir.TryGetValue(site.Id, out Vector3 prevDir) ? prevDir : new Vector3(0.2f, 0.95f, 0.2f).normalized;
                    MeshRenderer r = CreateQuadRenderer("BoscaliSatKillFlash");
                    if (r != null) flashes.Add(new KillFlash { Renderer = r, Dir = d, Born = Time.unscaledTime });
                }
                RemoveOrbiter(site.Id);
                continue;
            }

            bool hostile = localSide != 0 && site.Side != localSide;
            SkyOrbiter orbiter = GetOrBuildOrbiter(site.Id, site.Side, hostile);
            Vector3 dir = ComputeSkyDirection(site.Side, gameTime, eye, span);
            orbiter.Direction = dir;
            lastSatDir[site.Id] = dir;

            if (orbiter.Root != null)
            {
                orbiter.Root.gameObject.SetActive(true);
                orbiter.Root.position = cam.transform.position + dir * DisplayRange;
                if (orbiter.Wings != null)
                {
                    Vector3 sunLocal = orbiter.Wings.parent.InverseTransformDirection(toSun);
                    orbiter.Wings.localRotation = Quaternion.AngleAxis(Mathf.Atan2(sunLocal.z, sunLocal.y) * Mathf.Rad2Deg, Vector3.right);
                }
            }
            if (orbiter.Glint != null)
            {
                orbiter.Glint.transform.rotation = cam.transform.rotation;
                UpdateGlint(orbiter.Glint, site.Id, gameTime, dusk, hostile, !string.IsNullOrEmpty(site.ActiveActionLabel));
            }
        }

        for (int i = orbiters.Count - 1; i >= 0; i--)
        {
            if (seenIds.Contains(orbiters[i].SiteId)) continue;
            if (orbiters[i].Root != null) Destroy(orbiters[i].Root.gameObject);
            orbiters.RemoveAt(i);
        }
        UpdateKillFlashes(cam);
    }

    private void UpdateGlint(MeshRenderer glint, int slot, float now, float dusk, bool hostile, bool activeSweep)
    {
        bool show = hostile || activeSweep || dusk > 0.02f;
        glint.enabled = show;
        if (!show) return;
        float pulse = hostile ? 0.45f + 0.55f * Mathf.Pow(Mathf.Max(0f, Mathf.Sin(now * 2.1f + slot * 1.7f)), 4f)
            : 0.35f + 0.65f * Mathf.Pow(Mathf.Max(0f, Mathf.Sin(now * 1.1f + slot * 2.3f)), 6f);
        float span = hostile ? 2.6f + 2.8f * pulse : activeSweep ? 3.2f + 3.0f * pulse : 2.2f + 2.4f * pulse;
        glint.transform.localScale = Vector3.one * (DisplayRange * GlintSize * span);
        SetRendererColor(glint, hostile ? new Color(1f, 0.25f, 0.28f, (0.55f + 0.4f * dusk) * pulse)
            : activeSweep ? new Color(0.42f, 0.88f, 1f, 0.85f * pulse) : new Color(1f, 0.93f, 0.75f, Mathf.Max(0.25f, dusk) * pulse * 0.9f));
    }

    private void UpdateKillFlashes(Camera cam)
    {
        float now = Time.unscaledTime;
        for (int i = flashes.Count - 1; i >= 0; i--)
        {
            KillFlash f = flashes[i]; float age = now - f.Born;
            if (age >= KillFlashSeconds || f.Renderer == null) { if (f.Renderer != null) Destroy(f.Renderer.gameObject); flashes.RemoveAt(i); continue; }
            float u = age / KillFlashSeconds;
            Transform ft = f.Renderer.transform;
            ft.SetPositionAndRotation(cam.transform.position + f.Dir * DisplayRange, cam.transform.rotation);
            ft.localScale = Vector3.one * (DisplayRange * GlintSize * Mathf.Lerp(5f, 24f, u * (2f - u)));
            SetRendererColor(f.Renderer, Color.Lerp(new Color(1f, 0.96f, 0.85f, 1f), new Color(1f, 0.35f, 0.1f, 0f), u));
        }
    }

    private void UpdateSweepPulses()
    {
        float now = Time.unscaledTime;
        Vector3 originOffset = Datum.origin != null ? Datum.origin.position : Vector3.zero;
        for (int i = sweepPulses.Count - 1; i >= 0; i--)
        {
            SweepPulse p = sweepPulses[i]; float age = now - p.Born;
            if (age >= SweepPulseSeconds || p.Renderer == null) { if (p.Renderer != null) Destroy(p.Renderer.gameObject); sweepPulses.RemoveAt(i); continue; }
            float u = age / SweepPulseSeconds, size = Mathf.Lerp(60f, p.MaxRadius, 1f - (1f - u) * (1f - u));
            p.Renderer.transform.position = originOffset + new Vector3(p.WorldX, p.WorldY, p.WorldZ);
            p.Renderer.transform.localScale = new Vector3(size, size, 1f);
            SetRendererColor(p.Renderer, p.IsMti ? new Color(0.25f, 0.95f, 0.65f, 0.42f * (1f - u)) : new Color(0.35f, 0.78f, 1f, 0.42f * (1f - u)));
        }
    }

    private SkyOrbiter GetOrBuildOrbiter(int siteId, byte side, bool hostile)
    {
        for (int i = 0; i < orbiters.Count; i++) if (orbiters[i].SiteId == siteId) return orbiters[i];
        var root = new GameObject((hostile ? "BoscaliHostileSat_" : "BoscaliSat_") + side + "_" + siteId).transform;
        root.SetParent(transform, false);
        var model = new GameObject("Attitude").transform;
        model.SetParent(root, false);

        GameObject spawned = SpaceBundleCache.Spawn(hostile ? "Sat_Optical" : "Sat_Radar", model, "Payload");
        Transform wings = spawned != null ? spawned.transform.Find("Wings") : null;
        if (spawned == null)
        {
            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.transform.SetParent(model, false); box.transform.localScale = new Vector3(4f, 2f, 2f);
            Collider col = box.GetComponent<Collider>(); if (col != null) Destroy(col);
            Renderer mr = box.GetComponent<Renderer>();
            if (mr != null)
            {
                if (fallbackSatMaterial == null)
                {
                    Shader s = Shader.Find("Universal Render Pipeline/Lit");
                    if (s == null) s = Shader.Find("Standard");
                    if (s != null) fallbackSatMaterial = new Material(s) { name = "BoscaliSatFallback", color = new Color(0.86f, 0.78f, 0.52f) };
                }
                mr.sharedMaterial = fallbackSatMaterial;
            }
        }

        Bounds bounds = new Bounds(model.position, Vector3.one);
        foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
        { if (r != null) { r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false; bounds.Encapsulate(r.bounds); } }
        model.localScale = Vector3.one * (DisplayRange * ApparentSize / Mathf.Max(0.1f, Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z))));
        var orbiter = new SkyOrbiter { SiteId = siteId, Side = side, Root = root, Wings = wings, Glint = CreateQuadRenderer("Glint", root) };
        orbiters.Add(orbiter);
        return orbiter;
    }

    private void RemoveOrbiter(int siteId)
    {
        for (int i = orbiters.Count - 1; i >= 0; i--)
            if (orbiters[i].SiteId == siteId) { if (orbiters[i].Root != null) Destroy(orbiters[i].Root.gameObject); orbiters.RemoveAt(i); }
    }

    private MeshRenderer CreateQuadRenderer(string name, Transform parent = null)
    {
        if (glintMesh == null)
        {
            glintMesh = new Mesh { name = "SpaceGlintQuad" };
            glintMesh.vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f), new Vector3(0.5f, 0.5f, 0f) };
            glintMesh.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f) };
            glintMesh.triangles = new[] { 0, 2, 1, 2, 3, 1 };
            glintMesh.RecalculateBounds();
        }
        Material mat = GlowFx.Glow;
        if (glintMesh == null || mat == null) return null;
        var go = new GameObject(name);
        go.transform.SetParent(parent != null ? parent : transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = glintMesh;
        MeshRenderer mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat; mr.shadowCastingMode = ShadowCastingMode.Off; mr.receiveShadows = false;
        return mr;
    }

    private void SetRendererColor(MeshRenderer r, Color color)
    {
        if (r == null) return;
        propBlock ??= new MaterialPropertyBlock();
        propBlock.SetColor(ShaderIds.BaseColor, color);
        if (r.sharedMaterial != null && r.sharedMaterial.HasProperty(ShaderIds.Color)) propBlock.SetColor(ShaderIds.Color, color);
        r.SetPropertyBlock(propBlock);
    }

    private static Camera MainCamera()
    {
        CameraStateManager mgr = SceneSingleton<CameraStateManager>.i;
        return mgr != null ? mgr.mainCamera : Camera.main;
    }
}

internal sealed class SpacePadArt : MonoBehaviour, IDamageable
{
    private const string ModelName = "BoscaliSpacePadComplex";
    internal static readonly Vector3 DeckOffset = new Vector3(0f, 0f, 14f);
    internal static readonly Vector3 DishOffset = new Vector3(-14f, 0f, 4f);

    private Unit ownerUnit;
    private UnitPart part;
    private BoxCollider deckCollider;
    private GameObject padModel, dishModel;
    private Light beacon;
    private bool launchActive;
    private float nextSyncAt;

    internal static void Attach(Unit unit)
    {
        if (unit == null || unit.disabled || unit.UniqueName == null ||
            !unit.UniqueName.StartsWith(SpaceOpsHandler.PadUniquePrefix, StringComparison.Ordinal) ||
            unit.transform.Find(ModelName) != null) return;
        var go = new GameObject(ModelName);
        go.transform.SetParent(unit.transform, false);
        Vector3 deckPos = unit.transform.position + DeckOffset;
        if (GroundPlacement.DryGround(deckPos, out Vector3 ground)) deckPos = ground;
        go.transform.SetPositionAndRotation(deckPos, Quaternion.identity);
        go.AddComponent<SpacePadArt>().Build(unit);
    }

    private void Build(Unit unit)
    {
        ownerUnit = unit;
        part = unit.GetComponent<UnitPart>();
        if (part == null) part = unit.GetComponentInChildren<UnitPart>();
        if (part != null)
        {
            gameObject.layer = part.gameObject.layer;
            deckCollider = gameObject.AddComponent<BoxCollider>();
            deckCollider.center = new Vector3(0f, 0.3f, 0f); deckCollider.size = new Vector3(16f, 0.6f, 16f);
        }
        unit.onDisableUnit += OnUnitDisabled;
        if (GameManager.IsHeadless || Application.isBatchMode) return;

        padModel = SpaceBundleCache.Spawn("Pad_Tier1", transform, "SpaceLaunchPad");
        dishModel = SpaceBundleCache.Spawn("OpsCompound_uplink", transform, "SpaceUplinkDish");
        if (dishModel != null) dishModel.transform.localPosition = DishOffset - DeckOffset;
        var bGo = new GameObject("PadLaunchBeacon");
        bGo.transform.SetParent(transform, false); bGo.transform.localPosition = new Vector3(-5.2f, 15f, 0.5f);
        beacon = bGo.AddComponent<Light>();
        beacon.type = LightType.Point; beacon.color = new Color(1f, 0.58f, 0.14f); beacon.range = 42f; beacon.enabled = false;
    }

    private void Update()
    {
        if (GameManager.IsHeadless || Application.isBatchMode || ownerUnit == null || ownerUnit.disabled) return;
        if (launchActive && beacon != null) { beacon.enabled = true; beacon.intensity = 4f + 7f * (0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 6.5f)); }
        else if (beacon != null && beacon.enabled) beacon.enabled = false;
        if (Time.unscaledTime < nextSyncAt) return;
        nextSyncAt = Time.unscaledTime + 0.5f;
        launchActive = false;
        if (!WarState.Available) return;
        IReadOnlyList<WarOpsSiteView> sites = WarState.OpsSites;
        Vector3 pos = ownerUnit.transform.position;
        for (int i = 0; i < sites.Count; i++)
        {
            WarOpsSiteView s = sites[i];
            if (s.Kind == WarOpsSiteKind.LaunchPad && s.Alive && (s.X - pos.x) * (s.X - pos.x) + (s.Z - pos.z) * (s.Z - pos.z) <= 2500f * 2500f &&
                string.Equals(s.ActiveActionLabel, "ASAT LAUNCH", StringComparison.Ordinal)) { launchActive = true; break; }
        }
    }

    private void OnUnitDisabled(Unit _) { if (deckCollider != null) deckCollider.enabled = false; if (beacon != null) beacon.enabled = false; if (padModel != null) padModel.SetActive(false); if (dishModel != null) dishModel.SetActive(false); }
    private void OnDestroy() { if (ownerUnit != null) ownerUnit.onDisableUnit -= OnUnitDisabled; if (padModel != null) Destroy(padModel); if (dishModel != null) Destroy(dishModel); }
    public void TakeDamage(float p, float b, float a, float f, float i, PersistentID d) { if (part != null) part.TakeDamage(p, b, a, f, i, d); }
    public void ApplyDamage(float p, float b, float f, float i) { if (part != null) part.ApplyDamage(p, b, f, i); }
    public void TakeShockwave(Vector3 o, float op, float bp) { if (part != null) part.TakeShockwave(o, op, bp); }
    public void Detach(Vector3 v, Vector3 r) { if (part != null) part.Detach(v, r); }
    public ArmorProperties GetArmorProperties() => part != null ? part.GetArmorProperties() : default;
    public Unit GetUnit() => ownerUnit;
    public float GetMass() => part != null ? part.GetMass() : 0f;
    public Transform GetTransform() => part != null ? part.GetTransform() : transform;
}

/// <summary>Stock networked missile body driven along an interceptable orbital ASAT ascent curve.</summary>
internal sealed class SpaceAsatRocket : MonoBehaviour
{
    private const float RocketLength = 10.5f, ClimbHeight = 44000f, Downrange = 12000f;
    private static readonly Quaternion Vertical = Quaternion.LookRotation(Vector3.up, Vector3.forward);

    private GlobalPosition origin;
    private Vector3 heading;
    private double fixedLiftOffAt;
    private float flightSeconds = SpaceOpsHandler.AsatAscentDurationS;
    private bool configured;
    private CapsuleCollider hull;
    private GameObject model, plume;
    private Renderer[] donorMeshes;
    private IRSource exhaustHeat;

    internal static bool Is(Missile rocket) =>
        rocket != null && rocket.UniqueName != null && rocket.UniqueName.StartsWith(SpaceOpsHandler.AsatUniquePrefix, StringComparison.Ordinal);

    internal static SpaceAsatRocket Attach(Missile rocket, GlobalPosition launchOrigin = default, float liftOffDelay = 1.5f, float durationS = SpaceOpsHandler.AsatAscentDurationS)
    {
        if (rocket == null) return null;
        if (rocket.TryGetComponent(out SpaceAsatRocket existing)) return existing;

        SpaceAsatRocket flight = rocket.gameObject.AddComponent<SpaceAsatRocket>();
        flight.origin = launchOrigin;
        Vector3 outward = new Vector3((float)launchOrigin.x, 0f, (float)launchOrigin.z);
        flight.heading = outward.sqrMagnitude > 1f ? outward.normalized : Vector3.forward;
        flight.fixedLiftOffAt = Time.fixedTimeAsDouble + liftOffDelay;
        flight.flightSeconds = Mathf.Max(5f, durationS - liftOffDelay);
        flight.configured = launchOrigin.x != 0f || launchOrigin.z != 0f || launchOrigin.y != 0f;

        rocket.maxRadius = RocketLength * 0.5f; rocket.RCS = Mathf.Max(rocket.RCS, 6f); rocket.SetTangible(true);
        foreach (Collider c in rocket.GetComponentsInChildren<Collider>(true)) if (c != null) c.enabled = false;
        flight.hull = rocket.gameObject.AddComponent<CapsuleCollider>();
        flight.hull.direction = 2; flight.hull.height = RocketLength; flight.hull.radius = 1.1f;

        if (!GameManager.IsHeadless && !Application.isBatchMode)
        {
            try { flight.AttachArt(rocket); }
            catch (Exception ex) { PatchGuard.Report("Support.SpaceAsatArt", ex); }
        }
        if (rocket.disabled) flight.Hide();
        return flight;
    }

    private void AttachArt(Missile rocket)
    {
        donorMeshes = rocket.GetComponentsInChildren<Renderer>(true);
        model = SpaceBundleCache.Spawn("Asat_Ground", transform, "ASAT interceptor");
        if (model != null)
        {
            model.transform.SetLocalPositionAndRotation(Vector3.back * (RocketLength * 0.5f), Quaternion.Euler(90f, 0f, 0f));
            for (int i = 0; i < donorMeshes.Length; i++)
                if (donorMeshes[i] is MeshRenderer || donorMeshes[i] is SkinnedMeshRenderer) donorMeshes[i].enabled = false;
        }
        VLSBooster source = GameAccess.VlsBoosterOrNull();
        if (source == null) return;
        plume = new GameObject("AsatExhaust"); plume.SetActive(false); plume.transform.SetParent(transform, false);
        GameObject clone = Instantiate(source.gameObject, plume.transform);
        foreach (MonoBehaviour p in clone.GetComponentsInChildren<MonoBehaviour>(true)) if (p != null && !(p is TrailEmitter)) DestroyImmediate(p);
        foreach (Collider c in clone.GetComponentsInChildren<Collider>(true)) if (c != null) DestroyImmediate(c);
        if (clone.TryGetComponent(out MeshRenderer casing)) DestroyImmediate(casing);
        clone.transform.SetLocalPositionAndRotation(Vector3.back * (RocketLength * 0.5f), Quaternion.Inverse(source.transform.root.rotation) * source.transform.rotation);
    }

    internal void Drive(Missile rocket)
    {
        Rigidbody body = rocket.rb;
        if (body == null) return;
        if (rocket.disabled) { if (hull != null && hull.enabled) Hide(); return; }
        if (configured && rocket.IsServer)
        {
            float t = Mathf.Clamp01((float)((Time.fixedTimeAsDouble - fixedLiftOffAt) / flightSeconds));
            Vector3 target = origin.ToLocalPosition() + Vector3.up * (ClimbHeight * t * t * (2f - t)) + heading * (Downrange * t * t * t);
            body.angularVelocity = Vector3.zero;
            if (t <= 0f) { body.velocity = Vector3.zero; body.Move(target, Vertical); }
            else
            {
                Vector3 vel = (target - body.position) / Time.fixedDeltaTime;
                body.velocity = vel;
                if (vel.sqrMagnitude > 1f) body.MoveRotation(Quaternion.LookRotation(vel, heading));
            }
            rocket.CheckRadarAlt();
        }
        rocket.speed = body.velocity.magnitude;
        if (rocket.speed <= 5f) return;
        if (exhaustHeat == null) { exhaustHeat = new IRSource(transform, 4f, flare: false); rocket.AddIRSource(exhaustHeat); }
        if (plume != null && !plume.activeSelf)
        {
            plume.SetActive(true);
            foreach (ParticleSystem s in plume.GetComponentsInChildren<ParticleSystem>(true)) s.Play();
            foreach (AudioSource a in plume.GetComponentsInChildren<AudioSource>(true)) a.Play();
            foreach (Light l in plume.GetComponentsInChildren<Light>(true)) l.enabled = true;
            foreach (TrailEmitter tr in plume.GetComponentsInChildren<TrailEmitter>(true)) { tr.rb = body; tr.emitLifetime = 40f; tr.StartTrail(); }
        }
    }

    internal static void KeepRemoteUpright(Missile rocket)
    {
        if (!Is(rocket) || rocket.IsServer || rocket.rb == null || rocket.rb.velocity.sqrMagnitude > 1f) return;
        rocket.transform.rotation = Vertical; rocket.rb.MoveRotation(Vertical);
    }

    internal void Hide()
    {
        if (hull != null) hull.enabled = false;
        if (model != null) model.SetActive(false);
        else if (donorMeshes != null) for (int i = 0; i < donorMeshes.Length; i++) if (donorMeshes[i] is MeshRenderer || donorMeshes[i] is SkinnedMeshRenderer) donorMeshes[i].enabled = false;
        if (plume != null) plume.SetActive(false);
    }
    internal static void Remove(Missile rocket)
    {
        if (rocket == null) return;
        try { Spawner spawner = NetworkSceneSingleton<Spawner>.i; if (spawner != null && spawner.IsServer && spawner.ServerObjectManager != null) spawner.ServerObjectManager.Destroy(rocket.gameObject); }
        catch (Exception ex) { PatchGuard.Report("Support.SpaceAsatRemove", ex); }
        finally { if (rocket != null) Destroy(rocket.gameObject); }
    }
}
