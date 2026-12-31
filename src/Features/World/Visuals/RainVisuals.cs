using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Visuals;

/// <summary>
/// Thickens and greys the haze and dims sun and ambient light in rain, snow, overcast and dark nights, and gives the game's
/// own values back afterwards.
/// </summary>
internal sealed class RainAtmosphere : IClientEffect
{
    private struct Slot
    {
        public float Base, Written;
        public void Track(float now, bool applied)
        {
            if (!applied || !RainSkyMath.IsOwnWrite(Written, now)) Base = now;
        }
    }

    private struct ColorSlot
    {
        public Color Base, Written;
        public void Track(Color now, bool applied)
        {
            if (!applied || !RainAtmosphere.SameColor(Written, now)) Base = now;
        }
    }

    private static readonly int SkyFogId = Shader.PropertyToID("_FogColor");
    private static readonly int SkyAmbientId = Shader.PropertyToID("_AmbientIntensity");

    private bool applied;
    private Slot fog, ambient, skyAmbient;
    private ColorSlot fogColor, skyColor, equatorColor, groundColor, skyFog;
    private Material skyMaterial;
    private Slot sunSlot;
    private Light sunOwner;

    public string EffectId => "rain-haze";
    public void ReleaseFx() => Restore();
    public void DescribeFx(IDictionary<string, object> state)
    {
        state["fx.rain-haze.applied"] = applied;
        state["fx.rain-haze.fog"] = LastFogMultiplier;
    }

    internal bool Applied => applied;
    internal float LastFogMultiplier { get; private set; } = 1f;
    internal float LastNightLight { get; private set; } = 1f;
    internal static float CurrentSunScale { get; private set; } = 1f;
    // What rain and overcast leave of the sky's light: in the colours once, in their intensity once more.
    internal static float CurrentSkyScale { get; private set; } = 1f;

    internal void Apply(float rain, bool underwater, float shade = 0f, Light sun = null, float moon = 0f, bool darkNight = false, float height = 0f, float visibility = 1f, float atmosphericHaze = 0f, float snow = 0f)
    {
        rain = Mathf.Clamp01(rain);
        float snowfall = rain * Mathf.Clamp01(snow);
        float wetRain = rain - snowfall;
        shade = Mathf.Clamp01(shade);
        atmosphericHaze = Mathf.Clamp01(atmosphericHaze);
        float sunHeight = sun != null ? -sun.transform.forward.y : 1f;
        float thin = HighAir.FogScale(height);
        if (underwater || (rain <= 0.001f && shade <= 0.001f && sunHeight >= 0f && thin >= 1f && visibility == 1f && atmosphericHaze <= 0.001f)) { Restore(); return; }

        fog.Track(RenderSettings.fogDensity, applied);
        ambient.Track(RenderSettings.ambientIntensity, applied);
        fogColor.Track(RenderSettings.fogColor, applied);
        skyColor.Track(RenderSettings.ambientSkyColor, applied);
        equatorColor.Track(RenderSettings.ambientEquatorColor, applied);
        groundColor.Track(RenderSettings.ambientGroundColor, applied);
        Material sky = RenderSettings.skybox;
        bool skyValid = sky != null && sky.HasProperty(SkyFogId);
        if (sky != skyMaterial || !skyValid)
        {
            if (applied && skyMaterial != null)
            {
                if (skyMaterial.HasProperty(SkyFogId) && SameColor(skyFog.Written, skyMaterial.GetColor(SkyFogId)))
                    skyMaterial.SetColor(SkyFogId, skyFog.Base);
                if (skyMaterial.HasProperty(SkyAmbientId) && RainSkyMath.IsOwnWrite(skyAmbient.Written, skyMaterial.GetFloat(SkyAmbientId)))
                    skyMaterial.SetFloat(SkyAmbientId, skyAmbient.Base);
            }
            skyMaterial = null;
        }
        if (skyValid)
        {
            bool sameSky = skyMaterial != null;
            skyFog.Track(sky.GetColor(SkyFogId), applied && sameSky);
            if (sky.HasProperty(SkyAmbientId)) skyAmbient.Track(sky.GetFloat(SkyAmbientId), applied && sameSky);
            skyMaterial = sky;
        }
        if (sun != sunOwner)
        {
            if (applied && sunOwner != null && RainSkyMath.IsOwnWrite(sunSlot.Written, sunOwner.intensity))
                sunOwner.intensity = sunSlot.Base;
            sunOwner = sun;
            if (sunOwner != null) sunSlot.Track(sunOwner.intensity, false);
        }
        else if (sunOwner != null) sunSlot.Track(sunOwner.intensity, applied);

        if (fog.Base > 0.02f) { Restore(); return; }

        LastFogMultiplier = RainSkyMath.FogMultiplier(rain) * RainSkyMath.SnowFogMultiplier(snowfall) * RainSkyMath.ShadeFog(shade);
        float dim = RainSkyMath.AmbientMultiplier(wetRain) * RainSkyMath.SnowAmbient(snowfall) * RainSkyMath.ShadeAmbient(shade);
        float atmosFloor = OvercastLook.AtmosphericHazeFloor(atmosphericHaze, height, sunHeight);
        float floor = Mathf.Max(Mathf.Max(RainSkyMath.HazeFloor(rain, shade), atmosFloor), RainSkyMath.SnowFogFloor(snowfall));

        fog.Written = Mathf.Min(Mathf.Max(fog.Base * LastFogMultiplier + atmosFloor * 0.55f, floor), RainSkyMath.FogCap(snowfall)) * thin / Mathf.Max(0.25f, visibility);

        float night = darkNight ? OvercastLook.NightLight(sunHeight, moon) : 1f;
        LastNightLight = night;
        ambient.Written = ambient.Base * dim * night;

        fogColor.Written = Dim(NightGrey(GoldenTint(ShadeTint(Tint(fogColor.Base, wetRain, snowfall), shade), atmosphericHaze, sunHeight, shade, height), sunHeight, shade), night);

        float grey = RainSkyMath.ShadeAmbientGrey * Mathf.Max(shade, rain);
        skyColor.Written = Moonlit(Grey(Dim(skyColor.Base, dim), grey), sunHeight, moon, darkNight);
        equatorColor.Written = Moonlit(Grey(Dim(equatorColor.Base, dim), grey), sunHeight, moon, darkNight);
        groundColor.Written = Moonlit(Grey(Dim(groundColor.Base, dim), grey), sunHeight, moon, darkNight);

        RenderSettings.fogDensity = fog.Written;
        RenderSettings.ambientIntensity = ambient.Written;
        RenderSettings.fogColor = fogColor.Written;
        RenderSettings.ambientSkyColor = skyColor.Written;
        RenderSettings.ambientEquatorColor = equatorColor.Written;
        RenderSettings.ambientGroundColor = groundColor.Written;
        if (skyMaterial != null)
        {
            skyFog.Written = Dim(NightGrey(GoldenTint(ShadeTint(Tint(skyFog.Base, wetRain, snowfall), shade), atmosphericHaze, sunHeight, shade, height), sunHeight, shade), night);
            skyMaterial.SetColor(SkyFogId, skyFog.Written);
            if (skyMaterial.HasProperty(SkyAmbientId))
            {
                skyAmbient.Written = skyAmbient.Base * night;
                skyMaterial.SetFloat(SkyAmbientId, skyAmbient.Written);
            }
        }
        CurrentSkyScale = dim;
        CurrentSunScale = OvercastLook.SunScale(shade);
        if (sunOwner != null) { sunSlot.Written = sunSlot.Base * CurrentSunScale; sunOwner.intensity = sunSlot.Written; }
        applied = true;
    }

