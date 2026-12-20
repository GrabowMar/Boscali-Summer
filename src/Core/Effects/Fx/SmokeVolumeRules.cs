using System;

namespace BoscaliSummer.Core.Effects.Fx;

internal readonly struct SmokeMaterialProfile
{
    public float Density { get; }
    public float Brightness { get; }
    public float Erosion { get; }
    public float Scatter { get; }
    public float Softness { get; }
    public float NoiseScale { get; }
    public float Wrap { get; }
    public float AmbientScale { get; }
    public float Flow { get; }
    public float NearFadeEnd { get; }
    public float FarFade { get; }

    public SmokeMaterialProfile(
        float density,
        float brightness,
        float erosion,
        float scatter,
        float softness,
        float noiseScale,
        float wrap,
        float ambientScale,
        float flow,
        float nearFadeEnd,
        float farFade)
    {
        Density = density;
        Brightness = brightness;
        Erosion = erosion;
        Scatter = scatter;
        Softness = softness;
        NoiseScale = noiseScale;
        Wrap = wrap;
        AmbientScale = ambientScale;
        Flow = flow;
        NearFadeEnd = nearFadeEnd;
        FarFade = farFade;
    }
}

internal static class SmokeVolumeRules
{
    public const string InstanceSuffix = " (Instance)";
    public const float ImpulseLifetimeSeconds = 2.2f;
    public const float NearFadeStartMeters = 4f;
    public const float VehicleBlastYield = 18f;

    public static readonly string[] SmokeMaterialNames =
    {
        "smokeRibbon",
        "smokeRibbonScatter",
        "smoke_background",
        "smoke_background2",
        "smoke_foreground",
        "smoke_midground",
        "smoke_midground_turbulent",
        "smoke_midground_turbulent_light",
        "smoke_missile",
    };

    private static readonly SmokeMaterialProfile RibbonProfile = new SmokeMaterialProfile(
        density: 0.88f, brightness: 1.22f, erosion: 0.22f, scatter: 0.62f, softness: 2.0f,
        noiseScale: 0.045f, wrap: 0.65f, ambientScale: 1.12f, flow: 1.4f, nearFadeEnd: 20f, farFade: 12000f);

    private static readonly SmokeMaterialProfile RibbonScatterProfile = new SmokeMaterialProfile(
        density: 0.84f, brightness: 1.28f, erosion: 0.26f, scatter: 0.72f, softness: 2.2f,
        noiseScale: 0.050f, wrap: 0.68f, ambientScale: 1.15f, flow: 1.35f, nearFadeEnd: 20f, farFade: 12000f);

    private static readonly SmokeMaterialProfile BackgroundProfile = new SmokeMaterialProfile(
        density: 0.95f, brightness: 0.92f, erosion: 0.26f, scatter: 0.42f, softness: 6.0f,
        noiseScale: 0.025f, wrap: 0.62f, ambientScale: 1.05f, flow: 0.70f, nearFadeEnd: 36f, farFade: 18000f);

    private static readonly SmokeMaterialProfile Background2Profile = new SmokeMaterialProfile(
        density: 1.02f, brightness: 0.86f, erosion: 0.28f, scatter: 0.38f, softness: 7.5f,
        noiseScale: 0.022f, wrap: 0.58f, ambientScale: 1.00f, flow: 0.65f, nearFadeEnd: 40f, farFade: 20000f);

    private static readonly SmokeMaterialProfile ForegroundProfile = new SmokeMaterialProfile(
        density: 0.98f, brightness: 0.98f, erosion: 0.32f, scatter: 0.48f, softness: 1.0f,
        noiseScale: 0.075f, wrap: 0.58f, ambientScale: 1.02f, flow: 1.15f, nearFadeEnd: 14f, farFade: 8000f);

    private static readonly SmokeMaterialProfile MidgroundProfile = new SmokeMaterialProfile(
        density: 1.08f, brightness: 0.96f, erosion: 0.34f, scatter: 0.46f, softness: 2.5f,
        noiseScale: 0.050f, wrap: 0.56f, ambientScale: 1.00f, flow: 1.00f, nearFadeEnd: 24f, farFade: 12000f);

    private static readonly SmokeMaterialProfile MidgroundTurbulentProfile = new SmokeMaterialProfile(
        density: 1.18f, brightness: 0.72f, erosion: 0.38f, scatter: 0.36f, softness: 2.5f,
        noiseScale: 0.055f, wrap: 0.52f, ambientScale: 0.88f, flow: 1.10f, nearFadeEnd: 24f, farFade: 12000f);

