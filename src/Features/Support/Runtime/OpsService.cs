using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using BepInEx.Logging;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Buildings;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Support.Domain;
using BoscaliSummer.Features.Support.Patches;

namespace BoscaliSummer.Features.Support.Runtime;

[DefaultExecutionOrder(65)]
internal sealed partial class OpsService : MonoBehaviour, ISceneService
{
    internal static OpsService Active { get; private set; }

    private const float ServerTickSeconds = 1.0f;
    private const float JamMinRadiusM = 5000f;
    private const float JamDetectDelayS = 4.0f;
    private const int MaxDetectDelayEntries = 256;

    private sealed class ServerSite
    {
        public readonly OpsSiteRecord Record = new OpsSiteRecord();
        public Unit Unit;
        public bool TracksUnit = true;
        /// <summary>The FOB whose modules the site stands on (see OpsService.Bases); null for the satellite.</summary>
        public ServerBase Base;
    }

    private struct JamZoneEntry
    {
        public byte JammerSide;
        public byte ZoneOwner;
        public bool IsEffectJam;
        public float X;
        public float Z;
        public float RadiusSq;
        public float UntilGameTime;
    }

    private readonly struct LedgerKey : IEquatable<LedgerKey>
    {
        public readonly byte Side;
        public readonly ulong Owner;

        public LedgerKey(byte side, ulong owner)
        {
            Side = side;
            Owner = owner;
        }

        public bool Equals(LedgerKey other) => Side == other.Side && Owner == other.Owner;
        public override bool Equals(object obj) => obj is LedgerKey other && Equals(other);
        public override int GetHashCode() => unchecked((Owner.GetHashCode() * 397) ^ Side);
    }

    private sealed class ServerOpLedger
    {
        public byte Side;
        public ulong Owner;
        public float Balance;
        public float Cap;
        public float MinCapOverride;
        public float RankPerMin;
        public float FobPerMin;
        public byte Rank;
        public bool HasBase;
        public float LastSentBalance = float.NaN;
        public float LastSentCap = float.NaN;
        public float LastSentRankPerMin = float.NaN;
        public float LastSentFobPerMin = float.NaN;
        public byte LastSentRank = byte.MaxValue;
    }

    private readonly List<ServerSite> serverSites = new List<ServerSite>(16);
    private readonly List<OpsSiteRecord> domainSites = new List<OpsSiteRecord>(16);
    private readonly List<WarOpsSiteView> viewCache = new List<WarOpsSiteView>(16);
    private readonly List<OpsJamWire> activeJams = new List<OpsJamWire>(8);
    private readonly List<OpsLaunchWire> launches = new List<OpsLaunchWire>(4);
    private readonly List<OpsSatelliteWire> satellites = new List<OpsSatelliteWire>(4);
    private readonly Dictionary<LedgerKey, ServerOpLedger> serverLedgers = new Dictionary<LedgerKey, ServerOpLedger>(16);
    private readonly List<OpsLedgerWire> clientLedgers = new List<OpsLedgerWire>(16);
    private readonly List<OpsLedgerWire> ledgerExportScratch = new List<OpsLedgerWire>(16);
    private readonly List<byte> activeLedgerSidesScratch = new List<byte>(8);
    private readonly OpsModule[] standingModulesBuf = new OpsModule[OpsDoctrine.ModuleCount];
    internal IReadOnlyList<OpsLaunchWire> Launches => launches;
    internal IReadOnlyList<OpsJamWire> ActiveJams => activeJams;
    private readonly List<WarOpsActionChoice> choiceScratch = new List<WarOpsActionChoice>(4);
    private readonly Dictionary<long, float> detectNextAllowed = new Dictionary<long, float>(64);
    private readonly List<long> detectPruneList = new List<long>(32);

    private readonly IOpsFamilyHandler[] handlers = new IOpsFamilyHandler[4];

    private JamZoneEntry[] jamCache = new JamZoneEntry[32];
    private int jamCacheCount;
    private int jamCacheWarRev = -1;
    private int jamCacheOpsRev = -1;
    private float jamCacheNextExpire = float.MaxValue;

    private readonly Dictionary<string, byte> sideByName = new Dictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> extraSideNames = new List<string>(8);

    private ConfigEntry<bool> enabledEntry, bypassEntry;
    private OpsNet net;
    private ManualLogSource logger;
    private MissionManager boundMissionManager;
    private bool objectiveListenerBound;
    private int nextSiteId = 1;
    private int opsRevision;
    private float nextTickAt;
    private float lastTickNow;
    private float nextDetectPruneAt;
    private bool dirtyFlag;

    private bool IsBypassActive => bypassEntry != null && bypassEntry.Value;

    internal int OpsRevision => opsRevision;
    internal int BlockedDetections { get; private set; }
    internal int AllowedDetections { get; private set; }
    internal int ActiveJamCount => activeJams.Count;
    internal float JamRangeFactor => activeJams.Count > 0 ? OpsDefinitions.JamRadarRangeFactor : 1f;
    internal int SitesSpawnedCount { get; private set; }
    internal int SitesDestroyedCount { get; private set; }
    internal bool IsEnabled => enabledEntry == null || enabledEntry.Value;
    internal ManualLogSource Logger => logger;
    internal IReadOnlyList<OpsSiteRecord> DomainSites => domainSites;

    private void Awake()
    {
        Active = this;
        BuildingDamageService.ExplosiveImpact += OnExplosiveImpact;
        BindState();
    }

    internal void Configure(ConfigEntry<bool> entry, OpsNet opsNet, ManualLogSource log, ConfigEntry<bool> bypass = null)
    {
        enabledEntry = entry;
        bypassEntry = bypass;
        net = opsNet;
        logger = log;
        BindState();
    }

    /// <summary>
    /// What the owner's authorizations let their base do. AI commanders, and every base while progression is off,
    /// run with every tier cleared and no mastery; the debug bypass opens everything; otherwise the owner's lane grades decide.
    /// </summary>
    internal OpsAuthority ResolveAuthority(ulong owner)
    {
        if (owner == PlayerIdentity.None) return OpsAuthority.Cleared;
        if (bypassEntry != null && bypassEntry.Value) return OpsAuthority.Maximum;
        if (!ProgressionState.Available) return OpsAuthority.Cleared;
        return OpsAuthority.Of(
            ProgressionState.GetAuthorizationGrade(owner, AuthLane.Space),
            ProgressionState.GetAuthorizationGrade(owner, AuthLane.Cyber),
            ProgressionState.GetAuthorizationGrade(owner, AuthLane.Sof));
    }

    internal void RegisterHandler(IOpsFamilyHandler handler)
    {
        if (handler == null) return;
        int idx = (int)handler.Family;
        if ((uint)idx >= (uint)handlers.Length) return;
        handlers[idx] = handler;
        handler.Initialize(this);
    }

    internal IOpsFamilyHandler GetHandler(WarOpsFamily family)
    {
        int idx = (int)family;
        return (uint)idx < (uint)handlers.Length ? handlers[idx] : null;
    }

    public void ResetForScene()
    {
        for (int i = 0; i < handlers.Length; i++)
            handlers[i]?.Reset();

        serverSites.Clear();
        domainSites.Clear();
        ownerSites.Clear();
        viewCache.Clear();
        activeJams.Clear();
        launches.Clear();
        satellites.Clear();
        serverLedgers.Clear();
        clientLedgers.Clear();
        ledgerExportScratch.Clear();
        activeLedgerSidesScratch.Clear();
        boundMissionManager = null;
        objectiveListenerBound = false;
        choiceScratch.Clear();
        for (int i = serverBases.Count - 1; i >= 0; i--)
        {
            ServerBase b = serverBases[i];
            for (int k = 0; k < b.Modules.Count; k++)
                Despawn(b.Modules[k]);
            DespawnAllDefenders(b);
        }
        for (int i = leavingTrucks.Count - 1; i >= 0; i--)
        {
            BaseTruck t = leavingTrucks[i];
            if (t.Unit != null) { OpsTruckDrivePatch.Unregister(t.Unit); DespawnServerUnit(t.Unit); }
        }
        OpsTruckDrivePatch.Clear();
        serverBases.Clear();
        baseCache.Clear();
        baseViews.Clear();
        baseViewsRevision = -1;
        leavingTrucks.Clear();
        pendingCookoffs.Clear();
        perkMasks.Clear();
        BaseBenefitState.Changed(false);
        nextBaseId = 1;
        truckSerial = 0;
        defenderSerial = 0;
        nextAiGrowAt = 0f;
        nextAiCounterAt = 0f;
        detectNextAllowed.Clear();
        detectPruneList.Clear();
        sideByName.Clear();
        extraSideNames.Clear();
        nextSiteId = 1;
        opsRevision++;
        nextTickAt = 0f;
        lastTickNow = 0f;
        nextDetectPruneAt = 0f;
        dirtyFlag = false;
        ClearDefCaches();
        jamCacheCount = 0;
        jamCacheWarRev = -1;
        jamCacheOpsRev = -1;
        jamCacheNextExpire = float.MaxValue;
        BlockedDetections = 0;
        AllowedDetections = 0;
        SitesSpawnedCount = 0;
        SitesDestroyedCount = 0;
        if (net != null) net.ResetForScene();
    }

    internal void TeardownReset()
    {
        BuildingDamageService.ExplosiveImpact -= OnExplosiveImpact;
        MissionManager.onObjectiveComplete.RemoveListener(this);
        boundMissionManager = null;
        objectiveListenerBound = false;
        // Unity may deliver OnDestroy after a replacement service has bound its callbacks.
        if (!ReferenceEquals(Active, this)) return;
        ResetForScene();
        CyberOpsHandler.ClearStaticRefs();
        SofOpsHandler.ClearStaticRefs();
        WarState.UnbindOps();
        SupportFrontState.BindOpsWithoutFob(null);
        SupportFrontState.AirAsat.Unbind();
        BaseBenefitState.ClearBindings();
        Active = null;
    }

    private void OnDestroy() => TeardownReset();

    private int lastRemoteRev = -1;
    internal void ClearRemoteState()
    {
        if (GameAccess.IsServer()) return;
        lastRemoteRev = -1;
        domainSites.Clear();
        ownerSites.Clear();
        choiceScratch.Clear();
        sideByName.Clear();
        extraSideNames.Clear();
        viewCache.Clear();
        activeJams.Clear();
        launches.Clear();
        satellites.Clear();
        clientLedgers.Clear();
        baseCache.Clear();
        baseViews.Clear();
        baseViewsRevision = -1;
        SupportFrontState.SyncOpsWithoutFob(false);
        SupportFrontState.ClearAimPreview();
        opsRevision++;
    }

