using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Mission.Domain;

internal enum AresKind { Air, Ground, Naval, Structure, Kit }

internal enum AresFormation { Line = 0, Wedge = 1, Column = 2, Vee = 3, Circle = 4 }

internal enum AresIconMode { All = 0, Tactical = 1, Minimal = 2 }

internal enum AresUnitSort { Side = 0, Distance = 1, Name = 2 }

internal readonly struct AresKitMember
{
    public AresKitMember(string key, string keyword, float x, float z)
    {
        Key = key;
        Keyword = keyword;
        X = x;
        Z = z;
    }

    public readonly string Key, Keyword;
    public readonly float X, Z;
}

internal sealed class AresKit
{
    public AresKit(string name, string blurb, bool naval, params AresKitMember[] members)
    {
        Name = name;
        Blurb = blurb;
        Naval = naval;
        Members = members;
    }

    public readonly string Name, Blurb;
    public readonly bool Naval;
    public readonly AresKitMember[] Members;
}

/// <summary>
/// Pure maths and ready-made kits (SAM battery, FOB, naval group) for the ARES game-master console: formation slots, drag
/// heading, salvo scatter and bomb drop height.
/// </summary>
internal static class AresMath
{
    public static readonly AresKit[] Kits =
    {
        new AresKit("SAM BATTERY", "Search radar and three launchers.", false,
            new AresKitMember("RadarSAM1", "radar", 0f, 0f),
            new AresKitMember("SAMTrailer1", "sam", -45f, -25f),
            new AresKitMember("SAMTrailer1", "sam", 0f, -55f),
            new AresKitMember("SAMTrailer1", "sam", 45f, -25f)),
        new AresKit("ARMOUR PLATOON", "Four main battle tanks in line.", false,
            new AresKitMember("MBT1", "mbt", -36f, 0f),
            new AresKitMember("MBT1", "mbt", -12f, 0f),
            new AresKitMember("MBT1", "mbt", 12f, 0f),
            new AresKitMember("MBT1", "mbt", 36f, 0f)),
        new AresKit("MECH SECTION", "Two IFVs leading two APCs.", false,
            new AresKitMember("AFV8_IFV", "ifv", -15f, 0f),
            new AresKitMember("AFV8_IFV", "ifv", 15f, 0f),
            new AresKitMember("AFV8_APC", "apc", -15f, -28f),
            new AresKitMember("AFV8_APC", "apc", 15f, -28f)),
        new AresKit("AA NEST", "Two 23 mm guns and two MANPADS pits.", false,
            new AresKitMember("Emplacement1_23mm", "23mm", -22f, 0f),
            new AresKitMember("Emplacement1_23mm", "23mm", 22f, 0f),
            new AresKitMember("Emplacement1_MANPADS", "manpads", 0f, 22f),
            new AresKitMember("Emplacement1_MANPADS", "manpads", 0f, -22f)),
        new AresKit("FOB", "MG and ATGM pits, a radar shelter, two IFVs.", false,
            new AresKitMember("Emplacement1_MG", "_mg", -30f, 30f),
            new AresKitMember("Emplacement1_MG", "_mg", 30f, 30f),
            new AresKitMember("Emplacement1_ATGM", "atgm", 0f, 42f),
            new AresKitMember("RadarContainer1", "container", 0f, -8f),
            new AresKitMember("AFV8_IFV", "ifv", -22f, -32f),
            new AresKitMember("AFV8_IFV", "ifv", 22f, -32f)),
        new AresKit("ARTILLERY BATTERY", "Two HLT-MArt howitzers, ammo truck and radar.", false,
            new AresKitMember("HLT-MArt", "art", -24f, 0f),
            new AresKitMember("HLT-MArt", "art", 24f, 0f),
            new AresKitMember("HLT-M", "munition", 0f, -34f),
            new AresKitMember("HLT-R", "radar", 0f, -60f)),
        new AresKit("LOGISTICS CONVOY", "Fuel, ammo and flatbed trucks with APC escort.", false,
            new AresKitMember("AFV8_APC", "apc", 0f, 24f),
            new AresKitMember("Truck2-FT", "fuel", 0f, 0f),
            new AresKitMember("Truck2-M", "munition", 0f, -24f),
            new AresKitMember("Truck2-L", "truck", 0f, -48f)),
        new AresKit("SHORAD SCREEN", "Two SPAAGs, mobile SAM and radar.", false,
            new AresKitMember("SPAAG1", "spaag", -30f, 15f),
            new AresKitMember("SPAAG1", "spaag", 30f, 15f),
            new AresKitMember("AFV8_SAM", "sam", 0f, -18f),
            new AresKitMember("RadarSAM1", "radar", 0f, -48f)),
        new AresKit("AMPHIBIOUS ASSAULT", "Corvette, two landing craft and frigate escort.", true,
            new AresKitMember("Corvette1", "corvette", 0f, 0f),
            new AresKitMember("LandingCraft1", "landing", -180f, -220f),
            new AresKitMember("LandingCraft1", "landing", 180f, -220f),
            new AresKitMember("Frigate1", "frigate", 0f, -420f)),
        new AresKit("NAVAL GROUP", "A destroyer leading two frigates.", true,
            new AresKitMember("Destroyer1", "destroyer", 0f, 0f),
            new AresKitMember("Frigate1", "frigate", -420f, -320f),
            new AresKitMember("Frigate1", "frigate", 420f, -320f))
    };

