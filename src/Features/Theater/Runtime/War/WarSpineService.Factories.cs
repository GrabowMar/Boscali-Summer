using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using NuclearOption.SavedMission;
using RoadPathfinding;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain.War;

namespace BoscaliSummer.Features.Theater.Runtime.War;

internal sealed partial class WarSpineService
{
    private const int FactoryKeyLimit = 128;
    private const float CatalogScanIntervalSeconds = 4.0f;
    private const int RoadSpots = 40;
    private const float RoadSpacingM = 16f;
    private const float RoadShoulderM = 8f;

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
    /// <summary>Living vehicles in battle groups, by the last look at them and by the one before.</summary>
    private HashSet<int> ownedPids = new HashSet<int>(256), lastOwnedPids = new HashSet<int>(256);
    private readonly List<Stray> strays = new List<Stray>(256);
    private readonly List<GroundVehicle> strayVehicles = new List<GroundVehicle>(256);
    private readonly Dictionary<int, float> straySince = new Dictionary<int, float>(256);
    private readonly List<int> clusterScratch = new List<int>(16);
    private readonly List<string> clusterKeyScratch = new List<string>(16);
    private readonly int[] sideGroups = new int[MaxTrackedSides], sideVehicles = new int[MaxTrackedSides];
    private readonly float[] nextPacketAt = new float[MaxTrackedSides], nextDeployAt = new float[MaxTrackedSides];
    /// <summary>Since when the stock of a side covers a whole group; 0 when it does not.</summary>
    private readonly float[] stockSince = new float[MaxTrackedSides];
    /// <summary>Vehicles that are paid for and not on the map yet.</summary>
    private readonly Queue<(BattleGroup Group, VehicleDefinition Def, FactionHQ Hq, float X, float Z, int Seed)> spawnQueue =
        new Queue<(BattleGroup Group, VehicleDefinition Def, FactionHQ Hq, float X, float Z, int Seed)>(32);
    private float nextStrayAdoptAt;
    private float loadGroupRebindUntil;
    private int groupVehicleSerial = 1;
    private NuclearOption.SavedMission.Mission stockScaledFor;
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
        ownedPids.Clear();
        lastOwnedPids.Clear();
        strays.Clear();
        strayVehicles.Clear();
        straySince.Clear();
        clusterKeyScratch.Clear();
        Array.Clear(nextPacketAt, 0, MaxTrackedSides);
        Array.Clear(nextDeployAt, 0, MaxTrackedSides);
        Array.Clear(stockSince, 0, MaxTrackedSides);
        spawnQueue.Clear();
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

        if (!TryFindGroupSpawnPosition(resolvedDefs[0].Def, spawnZone.X, spawnZone.Z, 0, 0, out _, out _))
            return new WarOrderResult(false, $"No clear terrain around {spawnZone.Name} to deploy {defTemplate.Label}");

        // Commit stockpile & emergency funds debit.
        for (int i = 0; i < resolvedDefs.Count; i++)
        {
            if (resolvedDefs[i].FromStock > 0)
                hq.ModifyUnitSupply(resolvedDefs[i].Def, -resolvedDefs[i].FromStock);
        }
        if (rushCostTotal > 0f)
            hq.AddFunds(-rushCostTotal);

        int groupId = model.AllocateGroupId();
        string groupName = model.NewGroupName(side, template);

        Front assignedFront = assignFrontId > 0 ? WarOrders.FindSideFront(model, side, assignFrontId) : null;
        WarGroupMission mission = assignedFront != null
            ? (assignedFront.IsFallbackLine ? WarGroupMission.Fallback : WarGroupMission.Frontline)
            : defTemplate.DefaultMission;
        if (mission == WarGroupMission.Frontline && assignedFront == null)
            mission = WarGroupMission.Reserve;

