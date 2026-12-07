using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Support.Domain;

namespace BoscaliSummer.Features.Support.Runtime;

internal sealed class CyberOpsHandler : IOpsFamilyHandler
{
    private static readonly string[] EwTruckKeys = { "HLT-R", "Truck2-R", "RadarContainer1" };
    private static readonly string[] DataCenterKeys = { "RadarContainer1", "HLT-R", "Truck2-R" };

    private struct ActiveZoneOp
    {
        public int SiteId;
        public byte AttackerSide;
        public WarOpsActionId ActionId;
        public float X;
        public float Z;
        public float RadiusSq;
        public float UntilGameTime;
    }

    private static readonly List<ActiveZoneOp> activeAdNetDown = new List<ActiveZoneOp>(8);
    private static readonly List<ActiveZoneOp> activeBlackouts = new List<ActiveZoneOp>(8);
    private static OpsService staticOps;

    private OpsService ops;
    private VehicleDefinition ewTruckDef;
    private VehicleDefinition dataCenterDef;
    private Encyclopedia cachedEncyclopedia;
    private HudLineHandle jamHudHandle;
    private string lastHudText = string.Empty;
    private float nextHudWarnAt;

    public WarOpsFamily Family => WarOpsFamily.Cyber;

    internal static bool HasActiveAdNetDown => activeAdNetDown.Count > 0;
    internal static bool HasActiveBlackouts => activeBlackouts.Count > 0;

    public void Initialize(OpsService opsService)
    {
        ops = opsService;
        staticOps = opsService;
        ops.RegisterSiteFactory(WarOpsSiteKind.EwTruck, TrySpawnEwTruck);
        ops.RegisterSiteFactory(WarOpsSiteKind.DataCenter, TrySpawnDataCenter);
    }

    public void Reset()
    {
        activeAdNetDown.Clear();
        activeBlackouts.Clear();
        cachedEncyclopedia = null;
        ewTruckDef = null;
        dataCenterDef = null;
        if (jamHudHandle != null)
        {
            jamHudHandle.Release();
            jamHudHandle = null;
        }
        lastHudText = string.Empty;
        nextHudWarnAt = 0f;
    }

    public void Tick(float dt, float now)
    {
        if (ops == null) return;
        EnsureDefs();
        SpawnMissingSites();
        PruneExpired(WarState.GameTime);
        UpdateLocalPlayerHud(now);
    }

    public void OnSiteDestroyed(int siteId)
    {
        RemoveSiteEntries(activeAdNetDown, siteId);
        RemoveSiteEntries(activeBlackouts, siteId);
        UpdateLocalPlayerHud(Time.unscaledTime);
    }

    public bool TryExecute(OpsActionContext ctx, out string causalSentence)
    {
        float until = ctx.GameTime + ctx.Def.DurationS;
        switch (ctx.Def.ActionId)
        {
            case WarOpsActionId.JamRadar:
                OpsService.ApplyDefaultZoneEffect(ctx);
                causalSentence = $"EW truck jamming {ctx.TargetName} (-45% radar for {(int)MathF.Round(ctx.Def.DurationS)}s)";
                return true;

            case WarOpsActionId.AdNetDown:
                OpsService.ApplyDefaultZoneEffect(ctx);
                UpsertZoneOp(activeAdNetDown, new ActiveZoneOp
                {
                    SiteId = ctx.Site.Id,
                    AttackerSide = ctx.Side,
                    ActionId = WarOpsActionId.AdNetDown,
                    X = ctx.TargetX,
                    Z = ctx.TargetZ,
                    RadiusSq = ctx.TargetRadiusM * ctx.TargetRadiusM,
                    UntilGameTime = until,
                });
                causalSentence = $"Data center cyber-hit on {ctx.TargetName} — SAM net suppressed {(int)MathF.Round(ctx.Def.DurationS)}s";
                return true;

            case WarOpsActionId.CommsBlackout:
                OpsService.ApplyDefaultZoneEffect(ctx);
                ApplyBlackoutToRegimentsInZone(ctx);
                UpsertZoneOp(activeBlackouts, new ActiveZoneOp
                {
                    SiteId = ctx.Site.Id,
                    AttackerSide = ctx.Side,
                    ActionId = WarOpsActionId.CommsBlackout,
                    X = ctx.TargetX,
                    Z = ctx.TargetZ,
                    RadiusSq = ctx.TargetRadiusM * ctx.TargetRadiusM,
                    UntilGameTime = until,
                });
                causalSentence = $"Comms blackout over {ctx.TargetName} — C2 & datalink severed {(int)MathF.Round(ctx.Def.DurationS)}s";
                return true;

            default:
                causalSentence = string.Empty;
                return false;
        }
    }

