using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Airframes.Domain;

internal enum Hx42LiveryKind : byte
{
    Bdf = 0,
    Pala = 1,
}

internal enum Hx42StreamMode : byte
{
    EcoThreeStream = 0,
    DrySupercruise = 1,
    ReheatAfterburner = 2,
}

internal enum Hx42CoffinFeedState : byte
{
    Normal = 0,
    Degraded = 1,
    OpticalFallback = 2,
}

internal enum Hx42CockpitMood : byte
{
    StealthCyan = 0,
    PlasmaViolet = 1,
    CombatRuby = 2,
}

internal enum Hx42CoilgunGuidanceMode : byte
{
    Ballistic = 0,
    BeamRide = 1,
    ProNavFlak = 2,
    ProNavAp = 3,
}

internal readonly struct Hx42CoilgunSteerResult
{
    public readonly float Vx;
    public readonly float Vy;
    public readonly float Vz;
    public readonly float TurnDeltaDeg;
    public readonly float TotalTurnDeg;
    public readonly Hx42CoilgunGuidanceMode Mode;

    public Hx42CoilgunSteerResult(
        float vx,
        float vy,
        float vz,
        float turnDeltaDeg,
        float totalTurnDeg,
        Hx42CoilgunGuidanceMode mode)
    {
        Vx = vx;
        Vy = vy;
        Vz = vz;
        TurnDeltaDeg = turnDeltaDeg;
        TotalTurnDeg = totalTurnDeg;
        Mode = mode;
    }
}

internal readonly struct Hx42CoilgunFuzeResult
{
    public readonly bool DetonateFlak;
    public readonly bool ArmorPiercingMode;
    public readonly float ProximityScale01;

    public Hx42CoilgunFuzeResult(bool detonateFlak, bool armorPiercingMode, float proximityScale01)
    {
        DetonateFlak = detonateFlak;
        ArmorPiercingMode = armorPiercingMode;
        ProximityScale01 = proximityScale01;
    }
}

internal readonly struct Hx42SplitCanopyPose
{
    public readonly float BrowPitchDeg;
    public readonly float WingRollDeg;
    public readonly float BrowSlideFwdM;
    public readonly float BrowSlideUpM;

    public Hx42SplitCanopyPose(float browPitchDeg, float wingRollDeg, float browSlideFwdM, float browSlideUpM)
    {
        BrowPitchDeg = browPitchDeg;
        WingRollDeg = wingRollDeg;
        BrowSlideFwdM = browSlideFwdM;
        BrowSlideUpM = browSlideUpM;
    }
}

internal readonly struct Hx42ShieldLaserState
{
    public readonly float Charge01;
    public readonly bool Firing;
    public readonly bool Overheated;
    public readonly string StatusLabel;

    public Hx42ShieldLaserState(float charge01, bool firing, bool overheated, string statusLabel)
    {
        Charge01 = charge01;
        Firing = firing;
        Overheated = overheated;
        StatusLabel = statusLabel;
    }
}

internal readonly struct Hx42AdaptivePropulsionState
{
    public readonly Hx42StreamMode Mode;
    public readonly bool AfterburnerActive;
    public readonly float DryFuelScale;
    public readonly float DryIrScale;
    public readonly string ModeLabel;

    public Hx42AdaptivePropulsionState(
        Hx42StreamMode mode,
        bool afterburnerActive,
        float dryFuelScale,
        float dryIrScale,
        string modeLabel)
    {
        Mode = mode;
        AfterburnerActive = afterburnerActive;
        DryFuelScale = dryFuelScale;
        DryIrScale = dryIrScale;
        ModeLabel = modeLabel;
    }
}

internal readonly struct Hx42StrakeClampState
{
    public readonly bool Clamped;
    public readonly bool Severe;
    public readonly float VmoMps;
    public readonly float GLimit;
    public readonly string StatusText;

    public Hx42StrakeClampState(bool clamped, bool severe, float vmoMps, float gLimit, string statusText)
    {
        Clamped = clamped;
        Severe = severe;
        VmoMps = vmoMps;
        GLimit = gLimit;
        StatusText = statusText;
    }
}

internal readonly struct Hx42TvcDeflection
{
    public readonly float PitchDeg;
    public readonly float YawDeg;

    public Hx42TvcDeflection(float pitchDeg, float yawDeg)
    {
        PitchDeg = pitchDeg;
        YawDeg = yawDeg;
    }
}

internal readonly struct Hx42HerbstSolution
{
    public readonly bool OverrideActive;
    public readonly bool InPostStall;
    public readonly float EffectiveAlphaLimiterDeg;
    public readonly float EffectiveAlphaStrength;
    public readonly float EffectiveGLimit;
    public readonly float PitchAuthorityScale;
    public readonly float ShapedPitchInput;
    public readonly float InducedDragDecelMps2;
    public readonly float VortexLiftBoost01;
    public readonly float HerbstYawTorqueScale;
    public readonly float HerbstPitchTorqueScale;

    public Hx42HerbstSolution(
        bool overrideActive,
        bool inPostStall,
        float effectiveAlphaLimiterDeg,
        float effectiveAlphaStrength,
        float effectiveGLimit,
        float pitchAuthorityScale,
        float shapedPitchInput,
        float inducedDragDecelMps2,
        float vortexLiftBoost01,
        float herbstYawTorqueScale,
        float herbstPitchTorqueScale)
    {
        OverrideActive = overrideActive;
        InPostStall = inPostStall;
        EffectiveAlphaLimiterDeg = effectiveAlphaLimiterDeg;
        EffectiveAlphaStrength = effectiveAlphaStrength;
        EffectiveGLimit = effectiveGLimit;
        PitchAuthorityScale = pitchAuthorityScale;
        ShapedPitchInput = shapedPitchInput;
        InducedDragDecelMps2 = inducedDragDecelMps2;
        VortexLiftBoost01 = vortexLiftBoost01;
        HerbstYawTorqueScale = herbstYawTorqueScale;
        HerbstPitchTorqueScale = herbstPitchTorqueScale;
    }
}

internal readonly struct Hx42EwJamState
{
    public readonly float Jam01;
    public readonly float HoldTimer;
    public readonly Hx42CoffinFeedState FeedState;
    public readonly string StatusLabel;

    public Hx42EwJamState(float jam01, float holdTimer, Hx42CoffinFeedState feedState, string statusLabel)
    {
        Jam01 = jam01;
        HoldTimer = holdTimer;
        FeedState = feedState;
        StatusLabel = statusLabel;
    }
}

/// <summary>
/// Pure rules and figures of the HX-42 Lingfeng fighter: masses, parts, engines, Herbst post-stall turns, thrust vectoring,
/// strake damage, jammed COFFIN view, laser and coilgun guidance.
/// </summary>
internal static class Hx42Domain
{
    // Identity & AssetStore contract (matches aircraft/hx42/aircraft.toml & HX42Author)
    public const string JsonKey = "BS_HX42Lingfeng";
    public const string Code = "HX-42";
    public const string UnitName = "HX-42 Lingfeng";
    public const string Subsystem = "hx42";
    public const string DonorKey = "Multirole1";
    public const int PrefabHash = 0x42534858; // 'BSHX'
    public const string BundleName = "BoscaliSummer.HX42Lingfeng.hx42-lingfeng.bundle";
    public const string MapIconAsset = "BoscaliSummer.HX42Lingfeng.MapIcon";
    public const string StoresProfileAsset = "BoscaliSummer.HX42Lingfeng.StoresProfile";
    public const string AirframeDiagramAsset = "BoscaliSummer.HX42Lingfeng.AirframeDiagram";
    public const string AirframePrefabName = "BS_HX42Lingfeng";
    public const string GunMountJsonKey = "BS_HX42_Gun30mm_ETC";

