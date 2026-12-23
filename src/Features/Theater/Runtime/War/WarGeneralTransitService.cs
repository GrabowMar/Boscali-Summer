using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain.War;

namespace BoscaliSummer.Features.Theater.Runtime.War;

/// <summary>
/// Server-side physical lifecycle manager for all fixed WarGenerals:
/// - Stationed Ready generals exist as real parked Command Trucks (HLT-FC / Truck2-FC, fallback HQ building).
/// - Road transfers drive the physical Command Truck along terrain/roads to the destination post.
/// - Sea/island transfers switch to a live UH-90 Ibis (UtilityHelo1 / VTOL fallback) flying to the destination LZ.
/// - Destroying the physical Command Truck or Helo marks the general permanently KIA (never respawns).
/// - Checks enemy FactionHQ.trackingDatabase every tick so Tab 4 Intel and VipStrike contracts are strictly FOW-gated.
/// </summary>
internal sealed class WarGeneralTransitService
{
    private const float RoadArrivalRadiusM = 220f;
    private const float HeloArrivalRadiusM = 240f;
    private const float HeloDropAltM = 48f;
    private const float HeloHoverSettleSeconds = 14f;
    private const float HeloLaunchAltM = 120f;
    private const float HeloCruiseMps = 55f;
    private const float RoadOrderIntervalS = 6f;
    private const float RoadDestShiftM = 45f;
    private const float RoadStallSeconds = 180f;
    private const float RoadProgressM = 25f;

    private sealed class GeneralUnitRecord
    {
        public int GeneralId;
        public byte Side;
        public Unit PhysicalUnit;
        public PersistentID PersistentId;
        public int InstanceId;
        public bool IsHelo;
        public bool IsBuildingFallback;
        public GeneralHeloPilotState HeloFlight;
        public GlobalPosition DestGlobal;
        public float NextDestOrderAt;
        public float LastOrderX;
        public float LastOrderZ;
        public float NearLzSince;
        public float ProgressX;
        public float ProgressZ;
        public float ProgressAt;
    }

    private readonly Dictionary<int, GeneralUnitRecord> records = new Dictionary<int, GeneralUnitRecord>(16);
    private readonly Dictionary<PersistentID, int> pidToGeneralId = new Dictionary<PersistentID, int>(16);
    private readonly Dictionary<int, int> instanceToGeneralId = new Dictionary<int, int>(16);
    private readonly List<GeneralUnitRecord> transitScratch = new List<GeneralUnitRecord>(8);
    private Encyclopedia cachedEncyclopedia;
    private AircraftDefinition cachedHeloDef;
    private BuildingDefinition cachedFallbackBuildingDef;

    internal void Reset()
    {
        if (GameAccess.IsServer())
        {
            foreach (GeneralUnitRecord rec in records.Values)
            {
                if (rec.PersistentId.IsValid)
                    GroundControlBridge.RemoveUnit(rec.PersistentId);
            }
        }
        records.Clear();
        pidToGeneralId.Clear();
        instanceToGeneralId.Clear();
        transitScratch.Clear();
        cachedEncyclopedia = null;
        cachedHeloDef = null;
        cachedFallbackBuildingDef = null;
    }

    internal bool IsGeneralUnit(Unit unit) =>
        unit != null &&
        ((unit.persistentID.IsValid && pidToGeneralId.ContainsKey(unit.persistentID)) ||
         instanceToGeneralId.ContainsKey(unit.GetInstanceID()));

    internal bool IsGeneralInstanceId(int instanceId) => instanceToGeneralId.ContainsKey(instanceId);

    internal bool IsGeneralPersistentId(PersistentID pid) => pid.IsValid && pidToGeneralId.ContainsKey(pid);

    internal Unit TryGetPhysicalUnit(int generalId) =>
        records.TryGetValue(generalId, out GeneralUnitRecord rec) && rec.PhysicalUnit != null && !rec.PhysicalUnit.disabled
            ? rec.PhysicalUnit
            : null;

    internal Unit TryGetFrontGeneralUnit(WarModel model, int frontId)
    {
        if (model == null || frontId <= 0) return null;
        for (int i = 0; i < model.Generals.Count; i++)
        {
            WarGeneral g = model.Generals[i];
            if (g.IsAlive && g.AttachmentKind == WarGeneralAttachmentKind.Front && g.AttachmentTargetId == frontId)
                return TryGetPhysicalUnit(g.Id);
        }
        return null;
    }