    internal static bool IsSamLaunchBlocked(Unit owner)
    {
        if (owner == null || owner.disabled || owner.NetworkHQ == null || staticOps == null) return false;
        if (owner is Aircraft || owner is Missile) return false;

        bool isSam = false;
        if (owner.definition is VehicleDefinition vd)
            isSam = vd.vehicleType == VehicleType.R_SAM || vd.vehicleType == VehicleType.IR_SAM || vd.vehicleType == VehicleType.AAA;
        else if (owner.definition is BuildingDefinition bd)
            isSam = bd.buildingType == BuildingType.DEF;
        if (!isSam) return false;

        byte victimSide = staticOps.SideOf(owner.NetworkHQ);
        if (victimSide == 0) return false;

        GlobalPosition pos = owner.GlobalPosition();
        return IsUnitInActiveOp(activeAdNetDown, victimSide, pos.x, pos.z, WarState.GameTime);
    }

    internal static bool IsTrackShareBlocked(Unit detector)
    {
        if (detector == null || detector.disabled || detector.NetworkHQ == null || staticOps == null) return false;
        if (detector is Missile) return false;

        byte victimSide = staticOps.SideOf(detector.NetworkHQ);
        if (victimSide == 0) return false;

        GlobalPosition pos = detector.GlobalPosition();
        return IsUnitInActiveOp(activeBlackouts, victimSide, pos.x, pos.z, WarState.GameTime);
    }

    internal void UpdateLocalPlayerHud(float now)
    {
        if (Application.isBatchMode || !HudBus.Bound) return;
        byte localSide = WarState.LocalSide;
        if (localSide == 0 || !GameManager.GetLocalAircraft(out Aircraft ac) || ac == null || ac.disabled)
        {
            ClearHudWarning();
            return;
        }

        GlobalPosition p = ac.GlobalPosition();
        float gt = WarState.GameTime;
        string msg = null;
        HudTone tone = HudTone.Caution;

        if (IsUnitInActiveOp(activeBlackouts, localSide, p.x, p.z, gt) ||
            IsZoneEffectActiveForSide(OpsDefinitions.CommsBlackoutTag, localSide, p.x, p.z, gt))
        {
            msg = "COMMS BLACKOUT — DATALINK SEVERED";
            tone = HudTone.Warning;
        }
        else if (IsUnitInActiveOp(activeAdNetDown, localSide, p.x, p.z, gt) ||
            IsZoneEffectActiveForSide(OpsDefinitions.JamRadarTag, localSide, p.x, p.z, gt) ||
            IsZoneEffectActiveForSide(OpsDefinitions.AdNetDownTag, localSide, p.x, p.z, gt))
        {
            msg = "ECM JAMMING — RADAR DEGRADED";
            tone = HudTone.Warning;
        }

        if (string.IsNullOrEmpty(msg))
        {
            ClearHudWarning();
            return;
        }

        if (jamHudHandle == null)
            jamHudHandle = HudBus.Acquire(this, "support", "cyber_jam");
        jamHudHandle.Set(tone, msg, null, -1f);

        if (!string.Equals(lastHudText, msg, StringComparison.Ordinal) || now >= nextHudWarnAt)
        {
            lastHudText = msg;
            nextHudWarnAt = now + 20f;
            HudBus.Notice("support", tone, msg, null);
        }
    }

    private void ClearHudWarning()
    {
        if (jamHudHandle != null && !string.IsNullOrEmpty(lastHudText))
            jamHudHandle.Clear();
        lastHudText = string.Empty;
    }

    private static void ApplyBlackoutToRegimentsInZone(in OpsActionContext ctx)
    {
        WarSnapshotView snap = WarState.Snapshot;
        IReadOnlyList<WarRegimentView> regs = snap.Regiments;
        float until = ctx.GameTime + ctx.Def.DurationS;
        for (int i = 0; i < regs.Count; i++)
        {
            WarRegimentView r = regs[i];
            if (r.Side == 0 || r.Side == ctx.Side || r.ZoneId != ctx.ZoneId) continue;
            WarState.AddOrUpdateEffect(new WarEffectSpec
            {
                SourceId = ctx.SourceId,
                TargetKind = WarEffectTargetKind.Regiment,
                TargetId = r.Id,
                Stat = "readiness",
                Op = WarEffectOp.Multiply,
                Factor = 0.25f,
                UntilGameTime = until,
                Label = OpsDefinitions.CommsBlackoutTag,
            });
        }
    }

    private void SpawnMissingSites()
    {
        var hqs = FactionRegistry.GetAllHQs();
        if (hqs == null) return;

        foreach (FactionHQ hq in hqs)
        {
            if (hq == null) continue;
            byte side = ops.SideOf(hq);
            if (side == 0) continue;

            if (ewTruckDef != null && !ops.HasSiteOfKind(side, WarOpsSiteKind.EwTruck) &&
                !ops.IsReplenishPending(side, WarOpsSiteKind.EwTruck))
                TrySpawnEwTruck(side, 0);

            if (dataCenterDef != null && !ops.HasSiteOfKind(side, WarOpsSiteKind.DataCenter) &&
                !ops.IsReplenishPending(side, WarOpsSiteKind.DataCenter))
                TrySpawnDataCenter(side, 0);
        }
    }

