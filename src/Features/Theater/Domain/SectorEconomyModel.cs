using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain;

internal enum SectorModKind : byte
{
    Flat = 0,
    Pct = 1,
    More = 2,
}

internal readonly struct SectorMod
{
    public readonly string Stat;
    public readonly SectorModKind Kind;
    public readonly float Value;
    public readonly string SourceId;

    public SectorMod(string stat, SectorModKind kind, float value, string sourceId)
    {
        Stat = stat ?? string.Empty;
        Kind = kind;
        Value = value;
        SourceId = sourceId ?? string.Empty;
    }
}

internal struct SectorFactoryCount
{
    public int Intact;
    public int Damaged;
}

internal readonly struct SectorEconomyOutput
{
    public readonly int SectorId;
    public readonly WarSectorArchetype Archetype;
    public readonly string BonusTag;
    public readonly byte PlantMask;
    public readonly byte PlantStandingMask;
    public readonly short PlantRebuildSec;
    public readonly int Fuel;
    public readonly int Munitions;
    public readonly int Components;
    public readonly int Nuclear;
    public readonly int GdpMillions;
    public readonly int ManpowerPerMin;
    public readonly byte FactoryIntact;
    public readonly byte FactoryDamaged;
    public readonly float EconEfficiency01;
    public readonly bool UnderInterdiction;
    public readonly int CashPerMin;
    public readonly byte Owner;

    public SectorEconomyOutput(
        int sectorId,
        WarSectorArchetype archetype,
        string bonusTag,
        byte plantMask,
        byte plantStandingMask,
        short plantRebuildSec,
        int fuel,
        int munitions,
        int components,
        int nuclear,
        int gdpMillions,
        int manpowerPerMin,
        byte factoryIntact,
        byte factoryDamaged,
        float econEfficiency01,
        bool underInterdiction,
        int cashPerMin = 0,
        byte owner = 0)
    {
        SectorId = sectorId;
        Archetype = archetype;
        BonusTag = bonusTag ?? string.Empty;
        PlantMask = plantMask;
        PlantStandingMask = plantStandingMask;
        PlantRebuildSec = plantRebuildSec;
        Fuel = fuel;
        Munitions = munitions;
        Components = components;
        Nuclear = nuclear;
        GdpMillions = gdpMillions;
        ManpowerPerMin = manpowerPerMin;
        FactoryIntact = factoryIntact;
        FactoryDamaged = factoryDamaged;
        EconEfficiency01 = econEfficiency01;
        UnderInterdiction = underInterdiction;
        CashPerMin = cashPerMin;
        Owner = owner;
    }
}

/// <summary>
/// Ordered modifier stack: base values remain the sole stored truth; mods are added and removed
/// strictly by source id so capturing a sector or losing a plant restores the exact baseline.
/// Evaluation order: clamp((base + sum(Flat)) * (1 + sum(Pct)) * prod(More), min, max).
/// </summary>
internal sealed class SectorModifierStack
{
    private readonly List<SectorMod> mods = new List<SectorMod>(32);

    public int Count => mods.Count;

    public void Clear() => mods.Clear();

    public void Add(SectorMod mod)
    {
        if (string.IsNullOrEmpty(mod.Stat) || !float.IsFinite(mod.Value)) return;
        mods.Add(mod);
    }

    public int RemoveBySource(string sourceId)
    {
        if (string.IsNullOrEmpty(sourceId) || mods.Count == 0) return 0;
        int removed = 0;
        for (int i = mods.Count - 1; i >= 0; i--)
        {
            if (string.Equals(mods[i].SourceId, sourceId, StringComparison.Ordinal))
            {
                mods.RemoveAt(i);
                removed++;
            }
        }
        return removed;
    }

    public int RemoveByPrefix(string sourcePrefix)
    {
        if (string.IsNullOrEmpty(sourcePrefix) || mods.Count == 0) return 0;
        int removed = 0;
        for (int i = mods.Count - 1; i >= 0; i--)
        {
            if (mods[i].SourceId.StartsWith(sourcePrefix, StringComparison.Ordinal))
            {
                mods.RemoveAt(i);
                removed++;
            }
        }
        return removed;
    }

