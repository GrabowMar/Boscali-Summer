using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain.War;

namespace BoscaliSummer.Features.Theater.Runtime.War;

internal sealed class WarSupplyLogistics
{
    private const int MaxConvoysPerSide = 2;
    private const float ConvoySpawnIntervalS = 16f, WaypointReachSq = 240f * 240f;
    private const float ConvoyStallS = 300f, ConvoyProgressSq = 30f * 30f, StalledRoadS = 900f;
    private const float InterdictionFlow = 0.20f, InterdictionDurationS = 90f, InterdictionMult = 0.25f;

    internal sealed class ActiveConvoy
    {
        public byte Side;
        public int LinkId, WaypointIndex, InitialCount;
        public int SnappedWaypointIndex = -1;
        public bool Forward, LeadHeld, Interdicted;
        public float ProgressX, ProgressZ, ProgressAt;
        public (float X, float Z)[] Path;
        public readonly List<GroundVehicle> Vehicles = new List<GroundVehicle>(2);
        public readonly List<int> VehicleInstanceIds = new List<int>(2);
        public GlobalPosition SnappedDest;
    }

    private readonly List<ActiveConvoy> convoys = new List<ActiveConvoy>(8);
    private readonly HashSet<int> convoyVehicleIds = new HashSet<int>();
    private readonly Dictionary<byte, float> nextConvoyAt = new Dictionary<byte, float>(4);
    private readonly Dictionary<int, float> stalledRoads = new Dictionary<int, float>(4);
    private Encyclopedia cachedCatalog;
    private VehicleDefinition bdfTruckDef, palaTruckDef, fallbackTruckDef;
    private int nextEffectId = 1000, nextConvoySerial = 1;

    internal int ActiveConvoyCount => convoys.Count;
    internal int ReplacementSpawnsCount { get; private set; }

    internal void Reset()
    {
        convoys.Clear(); convoyVehicleIds.Clear(); nextConvoyAt.Clear(); stalledRoads.Clear();
        nextEffectId = 1000; nextConvoySerial = 1; ReplacementSpawnsCount = 0;
    }

    internal bool IsConvoyVehicle(int unitId) => convoyVehicleIds.Contains(unitId);

    internal bool TryGetConvoyPosition(byte side, int slotHint, out float x, out float z)
    {
        x = 0f;
        z = 0f;
        if (side == 0 || convoys.Count == 0) return false;

        int activeCount = 0;
        for (int i = 0; i < convoys.Count; i++)
        {
            ActiveConvoy c = convoys[i];
            if (c.Side != side) continue;
            if (FindFirstLiveConvoyVehicle(c) != null) activeCount++;
        }
        if (activeCount == 0) return false;

        int wanted = Math.Abs(slotHint) % activeCount;
        int seen = 0;
        for (int i = 0; i < convoys.Count; i++)
        {
            ActiveConvoy c = convoys[i];
            if (c.Side != side) continue;
            GroundVehicle lead = FindFirstLiveConvoyVehicle(c);
            if (lead == null) continue;
            if (seen++ != wanted) continue;
            GlobalPosition pos = lead.GlobalPosition();
            if (!float.IsFinite(pos.x) || !float.IsFinite(pos.z)) return false;
            x = pos.x;
            z = pos.z;
            return true;
        }
        return false;
    }

    private static GroundVehicle FindFirstLiveConvoyVehicle(ActiveConvoy convoy)
    {
        if (convoy == null) return null;
        for (int v = 0; v < convoy.Vehicles.Count; v++)
        {
            GroundVehicle gv = convoy.Vehicles[v];
            if (gv != null && !gv.disabled) return gv;
        }
        return null;
    }

    internal int CopyActiveConvoyVehicleIds(List<int> output, byte sideFilter = 0)
    {
        output.Clear();
        for (int i = 0; i < convoys.Count; i++)
        {
            ActiveConvoy c = convoys[i];
            if (sideFilter != 0 && c.Side != sideFilter) continue;
            for (int v = 0; v < c.Vehicles.Count; v++)
            { GroundVehicle gv = c.Vehicles[v]; if (gv != null && !gv.disabled) output.Add(gv.GetInstanceID()); }
        }
        return output.Count;
    }

