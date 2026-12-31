using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.World.Domain;

internal static class RainVisualMath
{
    public const int MaxParticles = 2500;
    // With RainScreen's streaks filling the air, the drops only have to give depth close by.
    public const float VeiledShare = 0.4f;
    public const float BaseEmissionSlow = 800f;
    public const float BaseEmissionFast = 12000f;
    public const float ReferenceSpeed = 250f;

    public static float EmissionRate(float apparentSpeed, float intensity, float density, float gust)
    {
        float t = Scalar.Clamp01(apparentSpeed / ReferenceSpeed);
        float rate = BaseEmissionSlow + (BaseEmissionFast - BaseEmissionSlow) * t;
        return rate * Scalar.Clamp01(intensity) * Math.Max(0f, density) * Math.Max(0f, gust);
    }

    public static float StreakAlpha(float intensity)
    {
        float i = Scalar.Clamp01(intensity);
        return 0.26f * i + 0.22f * i * i;
    }

    // Metres a drop smears over in the eye: a short line at a hover, a long one at speed.
    public static float StreakLength(float apparentSpeed) => Math.Max(0.35f, Math.Min(2.4f, apparentSpeed / 26f));

    public static void ViewCoverage(float fieldOfView, float aspect, out float width, out float height)
    {
        float fov = Math.Max(20f, Math.Min(110f, fieldOfView));
        float ratio = Math.Max(0.6f, Math.Min(2.4f, aspect));
        float span = 16f * (float)Math.Tan(fov * Math.PI / 360.0);
        height = Math.Max(14f, Math.Min(20f, span));
        width = Math.Max(18f, Math.Min(26f, span * ratio));
    }

    public static float CloudRoughness(float heapCover, float coreDepth, float turbulence) =>
        Scalar.Clamp01(0.10f + 0.50f * Scalar.Clamp01(heapCover) + 0.60f * Scalar.Clamp01(coreDepth) +
            0.20f * Scalar.Clamp01(turbulence));

    public static float GustFactor(float missionTime, int seed)
    {
        double g = 1.0
            + 0.15 * Math.Sin(missionTime * 0.6 + seed * 0.37)
            + 0.10 * Math.Sin(missionTime * 1.9 + seed * 1.31);
        return (float)Math.Max(0.75, Math.Min(1.25, g));
    }

    public static float ClampRateToBudget(float emissionRate, float lifetime, int maxParticles)
    {
        if (lifetime <= 0.01f || maxParticles <= 0) return Math.Max(0f, emissionRate);
        return Math.Min(Math.Max(0f, emissionRate), maxParticles / lifetime);
    }

    // Soften foreshortened streaks that collapse into bright dots when flying directly into rain.
    public static float HeadOnFade(float forwardDot, float apparentSpeed)
    {
        float align = Scalar.SmoothStep(0.84f, 0.99f, Math.Abs(forwardDot));
        float fast = Scalar.SmoothStep(35f, 120f, apparentSpeed);
        return 1f - 0.48f * align * fast;
    }
}

internal static class RainSkyMath
{
    public const float MaxFogMultiplier = 2.6f;
    public const float MinAmbientMultiplier = 0.62f;
    public const float RainFogCap = 0.00055f, SnowFogCap = 0.0025f;
    public const float ShadeAmbientGrey = 0.65f;

    public static float FogMultiplier(float rain) => 1f + (MaxFogMultiplier - 1f) * Scalar.Clamp01(rain);

    public static void FogTint(float rain, ref float r, ref float g, ref float b)
    {
        float k = Scalar.Clamp01(rain);
        if (k <= 0f) return;
        float lum = 0.2126f * r + 0.7152f * g + 0.0722f * b;
        float grey = 0.55f * k;
        float dark = 1f - 0.28f * k;
        r = Scalar.Clamp01((r + (lum - r) * grey) * dark);
        g = Scalar.Clamp01((g + (lum - g) * grey) * dark);
        b = Scalar.Clamp01((b + (lum - b) * grey) * dark);
    }

    public static float AmbientMultiplier(float rain) => 1f - (1f - MinAmbientMultiplier) * Scalar.Clamp01(rain);

    // snowfall is rain intensity times the snow fraction; it whitens the fog and cuts visibility instead of darkening it.
    public static float FogCap(float snowfall) => RainFogCap + (SnowFogCap - RainFogCap) * Scalar.Clamp01(snowfall);
    public static float SnowFogMultiplier(float snowfall) => 1f + 4f * Scalar.Clamp01(snowfall);
    public static float SnowFogFloor(float snowfall) => 0.0015f * Scalar.Clamp01(snowfall);
    public static float SnowAmbient(float snowfall) => 1f - 0.1f * Scalar.Clamp01(snowfall);

    public static void SnowFogTint(float snowfall, ref float r, ref float g, ref float b)
    {
        float k = Scalar.Clamp01(snowfall);
        if (k <= 0f) return;
        float white = 1.08f * (0.2126f * r + 0.7152f * g + 0.0722f * b);
        r = Scalar.Clamp01(r + (white * 0.94f - r) * k);
        g = Scalar.Clamp01(g + (white * 0.97f - g) * k);
        b = Scalar.Clamp01(b + (white * 1.03f - b) * k);
    }

    public static float ShadeAmbient(float shade) => 1f - 0.55f * Scalar.Clamp01(shade);
    public static float ShadeFog(float shade) => 1f + 1.6f * Scalar.Clamp01(shade);
    public static float HazeFloor(float rain, float shade) => 0.00012f * Scalar.Clamp01(rain) + 0.00015f * Scalar.Clamp01(shade);

    public static bool IsOwnWrite(float written, float now)
    {
        float tolerance = Math.Max(1e-7f, Math.Abs(written) * 1e-4f);
        return Math.Abs(now - written) <= tolerance;
    }

