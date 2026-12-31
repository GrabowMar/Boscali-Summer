using System;
using System.Collections.Generic;
using NuclearOption.Effects;
using NuclearOption.Networking;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Game;
using ShaderIds = BoscaliSummer.Core.Effects.ShaderIds;

namespace BoscaliSummer.Features.Support.Visuals;

/// <summary>
/// Shows OPS artillery and rod strikes on every machine with a screen: muzzle flash, shell trails, impacts, craters, scorch
/// marks, smoke screens and the cockpit EMP flicker.
/// </summary>
internal static class FiresVisuals
{
    private const string SpaceBundleName = "BoscaliSummer.Support.space-models.bundle";
    private const int MaxCraters = 8, MaxScorches = 12, MaxTrails = 12, MaxImpacts = 16, MaxSmokes = 3;

    private static readonly List<FiresTrailFx> trails = new List<FiresTrailFx>(MaxTrails);
    private static readonly Stack<FiresTrailFx> freeTrails = new Stack<FiresTrailFx>(MaxTrails);
    private static readonly List<FiresImpactFx> impacts = new List<FiresImpactFx>(MaxImpacts);
    private static readonly Stack<FiresImpactFx> freeImpacts = new Stack<FiresImpactFx>(MaxImpacts);
    private static readonly List<FiresSmokeScreenFx> smokeScreens = new List<FiresSmokeScreenFx>(MaxSmokes);
    private static readonly Stack<FiresSmokeScreenFx> freeSmokeScreens = new Stack<FiresSmokeScreenFx>(MaxSmokes);
    private static readonly List<GameObject> craters = new List<GameObject>(MaxCraters);
    private static readonly List<GameObject> spikes = new List<GameObject>(MaxCraters);
    private static readonly List<GameObject> scorches = new List<GameObject>(MaxScorches);

    private static Material glowMat;
    private static Texture2D glowTex;
    private static GameObject rodPenetratorPrefab, rodSpikePrefab;
    private static bool bundleChecked;
    private static int craterHead, spikeHead, scorchHead;
    private static FiresCockpitEmpFx cockpitEmp;

    internal static Material GlowMat => glowMat != null ? glowMat : glowMat = MakeParticleMat("Fires.Glow", true, GlowTex);
    internal static Material SmokeMat => SmokeFx.Puff;

    public static void Reset()
    {
        DestroyPool(trails, freeTrails); DestroyPool(impacts, freeImpacts); DestroyPool(smokeScreens, freeSmokeScreens);
        DestroyList(craters); craterHead = 0; DestroyList(spikes); spikeHead = 0; DestroyList(scorches); scorchHead = 0;
        if (cockpitEmp != null) { UnityEngine.Object.Destroy(cockpitEmp.gameObject); cockpitEmp = null; }
        Drop(ref glowMat); Drop(ref glowTex);
        ClearBundlePrefabs();
    }

    internal static void ClearBundlePrefabs()
    {
        rodPenetratorPrefab = null;
        rodSpikePrefab = null;
        bundleChecked = false;
    }

    public static void TriggerBatteryFire(Vector3 batteryWorld, Vector3 dir)
    {
        if (GameManager.IsHeadless || Application.isBatchMode || Datum.origin == null) return;
        if (WorldEffectCamera.DistanceTo(batteryWorld) > 26000f || impacts.Count >= MaxImpacts) return;
        dir.y = Mathf.Max(dir.y, dir.magnitude * 0.45f);
        Rent(impacts, freeImpacts, "BoscaliSummer.FiresMuzzle").PlayMuzzle(batteryWorld + Vector3.up * 2.5f, dir.sqrMagnitude < 0.1f ? Vector3.up : dir.normalized);
    }

    public static void AttachRodDescent(Missile missile)
    {
        if (missile == null || GameManager.IsHeadless || Application.isBatchMode || missile.TryGetComponent<FiresRodDescentFx>(out _)) return;
        HideRenderers(missile); EnsureSpacePrefabs();
        missile.gameObject.AddComponent<FiresRodDescentFx>().Initialize(rodPenetratorPrefab);
    }

    public static void AttachShellTrail(Missile missile, bool isSmokeShell = false)
    {
        if (missile == null || GameManager.IsHeadless || Application.isBatchMode || trails.Count >= MaxTrails || missile.TryGetComponent<FiresMissileTrailAttach>(out _)) return;
        missile.gameObject.AddComponent<FiresMissileTrailAttach>().Initialize(isSmokeShell);
    }

