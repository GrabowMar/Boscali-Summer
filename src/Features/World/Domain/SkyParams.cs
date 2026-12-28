using System;
using System.Runtime.CompilerServices;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.World.Domain;

internal struct SkyLayer
{
    public const float PresentCover = 0.02f;

    public float Base, Thick, Cover;
    public float PeriodRung;
    public float Softness, Detail, Strength;
    public float Cells, Ripples, Streaks, Veil;
    public float Curl, Aspect, RippleWavelength;

    public float Top => Base + Thick;
    public bool Present => Cover >= PresentCover;

    public static SkyLayer MidLayer(float cover, float sheet)
    {
        float s = Scalar.Clamp01(sheet);
        float veil = WeatherMath.Smoothstep(0.4f, 1f, s), ripple = 0.7f * (1f - s);
        return new SkyLayer
        {
            Base = Scalar.Lerp(4200f, 3300f, s), Thick = Scalar.Lerp(400f, 1700f, s), Cover = cover,
            PeriodRung = 7f, Softness = 0.5f, Detail = 0.7f, Strength = 0.42f,
            Cells = 0f, Ripples = (1f - veil) * ripple, Streaks = (1f - veil) * (1f - ripple), Veil = veil,
            Curl = 0f, Aspect = 1.4f, RippleWavelength = 0.85f * Ladder.PeriodMetres(7f),
        };
    }

    public static SkyLayer HighLayer(float cover, float veil)
    {
        float v = Scalar.Clamp01(veil);
        float flat = WeatherMath.Smoothstep(0.6f, 1f, v), ripple = 4f * v * (1f - v);
        return new SkyLayer
        {
            Base = 8600f, Thick = Scalar.Lerp(500f, 900f, v), Cover = cover,
            PeriodRung = 9f, Softness = 0.5f, Detail = 0.7f, Strength = 0.12f,
            Cells = 0f, Ripples = (1f - flat) * ripple, Streaks = (1f - flat) * (1f - ripple), Veil = flat,
            Curl = 0f, Aspect = Scalar.Lerp(7f, 1f, v), RippleWavelength = 0.85f * Ladder.PeriodMetres(9f),
        };
    }
}

/// <summary>
/// Every number that describes one sky, from cloud base, cover and layers to rain, wind factor, haze and pressure, and the
/// blend from one sky into the next.
/// </summary>
internal struct SkyParams
{
    public float LobeRung, PuffDepth, BaseSharp, BaseWobble, Dome, Billow, Anvil, DeckDepth, DeckSmooth, Streets;
    public float HorizonCover, HorizonDepth;
    public SkyLayer Mid, High;
    public float CloudBase, SheetCover, CumulusCover, CapacityCover;
    public float CumulusLevel;
    public float Convective, Severity, BaseVariation, StratRain, RainBase;
    public float WindFactor, Turbulence, Haze, Qnh, Temperature, OpacityMid, OpacityHigh;

    public static void LerpEnds(in SkyParams a, in SkyParams b, out SkyParams x, out SkyParams y)
    {
        x = a; y = b;
        Inherit(ref x.Mid, in b.Mid); Inherit(ref y.Mid, in a.Mid);
        Inherit(ref x.High, in b.High); Inherit(ref y.High, in a.High);
    }

    public static SkyParams LerpBetween(in SkyParams x, in SkyParams y, float t) => Blend(x, y, t);