    public static void StreakColor(float fogR, float fogG, float fogB, float lightLevel,
        out float r, out float g, out float b)
    {
        float light = Math.Max(Scalar.Clamp01(lightLevel), 0.06f) * 0.85f; // drops gather the bright sky, so they stand out light
        const float blend = 0.45f;
        r = (fogR + (0.80f - fogR) * blend) * light;
        g = (fogG + (0.86f - fogG) * blend) * light;
        b = (fogB + (0.95f - fogB) * blend) * light;
    }
}

/// <summary>
/// Colour maths for light under cloud: greys and dims the sun below an overcast, darkens moonlit nights and clouds, and
/// adds golden hour haze.
/// </summary>
internal static class OvercastLook
{
    public const float CoverFloor = 0.1f;
    public const float DeckBlend = 450f;
    public const float SunFloor = 0.15f;
    public const float TintGrey = 0.8f, TintDark = 0.35f;
    public const float NightLightNew = 0.35f, NightLightFull = 0.4f;
    public const float NightBlue = 0.6f;

    public static float Shade(float skyCover, float cameraY, float deckTop)
    {
        if (!Scalar.IsFinite(skyCover) || !Scalar.IsFinite(cameraY) || !Scalar.IsFinite(deckTop)) return 0f;
        float cover = Scalar.Clamp01((skyCover - CoverFloor) / (1f - CoverFloor));
        float below = 1f - WeatherMath.Smoothstep(deckTop - DeckBlend, deckTop + DeckBlend, cameraY);
        return cover * below;
    }

    public static void NightHaze(float sunHeight, float shade, ref float r, ref float g, ref float b)
    {
        if (!Scalar.IsFinite(sunHeight) || !Scalar.IsFinite(shade)) return;
        float night = 1f - WeatherMath.Smoothstep(-0.12f, 0f, sunHeight);
        if (night <= 0f) return;
        float lum = 0.2126f * r + 0.7152f * g + 0.0722f * b;
        float dark = 1f - TintDark * night * (1f - Scalar.Clamp01(shade));
        r = (r + (lum - r) * night) * dark;
        g = (g + (lum - g) * night) * dark;
        b = (b + (lum - b) * night) * dark;
    }

    public static float Night(float sunHeight) =>
        Scalar.IsFinite(sunHeight) ? 1f - WeatherMath.Smoothstep(-0.12f, 0f, sunHeight) : 0f;

    public static float NightLight(float sunHeight, float moon)
    {
        float night = Night(sunHeight);
        if (night <= 0f) return 1f;
        float full = Scalar.IsFinite(moon) ? Scalar.Clamp01(moon / 0.5f) : 0f;
        float floor = NightLightNew + (NightLightFull - NightLightNew) * full;
        return 1f + (floor - 1f) * night;
    }

    public static void NightAmbient(float sunHeight, float moon, ref float r, ref float g, ref float b)
    {
        float night = Night(sunHeight);
        if (night <= 0f) return;
        float k = NightLight(sunHeight, moon), pull = NightBlue * night;
        float lum = 0.2126f * r + 0.7152f * g + 0.0722f * b;
        r = (r + (lum * 0.78f - r) * pull) * k;
        g = (g + (lum * 1.02f - g) * pull) * k;
        b = (b + (lum * 1.5f - b) * pull) * k;
    }

    public static void NightCloudDirect(bool isMoon, ref float r, ref float g, ref float b)
    {
        if (!isMoon) return;
        if (!Scalar.IsFinite(r) || !Scalar.IsFinite(g) || !Scalar.IsFinite(b)) { r = g = b = 0f; return; }
        const float scale = 0.44f; // sRGB 0.44 (~0.165x linear radiance) so full moonlight sculpts silver crests without glowing like daylight
        const float pull = 0.78f;
        float lum = 0.2126f * r + 0.7152f * g + 0.0722f * b;
        r = Math.Max(0f, (r + (lum * 0.80f - r) * pull) * scale);
        g = Math.Max(0f, (g + (lum * 0.94f - g) * pull) * scale);
        b = Math.Max(0f, (b + (lum * 1.15f - b) * pull) * scale);
    }

    public static void NightCloudFill(float sunHeight, ref float ambR, ref float ambG, ref float ambB,
        ref float gndR, ref float gndG, ref float gndB)
    {
        float night = Night(sunHeight);
        if (night <= 0f) return;
        if (!Scalar.IsFinite(ambR) || !Scalar.IsFinite(ambG) || !Scalar.IsFinite(ambB)) ambR = ambG = ambB = 0f;
        if (!Scalar.IsFinite(gndR) || !Scalar.IsFinite(gndG) || !Scalar.IsFinite(gndB)) gndR = gndG = gndB = 0f;
        float ambK = 1f - 0.40f * night;
        float gndK = 1f - 0.58f * night;
        float pull = 0.65f * night;
        float aLum = 0.2126f * ambR + 0.7152f * ambG + 0.0722f * ambB;
        ambR = Math.Max(0f, (ambR + (aLum * 0.74f - ambR) * pull) * ambK);
        ambG = Math.Max(0f, (ambG + (aLum * 0.92f - ambG) * pull) * ambK);
        ambB = Math.Max(0f, (ambB + (aLum * 1.24f - ambB) * pull) * ambK);
        float gLum = 0.2126f * gndR + 0.7152f * gndG + 0.0722f * gndB;
        gndR = Math.Max(0f, (gndR + (gLum * 0.76f - gndR) * pull) * gndK);
        gndG = Math.Max(0f, (gndG + (gLum * 0.92f - gndG) * pull) * gndK);
        gndB = Math.Max(0f, (gndB + (gLum * 1.18f - gndB) * pull) * gndK);
    }

    public static float SunScale(float shade) => 1f - (1f - SunFloor) * Scalar.Clamp01(shade);

    public static void Tint(float shade, ref float r, ref float g, ref float b)
    {
        float k = Scalar.Clamp01(shade);
        if (k <= 0f) return;
        float lum = 0.2126f * r + 0.7152f * g + 0.0722f * b;
        float grey = TintGrey * k, dark = 1f - TintDark * k;
        r = Scalar.Clamp01((r + (lum - r) * grey) * dark);
        g = Scalar.Clamp01((g + (lum - g) * grey) * dark);
        b = Scalar.Clamp01((b + (lum - b) * grey) * dark);
    }

