using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.Airframes.Domain;

internal enum Ch56PodKind : byte
{
    Bare = 0,
    Cargo = 1,
    Assault = 2,
    Farp = 3,
    Gunship = 4,
    EwDrone = 5,
}

internal enum Ch56LiveryKind : byte
{
    BdfCoastalGrey = 0,
    PalaObsidian = 1,
    PalaSereSplinter = 2,
    HalyardCharcoalOchre = 3,
    UnombRelief = 4,
    DaeronIndustrial = 5,
}

internal readonly struct Ch56PartSpec
{
    public readonly string Name;
    public readonly string ParentName;
    public readonly float MassKg;
    public readonly bool Critical;
    public readonly float PierceFactor;
    public readonly float BlastFactor;
    public readonly float FireFactor;
    public readonly float WingArea;
    public readonly float DragArea;

    public Ch56PartSpec(
        string name,
        string parentName,
        float massKg,
        bool critical,
        float pierceFactor = 1.0f,
        float blastFactor = 1.0f,
        float fireFactor = 1.0f,
        float wingArea = 0f,
        float dragArea = 0f)
    {
        Name = name;
        ParentName = parentName;
        MassKg = massKg;
        Critical = critical;
        PierceFactor = pierceFactor;
        BlastFactor = blastFactor;
        FireFactor = fireFactor;
        WingArea = wingArea;
        DragArea = dragArea;
    }
}

internal readonly struct Ch56TankSpec
{
    public readonly string HostPartName;
    public readonly float CapacityKg;

    public Ch56TankSpec(string hostPartName, float capacityKg)
    {
        HostPartName = hostPartName;
        CapacityKg = capacityKg;
    }
}

internal readonly struct Ch56PodSpec
{
    public readonly Ch56PodKind Kind;
    public readonly string MountKey;
    public readonly string PrefabName;
    public readonly string AltPrefabName;
    public readonly string ShortLabel;
    public readonly string DisplayName;
    public readonly int SlotIndex;
    public readonly bool IsUnitCargo;
    public readonly float TareMassKg;
    public readonly float PayloadMassKg;
    public readonly float EmptyDragAdd;
    public readonly float RcsAdd;
    public readonly float EmptyCost;
    public readonly float DeltaCgFullM;
    public readonly float DeltaCgDryM;
    public readonly float FwdRotorSharePct;
    public readonly bool UnlocksAllFourStubs;
    public readonly string StripButtonLabel;
    public readonly string StripSubtitle;

    public Ch56PodSpec(
        Ch56PodKind kind,
        string mountKey,
        string prefabName,
        string altPrefabName,
        string shortLabel,
        string displayName,
        int slotIndex,
        bool isUnitCargo,
        float tareMassKg,
        float payloadMassKg,
        float emptyDragAdd,
        float rcsAdd,
        float emptyCost,
        float deltaCgFullM,
        float deltaCgDryM,
        float fwdRotorSharePct,
        bool unlocksAllFourStubs,
        string stripButtonLabel = "",
        string stripSubtitle = "")
    {
        Kind = kind;
        MountKey = mountKey;
        PrefabName = prefabName;
        AltPrefabName = altPrefabName;
        ShortLabel = shortLabel;
        DisplayName = displayName;
        SlotIndex = slotIndex;
        IsUnitCargo = isUnitCargo;
        TareMassKg = tareMassKg;
        PayloadMassKg = payloadMassKg;
        EmptyDragAdd = emptyDragAdd;
        RcsAdd = rcsAdd;
        EmptyCost = emptyCost;
        DeltaCgFullM = deltaCgFullM;
        DeltaCgDryM = deltaCgDryM;
        FwdRotorSharePct = fwdRotorSharePct;
        UnlocksAllFourStubs = unlocksAllFourStubs;
        StripButtonLabel = stripButtonLabel ?? shortLabel;
        StripSubtitle = stripSubtitle ?? displayName;
    }
}

internal readonly struct Ch56RotorMixOutput
{
    public readonly float FwdCollectiveDelta;
    public readonly float AftCollectiveDelta;
    public readonly float FwdLateralCyclicDelta;
    public readonly float AftLateralCyclicDelta;
    public readonly float EffectivePowerCapKw;

    public Ch56RotorMixOutput(
        float fwdCollectiveDelta,
        float aftCollectiveDelta,
        float fwdLateralCyclicDelta,
        float aftLateralCyclicDelta,
        float effectivePowerCapKw)
    {
        FwdCollectiveDelta = fwdCollectiveDelta;
        AftCollectiveDelta = aftCollectiveDelta;
        FwdLateralCyclicDelta = fwdLateralCyclicDelta;
        AftLateralCyclicDelta = aftLateralCyclicDelta;
        EffectivePowerCapKw = effectivePowerCapKw;
    }
}

internal readonly struct Ch56GearStepResult
{
    public readonly float KneelFraction;
    public readonly float TuckFraction;
    public readonly bool KneelClearedBySafety;
    public readonly float SpineClearanceM;

    public Ch56GearStepResult(
        float kneelFraction,
        float tuckFraction,
        bool kneelClearedBySafety,
        float spineClearanceM)
    {
        KneelFraction = kneelFraction;
        TuckFraction = tuckFraction;
        KneelClearedBySafety = kneelClearedBySafety;
        SpineClearanceM = spineClearanceM;
    }
}

internal static class Ch56Domain
{
    public const string JsonKey = "BS_CH56Condor";
    public const string Code = "CH-56";
    public const string UnitName = "CH-56 Condor";
    public const string Subsystem = "ch56";
    public const string DonorKey = "UtilityHelo1";
    public const int PrefabHash = 0x43483536; // "CH56"

    // Locked shared bundle & asset contract (matches aircraft/ch56/aircraft.toml 100%).
    public const string BundleName = "BoscaliSummer.CH56Condor.ch56.bundle";
    public const string MapIconAsset = "BoscaliSummer.CH56Condor.MapIcon";
    public const string StoresProfileAsset = "BoscaliSummer.CH56Condor.StoresProfile";
    public const string AirframePrefabName = "BS_CH56Condor";

    // Standalone modular pod prefab names inside ch56.bundle.
    public const string CargoPodPrefab = "BS_CH56Pod_Cargo";
    public const string AssaultPodPrefab = "BS_CH56Pod_Assault";
    public const string FarpPodPrefab = "BS_CH56Pod_Farp";
    public const string GunshipPodPrefab = "BS_CH56Pod_Gunship";
    public const string EwDronePodPrefab = "BS_CH56Pod_EwDrone";

    // WeaponMount jsonKeys (Slot 0 & Slot 1).
    public const string SlingRigMountKey = "BS_CH56_SlingRig";
    public const string CargoPodMountKey = "BS_CH56_Pod_Cargo";
    public const string AssaultPodMountKey = "BS_CH56_Pod_Assault";
    public const string FarpPodMountKey = "BS_CH56_Pod_FARP";
    public const string GunshipPodMountKey = "BS_CH56_Pod_Gunship";
    public const string EwDronePodMountKey = "BS_CH56_Pod_EWHive";

    // HardpointSet indices (must stay stable for saved loadouts and presets).
    public const int CargoBaySlot = 0;
    public const int MissionPodSlot = 1;
    public const int StubInboardSlot = 2;
    public const int StubGunshipSlot = 3;
    public const int StubEwSlot = 4;
    public const int HardpointSetCount = 5;

    // Principal geometry & masses (verbatim from blueprints/spec.json).
    public const float LengthHullM = 18.60f;
    public const float LengthTurningM = 30.00f;
    public const float WidthTurningM = 17.60f;
    public const float WidthFoldedM = 5.76f;
    public const float WidthStubM = 5.20f;
    public const float HeightOverallM = 7.75f;
    public const float SpawnOffsetY = 3.25f;
    public const float WheelbaseM = 10.80f;
    public const float TrackM = 5.20f;
    public const float ClearCorridorM = 4.52f;

