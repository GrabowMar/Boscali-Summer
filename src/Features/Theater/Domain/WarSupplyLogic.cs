using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain;

/// <summary>
/// Spreads supply along friendly sector corridors and roads, wears down cut-off towns, and earns, spends and
/// refunds each side's OPS point pool. Keeps GetOpsCostFactor neutral (1.0f base, 0.85..1.00 LogisticsNexus cap).
/// </summary>
internal static class WarSupplyLogic
{
    public const float CutOffSupplyThreshold = 0.05f;
    public const float StallSupplyThreshold = 0.30f;
    public const float CutOffStrengthDrainPerSec = 0.025f;
    public const float MinCutOffStrength = 0.05f;
    public const float IntraSectorDecay = 0.95f;
    public const float StartingPoolBalance = 100f;
    public const float OffensiveLaunchCost = 40f;
    public const float ReplacementCost = 15f;
    public const float ReplacementReadinessBoost = 0.25f;

    [ThreadStatic] private static List<byte> tSides;
    [ThreadStatic] private static Dictionary<int, float> tZoneSupply;
    [ThreadStatic] private static Dictionary<byte, float> tRawIncomeBySide;
    [ThreadStatic] private static Dictionary<long, WarModel.WarStatAccum> tSupplyIndex;
    [ThreadStatic] private static Dictionary<long, WarModel.WarStatAccum> tPoolIncomeIndex;
    [ThreadStatic] private static List<int> tSources;
    [ThreadStatic] private static Queue<int> tQueue;
    [ThreadStatic] private static HashSet<int> tSeedSet;

    /// <summary>Returns 1.0f base, reduced up to 15% by owned LogisticsNexus sectors (no doctrine/morale).</summary>
    public static float GetOpsCostFactor(WarModel model, byte side)
    {
        if (model == null || side == 0) return 1f;
        return model.GetOrCreateSideState(side).Economy.Modifiers.Evaluate(SectorEconomyModel.StatOpsCostFactor, 1f, 0.85f, 1.00f);
    }

    public static void TickSupplyAndPools(WarModel model, float dtSeconds)
    {
        if (model == null || !model.HasGraph) return;
        float dt = float.IsFinite(dtSeconds) && dtSeconds > 0f ? dtSeconds : 0f;

        List<byte> sides = tSides ??= new List<byte>(4);
        model.CollectOwnersInto(sides);

        Dictionary<long, WarModel.WarStatAccum> supplyIndex =
            tSupplyIndex ??= new Dictionary<long, WarModel.WarStatAccum>(32);
        model.IndexEffectStat("supply", supplyIndex);

        bool anyDirty = false;
        Dictionary<int, float> zoneSupply = tZoneSupply ??= new Dictionary<int, float>(32);
        zoneSupply.Clear();
        for (int i = 0; i < model.Zones.Count; i++)
            zoneSupply[model.Zones[i].Id] = 0f;

        for (int s = 0; s < sides.Count; s++)
            PropagateSideSupply(model, sides[s], supplyIndex, zoneSupply);

        Dictionary<byte, float> rawIncomeBySide = tRawIncomeBySide ??= new Dictionary<byte, float>(4);
        rawIncomeBySide.Clear();

        for (int i = 0; i < model.Zones.Count; i++)
        {
            Zone z = model.Zones[i];
            float nextSupply = z.Owner == 0 ? 0.5f : Zone.Clamp01(zoneSupply[z.Id]);
            float nextStrength = z.Strength;
            if (z.Owner != 0 && nextSupply <= CutOffSupplyThreshold && dt > 0f && z.Strength > MinCutOffStrength)
                nextStrength = MathF.Max(MinCutOffStrength, z.Strength - CutOffStrengthDrainPerSec * dt);

            if (MathF.Abs(z.Supply - nextSupply) > WarRules.StrengthChangeEpsilon ||
                MathF.Abs(z.Strength - nextStrength) > WarRules.StrengthChangeEpsilon)
            {
                z.Supply = nextSupply;
                z.Strength = nextStrength;
                anyDirty = true;
            }

            if (z.Owner != 0)
            {
                float zoneIncome = ZoneBaseIncome(z.Kind) * (z.Supply > CutOffSupplyThreshold ? 1f : 0.25f);
                rawIncomeBySide[z.Owner] = (rawIncomeBySide.TryGetValue(z.Owner, out float acc) ? acc : 0f) + zoneIncome;
            }
        }

        if (anyDirty)
            model.MarkCountersDirty();

        Dictionary<long, WarModel.WarStatAccum> incomeIndex =
            tPoolIncomeIndex ??= new Dictionary<long, WarModel.WarStatAccum>(8);
        model.IndexEffectStat("pool_income", incomeIndex);

        for (int s = 0; s < sides.Count; s++)
        {
            byte side = sides[s];
            float raw = rawIncomeBySide.TryGetValue(side, out float r) ? r : 0f;
            float mult = WarModel.EvalIndexed(incomeIndex, WarEffectTargetKind.Side, side, 1f, out bool frozen);
            float incomePerMin = frozen ? 0f : MathF.Max(0f, raw * Math.Clamp(mult, 0f, 5f));
            UpdateSidePool(model, side, incomePerMin, dt);
        }
    }

