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
    internal const string PadUniquePrefix = "BS_OPS_PAD_";
    internal const string AsatUniquePrefix = "BS_OPS_ASAT:";
    internal const float AsatAscentDurationS = 20f;
    private const float AsatLiftOffDelayS = 1.5f, SweepRefreshIntervalS = 4.5f, OrbitSyncIntervalS = 5.0f;
    private const int MaxRevealPerPass = 48;

    private static readonly string[] PadBuildingKeys = { "gabionBunker1", "controlTower1", "ammunitionBunker" };
    private static readonly string[] PadVehicleKeys = { "RadarContainer1", "Truck2-R", "HLT-R" };
    private static readonly string[] PreferredAsatDonorKeys = { "CruiseMissile", "AGM_heavy", "SAM_Radar1" };

    private sealed class ActiveSweep
    {
        public int SiteId; public byte Side; public FactionHQ OwnerHq; public bool MoversOnly;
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
    private readonly List<AsatFlight> activeAsats = new List<AsatFlight>(4);
    private readonly List<byte> activeSidesScratch = new List<byte>(8);
    private readonly Dictionary<byte, float> spaceDeniedUntilBySide = new Dictionary<byte, float>(4);
    private OpsService ops;
    private Encyclopedia cachedEncyclopedia;
    private BuildingDefinition padBuildingDef;
    private VehicleDefinition padVehicleDef;
    private MissileDefinition asatDonorDef;
    private int serial;
    private float nextOrbitSyncAt;

    public WarOpsFamily Family => WarOpsFamily.Space;

    public void Initialize(OpsService opsService)
    {
        Active = this;
        ops = opsService;
        ops.RegisterSiteFactory(WarOpsSiteKind.LaunchPad, TrySpawnPadForSite);
        ops.RegisterSiteFactory(WarOpsSiteKind.Satellite, TrySpawnSatelliteForSite);
        SpaceVisuals.Ensure(ops.gameObject);
    }

    public void Reset()
    {
        for (int i = activeAsats.Count - 1; i >= 0; i--)
            if (activeAsats[i].Rocket != null) SpaceAsatRocket.Remove(activeAsats[i].Rocket);
        activeAsats.Clear(); activeSweeps.Clear(); activeSidesScratch.Clear(); spaceDeniedUntilBySide.Clear();
        cachedEncyclopedia = null; padBuildingDef = null; padVehicleDef = null; asatDonorDef = null;
        serial = 0; nextOrbitSyncAt = 0f;
        if (SpaceVisuals.Active != null) SpaceVisuals.Active.ResetForScene();
    }

    public void Tick(float dt, float now)
    {
        if (ops == null) return;
        EnsureDefinitions();
        EnsureInitialSites();
        float gameTime = WarState.GameTime;
        TickOrbitalTracks(now, gameTime);
        TickActiveSweeps(now, gameTime);
        TickAsatFlights(now, gameTime);
    }

    public void OnSiteDestroyed(int siteId)
    {
        for (int i = activeSweeps.Count - 1; i >= 0; i--) if (activeSweeps[i].SiteId == siteId) activeSweeps.RemoveAt(i);
        if (ops == null || !ops.TryGetSite(siteId, out OpsSiteRecord destroyed, out _) || destroyed.Kind != WarOpsSiteKind.LaunchPad) return;

        float now = Time.unscaledTime;
        for (int i = activeAsats.Count - 1; i >= 0; i--)
            if (activeAsats[i].PadSiteId == siteId && now < activeAsats[i].LiftOffNow)
            { if (activeAsats[i].Rocket != null) SpaceAsatRocket.Remove(activeAsats[i].Rocket); activeAsats.RemoveAt(i); }

        OpsSiteRecord sat = FindSiteBySideAndKind(destroyed.Side, WarOpsSiteKind.Satellite);
        if (sat == null || !sat.Alive) return;
        WarState.RemoveEffectsBySource(OpsService.SourceIdFor(sat));
        for (int i = activeSweeps.Count - 1; i >= 0; i--) if (activeSweeps[i].SiteId == sat.Id) activeSweeps.RemoveAt(i);
        ops.NotifySiteDestroyed(sat.Id, $"Launch Pad destroyed — {OpsDefinitions.SiteLabel(sat.Kind)} link lost");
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
            _ => false,
        };
    }

    private bool ExecuteSweep(in OpsActionContext ctx, bool moversOnly, out string causalSentence)
    {
        if (!ops.HasSiteOfKind(ctx.Side, WarOpsSiteKind.LaunchPad) || IsSpaceDenied(ctx.Side, ctx.GameTime))
        { causalSentence = "SPACE downlink offline"; return false; }

        float radius = MathF.Max(ctx.TargetRadiusM, moversOnly ? 12000f : 9000f);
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

        activeSweeps.Add(new ActiveSweep
        {
            SiteId = ctx.Site.Id, Side = ctx.Side, OwnerHq = ctx.OwnerHq, MoversOnly = moversOnly,
            TargetX = ctx.TargetX, TargetZ = ctx.TargetZ, RadiusM = radius,
            UntilGameTime = ctx.GameTime + ctx.Def.DurationS, NextRefreshNow = ctx.Now + SweepRefreshIntervalS,
        });
        if (SpaceVisuals.Active != null) SpaceVisuals.Active.TriggerSweepPulse(ctx.TargetX, ctx.TargetZ, radius, moversOnly);
        causalSentence = moversOnly
            ? $"GMTI sweep on {ctx.TargetName}: {revealed} convoy target(s) tagged for strike"
            : $"Satellite recon over {ctx.TargetName}: {revealed} contact(s), {samCount} SAM threat(s) revealed (+20% odds)";
        return true;
    }

    private bool ExecuteAsatLaunch(in OpsActionContext ctx, out string causalSentence)
    {
        if (ctx.SiteUnit == null || ctx.SiteUnit.disabled) { causalSentence = "Launch Pad offline"; return false; }
        for (int i = 0; i < activeAsats.Count; i++)
            if (activeAsats[i].AttackerSide == ctx.Side) { causalSentence = "ASAT interceptor already in ascent"; return false; }

        OpsSiteRecord enemySat = FindEnemySatellite(ctx.Side);
        if (enemySat == null || !enemySat.Alive) { causalSentence = "No hostile satellite in orbit"; return false; }

        EnsureDefinitions();
        if (!TrySpawnAsatRocket(ctx, enemySat.Side, out AsatFlight flight)) { causalSentence = "ASAT launch vehicle unavailable"; return false; }

        activeAsats.Add(flight);
        if (ctx.Side != WarState.LocalSide && !Application.isBatchMode && HudBus.Bound)
            HudBus.Notice("support", HudTone.Warning, "HOSTILE ASAT LAUNCH — INTERCEPT ASCENDING ROCKET", null);
        causalSentence = $"ASAT interceptor launching from {OpsService.ResolveZoneName(ctx.Site.ZoneId)} ({(int)AsatAscentDurationS}s to orbit)";
        return true;
    }

    private bool TrySpawnAsatRocket(in OpsActionContext ctx, byte enemySide, out AsatFlight flight)
    {
        flight = null;
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (asatDonorDef == null || spawner == null || !spawner.IsServer || ctx.OwnerHq == null) return false;

        Vector3 padPos = ctx.SiteUnit.transform.position + SpacePadArt.DeckOffset;
        if (GroundPlacement.DryGround(padPos, out Vector3 ground)) padPos = ground;
        GlobalPosition launchOrigin = (padPos + Vector3.up * 6.0f).ToGlobalPosition();
        string uniqueName = AsatUniquePrefix + ctx.Side + ":" + Guid.NewGuid().ToString("N");
        Missile rocket = spawner.SpawnSavedMissile(
            asatDonorDef.unitPrefab, launchOrigin, Quaternion.LookRotation(Vector3.up, Vector3.forward),
            ctx.OwnerHq, string.Empty, string.Empty, Vector3.zero, uniqueName);
        if (rocket == null || rocket.rb == null) { if (rocket != null) SpaceAsatRocket.Remove(rocket); return false; }

        rocket.NetworkunitName = "ASAT interceptor";
        rocket.rb.useGravity = false; rocket.rb.drag = 0f;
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

    private void TickOrbitalTracks(float now, float gameTime)
    {
        bool syncPositions = now >= nextOrbitSyncAt;
        if (syncPositions) nextOrbitSyncAt = now + OrbitSyncIntervalS;
        IReadOnlyList<OpsSiteRecord> sites = ops.DomainSites;
        for (int i = 0; i < sites.Count; i++)
        {
            OpsSiteRecord rec = sites[i];
            if (rec.Kind != WarOpsSiteKind.Satellite || !rec.Alive) continue;
            if (!ops.HasSiteOfKind(rec.Side, WarOpsSiteKind.LaunchPad))
            {
                WarState.RemoveEffectsBySource(OpsService.SourceIdFor(rec));
                ops.NotifySiteDestroyed(rec.Id, "Satellite link lost — Launch Pad offline");
                continue;
            }
            if (syncPositions) { SpaceVisuals.ComputeOrbitalGroundPoint(rec.Side, gameTime, out float sx, out float sz); rec.X = sx; rec.Z = sz; }
        }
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
                ops.BroadcastFeedback(f.AttackerSide, 0, "ASAT", "ASAT interceptor shot down before reaching orbit!", isAi: false, HudTone.Caution);
                if (f.EnemySide == WarState.LocalSide && !Application.isBatchMode && HudBus.Bound)
                    HudBus.Notice("support", HudTone.Ready, "Hostile ASAT intercepted — satellite safe", null);
                ops.MarkDirtyAndSync();
                continue;
            }
            if (!f.RevealedAfterLiftoff && now >= f.LiftOffNow + 1.0f)
            { f.RevealedAfterLiftoff = true; if (f.EnemyHq != null) f.EnemyHq.RpcUpdateTrackingInfo(f.Rocket.persistentID); }
            if (now < f.ImpactNow) continue;

            activeAsats.RemoveAt(i);
            SpaceAsatRocket.Remove(f.Rocket);
            if (SpaceVisuals.Active != null) SpaceVisuals.Active.TriggerKillFlash(f.EnemySide);
            OpsSiteRecord enemySat = FindSiteBySideAndKind(f.EnemySide, WarOpsSiteKind.Satellite);
            if (enemySat != null && enemySat.Alive)
                ops.NotifySiteDestroyed(enemySat.Id, $"ASAT hit! Satellite destroyed — side {f.EnemySide} space recon denied");

            spaceDeniedUntilBySide[f.EnemySide] = gameTime + f.DenialDurationS;
            WarState.AddOrUpdateEffect(new WarEffectSpec
            {
                SourceId = f.SourceId, TargetKind = WarEffectTargetKind.Side, TargetId = f.EnemySide,
                Stat = "space_denial", Op = WarEffectOp.Freeze, Factor = 0f,
                UntilGameTime = gameTime + f.DenialDurationS, Label = "asat_launch",
            });
            ops.BroadcastFeedback(f.AttackerSide, 0, "ASAT", $"ASAT impact! Hostile satellite destroyed ({(int)f.DenialDurationS}s space denial)", isAi: false, HudTone.Ready);
            ops.MarkDirtyAndSync();
        }
    }

    private void EnsureInitialSites()
    {
        activeSidesScratch.Clear();
        IReadOnlyList<WarZoneView> zones = WarState.Snapshot.Zones;
        for (int i = 0; i < zones.Count; i++)
            if (zones[i].Owner != 0 && !activeSidesScratch.Contains(zones[i].Owner)) activeSidesScratch.Add(zones[i].Owner);
        for (int i = 0; i < activeSidesScratch.Count; i++)
        {
            byte side = activeSidesScratch[i];
            if (!ops.HasSiteOfKind(side, WarOpsSiteKind.LaunchPad) && !ops.IsReplenishPending(side, WarOpsSiteKind.LaunchPad))
                TrySpawnPadForSite(side, 0);
            if (ops.HasSiteOfKind(side, WarOpsSiteKind.LaunchPad) && !ops.HasSiteOfKind(side, WarOpsSiteKind.Satellite) &&
                !ops.IsReplenishPending(side, WarOpsSiteKind.Satellite))
                TrySpawnSatelliteForSite(side, 0);
        }
    }

    private bool TrySpawnPadForSite(byte side, int preferredZoneId)
    {
        if (ops == null) return false;
        FactionHQ hq = ops.FindHqForSide(side);
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (hq == null || spawner == null || !spawner.IsServer) return false;

        WarZoneView zone;
        if (preferredZoneId > 0 && WarState.TryGetZone(preferredZoneId, out WarZoneView pref) && pref.Owner == side) zone = pref;
        else if (!OpsService.TryPickRearSpawnZone(WarState.Snapshot, side, out zone)) return false;
        if (!OpsService.TryFindSpawnSpot(zone.X, zone.Z, out GlobalPosition pos, 320f, 180f)) return false;

        string uniqueName = PadUniquePrefix + side + "_" + (++serial);
        Unit unit = padBuildingDef != null
            ? spawner.SpawnBuilding(padBuildingDef.unitPrefab, pos, Quaternion.identity, hq, null, uniqueName, false, null) : null;
        if (unit == null && padVehicleDef != null)
        {
            GroundVehicle gv = spawner.SpawnVehicle(padVehicleDef.unitPrefab, pos, Quaternion.identity, Vector3.zero, hq, uniqueName, 1f, true, null);
            if (gv != null) { gv.SetHoldPosition(true); unit = gv; }
        }
        if (unit == null) return false;
        SpacePadArt.Attach(unit);
        ops.RegisterSite(side, WarOpsSiteKind.LaunchPad, zone.Id, unit, pos.x, pos.z, tracksUnit: true);
        ops.Logger?.LogInfo($"[Support.Space] Spawned side-{side} Launch Pad + Uplink near {zone.Name}");
        return true;
    }

    private bool TrySpawnSatelliteForSite(byte side, int preferredZoneId)
    {
        if (ops == null || !ops.HasSiteOfKind(side, WarOpsSiteKind.LaunchPad)) return false;
        OpsSiteRecord pad = FindSiteBySideAndKind(side, WarOpsSiteKind.LaunchPad);
        int zoneId = preferredZoneId > 0 ? preferredZoneId : (pad != null ? pad.ZoneId : 0);
        SpaceVisuals.ComputeOrbitalGroundPoint(side, WarState.GameTime, out float sx, out float sz);
        ops.RegisterSite(side, WarOpsSiteKind.Satellite, zoneId, null, sx, sz, tracksUnit: false);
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

    private OpsSiteRecord FindSiteBySideAndKind(byte side, WarOpsSiteKind kind)
    {
        IReadOnlyList<OpsSiteRecord> sites = ops.DomainSites;
        for (int i = 0; i < sites.Count; i++) if (sites[i].Side == side && sites[i].Kind == kind) return sites[i];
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
        padBuildingDef = OpsService.FindBuildingDef(PadBuildingKeys);
        padVehicleDef = OpsService.FindVehicleDef(PadVehicleKeys, VehicleType.RDR, VehicleType.TRUCK);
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