    public const float EmptyMassKg = 11450f;
    public const float OewKg = 11800f;
    public const float FuelInternalKg = 3600f;
    public const float MaxPayloadKg = 11500f;
    public const float MtowKg = 26500f;

    // Dual counter-rotating tandem rotors & twin FADEC turboshafts.
    public const float RotorDiameterM = 17.60f;
    public const float RotorRadiusM = 8.80f;
    public const float NominalRpm = 230f;
    public const float HubSpacingM = 12.40f;
    public const float FwdHubTiltDeg = 3.5f;
    public const float AftHubTiltDeg = 2.5f;
    public const float CgTrimWindowHalfM = 1.25f;

    public const float EngineMaxKw = 4650f;
    public const float EngineOeiKw = 5100f;
    public const float InstalledKw = 9300f;
    public const float TransmissionTakeoffKw = 8600f;
    public const float TransmissionMcpKw = 7900f;
    public const float EtaTransmission = 0.94f;
    public const float SfcKgPerKwh = 0.255f;

    // Fleet calibration & survivability (armorTier = 1.0f is mandatory).
    public const float ArmorTier = 1.0f;
    public const float RadarSizeBare = 0.60f;
    public const float ValueCredits = 60f;
    public const int RankRequired = 1;
    public const float AircraftGLimit = 2.8f;
    public const float Maneuverability = 3.2f;
    public const float VmaxBareKt = 173.4f;
    public const float VmaxPodKt = 170.0f;
    public const float VmaxSlingKt = 140.0f;
    public const float MaxSpeedMs = 89.205f; // 173.4 kt
    public const float MaxSpeedKmh = 321.14f;
    public const float SlingBreakForceN = 1250000f;
    public const float SlingMaxLengthM = 18.0f;

    // Cargo hold UnitCargo envelope (Slot 0).
    public const float CargoHoldWidthM = 2.48f;
    public const float CargoHoldHeightM = 2.15f;
    public const float CargoHoldLengthM = 7.10f;
    public const float CargoHoldMassLimitKg = 9350f;
    public const int AssaultTroopCount = 24;

    public static readonly string[] LiveryMaterialNames =
    {
        "CH56_Skin_BDF",
        "CH56_Skin_PALA",
        "CH56_Skin_PALASere",
        "CH56_Skin_Halyard",
        "CH56_Skin_UNOMB",
        "CH56_Skin_Daeron",
    };

    public static readonly string[] LiveryDisplayNames =
    {
        "BDF Coastal Utility Grey",
        "PALA Matte Obsidian",
        "PALA Sere Ochre Splinter",
        "Halyard Charcoal & Ochre",
        "UNOMB Typhoon Relief",
        "Daeron Offshore Industrial",
    };

    public const string DamageSkinMaterialName = "CH56_Skin_Dmg";

    // Exact 23 AeroParts from spec.json summing strictly to 11,450 kg bare empty mass.
    // Toughened selectively via ArmorProperties (pierce/blast/fire tolerances), NEVER via armorTier.
    public static readonly Ch56PartSpec[] ExteriorParts =
    {
        new Ch56PartSpec("Fuselage_Spine", null, 2830f, critical: true, pierceFactor: 1.55f, blastFactor: 1.65f, fireFactor: 1.45f, wingArea: 3.20f, dragArea: 0.95f),
        new Ch56PartSpec("Fuselage_Cockpit", "Fuselage_Spine", 1520f, critical: true, pierceFactor: 1.85f, blastFactor: 1.90f, fireFactor: 1.60f, wingArea: 1.40f, dragArea: 0.62f),
        new Ch56PartSpec("Canopy_Fwd", "Fuselage_Cockpit", 140f, critical: false, pierceFactor: 1.15f, blastFactor: 1.15f, fireFactor: 1.10f),
        new Ch56PartSpec("Canopy_Crane", "Fuselage_Cockpit", 110f, critical: false, pierceFactor: 1.10f, blastFactor: 1.10f, fireFactor: 1.05f),
        new Ch56PartSpec("Pylon_Fwd", "Fuselage_Cockpit", 620f, critical: true, pierceFactor: 1.50f, blastFactor: 1.60f, fireFactor: 1.40f, wingArea: 0.80f, dragArea: 0.24f),
        new Ch56PartSpec("Rotor_Fwd", "Pylon_Fwd", 580f, critical: false, pierceFactor: 1.25f, blastFactor: 1.30f, fireFactor: 1.20f),
        new Ch56PartSpec("SyncShaft_Dorsal", "Fuselage_Spine", 520f, critical: true, pierceFactor: 1.60f, blastFactor: 1.70f, fireFactor: 1.50f, wingArea: 0.40f, dragArea: 0.14f),
        new Ch56PartSpec("Pylon_Aft", "Fuselage_Spine", 1040f, critical: true, pierceFactor: 1.55f, blastFactor: 1.65f, fireFactor: 1.45f, wingArea: 2.10f, dragArea: 0.56f),
        new Ch56PartSpec("AftStab_L", "Pylon_Aft", 110f, critical: false, pierceFactor: 1.00f, blastFactor: 1.00f, fireFactor: 1.00f, wingArea: 2.85f, dragArea: 0.08f),
        new Ch56PartSpec("AftStab_R", "Pylon_Aft", 110f, critical: false, pierceFactor: 1.00f, blastFactor: 1.00f, fireFactor: 1.00f, wingArea: 2.85f, dragArea: 0.08f),
        new Ch56PartSpec("Rotor_Aft", "Pylon_Aft", 580f, critical: false, pierceFactor: 1.25f, blastFactor: 1.30f, fireFactor: 1.20f),
        new Ch56PartSpec("EnginePod_L", "Pylon_Aft", 630f, critical: false, pierceFactor: 1.45f, blastFactor: 1.55f, fireFactor: 1.50f, wingArea: 0.65f, dragArea: 0.26f),
        new Ch56PartSpec("EnginePod_R", "Pylon_Aft", 630f, critical: false, pierceFactor: 1.45f, blastFactor: 1.55f, fireFactor: 1.50f, wingArea: 0.65f, dragArea: 0.26f),
        new Ch56PartSpec("StubWing_L", "Fuselage_Spine", 225f, critical: false, pierceFactor: 1.20f, blastFactor: 1.20f, fireFactor: 1.15f, wingArea: 2.40f, dragArea: 0.12f),
        new Ch56PartSpec("StubWing_R", "Fuselage_Spine", 225f, critical: false, pierceFactor: 1.20f, blastFactor: 1.20f, fireFactor: 1.15f, wingArea: 2.40f, dragArea: 0.12f),
        new Ch56PartSpec("Sponson_FL", "Fuselage_Cockpit", 145f, critical: false, pierceFactor: 1.15f, blastFactor: 1.20f, fireFactor: 1.10f, wingArea: 0.25f, dragArea: 0.14f),
        new Ch56PartSpec("Sponson_FR", "Fuselage_Cockpit", 145f, critical: false, pierceFactor: 1.15f, blastFactor: 1.20f, fireFactor: 1.10f, wingArea: 0.25f, dragArea: 0.14f),
        new Ch56PartSpec("Sponson_RL", "Pylon_Aft", 155f, critical: false, pierceFactor: 1.15f, blastFactor: 1.20f, fireFactor: 1.10f, wingArea: 0.25f, dragArea: 0.14f),
        new Ch56PartSpec("Sponson_RR", "Pylon_Aft", 155f, critical: false, pierceFactor: 1.15f, blastFactor: 1.20f, fireFactor: 1.10f, wingArea: 0.25f, dragArea: 0.14f),
        new Ch56PartSpec("Gear_FL", "Sponson_FL", 245f, critical: false, pierceFactor: 1.15f, blastFactor: 1.15f, fireFactor: 1.00f, wingArea: 0f, dragArea: 0.06f),
        new Ch56PartSpec("Gear_FR", "Sponson_FR", 245f, critical: false, pierceFactor: 1.15f, blastFactor: 1.15f, fireFactor: 1.00f, wingArea: 0f, dragArea: 0.06f),
        new Ch56PartSpec("Gear_RL", "Sponson_RL", 245f, critical: false, pierceFactor: 1.15f, blastFactor: 1.15f, fireFactor: 1.00f, wingArea: 0f, dragArea: 0.06f),
        new Ch56PartSpec("Gear_RR", "Sponson_RR", 245f, critical: false, pierceFactor: 1.15f, blastFactor: 1.15f, fireFactor: 1.00f, wingArea: 0f, dragArea: 0.06f),
    };