    /// <summary>
    /// Lifts supply propagation onto Sector-to-Sector corridors backed by real road links.
    /// Seeds owned Sectors containing intact factories (fallback: strongest owned Airbase Sector).
    /// </summary>
    public static void PropagateSectorSupply(
        WarModel model,
        byte side,
        IReadOnlyList<int> sectorIds,
        IReadOnlyList<int[]> sectorZoneIds,
        IReadOnlyList<byte> sectorOwners,
        IReadOnlyList<WarSectorLinkView> sectorLinks,
        Dictionary<int, float> sectorSupplyOut)
    {
        if (model == null || side == 0 || sectorIds == null || sectorZoneIds == null || sectorOwners == null || sectorSupplyOut == null)
            return;

        sectorSupplyOut.Clear();
        Dictionary<long, WarModel.WarStatAccum> supplyIndex =
            tSupplyIndex ??= new Dictionary<long, WarModel.WarStatAccum>(32);
        model.IndexEffectStat("supply", supplyIndex);

        WarSideEconomyState econ = model.GetOrCreateSideState(side).Economy;
        float flowBonus = econ.Modifiers.Evaluate(SectorEconomyModel.StatSupplyFlow, 1f, 0.10f, 1.25f);

        HashSet<int> ownedSet = tSeedSet ??= new HashSet<int>(16);
        ownedSet.Clear();
        Queue<int> queue = tQueue ??= new Queue<int>(16);
        queue.Clear();

        int fallbackAirbaseSector = 0;
        float bestAirbaseStrength = -1f;
        int count = Math.Min(sectorIds.Count, Math.Min(sectorZoneIds.Count, sectorOwners.Count));
        for (int i = 0; i < count; i++)
        {
            int sid = sectorIds[i];
            sectorSupplyOut[sid] = 0f;
            if (sectorOwners[i] != side) continue;
            ownedSet.Add(sid);

            bool hasFactory = false;
            if (econ.FactoryBySector.TryGetValue(sid, out SectorFactoryCount fc) && fc.Intact > 0)
                hasFactory = true;

            int[] zids = sectorZoneIds[i];
            for (int k = 0; zids != null && k < zids.Length; k++)
            {
                if (!model.TryGetZone(zids[k], out Zone z) || z.Owner != side) continue;
                if (z.Kind == WarZoneKind.Factory && !econ.FactoryBySector.TryGetValue(sid, out _))
                    hasFactory = true;
                else if (z.Kind == WarZoneKind.Airbase && z.Strength > bestAirbaseStrength)
                {
                    bestAirbaseStrength = z.Strength;
                    fallbackAirbaseSector = sid;
                }
            }

            if (hasFactory)
            {
                float initial = SectorSeedValue(supplyIndex, sid, 1f);
                if (initial > 0f)
                {
                    sectorSupplyOut[sid] = initial;
                    queue.Enqueue(sid);
                }
            }
        }

        SpreadSectorSupply(model, ownedSet, sectorLinks, supplyIndex, flowBonus, queue, sectorSupplyOut);

        if (fallbackAirbaseSector != 0 && sectorSupplyOut.TryGetValue(fallbackAirbaseSector, out float airSup) && airSup <= 0f)
        {
            float initial = SectorSeedValue(supplyIndex, fallbackAirbaseSector, 1f);
            if (initial > 0f)
            {
                sectorSupplyOut[fallbackAirbaseSector] = initial;
                queue.Enqueue(fallbackAirbaseSector);
                SpreadSectorSupply(model, ownedSet, sectorLinks, supplyIndex, flowBonus, queue, sectorSupplyOut);
            }
        }
    }