    public static void MarkDetonated(Missile missile)
    {
        if (missile == null) return;
        HideRenderers(missile);
        if (missile.TryGetComponent<FiresRodDescentFx>(out FiresRodDescentFx rod)) rod.MarkDetonated();
        if (missile.TryGetComponent<FiresMissileTrailAttach>(out FiresMissileTrailAttach trail)) trail.MarkDetonated();
    }

    public static void TriggerBarrageImpact(Vector3 world)
    {
        if (GameManager.IsHeadless || Application.isBatchMode || Datum.origin == null) return;
        Under under = Below(world, ImpactReachM, out Vector3 at, out Vector3 normal);
        if (impacts.Count < MaxImpacts) Rent(impacts, freeImpacts, "BoscaliSummer.FiresBarrageFx").PlayImpact(at, normal, false);
        if (under == Under.Nothing) return;
        ParticleFx.Spawn("ops-cruise-impact", at, Quaternion.identity, 0.85f);
        if (under == Under.Ground) StampScorch(at, normal, 36f, scorches, ref scorchHead, MaxScorches);
    }

    public static void TriggerRodImpact(Vector3 world)
    {
        if (GameManager.IsHeadless || Application.isBatchMode || Datum.origin == null) return;
        Under under = Below(world, ImpactReachM, out Vector3 at, out Vector3 normal);
        Rent(impacts, freeImpacts, "BoscaliSummer.FiresRodImpactFx").PlayImpact(at, normal, true);
        if (under == Under.Nothing) return;
        ParticleFx.Spawn("ops-rod-impact", at, Quaternion.identity, 1f);
        if (under == Under.Ground) StampRodCrater(at, normal);
    }

    public static void TriggerSmokeEmp(Vector3 burstWorld, FactionHQ emitterHq, float r, float seconds)
    {
        if (GameManager.IsHeadless || Application.isBatchMode || Datum.origin == null) return;
        ParticleFx.Spawn("ops-emp-burst", burstWorld, Quaternion.identity, 1f);
        if (Below(burstWorld, ScreenReachM, out Vector3 ground, out _) == Under.Nothing) return;
        if (smokeScreens.Count >= MaxSmokes) Recycle(smokeScreens, freeSmokeScreens, smokeScreens[0]);
        Rent(smokeScreens, freeSmokeScreens, "BoscaliSummer.FiresSmokeEmp").Begin(burstWorld, ground, r, seconds);
        if (GameManager.GetLocalPlayer<Player>(out Player local) && local != null && local.Aircraft != null && (emitterHq == null || local.HQ != emitterHq))
        {
            Vector3 d = local.Aircraft.transform.position - burstWorld;
            float horizSq = d.x * d.x + d.z * d.z;
            if (horizSq <= r * r)
            {
                if (cockpitEmp == null) cockpitEmp = new GameObject("BoscaliSummer.FiresCockpitEmp").AddComponent<FiresCockpitEmpFx>();
                cockpitEmp.Trigger(Mathf.Lerp(0.45f, 1.0f, 1f - Mathf.Clamp01(Mathf.Sqrt(horizSq) / r)));
            }
        }
    }

    internal static FiresTrailFx RentTrail() => trails.Count < MaxTrails ? Rent(trails, freeTrails, "BoscaliSummer.FiresTrail") : null;
    internal static void Release(FiresTrailFx fx) => Recycle(trails, freeTrails, fx);
    internal static void Release(FiresImpactFx fx) => Recycle(impacts, freeImpacts, fx);
    internal static void Release(FiresSmokeScreenFx fx) => Recycle(smokeScreens, freeSmokeScreens, fx);
    internal static Vector3 ToSim(Vector3 world) => Datum.origin != null ? Datum.origin.InverseTransformPoint(world) : world;

    internal static Vector3 Wind()
    {
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        Vector3 w = level != null ? level.GetWind() : Vector3.zero; w.y = 0f;
        return w.sqrMagnitude < 0.25f ? new Vector3(2.2f, 0f, 0.8f) : Vector3.ClampMagnitude(w, 12f);
    }

    internal static Light MakePointLight(Transform parent, string name, Color color, float range, float intensity = 0f)
    {
        var go = new GameObject(name); go.transform.SetParent(parent, false);
        var l = go.AddComponent<Light>(); l.type = LightType.Point; l.color = color; l.range = range;
        l.intensity = intensity; l.shadows = LightShadows.None; l.enabled = intensity > 0f;
        return l;
    }

