using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Support.Domain;

namespace BoscaliSummer.Features.Support.Runtime;

/// <summary>
/// Carries out JAM RADAR, AD NET DOWN and BLACKOUT on the host, answers which SAM and AAA may not fire and which units may
/// not share tracks, and warns a jammed player on the HUD.
/// </summary>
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
    /// <summary>What a pilot hears of first where nets overlap: the launch net takes the radar jam with it.</summary>
    private static readonly WarOpsActionId[] Nets = { WarOpsActionId.AdNetDown, WarOpsActionId.JamRadar, WarOpsActionId.CommsBlackout };
    /// <summary>A jet covers about this much ground while a net is down, so its pilot hears of the gap from this far out.</summary>
    private const float GapNoticeM = 8000f;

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
                causalSentence = $"{ctx.TargetName} · {(ctx.Def.Mode == 1 ? "launch and data nets" : "launch net")} down for {(int)MathF.Round(ctx.Def.DurationS)}s{Traced(ctx)}";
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
                causalSentence = $"Comms blackout over {sectors} · {(int)MathF.Round(ctx.Def.DurationS)}s{Traced(ctx)}";
                return true;

            default:
                causalSentence = string.Empty;
                return false;
        }
    }

    /// <summary>Adds this hack to the data centre's trace; the one that fills it gives the FOB away and takes the centre off the air.</summary>
    private string Traced(in OpsActionContext ctx)
    {
        if (SupportFrontState.OpsWithoutFob && !ctx.IsAi) return string.Empty; // no FOB behind it to trace
        OpsSiteRecord site = ctx.Site;
        float now = OpsTrace.At(site.Trace, site.TraceAt, ctx.GameTime);
        bool burnt = OpsTrace.Burns(now, ctx.Def);
        site.Trace = burnt ? 0f : now + OpsTrace.CostOf(ctx.Def);
        site.TraceAt = ctx.GameTime;
        if (!burnt) return $" · traced {(int)MathF.Round(site.Trace)}%";

        site.CooldownUntilGameTime = ctx.GameTime + ctx.Def.DurationS + OpsTrace.BurntS;
        OpsService.RevealToEnemies(ctx.OwnerHq, ctx.SiteUnit);
        ops.TellEnemies(ctx.Side, HudTone.Ready, $"Hackers traced to an enemy FOB near {OpsService.ResolveZoneName(site.ZoneId)}. It is on your map");
        ops.BroadcastFeedback(ctx.Side, site.ZoneId, OpsDefinitions.SiteLabel(site.Kind), null, ctx.IsAi, exposed: site);
        ops.Logger?.LogInfo($"[Support.Cyber] Side-{ctx.Side} data centre #{site.Id} traced and burnt");
        return $". TRACED: the enemy has your FOB, data center off the air for {(int)OpsTrace.BurntS}s";
    }

    /// <summary>The running blackouts, for the list every machine gets.</summary>
    internal static void AddBlackouts(List<OpsJamWire> to, float gameTime)
    {
        for (int i = 0; i < activeBlackouts.Count; i++)
        {
            ActiveZoneOp op = activeBlackouts[i];
            if (gameTime < op.UntilGameTime)
                to.Add(new OpsJamWire
                {
                    Action = op.ActionId, JammerSide = op.AttackerSide, ZoneId = op.ZoneId, X = op.X, Z = op.Z,
                    RadiusM = MathF.Sqrt(op.RadiusSq), UntilGameTime = op.UntilGameTime,
                });
        }
    }

    internal static bool IsSamLaunchBlocked(Unit owner)
    {
        if (activeAdNetDown.Count == 0 || owner == null || owner.disabled || owner.NetworkHQ == null || staticOps == null) return false;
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
        if (activeBlackouts.Count == 0 || detector == null || detector.disabled || detector.NetworkHQ == null || staticOps == null) return false;
        // A pilot keeps their own radar picture: the blackout takes what others would have sent them.
        if (detector is Missile || detector is Aircraft aircraft && aircraft.Player != null) return false;

        byte victimSide = staticOps.SideOf(detector.NetworkHQ);
        if (victimSide == 0) return false;

        GlobalPosition pos = detector.GlobalPosition();
        return IsUnitInActiveOp(activeBlackouts, victimSide, pos.x, pos.z, WarState.GameTime);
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
        bool hostile = TryNetOver(localSide, true, 0f, p, out OpsJamWire net);
        if (!hostile && !TryNetOver(localSide, false, GapNoticeM, p, out net))
        {
            ClearHudWarning();
            return;
        }
        string msg = hostile
            ? net.Action switch
            {
                WarOpsActionId.AdNetDown => "LAUNCH NET HACKED. NO SAM COVER HERE",
                WarOpsActionId.CommsBlackout => "COMMS BLACKOUT. NO TRACKS FROM UNITS HERE",
                _ => "ECM JAMMING. RADAR DEGRADED",
            }
            : OpsService.ResolveZoneName(net.ZoneId).ToUpperInvariant() + net.Action switch
            {
                WarOpsActionId.AdNetDown => ": ENEMY SAM AND AAA HELD",
                WarOpsActionId.CommsBlackout => ": ENEMY COMMS CUT",
                _ => ": ENEMY RADAR JAMMED",
            };
        HudTone tone = hostile ? HudTone.Warning : HudTone.Ready;
        int left = Mathf.CeilToInt(net.UntilGameTime - WarState.GameTime);

        if (jamHudHandle == null)
            jamHudHandle = HudBus.Acquire(this, "support", "cyber_jam");
        jamHudHandle.Set(tone, msg, left + "s");

        if (string.Equals(lastHudText, msg, StringComparison.Ordinal)) return;
        lastHudText = msg;
        if (hostile) HudBus.Notice("support", tone, msg, null); // whoever ordered our own has heard of it
    }

    /// <summary>The jam or hack a pilot at this point flies through, or comes within the margin of: another side's, or our own.</summary>
    private bool TryNetOver(byte localSide, bool hostile, float marginM, GlobalPosition p, out OpsJamWire net)
    {
        float gameTime = WarState.GameTime;
        IReadOnlyList<OpsJamWire> jams = ops.ActiveJams;
        for (int k = 0; jams.Count > 0 && k < Nets.Length; k++)
            for (int i = 0; i < jams.Count; i++)
            {
                net = jams[i];
                if (net.Action != Nets[k] || (net.JammerSide != localSide) != hostile || gameTime >= net.UntilGameTime) continue;
                float r = net.RadiusM + marginM, dx = p.x - net.X, dz = p.z - net.Z;
                if (dx * dx + dz * dz <= r * r) return true;
            }
        net = default;
        return false;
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