    // Principal geometry & masses (Rev 5 spec.json)
    public const float LengthM = 20.40f;
    public const float SpanM = 15.80f;
    public const float HeightM = 3.07f;
    public const float WingAreaM2 = 60.5f;
    public const float CleanDragAreaM2 = 0.75f;
    public const float SpawnOffsetY = 1.81f;

    public const float EmptyMassKg = 12800f;
    public const float OewKg = 13120f;
    public const float FuelInternalKg = 7300f;
    public const float CombatHalfFuelMassKg = 18312f;
    public const float MtowKg = 28500f;
    public const float MlwKg = 19800f;

    public const float ValueCredits = 215f;
    public const float ArmorTier = 1.0f;
    public const int SupplyLimit = 1;
    public const float AircraftGLimit = 12.5f;
    // Vanilla GLOC bloodPumpRate is 0.28f (7.0 G sustained); 48 deg reclined COFFIN liquid-breathing/anti-G capsule sustains +12.5 G cornering.
    public const float ReclinedSeatBloodPumpRate = 0.48f;

    // Twin WS-24C compact 3-stream adaptive turbofans
    public const float DryThrustPerEngineKn = 122f;
    public const float AbThrustPerEngineKn = 178f;
    public const float AfterburnerDeltaKn = AbThrustPerEngineKn - DryThrustPerEngineKn; // 56 kN per engine
    public const float TotalDryThrustKn = 2f * DryThrustPerEngineKn; // 244 kN -> 1.36 T/W at 18.31 t
    public const float TotalAbThrustKn = 2f * AbThrustPerEngineKn;   // 356 kN -> 1.98 T/W at 18.31 t
    public const float DrySupercruiseThrottleMax = 0.85f;
    public const float EcoStreamThrottleMax = 0.72f;
    public const float EcoStreamMaxMach = 0.95f;
    public const float SeaLevelVmoMps = 427f;     // 830 kt
    public const float MaxAirspeedMps = 720f;     // covers Mach 2.35 at FL450 (~693 m/s)

    // Max-agility 3D flat serrated TVC & expanded aerodynamic control envelopes (Block IV Apex Predator)
    public const float TvcMaxPitchDeg = 28f;
    public const float TvcMaxYawDeg = 20f;
    public const float TvcDiffRollDeg = 12f;
    public const float TvcMaxAirspeedMps = 760f;
    public const int CannonAmmoRounds = 360;

    // Twin Conformal 35mm EM-42 «Tempest» Steerable Airburst Electromagnetic Coilguns (720 RPM twin combined)
    public const float CoilgunFireRatePerBarrelRpm = 360f;
    public const float CoilgunMuzzleVelocityMps = 1950f;
    public const float CoilgunMassPerRoundKg = 0.72f;
    public const float CoilgunDragCoef = 0.045f;
    public const float CoilgunGravMult = 0.65f;
    public const float CoilgunPierceDamage = 78f;
    public const float CoilgunFlakBlastDamage = 18.5f;
    public const float CoilgunShrapnelPeakDamage = 44f;
    public const float CoilgunMaxLateralG = 28f;
    public const float CoilgunBeamRideMaxG = 14f;
    public const float CoilgunMaxTurnDeg = 16f;
    public const float CoilgunBeamRideMaxDeg = 6f;
    public const float CoilgunAutoAcquireDeg = 14f;
    public const float CoilgunAutoAcquireRangeM = 2800f;
    public const float CoilgunFlakSafeArmDistM = 65f;
    public const float CoilgunFlakTriggerRadiusM = 22f;
    public const float CoilgunFlakGuaranteedRadiusM = 9.5f;
    public const float CoilgunFlakMaxArmorTier = 2.0f;
    public const float CoilgunShutterOpenDeg = 68f;

    public const float VortexVaneOpenAoaDeg = 14f;
    public const float VortexVaneMaxDeg = 42f;
    public const float VortexLiftBoostMax = 0.62f;
    public const float LeFlapMaxDeg = 30f;
    public const float FlaperonMaxDeg = 28f;
    public const float DragRudderMaxSplitDeg = 58f;
    // The game multiplies this by the opening in degrees: one open rudder pulls 0.44 rho v2, not enough to tear the wing off.
    public const float DragRudderSplitDrag = .44f / DragRudderMaxSplitDeg;
    public const float TaileronMaxDeg = 34f;
    public const float CantedRudderMaxDeg = 28f;
    public const float CantedRudderAirbrakeToeDeg = 24f;
    public const float VentralFinFoldDeg = -90f; // modeled vertical -Y at identity; Euler(0,0,-90) folds flat to port -X
    public const float CanopyOpenDeg = -42f;
    public const float CanopyWingOpenDeg = 84f;   // 3-piece split-butterfly gull-wing petals sweep ±84 deg outward/upward
    public const float CanopyBrowOpenDeg = 32f;   // Forward armored optical brow tilts +32 deg forward/upward on rails
    public const float CanopyBrowSlideFwdM = 0.032f;
    public const float CanopyBrowSlideUpM = 0.012f;
    public const float BayMainOpenDeg = 95f;
    public const float BaySideOpenDeg = 85f;
    public const float BayMaxOpenMach = 1.60f;
    public const float CarefreeAoaLimitDeg = 44f;
    public const float HerbstMaxAoaDeg = 95f;
    public const float PostStallSoftWallDeg = 102f;

    // AFRL SHiELD (LANCE + STRAFE) 150 kW directed-energy self-defense laser powered by WS-24C MHD bypass
    public const float ShieldMaxRangeM = 2200f;
    public const float ShieldMinFireCharge01 = 0.28f;
    public const float ShieldDrainPerSec = 0.42f;
    public const float ShieldRechargePerSec = 0.16f;
    public const float ShieldFireDamagePerSec = 135f;
    public const float ShieldBlastDamagePerSec = 42f;

    // Dynamic VLO RCS (additive over base 0.0008 via Unit.ModifyRCS)
    public const float RcsClean = 0.0008f;
    public const float RcsBayOrVaneOpen = 0.0120f;
    public const float RcsBayOrVaneDelta = RcsBayOrVaneOpen - RcsClean;        // +0.0112
    public const float RcsExternalPylons = 0.0250f;
    public const float RcsExternalPylonsDelta = RcsExternalPylons - RcsClean;  // +0.0242

    // Strake damage aeroelastic clamp (FSW wash-in safety)
    public const float StrakeDamageThresholdHp = 65f;
    public const float StrakeSingleDamagedVmoMps = 340f;
    public const float StrakeSevereVmoMps = 270f;
    public const float StrakeSingleDamagedGLimit = 7.5f;
    public const float StrakeSevereGLimit = 5.5f;

