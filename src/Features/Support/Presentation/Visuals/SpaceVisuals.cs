using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Support.Domain;
using BoscaliSummer.Features.Support.Presentation.Visuals;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Visuals;

internal static class SpaceBundleCache
{
    private readonly struct PropMeshInfo
    {
        public readonly Mesh Mesh;
        public readonly Material[] Materials;
        public readonly Vector3 Scale;

        public PropMeshInfo(Mesh mesh, Material[] materials, Vector3 scale)
        {
            Mesh = mesh;
            Materials = materials;
            Scale = scale;
        }
    }

    private const int MaxBundleBytes = 32 << 20;
    private static readonly Dictionary<string, GameObject> prefabs = new Dictionary<string, GameObject>(StringComparer.Ordinal);
    private static readonly Dictionary<string, PropMeshInfo> meshCache = new Dictionary<string, PropMeshInfo>(StringComparer.Ordinal);
    private static bool loaded;
    private static float nextRetryAt;

    internal static void EnsureLoaded()
    {
        if (loaded) return;
        if (Time.unscaledTime < nextRetryAt) return;
        bool okSpace = Load("BoscaliSummer.Support.space-models.bundle", "Sat_Optical", "Sat_Radar", "Sat_Kinetic", "Asat_Ground", "Slv_Fairing");
        bool okOps = Load("BoscaliSummer.Support.ops-compounds.bundle", OpsBaseVisual.Prefabs);
        if (okSpace && okOps) loaded = true;
        else nextRetryAt = Time.unscaledTime + 5f;
    }

    internal static void ResetCache()
    {
        prefabs.Clear();
        meshCache.Clear();
        loaded = false;
        nextRetryAt = 0f;
    }

    internal static GameObject Spawn(string prefabName, Transform parent, string instanceName)
    {
        EnsureLoaded();
        if (string.IsNullOrEmpty(prefabName) || !prefabs.TryGetValue(prefabName, out GameObject src) || src == null) return null;
        GameObject go = parent != null ? UnityEngine.Object.Instantiate(src, parent, false) : UnityEngine.Object.Instantiate(src);
        go.name = string.IsNullOrEmpty(instanceName) ? prefabName : instanceName;
        foreach (Collider c in go.GetComponentsInChildren<Collider>(true)) if (c != null) UnityEngine.Object.Destroy(c);
        AssetStore.UseGameShaders(go);
        ApplyEmissive(go);
        return go;
    }

    internal static bool TryGetPropMesh(string prefabName, out Mesh mesh, out Material[] materials, out Vector3 scale)
    {
        EnsureLoaded();
        if (string.IsNullOrEmpty(prefabName))
        {
            mesh = null; materials = null; scale = Vector3.one;
            return false;
        }
        if (meshCache.TryGetValue(prefabName, out PropMeshInfo cached))
        {
            mesh = cached.Mesh; materials = cached.Materials; scale = cached.Scale;
            return mesh != null && materials != null && materials.Length > 0;
        }
        if (!prefabs.TryGetValue(prefabName, out GameObject src) || src == null)
        {
            mesh = null; materials = null; scale = Vector3.one;
            return false;
        }
        MeshFilter mf = src.GetComponentInChildren<MeshFilter>(true);
        MeshRenderer mr = src.GetComponentInChildren<MeshRenderer>(true);
        Mesh m = mf != null ? mf.sharedMesh : null;
        Material[] mats = mr != null ? mr.sharedMaterials : null;
        Vector3 sc = mf != null ? mf.transform.localScale : src.transform.localScale;
        meshCache[prefabName] = new PropMeshInfo(m, mats, sc);
        mesh = m; materials = mats; scale = sc;
        return mesh != null && materials != null && materials.Length > 0;
    }

    internal static Shader OpsLitShader()
    {
        EnsureLoaded();
        if (prefabs.TryGetValue("OpsProp_hub_pad", out GameObject src) && src != null)
        {
            Renderer r = src.GetComponentInChildren<Renderer>(true);
            if (r != null && r.sharedMaterial != null && r.sharedMaterial.shader != null)
                return r.sharedMaterial.shader;
        }
        return Shader.Find("Universal Render Pipeline/Lit");
    }

