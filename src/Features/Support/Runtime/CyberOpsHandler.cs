using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Support.Domain;

namespace BoscaliSummer.Features.Support.Runtime;

internal sealed class CyberOpsHandler : IOpsFamilyHandler
{
    private struct ActiveZoneOp
    {
        public int SiteId;
        public int ZoneId;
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

    internal static void ClearStaticRefs() => staticOps = null;

    private OpsService ops;
    private HudLineHandle jamHudHandle;
    private string lastHudText = string.Empty;

    public WarOpsFamily Family => WarOpsFamily.Cyber;

    internal static bool HasActiveAdNetDown => activeAdNetDown.Count > 0;
    internal static bool HasActiveBlackouts => activeBlackouts.Count > 0;

    public void Initialize(OpsService opsService)
    {
        ops = opsService;
        staticOps = opsService;
    }

    public void Reset()
    {
        activeAdNetDown.Clear();
        activeBlackouts.Clear();
        if (jamHudHandle != null)
        {
            jamHudHandle.Release();
            jamHudHandle = null;
        }
        lastHudText = string.Empty;
    }

    public void Tick(float dt, float now)
    {
        if (ops == null) return;
        PruneExpired(WarState.GameTime);
        UpdateLocalPlayerHud();
    }

    public void OnSiteDestroyed(int siteId)
    {
        RemoveSiteEntries(activeAdNetDown, siteId);
        RemoveSiteEntries(activeBlackouts, siteId);
        UpdateLocalPlayerHud();
    }

    public bool TryExecute(OpsActionContext ctx, out string causalSentence)
    {
        float until = ctx.GameTime + ctx.Def.DurationS;
        switch (ctx.Def.ActionId)
        {
            case WarOpsActionId.JamRadar:
                OpsService.ApplyDefaultZoneEffect(ctx);
                // A jammer is a loud emitter: the enemy gets a fix on the truck.
                OpsService.RevealToEnemies(ctx.OwnerHq, ctx.SiteUnit);
                causalSentence = $"EW truck jamming {ctx.TargetName}. Radar -45% for {(int)MathF.Round(ctx.Def.DurationS)}s, truck exposed";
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
                if (ctx.Def.Mode == 1) Blackout(ctx, ctx.ZoneId, ctx.TargetX, ctx.TargetZ, ctx.TargetRadiusM);
                causalSentence = $"{ctx.TargetName} · {(ctx.Def.Mode == 1 ? "launch and data nets" : "launch net")} down for {(int)MathF.Round(ctx.Def.DurationS)}s";
                return true;

            case WarOpsActionId.CommsBlackout:
                string sectors = ctx.TargetName;
                var penalised = new HashSet<int>(); // the two sectors can share a group: one readiness penalty each
                if (ctx.Def.Mode == 1)
                {
                    if (!WarState.TryGetZone(ctx.ZoneId, out WarZoneView origin) ||
                        !OpsOrders.TryRelay(WarState.Snapshot, ctx.Side, origin, out WarZoneView relay))
                    {
                        causalSentence = "No hostile relay connected to this sector";
                        return false;
                    }
                    Blackout(ctx, relay.Id, relay.X, relay.Z, OpsOrders.EffectRadiusM(ctx.Def, relay.RadiusM), penalised);
                    sectors += " + " + relay.Name;
                }
                Blackout(ctx, ctx.ZoneId, ctx.TargetX, ctx.TargetZ, ctx.TargetRadiusM, penalised);
                causalSentence = $"Comms blackout over {sectors} · {(int)MathF.Round(ctx.Def.DurationS)}s";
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
        // A pilot keeps their own radar picture: the blackout takes what others would have sent them.
        if (detector is Missile || detector is Aircraft aircraft && aircraft.Player != null) return false;

        byte victimSide = staticOps.SideOf(detector.NetworkHQ);
        if (victimSide == 0) return false;

        GlobalPosition pos = detector.GlobalPosition();
        return IsUnitInActiveOp(activeBlackouts, victimSide, pos.x, pos.z, WarState.GameTime);
    }

    internal static bool IsPointUnderHostileCyberOp(byte victimSide, float x, float z, float extraMarginM, float gameTime)
    {
        float until = GetHostileCyberOpUntil(victimSide, x, z, extraMarginM, gameTime);
        return until > 0f && until > gameTime;
    }

    internal static float GetHostileCyberOpUntil(byte victimSide, float x, float z, float extraMarginM, float gameTime)
    {
        if (victimSide == 0) return 0f;
        float best = MaxCyberOpUntil(activeBlackouts, victimSide, x, z, extraMarginM, gameTime);
        float ad = MaxCyberOpUntil(activeAdNetDown, victimSide, x, z, extraMarginM, gameTime);
        return ad > best ? ad : best;
    }

    private static float MaxCyberOpUntil(List<ActiveZoneOp> opsList, byte victimSide, float x, float z, float extraMarginM, float gameTime)
    {
        float best = 0f;
        for (int i = 0; i < opsList.Count; i++)
        {
            ActiveZoneOp op = opsList[i];
            if (op.AttackerSide == victimSide || gameTime >= op.UntilGameTime) continue;
            float r = MathF.Sqrt(MathF.Max(0f, op.RadiusSq)) + extraMarginM;
            float dx = x - op.X, dz = z - op.Z;
            if (dx * dx + dz * dz <= r * r && op.UntilGameTime > best)
                best = op.UntilGameTime;
        }
        return best;
    }

    internal void UpdateLocalPlayerHud()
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
            msg = "COMMS BLACKOUT. DATALINK SEVERED";
            tone = HudTone.Warning;
        }
        else if (ops.IsJammed(localSide, p, p))
        {
            msg = "ECM JAMMING. RADAR DEGRADED";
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

        if (!string.Equals(lastHudText, msg, StringComparison.Ordinal))
        {
            lastHudText = msg;
            HudBus.Notice("support", tone, msg, null);
        }
    }

