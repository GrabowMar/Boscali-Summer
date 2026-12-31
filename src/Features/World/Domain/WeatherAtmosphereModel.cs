using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.World.Domain;

/// <summary>
/// Rules for a map's climate (tropical, alpine, arctic): which weather it favours, whether storms occur, wave clouds or fog
/// banks, and when rain falls as snow.
/// </summary>
internal static class WeatherClimate
{
    public const byte None = 0, Tropical = 1, Alpine = 2, Arctic = 3;
    public const int Count = 4;
    public const float ReferenceSeaLevelC = 21f;
    public const float DefaultDiurnalC = 5f;

    public static volatile ClimateProfile Local;

    private static readonly float[][] ClassBias =
    {
        null,
        new[] { 0.6f, 1.2f, 1.6f, 1.0f, 0.5f, 1.4f, 1.2f },
        new[] { 1.0f, 1.2f, 1.2f, 1.2f, 0.9f, 0.7f, 0.6f },
        new[] { 1.3f, 0.8f, 0.6f, 1.3f, 1.8f, 0.5f, 0f },
    };

    private static readonly float[][] StoryBiasRows =
    {
        null,
        new[] { 0.3f, 0.3f, 3.0f, 0.2f, 1.0f },
        new[] { 1.0f, 1.2f, 1.5f, 0.8f, 1.0f },
        new[] { 1.5f, 0.6f, 0f, 2.0f, 1.5f },
    };

    private static readonly float[] LenticularOdds = { 0.12f, 0f, 0.6f, 0.1f }, FogBankOdds = { 0.18f, 0.08f, 0.35f, 0.35f };
    private static readonly bool[] StormRows = { true, true, true, false };
    // Local storms by the mission's own weather class: they liven up a quiet sky and are lost in a wet one.
    private static readonly float[] LocalStormOdds = { 0.50f, 0.75f, 0.85f, 0.70f, 0.40f, 0f, 0f };

    private static readonly float[] Kernel = { 1f, 0.6f, 0.25f, 0.08f };

    public static byte Clean(byte id) => id < Count ? id : None;
    public static byte Id(ClimateProfile profile) => profile != null ? Clean(profile.id) : None;
    public static byte Story(ClimateProfile profile) => WeatherStories.Find(profile?.story);
    public static bool Storms(byte id) => StormRows[Clean(id)];

    public static float StoryBias(byte id, int story)
    {
        float[] row = StoryBiasRows[Clean(id)];
        return row != null && (uint)story < (uint)row.Length ? row[story] : 1f;
    }

    public static void RemapWeights(byte id, int cls, float[] into)
    {
        float[] bias = ClassBias[Clean(id)];
        float total = 0f;
        for (int k = 0; k < WeatherKey.ClassCount; k++)
        {
            int away = Math.Abs(k - cls);
            into[k] = bias != null && away < Kernel.Length ? bias[k] * Kernel[away] : 0f;
            total += into[k];
        }
        for (int k = 0; k < WeatherKey.ClassCount; k++) into[k] = total > 0f ? into[k] / total : k == cls ? 1f : 0f;
    }

    public static byte RemapClass(byte id, byte cls, uint seed)
    {
        if (Clean(id) == None || cls >= WeatherKey.ClassCount) return cls;
        var weights = new float[WeatherKey.ClassCount];
        RemapWeights(id, cls, weights);
        float roll = WeatherMath.Hash01(seed, 0xC11A);
        byte last = cls;
        for (int k = 0; k < weights.Length; k++)
        {
            if (weights[k] <= 0f) continue;
            last = (byte)k;
            roll -= weights[k];
            if (roll < 0f) return last;
        }
        return last;
    }

    public static byte Sets(byte id, uint seed, byte missionClass)
    {
        id = Clean(id);
        byte sets = 0;
        if (WeatherMath.Hash01(seed, 0xC11B) < LenticularOdds[id]) sets |= Superstructures.LenticularSet;
        if (WeatherMath.Hash01(seed, 0xC11C) < FogBankOdds[id]) sets |= Superstructures.FogBankSet;
        float storms = Storms(id) && missionClass < LocalStormOdds.Length ? LocalStormOdds[missionClass] * (id == Tropical ? 1.3f : 1f) : 0f;
        if (WeatherMath.Hash01(seed, 0xC11D) < storms) sets |= Superstructures.LocalStormSet;
        return sets;
    }

    public static float Snow(float temperatureC) => Scalar.Clamp01((1.5f - temperatureC) / 2f);
    public static float SnowNow(float temperatureC) => Snow(temperatureC);

    public static string MetarDegrees(float celsius)
    {
        int whole = (int)Math.Round(celsius, MidpointRounding.AwayFromZero);
        return (whole < 0 ? "M" : "") + Math.Min(99, Math.Abs(whole)).ToString("00");
    }
}

// How high the air carries its clouds. The base game has one number for a whole mission (1800 m unless its author typed another) and every cloud stood on it.
// Here the base is where the climate and the hour condense, the depth follows the heating, and the tropopause caps the storms and carries the cirrus.
internal static class CloudHeights
{
    // What the sky library's own heights are written for: a temperate afternoon.
    public const float ReferenceLevel = 1400f, ReferenceTropopause = 11800f;

    private static readonly float[] Levels = { ReferenceLevel, 900f, 1900f, 750f }, Tropopauses = { ReferenceTropopause, 14500f, 11500f, 8600f },
        Vigours = { 1f, 1.25f, 1.1f, 0.65f };