    internal static AudioSource Make3dSource(GameObject go, float min, float max, bool loop = false)
    {
        // A child of its own: a one-shot moves the source to where it sounds, and the effect must stay where it is.
        var child = new GameObject("Audio"); child.transform.SetParent(go.transform, false);
        var s = child.AddComponent<AudioSource>();
        s.spatialBlend = 1f; s.minDistance = min; s.maxDistance = max;
        s.rolloffMode = AudioRolloffMode.Logarithmic; s.loop = loop; s.playOnAwake = false;
        return s;
    }

    internal static void PlayOneShotAt(AudioSource src, AudioClip clip, Vector3 pos, float delay, float volume)
    {
        var mixer = SoundManager.i != null ? SoundManager.i.EffectsMixer : null;
        if (src == null || clip == null || mixer == null || !FxVoiceBus.TryOneShot(clip.length + delay)) return;
        src.transform.position = pos; src.clip = clip; src.volume = volume; src.outputAudioMixerGroup = mixer;
        if (delay > 0f) src.PlayDelayed(delay); else src.Play();
    }

    internal static ParticleSystem CreateLayer(Transform root, string name, Material mat, int max, float drag, float growFrom, float growTo)
    {
        var go = new GameObject(name); go.SetActive(false); go.transform.SetParent(root, false);
        var ps = go.AddComponent<ParticleSystem>(); var main = ps.main;
        main.playOnAwake = false; main.loop = false; main.duration = 1f; main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.maxParticles = max; main.startLifetime = 1f; main.startSpeed = 0f; main.startSize = 1f; main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        var em = ps.emission; em.enabled = false; var sh = ps.shape; sh.enabled = false;
        var col = ps.colorOverLifetime; col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.08f), new GradientAlphaKey(0.7f, 0.55f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
        if (drag > 0f) { var lim = ps.limitVelocityOverLifetime; lim.enabled = true; lim.limit = 0f; lim.dampen = drag; }
        if (Mathf.Abs(growFrom - growTo) > 0.01f) { var sz = ps.sizeOverLifetime; sz.enabled = true; sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, growFrom, 1f, growTo)); }
        var rend = go.GetComponent<ParticleSystemRenderer>();
        SmokeFx.Bind(rend, mat); rend.shadowCastingMode = ShadowCastingMode.Off; rend.receiveShadows = false; rend.maxParticleSize = 6f;
        go.SetActive(true); return ps;
    }

    private static void HideRenderers(Missile missile)
    { Renderer[] rs = missile.GetComponentsInChildren<Renderer>(true); for (int i = 0; i < rs.Length; i++) if (rs[i] != null) rs[i].enabled = false; }

    private static void EnsureSpacePrefabs()
    {
        if (bundleChecked) return; bundleChecked = true;
        AssetBundle bundle = AssetStore.Bundle(SpaceBundleName, 32 << 20); if (bundle == null) return;
        rodPenetratorPrefab = bundle.LoadAsset<GameObject>("Rod_Penetrator"); if (rodPenetratorPrefab != null) AssetStore.UseGameShaders(rodPenetratorPrefab);
        rodSpikePrefab = bundle.LoadAsset<GameObject>("Rod_CraterSpike"); if (rodSpikePrefab != null) AssetStore.UseGameShaders(rodSpikePrefab);
    }

    private enum Under { Nothing, Ground, Sea }

    // How far above the ground a round still marks it, and a smoke shell (it bursts at 450 m) still lays its screen.
    private const float ImpactReachM = 80f, ScreenReachM = 900f;

    internal static bool ScreenForms(Vector3 burst) => Below(burst, ScreenReachM, out _, out _) != Under.Nothing;

    /// <summary>What lies within reach under a burst. A round shot down on its way has nothing there and marks nothing.</summary>
    private static Under Below(Vector3 world, float reachM, out Vector3 at, out Vector3 normal)
    {
        normal = Vector3.up;
        float seaY = Datum.LocalSeaY;
        if (Physics.Raycast(world + Vector3.up * 250f, Vector3.down, out RaycastHit hit, 250f + reachM, PhysicsLayers.StaticsMask) && hit.point.y > seaY)
        {
            at = hit.point;
            normal = hit.normal;
            return Under.Ground;
        }
        bool sea = world.y - seaY <= reachM;
        at = sea ? new Vector3(world.x, seaY, world.z) : world;
        return sea ? Under.Sea : Under.Nothing;
    }

    private static void StampRodCrater(Vector3 ground, Vector3 normal)
    {
        EnsureSpacePrefabs();
        if (rodSpikePrefab != null && Datum.origin != null)
        {
            GameObject spike;
            if (spikes.Count < MaxCraters)
            {
                spike = UnityEngine.Object.Instantiate(rodSpikePrefab, Datum.origin, false); spike.name = "BoscaliSummer.FiresRodSpike";
                Collider[] cols = spike.GetComponentsInChildren<Collider>(true);
                for (int i = 0; i < cols.Length; i++) if (cols[i] != null) UnityEngine.Object.Destroy(cols[i]);
                AssetStore.UseGameShaders(spike); spikes.Add(spike);
            }
            else { spike = spikes[spikeHead]; spikeHead = (spikeHead + 1) % spikes.Count; }
            if (spike != null) { spike.SetActive(true); spike.transform.SetPositionAndRotation(ground - normal * 0.08f, Quaternion.FromToRotation(Vector3.up, normal) * Quaternion.AngleAxis(UnityEngine.Random.Range(0f, 360f), Vector3.up)); }
        }
        StampScorch(ground, normal, 95f, craters, ref craterHead, MaxCraters);
    }

    private static void StampScorch(Vector3 ground, Vector3 normal, float size, List<GameObject> pool, ref int head, int max)
    {
        if (Datum.origin == null || GameAssets.i == null || GameAssets.i.scorchMarkDecal == null) return;
        GameObject mark;
        if (pool.Count < max) { mark = UnityEngine.Object.Instantiate(GameAssets.i.scorchMarkDecal, Datum.origin, false); mark.name = "BoscaliSummer.FiresScorch"; pool.Add(mark); }
        else { mark = pool[head]; head = (head + 1) % pool.Count; }
        if (mark == null) return; mark.SetActive(true);
        if (!mark.TryGetComponent<DecalProjector>(out DecalProjector proj)) return;
        float depth = Mathf.Max(10f, size * 0.3f);
        mark.transform.SetPositionAndRotation(ground + normal * (depth * 0.45f), Quaternion.AngleAxis(UnityEngine.Random.Range(0f, 360f), normal) * Quaternion.LookRotation(-normal, Vector3.ProjectOnPlane(Vector3.forward, normal)));
        proj.renderingLayerMask = ~0u; proj.size = new Vector3(size, size, depth); proj.startAngleFade = 60f; proj.endAngleFade = 85f; proj.fadeFactor = 1f; proj.drawDistance = 6000f;
    }

    private static Texture2D GlowTex => glowTex != null ? glowTex : glowTex = BuildTex("FiresGlowTex");

    private static Texture2D BuildTex(string name)
    {
        const int res = 64; var t = new Texture2D(res, res, TextureFormat.RGBA32, false) { name = name, wrapMode = TextureWrapMode.Clamp };
        var px = new Color[res * res];
        for (int y = 0; y < res; y++)
            for (int x = 0; x < res; x++)
            {
                float u = (x + 0.5f) / res * 2f - 1f, v = (y + 0.5f) / res * 2f - 1f, r = Mathf.Sqrt(u * u + v * v);
                float a = (Mathf.Exp(-r * r * 5.5f) + 0.25f * Mathf.Exp(-r * 3f)) * (1f - Mathf.SmoothStep(0.75f, 1f, r));
                px[y * res + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(a));
            }
        t.SetPixels(px); t.Apply(false, true); return t;
    }

    private static Material MakeParticleMat(string name, bool additive, Texture2D tex)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (shader == null) shader = Shader.Find("Particles/Standard Unlit");
        if (shader == null) shader = Shader.Find("Sprites/Default");
        var mat = new Material(shader) { name = name };
        mat.SetOverrideTag("RenderType", "Transparent"); mat.renderQueue = (int)RenderQueue.Transparent;
        if (mat.HasProperty(ShaderIds.Surface)) mat.SetFloat(ShaderIds.Surface, 1f);
        if (mat.HasProperty(ShaderIds.Blend)) mat.SetFloat(ShaderIds.Blend, additive ? 2f : 0f);
        if (mat.HasProperty(ShaderIds.Mode)) mat.SetFloat(ShaderIds.Mode, additive ? 4f : 2f);
        if (mat.HasProperty(ShaderIds.SrcBlend)) mat.SetFloat(ShaderIds.SrcBlend, (float)BlendMode.SrcAlpha);
        if (mat.HasProperty(ShaderIds.DstBlend)) mat.SetFloat(ShaderIds.DstBlend, (float)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
        if (mat.HasProperty(ShaderIds.ZWrite)) mat.SetFloat(ShaderIds.ZWrite, 0f);
        if (mat.HasProperty(ShaderIds.Cull)) mat.SetFloat(ShaderIds.Cull, (float)CullMode.Off);
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); mat.EnableKeyword("_ALPHABLEND_ON");
        if (mat.HasProperty(ShaderIds.BaseMap)) mat.SetTexture(ShaderIds.BaseMap, tex);
        if (mat.HasProperty(ShaderIds.MainTex)) mat.SetTexture(ShaderIds.MainTex, tex);
        return mat;
    }

    private static void Drop<T>(ref T obj) where T : UnityEngine.Object { if (obj != null) UnityEngine.Object.Destroy(obj); obj = null; }
    private static T Rent<T>(List<T> active, Stack<T> free, string name) where T : Component
    { T e = free.Count > 0 ? free.Pop() : new GameObject(name).AddComponent<T>(); if (Datum.origin != null) e.transform.SetParent(Datum.origin, false); e.gameObject.SetActive(true); active.Add(e); return e; }
    private static void Recycle<T>(List<T> active, Stack<T> free, T item) where T : Component { if (item == null) return; active.Remove(item); item.gameObject.SetActive(false); free.Push(item); }
    private static void DestroyPool<T>(List<T> active, Stack<T> free) where T : Component { for (int i = 0; i < active.Count; i++) if (active[i] != null) UnityEngine.Object.Destroy(active[i].gameObject); active.Clear(); while (free.Count > 0) { T e = free.Pop(); if (e != null) UnityEngine.Object.Destroy(e.gameObject); } }
    private static void DestroyList(List<GameObject> list) { for (int i = 0; i < list.Count; i++) if (list[i] != null) UnityEngine.Object.Destroy(list[i]); list.Clear(); }
}

