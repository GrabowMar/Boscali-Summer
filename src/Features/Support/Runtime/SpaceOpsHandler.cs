using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Support.Domain;
using BoscaliSummer.Features.Support.Visuals;

namespace BoscaliSummer.Features.Support.Runtime;

internal sealed class SpaceOpsHandler : IOpsFamilyHandler
{
    internal const string AsatUniquePrefix = "BS_OPS_ASAT:";
    internal const float AsatAscentDurationS = 20f;
    private const float AsatLiftOffDelayS = 1.5f, SweepRefreshIntervalS = 4.5f;
    private const float SiloSetbackM = 28000f, SiloEdgeMarginM = 3000f, SiloStepBackM = 2500f;
    private const int MaxRevealPerPass = 48;

    private static readonly string[] PreferredAsatDonorKeys = { "CruiseMissile", "AGM_heavy", "SAM_Radar1" };

    private sealed class PendingPass
    {
        public OpsActionContext Ctx; public bool MoversOnly; public float FireAt;
    }

    private sealed class ActiveSweep
    {
        public int SiteId; public byte Side; public FactionHQ OwnerHq; public bool MoversOnly;
        public GroundVehicle Lead;
        public float TargetX, TargetZ, RadiusM, UntilGameTime, NextRefreshNow;
    }

    private sealed class AsatFlight
    {
        public int PadSiteId; public byte AttackerSide, EnemySide; public FactionHQ EnemyHq;
        public Missile Rocket; public string SourceId;
        public float LiftOffNow, ImpactNow, DenialDurationS; public bool RevealedAfterLiftoff;
    }

    internal static SpaceOpsHandler Active { get; private set; }

    private readonly List<ActiveSweep> activeSweeps = new List<ActiveSweep>(8);
    private readonly List<PendingPass> pendingPasses = new List<PendingPass>(4);
    private readonly List<AsatFlight> activeAsats = new List<AsatFlight>(4);
    private readonly List<byte> activeSidesScratch = new List<byte>(8);
    private readonly Dictionary<byte, float> spaceDeniedUntilBySide = new Dictionary<byte, float>(4);
    // SA-74K launches in flight (Time.time at orbit) and sides whose satellite is up, linked or not.
    private readonly Dictionary<byte, float> orbitAtBySide = new Dictionary<byte, float>(4);
    private readonly HashSet<byte> sidesInOrbit = new HashSet<byte>();
    private OpsService ops;
    private Encyclopedia cachedEncyclopedia;
    private MissileDefinition asatDonorDef;

    public WarOpsFamily Family => WarOpsFamily.Space;

    public void Initialize(OpsService opsService)
    {
        Active = this;
        ops = opsService;
        SpaceVisuals.Ensure(ops.gameObject);
    }

    public void Reset()
    {
        for (int i = activeAsats.Count - 1; i >= 0; i--)
            if (activeAsats[i].Rocket != null) SpaceAsatRocket.Remove(activeAsats[i].Rocket);
        activeAsats.Clear(); activeSweeps.Clear(); pendingPasses.Clear(); activeSidesScratch.Clear(); spaceDeniedUntilBySide.Clear();
        orbitAtBySide.Clear(); sidesInOrbit.Clear();
        cachedEncyclopedia = null; asatDonorDef = null;
        if (SpaceVisuals.Active != null) SpaceVisuals.Active.ResetForScene();
    }

    public void Tick(float dt, float now)
    {
        if (ops == null) return;
        EnsureDefinitions();
        float gameTime = WarState.GameTime;
        EnsureSatellites(gameTime);
        TickOrbitalTracks();
        TickPendingPasses(now, gameTime);
        TickActiveSweeps(now, gameTime);
        TickDrops(gameTime);
        TickAsatFlights(now, gameTime);
    }