    // COFFIN synthetic vision EW jamming interference
    public const float EwJamGainPerAmount = 0.42f;
    public const float EwJamHoldSeconds = 0.65f;
    public const float EwJamDecayPerSecond = 0.45f;
    public const float EwDegradedThreshold = 0.15f;
    public const float EwOpticalFallbackThreshold = 0.58f;

    internal readonly struct PartSpec
    {
        public readonly string Name;
        public readonly string ParentName;
        public readonly float MassKg;
        public readonly float WingAreaM2;
        public readonly float DragAreaM2;
        public readonly bool Critical;
        public readonly float ArmorThicknessMm;
        public readonly float BlastResistance;
        public readonly float PierceResistance;

        public PartSpec(
            string name,
            string parentName,
            float massKg,
            float wingAreaM2,
            float dragAreaM2,
            bool critical,
            float armorThicknessMm = 0f,
            float blastResistance = 1.0f,
            float pierceResistance = 1.0f)
        {
            Name = name;
            ParentName = parentName;
            MassKg = massKg;
            WingAreaM2 = wingAreaM2;
            DragAreaM2 = dragAreaM2;
            Critical = critical;
            ArmorThicknessMm = armorThicknessMm;
            BlastResistance = blastResistance;
            PierceResistance = pierceResistance;
        }
    }

    internal readonly struct TankSpec
    {
        public readonly string Name;
        public readonly float CapacityKg;
        public readonly float StationX;

        public TankSpec(string name, float capacityKg, float stationX)
        {
            Name = name;
            CapacityKg = capacityKg;
            StationX = stationX;
        }
    }

    internal readonly struct GearSpec
    {
        public readonly float WheelRadius;
        public readonly float LoadShare;
        public readonly float Travel;
        public readonly float SpringRate;
        public readonly float DampingRate;
        public readonly float MaxCompression;
        public readonly float ContactArea;
        public readonly float FoldDegrees;
        public readonly float FoldLift;
        public readonly float FoldShift;
        public readonly float FoldTuck;
        public readonly float SwivelDegrees;

        public GearSpec(
            float wheelRadius,
            float loadShare,
            float travel,
            float springRate,
            float dampingRate,
            float maxCompression,
            float contactArea,
            float foldDegrees,
            float foldLift,
            float foldShift,
            float foldTuck,
            float swivelDegrees)
        {
            WheelRadius = wheelRadius;
            LoadShare = loadShare;
            Travel = travel;
            SpringRate = springRate;
            DampingRate = dampingRate;
            MaxCompression = maxCompression;
            ContactArea = contactArea;
            FoldDegrees = foldDegrees;
            FoldLift = foldLift;
            FoldShift = foldShift;
            FoldTuck = foldTuck;
            SwivelDegrees = swivelDegrees;
        }
    }

    // 25 exterior AeroParts summing strictly to 12,800 kg empty mass and 0.75 m² clean drag area.
    // Structural mass is tightly centralized near CG (titanium carry-through core & inboard wing saddles)
    // with featherweight carbon-BMI outer FSW wings, radome, tailerons, dorsal booms & canted rudders for minimal Ixx/Iyy/Izz.
    public static readonly PartSpec[] ExteriorParts =
    {
        new PartSpec("BS_HX42_Fuselage_Mid", null, 3435f, 2.60f, 0.180f, critical: true),
        new PartSpec("BS_HX42_Fuselage_Cockpit", "BS_HX42_Fuselage_Mid", 1540f, 0.90f, 0.060f, critical: true, armorThicknessMm: 18f, blastResistance: 2.2f, pierceResistance: 2.1f),
        new PartSpec("BS_HX42_Fuselage_Radome", "BS_HX42_Fuselage_Cockpit", 180f, 0.30f, 0.040f, critical: false),
        new PartSpec("BS_HX42_Fuselage_Aft", "BS_HX42_Fuselage_Mid", 1360f, 1.40f, 0.070f, critical: true),
        new PartSpec("BS_HX42_Strake_L", "BS_HX42_Fuselage_Mid", 195f, 3.40f, 0.030f, critical: false),
        new PartSpec("BS_HX42_Strake_R", "BS_HX42_Fuselage_Mid", 195f, 3.40f, 0.030f, critical: false),
        new PartSpec("BS_HX42_Intake_L", "BS_HX42_Fuselage_Mid", 210f, 0.50f, 0.030f, critical: false),
        new PartSpec("BS_HX42_Intake_R", "BS_HX42_Fuselage_Mid", 210f, 0.50f, 0.030f, critical: false),
        new PartSpec("BS_HX42_WingSaddle_L", "BS_HX42_Fuselage_Mid", 880f, 11.80f, 0.035f, critical: true),
        new PartSpec("BS_HX42_WingSaddle_R", "BS_HX42_Fuselage_Mid", 880f, 11.80f, 0.035f, critical: true),
        new PartSpec("BS_HX42_DorsalPod_L", "BS_HX42_WingSaddle_L", 240f, 0.40f, 0.020f, critical: false),
        new PartSpec("BS_HX42_DorsalPod_R", "BS_HX42_WingSaddle_R", 240f, 0.40f, 0.020f, critical: false),
        new PartSpec("BS_HX42_Rudder_L", "BS_HX42_DorsalPod_L", 30f, 0.85f, 0.005f, critical: false),
        new PartSpec("BS_HX42_Rudder_R", "BS_HX42_DorsalPod_R", 30f, 0.85f, 0.005f, critical: false),
        new PartSpec("BS_HX42_WingOuter_L", "BS_HX42_WingSaddle_L", 265f, 9.20f, 0.030f, critical: false),
        new PartSpec("BS_HX42_WingOuter_R", "BS_HX42_WingSaddle_R", 265f, 9.20f, 0.030f, critical: false),
        new PartSpec("BS_HX42_Flaperon_L", "BS_HX42_WingOuter_L", 45f, 1.40f, 0.010f, critical: false),
        new PartSpec("BS_HX42_Flaperon_R", "BS_HX42_WingOuter_R", 45f, 1.40f, 0.010f, critical: false),
        new PartSpec("BS_HX42_DragRudder_L", "BS_HX42_WingOuter_L", 35f, 0.50f, 0.010f, critical: false),
        new PartSpec("BS_HX42_DragRudder_R", "BS_HX42_WingOuter_R", 35f, 0.50f, 0.010f, critical: false),
        new PartSpec("BS_HX42_Engine_L", "BS_HX42_Fuselage_Aft", 1090f, 0.45f, 0.015f, critical: true, armorThicknessMm: 10f, blastResistance: 1.5f, pierceResistance: 1.4f),
        new PartSpec("BS_HX42_Engine_R", "BS_HX42_Fuselage_Aft", 1090f, 0.45f, 0.015f, critical: true, armorThicknessMm: 10f, blastResistance: 1.5f, pierceResistance: 1.4f),
        new PartSpec("BS_HX42_Taileron_L", "BS_HX42_Fuselage_Aft", 105f, 5.95f, 0.010f, critical: false),
        new PartSpec("BS_HX42_Taileron_R", "BS_HX42_Fuselage_Aft", 105f, 5.95f, 0.010f, critical: false),
        new PartSpec("BS_HX42_VentralFin", "BS_HX42_Fuselage_Aft", 95f, 3.10f, 0.010f, critical: false),
    };

