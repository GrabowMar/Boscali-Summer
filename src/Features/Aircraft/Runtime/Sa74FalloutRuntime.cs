using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Effects.PostFx;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Util;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using NuclearOption.Effects;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Keeps the list of SA-74N nuclear detonations and shows their aftermath: flash, fallout, nuclear winter sky, ash and
/// Geiger crackle; only the host may set one off.
/// </summary>
[DefaultExecutionOrder(2000)]
internal sealed class Sa74Fallout : MonoBehaviour, ISceneService
{
    internal const float DefaultYieldKilotons = 74000f;
    // Default-yield (74 Mt) crater lip radius; also used by the aftermath wildfire exclusion.
    internal const float CraterRadius = 1600f;
    internal const int MaxSites = 16;

    internal sealed class Site
    {
        internal uint Id;
        internal GlobalPosition Position;
        internal float Started;
        internal float GroundClearance;
        internal uint Owner;
        internal float YieldKilotons;
        internal float BurstHeightM;
        internal bool IsWaterBurst;
        internal float WindDirX;
        internal float WindDirZ;
    }

    internal static Sa74Fallout Instance { get; private set; }
    internal static readonly List<Site> Sites = new List<Site>();
    internal static uint Epoch = 1;
    internal static int Events;
    private static uint nextId;
    private static uint lastReceivedId;

    private readonly Sa74FalloutTerrain terrain = new Sa74FalloutTerrain();
    private readonly List<GameObject> blasts = new List<GameObject>();
    private readonly List<GameObject> vfxHosts = new List<GameObject>();
    private GameObject dressing;
    private Sa74AshFall ashFall;
    private VolumeProfile profile;
    private Volume volume;
    private ColorAdjustments grade;
    private WhiteBalance balance;
    private SplitToning split;
    private Bloom bloom;
    private FilmGrain radiationGrain;
    private Vignette radiationVignette;
    private float radiationGrainBase;
    private Light flashLight;
    private Light capBounceLight;
    private Light craterBounceLight;
    private bool capLightRegistered;
    internal float falloutBlend;
    private float flashExposure, winterBlend, darkBlend, fireBlend, nightBlend;
    private Color beforeFogColor, writtenFogColor, beforeSunColor, writtenSunColor;
    private Color beforeAmbientSky, writtenAmbientSky, beforeAmbientEquator, writtenAmbientEquator, beforeAmbientGround, writtenAmbientGround;
    private float radiationStrength, beforeFog, writtenFog, beforeAmbient, writtenAmbient, beforeSun, writtenSun;
    private static readonly int NukeSunId = Shader.PropertyToID("_NukeSun");
    private static readonly int NukeAirId = Shader.PropertyToID("_NukeAir");
    private static readonly int NukeAtmoId = Shader.PropertyToID("_NukeAtmo");
    private static readonly int NukeSite0Id = Shader.PropertyToID("_NukeSite0");
    private Light hazeSun;
    private bool hazeApplied;
    private Material beforeSkybox, falloutSkybox;
    private static readonly string[] SkyColours = { "_SkyColor", "_SkyColorAzimuth", "_SkyColorBright", "_SkyColorHorizon" };
    private readonly Color[] beforeSkyColours = new Color[SkyColours.Length];
    private Sa74AtmosphereSample atmo;
    private LevelInfo winterLevel;
    private float beforeConditions, beforeCloudHeight;
    private bool winterCaptured;

    // At night the scene is already dark: most of the ash darkening is eased off so it stays playable without NVG.
    internal float AtmosphereExposure => atmo.ExposureOffsetEv;

    private void Awake() => Instance = this;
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
    internal static float FrontRadius(float age, float yieldKt) => Sa74BlastShape.FrontRadius(age, yieldKt, ShockRadius);

    internal static void Detonate(Vector3 position, Unit source, float yieldKt = DefaultYieldKilotons, float burstHeightM = 0f)
    {
        if (!GameAccess.IsServer() || Instance == null || Datum.origin == null || !Finite(position)) return;
        if (Sites.Count >= MaxSites)
        {
            ModLog.WarnOnce("sa74.sites.capped", "SA-74N detonation ignored: site cap of " + MaxSites + " reached.");
            return;
        }
        float safeYield = float.IsFinite(yieldKt) && yieldKt > 1f ? yieldKt : DefaultYieldKilotons;
        float safeBurstH = float.IsFinite(burstHeightM) && burstHeightM >= 0f ? burstHeightM : 0f;
        ResolveWind(out float windX, out float windZ);

        Events++;
        var site = new Site
        {
            Id = ++nextId,
            Position = position.ToGlobalPosition(),
            Started = Time.time,
            Owner = source != null ? source.persistentID.Id : 0,
            YieldKilotons = safeYield,
            BurstHeightM = safeBurstH,
            WindDirX = windX,
            WindDirZ = windZ
        };

        Sites.Add(site);
        Sa74Exposure.Begin(site, position);
        Instance.ApplySite(site, true);
        Sa74Net.Broadcast(site);
        BuildingDamageService.NotifyExplosiveImpact(site.Position, safeYield * 1e6f, new PersistentID { Id = site.Owner });
    }

    internal static bool Finite(Vector3 p) => !float.IsNaN(p.x) && !float.IsNaN(p.y) && !float.IsNaN(p.z) &&
        !float.IsInfinity(p.x) && !float.IsInfinity(p.y) && !float.IsInfinity(p.z) && p.sqrMagnitude < 1e14f;

    internal static void Receive(uint epoch, uint id, Vector3 global, float age, uint owner, int events,
        float yieldKt = DefaultYieldKilotons, float burstHeightM = 0f)
    {
        if (Instance == null || Datum.origin == null || !Finite(global) || id == 0 || age < 0f || age > 864000f) return;
        if (Epoch != epoch) { Instance.Clear(); Epoch = epoch; }
        if (Sites.Count >= MaxSites) return;
        Events = Math.Max(Events, events);
        if (Sites.Exists(s => s.Id == id)) return;
        lastReceivedId = Math.Max(lastReceivedId, id);

        float safeYield = float.IsFinite(yieldKt) && yieldKt > 1f ? yieldKt : DefaultYieldKilotons;
        float safeBurstH = float.IsFinite(burstHeightM) && burstHeightM >= 0f ? burstHeightM : 0f;
        ResolveWind(out float windX, out float windZ);

        var site = new Site
        {
            Id = id,
            Position = new GlobalPosition(global),
            Started = Time.time - age,
            Owner = owner,
            YieldKilotons = safeYield,
            BurstHeightM = safeBurstH,
            WindDirX = windX,
            WindDirZ = windZ
        };
        Sites.Add(site);
        Instance.ApplySite(site, age < 2f);
    }

    internal static void ClearForCheat()
    {
        if (Instance == null) return;
        Instance.Clear();
        unchecked { Epoch++; }
    }

    private static void ResolveWind(out float windX, out float windZ)
    {
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        Vector3 wind = level != null ? level.windVelocity : Vector3.zero;
        float len = Mathf.Sqrt(wind.x * wind.x + wind.z * wind.z);
        if (len > 0.05f)
        {
            windX = wind.x / len;
            windZ = wind.z / len;
        }
        else
        {
            windX = 0.8f;
            windZ = 0.6f;
        }
    }

    private void ApplySite(Site site, bool explosion)
    {
        Sa74Destruction.Observe(site);
        float age = Mathf.Max(0f, Time.time - site.Started);
        RadioAftermath.Observe(Epoch, site.Id, Time.time, age);
        NuclearAftermath.Observe(Epoch, site.Id, site.Position.x, site.Position.y, site.Position.z, Time.time, age);

        Vector3 at = site.Position.ToLocalPosition();
        Sa74FalloutTerrain.SampleSurface(at, out float surfaceY, out bool isWaterSurface);
        site.GroundClearance = Mathf.Max(0f, at.y - surfaceY);
        Sa74BlastZones zones = Sa74BlastShape.ZoneRadii(site.YieldKilotons, site.BurstHeightM);
        site.IsWaterBurst = isWaterSurface &&
            (site.BurstHeightM <= Mathf.Max(1500f, zones.FireballMax * 0.45f) || site.GroundClearance <= zones.FireballMax * 0.9f);

        if (explosion)
        {
            WeatherState.ReportNuclearFlash(site.Position.AsVector3(), site.YieldKilotons, Time.time);
            NativeBlast(site, at);
        }
        else
        {
            var detailBlasts = SceneSingleton<NuclearOption.Effects.BlastManager>.i;
            if (detailBlasts != null) detailBlasts.AddBlast(site.Position, ShockRadius * .5f);
        }

        if (!Application.isBatchMode && age < Sa74BlastShape.MaximumVisualAge)
        {
            var vfxHost = new GameObject("SA-74N Thermonuclear VFX / " + site.Id);
            vfxHost.transform.SetParent(Datum.origin, false);
            vfxHost.transform.position = new Vector3(at.x, surfaceY, at.z);
            Sa74ThermonuclearVfx vfx = vfxHost.AddComponent<Sa74ThermonuclearVfx>();
            vfx.Initialize(site, surfaceY);
            vfxHosts.Add(vfxHost);
        }

        terrain.Scar(at, zones, site, surfaceY, isWaterSurface);
        CaptureWinter();
        if (!Application.isBatchMode) EnsureDressing();
        Sa74BlastAudio.Observe(site, explosion);
    }

