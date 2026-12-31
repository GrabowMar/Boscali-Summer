using System;

namespace BoscaliSummer.Features.Airframes.Domain;

internal enum Sb91FighterKind : byte
{
    Fs12 = 0, // Fighter1 (FS-12 Revoker)
    Fs20 = 1, // SmallFighter1 (FS-20 Vortex)
}

internal enum Sb91BerthState : byte
{
    Empty = 0,
    Ready = 1,
    Servicing = 2,
    Launching = 3,
    Airborne = 4,
    Recovering = 5,
    Stowing = 6,
    Boarding = 7,
}

internal readonly struct Sb91LaserState
{
    public readonly float Charge01;
    public readonly bool Overheated;
    public readonly bool Lasing;
    public readonly string StatusLabel;

    public Sb91LaserState(float charge01, bool overheated, bool lasing, string statusLabel)
    {
        Charge01 = charge01;
        Overheated = overheated;
        Lasing = lasing;
        StatusLabel = statusLabel;
    }
}

/// <summary>
/// Pure-C# flight, mass, kinematics, bay, arm IK, contour-finger, stern-reel,
/// engine-sleep, and point-defense laser domain model for the SB-91 Needletail light air carrier.
/// Every dimensional constant matches nomodkit-modelling's aircraft/sb91/tools/sb91_spec.json.
/// </summary>
internal static class Sb91Domain
{
    public const string JsonKey = "BS_SB91Needletail";
    public const string Code = "SB-91";
    public const string UnitName = "SB-91 Needletail";
    public const string DonorKey = "FastBomber1";
    public const string HangarHostKey = "CargoJet1";
    public const string Subsystem = "sb91";
    public const int PrefabHash = 0x42533931; // "BS91"

    public const string BundleName = "BoscaliSummer.SB91Needletail.sb91-needletail.bundle";
    public const string InternalsBundleName = "BoscaliSummer.SB91Needletail.internals.bundle";
    public const string AirframePrefabName = "BS_SB91Needletail";
    public const string MapIconAsset = "BoscaliSummer.SB91Needletail.MapIcon";
    public const string StoresProfileAsset = "BoscaliSummer.SB91Needletail.StoresProfile";
    public const string AirframeDiagramAsset = "BoscaliSummer.SB91Needletail.AirframeDiagram";

    public static readonly string[] LiveryKeys = { "BDF", "PALA" };
    public static readonly string[] FighterKeys = { "Fighter1", "SmallFighter1" };
    public const string DroneKey = "UCAV1";

    // Geometry & generator-frame reference (x_aft from nose, y_stbd, z_up from ground; origin at x0=37.0, z0=5.2).
    public const float OriginX = 37.0f;
    public const float OriginZ = 5.20f;
    public const float LengthM = 70.40f;
    public const float SpanM = 75.00f;
    public const float SweptSpanM = 47.64f;
    public const float HeightM = 12.10f;
    public const float SpawnOffsetY = 5.20f;
    public const float WheelbaseM = 29.40f;
    public const float MainTrackM = 13.84f;

    // Mass & fuel (kg) — EmptyMassKg equals exact sum of ExteriorParts.
    public const float EmptyMassKg = 232600f;
    public const float FuelInternalKg = 260000f;
    public const float MtowKg = 520000f;
    public const float MlwKg = 340000f;
    public const float DefaultFuelLevel = 0.94f;
    public const float FighterCarriedMassKg = 13200f;
    public const float DroneCarriedMassKg = 3500f;
    public const float WeaponStockMassKg = 9600f;

    // Catalogue metadata & performance.
    public const float RadarSize = 3.0f;
    public const float ArmorTier = 1.0f;
    public const float ValueCredits = 360f;
    public const int EngineCount = 4;
    public const float EngineDryThrustN = 250000f;
    public const float EngineWetExtraThrustN = 110000f;
    public const float MaxSpeedMs = 400f;        // ~M 1.35 clean dash
    public const float MaxSpeedKmh = 1440f;
    public const float CruiseSpeedMs = 240f;     // M 0.78
    public const float TakeoffSpeedMs = 97.1f;
    public const float ApproachSpeedMs = 92.0f;
    public const float LandingSpeedMs = 84.1f;
    public const float StallSpeedKmh = 236f;     // 65.5 m/s homeward
    public const float AircraftGLimit = 2.6f;
    public const float Maneuverability = 1.6f;