    // Rev 5 fuel scheduling (7,300 kg internal across 4 groups)
    public static readonly TankSpec[] FuelTankGroups =
    {
        new TankSpec("Tank_ForwardTrim", 1350f, 8.30f),
        new TankSpec("Tank_CenterSaddle", 2350f, 12.15f),
        new TankSpec("Tank_WingBox", 1950f, 13.35f),
        new TankSpec("Tank_AftFuse", 1650f, 15.20f),
    };

    // Tricycle landing gear calibrated for 22.1 t combat T/O (15.7% nose load share on 9.65 m wheelbase)
    public const float GearTuneMassKg = 22100f;
    public const float GearWheelbaseM = 9.65f;
    public const float MainTrackM = 4.76f;
    public const float NoseGearLoadShare = 0.157f;
    public const float NoseSteerMaxDeg = 48f;

    internal static readonly GearSpec NoseGear = new GearSpec(
        wheelRadius: 0.25f,
        loadShare: NoseGearLoadShare,
        travel: 0.56f,
        springRate: 320000f,
        dampingRate: 28000f,
        maxCompression: 0.44f,
        contactArea: 0.075f,
        foldDegrees: 80f,
        foldLift: 0.148f,
        foldShift: 0.30f,
        foldTuck: 0f,
        swivelDegrees: 90f);

    internal static readonly GearSpec MainGear = new GearSpec(
        wheelRadius: 0.36f,
        loadShare: 0.5f * (1f - NoseGearLoadShare),
        travel: 0.68f,
        springRate: 860000f,
        dampingRate: 76000f,
        maxCompression: 0.54f,
        contactArea: 0.18f,
        foldDegrees: 90f,
        foldLift: 0.15f,
        foldShift: 0.03f,
        foldTuck: 0.12f,
        swivelDegrees: 0f);

    // One cycle of the gear, as parts of the game's own fold (0 down, 1 up): the inner main door opens, the leg swings, the doors shut.
    // The model is swept through the same functions (tools/hx42_openings.py, gear_pose): change both or neither.
    public const float GearCycleSeconds = 3.2f;
    public const float GearDoorShutDeg = 90f;
    public const float InnerDoorOpenDeg = 95f;

    public static float GearLegFold01(float fold) => Ease(0.10f, 0.82f, fold);

    public static float NoseSwivel01(float legFold) => Ease(0f, 0.70f, legFold);

    public static float GearDoorShut01(float fold) => Ease(0.86f, 1f, fold);

    /// <summary>The inner main door is shut on the ground and in flight, and open only while the wheel passes.</summary>
    public static float InnerDoorOpen01(float fold) => Ease(0f, 0.16f, fold) * (1f - Ease(0.81f, 0.93f, fold));

    private static float Ease(float from, float to, float t)
    {
        float k = (t - from) / (to - from);
        k = k <= 0f ? 0f : k >= 1f ? 1f : k;
        return k * k * (3f - 2f * k);
    }

    public static float DryThrustToWeight(float massKg) =>
        massKg > 1f ? (TotalDryThrustKn * 1000f) / (massKg * 9.80665f) : 0f;

    public static float AbThrustToWeight(float massKg) =>
        massKg > 1f ? (TotalAbThrustKn * 1000f) / (massKg * 9.80665f) : 0f;

    public static float EvaluateDynamicRcs(bool baysOpen, bool vanesOpen, bool externalPylonsLoaded)
    {
        float rcs = RcsClean;
        if (baysOpen || vanesOpen) rcs += RcsBayOrVaneDelta;
        if (externalPylonsLoaded) rcs += RcsExternalPylonsDelta;
        return rcs;
    }

    public static Hx42StrakeClampState EvaluateStrakeClamp(
        float leftHp,
        bool leftDetached,
        float rightHp,
        bool rightDetached)
    {
        bool leftBad = leftDetached || leftHp < StrakeDamageThresholdHp;
        bool rightBad = rightDetached || rightHp < StrakeDamageThresholdHp;
        if (!leftBad && !rightBad)
            return new Hx42StrakeClampState(false, false, SeaLevelVmoMps, AircraftGLimit, "STRAKES NOMINAL");

        bool severe = leftDetached || rightDetached || (leftBad && rightBad);
        if (severe)
            return new Hx42StrakeClampState(true, true, StrakeSevereVmoMps, StrakeSevereGLimit, "STRAKE LOSS: VMO 525KT / 5.5G CLAMP");

        return new Hx42StrakeClampState(true, false, StrakeSingleDamagedVmoMps, StrakeSingleDamagedGLimit, "STRAKE DMG: VMO 660KT / 7.5G CLAMP");
    }

    public static Hx42AdaptivePropulsionState EvaluateAdaptivePropulsion(float throttle01, float mach, float altitudeM)
    {
        float thr = Clamp01(Finite(throttle01) ? throttle01 : 0f);
        float m = Finite(mach) ? Math.Max(0f, mach) : 0f;
        float alt = Finite(altitudeM) ? Math.Max(0f, altitudeM) : 0f;

        if (thr > DrySupercruiseThrottleMax)
            return new Hx42AdaptivePropulsionState(Hx42StreamMode.ReheatAfterburner, true, 1.00f, 1.25f, "REHEAT AB");

        if (thr <= EcoStreamThrottleMax && m < EcoStreamMaxMach)
        {
            float altBonus = alt > 6000f ? 0.94f : 1.00f;
            return new Hx42AdaptivePropulsionState(Hx42StreamMode.EcoThreeStream, false, 0.72f * altBonus, 0.58f, "3-STRM ECO");
        }

        return new Hx42AdaptivePropulsionState(Hx42StreamMode.DrySupercruise, false, 0.88f, 0.76f, "SUPERCRUISE");
    }

    public static float EvaluateVortexVanesTarget(float absAoaDeg, bool gearDeployed, float mach, bool airborne)
    {
        float aoa = Finite(absAoaDeg) ? Math.Abs(absAoaDeg) : 0f;
        float m = Finite(mach) ? Math.Max(0f, mach) : 0f;
        if (m >= 1.0f && !gearDeployed) return 0f; // flush stealth seal in supersonic supercruise
        if (gearDeployed && !airborne) return 0f;
        if (gearDeployed && airborne) return 0.75f;
        if (!airborne) return 0f;
        if (aoa < VortexVaneOpenAoaDeg) return 0f;
        return Clamp01((aoa - VortexVaneOpenAoaDeg) / 12f);
    }

    public static float EvaluateLeFlapDeg(float absAoaDeg, float mach, bool gearDeployed)
    {
        float aoa = Finite(absAoaDeg) ? Math.Abs(absAoaDeg) : 0f;
        float m = Finite(mach) ? Math.Max(0f, mach) : 0f;
        if (gearDeployed) return LeFlapMaxDeg;
        if (m >= 1.0f) return 0f;
        float schedule = Clamp01((aoa - 6f) / 16f);
        float machFade = 1f - Clamp01((m - 0.82f) / 0.18f);
        return LeFlapMaxDeg * schedule * machFade;
    }

