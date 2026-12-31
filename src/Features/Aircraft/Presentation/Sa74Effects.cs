using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.Rendering;
using UnityEngine.UI;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Settings;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Presentation;

// Multi-ring pyrocumulus smoke columns, spiraling cinders, ember beds, and annular wildfire seeding.
[DefaultExecutionOrder(1900)]
internal sealed class Sa74AftermathFx : MonoBehaviour, ISceneService
{
    private const int WildfireSeeds = 24;

    private Sa74Fallout.Site site;
    private GameObject root;
    private ParticleSystem smokeInnerSystem, smokeOuterSystem, cinderSystem, emberSystem;
    private ParticleSystemRenderer smokeInnerRenderer, smokeOuterRenderer, cinderRenderer, emberRenderer;
    private ParticleSystem.MainModule smokeInnerMain, smokeOuterMain, cinderMain, emberMain;
    private ParticleSystem.EmissionModule smokeInnerEmission, smokeOuterEmission, cinderEmission, emberEmission;
    private ParticleSystem.VelocityOverLifetimeModule smokeInnerVelocity, smokeOuterVelocity, cinderVelocity;
    private float nextUpdate;
    private bool wildfiresSeeded;

    public void ResetForScene() => Clear();

    private void Awake() => Clear();

    private void LateUpdate()
    {
        if (Datum.origin == null) return;
        Sa74Fallout.Site newest = SelectAftermathSite();
        if (!ReferenceEquals(newest, site))
        {
            Clear();
            site = newest;
        }
        if (site == null) return;

        float age = Mathf.Max(0f, Time.time - site.Started);
        if (GameAccess.IsServer() && !wildfiresSeeded && age >= Sa74Burn.StartSeconds)
        {
            wildfiresSeeded = true;
            SeedWildfires(site);
        }

        if (Application.isBatchMode) return;
        float glow = Sa74Firestorm.EmberGlow(age);
        if (glow <= 0.005f)
        {
            if (root != null) Teardown();
            return;
        }
        if (root == null && !Build(site)) return;

        float now = Time.unscaledTime;
        if (now < nextUpdate) return;
        nextUpdate = now + 0.25f;

        Vector3 localPos = site.Position.ToLocalPosition();
        localPos.y = Mathf.Max(Datum.LocalSeaY + 1f, localPos.y - site.GroundClearance + 1f);
        root.transform.position = localPos;

        float particlesScale = FxBus.Scales.Particles;
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        float ambient = level != null ? level.GetAmbientLight() * 2.5f : 1f;
        float light = Mathf.Clamp(ambient, 0.16f, 0.85f);
        Vector3 wind = level != null ? Vector3.ClampMagnitude(level.windVelocity, 16f) : Vector3.zero;

        // Distance-gate lit smoke billboards: beyond ~15 km Unity's scene fog turns dark smoke into pale blue-grey
        // polka dots over the fiery volumetric stem base, while close up over the crater we thin alpha so the
        // glowing trinitite bowl and magma fissures stay clearly readable within GPU fillrate budget.
        CameraStateManager cams = SceneSingleton<CameraStateManager>.i;
        Camera eye = cams != null && cams.mainCamera != null ? cams.mainCamera : Camera.main;
        float camDist = eye != null ? Vector3.Distance(eye.transform.position, localPos) : 8000f;
        float farSmokeFade = 1f - Scalar.SmoothStep(8500f, 14500f, camDist);
        float nearSmokeFade = Mathf.Lerp(0.42f, 1f, Scalar.SmoothStep(900f, 3400f, camDist));
        float smokeFade = farSmokeFade * nearSmokeFade;

        float flame = Sa74Firestorm.FlameFade(age);
        float fireWarm = glow * Mathf.Max(flame, 0.18f);
        float sootAlpha = Mathf.Clamp01(glow * 0.40f * smokeFade);
        float sootRate = glow * particlesScale * farSmokeFade;
        bool showSmoke = farSmokeFade > 0.01f;
        if (smokeInnerRenderer != null) smokeInnerRenderer.enabled = showSmoke;
        if (smokeOuterRenderer != null) smokeOuterRenderer.enabled = showSmoke;

        smokeInnerMain.startColor = new Color(
            0.16f * light + 0.10f * fireWarm,
            0.10f * light + 0.035f * fireWarm,
            0.075f * light,
            sootAlpha);
        smokeInnerEmission.rateOverTimeMultiplier = sootRate;
        smokeInnerVelocity.x = new ParticleSystem.MinMaxCurve(wind.x * 0.72f, wind.x * 0.72f);
        smokeInnerVelocity.z = new ParticleSystem.MinMaxCurve(wind.z * 0.72f, wind.z * 0.72f);

        smokeOuterMain.startColor = new Color(
            0.20f * light + 0.07f * fireWarm,
            0.14f * light + 0.025f * fireWarm,
            0.11f * light,
            sootAlpha * 0.85f);
        smokeOuterEmission.rateOverTimeMultiplier = sootRate;
        smokeOuterVelocity.x = new ParticleSystem.MinMaxCurve(wind.x * 0.90f, wind.x * 0.90f);
        smokeOuterVelocity.z = new ParticleSystem.MinMaxCurve(wind.z * 0.90f, wind.z * 0.90f);

        float farEmberFade = 1f - Scalar.SmoothStep(14000f, 22000f, camDist);
        bool showEmbers = farEmberFade > 0.01f;
        if (emberRenderer != null) emberRenderer.enabled = showEmbers;
        if (cinderRenderer != null) cinderRenderer.enabled = showEmbers;
        float emberStrength = glow * Mathf.Max(flame, 0.15f) * farEmberFade;
        emberMain.startColor = new Color(1f, 0.36f, 0.08f, Mathf.Clamp01(emberStrength * 0.36f));
        emberEmission.rateOverTimeMultiplier = emberStrength * particlesScale;

        float cinderStrength = glow * Mathf.Max(flame, 0.10f) * farEmberFade;
        cinderMain.startColor = new Color(1f, 0.58f, 0.14f, Mathf.Clamp01(cinderStrength * 0.82f));
        cinderEmission.rateOverTimeMultiplier = cinderStrength * particlesScale;
        cinderVelocity.x = new ParticleSystem.MinMaxCurve(wind.x * 0.65f, wind.x * 0.65f);
        cinderVelocity.z = new ParticleSystem.MinMaxCurve(wind.z * 0.65f, wind.z * 0.65f);
    }

    private static Sa74Fallout.Site SelectAftermathSite()
    {
        List<Sa74Fallout.Site> sites = Sa74Fallout.Sites;
        for (int i = sites.Count - 1; i >= 0; i--)
        {
            Sa74Fallout.Site candidate = sites[i];
            if (candidate != null && !candidate.IsWaterBurst) return candidate;
        }
        return sites.Count > 0 ? sites[sites.Count - 1] : null;
    }

    private static void SeedWildfires(Sa74Fallout.Site target)
    {
        if (target.IsWaterBurst || !MissionProfile.AllowsModule("fire-and-destruction") || WorldFireService.Active == null)
            return;
        Vector3 localCenter = target.Position.ToLocalPosition();
        if (localCenter.y - target.GroundClearance <= Datum.LocalSeaY + 1f) return;

        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        MapSettings map = level != null ? level.LoadedMapSettings : null;
        Vector2 span = map != null ? map.MapSize : TheaterFrame.Resolve();
        float burnReach = Sa74Burn.Reach(span.x, span.y, target.YieldKilotons);
        float thermalReach = Sa74BlastShape.ZoneRadii(target.YieldKilotons, target.BurstHeightM).Thermal3rdDeg;
        float maxReach = Mathf.Min(Mathf.Max(burnReach, thermalReach * 0.65f), Sa74Burn.MaxRadius);
        float reach = Sa74Burn.EffectiveRadius(maxReach, Sa74Fallout.ShockRadius, target.GroundClearance);
        if (reach <= 1f) return;

        float craterFloor = Sa74BlastShape.ZoneRadii(target.YieldKilotons, target.BurstHeightM).Crater * 0.72f;
        float minR = Mathf.Max(Mathf.Min(Sa74Fallout.CraterRadius * 0.55f, reach * 0.14f), Mathf.Min(craterFloor, reach * 0.35f));
        float maxR = reach * 0.88f;
        if (maxR <= minR) return;

        // 3 concentric annular rings (8 seeds per ring) around ground zero.
        const int rings = 3;
        const int perRing = WildfireSeeds / rings;
        for (int i = 0; i < WildfireSeeds; i++)
        {
            int ring = i / perRing;
            int slot = i % perRing;
            uint seed = unchecked(target.Id * 7919u + (uint)i * 104729u + 5741u);
            float ringMin = Mathf.Lerp(minR, maxR, (float)ring / rings);
            float ringMax = Mathf.Lerp(minR, maxR, (float)(ring + 1) / rings);
            float distance = Mathf.Lerp(ringMin, ringMax, Sa74Firestorm.Hash(seed));
            float angle = (slot + Sa74Firestorm.Hash(seed + 7u)) * (Mathf.PI * 2f / perRing) + ring * 0.39f;
            Vector3 probe = localCenter + new Vector3(Mathf.Cos(angle) * distance, 0f, Mathf.Sin(angle) * distance);
            WorldFireService.TryIgnite(probe.ToGlobalPosition());
        }
    }

