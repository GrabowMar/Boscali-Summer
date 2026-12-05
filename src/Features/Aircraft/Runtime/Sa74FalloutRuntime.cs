using System.Collections.Generic;
using System.Reflection;
using System;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using HarmonyLib;
using NuclearOption.Effects;

namespace BoscaliSummer.Features.Airframes.Runtime;

[DefaultExecutionOrder(2000)]
internal sealed class Sa74Fallout : MonoBehaviour, ISceneService
{
    internal const float YieldKilotons = 74000f;
    internal const float CraterRadius = 3200f;
    internal const int MaxSites = 16;
    internal sealed class Site
    {
        internal uint Id;
        internal GlobalPosition Position;
        internal float Started;
        internal float GroundClearance;
        internal uint Owner;
    }
    internal static Sa74Fallout Instance;
    internal static readonly List<Site> Sites = new List<Site>();
    internal static uint Epoch = 1;
    internal static int Events;
    private static uint nextId;
    private static uint lastReceivedId;
    private readonly Sa74FalloutTerrain terrain = new Sa74FalloutTerrain();
    private readonly List<GameObject> blasts = new List<GameObject>();
    private GameObject dressing, ashRoot;
    private VolumeProfile profile;
    private Volume volume;
    private ColorAdjustments grade;
    private WhiteBalance balance;
    private Bloom bloom;
    private FilmGrain radiationGrain;
    private Vignette radiationVignette;
    private float radiationGrainBase;
    private Light flashLight;
    private float flashExposure, thermalPulse, winterBlend, falloutBlend, darkBlend, fireBlend, nightBlend;
    private Color beforeFogColor, writtenFogColor;
    private float radiationStrength, beforeFog, writtenFog, beforeAmbient, writtenAmbient, beforeSun, writtenSun;
    private Light hazeSun;
    private bool hazeApplied;
    private readonly Vector3[] flakes = new Vector3[1500];
    private Material beforeSkybox, falloutSkybox;
    private static readonly string[] SkyColours = { "_SkyColor", "_SkyColorAzimuth", "_SkyColorBright", "_SkyColorHorizon" };
    private readonly Color[] beforeSkyColours = new Color[SkyColours.Length];
    private readonly ParticleSystem.Particle[] snow = new ParticleSystem.Particle[1500];
    private ParticleSystem ash;
    private ParticleSystemRenderer ashRenderer;
    private Material ashMaterial;
    private Texture2D ashTexture;
    private AudioSource geiger;
    private AudioClip crackle;

    private AudioSource wasteland;
    private float wastelandLevel;
    private LevelInfo winterLevel;
    private float beforeConditions, beforeCloudHeight;
    private bool winterCaptured;

    // At night the scene is already dark: most of the ash darkening is eased off so it stays playable without NVG.
    internal float AtmosphereExposure => -(darkBlend * 1.5f + fireBlend * .6f * (1f - darkBlend)) * (1f - .75f * nightBlend);

    private void Awake()
    {
        Instance = this;
        // Per-flake random constants, hashed once instead of 4500 hashes per frame.
        for (int i = 0; i < flakes.Length; i++)
        {
            uint seed = unchecked((uint)i * 104729u + 74074u);
            flakes[i] = new Vector3(Sa74Firestorm.Hash(seed), Sa74Firestorm.Hash(seed + 17u), Sa74Firestorm.Hash(seed + 97u));
        }
    }
    internal static bool Active => Sites.Count != 0;
    internal static float ShockRadius
    {
        get
        {
            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            MapSettings map = level != null ? level.LoadedMapSettings : null;
            Vector2 span = map != null ? map.MapSize : TheaterFrame.Resolve();
            return Sa74BlastShape.Radius(span.x, span.y);
        }
    }
    internal static float FrontRadius(float age) => Sa74BlastShape.FrontRadius(age, ShockRadius);

    internal static void Detonate(Vector3 position, Unit source)
    {
        if (!GameAccess.IsServer() || Instance == null || Datum.origin == null || !Finite(position)) return;
        Events++;
        var site = new Site { Id = ++nextId, Position = position.ToGlobalPosition(), Started = Time.time,
            Owner = source != null ? source.persistentID.Id : 0 };

        if (Sites.Count < MaxSites) Sites.Add(site);
        Sa74Exposure.Apply(position, ShockRadius, new PersistentID { Id = site.Owner });
        Instance.ApplySite(site, true);
        Sa74Net.Broadcast(site);
    }

    internal static bool Finite(Vector3 p) => !float.IsNaN(p.x) && !float.IsNaN(p.y) && !float.IsNaN(p.z) &&
        !float.IsInfinity(p.x) && !float.IsInfinity(p.y) && !float.IsInfinity(p.z) && p.sqrMagnitude < 1e14f;

    internal static void Receive(uint epoch, uint id, Vector3 global, float age, uint owner, int events)
    {
        if (Instance == null || Datum.origin == null || !Finite(global) || id == 0 || age < 0f || age > 864000f) return;
        if (Epoch != epoch) { Instance.Clear(); Epoch = epoch; }
        Events = Math.Max(Events, events);
        if (Sites.Exists(s => s.Id == id) || (Sites.Count >= MaxSites && id <= lastReceivedId)) return;
        lastReceivedId = Math.Max(lastReceivedId, id);
        var site = new Site { Id = id, Position = new GlobalPosition(global), Started = Time.time - age, Owner = owner };
        if (Sites.Count < MaxSites) Sites.Add(site);
        Instance.ApplySite(site, age < 2f);
    }

    private void ApplySite(Site site, bool explosion)
    {
        Sa74Destruction.Observe(site);
        float age = Mathf.Max(0f, Time.time - site.Started);
        RadioAftermath.Observe(Epoch, site.Id, Time.time, age);
        NuclearAftermath.Observe(Epoch, site.Id, site.Position.x, site.Position.y, site.Position.z, Time.time, age);
        Vector3 at = site.Position.ToLocalPosition();
        site.GroundClearance = Sa74FalloutTerrain.GroundClearance(at);
        if (explosion) NativeBlast(at, site.Owner, site.Id, site.GroundClearance);
        else
        {
            var detailBlasts = SceneSingleton<NuclearOption.Effects.BlastManager>.i;
            if (detailBlasts != null) detailBlasts.AddBlast(site.Position, ShockRadius * .5f);
        }
        terrain.Scar(at, CraterRadius);
        CaptureWinter();
        if (!Application.isBatchMode) EnsureDressing();
        Sa74BlastAudio.Observe(site, explosion);
    }

    private void NativeBlast(Vector3 at, uint owner, uint siteId, float groundClearance)
    {
        Missile donor = null;
        Encyclopedia encyclopedia = GameAccess.EncyclopediaOrNull;
        if (encyclopedia != null)
            foreach (MissileDefinition definition in encyclopedia.missiles)
            {
                Missile candidate = definition != null && definition.unitPrefab != null ? definition.unitPrefab.GetComponent<Missile>() : null;
                if (candidate != null && candidate.blastYield > 200f && (donor == null || candidate.blastYield > donor.blastYield)) donor = candidate;
            }
        GameObject effect = null;
        Missile.Warhead warhead = donor != null ? donor.warhead : null;
        if (warhead != null)
        {
            bool surface = groundClearance <= 120f;
            effect = surface ? warhead.terrainEffect : warhead.airEffect;
            if (effect == null) effect = surface ? warhead.airEffect : warhead.terrainEffect;
        }
        GameObject blast = effect != null ? UnityEngine.Object.Instantiate(effect, Datum.origin) : new GameObject("SA-74N blast");
        if (effect == null) blast.transform.SetParent(Datum.origin, false);
        blast.name = "SA-74N FLASHBACK / 74 Mt";
        bool waterContact = at.y < Datum.LocalSeaY + 1f;
        Vector3 visualPosition = at;
        if (waterContact) visualPosition.y = Datum.LocalSeaY + 8f;
        blast.transform.SetPositionAndRotation(visualPosition, Quaternion.LookRotation(Vector3.up));
        Sa74NativeGround.Prepare(blast, YieldKilotons, !waterContact && groundClearance <= 120f);

        if (donor != null)
        {
            float scale = Mathf.Pow(YieldKilotons * 1e6f / donor.blastYield, 1f / 3f);
            foreach (ParticleSystem particles in blast.GetComponentsInChildren<ParticleSystem>(true))
            {
                var main = particles.main;
                main.startSizeMultiplier *= scale;
                main.startSpeedMultiplier *= scale;
                var shape = particles.shape;
                if (shape.enabled) shape.scale *= scale;
            }

            foreach (MonoBehaviour component in blast.GetComponentsInChildren<MonoBehaviour>(true))
                if (component != null && component.GetType().Name == "LightAnimation") component.enabled = false;
            foreach (Light light in blast.GetComponentsInChildren<Light>(true)) { light.enabled = false; light.intensity = 0f; }
            foreach (MushroomCloud cloud in blast.GetComponentsInChildren<MushroomCloud>(true))
            {
                cloud.yield = YieldKilotons * 1e6f;
                ScaleMushroom(cloud, scale);
                BrightenFireball(cloud);
            }
        }
        blast.AddComponent<Sa74BlastTag>().SiteId = siteId;
        Shockwave shockwave = blast.GetComponentInChildren<Shockwave>(true);
        blast.AddComponent<Sa74NativeGroundLifetime>().Initialize(shockwave, siteId);
        if (shockwave == null) shockwave = blast.AddComponent<Shockwave>();
        shockwave.SetOwner(new PersistentID { Id = owner }, YieldKilotons);
        blasts.Add(blast);
        UnityEngine.Object.Destroy(blast, Sa74BlastShape.ArrivalSeconds(ShockRadius) + 45f);
    }