    public static SkyParams Blend(in SkyParams a, in SkyParams b, float t)
    {
        var r = new SkyParams();
        r.LobeRung = SkyColumns.L(a.LobeRung, b.LobeRung, t);
        r.PuffDepth = SkyColumns.L(a.PuffDepth, b.PuffDepth, t);
        r.BaseSharp = SkyColumns.L(a.BaseSharp, b.BaseSharp, t);
        r.BaseWobble = SkyColumns.L(a.BaseWobble, b.BaseWobble, t);
        r.Dome = SkyColumns.L(a.Dome, b.Dome, t);
        r.Billow = SkyColumns.L(a.Billow, b.Billow, t);
        r.Anvil = SkyColumns.L(a.Anvil, b.Anvil, t);
        r.DeckDepth = SkyColumns.L(a.DeckDepth, b.DeckDepth, t);
        r.DeckSmooth = SkyColumns.L(a.DeckSmooth, b.DeckSmooth, t);
        r.Streets = SkyColumns.L(a.Streets, b.Streets, t);
        r.HorizonCover = SkyColumns.L(a.HorizonCover, b.HorizonCover, t);
        r.HorizonDepth = SkyColumns.L(a.HorizonDepth, b.HorizonDepth, t);
        r.Mid.Base = SkyColumns.L(a.Mid.Base, b.Mid.Base, t);
        r.Mid.Thick = SkyColumns.L(a.Mid.Thick, b.Mid.Thick, t);
        r.Mid.Cover = SkyColumns.L(a.Mid.Cover, b.Mid.Cover, t);
        r.Mid.PeriodRung = SkyColumns.L(a.Mid.PeriodRung, b.Mid.PeriodRung, t);
        r.Mid.Softness = SkyColumns.L(a.Mid.Softness, b.Mid.Softness, t);
        r.Mid.Detail = SkyColumns.L(a.Mid.Detail, b.Mid.Detail, t);
        r.Mid.Strength = SkyColumns.L(a.Mid.Strength, b.Mid.Strength, t);
        r.Mid.Cells = SkyColumns.L(a.Mid.Cells, b.Mid.Cells, t);
        r.Mid.Ripples = SkyColumns.L(a.Mid.Ripples, b.Mid.Ripples, t);
        r.Mid.Streaks = SkyColumns.L(a.Mid.Streaks, b.Mid.Streaks, t);
        r.Mid.Veil = SkyColumns.L(a.Mid.Veil, b.Mid.Veil, t);
        r.Mid.Curl = SkyColumns.L(a.Mid.Curl, b.Mid.Curl, t);
        r.Mid.Aspect = SkyColumns.L(a.Mid.Aspect, b.Mid.Aspect, t);
        r.Mid.RippleWavelength = SkyColumns.L(a.Mid.RippleWavelength, b.Mid.RippleWavelength, t);
        r.High.Base = SkyColumns.L(a.High.Base, b.High.Base, t);
        r.High.Thick = SkyColumns.L(a.High.Thick, b.High.Thick, t);
        r.High.Cover = SkyColumns.L(a.High.Cover, b.High.Cover, t);
        r.High.PeriodRung = SkyColumns.L(a.High.PeriodRung, b.High.PeriodRung, t);
        r.High.Softness = SkyColumns.L(a.High.Softness, b.High.Softness, t);
        r.High.Detail = SkyColumns.L(a.High.Detail, b.High.Detail, t);
        r.High.Strength = SkyColumns.L(a.High.Strength, b.High.Strength, t);
        r.High.Cells = SkyColumns.L(a.High.Cells, b.High.Cells, t);
        r.High.Ripples = SkyColumns.L(a.High.Ripples, b.High.Ripples, t);
        r.High.Streaks = SkyColumns.L(a.High.Streaks, b.High.Streaks, t);
        r.High.Veil = SkyColumns.L(a.High.Veil, b.High.Veil, t);
        r.High.Curl = SkyColumns.L(a.High.Curl, b.High.Curl, t);
        r.High.Aspect = SkyColumns.L(a.High.Aspect, b.High.Aspect, t);
        r.High.RippleWavelength = SkyColumns.L(a.High.RippleWavelength, b.High.RippleWavelength, t);
        r.CloudBase = SkyColumns.L(a.CloudBase, b.CloudBase, t);
        r.SheetCover = SkyColumns.L(a.SheetCover, b.SheetCover, t);
        r.CumulusCover = SkyColumns.L(a.CumulusCover, b.CumulusCover, t);
        r.CapacityCover = SkyColumns.L(a.CapacityCover, b.CapacityCover, t);
        r.CumulusLevel = SkyColumns.L(a.CumulusLevel, b.CumulusLevel, t);
        r.Convective = SkyColumns.L(a.Convective, b.Convective, t);
        r.Severity = SkyColumns.L(a.Severity, b.Severity, t);
        r.BaseVariation = SkyColumns.L(a.BaseVariation, b.BaseVariation, t);
        r.StratRain = SkyColumns.L(a.StratRain, b.StratRain, t);
        r.RainBase = SkyColumns.L(a.RainBase, b.RainBase, t);
        r.WindFactor = SkyColumns.L(a.WindFactor, b.WindFactor, t);
        r.Turbulence = SkyColumns.L(a.Turbulence, b.Turbulence, t);
        r.Haze = SkyColumns.L(a.Haze, b.Haze, t);
        r.Qnh = SkyColumns.L(a.Qnh, b.Qnh, t);
        r.Temperature = SkyColumns.L(a.Temperature, b.Temperature, t);
        r.OpacityMid = SkyColumns.L(a.OpacityMid, b.OpacityMid, t);
        r.OpacityHigh = SkyColumns.L(a.OpacityHigh, b.OpacityHigh, t);
        return r;
    }

    private static void Inherit(ref SkyLayer layer, in SkyLayer donor)
    {
        if (!donor.Present) return;
        if (!layer.Present)
        {
            layer.Base = donor.Base;
            layer.Thick = donor.Thick;
            layer.PeriodRung = donor.PeriodRung;
            layer.Aspect = donor.Aspect;
            layer.RippleWavelength = donor.RippleWavelength;
            return;
        }
        if (layer.Streaks <= 0f && donor.Streaks > 0f) layer.Aspect = donor.Aspect;
        if (layer.Ripples <= 0f && donor.Ripples > 0f) layer.RippleWavelength = donor.RippleWavelength;
    }
}

/// <summary>
/// Fixes which column of the baked weather table holds which sky value, reads and writes those rows, and maps columns to
/// the texture channels the cloud shader reads.
/// </summary>
internal static class SkyColumns
{
    public const int Count = 57;
    public const int PuffDepthAt = 1, StreetsAt = 9, MidBaseAt = 12, HighBaseAt = 26, CloudBaseAt = 40,
        CumulusLevelAt = 44, ConvectiveAt = 45, SeverityAt = 46;

    public static readonly sbyte[] GpuRow =
    {
        0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2,
        3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5,
        6, 6, 7, 7, 7, 7, 8, 8, 8, 8, 9, 9,
        9, 9, 10, 10, -1, -1, -1, -1, -1, -1, -1, -1,
        -1, -1, -1, -1, -1, -1, -1, -1, -1,
    };

