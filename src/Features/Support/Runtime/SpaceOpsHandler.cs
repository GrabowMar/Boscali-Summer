using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Support.Domain;
using BoscaliSummer.Features.Support.Patches;
using BoscaliSummer.Features.Support.Visuals;

namespace BoscaliSummer.Features.Support.Runtime;

/// <summary>
/// Runs satellites on the host: launch, moving station, passive reveal of units below, ORBITAL SCAN and GMTI TRACK, ASAT
/// kills with space denial, and Tungsten Rod impact damage.
/// </summary>
internal sealed class SpaceOpsHandler : IOpsFamilyHandler
{
    internal const string AsatUniquePrefix = "BS_OPS_ASAT:";
    internal const float AsatAscentDurationS = 20f;
    private const float AsatLiftOffDelayS = 1.5f, SweepRefreshIntervalS = 4.5f;
    private const float SiloSetbackM = 28000f, SiloEdgeMarginM = 3000f, SiloStepBackM = 2500f;
    private const float AiRepositionIntervalS = 50f, AiHysteresisMarginM = 5000f;
    private const int MaxRevealPerPass = 48;
    private const float DazzleNoticeGapS = 90f; // jamming flickers as trucks come and go

    private static readonly string[] PreferredAsatDonorKeys = { "CruiseMissile", "AGM_heavy", "SAM_Radar1" };

    private sealed class SatRuntime
    {
        public OpsSatOrbitState Orbit;
        public byte Tier;
        public float NextPassiveScanAt;
        public float NextAiMoveAt;
        public float NextDazzleNoticeAt;
    }

    private sealed class ActiveSweep
    {
        public int SiteId;
        public byte Side;
        public FactionHQ OwnerHq;
        public bool MoversOnly, IsAi;
        public GroundVehicle Lead;
        public float TargetX, TargetZ, RadiusM, UntilGameTime, NextRefreshNow;
    }

    private sealed class PendingRodImpact
    {
        public int PadSiteId;
        public byte Side;
        public PersistentID OwnerId;
        public float X, Z;
        public float ImpactGameTime;
        public bool IsStarfall;
    }

    private sealed class AsatFlight
    {
        public int PadSiteId;
        public byte AttackerSide, EnemySide;
        public FactionHQ EnemyHq;
        public Missile Rocket;
        public string SourceId;
        public float LiftOffNow, ImpactNow, DenialDurationS;
        public bool RevealedAfterLiftoff;
    }

    internal static SpaceOpsHandler Active { get; private set; }
    internal static void ClearStaticRefs() => Active = null;

    private readonly Dictionary<byte, SatRuntime> satRuntimes = new Dictionary<byte, SatRuntime>(4);
    private readonly List<ActiveSweep> activeSweeps = new List<ActiveSweep>(8);
    private readonly List<PendingRodImpact> pendingRodImpacts = new List<PendingRodImpact>(8);
    private readonly List<AsatFlight> activeAsats = new List<AsatFlight>(4);
    private readonly List<byte> activeSidesScratch = new List<byte>(8);
    private readonly List<(Unit Unit, int Priority, float DistSq)> revealCandidates = new List<(Unit, int, float)>(64);
    private static readonly Comparison<(Unit Unit, int Priority, float DistSq)> ByPriorityThenRange = (a, b) =>
    {
        int c = a.Priority.CompareTo(b.Priority);
        return c != 0 ? c : a.DistSq.CompareTo(b.DistSq);
    };
    private readonly Dictionary<byte, float> spaceDeniedUntilBySide = new Dictionary<byte, float>(4);
    // SA-74K launches in flight (Time.time at orbit) and sides whose satellite is up, linked or not.
    private readonly Dictionary<byte, float> orbitAtBySide = new Dictionary<byte, float>(4);
    private readonly HashSet<byte> sidesInOrbit = new HashSet<byte>();
    private OpsService ops;
    private Encyclopedia cachedEncyclopedia;
    private MissileDefinition asatDonorDef;
    private bool hasFallingDrop;

    public WarOpsFamily Family => WarOpsFamily.Space;

    public void Initialize(OpsService opsService)
    {
        Active = this;
        ops = opsService;
    }

    public void Reset()
    {
        for (int i = activeAsats.Count - 1; i >= 0; i--)
            if (activeAsats[i].Rocket != null) SpaceAsatRocket.Remove(activeAsats[i].Rocket);
        activeAsats.Clear();
        activeSweeps.Clear();
        pendingRodImpacts.Clear();
        activeSidesScratch.Clear();
        revealCandidates.Clear();
        satRuntimes.Clear();
        spaceDeniedUntilBySide.Clear();
        orbitAtBySide.Clear();
        sidesInOrbit.Clear();
        cachedEncyclopedia = null;
        asatDonorDef = null;
        hasFallingDrop = false;
        if (SpaceVisuals.Active != null) SpaceVisuals.Active.ResetForScene();
    }

    public void Tick(float dt, float now)
    {
        if (ops == null) return;
        EnsureDefinitions();
        float gameTime = WarState.GameTime;
        EnsureSatellites(gameTime);
        TickOrbitalTracks(gameTime);
        TickActiveSweeps(now, gameTime);
        TickDrops(gameTime);
        TickPendingRodImpacts(gameTime);
        TickPassiveOverwatch(gameTime);
        TickAiManeuvering(gameTime);
        TickAsatFlights(gameTime);
    }

    internal void TickRodImpactsFast(float gameTime)
    {
        if (ops == null || (!hasFallingDrop && pendingRodImpacts.Count == 0)) return;
        try
        {
            if (hasFallingDrop) TickDrops(gameTime);
            if (pendingRodImpacts.Count > 0) TickPendingRodImpacts(gameTime);
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("SpaceOps.TickRodImpactsFast", ex);
        }
    }