    private static float SectorSeedValue(Dictionary<long, WarModel.WarStatAccum> supplyIndex, int sectorId, float baseVal)
    {
        float mult = WarModel.EvalIndexed(supplyIndex, WarEffectTargetKind.Sector, sectorId, baseVal, out bool frozen);
        return frozen ? 0f : Zone.Clamp01(mult);
    }

    private static void SpreadSectorSupply(
        WarModel model,
        HashSet<int> ownedSet,
        IReadOnlyList<WarSectorLinkView> sectorLinks,
        Dictionary<long, WarModel.WarStatAccum> supplyIndex,
        float flowBonus,
        Queue<int> queue,
        Dictionary<int, float> sectorSupplyOut)
    {
        if (sectorLinks == null) return;
        while (queue.Count > 0)
        {
            int curSid = queue.Dequeue();
            float curSup = sectorSupplyOut[curSid];
            if (curSup <= 0.01f) continue;

            for (int i = 0; i < sectorLinks.Count; i++)
            {
                WarSectorLinkView sl = sectorLinks[i];
                int nextSid = sl.SectorA == curSid ? sl.SectorB : sl.SectorB == curSid ? sl.SectorA : 0;
                if (nextSid == 0 || !ownedSet.Contains(nextSid)) continue;

                float edgeFlow = EffectiveSectorLinkFlow(model, supplyIndex, sl);
                if (edgeFlow <= 0.01f) continue;

                float distDecay = Math.Clamp(1f - sl.LengthM / 120000f, 0.72f, 0.96f);
                float nextMult = WarModel.EvalIndexed(supplyIndex, WarEffectTargetKind.Sector, nextSid, 1f, out bool nextFrozen);
                if (nextFrozen) continue;

                float cand = Zone.Clamp01(curSup * edgeFlow * distDecay * flowBonus * nextMult);
                if (cand > sectorSupplyOut[nextSid] + 1e-4f)
                {
                    sectorSupplyOut[nextSid] = cand;
                    queue.Enqueue(nextSid);
                }
            }
        }
    }

    private static float EffectiveSectorLinkFlow(
        WarModel model,
        Dictionary<long, WarModel.WarStatAccum> supplyIndex,
        WarSectorLinkView sl)
    {
        if (sl.ZoneLinkIds == null || sl.ZoneLinkIds.Length == 0)
            return Zone.Clamp01(sl.SupplyFlow01);

        float bestLand = -1f;
        float bestAny = 0f;
        for (int i = 0; i < sl.ZoneLinkIds.Length; i++)
        {
            if (!model.TryGetLink(sl.ZoneLinkIds[i], out Link link)) continue;
            float flow = EffectiveLinkFlow(supplyIndex, link);
            if (flow > bestAny) bestAny = flow;
            if (!link.IsSeaOrAirFallback && flow > bestLand) bestLand = flow;
        }
        return bestLand >= 0f ? bestLand : Zone.Clamp01(bestAny);
    }

