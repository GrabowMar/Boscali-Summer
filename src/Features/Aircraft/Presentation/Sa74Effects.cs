using System.Collections.Generic;
using System;
using UnityEngine.Rendering;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Presentation;

// Lightweight aftermath visuals for SA-74N ground zero: native Unity ParticleSystems using shared
// SmokeFx.Puff / GlowFx.Glow materials plus one-time server wildfire handoff to WorldFireService.
[DefaultExecutionOrder(1900)]
internal sealed class Sa74AftermathFx : MonoBehaviour, ISceneService
{
    private const int WildfireSeeds = 6;

    private Sa74Fallout.Site site;
    private GameObject root;
    private ParticleSystem smokeSystem, emberSystem;
    private ParticleSystem.EmissionModule smokeEmission, emberEmission;
    private ParticleSystem.MainModule smokeMain, emberMain;
    private ParticleSystem.VelocityOverLifetimeModule smokeVelocity;
    private float nextUpdate;
    private bool wildfiresSeeded;

    public void ResetForScene() => Clear();

    private void Awake() => Clear();

    private void LateUpdate()
    {
        if (Datum.origin == null) return;
        Sa74Fallout.Site newest = Sa74Fallout.Sites.Count > 0 ? Sa74Fallout.Sites[Sa74Fallout.Sites.Count - 1] : null;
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

        root.transform.position = site.Position.ToLocalPosition();
        float particlesScale = FxBus.Scales.Particles;
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        float ambient = level != null ? level.GetAmbientLight() * 2.5f : 1f;
        float light = Mathf.Clamp(ambient, 0.22f, 1f);
        Vector3 wind = level != null ? Vector3.ClampMagnitude(level.windVelocity, 14f) : Vector3.zero;

        smokeMain.startColor = new Color(0.28f * light, 0.26f * light, 0.24f * light, Mathf.Clamp01(glow * 0.55f));
        smokeEmission.rateOverTimeMultiplier = glow * particlesScale;
        smokeVelocity.x = wind.x * 0.85f;
        smokeVelocity.z = wind.z * 0.85f;

        float emberStrength = glow * Mathf.Max(Sa74Firestorm.FlameFade(age), 0.15f);
        emberMain.startColor = new Color(1f, 0.45f, 0.12f, Mathf.Clamp01(emberStrength * 0.7f));
        emberEmission.rateOverTimeMultiplier = emberStrength * particlesScale;
    }

    private static void SeedWildfires(Sa74Fallout.Site target)
    {
        if (!MissionProfile.AllowsModule("fire-and-destruction") || WorldFireService.Active == null) return;
        Vector3 localCenter = target.Position.ToLocalPosition();
        if (localCenter.y - target.GroundClearance <= Datum.LocalSeaY + 1f) return;

        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        MapSettings map = level != null ? level.LoadedMapSettings : null;
        Vector2 span = map != null ? map.MapSize : TheaterFrame.Resolve();
        float reach = Sa74Burn.EffectiveRadius(Sa74Firestorm.Reach(span.x, span.y), Sa74Fallout.ShockRadius, target.GroundClearance);
        if (reach <= 1f) return;

        float minR = Mathf.Min(Sa74Fallout.CraterRadius * 0.6f, reach * 0.15f);
        float maxR = reach * 0.8f;
        for (int i = 0; i < WildfireSeeds && maxR > minR; i++)
        {
            uint seed = unchecked(target.Id * 7919u + (uint)i * 104729u + 5741u);
            float distance = minR + Sa74Firestorm.Hash(seed) * (maxR - minR);
            float angle = i * 2.39996323f + Sa74Firestorm.Hash(seed + 7u);
            Vector3 probe = localCenter + new Vector3(Mathf.Cos(angle) * distance, 0f, Mathf.Sin(angle) * distance);
            WorldFireService.TryIgnite(probe.ToGlobalPosition());
        }
    }