    /// <summary>Metres to the condensation level: lowest before dawn, highest in mid-afternoon, drier or damper by the seed.</summary>
    public static float Level(byte climate, uint seed, float hour)
    {
        // The level is part of the storm's number (WeatherKey.TapeId): on a map drawn under one storm the start hour must not change it.
        if (WeatherClimate.Local?.seed > 0) hour = 12f;
        return Levels[WeatherClimate.Clean(climate)] * (1f + 0.25f * (float)Math.Sin((hour - 9f) / 24f * 2f * Math.PI)) *
            WeatherMath.HashRange(seed, 0xC1D, 0, 0, 0.80f, 1.25f);
    }

    public static float Tropopause(byte climate) => Tropopauses[WeatherClimate.Clean(climate)];

    /// <summary>How deep the heating grows cumulus, 1 on a temperate afternoon.</summary>
    public static float Vigour(byte climate, float level)
    {
        climate = WeatherClimate.Clean(climate);
        return Vigours[climate] * Scalar.Clamp(level / Levels[climate], 0.7f, 1.3f);
    }
}

internal readonly struct FlightWeatherAirMass
{
    internal readonly float Rain;
    internal readonly float CloudMoisture;

    private FlightWeatherAirMass(float rain, float moisture)
    {
        Rain = rain;
        CloudMoisture = moisture;
    }

    internal static FlightWeatherAirMass Evaluate(WeatherPoint point, float altitude, float cloudDensity, float? forcedRain)
    {
        float precipitation = forcedRain.HasValue
            ? Clamp01(forcedRain.Value)
            : Clamp01(point.RainRate / 20f) * VerticalRain(point, altitude);
        float moisture = WeatherMath.Smoothstep(0.025f, 0.65f, Clamp01(cloudDensity));
        return new FlightWeatherAirMass(precipitation, moisture);
    }

    internal static float VerticalRain(WeatherPoint point, float altitude)
    {
        if (altitude <= point.RainBase) return 1f;
        if (altitude >= point.RainTop) return 0f;
        float t = (altitude - point.RainBase) / Math.Max(1f, point.RainTop - point.RainBase);
        return 1f - t * t * (3f - 2f * t);
    }

    private static float Clamp01(float value) => float.IsNaN(value) ? 0f : Math.Max(0f, Math.Min(1f, value));
}

internal enum SuperstructureKind : byte { ShelfLine = 0, Supercell = 1, StormEye = 2, Lenticulars = 3 }

internal struct Superstructure
{
    public SuperstructureKind Kind;
    public byte Set;
    public float X, Z;
    public float Heading;
    public float Size;
    public float Top;
    public float Strength;
    public float Extent;
}

/// <summary>
/// Places the giant cloud set pieces: squall line and supercells rise with a stormy sky, hurricane eye and lenticular wave
/// clouds only when the console, a scenario or the climate asks.
/// </summary>
internal static class Superstructures
{
    public const int MaxCount = 5;
    public const byte SquallLineSet = 1, SupercellSet = 2, DistantCellSet = 4, StormEyeSet = 8,
        LenticularSet = 16, FogBankSet = 32, LocalStormSet = 64;
    public const byte AllSets = SquallLineSet | SupercellSet | DistantCellSet | StormEyeSet | LenticularSet | FogBankSet | LocalStormSet;
    // A squall line of up to 70 km either way, and two supercells with their flanking towers.
    public const int MaxStorms = 2 * MaxLineReach + 1 + 2 * (FlankingTowers + 1);
    private const int FlankingTowers = 4, MaxLineReach = 12;
    private const float LineSpacing = 6000f, HighestTop = 15500f;
    private const float Deg = (float)(Math.PI / 180.0);

