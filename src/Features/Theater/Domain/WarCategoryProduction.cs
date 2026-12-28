using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain;

internal sealed class WarSideCategoryState
{
    public readonly int[] Points = new int[WarCategoryProduction.CategoryCount];
    public readonly float[] Progress = new float[WarCategoryProduction.CategoryCount];
    public readonly int[] CategoryStocks = new int[WarCategoryProduction.CategoryCount];
    public readonly int[] CategoryUnitCounts = new int[WarCategoryProduction.CategoryCount];
    public readonly string[] CategoryBreakdowns = new string[WarCategoryProduction.CategoryCount];
    public readonly int[] CategoryCursors = new int[WarCategoryProduction.CategoryCount];

    public int IntactFactories;
    public int DamagedFactories;
    /// <summary>Host only: the most factory buildings the side has had. Zero on a map that gave it none.</summary>
    public int PeakFactories;
    public float SyntheticCapacity;
    public float IndustrialEfficiencyPct = 100f;
    public bool HasSyncedIndustrialEfficiency;
    public float SyncedIndustrialEfficiencyPct;
    public float EconomyGrowthPerMin;
    public float ResourceBoostPct;

    public WarSideCategoryState()
    {
        ResetDefaults();
    }

    public void ResetDefaults()
    {
        for (int i = 0; i < WarCategoryProduction.CategoryCount; i++)
        {
            Points[i] = WarCategoryProduction.DefaultPoints[i];
            Progress[i] = 0f;
            CategoryStocks[i] = 0;
            CategoryUnitCounts[i] = 0;
            CategoryBreakdowns[i] = string.Empty;
            CategoryCursors[i] = 0;
        }
        IntactFactories = 0;
        DamagedFactories = 0;
        PeakFactories = 0;
        SyntheticCapacity = 0f;
        IndustrialEfficiencyPct = 100f;
        HasSyncedIndustrialEfficiency = false;
        SyncedIndustrialEfficiencyPct = 0f;
        EconomyGrowthPerMin = 0f;
        ResourceBoostPct = 0f;
    }

    public int TotalPoints()
    {
        int sum = 0;
        for (int i = 0; i < Points.Length; i++)
            sum += Points[i];
        return sum;
    }
}

/// <summary>
/// Rules for factory production points: sorts units into fighters, heavy air, armour or SAM, shares points between them,
/// applies presets and works out industrial efficiency.
/// </summary>
internal static class WarCategoryProduction
{
    public const int CategoryCount = 6;
    public const int MaxPointsPerCategory = 32;
    public const int MinTotalPoints = 1;

    public static readonly int[] DefaultPoints = { 2, 2, 3, 2, 3, 2 };

    public static string CategoryName(WarProductionCategory category) => category switch
    {
        WarProductionCategory.Economy => "Economy",
        WarProductionCategory.Resources => "Resources",
        WarProductionCategory.LightAir => "Fighters / Light Air",
        WarProductionCategory.HeavyRotaryAir => "Heavy / Rotary Air",
        WarProductionCategory.ArmorMech => "Armor & Mech",
        WarProductionCategory.SamSupport => "SAM / Support",
        _ => "Unknown",
    };

    public static WarProductionCategory ClassifyUnit(
        bool isAircraft,
        float massOrCost,
        string keyOrCategory,
        string roleTags = null)
    {
        string k = keyOrCategory ?? string.Empty;
        string tags = roleTags ?? string.Empty;

        if (isAircraft)
        {
            if (ContainsAnyIgnoreCase(k, HeavyRotaryAirTokens) ||
                ContainsAnyIgnoreCase(tags, HeavyRotaryTagTokens))
                return WarProductionCategory.HeavyRotaryAir;

            if (ContainsAnyIgnoreCase(k, LightAirTokens) ||
                ContainsAnyIgnoreCase(tags, LightAirTagTokens))
                return WarProductionCategory.LightAir;

            // High-mass fallback for unknown heavy bombers/transports.
            return massOrCost >= 18000f
                ? WarProductionCategory.HeavyRotaryAir
                : WarProductionCategory.LightAir;
        }

        // Ground vehicles: check air-defense / radar / logistics first so AA/SAM variants
        // on AFV/LCV/HLT/MSV chassis route cleanly into SamSupport.
        if (ContainsAnyIgnoreCase(k, SamSupportTokens) ||
            ContainsAnyIgnoreCase(tags, SamSupportTagTokens) ||
            HasStandaloneAaSuffix(k))
            return WarProductionCategory.SamSupport;

        if (ContainsAnyIgnoreCase(k, ArmorMechTokens) ||
            ContainsAnyIgnoreCase(tags, ArmorMechTagTokens))
            return WarProductionCategory.ArmorMech;

        return WarProductionCategory.ArmorMech;
    }