    public float Evaluate(string stat, float baseValue = 1f)
    {
        SectorEconomyModel.GetStatBounds(stat, out float min, out float max);
        return Evaluate(stat, baseValue, min, max);
    }

    public float Evaluate(string stat, float baseValue, float min, float max)
    {
        if (string.IsNullOrEmpty(stat) || mods.Count == 0)
            return Math.Clamp(baseValue, min, max);

        float flat = 0f;
        float pct = 0f;
        float more = 1f;
        for (int i = 0; i < mods.Count; i++)
        {
            SectorMod m = mods[i];
            if (!string.Equals(m.Stat, stat, StringComparison.OrdinalIgnoreCase)) continue;
            switch (m.Kind)
            {
                case SectorModKind.Flat:
                    flat += m.Value;
                    break;
                case SectorModKind.Pct:
                    pct += m.Value;
                    break;
                case SectorModKind.More:
                    more *= MathF.Max(0f, m.Value);
                    break;
            }
        }

        float result = (baseValue + flat) * (1f + pct) * more;
        return float.IsFinite(result) ? Math.Clamp(result, min, max) : Math.Clamp(baseValue, min, max);
    }
}

/// <summary>
/// Deterministic per-sector resource derivation, archetype bonuses, and modifier-stack assembly.
/// Pure C# with no Unity dependencies.
/// </summary>
internal static class SectorEconomyModel
{
    public const string StatFactoryOutput = "factory_output";
    public const string StatResourceYield = "resource_yield";
    public const string StatFuelYield = "fuel_yield";
    public const string StatMunitionsYield = "munitions_yield";
    public const string StatComponentsYield = "components_yield";
    public const string StatNuclearYield = "nuclear_yield";
    public const string StatIncome = "income";
    public const string StatManpowerReplenish = "replacements";
    public const string StatSupplyFlow = "supply_flow";
    public const string StatGarrisonDefense = "defense";
    public const string StatLightAir = "light_air";
    public const string StatHeavyAir = "heavy_air";
    public const string StatArmorOutput = "armor_output";
    public const string StatSamOutput = "sam_output";
    public const string StatNukeOutput = "nuke_output";
    public const string StatOpsCostFactor = "ops_cost_factor";

    public const float StrategicReserveImportFraction = 0.50f;
    public const float FullSupplyThreshold = 0.60f;
    public const float MinSupplyEfficiency = 0.50f;
    public const float CutOffGarrisonDefenseMore = 0.75f;
    public const float FortressDefensePctBonus = 0.35f;
    public const int FortressCaptureBountyBonusM = 12;

    public static string ArchetypeSourceId(int sectorId) => "sector:" + sectorId + ":archetype";
    public static string FortressSourceId(int sectorId) => "sector:" + sectorId + ":fortress";
    public static string PlantSourceId(int sectorId, WarResource kind) => "sector:" + sectorId + ":plant:" + (int)kind;
    public static string SupplySourceId(int sectorId) => "sector:" + sectorId + ":supply";
    public static string LinkInterdictSourceId(int linkId) => "link:" + linkId + ":interdict";