    public void OnSiteDestroyed(int siteId)
    {
        for (int i = activeSweeps.Count - 1; i >= 0; i--) if (activeSweeps[i].SiteId == siteId) activeSweeps.RemoveAt(i);
        for (int i = pendingPasses.Count - 1; i >= 0; i--) if (pendingPasses[i].Ctx.Site.Id == siteId) pendingPasses.RemoveAt(i);
        if (ops == null || !ops.TryGetSite(siteId, out OpsSiteRecord destroyed, out _) || destroyed.Kind != WarOpsSiteKind.LaunchPad) return;

        float now = Time.unscaledTime;
        for (int i = activeAsats.Count - 1; i >= 0; i--)
            if (activeAsats[i].PadSiteId == siteId && now < activeAsats[i].LiftOffNow)
            { if (activeAsats[i].Rocket != null) SpaceAsatRocket.Remove(activeAsats[i].Rocket); activeAsats.RemoveAt(i); }

        // The satellite keeps its link while any FOB on the side still has a ground station.
        if (ops.HasSiteOfKind(destroyed.Side, WarOpsSiteKind.LaunchPad)) return;
        OpsSiteRecord sat = FindSiteBySideAndKind(destroyed.Side, WarOpsSiteKind.Satellite);
        if (sat == null || !sat.Alive) return;
        WarState.RemoveEffectsBySource(OpsService.SourceIdFor(sat));
        for (int i = activeSweeps.Count - 1; i >= 0; i--) if (activeSweeps[i].SiteId == sat.Id) activeSweeps.RemoveAt(i);
        ops.NotifySiteDestroyed(sat.Id, $"Last ground station lost, {OpsDefinitions.SiteLabel(sat.Kind)} link lost");
    }

    public bool TryExecute(OpsActionContext ctx, out string causalSentence)
    {
        causalSentence = string.Empty;
        if (ops == null) return false;
        return ctx.Def.ActionId switch
        {
            WarOpsActionId.ReconPass => ExecuteSweep(ctx, moversOnly: false, out causalSentence),
            WarOpsActionId.MoverTracking => ExecuteSweep(ctx, moversOnly: true, out causalSentence),
            WarOpsActionId.AsatLaunch => ExecuteAsatLaunch(ctx, out causalSentence),
            WarOpsActionId.TungstenRod => BeginDrop(ctx, out causalSentence),
            _ => false,
        };
    }

    private bool BeginDrop(in OpsActionContext ctx, out string sentence)
    {
        Vector2 span = TheaterFrame.Resolve();
        if (IsSpaceDenied(ctx.Side, ctx.GameTime) ||
            !OpsOrbit.Covers(ctx.Side, ctx.GameTime, span.x, span.y, ctx.TargetX, ctx.TargetZ))
        {
            sentence = "Release window closed · wait for the next pass";
            return false;
        }
        // The pad owns the paid action, leaving the imager free to track during the drop.
        ctx.Site.Stage = 1;
        ctx.Site.ActiveUntilGameTime = ctx.GameTime + OpsOrders.DropSeconds + ctx.Def.DurationS;
        sentence = $"Rod released over {ctx.TargetName} · impact in {OpsOrders.DropSeconds:0}s";
        return true;
    }

    private void TickDrops(float gameTime)
    {
        IReadOnlyList<OpsSiteRecord> sites = ops.DomainSites;
        for (int i = 0; i < sites.Count; i++)
        {
            OpsSiteRecord pad = sites[i];
            if (!pad.Alive || !pad.HasActiveAction || pad.ActiveAction != WarOpsActionId.TungstenRod ||
                pad.Stage != 1 || gameTime < pad.ActiveFrom + OpsOrders.DropSeconds) continue;
            pad.Stage = 2;
            if (!WarState.TryGetZone(pad.ActiveTargetZoneId, out WarZoneView zone) || !OpsOrders.Hostile(pad.Side, zone))
            {
                pad.HasActiveAction = false;
                pad.ActiveActionLabel = string.Empty;
                ops.BroadcastFeedback(pad.Side, 0, "Orbit", "Sector changed hands · impact cancelled", false, HudTone.Caution);
                ops.MarkDirtyAndSync();
                continue;
            }
            OpsDefinitions.TryGetAction(pad.ActiveAction, out OpsActionDef stock);
            OpsActionDef def = OpsOrders.Configure(stock, pad.Mode);
            void Apply(WarEffectTargetKind kind, int id, string stat, WarEffectOp op, float factor)
            {
                WarState.AddOrUpdateEffect(new WarEffectSpec
                {
                    SourceId = OpsService.SourceIdFor(pad), TargetKind = kind, TargetId = id,
                    Stat = stat, Op = op, Factor = factor, Label = def.EffectTag, UntilGameTime = pad.ActiveUntilGameTime,
                });
            }
            Apply(WarEffectTargetKind.Zone, zone.Id, def.EffectStat, def.EffectOp, def.EffectFactor);
            WarSnapshotView snap = WarState.Snapshot;
            if (pad.Mode == 1)
            {
                for (int j = 0; j < snap.Links.Count; j++)
                {
                    WarLinkView link = snap.Links[j];
                    if (link.ZoneA == zone.Id || link.ZoneB == zone.Id)
                        Apply(WarEffectTargetKind.Link, link.Id, "supply", WarEffectOp.Multiply, 0.4f);
                }
            }
            else if (pad.FreezeReadiness)
            {
                for (int j = 0; j < snap.Regiments.Count; j++)
                {
                    WarRegimentView r = snap.Regiments[j];
                    if (r.ZoneId == zone.Id && r.Side == zone.Owner)
                        Apply(WarEffectTargetKind.Regiment, r.Id, "readiness", WarEffectOp.Freeze, 0f);
                }
            }
            ops.BroadcastFeedback(pad.Side, zone.Id, "Orbit", $"Orbital impact · {zone.Name} · strength reduced", false);
            ops.MarkDirtyAndSync();
        }
    }