    /// <summary>
    /// Returns live coordinates of an in-transit road Command Truck for ConvoyEscort brigades.
    /// </summary>
    internal bool TryGetTransitGeneralPosition(byte side, int slotHint, out float x, out float z)
    {
        x = z = 0f;
        if (side == 0 || records.Count == 0) return false;

        transitScratch.Clear();
        foreach (GeneralUnitRecord rec in records.Values)
        {
            if (rec.Side != side || rec.IsHelo || rec.IsBuildingFallback) continue;
            if (rec.PhysicalUnit == null || rec.PhysicalUnit.disabled) continue;
            if (rec.PhysicalUnit is GroundVehicle gv && !gv.GetHoldPosition())
                transitScratch.Add(rec);
        }
        if (transitScratch.Count == 0) return false;

        int idx = Math.Abs(slotHint) % transitScratch.Count;
        GlobalPosition pos = transitScratch[idx].PhysicalUnit.GlobalPosition();
        if (!float.IsFinite(pos.x) || !float.IsFinite(pos.z)) return false;
        x = pos.x;
        z = pos.z;
        return true;
    }

    /// <summary>
    /// Determines whether moving <paramref name="general"/> to (<paramref name="destX"/>, <paramref name="destZ"/>)
    /// requires an airlift helicopter crossing (sea/water gap or disconnected road network).
    /// </summary>
    internal static bool RequiresAirTransit(WarModel model, WarGeneral general, float destX, float destZ)
    {
        if (model == null || general == null) return false;
        float dx = destX - general.X;
        float dz = destZ - general.Z;
        float distSq = dx * dx + dz * dz;
        if (!float.IsFinite(distSq) || distSq < 600f * 600f) return false;

        // Probe water crossings along the straight segment between origin and destination.
        int samples = distSq > 16000f * 16000f ? 7 : 5;
        for (int s = 1; s < samples; s++)
        {
            float t = s / (float)samples;
            float px = general.X + dx * t;
            float pz = general.Z + dz * t;
            if (PathfindingAgent.RaycastTerrain(new GlobalPosition(px, 0f, pz), out RaycastHit hit))
            {
                if (hit.point.y <= Datum.LocalSeaY + 0.5f)
                    return true;
            }
            else
            {
                return true;
            }
        }

        // Check whether nearest zones are separated by sea/air fallback links only.
        int originZone = FindNearestZoneId(model, general.X, general.Z);
        int destZone = FindNearestZoneId(model, destX, destZ);
        if (originZone != 0 && destZone != 0 && originZone != destZone && !HasLandRoute(model, originZone, destZone))
            return true;

        return false;
    }

    /// <summary>
    /// Called every frame from WarSpineService.Update on the server to keep active command helo PilotBaseStates engaged.
    /// </summary>
    internal void TickActiveHelos()
    {
        if (!GameAccess.IsServer() || records.Count == 0) return;
        foreach (GeneralUnitRecord rec in records.Values)
        {
            if (rec.IsHelo && rec.HeloFlight != null && rec.PhysicalUnit is Aircraft heli &&
                heli != null && !heli.disabled)
            {
                rec.HeloFlight.Keep(heli);
            }
        }
    }

    /// <summary>
    /// Server-side 1.5s tick reconciling physical Command Trucks / Command Helos, transit arrival,
    /// unexpected death detection, and Fog-of-War spotting via FactionHQ.trackingDatabase.
    /// </summary>
    internal void Tick(
        WarModel model,
        Func<byte, FactionHQ> findHq,
        Func<byte, FactionHQ, bool> isPrimevaSide,
        float now,
        Action<GroundVehicle, GlobalPosition> scheduleRoadRoute = null)
    {
        if (!GameAccess.IsServer() || model == null || !model.HasGraph || findHq == null) return;
        if (Spawner.i == null || Datum.origin == null) return;

        bool movedAny = false;
        IReadOnlyList<WarGeneral> generals = model.Generals;
        for (int i = 0; i < generals.Count; i++)
        {
            WarGeneral g = generals[i];
            if (!g.IsAlive)
            {
                CleanupRecord(g.Id, despawn: false);
                continue;
            }

            // Unassigned reserve officers do not clutter runways/airbases with parked command trucks.
            if (g.AttachmentKind == WarGeneralAttachmentKind.Unassigned && !g.IsInTransit)
            {
                if (records.ContainsKey(g.Id))
                {
                    CleanupRecord(g.Id, despawn: true);
                    g.PhysicalUnitId = 0;
                    model.MarkCountersDirty();
                }
                continue;
            }

            FactionHQ hq = findHq(g.Side);
            if (hq == null) continue;
            bool isPrimeva = isPrimevaSide != null && isPrimevaSide(g.Side, hq);

            if (records.TryGetValue(g.Id, out GeneralUnitRecord existing))
            {
                if (existing.PhysicalUnit == null || existing.PhysicalUnit.disabled)
                {
                    // Physical vehicle/helo was destroyed (fallback if OnUnitKilled didn't fire first).
                    CleanupRecord(g.Id, despawn: false);
                    if (WarTheaterRules.MarkGeneralKia(model, g.Id))
                        NotifyGeneralKia(model, g);
                    continue;
                }
            }

            float prevX = g.X, prevZ = g.Z;
            switch (g.Status)
            {
                case WarGeneralStatus.Ready:
                    StepStationedGeneral(model, g, hq, isPrimeva);
                    break;
                case WarGeneralStatus.InTransitRoad:
                    StepRoadTransitGeneral(model, g, hq, isPrimeva, now, scheduleRoadRoute);
                    break;
                case WarGeneralStatus.InTransitAir:
                    StepAirTransitGeneral(model, g, hq, isPrimeva, now);
                    break;
            }
            if ((g.X - prevX) * (g.X - prevX) + (g.Z - prevZ) * (g.Z - prevZ) > 144f)
                movedAny = true;
        }

        if (movedAny)
            model.MarkCountersDirty();

        UpdateGeneralSpotting(model, findHq);
    }