    internal void ApplyRemoteSnapshot(
        int rev, WarOpsSiteView[] sites, OpsJamWire[] jams, OpsBaseWire[] bases, OpsLaunchWire[] ascents,
        OpsSatelliteWire[] sats = null, bool opsWithoutFob = false, OpsLedgerWire[] ledgers = null)
    {
        if (GameAccess.IsServer()) return;
        if (rev > 0 && lastRemoteRev > 0 && rev < lastRemoteRev) return;
        lastRemoteRev = rev;
        SupportFrontState.SyncOpsWithoutFob(opsWithoutFob);
        launches.Clear();
        if (ascents != null) launches.AddRange(ascents);
        satellites.Clear();
        if (sats != null) satellites.AddRange(sats);
        clientLedgers.Clear();
        if (ledgers != null) clientLedgers.AddRange(ledgers);
        // Visibility can change between snapshots without a revision or site count change.
        baseViewsRevision = -1;
        jamCacheOpsRev = -1;
        baseCache.Clear();
        if (bases != null) baseCache.AddRange(bases);
        viewCache.Clear();
        if (sites != null)
        {
            for (int i = 0; i < sites.Length; i++) viewCache.Add(sites[i]);
        }
        activeJams.Clear();
        if (jams != null)
        {
            for (int i = 0; i < jams.Length; i++) activeJams.Add(jams[i]);
        }
        opsRevision = rev;
    }

    internal void ApplyRemoteReply(bool accepted, string causalSentence)
    {
        if (GameAccess.IsServer() || string.IsNullOrEmpty(causalSentence)) return;
        WarState.RecordCausalFeedback(causalSentence, WarState.GameTime);
        if (accepted && !Application.isBatchMode) ChatterBus.Chime();
        if (HudBus.Bound)
            HudBus.Notice("support", accepted ? HudTone.Ready : HudTone.Caution, causalSentence, null);
    }

    internal byte SideOf(FactionHQ hq)
    {
        if (hq == null || hq.faction == null) return 0;
        string name = hq.faction.factionName;
        if (FactionHelper.EmptyOrNoFactionOrNeutral(name)) return 0;
        if (sideByName.TryGetValue(name, out byte cached)) return cached;
        RefreshSideMap();
        return sideByName.TryGetValue(name, out cached) ? cached : (byte)0;
    }

