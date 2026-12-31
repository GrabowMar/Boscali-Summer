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

/// <summary>
/// The part of the OPS service that runs missions: checks, charges and starts a call on the host, keeps sites and OP
/// accounts, pays for kills, and applies radar jamming.
/// </summary>
[DefaultExecutionOrder(65)]
internal sealed partial class OpsService : MonoBehaviour, ISceneService, IWarOpsPort
{
    internal static OpsService Active { get; private set; }

    private const float ServerTickSeconds = 1.0f;
    // A track counts as current for 4 s, so a jammed radar loses its target for a moment between two looks.
    private const float JamDetectDelayS = 5.5f;
    private const float AiRefusedRestS = 90f;
    private const int MaxDetectDelayEntries = 256;

    private sealed class ServerSite
    {
        public readonly OpsSiteRecord Record = new OpsSiteRecord();
        public Unit Unit;
        public bool TracksUnit = true;
        /// <summary>The FOB whose modules the site stands on (see OpsService.Bases); null for the satellite.</summary>
        public ServerBase Base;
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
        /// <summary>This ledger as the last snapshot had it.</summary>
        public OpsLedgerWire Sent;

        public OpsLedgerWire Wire => new OpsLedgerWire(Owner, Balance, Cap, RankPerMin, FobPerMin, Rank);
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

    private ConfigEntry<bool> enabledEntry, bypassEntry;
    private bool enabledCached = true, bypassCached;
    private OpsNet net;
    private ManualLogSource logger;
    private MissionManager boundMissionManager;
    private bool objectiveListenerBound;
    private int nextSiteId = 1;
    private int opsRevision;
    private float nextTickAt;
    private float lastTickNow;
    // When the ledgers last went out (host) or came in (client); both run the income on from there.
    private float ledgersAt;
    // Client: units its side's SOF teams lase, marked in this machine's own copy of the HQ's list.
    private readonly List<(FactionHQ Hq, Unit Unit)> clientLases = new List<(FactionHQ Hq, Unit Unit)>(2);
    private float nextDetectPruneAt;
    private bool dirtyFlag;

    private bool freeCast;
    private bool IsBypassActive => freeCast || bypassCached;

    internal int OpsRevision => opsRevision;
    internal int BlockedDetections { get; private set; }
    internal int AllowedDetections { get; private set; }
    /// <summary>Jams on radars; a blackout takes tracks off the net and leaves radars alone.</summary>
    internal int ActiveJamCount
    {
        get
        {
            int n = 0;
            for (int i = 0; i < activeJams.Count; i++) if (activeJams[i].Action != WarOpsActionId.CommsBlackout) n++;
            return n;
        }
    }
    internal float JamRangeFactor => ActiveJamCount > 0 ? OpsDefinitions.JamRadarRangeFactor : 1f;
    internal int SitesSpawnedCount { get; private set; }
    internal int SitesDestroyedCount { get; private set; }
    internal bool IsEnabled => enabledCached;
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
        UnhookSettings();
        enabledEntry = entry;
        bypassEntry = bypass;
        enabledCached = enabledEntry == null || enabledEntry.Value;
        bypassCached = bypassEntry != null && bypassEntry.Value;
        if (enabledEntry != null) enabledEntry.SettingChanged += OnEnabledChanged;
        if (bypassEntry != null) bypassEntry.SettingChanged += OnBypassChanged;
        net = opsNet;
        logger = log;
        BindState();
    }

    private void OnEnabledChanged(object sender, EventArgs e) => enabledCached = enabledEntry == null || enabledEntry.Value;
    private void OnBypassChanged(object sender, EventArgs e) => bypassCached = bypassEntry != null && bypassEntry.Value;

    private void UnhookSettings()
    {
        if (enabledEntry != null) enabledEntry.SettingChanged -= OnEnabledChanged;
        if (bypassEntry != null) bypassEntry.SettingChanged -= OnBypassChanged;
    }

    /// <summary>
    /// What the owner's authorizations let their base do. AI commanders, and every base while progression is off,
    /// run with every tier cleared and no mastery; the debug bypass opens everything; otherwise the owner's lane grades decide.
    /// A command aircraft with its mast up lengthens its pilot's reach on top.
    /// </summary>
    internal OpsAuthority ResolveAuthority(ulong owner)
    {
        if (owner == PlayerIdentity.None) return OpsAuthority.Cleared;
        if (bypassCached) return OpsAuthority.Maximum;
        OpsAuthority grades = !ProgressionState.Available ? OpsAuthority.Open : OpsAuthority.Of(
            ProgressionState.GetAuthorizationGrade(owner, AuthLane.Space),
            ProgressionState.GetAuthorizationGrade(owner, AuthLane.Cyber),
            ProgressionState.GetAuthorizationGrade(owner, AuthLane.Sof));
        return CommandPlatform.Is(FindPlayer(0, owner)) ? grades.WithC2() : grades;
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
        killTallies.Clear();
        ClearClientLases();
        OpsTerrain.ClearCache();
        BaseBenefitState.Changed(false);
        nextBaseId = 1;
        truckSerial = 0;
        defenderSerial = 0;
        nextAiGrowAt = 0f;
        aiFoundRetryAt.Clear();
        nextAiCounterAt = 0f;
        detectNextAllowed.Clear();
        detectPruneList.Clear();
        nextSiteId = 1;
        opsRevision++;
        nextTickAt = 0f;
        lastTickNow = 0f;
        nextDetectPruneAt = 0f;
        dirtyFlag = false;
        ClearDefCaches();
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
        UnhookSettings();
        boundMissionManager = null;
        objectiveListenerBound = false;
        // Unity may deliver OnDestroy after a replacement service has bound its callbacks.
        if (!ReferenceEquals(Active, this)) return;
        ResetForScene();
        CyberOpsHandler.ClearStaticRefs();
        SofOpsHandler.ClearStaticRefs();
        SpaceOpsHandler.ClearStaticRefs();
        FiresOpsHandler.ClearStaticRefs();
        if (ReferenceEquals(WarState.OpsSlot.Current, this))
            WarState.UnbindOps();
        SupportFrontState.BindOpsWithoutFob(null);
        SupportFrontState.AirAsat.Unbind();
        SupportFrontState.CastHandler = null;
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
        viewCache.Clear();
        activeJams.Clear();
        launches.Clear();
        satellites.Clear();
        clientLedgers.Clear();
        baseCache.Clear();
        baseViews.Clear();
        baseViewsRevision = -1;
        RefreshRemoteBenefits();
        ClearClientLases();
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
        ledgersAt = Time.time;
        // Visibility can change between snapshots without a revision or site count change.
        baseViewsRevision = -1;
        baseCache.Clear();
        if (bases != null) baseCache.AddRange(bases);
        RefreshRemoteBenefits();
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
        SyncClientLases();
    }