    public static int Fill(Superstructure[] into, uint layout, SkyParams convection,
        float halfX, float halfZ, float prevailingHeading, byte forced = 0,
        bool hasAnchor = false, float anchorX = 0f, float anchorZ = 0f, float tropopause = CloudHeights.ReferenceTropopause)
    {
        // The tops below are written for the reference air; a deeper or a shallower one carries them up or down with it.
        float air = tropopause / CloudHeights.ReferenceTropopause;
        float half = Math.Max(halfX, halfZ);
        int count = 0;
        float conv = Scalar.Clamp01(convection.Convective);

        // Set-pieces the weather console asked for stand at its anchor instead of out on the horizon. Two never stand in each other: the eye
        // keeps the anchor, a supercell steps across the wind, lenticulars to the other side, and a squall line (a line across the wind)
        // upwind of them all, where squall lines come from.
        bool anchored = hasAnchor && (forced & (SquallLineSet | SupercellSet | StormEyeSet | LenticularSet)) != 0;
        bool eye = anchored && (forced & StormEyeSet) != 0, superCell = anchored && (forced & SupercellSet) != 0;
        float shelf = Forced(forced, SquallLineSet, WeatherMath.Smoothstep(0.45f, 0.9f, conv));
        if (shelf > 0.001f && count < into.Length)
        {
            float bearing = (prevailingHeading + 180f + WeatherMath.HashRange(layout, 1, 90, 0, -40f, 40f)) * Deg;
            float distance = half + WeatherMath.HashRange(layout, 1, 91, 0, 35000f, 70000f);
            into[count] = new Superstructure
            {
                Kind = SuperstructureKind.ShelfLine,
                Set = SquallLineSet,
                X = (float)Math.Sin(bearing) * distance,
                Z = (float)Math.Cos(bearing) * distance,
                Heading = -bearing,
                Size = WeatherMath.HashRange(layout, 1, 92, 0, 45000f, 70000f),
                Top = WeatherMath.HashRange(layout, 1, 93, 0, 10500f, 13000f),
                Extent = WeatherMath.HashRange(layout, 1, 94, 0, 18000f, 30000f),
                Strength = shelf,
            };
            if (anchored && (forced & SquallLineSet) != 0) Place(ref into[count], anchorX, anchorZ, prevailingHeading, 0f, eye || superCell ? -SetSpacing : 0f);
            count++;
        }

        float cell = Forced(forced, SupercellSet, WeatherMath.Smoothstep(0.55f, 1f, conv));
        if (cell > 0.001f && count < into.Length)
        {
            into[count] = Tower(layout, 2, SupercellSet, half, 30000f, 75000f, 12500f, 15000f, 5000f, 7000f,
                14000f, 22000f, prevailingHeading, cell);
            if (superCell) Place(ref into[count], anchorX, anchorZ, prevailingHeading, eye ? SetSpacing : 0f, 0f);
            count++;
        }

        float distant = Forced(forced, DistantCellSet, WeatherMath.Smoothstep(0.12f, 0.3f, conv));
        if (distant > 0.001f && count < into.Length)
            into[count++] = Tower(layout, 3, DistantCellSet, half, 70000f, 120000f, 9000f, 12000f, 3000f, 5000f,
                9000f, 14000f, prevailingHeading, distant);

        if ((forced & StormEyeSet) != 0 && count < into.Length)
        {
            float bearing = WeatherMath.HashRange(layout, 4, 80, 0, 0f, 360f) * Deg;
            into[count++] = new Superstructure
            {
                Kind = SuperstructureKind.StormEye,
                Set = StormEyeSet,
                X = hasAnchor ? anchorX : (float)Math.Sin(bearing) * half * 0.5f,
                Z = hasAnchor ? anchorZ : (float)Math.Cos(bearing) * half * 0.5f,
                Heading = 0f,
                Size = WeatherMath.HashRange(layout, 4, 81, 0, 9000f, 13000f),
                Top = WeatherMath.HashRange(layout, 4, 82, 0, 13500f, 15500f),
                Extent = WeatherMath.HashRange(layout, 4, 83, 0, 11000f, 15000f),
                Strength = 1f,
            };
        }
        if ((forced & LenticularSet) != 0 && count < into.Length)
        {
            float windAngle = (90f - prevailingHeading) * Deg;
            into[count] = new Superstructure
            {
                Kind = SuperstructureKind.Lenticulars,
                Set = LenticularSet,
                X = WeatherMath.HashRange(layout, 6, 84, 0, -0.4f, 0.4f) * half,
                Z = WeatherMath.HashRange(layout, 6, 85, 0, -0.4f, 0.4f) * half,
                Heading = windAngle,
                Size = WeatherMath.HashRange(layout, 6, 86, 0, 5000f, 8000f),
                Top = WeatherMath.HashRange(layout, 6, 87, 0, 4200f, 5500f),
                Extent = WeatherMath.HashRange(layout, 6, 88, 0, 10000f, 15000f),
                Strength = 1f,
            };
            if (anchored)
                Place(ref into[count], anchorX, anchorZ, prevailingHeading, (forced & (StormEyeSet | SupercellSet | SquallLineSet)) != 0 ? -SetSpacing : 0f, 0f);
            count++;
        }
        for (int i = 0; i < count; i++) into[i].Top = Math.Min(HighestTop, into[i].Top * air);
        return count;
    }

    /// <summary>Raises the storms a set piece is made of, after the <paramref name="count"/> already in <paramref name="into"/>; the same layouts as the cloud shader's preview draws.</summary>
    public static int Storms(in Superstructure s, uint layout, int index, float cloudBase, float tropopause, in TapeFrame frame, StormCell[] into, int count)
    {
        float cos = (float)Math.Cos(s.Heading), sin = (float)Math.Sin(s.Heading);
        // An overshooting dome stands a little over its anvil, never kilometres.
        float top = Math.Min(s.Top, 1.08f * tropopause);
        if (s.Kind == SuperstructureKind.Supercell)
        {
            count = Raise(s, layout, index, 0, s.X, s.Z, top, 1.25f, 120f, 8f, cloudBase, tropopause, frame, into, count);
            // The flanking line steps down into the inflow, upwind and to the right.
            float r = StormLattice.RadiusOf(top);
            for (int f = 0; f < FlankingTowers; f++)
            {
                float back = (1.45f + 0.55f * f) * r, side = (0.55f + 0.42f * f + 0.10f * f * f) * r;
                count = Raise(s, layout, index, f + 1, s.X - cos * back - sin * side, s.Z - sin * back + cos * side, top * (0.60f - 0.12f * f), 1f,
                    30f, 0f, cloudBase, tropopause, frame, into, count);
            }
        }
        else if (s.Kind == SuperstructureKind.ShelfLine)
        {
            int reach = Math.Min(MaxLineReach, (int)(s.Size / LineSpacing));
            for (int k = -reach; k <= reach; k++)
            {
                int slot = k + reach;
                float along = (k + WeatherMath.HashRange(layout, 5, slot, index, -0.25f, 0.25f)) * LineSpacing, behind = WeatherMath.HashRange(layout, 5, slot, index + 16, 3400f, 7000f);
                bool tall = WeatherMath.Hash01(layout, 6, slot, index) < 0.55f;
                float share = WeatherMath.Hash01(layout, 7, slot, index);
                count = Raise(s, layout, index, slot, s.X + cos * along - sin * behind, s.Z + sin * along + cos * behind,
                    top * (tall ? Scalar.Lerp(0.93f, 1f, share) : Scalar.Lerp(0.34f, 0.58f, share)), 1f, tall ? 90f : 45f, tall ? 1.5f : 0f,
                    cloudBase, tropopause, frame, into, count);
            }
        }
        return count;
    }

