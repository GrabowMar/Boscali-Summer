using System;

namespace BoscaliSummer.Features.Airframes.Domain;

internal static class Cb43Domain
{
    public const string JsonKey = "BS_CB43Petrel";
    public const string Code = "CB-43";
    public const string UnitName = "CB-43 Petrel";
    public const string Subsystem = "cb43";
    public const string DonorKey = "FastBomber1";
    public const string LargeHangarHostKey = "CargoJet1";
    public const int PrefabHash = 0x42534334; // "BSC4"

    public const string BundleName = "BoscaliSummer.CB43Petrel.cb43-petrel.bundle";
    public const string MapIconAsset = "BoscaliSummer.CB43Petrel.MapIcon";
    public const string StoresProfileAsset = "BoscaliSummer.CB43Petrel.StoresProfile";
    public const string AirframeDiagramAsset = "BoscaliSummer.CB43Petrel.AirframeDiagram";
    public const string AirframePrefabName = "BS_CB43Petrel";

    public const string SkywellDonorMountKey = "VG_Skywell_Kit";
    public const string SkywellMountKey = "VG_Skywell_CB43";
    public const string SkywellInfoName = "WI_VG_Skywell_CB43";
    public const string UnitCargoMountKey = "UnitCargo";

    // Principal Concept E3 v4 dimensions (strictly between SFB-81 Darkreach and C-75 Mercator, fits hangar_large1 80x20x79.5m).
    public const float LengthM = 44.20f;
    public const float SpanUnsweptM = 49.60f;
    public const float SpanSweptM = 29.69f;
    public const float HeightM = 9.25f;
    public const float SpawnOffsetY = 4.10f;
    public const float WheelbaseM = 20.80f;
    public const float MainTrackM = 7.70f;

    // Masses & propulsion (4x 2030s Adaptive-Cycle 3-Stream AB turbofans: 172 kN dry / 252 kN AB each).
    public const float EmptyMassKg = 100000f;
    public const float OewKg = 101400f;
    public const float FuelInternalKg = 86000f;
    public const float MaxPayloadKg = 44000f;
    public const float MtowKg = 238000f;
    public const float MlwKg = 172000f;
    public const int EngineCount = 4;
    public const float EngineDryThrustN = 172000f;
    public const float EngineAfterburnerExtraThrustN = 80000f;
    public const float EngineTotalAbThrustN = EngineDryThrustN + EngineAfterburnerExtraThrustN; // 252 kN

    // Flight performance & signature
    public const float MaxSpeedKmh = 1593f;       // M 1.40 @ FL200 (1,495 km/h @ FL350)
    public const float MaxSpeedMs = 442.5f;
    public const float StallSpeedKmh = 226.6f;    // MLW 122.4 kt unswept
    public const float TakeoffSpeedMs = 74f;
    // Share of the nose weight the take-off help carries. The tail alone lifts the nose at 137 m/s, after 2.2 km.
    public const float RotationAssistShare = 0.6f;
    // At full weight; the AI scales the landing speed down with what the aircraft weighs.
    public const float ApproachSpeedMs = 120f;
    public const float LandingSpeedMs = 110f;
    public const float AirbrakeDrag = 14f;        // the C-75's
    public const float AircraftGLimit = 4.0f;
    public const float Maneuverability = 4.5f;
    public const float RcsSweptClean = 0.22f;     // 67.5 deg swept low-observable penetrator planform
    public const float RcsUnsweptClean = 0.42f;   // 15 deg unswept cruise planform
    public const float RcsBayOpenBloom = 0.93f;   // +0.93 m^2 RCS bloom when clamshell bay doors or Bay 3 ramp open
    public const float RcsGearDownDelta = 0.45f;  // +0.45 m^2 RCS delta with heavy 10-wheel bogies extended
    public const float RadarSize = RcsUnsweptClean;
    public const float ValueCredits = 340f;
    public const float ArmorTier = 1.0f;          // Toughened via ArmorProperties, never higher tier

    // Adaptive 3-stream propulsion & dorsal-trough film cooling scales
    public const float EcoFuelScale = 0.72f;      // -28% fuel burn in high-bypass 3rd-stream eco cruise
    public const float EcoIrScale = 0.65f;        // -35% dorsal-trough film-cooled IR signature
    public const float DashFuelScale = 0.94f;
    public const float DashIrScale = 0.86f;
    public const float ReheatFuelScale = 1.00f;
    public const float ReheatIrScale = 1.08f;