    private void NativeBlast(Site site, Vector3 at)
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
            bool surface = site.GroundClearance <= 120f;
            effect = surface ? warhead.terrainEffect : warhead.airEffect;
            if (effect == null) effect = surface ? warhead.airEffect : warhead.terrainEffect;
        }

        GameObject blast = effect != null ? UnityEngine.Object.Instantiate(effect, Datum.origin) : new GameObject("SA-74N blast");
        if (effect == null) blast.transform.SetParent(Datum.origin, false);
        blast.name = "SA-74N FLASHBACK / " + Mathf.RoundToInt(site.YieldKilotons * 0.001f) + " Mt";
        bool waterContact = site.IsWaterBurst && at.y < Datum.LocalSeaY + 1f;
        Vector3 visualPosition = at;
        if (waterContact) visualPosition.y = Datum.LocalSeaY + 8f;
        blast.transform.SetPositionAndRotation(visualPosition, Quaternion.LookRotation(Vector3.up));
        Sa74NativeGround.Prepare(blast, site.YieldKilotons, !site.IsWaterBurst && site.GroundClearance <= 120f);

        // Disable vanilla donor MushroomCloud, BaseCloud particles, lights, and flares; Sa74ThermonuclearVfx owns visuals.
        foreach (MushroomCloud cloud in blast.GetComponentsInChildren<MushroomCloud>(true))
            if (cloud != null) cloud.enabled = false;
        foreach (MonoBehaviour component in blast.GetComponentsInChildren<MonoBehaviour>(true))
            if (component != null && component.GetType().Name == "LightAnimation") component.enabled = false;
        foreach (Light light in blast.GetComponentsInChildren<Light>(true))
            if (light != null) { light.enabled = false; light.intensity = 0f; }
        // The donor's lens flare stays on: the game drives it from its mushroom curve, which is off, so the flash drives it here.
        foreach (LensFlareComponentSRP flare in blast.GetComponentsInChildren<LensFlareComponentSRP>(true))
        {
            if (flare == null) continue;
            flare.intensity = 0f;
            blast.AddComponent<Sa74NativeFlare>().Initialize(flare, site.Id, site.YieldKilotons);
        }
        foreach (ParticleSystem particles in blast.GetComponentsInChildren<ParticleSystem>(true))
        {
            if (particles == null) continue;
            particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var emission = particles.emission;
            emission.enabled = false;
        }
        foreach (Renderer renderer in blast.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer == null) continue;
            renderer.enabled = false;
            if (renderer.name == "BaseCloud") renderer.gameObject.SetActive(false);
        }

        blast.AddComponent<Sa74BlastTag>();
        Shockwave shockwave = blast.GetComponentInChildren<Shockwave>(true);
        if (shockwave == null) shockwave = blast.AddComponent<Shockwave>();
        shockwave.SetOwner(new PersistentID { Id = site.Owner }, site.YieldKilotons);
        blasts.Add(blast);
        UnityEngine.Object.Destroy(blast, Sa74BlastShape.ArrivalSeconds(ShockRadius, site.YieldKilotons) + 45f);
    }

    private float WinterStrength()
    {
        float strength = 0f;
        for (int i = 0; i < Sites.Count; i++)
        {
            Site site = Sites[i];
            float age = Mathf.Max(0f, Time.time - site.Started);
            strength = Mathf.Max(strength, Sa74Effects.WinterIntensity(age, site.YieldKilotons));
        }
        return strength;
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
        split = profile.Add<SplitToning>();
        split.shadows.Override(Color.grey);
        split.highlights.Override(Color.grey);
        split.balance.Override(0f);
        radiationGrain = profile.Add<FilmGrain>();

        radiationGrain.type.Override(FilmGrainLookup.Custom);
        radiationGrain.texture.Override(FeedCamera.Noise());
        radiationGrain.response.Override(.65f);
        radiationGrain.intensity.Override(0f);
        radiationVignette = profile.Add<Vignette>();
        radiationVignette.color.Override(new Color(0.06f, 0.07f, 0.10f)); radiationVignette.smoothness.Override(.78f);
        radiationVignette.intensity.Override(0f);
        volume = dressing.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = .9f;
        volume.sharedProfile = profile;
        bloom = profile.Add<Bloom>();
        bloom.threshold.Override(1.10f); bloom.scatter.Override(.76f);
        bloom.tint.Override(Color.white);
        bloom.highQualityFiltering.Override(true);
        // Only clone the vanilla skybox when Boscali/AtmosphereSky is NOT active; AtmosphereSky reads NuclearAtmosphereState
        // directly to drive physical 360-degree volcanic dust, flash scatter, and firestorm horizon glow without shader conflicts.
        if (RenderSettings.skybox != null &&
            (RenderSettings.skybox.shader == null || RenderSettings.skybox.shader.name != "Boscali/AtmosphereSky"))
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
        var bounceObject = new GameObject("SA-74N cap bounce light");
        bounceObject.transform.SetParent(dressing.transform, false);
        capBounceLight = bounceObject.AddComponent<Light>();
        capBounceLight.type = LightType.Point; capBounceLight.shadows = LightShadows.None;
        capBounceLight.color = new Color(1f, .91f, .72f); capBounceLight.intensity = 0f;
        capBounceLight.range = 120000f; capBounceLight.enabled = false;
        capLightRegistered = false;
        // Dedicated non-ExposureController-registered Point light so glowing crater/firestorm embers light low aircraft and
        // nearby terrain with warm pulsing underglow without triggering native auto-exposure crush.
        var craterLightObject = new GameObject("SA-74N crater ember light");
        craterLightObject.transform.SetParent(dressing.transform, false);
        craterBounceLight = craterLightObject.AddComponent<Light>();
        craterBounceLight.type = LightType.Point; craterBounceLight.shadows = LightShadows.None;
        craterBounceLight.color = new Color(1f, 0.34f, 0.10f); craterBounceLight.intensity = 0f;
        craterBounceLight.range = 24000f; craterBounceLight.enabled = false;
        ashFall = new Sa74AshFall();
    }

    private void UpdateAsh(Camera camera, LevelInfo level, float intensity, float localFire, Light sun)
    {
        if (camera == null || Datum.origin == null) intensity = 0f;
        NuclearAftermath.LocalFallout = intensity;
        if (ashFall == null) return;
        if (intensity < .005f)
        {
            ashFall.Hide();
            return;
        }

        Vector3 wind = level != null ? level.windVelocity : Vector3.zero;
        float ambient = level != null ? Mathf.Clamp01(level.GetAmbientLight() * 2.5f) : 1f;
        Vector3 toSun = sun != null ? -sun.transform.forward : Vector3.up;
        float sunVisible = sun != null && sun.enabled ? Mathf.Clamp01(toSun.y * 4f + .15f) * (1f - .7f * darkBlend) : 0f;
        var input = new Sa74AshInput(wind, intensity, localFire, darkBlend, ambient, toSun, sunVisible);
        ashFall.Tick(camera, in input);
    }

    private void Update() => RestoreHaze();

    private void RestoreHaze()
    {
        if (!hazeApplied) return;
        // Undo only our own writes: a value someone else wrote since LateUpdate becomes the next base.
        if (Mathf.Approximately(RenderSettings.fogDensity, writtenFog)) RenderSettings.fogDensity = beforeFog;
        if (SameColor(RenderSettings.fogColor, writtenFogColor)) RenderSettings.fogColor = beforeFogColor;
        if (Mathf.Approximately(RenderSettings.ambientIntensity, writtenAmbient)) RenderSettings.ambientIntensity = beforeAmbient;
        if (SameColor(RenderSettings.ambientSkyColor, writtenAmbientSky)) RenderSettings.ambientSkyColor = beforeAmbientSky;
        if (SameColor(RenderSettings.ambientEquatorColor, writtenAmbientEquator)) RenderSettings.ambientEquatorColor = beforeAmbientEquator;
        if (SameColor(RenderSettings.ambientGroundColor, writtenAmbientGround)) RenderSettings.ambientGroundColor = beforeAmbientGround;
        if (hazeSun != null && Mathf.Approximately(hazeSun.intensity, writtenSun)) hazeSun.intensity = beforeSun;
        if (hazeSun != null && SameColor(hazeSun.color, writtenSunColor)) hazeSun.color = beforeSunColor;
        hazeSun = null;
        hazeApplied = false;
    }

    private static bool SameColor(Color a, Color b) => ((Vector4)a - (Vector4)b).sqrMagnitude < 1e-10f;
    private static float Luminance(Color c) => c.r * .2126f + c.g * .7152f + c.b * .0722f;

    private static void PublishAftermathLight(Vector4 sun, Vector4 air, Vector4 nukeAtmo, Vector4 nukeSite0)
    {
        Shader.SetGlobalVector(NukeSunId, sun);
        Shader.SetGlobalVector(NukeAirId, air);
        Shader.SetGlobalVector(NukeAtmoId, nukeAtmo);
        Shader.SetGlobalVector(NukeSite0Id, nukeSite0);
    }

    private void AftermathHaze(LevelInfo level, Vector3 primaryGlobal, float primaryGroundGlobalY, float primaryYieldScale,
        float primaryEmberGlow, float earlySunYield, float earlyAmbientYield, float earlyFireballDrive)
    {
        beforeFog = RenderSettings.fogDensity;
        if (beforeFog > .02f)
        {
            PublishAftermathLight(Vector4.zero, Vector4.zero, Vector4.zero, Vector4.zero);
            return;
        }
        beforeFogColor = RenderSettings.fogColor;
        beforeAmbient = RenderSettings.ambientIntensity;
        beforeAmbientSky = RenderSettings.ambientSkyColor;
        beforeAmbientEquator = RenderSettings.ambientEquatorColor;
        beforeAmbientGround = RenderSettings.ambientGroundColor;
        hazeSun = level != null ? level.sun : null;
        if (hazeSun != null)
        {
            beforeSun = hazeSun.intensity;
            beforeSunColor = hazeSun.color;
        }

        // Altitude-layered apocalyptic nuclear haze across the battlefield, capped so already-humid/cloudy maps never
        // multiply into an opaque soup wall hiding the glowing trinitite crater from 1.2-2.2 km away.
        writtenFog = Sa74AtmosphereModel.CappedAftermathFogDensity(beforeFog, atmo.FogScale, atmo.FogFloorDensity);
        RenderSettings.fogDensity = writtenFog;

        // Luminance-aware target fog tint so daytime moves cleanly into bruised copper / cold slate while night stays dark
        // (with a dim crimson firestorm horizon floor when fires rage at night).
        float fogLuminance = Luminance(beforeFogColor);
        float dayScale = Mathf.Clamp(fogLuminance / 0.62f, 0.12f, 1.25f);
        float fireNightFloor = atmo.Firestorm01 * 0.24f;
        Color targetFog = new Color(
            atmo.FogR * Mathf.Max(dayScale, fireNightFloor * 1.30f),
            atmo.FogG * Mathf.Max(dayScale, fireNightFloor * 0.70f),
            atmo.FogB * Mathf.Max(dayScale, fireNightFloor * 0.45f),
            beforeFogColor.a);
        writtenFogColor = Color.Lerp(beforeFogColor, targetFog, atmo.FogBlend);
        RenderSettings.fogColor = writtenFogColor;

        // Trilight ambient tinting: during T+0..20s step down ambient cleanly with cool shadow contrast so hillsides facing
        // away from the blazing fireball fall into dramatic silhouette; later grade into firestorm dusk & cold nuclear winter.
        float combinedAmbientScale = atmo.AmbientScale * earlyAmbientYield;
        writtenAmbient = beforeAmbient * combinedAmbientScale;
        RenderSettings.ambientIntensity = writtenAmbient;
        float skyLum = Mathf.Clamp(Luminance(beforeAmbientSky) / 0.50f, 0.14f, 1.35f);
        float eqLum = Mathf.Clamp(Luminance(beforeAmbientEquator) / 0.48f, 0.14f, 1.35f);
        float gndLum = Mathf.Clamp(Luminance(beforeAmbientGround) / 0.28f, 0.14f, 1.35f);
        float fireEqFloor = atmo.Firestorm01 * 0.28f;
        Color targetSky = new Color(atmo.AmbientSkyR * skyLum, atmo.AmbientSkyG * skyLum, atmo.AmbientSkyB * skyLum, beforeAmbientSky.a);
        Color targetEq = new Color(
            atmo.AmbientEquatorR * Mathf.Max(eqLum, fireEqFloor * 1.20f),
            atmo.AmbientEquatorG * Mathf.Max(eqLum, fireEqFloor * 0.65f),
            atmo.AmbientEquatorB * Mathf.Max(eqLum, fireEqFloor * 0.40f),
            beforeAmbientEquator.a);
        Color targetGnd = new Color(
            atmo.AmbientGroundR * Mathf.Max(gndLum, fireEqFloor * 1.10f),
            atmo.AmbientGroundG * Mathf.Max(gndLum, fireEqFloor * 0.55f),
            atmo.AmbientGroundB * Mathf.Max(gndLum, fireEqFloor * 0.35f),
            beforeAmbientGround.a);
        Color earlyShadowSky = new Color(beforeAmbientSky.r * 0.52f, beforeAmbientSky.g * 0.64f, beforeAmbientSky.b * 0.88f, beforeAmbientSky.a);
        Color earlyShadowEq = new Color(beforeAmbientEquator.r * 0.56f, beforeAmbientEquator.g * 0.64f, beforeAmbientEquator.b * 0.78f, beforeAmbientEquator.a);
        Color earlyShadowGnd = new Color(beforeAmbientGround.r * 0.46f, beforeAmbientGround.g * 0.50f, beforeAmbientGround.b * 0.60f, beforeAmbientGround.a);
        float earlyMix = Mathf.Clamp01(earlyFireballDrive * (1f - atmo.AmbientTintBlend) * (1f - 0.65f * nightBlend));
        writtenAmbientSky = Color.Lerp(Color.Lerp(beforeAmbientSky, earlyShadowSky, earlyMix), targetSky, atmo.AmbientTintBlend);
        writtenAmbientEquator = Color.Lerp(Color.Lerp(beforeAmbientEquator, earlyShadowEq, earlyMix), targetEq, atmo.AmbientTintBlend);
        writtenAmbientGround = Color.Lerp(Color.Lerp(beforeAmbientGround, earlyShadowGnd, earlyMix), targetGnd, atmo.AmbientTintBlend);
        RenderSettings.ambientSkyColor = writtenAmbientSky;
        RenderSettings.ambientEquatorColor = writtenAmbientEquator;
        RenderSettings.ambientGroundColor = writtenAmbientGround;

        Vector4 sunLight = Vector4.zero;
        if (hazeSun != null)
        {
            writtenSun = beforeSun * atmo.SunDim * earlySunYield;
            hazeSun.intensity = writtenSun;
            writtenSunColor = new Color(
                beforeSunColor.r * atmo.SunTintR,
                beforeSunColor.g * atmo.SunTintG,
                beforeSunColor.b * atmo.SunTintB,
                beforeSunColor.a);
            hazeSun.color = writtenSunColor;
            // Publish aftermath sun/ambient state to cloud shaders without folding the temporary early-fireball terrain sun yield into high clouds.
            sunLight = new Vector4(atmo.SunDim * atmo.SunTintR, atmo.SunDim * atmo.SunTintG, atmo.SunDim * atmo.SunTintB, atmo.AmbientScale);
        }
        Vector4 airLight = new Vector4(
            Mathf.Clamp(writtenFog / Mathf.Max(beforeFog, 1e-6f), 1f, 8f),
            Mathf.Clamp(writtenFogColor.r / Mathf.Max(beforeFogColor.r, 1e-3f), .2f, 3f),
            Mathf.Clamp(writtenFogColor.g / Mathf.Max(beforeFogColor.g, 1e-3f), .2f, 3f),
            Mathf.Clamp(writtenFogColor.b / Mathf.Max(beforeFogColor.b, 1e-3f), .2f, 3f));
        Vector4 nukeAtmo = new Vector4(atmo.AshOvercast01, atmo.Firestorm01, atmo.Winter01, primaryEmberGlow);
        Vector4 nukeSite0 = new Vector4(primaryGlobal.x, primaryGroundGlobalY, primaryGlobal.z, primaryYieldScale);
        PublishAftermathLight(sunLight, airLight, nukeAtmo, nukeSite0);
        hazeApplied = true;
        if (falloutSkybox != null && RenderSettings.skybox == falloutSkybox)
            for (int i = 0; i < SkyColours.Length; i++)
            {
                if (!falloutSkybox.HasProperty(SkyColours[i])) continue;
                Color native = beforeSkyColours[i];
                bool isZenith = i == 0 || i == 2;
                float luminance = Luminance(native);
                float lumFloor = Mathf.Max(luminance, isZenith ? 0.36f : 0.42f);
                float skyGlow = Mathf.Max(luminance, 0.34f);
                // Smooth slate-indigo zenith twilight grading into dusty amber horizon so top corners never crush to black.
                Color dirty = isZenith
                    ? new Color(lumFloor * .28f, lumFloor * .30f, lumFloor * .40f, native.a)
                    : new Color(lumFloor * .40f, lumFloor * .36f, lumFloor * .34f, native.a);
                Color ember = isZenith
                    ? new Color(.42f * skyGlow, .24f * skyGlow, .20f * skyGlow, native.a)
                    : new Color(.62f * skyGlow, .34f * skyGlow, .22f * skyGlow, native.a);
                Color dustMix = Color.Lerp(native, dirty, darkBlend * (isZenith ? .74f : .84f));
                falloutSkybox.SetColor(SkyColours[i], Color.Lerp(dustMix, ember, fireBlend * (isZenith ? .28f : .36f)));
            }
    }

    private void LateUpdate()
    {
        if (!Active) return;
        if (!Application.isBatchMode) Sa74PowerCut.Tick();
        CaptureWinter();
        LevelInfo levelNow = NetworkSceneSingleton<LevelInfo>.i;
        Winter(levelNow);
        if (Application.isBatchMode) return;
        EnsureDressing();
        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        Camera camera = cameras != null ? cameras.mainCamera : null;
        if (camera == null) camera = Camera.main;
        bool nv = GameAccess.TryGetNightVisionState(out bool nvSelected, out bool nvActive) && (nvSelected || nvActive);
        if (volume != null) volume.enabled = !nv;
        bool reducedFlashes = WeatherState.ReducedFlashes != null && WeatherState.ReducedFlashes();

        Light sunNow = levelNow != null ? levelNow.sun : null;
        nightBlend = sunNow != null ? 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-.08f, .15f, -sunNow.transform.forward.y)) : 0f;
        Vector3 observerGlobal = camera != null ? camera.transform.position.ToGlobalPosition().AsVector3() : Vector3.zero;
        float cameraAltM = Mathf.Max(0f, observerGlobal.y);

        float illumination = 0f, ember = 0f, actinicMix = 0f, maxPlume = 0f;
        float earlyFireballDrive = 0f, earlySunYield = 1f, earlyAmbientYield = 1f;
        float localFall = 0f, localFire = 0f, oldest = 0f;
        float maxFlash01 = 0f, maxThermal01 = 0f, maxIon01 = 0f;
        Vector3 source = Vector3.zero, emberSource = Vector3.zero;
        Site bestFlashSite = null;
        float bestFlashPulse = 0f;
        float bestFlashAge = 0f;
        float bestLightAge = 0f, bestLightYield = DefaultYieldKilotons;
        float bestThermalStop = 0f;
        Site bestBounceSite = null;
        float bestBounceScore = 0f, bestBounceAge = 0f, bestBouncePulse = 0f, bestBounceIon = 0f, bestBounceEmber = 0f;
        Site primarySite = Sites[Sites.Count - 1];
        float primaryScore = -1f;
        float dominantAtmoScore = -1f;
        Sa74AtmosphereSample dominantAtmo = default;
        float shockRadius = ShockRadius;
        radiationStrength = 0f;
        flashExposure = fireBlend = 0f;

        for (int i = 0; i < Sites.Count; i++)
        {
            Site site = Sites[i];
            float age = Mathf.Max(0f, Time.time - site.Started);
            float decay = Mathf.Clamp(Sa74ExposureMath.FalloutDoseRateFactorFromSeconds(age), 0.015f, 2f);
            oldest = Mathf.Max(oldest, age);
            float pulse = Sa74Flash.DoubleFlash(age, site.YieldKilotons);
            float thermal = Sa74Flash.ThermalPulse(age, site.YieldKilotons);
            float ion = Sa74Flash.IonHalo(age);
            maxFlash01 = Mathf.Max(maxFlash01, pulse);
            maxThermal01 = Mathf.Max(maxThermal01, Mathf.Clamp01(thermal / 0.88f));
            maxIon01 = Mathf.Max(maxIon01, ion);

            Sa74AtmosphereSample siteAtmo = Sa74AtmosphereModel.Evaluate(age, site.YieldKilotons, nightBlend, cameraAltM, site.IsWaterBurst, site.BurstHeightM);
            float atmoScore = siteAtmo.AshDark01 + siteAtmo.Firestorm01 * 0.85f;
            if (atmoScore > dominantAtmoScore)
            {
                dominantAtmoScore = atmoScore;
                dominantAtmo = siteAtmo;
            }
            float pScore = Mathf.Max(pulse * 2.5f, Mathf.Max(siteAtmo.Firestorm01 * 1.4f, 0.25f / (1f + age * 0.005f)));
            if (pScore > primaryScore)
            {
                primaryScore = pScore;
                primarySite = site;
            }

            if (pulse > bestFlashPulse && age < 25f)
            {
                bestFlashPulse = pulse;
                bestFlashSite = site;
                bestFlashAge = age;
            }
            Sa74CloudSample siteKin = Sa74CloudKinematics.Evaluate(age, site.YieldKilotons, site.BurstHeightM);
            float bounceEmber = siteKin.EmberStrength * 0.25f;
            float bounceScore = Mathf.Max(pulse, bounceEmber);
            if (age < 120f && bounceScore > bestBounceScore)
            {
                bestBounceScore = bounceScore;
                bestBounceSite = site;
                bestBounceAge = age;
                bestBouncePulse = pulse;
                bestBounceIon = ion;
                bestBounceEmber = bounceEmber;
            }
            float fire = siteAtmo.Firestorm01;
            fireBlend = Mathf.Max(fireBlend, fire);
            if (camera == null) continue;

            Vector3 siteLocal = site.Position.ToLocalPosition();
            float siteGroundY = siteLocal.y - site.GroundClearance;
            float siteFireballAlt = Mathf.Max(350f, Mathf.Max(site.BurstHeightM, siteKin.CapAltitude * 0.65f));
            Vector3 fireballOrigin = new Vector3(siteLocal.x, siteGroundY + siteFireballAlt, siteLocal.z);
            Vector3 fireOrigin = new Vector3(siteLocal.x, siteGroundY + 350f, siteLocal.z);
            Vector3 toward = fireballOrigin - camera.transform.position;
            float distance = toward.magnitude;
            float proximity = Mathf.Clamp01(1f - distance / shockRadius);
            radiationStrength = Mathf.Max(radiationStrength, proximity * proximity * decay);
            Sa74AtmosphereModel.EarlyFireballContrast(age, site.YieldKilotons, distance, nightBlend, reducedFlashes,
                out float fbDrive, out float fbSunYield, out float fbAmbYield);
            if (fbDrive > earlyFireballDrive)
            {
                earlyFireballDrive = fbDrive;
                earlySunYield = fbSunYield;
                earlyAmbientYield = fbAmbYield;
            }
            float range = Sa74Flash.Range(distance);
            float light = Mathf.Max(pulse * range, fbDrive * 0.92f);
            if (light > illumination)
            {
                illumination = light;
                source = fireballOrigin;
                actinicMix = ion;
                bestLightAge = age;
                bestLightYield = site.YieldKilotons;
            }

            // The burning ground lights the underside of the ash from the site's direction.
            float glow = fire * Sa74Flash.Range(distance * .4f) * .45f;
            if (glow > ember) { ember = glow; emberSource = fireOrigin; }
            float viewDot = Vector3.Dot(camera.transform.forward, toward / Mathf.Max(distance, 1f));
            flashExposure = Mathf.Max(flashExposure, Sa74Flash.ExposureStops(age, site.YieldKilotons, distance, viewDot));
            float thermalStopPulse = Mathf.Clamp01(thermal / 0.88f);
            if (thermalStopPulse > 0.01f)
            {
                float facingWeight = Mathf.SmoothStep(-0.15f, 0.65f, viewDot);
                float rangeWeight = 1f / (1f + (distance / 75000f) * (distance / 75000f));
                bestThermalStop = Mathf.Max(bestThermalStop, Mathf.Pow(thermalStopPulse, 0.52f) * facingWeight * rangeWeight);
            }

            float dx = observerGlobal.x - site.Position.x, dz = observerGlobal.z - site.Position.z;
            float plume = Sa74Plume.Exposure01(dx, dz, site.WindDirX, site.WindDirZ, site.YieldKilotons, age);
            maxPlume = Mathf.Max(maxPlume, plume * decay);
            if (observerGlobal.y < -1f) continue;
            float rangeXZ = Mathf.Sqrt(dx * dx + dz * dz);
            float height = observerGlobal.y - site.Position.y + site.GroundClearance;
            float fall = Sa74Ash.LocalFall(age, plume, rangeXZ, height);
            localFall = Mathf.Max(localFall, site.IsWaterBurst ? .25f * fall : fall);
            if (!site.IsWaterBurst)
                localFire = Mathf.Max(localFire, fire * fall * (1f - Scalar.SmoothStep(3000f, 13000f, rangeXZ)));
        }

        if (bestFlashSite != null && bestFlashPulse > 0.005f)
            WeatherState.ReportNuclearFlash(bestFlashSite.Position.AsVector3(), bestFlashSite.YieldKilotons, bestFlashSite.Started);

        if (reducedFlashes)
        {
            flashExposure = Mathf.Min(flashExposure * 0.16f, 0.5f);
            illumination *= 0.28f;
            actinicMix = 0f;
            maxIon01 = 0f;
        }
        float veil = Mathf.Clamp01(flashExposure / 6f); // 1 = display pegged white

        atmo = dominantAtmo;
        winterBlend = Mathf.Max(WinterStrength(), atmo.Winter01);
        falloutBlend = Sa74Flash.Fallout(oldest);
        darkBlend = Mathf.Max(atmo.AshDark01, winterBlend);
        fireBlend = Mathf.Max(fireBlend, atmo.Firestorm01);

        float primaryAge = Mathf.Max(0f, Time.time - primarySite.Started);
        float primaryYieldKt = primarySite.YieldKilotons;
        float primaryYieldScale = Sa74BlastShape.YieldScale(primaryYieldKt);
        Sa74CloudSample primaryKin = Sa74CloudKinematics.Evaluate(primaryAge, primaryYieldKt, primarySite.BurstHeightM);
        Vector3 primaryLocalPos = primarySite.Position.ToLocalPosition();
        float primaryGroundLocalY = primaryLocalPos.y - primarySite.GroundClearance;
        Vector3 primaryGlobalPos = primarySite.Position.AsVector3();
        float primaryGroundGlobalY = primaryGlobalPos.y - primarySite.GroundClearance;
        float primaryEmberGlow = primarySite.IsWaterBurst ? 0f : Sa74Firestorm.EmberGlow(primaryAge);

        float fireballTempK = Sa74Flash.FireballTemperatureK(primaryAge, primaryYieldKt);
        Vec3 fireballBb = Sa74Flash.BlackbodyRgb(fireballTempK);
        Color primaryFireballColor = new Color(fireballBb.X, fireballBb.Y, fireballBb.Z, 1f);

        float stemLightning01 = 0f;
        if (!reducedFlashes)
        {
            VolumetricMushroomPlume[] plumes = NuclearCloudPlumes.Current;
            for (int i = 0; i < plumes.Length; i++)
                stemLightning01 = Mathf.Max(stemLightning01, plumes[i].StemLightning01);
            stemLightning01 = Mathf.Max(stemLightning01, Sa74CloudKinematics.StemLightningPulse(primaryAge, primarySite.Id));
        }

        float combinedRadiation = Mathf.Clamp01(Mathf.Max(radiationStrength, maxPlume * 0.95f));
        float fireFlicker = Sa74AtmosphereModel.FirestormFlicker(Time.time, reducedFlashes);

        AftermathHaze(levelNow, primaryGlobalPos, primaryGroundGlobalY, primaryYieldScale, primaryEmberGlow,
            earlySunYield, earlyAmbientYield, earlyFireballDrive);
        UpdateAsh(camera, levelNow, localFall, localFire, sunNow);
        terrain.UpdateScars();

        if (grade != null)
        {
            // Prompt white-out on peak 1, then exposure-aware iris stop-down during Peak 2 so sky darkens dramatically
            // into rich cobalt-indigo around the blinding fireball while avoiding double exposure crush alongside ExposureController.
            float promptDazzle = bestFlashSite != null ? Sa74Flash.Dazzle(bestFlashAge) : 0f;
            float promptBoost = Mathf.Min(flashExposure, reducedFlashes ? 0.5f : 6.2f) * promptDazzle;
            float irisStop = Sa74AtmosphereModel.BalancedIrisStopEv(bestThermalStop, nightBlend, CinematicPost.Exposure(), reducedFlashes);
            float displayFlash = promptBoost + irisStop * (1f - promptDazzle);
            float totalExposure = displayFlash + AtmosphereExposure;
            if (Mathf.Abs(totalExposure) > 0.005f) grade.postExposure.Override(totalExposure);
            else grade.postExposure.overrideState = false;

            // Keep color filter restrained so sky/haze preserve depth and hue separation rather than going muddy tan/grey.
            Color filter = Color.Lerp(Color.white, new Color(.88f, .87f, .86f), darkBlend);
            grade.colorFilter.Override(Color.Lerp(filter, new Color(1f, .80f, .60f), fireBlend * .16f));
            grade.contrast.Override(atmo.Contrast + (14f * bestThermalStop + 8f * earlyFireballDrive * (1f - bestThermalStop)) * (1f - 0.6f * nightBlend));
            grade.saturation.Override(atmo.Saturation);
            balance.temperature.Override(atmo.Temperature);
            balance.tint.Override(atmo.Tint);
            // Split tone: cool steel-indigo shadows + restrained warm ember highlights keep aircraft & embers distinct.
            float coolShadows = Mathf.Max(atmo.ShadowCool, earlyFireballDrive * 0.42f * (1f - 0.65f * nightBlend));
            split.shadows.Override(Color.Lerp(Color.grey, new Color(.36f, .50f, .82f), coolShadows));
            split.highlights.Override(Color.Lerp(Color.grey, new Color(1f, .68f, .36f), atmo.HighlightWarm * .62f));
            split.balance.Override(atmo.SplitBalance);

            radiationGrainBase = .05f * combinedRadiation;
            radiationGrain.intensity.Override(radiationGrainBase + atmo.GrainIntensity);
            radiationVignette.intensity.Override(atmo.VignetteIntensity + .08f * combinedRadiation);

            // Keep Peak 2 bloom tightly thresholded so only blazing HDR fireball plasma blooms, never veiling clean sky or terrain in milky haze.
            float flashBloom = Mathf.Min(illumination * 0.85f + promptDazzle * veil * 2.5f + bestThermalStop * 0.42f, 2.8f);
            float bloomAmount = Mathf.Max(flashBloom, atmo.BloomIntensity);
            if (reducedFlashes) bloomAmount = Mathf.Min(bloomAmount, 0.70f);
            bloom.active = bloomAmount > 0.01f;
            if (bloom.active)
            {
                bloom.intensity.Override(bloomAmount);
                float earlyThresh = Mathf.Lerp(1.32f, 0.92f, Mathf.Clamp01(promptDazzle));
                float activeThresh = Mathf.Lerp(atmo.BloomThreshold, earlyThresh, Mathf.Clamp01(Mathf.Max(bestThermalStop, earlyFireballDrive)));
                bloom.threshold.Override(activeThresh);
                bloom.scatter.Override(Mathf.Lerp(.70f, .86f, Mathf.Max(promptDazzle * veil, atmo.Firestorm01 * 0.40f)));
                Color warmBloom = Color.Lerp(Color.white, new Color(1f, 0.72f, 0.44f), atmo.BloomWarmth * 0.65f);
                bloom.tint.Override(Color.Lerp(warmBloom, new Color(0.84f, 0.93f, 1f), Mathf.Clamp01(actinicMix)));
            }
        }

        if (flashLight != null)
        {
            bool flash = illumination > .008f, glowing = !flash && ember > .008f;
            Vector3 lightSource = flash ? source : emberSource;
            flashLight.enabled = flash || glowing;
            flashLight.intensity = flash
                ? Mathf.Min(illumination * 3.6f + veil * 2.0f, 6.2f)
                : Mathf.Min(ember * 1.9f * fireFlicker, 2.3f);
            if (flash)
            {
                Vec3 flashBb = Sa74Flash.BlackbodyRgb(Sa74Flash.FireballTemperatureK(bestLightAge, bestLightYield));
                Color bbColor = new Color(flashBb.X, flashBb.Y, flashBb.Z);
                Color actinic = new Color(0.74f, 0.90f, 1.0f);
                flashLight.color = Color.Lerp(bbColor, actinic, Mathf.Clamp01(actinicMix * 1.3f));
            }
            else
            {
                flashLight.color = new Color(1.0f, 0.36f, 0.12f);
            }
            if (camera != null && (flash || glowing) && (camera.transform.position - lightSource).sqrMagnitude > .001f)
            {
                // Always rake downward across hills from the upper fireball hemisphere (never upward from underground when the
                // camera is higher than ground zero), so blast-facing hillsides blaze while away-facing ridges drop into silhouette.
                Vector3 toCam = camera.transform.position - lightSource;
                Vector3 horiz = new Vector3(toCam.x, 0f, toCam.z);
                float hLen = horiz.magnitude;
                Vector3 rakeDir = hLen > 1f
                    ? (horiz / hLen) * 0.95f + Vector3.down * Mathf.Clamp(-toCam.y / Mathf.Max(hLen, 1f), 0.16f, 0.44f)
                    : Vector3.down;
                flashLight.transform.rotation = Quaternion.LookRotation(rakeDir.normalized);
            }
        }

        if (capBounceLight != null)
        {
            // Drive native ExposureController stop-down and terrain/aircraft bounce light from a single rising point light.
            bool activeBounce = !reducedFlashes && bestBounceSite != null && bestBounceScore > 0.005f;
            if (activeBounce)
            {
                if (!capLightRegistered)
                {
                    ExposureController.RegisterBrightLight(capBounceLight);
                    capLightRegistered = true;
                }
                float bScale = Sa74BlastShape.YieldScale(bestBounceSite.YieldKilotons);
                Sa74CloudSample bKin = Sa74CloudKinematics.Evaluate(bestBounceAge, bestBounceSite.YieldKilotons, bestBounceSite.BurstHeightM);
                Vector3 gzLocal = bestBounceSite.Position.ToLocalPosition();
                float groundY = gzLocal.y - bestBounceSite.GroundClearance;
                float bounceAlt = Mathf.Max(800f * bScale, Mathf.Max(bestBounceSite.BurstHeightM, bKin.CapAltitude * 0.50f));
                capBounceLight.transform.position = new Vector3(gzLocal.x, groundY + bounceAlt, gzLocal.z);
                capBounceLight.range = Mathf.Clamp(80000f * bScale, 80000f, 160000f);
                float peakIntensity = Mathf.Clamp(3.5e9f * bScale * bScale, 6e7f, 6.0e9f);
                capBounceLight.intensity = peakIntensity * Mathf.Clamp01(bestBounceScore);
                Vec3 bBb = Sa74Flash.BlackbodyRgb(Sa74Flash.FireballTemperatureK(bestBounceAge, bestBounceSite.YieldKilotons));
                Color bWarm = new Color(bBb.X, bBb.Y, bBb.Z);
                Color bActinic = new Color(0.76f, 0.90f, 1.0f);
                capBounceLight.color = Color.Lerp(bWarm, bActinic, Mathf.Clamp01(bestBounceIon * 1.4f));
                capBounceLight.enabled = true;
            }
            else
            {
                capBounceLight.intensity = 0f;
                capBounceLight.enabled = false;
            }
        }

        if (craterBounceLight != null)
        {
            bool activeCraterLight = !primarySite.IsWaterBurst && atmo.CraterBounceStrength > 0.01f;
            if (activeCraterLight)
            {
                craterBounceLight.transform.position = new Vector3(primaryLocalPos.x, primaryGroundLocalY + 350f, primaryLocalPos.z);
                craterBounceLight.range = Mathf.Clamp(26000f * primaryYieldScale, 14000f, 34000f);
                craterBounceLight.intensity = 1.8e7f * primaryYieldScale * atmo.CraterBounceStrength * fireFlicker;
                craterBounceLight.color = new Color(1.0f, Mathf.Lerp(0.36f, 0.22f, atmo.Winter01), 0.08f);
                craterBounceLight.enabled = true;
            }
            else
            {
                craterBounceLight.intensity = 0f;
                craterBounceLight.enabled = false;
            }
        }

        NuclearAtmosphereState.Publish(new NuclearAtmosphereSnapshot(
            active: true,
            flash01: reducedFlashes ? Mathf.Min(maxFlash01 * 0.25f, 0.25f) : maxFlash01,
            thermal01: maxThermal01,
            ion01: maxIon01,
            firestorm01: fireBlend,
            ashDark01: darkBlend,
            winter01: winterBlend,
            night01: nightBlend,
            radiationStrength: combinedRadiation,
            localFallout: localFall,
            blackout01: Sa74PowerCut.Blackout01,
            fireballTempK: fireballTempK,
            primarySiteLocalPos: new Vector3(primaryLocalPos.x, primaryGroundLocalY, primaryLocalPos.z),
            primarySiteGlobalPos: new Vector3(primaryGlobalPos.x, primaryGroundGlobalY, primaryGlobalPos.z),
            primaryFireballAltM: Mathf.Max(350f, Mathf.Max(primarySite.BurstHeightM, primaryKin.CapAltitude * 0.65f)),
            primaryFireballRadiusM: primaryKin.FireballRadius,
            primarySiteAge: primaryAge,
            primaryYieldKt: primaryYieldKt,
            primaryYieldScale: primaryYieldScale,
            primaryIsWaterBurst: primarySite.IsWaterBurst,
            stemLightning01: stemLightning01,
            primaryFireballColor: primaryFireballColor,
            sunDim: atmo.SunDim,
            sunTint: new Color(atmo.SunTintR, atmo.SunTintG, atmo.SunTintB, 1f),
            ambientScale: atmo.AmbientScale,
            fogDensity: writtenFog,
            fogColor: writtenFogColor,
            horizonGlowColor: new Color(atmo.HorizonGlowR, atmo.HorizonGlowG, atmo.HorizonGlowB, 1f),
            horizonGlowStrength: atmo.HorizonGlowStrength * fireFlicker,
            ashOvercast01: atmo.AshOvercast01,
            craterEmberGlow: primaryEmberGlow));
    }

    public void ResetForScene() { Clear(); unchecked { Epoch++; } }

    internal void Clear()
    {
        Sa74Destruction.Reset();
        Sa74Exposure.ResetAll();
        Sa74PowerCut.Reset();
        RadioAftermath.Reset();
        NuclearAftermath.Reset();
        NuclearAtmosphereState.Clear();
        Sa74NativeGround.Reset();
        terrain.Clear();
        if (winterCaptured && winterLevel != null) { winterLevel.conditions = beforeConditions; winterLevel.cloudHeight = beforeCloudHeight; }
        RestoreHaze();
        PublishAftermathLight(Vector4.zero, Vector4.zero, Vector4.zero, Vector4.zero);
        if (falloutSkybox != null)
        {
            if (RenderSettings.skybox == falloutSkybox) RenderSettings.skybox = beforeSkybox;
            UnityEngine.Object.Destroy(falloutSkybox);
        }
        beforeSkybox = falloutSkybox = null;
        winterCaptured = false; winterLevel = null;
        foreach (GameObject blast in blasts) if (blast != null) UnityEngine.Object.Destroy(blast);
        blasts.Clear();
        foreach (GameObject vfxHost in vfxHosts) if (vfxHost != null) UnityEngine.Object.Destroy(vfxHost);
        vfxHosts.Clear();
        Sa74ThermonuclearVfx.ResetShared();
        if (dressing != null) UnityEngine.Object.Destroy(dressing);
        if (ashFall != null) ashFall.Dispose();
        ashFall = null;
        if (profile != null) { foreach (VolumeComponent component in profile.components) UnityEngine.Object.Destroy(component); UnityEngine.Object.Destroy(profile); }
        dressing = null; profile = null; volume = null; grade = null; balance = null; split = null; bloom = null; radiationGrain = null; radiationVignette = null; radiationGrainBase = 0f; flashLight = null; capBounceLight = null; craterBounceLight = null; capLightRegistered = false;
        atmo = default;
        flashExposure = winterBlend = falloutBlend = darkBlend = fireBlend = radiationStrength = 0f;
        Sites.Clear(); Events = 0;
        nextId = 0;
        lastReceivedId = 0;
    }

    private void OnDestroy() { Clear(); if (Instance == this) Instance = null; }
}