    // Variable-sweep wings.
    public const float WingSweepMinDeg = 15.0f;
    public const float WingSweepDeltaDeg = 47.5f;
    public const float WingSweepMaxDeg = 62.5f;
    public const float WingSweepOpsMaxDeg = 25.0f;
    public const float WingSweepOpsMaxFrac = (WingSweepOpsMaxDeg - WingSweepMinDeg) / WingSweepDeltaDeg;
    public const float WingSweepDurationS = 9.0f;
    public const float WingSweepRateDegPerSec = WingSweepDeltaDeg / WingSweepDurationS;
    public const float WingSweepForwardMach = 0.72f;
    public const float WingSweepSweptMach = 1.08f;
    public const float HighLiftMaxSweepFrac = 0.04f;
    public const float HighLiftMaxSpeedMs = 155f;

    // Control surface & slat kinematics (sb91_moves.py).
    public const float FlapMaxDeg = 32.0f;
    public const float SlatMaxDeg = 21.0f;
    public const float RudderMaxDeg = 22.0f;
    public const float VaneMaxDeg = 12.0f;
    public const float TailFlapMaxDeg = 15.0f;
    public const float SlatInnerShiftX = -0.62f;
    public const float SlatInnerShiftZ = -0.45f;
    public const float SlatOuterShiftX = -0.44f;
    public const float SlatOuterShiftZ = -0.32f;

    // Inner-engine cruise sleep mode (sb91_engines.py / sb91_pose.py).
    public const float ShutterFoldScale = 0.05f;
    public const float LidCloseDeg = 57.0f;
    public const float ShuttersDurationS = 6.0f;
    public const float SleepMinAltM = 2000f;
    public const float SleepMinSpeedMs = 125f;
    public const float SleepMaxSpeedMs = 265f;
    public const float SleepMaxThrottle = 0.74f;
    public const float SleepFuelScale = 0.56f;

    // Belly fighter bays (Bay_F, Bay_A) & catch envelope.
    public const int FighterBayCount = 2;
    public const int DroneBayCount = 2;
    public const int TotalBerthCount = FighterBayCount + DroneBayCount;
    public const int FingerCount = 9;
    public const float BayFrontX = 16.0f;
    public const float BayRearX = 35.7f;
    public const float BayLengthM = 16.6f;
    public const float BellyZ = 3.2f;
    public const float ShoulderBayX = 10.35f;
    public const float ShoulderZ = 5.88f;
    public const float UpperArmM = 6.45f;
    public const float ForeArmM = 6.45f;
    public const float FootM = 1.10f;
    public const float CatchOffsetX = -2.60f;
    public const float CatchDropZ = 9.55f;
    public const float ClawCloseDeg = 46.0f;
    public const float ArmAsideDeg = 20.0f;
    public const float HoodTopZ = 6.37f;
    public const float HoodFoldScale = 0.055f;
    public const float DoorsDurationS = 3.0f;
    public const float ArmDurationS = 9.0f;
    public const float ClawDurationS = 1.5f;
    public const float HoodDurationS = 12.0f;
    public const float CatchSpeedNominalMinMs = 130f;
    public const float CatchSpeedNominalMaxMs = 170f;
    public const float CatchSpeedMinMs = 110f;
    public const float CatchSpeedMaxMs = 190f;
    public const float MinBayRadarAltM = 200f;
    public const float CatchBoxHalfM = 3.0f;
    public const float CatchMaxRelSpeedMs = 6.0f;
    public const float CatchHoldSeconds = 2.0f;
    public const float RearmSeconds = 90.0f;

    // Fighter geometry parameters (sb91_spec.json fighters + canopy).
    public const float Fs12HookM = 9.93f;
    public const float Fs12SpineM = 1.04f;
    public const float Fs12SinkM = 3.14f;
    public const float Fs12CanopySillM = 0.47f;
    public const float Fs12CanopyMidX = (1.96f + 5.05f) * 0.5f;
    public const float Fs20HookM = 8.25f;
    public const float Fs20SpineM = 0.77f;
    public const float Fs20SinkM = 1.80f;
    public const float Fs20CanopySillM = 0.15f;
    public const float Fs20CanopyMidX = (1.54f + 4.72f) * 0.5f;

    // Arm jack anchor parameters (sb91_bays.py JACK_A / JACK_B).
    public const float JackAForwardM = 3.17f;
    public const float JackAZ = 6.24f;
    public const float JackAAlongUpperM = 1.40f;
    public const float JackAOffsetM = 0.10f;
    public const float JackBBackFromElbowM = 2.70f;
    public const float JackBOverUpperM = 0.36f;
    public const float JackBBackForeM = 0.35f;
    public const float JackBEarForeM = 0.42f;

