using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain;

/// <summary>
/// Spreads supply from factories or the main airbase along friendly roads, wears down cut-off towns, and earns, spends and
/// refunds each side's OPS point pool.
/// </summary>
internal static class WarSupplyLogic
{
    public const float CutOffSupplyThreshold = 0.05f;
    public const float StallSupplyThreshold = 0.30f;
    public const float CutOffStrengthDrainPerSec = 0.025f;
    public const float MinCutOffStrength = 0.05f;
    public const float StartingPoolBalance = 100f;
    public const float OffensiveLaunchCost = 40f;
    public const float ReplacementCost = 15f;
    public const float ReplacementReadinessBoost = 0.25f;

    [ThreadStatic] private static List<byte> tSides;
    [ThreadStatic] private static Dictionary<int, float> tZoneSupply;
    [ThreadStatic] private static List<int> tSources;
    [ThreadStatic] private static Queue<int> tQueue;

    public static void TickSupplyAndPools(WarModel model, float dtSeconds)
    {
        if (model == null || !model.HasGraph) return;
        float dt = float.IsFinite(dtSeconds) && dtSeconds > 0f ? dtSeconds : 0f;

        List<byte> sides = tSides ??= new List<byte>(4);
        CollectOwnedSides(model, sides);

        bool anyDirty = false;
        bool strengthChanged = false;
        Dictionary<int, float> zoneSupply = tZoneSupply ??= new Dictionary<int, float>(32);
        zoneSupply.Clear();
        for (int i = 0; i < model.Zones.Count; i++)
            zoneSupply[model.Zones[i].Id] = 0f;

        for (int s = 0; s < sides.Count; s++)
            PropagateSideSupply(model, sides[s], zoneSupply);

        for (int i = 0; i < model.Zones.Count; i++)
        {
            Zone z = model.Zones[i];
            float nextSupply = z.Owner == 0 ? 0.5f : Zone.Clamp01(zoneSupply[z.Id]);
            float nextStrength = z.Strength;
            if (z.Owner != 0 && nextSupply <= CutOffSupplyThreshold && dt > 0f && z.Strength > MinCutOffStrength)
                nextStrength = MathF.Max(MinCutOffStrength, z.Strength - CutOffStrengthDrainPerSec * dt);

            bool supplyDelta = MathF.Abs(z.Supply - nextSupply) > WarRules.StrengthChangeEpsilon;
            bool strDelta = MathF.Abs(z.Strength - nextStrength) > WarRules.StrengthChangeEpsilon;
            if (supplyDelta || strDelta)
            {
                z.Supply = nextSupply;
                z.Strength = nextStrength;
                anyDirty = true;
                if (strDelta) strengthChanged = true;
            }
        }

        if (strengthChanged)
            model.MarkZoneMetricsChanged();
        else if (anyDirty)
            model.MarkCountersDirty();

        for (int s = 0; s < sides.Count; s++)
            UpdateSidePool(model, sides[s], dt);
    }

    public static float GetOffensiveSupplyFactor(WarModel model, Offensive off, Front front)
    {
        if (model == null || off == null) return 1f;
        float hqSupply = 1f;
        if (front != null && model.TryGetZone(front.HqZoneId, out Zone hq))
            hqSupply = hq.Supply;

        float minAttackLinkFlow = 1f;
        bool foundAttackLink = false;
        int targetId = WarGeneralAi.GetCurrentTargetZoneId(model, off);
        if (front != null && targetId != 0)
        {
            for (int i = 0; i < front.LinkIds.Length; i++)
            {
                if (!model.TryGetLink(front.LinkIds[i], out Link l)) continue;
                if (l.ZoneA != targetId && l.ZoneB != targetId) continue;
                float eff = EffectiveLinkFlow(model, l);
                if (!foundAttackLink || eff < minAttackLinkFlow)
                {
                    minAttackLinkFlow = eff;
                    foundAttackLink = true;
                }
            }
        }

        return foundAttackLink ? MathF.Min(hqSupply, minAttackLinkFlow) : hqSupply;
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
        float scaled = MathF.Max(1f, baseCost * WarTheaterRules.GetOpsCostFactor(model, side));
        return TrySpendPool(model, side, scaled);
    }