internal sealed class Sa74BlastTag : MonoBehaviour
{
    internal static int ActiveCount;
    private void Awake() => ActiveCount++;
    private void OnDestroy() => ActiveCount = Mathf.Max(0, ActiveCount - 1);
}

internal sealed class Sa74NativeFlare : MonoBehaviour
{
    private const float Gain = 2.6f;
    private LensFlareComponentSRP flare;
    private uint siteId;
    private float yieldKt;
    private float created;

    internal void Initialize(LensFlareComponentSRP target, uint id, float kilotons)
    {
        flare = target;
        siteId = id;
        yieldKt = kilotons;
        created = Time.time;
    }

    private void LateUpdate()
    {
        if (flare == null) return;
        float age = Time.time - created;
        for (int i = 0; i < Sa74Fallout.Sites.Count; i++)
            if (Sa74Fallout.Sites[i].Id == siteId) { age = Mathf.Max(0f, Time.time - Sa74Fallout.Sites[i].Started); break; }
        bool reduced = WeatherState.ReducedFlashes != null && WeatherState.ReducedFlashes();
        flare.intensity = reduced ? 0f : Gain * Sa74Flash.DoubleFlash(age, yieldKt);
    }
}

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

/// <summary>
/// Digs the SA-74N crater into terrain and ground meshes, lays the burnt scar with glowing embers over it, and puts the
/// original ground back when the aftermath is cleared.
/// </summary>
internal sealed class Sa74FalloutTerrain
{
    private const string VfxBundleName = "BoscaliSummer.Vanguard.sa74n-vfx.bundle";
    private const int ScarAngularSegs = 96;
    private const int ScarRadialRings = 64;