    // Three crashworthy OBIGGS fuel cells summing strictly to 3,600 kg.
    public static readonly Ch56TankSpec[] FuelTanks =
    {
        new Ch56TankSpec("Fuselage_Spine", 1400f),
        new Ch56TankSpec("SyncShaft_Dorsal", 1200f),
        new Ch56TankSpec("Pylon_Aft", 1000f),
    };

    public static readonly Ch56PodSpec[] Pods =
    {
        new Ch56PodSpec(
            Ch56PodKind.Bare, SlingRigMountKey, string.Empty, string.Empty,
            "0 · Bare Crane", "Bare Skycrane (11.5t Sling Rig)",
            MissionPodSlot, isUnitCargo: false, tareMassKg: 0f, payloadMassKg: 11500f,
            emptyDragAdd: 0.00f, rcsAdd: 0.00f, emptyCost: 0f,
            deltaCgFullM: -0.300f, deltaCgDryM: -0.462f, fwdRotorSharePct: 52.42f, unlocksAllFourStubs: false,
            stripButtonLabel: "0 · BARE", stripSubtitle: "BARE · 11.5t Sling + 2 Stubs"),
        new Ch56PodSpec(
            Ch56PodKind.Cargo, CargoPodMountKey, CargoPodPrefab, "BS_CH56_Pod_Cargo",
            "1 · Cargo Hold", "Cargo & Vehicle Hold (UnitCargo)",
            CargoBaySlot, isUnitCargo: true, tareMassKg: 2150f, payloadMassKg: 9350f,
            emptyDragAdd: 0.60f, rcsAdd: 0.35f, emptyCost: 6f,
            deltaCgFullM: -0.300f, deltaCgDryM: -0.462f, fwdRotorSharePct: 52.42f, unlocksAllFourStubs: false,
            stripButtonLabel: "1 · CARGO", stripSubtitle: "CARGO · UnitCargo Hold"),
        new Ch56PodSpec(
            Ch56PodKind.Assault, AssaultPodMountKey, AssaultPodPrefab, "BS_CH56_Pod_Assault",
            "2 · Assault/CSAR", "Air-Assault & CSAR Pod (24 Troops)",
            MissionPodSlot, isUnitCargo: false, tareMassKg: 2200f, payloadMassKg: 2800f,
            emptyDragAdd: 0.60f, rcsAdd: 0.28f, emptyCost: 8f,
            deltaCgFullM: -0.157f, deltaCgDryM: -0.367f, fwdRotorSharePct: 51.27f, unlocksAllFourStubs: false,
            stripButtonLabel: "2 · ASSAULT", stripSubtitle: "ASSAULT · 24 Troops + 2 Stubs"),
        new Ch56PodSpec(
            Ch56PodKind.Farp, FarpPodMountKey, FarpPodPrefab, "BS_CH56_Pod_FARP",
            "3 · Mobile FARP", "Mobile FARP & Tanker Pod (5t Fuel / 3.2t Supply)",
            MissionPodSlot, isUnitCargo: false, tareMassKg: 2100f, payloadMassKg: 8200f,
            emptyDragAdd: 0.60f, rcsAdd: 0.32f, emptyCost: 14f,
            deltaCgFullM: -0.216f, deltaCgDryM: -0.388f, fwdRotorSharePct: 51.74f, unlocksAllFourStubs: false,
            stripButtonLabel: "3 · FARP", stripSubtitle: "FARP · 5t Fuel/Rearm/Repair"),
        new Ch56PodSpec(
            Ch56PodKind.Gunship, GunshipPodMountKey, GunshipPodPrefab, "BS_CH56_Pod_Gunship",
            "4 · Heavy Gunship", "Heavy Gunship Pod (30mm Turret + 4 Stubs)",
            MissionPodSlot, isUnitCargo: false, tareMassKg: 2350f, payloadMassKg: 1250f,
            emptyDragAdd: 0.95f, rcsAdd: 0.30f, emptyCost: 22f,
            deltaCgFullM: -0.236f, deltaCgDryM: -0.439f, fwdRotorSharePct: 51.90f, unlocksAllFourStubs: true,
            stripButtonLabel: "4 · GUNSHIP", stripSubtitle: "GUNSHIP · 30mm + 4 Heavy Stubs"),
        new Ch56PodSpec(
            Ch56PodKind.EwDrone, EwDronePodMountKey, EwDronePodPrefab, "BS_CH56_Pod_EWHive",
            "5 · EW/Drone Hive", "EW / C4ISR & 12-Tube Drone Hive (+4 Stubs)",
            MissionPodSlot, isUnitCargo: false, tareMassKg: 2400f, payloadMassKg: 900f,
            emptyDragAdd: 0.80f, rcsAdd: 0.25f, emptyCost: 26f,
            deltaCgFullM: -0.112f, deltaCgDryM: -0.318f, fwdRotorSharePct: 50.90f, unlocksAllFourStubs: true,
            stripButtonLabel: "5 · EW HIVE", stripSubtitle: "EW HIVE · 360° AESA + 12 UAV + 4 Stubs"),
    };

    public static Ch56PodSpec GetPodSpec(Ch56PodKind kind)
    {
        int idx = (int)kind;
        return idx >= 0 && idx < Pods.Length ? Pods[idx] : Pods[0];
    }

    public static Ch56LiveryKind ResolveLivery(string factionName, string liveryName)
    {
        if (!string.IsNullOrEmpty(liveryName))
        {
            if (ContainsCI(liveryName, "Sere") || ContainsCI(liveryName, "Ochre") && ContainsCI(liveryName, "PALA"))
                return Ch56LiveryKind.PalaSereSplinter;
            if (ContainsCI(liveryName, "Obsidian") || ContainsCI(liveryName, "PALA") || ContainsCI(liveryName, "Primeva"))
                return Ch56LiveryKind.PalaObsidian;
            if (ContainsCI(liveryName, "Halyard"))
                return Ch56LiveryKind.HalyardCharcoalOchre;
            if (ContainsCI(liveryName, "UNOMB") || ContainsCI(liveryName, "Relief") || ContainsCI(liveryName, "Typhoon"))
                return Ch56LiveryKind.UnombRelief;
            if (ContainsCI(liveryName, "Daeron") || ContainsCI(liveryName, "Offshore") || ContainsCI(liveryName, "Industrial"))
                return Ch56LiveryKind.DaeronIndustrial;
            if (ContainsCI(liveryName, "BDF") || ContainsCI(liveryName, "Coastal") || ContainsCI(liveryName, "Boscali"))
                return Ch56LiveryKind.BdfCoastalGrey;
        }
        if (!string.IsNullOrEmpty(factionName))
        {
            if (ContainsCI(factionName, "PALA") || ContainsCI(factionName, "Primeva"))
                return Ch56LiveryKind.PalaObsidian;
            if (ContainsCI(factionName, "Halyard"))
                return Ch56LiveryKind.HalyardCharcoalOchre;
        }
        return Ch56LiveryKind.BdfCoastalGrey;
    }