internal sealed class FiresTrailFx : MonoBehaviour
{
    private ParticleSystem plasma, smoke;
    private float endAt;
    private bool ending;

    public void Begin(bool isRod, bool isSmoke = false)
    {
        if (plasma == null) { plasma = FiresVisuals.CreateLayer(transform, "FiresPlasma", FiresVisuals.GlowMat, 320, 0f, 1f, 0.35f); smoke = FiresVisuals.CreateLayer(transform, "FiresSmoke", FiresVisuals.SmokeMat, 420, 0.02f, 0.6f, 2.6f); }
        ending = false; plasma.Clear(); smoke.Clear(); plasma.Play(); smoke.Play();
        var col = plasma.main; col.startColor = isRod ? new Color(1f, 0.72f, 0.28f, 1f) : isSmoke ? new Color(0.55f, 0.82f, 1f, 0.9f) : new Color(1f, 0.55f, 0.2f, 0.9f);
    }

    public void End() { if (!ending) { ending = true; endAt = Time.time + 14f; } }

    /// <summary>Both points in the map's frame (<see cref="FiresVisuals.ToSim"/>): the world shifts under a flying camera.</summary>
    public void Feed(Vector3 from, Vector3 to, bool isRod)
    {
        if (ending) return;
        float len = Vector3.Distance(from, to); if (len < 0.5f) return;
        int n = Mathf.Clamp((int)(len / (isRod ? 14f : 28f)), 1, 14);
        Color pCol = isRod ? new Color(1f, 0.78f, 0.35f, 1f) : new Color(1f, 0.58f, 0.22f, 0.9f);
        for (int i = 0; i < n; i++)
        {
            Vector3 p = Vector3.Lerp(from, to, (i + 0.5f) / n);
            plasma.Emit(new ParticleSystem.EmitParams { position = p, startSize = isRod ? 28f : 9f, startLifetime = isRod ? 0.45f : 0.28f, startColor = pCol }, 1);
            if ((i & 1) == 0) smoke.Emit(new ParticleSystem.EmitParams { position = p, velocity = UnityEngine.Random.insideUnitSphere * 2f, startSize = isRod ? 22f : 8f, startLifetime = isRod ? 12f : 6f, startColor = new Color(0.88f, 0.88f, 0.88f, 0.55f) }, 1);
        }
    }