    private bool Build(Sa74Fallout.Site target)
    {
        if (target.IsWaterBurst) return false;
        Material smokeMat = SmokeFx.Puff;
        Material glowMat = GlowFx.Glow;
        if (smokeMat == null || glowMat == null) return false;

        Vector3 localAt = target.Position.ToLocalPosition();
        if (localAt.y - target.GroundClearance <= Datum.LocalSeaY + 1f) return false;
        if (Sa74FalloutTerrain.TrySampleGround(localAt, out float groundY, out bool isWater) && !isWater)
            localAt.y = groundY + 1f;

        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        MapSettings map = level != null ? level.LoadedMapSettings : null;
        Vector2 span = map != null ? map.MapSize : TheaterFrame.Resolve();
        float burnReach = Sa74Burn.Reach(span.x, span.y, target.YieldKilotons);
        float zone = Mathf.Clamp(Sa74Burn.EffectiveRadius(burnReach, Sa74Fallout.ShockRadius, target.GroundClearance), 500f, 14000f);

        float craterLip = Sa74BlastShape.ZoneRadii(target.YieldKilotons, target.BurstHeightM).Crater;
        float innerRingRadius = Mathf.Clamp(Mathf.Max(craterLip * 1.45f, zone * 0.36f), 900f, zone * 0.60f);
        float outerRingRadius = Mathf.Clamp(Mathf.Max(innerRingRadius * 1.55f, zone * 0.68f), 1600f, 12500f);

        root = new GameObject("SA-74N aftermath fx / " + target.Id);
        root.transform.SetParent(Datum.origin, false);
        root.transform.position = localAt;

        // Annular pyrocumulus rings keep an open caldera window over the glowing trinitite crater/magma fissures
        // and cap maxParticleSize tightly to prevent fullscreen billboard overdraw near ground zero.
        smokeInnerSystem = CreateEmitter("PyrocumulusInner", smokeMat, 48, 5.5f, innerRingRadius, 0.22f,
            new ParticleSystem.MinMaxCurve(14f, 24f), new ParticleSystem.MinMaxCurve(140f, 280f), 18f, 0.22f, 0f, 0f);
        smokeInnerRenderer = smokeInnerSystem.GetComponent<ParticleSystemRenderer>();
        smokeInnerMain = smokeInnerSystem.main;
        smokeInnerEmission = smokeInnerSystem.emission;
        smokeInnerVelocity = InitVelocityTwoConstants(smokeInnerSystem);
        smokeInnerVelocity.y = new ParticleSystem.MinMaxCurve(18f, 40f);

        smokeOuterSystem = CreateEmitter("PyrocumulusOuter", smokeMat, 64, 6.5f, outerRingRadius, 0.28f,
            new ParticleSystem.MinMaxCurve(16f, 28f), new ParticleSystem.MinMaxCurve(160f, 320f), 12f, 0.20f, 0f, 0f);
        smokeOuterRenderer = smokeOuterSystem.GetComponent<ParticleSystemRenderer>();
        smokeOuterMain = smokeOuterSystem.main;
        smokeOuterEmission = smokeOuterSystem.emission;
        smokeOuterVelocity = InitVelocityTwoConstants(smokeOuterSystem);
        smokeOuterVelocity.y = new ParticleSystem.MinMaxCurve(12f, 28f);

        cinderSystem = CreateEmitter("SpiralingCinders", glowMat, 110, 16f, Mathf.Max(craterLip * 1.35f, zone * 0.45f), 0.55f,
            new ParticleSystem.MinMaxCurve(5f, 10f), new ParticleSystem.MinMaxCurve(12f, 34f), 14f, 0.038f, 14f, 0.28f);
        cinderRenderer = cinderSystem.GetComponent<ParticleSystemRenderer>();
        cinderMain = cinderSystem.main;
        cinderEmission = cinderSystem.emission;
        cinderVelocity = InitVelocityTwoConstants(cinderSystem);
        cinderVelocity.y = new ParticleSystem.MinMaxCurve(14f, 30f);
        cinderVelocity.orbitalY = new ParticleSystem.MinMaxCurve(0.22f, 0.48f);

        emberSystem = CreateEmitter("EmberGlow", glowMat, 40, 7f, Mathf.Max(craterLip * 1.25f, zone * 0.44f), 0.34f,
            new ParticleSystem.MinMaxCurve(4f, 7f), new ParticleSystem.MinMaxCurve(45f, 110f), 3f, 0.14f, 0f, 0f);
        emberRenderer = emberSystem.GetComponent<ParticleSystemRenderer>();
        emberMain = emberSystem.main;
        emberEmission = emberSystem.emission;
        var emberVel = InitVelocityTwoConstants(emberSystem);
        emberVel.y = new ParticleSystem.MinMaxCurve(2f, 6f);

        nextUpdate = 0f;
        return true;
    }

    private static ParticleSystem.VelocityOverLifetimeModule InitVelocityTwoConstants(ParticleSystem ps)
    {
        var vel = ps.velocityOverLifetime;
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.World;
        var zero = new ParticleSystem.MinMaxCurve(0f, 0f);
        vel.x = zero;
        vel.y = zero;
        vel.z = zero;
        vel.orbitalX = zero;
        vel.orbitalY = zero;
        vel.orbitalZ = zero;
        vel.radial = zero;
        return vel;
    }

    private ParticleSystem CreateEmitter(string name, Material material, int maxParticles, float rate, float radius, float radiusThickness,
        ParticleSystem.MinMaxCurve lifetime, ParticleSystem.MinMaxCurve size, float speedY, float maxSize, float noiseStrength, float noiseFreq)
    {
        var host = new GameObject(name);
        host.transform.SetParent(root.transform, false);
        host.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);

        ParticleSystem ps = host.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.playOnAwake = false;
        main.loop = true;
        main.startLifetime = lifetime;
        main.startSpeed = speedY;
        main.startSize = size;
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.maxParticles = maxParticles;
        main.simulationSpace = ParticleSystemSimulationSpace.Custom;
        main.customSimulationSpace = Datum.origin;
        main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;

        var emission = ps.emission;
        emission.enabled = true;
        emission.rateOverTime = rate;

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = radius;
        shape.radiusThickness = radiusThickness;

        if (noiseStrength > 0f)
        {
            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = noiseStrength;
            noise.frequency = noiseFreq;
            noise.scrollSpeed = 0.45f;
            noise.octaveCount = 2;
        }

        var fade = ps.colorOverLifetime;
        fade.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(1f, 0.16f),
                new GradientAlphaKey(0.8f, 0.7f),
                new GradientAlphaKey(0f, 1f)
            });
        fade.color = gradient;

        var renderer = ps.GetComponent<ParticleSystemRenderer>();
        SmokeFx.Bind(renderer, material);
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.alignment = ParticleSystemRenderSpace.View;
        renderer.maxParticleSize = maxSize;

        ps.Play();
        return ps;
    }

    private void Teardown()
    {
        if (root != null) Destroy(root);
        root = null;
        smokeInnerSystem = smokeOuterSystem = cinderSystem = emberSystem = null;
        smokeInnerRenderer = smokeOuterRenderer = cinderRenderer = emberRenderer = null;
    }

    private void Clear()
    {
        Teardown();
        site = null;
        wildfiresSeeded = false;
        nextUpdate = 0f;
    }

    private void OnDestroy() => Clear();
}


/// <summary>
/// Plays the full SA-74N Flashback sensory &amp; audio experience: siren, launch, stage separation, re-entry roar,
/// speed-of-light EMP/cockpit brownout + pre-shock acoustic vacuum duck, seismic precursor, distance-delayed blast,
/// cockpit shock foley, negative-phase reverse wind, valley echo, trauma-squared camera shake across all camera modes,
/// retinal glare/afterimage overlay, and post-nuke Poisson Geiger + directional firestorm + nuclear-winter ambience.
/// </summary>
[DefaultExecutionOrder(1950)]
internal sealed class Sa74BlastAudio : MonoBehaviour, ISceneService
{
    private const int MaximumVoices = 20, MaximumPending = 32, MaxReentryLoops = 4, GeigerClickPoolSize = 3;
    private const float MaximumDistance = 160000f;
    private static readonly float MaximumArrivalAge = Sa74BlastShape.ArrivalSeconds(MaximumDistance, Sa74BlastShape.DefaultYieldKt) + 30f;

    private static Sa74BlastAudio instance;
    private readonly AudioSource[] sources = new AudioSource[MaximumVoices];
    private readonly AudioLowPassFilter[] filters = new AudioLowPassFilter[MaximumVoices];
    private readonly HashSet<uint> seen = new HashSet<uint>();
    private readonly List<Arrival> arrivals = new List<Arrival>();
    private readonly Dictionary<uint, ReentryVoice> reentryVoices = new Dictionary<uint, ReentryVoice>();
    private readonly List<uint> staleReentryKeys = new List<uint>();

    // The game's own nuclear thump and rumble, taken from the donor blast the first time it spawns (Sa74NativeBlastAudioPatch)
    // and layered under the synthesized blast: it is the sound players already know, pitched down for a bigger yield.
    private const float NativeWaveGain = 0.55f, NativeRumbleGain = 0.42f, NativeWavePitch = 0.8f, NativeRumblePitch = 0.85f;

    // Camera trauma & reversible render-time camera shake (works in cockpit, orbit, chase, free & cinematic views).
    private readonly Sa74CameraTrauma cameraTrauma = new Sa74CameraTrauma();
    private readonly CockpitCameraOffset cameraOffset = new CockpitCameraOffset();
    private Quaternion activeShakeRotation = Quaternion.identity;
    private Camera activeShakeCamera;
    private bool hasActiveShake;
    private bool renderHooked;

    // Lazy cached accessibility config entries from Immersion section.
    private ConfigEntry<float> cfgShakeStrength;
    private ConfigEntry<bool> cfgComfortMotion;
    private bool settingsResolved;

    // Non-destructive pre-shock acoustic vacuum ducking on AudioMixer (never mutates PlayerPrefs).
    private AudioMixer duckedMixer;
    private float currentDuckGain = 1f;
    private bool mixerDuckApplied;

    // Cockpit EMP static burst & resync cue state.
    private AudioSource empStaticSource;
    private AudioLowPassFilter empStaticFilter;
    private AudioClip clipEmpStatic, clipHullThud, clipAirframeCreak;
    private readonly AudioClip[] clipHarnessCreaks = new AudioClip[3];
    private readonly AudioClip[] clipPilotGasps = new AudioClip[2];
    private float empStaticEndAt;

    // Retinal glare, anamorphic canopy-glass optical flare + complementary cone-bleach afterimage overlay (lazy).
    private GameObject retinalCanvasGo;
    private RawImage glareImage;
    private RawImage flareImage;
    private RectTransform flareRect;
    private Texture2D flareTex;
    private RawImage afterimageImage;
    private RectTransform afterimageRect;
    private Texture2D afterimageTex;
    private Vector2 burnViewportUv = new Vector2(0.5f, 0.55f);
    private float burnPeakStrength;
    private uint burnSiteId;