    private static int Raise(in Superstructure s, uint layout, int index, int slot, float x, float z, float top, float wide, float rain, float lightning,
        float cloudBase, float tropopause, in TapeFrame frame, StormCell[] into, int count)
    {
        if (count >= into.Length) return count;
        frame.ToTape(x, z, out float qx, out float qz);
        into[count] = new StormCell
        {
            Gx = int.MaxValue, Gz = index, K = slot,
            Seed = LatticeHash.Hash(layout, index, slot, s.Set, 0x5D),
            X = qx, Z = qz,
            Radius = StormLattice.RadiusOf(top) * wide,
            Level = s.Strength, Strength = s.Strength,
            Base = cloudBase, Depth = Math.Max(StormLattice.DepthMin, top - cloudBase), Tropopause = tropopause,
            PeakRain = rain, LightningPeak = lightning, Severe = lightning > 2f, Hail = lightning > 2f,
        };
        return count + 1;
    }

    private static float Forced(byte forced, byte bit, float strength) => (forced & bit) != 0 ? 1f : strength;

    // Wide enough apart that a supercell's anvil (up to 22 km out) clears an eyewall (up to 15 km) or a lens.
    public const float SetSpacing = 45000f;

    // (sin h, cos h) runs downwind and (-cos h, sin h) across it, the way the lenticulars and the shelf line are laid.
    private static void Place(ref Superstructure s, float anchorX, float anchorZ, float prevailingHeading, float across, float along)
    {
        float h = prevailingHeading * Deg, sin = (float)Math.Sin(h), cos = (float)Math.Cos(h);
        s.X = anchorX + sin * along - cos * across;
        s.Z = anchorZ + cos * along + sin * across;
    }

    private static Superstructure Tower(uint layout, int id, byte set, float half, float minOut, float maxOut,
        float minTop, float maxTop, float minRadius, float maxRadius, float minAnvil, float maxAnvil,
        float prevailingHeading, float strength)
    {
        float bearing = WeatherMath.HashRange(layout, id, 95, 0, 0f, 360f) * Deg;
        float distance = half + WeatherMath.HashRange(layout, id, 96, 0, minOut, maxOut);
        return new Superstructure
        {
            Kind = SuperstructureKind.Supercell,
            Set = set,
            X = (float)Math.Sin(bearing) * distance,
            Z = (float)Math.Cos(bearing) * distance,
            Heading = (90f - prevailingHeading) * Deg,
            Size = WeatherMath.HashRange(layout, id, 97, 0, minRadius, maxRadius),
            Top = WeatherMath.HashRange(layout, id, 98, 0, minTop, maxTop),
            Extent = WeatherMath.HashRange(layout, id, 99, 0, minAnvil, maxAnvil),
            Strength = strength,
        };
    }
}

internal readonly struct CloudGenus
{
    public CloudGenus(float lobeRung, float puffDepth, float baseSharp, float baseWobble,
        float dome, float billow, float anvil, float sheetBlend)
    {
        LobeRung = lobeRung; PuffDepth = puffDepth; BaseSharp = baseSharp; BaseWobble = baseWobble;
        Dome = dome; Billow = billow; Anvil = anvil; SheetBlend = sheetBlend;
    }

    public float LobeRung { get; }
    public float PuffDepth { get; }
    public float BaseSharp { get; }
    public float BaseWobble { get; }
    public float Dome { get; }
    public float Billow { get; }
    public float Anvil { get; }
    public float SheetBlend { get; }
    public float TowerBlend => WeatherMath.Smoothstep(0.18f, 0.60f, Anvil);
    public bool Sheet => SheetBlend >= 0.999f;
}

internal static class CloudShape
{
    public static float EyeCloudKeep(float x, float y, float z, float eyeX, float eyeZ, float radius, float strength)
    {
        if (radius <= 0f || strength <= 0f) return 1f;
        float r = Scalar.Distance2D(x, z, eyeX, eyeZ);
        return 1f - strength * (1f - WeatherMath.Smoothstep(radius * 0.65f, radius * 0.98f, r)) *
            WeatherMath.Smoothstep(1500f, 2300f, y);
    }

    public static CloudGenus Resolve(in SkyParams sky)
    {
        float smooth = Scalar.Clamp01(sky.DeckSmooth);
        float scale = sky.LobeRung;
        float depth = sky.PuffDepth >= 200f ? sky.PuffDepth : Math.Max(300f, sky.DeckDepth > 0f ? sky.DeckDepth : 900f);
        float sharp = sky.BaseSharp >= 10f ? sky.BaseSharp : Scalar.Lerp(50f, 180f, smooth);
        float wobble = sky.BaseWobble >= 1f ? sky.BaseWobble : Scalar.Lerp(140f, 40f, smooth);
        float dome = sky.Dome > 0f ? sky.Dome : Scalar.Lerp(0.9f, 0.2f, smooth);
        float billow = sky.Billow > 0f ? sky.Billow : Scalar.Lerp(0.8f, 0.22f, smooth);
        return new CloudGenus(scale, depth, sharp, wobble, dome, billow, sky.Anvil,
            WeatherMath.Smoothstep(0.45f, 0.85f, smooth));
    }