    private static readonly int PropSootColor = Shader.PropertyToID("_SootColor");
    private static readonly int PropAshColor = Shader.PropertyToID("_AshColor");
    private static readonly int PropEmberColor = Shader.PropertyToID("_EmberColor");
    private static readonly int PropEmberGlow = Shader.PropertyToID("_EmberGlow");
    private static readonly int PropCraterFrac = Shader.PropertyToID("_CraterFrac");
    private static readonly int PropRimFrac = Shader.PropertyToID("_RimFrac");
    private static readonly int PropIsAirburst = Shader.PropertyToID("_IsAirburst");
    private static readonly int PropIsWater = Shader.PropertyToID("_IsWater");
    private static readonly int PropAge = Shader.PropertyToID("_Age");
    private static readonly int PropOpacity = Shader.PropertyToID("_Opacity");
    private static readonly RaycastHit[] sampleHits = new RaycastHit[32];

    private sealed class Patch
    {
        internal TerrainData Data;
        internal int X, Z;
        internal float[,] Before, Written;
    }

    private sealed class MeshPatch
    {
        internal MeshFilter Filter;
        internal MeshCollider Collider;
        internal Mesh Before, Written;
    }

    private sealed class ScarVisual
    {
        internal Sa74Fallout.Site Site;
        internal GameObject Host;
        internal Mesh Mesh;
        internal Material Material;
        internal bool IsCustomShader, Water;
        internal float NextUpdate;
    }