    public static float GoldenHour(float sunHeight) =>
        Scalar.IsFinite(sunHeight)
            ? WeatherMath.Smoothstep(-0.05f, 0.08f, sunHeight) * (1f - WeatherMath.Smoothstep(0.14f, 0.34f, sunHeight))
            : 0f;

    public static float AtmosphericHazeFloor(float amount, float altitude, float sunHeight)
    {
        if (!Scalar.IsFinite(amount) || !Scalar.IsFinite(altitude) || !Scalar.IsFinite(sunHeight) || amount <= 0f) return 0f;
        float k = Scalar.Clamp01(amount);
        float alt = (float)Math.Exp(-Math.Max(0f, altitude) / 1400f);
        float golden = 1f + 0.35f * GoldenHour(sunHeight);
        return 0.00014f * k * alt * golden;
    }

    public static void GoldenHazeTint(float amount, float sunHeight, float shade, float altitude, ref float r, ref float g, ref float b)
    {
        if (!Scalar.IsFinite(amount) || !Scalar.IsFinite(sunHeight) || !Scalar.IsFinite(shade) || !Scalar.IsFinite(altitude) || amount <= 0f) return;
        float golden = GoldenHour(sunHeight);
        if (golden <= 0f) return;
        float alt = (float)Math.Exp(-Math.Max(0f, altitude) / 5500f);
        float k = Scalar.Clamp01(amount) * golden * (1f - Scalar.Clamp01(shade) * 0.7f) * alt * 0.48f;
        if (k <= 0f) return;
        float lum = 0.2126f * r + 0.7152f * g + 0.0722f * b;
        r += (lum * 1.24f - r) * k;
        g += (lum * 0.99f - g) * k;
        b += (lum * 0.76f - b) * k;
    }

    public static float SkyHaze(float visibilityKm, float atmosHaze, float altitude)
    {
        float vis = Scalar.IsFinite(visibilityKm) ? visibilityKm : 50f;
        float visHaze = 1f - WeatherMath.Smoothstep(6f, 48f, vis);
        float ah = Scalar.IsFinite(atmosHaze) ? Scalar.Clamp01(atmosHaze) : 0f;
        float h = Scalar.IsFinite(altitude) ? Math.Max(0f, altitude) : 0f;
        return Scalar.Clamp01(visHaze + ah * 0.42f * (float)Math.Exp(-h / 3500f));
    }
}

internal struct CloudDynamicLight
{
    public float X, Y, Z;
    public float Radius;
    public float R, G, B;
    public float FlashWeight;
    public float Tightness;
    public int Index;
    public float Score;
}

internal static class CloudDynamicLightMath
{
    public const int MaxLights = 4;

    public static float EvaluateScore(float camX, float camY, float camZ, in CloudDynamicLight light)
    {
        if (!Scalar.IsFinite(camX) || !Scalar.IsFinite(camY) || !Scalar.IsFinite(camZ) ||
            !Scalar.IsFinite(light.X) || !Scalar.IsFinite(light.Y) || !Scalar.IsFinite(light.Z) ||
            !Scalar.IsFinite(light.Radius) || light.Radius < 50f ||
            !Scalar.IsFinite(light.R) || !Scalar.IsFinite(light.G) || !Scalar.IsFinite(light.B) ||
            light.R < 0f || light.G < 0f || light.B < 0f)
            return 0f;
        float peak = Math.Max(light.R, Math.Max(light.G, light.B));
        if (peak <= 0.005f) return 0f;
        float dx = light.X - camX, dy = light.Y - camY, dz = light.Z - camZ;
        float dist = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
        float reach = light.Radius * 2.5f + 12000f;
        if (!(dist < reach)) return 0f;
        // Weight by visual angular power (radius * radiance / (distance + radius)) so nearby flares/afterburners
        // and huge distant nuclear fireballs/blasts compete fairly for the 4 GPU slots.
        float angular = light.Radius / (dist + light.Radius * 0.65f);
        float fw = Scalar.IsFinite(light.FlashWeight) ? Scalar.Clamp01(light.FlashWeight) : 0f;
        return peak * angular * (1f + 0.5f * fw);
    }

    public static void TryInsert(CloudDynamicLight[] slots, ref int count, float camX, float camY, float camZ, CloudDynamicLight candidate)
    {
        if (slots == null || slots.Length == 0) return;
        candidate.FlashWeight = Scalar.IsFinite(candidate.FlashWeight) ? Scalar.Clamp01(candidate.FlashWeight) : 0f;
        float score = EvaluateScore(camX, camY, camZ, candidate);
        if (!(score > 0.002f)) return;
        candidate.Score = score;
        int cap = Math.Min(slots.Length, MaxLights);
        if (count < cap)
        {
            slots[count++] = candidate;
            return;
        }
        int worst = 0;
        float worstScore = slots[0].Score;
        for (int i = 1; i < cap; i++)
        {
            if (slots[i].Score < worstScore) { worstScore = slots[i].Score; worst = i; }
        }
        if (score > worstScore) slots[worst] = candidate;
    }

    // A light around the camera would fill the whole view (your own burner turned every cloud orange), so it fades out as the camera nears it.
    public static float NearFade(float distance, float radius) => WeatherMath.Smoothstep(0f, radius, distance);

    public static float NightBoost(float sunHeight)
    {
        float night = OvercastLook.Night(sunHeight);
        return 1f + 0.75f * night;
    }

    public static float AirbaseGlowWeight(float sunHeight) =>
        Scalar.IsFinite(sunHeight) ? 1f - WeatherMath.Smoothstep(-0.08f, 0.02f, sunHeight) : 0f;

    // Suppress night airfield skyglow smoothly as the SA-74N power grid blackout collapses airbase lighting.
    public static float AirbaseGlowWithBlackout(float sunHeight, float blackout01)
    {
        float b = Scalar.IsFinite(blackout01) ? Scalar.Clamp01(blackout01) : 0f;
        return AirbaseGlowWeight(sunHeight) * (1f - b);
    }