    /// <summary>Client: the game keeps its lase list per machine, and a laser weapon's cue asks the local one.</summary>
    private void SyncClientLases()
    {
        for (int i = clientLases.Count - 1; i >= 0; i--)
        {
            (FactionHQ hq, Unit unit) = clientLases[i];
            bool still = false;
            for (int k = 0; k < viewCache.Count && !still; k++)
                still = Lases(viewCache[k], out FactionHQ siteHq, out Unit lased) && siteHq == hq && lased == unit;
            if (!still) ReleaseClientLase(unit);
        }
        for (int i = 0; i < viewCache.Count; i++)
        {
            if (!Lases(viewCache[i], out FactionHQ hq, out Unit unit) || clientLases.Contains((hq, unit))) continue;
            clientLases.Add((hq, unit));
            hq.UpdateLasedState(unit, true);
            unit.onDisableUnit += ReleaseClientLase;
        }

        bool Lases(in WarOpsSiteView s, out FactionHQ hq, out Unit unit)
        {
            hq = null;
            unit = null;
            return s.ActiveAction == WarOpsActionId.Lase && s.Stage == 2 && s.TargetUnit != 0 &&
                UnitRegistry.TryGetUnit(new PersistentID { Id = s.TargetUnit }, out unit) && unit != null && !unit.disabled &&
                (hq = FindHqForSide(s.Side)) != null;
        }
    }

    // Also on the unit's death: a laser seeker throws on a destroyed unit left in the list.
    private void ReleaseClientLase(Unit unit)
    {
        if (!ReferenceEquals(unit, null)) unit.onDisableUnit -= ReleaseClientLase;
        for (int i = clientLases.Count - 1; i >= 0; i--)
        {
            if (!ReferenceEquals(clientLases[i].Unit, unit)) continue;
            if (clientLases[i].Hq != null) clientLases[i].Hq.UpdateLasedState(unit, false);
            clientLases.RemoveAt(i);
        }
    }

    private void ClearClientLases()
    {
        for (int i = clientLases.Count - 1; i >= 0; i--)
        {
            (FactionHQ hq, Unit unit) = clientLases[i];
            if (!ReferenceEquals(unit, null)) unit.onDisableUnit -= ReleaseClientLase;
            if (hq != null && !ReferenceEquals(unit, null)) hq.UpdateLasedState(unit, false);
        }
        clientLases.Clear();
    }

    /// <summary>The unit a call names, when the side may act on it: a live enemy on its picture, not in the air, inside the aimed area.</summary>
    internal bool TryGetMarked(int unitId, byte side, FactionHQ hq, float x, float z, float radiusM, out Unit unit)
    {
        if (unitId != 0 && UnitRegistry.TryGetUnit(new PersistentID { Id = (uint)unitId }, out unit) &&
            KnowsEnemy(hq, unit, out GlobalPosition at, out _) && InRadiusSq(at.x, at.z, x, z, radiusM * radiusM)) return true;
        unit = null;
        return false;
    }

    /// <summary>
    /// Whether the side has this enemy ground unit on its picture, and where. One it sees, or that has stayed put since, is
    /// found; any other is only known where it was last seen.
    /// </summary>
    internal static bool KnowsEnemy(FactionHQ hq, Unit unit, out GlobalPosition at, out bool found)
    {
        found = false;
        at = default;
        if (hq == null || unit == null || unit.disabled || unit is Aircraft || unit is Missile || unit is PilotDismounted ||
            unit.definition == null || unit.NetworkHQ == null || unit.NetworkHQ == hq || !hq.TryGetKnownPosition(unit, out at)) return false;
        found = hq.IsTargetPositionAccurate(unit, OpsGunnery.FoundWithinM);
        if (found) at = unit.GlobalPosition();
        return true;
    }

    internal static void CountKnown(FactionHQ hq, float x, float z, float radiusM, out int found, out int lost)
    {
        found = lost = 0;
        List<Unit> all = UnitRegistry.allUnits;
        for (int i = 0; all != null && i < all.Count; i++)
        {
            if (!KnowsEnemy(hq, all[i], out GlobalPosition at, out bool isFound) || !InRadiusSq(at.x, at.z, x, z, radiusM * radiusM)) continue;
            if (isFound) found++;
            else lost++;
        }
    }

