using System;

namespace BoscaliSummer.Features.Airframes.Domain;

internal static class Kr37Domain
{
    public const string JsonKey = "BS_KR37Rosomakha";
    public const string Code = "KR-37";
    public const string UnitName = "KR-37 Rosomakha";
    public const int PrefabHash = 0x42534B37;
    public const string BundleName = "BoscaliSummer.KR37Rosomakha.kr37-rosomakha.bundle";
    public const string MapIconAsset = "BoscaliSummer.KR37Rosomakha.MapIcon";
    public const string StoresProfileAsset = "BoscaliSummer.KR37Rosomakha.StoresProfile";
    public const string AirframeDiagramAsset = "BoscaliSummer.KR37Rosomakha.AirframeDiagram";
    public const string AirframePrefabName = "BS_KR37Rosomakha";
    public const string Krd9PrefabName = "BS_KRD9Kanyuk";

    public const string Krd9JsonKey = "BS_KRD9Kanyuk";
    public const string Krd9UnitName = "KRD-9 Kanyuk";
    public const string Krd9MountJsonKey = "BS_KRD9Kanyuk_Dorsal";

    public const float EmptyMassKg = 23000f;
    public const float CrewAndFluidsMassKg = 700f; // 220 crew + 420 30mm ammo + 60 fluids
    public const float OewKg = 23700f;
    public const float FuelInternalKg = 9800f;
    public const float VtoMtowKg = 28100f;
    public const float StoMtowKg = 42000f;
    public const float ValPresetFuelRatio = 0.17f; // Keep the twelve-cell VAL preset within its vertical takeoff limit.

    public const float RadarSize = 0.05f;
    public const float ValueCredits = 170f;
    public const float AircraftGLimit = 7.0f;
    public const float ArmorTier = 1.0f;
    public const float AirframeScale = 1.20f;
    public const float SpawnOffsetY = 2.33f * AirframeScale;

    // Propulsion & hover balance figures
    public const float CenterSectionExtensionM = 2.70f;
    public const float HoverCgStationX = 11.39f + CenterSectionExtensionM / 2f;
    public const float LiftFanThrustKn = 41.7f;
    public const int LiftFanCount = 4;
    public const float LiftJetTotalForceTf = 17.01f;
    public const float LiftJetCentroidArmM = 3.69f + CenterSectionExtensionM / 2f;
    public const float RearJetDryThrustKn = 86.0f;
    public const float RearJetReheatThrustKn = 142.0f;
    public const float NozzleDuctEfficiency = 0.95f;
    public const float RearNozzleVerticalForceTf = 16.72f;
    public const float RearNozzleCentroidArmM = 3.76f + CenterSectionExtensionM / 2f;
    public const float HoverAfterburnerLockoutMaxAxis = 0.3f;

    // Kinematics & weapon envelope limits
    public const float WingFoldAngleDeg = 95f;
    public const float WingFoldMaxGroundSpeedMs = 18f;
    public const float DorsalMaxLaunchMach = 0.85f;
    public const float DorsalMinLaunchG = 0.3f;
    public const float DorsalMaxLaunchG = 1.2f;
    public const float DorsalEjectionImpulseMs = 12.0f;
    public const float Krd9MotorHoldClearanceM = 8.0f;
    public const float Krd9WingUnfoldDelayS = 0.45f;
    public const float Krd9WingUnfoldDurationS = 0.12f;
    public const float Krd9MassKg = 140f;
    public const float Krd9WarheadKg = 20f;
    public const float Krd9CruiseSpeedMs = 110f;
    public const float Krd9DashSpeedMs = 140f;
    public const int DorsalCellCount = 12;
    public const int ExternalStationCount = 10;
    public const int CannonAmmoRounds = 500;