    // Expanded dynamic light radius for nuclear flashes & fireballs so the blast-cleared cloud wall (32-48 km+) ignites.
    public static float NuclearLightRadius(float fireballRadiusM, float yieldScale, float flash01, float firestorm01)
    {
        float y = Scalar.IsFinite(yieldScale) ? Scalar.Clamp(yieldScale, 0.4f, 1.5f) : 1f;
        float fb = Scalar.IsFinite(fireballRadiusM) ? Math.Max(0f, fireballRadiusM) : 0f;
        float fl = Scalar.IsFinite(flash01) ? Scalar.Clamp01(flash01) : 0f;
        float fs = Scalar.IsFinite(firestorm01) ? Scalar.Clamp01(firestorm01) : 0f;
        float flashReach = Scalar.Lerp(54000f, 92000f, fl) * y;
        float fireballReach = Scalar.Clamp(fb * 14f, 24000f, 68000f * y);
        float firestormReach = 48000f * y * fs;
        return Math.Max(Math.Max(flashReach * fl, fireballReach), firestormReach);
    }

    // Hue-preserving soft shoulder (peak / (1 + peak / ceiling)) so nearby cumulus clouds catch intense molten-orange or
    // actinic flash rim bounce without clipping flat pure white and losing internal billowing volume.
    public static void SoftClampNuclearLight(ref float r, ref float g, ref float b, float ceiling)
    {
        if (!Scalar.IsFinite(r) || !Scalar.IsFinite(g) || !Scalar.IsFinite(b) || !Scalar.IsFinite(ceiling) || ceiling <= 0f)
        {
            r = g = b = 0f;
            return;
        }
        r = Math.Max(0f, r);
        g = Math.Max(0f, g);
        b = Math.Max(0f, b);
        float peak = Math.Max(r, Math.Max(g, b));
        if (peak <= 1e-5f) return;
        float mapped = peak / (1f + peak / ceiling);
        float scale = mapped / peak;
        r *= scale;
        g *= scale;
        b *= scale;
    }
}

/// <summary>
/// Pure sky-scattering, sun-disc and crepuscular-shaft modulation for nuclear aftermath so AtmosphereSky, SunDisc and
/// SunShafts shift coherently from blinding flash bounce to bruised amber/ash-violet dusk and cold nuclear winter.
/// </summary>
internal static class NuclearSkyMath
{
    public static float StratosphericDust(float baseDust, float ashDark01, float firestorm01)
    {
        float b = Scalar.IsFinite(baseDust) ? Math.Max(0f, baseDust) : 0.6f;
        float d = Scalar.IsFinite(ashDark01) ? Scalar.Clamp01(ashDark01) : 0f;
        float f = Scalar.IsFinite(firestorm01) ? Scalar.Clamp01(firestorm01) : 0f;
        // SkyAir.hlsl multiplies _SkyAirMix.y by 0.00022 at 20 km; 12..24 creates rich volcanic/nuclear twilight scattering.
        return b + 16f * d + 10f * f;
    }

    public static float LowHazeBoost(float baseMist, float ashDark01, float firestorm01)
    {
        float m = Scalar.IsFinite(baseMist) ? Math.Max(0f, baseMist) : 1f;
        float d = Scalar.IsFinite(ashDark01) ? Scalar.Clamp01(ashDark01) : 0f;
        float f = Scalar.IsFinite(firestorm01) ? Scalar.Clamp01(firestorm01) : 0f;
        return m + 2.4f * d + 1.6f * f;
    }

    // Attenuate and redden the visible sun disc through nuclear soot and firestorm smoke.
    public static void ModulateSunDisc(float ashDark01, float firestorm01, float winter01,
        ref float r, ref float g, ref float b)
    {
        float d = Scalar.IsFinite(ashDark01) ? Scalar.Clamp01(ashDark01) : 0f;
        float f = Scalar.IsFinite(firestorm01) ? Scalar.Clamp01(firestorm01) : 0f;
        float w = Scalar.IsFinite(winter01) ? Scalar.Clamp01(winter01) : 0f;
        float soot = Scalar.Clamp01(Math.Max(d, f * 0.85f));
        if (soot <= 0.001f) return;

        // Firestorm: blood-orange copper ember disc (~20-35% peak). Mature winter: dim choked smoky disc (~10-18%).
        float scale = Scalar.Lerp(1f, Scalar.Lerp(0.28f, 0.13f, w), soot);
        float redBias = Scalar.Clamp01(f * 0.90f + d * 0.45f * (1f - 0.55f * w));
        r = Math.Max(0f, r * scale * Scalar.Lerp(1f, 1.18f, redBias));
        g = Math.Max(0f, g * scale * Scalar.Lerp(1f, 0.36f, redBias) * Scalar.Lerp(1f, 0.72f, w));
        b = Math.Max(0f, b * scale * Scalar.Lerp(1f, 0.10f, redBias) * Scalar.Lerp(1f, 0.58f, w));
    }

    // Tint and modulate sun shafts for brooding amber-crimson firestorm rays -> muted cold ash rays, suppressing whiteout bloom.
    public static float ModulateSunShafts(float flash01, float ashDark01, float firestorm01, float winter01,
        ref float r, ref float g, ref float b)
    {
        float fl = Scalar.IsFinite(flash01) ? Scalar.Clamp01(flash01) : 0f;
        float d = Scalar.IsFinite(ashDark01) ? Scalar.Clamp01(ashDark01) : 0f;
        float f = Scalar.IsFinite(firestorm01) ? Scalar.Clamp01(firestorm01) : 0f;
        float w = Scalar.IsFinite(winter01) ? Scalar.Clamp01(winter01) : 0f;

        float flashSuppress = 1f - WeatherMath.Smoothstep(0.08f, 0.45f, fl);
        float dust = Scalar.Clamp01(Math.Max(d, f));
        if (dust > 0.001f)
        {
            float fireMix = Scalar.Clamp01(f * (1f - 0.55f * w));
            r *= Scalar.Lerp(1f, Scalar.Lerp(0.75f, 1.15f, fireMix), dust);
            g *= Scalar.Lerp(1f, Scalar.Lerp(0.65f, 0.46f, fireMix), dust);
            b *= Scalar.Lerp(1f, Scalar.Lerp(0.62f, 0.20f, fireMix), dust);
        }
        float strengthScale = Scalar.Lerp(1f, Scalar.Lerp(0.82f, 0.34f, w), dust) * flashSuppress;
        return Scalar.Clamp01(strengthScale);
    }
}

