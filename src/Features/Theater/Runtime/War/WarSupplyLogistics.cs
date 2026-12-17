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
    private const float ConvoySpawnIntervalS = 12f, ReplacementIntervalS = 25f, WaypointReachSq = 240f * 240f;
    private const float InterdictionFlow = 0.20f, InterdictionDurationS = 90f, InterdictionMult = 0.25f;

    internal sealed class ActiveConvoy
    {
        public byte Side;
        public int LinkId, WaypointIndex, InitialCount;
        public int SnappedWaypointIndex = -1;
        public bool Forward;
        public (float X, float Z)[] Path;
        public readonly List<GroundVehicle> Vehicles = new List<GroundVehicle>(2);
        public GlobalPosition SnappedDest;
    }

    private readonly List<ActiveConvoy> convoys = new List<ActiveConvoy>(8);
    private readonly HashSet<int> convoyVehicleIds = new HashSet<int>();
    private readonly Dictionary<byte, float> nextConvoyAt = new Dictionary<byte, float>(4);
    private readonly Dictionary<byte, float> nextReplacementAt = new Dictionary<byte, float>(4);
    private Encyclopedia cachedCatalog;
    private VehicleDefinition truckDef, combatDef;
    private int nextEffectId = 1000, nextConvoySerial = 1;

    internal int ActiveConvoyCount => convoys.Count;
    internal int ReplacementSpawnsCount { get; private set; }

    internal void Reset()
    {
        convoys.Clear(); convoyVehicleIds.Clear(); nextConvoyAt.Clear(); nextReplacementAt.Clear();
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

    internal void Tick(WarModel model, WarSideMap sideMap, float now)
    {
        if (model == null || !model.HasGraph || !GameAccess.IsServer()) return;
        EnsureDefinitions(); StepActiveConvoys(model); SpawnMissingConvoys(model, sideMap, now); TrySpawnReplacements(model, sideMap, now);
    }

    private void StepActiveConvoys(WarModel model)
    {
        for (int i = convoys.Count - 1; i >= 0; i--)
        {
            ActiveConvoy c = convoys[i]; int alive = 0; GroundVehicle lead = null;
            for (int v = c.Vehicles.Count - 1; v >= 0; v--)
            {
                GroundVehicle gv = c.Vehicles[v];
                if (gv == null || gv.disabled) { c.Vehicles.RemoveAt(v); continue; }
                alive++; if (lead == null) lead = gv;
            }
            if (alive < c.InitialCount) { ApplyInterdiction(model, c.LinkId, c.Side); c.InitialCount = alive; }
            if (alive == 0 || c.Path == null || c.Path.Length == 0) { convoys.RemoveAt(i); continue; }

            int targetIdx = Math.Clamp(c.WaypointIndex, 0, c.Path.Length - 1);
            (float tx, float tz) = c.Path[targetIdx]; GlobalPosition pos = lead.GlobalPosition();
            if ((tx - pos.x) * (tx - pos.x) + (tz - pos.z) * (tz - pos.z) <= WaypointReachSq)
            {
                int nextIdx = c.Forward ? targetIdx + 1 : targetIdx - 1;
                if (nextIdx < 0 || nextIdx >= c.Path.Length)
                {
                    if (model.TryGetLink(c.LinkId, out Link link)) model.UpdateLinkSupplyFlow(c.LinkId, Math.Min(1f, link.SupplyFlow + 0.45f));
                    convoys.RemoveAt(i); continue;
                }
                c.WaypointIndex = targetIdx = nextIdx; (tx, tz) = c.Path[nextIdx];
            }
            if (c.SnappedWaypointIndex != targetIdx && TrySnap(tx, tz, out GlobalPosition snapped))
            {
                c.SnappedWaypointIndex = targetIdx; c.SnappedDest = snapped;
                // Game 0.35: trucks the player holds from the map stay put.
                for (int v = 0; v < c.Vehicles.Count; v++)
                    if (c.Vehicles[v].UnitCommand != null && !c.Vehicles[v].GetHoldOrderedByPlayer()) c.Vehicles[v].UnitCommand.SetDestination(snapped, false);
            }
        }
    }

    private void ApplyInterdiction(WarModel model, int linkId, byte victimSide)
    {
        if (!model.TryGetLink(linkId, out Link link)) return;
        model.UpdateLinkSupplyFlow(linkId, Math.Min(link.SupplyFlow, InterdictionFlow));
        model.AddOrUpdateEffect(new Effect(nextEffectId++, "convoy_interdiction", WarEffectTargetKind.Link, linkId, "supply",
            WarEffectOp.Multiply, InterdictionMult, model.GameTime + InterdictionDurationS, "Convoy interdicted"));
        WarTheaterRules.AdjustMorale(model, victimSide, -4f);
        for (int i = 0; i < model.Contracts.Count; i++)
        {
            WarContract c = model.Contracts[i];
            if (c.Status == WarContractStatus.Active && c.Kind == WarContractKind.ConvoyInterdict && c.TargetLinkId == linkId)
            { c.Progress = 1f; c.Status = WarContractStatus.Completed; c.ExpiresAt = model.GameTime + 20f; WarTheaterRules.AdjustMorale(model, c.Side, 3f); }
        }
        string label = model.TryGetZone(link.ZoneA, out Zone za) && model.TryGetZone(link.ZoneB, out Zone zb)
            ? $"Supply convoy cut between {za.Name} and {zb.Name}" : $"Supply convoy cut on link {linkId}";
        WarState.RecordCausalFeedback(label, model.GameTime);
        if (HudBus.Bound) HudBus.Notice("theater", HudTone.Caution, label, null);
    }

    private void SpawnMissingConvoys(WarModel model, WarSideMap sideMap, float now)
    {
        if (truckDef == null || Spawner.i == null) return;
        var hqs = FactionRegistry.GetAllHQs();
        if (hqs == null) return;
        foreach (FactionHQ hq in hqs)
        {
            if (hq == null || hq.faction == null) continue;
            byte side = sideMap.SideOf(hq);
            if (side == 0 || CountSideConvoys(side) >= MaxConvoysPerSide || (nextConvoyAt.TryGetValue(side, out float due) && now < due)) continue;
            if (!TryPickConvoyLink(model, side, out Link link, out bool forward) || link.RoadPath == null || link.RoadPath.Length < 2) continue;
            int startIdx = forward ? 0 : link.RoadPath.Length - 1, firstTargetIdx = forward ? 1 : link.RoadPath.Length - 2;
            (float sx, float sz) = link.RoadPath[startIdx]; (float tx, float tz) = link.RoadPath[firstTargetIdx];
            if (!TrySnap(sx, sz, out GlobalPosition spawnPos) || !TrySnap(tx, tz, out GlobalPosition destPos)) { nextConvoyAt[side] = now + 4f; continue; }

            var convoy = new ActiveConvoy { Side = side, LinkId = link.Id, Forward = forward, WaypointIndex = firstTargetIdx, Path = link.RoadPath };
            Vector3 dir = new Vector3(tx - sx, 0f, tz - sz);
            Quaternion rot = Quaternion.LookRotation(dir.sqrMagnitude > 1f ? dir.normalized : Vector3.forward);
            for (int k = 0; k < 2; k++)
            {
                GlobalPosition offsetPos = new GlobalPosition(spawnPos.x + k * 22f, spawnPos.y, spawnPos.z + k * 14f);
                // shortcut: link logistics spawns convoy trucks directly via Spawner.SpawnVehicle along Link.RoadPath without FactionHQ.AddConvoy; upgrade when VehicleDepot production queues integrate with WarSupplyLogistics.
                GroundVehicle truck = Spawner.i.SpawnVehicle(truckDef.unitPrefab, offsetPos, rot, Vector3.zero, hq, "BS_WAR_CONVOY_" + (nextConvoySerial++), 1f, false, null);
                if (truck == null) continue;
                convoyVehicleIds.Add(truck.GetInstanceID());
                if (truck.UnitCommand != null) truck.UnitCommand.SetDestination(destPos, false);
                convoy.Vehicles.Add(truck);
            }
            convoy.InitialCount = convoy.Vehicles.Count;
            if (convoy.Vehicles.Count > 0) { convoys.Add(convoy); nextConvoyAt[side] = now + ConvoySpawnIntervalS; }
        }
    }

    private void TrySpawnReplacements(WarModel model, WarSideMap sideMap, float now)
    {
        if (combatDef == null || Spawner.i == null) return;
        for (int rank = 0; rank < 3; rank++)
        for (int i = 0; i < model.Regiments.Count; i++)
        {
            Regiment r = model.Regiments[i];
            if (r.Readiness >= 0.35f || r.UnitIds.Length >= WarGeneralAi.MaxUnitsPerRegiment || (nextReplacementAt.TryGetValue(r.Side, out float due) && now < due)) continue;
            if ((WarOrders.FindSideFront(model, r.Side, r.FrontId)?.Directive.PriorityRank ?? 1) != rank) continue;
            if (!model.TryGetZone(r.ZoneId, out Zone z) || z.Owner != r.Side || z.Supply <= WarSupplyLogic.CutOffSupplyThreshold || !WarSupplyLogic.CanAfford(model, r.Side, WarSupplyLogic.ReplacementCost)) continue;
            FactionHQ hq = FindHqForSide(sideMap, r.Side);
            if (hq == null || !TrySnap(z.X + 45f, z.Z + 45f, out GlobalPosition pos) || !WarSupplyLogic.TrySpendPool(model, r.Side, WarSupplyLogic.ReplacementCost)) continue;
            GroundVehicle unit = Spawner.i.SpawnVehicle(combatDef.unitPrefab, pos, Quaternion.identity, Vector3.zero, hq, "BS_WAR_REPL_" + (nextConvoySerial++), 1f, false, null);
            if (unit != null) { ReplacementSpawnsCount++; nextReplacementAt[r.Side] = now + ReplacementIntervalS; return; }
        }
    }

    private bool TryPickConvoyLink(WarModel model, byte side, out Link chosen, out bool forward)
    {
        chosen = null; forward = true;
        for (int rank = 0; rank < 3; rank++)
        for (int o = 0; o < model.Offensives.Count; o++)
        {
            Offensive off = model.Offensives[o];
            if (off.Side != side || off.PathZoneIds.Length == 0) continue;
            if (off.Phase == WarOffensivePhase.Exhausted || off.Phase == WarOffensivePhase.Cooldown ||
                WarOrders.FindSideFront(model, side, off.FrontId)?.Directive.PriorityRank != rank) continue;
            int targetId = WarGeneralAi.GetCurrentTargetZoneId(model, off);
            for (int l = 0; l < model.Links.Count; l++)
            {
                Link link = model.Links[l];
                if (link.IsSeaOrAirFallback || HasActiveConvoyOnLink(link.Id) || !model.TryGetZone(link.ZoneA, out Zone za) || !model.TryGetZone(link.ZoneB, out Zone zb)) continue;
                if (link.ZoneB == targetId && za.Owner == side) { chosen = link; forward = true; return true; }
                if (link.ZoneA == targetId && zb.Owner == side) { chosen = link; forward = false; return true; }
            }
        }
        for (int l = 0; l < model.Links.Count; l++)
        {
            Link link = model.Links[l];
            if (link.IsSeaOrAirFallback || HasActiveConvoyOnLink(link.Id) || !model.TryGetZone(link.ZoneA, out Zone za) || !model.TryGetZone(link.ZoneB, out Zone zb)) continue;
            if (za.Owner == side && zb.Owner == side) { chosen = link; forward = za.Kind == WarZoneKind.Factory; return true; }
        }
        return false;
    }

    private bool HasActiveConvoyOnLink(int linkId) { for (int i = 0; i < convoys.Count; i++) if (convoys[i].LinkId == linkId) return true; return false; }
    private int CountSideConvoys(byte side) { int n = 0; for (int i = 0; i < convoys.Count; i++) if (convoys[i].Side == side) n++; return n; }

    private static FactionHQ FindHqForSide(WarSideMap sideMap, byte side)
    {
        var hqs = FactionRegistry.GetAllHQs();
        if (hqs != null) foreach (FactionHQ hq in hqs) if (hq != null && sideMap.SideOf(hq) == side) return hq;
        return null;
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
        cachedCatalog = enc; truckDef = combatDef = null;
        if (enc.vehicles == null) return;
        for (int i = 0; i < enc.vehicles.Count; i++)
        {
            VehicleDefinition v = enc.vehicles[i];
            if (v == null || v.unitPrefab == null || v.disabled || !v.unitPrefab.TryGetComponent(out GroundVehicle gv) || gv.UnitCommand == null) continue;
            if (v.vehicleType == VehicleType.TRUCK && (truckDef == null || v.value < truckDef.value)) truckDef = v;
            if ((v.vehicleType == VehicleType.AFV || v.vehicleType == VehicleType.MBT) && (combatDef == null || v.value < combatDef.value)) combatDef = v;
        }
    }
}
