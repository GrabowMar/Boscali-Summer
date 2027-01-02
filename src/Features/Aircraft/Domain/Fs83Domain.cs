using System;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>What a drone away from its dock is doing; everything after <see cref="Fighting"/> is on the way home.</summary>
internal enum DroneStage : byte { Leaving, Fighting, Gate, Beside, Closing }

/// <summary>What the pilot's one key asks of the drones.</summary>
internal enum DroneOrder { None, Launch, Recall, WaveOff }

/// <summary>Figures and rules of the FS-83 Starling, a fighter that carries drones and lets them go in flight. From the design (nomodkit
/// mods/boscalisummer/aircraft/fs83). Positions are metres in the aircraft's own frame: x to starboard, y up from the wing plane, z ahead
/// of the balance point.</summary>
internal static class Fs83Domain
{
    public const string JsonKey = "BS_FS83Starling";
    public const string Code = "FS-83";
    public const string UnitName = "FS-83 Starling";
    public const string Subsystem = "fs83";
    public const string DonorKey = "Fighter1";
    public const int PrefabHash = 0x42533833; // "BS83"

    public const string BundleName = "BoscaliSummer.FS83Starling.fs83-starling.bundle";
    public const string InternalsBundleName = "BoscaliSummer.FS83Starling.internals.bundle";
    public const string MapIconAsset = "BoscaliSummer.FS83Starling.MapIcon";
    public const string StoresProfileAsset = "BoscaliSummer.FS83Starling.StoresProfile";
    public const string AirframeDiagramAsset = "BoscaliSummer.FS83Starling.AirframeDiagram";

    public const float LengthM = 18.80f, SpanM = 12.28f, HeightM = 3.72f;
    public const float OriginHeight = 2.15f; // above the ground, on loaded wheels
    public const float SpawnForward = -.84f; // the middle of the airframe in the middle of a hardened shelter, or the nose starts inside its closed door
    public const float EmptyKg = 11028f, FuelKg = 2700f, MaxKg = 23400f;
    public const float MaxSpeedMs = 516f; // Mach 1.75 at 11 km
    public const float StallKmh = 190f, TakeoffSpeed = 80f, TakeoffDistance = 420f, ApproachSpeed = 82f, LandingSpeed = 74f;
    public const float CornerSpeed = 165f, AiCornerSpeed = 185f, TurningRadius = 1200f, Maneuverability = 9f;
    public const float GLimit = 9f, AlphaLimit = 28f;
    public const float ValueM = 150f, ArmorTier = 1f;

    // ---- parts ----

    // Entries off the centreline are the starboard half of a pair. The lift acts where a part stands. Flaps and rudders are swept and
    // small: each holds the area whose lift it commands, taken from the panel in front of it.
    private static readonly Jf45Domain.PartSpec[] Layout =
    {
        new("Fuselage_M", null, 3520f, 0f, .05f, 2.35f, 26.00f, 0f, 2f),
        new("BackMount", "Fuselage_M", 40f, 2.28f, .93f, -.22f, 0f, 980000f, 2f), // the drones on top ride on these: the game hangs their weight at this point
        new("Fuselage_F", "Fuselage_M", 2150f, 0f, .05f, 5.00f, 7.50f, 980000f, 10f),
        new("Fuselage_A", "Fuselage_M", 1078f, 0f, .05f, -4.70f, 11.00f, 980000f, 4f),
        new(Jf45Domain.EnginePart, "Fuselage_A", 1150f, 1.12f, .02f, -4.60f, 0f, 980000f, 8f),
        new("Wing", "Fuselage_M", 710f, 3.65f, .10f, -1.20f, 9.00f, 980000f, 3f),
        new("DockTip", "Wing", 10f, 5.427f, .353f, -.02f, 0f, 620000f, 3f), // and the pair at the tips on these
        new("ElevonIn", "Wing", 45f, 2.85f, .04f, -3.70f, 3.00f, 620000f, 0f),
        new("ElevonOut", "Wing", 25f, 3.58f, .10f, -2.75f, 1.20f, 620000f, 0f),
        new("VTail", "Fuselage_A", 130f, 2.30f, .75f, -5.10f, 2.20f, 620000f, 0f),
        new("Rudder", "VTail", 30f, 2.30f, .75f, -5.90f, 2.20f, 620000f, 0f),
    };

    public static readonly Jf45Domain.PartSpec[] Parts = Jf45Domain.Expand(Layout);