    private static void ScaleMushroom(MushroomCloud cloud, float scale)
    {
        var lengths = new HashSet<string> { "horizontalSizeOverTime", "riseRateOverTime", "sizeOverTime", "radiusOverTime", "startSizeOverTime" };
        Visit(cloud);
        void Visit(object owner)
        {
            if (owner == null) return;
            foreach (FieldInfo field in owner.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                object value = field.GetValue(owner);
                if (value == null) continue;
                if (field.FieldType.IsGenericType && field.FieldType.GetGenericTypeDefinition() == typeof(Optional<>))
                    value = field.FieldType.GetProperty("Value")?.GetValue(value, null);
                if (value is AnimationCurve curve && lengths.Contains(field.Name))
                {
                    Keyframe[] keys = curve.keys;
                    for (int i = 0; i < keys.Length; i++)
                    {
                        keys[i].value *= scale; keys[i].inTangent *= scale; keys[i].outTangent *= scale;
                    }
                    curve.keys = keys;
                }
                else if (value != null && value.GetType().DeclaringType == typeof(MushroomCloud)) Visit(value);
            }
        }
    }

    private static void BrightenFireball(MushroomCloud cloud)
    {
        cloud.lensFlareIntensity = AnimationCurve.Constant(0f, 1f, 0f);
        MushroomCloud.Fireball fireball = cloud.fireball.Value;
        if (fireball == null) return;
        MeshRenderer renderer = fireball.renderer;
        float unitRadius = .5f;
        MeshFilter filter = renderer != null ? renderer.GetComponent<MeshFilter>() : null;
        if (filter != null && filter.sharedMesh != null)
        {
            Vector3 extents = filter.sharedMesh.bounds.extents;
            unitRadius = Mathf.Max(.01f, Mathf.Max(extents.x, Mathf.Max(extents.y, extents.z)));
            if (renderer.transform.parent != null) unitRadius *= Mathf.Abs(renderer.transform.parent.lossyScale.x);
        }
        unitRadius = Mathf.Max(.01f, unitRadius);
        var size = new AnimationCurve();
        float[] times = { 0f, .06f, .45f, 2f, 5.8f, 10f, 18f, 30f, 60f, 95f };
        float[] radii = { 10f, 420f, 1400f, 3640f, 4870f, 5000f, 5300f, 5000f, 3800f, 0f };
        var emission = new AnimationCurve();
        for (int i = 0; i < times.Length; i++)
        {
            size.AddKey(new Keyframe(times[i], radii[i] / unitRadius));
            emission.AddKey(new Keyframe(times[i], 95f * Sa74Flash.Pulse(times[i])));
        }
        fireball.sizeOverTime = size;
        fireball.emitOverTime = emission;
        var color = new Gradient();
        color.SetKeys(new[] {
            new GradientColorKey(new Color(2.3f, 2.4f, 2.5f), 0f),
            new GradientColorKey(new Color(2.2f, 2.08f, 1.65f), .09f),
            new GradientColorKey(new Color(1.6f, .95f, .24f), .24f),
            new GradientColorKey(new Color(.8f, .23f, .04f), .55f),
            new GradientColorKey(new Color(.12f, .05f, .02f), 1f)
        }, new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
        fireball.colorOverTime = color;
    }

    private float WinterStrength()
    {
        float age = 0f;
        foreach (Site site in Sites) age = Mathf.Max(age, Time.time - site.Started);
        return Sa74Flash.Winter(age);
    }

    private void CaptureWinter()
    {
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        if (winterCaptured || level == null) return;
        winterLevel = level;
        beforeConditions = level.conditions;
        beforeCloudHeight = level.cloudHeight;
        winterCaptured = true;
    }

    internal static void Winter(LevelInfo level)
    {
        if (!MissionProfile.AllowsModule("vanguard") || !Active || Instance == null || level == null) return;
        Instance.CaptureWinter();
        float strength = Instance.WinterStrength();

        if (strength <= 0f) { Instance.beforeConditions = level.conditions; Instance.beforeCloudHeight = level.cloudHeight; return; }

        // Native conditions above .6 (Weather's cap) switch the sun off and shade the skybox under Weather's own clouds,
        // which seams at the horizon; the ash darkness comes from our own grade, fog, ambient and sun writes instead.
        level.conditions = Mathf.Lerp(Instance.beforeConditions, Mathf.Max(Instance.beforeConditions, .6f), strength);
    }

    internal static void ReceiveReset(uint epoch)
    {
        if (Instance == null) return;
        if (Active || Epoch != epoch) Instance.Clear();
        Epoch = epoch;
    }

    private void EnsureDressing()
    {
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        if (dressing != null || level == null || level.PostProcessing == null) return;
        dressing = new GameObject("SA-74N permanent nuclear winter");
        dressing.transform.SetParent(transform, false);
        dressing.layer = level.PostProcessing.gameObject.layer;
        profile = ScriptableObject.CreateInstance<VolumeProfile>();
        grade = profile.Add<ColorAdjustments>();
        grade.colorFilter.Override(Color.white);
        grade.contrast.Override(0f);
        balance = profile.Add<WhiteBalance>();
        balance.temperature.Override(0f);
        balance.tint.Override(0f);
        radiationGrain = profile.Add<FilmGrain>();

        radiationGrain.type.Override(FilmGrainLookup.Custom);
        radiationGrain.texture.Override(FeedCamera.Noise());
        radiationGrain.response.Override(.65f);
        radiationGrain.intensity.Override(0f);
        radiationVignette = profile.Add<Vignette>();
        radiationVignette.color.Override(Color.black); radiationVignette.smoothness.Override(.55f);
        radiationVignette.intensity.Override(0f);
        volume = dressing.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = .9f;
        volume.sharedProfile = profile;
        bloom = profile.Add<Bloom>();
        bloom.threshold.Override(1.15f); bloom.scatter.Override(.72f);
        if (RenderSettings.skybox != null)
        {
            beforeSkybox = RenderSettings.skybox;
            falloutSkybox = new Material(beforeSkybox) { name = "SA-74N native ash sky" };
            for (int i = 0; i < SkyColours.Length; i++)
                if (falloutSkybox.HasProperty(SkyColours[i])) beforeSkyColours[i] = falloutSkybox.GetColor(SkyColours[i]);
            RenderSettings.skybox = falloutSkybox;
        }
        var lightObject = new GameObject("SA-74N thermal illumination");
        lightObject.transform.SetParent(dressing.transform, false);
        flashLight = lightObject.AddComponent<Light>();
        flashLight.type = LightType.Directional; flashLight.shadows = LightShadows.None;
        flashLight.color = new Color(1f, .91f, .73f); flashLight.intensity = 0f;
        lightObject.AddComponent<Sa74MoonCookieLift>();
        CreateAsh();
        CreateGeiger();
    }

    private void CreateAsh()
    {
        ashRoot = new GameObject("SA-74N permanent fallout snowfall");
        ashRoot.transform.SetParent(Datum.origin, false);
        ash = ashRoot.AddComponent<ParticleSystem>();
        ash.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ash.main;
        main.loop = true; main.startLifetime = 10000f;
        main.startSize = .15f;
        main.startSpeed = 0f; main.startColor = Color.white;
        main.maxParticles = snow.Length;
        main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
        main.simulationSpace = ParticleSystemSimulationSpace.Custom;
        main.customSimulationSpace = Datum.origin;
        var shape = ash.shape; shape.enabled = false;
        var emission = ash.emission; emission.enabled = false;
        const int side = 32;
        ashTexture = new Texture2D(side, side, TextureFormat.RGBA32, true, true)
        { name = "SA-74N soft ash flakes", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
        var pixels = new Color[side * side];
        for (int y = 0; y < side; y++) for (int x = 0; x < side; x++)
        {
            float u = (x + .5f) / side * 2f - 1f, v = (y + .5f) / side * 2f - 1f;
            float r = new Vector2(u, v).magnitude;
            float edge = .78f + .09f * Mathf.Sin(Mathf.Atan2(v, u) * 3f + .7f);
            pixels[y * side + x] = new Color(1f, 1f, 1f, Mathf.Clamp01((edge - r) * 5f));
        }
        ashTexture.SetPixels(pixels); ashTexture.Apply(true, true);
        Material source = SmokeFx.Puff;
        if (source != null)
        {
            ashMaterial = new Material(source) { name = "SA-74N ash", renderQueue = 3100 };
            if (ashMaterial.HasProperty("_BaseMap")) ashMaterial.SetTexture("_BaseMap", ashTexture);
            if (ashMaterial.HasProperty("_MainTex")) ashMaterial.SetTexture("_MainTex", ashTexture);
            var renderer = ash.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = ashMaterial; renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
            renderer.maxParticleSize = .022f;
            renderer.sortMode = ParticleSystemSortMode.Distance;
        }
        ash.Play();
    }

    private void Snowfall(Camera camera, LevelInfo level)
    {
        if (ash == null || camera == null || Datum.origin == null) return;

        GlobalPosition eye = camera.transform.position.ToGlobalPosition();
        if (eye.y < -1f || falloutBlend < .012f) { ash.SetParticles(snow, 0); return; }
        // Never fall straight down: a minimum drift keeps the ash visibly wind-blown.
        Vector3 wind = level != null ? Vector3.ClampMagnitude(level.windVelocity, 14f) : Vector3.zero;
        if (wind.sqrMagnitude < 9f) wind = new Vector3(3f, 0f, 1.2f);
        float light = level != null ? Mathf.Clamp(level.GetAmbientLight() * 2.5f, .18f, 1f) : 1f;
        float age = 0f;
        foreach (Site site in Sites) age = Mathf.Max(age, Time.time - site.Started);
        int count = 0;

        Matrix4x4 toDatum = Datum.origin.worldToLocalMatrix;
        Vector3 cameraAt = camera.transform.position;
        for (int i = 0; i < snow.Length; i++)
        {
            Vector3 flake = flakes[i];
            float a = flake.x, b = flake.y, c = flake.z;
            bool near = i < 900;
            float width = near ? 60f : 170f, height = near ? 50f : 100f;
            float fall = 1.1f + c * 1.8f;
            Vector3 relative = new Vector3(
                Mathf.Repeat(a * width + wind.x * age - eye.x, width) - width * .5f,
                Mathf.Repeat(b * height - fall * age - eye.y, height) - height * .5f + 12f,
                Mathf.Repeat(c * width + wind.z * age - eye.z, width) - width * .5f);
            float sway = age * .7f + c * 30f;
            relative.x += Mathf.Sin(sway) * 1.8f;
            relative.z += Mathf.Sin(sway * .8f + a * 20f) * 1.2f;

            if (relative.sqrMagnitude < 36f) continue;
            float edge = Mathf.Clamp01((1f - Mathf.Max(Mathf.Abs(relative.x), Mathf.Abs(relative.z)) / (width * .5f)) * 5f);
            float alpha = falloutBlend * edge * (.6f + .4f * b);
            if (alpha < .01f) continue;
            snow[count++] = new ParticleSystem.Particle
            {
                position = toDatum.MultiplyPoint3x4(cameraAt + relative),
                startSize = near ? .10f + a * .26f : .34f + a * .5f,
                startColor = new Color((.40f + c * .1f) * light, (.36f + c * .09f) * light, (.31f + c * .08f) * light, alpha),
                rotation = a * 360f + age * (b - .5f) * 15f,
                startLifetime = 10000f, remainingLifetime = 10000f, randomSeed = unchecked((uint)i * 104729u + 74075u)
            };
        }
        ash.SetParticles(snow, count);
        if (ashRenderer == null) ashRenderer = ash.GetComponent<ParticleSystemRenderer>();
        ashRenderer.bounds = new Bounds(cameraAt, Vector3.one * 240f);
    }

    private void Update() => RestoreHaze();

    private void RestoreHaze()
    {
        if (!hazeApplied) return;
        // Undo only our own writes: a value someone else wrote since LateUpdate becomes the next base.
        if (Mathf.Approximately(RenderSettings.fogDensity, writtenFog)) RenderSettings.fogDensity = beforeFog;
        if (SameColor(RenderSettings.fogColor, writtenFogColor)) RenderSettings.fogColor = beforeFogColor;
        if (Mathf.Approximately(RenderSettings.ambientIntensity, writtenAmbient)) RenderSettings.ambientIntensity = beforeAmbient;
        if (hazeSun != null && Mathf.Approximately(hazeSun.intensity, writtenSun)) hazeSun.intensity = beforeSun;
        hazeSun = null;
        hazeApplied = false;
    }

    private static bool SameColor(Color a, Color b) => ((Vector4)a - (Vector4)b).sqrMagnitude < 1e-10f;
    private static float Luminance(Color c) => c.r * .2126f + c.g * .7152f + c.b * .0722f;

    private void AftermathHaze(LevelInfo level)
    {
        beforeFog = RenderSettings.fogDensity;
        if (beforeFog > .02f) return;
        beforeFogColor = RenderSettings.fogColor;
        beforeAmbient = RenderSettings.ambientIntensity;
        hazeSun = level != null ? level.sun : null;
        if (hazeSun != null) beforeSun = hazeSun.intensity;
        // Thick dirty haze (about 5 km to 1/e at full winter), capped at .0005 so you can still fly.
        writtenFog = Mathf.Min(Mathf.Max(.0005f, beforeFog * (1f - winterBlend)), Mathf.Lerp(beforeFog, .0002f, winterBlend) + .00008f * fireBlend);
        RenderSettings.fogDensity = writtenFog;
        // Weather's clouds read fogColor before this runs (order 100 < 2000): keep the fog near theirs so far clouds don't
        // seam against the terrain at the horizon; the red dusk lives in the grade and the sky tint.
        float fogLuminance = Luminance(beforeFogColor);
        Color ashFog = new Color(fogLuminance * .58f, fogLuminance * .50f, fogLuminance * .41f, beforeFogColor.a);
        writtenFogColor = Color.Lerp(beforeFogColor, ashFog, darkBlend * .5f);
        RenderSettings.fogColor = writtenFogColor;
        float ease = 1f - .7f * nightBlend;
        writtenAmbient = beforeAmbient * (1f - (.3f * darkBlend + .15f * fireBlend) * ease);
        RenderSettings.ambientIntensity = writtenAmbient;
        if (hazeSun != null) { writtenSun = beforeSun * (1f - .55f * darkBlend - .25f * fireBlend); hazeSun.intensity = writtenSun; }
        hazeApplied = true;
        if (falloutSkybox != null && RenderSettings.skybox == falloutSkybox)
            for (int i = 0; i < SkyColours.Length; i++)
            {
                if (!falloutSkybox.HasProperty(SkyColours[i])) continue;
                Color native = beforeSkyColours[i];
                float luminance = Luminance(native), skyGlow = Mathf.Max(luminance, .3f);
                Color dirty = new Color(luminance * .30f, luminance * .26f, luminance * .21f, native.a);
                Color ember = new Color(.70f * skyGlow, .28f * skyGlow, .09f * skyGlow, native.a);
                falloutSkybox.SetColor(SkyColours[i], Color.Lerp(Color.Lerp(native, dirty, darkBlend * .95f), ember, fireBlend * .6f));
            }
    }

    private void CreateGeiger()
    {
        crackle = SfxClips.Get("sa74-geiger");
        if (crackle == null) return;
        geiger = dressing.AddComponent<AudioSource>();
        geiger.clip = crackle; geiger.loop = true; geiger.playOnAwake = false; geiger.spatialBlend = 0f;
        geiger.volume = .12f; geiger.priority = 150;
        AudioClip bed = SfxClips.Get("sa74-aftermath");
        if (bed == null) return;
        wasteland = dressing.AddComponent<AudioSource>();
        wasteland.clip = bed; wasteland.loop = true; wasteland.playOnAwake = false; wasteland.spatialBlend = 0f;
        wasteland.volume = 0f; wasteland.priority = 140;
    }

    private void LateUpdate()
    {
        if (!Active) return;
        if (!Application.isBatchMode) Sa74PowerCut.Tick();
        CaptureWinter();
        Winter(NetworkSceneSingleton<LevelInfo>.i);
        if (Application.isBatchMode) return;
        EnsureDressing();
        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        Camera camera = cameras != null ? cameras.mainCamera : null;
        if (camera == null) camera = Camera.main;
        bool nv = GameAccess.TryGetNightVisionState(out _, out bool night) && night;
        if (volume != null) volume.enabled = !nv;
        float nearest = float.MaxValue, illumination = 0f, ember = 0f;
        Vector3 source = Vector3.zero, emberSource = Vector3.zero;
        flashExposure = thermalPulse = fireBlend = 0f;
        foreach (Site site in Sites)
        {
            float age = Mathf.Max(0f, Time.time - site.Started);
            float pulse = Sa74Flash.Pulse(age);
            thermalPulse = Mathf.Max(thermalPulse, pulse);
            float fire = Sa74Flash.Firestorm(age);
            fireBlend = Mathf.Max(fireBlend, fire);
            if (camera == null) continue;
            Vector3 from = site.Position.ToLocalPosition() + Vector3.up * 500f;
            Vector3 toward = from - camera.transform.position;
            float distance = toward.magnitude;
            nearest = Mathf.Min(nearest, distance);
            float range = Sa74Flash.Range(distance);
            float light = pulse * range;
            if (light > illumination) { illumination = light; source = from; }
            // The burning ground lights the underside of the ash from the site's direction.
            float glow = fire * Sa74Flash.Range(distance * .4f) * .35f;
            if (glow > ember) { ember = glow; emberSource = from; }
            float glare = light * Sa74Flash.Facing(Vector3.Dot(camera.transform.forward, toward.normalized));
            flashExposure = Mathf.Max(flashExposure, glare * Sa74Flash.GlareGain(age));
        }
        winterBlend = WinterStrength();
        float oldest = 0f;
        foreach (Site site in Sites) oldest = Mathf.Max(oldest, Time.time - site.Started);
        falloutBlend = Sa74Flash.Fallout(oldest);
        darkBlend = Mathf.Max(.55f * falloutBlend, winterBlend);
        wastelandLevel = Mathf.Max(Mathf.SmoothStep(0f, 1f, (oldest - 12f) / 40f), darkBlend);

        radiationStrength = Mathf.Pow(Mathf.Clamp01(1f - nearest / ShockRadius), 2f);
        LevelInfo levelNow = NetworkSceneSingleton<LevelInfo>.i;
        Light sunNow = levelNow != null ? levelNow.sun : null;
        nightBlend = sunNow != null ? 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-.08f, .15f, -sunNow.transform.forward.y)) : 0f;
        AftermathHaze(levelNow);
        Snowfall(camera, levelNow);
        if (grade != null)
        {
            grade.postExposure.Override(flashExposure + AtmosphereExposure);

            // Grey-brown ash winter, overlaid early by a red-orange firestorm dusk.
            Color filter = Color.Lerp(Color.white, new Color(.80f, .76f, .66f), darkBlend);
            grade.colorFilter.Override(Color.Lerp(filter, new Color(1f, .60f, .36f), fireBlend * .8f));
            grade.contrast.Override((18f * darkBlend + 10f * fireBlend) * (1f - .6f * nightBlend));
            grade.saturation.Override(-55f * darkBlend + 12f * fireBlend * (1f - darkBlend));
            balance.temperature.Override(-12f * darkBlend + 40f * fireBlend); balance.tint.Override(-10f * darkBlend + 8f * fireBlend);

            radiationGrainBase = .05f * radiationStrength;
            radiationGrain.intensity.Override(radiationGrainBase + .03f * darkBlend);
            radiationVignette.intensity.Override((.32f * darkBlend + .14f * fireBlend) * (1f - .5f * nightBlend) + .10f * radiationStrength);
            bloom.active = illumination > .008f;
            bloom.intensity.Override(illumination * (thermalPulse > .5f ? 4f : 1.5f));
        }
        if (flashLight != null)
        {
            bool flash = illumination > .008f, glowing = !flash && ember > .008f;
            Vector3 lightSource = flash ? source : emberSource;
            flashLight.enabled = flash || glowing;
            flashLight.intensity = flash ? illumination * 9f : ember * 2.5f;
            flashLight.color = flash ? new Color(1f, .91f, .73f) : new Color(1f, .42f, .16f);
            if (camera != null && (flash || glowing) && (camera.transform.position - lightSource).sqrMagnitude > .001f)
                flashLight.transform.rotation = Quaternion.LookRotation(camera.transform.position - lightSource);
        }
        if (geiger != null)
        {
            if (SoundManager.i != null) geiger.outputAudioMixerGroup = SoundManager.i.EffectsMixer;
            geiger.volume = .015f + .27f * radiationStrength;
            geiger.pitch = .9f + .4f * radiationStrength;
            if (radiationStrength > .005f)
            {
                if (!geiger.isPlaying && geiger.outputAudioMixerGroup != null && FxVoiceBus.TryStartLoop("sa74-geiger")) geiger.Play();
            }
            else if (geiger.isPlaying) { geiger.Stop(); FxVoiceBus.EndLoop("sa74-geiger"); }
        }
        if (wasteland != null)
        {
            if (SoundManager.i != null) wasteland.outputAudioMixerGroup = SoundManager.i.EffectsMixer;
            wasteland.volume = .34f * wastelandLevel;
            if (wastelandLevel > .01f)
            {
                if (!wasteland.isPlaying && wasteland.outputAudioMixerGroup != null && FxVoiceBus.TryStartLoop("sa74-aftermath")) wasteland.Play();
            }
            else if (wasteland.isPlaying) { wasteland.Stop(); FxVoiceBus.EndLoop("sa74-aftermath"); }
        }
    }