    public static float LocalAnvil(float depth, float anvil) => Scalar.Clamp01(anvil) * WeatherMath.Smoothstep(2400f, 6500f, depth);
    public static float LocalDome(float dome, float anvil) => Scalar.Lerp(Math.Min(1f, dome), dome, WeatherMath.Smoothstep(0.18f, 0.60f, anvil));
    public static float LightingHeight(float y, float bottom, float top) => top > bottom ? Scalar.Clamp01((y - bottom) / (top - bottom)) : 0f;

    // Non-anvil cumulus keep wider lower shoulders and fuller rounded domes; deep storms keep wide anvil caps.
    public static float Profile(float h, float dome, float anvil)
    {
        if (h <= 0f || h >= 1f) return 0f;
        float anvilW = WeatherMath.Smoothstep(0.15f, 0.55f, anvil);
        float rise = WeatherMath.Smoothstep(0f, 0.14f, h);
        float round = WeatherMath.Smoothstep(0.26f, 1f, h);
        float domeCurve = (float)Math.Pow(Math.Max(0f, 1f - round), Scalar.Lerp(0.85f, 1.25f, Scalar.Clamp01(dome - 0.35f)));
        float body = Scalar.Lerp(1f - round * Scalar.Clamp01(dome), domeCurve, WeatherMath.Smoothstep(0.35f, 0.75f, dome) * (1f - anvilW * 0.65f));
        float pinch = Math.Max(0f, dome - 1f) * WeatherMath.Smoothstep(0.18f, 0.58f, h) * (1f - WeatherMath.Smoothstep(0.72f, 0.92f, h) * anvilW);
        float cap = WeatherMath.Smoothstep(0.58f, 0.80f, h) * (1f - WeatherMath.Smoothstep(0.84f, 1f, h));
        float topFade = Scalar.Lerp(1f - WeatherMath.Smoothstep(0.78f, 1f, h), 1f - WeatherMath.Smoothstep(0.86f, 1f, h),
            Math.Max(anvilW, 1f - WeatherMath.Smoothstep(0.35f, 0.75f, dome)));
        return Scalar.Clamp01((body - pinch) * Scalar.Lerp(0.85f, 1f, rise) +
            anvil * cap * Scalar.Lerp(0.78f, 1f, 1f - WeatherMath.Smoothstep(0.72f, 0.96f, h))) * topFade;
    }

    public static float Mass(float mask, float profile, float h)
    {
        mask = Scalar.Clamp01(mask * (1f + 1.5f * (1f - WeatherMath.Smoothstep(0.05f, 0.35f, h))));
        return Scalar.Clamp01((mask - (1f - profile)) * 1.2f) * WeatherMath.Smoothstep(0f, 0.18f, profile);
    }

    public static float Footprint(float h, float anvil) => 1f + anvil * WeatherMath.Smoothstep(0.58f, 0.86f, Scalar.Clamp01(h)) * 1.7f;

    public static float BaseGate(float y, float baseY, float sharp, float vert = 0f)
    {
        float s = Math.Max(Math.Max(45f, sharp), vert * 3.4f);
        float lo = Math.Max(s * 0.25f, vert * 1.6f);
        return WeatherMath.Smoothstep(baseY - lo, baseY + s, y);
    }

    public static float TowerCap(float baseY, CloudGenus genus, float layerDepth) =>
        baseY + Math.Max(280f, Math.Max(genus.PuffDepth, layerDepth)) * 1.15f;
}

internal static class WeatherMath
{
    public static float Smoothstep(float edge0, float edge1, float x) => Scalar.SmoothStep(edge0, edge1, x);
    public static float Envelope(float x, float riseStart, float riseEnd, float fallStart, float fallEnd) =>
        Smoothstep(riseStart, riseEnd, x) * (1f - Smoothstep(fallStart, fallEnd, x));

    public static float Gauss(float x, float width)
    {
        float u = x / width;
        return (float)Math.Exp(-u * u);
    }

    public static float Hash01(uint seed, int a, int b = 0, int c = 0) =>
        Deterministic.UnitFloat(Deterministic.Hash((int)seed, a, b, c));

    public static float HashRange(uint seed, int a, int b, int c, float min, float max) =>
        Scalar.Lerp(min, max, Hash01(seed, a, b, c));

    public static void HeadingToVector(float headingDeg, out float x, out float z)
    {
        float r = headingDeg * Scalar.Deg2Rad;
        x = (float)Math.Sin(r);
        z = (float)Math.Cos(r);
    }

    public static float VectorToHeading(float x, float z) => Scalar.Wrap360((float)Math.Atan2(x, z) * Scalar.Rad2Deg);

    public static float ValueNoise(uint seed, float x, float y)
    {
        double fx = Math.Floor(x), fy = Math.Floor(y);
        int ix = (int)fx, iy = (int)fy;
        float tx = (float)(x - fx), ty = (float)(y - fy);
        float ux = tx * tx * tx * (tx * (tx * 6f - 15f) + 10f);
        float uy = ty * ty * ty * (ty * (ty * 6f - 15f) + 10f);
        float a = Hash01(seed, ix, iy, 911), b = Hash01(seed, ix + 1, iy, 911);
        float c = Hash01(seed, ix, iy + 1, 911), d = Hash01(seed, ix + 1, iy + 1, 911);
        return Scalar.Lerp(Scalar.Lerp(a, b, ux), Scalar.Lerp(c, d, ux), uy);
    }

