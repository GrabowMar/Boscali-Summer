using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain;

internal readonly struct WarBrigadeSlotDef
{
    public readonly string JsonKey;
    public readonly int Count;
    public readonly string VehicleTypeTag;

    public WarBrigadeSlotDef(string jsonKey, int count, string vehicleTypeTag)
    {
        JsonKey = jsonKey ?? string.Empty;
        Count = count > 0 ? count : 1;
        VehicleTypeTag = vehicleTypeTag ?? string.Empty;
    }
}

internal sealed class WarBrigadeTemplateDef
{
    public WarBrigadeTemplate Template { get; }
    public string Label { get; }
    public string ShortTag { get; }
    public WarBrigadeMission DefaultMission { get; }
    public WarBrigadeSlotDef[] BdfSlots { get; }
    public WarBrigadeSlotDef[] PalaSlots { get; }
    public string[] FallbackVehicleTypes { get; }
    public float EmergencyUnitBaseCost { get; }

    public WarBrigadeTemplateDef(
        WarBrigadeTemplate template,
        string label,
        string shortTag,
        WarBrigadeMission defaultMission,
        WarBrigadeSlotDef[] bdfSlots,
        WarBrigadeSlotDef[] palaSlots,
        string[] fallbackVehicleTypes,
        float emergencyUnitBaseCost)
    {
        Template = template;
        Label = label ?? string.Empty;
        ShortTag = shortTag ?? string.Empty;
        DefaultMission = defaultMission;
        BdfSlots = bdfSlots ?? Array.Empty<WarBrigadeSlotDef>();
        PalaSlots = palaSlots ?? Array.Empty<WarBrigadeSlotDef>();
        FallbackVehicleTypes = fallbackVehicleTypes ?? Array.Empty<string>();
        EmergencyUnitBaseCost = emergencyUnitBaseCost > 0f ? emergencyUnitBaseCost : 80f;
    }
}

internal sealed class WarGroupTemplateDef
{
    public WarGroupTemplate Template { get; }
    public string Label { get; }
    public string ShortTag { get; }
    public WarGroupMission DefaultMission { get; }
    public WarBrigadeSlotDef[] BdfSlots { get; }
    public WarBrigadeSlotDef[] PalaSlots { get; }
    public string[] FallbackVehicleTypes { get; }
    public float EmergencyUnitBaseCost { get; }

    public WarGroupTemplateDef(
        WarGroupTemplate template,
        string label,
        string shortTag,
        WarGroupMission defaultMission,
        WarBrigadeSlotDef[] bdfSlots,
        WarBrigadeSlotDef[] palaSlots,
        string[] fallbackVehicleTypes,
        float emergencyUnitBaseCost)
    {
        Template = template;
        Label = label ?? string.Empty;
        ShortTag = shortTag ?? string.Empty;
        DefaultMission = defaultMission;
        BdfSlots = bdfSlots ?? Array.Empty<WarBrigadeSlotDef>();
        PalaSlots = palaSlots ?? Array.Empty<WarBrigadeSlotDef>();
        FallbackVehicleTypes = fallbackVehicleTypes ?? Array.Empty<string>();
        EmergencyUnitBaseCost = emergencyUnitBaseCost > 0f ? emergencyUnitBaseCost : 80f;
    }
}

/// <summary>
/// Faction-authentic ground Battle Group (and legacy brigade) templates verified against Nuclear Option's live VehicleDefinition catalog.
/// Pure C# (no Unity references) so offline tests and host/client logic share one source of truth.
/// </summary>
internal static class WarBrigadeCatalog
{
    public const int TemplateCount = 9; // PHASE-2C-REMOVE
    public const int GroupTemplateCount = 6;

    /// <summary>
    /// Unpowered trailers, static containers, and ballistic/nuclear launchers that must never appear in mobile brigades.
    /// </summary>
    public static readonly string[] ExcludedVehicleKeys =
    {
        "CRAMTrailer1",
        "LaserTrailer1",
        "SAMTrailer1",
        "RadarContainer1",
        "SAMTurret1",
        "Truck2-TBM",
        "Truck2-TBM-N",
        "HLT-TBM",
        "HLT-TBM-N",
        "BS_AT86Bulwark", // the armoured train: 85 m of it do not come out of a factory
    };

    /// <summary>
    /// The militias' own vehicles, for the mission editor and ARES: no army builds or fields them, but a group takes in one that a
    /// mission gave to its side.
    /// </summary>
    public static readonly string[] MilitiaVehicleKeys = { "BS_TK79Sirocco", "BS_BV72Jackal", "BS_KR375Barge" };

    public static readonly string[] BdfCommandTruckKeys = { "HLT-FC", "HLT-L", "LCV45" };
    public static readonly string[] PalaCommandTruckKeys = { "Truck2-FC", "Truck2-L", "Truck2-MRAP" };
    public static readonly string[] BdfSupplyTruckKeys = { "HLT-M", "HLT-FT", "HLT-L" };
    public static readonly string[] PalaSupplyTruckKeys = { "Truck2-M", "Truck2-FT", "Truck2-L" };