    /// <summary>SA-74K payload section, base at the parent's origin and nose +Z (its root keeps the model import rotation and scale): fairing halves, stage adapter and the side's satellite on its seat.</summary>
    internal static GameObject BuildPayload(byte side, Transform parent)
    {
        GameObject payload = Spawn("Slv_Fairing", parent, "Payload");
        if (payload == null) return null;
        // Same pick as the sky orbiter, so the satellite that reaches orbit is the one that went up.
        bool hostile = WarState.LocalSide != 0 && side != WarState.LocalSide;
        GameObject sat = Spawn(hostile ? "Sat_Optical" : "Sat_Radar", payload.transform, "Satellite");
        if (sat == null) return payload;
        // Both models share one import frame (the rotation and x100 scale sit on each root), so the satellite nests with an identity transform.
        Transform seat = payload.transform.Find("Seat");
        Transform mount = sat.transform.Find("Mount");
        sat.transform.SetLocalPositionAndRotation((seat != null ? seat.localPosition : Vector3.zero) - (mount != null ? mount.localPosition : Vector3.zero), Quaternion.identity);
        sat.transform.localScale = Vector3.one;
        return payload;
    }

    private static bool Load(string bundleName, params string[] names)
    {
        AssetBundle bundle = AssetStore.Bundle(bundleName, MaxBundleBytes);
        if (bundle == null) return false;
        int got = 0;
        for (int i = 0; i < names.Length; i++)
        {
            GameObject go = bundle.LoadAsset<GameObject>(names[i]);
            if (go == null) continue;
            AssetStore.UseGameShaders(go);
            ApplyEmissive(go);
            prefabs[names[i]] = go;
            got++;
        }
        return got > 0;
    }