    public static float ComputeShare(WarSideCategoryState state, WarProductionCategory category)
    {
        if (state == null) return 0f;
        int idx = (int)category;
        if ((uint)idx >= CategoryCount) return 0f;
        int total = state.TotalPoints();
        return total > 0 ? state.Points[idx] / (float)total : 0f;
    }

    /// <summary>
    /// Selects the next unit key index to produce within a category, prioritizing vehicles currently needed by depleted
    /// brigades before falling back to round-robin rotation.
    /// </summary>
    public static int PickDeficitBiasedIndex(
        IReadOnlyList<string> candidateKeys,
        IReadOnlyDictionary<string, int> deficits,
        ref int cursor)
    {
        if (candidateKeys == null || candidateKeys.Count == 0) return -1;
        int count = candidateKeys.Count;
        int start = ((cursor % count) + count) % count;

        if (deficits != null && deficits.Count > 0)
        {
            int bestIdx = -1;
            int bestNeed = 0;
            for (int offset = 0; offset < count; offset++)
            {
                int idx = (start + offset) % count;
                string key = candidateKeys[idx];
                if (string.IsNullOrEmpty(key)) continue;
                if (deficits.TryGetValue(key, out int need) && need > bestNeed)
                {
                    bestNeed = need;
                    bestIdx = idx;
                }
            }
            if (bestIdx >= 0)
            {
                cursor = (bestIdx + 1) % count;
                return bestIdx;
            }
        }

        cursor = (start + 1) % count;
        return start;
    }

    public static WarOrderResult AdjustPoints(WarModel model, byte side, WarProductionCategory category, int delta)
    {
        if (model == null || side == 0)
            return new WarOrderResult(false, "Production unavailable");
        if ((byte)category >= CategoryCount)
            return new WarOrderResult(false, "Invalid production category");
        if (delta != -1 && delta != 1)
            return new WarOrderResult(false, "Adjustment step must be +1 or -1");

        WarSideState sideState = model.GetOrCreateSideState(side);
        WarSideCategoryState prod = sideState.Production;
        int idx = (int)category;
        int current = prod.Points[idx];
        int next = current + delta;
        if (next < 0)
            return new WarOrderResult(false, $"{CategoryName(category)} already at 0");
        if (next > MaxPointsPerCategory)
            return new WarOrderResult(false, $"{CategoryName(category)} at max ({MaxPointsPerCategory})");

        int total = prod.TotalPoints();
        if (total + delta < MinTotalPoints)
            return new WarOrderResult(false, "At least 1 total allocation point is required");

        prod.Points[idx] = next;
        prod.HasSyncedIndustrialEfficiency = false;
        prod.SyncedIndustrialEfficiencyPct = 0f;
        WarEconomyModel.TickSide(model, side, 0f, advanceFundsLocally: false);
        model.MarkDirty();

        float pct = prod.TotalPoints() > 0 ? (next * 100f) / prod.TotalPoints() : 0f;
        return new WarOrderResult(true, $"{CategoryName(category)}: {next} pts ({pct:0}%)");
    }

