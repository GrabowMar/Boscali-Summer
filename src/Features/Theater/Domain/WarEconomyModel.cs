using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain;

/// <summary>
/// One side's economy figures: funds, income, GDP, manpower, casualties, Fuel/Munitions/Components/Nuclear balances,
/// per-sector factory counts, ordered modifier stack, and sampled sparkline history.
/// </summary>
internal sealed class WarSideEconomyState
{
    public const int HistoryCapacity = 24;
    public const float SampleIntervalSeconds = 15f;

    public float Funds;
    public float IncomePerMin;
    public float UpkeepPerMin;
    public float NetCashflowPerMin;
    /// <summary>Host only, for the planner: gross income less the upkeep of what is fielded. Never charged.</summary>
    public float BudgetMarginPerMin;
    public float GdpMillions;
    public float GdpGrowthPctPerMin;
    public int ManpowerTotal;
    public int ManpowerFielded;
    public int ManpowerCasualties;
    public float ManpowerReplenishPerMin;
    public float NextHistorySampleAt;

    public bool HasSectorData;
    public readonly SectorModifierStack Modifiers = new SectorModifierStack();
    public readonly Dictionary<int, SectorFactoryCount> FactoryBySector = new Dictionary<int, SectorFactoryCount>(16);
    public readonly List<SectorEconomyOutput> SectorOutputs = new List<SectorEconomyOutput>(16);

    public readonly WarResourceBalanceView[] Resources = new WarResourceBalanceView[WarResources.Count];
    public readonly float[] GdpHistory = new float[HistoryCapacity];
    public readonly float[] FundsHistory = new float[HistoryCapacity];
    public readonly float[] IndustryHistory = new float[HistoryCapacity];
    public readonly float[] ManpowerHistory = new float[HistoryCapacity];

    public bool Initialized { get; private set; }

    public int ManpowerReserve => Math.Max(0, ManpowerTotal - ManpowerFielded - ManpowerCasualties);

    public void InitializeDefaults(byte side)
    {
        Initialized = true;
        float baseGdp = side == 2 ? 460f : 420f;
        float baseFunds = side == 2 ? 120f : 110f;
        int baseManpower = side == 2 ? 28000 : 24000;
        float baseIndustry = 100f;

        GdpMillions = baseGdp;
        GdpGrowthPctPerMin = 1.2f;
        Funds = baseFunds;
        IncomePerMin = 18f;
        UpkeepPerMin = 0f;
        NetCashflowPerMin = 18f;
        BudgetMarginPerMin = 24f;
        ManpowerTotal = baseManpower;
        ManpowerFielded = 3600;
        ManpowerCasualties = 0;
        ManpowerReplenishPerMin = 120f;
        NextHistorySampleAt = SampleIntervalSeconds;

        for (int i = 0; i < WarResources.Count; i++)
        {
            Resources[i] = new WarResourceBalanceView
            {
                Resource = (WarResource)i,
                BaseSupply = 6,
                SyntheticBonus = 1,
                TotalSupply = 7,
                Demand = 4,
                Efficiency = 1f,
            };
        }

        // Seed 24 sensible pre-war curve points so sparklines render cleanly at t=0.
        for (int i = 0; i < HistoryCapacity; i++)
        {
            float t = i / (float)(HistoryCapacity - 1);
            float wave = MathF.Sin(i * 0.45f + side) * 0.025f;
            GdpHistory[i] = baseGdp * (0.90f + 0.10f * t + wave);
            FundsHistory[i] = MathF.Max(10f, baseFunds * (0.75f + 0.25f * t + wave * 1.4f));
            IndustryHistory[i] = baseIndustry * (0.88f + 0.12f * t + wave * 0.8f);
            ManpowerHistory[i] = baseManpower - MathF.Round(3600f * (0.65f + 0.35f * t));
        }
    }

    public void PushHistorySample(float industryMetric)
    {
        ShiftAndAppend(GdpHistory, GdpMillions);
        ShiftAndAppend(FundsHistory, Funds);
        ShiftAndAppend(IndustryHistory, industryMetric);
        ShiftAndAppend(ManpowerHistory, ManpowerReserve);
    }

    private static void ShiftAndAppend(float[] buffer, float value)
    {
        for (int i = 0; i < buffer.Length - 1; i++)
            buffer[i] = buffer[i + 1];
        buffer[buffer.Length - 1] = float.IsFinite(value) ? value : 0f;
    }
}