    internal void Tick(
        WarModel model,
        WarSideMap sideMap,
        float now,
        Action<WarContract> payContract,
        Action<GroundVehicle, GlobalPosition> scheduleRoadRoute = null)
    {
        if (model == null || !model.HasGraph || !GameAccess.IsServer()) return;
        EnsureDefinitions();
        StepActiveConvoys(model, now, payContract, scheduleRoadRoute);
        SpawnMissingConvoys(model, sideMap, now, scheduleRoadRoute);
    }

    private void StepActiveConvoys(WarModel model, float now, Action<WarContract> payContract,
        Action<GroundVehicle, GlobalPosition> scheduleRoadRoute)
    {
        for (int i = convoys.Count - 1; i >= 0; i--)
        {
            ActiveConvoy c = convoys[i]; int alive = 0; GroundVehicle lead = null;
            for (int v = c.Vehicles.Count - 1; v >= 0; v--)
            {
                GroundVehicle gv = c.Vehicles[v];
                if (gv == null || gv.disabled)
                {
                    if (v < c.VehicleInstanceIds.Count)
                    {
                        convoyVehicleIds.Remove(c.VehicleInstanceIds[v]);
                        c.VehicleInstanceIds.RemoveAt(v);
                    }
                    c.Vehicles.RemoveAt(v);
                    continue;
                }
                alive++; if (lead == null) lead = gv;
            }
            // Once a convoy: the second truck is the same cut road, not a second one.
            if (!c.Interdicted && alive < c.InitialCount) { c.Interdicted = true; ApplyInterdiction(model, c.LinkId, c.Side, payContract); }
            if (alive == 0 || c.Path == null || c.Path.Length == 0)
            {
                ReleaseConvoyVehicles(c, despawnArrived: false);
                convoys.RemoveAt(i);
                continue;
            }

            // Abort if either endpoint fell into enemy hands mid-trip (never drive into an enemy zone).
            if (model.TryGetLink(c.LinkId, out Link curLink) &&
                model.TryGetZone(curLink.ZoneA, out Zone lza) && model.TryGetZone(curLink.ZoneB, out Zone lzb) &&
                (lza.Owner != c.Side || lzb.Owner != c.Side))
            {
                // Despawned: trucks cost no stock or funds, and left behind they join battle groups.
                ReleaseConvoyVehicles(c, despawnArrived: true);
                convoys.RemoveAt(i);
                continue;
            }

            MarkEscorted(model, c.LinkId, c.Side);

            int targetIdx = Math.Clamp(c.WaypointIndex, 0, c.Path.Length - 1);
            (float tx, float tz) = c.Path[targetIdx]; GlobalPosition pos = lead.GlobalPosition();
            float movedX = pos.x - c.ProgressX, movedZ = pos.z - c.ProgressZ;
            bool held = lead.GetHoldOrderedByPlayer() || UnitControlState.IsUnitPossessed(lead.persistentID);
            if (held || c.LeadHeld || movedX * movedX + movedZ * movedZ > ConvoyProgressSq)
            {
                // A released truck got no order while it was held: send it again.
                if (c.LeadHeld && !held) c.SnappedWaypointIndex = -1;
                c.LeadHeld = held; c.ProgressX = pos.x; c.ProgressZ = pos.z; c.ProgressAt = now;
            }
            else if (now - c.ProgressAt > ConvoyStallS)
            {
                stalledRoads[c.LinkId] = now + StalledRoadS;
                ReleaseConvoyVehicles(c, despawnArrived: true);
                convoys.RemoveAt(i);
                continue;
            }
            if ((tx - pos.x) * (tx - pos.x) + (tz - pos.z) * (tz - pos.z) <= WaypointReachSq)
            {
                int nextIdx = c.Forward ? targetIdx + 1 : targetIdx - 1;
                if (nextIdx < 0 || nextIdx >= c.Path.Length)
                {
                    Deliver(model, c);
                    convoys.RemoveAt(i);
                    continue;
                }
                c.WaypointIndex = targetIdx = nextIdx; (tx, tz) = c.Path[nextIdx];
            }
            if (c.SnappedWaypointIndex != targetIdx)
            {
                if (!TrySnap(tx, tz, out GlobalPosition snapped))
                {
                    // A point over water or a steep cutting is never ordered, so never reached: skip it.
                    int skipIdx = c.Forward ? targetIdx + 1 : targetIdx - 1;
                    if (skipIdx >= 0 && skipIdx < c.Path.Length) c.WaypointIndex = skipIdx;
                    else { Deliver(model, c); convoys.RemoveAt(i); }
                    continue;
                }
                c.SnappedWaypointIndex = targetIdx; c.SnappedDest = snapped;
                for (int v = 0; v < c.Vehicles.Count; v++)
                {
                    GroundVehicle gv = c.Vehicles[v];
                    if (gv == null || gv.disabled || gv.UnitCommand == null ||
                        gv.GetHoldOrderedByPlayer() || UnitControlState.IsUnitPossessed(gv.persistentID)) continue;
                    if (scheduleRoadRoute != null) scheduleRoadRoute(gv, snapped);
                    else gv.UnitCommand.SetDestination(snapped, false);
                }
            }
        }
    }