    public void ResetForScene() { Clear(); unchecked { Epoch++; } }
    internal void Clear()
    {
        Sa74Destruction.Reset();
        Sa74PowerCut.Reset();
        RadioAftermath.Reset();
        NuclearAftermath.Reset();
        Sa74NativeGround.Reset();
        terrain.Clear();
        if (winterCaptured && winterLevel != null) { winterLevel.conditions = beforeConditions; winterLevel.cloudHeight = beforeCloudHeight; }
        RestoreHaze();
        if (falloutSkybox != null)
        {
            if (RenderSettings.skybox == falloutSkybox) RenderSettings.skybox = beforeSkybox;
            UnityEngine.Object.Destroy(falloutSkybox);
        }
        beforeSkybox = falloutSkybox = null;
        winterCaptured = false; winterLevel = null;
        foreach (GameObject blast in blasts) if (blast != null) UnityEngine.Object.Destroy(blast);
        blasts.Clear();
        if (dressing != null) UnityEngine.Object.Destroy(dressing);
        if (ashRoot != null) UnityEngine.Object.Destroy(ashRoot);
        if (profile != null) { foreach (VolumeComponent component in profile.components) UnityEngine.Object.Destroy(component); UnityEngine.Object.Destroy(profile); }
        if (ashMaterial != null) UnityEngine.Object.Destroy(ashMaterial);
        if (ashTexture != null) UnityEngine.Object.Destroy(ashTexture);
        FxVoiceBus.EndLoop("sa74-geiger"); FxVoiceBus.EndLoop("sa74-aftermath");
        dressing = ashRoot = null; profile = null; volume = null; grade = null; balance = null; bloom = null; radiationGrain = null; radiationVignette = null; radiationGrainBase = 0f; flashLight = null;
        ash = null; ashRenderer = null; ashMaterial = null; ashTexture = null; geiger = null; crackle = null; wasteland = null; wastelandLevel = 0f;
        flashExposure = thermalPulse = winterBlend = falloutBlend = darkBlend = fireBlend = radiationStrength = 0f;
        Sites.Clear(); Events = 0;
        lastReceivedId = 0;
    }
    private void OnDestroy() { Clear(); if (Instance == this) Instance = null; }
}