    private static bool ContainsCI(string text, string value) =>
        text != null && text.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;
}

internal static class Ch56PodRules
{
    public const string CargoBaySetName = "SPINE BAY · CARGO HOLD (UnitCargo)";
    public const string MissionPodSetName = "SPINE BAY · MODULAR MISSION POD";
    public const string StubInboardSetName = "STUB INBOARD (L1/R1) · UTILITY / ESCORT";
    public const string StubGunshipSetName = "STUB HEAVY ORDNANCE (L1/L2/R1/R2) · GUNSHIP";
    public const string StubEwSetName = "STUB EW & DRONE RAILS (L1/L2/R1/R2) · EW HIVE";

    public static readonly byte[][] PrecludedSets =
    {
        new byte[] { Ch56Domain.MissionPodSlot },
        new byte[] { Ch56Domain.CargoBaySlot },
        new byte[] { Ch56Domain.StubGunshipSlot, Ch56Domain.StubEwSlot },
        new byte[] { Ch56Domain.StubInboardSlot, Ch56Domain.StubEwSlot },
        new byte[] { Ch56Domain.StubInboardSlot, Ch56Domain.StubGunshipSlot },
    };

    // Allowed stub mounts per pod kind (includes both blueprint/spec keys and verified Nuclear Option v0.35 / Boscali Summer keys).
    public static readonly string[] BareStubInboardKeys =
    {
        "VG_DropTank_Helo", "VG_DropTank_Light", "VG_DropTank_Heavy",
        "CM_Dispenser_Pod", "ECMPod1", "VG_Aegis_Pod", "VG_AleX_Pod", "VG_Veil_Pod",
    };

    public static readonly string[] CargoStubInboardKeys =
    {
        "CM_Dispenser_Pod", "DIRCM_Aux_Pod", "ECMPod1", "VG_Aegis_Pod", "VG_AleX_Pod", "VG_Veil_Pod",
    };

    public static readonly string[] AssaultStubInboardKeys =
    {
        "GunPod_20mm", "gunpod_20mm", "VG_Hailstorm_Pod",
        "RocketPod_70mm_x19", "RocketPod1_single", "Rocket2_4Pod", "VG_Hornet_Pod",
        "CM_Dispenser_Pod", "ECMPod1", "VG_Aegis_Pod", "VG_AleX_Pod",
    };

    public static readonly string[] FarpStubInboardKeys =
    {
        "VG_DropTank_Helo", "VG_DropTank_Light", "VG_DropTank_Heavy",
        "SupplyCanister_Pod", "VG_Hadrian_Single", "VG_Hadrian_Pallet",
    };

    public static readonly string[] GunshipAllStubKeys =
    {
        "AGM48_x4", "AGM1_quad", "AGM1_triple", "AGM1_double", "AGM2_6Pod", "AGM_heavy_single",
        "RocketPod_70mm_x19", "RocketPod1_triple", "RocketPod1_single", "Rocket2_4Pod", "VG_Hornet_Pod", "VG_Wasp_Pod",
        "GunPod_30mm", "gun_30mm_rotary_pod", "GunPod_20mm", "gunpod_20mm", "VG_Hailstorm_Pod",
        "PAV1_Glide_x2", "bomb_250_glide_double", "bomb_250_glide_single", "bomb_125_double",
        "IRM_SelfDef_x2", "IRMS1_double", "AAM1_double",
    };

    public static readonly string[] EwDroneAllStubKeys =
    {
        "JammingPod1", "ECMPod1",
        "ARM1_Single", "ARM1_single", "ARM2_single",
        "VG_Kestrel_Rail", "VG_Kestrel_Sled", "VG_Glaive2D_Sled",
        "VG_Wasp_Pod", "VG_Aegis_Pod", "VG_AleX_Pod", "VG_Veil_Pod", "VG_Blackout_Single",
    };

    // Union of all Slot 2 inboard utility/escort options built onto the HardpointSet.
    public static readonly string[] Slot2UnionKeys =
    {
        "VG_DropTank_Helo", "VG_DropTank_Light", "VG_DropTank_Heavy",
        "CM_Dispenser_Pod", "DIRCM_Aux_Pod", "ECMPod1", "VG_Aegis_Pod", "VG_AleX_Pod", "VG_Veil_Pod",
        "SupplyCanister_Pod", "VG_Hadrian_Single", "VG_Hadrian_Pallet",
        "GunPod_20mm", "gunpod_20mm", "VG_Hailstorm_Pod",
        "RocketPod_70mm_x19", "RocketPod1_single", "Rocket2_4Pod", "VG_Hornet_Pod",
    };

    public static bool IsCh56HardpointSetName(string setName) =>
        string.Equals(setName, CargoBaySetName, StringComparison.Ordinal) ||
        string.Equals(setName, MissionPodSetName, StringComparison.Ordinal) ||
        string.Equals(setName, StubInboardSetName, StringComparison.Ordinal) ||
        string.Equals(setName, StubGunshipSetName, StringComparison.Ordinal) ||
        string.Equals(setName, StubEwSetName, StringComparison.Ordinal);

    public static int SlotIndexFromSetName(string setName)
    {
        if (string.Equals(setName, CargoBaySetName, StringComparison.Ordinal)) return Ch56Domain.CargoBaySlot;
        if (string.Equals(setName, MissionPodSetName, StringComparison.Ordinal)) return Ch56Domain.MissionPodSlot;
        if (string.Equals(setName, StubInboardSetName, StringComparison.Ordinal)) return Ch56Domain.StubInboardSlot;
        if (string.Equals(setName, StubGunshipSetName, StringComparison.Ordinal)) return Ch56Domain.StubGunshipSlot;
        if (string.Equals(setName, StubEwSetName, StringComparison.Ordinal)) return Ch56Domain.StubEwSlot;
        return -1;
    }

    public static bool IsCustomPodMountKey(string key) =>
        string.Equals(key, Ch56Domain.SlingRigMountKey, StringComparison.Ordinal) ||
        string.Equals(key, Ch56Domain.CargoPodMountKey, StringComparison.Ordinal) ||
        string.Equals(key, Ch56Domain.AssaultPodMountKey, StringComparison.Ordinal) ||
        string.Equals(key, Ch56Domain.FarpPodMountKey, StringComparison.Ordinal) ||
        string.Equals(key, Ch56Domain.GunshipPodMountKey, StringComparison.Ordinal) ||
        string.Equals(key, Ch56Domain.EwDronePodMountKey, StringComparison.Ordinal);

    public static Ch56PodKind DetectActivePod(string slot0Key, string slot1Key)
    {
        if (!string.IsNullOrEmpty(slot0Key) &&
            (string.Equals(slot0Key, Ch56Domain.CargoPodMountKey, StringComparison.Ordinal) ||
             string.Equals(slot0Key, "UnitCargo", StringComparison.Ordinal)))
            return Ch56PodKind.Cargo;

        if (!string.IsNullOrEmpty(slot1Key))
        {
            if (string.Equals(slot1Key, Ch56Domain.AssaultPodMountKey, StringComparison.Ordinal)) return Ch56PodKind.Assault;
            if (string.Equals(slot1Key, Ch56Domain.FarpPodMountKey, StringComparison.Ordinal)) return Ch56PodKind.Farp;
            if (string.Equals(slot1Key, Ch56Domain.GunshipPodMountKey, StringComparison.Ordinal)) return Ch56PodKind.Gunship;
            if (string.Equals(slot1Key, Ch56Domain.EwDronePodMountKey, StringComparison.Ordinal)) return Ch56PodKind.EwDrone;
            if (string.Equals(slot1Key, Ch56Domain.SlingRigMountKey, StringComparison.Ordinal)) return Ch56PodKind.Bare;
        }
        return Ch56PodKind.Bare;
    }