    public static float Fbm(uint seed, float x, float y)
    {
        float n = ValueNoise(seed, x, y) * 0.57f
                + ValueNoise(seed + 101u, x * 2.03f + 17.1f, y * 2.03f - 9.3f) * 0.29f
                + ValueNoise(seed + 202u, x * 4.11f - 5.7f, y * 4.11f + 3.9f) * 0.14f;
        return Scalar.Clamp01(n);
    }
}

internal static class SmoothNoise
{
    public const uint SaltBend = 0x1B3Du, SaltCurl = 0x2C57u, SaltMeander = 0x3E91u, SaltLobeA = 0x4A05u, SaltLobeB = 0x5D73u;
    public const uint SaltCellA = 0x6A11u, SaltCellB = 0x6A22u, SaltCellC = 0x6A33u, SaltCellSize = 0x6A44u,
        SaltStreakWidth = 0x7A10u, SaltStreakA = 0x7A21u, SaltStreakB = 0x7A32u, SaltStreakSeg = 0x7A43u, SaltRows = 0x8B15u, SaltMeso = 0x9D41u;

    public static uint Hash(int x, int z, uint salt)
    {
        unchecked
        {
            uint h = (uint)x * 0x27D4EB2Fu + (uint)z * 0x165667B1u + salt * 0x9E3779B1u;
            h ^= h >> 15; h *= 0x85EBCA6Bu;
            h ^= h >> 13; h *= 0xC2B2AE35u;
            h ^= h >> 16;
            return h;
        }
    }

    private static float Fade(float t) => t * t * t * (t * (t * 6f - 15f) + 10f);

    public static void Vec2(float u, float v, uint salt, out float a, out float b)
    {
        float fu = (float)Math.Floor(u), fv = (float)Math.Floor(v);
        int iu = (int)fu, iv = (int)fv;
        float tu = Fade(u - fu), tv = Fade(v - fv);
        uint h00 = Hash(iu, iv, salt), h10 = Hash(iu + 1, iv, salt), h01 = Hash(iu, iv + 1, salt), h11 = Hash(iu + 1, iv + 1, salt);
        const float k = 1f / 65535f;
        float a0 = (h00 & 0xFFFFu) * k, a1 = (h10 & 0xFFFFu) * k, a2 = (h01 & 0xFFFFu) * k, a3 = (h11 & 0xFFFFu) * k;
        float b0 = (h00 >> 16) * k, b1 = (h10 >> 16) * k, b2 = (h01 >> 16) * k, b3 = (h11 >> 16) * k;
        a = (a0 + (a1 - a0) * tu) + ((a2 + (a3 - a2) * tu) - (a0 + (a1 - a0) * tu)) * tv;
        b = (b0 + (b1 - b0) * tu) + ((b2 + (b3 - b2) * tu) - (b0 + (b1 - b0) * tu)) * tv;
    }
}

internal static class Ladder
{
    public const int LobeRungs = 7, PeriodRungs = 13;
    public const float LobeBase = 700f, PeriodBase = 250f;

    public static float LobeMetres(float rung) => LobeBase * (float)Math.Pow(2.0, 0.5 * rung);
    public static float PeriodMetres(float rung) => PeriodBase * (float)Math.Pow(2.0, 0.5 * rung);
    public static float AspectRung(float aspect) => aspect > 1f && Scalar.IsFinite(aspect) ? (float)(2.5 * Math.Log(aspect, 2.0)) : 0f;
    public static float AspectAt(float rung) => (float)Math.Pow(2.0, 0.4 * rung);
    public static float RippleRung(float wave) => wave > 112.5f && Scalar.IsFinite(wave) ? (float)(2.0 * Math.Log(wave / 112.5f, 2.0)) : 0f;
    public static float RippleWaveAt(float rung) => 112.5f * (float)Math.Pow(2.0, 0.5 * rung);
    public static float NearestLobeRung(float metres) => Math.Max(0f, Math.Min(LobeRungs - 1, (float)Math.Round(2.0 * Math.Log(metres / LobeBase, 2.0))));

    public static void Split(float index, out float r0, out float w)
    {
        r0 = (float)Math.Floor(index);
        w = WeatherMath.Smoothstep(0.35f, 0.65f, index - r0);
    }

    public static float Mix(float raw0, float raw1, float w, float mean = 0.5f)
    {
        if (w <= 0.02f) return raw0;
        if (w >= 0.98f) return raw1;
        float t = (w - 0.02f) * (1f / 0.96f);
        float mixed = raw0 + (raw1 - raw0) * t;
        return mean + (mixed - mean) / (float)Math.Sqrt((1f - t) * (1f - t) + t * t);
    }

    public static float EdgeScale(float lobeMetres) => Scalar.Clamp(0.9f * lobeMetres, 600f, 2500f) / 1250f;
}

