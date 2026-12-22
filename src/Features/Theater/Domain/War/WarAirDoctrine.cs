using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Ai.Tactical;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain.War;

internal readonly struct WarAirShapeSpec
{
    public readonly WarAirPackageKind Kind;
    public readonly WarFormationSize Size;
    public readonly string PrimaryFormationId;
    public readonly string EscortFormationId;
    public readonly int PrimaryCount;
    public readonly int EscortCount;
    public readonly bool IsRotary;
    public readonly float SpacingM;
    public readonly float CruiseAltitudeM;
    public readonly float OrbitRadiusM;
    public readonly float TargetScanRangeM;
    public readonly float EngageZoneRadiusM;
    public readonly float MissionDurationS;

    public int TotalCount => PrimaryCount + EscortCount;
    public bool HasSplitEscort => EscortCount > 0 && !string.IsNullOrEmpty(EscortFormationId);

    public WarAirShapeSpec(
        WarAirPackageKind kind,
        WarFormationSize size,
        string primaryFormationId,
        string escortFormationId,
        int primaryCount,
        int escortCount,
        bool isRotary,
        float spacingM,
        float cruiseAltitudeM,
        float orbitRadiusM,
        float targetScanRangeM,
        float engageZoneRadiusM,
        float missionDurationS)
    {
        Kind = kind;
        Size = size;
        PrimaryFormationId = primaryFormationId ?? string.Empty;
        EscortFormationId = escortFormationId ?? string.Empty;
        PrimaryCount = primaryCount;
        EscortCount = escortCount;
        IsRotary = isRotary;
        SpacingM = spacingM;
        CruiseAltitudeM = cruiseAltitudeM;
        OrbitRadiusM = orbitRadiusM;
        TargetScanRangeM = targetScanRangeM;
        EngageZoneRadiusM = engageZoneRadiusM;
        MissionDurationS = missionDurationS;
    }
}

internal readonly struct WarAirframeCandidate
{
    public readonly int Index;
    public readonly string JsonKey;
    public readonly string UnitName;
    public readonly float AntiAir;
    public readonly float AntiSurface;
    public readonly float AntiRadar;
    public readonly float TakeoffSpeed;
    public readonly float MaxSpeed;
    public readonly float Cost;
    public readonly bool IsRotary;
    public readonly bool IsTransport;
    public readonly bool CanSlingLoad;
    public readonly bool HasJammerOrArm;
    public readonly bool CanBaseSpawn;
    public readonly int AvailableSupply;

    public WarAirframeCandidate(
        int index,
        string jsonKey,
        string unitName,
        float antiAir,
        float antiSurface,
        float antiRadar,
        float takeoffSpeed,
        float maxSpeed,
        float cost,
        bool isRotary,
        bool isTransport,
        bool canSlingLoad,
        bool hasJammerOrArm,
        bool canBaseSpawn,
        int availableSupply)
    {
        Index = index;
        JsonKey = jsonKey ?? string.Empty;
        UnitName = unitName ?? string.Empty;
        AntiAir = antiAir;
        AntiSurface = antiSurface;
        AntiRadar = antiRadar;
        TakeoffSpeed = takeoffSpeed;
        MaxSpeed = maxSpeed;
        Cost = cost;
        IsRotary = isRotary;
        IsTransport = isTransport;
        CanSlingLoad = canSlingLoad;
        HasJammerOrArm = hasJammerOrArm;
        CanBaseSpawn = canBaseSpawn;
        AvailableSupply = availableSupply;
    }
}

internal readonly struct WarAirTargetCandidate
{
    public readonly int TargetId;
    public readonly float X;
    public readonly float Y;
    public readonly float Z;
    public readonly bool IsAir;
    public readonly bool IsRadarOrSam;
    public readonly bool IsGround;
    public readonly bool IsShip;
    public readonly float ThreatScore;
    public readonly bool Alive;
    /// <summary>An enemy aircraft shooting at the flight, or close enough to: anyone armed for it may turn on it.</summary>
    public readonly bool Attacking;

    public WarAirTargetCandidate(
        int targetId,
        float x,
        float y,
        float z,
        bool isAir,
        bool isRadarOrSam,
        bool isGround,
        bool isShip,
        float threatScore,
        bool alive = true,
        bool attacking = false)
    {
        TargetId = targetId;
        X = x;
        Y = y;
        Z = z;
        IsAir = isAir;
        IsRadarOrSam = isRadarOrSam;
        IsGround = isGround;
        IsShip = isShip;
        ThreatScore = threatScore;
        Alive = alive;
        Attacking = attacking;
    }
}

internal readonly struct WarAirShipQuery
{
    public readonly float X, Y, Z;
    public readonly bool IsEscort;

    public WarAirShipQuery(float x, float y, float z, bool isEscort)
    {
        X = x;
        Y = y;
        Z = z;
        IsEscort = isEscort;
    }
}

internal readonly struct WarAutoSortiePlan
{
    public readonly bool Valid;
    public readonly WarAirPackageKind Kind;
    public readonly WarFormationSize Size;
    public readonly int TargetFrontId;
    public readonly int TargetZoneId;
    public readonly float TargetX;
    public readonly float TargetZ;

    public WarAutoSortiePlan(
        bool valid,
        WarAirPackageKind kind,
        WarFormationSize size,
        int targetFrontId,
        int targetZoneId,
        float targetX,
        float targetZ)
    {
        Valid = valid;
        Kind = kind;
        Size = size;
        TargetFrontId = targetFrontId;
        TargetZoneId = targetZoneId;
        TargetX = targetX;
        TargetZ = targetZ;
    }
}