    public static WarOrderResult ApplyEconomyPreset(WarModel model, byte side, WarEconomyPreset preset)
    {
        if (model == null || side == 0)
            return new WarOrderResult(false, "Production unavailable");

        int[] weights = preset switch
        {
            WarEconomyPreset.ArmorSurge => ArmorSurgePresetPoints,
            WarEconomyPreset.AirBlitz => AirBlitzPresetPoints,
            WarEconomyPreset.Fortress => FortressPresetPoints,
            _ => DefaultPoints,
        };
        string label = preset switch
        {
            WarEconomyPreset.ArmorSurge => "Armor Surge",
            WarEconomyPreset.AirBlitz => "Air Blitz",
            WarEconomyPreset.Fortress => "Fortress",
            _ => "Balanced",
        };

        WarSideState sideState = model.GetOrCreateSideState(side);
        WarSideCategoryState prod = sideState.Production;
        for (int i = 0; i < CategoryCount; i++)
            prod.Points[i] = weights[i];
        prod.HasSyncedIndustrialEfficiency = false;
        prod.SyncedIndustrialEfficiencyPct = 0f;
        WarEconomyModel.TickSide(model, side, 0f, advanceFundsLocally: false);
        model.MarkDirty();
        return new WarOrderResult(true, $"Economy preset: {label}");
    }

    private static readonly int[] ArmorSurgePresetPoints = { 1, 1, 2, 1, 6, 3 };
    private static readonly int[] AirBlitzPresetPoints = { 1, 1, 5, 5, 1, 1 };
    private static readonly int[] FortressPresetPoints = { 2, 2, 2, 2, 2, 4 };

    // A destroyed building leaves the unit list, so the damage is what is missing from the most the side had.
    // Owned industrial zones keep one line running, so production slows but never stops; a side that never had a
    // factory building produces from its zones.
    // shortcut: a captured factory reads as damaged to the side that lost it; count buildings by id if that matters.
    public static void CountFactories(WarSideCategoryState prod, int intact, int damaged, int factoryZones)
    {
        prod.PeakFactories = Math.Max(prod.PeakFactories, intact + damaged);
        bool buildings = prod.PeakFactories > 0;
        prod.IntactFactories = !buildings ? factoryZones : intact > 0 ? intact : Math.Min(1, factoryZones);
        prod.DamagedFactories = buildings ? prod.PeakFactories - intact : 0;
    }

    public static void RecomputeDerivedMetrics(WarModel model, byte side)
    {
        if (model == null || side == 0) return;
        WarSideState sideState = model.GetOrCreateSideState(side);
        WarSideCategoryState prod = sideState.Production;
        WarSideEconomyState econ = sideState.Economy;

        int total = Math.Max(1, prod.TotalPoints());
        float econShare = prod.Points[(int)WarProductionCategory.Economy] / (float)total;
        float resShare = prod.Points[(int)WarProductionCategory.Resources] / (float)total;

        float effCapacity = prod.IntactFactories + prod.SyntheticCapacity;
        if (effCapacity <= 0f)
        {
            // Fallback to zone factory count in pure-domain simulations without Unity Factory components.
            int zoneFactories = CountOwnedFactoryZones(model, side);
            if (zoneFactories > 0)
            {
                prod.IntactFactories = zoneFactories;
                effCapacity = zoneFactories + prod.SyntheticCapacity;
            }
        }

        float factoryMult = model.SideStat(side, "factory_output");
        // Also honor any zone-scoped factory_output bonus on owned Factory zones.
        int ownedFactoryZones = 0;
        float zoneFactoryMultSum = 0f;
        for (int i = 0; i < model.Zones.Count; i++)
        {
            Zone z = model.Zones[i];
            if (z.Owner == side && z.Kind == WarZoneKind.Factory)
            {
                ownedFactoryZones++;
                zoneFactoryMultSum += model.EvaluateStat(WarEffectTargetKind.Zone, z.Id, "factory_output", 1f, out _);
            }
        }
        if (ownedFactoryZones > 0)
            factoryMult *= Math.Clamp(zoneFactoryMultSum / ownedFactoryZones, 0.25f, 3f);
        prod.ResourceBoostPct = resShare * 200f + (model.SideStat(side, "resource_yield") - 1f) * 100f;

        float minResourceEff = 1f;
        if (prod.HasSyncedIndustrialEfficiency && prod.SyncedIndustrialEfficiencyPct > 0f)
        {
            prod.IndustrialEfficiencyPct = prod.SyncedIndustrialEfficiencyPct;
        }
        else if (econ.Resources != null && econ.Resources.Length == 4)
        {
            float sum = 0f;
            for (int i = 0; i < 4; i++)
            {
                float e = econ.Resources[i].Efficiency > 0f ? econ.Resources[i].Efficiency : 1f;
                sum += e;
                if (e < minResourceEff) minResourceEff = e;
            }
            float avgEff = sum * 0.25f;
            prod.IndustrialEfficiencyPct = Math.Clamp((0.55f * avgEff + 0.45f * minResourceEff) * 100f * factoryMult, 25f, 180f);
        }
        else
        {
            prod.IndustrialEfficiencyPct = Math.Clamp(100f * factoryMult, 25f, 180f);
        }

        // Synthetic capacity growth per minute from Economy allocation
        prod.EconomyGrowthPerMin = effCapacity * econShare * 0.08f * factoryMult * model.SideStat(side, "income");
    }