    private bool Build(Sa74Fallout.Site target)
    {
        Material smokeMat = SmokeFx.Puff;
        Material glowMat = GlowFx.Glow;
        if (smokeMat == null || glowMat == null) return false;

        Vector3 localAt = target.Position.ToLocalPosition();
        if (localAt.y - target.GroundClearance <= Datum.LocalSeaY + 1f) return false;

        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        MapSettings map = level != null ? level.LoadedMapSettings : null;
        Vector2 span = map != null ? map.MapSize : TheaterFrame.Resolve();
        float zone = Mathf.Clamp(Sa74Burn.EffectiveRadius(Sa74Firestorm.Reach(span.x, span.y), Sa74Fallout.ShockRadius, target.GroundClearance), 500f, 12000f);

        root = new GameObject("SA-74N aftermath fx / " + target.Id);
        root.transform.SetParent(Datum.origin, false);
        root.transform.position = localAt;

        smokeSystem = CreateEmitter("SmokeColumns", smokeMat, 160, 12f, zone * 0.55f,
            new ParticleSystem.MinMaxCurve(18f, 34f), new ParticleSystem.MinMaxCurve(320f, 680f), 14f, 0.55f);
        smokeMain = smokeSystem.main;
        smokeEmission = smokeSystem.emission;
        smokeVelocity = smokeSystem.velocityOverLifetime;
        smokeVelocity.enabled = true;
        smokeVelocity.space = ParticleSystemSimulationSpace.World;
        smokeVelocity.y = new ParticleSystem.MinMaxCurve(18f, 42f);

        emberSystem = CreateEmitter("EmberGlow", glowMat, 120, 18f, zone * 0.5f,
            new ParticleSystem.MinMaxCurve(4f, 8f), new ParticleSystem.MinMaxCurve(160f, 380f), 18f, 1f);
        emberMain = emberSystem.main;
        emberEmission = emberSystem.emission;
        var emberVel = emberSystem.velocityOverLifetime;
        emberVel.enabled = true;
        emberVel.space = ParticleSystemSimulationSpace.World;
        emberVel.y = new ParticleSystem.MinMaxCurve(4f, 12f);

        nextUpdate = 0f;
        return true;
    }

    private ParticleSystem CreateEmitter(string name, Material material, int maxParticles, float rate, float radius,
        ParticleSystem.MinMaxCurve lifetime, ParticleSystem.MinMaxCurve size, float speedY, float maxSize)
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

        var fade = ps.colorOverLifetime;
        fade.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(1f, 0.18f),
                new GradientAlphaKey(0.8f, 0.7f),
                new GradientAlphaKey(0f, 1f)
            });
        fade.color = gradient;

        var renderer = ps.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = material;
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
        smokeSystem = emberSystem = null;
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


[DefaultExecutionOrder(1950)]
internal sealed class Sa74BlastAudio : MonoBehaviour, ISceneService
{
    private const int MaximumVoices = 3, MaximumPending = 32;
    private const float MaximumDistance = 160000f;
    private static readonly float MaximumArrivalAge = ArrivalSeconds(MaximumDistance) + 2f;
    private static Sa74BlastAudio instance;
    private readonly AudioSource[] sources = new AudioSource[MaximumVoices];
    private readonly AudioLowPassFilter[] filters = new AudioLowPassFilter[MaximumVoices];
    private readonly HashSet<uint> seen = new HashSet<uint>();
    private readonly List<Arrival> arrivals = new List<Arrival>();
    private GameObject audioRoot;
    private AudioClip clip;
    private bool audioFailed;
    private uint epoch;

    private sealed class Arrival
    {
        internal Sa74Fallout.Site Site;
        internal float LastAge;
        internal int Voice = -1;
        internal bool Resolved;
    }