    public static bool Hinged(string part) =>
        part.StartsWith("Elevon", StringComparison.Ordinal) || part.StartsWith("Rudder", StringComparison.Ordinal);

    public static readonly (string part, float kg)[] Tanks =
        { ("Fuselage_M", 1400f), ("Fuselage_A", 500f), ("Wing_L", 400f), ("Wing_R", 400f) };

    // Angle of attack, lift and drag of the whole blended wing; mirrored for negative angles. Short and wide, it lifts gently, holds on
    // very long and pays for a hard turn in speed.
    public static readonly float[] FoilDeg = { 0f, 2.5f, 5f, 7.5f, 10f, 15f, 20f, 25f, 30f, 35f, 40f, 50f, 90f, 180f };
    public static readonly float[] FoilLift = { 0f, .092f, .184f, .276f, .368f, .56f, .74f, .91f, 1.05f, 1.14f, 1.14f, .95f, 0f, 0f };
    public static readonly float[] FoilDrag = { .0276f, .0302f, .0380f, .0508f, .069f, .130f, .23f, .36f, .54f, .75f, .96f, 1.20f, 1.70f, .05f };

    public const float SurfaceTravel = 22f;
    public const float InnerPitch = 14f, InnerRoll = 8f, OuterPitch = 8f, OuterRoll = 14f, RudderYaw = 15f, RudderPitch = 5f;
    /// <summary>How much further the model's swept hinges turn than the lift they stand for.</summary>
    public const float HingeGain = 1.3f;

    // ---- engines: two turbofans whose petal nozzles turn every way ----

    public const float DryThrustN = 60000f, WetThrustN = 98000f;
    public const float JetPitch = 18f, JetYaw = 8f;
    public const float NozzleM = .72f; // across the mouth

    // ---- radar size ----

    public const float RadarClean = .002f, RadarBay = .20f;

    // ---- gear: every leg folds aft; the main wheels turn flat beside the bay ----

    public static readonly Jf45Domain.GearSpec NoseGear = new(.26f, .20f, .32f, .09f, 320000f, 58000f, .30f, .04f, 90f);
    public static readonly Jf45Domain.GearSpec MainGear = new(.40f, .24f, .40f, .12f, 640000f, 120000f, .37f, .07f, 103.71f);
    public const float Wheelbase = 5.10f, MainShrink = .36f;
    public const float NoseBraceDeg = 27.18f, MainBraceDeg = 25.13f;
    public const float MainDoorDeg = 98f, NoseDoorDeg = 96f, BayDoorDeg = 95f, BayDoorSpeed = 1.6f, CanopyDeg = 32f;

    /// <summary>Nose wheel lock that keeps a turn under 0.35 g.</summary>
    public static float NoseSteerLock(float speed, float wheelbase)
    {
        float v = Math.Max(Math.Abs(speed), .1f);
        return Jf45Domain.Clamp((float)(Math.Atan(.35 * 9.81 * wheelbase / (v * v)) * 180.0 / Math.PI), 1.5f, 50f);
    }

    // ---- drones: two on top, two on edge against the wing tips; joined they are part of the fighter, let go they are aircraft ----

    public const string DronePairKey = "BS_FS83_DronePair";
    public const float DroneKg = Fs83dDomain.FullKg, DroneRcs = .002f, DroneDrag = .12f;
    public const float EjectMs = 7f, ClearM = 4f, SplitSeconds = 2.2f, RollSeconds = 1.7f; // all are shoved off at once, and this far out open up and roll
    public const float LatchM = .12f, LatchDeg = 2f;
    public const float RejoinMinKmh = 400f, RejoinMaxKmh = 750f, RejoinMinM = 1000f, RejoinReachM = 15000f, RejoinSeconds = 240f, RejoinSlackKmh = 60f,
        TurnInMs2 = 88f; // 9 g; past 20 g the game kills who sits in it

    /// <summary>How far the starboard wing blade slides in, and the docking probe out.</summary>
    public static readonly (float x, float y, float z) BladeSlide = (-1.138f, -.142f, -.390f), ProbeSlide = (1.211f, .151f, 0f);

    /// <summary>What the wing and the mounts bear.</summary>
    public static float GLimitWith(bool top, bool tips) => top && tips ? 5f : top || tips ? 6f : GLimit;