    private readonly List<Patch> patches = new List<Patch>();
    private readonly List<MeshPatch> meshPatches = new List<MeshPatch>();
    private readonly List<ScarVisual> scars = new List<ScarVisual>();
    private int strikes;

    internal static void SampleSurface(Vector3 center, out float surfaceY, out bool isWater)
        => SampleSurface(center, null, out surfaceY, out isWater);

    private static void SampleSurface(Vector3 center, Terrain[] terrains, out float surfaceY, out bool isWater)
    {
        float sea = Datum.LocalSeaY;
        surfaceY = sea;
        isWater = true;

        TerrainHeightMap heightMap = SceneSingleton<TerrainHeightMap>.i;
        Vector3 origin = new Vector3(center.x, Mathf.Max(center.y, sea) + 4500f, center.z);
        int count = Physics.RaycastNonAlloc(origin, Vector3.down, sampleHits, 24000f,
            PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);
        float bestLand = float.NegativeInfinity;
        float bestStatic = float.NegativeInfinity;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = sampleHits[i];
            if (hit.collider == null) continue;
            if (IsGround(hit.collider, heightMap))
            {
                if (hit.point.y > bestLand) bestLand = hit.point.y;
                continue;
            }
            if (hit.point.y > bestStatic &&
                hit.collider.GetComponentInParent<Unit>() == null &&
                hit.collider.GetComponentInParent<MapBuilding>() == null)
            {
                bestStatic = hit.point.y;
            }
        }