/// <summary>
/// Pure C# Air &amp; Helicopter Formation doctrine: FormationCatalog shape mapping, callsign
/// generation, role-to-airframe scoring, TargetAllocator spread,
/// state-machine transitions, and leader failover. Zero Unity/Mirage dependencies.
/// </summary>
internal static class WarAirDoctrine
{
    /// <summary>Once in the fight, a flight stays in it until the enemy is this much further away than when it went in.</summary>
    public const float LetGo = 1.35f;
    private const float JetCommitFloorM = 4800f, HeloCommitFloorM = 2800f, AirCommitFloorM = 14000f, AirCommitCeilingM = 45000f;
    private const float SamThreatScore = 0.45f;
    public const float BingoFuelRatio = 0.25f;
    public const float LaunchAirborneMinAglM = 60f;
    /// <summary>A flight waits this long over its base for the last one to take off; six planes from three hangars need about two minutes.</summary>
    public const float LaunchingTimeoutSeconds = 150f;
    public const float RallyStandoffFixedM = 3000f;
    public const float RallyStandoffRotaryM = 1400f;
    public const float RallyOrbitRadiusFixedM = 1600f;
    public const float RallyOrbitRadiusRotaryM = 650f;
    public const float AssaultLzEscortWakeRadiusM = 3000f;
    public const float AssaultLzTransportSlowMps = 18f;
    public const float AssaultLzEscortOrbitRadiusM = 350f;
    public const float AssaultLzEscortOrbitAglM = 140f;

    private const int MaxSpreadMembers = 8;

    [ThreadStatic] private static bool[] spreadCanAttackScratch;
    [ThreadStatic] private static float[] spreadDistanceScratch;
    [ThreadStatic] private static bool[] spreadAliveScratch;
    [ThreadStatic] private static int[] spreadCurrentScratch;
    [ThreadStatic] private static float[] spreadLostFallbackScratch;
    [ThreadStatic] private static int[] spreadResultScratch;
    [ThreadStatic] private static int[] failoverScratch;

    public static readonly string[] RequiredCatalogIds =
    {
        "combat-spread",
        "fluid-four",
        "finger-four-right",
        "echelon-right",
        "wall",
        "vic",
        "offset-box",
        "box",
        "staggered-trail",
        "echelon-staggered",
        "heavy-stream",
        "high-cover",
        "sweep-ahead",
        "close-escort",
    };

    private static readonly string[][] CallsignsSide1 =
    {
        new[] { "VIPER", "EAGLE", "FALCON", "RAPTOR" },      // CapSweep
        new[] { "HAWG", "DAGGER", "HAMMER", "ANVIL" },       // CasStrike
        new[] { "WEASEL", "SPARK", "PHANTOM", "BOLT" },      // Sead
        new[] { "LANCE", "BISON", "SABRE", "THUNDER" },      // EscortedStrike
        new[] { "APACHE", "REAPER", "COBRA", "HORNET" },     // HeloAttack
        new[] { "GUARD", "OUTLAW", "BANDIT", "WOLF" },       // HeloGunshipEscort
        new[] { "DUSTOFF", "VALKYRIE", "PEGASUS", "CHALK" }, // HeloAirAssault
    };

    private static readonly string[][] CallsignsSide2 =
    {
        new[] { "SOKOL", "BERKUT", "KORSAR", "VIKHR" },      // CapSweep
        new[] { "GRACH", "MOLOT", "SHTURM", "GROZA" },       // CasStrike
        new[] { "GROM", "ISKRA", "SHIELD", "STRELA" },       // Sead
        new[] { "TAIFUN", "VULKAN", "URAGAN", "GRANIT" },    // EscortedStrike
        new[] { "KROK", "AKULA", "KOBRA", "OSA" },           // HeloAttack
        new[] { "STRAZH", "VOLK", "BARS", "ZUBR" },          // HeloGunshipEscort
        new[] { "DESANT", "BURAN", "OREL", "KASTOR" },       // HeloAirAssault
    };

    private static List<FormationDefinition> fallbackCatalog;

    public static WarFormationSize NormalizeSize(WarFormationSize size, WarFormationSize fallback = WarFormationSize.Flight4)
    {
        int raw = (int)size;
        if (raw == 0) raw = (int)fallback;
        if (raw <= 2) return WarFormationSize.Pair2;
        if (raw <= 4) return WarFormationSize.Flight4;
        return WarFormationSize.Package6;
    }

    public static bool IsRotaryKind(WarAirPackageKind kind) =>
        kind == WarAirPackageKind.HeloAttack ||
        kind == WarAirPackageKind.HeloGunshipEscort ||
        kind == WarAirPackageKind.HeloAirAssault;

    public static string ShortKindLabel(WarAirPackageKind kind) => kind switch
    {
        WarAirPackageKind.CapSweep => "CAP",
        WarAirPackageKind.CasStrike => "CAS",
        WarAirPackageKind.Sead => "SEAD",
        WarAirPackageKind.EscortedStrike => "STRIKE",
        WarAirPackageKind.HeloAttack => "ATK HELO",
        WarAirPackageKind.HeloGunshipEscort => "GUNSHIP",
        WarAirPackageKind.HeloAirAssault => "ASSAULT",
        _ => "AIR",
    };

