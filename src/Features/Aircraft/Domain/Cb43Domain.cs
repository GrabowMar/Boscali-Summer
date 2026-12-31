using BoscaliSummer.Core.Math;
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

    // Crescent-wing heavy bomber, airlifter and tanker. The numbers come from aircraft/cb43/tools/petrel/spec.py in the modelling repo, which checks that they close.
    // Taller and longer than anything but the C-75's hangar takes (hangar_large1: 80 x 20 x 79.5 m).
    public const float LengthM = 72.2f;
    public const float SpanM = 72.0f;
    public const float HeightM = 17.95f;
    public const float SpawnOffsetY = 5.0f;
    public const float WheelbaseM = 26.9f;
    public const float MainTrackM = 9.04f;

    // Masses. Four geared turbofans buried in the wing roots, 232 kN each, 270 kN with water injection for take-off.
    public const float EmptyMassKg = 148000f;
    public const float FuelInternalKg = 150000f;
    public const float MaxPayloadKg = 68000f;
    public const float MtowKg = 340000f;
    public const float MlwKg = 232000f;
    public const int EngineCount = 4;
    public const float EngineDryThrustN = 232000f;
    public const float EngineWetExtraThrustN = 38000f;
    public const float EngineTotalWetThrustN = EngineDryThrustN + EngineWetExtraThrustN;

    // Flight performance & signature
    public const float MaxSpeedKmh = 1004f;       // M 0.92 at 9 km; the crescent wing keeps one critical Mach number along its span
    public const float MaxSpeedMs = 279f;
    public const float StallSpeedKmh = 164f;      // at landing mass
    public const float TakeoffSpeedMs = 72f;
    // Share of the nose weight the take-off help carries.
    public const float RotationAssistShare = 0.6f;
    // At full weight; the AI scales the landing speed down with what the aircraft weighs.
    public const float ApproachSpeedMs = 92f;
    public const float LandingSpeedMs = 84f;
    public const float AirbrakeDrag = 16f;
    public const float AircraftGLimit = 3.0f;
    public const float Maneuverability = 2.6f;
    public const float RcsClean = 1.90f;          // big and round, but no fan face shows and nothing hangs outside
    public const float RcsBayOpenBloom = 2.60f;
    public const float RcsHosePods = 0.80f;
    public const float RcsGearDownDelta = 0.90f;
    public const float RadarSize = RcsClean;
    public const float ValueCredits = 390f;
    public const float ArmorTier = 1.0f;          // Toughened via ArmorProperties, never higher tier

    // Engine regimes; the exhausts lie over the trailing edge, so the wing hides them from below.
    public const float EcoFuelScale = 0.72f;
    public const float EcoIrScale = 0.65f;
    public const float DashFuelScale = 0.94f;
    public const float DashIrScale = 0.86f;
    public const float WetFuelScale = 1.00f;
    public const float WetIrScale = 0.96f;        // the water cools the jet it pushes

    // Strategic AN/AAQ-45 DIRCM (IR-seeker missiles only; radar-guided ones need the jammer)
    public const float DircmRangeM = 1600f;
    public const float DircmLaseBreakSeconds = 1.35f;
    public const float DircmDrainPerSec = 0.28f;
    public const float DircmRechargePerSec = 0.14f;
    public const float DircmRecoveryThreshold = 0.35f;

    // Slats and flaps come out below this speed, or with the gear.
    public const float HighLiftSpeedMs = 118f;

    // The hold: 15.4 m of level roller floor under the wing and over bay 3, then the ramp. Weapons, hoses and cargo take turns in it.
    public const float Bay3RampClosedElevDeg = 19.1f;
    public const float Bay3RampInflightOpenDeg = 23.1f; // -> -4.0 deg level floor extension
    public const float Bay3RampParkedOpenDeg = 30.0f;   // its lip on the ground
    public const float Bay3RampOpenSeconds = 0.45f;
    public const float Bay3RampCloseSeconds = 1.20f;
    public const float SkywellOutDistanceM = 0.12f;
    public const float SkywellMaxTankerSpeedMs = 170.0f; // 140 base + 30 ExteriorSpeedMargin
    public const float SkywellAutoReelSpeedMs = 190.0f;  // 160 base + 30 ExteriorSpeedMargin
    public const float TankerStockKg = 40000f;           // what the kit hands out: it draws on the aircraft's own tanks (the C-75's pallet holds 8 t)
    public const float CargoHoldWidthM = 4.00f;
    public const float CargoHoldHeightM = 3.00f;
    public const float CargoHoldLengthM = 15.0f;
    public const float CargoHoldMassLimitKg = 62000f;

    // HardpointSet indices (must stay stable for saved loadouts and mission presets).
    public const int Bay1Slot = 0;
    public const int Bay2Slot = 1;
    public const int Bay3WeaponsSlot = 2;
    public const int Bay3SkywellSlot = 3;
    public const int Bay3CargoSlot = 4;
    public const int CombinedBay12Slot = 5;
    public const int HardpointSetCount = 6;

    // Nose steering & gear tune
    public const float NoseSteerMaxDeg = 60f;
    public const float GearTuneMassKg = 290000f;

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
        public readonly bool Twin;
        public readonly byte[] PrecludedIndices;
        public readonly string[] MountKeys;

        public HardpointSetSpec(int index, string name, string anchorNode, byte[] precludedIndices, string[] mountKeys, bool twin = false)
        {
            Index = index;
            Name = name;
            AnchorNode = anchorNode;
            Twin = twin;
            PrecludedIndices = precludedIndices;
            MountKeys = mountKeys;
        }
    }

    // 45 parts that sum to the 148,000 kg of the empty aircraft.
    public static readonly PartSpec[] ExteriorParts =
    {
        new PartSpec("Fuselage_Mid", null, 34000f, critical: true, armorThicknessMm: 14f, blastResistance: 1.85f, pierceResistance: 1.60f),
        new PartSpec("Fuselage_Fwd", "Fuselage_Mid", 11600f, critical: true, armorThicknessMm: 16f, blastResistance: 2.00f, pierceResistance: 1.85f),
        new PartSpec("Fuselage_Aft", "Fuselage_Mid", 6820f, critical: false, armorThicknessMm: 10f, blastResistance: 1.45f, pierceResistance: 1.30f),
        new PartSpec("Cockpit_Interior", "Fuselage_Fwd", 3200f, critical: false, armorThicknessMm: 16f, blastResistance: 1.90f, pierceResistance: 1.80f),
        new PartSpec("Windscreen_Glass", "Fuselage_Fwd", 420f, critical: false),
        new PartSpec("Sponson_L", "Fuselage_Mid", 1900f, critical: false, armorThicknessMm: 8f, blastResistance: 1.35f, pierceResistance: 1.25f),
        new PartSpec("Sponson_R", "Fuselage_Mid", 1900f, critical: false, armorThicknessMm: 8f, blastResistance: 1.35f, pierceResistance: 1.25f),
        new PartSpec("WingGlove_L", "Fuselage_Mid", 13800f, critical: true, armorThicknessMm: 12f, blastResistance: 1.65f, pierceResistance: 1.45f),
        new PartSpec("WingGlove_R", "Fuselage_Mid", 13800f, critical: true, armorThicknessMm: 12f, blastResistance: 1.65f, pierceResistance: 1.45f),
        new PartSpec("Wing_L", "WingGlove_L", 7600f, critical: true, armorThicknessMm: 8f, blastResistance: 1.40f, pierceResistance: 1.25f),
        new PartSpec("Wing_R", "WingGlove_R", 7600f, critical: true, armorThicknessMm: 8f, blastResistance: 1.40f, pierceResistance: 1.25f),
        new PartSpec("Slat_L", "Wing_L", 420f, critical: false),
        new PartSpec("Slat_R", "Wing_R", 420f, critical: false),
        new PartSpec("Flap_L", "Wing_L", 560f, critical: false),
        new PartSpec("Flap_R", "Wing_R", 560f, critical: false),
        new PartSpec("Aileron_L", "Wing_L", 320f, critical: false),
        new PartSpec("Aileron_R", "Wing_R", 320f, critical: false),
        new PartSpec("Spoiler_L", "Wing_L", 260f, critical: false),
        new PartSpec("Spoiler_R", "Wing_R", 260f, critical: false),
        new PartSpec("Nacelle_L", "Fuselage_Mid", 8900f, critical: false, armorThicknessMm: 12f, blastResistance: 1.65f, pierceResistance: 1.50f),
        new PartSpec("Nacelle_R", "Fuselage_Mid", 8900f, critical: false, armorThicknessMm: 12f, blastResistance: 1.65f, pierceResistance: 1.50f),
        new PartSpec("Nozzle_1", "Nacelle_L", 480f, critical: false),
        new PartSpec("Nozzle_2", "Nacelle_L", 480f, critical: false),
        new PartSpec("Nozzle_3", "Nacelle_R", 480f, critical: false),
        new PartSpec("Nozzle_4", "Nacelle_R", 480f, critical: false),
        new PartSpec("VFin", "Fuselage_Aft", 2900f, critical: false, armorThicknessMm: 6f, blastResistance: 1.30f, pierceResistance: 1.20f),
        new PartSpec("Rudder", "VFin", 520f, critical: false),
        new PartSpec("Tailplane_L", "VFin", 1450f, critical: false, armorThicknessMm: 5f, blastResistance: 1.20f, pierceResistance: 1.15f),
        new PartSpec("Tailplane_R", "VFin", 1450f, critical: false, armorThicknessMm: 5f, blastResistance: 1.20f, pierceResistance: 1.15f),
        new PartSpec("Elevator_L", "Tailplane_L", 330f, critical: false),
        new PartSpec("Elevator_R", "Tailplane_R", 330f, critical: false),
        new PartSpec("BayDoor_1L", "Fuselage_Mid", 260f, critical: false),
        new PartSpec("BayDoor_1R", "Fuselage_Mid", 260f, critical: false),
        new PartSpec("BayDoor_1LI", "Fuselage_Mid", 240f, critical: false),
        new PartSpec("BayDoor_1RI", "Fuselage_Mid", 240f, critical: false),
        new PartSpec("BayDoor_2L", "Fuselage_Mid", 260f, critical: false),
        new PartSpec("BayDoor_2R", "Fuselage_Mid", 260f, critical: false),
        new PartSpec("BayDoor_2LI", "Fuselage_Mid", 240f, critical: false),
        new PartSpec("BayDoor_2RI", "Fuselage_Mid", 240f, critical: false),
        new PartSpec("BayDoor_3L", "Fuselage_Mid", 620f, critical: false),
        new PartSpec("BayDoor_3R", "Fuselage_Mid", 620f, critical: false),
        new PartSpec("Bay3_SkywellRamp", "Fuselage_Mid", 1900f, critical: false),
        new PartSpec("Gear_Nose", "Fuselage_Fwd", 1800f, critical: false),
        new PartSpec("Gear_Main_L", "Sponson_L", 4300f, critical: false),
        new PartSpec("Gear_Main_R", "Sponson_R", 4300f, critical: false),
    };

    // Integral tanks, 150,000 kg. The tail tank keeps the balance as the wings run dry.
    public static readonly TankSpec[] FuelTanks =
    {
        new TankSpec("Fuselage_Fwd", 6000f),
        new TankSpec("Fuselage_Mid", 30000f),
        new TankSpec("Fuselage_Aft", 8000f),
        new TankSpec("WingGlove_L", 32000f),
        new TankSpec("WingGlove_R", 32000f),
        new TankSpec("Wing_L", 21000f),
        new TankSpec("Wing_R", 21000f),
    };

    // Two nose wheels (0.55 m) and two six-wheel bogies (0.67 m) that fold forward into the sponsons.
    public static readonly GearSpec NoseGear = new GearSpec(
        wheelRadius: 0.55f, loadShare: 0.10f, travel: 0.55f,
        springRate: 2500000f, dampingRate: 420000f, maxCompression: 0.48f,
        contactArea: 0.95f, foldDegrees: -88f);

    public static readonly GearSpec MainGear = new GearSpec(
        wheelRadius: 0.67f, loadShare: 0.45f, travel: 0.62f,
        springRate: 10600000f, dampingRate: 1500000f, maxCompression: 0.56f,
        contactArea: 5.20f, foldDegrees: -90f);

    public static readonly HardpointSetSpec[] HardpointSets =
    {
        new HardpointSetSpec(
            Bay1Slot, "BAY 1 (FWD, TWO RACKS)", "Hardpoint_Bay1",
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
            }, twin: true),
        new HardpointSetSpec(
            Bay2Slot, "BAY 2 (MID, TWO RACKS)", "Hardpoint_Bay2",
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
            }, twin: true),
        new HardpointSetSpec(
            Bay3WeaponsSlot, "BAY 3 (AFT, TWO RACKS)", "Hardpoint_Bay3",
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
            }, twin: true),
        new HardpointSetSpec(
            Bay3SkywellSlot, "HOLD (TANKER: SKYWELL + HOSES)", "Hardpoint_Bay3_Skywell",
            new byte[] { Bay3WeaponsSlot, Bay3CargoSlot },
            new[] { SkywellMountKey }),
        new HardpointSetSpec(
            Bay3CargoSlot, "HOLD (CARGO / AIR-ASSAULT)", "Hardpoint_Bay3_Cargo",
            new byte[] { Bay3WeaponsSlot, Bay3SkywellSlot },
            new[]
            {
                UnitCargoMountKey, "AB_Paratroopers_x16", "AB_Paratroopers_x8",
                "VG_Kestrel_Sled", "VG_Glaive2D_Sled", "VG_Hadrian_Pallet", "VG_Sa74N_Cargo",
            }),
        new HardpointSetSpec(
            CombinedBay12Slot, "COMBINED BAYS 1+2 (16.7 m)", "Hardpoint_Bay12_Combined",
            new byte[] { Bay1Slot, Bay2Slot },
            new[] { "bomb_250_rotaryx30", "bomb_250_glide_rotaryx30", "bomb_demolition_bayx2" }, twin: true),
    };

    public static readonly string[] LiveryKeys = { "BDF", "PALA" };

    // Only hangar_large1, where the C-75 (CargoJet1) spawns, is 20 m high; hangar_med has 8 m.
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

    public static bool HighLiftOut(float speedMs, bool gearDeployed) => gearDeployed || speedMs < HighLiftSpeedMs;

    public static Cb43Role RoleOf(bool tankerKit, bool cargo) =>
        tankerKit ? Cb43Role.Tanker : cargo ? Cb43Role.Airlifter : Cb43Role.Bomber;

    public static string RoleLabel(Cb43Role role) => role switch
    {
        Cb43Role.Tanker => "TANKER",
        Cb43Role.Airlifter => "AIRLIFT",
        _ => "BOMBER",
    };

    public static float NoseSteerLockDeg(float groundSpeedMs, float maxDeg = NoseSteerMaxDeg, float wheelbaseM = WheelbaseM)
    {
        float v = Math.Max(0f, groundSpeedMs);
        if (v <= 5f) return maxDeg;
        // Keep lateral acceleration <= 0.45 g on this wheelbase.
        double tanMax = (0.45 * Scalar.Pull * wheelbaseM) / (v * v);
        double deg = Math.Atan(tanMax) * (180.0 / Math.PI);
        return (float)Math.Max(4.0, Math.Min(maxDeg, deg));
    }

    public static float ComputeLiveRcs(bool anyBayOpen, bool rampOrSkywellOpen, bool gearDown, bool hosePods)
    {
        float rcs = RcsClean;
        if (anyBayOpen || rampOrSkywellOpen) rcs += RcsBayOpenBloom;
        if (gearDown) rcs += RcsGearDownDelta;
        if (hosePods) rcs += RcsHosePods;
        return rcs;
    }

    public static Cb43PropulsionState ComputeAdaptivePropulsion(Cb43EngineMode mode, float throttle01, float mach)
    {
        float t = Math.Max(0f, Math.Min(1f, throttle01));
        if (t > 0.92f)
            return new Cb43PropulsionState(WetFuelScale, WetIrScale, true, "WATER INJ");

        bool wantEco = mode == Cb43EngineMode.EcoCruise ||
            (mode == Cb43EngineMode.Auto && t <= 0.78f && mach < 0.85f);
        if (wantEco)
            return new Cb43PropulsionState(EcoFuelScale, EcoIrScale, false, "3-STRM ECO");

        return new Cb43PropulsionState(DashFuelScale, DashIrScale, false, "MAX DRY");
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

/// <summary>What the hold is fitted for; the bomb bays forward of it stay armed in every role.</summary>
internal enum Cb43Role : byte
{
    Bomber = 0,
    Airlifter = 1,
    Tanker = 2,
}

internal enum Cb43EngineMode : byte
{
    Auto = 0,
    EcoCruise = 1,
    MaxDry = 2,
}

internal readonly struct Cb43PropulsionState
{
    public readonly float FuelBurnScale;
    public readonly float IrScale;
    public readonly bool WaterInjection;
    public readonly string RegimeLabel;

    public Cb43PropulsionState(float fuelBurnScale, float irScale, bool waterInjection, string regimeLabel)
    {
        FuelBurnScale = fuelBurnScale;
        IrScale = irScale;
        WaterInjection = waterInjection;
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