    private bool TrySpawnEwTruck(byte side, int preferredZoneId) =>
        TrySpawnCyberVehicle(side, preferredZoneId, WarOpsSiteKind.EwTruck, ewTruckDef, frontPreferred: true, "BS_OPS_EW_");

    private bool TrySpawnDataCenter(byte side, int preferredZoneId) =>
        TrySpawnCyberVehicle(side, preferredZoneId, WarOpsSiteKind.DataCenter, dataCenterDef, frontPreferred: false, "BS_OPS_DC_");

    private bool TrySpawnCyberVehicle(
        byte side, int preferredZoneId, WarOpsSiteKind kind, VehicleDefinition def, bool frontPreferred, string namePrefix)
    {
        if (ops == null || def == null || Spawner.i == null) return false;
        FactionHQ hq = ops.FindHqForSide(side);
        if (hq == null) return false;

        WarZoneView zone = default;
        bool hasZone = preferredZoneId > 0 && WarState.TryGetZone(preferredZoneId, out zone) && zone.Owner == side;
        if (!hasZone)
        {
            WarSnapshotView snap = WarState.Snapshot;
            hasZone = frontPreferred
                ? OpsService.TryPickFrontSpawnZone(snap, side, out zone)
                : OpsService.TryPickRearSpawnZone(snap, side, out zone);
        }
        if (!hasZone) return false;

        if (!OpsService.TryFindSpawnSpot(zone.X, zone.Z, out GlobalPosition pos)) return false;

        GroundVehicle unit = Spawner.i.SpawnVehicle(
            def.unitPrefab, pos, Quaternion.identity, Vector3.zero, hq,
            namePrefix + side + "_" + (ops.SitesSpawnedCount + 1), 1f, true, null);
        if (unit == null) return false;

        unit.SetHoldPosition(true);
        OpsSiteRecord rec = ops.RegisterSite(side, kind, zone.Id, unit, pos.x, pos.z, tracksUnit: true);
        ops.Logger?.LogInfo($"[Support.Cyber] Spawned side-{side} {OpsDefinitions.SiteLabel(kind)} #{rec.Id} near {zone.Name}");
        return true;
    }

    private void EnsureDefs()
    {
        Encyclopedia enc = Encyclopedia.i;
        if (enc == null || ReferenceEquals(enc, cachedEncyclopedia)) return;
        cachedEncyclopedia = enc;
        ewTruckDef = OpsService.FindVehicleDef(EwTruckKeys, VehicleType.RDR, VehicleType.TRUCK);
        dataCenterDef = OpsService.FindVehicleDef(DataCenterKeys, VehicleType.RDR, VehicleType.TRUCK);
    }

    private static bool IsZoneEffectActiveForSide(string effectTag, byte localSide, float x, float z, float gameTime)
    {
        if (!WarState.Available) return false;
        IReadOnlyList<WarEffectView> effects = WarState.Snapshot.Effects;
        for (int i = 0; i < effects.Count; i++)
        {
            WarEffectView e = effects[i];
            if (e.TargetKind != WarEffectTargetKind.Zone) continue;
            if (e.UntilGameTime > 0f && gameTime >= e.UntilGameTime) continue;
            if (!string.Equals(e.Label, effectTag, StringComparison.Ordinal)) continue;
            if (!WarState.TryGetZone(e.TargetId, out WarZoneView zv) || zv.Owner != localSide) continue;
            float r = MathF.Max(zv.RadiusM, 5000f);
            float dx = x - zv.X;
            float dz = z - zv.Z;
            if (dx * dx + dz * dz <= r * r) return true;
        }
        return false;
    }

    private static bool IsUnitInActiveOp(List<ActiveZoneOp> list, byte victimSide, float x, float z, float gameTime)
    {
        for (int i = 0; i < list.Count; i++)
        {
            ActiveZoneOp op = list[i];
            if (op.AttackerSide == victimSide) continue;
            if (op.UntilGameTime > 0f && gameTime >= op.UntilGameTime) continue;
            float dx = x - op.X;
            float dz = z - op.Z;
            if (dx * dx + dz * dz <= op.RadiusSq) return true;
        }
        return false;
    }

    private static void UpsertZoneOp(List<ActiveZoneOp> list, in ActiveZoneOp entry)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].SiteId == entry.SiteId)
            {
                list[i] = entry;
                return;
            }
        }
        list.Add(entry);
    }

    private static void RemoveSiteEntries(List<ActiveZoneOp> list, int siteId)
    {
        for (int i = list.Count - 1; i >= 0; i--)
        {
            if (list[i].SiteId == siteId) list.RemoveAt(i);
        }
    }

    private static void PruneExpired(float gameTime)
    {
        for (int i = activeAdNetDown.Count - 1; i >= 0; i--)
            if (gameTime >= activeAdNetDown[i].UntilGameTime) activeAdNetDown.RemoveAt(i);
        for (int i = activeBlackouts.Count - 1; i >= 0; i--)
            if (gameTime >= activeBlackouts[i].UntilGameTime) activeBlackouts.RemoveAt(i);
    }
}