    // Stern drone bays (sb91_spec.json + sb91_moves.py).
    public const float SternY = 1.86f;
    public const float SternX0 = 53.0f;
    public const float SternX1 = 63.0f;
    public const float SternZ0 = 4.44f;
    public const float SternFlapLenM = 4.6f;
    public const float SternFlapDeg = 15.5f;
    public const float SternFlapTurnDeg = 35.8f; // flush belly contour to 15.5 deg down ramp
    public const float SternLineLengthM = 22.0f;
    public const float SternLineDroopDeg = 9.0f;
    public const float SternReelTurnsDeg = 720f;
    public const float SternFlapDurationS = 4.0f;
    public const float SternReelDurationS = 9.0f;
    public const float BasketStowX = 54.95f; // SternX0 + 1.95
    public const float BasketStowZ = 5.62f;

    // Landing gear geometry & tuning (sb91_spec.json + sb91_moves.py).
    public const float NoseSteerMaxDeg = 52.0f;
    public const float RotationAssistShare = 0.65f;
    public const float NoseDoorOpenDeg = 94.0f;
    public const float MainDoorOutOpenDeg = 96.0f;
    public const float MainDoorInOpenDeg = 103.0f;

    public static readonly Cb43Domain.GearSpec NoseGear = new Cb43Domain.GearSpec(
        wheelRadius: 0.52f,
        travel: 0.55f,
        maxCompression: 0.45f,
        springRate: 5500000f,
        dampingRate: 320000f,
        contactArea: 0.42f,
        foldDegrees: -81.74f, // folds forward
        loadShare: 0.13f);

    public static readonly Cb43Domain.GearSpec MainGear = new Cb43Domain.GearSpec(
        wheelRadius: 0.70f,
        travel: 0.65f,
        maxCompression: 0.52f,
        springRate: 19500000f,
        dampingRate: 1150000f,
        contactArea: 1.85f,
        foldDegrees: +82.20f, // folds aft, bogie stays level
        loadShare: 0.435f);

    // Defensive point-defense lasers (Laser_N ventral, Laser_B dorsal — NO guns per approved spec).
    public const float LaserRangeM = 2400f;
    public const float LaserBreakSeconds = 0.75f;
    public const float LaserDrainPerSec = 0.22f;
    public const float LaserCoolPerSec = 0.14f;
    public const float LaserRecoveryCharge = 0.30f;

    // Live RCS model.
    public const float RcsClean = 3.0f;
    public const float RcsSweptFactor = 0.88f;
    public const float RcsBayOpenDelta = 1.40f;
    public const float RcsSternOpenDelta = 0.55f;
    public const float RcsGearDownDelta = 0.90f;

    // Bay outline (bay-local x -> half-width y) from sb91_spec.json.
    private static readonly float[] BayOutlineX = { 0.1f, 1.9f, 3.6f, 5.4f, 16.3f, 16.6f };
    private static readonly float[] BayOutlineY = { 0.75f, 2.0f, 2.95f, 3.2f, 3.2f, 2.95f };

    // Fighter upper-body half-width tables from sb91_spec.json shapes.
    private static readonly float[] Fs12ShapeX = { 0f, 1f, 2f, 3f, 4f, 5f, 6f, 7f, 8f, 9f, 10f, 11f, 12f, 13f, 14f, 15f, 15.89f };
    private static readonly float[] Fs12ShapeW = { 0.20f, 0.55f, 0.82f, 1.16f, 1.97f, 2.73f, 2.73f, 1.63f, 1.97f, 2.14f, 2.27f, 2.35f, 2.35f, 2.22f, 1.93f, 1.42f, 0.90f };
    private static readonly float[] Fs20ShapeX = { 0f, 1f, 2f, 3f, 4f, 5f, 6f, 7f, 8f, 9f, 10f, 11f, 12f, 13f, 14.18f };
    private static readonly float[] Fs20ShapeW = { 0.05f, 0.37f, 0.73f, 0.93f, 1.09f, 1.28f, 1.47f, 1.67f, 1.93f, 2.38f, 2.42f, 1.99f, 1.93f, 2.37f, 2.34f };

    // Hull belly edge width along bays (for finger clearance room).
    private static readonly float[] BellyRoomX = { 16.0f, 18.0f, 20.0f, 22.0f, 24.5f, 27.0f, 29.5f, 32.0f, 35.8f, 39.0f, 43.0f, 48.4f, 52.3f };
    private static readonly float[] BellyRoomY = { 2.82f, 3.46f, 3.95f, 4.30f, 4.64f, 4.88f, 5.02f, 5.26f, 5.65f, 5.86f, 6.02f, 5.98f, 5.88f };