    // Strategic AN/AAQ-45 DIRCM (IR-seeker missiles only; ARH/SARH SAMs require ECM & LO sweep tactics)
    public const float DircmRangeM = 1600f;
    public const float DircmLaseBreakSeconds = 1.35f;
    public const float DircmDrainPerSec = 0.28f;
    public const float DircmRechargePerSec = 0.14f;
    public const float DircmRecoveryThreshold = 0.35f;

    // Variable-sweep wing contract (modeled at 15 deg unswept; rotates +52.5 deg aft to 67.5 deg).
    public const float WingSweepMinDeg = 15.0f;
    public const float WingSweepMaxDeg = 67.5f;
    public const float WingSweepDeltaDeg = 52.5f;
    public const float WingSweepForwardMach = 0.55f;
    public const float WingSweepSweptMach = 0.90f;
    public const float WingSweepRateDegPerSec = 7.5f;
    public const float FlapLockSweepFraction = 0.20f;

    // Bay 3 convertible Weapons / SW-02 Skywell / UnitCargo hold & aft boat-tail ramp.
    public const float Bay3RampClosedElevDeg = 30.96f;
    public const float Bay3RampInflightOpenDeg = 35.0f; // -> -4.0 deg level floor extension
    public const float Bay3RampParkedOpenDeg = 61.3f;
    public const float Bay3RampOpenSeconds = 0.45f;
    public const float Bay3RampCloseSeconds = 1.20f;
    public const float SkywellOutDistanceM = 0.12f;
    public const float SkywellMaxTankerSpeedMs = 170.0f; // 140 base + 30 ExteriorSpeedMargin
    public const float SkywellAutoReelSpeedMs = 190.0f;  // 160 base + 30 ExteriorSpeedMargin
    public const float CargoHoldWidthM = 3.20f;
    public const float CargoHoldHeightM = 2.65f;
    public const float CargoHoldLengthM = 8.20f;
    public const float CargoHoldMassLimitKg = 24000f;

    // HardpointSet indices (must stay stable for saved loadouts and mission presets).
    public const int Bay1Slot = 0;
    public const int Bay2Slot = 1;
    public const int Bay3WeaponsSlot = 2;
    public const int Bay3SkywellSlot = 3;
    public const int Bay3CargoSlot = 4;
    public const int CombinedBay12Slot = 5;
    public const int HardpointSetCount = 6;

    // Nose steering & gear tune
    public const float NoseSteerMaxDeg = 48f;
    public const float GearTuneMassKg = 190000f;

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
        public readonly string HostPartName;
        public readonly float CapacityKg;

        public TankSpec(string hostPartName, float capacityKg)
        {
            HostPartName = hostPartName;
            CapacityKg = capacityKg;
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

        public GearSpec(
            float wheelRadius, float loadShare, float travel,
            float springRate, float dampingRate, float maxCompression,
            float contactArea, float foldDegrees)
        {
            WheelRadius = wheelRadius;
            LoadShare = loadShare;
            Travel = travel;
            SpringRate = springRate;
            DampingRate = dampingRate;
            MaxCompression = maxCompression;
            ContactArea = contactArea;
            FoldDegrees = foldDegrees;
        }
    }

    internal readonly struct HardpointSetSpec
    {
        public readonly int Index;
        public readonly string Name;
        public readonly string AnchorNode;
        public readonly byte[] PrecludedIndices;
        public readonly string[] MountKeys;

        public HardpointSetSpec(int index, string name, string anchorNode, byte[] precludedIndices, string[] mountKeys)
        {
            Index = index;
            Name = name;
            AnchorNode = anchorNode;
            PrecludedIndices = precludedIndices;
            MountKeys = mountKeys;
        }
    }

