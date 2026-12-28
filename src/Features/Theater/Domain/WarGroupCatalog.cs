using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain;

internal readonly struct WarGroupSlotDef
{
    public readonly string JsonKey;
    public readonly int Count;
    public readonly string VehicleTypeTag;

    public WarGroupSlotDef(string jsonKey, int count, string vehicleTypeTag)
    {
        JsonKey = jsonKey ?? string.Empty;
        Count = count > 0 ? count : 1;
        VehicleTypeTag = vehicleTypeTag ?? string.Empty;
    }
}

internal sealed class WarGroupTemplateDef
{
    public WarGroupTemplate Template { get; }
    public string Label { get; }
    public string ShortTag { get; }
    public WarGroupMission DefaultMission { get; }
    public WarGroupSlotDef[] BdfSlots { get; }
    public WarGroupSlotDef[] PalaSlots { get; }
    public string[] FallbackVehicleTypes { get; }
    public float EmergencyUnitBaseCost { get; }

    public WarGroupTemplateDef(
        WarGroupTemplate template,
        string label,
        string shortTag,
        WarGroupMission defaultMission,
        WarGroupSlotDef[] bdfSlots,
        WarGroupSlotDef[] palaSlots,
        string[] fallbackVehicleTypes,
        float emergencyUnitBaseCost)
    {
        Template = template;
        Label = label ?? string.Empty;
        ShortTag = shortTag ?? string.Empty;
        DefaultMission = defaultMission;
        BdfSlots = bdfSlots ?? Array.Empty<WarGroupSlotDef>();
        PalaSlots = palaSlots ?? Array.Empty<WarGroupSlotDef>();
        FallbackVehicleTypes = fallbackVehicleTypes ?? Array.Empty<string>();
        EmergencyUnitBaseCost = emergencyUnitBaseCost > 0f ? emergencyUnitBaseCost : 80f;
    }
}

/// <summary>
/// Faction-authentic ground Battle Group templates verified against Nuclear Option's live VehicleDefinition catalog.
/// Pure C# (no Unity references) so offline tests and host/client logic share one source of truth.
/// </summary>
internal static class WarGroupCatalog
{
    public const int GroupTemplateCount = 6;