    internal bool HandleUnitKilled(WarModel model, Unit victim, byte killerSide, out WarGeneral killedGeneral)
    {
        killedGeneral = null;
        if (model == null || victim == null) return false;

        int generalId = 0;
        if (victim.persistentID.IsValid && pidToGeneralId.TryGetValue(victim.persistentID, out int byPid))
            generalId = byPid;
        else if (instanceToGeneralId.TryGetValue(victim.GetInstanceID(), out int byInst))
            generalId = byInst;

        if (generalId == 0) return false;

        CleanupRecord(generalId, despawn: false);
        killedGeneral = model.FindGeneral(generalId);
        if (killedGeneral == null || !killedGeneral.IsAlive) return false;

        if (WarTheaterRules.MarkGeneralKia(model, generalId, killerSide))
        {
            NotifyGeneralKia(model, killedGeneral);
            return true;
        }
        return false;
    }

    private void StepStationedGeneral(WarModel model, WarGeneral g, FactionHQ hq, bool isPrimeva)
    {
        if (records.TryGetValue(g.Id, out GeneralUnitRecord rec))
        {
            if (rec.IsHelo)
            {
                // Completed airlift: swap helo out for parked Command Truck at destination.
                CleanupRecord(g.Id, despawn: true);
                rec = null;
            }
            else if (rec.PhysicalUnit is GroundVehicle gv && gv != null)
            {
                if (!gv.GetHoldPosition()) gv.SetHoldPosition(true);
                rec.ProgressAt = 0f; // the next transfer times its own stall
                GlobalPosition pos = gv.GlobalPosition();
                if (float.IsFinite(pos.x) && float.IsFinite(pos.z))
                {
                    g.X = pos.x;
                    g.Z = pos.z;
                }
                g.PhysicalUnitId = (int)gv.persistentID.Id;
                return;
            }
            else
            {
                return;
            }
        }

        SpawnCommandTruckOrFallback(model, g, hq, isPrimeva, holdPosition: true);
    }

