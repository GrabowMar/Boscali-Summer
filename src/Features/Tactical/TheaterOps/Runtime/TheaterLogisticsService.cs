using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.TheaterOps.Configuration;
using BoscaliSummer.Features.TheaterOps.Domain;

namespace BoscaliSummer.Features.TheaterOps.Runtime
{
    internal readonly struct WaveQuote
    {
        internal readonly WaveBlock Block;
        internal readonly int GroupIndex;
        internal readonly string Name;
        internal readonly int Cost;
        internal readonly int Pool;
        internal readonly int CooldownSeconds;
        internal readonly bool DepotKnown;
        internal readonly float DepotX, DepotZ;

        internal WaveQuote(WaveBlock block, int groupIndex, string name, int cost, int pool, int cooldownSeconds,
            bool depotKnown, float depotX, float depotZ)
        {
            Block = block; GroupIndex = groupIndex; Name = name ?? string.Empty; Cost = cost; Pool = pool;
            CooldownSeconds = cooldownSeconds; DepotKnown = depotKnown; DepotX = depotX; DepotZ = depotZ;
        }
    }

    internal sealed class TheaterLogisticsService : MonoBehaviour, ISceneService, IConvoyPurchase
    {
        internal static TheaterLogisticsService Active { get; private set; }

        private const int MaximumCombatGroups = 32;
        private const int MaximumGroupUnits = 16;
        private const float CombatRoleThreshold = 0.25f;

        private readonly Dictionary<int, int> lastGroup = new Dictionary<int, int>(8);
        private readonly GroupRead[] reads = new GroupRead[MaximumCombatGroups];

        private TheaterOpsSettings settings;

        internal float LastPoolBefore = -1f, LastPoolAfter = -1f, LastCost = -1f, LastGrant, SpentTotal;
        internal int Purchases;
#if !PUBLIC_RELEASE
        internal int LastSupplyBefore = -1, LastSupplyAfter = -1, LastSupplyUnits;
#endif

        public void Configure(TheaterOpsSettings config) => settings = config;

        private void Awake() => Active = this;

        private void OnDestroy()
        {
            if (ReferenceEquals(Active, this)) Active = null;
        }

        public void ResetForScene()
        {
            lastGroup.Clear();
            LastPoolBefore = LastPoolAfter = LastCost = -1f;
            LastGrant = SpentTotal = 0f;
            Purchases = 0;
        }

        private bool Authoritative => settings != null && settings.Enabled.Value && GameAccess.IsServer();

        internal WaveQuote Quote(FactionHQ hq, in OperationFocus live, bool sortiesAvailable, bool switchedOff, float poolFactor)
        {
            List<Faction.ConvoyGroup> groups = hq?.faction?.GetConvoyGroups();
            int count = groups == null ? 0 : Mathf.Min(groups.Count, MaximumCombatGroups);
            for (int i = 0; i < count; i++) reads[i] = ReadGroup(hq, groups[i], i);
            float pool = hq != null ? hq.factionFunds : float.NaN;
            int start = hq != null && lastGroup.TryGetValue(hq.GetInstanceID(), out int last) ? last + 1 : Mathf.Abs(live.OperationId) % Mathf.Max(1, count);
            int index = -1;
            bool has = count > 0 && WavePolicy.Choose(reads, count, start, pool, poolFactor, out index);
            float cost = has ? reads[index].Cost : float.NaN, cooldown = has ? reads[index].Cooldown : float.NaN;

            bool depot = false;
            float depotX = 0f, depotZ = 0f;
            if (hq != null && live.IsLive && hq.TryGetNearestDepot(new GlobalPosition(live.X, 0f, live.Z).ToLocalPosition(), float.MaxValue, out VehicleDepot found) &&
                found != null && !found.disabled)
            {
                Vector3 at = found.transform.position.ToGlobalPosition().AsVector3();
                depot = float.IsFinite(at.x) && float.IsFinite(at.z);
                if (depot) { depotX = at.x; depotZ = at.z; }
            }
            WaveBlock block = WavePolicy.Evaluate(new WaveInputs(switchedOff, sortiesAvailable, hq != null && !hq.preventDonation, live.IsLive, depot, has,
                cooldown, pool, cost, poolFactor));
            return new WaveQuote(block, has ? index : -1, has ? groups[index].Name : "", float.IsFinite(cost) ? Mathf.RoundToInt(cost) : -1,
                float.IsFinite(pool) ? (int)Mathf.Min(Mathf.Floor(pool), 1000000f) : -1, float.IsFinite(cooldown) ? Mathf.CeilToInt(Mathf.Max(0f, cooldown)) : -1,
                depot, depotX, depotZ);
        }

