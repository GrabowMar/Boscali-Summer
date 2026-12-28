using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Mission.Domain;

internal enum AresKind { Air, Ground, Naval, Structure, Kit }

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
        new AresKit("NAVAL GROUP", "Three warships in a wedge.", true,
            new AresKitMember("#0", "", 0f, 0f),
            new AresKitMember("#1", "", -420f, -320f),
            new AresKitMember("#2", "", 420f, -320f))
    };

    public static void Slot(int index, int count, float spacing, out float right, out float forward)
    {
        int perRow = System.Math.Clamp(count, 1, 4);
        int row = index / perRow, inRow = index % perRow;
        int rowCount = System.Math.Min(perRow, count - row * perRow);
        right = (inRow - (rowCount - 1) * 0.5f) * spacing;
        forward = -row * spacing;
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
    public static float CameraSpeed(float height, bool fast) => System.Math.Clamp(height, 20f, 3000f) * (fast ? 4f : 1f);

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
            const float gravity = 9.81f;
            float fallSeconds = arm + 4.5f;
            float neededDrop = dropSpeed * fallSeconds + 0.5f * gravity * fallSeconds * fallSeconds;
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