    public static WarAirShapeSpec ResolveShape(WarAirPackageKind kind, WarFormationSize requestedSize)
    {
        WarFormationSize size = NormalizeSize(requestedSize);
        return (kind, size) switch
        {
            // CAP Sweep (Fighters / Interceptors)
            (WarAirPackageKind.CapSweep, WarFormationSize.Pair2) =>
                new WarAirShapeSpec(kind, size, "combat-spread", string.Empty, 2, 0, false, 300f, 4200f, 5500f, 28000f, 7500f, 480f),
            (WarAirPackageKind.CapSweep, WarFormationSize.Flight4) =>
                new WarAirShapeSpec(kind, size, "fluid-four", string.Empty, 4, 0, false, 320f, 4500f, 6000f, 30000f, 8000f, 540f),
            (WarAirPackageKind.CapSweep, WarFormationSize.Package6) =>
                new WarAirShapeSpec(kind, size, "finger-four-right", "high-cover", 4, 2, false, 160f, 4600f, 6500f, 32000f, 8500f, 540f),

            // CAS Strike (Attack / Multirole jets)
            (WarAirPackageKind.CasStrike, WarFormationSize.Pair2) =>
                new WarAirShapeSpec(kind, size, "echelon-right", string.Empty, 2, 0, false, 160f, 1600f, 3500f, 25000f, 6000f, 420f),
            (WarAirPackageKind.CasStrike, WarFormationSize.Flight4) =>
                new WarAirShapeSpec(kind, size, "wall", string.Empty, 4, 0, false, 220f, 1750f, 4000f, 25000f, 6500f, 450f),
            (WarAirPackageKind.CasStrike, WarFormationSize.Package6) =>
                new WarAirShapeSpec(kind, size, "wall", "high-cover", 4, 2, false, 220f, 1900f, 4500f, 26000f, 7000f, 480f),

            // SEAD (Anti-radiation / EW suppression)
            (WarAirPackageKind.Sead, WarFormationSize.Pair2) =>
                new WarAirShapeSpec(kind, size, "combat-spread", string.Empty, 2, 0, false, 300f, 3200f, 5000f, 28000f, 7500f, 450f),
            (WarAirPackageKind.Sead, WarFormationSize.Flight4) =>
                new WarAirShapeSpec(kind, size, "offset-box", string.Empty, 4, 0, false, 300f, 3400f, 5500f, 28000f, 8000f, 480f),
            (WarAirPackageKind.Sead, WarFormationSize.Package6) =>
                new WarAirShapeSpec(kind, size, "offset-box", "sweep-ahead", 4, 2, false, 300f, 3600f, 6000f, 30000f, 8500f, 510f),

            // Escorted Strike (Strike/Bombers + Fighter Escort)
            (WarAirPackageKind.EscortedStrike, WarFormationSize.Pair2) =>
                new WarAirShapeSpec(kind, size, "vic", string.Empty, 2, 0, false, 160f, 2600f, 4500f, 26000f, 6500f, 480f),
            (WarAirPackageKind.EscortedStrike, WarFormationSize.Flight4) =>
                new WarAirShapeSpec(kind, size, "vic", "high-cover", 2, 2, false, 160f, 3000f, 5000f, 28000f, 7000f, 510f),
            (WarAirPackageKind.EscortedStrike, WarFormationSize.Package6) =>
                new WarAirShapeSpec(kind, size, "box", "sweep-ahead", 4, 2, false, 160f, 3400f, 5500f, 30000f, 7500f, 540f),

            // Attack Helicopters (Low-alt anti-armor / front CAS)
            (WarAirPackageKind.HeloAttack, WarFormationSize.Pair2) =>
                new WarAirShapeSpec(kind, size, "staggered-trail", string.Empty, 2, 0, true, 130f, 115f, 1800f, 10000f, 3500f, 420f),
            (WarAirPackageKind.HeloAttack, WarFormationSize.Flight4) =>
                new WarAirShapeSpec(kind, size, "echelon-staggered", string.Empty, 4, 0, true, 140f, 120f, 2000f, 10000f, 3800f, 450f),
            (WarAirPackageKind.HeloAttack, WarFormationSize.Package6) =>
                new WarAirShapeSpec(kind, size, "echelon-staggered", "close-escort", 4, 2, true, 140f, 130f, 2200f, 10000f, 4000f, 480f),

            // Helicopter Gunship Escort (Escorting Battle Groups / Assaults)
            (WarAirPackageKind.HeloGunshipEscort, WarFormationSize.Pair2) =>
                new WarAirShapeSpec(kind, size, "close-escort", string.Empty, 2, 0, true, 120f, 100f, 1500f, 9500f, 3000f, 450f),
            (WarAirPackageKind.HeloGunshipEscort, WarFormationSize.Flight4) =>
                new WarAirShapeSpec(kind, size, "echelon-staggered", string.Empty, 4, 0, true, 130f, 110f, 1700f, 10000f, 3200f, 480f),
            (WarAirPackageKind.HeloGunshipEscort, WarFormationSize.Package6) =>
                new WarAirShapeSpec(kind, size, "echelon-staggered", "close-escort", 4, 2, true, 130f, 115f, 1800f, 10000f, 3500f, 480f),

            // Helicopter Air Assault (Utility/VTOL Transports + Gunship Escorts)
            (WarAirPackageKind.HeloAirAssault, WarFormationSize.Pair2) =>
                new WarAirShapeSpec(kind, size, "heavy-stream", string.Empty, 2, 0, true, 140f, 120f, 1600f, 9000f, 2500f, 420f),
            (WarAirPackageKind.HeloAirAssault, WarFormationSize.Flight4) =>
                new WarAirShapeSpec(kind, size, "heavy-stream", "close-escort", 2, 2, true, 140f, 120f, 1800f, 9500f, 2800f, 450f),
            (WarAirPackageKind.HeloAirAssault, WarFormationSize.Package6) =>
                new WarAirShapeSpec(kind, size, "heavy-stream", "close-escort", 4, 2, true, 140f, 130f, 2000f, 10000f, 3000f, 480f),

            _ => new WarAirShapeSpec(kind, size, "fluid-four", string.Empty, (int)size, 0, false, 280f, 3000f, 5000f, 25000f, 6500f, 480f),
        };
    }

    public static string BuildCallsign(byte side, WarAirPackageKind kind, int packageId)
    {
        int kindIndex = Math.Clamp((int)kind, 0, CallsignsSide1.Length - 1);
        string[] pool = side == 2 ? CallsignsSide2[kindIndex] : CallsignsSide1[kindIndex];
        int serial = Math.Max(1, packageId);
        string word = pool[(serial - 1) % pool.Length];
        int flightNum = ((serial - 1) / pool.Length) + 1;
        return $"{word} {flightNum}";
    }

    public static bool IsEscortSlot(in WarAirShapeSpec spec, int shipIndex) =>
        spec.HasSplitEscort && shipIndex >= spec.PrimaryCount;