    private void StepRoadTransitGeneral(
        WarModel model,
        WarGeneral g,
        FactionHQ hq,
        bool isPrimeva,
        float now,
        Action<GroundVehicle, GlobalPosition> scheduleRoadRoute)
    {
        if (records.TryGetValue(g.Id, out GeneralUnitRecord rec))
        {
            if (rec.IsHelo || rec.IsBuildingFallback)
            {
                CleanupRecord(g.Id, despawn: true);
                rec = null;
            }
        }

        if (rec == null)
            rec = SpawnCommandTruckOrFallback(model, g, hq, isPrimeva, holdPosition: false);

        if (rec == null || rec.PhysicalUnit is not GroundVehicle gv || gv == null || rec.IsBuildingFallback)
        {
            // Domain transit timer will complete if terrain blocked physical truck spawn.
            return;
        }

        // Game 0.35: a hold the player orders from the map stops the general's truck until the player lifts it.
        if (gv.GetHoldOrderedByPlayer() || UnitControlState.IsUnitPossessed(gv.persistentID))
        {
            rec.ProgressAt = 0f;
            return;
        }
        if (gv.GetHoldPosition()) gv.SetHoldPosition(false);
        if (gv.persistentID.IsValid)
            GroundControlBridge.SetManagedSupport(gv.persistentID, true);

        GlobalPosition cur = gv.GlobalPosition();
        if (float.IsFinite(cur.x) && float.IsFinite(cur.z))
        {
            g.X = cur.x;
            g.Z = cur.z;
        }
        g.PhysicalUnitId = (int)gv.persistentID.Id;

        float dx = g.DestX - g.X;
        float dz = g.DestZ - g.Z;
        float dist = MathF.Sqrt(dx * dx + dz * dz);

        if (dist <= RoadArrivalRadiusM || g.TransitEtaS <= 0f)
        {
            gv.SetHoldPosition(true);
            WarTheaterRules.CompleteGeneralTransit(model, g.Id);
            return;
        }

        g.TransitEtaS = MathF.Max(2f, dist / WarGeneralCatalog.RoadTransitSpeedMps);

        float movedX = g.X - rec.ProgressX, movedZ = g.Z - rec.ProgressZ;
        if (rec.ProgressAt <= 0f || movedX * movedX + movedZ * movedZ > RoadProgressM * RoadProgressM)
        {
            rec.ProgressX = g.X;
            rec.ProgressZ = g.Z;
            rec.ProgressAt = now;
        }
        else if (now - rec.ProgressAt > RoadStallSeconds)
        {
            // The ETA is rewritten from the distance every tick, so a jammed truck would never arrive by itself.
            CleanupRecord(g.Id, despawn: true);
            g.PhysicalUnitId = 0;
            WarTheaterRules.CompleteGeneralTransit(model, g.Id);
            return;
        }

        bool destMoved = MathF.Abs(rec.LastOrderX - g.DestX) > RoadDestShiftM ||
            MathF.Abs(rec.LastOrderZ - g.DestZ) > RoadDestShiftM;
        if ((destMoved || now >= rec.NextDestOrderAt) && TrySnapDryGround(g.DestX, g.DestZ, out GlobalPosition destSnap))
        {
            rec.DestGlobal = destSnap;
            rec.LastOrderX = g.DestX;
            rec.LastOrderZ = g.DestZ;
            rec.NextDestOrderAt = now + RoadOrderIntervalS;
            if (scheduleRoadRoute != null)
                scheduleRoadRoute(gv, destSnap);
            else if (gv.UnitCommand != null)
                gv.UnitCommand.SetDestination(destSnap, false);
            if (gv.persistentID.IsValid)
                GroundControlBridge.SetDirectDest(gv.persistentID, destSnap);
        }
    }

    private void StepAirTransitGeneral(WarModel model, WarGeneral g, FactionHQ hq, bool isPrimeva, float now)
    {
        if (records.TryGetValue(g.Id, out GeneralUnitRecord rec))
        {
            if (!rec.IsHelo)
            {
                // Embark from road Command Truck onto airlift helicopter.
                CleanupRecord(g.Id, despawn: true);
                rec = null;
            }
        }

        if (rec == null)
            rec = SpawnCommandHelo(model, g, hq);

        if (rec == null || rec.PhysicalUnit is not Aircraft heli || heli == null)
            return;

        rec.HeloFlight?.Keep(heli);
        GlobalPosition cur = heli.GlobalPosition();
        if (float.IsFinite(cur.x) && float.IsFinite(cur.z))
        {
            g.X = cur.x;
            g.Z = cur.z;
        }
        g.PhysicalUnitId = (int)heli.persistentID.Id;

        float dx = g.DestX - g.X;
        float dz = g.DestZ - g.Z;
        float dist = MathF.Sqrt(dx * dx + dz * dz);

        if (dist <= HeloArrivalRadiusM)
        {
            if (rec.NearLzSince <= 0f) rec.NearLzSince = now;
            if (heli.radarAlt <= HeloDropAltM || (now - rec.NearLzSince) >= HeloHoverSettleSeconds)
            {
                CleanupRecord(g.Id, despawn: true);
                WarTheaterRules.CompleteGeneralTransit(model, g.Id);
                SpawnCommandTruckOrFallback(model, g, hq, isPrimeva, holdPosition: true);
                return;
            }
        }
        else
        {
            rec.NearLzSince = 0f;
        }

        g.TransitEtaS = MathF.Max(2f, dist / HeloCruiseMps);
    }

    private GeneralUnitRecord SpawnCommandTruckOrFallback(
        WarModel model, WarGeneral g, FactionHQ hq, bool isPrimeva, bool holdPosition)
    {
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null || !spawner.IsServer) return null;

        if (!TryFindClearSpawn(g.X, g.Z, g.Id, out GlobalPosition spawnPos))
            return null;