    public static readonly sbyte[] GpuChannel =
    {
        0, 1, 2, 3, 0, 1, 2, 3, 0, 1, 2, 3,
        0, 1, 2, 3, 0, 1, 2, 3, 0, 1, 2, 3,
        0, 1, 0, 1, 2, 3, 0, 1, 2, 3, 0, 1,
        2, 3, 0, 1, -1, -1, -1, -1, -1, -1, -1, -1,
        -1, -1, -1, -1, -1, -1, -1, -1, -1,
    };

    public static void Write(in SkyParams s, float[] to, int at)
    {
        to[at + 0] = s.LobeRung; to[at + 1] = s.PuffDepth; to[at + 2] = s.BaseSharp; to[at + 3] = s.BaseWobble;
        to[at + 4] = s.Dome; to[at + 5] = s.Billow; to[at + 6] = s.Anvil; to[at + 7] = s.DeckDepth;
        to[at + 8] = s.DeckSmooth; to[at + 9] = s.Streets; to[at + 10] = s.HorizonCover; to[at + 11] = s.HorizonDepth;
        to[at + 12] = s.Mid.Base; to[at + 13] = s.Mid.Thick; to[at + 14] = s.Mid.Cover; to[at + 15] = s.Mid.PeriodRung;
        to[at + 16] = s.Mid.Softness; to[at + 17] = s.Mid.Detail; to[at + 18] = s.Mid.Strength; to[at + 19] = s.Mid.Cells;
        to[at + 20] = s.Mid.Ripples; to[at + 21] = s.Mid.Streaks; to[at + 22] = s.Mid.Veil; to[at + 23] = s.Mid.Curl;
        to[at + 24] = s.Mid.Aspect; to[at + 25] = s.Mid.RippleWavelength;
        to[at + 26] = s.High.Base; to[at + 27] = s.High.Thick; to[at + 28] = s.High.Cover; to[at + 29] = s.High.PeriodRung;
        to[at + 30] = s.High.Softness; to[at + 31] = s.High.Detail; to[at + 32] = s.High.Strength; to[at + 33] = s.High.Cells;
        to[at + 34] = s.High.Ripples; to[at + 35] = s.High.Streaks; to[at + 36] = s.High.Veil; to[at + 37] = s.High.Curl;
        to[at + 38] = s.High.Aspect; to[at + 39] = s.High.RippleWavelength;
        to[at + 40] = s.CloudBase; to[at + 41] = s.SheetCover; to[at + 42] = s.CumulusCover; to[at + 43] = s.CapacityCover;
        to[at + 44] = s.CumulusLevel; to[at + 45] = s.Convective; to[at + 46] = s.Severity; to[at + 47] = s.BaseVariation;
        to[at + 48] = s.StratRain; to[at + 49] = s.RainBase; to[at + 50] = s.WindFactor; to[at + 51] = s.Turbulence;
        to[at + 52] = s.Haze; to[at + 53] = s.Qnh; to[at + 54] = s.Temperature; to[at + 55] = s.OpacityMid;
        to[at + 56] = s.OpacityHigh;
    }

    public static SkyParams Read(float[] from, int at)
    {
        var s = new SkyParams
        {
            LobeRung = from[at + 0], PuffDepth = from[at + 1], BaseSharp = from[at + 2], BaseWobble = from[at + 3],
            Dome = from[at + 4], Billow = from[at + 5], Anvil = from[at + 6], DeckDepth = from[at + 7],
            DeckSmooth = from[at + 8], Streets = from[at + 9], HorizonCover = from[at + 10], HorizonDepth = from[at + 11],
            CloudBase = from[at + 40], SheetCover = from[at + 41], CumulusCover = from[at + 42], CapacityCover = from[at + 43],
            CumulusLevel = from[at + 44], Convective = from[at + 45], Severity = from[at + 46], BaseVariation = from[at + 47],
            StratRain = from[at + 48], RainBase = from[at + 49], WindFactor = from[at + 50], Turbulence = from[at + 51],
            Haze = from[at + 52], Qnh = from[at + 53], Temperature = from[at + 54], OpacityMid = from[at + 55], OpacityHigh = from[at + 56],
        };
        s.Mid.Base = from[at + 12]; s.Mid.Thick = from[at + 13]; s.Mid.Cover = from[at + 14]; s.Mid.PeriodRung = from[at + 15];
        s.Mid.Softness = from[at + 16]; s.Mid.Detail = from[at + 17]; s.Mid.Strength = from[at + 18]; s.Mid.Cells = from[at + 19];
        s.Mid.Ripples = from[at + 20]; s.Mid.Streaks = from[at + 21]; s.Mid.Veil = from[at + 22]; s.Mid.Curl = from[at + 23];
        s.Mid.Aspect = from[at + 24]; s.Mid.RippleWavelength = from[at + 25];
        s.High.Base = from[at + 26]; s.High.Thick = from[at + 27]; s.High.Cover = from[at + 28]; s.High.PeriodRung = from[at + 29];
        s.High.Softness = from[at + 30]; s.High.Detail = from[at + 31]; s.High.Strength = from[at + 32]; s.High.Cells = from[at + 33];
        s.High.Ripples = from[at + 34]; s.High.Streaks = from[at + 35]; s.High.Veil = from[at + 36]; s.High.Curl = from[at + 37];
        s.High.Aspect = from[at + 38]; s.High.RippleWavelength = from[at + 39];
        return s;
    }