internal sealed class Sa74BlastTag : MonoBehaviour { internal uint SiteId; }

[DefaultExecutionOrder(10000)]
internal sealed class Sa74MoonCookieLift : MonoBehaviour
{
    private Light own;
    private void Awake() => own = GetComponent<Light>();
    private void LateUpdate()
    {
        Light moon = LevelInfo.i != null ? LevelInfo.i.moon : null;
        if (own != null && own.enabled && moon != null && moon.cookie != null) moon.cookie = null;
    }
}

internal sealed class Sa74FalloutTerrain
{
    private sealed class Patch
    {
        internal TerrainData Data;
        internal int X, Z;
        internal float[,] Before, Written;
    }
    private readonly List<Patch> patches = new List<Patch>();
    private readonly List<GameObject> scars = new List<GameObject>();
    private sealed class MeshPatch
    {
        internal MeshFilter Filter;
        internal MeshCollider Collider;
        internal Mesh Before, Written;
    }
    private readonly List<MeshPatch> meshPatches = new List<MeshPatch>();
    private int strikes;

    internal static bool TryGroundBurst(Vector3 center, out Vector3 ground)
    {
        ground = center;
        if (center.y <= Datum.LocalSeaY + 1f) return false;
        TerrainHeightMap heightMap = SceneSingleton<TerrainHeightMap>.i;
        RaycastHit[] hits = Physics.RaycastAll(center + Vector3.up * 150f, Vector3.down, 1000f,
            PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);
        float nearest = float.MaxValue;
        foreach (RaycastHit hit in hits)
        {
            if (hit.point.y <= Datum.LocalSeaY + .2f || Mathf.Abs(center.y - hit.point.y) > 120f) continue;
            if (!IsGround(hit.collider, heightMap) || hit.distance >= nearest) continue;
            nearest = hit.distance; ground = hit.point;
        }
        return nearest != float.MaxValue;
    }

