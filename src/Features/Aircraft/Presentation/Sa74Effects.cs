using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.Rendering;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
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
        float light = Mathf.Clamp(ambient, 0.18f, 1f);
        Vector3 wind = level != null ? Vector3.ClampMagnitude(level.windVelocity, 16f) : Vector3.zero;

        float sootAlpha = Mathf.Clamp01(glow * 0.64f);
        smokeInnerMain.startColor = new Color(0.14f * light, 0.13f * light, 0.12f * light, sootAlpha);
        smokeInnerEmission.rateOverTimeMultiplier = glow * particlesScale;
        smokeInnerVelocity.x = new ParticleSystem.MinMaxCurve(wind.x * 0.72f, wind.x * 0.72f);
        smokeInnerVelocity.z = new ParticleSystem.MinMaxCurve(wind.z * 0.72f, wind.z * 0.72f);

        smokeOuterMain.startColor = new Color(0.22f * light, 0.20f * light, 0.18f * light, sootAlpha * 0.88f);
        smokeOuterEmission.rateOverTimeMultiplier = glow * particlesScale;
        smokeOuterVelocity.x = new ParticleSystem.MinMaxCurve(wind.x * 0.90f, wind.x * 0.90f);
        smokeOuterVelocity.z = new ParticleSystem.MinMaxCurve(wind.z * 0.90f, wind.z * 0.90f);

        float flame = Sa74Firestorm.FlameFade(age);
        float emberStrength = glow * Mathf.Max(flame, 0.15f);
        emberMain.startColor = new Color(1f, 0.42f, 0.10f, Mathf.Clamp01(emberStrength * 0.72f));
        emberEmission.rateOverTimeMultiplier = emberStrength * particlesScale;

        float cinderStrength = glow * Mathf.Max(flame, 0.08f);
        cinderMain.startColor = new Color(1f, 0.62f, 0.18f, Mathf.Clamp01(cinderStrength * 0.85f));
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

        root = new GameObject("SA-74N aftermath fx / " + target.Id);
        root.transform.SetParent(Datum.origin, false);
        root.transform.position = localAt;

        smokeInnerSystem = CreateEmitter("PyrocumulusInner", smokeMat, 180, 14f, zone * 0.28f, 0.55f,
            new ParticleSystem.MinMaxCurve(18f, 32f), new ParticleSystem.MinMaxCurve(340f, 740f), 22f, 0.6f, 0f, 0f);
        smokeInnerMain = smokeInnerSystem.main;
        smokeInnerEmission = smokeInnerSystem.emission;
        smokeInnerVelocity = InitVelocityTwoConstants(smokeInnerSystem);
        smokeInnerVelocity.y = new ParticleSystem.MinMaxCurve(22f, 52f);

        smokeOuterSystem = CreateEmitter("PyrocumulusOuter", smokeMat, 220, 16f, zone * 0.62f, 0.42f,
            new ParticleSystem.MinMaxCurve(22f, 38f), new ParticleSystem.MinMaxCurve(300f, 640f), 14f, 0.55f, 0f, 0f);
        smokeOuterMain = smokeOuterSystem.main;
        smokeOuterEmission = smokeOuterSystem.emission;
        smokeOuterVelocity = InitVelocityTwoConstants(smokeOuterSystem);
        smokeOuterVelocity.y = new ParticleSystem.MinMaxCurve(14f, 34f);

        cinderSystem = CreateEmitter("SpiralingCinders", glowMat, 180, 24f, zone * 0.55f, 0.75f,
            new ParticleSystem.MinMaxCurve(5f, 10f), new ParticleSystem.MinMaxCurve(26f, 68f), 14f, 0.12f, 16f, 0.28f);
        cinderMain = cinderSystem.main;
        cinderEmission = cinderSystem.emission;
        cinderVelocity = InitVelocityTwoConstants(cinderSystem);
        cinderVelocity.y = new ParticleSystem.MinMaxCurve(14f, 32f);
        cinderVelocity.orbitalY = new ParticleSystem.MinMaxCurve(0.22f, 0.48f);

        emberSystem = CreateEmitter("EmberGlow", glowMat, 120, 18f, zone * 0.5f, 0.85f,
            new ParticleSystem.MinMaxCurve(4f, 8f), new ParticleSystem.MinMaxCurve(160f, 380f), 4f, 1f, 0f, 0f);
        emberMain = emberSystem.main;
        emberEmission = emberSystem.emission;
        var emberVel = InitVelocityTwoConstants(emberSystem);
        emberVel.y = new ParticleSystem.MinMaxCurve(2f, 8f);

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
/// Plays the sound of an SA-74N Flashback nuclear strike: siren, launch, re-entry roar, then the blast, delayed by
/// distance, with echo, returning wind and camera shake.
/// </summary>
[DefaultExecutionOrder(1950)]
internal sealed class Sa74BlastAudio : MonoBehaviour, ISceneService
{
    private const int MaximumVoices = 16, MaximumPending = 32, MaxReentryLoops = 4;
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
        internal bool BlastTriggered;
        internal bool ReverseWindTriggered;
        internal bool EchoTriggered;
        internal bool Resolved;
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
        if (owner.clipLaunch == null || !TryGetAudioContext(out Camera cam, out bool cockpit, out AudioMixerGroup mixer)) return;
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
        if (owner.clipStageSep == null || !TryGetAudioContext(out Camera cam, out bool cockpit, out AudioMixerGroup mixer)) return;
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
        if (owner.clipSiren == null || !TryGetAudioContext(out _, out bool cockpit, out AudioMixerGroup mixer)) return;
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
        if (!TryGetAudioContext(out Camera cam, out bool cockpit, out AudioMixerGroup mixer)) return;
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