    // Board slot tracks (gen x, parked y, deployed/outboard y) from sb91_spec.json board_slots.
    public static readonly float[] BoardSlotX = { 24.4f, 44.0f, 59.5f, 59.5f };
    public static readonly float[] BoardSlotInY = { 0.0f, 0.0f, -1.86f, +1.86f };
    public static readonly float[] BoardSlotOutY = { -15.0f, +16.5f, -21.0f, +21.0f };
    public const float BoardScale = 0.0091f;

    /// <summary>
    /// Structural AeroPart hierarchy — parents first, exact mass sum = 232,600 kg (232.6 t OEW).
    /// </summary>
    public static readonly Cb43Domain.PartSpec[] ExteriorParts =
    {
        new Cb43Domain.PartSpec("Fuselage_Box", null, 36000f, critical: true, armorThicknessMm: 34f, pierceResistance: 1.55f, blastResistance: 1.45f),
        new Cb43Domain.PartSpec("Fuselage_Fwd_Bay", "Fuselage_Box", 40000f, critical: true, armorThicknessMm: 28f, pierceResistance: 1.35f, blastResistance: 1.35f),
        new Cb43Domain.PartSpec("Fuselage_Fwd", "Fuselage_Fwd_Bay", 17800f, critical: true, armorThicknessMm: 32f, pierceResistance: 1.50f, blastResistance: 1.35f),
        new Cb43Domain.PartSpec("Vane_L", "Fuselage_Fwd", 400f, critical: false, armorThicknessMm: 10f, pierceResistance: 0.90f, blastResistance: 0.85f),
        new Cb43Domain.PartSpec("Vane_R", "Fuselage_Fwd", 400f, critical: false, armorThicknessMm: 10f, pierceResistance: 0.90f, blastResistance: 0.85f),
        new Cb43Domain.PartSpec("Fuselage_Mid", "Fuselage_Box", 32700f, critical: true, armorThicknessMm: 28f, pierceResistance: 1.35f, blastResistance: 1.35f),
        new Cb43Domain.PartSpec("Fuselage_Aft", "Fuselage_Mid", 9500f, critical: false, armorThicknessMm: 20f, pierceResistance: 1.15f, blastResistance: 1.15f),
        new Cb43Domain.PartSpec("Tail_Flap", "Fuselage_Aft", 1000f, critical: false, armorThicknessMm: 10f, pierceResistance: 0.90f, blastResistance: 0.85f),
        new Cb43Domain.PartSpec("Nacelle_L", "Fuselage_Mid", 15000f, critical: false, armorThicknessMm: 28f, pierceResistance: 1.40f, blastResistance: 1.35f),
        new Cb43Domain.PartSpec("Nacelle_R", "Fuselage_Mid", 15000f, critical: false, armorThicknessMm: 28f, pierceResistance: 1.40f, blastResistance: 1.35f),
        new Cb43Domain.PartSpec("Boom_L", "Fuselage_Mid", 11500f, critical: false, armorThicknessMm: 22f, pierceResistance: 1.25f, blastResistance: 1.20f),
        new Cb43Domain.PartSpec("Boom_R", "Fuselage_Mid", 11500f, critical: false, armorThicknessMm: 22f, pierceResistance: 1.25f, blastResistance: 1.20f),
        new Cb43Domain.PartSpec("VFin_L", "Boom_L", 2200f, critical: false, armorThicknessMm: 14f, pierceResistance: 1.05f, blastResistance: 1.00f),
        new Cb43Domain.PartSpec("Rudder_L", "VFin_L", 500f, critical: false, armorThicknessMm: 9f, pierceResistance: 0.85f, blastResistance: 0.85f),
        new Cb43Domain.PartSpec("VFin_R", "Boom_R", 2200f, critical: false, armorThicknessMm: 14f, pierceResistance: 1.05f, blastResistance: 1.00f),
        new Cb43Domain.PartSpec("Rudder_R", "VFin_R", 500f, critical: false, armorThicknessMm: 9f, pierceResistance: 0.85f, blastResistance: 0.85f),
        new Cb43Domain.PartSpec("WingGlove_L", "Fuselage_Box", 5200f, critical: true, armorThicknessMm: 30f, pierceResistance: 1.45f, blastResistance: 1.35f),
        new Cb43Domain.PartSpec("Wing_L", "Fuselage_Box", 8400f, critical: true, armorThicknessMm: 22f, pierceResistance: 1.25f, blastResistance: 1.15f),
        new Cb43Domain.PartSpec("Flap_L", "Wing_L", 1400f, critical: false, armorThicknessMm: 10f, pierceResistance: 0.85f, blastResistance: 0.85f),
        new Cb43Domain.PartSpec("WingTip_L", "Wing_L", 2400f, critical: false, armorThicknessMm: 16f, pierceResistance: 1.10f, blastResistance: 1.00f),
        new Cb43Domain.PartSpec("Flap_Out_L", "WingTip_L", 800f, critical: false, armorThicknessMm: 10f, pierceResistance: 0.85f, blastResistance: 0.85f),
        new Cb43Domain.PartSpec("WingGlove_R", "Fuselage_Box", 5200f, critical: true, armorThicknessMm: 30f, pierceResistance: 1.45f, blastResistance: 1.35f),
        new Cb43Domain.PartSpec("Wing_R", "Fuselage_Box", 8400f, critical: true, armorThicknessMm: 22f, pierceResistance: 1.25f, blastResistance: 1.15f),
        new Cb43Domain.PartSpec("Flap_R", "Wing_R", 1400f, critical: false, armorThicknessMm: 10f, pierceResistance: 0.85f, blastResistance: 0.85f),
        new Cb43Domain.PartSpec("WingTip_R", "Wing_R", 2400f, critical: false, armorThicknessMm: 16f, pierceResistance: 1.10f, blastResistance: 1.00f),
        new Cb43Domain.PartSpec("Flap_Out_R", "WingTip_R", 800f, critical: false, armorThicknessMm: 10f, pierceResistance: 0.85f, blastResistance: 0.85f),
    };