    private void RefreshSideMap()
    {
        sideByName.Clear();
        extraSideNames.Clear();
        sideByName[FactionHelper.NEUTRAL_FACTION] = 0;
        sideByName[FactionHelper.NO_FACTION] = 0;
        sideByName[FactionHelper.Boscali] = 1;
        sideByName[FactionHelper.Primeva] = 2;

        var hqs = FactionRegistry.GetAllHQs();
        if (hqs != null)
        {
            foreach (FactionHQ hq in hqs)
            {
                if (hq == null || hq.faction == null) continue;
                string name = hq.faction.factionName;
                if (FactionHelper.EmptyOrNoFactionOrNeutral(name) ||
                    string.Equals(name, FactionHelper.Boscali, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, FactionHelper.Primeva, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!extraSideNames.Contains(name)) extraSideNames.Add(name);
            }
        }
        extraSideNames.Sort(StringComparer.OrdinalIgnoreCase);
        byte next = 3;
        for (int i = 0; i < extraSideNames.Count && next < byte.MaxValue; i++)
            sideByName[extraSideNames[i]] = next++;
    }

    private void Update()
    {
        if (!MissionManager.IsRunning || !IsEnabled) return;
        bool isServer = GameAccess.IsServer();
        if (isServer) EnsureObjectiveListener();
        if (isServer && WarState.Available && SpaceOpsHandler.Active != null)
            SpaceOpsHandler.Active.TickRodImpactsFast(WarState.GameTime);
        float now = Time.unscaledTime;
        if (now < nextTickAt) return;
        float dt = lastTickNow > 0f ? Mathf.Clamp(now - lastTickNow, 0.1f, 5f) : ServerTickSeconds;
        lastTickNow = now;
        nextTickAt = now + ServerTickSeconds;

        if (!WarState.Available) return;
        if (!isServer)
        {
            if (GetHandler(WarOpsFamily.Cyber) is CyberOpsHandler cyber)
                cyber.UpdateLocalPlayerHud(now);
            return;
        }
        StepServer(dt, now);
    }

    private bool inStepServer;
    private void StepServer(float dt, float now)
    {
        if (inStepServer) return;
        inStepServer = true;
        try
        {
            StepServerCore(dt, now);
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("OpsService.StepServer", ex);
        }
        finally
        {
            inStepServer = false;
        }
    }

    private void StepServerCore(float dt, float now)
    {
        float gameTime = WarState.GameTime;
        bool dirty = dirtyFlag;
        dirtyFlag = false;
        SyncOrbitalSites(gameTime);
        if (RefreshAuthorities()) dirty = true;
        if (StepBases(now, gameTime)) dirty = true;
        if (TickOpLedgers(dt)) dirty = true;
        RefreshBenefits();

        for (int i = 0; i < serverSites.Count; i++)
        {
            ServerSite ss = serverSites[i];
            OpsSiteRecord rec = ss.Record;
            if (!rec.Alive) continue;

            if (ss.Base == null && ss.TracksUnit)
            {
                if (ss.Unit == null || ss.Unit.disabled)
                {
                    HandleSiteDestroyed(ss, now, gameTime, null);
                    dirty = true;
                    continue;
                }

                GlobalPosition pos = ss.Unit.GlobalPosition();
                if (float.IsFinite(pos.x) && float.IsFinite(pos.z))
                {
                    rec.X = pos.x;
                    rec.Z = pos.z;
                }
                rec.Health01 = ComputeHealth01(ss.Unit);
            }

            if (rec.HasActiveAction && gameTime >= rec.ActiveUntilGameTime)
            {
                rec.HasActiveAction = false;
                rec.ActiveActionLabel = string.Empty;
                dirty = true;
            }
        }

        for (int i = 0; i < handlers.Length; i++)
            handlers[i]?.Tick(dt, now);

        // AI commanders belong to the living war; read-only missions leave OPS to the players.
        if (MissionProfile.AllowsModule("living-war"))
        {
            if (GrowAiBases(now)) dirty = true;
            if (StepAiCounterFob(now, gameTime)) dirty = true;
        }
        if (RebuildActiveJams(gameTime)) dirty = true;

        if (dirty || dirtyFlag)
        {
            dirtyFlag = false;
            RebuildViewCache();
            opsRevision++;
            MarkLedgersSent();
            if (net != null) net.BroadcastSnapshots();
        }
    }

    internal OpsSiteRecord RegisterSite(
        byte side, WarOpsSiteKind kind, int zoneId, Unit unit, float x, float z, bool tracksUnit = true)
    {
        int id = nextSiteId++;
        var ss = new ServerSite { Unit = unit, TracksUnit = tracksUnit && unit != null };
        OpsSiteRecord rec = ss.Record;
        rec.Id = id;
        rec.Side = side;
        rec.Kind = kind;
        rec.Family = OpsDefinitions.FamilyOf(kind);
        rec.ZoneId = zoneId;
        rec.X = x;
        rec.Z = z;
        rec.Health01 = unit != null ? ComputeHealth01(unit) : 1f;
        rec.Alive = true;

        serverSites.Add(ss);
        domainSites.Add(rec);
        SitesSpawnedCount++;
        dirtyFlag = true;
        return rec;
    }

    internal bool HasSiteOfKind(byte side, WarOpsSiteKind kind)
    {
        if (SupportFrontState.OpsWithoutFob && side != 0 && kind == WarOpsSiteKind.LaunchPad)
            return true;
        for (int i = 0; i < serverSites.Count; i++)
        {
            OpsSiteRecord r = serverSites[i].Record;
            if (r.Side == side && r.Kind == kind && r.Alive) return true;
        }
        return false;
    }

    internal bool TryGetSite(int siteId, out OpsSiteRecord record, out Unit unit)
    {
        ServerSite ss = FindServerSite(siteId);
        if (ss != null)
        {
            record = ss.Record;
            unit = ss.Unit;
            return true;
        }
        record = null;
        unit = null;
        return false;
    }

    internal bool TryGetSiteUnit(int siteId, out Unit unit)
    {
        ServerSite ss = FindServerSite(siteId);
        unit = ss != null ? ss.Unit : null;
        return unit != null;
    }

    internal void NotifySiteDestroyed(int siteId, string customSentence = null)
    {
        ServerSite ss = FindServerSite(siteId);
        if (ss == null || !ss.Record.Alive) return;
        HandleSiteDestroyed(ss, Time.unscaledTime, WarState.GameTime, customSentence);
        dirtyFlag = true;
    }

    internal void MarkDirtyAndSync()
    {
        dirtyFlag = true;
        if (!GameAccess.IsServer()) return;
        if (inStepServer) return;
        dirtyFlag = false;
        RebuildActiveJams(WarState.GameTime);
        RebuildViewCache();
        opsRevision++;
        MarkLedgersSent();
        if (net != null) net.BroadcastSnapshots();
    }

    private ServerSite FindServerSite(int siteId)
    {
        for (int i = 0; i < serverSites.Count; i++)
        {
            if (serverSites[i].Record.Id == siteId) return serverSites[i];
        }
        return null;
    }

    private void HandleSiteDestroyed(ServerSite ss, float now, float gameTime, string customSentence)
    {
        OpsSiteRecord rec = ss.Record;
        bool hadAction = rec.HasActiveAction;
        rec.Alive = false;
        rec.Health01 = 0f;
        rec.HasActiveAction = false;
        rec.ActiveActionLabel = string.Empty;
        rec.ActiveUntilGameTime = 0f;
        SitesDestroyedCount++;

        int removed = WarState.RemoveEffectsBySource(SourceIdFor(rec));
        GetHandler(rec.Family)?.OnSiteDestroyed(rec.Id);

        string label = OpsDefinitions.SiteLabel(rec.Kind);
        string zoneName = ResolveZoneName(rec.ZoneId);
        string msg = !string.IsNullOrEmpty(customSentence)
            ? customSentence
            : (hadAction || removed > 0
                ? $"{label} destroyed near {zoneName}, active OPS lost"
                : $"{label} destroyed near {zoneName}");

        if (rec.Side == WarState.LocalSide || hadAction || removed > 0)
        {
            WarState.RecordCausalFeedback(msg, gameTime);
            if (!Application.isBatchMode) ChatterBus.Chime();
            if (HudBus.Bound) HudBus.Notice("support", HudTone.Warning, msg, null);
        }
        logger?.LogInfo("[Support.Ops] " + msg);
    }

    private bool RebuildActiveJams(float gameTime)
    {
        int prevCount = activeJams.Count;
        activeJams.Clear();
        for (int i = 0; i < domainSites.Count; i++)
        {
            OpsSiteRecord r = domainSites[i];
            if (!r.Alive || !r.HasActiveAction) continue;
            if (r.ActiveAction != WarOpsActionId.JamRadar && r.ActiveAction != WarOpsActionId.AdNetDown) continue;
            if (r.Stage == 1 && Sorties(r.Kind)) continue; // the truck is still driving to its firing point
            if (gameTime >= r.ActiveUntilGameTime) continue;
            activeJams.Add(new OpsJamWire
            {
                JammerSide = r.Side,
                ZoneId = r.ActiveTargetZoneId,
                X = r.ActiveTargetX,
                Z = r.ActiveTargetZ,
                RadiusM = MathF.Max(JamMinRadiusM, r.ActiveTargetRadiusM),
                UntilGameTime = r.ActiveUntilGameTime,
            });
        }
        return prevCount != activeJams.Count;
    }

    internal WarOpsSiteView[] ExportSitesForSide(byte peerSide)
    {
        FactionHQ peerHq = FindHqForSide(peerSide);
        var list = new List<WarOpsSiteView>(serverSites.Count);
        for (int i = 0; i < serverSites.Count; i++)
        {
            ServerSite ss = serverSites[i];
            OpsSiteRecord r = ss.Record;
            // An orbit is public. Omit the other side's sweep, sector and cooldown.
            if (r.Kind == WarOpsSiteKind.Satellite && r.Side != peerSide)
            {
                if (r.Alive)
                    list.Add(new WarOpsSiteView(r.Id, r.Side, r.Kind, r.Family, 0, r.X, r.Z, 1f, true, string.Empty));
                continue;
            }
            if (r.Side != peerSide && !(r.Alive && r.HasActiveAction) && !IsTrackedBy(peerHq, ss))
                continue;
            if (Listed(r)) list.Add(r.ToView());
        }
        return list.Count > 0 ? list.ToArray() : Array.Empty<WarOpsSiteView>();
    }

    /// <summary>Live sites, and a FOB's lost ones (their module waits to be rebuilt); a dead satellite drops out.</summary>
    private static bool Listed(OpsSiteRecord r) => r.Alive || r.BaseId != 0;

    /// <summary>Satellites hold station or interpolate smoothly along a Delta-V burn.</summary>
    private void SyncOrbitalSites(float gameTime)
    {
        for (int i = 0; i < domainSites.Count; i++)
        {
            OpsSiteRecord r = domainSites[i];
            if (r.Kind == WarOpsSiteKind.Satellite && r.Alive &&
                TryGetSatelliteSnapshot(r.Side, gameTime, out SupportSatSnapshot snap))
            {
                r.X = snap.X;
                r.Z = snap.Z;
            }
        }
    }

    internal OpsSatelliteWire[] ExportSatellitesForSide(byte peerSide) =>
        SpaceOpsHandler.Active != null ? SpaceOpsHandler.Active.ExportSatellites(peerSide) : Array.Empty<OpsSatelliteWire>();

    internal bool TryGetSatelliteSnapshot(byte side, float gameTime, out SupportSatSnapshot snap)
    {
        if (side == 0) { snap = default; return false; }
        if (GameAccess.IsServer() && SpaceOpsHandler.Active != null)
            return SpaceOpsHandler.Active.TryGetSnapshot(side, gameTime, out snap);

        for (int i = 0; i < satellites.Count; i++)
        {
            OpsSatelliteWire w = satellites[i];
            if (w.Side != side) continue;
            bool alive = false;
            for (int k = 0; k < viewCache.Count; k++)
                if (viewCache[k].Side == side && viewCache[k].Kind == WarOpsSiteKind.Satellite && viewCache[k].Alive) { alive = true; break; }
            if (!alive) { snap = default; return false; }

            var st = new OpsSatOrbitState
            {
                StationX = w.StationX, StationZ = w.StationZ,
                BurnFromX = w.BurnFromX, BurnFromZ = w.BurnFromZ,
                BurnStart = w.BurnStart, BurnEnd = w.BurnEnd,
                BurnCooldownUntil = w.BurnCooldownUntil, DazzledUntil = w.DazzledUntil,
            };
            OpsOrbit.Evaluate(in st, gameTime, out float x, out float z, out bool burning, out float progress);
            bool dazzled = st.IsDazzled(gameTime);
            snap = new SupportSatSnapshot(
                alive: true, burning: burning, dazzled: dazzled, tier: w.Tier,
                x: x, z: z,
                burnFromX: w.BurnFromX, burnFromZ: w.BurnFromZ, stationX: w.StationX, stationZ: w.StationZ,
                burnProgress01: progress,
                burnRemainingS: burning ? MathF.Max(0f, w.BurnEnd - gameTime) : 0f,
                burnCooldownRemainingS: MathF.Max(0f, w.BurnCooldownUntil - gameTime),
                footprintM: OpsOrbit.FootprintM,
                passiveFootprintM: dazzled ? OpsOrbit.DazzledFootprintM : OpsOrbit.FootprintM);
            return true;
        }
        snap = default;
        return false;
    }

    /// <summary>Puts a unit on every other faction's tracking list (an asset that just gave itself away).</summary>
    internal static void RevealToEnemies(FactionHQ ownerHq, Unit unit)
    {
        if (unit == null || unit.disabled) return;
        var hqs = FactionRegistry.GetAllHQs();
        if (hqs == null) return;
        foreach (FactionHQ hq in hqs)
            if (hq != null && hq != ownerHq) hq.RpcUpdateTrackingInfo(unit.persistentID);
    }

    internal OpsJamWire[] ExportActiveJams() =>
        activeJams.Count > 0 ? activeJams.ToArray() : Array.Empty<OpsJamWire>();

    // The staging point belongs to the launching faction's picture only.
    internal OpsLaunchWire[] ExportLaunches(byte side)
    {
        for (int i = 0; i < launches.Count; i++)
            if (launches[i].Side == side) return new[] { launches[i] };
        return Array.Empty<OpsLaunchWire>();
    }

    internal void SetLaunch(byte side, float x = 0f, float z = 0f, float duration = 0f)
    {
        if (!GameAccess.IsServer()) return;
        for (int i = launches.Count - 1; i >= 0; i--)
            if (launches[i].Side == side) launches.RemoveAt(i);
        if (duration > 0f)
            launches.Add(new OpsLaunchWire { Side = side, X = x, Z = z, Start = WarState.GameTime, End = WarState.GameTime + duration });
        dirtyFlag = true;
    }

    private IReadOnlyList<WarOpsActionChoice> GetOpsActionsAt(
        byte side, int zoneId, int linkId, int unitId, float x, float z)
    {
        choiceScratch.Clear();
        if (!IsEnabled || !WarState.Available || side == 0) return choiceScratch;

        ResolveTarget(zoneId, x, z, out int rZoneId, out float tx, out float tz, out string targetName, out bool hostileOrContested);
        ulong localOwner = LocalOwner();
        float balance = IsBypassActive ? 1_000_000f : ReadOpsPointsView(side, localOwner).Balance;

        int baseId;
        OpsAuthority authority;
        if (GameAccess.IsServer())
        {
            ServerBase b = FindBase(side, localOwner);
            baseId = b != null ? b.Id : 0;
            authority = b != null ? b.Authority : ResolveAuthority(localOwner);
        }
        else
        {
            SyncDomainSitesFromViewCache();
            baseId = LocalBaseId(side);
            bool hasOwn = TryGetBase(side, localOwner, out OpsBaseWire own);
            authority = hasOwn ? own.Authority : ResolveAuthority(localOwner);
        }
        SyncOrbitalSites(WarState.GameTime);

        OpsPlanner.ComputeActionsAt(
            SitesOf(side, baseId), side, rZoneId, tx, tz, balance, WarState.GameTime,
            targetName, hostileOrContested, choiceScratch, m5Only: false, costFactor: WarState.GetOpsCostFactor(side),
            familyCostFactor: null, authority: authority);
        return choiceScratch;
    }

    private WarOpsResult CallOpsAction(
        byte side, WarOpsActionId actionId, int zoneId, int linkId, int unitId, float x, float z) =>
        RequestAction(side, actionId, zoneId, linkId, unitId, x, z, 0);

    internal WarOpsResult RequestAction(
        byte side, WarOpsActionId actionId, int zoneId, int linkId, int unitId, float x, float z, byte mode)
    {
        if (!IsEnabled || !WarState.Available)
            return new WarOpsResult(false, "OPS offline");

        byte resolvedSide = side != 0 ? side : WarState.LocalSide;
        if (resolvedSide == 0)
            return new WarOpsResult(false, "Join a faction to call OPS");
        if (!float.IsFinite(x) || !float.IsFinite(z))
            return new WarOpsResult(false, "Invalid map position");

        if (!GameAccess.IsServer())
        {
            bool sent = net != null && net.SendCallRequest(resolvedSide, actionId, zoneId, linkId, unitId, x, z, mode);
            return new WarOpsResult(sent, sent ? "OPS request sent, awaiting host" : "Not connected to host");
        }

        return ExecuteActionServer(resolvedSide, LocalOwner(), actionId, zoneId, linkId, unitId, x, z, isAi: false, mode);
    }

    internal WarOpsResult ExecuteActionFromNet(
        byte side, ulong owner, WarOpsActionId actionId, int zoneId, int linkId, int unitId, float x, float z, byte mode = 0) =>
        ExecuteActionServer(side, owner, actionId, zoneId, linkId, unitId, x, z, isAi: false, mode);

    /// <summary>Runs an OPS action through <paramref name="owner"/>'s FOB (0 = the side's AI command) and the side's satellite.</summary>
    private WarOpsResult ExecuteActionServer(
        byte side, ulong owner, WarOpsActionId actionId, int zoneId, int linkId, int unitId, float x, float z, bool isAi, byte mode = 0)
    {
        if (!GameAccess.IsServer() || !IsEnabled || !WarState.Available)
            return new WarOpsResult(false, "OPS server not ready");
        if (side == 0 || !float.IsFinite(x) || !float.IsFinite(z))
            return new WarOpsResult(false, "Invalid OPS parameters");
        if (!OpsOrders.Valid(actionId, mode) || !OpsDefinitions.TryGetAction(actionId, out OpsActionDef rawDef) || !rawDef.Enabled)
            return new WarOpsResult(false, "OPS action unavailable");
        rawDef = OpsOrders.Configure(rawDef, mode);
        float baseCost = rawDef.Cost;
        OpsActionDef def = rawDef;

        ResolveTarget(zoneId, x, z, out int rZoneId, out float tx, out float tz, out string targetName, out _);
        if (rZoneId == 0)
            return new WarOpsResult(false, "No valid target zone");

        float gameTime = WarState.GameTime;
        SyncOrbitalSites(gameTime);
        bool noFob = SupportFrontState.OpsWithoutFob && !isAi;
        ServerBase fob = FindBase(side, owner);
        if (!noFob && fob == null && def.RequiredSite != WarOpsSiteKind.Satellite)
            return new WarOpsResult(false, isAi ? "No AI FOB" : "Found a FOB first. OPS run from your base");

        // The owner's authorizations clear the tier and give their mastery; the rest of the call runs the mission as they see it.
        OpsAuthority authority = fob != null ? fob.Authority : ResolveAuthority(owner);
        if (!noFob && !authority.Clears(def.Family, def.MinTier))
            return new WarOpsResult(false, $"{def.Label} unavailable. {authority.LockReason(def.Family, def.MinTier)}");
        if (actionId == WarOpsActionId.TungstenRod)
        {
            if (isAi)
                return new WarOpsResult(false, "Manual release only");
            if (IsInFriendlySafeZone(side, tx, tz))
                return new WarOpsResult(false, "Blocked · too close to friendly airbase or FOB");
            if (!noFob && mode == 1 && authority.Space < 4)
                return new WarOpsResult(false, "Starfall requires Space 4");
            bool hasSat = (unitId > 0 && TryGetSite(unitId, out OpsSiteRecord sat, out _) &&
                sat.Kind == WarOpsSiteKind.Satellite && sat.Side == side && sat.Alive) ||
                TryFindAliveSite(side, WarOpsSiteKind.Satellite, out sat);
            if (!hasSat && noFob)
            {
                float sx = 0f, sz = 0f;
                if (SpaceOpsHandler.Active != null) SpaceOpsHandler.Active.EnsureStationForSide(side, out sx, out sz);
                sat = RegisterSite(side, WarOpsSiteKind.Satellite, 0, null, sx, sz, tracksUnit: false);
                sat.Tier = OpsDefinitions.MaxTier;
                hasSat = true;
            }
            if (!hasSat)
                return new WarOpsResult(false, "Link the satellite before release");
        }
        def = authority.Apply(def);

        OpsSiteRecord site;
        string reason;
        if (!noFob)
        {
            List<OpsSiteRecord> own = SitesOf(side, fob != null ? fob.Id : 0);
            if (!OpsPlanner.TrySelectSite(own, side, def, tx, tz, gameTime, out site, out reason))
                return new WarOpsResult(false, $"{def.Label} unavailable. {reason}");
        }
        else
        {
            if (!TrySelectOrCreateCheatSite(side, owner, fob, def, rZoneId, gameTime, out site, out reason))
                return new WarOpsResult(false, $"{def.Label} unavailable. {reason}");
        }

        float effectiveCost = OpsEconomy.EffectiveOpCost(baseCost, authority.CostFactor(def.Family), WarState.GetOpsCostFactor(side));
        if (!CanAffordOp(side, owner, effectiveCost, out string opFail))
            return new WarOpsResult(false, opFail);

        float targetRadiusM = WarState.TryGetZone(rZoneId, out WarZoneView zv) && zv.RadiusM > 0f
            ? MathF.Max(zv.RadiusM, JamMinRadiusM) : JamMinRadiusM;
        targetRadiusM = OpsOrders.Radius(def, targetRadiusM);

        ServerSite ss = FindServerSite(site.Id);
        if (ss != null && ss.Base != null && Sorties(site.Kind) && (!noFob || CanStartSortie(ss, def)))
        {
            WarOpsResult rolled = StartSortie(ss, def, owner, effectiveCost, rZoneId, linkId, unitId, tx, tz, targetRadiusM, targetName, isAi);
            if (rolled.Accepted)
            {
                dirtyFlag = false;
                RebuildViewCache();
                opsRevision++;
                MarkLedgersSent();
                if (net != null) net.BroadcastSnapshots();
                BroadcastFeedback(side, rZoneId, OpsDefinitions.SiteLabel(site.Kind), rolled.CausalSentence, isAi, HudTone.Info);
            }
            return rolled;
        }
        Unit siteUnit = ss != null ? ss.Unit : null;
        if (noFob && (siteUnit == null || siteUnit.disabled) && def.RequiredSite != WarOpsSiteKind.Satellite)
        {
            ResolveCheatOrigin(side, owner, out float ox, out float oz, out Unit fallbackUnit);
            siteUnit = fallbackUnit;
            if (ss != null && ss.Base == null)
            {
                ss.Unit = fallbackUnit;
                site.X = ox;
                site.Z = oz;
            }
        }
        FactionHQ ownerHq = FindHqForSide(side);
        string sourceId = SourceIdFor(site);
        float now = Time.unscaledTime;

        var ctx = new OpsActionContext(
            this, side, ownerHq, def, site, siteUnit,
            rZoneId, linkId, unitId, tx, tz, targetRadiusM, targetName,
            gameTime, now, isAi, sourceId);

        IOpsFamilyHandler handler = GetHandler(def.Family);
        string sentence;
        site.Stage = 0; // handlers with a staged mission (SOF flight, satellite pass) set it in TryExecute
        if (handler != null)
        {
            if (!handler.TryExecute(ctx, out sentence))
            {
                string failMsg = string.IsNullOrEmpty(sentence) ? $"{def.Label} failed on {targetName}" : sentence;
                return new WarOpsResult(false, failMsg);
            }
        }
        else
        {
            ApplyDefaultZoneEffect(ctx);
            sentence = $"{def.Label} active on {targetName} ({(int)MathF.Round(def.DurationS)}s)";
        }

        if (!TrySpendOp(side, owner, effectiveCost, out _, out string spendFail))
        {
            WarState.RemoveEffectsBySource(sourceId);
            return new WarOpsResult(false, spendFail);
        }

        // A handler may pre-set a longer busy window (SOF flight time) inside TryExecute.
        float until = MathF.Max(gameTime + def.DurationS, site.ActiveUntilGameTime);
        site.HasActiveAction = true;
        site.ActiveAction = def.ActionId;
        site.Mode = def.Mode;
        site.ActiveFrom = gameTime;
        site.FreezeReadiness = actionId == WarOpsActionId.TungstenRod && authority.Space >= 5;
        site.ActiveActionLabel = def.Label;
        site.ActiveUntilGameTime = until;
        site.CooldownUntilGameTime = gameTime + def.CooldownS * (fob != null ? OpsDoctrine.CooldownFactor(DoctrineState(fob)) : 1f);
        site.ActiveTargetZoneId = rZoneId;
        site.ActiveTargetX = tx;
        site.ActiveTargetZ = tz;
        site.ActiveTargetRadiusM = targetRadiusM;

        dirtyFlag = false;
        RebuildActiveJams(gameTime);
        RebuildViewCache();
        opsRevision++;
        MarkLedgersSent();
        if (net != null) net.BroadcastSnapshots();

        BroadcastFeedback(side, rZoneId, OpsDefinitions.SiteLabel(site.Kind), sentence, isAi, HudTone.Ready);
        logger?.LogInfo($"[Support.Ops] Side {side} {def.Label} on {targetName} (site #{site.Id})");
        return new WarOpsResult(true, sentence);
    }

    internal static void ApplyDefaultZoneEffect(in OpsActionContext ctx)
    {
        WarState.AddOrUpdateEffect(new WarEffectSpec
        {
            SourceId = ctx.SourceId,
            TargetKind = WarEffectTargetKind.Zone,
            TargetId = ctx.ZoneId,
            Stat = ctx.Def.EffectStat,
            Op = ctx.Def.EffectOp,
            Factor = ctx.Def.EffectFactor,
            UntilGameTime = ctx.GameTime + ctx.Def.DurationS,
            Label = ctx.Def.EffectTag,
        });
    }

    internal void BroadcastFeedback(
        byte emitterSide, int targetZoneId, string contractSourceLabel, string sentence, bool isAi, HudTone tone = HudTone.Ready)
    {
        byte localSide = WarState.LocalSide;
        if (localSide != 0 && emitterSide != localSide)
        {
            WarState.EmitOpsContract(emitterSide, targetZoneId, contractSourceLabel);
            return;
        }
        if (!string.IsNullOrEmpty(sentence) && (!isAi || localSide == 0 || emitterSide == localSide))
        {
            WarState.RecordCausalFeedback(sentence, WarState.GameTime);
            if (!Application.isBatchMode) ChatterBus.Chime();
            if (HudBus.Bound) HudBus.Notice("support", tone, sentence, null);
        }
    }

    private void OnAiOpsPlanner(byte side, int frontId, int targetZoneId)
    {
        if (!GameAccess.IsServer() || !IsEnabled || !WarState.Available || side == 0) return;
        ServerBase fob = FindBase(side, PlayerIdentity.None);
        if (fob == null) return;
        float balance = IsBypassActive ? 1_000_000f : GetOpBalance(side, PlayerIdentity.None);
        WarSnapshotView snap = WarState.Snapshot;
        SyncOrbitalSites(WarState.GameTime);
        if (!OpsPlanner.TryPlanForOffensive(
            SitesOf(side, fob.Id), snap, side, frontId, targetZoneId, balance, WarState.GameTime,
            out WarOpsActionId actionId, out int resolvedZoneId, out float tx, out float tz,
            costFactor: WarState.GetOpsCostFactor(side), familyCostFactor: null))
            return;

        ExecuteActionServer(side, PlayerIdentity.None, actionId, resolvedZoneId, 0, 0, tx, tz, isAi: true);
    }

    // ---------------------------------------------------------------- OP ledgers & mission grants

    internal void TopUpOpForTest(byte side, ulong owner, float minBalance)
    {
        if (!GameAccess.IsServer() || side == 0 || !float.IsFinite(minBalance) || minBalance <= 0f) return;
        ServerOpLedger ledger = GetOrCreateLedger(side, owner);
        ledger.MinCapOverride = MathF.Max(ledger.MinCapOverride, minBalance);
        if (ledger.Cap < minBalance) ledger.Cap = minBalance;
        if (ledger.Balance < minBalance) ledger.Balance = minBalance;
        MarkDirtyAndSync();
    }

    internal OpsLedgerWire[] ExportLedgersForSide(byte peerSide)
    {
        if (peerSide == 0 || serverLedgers.Count == 0) return Array.Empty<OpsLedgerWire>();
        ledgerExportScratch.Clear();
        foreach (KeyValuePair<LedgerKey, ServerOpLedger> kv in serverLedgers)
        {
            ServerOpLedger l = kv.Value;
            if (l.Side != peerSide) continue;
            ledgerExportScratch.Add(new OpsLedgerWire(l.Owner, l.Balance, l.Cap, l.RankPerMin, l.FobPerMin, l.Rank));
        }
        return ledgerExportScratch.Count > 0 ? ledgerExportScratch.ToArray() : Array.Empty<OpsLedgerWire>();
    }

    internal WarOpsOpView ReadOpsPointsView(byte side, ulong playerId)
    {
        if (side == 0)
        {
            float r0 = OpsEconomy.RankOpPerMin(0);
            return new WarOpsOpView(0f, OpsEconomy.OpCap(0), r0, 0f, r0, 0, false);
        }

        if (GameAccess.IsServer())
        {
            if (serverLedgers.TryGetValue(new LedgerKey(side, playerId), out ServerOpLedger l))
            {
                return new WarOpsOpView(
                    l.Balance,
                    l.Cap,
                    l.RankPerMin,
                    l.FobPerMin,
                    l.RankPerMin + l.FobPerMin,
                    l.Rank,
                    l.HasBase);
            }
            ServerBase b = FindBase(side, playerId);
            ComputeFobOpMetrics(b, out byte coreLevel, out float fobPerMin);
            int rank = ResolveRankForLedger(side, playerId);
            float cap = OpsEconomy.OpCap(coreLevel);
            float rankPerMin = OpsEconomy.RankOpPerMin(rank);
            return new WarOpsOpView(
                Math.Clamp(OpsEconomy.StartingOp, 0f, cap),
                cap,
                rankPerMin,
                fobPerMin,
                OpsEconomy.TotalOpPerMin(rank, fobPerMin),
                rank,
                b != null);
        }

        byte localSide = WarState.LocalSide;
        if (localSide == 0 || side == localSide)
        {
            for (int i = 0; i < clientLedgers.Count; i++)
            {
                OpsLedgerWire w = clientLedgers[i];
                if (w.Owner != playerId) continue;
                bool hasBase = TryGetBase(side, playerId, out _);
                return new WarOpsOpView(w.Balance, w.Cap, w.RankPerMin, w.FobPerMin, w.TotalPerMin, w.Rank, hasBase);
            }
        }

        float fallbackRate = OpsEconomy.RankOpPerMin(0);
        return new WarOpsOpView(0f, OpsEconomy.OpCap(0), fallbackRate, 0f, fallbackRate, 0, false);
    }

    internal float GetOpBalance(byte side, ulong owner)
    {
        if (side == 0) return 0f;
        if (GameAccess.IsServer())
            return GetOrCreateLedger(side, owner).Balance;
        return ReadOpsPointsView(side, owner).Balance;
    }

    internal bool CanAffordOp(byte side, ulong owner, float effectiveOpCost, out string failReason)
    {
        failReason = string.Empty;
        if (!float.IsFinite(effectiveOpCost) || effectiveOpCost <= 0f) return true;
        if (IsBypassActive) return true;
        float have = GetOpBalance(side, owner);
        if (have < effectiveOpCost)
        {
            failReason = MfdStrings.Operations.NeedOp(OpsEconomy.FormatOp(effectiveOpCost), OpsEconomy.FormatOp(have));
            return false;
        }
        return true;
    }

    internal bool TrySpendOp(byte side, ulong owner, float effectiveOpCost, out float actualSpent, out string failReason)
    {
        actualSpent = 0f;
        failReason = string.Empty;
        if (!float.IsFinite(effectiveOpCost) || effectiveOpCost <= 0f) return true;
        if (IsBypassActive) return true;
        if (!GameAccess.IsServer() || side == 0)
        {
            failReason = "OPS server not ready";
            return false;
        }
        ServerOpLedger ledger = GetOrCreateLedger(side, owner);
        if (ledger.Balance < effectiveOpCost)
        {
            failReason = MfdStrings.Operations.NeedOp(OpsEconomy.FormatOp(effectiveOpCost), OpsEconomy.FormatOp(ledger.Balance));
            return false;
        }
        ledger.Balance = MathF.Max(0f, ledger.Balance - effectiveOpCost);
        actualSpent = effectiveOpCost;
        dirtyFlag = true;
        return true;
    }

    internal float RefundOp(byte side, ulong owner, float amount)
    {
        if (!GameAccess.IsServer() || side == 0 || !float.IsFinite(amount) || amount <= 0f) return 0f;
        ServerOpLedger ledger = GetOrCreateLedger(side, owner);
        ledger.Balance = OpsEconomy.GrantOp(ledger.Balance, ledger.Cap, amount, out float refunded);
        if (refunded > 0f) dirtyFlag = true;
        return refunded;
    }

    private void RefreshLedgerMetrics(byte side, ulong owner)
    {
        if (!GameAccess.IsServer() || side == 0) return;
        ServerOpLedger ledger = GetOrCreateLedger(side, owner);
        ServerBase b = FindBase(side, owner);
        ComputeFobOpMetrics(b, out byte coreLevel, out float fobPerMin);
        int rank = ResolveRankForLedger(side, owner);
        byte clampedRank = (byte)Math.Clamp(rank, 0, OpsEconomy.MaxRank);
        ledger.Rank = clampedRank;
        ledger.Cap = MathF.Max(OpsEconomy.OpCap(coreLevel), ledger.MinCapOverride);
        ledger.RankPerMin = OpsEconomy.RankOpPerMin(clampedRank);
        ledger.FobPerMin = fobPerMin;
        ledger.HasBase = b != null;
    }

    private ServerOpLedger GetOrCreateLedger(byte side, ulong owner)
    {
        var key = new LedgerKey(side, owner);
        if (serverLedgers.TryGetValue(key, out ServerOpLedger ledger)) return ledger;
        ServerBase b = FindBase(side, owner);
        ComputeFobOpMetrics(b, out byte coreLevel, out float fobPerMin);
        int rank = ResolveRankForLedger(side, owner);
        float cap = OpsEconomy.OpCap(coreLevel);
        float rankPerMin = OpsEconomy.RankOpPerMin(rank);
        ledger = new ServerOpLedger
        {
            Side = side,
            Owner = owner,
            Balance = Math.Clamp(OpsEconomy.StartingOp, 0f, cap),
            Cap = cap,
            RankPerMin = rankPerMin,
            FobPerMin = fobPerMin,
            Rank = (byte)Math.Clamp(rank, 0, OpsEconomy.MaxRank),
            HasBase = b != null,
        };
        serverLedgers[key] = ledger;
        return ledger;
    }

    private bool TickOpLedgers(float dt)
    {
        activeLedgerSidesScratch.Clear();
        int maxHumanRank = 0;

        var hqs = FactionRegistry.GetAllHQs();
        if (hqs != null)
        {
            foreach (FactionHQ hq in hqs)
            {
                if (hq == null) continue;
                byte side = SideOf(hq);
                if (side == 0) continue;
                if (!activeLedgerSidesScratch.Contains(side))
                    activeLedgerSidesScratch.Add(side);
                if (hq.factionPlayers == null) continue;
                for (int i = 0; i < hq.factionPlayers.Count; i++)
                {
                    Player p = hq.factionPlayers[i].Player;
                    if (p == null) continue;
                    int rank = Math.Clamp(p.PlayerRank, 0, OpsEconomy.MaxRank);
                    if (rank > maxHumanRank) maxHumanRank = rank;
                }
            }
        }

        for (int i = 0; i < serverBases.Count; i++)
        {
            byte side = serverBases[i].Side;
            if (side != 0 && !activeLedgerSidesScratch.Contains(side))
                activeLedgerSidesScratch.Add(side);
        }

        bool dirty = false;

        if (hqs != null)
        {
            foreach (FactionHQ hq in hqs)
            {
                if (hq == null) continue;
                byte side = SideOf(hq);
                if (side == 0 || hq.factionPlayers == null) continue;
                for (int i = 0; i < hq.factionPlayers.Count; i++)
                {
                    Player p = hq.factionPlayers[i].Player;
                    if (p == null) continue;
                    ulong owner = PlayerIdentity.Of(p);
                    if (owner == PlayerIdentity.None) continue;
                    int rank = Math.Clamp(p.PlayerRank, 0, OpsEconomy.MaxRank);
                    if (AdvanceLedger(side, owner, rank, dt))
                        dirty = true;
                }
            }
        }

        int aiRank = OpsEconomy.AiRankForMatch(maxHumanRank);
        for (int i = 0; i < activeLedgerSidesScratch.Count; i++)
        {
            if (AdvanceLedger(activeLedgerSidesScratch[i], PlayerIdentity.None, aiRank, dt))
                dirty = true;
        }

        return dirty;
    }

    private bool AdvanceLedger(byte side, ulong owner, int rank, float dt)
    {
        ServerOpLedger ledger = GetOrCreateLedger(side, owner);
        ServerBase b = FindBase(side, owner);
        ComputeFobOpMetrics(b, out byte coreLevel, out float fobPerMin);

        byte clampedRank = (byte)Math.Clamp(rank, 0, OpsEconomy.MaxRank);
        float cap = MathF.Max(OpsEconomy.OpCap(coreLevel), ledger.MinCapOverride);
        float rankPerMin = OpsEconomy.RankOpPerMin(clampedRank);
        float totalPerMin = OpsEconomy.TotalOpPerMin(clampedRank, fobPerMin);

        ledger.Rank = clampedRank;
        ledger.Cap = cap;
        ledger.RankPerMin = rankPerMin;
        ledger.FobPerMin = fobPerMin;
        ledger.HasBase = b != null;
        ledger.Balance = OpsEconomy.AdvanceOp(ledger.Balance, cap, totalPerMin, dt);

        return IsLedgerSnapshotDirty(ledger);
    }

    private static bool IsLedgerSnapshotDirty(ServerOpLedger l)
    {
        if (!float.IsFinite(l.LastSentBalance)) return true;
        if (MathF.Abs(l.Balance - l.LastSentBalance) >= 0.5f) return true;
        if (MathF.Abs(l.Cap - l.LastSentCap) >= 0.01f) return true;
        if (MathF.Abs(l.RankPerMin - l.LastSentRankPerMin) >= 0.01f) return true;
        if (MathF.Abs(l.FobPerMin - l.LastSentFobPerMin) >= 0.01f) return true;
        if (l.Rank != l.LastSentRank) return true;
        return false;
    }

    private void MarkLedgersSent()
    {
        foreach (KeyValuePair<LedgerKey, ServerOpLedger> kv in serverLedgers)
        {
            ServerOpLedger l = kv.Value;
            l.LastSentBalance = l.Balance;
            l.LastSentCap = l.Cap;
            l.LastSentRankPerMin = l.RankPerMin;
            l.LastSentFobPerMin = l.FobPerMin;
            l.LastSentRank = l.Rank;
        }
    }

    private void ComputeFobOpMetrics(ServerBase b, out byte coreLevel, out float fobPerMin)
    {
        coreLevel = 0;
        fobPerMin = 0f;
        if (b == null || b.Moving) return;

        for (int l = 1; l <= OpsDoctrine.MaxLevel; l++)
        {
            BaseModule cm = FindModule(b, OpsDoctrine.Core(l));
            if (cm == null || cm.State != ModuleStanding) break;
            coreLevel = (byte)l;
        }

        int count = 0;
        for (int i = 0; i < b.Modules.Count && count < standingModulesBuf.Length; i++)
        {
            BaseModule m = b.Modules[i];
            bool homeward = m.State == ModuleEnRoute && m.ReturnAt > 0f;
            if (m.State == ModuleStanding || m.State == ModuleOut || homeward)
                standingModulesBuf[count++] = m.Module;
        }
        fobPerMin = OpsEconomy.FobOpPerMin(new ReadOnlySpan<OpsModule>(standingModulesBuf, 0, count));
    }

    private int ResolveRankForLedger(byte side, ulong owner)
    {
        if (owner != PlayerIdentity.None)
        {
            Player p = FindPlayer(side, owner);
            return p != null ? Math.Clamp(p.PlayerRank, 0, OpsEconomy.MaxRank) : 0;
        }
        int maxHumanRank = 0;
        var hqs = FactionRegistry.GetAllHQs();
        if (hqs != null)
        {
            foreach (FactionHQ hq in hqs)
            {
                if (hq == null || hq.factionPlayers == null) continue;
                for (int i = 0; i < hq.factionPlayers.Count; i++)
                {
                    Player p = hq.factionPlayers[i].Player;
                    if (p == null) continue;
                    int r = Math.Clamp(p.PlayerRank, 0, OpsEconomy.MaxRank);
                    if (r > maxHumanRank) maxHumanRank = r;
                }
            }
        }
        return OpsEconomy.AiRankForMatch(maxHumanRank);
    }

    private Player FindPlayer(byte side, ulong owner)
    {
        if (owner == PlayerIdentity.None) return null;
        var hqs = FactionRegistry.GetAllHQs();
        if (hqs != null)
        {
            foreach (FactionHQ hq in hqs)
            {
                if (hq == null) continue;
                if (side != 0 && SideOf(hq) != side) continue;
                if (hq.factionPlayers == null) continue;
                for (int i = 0; i < hq.factionPlayers.Count; i++)
                {
                    Player p = hq.factionPlayers[i].Player;
                    if (p != null && PlayerIdentity.Of(p) == owner) return p;
                }
            }
        }
        if (GameManager.GetLocalPlayer<Player>(out Player local) && local != null && PlayerIdentity.Of(local) == owner)
        {
            if (side == 0 || (local.HQ != null && SideOf(local.HQ) == side))
                return local;
        }
        return null;
    }

    private float GrantOpToLedger(byte side, ulong owner, float amount)
    {
        if (side == 0 || !float.IsFinite(amount) || amount <= 0f) return 0f;
        ServerOpLedger ledger = GetOrCreateLedger(side, owner);
        ledger.Balance = OpsEconomy.GrantOp(ledger.Balance, ledger.Cap, amount, out float granted);
        return granted;
    }

    private void GrantOpToHqPlayers(FactionHQ hq, float amount, ulong localOwner, ref float localGranted, ref bool anyGranted)
    {
        if (hq == null || hq.factionPlayers == null) return;
        byte side = SideOf(hq);
        if (side == 0) return;
        for (int i = 0; i < hq.factionPlayers.Count; i++)
        {
            Player p = hq.factionPlayers[i].Player;
            if (p == null) continue;
            ulong owner = PlayerIdentity.Of(p);
            if (owner == PlayerIdentity.None) continue;
            float granted = GrantOpToLedger(side, owner, amount);
            if (granted > 0f) anyGranted = true;
            if (owner == localOwner && granted > 0f) localGranted += granted;
        }
    }

    private void EnsureObjectiveListener()
    {
        MissionManager mm = NetworkSceneSingleton<MissionManager>.i;
        if (objectiveListenerBound && ReferenceEquals(boundMissionManager, mm)) return;
        MissionManager.onObjectiveComplete.RemoveListener(this);
        MissionManager.onObjectiveComplete.AddListener(this, OnMissionObjectiveComplete);
        boundMissionManager = mm;
        objectiveListenerBound = true;
    }

    private void OnMissionObjectiveComplete(Objective obj)
    {
        if (!GameAccess.IsServer() || !IsEnabled || obj == null || obj.SavedObjective == null) return;
        if (obj.SavedObjective.Hidden) return;
        if (string.Equals(obj.SavedObjective.UniqueName, MissionObjectivesFactory.MissionStartName, StringComparison.Ordinal))
            return;

        float reward = OpsEconomy.ObjectiveOpReward((int)obj.SavedObjective.ObjectiveTypeEnum);
        if (reward <= 0f) return;

        ulong localOwner = LocalOwner();
        float localGranted = 0f;
        bool anyGranted = false;

        FactionHQ targetHq = obj.FactionHQ;
        if (targetHq != null)
        {
            GrantOpToHqPlayers(targetHq, reward, localOwner, ref localGranted, ref anyGranted);
        }
        else
        {
            var hqs = FactionRegistry.GetAllHQs();
            if (hqs != null)
            {
                foreach (FactionHQ hq in hqs)
                {
                    if (hq == null) continue;
                    GrantOpToHqPlayers(hq, reward, localOwner, ref localGranted, ref anyGranted);
                }
            }
        }

        if (anyGranted)
            MarkDirtyAndSync();

        if (localGranted > 0.01f && !Application.isBatchMode && HudBus.Bound)
        {
            string label = !string.IsNullOrEmpty(obj.SavedObjective.DisplayName)
                ? obj.SavedObjective.DisplayName
                : "Objective complete";
            HudBus.Notice("support", HudTone.Ready, $"+{OpsEconomy.FormatOp(localGranted)} · {label}", null);
        }
    }

    private void OnWarContractCompleted(byte side, ulong completerPlayerId, WarContractKind kind)
    {
        if (!GameAccess.IsServer() || !IsEnabled || side == 0) return;
        float reward = OpsEconomy.ContractOpReward(kind);
        if (reward <= 0f) return;

        ulong localOwner = LocalOwner();
        float localGranted = 0f;
        bool anyGranted = false;
        bool localWasCompleter = false;

        FactionHQ hq = FindHqForSide(side);
        if (completerPlayerId != PlayerIdentity.None)
        {
            float primary = GrantOpToLedger(side, completerPlayerId, reward);
            if (primary > 0f) anyGranted = true;
            if (completerPlayerId == localOwner && primary > 0f)
            {
                localGranted += primary;
                localWasCompleter = true;
            }

            float assist = OpsEconomy.ContractAssistReward(reward);
            if (hq != null && hq.factionPlayers != null && assist > 0f)
            {
                for (int i = 0; i < hq.factionPlayers.Count; i++)
                {
                    Player p = hq.factionPlayers[i].Player;
                    if (p == null) continue;
                    ulong pid = PlayerIdentity.Of(p);
                    if (pid == PlayerIdentity.None || pid == completerPlayerId) continue;
                    float g = GrantOpToLedger(side, pid, assist);
                    if (g > 0f) anyGranted = true;
                    if (pid == localOwner && g > 0f) localGranted += g;
                }
            }
        }
        else
        {
            float fallback = OpsEconomy.ContractSideFallbackReward(reward);
            if (hq != null && fallback > 0f)
                GrantOpToHqPlayers(hq, fallback, localOwner, ref localGranted, ref anyGranted);
        }

        if (anyGranted)
            MarkDirtyAndSync();

        if (localGranted > 0.01f && !Application.isBatchMode && HudBus.Bound)
        {
            string reason = localWasCompleter || completerPlayerId == PlayerIdentity.None ? "Contract complete" : "Contract assist";
            HudBus.Notice("support", HudTone.Ready, $"+{OpsEconomy.FormatOp(localGranted)} · {reason}", null);
        }
    }

    internal bool EvaluateRadarDetection(Radar radar, Unit target)
    {
        if (!IsEnabled || radar == null || target == null) return true;
        EnsureJamCache();
        if (jamCacheCount == 0)
        {
            AllowedDetections++;
            return true;
        }

        Unit detectorUnit = radar.GetAttachedUnit();
        if (detectorUnit == null || detectorUnit.NetworkHQ == null) return true;

        byte radarSide = SideOf(detectorUnit.NetworkHQ);
        if (radarSide == 0) return true;

        Transform scanPoint = radar.GetScanPoint();
        GlobalPosition scanPos = scanPoint != null
            ? scanPoint.GlobalPosition()
            : detectorUnit.GlobalPosition();
        GlobalPosition targetPos = target.GlobalPosition();

        if (!IsDetectionInJammedZone(radarSide, scanPos, targetPos))
        {
            AllowedDetections++;
            return true;
        }

        float maxRange = radar.RadarParameters.maxRange > 0f ? radar.RadarParameters.maxRange : radar.GetRadarRange();
        if (maxRange > 0f)
        {
            float jamRange = maxRange * OpsDefinitions.JamRadarRangeFactor;
            float dx = scanPos.x - targetPos.x;
            float dy = scanPos.y - targetPos.y;
            float dz = scanPos.z - targetPos.z;
            if (dx * dx + dy * dy + dz * dz > jamRange * jamRange)
            {
                BlockedDetections++;
                return false;
            }
        }

        float now = Time.unscaledTime;
        if (now >= nextDetectPruneAt)
        {
            nextDetectPruneAt = now + 10f;
            PruneDetectDelays(now);
        }

        long pairKey = ((long)(uint)radar.GetInstanceID() << 32) | (uint)target.GetInstanceID();
        if (detectNextAllowed.TryGetValue(pairKey, out float allowedAt) && now < allowedAt)
        {
            BlockedDetections++;
            return false;
        }

        if (detectNextAllowed.Count >= MaxDetectDelayEntries && !detectNextAllowed.ContainsKey(pairKey))
            PruneDetectDelays(now);

        if (detectNextAllowed.Count < MaxDetectDelayEntries || detectNextAllowed.ContainsKey(pairKey))
            detectNextAllowed[pairKey] = now + JamDetectDelayS;

        AllowedDetections++;
        return true;
    }

    internal float GetEffectiveRadarRange(Radar radar, float baseRange)
    {
        if (!IsEnabled || baseRange <= 0f || radar == null) return baseRange;
        EnsureJamCache();
        if (jamCacheCount == 0) return baseRange;

        Unit detectorUnit = radar.GetAttachedUnit();
        if (detectorUnit == null || detectorUnit.NetworkHQ == null) return baseRange;
        byte radarSide = SideOf(detectorUnit.NetworkHQ);
        if (radarSide == 0) return baseRange;
        GlobalPosition pos = detectorUnit.GlobalPosition();
        return IsDetectionInJammedZone(radarSide, pos, pos)
            ? baseRange * OpsDefinitions.JamRadarRangeFactor
            : baseRange;
    }

    private void EnsureJamCache()
    {
        int warRev = WarState.Available ? WarState.Revision : -1;
        float gameTime = WarState.GameTime;
        if (jamCacheWarRev == warRev && jamCacheOpsRev == opsRevision && gameTime < jamCacheNextExpire)
            return;

        jamCacheWarRev = warRev;
        jamCacheOpsRev = opsRevision;
        jamCacheCount = 0;
        float nextExpire = float.MaxValue;

        for (int i = 0; i < activeJams.Count; i++)
        {
            OpsJamWire j = activeJams[i];
            if (j.UntilGameTime > 0f)
            {
                if (gameTime >= j.UntilGameTime) continue;
                if (j.UntilGameTime < nextExpire) nextExpire = j.UntilGameTime;
            }
            AppendJamEntry(new JamZoneEntry
            {
                JammerSide = j.JammerSide,
                IsEffectJam = false,
                X = j.X,
                Z = j.Z,
                RadiusSq = j.RadiusM * j.RadiusM,
                UntilGameTime = j.UntilGameTime,
            });
        }

        if (warRev >= 0)
        {
            IReadOnlyList<WarEffectView> effects = WarState.Snapshot.Effects;
            for (int i = 0; i < effects.Count; i++)
            {
                WarEffectView e = effects[i];
                if (e.TargetKind != WarEffectTargetKind.Zone) continue;
                if (e.UntilGameTime > 0f)
                {
                    if (gameTime >= e.UntilGameTime) continue;
                    if (e.UntilGameTime < nextExpire) nextExpire = e.UntilGameTime;
                }
                if (!string.Equals(e.Label, OpsDefinitions.JamRadarTag, StringComparison.Ordinal) &&
                    !string.Equals(e.Label, OpsDefinitions.AdNetDownTag, StringComparison.Ordinal)) continue;
                if (!WarState.TryGetZone(e.TargetId, out WarZoneView z)) continue;
                float r = MathF.Max(z.RadiusM, JamMinRadiusM);
                AppendJamEntry(new JamZoneEntry
                {
                    ZoneOwner = z.Owner,
                    IsEffectJam = true,
                    X = z.X,
                    Z = z.Z,
                    RadiusSq = r * r,
                    UntilGameTime = e.UntilGameTime,
                });
            }
        }

        jamCacheNextExpire = nextExpire;
    }

    private void AppendJamEntry(in JamZoneEntry entry)
    {
        if (jamCacheCount >= jamCache.Length)
            Array.Resize(ref jamCache, jamCache.Length * 2);
        jamCache[jamCacheCount++] = entry;
    }

    private bool IsDetectionInJammedZone(byte radarSide, GlobalPosition scanPos, GlobalPosition targetPos)
    {
        for (int i = 0; i < jamCacheCount; i++)
        {
            ref readonly JamZoneEntry j = ref jamCache[i];
            if (!j.IsEffectJam)
            {
                if (j.JammerSide == radarSide) continue;
            }
            else
            {
                if (j.ZoneOwner != 0 && j.ZoneOwner != radarSide) continue;
            }

            if (InRadiusSq(scanPos.x, scanPos.z, j.X, j.Z, j.RadiusSq) ||
                InRadiusSq(targetPos.x, targetPos.z, j.X, j.Z, j.RadiusSq))
                return true;
        }
        return false;
    }

    private void PruneDetectDelays(float now)
    {
        detectPruneList.Clear();
        foreach (KeyValuePair<long, float> kvp in detectNextAllowed)
            if (now >= kvp.Value) detectPruneList.Add(kvp.Key);
        for (int i = 0; i < detectPruneList.Count; i++)
            detectNextAllowed.Remove(detectPruneList[i]);
    }

    private static bool InRadiusSq(float x, float z, float cx, float cz, float rSq)
    {
        float dx = x - cx;
        float dz = z - cz;
        return dx * dx + dz * dz <= rSq;
    }

    internal static void ResolveTarget(
        int zoneId, float x, float z,
        out int resolvedZoneId, out float tx, out float tz, out string targetName, out bool hostileOrContested)
    {
        resolvedZoneId = zoneId;
        tx = x;
        tz = z;
        targetName = "target";
        hostileOrContested = true;

        if (zoneId > 0 && WarState.TryGetZone(zoneId, out WarZoneView zView))
        {
            if (tx == 0f && tz == 0f) { tx = zView.X; tz = zView.Z; }
            targetName = string.IsNullOrEmpty(zView.Name) ? $"Zone {zView.Id}" : zView.Name;
            hostileOrContested = zView.Owner != WarState.LocalSide || zView.CandidateOwner != 0;
            return;
        }

        IReadOnlyList<WarZoneView> zones = WarState.Snapshot.Zones;
        float bestD2 = float.MaxValue;
        for (int i = 0; i < zones.Count; i++)
        {
            WarZoneView cand = zones[i];
            float dx = tx - cand.X;
            float dz = tz - cand.Z;
            float d2 = dx * dx + dz * dz;
            if (d2 < bestD2)
            {
                bestD2 = d2;
                resolvedZoneId = cand.Id;
                targetName = string.IsNullOrEmpty(cand.Name) ? $"Zone {cand.Id}" : cand.Name;
                hostileOrContested = cand.Owner != WarState.LocalSide || cand.CandidateOwner != 0;
            }
        }
    }

    internal static string ResolveZoneName(int zoneId) =>
        zoneId > 0 && WarState.TryGetZone(zoneId, out WarZoneView z) && !string.IsNullOrEmpty(z.Name)
            ? z.Name
            : $"Zone {zoneId}";

    internal static string SourceIdFor(OpsSiteRecord site) =>
        site == null ? "ops:0:site:0" : $"ops:{site.Side}:{SiteSourceTag(site.Kind)}:{site.Id}";

    internal static string SourceIdFor(int siteId) => "ops:0:site:" + siteId;

    private static string SiteSourceTag(WarOpsSiteKind kind) => kind switch
    {
        WarOpsSiteKind.Artillery => "arty",
        WarOpsSiteKind.LaunchPad => "pad",
        WarOpsSiteKind.Satellite => "sat",
        WarOpsSiteKind.EwTruck => "ew",
        WarOpsSiteKind.DataCenter => "dc",
        WarOpsSiteKind.SofCamp => "sof",
        _ => "site",
    };

    internal static bool TryFindSpawnSpot(
        float cx, float cz, out GlobalPosition pos, float minRadius = 140f, float ringStep = 130f)
    {
        pos = default;
        for (int ring = 0; ring < 3; ring++)
        {
            float rad = minRadius + ring * ringStep;
            for (int step = 0; step < 8; step++)
            {
                float a = step * (Mathf.PI * 0.25f);
                float x = cx + Mathf.Sin(a) * rad;
                float z = cz + Mathf.Cos(a) * rad;
                if (!PathfindingAgent.RaycastTerrain(new GlobalPosition(x, 0f, z), out RaycastHit hit)) continue;
                if (hit.point.y < Datum.LocalSeaY || hit.normal.y < 0.6f) continue;
                pos = hit.point.ToGlobalPosition();
                return true;
            }
        }
        return false;
    }

    private static readonly Dictionary<string, VehicleDefinition> vehicleDefCache = new Dictionary<string, VehicleDefinition>(StringComparer.OrdinalIgnoreCase);

    internal static void ClearDefCaches() => vehicleDefCache.Clear();

    internal static VehicleDefinition FindVehicleDef(string[] preferredKeys, params VehicleType[] fallbackTypes)
    {
        Encyclopedia enc = Encyclopedia.i;
        if (enc == null || enc.vehicles == null) return null;

        if (preferredKeys != null)
        {
            for (int k = 0; k < preferredKeys.Length; k++)
            {
                string key = preferredKeys[k];
                if (string.IsNullOrEmpty(key)) continue;
                if (vehicleDefCache.TryGetValue(key, out VehicleDefinition cached) && cached != null &&
                    !cached.disabled && cached.unitPrefab != null)
                    return cached;
                for (int i = 0; i < enc.vehicles.Count; i++)
                {
                    VehicleDefinition v = enc.vehicles[i];
                    if (v == null || v.unitPrefab == null || v.disabled) continue;
                    if (string.Equals(v.jsonKey, key, StringComparison.OrdinalIgnoreCase) &&
                        v.unitPrefab.TryGetComponent(out GroundVehicle gv) && gv != null && gv.UnitCommand != null)
                    {
                        vehicleDefCache[key] = v;
                        return v;
                    }
                }
            }
        }

        if (fallbackTypes != null)
        {
            for (int t = 0; t < fallbackTypes.Length; t++)
            {
                for (int i = 0; i < enc.vehicles.Count; i++)
                {
                    VehicleDefinition v = enc.vehicles[i];
                    if (v == null || v.unitPrefab == null || v.disabled) continue;
                    if (v.vehicleType == fallbackTypes[t] &&
                        v.unitPrefab.TryGetComponent(out GroundVehicle gv) && gv != null && gv.UnitCommand != null)
                        return v;
                }
            }
        }
        return null;
    }

    internal static BuildingDefinition FindBuildingDef(params string[] preferredKeys)
    {
        Encyclopedia enc = Encyclopedia.i;
        if (enc == null || enc.buildings == null || preferredKeys == null) return null;
        for (int k = 0; k < preferredKeys.Length; k++)
        {
            for (int i = 0; i < enc.buildings.Count; i++)
            {
                BuildingDefinition b = enc.buildings[i];
                if (b == null || b.unitPrefab == null || b.disabled) continue;
                if (string.Equals(b.jsonKey, preferredKeys[k], StringComparison.OrdinalIgnoreCase) &&
                    b.unitPrefab.TryGetComponent<Building>(out _))
                    return b;
            }
        }
        return null;
    }

    internal FactionHQ FindHqForSide(byte side)
    {
        if (side == 0) return null;
        var hqs = FactionRegistry.GetAllHQs();
        if (hqs == null) return null;
        foreach (FactionHQ hq in hqs)
            if (hq != null && SideOf(hq) == side) return hq;
        return null;
    }

    internal static float ComputeHealth01(Unit unit)
    {
        if (unit == null) return 0f;
        var parts = unit.damageables;
        if (parts == null || parts.Count == 0) return 1f;
        float sum = 0f;
        int count = 0;
        for (int i = 0; i < parts.Count; i++)
        {
            // Ignore permanently removed/destroyed 0-HP parts so Reinforce doesn't charge funds forever.
            if (parts[i].Removed) continue;
            if (parts[i].Damageable is UnitPart part && part != null && part.hitPoints > 0f)
            {
                sum += Mathf.Clamp01(part.hitPoints / 100f);
                count++;
            }
        }
        return count > 0 ? Mathf.Clamp01(sum / count) : 0f;
    }

    private void RebuildViewCache()
    {
        RebuildBaseCache();
        viewCache.Clear();
        for (int i = 0; i < domainSites.Count; i++)
            if (Listed(domainSites[i])) viewCache.Add(domainSites[i].ToView());
    }

    private void SyncDomainSitesFromViewCache()
    {
        domainSites.Clear();
        for (int i = 0; i < viewCache.Count; i++)
        {
            WarOpsSiteView v = viewCache[i];
            domainSites.Add(new OpsSiteRecord
            {
                Id = v.Id,
                Side = v.Side,
                Kind = v.Kind,
                Family = v.Family,
                ZoneId = v.ZoneId,
                X = v.X,
                Z = v.Z,
                Health01 = v.Health01,
                Alive = v.Alive,
                HasActiveAction = v.ActiveUntil > 0f,
                ActiveAction = v.ActiveAction,
                Mode = v.Mode,
                ActiveFrom = v.ActiveFrom,
                ActiveActionLabel = v.ActiveActionLabel,
                ActiveUntilGameTime = v.ActiveUntil,
                CooldownUntilGameTime = v.CooldownUntil,
                ActiveTargetX = v.TargetX,
                ActiveTargetZ = v.TargetZ,
                Stage = v.Stage,
                Tier = v.Tier,
                Phase = v.Phase,
                PhaseUntil = v.PhaseUntil,
            });
        }
    }

    private void BindState()
    {
        WarState.BindOps(
            () => viewCache,
            () => opsRevision,
            GetOpsActionsAt,
            CallOpsAction);
        WarState.BindOpsBases(BaseViews);
        WarState.BindOpsPoints(ReadOpsPointsView);
        WarState.BindContractCompleted(OnWarContractCompleted);
        WarState.RegisterAiOpsPlanner(OnAiOpsPlanner);
        BaseBenefitState.PerkMaskProvider = PerkMaskOf;
        SupportFrontState.AirAsat.Bind(attacker => { if (IsEnabled) SpaceOpsHandler.Active?.AirStrike(attacker); });
        SupportFrontState.BindOpsWithoutFob(OnOpsWithoutFobChanged);
        EnsureObjectiveListener();
    }

    private void OnOpsWithoutFobChanged(bool enabled)
    {
        SupportFrontState.SyncOpsWithoutFob(enabled);
        if (GameAccess.IsServer()) MarkDirtyAndSync();
        else opsRevision++;
    }

    private bool TryFindAliveSite(byte side, WarOpsSiteKind kind, out OpsSiteRecord site)
    {
        for (int i = 0; i < serverSites.Count; i++)
        {
            OpsSiteRecord r = serverSites[i].Record;
            if (r.Side == side && r.Kind == kind && r.Alive)
            {
                site = r;
                return true;
            }
        }
        site = null;
        return false;
    }

    private bool TrySelectOrCreateCheatSite(
        byte side, ulong owner, ServerBase fob, in OpsActionDef def, int zoneId, float gameTime,
        out OpsSiteRecord site, out string reason)
    {
        site = null;
        reason = "Site offline";
        ServerSite best = null;
        for (int i = 0; i < serverSites.Count; i++)
        {
            ServerSite ss = serverSites[i];
            OpsSiteRecord r = ss.Record;
            if (r.Side != side || !r.Alive || r.Kind != def.RequiredSite) continue;
            if (fob != null && r.BaseId == fob.Id) { best = ss; break; }
            if (best == null) best = ss;
        }

        if (best != null)
        {
            OpsSiteRecord r = best.Record;
            if (r.HasActiveAction && gameTime < r.ActiveUntilGameTime)
            {
                reason = $"Busy {(int)MathF.Ceiling(r.ActiveUntilGameTime - gameTime)}s";
                return false;
            }
            if (gameTime < r.CooldownUntilGameTime)
            {
                reason = $"Cooldown {(int)MathF.Ceiling(r.CooldownUntilGameTime - gameTime)}s";
                return false;
            }
            if (r.Tier < def.MinTier && best.Base == null) r.Tier = Math.Max(r.Tier, def.MinTier);
            if (best.Base == null && r.Kind != WarOpsSiteKind.Satellite)
            {
                ResolveCheatOrigin(side, owner, out float ox, out float oz, out Unit fallbackUnit);
                r.X = ox;
                r.Z = oz;
                best.Unit = fallbackUnit;
            }
            site = r;
            reason = string.Empty;
            return true;
        }

        if (def.RequiredSite == WarOpsSiteKind.Satellite)
        {
            float sx = 0f, sz = 0f;
            if (SpaceOpsHandler.Active != null) SpaceOpsHandler.Active.EnsureStationForSide(side, out sx, out sz);
            site = RegisterSite(side, WarOpsSiteKind.Satellite, 0, null, sx, sz, tracksUnit: false);
            site.Tier = OpsDefinitions.MaxTier;
            reason = string.Empty;
            return true;
        }

        ResolveCheatOrigin(side, owner, out float originX, out float originZ, out Unit unit);
        site = RegisterSite(side, def.RequiredSite, zoneId, unit, originX, originZ, tracksUnit: false);
        site.Tier = OpsDefinitions.MaxTier;
        reason = string.Empty;
        return true;
    }

    private void ResolveCheatOrigin(byte side, ulong owner, out float ox, out float oz, out Unit unit)
    {
        ox = 0f;
        oz = 0f;
        unit = null;
        FactionHQ hq = FindHqForSide(side);
        if (owner != PlayerIdentity.None && hq != null)
        {
            IReadOnlyList<Player> players = hq.GetPlayers(false);
            if (players != null)
            {
                for (int i = 0; i < players.Count; i++)
                {
                    Player p = players[i];
                    if (p == null || PlayerIdentity.Of(p) != owner) continue;
                    if (p.Aircraft != null && !p.Aircraft.disabled)
                    {
                        GlobalPosition gp = p.Aircraft.GlobalPosition();
                        ox = gp.x;
                        oz = gp.z;
                        unit = p.Aircraft;
                        return;
                    }
                    break;
                }
            }
        }
        if (owner == LocalOwner() && GameManager.GetLocalAircraft(out Aircraft localAc) && localAc != null && !localAc.disabled)
        {
            GlobalPosition gp = localAc.GlobalPosition();
            ox = gp.x;
            oz = gp.z;
            unit = localAc;
            return;
        }

        if (hq != null && FactionRegistry.airbaseLookup != null)
        {
            foreach (Airbase ab in FactionRegistry.airbaseLookup.Values)
            {
                if (ab == null || ab.disabled || ab.CurrentHQ != hq) continue;
                Transform anchor = ab.center != null ? ab.center : ab.transform;
                if (anchor != null)
                {
                    GlobalPosition gp = anchor.GlobalPosition();
                    ox = gp.x;
                    oz = gp.z;
                }
                if (ab.TryGetAttachedUnit(out Unit attached) && attached != null && !attached.disabled)
                {
                    unit = attached;
                    return;
                }
                break;
            }
        }

        if (ox == 0f && oz == 0f && WarState.Available)
        {
            IReadOnlyList<WarZoneView> zones = WarState.Snapshot.Zones;
            for (int i = 0; i < zones.Count; i++)
            {
                WarZoneView z = zones[i];
                if (z.Owner != side) continue;
                ox = z.X;
                oz = z.Z;
                if (z.Kind == WarZoneKind.Airbase) break;
            }
        }

        if (hq != null && UnitRegistry.allUnits != null)
        {
            List<Unit> all = UnitRegistry.allUnits;
            for (int i = 0; i < all.Count; i++)
            {
                Unit u = all[i];
                if (u == null || u.disabled || u.NetworkHQ != hq || u is Missile) continue;
                unit = u;
                if (ox == 0f && oz == 0f)
                {
                    GlobalPosition gp = u.GlobalPosition();
                    ox = gp.x;
                    oz = gp.z;
                }
                return;
            }
        }
    }
}