    public static SkyParams ReadBlend(float[] d, int at1, int at2, float t)
    {
        var s = new SkyParams
        {
            LobeRung = L(d[at1 + 0], d[at2 + 0], t), PuffDepth = L(d[at1 + 1], d[at2 + 1], t), BaseSharp = L(d[at1 + 2], d[at2 + 2], t),
            BaseWobble = L(d[at1 + 3], d[at2 + 3], t), Dome = L(d[at1 + 4], d[at2 + 4], t), Billow = L(d[at1 + 5], d[at2 + 5], t),
            Anvil = L(d[at1 + 6], d[at2 + 6], t), DeckDepth = L(d[at1 + 7], d[at2 + 7], t), DeckSmooth = L(d[at1 + 8], d[at2 + 8], t),
            Streets = L(d[at1 + 9], d[at2 + 9], t), HorizonCover = L(d[at1 + 10], d[at2 + 10], t), HorizonDepth = L(d[at1 + 11], d[at2 + 11], t),
            CloudBase = L(d[at1 + 40], d[at2 + 40], t), SheetCover = L(d[at1 + 41], d[at2 + 41], t), CumulusCover = L(d[at1 + 42], d[at2 + 42], t),
            CapacityCover = L(d[at1 + 43], d[at2 + 43], t), CumulusLevel = L(d[at1 + 44], d[at2 + 44], t), Convective = L(d[at1 + 45], d[at2 + 45], t),
            Severity = L(d[at1 + 46], d[at2 + 46], t), BaseVariation = L(d[at1 + 47], d[at2 + 47], t), StratRain = L(d[at1 + 48], d[at2 + 48], t),
            RainBase = L(d[at1 + 49], d[at2 + 49], t), WindFactor = L(d[at1 + 50], d[at2 + 50], t), Turbulence = L(d[at1 + 51], d[at2 + 51], t),
            Haze = L(d[at1 + 52], d[at2 + 52], t), Qnh = L(d[at1 + 53], d[at2 + 53], t), Temperature = L(d[at1 + 54], d[at2 + 54], t),
            OpacityMid = L(d[at1 + 55], d[at2 + 55], t), OpacityHigh = L(d[at1 + 56], d[at2 + 56], t),
        };
        s.Mid.Base = L(d[at1 + 12], d[at2 + 12], t); s.Mid.Thick = L(d[at1 + 13], d[at2 + 13], t); s.Mid.Cover = L(d[at1 + 14], d[at2 + 14], t);
        s.Mid.PeriodRung = L(d[at1 + 15], d[at2 + 15], t); s.Mid.Softness = L(d[at1 + 16], d[at2 + 16], t); s.Mid.Detail = L(d[at1 + 17], d[at2 + 17], t);
        s.Mid.Strength = L(d[at1 + 18], d[at2 + 18], t); s.Mid.Cells = L(d[at1 + 19], d[at2 + 19], t); s.Mid.Ripples = L(d[at1 + 20], d[at2 + 20], t);
        s.Mid.Streaks = L(d[at1 + 21], d[at2 + 21], t); s.Mid.Veil = L(d[at1 + 22], d[at2 + 22], t); s.Mid.Curl = L(d[at1 + 23], d[at2 + 23], t);
        s.Mid.Aspect = L(d[at1 + 24], d[at2 + 24], t); s.Mid.RippleWavelength = L(d[at1 + 25], d[at2 + 25], t);
        s.High.Base = L(d[at1 + 26], d[at2 + 26], t); s.High.Thick = L(d[at1 + 27], d[at2 + 27], t); s.High.Cover = L(d[at1 + 28], d[at2 + 28], t);
        s.High.PeriodRung = L(d[at1 + 29], d[at2 + 29], t); s.High.Softness = L(d[at1 + 30], d[at2 + 30], t); s.High.Detail = L(d[at1 + 31], d[at2 + 31], t);
        s.High.Strength = L(d[at1 + 32], d[at2 + 32], t); s.High.Cells = L(d[at1 + 33], d[at2 + 33], t); s.High.Ripples = L(d[at1 + 34], d[at2 + 34], t);
        s.High.Streaks = L(d[at1 + 35], d[at2 + 35], t); s.High.Veil = L(d[at1 + 36], d[at2 + 36], t); s.High.Curl = L(d[at1 + 37], d[at2 + 37], t);
        s.High.Aspect = L(d[at1 + 38], d[at2 + 38], t); s.High.RippleWavelength = L(d[at1 + 39], d[at2 + 39], t);
        return s;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static float L(float a, float b, float t) => a + (b - a) * t;
}

internal static class SkyDerived
{
    public const float HorizonStack = 5.3f;

    public static void Apply(ref SkyParams sky)
    {
        sky.Mid.Strength = 0.6f * sky.OpacityMid;
        sky.High.Strength = 0.8f * sky.OpacityHigh;
        sky.HorizonDepth = Math.Max(300f, Math.Max(sky.DeckDepth, 0.5f * sky.PuffDepth));
        sky.HorizonCover = Math.Max(0.9f * sky.SheetCover,
            Math.Min(1f, HorizonStack * sky.CumulusCover + 0.2f * sky.Convective));
        sky.CumulusLevel = CumulusLevels.For(sky.CumulusCover, sky.CapacityCover);
    }
}

internal static class CumulusLevels
{
    public static float MeanStrength(float level)
    {
        if (level <= 0f) return 0f;
        if (level <= 0.35f)
        {
            float y = level / 0.35f;
            return 0.5f * (y * y * y - y * y * y * y / 2f);
        }
        if (level <= 0.70f) return (level - 0.35f) / 0.7f + 0.25f;
        float z = Math.Min(1f, (level - 0.70f) / 0.35f);
        return (level - 0.35f) / 0.7f + 0.5f * (0.5f - z * z * z + z * z * z * z / 2f);
    }