        VehicleDefinition truckDef = ResolveCommandTruckDef(g.Side, isPrimeva);
        if (truckDef != null && truckDef.unitPrefab != null)
        {
            Vector3 face = new Vector3(g.DestX - g.X, 0f, g.DestZ - g.Z);
            Quaternion rot = face.sqrMagnitude > 1f
                ? Quaternion.LookRotation(face.normalized, Vector3.up)
                : Quaternion.identity;

            string callsign = "HQ - Gen. " + g.Name;
            GroundVehicle gv = spawner.SpawnVehicle(
                truckDef.unitPrefab, spawnPos, rot, Vector3.zero, hq, callsign, 1f, false, null);
            if (gv != null)
            {
                gv.SetHoldPosition(holdPosition);
                if (gv.persistentID.IsValid)
                    GroundControlBridge.SetManagedSupport(gv.persistentID, true);

                var rec = RegisterRecord(g, gv, isHelo: false, isBuilding: false);
                g.PhysicalUnitId = (int)gv.persistentID.Id;
                model.MarkDirty();
                return rec;
            }
        }

        // Fallback to static HQ building only if command truck definition is unavailable.
        BuildingDefinition bDef = ResolveFallbackBuildingDef();
        if (bDef != null && bDef.unitPrefab != null)
        {
            Vector3 localPos = spawnPos.ToLocalPosition();
            if (GroundPlacement.TryPlace(bDef, localPos, Quaternion.identity, out Vector3 placed))
            {
                Building b = spawner.SpawnBuilding(
                    bDef.unitPrefab, placed.ToGlobalPosition(), Quaternion.identity, hq, null, "HQ - Gen. " + g.Name, false, null);
                if (b != null)
                {
                    var rec = RegisterRecord(g, b, isHelo: false, isBuilding: true);
                    g.PhysicalUnitId = (int)b.persistentID.Id;
                    model.MarkDirty();
                    return rec;
                }
            }
        }