    // 6 macro Battle Group archetypes: fighting groups of 12-13 mixed vehicles, support groups of 8-10. The game sends
    // whatever a side has above 5 of a type out one by one, so no slot asks for more than 5 of one type.
    private static readonly WarGroupTemplateDef[] GroupTemplates =
    {
        new WarGroupTemplateDef(
            WarGroupTemplate.Armor,
            "Armor Battle Group",
            "ARMOR",
            WarGroupMission.Frontline,
            new[]
            {
                new WarBrigadeSlotDef("MBT", 5, "MBT"),
                new WarBrigadeSlotDef("AFV8_IFV", 5, "AFV"),
                new WarBrigadeSlotDef("SPAAG2", 1, "AAA"),
                new WarBrigadeSlotDef("HLT-M", 1, "TRUCK"),
            },
            new[]
            {
                new WarBrigadeSlotDef("MBT1", 5, "MBT"),
                new WarBrigadeSlotDef("Linebreaker_IFV", 5, "AFV"),
                new WarBrigadeSlotDef("SPAAG1", 1, "AAA"),
                new WarBrigadeSlotDef("Truck2-M", 1, "TRUCK"),
            },
            new[] { "MBT", "AFV", "AAA", "TRUCK" },
            emergencyUnitBaseCost: 95f),

        new WarGroupTemplateDef(
            WarGroupTemplate.Mechanized,
            "Mechanized Battle Group",
            "MECH",
            WarGroupMission.Frontline,
            new[]
            {
                new WarBrigadeSlotDef("AFV8_IFV", 5, "AFV"),
                new WarBrigadeSlotDef("AFV8_APC", 4, "AFV"),
                new WarBrigadeSlotDef("LCV45", 2, "LCV"),
                new WarBrigadeSlotDef("AFV8_SAM", 1, "IR_SAM"),
                new WarBrigadeSlotDef("HLT-M", 1, "TRUCK"),
            },
            new[]
            {
                new WarBrigadeSlotDef("Linebreaker_IFV", 5, "AFV"),
                new WarBrigadeSlotDef("Linebreaker_APC", 4, "AFV"),
                new WarBrigadeSlotDef("MBT1", 2, "MBT"),
                new WarBrigadeSlotDef("Linebreaker_SAM", 1, "IR_SAM"),
                new WarBrigadeSlotDef("Truck2-M", 1, "TRUCK"),
            },
            new[] { "AFV", "LCV", "IR_SAM" },
            emergencyUnitBaseCost: 75f),

        new WarGroupTemplateDef(
            WarGroupTemplate.AirDefense,
            "Air Defense Battery",
            "IADS",
            WarGroupMission.Garrison,
            new[]
            {
                new WarBrigadeSlotDef("RadarSAM1", 2, "R_SAM"),
                new WarBrigadeSlotDef("HLT-R", 1, "RDR"),
                new WarBrigadeSlotDef("AFV8_SAM", 3, "IR_SAM"),
                new WarBrigadeSlotDef("SPAAG2", 2, "AAA"),
            },
            new[]
            {
                new WarBrigadeSlotDef("RadarSAM1", 2, "R_SAM"),
                new WarBrigadeSlotDef("Truck2-R", 1, "RDR"),
                new WarBrigadeSlotDef("Linebreaker_SAM", 3, "IR_SAM"),
                new WarBrigadeSlotDef("SPAAG1", 2, "AAA"),
            },
            new[] { "R_SAM", "RDR", "IR_SAM", "AAA" },
            emergencyUnitBaseCost: 95f),

        new WarGroupTemplateDef(
            WarGroupTemplate.FireSupport,
            "Fire Support Battalion",
            "FIRES",
            WarGroupMission.Frontline,
            new[]
            {
                new WarBrigadeSlotDef("HLT-MART", 4, "ART"),
                new WarBrigadeSlotDef("HLT-M", 2, "TRUCK"),
                new WarBrigadeSlotDef("AFV8_SAM", 2, "IR_SAM"),
            },
            new[]
            {
                new WarBrigadeSlotDef("Truck2-MLRS", 4, "ART"),
                new WarBrigadeSlotDef("Truck2-M", 2, "TRUCK"),
                new WarBrigadeSlotDef("Linebreaker_SAM", 2, "IR_SAM"),
            },
            new[] { "ART", "TRUCK", "IR_SAM" },
            emergencyUnitBaseCost: 105f),

        new WarGroupTemplateDef(
            WarGroupTemplate.AssaultRecon,
            "Assault & Recon Group",
            "RECON",
            WarGroupMission.Frontline,
            new[]
            {
                new WarBrigadeSlotDef("6x6_1_IFV", 4, "LCV"),
                new WarBrigadeSlotDef("6x6_1_AT", 4, "LCV"),
                new WarBrigadeSlotDef("LCV45", 2, "LCV"),
                new WarBrigadeSlotDef("6x6_1_AA", 1, "AAA"),
                new WarBrigadeSlotDef("HLT-M", 1, "TRUCK"),
            },
            new[]
            {
                new WarBrigadeSlotDef("6x6_1_IFV", 4, "LCV"),
                new WarBrigadeSlotDef("6x6_1_AT", 4, "LCV"),
                new WarBrigadeSlotDef("6x6_1_APC", 2, "LCV"),
                new WarBrigadeSlotDef("6x6_1_AA", 1, "AAA"),
                new WarBrigadeSlotDef("Truck2-M", 1, "TRUCK"),
            },
            new[] { "LCV", "UGV", "AFV" },
            emergencyUnitBaseCost: 65f),

        new WarGroupTemplateDef(
            WarGroupTemplate.Logistics,
            "Logistics Column",
            "LOG",
            WarGroupMission.Reserve,
            new[]
            {
                new WarBrigadeSlotDef("HLT-M", 4, "TRUCK"),
                new WarBrigadeSlotDef("HLT-FT", 2, "TRUCK"),
                new WarBrigadeSlotDef("HLT-L", 2, "TRUCK"),
                new WarBrigadeSlotDef("LightTruck1_AA", 2, "IR_SAM"),
            },
            new[]
            {
                new WarBrigadeSlotDef("Truck2-M", 4, "TRUCK"),
                new WarBrigadeSlotDef("Truck2-FT", 2, "TRUCK"),
                new WarBrigadeSlotDef("Truck2-L", 2, "TRUCK"),
                new WarBrigadeSlotDef("LightTruck1_AA", 2, "IR_SAM"),
            },
            new[] { "TRUCK", "IR_SAM" },
            emergencyUnitBaseCost: 60f),
    };