    // Stick deadzone without a step: nothing inside it, then from zero up to the full command at full stick.
    public static float ShapeStick(float cmd, float deadzone)
    {
        float c = Clamp(Finite(cmd) ? cmd : 0f, -1f, 1f);
        float over = Math.Abs(c) - deadzone;
        return over <= 0f ? 0f : Math.Sign(c) * over / (1f - deadzone);
    }

    public static float EvaluateCantedRudderToeInDeg(float throttle01, float brake01, bool airborne, float speedMps)
    {
        if (!airborne) return 0f;
        float spd = Finite(speedMps) ? Math.Max(0f, speedMps) : 0f;
        if (spd < 35f) return 0f;
        float thr = Clamp01(Finite(throttle01) ? throttle01 : 0f);
        float brk = Clamp01(Finite(brake01) ? brake01 : 0f);
        float amount = Math.Max(brk, thr <= 0.02f ? 1f : 0f);
        return CantedRudderAirbrakeToeDeg * amount;
    }

    // Ventral fin folds 90 deg flat to port when gear is deployed/extending (0 = folded, 1 = vertical deployed).
    public static float EvaluateVentralFinTarget(bool gearDeployed, float gearFoldAmount01)
    {
        float fold = Clamp01(Finite(gearFoldAmount01) ? gearFoldAmount01 : 0f);
        if (gearDeployed || fold < 0.35f) return 0f;
        return 1f;
    }

    public static Hx42TvcDeflection EvaluateTvcDeflection(
        float pitchCmd,
        float yawCmd,
        float rollCmd,
        float absAoaDeg,
        float speedMps,
        float radarAltM,
        bool isPort,
        bool herbstActive)
    {
        float p = Clamp(Finite(pitchCmd) ? pitchCmd : 0f, -1f, 1f);
        float y = Clamp(Finite(yawCmd) ? yawCmd : 0f, -1f, 1f);
        float r = Clamp(Finite(rollCmd) ? rollCmd : 0f, -1f, 1f);
        float aoa = Finite(absAoaDeg) ? Math.Abs(absAoaDeg) : 0f;
        float spd = Finite(speedMps) ? Math.Max(0f, speedMps) : 0f;
        float alt = Finite(radarAltM) ? Math.Max(0f, radarAltM) : 0f;

        if (spd > TvcMaxAirspeedMps) return new Hx42TvcDeflection(0f, 0f);

        float postStallBoost = herbstActive
            ? 1.0f + 0.45f * Clamp01((aoa - 14f) / 22f)
            : 1.0f + 0.22f * Clamp01((aoa - 14f) / 22f);

        // Nuclear Option polarity: pitch < 0 = nose UP -> vector nozzle thrust DOWN (+X pitch deflection).
        float diffRoll = (isPort ? -1f : 1f) * r * TvcDiffRollDeg * (herbstActive ? 1.25f : 1.0f);
        float pitchDeg = Clamp((-p * TvcMaxPitchDeg * postStallBoost) + diffRoll, -TvcMaxPitchDeg, TvcMaxPitchDeg);
        float yawDeg = alt < 3f
            ? 0f
            : Clamp(-y * TvcMaxYawDeg * postStallBoost, -TvcMaxYawDeg, TvcMaxYawDeg);
        return new Hx42TvcDeflection(pitchDeg, yawDeg);
    }

    public static Hx42HerbstSolution EvaluateHerbstFbw(
        float alphaDeg,
        float speedMps,
        float airDensityKgM3,
        float pitchInput,
        bool airborne,
        bool overrideRequested,
        bool strakeClamped,
        float strakeGLimit)
    {
        float alpha = Finite(alphaDeg) ? alphaDeg : 0f;
        float absAlpha = Math.Abs(alpha);
        float spd = Finite(speedMps) ? Math.Max(0f, speedMps) : 0f;
        float rho = Finite(airDensityKgM3) ? Math.Max(0f, airDensityKgM3) : 1.225f;
        float pIn = Clamp(Finite(pitchInput) ? pitchInput : 0f, -1f, 1f);

        float gLimit = strakeClamped ? Math.Min(AircraftGLimit, strakeGLimit) : AircraftGLimit;
        bool overrideActive = airborne && overrideRequested && !strakeClamped && spd < 360f;
        float alphaLimit = overrideActive ? HerbstMaxAoaDeg : (strakeClamped ? 22f : CarefreeAoaLimitDeg);
        float alphaStrength = overrideActive ? 0.03f : 0.07f;
        float pitchScale = overrideActive ? 1.65f : (strakeClamped ? 0.80f : 1.32f);

        float shapedPitch = pIn;
        float alphaSign = alpha >= 0f ? 1f : -1f;
        float pullSign = -alphaSign;

        if (overrideActive && absAlpha > HerbstMaxAoaDeg)
        {
            float wall01 = Clamp01((absAlpha - HerbstMaxAoaDeg) / (PostStallSoftWallDeg - HerbstMaxAoaDeg));
            if (shapedPitch * pullSign > 0f) shapedPitch *= 1f - wall01;
            shapedPitch += alphaSign * (0.72f * wall01);
        }
        else if (!overrideActive && airborne && absAlpha > alphaLimit)
        {
            // Automatic nose-down recovery bias when releasing Herbst or exceeding carefree AoA so the aircraft
            // never hangs in a deep flat stall (alphaSign > 0 => positive pitch command drives nose down).
            float over01 = Clamp01((absAlpha - alphaLimit) / 14f);
            if (shapedPitch * pullSign > 0f) shapedPitch *= 1f - over01;
            shapedPitch += alphaSign * (0.75f * over01);
        }

        // Honest post-stall induced drag energy bleed strictly above attached-vortex corner AoA (> 36 deg),
        // preserving full sustained 15k ft / SL corner turn energy while honestly bleeding speed in 50-90 deg Herbst turns.
        float dragDecel = 0f;
        if (airborne && spd > 28f && absAlpha > CarefreeAoaLimitDeg)
        {
            float excessRad = Clamp(absAlpha - CarefreeAoaLimitDeg, 0f, 65f) * (float)(Math.PI / 180.0);
            float s = (float)Math.Sin(excessRad);
            float q = 0.5f * rho * spd * spd;
            dragDecel = Math.Min(28f, 20f * (q / 17700f) * s * s);
        }

        // Active 5-louver strake + CRANE-AFC vortex lift boost across 14..70 deg AoA (when strakes are intact).
        float vortexBoost = 0f;
        if (airborne && !strakeClamped && absAlpha >= VortexVaneOpenAoaDeg)
        {
            float rampUp = Clamp01((absAlpha - VortexVaneOpenAoaDeg) / 12f);
            float taperHigh = 1f - 0.55f * Clamp01((absAlpha - 56f) / 32f);
            vortexBoost = VortexLiftBoostMax * rampUp * taperHigh;
        }

        float herbstYawScale = overrideActive && absAlpha > 20f
            ? Clamp01((absAlpha - 18f) / 28f)
            : 0f;

        float herbstPitchScale = overrideActive
            ? Clamp01((absAlpha - 10f) / 20f)
            : 0f;

        return new Hx42HerbstSolution(
            overrideActive,
            airborne && absAlpha > 30f,
            alphaLimit,
            alphaStrength,
            gLimit,
            pitchScale,
            Clamp(shapedPitch, -1f, 1f),
            dragDecel,
            vortexBoost,
            herbstYawScale,
            herbstPitchScale);
    }