    public static bool AreSlotsMutuallyExclusive(int slotA, int slotB)
    {
        if (slotA < 0 || slotA >= PrecludedSets.Length || slotB < 0 || slotB >= PrecludedSets.Length || slotA == slotB)
            return false;
        bool aBlocksB = Array.IndexOf(PrecludedSets[slotA], (byte)slotB) >= 0;
        bool bBlocksA = Array.IndexOf(PrecludedSets[slotB], (byte)slotA) >= 0;
        return aBlocksB && bBlocksA;
    }

    public static int ActiveStubSlotForPod(Ch56PodKind pod) => pod switch
    {
        Ch56PodKind.Gunship => Ch56Domain.StubGunshipSlot,
        Ch56PodKind.EwDrone => Ch56Domain.StubEwSlot,
        _ => Ch56Domain.StubInboardSlot,
    };

    public static bool IsHardpointSetAllowed(Ch56PodKind pod, int slotIndex) => slotIndex switch
    {
        Ch56Domain.CargoBaySlot => pod == Ch56PodKind.Cargo || pod == Ch56PodKind.Bare,
        Ch56Domain.MissionPodSlot => pod != Ch56PodKind.Cargo,
        Ch56Domain.StubInboardSlot => pod == Ch56PodKind.Bare || pod == Ch56PodKind.Cargo || pod == Ch56PodKind.Assault || pod == Ch56PodKind.Farp,
        Ch56Domain.StubGunshipSlot => pod == Ch56PodKind.Gunship,
        Ch56Domain.StubEwSlot => pod == Ch56PodKind.EwDrone,
        _ => false,
    };

    /// <summary>
    /// Inverse preclusion check invoked from HardpointSet.BlockedByOtherHardpoint postfix.
    /// Blocks Slot 2 unless Bare/Cargo/Assault/FARP is mounted, blocks Slot 3 unless Gunship is mounted,
    /// and blocks Slot 4 unless EW/Drone-Hive is mounted.
    /// </summary>
    public static bool BlocksHardpointSet(int slotIndex, string slot0Key, string slot1Key)
    {
        Ch56PodKind pod = DetectActivePod(slot0Key, slot1Key);
        return slotIndex switch
        {
            Ch56Domain.StubInboardSlot => pod == Ch56PodKind.Gunship || pod == Ch56PodKind.EwDrone,
            Ch56Domain.StubGunshipSlot => pod != Ch56PodKind.Gunship,
            Ch56Domain.StubEwSlot => pod != Ch56PodKind.EwDrone,
            _ => false,
        };
    }

    public static string[] AllowedStubKeysForPod(Ch56PodKind pod) => pod switch
    {
        Ch56PodKind.Bare => BareStubInboardKeys,
        Ch56PodKind.Cargo => CargoStubInboardKeys,
        Ch56PodKind.Assault => AssaultStubInboardKeys,
        Ch56PodKind.Farp => FarpStubInboardKeys,
        Ch56PodKind.Gunship => GunshipAllStubKeys,
        Ch56PodKind.EwDrone => EwDroneAllStubKeys,
        _ => BareStubInboardKeys,
    };

