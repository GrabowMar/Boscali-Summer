using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain.War;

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

/// <summary>
/// Faction-authentic ground brigade templates verified against Nuclear Option's live VehicleDefinition catalog.
/// Pure C# (no Unity references) so offline tests and host/client logic share one source of truth.
/// </summary>
internal static class WarBrigadeCatalog
{
    public const int TemplateCount = 9;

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
    };

    public static readonly string[] BdfCommandTruckKeys = { "HLT-FC", "HLT-L", "LCV45" };
    public static readonly string[] PalaCommandTruckKeys = { "Truck2-FC", "Truck2-L", "Truck2-MRAP" };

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

    /// <summary>
    /// Returns true if <paramref name="jsonKey"/> belongs to the requested faction chassis family or is a shared light/UGV chassis.
    /// Prevents factories from cross-producing enemy chassis families.
    /// </summary>
    public static bool BelongsToFactionFamily(byte side, string jsonKey, bool? isPrimevaOverride = null)
    {
        if (string.IsNullOrWhiteSpace(jsonKey)) return false;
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
        string ordinal = n switch
        {
            1 => "1st",
            2 => "2nd",
            3 => "3rd",
            _ => $"{n}th",
        };
        return $"{ordinal} {def.ShortTag}";
    }
}