    internal readonly struct PartSpec
    {
        public readonly string Name;
        public readonly string ParentName;
        public readonly float MassKg;
        public readonly bool Critical;
        public readonly float ArmorThicknessMm;
        public readonly float BlastResistance;
        public readonly float PierceResistance;

        public PartSpec(
            string name,
            string parentName,
            float massKg,
            bool critical,
            float armorThicknessMm = 0f,
            float blastResistance = 1.0f,
            float pierceResistance = 1.0f)
        {
            Name = name;
            ParentName = parentName;
            MassKg = massKg;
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

        public GearSpec(float wheelRadius, float loadShare, float travel, float springRate, float dampingRate,
            float maxCompression, float contactArea, float foldDegrees, float foldLift, float foldShift)
        {
            WheelRadius = wheelRadius * AirframeScale;
            LoadShare = loadShare;
            Travel = travel * AirframeScale;
            SpringRate = springRate;
            DampingRate = dampingRate;
            MaxCompression = maxCompression * AirframeScale;
            ContactArea = contactArea * AirframeScale * AirframeScale;
            FoldDegrees = foldDegrees;
            FoldLift = foldLift * AirframeScale;
            FoldShift = foldShift * AirframeScale;
        }
    }

    internal readonly struct BearingAngles
    {
        public readonly float ThetaDeg;
        public readonly float Phi1Deg;
        public readonly float Phi2Deg;
        public readonly float Phi3Deg;

        public BearingAngles(float thetaDeg, float phi1Deg, float phi2Deg, float phi3Deg)
        {
            ThetaDeg = thetaDeg;
            Phi1Deg = phi1Deg;
            Phi2Deg = phi2Deg;
            Phi3Deg = phi3Deg;
        }
    }

    internal readonly struct PresetSpec
    {
        public readonly string Name;
        public readonly string ModeLabel;
        public readonly float FuelRatio;
        public readonly string[] StationMounts; // length 10 for ST1..ST10 (null = empty)

        public PresetSpec(string name, string modeLabel, float fuelRatio, string[] stationMounts)
        {
            Name = name;
            ModeLabel = modeLabel;
            FuelRatio = fuelRatio;
            StationMounts = stationMounts;
        }
    }

    public static readonly PartSpec[] ExteriorParts =
    {
        new PartSpec("BS_KR37_Fuselage_Center", null, 4830f, critical: true),
        new PartSpec("BS_KR37_LiftBay", "BS_KR37_Fuselage_Center", 2060f, critical: true, armorThicknessMm: 10f, blastResistance: 1.5f, pierceResistance: 1.35f),
        new PartSpec("BS_KR37_Fuselage_Cockpit", "BS_KR37_Fuselage_Center", 2720f, critical: true, armorThicknessMm: 17f, blastResistance: 2.2f, pierceResistance: 2.0f),
        new PartSpec("BS_KR37_Fuselage_Radome", "BS_KR37_Fuselage_Cockpit", 420f, critical: false),
        new PartSpec("BS_KR37_Nacelle_L", "BS_KR37_Fuselage_Center", 580f, critical: false),
        new PartSpec("BS_KR37_Nacelle_R", "BS_KR37_Fuselage_Center", 580f, critical: false),
        new PartSpec("BS_KR37_Canard_L", "BS_KR37_Nacelle_L", 130f, critical: false),
        new PartSpec("BS_KR37_Canard_R", "BS_KR37_Nacelle_R", 130f, critical: false),
        new PartSpec("BS_KR37_LERX_L", "BS_KR37_Nacelle_L", 160f, critical: false),
        new PartSpec("BS_KR37_LERX_R", "BS_KR37_Nacelle_R", 160f, critical: false),
        new PartSpec("BS_KR37_Engine_L", "BS_KR37_Fuselage_Center", 2170f, critical: true, armorThicknessMm: 12f, blastResistance: 1.6f, pierceResistance: 1.45f),
        new PartSpec("BS_KR37_Engine_R", "BS_KR37_Fuselage_Center", 2170f, critical: true, armorThicknessMm: 12f, blastResistance: 1.6f, pierceResistance: 1.45f),
        new PartSpec("BS_KR37_DorsalBay", "BS_KR37_Fuselage_Center", 540f, critical: false),
        new PartSpec("BS_KR37_GunPod", "BS_KR37_Fuselage_Center", 440f, critical: false),
        new PartSpec("BS_KR37_Wing_In_L", "BS_KR37_Fuselage_Center", 960f, critical: true),
        new PartSpec("BS_KR37_Wing_In_R", "BS_KR37_Fuselage_Center", 960f, critical: true),
        new PartSpec("BS_KR37_Flap_L", "BS_KR37_Wing_In_L", 95f, critical: false),
        new PartSpec("BS_KR37_Flap_R", "BS_KR37_Wing_In_R", 95f, critical: false),
        new PartSpec("BS_KR37_Wing_Out_L", "BS_KR37_Wing_In_L", 340f, critical: false),
        new PartSpec("BS_KR37_Wing_Out_R", "BS_KR37_Wing_In_R", 340f, critical: false),
        new PartSpec("BS_KR37_Aileron_L", "BS_KR37_Wing_Out_L", 65f, critical: false),
        new PartSpec("BS_KR37_Aileron_R", "BS_KR37_Wing_Out_R", 65f, critical: false),
        new PartSpec("BS_KR37_WingtipRod_L", "BS_KR37_Wing_Out_L", 140f, critical: false),
        new PartSpec("BS_KR37_WingtipRod_R", "BS_KR37_Wing_Out_R", 140f, critical: false),
        new PartSpec("BS_KR37_Boom_L", "BS_KR37_Fuselage_Center", 1050f, critical: false),
        new PartSpec("BS_KR37_Boom_R", "BS_KR37_Fuselage_Center", 980f, critical: false),
        new PartSpec("BS_KR37_Fin_L", "BS_KR37_Boom_L", 155f, critical: false),
        new PartSpec("BS_KR37_Fin_R", "BS_KR37_Boom_R", 155f, critical: false),
        new PartSpec("BS_KR37_Rudder_L", "BS_KR37_Fin_L", 35f, critical: false),
        new PartSpec("BS_KR37_Rudder_R", "BS_KR37_Fin_R", 35f, critical: false),
        new PartSpec("BS_KR37_Tailplane_L", "BS_KR37_Boom_L", 150f, critical: false),
        new PartSpec("BS_KR37_Tailplane_R", "BS_KR37_Boom_R", 150f, critical: false),
    };

    public static readonly TankSpec[] FuelTankGroups =
    {
        new TankSpec("Tank_T1_Dorsal", 1600f, 7.60f),
        new TankSpec("Tank_T2_Center", 3400f, 12.15f + CenterSectionExtensionM / 2f),
        new TankSpec("Tank_T3_Wing", 2600f, 11.45f + CenterSectionExtensionM / 2f),
        new TankSpec("Tank_T4_Booms", 2200f, 17.00f + CenterSectionExtensionM),
    };

    public static readonly string[] ExternalHardpointNames =
    {
        "Hardpoint_ST1", "Hardpoint_ST2", "Hardpoint_ST3", "Hardpoint_ST4", "Hardpoint_ST5",
        "Hardpoint_ST6", "Hardpoint_ST7", "Hardpoint_ST8", "Hardpoint_ST9", "Hardpoint_ST10",
    };

    public static float HoverMomentFrontTfM => LiftJetTotalForceTf * LiftJetCentroidArmM;
    public static float HoverMomentRearTfM => RearNozzleVerticalForceTf * RearNozzleCentroidArmM;
    public static float HoverMomentImbalanceFraction =>
        Math.Abs(HoverMomentFrontTfM - HoverMomentRearTfM) / Math.Max(HoverMomentFrontTfM, HoverMomentRearTfM);

    public static bool IsAfterburnerLockedOut(float customAxis1) =>
        customAxis1 <= HoverAfterburnerLockoutMaxAxis;

    public static BearingAngles Compute3BsmAngles(float thetaDeg, bool isPort)
    {
        double th = Math.Max(0.0, Math.Min(90.0, thetaDeg));
        double thRad = th * (Math.PI / 180.0);
        double cosT = Math.Cos(thRad);
        double sinT = Math.Sin(thRad);

        double cosPhi2 = Math.Max(-1.0, Math.Min(1.0, 1.0 - 2.0 * cosT));
        double phi2Rad = Math.Acos(cosPhi2);

        double sgn = isPort ? -1.0 : 1.0;
        double phi1Rad;
        if (sinT < 1e-6)
        {
            phi1Rad = -sgn * (0.5 * Math.PI);
        }
        else
        {
            double c = Math.Sqrt(0.5);
            double x2 = c * Math.Sin(phi2Rad);
            double z2 = -0.5 * (1.0 + cosPhi2);
            phi1Rad = sgn * Math.Atan2(-x2, -z2);
        }

        double phi2Signed = sgn * phi2Rad;
        double c45 = Math.Sqrt(0.5);
        double cp1 = Math.Cos(-phi1Rad);
        double sp1 = Math.Sin(-phi1Rad);
        double cp2 = Math.Cos(-phi2Signed);
        double sp2 = Math.Sin(-phi2Signed);
        double b00 = cp2;
        double b02 = sp2 * c45;
        double b20 = c45 * (-sp2);
        double b22 = c45 * (-c45 + cp2 * c45);
        double m00 = cp1 * b00 + sp1 * b20;
        double m02 = cp1 * b02 + sp1 * b22;
        double phi3Rad = Math.Atan2(m02, m00);

        const double radToDeg = 180.0 / Math.PI;
        return new BearingAngles(
            (float)th,
            (float)(phi1Rad * radToDeg),
            (float)(phi2Signed * radToDeg),
            (float)(phi3Rad * radToDeg));
    }

    internal static bool AirborneForWingFold(float radarAlt) => radarAlt > 1.2f;

    public static string EvaluateWingFoldBlock(bool isAirborne, float speedMs, bool gearDeployed)
    {
        if (isAirborne) return "AIRBORNE";
        if (!gearDeployed) return "GEAR UP";
        if (speedMs > WingFoldMaxGroundSpeedMs) return "SPEED TOO HIGH";
        return null;
    }

    public static bool ShouldAutoUnfold(bool isFolded, bool isAirborne, bool gearDeployed, float throttle, float speedMs)
    {
        if (!isFolded) return false;
        return isAirborne || !gearDeployed || speedMs > WingFoldMaxGroundSpeedMs + 4f || throttle > 0.70f;
    }

    public static bool CanLaunchDorsalKrd9(float mach, float gLoad, bool isHovering, out string blockReason)
    {
        if (mach > DorsalMaxLaunchMach)
        {
            blockReason = "MACH > 0.85";
            return false;
        }
        if (!isHovering && (gLoad < DorsalMinLaunchG || gLoad > DorsalMaxLaunchG))
        {
            blockReason = gLoad < DorsalMinLaunchG ? "G-LOAD < 0.3G" : "G-LOAD > 1.2G";
            return false;
        }
        blockReason = null;
        return true;
    }

    public static bool ShouldIgniteKrd9Motor(float separationMeters) =>
        separationMeters >= Krd9MotorHoldClearanceM;

    public static bool IsKrd9WingUnfolded(float elapsedSinceLaunchSeconds) =>
        elapsedSinceLaunchSeconds >= Krd9WingUnfoldDelayS;

    public static float ComputeKrd9WingStowDeg(float elapsedSinceLaunchSeconds)
    {
        if (elapsedSinceLaunchSeconds < Krd9WingUnfoldDelayS) return 90f;
        float t = Math.Max(0f, Math.Min(1f, (elapsedSinceLaunchSeconds - Krd9WingUnfoldDelayS) / Krd9WingUnfoldDurationS));
        return 90f * (1f - t);
    }

    // Landing gear. The legs hang fully extended in the model and stroke about 0.10-0.12 m at GearTuneMassKg.
    // At authoring scale the CG is 1.01 m ahead of the bogies on a 9.95 m wheelbase, and the suspension ray starts
    // 0.45 m above the axle. FoldDegrees turns the mount about X (+ swings the leg aft, - forward); FoldLift/FoldShift
    // move the mount up/forward while folding. The front axle ends at station 4.31 m,
    // 0.37 m above the door line, keeping its 0.33 m tyres inside the clamshell.
    public const float GearTuneMassKg = 30000f;
    public const float GearWheelbaseM = (8.60f + CenterSectionExtensionM / 2f) * AirframeScale;
    public const float NoseGearLoadShare = (1.01f * AirframeScale) / GearWheelbaseM;
    internal static readonly GearSpec NoseGear =
        new GearSpec(0.33f, NoseGearLoadShare, 0.78f, 346000f, 28000f, 0.60f, 0.08f, 90f, 0.13f, 0.42f);
    internal static readonly GearSpec MainGear =
        new GearSpec(0.475f, 0.5f * (1f - NoseGearLoadShare), 0.925f, 1080000f, 96000f, 0.70f, 0.25f, -90f, 0.56f, -0.20f);

    // Tight turns at walking pace. Limit the requested lateral acceleration as speed builds to keep
    // weight on the inside bogie, including when the pilot holds full rudder during takeoff.
    public const float NoseSteerMaxDeg = 50f;
    public static float NoseSteerLockDeg(float groundSpeed, float maxLockDeg) =>
        Math.Min(maxLockDeg,
            (float)(Math.Atan2(0.38 * 9.81 * GearWheelbaseM, groundSpeed * groundSpeed) * (180.0 / Math.PI)));

    // Both tail rollers normally clear the runway. A light initial rate lets the pilot rotate
    // through first contact. The bump stop takes up the remaining clearance below the boom.
    public const float TailWheelFoldDeg = 143f;
    public const float TailWheelTravelM = 0.25f;

    public static float TailWheelLoadN(float strokeM, float closingSpeedMs)
    {
        if (strokeM <= 0f) return 0f;
        float compression = Math.Min(strokeM, TailWheelTravelM);
        float spring = 115000f * compression + 450000f * Math.Max(0f, compression - 0.12f);
        float damping = 16500f * closingSpeedMs;
        return Math.Clamp(spring + damping, 0f, 90000f);
    }

    // Project the rotating arm onto the contact normal. The axle follows an arc, so a
    // vertical mesh offset would pull it out of the fork as the suspension compresses.
    public static float TailArmAngleDeg(float heightM, float leverM, float strokeM)
    {
        if (strokeM <= 0f || leverM <= 0f) return 0f;
        double length = Math.Sqrt(heightM * heightM + leverM * leverM);
        double target = (heightM + Math.Min(strokeM, TailWheelTravelM)) / length;
        return (float)((Math.Asin(Math.Clamp(target, -1.0, 1.0)) - Math.Atan2(heightM, leverM)) * (180.0 / Math.PI));
    }

    public static bool FitsVtoMtow(float totalMassKg) => totalMassKg <= VtoMtowKg;
    public static bool FitsStoMtow(float totalMassKg) => totalMassKg <= StoMtowKg;

    // The KR-37 follows the KR-67 Ifrit: every hangar that lists it lists the KR-37 too, and faction supply is copied
    // from it. Darkreach and Tarantula bays took the KR-37 before it followed the Ifrit, so they keep it.
    public const string IfritKey = "Multirole1";
    private static readonly string[] HangarHostKeys = { IfritKey, "Darkreach", "QuadVTOL1" };

    public static bool IsHangarHostKey(string jsonKey) => jsonKey != null && Array.IndexOf(HangarHostKeys, jsonKey) >= 0;
}