/// <summary>
/// Pattern maths for sheet clouds, such as cirrus streaks, altocumulus ripples, cells and veils: turns noise and cover into
/// gaps and density for the CPU cloud model.
/// </summary>
internal static class SlabMath
{
    public const float K = 5.2f;
    public const float SigmaCells = 0.071f, SigmaRipples = 0.115f, SigmaStreaks = 0.082f;
    public const float RankSoft = 1.25f;
    public const float PatchTile = 31000f;
    public const float MesoWarpTile = 2400f, MesoWarpAmp = 900f;
    public const float WarpGain = 1.6f;
    public const float BendTile = 4f, BendGain = 1f;
    public const float StreakWarpCut = 0.7f;
    public const float MeanderTile = 3f, Meander = 0.9f, MeanderAlong = 0.15f;
    public const float CurlGain = 0.8f;
    public const float RowBend1 = 4f, RowBend2 = 3.6f;
    public const float LobeWarp = 0.5f, LobeWarpMax = 660f, LobeSmall = 0.6f;
    // Genus/height-aware vertical noise squeeze (FlightCloud BodiesLadder): wider cumulus banks, sturdy storm towers.
    public const float LobeStandCumulus = 0.88f, LobeStandTower = 0.70f;
    // Coherent broad-mass octave (0.48x freq, rotated 30 deg) links cumulus lobes into undulating banks.
    public const float LobeBroadFreq = 0.48f, LobeBroadCos = 0.8660254f, LobeBroadSin = 0.5f,
        LobeBroadOffX = 0.41f, LobeBroadOffZ = 0.23f;
    public const float LobeWeightA = 0.50f, LobeWeightBroad = 0.22f, LobeWeightB = 0.13f, LobeWeightC = 0.15f;
    public const float LobeWarpCell = 3500f, LobeWarpCell2 = 1500f, LobeWarp2 = 0.3f;
    public const float LobeKeepLo = 0.38f, LobeKeepHi = 0.56f, LobeKeepFloor = 0.40f, LobeAmpLo = 0.5f, LobeAmpHi = 1.4f, LobeKeepNorm = 1.475f;
    public const float CellFine = 0.14f, CellMid = 2.3f, CellCoarse = 5.1f, CellSizeTile = 12f, CellWarpMid = 0.8f, CellWarpFine = 1.2f, CellSd = 0.226f;
    public const float Cos19 = 0.9455186f, Sin19 = 0.3255682f, Cos37 = 0.7986355f, Sin37 = 0.6018150f, Cos71 = 0.3255682f, Sin71 = 0.9455186f;
    public const float StreakAcrossA = 0.12f, StreakAlongA = 1.4f, StreakAcrossB = 0.28f, StreakAlongB = 0.8f, StreakWidthAlong = 2.5f, StreakWidthAcross = 3f,
        SegAlong = 0.9f, SegAcross = 0.8f, StreakK = 0.36f, CosStreakB = 0.9925462f, SinStreakB = 0.1218693f;
    public const float RowLowTile = 7f, RowCycles = 3f, RowMixBase = 0.25f, RowMixSize = 0.5f, RowGateLo = 0.35f;
    public const float PatchLo = 0.38f, PatchHi = 0.66f;
    public const float PatchGain = 2.17f;
    public const float CoverTrim = 1.05f;
    public const float StreakTrim = 1.4f, CellTrim = 1.2f;
    public const float SizeLo = 0.15f, SizeHi = 0.85f;
    public const float PatchCoverLo = 0.6f, PatchCoverHi = 1.0f;

    public static float Rank(float pattern, float sigma)
    {
        float z = Math.Max(-5f, Math.Min(5f, (pattern - 0.52f) / sigma));
        return 0.5f + 0.5f * (float)Math.Tanh(0.7978846f * (z + 0.044715f * z * z * z));
    }

    public static float PatternSigma(float cells, float ripples, float streaks)
    {
        float sum = cells + ripples + streaks;
        return sum <= 0f ? SigmaCells : Math.Max(0.02f, (cells * SigmaCells + ripples * SigmaRipples + streaks * SigmaStreaks) / sum);
    }

    public static float CellPattern(float n1, float n2, float n3, float s, float f1, float f2, float f3)
    {
        float w1 = 0.2f + 0.45f * s, w2 = 0.7f, w3 = 1f - 0.7f * s;
        float norm = (float)Math.Sqrt(w1 * w1 + w2 * w2 + w3 * w3) * CellSd;
        return 0.52f + SigmaCells * (w1 * f1 * (n1 - 0.5f) + w2 * f2 * (n2 - 0.5f) + w3 * f3 * (n3 - 0.5f)) / norm;
    }

    public static float CellSizeBlend(float field, float sizeMask) => WeatherMath.Smoothstep(0.2f, 0.8f, field + (sizeMask - 0.5f) * 0.5f);

    public static float StreakPattern(float nA, float nB, float s, float m, float fA, float fB)
    {
        float wA = 0.35f + 0.65f * (1f - s), wB = 0.45f + 0.55f * s;
        float v = (wA * fA * (nA - 0.5f) + wB * fB * (nB - 0.5f)) / (float)Math.Sqrt(wA * wA + wB * wB);
        float f = 0.25f + 1.25f * WeatherMath.Smoothstep(0.25f, 0.75f, m);
        return 0.52f + StreakK * v * f;
    }

    public static float LobeStand(float localTowerBlend) =>
        Scalar.Lerp(LobeStandCumulus, LobeStandTower, Scalar.Clamp01(localTowerBlend));

    public static float LobeKeep(float lobe, float erosion) =>
        Scalar.Lerp(LobeKeepFloor, 1f, WeatherMath.Smoothstep(LobeKeepLo, LobeKeepHi, lobe)) *
        Scalar.Lerp(LobeAmpLo, LobeAmpHi, WeatherMath.Smoothstep(0.3f, 0.7f, erosion)) * LobeKeepNorm;

    public static float Trim(float cover, float streaks, float veil) =>
        Scalar.Lerp(CoverTrim + (StreakTrim * streaks + CellTrim * (1f - streaks - veil)) * (1f - WeatherMath.Smoothstep(0.02f, 0.3f, cover)), 1f, veil);