        internal bool Buy(FactionHQ hq, in WaveQuote quote, float grant, string source, out string why)
        {
            why = "";
            List<Faction.ConvoyGroup> groups = hq?.faction?.GetConvoyGroups();
            if (!Authoritative || quote.Block != WaveBlock.None || quote.GroupIndex < 0 || groups == null || quote.GroupIndex >= groups.Count)
            { why = quote.Block != WaveBlock.None ? WaveText.Reason(quote.Block) : "NO GROUP"; return false; }
            Faction.ConvoyGroup group = groups[quote.GroupIndex];
            if (!NationScale.CanConvoy(hq, group)) { why = "NOT PRODUCED"; return false; }
            float cost = group.GetCost();
            if (!float.IsFinite(cost) || cost < 0f) { why = "NO PRICE"; return false; }
            grant = Mathf.Max(0f, grant);
            float before = hq.factionFunds;
#if !PUBLIC_RELEASE
            int supplyBefore = Supply(hq, group);
#endif
            if (grant > 0f) hq.AddFunds(grant);
            try { hq.AddConvoy(group); }
            catch (Exception error)
            {
                if (grant > 0f) hq.AddFunds(-grant);
                why = "CONVOY REFUSED";
                Plugin.Logger?.LogWarning("[TheaterOps] Reinforcement " + group.Name + " refused: " + error.Message);
                return false;
            }
            hq.AddFunds(-cost);
            lastGroup[hq.GetInstanceID()] = quote.GroupIndex;
            LastPoolBefore = before; LastPoolAfter = hq.factionFunds; LastCost = cost; LastGrant = grant;
            SpentTotal += cost - grant;
            Purchases++;
#if !PUBLIC_RELEASE
            LastSupplyBefore = supplyBefore; LastSupplyAfter = Supply(hq, group);
            LastSupplyUnits = 0;
            foreach (Faction.ConvoyUnit unit in group.Constituents) LastSupplyUnits += unit.Count;
#endif
            Plugin.Logger?.LogInfo("Reinforcement " + group.Name + " funded for " + hq.faction.factionName + " at " + cost.ToString("F0") + " (" + source + ").");
            return true;
        }

        public bool TryBuyCheapest(int factionInstanceId, float subsidy, string source, out string group, out int cost, out string why)
        {
            group = ""; cost = 0; why = "";
            FactionHQ hq = null;
            foreach (FactionHQ candidate in FactionRegistry.GetAllHQs())
                if (candidate != null && candidate.GetInstanceID() == factionInstanceId) { hq = candidate; break; }
            List<Faction.ConvoyGroup> groups = hq?.faction?.GetConvoyGroups();
            if (!Authoritative || groups == null) { why = "NO FACTION"; return false; }
            if (hq.preventDonation) { why = WaveText.Reason(WaveBlock.MissionForbids); return false; }
            if (!hq.TryGetNearestDepot(Vector3.zero, float.MaxValue, out VehicleDepot depot) || depot == null || depot.disabled)
            { why = WaveText.Reason(WaveBlock.NoDepot); return false; }
            int count = Mathf.Min(groups.Count, MaximumCombatGroups), pick = -1;
            float available = Mathf.Max(0f, hq.factionFunds) + Mathf.Max(0f, subsidy), best = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                GroupRead read = ReadGroup(hq, groups[i], i);
                if (read.Eligible && read.Cooldown <= 0f && float.IsFinite(read.Cost) && read.Cost <= available && read.Cost < best) { best = read.Cost; pick = i; }
            }
            if (pick < 0) { why = WaveText.Reason(WaveBlock.NoGroup); return false; }
            float pool = hq.factionFunds;
            var quote = new WaveQuote(WaveBlock.None, pick, groups[pick].Name, Mathf.RoundToInt(best), (int)Mathf.Floor(pool), 0, false, 0f, 0f);
            if (!Buy(hq, quote, Mathf.Clamp(best - pool, 0f, Mathf.Max(0f, subsidy)), source, out why)) return false;
            group = groups[pick].Name;
            cost = Mathf.RoundToInt(best);
            LivingFrontService.Active?.Desk.NoteConvoy(hq, WaveText.EventConvoy(group, cost));
            return true;
        }

        private static GroupRead ReadGroup(FactionHQ hq, Faction.ConvoyGroup group, int index)
        {
            try
            {
                if (group == null || string.IsNullOrEmpty(group.Name) || !CombatGroup(group)) return default;
                return new GroupRead(true, group.GetCost(), hq.CmdGetDelaySpawnConvoy((byte)index));
            }
            catch (Exception) { return default; }
        }

        private static bool CombatGroup(Faction.ConvoyGroup group)
        {
            List<Faction.ConvoyUnit> units = group.Constituents;
            if (units == null || units.Count == 0 || units.Count > MaximumGroupUnits) return false;
            int total = 0, combat = 0;
            foreach (Faction.ConvoyUnit unit in units)
            {
                if (unit == null || unit.Type == null || unit.Count <= 0 || unit.Count > 64 || !(unit.Type is VehicleDefinition))
                    return false;
                total += unit.Count;
                RoleIdentity role = unit.Type.roleIdentity;

                if (unit.Type.captureStrength > 0f ||
                    role.antiSurface >= CombatRoleThreshold ||
                    role.antiAir >= CombatRoleThreshold ||
                    role.antiRadar >= CombatRoleThreshold ||
                    role.antiMissile >= CombatRoleThreshold)
                    combat += unit.Count;
            }
            return total > 0 && combat * 2 >= total;
        }

#if !PUBLIC_RELEASE
        private static int Supply(FactionHQ hq, Faction.ConvoyGroup group)
        {
            int total = 0;
            foreach (Faction.ConvoyUnit unit in group.Constituents) total += hq.GetUnitSupply(unit.Type);
            return total;
        }
#endif
    }
}