    /// <summary>Five fuel tank groups summing to 260,000 kg (260 t).</summary>
    public static readonly Cb43Domain.TankSpec[] FuelTanks =
    {
        new Cb43Domain.TankSpec("Fuselage_Fwd_Bay", 90000f),
        new Cb43Domain.TankSpec("Fuselage_Box", 48000f),
        new Cb43Domain.TankSpec("Fuselage_Mid", 76000f),
        new Cb43Domain.TankSpec("Wing_L", 13000f),
        new Cb43Domain.TankSpec("Wing_R", 13000f),
        new Cb43Domain.TankSpec("Fuselage_Aft", 20000f),
    };

    public static bool IsLargeHangarHostKey(string key) =>
        string.Equals(key, HangarHostKey, StringComparison.OrdinalIgnoreCase);

    public static int ResolveLiveryIndex(string factionName, string liveryName)
    {
        if (!string.IsNullOrEmpty(liveryName))
        {
            if (liveryName.IndexOf("PALA", StringComparison.OrdinalIgnoreCase) >= 0) return 1;
            if (liveryName.IndexOf("BDF", StringComparison.OrdinalIgnoreCase) >= 0) return 0;
        }
        if (!string.IsNullOrEmpty(factionName) &&
            (factionName.IndexOf("PALA", StringComparison.OrdinalIgnoreCase) >= 0 ||
             factionName.IndexOf("Primeva", StringComparison.OrdinalIgnoreCase) >= 0))
            return 1;
        return 0;
    }

    public static float ComputeAllowedSweepFrac(float desiredFrac, bool armOrLineOut)
    {
        float clamped = Clamp01(desiredFrac);
        return armOrLineOut ? Math.Min(clamped, WingSweepOpsMaxFrac) : clamped;
    }

    public static float SweepDegFromFrac(float sweepFrac) =>
        WingSweepMinDeg + Clamp01(sweepFrac) * WingSweepDeltaDeg;

    public static bool CanDeployHighLift(float sweepFrac, float speedMs, bool gearDeployed) =>
        sweepFrac <= HighLiftMaxSweepFrac && (gearDeployed || speedMs < HighLiftMaxSpeedMs);

    public static float ComputeCarriedMassKg(int dockedFighters, int dockedDrones, bool hasWeaponStock) =>
        Math.Max(0, dockedFighters) * FighterCarriedMassKg +
        Math.Max(0, dockedDrones) * DroneCarriedMassKg +
        (hasWeaponStock ? WeaponStockMassKg : 0f);

    public static float ComputeLiveRcs(bool anyBayOpen, bool sternOpen, bool gearDown, float sweepFrac)
    {
        float rcs = RcsClean * (1f - (1f - RcsSweptFactor) * Clamp01(sweepFrac));
        if (anyBayOpen) rcs += RcsBayOpenDelta;
        if (sternOpen) rcs += RcsSternOpenDelta;
        if (gearDown) rcs += RcsGearDownDelta;
        return rcs;
    }