    private void Update() { if (ending && Time.time >= endAt) FiresVisuals.Release(this); }
}

[DefaultExecutionOrder(200)]
internal sealed class FiresRodDescentFx : MonoBehaviour
{
    private static AudioClip whine;
    private GameObject rodMesh;
    private FiresTrailFx trail;
    private Light headLight;
    private AudioSource audioSource;
    private string voiceId;
    private bool loopActive, haveLast, detonated;
    private Vector3 last;

    public void Initialize(GameObject rodPrefab)
    {
        if (rodPrefab != null) { rodMesh = Instantiate(rodPrefab, transform, false); rodMesh.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.Euler(90f, 0f, 0f)); }
        trail = FiresVisuals.RentTrail(); if (trail != null) trail.Begin(true);
        headLight = FiresVisuals.MakePointLight(transform, "RodHeadLight", new Color(1f, 0.88f, 0.68f), 1000f, 45f);
        if (whine == null) whine = SfxClips.Get("rod-descent");
        voiceId = "fires-rod-" + GetInstanceID();
        audioSource = FiresVisuals.Make3dSource(gameObject, 400f, 45000f, true); audioSource.clip = whine;
        UpdateAudio();
    }

    public void MarkDetonated() { detonated = true; StopAudio(); if (rodMesh != null) rodMesh.SetActive(false); if (headLight != null) headLight.enabled = false; if (trail != null) { trail.End(); trail = null; } }
    private void LateUpdate() { if (detonated) return; UpdateAudio(); Vector3 p = FiresVisuals.ToSim(transform.position); if (trail != null && haveLast) trail.Feed(last, p, true); last = p; haveLast = true; }

    private void UpdateAudio()
    {
        Camera cam = WorldEffectCamera.Main;
        if (audioSource == null || whine == null || cam == null ||
            (cam.transform.position - transform.position).sqrMagnitude > audioSource.maxDistance * audioSource.maxDistance ||
            !AudioKit.Route(audioSource, AudioMixerKind.Effects))
        {
            StopAudio();
            return;
        }
        if (!audioSource.isPlaying && FxVoiceBus.TryStartLoop(voiceId)) { loopActive = true; audioSource.Play(); }
    }

    private void StopAudio() { if (audioSource != null) audioSource.Stop(); if (loopActive) FxVoiceBus.EndLoop(voiceId); loopActive = false; }
    private void OnDisable() => StopAudio();
    private void OnDestroy() { StopAudio(); if (rodMesh != null) Destroy(rodMesh); if (trail != null) { trail.End(); trail = null; } if (headLight != null) Destroy(headLight.gameObject); }
}

