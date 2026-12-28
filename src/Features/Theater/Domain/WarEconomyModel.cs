using System;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain;

/// <summary>
/// One side's economy figures: funds, income, GDP, manpower, casualties, oil and metal balances, starting values, and the
/// sampled history behind the graphs.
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

    public readonly WarResourceBalanceView[] Resources = new WarResourceBalanceView[4];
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

        for (int i = 0; i < 4; i++)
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
/// Economy step for one side: GDP, treasury income, manpower replacements and resource supply against demand, from towns,
/// factories, plants and production points held.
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

        float incomeMult = model.SideStat(side, "income");

        int towns = 0, airbases = 0, ports = 0, factories = 0, opsSites = 0;
        for (int i = 0; i < model.Zones.Count; i++)
        {
            Zone z = model.Zones[i];
            if (z.Owner != side) continue;
            switch (z.Kind)
            {
                case WarZoneKind.Airbase: airbases++; break;
                case WarZoneKind.Factory: factories++; break;
                case WarZoneKind.Port: ports++; break;
                case WarZoneKind.OpsSite: opsSites++; break;
                default: towns++; break;
            }
        }

        if (prod.IntactFactories == 0 && factories > 0)
            prod.IntactFactories = factories;

        int totalPts = Math.Max(1, prod.TotalPoints());
        float econShare = prod.Points[(int)WarProductionCategory.Economy] / (float)totalPts;
        float resShare = prod.Points[(int)WarProductionCategory.Resources] / (float)totalPts;
        float lightShare = prod.Points[(int)WarProductionCategory.LightAir] / (float)totalPts;
        float heavyShare = prod.Points[(int)WarProductionCategory.HeavyRotaryAir] / (float)totalPts;
        float armorShare = prod.Points[(int)WarProductionCategory.ArmorMech] / (float)totalPts;
        float samShare = prod.Points[(int)WarProductionCategory.SamSupport] / (float)totalPts;

        float effCapacity = MathF.Max(0f, prod.IntactFactories + prod.SyntheticCapacity);
        float targetGdp = 140f + towns * 45f + ports * 55f + airbases * 65f +
                          prod.IntactFactories * 85f + prod.SyntheticCapacity * 70f + opsSites * 25f;
        float gdpGrowthPct = (0.4f + econShare * 6.5f) * incomeMult -
                             (prod.DamagedFactories * 0.35f);
        econ.GdpGrowthPctPerMin = gdpGrowthPct;
        if (dt > 0f)
        {
            float drift = (targetGdp - econ.GdpMillions) * 0.04f * (dt / 60f);
            float growth = econ.GdpMillions * (gdpGrowthPct / 100f) * (dt / 60f);
            econ.GdpMillions = Math.Clamp(econ.GdpMillions + drift + growth, 60f, 9999f);
        }

        // Front text is finalized later in this tick. Building a view here would
        // cache partial state on the host for the rest of the same revision.
        float yieldMult = 1f + (resShare * 2.0f) + (model.SideStat(side, "resource_yield") - 1f);
        float synthBonusBase = prod.SyntheticCapacity * (0.9f + resShare * 1.5f);
        float activeArmamentScale = MathF.Max(1f, effCapacity * 2.4f);

        for (int r = 0; r < 4; r++)
        {
            WarResource kind = (WarResource)r;
            float demandFloat = kind switch
            {
                WarResource.Oil => activeArmamentScale * (0.7f + lightShare + heavyShare + armorShare * 0.8f + samShare * 0.5f),
                WarResource.Metals => activeArmamentScale * (lightShare * 1.2f + heavyShare * 1.5f + armorShare * 1.5f + samShare * 0.8f + 0.2f),
                WarResource.RareEarths => activeArmamentScale * (heavyShare * 0.9f + samShare * 1.7f + 0.15f),
                _ => activeArmamentScale * (armorShare * 0.6f + heavyShare * 0.4f + samShare * 0.2f + 0.1f),
            };
            int demand = Math.Max(1, (int)MathF.Round(demandFloat));
            // Imports cover three quarters of demand, so a lost plant slows production but never stops it.
            int imports = towns + airbases + factories + ports > 0 ? (demand * 3 + 3) / 4 : 0;
            WarPlantView plant = WarResources.Plants[r];
            int baseSupply = imports;
            if (side != 0 && plant.Standing && model.TryGetZone(plant.ZoneId, out Zone zone) && zone.Owner == side)
                baseSupply += WarResources.Yield(kind);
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

        // Cashflow ($K/min): GDP tax + Economy investment vs fielded units & industrial upkeep.
        int fieldedUnits = 0;
        if (model.Groups.Count > 0)
        {
            for (int i = 0; i < model.Groups.Count; i++)
            {
                BattleGroup g = model.Groups[i];
                if (g.Side == side && g.AliveCount > 0)
                    fieldedUnits += g.AliveCount;
            }
        }
        else
        {
            // PHASE-2C-REMOVE fallback while legacy WarSpineTests populate Regiments
            for (int i = 0; i < model.Regiments.Count; i++)
                if (model.Regiments[i].Side == side)
                    fieldedUnits += Math.Max(1, model.Regiments[i].UnitIds.Length);
        }
        for (int i = 0; i < model.AirPackages.Count; i++)
        {
            WarAirPackage pkg = model.AirPackages[i];
            if (pkg.Side == side && pkg.AliveCount > 0)
                fieldedUnits += pkg.AliveCount * 2;
        }

        int activeOffs = 0;
        for (int i = 0; i < model.Offensives.Count; i++)
            if (model.Offensives[i].Side == side &&
                (model.Offensives[i].Phase == WarOffensivePhase.BuildUp || model.Offensives[i].Phase == WarOffensivePhase.Attack))
                activeOffs++;

        float baseIncome = (econ.GdpMillions * 0.08f + effCapacity * 14f) * (0.65f + econShare * 1.6f) * incomeMult;
        float upkeep = fieldedUnits * 0.65f + effCapacity * 4.5f + activeOffs * 12f;
        // Publish what the treasury is really paid. Upkeep is never charged, so none is shown.
        econ.BudgetMarginPerMin = MathF.Max(0f, baseIncome) - MathF.Max(0f, upkeep);
        econ.IncomePerMin = MathF.Max(0f, baseIncome) * TreasuryShare(econShare);
        econ.UpkeepPerMin = 0f;
        econ.NetCashflowPerMin = econ.IncomePerMin;

        // Manpower ledger
        int regFielded = fieldedUnits * 18 + (towns + airbases + ports) * 140;
        econ.ManpowerFielded = regFielded;
        econ.ManpowerReplenishPerMin = (45f + towns * 22f + airbases * 12f) * model.SideStat(side, "replacements");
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

        var resources = new WarResourceBalanceView[4];
        Array.Copy(econ.Resources, resources, 4);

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