    public static bool ResolveHerbstRequest(
        bool simOverride,
        bool isLocalControlled,
        bool canReadPilotInput,
        bool keyHeld,
        bool autoAssist,
        float pitchInput,
        float aoaDeg,
        float speedMps,
        bool airborne,
        bool netOverride)
    {
        if (simOverride) return true;
        if (!airborne) return false;
        if (!isLocalControlled) return netOverride;
        if (canReadPilotInput && keyHeld) return true;
        float absAoa = Finite(aoaDeg) ? Math.Abs(aoaDeg) : 0f;
        float spd = Finite(speedMps) ? Math.Max(0f, speedMps) : 0f;
        float pIn = Finite(pitchInput) ? pitchInput : 0f;
        if (autoAssist && pIn < -0.88f && absAoa > 20f && spd < 310f) return true;
        return false;
    }

    public static Hx42EwJamState StepEwJamming(float currentJam01, float holdTimer, float incomingJamAmount, float dt)
    {
        float jam = Clamp01(Finite(currentJam01) ? currentJam01 : 0f);
        float hold = Finite(holdTimer) ? Math.Max(0f, holdTimer) : 0f;
        float step = Finite(dt) ? Math.Max(0f, dt) : 0f;

        if (Finite(incomingJamAmount) && incomingJamAmount > 0.001f)
        {
            float target = Clamp01(incomingJamAmount * EwJamGainPerAmount);
            jam = Math.Max(jam, target);
            hold = EwJamHoldSeconds;
        }
        else if (hold > 0f)
        {
            hold = Math.Max(0f, hold - step);
        }
        else if (jam > 0f)
        {
            jam = Math.Max(0f, jam - EwJamDecayPerSecond * step);
        }

        Hx42CoffinFeedState feed = jam >= EwOpticalFallbackThreshold
            ? Hx42CoffinFeedState.OpticalFallback
            : jam >= EwDegradedThreshold
                ? Hx42CoffinFeedState.Degraded
                : Hx42CoffinFeedState.Normal;

        string label = feed switch
        {
            Hx42CoffinFeedState.OpticalFallback => "OPTICAL FALLBACK",
            Hx42CoffinFeedState.Degraded => "EW INTERFERENCE",
            _ => "XVS-4K LINK OK",
        };
        return new Hx42EwJamState(jam, hold, feed, label);
    }

    public static Hx42SplitCanopyPose EvaluateSplitCanopy(float open01)
    {
        float t = Clamp01(Finite(open01) ? open01 : 0f);
        float browT = Clamp01(t / 0.38f);
        float wingT = Clamp01((t - 0.18f) / 0.82f);
        // Smoothstep S-curve for pneumatic rail deceleration
        float bs = browT * browT * (3f - 2f * browT);
        float ws = wingT * wingT * (3f - 2f * wingT);
        return new Hx42SplitCanopyPose(
            browPitchDeg: CanopyBrowOpenDeg * bs,
            wingRollDeg: CanopyWingOpenDeg * ws,
            browSlideFwdM: CanopyBrowSlideFwdM * bs,
            browSlideUpM: CanopyBrowSlideUpM * bs);
    }

    public static float EvaluatePlasmaAfcIntensity(
        float absAoaDeg,
        float absRollRateDps,
        bool herbstActive,
        bool airborne,
        bool strakeClamped)
    {
        if (strakeClamped) return 0f;
        if (!airborne) return 0.08f; // idle dielectric standby shimmer
        float aoa = Finite(absAoaDeg) ? Math.Abs(absAoaDeg) : 0f;
        float roll = Finite(absRollRateDps) ? Math.Abs(absRollRateDps) : 0f;
        if (herbstActive) return 1.0f;
        float aoaFactor = Clamp01((aoa - 14f) / 24f);
        float rollFactor = Clamp01((roll - 110f) / 140f) * 0.72f;
        return Clamp01(Math.Max(0.10f, Math.Max(aoaFactor, rollFactor)));
    }

    public static Hx42ShieldLaserState StepShieldLaser(
        float currentCharge01,
        bool wasOverheated,
        bool threatInRange,
        float mhdPower01,
        float dt)
    {
        float charge = Clamp01(Finite(currentCharge01) ? currentCharge01 : 1f);
        float step = Finite(dt) ? Math.Max(0f, dt) : 0f;
        float mhd = Clamp01(Finite(mhdPower01) ? mhdPower01 : 0.6f);
        bool overheated = wasOverheated;

        if (overheated && charge >= ShieldMinFireCharge01)
            overheated = false;

        bool firing = threatInRange && !overheated && charge > 0.02f;
        if (firing)
        {
            charge = Clamp01(charge - ShieldDrainPerSec * step);
            if (charge <= 0.02f)
            {
                overheated = true;
                firing = false;
            }
        }
        else
        {
            float rechargeRate = ShieldRechargePerSec * (0.65f + 0.70f * mhd);
            charge = Clamp01(charge + rechargeRate * step);
            if (overheated && charge >= ShieldMinFireCharge01)
                overheated = false;
        }

        string label = firing ? "HEL FIRING" : overheated ? "CAP COOLING" : "SHIELD RDY";
        return new Hx42ShieldLaserState(charge, firing, overheated, label);
    }

    public static Hx42CockpitMood EvaluateCockpitMood(float jam01, bool shieldFiring, bool herbstActive, float plasmaAfc01)
    {
        float jam = Finite(jam01) ? Math.Max(0f, jam01) : 0f;
        if (shieldFiring || jam >= EwDegradedThreshold) return Hx42CockpitMood.CombatRuby;
        if (herbstActive || (Finite(plasmaAfc01) && plasmaAfc01 >= 0.40f)) return Hx42CockpitMood.PlasmaViolet;
        return Hx42CockpitMood.StealthCyan;
    }

    public static float NoseSteerLockDeg(float groundSpeed, float maxLockDeg)
    {
        float v = Finite(groundSpeed) ? Math.Max(0f, Math.Abs(groundSpeed)) : 0f;
        float max = Finite(maxLockDeg) ? Math.Max(0f, maxLockDeg) : NoseSteerMaxDeg;
        if (v < 0.5f) return max;
        return Math.Min(max, (float)(Math.Atan2(0.40 * Scalar.Pull * GearWheelbaseM, v * v) * (180.0 / Math.PI)));
    }

    /// <summary>The name of the skin decides, then the faction; whoever is neither flies in the grey of BDF.</summary>
    public static Hx42LiveryKind ResolveLivery(string factionName, string liveryName)
    {
        if (Has(liveryName, "PALA")) return Hx42LiveryKind.Pala;
        if (Has(liveryName, "BDF")) return Hx42LiveryKind.Bdf;
        return Has(factionName, "PALA") || Has(factionName, "Primeva") ? Hx42LiveryKind.Pala : Hx42LiveryKind.Bdf;
    }