internal static class AtmosphericSurfaceMath
{
    internal static float AdvanceWetness(float wetness, float rain, float seconds)
    {
        float from = Scalar.Clamp01(wetness), target = Scalar.Clamp01(rain);
        float amount = Math.Max(0f, seconds) / (target > from ? 35f : 180f);
        return target > from ? Math.Min(target, from + amount) : Math.Max(target, from - amount);
    }

    internal static float ColdTarget(float temperatureC, float recentLiquid) =>
        WeatherMath.Smoothstep(0f, 10f, -temperatureC) * Scalar.Clamp01(recentLiquid) * 0.35f;

    // Full cover after ~10 min of heavy snowfall; melts above 1 C, faster the warmer it is.
    internal static float AdvanceSnow(float cover, float snowfall, float temperatureC, float seconds)
    {
        float dt = Math.Max(0f, seconds);
        return Scalar.Clamp01(cover + Scalar.Clamp01(snowfall) * dt / 600f - Math.Max(0f, temperatureC - 1f) * dt / 1800f);
    }

    // Global altitude where WeatherClimate.Snow reaches half (0.5 C) under the 6.5 C/km lapse rate.
    internal static float SnowLine(float seaLevelC) => (seaLevelC - 0.5f) / 0.0065f;

    // Game 0.35 TerrainShader2's _snow_level for a snow line (m above sea) and fresh cover: its snow edge sits near
    // 2400 m * (1 - level). Old snow shows from 500 m above the line and fresh snow fills down to it, as in the bake.
    // shortcut: 2400 m is Heartland's mask scale (Ignus's mask is blank); re-measure with the kit's port035-snow-native when another map gets one.
    internal static float NativeSnowLevel(float cover, float line) =>
        Scalar.Clamp01(1f - (line + 500f * (1f - Scalar.Clamp01(cover))) / 2400f);
}

internal static class CanopyScoring
{
    public const float MinPaneDiameter = 0.6f;

    public static bool PlausibleBounds(float eyeDistance, float diameter) =>
        eyeDistance >= 0f && eyeDistance <= 4f && diameter >= MinPaneDiameter && diameter <= 32f;

    // Outer canopy and inner shell share centre and size; draw rain on only one of them.
    public static bool SamePane(float centreDistance, float diameterA, float diameterB)
    {
        float larger = Math.Max(diameterA, diameterB);
        return larger > 0f && centreDistance <= 0.06f * larger && Math.Abs(diameterA - diameterB) <= 0.06f * larger;
    }

    public static int ScoreSurface(string obj, string mat, string shader, bool transparent,
        float eyeDistance, float diameter)
    {
        if (!transparent || !PlausibleBounds(eyeDistance, diameter)) return 0;
        int score = ScoreGlass(obj, mat, shader);
        return score >= 80 ? score : 0;
    }

    public static int ScoreGlass(string objectName, string materialName, string shaderName)
    {
        string obj = (objectName ?? string.Empty).ToLowerInvariant();
        string mat = (materialName ?? string.Empty).ToLowerInvariant();
        string shd = (shaderName ?? string.Empty).ToLowerInvariant();

        if (ContainsAny(obj, "gunsight", "sightglass", "hud", "hmd", "combiner", "reflector", "collimator", "mirror", "mfd", "mfdscreen")) return -500;
        if (ContainsAny(mat, "gunsight", "hud", "hmd", "combiner", "reflector", "collimator", "mirror", "mfd", "reticle", "sight")) return -500;
        if (ContainsAny(obj, "lamp", "light", "beacon", "strobe", "tire", "wheel", "gear")) return -500;
        if (ContainsAny(mat, "lamp", "light", "beacon", "strobe", "tire", "emissive")) return -500;

        int score = 0;
        if (ContainsAny(obj, "canopy")) score += 400;
        if (ContainsAny(obj, "windscreen", "windshield")) score += 350;
        if (ContainsAny(obj, "cockpitglass", "cockpit_glass", "glasscanopy")) score += 300;
        if (ContainsAny(mat, "canopy")) score += 250;
        if (ContainsAny(mat, "windscreen", "windshield")) score += 220;
        if (ContainsAny(mat, "glass") && !ContainsAny(mat, "fiberglass", "plexiglass_nose")) score += 120;
        if (ContainsAny(obj, "cockpit") && ContainsAny(mat, "glass", "transparent")) score += 150;
        if (ContainsAny(shd, "glass", "transparent")) score += 60;
        if (ContainsAny(obj, "glass")) score += 80;
        return score;
    }

    private static bool ContainsAny(string haystack, params string[] needles)
    {
        for (int i = 0; i < needles.Length; i++)
            if (haystack.Contains(needles[i])) return true;
        return false;
    }
}

internal static class CanopyShaderParams
{
    public static float Wetness(float current, float rain, float speedNorm, float dt)
    {
        current = Scalar.Clamp01(current);
        float target = Scalar.Clamp01(rain);
        float rate = target > current ? 0.5f : 0.025f + Scalar.Clamp01(speedNorm) * 0.12f;
        float step = Math.Max(0f, dt) * rate;
        return current < target ? Math.Min(target, current + step) : Math.Max(target, current - step);
    }