    public static readonly string[] SeaCrossingHeloKeys =
    {
        "UtilityHelo1",
        "QuadVTOL1",
        "BS_SV78Shearwater",
        "AttackHelo1",
    };

    private static readonly WarBrigadeTemplateDef[] Templates =
    {
        new WarBrigadeTemplateDef(
            WarBrigadeTemplate.Armored,
            "Armored Brigade",
            "ARM",
            WarBrigadeMission.Frontline,
            new[]
            {
                new WarBrigadeSlotDef("MBT", 2, "MBT"),
                new WarBrigadeSlotDef("AFV8_IFV", 2, "AFV"),
                new WarBrigadeSlotDef("SPAAG2", 1, "AAA"),
            },
            new[]
            {
                new WarBrigadeSlotDef("MBT1", 2, "MBT"),
                new WarBrigadeSlotDef("Linebreaker_IFV", 2, "AFV"),
                new WarBrigadeSlotDef("SPAAG1", 1, "AAA"),
            },
            new[] { "MBT", "AFV", "AAA" },
            emergencyUnitBaseCost: 120f),

        new WarBrigadeTemplateDef(
            WarBrigadeTemplate.Mech,
            "Mechanized Brigade",
            "MECH",
            WarBrigadeMission.Frontline,
            new[]
            {
                new WarBrigadeSlotDef("AFV8_IFV", 2, "AFV"),
                new WarBrigadeSlotDef("AFV8_APC", 2, "AFV"),
                new WarBrigadeSlotDef("AFV8_SAM", 1, "IR_SAM"),
            },
            new[]
            {
                new WarBrigadeSlotDef("Linebreaker_IFV", 2, "AFV"),
                new WarBrigadeSlotDef("Linebreaker_APC", 2, "AFV"),
                new WarBrigadeSlotDef("Linebreaker_SAM", 1, "IR_SAM"),
            },
            new[] { "AFV", "LCV", "IR_SAM" },
            emergencyUnitBaseCost: 90f),

        new WarBrigadeTemplateDef(
            WarBrigadeTemplate.Recon,
            "Recon Squadron",
            "RECON",
            WarBrigadeMission.Patrol,
            new[]
            {
                new WarBrigadeSlotDef("LCV45", 2, "LCV"),
                new WarBrigadeSlotDef("LightTruck1_AT", 2, "LCV"),
                new WarBrigadeSlotDef("6x6_1_AT", 1, "LCV"),
            },
            new[]
            {
                new WarBrigadeSlotDef("Truck2-MRAP", 2, "LCV"),
                new WarBrigadeSlotDef("LightTruck1_AT", 2, "LCV"),
                new WarBrigadeSlotDef("6x6_1_AT", 1, "LCV"),
            },
            new[] { "LCV", "AFV" },
            emergencyUnitBaseCost: 65f),

        new WarBrigadeTemplateDef(
            WarBrigadeTemplate.ShoradSam,
            "SHORAD / SAM Battery",
            "AD",
            WarBrigadeMission.Garrison,
            new[]
            {
                new WarBrigadeSlotDef("AFV8_SAM", 2, "IR_SAM"),
                new WarBrigadeSlotDef("SPAAG2", 1, "AAA"),
                new WarBrigadeSlotDef("RadarSAM1", 1, "R_SAM"),
                new WarBrigadeSlotDef("HLT-R", 1, "RDR"),
            },
            new[]
            {
                new WarBrigadeSlotDef("Linebreaker_SAM", 2, "IR_SAM"),
                new WarBrigadeSlotDef("SPAAG1", 1, "AAA"),
                new WarBrigadeSlotDef("RadarSAM1", 1, "R_SAM"),
                new WarBrigadeSlotDef("Truck2-R", 1, "RDR"),
            },
            new[] { "IR_SAM", "AAA", "R_SAM", "RDR" },
            emergencyUnitBaseCost: 110f),

        new WarBrigadeTemplateDef(
            WarBrigadeTemplate.Artillery,
            "Artillery Battery",
            "ARTY",
            WarBrigadeMission.FireSupport,
            new[]
            {
                new WarBrigadeSlotDef("HLT-MART", 2, "ART"),
                new WarBrigadeSlotDef("HLT-M", 1, "TRUCK"),
            },
            new[]
            {
                new WarBrigadeSlotDef("Truck2-MLRS", 2, "ART"),
                new WarBrigadeSlotDef("Truck2-M", 1, "TRUCK"),
            },
            new[] { "ART", "TRUCK" },
            emergencyUnitBaseCost: 130f),

        new WarBrigadeTemplateDef(
            WarBrigadeTemplate.Engineer,
            "Engineer Battalion",
            "ENG",
            WarBrigadeMission.Frontline,
            new[]
            {
                new WarBrigadeSlotDef("UGVDozer1", 2, "UGV"),
                new WarBrigadeSlotDef("HLT-L", 1, "TRUCK"),
                new WarBrigadeSlotDef("AFV8_APC", 1, "AFV"),
            },
            new[]
            {
                new WarBrigadeSlotDef("UGVDozer1", 2, "UGV"),
                new WarBrigadeSlotDef("Truck2-L", 1, "TRUCK"),
                new WarBrigadeSlotDef("Linebreaker_APC", 1, "AFV"),
            },
            new[] { "UGV", "TRUCK", "AFV" },
            emergencyUnitBaseCost: 85f),

        new WarBrigadeTemplateDef(
            WarBrigadeTemplate.UrbanAssault,
            "Urban Assault Group",
            "URB",
            WarBrigadeMission.Garrison,
            new[]
            {
                new WarBrigadeSlotDef("AFV8_APC", 2, "AFV"),
                new WarBrigadeSlotDef("AFV8_IFV", 1, "AFV"),
                new WarBrigadeSlotDef("UGV1_grenade", 2, "UGV"),
                new WarBrigadeSlotDef("UGV1_SAM", 1, "UGV"),
            },
            new[]
            {
                new WarBrigadeSlotDef("Linebreaker_APC", 2, "AFV"),
                new WarBrigadeSlotDef("Linebreaker_IFV", 1, "AFV"),
                new WarBrigadeSlotDef("UGV1_grenade", 2, "UGV"),
                new WarBrigadeSlotDef("UGV1_SAM", 1, "UGV"),
            },
            new[] { "AFV", "UGV" },
            emergencyUnitBaseCost: 80f),

        new WarBrigadeTemplateDef(
            WarBrigadeTemplate.ConvoyEscort,
            "Convoy Escort",
            "ESC",
            WarBrigadeMission.ConvoyEscort,
            new[]
            {
                new WarBrigadeSlotDef("LightTruck1_AA", 2, "IR_SAM"),
                new WarBrigadeSlotDef("6x6_1_AA", 1, "AAA"),
                new WarBrigadeSlotDef("LCV45", 1, "LCV"),
            },
            new[]
            {
                new WarBrigadeSlotDef("LightTruck1_AA", 2, "IR_SAM"),
                new WarBrigadeSlotDef("6x6_1_AA", 1, "AAA"),
                new WarBrigadeSlotDef("Truck2-MRAP", 1, "LCV"),
            },
            new[] { "IR_SAM", "LCV", "AAA" },
            emergencyUnitBaseCost: 60f),

        new WarBrigadeTemplateDef(
            WarBrigadeTemplate.Logistics,
            "Logistics Column",
            "LOG",
            WarBrigadeMission.Reserve,
            new[]
            {
                new WarBrigadeSlotDef("HLT-M", 2, "TRUCK"),
                new WarBrigadeSlotDef("HLT-FT", 1, "TRUCK"),
                new WarBrigadeSlotDef("HLT-L", 1, "TRUCK"),
            },
            new[]
            {
                new WarBrigadeSlotDef("Truck2-M", 2, "TRUCK"),
                new WarBrigadeSlotDef("Truck2-FT", 1, "TRUCK"),
                new WarBrigadeSlotDef("Truck2-L", 1, "TRUCK"),
            },
            new[] { "TRUCK" },
            emergencyUnitBaseCost: 70f),
    };