    internal static float GroundClearance(Vector3 center)
    {
        float surface = Datum.LocalSeaY;
        TerrainHeightMap heightMap = SceneSingleton<TerrainHeightMap>.i;
        foreach (RaycastHit hit in Physics.RaycastAll(center + Vector3.up * 2f, Vector3.down, 20000f,
            PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
            if (hit.point.y <= center.y + 1f && hit.point.y > surface && IsGround(hit.collider, heightMap)) surface = hit.point.y;
        return Mathf.Max(0f, center.y - surface);
    }

    private static bool IsGround(Collider collider, TerrainHeightMap heightMap)
    {
        if (collider is TerrainCollider || (GameAssets.i != null && GameAssets.i.terrainMaterial != null &&
            collider.sharedMaterial == GameAssets.i.terrainMaterial)) return true;
        if (heightMap != null && heightMap.terrainPhysicMaterials != null)
            foreach (PhysicMaterial material in heightMap.terrainPhysicMaterials)
                if (material != null && material == collider.sharedMaterial) return true;
        return false;
    }

    internal void Scar(Vector3 center, float radius)
    {
        if (strikes >= Sa74Fallout.MaxSites) return;
        if (!TryGroundBurst(center, out Vector3 ground))
        {
            return;
        }
        strikes++;
        center = ground;

        foreach (Terrain terrain in Terrain.activeTerrains)
        {
            TerrainData data = terrain.terrainData;
            if (data == null || data.heightmapResolution < 3 || data.size.y <= 0f) continue;
            Vector3 local = center - terrain.transform.position;
            if (local.x + radius < 0f || local.z + radius < 0f || local.x - radius > data.size.x || local.z - radius > data.size.z) continue;

            if (Mathf.Abs(terrain.SampleHeight(center) + terrain.transform.position.y - center.y) > 500f) continue;
            int resolution = data.heightmapResolution;
            int x = Mathf.Clamp(Mathf.FloorToInt((local.x - radius) / data.size.x * (resolution - 1)), 0, resolution - 1);
            int z = Mathf.Clamp(Mathf.FloorToInt((local.z - radius) / data.size.z * (resolution - 1)), 0, resolution - 1);
            int maxX = Mathf.Clamp(Mathf.CeilToInt((local.x + radius) / data.size.x * (resolution - 1)), 0, resolution - 1);
            int maxZ = Mathf.Clamp(Mathf.CeilToInt((local.z + radius) / data.size.z * (resolution - 1)), 0, resolution - 1);
            int width = maxX - x + 1, height = maxZ - z + 1;
            if (width <= 1 || height <= 1) continue;

            // 2049 samples a side is ~32 MB of before/after per strike; a higher-res tile stays untouched, loudly.
            if (width > 2049 || height > 2049)
            {
                Plugin.Logger?.LogWarning("[Vanguard] SA-74N crater skipped on terrain " + terrain.name + ": " + width + "x" + height + " samples");
                continue;
            }
            float[,] before = data.GetHeights(x, z, width, height);
            var after = (float[,])before.Clone();
            for (int row = 0; row < height; row++)
                for (int col = 0; col < width; col++)
                {
                    float dx = (x + col) * data.size.x / (resolution - 1) - local.x;
                    float dz = (z + row) * data.size.z / (resolution - 1) - local.z;
                    float distance = Mathf.Sqrt(dx * dx + dz * dz) / radius;
                    if (distance >= 1f) continue;
                    float original = terrain.transform.position.y + before[row, col] * data.size.y;
                    after[row, col] = Mathf.Clamp01((CraterSurface(original, center.y, distance) - terrain.transform.position.y) / data.size.y);
                }
            patches.Add(new Patch { Data = data, X = x, Z = z, Before = before, Written = after });
            data.SetHeightsDelayLOD(x, z, after);
            data.SyncHeightmap();
        }
        ExcavateMeshes(center, radius);
        Physics.SyncTransforms();
        MakeScorch(center, radius * 2.2f, radius * 1.15f);
    }

    // Broad flat-floored basin: 80 m floor out to .45R, smoothstep walls to .82R, 20 m rim at .84R, ejecta skirt to R.
    private static float CraterSurface(float original, float ground, float distance)
    {
        float sea = Datum.LocalSeaY;
        if (original <= sea) return original; // never raise seabed or lake beds into land
        float wall = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.45f, .82f, distance));
        float bowl = -80f * (1f - wall);
        float rim = 20f * Mathf.Exp(-Mathf.Pow((distance - .84f) / .08f, 2f));
        float blend = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.84f, 1f, distance));
        // Floor stays above the sea plane, or the ocean surface shows through and the basin reads as flooded.
        // Min(original, ...): shoreline already below sea+6 is left alone instead of being raised into a step.
        float target = Mathf.Max(ground + bowl + rim, Mathf.Min(original, sea + 6f));
        return Mathf.Lerp(original, target, blend);
    }

    private void ExcavateMeshes(Vector3 center, float radius)
    {
        TerrainHeightMap heightMap = SceneSingleton<TerrainHeightMap>.i;
        var physicMaterials = new HashSet<PhysicMaterial>();
        if (GameAssets.i != null && GameAssets.i.terrainMaterial != null) physicMaterials.Add(GameAssets.i.terrainMaterial);
        if (heightMap != null && heightMap.terrainPhysicMaterials != null)
            foreach (PhysicMaterial material in heightMap.terrainPhysicMaterials) if (material != null) physicMaterials.Add(material);
        var originals = new Dictionary<(Mesh, Matrix4x4), Mesh>();
        var terrainObjects = new HashSet<GameObject>();
        int vertexBudget = 1000000;
        // Spatial query instead of scanning every renderer/collider in the scene; tall box so hillsides are caught.
        Collider[] nearby = Physics.OverlapBox(center, new Vector3(radius, 20000f, radius), Quaternion.identity,
            Physics.AllLayers, QueryTriggerInteraction.Ignore);
        var renderers = new HashSet<MeshRenderer>();
        foreach (Collider found in nearby)
            if (found is MeshCollider && found.TryGetComponent(out MeshRenderer attached)) renderers.Add(attached);
        // shortcut: collider-less visual terrain is found via TerrainHeightMap only (unregistered meshes are missed), scan scene terrain roots if a map ships unregistered visual terrain.
        if (heightMap != null)
            foreach (TerrainHeightMap.Entry entry in heightMap.allEntries)
                if (entry.type == TerrainHeightMap.EntryType.HeightProvider && entry.renderer is MeshRenderer registered && registered != null)
                    renderers.Add(registered);
        foreach (MeshRenderer renderer in renderers)
        {
            if (renderer == null || renderer.bounds.SqrDistance(center) > radius * radius) continue;
            MeshCollider collider = renderer.GetComponent<MeshCollider>();
            bool ground = collider != null && physicMaterials.Contains(collider.sharedMaterial);
            if (!ground && heightMap != null) ground = heightMap.IsTerrain(renderer);
            if (!ground) continue;
            terrainObjects.Add(renderer.gameObject);
            MeshFilter filter = renderer.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null) continue;
            Mesh before = filter.sharedMesh;
            Mesh written = Deform(before, renderer.transform);
            if (written == null) continue;
            filter.sharedMesh = written;
            RefreshHeightMap(renderer);
            meshPatches.Add(new MeshPatch { Filter = filter, Before = before, Written = written });
        }
        foreach (Collider found in nearby)
        {
            if (!(found is MeshCollider collider) || collider == null || collider.sharedMesh == null || collider.bounds.SqrDistance(center) > radius * radius ||
                (!physicMaterials.Contains(collider.sharedMaterial) && !terrainObjects.Contains(collider.gameObject))) continue;
            Mesh before = collider.sharedMesh;
            Mesh written = Deform(before, collider.transform);
            if (written == null) continue;
            collider.sharedMesh = written;
            meshPatches.Add(new MeshPatch { Collider = collider, Before = before, Written = written });
        }
        if (heightMap != null && originals.Count != 0) heightMap.SetDirty();

        Mesh Deform(Mesh source, Transform transform)
        {
            var identity = (source, transform.localToWorldMatrix);
            if (originals.TryGetValue(identity, out Mesh existing)) return existing;
            if (source.vertexCount > vertexBudget || source.vertexCount > 500000) return null;
            Mesh copy = ReadableCopy(source);
            if (copy == null) return null;
            Vector3[] points = copy.vertices;
            Vector3[] normals = copy.normals;
            var untouched = new bool[points.Length];
            int changed = 0;
            // No height cut: CraterSurface is continuous in x/z, so the old |dy| > 600 cut only tore seams on hillsides.
            for (int i = 0; i < points.Length; i++)
            {
                Vector3 world = transform.TransformPoint(points[i]);
                float dx = world.x - center.x, dz = world.z - center.z;
                float distance = Mathf.Sqrt(dx * dx + dz * dz) / radius;
                if (distance >= 1f) { untouched[i] = true; continue; }
                world.y = CraterSurface(world.y, center.y, distance);
                points[i] = transform.InverseTransformPoint(world);
                changed++;
            }
            if (changed == 0) { UnityEngine.Object.Destroy(copy); return null; }
            copy.vertices = points;
            copy.RecalculateNormals(); copy.RecalculateBounds();
            // Whole-tile RecalculateNormals re-lit every untouched vertex too, showing tile seams far outside the crater.
            if (normals.Length == points.Length)
            {
                Vector3[] written = copy.normals;
                for (int i = 0; i < written.Length; i++) if (untouched[i]) written[i] = normals[i];
                copy.normals = written;
            }
            originals.Add(identity, copy);
            vertexBudget -= source.vertexCount;
            return copy;
        }
    }

    private static void RefreshHeightMap(MeshRenderer renderer)
    {
        TerrainHeightMap heightMap = SceneSingleton<TerrainHeightMap>.i;
        if (heightMap == null || renderer == null) return;
        TerrainHeightMap.Entry found = null;
        foreach (TerrainHeightMap.Entry entry in heightMap.allEntries)
            if (entry.renderer == renderer) { found = entry; break; }
        if (found == null) return;

        heightMap.UnregisterInternal(renderer);
        heightMap.RegisterInternal(new TerrainHeightMap.RenderFilter(renderer, found.submeshFilter, found.type));
        heightMap.SetDirty();
    }

    private static Mesh ReadableCopy(Mesh source)
    {
        if (source.isReadable) return UnityEngine.Object.Instantiate(source);
        if (!SystemInfo.supportsAsyncGPUReadback || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return null;
        Mesh copy = null;
        try
        {
            copy = new Mesh { name = source.name + " / SA-74N crater" };
            copy.SetVertexBufferParams(source.vertexCount, source.GetVertexAttributes());
            for (int stream = 0; stream < source.vertexBufferCount; stream++)
            {
                using (GraphicsBuffer buffer = source.GetVertexBuffer(stream))
                {
                    if ((long)buffer.count * buffer.stride > 64000000) { UnityEngine.Object.Destroy(copy); return null; }
                    var request = AsyncGPUReadback.Request(buffer);
                    request.WaitForCompletion();
                    if (request.hasError) { UnityEngine.Object.Destroy(copy); return null; }
                    byte[] bytes = request.GetData<byte>().ToArray();
                    copy.SetVertexBufferData(bytes, 0, 0, bytes.Length, stream, MeshUpdateFlags.DontRecalculateBounds);
                }
            }
            using (GraphicsBuffer buffer = source.GetIndexBuffer())
            {
                if ((long)buffer.count * buffer.stride > 24000000) { UnityEngine.Object.Destroy(copy); return null; }
                var request = AsyncGPUReadback.Request(buffer);
                request.WaitForCompletion();
                if (request.hasError) { UnityEngine.Object.Destroy(copy); return null; }
                byte[] bytes = request.GetData<byte>().ToArray();
                copy.SetIndexBufferParams(buffer.count, source.indexFormat);
                copy.SetIndexBufferData(bytes, 0, 0, bytes.Length, MeshUpdateFlags.DontRecalculateBounds);
            }
            copy.subMeshCount = source.subMeshCount;
            for (int i = 0; i < source.subMeshCount; i++) copy.SetSubMesh(i, source.GetSubMesh(i), MeshUpdateFlags.DontRecalculateBounds);
            copy.bounds = source.bounds;
            return copy;
        }
        catch (System.Exception e)
        {
            if (copy != null) UnityEngine.Object.Destroy(copy);
            Plugin.Logger?.LogWarning("[Vanguard] SA-74N terrain tile readback: " + e.Message);
            return null;
        }
    }

    private void MakeScorch(Vector3 center, float radius, float coreRadius)
    {
        GameObject prefab = GameAssets.i != null ? GameAssets.i.scorchMarkDecal : null;
        if (prefab == null || Sa74NativeGround.SootMaterial == null) return;
        GameObject root = UnityEngine.Object.Instantiate(prefab, Datum.origin, false);
        root.name = "SA-74N persistent native soot";
        root.transform.SetPositionAndRotation(center, Quaternion.LookRotation(Vector3.up));
        if (!root.TryGetComponent<DecalProjector>(out var projector)) { UnityEngine.Object.Destroy(root); return; }
        Soot(projector, radius);
        // Second projector stacked over the basin (child, so it is destroyed with the root): reads near-black from altitude.
        GameObject core = UnityEngine.Object.Instantiate(prefab, root.transform, false);
        core.name = "SA-74N soot core";
        core.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        if (core.TryGetComponent<DecalProjector>(out var coreProjector)) Soot(coreProjector, coreRadius);
        scars.Add(root);

        static void Soot(DecalProjector decal, float size)
        {
            decal.material = Sa74NativeGround.SootMaterial;
            decal.size = new Vector3(size * 2f, size * 2f, 3000f);
            decal.drawDistance = 90000f;
            decal.fadeScale = .1f;
            decal.fadeFactor = 1f;
        }
    }

    internal void Clear()
    {
        for (int i = meshPatches.Count - 1; i >= 0; i--)
        {
            MeshPatch patch = meshPatches[i];
            if (patch.Filter != null && patch.Filter.sharedMesh == patch.Written)
            {
                patch.Filter.sharedMesh = patch.Before;
                RefreshHeightMap(patch.Filter.GetComponent<MeshRenderer>());
            }
            if (patch.Collider != null && patch.Collider.sharedMesh == patch.Written) patch.Collider.sharedMesh = patch.Before;
        }
        var destroyed = new HashSet<Mesh>();
        foreach (MeshPatch patch in meshPatches)
            if (patch.Written != null && destroyed.Add(patch.Written)) UnityEngine.Object.Destroy(patch.Written);
        meshPatches.Clear();
        for (int i = patches.Count - 1; i >= 0; i--)
        {
            Patch patch = patches[i];
            if (patch.Data == null) continue;
            try
            {
                int height = patch.Before.GetLength(0), width = patch.Before.GetLength(1);
                float[,] current = patch.Data.GetHeights(patch.X, patch.Z, width, height);
                for (int row = 0; row < height; row++)
                    for (int col = 0; col < width; col++)
                    {
                        float external = current[row, col] - patch.Written[row, col];
                        current[row, col] = Mathf.Clamp01(patch.Before[row, col] + (Mathf.Abs(external) > .0001f ? external : 0f));
                    }
                patch.Data.SetHeightsDelayLOD(patch.X, patch.Z, current);
                patch.Data.SyncHeightmap();
            }
            catch (System.Exception e) { Plugin.Logger?.LogWarning("[Vanguard] SA-74N terrain restore: " + e.Message); }
        }
        patches.Clear();
        foreach (GameObject scar in scars) if (scar != null) UnityEngine.Object.Destroy(scar);
        scars.Clear();
        strikes = 0;
    }
}