    // 38 Concept E3 v2 AeroParts & articulated nodes summing cleanly to 100,000 kg empty mass.
    public static readonly PartSpec[] ExteriorParts =
    {
        new PartSpec("Fuselage_Mid", null, 30620f, critical: true, armorThicknessMm: 14f, blastResistance: 1.75f, pierceResistance: 1.60f),
        new PartSpec("Fuselage_Fwd", "Fuselage_Mid", 12200f, critical: true, armorThicknessMm: 18f, blastResistance: 2.10f, pierceResistance: 1.95f),
        new PartSpec("Fuselage_Aft", "Fuselage_Mid", 5600f, critical: false, armorThicknessMm: 10f, blastResistance: 1.45f, pierceResistance: 1.30f),
        new PartSpec("Beaver_Elevon", "Fuselage_Aft", 750f, critical: false),
        new PartSpec("Cockpit_Interior", "Fuselage_Fwd", 2400f, critical: false, armorThicknessMm: 16f, blastResistance: 1.90f, pierceResistance: 1.80f),
        new PartSpec("Windscreen_Glass", "Fuselage_Fwd", 320f, critical: false),
        new PartSpec("SMCS_Canard_L", "Fuselage_Fwd", 140f, critical: false),
        new PartSpec("SMCS_Canard_R", "Fuselage_Fwd", 140f, critical: false),
        new PartSpec("WingGlove_L", "Fuselage_Mid", 5900f, critical: true, armorThicknessMm: 12f, blastResistance: 1.55f, pierceResistance: 1.45f),
        new PartSpec("WingGlove_R", "Fuselage_Mid", 5900f, critical: true, armorThicknessMm: 12f, blastResistance: 1.55f, pierceResistance: 1.45f),
        new PartSpec("Wing_L", "WingGlove_L", 4600f, critical: true, armorThicknessMm: 8f, blastResistance: 1.35f, pierceResistance: 1.25f),
        new PartSpec("Wing_R", "WingGlove_R", 4600f, critical: true, armorThicknessMm: 8f, blastResistance: 1.35f, pierceResistance: 1.25f),
        new PartSpec("Flap_L", "Wing_L", 460f, critical: false),
        new PartSpec("Flap_R", "Wing_R", 460f, critical: false),
        new PartSpec("Slat_L", "Wing_L", 280f, critical: false),
        new PartSpec("Slat_R", "Wing_R", 280f, critical: false),
        new PartSpec("Spoiler_L", "Wing_L", 220f, critical: false),
        new PartSpec("Spoiler_R", "Wing_R", 220f, critical: false),
        new PartSpec("Nacelle_L", "Fuselage_Mid", 6400f, critical: false, armorThicknessMm: 12f, blastResistance: 1.65f, pierceResistance: 1.50f),
        new PartSpec("Nacelle_R", "Fuselage_Mid", 6400f, critical: false, armorThicknessMm: 12f, blastResistance: 1.65f, pierceResistance: 1.50f),
        new PartSpec("Nozzle_1", "Nacelle_L", 420f, critical: false),
        new PartSpec("Nozzle_2", "Nacelle_L", 420f, critical: false),
        new PartSpec("Nozzle_3", "Nacelle_R", 420f, critical: false),
        new PartSpec("Nozzle_4", "Nacelle_R", 420f, critical: false),
        new PartSpec("VFin_L", "Fuselage_Aft", 1750f, critical: false, armorThicknessMm: 6f, blastResistance: 1.25f, pierceResistance: 1.20f),
        new PartSpec("VFin_R", "Fuselage_Aft", 1750f, critical: false, armorThicknessMm: 6f, blastResistance: 1.25f, pierceResistance: 1.20f),
        new PartSpec("Ruddervator_L", "VFin_L", 310f, critical: false),
        new PartSpec("Ruddervator_R", "VFin_R", 310f, critical: false),
        new PartSpec("BayDoor_1L", "Fuselage_Mid", 320f, critical: false),
        new PartSpec("BayDoor_1R", "Fuselage_Mid", 320f, critical: false),
        new PartSpec("BayDoor_2L", "Fuselage_Mid", 320f, critical: false),
        new PartSpec("BayDoor_2R", "Fuselage_Mid", 320f, critical: false),
        new PartSpec("BayDoor_3L", "Fuselage_Mid", 340f, critical: false),
        new PartSpec("BayDoor_3R", "Fuselage_Mid", 340f, critical: false),
        new PartSpec("Bay3_SkywellRamp", "Fuselage_Mid", 950f, critical: false),
        new PartSpec("Gear_Nose", "Fuselage_Fwd", 880f, critical: false),
        new PartSpec("Gear_Main_L", "Fuselage_Mid", 1260f, critical: false),
        new PartSpec("Gear_Main_R", "Fuselage_Mid", 1260f, critical: false),
    };