    public static List<FormationDefinition> BuiltInFallbackCatalog()
    {
        if (fallbackCatalog != null) return fallbackCatalog;

        fallbackCatalog = new List<FormationDefinition>(14)
        {
            MakeDef("combat-spread", "tactical", 160f, 350f, 600f,
                FormationModifiers.TurnCompress | FormationModifiers.Crossover | FormationModifiers.TerrainFlatten,
                FormationUse.Jet,
                new SlotDef(1f, 0f, 0f), new SlotDef(-0.5f, 1.5f, -1f), new SlotDef(0.5f, 1.5f, -1f)),
            MakeDef("fluid-four", "tactical", 160f, 350f, 600f,
                FormationModifiers.TurnCompress | FormationModifiers.Crossover | FormationModifiers.TerrainFlatten,
                FormationUse.Jet,
                new SlotDef(-0.6f, 0.8f, 0f), new SlotDef(1f, 0.3f, 1f), new SlotDef(1.6f, 1.1f, 1f)),
            MakeDef("finger-four-right", "classic", 40f, 80f, 160f,
                FormationModifiers.TurnCompress | FormationModifiers.TerrainFlatten,
                FormationUse.Jet | FormationUse.Rotary,
                new SlotDef(-1f, 1f, 0f), new SlotDef(1f, 1f, 0f), new SlotDef(2f, 2f, 0f)),
            MakeDef("echelon-right", "classic", 40f, 80f, 160f,
                FormationModifiers.TurnCompress | FormationModifiers.TerrainFlatten,
                FormationUse.Jet | FormationUse.Rotary,
                new SlotDef(1f, 1f, 0f), new SlotDef(2f, 2f, 0f), new SlotDef(3f, 3f, 0f)),
            MakeDef("wall", "tactical", 160f, 350f, 600f,
                FormationModifiers.TurnCompress | FormationModifiers.Crossover | FormationModifiers.TerrainFlatten,
                FormationUse.Jet,
                new SlotDef(1f, 0f, 0f), new SlotDef(2f, 0f, 0f), new SlotDef(3f, 0f, 0f)),
            MakeDef("vic", "classic", 40f, 80f, 160f,
                FormationModifiers.TurnCompress | FormationModifiers.TerrainFlatten,
                FormationUse.Jet | FormationUse.Rotary,
                new SlotDef(-1.5f, 1f, 0f), new SlotDef(1.5f, 1f, 0f), new SlotDef(0f, 2.5f, -1f)),
            MakeDef("offset-box", "tactical", 160f, 350f, 600f,
                FormationModifiers.TurnCompress | FormationModifiers.Crossover | FormationModifiers.TerrainFlatten,
                FormationUse.Jet,
                new SlotDef(1f, 0f, 0f), new SlotDef(0.5f, 2f, -1f), new SlotDef(1.5f, 2f, -1f)),
            MakeDef("box", "classic", 40f, 80f, 160f,
                FormationModifiers.TurnCompress | FormationModifiers.TerrainFlatten,
                FormationUse.Jet | FormationUse.Rotary,
                new SlotDef(1f, 0f, 0f), new SlotDef(0f, 1f, -1f), new SlotDef(1f, 1f, -1f)),
            MakeDef("staggered-trail", "rotary", 40f, 80f, 160f,
                FormationModifiers.TerrainFlatten,
                FormationUse.Rotary,
                new SlotDef(0.5f, 1f, 0f), new SlotDef(-0.5f, 2f, 0f), new SlotDef(0.5f, 3f, 0f)),
            MakeDef("echelon-staggered", "rotary", 40f, 80f, 160f,
                FormationModifiers.TerrainFlatten,
                FormationUse.Rotary,
                new SlotDef(0.7f, 1f, 0f), new SlotDef(1.4f, 2f, 0f), new SlotDef(2.1f, 3f, 0f)),
            MakeDef("heavy-stream", "rotary", 40f, 80f, 160f,
                FormationModifiers.TerrainFlatten,
                FormationUse.Rotary,
                new SlotDef(0f, 1.5f, -1f), new SlotDef(0f, 3f, -2f), new SlotDef(0f, 4.5f, -3f)),
            MakeDef("high-cover", "escort", 80f, 200f, 600f,
                FormationModifiers.TurnCompress,
                FormationUse.Escort,
                new SlotDef(-1f, 1f, 15f), new SlotDef(1f, 1f, 15f), new SlotDef(0f, 2f, 20f)),
            MakeDef("sweep-ahead", "escort", 80f, 300f, 600f,
                FormationModifiers.TurnCompress,
                FormationUse.Escort,
                new SlotDef(-1f, -3f, 2f), new SlotDef(1f, -3f, 2f), new SlotDef(0f, -4f, 3f)),
            MakeDef("close-escort", "escort", 40f, 60f, 160f,
                FormationModifiers.TerrainFlatten,
                FormationUse.Escort,
                new SlotDef(-1f, 0.5f, 0f), new SlotDef(1f, 0.5f, 0f), new SlotDef(0f, 1.5f, 0f)),
        };

        return fallbackCatalog;
    }

    public static FormationDefinition ResolveDefinition(List<FormationDefinition> catalog, string id)
    {
        if (catalog != null && catalog.Count > 0 && !string.IsNullOrEmpty(id))
        {
            FormationDefinition found = FormationCatalog.Find(catalog, id);
            if (found != null) return found;
        }
        List<FormationDefinition> builtIns = BuiltInFallbackCatalog();
        FormationDefinition fallback = !string.IsNullOrEmpty(id) ? FormationCatalog.Find(builtIns, id) : null;
        return fallback ?? builtIns[0];
    }

