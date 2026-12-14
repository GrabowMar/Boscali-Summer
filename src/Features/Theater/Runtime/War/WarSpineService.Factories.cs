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
    private readonly HashSet<int> idleFactories = new();
    private readonly Dictionary<string, float> factoryIntervals = new(StringComparer.Ordinal);
    private readonly Dictionary<(byte Side, string Key), float> extraProducts = new();
    private readonly Dictionary<byte, (int Intact, int Damaged)> factoryCountScratch = new(8);
    private readonly List<UnitDefinition>[] unlockedByCategory =
    {
        new List<UnitDefinition>(1),
        new List<UnitDefinition>(1),
        new List<UnitDefinition>(24),
        new List<UnitDefinition>(24),
        new List<UnitDefinition>(32),
        new List<UnitDefinition>(32),
    };
    private readonly StringBuilder breakdownSb = new StringBuilder(128);
    private readonly Dictionary<string, int> brigadeDeficitScratch = new Dictionary<string, int>(16, StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> stockByKeyScratch = new Dictionary<string, int>(32, StringComparer.OrdinalIgnoreCase);
    private readonly List<string> candidateKeyScratch = new List<string>(32);
    private readonly Dictionary<int, Unit> liveUnitByPidScratch = new Dictionary<int, Unit>(256);
    private readonly HashSet<int> ownedBrigadePidScratch = new HashSet<int>();
    private readonly Dictionary<byte, List<GroundVehicle>> strayBySideScratch = new Dictionary<byte, List<GroundVehicle>>(4);
    private readonly Dictionary<byte, float> nextTrickleReinforceAt = new Dictionary<byte, float>(4);
    private float nextStrayAdoptAt;
    private int brigadeVehicleSerial = 1;
    private bool? hasProductionGate;

    private bool FactoryOrdersEnabled() =>
        IsAvailable() && MissionManager.CurrentMission != null && (hasProductionGate ??= WarProductionCyclePatch.Installed()) &&
        (!MissionState.TryReadDashboard(out MissionDashboardStatus mode) ||
            (mode.Name != "FUZZBALL" && mode.Name != "HEAVYWEIGHT"));

    private void ResetFactories()
    {
        idleFactories.Clear();
        factoryIntervals.Clear();
        extraProducts.Clear();
        factoryCountScratch.Clear();
        for (int i = 0; i < unlockedByCategory.Length; i++)
            unlockedByCategory[i].Clear();
        brigadeDeficitScratch.Clear();
        stockByKeyScratch.Clear();
        candidateKeyScratch.Clear();
        liveUnitByPidScratch.Clear();
        ownedBrigadePidScratch.Clear();
        strayBySideScratch.Clear();
        nextTrickleReinforceAt.Clear();
        nextStrayAdoptAt = 0f;
        brigadeVehicleSerial = 1;
        hasProductionGate = null;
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
                        var def = cg.Constituents[k]?.Type;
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
        ScanUnlockedUnits(hq);
        WarBrigadeCatalog.ComputeBrigadeDeficits(model, side, brigadeDeficitScratch, isPrimeva);

        var rows = new List<WarStockpileUnitView>(48);
        for (int c = (int)WarProductionCategory.LightAir; c <= (int)WarProductionCategory.SamSupport; c++)
        {
            List<UnitDefinition> list = unlockedByCategory[c];
            var cat = (WarProductionCategory)c;
            for (int i = 0; i < list.Count; i++)
            {
                UnitDefinition def = list[i];
                if (def == null) continue;
                int stock = Math.Max(0, hq.GetUnitSupply(def));
                brigadeDeficitScratch.TryGetValue(def.jsonKey, out int deficit);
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

        // Replace baseline catalog emergency cost with exact live VehicleDefinition rush cost so UI & debit match.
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
                VehicleDefinition def = ResolveBrigadeVehicleDef(slots[s], st.Template, side, isPrimeva);
                exactCost += need * (def != null ? ComputeEmergencyUnitCost(def) : 10f);
            }
            statuses[t] = new WarBrigadeTemplateStatusView(
                st.Template, st.Label, false, exactCost, st.MissingSummary, st.CompositionSummary, st.UnitCount);
        }
        return statuses;
    }

    internal WarOrderResult DeployBrigadeHost(
        byte side, WarBrigadeTemplate template, int spawnZoneId, int assignFrontId, bool allowEmergencyBuy)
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

        bool isPrimeva = IsPrimevaFaction(side, hq);
        WarBrigadeTemplateDef defTemplate = WarBrigadeCatalog.GetTemplate(template);
        WarBrigadeSlotDef[] slots = WarBrigadeCatalog.GetSlots(template, side, isPrimeva);

        var resolvedDefs = new List<(VehicleDefinition Def, int Count, int FromStock, int RushBuy)>(slots.Length);
        var tempDebit = new Dictionary<VehicleDefinition, int>(slots.Length);
        float rushCostTotal = 0f;
        int totalMissing = 0;
        int totalUnits = 0;

        for (int i = 0; i < slots.Length; i++)
        {
            VehicleDefinition vehDef = ResolveBrigadeVehicleDef(slots[i], template, side, isPrimeva);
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
            return new WarOrderResult(false, $"Insufficient stockpile ({totalMissing} vehicles short) — use Rush Buy or wait for production");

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

        // Compute brigade name & destination orientation.
        int sideCount = 0;
        for (int i = 0; i < model.Brigades.Count; i++)
            if (model.Brigades[i].Side == side) sideCount++;
        int brigadeId = model.AllocateBrigadeId();
        string brigadeName = WarBrigadeCatalog.BuildDefaultBrigadeName(template, sideCount + 1);

        var spawnedPids = new List<int>(totalUnits);
        float sumX = 0f, sumZ = 0f;
        int slotIdx = 0;

        for (int i = 0; i < resolvedDefs.Count; i++)
        {
            var entry = resolvedDefs[i];
            for (int k = 0; k < entry.Count; k++)
            {
                if (!TryFindBrigadeSpawnPosition(spawnZone.X, spawnZone.Z, brigadeId * 17 + slotIdx, out GlobalPosition spawnPos))
                {
                    slotIdx++;
                    continue;
                }
                string unitName = $"{brigadeName} #{++brigadeVehicleSerial}";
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
            // Refund debit if terrain completely blocked spawning.
            for (int i = 0; i < resolvedDefs.Count; i++)
                if (resolvedDefs[i].FromStock > 0) hq.ModifyUnitSupply(resolvedDefs[i].Def, resolvedDefs[i].FromStock);
            if (rushCostTotal > 0f) hq.AddFunds(rushCostTotal);
            return new WarOrderResult(false, $"No clear terrain around {spawnZone.Name} to deploy {defTemplate.Label}");
        }

        WarBrigadeMission mission = assignFrontId != 0
            ? WarBrigadeMission.Frontline
            : defTemplate.DefaultMission;
        float cx = sumX / spawnedPids.Count;
        float cz = sumZ / spawnedPids.Count;

        var brigade = new Brigade(
            brigadeId,
            side,
            brigadeName,
            template,
            frontId: assignFrontId,
            targetZoneId: spawnZoneId,
            targetLinkId: 0,
            mission: mission,
            stance: WarBrigadeStance.Balanced,
            readiness: 1f,
            aliveCount: spawnedPids.Count,
            maxCount: totalUnits,
            x: cx,
            z: cz,
            isAutoAdopted: false,
            unitIds: spawnedPids.ToArray());
        model.UpsertBrigade(brigade);

        string costNote = rushCostTotal > 0f ? $" (Rush ${rushCostTotal:0.0}M)" : " (from stockpile)";
        return new WarOrderResult(true, $"Deployed {brigadeName} ({spawnedPids.Count}/{totalUnits}) at {spawnZone.Name}{costNote}");
    }

    private void TickBrigadeLifecycle(float now)
    {
        if (!GameAccess.IsServer() || !model.HasGraph) return;

        liveUnitByPidScratch.Clear();
        ownedBrigadePidScratch.Clear();
        List<Unit> all = UnitRegistry.allUnits;
        if (all != null)
        {
            for (int i = 0; i < all.Count; i++)
            {
                Unit u = all[i];
                if (u == null || u.disabled || !u.persistentID.IsValid) continue;
                liveUnitByPidScratch[(int)u.persistentID.Id] = u;
            }
        }

        // 1. Reconcile alive units, centroids, and needed replacement keys for all persistent brigades.
        for (int i = model.Brigades.Count - 1; i >= 0; i--)
        {
            Brigade b = model.Brigades[i];
            int[] oldIds = b.UnitIds;
            int alive = 0;
            float sumX = 0f, sumZ = 0f;
            bool idsChanged = false;

            for (int k = 0; k < oldIds.Length; k++)
            {
                int pid = oldIds[k];
                if (liveUnitByPidScratch.TryGetValue(pid, out Unit u) && u != null && !u.disabled)
                {
                    alive++;
                    ownedBrigadePidScratch.Add(pid);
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
                    b.UnitIds = Array.Empty<int>();
                }
                else
                {
                    var nextIds = new int[alive];
                    int w = 0;
                    for (int k = 0; k < oldIds.Length; k++)
                        if (liveUnitByPidScratch.ContainsKey(oldIds[k])) nextIds[w++] = oldIds[k];
                    b.UnitIds = nextIds;
                }
            }

            if (alive == 0 && b.IsAutoAdopted)
            {
                model.RemoveBrigade(b.Id);
                continue;
            }

            if (b.AliveCount != alive)
            {
                b.AliveCount = alive;
                model.MarkDirty();
            }
            if (alive > 0)
            {
                b.X = sumX / alive;
                b.Z = sumZ / alive;
            }

            UpdateBrigadeNeededKeys(b);
        }

        // 2. Trickle-reinforce damaged persistent brigades from faction vehicle stockpile.
        TrickleReinforceBrigades(now);

        // 3. Periodically auto-adopt stray friendly ground vehicles so mission spawns are never orphaned.
        if (now >= nextStrayAdoptAt && all != null)
        {
            nextStrayAdoptAt = now + 6f;
            AutoAdoptStrayGroundUnits(all);
        }
    }

    private void UpdateBrigadeNeededKeys(Brigade b)
    {
        int missing = Math.Max(0, b.MaxCount - b.AliveCount);
        if (missing <= 0)
        {
            if (b.NeededVehicleKeys.Length > 0) b.NeededVehicleKeys = Array.Empty<string>();
            return;
        }

        FactionHQ hq = FindHqForSide(b.Side);
        bool isPrimeva = IsPrimevaFaction(b.Side, hq);
        WarBrigadeSlotDef[] slots = WarBrigadeCatalog.GetSlots(b.Template, b.Side, isPrimeva);

        // Count live vehicle jsonKeys inside this brigade to pinpoint exact missing chassis.
        stockByKeyScratch.Clear();
        for (int i = 0; i < b.UnitIds.Length; i++)
        {
            if (liveUnitByPidScratch.TryGetValue(b.UnitIds[i], out Unit u) && u != null &&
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
        b.NeededVehicleKeys = candidateKeyScratch.Count > 0 ? candidateKeyScratch.ToArray() : Array.Empty<string>();
    }

    private void TrickleReinforceBrigades(float now)
    {
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null || !spawner.IsServer) return;

        for (int i = 0; i < model.Brigades.Count; i++)
        {
            Brigade b = model.Brigades[i];
            if (b.AliveCount >= b.MaxCount || b.NeededVehicleKeys.Length == 0) continue;
            if (nextTrickleReinforceAt.TryGetValue(b.Side, out float due) && now < due) continue;

            FactionHQ hq = FindHqForSide(b.Side);
            if (hq == null) continue;
            bool isPrimeva = IsPrimevaFaction(b.Side, hq);

            VehicleDefinition chosenDef = null;
            for (int k = 0; k < b.NeededVehicleKeys.Length; k++)
            {
                VehicleDefinition cand = FindVehicleDefByKey(b.NeededVehicleKeys[k]);
                if (cand != null && !cand.disabled && cand.unitPrefab != null && hq.GetUnitSupply(cand) > 0)
                {
                    chosenDef = cand;
                    break;
                }
            }
            if (chosenDef == null) continue;

            Zone staging = FindBrigadeReinforceZone(b);
            if (staging == null || !TryFindBrigadeSpawnPosition(staging.X, staging.Z, b.Id * 31 + b.AliveCount, out GlobalPosition pos))
                continue;

            hq.ModifyUnitSupply(chosenDef, -1);
            GroundVehicle gv = spawner.SpawnVehicle(
                chosenDef.unitPrefab, pos, Quaternion.identity, Vector3.zero, hq, $"{b.Name} #{++brigadeVehicleSerial}", 1f, false, null);
            if (gv == null || !gv.persistentID.IsValid)
            {
                hq.ModifyUnitSupply(chosenDef, 1);
                continue;
            }

            var grown = new int[b.UnitIds.Length + 1];
            Array.Copy(b.UnitIds, grown, b.UnitIds.Length);
            grown[b.UnitIds.Length] = (int)gv.persistentID.Id;
            b.UnitIds = grown;
            b.AliveCount = grown.Length;
            ownedBrigadePidScratch.Add((int)gv.persistentID.Id);
            nextTrickleReinforceAt[b.Side] = now + 15f;
            model.MarkGeometryDirty();
        }
    }

    private void AutoAdoptStrayGroundUnits(List<Unit> allUnits)
    {
        foreach (List<GroundVehicle> list in strayBySideScratch.Values)
            list.Clear();

        for (int i = 0; i < allUnits.Count; i++)
        {
            if (allUnits[i] is not GroundVehicle gv || gv == null || gv.disabled || gv.NetworkHQ == null) continue;
            if (gv.UnitCommand == null || !gv.persistentID.IsValid) continue;
            int pid = (int)gv.persistentID.Id;
            if (ownedBrigadePidScratch.Contains(pid)) continue;
            if (supplyLogistics.IsConvoyVehicle(gv.GetInstanceID())) continue;
            if (generalTransit.IsGeneralUnit(gv)) continue;
            if (gv.definition != null && WarBrigadeCatalog.IsExcludedVehicle(gv.definition.jsonKey)) continue;

            byte side = sideMap.SideOf(gv.NetworkHQ);
            if (side == 0) continue;
            if (!strayBySideScratch.TryGetValue(side, out List<GroundVehicle> bucket))
            {
                bucket = new List<GroundVehicle>(16);
                strayBySideScratch[side] = bucket;
            }
            bucket.Add(gv);
        }

        foreach (KeyValuePair<byte, List<GroundVehicle>> kv in strayBySideScratch)
        {
            List<GroundVehicle> bucket = kv.Value;
            if (bucket.Count == 0) continue;

            int chunk = Math.Min(5, bucket.Count);
            var ids = new int[chunk];
            float sumX = 0f, sumZ = 0f;
            WarBrigadeTemplate hint = WarBrigadeTemplate.Mech;
            for (int k = 0; k < chunk; k++)
            {
                GroundVehicle gv = bucket[k];
                ids[k] = (int)gv.persistentID.Id;
                GlobalPosition pos = gv.GlobalPosition();
                sumX += pos.x;
                sumZ += pos.z;
                if (k == 0 && gv.definition is VehicleDefinition vd)
                    hint = ClassifyBrigadeTemplateHint(vd);
            }
            float cx = sumX / chunk;
            float cz = sumZ / chunk;
            int zoneId = FindNearestFriendlyZoneId(kv.Key, cx, cz);
            model.AutoAdoptStrayUnits(kv.Key, ids, cx, cz, zoneId, hint);
        }
    }

    private Zone FindBrigadeReinforceZone(Brigade b)
    {
        if (b.FrontId > 0)
        {
            Front fr = WarOrders.FindSideFront(model, b.Side, b.FrontId);
            if (fr != null && model.TryGetZone(fr.HqZoneId, out Zone hqZ) && hqZ.Owner == b.Side)
                return hqZ;
        }
        if (b.TargetZoneId > 0 && model.TryGetZone(b.TargetZoneId, out Zone tz) && tz.Owner == b.Side)
            return tz;
        int nearest = FindNearestFriendlyZoneId(b.Side, b.X, b.Z);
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

    private static WarBrigadeTemplate ClassifyBrigadeTemplateHint(VehicleDefinition vd) => vd.vehicleType switch
    {
        VehicleType.MBT => WarBrigadeTemplate.Armored,
        VehicleType.LCV => WarBrigadeTemplate.Recon,
        VehicleType.AAA or VehicleType.IR_SAM or VehicleType.R_SAM or VehicleType.RDR => WarBrigadeTemplate.ShoradSam,
        VehicleType.ART => WarBrigadeTemplate.Artillery,
        VehicleType.TRUCK => WarBrigadeTemplate.Logistics,
        VehicleType.UGV => WarBrigadeTemplate.UrbanAssault,
        _ => WarBrigadeTemplate.Mech,
    };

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

    private static VehicleDefinition ResolveBrigadeVehicleDef(
        WarBrigadeSlotDef slot, WarBrigadeTemplate template, byte side, bool isPrimeva)
    {
        VehicleDefinition exact = FindVehicleDefByKey(slot.JsonKey);
        if (exact != null && !exact.disabled && exact.unitPrefab != null &&
            !WarBrigadeCatalog.IsExcludedVehicle(exact.jsonKey) &&
            exact.unitPrefab.TryGetComponent(out GroundVehicle gv) && gv.UnitCommand != null)
            return exact;

        Encyclopedia enc = Encyclopedia.i;
        if (enc == null || enc.vehicles == null) return null;

        WarBrigadeTemplateDef defTemplate = WarBrigadeCatalog.GetTemplate(template);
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

    private static bool TryFindBrigadeSpawnPosition(float centerX, float centerZ, int seed, out GlobalPosition pos)
    {
        pos = default;
        if (!float.IsFinite(centerX) || !float.IsFinite(centerZ)) return false;

        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        float anchorX = centerX;
        float anchorZ = centerZ;
        if (level != null && level.roadNetwork != null &&
            level.roadNetwork.TryGetNearestPoint(new GlobalPosition(centerX, 0f, centerZ), out GlobalPosition roadPt, out _))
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

    // Compatibility read-only stub so any legacy caller of WarState.ReadFactories stays safe.
    private void ReadFactories(byte side, List<WarFactoryView> lines, List<WarProductView> products)
    {
        if (lines == null) return;
        lines.Clear();
        if (products != null) products.Clear();
        if (side == 0 || side != GetLocalSide() || !FactoryOrdersEnabled()) return;
        FactionHQ hq = FindHqForSide(side);
        if (hq == null || hq.faction == null || sideMap.SideOf(hq) != side) return;
        if (products == null) return;

        ScanUnlockedUnits(hq);
        for (int c = (int)WarProductionCategory.LightAir; c <= (int)WarProductionCategory.SamSupport; c++)
        {
            List<UnitDefinition> list = unlockedByCategory[c];
            for (int i = 0; i < list.Count; i++)
            {
                UnitDefinition def = list[i];
                products.Add(new WarProductView
                {
                    Key = def.jsonKey,
                    Label = ProductLabel(def),
                    Aircraft = def is AircraftDefinition,
                    Stock = Math.Max(0, hq.GetUnitSupply(def)),
                    MinInterval = ResolveUnitCycleSeconds(def),
                });
            }
        }
    }

    internal WarExtraProduct[] ExportExtraProducts()
    {
        if (extraProducts.Count == 0) return Array.Empty<WarExtraProduct>();
        var result = new WarExtraProduct[extraProducts.Count];
        int i = 0;
        foreach (var item in extraProducts)
            result[i++] = new WarExtraProduct { Side = item.Key.Side, Key = item.Key.Key, Interval = item.Value };
        Array.Sort(result, static (a, b) => a.Side != b.Side ? a.Side.CompareTo(b.Side) : string.CompareOrdinal(a.Key, b.Key));
        return result;
    }

    private void ImportExtraProducts(WarExtraProduct[] extra)
    {
        extraProducts.Clear();
        if (extra == null) return;
        foreach (WarExtraProduct item in extra) RecordExtraProduct(item.Side, item.Key, item.Interval);
    }

    private void RecordExtraProduct(byte side, string key, float interval)
    {
        if (side == 0 || !float.IsFinite(interval) || interval <= 0f ||
            string.IsNullOrWhiteSpace(key) || key.Length > FactoryKeyLimit) return;
        if (!extraProducts.TryGetValue((side, key), out float minimum) || interval < minimum)
            extraProducts[(side, key)] = interval;
    }

    private WarOrderResult AdjustProductionHost(byte side, string productKey, int expectedCount, int delta) =>
        new WarOrderResult(false, "Per-building production replaced by unified category allocation");

    private void TickFactories(float dt)
    {
        if (!GameAccess.IsServer() || !model.HasGraph) return;

        RefreshMissionFactoryIntervals();
        CountSceneFactoriesBySide();

        var headquarters = FactionRegistry.GetAllHQs();
        if (headquarters == null) return;
        bool productionLive = FactoryOrdersEnabled();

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

            ScanUnlockedUnits(hq);
            UpdateCategoryUnitSummaries(hq, prod);
            WarCategoryProduction.RecomputeDerivedMetrics(model, side);

            if (dt > 0f)
            {
                if (econ.PendingTreasuryGrant > 0f)
                {
                    TreasuryCredit.Add(hq, econ.PendingTreasuryGrant);
                    econ.PendingTreasuryGrant = 0f;
                }

                float econShare = WarCategoryProduction.ComputeShare(prod, WarProductionCategory.Economy);
                float cashIn = econ.IncomePerMin * (0.35f + 0.65f * econShare) * (dt / 60f);
                if (cashIn > 0f)
                    TreasuryCredit.Add(hq, cashIn);

                if (productionLive)
                    AdvanceUnifiedArmamentProduction(side, hq, sideState, dt);
            }

            econ.Funds = hq.factionFunds;
        }
    }

    private void AdvanceUnifiedArmamentProduction(byte side, FactionHQ hq, WarSideState sideState, float dt)
    {
        WarSideCategoryState prod = sideState.Production;
        float effCapacity = prod.IntactFactories + prod.SyntheticCapacity;
        if (effCapacity <= 0f) return;

        float effMult = prod.IndustrialEfficiencyPct / 100f;
        int totalPts = Math.Max(1, prod.TotalPoints());
        WarFocusModifiers mods = WarFocusTree.ComputeModifiers(side, sideState.Focus.CompletedMask);
        bool isPrimeva = IsPrimevaFaction(side, hq);
        WarBrigadeCatalog.ComputeBrigadeDeficits(model, side, brigadeDeficitScratch, isPrimeva);

        for (int c = (int)WarProductionCategory.LightAir; c <= (int)WarProductionCategory.SamSupport; c++)
        {
            List<UnitDefinition> pool = unlockedByCategory[c];
            if (pool.Count == 0 || prod.Points[c] <= 0) continue;

            var cat = (WarProductionCategory)c;
            bool useDeficitBias = cat == WarProductionCategory.ArmorMech || cat == WarProductionCategory.SamSupport;
            float share = prod.Points[c] / (float)totalPts;
            float catMult = cat switch
            {
                WarProductionCategory.LightAir => mods.LightAirMult,
                WarProductionCategory.HeavyRotaryAir => mods.HeavyAirMult,
                WarProductionCategory.ArmorMech => mods.ArmorMechMult,
                WarProductionCategory.SamSupport => mods.SamSupportMult,
                _ => 1f,
            };

            // Each intact factory point produces at ~1.0 baseline unit cadence scaled by category share & modifiers.
            prod.Progress[c] += effCapacity * share * effMult * catMult * dt;

            int deliveries = 0;
            while (deliveries < 2)
            {
                UnitDefinition target = PickNextUnitToReplenish(hq, pool, useDeficitBias ? brigadeDeficitScratch : null, candidateKeyScratch, ref prod.CategoryCursors[c]);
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

    private void RefreshMissionFactoryIntervals()
    {
        factoryIntervals.Clear();
        if (MissionManager.CurrentMission == null || MissionManager.CurrentMission.buildings == null) return;
        var buildings = MissionManager.CurrentMission.buildings;
        for (int i = 0; i < buildings.Count; i++)
        {
            var saved = buildings[i];
            if (saved?.factoryOptions == null) continue;
            string key = saved.factoryOptions.productionType;
            float time = saved.factoryOptions.productionTime;
            if (!string.IsNullOrEmpty(key) && float.IsFinite(time) && time > 0f &&
                (!factoryIntervals.TryGetValue(key, out float prev) || time < prev))
                factoryIntervals[key] = time;
        }
    }

    private void CountSceneFactoriesBySide()
    {
        factoryCountScratch.Clear();
        List<Unit> all = UnitRegistry.allUnits;
        if (all == null) return;

        for (int i = 0; i < all.Count; i++)
        {
            if (all[i] is not Building building || building == null || building.NetworkHQ == null) continue;
            // Resource plants reuse stock factory halls but build nothing.
            if (WarPlantService.IsPlant(building) || !building.TryGetComponent(out Factory factory) || factory == null) continue;
            if (factory.factoryType != Factory.FactoryType.AircraftAndVehicles) continue;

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

    private void ScanUnlockedUnits(FactionHQ hq)
    {
        for (int i = 0; i < unlockedByCategory.Length; i++)
            unlockedByCategory[i].Clear();

        Encyclopedia enc = Encyclopedia.i;
        if (enc == null) return;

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
                unlockedByCategory[(int)cat].Add(air);
            }
        }

        if (enc.vehicles != null)
        {
            byte side = sideMap.SideOf(hq);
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
                unlockedByCategory[(int)cat].Add(veh);
            }
        }
    }

    private void UpdateCategoryUnitSummaries(FactionHQ hq, WarSideCategoryState prod)
    {
        for (int c = (int)WarProductionCategory.LightAir; c <= (int)WarProductionCategory.SamSupport; c++)
        {
            List<UnitDefinition> list = unlockedByCategory[c];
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
        // Unified category production owns AircraftAndVehicles replenishment so native per-factory timers do not double-produce.
        if (factory != null && factory.factoryType == Factory.FactoryType.AircraftAndVehicles)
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
    private static MethodBase TargetMethod() => GameRefs.NativeCore.FactoryProduceUnit;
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