    // Integral Manta-BWB & wing fuel tanks summing cleanly to 86,000 kg.
    public static readonly TankSpec[] FuelTanks =
    {
        new TankSpec("Fuselage_Fwd", 7000f),
        new TankSpec("Fuselage_Mid", 25000f),
        new TankSpec("Fuselage_Aft", 6000f),
        new TankSpec("WingGlove_L", 14500f),
        new TankSpec("WingGlove_R", 14500f),
        new TankSpec("Wing_L", 9500f),
        new TankSpec("Wing_R", 9500f),
    };

    // Heavy wide-track tricycle gear (twin nose 0.46 m R, twin 4-wheel main bogies 0.64 m R).
    public static readonly GearSpec NoseGear = new GearSpec(
        wheelRadius: 0.46f, loadShare: 0.16f, travel: 0.52f,
        springRate: 2800000f, dampingRate: 360000f, maxCompression: 0.46f,
        contactArea: 0.72f, foldDegrees: -88f);

    public static readonly GearSpec MainGear = new GearSpec(
        wheelRadius: 0.64f, loadShare: 0.42f, travel: 0.62f,
        springRate: 6200000f, dampingRate: 780000f, maxCompression: 0.56f,
        contactArea: 2.40f, foldDegrees: -76f);

    public static readonly HardpointSetSpec[] HardpointSets =
    {
        new HardpointSetSpec(
            Bay1Slot, "BAY 1 (FWD: WPNS / UCAV / AUX)", "Hardpoint_Bay1",
            new byte[] { CombinedBay12Slot },
            new[]
            {
                "CruiseMissile1_internalx4", "CruiseMissile20kt_internalx2",
                "AShM3_internalx4_stack", "AShM1_internalx4_stack",
                "BallisticMissile1_internalx2", "BallisticMissile1_tacNuke_internalx2",
                "bomb_250_rotaryx10", "bomb_250_glide_rotaryx10", "bomb_500_rotaryx6",
                "bomb_500_glide_internalx6", "bomb_penetrator1_internalx4",
                "nuclearBomb1_internalx4_stack", "nuclearBomb1_strategic_internalx4_stack",
                "ARM1_internalx4", "UCAV1_internal_A2A", "UCAV1_internal_A2G",
                "AAM2x8", "AAM4x8",
                "VG_Glaive2D_CruiseMissile1_internalx2", "VG_Blackout_Bay",
                "VG_Tecton_Mount", "VG_Tempest_Mount", "VG_Crockett_Double",
                "VG_DropTank_Heavy", "JammingPod1",
            }),
        new HardpointSetSpec(
            Bay2Slot, "BAY 2 (MID: WPNS / UCAV / AUX)", "Hardpoint_Bay2",
            new byte[] { CombinedBay12Slot },
            new[]
            {
                "CruiseMissile1_internalx4", "CruiseMissile20kt_internalx2",
                "AShM3_internalx4_stack", "AShM1_internalx4_stack",
                "BallisticMissile1_internalx2", "BallisticMissile1_tacNuke_internalx2",
                "bomb_250_rotaryx10", "bomb_250_glide_rotaryx10", "bomb_500_rotaryx6",
                "bomb_500_glide_internalx6", "bomb_penetrator1_internalx4",
                "nuclearBomb1_internalx4_stack", "nuclearBomb1_strategic_internalx4_stack",
                "UCAV1_internal_A2A", "UCAV1_internal_A2G",
                "VG_Hadrian_Bay", "VG_DropTank_Heavy", "VG_Blackout_Bay",
                "VG_Tecton_Mount", "VG_Tempest_Mount", "VG_Stormcell", "VG_Watchtower",
            }),
        new HardpointSetSpec(
            Bay3WeaponsSlot, "BAY 3 (AFT WEAPONS)", "Hardpoint_Bay3",
            new byte[] { Bay3SkywellSlot, Bay3CargoSlot },
            new[]
            {
                "CruiseMissile1_internalx4", "CruiseMissile20kt_internalx2",
                "AShM3_internalx4_stack", "AShM1_internalx4_stack",
                "BallisticMissile1_internalx2", "BallisticMissile1_tacNuke_internalx2",
                "bomb_demolition_bayx2", "bomb_250_rotaryx10", "bomb_250_glide_rotaryx10",
                "bomb_500_rotaryx6", "bomb_500_glide_internalx6", "bomb_penetrator1_internalx4",
                "nuclearBomb1_internalx4_stack", "nuclearBomb1_strategic_internalx4_stack",
                "UCAV1_internal_A2G", "VG_Hamilcar_AGM_heavy_single", "VG_Remora_ARM1_single",
            }),
        new HardpointSetSpec(
            Bay3SkywellSlot, "BAY 3 (SKYWELL TENDER)", "Hardpoint_Bay3_Skywell",
            new byte[] { Bay3WeaponsSlot, Bay3CargoSlot },
            new[] { SkywellMountKey }),
        new HardpointSetSpec(
            Bay3CargoSlot, "BAY 3 (CARGO / AIR-ASSAULT)", "Hardpoint_Bay3",
            new byte[] { Bay3WeaponsSlot, Bay3SkywellSlot },
            new[]
            {
                UnitCargoMountKey, "AB_Paratroopers_x16", "AB_Paratroopers_x8",
                "VG_Kestrel_Sled", "VG_Glaive2D_Sled", "VG_Hadrian_Pallet", "VG_Sa74N_Cargo",
            }),
        new HardpointSetSpec(
            CombinedBay12Slot, "COMBINED BAYS 1+2 (16.2 m)", "Hardpoint_Bay12_Combined",
            new byte[] { Bay1Slot, Bay2Slot },
            new[] { "bomb_250_rotaryx30", "bomb_250_glide_rotaryx30", "bomb_demolition_bayx2" }),
    };