    public static float Inverse(float mu)
    {
        if (mu <= 0f) return 0f;
        if (mu >= MeanStrength(1f)) return 1f;
        float lo = 0f, hi = 1f;
        for (int i = 0; i < 40; i++)
        {
            float mid = 0.5f * (lo + hi);
            if (MeanStrength(mid) < mu) { if (mid == lo) break; lo = mid; }
            else { if (mid == hi) break; hi = mid; }
        }
        return 0.5f * (lo + hi);
    }

    public static float Mu(float cumulusCover, float capacity)
    {
        if (cumulusCover <= 0f || capacity <= 0f) return 0f;
        double mu = Math.Log(1.0 - Math.Min(cumulusCover, 0.95f)) / Math.Log(1.0 - Math.Min(capacity, 0.95f));
        return Scalar.Clamp01((float)mu);
    }

    public static float For(float cumulusCover, float capacity) => Inverse(Mu(cumulusCover, capacity));
}

internal static class SkyMath
{
    public static float Gate(float cover) => WeatherMath.Smoothstep(0.3f, 0.6f, cover);
    public static float LowCover(in SkyParams s) => 1f - (1f - s.SheetCover) * (1f - s.CumulusCover);
    public static float RainCover(in SkyParams s) => Math.Max(LowCover(s), s.Mid.Cover * s.OpacityMid);

    public static float SkyCover(float low, float mid, float opacityMid, float high, float opacityHigh) =>
        1f - (1f - low) * (1f - mid * opacityMid) * (1f - high * opacityHigh);

    private static readonly float[] CoverKnots = { 0f, 0.125f, 0.28f, 0.45f, 0.75f, 1f };
    private static readonly float[] ConditionKnots = { 0.02f, 0.12f, 0.28f, 0.45f, 0.60f, 0.733f };

    public static float G(float cover)
    {
        cover = Scalar.Clamp01(cover);
        for (int i = 1; i < CoverKnots.Length; i++)
            if (cover <= CoverKnots[i])
                return Scalar.Lerp(ConditionKnots[i - 1], ConditionKnots[i],
                    (cover - CoverKnots[i - 1]) / (CoverKnots[i] - CoverKnots[i - 1]));
        return ConditionKnots[ConditionKnots.Length - 1];
    }

    public static float ClassConditions(in SkyParams s)
    {
        float m = SkyCover(LowCover(s), s.Mid.Cover, s.OpacityMid, s.High.Cover, s.OpacityHigh);
        return ClassConditions(m, s.StratRain * Gate(RainCover(s)), s.Convective, s.Severity);
    }

    public static float ClassConditions(float skyCover, float gatedRain, float convective, float severity)
    {
        float conditions = G(skyCover) + 0.12f * (1f - (float)Math.Exp(-gatedRain / 1.5f)) +
            Scalar.Clamp01(convective) * (0.30f + 0.25f * Scalar.Clamp01(severity));
        return Math.Min(1f, conditions);
    }