    public static bool IsStoreAllowedOnStub(Ch56PodKind pod, int slotIndex, string mountKey)
    {
        if (string.IsNullOrEmpty(mountKey)) return true;
        if (slotIndex != ActiveStubSlotForPod(pod)) return false;
        string[] allowed = AllowedStubKeysForPod(pod);
        for (int i = 0; i < allowed.Length; i++)
            if (string.Equals(allowed[i], mountKey, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    /// <summary>
    /// Returns every slot index that must be cleared to keep a 5-slot CH-56 loadout legal for its active spine pod.
    /// </summary>
    public static List<int> FindInvalidSlots(string[] mountKeys)
    {
        var invalid = new List<int>(4);
        if (mountKeys == null || mountKeys.Length < Ch56Domain.HardpointSetCount) return invalid;

        string s0 = mountKeys[Ch56Domain.CargoBaySlot];
        string s1 = mountKeys[Ch56Domain.MissionPodSlot];

        // Slot 0 and Slot 1 mutually exclude each other; Slot 0 Cargo Hold takes precedence if both occupied.
        if (!string.IsNullOrEmpty(s0) && !string.IsNullOrEmpty(s1))
        {
            invalid.Add(Ch56Domain.MissionPodSlot);
            s1 = null;
        }

        Ch56PodKind pod = DetectActivePod(s0, s1);
        for (int slot = Ch56Domain.StubInboardSlot; slot <= Ch56Domain.StubEwSlot; slot++)
        {
            string key = mountKeys[slot];
            if (string.IsNullOrEmpty(key)) continue;
            if (!IsStoreAllowedOnStub(pod, slot, key))
                invalid.Add(slot);
        }
        return invalid;
    }

    public static int[] VisibleSlotsForPod(Ch56PodKind pod) => pod switch
    {
        Ch56PodKind.Cargo => new[] { Ch56Domain.CargoBaySlot, Ch56Domain.StubInboardSlot },
        Ch56PodKind.Gunship => new[] { Ch56Domain.StubGunshipSlot },
        Ch56PodKind.EwDrone => new[] { Ch56Domain.StubEwSlot },
        _ => new[] { Ch56Domain.StubInboardSlot },
    };
}

internal static class Ch56TandemMixerMath
{
    public const float DiffCollectivePitchGain = 0.24f;
    public const float DiffLateralCyclicYawGain = 0.62f;
    public const float LowCollectiveYawBoost = 0.28f;
    public const float TandemYawPedalTorqueNm = 95000f;
    public const float TandemYawDampBaseNmPerRadSec = 120000f;
    public const float TandemYawDampHighSpeedAddNmPerRadSec = 55000f;
    public const float PitchTrimMax = 0.16f;
    public const float PitchTrimIntegratorRate = 0.14f;
    public const float CgCollectiveBiasPerMeter = 0.085f; // +fwd / -aft collective bias per meter forward of X0
    public const float HighSpeedTrimStartMs = 38.0f; // ~74 kt
    public const float HighSpeedTrimFullMs = 82.0f;  // ~159 kt
    public const float HighSpeedPitchTrimMax = -0.055f; // gentle nose-down diff-collective countering forward-rotor blowback
    public const float BlurFadeStartRpm = 0.45f;
    public const float BlurFadeFullRpm = 0.90f;
    public const float SolidBladeHideRpm = 0.82f;
    public const float SolidBladeShowRpm = 0.78f;

    public static float ComputeForwardLoadShare(float deltaCgMeters)
    {
        // Tandem balance: deltaCg < 0 means CG is forward of midpoint X0 -> forward rotor carries > 50%.
        float clamped = Clamp(deltaCgMeters, -Ch56Domain.CgTrimWindowHalfM, Ch56Domain.CgTrimWindowHalfM);
        return Clamp(0.5f - clamped / Ch56Domain.HubSpacingM, 0.35f, 0.65f);
    }

    public static float ComputePodCgTrimBias(Ch56PodKind pod, float fuelFraction01)
    {
        Ch56PodSpec spec = Ch56Domain.GetPodSpec(pod);
        float f = Clamp01(fuelFraction01);
        float deltaCg = spec.DeltaCgDryM + (spec.DeltaCgFullM - spec.DeltaCgDryM) * f;
        // Negative deltaCg (CG forward) requires slightly MORE forward collective (+bias) and LESS aft collective (-bias).
        return Clamp(-deltaCg * CgCollectiveBiasPerMeter, -PitchTrimMax, PitchTrimMax);
    }

    public static float StepPitchTrimIntegrator(
        float currentTrim,
        float pitchCommand,
        float pitchAngleErrorRad,
        bool airborne,
        float dt)
    {
        if (!airborne || dt <= 0f) return MoveTowards(currentTrim, 0f, dt * 0.25f);
        if (Math.Abs(pitchCommand) > 0.25f) return currentTrim;
        float next = currentTrim + Clamp(pitchAngleErrorRad, -0.35f, 0.35f) * PitchTrimIntegratorRate * dt;
        return Clamp(next, -PitchTrimMax, PitchTrimMax);
    }

    public static float ComputeEffectivePowerCapKw(int operableEngineCount)
    {
        if (operableEngineCount <= 0) return 0f;
        if (operableEngineCount == 1) return Ch56Domain.EngineOeiKw; // 5,100 kW 2.5-min OEI cap
        return Ch56Domain.TransmissionTakeoffKw; // 8,600 kW combining gearbox limit
    }

    public static float ComputePerEngineRatingKw(int operableEngineCount) =>
        operableEngineCount == 1 ? Ch56Domain.EngineOeiKw : Ch56Domain.EngineMaxKw;

    /// <summary>
    /// Smooth nose-down differential collective trim bias for 100-160 kt forward cruise,
    /// offsetting tandem forward-rotor flap-back and aft-rotor downwash pitch-up tendency.
    /// </summary>
    public static float ComputeHighSpeedPitchTrim(float forwardAirspeedMs) =>
        HighSpeedPitchTrimMax * SmoothStep(HighSpeedTrimStartMs, HighSpeedTrimFullMs, forwardAirspeedMs);

    /// <summary>
    /// Computes high-speed cruise pitch &amp; roll angular-rate damping offsets for the tandem mixer
    /// (Unity LH angularVelocity: +X = nose down, +Z = roll left).
    /// </summary>
    public static void ComputeHighSpeedDamping(
        float forwardAirspeedMs,
        float localPitchRateRadSec,
        float localRollRateRadSec,
        out float pitchCollectiveDamp,
        out float rollCyclicDamp)
    {
        float hs = SmoothStep(40f, 80f, forwardAirspeedMs);
        pitchCollectiveDamp = Clamp(localPitchRateRadSec * (0.035f + 0.075f * hs), -0.11f, 0.11f);
        rollCyclicDamp = Clamp(localRollRateRadSec * (0.025f + 0.065f * hs), -0.12f, 0.12f);
    }

    /// <summary>
    /// Computes authoritative tandem-rotor DAFCS yaw control &amp; rate-damping torque (N*m around +Y up)
    /// scaled smoothly by rotor RPM^2 so hover holds zero drift and -20 deg forward cruise tracks straight.
    /// </summary>
    public static float ComputeTandemYawControlNm(
        float yawCommand,
        float localYawRateRadSec,
        float forwardAirspeedMs,
        float rotorRpmRatio)
    {
        float rpm = Clamp01(rotorRpmRatio);
        if (rpm < 0.25f) return 0f;
        float authority = rpm * rpm;
        float hs = SmoothStep(20f, 65f, forwardAirspeedMs);
        float pedalTorque = Clamp(yawCommand, -1f, 1f) * TandemYawPedalTorqueNm * (1f - 0.25f * hs);
        float dampTorque = -localYawRateRadSec * (TandemYawDampBaseNmPerRadSec + TandemYawDampHighSpeedAddNmPerRadSec * hs);
        return Clamp((pedalTorque + dampTorque) * authority, -260000f, 260000f);
    }

    /// <summary>
    /// Smooth Hermite cross-fade multiplier [0..1] for the rotor blur disc across 0.45..0.90 RPM.
    /// Preserves authored blur texture feathered alpha at cruise RPM while fading cleanly from zero during spool-up.
    /// </summary>
    public static float ComputeRotorBlurAlpha(float effectiveRpmRatio) =>
        effectiveRpmRatio < BlurFadeStartRpm ? 0f : SmoothStep(BlurFadeStartRpm, BlurFadeFullRpm, effectiveRpmRatio);

    /// <summary>
    /// Hysteretic solid-blade visibility gate: swaps outer BERP blades out above 0.82 RPM (restoring below 0.78)
    /// while hub caps, swashplates, cuffs, and blur discs remain visible for natural high-RPM motion blur.
    /// </summary>
    public static bool ShouldShowSolidBlades(float effectiveRpmRatio, bool currentlyShown) =>
        currentlyShown ? effectiveRpmRatio < SolidBladeHideRpm : effectiveRpmRatio <= SolidBladeShowRpm;

    public static Ch56RotorMixOutput ComputeMix(
        float pitchInput,
        float yawInput,
        float collectiveInput,
        float cgTrimBias,
        float integratedTrim,
        int operableEngineCount)
    {
        float p = Clamp(pitchInput, -1f, 1f);
        float y = Clamp(yawInput, -1f, 1f);
        float coll = Clamp01(collectiveInput);

        // Positive pitch input (nose up) -> increase forward collective, decrease aft collective.
        float diffColl = p * DiffCollectivePitchGain + Clamp(cgTrimBias + integratedTrim, -PitchTrimMax, PitchTrimMax);

        // Differential lateral cyclic yaw stays authoritative in low-collective descent & autorotation.
        float lowCollFactor = 1f - Clamp01((coll - 0.15f) / 0.45f);
        float yawGain = DiffLateralCyclicYawGain + LowCollectiveYawBoost * lowCollFactor;
        float diffRoll = y * yawGain;

        return new Ch56RotorMixOutput(
            fwdCollectiveDelta: diffColl,
            aftCollectiveDelta: -diffColl,
            fwdLateralCyclicDelta: diffRoll,
            aftLateralCyclicDelta: -diffRoll,
            effectivePowerCapKw: ComputeEffectivePowerCapKw(operableEngineCount));
    }

    /// <summary>
    /// Computes the longitudinal pitching moment (N*m, +pitch-up around starboard +X axis) created by a vertical
    /// rotor lift force applied at hubOffsetZ meters forward of the composite center of mass (Unity +Z forward).
    /// Used when Aircraft.SetSimplePhysics merges AeroPart rigidbodies onto the root RB.
    /// </summary>
    public static float ComputeSimplePhysicsPitchMomentNm(float hubOffsetZMeters, float liftForceNewtons) =>
        -hubOffsetZMeters * liftForceNewtons;

    private static float Clamp(float v, float min, float max) => v < min ? min : (v > max ? max : v);
    private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
    private static float SmoothStep(float edge0, float edge1, float x)
    {
        if (edge1 <= edge0) return x >= edge1 ? 1f : 0f;
        float t = Clamp01((x - edge0) / (edge1 - edge0));
        return t * t * (3f - 2f * t);
    }
    private static float MoveTowards(float cur, float tgt, float maxDelta)
    {
        if (Math.Abs(tgt - cur) <= maxDelta) return tgt;
        return cur + Math.Sign(tgt - cur) * maxDelta;
    }
}

internal static class Ch56GearMath
{
    public const float SpineNormalM = 3.25f;
    public const float SpineKneelM = 2.40f;
    public const float KneelStrokeM = 0.85f;
    public const float KneelMaxGroundSpeedMs = 2.572f; // 5.0 kt
    public const float KneelMaxRadarAltM = 4.25f;
    public const float KneelMaxVerticalSpeedMs = 0.50f;
    public const float KneelDurationSec = 5.0f;
    public const float KneelAutoUnkneelCollective = 0.55f;

    public const float TuckEngageSpeedMs = 30.867f; // 60.0 kt
    public const float TuckReleaseSpeedMs = 23.150f; // 45.0 kt clean untuck hysteresis
    public const float TuckUpM = 1.45f;
    public const float TuckAftM = 0.62f;
    public const float TuckDurationSec = 8.0f;
    public const float TuckDragReductionM2 = 0.55f;

    public static bool CanKneel(bool weightOnWheels, float groundSpeedMs, float radarAltM, float collective) =>
        weightOnWheels &&
        groundSpeedMs <= KneelMaxGroundSpeedMs &&
        radarAltM <= KneelMaxRadarAltM &&
        collective < KneelAutoUnkneelCollective;

    public static bool CanKneelWithMotion(
        bool weightOnWheels,
        float groundSpeedMs,
        float radarAltM,
        float verticalSpeedMs,
        float collective) =>
        CanKneel(weightOnWheels, groundSpeedMs, radarAltM, collective) &&
        Math.Abs(verticalSpeedMs) <= KneelMaxVerticalSpeedMs;

    public static bool ShouldCruiseTuck(bool weightOnWheels, float airspeedMs, float kneelFraction, bool currentlyTucked)
    {
        if (weightOnWheels || kneelFraction > 0.01f) return false;
        float threshold = currentlyTucked ? TuckReleaseSpeedMs : TuckEngageSpeedMs;
        return airspeedMs >= threshold;
    }

    public static Ch56GearStepResult Step(
        float currentKneel,
        float currentTuck,
        bool kneelRequested,
        bool weightOnWheels,
        float groundSpeedMs,
        float airspeedMs,
        float radarAltM,
        float collective,
        float dt) =>
        StepWithMotion(currentKneel, currentTuck, kneelRequested, weightOnWheels, groundSpeedMs, airspeedMs, radarAltM, 0f, collective, dt);

    public static Ch56GearStepResult StepWithMotion(
        float currentKneel,
        float currentTuck,
        bool kneelRequested,
        bool weightOnWheels,
        float groundSpeedMs,
        float airspeedMs,
        float radarAltM,
        float verticalSpeedMs,
        float collective,
        float dt)
    {
        float stepDt = dt > 0f ? dt : 0f;
        bool safeKneel = CanKneelWithMotion(weightOnWheels, groundSpeedMs, radarAltM, verticalSpeedMs, collective);
        bool cleared = kneelRequested && !safeKneel;
        float targetKneel = kneelRequested && safeKneel && currentTuck <= 0.01f ? 1f : 0f;
        float nextKneel = MoveTowards(Clamp01(currentKneel), targetKneel, stepDt / KneelDurationSec);

        bool wantTuck = ShouldCruiseTuck(weightOnWheels, airspeedMs, nextKneel, currentTuck > 0.5f);
        float targetTuck = wantTuck ? 1f : 0f;
        float nextTuck = MoveTowards(Clamp01(currentTuck), targetTuck, stepDt / TuckDurationSec);

        float spineClearance = SpineNormalM - nextKneel * KneelStrokeM;
        return new Ch56GearStepResult(nextKneel, nextTuck, cleared, spineClearance);
    }

    private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
    private static float MoveTowards(float cur, float tgt, float maxDelta)
    {
        if (Math.Abs(tgt - cur) <= maxDelta) return tgt;
        return cur + Math.Sign(tgt - cur) * maxDelta;
    }
}

internal static class Ch56FarpMath
{
    public const float FuelPoolMaxKg = 5000f;
    public const float RearmRepairSupplyMaxKg = 3200f;
    public const float AuraRadiusM = 65f;
    public const float MaxLandedRadarAltM = 4.5f;
    public const float MaxLandedSpeedMs = 3.0f;
    public const float FuelTransferRateKgPerSec = 50f;
    public const float SelfTopUpRateKgPerSec = 25f;
    public const float RearmTickIntervalSec = 4.0f;
    public const float RepairHpPerSec = 8.0f;
    public const float RepairSupplyKgPerHp = 4.0f;

    public static bool CanActivateAura(bool isLanded, float radarAltM, float speedMs, bool disabled) =>
        !disabled &&
        (isLanded || radarAltM <= MaxLandedRadarAltM) &&
        speedMs <= MaxLandedSpeedMs;

    public static bool IsTargetInRange(float distanceMeters) =>
        distanceMeters >= 0f && distanceMeters <= AuraRadiusM;

    public static bool CanServiceUnit(bool targetDisabled, bool isAircraft, float targetRadarAltM, float targetSpeedMs)
    {
        if (targetDisabled) return false;
        if (isAircraft) return targetRadarAltM <= 5.5f && targetSpeedMs <= 3.5f;
        return targetSpeedMs <= 5.0f;
    }

    public static float ComputeFuelTransferKg(float poolRemainingKg, float receiverDeficitKg, float dt, float rateKgPerSec = FuelTransferRateKgPerSec)
    {
        if (poolRemainingKg <= 0f || receiverDeficitKg <= 0f || dt <= 0f || rateKgPerSec <= 0f) return 0f;
        float step = rateKgPerSec * dt;
        float limited = step < receiverDeficitKg ? step : receiverDeficitKg;
        return limited < poolRemainingKg ? limited : poolRemainingKg;
    }

    public static int ComputeRearmRounds(float supplyRemainingKg, float massPerRoundKg, int roundsNeeded, out float supplyUsedKg)
    {
        supplyUsedKg = 0f;
        if (supplyRemainingKg <= 0f || roundsNeeded <= 0) return 0;
        if (massPerRoundKg <= 0.001f) return roundsNeeded;
        int affordable = (int)Math.Floor(supplyRemainingKg / massPerRoundKg);
        int granted = affordable < roundsNeeded ? affordable : roundsNeeded;
        if (granted <= 0) return 0;
        supplyUsedKg = granted * massPerRoundKg;
        return granted;
    }

    public static float ComputeRepairHp(float supplyRemainingKg, float missingHp, float dt, out float supplyUsedKg)
    {
        supplyUsedKg = 0f;
        if (supplyRemainingKg <= 0f || missingHp <= 0f || dt <= 0f) return 0f;
        float maxStepHp = RepairHpPerSec * dt;
        float desiredHp = maxStepHp < missingHp ? maxStepHp : missingHp;
        float maxAffordableHp = supplyRemainingKg / RepairSupplyKgPerHp;
        float grantedHp = desiredHp < maxAffordableHp ? desiredHp : maxAffordableHp;
        if (grantedHp <= 0f) return 0f;
        supplyUsedKg = grantedHp * RepairSupplyKgPerHp;
        return grantedHp;
    }
}

internal static class Ch56EwHiveMath
{
    public const int DroneTubeCount = 12;
    public const float LaunchCooldownSec = 1.5f;
    public const float RadomeDeployDurationSec = 4.0f;
    public const float RadomeDropM = 0.45f;
    public const float RadomeMinRadarAltM = 5.0f;
    public const float ExtraPowerCapacitance = 160f;
    public const float ExtraChargeRate = 12f;
    public const float BaseRadarRangeM = 75000f;

    public static bool CanDeployRadome(bool isLanded, float radarAltM, float kneelFraction) =>
        !isLanded && radarAltM >= RadomeMinRadarAltM && kneelFraction <= 0.01f;

    public static bool TryLaunchTube(int tubesRemaining, float timeSinceLastLaunchSec, bool radomeDeployed, out int nextTubesRemaining)
    {
        nextTubesRemaining = tubesRemaining;
        if (!radomeDeployed || tubesRemaining <= 0 || timeSinceLastLaunchSec < LaunchCooldownSec)
            return false;
        nextTubesRemaining = tubesRemaining - 1;
        return true;
    }
}

internal static class Ch56DamageRules
{
    public const float MaxPartHp = 100f;
    public const float SkinDamageThresholdRatio = 0.65f;
    public const float CanopyCrackThresholdRatio = 0.75f;
    public const float NacelleKillHp = 20f;
    public const float DrivetrainDegradeStartHp = 60f;
    public const float DrivetrainMinIntactFactor = 0.55f;
    public const float SyncShaftDetachedFactor = 0.35f;
    public const float FwdPylonDetachedFactor = 0.45f;
    public const float AftPylonDetachedFactor = 0.0f;
    public const float SpinePodDetachHp = 15f;
    public const string CanopyDamageNodeName = "Canopy_Dmg";

    public static bool ShouldSwapDamageSkin(float hitPoints, float maxHitPoints = MaxPartHp) =>
        maxHitPoints > 0f && hitPoints < maxHitPoints * SkinDamageThresholdRatio;

    public static bool ShouldActivateCrackedCanopy(float canopyFwdHp, float cockpitHp, float maxHitPoints = MaxPartHp) =>
        maxHitPoints > 0f &&
        (canopyFwdHp < maxHitPoints * CanopyCrackThresholdRatio ||
         cockpitHp < maxHitPoints * CanopyCrackThresholdRatio);

    public static bool ShouldKillEngineForNacelle(float nacelleHp, bool nacelleDetached) =>
        nacelleDetached || nacelleHp <= NacelleKillHp;

    public static bool ShouldEngageOei(int operableEngineCount) => operableEngineCount == 1;

    public static bool ShouldCascadeSpinePodDamage(float spineHp, bool spineDetached) =>
        spineDetached || spineHp <= SpinePodDetachHp;

    /// <summary>
    /// Computes the remaining combining-transmission torque capacity factor [0..1]
    /// as SyncShaft_Dorsal, Pylon_Fwd, or Pylon_Aft sustain combat damage or detach.
    /// </summary>
    public static float ComputeTransmissionIntegrityFactor(
        float syncShaftHp,
        bool syncShaftDetached,
        float fwdPylonHp,
        bool fwdPylonDetached,
        float aftPylonHp,
        bool aftPylonDetached)
    {
        if (aftPylonDetached) return AftPylonDetachedFactor;
        if (syncShaftDetached) return SyncShaftDetachedFactor;
        if (fwdPylonDetached) return FwdPylonDetachedFactor;

        float minHp = syncShaftHp;
        if (fwdPylonHp < minHp) minHp = fwdPylonHp;
        if (aftPylonHp < minHp) minHp = aftPylonHp;
        if (minHp < 0f) minHp = 0f;
        if (minHp >= DrivetrainDegradeStartHp) return 1.0f;

        float frac = minHp / DrivetrainDegradeStartHp;
        return DrivetrainMinIntactFactor + (1.0f - DrivetrainMinIntactFactor) * frac;
    }

    public static float ComputeEffectiveDrivetrainCapKw(
        int operableEngineCount,
        float syncShaftHp,
        bool syncShaftDetached,
        float fwdPylonHp,
        bool fwdPylonDetached,
        float aftPylonHp,
        bool aftPylonDetached)
    {
        float baseKw = Ch56TandemMixerMath.ComputeEffectivePowerCapKw(operableEngineCount);
        float factor = ComputeTransmissionIntegrityFactor(
            syncShaftHp, syncShaftDetached,
            fwdPylonHp, fwdPylonDetached,
            aftPylonHp, aftPylonDetached);
        return baseKw * factor;
    }

    /// <summary>
    /// Parses a fracture insert transform name (supporting both "&lt;PartName&gt;_Stump"/"_Piece" and
    /// "Break_&lt;PartName&gt;_Stump"/"_Piece", plus nacelle/tailcone aliases) into its raw seam key,
    /// owning CH-56 AeroPart name, and side flag.
    /// </summary>
    public static bool TryParseFractureInsertName(
        string nodeName,
        out string seamKey,
        out string partName,
        out bool isStump)
    {
        seamKey = null;
        partName = null;
        isStump = false;
        if (string.IsNullOrEmpty(nodeName)) return false;

        string stem;
        if (nodeName.EndsWith("_Stump", StringComparison.OrdinalIgnoreCase))
        {
            stem = nodeName.Substring(0, nodeName.Length - "_Stump".Length);
            isStump = true;
        }
        else if (nodeName.EndsWith("_Piece", StringComparison.OrdinalIgnoreCase))
        {
            stem = nodeName.Substring(0, nodeName.Length - "_Piece".Length);
            isStump = false;
        }
        else
        {
            return false;
        }

        if (stem.StartsWith("Break_", StringComparison.OrdinalIgnoreCase))
            stem = stem.Substring("Break_".Length);
        if (stem.StartsWith("BS_CH56_", StringComparison.OrdinalIgnoreCase))
            stem = stem.Substring("BS_CH56_".Length);
        if (string.IsNullOrEmpty(stem)) return false;

        seamKey = stem;
        partName = ResolvePartNameForFractureStem(stem);
        return !string.IsNullOrEmpty(partName);
    }

    public static string ResolvePartNameForFractureStem(string stem)
    {
        if (string.IsNullOrEmpty(stem)) return null;

        for (int i = 0; i < Ch56Domain.ExteriorParts.Length; i++)
        {
            string candidate = Ch56Domain.ExteriorParts[i].Name;
            if (string.Equals(candidate, stem, StringComparison.OrdinalIgnoreCase))
                return candidate;
        }

        if (string.Equals(stem, "EngineNacelle_L", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(stem, "Nacelle_L", StringComparison.OrdinalIgnoreCase))
            return "EnginePod_L";
        if (string.Equals(stem, "EngineNacelle_R", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(stem, "Nacelle_R", StringComparison.OrdinalIgnoreCase))
            return "EnginePod_R";
        if (string.Equals(stem, "Tailcone_Aft", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(stem, "Tailcone", StringComparison.OrdinalIgnoreCase))
            return "Pylon_Aft";
        if (string.Equals(stem, "Cockpit", StringComparison.OrdinalIgnoreCase))
            return "Fuselage_Cockpit";
        if (string.Equals(stem, "Spine", StringComparison.OrdinalIgnoreCase))
            return "Fuselage_Spine";

        return null;
    }

    public static string ResolveParentPartName(string childPartName)
    {
        if (string.IsNullOrEmpty(childPartName)) return null;
        for (int i = 0; i < Ch56Domain.ExteriorParts.Length; i++)
        {
            if (string.Equals(Ch56Domain.ExteriorParts[i].Name, childPartName, StringComparison.OrdinalIgnoreCase))
                return Ch56Domain.ExteriorParts[i].ParentName;
        }
        return null;
    }

    public static bool IsCanopyDamageNodeName(string nodeName)
    {
        if (string.IsNullOrEmpty(nodeName)) return false;
        return string.Equals(nodeName, CanopyDamageNodeName, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(nodeName, "Canopy_Fwd_Dmg", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(nodeName, "Canopy_Crane_Dmg", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsDamageOrFractureAuxNodeName(string nodeName)
    {
        if (string.IsNullOrEmpty(nodeName)) return false;
        return nodeName.EndsWith("_Stump", StringComparison.OrdinalIgnoreCase) ||
               nodeName.EndsWith("_Piece", StringComparison.OrdinalIgnoreCase) ||
               nodeName.EndsWith("_Dmg", StringComparison.OrdinalIgnoreCase);
    }
}