    public static IReadOnlyList<WarBrigadeTemplateDef> All => Templates;

    public static bool IsPrimevaSide(byte side) => side == 2;

    public static WarBrigadeTemplateDef GetTemplate(WarBrigadeTemplate template)
    {
        int idx = (int)template;
        return (uint)idx < (uint)Templates.Length ? Templates[idx] : Templates[(int)WarBrigadeTemplate.Mech];
    }

    public static WarBrigadeSlotDef[] GetSlots(WarBrigadeTemplate template, byte side, bool? isPrimevaOverride = null)
    {
        WarBrigadeTemplateDef def = GetTemplate(template);
        bool primeva = isPrimevaOverride ?? IsPrimevaSide(side);
        return primeva ? def.PalaSlots : def.BdfSlots;
    }

    public static int GetTotalUnitCount(WarBrigadeTemplate template, byte side, bool? isPrimevaOverride = null)
    {
        WarBrigadeSlotDef[] slots = GetSlots(template, side, isPrimevaOverride);
        int sum = 0;
        for (int i = 0; i < slots.Length; i++)
            sum += slots[i].Count;
        return sum;
    }

    public static string[] GetCommandTruckKeys(byte side, bool? isPrimevaOverride = null)
    {
        bool primeva = isPrimevaOverride ?? IsPrimevaSide(side);
        return primeva ? PalaCommandTruckKeys : BdfCommandTruckKeys;
    }