    // How hard slipstream and G tear at the beads: 0 lets only heavy ones run, 1 clears the glass. Most of it comes during the take-off run.
    public static float Shear(float airspeedMps, float apparentG)
    {
        float q = Math.Max(0f, airspeedMps) / 55f;
        return Scalar.Clamp01(1f - (float)Math.Exp(-q * q) + 0.1f * Math.Max(0f, apparentG - 1f));
    }

    public static float Evaporation(float temperatureC, float dewpointC)
    {
        float deficit = Scalar.Clamp01((temperatureC - dewpointC) / 15f);
        float warmth = Scalar.Clamp01((temperatureC + 10f) / 40f);
        return 0.2f + deficit * 0.8f + warmth * 0.4f;
    }

    // Per-second melt of flakes resting on glass; cockpit heat melts them slowly even below 0 C.
    public static float SnowMelt(float temperatureC) => 0.25f + 0.75f * Scalar.Clamp01((temperatureC + 3f) / 6f);
}

internal static class LightningMath
{
    public const float SoundSpeed = 343f;

    public static float FlashEnvelope(float t)
    {
        if (t < 0f) return 0f;
        float flash = (float)Math.Exp(-t / 0.09);
        if (t >= 0.12f) flash += 0.6f * (float)Math.Exp(-(t - 0.12f) / 0.12);
        if (t >= 0.38f) flash += 0.45f * (float)Math.Exp(-(t - 0.38f) / 0.10);
        return flash > 1f ? 1f : flash;
    }

    public static float ThunderDelay(float distanceM) => Math.Max(0f, distanceM) / SoundSpeed;

    public static float ThunderGain(float distanceM, float master) =>
        Scalar.Clamp(2500f / (2500f + Math.Max(0f, distanceM)), 0f, 1f) * Math.Max(0f, master);
}

internal struct LightningEvent
{
    internal float X, Y, Z, BottomY, Time;
    internal float Top;
    internal float Base;
    internal uint Seed;
}

internal static class StormLightning
{
    internal const float SlotSeconds = 2f;
    internal const float StrikeBoost = 2f;

    internal static bool TryCell(in StormCell cell, in TapeFrame frame, int slot, out LightningEvent strike)
    {
        frame.FromTape(cell.X, cell.Z, out float x, out float z);
        return TryEvent(x, z, cell.Radius, cell.Top, cell.Base, cell.LightningRate, cell.Seed, slot, out strike);
    }

    internal static bool TryHero(in Superstructure s, uint layoutSeed, int slot, out LightningEvent strike)
    {
        strike = default;
        // The other set pieces are made of storm cells and strike as those.
        if (s.Kind != SuperstructureKind.StormEye || s.Strength < 0.3f) return false;
        uint seed = layoutSeed ^ unchecked((uint)(11939 * ((int)s.Set + 1)));
        return TryEvent(s.X, s.Z, s.Size, s.Top, 1300f, 2f + 6f * s.Strength, seed, slot, out strike);
    }

    private static bool TryEvent(float x, float z, float radius, float top, float bottom, float rate, uint seed, int slot, out LightningEvent strike)
    {
        strike = default;
        if (slot < 0 || rate <= 0f || WeatherMath.Hash01(seed, slot, 91) >= Math.Min(1f, rate * StrikeBoost * SlotSeconds / 60f)) return false;
        strike = new LightningEvent
        {
            X = x + WeatherMath.HashRange(seed, slot, 92, 0, -radius * 0.4f, radius * 0.4f),
            Z = z + WeatherMath.HashRange(seed, slot, 93, 0, -radius * 0.4f, radius * 0.4f),
            Y = bottom + (top - bottom) * WeatherMath.HashRange(seed, slot, 94, 0, 0.35f, 0.7f),
            BottomY = WeatherMath.Hash01(seed, slot, 95) < 0.25f ? 40f : bottom,
            Time = slot * SlotSeconds + WeatherMath.HashRange(seed, slot, 96, 0, 0.02f, 1.98f),
            Top = top,
            Base = bottom,
            Seed = seed ^ unchecked((uint)slot * 2654435761u),
        };
        return true;
    }
}

/// <summary>
/// Pure rules for how rough the sea looks: sea wind from weather, wave lengths, steepness and streaks, storm peaks, ship
/// wakes, and spray from low aircraft, missiles and bows.
/// </summary>
internal static class SeaState
{
    internal const int WaveCount = 16;
    internal const int SwellCount = 4;
    private const double Gravity = 9.81;
    private const double LongestWave = 320.0, WaveRatio = 0.76;
    internal const float HeightCap = 14f;
    private const double WindCap = 28.0;
    internal const float SwellHeight = 0.7f;
    internal const float CalmFloor = 3.5f;

    internal static double Wavelength(int i) => LongestWave * Math.Pow(WaveRatio, i);

    internal static float DirectionOffset(int i)
    {
        if (i < SwellCount)
            return (i - 1.5f) * 22f + WeatherMath.HashRange(0x5EA5u, i, 0, 0, -6f, 6f);
        float width = 25f + 40f * (i - SwellCount) / (WaveCount - SwellCount - 1f);
        float sample = (i * 0.61803399f + 0.17f) % 1f;
        return (sample * 2f - 1f) * width;
    }

    internal static float SeaWind(float nativeWind, float cover, float rain)
        => SeaWind(nativeWind, cover, rain, 0f, 0f);

    internal static float SeaWind(float nativeWind, float cover, float rain, float stormCore, float gust)
    {
        float stormForce = 5f * Scalar.Clamp01(cover) + 20f * Scalar.Clamp01(rain)
            + 13f * Scalar.Clamp01(stormCore) + 0.65f * Math.Max(0f, gust);
        float clampedStorm = Math.Min(35f, stormForce);
        return Math.Max(Math.Max(nativeWind, CalmFloor), clampedStorm);
    }

    internal static float SeaWindFromConditions(float nativeWind, float conditions)
        => Math.Max(Math.Max(nativeWind, CalmFloor), 26f * WeatherMath.Smoothstep(0.70f, 1f, conditions));