    /// <param name="answer">The host answers this player's own call or order. Otherwise it is news.</param>
    internal void ApplyRemoteReply(bool answer, bool accepted, HudTone tone, string causalSentence)
    {
        if (GameAccess.IsServer() || string.IsNullOrEmpty(causalSentence)) return;
        WarState.RecordCausalFeedback(causalSentence, WarState.GameTime);
        CommandOverlayState.TacticalLog.Radio(causalSentence);
        if (accepted && !Application.isBatchMode) ChatterBus.Chime();
        if (answer) Answer(tone, causalSentence);
        else if (HudBus.Bound) HudBus.Notice("support", tone, causalSentence, null);
    }

    /// <summary>Answers the pilot's own key or order: ahead of the warnings on the mod's HUD, else on the game's own line.</summary>
    internal static void Answer(HudTone tone, string text)
    {
        AircraftActionsReport report = SceneSingleton<AircraftActionsReport>.i;
        if (HudBus.ShowsNotices) HudBus.Notice(HudBus.Prompt, tone, text);
        else if (report != null) report.ReportText(text, 5f);
    }

    internal byte SideOf(FactionHQ hq) => FactionSideMap.SideOf(hq);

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
        // At x2 and x4 a truck would cover up to 48 m between two looks at it: one step per game second, however fast time runs.
        nextTickAt = now + ServerTickSeconds / Mathf.Max(1f, Time.timeScale);