    public static void GetStatBounds(string stat, out float min, out float max)
    {
        if (string.Equals(stat, StatSupplyFlow, StringComparison.OrdinalIgnoreCase))
        {
            min = 0.10f;
            max = 1.25f;
            return;
        }
        if (string.Equals(stat, StatGarrisonDefense, StringComparison.OrdinalIgnoreCase))
        {
            min = 0.75f;
            max = 1.75f;
            return;
        }
        if (string.Equals(stat, StatOpsCostFactor, StringComparison.OrdinalIgnoreCase))
        {
            min = 0.85f;
            max = 1.00f;
            return;
        }
        if (string.Equals(stat, StatLightAir, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(stat, StatHeavyAir, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(stat, StatArmorOutput, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(stat, StatSamOutput, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(stat, StatNukeOutput, StringComparison.OrdinalIgnoreCase))
        {
            min = 0.50f;
            max = 1.75f;
            return;
        }
        min = 0.25f;
        max = 2.00f;
    }

    public static string ResourceYieldStat(WarResource kind) => kind switch
    {
        WarResource.Fuel => StatFuelYield,
        WarResource.Munitions => StatMunitionsYield,
        WarResource.Components => StatComponentsYield,
        _ => StatNuclearYield,
    };

    public static float ComputeSupplyEfficiency(float supply01)
    {
        float t = Math.Clamp(Zone.Clamp01(supply01) / FullSupplyThreshold, 0f, 1f);
        return MinSupplyEfficiency + (1f - MinSupplyEfficiency) * t;
    }

    public const int MinCaptureBountyM = 20;
    public const int MaxCaptureBountyM = 65;

    public static WarSectorArchetype ResolveStructuralArchetype(
        int towns, int airbases, int factories, int ports, int corridorDegree, bool enemyAdjacent, int opsSites = 0)
    {
        if (factories >= 2 || (factories >= 1 && ports >= 1))
            return WarSectorArchetype.IndustrialHub;
        if (airbases >= 1)
            return WarSectorArchetype.AirHub;
        if (corridorDegree >= 3 || (ports >= 1 && towns >= 1))
            return WarSectorArchetype.LogisticsNexus;
        if (enemyAdjacent && corridorDegree <= 2)
            return WarSectorArchetype.FortifiedGate;
        if (towns + airbases + factories + ports + opsSites > 0)
            return WarSectorArchetype.CivicCenter;
        return WarSectorArchetype.None;
    }

    public static int ComputeCaptureBountyM(in SectorEconomyOutput output, int airbaseCount, bool fortressAnchor = false)
    {
        int standingPlants = 0;
        byte mask = output.PlantStandingMask;
        for (int b = 0; b < WarResources.Count; b++)
            if ((mask & (1 << b)) != 0) standingPlants++;

        int raw = 20 + 15 * Math.Max(0, airbaseCount) + 10 * output.FactoryIntact +
                  12 * standingPlants + (fortressAnchor ? FortressCaptureBountyBonusM : 0) + output.GdpMillions / 25;
        return Math.Clamp(raw, MinCaptureBountyM, MaxCaptureBountyM);
    }

    /// <summary>Standing plant archetypes overlay structural archetypes and revert immediately when bombed.</summary>
    public static WarSectorArchetype ResolveArchetype(WarSectorArchetype structural, byte standingPlantMask)
    {
        if ((standingPlantMask & (1 << (int)WarResource.Nuclear)) != 0)
            return WarSectorArchetype.NuclearComplex;
        if ((standingPlantMask & (1 << (int)WarResource.Fuel)) != 0)
            return WarSectorArchetype.FuelBasin;
        if ((standingPlantMask & (1 << (int)WarResource.Munitions)) != 0)
            return WarSectorArchetype.MunitionsDepot;
        if ((standingPlantMask & (1 << (int)WarResource.Components)) != 0)
            return WarSectorArchetype.ComponentsPlant;
        return structural;
    }

    public static void ComputeBaseResources(
        int towns,
        int airbases,
        int factories,
        int ports,
        int opsSites,
        byte standingPlantMask,
        out int fuel,
        out int munitions,
        out int components,
        out int nuclear)
    {
        fuel = 2 * airbases + 2 * ports + ((standingPlantMask & (1 << (int)WarResource.Fuel)) != 0 ? WarResources.Yield(WarResource.Fuel) : 0);
        munitions = 2 * factories + towns + ((standingPlantMask & (1 << (int)WarResource.Munitions)) != 0 ? WarResources.Yield(WarResource.Munitions) : 0);
        components = 2 * factories + airbases + opsSites + ((standingPlantMask & (1 << (int)WarResource.Components)) != 0 ? WarResources.Yield(WarResource.Components) : 0);
        nuclear = opsSites + ((standingPlantMask & (1 << (int)WarResource.Nuclear)) != 0 ? WarResources.Yield(WarResource.Nuclear) : 0);
    }

    public static void PushArchetypeMods(SectorModifierStack stack, int sectorId, WarSectorArchetype archetype)
    {
        if (stack == null || sectorId <= 0) return;
        string source = ArchetypeSourceId(sectorId);
        stack.RemoveBySource(source);

        switch (archetype)
        {
            case WarSectorArchetype.NuclearComplex:
                stack.Add(new SectorMod(StatNuclearYield, SectorModKind.Pct, 0.25f, source));
                stack.Add(new SectorMod(StatIncome, SectorModKind.Pct, 0.10f, source));
                stack.Add(new SectorMod(StatNukeOutput, SectorModKind.Pct, 0.25f, source));
                break;
            case WarSectorArchetype.FuelBasin:
                stack.Add(new SectorMod(StatFuelYield, SectorModKind.Pct, 0.20f, source));
                stack.Add(new SectorMod(StatLightAir, SectorModKind.Pct, 0.10f, source));
                stack.Add(new SectorMod(StatHeavyAir, SectorModKind.Pct, 0.10f, source));
                break;
            case WarSectorArchetype.MunitionsDepot:
                stack.Add(new SectorMod(StatMunitionsYield, SectorModKind.Pct, 0.20f, source));
                stack.Add(new SectorMod(StatArmorOutput, SectorModKind.Pct, 0.10f, source));
                break;
            case WarSectorArchetype.ComponentsPlant:
                stack.Add(new SectorMod(StatComponentsYield, SectorModKind.Pct, 0.20f, source));
                stack.Add(new SectorMod(StatSamOutput, SectorModKind.Pct, 0.15f, source));
                break;
            case WarSectorArchetype.IndustrialHub:
                stack.Add(new SectorMod(StatFactoryOutput, SectorModKind.Pct, 0.20f, source));
                stack.Add(new SectorMod(StatIncome, SectorModKind.Pct, 0.10f, source));
                break;
            case WarSectorArchetype.AirHub:
                stack.Add(new SectorMod(StatLightAir, SectorModKind.Pct, 0.15f, source));
                stack.Add(new SectorMod(StatHeavyAir, SectorModKind.Pct, 0.15f, source));
                break;
            case WarSectorArchetype.LogisticsNexus:
                stack.Add(new SectorMod(StatSupplyFlow, SectorModKind.Pct, 0.20f, source));
                stack.Add(new SectorMod(StatOpsCostFactor, SectorModKind.Pct, -0.05f, source));
                break;
            case WarSectorArchetype.FortifiedGate:
                stack.Add(new SectorMod(StatGarrisonDefense, SectorModKind.Pct, 0.25f, source));
                break;
            case WarSectorArchetype.CivicCenter:
                stack.Add(new SectorMod(StatManpowerReplenish, SectorModKind.Pct, 0.25f, source));
                stack.Add(new SectorMod(StatIncome, SectorModKind.Pct, 0.10f, source));
                break;
        }
    }

    public static void PushFortressDefenseMod(SectorModifierStack stack, int sectorId, bool fortressIntact)
    {
        if (stack == null || sectorId <= 0) return;
        string source = FortressSourceId(sectorId);
        stack.RemoveBySource(source);
        if (fortressIntact)
            stack.Add(new SectorMod(StatGarrisonDefense, SectorModKind.Pct, FortressDefensePctBonus, source));
    }

    public static void PushSupplyPenalty(SectorModifierStack stack, int sectorId, float supply01)
    {
        if (stack == null || sectorId <= 0) return;
        string source = SupplySourceId(sectorId);
        stack.RemoveBySource(source);
        if (supply01 <= WarSupplyLogic.CutOffSupplyThreshold)
            stack.Add(new SectorMod(StatGarrisonDefense, SectorModKind.More, CutOffGarrisonDefenseMore, source));
    }

    public static float EvaluateSectorGarrisonDefense(WarSectorArchetype archetype, float supply01, bool fortressIntact = false)
    {
        float pct = (archetype == WarSectorArchetype.FortifiedGate ? 0.25f : 0f)
                  + (fortressIntact ? FortressDefensePctBonus : 0f);
        float more = supply01 <= WarSupplyLogic.CutOffSupplyThreshold ? CutOffGarrisonDefenseMore : 1f;
        return Math.Clamp((1f + pct) * more, 0.75f, 1.75f);
    }

    public static void InspectSectorPlants(
        IReadOnlyList<int> zoneIds,
        WarPlantView[] plants,
        float[] rebuildLeftS,
        out byte plantMask,
        out byte standingMask,
        out short maxRebuildSec)
    {
        plantMask = 0;
        standingMask = 0;
        float worstRebuild = 0f;

        if (zoneIds != null && plants != null)
        {
            int count = Math.Min(WarResources.Count, plants.Length);
            for (int p = 0; p < count; p++)
            {
                WarPlantView pv = plants[p];
                if (!pv.Known || pv.ZoneId <= 0) continue;
                bool inSector = false;
                for (int i = 0; i < zoneIds.Count; i++)
                {
                    if (zoneIds[i] == pv.ZoneId) { inSector = true; break; }
                }
                if (!inSector) continue;
                byte bit = (byte)(1 << p);
                plantMask |= bit;
                if (pv.Standing)
                {
                    standingMask |= bit;
                }
                else if (rebuildLeftS != null && p < rebuildLeftS.Length && rebuildLeftS[p] > worstRebuild)
                {
                    worstRebuild = rebuildLeftS[p];
                }
            }
        }

        maxRebuildSec = worstRebuild > 0f
            ? (short)Math.Clamp((int)MathF.Ceiling(worstRebuild), 0, short.MaxValue)
            : (short)0;
    }

    public static float DefaultBalancedCashFactor()
    {
        int totalPts = 0;
        int[] defaults = WarCategoryProduction.DefaultPoints;
        for (int i = 0; i < defaults.Length; i++) totalPts += defaults[i];
        float econShare = defaults[(int)WarProductionCategory.Economy] / (float)Math.Max(1, totalPts);
        return (0.65f + econShare * 1.6f) * WarEconomyModel.TreasuryShare(econShare);
    }

    public static SectorEconomyOutput EvaluateSector(
        WarModel model,
        int sectorId,
        byte owner,
        IReadOnlyList<int> zoneIds,
        int corridorDegree,
        bool isFrontline,
        float supply01,
        bool underInterdiction,
        SectorFactoryCount factories,
        WarPlantView[] plants = null,
        float[] rebuildLeftS = null,
        bool hasSceneFactories = false)
    {
        int towns = 0, airbases = 0, factoryZones = 0, ports = 0, opsSites = 0;
        if (model != null && zoneIds != null)
        {
            for (int i = 0; i < zoneIds.Count; i++)
            {
                if (!model.TryGetZone(zoneIds[i], out Zone z)) continue;
                if (owner != 0 && z.Owner != owner) continue;
                switch (z.Kind)
                {
                    case WarZoneKind.Airbase: airbases++; break;
                    case WarZoneKind.Factory: factoryZones++; break;
                    case WarZoneKind.Port: ports++; break;
                    case WarZoneKind.OpsSite: opsSites++; break;
                    default: towns++; break;
                }
            }
        }

        int totalTowns = 0, totalAirbases = 0, totalFactories = 0, totalPorts = 0, totalOpsSites = 0;
        if (model != null && zoneIds != null)
        {
            for (int i = 0; i < zoneIds.Count; i++)
            {
                if (!model.TryGetZone(zoneIds[i], out Zone z)) continue;
                switch (z.Kind)
                {
                    case WarZoneKind.Airbase: totalAirbases++; break;
                    case WarZoneKind.Factory: totalFactories++; break;
                    case WarZoneKind.Port: totalPorts++; break;
                    case WarZoneKind.OpsSite: totalOpsSites++; break;
                    default: totalTowns++; break;
                }
            }
        }

        InspectSectorPlants(zoneIds, plants ?? WarResources.Plants, rebuildLeftS,
            out byte plantMask, out byte standingMask, out short maxRebuildSec);

        WarSectorArchetype structural = ResolveStructuralArchetype(
            totalTowns, totalAirbases, totalFactories, totalPorts, corridorDegree, isFrontline, totalOpsSites);
        WarSectorArchetype archetype = ResolveArchetype(structural, standingMask);

        int intactFac = factories.Intact > 0 || factories.Damaged > 0 || hasSceneFactories
            ? factories.Intact
            : (owner == 0 ? totalFactories : factoryZones);
        int damagedFac = factories.Damaged;
        float supplyEff = owner == 0 ? 1f : ComputeSupplyEfficiency(supply01);
        float interdictPenalty = owner != 0 && underInterdiction ? 0.85f : 1f;
        float eff = Math.Clamp(supplyEff * interdictPenalty, 0.25f, 1.25f);

        // Always compute base/potential yields so neutral & hostile sectors display exact capture value.
        int yTowns = owner == 0 ? totalTowns : towns;
        int yAir = owner == 0 ? totalAirbases : airbases;
        int yFacZones = owner == 0 ? totalFactories : factoryZones;
        int yPorts = owner == 0 ? totalPorts : ports;
        int yOps = owner == 0 ? totalOpsSites : opsSites;

        ComputeBaseResources(yTowns, yAir, yFacZones, yPorts, yOps, standingMask,
            out int bFuel, out int bMun, out int bCmp, out int bNuc);
        int fuel = (int)MathF.Round(bFuel * supplyEff);
        int mun = (int)MathF.Round(bMun * supplyEff);
        int cmp = (int)MathF.Round(bCmp * supplyEff);
        int nuc = (int)MathF.Round(bNuc * supplyEff);
        int gdp = (int)MathF.Round((45f * yTowns + 55f * yPorts + 65f * yAir + 85f * intactFac + 25f * yOps) * supplyEff);
        int mp = (int)MathF.Round((22f * yTowns + 12f * yAir + 10f * yPorts) * supplyEff);
        bool populated = (totalTowns + totalAirbases + totalFactories + totalPorts + totalOpsSites) > 0;
        // Align sector CashPerMin directly to WarEconomyModel's Balanced Treasury income formula (0.389x vs old 0.60x).
        int rawCash = (int)MathF.Round((gdp * 0.08f + intactFac * 14f) * DefaultBalancedCashFactor());
        int cashPerMin = populated ? Math.Max(2, rawCash) : 0;

        return new SectorEconomyOutput(
            sectorId,
            archetype,
            WarSectorArchetypeInfo.DefaultBonusTag(archetype),
            plantMask,
            standingMask,
            maxRebuildSec,
            fuel,
            mun,
            cmp,
            nuc,
            gdp,
            mp,
            (byte)Math.Clamp(intactFac, 0, byte.MaxValue),
            (byte)Math.Clamp(damagedFac, 0, byte.MaxValue),
            eff,
            underInterdiction,
            cashPerMin,
            owner);
    }

    public static void RebuildSideModifiers(
        SectorModifierStack stack,
        IReadOnlyList<SectorEconomyOutput> ownedOutputs,
        WarModel model = null,
        byte side = 0)
    {
        if (stack == null) return;
        stack.Clear();

        if (ownedOutputs != null)
        {
            for (int i = 0; i < ownedOutputs.Count; i++)
            {
                SectorEconomyOutput s = ownedOutputs[i];
                PushArchetypeMods(stack, s.SectorId, s.Archetype);
                if (model != null && model.TryGetSector(s.SectorId, out Sector sec) &&
                    sec.AnchorKind == WarSectorAnchorKind.Fortress)
                    PushFortressDefenseMod(stack, s.SectorId, sec.FortressIntact);
                float baseSupplyEff = s.UnderInterdiction ? s.EconEfficiency01 / 0.85f : s.EconEfficiency01;
                PushSupplyPenalty(stack, s.SectorId, baseSupplyEff <= ComputeSupplyEfficiency(WarSupplyLogic.CutOffSupplyThreshold) + 0.001f ? 0f : 1f);
            }
        }

        // Fold surviving general trait side effects into the additive Pct layer (no doctrine/morale/focus/event effects).
        if (model != null && side != 0)
        {
            IReadOnlyList<Effect> effects = model.Effects;
            float now = model.GameTime;
            for (int i = 0; i < effects.Count; i++)
            {
                Effect e = effects[i];
                if (e == null || ZoneCaptureRules.IsExpired(e, now)) continue;
                if (e.TargetKind != WarEffectTargetKind.Side || e.TargetId != side) continue;
                if (!e.SourceId.StartsWith("cmd:gen:", StringComparison.Ordinal)) continue;
                if (e.Op == WarEffectOp.Add)
                    stack.Add(new SectorMod(e.Stat, SectorModKind.Pct, e.Factor, e.SourceId));
                else if (e.Op == WarEffectOp.Multiply)
                    stack.Add(new SectorMod(e.Stat, SectorModKind.Pct, e.Factor - 1f, e.SourceId));
            }
        }
    }
}