    // An escort pays only if a convoy really drove its road.
    private static void MarkEscorted(WarModel model, int linkId, byte side)
    {
        for (int i = 0; i < model.Contracts.Count; i++)
        {
            WarContract c = model.Contracts[i];
            if (c.Status != WarContractStatus.Active || c.Kind != WarContractKind.ConvoyEscort ||
                c.TargetLinkId != linkId || c.Side != side) continue;
            c.Escorted = true;
        }
    }

    private void Deliver(WarModel model, ActiveConvoy c)
    {
        if (model.TryGetLink(c.LinkId, out Link link)) model.UpdateLinkSupplyFlow(c.LinkId, Math.Min(1f, link.SupplyFlow + 0.45f));
        ReleaseConvoyVehicles(c, despawnArrived: true);
    }

    private void ReleaseConvoyVehicles(ActiveConvoy c, bool despawnArrived)
    {
        for (int v = 0; v < c.VehicleInstanceIds.Count; v++)
            convoyVehicleIds.Remove(c.VehicleInstanceIds[v]);
        c.VehicleInstanceIds.Clear();

        Spawner spawner = despawnArrived ? NetworkSceneSingleton<Spawner>.i : null;
        for (int v = 0; v < c.Vehicles.Count; v++)
        {
            GroundVehicle gv = c.Vehicles[v];
            if (gv == null) continue;
            convoyVehicleIds.Remove(gv.GetInstanceID());
            if (gv.persistentID.IsValid)
                GroundControlBridge.RemoveUnit(gv.persistentID);
            if (despawnArrived && !gv.disabled && !UnitControlState.IsUnitPossessed(gv.persistentID) &&
                spawner != null && spawner.IsServer && spawner.ServerObjectManager != null)
            {
                spawner.ServerObjectManager.Destroy(gv.gameObject);
            }
        }
        c.Vehicles.Clear();
    }