    private static bool Has(string text, string word) =>
        !string.IsNullOrEmpty(text) && text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;

    private static readonly string[] HangarHostKeys = { DonorKey, "Darkreach" };

    public static bool IsHangarHostKey(string jsonKey) =>
        !string.IsNullOrEmpty(jsonKey) && Array.IndexOf(HangarHostKeys, jsonKey) >= 0;

    // Matches Nightjar shelter-length gate on tight fighter shelters while fitting medium/heavy hangars, aprons & decks.
    public static bool FitsHangarLength(float maxHostLengthM) =>
        Finite(maxHostLengthM) && maxHostLengthM >= LengthM;

    /// <summary>
    /// Pure mid-course guidance math for the EM-42 «Tempest» 35mm Steerable Airburst Coilgun dart.
    /// Applies Proportional Navigation toward a locked/auto-acquired target (28 G max lateral accel, ±16° cumulative
    /// turn clamp from launch vector) OR gentle boresight beam-riding (±6° clamp, 14 G max) when firing unlocked.
    /// </summary>
    public static Hx42CoilgunSteerResult EvaluateCoilgunSteering(
        float posX, float posY, float posZ,
        float velX, float velY, float velZ,
        float launchDirX, float launchDirY, float launchDirZ,
        bool hasTarget,
        float tgtPosX, float tgtPosY, float tgtPosZ,
        float tgtVelX, float tgtVelY, float tgtVelZ,
        float tgtArmorTier,
        bool hasBoresight,
        float boreDirX, float boreDirY, float boreDirZ,
        float dt)
    {
        if (!Finite(velX) || !Finite(velY) || !Finite(velZ) || !Finite(dt) || dt <= 1e-5f)
            return new Hx42CoilgunSteerResult(velX, velY, velZ, 0f, 0f, Hx42CoilgunGuidanceMode.Ballistic);

        float speed = (float)Math.Sqrt(velX * velX + velY * velY + velZ * velZ);
        if (speed < 120f)
            return new Hx42CoilgunSteerResult(velX, velY, velZ, 0f, 0f, Hx42CoilgunGuidanceMode.Ballistic);

        float curDx = velX / speed;
        float curDy = velY / speed;
        float curDz = velZ / speed;

        float lLen = (float)Math.Sqrt(launchDirX * launchDirX + launchDirY * launchDirY + launchDirZ * launchDirZ);
        float lx = lLen > 1e-5f ? launchDirX / lLen : curDx;
        float ly = lLen > 1e-5f ? launchDirY / lLen : curDy;
        float lz = lLen > 1e-5f ? launchDirZ / lLen : curDz;

        float desDx = curDx;
        float desDy = curDy;
        float desDz = curDz;
        float maxG = CoilgunMaxLateralG;
        float maxTotalDeg = CoilgunMaxTurnDeg;
        Hx42CoilgunGuidanceMode mode = Hx42CoilgunGuidanceMode.Ballistic;

        if (hasTarget && Finite(tgtPosX) && Finite(tgtPosY) && Finite(tgtPosZ))
        {
            float rx = tgtPosX - posX;
            float ry = tgtPosY - posY;
            float rz = tgtPosZ - posZ;
            float range = (float)Math.Sqrt(rx * rx + ry * ry + rz * rz);
            if (range > 1.5f)
            {
                float rUx = rx / range;
                float rUy = ry / range;
                float rUz = rz / range;
                float closing = (velX - tgtVelX) * rUx + (velY - tgtVelY) * rUy + (velZ - tgtVelZ) * rUz;
                // Only steer while target remains ahead of dart (closing > 50 m/s)
                if (closing > 50f)
                {
                    float tGo = Clamp(range / Math.Max(400f, closing), 0f, 2.2f);
                    float aimX = rx + tgtVelX * tGo;
                    float aimY = ry + tgtVelY * tGo;
                    float aimZ = rz + tgtVelZ * tGo;
                    float aimLen = (float)Math.Sqrt(aimX * aimX + aimY * aimY + aimZ * aimZ);
                    if (aimLen > 1e-4f)
                    {
                        desDx = aimX / aimLen;
                        desDy = aimY / aimLen;
                        desDz = aimZ / aimLen;
                        mode = tgtArmorTier > CoilgunFlakMaxArmorTier
                            ? Hx42CoilgunGuidanceMode.ProNavAp
                            : Hx42CoilgunGuidanceMode.ProNavFlak;
                    }
                }
            }
        }
        else if (hasBoresight && Finite(boreDirX) && Finite(boreDirY) && Finite(boreDirZ))
        {
            float bLen = (float)Math.Sqrt(boreDirX * boreDirX + boreDirY * boreDirY + boreDirZ * boreDirZ);
            if (bLen > 1e-4f)
            {
                desDx = boreDirX / bLen;
                desDy = boreDirY / bLen;
                desDz = boreDirZ / bLen;
                maxG = CoilgunBeamRideMaxG;
                maxTotalDeg = CoilgunBeamRideMaxDeg;
                mode = Hx42CoilgunGuidanceMode.BeamRide;
            }
        }

        if (mode == Hx42CoilgunGuidanceMode.Ballistic)
        {
            float curOff = AngleDeg(curDx, curDy, curDz, lx, ly, lz);
            return new Hx42CoilgunSteerResult(velX, velY, velZ, 0f, curOff, mode);
        }

        // Clamp desired direction inside allowed cumulative turn cone around launchDir!
        float desOffLaunchDeg = AngleDeg(desDx, desDy, desDz, lx, ly, lz);
        if (desOffLaunchDeg > maxTotalDeg && desOffLaunchDeg > 1e-4f)
        {
            RotateToward(lx, ly, lz, desDx, desDy, desDz, maxTotalDeg, out desDx, out desDy, out desDz);
        }

        // Enforce real physical lateral acceleration limit: maxTurnRate = (maxG * 9.80665) / speed [rad/s]
        float maxStepDeg = (float)((maxG * 9.80665 / speed) * dt * (180.0 / Math.PI));
        // Proportional navigation gain scales cleanly with line-of-sight angle error
        float errDeg = AngleDeg(curDx, curDy, curDz, desDx, desDy, desDz);
        float wantStepDeg = Math.Min(errDeg, maxStepDeg);

        float newDx, newDy, newDz;
        if (wantStepDeg > 1e-4f)
            RotateToward(curDx, curDy, curDz, desDx, desDy, desDz, wantStepDeg, out newDx, out newDy, out newDz);
        else
        {
            newDx = curDx;
            newDy = curDy;
            newDz = curDz;
        }

        // Hard safety clamp against launch cone after step
        float totalTurnDeg = AngleDeg(newDx, newDy, newDz, lx, ly, lz);
        if (totalTurnDeg > maxTotalDeg)
        {
            RotateToward(lx, ly, lz, newDx, newDy, newDz, maxTotalDeg, out newDx, out newDy, out newDz);
            totalTurnDeg = maxTotalDeg;
        }

        float actualDeltaDeg = AngleDeg(curDx, curDy, curDz, newDx, newDy, newDz);
        return new Hx42CoilgunSteerResult(
            newDx * speed,
            newDy * speed,
            newDz * speed,
            actualDeltaDeg,
            totalTurnDeg,
            mode);
    }