    public static float CategoryOutputMult(WarModel model, byte side, WarProductionCategory cat) => cat switch
    {
        WarProductionCategory.LightAir => model.SideStat(side, "light_air"),
        WarProductionCategory.HeavyRotaryAir => model.SideStat(side, "heavy_air"),
        WarProductionCategory.ArmorMech => model.SideStat(side, "armor_output"),
        WarProductionCategory.SamSupport => model.SideStat(side, "sam_output"),
        _ => 1f,
    };

    public static WarCategoryProductionView BuildView(WarModel model, byte side, bool enabled)
    {
        if (model == null || side == 0)
            return new WarCategoryProductionView { Categories = Array.Empty<WarCategoryLineView>() };

        WarSideState sideState = model.GetOrCreateSideState(side);
        WarSideCategoryState prod = sideState.Production;
        WarSideEconomyState econ = sideState.Economy;
        RecomputeDerivedMetrics(model, side);

        int total = Math.Max(1, prod.TotalPoints());
        float effCapacity = Math.Max(0f, prod.IntactFactories + prod.SyntheticCapacity);
        float effMult = prod.IndustrialEfficiencyPct / 100f;

        var lines = new WarCategoryLineView[CategoryCount];
        for (int i = 0; i < CategoryCount; i++)
        {
            var cat = (WarProductionCategory)i;
            int pts = prod.Points[i];
            float share = pts / (float)total;

            string outputSummary;
            string breakdown = prod.CategoryBreakdowns[i];
            if (cat == WarProductionCategory.Economy)
            {
                // What these points add to the treasury's income.
                float fundsPerMin = econ.IncomePerMin * (1f - WarEconomyModel.TreasuryShare(0f) / WarEconomyModel.TreasuryShare(share));
                outputSummary = $"+${fundsPerMin:0}K/min · +{prod.EconomyGrowthPerMin:0.00} fac/min";
                if (string.IsNullOrEmpty(breakdown))
                    breakdown = "Treasury cashflow, GDP growth & synthetic plants";
            }
            else if (cat == WarProductionCategory.Resources)
            {
                outputSummary = $"+{prod.ResourceBoostPct:0}% yield";
                if (string.IsNullOrEmpty(breakdown))
                    breakdown = "Oil, Metals, Rare Earths & Uranium plants";
            }
            else
            {
                float catMult = CategoryOutputMult(model, side, cat);
                float unitsPerMin = effCapacity * share * effMult * catMult * BaseCategoryUnitsPerMin(cat);
                int stock = prod.CategoryStocks[i];
                outputSummary = $"{unitsPerMin:0.00}/min · {stock} stock";
                if (string.IsNullOrEmpty(breakdown))
                    breakdown = DefaultBreakdown(cat);
            }

            lines[i] = new WarCategoryLineView
            {
                Category = cat,
                Name = CategoryName(cat),
                Points = pts,
                Share = share,
                OutputSummary = outputSummary,
                UnitBreakdown = breakdown,
                StockTotal = prod.CategoryStocks[i],
                UnitTypeCount = prod.CategoryUnitCounts[i],
            };
        }

        return new WarCategoryProductionView
        {
            Enabled = enabled,
            IntactFactories = prod.IntactFactories,
            DamagedFactories = prod.DamagedFactories,
            SyntheticCapacity = prod.SyntheticCapacity,
            TotalPoints = prod.TotalPoints(),
            IndustrialEfficiencyPct = prod.IndustrialEfficiencyPct,
            EconomyGrowthPerMin = prod.EconomyGrowthPerMin,
            ResourceBoostPct = prod.ResourceBoostPct,
            Categories = lines,
        };
    }