    public static float ComputeIncomePerMin(WarModel model, byte side)
    {
        if (model == null || side == 0) return 0f;
        float raw = 0f;
        for (int i = 0; i < model.Zones.Count; i++)
        {
            Zone z = model.Zones[i];
            if (z.Owner != side) continue;
            float baseZone = z.Kind switch
            {
                WarZoneKind.Factory => 15f,
                WarZoneKind.Airbase => 11f,
                WarZoneKind.Port => 9f,
                WarZoneKind.OpsSite => 8f,
                _ => 4f,
            };
            float supplyScale = z.Supply > CutOffSupplyThreshold ? 1f : 0.25f;
            raw += baseZone * supplyScale;
        }

        float mult = model.EvaluateStat(WarEffectTargetKind.Side, side, "pool_income", 1f, out bool frozen);
        return frozen ? 0f : MathF.Max(0f, raw * Math.Clamp(mult, 0f, 5f));
    }

    private static void PropagateSideSupply(WarModel model, byte side, Dictionary<int, float> supplyOut)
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

        float sideMult = model.EvaluateStat(WarEffectTargetKind.Side, side, "supply", 1f, out bool sideFrozen);
        if (sideFrozen) return;

        Queue<int> queue = tQueue ??= new Queue<int>(16);
        queue.Clear();
        for (int i = 0; i < sources.Count; i++)
            SeedSupply(model, sources[i], sideMult, queue, supplyOut);
        SpreadSupply(model, side, queue, supplyOut);

        // Factories cut off from the main base must not starve it: the best airbase then supplies its own ground.
        if (fallbackAirbase == 0 || supplyOut[fallbackAirbase] > 0f) return;
        SeedSupply(model, fallbackAirbase, sideMult, queue, supplyOut);
        SpreadSupply(model, side, queue, supplyOut);
    }

    private static void SeedSupply(WarModel model, int zoneId, float sideMult, Queue<int> queue, Dictionary<int, float> supplyOut)
    {
        float zoneMult = model.EvaluateStat(WarEffectTargetKind.Zone, zoneId, "supply", 1f, out bool frozen);
        float initial = frozen ? 0f : Zone.Clamp01(sideMult * zoneMult);
        if (initial <= supplyOut[zoneId]) return;
        supplyOut[zoneId] = initial;
        queue.Enqueue(zoneId);
    }

    private static void SpreadSupply(WarModel model, byte side, Queue<int> queue, Dictionary<int, float> supplyOut)
    {
        while (queue.Count > 0)
        {
            int curId = queue.Dequeue();
            float curSup = supplyOut[curId];
            if (curSup <= 0.01f || !model.TryGetZone(curId, out Zone cur)) continue;

            for (int i = 0; i < cur.LinkIds.Length; i++)
            {
                if (!model.TryGetLink(cur.LinkIds[i], out Link link)) continue;
                int nextId = link.ZoneA == curId ? link.ZoneB : link.ZoneA;
                if (!model.TryGetZone(nextId, out Zone next) || next.Owner != side) continue;

                float edgeFlow = EffectiveLinkFlow(model, link);
                if (edgeFlow <= 0.01f) continue;

                float distDecay = Math.Clamp(1f - link.LengthM / 120000f, 0.72f, 0.96f);
                float zoneMult = model.EvaluateStat(WarEffectTargetKind.Zone, nextId, "supply", 1f, out bool nzFrozen);
                if (nzFrozen) continue;

                float cand = Zone.Clamp01(curSup * edgeFlow * distDecay * zoneMult);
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

    private static void UpdateSidePool(WarModel model, byte side, float dt)
    {
        float incomePerMin = ComputeIncomePerMin(model, side);
        if (!model.TryGetPool(side, out Pool pool))
            pool = new Pool(StartingPoolBalance, incomePerMin, 0f);
        else
            pool.IncomePerMin = incomePerMin;

        if (dt > 0f)
            pool.Balance += incomePerMin * (dt / 60f);

        model.SetPool(side, pool);
    }

    private static void CollectOwnedSides(WarModel model, List<byte> sides)
    {
        sides.Clear();
        for (int i = 0; i < model.Zones.Count; i++)
        {
            byte owner = model.Zones[i].Owner;
            if (owner != 0 && !sides.Contains(owner)) sides.Add(owner);
        }
        sides.Sort();
    }
}