    private void ApplyInterdiction(WarModel model, int linkId, byte victimSide, Action<WarContract> payContract)
    {
        if (!model.TryGetLink(linkId, out Link link)) return;
        model.UpdateLinkSupplyFlow(linkId, Math.Min(link.SupplyFlow, InterdictionFlow));
        model.AddOrUpdateEffect(new Effect(nextEffectId++, "convoy_interdiction", WarEffectTargetKind.Link, linkId, "supply",
            WarEffectOp.Multiply, InterdictionMult, model.GameTime + InterdictionDurationS, "Convoy interdicted"));
        WarTheaterRules.AdjustMorale(model, victimSide, -4f);
        for (int i = model.Contracts.Count - 1; i >= 0; i--)
        {
            WarContract c = model.Contracts[i];
            if (c.Status == WarContractStatus.Active && c.Kind == WarContractKind.ConvoyEscort && c.TargetLinkId == linkId && c.Side == victimSide)
            {
                model.RemoveContract(c.Id);
                if (HudBus.Bound && c.Side == model.LocalViewerSide) HudBus.Notice("operations", HudTone.Caution, $"Contract failed: {c.Title}", null);
                WarSpineService.NotifyPeers(s => s == victimSide, HudTone.Caution, $"Contract failed: {c.Title}", null, "operations");
                continue;
            }
            // Never for a side losing its own convoy.
            if (c.Status == WarContractStatus.Active && c.Kind == WarContractKind.ConvoyInterdict && c.TargetLinkId == linkId && c.Side != victimSide)
                payContract(c);
        }
        byte local = model.LocalViewerSide;
        bool enemy = local != 0 && victimSide != local;
        string where = model.TryGetZone(link.ZoneA, out Zone za) && model.TryGetZone(link.ZoneB, out Zone zb)
            ? $" convoy cut between {za.Name} and {zb.Name}" : $" convoy cut on link {linkId}";
        string label = (local == 0 ? "Supply" : enemy ? "Enemy supply" : "Our supply") + where;
        WarState.RecordCausalFeedback(label, model.GameTime);
        if (HudBus.Bound) HudBus.Notice("theater", enemy ? HudTone.Ready : HudTone.Caution, label, null);
        WarSpineService.NotifyPeers(s => s == victimSide, HudTone.Caution, "Our supply" + where);
        WarSpineService.NotifyPeers(s => s != 0 && s != victimSide, HudTone.Ready, "Enemy supply" + where);
    }

    private void SpawnMissingConvoys(
        WarModel model,
        WarSideMap sideMap,
        float now,
        Action<GroundVehicle, GlobalPosition> scheduleRoadRoute)
    {
        if (Spawner.i == null) return;
        var hqs = FactionRegistry.GetAllHQs();
        if (hqs == null) return;
        foreach (FactionHQ hq in hqs)
        {
            if (hq == null || hq.faction == null) continue;
            byte side = sideMap.SideOf(hq);
            if (side == 0 || CountSideConvoys(side) >= MaxConvoysPerSide || (nextConvoyAt.TryGetValue(side, out float due) && now < due)) continue;
            VehicleDefinition sideTruck = ResolveTruckDefForSide(side, hq);
            if (sideTruck == null) continue;
            if (!TryPickConvoyLink(model, side, now, out Link link, out bool forward, out GlobalPosition spawnPos,
                    out int firstTargetIdx, out GlobalPosition destPos)) { nextConvoyAt[side] = now + 4f; continue; }

            var convoy = new ActiveConvoy
            {
                Side = side, LinkId = link.Id, Forward = forward, WaypointIndex = firstTargetIdx, Path = link.RoadPath,
                ProgressX = spawnPos.x, ProgressZ = spawnPos.z, ProgressAt = now,
            };
            Vector3 dir = new Vector3(destPos.x - spawnPos.x, 0f, destPos.z - spawnPos.z);
            Quaternion rot = Quaternion.LookRotation(dir.sqrMagnitude > 1f ? dir.normalized : Vector3.forward);
            for (int k = 0; k < 2; k++)
            {
                GlobalPosition offsetPos = new GlobalPosition(spawnPos.x + k * 22f, spawnPos.y, spawnPos.z + k * 14f);
                // shortcut: link logistics spawns convoy trucks directly via Spawner.SpawnVehicle along Link.RoadPath without FactionHQ.AddConvoy; upgrade when VehicleDepot production queues integrate with WarSupplyLogistics.
                GroundVehicle truck = Spawner.i.SpawnVehicle(sideTruck.unitPrefab, offsetPos, rot, Vector3.zero, hq, "BS_WAR_CONVOY_" + (nextConvoySerial++), 1f, false, null);
                if (truck == null) continue;
                int instId = truck.GetInstanceID();
                convoyVehicleIds.Add(instId);
                convoy.VehicleInstanceIds.Add(instId);
                if (truck.persistentID.IsValid)
                    GroundControlBridge.SetManagedSupport(truck.persistentID, true);
                if (scheduleRoadRoute != null) scheduleRoadRoute(truck, destPos);
                else if (truck.UnitCommand != null) truck.UnitCommand.SetDestination(destPos, false);
                convoy.Vehicles.Add(truck);
            }
            convoy.InitialCount = convoy.Vehicles.Count;
            if (convoy.Vehicles.Count > 0) { convoys.Add(convoy); nextConvoyAt[side] = now + ConvoySpawnIntervalS; }
        }
    }