        audioRoot = new GameObject("SA-74N pressure arrival voices");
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
    }

    private void LateUpdate()
    {
        if (Application.isBatchMode) return;
        EnsureAudio();
        if (epoch != Sa74Fallout.Epoch || (!Sa74Fallout.Active && (arrivals.Count != 0 || seen.Count != 0)))
            ResetForScene();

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

        if (arrivals.Count == 0) return;
        if (!TryGetAudioContext(out Camera camera, out bool cockpit, out AudioMixerGroup mixer)) return;
        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;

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

            if (!arrival.BlastTriggered && age >= arrivalTime)
            {
                arrival.BlastTriggered = true;
                if (distance <= MaximumDistance)
                {
                    float farBlend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(15000f, 45000f, distance));
                    float shakeScale = Mathf.Clamp(0.32f + Mathf.Sqrt(Mathf.Max(0f, overpressurePsi)) * 0.24f, 0.2f, 2.5f) * gain;
                    arrival.CachedShakeScale = shakeScale;

                    if (farBlend < 0.99f && clipNear != null && FxVoiceBus.TryOneShot(24f))
                        arrival.VoiceNear = StartPoolVoice(clipNear, mixer, gain * (1f - farBlend), 1f, pan, cutoff);
                    if (farBlend > 0.01f && clipFar != null && FxVoiceBus.TryOneShot(24f))
                        arrival.VoiceFar = StartPoolVoice(clipFar, mixer, gain * farBlend, 1f, pan, Mathf.Min(cutoff, 2800f));

                    if (arrival.VoiceNear >= 0 || arrival.VoiceFar >= 0)
                    {
                        if (clipNativeWave != null && FxVoiceBus.TryOneShot(clipNativeWave.length / NativeWavePitch))
                            arrival.VoiceNativeWave = StartPoolVoice(clipNativeWave, mixer, gain * NativeWaveGain, NativeWavePitch, pan,
                                Mathf.Min(cutoff, 4200f));
                        if (clipNativeRumble != null && FxVoiceBus.TryOneShot(clipNativeRumble.length / NativeRumblePitch))
                            arrival.VoiceNativeRumble = StartPoolVoice(clipNativeRumble, mixer, gain * NativeRumbleGain, NativeRumblePitch,
                                pan * 0.5f, Mathf.Min(cutoff, 2400f));
                    }

                    if (cameras != null && (arrival.VoiceNear >= 0 || arrival.VoiceFar >= 0))
                        cameras.ShakeCamera(1.4f * shakeScale, 0.22f * shakeScale);
                }
                else
                {
                    arrival.Resolved = true;
                }
            }

            if (arrival.BlastTriggered && !arrival.ReverseWindTriggered && age >= arrivalTime + 5.5f)
            {
                arrival.ReverseWindTriggered = true;
                if (distance <= MaximumDistance * 0.85f && clipReverseWind != null && FxVoiceBus.TryOneShot(14f))
                    arrival.VoiceWind = StartPoolVoice(clipReverseWind, mixer, gain * 0.76f, 1f, pan * 0.85f,
                        Mathf.Min(cutoff, cockpit ? 1800f : 6500f));
            }

            if (arrival.BlastTriggered && !arrival.EchoTriggered && age >= arrivalTime * 1.18f + 2.4f)
            {
                arrival.EchoTriggered = true;
                arrival.Resolved = true;
                AudioClip echoClip = clipFar != null ? clipFar : clipNear;
                if (distance <= MaximumDistance && echoClip != null && FxVoiceBus.TryOneShot(18f))
                    arrival.VoiceEcho = StartPoolVoice(echoClip, mixer, gain * 0.42f, 0.86f, -pan * 0.45f,
                        Mathf.Min(cutoff, cockpit ? 1100f : 1500f));
            }

            float farMix = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(15000f, 45000f, distance));
            UpdateActiveBlastVoice(ref arrival.VoiceNear, mixer, gain * (1f - farMix), pan, cutoff, cameras, arrival.CachedShakeScale);
            UpdateActiveBlastVoice(ref arrival.VoiceFar, mixer, gain * farMix, pan, Mathf.Min(cutoff, 2800f), cameras, arrival.CachedShakeScale * 0.75f);
            UpdateActiveBlastVoice(ref arrival.VoiceWind, mixer, gain * 0.76f, pan * 0.85f, Mathf.Min(cutoff, cockpit ? 1800f : 6500f),
                cameras, arrival.CachedShakeScale * 0.45f);
            UpdateActiveBlastVoice(ref arrival.VoiceEcho, mixer, gain * 0.42f, -pan * 0.45f, Mathf.Min(cutoff, cockpit ? 1100f : 1500f),
                cameras, 0f);
            UpdateActiveBlastVoice(ref arrival.VoiceNativeWave, mixer, gain * NativeWaveGain, pan, Mathf.Min(cutoff, 4200f), cameras, 0f);
            UpdateActiveBlastVoice(ref arrival.VoiceNativeRumble, mixer, gain * NativeRumbleGain, pan * 0.5f, Mathf.Min(cutoff, 2400f),
                cameras, 0f);
        }
    }

    private void TryPlayEmp(Arrival arrival)
    {
        arrival.EmpPlayed = true;
        if (clipEmp == null || !TryGetAudioContext(out Camera cam, out bool cockpit, out AudioMixerGroup mixer)) return;
        Vector3 dir = arrival.Site.Position.ToLocalPosition() - cam.transform.position;
        float dist = dir.magnitude;
        if (dist > MaximumDistance) return;
        float gain = 0.78f / Mathf.Sqrt(1f + (dist / 85000f) * (dist / 85000f));
        if (cockpit) gain *= 0.72f;
        if (gain <= 0.01f || !FxVoiceBus.TryOneShot(3.5f)) return;
        PlayOneShotOnPool(clipEmp, mixer, gain, 1f, Pan(cam, dir, dist), Cutoff(dist, cockpit, 16000f, 3200f));
    }

    private void UpdateActiveBlastVoice(ref int voiceIndex, AudioMixerGroup mixer, float volume, float pan, float cutoff,
        CameraStateManager cameras, float shakeScale)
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
        if (cameras != null && shakeScale > 0.001f)
        {
            float rumble = shakeScale * Mathf.Exp(-src.time / 4.2f) * Time.deltaTime;
            cameras.ShakeCamera(4.2f * rumble, 1.5f * rumble);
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
        a.VoiceNear >= 0 || a.VoiceFar >= 0 || a.VoiceWind >= 0 || a.VoiceEcho >= 0
        || a.VoiceNativeWave >= 0 || a.VoiceNativeRumble >= 0;

    private void StopArrivalVoices(Arrival a)
    {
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

    private static bool TryGetAudioContext(out Camera camera, out bool cockpit, out AudioMixerGroup mixer)
    {
        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        camera = cameras != null ? cameras.mainCamera : null;
        if (camera == null) camera = Camera.main;
        cockpit = cameras != null && cameras.currentState == cameras.cockpitState;
        SoundManager sound = SoundManager.i;
        mixer = sound != null ? sound.EffectsMixer : null;
        return camera != null && mixer != null;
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
        epoch = Sa74Fallout.Epoch;
    }

    private void OnDestroy()
    {
        ResetForScene();
        if (audioRoot != null) Destroy(audioRoot);
        if (instance == this) instance = null;
    }
}