    public static bool IsExcludedVehicle(string jsonKey)
    {
        if (string.IsNullOrWhiteSpace(jsonKey)) return true;
        for (int i = 0; i < ExcludedVehicleKeys.Length; i++)
            if (string.Equals(jsonKey, ExcludedVehicleKeys[i], StringComparison.OrdinalIgnoreCase))
                return true;
        if (jsonKey.IndexOf("Trailer", StringComparison.OrdinalIgnoreCase) >= 0 ||
            jsonKey.IndexOf("Container", StringComparison.OrdinalIgnoreCase) >= 0 ||
            jsonKey.IndexOf("Turret", StringComparison.OrdinalIgnoreCase) >= 0 ||
            jsonKey.IndexOf("-TBM", StringComparison.OrdinalIgnoreCase) >= 0)
            return true;
        return false;
    }

    public static bool IsMilitiaVehicle(string jsonKey) =>
        Array.Exists(MilitiaVehicleKeys, key => string.Equals(key, jsonKey, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Returns true if <paramref name="jsonKey"/> belongs to the requested faction chassis family or is a shared light/UGV chassis.
    /// Prevents factories from cross-producing enemy chassis families, and from building the militias' vehicles.
    /// </summary>
    public static bool BelongsToFactionFamily(byte side, string jsonKey, bool? isPrimevaOverride = null)
    {
        if (string.IsNullOrWhiteSpace(jsonKey) || IsMilitiaVehicle(jsonKey)) return false;
        bool primeva = isPrimevaOverride ?? IsPrimevaSide(side);

        bool bdfExclusive =
            string.Equals(jsonKey, "MBT", StringComparison.OrdinalIgnoreCase) ||
            jsonKey.StartsWith("AFV8_", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(jsonKey, "SPAAG2", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(jsonKey, "LCV45", StringComparison.OrdinalIgnoreCase) ||
            jsonKey.StartsWith("HLT-", StringComparison.OrdinalIgnoreCase);

        bool palaExclusive =
            string.Equals(jsonKey, "MBT1", StringComparison.OrdinalIgnoreCase) ||
            jsonKey.StartsWith("Linebreaker_", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(jsonKey, "SPAAG1", StringComparison.OrdinalIgnoreCase) ||
            jsonKey.StartsWith("Truck2-", StringComparison.OrdinalIgnoreCase);

        if (primeva) return !bdfExclusive;
        return !palaExclusive;
    }

    public static string BuildCompositionSummary(WarBrigadeTemplate template, byte side, bool? isPrimevaOverride = null)
    {
        WarBrigadeSlotDef[] slots = GetSlots(template, side, isPrimevaOverride);
        if (slots.Length == 0) return string.Empty;
        var parts = new string[slots.Length];
        for (int i = 0; i < slots.Length; i++)
            parts[i] = $"{slots[i].Count}x {slots[i].JsonKey}";
        return string.Join(" · ", parts);
    }

    public static WarBrigadeTemplateStatusView ComputeTemplateStatus(
        WarBrigadeTemplate template,
        byte side,
        IReadOnlyDictionary<string, int> stockByKey,
        bool? isPrimevaOverride = null)
    {
        WarBrigadeTemplateDef def = GetTemplate(template);
        WarBrigadeSlotDef[] slots = GetSlots(template, side, isPrimevaOverride);
        int totalUnits = 0;
        int missingUnits = 0;
        List<string> missingParts = null;

        for (int i = 0; i < slots.Length; i++)
        {
            WarBrigadeSlotDef slot = slots[i];
            totalUnits += slot.Count;
            int have = 0;
            if (stockByKey != null)
                stockByKey.TryGetValue(slot.JsonKey, out have);
            if (have < slot.Count)
            {
                int need = slot.Count - Math.Max(0, have);
                missingUnits += need;
                missingParts ??= new List<string>(slots.Length);
                missingParts.Add($"{need}x {slot.JsonKey}");
            }
        }

        bool canFromStock = missingUnits == 0;
        float emergencyCost = missingUnits * def.EmergencyUnitBaseCost;
        string missingSummary = canFromStock
            ? "In stock"
            : "Need " + string.Join(", ", missingParts);

        return new WarBrigadeTemplateStatusView(
            def.Template,
            def.Label,
            canFromStock,
            emergencyCost,
            missingSummary,
            BuildCompositionSummary(def.Template, side, isPrimevaOverride),
            totalUnits);
    }

    public static WarBrigadeTemplateStatusView[] ComputeAllTemplateStatuses(
        byte side,
        IReadOnlyDictionary<string, int> stockByKey,
        bool? isPrimevaOverride = null)
    {
        var result = new WarBrigadeTemplateStatusView[Templates.Length];
        for (int i = 0; i < Templates.Length; i++)
            result[i] = ComputeTemplateStatus(Templates[i].Template, side, stockByKey, isPrimevaOverride);
        return result;
    }

    /// <summary>
    /// Aggregates per-vehicle-key replacement deficits across all depleted brigades for <paramref name="side"/>.
    /// Uses explicit <see cref="Brigade.NeededVehicleKeys"/> when present, otherwise derives deficits from the brigade template slots.
    /// </summary>
    public static Dictionary<string, int> ComputeBrigadeDeficits(
        WarModel model,
        byte side,
        Dictionary<string, int> reuse = null,
        bool? isPrimevaOverride = null)
    {
        Dictionary<string, int> deficits = reuse ?? new Dictionary<string, int>(16, StringComparer.OrdinalIgnoreCase);
        deficits.Clear();
        if (model == null || side == 0) return deficits;

        IReadOnlyList<Brigade> brigades = model.Brigades;
        for (int i = 0; i < brigades.Count; i++)
        {
            Brigade b = brigades[i];
            if (b.Side != side) continue;
            if (b.NeededVehicleKeys != null && b.NeededVehicleKeys.Length > 0)
            {
                for (int k = 0; k < b.NeededVehicleKeys.Length; k++)
                {
                    string key = b.NeededVehicleKeys[k];
                    if (string.IsNullOrEmpty(key) || IsExcludedVehicle(key)) continue;
                    deficits[key] = deficits.TryGetValue(key, out int cur) ? cur + 1 : 1;
                }
                continue;
            }

            int missing = Math.Max(0, b.MaxCount - b.AliveCount);
            if (missing <= 0) continue;
            WarBrigadeSlotDef[] slots = GetSlots(b.Template, side, isPrimevaOverride);
            int remaining = missing;
            for (int s = 0; s < slots.Length && remaining > 0; s++)
            {
                int add = Math.Min(remaining, slots[s].Count);
                string key = slots[s].JsonKey;
                if (!IsExcludedVehicle(key))
                    deficits[key] = deficits.TryGetValue(key, out int cur) ? cur + add : add;
                remaining -= add;
            }
        }

        return deficits;
    }

    public static string BuildDefaultBrigadeName(WarBrigadeTemplate template, int serialNumber)
    {
        WarBrigadeTemplateDef def = GetTemplate(template);
        int n = Math.Max(1, serialNumber);
        string ordinal = FormatOrdinal(n);
        return $"{ordinal} {def.ShortTag}";
    }

    public static IReadOnlyList<WarGroupTemplateDef> AllGroups => GroupTemplates;

    public static WarGroupTemplateDef GetGroupTemplate(WarGroupTemplate template)
    {
        int idx = (int)template;
        return (uint)idx < (uint)GroupTemplates.Length ? GroupTemplates[idx] : GroupTemplates[(int)WarGroupTemplate.Mechanized];
    }

    public static WarBrigadeSlotDef[] GetGroupSlots(WarGroupTemplate template, byte side, bool? isPrimevaOverride = null)
    {
        WarGroupTemplateDef def = GetGroupTemplate(template);
        bool primeva = isPrimevaOverride ?? IsPrimevaSide(side);
        return primeva ? def.PalaSlots : def.BdfSlots;
    }

    public static int GetGroupTotalUnitCount(WarGroupTemplate template, byte side, bool? isPrimevaOverride = null)
    {
        WarBrigadeSlotDef[] slots = GetGroupSlots(template, side, isPrimevaOverride);
        int sum = 0;
        for (int i = 0; i < slots.Length; i++)
            sum += slots[i].Count;
        return sum;
    }

    public static string[] GetSupplyConvoyTruckKeys(byte side, bool? isPrimevaOverride = null)
    {
        bool primeva = isPrimevaOverride ?? IsPrimevaSide(side);
        return primeva ? PalaSupplyTruckKeys : BdfSupplyTruckKeys;
    }

    public static string FormatReadableVehicleLabel(string jsonKey, int count)
    {
        bool plural = count != 1;
        if (string.IsNullOrEmpty(jsonKey)) return plural ? "Vehicles" : "Vehicle";
        if (jsonKey.Equals("MBT", StringComparison.OrdinalIgnoreCase) ||
            jsonKey.Equals("MBT1", StringComparison.OrdinalIgnoreCase))
            return plural ? "Tanks" : "Tank";
        if (jsonKey.Contains("IFV", StringComparison.OrdinalIgnoreCase))
            return plural ? "IFVs" : "IFV";
        if (jsonKey.Contains("APC", StringComparison.OrdinalIgnoreCase))
            return plural ? "APCs" : "APC";
        if (jsonKey.StartsWith("SPAAG", StringComparison.OrdinalIgnoreCase))
            return plural ? "SPAAGs" : "SPAAG";
        if (jsonKey.Equals("RadarSAM1", StringComparison.OrdinalIgnoreCase))
            return plural ? "SAMs" : "SAM";
        if (jsonKey.Contains("_SAM", StringComparison.OrdinalIgnoreCase) ||
            jsonKey.Contains("_AA", StringComparison.OrdinalIgnoreCase))
            return "SHORAD";
        if (jsonKey.EndsWith("-R", StringComparison.OrdinalIgnoreCase))
            return plural ? "Radars" : "Radar";
        if (jsonKey.Contains("MART", StringComparison.OrdinalIgnoreCase) ||
            jsonKey.Contains("MLRS", StringComparison.OrdinalIgnoreCase))
            return "Artillery";
        if (jsonKey.Equals("LCV45", StringComparison.OrdinalIgnoreCase) ||
            jsonKey.Contains("MRAP", StringComparison.OrdinalIgnoreCase))
            return "Recon";
        if (jsonKey.Contains("_AT", StringComparison.OrdinalIgnoreCase))
            return "AT";
        if (jsonKey.Contains("Dozer", StringComparison.OrdinalIgnoreCase))
            return plural ? "Dozers" : "Dozer";
        if (jsonKey.StartsWith("UGV", StringComparison.OrdinalIgnoreCase))
            return plural ? "UGVs" : "UGV";
        if (jsonKey.EndsWith("-M", StringComparison.OrdinalIgnoreCase))
            return "Ammo";
        if (jsonKey.EndsWith("-FT", StringComparison.OrdinalIgnoreCase))
            return "Fuel";
        if (jsonKey.EndsWith("-L", StringComparison.OrdinalIgnoreCase) ||
            jsonKey.EndsWith("-FC", StringComparison.OrdinalIgnoreCase))
            return "Logistics";
        return plural ? "Vehicles" : "Vehicle";
    }

    public static string BuildGroupCompositionSummary(WarGroupTemplate template, byte side, bool? isPrimevaOverride = null)
    {
        WarBrigadeSlotDef[] slots = GetGroupSlots(template, side, isPrimevaOverride);
        if (slots.Length == 0) return string.Empty;
        var parts = new string[slots.Length];
        for (int i = 0; i < slots.Length; i++)
            parts[i] = $"{slots[i].Count} {FormatReadableVehicleLabel(slots[i].JsonKey, slots[i].Count)}";
        return string.Join(" · ", parts);
    }

    public static string BuildDefaultGroupName(WarGroupTemplate template, int serialNumber)
    {
        WarGroupTemplateDef def = GetGroupTemplate(template);
        int n = Math.Max(1, serialNumber);
        return $"{FormatOrdinal(n)} {def.ShortTag}";
    }

    public static WarGroupTemplateStatusView ComputeGroupTemplateStatus(
        WarGroupTemplate template,
        byte side,
        IReadOnlyDictionary<string, int> stockByKey,
        bool? isPrimevaOverride = null)
    {
        WarGroupTemplateDef def = GetGroupTemplate(template);
        WarBrigadeSlotDef[] slots = GetGroupSlots(template, side, isPrimevaOverride);
        int totalUnits = 0;
        int missingUnits = 0;

        for (int i = 0; i < slots.Length; i++)
        {
            WarBrigadeSlotDef slot = slots[i];
            totalUnits += slot.Count;
            int have = 0;
            if (stockByKey != null)
                stockByKey.TryGetValue(slot.JsonKey, out have);
            if (have < slot.Count)
            {
                int need = slot.Count - Math.Max(0, have);
                missingUnits += need;
            }
        }

        bool canFromStock = missingUnits == 0;
        float emergencyCost = missingUnits * def.EmergencyUnitBaseCost;
        string missingSummary = canFromStock ? "In stock" : $"Need {missingUnits} more";

        return new WarGroupTemplateStatusView(
            def.Template,
            def.Label,
            def.ShortTag,
            canFromStock,
            emergencyCost,
            BuildGroupCompositionSummary(def.Template, side, isPrimevaOverride),
            missingSummary,
            totalUnits);
    }

    public static WarGroupTemplateStatusView[] ComputeAllGroupTemplateStatuses(
        byte side,
        IReadOnlyDictionary<string, int> stockByKey,
        bool? isPrimevaOverride = null)
    {
        var result = new WarGroupTemplateStatusView[GroupTemplates.Length];
        for (int i = 0; i < GroupTemplates.Length; i++)
            result[i] = ComputeGroupTemplateStatus(GroupTemplates[i].Template, side, stockByKey, isPrimevaOverride);
        return result;
    }

    public static Dictionary<string, int> ComputeGroupDeficits(
        WarModel model,
        byte side,
        Dictionary<string, int> reuse = null,
        bool? isPrimevaOverride = null)
    {
        Dictionary<string, int> deficits = reuse ?? new Dictionary<string, int>(16, StringComparer.OrdinalIgnoreCase);
        deficits.Clear();
        if (model == null || side == 0) return deficits;

        IReadOnlyList<BattleGroup> groups = model.Groups;
        if (groups.Count == 0 && model.Brigades.Count > 0)
            return ComputeBrigadeDeficits(model, side, deficits, isPrimevaOverride);

        for (int i = 0; i < groups.Count; i++)
        {
            BattleGroup g = groups[i];
            if (g.Side != side) continue;
            if (g.NeededVehicleKeys != null && g.NeededVehicleKeys.Length > 0)
            {
                for (int k = 0; k < g.NeededVehicleKeys.Length; k++)
                {
                    string key = g.NeededVehicleKeys[k];
                    if (string.IsNullOrEmpty(key) || IsExcludedVehicle(key)) continue;
                    deficits[key] = deficits.TryGetValue(key, out int cur) ? cur + 1 : 1;
                }
                continue;
            }

            int missing = Math.Max(0, g.MaxCount - g.AliveCount - g.PendingSpawns);
            if (missing <= 0) continue;
            WarBrigadeSlotDef[] slots = GetGroupSlots(g.Template, side, isPrimevaOverride);
            int remaining = missing;
            for (int s = 0; s < slots.Length && remaining > 0; s++)
            {
                int add = Math.Min(remaining, slots[s].Count);
                string key = slots[s].JsonKey;
                if (!IsExcludedVehicle(key))
                    deficits[key] = deficits.TryGetValue(key, out int cur) ? cur + add : add;
                remaining -= add;
            }
        }

        return deficits;
    }

    public static WarGroupTemplate ClassifyGroupTemplateFromKeys(IReadOnlyList<string> keys)
    {
        if (keys == null || keys.Count == 0) return WarGroupTemplate.Mechanized;
        int mbt = 0, afv = 0, ad = 0, arty = 0, recon = 0, log = 0;
        for (int i = 0; i < keys.Count; i++)
        {
            string k = keys[i] ?? string.Empty;
            if (IsArtilleryVehicleKey(k)) arty++;
            else if (IsAirDefenseVehicleKey(k)) ad++;
            else if (IsSupportVehicleKey(k)) log++;
            else if (k.IndexOf("MBT", StringComparison.OrdinalIgnoreCase) >= 0) mbt++;
            else if (k.IndexOf("LCV", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     k.IndexOf("MRAP", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     k.IndexOf("UGV", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     k.IndexOf("LightTruck", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     k.IndexOf("6x6", StringComparison.OrdinalIgnoreCase) >= 0) recon++;
            else afv++;
        }

        if (arty >= 2 && arty * 2 >= keys.Count) return WarGroupTemplate.FireSupport;
        if (ad * 2 >= keys.Count) return WarGroupTemplate.AirDefense;
        if (log * 2 >= keys.Count) return WarGroupTemplate.Logistics;
        if (mbt >= 2 && mbt >= recon) return WarGroupTemplate.Armor;
        if (recon > afv && recon >= mbt) return WarGroupTemplate.AssaultRecon;
        return WarGroupTemplate.Mechanized;
    }

    public static bool IsSensorVehicleKey(string jsonKey)
    {
        if (string.IsNullOrEmpty(jsonKey)) return false;
        return IsAirDefenseVehicleKey(jsonKey) ||
               jsonKey.IndexOf("-R", StringComparison.OrdinalIgnoreCase) >= 0 ||
               jsonKey.IndexOf("Radar", StringComparison.OrdinalIgnoreCase) >= 0 ||
               jsonKey.IndexOf("LCV", StringComparison.OrdinalIgnoreCase) >= 0 ||
               jsonKey.IndexOf("MRAP", StringComparison.OrdinalIgnoreCase) >= 0 ||
               jsonKey.IndexOf("Recon", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    public static bool IsAirDefenseVehicleKey(string jsonKey)
    {
        if (string.IsNullOrEmpty(jsonKey)) return false;
        return jsonKey.IndexOf("SAM", StringComparison.OrdinalIgnoreCase) >= 0 ||
               jsonKey.IndexOf("SPAAG", StringComparison.OrdinalIgnoreCase) >= 0 ||
               jsonKey.IndexOf("AAA", StringComparison.OrdinalIgnoreCase) >= 0 ||
               jsonKey.EndsWith("_AA", StringComparison.OrdinalIgnoreCase) ||
               jsonKey.IndexOf("-R", StringComparison.OrdinalIgnoreCase) >= 0 ||
               jsonKey.IndexOf("Radar", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    public static bool IsArtilleryVehicleKey(string jsonKey)
    {
        if (string.IsNullOrEmpty(jsonKey)) return false;
        return jsonKey.IndexOf("MART", StringComparison.OrdinalIgnoreCase) >= 0 ||
               jsonKey.IndexOf("MLRS", StringComparison.OrdinalIgnoreCase) >= 0 ||
               jsonKey.IndexOf("Arty", StringComparison.OrdinalIgnoreCase) >= 0 ||
               jsonKey.IndexOf("Artillery", StringComparison.OrdinalIgnoreCase) >= 0 ||
               jsonKey.IndexOf("Mortar", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    public static bool IsSupportVehicleKey(string jsonKey)
    {
        if (string.IsNullOrEmpty(jsonKey)) return false;
        return string.Equals(jsonKey, "HLT-M", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(jsonKey, "HLT-FT", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(jsonKey, "HLT-L", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(jsonKey, "HLT-FC", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(jsonKey, "Truck2-M", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(jsonKey, "Truck2-FT", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(jsonKey, "Truck2-L", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(jsonKey, "Truck2-FC", StringComparison.OrdinalIgnoreCase) ||
               jsonKey.IndexOf("Fuel", StringComparison.OrdinalIgnoreCase) >= 0 ||
               jsonKey.IndexOf("Munition", StringComparison.OrdinalIgnoreCase) >= 0 ||
               jsonKey.IndexOf("Logistics", StringComparison.OrdinalIgnoreCase) >= 0 ||
               jsonKey.IndexOf("Repair", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    public static WarGroupTemplate MapLegacyTemplate(WarBrigadeTemplate legacy) => legacy switch
    {
        WarBrigadeTemplate.Armored => WarGroupTemplate.Armor,
        WarBrigadeTemplate.ShoradSam => WarGroupTemplate.AirDefense,
        WarBrigadeTemplate.Artillery => WarGroupTemplate.FireSupport,
        WarBrigadeTemplate.Recon or WarBrigadeTemplate.Engineer or WarBrigadeTemplate.UrbanAssault => WarGroupTemplate.AssaultRecon,
        WarBrigadeTemplate.Logistics or WarBrigadeTemplate.ConvoyEscort => WarGroupTemplate.Logistics,
        _ => WarGroupTemplate.Mechanized,
    };

    private static string FormatOrdinal(int n)
    {
        int mod100 = n % 100;
        if (mod100 >= 11 && mod100 <= 13) return $"{n}th";
        return (n % 10) switch
        {
            1 => $"{n}st",
            2 => $"{n}nd",
            3 => $"{n}rd",
            _ => $"{n}th",
        };
    }
}