    public static readonly string[] LiveryKeys = { "BDF", "PALA", "PALADesert", "Columbia", "Halyard" };

    // Only hangar_large1 (where C-75 Mercator / CargoJet1 spawns) has >9.25 m vertical door height (20 m vs 8 m hangar_med).
    public static bool IsLargeHangarHostKey(string jsonKey) =>
        string.Equals(jsonKey, LargeHangarHostKey, StringComparison.Ordinal);

    public static bool AreSlotsMutuallyExclusive(int slotA, int slotB)
    {
        if (slotA < 0 || slotA >= HardpointSets.Length || slotB < 0 || slotB >= HardpointSets.Length || slotA == slotB)
            return false;
        bool aBlocksB = Array.IndexOf(HardpointSets[slotA].PrecludedIndices, (byte)slotB) >= 0;
        bool bBlocksA = Array.IndexOf(HardpointSets[slotB].PrecludedIndices, (byte)slotA) >= 0;
        return aBlocksB && bBlocksA;
    }

    public static bool IsLoadoutConsistent(bool[] slotOccupied)
    {
        if (slotOccupied == null || slotOccupied.Length != HardpointSetCount) return false;
        for (int i = 0; i < HardpointSets.Length; i++)
        {
            if (!slotOccupied[i]) continue;
            byte[] precluded = HardpointSets[i].PrecludedIndices;
            for (int p = 0; p < precluded.Length; p++)
                if (slotOccupied[precluded[p]]) return false;
        }
        return true;
    }

    public static float ComputeAutoSweepFraction(float mach)
    {
        if (mach <= WingSweepForwardMach) return 0f;
        if (mach >= WingSweepSweptMach) return 1f;
        return (mach - WingSweepForwardMach) / (WingSweepSweptMach - WingSweepForwardMach);
    }

    public static float ComputeSweepAngleDeg(float sweepFraction)
    {
        float f = Math.Max(0f, Math.Min(1f, sweepFraction));
        return WingSweepMinDeg + f * WingSweepDeltaDeg;
    }

    public static bool AreHighLiftSurfacesLocked(float sweepFraction) => sweepFraction > FlapLockSweepFraction;