/// <summary>
/// Economy step for one side: GDP, treasury income, manpower replacements, and Fuel/Munitions/Components/Nuclear
/// balance derived directly from owned Sectors, physical resource plants, and the ordered SectorModifierStack.
/// Zero doctrine, morale, focus, or world-event multipliers.
/// </summary>
internal static class WarEconomyModel
{
    public static void EnsureSideInitialized(WarModel model, byte side)
    {
        if (model == null || side == 0) return;
        WarSideState st = model.GetOrCreateSideState(side);
        if (!st.Economy.Initialized)
            st.Economy.InitializeDefaults(side);
    }

    public static void RecordCasualties(WarModel model, byte side, int casualties)
    {
        if (model == null || side == 0 || casualties <= 0) return;
        WarSideState st = model.GetOrCreateSideState(side);
        if (!st.Economy.Initialized) st.Economy.InitializeDefaults(side);
        st.Economy.ManpowerCasualties += casualties;
    }

    public static void ClearSideSectorFactories(WarModel model, byte side)
    {
        if (model == null || side == 0) return;
        model.GetOrCreateSideState(side).Economy.FactoryBySector.Clear();
    }

    public static void SetSideSectorFactories(WarModel model, byte side, int sectorId, int intact, int damaged)
    {
        if (model == null || side == 0 || sectorId <= 0) return;
        WarSideEconomyState econ = model.GetOrCreateSideState(side).Economy;
        econ.FactoryBySector[sectorId] = new SectorFactoryCount
        {
            Intact = Math.Max(0, intact),
            Damaged = Math.Max(0, damaged),
        };
    }

    /// <summary>Called by the sector layer to supply sector economy outputs owned by <paramref name="side"/>.
    /// Neutral and hostile sectors are ignored if passed so preview yields never feed friendly income.</summary>
    public static void SetSideSectorOutputs(WarModel model, byte side, IReadOnlyList<SectorEconomyOutput> ownedOutputs)
    {
        if (model == null || side == 0) return;
        WarSideEconomyState econ = model.GetOrCreateSideState(side).Economy;
        econ.SectorOutputs.Clear();
        if (ownedOutputs != null)
        {
            for (int i = 0; i < ownedOutputs.Count; i++)
            {
                SectorEconomyOutput s = ownedOutputs[i];
                if (s.Owner != 0 && s.Owner != side) continue;
                econ.SectorOutputs.Add(s);
            }
        }
        econ.HasSectorData = econ.SectorOutputs.Count > 0;
        SectorEconomyModel.RebuildSideModifiers(econ.Modifiers, econ.SectorOutputs, model, side);
    }

    /// <summary>The part of gross income that reaches the treasury, by the share of points on Economy.</summary>
    public static float TreasuryShare(float economyShare) => 0.35f + 0.65f * economyShare;