    /// <summary>
    /// Unpowered trailers, static containers, and ballistic/nuclear launchers that must never appear in mobile groups.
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
            WarGroupMission.Objective,
            new[]
            {
                new WarGroupSlotDef("MBT", 5, "MBT"),
                new WarGroupSlotDef("AFV8_IFV", 5, "AFV"),
                new WarGroupSlotDef("SPAAG2", 1, "AAA"),
                new WarGroupSlotDef("HLT-M", 1, "TRUCK"),
            },
            new[]
            {
                new WarGroupSlotDef("MBT1", 5, "MBT"),
                new WarGroupSlotDef("Linebreaker_IFV", 5, "AFV"),
                new WarGroupSlotDef("SPAAG1", 1, "AAA"),
                new WarGroupSlotDef("Truck2-M", 1, "TRUCK"),
            },
            new[] { "MBT", "AFV", "AAA", "TRUCK" },
            emergencyUnitBaseCost: 95f),

        new WarGroupTemplateDef(
            WarGroupTemplate.Mechanized,
            "Mechanized Battle Group",
            "MECH",
            WarGroupMission.Objective,
            new[]
            {
                new WarGroupSlotDef("AFV8_IFV", 5, "AFV"),
                new WarGroupSlotDef("AFV8_APC", 4, "AFV"),
                new WarGroupSlotDef("LCV45", 2, "LCV"),
                new WarGroupSlotDef("AFV8_SAM", 1, "IR_SAM"),
                new WarGroupSlotDef("HLT-M", 1, "TRUCK"),
            },
            new[]
            {
                new WarGroupSlotDef("Linebreaker_IFV", 5, "AFV"),
                new WarGroupSlotDef("Linebreaker_APC", 4, "AFV"),
                new WarGroupSlotDef("MBT1", 2, "MBT"),
                new WarGroupSlotDef("Linebreaker_SAM", 1, "IR_SAM"),
                new WarGroupSlotDef("Truck2-M", 1, "TRUCK"),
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
                new WarGroupSlotDef("RadarSAM1", 2, "R_SAM"),
                new WarGroupSlotDef("HLT-R", 1, "RDR"),
                new WarGroupSlotDef("AFV8_SAM", 3, "IR_SAM"),
                new WarGroupSlotDef("SPAAG2", 2, "AAA"),
            },
            new[]
            {
                new WarGroupSlotDef("RadarSAM1", 2, "R_SAM"),
                new WarGroupSlotDef("Truck2-R", 1, "RDR"),
                new WarGroupSlotDef("Linebreaker_SAM", 3, "IR_SAM"),
                new WarGroupSlotDef("SPAAG1", 2, "AAA"),
            },
            new[] { "R_SAM", "RDR", "IR_SAM", "AAA" },
            emergencyUnitBaseCost: 95f),

        new WarGroupTemplateDef(
            WarGroupTemplate.FireSupport,
            "Fire Support Battalion",
            "FIRES",
            WarGroupMission.Objective,
            new[]
            {
                new WarGroupSlotDef("HLT-MART", 4, "ART"),
                new WarGroupSlotDef("HLT-M", 2, "TRUCK"),
                new WarGroupSlotDef("AFV8_SAM", 2, "IR_SAM"),
            },
            new[]
            {
                new WarGroupSlotDef("Truck2-MLRS", 4, "ART"),
                new WarGroupSlotDef("Truck2-M", 2, "TRUCK"),
                new WarGroupSlotDef("Linebreaker_SAM", 2, "IR_SAM"),
            },
            new[] { "ART", "TRUCK", "IR_SAM" },
            emergencyUnitBaseCost: 105f),

        new WarGroupTemplateDef(
            WarGroupTemplate.AssaultRecon,
            "Assault & Recon Group",
            "RECON",
            WarGroupMission.Objective,
            new[]
            {
                new WarGroupSlotDef("6x6_1_IFV", 4, "LCV"),
                new WarGroupSlotDef("6x6_1_AT", 4, "LCV"),
                new WarGroupSlotDef("LCV45", 2, "LCV"),
                new WarGroupSlotDef("6x6_1_AA", 1, "AAA"),
                new WarGroupSlotDef("HLT-M", 1, "TRUCK"),
            },
            new[]
            {
                new WarGroupSlotDef("6x6_1_IFV", 4, "LCV"),
                new WarGroupSlotDef("6x6_1_AT", 4, "LCV"),
                new WarGroupSlotDef("6x6_1_APC", 2, "LCV"),
                new WarGroupSlotDef("6x6_1_AA", 1, "AAA"),
                new WarGroupSlotDef("Truck2-M", 1, "TRUCK"),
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
                new WarGroupSlotDef("HLT-M", 4, "TRUCK"),
                new WarGroupSlotDef("HLT-FT", 2, "TRUCK"),
                new WarGroupSlotDef("HLT-L", 2, "TRUCK"),
                new WarGroupSlotDef("LightTruck1_AA", 2, "IR_SAM"),
            },
            new[]
            {
                new WarGroupSlotDef("Truck2-M", 4, "TRUCK"),
                new WarGroupSlotDef("Truck2-FT", 2, "TRUCK"),
                new WarGroupSlotDef("Truck2-L", 2, "TRUCK"),
                new WarGroupSlotDef("LightTruck1_AA", 2, "IR_SAM"),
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

    public static bool IsPrimevaSide(byte side) => side == 2;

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

    public static IReadOnlyList<WarGroupTemplateDef> AllGroups => GroupTemplates;

    public static WarGroupTemplateDef GetGroupTemplate(WarGroupTemplate template)
    {
        int idx = (int)template;
        return (uint)idx < (uint)GroupTemplates.Length ? GroupTemplates[idx] : GroupTemplates[(int)WarGroupTemplate.Mechanized];
    }

    public static WarGroupSlotDef[] GetGroupSlots(WarGroupTemplate template, byte side, bool? isPrimevaOverride = null)
    {
        WarGroupTemplateDef def = GetGroupTemplate(template);
        bool primeva = isPrimevaOverride ?? IsPrimevaSide(side);
        return primeva ? def.PalaSlots : def.BdfSlots;
    }

    public static int GetGroupTotalUnitCount(WarGroupTemplate template, byte side, bool? isPrimevaOverride = null)
    {
        WarGroupSlotDef[] slots = GetGroupSlots(template, side, isPrimevaOverride);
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
        WarGroupSlotDef[] slots = GetGroupSlots(template, side, isPrimevaOverride);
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
        WarGroupSlotDef[] slots = GetGroupSlots(template, side, isPrimevaOverride);
        int totalUnits = 0;
        int missingUnits = 0;

        for (int i = 0; i < slots.Length; i++)
        {
            WarGroupSlotDef slot = slots[i];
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
            WarGroupSlotDef[] slots = GetGroupSlots(g.Template, side, isPrimevaOverride);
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