    public static WeatherRegimeType ClassOf(in SkyParams s) => RegimeSnapshot.FromConditions(ClassConditions(s)).Type;
}

internal enum LowGenus : byte
{
    Humilis, Mediocris, Congestus, Cumulonimbus, Stratocumulus, ScLid, Stratus, Fractus, Nimbostratus,
}

internal enum LayerKind : byte
{
    AcFloccus, AcUndulatus, AcStratiformis, AsTranslucidus, AsOpacus,
    CirrusFibratus, CirrusUncinus, CirrusSpissatus, Cirrocumulus, CirrostratusNebulosus, CirrostratusFibratus,
}

internal readonly struct GenusRow
{
    public GenusRow(LowGenus genus, float lobeRung, float puffDepth, float baseSharp, float baseWobble, float dome,
        float billow, float anvil, float deckDepth, float deckSmooth, float bandMin, float bandMax, float baseVariation,
        int candidates = 0, float capacity = 0f, float radiusMin = 0f, float radiusMax = 0f, float aspectMax = 1f)
    {
        Genus = genus; LobeRung = lobeRung; PuffDepth = puffDepth; BaseSharp = baseSharp; BaseWobble = baseWobble;
        Dome = dome; Billow = billow; Anvil = anvil; DeckDepth = deckDepth; DeckSmooth = deckSmooth;
        BandMin = bandMin; BandMax = bandMax; BaseVariation = baseVariation;
        Candidates = candidates; Capacity = capacity; RadiusMin = radiusMin; RadiusMax = radiusMax; AspectMax = aspectMax;
    }

    public readonly LowGenus Genus;
    public readonly float LobeRung, PuffDepth, BaseSharp, BaseWobble, Dome, Billow, Anvil, DeckDepth, DeckSmooth;
    public readonly float BandMin, BandMax, BaseVariation;
    public readonly int Candidates;
    public readonly float Capacity, RadiusMin, RadiusMax, AspectMax;

    public bool Convective => Genus <= LowGenus.Cumulonimbus;
}

internal readonly struct LayerArchetype
{
    public LayerArchetype(LayerKind kind, bool high, float baseM, float thick, float periodRung, float softness, float detail,
        float cells, float ripples, float streaks, float veil, float opacity, float aspect, float curl = 0f, float rippleWavelength = 0f)
    {
        Kind = kind; High = high; Base = baseM; Thick = thick; PeriodRung = periodRung; Softness = softness; Detail = detail;
        Cells = cells; Ripples = ripples; Streaks = streaks; Veil = veil; Opacity = opacity; Aspect = aspect; Curl = curl;
        RippleWavelength = rippleWavelength;
    }

    public readonly LayerKind Kind;
    public readonly bool High;
    public readonly float Base, Thick, PeriodRung, Softness, Detail, Cells, Ripples, Streaks, Veil, Opacity, Aspect, Curl, RippleWavelength;

    public float BandMin => High ? 6500f : Kind <= LayerKind.AcStratiformis ? 3000f : 2500f;
    public float BandMax => High ? 11000f : Kind <= LayerKind.AcStratiformis ? 6000f : 5500f;

    public SkyLayer ToLayer(float cover, float baseOverride = 0f)
    {
        float ripplePeriod = RippleWavelength > 0f ? RippleWavelength : 0.85f * Ladder.PeriodMetres(PeriodRung);
        return new SkyLayer
        {
            Base = baseOverride > 0f ? baseOverride : Base, Thick = Thick, Cover = cover, PeriodRung = PeriodRung,
            Softness = Softness, Detail = Detail, Strength = 0f, Cells = Cells, Ripples = Ripples, Streaks = Streaks,
            Veil = Veil, Curl = Curl, Aspect = Aspect, RippleWavelength = ripplePeriod,
        };
    }
}

internal static class SkyArchetypes
{
    private static readonly GenusRow[] Genera =
    {
        new GenusRow(LowGenus.Humilis,        1,  550f,  40f, 24f, 0.96f, 0.70f, 0.00f,    0f, 0.00f,  450f, 3200f, 250f, 13, 0.36f, 2.0f, 4.0f, 1.30f),
        new GenusRow(LowGenus.Mediocris,      2, 1500f,  50f, 38f, 1.06f, 0.78f, 0.00f,    0f, 0.00f,  450f, 3200f, 300f,  9, 0.50f, 3.0f, 6.0f, 1.30f),
        new GenusRow(LowGenus.Congestus,      4, 4600f,  60f, 54f, 1.30f, 0.84f, 0.00f,    0f, 0.00f,  450f, 2900f, 300f, 12, 0.64f, 3.5f, 6.0f, 1.45f),
        new GenusRow(LowGenus.Cumulonimbus,   3, 2200f,  65f, 62f, 1.40f, 0.78f, 0.90f,    0f, 0.00f,  400f, 2600f, 350f, 20, 0.65f, 3.0f, 5.3f, 1.00f),
        new GenusRow(LowGenus.Stratocumulus,  4,  850f, 110f, 55f, 0.62f, 0.55f, 0.00f,  900f, 0.30f,  400f, 2600f, 300f),
        new GenusRow(LowGenus.ScLid,          3,  600f, 140f, 40f, 0.42f, 0.42f, 0.00f,  650f, 0.45f,  350f, 2400f, 250f),
        new GenusRow(LowGenus.Stratus,        4,  500f, 170f, 22f, 0.10f, 0.10f, 0.00f,  500f, 0.95f,  250f, 1000f, 150f),
        new GenusRow(LowGenus.Fractus,        1,  300f, 120f, 48f, 0.30f, 0.58f, 0.00f,  300f, 0.60f,  200f,  800f, 400f),
        new GenusRow(LowGenus.Nimbostratus,   4, 2400f, 210f, 80f, 0.20f, 0.20f, 0.15f, 2900f, 0.90f,  300f, 1800f, 300f),
    };

    private static readonly LayerArchetype[] Layers =
    {
        new LayerArchetype(LayerKind.AcFloccus,              false, 4200f,  500f, 4f, 0.30f, 0.70f, 1.0f, 0.0f, 0.0f, 0.0f, 0.60f, 1.0f),
        new LayerArchetype(LayerKind.AcUndulatus,            false, 4500f,  400f, 5f, 0.25f, 0.50f, 0.2f, 0.8f, 0.0f, 0.0f, 0.50f, 1.0f, 0f, 900f),
        new LayerArchetype(LayerKind.AcStratiformis,         false, 3800f,  600f, 4f, 0.35f, 0.60f, 0.7f, 0.0f, 0.0f, 0.3f, 0.70f, 1.0f),
        new LayerArchetype(LayerKind.AsTranslucidus,         false, 3800f, 1200f, 9f, 0.80f, 0.20f, 0.0f, 0.0f, 0.2f, 0.8f, 0.70f, 1.4f),
        new LayerArchetype(LayerKind.AsOpacus,               false, 3300f, 1800f, 10f, 0.90f, 0.10f, 0.0f, 0.0f, 0.0f, 1.0f, 1.00f, 1.0f),
        new LayerArchetype(LayerKind.CirrusFibratus,         true,  8800f,  500f, 10f, 0.40f, 0.30f, 0.0f, 0.0f, 1.0f, 0.0f, 0.15f, 5.0f),
        new LayerArchetype(LayerKind.CirrusUncinus,          true,  8700f,  500f, 10f, 0.40f, 0.30f, 0.0f, 0.0f, 1.0f, 0.0f, 0.15f, 4.0f, 1f),
        new LayerArchetype(LayerKind.CirrusSpissatus,        true,  8600f,  700f, 9f, 0.50f, 0.40f, 0.4f, 0.0f, 0.6f, 0.0f, 0.20f, 3.0f),
        new LayerArchetype(LayerKind.Cirrocumulus,           true,  7500f,  400f, 2f, 0.20f, 0.80f, 1.00f, 0.00f, 0.0f, 0.0f, 0.15f, 1.0f),
        new LayerArchetype(LayerKind.CirrostratusNebulosus,  true,  8500f,  900f, 10f, 1.00f, 0.05f, 0.0f, 0.0f, 0.0f, 1.0f, 0.25f, 1.0f),
        new LayerArchetype(LayerKind.CirrostratusFibratus,   true,  8700f,  800f, 10f, 0.60f, 0.25f, 0.0f, 0.0f, 0.5f, 0.5f, 0.30f, 3.0f),
    };