    private bool ExecuteSweep(in OpsActionContext ctx, bool moversOnly, out string causalSentence)
    {
        if (!ops.HasSiteOfKind(ctx.Side, WarOpsSiteKind.LaunchPad) || IsSpaceDenied(ctx.Side, ctx.GameTime))
        { causalSentence = "SPACE downlink offline"; return false; }

        // Tasked, not instant: the satellite images the target when its footprint next passes over it.
        Vector2 span = TheaterFrame.Resolve();
        float wait = OpsOrbit.SecondsUntilOverhead(ctx.Side, ctx.GameTime, span.x, span.y, ctx.TargetX, ctx.TargetZ, OpsOrbit.TaskHorizonS);
        if (wait < 0f) { causalSentence = $"No satellite pass over {ctx.TargetName} soon"; return false; }
        if (wait > 0f)
        {
            pendingPasses.Add(new PendingPass { Ctx = ctx, MoversOnly = moversOnly, FireAt = ctx.GameTime + wait });
            ctx.Site.ActiveUntilGameTime = ctx.GameTime + wait + ctx.Def.DurationS;
            ctx.Site.Stage = 1;
            causalSentence = $"Satellite tasked on {ctx.TargetName}, pass in {(int)MathF.Ceiling(wait)}s";
            return true;
        }
        causalSentence = RunSweep(ctx, moversOnly);
        return true;
    }

    private string RunSweep(in OpsActionContext ctx, bool moversOnly)
    {
        bool still = !moversOnly && ctx.Def.Mode == 1;
        float radius = MathF.Max(ctx.TargetRadiusM, moversOnly ? 12000f : still ? 18000f : 9000f);
        ctx.Site.Stage = 2;
        ctx.Site.ActiveFrom = ctx.GameTime;
        int revealed = RevealUnits(ctx.OwnerHq, ctx.TargetX, ctx.TargetZ, radius, moversOnly, out int samCount);
        OpsService.ApplyDefaultZoneEffect(ctx);
        WarState.AddOrUpdateEffect(new WarEffectSpec
        {
            SourceId = ctx.SourceId, TargetKind = WarEffectTargetKind.Zone, TargetId = ctx.ZoneId,
            Stat = moversOnly ? OpsDefinitions.StrikeAccuracyStat : "attack_odds",
            Op = moversOnly ? WarEffectOp.Add : WarEffectOp.Multiply,
            Factor = moversOnly ? 0.20f : 1.20f, UntilGameTime = ctx.GameTime + ctx.Def.DurationS,
            Label = moversOnly ? "mover_strike" : "recon_odds",
        });

        if (!still) activeSweeps.Add(new ActiveSweep
        {
            SiteId = ctx.Site.Id, Side = ctx.Side, OwnerHq = ctx.OwnerHq, MoversOnly = moversOnly,
            Lead = moversOnly && ctx.Def.Mode == 1 ? FindMover(ctx, radius) : null,
            TargetX = ctx.TargetX, TargetZ = ctx.TargetZ, RadiusM = radius,
            UntilGameTime = ctx.GameTime + ctx.Def.DurationS, NextRefreshNow = ctx.Now + SweepRefreshIntervalS,
        });
        if (SpaceVisuals.Active != null) SpaceVisuals.Active.TriggerSweepPulse(ctx.TargetX, ctx.TargetZ, radius, moversOnly);
        return moversOnly
            ? $"GMTI sweep on {ctx.TargetName}, {revealed} convoy target{(revealed == 1 ? "" : "s")} tagged for strike"
            : $"Satellite recon over {ctx.TargetName}, {revealed} contact{(revealed == 1 ? "" : "s")} and {samCount} SAM threat{(samCount == 1 ? "" : "s")} revealed (+20% odds)";
    }