internal sealed class Sa74Destruction : MonoBehaviour, ISceneService
{
    // Index work is plain distance math; collapses spawn native ruin prefabs and sync state, so they get the tighter budget.
    internal const int DeathBudget = 16, IndexBudget = 4096, VerificationBudget = 8192;
    private const float ForestStep = 2000f;
    internal static Sa74Destruction Instance;

    private sealed class Target
    {
        internal Building Building;
        internal MapBuilding MapBuilding;
        internal MapBuildingSet Set;
        internal int Index;
        internal GlobalPosition Position;
    }
    private readonly struct Candidate
    {
        internal readonly Target Target;
        internal readonly float Distance;
        internal Candidate(Target target, float distance) { Target = target; Distance = distance; }
    }
    private sealed class CandidateOrder : IComparer<Candidate>
    {
        internal static readonly CandidateOrder Instance = new CandidateOrder();
        public int Compare(Candidate a, Candidate b) => a.Distance.CompareTo(b.Distance);
    }
    private sealed class Front
    {
        internal Sa74Fallout.Site Site;
        internal readonly List<Candidate> Buildings = new List<Candidate>();
        internal int Indexed, Next;
        internal bool Sorted;
        internal float ClearedRadius;
    }
    private sealed class Forest
    {
        internal TreeRenderer Renderer;
        internal GraphicsBuffer Buffer;
        internal AsyncGPUReadbackRequest Capture, Verification;
        internal bool Capturing, Verifying, Restore;
        internal Vector3[] Before, After;
        internal int Count, Cursor, Burned, Remaining, VerificationRound;
    }