[DefaultExecutionOrder(200)]
internal sealed class FiresMissileTrailAttach : MonoBehaviour
{
    private FiresTrailFx trail;
    private Vector3 last;
    private bool haveLast, detonated;
    public void Initialize(bool smokeShell) { trail = FiresVisuals.RentTrail(); if (trail != null) trail.Begin(false, smokeShell); }
    public void MarkDetonated() { detonated = true; if (trail != null) { trail.End(); trail = null; } }
    private void LateUpdate() { if (detonated || trail == null) return; Vector3 p = FiresVisuals.ToSim(transform.position); if (haveLast) trail.Feed(last, p, false); last = p; haveLast = true; }
    private void OnDestroy() { if (trail != null) { trail.End(); trail = null; } }
}

internal sealed class FiresImpactFx : MonoBehaviour
{
    private static AudioClip rodBoom, blastBoom;
    private ParticleSystem flash, smoke;
    private Light flashLight;
    private AudioSource audioSource;
    private float born, life, flashPeak;

    private void EnsureBuilt()
    {
        if (flash != null) return;
        flash = FiresVisuals.CreateLayer(transform, "ImpactFlash", FiresVisuals.GlowMat, 32, 0.03f, 0.6f, 1.8f);
        smoke = FiresVisuals.CreateLayer(transform, "ImpactSmoke", FiresVisuals.SmokeMat, 120, 0.02f, 0.5f, 2.8f);
        flashLight = FiresVisuals.MakePointLight(transform, "ImpactLight", new Color(1f, 0.75f, 0.35f), 1200f);
        audioSource = FiresVisuals.Make3dSource(gameObject, 400f, 45000f);
    }

    public void PlayMuzzle(Vector3 pos, Vector3 dir)
    {
        EnsureBuilt(); born = Time.time; life = 4f; flashPeak = 40f;
        flashLight.range = 600f; flashLight.enabled = true; flashLight.transform.position = pos;
        flash.Clear(); smoke.Clear(); flash.Play(); smoke.Play();
        Vector3 sim = FiresVisuals.ToSim(pos);
        flash.Emit(new ParticleSystem.EmitParams { position = sim, startSize = 26f, startLifetime = 0.16f, startColor = new Color(1f, 0.85f, 0.45f, 1f) }, 1);
        for (int i = 0; i < 6; i++)
            smoke.Emit(new ParticleSystem.EmitParams { position = sim + dir * (i * 2f), velocity = dir * UnityEngine.Random.Range(12f, 28f) + UnityEngine.Random.insideUnitSphere * 3f, startSize = UnityEngine.Random.Range(8f, 16f), startLifetime = UnityEngine.Random.Range(2.2f, 3.6f), startColor = new Color(0.85f, 0.84f, 0.82f, 0.7f) }, 1);
        if (blastBoom == null) blastBoom = SfxClips.Get("sa74-blast");
        FiresVisuals.PlayOneShotAt(audioSource, blastBoom, pos, Mathf.Clamp(WorldEffectCamera.DistanceTo(pos) / 900f, 0f, 3f), 0.75f);
    }