    public static bool CanSleepInnerEngines(
        float speedMs, float altitudeM, float throttle, bool gearDeployed, bool anyArmOrLineOut) =>
        !gearDeployed && !anyArmOrLineOut &&
        altitudeM >= SleepMinAltM &&
        speedMs >= SleepMinSpeedMs && speedMs <= SleepMaxSpeedMs &&
        throttle <= SleepMaxThrottle;

    public static float ShutterScaleX(float shutters01) =>
        1f + (1f / ShutterFoldScale - 1f) * Clamp01(shutters01);

    public static float HoodScaleY(float hood01, Sb91FighterKind kind)
    {
        float sill = kind == Sb91FighterKind.Fs20 ? Fs20CanopySillM : Fs12CanopySillM;
        float full = (HoodTopZ - (BellyZ - 0.05f + sill)) / (HoodTopZ - (BellyZ - 0.05f + Fs12CanopySillM));
        return 1f + (full / HoodFoldScale - 1f) * Clamp01(hood01);
    }

    public static float HoodForeShiftGenX(Sb91FighterKind kind)
    {
        if (kind == Sb91FighterKind.Fs12) return 0f;
        float atFs12 = -Fs12HookM + Fs12CanopyMidX;
        float atFs20 = -Fs20HookM + Fs20CanopyMidX;
        return atFs20 - atFs12;
    }

    /// <summary>
    /// Arm wrist position in generator (x_aft, z_up) coordinates, matching sb91_pose.py pose_arm().
    /// </summary>
    public static void ArmWristGen(int bayIndex, float armT, Sb91FighterKind kind, out float wristX, out float wristZ)
    {
        float bayX = bayIndex == 0 ? BayFrontX : BayRearX;
        float shX = bayX + ShoulderBayX;
        float spine = kind == Sb91FighterKind.Fs20 ? Fs20SpineM : Fs12SpineM;
        float t = Clamp01(armT);
        float w0x = shX + 0.02f;
        float w0z = BellyZ - 0.05f + spine + FootM;
        float fwdPhase = Clamp01((t - 0.45f) / 0.55f);
        wristX = w0x - CatchOffsetX * (float)Math.Pow(fwdPhase, 1.3);
        wristZ = w0z - CatchDropZ * t;
    }

    /// <summary>
    /// Exact two-link arm elbow in generator (x_aft, z_up), always bending toward the nose (smaller x_aft).
    /// Matches sb91_bays.py elbow().
    /// </summary>
    public static void ArmElbowGen(float shX, float shZ, float wX, float wZ, out float eX, out float eZ)
    {
        float a = UpperArmM;
        float b = ForeArmM;
        float dx = wX - shX;
        float dz = wZ - shZ;
        float rawLen = (float)Math.Sqrt(dx * dx + dz * dz);
        float len = Math.Max(1e-4f, Math.Min(rawLen, a + b - 1e-4f));
        float cosK = Clamp((a * a + len * len - b * b) / (2f * a * len), -1f, 1f);
        float sinK = (float)Math.Sqrt(Math.Max(0f, 1f - cosK * cosK));
        float ux = dx / len;
        float uz = dz / len;
        float fx = uz;
        float fz = -ux;
        if (fx > 0f) { fx = -fx; fz = -fz; }
        eX = shX + a * (ux * cosK + fx * sinK);
        eZ = shZ + a * (uz * cosK + fz * sinK);
    }

    /// <summary>
    /// Shoulder jack (A) and elbow jack (B) anchor points in generator (x_aft, z_up), matching sb91_bays.py JACKS().
    /// </summary>
    public static void ArmJacksGen(
        float shX, float shZ, float eX, float eZ, float wX, float wZ,
        out float a0x, out float a0z, out float a1x, out float a1z,
        out float b0x, out float b0z, out float b1x, out float b1z)
    {
        Unit2(eX - shX, eZ - shZ, out float ux, out float uz);
        Unit2(wX - eX, wZ - eZ, out float vx, out float vz);
        // side_of(u) = (u_z, -u_x)
        float sux = uz, suz = -ux;
        float svx = vz, svz = -vx;

        a0x = shX - JackAForwardM;
        a0z = JackAZ;
        a1x = shX + ux * JackAAlongUpperM + sux * JackAOffsetM;
        a1z = shZ + uz * JackAAlongUpperM + suz * JackAOffsetM;

        b0x = eX - ux * JackBBackFromElbowM + sux * JackBOverUpperM;
        b0z = eZ - uz * JackBBackFromElbowM + suz * JackBOverUpperM;
        b1x = eX - vx * JackBBackForeM - svx * JackBEarForeM;
        b1z = eZ - vz * JackBBackForeM - svz * JackBEarForeM;
    }