        if (!WarState.Available) return;
        if (!isServer)
        {
            if (GetHandler(WarOpsFamily.Cyber) is CyberOpsHandler cyber)
                cyber.UpdateLocalPlayerHud();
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
        if (TickOpLedgers(dt * Time.timeScale)) dirty = true; // income keeps game time, as missions and cooldowns do
        FlushKillTallies(now);
        RefreshBenefits();

        for (int i = 0; i < serverSites.Count; i++)
        {
            ServerSite ss = serverSites[i];
            OpsSiteRecord rec = ss.Record;
            if (rec.Alive && ss.Base == null && ss.TracksUnit)
            {
                if (ss.Unit == null || ss.Unit.disabled)
                {
                    HandleSiteDestroyed(ss, now, gameTime);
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

            dirty |= CloseMission(rec, gameTime);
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
        if (PictureMoved()) dirty = true;

        if (dirty || dirtyFlag)
        {
            dirtyFlag = false;
            RebuildViewCache();
            opsRevision++;
            MarkLedgersSent();
            if (net != null) net.BroadcastSnapshots();
        }
    }

    /// <summary>Ends a mission whose time is up and tells its owner how it went. False while it still runs.</summary>
    private bool CloseMission(OpsSiteRecord rec, float gameTime)
    {
        if (!rec.HasActiveAction || gameTime < rec.ActiveUntilGameTime) return false;
        if (rec.Family == WarOpsFamily.Fires)
            NotifySiteOwner(rec.Id, rec.Side, rec.Kills > 0 ? HudTone.Ready : HudTone.Info, rec.ActiveAction == WarOpsActionId.SmokeEmp
                ? $"{rec.ActiveActionLabel} over, the screen is gone"
                : $"{rec.ActiveActionLabel} complete, {KillCount(rec.Kills)}");
        else if (rec.Family == WarOpsFamily.Cyber)
            NotifySiteOwner(rec.Id, rec.Side, HudTone.Info, $"{rec.ActiveActionLabel} over, enemy is back on the air");
        rec.HasActiveAction = false;
        rec.ActiveActionLabel = string.Empty;
        return true;
    }

    private int pictureHash;

    /// <summary>What drifts without anyone reporting it: where launchers stand, how hurt they are, who has found which FOB.</summary>
    private bool PictureMoved()
    {
        int hash = 17;
        for (int i = 0; i < domainSites.Count; i++)
        {
            OpsSiteRecord r = domainSites[i];
            if (r.Alive && r.Kind != WarOpsSiteKind.Satellite) // both ends work an orbit out for themselves
                hash = HashCode.Combine(hash, r.Id, (int)(r.X / 100f), (int)(r.Z / 100f), (int)(r.Health01 * 20f));
        }
        foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
        {
            byte side = SideOf(hq);
            if (side == 0) continue;
            // A player taking this side may find a ledger that has not moved, so nothing else would send it.
            for (int i = 0; hq.factionPlayers != null && i < hq.factionPlayers.Count; i++)
                hash = HashCode.Combine(hash, side, PlayerIdentity.Of(hq.factionPlayers[i].Player));
            for (int i = 0; i < serverBases.Count; i++)
                if (serverBases[i].Side != side && IsTrackedBy(hq, serverBases[i])) hash = HashCode.Combine(hash, side, serverBases[i].Id);
        }
        if (hash == pictureHash) return false;
        pictureHash = hash;
        return true;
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

    /// <summary>Host: a site is gone, told in each side's own words. An empty sentence tells that side nothing.</summary>
    internal void NotifySiteDestroyed(int siteId, string own = null, string enemy = null)
    {
        ServerSite ss = FindServerSite(siteId);
        if (ss == null || !ss.Record.Alive) return;
        HandleSiteDestroyed(ss, Time.unscaledTime, WarState.GameTime, own, enemy);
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

    private void HandleSiteDestroyed(ServerSite ss, float now, float gameTime, string own = null, string enemy = null)
    {
        OpsSiteRecord rec = ss.Record;
        // What the guns have fired lands without them, and does there what it was sent for: that mission runs its time.
        bool fired = rec.HasActiveAction && rec.Family == WarOpsFamily.Fires && rec.Stage == 0;
        bool hadAction = rec.HasActiveAction && !fired;
        rec.Alive = false;
        rec.Health01 = 0f;
        if (!fired)
        {
            rec.HasActiveAction = false;
            rec.ActiveActionLabel = string.Empty;
            rec.ActiveUntilGameTime = 0f;
        }
        SitesDestroyedCount++;

        int removed = fired ? 0 : WarState.RemoveEffectsBySource(SourceIdFor(rec));
        GetHandler(rec.Family)?.OnSiteDestroyed(rec.Id);

        string label = OpsDefinitions.SiteLabel(rec.Kind);
        string zoneName = ResolveZoneName(rec.ZoneId);
        bool cut = hadAction || removed > 0;
        own ??= $"{label} destroyed near {zoneName}" + (cut ? ", active OPS lost" : string.Empty);
        // The other side's loss is this player's success, and must not read as their own.
        enemy ??= $"Enemy {label} destroyed near {zoneName}, its mission is broken off";

        // The owner of a FOB has just heard which truck they lost; a third line is only for a mission cut with it.
        ulong owner = ss.Base != null ? ss.Base.Owner : PlayerIdentity.None;
        bool told = !cut && ss.Base != null && owner == LocalOwner();
        bool hostile = WarState.LocalSide != 0 && rec.Side != WarState.LocalSide;
        string shown = hostile ? enemy : own;
        if (!told && shown.Length > 0 && (rec.Side == WarState.LocalSide || cut))
        {
            WarState.RecordCausalFeedback(shown, gameTime);
            CommandOverlayState.TacticalLog.Radio(shown);
            if (!Application.isBatchMode) ChatterBus.Chime();
            if (HudBus.Bound) HudBus.Notice("support", hostile ? HudTone.Ready : HudTone.Warning, shown, null);
        }
        if (cut && ss.Base != null && owner != LocalOwner()) NotifyOwner(ss.Base, HudTone.Warning, own);
        byte lost = rec.Side;
        TellJoined(lost, HudTone.Warning, own, owner);
        if (cut) TellJoined(s => s != lost, HudTone.Ready, enemy);
        logger?.LogInfo("[Support.Ops] " + own);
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
                Action = r.ActiveAction,
                JammerSide = r.Side,
                ZoneId = r.ActiveTargetZoneId,
                X = r.ActiveTargetX,
                Z = r.ActiveTargetZ,
                RadiusM = r.ActiveTargetRadiusM,
                UntilGameTime = r.ActiveUntilGameTime,
            });
        }
        CyberOpsHandler.AddBlackouts(activeJams, gameTime);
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

    /// <summary>On any machine: whether an ASAT keeps this side out of space.</summary>
    internal static bool HasSpaceDenial(IReadOnlyList<WarEffectView> effects, byte side, float gameTime)
    {
        if (effects == null) return false;
        for (int i = 0; i < effects.Count; i++)
        {
            WarEffectView e = effects[i];
            if (e.TargetKind == WarEffectTargetKind.Side && e.TargetId == side && string.Equals(e.Label, "asat_launch", StringComparison.Ordinal) &&
                (e.UntilGameTime <= 0f || gameTime < e.UntilGameTime)) return true;
        }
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
        float balance = LocalAssets(side, out int baseId, out OpsAuthority authority);

        OpsPlanner.ComputeActionsAt(
            SitesOf(side, baseId), side, rZoneId, tx, tz, balance, WarState.GameTime,
            targetName, hostileOrContested, choiceScratch, m5Only: false, costFactor: WarState.GetOpsCostFactor(side),
            familyCostFactor: null, authority: authority);
        return choiceScratch;
    }

    /// <summary>What the local player can call on: their OP, their base (0 = none) and its clearances, with the sites brought up to date.</summary>
    private float LocalAssets(byte side, out int baseId, out OpsAuthority authority)
    {
        ulong owner = LocalOwner();
        if (GameAccess.IsServer())
        {
            ServerBase b = FindBase(side, owner);
            baseId = b != null ? b.Id : 0;
            authority = b != null ? b.Authority : ResolveAuthority(owner);
        }
        else
        {
            SyncDomainSitesFromViewCache();
            baseId = LocalBaseId(side);
            authority = TryGetBase(side, owner, out OpsBaseWire own) ? own.Authority : ResolveAuthority(owner);
        }
        SyncOrbitalSites(WarState.GameTime);
        return IsBypassActive ? 1_000_000f : ReadOpsPointsView(side, owner).Balance;
    }

    /// <summary>Prices these missions for the local player on one point, each with the reason when it cannot go now.</summary>
    internal void Quote(WarOpsActionId[] missions, float x, float z, List<OpsQuote> into)
    {
        into.Clear();
        byte side = WarState.LocalSide;
        if (!IsEnabled || !WarState.Available || side == 0) return;
        bool noFob = SupportFrontState.OpsWithoutFob;
        float balance = LocalAssets(side, out int baseId, out OpsAuthority authority);
        if (noFob) authority = OpsAuthority.Maximum;
        List<OpsSiteRecord> sites = SitesOf(side, baseId);
        for (int i = 0; i < missions.Length; i++)
        {
            if (!OpsDefinitions.TryGetAction(missions[i], out OpsActionDef def) || !def.Enabled) continue;
            float cost = OpsEconomy.EffectiveOpCost(def.Cost, authority.CostFactor(def.Family), WarState.GetOpsCostFactor(side));
            string reason = null;
            if (!noFob && baseId == 0) reason = "No FOB";
            else if (!authority.Clears(def)) reason = authority.LockReason(def);
            else if (noFob || OpsPlanner.TrySelectSite(sites, side, authority.Apply(def), x, z, WarState.GameTime, out _, out reason))
                reason = balance < cost ? MfdStrings.Operations.NeedOp(OpsEconomy.FormatOp(cost), OpsEconomy.FormatOp(MathF.Floor(balance))) : null;
            into.Add(new OpsQuote(def.ActionId, def.Label, cost, reason));
        }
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
        ExecuteActionServer(side, owner, actionId, x == 0f && z == 0f ? zoneId : 0, 0, unitId, x, z, isAi: false, mode); // the host names the point's sector

    /// <summary>Runs an OPS action through <paramref name="owner"/>'s FOB (0 = the side's AI command) and the side's satellite.</summary>
    /// <param name="restRefused">False for a caller that goes on to another target: the refusal was this target's.</param>
    private WarOpsResult ExecuteActionServer(
        byte side, ulong owner, WarOpsActionId actionId, int zoneId, int linkId, int unitId, float x, float z, bool isAi, byte mode = 0,
        bool restRefused = true)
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
        if (!noFob && !authority.Clears(def))
            return new WarOpsResult(false, $"{def.Label} unavailable. {authority.LockReason(def)}");
        if (actionId is WarOpsActionId.TungstenRod or WarOpsActionId.DropPod)
        {
            if (isAi)
                return new WarOpsResult(false, "Manual release only");
            if (actionId == WarOpsActionId.TungstenRod && IsInFriendlySafeZone(side, tx, tz))
                return new WarOpsResult(false, "Blocked · too close to friendly airbase or FOB");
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

        float targetRadiusM = OpsOrders.EffectRadiusM(def, WarState.TryGetZone(rZoneId, out WarZoneView zv) ? zv.RadiusM : 0f);

        CloseMission(site, gameTime); // called again before the next tick: the last mission still gives its report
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
                // The other sides hear of it when it opens fire, not when the truck leaves.
                if (side == WarState.LocalSide) BroadcastFeedback(side, rZoneId, null, rolled.CausalSentence, isAi, HudTone.Info);
                TellJoined(side, HudTone.Info, rolled.CausalSentence, owner);
            }
            else if (isAi && restRefused) RestRefusedSite(site, gameTime);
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
        site.EffectAt = gameTime; // and the ones that take time to land set this
        site.TargetUnit = 0;
        site.Kills = 0;
        site.ActiveTargetZoneId = rZoneId;
        site.ActiveTargetX = tx;
        site.ActiveTargetZ = tz;
        site.ActiveTargetRadiusM = targetRadiusM;
        if (handler != null)
        {
            if (!handler.TryExecute(ctx, out sentence))
            {
                if (isAi && restRefused) RestRefusedSite(site, gameTime);
                string failMsg = string.IsNullOrEmpty(sentence) ? $"{def.Label} failed on {targetName}" : sentence;
                return new WarOpsResult(false, failMsg);
            }
        }
        else
        {
            ApplyDefaultZoneEffect(ctx);
            sentence = $"{def.Label} active on {targetName} ({(int)MathF.Round(def.DurationS)}s)";
        }

        if (!TrySpendOp(side, owner, effectiveCost, out site.PaidOp, out string spendFail))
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
        // A handler may have set a longer rest too (a data centre whose line was traced).
        site.CooldownUntilGameTime = MathF.Max(site.CooldownUntilGameTime,
            gameTime + def.CooldownS * (fob != null ? OpsDoctrine.CooldownFactor(DoctrineState(fob)) : 1f));

        dirtyFlag = false;
        RebuildActiveJams(gameTime);
        RebuildViewCache();
        opsRevision++;
        MarkLedgersSent();
        if (net != null) net.BroadcastSnapshots();

        BroadcastFeedback(side, rZoneId, OpsDefinitions.SiteLabel(site.Kind), sentence, isAi, HudTone.Ready);
        TellJoined(side, HudTone.Ready, sentence, owner);
        logger?.LogInfo($"[Support.Ops] Side {side} {def.Label} on {targetName} (site #{site.Id})");
        return new WarOpsResult(true, sentence);
    }

    /// <summary>The mission's effect on its sector; <paramref name="delayS"/> is what the rounds take to get there.</summary>
    internal static void ApplyDefaultZoneEffect(in OpsActionContext ctx, float delayS = 0f)
    {
        WarState.AddOrUpdateEffect(new WarEffectSpec
        {
            SourceId = ctx.SourceId,
            TargetKind = WarEffectTargetKind.Zone,
            TargetId = ctx.ZoneId,
            Stat = ctx.Def.EffectStat,
            Op = ctx.Def.EffectOp,
            Factor = ctx.Def.EffectFactor,
            UntilGameTime = ctx.GameTime + delayS + ctx.Def.DurationS,
            Label = ctx.Def.EffectTag,
        });
    }

    /// <summary>
    /// Host: a report for the joined players of the sides <paramref name="to"/> picks. The host's own HUD is written by the
    /// caller, and <paramref name="told"/> has the line already (their own answer, or their FOB's).
    /// </summary>
    internal void TellJoined(Func<byte, bool> to, HudTone tone, string sentence, ulong told = PlayerIdentity.None, bool chime = true)
    {
        if (net != null) net.SendSideNotice(to, tone, sentence, told, chime);
    }

    internal void TellJoined(byte side, HudTone tone, string sentence, ulong told = PlayerIdentity.None, bool chime = true) =>
        TellJoined(s => s == side, tone, sentence, told, chime);

    internal void BroadcastFeedback(
        byte emitterSide, int targetZoneId, string contractSourceLabel, string sentence, bool isAi, HudTone tone = HudTone.Ready,
        OpsSiteRecord exposed = null)
    {
        byte localSide = WarState.LocalSide;
        bool hostile = emitterSide != localSide;
        // A label marks something the other sides can hunt, the host's own included.
        if (hostile || !string.IsNullOrEmpty(contractSourceLabel))
            WarState.EmitOpsContract(emitterSide, targetZoneId, contractSourceLabel, exposed?.X ?? float.NaN, exposed?.Z ?? float.NaN);
        if (hostile && localSide != 0) return; // a dedicated server is on no side, and only logs it
        if (!string.IsNullOrEmpty(sentence) && (!isAi || localSide == 0 || emitterSide == localSide))
        {
            WarState.RecordCausalFeedback(sentence, WarState.GameTime);
            if (tone == HudTone.Caution) CommandOverlayState.TacticalLog.Radio(sentence); // a mission that failed
            if (!Application.isBatchMode) ChatterBus.Chime();
            if (HudBus.Bound) HudBus.Notice("support", tone, sentence, null);
        }
    }

    /// <summary>The AI planner takes only its best mission: a refused one must step aside, or it is picked every time.</summary>
    private static void RestRefusedSite(OpsSiteRecord site, float gameTime) => site.CooldownUntilGameTime = gameTime + AiRefusedRestS;

    private void OnAiOpsPlanner(byte side, int targetZoneId)
    {
        if (!GameAccess.IsServer() || !IsEnabled || !WarState.Available || side == 0) return;
        ServerBase fob = FindBase(side, PlayerIdentity.None);
        if (fob == null) return;
        float balance = IsBypassActive ? 1_000_000f : GetOpBalance(side, PlayerIdentity.None);
        WarSnapshotView snap = WarState.Snapshot;
        SyncOrbitalSites(WarState.GameTime);
        int known = 0;
        if (WarState.TryGetZone(targetZoneId, out WarZoneView zone))
        {
            fob.Asked = new GlobalPosition(zone.X, 0f, zone.Z);
            fob.AskedAt = WarState.GameTime;
            if (WantsToMove(fob, Time.unscaledTime, out _, out _)) return; // nothing new to start: the base packs up to get within reach
            CountKnown(FindHqForSide(side), zone.X, zone.Z, zone.RadiusM, out int found, out int lost);
            known = found + lost;
        }
        if (!OpsPlanner.TryPlanForOffensive(
            SitesOf(side, fob.Id), snap, side, targetZoneId, balance, WarState.GameTime,
            out WarOpsActionId actionId, out int resolvedZoneId, out float tx, out float tz,
            costFactor: WarState.GetOpsCostFactor(side), familyCostFactor: null, enemySites: domainSites, blind: known == 0))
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
            ledgerExportScratch.Add(l.Wire);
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
                if (clientLedgers[i].Owner != playerId) continue;
                OpsLedgerWire w = clientLedgers[i].After(Time.time - ledgersAt);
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
            failReason = MfdStrings.Operations.NeedOp(OpsEconomy.FormatOp(effectiveOpCost), OpsEconomy.FormatOp(MathF.Floor(have)));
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
            failReason = MfdStrings.Operations.NeedOp(OpsEconomy.FormatOp(effectiveOpCost), OpsEconomy.FormatOp(MathF.Floor(ledger.Balance)));
            return false;
        }
        ledger.Balance = MathF.Max(0f, ledger.Balance - effectiveOpCost);
        actualSpent = effectiveOpCost;
        dirtyFlag = true;
        return true;
    }

    /// <summary>Gives back a share of what the site's running mission cost its FOB's owner, once.</summary>
    internal float RefundSiteOp(OpsSiteRecord site, float share)
    {
        float amount = site.PaidOp * share;
        site.PaidOp = 0f;
        ServerBase b = FindServerSite(site.Id)?.Base;
        return b != null && amount > 0f ? RefundOp(b.Side, b.Owner, amount) : 0f;
    }

    internal float RefundOp(byte side, ulong owner, float amount)
    {
        if (!GameAccess.IsServer() || side == 0 || !float.IsFinite(amount) || amount <= 0f) return 0f;
        GetOrCreateLedger(side, owner).Balance += amount; // it came out of this bank, so a cap that fell since does not apply
        dirtyFlag = true;
        return amount;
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

    // Steady income is no news: clients run it themselves. Only a change they could not work out needs a snapshot.
    private bool IsLedgerSnapshotDirty(ServerOpLedger l)
    {
        OpsLedgerWire shown = l.Sent.After(Time.time - ledgersAt);
        return MathF.Abs(l.Balance - shown.Balance) >= 0.5f ||
            MathF.Abs(l.Cap - shown.Cap) >= 0.01f ||
            MathF.Abs(l.RankPerMin - shown.RankPerMin) >= 0.01f ||
            MathF.Abs(l.FobPerMin - shown.FobPerMin) >= 0.01f ||
            l.Rank != shown.Rank;
    }

    private void MarkLedgersSent()
    {
        ledgersAt = Time.time;
        foreach (KeyValuePair<LedgerKey, ServerOpLedger> kv in serverLedgers)
            kv.Value.Sent = kv.Value.Wire;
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

    private void Reward(byte side, ulong owner, float amount, string reason)
    {
        float granted = GrantOpToLedger(side, owner, amount);
        if (granted > 0.01f) NotifyPlayer(side, owner, HudTone.Ready, $"+{OpsEconomy.FormatOp(granted)} · {reason}");
    }

    private void RewardSide(FactionHQ hq, float amount, string reason, ulong except = PlayerIdentity.None)
    {
        byte side = SideOf(hq);
        if (side == 0 || hq.factionPlayers == null) return;
        for (int i = 0; i < hq.factionPlayers.Count; i++)
        {
            Player p = hq.factionPlayers[i].Player;
            ulong owner = p != null ? PlayerIdentity.Of(p) : PlayerIdentity.None;
            if (owner != PlayerIdentity.None && owner != except) Reward(side, owner, amount, reason);
        }
    }

    /// <summary>Kills a player has not been told about yet: a gun run or a salvo reads as one line.</summary>
    private sealed class KillTally
    {
        public byte Side;
        public float Op, FirstAt, LastAt;
        public int Kills, FobKills;
        public bool UnderOps;
        public Unit LastVictim;
        public bool LastByFob;
    }

    private const float KillQuietS = 2.5f, KillMergeMaxS = 8f;
    private readonly Dictionary<ulong, KillTally> killTallies = new Dictionary<ulong, KillTally>(4);
    private readonly List<ulong> killTallyDone = new List<ulong>(4);

    /// <summary>Host: a pilot's kills earn OP; what the FOB kills is paid by the game itself, so it is only reported.</summary>
    internal void OnUnitKilled(Unit victim)
    {
        if (!GameAccess.IsServer() || !IsEnabled || !WarState.Available || victim == null || victim is Missile || victim.damageCredit == null ||
            !UnitRegistry.TryGetPersistentUnit(victim.persistentID, out PersistentUnit dead) || dead.definition == null) return;
        byte victimSide = SideOf(dead.GetHQ());
        if (victimSide == 0) return;
        float total = 0f;
        foreach (float damage in victim.damageCredit.Values) total += damage;
        if (!(total > 0f)) return;

        GlobalPosition at = victim.GlobalPosition();
        float now = Time.unscaledTime;
        foreach (KeyValuePair<PersistentID, float> entry in victim.damageCredit)
        {
            float share = entry.Value / total;
            if (share < 0.01f || !UnitRegistry.TryGetPersistentUnit(entry.Key, out PersistentUnit source) || source.player == null) continue;
            byte side = SideOf(source.GetHQ());
            ulong owner = PlayerIdentity.Of(source.player);
            if (side == 0 || side == victimSide || owner == PlayerIdentity.None) continue;
            bool flying = source.definition is AircraftDefinition;
            if (!flying && (CountForFireMission(source.unit) || !SupportFrontState.IsOpsUnit(source.unit))) continue;
            if (!killTallies.TryGetValue(owner, out KillTally tally))
                killTallies[owner] = tally = new KillTally { Side = side, FirstAt = now };
            tally.LastAt = now;
            bool counted = ReferenceEquals(tally.LastVictim, victim); // two of one player's vehicles can share a kill
            tally.LastVictim = victim;
            if (!flying)
            {
                if (!counted) { tally.FobKills++; tally.LastByFob = true; }
                continue;
            }
            bool underOps = IsUnderOwnOps(side, at.x, at.z);
            if (!counted) tally.Kills++;
            else if (tally.LastByFob) { tally.Kills++; tally.FobKills--; } // the pilot's share pays, so the kill is theirs
            tally.LastByFob = false;
            tally.UnderOps |= underOps;
            tally.Op += GrantOpToLedger(side, owner, OpsEconomy.KillOpReward(dead.definition.value, share, underOps));
        }
    }

    /// <summary>A gun out on a fire mission counts its kills for that mission's own report.</summary>
    private bool CountForFireMission(Unit gun)
    {
        for (int i = 0; i < serverSites.Count; i++)
        {
            OpsSiteRecord r = serverSites[i].Record;
            if (r.Family != WarOpsFamily.Fires || !r.HasActiveAction || !ReferenceEquals(serverSites[i].Unit, gun)) continue;
            r.Kills++;
            return true;
        }
        return false;
    }

    private static string KillCount(int n) => n == 0 ? "no kills" : n == 1 ? "1 kill" : n + " kills";

    /// <summary>Whether one of the side's missions is in effect over this spot (not one still on its way).</summary>
    private bool IsUnderOwnOps(byte side, float x, float z)
    {
        float gameTime = WarState.GameTime;
        for (int i = 0; i < domainSites.Count; i++)
        {
            OpsSiteRecord r = domainSites[i];
            if (r.Side == side && r.HasActiveAction && r.Stage != 1 && gameTime >= r.EffectAt && gameTime < r.ActiveUntilGameTime &&
                InRadiusSq(x, z, r.ActiveTargetX, r.ActiveTargetZ, r.ActiveTargetRadiusM * r.ActiveTargetRadiusM)) return true;
        }
        return false;
    }

    private void FlushKillTallies(float now)
    {
        if (killTallies.Count == 0) return;
        killTallyDone.Clear();
        foreach (KeyValuePair<ulong, KillTally> pair in killTallies)
        {
            KillTally t = pair.Value;
            if (now - t.LastAt < KillQuietS && now - t.FirstAt < KillMergeMaxS) continue;
            killTallyDone.Add(pair.Key);
            string own = t.Op > 0.5f ? $"+{OpsEconomy.FormatOp(t.Op)} · {KillCount(t.Kills)}{(t.UnderOps ? " under OPS" : string.Empty)}" : null;
            string fob = t.FobKills > 0 ? $"FOB {KillCount(t.FobKills)}" : null;
            if (own != null || fob != null)
                NotifyPlayer(t.Side, pair.Key, HudTone.Ready, own == null ? fob : fob == null ? own : own + " · " + fob);
        }
        for (int i = 0; i < killTallyDone.Count; i++) killTallies.Remove(killTallyDone[i]);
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

        string label = !string.IsNullOrEmpty(obj.SavedObjective.DisplayName) ? obj.SavedObjective.DisplayName : "Objective complete";
        if (obj.FactionHQ != null)
        {
            RewardSide(obj.FactionHQ, reward, label);
            return;
        }
        var hqs = FactionRegistry.GetAllHQs();
        if (hqs == null) return;
        foreach (FactionHQ hq in hqs) RewardSide(hq, reward, label);
    }

    private void OnWarContractCompleted(byte side, ulong completerPlayerId, WarContractKind kind)
    {
        if (!GameAccess.IsServer() || !IsEnabled || side == 0) return;
        float reward = OpsEconomy.ContractOpReward(kind);
        if (reward <= 0f) return;

        FactionHQ hq = FindHqForSide(side);
        if (completerPlayerId == PlayerIdentity.None)
        {
            RewardSide(hq, OpsEconomy.ContractSideFallbackReward(reward), "Contract complete");
            return;
        }
        Reward(side, completerPlayerId, reward, "Contract complete");
        RewardSide(hq, OpsEconomy.ContractAssistReward(reward), "Contract assist", except: completerPlayerId);
    }

    internal bool EvaluateRadarDetection(Radar radar, Unit target)
    {
        if (!IsEnabled || radar == null || target == null) return true;
        if (activeJams.Count == 0)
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

        if (!IsJammed(radarSide, scanPos, targetPos))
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
        if (!IsEnabled || baseRange <= 0f || radar == null || activeJams.Count == 0) return baseRange;

        Unit detectorUnit = radar.GetAttachedUnit();
        if (detectorUnit == null || detectorUnit.NetworkHQ == null) return baseRange;
        byte radarSide = SideOf(detectorUnit.NetworkHQ);
        if (radarSide == 0) return baseRange;
        GlobalPosition pos = detectorUnit.GlobalPosition();
        return IsJammed(radarSide, pos, pos)
            ? baseRange * OpsDefinitions.JamRadarRangeFactor
            : baseRange;
    }

    /// <summary>Whether another side's jam covers either end of a radar's look.</summary>
    internal bool IsJammed(byte radarSide, GlobalPosition scanPos, GlobalPosition targetPos)
    {
        float gameTime = WarState.GameTime;
        for (int i = 0; i < activeJams.Count; i++)
        {
            OpsJamWire j = activeJams[i];
            if (j.Action == WarOpsActionId.CommsBlackout || j.JammerSide == radarSide || gameTime >= j.UntilGameTime) continue;
            float rSq = j.RadiusM * j.RadiusM;
            if (InRadiusSq(scanPos.x, scanPos.z, j.X, j.Z, rSq) || InRadiusSq(targetPos.x, targetPos.z, j.X, j.Z, rSq)) return true;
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

    internal FactionHQ FindHqForSide(byte side) => FactionSideMap.FindHqForSide(side);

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
                ActiveTargetRadiusM = v.TargetRadiusM,
                EffectAt = v.EffectAt,
                TargetUnit = v.TargetUnit,
                Stage = v.Stage,
                Tier = v.Tier,
                Phase = v.Phase,
                PhaseUntil = v.PhaseUntil,
            });
        }
    }

    IReadOnlyList<WarOpsSiteView> IWarOpsPort.OpsSites => viewCache;
    IReadOnlyList<WarOpsBaseView> IWarOpsPort.OpsBases => BaseViews();
    int IWarOpsPort.OpsRevision => opsRevision;

    IReadOnlyList<WarOpsActionChoice> IWarOpsPort.GetOpsActionsAt(
        byte side, int zoneId, int linkId, int unitId, float x, float z) =>
        GetOpsActionsAt(side, zoneId, linkId, unitId, x, z);

    WarOpsResult IWarOpsPort.CallOpsAction(
        byte side, WarOpsActionId actionId, int zoneId, int linkId, int unitId, float x, float z) =>
        CallOpsAction(side, actionId, zoneId, linkId, unitId, x, z);

    void IWarOpsPort.PlanAiOps(byte side, int targetZoneId) => OnAiOpsPlanner(side, targetZoneId);

    bool IWarOpsPort.TryGetOpsPoints(byte side, ulong playerId, out WarOpsOpView view)
    {
        if (side == 0) { view = default; return false; }
        view = ReadOpsPointsView(side, playerId);
        return true;
    }

    void IWarOpsPort.OnContractCompleted(byte side, ulong completerPlayerId, WarContractKind kind) =>
        OnWarContractCompleted(side, completerPlayerId, kind);

    private void BindState()
    {
        BaseBenefitState.PerkMaskProvider = PerkMaskOf;
        SupportFrontState.AirAsat.Bind(attacker => { if (IsEnabled) SpaceOpsHandler.Active?.AirStrike(attacker); });
        SupportFrontState.BindOpsWithoutFob(OnOpsWithoutFobChanged);
        SupportFrontState.CastHandler = CastFree;
        EnsureObjectiveListener();
    }

    // ARES on the host: flies as with OPS WITHOUT FOB on, whatever the cheat says, and costs nothing.
    private string CastFree(FactionHQ hq, WarOpsActionId action, GlobalPosition at)
    {
        byte side = SideOf(hq);
        if (!WarState.Available) return "No war in this mission. OPS strike its sectors.";
        if (side == 0) return "Only BDF and PALA run OPS.";
        bool cheat = SupportFrontState.OpsWithoutFob;
        SupportFrontState.SyncOpsWithoutFob(true);
        freeCast = true;
        try
        {
            ulong owner = side == WarState.LocalSide ? LocalOwner() : PlayerIdentity.None;
            return ExecuteActionServer(side, owner, action, 0, 0, 0, at.x, at.z, isAi: false).CausalSentence;
        }
        finally
        {
            freeCast = false;
            SupportFrontState.SyncOpsWithoutFob(cheat);
            dirtyFlag = true;   // the cast has just told every client that OPS need no FOB
        }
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