    /// <summary>Runs tasked sweeps once the footprint is over the target; dropped if the satellite or its uplink died.</summary>
    private void TickPendingPasses(float now, float gameTime)
    {
        for (int i = pendingPasses.Count - 1; i >= 0; i--)
        {
            PendingPass p = pendingPasses[i];
            if (gameTime < p.FireAt) continue;
            pendingPasses.RemoveAt(i);
            OpsActionContext c = p.Ctx;
            if (!c.Site.Alive || IsSpaceDenied(c.Side, gameTime) || !ops.HasSiteOfKind(c.Side, WarOpsSiteKind.LaunchPad)) continue;
            var at = new OpsActionContext(c.Service, c.Side, c.OwnerHq, c.Def, c.Site, c.SiteUnit, c.ZoneId, c.LinkId, c.UnitId,
                c.TargetX, c.TargetZ, c.TargetRadiusM, c.TargetName, gameTime, now, c.IsAi, c.SourceId);
            string sentence = RunSweep(at, p.MoversOnly);
            c.Site.Stage = 2;
            c.Site.ActiveUntilGameTime = gameTime + c.Def.DurationS;
            ops.BroadcastFeedback(c.Side, c.ZoneId, "Satellite", sentence, c.IsAi, HudTone.Ready);
            ops.MarkDirtyAndSync();
        }
    }

    private bool ExecuteAsatLaunch(in OpsActionContext ctx, out string causalSentence)
    {
        if (ctx.SiteUnit == null || ctx.SiteUnit.disabled) { causalSentence = "Launch site offline"; return false; }
        for (int i = 0; i < activeAsats.Count; i++)
            if (activeAsats[i].AttackerSide == ctx.Side) { causalSentence = "ASAT interceptor already in ascent"; return false; }

        OpsSiteRecord enemySat = FindEnemySatellite(ctx.Side);
        if (enemySat == null || !enemySat.Alive) { causalSentence = "No hostile satellite in orbit"; return false; }

        EnsureDefinitions();
        if (!TrySpawnAsatRocket(ctx, enemySat.Side, out AsatFlight flight)) { causalSentence = "ASAT launch vehicle unavailable"; return false; }

        activeAsats.Add(flight);
        ctx.Site.Stage = 1;
        ctx.Site.ActiveUntilGameTime = ctx.GameTime + AsatAscentDurationS + ctx.Def.DurationS;
        if (ctx.Side != WarState.LocalSide && !Application.isBatchMode && HudBus.Bound)
            HudBus.Notice("support", HudTone.Warning, "HOSTILE ASAT LAUNCH. INTERCEPT ASCENDING ROCKET", null);
        causalSentence = $"ASAT interceptor launching from {OpsService.ResolveZoneName(ctx.Site.ZoneId)} ({(int)AsatAscentDurationS}s to orbit)";
        return true;
    }