    /// <summary>
    /// Contour belly-door finger scale and outboard shift (matching sb91_pose.py finger_place() + fingers()).
    /// </summary>
    public static void FingerPlacement(
        int bayIndex, int fingerIndex, float doors01, Sb91FighterKind? aboardKind,
        out float scaleAcross, out float shiftOutboardM, out float liftUpM)
    {
        float step = BayLengthM / FingerCount;
        float d0 = fingerIndex * step + (fingerIndex == 0 ? 0.062f : 0.014f);
        float d1 = (fingerIndex + 1) * step - (fingerIndex < FingerCount - 1 ? 0.014f : 0.012f);
        float h = Math.Max(BayHalfWidth(d0), BayHalfWidth(d1)) - 0.012f;
        for (int k = 0; k < BayOutlineX.Length; k++)
            if (BayOutlineX[k] > d0 + 0.02f && BayOutlineX[k] < d1 - 0.02f)
                h = Math.Max(h, BayOutlineY[k] - 0.012f);
        h = Math.Max(0.25f, h);

        float shut = 0f;
        if (aboardKind.HasValue)
        {
            Sb91FighterKind kind = aboardKind.Value;
            float hook = kind == Sb91FighterKind.Fs20 ? Fs20HookM : Fs12HookM;
            float nose = ShoulderBayX - hook;
            for (int k = 0; k <= 8; k++)
            {
                float fx = d0 + (d1 - d0) * (k / 8f) - nose;
                shut = Math.Max(shut, FighterHalfWidth(kind, fx));
            }
            shut = shut > 0f ? Math.Min(shut + 0.05f, h + 0.02f) : 0f;
        }

        float bayX = bayIndex == 0 ? BayFrontX : BayRearX;
        float r0 = Interp(bayX + d0, BellyRoomX, BellyRoomY);
        float rm = Interp(bayX + (d0 + d1) * 0.5f, BellyRoomX, BellyRoomY);
        float r1 = Interp(bayX + d1, BellyRoomX, BellyRoomY);
        float room = Math.Min(r0, Math.Min(rm, r1)) + 0.10f;

        float inner = shut + (h + 0.03f - shut) * Clamp01(doors01);
        float far = Math.Min(room, h + 0.56f * h);
        float kFrac = Clamp01(inner / h);
        float outer = h + Math.Max(far - h, 0.10f) * (float)Math.Pow(kFrac, 1.5);
        outer = Math.Max(outer, inner + 0.05f);

        scaleAcross = (outer - inner) / h;
        shiftOutboardM = outer - h;
        liftUpM = 0.022f * Math.Min(1f, inner / 0.30f);
    }

    /// <summary>
    /// Stern recovery basket offset from stowed position in generator (dx_aft, dy_stbd, dz_up), matching sb91_moves.py basket_out().
    /// </summary>
    public static void SternBasketOffsetGen(float reel01, out float dx, out float dz)
    {
        float t = Clamp01(reel01);
        float flapRad = SternFlapDeg * (float)(Math.PI / 180.0);
        float droopRad = SternLineDroopDeg * (float)(Math.PI / 180.0);

        float overX = SternX1 + SternFlapLenM * (float)Math.Cos(flapRad);
        float overZ = SternZ0 - SternFlapLenM * (float)Math.Sin(flapRad) + 0.30f;
        float endX = overX + SternLineLengthM * (float)Math.Cos(droopRad);
        float endZ = overZ - SternLineLengthM * (float)Math.Sin(droopRad);

        float p0x = BasketStowX, p0z = BasketStowZ;
        float p1x = SternX1 - 1.5f, p1z = 5.35f;
        float p2x = overX, p2z = overZ + 0.55f;
        float p3x = endX, p3z = endZ;

        float s1 = Dist2(p0x, p0z, p1x, p1z);
        float s2 = s1 + Dist2(p1x, p1z, p2x, p2z);
        float s3 = s2 + Dist2(p2x, p2z, p3x, p3z);
        float d = t * s3;

        float x, z;
        if (d <= s1)
        {
            float u = s1 > 1e-5f ? d / s1 : 0f;
            x = p0x + (p1x - p0x) * u;
            z = p0z + (p1z - p0z) * u;
        }
        else if (d <= s2)
        {
            float u = (s2 - s1) > 1e-5f ? (d - s1) / (s2 - s1) : 0f;
            x = p1x + (p2x - p1x) * u;
            z = p1z + (p2z - p1z) * u;
        }
        else
        {
            float u = (s3 - s2) > 1e-5f ? (d - s2) / (s3 - s2) : 0f;
            x = p2x + (p3x - p2x) * u;
            z = p2z + (p3z - p2z) * u;
        }

        dx = x - BasketStowX;
        dz = z - BasketStowZ;
    }