    public static float PatchMask(float field) => WeatherMath.Smoothstep(PatchLo, PatchHi, field);
    public static float Patchiness(float cover, float veil) => (1f - WeatherMath.Smoothstep(PatchCoverLo, PatchCoverHi, cover)) * (1f - veil);
    public static float Interior(float depth) => 0.2f + 0.8f * depth;
    public static float DetailDrive(float detail, float veil) => Scalar.Lerp((float)Math.Sqrt(detail), detail, veil);
    public static float PatchFactor(float mask, float patchiness) => Scalar.Lerp(1f, mask * PatchGain, patchiness);
    public static float SizeMask(float field) => WeatherMath.Smoothstep(SizeLo, SizeHi, field);

    public static float CoverMask(float body, float cover)
    {
        float open = Scalar.Clamp01((body - (1f - cover)) / Math.Max(0.18f, cover));
        return Scalar.Lerp(open, Math.Max(open, 0.55f + body * 0.45f), WeatherMath.Smoothstep(0.82f, 1f, cover));
    }

    public static float SlabCoverMask(float body, float cover, float softness)
    {
        float edge = Math.Max(0.02f, 0.5f * cover) * Scalar.Lerp(0.5f, 1.5f, softness);
        float sharp = Scalar.Clamp01((body - (1f - cover)) / edge);
        return Scalar.Lerp(sharp, CoverMask(body, cover), WeatherMath.Smoothstep(0.15f, 0.30f, cover));
    }

    public static void Weights(in SkyLayer row, out float cells, out float ripples, out float streaks, out float veil)
    {
        float sum = row.Cells + row.Ripples + row.Streaks + row.Veil;
        if (sum <= 0f) { cells = ripples = streaks = 0f; veil = 1f; return; }
        cells = row.Cells / sum; ripples = row.Ripples / sum; streaks = row.Streaks / sum; veil = row.Veil / sum;
        cells *= WeatherMath.Smoothstep(0.02f, 0.08f, cells);
        ripples *= WeatherMath.Smoothstep(0.02f, 0.08f, ripples);
        streaks *= WeatherMath.Smoothstep(0.02f, 0.08f, streaks);
        veil *= WeatherMath.Smoothstep(0.02f, 0.08f, veil);
        float kept = cells + ripples + streaks + veil;
        if (kept <= 0f) { cells = ripples = streaks = 0f; veil = 1f; return; }
        cells /= kept; ripples /= kept; streaks /= kept; veil /= kept;
    }

    public static float Profile(float h) => h <= 0f || h >= 1f ? 0f : Math.Min(1f, K * h * (1f - h));
}

internal static class StreetMath
{
    public const float Stretch = 3f;
    public const float RowAmplitude = 0.45f;

    public static float Compress(float streets)
    {
        float k = Stretch * Scalar.Clamp01(streets);
        return k / (1f + k);
    }

    public static float Rows(float across, float spacing, float phase, float wobble) =>
        0.5f + 0.5f * (float)Math.Sin(2.0 * Math.PI * across / spacing + phase + wobble);

    public static float Body(float body, float streets, float rows) =>
        Scalar.Clamp01(body + Scalar.Clamp01(streets) * RowAmplitude * (rows - 0.5f));
}

internal static class RampWidth
{
    public const float MinMetres = 12000f;

    public static float Metres(in SkyParams a, in SkyParams b, float markerPeakRain = 0f)
    {
        SkyParams.LerpEnds(a, b, out SkyParams ea, out SkyParams eb);
        SkyParams x = SkyParams.LerpBetween(ea, eb, 0f), y = SkyParams.LerpBetween(ea, eb, 1f);
        float dC = Max(Math.Abs(x.SheetCover - y.SheetCover), Math.Abs(x.CumulusCover - y.CumulusCover), Math.Abs(x.Mid.Cover - y.Mid.Cover),
            Math.Abs(x.High.Cover - y.High.Cover), Math.Abs(x.Convective - y.Convective));
        float dR = Math.Abs(x.StratRain - y.StratRain), rHi = Math.Max(x.StratRain, y.StratRain);
        float rcA = SkyMath.RainCover(x), rcB = SkyMath.RainCover(y);
        float dG = Math.Min(rcA, rcB) < 0.6f && Math.Max(rcA, rcB) > 0.3f ? Math.Abs(rcA - rcB) : 0f;
        float dB = Max(Math.Abs(x.CloudBase - y.CloudBase), Math.Abs(SkyArchetypes.DeckTop(x) - SkyArchetypes.DeckTop(y)), Math.Abs(x.DeckDepth - y.DeckDepth),
            Math.Abs(x.Mid.Base - y.Mid.Base), Math.Abs(x.Mid.Top - y.Mid.Top), Math.Abs(x.High.Base - y.High.Base), Math.Abs(x.High.Top - y.High.Top)) * 0.001f;
        float km = Max(12f, 16.9f * dC, 1.35f * (dR + 5f * rHi * dG), 2.25f * dB, 1.125f * markerPeakRain * dG);
        return km * 1000f;
    }

    private static float Max(float a, float b, float c, float d, float e)
    {
        float m = a;
        if (b > m) m = b;
        if (c > m) m = c;
        if (d > m) m = d;
        if (e > m) m = e;
        return m;
    }

    private static float Max(float a, float b, float c, float d, float e, float f, float g)
    {
        float m = Max(a, b, c, d, e);
        if (f > m) m = f;
        if (g > m) m = g;
        return m;
    }
}

internal static class HighAir
{
    internal const float ThinFrom = 12000f;
    internal const float EarthRadius = 6371000f;

    internal static float FogScale(float height) => height <= ThinFrom ? 1f : (float)Math.Pow(ThinFrom / height, 1.5);
    internal static float EarthFade(float height) => WeatherMath.Smoothstep(ThinFrom, 30000f, height);
}