    public static void ResolveSlotForShip(
        List<FormationDefinition> catalog,
        in WarAirShapeSpec spec,
        int shipIndex,
        out SlotDef slot,
        out float spacingM,
        out bool isEscort)
    {
        if (shipIndex <= 0)
        {
            slot = new SlotDef(0f, 0f, 0f);
            spacingM = spec.SpacingM;
            isEscort = false;
            return;
        }

        isEscort = IsEscortSlot(spec, shipIndex);
        if (isEscort)
        {
            FormationDefinition escortDef = ResolveDefinition(catalog, spec.EscortFormationId);
            int escortIndex = shipIndex - spec.PrimaryCount;
            slot = SlotSolver.SlotFor(escortDef, escortIndex);
            spacingM = escortDef.ClampSpacing(MathF.Max(spec.SpacingM, escortDef.SpacingDefault));
            // Keep gunship close-escort slightly stacked above echelon-staggered flights to prevent rotor overlap.
            if (string.Equals(spec.EscortFormationId, "close-escort", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(spec.PrimaryFormationId, "echelon-staggered", StringComparison.OrdinalIgnoreCase))
            {
                slot = new SlotDef(slot.Right, slot.Aft, slot.Up + 2f, slot.RollFollow);
            }
            return;
        }

        FormationDefinition primaryDef = ResolveDefinition(catalog, spec.PrimaryFormationId);
        slot = SlotSolver.SlotFor(primaryDef, shipIndex - 1);
        spacingM = primaryDef.ClampSpacing(spec.SpacingM);
    }

    /// <summary>
    /// The whole flight as one formation with the leader in the first place, so that it holds without him. Tight and
    /// tidy on the way, spread out into the mission's own shape near the enemy. An air assault's escorts form on its
    /// transports, so theirs starts with the first escort.
    /// </summary>
    public static FormationDefinition FlightShape(List<FormationDefinition> catalog, in WarAirShapeSpec spec, bool spread, float largestRadiusM)
    {
        int first = spec.Kind == WarAirPackageKind.HeloAirAssault ? spec.PrimaryCount : 0;
        float close = MathF.Max(spec.IsRotary ? 60f : 70f, 3.5f * largestRadiusM);
        float spacing = spread ? MathF.Max(spec.SpacingM, close) : close;
        FormationDefinition transit = ResolveDefinition(catalog, spec.TotalCount > 2 ? "finger-four-right" : "echelon-right");
        var slots = new SlotDef[Math.Max(1, spec.TotalCount - first)];
        for (int i = 0; i < slots.Length; i++)
        {
            int ship = first + i;
            if (!spread && !spec.IsRotary)
            {
                slots[i] = ship == 0 ? new SlotDef(0f, 0f, 0f) : SlotSolver.SlotFor(transit, ship - 1);
                continue;
            }
            ResolveSlotForShip(catalog, spec, ship, out SlotDef slot, out float own, out _);
            float scale = own / spec.SpacingM;
            slots[i] = new SlotDef(slot.Right * scale, slot.Aft * scale, slot.Up, slot.RollFollow);
        }
        FormationModifiers modifiers = spec.IsRotary ? FormationModifiers.TerrainFlatten
            : FormationModifiers.TurnCompress | FormationModifiers.TerrainFlatten;
        return MakeDef(spread || spec.IsRotary ? spec.PrimaryFormationId : transit.Id, "flight", spacing, spacing, spacing, modifiers,
            spec.IsRotary ? FormationUse.Rotary : FormationUse.Jet, slots);
    }

    public static float ScoreAirframeForRole(
        WarAirPackageKind kind,
        bool escortRole,
        in WarAirframeCandidate c,
        int desiredCount)
    {
        if (string.IsNullOrEmpty(c.JsonKey)) return float.NegativeInfinity;

        bool wantsRotary = IsRotaryKind(kind);
        if (wantsRotary != c.IsRotary) return float.NegativeInfinity;

        float score = 0f;
        if (kind == WarAirPackageKind.HeloAirAssault && !escortRole)
        {
            bool transportKey = ContainsAny(c.JsonKey, "UtilityHelo", "QuadVTOL", "SV78", "Shearwater", "Ibis", "Tarantula") ||
                                ContainsAny(c.UnitName, "Ibis", "Tarantula", "Shearwater", "UH-90", "VL-49");
            if (!c.IsTransport && !c.CanSlingLoad && !transportKey)
                return float.NegativeInfinity;
            score += 4.0f;
            if (ContainsAny(c.JsonKey, "UtilityHelo1") || ContainsAny(c.UnitName, "Ibis", "UH-90"))
                score += 2.0f;
            if (c.CanSlingLoad) score += 0.6f;
        }
        else if (wantsRotary)
        {
            // HeloAttack, HeloGunshipEscort, or HeloAirAssault gunship escort
            if (c.IsTransport && c.AntiSurface < 0.35f)
                return float.NegativeInfinity;
            score += c.AntiSurface * 3.2f + c.AntiRadar * 0.6f + c.AntiAir * 0.4f;
            if (ContainsAny(c.JsonKey, "AttackHelo") || ContainsAny(c.UnitName, "Chicane", "AH-"))
                score += 2.2f;
            if (c.IsTransport) score -= 2.5f;
        }
        else
        {
            // Fixed-wing packages
            if (c.IsTransport && kind != WarAirPackageKind.EscortedStrike)
                return float.NegativeInfinity;

            WarAirPackageKind effectiveKind = escortRole ? WarAirPackageKind.CapSweep : kind;
            switch (effectiveKind)
            {
                case WarAirPackageKind.CapSweep:
                    if (c.AntiAir < 0.25f) return float.NegativeInfinity;
                    score += c.AntiAir * 3.6f + MathF.Min(c.MaxSpeed, 700f) * 0.0025f - c.AntiSurface * 0.25f;
                    if (c.AntiAir >= 0.5f) score += 1.2f;
                    break;

                case WarAirPackageKind.CasStrike:
                    if (c.AntiSurface < 0.25f) return float.NegativeInfinity;
                    score += c.AntiSurface * 3.0f + c.AntiRadar * 0.4f + c.AntiAir * 0.2f;
                    if (c.AntiSurface >= 0.4f) score += 1.0f;
                    break;

                case WarAirPackageKind.Sead:
                    if (c.AntiRadar < 0.15f && !c.HasJammerOrArm && c.AntiSurface < 0.35f)
                        return float.NegativeInfinity;
                    score += c.AntiRadar * 3.8f + (c.HasJammerOrArm ? 2.4f : 0f) + c.AntiSurface * 0.9f;
                    if (ContainsAny(c.JsonKey, "EW", "Medusa") || ContainsAny(c.UnitName, "Medusa", "EW-"))
                        score += 2.0f;
                    break;

                case WarAirPackageKind.EscortedStrike:
                    if (c.AntiSurface < 0.30f && c.AntiRadar < 0.30f)
                        return float.NegativeInfinity;
                    score += c.AntiSurface * 2.8f + c.AntiRadar * 0.8f + MathF.Min(c.Cost, 250f) * 0.008f;
                    if (ContainsAny(c.JsonKey, "Bomber", "Darkreach", "Multirole", "Ifrit") ||
                        ContainsAny(c.UnitName, "Darkreach", "Ifrit", "Compass", "Vortex"))
                        score += 1.0f;
                    break;
            }
        }

        if (c.AvailableSupply >= desiredCount) score += 1.8f;
        else if (c.AvailableSupply >= 2) score += 0.9f;
        else if (c.AvailableSupply == 1) score += 0.2f;
        else score -= 3.5f;

        if (c.CanBaseSpawn) score += 0.35f;
        return score;
    }

    public static int SelectBestAirframeIndex(
        WarAirPackageKind kind,
        bool escortRole,
        IReadOnlyList<WarAirframeCandidate> candidates,
        int desiredCount)
    {
        if (candidates == null || candidates.Count == 0) return -1;

        int bestIdx = -1;
        float bestScore = float.NegativeInfinity;
        for (int i = 0; i < candidates.Count; i++)
        {
            WarAirframeCandidate cand = candidates[i];
            float score = ScoreAirframeForRole(kind, escortRole, cand, desiredCount);
            if (!float.IsFinite(score)) continue;
            if (score > bestScore + 1e-4f || (MathF.Abs(score - bestScore) <= 1e-4f && bestIdx >= 0 && cand.Index < bestIdx))
            {
                bestScore = score;
                bestIdx = cand.Index;
            }
            else if (bestIdx < 0)
            {
                bestScore = score;
                bestIdx = cand.Index;
            }
        }
        return bestIdx;
    }

    public static WarFormationSize ClampSizeToHeadroom(WarFormationSize desired, int availableSlots)
    {
        int cap = Math.Min((int)NormalizeSize(desired), availableSlots);
        if (cap >= 6) return WarFormationSize.Package6;
        if (cap >= 4) return WarFormationSize.Flight4;
        return WarFormationSize.Pair2;
    }

    public static void ResolveTargetCoordinates(
        WarModel model,
        byte side,
        int targetFrontId,
        int targetZoneId,
        out float targetX,
        out float targetZ)
    {
        targetX = 0f;
        targetZ = 0f;
        if (model == null || !model.HasGraph) return;

        if (targetZoneId > 0 && model.TryGetZone(targetZoneId, out Zone tz))
        {
            targetX = tz.X;
            targetZ = tz.Z;
            return;
        }

        if (targetFrontId > 0)
        {
            Front front = FindFront(model, side, targetFrontId);
            if (front != null && TryComputeFrontCenter(model, front, out float fx, out float fz))
            {
                targetX = fx;
                targetZ = fz;
                return;
            }
        }

        // Fallback: first enemy zone, else first zone on the map.
        for (int i = 0; i < model.Zones.Count; i++)
        {
            Zone z = model.Zones[i];
            if (z.Owner != side)
            {
                targetX = z.X;
                targetZ = z.Z;
                return;
            }
        }
        if (model.Zones.Count > 0)
        {
            targetX = model.Zones[0].X;
            targetZ = model.Zones[0].Z;
        }
    }

    public static int PlanTargetSpread(
        WarAirPackageKind kind,
        IReadOnlyList<WarAirShipQuery> ships,
        IReadOnlyList<WarAirTargetCandidate> targets,
        int[] currentTargetIds,
        float[] lostTimers,
        float dt,
        int[] assignedTargetIdsOut,
        float[] reach)
    {
        if (ships == null || assignedTargetIdsOut == null) return 0;
        int memberCount = Math.Min(Math.Min(ships.Count, assignedTargetIdsOut.Length), MaxSpreadMembers);
        for (int m = 0; m < memberCount; m++)
            assignedTargetIdsOut[m] = 0;

        if (memberCount == 0 || targets == null || targets.Count == 0)
            return 0;

        int targetCount = Math.Min(targets.Count, TargetAllocator.MaxTargets);
        bool[] canAttack = spreadCanAttackScratch ??= new bool[MaxSpreadMembers * TargetAllocator.MaxTargets];
        float[] distance = spreadDistanceScratch ??= new float[MaxSpreadMembers * TargetAllocator.MaxTargets];
        bool[] alive = spreadAliveScratch ??= new bool[TargetAllocator.MaxTargets];
        int[] currentIndices = spreadCurrentScratch ??= new int[MaxSpreadMembers];
        float[] lost;
        if (lostTimers != null && lostTimers.Length >= memberCount)
        {
            lost = lostTimers;
        }
        else
        {
            lost = spreadLostFallbackScratch ??= new float[MaxSpreadMembers];
            for (int m = 0; m < memberCount; m++) lost[m] = 0f;
        }
        int[] resultIndices = spreadResultScratch ??= new int[MaxSpreadMembers];

        for (int t = 0; t < targetCount; t++)
            alive[t] = targets[t].Alive && targets[t].TargetId != 0;

        for (int m = 0; m < memberCount; m++)
        {
            currentIndices[m] = -1;
            int prevId = currentTargetIds != null && m < currentTargetIds.Length ? currentTargetIds[m] : 0;
            if (prevId != 0)
            {
                for (int t = 0; t < targetCount; t++)
                {
                    if (targets[t].TargetId == prevId)
                    {
                        currentIndices[m] = t;
                        break;
                    }
                }
            }

            WarAirShipQuery ship = ships[m];
            for (int t = 0; t < targetCount; t++)
            {
                WarAirTargetCandidate tgt = targets[t];
                float dx = tgt.X - ship.X;
                float dy = tgt.Y - ship.Y;
                float dz = tgt.Z - ship.Z;
                float dist = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
                float priorityBias = ComputeTargetBias(kind, ship.IsEscort, tgt);
                distance[m * targetCount + t] = dist * priorityBias;
                canAttack[m * targetCount + t] = alive[t] && CanShipEngageTarget(kind, ship, tgt) &&
                    dist <= reach[m * targets.Count + t];
            }
        }

        int prevPerTarget = TargetAllocator.PerTarget;
        TargetAllocator.PerTarget = 1;
        try
        {
            TargetAllocator.Assign(memberCount, targetCount, canAttack, distance, alive, currentIndices, lost, MathF.Max(0.05f, dt), resultIndices);
        }
        finally
        {
            TargetAllocator.PerTarget = prevPerTarget;
        }

        int assignedCount = 0;
        for (int m = 0; m < memberCount; m++)
        {
            int idx = resultIndices[m];
            if (idx >= 0 && idx < targetCount && alive[idx])
            {
                assignedTargetIdsOut[m] = targets[idx].TargetId;
                assignedCount++;
            }
        }
        return assignedCount;
    }

    public static bool ShouldAssaultEscortCoverLz(
        float distToLzM,
        float transportSpeedMps,
        bool transportLandedOrHovering)
    {
        if (transportLandedOrHovering)
            return true;
        if (float.IsFinite(distToLzM) && distToLzM <= AssaultLzEscortWakeRadiusM)
            return true;
        if (float.IsFinite(distToLzM) && distToLzM <= AssaultLzEscortWakeRadiusM * 1.4f &&
            float.IsFinite(transportSpeedMps) && transportSpeedMps <= AssaultLzTransportSlowMps)
            return true;
        return false;
    }

    public static bool ComputeLzEscortOrbitWaypoint(
        float lzX,
        float lzZ,
        float gameTime,
        int escortIndex,
        out float outX,
        out float outZ)
    {
        outX = lzX;
        outZ = lzZ;
        if (!float.IsFinite(lzX) || !float.IsFinite(lzZ))
            return false;

        float t = float.IsFinite(gameTime) ? gameTime : 0f;
        float phase = (Math.Abs(escortIndex) % 2) * MathF.PI;
        float theta = t * 0.11f + phase;
        outX = lzX + MathF.Cos(theta) * AssaultLzEscortOrbitRadiusM;
        outZ = lzZ + MathF.Sin(theta) * AssaultLzEscortOrbitRadiusM;
        return float.IsFinite(outX) && float.IsFinite(outZ);
    }

    public static bool ShouldAssaultPackageRtb(
        bool hadAssaultTransports,
        int activeTransportCount,
        bool allTransportsReturningOrDone,
        bool missionExpired,
        bool allEscortsWinchester,
        bool escortsBingo)
    {
        if (missionExpired)
            return true;
        if (hadAssaultTransports && (activeTransportCount == 0 || allTransportsReturningOrDone))
            return true;
        if (!hadAssaultTransports && (allEscortsWinchester || escortsBingo))
            return true;
        return false;
    }

    public static WarAirPhase StepPackagePhase(
        WarAirPhase current,
        bool allAirborneAboveFloor,
        bool hasPendingSpawns,
        float distToTargetM,
        float engageZoneRadiusM,
        bool anyShipEngaging,
        bool shouldRtb,
        bool allInFormation,
        float elapsedSinceCreateS,
        bool anyAirborneAboveFloor = false)
    {
        if (shouldRtb)
            return WarAirPhase.Rtb;

        if (current == WarAirPhase.Rtb)
            return WarAirPhase.Rtb;

        if (current == WarAirPhase.Launching)
        {
            if ((!hasPendingSpawns && allAirborneAboveFloor) ||
                (allAirborneAboveFloor && elapsedSinceCreateS >= 25f) ||
                ((allAirborneAboveFloor || anyAirborneAboveFloor) && elapsedSinceCreateS >= LaunchingTimeoutSeconds))
                return WarAirPhase.Ingress;
            return WarAirPhase.Launching;
        }

        if (anyShipEngaging)
            return WarAirPhase.Engaging;

        if (current == WarAirPhase.Ingress)
            return distToTargetM <= engageZoneRadiusM ? WarAirPhase.OnStation : WarAirPhase.Ingress;

        if (current == WarAirPhase.Engaging)
            return WarAirPhase.Rejoining;

        if (current == WarAirPhase.Rejoining)
        {
            if (allInFormation)
                return distToTargetM <= engageZoneRadiusM * 1.35f ? WarAirPhase.OnStation : WarAirPhase.Ingress;
            return WarAirPhase.Rejoining;
        }

        return current;
    }

    /// <summary>
    /// Compacts alive/eligible package unit IDs and promotes the next surviving ship to index 0
    /// if the previous leader was destroyed, ejected, or possessed via UnitControl.
    /// Returns true if the package leader changed.
    /// </summary>
    public static bool ResolveLeaderFailover(
        int[] currentUnitIds,
        Func<int, bool> isEligibleShip,
        out int newLeaderId,
        out int[] compactedUnitIds)
    {
        newLeaderId = 0;
        if (currentUnitIds == null || currentUnitIds.Length == 0 || isEligibleShip == null)
        {
            compactedUnitIds = Array.Empty<int>();
            return false;
        }

        int prevLeader = currentUnitIds[0];
        int len = currentUnitIds.Length;
        int[] buf = failoverScratch;
        if (buf == null || buf.Length < len)
        {
            buf = new int[Math.Max(16, len)];
            failoverScratch = buf;
        }

        int aliveCount = 0;
        for (int i = 0; i < len; i++)
        {
            int id = currentUnitIds[i];
            if (id == 0 || !isEligibleShip(id)) continue;
            bool duplicate = false;
            for (int k = 0; k < aliveCount; k++)
            {
                if (buf[k] == id)
                {
                    duplicate = true;
                    break;
                }
            }
            if (!duplicate)
                buf[aliveCount++] = id;
        }

        if (aliveCount == 0)
        {
            compactedUnitIds = Array.Empty<int>();
            return prevLeader != 0;
        }

        if (aliveCount == len)
        {
            bool identical = true;
            for (int i = 0; i < len; i++)
            {
                if (buf[i] != currentUnitIds[i])
                {
                    identical = false;
                    break;
                }
            }
            if (identical)
            {
                compactedUnitIds = currentUnitIds;
                newLeaderId = currentUnitIds[0];
                return newLeaderId != prevLeader;
            }
        }

        compactedUnitIds = new int[aliveCount];
        Array.Copy(buf, 0, compactedUnitIds, 0, aliveCount);
        newLeaderId = compactedUnitIds[0];
        return newLeaderId != prevLeader;
    }

    /// <summary>
    /// How near an enemy comes before a flight breaks formation for it: well outside its missiles' reach against
    /// aircraft, just inside our weapons' range against anything on the ground.
    /// </summary>
    public static float CommitRange(bool air, bool rotary, float weaponRangeM)
    {
        if (rotary) return MathF.Max(HeloCommitFloorM, weaponRangeM) * 1.15f;
        return air ? Math.Clamp(weaponRangeM * 1.6f, AirCommitFloorM, AirCommitCeilingM) : MathF.Max(JetCommitFloorM, weaponRangeM) * 1.15f;
    }

    /// <summary>
    /// The strikers, or their escorts, go in together as soon as one of them is near enough to an enemy, and come out
    /// together. <paramref name="reach"/> holds each ship's commit range to each target, 0 where it has nothing for it;
    /// the rows of those who stay in formation are cleared.
    /// </summary>
    public static bool CommitElement(WarAirPackageKind kind, IReadOnlyList<WarAirShipQuery> ships,
        IReadOnlyList<WarAirTargetCandidate> targets, float[] reach, bool escorts, bool committed)
    {
        float nearest = float.PositiveInfinity;
        for (int m = 0; m < ships.Count; m++)
            for (int t = 0; t < targets.Count && ships[m].IsEscort == escorts; t++)
            {
                float within = reach[m * targets.Count + t];
                if (!(within > 0f) || !CanShipEngageTarget(kind, ships[m], targets[t])) continue;
                float dx = targets[t].X - ships[m].X, dy = targets[t].Y - ships[m].Y, dz = targets[t].Z - ships[m].Z;
                nearest = MathF.Min(nearest, MathF.Sqrt(dx * dx + dy * dy + dz * dz) / within);
            }
        committed = nearest <= (committed ? LetGo : 1f);
        for (int m = 0; m < ships.Count; m++)
            for (int t = 0; t < targets.Count && ships[m].IsEscort == escorts; t++)
                reach[m * targets.Count + t] *= committed ? LetGo : 0f;
        return committed;
    }

    /// <summary>Half the flight is gone and the enemy still has twice as many fighters near: live to fly again.</summary>
    public static bool GivesUp(int sent, int alive, int enemyAircraft) =>
        sent >= 2 && alive * 2 <= sent && enemyAircraft >= alive * 2;

    /// <summary>What the flight was sent for, rather than something its members deal with on the way.</summary>
    public static bool IsMissionTarget(WarAirPackageKind kind, in WarAirTargetCandidate tgt) => kind switch
    {
        WarAirPackageKind.CapSweep => tgt.IsAir,
        WarAirPackageKind.Sead => !tgt.IsAir && (tgt.IsRadarOrSam || tgt.ThreatScore >= SamThreatScore),
        _ => !tgt.IsAir,
    };

    /// <summary>Whether an enemy is this ship's business. What its weapons can do to it is in the reach table.</summary>
    private static bool CanShipEngageTarget(WarAirPackageKind kind, in WarAirShipQuery ship, in WarAirTargetCandidate tgt)
    {
        if (tgt.IsAir)
            return tgt.Attacking || kind == WarAirPackageKind.CapSweep || ship.IsEscort || kind == WarAirPackageKind.HeloGunshipEscort;
        // Fighters leave the ground alone, and a flight sent against air defences does not chase trucks.
        return !(ship.IsEscort && !IsRotaryKind(kind)) && IsMissionTarget(kind, tgt);
    }

    public static float ComputeTargetBias(WarAirPackageKind kind, bool isEscort, in WarAirTargetCandidate tgt)
    {
        // Lower multiplier = preferred in TargetAllocator nearest-distance ranking.
        float threatFactor = 1f / (1f + MathF.Max(0f, tgt.ThreatScore) * 0.25f);
        if (tgt.Attacking) return 0.25f * threatFactor;
        if (isEscort && tgt.IsAir) return 0.55f * threatFactor;
        if (kind == WarAirPackageKind.Sead && tgt.IsRadarOrSam) return 0.50f * threatFactor;
        if (kind == WarAirPackageKind.CapSweep && tgt.IsAir) return 0.65f * threatFactor;
        if ((kind == WarAirPackageKind.CasStrike || kind == WarAirPackageKind.HeloAttack || kind == WarAirPackageKind.EscortedStrike) &&
            (tgt.IsGround || tgt.IsRadarOrSam))
            return 0.75f * threatFactor;
        return 1.0f * threatFactor;
    }

    private static Front FindFront(WarModel model, byte side, int frontId)
    {
        for (int i = 0; i < model.Fronts.Count; i++)
        {
            Front f = model.Fronts[i];
            if (f.Id == frontId && (side == 0 || f.Side == side))
                return f;
        }
        return null;
    }

    private static bool TryComputeFrontCenter(WarModel model, Front front, out float x, out float z)
    {
        x = z = 0f;
        if (front.IsPlayerDrawn && front.ControlPoints != null && front.ControlPoints.Length > 0)
        {
            int mid = front.ControlPoints.Length / 2;
            x = front.ControlPoints[mid].X;
            z = front.ControlPoints[mid].Z;
            return true;
        }

        for (int i = 0; i < model.FrontLines.Count; i++)
        {
            FrontLineComponent comp = model.FrontLines[i];
            if (comp.ComponentId == front.ComponentId && comp.Points != null && comp.Points.Length > 0)
            {
                int mid = comp.Points.Length / 2;
                x = comp.Points[mid].X;
                z = comp.Points[mid].Z;
                return true;
            }
        }

        if (front.HqZoneId > 0 && model.TryGetZone(front.HqZoneId, out Zone hq))
        {
            x = hq.X;
            z = hq.Z;
            return true;
        }
        return false;
    }

    private static FormationDefinition MakeDef(
        string id,
        string family,
        float minSpacing,
        float defaultSpacing,
        float maxSpacing,
        FormationModifiers mods,
        FormationUse use,
        params SlotDef[] slots) =>
        new FormationDefinition
        {
            Id = id,
            Family = family,
            Name = id,
            SpacingMin = minSpacing,
            SpacingDefault = defaultSpacing,
            SpacingMax = maxSpacing,
            Modifiers = mods,
            Use = use,
            Slots = slots,
            Element = new[] { 0, 1, 1 },
        };

    private static bool ContainsAny(string haystack, params string[] needles)
    {
        if (string.IsNullOrEmpty(haystack)) return false;
        for (int i = 0; i < needles.Length; i++)
            if (haystack.IndexOf(needles[i], StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        return false;
    }
}