    public static void GearStages(float gear01, out float doors01, out float leg01)
    {
        float g = Clamp01(gear01);
        doors01 = Math.Min(1f, g / 0.30f);
        leg01 = Clamp01((g - 0.30f) / 0.70f);
    }

    public static bool IsInsideCatchBox(float dx, float dy, float dz, float relSpeedMs) =>
        Math.Abs(dx) <= CatchBoxHalfM &&
        Math.Abs(dy) <= CatchBoxHalfM &&
        Math.Abs(dz) <= CatchBoxHalfM &&
        relSpeedMs <= CatchMaxRelSpeedMs;

    public static bool IsCatchSpeedSafe(float forwardSpeedMs) =>
        forwardSpeedMs >= CatchSpeedMinMs && forwardSpeedMs <= CatchSpeedMaxMs;

    public static float NoseSteerLockDeg(float groundSpeedMs) =>
        Cb43Domain.NoseSteerLockDeg(groundSpeedMs, NoseSteerMaxDeg, WheelbaseM);

    public static Sb91LaserState StepDefenseLaser(
        float charge01, bool overheated, bool enabled, bool hasThreat, bool powered, float dt)
    {
        float q = Clamp01(charge01);
        if (!powered || !enabled)
        {
            q = Clamp01(q + LaserCoolPerSec * dt);
            bool hot = overheated && q < LaserRecoveryCharge;
            return new Sb91LaserState(q, hot, false, !powered ? "LASER OFF" : "LASER STBY");
        }

        if (overheated)
        {
            q = Clamp01(q + LaserCoolPerSec * dt);
            bool stillHot = q < LaserRecoveryCharge;
            return new Sb91LaserState(q, stillHot, false, stillHot ? "LASER COOL" : "LASER RDY");
        }

        if (hasThreat && q > 0.01f)
        {
            q = Clamp01(q - LaserDrainPerSec * dt);
            bool tripped = q <= 0.01f;
            return new Sb91LaserState(q, tripped, !tripped, tripped ? "LASER COOL" : "LASER ENG");
        }

        q = Clamp01(q + LaserCoolPerSec * dt);
        return new Sb91LaserState(q, false, false, "LASER RDY");
    }

    public static float FighterHalfWidth(Sb91FighterKind kind, float xFromNose)
    {
        float[] xs = kind == Sb91FighterKind.Fs20 ? Fs20ShapeX : Fs12ShapeX;
        float[] ws = kind == Sb91FighterKind.Fs20 ? Fs20ShapeW : Fs12ShapeW;
        if (xFromNose < 0f || xFromNose > xs[xs.Length - 1]) return 0f;
        return Interp(xFromNose, xs, ws);
    }

    private static float BayHalfWidth(float d) => Interp(d, BayOutlineX, BayOutlineY);

    private static float Interp(float x, float[] xs, float[] ys)
    {
        if (x <= xs[0]) return ys[0];
        int last = xs.Length - 1;
        if (x >= xs[last]) return ys[last];
        for (int i = 0; i < last; i++)
        {
            if (x <= xs[i + 1])
            {
                float span = xs[i + 1] - xs[i];
                float t = span > 1e-6f ? (x - xs[i]) / span : 0f;
                return ys[i] + (ys[i + 1] - ys[i]) * t;
            }
        }
        return ys[last];
    }

    private static void Unit2(float x, float z, out float ux, out float uz)
    {
        float len = (float)Math.Sqrt(x * x + z * z);
        if (len < 1e-6f) { ux = 1f; uz = 0f; return; }
        ux = x / len;
        uz = z / len;
    }

    private static float Dist2(float ax, float az, float bx, float bz)
    {
        float dx = bx - ax, dz = bz - az;
        return (float)Math.Sqrt(dx * dx + dz * dz);
    }

    private static float Clamp01(float v) => v <= 0f ? 0f : v >= 1f ? 1f : v;
    private static float Clamp(float v, float lo, float hi) => v <= lo ? lo : v >= hi ? hi : v;
}