    internal void Restore()
    {
        if (!applied) return;
        applied = false;
        LastFogMultiplier = 1f;
        LastNightLight = 1f;
        CurrentSunScale = CurrentSkyScale = 1f;
        if (sunOwner != null && RainSkyMath.IsOwnWrite(sunSlot.Written, sunOwner.intensity)) sunOwner.intensity = sunSlot.Base;
        sunOwner = null;
        if (RainSkyMath.IsOwnWrite(fog.Written, RenderSettings.fogDensity)) RenderSettings.fogDensity = fog.Base;
        if (RainSkyMath.IsOwnWrite(ambient.Written, RenderSettings.ambientIntensity)) RenderSettings.ambientIntensity = ambient.Base;
        if (SameColor(fogColor.Written, RenderSettings.fogColor)) RenderSettings.fogColor = fogColor.Base;
        if (SameColor(skyColor.Written, RenderSettings.ambientSkyColor)) RenderSettings.ambientSkyColor = skyColor.Base;
        if (SameColor(equatorColor.Written, RenderSettings.ambientEquatorColor)) RenderSettings.ambientEquatorColor = equatorColor.Base;
        if (SameColor(groundColor.Written, RenderSettings.ambientGroundColor)) RenderSettings.ambientGroundColor = groundColor.Base;
        if (skyMaterial != null && skyMaterial.HasProperty(SkyFogId) && SameColor(skyFog.Written, skyMaterial.GetColor(SkyFogId)))
            skyMaterial.SetColor(SkyFogId, skyFog.Base);
        if (skyMaterial != null && skyMaterial.HasProperty(SkyAmbientId) && RainSkyMath.IsOwnWrite(skyAmbient.Written, skyMaterial.GetFloat(SkyAmbientId)))
            skyMaterial.SetFloat(SkyAmbientId, skyAmbient.Base);
        skyMaterial = null;
    }