    /// <summary>
    /// Computes exact analytical Closest Point of Approach (CPA) along a relative linear segment [0, dt]
    /// so 1,950 m/s EM-42 darts (~39 m per 50 Hz tick) never skip past the 22 m proximity flak sphere.
    /// </summary>
    public static void EvaluateCoilgunSegmentCpa(
        float posX, float posY, float posZ,
        float velX, float velY, float velZ,
        float tgtPosX, float tgtPosY, float tgtPosZ,
        float tgtVelX, float tgtVelY, float tgtVelZ,
        float dt,
        out float cpaFraction01,
        out float startDistM,
        out float cpaDistM,
        out float endDistM,
        out float burstX,
        out float burstY,
        out float burstZ)
    {
        float step = Finite(dt) && dt > 0f ? dt : 0f;
        var relStart = new Vec3(posX - tgtPosX, posY - tgtPosY, posZ - tgtPosZ);
        var relDelta = new Vec3((velX - tgtVelX) * step, (velY - tgtVelY) * step, (velZ - tgtVelZ) * step);
        Vec3 relEnd = relStart + relDelta;

        startDistM = relStart.Length;
        endDistM = relEnd.Length;
        float cpaSq = BallisticComputer.ClosestApproachSegmentSq(relStart, relEnd, Vec3.Zero, out cpaFraction01);
        cpaDistM = MathF.Sqrt(MathF.Max(0f, cpaSq));

        float tStep = step * cpaFraction01;
        burstX = posX + velX * tStep;
        burstY = posY + velY * tStep;
        burstZ = posZ + velZ * tStep;
    }

    /// <summary>
    /// Evaluates programmable minor-flak proximity airburst across a full [0, dt] hypersonic segment using analytical CPA.
    /// Detonates at exact sub-frame CPA whenever CPA occurs within the tick (&lt;= 22 m, &gt;= 65 m safe-arm), or immediately
    /// upon entering the 9.5 m guaranteed core while still closing.
    /// </summary>
    public static Hx42CoilgunFuzeResult EvaluateCoilgunSegmentFuze(
        float distTraveledAtStartM,
        float stepDistM,
        float cpaFraction01,
        float prevDistToTargetM,
        float cpaDistM,
        float endDistM,
        float targetArmorTier,
        bool hasValidTarget)
    {
        if (!hasValidTarget || !Finite(distTraveledAtStartM) || !Finite(stepDistM) || !Finite(cpaFraction01) || !Finite(cpaDistM))
            return new Hx42CoilgunFuzeResult(false, false, 0f);

        if (Finite(targetArmorTier) && targetArmorTier > CoilgunFlakMaxArmorTier)
            return new Hx42CoilgunFuzeResult(false, true, 0f);

        if (cpaFraction01 < 0.999f)
        {
            float distAtCpa = distTraveledAtStartM + System.Math.Max(0f, stepDistM) * Clamp01(cpaFraction01);
            if (distAtCpa >= CoilgunFlakSafeArmDistM && cpaDistM <= CoilgunFlakTriggerRadiusM)
            {
                float prox01 = Clamp01(1f - cpaDistM / (CoilgunFlakTriggerRadiusM * 1.15f));
                return new Hx42CoilgunFuzeResult(true, false, prox01);
            }
            return new Hx42CoilgunFuzeResult(false, false, 0f);
        }

        return EvaluateCoilgunFlakDetonation(
            distTraveledAtStartM + System.Math.Max(0f, stepDistM),
            prevDistToTargetM,
            endDistM,
            targetArmorTier,
            hasValidTarget);
    }

    /// <summary>
    /// Evaluates programmable minor-flak proximity airburst vs kinetic APFSDS-EM penetrator mode for EM-42 35mm darts.
    /// Enforces 65 m safe-arming, automatic AP-EM kinetic mode against heavy armor (armorTier &gt; 2.0),
    /// and 22 m CPA proximity airburst against aircraft, helicopters, drones, missiles, and soft targets.
    /// </summary>
    public static Hx42CoilgunFuzeResult EvaluateCoilgunFlakDetonation(
        float distTraveledM,
        float prevDistToTargetM,
        float curDistToTargetM,
        float targetArmorTier,
        bool hasValidTarget)
    {
        if (!hasValidTarget || !Finite(distTraveledM) || !Finite(prevDistToTargetM) || !Finite(curDistToTargetM))
            return new Hx42CoilgunFuzeResult(false, false, 0f);

        bool heavyArmor = Finite(targetArmorTier) && targetArmorTier > CoilgunFlakMaxArmorTier;
        if (heavyArmor)
            return new Hx42CoilgunFuzeResult(false, true, 0f);

        if (distTraveledM < CoilgunFlakSafeArmDistM)
            return new Hx42CoilgunFuzeResult(false, false, 0f);

        if (curDistToTargetM <= CoilgunFlakTriggerRadiusM)
        {
            bool passedCpa = curDistToTargetM >= prevDistToTargetM - 0.15f;
            bool insideCore = curDistToTargetM <= CoilgunFlakGuaranteedRadiusM;
            if (passedCpa || insideCore)
            {
                float prox01 = Clamp01(1f - curDistToTargetM / (CoilgunFlakTriggerRadiusM * 1.15f));
                return new Hx42CoilgunFuzeResult(true, false, prox01);
            }
        }

        return new Hx42CoilgunFuzeResult(false, false, 0f);
    }

    private static float AngleDeg(float ax, float ay, float az, float bx, float by, float bz)
    {
        float dot = Clamp(ax * bx + ay * by + az * bz, -1f, 1f);
        return (float)(System.Math.Acos(dot) * (180.0 / System.Math.PI));
    }

    private static void RotateToward(
        float ax, float ay, float az,
        float bx, float by, float bz,
        float stepDeg,
        out float ox, out float oy, out float oz)
    {
        float dot = Clamp(ax * bx + ay * by + az * bz, -1f, 1f);
        // Perpendicular unit tangent in plane of (a, b)
        float tx = bx - ax * dot;
        float ty = by - ay * dot;
        float tz = bz - az * dot;
        float tLen = (float)System.Math.Sqrt(tx * tx + ty * ty + tz * tz);
        if (tLen < 1e-6f)
        {
            ox = ax; oy = ay; oz = az;
            return;
        }
        tx /= tLen; ty /= tLen; tz /= tLen;
        double rad = stepDeg * (System.Math.PI / 180.0);
        float c = (float)System.Math.Cos(rad);
        float s = (float)System.Math.Sin(rad);
        ox = ax * c + tx * s;
        oy = ay * c + ty * s;
        oz = az * c + tz * s;
        float oLen = (float)System.Math.Sqrt(ox * ox + oy * oy + oz * oz);
        if (oLen > 1e-6f) { ox /= oLen; oy /= oLen; oz /= oLen; }
    }

    private static bool Finite(float v) => Scalar.IsFinite(v);
    private static float Clamp(float v, float min, float max) => Scalar.Clamp(v, min, max);
    private static float Clamp01(float v) => Scalar.Clamp01(v);
}