    public const float StreetCapacityHumilis = 0.78f;

    public static GenusRow Genus(LowGenus genus) => Genera[(int)genus];
    public static ref readonly GenusRow GenusRef(LowGenus genus) => ref Genera[(int)genus];
    public static LayerArchetype Layer(LayerKind kind) => Layers[(int)kind];

    public static void ApplyGenus(ref SkyParams sky, in GenusRow g, float baseM)
    {
        sky.CloudBase = baseM;
        sky.LobeRung = g.LobeRung; sky.PuffDepth = g.PuffDepth; sky.BaseSharp = g.BaseSharp; sky.BaseWobble = g.BaseWobble;
        sky.Dome = g.Dome; sky.Billow = g.Billow; sky.Anvil = g.Anvil; sky.DeckDepth = g.DeckDepth; sky.DeckSmooth = g.DeckSmooth;
        sky.BaseVariation = g.BaseVariation; sky.CapacityCover = g.Capacity;
    }

    public static float DeckTop(in SkyParams sky) =>
        sky.CloudBase + Math.Max(sky.PuffDepth, sky.DeckDepth) + sky.BaseWobble * 0.5f;
}

internal enum WeatherRegimeType
{
    Clear = 0, Fair = 1, Scattered = 2, Broken = 3, Overcast = 4, RainSquall = 5, Storm = 6
}

internal readonly struct RegimeSnapshot
{
    public WeatherRegimeType Type { get; }
    public string Name { get; }
    public string Code { get; }
    public float TargetConditions { get; }
    public float TargetCloudHeight { get; }
    public float TargetTurbulence { get; }
    public float WindSpeedMultiplier { get; }
    public string TacticalBriefing { get; }

    public RegimeSnapshot(WeatherRegimeType type, string name, string code, float targetConditions,
        float targetCloudHeight, float targetTurbulence, float windSpeedMultiplier, string tacticalBriefing)
    {
        Type = type; Name = name; Code = code;
        TargetConditions = targetConditions; TargetCloudHeight = targetCloudHeight;
        TargetTurbulence = targetTurbulence; WindSpeedMultiplier = windSpeedMultiplier;
        TacticalBriefing = tacticalBriefing;
    }

    private static readonly RegimeSnapshot[] Table =
    {
        new RegimeSnapshot(WeatherRegimeType.Clear, "Clear Sky", "CLR", targetConditions: 0.05f, targetCloudHeight: 3800f, targetTurbulence: 0.05f,
            windSpeedMultiplier: 0.6f, tacticalBriefing: "OPTIMAL VISIBILITY // FULL IR SENSOR RANGE // NO CEILING CONSTRAINTS"),
        new RegimeSnapshot(WeatherRegimeType.Fair, "Fair", "FEW", targetConditions: 0.18f, targetCloudHeight: 3200f, targetTurbulence: 0.10f,
            windSpeedMultiplier: 0.8f, tacticalBriefing: "LIGHT CLOUD SHREDS // STABLE AIRFLOW // MINIMAL SENSOR OCCLUSION"),
        new RegimeSnapshot(WeatherRegimeType.Scattered, "Scattered Clouds", "SCT", targetConditions: 0.35f, targetCloudHeight: 2700f, targetTurbulence: 0.20f,
            windSpeedMultiplier: 1.0f, tacticalBriefing: "ISOLATED CLOUD MASKING // USABLE FOR RADAR/OPTICAL TERRAIN BREAKS"),
        new RegimeSnapshot(WeatherRegimeType.Broken, "Broken Deck", "BKN", targetConditions: 0.52f, targetCloudHeight: 2200f, targetTurbulence: 0.35f,
            windSpeedMultiplier: 1.2f, tacticalBriefing: "VARIABLE CEILING // RESTRICTED HIGH-ALTITUDE BOMBING // POP-UP THREATS"),
        new RegimeSnapshot(WeatherRegimeType.Overcast, "Overcast", "OVC", targetConditions: 0.68f, targetCloudHeight: 1800f, targetTurbulence: 0.50f,
            windSpeedMultiplier: 1.4f, tacticalBriefing: "LOW CEILING // REDUCED AMBIENT LIGHT // CAS FORCED INTO SHORAD ENVELOPE"),
        new RegimeSnapshot(WeatherRegimeType.RainSquall, "Rain Squall", "RA+", targetConditions: 0.82f, targetCloudHeight: 1500f, targetTurbulence: 0.70f,
            windSpeedMultiplier: 1.7f, tacticalBriefing: "ACTIVE PRECIPITATION // GUSTS BUFFETING AIRCRAFT // DEGRADED IR TRACKING"),
        new RegimeSnapshot(WeatherRegimeType.Storm, "Thunderstorm", "TS", targetConditions: 0.95f, targetCloudHeight: 1200f, targetTurbulence: 0.90f,
            windSpeedMultiplier: 2.1f, tacticalBriefing: "SEVERE TURBULENCE // FREQUENT LIGHTNING // EXTREME LOW DECK"),
    };

    public static RegimeSnapshot FromType(WeatherRegimeType type) =>
        Table[(uint)type < (uint)Table.Length ? (int)type : (int)WeatherRegimeType.Fair];

    public static RegimeSnapshot FromConditions(float conditions)
    {
        float c = Math.Max(0f, Math.Min(1f, conditions));
        if (c < 0.12f) return FromType(WeatherRegimeType.Clear);
        if (c < 0.28f) return FromType(WeatherRegimeType.Fair);
        if (c < 0.45f) return FromType(WeatherRegimeType.Scattered);
        if (c < 0.60f) return FromType(WeatherRegimeType.Broken);
        if (c < 0.75f) return FromType(WeatherRegimeType.Overcast);
        if (c < 0.88f) return FromType(WeatherRegimeType.RainSquall);
        return FromType(WeatherRegimeType.Storm);
    }
}

internal static class StateTable
{
    public const int Count = 7;