    private static Color Tint(Color c, float rain, float snowfall)
    {
        float r = c.r, g = c.g, b = c.b;
        RainSkyMath.FogTint(rain, ref r, ref g, ref b);
        RainSkyMath.SnowFogTint(snowfall, ref r, ref g, ref b);
        return new Color(r, g, b, c.a);
    }

    private static Color ShadeTint(Color c, float shade)
    {
        float r = c.r, g = c.g, b = c.b;
        OvercastLook.Tint(shade, ref r, ref g, ref b);
        return new Color(r, g, b, c.a);
    }

    private static Color GoldenTint(Color c, float haze, float sunHeight, float shade, float height)
    {
        OvercastLook.GoldenHazeTint(haze, sunHeight, shade, height, ref c.r, ref c.g, ref c.b);
        return c;
    }

    private static Color NightGrey(Color c, float sunHeight, float shade)
    {
        OvercastLook.NightHaze(sunHeight, shade, ref c.r, ref c.g, ref c.b);
        return c;
    }

    private static Color Dim(Color c, float k) => new Color(c.r * k, c.g * k, c.b * k, c.a);

    private static Color Grey(Color c, float k)
    {
        float lum = 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;
        return new Color(c.r + (lum - c.r) * k, c.g + (lum - c.g) * k, c.b + (lum - c.b) * k, c.a);
    }

    private static Color Moonlit(Color c, float sunHeight, float moon, bool darkNight)
    {
        if (darkNight) OvercastLook.NightAmbient(sunHeight, moon, ref c.r, ref c.g, ref c.b);
        return c;
    }

    internal static bool SameColor(Color a, Color b) =>
        RainSkyMath.IsOwnWrite(a.r, b.r) && RainSkyMath.IsOwnWrite(a.g, b.g) &&
        RainSkyMath.IsOwnWrite(a.b, b.b) && RainSkyMath.IsOwnWrite(a.a, b.a);
}

/// <summary>
/// Draws falling rain streaks or snowflakes around the camera, slanted by wind and the aircraft's speed, and faint mist
/// streaks inside cloud.
/// </summary>
internal sealed class ProceduralRainEmitter : MonoBehaviour, IClientEffect
{
    private const float RainTerminalVelocity = 9.0f;
    private const float SnowTerminalVelocity = 2.0f, SnowLength = 0.15f, SnowDensity = 1.6f;

    private ParticleSystem ps;
    private ParticleSystemRenderer psRenderer;
    private Material rainMaterial;
    private Texture2D streakTexture;
    private Texture2D flakeTexture;
    private ParticleSystem wispPs;
    private ParticleSystemRenderer wispRenderer;
    private Material wispMaterial;
    private Texture2D wispTexture;
    private int appliedWispMax = -1;
    private bool flakes;
    private Camera targetCamera;
    private Transform simulationFrame;
    private Vector3 previousCameraPosition;
    private bool positioned;
    private int appliedMaxParticles = -1;
    private Color fogTint = new Color(0.62f, 0.66f, 0.72f, 1f);

    public string EffectId => "streaks";

    public void ReleaseFx()
    {
        if (ps != null) Destroy(ps);
        ps = null;
        if (wispPs != null) Destroy(wispPs.gameObject);
        wispPs = null;
        wispRenderer = null;
    }

    public void DescribeFx(IDictionary<string, object> state)
    {
        state["fx.streaks.alive"] = ps != null ? ps.particleCount : 0;
        state["fx.cloudWisps.alive"] = wispPs != null ? wispPs.particleCount : 0;
    }

    internal bool Playing => ps != null && ps.isPlaying;
    internal float ApparentSpeedNow { get; private set; }
    // How the drops move as seen from the camera, metres a second.
    internal Vector3 Apparent { get; private set; }