    // Post-nuke ambient beds (Poisson Geiger clicks + saturation bed, directional firestorm, nuclear-winter wind).
    private readonly AudioClip[] clipGeigerClicks = new AudioClip[4];
    private readonly AudioSource[] geigerClickVoices = new AudioSource[GeigerClickPoolSize];
    private int geigerVoiceCursor;
    private int lastGeigerTake = -1;
    private uint geigerRng = 0x5A747401u;
    private float geigerNextClickIn;
    private AudioClip clipGeigerSat, clipFirestorm, clipAftermath;
    private AudioSource geigerSatSource, firestormSource, aftermathSource;
    private AudioLowPassFilter firestormFilter, aftermathFilter;
    private bool geigerSatLoopActive, firestormLoopActive, aftermathLoopActive;
    private float nextGroundSampleAt;
    private float cachedGroundY;
    private bool hasCachedGroundY;

    private GameObject audioRoot;
    private AudioClip clipNear, clipFar, clipEmp, clipReverseWind, clipLaunch, clipStageSep, clipSiren, clipReentry;
    private AudioClip clipNativeWave, clipNativeRumble;
    private bool audioInitialized;
    private uint epoch;

    private sealed class Arrival
    {
        internal Sa74Fallout.Site Site;
        internal float LastAge;
        internal bool EmpPlayed;
        internal bool SeismicTriggered;
        internal bool BlastTriggered;
        internal bool ReverseWindTriggered;
        internal bool EchoTriggered;
        internal bool Resolved;
        internal int VoiceSeismic = -1;
        internal int VoiceNear = -1;
        internal int VoiceFar = -1;
        internal int VoiceWind = -1;
        internal int VoiceEcho = -1;
        internal int VoiceNativeWave = -1;
        internal int VoiceNativeRumble = -1;
        internal float CachedShakeScale;
    }

    private sealed class ReentryVoice
    {
        internal GameObject Host;
        internal AudioSource Source;
        internal AudioLowPassFilter Filter;
        internal string LoopId;
        internal float LastTouched;
    }

    internal static bool OwnsNativeAudio => instance != null && (instance.clipNear != null || instance.clipFar != null);

    private void Awake()
    {
        instance = this;
        epoch = Sa74Fallout.Epoch;
        if (Application.isBatchMode) return;
        EnsureAudio();
        HookCameraRender();
    }

    private void OnEnable()
    {
        if (!Application.isBatchMode) HookCameraRender();
    }

    private void OnDisable()
    {
        UnhookCameraRender();
        RestoreMixerDuck();
    }

    private void HookCameraRender()
    {
        if (renderHooked) return;
        RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
        RenderPipelineManager.endCameraRendering += OnEndCameraRendering;
        renderHooked = true;
    }

    private void UnhookCameraRender()
    {
        if (!renderHooked) return;
        RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
        RenderPipelineManager.endCameraRendering -= OnEndCameraRendering;
        renderHooked = false;
        cameraOffset.Remove();
    }

    private void OnBeginCameraRendering(ScriptableRenderContext context, Camera cam)
    {
        if (!hasActiveShake || cam == null || cam != activeShakeCamera) return;
        cameraOffset.Apply(cam.transform, activeShakeRotation);
    }

    private void OnEndCameraRendering(ScriptableRenderContext context, Camera cam)
    {
        if (cameraOffset.IsApplied) cameraOffset.Remove();
    }

    internal static void Observe(Sa74Fallout.Site site, bool fresh)
    {
        Sa74BlastAudio owner = instance;
        if (owner == null || Application.isBatchMode || site == null) return;
        if (owner.epoch != Sa74Fallout.Epoch) owner.ResetForScene();
        if (!owner.seen.Add(site.Id)) return;
        float age = Mathf.Max(0f, Time.time - site.Started);
        if (!fresh || age > 2f) return;
        owner.EnsureAudio();
        owner.arrivals.RemoveAll(a => a.Resolved && !HasActiveVoice(a));
        if (owner.arrivals.Count >= MaximumPending) return;
        var arrival = new Arrival { Site = site, LastAge = age };
        owner.arrivals.Add(arrival);
        owner.TryPlayEmp(arrival);
    }

    internal static float ArrivalSeconds(float distance, float yieldKt = Sa74BlastShape.DefaultYieldKt) =>
        Sa74BlastShape.ArrivalSeconds(distance, yieldKt);

    // Matched by clip name so a game update that reorders the arrays, or adds variants (water bursts use WaterNuke*),
    // cannot swap the layers.
    internal static void OfferNativeClips(ExplosionAudio.ExplosionSound[] sounds)
    {
        Sa74BlastAudio owner = instance;
        if (owner == null || sounds == null) return;
        foreach (ExplosionAudio.ExplosionSound sound in sounds)
        {
            if (sound == null || sound.clips == null) continue;
            foreach (AudioClip clip in sound.clips)
            {
                if (clip == null) continue;
                if (clip.name.IndexOf("innards", StringComparison.OrdinalIgnoreCase) >= 0) owner.clipNativeRumble = clip;
                else if (clip.name.IndexOf("nuke_wave", StringComparison.OrdinalIgnoreCase) >= 0) owner.clipNativeWave = clip;
            }
        }
    }

    internal static void PlayLaunchCue(Vector3 localPos)
    {
        Sa74BlastAudio owner = instance;
        if (owner == null || Application.isBatchMode) return;
        owner.EnsureAudio();
        if (owner.clipLaunch == null || !TryGetAudioContext(out Camera cam, out bool cockpit, out AudioMixerGroup mixer, out _)) return;
        Vector3 dir = localPos - cam.transform.position;
        float dist = dir.magnitude;
        if (dist > 85000f) return;
        float gain = 1f / Mathf.Sqrt(1f + (dist / 16000f) * (dist / 16000f));
        if (cockpit) gain *= 0.72f;
        if (gain <= 0.015f || !FxVoiceBus.TryOneShot(12f)) return;
        owner.PlayOneShotOnPool(owner.clipLaunch, mixer, gain, 1f, Pan(cam, dir, dist),
            Cutoff(dist, cockpit, 14000f, 2200f));
    }

    internal static void PlayStageSepCue(Vector3 localPos)
    {
        Sa74BlastAudio owner = instance;
        if (owner == null || Application.isBatchMode) return;
        owner.EnsureAudio();
        if (owner.clipStageSep == null || !TryGetAudioContext(out Camera cam, out bool cockpit, out AudioMixerGroup mixer, out _)) return;
        Vector3 dir = localPos - cam.transform.position;
        float dist = dir.magnitude;
        if (dist > 95000f) return;
        float gain = 0.85f / Mathf.Sqrt(1f + (dist / 26000f) * (dist / 26000f));
        if (cockpit) gain *= 0.72f;
        if (gain <= 0.015f || !FxVoiceBus.TryOneShot(3.5f)) return;
        owner.PlayOneShotOnPool(owner.clipStageSep, mixer, gain, 1f, Pan(cam, dir, dist),
            Cutoff(dist, cockpit, 12000f, 2200f));
    }

    internal static void PlaySirenAlert()
    {
        Sa74BlastAudio owner = instance;
        if (owner == null || Application.isBatchMode) return;
        owner.EnsureAudio();
        if (owner.clipSiren == null || !TryGetAudioContext(out _, out bool cockpit, out AudioMixerGroup mixer, out _)) return;
        if (!FxVoiceBus.TryOneShot(8f)) return;
        owner.PlayOneShotOnPool(owner.clipSiren, mixer, cockpit ? 0.36f : 0.44f, 1f, 0f, cockpit ? 2600f : 12000f);
    }

    internal static void UpdateReentryCue(uint launchId, Vector3 localPos, float plasma01)
    {
        Sa74BlastAudio owner = instance;
        if (owner == null || Application.isBatchMode || launchId == 0u) return;
        owner.EnsureAudio();
        if (owner.clipReentry == null) return;
        if (plasma01 <= 0.02f)
        {
            StopReentryCue(launchId);
            return;
        }
        if (!TryGetAudioContext(out Camera cam, out bool cockpit, out AudioMixerGroup mixer, out _)) return;
        Vector3 dir = localPos - cam.transform.position;
        float dist = dir.magnitude;
        float distGain = 1f / Mathf.Sqrt(1f + (dist / 22000f) * (dist / 22000f));
        float gain = Mathf.Clamp01(plasma01) * distGain * (cockpit ? 0.68f : 0.92f);
        if (gain <= 0.015f || dist > 95000f)
        {
            if (owner.reentryVoices.TryGetValue(launchId, out ReentryVoice existing) && existing.Source != null && existing.Source.isPlaying)
                existing.Source.volume = 0f;
            return;
        }

        if (!owner.reentryVoices.TryGetValue(launchId, out ReentryVoice voice))
        {
            if (owner.reentryVoices.Count >= MaxReentryLoops) return;
            string loopId = "sa74-reentry-" + launchId;
            if (!FxVoiceBus.TryStartLoop(loopId)) return;
            var host = new GameObject("ReentryRoar_" + launchId);
            host.transform.SetParent(owner.audioRoot.transform, false);
            AudioSource src = host.AddComponent<AudioSource>();
            src.clip = owner.clipReentry;
            src.loop = true;
            src.playOnAwake = false;
            src.spatialBlend = 0f;
            src.dopplerLevel = 0f;
            src.reverbZoneMix = 0f;
            src.priority = 35;
            AudioLowPassFilter lpf = host.AddComponent<AudioLowPassFilter>();
            voice = new ReentryVoice { Host = host, Source = src, Filter = lpf, LoopId = loopId };
            owner.reentryVoices[launchId] = voice;
        }

        voice.LastTouched = Time.unscaledTime;
        voice.Source.outputAudioMixerGroup = mixer;
        voice.Source.volume = gain;
        voice.Source.pitch = 0.86f + 0.34f * Mathf.Clamp01(plasma01);
        voice.Source.panStereo = Pan(cam, dir, dist);
        voice.Filter.cutoffFrequency = Cutoff(dist, cockpit, 12000f, 2200f);
        if (!voice.Source.isPlaying) voice.Source.Play();
    }