    private bool TrySpawnAsatRocket(in OpsActionContext ctx, byte enemySide, out AsatFlight flight)
    {
        flight = null;
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (asatDonorDef == null || spawner == null || !spawner.IsServer || ctx.OwnerHq == null) return false;

        // The FOB's launch complex stands the erector rail; the rocket lifts off it.
        Vector3 padPos = ops.TryGetAsatRail(ctx.Site.Id, out Vector3 rail) ? rail : ctx.SiteUnit.transform.position;
        if (GroundPlacement.DryGround(padPos, out Vector3 ground)) padPos = ground;
        GlobalPosition launchOrigin = (padPos + Vector3.up * 6.0f).ToGlobalPosition();
        string uniqueName = AsatUniquePrefix + ctx.Side + ":" + Guid.NewGuid().ToString("N");
        Missile rocket = spawner.SpawnSavedMissile(
            asatDonorDef.unitPrefab, launchOrigin, Quaternion.LookRotation(Vector3.up, Vector3.forward),
            ctx.OwnerHq, string.Empty, string.Empty, 0f, uniqueName);
        if (rocket == null || rocket.rb == null) { if (rocket != null) SpaceAsatRocket.Remove(rocket); return false; }

        // shortcut: 0.35 stopped syncing Unit.unitName, so only the host shows this label; send it over NetHub if clients need it.
        rocket.unitName = "ASAT interceptor";
        rocket.rb.useGravity = false; rocket.rb.linearDamping = 0f;
        SpaceAsatRocket.Attach(rocket, launchOrigin, AsatLiftOffDelayS, AsatAscentDurationS);

        FactionHQ enemyHq = ops.FindHqForSide(enemySide);
        if (enemyHq != null) enemyHq.RpcUpdateTrackingInfo(rocket.persistentID);
        flight = new AsatFlight
        {
            PadSiteId = ctx.Site.Id, AttackerSide = ctx.Side, EnemySide = enemySide, EnemyHq = enemyHq,
            Rocket = rocket, SourceId = ctx.SourceId, LiftOffNow = ctx.Now + AsatLiftOffDelayS,
            ImpactNow = ctx.Now + AsatAscentDurationS, DenialDurationS = ctx.Def.DurationS,
        };
        return true;
    }

    /// <summary>A satellite with no pad on the ground has no uplink. Its position is synced by OpsService.</summary>
    private void TickOrbitalTracks()
    {
        IReadOnlyList<OpsSiteRecord> sites = ops.DomainSites;
        for (int i = 0; i < sites.Count; i++)
        {
            OpsSiteRecord rec = sites[i];
            if (rec.Kind != WarOpsSiteKind.Satellite || !rec.Alive || ops.HasSiteOfKind(rec.Side, WarOpsSiteKind.LaunchPad)) continue;
            WarState.RemoveEffectsBySource(OpsService.SourceIdFor(rec));
            ops.NotifySiteDestroyed(rec.Id, "Satellite link lost, launch site offline");
        }
    }

    private static GroundVehicle FindMover(in OpsActionContext ctx, float radius)
    {
        GroundVehicle lead = null;
        List<Unit> all = UnitRegistry.allUnits;
        float nearest = radius * radius;
        for (int i = 0; all != null && i < all.Count; i++)
        {
            if (!(all[i] is GroundVehicle u) || u == null || u.disabled || u.NetworkHQ == null ||
                u.NetworkHQ == ctx.OwnerHq || MathF.Abs(u.speed) < 1.5f) continue;
            GlobalPosition p = u.GlobalPosition();
            float dx = ctx.TargetX - p.x, dz = ctx.TargetZ - p.z, d = dx * dx + dz * dz;
            if (d >= nearest) continue;
            nearest = d;
            lead = u;
        }
        return lead;
    }

    private void TickActiveSweeps(float now, float gameTime)
    {
        for (int i = activeSweeps.Count - 1; i >= 0; i--)
        {
            ActiveSweep s = activeSweeps[i];
            if (gameTime >= s.UntilGameTime || !ops.HasSiteOfKind(s.Side, WarOpsSiteKind.Satellite) || !ops.HasSiteOfKind(s.Side, WarOpsSiteKind.LaunchPad))
            { activeSweeps.RemoveAt(i); continue; }
            if (now < s.NextRefreshNow) continue;
            s.NextRefreshNow = now + SweepRefreshIntervalS;
            if (s.Lead != null && !s.Lead.disabled && s.Lead.NetworkHQ != s.OwnerHq &&
                ops.TryGetSite(s.SiteId, out OpsSiteRecord sat, out _))
            {
                GlobalPosition p = s.Lead.GlobalPosition();
                sat.ActiveTargetX = s.TargetX = p.x;
                sat.ActiveTargetZ = s.TargetZ = p.z;
                ops.MarkDirtyAndSync();
            }
            RevealUnits(s.OwnerHq, s.TargetX, s.TargetZ, s.RadiusM, s.MoversOnly, out _);
        }
    }