    public void Initialize(Camera cam)
    {
        if (!FxBus.Register(this)) return;
        targetCamera = cam;
        streakTexture = RainStreakMaterial.CreateTexture();
        rainMaterial = RainStreakMaterial.CreateMaterial(streakTexture);
        if (rainMaterial == null) return;

        ps = gameObject.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        psRenderer = gameObject.GetComponent<ParticleSystemRenderer>();
        psRenderer.renderMode = ParticleSystemRenderMode.Stretch;
        psRenderer.cameraVelocityScale = 0.0f;
        psRenderer.velocityScale = 1f / 120f;
        psRenderer.lengthScale = 2f;
        psRenderer.sharedMaterial = rainMaterial;
        psRenderer.shadowCastingMode = ShadowCastingMode.Off;
        psRenderer.receiveShadows = false;
        psRenderer.maxParticleSize = 0.025f;

        var main = ps.main;
        main.playOnAwake = false;
        main.loop = true;
        main.maxParticles = RainVisualMath.MaxParticles;

        var frame = new GameObject("RainSimulationFrame");
        frame.transform.SetParent(transform.parent, false);
        simulationFrame = frame.transform;
        main.simulationSpace = ParticleSystemSimulationSpace.Custom;
        main.customSimulationSpace = simulationFrame;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        main.startSize = new ParticleSystem.MinMaxCurve(0.02f, 0.04f);
        main.startColor = new Color(0.72f, 0.80f, 0.92f, 0.30f);

        var velocity = ps.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.World;

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(18f, 14f, 0.2f);

        var col = ps.colorOverLifetime;
        col.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(1f, 0.15f),
                new GradientAlphaKey(1f, 0.8f),
                new GradientAlphaKey(0f, 1f)
            }
        );
        col.color = grad;

        var emission = ps.emission;
        emission.rateOverTime = 0f;
    }

    public void SetTint(Color fog) => fogTint = fog;

    public void UpdateRain(
        Vector3 aircraftVelocity, Vector3 worldWind, float rainIntensity, Camera currentCam,
        float density = 1f, float gust = 1f, float lightLevel = 1f, float cloudMist = 0f, float snow = 0f, bool veiled = false,
        float cloudDensity = 0f, byte canopyTier = 2, bool isCockpit = false, Color sunColor = default, float flash01 = 0f)
    {
        snow = Mathf.Clamp01(snow);

        float mist = Mathf.Clamp01(cloudMist) * 0.55f;
        float mistShare = Mathf.Clamp01((mist - rainIntensity) / 0.15f);
        rainIntensity = Mathf.Max(rainIntensity, mist);
        if (currentCam != targetCamera)
        {
            positioned = false;
            if (ps != null) ps.Clear();
            if (wispPs != null) wispPs.Clear();
        }
        if (currentCam != null) targetCamera = currentCam;
        if (targetCamera == null || ps == null) return;

        Vector3 position = targetCamera.transform.position;
        Vector3 travel = position - previousCameraPosition;
        float snapLimit = Mathf.Max(ApparentSpeedNow, 6f) * Mathf.Max(Time.deltaTime, 0.001f) * 4f + 3f;
        bool snapped = positioned && travel.sqrMagnitude > snapLimit * snapLimit;
        if (positioned && !snapped && travel.sqrMagnitude < 10000f && Time.deltaTime > 0f)
            aircraftVelocity = travel / Time.deltaTime;
        else if (positioned && Time.deltaTime > 0f)
        {
            ps.Clear();
            if (wispPs != null) wispPs.Clear();
        }
        simulationFrame.position = position;
        psRenderer.bounds = new Bounds(position, Vector3.one * 120f);
        simulationFrame.rotation = Quaternion.identity;
        previousCameraPosition = position;
        positioned = true;

        Vector3 rainWorldVelocity = worldWind - ((1f - mistShare) * Mathf.Lerp(RainTerminalVelocity, SnowTerminalVelocity, snow) * Vector3.up);
        Vector3 apparentVelocity = rainWorldVelocity - aircraftVelocity;
        float apparentSpeed = apparentVelocity.magnitude;
        ApparentSpeedNow = apparentSpeed;
        Apparent = apparentVelocity;
        var velocity = ps.velocityOverLifetime;
        velocity.x = apparentVelocity.x;
        velocity.y = apparentVelocity.y;
        velocity.z = apparentVelocity.z;

        UpdateCloudWisps(worldWind - aircraftVelocity, cloudDensity, canopyTier, isCockpit, lightLevel, sunColor, flash01, position);

        if (rainIntensity <= 0.02f)
        {
            if (ps.isPlaying) ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            return;
        }
        if (!ps.isPlaying) ps.Play();
        if (flakes ? snow < 0.45f : snow > 0.55f) SetFlakes(!flakes);
        if (flakes)
        {
            var noise = ps.noise;
            noise.strength = Mathf.Lerp(0.3f, 0.9f, snow);
        }

        Vector3 streamDir = apparentSpeed > 0.5f ? apparentVelocity / apparentSpeed : Vector3.down;
        float boxLength = Mathf.Clamp(16f + apparentSpeed * 0.09f, 16f, 45f);
        float leadDistance = boxLength * 0.45f;

        Vector3 viewBias = Vector3.ProjectOnPlane(targetCamera.transform.forward, streamDir) * 7f;
        transform.position = targetCamera.transform.position - (streamDir * leadDistance) + viewBias;
        Vector3 planeUp = Vector3.ProjectOnPlane(targetCamera.transform.up, streamDir);
        if (planeUp.sqrMagnitude < 0.001f)
            planeUp = Vector3.ProjectOnPlane(targetCamera.transform.forward, streamDir);
        transform.rotation = Quaternion.LookRotation(streamDir, planeUp);
        RainVisualMath.ViewCoverage(targetCamera.fieldOfView, targetCamera.aspect, out float width, out float height);
        var shape = ps.shape;
        shape.scale = new Vector3(width, height, 0.2f);
        psRenderer.velocityScale = RainVisualMath.StreakLength(apparentSpeed) / Mathf.Max(1f, apparentSpeed + 1.2f) * Mathf.Lerp(1f, SnowLength, snow);
        psRenderer.lengthScale = 1f;

        var main = ps.main;
        main.startSpeed = new ParticleSystem.MinMaxCurve(0f, 1.2f);
        float lifetime = boxLength / Mathf.Max(Mathf.Lerp(6f, 1.2f, snow), apparentSpeed);
        main.startLifetime = lifetime;

        float alpha = RainVisualMath.StreakAlpha(rainIntensity) * (1f - 0.45f * mistShare);
        if (!flakes) alpha *= RainVisualMath.HeadOnFade(Vector3.Dot(targetCamera.transform.forward, streamDir), apparentSpeed);
        RainSkyMath.StreakColor(fogTint.r, fogTint.g, fogTint.b, Mathf.Clamp(lightLevel, 0.04f, 1f),
            out float r, out float g, out float b);
        float pale = 0.45f * mistShare * Mathf.Clamp01(lightLevel);
        r = Mathf.Lerp(r, 0.9f, pale); g = Mathf.Lerp(g, 0.92f, pale); b = Mathf.Lerp(b, 0.95f, pale);
        float white = Mathf.Clamp(lightLevel, 0.04f, 1f);
        r = Mathf.Lerp(r, 0.96f * white, snow); g = Mathf.Lerp(g, 0.97f * white, snow); b = Mathf.Lerp(b, white, snow);
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(r, g, b, alpha * 0.75f), new Color(r, g, b, alpha));

        var emission = ps.emission;
        float rate = RainVisualMath.EmissionRate(apparentSpeed, rainIntensity, density * Mathf.Lerp(1f, SnowDensity, snow), gust);
        int tierMax = FxBus.Profile.RainStreakMax > 0 ? FxBus.Profile.RainStreakMax : RainVisualMath.MaxParticles;
        if (appliedMaxParticles != tierMax)
        {
            main.maxParticles = tierMax;
            appliedMaxParticles = tierMax;
        }
        int budget = Mathf.Max(64, Mathf.RoundToInt(tierMax * (veiled && !flakes ? RainVisualMath.VeiledShare : 1f)));
        emission.rateOverTime = RainVisualMath.ClampRateToBudget(rate, lifetime, budget);
    }

    private void SetFlakes(bool on)
    {
        flakes = on;
        if (on && flakeTexture == null) flakeTexture = RainStreakMaterial.CreateFlakeTexture();
        Texture2D tex = on ? flakeTexture : streakTexture;
        if (rainMaterial.HasProperty(ShaderIds.BaseMap)) rainMaterial.SetTexture(ShaderIds.BaseMap, tex);
        if (rainMaterial.HasProperty(ShaderIds.MainTex)) rainMaterial.SetTexture(ShaderIds.MainTex, tex);
        psRenderer.renderMode = on ? ParticleSystemRenderMode.Billboard : ParticleSystemRenderMode.Stretch;
        psRenderer.maxParticleSize = on ? 0.04f : 0.025f;

        var main = ps.main;
        main.startSize = on ? new ParticleSystem.MinMaxCurve(0.04f, 0.09f) : new ParticleSystem.MinMaxCurve(0.02f, 0.04f);
        main.startRotation = on ? new ParticleSystem.MinMaxCurve(0f, 2f * Mathf.PI) : new ParticleSystem.MinMaxCurve(0f);

        var noise = ps.noise;
        noise.enabled = on;
        noise.damping = false;
        noise.frequency = 0.35f;
        noise.scrollSpeed = 0.3f;
        noise.quality = ParticleSystemNoiseQuality.Medium;
    }

    private void EnsureCloudWisps()
    {
        if (wispPs != null || simulationFrame == null) return;
        wispTexture = RainStreakMaterial.CreateCloudWispTexture();
        wispMaterial = RainStreakMaterial.CreateMaterial(wispTexture, additive: false, cameraFade: true);
        if (wispMaterial == null) return;
        if (wispMaterial.HasProperty(ShaderIds.CameraNearFadeDistance)) wispMaterial.SetFloat(ShaderIds.CameraNearFadeDistance, 1.4f);
        if (wispMaterial.HasProperty(ShaderIds.CameraFarFadeDistance)) wispMaterial.SetFloat(ShaderIds.CameraFarFadeDistance, 4.2f);
        if (wispMaterial.HasProperty(ShaderIds.CameraFadeParams)) wispMaterial.SetVector(ShaderIds.CameraFadeParams, new Vector4(1.4f, 1f / 2.8f, 0f, 0f));

        var go = new GameObject("CloudWispEmitter");
        go.transform.SetParent(transform.parent, false);
        wispPs = go.AddComponent<ParticleSystem>();
        wispPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        wispRenderer = go.GetComponent<ParticleSystemRenderer>();
        wispRenderer.renderMode = ParticleSystemRenderMode.Stretch;
        wispRenderer.cameraVelocityScale = 0f;
        wispRenderer.velocityScale = 0.018f;
        wispRenderer.lengthScale = 1.6f;
        wispRenderer.sharedMaterial = wispMaterial;
        wispRenderer.shadowCastingMode = ShadowCastingMode.Off;
        wispRenderer.receiveShadows = false;
        wispRenderer.maxParticleSize = 0.34f;

        var main = wispPs.main;
        main.playOnAwake = false;
        main.loop = true;
        main.maxParticles = 36;
        main.simulationSpace = ParticleSystemSimulationSpace.Custom;
        main.customSimulationSpace = simulationFrame;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        main.startSize = new ParticleSystem.MinMaxCurve(0.55f, 1.35f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0f, 2f);
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.18f, 0.36f);
        main.startColor = new Color(0.90f, 0.94f, 0.98f, 0.16f);

        var vel = wispPs.velocityOverLifetime;
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.World;

        // Strictly peripheral hollow ring around the flight path so cloud wisps whip past the canopy flanks
        // without ever blocking the center HUD or gunsight.
        var shape = wispPs.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = 6.2f;
        shape.radiusThickness = 0.42f;

        var col = wispPs.colorOverLifetime;
        col.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(1f, 0.22f),
                new GradientAlphaKey(0.85f, 0.68f),
                new GradientAlphaKey(0f, 1f),
            });
        col.color = grad;

        var em = wispPs.emission;
        em.rateOverTime = 0f;
    }

    private void UpdateCloudWisps(Vector3 airflowVelocity, float cloudDensity, byte canopyTier, bool isCockpit,
        float lightLevel, Color sunColor, float flash01, Vector3 camPos)
    {
        float speed = airflowVelocity.magnitude;
        float drive = isCockpit ? WaterSplashMath.CloudWispDrive(cloudDensity, speed, canopyTier) : 0f;
        if (drive <= 0.01f)
        {
            if (wispPs != null && wispPs.isPlaying) wispPs.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            return;
        }
        EnsureCloudWisps();
        if (wispPs == null) return;

        if (!wispPs.isPlaying) wispPs.Play();
        int cap = canopyTier >= 4 ? 48 : canopyTier == 3 ? 40 : 32;
        var main = wispPs.main;
        if (appliedWispMax != cap)
        {
            main.maxParticles = cap;
            appliedWispMax = cap;
        }

        Vector3 streamDir = airflowVelocity / Mathf.Max(speed, 1f);
        float leadDist = Mathf.Clamp(14f + speed * 0.14f, 16f, 52f);
        wispPs.transform.position = camPos - streamDir * leadDist;
        Vector3 up = Vector3.ProjectOnPlane(targetCamera.transform.up, streamDir);
        if (up.sqrMagnitude < 0.001f) up = Vector3.ProjectOnPlane(targetCamera.transform.forward, streamDir);
        wispPs.transform.rotation = Quaternion.LookRotation(streamDir, up);
        wispRenderer.bounds = new Bounds(camPos, Vector3.one * 120f);

        var vel = wispPs.velocityOverLifetime;
        vel.x = airflowVelocity.x;
        vel.y = airflowVelocity.y;
        vel.z = airflowVelocity.z;

        float life = Mathf.Clamp((leadDist * 1.45f) / Mathf.Max(speed, 25f), 0.14f, 0.42f);
        main.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.78f, life * 1.15f);
        wispRenderer.velocityScale = Mathf.Clamp(4.5f / Mathf.Max(speed, 30f), 0.012f, 0.036f);

        float lit = Mathf.Clamp(lightLevel, 0.06f, 1f);
        float flash = Mathf.Clamp01(flash01);
        float r = Mathf.Clamp01(Mathf.Lerp(fogTint.r * lit, 0.94f * lit, 0.45f) + sunColor.r * 0.14f + flash * 0.35f);
        float g = Mathf.Clamp01(Mathf.Lerp(fogTint.g * lit, 0.96f * lit, 0.45f) + sunColor.g * 0.14f + flash * 0.42f);
        float b = Mathf.Clamp01(Mathf.Lerp(fogTint.b * lit, 1.00f * lit, 0.45f) + sunColor.b * 0.12f + flash * 0.55f);
        float alpha = Mathf.Lerp(0.06f, 0.21f, drive);
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(r, g, b, alpha * 0.65f), new Color(r, g, b, alpha));

        var em = wispPs.emission;
        em.rateOverTime = Mathf.Min(cap / Mathf.Max(life, 0.12f), Mathf.Lerp(14f, 52f, drive));
    }

    private void OnDestroy()
    {
        FxBus.Unregister(this);
        if (wispPs != null) Destroy(wispPs.gameObject);
        if (wispMaterial != null) Destroy(wispMaterial);
        if (wispTexture != null) Destroy(wispTexture);
        if (simulationFrame != null) Destroy(simulationFrame.gameObject);
        if (rainMaterial != null) Destroy(rainMaterial);
        if (streakTexture != null) Destroy(streakTexture);
        if (flakeTexture != null) Destroy(flakeTexture);
    }
}