    internal static void StopReentryCue(uint launchId)
    {
        Sa74BlastAudio owner = instance;
        if (owner == null || launchId == 0u) return;
        if (!owner.reentryVoices.TryGetValue(launchId, out ReentryVoice voice)) return;
        owner.reentryVoices.Remove(launchId);
        ReleaseReentryVoice(voice);
    }

    private static void ReleaseReentryVoice(ReentryVoice voice)
    {
        if (voice == null) return;
        FxVoiceBus.EndLoop(voice.LoopId);
        if (voice.Source != null) voice.Source.Stop();
        if (voice.Host != null) Destroy(voice.Host);
    }

    private void EnsureAudio()
    {
        if (audioInitialized) return;
        audioInitialized = true;
        clipNear = SfxClips.Get("sa74-blast");
        clipFar = SfxClips.Get("sa74-blast-far");
        clipEmp = SfxClips.Get("sa74-emp-flash");
        clipReverseWind = SfxClips.Get("sa74-reverse-wind");
        clipLaunch = SfxClips.Get("sa74-silo-launch");
        clipStageSep = SfxClips.Get("sa74-stage-sep");
        clipSiren = SfxClips.Get("sa74-siren-alert");
        clipReentry = SfxClips.Get("sa74-reentry-roar");
        clipFirestorm = SfxClips.Get("sa74-firestorm");
        clipAftermath = SfxClips.Get("sa74-aftermath");
        clipGeigerSat = SfxClips.Get("sa74-geiger");
        for (int i = 0; i < clipGeigerClicks.Length; i++)
            clipGeigerClicks[i] = SfxClips.Get("sa74-geiger-" + i);

        clipEmpStatic = SfxClips.Get("emp-cockpit-static");
        clipHullThud = SfxClips.Get("hull-thud");
        clipAirframeCreak = SfxClips.Get("airframe-creak");
        for (int i = 0; i < clipHarnessCreaks.Length; i++)
            clipHarnessCreaks[i] = SfxClips.Get("harness-creak-" + i);
        for (int i = 0; i < clipPilotGasps.Length; i++)
            clipPilotGasps[i] = SfxClips.Get("pilot-gasp-" + i);

        audioRoot = new GameObject("SA-74N sensory audio");
        audioRoot.transform.SetParent(transform, false);
        for (int i = 0; i < MaximumVoices; i++)
        {
            var voice = new GameObject("PressureVoice" + i);
            voice.transform.SetParent(audioRoot.transform, false);
            AudioSource source = sources[i] = voice.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = false;
            source.spatialBlend = 0f;
            source.dopplerLevel = 0f;
            source.reverbZoneMix = 0f;
            source.priority = 20;
            source.volume = 0f;
            filters[i] = voice.AddComponent<AudioLowPassFilter>();
        }

        // Dedicated cockpit EMP static sputter voice.
        empStaticSource = CreateVoice("EmpCockpitStatic", loop: true, priority: 30, out empStaticFilter);
        if (clipEmpStatic != null) empStaticSource.clip = clipEmpStatic;

        // Dedicated 3-voice round-robin pool for overlapping real-time Poisson Geiger clicks.
        for (int i = 0; i < GeigerClickPoolSize; i++)
        {
            AudioSource src = CreateVoice("GeigerClick" + i, loop: false, priority: 42, out _);
            src.bypassEffects = true;
            geigerClickVoices[i] = src;
        }

        // Dedicated aftermath ambience loop voices.
        geigerSatSource = CreateVoice("GeigerSaturation", loop: true, priority: 44, out _);
        geigerSatSource.bypassEffects = true;
        if (clipGeigerSat != null) geigerSatSource.clip = clipGeigerSat;

        firestormSource = CreateVoice("FirestormRoar", loop: true, priority: 48, out firestormFilter);
        if (clipFirestorm != null) firestormSource.clip = clipFirestorm;

        aftermathSource = CreateVoice("NuclearWinterWind", loop: true, priority: 50, out aftermathFilter);
        if (clipAftermath != null) aftermathSource.clip = clipAftermath;
    }

    private AudioSource CreateVoice(string name, bool loop, int priority, out AudioLowPassFilter filter)
    {
        var go = new GameObject(name);
        go.transform.SetParent(audioRoot.transform, false);
        AudioSource src = go.AddComponent<AudioSource>();
        src.playOnAwake = false;
        src.loop = loop;
        src.spatialBlend = 0f;
        src.dopplerLevel = 0f;
        src.reverbZoneMix = 0f;
        src.priority = priority;
        src.volume = 0f;
        filter = go.AddComponent<AudioLowPassFilter>();
        filter.cutoffFrequency = 22000f;
        return src;
    }

    private void ResolveAccessibilitySettings()
    {
        if (settingsResolved) return;
        ClientSettingsBoard board = ClientSettingsBoard.Live;
        if (board == null) return;
        IReadOnlyList<ClientSetting> rows = board.Rows;
        for (int i = 0; i < rows.Count; i++)
        {
            ConfigEntryBase entry = rows[i]?.Entry;
            if (entry == null || entry.Definition.Section != "Immersion") continue;
            if (entry.Definition.Key == "ShakeStrength" && entry is ConfigEntry<float> f) cfgShakeStrength = f;
            else if (entry.Definition.Key == "ComfortMotionEnabled" && entry is ConfigEntry<bool> b) cfgComfortMotion = b;
        }
        if (cfgShakeStrength != null || cfgComfortMotion != null) settingsResolved = true;
    }

    private void LateUpdate()
    {
        if (Application.isBatchMode) return;
        EnsureAudio();
        if (epoch != Sa74Fallout.Epoch || (!Sa74Fallout.Active && (arrivals.Count != 0 || seen.Count != 0)))
            ResetForScene();

        float udt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);

        if (reentryVoices.Count > 0)
        {
            float now = Time.unscaledTime;
            staleReentryKeys.Clear();
            foreach (KeyValuePair<uint, ReentryVoice> pair in reentryVoices)
            {
                if (now - pair.Value.LastTouched > 1.5f) staleReentryKeys.Add(pair.Key);
            }
            for (int i = 0; i < staleReentryKeys.Count; i++) StopReentryCue(staleReentryKeys[i]);
        }

        if (!TryGetAudioContext(out Camera camera, out bool cockpit, out AudioMixerGroup effectsMixer, out AudioMixerGroup blastMixer))
        {
            RestoreMixerDuck();
            UpdateRetinalOverlay(null, false);
            SilenceAmbience(udt);
            hasActiveShake = false;
            activeShakeCamera = null;
            return;
        }

        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        float altitudeAgl = SampleAltitudeAgl(camera.transform.position);
        UpdateEmpLifecycle(cockpit);