    private void TickAsatFlights(float now, float gameTime)
    {
        for (int i = activeAsats.Count - 1; i >= 0; i--)
        {
            AsatFlight f = activeAsats[i];
            if (f.Rocket == null || f.Rocket.disabled)
            {
                activeAsats.RemoveAt(i);
                ResolveAscent(f, gameTime, false);
                ops.BroadcastFeedback(f.AttackerSide, 0, "ASAT", "ASAT interceptor shot down before reaching orbit", isAi: false, HudTone.Caution);
                if (f.EnemySide == WarState.LocalSide && !Application.isBatchMode && HudBus.Bound)
                    HudBus.Notice("support", HudTone.Ready, "Hostile ASAT intercepted, satellite safe", null);
                ops.MarkDirtyAndSync();
                continue;
            }
            if (!f.RevealedAfterLiftoff && now >= f.LiftOffNow + 1.0f)
            { f.RevealedAfterLiftoff = true; if (f.EnemyHq != null) f.EnemyHq.RpcUpdateTrackingInfo(f.Rocket.persistentID); }
            if (now < f.ImpactNow) continue;

            activeAsats.RemoveAt(i);
            SpaceAsatRocket.Remove(f.Rocket);
            ResolveAscent(f, gameTime, true);
            KillSatellite(f.AttackerSide, f.EnemySide, f.SourceId, f.DenialDurationS, gameTime);
        }
    }

    private void ResolveAscent(AsatFlight flight, float gameTime, bool reachedOrbit)
    {
        if (!ops.TryGetSite(flight.PadSiteId, out OpsSiteRecord pad, out _) ||
            !pad.Alive || !pad.HasActiveAction || pad.ActiveAction != WarOpsActionId.AsatLaunch) return;
        pad.Stage = reachedOrbit ? (byte)2 : (byte)0;
        pad.HasActiveAction = reachedOrbit;
        pad.ActiveUntilGameTime = reachedOrbit ? gameTime + flight.DenialDurationS : 0f;
        if (!reachedOrbit) pad.ActiveActionLabel = string.Empty;
    }

    /// <summary>Server: an air-launched ASAT-79 reached its kill altitude for this side.</summary>
    internal void AirStrike(FactionHQ attacker)
    {
        byte side = ops != null ? ops.SideOf(attacker) : (byte)0;
        if (side == 0) return;
        OpsSiteRecord sat = FindEnemySatellite(side);
        if (sat == null)
        {
            ops.BroadcastFeedback(side, 0, "ASAT", "ASAT-79 reached orbit, no hostile satellite", isAi: false, HudTone.Caution);
            return;
        }
        float denialS = OpsDefinitions.TryGetAction(WarOpsActionId.AsatLaunch, out OpsActionDef def) ? def.DurationS : 45f;
        KillSatellite(side, sat.Side, "asat79:" + side, denialS, WarState.GameTime);
    }

    private void KillSatellite(byte attackerSide, byte enemySide, string sourceId, float denialS, float gameTime)
    {
        if (SpaceVisuals.Active != null) SpaceVisuals.Active.TriggerKillFlash(enemySide);
        OpsSiteRecord enemySat = FindSiteBySideAndKind(enemySide, WarOpsSiteKind.Satellite);
        if (enemySat != null && enemySat.Alive)
            ops.NotifySiteDestroyed(enemySat.Id, $"ASAT hit. Satellite destroyed, side {enemySide} space recon denied");

        spaceDeniedUntilBySide[enemySide] = gameTime + denialS;
        sidesInOrbit.Remove(enemySide);
        WarState.AddOrUpdateEffect(new WarEffectSpec
        {
            SourceId = sourceId, TargetKind = WarEffectTargetKind.Side, TargetId = enemySide,
            Stat = "space_denial", Op = WarEffectOp.Freeze, Factor = 0f,
            UntilGameTime = gameTime + denialS, Label = "asat_launch",
        });
        ops.BroadcastFeedback(attackerSide, 0, "ASAT", $"ASAT impact. Hostile satellite destroyed ({(int)denialS}s space denial)", isAi: false, HudTone.Ready);
        ops.MarkDirtyAndSync();
    }