/// <summary>
/// Paints the raindrop streak and snowflake textures in code and builds the see-through particle material for falling rain,
/// snow, fallback canopy drops, sea spray and wake foam.
/// </summary>
internal static class RainStreakMaterial
{

    internal static Texture2D CreateTexture()
    {
        const int width = 8, height = 32;
        var tex = new Texture2D(width, height, TextureFormat.RGBA32, true)
        {
            name = "ProceduralRainStreak",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Trilinear
        };

        Color32[] pixels = new Color32[width * height];
        for (int y = 0; y < height; y++)
        {
            float v = y / (float)(height - 1);
            float alpha = Mathf.Max(0f, Mathf.Sin(v * Mathf.PI));
            alpha = Mathf.Pow(alpha, 1.3f);
            byte a = (byte)(alpha * 255f);

            for (int x = 0; x < width; x++)
            {
                float crossFade = Mathf.Max(0f, Mathf.Sin(x / (float)(width - 1) * Mathf.PI));
                byte finalA = (byte)(a * crossFade);
                pixels[y * width + x] = new Color32(240, 248, 255, finalA);
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply(true, true);
        return tex;
    }

    internal static Texture2D CreateFlakeTexture()
    {
        const int size = 32;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, true)
        {
            name = "ProceduralSnowFlake",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Trilinear
        };

        Color32[] pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) / size * 2f - 1f, dy = (y + 0.5f) / size * 2f - 1f;
                float r = Mathf.Sqrt(dx * dx + dy * dy) * (1f - 0.15f * Mathf.Cos(6f * Mathf.Atan2(dy, dx)));
                float t = Mathf.Clamp01((1f - r) / 0.8f);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(t * t * (3f - 2f * t) * 255f));
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply(true, true);
        return tex;
    }

    internal static Texture2D CreateCloudWispTexture()
    {
        const int width = 32, height = 32;
        var tex = new Texture2D(width, height, TextureFormat.RGBA32, true)
        {
            name = "ProceduralCloudWisp",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Trilinear,
        };

        Color32[] pixels = new Color32[width * height];
        for (int y = 0; y < height; y++)
        {
            float v = (y + 0.5f) / height * 2f - 1f;
            float along = Mathf.Max(0f, 1f - v * v);
            for (int x = 0; x < width; x++)
            {
                float u = (x + 0.5f) / width * 2f - 1f;
                float r2 = u * u * 1.15f + v * v * 0.85f;
                float body = Mathf.Clamp01(1f - r2);
                float puff = body * body * (3f - 2f * body) * along;
                // Gentle wispy curl so cloud tendrils feel organic rather than hard ovals.
                float curl = 0.78f + 0.22f * Mathf.Sin(u * 4.7f + v * 3.1f) * Mathf.Cos(v * 5.3f - u * 2.4f);
                byte a = (byte)(Mathf.Clamp01(puff * curl) * 255f);
                pixels[y * width + x] = new Color32(246, 250, 255, a);
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply(true, true);
        return tex;
    }

    internal static Material CreateMaterial(Texture2D tex, bool additive = false, bool cameraFade = true)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (shader == null) shader = Shader.Find("Particles/Standard Unlit");
        if (shader == null) shader = Shader.Find("Sprites/Default");
        if (shader == null || !shader.isSupported) return null;

        var mat = new Material(shader) { name = "ProceduralRainStreakMat" };
        mat.SetOverrideTag("RenderType", "Transparent");
        mat.renderQueue = (int)RenderQueue.Transparent;
        if (mat.HasProperty(ShaderIds.Surface)) mat.SetFloat(ShaderIds.Surface, 1f);
        if (mat.HasProperty(ShaderIds.Blend)) mat.SetFloat(ShaderIds.Blend, 0f);
        if (mat.HasProperty(ShaderIds.SrcBlend)) mat.SetInt(ShaderIds.SrcBlend, (int)BlendMode.SrcAlpha);
        if (mat.HasProperty(ShaderIds.DstBlend)) mat.SetInt(ShaderIds.DstBlend, (int)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
        if (mat.HasProperty(ShaderIds.ZWrite)) mat.SetInt(ShaderIds.ZWrite, 0);
        if (mat.HasProperty(ShaderIds.Cull)) mat.SetInt(ShaderIds.Cull, (int)CullMode.Off);
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        if (shader.name == "Particles/Standard Unlit") mat.EnableKeyword("_ALPHABLEND_ON");
        if (mat.HasProperty(ShaderIds.BaseColor)) mat.SetColor(ShaderIds.BaseColor, Color.white);
        if (mat.HasProperty(ShaderIds.Color)) mat.SetColor(ShaderIds.Color, Color.white);
        if (mat.HasProperty(ShaderIds.CameraFadingEnabled)) mat.SetFloat(ShaderIds.CameraFadingEnabled, cameraFade ? 1f : 0f);
        if (mat.HasProperty(ShaderIds.CameraNearFadeDistance)) mat.SetFloat(ShaderIds.CameraNearFadeDistance, 0.7f);
        if (mat.HasProperty(ShaderIds.CameraFarFadeDistance)) mat.SetFloat(ShaderIds.CameraFarFadeDistance, 2.5f);
        if (mat.HasProperty(ShaderIds.CameraFadeParams)) mat.SetVector(ShaderIds.CameraFadeParams, new Vector4(0.7f, 1f / 1.8f, 0f, 0f));
        if (cameraFade) mat.EnableKeyword("_FADING_ON");
        if (mat.HasProperty(ShaderIds.BaseMap)) mat.SetTexture(ShaderIds.BaseMap, tex);
        if (mat.HasProperty(ShaderIds.MainTex)) mat.SetTexture(ShaderIds.MainTex, tex);
        return mat;
    }
}

/// <summary>
/// Makes the game's engine heat shimmer draw before the mod's clouds by lowering the render queue of its materials, and
/// restores the old order afterwards.
/// </summary>
internal sealed class HeatDistortionSorting
{
    private const string MaterialName = "HeatDistortion";
    private const int BeforeDeckQueue = 2957;

    private static readonly float[] LadderSeconds = { 0f, 4f, 12f, 30f, 60f };
    private const float RescanSeconds = 120f;
    private const int MaxMaterials = 16;

    private static readonly List<System.WeakReference<Material>> cachedHeatMaterials = new List<System.WeakReference<Material>>(4);
    private readonly Dictionary<Material, int> originals = new Dictionary<Material, int>();
    private float nextScan;
    private int ladderStep;
    private float ladderStart = -1f;
    private int sceneHandle = int.MinValue;

    public void Update(float now)
    {
        int handle = SceneManager.GetActiveScene().handle;
        if (handle != sceneHandle)
        {
            sceneHandle = handle;
            ladderStep = 0;
            ladderStart = now;
            ApplyCached();
            nextScan = originals.Count > 0 ? float.MaxValue : now;
        }
        if (now < nextScan || originals.Count >= MaxMaterials) return;
        bool ladderDone = ladderStep >= LadderSeconds.Length - 1;
        nextScan = !ladderDone ? ladderStart + LadderSeconds[++ladderStep] : now + RescanSeconds;

        Material[] all = Resources.FindObjectsOfTypeAll<Material>();
        for (int i = 0; i < all.Length && originals.Count < MaxMaterials; i++)
        {
            Material material = all[i];
            if (material == null || material.name != MaterialName) continue;
            bool known = false;
            for (int c = cachedHeatMaterials.Count - 1; c >= 0; c--)
            {
                if (!cachedHeatMaterials[c].TryGetTarget(out Material existing) || existing == null)
                    cachedHeatMaterials.RemoveAt(c);
                else if (ReferenceEquals(existing, material))
                    known = true;
            }
            if (!known) cachedHeatMaterials.Add(new System.WeakReference<Material>(material));
            if (!originals.ContainsKey(material))
            {
                originals[material] = material.renderQueue;
                material.renderQueue = BeforeDeckQueue;
            }
        }

        if (originals.Count > 0 || ladderDone) nextScan = float.MaxValue;
    }

    private void ApplyCached()
    {
        for (int i = cachedHeatMaterials.Count - 1; i >= 0; i--)
        {
            if (!cachedHeatMaterials[i].TryGetTarget(out Material material) || material == null)
            {
                cachedHeatMaterials.RemoveAt(i);
                continue;
            }
            if (originals.ContainsKey(material) || originals.Count >= MaxMaterials) continue;
            originals[material] = material.renderQueue;
            material.renderQueue = BeforeDeckQueue;
        }
    }

    public void Restore()
    {
        foreach (KeyValuePair<Material, int> entry in originals)
            if (entry.Key != null) entry.Key.renderQueue = entry.Value;
        originals.Clear();
        nextScan = 0f;
        sceneHandle = int.MinValue;
    }
}