        float targetDuck = 1f;
        if (arrivals.Count > 0)
        {
            for (int i = 0; i < arrivals.Count; i++)
            {
                Arrival arrival = arrivals[i];
                if (arrival.Resolved && !HasActiveVoice(arrival)) continue;

                float age = Mathf.Max(0f, Time.time - arrival.Site.Started);
                if (!arrival.BlastTriggered && age > MaximumArrivalAge)
                {
                    arrival.Resolved = true;
                    continue;
                }
                float delta = age - arrival.LastAge;
                arrival.LastAge = age;

                if (delta < -0.15f || delta > Mathf.Max(2.5f, Time.deltaTime * 2f + 0.5f))
                {
                    StopArrivalVoices(arrival);
                    arrival.Resolved = true;
                    continue;
                }

                Vector3 direction = arrival.Site.Position.ToLocalPosition() - camera.transform.position;
                float distance = direction.magnitude;
                float arrivalTime = ArrivalSeconds(distance, arrival.Site.YieldKilotons);
                float overpressurePsi = Sa74BlastShape.OverpressurePsi(distance, arrival.Site.YieldKilotons, arrival.Site.BurstHeightM);
                float distGain = 1f / Mathf.Sqrt(1f + (distance / 90000f) * (distance / 90000f));
                float pressureBoost = Mathf.Clamp(0.62f + Mathf.Log10(1f + Mathf.Max(0f, overpressurePsi)) * 0.28f, 0.50f, 1.25f);
                float gain = Mathf.Clamp01(distGain * pressureBoost) * (cockpit ? 0.74f : 1f);
                float pan = Pan(camera, direction, distance);
                float cutoff = Cutoff(distance, cockpit, 15000f, 2200f);

                if (!arrival.EmpPlayed && age < 1.5f) TryPlayEmp(arrival);

                // Pre-shock acoustic vacuum ducking between speed-of-light flash and speed-of-sound shock arrival.
                if (!arrival.BlastTriggered)
                {
                    float duck = Sa74AudioVacuumMath.PreShockDuckGain(age, arrivalTime, distance, arrival.Site.YieldKilotons);
                    if (duck < targetDuck) targetDuck = duck;

                    // Subtle ground-coupled seismic P-wave tremor ahead of the air shock front.
                    float seismic = Sa74AudioVacuumMath.SeismicPrecursorGain(age, distance, arrivalTime, altitudeAgl, arrival.Site.YieldKilotons);
                    if (seismic > 0.03f && clipFar != null)
                    {
                        if (!arrival.SeismicTriggered)
                        {
                            arrival.SeismicTriggered = true;
                            arrival.VoiceSeismic = StartPoolVoice(clipFar, blastMixer, seismic * 0.40f, 0.72f, pan * 0.35f, 115f);
                        }
                        cameraTrauma.AddSustainedRumble(seismic * 0.28f, udt);
                    }
                    UpdateActiveBlastVoice(ref arrival.VoiceSeismic, blastMixer, seismic * 0.40f, pan * 0.35f, 115f, null, 0f, udt);
                }

                if (!arrival.BlastTriggered && age >= arrivalTime)
                {
                    arrival.BlastTriggered = true;
                    StopVoice(ref arrival.VoiceSeismic);
                    if (distance <= MaximumDistance)
                    {
                        float farBlend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(15000f, 45000f, distance));
                        float shakeScale = Mathf.Clamp(0.32f + Mathf.Sqrt(Mathf.Max(0f, overpressurePsi)) * 0.24f, 0.2f, 2.5f) * gain;
                        arrival.CachedShakeScale = shakeScale;

                        // Reserve 1 composite one-shot token for the entire layered shockwave so Low/Med quality never drops layers.
                        bool shockGranted = FxVoiceBus.TryOneShot(24f);
                        if (shockGranted)
                        {
                            if (farBlend < 0.99f && clipNear != null)
                                arrival.VoiceNear = StartPoolVoice(clipNear, blastMixer, gain * (1f - farBlend), 1f, pan, cutoff);
                            if (farBlend > 0.01f && clipFar != null)
                                arrival.VoiceFar = StartPoolVoice(clipFar, blastMixer, gain * farBlend, 1f, pan, Mathf.Min(cutoff, 2800f));

                            if (arrival.VoiceNear >= 0 || arrival.VoiceFar >= 0)
                            {
                                if (clipNativeWave != null)
                                    arrival.VoiceNativeWave = StartPoolVoice(clipNativeWave, blastMixer, gain * NativeWaveGain, NativeWavePitch, pan,
                                        Mathf.Min(cutoff, 4200f));
                                if (clipNativeRumble != null)
                                    arrival.VoiceNativeRumble = StartPoolVoice(clipNativeRumble, blastMixer, gain * NativeRumbleGain, NativeRumblePitch,
                                        pan * 0.5f, Mathf.Min(cutoff, 2400f));
                            }
                        }

                        if (arrival.VoiceNear >= 0 || arrival.VoiceFar >= 0)
                        {
                            Vector3 unitDir = distance > 1f ? direction / distance : camera.transform.forward;
                            float rDot = Vector3.Dot(camera.transform.right, unitDir);
                            float fDot = Vector3.Dot(camera.transform.forward, unitDir);
                            float uDot = Vector3.Dot(camera.transform.up, unitDir);
                            cameraTrauma.AddShockImpact(overpressurePsi, gain, rDot, fDot, uDot);

                            if (cockpit)
                            {
                                PlayCockpitShockFoley(effectsMixer, overpressurePsi, gain, arrival.Site.Id);
                                if (cameras != null && !(cfgComfortMotion != null && cfgComfortMotion.Value))
                                {
                                    float sMul = cfgShakeStrength != null ? Mathf.Clamp(cfgShakeStrength.Value, 0f, 1.5f) : 1f;
                                    cameras.ShakeCamera(Mathf.Min(1f, 0.85f * shakeScale * sMul), Mathf.Min(0.45f, 0.18f * shakeScale * sMul));
                                }
                            }
                        }
                    }
                    else
                    {
                        arrival.Resolved = true;
                    }
                }

                float positivePhase = Mathf.Clamp(
                    Sa74BlastShape.PositivePhaseDurationSeconds(distance, arrival.Site.YieldKilotons),
                    1.5f, 18f);
                if (arrival.BlastTriggered && !arrival.ReverseWindTriggered && age >= arrivalTime + positivePhase)
                {
                    arrival.ReverseWindTriggered = true;
                    if (distance <= MaximumDistance * 0.85f && clipReverseWind != null)
                    {
                        arrival.VoiceWind = StartPoolVoice(clipReverseWind, blastMixer, gain * 0.78f, 1f, pan * 0.85f,
                            Mathf.Min(cutoff, cockpit ? 1800f : 6500f));
                        Vector3 unitDir = distance > 1f ? direction / distance : camera.transform.forward;
                        cameraTrauma.AddNegativePhaseTug(gain * 0.82f,
                            Vector3.Dot(camera.transform.right, unitDir),
                            Vector3.Dot(camera.transform.forward, unitDir));
                    }
                }

                if (arrival.BlastTriggered && !arrival.EchoTriggered && age >= arrivalTime * 1.18f + 2.4f)
                {
                    arrival.EchoTriggered = true;
                    arrival.Resolved = true;
                    AudioClip echoClip = clipFar != null ? clipFar : clipNear;
                    if (distance <= MaximumDistance && echoClip != null)
                        arrival.VoiceEcho = StartPoolVoice(echoClip, blastMixer, gain * 0.42f, 0.86f, -pan * 0.45f,
                            Mathf.Min(cutoff, cockpit ? 1100f : 1500f));
                }

                float farMix = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(15000f, 45000f, distance));
                UpdateActiveBlastVoice(ref arrival.VoiceNear, blastMixer, gain * (1f - farMix), pan, cutoff, cameras, arrival.CachedShakeScale, udt);
                UpdateActiveBlastVoice(ref arrival.VoiceFar, blastMixer, gain * farMix, pan, Mathf.Min(cutoff, 2800f), cameras, arrival.CachedShakeScale * 0.75f, udt);
                UpdateActiveBlastVoice(ref arrival.VoiceWind, blastMixer, gain * 0.78f, pan * 0.85f, Mathf.Min(cutoff, cockpit ? 1800f : 6500f),
                    cameras, arrival.CachedShakeScale * 0.45f, udt);
                UpdateActiveBlastVoice(ref arrival.VoiceEcho, blastMixer, gain * 0.42f, -pan * 0.45f, Mathf.Min(cutoff, cockpit ? 1100f : 1500f),
                    cameras, 0f, udt);
                UpdateActiveBlastVoice(ref arrival.VoiceNativeWave, blastMixer, gain * NativeWaveGain, pan, Mathf.Min(cutoff, 4200f), cameras, 0f, udt);
                UpdateActiveBlastVoice(ref arrival.VoiceNativeRumble, blastMixer, gain * NativeRumbleGain, pan * 0.5f, Mathf.Min(cutoff, 2400f),
                    cameras, 0f, udt);
            }
        }

        UpdateMixerDuck(effectsMixer, targetDuck, udt);
        UpdateCameraTrauma(camera, udt);
        UpdateRetinalOverlay(camera, cockpit);
        UpdateAftermathAmbience(camera, cockpit, altitudeAgl, effectsMixer, udt);
    }

    private void UpdateMixerDuck(AudioMixerGroup effectsMixer, float targetDuck, float udt)
    {
        AudioMixer mixer = effectsMixer != null ? effectsMixer.audioMixer : null;
        if (mixer == null)
        {
            RestoreMixerDuck();
            return;
        }
        float rate = targetDuck < currentDuckGain ? 14f : 28f;
        currentDuckGain = Mathf.Lerp(currentDuckGain, Mathf.Clamp(targetDuck, 0.15f, 1f), AvEase.DampFactor(rate, udt));

        if (currentDuckGain >= 0.996f)
        {
            currentDuckGain = 1f;
            if (mixerDuckApplied) RestoreMixerDuck();
            return;
        }

        duckedMixer = mixer;
        mixerDuckApplied = true;
        float baseEffects = AudioMixerVolume.GetPref(AudioMixerVolume.Effects);
        float baseInternal = AudioMixerVolume.GetPref(AudioMixerVolume.Internal);
        float internalDuck = Mathf.Lerp(1f, currentDuckGain, 0.42f);
        mixer.SetFloat(AudioMixerVolume.Effects, LinearToDb(baseEffects * currentDuckGain));
        mixer.SetFloat(AudioMixerVolume.Internal, LinearToDb(baseInternal * internalDuck));
    }

    private void RestoreMixerDuck()
    {
        currentDuckGain = 1f;
        if (!mixerDuckApplied) return;
        mixerDuckApplied = false;
        AudioMixer mixer = duckedMixer != null ? duckedMixer : (SoundManager.i != null && SoundManager.i.EffectsMixer != null ? SoundManager.i.EffectsMixer.audioMixer : null);
        duckedMixer = null;
        if (mixer == null) return;
        mixer.SetFloat(AudioMixerVolume.Effects, LinearToDb(AudioMixerVolume.GetPref(AudioMixerVolume.Effects)));
        mixer.SetFloat(AudioMixerVolume.Internal, LinearToDb(AudioMixerVolume.GetPref(AudioMixerVolume.Internal)));
    }

    private static float LinearToDb(float linear) =>
        Mathf.Clamp(20f * Mathf.Log10(Mathf.Max(linear, 0.0001f)), -80f, 0f);

    private void UpdateCameraTrauma(Camera camera, float udt)
    {
        if (GameplayUI.GameIsPaused)
        {
            hasActiveShake = false;
            activeShakeCamera = null;
            return;
        }
        ResolveAccessibilitySettings();
        float strength = cfgShakeStrength != null ? cfgShakeStrength.Value : 1f;
        bool comfort = cfgComfortMotion != null && cfgComfortMotion.Value;
        cameraTrauma.Step(udt, strength, comfort, out float pitch, out float yaw, out float roll);
        hasActiveShake = cameraTrauma.IsActive && (Mathf.Abs(pitch) > 0.001f || Mathf.Abs(yaw) > 0.001f || Mathf.Abs(roll) > 0.001f);
        activeShakeCamera = hasActiveShake ? camera : null;
        if (hasActiveShake) activeShakeRotation = Quaternion.Euler(pitch, yaw, roll);
    }

    private void TryPlayEmp(Arrival arrival)
    {
        arrival.EmpPlayed = true;
        if (!TryGetAudioContext(out Camera cam, out bool cockpit, out AudioMixerGroup effectsMixer, out AudioMixerGroup blastMixer)) return;
        Vector3 dir = arrival.Site.Position.ToLocalPosition() - cam.transform.position;
        float dist = dir.magnitude;
        if (dist > MaximumDistance) return;

        if (clipEmp != null)
        {
            float gain = 0.84f / Mathf.Sqrt(1f + (dist / 85000f) * (dist / 85000f));
            if (cockpit) gain *= 0.78f;
            if (gain > 0.01f && FxVoiceBus.TryOneShot(3.5f))
                PlayOneShotOnPool(clipEmp, blastMixer, gain, 1f, Pan(cam, dir, dist), Cutoff(dist, cockpit, 16000f, 3600f));
        }

        // Local cockpit/airframe EMP upset, HUD blackout/reboot trigger, cabin lighting brownout, and crisp camera jolt.
        Sa74EmpSample emp = Sa74EmpUpsetMath.Evaluate(dist, arrival.Site.YieldKilotons);
        if (emp.Severity01 <= 0.03f) return;

        cameraTrauma.AddEmpJolt(emp.Severity01);

        CameraStateManager csm = SceneSingleton<CameraStateManager>.i;
        bool playerAircraft = cockpit || (csm != null && csm.followingUnit is Aircraft ac && GameManager.GetLocalAircraft(out Aircraft own) && ac == own);
        if (!playerAircraft) return;

        float empEnd = Time.time + emp.DurationSeconds;
        VisorEvents.EmpUntil = Mathf.Max(VisorEvents.EmpUntil, empEnd);
        CombatHUD hud = SceneSingleton<CombatHUD>.i;
        if (hud != null) hud.jamAccumulation = Mathf.Max(hud.jamAccumulation, emp.JamLevel);
        CockpitLights.TriggerEmpFlicker(emp.FlickerSeconds, arrival.Site.Id);

        if (cockpit)
        {
            VisorSound.Play(VisorClip.Caution);
            if (empStaticSource != null && clipEmpStatic != null)
            {
                empStaticEndAt = Mathf.Max(empStaticEndAt, empEnd);
                empStaticSource.outputAudioMixerGroup = effectsMixer;
                empStaticSource.volume = Mathf.Clamp(0.28f + 0.34f * emp.Severity01, 0.25f, 0.62f);
                empStaticSource.pitch = 0.96f;
                if (empStaticFilter != null) empStaticFilter.cutoffFrequency = 2600f;
                if (!empStaticSource.isPlaying) empStaticSource.Play();
            }
        }
    }

    private void UpdateEmpLifecycle(bool cockpit)
    {
        if (empStaticSource != null && empStaticSource.isPlaying)
        {
            float remain = empStaticEndAt - Time.time;
            if (!cockpit || remain <= 0f)
            {
                empStaticSource.Stop();
            }
            else if (remain < 0.45f)
            {
                empStaticSource.volume = Mathf.Min(empStaticSource.volume, remain / 0.45f * 0.45f);
            }
        }
    }

    private void PlayCockpitShockFoley(AudioMixerGroup effectsMixer, float overpressurePsi, float blastGain, uint siteId)
    {
        if (overpressurePsi < 0.35f) return;
        float strength = Mathf.Clamp01(0.28f + Mathf.Log10(1f + overpressurePsi) * 0.42f) * Mathf.Clamp01(blastGain * 1.15f);
        if (strength <= 0.08f) return;

        CockpitLights.TriggerEmpFlicker(Mathf.Clamp(0.85f + overpressurePsi * 0.12f, 0.85f, 2.2f), siteId ^ 0x5A74u);
        uint seed = unchecked(siteId * 2654435761u + (uint)(Time.frameCount * 31));
        Sa74AftermathAudioMath.NextGeigerJitter(seed, out float pitch, out _);

        if (clipHullThud != null)
            StartPoolVoice(clipHullThud, effectsMixer, Mathf.Clamp01(strength * 0.82f), pitch, 0f, 3200f);
        if (clipAirframeCreak != null)
            StartPoolVoice(clipAirframeCreak, effectsMixer, Mathf.Clamp01(strength * 0.56f), 0.92f + 0.16f * ((seed & 0xFFu) / 255f), 0f, 4200f);

        AudioClip harness = clipHarnessCreaks[(int)((seed >> 8) % (uint)clipHarnessCreaks.Length)];
        if (harness != null)
            StartPoolVoice(harness, effectsMixer, Mathf.Clamp01(strength * 0.45f), pitch, 0f, 4500f);

        if (overpressurePsi >= 1.5f)
        {
            AudioClip gasp = clipPilotGasps[(int)((seed >> 16) % (uint)clipPilotGasps.Length)];
            if (gasp != null)
                StartPoolVoice(gasp, effectsMixer, Mathf.Clamp01(strength * 0.48f), 1f, 0f, 5000f);
        }
    }

    private void UpdateRetinalOverlay(Camera camera, bool cockpit)
    {
        bool suppress = camera == null || GameplayUI.GameIsPaused || DynamicMap.mapMaximized
            || (GameAccess.TryGetNightVisionState(out bool nvSelected, out bool nvg) && (nvSelected || nvg));

        if (suppress)
        {
            HideRetinalOverlay();
            return;
        }

        NuclearAtmosphereSnapshot nuke = NuclearAtmosphereState.Current;
        bool hasBurst = false;
        uint siteId = 0u;
        float age = 0f, yieldKt = Sa74BlastShape.DefaultYieldKt, fireballTempK = 0f;
        Vector3 fireballPos = Vector3.zero;

        if (nuke.Active && nuke.PrimarySiteAge >= 0f && nuke.PrimarySiteAge < 65f)
        {
            hasBurst = true;
            age = nuke.PrimarySiteAge;
            yieldKt = nuke.PrimaryYieldKt > 1f ? nuke.PrimaryYieldKt : Sa74BlastShape.DefaultYieldKt;
            fireballTempK = nuke.FireballTempK > 100f ? nuke.FireballTempK : Sa74Flash.FireballTemperatureK(age, yieldKt);
            float crownOffset = Mathf.Min(nuke.PrimaryFireballRadiusM * 0.32f, 1100f);
            fireballPos = nuke.PrimarySiteLocalPos + Vector3.up * (Mathf.Max(nuke.PrimaryFireballAltM, 250f) + crownOffset);
            List<Sa74Fallout.Site> sites = Sa74Fallout.Sites;
            siteId = sites.Count > 0 && sites[sites.Count - 1] != null ? sites[sites.Count - 1].Id : 1u;
        }
        else if (Sa74Fallout.Active)
        {
            List<Sa74Fallout.Site> sites = Sa74Fallout.Sites;
            for (int i = sites.Count - 1; i >= 0; i--)
            {
                Sa74Fallout.Site s = sites[i];
                if (s == null) continue;
                float a = Mathf.Max(0f, Time.time - s.Started);
                if (a < 65f)
                {
                    hasBurst = true;
                    siteId = s.Id;
                    age = a;
                    yieldKt = s.YieldKilotons;
                    fireballTempK = Sa74Flash.FireballTemperatureK(a, yieldKt);
                    fireballPos = s.Position.ToLocalPosition() + Vector3.up * (Mathf.Max(s.BurstHeightM, 250f) + 550f);
                    break;
                }
            }
        }

        if (!hasBurst)
        {
            burnPeakStrength = 0f;
            HideRetinalOverlay();
            return;
        }

        if (siteId != burnSiteId)
        {
            burnSiteId = siteId;
            burnPeakStrength = 0f;
            burnViewportUv = new Vector2(0.5f, 0.55f);
        }

        Vector3 toFireball = fireballPos - camera.transform.position;
        float dist = toFireball.magnitude;
        float facingDot = dist > 1f ? Vector3.Dot(camera.transform.forward, toFireball / dist) : 1f;
        bool reducedFlashes = WeatherState.ReducedFlashes != null && WeatherState.ReducedFlashes();
        Sa74RetinalSample sample = Sa74RetinalAfterimageMath.Evaluate(age, yieldKt, dist, facingDot, fireballTempK, reducedFlashes);

        Vector3 vp = camera.WorldToViewportPoint(fireballPos);
        bool inFront = vp.z > 0.5f && vp.x > -0.15f && vp.x < 1.15f && vp.y > -0.15f && vp.y < 1.15f;
        float liveCanopyMask = inFront ? Sa74RetinalAfterimageMath.CockpitCanopyMask(vp.y, cockpit) : 0f;

        // Live subtle horizontal anamorphic / canopy-glass optical flare strictly at the blazing fireball crest.
        float distNorm = dist / (68000f * Mathf.Clamp(Sa74BlastShape.YieldScale(yieldKt), 0.45f, 1.4f));
        float range = 1f / (1f + distNorm * distNorm);
        float livePulse = Mathf.Max(Sa74Flash.Dazzle(age), Mathf.Clamp01(Sa74Flash.ThermalPulse(age, yieldKt) / 0.88f) * 0.72f);
        float flareAlpha = !reducedFlashes && inFront && facingDot > 0.25f
            ? Mathf.Clamp01(livePulse * range * Scalar.SmoothStep(0.25f, 0.75f, facingDot) * liveCanopyMask * 0.22f)
            : 0f;

        if (inFront && facingDot > 0.25f && liveCanopyMask > 0.25f)
        {
            float burnDrive = Mathf.Max(Sa74Flash.Dazzle(age), Sa74Flash.ThermalPulse(age, yieldKt));
            if (burnDrive >= burnPeakStrength * 0.55f)
            {
                burnPeakStrength = Mathf.Max(burnPeakStrength, burnDrive);
                burnViewportUv = new Vector2(Mathf.Clamp(vp.x, 0.08f, 0.92f), Mathf.Clamp(vp.y, cockpit ? 0.40f : 0.08f, 0.92f));
            }
        }
        else
        {
            burnViewportUv = Vector2.Lerp(burnViewportUv, new Vector2(0.5f, cockpit ? 0.56f : 0.5f), AvEase.DampFactor(0.35f, Time.unscaledDeltaTime));
        }

        // Mask afterimage cleanly off opaque cockpit glare shield / MFD bezel; only show if a real canopy-visible burn occurred.
        float burnCanopyMask = burnPeakStrength > 0.02f ? Sa74RetinalAfterimageMath.CockpitCanopyMask(burnViewportUv.y, cockpit) : 0f;
        float glareAlpha = sample.GlareAlpha * (cockpit ? 0.82f : 1f);
        float afterAlpha = sample.AfterimageAlpha * burnCanopyMask;
        if (glareAlpha <= 0.003f && flareAlpha <= 0.003f && afterAlpha <= 0.003f)
        {
            HideRetinalOverlay();
            return;
        }

        EnsureRetinalOverlay();
        if (retinalCanvasGo == null) return;
        if (!retinalCanvasGo.activeSelf) retinalCanvasGo.SetActive(true);

        if (glareImage != null)
        {
            glareImage.enabled = glareAlpha > 0.003f;
            if (glareImage.enabled)
                glareImage.color = new Color(sample.GlareR, sample.GlareG, sample.GlareB, glareAlpha);
        }

        float minDim = Mathf.Min(Screen.width, Screen.height);
        if (flareImage != null && flareRect != null)
        {
            flareImage.enabled = flareAlpha > 0.003f;
            if (flareImage.enabled)
            {
                Vector2 flareUv = new Vector2(Mathf.Clamp(vp.x, 0.04f, 0.96f), Mathf.Clamp(vp.y, cockpit ? 0.38f : 0.04f, 0.96f));
                flareRect.anchorMin = flareUv;
                flareRect.anchorMax = flareUv;
                flareRect.anchoredPosition = Vector2.zero;
                float streakW = minDim * (0.50f + 0.55f * livePulse) * Mathf.Clamp(range * 1.15f, 0.45f, 1.15f);
                float streakH = minDim * (0.075f + 0.065f * livePulse);
                flareRect.sizeDelta = new Vector2(streakW, streakH);
                float actinic = Sa74Flash.IonHalo(age);
                flareImage.color = new Color(
                    Mathf.Lerp(1.00f, 0.84f, actinic),
                    Mathf.Lerp(0.92f, 0.94f, actinic),
                    Mathf.Lerp(0.76f, 1.00f, actinic),
                    flareAlpha);
            }
        }

        if (afterimageImage != null && afterimageRect != null)
        {
            afterimageImage.enabled = afterAlpha > 0.003f;
            if (afterimageImage.enabled)
            {
                afterimageRect.anchorMin = burnViewportUv;
                afterimageRect.anchorMax = burnViewportUv;
                afterimageRect.anchoredPosition = Vector2.zero;
                float px = minDim * sample.AfterimageScale;
                afterimageRect.sizeDelta = new Vector2(px * 1.12f, px * 0.92f);
                afterimageImage.color = new Color(sample.AfterimageR, sample.AfterimageG, sample.AfterimageB, afterAlpha);
            }
        }
    }

    private void EnsureRetinalOverlay()
    {
        if (retinalCanvasGo != null) return;
        retinalCanvasGo = new GameObject("SA-74N Retinal Overlay");
        retinalCanvasGo.transform.SetParent(transform, false);
        Canvas canvas = retinalCanvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 18;
        canvas.pixelPerfect = false;

        var glareGo = new GameObject("GlareVeil");
        glareGo.transform.SetParent(retinalCanvasGo.transform, false);
        glareImage = glareGo.AddComponent<RawImage>();
        glareImage.raycastTarget = false;
        glareImage.texture = Texture2D.whiteTexture;
        RectTransform gr = glareImage.rectTransform;
        gr.anchorMin = Vector2.zero;
        gr.anchorMax = Vector2.one;
        gr.offsetMin = Vector2.zero;
        gr.offsetMax = Vector2.zero;

        flareTex = BuildOpticalFlareTexture(128, 64);
        var flareGo = new GameObject("OpticalFlareStreak");
        flareGo.transform.SetParent(retinalCanvasGo.transform, false);
        flareImage = flareGo.AddComponent<RawImage>();
        flareImage.raycastTarget = false;
        flareImage.texture = flareTex;
        flareRect = flareImage.rectTransform;
        flareRect.pivot = new Vector2(0.5f, 0.5f);

        afterimageTex = BuildAfterimageTexture(96);
        var spotGo = new GameObject("RetinalAfterimage");
        spotGo.transform.SetParent(retinalCanvasGo.transform, false);
        afterimageImage = spotGo.AddComponent<RawImage>();
        afterimageImage.raycastTarget = false;
        afterimageImage.texture = afterimageTex;
        afterimageRect = afterimageImage.rectTransform;
        afterimageRect.pivot = new Vector2(0.5f, 0.5f);
    }

    private static Texture2D BuildOpticalFlareTexture(int width, int height)
    {
        var tex = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false)
        {
            name = "SA74OpticalFlare",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.HideAndDontSave
        };
        var pixels = new Color32[width * height];
        float invX = 2f / (width - 1);
        float invY = 2f / (height - 1);
        for (int y = 0; y < height; y++)
        {
            float dy = y * invY - 1f;
            float ay = Mathf.Abs(dy);
            for (int x = 0; x < width; x++)
            {
                float dx = x * invX - 1f;
                float ax = Mathf.Abs(dx);
                // Tight optical hotspot + delicate horizontal anamorphic / canopy-glass scatter streak.
                float r2 = dx * dx * 4.0f + dy * dy * 1.4f;
                float core = 0.85f * Mathf.Exp(-r2 * 5.2f);
                float streak = 0.62f * Mathf.Exp(-ay * ay * 32.0f) * Mathf.Exp(-ax * ax * 3.4f);
                float border = (1f - Scalar.SmoothStep(0.72f, 1.0f, ax)) * (1f - Scalar.SmoothStep(0.68f, 1.0f, ay));
                byte a = (byte)Mathf.Clamp(Mathf.RoundToInt((core + streak) * border * 255f), 0, 255);
                pixels[y * width + x] = new Color32(255, 255, 255, a);
            }
        }
        tex.SetPixels32(pixels);
        tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
        return tex;
    }

    private static Texture2D BuildAfterimageTexture(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false)
        {
            name = "SA74RetinalSpot",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.HideAndDontSave
        };
        var pixels = new Color32[size * size];
        float inv = 2f / (size - 1);
        for (int y = 0; y < size; y++)
        {
            float dy = y * inv - 1f;
            for (int x = 0; x < size; x++)
            {
                float dx = x * inv - 1f;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float ang = Mathf.Atan2(dy, dx);
                // Soft, organically feathered fovea ghost (no rigid circular bullseye edge).
                float organic = 1f + 0.14f * Mathf.Sin(ang * 3f + 0.7f) + 0.09f * Mathf.Cos(ang * 5f - 1.2f);
                float rr = r * organic;
                float fovea = Mathf.Exp(-rr * rr * 5.6f);
                float outerSoft = 0.22f * Mathf.Exp(-rr * rr * 2.2f);
                float edge = 1f - Scalar.SmoothStep(0.66f, 0.98f, r);
                byte a = (byte)Mathf.Clamp(Mathf.RoundToInt((fovea * 0.82f + outerSoft) * edge * 255f), 0, 255);
                pixels[y * size + x] = new Color32(255, 255, 255, a);
            }
        }
        tex.SetPixels32(pixels);
        tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
        return tex;
    }

    private void HideRetinalOverlay()
    {
        if (retinalCanvasGo != null && retinalCanvasGo.activeSelf)
            retinalCanvasGo.SetActive(false);
    }

    private void DestroyRetinalOverlay()
    {
        if (retinalCanvasGo != null) Destroy(retinalCanvasGo);
        retinalCanvasGo = null;
        glareImage = null;
        flareImage = null;
        flareRect = null;
        afterimageImage = null;
        afterimageRect = null;
        if (flareTex != null) Destroy(flareTex);
        flareTex = null;
        if (afterimageTex != null) Destroy(afterimageTex);
        afterimageTex = null;
        burnPeakStrength = 0f;
        burnSiteId = 0u;
    }

    private void UpdateAftermathAmbience(Camera camera, bool cockpit, float altitudeAgl, AudioMixerGroup effectsMixer, float udt)
    {
        NuclearAtmosphereSnapshot nuke = NuclearAtmosphereState.Current;
        if (!nuke.Active && !Sa74Fallout.Active)
        {
            SilenceAmbience(udt);
            return;
        }

        float rad01 = nuke.Active ? nuke.RadiationStrength : 0f;
        float localFallout01 = nuke.Active ? nuke.LocalFallout : 0f;
        float firestorm01 = nuke.Active ? nuke.Firestorm01 : 0f;
        float winter01 = nuke.Active ? nuke.Winter01 : 0f;
        float fallout01 = nuke.Active ? nuke.AshDark01 : 0f;
        Vector3 gzPos = nuke.Active ? nuke.PrimarySiteLocalPos : camera.transform.position;
        if (!nuke.Active && Sa74Fallout.Sites.Count > 0)
        {
            Sa74Fallout.Site s = Sa74Fallout.Sites[Sa74Fallout.Sites.Count - 1];
            if (s != null)
            {
                gzPos = s.Position.ToLocalPosition();
                float a = Mathf.Max(0f, Time.time - s.Started);
                firestorm01 = Sa74Flash.Firestorm(a);
                fallout01 = Sa74Flash.Fallout(a);
                winter01 = Sa74Flash.Winter(a);
            }
        }

        Vector3 toGz = gzPos - camera.transform.position;
        float distToGz = toGz.magnitude;
        float rightDot = distToGz > 1f ? Vector3.Dot(camera.transform.right, toGz / distToGz) : 0f;
        CameraStateManager csm = SceneSingleton<CameraStateManager>.i;
        float airspeed = csm != null && csm.followingUnit is Aircraft ac ? ac.speed : 0f;

        // 1. Real-time Poisson Geiger click scheduler + high-rad saturation bed.
        Sa74GeigerMix geiger = Sa74AftermathAudioMath.EvaluateGeiger(rad01, localFallout01, altitudeAgl, cockpit);
        if (geiger.ClicksPerSecond > 0.1f && !GameplayUI.GameIsPaused)
        {
            geigerNextClickIn -= udt;
            int fired = 0;
            while (geigerNextClickIn <= 0f && fired < 3)
            {
                fired++;
                geigerRng = unchecked(geigerRng * 1664525u + 1013904223u);
                int take = Sa74AftermathAudioMath.NextGeigerTake(lastGeigerTake, clipGeigerClicks.Length, geigerRng);
                lastGeigerTake = take;
                AudioClip clickClip = clipGeigerClicks[take];
                if (clickClip != null)
                {
                    Sa74AftermathAudioMath.NextGeigerJitter(geigerRng ^ 0xA5A5u, out float pMul, out float gMul);
                    AudioSource voice = geigerClickVoices[geigerVoiceCursor];
                    geigerVoiceCursor = (geigerVoiceCursor + 1) % GeigerClickPoolSize;
                    if (voice != null)
                    {
                        voice.outputAudioMixerGroup = effectsMixer;
                        voice.clip = clickClip;
                        voice.pitch = pMul;
                        voice.volume = Mathf.Clamp01(geiger.ClickGain * gMul);
                        voice.Play();
                    }
                }
                geigerRng = unchecked(geigerRng * 1664525u + 1013904223u);
                float u = Mathf.Clamp((geigerRng & 0xFFFFu) / 65536f, 0.005f, 0.999f);
                geigerNextClickIn += Mathf.Clamp(-Mathf.Log(u) / geiger.ClicksPerSecond, 0.014f, 3.5f);
            }
            if (geigerNextClickIn < 0f) geigerNextClickIn = 0.02f;
        }
        else
        {
            geigerNextClickIn = 0f;
        }

        UpdateAmbienceLoop(geigerSatSource, null, "sa74-geiger-sat", ref geigerSatLoopActive, effectsMixer,
            geiger.SaturationBedGain, geiger.SaturationPitch, 0f, 22000f, udt);

        // 2. Directional distant firestorm roar + desolate nuclear-winter wind bed.
        Sa74AmbienceMix amb = Sa74AftermathAudioMath.EvaluateAmbience(
            firestorm01, winter01, fallout01, localFallout01, distToGz, altitudeAgl, rightDot, cockpit, airspeed);

        UpdateAmbienceLoop(firestormSource, firestormFilter, "sa74-firestorm", ref firestormLoopActive, effectsMixer,
            amb.FirestormGain, 1f, amb.FirestormPan, amb.FirestormCutoffHz, udt);
        UpdateAmbienceLoop(aftermathSource, aftermathFilter, "sa74-aftermath", ref aftermathLoopActive, effectsMixer,
            amb.WinterWindGain, amb.WinterWindPitch, 0f, amb.WinterWindCutoffHz, udt);
    }

    private static void UpdateAmbienceLoop(
        AudioSource src, AudioLowPassFilter filter, string loopId, ref bool loopActive, AudioMixerGroup mixer,
        float targetGain, float pitch, float pan, float cutoffHz, float udt)
    {
        if (src == null || src.clip == null) return;
        float k = AvEase.DampFactor(3.2f, udt);
        if (targetGain > 0.004f)
        {
            if (!loopActive)
            {
                if (!FxVoiceBus.TryStartLoop(loopId)) return;
                loopActive = true;
            }
            src.outputAudioMixerGroup = mixer;
            src.pitch = pitch;
            src.panStereo = pan;
            if (filter != null) filter.cutoffFrequency = cutoffHz;
            src.volume = Mathf.Lerp(src.volume, targetGain, k);
            if (!src.isPlaying) src.Play();
        }
        else if (loopActive || src.isPlaying)
        {
            src.volume = Mathf.Lerp(src.volume, 0f, AvEase.DampFactor(5.5f, udt));
            if (src.volume <= 0.002f)
            {
                src.volume = 0f;
                src.Stop();
                if (loopActive)
                {
                    FxVoiceBus.EndLoop(loopId);
                    loopActive = false;
                }
            }
        }
    }

    private void SilenceAmbience(float udt)
    {
        UpdateAmbienceLoop(geigerSatSource, null, "sa74-geiger-sat", ref geigerSatLoopActive, null, 0f, 1f, 0f, 22000f, udt);
        UpdateAmbienceLoop(firestormSource, firestormFilter, "sa74-firestorm", ref firestormLoopActive, null, 0f, 1f, 0f, 22000f, udt);
        UpdateAmbienceLoop(aftermathSource, aftermathFilter, "sa74-aftermath", ref aftermathLoopActive, null, 0f, 1f, 0f, 22000f, udt);
    }

    private void StopAllAmbienceImmediate()
    {
        StopAmbienceVoice(geigerSatSource, "sa74-geiger-sat", ref geigerSatLoopActive);
        StopAmbienceVoice(firestormSource, "sa74-firestorm", ref firestormLoopActive);
        StopAmbienceVoice(aftermathSource, "sa74-aftermath", ref aftermathLoopActive);
        for (int i = 0; i < geigerClickVoices.Length; i++)
            if (geigerClickVoices[i] != null) geigerClickVoices[i].Stop();
        if (empStaticSource != null) empStaticSource.Stop();
        empStaticEndAt = 0f;
        geigerNextClickIn = 0f;
    }

    private static void StopAmbienceVoice(AudioSource src, string loopId, ref bool loopActive)
    {
        if (src != null)
        {
            src.volume = 0f;
            src.Stop();
        }
        if (loopActive)
        {
            FxVoiceBus.EndLoop(loopId);
            loopActive = false;
        }
    }

    private float SampleAltitudeAgl(Vector3 cameraPos)
    {
        float now = Time.unscaledTime;
        if (now >= nextGroundSampleAt)
        {
            nextGroundSampleAt = now + 0.5f;
            hasCachedGroundY = Sa74FalloutTerrain.TrySampleGround(cameraPos, out cachedGroundY, out _);
        }
        float floorY = hasCachedGroundY ? Mathf.Max(Datum.LocalSeaY, cachedGroundY) : Datum.LocalSeaY;
        return Mathf.Max(0f, cameraPos.y - floorY);
    }

    private void UpdateActiveBlastVoice(ref int voiceIndex, AudioMixerGroup mixer, float volume, float pan, float cutoff,
        CameraStateManager cameras, float shakeScale, float udt)
    {
        if (voiceIndex < 0) return;
        AudioSource src = sources[voiceIndex];
        if (src == null || !src.isPlaying)
        {
            voiceIndex = -1;
            return;
        }
        src.outputAudioMixerGroup = mixer;
        src.volume = volume;
        src.panStereo = pan;
        if (filters[voiceIndex] != null) filters[voiceIndex].cutoffFrequency = cutoff;
        if (shakeScale > 0.001f)
        {
            float decay = Mathf.Exp(-src.time / 4.2f);
            cameraTrauma.AddSustainedRumble(shakeScale * decay * 0.42f, udt);
            if (cameras != null && !(cfgComfortMotion != null && cfgComfortMotion.Value))
            {
                float sMul = cfgShakeStrength != null ? Mathf.Clamp(cfgShakeStrength.Value, 0f, 1.5f) : 1f;
                float rumble = shakeScale * decay * Time.deltaTime * sMul;
                cameras.ShakeCamera(Mathf.Min(0.45f, 2.2f * rumble), Mathf.Min(0.25f, 0.8f * rumble));
            }
        }
    }

    private int StartPoolVoice(AudioClip audioClip, AudioMixerGroup mixer, float volume, float pitch, float pan, float cutoff)
    {
        int slot = FindFreeVoice();
        if (slot < 0) return -1;
        AudioSource src = sources[slot];
        src.clip = audioClip;
        src.outputAudioMixerGroup = mixer;
        src.volume = volume;
        src.pitch = pitch;
        src.panStereo = pan;
        src.loop = false;
        if (filters[slot] != null) filters[slot].cutoffFrequency = cutoff;
        src.Play();
        return slot;
    }

    private void PlayOneShotOnPool(AudioClip audioClip, AudioMixerGroup mixer, float volume, float pitch, float pan, float cutoff)
    {
        StartPoolVoice(audioClip, mixer, volume, pitch, pan, cutoff);
    }

    private int FindFreeVoice()
    {
        for (int i = 0; i < MaximumVoices; i++)
            if (sources[i] != null && !sources[i].isPlaying) return i;
        return -1;
    }

    private static bool HasActiveVoice(Arrival a) =>
        a.VoiceSeismic >= 0 || a.VoiceNear >= 0 || a.VoiceFar >= 0 || a.VoiceWind >= 0 || a.VoiceEcho >= 0
        || a.VoiceNativeWave >= 0 || a.VoiceNativeRumble >= 0;

    private void StopArrivalVoices(Arrival a)
    {
        StopVoice(ref a.VoiceSeismic);
        StopVoice(ref a.VoiceNear);
        StopVoice(ref a.VoiceFar);
        StopVoice(ref a.VoiceWind);
        StopVoice(ref a.VoiceEcho);
        StopVoice(ref a.VoiceNativeWave);
        StopVoice(ref a.VoiceNativeRumble);
    }

    private void StopVoice(ref int index)
    {
        if (index >= 0 && sources[index] != null) sources[index].Stop();
        index = -1;
    }

    private static bool TryGetAudioContext(out Camera camera, out bool cockpit, out AudioMixerGroup effectsMixer, out AudioMixerGroup blastMixer)
    {
        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        camera = cameras != null ? cameras.mainCamera : null;
        if (camera == null) camera = Camera.main;
        cockpit = cameras != null && cameras.currentState == cameras.cockpitState;
        SoundManager sound = SoundManager.i;
        effectsMixer = sound != null ? sound.EffectsMixer : null;
        blastMixer = sound != null ? (sound.HeavyEffectsMixer != null ? sound.HeavyEffectsMixer : sound.EffectsMixer) : null;
        return camera != null && effectsMixer != null && blastMixer != null;
    }

    private static float Pan(Camera cam, Vector3 dir, float dist) =>
        dist > 1f ? Mathf.Clamp(Vector3.Dot(cam.transform.right, dir / dist) * 0.55f, -0.55f, 0.55f) : 0f;

    private static float Cutoff(float dist, bool cockpit, float clearMax, float cockpitMax) =>
        Mathf.Min(cockpit ? cockpitMax : clearMax, Mathf.Max(420f, clearMax / (1f + dist / 15000f)));

    public void ResetForScene()
    {
        for (int i = 0; i < sources.Length; i++)
        {
            if (sources[i] != null) sources[i].Stop();
        }
        foreach (ReentryVoice voice in reentryVoices.Values) ReleaseReentryVoice(voice);
        reentryVoices.Clear();
        arrivals.Clear();
        seen.Clear();
        RestoreMixerDuck();
        StopAllAmbienceImmediate();
        cameraTrauma.Reset();
        cameraOffset.Remove();
        hasActiveShake = false;
        activeShakeCamera = null;
        HideRetinalOverlay();
        burnPeakStrength = 0f;
        burnSiteId = 0u;
        hasCachedGroundY = false;
        nextGroundSampleAt = 0f;
        epoch = Sa74Fallout.Epoch;
    }

    private void OnDestroy()
    {
        UnhookCameraRender();
        ResetForScene();
        DestroyRetinalOverlay();
        if (audioRoot != null) Destroy(audioRoot);
        if (instance == this) instance = null;
    }
}