    /// <summary>
    /// A side's satellite is linked while one of its FOBs has a ground station, outside any space denial. The first
    /// satellite, and each replacement after an ASAT kill, rides an SA-74K up first; a lost link relinks at once.
    /// </summary>
    private void EnsureSatellites(float gameTime)
    {
        activeSidesScratch.Clear();
        IReadOnlyList<WarZoneView> zones = WarState.Snapshot.Zones;
        for (int i = 0; i < zones.Count; i++)
            if (zones[i].Owner != 0 && !activeSidesScratch.Contains(zones[i].Owner)) activeSidesScratch.Add(zones[i].Owner);
        for (int i = 0; i < activeSidesScratch.Count; i++)
        {
            byte side = activeSidesScratch[i];
            bool station = ops.HasSiteOfKind(side, WarOpsSiteKind.LaunchPad);
            if (orbitAtBySide.TryGetValue(side, out float orbitAt))
            {
                if (Time.time < orbitAt) continue;
                orbitAtBySide.Remove(side);
                ops.SetLaunch(side);
                sidesInOrbit.Add(side);
                if (station) ops.BroadcastFeedback(side, 0, "Satellite", "SA-74K payload in orbit, satellite link up", isAi: false, HudTone.Ready);
            }
            if (!station || ops.HasSiteOfKind(side, WarOpsSiteKind.Satellite) || IsSpaceDenied(side, gameTime)) continue;
            if (sidesInOrbit.Contains(side) || !TryLaunchSatellite(side)) TrySpawnSatelliteForSite(side, 0);
        }
    }

    /// <summary>Server: the side's satellite goes up on an SA-74K; false when no launcher can fly it.</summary>
    private bool TryLaunchSatellite(byte side)
    {
        OpsSiteRecord station = FindSiteBySideAndKind(side, WarOpsSiteKind.LaunchPad);
        if (station == null || Datum.origin == null) return false;
        GlobalPosition silo = FindSilo(station.X, station.Z, TheaterFrame.Resolve());
        // Downrange is the theatre centre, so the climb-out is seen from the front.
        float toOrbit = Sa74ControlState.LaunchOrbital(silo, new GlobalPosition(0f, silo.y, 0f), side);
        if (toOrbit <= 0f) return false;
        orbitAtBySide[side] = Time.time + toOrbit;
        ops.SetLaunch(side, silo.x, silo.z, toOrbit);
        ops.BroadcastFeedback(side, station.ZoneId, "Satellite", $"SA-74K satellite launch, orbit in {Mathf.CeilToInt(toOrbit)}s", isAi: false, HudTone.Info);
        ops.Logger?.LogInfo($"[Support.Space] SA-74K launch for side-{side} from ({silo.x:F0}, {silo.z:F0})");
        return true;
    }

    /// <summary>A silo deep in the side's rear: out from the theatre centre past the station, stepping back off water and slopes.</summary>
    private static GlobalPosition FindSilo(float stationX, float stationZ, Vector2 span)
    {
        var station = new Vector2(stationX, stationZ);
        Vector2 outward = station.sqrMagnitude > 1f ? station.normalized : Vector2.right;
        float hx = span.x * 0.5f - SiloEdgeMarginM, hz = span.y * 0.5f - SiloEdgeMarginM;
        for (float back = SiloSetbackM; back >= 0f; back -= SiloStepBackM)
        {
            Vector2 p = station + outward * back;
            Vector3 probe = new GlobalPosition(Mathf.Clamp(p.x, -hx, hx), 1400f, Mathf.Clamp(p.y, -hz, hz)).ToLocalPosition();
            if (GroundPlacement.DryGround(probe, out Vector3 ground)) return ground.ToGlobalPosition();
        }
        var fallback = new GlobalPosition(stationX, 0f, stationZ);
        return PathfindingAgent.RaycastTerrain(fallback, out RaycastHit hit) ? hit.point.ToGlobalPosition() : fallback;
    }

    private bool TrySpawnSatelliteForSite(byte side, int preferredZoneId)
    {
        if (ops == null || !ops.HasSiteOfKind(side, WarOpsSiteKind.LaunchPad)) return false;
        // In orbit, not in a zone: zone 0 keeps the pad's zone name off the satellite.
        SpaceVisuals.ComputeOrbitalGroundPoint(side, WarState.GameTime, out float sx, out float sz);
        ops.RegisterSite(side, WarOpsSiteKind.Satellite, 0, null, sx, sz, tracksUnit: false);
        sidesInOrbit.Add(side);
        ops.Logger?.LogInfo($"[Support.Space] Linked side-{side} Orbital Satellite");
        return true;
    }