    public void PlayImpact(Vector3 ground, Vector3 normal, bool isRod)
    {
        EnsureBuilt(); born = Time.time; life = isRod ? 22f : 12f; flashPeak = isRod ? 280f : 90f;
        flashLight.range = isRod ? 4500f : 1200f; flashLight.enabled = true; flashLight.transform.position = ground + Vector3.up * 20f;
        flash.Clear(); smoke.Clear(); flash.Play(); smoke.Play();
        try { if (SceneSingleton<BlastManager>.i != null) SceneSingleton<BlastManager>.i.AddBlast(ground.ToGlobalPosition(), isRod ? 65f : 18f); }
        catch (Exception ex) { ModLog.WarnOnce("Support.Fires.AddBlast", ex); }
        Vector3 sim = FiresVisuals.ToSim(ground + Vector3.up * 6f);
        flash.Emit(new ParticleSystem.EmitParams { position = sim, startSize = isRod ? 480f : 110f, startLifetime = isRod ? 0.45f : 0.24f, startColor = new Color(1f, 0.9f, 0.65f, 1f) }, 1);
        int puffs = isRod ? 32 : 14;
        for (int i = 0; i < puffs; i++)
        {
            Vector3 dir = (normal + UnityEngine.Random.onUnitSphere * 0.65f).normalized;
            smoke.Emit(new ParticleSystem.EmitParams { position = sim + UnityEngine.Random.insideUnitSphere * (isRod ? 28f : 10f), velocity = dir * UnityEngine.Random.Range(isRod ? 35f : 14f, isRod ? 120f : 42f), startSize = UnityEngine.Random.Range(isRod ? 55f : 18f, isRod ? 110f : 38f), startLifetime = UnityEngine.Random.Range(isRod ? 10f : 5f, isRod ? 18f : 9f), startColor = new Color(0.35f, 0.33f, 0.31f, 0.85f) }, 1);
        }
        WorldEffectCamera.Shake(ground, isRod ? 35000f : 10000f, isRod ? 0.95f : 0.35f);
        AudioClip clip = isRod ? (rodBoom != null ? rodBoom : rodBoom = SfxClips.Get("rod-impact")) : (blastBoom != null ? blastBoom : blastBoom = SfxClips.Get("sa74-blast"));
        FiresVisuals.PlayOneShotAt(audioSource, clip, ground, Mathf.Clamp(WorldEffectCamera.DistanceTo(ground) / 750f, 0f, 5f), isRod ? 1f : 0.85f);
    }

    private void Update() { float age = Time.time - born; if (age >= life) { FiresVisuals.Release(this); return; } flashLight.intensity = flashPeak * Mathf.Exp(-age * 7f); if (flashLight.intensity < 0.3f) flashLight.enabled = false; }
}

internal sealed class FiresSmokeScreenFx : MonoBehaviour
{
    private const int Plumes = 7;
    private static AudioClip crackClip, popClip;
    private ParticleSystem empArcs, smokeScreen;
    private Light empFlash;
    private AudioSource audioSource;
    private readonly Vector3[] plumeOffsets = new Vector3[Plumes];
    private GlobalPosition screenCenter;
    private float born, nextEmit, radius, standsS;

    private void EnsureBuilt()
    {
        if (smokeScreen != null) return;
        empArcs = FiresVisuals.CreateLayer(transform, "EmpArcs", FiresVisuals.GlowMat, 48, 0.05f, 0.6f, 1.4f);
        smokeScreen = FiresVisuals.CreateLayer(transform, "SmokeScreen", FiresVisuals.SmokeMat, 180, 0.015f, 0.65f, 2.2f);
        empFlash = FiresVisuals.MakePointLight(transform, "EmpFlash", new Color(0.55f, 0.82f, 1f), 6000f);
        audioSource = FiresVisuals.Make3dSource(gameObject, 600f, 50000f);
    }