    /// <summary>What reaches the troops in front of a town over the best of the side's roads to it; 1 when none leads there.</summary>
    public static float GetAttackSupply(WarModel model, byte side, int targetZoneId)
    {
        if (!model.TryGetZone(targetZoneId, out Zone target)) return 1f;
        float best = -1f;
        for (int i = 0; i < target.LinkIds.Length; i++)
        {
            if (!model.TryGetLink(target.LinkIds[i], out Link road) ||
                !model.TryGetZone(road.ZoneA == targetZoneId ? road.ZoneB : road.ZoneA, out Zone from) || from.Owner != side) continue;
            best = MathF.Max(best, MathF.Min(from.Supply, EffectiveLinkFlow(model, road)));
        }
        return best < 0f ? 1f : best;
    }

    public static bool CanAfford(WarModel model, byte side, float cost)
    {
        if (model == null || side == 0 || !float.IsFinite(cost) || cost < 0f) return false;
        return model.TryGetPool(side, out Pool pool) && float.IsFinite(pool.Balance) && pool.Balance >= cost;
    }

    public static bool TrySpendPool(WarModel model, byte side, float cost)
    {
        if (model == null || side == 0 || !float.IsFinite(cost) || cost <= 0f) return false;
        if (!model.TryGetPool(side, out Pool pool) || !float.IsFinite(pool.Balance) || pool.Balance < cost ||
            !float.IsFinite(pool.SpentTotal + cost)) return false;
        pool.Balance -= cost;
        pool.SpentTotal += cost;
        model.SetPool(side, pool);
        return true;
    }

    /// <summary>Gives back what was spent on an attack that never happened.</summary>
    public static void RefundPool(WarModel model, byte side, float cost)
    {
        if (!model.TryGetPool(side, out Pool pool)) return;
        float refund = MathF.Min(pool.SpentTotal, cost);
        pool.Balance += refund;
        pool.SpentTotal -= refund;
        model.SetPool(side, pool);
    }

    public static bool TrySpendOpsPool(WarModel model, byte side, float baseCost)
    {
        if (model == null || side == 0 || !float.IsFinite(baseCost) || baseCost <= 0f) return false;
        float scaled = MathF.Max(1f, baseCost * GetOpsCostFactor(model, side));
        return TrySpendPool(model, side, scaled);
    }

    private static float ZoneBaseIncome(WarZoneKind kind) => kind switch
    {
        WarZoneKind.Factory => 15f,
        WarZoneKind.Airbase => 11f,
        WarZoneKind.Port => 9f,
        WarZoneKind.OpsSite => 8f,
        _ => 4f,
    };

    public static float ComputeIncomePerMin(WarModel model, byte side)
    {
        if (model == null || side == 0) return 0f;
        float raw = 0f;
        for (int i = 0; i < model.Zones.Count; i++)
        {
            Zone z = model.Zones[i];
            if (z.Owner != side) continue;
            float supplyScale = z.Supply > CutOffSupplyThreshold ? 1f : 0.25f;
            raw += ZoneBaseIncome(z.Kind) * supplyScale;
        }

        float mult = model.EvaluateStat(WarEffectTargetKind.Side, side, "pool_income", 1f, out bool frozen);
        return frozen ? 0f : MathF.Max(0f, raw * Math.Clamp(mult, 0f, 5f));
    }

    private static void PropagateSideSupply(
        WarModel model,
        byte side,
        Dictionary<long, WarModel.WarStatAccum> supplyIndex,
        Dictionary<int, float> supplyOut)
    {
        List<int> sources = tSources ??= new List<int>(8);
        sources.Clear();
        int fallbackAirbase = 0;
        float bestAirbaseStrength = -1f;

        for (int i = 0; i < model.Zones.Count; i++)
        {
            Zone z = model.Zones[i];
            if (z.Owner != side) continue;
            if (z.Kind == WarZoneKind.Factory)
                sources.Add(z.Id);
            else if (z.Kind == WarZoneKind.Airbase && z.Strength > bestAirbaseStrength)
            {
                bestAirbaseStrength = z.Strength;
                fallbackAirbase = z.Id;
            }
        }

        if (sources.Count == 0 && fallbackAirbase == 0) return;

        float sideMult = WarModel.EvalIndexed(supplyIndex, WarEffectTargetKind.Side, side, 1f, out bool sideFrozen);
        if (sideFrozen) return;

        float flowBonus = model.GetOrCreateSideState(side).Economy.Modifiers.Evaluate(SectorEconomyModel.StatSupplyFlow, 1f, 0.10f, 1.25f);
        Queue<int> queue = tQueue ??= new Queue<int>(16);
        queue.Clear();
        for (int i = 0; i < sources.Count; i++)
            SeedSupply(supplyIndex, sources[i], sideMult, queue, supplyOut);
        SpreadSupply(model, side, supplyIndex, flowBonus, queue, supplyOut);

        if (fallbackAirbase == 0 || supplyOut[fallbackAirbase] > 0f) return;
        SeedSupply(supplyIndex, fallbackAirbase, sideMult, queue, supplyOut);
        SpreadSupply(model, side, supplyIndex, flowBonus, queue, supplyOut);
    }

