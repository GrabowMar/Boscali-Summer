using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using BepInEx.Logging;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Buildings;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.State;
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

    private readonly List<ServerSite> serverSites = new List<ServerSite>(16);
    private readonly List<OpsSiteRecord> domainSites = new List<OpsSiteRecord>(16);
    private readonly List<WarOpsSiteView> viewCache = new List<WarOpsSiteView>(16);
    private readonly List<OpsJamWire> activeJams = new List<OpsJamWire>(8);
    private readonly List<OpsLaunchWire> launches = new List<OpsLaunchWire>(4);
    internal IReadOnlyList<OpsLaunchWire> Launches => launches;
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
    private int nextSiteId = 1;
    private int opsRevision;
    private float nextTickAt;
    private float lastTickNow;
    private float nextDetectPruneAt;
    private bool dirtyFlag;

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
        CyberOpsHandler.ClearStaticRefs();
        SofOpsHandler.ClearStaticRefs();
    }

    internal void TeardownReset()
    {
        BuildingDamageService.ExplosiveImpact -= OnExplosiveImpact;
        // Unity may deliver OnDestroy after a replacement service has bound its callbacks.
        if (!ReferenceEquals(Active, this)) return;
        ResetForScene();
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
        baseCache.Clear();
        baseViews.Clear();
        baseViewsRevision = -1;
        SupportFrontState.SyncOpsWithoutFob(false);
        SupportFrontState.ClearAimPreview();
        opsRevision++;
    }

    internal void ApplyRemoteSnapshot(
        int rev, WarOpsSiteView[] sites, OpsJamWire[] jams, OpsBaseWire[] bases, OpsLaunchWire[] ascents, bool opsWithoutFob = false)
    {
        if (GameAccess.IsServer()) return;
        if (rev > 0 && lastRemoteRev > 0 && rev < lastRemoteRev) return;
        lastRemoteRev = rev;
        SupportFrontState.SyncOpsWithoutFob(opsWithoutFob);
        launches.Clear();
        if (ascents != null) launches.AddRange(ascents);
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
        float now = Time.unscaledTime;
        if (now < nextTickAt) return;
        float dt = lastTickNow > 0f ? Mathf.Clamp(now - lastTickNow, 0.1f, 5f) : ServerTickSeconds;
        lastTickNow = now;
        nextTickAt = now + ServerTickSeconds;

        if (!WarState.Available) return;
        if (!GameAccess.IsServer())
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
                if (r.Alive && peerSide != 0)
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

    /// <summary>Satellites have no unit: their position is the deterministic orbit, recomputed rather than synced.</summary>
    private void SyncOrbitalSites(float gameTime)
    {
        Vector2 span = TheaterFrame.Resolve();
        for (int i = 0; i < domainSites.Count; i++)
        {
            OpsSiteRecord r = domainSites[i];
            if (r.Kind == WarOpsSiteKind.Satellite && r.Alive)
                OpsOrbit.GroundPoint(r.Side, gameTime, span.x, span.y, out r.X, out r.Z);
        }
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
        float balance = WarState.TryGetPool(side, out WarPoolView pool) ? pool.Balance : 0f;

        int baseId;
        float[] familyFactor;
        OpsAuthority authority;
        if (GameAccess.IsServer())
        {
            ServerBase b = FindBase(side, LocalOwner());
            baseId = b != null ? b.Id : 0;
            familyFactor = FamilyCostFactors(b);
            authority = b != null ? b.Authority : ResolveAuthority(LocalOwner());
        }
        else
        {
            SyncDomainSitesFromViewCache();
            baseId = LocalBaseId(side);
            bool hasOwn = TryGetBase(side, LocalOwner(), out OpsBaseWire own);
            familyFactor = hasOwn ? own.FamilyCostFactors() : null;
            authority = hasOwn ? own.Authority : ResolveAuthority(LocalOwner());
        }
        SyncOrbitalSites(WarState.GameTime);

        OpsPlanner.ComputeActionsAt(
            SitesOf(side, baseId), side, rZoneId, tx, tz, balance, WarState.GameTime,
            targetName, hostileOrContested, choiceScratch, m5Only: false, costFactor: WarState.GetOpsCostFactor(side),
            familyCostFactor: familyFactor, authority: authority);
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
        if (!OpsOrders.Valid(actionId, mode) || !OpsDefinitions.TryGetAction(actionId, out OpsActionDef def) || !def.Enabled)
            return new WarOpsResult(false, "OPS action unavailable");
        def = OpsOrders.Configure(def, mode);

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
            if (isAi || !WarState.TryGetZone(rZoneId, out WarZoneView sector) || !OpsOrders.Hostile(side, sector))
                return new WarOpsResult(false, "Select a hostile sector for release");
            if (!noFob && mode == 1 && authority.Space < 4)
                return new WarOpsResult(false, "Starfall requires Space 4");
            bool hasSat = unitId > 0 && TryGetSite(unitId, out OpsSiteRecord sat, out _) &&
                sat.Kind == WarOpsSiteKind.Satellite && sat.Side == side && sat.Alive;
            if (!hasSat && noFob)
            {
                if (!TryFindAliveSite(side, WarOpsSiteKind.Satellite, out sat))
                {
                    Vector2 span = TheaterFrame.Resolve();
                    OpsOrbit.GroundPoint(side, gameTime, span.x, span.y, out float sx, out float sz);
                    sat = RegisterSite(side, WarOpsSiteKind.Satellite, 0, null, sx, sz, tracksUnit: false);
                    sat.Tier = OpsDefinitions.MaxTier;
                }
                hasSat = sat != null && sat.Alive;
            }
            if (!hasSat)
                return new WarOpsResult(false, "Link the satellite before release");
            tx = sector.X;
            tz = sector.Z;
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

        // The family factor rides in the base cost; the pool applies the side's own factor when it is paid.
        float cost = def.Cost * OpsPlanner.FamilyFactor(FamilyCostFactors(fob), def.Family);
        float effectiveCost = OpsDefinitions.EffectiveCost(cost, WarState.GetOpsCostFactor(side));
        if (!WarState.TryGetPool(side, out WarPoolView pool) || pool.Balance < effectiveCost)
            return new WarOpsResult(false, $"Need {(int)MathF.Ceiling(effectiveCost)} Pool for {def.Label}");

        float targetRadiusM = WarState.TryGetZone(rZoneId, out WarZoneView zv) && zv.RadiusM > 0f
            ? MathF.Max(zv.RadiusM, JamMinRadiusM) : JamMinRadiusM;
        targetRadiusM = OpsOrders.Radius(def, targetRadiusM);

        ServerSite ss = FindServerSite(site.Id);
        if (ss != null && ss.Base != null && Sorties(site.Kind) && (!noFob || CanStartSortie(ss, def)))
        {
            WarOpsResult rolled = StartSortie(ss, def, cost, rZoneId, linkId, unitId, tx, tz, targetRadiusM, targetName, isAi);
            if (rolled.Accepted)
            {
                RebuildViewCache();
                opsRevision++;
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

        if (!WarState.TrySpendPool(side, cost))
        {
            WarState.RemoveEffectsBySource(sourceId);
            return new WarOpsResult(false, $"Need {(int)MathF.Ceiling(effectiveCost)} Pool for {def.Label}");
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

        RebuildActiveJams(gameTime);
        RebuildViewCache();
        opsRevision++;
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
        float balance = WarState.TryGetPool(side, out WarPoolView pool) ? pool.Balance : 0f;
        WarSnapshotView snap = WarState.Snapshot;
        SyncOrbitalSites(WarState.GameTime);
        if (!OpsPlanner.TryPlanForOffensive(
            SitesOf(side, fob.Id), snap, side, frontId, targetZoneId, balance, WarState.GameTime,
            out WarOpsActionId actionId, out int resolvedZoneId, out float tx, out float tz,
            costFactor: WarState.GetOpsCostFactor(side), familyCostFactor: FamilyCostFactors(fob)))
            return;

        ExecuteActionServer(side, PlayerIdentity.None, actionId, resolvedZoneId, 0, 0, tx, tz, isAi: true);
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
            // Ignore permanently removed/destroyed 0-HP parts so Reinforce doesn't charge Pool forever.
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
        WarState.RegisterAiOpsPlanner(OnAiOpsPlanner);
        BaseBenefitState.PerkMaskProvider = PerkMaskOf;
        SupportFrontState.AirAsat.Bind(attacker => { if (IsEnabled) SpaceOpsHandler.Active?.AirStrike(attacker); });
        SupportFrontState.BindOpsWithoutFob(OnOpsWithoutFobChanged);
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
            Vector2 span = TheaterFrame.Resolve();
            OpsOrbit.GroundPoint(side, gameTime, span.x, span.y, out float sx, out float sz);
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