    public void Begin(Vector3 burstWorld, Vector3 groundWorld, float radiusM, float seconds)
    {
        EnsureBuilt(); born = Time.time; nextEmit = 0f; standsS = seconds; radius = Mathf.Clamp(radiusM * 0.14f, 180f, 650f);
        screenCenter = groundWorld.ToGlobalPosition();
        empFlash.enabled = true; empFlash.transform.position = burstWorld;
        empArcs.Clear(); smokeScreen.Clear(); empArcs.Play(); smokeScreen.Play();
        Vector3 bSim = FiresVisuals.ToSim(burstWorld);
        empArcs.Emit(new ParticleSystem.EmitParams { position = bSim, startSize = 900f, startLifetime = 0.25f, startColor = new Color(0.75f, 0.9f, 1f, 0.9f) }, 1);
        for (int i = 0; i < 16; i++)
            empArcs.Emit(new ParticleSystem.EmitParams { position = bSim + UnityEngine.Random.insideUnitSphere * 80f, velocity = UnityEngine.Random.onUnitSphere * UnityEngine.Random.Range(40f, 150f), startSize = UnityEngine.Random.Range(24f, 60f), startLifetime = UnityEngine.Random.Range(0.25f, 0.6f), startColor = new Color(0.45f, 0.8f, 1f, 1f) }, 1);
        plumeOffsets[0] = Vector3.zero;
        for (int i = 1; i < Plumes; i++) { float a = (i - 1) * (Mathf.PI * 2f / (Plumes - 1)); plumeOffsets[i] = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * radius; }
        if (crackClip == null) crackClip = SfxClips.Get("emp-crack");
        if (popClip == null) popClip = SfxClips.Get("flare-burst-pop");
        FiresVisuals.PlayOneShotAt(audioSource, crackClip != null ? crackClip : popClip, burstWorld, 0f, 0.95f);
        WorldEffectCamera.Shake(burstWorld, 20000f, 0.45f);
    }

    private void Update()
    {
        float age = Time.time - born;
        if (age >= standsS + 4f) { FiresVisuals.Release(this); return; }
        empFlash.intensity = 220f * Mathf.Exp(-age * 9f);
        if (empFlash.intensity < 0.3f) empFlash.enabled = false;
        if (age < standsS - 5f && Time.time >= nextEmit) // the last puffs thin out as the screen's time runs out
        {
            nextEmit = Time.time + 0.45f;
            Vector3 center = screenCenter.ToLocalPosition(), drift = FiresVisuals.Wind() * 0.45f;
            for (int i = 0; i < Plumes; i++)
                smokeScreen.Emit(new ParticleSystem.EmitParams { position = FiresVisuals.ToSim(center + plumeOffsets[i] + Vector3.up * 6f), velocity = drift + new Vector3(UnityEngine.Random.Range(-3f, 3f), UnityEngine.Random.Range(4f, 9f), UnityEngine.Random.Range(-3f, 3f)), startSize = UnityEngine.Random.Range(85f, 130f), startLifetime = UnityEngine.Random.Range(6f, 9f), startColor = new Color(0.9f, 0.92f, 0.94f, 0.58f) }, 1);
        }
    }
}

internal sealed class FiresCockpitEmpFx : MonoBehaviour
{
    private static AudioClip staticClip;
    private AudioSource staticSource;
    private float endAt;

    private void Awake() { if (Time.time >= endAt) enabled = false; }

    public void Trigger(float severity)
    {
        float dur = Mathf.Clamp(3.5f * severity, 2.5f, 4.5f);
        endAt = Mathf.Max(endAt, Time.time + dur);
        enabled = true;
        VisorEvents.EmpUntil = Mathf.Max(VisorEvents.EmpUntil, endAt);
        CombatHUD hud = SceneSingleton<CombatHUD>.i; if (hud != null) hud.jamAccumulation = Mathf.Max(hud.jamAccumulation, 2.8f * severity);
        CameraStateManager csm = SceneSingleton<CameraStateManager>.i; if (csm != null) csm.ShakeCamera(0.45f * severity, 0.8f * severity);
        if (staticClip == null) staticClip = SfxClips.Get("emp-cockpit-static");
        if (staticSource == null && staticClip != null) { staticSource = gameObject.AddComponent<AudioSource>(); staticSource.clip = staticClip; staticSource.spatialBlend = 0f; staticSource.playOnAwake = false; }
        if (staticSource != null && staticClip != null && !staticSource.isPlaying)
        {
            AudioKit.Route(staticSource, AudioMixerKind.Effects);
            if (FxVoiceBus.TryOneShot(Mathf.Min(staticClip.length, dur))) { staticSource.volume = 0.65f * severity; staticSource.Play(); }
        }
    }

    private void Update()
    {
        if (Time.time < endAt) return;
        if (staticSource != null && staticSource.isPlaying) staticSource.Stop();
        enabled = false;
    }
    private void OnDisable() { if (staticSource != null && staticSource.isPlaying) staticSource.Stop(); }
}