    private static void SeedSupply(
        Dictionary<long, WarModel.WarStatAccum> supplyIndex,
        int zoneId,
        float sideMult,
        Queue<int> queue,
        Dictionary<int, float> supplyOut)
    {
        float zoneMult = WarModel.EvalIndexed(supplyIndex, WarEffectTargetKind.Zone, zoneId, 1f, out bool frozen);
        float initial = frozen ? 0f : Zone.Clamp01(sideMult * zoneMult);
        if (initial <= supplyOut[zoneId]) return;
        supplyOut[zoneId] = initial;
        queue.Enqueue(zoneId);
    }

    private static void SpreadSupply(
        WarModel model,
        byte side,
        Dictionary<long, WarModel.WarStatAccum> supplyIndex,
        float flowBonus,
        Queue<int> queue,
        Dictionary<int, float> supplyOut)
    {
        while (queue.Count > 0)
        {
            int curId = queue.Dequeue();
            float curSup = supplyOut[curId];
            if (curSup <= 0.01f || !model.TryGetZone(curId, out Zone cur)) continue;

            int[] linkIds = cur.LinkIds;
            for (int i = 0; i < linkIds.Length; i++)
            {
                if (!model.TryGetLink(linkIds[i], out Link link)) continue;
                int nextId = link.ZoneA == curId ? link.ZoneB : link.ZoneA;
                if (!model.TryGetZone(nextId, out Zone next) || next.Owner != side) continue;

                float edgeFlow = EffectiveLinkFlow(supplyIndex, link);
                if (edgeFlow <= 0.01f) continue;

                float distDecay = Math.Clamp(1f - link.LengthM / 120000f, 0.72f, 0.96f);
                float zoneMult = WarModel.EvalIndexed(supplyIndex, WarEffectTargetKind.Zone, nextId, 1f, out bool nzFrozen);
                if (nzFrozen) continue;

                float cand = Zone.Clamp01(curSup * edgeFlow * distDecay * flowBonus * zoneMult);
                if (cand > supplyOut[nextId] + 1e-4f)
                {
                    supplyOut[nextId] = cand;
                    queue.Enqueue(nextId);
                }
            }
        }
    }

    private static float EffectiveLinkFlow(WarModel model, Link link)
    {
        float val = model.EvaluateStat(WarEffectTargetKind.Link, link.Id, "supply", link.SupplyFlow, out bool frozen);
        return frozen ? 0f : Zone.Clamp01(val);
    }

    private static float EffectiveLinkFlow(
        Dictionary<long, WarModel.WarStatAccum> supplyIndex,
        Link link)
    {
        float val = WarModel.EvalIndexed(supplyIndex, WarEffectTargetKind.Link, link.Id, link.SupplyFlow, out bool frozen);
        return frozen ? 0f : Zone.Clamp01(val);
    }

    private static void UpdateSidePool(WarModel model, byte side, float incomePerMin, float dt)
    {
        if (!model.TryGetPool(side, out Pool pool))
            pool = new Pool(StartingPoolBalance, incomePerMin, 0f);
        else
            pool.IncomePerMin = incomePerMin;

        if (dt > 0f)
            pool.Balance += incomePerMin * (dt / 60f);

        model.SetPool(side, pool);
    }
}