    public static void TickSide(WarModel model, byte side, float dtSeconds, bool advanceFundsLocally = true)
    {
        if (model == null || side == 0) return;
        float dt = float.IsFinite(dtSeconds) && dtSeconds > 0f ? dtSeconds : 0f;
        WarSideState st = model.GetOrCreateSideState(side);
        WarSideEconomyState econ = st.Economy;
        WarSideCategoryState prod = st.Production;
        if (!econ.Initialized) econ.InitializeDefaults(side);

        // Rebuild ordered modifier stack from owned sectors + surviving general traits.
        SectorEconomyModel.RebuildSideModifiers(econ.Modifiers, econ.HasSectorData ? econ.SectorOutputs : null, model, side);

        float incomeMult = econ.Modifiers.Evaluate(SectorEconomyModel.StatIncome, 1f);
        float resYieldGlobal = econ.Modifiers.Evaluate(SectorEconomyModel.StatResourceYield, 1f);
        float replacementsMult = econ.Modifiers.Evaluate(SectorEconomyModel.StatManpowerReplenish, 1f);

        int towns = 0, airbases = 0, ports = 0, factoryZones = 0, opsSites = 0;
        int sectorFuel = 0, sectorMun = 0, sectorCmp = 0, sectorNuc = 0;
        int sectorGdpSum = 0, sectorMpSum = 0;
        bool hasNonOpsZone = false;

        for (int i = 0; i < model.Zones.Count; i++)
        {
            Zone z = model.Zones[i];
            if (z.Owner != side) continue;
            if (z.Kind != WarZoneKind.OpsSite) hasNonOpsZone = true;
            switch (z.Kind)
            {
                case WarZoneKind.Airbase: airbases++; break;
                case WarZoneKind.Factory: factoryZones++; break;
                case WarZoneKind.Port: ports++; break;
                case WarZoneKind.OpsSite: opsSites++; break;
                default: towns++; break;
            }
        }

        if (econ.HasSectorData)
        {
            for (int i = 0; i < econ.SectorOutputs.Count; i++)
            {
                SectorEconomyOutput s = econ.SectorOutputs[i];
                if (s.Owner != 0 && s.Owner != side) continue;
                sectorFuel += s.Fuel;
                sectorMun += s.Munitions;
                sectorCmp += s.Components;
                sectorNuc += s.Nuclear;
                sectorGdpSum += s.GdpMillions;
                sectorMpSum += s.ManpowerPerMin;
            }
        }
        else
        {
            byte standingMask = 0;
            for (int r = 0; r < WarResources.Count; r++)
            {
                WarPlantView plant = WarResources.Plants[r];
                if (plant.Standing && model.TryGetZone(plant.ZoneId, out Zone z) && z.Owner == side)
                    standingMask |= (byte)(1 << r);
            }
            SectorEconomyModel.ComputeBaseResources(towns, airbases, factoryZones, ports, opsSites, standingMask,
                out sectorFuel, out sectorMun, out sectorCmp, out sectorNuc);
            sectorGdpSum = towns * 45 + ports * 55 + airbases * 65 + prod.IntactFactories * 85 + opsSites * 25;
            sectorMpSum = towns * 22 + airbases * 12 + ports * 10;
        }

        if (prod.IntactFactories == 0 && factoryZones > 0)
            prod.IntactFactories = factoryZones;

        int totalPts = Math.Max(1, prod.TotalPoints());
        float econShare = prod.Points[(int)WarProductionCategory.Economy] / (float)totalPts;
        float resShare = prod.Points[(int)WarProductionCategory.Resources] / (float)totalPts;
        float lightShare = prod.Points[(int)WarProductionCategory.LightAir] / (float)totalPts;
        float heavyShare = prod.Points[(int)WarProductionCategory.HeavyRotaryAir] / (float)totalPts;
        float armorShare = prod.Points[(int)WarProductionCategory.ArmorMech] / (float)totalPts;
        float samShare = prod.Points[(int)WarProductionCategory.SamSupport] / (float)totalPts;

        float effCapacity = MathF.Max(0f, prod.IntactFactories + prod.SyntheticCapacity);
        float targetGdp = 140f + sectorGdpSum + prod.SyntheticCapacity * 70f;
        float gdpGrowthPct = (0.4f + econShare * 6.5f) * incomeMult - (prod.DamagedFactories * 0.35f);
        econ.GdpGrowthPctPerMin = gdpGrowthPct;
        if (dt > 0f)
        {
            float drift = (targetGdp - econ.GdpMillions) * 0.04f * (dt / 60f);
            float growth = econ.GdpMillions * (gdpGrowthPct / 100f) * (dt / 60f);
            econ.GdpMillions = Math.Clamp(econ.GdpMillions + drift + growth, 60f, 9999f);
        }

        float synthBonusBase = prod.SyntheticCapacity * (0.9f + resShare * 1.5f);
        float activeArmamentScale = MathF.Max(1f, effCapacity * 2.4f);

        for (int r = 0; r < WarResources.Count; r++)
        {
            WarResource kind = (WarResource)r;
            float demandFloat = kind switch
            {
                WarResource.Fuel => activeArmamentScale * (0.7f + lightShare + heavyShare + armorShare * 0.8f + samShare * 0.5f),
                WarResource.Munitions => activeArmamentScale * (lightShare * 0.6f + heavyShare * 0.8f + armorShare * 1.4f + samShare * 1.2f + 0.2f),
                WarResource.Components => activeArmamentScale * (lightShare * 1.2f + heavyShare * 1.5f + armorShare * 0.6f + samShare * 1.7f + 0.15f),
                _ => activeArmamentScale * (heavyShare * 0.4f + armorShare * 0.6f + samShare * 0.2f + 0.1f),
            };
            int demand = Math.Max(1, (int)MathF.Round(demandFloat));

            // 50% strategic reserve import floor prevents soft-locks while making lost plants hurt.
            int imports = hasNonOpsZone
                ? (int)MathF.Ceiling(demand * SectorEconomyModel.StrategicReserveImportFraction)
                : 0;
            int sectorBase = kind switch
            {
                WarResource.Fuel => sectorFuel,
                WarResource.Munitions => sectorMun,
                WarResource.Components => sectorCmp,
                _ => sectorNuc,
            };
            int baseSupply = imports + sectorBase;
            float yieldMult = econ.Modifiers.Evaluate(SectorEconomyModel.ResourceYieldStat(kind), 1f) +
                              (resYieldGlobal - 1f) + (resShare * 2.0f);
            yieldMult = Math.Clamp(yieldMult, 0.25f, 3.00f);
            int synthBonus = Math.Max(0, (int)MathF.Round(baseSupply * (yieldMult - 1f) + synthBonusBase));
            int totalSupply = baseSupply + synthBonus;
            float efficiency = Math.Clamp((float)totalSupply / demand, 0.25f, 1.25f);

            econ.Resources[r] = new WarResourceBalanceView
            {
                Resource = kind,
                BaseSupply = baseSupply,
                SyntheticBonus = synthBonus,
                TotalSupply = totalSupply,
                Demand = demand,
                Efficiency = efficiency,
            };
        }

        WarCategoryProduction.RecomputeDerivedMetrics(model, side);

        // Cashflow ($K/min): GDP tax + Economy investment vs fielded Army Groups.
        int fieldedUnits = 0;
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (g.Side == side && g.AliveCount > 0)
                fieldedUnits += g.AliveCount;
        }