    public void OnSiteDestroyed(int siteId)
    {
        for (int i = activeSweeps.Count - 1; i >= 0; i--) if (activeSweeps[i].SiteId == siteId) activeSweeps.RemoveAt(i);
        if (ops == null || !ops.TryGetSite(siteId, out OpsSiteRecord destroyed, out _) || destroyed.Kind != WarOpsSiteKind.LaunchPad) return;

        float now = Time.time;
        for (int i = activeAsats.Count - 1; i >= 0; i--)
            if (activeAsats[i].PadSiteId == siteId && now < activeAsats[i].LiftOffNow)
            { if (activeAsats[i].Rocket != null) SpaceAsatRocket.Remove(activeAsats[i].Rocket); activeAsats.RemoveAt(i); }

        // The satellite keeps its link while any FOB on the side still has a ground station.
        if (ops.HasSiteOfKind(destroyed.Side, WarOpsSiteKind.LaunchPad)) return;
        OpsSiteRecord sat = FindSiteBySideAndKind(destroyed.Side, WarOpsSiteKind.Satellite);
        if (sat == null || !sat.Alive) return;
        WarState.RemoveEffectsBySource(OpsService.SourceIdFor(sat));
        for (int i = activeSweeps.Count - 1; i >= 0; i--) if (activeSweeps[i].SiteId == sat.Id) activeSweeps.RemoveAt(i);
        ops.NotifySiteDestroyed(sat.Id,
            $"Last ground station lost, {OpsDefinitions.SiteLabel(sat.Kind)} link lost",
            "Enemy satellite link lost, their last ground station is gone");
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
            WarOpsActionId.DropPod => BeginPodDrop(ctx, out causalSentence),
            _ => false,
        };
    }

    // ---- Stationary Satellite State & Reposition Burn ----

    internal void EnsureStationForSide(byte side, out float sx, out float sz)
    {
        SatRuntime rt = GetOrCreateRuntime(side);
        OpsOrbit.Evaluate(in rt.Orbit, WarState.GameTime, out sx, out sz, out _, out _);
    }

    internal bool TryGetSnapshot(byte side, float gameTime, out SupportSatSnapshot snap)
    {
        OpsSiteRecord sat = ops != null ? FindSiteBySideAndKind(side, WarOpsSiteKind.Satellite) : null;
        if (sat == null || !sat.Alive || !satRuntimes.TryGetValue(side, out SatRuntime rt))
        {
            snap = default;
            return false;
        }
        OpsOrbit.Evaluate(in rt.Orbit, gameTime, out float x, out float z, out bool burning, out float progress);
        bool dazzled = rt.Orbit.IsDazzled(gameTime);
        snap = new SupportSatSnapshot(
            alive: true, burning: burning, dazzled: dazzled, tier: rt.Tier,
            x: x, z: z,
            burnFromX: rt.Orbit.BurnFromX, burnFromZ: rt.Orbit.BurnFromZ,
            stationX: rt.Orbit.StationX, stationZ: rt.Orbit.StationZ,
            burnProgress01: progress,
            burnRemainingS: burning ? MathF.Max(0f, rt.Orbit.BurnEnd - gameTime) : 0f,
            burnCooldownRemainingS: MathF.Max(0f, rt.Orbit.BurnCooldownUntil - gameTime),
            footprintM: OpsOrbit.FootprintM,
            passiveFootprintM: dazzled ? OpsOrbit.DazzledFootprintM : OpsOrbit.FootprintM);
        return true;
    }

    internal OpsSatelliteWire[] ExportSatellites(byte peerSide)
    {
        if (satRuntimes.Count == 0 || ops == null) return Array.Empty<OpsSatelliteWire>();
        var list = new List<OpsSatelliteWire>(satRuntimes.Count);
        foreach (KeyValuePair<byte, SatRuntime> kv in satRuntimes)
        {
            byte side = kv.Key;
            OpsSiteRecord sat = FindSiteBySideAndKind(side, WarOpsSiteKind.Satellite);
            if (sat == null || !sat.Alive) continue;
            SatRuntime rt = kv.Value;
            bool own = side == peerSide;
            list.Add(new OpsSatelliteWire
            {
                Side = side,
                Tier = rt.Tier,
                StationX = rt.Orbit.StationX,
                StationZ = rt.Orbit.StationZ,
                BurnFromX = rt.Orbit.BurnFromX,
                BurnFromZ = rt.Orbit.BurnFromZ,
                BurnStart = rt.Orbit.BurnStart,
                BurnEnd = rt.Orbit.BurnEnd,
                BurnCooldownUntil = own ? rt.Orbit.BurnCooldownUntil : 0f,
                DazzledUntil = rt.Orbit.DazzledUntil,
            });
        }
        return list.Count > 0 ? list.ToArray() : Array.Empty<OpsSatelliteWire>();
    }

    internal bool TryRepositionSatellite(
        byte side, ulong owner, bool hasOwnSpaceUplink, bool noFob, float destX, float destZ, out string sentence)
    {
        sentence = string.Empty;
        if (ops == null || side == 0 || !float.IsFinite(destX) || !float.IsFinite(destZ))
        { sentence = "Invalid orbital target"; return false; }

        float gameTime = WarState.GameTime;
        if (IsSpaceDenied(side, gameTime))
        { sentence = "Space denied · satellite offline"; return false; }

        OpsSiteRecord sat = FindSiteBySideAndKind(side, WarOpsSiteKind.Satellite);
        if (sat == null || !sat.Alive)
        {
            if (noFob)
            {
                EnsureStationForSide(side, out float sx, out float sz);
                sat = ops.RegisterSite(side, WarOpsSiteKind.Satellite, 0, null, sx, sz, tracksUnit: false);
                sat.Tier = OpsDefinitions.MaxTier;
                sidesInOrbit.Add(side);
            }
            else
            {
                sentence = "No satellite linked in orbit";
                return false;
            }
        }

        if (!noFob && owner != PlayerIdentity.None && !hasOwnSpaceUplink)
        { sentence = "Build a Ground Station (Space L1) at your FOB first"; return false; }

        if (HasFallingRod(side, gameTime))
        { sentence = "Tungsten Rod descending · wait for impact"; return false; }

        SatRuntime rt = GetOrCreateRuntime(side);
        OpsOrbit.Evaluate(in rt.Orbit, gameTime, out float curX, out float curZ, out bool burning, out _);
        if (burning)
        { sentence = $"Satellite already burning · {(int)MathF.Ceiling(rt.Orbit.BurnEnd - gameTime)}s left"; return false; }
        if (!noFob && gameTime < rt.Orbit.BurnCooldownUntil)
        { sentence = $"Thrusters recharging · {(int)MathF.Ceiling(rt.Orbit.BurnCooldownUntil - gameTime)}s"; return false; }

        Vector2 span = TheaterFrame.Resolve();
        OpsOrbit.ClampToTheater(destX, destZ, span.x, span.y, out float tx, out float tz);
        float dx = tx - curX, dz = tz - curZ;
        if (dx * dx + dz * dz < OpsOrbit.MinHopM * OpsOrbit.MinHopM)
        { sentence = "Satellite is already stationed there"; return false; }

        if (!noFob)
        {
            OpsAuthority auth = ops.ResolveAuthority(owner);
            float effCost = OpsOrbit.EffectiveRepositionCost(auth.CostFactor(WarOpsFamily.Space), WarState.GetOpsCostFactor(side));
            if (!ops.TrySpendOp(side, owner, effCost, out _, out string opFail))
            {
                sentence = opFail;
                return false;
            }
        }

        float transit = OpsOrbit.ComputeTransitSeconds(curX, curZ, tx, tz, noFob);
        rt.Orbit.BurnFromX = curX;
        rt.Orbit.BurnFromZ = curZ;
        rt.Orbit.StationX = tx;
        rt.Orbit.StationZ = tz;
        rt.Orbit.BurnStart = gameTime;
        rt.Orbit.BurnEnd = gameTime + transit;
        rt.Orbit.BurnCooldownUntil = rt.Orbit.BurnEnd + (noFob ? 0f : OpsOrbit.RepositionCooldownS);

        OpsService.ResolveTarget(0, tx, tz, out _, out _, out _, out string targetName, out _);
        sentence = $"Orbital burn initiated · station over {targetName} in {(int)MathF.Ceiling(transit)}s";
        ops.MarkDirtyAndSync();
        return true;
    }

    private bool HasFallingRod(byte side, float gameTime)
    {
        IReadOnlyList<OpsSiteRecord> sites = ops.DomainSites;
        for (int i = 0; i < sites.Count; i++)
        {
            OpsSiteRecord s = sites[i];
            if (s.Side == side && s.Alive && s.HasActiveAction && s.ActiveAction == WarOpsActionId.TungstenRod &&
                s.Stage == 1 && gameTime < s.ActiveFrom + OpsOrders.DropSeconds)
                return true;
        }
        return false;
    }

    private SatRuntime GetOrCreateRuntime(byte side)
    {
        if (satRuntimes.TryGetValue(side, out SatRuntime rt)) return rt;
        Vector2 span = TheaterFrame.Resolve();
        OpsOrbit.InitialStation(side, WarState.Available ? WarState.Snapshot.Zones : null, span.x, span.y, out float ix, out float iz);
        rt = new SatRuntime
        {
            Orbit = new OpsSatOrbitState { StationX = ix, StationZ = iz, BurnFromX = ix, BurnFromZ = iz },
            Tier = ComputeSpaceTier(side),
            NextPassiveScanAt = WarState.GameTime + 2f,
            NextAiMoveAt = WarState.GameTime + 20f,
        };
        satRuntimes[side] = rt;
        return rt;
    }

    private byte ComputeSpaceTier(byte side)
    {
        if (SupportFrontState.OpsWithoutFob) return OpsDefinitions.MaxTier;
        byte best = 1;
        IReadOnlyList<OpsSiteRecord> sites = ops.DomainSites;
        for (int i = 0; i < sites.Count; i++)
        {
            OpsSiteRecord s = sites[i];
            if (s.Side == side && s.Alive && s.Kind == WarOpsSiteKind.LaunchPad && s.Tier > best) best = s.Tier;
        }
        return best;
    }

    // ---- Tungsten Rod & Starfall (Exact-Point Physical Kinetic Strikes) ----

    private bool BeginDrop(in OpsActionContext ctx, out string sentence)
    {
        if (ops.IsInFriendlySafeZone(ctx.Side, ctx.TargetX, ctx.TargetZ))
        {
            sentence = "Blocked · too close to friendly airbase or FOB";
            return false;
        }
        if (!CanDropFromOrbit(ctx, out sentence)) return false;
        // The pad owns the paid action, leaving the imager free to track during the drop.
        ctx.Site.Stage = 1;
        ctx.Site.EffectAt = ctx.GameTime + OpsOrders.DropSeconds;
        ctx.Site.ActiveUntilGameTime = ctx.Site.EffectAt + ctx.Def.DurationS;
        hasFallingDrop = true;
        ops.WarnFobUnder(new GlobalPosition(ctx.TargetX, 0f, ctx.TargetZ), ctx.Side, OpsOrders.DropSeconds, OpsOrbit.RodBlastM + 145f);
        string rodLabel = ctx.Def.Mode == 1 ? "Starfall 3-rod salvo" : "Tungsten Rod";
        sentence = $"{rodLabel} released · impact in {OpsOrders.DropSeconds:0}s";
        return true;
    }

    private bool CanDropFromOrbit(in OpsActionContext ctx, out string sentence)
    {
        if (IsSpaceDenied(ctx.Side, ctx.GameTime))
        {
            sentence = "Space denied · orbital weapons offline";
            return false;
        }
        SatRuntime rt = GetOrCreateRuntime(ctx.Side);
        OpsOrbit.Evaluate(in rt.Orbit, ctx.GameTime, out float sx, out float sz, out bool burning, out _);
        if (burning)
        {
            sentence = $"Satellite maneuvering · burn completes in {(int)MathF.Ceiling(rt.Orbit.BurnEnd - ctx.GameTime)}s";
            return false;
        }
        if (!OpsOrbit.Covers(sx, sz, ctx.TargetX, ctx.TargetZ, OpsOrbit.FootprintM))
        {
            sentence = "Target outside 30 km satellite footprint · reposition satellite first";
            return false;
        }
        sentence = string.Empty;
        return true;
    }

    private bool BeginPodDrop(in OpsActionContext ctx, out string sentence)
    {
        if (!CanDropFromOrbit(ctx, out sentence)) return false;
        if (!TryFindPodSpot(ctx.TargetX, ctx.TargetZ, out GlobalPosition spot))
        {
            sentence = "No open, level ground for a pod within 800 m";
            return false;
        }
        float fallS = Sa74ControlState.DropOrbitalPod(spot, new GlobalPosition(ctx.Site.X, 0f, ctx.Site.Z), ctx.OwnerHq);
        if (fallS <= 0f)
        {
            sentence = "No drop pod available";
            return false;
        }
        ctx.Site.ActiveTargetX = spot.x;
        ctx.Site.ActiveTargetZ = spot.z;
        ctx.Site.EffectAt = ctx.GameTime + fallS;
        ctx.Site.ActiveUntilGameTime = ctx.Site.EffectAt + ctx.Def.DurationS;
        ops.WarnFobUnder(spot, ctx.Side, fallS);
        OpsService.ApplyDefaultZoneEffect(ctx, fallS);
        sentence = $"Drop pod released · touchdown in {MathF.Ceiling(fallS):0}s";
        return true;
    }

    /// <summary>The aim point, or the nearest room round it: a sector's marker mostly stands in a town.</summary>
    private static bool TryFindPodSpot(float x, float z, out GlobalPosition spot)
    {
        const float HalfM = 14f, MaxStepM = 2.5f, RingStepM = 100f;
        for (int i = 0; i <= 8 * 12; i++)
        {
            float radius = (i + 11) / 12 * RingStepM, angle = i * (MathF.PI / 6f);
            var at = new GlobalPosition(x + MathF.Sin(angle) * radius, 0f, z + MathF.Cos(angle) * radius);
            if (!PathfindingAgent.RaycastTerrain(at, out RaycastHit hit) ||
                !GroundPlacement.OpenGround(hit.point, HalfM, MaxStepM, HalfM, out Vector3 ground)) continue;
            spot = ground.ToGlobalPosition();
            return true;
        }
        spot = default;
        return false;
    }

    private void TickDrops(float gameTime)
    {
        IReadOnlyList<OpsSiteRecord> sites = ops.DomainSites;
        bool anyStillFalling = false;
        for (int i = 0; i < sites.Count; i++)
        {
            OpsSiteRecord pad = sites[i];
            if (!pad.Alive || !pad.HasActiveAction || pad.ActiveAction != WarOpsActionId.TungstenRod ||
                pad.Stage != 1) continue;
            float impactBase = pad.ActiveFrom + OpsOrders.DropSeconds;
            if (gameTime < impactBase)
            {
                anyStillFalling = true;
                continue;
            }
            pad.Stage = 2;

            PersistentID ownerId = ops.TryGetSiteUnit(pad.Id, out Unit padUnit) && padUnit != null ? padUnit.persistentID : PersistentID.None;
            if (pad.Mode == 1)
            {
                // 3-rod deterministic Starfall cluster: rod 0 immediate, rods 1-2 staggered by 0.45s.
                for (int r = 0; r < 3; r++)
                {
                    OpsOrbit.StarfallOffset(r, pad.ActiveFrom, out float ox, out float oz);
                    if (r == 0)
                        ExecutePhysicalRodImpact(pad.ActiveTargetX + ox, pad.ActiveTargetZ + oz, ownerId, isStarfall: true);
                    else
                        pendingRodImpacts.Add(new PendingRodImpact
                        {
                            PadSiteId = pad.Id, Side = pad.Side, OwnerId = ownerId,
                            X = pad.ActiveTargetX + ox, Z = pad.ActiveTargetZ + oz,
                            ImpactGameTime = impactBase + r * OpsOrbit.StarfallStaggerS,
                            IsStarfall = true,
                        });
                }
            }
            else
            {
                ExecutePhysicalRodImpact(pad.ActiveTargetX, pad.ActiveTargetZ, ownerId, isStarfall: false);
            }

            // Apply strategic zone/link/readiness effects if impact landed inside a still-hostile sector.
            bool zoneAffected = false;
            string zoneName = OpsService.ResolveZoneName(pad.ActiveTargetZoneId);
            if (WarState.TryGetZone(pad.ActiveTargetZoneId, out WarZoneView zone) && OpsOrders.Hostile(pad.Side, zone))
            {
                float zdx = pad.ActiveTargetX - zone.X, zdz = pad.ActiveTargetZ - zone.Z;
                float zReach = MathF.Max(zone.RadiusM, 6000f);
                if (zdx * zdx + zdz * zdz <= zReach * zReach &&
                    OpsDefinitions.TryGetAction(pad.ActiveAction, out OpsActionDef stock))
                {
                    zoneAffected = true;
                    zoneName = zone.Name;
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
                        WarGroupView[] groups = snap.Groups;
                        if (groups != null && groups.Length > 0)
                        {
                            float zReachSq = zReach * zReach;
                            for (int j = 0; j < groups.Length; j++)
                            {
                                WarGroupView g = groups[j];
                                if (g.Side != zone.Owner) continue;
                                float gdx = g.X - zone.X, gdz = g.Z - zone.Z;
                                if (g.TargetZoneId == zone.Id || gdx * gdx + gdz * gdz <= zReachSq)
                                    Apply(WarEffectTargetKind.Group, g.Id, "readiness", WarEffectOp.Freeze, 0f);
                            }
                        }
                    }
                }
            }

            string msg = pad.Mode == 1
                ? (zoneAffected ? $"Starfall impact · {zoneName} · supply severed" : "Starfall kinetic cluster impact")
                : (zoneAffected ? $"Orbital impact · {zoneName} · strength reduced" : "Tungsten Rod kinetic impact");
            ops.BroadcastFeedback(pad.Side, zoneAffected ? pad.ActiveTargetZoneId : 0, "Orbit", msg, false);
            ops.TellJoined(pad.Side, HudTone.Ready, msg);
            ops.MarkDirtyAndSync();
        }
        hasFallingDrop = anyStillFalling;
    }

    private void TickPendingRodImpacts(float gameTime)
    {
        for (int i = pendingRodImpacts.Count - 1; i >= 0; i--)
        {
            PendingRodImpact p = pendingRodImpacts[i];
            if (gameTime < p.ImpactGameTime) continue;
            pendingRodImpacts.RemoveAt(i);
            ExecutePhysicalRodImpact(p.X, p.Z, p.OwnerId, p.IsStarfall);
        }
    }

    private void ExecutePhysicalRodImpact(float worldX, float worldZ, PersistentID ownerId, bool isStarfall)
    {
        if (!GameAccess.IsServer() || Datum.origin == null) return;
        var probe = new GlobalPosition(worldX, 0f, worldZ);
        Vector3 localGround = PathfindingAgent.RaycastTerrain(probe, out RaycastHit hit)
            ? hit.point
            : probe.ToLocalPosition();
        GlobalPosition globalGround = localGround.ToGlobalPosition();
        float peak = isStarfall ? 6500f : 16000f;
        float coreR = isStarfall ? 55f : 95f;
        float maxR = isStarfall ? OpsOrbit.StarfallBlastM : OpsOrbit.RodBlastM;
        FiresBlast.Apply(localGround, ownerId, peak, coreR, maxR, ops.RodBlastScale);
        ops.DamageFobs(globalGround, isStarfall ? 400f : 1800f, ownerId, opsRound: true, minFortify: 1);
    }

    // ---- Instant Footprint-Bound Recon & GMTI Sweeps ----

    private bool ExecuteSweep(in OpsActionContext ctx, bool moversOnly, out string causalSentence)
    {
        if (!ops.HasSiteOfKind(ctx.Side, WarOpsSiteKind.LaunchPad) || IsSpaceDenied(ctx.Side, ctx.GameTime))
        { causalSentence = "SPACE downlink offline"; return false; }

        SatRuntime rt = GetOrCreateRuntime(ctx.Side);
        OpsOrbit.Evaluate(in rt.Orbit, ctx.GameTime, out float sx, out float sz, out bool burning, out _);
        if (burning)
        {
            causalSentence = $"Satellite maneuvering · burn completes in {(int)MathF.Ceiling(rt.Orbit.BurnEnd - ctx.GameTime)}s";
            return false;
        }
        if (!OpsOrbit.Covers(sx, sz, ctx.TargetX, ctx.TargetZ, OpsOrbit.FootprintM))
        {
            causalSentence = "Target outside 30 km satellite footprint · reposition satellite first";
            return false;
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
            SiteId = ctx.Site.Id, Side = ctx.Side, OwnerHq = ctx.OwnerHq, MoversOnly = moversOnly, IsAi = ctx.IsAi,
            Lead = moversOnly && ctx.Def.Mode == 1 ? FindMover(ctx, radius) : null,
            TargetX = ctx.TargetX, TargetZ = ctx.TargetZ, RadiusM = radius,
            UntilGameTime = ctx.GameTime + ctx.Def.DurationS, NextRefreshNow = ctx.Now + SweepRefreshIntervalS,
        });
        // The war spine drops a side's zone effects over its own sector, so no bonus is promised there.
        bool bonus = WarState.TryGetZone(ctx.ZoneId, out WarZoneView swept) && swept.Owner != ctx.Side;
        return moversOnly
            ? $"GMTI sweep on {ctx.TargetName}, {revealed} convoy target{(revealed == 1 ? "" : "s")} {(bonus ? "tagged for strike" : "tracked")}"
            : $"Orbital scan over {ctx.TargetName}, {revealed} contact{(revealed == 1 ? "" : "s")} and {samCount} SAM threat{(samCount == 1 ? "" : "s")} revealed{(bonus ? " (+20% odds)" : "")}";
    }

    // ---- Passive Orbital Overwatch & Cyber Dazzle ----

    private void TickPassiveOverwatch(float gameTime)
    {
        IReadOnlyList<OpsSiteRecord> sites = ops.DomainSites;
        for (int i = 0; i < sites.Count; i++)
        {
            OpsSiteRecord sat = sites[i];
            if (sat.Kind != WarOpsSiteKind.Satellite || !sat.Alive) continue;
            byte side = sat.Side;
            if (IsSpaceDenied(side, gameTime) || !ops.HasSiteOfKind(side, WarOpsSiteKind.LaunchPad)) continue;

            SatRuntime rt = GetOrCreateRuntime(side);
            byte tier = ComputeSpaceTier(side);
            if (rt.Tier != tier) { rt.Tier = tier; ops.MarkDirtyAndSync(); }

            OpsOrbit.Evaluate(in rt.Orbit, gameTime, out float sx, out float sz, out bool burning, out _);

            bool wasDazzled = rt.Orbit.IsDazzled(gameTime);
            float prevDazzledUntil = rt.Orbit.DazzledUntil;
            if (TryGetSatelliteDazzleUntil(side, sx, sz, gameTime, prevDazzledUntil, out float dazzleUntil))
                rt.Orbit.DazzledUntil = dazzleUntil;
            else
                rt.Orbit.DazzledUntil = 0f;
            bool isDazzled = rt.Orbit.IsDazzled(gameTime);
            if (isDazzled != wasDazzled || (isDazzled && MathF.Abs(rt.Orbit.DazzledUntil - prevDazzledUntil) > 1.5f))
                ops.MarkDirtyAndSync();
            if (isDazzled && !wasDazzled && gameTime >= rt.NextDazzleNoticeAt)
            {
                rt.NextDazzleNoticeAt = gameTime + DazzleNoticeGapS;
                TellSide(side, "Our satellite is jammed, coverage halved");
            }

            if (burning || gameTime < rt.NextPassiveScanAt) continue;
            rt.NextPassiveScanAt = gameTime + (isDazzled ? OpsOrbit.DazzledScanIntervalS : OpsOrbit.PassiveScanIntervalS);

            FactionHQ hq = ops.FindHqForSide(side);
            if (hq == null) continue;
            float radius = isDazzled ? OpsOrbit.DazzledFootprintM : OpsOrbit.FootprintM;
            RevealPassiveSurfaceUnits(hq, sx, sz, radius);
        }
    }

    private bool TryGetSatelliteDazzleUntil(
        byte side, float satX, float satZ, float gameTime, float currentDazzledUntil, out float dazzleUntil)
    {
        // 1. Check if hostile Cyber EW overlaps within (jamRadius + 10 km) of the satellite's nadir center.
        float best = GetPointJamUntil(side, satX, satZ, OpsOrbit.DazzleOverlapMarginM, gameTime, currentDazzledUntil);

        // 2. Check if ALL standing Ground Stations (LaunchPads) for this side are under hostile Cyber EW.
        int pads = 0, jammedPads = 0;
        float minPadUntil = float.MaxValue;
        IReadOnlyList<OpsSiteRecord> sites = ops.DomainSites;
        for (int i = 0; i < sites.Count; i++)
        {
            OpsSiteRecord s = sites[i];
            if (s.Side != side || !s.Alive || s.Kind != WarOpsSiteKind.LaunchPad) continue;
            pads++;
            float padUntil = GetPointJamUntil(side, s.X, s.Z, 0f, gameTime, currentDazzledUntil);
            if (padUntil > gameTime)
            {
                jammedPads++;
                if (padUntil < minPadUntil) minPadUntil = padUntil;
            }
        }
        if (pads > 0 && jammedPads == pads && minPadUntil > best)
            best = minPadUntil;

        dazzleUntil = best;
        return best > gameTime;
    }

    private float GetPointJamUntil(byte victimSide, float x, float z, float extraMarginM, float gameTime, float currentDazzledUntil)
    {
        float best = 0f;
        IReadOnlyList<OpsJamWire> jams = ops.ActiveJams;
        for (int i = 0; i < jams.Count; i++)
        {
            OpsJamWire j = jams[i];
            if (j.JammerSide == victimSide || (j.UntilGameTime > 0f && gameTime >= j.UntilGameTime)) continue;
            float r = j.RadiusM + extraMarginM;
            float dx = x - j.X, dz = z - j.Z;
            if (dx * dx + dz * dz <= r * r)
            {
                float until = j.UntilGameTime > 0f
                    ? j.UntilGameTime
                    : (currentDazzledUntil > gameTime + 3f ? currentDazzledUntil : gameTime + 15f);
                if (until > best) best = until;
            }
        }
        return best;
    }

    private void RevealPassiveSurfaceUnits(FactionHQ hq, float cx, float cz, float radiusM)
    {
        List<Unit> all = UnitRegistry.allUnits;
        if (all == null || all.Count == 0) return;
        float rSq = radiusM * radiusM;
        revealCandidates.Clear();
        for (int i = 0; i < all.Count; i++)
        {
            Unit u = all[i];
            if (u == null || u.disabled || u.NetworkHQ == null || u.NetworkHQ == hq) continue;
            // Surface units only: never reveal airborne Aircraft or Missiles in free passive overwatch.
            if (u is Aircraft || u is Missile) continue;
            GlobalPosition p = u.GlobalPosition();
            float dx = p.x - cx, dz = p.z - cz;
            float d2 = dx * dx + dz * dz;
            if (d2 > rSq) continue;

            int prio = 3;
            if (IsSamOrRadarThreat(u)) prio = 0;
            else if (!string.IsNullOrEmpty(u.UniqueName) && u.UniqueName.StartsWith(OpsService.TruckUniquePrefix, StringComparison.Ordinal)) prio = 1;
            else if (u is GroundVehicle && MathF.Abs(u.speed) >= 1.5f) prio = 2;
            revealCandidates.Add((u, prio, d2));
        }
        if (revealCandidates.Count == 0) return;
        revealCandidates.Sort(ByPriorityThenRange);
        int count = Math.Min(revealCandidates.Count, OpsOrbit.PassiveRevealCap);
        for (int i = 0; i < count; i++)
        {
            try { hq.RpcUpdateTrackingInfo(revealCandidates[i].Unit.persistentID); }
            catch (Exception ex) { ModLog.WarnOnce("SpaceOps.PassiveReveal", ex); }
        }
    }

    // ---- AI-Only Side Orbital Maneuvering ----

    private void TickAiManeuvering(float gameTime)
    {
        if (!MissionProfile.AllowsModule("living-war") || !WarState.Available) return;
        WarSnapshotView snap = WarState.Snapshot;
        IReadOnlyList<OpsSiteRecord> sites = ops.DomainSites;
        for (int i = 0; i < sites.Count; i++)
        {
            OpsSiteRecord sat = sites[i];
            if (sat.Kind != WarOpsSiteKind.Satellite || !sat.Alive) continue;
            byte side = sat.Side;
            if (IsSpaceDenied(side, gameTime) || HasFallingRod(side, gameTime)) continue;

            // AI-only sides exclusively: never override a human faction's parked satellite.
            FactionHQ hq = ops.FindHqForSide(side);
            if (hq != null)
            {
                IReadOnlyList<Player> players = hq.GetPlayers(false);
                if (players != null && players.Count > 0) continue;
            }

            SatRuntime rt = GetOrCreateRuntime(side);
            if (gameTime < rt.NextAiMoveAt || rt.Orbit.IsBurning(gameTime) || gameTime < rt.Orbit.BurnCooldownUntil) continue;
            rt.NextAiMoveAt = gameTime + AiRepositionIntervalS;

            if (!TryPickAiSatelliteTarget(side, in snap, out float tx, out float tz)) continue;
            if (OpsOrbit.Covers(rt.Orbit.StationX, rt.Orbit.StationZ, tx, tz, OpsOrbit.FootprintM - AiHysteresisMarginM)) continue;

            TryRepositionSatellite(side, PlayerIdentity.None, hasOwnSpaceUplink: true, noFob: false, tx, tz, out _);
        }
    }

    private bool TryPickAiSatelliteTarget(byte side, in WarSnapshotView snap, out float tx, out float tz)
    {
        tx = 0f;
        tz = 0f;
        // 1. Active offensive target zone
        for (int i = 0; i < snap.Offensives.Count; i++)
        {
            WarOffensiveView o = snap.Offensives[i];
            if (o.Side != side || o.PathZoneIds.Length == 0) continue;
            for (int p = 0; p < o.PathZoneIds.Length; p++)
            {
                if (WarState.TryGetZone(o.PathZoneIds[p], out WarZoneView zv) && zv.Owner != side)
                { tx = zv.X; tz = zv.Z; return true; }
            }
        }
        // 2. Contested front zone
        for (int i = 0; i < snap.Zones.Count; i++)
        {
            WarZoneView zv = snap.Zones[i];
            if (zv.CandidateOwner != 0 && (zv.Owner == side || zv.CandidateOwner == side))
            { tx = zv.X; tz = zv.Z; return true; }
        }
        // 3. Tracked enemy FOB
        IReadOnlyList<OpsBaseWire> bases = ops.Bases;
        for (int i = 0; i < bases.Count; i++)
        {
            if (bases[i].Side != 0 && bases[i].Side != side && bases[i].Tracked)
            { tx = bases[i].X; tz = bases[i].Z; return true; }
        }
        // 4. Nearest hostile airbase / zone
        for (int i = 0; i < snap.Zones.Count; i++)
        {
            WarZoneView zv = snap.Zones[i];
            if (zv.Owner != 0 && zv.Owner != side && zv.Kind == WarZoneKind.Airbase)
            { tx = zv.X; tz = zv.Z; return true; }
        }
        return false;
    }

    // ---- ASAT & Lifecycle ----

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
        byte launching = ctx.Side;
        ops.TellJoined(s => s != launching, HudTone.Warning, "HOSTILE ASAT LAUNCH. INTERCEPT ASCENDING ROCKET", chime: false);
        causalSentence = $"ASAT interceptor launching from {OpsService.ResolveZoneName(ctx.Site.ZoneId)} ({(int)AsatAscentDurationS}s to orbit)";
        return true;
    }

    private bool TrySpawnAsatRocket(in OpsActionContext ctx, byte enemySide, out AsatFlight flight)
    {
        flight = null;
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (asatDonorDef == null || spawner == null || !spawner.IsServer || ctx.OwnerHq == null) return false;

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
            // Not the pad's source id: losing the pad must not lift the denial from the display alone.
            Rocket = rocket, SourceId = "ops:" + ctx.Side + ":asat", LiftOffNow = Time.time + AsatLiftOffDelayS,
            ImpactNow = Time.time + AsatAscentDurationS, DenialDurationS = ctx.Def.DurationS,
        };
        return true;
    }

    private void TickOrbitalTracks(float gameTime)
    {
        IReadOnlyList<OpsSiteRecord> sites = ops.DomainSites;
        for (int i = 0; i < sites.Count; i++)
        {
            OpsSiteRecord rec = sites[i];
            if (rec.Kind != WarOpsSiteKind.Satellite || !rec.Alive) continue;
            if (!ops.HasSiteOfKind(rec.Side, WarOpsSiteKind.LaunchPad))
            {
                WarState.RemoveEffectsBySource(OpsService.SourceIdFor(rec));
                ops.NotifySiteDestroyed(rec.Id,
                    "Satellite link lost, launch site offline",
                    "Enemy satellite link lost, their launch site is offline");
                continue;
            }
            if (satRuntimes.TryGetValue(rec.Side, out SatRuntime rt))
            {
                OpsOrbit.Evaluate(in rt.Orbit, gameTime, out rec.X, out rec.Z, out _, out _);
            }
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

            // Expire active sweep cleanly if the satellite has moved out of footprint range of the swept target.
            if (satRuntimes.TryGetValue(s.Side, out SatRuntime rt))
            {
                OpsOrbit.Evaluate(in rt.Orbit, gameTime, out float sx, out float sz, out _, out _);
                if (!OpsOrbit.Covers(sx, sz, s.TargetX, s.TargetZ, OpsOrbit.FootprintM))
                {
                    if (ops.TryGetSite(s.SiteId, out OpsSiteRecord satRec, out _))
                    {
                        WarState.RemoveEffectsBySource(OpsService.SourceIdFor(satRec));
                        satRec.HasActiveAction = false;
                        satRec.ActiveActionLabel = string.Empty;
                        ops.MarkDirtyAndSync();
                    }
                    activeSweeps.RemoveAt(i);
                    // Not "the satellite left": a followed convoy can also drive out from under it.
                    if (!s.IsAi) TellSide(s.Side, $"Our {(s.MoversOnly ? "GMTI track" : "orbital scan")} ended, the area is out of satellite coverage");
                    continue;
                }
            }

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

    private void TickAsatFlights(float gameTime)
    {
        float now = Time.time; // the rocket climbs on the game clock, so a pause has to hold the timer too
        for (int i = activeAsats.Count - 1; i >= 0; i--)
        {
            AsatFlight f = activeAsats[i];
            if (f.Rocket == null || f.Rocket.disabled)
            {
                activeAsats.RemoveAt(i);
                ResolveAscent(f, gameTime, false);
                if (f.AttackerSide == WarState.LocalSide)
                    ops.BroadcastFeedback(f.AttackerSide, 0, "ASAT", "ASAT interceptor shot down before reaching orbit", isAi: false, HudTone.Caution);
                ops.TellJoined(f.AttackerSide, HudTone.Caution, "ASAT interceptor shot down before reaching orbit");
                if (f.EnemySide == WarState.LocalSide && !Application.isBatchMode && HudBus.Bound)
                    HudBus.Notice("support", HudTone.Ready, "Hostile ASAT intercepted, satellite safe", null);
                ops.TellJoined(f.EnemySide, HudTone.Ready, "Hostile ASAT intercepted, satellite safe", chime: false);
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
            if (side == WarState.LocalSide)
                ops.BroadcastFeedback(side, 0, "ASAT", "ASAT-79 reached orbit, no hostile satellite", isAi: false, HudTone.Caution);
            ops.TellJoined(side, HudTone.Caution, "ASAT-79 reached orbit, no hostile satellite");
            return;
        }
        float denialS = OpsDefinitions.TryGetAction(WarOpsActionId.AsatLaunch, out OpsActionDef def) ? def.DurationS : 45f;
        KillSatellite(side, sat.Side, "ops:" + side + ":asat79", denialS, WarState.GameTime);
    }

    /// <summary>Host: a setback every player of a side should hear of, here and on the joined machines.</summary>
    private void TellSide(byte side, string sentence)
    {
        if (side == WarState.LocalSide) ops.BroadcastFeedback(side, 0, null, sentence, isAi: false, HudTone.Caution);
        ops.TellJoined(side, HudTone.Caution, sentence);
    }

    private void KillSatellite(byte attackerSide, byte enemySide, string sourceId, float denialS, float gameTime)
    {
        OpsSiteRecord enemySat = FindSiteBySideAndKind(enemySide, WarOpsSiteKind.Satellite);
        if (enemySat != null && enemySat.Alive)
            ops.NotifySiteDestroyed(enemySat.Id, $"ASAT hit. Our satellite is destroyed, no space recon for {(int)denialS}s",
                enemy: string.Empty); // the attacker reads the impact line below

        spaceDeniedUntilBySide[enemySide] = gameTime + denialS;
        sidesInOrbit.Remove(enemySide);
        satRuntimes.Remove(enemySide);
        WarState.AddOrUpdateEffect(new WarEffectSpec
        {
            SourceId = sourceId, TargetKind = WarEffectTargetKind.Side, TargetId = enemySide,
            Stat = "space_denial", Op = WarEffectOp.Freeze, Factor = 0f,
            UntilGameTime = gameTime + denialS, Label = "asat_launch",
        });
        string impact = $"ASAT impact. Hostile satellite destroyed ({(int)denialS}s space denial)";
        if (attackerSide == WarState.LocalSide)
            ops.BroadcastFeedback(attackerSide, 0, "ASAT", impact, isAi: false, HudTone.Ready);
        ops.TellJoined(attackerSide, HudTone.Ready, impact);
        ops.MarkDirtyAndSync();
    }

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
                const string inOrbit = "SA-74K payload in orbit, stationary satellite link up";
                if (station) ops.BroadcastFeedback(side, 0, "Satellite", inOrbit, isAi: false, HudTone.Ready);
                if (station) ops.TellJoined(side, HudTone.Ready, inOrbit);
            }
            if (!station || ops.HasSiteOfKind(side, WarOpsSiteKind.Satellite) || IsSpaceDenied(side, gameTime)) continue;
            if (sidesInOrbit.Contains(side) || !TryLaunchSatellite(side)) TrySpawnSatelliteForSite(side, 0);
        }
    }

    private bool TryLaunchSatellite(byte side)
    {
        OpsSiteRecord station = FindSiteBySideAndKind(side, WarOpsSiteKind.LaunchPad);
        if (station == null || Datum.origin == null) return false;
        GlobalPosition silo = FindSilo(station.X, station.Z, TheaterFrame.Resolve());
        float toOrbit = Sa74ControlState.LaunchOrbital(silo, new GlobalPosition(0f, silo.y, 0f), side);
        if (toOrbit <= 0f) return false;
        orbitAtBySide[side] = Time.time + toOrbit;
        ops.SetLaunch(side, silo.x, silo.z, toOrbit);
        string launch = $"SA-74K satellite launch, orbit in {Mathf.CeilToInt(toOrbit)}s";
        ops.BroadcastFeedback(side, station.ZoneId, "Satellite", launch, isAi: false, HudTone.Info);
        ops.TellJoined(side, HudTone.Info, launch);
        ops.Logger?.LogInfo($"[Support.Space] SA-74K launch for side-{side} from ({silo.x:F0}, {silo.z:F0})");
        return true;
    }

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
        EnsureStationForSide(side, out float sx, out float sz);
        ops.RegisterSite(side, WarOpsSiteKind.Satellite, 0, null, sx, sz, tracksUnit: false);
        sidesInOrbit.Add(side);
        ops.Logger?.LogInfo($"[Support.Space] Linked side-{side} Stationary Satellite at ({sx:0}, {sz:0})");
        return true;
    }

    private int RevealUnits(FactionHQ hq, float targetX, float targetZ, float radiusM, bool moversOnly, out int samCount)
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

    private int RevealPass(FactionHQ hq, List<Unit> all, float targetX, float targetZ, float rSq, bool groundOnly, bool requireMoving, ref int samCount)
    {
        // Collect everything first: the cap must cut the far and harmless, not whatever registered last.
        revealCandidates.Clear();
        for (int i = 0; i < all.Count; i++)
        {
            Unit u = all[i];
            if (u == null || u.disabled || u.NetworkHQ == null || u.NetworkHQ == hq || u is Missile) continue;
            if (groundOnly && !(u is GroundVehicle)) continue;
            if (requireMoving && MathF.Abs(u.speed) < 1.5f) continue;
            GlobalPosition p = u.GlobalPosition();
            float dx = p.x - targetX, dz = p.z - targetZ;
            float d2 = dx * dx + dz * dz;
            if (d2 > rSq) continue;
            revealCandidates.Add((u, IsSamOrRadarThreat(u) ? 0 : 1, d2));
        }
        revealCandidates.Sort(ByPriorityThenRange);

        int revealed = 0;
        for (int i = 0; i < revealCandidates.Count && revealed < MaxRevealPerPass; i++)
        {
            Unit u = revealCandidates[i].Unit;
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
            return vd.vehicleType == VehicleType.R_SAM || vd.vehicleType == VehicleType.IR_SAM || vd.vehicleType == VehicleType.RDR || vd.vehicleType == VehicleType.AAA;
        return u.definition is BuildingDefinition bd && bd.buildingType == BuildingType.DEF;
    }

    private bool IsSpaceDenied(byte side, float gameTime) => spaceDeniedUntilBySide.TryGetValue(side, out float until) && gameTime < until;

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