    internal static float Ease(float current, float target, float dt)
    {
        if (current < 0f) return target;
        float tau = target > current ? 45f : 90f;
        return current + (target - current) * (1f - (float)Math.Exp(-Math.Max(dt, 0f) / tau));
    }

    internal static void Amplitudes(float wind, float[] amplitudes)
    {
        double u = Math.Max(wind, 0.5);
        double grown = u / Math.Pow(1.0 + Math.Pow(u / WindCap, 4), 0.25);
        double peak = 0.877 * Gravity / grown;
        double peakLength = 2.0 * Math.PI * Gravity / (peak * peak);
        float chop = 1f + 1.45f * Storminess(wind);

        double band = (Math.Sqrt(1.0 / WaveRatio) - Math.Sqrt(WaveRatio)) / 2.0;
        for (int i = 0; i < WaveCount; i++)
        {
            double omega = Math.Sqrt(Gravity * 2.0 * Math.PI / Wavelength(i));
            double s = 0.0081 * Gravity * Gravity * Math.Pow(omega, -5) * Math.Exp(-1.25 * Math.Pow(peak / omega, 4));
            amplitudes[i] = (float)(Math.Sqrt(2.0 * s * omega * band) * (Wavelength(i) < 0.7 * peakLength ? chop : 1f));
        }

        double swellEnergy = 0;
        for (int i = 0; i < SwellCount; i++) swellEnergy += Math.Exp(-0.6 * i);
        double swell = SwellHeight / Math.Sqrt(8.0 * swellEnergy);
        for (int i = 0; i < SwellCount; i++)
            amplitudes[i] = Math.Max(amplitudes[i], (float)(swell * Math.Exp(-0.3 * i)));
        float hs = SignificantHeight(amplitudes);
        if (hs > HeightCap)
            for (int i = 0; i < WaveCount; i++) amplitudes[i] *= HeightCap / hs;
    }

    internal static float SignificantHeight(float[] amplitudes)
    {
        double sum = 0;
        for (int i = 0; i < amplitudes.Length; i++) sum += amplitudes[i] * amplitudes[i] / 2.0;
        return (float)(4.0 * Math.Sqrt(sum));
    }

    internal static float Steepness(float wind) => Scalar.Lerp(0.35f, 0.95f, WeatherMath.Smoothstep(6f, 24f, wind));

    internal static float Whitecaps(float wind) => (float)Math.Min(0.48, 4.5e-6 * Math.Pow(Math.Max(wind, 0f), 3.45));

    internal static float WhitecapSigma(float coverage)
    {
        double p = Math.Min(Math.Max(coverage, 1e-6), 0.5);
        double t = Math.Sqrt(-2.0 * Math.Log(p));
        return (float)(t - (2.515517 + 0.802853 * t + 0.010328 * t * t) / (1.0 + 1.432788 * t + 0.189269 * t * t + 0.001308 * t * t * t));
    }

    internal static float Streaks(float wind) => WeatherMath.Smoothstep(11f, 22f, wind);
    internal static float Ripples(float wind) => Scalar.Lerp(0.25f, 1.70f, WeatherMath.Smoothstep(1f, 24f, wind));
    internal static float Roughness(float wind) => Scalar.Lerp(0.03f, 0.12f, WeatherMath.Smoothstep(2f, 24f, wind));
    internal static float Storminess(float wind) => WeatherMath.Smoothstep(9f, 24f, wind);
    internal static float SprayCeiling(float radius) => 18f + 1.6f * Math.Max(radius, 0f);

    internal static float SprayIntensity(float heightAboveSea, float speed, float radius)
    {
        float low = 1f - Scalar.Clamp01(heightAboveSea / SprayCeiling(radius));
        return low * (float)Math.Sqrt(low) * WeatherMath.Smoothstep(20f, 110f, speed);
    }

    internal static float WashIntensity(float heightAboveSea, float radius)
        => 1f - Scalar.Clamp01(heightAboveSea / (1.6f * SprayCeiling(radius)));

    internal static float ShipWakeIntensity(float speed) => 0.8f * WeatherMath.Smoothstep(0.75f, 10f, speed);

    internal static float ShipWakeLength(float speed, float radius)
        => Math.Min(650f, Math.Max(40f, Math.Max(radius, 0f) * 3f + Math.Max(speed, 0f) * 7f));

    internal static float LiquidRain(float rain, float snow) => Scalar.Clamp01(rain) * (1f - Scalar.Clamp01(snow));
    internal static float RainRippleIntensity(float liquidRain, float wind)
        => Scalar.Clamp01(liquidRain) * Scalar.Lerp(1f, 0.35f, WeatherMath.Smoothstep(8f, 22f, wind));
    internal static float Turbidity(float storminess, float rain, float cover)
        => Scalar.Clamp01(0.60f * Scalar.Clamp01(storminess) + 0.25f * Scalar.Clamp01(rain) + 0.25f * Scalar.Clamp01(cover));
    internal static float ScatterStrength(float storminess, float cover, float sunElevation)
        => Scalar.Lerp(1.0f, 0.32f, Scalar.Clamp01(cover) * 0.7f + Scalar.Clamp01(storminess) * 0.3f)
            * WeatherMath.Smoothstep(-0.04f, 0.22f, sunElevation);

    internal static float AmbientSeaWind(float nativeWind, float backgroundCover)
    {
        float w = Scalar.IsFinite(nativeWind) ? nativeWind : 0f;
        float bg = Scalar.IsFinite(backgroundCover) ? Scalar.Clamp01(backgroundCover) : 0f;
        return Math.Max(Math.Max(w, CalmFloor), CalmFloor + 1.5f * bg);
    }

    internal static float StormPeakWind(float ambientWind, float maxNearbyStormStrength, float localTargetWind)
    {
        float amb = Scalar.IsFinite(ambientWind) ? Math.Max(ambientWind, CalmFloor) : CalmFloor;
        float loc = Scalar.IsFinite(localTargetWind) ? Math.Max(localTargetWind, amb) : amb;
        float s = Scalar.IsFinite(maxNearbyStormStrength) ? Scalar.Clamp01(maxNearbyStormStrength) : 0f;
        float coreWind = s > 0.02f ? Scalar.Lerp(amb, 31f, WeatherMath.Smoothstep(0.05f, 0.75f, s)) : amb;
        return Math.Min(35f, Math.Max(loc, coreWind));
    }