    private static void ApplyEmissive(GameObject root)
    {
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null) continue;
            foreach (Material mat in r.sharedMaterials)
            {
                if (mat == null) continue;
                if (mat.name.StartsWith("Space_PlasmaCore", StringComparison.Ordinal))
                {
                    mat.EnableKeyword("_EMISSION");
                    if (mat.HasProperty(ShaderIds.EmissionColor)) mat.SetColor(ShaderIds.EmissionColor, new Color(2.8f, 1.35f, 0.38f, 1f));
                }
                else if (mat.name.StartsWith("OpsField_Lamp", StringComparison.Ordinal))
                {
                    mat.EnableKeyword("_EMISSION");
                    if (mat.HasProperty(ShaderIds.EmissionColor)) mat.SetColor(ShaderIds.EmissionColor, new Color(2.05f, 1.68f, 1.05f, 1f));
                }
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

    private sealed class SkyOrbiter { public int SiteId; public byte Side, Tier; public Transform Root, Wings; public MeshRenderer Glint; public Vector3 Direction; }
    private sealed class KillFlash { public MeshRenderer Renderer; public Vector3 Dir; public float Born; }
    private sealed class DropGlint
    {
        public int Site;
        public byte Mode;
        public float Start, Sample, Stamp;
        public GlobalPosition[] Grounds;
        public MeshRenderer[] Lights;
        public bool[] Impacted;
        public bool Seen;
    }

    private readonly List<DropGlint> drops = new List<DropGlint>(4);
    private sealed class SweepPulse { public MeshRenderer Renderer; public float WorldX, WorldY, WorldZ, MaxRadius, Born; public bool IsMti; }

    private readonly List<SkyOrbiter> orbiters = new List<SkyOrbiter>(4);
    private readonly List<KillFlash> flashes = new List<KillFlash>(4);
    private readonly List<SweepPulse> sweepPulses = new List<SweepPulse>(4);
    private readonly Dictionary<int, bool> lastSatAlive = new Dictionary<int, bool>(4);
    private readonly Dictionary<int, float> sweptAt = new Dictionary<int, float>(4);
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

    /// <summary>Stationary/burning ground nadir point under the side's satellite.</summary>
    internal static bool ComputeOrbitalGroundPoint(byte side, float gameTime, out float wx, out float wz)
    {
        OpsService svc = OpsService.Active;
        if (svc != null && svc.TryGetSatelliteSnapshot(side, gameTime, out SupportSatSnapshot snap) && snap.Alive)
        {
            wx = snap.X;
            wz = snap.Z;
            return true;
        }
        wx = 0f;
        wz = 0f;
        return false;
    }

    private static bool ComputeSkyDirection(byte side, float gameTime, GlobalPosition eye, out Vector3 dir, out bool burning, out byte tier)
    {
        OpsService svc = OpsService.Active;
        if (svc != null && svc.TryGetSatelliteSnapshot(side, gameTime, out SupportSatSnapshot snap) && snap.Alive)
        {
            Vector3 delta = new Vector3(snap.X - eye.x, (side <= 1 ? 540000f : 620000f) - eye.y, snap.Z - eye.z);
            dir = delta.sqrMagnitude > 1f ? delta.normalized : new Vector3(0.2f, 1f, 0.2f).normalized;
            burning = snap.Burning;
            tier = snap.Tier;
            return true;
        }
        dir = new Vector3(0.2f, 1f, 0.2f).normalized;
        burning = false;
        tier = 1;
        return false;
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
        float globalY = 12f;
        if (PathfindingAgent.RaycastTerrain(new GlobalPosition(worldX, 0f, worldZ), out RaycastHit hit))
            globalY = hit.point.ToGlobalPosition().y + 12f;
        MeshRenderer r = CreateQuadRenderer(isMti ? "BoscaliGmtiPulse" : "BoscaliReconPulse");
        if (r == null) return;
        r.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
        sweepPulses.Add(new SweepPulse { Renderer = r, WorldX = worldX, WorldY = globalY, WorldZ = worldZ, MaxRadius = Mathf.Clamp(radiusM * 0.28f, 600f, 3500f), Born = Time.unscaledTime, IsMti = isMti });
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
        for (int i = 0; i < drops.Count; i++) DestroyDrop(drops[i]);
        drops.Clear();
        for (int i = 0; i < orbiters.Count; i++) if (orbiters[i].Root != null) Destroy(orbiters[i].Root.gameObject);
        for (int i = 0; i < flashes.Count; i++) if (flashes[i].Renderer != null) Destroy(flashes[i].Renderer.gameObject);
        for (int i = 0; i < sweepPulses.Count; i++) if (sweepPulses[i].Renderer != null) Destroy(sweepPulses[i].Renderer.gameObject);
        orbiters.Clear(); flashes.Clear(); sweepPulses.Clear(); sweptAt.Clear(); lastSatAlive.Clear(); lastSatDir.Clear(); seenIds.Clear(); failedUntil = 0f;
    }

    private static void DestroyDrop(DropGlint d)
    {
        if (d == null || d.Lights == null) return;
        for (int k = 0; k < d.Lights.Length; k++)
            if (d.Lights[k] != null) Destroy(d.Lights[k].gameObject);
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
        GlobalPosition eye = cam.transform.position.ToGlobalPosition();
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        float dusk = Mathf.Clamp01((level != null ? 1f - Mathf.InverseLerp(0.02f, 0.4f, level.GetAmbientLight()) : 0f) * 1.6f);
        Vector3 toSun = level != null && level.sun != null ? -level.sun.transform.forward : Vector3.up;

        seenIds.Clear();
        for (int i = 0; i < drops.Count; i++) drops[i].Seen = false;
        for (int i = 0; i < sites.Count; i++)
        {
            WarOpsSiteView site = sites[i];
            float dropWindow = OpsOrders.DropSeconds + 3f + (site.Mode == 1 ? 2f * OpsOrbit.StarfallStaggerS : 0f);
            if (site.ActiveAction == WarOpsActionId.TungstenRod && site.ActiveUntil > gameTime &&
                site.Alive && gameTime - site.ActiveFrom <= dropWindow)
                RenderDrop(cam, site, gameTime);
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

            // The sweep's ground pulse, on the screens of the side that ordered it: every player works it out from the synced pass.
            if (site.Side == localSide && site.ActiveUntil > gameTime && gameTime - site.ActiveFrom < SweepPulseSeconds &&
                (site.ActiveAction == WarOpsActionId.ReconPass || site.ActiveAction == WarOpsActionId.MoverTracking) &&
                (!sweptAt.TryGetValue(site.Id, out float swept) || swept != site.ActiveFrom))
            {
                sweptAt[site.Id] = site.ActiveFrom;
                bool mti = site.ActiveAction == WarOpsActionId.MoverTracking;
                TriggerSweepPulse(site.TargetX, site.TargetZ,
                    Mathf.Max(site.TargetRadiusM, mti ? 12000f : site.Mode == 1 ? 18000f : 9000f), mti);
            }

            bool hostile = localSide != 0 && site.Side != localSide;
            bool overhead = ComputeSkyDirection(site.Side, gameTime, eye, out Vector3 dir, out bool burning, out byte tier);
            SkyOrbiter orbiter = GetOrBuildOrbiter(site.Id, site.Side, hostile, tier);
            orbiter.Direction = dir;
            lastSatDir[site.Id] = dir;

            if (orbiter.Root != null)
            {
                orbiter.Root.gameObject.SetActive(overhead);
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
                UpdateGlint(orbiter.Glint, site.Id, gameTime, dusk, hostile, burning || !string.IsNullOrEmpty(site.ActiveActionLabel), burning);
            }
        }

        for (int i = orbiters.Count - 1; i >= 0; i--)
        {
            if (seenIds.Contains(orbiters[i].SiteId)) continue;
            if (orbiters[i].Root != null) Destroy(orbiters[i].Root.gameObject);
            orbiters.RemoveAt(i);
        }
        for (int i = drops.Count - 1; i >= 0; i--)
        {
            if (drops[i].Seen) continue;
            DestroyDrop(drops[i]);
            drops.RemoveAt(i);
        }
        UpdateKillFlashes(cam);
    }

    // Physical rod plasma descent streaks and ground kinetic crater triggers (1 Heavy rod or 3 Starfall sub-rods).
    private void RenderDrop(Camera cam, in WarOpsSiteView site, float gameTime)
    {
        if (Datum.origin == null) return;
        DropGlint drop = null;
        for (int i = 0; i < drops.Count; i++)
            if (drops[i].Site == site.Id && drops[i].Start == site.ActiveFrom) { drop = drops[i]; break; }
        if (drop == null)
        {
            int count = site.Mode == 1 ? 3 : 1;
            var grounds = new GlobalPosition[count];
            var lights = new MeshRenderer[count];
            var impacted = new bool[count];
            for (int r = 0; r < count; r++)
            {
                float ox = 0f, oz = 0f;
                if (count > 1) OpsOrbit.StarfallOffset(r, site.ActiveFrom, out ox, out oz);
                var p = new GlobalPosition(site.TargetX + ox, 0f, site.TargetZ + oz);
                if (PathfindingAgent.RaycastTerrain(p, out RaycastHit hit)) p = hit.point.ToGlobalPosition();
                grounds[r] = p;
                lights[r] = CreateQuadRenderer("BoscaliOrbitalGlint_" + r);
            }
            drop = new DropGlint
            {
                Site = site.Id, Mode = site.Mode, Start = site.ActiveFrom,
                Grounds = grounds, Lights = lights, Impacted = impacted,
                Sample = gameTime, Stamp = Time.time,
            };
            drops.Add(drop);
        }
        drop.Seen = true;
        if (drop.Sample != gameTime) { drop.Sample = gameTime; drop.Stamp = Time.time; }
        float age = gameTime - drop.Start + Mathf.Clamp(Time.time - drop.Stamp, 0f, 1f);
        for (int r = 0; r < drop.Lights.Length; r++)
        {
            MeshRenderer light = drop.Lights[r];
            if (light == null) continue;
            float delay = r * OpsOrbit.StarfallStaggerS;
            float rodAge = age - delay;
            Vector3 p0 = drop.Grounds[r].ToLocalPosition();
            Transform tr = light.transform;
            if (rodAge < 0f)
            {
                light.enabled = false;
                continue;
            }
            light.enabled = true;
            if (rodAge < OpsOrders.DropSeconds)
            {
                float t = Mathf.Clamp01(rodAge / OpsOrders.DropSeconds);
                Vector3 head = p0 + Vector3.up * (22000f * (1f - t * t) + 35f);
                Vector3 facing = Vector3.ProjectOnPlane(head - cam.transform.position, Vector3.up);
                tr.SetPositionAndRotation(head, facing.sqrMagnitude > 1f ? Quaternion.LookRotation(facing) : cam.transform.rotation);
                tr.localScale = new Vector3(drop.Mode == 1 ? 65f : 85f, 300f + 1500f * t, 1f);
                SetRendererColor(light, Color.Lerp(Color.white, Color.yellow, .45f * t));
            }
            else
            {
                if (!drop.Impacted[r])
                {
                    drop.Impacted[r] = true;
                    FiresVisuals.TriggerRodImpact(p0);
                }
                if (rodAge >= OpsOrders.DropSeconds + 3f)
                {
                    light.enabled = false;
                    continue;
                }
                float u = Mathf.Clamp01((rodAge - OpsOrders.DropSeconds) / 3f);
                tr.SetPositionAndRotation(p0 + Vector3.up * 50f, cam.transform.rotation);
                tr.localScale = Vector3.one * Mathf.Lerp(180f, drop.Mode == 1 ? 720f : 950f, Mathf.Sqrt(u));
                Color flash = Color.Lerp(Color.white, Color.yellow, u);
                flash.a = (1f - u) * (1f - u);
                SetRendererColor(light, flash);
            }
        }
    }

    private void UpdateGlint(MeshRenderer glint, int slot, float now, float dusk, bool hostile, bool activeSweep, bool burning)
    {
        bool show = hostile || activeSweep || burning || dusk > 0.02f;
        glint.enabled = show;
        if (!show) return;
        float pulse = burning ? 0.65f + 0.35f * Mathf.Sin(now * 8.5f + slot)
            : hostile ? 0.45f + 0.55f * Mathf.Pow(Mathf.Max(0f, Mathf.Sin(now * 2.1f + slot * 1.7f)), 4f)
            : 0.35f + 0.65f * Mathf.Pow(Mathf.Max(0f, Mathf.Sin(now * 1.1f + slot * 2.3f)), 6f);
        float span = burning ? 3.8f + 3.4f * pulse : hostile ? 2.6f + 2.8f * pulse : activeSweep ? 3.2f + 3.0f * pulse : 2.2f + 2.4f * pulse;
        glint.transform.localScale = Vector3.one * (DisplayRange * GlintSize * span);
        SetRendererColor(glint, burning ? new Color(1f, 0.72f, 0.25f, 0.92f * pulse)
            : hostile ? new Color(1f, 0.25f, 0.28f, (0.55f + 0.4f * dusk) * pulse)
            : activeSweep ? new Color(0.42f, 0.88f, 1f, 0.85f * pulse)
            : new Color(1f, 0.93f, 0.75f, Mathf.Max(0.25f, dusk) * pulse * 0.9f));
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

    private SkyOrbiter GetOrBuildOrbiter(int siteId, byte side, bool hostile, byte tier)
    {
        for (int i = 0; i < orbiters.Count; i++)
        {
            if (orbiters[i].SiteId != siteId) continue;
            if ((orbiters[i].Tier >= 3) == (tier >= 3)) return orbiters[i];
            if (orbiters[i].Root != null) Destroy(orbiters[i].Root.gameObject);
            orbiters.RemoveAt(i);
            break;
        }
        var root = new GameObject((hostile ? "BoscaliHostileSat_" : "BoscaliSat_") + side + "_" + siteId).transform;
        root.SetParent(transform, false);
        var model = new GameObject("Attitude").transform;
        model.SetParent(root, false);

        string prefab = tier >= 3 ? "Sat_Kinetic" : hostile ? "Sat_Optical" : "Sat_Radar";
        GameObject spawned = SpaceBundleCache.Spawn(prefab, model, "Payload");
        if (spawned == null && tier >= 3) spawned = SpaceBundleCache.Spawn(hostile ? "Sat_Optical" : "Sat_Radar", model, "Payload");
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
        var orbiter = new SkyOrbiter { SiteId = siteId, Side = side, Tier = tier, Root = root, Wings = wings, Glint = CreateQuadRenderer("Glint", root) };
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
            if (t <= 0f) { body.linearVelocity = Vector3.zero; body.Move(target, Vertical); }
            else
            {
                Vector3 vel = (target - body.position) / Time.fixedDeltaTime;
                body.linearVelocity = vel;
                if (vel.sqrMagnitude > 1f) body.MoveRotation(Quaternion.LookRotation(vel, heading));
            }
            rocket.CheckRadarAlt();
        }
        rocket.speed = body.linearVelocity.magnitude;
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
        if (!Is(rocket) || rocket.IsServer || rocket.rb == null || rocket.rb.linearVelocity.sqrMagnitude > 1f) return;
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