        float baseIncome = (econ.GdpMillions * 0.08f + effCapacity * 14f) * (0.65f + econShare * 1.6f) * incomeMult;
        float upkeep = fieldedUnits * 0.65f + effCapacity * 4.5f;
        econ.BudgetMarginPerMin = MathF.Max(0f, baseIncome) - MathF.Max(0f, upkeep);
        econ.IncomePerMin = MathF.Max(0f, baseIncome) * TreasuryShare(econShare);
        econ.UpkeepPerMin = 0f;
        econ.NetCashflowPerMin = econ.IncomePerMin;

        // Manpower ledger
        int regFielded = fieldedUnits * 18 + (towns + airbases + ports) * 140;
        econ.ManpowerFielded = regFielded;
        econ.ManpowerReplenishPerMin = (45f + sectorMpSum) * replacementsMult;
        if (dt > 0f)
        {
            econ.ManpowerTotal += (int)MathF.Round(econ.ManpowerReplenishPerMin * (dt / 60f));
            if (advanceFundsLocally)
            {
                econ.Funds = MathF.Max(0f, econ.Funds + econ.NetCashflowPerMin * (dt / 60f));
                prod.SyntheticCapacity += prod.EconomyGrowthPerMin * (dt / 60f);
            }
        }

        if (dt > 0f && model.GameTime >= econ.NextHistorySampleAt)
        {
            econ.NextHistorySampleAt = model.GameTime + WarSideEconomyState.SampleIntervalSeconds;
            float industryOutputScore = effCapacity * (prod.IndustrialEfficiencyPct / 100f) * 25f;
            econ.PushHistorySample(industryOutputScore);
        }
    }

    public static WarEconomyTelemetryView BuildView(WarModel model, byte side)
    {
        if (model == null || side == 0)
            return new WarEconomyTelemetryView
            {
                Resources = Array.Empty<WarResourceBalanceView>(),
                GdpHistory = Array.Empty<float>(),
                FundsHistory = Array.Empty<float>(),
                IndustryHistory = Array.Empty<float>(),
                ManpowerHistory = Array.Empty<float>(),
            };

        WarSideState st = model.GetOrCreateSideState(side);
        WarSideEconomyState econ = st.Economy;
        WarSideCategoryState prod = st.Production;
        if (!econ.Initialized)
        {
            econ.InitializeDefaults(side);
            TickSide(model, side, 0f, advanceFundsLocally: false);
        }

        var resources = new WarResourceBalanceView[WarResources.Count];
        Array.Copy(econ.Resources, resources, WarResources.Count);

        return new WarEconomyTelemetryView
        {
            Funds = econ.Funds,
            IncomePerMin = econ.IncomePerMin,
            UpkeepPerMin = econ.UpkeepPerMin,
            NetCashflowPerMin = econ.NetCashflowPerMin,
            GdpMillions = econ.GdpMillions,
            GdpGrowthPctPerMin = econ.GdpGrowthPctPerMin,
            IntactFactories = prod.IntactFactories,
            DamagedFactories = prod.DamagedFactories,
            TotalFactories = prod.IntactFactories + prod.DamagedFactories,
            SyntheticFactories = prod.SyntheticCapacity,
            IndustrialEfficiencyPct = prod.IndustrialEfficiencyPct,
            ManpowerTotal = econ.ManpowerTotal,
            ManpowerFielded = econ.ManpowerFielded,
            ManpowerReserve = econ.ManpowerReserve,
            ManpowerCasualties = econ.ManpowerCasualties,
            ManpowerReplenishPerMin = econ.ManpowerReplenishPerMin,
            Resources = resources,
            GdpHistory = CloneFloats(econ.GdpHistory),
            FundsHistory = CloneFloats(econ.FundsHistory),
            IndustryHistory = CloneFloats(econ.IndustryHistory),
            ManpowerHistory = CloneFloats(econ.ManpowerHistory),
        };
    }

    private static float[] CloneFloats(float[] src)
    {
        if (src == null || src.Length == 0) return Array.Empty<float>();
        var copy = new float[src.Length];
        Array.Copy(src, copy, src.Length);
        return copy;
    }
}