    internal static float SpatialStormFactor(float cellShape, float rain01, float coreFoot, float outflowArc)
    {
        float cell = Scalar.IsFinite(cellShape) ? Scalar.Clamp01(cellShape) : 0f;
        float rain = Scalar.IsFinite(rain01) ? Scalar.Clamp01(rain01) : 0f;
        float cf = Scalar.IsFinite(coreFoot) ? Scalar.Clamp01(coreFoot) : 0f;
        float oa = Scalar.IsFinite(outflowArc) ? Scalar.Clamp01(outflowArc) : 0f;
        float rainGate = WeatherMath.Smoothstep(0.04f, 0.35f, rain);
        float rainStorm = rainGate * (0.50f + 0.50f * cell);
        return Scalar.Clamp01(Math.Max(Math.Max(cf, oa), rainStorm));
    }

    // A crest folds over where the waves' pinches add up past 1. Light seas are kept from ever getting there; a storm keeps 3.6 sigma
    // clear of it instead: sixteen crests never meet, and guarding against that rounded every big sea into a dune.
    internal static float NormalizedSteepness(float wind, float[] amplitudes)
    {
        float steep = Steepness(wind);
        float leanSum = 0f, spread = 0f;
        int n = Math.Min(WaveCount, amplitudes.Length);
        for (int i = 0; i < n; i++)
        {
            float lean = (float)(2.0 * Math.PI / Wavelength(i)) * amplitudes[i];
            leanSum += lean;
            spread += 0.5f * lean * lean;
        }
        if (!(leanSum > 0f)) return steep;
        return Math.Min(steep, Math.Max(0.98f / leanSum, 0.28f / (float)Math.Sqrt(spread)));
    }

    // A gale has crossed far more water than a breeze: its seas are longer, not only higher.
    internal static float Fetch(float wind) => Scalar.Lerp(OceanSpectrum.DefaultFetchMetres, 300000f, Storminess(wind));

    // Where waves this high begin to break and lose height, as the depth picture holds it (exp(-depth / 12 m)): in water 1.6 times as deep
    // as they are high, a light sea from 7.2 m.
    internal static float ShoalStart(float significantHeight) => Math.Min(0.55f, (float)Math.Exp(-1.6 * significantHeight / 12.0));

    // How much of the sea stands (dx, dz) from a ship: none along the hull, all of it `outer` metres from the keel line. Ocean.shader's Calm().
    internal static float HullCalm(double dx, double dz, float headingX, float headingZ, float keel, float inner, float outer)
    {
        double along = Math.Min(Math.Max(dx * headingX + dz * headingZ, -keel), keel);
        double x = dx - headingX * along, z = dz - headingZ * along;
        return Scalar.SmoothStep(inner, outer, (float)Math.Sqrt(x * x + z * z));
    }

    internal const int DiscSpokes = 384;
    internal const float DiscWaves = 4500f, DiscHorizon = 181000f;

    // The sheet the sea is drawn on: rings round the camera, as far apart as Ocean.shader's vert() counts on, out past the last wave and then on
    // to the horizon. The game's own plane has vertices only 1 km out and stretched a storm's waves past that into straight ridges 5 km long.
    // Far triangles come first: the sea writes no depth, so a near crest has to be drawn over what it hides.
    internal static void Disc(out float[] xz, out int[] triangles)
    {
        var rings = new List<float> { 0f };
        for (float r = 0f; r < DiscHorizon; rings.Add(r)) r += r < DiscWaves ? 4f + 0.016f * r : 0.3f * r;
        xz = new float[rings.Count * DiscSpokes * 2];
        for (int i = 0; i < xz.Length / 2; i++)
        {
            double angle = 2.0 * Math.PI * (i % DiscSpokes) / DiscSpokes;
            xz[2 * i] = (float)(Math.Sin(angle) * rings[i / DiscSpokes]);
            xz[2 * i + 1] = (float)(Math.Cos(angle) * rings[i / DiscSpokes]);
        }
        triangles = new int[(rings.Count - 1) * DiscSpokes * 6];
        int next = 0;
        for (int ring = rings.Count - 2; ring >= 0; ring--)
            for (int spoke = 0; spoke < DiscSpokes; spoke++)
            {
                int a = ring * DiscSpokes + spoke, b = ring * DiscSpokes + (spoke + 1) % DiscSpokes;
                triangles[next++] = a; triangles[next++] = a + DiscSpokes; triangles[next++] = b;
                triangles[next++] = b; triangles[next++] = a + DiscSpokes; triangles[next++] = b + DiscSpokes;
            }
    }

    internal static float ShipBowSprayIntensity(float speed, float waveHeight, float stormIntensity)
    {
        if (!Scalar.IsFinite(speed) || !Scalar.IsFinite(waveHeight) || !Scalar.IsFinite(stormIntensity)) return 0f;
        float spd = WeatherMath.Smoothstep(2.5f, 11f, speed);
        float sea = Math.Max(WeatherMath.Smoothstep(1.4f, 4.5f, waveHeight), WeatherMath.Smoothstep(0.2f, 1f, stormIntensity));
        return Scalar.Clamp01(spd * sea);
    }

    internal static float MissileSprayIntensity(float heightAboveSea, float speed)
    {
        if (!Scalar.IsFinite(heightAboveSea) || !Scalar.IsFinite(speed) || heightAboveSea < 0.2f || heightAboveSea > 28f) return 0f;
        float low = 1f - Scalar.Clamp01((heightAboveSea - 0.5f) / 27.5f);
        return Scalar.Clamp01(low * (float)Math.Sqrt(low) * WeatherMath.Smoothstep(60f, 180f, speed));
    }
}