    private static float BaseCategoryUnitsPerMin(WarProductionCategory cat) => cat switch
    {
        WarProductionCategory.LightAir => 0.45f,
        WarProductionCategory.HeavyRotaryAir => 0.24f,
        WarProductionCategory.ArmorMech => 0.85f,
        WarProductionCategory.SamSupport => 0.75f,
        _ => 0f,
    };

    private static string DefaultBreakdown(WarProductionCategory cat) => cat switch
    {
        WarProductionCategory.LightAir => "Fighters, trainers, drones & light attack",
        WarProductionCategory.HeavyRotaryAir => "Bombers, EW, AWACS, tiltwing & helicopters",
        WarProductionCategory.ArmorMech => "MBTs, IFVs, APCs, SPG & assault armor",
        WarProductionCategory.SamSupport => "SAMs, AAA, SPAAG, radar & logistics trucks",
        _ => string.Empty,
    };

    private static int CountOwnedFactoryZones(WarModel model, byte side)
    {
        int n = 0;
        for (int i = 0; i < model.Zones.Count; i++)
            if (model.Zones[i].Owner == side && model.Zones[i].Kind == WarZoneKind.Factory)
                n++;
        return n;
    }

    private static bool ContainsAnyIgnoreCase(string text, string[] tokens)
    {
        if (string.IsNullOrEmpty(text)) return false;
        for (int i = 0; i < tokens.Length; i++)
            if (text.IndexOf(tokens[i], StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        return false;
    }

    private static bool HasStandaloneAaSuffix(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        return text.EndsWith(" AA", StringComparison.OrdinalIgnoreCase) ||
               text.EndsWith("_AA", StringComparison.OrdinalIgnoreCase) ||
               text.IndexOf(" AA ", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static readonly string[] HeavyRotaryAirTokens =
    {
        "medusa", "ew-25", "awacs", "darkreach", "sfb-81", "tarantula", "vl-49",
        "chicane", "sah-46", "ibis", "uh-90", "anvil", "fga-57", "chimera", "mc-260",
        "alkyon", "ab-4", "vagrant", "vt-7", "shearwater", "sv-78", "megaplane", "gigafly",
        "bomber", "helo", "rotary", "tiltwing", "gunship",
    };

    private static readonly string[] HeavyRotaryTagTokens =
    {
        "helo", "rotary", "tiltwing", "bomber", "awacs", "ew",
    };

    private static readonly string[] LightAirTokens =
    {
        "cricket", "ci-22", "compass", "t/a-30", "revoker", "fs-12", "vortex", "fs-20",
        "ifrit", "kr-67", "rosomakha", "kr-37", "brawler", "a-19", "groza", "ky-44",
        "skylark", "vs-4", "nightjar",
    };

    private static readonly string[] LightAirTagTokens =
    {
        "fighter", "trainer", "drone", "light", "interceptor",
    };

    private static readonly string[] SamSupportTokens =
    {
        "sam", "aaa", "spaag", "aerosentry", "sky sentry", "cram", "c-ram", "lads",
        "hlt-hel", "boltstrike", "ram45", "stratolance", "slmmr", "radar", "fire control",
        "munitions", "fuel", "flatbed", "tractor", "air defense", "logistics", "tanker",
        "ir_sam", "r_sam", "rdr",
    };

    private static readonly string[] SamSupportTagTokens =
    {
        "aaa", "ir_sam", "r_sam", "rdr", "truck", "sam", "radar", "logistics",
    };

    private static readonly string[] ArmorMechTokens =
    {
        "mbt", "spearhead", "type-12", "ifv", "apc", "linebreaker", "afv", "frcv",
        "serval", "mrap", "cev", "jackknife", "artillery", "mlrs", "mortar", "ballistic",
        "lcv", "ugv", "recon",
    };

    private static readonly string[] ArmorMechTagTokens =
    {
        "mbt", "afv", "ugv", "lcv", "art", "armor", "mech",
    };
}