    private readonly List<Target> targets = new List<Target>();
    private readonly HashSet<int> known = new HashSet<int>();
    private readonly List<Front> fronts = new List<Front>();
    private readonly List<Forest> forests = new List<Forest>();
    private CommandBuffer clearCommands;
    private RenderTexture beforeBlastMap;
    private RenderTexture capturedBlastMap;
    private uint epoch;
    private bool searched, verifyRequested, reportedFailure;
    private int forestCursor, frontCursor, verificationRound;
    internal bool Ready => searched && (GameManager.IsHeadless || forests.Count != 0);

    private void Awake() { Instance = this; epoch = Sa74Fallout.Epoch; }

    internal static void Observe(Sa74Fallout.Site site)
    {
        if (Instance == null || site == null) return;
        Instance.ObserveSite(site);
    }

    private void ObserveSite(Sa74Fallout.Site site)
    {
        if (epoch != Sa74Fallout.Epoch) { ResetAftermath(); epoch = Sa74Fallout.Epoch; }
        for (int i = 0; i < fronts.Count; i++) if (fronts[i].Site.Id == site.Id) return;
        CaptureForest();
        if (!searched)
        {
            searched = true;
            if (GameAccess.IsServer())
            {
                foreach (Building building in UnityEngine.Object.FindObjectsOfType<Building>()) Register(building);
                foreach (MapBuilding building in UnityEngine.Object.FindObjectsOfType<MapBuilding>())
                    Register(building, building.buildingSet, building.index);
            }
        }
        fronts.Add(new Front { Site = site });
    }

    internal static void Register(Building building)
    {
        Sa74Destruction service = Instance;
        if (service == null || building == null || !GameAccess.IsServer() || !building.gameObject.scene.IsValid() ||
            !service.known.Add(building.GetInstanceID())) return;
        service.targets.Add(new Target { Building = building, Position = building.transform.position.ToGlobalPosition() });
    }

    internal static void Register(MapBuilding building, MapBuildingSet set, int index)
    {
        Sa74Destruction service = Instance;
        if (service == null || building == null || set == null || !GameAccess.IsServer() ||
            !building.gameObject.scene.IsValid() || !service.known.Add(building.GetInstanceID())) return;
        service.targets.Add(new Target { MapBuilding = building, Set = set, Index = index,
            Position = building.transform.position.ToGlobalPosition() });
    }