        if (float.IsNegativeInfinity(bestLand))
        {
            foreach (Terrain t in terrains ?? Terrain.activeTerrains)
            {
                if (t == null || t.terrainData == null) continue;
                Vector3 local = center - t.transform.position;
                Vector3 sz = t.terrainData.size;
                if (local.x < 0f || local.z < 0f || local.x > sz.x || local.z > sz.z) continue;
                float h = t.SampleHeight(center) + t.transform.position.y;
                if (h > bestLand) bestLand = h;
            }
        }

        if (float.IsNegativeInfinity(bestLand))
            bestLand = bestStatic;

        if (!float.IsNegativeInfinity(bestLand) && bestLand > sea + 0.15f)
        {
            surfaceY = bestLand;
            isWater = false;
        }
    }

    internal static bool TrySampleGround(Vector3 center, out float groundY, out bool isWater)
    {
        SampleSurface(center, out groundY, out isWater);
        return true;
    }

    private static bool IsGround(Collider collider, TerrainHeightMap heightMap)
    {
        if (collider is TerrainCollider || (GameAssets.i != null && GameAssets.i.terrainMaterial != null &&
            collider.sharedMaterial == GameAssets.i.terrainMaterial)) return true;
        if (heightMap != null && heightMap.terrainPhysicMaterials != null)
            foreach (PhysicsMaterial material in heightMap.terrainPhysicMaterials)
                if (material != null && material == collider.sharedMaterial) return true;
        return false;
    }

    internal void Scar(Vector3 center, Sa74BlastZones zones, Sa74Fallout.Site site, float surfaceY, bool isWaterSurface)
    {
        if (strikes >= Sa74Fallout.MaxSites || site == null) return;
        strikes++;

        Vector3 groundCenter = new Vector3(center.x, surfaceY, center.z);
        float craterRadius = zones.Crater;
        bool canExcavate = !isWaterSurface && craterRadius > 1f;

        if (canExcavate)
        {
            foreach (Terrain terrain in Terrain.activeTerrains)
            {
                TerrainData data = terrain.terrainData;
                if (data == null || data.heightmapResolution < 3 || data.size.y <= 0f) continue;
                Vector3 local = groundCenter - terrain.transform.position;
                if (local.x + craterRadius < 0f || local.z + craterRadius < 0f || local.x - craterRadius > data.size.x || local.z - craterRadius > data.size.z) continue;

                if (Mathf.Abs(terrain.SampleHeight(groundCenter) + terrain.transform.position.y - groundCenter.y) > 500f) continue;
                int resolution = data.heightmapResolution;
                int x = Mathf.Clamp(Mathf.FloorToInt((local.x - craterRadius) / data.size.x * (resolution - 1)), 0, resolution - 1);
                int z = Mathf.Clamp(Mathf.FloorToInt((local.z - craterRadius) / data.size.z * (resolution - 1)), 0, resolution - 1);
                int maxX = Mathf.Clamp(Mathf.CeilToInt((local.x + craterRadius) / data.size.x * (resolution - 1)), 0, resolution - 1);
                int maxZ = Mathf.Clamp(Mathf.CeilToInt((local.z + craterRadius) / data.size.z * (resolution - 1)), 0, resolution - 1);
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
                        float distance = Mathf.Sqrt(dx * dx + dz * dz) / craterRadius;
                        if (distance >= 1f) continue;
                        float angle = Mathf.Atan2(dz, dx);
                        float original = terrain.transform.position.y + before[row, col] * data.size.y;
                        float sculpted = Sa74CraterMath.SurfaceHeight(original, groundCenter.y, Datum.LocalSeaY,
                            distance, angle, site.YieldKilotons, site.BurstHeightM, site.Id);
                        after[row, col] = Mathf.Clamp01((sculpted - terrain.transform.position.y) / data.size.y);
                    }
                patches.Add(new Patch { Data = data, X = x, Z = z, Before = before, Written = after });
                data.SetHeightsDelayLOD(x, z, after);
                data.SyncHeightmap();
            }
            ExcavateMeshes(groundCenter, craterRadius, site.YieldKilotons, site.BurstHeightM, site.Id);
            Physics.SyncTransforms();
        }

        if (!Application.isBatchMode) BuildRadialScarMesh(groundCenter, zones, site, isWaterSurface);
    }

    private static Collider[] terrainOverlapScratch = new Collider[512];

    private void ExcavateMeshes(Vector3 center, float radius, float yieldKt, float burstHeightM, uint seed)
    {
        TerrainHeightMap heightMap = SceneSingleton<TerrainHeightMap>.i;
        var physicMaterials = new HashSet<PhysicsMaterial>();
        if (GameAssets.i != null && GameAssets.i.terrainMaterial != null) physicMaterials.Add(GameAssets.i.terrainMaterial);
        if (heightMap != null && heightMap.terrainPhysicMaterials != null)
            foreach (PhysicsMaterial material in heightMap.terrainPhysicMaterials) if (material != null) physicMaterials.Add(material);
        var originals = new Dictionary<(Mesh, Matrix4x4), Mesh>();
        var terrainObjects = new HashSet<GameObject>();
        int vertexBudget = 1000000;
        // Spatial query instead of scanning every renderer/collider in the scene; tall box so hillsides are caught.
        Vector3 halfExtents = new Vector3(radius, 20000f, radius);
        int nearbyCount = Physics.OverlapBoxNonAlloc(center, halfExtents, terrainOverlapScratch, Quaternion.identity,
            Physics.AllLayers, QueryTriggerInteraction.Ignore);
        while (nearbyCount == terrainOverlapScratch.Length && terrainOverlapScratch.Length < 16384)
        {
            terrainOverlapScratch = new Collider[terrainOverlapScratch.Length * 2];
            nearbyCount = Physics.OverlapBoxNonAlloc(center, halfExtents, terrainOverlapScratch, Quaternion.identity,
                Physics.AllLayers, QueryTriggerInteraction.Ignore);
        }
        var renderers = new HashSet<MeshRenderer>();
        try
        {
            for (int i = 0; i < nearbyCount; i++)
            {
                Collider found = terrainOverlapScratch[i];
                if (found != null && found is MeshCollider && found.TryGetComponent(out MeshRenderer attached)) renderers.Add(attached);
            }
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
            for (int i = 0; i < nearbyCount; i++)
            {
                Collider found = terrainOverlapScratch[i];
                if (!(found is MeshCollider collider) || collider == null || collider.sharedMesh == null || collider.bounds.SqrDistance(center) > radius * radius ||
                    (!physicMaterials.Contains(collider.sharedMaterial) && !terrainObjects.Contains(collider.gameObject))) continue;
                Mesh before = collider.sharedMesh;
                Mesh written = Deform(before, collider.transform);
                if (written == null) continue;
                collider.sharedMesh = written;
                meshPatches.Add(new MeshPatch { Collider = collider, Before = before, Written = written });
            }
        }
        finally
        {
            Array.Clear(terrainOverlapScratch, 0, nearbyCount);
        }
        if (heightMap != null && originals.Count != 0) heightMap.SetDirty();

        Mesh Deform(Mesh source, Transform transform)
        {
            var identity = (source, transform.localToWorldMatrix);
            if (originals.TryGetValue(identity, out Mesh existing)) return existing;
            if (source.vertexCount > vertexBudget || source.vertexCount > 500000) return null;
            Mesh copy = MeshReadback.ReadableCopy(source, "SA-74N crater");
            if (copy == null) return null;
            Vector3[] points = copy.vertices;
            Vector3[] normals = copy.normals;
            var untouched = new bool[points.Length];
            int changed = 0;
            for (int i = 0; i < points.Length; i++)
            {
                Vector3 world = transform.TransformPoint(points[i]);
                float dx = world.x - center.x, dz = world.z - center.z;
                float distance = Mathf.Sqrt(dx * dx + dz * dz) / radius;
                if (distance >= 1f) { untouched[i] = true; continue; }
                float angle = Mathf.Atan2(dz, dx);
                world.y = Sa74CraterMath.SurfaceHeight(world.y, center.y, Datum.LocalSeaY, distance, angle, yieldKt, burstHeightM, seed);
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

    private void BuildRadialScarMesh(Vector3 groundCenter, Sa74BlastZones zones, Sa74Fallout.Site site, bool isWaterSurface)
    {
        if (Datum.origin == null) return;

        bool isWater = site.IsWaterBurst || isWaterSurface;
        bool isAirburst = !isWater && (zones.Crater <= 1f || site.BurstHeightM > zones.FireballMax * 1.2f);
        float scarRadius = isWater
            ? Mathf.Clamp(zones.FireballMax * 2.4f, 3000f, 16000f)
            : isAirburst
                ? Mathf.Clamp(Mathf.Max(zones.FireballMax * 2.6f, zones.Thermal3rdDeg * 0.62f), 3600f, 38000f)
                : Mathf.Clamp(Mathf.Max(zones.Crater * 3.0f, zones.Thermal3rdDeg * 0.50f), 2800f, 32000f);

        int cols = ScarAngularSegs + 1;
        int rows = ScarRadialRings + 1;
        var verts = new Vector3[cols * rows];
        var coverage = new Color32[cols * rows];
        var uvs = new Vector2[cols * rows];
        var tris = new int[ScarAngularSegs * ScarRadialRings * 6];
        float sea = Datum.LocalSeaY;

        // Terrain.activeTerrains returns an array. Reuse it across the whole grid, including misses over the sea.
        var terrains = isWater ? null : Terrain.activeTerrains;
        var rawTerrainHeights = isWater ? null : new float[cols * rows];
        var directions = new Vector2[ScarAngularSegs];
        for (int a = 0; a < directions.Length; a++)
        {
            float angle = a * (2f * Mathf.PI / ScarAngularSegs);
            directions[a] = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
        }
        for (int rIdx = 0; rIdx <= ScarRadialRings; rIdx++)
        {
            float t = (float)rIdx / ScarRadialRings;
            // Cluster radial rings tightly inside 0..0.45R so crater wall & rim terrain contours conform without wedging.
            float rNorm = Mathf.Pow(t, 1.55f);
            float rMeters = rNorm * scarRadius;
            for (int aIdx = 0; aIdx <= ScarAngularSegs; aIdx++)
            {
                int idx = aIdx * rows + rIdx;
                // All spokes meet at the same centre. The closing spoke duplicates the first exactly.
                if (aIdx == ScarAngularSegs || (rIdx == 0 && aIdx > 0))
                {
                    verts[idx] = verts[rIdx];
                    coverage[idx] = coverage[rIdx];
                    uvs[idx] = uvs[rIdx];
                    if (!isWater) rawTerrainHeights[idx] = rawTerrainHeights[rIdx];
                    continue;
                }
                float cosA = directions[aIdx].x, sinA = directions[aIdx].y;
                float dx = rMeters * cosA;
                float dz = rMeters * sinA;
                float vy, cover = 1f;
                if (isWater)
                {
                    vy = sea - groundCenter.y + 0.8f + rNorm * 1.4f;
                }
                else
                {
                    SampleSurface(new Vector3(groundCenter.x + dx, groundCenter.y, groundCenter.z + dz), terrains, out float sampledY, out bool ptWater);
                    float terrainY = ptWater ? sea : sampledY;
                    rawTerrainHeights[idx] = terrainY;
                    cover = ptWater ? 0f : Scalar.SmoothStep(0f, 4f, terrainY - sea);
                    vy = terrainY - groundCenter.y + .55f + rNorm * 1.5f;
                }
                verts[idx] = new Vector3(dx, vy, dz);
                coverage[idx] = new Color32(255, 255, 255, (byte)(cover * 255f));
                uvs[idx] = new Vector2(0.5f + 0.5f * rNorm * cosA, 0.5f + 0.5f * rNorm * sinA);
            }
        }

        if (rawTerrainHeights != null)
        {
            // Lift only at local dips. A planar slope already fits the mesh and needs no extra clearance.
            for (int aIdx = 0; aIdx <= ScarAngularSegs; aIdx++)
            {
                int aPrev = aIdx > 0 ? aIdx - 1 : ScarAngularSegs - 1;
                int aNext = aIdx < ScarAngularSegs ? aIdx + 1 : 1;
                for (int rIdx = 1; rIdx < ScarRadialRings; rIdx++)
                {
                    int idx = aIdx * rows + rIdx;
                    float h = rawTerrainHeights[idx];
                    float radial = (rawTerrainHeights[idx - 1] + rawTerrainHeights[idx + 1]) * .5f;
                    float lateral = (rawTerrainHeights[aPrev * rows + rIdx] + rawTerrainHeights[aNext * rows + rIdx]) * .5f;
                    float slopeLift = Mathf.Clamp((Mathf.Max(radial, lateral) - h) * .35f, 0f, 5f);
                    Vector3 v = verts[idx];
                    v.y += slopeLift;
                    verts[idx] = v;
                }
            }
        }

        int k = 0;
        for (int aIdx = 0; aIdx < ScarAngularSegs; aIdx++)
        {
            for (int rIdx = 0; rIdx < ScarRadialRings; rIdx++)
            {
                int a = aIdx * rows + rIdx;
                int b = (aIdx + 1) * rows + rIdx;
                int c = (aIdx + 1) * rows + (rIdx + 1);
                int d = aIdx * rows + (rIdx + 1);
                tris[k++] = a; tris[k++] = c; tris[k++] = b;
                tris[k++] = a; tris[k++] = d; tris[k++] = c;
            }
        }

        var mesh = new Mesh
        {
            name = "Sa74_GroundScar_" + site.Id,
            vertices = verts,
            colors32 = coverage,
            uv = uvs,
            triangles = tris,
            hideFlags = HideFlags.HideAndDontSave
        };
        mesh.RecalculateBounds();
        Bounds bnd = mesh.bounds;
        bnd.Expand(new Vector3(200f, 400f, 200f));
        mesh.bounds = bnd;
        mesh.UploadMeshData(true);

        Material mat = CreateGroundScarMaterial(site.Id, zones, scarRadius, isAirburst, isWater, out bool isCustom);
        var host = new GameObject("SA-74N ground scar / " + site.Id);
        host.transform.SetParent(Datum.origin, false);
        host.transform.SetPositionAndRotation(groundCenter, Quaternion.identity);
        host.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer rnd = host.AddComponent<MeshRenderer>();
        rnd.sharedMaterial = mat;
        rnd.shadowCastingMode = ShadowCastingMode.Off;
        rnd.receiveShadows = false;
        rnd.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;

        var entry = new ScarVisual { Site = site, Host = host, Mesh = mesh, Material = mat, IsCustomShader = isCustom, Water = isWater };
        scars.Add(entry);
        ApplyScarEntryProps(entry);
    }

    private static Material CreateGroundScarMaterial(uint siteId, Sa74BlastZones zones, float scarRadius,
        bool isAirburst, bool isWater, out bool isCustom)
    {
        Shader shader = AssetStore.Shader(VfxBundleName, "Boscali/Sa74GroundScar");
        isCustom = false;
        Material mat;
        if (MaterialPool.IsUsable(shader))
        {
            mat = new Material(shader) { name = "Sa74_GroundScar_" + siteId, hideFlags = HideFlags.HideAndDontSave };
            isCustom = true;
            float craterFrac = zones.Crater > 1f ? Mathf.Clamp(zones.Crater / scarRadius, 0.06f, 0.42f) : 0.14f;
            float rimFrac = Mathf.Clamp(craterFrac * 1.48f, craterFrac + 0.08f, 0.65f);
            mat.SetColor(PropSootColor, new Color(0.045f, 0.040f, 0.036f, 1f));
            mat.SetColor(PropAshColor, new Color(0.28f, 0.25f, 0.21f, 1f));
            mat.SetColor(PropEmberColor, new Color(4.2f, 1.25f, 0.18f, 1f));
            mat.SetFloat(PropCraterFrac, craterFrac);
            mat.SetFloat(PropRimFrac, rimFrac);
            mat.SetFloat(PropIsAirburst, isAirburst ? 1f : 0f);
            mat.SetFloat(PropIsWater, isWater ? 1f : 0f);
            Texture2D fbm = Sa74ThermonuclearVfx.GetFbmTexture();
            if (fbm != null && mat.HasProperty(BoscaliSummer.Core.Effects.ShaderIds.NoiseTex)) mat.SetTexture(BoscaliSummer.Core.Effects.ShaderIds.NoiseTex, fbm);
        }
        else
        {
            Shader fallback = Shader.Find("Universal Render Pipeline/Unlit");
            if (fallback == null) fallback = Shader.Find("Sprites/Default");
            mat = new Material(fallback) { name = "Sa74_GroundScarFallback_" + siteId, hideFlags = HideFlags.HideAndDontSave };
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.renderQueue = (int)RenderQueue.Transparent - 20;
            if (mat.HasProperty(BoscaliSummer.Core.Effects.ShaderIds.Surface)) mat.SetFloat(BoscaliSummer.Core.Effects.ShaderIds.Surface, 1f);
            if (mat.HasProperty(BoscaliSummer.Core.Effects.ShaderIds.SrcBlend)) mat.SetFloat(BoscaliSummer.Core.Effects.ShaderIds.SrcBlend, (float)BlendMode.SrcAlpha);
            if (mat.HasProperty(BoscaliSummer.Core.Effects.ShaderIds.DstBlend)) mat.SetFloat(BoscaliSummer.Core.Effects.ShaderIds.DstBlend, (float)BlendMode.OneMinusSrcAlpha);
            if (mat.HasProperty(BoscaliSummer.Core.Effects.ShaderIds.ZWrite)) mat.SetFloat(BoscaliSummer.Core.Effects.ShaderIds.ZWrite, 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            Color c = isWater ? new Color(0.25f, 0.38f, 0.40f, 0.45f) : new Color(0.08f, 0.07f, 0.06f, 0.78f);
            if (mat.HasProperty(BoscaliSummer.Core.Effects.ShaderIds.BaseColor)) mat.SetColor(BoscaliSummer.Core.Effects.ShaderIds.BaseColor, c);
            if (mat.HasProperty(BoscaliSummer.Core.Effects.ShaderIds.Color)) mat.SetColor(BoscaliSummer.Core.Effects.ShaderIds.Color, c);
        }
        return mat;
    }

    internal void UpdateScars()
    {
        for (int i = 0; i < scars.Count; i++) ApplyScarEntryProps(scars[i]);
    }

    private static void ApplyScarEntryProps(ScarVisual entry)
    {
        if (entry == null || Time.time < entry.NextUpdate || entry.Material == null || entry.Site == null || !entry.IsCustomShader) return;
        float age = Mathf.Max(0f, Time.time - entry.Site.Started);
        float opacity = Scalar.SmoothStep(0.35f, 2.5f, age);
        if (entry.Water) opacity *= 1f - Scalar.SmoothStep(180f, 900f, age);
        float ember = entry.Water ? 0f : Sa74Firestorm.EmberGlow(age);
        // Once the fade-in finishes only slow ripples and the ember pulse change; late aftermath updates are throttled.
        entry.NextUpdate = Time.time + (age < 2.5f ? 0f : age < 120f ? .05f : .25f);
        if (entry.Water && age >= 900f)
        {
            entry.Host.SetActive(false);
            entry.NextUpdate = float.PositiveInfinity;
            return;
        }
        entry.Material.SetFloat(PropAge, age);
        entry.Material.SetFloat(PropEmberGlow, ember);
        entry.Material.SetFloat(PropOpacity, opacity);
        if (!entry.Water)
        {
            // Cool trinitite crater embers smoothly from searing molten gold-orange into vivid glowing magma crimson.
            float coolT = Scalar.SmoothStep(45f, 480f, age);
            entry.Material.SetColor(PropEmberColor, new Color(
                Mathf.Lerp(6.2f, 4.0f, coolT),
                Mathf.Lerp(2.00f, 0.68f, coolT),
                Mathf.Lerp(0.30f, 0.08f, coolT), 1f));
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
            catch (Exception e) { Plugin.Logger?.LogWarning("[Vanguard] SA-74N terrain restore: " + e.Message); }
        }
        patches.Clear();
        for (int i = 0; i < scars.Count; i++)
        {
            ScarVisual entry = scars[i];
            if (entry.Host != null) UnityEngine.Object.Destroy(entry.Host);
            if (entry.Mesh != null) UnityEngine.Object.Destroy(entry.Mesh);
            if (entry.Material != null) UnityEngine.Object.Destroy(entry.Material);
        }
        scars.Clear();
        strikes = 0;
    }
}

/// <summary>
/// Knocks down buildings (host only) and flattens forests as the SA-74N shock front passes over them, a few per frame;
/// units are hurt by Sa74Exposure instead.
/// </summary>
internal sealed class Sa74Destruction : MonoBehaviour, ISceneService
{
    // Index work is plain distance math; collapses spawn native ruin prefabs and sync state, so they get the tighter budget.
    internal const int DeathBudget = 16, IndexBudget = 4096;
    private const float ForestStep = 2000f;
    internal static Sa74Destruction Instance { get; private set; }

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
    }

    private static readonly List<Target> sceneMapBuildings = new List<Target>();
    private static readonly HashSet<int> sceneMapBuildingIds = new HashSet<int>();
    private static int mapBuildingSceneHandle;

    private readonly List<Target> targets = new List<Target>();
    private readonly HashSet<int> known = new HashSet<int>();
    private readonly List<Front> fronts = new List<Front>();
    private readonly List<Forest> forests = new List<Forest>();
    private CommandBuffer clearCommands;
    private static Collider[] destructionOverlapScratch = new Collider[1024];
    private uint epoch;
    private bool searched, reportedFailure;
    private int forestCursor, frontCursor;

    private static int OverlapSphereGrowable(Vector3 center, float radius, int layerMask, QueryTriggerInteraction trigger, ref Collider[] buffer)
    {
        int count = Physics.OverlapSphereNonAlloc(center, radius, buffer, layerMask, trigger);
        while (count == buffer.Length && buffer.Length < 32768)
        {
            buffer = new Collider[buffer.Length * 2];
            count = Physics.OverlapSphereNonAlloc(center, radius, buffer, layerMask, trigger);
        }
        return count;
    }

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
                List<Unit> units = UnitRegistry.allUnits;
                for (int i = 0; i < units.Count; i++)
                    if (units[i] is Building building) Register(building);

                int activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle;
                if (mapBuildingSceneHandle != activeScene)
                {
                    sceneMapBuildings.Clear();
                    sceneMapBuildingIds.Clear();
                    mapBuildingSceneHandle = activeScene;
                }
                for (int i = 0; i < sceneMapBuildings.Count; i++)
                {
                    Target entry = sceneMapBuildings[i];
                    if (entry.MapBuilding != null && entry.Set != null && known.Add(entry.MapBuilding.GetInstanceID()))
                        targets.Add(entry);
                }
                if (sceneMapBuildings.Count == 0 && Datum.origin != null)
                {
                    int hitCount = OverlapSphereGrowable(site.Position.ToLocalPosition(), Sa74Fallout.ShockRadius,
                        PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore, ref destructionOverlapScratch);
                    for (int i = 0; i < hitCount; i++)
                    {
                        Collider hit = destructionOverlapScratch[i];
                        destructionOverlapScratch[i] = null;
                        MapBuilding mb = hit != null ? hit.GetComponentInParent<MapBuilding>() : null;
                        if (mb != null) Register(mb, mb.buildingSet, mb.index);
                    }
                }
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
        if (building == null || set == null || !building.gameObject.scene.IsValid()) return;
        int sceneHandle = building.gameObject.scene.handle;
        if (sceneHandle != mapBuildingSceneHandle)
        {
            sceneMapBuildings.Clear();
            sceneMapBuildingIds.Clear();
            mapBuildingSceneHandle = sceneHandle;
        }
        int id = building.GetInstanceID();
        Target entry = null;
        if (sceneMapBuildingIds.Add(id))
        {
            entry = new Target { MapBuilding = building, Set = set, Index = index,
                Position = building.transform.position.ToGlobalPosition() };
            sceneMapBuildings.Add(entry);
        }
        Sa74Destruction service = Instance;
        if (service != null && GameAccess.IsServer() && service.known.Add(id))
            service.targets.Add(entry ?? new Target { MapBuilding = building, Set = set, Index = index,
                Position = building.transform.position.ToGlobalPosition() });
    }

    internal static void CollectBuildingLights(List<Renderer> renderers, List<Light> lamps)
    {
        int activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle;
        if (mapBuildingSceneHandle != activeScene) return;
        for (int i = 0; i < sceneMapBuildings.Count; i++)
        {
            MapBuilding mb = sceneMapBuildings[i].MapBuilding;
            if (mb == null) continue;
            foreach (BuildingLights b in mb.GetComponentsInChildren<BuildingLights>(true))
            {
                if (b.renderers is Renderer[] r) renderers.AddRange(r);
                if (b.lights is Light[] l) lamps.AddRange(l);
            }
        }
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
            forests.Add(new Forest { Renderer = renderer, Buffer = buffer });
        }
    }

    private void Update()
    {
        if (Datum.origin == null) return;
        if (epoch != Sa74Fallout.Epoch) { ResetAftermath(); epoch = Sa74Fallout.Epoch; }
        for (int i = 0; i < Sa74Fallout.Sites.Count; i++) ObserveSite(Sa74Fallout.Sites[i]);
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
        float radius = Sa74Fallout.FrontRadius(Time.time - front.Site.Started, front.Site.YieldKilotons);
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
        bool hasVanillaTrees = detail != null && forests.Count > 0;
        DetailRenderer.ArgBuffer arguments = hasVanillaTrees ? detail.argHelper : default;
        for (int visited = 0; visited < fronts.Count; visited++)
        {
            Front front = fronts[forestCursor++ % fronts.Count];
            float radius = Sa74Fallout.FrontRadius(Time.time - front.Site.Started, front.Site.YieldKilotons);
            bool complete = radius >= Sa74Fallout.ShockRadius;
            if (radius <= front.ClearedRadius || (!complete && radius - front.ClearedRadius < ForestStep && front.ClearedRadius > 0f)) continue;
            Sa74ControlState.NotifySceneryBlast(front.Site.Position.AsVector3(), radius);
            if (hasVanillaTrees)
            {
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
                if (commands > 0) Graphics.ExecuteCommandBuffer(clearCommands);
            }
            front.ClearedRadius = radius;
            break;
        }
    }

    internal static void Reset()
    {
        if (Instance != null) Instance.ResetAftermath();
    }

    private void ResetAftermath()
    {
        fronts.Clear();
        DetailRenderer.DatumShifted = true;
        forestCursor = frontCursor = 0;
        epoch = Sa74Fallout.Epoch;
    }

    public void ResetForScene()
    {
        ResetAftermath();
        targets.Clear();
        known.Clear();
        forests.Clear();
        int activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle;
        if (mapBuildingSceneHandle != activeScene)
        {
            sceneMapBuildings.Clear();
            sceneMapBuildingIds.Clear();
            mapBuildingSceneHandle = activeScene;
        }
        searched = reportedFailure = false;
        clearCommands?.Clear();
    }

    private void OnDestroy()
    {
        ResetForScene();
        if (Instance == this) Instance = null;
        clearCommands?.Release();
        clearCommands = null;
    }
}