    private bool TryPickConvoyLink(WarModel model, byte side, float now, out Link chosen, out bool forward,
        out GlobalPosition start, out int targetIdx, out GlobalPosition dest)
    {
        chosen = null; forward = true; start = dest = default; targetIdx = 0;
        // ONLY pick safe friendly-to-friendly supply links (never route unarmed trucks onto contested links into enemy zones!).
        // Prioritize friendly rear links feeding a front HQ zone with an active offensive or low supply flow.
        float bestScore = float.NegativeInfinity;
        for (int l = 0; l < model.Links.Count; l++)
        {
            Link link = model.Links[l];
            if (link.IsSeaOrAirFallback || HasActiveConvoyOnLink(link.Id) ||
                !model.TryGetZone(link.ZoneA, out Zone za) || !model.TryGetZone(link.ZoneB, out Zone zb)) continue;
            if (za.Owner != side || zb.Owner != side) continue;

            bool aFront = IsFrontAdjacentZone(model, side, za.Id);
            bool bFront = IsFrontAdjacentZone(model, side, zb.Id);
            float score = (1f - link.SupplyFlow) * 50f;
            if (aFront != bFront) score += 30f;
            else if (aFront && bFront) score += 10f;
            if (za.Kind == WarZoneKind.Factory || zb.Kind == WarZoneKind.Factory) score += 15f;
            // An accepted escort or interdiction needs a convoy on its road.
            if (HasConvoyContract(model, link.Id)) score += 100f;
            // Trucks got stuck here: every other road comes first for a while.
            if (stalledRoads.TryGetValue(link.Id, out float until) && now < until) score -= 200f;

            if (score > bestScore)
            {
                // Drive from factory/higher-supply rear toward front-adjacent or lower-supply zone.
                bool along;
                if (za.Kind == WarZoneKind.Factory && zb.Kind != WarZoneKind.Factory) along = true;
                else if (zb.Kind == WarZoneKind.Factory && za.Kind != WarZoneKind.Factory) along = false;
                else if (bFront && !aFront) along = true;
                else if (aFront && !bFront) along = false;
                else along = za.Supply >= zb.Supply;
                // A link no truck can start on must not stay the best pick: it would starve every other link.
                if (!TrySnapRoute(link.RoadPath, along, out GlobalPosition from, out int firstIdx, out GlobalPosition to)) continue;
                bestScore = score; chosen = link; forward = along; start = from; targetIdx = firstIdx; dest = to;
            }
        }
        return chosen != null;
    }

    private static bool IsFrontAdjacentZone(WarModel model, byte side, int zoneId)
    {
        if (!model.TryGetZone(zoneId, out Zone z)) return false;
        for (int i = 0; i < z.LinkIds.Length; i++)
        {
            if (!model.TryGetLink(z.LinkIds[i], out Link l)) continue;
            int otherId = l.ZoneA == zoneId ? l.ZoneB : l.ZoneA;
            if (model.TryGetZone(otherId, out Zone other) && other.Owner != side)
                return true;
        }
        return false;
    }

    private static bool HasConvoyContract(WarModel model, int linkId)
    {
        for (int i = 0; i < model.Contracts.Count; i++)
        {
            WarContract c = model.Contracts[i];
            if (c.Status == WarContractStatus.Active && c.TargetLinkId == linkId &&
                (c.Kind == WarContractKind.ConvoyEscort || c.Kind == WarContractKind.ConvoyInterdict)) return true;
        }
        return false;
    }