    private static readonly SkyParams[] Table =
    {
        Make(0.00f, 2400f, 0.85f, 0.05f, 0f, 0.00f, 0.00f, 0f, 45f, 1022f, 24f,
             400f, 0.00f, 0.00f, 0.00f, 0.22f, 0.05f,
             1400f, 500f, 40f, 60f, 0.80f, 0.70f, 0.00f),
        Make(0.02f, 1900f, 0.90f, 0.08f, 0f, 0.42f, 0.00f, 0f, 38f, 1018f, 23f,
             650f, 0.00f, 0.03f, 0.00f, 0.10f, 0.08f,
             1100f, 650f, 45f, 35f, 0.95f, 0.65f, 0.00f),
        Make(0.06f, 1600f, 1.00f, 0.14f, 0f, 0.72f, 0.18f, 0f, 28f, 1014f, 22f,
             1800f, 0.05f, 0.10f, 0.05f, 0.12f, 0.20f,
             1800f, 2200f, 55f, 60f, 1.00f, 0.80f, 0.00f),
        Make(0.48f, 1300f, 1.05f, 0.20f, 0.15f, 0.55f, 0.22f, 0f, 20f, 1010f, 20f,
             850f, 0.25f, 0.16f, 0.35f, 0.14f, 0.45f,
             2400f, 850f, 110f, 70f, 0.50f, 0.45f, 0.00f),
        Make(0.90f, 900f, 1.10f, 0.15f, 0.8f, 0.15f, 0.06f, 0f, 12f, 1006f, 17f,
             1000f, 0.95f, 0.45f, 0.90f, 0.28f, 0.95f,
             0f, 1000f, 170f, 35f, 0.15f, 0.12f, 0.00f),
        Make(0.88f, 750f, 1.25f, 0.30f, 3.0f, 0.12f, 0.62f, 0.15f, 9f, 1000f, 17f,
             2400f, 0.90f, 0.45f, 0.95f, 0.28f, 0.90f,
             0f, 2400f, 210f, 80f, 0.20f, 0.20f, 0.15f),
        Make(0.55f, 1000f, 1.45f, 0.45f, 2.2f, 0.20f, 1.00f, 0.65f, 8f, 995f, 19f,
             1200f, 0.15f, 0.20f, 0.25f, 0.42f, 0.25f,
             4600f, 2000f, 65f, 80f, 1.35f, 0.75f, 0.90f),
    };

    public static SkyParams Get(WeatherRegimeType state) => Table[Index((int)state)];
    public static WeatherRegimeType FromConditions(float conditions) => RegimeSnapshot.FromConditions(conditions).Type;
    private static int Index(int i) => i < 0 ? 0 : i >= Count ? Count - 1 : i;

    private static SkyParams Make(float overcast, float cloudBase, float wind, float turbulence, float rain,
        float cumulus, float convective, float severity, float haze, float qnh, float temperature,
        float layerDepth, float layerSmooth, float midCover, float midSheet, float highCover, float highVeil,
        float puffScale, float puffDepth, float baseSharp, float baseWobble, float dome, float billow, float anvil)
    {
        float lobe = puffScale > 0f ? Math.Max(1000f, puffScale) : 1800f;
        var sky = new SkyParams
        {
            CloudBase = cloudBase, SheetCover = overcast, CumulusCover = cumulus * 0.5f, Convective = convective,
            Severity = severity, StratRain = rain, WindFactor = wind, Turbulence = turbulence, Haze = haze, Qnh = qnh,
            Temperature = temperature, OpacityMid = 0.7f, OpacityHigh = 0.15f,
            LobeRung = Ladder.NearestLobeRung(lobe), PuffDepth = puffDepth, BaseSharp = baseSharp, BaseWobble = baseWobble,
            Dome = dome, Billow = billow, Anvil = anvil, DeckDepth = layerDepth, DeckSmooth = layerSmooth,
            Mid = SkyLayer.MidLayer(midCover, midSheet), High = SkyLayer.HighLayer(highCover, highVeil),
        };
        SkyDerived.Apply(ref sky);
        return sky;
    }
}