    /// <summary>What a drone aboard adds to the fighter's push. It burns the fighter's fuel at the fighter's throttle, reheat and all, so it gives the
    /// same share of its dry thrust; one without its opposite number only idles, or it would swing the nose.</summary>
    public static float JoinedThrust(float nozzlesN, bool paired) => paired ? nozzlesN * Fs83dDomain.ThrustN / (2f * DryThrustN) : 0f;

    /// <summary>What a drone aboard without its opposite number lifts on its own wing: all of itself, once the air bears it, or it would roll the fighter over.</summary>
    public static float LoneLift(float speedMs, float g, bool paired) =>
        paired ? 0f : Fs83dDomain.FullKg * 9.81f * Math.Max(-2f, Math.Min(6f, g)) * Math.Max(0f, Math.Min(1f, (speedMs - 70f) / 40f));

    /// <summary>In what order one station fires the missiles of the whole formation: the empty rails first, as the game counts them, then one from
    /// each aircraft, then the second of each. <paramref name="nth"/> counts the missile on its own aircraft, or the empty rail in the station.</summary>
    public static int FiringOrder(bool loaded, int carrier, int nth) => loaded ? nth * 8 + carrier : -1 - nth;

    /// <summary>What the key means now: wave off those coming home, else let go what is aboard, else call home the others.</summary>
    public static DroneOrder Order(int aboard, int homing, int fighting) =>
        homing > 0 ? DroneOrder.WaveOff : aboard > 0 ? DroneOrder.Launch : fighting > 0 ? DroneOrder.Recall : DroneOrder.None;

    /// <summary>Why the drones cannot leave now, or null.</summary>
    public static string LaunchRefusal(float speedMs, float heightM, float g, bool gearDown) =>
        gearDown ? "GEAR DOWN" : heightM < 150f ? "TOO LOW" : speedMs < 90f ? "TOO SLOW" : speedMs > 330f ? "TOO FAST" : g < 0f || g > 4f ? "EASE THE TURN" : null;

    /// <summary>Why no drone can come home now, or null. Those already on the way home bear a little more, so that a pilot who drifts off the speed can correct it.</summary>
    public static string RejoinRefusal(float speedMs, float altitudeM, bool gearDown, bool coming = false)
    {
        float kmh = speedMs * 3.6f, slack = coming ? RejoinSlackKmh : 0f;
        return gearDown ? "GEAR DOWN" : altitudeM < RejoinMinM ? "CLIMB ABOVE 1000 M" : kmh < RejoinMinKmh - slack ? "TOO SLOW" : kmh > RejoinMaxKmh + slack ? "TOO FAST" : null;
    }

    // ---- stations ----

    public const int GunSet = 0, InnerSet = 1, OuterSet = 2, BackSet = 3, TipSet = 4;

    private static readonly string[] BayStores =
    {
        "AAM4_single", "AAM2_single_internal", "AAM3_single_internal", "AAM1_single", "AGM1_single_internal", "ARM1_single", "bomb_250_single",
    };

    public static readonly Cb43Domain.HardpointSetSpec[] Stations =
    {
        new(GunSet, "Gun", "GunPosition", Array.Empty<byte>(), new[] { "gun_27mm_internal", "gun_20mm_internal_500" }),
        new(InnerSet, "Weapon bay, inner", "BayRailIn", Array.Empty<byte>(), BayStores),
        new(OuterSet, "Weapon bay, outer", "BayRailOut", Array.Empty<byte>(), BayStores),
        new(BackSet, "Drones, on top", "DockTop", Array.Empty<byte>(), new[] { DronePairKey }),
        new(TipSet, "Drones, wing tips", "DockTip", Array.Empty<byte>(), new[] { DronePairKey }),
    };

    // The first one is what a new pilot finds loaded.
    public static readonly Jf45Domain.Preset[] Presets =
    {
        new("SCRAMBLE", .7f, "gun_27mm_internal", "AAM4_single", "AAM4_single", null, DronePairKey),
        new("CAP", 1f, "gun_27mm_internal", "AAM4_single", "AAM2_single_internal", DronePairKey, DronePairKey),
        new("SEAD", 1f, "gun_27mm_internal", "ARM1_single", "AAM2_single_internal", DronePairKey, null),
        new("STRIKE", 1f, "gun_27mm_internal", "bomb_250_single", "AAM2_single_internal", null, DronePairKey),
        new("ALONE", 1f, "gun_27mm_internal", "AAM4_single", "AAM2_single_internal", null, null),
    };
}