    public static readonly float[] TimePresets = { 6f, 12f, 18.5f, 23f };
    public static readonly float[] WeatherPresets = { 0f, 0.35f, 0.68f, 1f };
    private static readonly string[] Cardinals = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };

    public static void Slot(int index, int count, float spacing, out float right, out float forward) =>
        Slot(index, count, spacing, AresFormation.Line, out right, out forward);

    public static void Slot(int index, int count, float spacing, AresFormation formation, out float right, out float forward)
    {
        int total = System.Math.Max(1, count);
        int idx = System.Math.Max(0, index);
        switch (formation)
        {
            case AresFormation.Column:
                right = 0f;
                forward = -idx * spacing;
                return;
            case AresFormation.Wedge:
                if (idx == 0) { right = 0f; forward = 0f; return; }
                int wRank = (idx + 1) / 2;
                right = (idx % 2 == 1 ? -1f : 1f) * wRank * spacing;
                forward = -wRank * spacing;
                return;
            case AresFormation.Vee:
                if (idx == 0) { right = 0f; forward = 0f; return; }
                int vRank = (idx + 1) / 2;
                right = (idx % 2 == 1 ? -1f : 1f) * vRank * spacing;
                forward = vRank * spacing;
                return;
            case AresFormation.Circle:
                if (total <= 1) { right = 0f; forward = 0f; return; }
                double radius = total == 2 ? spacing * 0.5 : spacing / (2.0 * System.Math.Sin(System.Math.PI / total));
                double angle = idx * (2.0 * System.Math.PI / total);
                right = (float)(System.Math.Sin(angle) * radius);
                forward = (float)(System.Math.Cos(angle) * radius);
                return;
            default:
                int perRow = System.Math.Clamp(total, 1, 4);
                int row = idx / perRow, inRow = idx % perRow;
                int rowCount = System.Math.Min(perRow, total - row * perRow);
                right = (inRow - (rowCount - 1) * 0.5f) * spacing;
                forward = -row * spacing;
                return;
        }
    }

    public static float SpacingScale(int spacingPreset) => spacingPreset switch
    {
        0 => 0.6f,
        2 => 1.8f,
        _ => 1f,
    };

    public static int NearestPreset(float value, float[] presets)
    {
        if (presets == null || presets.Length == 0 || !Scalar.IsFinite(value)) return 0;
        int best = 0;
        float bestDiff = System.Math.Abs(value - presets[0]);
        for (int i = 1; i < presets.Length; i++)
        {
            float diff = System.Math.Abs(value - presets[i]);
            if (diff < bestDiff) { bestDiff = diff; best = i; }
        }
        return best;
    }

    public static string CompassText(float yawDeg)
    {
        if (!Scalar.IsFinite(yawDeg)) return "000° N";
        float wrapped = ((yawDeg % 360f) + 360f) % 360f;
        int deg = (int)System.Math.Round(wrapped) % 360;
        int sector = ((int)System.Math.Round(wrapped / 45f)) & 7;
        return deg.ToString("000") + "° " + Cardinals[sector];
    }

    public static void Rotate(float right, float forward, float headingDeg, out float x, out float z)
    {
        double h = headingDeg * System.Math.PI / 180.0;
        double s = System.Math.Sin(h), c = System.Math.Cos(h);
        x = (float)(right * c + forward * s);
        z = (float)(-right * s + forward * c);
    }

    public static float HeadingFromDrag(float dx, float dz, float fallback)
    {
        if (dx * dx + dz * dz < 25f) return fallback;
        double deg = System.Math.Atan2(dx, dz) * 180.0 / System.Math.PI;
        return (float)((deg + 360.0) % 360.0);
    }

    // Metres a second for the live editor's camera: slow among units, quick from high up.
    public static float CameraSpeed(float height, bool fast) => CameraSpeed(height, fast, 1f);

    public static float CameraSpeed(float height, bool fast, float multiplier) =>
        System.Math.Clamp(height, 20f, 3000f) * (fast ? 4f : 1f) * (Scalar.IsFinite(multiplier) && multiplier > 0f ? multiplier : 1f);

    // Metres between units placed or sent together.
    public static float Spacing(AresKind kind) => kind switch
    {
        AresKind.Air => 140f,
        AresKind.Naval => 360f,
        AresKind.Structure => 45f,
        _ => 22f,
    };

    public static void Barrage(int seed, int index, float radius, out float x, out float z)
    {
        uint h = Deterministic.Avalanche((uint)seed * 2654435761u ^ (uint)index * 40503u);
        double angle = (h & 0xffff) / 65536.0 * System.Math.PI * 2.0;
        double r = System.Math.Sqrt(((h >> 16) & 0xffff) / 65536.0) * radius;
        x = (float)(System.Math.Cos(angle) * r);
        z = (float)(System.Math.Sin(angle) * r);
    }

    public static string Hour(float hour)
    {
        float h = ((hour % 24f) + 24f) % 24f;
        int whole = (int)h;
        return whole.ToString("00") + ":" + ((int)((h - whole) * 60f)).ToString("00");
    }

    // Computes spawn altitude, initial downward speed, and arming behavior for ARES-dropped munitions so
    // altitude-fused nuclear bombs clear their armDelay, ballistic airbursts fuse above ground, and cruise
    // missiles stay above stall self-destruct speed.
    public static AresDropProfile StrikeDropProfile(
        bool isBombSeeker,
        float bombArmDelay,
        float bombAltitudeFuseHeight,
        bool isBallisticGuidance,
        float ballisticAirburstHeight,
        bool isCruiseSeeker)
    {
        if (isBombSeeker && Scalar.IsFinite(bombAltitudeFuseHeight) && bombAltitudeFuseHeight > 1f)
        {
            float arm = Scalar.IsFinite(bombArmDelay) && bombArmDelay > 0f ? bombArmDelay : 0f;
            const float dropSpeed = 10f;
            float fallSeconds = arm + 4.5f;
            float neededDrop = dropSpeed * fallSeconds + 0.5f * Scalar.Pull * fallSeconds * fallSeconds;
            float spawnHeight = System.Math.Max(1800f, bombAltitudeFuseHeight + neededDrop + 350f);
            return new AresDropProfile(spawnHeight, dropSpeed, preArm: false, customAirburstHeightM: 0f);
        }

        if (isBallisticGuidance && Scalar.IsFinite(ballisticAirburstHeight) && ballisticAirburstHeight > 1f)
        {
            float spawnHeight = System.Math.Max(3600f, ballisticAirburstHeight + 3200f);
            return new AresDropProfile(spawnHeight, 360f, preArm: false, customAirburstHeightM: ballisticAirburstHeight);
        }

        if (isCruiseSeeker)
            return new AresDropProfile(1800f, 220f, preArm: true, customAirburstHeightM: 0f);

        return new AresDropProfile(1500f, 80f, preArm: true, customAirburstHeightM: 0f);
    }
}

internal readonly struct AresDropProfile
{
    public readonly float SpawnHeightM;
    public readonly float DownwardSpeedMps;
    public readonly bool PreArm;
    public readonly float CustomAirburstHeightM;

    public AresDropProfile(float spawnHeightM, float downwardSpeedMps, bool preArm, float customAirburstHeightM)
    {
        SpawnHeightM = spawnHeightM;
        DownwardSpeedMps = downwardSpeedMps;
        PreArm = preArm;
        CustomAirburstHeightM = customAirburstHeightM;
    }
}