    internal static bool OwnsNativeAudio => instance != null && instance.clip != null;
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
        if (!fresh || age > 2f || owner.audioFailed) { return; }
        owner.arrivals.RemoveAll(a => a.Resolved && a.Voice < 0);
        if (owner.arrivals.Count >= MaximumPending) { return; }
        owner.arrivals.Add(new Arrival { Site = site, LastAge = age });
    }

    internal static float ArrivalSeconds(float distance) => Sa74BlastShape.ArrivalSeconds(distance);

    private void EnsureAudio()
    {
        if (clip != null || audioFailed) return;
        clip = SfxClips.Get("sa74-blast");
        if (clip == null) { audioFailed = true; return; }
        audioRoot = new GameObject("SA-74N pressure arrival voices");
        audioRoot.transform.SetParent(transform, false);
        for (int i = 0; i < MaximumVoices; i++)
        {
            var voice = new GameObject("PressureVoice" + i);
            voice.transform.SetParent(audioRoot.transform, false);
            AudioSource source = sources[i] = voice.AddComponent<AudioSource>();
            source.clip = clip; source.playOnAwake = source.loop = false;
            source.spatialBlend = source.dopplerLevel = source.reverbZoneMix = 0f;
            source.priority = 20; source.volume = 0f;
            filters[i] = voice.AddComponent<AudioLowPassFilter>();
        }
    }

    private void LateUpdate()
    {
        if (Application.isBatchMode) return;
        EnsureAudio();
        if (epoch != Sa74Fallout.Epoch || (!Sa74Fallout.Active && (arrivals.Count != 0 || seen.Count != 0))) ResetForScene();
        if (arrivals.Count == 0) return;
        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        Camera camera = cameras != null ? cameras.mainCamera : null;
        if (camera == null) camera = Camera.main;
        if (camera == null) return;
        bool cockpit = cameras != null && cameras.currentState == cameras.cockpitState;
        SoundManager sound = SoundManager.i;
        var mixer = sound != null ? sound.EffectsMixer : null;
        foreach (Arrival arrival in arrivals)
        {
            if (arrival.Resolved && arrival.Voice < 0) continue;
            float age = Mathf.Max(0f, Time.time - arrival.Site.Started);
            if (arrival.Voice < 0 && age > MaximumArrivalAge)
            {
                arrival.Resolved = true;
                continue;
            }
            float delta = age - arrival.LastAge;
            arrival.LastAge = age;

            if (delta < -.15f || delta > Mathf.Max(.75f, Time.deltaTime * 2f + .15f))
            {
                if (arrival.Voice >= 0) sources[arrival.Voice].Stop();
                arrival.Voice = -1; arrival.Resolved = true;
                continue;
            }
            Vector3 direction = arrival.Site.Position.ToLocalPosition() - camera.transform.position;
            float distance = direction.magnitude;
            float gain = 1f / Mathf.Sqrt(1f + distance * distance / (100000f * 100000f));
            if (cockpit) gain *= .8f;
            if (arrival.Voice >= 0)
            {
                if (!sources[arrival.Voice].isPlaying) { arrival.Voice = -1; continue; }
                // Seconds of wind follow the front: one kick decayed before the roar did.
                float rumble = gain * Mathf.Exp(-sources[arrival.Voice].time / 3f) * Time.deltaTime;
                if (cameras != null) cameras.ShakeCamera(4f * rumble, 1.5f * rumble);
            }
            else
            {
                if (age < ArrivalSeconds(distance) || clip == null || mixer == null) continue;
                if (distance > MaximumDistance) { arrival.Resolved = true; continue; }
                int free = -1;
                for (int i = 0; i < MaximumVoices && free < 0; i++) if (!sources[i].isPlaying) free = i;
                arrival.Resolved = true;

                if (free < 0) { continue; }
                arrival.Voice = free;
                if (cameras != null) cameras.ShakeCamera(1.2f * gain, .15f * gain);
            }
            AudioSource source = sources[arrival.Voice];
            source.outputAudioMixerGroup = mixer;
            source.volume = gain;
            source.panStereo = distance > 1f ? Mathf.Clamp(Vector3.Dot(camera.transform.right, direction / distance) * .45f, -.45f, .45f) : 0f;
            filters[arrival.Voice].cutoffFrequency = Mathf.Min(cockpit ? 2600f : 9000f, 9000f / (1f + distance / 18000f));
            if (!source.isPlaying) source.Play();
        }
    }

    public void ResetForScene()
    {
        foreach (AudioSource source in sources) if (source != null) source.Stop();
        arrivals.Clear(); seen.Clear(); epoch = Sa74Fallout.Epoch;
    }
    private void OnDestroy()
    {
        ResetForScene();
        if (audioRoot != null) Destroy(audioRoot);
        if (instance == this) instance = null;
    }
}