    private static readonly SmokeMaterialProfile MidgroundTurbulentLightProfile = new SmokeMaterialProfile(
        density: 1.08f, brightness: 1.12f, erosion: 0.34f, scatter: 0.52f, softness: 2.5f,
        noiseScale: 0.055f, wrap: 0.60f, ambientScale: 1.08f, flow: 1.05f, nearFadeEnd: 24f, farFade: 12000f);

    private static readonly SmokeMaterialProfile MissileProfile = new SmokeMaterialProfile(
        density: 1.15f, brightness: 1.18f, erosion: 0.36f, scatter: 0.58f, softness: 2.0f,
        noiseScale: 0.090f, wrap: 0.62f, ambientScale: 1.06f, flow: 2.10f, nearFadeEnd: 18f, farFade: 14000f);

    public static readonly SmokeMaterialProfile ObscurantScreenProfile = new SmokeMaterialProfile(
        density: 1.06f, brightness: 0.92f, erosion: 0.38f, scatter: 0.56f, softness: 2.5f,
        noiseScale: 0.085f, wrap: 0.42f, ambientScale: 0.78f, flow: 1.25f, nearFadeEnd: 12f, farFade: 14000f);

    public static string NormalizeMaterialName(string rawName)
    {
        if (string.IsNullOrEmpty(rawName)) return string.Empty;
        string trimmed = rawName.Trim();
        while (trimmed.EndsWith(InstanceSuffix, StringComparison.Ordinal))
            trimmed = trimmed.Substring(0, trimmed.Length - InstanceSuffix.Length);
        return trimmed;
    }

    public static bool IsSmokeMaterial(string rawName) => TryGetProfile(rawName, out _);

    public static bool TryGetProfile(string rawName, out SmokeMaterialProfile profile)
    {
        switch (NormalizeMaterialName(rawName))
        {
            case "smokeRibbon":
                profile = RibbonProfile;
                return true;
            case "smokeRibbonScatter":
                profile = RibbonScatterProfile;
                return true;
            case "smoke_background":
                profile = BackgroundProfile;
                return true;
            case "smoke_background2":
                profile = Background2Profile;
                return true;
            case "smoke_foreground":
                profile = ForegroundProfile;
                return true;
            case "smoke_midground":
                profile = MidgroundProfile;
                return true;
            case "smoke_midground_turbulent":
                profile = MidgroundTurbulentProfile;
                return true;
            case "smoke_midground_turbulent_light":
                profile = MidgroundTurbulentLightProfile;
                return true;
            case "smoke_missile":
                profile = MissileProfile;
                return true;
            default:
                profile = default;
                return false;
        }
    }

    public static SmokeMaterialProfile ProfileFor(string rawName) =>
        TryGetProfile(rawName, out SmokeMaterialProfile profile) ? profile : MidgroundProfile;

    // Keep explosions solid on Low quality by flooring density at 0.80 instead of fading them out.
    public static float QualityDensity(float particleScale) =>
        0.80f + 0.20f * QualityT(particleScale);

    public static float QualityFarFadeScale(float particleScale) =>
        0.78f + 0.22f * QualityT(particleScale);

    public static float QualityErosionScale(float particleScale) =>
        0.85f + 0.15f * QualityT(particleScale);

    public static float QualityBlastPushScale(float particleScale) =>
        0.65f + 0.35f * QualityT(particleScale);

    public static float ImpulseRadius(float ageSeconds, float baseRadius)
    {
        if (!IsFinite(baseRadius) || baseRadius <= 0f) return 0f;
        float t = NormalizedAge(ageSeconds);
        float inv = 1f - t;
        return baseRadius * (0.65f + 0.95f * (1f - inv * inv));
    }

    public static float ImpulseHeat(float ageSeconds)
    {
        if (!IsFinite(ageSeconds) || ageSeconds >= ImpulseLifetimeSeconds) return 0f;
        float t = NormalizedAge(ageSeconds);
        float inv = 1f - t;
        return inv * inv;
    }

    public static float BlastPulseRadius(float blastYield)
    {
        if (!IsFinite(blastYield) || blastYield <= 0f) return 0f;
        float r = 18f + 9f * (float)System.Math.Pow(blastYield, 0.35);
        return Clamp(r, 20f, 220f);
    }

    private static float QualityT(float particleScale) =>
        !IsFinite(particleScale) ? 1f : Clamp((particleScale - 0.5f) / 0.5f, 0f, 1f);

    private static float NormalizedAge(float ageSeconds) =>
        !IsFinite(ageSeconds) || ageSeconds <= 0f ? 0f : Clamp(ageSeconds / ImpulseLifetimeSeconds, 0f, 1f);

    private static float Clamp(float value, float min, float max) =>
        value < min ? min : (value > max ? max : value);

    private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
}