        int frontSlotIndex = assignedFront != null ? model.AssignStickyFrontSlot(assignedFront.Id, side, groupId) : -1;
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
            aliveCount: 0,
            maxCount: totalUnits,
            x: spawnZone.X,
            z: spawnZone.Z,
            headingDeg: 0f,
            leaderUnitId: 0,
            isAutoAdopted: false,
            isSettledHold: false,
            spottedByMask: 0,
            unitIds: Array.Empty<int>())
        {
            PendingSpawns = totalUnits,
        };
        model.UpsertGroup(group, topologyChange: assignedFront != null);

        int seed = groupId * 17;
        for (int i = 0; i < resolvedDefs.Count; i++)
            for (int k = 0; k < resolvedDefs[i].Count; k++)
                spawnQueue.Enqueue((group, resolvedDefs[i].Def, hq, spawnZone.X, spawnZone.Z, seed++));

        string costNote = rushCostTotal > 0f ? $" (Rush ${rushCostTotal:0.0}M)" : " (from stockpile)";
        return new WarOrderResult(true, $"Deploying {groupName} ({totalUnits} vehicles) at {spawnZone.Name}{costNote}");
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

    /// <summary>Puts at most one ordered vehicle on the map per frame.</summary>
    private void StepSpawnQueue()
    {
        if (spawnQueue.Count > 0) PlaceOrderedVehicle();
    }

    /// <summary>Puts all of them on the map at once: a save knows only what stands there.</summary>
    internal void FlushSpawnQueue()
    {
        while (spawnQueue.Count > 0) PlaceOrderedVehicle();
    }

    /// <summary>Goes back to stock when its group is gone or there is no room.</summary>
    private void PlaceOrderedVehicle()
    {
        (BattleGroup g, VehicleDefinition def, FactionHQ hq, float x, float z, int seed) = spawnQueue.Dequeue();
        if (--g.PendingSpawns == 0) model.MarkCountersDirty(); // not for each vehicle: an open STR panel redraws every time
        if (hq == null) return;
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner != null && spawner.IsServer && ReferenceEquals(model.FindGroup(g.Id), g) &&
            TryFindGroupSpawnPosition(def, x, z, seed, g.UnitIds.Length, out GlobalPosition pos, out Quaternion facing))
        {
            GroundVehicle gv = spawner.SpawnVehicle(
                def.unitPrefab, pos, facing, Vector3.zero, hq, $"{g.Name} #{++groupVehicleSerial}", 1f, false, null);
            if (gv != null && gv.persistentID.IsValid)
            {
                AddToGroup(g, (int)gv.persistentID.Id);
                return;
            }
        }
        hq.ModifyUnitSupply(def, 1);
    }

    private void AddToGroup(BattleGroup g, int pid)
    {
        var grown = new int[g.UnitIds.Length + 1];
        Array.Copy(g.UnitIds, grown, g.UnitIds.Length);
        grown[g.UnitIds.Length] = pid;
        g.UnitIds = grown;
        g.AliveCount++;
        g.MaxCount = Math.Max(g.MaxCount, grown.Length);
        g.EmptySinceGameTime = -1f;
        if (g.LeaderUnitId == 0) g.LeaderUnitId = pid;
        ownedPids.Add(pid);
        straySince.Remove(pid);
    }

    private void TickGroupLifecycle(float now, IReadOnlyList<Unit> sharedUnits)
    {
        if (!GameAccess.IsServer() || !model.HasGraph) return;

        ScaleStockToArmySize();
        if (nextStrayAdoptAt == 0f && loadGroupRebindUntil > 0f)
        {
            // A save has just brought its groups back: let go of the vehicles that had formed new ones before that.
            for (int i = model.Groups.Count - 1; i >= 0; i--)
                if (model.Groups[i].IsAutoAdopted && !model.Groups[i].Restored) model.RemoveGroup(model.Groups[i].Id);
        }

        liveUnitByPidScratch.Clear();
        (ownedPids, lastOwnedPids) = (lastOwnedPids, ownedPids);
        ownedPids.Clear();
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
        bool steered = steerer != null && steerer.SteeringEnabled;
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
                    ownedPids.Add(pid);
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
                }
            }

            if (alive == 0 && g.PendingSpawns == 0)
            {
                if (g.Restored && now <= loadGroupRebindUntil)
                {
                    g.EmptySinceGameTime = -1f;
                }
                else if (g.IsAutoAdopted)
                {
                    model.RemoveGroup(g.Id);
                    continue;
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
            if (alive > 0 && !steered) // else the steerer says where the group is: without those still on their way to it
            {
                g.X = sumX / alive;
                g.Z = sumZ / alive;
            }

            if (model.StandsAtPosts(g)) g.MaxCount = Math.Max(1, alive); // nobody takes the place of a base defence
            else if (model.LeftPosts(g)) ReleasePosts(g);
            if (g.PendingSpawns == 0) UpdateGroupNeededKeys(g);
        }

        if (anyGroupCountChanged)
            model.MarkCountersDirty();

        foreach (int pid in lastOwnedPids)
            if (!ownedPids.Contains(pid) && liveUnitByPidScratch.TryGetValue(pid, out Unit u) && u is GroundVehicle gv)
                LetGo(gv);

        // 2. Reinforce the neediest Battle Group of each side from its vehicle stockpile.
        SendPackets(now);

        // 3. Periodically bring stray vehicles into Battle Groups, join up remnants and raise new groups from stock.
        if (now >= nextStrayAdoptAt && all != null)
        {
            nextStrayAdoptAt = now + 6f;
            AdoptStrays(all, now);
            MergeRemnants();
            DeployFromStock(now);
        }
    }

    /// <summary>Once per mission, right after its stock is loaded; a save holds what was left of it. Not in the mission file: the
    /// built missions are kept until the game closes, and would keep the size with them.</summary>
    private void ScaleStockToArmySize()
    {
        if (MissionManager.CurrentMission == null || ReferenceEquals(MissionManager.CurrentMission, stockScaledFor)) return;
        stockScaledFor = MissionManager.CurrentMission;
        float extra = TheaterOpsSettings.ArmySize - 1f;
        var headquarters = FactionRegistry.GetAllHQs();
        if (extra == 0f || headquarters == null || BattleSaves.IsSave(MissionManager.CurrentMission)) return;
        foreach (FactionHQ hq in headquarters)
        {
            if (hq == null) continue;
            foreach (KeyValuePair<VehicleDefinition, FactionHQ.RuntimeSupply> stock in
                new List<KeyValuePair<VehicleDefinition, FactionHQ.RuntimeSupply>>(hq.VehicleSupply))
                hq.ModifyUnitSupply(stock.Key, Mathf.RoundToInt(stock.Value.Count * extra));
        }
    }

    /// <summary>The mission put it on hold to guard this place. Its scripted columns are on hold too, but have a way to go.</summary>
    private static bool IsMissionPost(GroundVehicle gv) =>
        gv.GetHoldPosition() && gv.SavedUnit is SavedVehicle { holdPosition: true } saved &&
        (saved.waypoints == null || saved.waypoints.Count == 0);

    /// <summary>A garrison that has a new task or has lost its town: from now on it gets replacements, and its vehicles
    /// are not taken for base defences again, wherever they halt.</summary>
    private void ReleasePosts(BattleGroup g)
    {
        g.MaxCount = Math.Max(g.AliveCount, WarBrigadeCatalog.GetGroupTotalUnitCount(
            g.Template, g.Side, IsPrimevaFaction(g.Side, FindHqForSide(g.Side))));
        for (int i = 0; i < g.UnitIds.Length; i++)
            if (liveUnitByPidScratch.TryGetValue(g.UnitIds[i], out Unit u) && u.SavedUnit is SavedVehicle saved)
                saved.holdPosition = false;
    }

    /// <summary>The steerer puts vehicles in place on hold. One that leaves its group has to be able to drive again.</summary>
    private static void LetGo(GroundVehicle gv)
    {
        if (gv.GetHoldPosition() && !gv.GetHoldOrderedByPlayer() && !IsMissionPost(gv))
            GroundControlBridge.TryWakeUnit(gv.persistentID, clearHoldPosition: true);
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
        bool same = candidateKeyScratch.Count == g.NeededVehicleKeys.Length;
        for (int i = 0; i < candidateKeyScratch.Count && same; i++)
            same = ReferenceEquals(candidateKeyScratch[i], g.NeededVehicleKeys[i]);
        if (!same) g.NeededVehicleKeys = candidateKeyScratch.ToArray();
    }

    /// <summary>Sends each side's neediest group a few vehicles at once, out of the stock and by way of the nearest own town.</summary>
    private void SendPackets(float now)
    {
        for (byte side = 1; side < MaxTrackedSides; side++)
        {
            if (now < nextPacketAt[side]) continue;
            FactionHQ hq = null;
            BattleGroup neediest = null;
            Zone from = null;
            for (int i = 0; i < model.Groups.Count; i++)
            {
                BattleGroup g = model.Groups[i];
                if (g.Side != side || !GroupLifecycle.WantsPacket(g) ||
                    (neediest != null && !GroupLifecycle.GoesFirst(g, neediest, generalAi.IsPlayerSeated(side)))) continue;
                if (hq == null) hq = FindHqForSide(side);
                if (hq == null) break;
                Zone town = OwnZoneWithin(side, g.X, g.Z, GroupLifecycle.PacketReachM, quiet: true);
                if (town == null || !AnyNeededInStock(g, hq)) continue;
                neediest = g;
                from = town;
            }
            if (neediest == null) continue;

            nextPacketAt[side] = now + GroupLifecycle.PacketEveryS;
            string[] keys = neediest.NeededVehicleKeys;
            int room = Math.Min(GroupLifecycle.PacketSize, WarRules.MaxVehiclesPerGroup - neediest.UnitIds.Length);
            for (int k = 0; k < keys.Length && neediest.PendingSpawns < room; k++)
            {
                VehicleDefinition def = StockedVehicle(keys[k], hq);
                if (def == null) continue;
                hq.ModifyUnitSupply(def, -1);
                spawnQueue.Enqueue((neediest, def, hq, from.X, from.Z, neediest.Id * 31 + neediest.UnitIds.Length + neediest.PendingSpawns));
                neediest.PendingSpawns++;
            }
        }
    }

    private static bool AnyNeededInStock(BattleGroup g, FactionHQ hq)
    {
        string[] keys = g.NeededVehicleKeys;
        for (int k = 0; k < keys.Length; k++)
            if ((k == 0 || !ReferenceEquals(keys[k], keys[k - 1])) && StockedVehicle(keys[k], hq) != null) return true;
        return false;
    }

    private static VehicleDefinition StockedVehicle(string key, FactionHQ hq)
    {
        VehicleDefinition def = FindVehicleDefByKey(key);
        return def != null && !def.disabled && def.unitPrefab != null && hq.GetUnitSupply(def) > 0 ? def : null;
    }

    private void AdoptStrays(IReadOnlyList<Unit> allUnits, float now)
    {
        strays.Clear();
        strayVehicles.Clear();
        Array.Clear(sideVehicles, 0, MaxTrackedSides);
        for (int i = 0; i < allUnits.Count; i++)
        {
            if (allUnits[i] is not GroundVehicle gv || gv == null || gv.disabled || gv.NetworkHQ == null) continue;
            byte side = sideMap.SideOf(gv.NetworkHQ);
            if (side == 0 || side >= MaxTrackedSides) continue;
            sideVehicles[side]++;
            if (gv.UnitCommand == null || !gv.persistentID.IsValid || gv.IsSlung()) continue;
            if (UnitControlState.IsUnitPossessed(gv.persistentID)) continue;
            if (ownedPids.Contains((int)gv.persistentID.Id)) continue;
            if (supplyLogistics.IsConvoyVehicle(gv.GetInstanceID())) continue;
            if (generalTransit.IsGeneralUnit(gv) || SupportFrontState.IsOpsUnit(gv)) continue;
            if (gv.definition != null && WarBrigadeCatalog.IsExcludedVehicle(gv.definition.jsonKey)) continue;
            GlobalPosition pos = gv.GlobalPosition();
            if (!float.IsFinite(pos.x) || !float.IsFinite(pos.z)) continue;

            int post = 0;
            if (IsMissionPost(gv))
            {
                Zone town = OwnZoneWithin(side, pos.x, pos.z, GroupLifecycle.PostToTownM);
                if (town == null) continue;
                post = town.Id;
            }
            // Anything else on hold belongs to a player or to another system, such as event units.
            else if (gv.GetHoldPosition() && gv.SavedUnit is not SavedVehicle { holdPosition: true }) continue;
            strays.Add(new Stray { X = pos.x, Z = pos.z, Side = side, Post = post });
            strayVehicles.Add(gv);
        }

        Array.Clear(sideGroups, 0, MaxTrackedSides);
        for (int i = 0; i < model.Groups.Count; i++)
            if (model.Groups[i].Side < MaxTrackedSides) sideGroups[model.Groups[i].Side]++;

        // 1. Join a Battle Group close by. After a load, the groups of the save take back what stood around them.
        bool anyJoined = false;
        for (int i = 0; i < strays.Count; i++)
            if (strays[i].Post == 0) anyJoined |= TryJoinGroup(i, GroupLifecycle.JoinM, now);

        // 2. Form new Battle Groups. Base defences form garrisons that stay at their posts.
        for (int seed = 0; seed < strays.Count; seed++)
        {
            Stray first = strays[seed];
            if (first.Taken || sideGroups[first.Side] >= WarRules.MaxGroupsPerSide) continue;
            GroupLifecycle.Cluster(strays, seed, clusterScratch);
            if (clusterScratch.Count < (sideGroups[first.Side] == 0 && first.Post == 0 ? 2 : WarRules.MinAutoAdoptClusterSize)) continue;

            var ids = new int[clusterScratch.Count];
            float x = 0f, z = 0f;
            clusterKeyScratch.Clear();
            for (int k = 0; k < ids.Length; k++)
            {
                Stray s = strays[clusterScratch[k]];
                GroundVehicle gv = strayVehicles[clusterScratch[k]];
                ids[k] = (int)gv.persistentID.Id;
                x += s.X / ids.Length;
                z += s.Z / ids.Length;
                if (gv.definition != null) clusterKeyScratch.Add(gv.definition.jsonKey);
            }
            int zoneId = first.Post != 0 ? first.Post : FindNearestFriendlyZoneId(first.Side, x, z);
            WarGroupTemplate template = WarBrigadeCatalog.ClassifyGroupTemplateFromKeys(clusterKeyScratch);
            if (model.AutoAdoptCluster(first.Side, ids, x, z, zoneId, template, atPosts: first.Post != 0) == null) continue;
            sideGroups[first.Side]++;
            for (int k = 0; k < ids.Length; k++)
            {
                Take(clusterScratch[k]);
                ownedPids.Add(ids[k]);
                straySince.Remove(ids[k]);
            }
        }

        // 3. Who has been alone for long joins a group further away.
        for (int i = 0; i < strays.Count; i++)
        {
            if (strays[i].Taken || strays[i].Post != 0) continue;
            int pid = (int)strayVehicles[i].persistentID.Id;
            if (!straySince.TryGetValue(pid, out float since)) straySince[pid] = now;
            else if (now - since > GroupLifecycle.LoneStrayS) anyJoined |= TryJoinGroup(i, GroupLifecycle.LoneStrayReachM, now);
        }

        if (anyJoined)
        {
            model.SyncGroupLinksToFronts();
            model.MarkCountersDirty();
        }
    }

    private bool TryJoinGroup(int stray, float reachM, float now)
    {
        Stray s = strays[stray];
        int upTo = sideGroups[s.Side] >= WarRules.MaxGroupsPerSide ? WarRules.MaxVehiclesPerGroup : GroupLifecycle.JoinUpTo;
        BattleGroup g = GroupLifecycle.NearestWithRoom(model, s.Side, s.X, s.Z, reachM, upTo, rebinding: now <= loadGroupRebindUntil);
        if (g == null) return false;
        AddToGroup(g, (int)strayVehicles[stray].persistentID.Id);
        Take(stray);
        return true;
    }

    private void Take(int stray)
    {
        Stray s = strays[stray];
        s.Taken = true;
        strays[stray] = s;
    }

    /// <summary>Two worn-down groups of a side that stand close together go on as one.</summary>
    private void MergeRemnants()
    {
        for (byte side = 1; side < MaxTrackedSides; side++)
        {
            if (!GroupLifecycle.FindRemnants(model, side, generalAi.IsPlayerSeated(side), out BattleGroup into, out BattleGroup from)) continue;
            for (int i = 0; i < from.UnitIds.Length; i++) // on hold, they would count as base defences in their new group
                if (liveUnitByPidScratch.TryGetValue(from.UnitIds[i], out Unit u) && u is GroundVehicle gv) LetGo(gv);
            GroupLifecycle.Merge(model, into, from);
        }
    }

    /// <summary>A side without a player in command raises a group behind its neediest front when the stock has covered one for a while.</summary>
    private void DeployFromStock(float now)
    {
        for (byte side = 1; side < MaxTrackedSides; side++)
        {
            Front front = generalAi.IsPlayerSeated(side) ? null : GroupLifecycle.NeediestFront(model, side);
            FactionHQ hq = front != null ? FindHqForSide(side) : null;
            WarGroupTemplate? next = hq != null ? GroupLifecycle.NextTemplate(model, side, TemplatesInStock(side, hq)) : null;
            if (next == null) stockSince[side] = 0f;
            else if (stockSince[side] == 0f) stockSince[side] = now;
            if (next == null || now - stockSince[side] < GroupLifecycle.StockReadyS || now < nextDeployAt[side]) continue;

            int size = WarBrigadeCatalog.GetGroupTotalUnitCount(next.Value, side, IsPrimevaFaction(side, hq));
            if (sideGroups[side] >= WarRules.MaxGroupsPerSide ||
                sideVehicles[side] + size > GroupLifecycle.VehiclesPerSide * TheaterOpsSettings.ArmySize) continue;
            nextDeployAt[side] = now + GroupLifecycle.DeployEveryS;
            WarOrderResult result = DeployGroupHost(
                side, next.Value, GroupLifecycle.RearZone(model, front), assignFrontId: 0, allowEmergencyBuy: false);
            if (result.Accepted)
            {
                BattleGroup raised = model.Groups[model.Groups.Count - 1];
                // Air defence too waits for the general to give it a place; on a front it would count as part of the attack there.
                raised.Mission = WarGroupMission.Reserve;
                raised.IsAutoAdopted = true;
            }
            logger?.LogInfo("[War] " + result.CausalSentence);
        }
    }

    /// <summary>The kinds of group, a bit for each, that the stock covers in full.</summary>
    private int TemplatesInStock(byte side, FactionHQ hq)
    {
        bool isPrimeva = IsPrimevaFaction(side, hq);
        int covered = 0;
        for (int t = 0; t < WarBrigadeCatalog.GroupTemplateCount; t++)
        {
            WarBrigadeSlotDef[] slots = WarBrigadeCatalog.GetGroupSlots((WarGroupTemplate)t, side, isPrimeva);
            bool all = true;
            for (int i = 0; i < slots.Length && all; i++)
            {
                VehicleDefinition def = ResolveGroupVehicleDef(slots[i], (WarGroupTemplate)t, side, isPrimeva);
                all = def == null || hq.GetUnitSupply(def) >= slots[i].Count;
            }
            if (all) covered |= 1 << t;
        }
        return covered;
    }

    /// <summary>The nearest own town within reach; <paramref name="quiet"/> leaves out those the enemy is at.</summary>
    private Zone OwnZoneWithin(byte side, float x, float z, float reachM, bool quiet = false)
    {
        Zone nearest = null;
        float best = reachM * reachM;
        for (int i = 0; i < model.Zones.Count; i++)
        {
            Zone zone = model.Zones[i];
            float dx = zone.X - x, dz = zone.Z - z, d2 = dx * dx + dz * dz;
            if (zone.Owner != side || d2 > best) continue;
            if (quiet && (zone.CandidateOwner != 0 || KnownEnemyPower(side, zone.X, zone.Z, GroupLifecycle.QuietM) > 0f)) continue;
            best = d2;
            nearest = zone;
        }
        return nearest;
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

    /// <summary>
    /// The first clear spot on the shoulders of the road nearest to the centre, where a group forms up nose to tail;
    /// then a clear one around that place, or else a dry one.
    /// </summary>
    private static bool TryFindGroupSpawnPosition(
        VehicleDefinition def, float centerX, float centerZ, int seed, int placed, out GlobalPosition pos, out Quaternion facing)
    {
        pos = default;
        facing = Quaternion.identity;
        if (!float.IsFinite(centerX) || !float.IsFinite(centerZ)) return false;

        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        float anchorX = centerX;
        float anchorZ = centerZ;
        if (level != null && level.roadNetwork != null &&
            level.roadNetwork.TryGetNearestPoint(new GlobalPosition(centerX, 0f, centerZ), out GlobalPosition roadPt, out _, out Road road))
        {
            float rdx = roadPt.x - centerX;
            float rdz = roadPt.z - centerZ;
            if (rdx * rdx + rdz * rdz <= 1800f * 1800f)
            {
                anchorX = roadPt.x;
                anchorZ = roadPt.z;
                int from = road.points.IndexOf(roadPt);
                for (int spot = placed; spot < placed + RoadSpots; spot++)
                {
                    bool back = (spot & 2) != 0;
                    if (!TryAlongRoad(road, from, (8f + spot / 4 * RoadSpacingM) * (back ? -1f : 1f), out Vector3 at, out Vector3 along)) continue;
                    if (back) along = -along;
                    Vector3 side = new Vector3(along.z, 0f, -along.x) * (RoadShoulderM + 0.5f * def.width);
                    if (!GroundPlacement.TryStand(def, (spot & 1) == 0 ? at + side : at - side, along, out Vector3 free, out facing)) continue;
                    pos = free.ToGlobalPosition();
                    return true;
                }
            }
        }

        bool dry = false;
        for (int attempt = 0; attempt < 10; attempt++)
        {
            float angle = ((seed * 2.39996f) + attempt * 0.6283f);
            float radius = 32f + (seed % 5) * 18f + attempt * 26f;
            float tx = anchorX + Mathf.Cos(angle) * radius;
            float tz = anchorZ + Mathf.Sin(angle) * radius;
            if (!PathfindingAgent.RaycastTerrain(new GlobalPosition(tx, 0f, tz), out RaycastHit hit) ||
                hit.point.y <= Datum.LocalSeaY + 0.5f || hit.normal.y < 0.55f) continue;
            if (GroundPlacement.TryStand(def, hit.point, Vector3.forward, out Vector3 clear, out facing))
            {
                pos = clear.ToGlobalPosition();
                return true;
            }
            if (!dry) pos = (hit.point + Vector3.up * (def.spawnOffset.y + 0.2f)).ToGlobalPosition();
            dry = true;
        }
        facing = Quaternion.identity; // the last try leaves its slope behind
        return dry;
    }

    /// <summary>
    /// The place this many metres along a road from one of its points, negative = the other way, straight on at junctions;
    /// false where there is no way on.
    /// </summary>
    private static bool TryAlongRoad(Road road, int from, float metres, out Vector3 at, out Vector3 along)
    {
        int step = metres < 0f ? -1 : 1;
        metres = Mathf.Abs(metres);
        at = along = default;
        for (int roads = 0; roads < 8; roads++)
        {
            for (int i = from; i + step >= 0 && i + step < road.points.Count; i += step)
            {
                at = road.points[i].ToLocalPosition();
                Vector3 leg = road.points[i + step] - road.points[i];
                leg.y = 0f;
                float length = leg.magnitude;
                if (length < 0.1f) continue;
                along = leg / length;
                if (metres <= length)
                {
                    at += along * metres;
                    return true;
                }
                metres -= length;
            }

            Node end = step > 0 ? road.endNode : road.startNode;
            if (end == null) return false;
            Road next = null;
            float straightest = 0.3f;
            foreach (Road way in end.connectionsLookup.Keys)
            {
                int count = way.points.Count;
                if (way == road || count < 2) continue;
                Vector3 leg = way.startNode == end ? way.points[1] - way.points[0] : way.points[count - 2] - way.points[count - 1];
                leg.y = 0f;
                float straight = Vector3.Dot(leg.normalized, along);
                if (straight <= straightest) continue;
                straightest = straight;
                next = way;
            }
            if (next == null) return false;
            from = next.startNode == end ? 0 : next.points.Count - 1;
            step = from == 0 ? 1 : -1;
            road = next;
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

            factoryCountScratch.TryGetValue(side, out var counts);
            WarCategoryProduction.CountFactories(prod, counts.Intact, counts.Damaged, CountSideFactoryZones(side));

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
                float cashIn = econ.IncomePerMin * (dt / 60f);
                if (cashIn > 0f)
                    TreasuryCredit.Add(hq, cashIn);

                if (productionLive)
                    AdvanceUnifiedArmamentProduction(side, hq, sideState, buckets, dt);
            }

            econ.Funds = hq.factionFunds;
            if (!living) econ.IncomePerMin = econ.UpkeepPerMin = econ.NetCashflowPerMin = 0f;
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
        // What is already in stock covers part of the gap: build only the rest.
        for (int c = (int)WarProductionCategory.ArmorMech; c <= (int)WarProductionCategory.SamSupport; c++)
            foreach (UnitDefinition def in buckets[c])
                if (!string.IsNullOrEmpty(def.jsonKey) && groupDeficitScratch.TryGetValue(def.jsonKey, out int need))
                    groupDeficitScratch[def.jsonKey] = need - hq.GetUnitSupply(def);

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
                if (!string.IsNullOrEmpty(target.jsonKey) && groupDeficitScratch.TryGetValue(target.jsonKey, out int missing))
                    groupDeficitScratch[target.jsonKey] = missing - 1;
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
            if (aircraft.aircraftParameters == null || AircraftCapabilityState.PlayersOnly(aircraft)) return false;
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
