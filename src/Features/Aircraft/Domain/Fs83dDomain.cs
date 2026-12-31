using System;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>Figures of the SD-83 Fledgling, the drone the FS-83 Starling carries and lets go. From the design (nomodkit
/// mods/boscalisummer/aircraft/fs83). Positions are metres in the drone's own frame, as in <see cref="Fs83Domain"/>.</summary>
internal static class Fs83dDomain
{
    public const string JsonKey = "BS_FS83Drone";
    public const string Code = "SD-83";
    public const string UnitName = "SD-83 Fledgling";
    public const string DonorKey = "UCAV1";
    public const int PrefabHash = 0x44533833;

    public const string BundleName = "BoscaliSummer.FS83Drone.fs83-drone.bundle";
    public const string InternalsBundleName = "BoscaliSummer.FS83Drone.internals.bundle";
    public const string MapIconAsset = "BoscaliSummer.FS83Drone.MapIcon";
    public const string AirframeDiagramAsset = "BoscaliSummer.FS83Drone.AirframeDiagram";

    public const float LengthM = 7.6f, SpanM = 5.44f, HeightM = 1.75f, OriginHeight = 1.10f;
    public const float EmptyKg = 1614f, FuelKg = 145f, FullKg = 1879f;
    public const float MaxSpeedMs = 292f, StallKmh = 171f, TakeoffSpeed = 66f, TakeoffDistance = 500f, ApproachSpeed = 72f, LandingSpeed = 64f;
    public const float CornerSpeed = 150f, AiCornerSpeed = 170f, TurningRadius = 900f, GLimit = 9f, AlphaLimit = 26f;
    public const float ValueM = 15f, ArmorTier = 1f, RadarSize = .001f;
    public const float ThrustN = 16000f, JetPitch = 12f, JetYaw = 6f;
    public const float NozzleM = .41f; // across the mouth

    // The lift acts where a part stands (see Fs83Domain).
    private static readonly Jf45Domain.PartSpec[] Layout =
    {
        new("Fuselage_M", null, 714f, 0f, .02f, -.25f, 4.30f, 0f, 1f),
        new("Fuselage_F", "Fuselage_M", 380f, 0f, .02f, 2.15f, 2.10f, 260000f, 1f),
        new(Jf45Domain.EnginePart, "Fuselage_M", 304f, 0f, .02f, -1.00f, 0f, 320000f, 2f),
        new("Wing", "Fuselage_M", 60f, 1.60f, 0f, -.80f, 1.30f, 260000f, 1f),
        new("Elevon", "Wing", 12f, 1.16f, 0f, -2.05f, .75f, 120000f, 0f),
        new("VTail", "Fuselage_M", 28f, .78f, .30f, -2.00f, .30f, 160000f, 0f),
        new("Rudder", "VTail", 8f, .82f, .34f, -2.45f, .30f, 120000f, 0f),
    };

    public static readonly Jf45Domain.PartSpec[] Parts = Jf45Domain.Expand(Layout);
    public static readonly (string part, float kg)[] Tanks = { ("Fuselage_M", FuelKg) };

    public const float ElevonPitch = 16f, ElevonRoll = 12f, RudderYaw = 15f, RudderPitch = 5f;

    public static readonly Jf45Domain.GearSpec NoseGear = new(.13f, .09f, .16f, .05f, 82000f, 15000f, .15f, .010f, 90f);
    public static readonly Jf45Domain.GearSpec MainGear = new(.18f, .10f, .18f, .05f, 145000f, 27000f, .17f, .015f, 90f);
    public const float Wheelbase = 2.72f, NoseBraceDeg = 25.94f, MainBraceDeg = 26.29f, MainDoorDeg = 98f, NoseDoorDeg = 96f;

    /// <summary>How far the starboard wing blade slides in against the fighter.</summary>
    public static readonly (float x, float y, float z) BladeSlide = (-.617f, 0f, .3455f);

    /// <summary>The outer wings fold up on the ground, about a hinge along the top of the skin.</summary>
    public const float FoldDeg = 95f, FoldSeconds = 2.5f;

    public const int Rails = 2;

    /// <summary>One small missile on each rail; the second key stands in when the game has no first.</summary>
    public static readonly string[] Missiles = { "AAM1_single", "AAM3_single_internal" };
}