    public static float NoseSteerLockDeg(float groundSpeedMs, float maxDeg = NoseSteerMaxDeg)
    {
        float v = Math.Max(0f, groundSpeedMs);
        if (v <= 5f) return maxDeg;
        // Keep lateral acceleration <= 0.45 g on wide 20.8 m wheelbase.
        double tanMax = (0.45 * 9.81 * WheelbaseM) / (v * v);
        double deg = Math.Atan(tanMax) * (180.0 / Math.PI);
        return (float)Math.Max(4.0, Math.Min(maxDeg, deg));
    }

    public static float ComputeLiveRcs(float sweepFraction, bool anyBayOpen, bool rampOrSkywellOpen, bool gearDown)
    {
        float f = Math.Max(0f, Math.Min(1f, sweepFraction));
        float rcs = RcsUnsweptClean + (RcsSweptClean - RcsUnsweptClean) * f;
        if (anyBayOpen || rampOrSkywellOpen) rcs += RcsBayOpenBloom;
        if (gearDown) rcs += RcsGearDownDelta;
        return rcs;
    }

    public static Cb43PropulsionState ComputeAdaptivePropulsion(Cb43EngineMode mode, float throttle01, float mach, float sweepFraction)
    {
        float t = Math.Max(0f, Math.Min(1f, throttle01));
        if (t > 0.92f)
            return new Cb43PropulsionState(ReheatFuelScale, ReheatIrScale, true, "REHEAT AB");

        bool wantEco = mode == Cb43EngineMode.EcoCruise ||
            (mode == Cb43EngineMode.Auto && t <= 0.78f && mach < 0.85f && sweepFraction < 0.75f);
        if (wantEco)
            return new Cb43PropulsionState(EcoFuelScale, EcoIrScale, false, "3-STRM ECO");

        return new Cb43PropulsionState(DashFuelScale, DashIrScale, false, "DRY DASH");
    }

    public static Cb43DircmState StepDircm(
        float charge01,
        bool overheated,
        bool enabled,
        bool hasIrThreat,
        bool powered,
        float dt)
    {
        float c = Math.Max(0f, Math.Min(1f, charge01));
        float step = Math.Max(0f, dt);

        if (!powered)
        {
            c = Math.Min(1f, c + DircmRechargePerSec * 0.5f * step);
            return new Cb43DircmState(c, overheated && c < DircmRecoveryThreshold, false, "DIRCM OFF");
        }

        if (!enabled)
        {
            c = Math.Min(1f, c + DircmRechargePerSec * step);
            bool hot = overheated && c < DircmRecoveryThreshold;
            return new Cb43DircmState(c, hot, false, "DIRCM STBY");
        }

        if (overheated)
        {
            c = Math.Min(1f, c + DircmRechargePerSec * step);
            if (c >= DircmRecoveryThreshold)
                overheated = false;
            else
                return new Cb43DircmState(c, true, false, "DIRCM COOL");
        }

        if (hasIrThreat && c > 0.02f)
        {
            c = Math.Max(0f, c - DircmDrainPerSec * step);
            if (c <= 0.02f)
                return new Cb43DircmState(c, true, false, "DIRCM COOL");
            return new Cb43DircmState(c, false, true, "DIRCM LASE");
        }

        c = Math.Min(1f, c + DircmRechargePerSec * step);
        return new Cb43DircmState(c, false, false, "DIRCM RDY");
    }
}

internal enum Cb43EngineMode : byte
{
    Auto = 0,
    EcoCruise = 1,
    SupersonicDash = 2,
}

internal readonly struct Cb43PropulsionState
{
    public readonly float FuelBurnScale;
    public readonly float IrScale;
    public readonly bool InAfterburner;
    public readonly string RegimeLabel;

    public Cb43PropulsionState(float fuelBurnScale, float irScale, bool inAfterburner, string regimeLabel)
    {
        FuelBurnScale = fuelBurnScale;
        IrScale = irScale;
        InAfterburner = inAfterburner;
        RegimeLabel = regimeLabel;
    }
}

internal readonly struct Cb43DircmState
{
    public readonly float Charge01;
    public readonly bool Overheated;
    public readonly bool Lasing;
    public readonly string StatusLabel;

    public Cb43DircmState(float charge01, bool overheated, bool lasing, string statusLabel)
    {
        Charge01 = charge01;
        Overheated = overheated;
        Lasing = lasing;
        StatusLabel = statusLabel;
    }
}