    private static int RevealUnits(FactionHQ hq, float targetX, float targetZ, float radiusM, bool moversOnly, out int samCount)
    {
        samCount = 0;
        List<Unit> all = hq != null ? UnitRegistry.allUnits : null;
        if (all == null) return 0;
        float rSq = radiusM * radiusM;
        int revealed = RevealPass(hq, all, targetX, targetZ, rSq, groundOnly: moversOnly, requireMoving: moversOnly, ref samCount);
        if (moversOnly && revealed == 0)
            revealed = RevealPass(hq, all, targetX, targetZ, rSq, groundOnly: true, requireMoving: false, ref samCount);
        return revealed;
    }

    private static int RevealPass(FactionHQ hq, List<Unit> all, float targetX, float targetZ, float rSq, bool groundOnly, bool requireMoving, ref int samCount)
    {
        int revealed = 0;
        for (int i = 0; i < all.Count && revealed < MaxRevealPerPass; i++)
        {
            Unit u = all[i];
            if (u == null || u.disabled || u.NetworkHQ == null || u.NetworkHQ == hq || u is Missile) continue;
            if (groundOnly && !(u is GroundVehicle)) continue;
            if (requireMoving && MathF.Abs(u.speed) < 1.5f) continue;
            GlobalPosition p = u.GlobalPosition();
            float dx = p.x - targetX, dz = p.z - targetZ;
            if (dx * dx + dz * dz > rSq) continue;
            try
            {
                hq.RpcUpdateTrackingInfo(u.persistentID);
                revealed++;
                if (IsSamOrRadarThreat(u)) samCount++;
            }
            catch (Exception ex) { ModLog.WarnOnce("SpaceOps.Reveal", ex); }
        }
        return revealed;
    }

    private static bool IsSamOrRadarThreat(Unit u)
    {
        if (u.definition is VehicleDefinition vd)
            return vd.vehicleType == VehicleType.R_SAM || vd.vehicleType == VehicleType.IR_SAM || vd.vehicleType == VehicleType.RDR;
        return u.definition is BuildingDefinition bd && bd.buildingType == BuildingType.DEF;
    }

    private bool IsSpaceDenied(byte side, float gameTime) => spaceDeniedUntilBySide.TryGetValue(side, out float until) && gameTime < until;

    // Alive only: destroyed records stay in the list, so the first match could be a dead satellite.
    private OpsSiteRecord FindSiteBySideAndKind(byte side, WarOpsSiteKind kind)
    {
        IReadOnlyList<OpsSiteRecord> sites = ops.DomainSites;
        for (int i = 0; i < sites.Count; i++) if (sites[i].Side == side && sites[i].Kind == kind && sites[i].Alive) return sites[i];
        return null;
    }

    private OpsSiteRecord FindEnemySatellite(byte side)
    {
        IReadOnlyList<OpsSiteRecord> sites = ops.DomainSites;
        for (int i = 0; i < sites.Count; i++)
            if (sites[i].Side != 0 && sites[i].Side != side && sites[i].Kind == WarOpsSiteKind.Satellite && sites[i].Alive) return sites[i];
        return null;
    }

    private void EnsureDefinitions()
    {
        Encyclopedia enc = Encyclopedia.i;
        if (enc == null || ReferenceEquals(enc, cachedEncyclopedia)) return;
        cachedEncyclopedia = enc;
        asatDonorDef = FindAsatDonorDef(enc);
    }

    private static MissileDefinition FindAsatDonorDef(Encyclopedia enc)
    {
        if (enc == null || enc.missiles == null) return null;
        for (int k = 0; k < PreferredAsatDonorKeys.Length; k++)
            for (int i = 0; i < enc.missiles.Count; i++)
            {
                MissileDefinition m = enc.missiles[i];
                if (m != null && m.unitPrefab != null &&
                    string.Equals(m.jsonKey, PreferredAsatDonorKeys[k], StringComparison.OrdinalIgnoreCase) &&
                    m.unitPrefab.GetComponent<Missile>() != null) return m;
            }
        for (int i = 0; i < enc.missiles.Count; i++)
        {
            MissileDefinition m = enc.missiles[i];
            if (m == null || m.unitPrefab == null || (m.jsonKey != null && m.jsonKey.StartsWith("VG_", StringComparison.Ordinal))) continue;
            Missile comp = m.unitPrefab.GetComponent<Missile>();
            if (comp != null && comp.GetYield() <= 10000f) return m;
        }
        return null;
    }
}