    private bool HasActiveConvoyOnLink(int linkId) { for (int i = 0; i < convoys.Count; i++) if (convoys[i].LinkId == linkId) return true; return false; }
    private int CountSideConvoys(byte side) { int n = 0; for (int i = 0; i < convoys.Count; i++) if (convoys[i].Side == side) n++; return n; }

    private VehicleDefinition ResolveTruckDefForSide(byte side, FactionHQ hq)
    {
        bool primeva = hq != null && hq.faction != null &&
            hq.faction.factionName != null &&
            hq.faction.factionName.IndexOf("Primeva", StringComparison.OrdinalIgnoreCase) >= 0;
        if (!primeva && side == 2 && (hq == null || hq.faction == null || string.IsNullOrEmpty(hq.faction.factionName)))
            primeva = true;
        VehicleDefinition chosen = primeva ? palaTruckDef : bdfTruckDef;
        return chosen != null ? chosen : fallbackTruckDef;
    }

    private static bool TrySnapRoute((float X, float Z)[] path, bool forward,
        out GlobalPosition start, out int targetIdx, out GlobalPosition dest)
    {
        start = dest = default; targetIdx = 0;
        if (path == null || path.Length < 2) return false;
        int step = forward ? 1 : -1, first = forward ? 0 : path.Length - 1;
        if (!TrySnap(path[first].X, path[first].Z, out start)) return false;
        for (targetIdx = first + step; targetIdx >= 0 && targetIdx < path.Length; targetIdx += step)
            if (TrySnap(path[targetIdx].X, path[targetIdx].Z, out dest)) return true;
        return false;
    }

    private static bool TrySnap(float x, float z, out GlobalPosition pos)
    {
        pos = default;
        if (!float.IsFinite(x) || !float.IsFinite(z) || !PathfindingAgent.RaycastTerrain(new GlobalPosition(x, 0f, z), out RaycastHit hit)) return false;
        if (hit.point.y < Datum.LocalSeaY || hit.normal.y < 0.55f) return false;
        pos = hit.point.ToGlobalPosition(); return true;
    }

    private void EnsureDefinitions()
    {
        Encyclopedia enc = Encyclopedia.i;
        if (enc == null || ReferenceEquals(enc, cachedCatalog)) return;
        cachedCatalog = enc;
        bdfTruckDef = palaTruckDef = fallbackTruckDef = null;
        if (enc.vehicles == null) return;

        bdfTruckDef = FindTruckByKeys(enc.vehicles, WarBrigadeCatalog.BdfSupplyTruckKeys);
        palaTruckDef = FindTruckByKeys(enc.vehicles, WarBrigadeCatalog.PalaSupplyTruckKeys);
        for (int i = 0; i < enc.vehicles.Count; i++)
        {
            VehicleDefinition v = enc.vehicles[i];
            if (v == null || v.unitPrefab == null || v.disabled || WarBrigadeCatalog.IsExcludedVehicle(v.jsonKey) ||
                !v.unitPrefab.TryGetComponent(out GroundVehicle gv) || gv.UnitCommand == null) continue;
            if (v.vehicleType == VehicleType.TRUCK && (fallbackTruckDef == null || v.value < fallbackTruckDef.value))
                fallbackTruckDef = v;
        }
    }

    private static VehicleDefinition FindTruckByKeys(List<VehicleDefinition> vehicles, string[] preferredKeys)
    {
        if (vehicles == null || preferredKeys == null) return null;
        for (int k = 0; k < preferredKeys.Length; k++)
        {
            string key = preferredKeys[k];
            for (int i = 0; i < vehicles.Count; i++)
            {
                VehicleDefinition v = vehicles[i];
                if (v == null || v.unitPrefab == null || v.disabled) continue;
                if (!string.Equals(v.jsonKey, key, StringComparison.OrdinalIgnoreCase)) continue;
                if (v.unitPrefab.TryGetComponent(out GroundVehicle gv) && gv.UnitCommand != null)
                    return v;
            }
        }
        return null;
    }
}
