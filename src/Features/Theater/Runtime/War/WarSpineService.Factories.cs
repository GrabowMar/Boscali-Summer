using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain.War;

namespace BoscaliSummer.Features.Theater.Runtime.War;

internal sealed partial class WarSpineService
{
    private const int FactoryKeyLimit = 128;
    private const float CatalogScanIntervalSeconds = 4.0f;

    private readonly HashSet<int> idleFactories = new();
    private readonly Dictionary<string, float> factoryIntervals = new(StringComparer.Ordinal);
    private bool factoryIntervalsCached;
    private readonly Dictionary<byte, (int Intact, int Damaged)> factoryCountScratch = new(8);
    private readonly Dictionary<byte, List<UnitDefinition>[]> unlockedBySide = new(4);
    private readonly Dictionary<byte, float> nextCatalogScanAtBySide = new(4);
    private readonly StringBuilder breakdownSb = new StringBuilder(128);
    private readonly Dictionary<string, int> groupDeficitScratch = new Dictionary<string, int>(16, StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> stockByKeyScratch = new Dictionary<string, int>(32, StringComparer.OrdinalIgnoreCase);
    private readonly List<string> candidateKeyScratch = new List<string>(32);
    private readonly Dictionary<int, Unit> liveUnitByPidScratch = new Dictionary<int, Unit>(256);
    private readonly HashSet<int> ownedGroupPidScratch = new HashSet<int>();
    private readonly Dictionary<byte, List<GroundVehicle>> strayBySideScratch = new Dictionary<byte, List<GroundVehicle>>(4);
    private readonly List<GroundVehicle> clusterScratch = new List<GroundVehicle>(16);
    private readonly List<string> clusterKeyScratch = new List<string>(16);
    private readonly List<bool> strayUsedScratch = new List<bool>(64);
    private readonly Dictionary<byte, float> nextTrickleReinforceAt = new Dictionary<byte, float>(4);
    private float nextStrayAdoptAt;
    private float loadGroupRebindUntil;
    private int groupVehicleSerial = 1;
    private bool? hasProductionGate;

    private bool FactoryOrdersEnabled() =>
        Living && IsAvailable() && MissionManager.CurrentMission != null && (hasProductionGate ??= WarProductionCyclePatch.Installed()) &&
        (!MissionState.TryReadDashboard(out MissionDashboardStatus mode) ||
            (mode.Name != "FUZZBALL" && mode.Name != "HEAVYWEIGHT"));

    private void ResetFactories()
    {
        idleFactories.Clear();
        factoryIntervals.Clear();
        factoryIntervalsCached = false;
        factoryCountScratch.Clear();
        unlockedBySide.Clear();
        nextCatalogScanAtBySide.Clear();
        groupDeficitScratch.Clear();
        stockByKeyScratch.Clear();
        candidateKeyScratch.Clear();
        liveUnitByPidScratch.Clear();
        ownedGroupPidScratch.Clear();
        strayBySideScratch.Clear();
        clusterScratch.Clear();
        clusterKeyScratch.Clear();
        strayUsedScratch.Clear();
        nextTrickleReinforceAt.Clear();
        nextStrayAdoptAt = 0f;
        loadGroupRebindUntil = 0f;
        groupVehicleSerial = 1;
        hasProductionGate = null;
    }

    private List<UnitDefinition>[] GetOrCreateSideUnlocked(byte side)
    {
        if (!unlockedBySide.TryGetValue(side, out List<UnitDefinition>[] buckets))
        {
            buckets = new[]
            {
                new List<UnitDefinition>(1),
                new List<UnitDefinition>(1),
                new List<UnitDefinition>(24),
                new List<UnitDefinition>(24),
                new List<UnitDefinition>(32),
                new List<UnitDefinition>(32),
            };
            unlockedBySide[side] = buckets;
        }
        return buckets;
    }

    internal bool IsPrimevaFaction(byte side, FactionHQ hq)
    {
        if (hq != null && hq.faction != null)
        {
            string fname = hq.faction.factionName ?? string.Empty;
            if (fname.IndexOf("Primeva", StringComparison.OrdinalIgnoreCase) >= 0 ||
                fname.IndexOf("PALA", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            if (fname.IndexOf("Boscali", StringComparison.OrdinalIgnoreCase) >= 0 ||
                fname.IndexOf("BDF", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;

            var convoys = hq.faction.GetConvoyGroups();
            if (convoys != null)
            {
                for (int i = 0; i < convoys.Count; i++)
                {
                    var cg = convoys[i];
                    if (cg == null || cg.Constituents == null) continue;
                    for (int k = 0; k < cg.Constituents.Count; k++)
                    {
                        var constituent = cg.Constituents[k];
                        var def = constituent != null ? constituent.Type : null;
                        string key = def != null ? def.jsonKey : null;
                        if (string.IsNullOrEmpty(key)) continue;
                        if (key.StartsWith("Linebreaker_", StringComparison.OrdinalIgnoreCase) ||
                            key.StartsWith("Truck2-", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(key, "MBT1", StringComparison.OrdinalIgnoreCase))
                            return true;
                        if (key.StartsWith("AFV8_", StringComparison.OrdinalIgnoreCase) ||
                            key.StartsWith("HLT-", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(key, "MBT", StringComparison.OrdinalIgnoreCase))
                            return false;
                    }
                }
            }
        }
        return WarBrigadeCatalog.IsPrimevaSide(side);
    }

    internal WarStockpileUnitView[] ReadStockpileView(byte side)
    {
        if (side == 0 || !IsAvailable()) return Array.Empty<WarStockpileUnitView>();
        FactionHQ hq = FindHqForSide(side);
        if (hq == null || hq.faction == null) return Array.Empty<WarStockpileUnitView>();

        bool isPrimeva = IsPrimevaFaction(side, hq);
        List<UnitDefinition>[] buckets = ScanUnlockedUnits(side, hq);
        WarBrigadeCatalog.ComputeGroupDeficits(model, side, groupDeficitScratch, isPrimeva);

        var rows = new List<WarStockpileUnitView>(48);
        for (int c = (int)WarProductionCategory.LightAir; c <= (int)WarProductionCategory.SamSupport; c++)
        {
            List<UnitDefinition> list = buckets[c];
            var cat = (WarProductionCategory)c;
            for (int i = 0; i < list.Count; i++)
            {
                UnitDefinition def = list[i];
                if (def == null) continue;
                int stock = Math.Max(0, hq.GetUnitSupply(def));
                groupDeficitScratch.TryGetValue(def.jsonKey, out int deficit);
                rows.Add(new WarStockpileUnitView(
                    def.jsonKey,
                    !string.IsNullOrWhiteSpace(def.code) ? def.code : def.jsonKey,
                    ProductLabel(def),
                    cat,
                    def is AircraftDefinition,
                    stock,
                    deficit,
                    ResolveUnitCycleSeconds(def),
                    ComputeEmergencyUnitCost(def)));
            }
        }
        return rows.Count > 0 ? rows.ToArray() : Array.Empty<WarStockpileUnitView>();
    }

    internal WarGroupTemplateStatusView[] ReadGroupTemplatesView(byte side)
    {
        if (side == 0 || !IsAvailable()) return Array.Empty<WarGroupTemplateStatusView>();
        FactionHQ hq = FindHqForSide(side);
        bool isPrimeva = IsPrimevaFaction(side, hq);
        stockByKeyScratch.Clear();

        Encyclopedia enc = Encyclopedia.i;
        if (hq != null && enc != null && enc.vehicles != null)
        {
            for (int i = 0; i < enc.vehicles.Count; i++)
            {
                VehicleDefinition v = enc.vehicles[i];
                if (v == null || string.IsNullOrEmpty(v.jsonKey) || WarBrigadeCatalog.IsExcludedVehicle(v.jsonKey)) continue;
                stockByKeyScratch[v.jsonKey] = Math.Max(0, hq.GetUnitSupply(v));
            }
        }

        WarGroupTemplateStatusView[] statuses = WarBrigadeCatalog.ComputeAllGroupTemplateStatuses(side, stockByKeyScratch, isPrimeva);
        if (enc == null || enc.vehicles == null) return statuses;

        // Replace baseline catalog emergency cost with exact live VehicleDefinition rush cost so UI & debit match.
        for (int t = 0; t < statuses.Length; t++)
        {
            WarGroupTemplateStatusView st = statuses[t];
            if (st.CanDeployFromStock) continue;
            WarBrigadeSlotDef[] slots = WarBrigadeCatalog.GetGroupSlots(st.Template, side, isPrimeva);
            float exactCost = 0f;
            for (int s = 0; s < slots.Length; s++)
            {
                stockByKeyScratch.TryGetValue(slots[s].JsonKey, out int have);
                int need = Math.Max(0, slots[s].Count - have);
                if (need <= 0) continue;
                VehicleDefinition def = ResolveGroupVehicleDef(slots[s], st.Template, side, isPrimeva);
                exactCost += need * (def != null ? ComputeEmergencyUnitCost(def) : 10f);
            }
            statuses[t] = new WarGroupTemplateStatusView(
                st.Template, st.Label, st.ShortTag, false, exactCost, st.CompositionSummary, st.MissingSummary, st.UnitCount);
        }
        return statuses;
    }

    internal WarOrderResult DeployGroupHost(
        byte side, WarGroupTemplate template, int spawnZoneId, int assignFrontId, bool allowEmergencyBuy)
    {
        if (!GameAccess.IsServer() || !model.HasGraph)
            return new WarOrderResult(false, "Theater not active");
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null || !spawner.IsServer)
            return new WarOrderResult(false, "Spawner unavailable");

        FactionHQ hq = FindHqForSide(side);
        if (hq == null)
            return new WarOrderResult(false, "Faction HQ unavailable");
        if (!model.TryGetZone(spawnZoneId, out Zone spawnZone) || spawnZone.Owner != side)
            return new WarOrderResult(false, "Select a friendly deployment zone");

        int sideCount = 0;
        for (int i = 0; i < model.Groups.Count; i++)
            if (model.Groups[i].Side == side) sideCount++;
        if (sideCount >= WarRules.MaxGroupsPerSide)
            return new WarOrderResult(false, $"Battle Group cap ({WarRules.MaxGroupsPerSide}) reached");

        bool isPrimeva = IsPrimevaFaction(side, hq);
        WarGroupTemplateDef defTemplate = WarBrigadeCatalog.GetGroupTemplate(template);
        WarBrigadeSlotDef[] slots = WarBrigadeCatalog.GetGroupSlots(template, side, isPrimeva);

        var resolvedDefs = new List<(VehicleDefinition Def, int Count, int FromStock, int RushBuy)>(slots.Length);
        var tempDebit = new Dictionary<VehicleDefinition, int>(slots.Length);
        float rushCostTotal = 0f;
        int totalMissing = 0;
        int totalUnits = 0;

        for (int i = 0; i < slots.Length; i++)
        {
            VehicleDefinition vehDef = ResolveGroupVehicleDef(slots[i], template, side, isPrimeva);
            if (vehDef == null || vehDef.unitPrefab == null) continue;

            int alreadyDebited = tempDebit.TryGetValue(vehDef, out int prev) ? prev : 0;
            int available = Math.Max(0, hq.GetUnitSupply(vehDef) - alreadyDebited);
            int fromStock = Math.Min(available, slots[i].Count);
            int missing = slots[i].Count - fromStock;
            tempDebit[vehDef] = alreadyDebited + fromStock;

            totalMissing += missing;
            totalUnits += slots[i].Count;
            if (missing > 0) rushCostTotal += missing * ComputeEmergencyUnitCost(vehDef);
            resolvedDefs.Add((vehDef, slots[i].Count, fromStock, missing));
        }

        if (resolvedDefs.Count == 0 || totalUnits == 0)
            return new WarOrderResult(false, $"No compatible vehicles available for {defTemplate.Label}");

        if (totalMissing > 0 && !allowEmergencyBuy)
            return new WarOrderResult(false, $"Insufficient stockpile ({totalMissing} vehicles short). Use Rush Buy or wait for production");

        if (totalMissing > 0 && hq.factionFunds < rushCostTotal)
            return new WarOrderResult(false, $"Need ${rushCostTotal:0.0}M funds for Rush Buy (have ${hq.factionFunds:0.0}M)");

        // Commit stockpile & emergency funds debit.
        for (int i = 0; i < resolvedDefs.Count; i++)
        {
            if (resolvedDefs[i].FromStock > 0)
                hq.ModifyUnitSupply(resolvedDefs[i].Def, -resolvedDefs[i].FromStock);
        }
        if (rushCostTotal > 0f)
            hq.AddFunds(-rushCostTotal);

        int groupId = model.AllocateGroupId();
        string groupName = WarBrigadeCatalog.BuildDefaultGroupName(template, sideCount + 1);

        var spawnedPids = new List<int>(totalUnits);
        float sumX = 0f, sumZ = 0f;
        int slotIdx = 0;

        for (int i = 0; i < resolvedDefs.Count; i++)
        {
            var entry = resolvedDefs[i];
            for (int k = 0; k < entry.Count; k++)
            {
                if (!TryFindGroupSpawnPosition(spawnZone.X, spawnZone.Z, groupId * 17 + slotIdx, out GlobalPosition spawnPos))
                {
                    slotIdx++;
                    continue;
                }
                string unitName = $"{groupName} #{++groupVehicleSerial}";
                GroundVehicle gv = spawner.SpawnVehicle(
                    entry.Def.unitPrefab, spawnPos, Quaternion.identity, Vector3.zero, hq, unitName, 1f, false, null);
                if (gv != null && gv.persistentID.IsValid)
                {
                    spawnedPids.Add((int)gv.persistentID.Id);
                    sumX += spawnPos.x;
                    sumZ += spawnPos.z;
                }
                slotIdx++;
            }
        }

        if (spawnedPids.Count == 0)
        {
            for (int i = 0; i < resolvedDefs.Count; i++)
                if (resolvedDefs[i].FromStock > 0) hq.ModifyUnitSupply(resolvedDefs[i].Def, resolvedDefs[i].FromStock);
            if (rushCostTotal > 0f) hq.AddFunds(rushCostTotal);
            return new WarOrderResult(false, $"No clear terrain around {spawnZone.Name} to deploy {defTemplate.Label}");
        }

        Front assignedFront = assignFrontId > 0 ? WarOrders.FindSideFront(model, side, assignFrontId) : null;
        WarGroupMission mission = assignedFront != null
            ? (assignedFront.IsFallbackLine ? WarGroupMission.Fallback : WarGroupMission.Frontline)
            : defTemplate.DefaultMission;
        if (mission == WarGroupMission.Frontline && assignedFront == null)
            mission = WarGroupMission.Reserve;

        int frontSlotIndex = assignedFront != null ? model.AssignStickyFrontSlot(assignedFront.Id, side, groupId) : -1;
        float cx = sumX / spawnedPids.Count;
        float cz = sumZ / spawnedPids.Count;

        var group = new BattleGroup(
            groupId,
            side,
            groupName,
            template,
            frontId: assignedFront != null ? assignedFront.Id : 0,
            frontSlotIndex: frontSlotIndex,
            targetZoneId: spawnZoneId,
            mission: mission,
            stance: WarGroupStance.Balanced,
            readiness: 1f,
            aliveCount: spawnedPids.Count,
            maxCount: totalUnits,
            x: cx,
            z: cz,
            headingDeg: 0f,
            leaderUnitId: spawnedPids[0],
            isAutoAdopted: false,
            isSettledHold: false,
            spottedByMask: 0,
            unitIds: spawnedPids.ToArray());
        model.UpsertGroup(group, topologyChange: assignedFront != null);

        string costNote = rushCostTotal > 0f ? $" (Rush ${rushCostTotal:0.0}M)" : " (from stockpile)";
        return new WarOrderResult(true, $"Deployed {groupName} ({spawnedPids.Count}/{totalUnits}) at {spawnZone.Name}{costNote}");
    }

    // PHASE-2C-REMOVE: legacy brigade template reader kept for Phase 2b parallel compilation.
    internal WarBrigadeTemplateStatusView[] ReadBrigadeTemplatesView(byte side)
    {
        if (side == 0 || !IsAvailable()) return Array.Empty<WarBrigadeTemplateStatusView>();
        FactionHQ hq = FindHqForSide(side);
        bool isPrimeva = IsPrimevaFaction(side, hq);
        stockByKeyScratch.Clear();

        Encyclopedia enc = Encyclopedia.i;
        if (hq != null && enc != null && enc.vehicles != null)
        {
            for (int i = 0; i < enc.vehicles.Count; i++)
            {
                VehicleDefinition v = enc.vehicles[i];
                if (v == null || string.IsNullOrEmpty(v.jsonKey) || WarBrigadeCatalog.IsExcludedVehicle(v.jsonKey)) continue;
                stockByKeyScratch[v.jsonKey] = Math.Max(0, hq.GetUnitSupply(v));
            }
        }

        WarBrigadeTemplateStatusView[] statuses = WarBrigadeCatalog.ComputeAllTemplateStatuses(side, stockByKeyScratch, isPrimeva);
        if (enc == null || enc.vehicles == null) return statuses;

        for (int t = 0; t < statuses.Length; t++)
        {
            WarBrigadeTemplateStatusView st = statuses[t];
            if (st.CanDeployFromStock) continue;
            WarBrigadeSlotDef[] slots = WarBrigadeCatalog.GetSlots(st.Template, side, isPrimeva);
            float exactCost = 0f;
            for (int s = 0; s < slots.Length; s++)
            {
                stockByKeyScratch.TryGetValue(slots[s].JsonKey, out int have);
                int need = Math.Max(0, slots[s].Count - have);
                if (need <= 0) continue;
                VehicleDefinition def = ResolveGroupVehicleDef(slots[s], WarBrigadeCatalog.MapLegacyTemplate(st.Template), side, isPrimeva);
                exactCost += need * (def != null ? ComputeEmergencyUnitCost(def) : 10f);
            }
            statuses[t] = new WarBrigadeTemplateStatusView(
                st.Template, st.Label, false, exactCost, st.MissingSummary, st.CompositionSummary, st.UnitCount);
        }
        return statuses;
    }

    // PHASE-2C-REMOVE: legacy deploy hook forwards directly into unified Battle Group deployment.
    internal WarOrderResult DeployBrigadeHost(
        byte side, WarBrigadeTemplate template, int spawnZoneId, int assignFrontId, bool allowEmergencyBuy) =>
        DeployGroupHost(side, WarBrigadeCatalog.MapLegacyTemplate(template), spawnZoneId, assignFrontId, allowEmergencyBuy);

    private void TickGroupLifecycle(float now, IReadOnlyList<Unit> sharedUnits)
    {
        if (!GameAccess.IsServer() || !model.HasGraph) return;

        liveUnitByPidScratch.Clear();
        ownedGroupPidScratch.Clear();
        IReadOnlyList<Unit> all = sharedUnits ?? UnitRegistry.allUnits;
        if (all != null)
        {
            for (int i = 0; i < all.Count; i++)
            {
                Unit u = all[i];
                if (u == null || u.disabled || !u.persistentID.IsValid) continue;
                liveUnitByPidScratch[(int)u.persistentID.Id] = u;
            }
        }

        // 1. Reconcile alive units, centroids, empty-dissolve timers, and needed replacement keys for all Battle Groups.
        bool anyGroupCountChanged = false;
        for (int i = model.Groups.Count - 1; i >= 0; i--)
        {
            BattleGroup g = model.Groups[i];
            int[] oldIds = g.UnitIds;
            int alive = 0;
            float sumX = 0f, sumZ = 0f;
            bool idsChanged = false;

            for (int k = 0; k < oldIds.Length; k++)
            {
                int pid = oldIds[k];
                if (liveUnitByPidScratch.TryGetValue(pid, out Unit u) && u != null && !u.disabled)
                {
                    alive++;
                    ownedGroupPidScratch.Add(pid);
                    GlobalPosition pos = u.GlobalPosition();
                    if (float.IsFinite(pos.x) && float.IsFinite(pos.z))
                    {
                        sumX += pos.x;
                        sumZ += pos.z;
                    }
                }
                else
                {
                    idsChanged = true;
                }
            }

            if (idsChanged)
            {
                if (alive == 0)
                {
                    g.UnitIds = Array.Empty<int>();
                    g.LeaderUnitId = 0;
                }
                else
                {
                    var nextIds = new int[alive];
                    int w = 0;
                    for (int k = 0; k < oldIds.Length; k++)
                        if (liveUnitByPidScratch.ContainsKey(oldIds[k])) nextIds[w++] = oldIds[k];
                    g.UnitIds = nextIds;
                    if (!liveUnitByPidScratch.ContainsKey(g.LeaderUnitId))
                        g.LeaderUnitId = nextIds[0];
                }
            }

            if (alive == 0)
            {
                if (g.IsAutoAdopted)
                {
                    model.RemoveGroup(g.Id);
                    continue;
                }
                if (now <= loadGroupRebindUntil)
                {
                    g.EmptySinceGameTime = -1f;
                }
                else if (g.EmptySinceGameTime < 0f)
                {
                    g.EmptySinceGameTime = model.GameTime;
                }
                else if (model.GameTime - g.EmptySinceGameTime >= 15f)
                {
                    model.RemoveGroup(g.Id);
                    continue;
                }
            }
            else
            {
                g.EmptySinceGameTime = -1f;
            }

            if (g.AliveCount != alive)
            {
                g.AliveCount = alive;
                anyGroupCountChanged = true;
            }
            if (alive > 0)
            {
                g.X = sumX / alive;
                g.Z = sumZ / alive;
            }

            UpdateGroupNeededKeys(g);
        }

        if (anyGroupCountChanged)
            model.MarkCountersDirty();

        // 2. Trickle-reinforce damaged persistent Battle Groups from faction vehicle stockpile.
        TrickleReinforceGroups(now);

        // 3. Periodically spatially-cluster stray friendly ground vehicles (<= 2.4 km) into Battle Groups.
        if (now >= nextStrayAdoptAt && all != null)
        {
            nextStrayAdoptAt = now + 6f;
            AutoAdoptStrayGroundUnits(all, now);
        }
    }

    private void UpdateGroupNeededKeys(BattleGroup g)
    {
        int missing = Math.Max(0, g.MaxCount - g.AliveCount);
        if (missing <= 0)
        {
            if (g.NeededVehicleKeys.Length > 0) g.NeededVehicleKeys = Array.Empty<string>();
            return;
        }

        FactionHQ hq = FindHqForSide(g.Side);
        bool isPrimeva = IsPrimevaFaction(g.Side, hq);
        WarBrigadeSlotDef[] slots = WarBrigadeCatalog.GetGroupSlots(g.Template, g.Side, isPrimeva);

        stockByKeyScratch.Clear();
        for (int i = 0; i < g.UnitIds.Length; i++)
        {
            if (liveUnitByPidScratch.TryGetValue(g.UnitIds[i], out Unit u) && u != null &&
                u.definition != null && !string.IsNullOrEmpty(u.definition.jsonKey))
            {
                string key = u.definition.jsonKey;
                stockByKeyScratch[key] = stockByKeyScratch.TryGetValue(key, out int c) ? c + 1 : 1;
            }
        }

        candidateKeyScratch.Clear();
        for (int s = 0; s < slots.Length && candidateKeyScratch.Count < missing; s++)
        {
            stockByKeyScratch.TryGetValue(slots[s].JsonKey, out int have);
            int need = Math.Max(0, slots[s].Count - have);
            for (int n = 0; n < need && candidateKeyScratch.Count < missing; n++)
                candidateKeyScratch.Add(slots[s].JsonKey);
        }
        g.NeededVehicleKeys = candidateKeyScratch.Count > 0 ? candidateKeyScratch.ToArray() : Array.Empty<string>();
    }

    private void TrickleReinforceGroups(float now)
    {
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null || !spawner.IsServer) return;

        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (g.AliveCount >= g.MaxCount || g.UnitIds.Length >= WarRules.MaxVehiclesPerGroup || g.NeededVehicleKeys.Length == 0)
                continue;
            if (nextTrickleReinforceAt.TryGetValue(g.Side, out float due) && now < due)
                continue;

            FactionHQ hq = FindHqForSide(g.Side);
            if (hq == null) continue;

            VehicleDefinition chosenDef = null;
            for (int k = 0; k < g.NeededVehicleKeys.Length; k++)
            {
                VehicleDefinition cand = FindVehicleDefByKey(g.NeededVehicleKeys[k]);
                if (cand != null && !cand.disabled && cand.unitPrefab != null && hq.GetUnitSupply(cand) > 0)
                {
                    chosenDef = cand;
                    break;
                }
            }
            if (chosenDef == null) continue;

            Zone staging = FindGroupReinforceZone(g);
            if (staging == null || !TryFindGroupSpawnPosition(staging.X, staging.Z, g.Id * 31 + g.AliveCount, out GlobalPosition pos))
                continue;

            hq.ModifyUnitSupply(chosenDef, -1);
            GroundVehicle gv = spawner.SpawnVehicle(
                chosenDef.unitPrefab, pos, Quaternion.identity, Vector3.zero, hq, $"{g.Name} #{++groupVehicleSerial}", 1f, false, null);
            if (gv == null || !gv.persistentID.IsValid)
            {
                hq.ModifyUnitSupply(chosenDef, 1);
                continue;
            }

            int pid = (int)gv.persistentID.Id;
            var grown = new int[g.UnitIds.Length + 1];
            Array.Copy(g.UnitIds, grown, g.UnitIds.Length);
            grown[g.UnitIds.Length] = pid;
            g.UnitIds = grown;
            g.AliveCount = grown.Length;
            g.EmptySinceGameTime = -1f;
            if (g.LeaderUnitId == 0) g.LeaderUnitId = pid;
            ownedGroupPidScratch.Add(pid);
            nextTrickleReinforceAt[g.Side] = now + 15f;
            model.MarkCountersDirty();
        }
    }

    private void AutoAdoptStrayGroundUnits(IReadOnlyList<Unit> allUnits, float now)
    {
        foreach (List<GroundVehicle> list in strayBySideScratch.Values)
            list.Clear();

        float clusterRadiusSq = WarRules.AutoAdoptClusterRadiusM * WarRules.AutoAdoptClusterRadiusM;
        bool allowEmptyRestoreMerge = now <= loadGroupRebindUntil;
        bool anyMerged = false;

        for (int i = 0; i < allUnits.Count; i++)
        {
            if (allUnits[i] is not GroundVehicle gv || gv == null || gv.disabled || gv.NetworkHQ == null) continue;
            if (gv.UnitCommand == null || !gv.persistentID.IsValid || gv.IsSlung()) continue;
            if (UnitControlState.IsUnitPossessed(gv.persistentID)) continue;
            int pid = (int)gv.persistentID.Id;
            if (ownedGroupPidScratch.Contains(pid)) continue;
            if (supplyLogistics.IsConvoyVehicle(gv.GetInstanceID())) continue;
            if (generalTransit.IsGeneralUnit(gv) || SupportFrontState.IsOpsUnit(gv)) continue;
            if (gv.definition != null && WarBrigadeCatalog.IsExcludedVehicle(gv.definition.jsonKey)) continue;

            byte side = sideMap.SideOf(gv.NetworkHQ);
            if (side == 0) continue;

            // 1. Prefer merging strays into an existing same-side Battle Group within 2.4 km that has room (< 16 vehicles).
            // During post-load grace window, also allow rebinding live vehicles into restored empty Battle Groups.
            GlobalPosition pos = gv.GlobalPosition();
            if (!float.IsFinite(pos.x) || !float.IsFinite(pos.z)) continue;

            BattleGroup mergeTarget = null;
            float bestD2 = clusterRadiusSq;
            for (int gIdx = 0; gIdx < model.Groups.Count; gIdx++)
            {
                BattleGroup existing = model.Groups[gIdx];
                if (existing.Side != side || existing.UnitIds.Length >= WarRules.MaxVehiclesPerGroup)
                    continue;
                if (existing.AliveCount <= 0 && (!allowEmptyRestoreMerge || existing.IsAutoAdopted))
                    continue;
                float dx = existing.X - pos.x;
                float dz = existing.Z - pos.z;
                float d2 = dx * dx + dz * dz;
                if (d2 <= bestD2)
                {
                    bestD2 = d2;
                    mergeTarget = existing;
                }
            }

            if (mergeTarget != null)
            {
                var grown = new int[mergeTarget.UnitIds.Length + 1];
                Array.Copy(mergeTarget.UnitIds, grown, mergeTarget.UnitIds.Length);
                grown[mergeTarget.UnitIds.Length] = pid;
                mergeTarget.UnitIds = grown;
                mergeTarget.AliveCount = grown.Length;
                mergeTarget.EmptySinceGameTime = -1f;
                if (mergeTarget.LeaderUnitId == 0) mergeTarget.LeaderUnitId = pid;
                if (mergeTarget.MaxCount < grown.Length) mergeTarget.MaxCount = grown.Length;
                ownedGroupPidScratch.Add(pid);
                anyMerged = true;
                continue;
            }

            if (!strayBySideScratch.TryGetValue(side, out List<GroundVehicle> bucket))
            {
                bucket = new List<GroundVehicle>(16);
                strayBySideScratch[side] = bucket;
            }
            bucket.Add(gv);
        }

        if (anyMerged)
        {
            model.SyncGroupLinksToFronts();
            model.MarkCountersDirty();
        }

        // 2. Greedily cluster remaining unassigned strays within <= 2.4 km into 4-16 vehicle macro Battle Groups.
        foreach (KeyValuePair<byte, List<GroundVehicle>> kv in strayBySideScratch)
        {
            byte side = kv.Key;
            List<GroundVehicle> bucket = kv.Value;
            int n = bucket.Count;
            if (n == 0) continue;

            int sideGroupCount = 0;
            for (int gIdx = 0; gIdx < model.Groups.Count; gIdx++)
                if (model.Groups[gIdx].Side == side) sideGroupCount++;
            if (sideGroupCount >= WarRules.MaxGroupsPerSide) continue;

            strayUsedScratch.Clear();
            for (int i = 0; i < n; i++) strayUsedScratch.Add(false);

            for (int seed = 0; seed < n && sideGroupCount < WarRules.MaxGroupsPerSide; seed++)
            {
                if (strayUsedScratch[seed]) continue;
                GroundVehicle seedGv = bucket[seed];
                GlobalPosition seedPos = seedGv.GlobalPosition();

                clusterScratch.Clear();
                clusterKeyScratch.Clear();
                clusterScratch.Add(seedGv);
                if (seedGv.definition != null && !string.IsNullOrEmpty(seedGv.definition.jsonKey))
                    clusterKeyScratch.Add(seedGv.definition.jsonKey);
                strayUsedScratch[seed] = true;

                for (int cand = seed + 1; cand < n && clusterScratch.Count < WarRules.MaxVehiclesPerGroup; cand++)
                {
                    if (strayUsedScratch[cand]) continue;
                    GroundVehicle other = bucket[cand];
                    GlobalPosition opos = other.GlobalPosition();
                    float dx = opos.x - seedPos.x;
                    float dz = opos.z - seedPos.z;
                    if (dx * dx + dz * dz <= clusterRadiusSq)
                    {
                        clusterScratch.Add(other);
                        if (other.definition != null && !string.IsNullOrEmpty(other.definition.jsonKey))
                            clusterKeyScratch.Add(other.definition.jsonKey);
                        strayUsedScratch[cand] = true;
                    }
                }

                int minSize = sideGroupCount == 0 ? 2 : WarRules.MinAutoAdoptClusterSize;
                if (clusterScratch.Count < minSize) continue;

                var ids = new int[clusterScratch.Count];
                float sumX = 0f, sumZ = 0f;
                for (int k = 0; k < clusterScratch.Count; k++)
                {
                    GroundVehicle gv = clusterScratch[k];
                    int pid = (int)gv.persistentID.Id;
                    ids[k] = pid;
                    ownedGroupPidScratch.Add(pid);
                    GlobalPosition gp = gv.GlobalPosition();
                    sumX += gp.x;
                    sumZ += gp.z;
                }

                float cx = sumX / clusterScratch.Count;
                float cz = sumZ / clusterScratch.Count;
                int zoneId = FindNearestFriendlyZoneId(side, cx, cz);
                WarGroupTemplate template = WarBrigadeCatalog.ClassifyGroupTemplateFromKeys(clusterKeyScratch);
                if (model.AutoAdoptCluster(side, ids, cx, cz, zoneId, template) != null)
                    sideGroupCount++;
            }
        }
    }

    private Zone FindGroupReinforceZone(BattleGroup g)
    {
        if (g.FrontId > 0)
        {
            Front fr = WarOrders.FindSideFront(model, g.Side, g.FrontId);
            if (fr != null && model.TryGetZone(fr.HqZoneId, out Zone hqZ) && hqZ.Owner == g.Side)
                return hqZ;
        }
        if (g.TargetZoneId > 0 && model.TryGetZone(g.TargetZoneId, out Zone tz) && tz.Owner == g.Side)
            return tz;
        int nearest = FindNearestFriendlyZoneId(g.Side, g.X, g.Z);
        return nearest != 0 && model.TryGetZone(nearest, out Zone nz) ? nz : null;
    }

    private int FindNearestFriendlyZoneId(byte side, float x, float z)
    {
        int best = 0;
        float bestD2 = float.MaxValue;
        for (int i = 0; i < model.Zones.Count; i++)
        {
            Zone zn = model.Zones[i];
            if (zn.Owner != side) continue;
            float dx = zn.X - x;
            float dz = zn.Z - z;
            float d2 = dx * dx + dz * dz;
            if (d2 < bestD2) { bestD2 = d2; best = zn.Id; }
        }
        return best;
    }

    private static float ComputeEmergencyUnitCost(UnitDefinition def)
    {
        float raw = def != null && float.IsFinite(def.value) && def.value > 0f ? def.value : 4f;
        return MathF.Round(raw * 1.5f * 10f) * 0.1f;
    }

    private static VehicleDefinition FindVehicleDefByKey(string jsonKey)
    {
        Encyclopedia enc = Encyclopedia.i;
        if (enc == null || enc.vehicles == null || string.IsNullOrEmpty(jsonKey)) return null;
        for (int i = 0; i < enc.vehicles.Count; i++)
        {
            VehicleDefinition v = enc.vehicles[i];
            if (v != null && string.Equals(v.jsonKey, jsonKey, StringComparison.OrdinalIgnoreCase))
                return v;
        }
        return null;
    }

    private static VehicleDefinition ResolveGroupVehicleDef(
        WarBrigadeSlotDef slot, WarGroupTemplate template, byte side, bool isPrimeva)
    {
        VehicleDefinition exact = FindVehicleDefByKey(slot.JsonKey);
        if (exact != null && !exact.disabled && exact.unitPrefab != null &&
            !WarBrigadeCatalog.IsExcludedVehicle(exact.jsonKey) &&
            exact.unitPrefab.TryGetComponent(out GroundVehicle gv) && gv.UnitCommand != null)
            return exact;

        Encyclopedia enc = Encyclopedia.i;
        if (enc == null || enc.vehicles == null) return null;

        WarGroupTemplateDef defTemplate = WarBrigadeCatalog.GetGroupTemplate(template);
        string[] fallbacks = defTemplate.FallbackVehicleTypes;
        for (int f = 0; f < fallbacks.Length; f++)
        {
            string wantedType = fallbacks[f];
            for (int i = 0; i < enc.vehicles.Count; i++)
            {
                VehicleDefinition v = enc.vehicles[i];
                if (v == null || v.disabled || v.unitPrefab == null) continue;
                if (WarBrigadeCatalog.IsExcludedVehicle(v.jsonKey) ||
                    !WarBrigadeCatalog.BelongsToFactionFamily(side, v.jsonKey, isPrimeva)) continue;
                if (!string.Equals(v.vehicleType.ToString(), wantedType, StringComparison.OrdinalIgnoreCase)) continue;
                if (v.unitPrefab.TryGetComponent(out GroundVehicle fbGv) && fbGv.UnitCommand != null)
                    return v;
            }
        }
        return null;
    }

    private static bool TryFindGroupSpawnPosition(float centerX, float centerZ, int seed, out GlobalPosition pos)
    {
        pos = default;
        if (!float.IsFinite(centerX) || !float.IsFinite(centerZ)) return false;

        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        float anchorX = centerX;
        float anchorZ = centerZ;
        if (level != null && level.roadNetwork != null &&
            level.roadNetwork.TryGetNearestPoint(new GlobalPosition(centerX, 0f, centerZ), out GlobalPosition roadPt, out _, out _))
        {
            float rdx = roadPt.x - centerX;
            float rdz = roadPt.z - centerZ;
            if (rdx * rdx + rdz * rdz <= 1800f * 1800f)
            {
                anchorX = roadPt.x;
                anchorZ = roadPt.z;
            }
        }

        for (int attempt = 0; attempt < 10; attempt++)
        {
            float angle = ((seed * 2.39996f) + attempt * 0.6283f);
            float radius = 32f + (seed % 5) * 18f + attempt * 26f;
            float tx = anchorX + Mathf.Cos(angle) * radius;
            float tz = anchorZ + Mathf.Sin(angle) * radius;
            if (PathfindingAgent.RaycastTerrain(new GlobalPosition(tx, 0f, tz), out RaycastHit hit) &&
                hit.point.y > Datum.LocalSeaY + 0.5f && hit.normal.y >= 0.55f)
            {
                pos = hit.point.ToGlobalPosition();
                return true;
            }
        }
        return false;
    }

    private WarOrderResult AdjustProductionHost(byte side, string productKey, int expectedCount, int delta) =>
        new WarOrderResult(false, "Category allocation replaces per-building production");

    private void TickFactories(float dt, float now, IReadOnlyList<Unit> sharedUnits)
    {
        if (!GameAccess.IsServer() || !model.HasGraph) return;

        EnsureMissionFactoryIntervalsCached();
        CountSceneFactoriesBySide(sharedUnits);

        var headquarters = FactionRegistry.GetAllHQs();
        if (headquarters == null) return;
        bool productionLive = FactoryOrdersEnabled();
        bool living = Living;

        foreach (FactionHQ hq in headquarters)
        {
            if (hq == null || hq.faction == null) continue;
            byte side = sideMap.SideOf(hq);
            if (side == 0) continue;

            WarEconomyModel.EnsureSideInitialized(model, side);
            WarSideState sideState = model.GetOrCreateSideState(side);
            WarSideCategoryState prod = sideState.Production;
            WarSideEconomyState econ = sideState.Economy;

            if (factoryCountScratch.TryGetValue(side, out var counts))
            {
                prod.IntactFactories = counts.Intact;
                prod.DamagedFactories = counts.Damaged;
            }
            else
            {
                int zoneFacs = CountSideFactoryZones(side);
                prod.IntactFactories = zoneFacs;
                prod.DamagedFactories = 0;
            }

            List<UnitDefinition>[] buckets;
            if (!nextCatalogScanAtBySide.TryGetValue(side, out float dueAt) || now >= dueAt || !unlockedBySide.ContainsKey(side))
            {
                nextCatalogScanAtBySide[side] = now + CatalogScanIntervalSeconds;
                buckets = ScanUnlockedUnits(side, hq);
                UpdateCategoryUnitSummaries(hq, buckets, prod);
            }
            else
            {
                buckets = unlockedBySide[side];
            }

            WarCategoryProduction.RecomputeDerivedMetrics(model, side);

            // Read-only war: the counts above still feed STR, but no cash or units reach the faction.
            if (dt > 0f && living)
            {
                float econShare = WarCategoryProduction.ComputeShare(prod, WarProductionCategory.Economy);
                float cashIn = econ.IncomePerMin * (0.35f + 0.65f * econShare) * (dt / 60f);
                if (cashIn > 0f)
                    TreasuryCredit.Add(hq, cashIn);

                if (productionLive)
                    AdvanceUnifiedArmamentProduction(side, hq, sideState, buckets, dt);
            }

            econ.Funds = hq.factionFunds;
        }
    }

    private void AdvanceUnifiedArmamentProduction(
        byte side, FactionHQ hq, WarSideState sideState, List<UnitDefinition>[] buckets, float dt)
    {
        WarSideCategoryState prod = sideState.Production;
        float effCapacity = prod.IntactFactories + prod.SyntheticCapacity;
        if (effCapacity <= 0f) return;

        float effMult = prod.IndustrialEfficiencyPct / 100f;
        int totalPts = Math.Max(1, prod.TotalPoints());
        bool isPrimeva = IsPrimevaFaction(side, hq);
        WarBrigadeCatalog.ComputeGroupDeficits(model, side, groupDeficitScratch, isPrimeva);

        for (int c = (int)WarProductionCategory.LightAir; c <= (int)WarProductionCategory.SamSupport; c++)
        {
            List<UnitDefinition> pool = buckets[c];
            if (pool.Count == 0 || prod.Points[c] <= 0) continue;

            var cat = (WarProductionCategory)c;
            bool useDeficitBias = cat == WarProductionCategory.ArmorMech || cat == WarProductionCategory.SamSupport;
            float share = prod.Points[c] / (float)totalPts;
            float catMult = WarCategoryProduction.CategoryOutputMult(model, side, cat);

            prod.Progress[c] += effCapacity * share * effMult * catMult * dt;

            int deliveries = 0;
            while (deliveries < 2)
            {
                UnitDefinition target = PickNextUnitToReplenish(hq, pool, useDeficitBias ? groupDeficitScratch : null, candidateKeyScratch, ref prod.CategoryCursors[c]);
                if (target == null) break;
                float cycleSeconds = ResolveUnitCycleSeconds(target);
                if (prod.Progress[c] < cycleSeconds) break;

                prod.Progress[c] -= cycleSeconds;
                hq.AddSupplyUnit(target, 1);
                deliveries++;
            }
        }
    }

    private static UnitDefinition PickNextUnitToReplenish(
        FactionHQ hq,
        List<UnitDefinition> pool,
        IReadOnlyDictionary<string, int> deficits,
        List<string> keyScratch,
        ref int cursor)
    {
        if (pool.Count == 0) return null;

        if (deficits != null && deficits.Count > 0)
        {
            keyScratch.Clear();
            bool hasDeficitCandidate = false;
            for (int i = 0; i < pool.Count; i++)
            {
                string key = pool[i] != null ? pool[i].jsonKey : string.Empty;
                keyScratch.Add(key);
                if (!hasDeficitCandidate && !string.IsNullOrEmpty(key) && deficits.TryGetValue(key, out int need) && need > 0)
                    hasDeficitCandidate = true;
            }
            if (hasDeficitCandidate)
            {
                int picked = WarCategoryProduction.PickDeficitBiasedIndex(keyScratch, deficits, ref cursor);
                if (picked >= 0 && picked < pool.Count)
                    return pool[picked];
            }
        }

        int start = Math.Abs(cursor) % pool.Count;
        UnitDefinition best = null;
        int lowestStock = int.MaxValue;
        int bestIndex = start;

        for (int offset = 0; offset < pool.Count; offset++)
        {
            int idx = (start + offset) % pool.Count;
            UnitDefinition def = pool[idx];
            int stock = Math.Max(0, hq.GetUnitSupply(def));
            if (stock < lowestStock)
            {
                lowestStock = stock;
                best = def;
                bestIndex = idx;
            }
        }

        cursor = (bestIndex + 1) % pool.Count;
        return best;
    }

    private float ResolveUnitCycleSeconds(UnitDefinition def)
    {
        if (def != null && !string.IsNullOrEmpty(def.jsonKey) && factoryIntervals.TryGetValue(def.jsonKey, out float authored) && authored > 0f)
            return Math.Clamp(authored, 25f, 720f);
        float val = def != null && float.IsFinite(def.value) && def.value > 0f ? def.value : 12f;
        return def is AircraftDefinition
            ? Math.Clamp(val * 4.2f, 45f, 540f)
            : Math.Clamp(val * 5.0f, 30f, 320f);
    }

    private void EnsureMissionFactoryIntervalsCached()
    {
        if (factoryIntervalsCached) return;
        if (MissionManager.CurrentMission == null || MissionManager.CurrentMission.buildings == null) return;

        factoryIntervals.Clear();
        var buildings = MissionManager.CurrentMission.buildings;
        for (int i = 0; i < buildings.Count; i++)
        {
            var saved = buildings[i];
            if (saved == null || saved.factoryOptions == null) continue;
            string key = saved.factoryOptions.productionType;
            float time = saved.factoryOptions.productionTime;
            if (!string.IsNullOrEmpty(key) && float.IsFinite(time) && time > 0f &&
                (!factoryIntervals.TryGetValue(key, out float prev) || time < prev))
                factoryIntervals[key] = time;
        }
        factoryIntervalsCached = true;
    }

    private void CountSceneFactoriesBySide(IReadOnlyList<Unit> sharedUnits)
    {
        factoryCountScratch.Clear();
        IReadOnlyList<Unit> all = sharedUnits ?? UnitRegistry.allUnits;
        if (all == null) return;

        for (int i = 0; i < all.Count; i++)
        {
            if (all[i] is not Building building || building == null || building.NetworkHQ == null) continue;
            if (WarPlantService.IsPlant(building) || !building.TryGetComponent(out Factory factory) || factory == null) continue;
            if (factory.factoryType == Factory.FactoryType.Nukes) continue;

            byte side = sideMap.SideOf(building.NetworkHQ);
            if (side == 0) continue;

            factoryCountScratch.TryGetValue(side, out var entry);
            if (building.disabled || !factory.isActiveAndEnabled)
                entry.Damaged++;
            else
                entry.Intact++;
            factoryCountScratch[side] = entry;
        }
    }

    private int CountSideFactoryZones(byte side)
    {
        int n = 0;
        for (int i = 0; i < model.Zones.Count; i++)
            if (model.Zones[i].Owner == side && model.Zones[i].Kind == WarZoneKind.Factory)
                n++;
        return n;
    }

    private List<UnitDefinition>[] ScanUnlockedUnits(byte side, FactionHQ hq)
    {
        List<UnitDefinition>[] buckets = GetOrCreateSideUnlocked(side);
        for (int i = 0; i < buckets.Length; i++)
            buckets[i].Clear();

        Encyclopedia enc = Encyclopedia.i;
        if (enc == null) return buckets;

        if (enc.aircraft != null)
        {
            for (int i = 0; i < enc.aircraft.Count; i++)
            {
                AircraftDefinition air = enc.aircraft[i];
                if (air == null || !IsUnlockedProduct(hq, air)) continue;
                string tags = air.unitName;
                if (air.aircraftParameters != null && air.aircraftParameters.verticalLanding)
                    tags += " tiltwing";
                WarProductionCategory cat = WarCategoryProduction.ClassifyUnit(
                    true,
                    air.mass > 0f ? air.mass : air.value,
                    air.jsonKey,
                    tags);
                buckets[(int)cat].Add(air);
            }
        }

        if (enc.vehicles != null)
        {
            bool isPrimeva = IsPrimevaFaction(side, hq);
            for (int i = 0; i < enc.vehicles.Count; i++)
            {
                VehicleDefinition veh = enc.vehicles[i];
                if (veh == null || !IsUnlockedProduct(hq, veh)) continue;
                if (WarBrigadeCatalog.IsExcludedVehicle(veh.jsonKey) ||
                    !WarBrigadeCatalog.BelongsToFactionFamily(side, veh.jsonKey, isPrimeva))
                    continue;
                WarProductionCategory cat = WarCategoryProduction.ClassifyUnit(
                    false,
                    veh.mass > 0f ? veh.mass : veh.value,
                    veh.jsonKey,
                    veh.vehicleType.ToString() + " " + veh.unitName);
                buckets[(int)cat].Add(veh);
            }
        }

        return buckets;
    }

    private void UpdateCategoryUnitSummaries(FactionHQ hq, List<UnitDefinition>[] buckets, WarSideCategoryState prod)
    {
        for (int c = (int)WarProductionCategory.LightAir; c <= (int)WarProductionCategory.SamSupport; c++)
        {
            List<UnitDefinition> list = buckets[c];
            int stockSum = 0;
            breakdownSb.Clear();

            for (int i = 0; i < list.Count; i++)
            {
                UnitDefinition def = list[i];
                int st = Math.Max(0, hq.GetUnitSupply(def));
                stockSum += st;
                if (i < 4)
                {
                    if (breakdownSb.Length > 0) breakdownSb.Append(", ");
                    string label = !string.IsNullOrWhiteSpace(def.code) ? def.code : ProductLabel(def);
                    breakdownSb.Append(label).Append(" (").Append(st).Append(')');
                }
            }
            if (list.Count > 4)
                breakdownSb.Append(" +").Append(list.Count - 4);

            prod.CategoryUnitCounts[c] = list.Count;
            prod.CategoryStocks[c] = stockSum;
            prod.CategoryBreakdowns[c] = breakdownSb.ToString();
        }
    }

    private static bool IsUnlockedProduct(FactionHQ hq, UnitDefinition product)
    {
        if (product == null || product.unitPrefab == null || !product.IsAllowed(MissionManager.AllowEventContent))
            return false;
        if (string.IsNullOrWhiteSpace(product.jsonKey) || product.jsonKey.Length > FactoryKeyLimit)
            return false;
        if (product is AircraftDefinition aircraft)
        {
            if (aircraft.aircraftParameters == null) return false;
            if (hq.restrictedAircraft != null && hq.restrictedAircraft.Contains(product.jsonKey)) return false;
        }
        else if (product is not VehicleDefinition)
        {
            return false;
        }

        Encyclopedia catalog = GameAccess.EncyclopediaOrNull;
        int index = ((INetworkDefinition)product).LookupIndex ?? -1;
        return catalog != null && catalog.IndexLookup != null && index >= 0 && index < catalog.IndexLookup.Count &&
               ReferenceEquals(catalog.IndexLookup[index], product);
    }

    internal bool AllowFactoryDelivery(Factory factory)
    {
        if (!GameAccess.IsServer() || !FactoryOrdersEnabled()) return true;
        if (factory != null && factory.factoryType != Factory.FactoryType.Nukes)
            return false;
        return true;
    }

    private static string ProductLabel(UnitDefinition product) =>
        !string.IsNullOrWhiteSpace(product.unitName) ? product.unitName :
        !string.IsNullOrWhiteSpace(product.code) ? product.code : product.jsonKey;
}

[HarmonyPatch]
internal static class WarProductionCyclePatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.FactoryProduce;
    private static bool Prepare() => TargetMethod() != null;

    // Fail closed on allocation if the native scheduler cannot be gated on this game build.
    internal static bool Installed()
    {
        if (!Prepare()) return false;
        var info = Harmony.GetPatchInfo(TargetMethod());
        if (info == null) return false;
        foreach (var prefix in info.Prefixes)
            if (prefix.PatchMethod?.DeclaringType == typeof(WarProductionCyclePatch)) return true;
        return false;
    }

    private static bool Prefix(Factory __instance)
    {
        try
        {
            WarSpineService service = WarSpineService.Active;
            return service == null || __instance == null || !__instance.IsServer || service.AllowFactoryDelivery(__instance);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Theater.FactoryCycle", e);
            return true;
        }
    }
}