    private void CaptureForest()
    {
        if (GameManager.IsHeadless || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return;
        DetailRenderer detail = SceneSingleton<DetailRenderer>.i;
        if (detail == null) return;
        TreeRenderer[] renderers = detail.treeRenderers;
        if (renderers == null) return;
        foreach (TreeRenderer renderer in renderers)
        {
            if (renderer == null) continue;
            GraphicsBuffer buffer = renderer.treePositionBuffer;
            if (buffer == null || !buffer.IsValid()) continue;
            bool captured = false;
            for (int i = 0; i < forests.Count; i++) if (forests[i].Buffer == buffer) { captured = true; break; }
            if (captured) continue;
            Forest forest = new Forest { Renderer = renderer, Buffer = buffer,
                Count = renderer.PositionData != null ? renderer.PositionData.bytes.Length / 12 : buffer.count };
            if (SystemInfo.supportsAsyncGPUReadback)
            {
                forest.Capture = AsyncGPUReadback.Request(buffer);
                forest.Capturing = true;
            }
            forests.Add(forest);
        }
        BlastManager blast = SceneSingleton<BlastManager>.i;
        if (beforeBlastMap == null && blast != null && blast.Texture != null)
        {
            capturedBlastMap = blast.Texture;
            beforeBlastMap = new RenderTexture(blast.Texture.descriptor) { name = "SA-74N pre-burst vegetation mask" };
            beforeBlastMap.Create();
            Graphics.Blit(blast.Texture, beforeBlastMap);
        }
    }

    private void Update()
    {
        if (Datum.origin == null) return;
        if (epoch != Sa74Fallout.Epoch) { ResetAftermath(); epoch = Sa74Fallout.Epoch; }
        for (int i = 0; i < Sa74Fallout.Sites.Count; i++) ObserveSite(Sa74Fallout.Sites[i]);
        PollForest();
        if (fronts.Count == 0) return;
        if (forests.Count == 0) CaptureForest();

        int indexWork = IndexBudget;
        for (int i = 0; i < fronts.Count && indexWork > 0; i++) Index(fronts[i], ref indexWork);
        int deathWork = DeathBudget, checks = IndexBudget;
        for (int visited = 0; visited < fronts.Count && deathWork > 0 && checks > 0; visited++)
        {
            Front front = fronts[frontCursor++ % fronts.Count];
            Demolish(front, ref deathWork, ref checks);
        }
        ClearOneForestBatch();
    }

    private void Index(Front front, ref int budget)
    {
        if (!GameAccess.IsServer()) return;
        if (front.Indexed == targets.Count) return;
        float radius2 = Sa74Fallout.ShockRadius * Sa74Fallout.ShockRadius;
        while (front.Indexed < targets.Count && budget-- > 0)
        {
            Target target = targets[front.Indexed++];
            float dx = target.Position.x - front.Site.Position.x, dz = target.Position.z - front.Site.Position.z;
            float distance2 = dx * dx + dz * dz;
            if (distance2 > radius2) continue;
            Candidate candidate = new Candidate(target, Mathf.Sqrt(distance2));
            if (front.Sorted)
            {
                int index = front.Buildings.BinarySearch(front.Next, front.Buildings.Count - front.Next, candidate, CandidateOrder.Instance);
                front.Buildings.Insert(index < 0 ? ~index : index, candidate);
            }
            else front.Buildings.Add(candidate);
        }
        if (front.Indexed == targets.Count && !front.Sorted)
        {
            front.Buildings.Sort(CandidateOrder.Instance);
            front.Sorted = true;
        }
    }

    private void Demolish(Front front, ref int budget, ref int checks)
    {
        if (!GameAccess.IsServer() || !front.Sorted) return;
        float radius = Sa74Fallout.FrontRadius(Time.time - front.Site.Started);
        while (front.Next < front.Buildings.Count && checks-- > 0 && budget > 0)
        {
            Candidate candidate = front.Buildings[front.Next];
            if (candidate.Distance > radius) break;
            front.Next++;
            Target target = candidate.Target;
            try
            {
                if (target.Building != null && !target.Building.disabled)
                {
                    budget--;
                    target.Building.DisableUnit();
                }
                else if (target.MapBuilding != null && target.Set != null && target.Set.IsServer &&
                    target.Index >= 0 && target.Index < target.Set.buildingStates.Count && target.Set.buildingStates[target.Index])
                {
                    budget--;
                    target.Set.DestroyBuilding(target.Index);
                }
            }
            catch (Exception error)
            {
                // One broken building must not stall the front for the rest of the map.
                if (!reportedFailure) Debug.LogWarning("[Vanguard] SA-74N skipped a building collapse: " + error.Message);
                reportedFailure = true;
            }
        }
    }

    private void ClearOneForestBatch()
    {
        DetailRenderer detail = SceneSingleton<DetailRenderer>.i;
        if (detail == null || forests.Count == 0) return;
        DetailRenderer.ArgBuffer arguments = detail.argHelper;
        for (int visited = 0; visited < fronts.Count; visited++)
        {
            Front front = fronts[forestCursor++ % fronts.Count];
            float radius = Sa74Fallout.FrontRadius(Time.time - front.Site.Started);
            bool complete = radius >= Sa74Fallout.ShockRadius;
            if (radius <= front.ClearedRadius || (!complete && radius - front.ClearedRadius < ForestStep && front.ClearedRadius > 0f)) continue;
            if (clearCommands == null) clearCommands = new CommandBuffer { name = "SA-74N advancing forest front" };
            clearCommands.Clear();
            int commands = 0;
            for (int i = 0; i < forests.Count; i++)
            {
                Forest forest = forests[i];
                if (forest.Renderer == null || !forest.Buffer.IsValid()) continue;
                float scale = forest.Renderer.clearTreeRadiusMultiplier;
                if (scale <= 0f) continue;
                DetailRenderer.RendererOffsets offsets = arguments.GetRenderer(forest.Renderer.ArgIndex);
                if (offsets.Buffer == null || !offsets.Buffer.IsValid()) continue;
                forest.Renderer.ClearTrees(clearCommands, offsets, new BlastManager.DetailBlast(front.Site.Position, radius / scale));
                commands++;
            }
            if (commands == 0) return;
            Graphics.ExecuteCommandBuffer(clearCommands);
            front.ClearedRadius = radius;
            if (complete) RequestVerification();

            break;
        }
    }

    private void PollForest()
    {
        int budget = VerificationBudget;
        for (int i = 0; i < forests.Count; i++)
        {
            Forest forest = forests[i];
            if (forest.Capturing && forest.Capture.done)
            {
                forest.Capturing = false;
                if (!forest.Capture.hasError) forest.Before = forest.Capture.GetData<Vector3>().ToArray();
            }
            if (forest.Restore && forest.Before != null)
            {
                if (forest.Buffer.IsValid()) forest.Buffer.SetData(forest.Before);
                forest.Restore = false;
            }
            if (verifyRequested && forest.VerificationRound != verificationRound && !forest.Verifying &&
                forest.After == null && forest.Before != null && forest.Buffer.IsValid())
            {
                forest.Verification = AsyncGPUReadback.Request(forest.Buffer);
                forest.Verifying = true;
                forest.VerificationRound = verificationRound;
                forest.Cursor = forest.Burned = forest.Remaining = 0;
            }
            if (forest.Verifying && forest.Verification.done)
            {
                forest.Verifying = false;
                if (!forest.Verification.hasError) forest.After = forest.Verification.GetData<Vector3>().ToArray();
            }
            if (forest.After != null)
            {
                int count = Math.Min(forest.Count, Math.Min(forest.Before.Length, forest.After.Length));
                while (forest.Cursor < count && budget-- > 0)
                {
                    int at = forest.Cursor++;
                    Vector3 before = forest.Before[at], after = forest.After[at];
                    if (!Covered(before.x, before.z)) continue;
                    if (before != after) forest.Burned++;
                    else if (before.y > -9000f) forest.Remaining++;
                }
                if (forest.Cursor == count) forest.After = null;
            }
        }
        if (verifyRequested)
        {
            bool waiting = false;
            for (int i = 0; i < forests.Count; i++)
                if (forests[i].Capturing || forests[i].Verifying || forests[i].After != null ||
                    forests[i].Before != null && forests[i].VerificationRound != verificationRound) waiting = true;
            if (!waiting) verifyRequested = false;
        }
    }

    private bool Covered(float x, float z)
    {
        for (int i = 0; i < fronts.Count; i++)
        {
            Front front = fronts[i];
            float dx = x - front.Site.Position.x, dz = z - front.Site.Position.z;
            if (dx * dx + dz * dz <= front.ClearedRadius * front.ClearedRadius) return true;
        }
        return false;
    }

    internal static void RequestVerification()
    {
        if (Instance == null) return;
        Instance.verificationRound++;
        Instance.verifyRequested = true;
    }

    internal static void Reset()
    {
        if (Instance != null) Instance.ResetAftermath();
    }

    private void ResetAftermath()
    {
        fronts.Clear();
        foreach (Forest forest in forests)
        {
            if (forest.Before != null && forest.Buffer.IsValid()) forest.Buffer.SetData(forest.Before);
            else if (forest.Capturing) forest.Restore = true;
            forest.Burned = forest.Cursor = forest.Remaining = 0;
            forest.After = null;
            forest.Verifying = false;
        }
        if (beforeBlastMap != null && capturedBlastMap != null) Graphics.Blit(beforeBlastMap, capturedBlastMap);
        DetailRenderer.DatumShifted = true;
        verifyRequested = false;
        forestCursor = frontCursor = 0;
        epoch = Sa74Fallout.Epoch;
    }

    public void ResetForScene()
    {
        ResetAftermath();
        targets.Clear();
        known.Clear();
        forests.Clear();
        searched = reportedFailure = false;
        clearCommands?.Clear();
        if (beforeBlastMap != null) { beforeBlastMap.Release(); UnityEngine.Object.Destroy(beforeBlastMap); }
        beforeBlastMap = capturedBlastMap = null;
    }

    private void OnDestroy()
    {
        ResetForScene();
        if (Instance == this) Instance = null;
        clearCommands?.Release();
    }
}