        return null;
    }

    private GeneralUnitRecord SpawnCommandHelo(WarModel model, WarGeneral g, FactionHQ hq)
    {
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null || !spawner.IsServer) return null;

        AircraftDefinition heloDef = ResolveCommandHeloDef();
        if (heloDef == null || heloDef.unitPrefab == null) return null;

        Vector3 startLocal = SnapLocalGround(new GlobalPosition(g.X, 0f, g.Z).ToLocalPosition());
        Vector3 destLocal = SnapLocalGround(new GlobalPosition(g.DestX, 0f, g.DestZ).ToLocalPosition());
        Vector3 flat = destLocal - startLocal;
        flat.y = 0f;
        Quaternion rot = flat.sqrMagnitude > 1f
            ? Quaternion.LookRotation(flat.normalized, Vector3.up)
            : Quaternion.identity;

        Vector3 spawnLocal = new Vector3(startLocal.x, Mathf.Max(startLocal.y, Datum.LocalSeaY) + HeloLaunchAltM, startLocal.z);
        GlobalPosition spawnGlobal = spawnLocal.ToGlobalPosition();
        GlobalPosition destGlobal = destLocal.ToGlobalPosition();

        Aircraft heli = spawner.SpawnAircraft(
            null,
            heloDef.unitPrefab,
            PickUtilityLoadout(heloDef),
            1f,
            default,
            spawnGlobal,
            rot,
            rot * Vector3.forward * 26f,
            null,
            hq,
            "HQ Air - Gen. " + g.Name,
            1f,
            0.7f);

        if (heli == null || heli.pilots == null || heli.pilots.Length == 0 || heli.pilots[0] == null)
        {
            DespawnUnit(heli);
            return null;
        }

        var flight = new GeneralHeloPilotState(heli.pilots[0]);
        flight.SetGoal(destGlobal, "HQ Transfer");
        flight.Keep(heli);

        GeneralUnitRecord rec = RegisterRecord(g, heli, isHelo: true, isBuilding: false);
        rec.HeloFlight = flight;
        rec.DestGlobal = destGlobal;
        g.PhysicalUnitId = (int)heli.persistentID.Id;
        model.MarkDirty();
        return rec;
    }

    private GeneralUnitRecord RegisterRecord(WarGeneral g, Unit unit, bool isHelo, bool isBuilding)
    {
        CleanupRecord(g.Id, despawn: false);
        var rec = new GeneralUnitRecord
        {
            GeneralId = g.Id,
            Side = g.Side,
            PhysicalUnit = unit,
            PersistentId = unit.persistentID,
            InstanceId = unit.GetInstanceID(),
            IsHelo = isHelo,
            IsBuildingFallback = isBuilding,
        };
        records[g.Id] = rec;
        if (rec.PersistentId.IsValid)
            pidToGeneralId[rec.PersistentId] = g.Id;
        instanceToGeneralId[rec.InstanceId] = g.Id;
        return rec;
    }

    private void CleanupRecord(int generalId, bool despawn)
    {
        if (!records.TryGetValue(generalId, out GeneralUnitRecord rec)) return;
        records.Remove(generalId);
        if (rec.PersistentId.IsValid)
        {
            pidToGeneralId.Remove(rec.PersistentId);
            GroundControlBridge.RemoveUnit(rec.PersistentId);
        }
        instanceToGeneralId.Remove(rec.InstanceId);
        if (despawn && rec.PhysicalUnit != null)
            DespawnUnit(rec.PhysicalUnit);
    }

    private void UpdateGeneralSpotting(WarModel model, Func<byte, FactionHQ> findHq)
    {
        var allHqs = FactionRegistry.GetAllHQs();
        if (allHqs == null) return;

        IReadOnlyList<WarGeneral> generals = model.Generals;
        for (int i = 0; i < generals.Count; i++)
        {
            WarGeneral g = generals[i];
            if (!g.IsAlive) continue;

            Unit unit = TryGetPhysicalUnit(g.Id);
            PersistentID pid = unit != null ? unit.persistentID : PersistentID.None;

            foreach (byte enemySide in model.SideStates.Keys)
            {
                if (enemySide == 0 || enemySide == g.Side) continue;
                FactionHQ enemyHq = findHq(enemySide);
                bool spotted = false;
                if (enemyHq != null && unit != null && !unit.disabled)
                {
                    if (pid.IsValid && enemyHq.trackingDatabase != null &&
                        enemyHq.trackingDatabase.TryGetValue(pid, out TrackingInfo ti) && ti != null && ti.Observed())
                    {
                        spotted = true;
                    }
                    else if (enemyHq.IsTargetBeingTracked(unit))
                    {
                        spotted = true;
                    }
                }
                WarReconIntel.SetGeneralSpotted(model, g.Id, enemySide, spotted);
            }
        }
    }

    private static void NotifyGeneralKia(WarModel model, WarGeneral g)
    {
        if (float.IsFinite(g.X) && float.IsFinite(g.Z))
            model.EmitBattleFlare(g.X, g.Z, g.AttachmentTargetId, g.Side, 30f);
        bool enemy = WarState.LocalSide != 0 && g.Side != WarState.LocalSide;
        string lost = $"{g.RankTitle} {g.Name} KIA. Permanently lost!", taken = $"Enemy {g.RankTitle} {g.Name} killed";
        string msg = enemy ? taken : lost;
        WarState.RecordCausalFeedback(msg, model.GameTime);
        if (HudBus.Bound)
            HudBus.Notice("theater", enemy ? HudTone.Ready : HudTone.Warning, msg, null);
        byte side = g.Side;
        WarSpineService.NotifyPeers(s => s == side, HudTone.Warning, lost);
        WarSpineService.NotifyPeers(s => s != 0 && s != side, HudTone.Ready, taken);
    }

    private VehicleDefinition ResolveCommandTruckDef(byte side, bool isPrimeva)
    {
        Encyclopedia enc = Encyclopedia.i;
        if (enc == null || enc.vehicles == null) return null;

        string[] keys = WarBrigadeCatalog.GetCommandTruckKeys(side, isPrimeva);
        for (int k = 0; k < keys.Length; k++)
        {
            string wanted = keys[k];
            for (int i = 0; i < enc.vehicles.Count; i++)
            {
                VehicleDefinition v = enc.vehicles[i];
                if (v == null || v.disabled || v.unitPrefab == null) continue;
                if (string.Equals(v.jsonKey, wanted, StringComparison.OrdinalIgnoreCase) &&
                    v.unitPrefab.TryGetComponent(out GroundVehicle gv) && gv.UnitCommand != null)
                    return v;
            }
        }

        for (int i = 0; i < enc.vehicles.Count; i++)
        {
            VehicleDefinition v = enc.vehicles[i];
            if (v == null || v.disabled || v.unitPrefab == null || v.vehicleType != VehicleType.TRUCK) continue;
            if (!WarBrigadeCatalog.IsExcludedVehicle(v.jsonKey) &&
                WarBrigadeCatalog.BelongsToFactionFamily(side, v.jsonKey, isPrimeva) &&
                v.unitPrefab.TryGetComponent(out GroundVehicle gv) && gv.UnitCommand != null)
                return v;
        }
        return null;
    }

    private AircraftDefinition ResolveCommandHeloDef()
    {
        Encyclopedia enc = Encyclopedia.i;
        if (enc == null || enc.aircraft == null) return null;
        if (ReferenceEquals(enc, cachedEncyclopedia) && cachedHeloDef != null)
            return cachedHeloDef;

        cachedEncyclopedia = enc;
        cachedHeloDef = null;
        string[] keys = WarBrigadeCatalog.SeaCrossingHeloKeys;
        for (int k = 0; k < keys.Length; k++)
        {
            string wanted = keys[k];
            for (int i = 0; i < enc.aircraft.Count; i++)
            {
                AircraftDefinition a = enc.aircraft[i];
                if (a == null || a.disabled || a.unitPrefab == null) continue;
                if (string.Equals(a.jsonKey, wanted, StringComparison.OrdinalIgnoreCase))
                {
                    cachedHeloDef = a;
                    return a;
                }
            }
        }
        for (int i = 0; i < enc.aircraft.Count; i++)
        {
            AircraftDefinition a = enc.aircraft[i];
            if (a != null && !a.disabled && a.unitPrefab != null &&
                a.aircraftParameters != null && a.aircraftParameters.takeoffSpeed < 5f)
            {
                cachedHeloDef = a;
                return a;
            }
        }
        return null;
    }

    private BuildingDefinition ResolveFallbackBuildingDef()
    {
        Encyclopedia enc = Encyclopedia.i;
        if (enc == null || enc.buildings == null) return null;
        if (ReferenceEquals(enc, cachedEncyclopedia) && cachedFallbackBuildingDef != null)
            return cachedFallbackBuildingDef;

        cachedFallbackBuildingDef = null;
        int count = Math.Min(256, enc.buildings.Count);
        for (int i = 0; i < count; i++)
        {
            BuildingDefinition c = enc.buildings[i];
            if (c != null && (c.buildingType == BuildingType.DEP || c.buildingType == BuildingType.FAC || c.buildingType == BuildingType.HGR) &&
                GroundPlacement.Usable(c) && c.unitPrefab.GetComponent<Building>() != null &&
                (cachedFallbackBuildingDef == null || c.value < cachedFallbackBuildingDef.value))
                cachedFallbackBuildingDef = c;
        }
        return cachedFallbackBuildingDef;
    }

    private static Loadout PickUtilityLoadout(AircraftDefinition def)
    {
        StandardLoadout[] std = def != null && def.aircraftParameters != null ? def.aircraftParameters.StandardLoadouts : null;
        if (std == null) return null;
        for (int i = 0; i < std.Length; i++)
            if (std[i] != null && !std[i].disabled && std[i].loadout != null)
                return std[i].loadout;
        return null;
    }

    private static bool TryFindClearSpawn(float centerX, float centerZ, int seed, out GlobalPosition pos)
    {
        pos = default;
        if (!float.IsFinite(centerX) || !float.IsFinite(centerZ)) return false;

        // Prefer road network points near the zone first.
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        if (level != null && level.roadNetwork != null &&
            level.roadNetwork.TryGetNearestPoint(new GlobalPosition(centerX, 0f, centerZ), out GlobalPosition roadPt, out _, out _))
        {
            float rdx = roadPt.x - centerX;
            float rdz = roadPt.z - centerZ;
            if (rdx * rdx + rdz * rdz <= 1600f * 1600f && TrySnapDryGround(roadPt.x, roadPt.z, out pos))
                return true;
        }

        for (int attempt = 0; attempt < 8; attempt++)
        {
            float angle = ((seed * 1.618f) + attempt * 0.7854f) * Mathf.PI;
            float radius = 90f + attempt * 40f;
            if (TrySnapDryGround(centerX + Mathf.Sin(angle) * radius, centerZ + Mathf.Cos(angle) * radius, out pos))
                return true;
        }
        return TrySnapDryGround(centerX, centerZ, out pos);
    }

    private static bool TrySnapDryGround(float x, float z, out GlobalPosition pos)
    {
        pos = default;
        if (!float.IsFinite(x) || !float.IsFinite(z)) return false;
        if (!PathfindingAgent.RaycastTerrain(new GlobalPosition(x, 0f, z), out RaycastHit hit)) return false;
        if (hit.point.y <= Datum.LocalSeaY + 0.5f || hit.normal.y < 0.55f) return false;
        pos = hit.point.ToGlobalPosition();
        return true;
    }

    private static Vector3 SnapLocalGround(Vector3 localPos)
    {
        Vector3 probe = new Vector3(localPos.x, Datum.LocalSeaY + 4000f, localPos.z);
        if (Physics.Raycast(probe, Vector3.down, out RaycastHit hit, 8000f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
            return new Vector3(localPos.x, Mathf.Max(hit.point.y, Datum.LocalSeaY), localPos.z);
        return new Vector3(localPos.x, Mathf.Max(localPos.y, Datum.LocalSeaY), localPos.z);
    }

    private static void DespawnUnit(Unit unit)
    {
        if (unit == null || !GameAccess.IsServer() || (unit is Aircraft flown && flown.Player != null)) return;
        if (NetworkManagerNuclearOption.i == null || NetworkManagerNuclearOption.i.ServerObjectManager == null) return;
        try
        {
            NetworkManagerNuclearOption.i.ServerObjectManager.Destroy(unit.Identity, true);
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("War.GeneralDespawn", ex);
        }
    }

    private static int FindNearestZoneId(WarModel model, float x, float z)
    {
        int best = 0;
        float bestD2 = float.MaxValue;
        for (int i = 0; i < model.Zones.Count; i++)
        {
            Zone zn = model.Zones[i];
            float dx = zn.X - x;
            float dz = zn.Z - z;
            float d2 = dx * dx + dz * dz;
            if (d2 < bestD2) { bestD2 = d2; best = zn.Id; }
        }
        return best;
    }

    private static bool HasLandRoute(WarModel model, int fromZoneId, int toZoneId)
    {
        var visited = new HashSet<int> { fromZoneId };
        var queue = new Queue<int>();
        queue.Enqueue(fromZoneId);
        while (queue.Count > 0)
        {
            int cur = queue.Dequeue();
            if (cur == toZoneId) return true;
            if (!model.TryGetZone(cur, out Zone cz)) continue;
            for (int i = 0; i < cz.LinkIds.Length; i++)
            {
                if (!model.TryGetLink(cz.LinkIds[i], out Link l) || l.IsSeaOrAirFallback) continue;
                int next = l.ZoneA == cur ? l.ZoneB : l.ZoneA;
                if (visited.Add(next)) queue.Enqueue(next);
            }
        }
        return false;
    }

    private sealed class GeneralHeloPilotState : PilotBaseState
    {
        private const float SettleRadiusM = 280f;
        private const float ApproachFloorM = 35f;
        private float hoverHeight = 20f;

        internal GlobalPosition Goal { get; private set; }

        internal GeneralHeloPilotState(Pilot ownerPilot)
        {
            Initialize(ownerPilot);
            pilot = ownerPilot;
        }

        internal void SetGoal(GlobalPosition goal, string label)
        {
            Goal = goal;
            stateDisplayName = label;
        }

        internal void Keep(Aircraft heli)
        {
            // A takeover puts a player on the aircraft; it takes no unit control lease.
            if (heli == null || heli.Player != null) return;
            Pilot p = heli.pilots != null && heli.pilots.Length > 0 ? heli.pilots[0] : null;
            if (p != null && !ReferenceEquals(p.currentState, this))
                p.SwitchState(this);
        }

        public override void EnterState(Pilot p)
        {
            pilot = p;
            aircraft = p != null ? p.aircraft : null;
            if (aircraft == null) return;
            controlInputs = aircraft.GetInputs();
            aircraft.SetFlightAssistToDefault();
            aircraft.SetGear(false);
        }

        public override void UpdateState(Pilot p) { }
        public override void LeaveState() { }

        public override void FixedUpdateState(Pilot p)
        {
            if (aircraft == null || aircraft.autopilot == null) return;
            Vector3 to = Goal - aircraft.GlobalPosition();
            to.y = 0f;
            float dist = to.magnitude;
            AircraftParameters parms = aircraft.GetAircraftParameters();
            float alt = parms != null ? parms.minimumRadarAlt : 50f;
            if (dist < 1500f) alt = Mathf.Max(alt * 0.35f, ApproachFloorM);

            bool gear = dist < 1000f;
            if (aircraft.gearDeployed != gear) aircraft.SetGear(gear);
            aircraft.SetFlightAssist(enabled: true);

            if (dist >= SettleRadiusM)
            {
                ControlsFilter filter = aircraft.GetControlsFilter();
                if (aircraft.IsAutoHoverEnabled() && filter != null)
                    filter.SetAutoHover(enabled: false);
                hoverHeight = 20f;
                aircraft.autopilot.AutoAim(Goal, alt, Vector3.zero, Vector3.zero, followTerrain: dist > 200f);
                return;
            }

            if (!aircraft.IsAutoHoverEnabled())
            {
                ControlsFilter filter = aircraft.GetControlsFilter();
                if (filter != null) filter.SetAutoHover(enabled: true);
                aircraft.SetFlightAssist(enabled: false);
            }

            hoverHeight = dist > 25f ? 20f : Mathf.Max(2f, hoverHeight - 2f * Time.fixedDeltaTime);
            Vector3 facing = dist > 50f
                ? Goal - aircraft.GlobalPosition()
                : (aircraft.cockpit != null && aircraft.cockpit.xform != null ? aircraft.cockpit.xform.forward : aircraft.transform.forward);
            aircraft.autopilot.Hover(Goal, hoverHeight, facing);
        }
    }
}