    private void ClearHudWarning()
    {
        if (jamHudHandle != null && !string.IsNullOrEmpty(lastHudText))
            jamHudHandle.Clear();
        lastHudText = string.Empty;
    }

    private static void Blackout(in OpsActionContext ctx, int zoneId, float x, float z, float radius, HashSet<int> penalised = null)
    {
        WarSnapshotView snap = WarState.Snapshot;
        float until = ctx.GameTime + ctx.Def.DurationS;
        float rSq = radius * radius;
        WarState.AddOrUpdateEffect(new WarEffectSpec
        {
            SourceId = ctx.SourceId, TargetKind = WarEffectTargetKind.Zone, TargetId = zoneId,
            Stat = OpsDefinitions.CommsBlackoutStat, Op = WarEffectOp.Freeze, UntilGameTime = until,
            Label = OpsDefinitions.CommsBlackoutTag,
        });
        UpsertZoneOp(activeBlackouts, new ActiveZoneOp
        {
            SiteId = ctx.Site.Id, ZoneId = zoneId, AttackerSide = ctx.Side, ActionId = WarOpsActionId.CommsBlackout,
            X = x, Z = z, RadiusSq = rSq, UntilGameTime = until,
        });

        WarGroupView[] groups = snap.Groups;
        if (groups == null || groups.Length == 0) return;
        for (int i = 0; i < groups.Length; i++)
        {
            WarGroupView g = groups[i];
            if (g.Side == 0 || g.Side == ctx.Side) continue;
            float dx = g.X - x;
            float dz = g.Z - z;
            if (g.TargetZoneId != zoneId && dx * dx + dz * dz > rSq) continue;
            if (penalised != null && !penalised.Add(g.Id)) continue;
            WarState.AddOrUpdateEffect(new WarEffectSpec
            {
                SourceId = ctx.SourceId,
                TargetKind = WarEffectTargetKind.Group,
                TargetId = g.Id,
                Stat = "readiness",
                Op = WarEffectOp.Multiply,
                Factor = 0.25f,
                UntilGameTime = until,
                Label = OpsDefinitions.CommsBlackoutTag,
            });
        }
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
            if (list[i].SiteId == entry.SiteId && list[i].ZoneId == entry.ZoneId)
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
