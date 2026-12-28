using System;
using System.Collections.Generic;
using BepInEx.Logging;
using Mirage;
using Newtonsoft.Json.Linq;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain;
using BoscaliSummer.Features.Theater.Visuals;

namespace BoscaliSummer.Features.Theater.Runtime;

/// <summary>
/// The part of the war spine that runs the host's war tick (zone capture, AI generals, recon), sends snapshots and deltas
/// to clients, and takes orders from the command seat.
/// </summary>
[DefaultExecutionOrder(60)]
internal sealed partial class WarSpineService : MonoBehaviour, ISceneService, IWarCommandPort, IWarOpsHostPort
{
    internal static WarSpineService Active { get; private set; }

    private const float UpdateIntervalSeconds = 1.5f;
    private const float SideEconomyDeltaIntervalSeconds = 4.0f;
    private const float MinUnitSearchRadiusM = 2500f;
    private const int MaxTrackedSides = 16;
    private const int UnitSweepSliceBudget = 32;
    // How much of one frame the war tick may take before it waits for the next: 1 ms.
    private static readonly long TickBudget = System.Diagnostics.Stopwatch.Frequency / 1000;

    private readonly WarModel model = new WarModel();
    private readonly WarGeneralAi generalAi = new WarGeneralAi();
    private readonly WarCommandController commands = new WarCommandController();
    private readonly WarSupplyLogistics supplyLogistics = new WarSupplyLogistics();
    private Func<int, bool> isConvoyVehicle; // cached: the sweep passes it once per vehicle, every frame
    private readonly WarGeneralTransitService generalTransit = new WarGeneralTransitService();
    private readonly WarSideMap sideMap = new WarSideMap();
    private readonly Dictionary<int, Airbase> zoneAirbases = new Dictionary<int, Airbase>(16);
    private readonly Dictionary<int, List<Building>> zoneBuildings = new Dictionary<int, List<Building>>(16);
    private readonly Dictionary<byte, WarSeatSnapshot> remoteSeats = new Dictionary<byte, WarSeatSnapshot>(4);
    private readonly List<WarZoneDelta> zoneDeltas = new List<WarZoneDelta>(32);
    private readonly List<WarLinkDelta> linkDeltaScratch = new List<WarLinkDelta>(64);
    private readonly List<WarPoolSnapshot> poolScratch = new List<WarPoolSnapshot>(8);
    private readonly List<WarGroupDelta> groupDeltaScratch = new List<WarGroupDelta>(32);
    private readonly List<WarAirPackageDelta> airPackageDeltaScratch = new List<WarAirPackageDelta>(16);
    private readonly List<WarGeneralDelta> generalDeltaScratch = new List<WarGeneralDelta>(16);
    private readonly List<WarOffensiveDelta> offensiveDeltaScratch = new List<WarOffensiveDelta>(8);
    private readonly Dictionary<int, int> reconZoneCountScratch = new Dictionary<int, int>(32);
    private readonly Dictionary<int, float> reconZoneConfScratch = new Dictionary<int, float>(32);
    private readonly List<WarUnitInput> unitInputs = new List<WarUnitInput>(256);
    private List<WarUnitInput> stagingUnitInputs = new List<WarUnitInput>(256);
    private List<WarUnitInput> committedUnitInputs = new List<WarUnitInput>(256);
    private readonly List<int> clientClusterIdsScratch = new List<int>(256);

    private float[] zoneSidePower = Array.Empty<float>();
    private float[] stagingZoneSidePower = Array.Empty<float>();
    private float[] zoneSearchRadiusSq = Array.Empty<float>();
    private byte[] prevOwners = Array.Empty<byte>();
    private float[] prevStrengths = Array.Empty<float>();
    private float[] prevSupplies = Array.Empty<float>();
    private float[] prevHolds = Array.Empty<float>();
    private byte[] prevCandidates = Array.Empty<byte>();
    private float[] prevLinkFlows = Array.Empty<float>();
    private readonly Dictionary<int, (float X, float Z, float Readiness, float Heading, int Alive, bool Settled, byte Mask,
        WarGroupActivity Activity, float DestX, float DestZ)> prevGroups =
        new Dictionary<int, (float, float, float, float, int, bool, byte, WarGroupActivity, float, float)>(32);
    private readonly Dictionary<int, (WarAirPhase Phase, float X, float Z, float Heading, int Alive, byte Mask)> prevAirPackages =
        new Dictionary<int, (WarAirPhase, float, float, float, int, byte)>(16);
    private readonly Dictionary<int, (WarGeneralStatus Status, float X, float Z, float Eta, byte Mask)> prevGenerals = new Dictionary<int, (WarGeneralStatus, float, float, float, byte)>(16);
    private readonly Dictionary<int, (WarOffensivePhase Phase, float Progress, float BuildUp, WarAttackWait Wait, float Assembled)> prevOffensives =
        new Dictionary<int, (WarOffensivePhase, float, float, WarAttackWait, float)>(8);
    private readonly Dictionary<byte, (float Balance, float Income, float Spent)> prevPools = new Dictionary<byte, (float, float, float)>(8);

    private WarNet net;
    private WarRegimentSteerer steerer;
    private IWarAirDirector airDirector;
    private WarPlantService plantService;
    private WarStateAdapters adapters;
    private EventsSettings eventsSettings;
    private ManualLogSource logger;
    private float nextUpdate;
    private float lastTickTime;
    private float nextGraphTry;
    // The stage of the open war tick that runs next; 0 = no tick is open.
    private int tickStage;
    private float tickNow;
    private float tickDt;
    private Action<GroundVehicle, GlobalPosition> routeScheduler;
    private float nextSideEconomySyncAt;
    private bool sideEconomyForceSync;
    private int lastStructuralHash;
    private int lastBroadcastGraphId;
    // The revision clients hold after the last send: the base of the next delta, and the label on a joiner's snapshot.
    private int sentRevision;
    private bool baselineReady;
    private bool opsPending;
    private WarEffectSnapshot[] prevEffects = Array.Empty<WarEffectSnapshot>();
    private bool remoteSynced;
    private JObject pendingRestore;
    /// <summary>Counts applied save loads: whoever announces changes takes the loaded war as already seen.</summary>
    internal static int Restores { get; private set; }
    private int nextOpsEffectId = 900000;
    private int sweepCursor;
    private bool hasCommittedSweep;

    private readonly Dictionary<int, Building> frontHqUnits = new Dictionary<int, Building>(8);
    private readonly Dictionary<int, int> frontHqUnitToFront = new Dictionary<int, int>(8);
    private readonly Dictionary<int, (float Penalty, float Until)> zoneKillPenalties = new Dictionary<int, (float, float)>(16);
    private readonly HashSet<int> launchedAirAssaultIds = new HashSet<int>();
    private readonly HashSet<int> refusedAirAssaultIds = new HashSet<int>();
    private readonly Dictionary<int, string> urbanEffectSources = new Dictionary<int, string>(16);
    private readonly Dictionary<byte, FactionHQ> sideHqCache = new Dictionary<byte, FactionHQ>(8);
    private readonly byte[] intelSideScratch = new byte[MaxTrackedSides];
    private readonly FactionHQ[] intelHqScratch = new FactionHQ[MaxTrackedSides];
    private readonly int[] intelNavalPatrolScratch = new int[MaxTrackedSides];
    private readonly int[] intelNavalScreenScratch = new int[MaxTrackedSides];
    private readonly int[] intelFriendlyAirScratch = new int[MaxTrackedSides];
    private readonly int[] intelEnemyAirScratch = new int[MaxTrackedSides];
    private int prevSidesHash;
    private int prevContractsHash;
    private int prevWorldEventHash;
    private int prevFlaresHash;
    private int prevFrontMetaHash;
    private int prevGroupsStructHash;
    private int prevAirPackagesStructHash;
    private int prevAirDoctrinesHash;
    private int prevGeneralsStructHash;
    private int prevReconHash;
    private int prevAssetsIntelHash;
    private float[] prevLinkEntrench = Array.Empty<float>();
    private float[] prevLinkFront = Array.Empty<float>();

    /// <summary>Off (the vanilla+ default outside WarBox) the war is read-only: the model follows the battle and fills the
    /// OPS pools, but nothing it plans reaches the game: no steering, production, cash, spawns, AI OPS or command seat.</summary>
    internal static bool Living => MissionProfile.AllowsModule("living-war");

    internal bool HasGraph => model.HasGraph;
    internal WarModel Model => model;
    internal WarSupplyLogistics Supply => supplyLogistics;
    internal WarStateAdapters Adapters => adapters ??= new WarStateAdapters(this);
    internal EventsSettings EventSettings => eventsSettings;

    internal void SetAirDirector(IWarAirDirector director) => airDirector = director;
    internal void SetPlantService(WarPlantService service) => plantService = service;

    private void Awake()
    {
        Active = this;
        commands.BindAi(generalAi);
        generalAi.KnownEnemyPower = KnownEnemyPower;
        generalAi.Notify = TellSide;
        adapters ??= new WarStateAdapters(this);
    }

    internal void Configure(WarNet warNet, WarRegimentSteerer regimentSteerer, ManualLogSource log, EventsSettings evSettings = null)
    {
        net = warNet;
        steerer = regimentSteerer;
        routeScheduler = steerer != null ? steerer.ScheduleRoadRoute : null;
        logger = log;
        eventsSettings = evSettings;
        SyncEventConfig();
        adapters ??= new WarStateAdapters(this);
    }

    internal void SyncEventConfig()
    {
        if (eventsSettings == null)
        {
            model.EventConfig = WarEventDirectorConfig.Default;
            return;
        }
        model.EventConfig = new WarEventDirectorConfig
        {
            Enabled = eventsSettings.Enabled.Value && MissionProfile.AllowsModule("events"),
            SuperEventsEnabled = eventsSettings.SuperEventsEnabled.Value,
            EffectStrength = eventsSettings.EffectStrength.Value,
            GapMinSeconds = eventsSettings.RotationGapMinSeconds.Value,
            GapMaxSeconds = eventsSettings.RotationGapMaxSeconds.Value,
        };
    }

    internal string SideDisplayName(byte side)
    {
        if (side == 0) return "ALL THEATER";
        string name = FactionSideMap.NameOfSide(side);
        if (!FactionHelper.EmptyOrNoFactionOrNeutral(name))
            return name.ToUpperInvariant();
        return "SIDE " + side.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    public void ResetForScene()
    {
        seenFocusMasks.Clear();
        ResetFactories();
        model.Reset();
        generalAi.Reset();
        commands.Reset();
        supplyLogistics.Reset();
        generalTransit.Reset();
        if (airDirector != null && (airDirector is not UnityEngine.Object airObj || airObj != null))
            airDirector.ResetForScene();
        sideMap.Clear();
        zoneAirbases.Clear();
        zoneBuildings.Clear();
        remoteSeats.Clear();
        zoneDeltas.Clear();
        linkDeltaScratch.Clear();
        poolScratch.Clear();
        groupDeltaScratch.Clear();
        airPackageDeltaScratch.Clear();
        generalDeltaScratch.Clear();
        offensiveDeltaScratch.Clear();
        reconZoneCountScratch.Clear();
        reconZoneConfScratch.Clear();
        unitInputs.Clear();
        stagingUnitInputs.Clear();
        committedUnitInputs.Clear();
        clientClusterIdsScratch.Clear();
        prevGroups.Clear();
        prevAirPackages.Clear();
        prevGenerals.Clear();
        prevOffensives.Clear();
        prevPools.Clear();
        frontHqUnits.Clear();
        frontHqUnitToFront.Clear();
        zoneKillPenalties.Clear();
        launchedAirAssaultIds.Clear();
        refusedAirAssaultIds.Clear();
        sideHqCache.Clear();
        Array.Clear(intelHqScratch, 0, intelHqScratch.Length);
        prevSidesHash = prevContractsHash = prevWorldEventHash = prevFlaresHash = prevFrontMetaHash = 0;
        prevGroupsStructHash = prevAirPackagesStructHash = prevAirDoctrinesHash = prevGeneralsStructHash = prevReconHash = prevAssetsIntelHash = 0;
        if (adapters != null) adapters.Reset();
        sweepCursor = 0;
        hasCommittedSweep = false;
        nextUpdate = 0f;
        lastTickTime = 0f;
        nextGraphTry = 0f;
        tickStage = 0;
        nextSideEconomySyncAt = 0f;
        sideEconomyForceSync = false;
        lastStructuralHash = 0;
        lastBroadcastGraphId = 0;
        sentRevision = 0;
        baselineReady = opsPending = false;
        prevEffects = Array.Empty<WarEffectSnapshot>();
        remoteSynced = false;
        pendingRestore = null;
        nextOpsEffectId = 900000;
        GroundControlBridge.SetClusteredGroundUnitIds(null);
        if (steerer != null) steerer.ResetForScene();
        if (net != null) net.ResetForScene();
    }

    internal void TeardownReset()
    {
        if (!ReferenceEquals(Active, this)) return;
        ResetForScene();
        bool ownsCommand = ReferenceEquals(WarState.CommandSlot.Current, this);
        bool ownsOpsHost = ReferenceEquals(WarState.OpsHostSlot.Current, this);
        if (ownsCommand && ownsOpsHost)
            WarState.Unbind();
        else
        {
            if (ownsCommand) WarState.CommandSlot.Unbind();
            if (ownsOpsHost) WarState.UnbindWarOpsHost();
        }
        Active = null;
    }

    private void OnDestroy() => TeardownReset();

    internal byte SideOf(FactionHQ hq) => sideMap.SideOf(hq);

    internal WarGraphSnapshot ExportGraph() => model.ExportGraphSnapshot();

    /// <summary>A slim dynamic snapshot for one joiner, labelled with the revision the next delta builds on.</summary>
    internal WarModelSnapshot ExportJoinerSnapshot()
    {
        WarModelSnapshot snap = model.ExportSnapshot(includeStaticGraph: false);
        if (!baselineReady)
        {
            // The first remote player establishes the baseline after solo play. Later
            // joiners must never advance the revision used by existing clients.
            SnapshotBaseline(snap.Effects, Time.unscaledTime, updateSides: true);
            lastStructuralHash = ComputeStructuralHash();
        }
        snap.Revision = sentRevision;
        return snap;
    }

    internal WarSeatSnapshot[] ExportSeats()
    {
        var list = new List<WarSeatSnapshot>(4);
        for (byte s = 1; s < MaxTrackedSides; s++)
        {
            if (!HasSideZonesOrSeat(s)) continue;
            GeneralSeatState st = commands.GetOrCreateSeat(s);
            list.Add(new WarSeatSnapshot
            {
                Side = s,
                HasPlayerSeat = st.HasPlayerSeat,
                HolderPlayerId = st.HolderPlayerId,
                HolderName = st.HolderName,
                SeatLocked = st.SeatLocked,
            });
        }
        return list.Count > 0 ? list.ToArray() : Array.Empty<WarSeatSnapshot>();
    }

    internal int[] ExportIdleFactories()
    {
        if (idleFactories.Count == 0) return Array.Empty<int>();
        var ids = new int[idleFactories.Count];
        idleFactories.CopyTo(ids);
        Array.Sort(ids);
        return ids;
    }

    internal void ClearRemoteView()
    {
        if (GameAccess.IsServer()) return;
        remoteSynced = false;
        seenFocusMasks.Clear();
        sideMap.Clear();
        remoteSeats.Clear();
        idleFactories.Clear();
        model.Reset();
        GroundControlBridge.SetClusteredGroundUnitIds(null);
    }

    internal void ApplyRemoteGraph(WarGraphSnapshot graph)
    {
        if (GameAccess.IsServer() || graph == null) return;
        model.ApplyGraphSnapshot(graph);
    }

    internal bool ApplyRemoteSnapshot(WarModelSnapshot snapshot, WarSeatSnapshot[] seats, int[] idle)
    {
        if (GameAccess.IsServer() || snapshot == null) return false;
        if (snapshot.GraphId != 0 && (!model.HasGraph || model.GraphId != snapshot.GraphId))
            return false;
        model.LocalViewerSide = GetLocalSide();
        model.ApplySnapshot(snapshot);
        idleFactories.Clear();
        if (idle != null) idleFactories.UnionWith(idle);
        remoteSeats.Clear();
        if (seats != null) for (int i = 0; i < seats.Length; i++) if (seats[i].Side != 0) remoteSeats[seats[i].Side] = seats[i];
        remoteSynced = model.HasGraph;
        SyncClientGroundClustering();
        adapters?.NotifyEventTick();
        PostFocusNews();
        return true;
    }

    private void SyncClientGroundClustering()
    {
        clientClusterIdsScratch.Clear();
        IReadOnlyList<BattleGroup> groups = model.Groups;
        for (int i = 0; i < groups.Count; i++)
        {
            int[] ids = groups[i].UnitIds;
            if (ids == null) continue;
            for (int k = 0; k < ids.Length; k++)
                if (ids[k] > 0) clientClusterIdsScratch.Add(ids[k]);
        }
        GroundControlBridge.SetClusteredGroundUnitIds(clientClusterIdsScratch);
    }

    private readonly Dictionary<byte, ulong> seenFocusMasks = new Dictionary<byte, ulong>(4);

    // A completed focus goes out as news: on the host as the spine completes it, on clients as the snapshot brings it.
    private void PostFocusNews()
    {
        foreach (KeyValuePair<byte, WarSideState> kv in model.SideStates)
        {
            ulong mask = kv.Value.Focus.CompletedMask;
            bool known = seenFocusMasks.TryGetValue(kv.Key, out ulong seen);
            seenFocusMasks[kv.Key] = mask;
            ulong added = mask & ~seen;
            // First sight, a reset, or several at once (a loaded save, a late join): take the mask silently.
            if (!known || (mask & seen) != seen || added == 0UL || (added & (added - 1UL)) != 0UL) continue;
            WarFocusNodeDef[] nodes = WarFocusTree.GetNodesForSide(kv.Key);
            for (int i = 0; i < nodes.Length; i++)
                if (WarFocusTree.IsCompleted(added, nodes[i].Id))
                    PoliticsWire.Post(SideDisplayName(kv.Key) + " completes national focus: " + nodes[i].Title + ".");
        }
    }

    internal bool ApplyRemoteDelta(WarModelDelta delta)
    {
        if (GameAccess.IsServer() || delta == null || !model.HasGraph) return false;
        if (delta.GraphId != 0 && delta.GraphId != model.GraphId) return false;
        model.LocalViewerSide = GetLocalSide();
        if (!model.ApplyDelta(delta)) return false;
        if (delta.GroupsChanged) SyncClientGroundClustering();
        adapters?.NotifyEventTick();
        PostFocusNews();
        return true;
    }

    internal WarOrderResult ApplyNetworkOrder(ulong senderId, string senderName, bool senderIsHost, WarOrderMessage msg)
    {
        if (!GameAccess.IsServer() || !model.HasGraph) return new WarOrderResult(false, "Theater not active");
        if (msg.Side == 0 || senderId == PlayerIdentity.None || senderId == PlayerIdentity.Reserved)
            return new WarOrderResult(false, "Join a faction first");
        var action = (WarOrderAction)msg.Action;
        WarOrderResult result;
        model.BeginBatch();
        try
        {
            result = action switch
            {
                WarOrderAction.TakeSeat => commands.TakeSeat(msg.Side, senderId, senderName, generalAi, senderIsHost),
                WarOrderAction.ReleaseSeat => commands.ReleaseSeat(msg.Side, senderId, senderIsHost, generalAi),
                WarOrderAction.AppointSeat => AppointSeatHost(msg.Side, msg.TargetPlayerId, senderIsHost),
                WarOrderAction.LockSeat => commands.SetSeatLocked(msg.Side, senderId, senderIsHost, msg.Flag),
                WarOrderAction.ExecuteOrder => msg.Verb <= (byte)WarVerbKind.Directive && msg.Posture <= (byte)WarPosture.Breakthrough &&
                    msg.Aggressiveness <= (byte)WarAggressiveness.Rush && msg.Directive.IsValid
                    ? ExecuteOrderHost(senderId, false, new WarOrder
                    {
                        Side = msg.Side, Verb = (WarVerbKind)msg.Verb, FrontId = msg.FrontId, ZoneId = msg.ZoneId, RegimentId = msg.RegimentId,
                        TargetFrontId = msg.TargetFrontId, Posture = (WarPosture)msg.Posture, Aggressiveness = (WarAggressiveness)msg.Aggressiveness, IsAirAssault = msg.IsAirAssault,
                        Directive = msg.Directive, GroupIds = msg.GroupIds,
                    })
                    : new WarOrderResult(false, "Invalid order parameters"),
                WarOrderAction.SetDoctrine => commands.SetDoctrine(model, msg.Side, senderId, false, (WarDoctrine)msg.Doctrine),
                WarOrderAction.AcceptContract => commands.AcceptContract(model, msg.Side, msg.ContractId, senderId, senderName),
                WarOrderAction.CancelContract => commands.CancelContract(model, msg.Side, msg.ContractId, senderId, senderIsHost),
                WarOrderAction.AdjustProduction => commands.AdjustProduction(model, msg.Side, senderId, msg.ProductKey,
                    msg.ExpectedCount, msg.FactoryChange, AdjustProductionHost),
                WarOrderAction.SetCategoryAllocation => msg.Category <= (byte)WarProductionCategory.SamSupport &&
                    (msg.FactoryChange == -1 || msg.FactoryChange == 1)
                    ? commands.AdjustCategoryAllocation(model, msg.Side, senderId, false, (WarProductionCategory)msg.Category, msg.FactoryChange)
                    : new WarOrderResult(false, "Invalid category allocation"),
                WarOrderAction.StartFocus => msg.FocusId >= 1 && msg.FocusId <= WarFocusTree.FocusCountPerSide
                    ? commands.StartFocus(model, msg.Side, senderId, false, msg.FocusId)
                    : new WarOrderResult(false, "Invalid focus selection"),
                WarOrderAction.DeployGroup => commands.DeployGroup(
                    model, msg.Side, senderId, false, (WarGroupTemplate)msg.Template, msg.ZoneId, msg.FrontId, msg.Flag, DeployGroupHost),
                WarOrderAction.CommandGroup => CommandGroupsHost(
                    msg.Side, senderId, false, msg.GroupIds,
                    msg.Mission == WarNet.KeepOwn ? null : (WarGroupMission)msg.Mission, msg.ZoneId,
                    msg.Stance == WarNet.KeepOwn ? null : (WarGroupStance)msg.Stance),
                WarOrderAction.RejoinFront => commands.RejoinFront(model, msg.Side, senderId, false, msg.BrigadeId),
                WarOrderAction.AssignGeneral => AssignGeneralHost(
                    msg.Side, senderId, false, msg.GeneralId, (WarGeneralAttachmentKind)msg.AttachmentKind, msg.AttachmentTargetId),
                WarOrderAction.DrawFrontLine => commands.DrawFrontLine(
                    model, msg.Side, senderId, false, msg.FrontId, msg.Flag, msg.ControlPoints),
                WarOrderAction.DeleteFrontLine => commands.DeleteFrontLine(model, msg.Side, senderId, false, msg.FrontId, generalAi),
                WarOrderAction.FortifyZone => FortifyZoneHost(msg.Side, senderId, false, msg.ZoneId),
                WarOrderAction.LaunchAirPackage => LaunchAirPackageHost(
                    msg.Side, senderId, false, (WarAirPackageKind)msg.AirPackageKind, msg.FrontId, msg.ZoneId, msg.BaseZoneId, (WarFormationSize)msg.FormationSize),
                WarOrderAction.SetAirDoctrine => commands.SetAirDoctrine(
                    model, msg.Side, senderId, false, (WarAirPriority)msg.AirPriority, (WarFormationSize)msg.FormationSize, SetAirDoctrineHost),
                WarOrderAction.ApplyEconomyPreset => commands.ApplyEconomyPreset(
                    model, msg.Side, senderId, false, (WarEconomyPreset)msg.EconomyPreset),
                _ => new WarOrderResult(false, "Unknown order action"),
            };
            if (result.Accepted)
            {
                if (action == WarOrderAction.SetCategoryAllocation || action == WarOrderAction.StartFocus ||
                    action == WarOrderAction.SetDoctrine || action == WarOrderAction.ApplyEconomyPreset)
                    sideEconomyForceSync = true;
                SyncGroupSteering();
            }
        }
        finally
        {
            model.EndBatch();
        }
        return result;
    }

    /// <summary>Host: a notice for the joined players whose war side <paramref name="to"/> accepts.</summary>
    internal static void NotifyPeers(Func<byte, bool> to, HudTone tone, string title, string detail = null, string channel = "theater")
    {
        if (Active != null && Active.net != null) Active.net.SendNotice(to, tone, title, detail, channel);
    }

    /// <summary>Host: a notice for one joined player, the pilot it is about.</summary>
    internal static void NotifyPilot(Player pilot, HudTone tone, string title, string detail = null, string channel = "theater")
    {
        if (Active != null && Active.net != null) Active.net.SendNotice(pilot, tone, title, detail, channel);
    }

    internal void ApplyRemoteNotice(HudTone tone, string channel, string title, string detail)
    {
        if (string.IsNullOrEmpty(title)) return;
        if (channel == "theater") WarState.RecordCausalFeedback(title, model.GameTime);
        if (string.IsNullOrEmpty(detail)) detail = null;
        if (HudBus.Bound) HudBus.Notice(channel, tone, title, detail);
        else if (!Application.isBatchMode && SceneSingleton<AircraftActionsReport>.i != null)
            SceneSingleton<AircraftActionsReport>.i.ReportText(detail == null ? title : title + " · " + detail, 5f);
    }

    internal void ApplyRemoteOrderReply(bool accepted, string causalSentence)
    {
        if (GameAccess.IsServer() || string.IsNullOrEmpty(causalSentence)) return;
        WarState.RecordCausalFeedback(causalSentence, model.GameTime);
        if (accepted) PlayDuringFeedback();
        if (HudBus.Bound) HudBus.Notice("theater", accepted ? HudTone.Info : HudTone.Caution, causalSentence, null);
    }

    internal JToken CaptureSaveStub()
    {
        if (!model.HasGraph) return null;
        var zones = new JArray();
        for (int i = 0; i < model.Zones.Count; i++)
        {
            Zone z = model.Zones[i];
            zones.Add(new JObject { ["id"] = z.Id, ["name"] = z.Name, ["owner"] = z.Owner, ["strength"] = z.Strength, ["supply"] = z.Supply });
        }
        var sidesArr = new JArray();
        foreach (KeyValuePair<byte, WarSideState> kv in model.SideStates)
            sidesArr.Add(new JObject { ["side"] = kv.Key, ["morale"] = kv.Value.Morale, ["doctrine"] = (int)kv.Value.Doctrine });
        var linksArr = new JArray();
        for (int i = 0; i < model.Links.Count; i++)
            if (model.Links[i].EntrenchProgress > 0.01f) linksArr.Add(new JObject { ["id"] = model.Links[i].Id, ["entrench"] = model.Links[i].EntrenchProgress });
        var directives = new JArray();
        for (int i = 0; i < model.Fronts.Count; i++)
        {
            Front f = model.Fronts[i];
            if (f.LinkIds.Length == 0 || !model.TryGetZone(f.HqZoneId, out Zone hq)) continue;
            WarDirective d = f.Directive;
            directives.Add(new JObject
            {
                ["side"] = f.Side, ["hq"] = hq.Id, ["hqName"] = hq.Name, ["link"] = f.LinkIds[0],
                ["intent"] = (int)d.Intent, ["priority"] = (int)d.Priority, ["support"] = (int)d.Support,
                ["objective"] = d.ObjectiveId, ["airAssault"] = d.AirAssault, ["tempo"] = (int)f.Aggressiveness, ["posture"] = (int)f.Posture,
                ["objectiveName"] = model.TryGetZone(d.ObjectiveId, out Zone objective) ? objective.Name : string.Empty,
            });
        }
        byte local = GetLocalSide();
        return new JObject
        {
            ["revision"] = model.Revision, ["gameTime"] = model.GameTime,
            // Saves are single player: a seat held on the local side is the player's own.
            ["seat"] = local != 0 && commands.GetOrCreateSeat(local).HasPlayerSeat ? local : (byte)0,
            ["zones"] = zones, ["sides"] = sidesArr, ["links"] = linksArr, ["directives"] = directives,
            ["idleFactories"] = JArray.FromObject(ExportIdleFactories()),
            ["pools"] = SavePools(),
            ["categoryFocus"] = SaveCategoryAndFocus(),
            ["drawnFronts"] = SaveDrawnFronts(),
            ["generals"] = SaveGenerals(),
            ["groups"] = SaveBattleGroups(),
            ["airDoctrines"] = SaveAirDoctrines(),
            ["contracts"] = SaveContracts(),
            ["plants"] = plantService != null ? plantService.CaptureSave() : null,
        };
    }

    internal void RestoreSaveStub(JToken token)
    {
        if (!(token is JObject obj)) return;
        if (!model.HasGraph) { pendingRestore = obj; return; }
        // A tick spread over frames holds the model batch open: the map would take the war from before the load as seen.
        if (tickStage != 0) RunTick(long.MaxValue);
        ApplySaveStub(obj);
    }

    private void Update()
    {
        if (!MissionManager.IsRunning || !GameAccess.IsServer()) return;
        // The war runs on game time: it stops in pause and never gets ahead of the vehicles when the game falls behind.
        float now = Time.time;
        if (!model.HasGraph)
        {
            // Real time: the war room also opens in a mission that starts paused.
            if (Time.unscaledTime < nextGraphTry) return;
            nextGraphTry = Time.unscaledTime + UpdateIntervalSeconds;
            nextUpdate = now + UpdateIntervalSeconds; lastTickTime = now;
            TryInitializeGraph(now);
            return;
        }
        StepUnitSweepSlice(UnitSweepSliceBudget);
        StepSpawnQueue();
        generalTransit.TickActiveHelos();
        if (tickStage == 0 && now >= nextUpdate)
        {
            float dt = lastTickTime > 0f ? Math.Clamp(now - lastTickTime, 0.1f, 5f) : UpdateIntervalSeconds;
            nextUpdate = now + UpdateIntervalSeconds;
            lastTickTime = now;
            BeginTick(now, dt);
        }
        if (tickStage != 0) RunTick(TickBudget);
        if (opsPending) PublishChanges(Time.unscaledTime);
    }

    private void StepUnitSweepSlice(int budget)
    {
        IReadOnlyList<Zone> zones = model.Zones; int zoneCount = zones.Count;
        if (zoneCount == 0) return;
        EnsureZoneBuffers(zoneCount);
        List<Unit> all = UnitRegistry.allUnits; int total = all != null ? all.Count : 0;
        if (total == 0)
        {
            Array.Clear(zoneSidePower, 0, zoneCount * MaxTrackedSides); Array.Clear(stagingZoneSidePower, 0, zoneCount * MaxTrackedSides);
            committedUnitInputs.Clear(); stagingUnitInputs.Clear(); sweepCursor = 0; hasCommittedSweep = true;
            return;
        }
        int end = Math.Min(total, sweepCursor + budget);
        for (int u = sweepCursor; u < end; u++)
        {
            Unit unit = all[u];
            if (unit == null || unit.disabled || unit.NetworkHQ == null) continue;
            float power = EvaluateUnitPower(unit);
            if (power > 0f)
            {
                byte side = sideMap.SideOf(unit.NetworkHQ);
                if (side != 0 && side < MaxTrackedSides)
                {
                    GlobalPosition pos = unit.GlobalPosition();
                    if (float.IsFinite(pos.x) && float.IsFinite(pos.z))
                        for (int zi = 0; zi < zoneCount; zi++)
                        {
                            Zone z = zones[zi]; float dx = pos.x - z.X, dz = pos.z - z.Z;
                            if (unit is Building && side != z.Owner) continue; // buildings defend, they never take
                            if (dx * dx + dz * dz <= zoneSearchRadiusSq[zi]) stagingZoneSidePower[zi * MaxTrackedSides + side] += power;
                        }
                }
            }
            if (steerer != null && unit is GroundVehicle gv) steerer.CollectSlicedVehicle(gv, sideMap, stagingUnitInputs, isConvoyVehicle ??= supplyLogistics.IsConvoyVehicle);
        }
        sweepCursor = end;
        if (sweepCursor >= total)
        {
            Array.Copy(stagingZoneSidePower, zoneSidePower, zoneCount * MaxTrackedSides);
            Array.Clear(stagingZoneSidePower, 0, zoneCount * MaxTrackedSides);
            var prevCommitted = committedUnitInputs; committedUnitInputs = stagingUnitInputs; stagingUnitInputs = prevCommitted; stagingUnitInputs.Clear();
            sweepCursor = 0; hasCommittedSweep = true;
        }
    }

    private void TryInitializeGraph(float now)
    {
        if (!WarGraphBuilder.TryBuild(sideMap, out WarGraphBuilder.BuiltGraph built)) return;
        zoneAirbases.Clear(); foreach (KeyValuePair<int, Airbase> kvp in built.ZoneAirbases) zoneAirbases[kvp.Key] = kvp.Value;
        zoneBuildings.Clear(); foreach (KeyValuePair<int, List<Building>> kvp in built.ZoneBuildings) zoneBuildings[kvp.Key] = kvp.Value;
        model.SetGraph(built.Zones, built.Links, CurrentMissionTime());
        EnsureZoneBuffers(model.Zones.Count);
        IReadOnlyList<Unit> sharedUnits = UnitRegistry.allUnits;
        model.BeginBatch();
        try
        {
            EvaluateZones(0f, applyCaptureHysteresis: false, sharedUnits);
            model.FlushFrontRebuildIfNeeded();
            if (pendingRestore != null) { ApplySaveStub(pendingRestore); pendingRestore = null; }
            if (steerer != null) steerer.CollectUnitInputs(sideMap, unitInputs, supplyLogistics.IsConvoyVehicle); else unitInputs.Clear();
            committedUnitInputs.Clear(); committedUnitInputs.AddRange(unitInputs); hasCommittedSweep = true; sweepCursor = 0;
            model.LocalViewerSide = GetLocalSide();
            bool living = Living;
            commands.SeatsClosed = !living;
            // Adopt the vehicles on the map first: a general who sees no groups plans an attack without any.
            if (living) TickGroupLifecycle(now, sharedUnits);
            generalAi.Tick(model, unitInputs, 0f, applyDomainCombat: false, living: living);
            TickFactories(0f, now, sharedUnits);
            SyncSideMoraleEffects();
            // Faction traits are in force from the first minute, not from the first completed focus.
            foreach (KeyValuePair<byte, WarSideState> kv in model.SideStates) WarFocusTree.SyncFocusEffects(model, kv.Key, kv.Value.Focus.CompletedMask);
            if (living) generalTransit.Tick(model, FindHqForSide, IsPrimevaFaction, now, routeScheduler);
            if (plantService != null) plantService.ConsumeSharedSweep(sharedUnits);
            if (airDirector != null && living) airDirector.Tick(model, model.GameTime, sideMap, sharedUnits);
            SyncTrenchDirectives();
            ApplyUrbanSiegeEffects();
            UpdateRecon();
            UpdateAssetsIntel(sharedUnits);
            SyncGroupSteering();
        }
        finally
        {
            model.EndBatch();
        }
        PublishChanges(Time.unscaledTime, forceSnapshot: true);
        logger?.LogInfo($"[War] Graph ready: {model.Zones.Count} zones, {model.Links.Count} links, {model.FrontLines.Count} front(s), {model.Groups.Count} group(s), {model.Generals.Count} general(s).");
    }

    /// <summary>A whole war tick at once. The sim hooks call it by name and read the result right after.</summary>
    private void StepServer(float now, float dt)
    {
        if (tickStage != 0) RunTick(long.MaxValue);
        BeginTick(now, dt);
        RunTick(long.MaxValue);
    }

    // The model batch stays open from the first stage to the last, so a tick that is spread over frames
    // still shows the map, the panel and the clients one step of the war, not fifteen.
    private void BeginTick(float now, float dt)
    {
        tickNow = now;
        tickDt = dt;
        tickStage = 1;
        model.BeginBatch();
    }

    private void RunTick(long budget)
    {
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        // The stage counts up before it runs: one that throws is skipped, not repeated every frame.
        do RunTickStage(tickStage++);
        while (tickStage != 0 && System.Diagnostics.Stopwatch.GetTimestamp() - start < budget);
    }

    private void RunTickStage(int stage)
    {
        IReadOnlyList<Unit> units = UnitRegistry.allUnits;
        bool living = Living;
        switch (stage)
        {
            case 1:
                sideHqCache.Clear();
                model.LocalViewerSide = GetLocalSide();
                model.SetGameTime(CurrentMissionTime());
                PostFocusNews();
                ReleaseVacantSeats();
                EvaluateZones(tickDt, applyCaptureHysteresis: true, units);
                break;
            case 2:
                model.UpdateHeldLines();
                model.FlushFrontRebuildIfNeeded();
                break;
            case 3:
                commands.SeatsClosed = !living;
                if (living) supplyLogistics.Tick(model, sideMap, tickNow, PayAcceptedContract, routeScheduler);
                break;
            case 4:
                if (steerer == null) unitInputs.Clear();
                SyncEventConfig();
                generalAi.Tick(model, steerer != null ? committedUnitInputs : unitInputs, tickDt, applyDomainCombat: false, living: living);
                SettleLapsedContracts();
                break;
            case 5:
                TickFactories(tickDt, tickNow, units);
                break;
            case 6:
                if (living) TickGroupLifecycle(tickNow, units);
                break;
            case 7:
                if (living) generalTransit.Tick(model, FindHqForSide, IsPrimevaFaction, tickNow, routeScheduler);
                break;
            case 8:
                if (plantService != null) plantService.ConsumeSharedSweep(units);
                break;
            case 9:
                if (airDirector != null && living) airDirector.Tick(model, model.GameTime, sideMap, units);
                break;
            case 10:
                SyncTrenchDirectives();
                break;
            case 11:
                ApplyUrbanSiegeEffects();
                break;
            case 12:
                TriggerAirAssaultWaves();
                SyncNavalObjectives();
                break;
            case 13:
                UpdateRecon();
                break;
            case 14:
                UpdateAssetsIntel(units);
                break;
            case 15:
                SyncGroupSteering();
                break;
            default:
                tickStage = 0;
                model.EndBatch();
                adapters?.NotifyEventTick();
                PublishChanges(Time.unscaledTime);
                break;
        }
    }

    /// <summary>Sends clients what changed since the last send: static graph once per GraphId, slim snapshot on structural change, else compact delta.</summary>
    internal void PublishChanges(float now, bool forceSnapshot = false)
    {
        opsPending = false;
        // An order or an OPS effect that lands between two stages gets its own revision: nobody waits for the tick to end.
        if (tickStage != 0) { model.EndBatch(); model.BeginBatch(); }
        if (net == null || !net.HasRemotePlayers())
        {
            baselineReady = false;
            return;
        }
        if (model.GraphId != 0 && model.GraphId != lastBroadcastGraphId)
        {
            net.BroadcastGraph(model.ExportGraphSnapshot());
            lastBroadcastGraphId = model.GraphId;
            forceSnapshot = true;
        }

        int structuralHash = ComputeStructuralHash();
        if (forceSnapshot || !baselineReady || structuralHash != lastStructuralHash)
        {
            WarModelSnapshot snapshot = model.ExportSnapshot(includeStaticGraph: false);
            lastStructuralHash = structuralHash;
            SnapshotBaseline(snapshot.Effects, now, updateSides: true);
            net.BroadcastSnapshot(snapshot);
            return;
        }
        WarModelDelta delta = BuildZoneDelta(sentRevision, model.Revision, model.GameTime, now);
        if (model.Revision == sentRevision && delta.IsEmpty) return;
        SnapshotBaseline(delta.EffectsChanged ? delta.Effects : prevEffects, now, updateSides: delta.SidesChanged);
        net.BroadcastDelta(delta);
    }

    private void SyncGroupSteering()
    {
        if (steerer != null) steerer.SyncGroups(model);
    }

    private void EvaluateZones(float dt, bool applyCaptureHysteresis, IReadOnlyList<Unit> sharedUnits)
    {
        IReadOnlyList<Zone> zones = model.Zones;
        int zoneCount = zones.Count;
        if (zoneCount == 0) return;

        EnsureZoneBuffers(zoneCount);
        if (!hasCommittedSweep)
        {
            Array.Clear(zoneSidePower, 0, zoneCount * MaxTrackedSides);
        }

        // Sync live Airbase ownership directly (game airbases stay authoritative over capture state).
        for (int i = 0; i < zoneCount; i++)
        {
            Zone z = zones[i];
            if (z.Kind == WarZoneKind.Airbase &&
                zoneAirbases.TryGetValue(z.Id, out Airbase airbase) &&
                airbase != null && !airbase.UnitDestroyed())
            {
                byte prevOwner = z.Owner;
                byte realOwner = sideMap.SideOf(airbase.CurrentHQ);
                if (realOwner != prevOwner)
                {
                    if (model.SetZoneOwner(z.Id, realOwner) && applyCaptureHysteresis)
                        OnZoneCaptured(z, prevOwner, realOwner);
                }
            }
            else if (!applyCaptureHysteresis &&
                z.Kind != WarZoneKind.Airbase &&
                zoneBuildings.TryGetValue(z.Id, out List<Building> buildings) &&
                buildings != null)
            {
                byte buildingOwner = DominantLivingBuildingOwner(buildings);
                if (buildingOwner != 0 && buildingOwner != z.Owner)
                    model.SetZoneOwner(z.Id, buildingOwner);
            }
        }

        if (!hasCommittedSweep)
        {
            IReadOnlyList<Unit> all = sharedUnits ?? UnitRegistry.allUnits;
            if (all != null)
            {
                int count = all.Count;
                for (int u = 0; u < count; u++)
                {
                    Unit unit = all[u];
                    if (unit == null || unit.disabled || unit.NetworkHQ == null) continue;
                    float power = EvaluateUnitPower(unit);
                    if (power <= 0f) continue;

                    byte side = sideMap.SideOf(unit.NetworkHQ);
                    if (side == 0 || side >= MaxTrackedSides) continue;

                    GlobalPosition pos = unit.GlobalPosition();
                    if (!float.IsFinite(pos.x) || !float.IsFinite(pos.z)) continue;

                    for (int zi = 0; zi < zoneCount; zi++)
                    {
                        Zone z = zones[zi];
                        if (unit is Building && side != z.Owner) continue; // buildings defend, they never take
                        float dx = pos.x - z.X;
                        float dz = pos.z - z.Z;
                        if (dx * dx + dz * dz <= zoneSearchRadiusSq[zi])
                            zoneSidePower[zi * MaxTrackedSides + side] += power;
                    }
                }
            }
        }

        for (int zi = 0; zi < zoneCount; zi++)
        {
            Zone z = zones[zi];
            int row = zi * MaxTrackedSides;
            float friendlyPower = z.Owner != 0 && z.Owner < MaxTrackedSides ? zoneSidePower[row + z.Owner] : 0f;

            byte topContenderSide = 0;
            float topContenderPower = 0f;
            for (int s = 1; s < MaxTrackedSides; s++)
            {
                if (s == z.Owner) continue;
                float p = zoneSidePower[row + s];
                if (p > topContenderPower)
                {
                    topContenderPower = p;
                    topContenderSide = (byte)s;
                }
            }

            float nextStrength;
            if (z.Owner == 0)
            {
                nextStrength = Zone.Clamp01(0.25f - 0.15f * (topContenderPower / (topContenderPower + 12f)));
            }
            else
            {
                float fNorm = friendlyPower / (friendlyPower + 12f);
                float cNorm = topContenderPower / (topContenderPower + 12f);
                nextStrength = Zone.Clamp01(0.25f + 0.75f * fNorm - 0.30f * cNorm);
            }

            if (applyCaptureHysteresis && z.Owner != 0 && z.Supply <= WarSupplyLogic.CutOffSupplyThreshold)
                nextStrength = MathF.Min(nextStrength, z.Strength);

            if (zoneKillPenalties.TryGetValue(z.Id, out (float Penalty, float Until) kp))
            {
                if (model.GameTime < kp.Until)
                    nextStrength = MathF.Max(0.05f, nextStrength - kp.Penalty);
                else
                    zoneKillPenalties.Remove(z.Id);
            }

            nextStrength = model.EvaluateStat(WarEffectTargetKind.Zone, z.Id, "strength", nextStrength, out bool strengthFrozen);
            nextStrength = strengthFrozen ? z.Strength : (z.Owner != 0 ? Math.Clamp(nextStrength, 0.05f, 1f) : Zone.Clamp01(nextStrength));

            model.UpdateZoneMetrics(z.Id, nextStrength, z.Supply);

            if (applyCaptureHysteresis && z.Kind != WarZoneKind.Airbase)
            {
                byte prevOwner = z.Owner;
                byte contender = ZoneCaptureRules.HasCaptureLead(topContenderPower, friendlyPower) ? topContenderSide : (byte)0;
                if (model.StepZoneCapture(z.Id, contender, 1f, 0f, dt))
                    OnZoneCaptured(z, prevOwner, z.Owner);
            }
        }
    }

    private byte DominantLivingBuildingOwner(List<Building> buildings)
    {
        for (int i = 0; i < buildings.Count; i++)
        {
            Building b = buildings[i];
            if (b != null && !b.disabled && b.NetworkHQ != null)
            {
                byte side = sideMap.SideOf(b.NetworkHQ);
                if (side != 0) return side;
            }
        }
        return 0;
    }

    private static float EvaluateUnitPower(Unit unit)
    {
        if (unit is GroundVehicle)
            return Math.Max(1f, unit.CaptureStrength + 1f) * UnitHealthRatio(unit);

        if (unit is Building)
            return (unit.definition is BuildingDefinition bd && bd.buildingType == BuildingType.DEF ? 2.5f : 1.0f) * UnitHealthRatio(unit);
        return unit is Ship ? 3f * UnitHealthRatio(unit) : 0f;
    }

    private static float UnitHealthRatio(Unit unit)
    {
        var parts = unit.damageables;
        if (parts == null || parts.Count == 0) return 1f;
        float sum = 0f; int counted = 0;
        for (int i = 0; i < parts.Count; i++)
        {
            if (parts[i].Removed) { counted++; continue; }
            if (parts[i].Damageable is UnitPart part && part != null) { sum += Math.Clamp(part.hitPoints / 100f, 0f, 1f); counted++; }
        }
        return counted > 0 ? Math.Max(0.1f, sum / counted) : 1f;
    }

    private void EnsureZoneBuffers(int zoneCount)
    {
        int requiredPower = zoneCount * MaxTrackedSides;
        if (zoneSidePower.Length < requiredPower) { zoneSidePower = new float[requiredPower]; stagingZoneSidePower = new float[requiredPower]; }
        if (zoneSearchRadiusSq.Length < zoneCount) zoneSearchRadiusSq = new float[zoneCount];
        IReadOnlyList<Zone> zones = model.Zones;
        for (int i = 0; i < zoneCount; i++) { float r = Math.Max(zones[i].RadiusM, MinUnitSearchRadiusM); zoneSearchRadiusSq[i] = r * r; }
        if (prevOwners.Length < zoneCount)
        { prevOwners = new byte[zoneCount]; prevStrengths = new float[zoneCount]; prevSupplies = new float[zoneCount]; prevHolds = new float[zoneCount]; prevCandidates = new byte[zoneCount]; }
    }

    private void SnapshotBaseline(WarEffectSnapshot[] effects, float now, bool updateSides)
    {
        baselineReady = true;
        prevEffects = effects;
        sentRevision = model.Revision;
        IReadOnlyList<Zone> zones = model.Zones; EnsureZoneBuffers(zones.Count);
        for (int i = 0; i < zones.Count; i++)
        { Zone z = zones[i]; prevOwners[i] = z.Owner; prevStrengths[i] = z.Strength; prevSupplies[i] = z.Supply; prevHolds[i] = z.CaptureHoldSeconds; prevCandidates[i] = z.CandidateOwner; }
        IReadOnlyList<Link> links = model.Links;
        if (prevLinkFlows.Length < links.Count)
        {
            prevLinkFlows = new float[links.Count];
            prevLinkEntrench = new float[links.Count];
            prevLinkFront = new float[links.Count];
        }
        for (int i = 0; i < links.Count; i++)
        {
            prevLinkFlows[i] = links[i].SupplyFlow;
            prevLinkEntrench[i] = links[i].EntrenchProgress;
            prevLinkFront[i] = links[i].CommittedFrontRatio;
        }
        if (updateSides)
        {
            prevSidesHash = ComputeSidesHash();
            sideEconomyForceSync = false;
            nextSideEconomySyncAt = now + SideEconomyDeltaIntervalSeconds;
        }
        prevContractsHash = ComputeContractsHash(); prevWorldEventHash = ComputeWorldEventHash();
        prevFlaresHash = ComputeFlaresHash(); prevFrontMetaHash = ComputeFrontMetaHash();
        prevGroupsStructHash = ComputeGroupsStructHash(); prevAirPackagesStructHash = ComputeAirPackagesStructHash();
        prevAirDoctrinesHash = ComputeAirDoctrinesHash(); prevGeneralsStructHash = ComputeGeneralsStructHash();
        prevReconHash = ComputeReconHash(); prevAssetsIntelHash = ComputeAssetsIntelHash();
        prevPools.Clear(); foreach (KeyValuePair<byte, Pool> kvp in model.Pools) prevPools[kvp.Key] = (kvp.Value.Balance, kvp.Value.IncomePerMin, kvp.Value.SpentTotal);
        prevGroups.Clear();
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            prevGroups[g.Id] = (g.X, g.Z, g.Readiness, g.HeadingDeg, g.AliveCount, g.IsSettledHold, g.SpottedByMask,
                g.Activity, g.DestX, g.DestZ);
        }
        prevAirPackages.Clear();
        for (int i = 0; i < model.AirPackages.Count; i++)
        {
            WarAirPackage p = model.AirPackages[i];
            prevAirPackages[p.Id] = (p.Phase, p.X, p.Z, p.HeadingDeg, p.AliveCount, p.SpottedByMask);
        }
        prevGenerals.Clear(); for (int i = 0; i < model.Generals.Count; i++) { WarGeneral g = model.Generals[i]; prevGenerals[g.Id] = (g.Status, g.X, g.Z, g.TransitEtaS, g.SpottedByMask); }
        prevOffensives.Clear(); for (int i = 0; i < model.Offensives.Count; i++) { Offensive o = model.Offensives[i]; prevOffensives[o.Id] = (o.Phase, o.Progress, o.BuildUpRemainingS, o.Wait, o.Assembled); }
    }

    private WarModelDelta BuildZoneDelta(int baseRevision, int newRevision, float gameTime, float now)
    {
        IReadOnlyList<Zone> zones = model.Zones; zoneDeltas.Clear(); bool ownerChanged = false;
        for (int i = 0; i < zones.Count; i++)
        {
            Zone z = zones[i];
            if (z.Owner == prevOwners[i] && MathF.Abs(z.Strength - prevStrengths[i]) <= WarRules.StrengthChangeEpsilon &&
                MathF.Abs(z.Supply - prevSupplies[i]) <= WarRules.StrengthChangeEpsilon && MathF.Abs(z.CaptureHoldSeconds - prevHolds[i]) <= 0.05f && z.CandidateOwner == prevCandidates[i])
                continue;
            if (z.Owner != prevOwners[i]) ownerChanged = true;
            zoneDeltas.Add(new WarZoneDelta { ZoneId = z.Id, Owner = z.Owner, Strength = z.Strength, Supply = z.Supply, CaptureHoldSeconds = z.CaptureHoldSeconds, CandidateOwner = z.CandidateOwner });
        }

        bool frontMetaChanged = ComputeFrontMetaHash() != prevFrontMetaHash;
        WarFrontSnapshot[] fronts = Array.Empty<WarFrontSnapshot>();
        if (ownerChanged || frontMetaChanged)
        {
            IReadOnlyList<Front> list = model.Fronts;
            fronts = list.Count > 0 ? new WarFrontSnapshot[list.Count] : Array.Empty<WarFrontSnapshot>();
            for (int i = 0; i < list.Count; i++) fronts[i] = WarModel.ExportFront(list[i]);
        }

        IReadOnlyList<Link> linkList = model.Links;
        linkDeltaScratch.Clear();
        for (int i = 0; i < linkList.Count; i++)
        {
            Link l = linkList[i];
            if (i >= prevLinkFlows.Length ||
                MathF.Abs(l.SupplyFlow - prevLinkFlows[i]) > WarRules.StrengthChangeEpsilon ||
                MathF.Abs(l.EntrenchProgress - prevLinkEntrench[i]) > WarRules.StrengthChangeEpsilon ||
                MathF.Abs(l.CommittedFrontRatio - prevLinkFront[i]) > WarRules.StrengthChangeEpsilon)
                linkDeltaScratch.Add(new WarLinkDelta
                {
                    LinkId = l.Id, SupplyFlow = l.SupplyFlow, EntrenchProgress = l.EntrenchProgress,
                    FrontRatio = l.CommittedFrontRatio,
                });
        }

        poolScratch.Clear();
        foreach (KeyValuePair<byte, Pool> kvp in model.Pools)
            if (!prevPools.TryGetValue(kvp.Key, out var prev) || MathF.Abs(kvp.Value.Balance - prev.Balance) > 0.05f ||
                MathF.Abs(kvp.Value.IncomePerMin - prev.Income) > 0.05f || MathF.Abs(kvp.Value.SpentTotal - prev.Spent) > 0.05f)
                poolScratch.Add(new WarPoolSnapshot { Side = kvp.Key, Balance = kvp.Value.Balance, IncomePerMin = kvp.Value.IncomePerMin, SpentTotal = kvp.Value.SpentTotal });

        offensiveDeltaScratch.Clear();
        IReadOnlyList<Offensive> offs = model.Offensives;
        for (int i = 0; i < offs.Count; i++)
        {
            Offensive o = offs[i];
            if (!prevOffensives.TryGetValue(o.Id, out var prev) || o.Phase != prev.Phase || o.Wait != prev.Wait || MathF.Abs(o.Assembled - prev.Assembled) > 0.04f ||
                MathF.Abs(o.Progress - prev.Progress) > WarRules.StrengthChangeEpsilon || MathF.Abs(o.BuildUpRemainingS - prev.BuildUp) > 0.25f)
                offensiveDeltaScratch.Add(new WarOffensiveDelta { OffensiveId = o.Id, Phase = o.Phase, Progress = o.Progress, BuildUpRemainingS = o.BuildUpRemainingS, Wait = o.Wait, Assembled = o.Assembled });
        }

        groupDeltaScratch.Clear();
        bool groupsChanged = ComputeGroupsStructHash() != prevGroupsStructHash;
        if (!groupsChanged)
        {
            IReadOnlyList<BattleGroup> grps = model.Groups;
            for (int i = 0; i < grps.Count; i++)
            {
                BattleGroup g = grps[i];
                if (!prevGroups.TryGetValue(g.Id, out var prev) ||
                    MathF.Abs(g.X - prev.X) > 20f || MathF.Abs(g.Z - prev.Z) > 20f ||
                    MathF.Abs(g.Readiness - prev.Readiness) > WarRules.StrengthChangeEpsilon ||
                    MathF.Abs(g.HeadingDeg - prev.Heading) > 8f ||
                    g.AliveCount != prev.Alive || g.IsSettledHold != prev.Settled || g.SpottedByMask != prev.Mask ||
                    g.Activity != prev.Activity ||
                    MathF.Abs(g.DestX - prev.DestX) > 60f || MathF.Abs(g.DestZ - prev.DestZ) > 60f)
                {
                    groupDeltaScratch.Add(new WarGroupDelta
                    {
                        GroupId = g.Id, X = g.X, Z = g.Z, Readiness = g.Readiness,
                        HeadingDeg = g.HeadingDeg, AliveCount = g.AliveCount,
                        IsSettledHold = g.IsSettledHold, SpottedByMask = g.SpottedByMask,
                        Activity = g.Activity, DestX = g.DestX, DestZ = g.DestZ,
                    });
                }
            }
        }

        airPackageDeltaScratch.Clear();
        bool airPackagesChanged = ComputeAirPackagesStructHash() != prevAirPackagesStructHash;
        if (!airPackagesChanged)
        {
            IReadOnlyList<WarAirPackage> pkgs = model.AirPackages;
            for (int i = 0; i < pkgs.Count; i++)
            {
                WarAirPackage p = pkgs[i];
                if (!prevAirPackages.TryGetValue(p.Id, out var prev) ||
                    p.Phase != prev.Phase || p.AliveCount != prev.Alive || p.SpottedByMask != prev.Mask ||
                    MathF.Abs(p.X - prev.X) > 35f || MathF.Abs(p.Z - prev.Z) > 35f ||
                    MathF.Abs(p.HeadingDeg - prev.Heading) > 8f)
                {
                    airPackageDeltaScratch.Add(new WarAirPackageDelta
                    {
                        PackageId = p.Id, Phase = p.Phase, X = p.X, Z = p.Z,
                        HeadingDeg = p.HeadingDeg, AliveCount = p.AliveCount, SpottedByMask = p.SpottedByMask,
                    });
                }
            }
        }

        generalDeltaScratch.Clear();
        bool generalsChanged = ComputeGeneralsStructHash() != prevGeneralsStructHash;
        if (!generalsChanged)
        {
            IReadOnlyList<WarGeneral> gens = model.Generals;
            for (int i = 0; i < gens.Count; i++)
            {
                WarGeneral g = gens[i];
                if (!prevGenerals.TryGetValue(g.Id, out var prev) ||
                    g.Status != prev.Status || g.SpottedByMask != prev.Mask ||
                    MathF.Abs(g.X - prev.X) > 15f || MathF.Abs(g.Z - prev.Z) > 15f ||
                    MathF.Abs(g.TransitEtaS - prev.Eta) > 1f)
                {
                    generalDeltaScratch.Add(new WarGeneralDelta
                    {
                        GeneralId = g.Id, Status = g.Status, X = g.X, Z = g.Z,
                        TransitEtaS = g.TransitEtaS, SpottedByMask = g.SpottedByMask,
                    });
                }
            }
        }

        WarGroupSnapshot[] fullGroups = Array.Empty<WarGroupSnapshot>();
        if (groupsChanged && model.Groups.Count > 0)
        {
            fullGroups = new WarGroupSnapshot[model.Groups.Count];
            for (int i = 0; i < model.Groups.Count; i++) fullGroups[i] = WarModel.ExportGroup(model.Groups[i]);
        }

        WarAirPackageSnapshot[] fullAirPackages = Array.Empty<WarAirPackageSnapshot>();
        if (airPackagesChanged && model.AirPackages.Count > 0)
        {
            fullAirPackages = new WarAirPackageSnapshot[model.AirPackages.Count];
            for (int i = 0; i < model.AirPackages.Count; i++) fullAirPackages[i] = WarModel.ExportAirPackage(model.AirPackages[i]);
        }

        bool airDoctrinesChanged = ComputeAirDoctrinesHash() != prevAirDoctrinesHash;
        WarAirDoctrineSnapshot[] fullAirDoctrines = airDoctrinesChanged ? model.ExportAirDoctrines() : Array.Empty<WarAirDoctrineSnapshot>();

        WarGeneralSnapshot[] fullGenerals = Array.Empty<WarGeneralSnapshot>();
        if (generalsChanged && model.Generals.Count > 0)
        {
            fullGenerals = new WarGeneralSnapshot[model.Generals.Count];
            for (int i = 0; i < model.Generals.Count; i++) fullGenerals[i] = WarModel.ExportGeneral(model.Generals[i]);
        }

        bool reconChanged = ComputeReconHash() != prevReconHash;
        WarReconZoneSnapshot[] reconSnaps = Array.Empty<WarReconZoneSnapshot>();
        if (reconChanged && model.ReconZones.Count > 0)
        {
            reconSnaps = new WarReconZoneSnapshot[model.ReconZones.Count];
            for (int i = 0; i < model.ReconZones.Count; i++) reconSnaps[i] = WarModel.ExportReconZone(model.ReconZones[i]);
        }

        bool assetsChanged = ComputeAssetsIntelHash() != prevAssetsIntelHash;
        WarEffectSnapshot[] effects = model.ExportEffects(prevEffects);
        bool effectsChanged = !ReferenceEquals(effects, prevEffects);

        bool sidesChanged = (sideEconomyForceSync || now >= nextSideEconomySyncAt) && ComputeSidesHash() != prevSidesHash;
        bool contractsChanged = ComputeContractsHash() != prevContractsHash;
        bool worldChanged = ComputeWorldEventHash() != prevWorldEventHash;
        bool flaresChanged = ComputeFlaresHash() != prevFlaresHash;
        return new WarModelDelta
        {
            GraphId = model.GraphId,
            BaseRevision = baseRevision, NewRevision = newRevision,
            TopologyRevision = model.TopologyRevision, CountersRevision = model.CountersRevision,
            GameTime = gameTime,
            ZoneDeltas = zoneDeltas.Count > 0 ? zoneDeltas.ToArray() : Array.Empty<WarZoneDelta>(),
            LinkDeltas = linkDeltaScratch.Count > 0 ? linkDeltaScratch.ToArray() : Array.Empty<WarLinkDelta>(),
            Pools = poolScratch.Count > 0 ? poolScratch.ToArray() : Array.Empty<WarPoolSnapshot>(),
            GroupDeltas = groupDeltaScratch.Count > 0 ? groupDeltaScratch.ToArray() : Array.Empty<WarGroupDelta>(),
            AirPackageDeltas = airPackageDeltaScratch.Count > 0 ? airPackageDeltaScratch.ToArray() : Array.Empty<WarAirPackageDelta>(),
            GeneralDeltas = generalDeltaScratch.Count > 0 ? generalDeltaScratch.ToArray() : Array.Empty<WarGeneralDelta>(),
            OffensiveDeltas = offensiveDeltaScratch.Count > 0 ? offensiveDeltaScratch.ToArray() : Array.Empty<WarOffensiveDelta>(),
            EffectsChanged = effectsChanged, Effects = effectsChanged ? effects : Array.Empty<WarEffectSnapshot>(),
            FrontsChanged = ownerChanged || frontMetaChanged, Fronts = fronts,
            GroupsChanged = groupsChanged, Groups = fullGroups,
            AirPackagesChanged = airPackagesChanged, AirPackages = fullAirPackages,
            AirDoctrinesChanged = airDoctrinesChanged, AirDoctrines = fullAirDoctrines,
            GeneralsChanged = generalsChanged, Generals = fullGenerals,
            ReconChanged = reconChanged, ReconZones = reconSnaps,
            AssetsIntelChanged = assetsChanged, AssetsIntel = assetsChanged ? model.ExportAssetsIntel() : default,
            SidesChanged = sidesChanged, Sides = sidesChanged ? model.ExportSides() : Array.Empty<WarSideSnapshot>(),
            ContractsChanged = contractsChanged, Contracts = contractsChanged ? model.ExportContracts() : Array.Empty<WarContractSnapshot>(),
            WorldEventChanged = worldChanged, WorldEvent = worldChanged ? model.ExportWorldEvent() : default,
            FlaresChanged = flaresChanged, Flares = flaresChanged ? CopyActiveFlares() : Array.Empty<WarBattleFlare>(),
        };
    }

    private void ApplySaveStub(JObject obj)
    {
        if (obj["zones"] is JArray savedZones)
            for (int i = 0; i < savedZones.Count; i++)
            {
                if (!(savedZones[i] is JObject item)) continue;
                int id = SavedInt(item, "id");
                if (!model.TryGetZone(id, out Zone z)) continue;
                int savedOwner = SavedInt(item, "owner");
                byte owner = (uint)savedOwner <= byte.MaxValue ? (byte)savedOwner : z.Owner;
                // BattleSaves restores live bases before calling the theater, possibly after graph creation.
                if (z.Kind == WarZoneKind.Airbase)
                    owner = zoneAirbases.TryGetValue(id, out Airbase airbase) && airbase != null && !airbase.UnitDestroyed()
                        ? sideMap.SideOf(airbase.CurrentHQ) : z.Owner;
                if (owner != z.Owner) model.SetZoneOwner(z.Id, owner);
                model.UpdateZoneMetrics(z.Id,
                    TryCycleNumber(item["strength"], out float strength) ? strength : z.Strength,
                    TryCycleNumber(item["supply"], out float supply) ? supply : z.Supply);
            }
        if (obj["sides"] is JArray savedSides)
            for (int i = 0; i < savedSides.Count; i++)
            {
                if (!(savedSides[i] is JObject s)) continue;
                int savedSide = SavedInt(s, "side");
                if (savedSide <= 0 || savedSide > byte.MaxValue) continue;
                byte side = (byte)savedSide;
                float morale = TryCycleNumber(s["morale"], out float savedMorale) ? Math.Clamp(savedMorale, 0f, 100f) : 50f;
                int doc = SavedInt(s, "doctrine");
                model.SetMorale(side, morale);
                WarTheaterRules.SyncMoraleEffect(model, side, morale);
                if (doc > 0 && doc <= (int)WarDoctrine.ShadowWar) WarTheaterRules.SetDoctrine(model, side, (WarDoctrine)doc);
            }
        if (obj["links"] is JArray savedLinks)
            for (int i = 0; i < savedLinks.Count; i++)
                if (savedLinks[i] is JObject l && TryCycleNumber(l["entrench"], out float entrench))
                    model.UpdateLinkEntrench(SavedInt(l, "id"), entrench);
        if (obj["drawnFronts"] is JArray drawn) RestoreDrawnFronts(drawn);
        if (obj["directives"] is JArray directives) RestoreDirectives(directives);
        idleFactories.Clear();
        if (obj["idleFactories"] is JArray idle)
            foreach (JToken item in idle)
                if (item.Type == JTokenType.Integer && int.TryParse(item.ToString(), out int id) && id > 0)
                    idleFactories.Add(id);
        if (obj["categoryFocus"] is JArray catFocus) RestoreCategoryAndFocus(catFocus);
        if (obj["pools"] is JArray pools) RestorePools(pools);
        if (obj["generals"] is JArray savedGens) RestoreGenerals(savedGens);
        if (obj["groups"] is JArray savedGroups) RestoreBattleGroups(savedGroups);
        if (obj["airDoctrines"] is JArray savedAirDocs) RestoreAirDoctrines(savedAirDocs);
        if (obj["contracts"] is JArray savedContracts) RestoreContracts(savedContracts);
        if (plantService != null && obj["plants"] is JArray savedPlants) plantService.RestoreSave(savedPlants);
        // Last, once the fronts and groups are back as the player left them. A refusal shows its own notice.
        byte local = GetLocalSide();
        if (local != 0 && SavedInt(obj, "seat") == local) TakeSeatLocal();
        // What the save changed is not news.
        seenFocusMasks.Clear();
        Restores++;
    }

    // Front IDs are allocated as ownership changes. Reattach only to the same side, HQ and boundary.
    private void RestoreDirectives(JArray directives)
    {
        var restored = new HashSet<int>();
        var restoredSides = new HashSet<byte>();
        var mainSides = new HashSet<byte>();
        foreach (JToken row in directives)
        {
            if (row is not JObject item) continue;
            int side = SavedInt(item, "side"), hqId = SavedInt(item, "hq"), linkId = SavedInt(item, "link");
            if (side <= 0 || side > byte.MaxValue || !model.TryGetZone(hqId, out Zone hq) ||
                hq.Owner != side || !string.Equals(hq.Name, item["hqName"]?.ToString(), StringComparison.Ordinal)) continue;
            int intent = SavedInt(item, "intent"), priority = SavedInt(item, "priority"), support = SavedInt(item, "support");
            int tempo = SavedInt(item, "tempo");
            if ((uint)intent > (uint)WarIntent.Secure || (uint)priority > (uint)WarPriority.Economy ||
                (uint)support > (uint)WarSupport.Manual || (uint)tempo > (uint)WarAggressiveness.Rush ||
                item["airAssault"]?.Type != JTokenType.Boolean) continue;
            var directive = new WarDirective
            {
                Intent = (WarIntent)intent, Priority = (WarPriority)priority, Support = (WarSupport)support,
                ObjectiveId = SavedInt(item, "objective"), AirAssault = (bool)item["airAssault"],
            };
            if (!directive.IsValid) continue;
            for (int i = 0; i < model.Fronts.Count; i++)
            {
                Front f = model.Fronts[i];
                if (f.Side != side || f.HqZoneId != hqId || Array.IndexOf(f.LinkIds, linkId) < 0 || restored.Contains(f.Id))
                    continue;
                if (directive.Intent == WarIntent.Secure &&
                    (!model.TryGetZone(directive.ObjectiveId, out Zone target) || target.Owner == f.Side ||
                     !string.Equals(target.Name, item["objectiveName"]?.ToString(), StringComparison.Ordinal) ||
                     WarOrders.BuildPathToZone(model, f.Side, f, target.Id).Length == 0)) break;
                if (directive.Priority == WarPriority.Main && !mainSides.Add(f.Side)) directive.Priority = WarPriority.Normal;
                f.Directive = directive;
                f.Posture = directive.Intent is WarIntent.Secure or WarIntent.Advance && SavedInt(item, "posture") == (int)WarPosture.Breakthrough
                    ? WarPosture.Breakthrough
                    : directive.Posture;
                f.Aggressiveness = (WarAggressiveness)tempo;
                restored.Add(f.Id);
                if (restoredSides.Add(f.Side)) generalAi.RequestReview(f.Side);
                break;
            }
        }
        if (restored.Count == 0) return;
        // Discard the provisional AI launches that ran before the save callback. They would
        // otherwise consume the pool and block the restored main effort's first review.
        for (int i = model.Offensives.Count - 1; i >= 0; i--)
        {
            Offensive provisional = model.Offensives[i];
            if (!restoredSides.Contains(provisional.Side)) continue;
            generalAi.CancelOperation(model, provisional);
            WarSupplyLogic.RefundPool(model, provisional.Side, WarSupplyLogic.OffensiveLaunchCost);
        }
        // The load leaves the AI general in command: a seat handed back turns HOLD and FALL BACK into AUTO.
        foreach (byte side in restoredSides)
        {
            if (generalAi.IsPlayerSeated(side)) continue;
            generalAi.SetPlayerSeated(side, true);
            generalAi.SetPlayerSeated(side, false);
        }
        model.MarkGeometryDirty();
    }

    internal bool TryGetActiveOffensiveTarget(FactionHQ hq, out float x, out float z)
    {
        x = z = 0f;
        if (!model.HasGraph || hq == null) return false;
        Zone target = MainEffortTarget(sideMap.SideOf(hq));
        if (target == null) return false;
        x = target.X;
        z = target.Z;
        return true;
    }

    private Zone MainEffortTarget(byte side)
    {
        if (side == 0) return null;
        Zone best = null;
        int bestRank = int.MaxValue;
        for (int i = 0; i < model.Offensives.Count; i++)
        {
            Offensive off = model.Offensives[i];
            if (off.Side != side || (off.Phase != WarOffensivePhase.BuildUp && off.Phase != WarOffensivePhase.Attack)) continue;
            Front front = WarOrders.FindSideFront(model, side, off.FrontId);
            if (front == null || !front.Directive.AllowsOffensive || front.Directive.PriorityRank >= bestRank ||
                !model.TryGetZone(WarGeneralAi.GetCurrentTargetZoneId(model, off), out Zone target) ||
                target.Owner == side) continue;
            best = target;
            bestRank = front.Directive.PriorityRank;
            if (front.Directive.Priority == WarPriority.Main) break;
        }
        return best;
    }

    internal bool TryGetActiveAirStation(FactionHQ hq, out float x, out float z, out float radius)
    {
        x = z = radius = 0f;
        if (TryGetActiveOffensiveTarget(hq, out x, out z))
        {
            radius = 4000f;
            return true;
        }
        if (!model.HasGraph || hq == null) return false;
        byte side = sideMap.SideOf(hq);
        if (side == 0) return false;
        IReadOnlyList<Link> links = model.Links;
        for (int i = 0; i < links.Count; i++)
        {
            Link l = links[i];
            if (!model.TryGetZone(l.ZoneA, out Zone za) || !model.TryGetZone(l.ZoneB, out Zone zb)) continue;
            if (za.Owner != 0 && zb.Owner != 0 && za.Owner != zb.Owner && (za.Owner == side || zb.Owner == side))
            {
                Zone target = za.Owner == side ? zb : za;
                x = target.X;
                z = target.Z;
                radius = 4000f;
                return true;
            }
        }
        return false;
    }

    internal bool TryGetNearestStagingPoint(FactionHQ hq, GlobalPosition from, out float x, out float z)
    {
        x = z = 0f;
        if (TryGetActiveOffensiveTarget(hq, out x, out z)) return true;
        if (!model.HasGraph || hq == null) return false;

        byte side = sideMap.SideOf(hq);
        if (side == 0) return false;
        float bestD2 = float.MaxValue;
        bool found = false;
        IReadOnlyList<Front> fronts = model.Fronts;
        for (int i = 0; i < fronts.Count; i++)
        {
            Front f = fronts[i];
            if (f.Side != side || !model.TryGetZone(f.HqZoneId, out Zone hqZone)) continue;
            float dx = hqZone.X - from.x;
            float dz = hqZone.Z - from.z;
            float d2 = dx * dx + dz * dz;
            if (d2 < bestD2)
            {
                bestD2 = d2;
                x = hqZone.X;
                z = hqZone.Z;
                found = true;
            }
        }
        return found;
    }

    internal bool TryGetMainEffortLabel(string factionName, out string objectiveLabel)
    {
        objectiveLabel = null;
        if (!model.HasGraph || string.IsNullOrEmpty(factionName)) return false;

        byte side = 0;
        var hqs = FactionRegistry.GetAllHQs();
        if (hqs != null)
        {
            foreach (FactionHQ hq in hqs)
            {
                if (hq != null && hq.faction != null &&
                    string.Equals(hq.faction.factionName, factionName, StringComparison.OrdinalIgnoreCase))
                {
                    side = sideMap.SideOf(hq);
                    break;
                }
            }
        }
        Zone target = MainEffortTarget(side);
        if (target == null || string.IsNullOrEmpty(target.Name)) return false;
        objectiveLabel = target.Name;
        return true;
    }

    internal Unit TryGetFrontHqUnit(int frontId)
    {
        Unit genUnit = generalTransit.TryGetFrontGeneralUnit(model, frontId);
        if (genUnit != null) return genUnit;
        return frontHqUnits.TryGetValue(frontId, out Building b) && b != null && !b.disabled ? b : null;
    }

    internal void OnUnitKilled(Unit victim)
    {
        if (!model.HasGraph || !GameAccess.IsServer() || victim == null) return;
        int vid = victim.GetInstanceID();
        byte killerSide = ResolveKillerSide(victim, out FactionHQ killerHq, out Player killerPlayer);

        // Check physical General Command Truck / Helo death first (permanent KIA).
        ulong completedBeforeKill = 0UL, activeBeforeKill = 0UL;
        int contractCountBeforeKill = model.Contracts.Count;
        for (int i = 0; i < contractCountBeforeKill && i < 64; i++)
        {
            if (model.Contracts[i].Status == WarContractStatus.Completed) completedBeforeKill |= 1UL << i;
            else if (model.Contracts[i].Status == WarContractStatus.Active) activeBeforeKill |= 1UL << i;
        }
        if (generalTransit.HandleUnitKilled(model, victim, killerSide, out WarGeneral killedGen))
        {
            SyncSideMoraleEffects();
            if (killerSide != 0 && killerHq != null)
            {
                string vipTag = "vip:" + killedGen.Id;
                for (int i = 0; i < model.Contracts.Count; i++)
                {
                    WarContract c = model.Contracts[i];
                    bool newlyCompleted = c.Status == WarContractStatus.Completed && (i >= 64 || (completedBeforeKill & (1UL << i)) == 0UL);
                    // An offer nobody took pays only a pilot who did the job.
                    if (killerPlayer == null && (i >= 64 || (activeBeforeKill & (1UL << i)) == 0UL)) continue;
                    if (c.Side == killerSide && c.Kind == WarContractKind.VipStrike &&
                        string.Equals(c.SourceTag, vipTag, StringComparison.Ordinal))
                    {
                        if (c.Money > 0) TreasuryCredit.Add(killerHq, c.Money);
                        if (killerPlayer != null && c.Xp > 0) killerPlayer.AddAllocation(c.Xp);
                        if (HudBus.Bound && c.Side == GetLocalSide()) HudBus.Notice("operations", HudTone.Ready, $"VIP Strike complete: {c.Title}", null);
                        byte vipSide = c.Side;
                        NotifyPeers(s => s == vipSide, HudTone.Ready, $"VIP Strike complete: {c.Title}", null, "operations");
                        if (newlyCompleted)
                            WarState.NotifyContractCompleted(c.Side, killerPlayer != null ? PlayerIdentity.Of(killerPlayer) : c.AcceptedByPlayerId, c.Kind);
                    }
                    else if (newlyCompleted && c.Side == killerSide && c.Kind == WarContractKind.StrikeHq)
                    {
                        WarState.NotifyContractCompleted(c.Side, killerPlayer != null ? PlayerIdentity.Of(killerPlayer) : c.AcceptedByPlayerId, c.Kind);
                    }
                }
            }
        }

        if (frontHqUnitToFront.TryGetValue(vid, out int hqFrontId))
        {
            frontHqUnitToFront.Remove(vid); frontHqUnits.Remove(hqFrontId);
            WarTheaterRules.FreezeFrontHq(model, hqFrontId, killerSide); SyncSideMoraleEffects();
        }
        byte victimSide = victim.NetworkHQ != null ? sideMap.SideOf(victim.NetworkHQ) : (byte)0;
        if (victimSide != 0)
        {
            int crew = victim.definition != null && victim.definition.manpower > 0f
                ? Math.Max(1, (int)MathF.Round(victim.definition.manpower))
                : (victim is GroundVehicle ? 4 : victim is Aircraft ? 2 : 1);
            WarEconomyModel.RecordCasualties(model, victimSide, crew);

        }
        // OPS vehicles work from ground of their own, so a hunt ends with the vehicle wherever it is hit.
        if (killerSide != 0 && victimSide != 0 && victimSide != killerSide && SupportFrontState.IsOpsAsset(victim))
        {
            GlobalPosition at = victim.GlobalPosition();
            WarContract hunt = WarTheaterRules.NearestHunt(model, killerSide, at.x, at.z, offeredToo: killerPlayer != null);
            if (hunt != null) CompleteContract(hunt, killerHq, killerPlayer);
        }
        if (killerSide == 0 || !TryFindVictimZone(victim, out Zone z) || z.Owner == killerSide) return;

        bool inOffensive = false, attackingHere = false;
        for (int i = 0; i < model.Offensives.Count; i++)
        {
            Offensive o = model.Offensives[i];
            if (o.Side == killerSide && (o.Phase == WarOffensivePhase.BuildUp || o.Phase == WarOffensivePhase.Attack) && Array.IndexOf(o.PathZoneIds, z.Id) >= 0)
            {
                inOffensive = true;
                attackingHere |= o.Phase == WarOffensivePhase.Attack && WarGeneralAi.GetCurrentTargetZoneId(model, o) == z.Id;
            }
        }
        GlobalPosition vpos = victim.GlobalPosition();
        if (inOffensive && killerPlayer != null)
        {
            float strikeAcc = Math.Clamp(model.EvaluateStat(WarEffectTargetKind.Zone, z.Id, "strike_accuracy", 0f, out _), -0.35f, 1f);
            float delta = (victim is Building ? 0.08f : 0.05f) * (1f + strikeAcc);
            float prevPen = zoneKillPenalties.TryGetValue(z.Id, out var kp) && model.GameTime < kp.Until ? kp.Penalty : 0f;
            zoneKillPenalties[z.Id] = (MathF.Min(0.45f, prevPen + delta), model.GameTime + 45f);
            model.UpdateZoneMetrics(z.Id, MathF.Max(0.05f, z.Strength - delta), z.Supply);
            if (float.IsFinite(vpos.x) && float.IsFinite(vpos.z)) model.EmitBattleFlare(vpos.x, vpos.z, z.Id, killerSide, 20f);
            string weakened = attackingHere ? $"Enemy at {z.Name} weakened. Our attack is on it!" : $"Enemy at {z.Name} weakened.";
            if (HudBus.Bound && killerSide == GetLocalSide()) HudBus.Notice("theater", HudTone.Ready, weakened, null);
            NotifyPeers(s => s == killerSide, HudTone.Ready, weakened);
        }
        for (int i = 0; i < model.Contracts.Count; i++)
        {
            WarContract c = model.Contracts[i];
            if (c.Side != killerSide || c.Status == WarContractStatus.Completed) continue;
            // AI kills only count towards a contract someone accepted.
            if (killerPlayer == null && c.Status != WarContractStatus.Active) continue;
            bool match = (c.Kind == WarContractKind.StrikeHq && hqFrontId > 0 && c.TargetFrontId == hqFrontId) ||
                         (c.Kind == WarContractKind.Sead && c.TargetZoneId == z.Id) ||
                         (c.Kind == WarContractKind.Cas && c.TargetZoneId == z.Id && victim is GroundVehicle) ||
                         (c.Kind == WarContractKind.SiegeSupport && c.TargetZoneId == z.Id && (victim is Building || victim is GroundVehicle)) ||
                         ((c.Kind == WarContractKind.HuntOps || c.Kind == WarContractKind.InterceptAsatSof) && c.TargetZoneId == z.Id && (victim is Building || victim is Aircraft));
            if (!match) continue;
            c.Progress = Zone.Clamp01(c.Progress + (c.Kind == WarContractKind.StrikeHq || victim is Building ? 1f : 0.35f));
            if (c.Progress >= 0.99f) CompleteContract(c, killerHq, killerPlayer);
            model.MarkDirty();
        }
    }

    private void CompleteContract(WarContract c, FactionHQ killerHq, Player killerPlayer)
    {
        c.Status = WarContractStatus.Completed; c.Progress = 1f; c.ExpiresAt = model.GameTime + 15f;
        WarTheaterRules.AdjustMorale(model, c.Side, 4f); SyncSideMoraleEffects();
        if (killerHq != null && c.Money > 0) TreasuryCredit.Add(killerHq, c.Money);
        if (killerPlayer != null && c.Xp > 0) killerPlayer.AddAllocation(c.Xp);
        WarState.NotifyContractCompleted(c.Side, killerPlayer != null ? PlayerIdentity.Of(killerPlayer) : c.AcceptedByPlayerId, c.Kind);
        if (HudBus.Bound && c.Side == GetLocalSide()) HudBus.Notice("operations", HudTone.Ready, $"Contract complete: {c.Title}", null);
        byte side = c.Side;
        NotifyPeers(s => s == side, HudTone.Ready, $"Contract complete: {c.Title}", null, "operations");
        model.MarkDirty();
    }

    // Accepted contracts whose time ran out: an escort that saw its convoy through pays, the rest just end.
    private void SettleLapsedContracts()
    {
        for (int i = 0; i < model.LapsedContracts.Count; i++)
        {
            WarContract c = model.LapsedContracts[i];
            if (c.Kind == WarContractKind.ConvoyEscort && WarTheaterRules.IsEscortEarned(model, c))
            {
                model.UpsertContract(c); // back on the board for the few seconds a finished contract shows
                PayAcceptedContract(c);
            }
            else
            {
                byte side = c.Side;
                if (HudBus.Bound && side == GetLocalSide()) HudBus.Notice("operations", HudTone.Caution, $"Contract expired: {c.Title}", null);
                NotifyPeers(s => s == side, HudTone.Caution, $"Contract expired: {c.Title}", null, "operations");
            }
        }
        model.LapsedContracts.Clear();
    }

    private void PayAcceptedContract(WarContract c) => CompleteContract(c, FindHqForSide(c.Side), FindPlayer(c.Side, c.AcceptedByPlayerId));

    private Player FindPlayer(byte side, ulong id)
    {
        if (id == PlayerIdentity.None || UnitRegistry.playerLookup == null) return null;
        foreach (Player player in UnitRegistry.playerLookup.Values)
            if (player != null && PlayerIdentity.Of(player) == id && player.HQ != null && sideMap.SideOf(player.HQ) == side) return player;
        return null;
    }

    private byte ResolveKillerSide(Unit victim, out FactionHQ killerHq, out Player killerPlayer)
    {
        killerHq = null; killerPlayer = null;
        if (victim == null || victim.damageCredit == null) return 0;
        float bestDmg = -1f;
        foreach (KeyValuePair<PersistentID, float> kvp in victim.damageCredit)
        {
            if (kvp.Value <= bestDmg || !UnitRegistry.TryGetPersistentUnit(kvp.Key, out PersistentUnit src) || src == null) continue;
            FactionHQ hq = src.GetHQ();
            if (hq == null) continue;
            bestDmg = kvp.Value; killerHq = hq; killerPlayer = src.player;
        }
        return killerHq != null ? sideMap.SideOf(killerHq) : (byte)0;
    }

    private bool TryFindVictimZone(Unit victim, out Zone zone)
    {
        zone = null;
        GlobalPosition pos = victim.GlobalPosition();
        if (!float.IsFinite(pos.x) || !float.IsFinite(pos.z)) return false;
        float bestD2 = float.MaxValue;
        for (int i = 0; i < model.Zones.Count; i++)
        {
            Zone z = model.Zones[i];
            float r = MathF.Max(z.RadiusM * 1.25f, MinUnitSearchRadiusM), dx = pos.x - z.X, dz = pos.z - z.Z, d2 = dx * dx + dz * dz;
            if (d2 <= r * r && d2 < bestD2) { bestD2 = d2; zone = z; }
        }
        return zone != null;
    }

    private void OnZoneCaptured(Zone z, byte prevOwner, byte newOwner)
    {
        if (z == null) return;
        float swing = z.Kind == WarZoneKind.Airbase ? 10f : 6f;
        if (newOwner != 0) WarTheaterRules.AdjustMorale(model, newOwner, swing);
        if (prevOwner != 0 && prevOwner != newOwner) WarTheaterRules.AdjustMorale(model, prevOwner, -swing);
        SyncSideMoraleEffects();
    }

    private void SyncSideMoraleEffects()
    {
        foreach (KeyValuePair<byte, Pool> kv in model.Pools) WarTheaterRules.SyncMoraleEffect(model, kv.Key, model.GetMorale(kv.Key));
    }

    private void SyncTrenchDirectives()
    {
        if (!GameAccess.IsServer() || !model.HasGraph) return;

        TrenchWarDirectiveFeed feed = GroundControlBridge.TrenchDirectives;
        feed.BeginDirectiveUpdate(1f);

        foreach (byte side in model.SideStates.Keys)
        {
            FactionHQ hq = FindHqForSide(side);
            if (hq == null) continue;
            float sideSpeed = model.EvaluateStat(WarEffectTargetKind.Side, side, "trench_speed", 1f, out _);
            feed.SetFactionSpeedMult(hq.GetInstanceID(), sideSpeed);
        }

        for (int i = 0; i < model.Fronts.Count; i++)
        {
            Front f = model.Fronts[i];
            bool wantsTrench = f.Posture == WarPosture.Hold || f.Posture == WarPosture.FallBack ||
                f.IsFallbackLine || f.IsPlayerDrawn || !f.ExecutePlan;
            if (!wantsTrench) continue;

            FactionHQ hq = FindHqForSide(f.Side);
            if (hq == null) continue;

            WarPoint[] pts = ResolveFrontTrenchPoints(f);
            if (pts == null || pts.Length < 2) continue;

            bool hasEngineer = HasEngineerSupportOnFront(f, pts);
            float sideMult = model.EvaluateStat(WarEffectTargetKind.Side, f.Side, "trench_speed", 1f, out _);
            float frontMult = model.EvaluateStat(WarEffectTargetKind.Front, f.Id, "trench_speed", 1f, out _);
            float totalSpeed = sideMult * frontMult * (hasEngineer ? 1.45f : 1f);
            float priority = f.IsPlayerDrawn ? 0.95f : (f.IsFallbackLine ? 0.85f : (f.Directive.Priority == WarPriority.Main ? 0.80f : 0.60f));
            int firstLinkId = f.LinkIds != null && f.LinkIds.Length > 0 ? f.LinkIds[0] : 0;

            feed.AddDirective(f.Id, firstLinkId, f.Side, hq, f.IsFallbackLine, f.IsPlayerDrawn, hasEngineer, priority, totalSpeed, pts);
        }

        feed.EndDirectiveUpdate();

        // Read back live 3D trench earthwork progress into Front.EntrenchAvg01 and Link.EntrenchProgress.
        for (int i = 0; i < model.Fronts.Count; i++)
        {
            Front f = model.Fronts[i];
            if (feed.TryGetFrontSummary(f.Id, out _, out float avgProg, out _, out int lineCount) && lineCount > 0)
            {
                float clamped = Zone.Clamp01(avgProg);
                if (MathF.Abs(f.EntrenchAvg01 - clamped) > WarRules.StrengthChangeEpsilon)
                {
                    f.EntrenchAvg01 = clamped;
                    model.MarkDirty();
                }
            }
        }
        for (int i = 0; i < model.Links.Count; i++)
        {
            Link l = model.Links[i];
            if (feed.TryGetLinkProgress(l.Id, out float linkProg, out _) && linkProg > l.EntrenchProgress + WarRules.StrengthChangeEpsilon)
                model.UpdateLinkEntrench(l.Id, linkProg);
        }
    }

    private WarPoint[] ResolveFrontTrenchPoints(Front f)
    {
        if (f.IsPlayerDrawn && f.ControlPoints != null && f.ControlPoints.Length >= 2)
            return f.ControlPoints;

        for (int i = 0; i < model.FrontLines.Count; i++)
        {
            FrontLineComponent comp = model.FrontLines[i];
            if (comp.ComponentId == f.ComponentId && comp.Points != null && comp.Points.Length >= 2)
                return comp.GetSnapshotPoints();
        }
        return Array.Empty<WarPoint>();
    }

    private bool HasEngineerSupportOnFront(Front f, WarPoint[] pts)
    {
        const float radiusSq = 2800f * 2800f;
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (g.Side != f.Side || g.AliveCount <= 0) continue;
            if (g.Template != WarGroupTemplate.AssaultRecon && g.Template != WarGroupTemplate.Logistics) continue;
            if (g.FrontId == f.Id) return true;
            for (int p = 0; p < pts.Length; p++)
            {
                float dx = g.X - pts[p].X;
                float dz = g.Z - pts[p].Z;
                if (dx * dx + dz * dz <= radiusSq) return true;
            }
        }
        return false;
    }

    private void ApplyUrbanSiegeEffects()
    {
        if (!ZoneGarrisonManager.SiegeActive || ZoneGarrisonManager.Instance == null) return;
        ZoneGarrisonManager garrisons = ZoneGarrisonManager.Instance;

        for (int i = 0; i < model.Zones.Count; i++)
        {
            Zone z = model.Zones[i];
            if (z.Kind != WarZoneKind.Town && z.Kind != WarZoneKind.Airbase && z.Kind != WarZoneKind.Port) continue;

            if (z.Kind == WarZoneKind.Town)
            {
                FactionHQ ownerHq = z.Owner != 0 ? FindHqForSide(z.Owner) : null;
                Vector3 localCenter = new GlobalPosition(z.X, 0f, z.Z).ToLocalPosition();
                garrisons.EnsureTownZone(z.Id, z.Name, localCenter, z.RadiusM, ownerHq);
            }

            if (!urbanEffectSources.TryGetValue(z.Id, out string src)) urbanEffectSources[z.Id] = src = "urban:zone:" + z.Id;
            int tier = ZoneGarrisonManager.TierForZone(z.Id);
            if (tier <= 0 && zoneAirbases.TryGetValue(z.Id, out Airbase ab) && ab != null)
                tier = ZoneGarrisonManager.TierFor(ab);

            int intact = ZoneGarrisonManager.IntactNestsForZone(z.Id);
            int initial = ZoneGarrisonManager.InitialNestsForZone(z.Id);
            if (tier <= 0)
            {
                model.RemoveEffectsBySource(src);
                continue;
            }

            float nestRatio = intact / (float)Math.Max(1, initial);
            float baseUrbanBonus = 0.08f * tier * nestRatio * ZoneGarrisonManager.SiegeScale;

            // Add Garrison Battle Group & City General defensive synergy.
            float garrisonGroupBonus = 0f;
            for (int gIdx = 0; gIdx < model.Groups.Count; gIdx++)
            {
                BattleGroup grp = model.Groups[gIdx];
                if (grp.Side == z.Owner && grp.AliveCount > 0 &&
                    grp.Mission == WarGroupMission.Garrison && grp.TargetZoneId == z.Id)
                {
                    garrisonGroupBonus += grp.Template == WarGroupTemplate.AssaultRecon || grp.Template == WarGroupTemplate.Armor
                        ? 0.14f
                        : 0.08f;
                }
            }

            float factor = 1f + Math.Clamp(baseUrbanBonus + garrisonGroupBonus, 0f, 0.65f);
            if (MathF.Abs(model.EvaluateStat(WarEffectTargetKind.Zone, z.Id, "defense", 1f, out _) - factor) > 0.02f)
            {
                model.RemoveEffectsBySource(src);
                model.AddOrUpdateEffect(new Effect(
                    model.AllocateEffectId(), src, WarEffectTargetKind.Zone, z.Id, "defense",
                    WarEffectOp.Multiply, factor, float.PositiveInfinity, $"Urban Garrison T{tier}"));
            }
        }
    }

    private void TriggerAirAssaultWaves()
    {
        if (airDirector == null || !Living) return;

        for (int i = 0; i < model.Offensives.Count; i++)
        {
            Offensive off = model.Offensives[i];
            if (!off.IsAirAssault || off.Phase != WarOffensivePhase.Attack || launchedAirAssaultIds.Contains(off.Id)) continue;
            Front front = WarOrders.FindSideFront(model, off.Side, off.FrontId);
            if (front == null || !front.ExecutePlan || !front.Directive.AllowsOffensive ||
                !model.TryGetZone(WarGeneralAi.GetCurrentTargetZoneId(model, off), out Zone tz) || tz.Owner == off.Side) continue;

            WarOrderResult res = airDirector.TryLaunchPackage(
                model,
                sideMap,
                off.Side,
                WarAirPackageKind.HeloAirAssault,
                off.FrontId,
                tz.Id,
                0,
                WarFormationSize.Flight4,
                playerOrdered: false);
            if (res.Accepted)
            {
                launchedAirAssaultIds.Add(off.Id);
                model.EmitBattleFlare(tz.X, tz.Z, tz.Id, off.Side, 25f);
            }
            // It is tried again, but the side hears once why no helicopters are coming.
            else if (refusedAirAssaultIds.Add(off.Id))
                TellSide(off.Side, $"Our air assault on {tz.Name} is waiting. {res.CausalSentence}");
        }
    }

    /// <summary>Per-side FOW zone recon, Battle Group spotted masks, and Air Package spotted masks.</summary>
    private void UpdateRecon()
    {
        float now = Time.timeSinceLevelLoad;
        TrenchWarDirectiveFeed trenchFeed = GroundControlBridge.TrenchDirectives;
        IReadOnlyList<Zone> zones = model.Zones;

        // Reset dynamic enemy spotted masks before refreshing from each viewer's live trackingDatabase.
        for (int i = 0; i < model.Groups.Count; i++)
            model.Groups[i].SpottedByMask = 0;
        for (int i = 0; i < model.AirPackages.Count; i++)
            model.AirPackages[i].SpottedByMask = 0;

        foreach (byte viewerSide in model.SideStates.Keys)
        {
            FactionHQ viewerHq = FindHqForSide(viewerSide);
            if (viewerHq == null) continue;

            reconZoneCountScratch.Clear();
            reconZoneConfScratch.Clear();

            var trackingDb = viewerHq.trackingDatabase;
            if (trackingDb != null)
            {
                foreach (KeyValuePair<PersistentID, TrackingInfo> kv in trackingDb)
                {
                    TrackingInfo ti = kv.Value;
                    if (ti == null) continue;
                    bool observedNow = ti.Observed();
                    float age = now - ti.lastSpottedTime;
                    if (!observedNow && age > 90f) continue;

                    GlobalPosition pos = ti.lastKnownPosition;
                    if (!float.IsFinite(pos.x) || !float.IsFinite(pos.z)) continue;

                    float conf = observedNow ? 0.92f : Math.Clamp(0.65f - (age / 150f), 0.25f, 0.65f);
                    for (int zi = 0; zi < zones.Count; zi++)
                    {
                        Zone z = zones[zi];
                        if (z.Owner == viewerSide) continue;
                        float dx = pos.x - z.X;
                        float dz = pos.z - z.Z;
                        if (dx * dx + dz * dz <= zoneSearchRadiusSq[zi])
                        {
                            reconZoneCountScratch[z.Id] = reconZoneCountScratch.TryGetValue(z.Id, out int c) ? c + 1 : 1;
                            if (!reconZoneConfScratch.TryGetValue(z.Id, out float prevC) || conf > prevC)
                                reconZoneConfScratch[z.Id] = conf;
                            break;
                        }
                    }
                }

                // Mark enemy Battle Groups spotted when any constituent vehicle is tracked by this viewer HQ.
                for (int gi = 0; gi < model.Groups.Count; gi++)
                {
                    BattleGroup g = model.Groups[gi];
                    if (g.Side == viewerSide || g.UnitIds == null || g.UnitIds.Length == 0) continue;
                    for (int u = 0; u < g.UnitIds.Length; u++)
                    {
                        int rawPid = g.UnitIds[u];
                        if (rawPid <= 0) continue;
                        var pid = new PersistentID { Id = (uint)rawPid };
                        if (trackingDb.TryGetValue(pid, out TrackingInfo ti) && ti != null &&
                            (ti.Observed() || (now - ti.lastSpottedTime) <= 60f))
                        {
                            g.SetSpottedBy(viewerSide, true);
                            break;
                        }
                    }
                }

                // Mark enemy Air Packages spotted when any constituent aircraft is tracked by this viewer HQ.
                for (int ai = 0; ai < model.AirPackages.Count; ai++)
                {
                    WarAirPackage pkg = model.AirPackages[ai];
                    if (pkg.Side == viewerSide || pkg.UnitIds == null || pkg.UnitIds.Length == 0) continue;
                    for (int u = 0; u < pkg.UnitIds.Length; u++)
                    {
                        int rawPid = pkg.UnitIds[u];
                        if (rawPid <= 0) continue;
                        var pid = new PersistentID { Id = (uint)rawPid };
                        if (trackingDb.TryGetValue(pid, out TrackingInfo ti) && ti != null &&
                            (ti.Observed() || (now - ti.lastSpottedTime) <= 45f))
                        {
                            pkg.SetSpottedBy(viewerSide, true);
                            break;
                        }
                    }
                }
            }

            for (int zi = 0; zi < zones.Count; zi++)
            {
                Zone z = zones[zi];
                if (z.Owner == viewerSide) continue;
                if (!reconZoneCountScratch.TryGetValue(z.Id, out int count)) continue;
                float conf = reconZoneConfScratch.TryGetValue(z.Id, out float c) ? c : 0.45f;

                byte trenchStage = 0;
                if (trenchFeed.TryGetNearestTrench(z.X, z.Z, MathF.Max(2200f, z.RadiusM), 0, out byte ts, out _, out _))
                    trenchStage = ts;
                byte urbanTier = (byte)Math.Clamp(ZoneGarrisonManager.TierForZone(z.Id), 0, 255);
                int intact = ZoneGarrisonManager.IntactNestsForZone(z.Id);
                int initial = ZoneGarrisonManager.InitialNestsForZone(z.Id);
                WarReconIntel.RecordObservation(model, viewerSide, z.Id, count, conf, trenchStage, urbanTier, intact, initial);
            }
        }
    }

    /// <summary>Per-side FOW-clean Theater Assets Intel, so clients never receive the host's perspective.</summary>
    private void UpdateAssetsIntel(IReadOnlyList<Unit> all)
    {
        IReadOnlyList<Zone> zones = model.Zones;
        int activeTrenches = GroundControlBridge.TrenchDirectives.CountActiveLines();
        int activeSieges = 0;
        for (int i = 0; i < zones.Count; i++)
            if (ZoneGarrisonManager.TierForZone(zones[i].Id) > 0 && ZoneGarrisonManager.IntactNestsForZone(zones[i].Id) > 0)
                activeSieges++;

        byte localSide = GetLocalSide();
        if (localSide == 0) localSide = 1;

        int sideCount = 0;
        foreach (byte viewerSide in model.SideStates.Keys)
        {
            if (viewerSide == 0 || sideCount >= MaxTrackedSides) continue;
            intelSideScratch[sideCount] = viewerSide;
            intelHqScratch[sideCount] = FindHqForSide(viewerSide);
            intelNavalPatrolScratch[sideCount] = 0;
            intelNavalScreenScratch[sideCount] = 0;
            intelFriendlyAirScratch[sideCount] = 0;
            intelEnemyAirScratch[sideCount] = 0;
            sideCount++;
        }

        // Single pass over the units for all sides (skipping ground vehicles & buildings immediately).
        if (all != null && sideCount > 0)
        {
            int totalUnits = all.Count;
            for (int i = 0; i < totalUnits; i++)
            {
                Unit u = all[i];
                if (u == null || u.disabled || u.NetworkHQ == null) continue;
                bool isShip = u is Ship;
                bool isAir = !isShip && u is Aircraft;
                if (!isShip && !isAir) continue;

                byte side = sideMap.SideOf(u.NetworkHQ);
                for (int s = 0; s < sideCount; s++)
                {
                    byte viewerSide = intelSideScratch[s];
                    FactionHQ viewerHq = intelHqScratch[s];
                    if (isShip)
                    {
                        if (side == viewerSide) intelNavalPatrolScratch[s]++;
                        else if (viewerHq != null && viewerHq.IsTargetBeingTracked(u)) intelNavalScreenScratch[s]++;
                    }
                    else
                    {
                        if (side == viewerSide) intelFriendlyAirScratch[s]++;
                        else if (viewerHq != null && viewerHq.IsTargetBeingTracked(u)) intelEnemyAirScratch[s]++;
                    }
                }
            }
        }

        bool airDirectorReady = airDirector != null && (airDirector is not UnityEngine.Object airObj || airObj != null);
        for (int s = 0; s < sideCount; s++)
        {
            byte viewerSide = intelSideScratch[s];
            int friendlyAir = intelFriendlyAirScratch[s];
            int enemyAirSpotted = intelEnemyAirScratch[s];
            if (airDirectorReady)
            {
                airDirector.CountSideAirTelemetry(viewerSide, out int dirFriendly, out int dirEnemy);
                if (dirFriendly > friendlyAir) friendlyAir = dirFriendly;
                if (dirEnemy > enemyAirSpotted) enemyAirSpotted = dirEnemy;

                WarAirDoctrineView docView = airDirector.ReadDoctrineView(model, sideMap, viewerSide);
                model.SetAirDoctrineTelemetry(viewerSide, docView.MaxAircraft, docView.ReadyAirframesFixed, docView.ReadyAirframesRotary);
            }

            var intelView = new WarTheaterAssetsIntelView(
                intelNavalPatrolScratch[s], intelNavalScreenScratch[s],
                friendlyAir, enemyAirSpotted, activeTrenches, activeSieges);
            model.SetAssetsIntelForSide(viewerSide, intelView);
            if (viewerSide == localSide)
                model.SetAssetsIntel(intelView);
        }
    }

    private void SyncNavalObjectives()
    {
        if (NavalFrontService.Active == null) return;
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        if (level == null || level.seaLanes == null) return;
        for (int i = 0; i < model.Links.Count; i++)
        {
            Link l = model.Links[i];
            if (!l.IsSeaOrAirFallback || !model.TryGetZone(l.ZoneA, out Zone za) || !model.TryGetZone(l.ZoneB, out Zone zb)) continue;
            if (za.Owner == 0 || zb.Owner == 0 || za.Owner == zb.Owner) continue;
            var mid = new GlobalPosition((za.X + zb.X) * 0.5f, 0f, (za.Z + zb.Z) * 0.5f);
            FactionHQ hqA = FindHqForSide(za.Owner), hqB = FindHqForSide(zb.Owner);
            if (hqA != null) NavalFrontService.Active.SetObjective(hqA, mid, NavalRole.Patrol);
            if (hqB != null) NavalFrontService.Active.SetObjective(hqB, mid, NavalRole.Screen);
        }
    }

    internal float KnownEnemyPower(byte side, float x, float z, float radius)
    {
        FactionHQ hq = FindHqForSide(side);
        return hq != null && ThreatPictureService.Active != null &&
            ThreatPictureService.Active.TryGetAreaIntel(hq.GetInstanceID(), x, z, radius, out AreaIntel intel) && (intel.Scouted || intel.Power > 0f)
            ? intel.Power : float.NaN;
    }

    internal FactionHQ FindHqForSide(byte side)
    {
        if (side == 0) return null;
        if (sideHqCache.TryGetValue(side, out FactionHQ cached) && cached != null)
            return cached;
        FactionHQ found = FactionSideMap.FindHqForSide(side);
        if (found != null) sideHqCache[side] = found;
        return found;
    }

    private WarBattleFlare[] CopyActiveFlares()
    {
        IReadOnlyList<WarBattleFlare> f = model.Flares;
        if (f.Count == 0) return Array.Empty<WarBattleFlare>();
        var copy = new WarBattleFlare[f.Count];
        for (int i = 0; i < f.Count; i++) copy[i] = f[i];
        return copy;
    }

    private int ComputeFrontMetaHash()
    {
        unchecked
        {
            int h = 17;
            for (int i = 0; i < model.Fronts.Count; i++)
            {
                Front f = model.Fronts[i];
                WarDirective d = f.Directive;
                h = h * 31 + f.Id;
                h = h * 31 + f.Side;
                h = h * 31 + f.HqZoneId;
                h = h * 31 + (int)f.Posture;
                h = h * 31 + (int)f.Aggressiveness;
                h = h * 31 + (int)d.Intent;
                h = h * 31 + (int)d.Priority;
                h = h * 31 + (int)d.Support;
                h = h * 31 + d.ObjectiveId;
                h = h * 31 + (d.AirAssault ? 1 : 0);
                h = h * 31 + (f.HqAlive ? 1 : 0);
                h = h * 31 + f.CommanderId;
                h = h * 31 + (int)f.CommanderTrait;
                h = h * 31 + (int)MathF.Round(f.FrozenUntilGameTime);
                h = h * 31 + (f.IsPlayerDrawn ? 1 : 0);
                h = h * 31 + (f.IsFallbackLine ? 2 : 0);
                h = h * 31 + (f.ExecutePlan ? 4 : 0);
                h = h * 31 + f.AssignedGeneralId;
                h = h * 31 + (f.ControlPoints != null ? f.ControlPoints.Length : 0);
                h = h * 31 + (int)MathF.Round(f.EntrenchAvg01 * 20f);
                h = h * 31 + (f.PlanSentence != null ? StringComparer.Ordinal.GetHashCode(f.PlanSentence) : 0);
            }
            return h;
        }
    }

    private int ComputeGroupsStructHash()
    {
        unchecked
        {
            int h = 17 + model.Groups.Count * 31;
            for (int i = 0; i < model.Groups.Count; i++)
            {
                BattleGroup g = model.Groups[i];
                h = h * 31 + g.Id + g.Side * 7 + g.FrontId * 13 + g.FrontSlotIndex * 17 + g.TargetZoneId * 19;
                h = h * 31 + (int)g.Template * 5 + (int)g.Mission * 23 + (int)g.Stance * 29;
                h = h * 31 + g.MaxCount + g.LeaderUnitId * 3 + g.UnitIds.Length * 11 + g.SpottedByMask * 37;
            }
            return h;
        }
    }

    private int ComputeAirPackagesStructHash()
    {
        unchecked
        {
            int h = 17 + model.AirPackages.Count * 31;
            for (int i = 0; i < model.AirPackages.Count; i++)
            {
                WarAirPackage p = model.AirPackages[i];
                h = h * 31 + p.Id + p.Side * 7 + (int)p.Kind * 13 + p.TargetFrontId * 17 + p.TargetZoneId * 19;
                h = h * 31 + p.BaseZoneId * 5 + p.PlannedCount * 11 + p.LeaderUnitId * 3 + (p.PlayerOrdered ? 1 : 0) + p.SpottedByMask * 37;
            }
            return h;
        }
    }

    private int ComputeAirDoctrinesHash()
    {
        unchecked
        {
            int h = 17 + model.AirDoctrines.Count * 31;
            for (int i = 0; i < model.AirDoctrines.Count; i++)
            {
                WarAirDoctrineState d = model.AirDoctrines[i];
                h = h * 31 + d.Side + (int)d.Priority * 7 + (int)d.FormationSize * 13;
                if (model.TryGetAirDoctrineTelemetry(d.Side, out WarAirDoctrineSnapshot tel))
                    h = h * 31 + tel.MaxAircraft * 17 + tel.ReadyAirframesFixed * 23 + tel.ReadyAirframesRotary * 29;
            }
            return h;
        }
    }

    private int ComputeGeneralsStructHash()
    {
        unchecked
        {
            int h = 17 + model.Generals.Count * 31;
            for (int i = 0; i < model.Generals.Count; i++)
            {
                WarGeneral g = model.Generals[i];
                h = h * 31 + g.Id + (int)g.AttachmentKind * 7 + g.AttachmentTargetId * 13 + (int)g.Status * 19 + g.PhysicalUnitId;
            }
            return h;
        }
    }

    private int ComputeReconHash()
    {
        unchecked
        {
            int h = 17 + model.ReconZones.Count * 31;
            for (int i = 0; i < model.ReconZones.Count; i++)
            {
                WarReconZone rz = model.ReconZones[i];
                h = h * 31 + rz.ViewerSide + rz.ZoneId * 7 + rz.EstimatedUnitsMin * 13 + rz.EstimatedUnitsMax * 17 +
                    (int)MathF.Round(rz.Confidence01 * 20f) + rz.TrenchStage * 3 + rz.UrbanTier * 5 + rz.IntactNests;
            }
            return h;
        }
    }

    private int ComputeAssetsIntelHash()
    {
        unchecked
        {
            int h = 17;
            bool hashedAnySide = false;
            for (byte s = 1; s < MaxTrackedSides; s++)
            {
                if (!model.SideStates.ContainsKey(s)) continue;
                hashedAnySide = true;
                WarTheaterAssetsIntelView a = model.GetAssetsIntelForSide(s);
                h = h * 31 + s + a.NavalPatrols * 3 + a.NavalScreens * 7 + a.FriendlyAirSorties * 13 +
                    a.EnemyAirSpotted * 17 + a.ActiveTrenchLines * 23 + a.ActiveUrbanSieges * 29;
            }
            if (!hashedAnySide)
            {
                WarTheaterAssetsIntelView a = model.AssetsIntel;
                h = h * 31 + a.NavalPatrols * 3 + a.NavalScreens * 7 + a.FriendlyAirSorties * 13 +
                    a.EnemyAirSpotted * 17 + a.ActiveTrenchLines * 23 + a.ActiveUrbanSieges * 29;
            }
            return h;
        }
    }
    private int ComputeSidesHash()
    {
        unchecked
        {
            IReadOnlyDictionary<byte, WarSideState> sides = model.SideStates;
            int h = 17 + sides.Count;
            foreach (KeyValuePair<byte, WarSideState> kv in sides)
            {
                WarSideState st = kv.Value;
                h = h * 31 + st.Side + (int)MathF.Round(st.Morale * 10f) + (int)st.Doctrine * 7;
                h = h * 31 + st.Focus.ActiveFocusId + st.Focus.CompletedMask.GetHashCode();
                h = h * 31 + st.Production.IntactFactories * 3 + st.Production.DamagedFactories * 5 +
                    (int)MathF.Round(st.Production.SyntheticCapacity * 100f) +
                    (int)MathF.Round(st.Production.IndustrialEfficiencyPct * 10f) * 7;
                for (int c = 0; c < WarCategoryProduction.CategoryCount; c++)
                    h = h * 31 + st.Production.Points[c] + st.Production.CategoryStocks[c] * 7;
                h = h * 31 + (int)MathF.Round(st.Economy.GdpMillions) + (int)MathF.Round(st.Economy.Funds) + st.Economy.ManpowerCasualties;
                h = h * 31 + (int)MathF.Floor(st.Economy.NextHistorySampleAt);
            }
            return h;
        }
    }
    private int ComputeContractsHash() { unchecked { int h = 17 + model.Contracts.Count; for (int i = 0; i < model.Contracts.Count; i++) { WarContract c = model.Contracts[i]; h = h * 31 + c.Id + (int)c.Status * 7 + (int)MathF.Round(c.Progress * 20f) + c.AcceptedByPlayerId.GetHashCode(); } return h; } }
    private int ComputeWorldEventHash() { unchecked { WarWorldEvent ev = model.ActiveWorldEvent; return ev == null ? 0 : 17 + (ev.Id != null ? StringComparer.Ordinal.GetHashCode(ev.Id) : 0) + ev.TargetSide * 31 + (int)MathF.Round(ev.StartedAt); } }
    private int ComputeFlaresHash() { unchecked { int h = 17 + model.Flares.Count * 31; for (int i = 0; i < model.Flares.Count; i++) h = h * 31 + model.Flares[i].ZoneId * 13 + (int)MathF.Round(model.Flares[i].UntilGameTime); return h; } }

    private int ComputeStructuralHash()
    {
        unchecked
        {
            int h = 17 + model.GraphId * 31;
            // Only what a delta cannot carry: GraphId, command seats, and offensive creation/cancellation.
            for (byte s = 1; s < MaxTrackedSides; s++) { GeneralSeatState seat = commands.GetOrCreateSeat(s); h = h * 31 + (seat.HasPlayerSeat ? 1 : 0) + (seat.SeatLocked ? 2 : 0) + seat.HolderPlayerId.GetHashCode(); }
            for (int i = 0; i < model.Offensives.Count; i++) { Offensive o = model.Offensives[i]; h = h * 31 + o.Id + o.FrontId * 7 + o.PathZoneIds.Length + (o.IsAirAssault ? 1 : 0); }
            return h;
        }
    }

    bool IWarCommandPort.Available => IsAvailable();
    int IWarCommandPort.Revision => model.Revision;
    int IWarCommandPort.TopologyRevision => model.TopologyRevision;
    int IWarCommandPort.CountersRevision => model.CountersRevision;
    float IWarCommandPort.GameTime => model.GameTime;

    WarSnapshotView IWarCommandPort.Snapshot
    {
        get
        {
            model.LocalViewerSide = GetLocalSide();
            return model.ToSnapshotView();
        }
    }

    WarSnapshotView IWarCommandPort.ViewerSnapshot
    {
        get
        {
            byte side = GetLocalSide();
            model.LocalViewerSide = side;
            return GameAccess.IsServer() ? model.ToViewerSnapshotView(side) : model.ToSnapshotView();
        }
    }

    bool IWarCommandPort.TryGetZone(int zoneId, out WarZoneView zone) => model.TryGetZoneView(zoneId, out zone);
    bool IWarCommandPort.TryGetPool(byte side, out WarPoolView pool) => model.TryGetPoolView(side, out pool);
    void IWarCommandPort.ResetScene() => ResetForScene();
    bool IWarCommandPort.IsClusteredGroundUnit(uint persistentId) => GroundControlBridge.IsClusteredGroundUnit(persistentId);

    byte IWarCommandPort.LocalSide => GetLocalSide();
    WarSeatView IWarCommandPort.GetSeat(byte side) => GetSeatView(side);
    WarOrderResult IWarCommandPort.TakeSeat() => TakeSeatLocal();
    WarOrderResult IWarCommandPort.ReleaseSeat() => ReleaseSeatLocal();
    WarOrderResult IWarCommandPort.AppointSeat(ulong playerId) => AppointSeatLocal(playerId);
    WarOrderResult IWarCommandPort.SetSeatLocked(bool locked) => SetSeatLockedLocal(locked);
    WarOrderPreview IWarCommandPort.PreviewOrder(WarOrder order) => PreviewOrderLocal(order);
    WarOrderResult IWarCommandPort.SubmitOrder(WarOrder order) => SubmitOrderLocal(order);

    WarStockpileUnitView[] IWarCommandPort.ReadStockpile(byte side) => ReadStockpileView(side);
    WarBrigadeTemplateStatusView[] IWarCommandPort.ReadBrigadeTemplates(byte side) => ReadBrigadeTemplatesView(side);
    WarGeneralView[] IWarCommandPort.ReadGenerals(byte side) => ReadGeneralsView(side);
    WarIntelFowView IWarCommandPort.ReadIntelFow(byte side) => ReadIntelFowView(side);
    WarOrderResult IWarCommandPort.DeployBrigade(WarBrigadeTemplate template, int spawnZoneId, int assignFrontId, bool allowEmergencyBuy) =>
        DeployBrigadeLocal(template, spawnZoneId, assignFrontId, allowEmergencyBuy);
    WarOrderResult IWarCommandPort.CommandBrigade(int brigadeId, WarBrigadeMission mission, int targetId, WarBrigadeStance stance, float microX, float microZ, int focusUnitId) =>
        CommandBrigadeLocal(brigadeId, mission, targetId, stance, microX, microZ, focusUnitId);
    WarOrderResult IWarCommandPort.RejoinFront(int brigadeId) => RejoinFrontLocal(brigadeId);
    WarOrderResult IWarCommandPort.DrawFrontLine(int frontIdOrZero, bool isFallback, WarPoint[] points) => DrawFrontLineLocal(frontIdOrZero, isFallback, points);
    WarOrderResult IWarCommandPort.DeleteFrontLine(int frontId) => DeleteFrontLineLocal(frontId);
    WarOrderResult IWarCommandPort.AssignGeneral(int generalId, WarGeneralAttachmentKind kind, int targetId) => AssignGeneralLocal(generalId, kind, targetId);
    WarOrderResult IWarCommandPort.FortifyZone(int zoneId) => FortifyZoneLocal(zoneId);

    WarGroupTemplateStatusView[] IWarCommandPort.ReadGroupTemplates(byte side) => ReadGroupTemplatesView(side);
    WarOrderResult IWarCommandPort.DeployGroup(WarGroupTemplate template, int spawnZoneId, int assignFrontId, bool allowEmergencyBuy) =>
        DeployGroupLocal(template, spawnZoneId, assignFrontId, allowEmergencyBuy);
    WarOrderResult IWarCommandPort.CommandGroups(int[] groupIds, WarGroupMission? mission, int targetId, WarGroupStance? stance) =>
        CommandGroupsLocal(groupIds, mission, targetId, stance);
    WarAirDoctrineView IWarCommandPort.ReadAirDoctrine(byte side) => ReadAirDoctrineLocal(side);
    WarOrderResult IWarCommandPort.LaunchAirPackage(WarAirPackageKind kind, int targetFrontId, int targetZoneId, int baseZoneId, WarFormationSize size) =>
        LaunchAirPackageLocal(kind, targetFrontId, targetZoneId, baseZoneId, size);
    WarOrderResult IWarCommandPort.SetAirDoctrine(byte side, WarAirPriority priority, WarFormationSize size) => SetAirDoctrineLocal(side, priority, size);
    WarOrderResult IWarCommandPort.ApplyEconomyPreset(byte side, WarEconomyPreset preset) => ApplyEconomyPresetLocal(side, preset);

    WarCategoryProductionView IWarCommandPort.ReadCategoryProduction(byte side) => ReadCategoryProductionView(side);
    WarOrderResult IWarCommandPort.AdjustCategoryAllocation(byte side, WarProductionCategory category, int deltaPoints) =>
        AdjustCategoryAllocationLocal(side, category, deltaPoints);
    WarEconomyTelemetryView IWarCommandPort.ReadEconomyTelemetry(byte side) => ReadEconomyTelemetryView(side);
    WarFocusTreeView IWarCommandPort.ReadFocusTree(byte side) => ReadFocusTreeView(side);
    WarOrderResult IWarCommandPort.StartFocus(byte side, int focusId) => StartFocusLocal(side, focusId);

    float IWarCommandPort.GetMorale(byte side) => model.GetMorale(side);
    WarDoctrine IWarCommandPort.GetDoctrine(byte side) => model.GetDoctrine(side);
    WarOrderResult IWarCommandPort.SetDoctrine(byte side, WarDoctrine doctrine) => SetDoctrineLocal(side, doctrine);
    float IWarCommandPort.GetOpsCostFactor(byte side) => WarTheaterRules.GetOpsCostFactor(model, side);
    WarOrderResult IWarCommandPort.AcceptContract(int contractId) => AcceptContractLocal(contractId);
    WarOrderResult IWarCommandPort.CancelContract(int contractId) => CancelContractLocal(contractId);

    bool IWarOpsHostPort.TrySpendPool(byte side, float cost) => TrySpendPoolHost(side, cost);
    void IWarOpsHostPort.AddOrUpdateEffect(WarEffectSpec spec) => AddOrUpdateEffectHost(spec);
    int IWarOpsHostPort.RemoveEffectsBySource(string sourceId) => RemoveEffectsBySourceHost(sourceId);
    void IWarOpsHostPort.EmitOpsContract(byte side, int zoneId, string sourceLabel, float x, float z) =>
        EmitOpsContractHost(side, zoneId, sourceLabel, x, z);

    private bool TrySpendPoolHost(byte side, float cost)
    {
        if (!GameAccess.IsServer() || !model.HasGraph || !WarSupplyLogic.TrySpendOpsPool(model, side, cost)) return false;
        MarkAndBroadcastOpsChange();
        return true;
    }

    private void AddOrUpdateEffectHost(WarEffectSpec spec)
    {
        if (!GameAccess.IsServer() || !model.HasGraph) return;
        // On a sector all but early warning counts for whoever attacks it: a mission against an enemy in the caller's own must not weaken it.
        if (spec.TargetKind == WarEffectTargetKind.Zone && spec.Stat != "early_warning" &&
            WarTheaterRules.TryParseOpsEmitterSide(spec.SourceId, out byte caller) && model.TryGetZone(spec.TargetId, out Zone own) && own.Owner == caller) return;
        bool isNewSpaceDenial = spec.TargetKind == WarEffectTargetKind.Side &&
            string.Equals(spec.Stat, "space_denial", StringComparison.OrdinalIgnoreCase) &&
            spec.TargetId > 0 && spec.TargetId <= byte.MaxValue &&
            !HasActiveSideStat(spec.TargetId, "space_denial");
        model.AddOrUpdateEffect(new Effect(spec.Id != 0 ? spec.Id : nextOpsEffectId++, spec.SourceId, spec.TargetKind,
            spec.TargetId, spec.Stat, spec.Op, spec.Factor, spec.UntilGameTime, spec.Label));
        if (isNewSpaceDenial)
            ApplySatLossMorale((byte)spec.TargetId);
        MarkAndBroadcastOpsChange();
    }

    private int RemoveEffectsBySourceHost(string sourceId)
    {
        if (!GameAccess.IsServer() || !model.HasGraph) return 0;
        byte satVictim = 0;
        if (!string.IsNullOrEmpty(sourceId) && sourceId.IndexOf("sat", StringComparison.OrdinalIgnoreCase) >= 0)
            for (int i = 0; i < model.Effects.Count; i++)
                if (string.Equals(model.Effects[i].SourceId, sourceId, StringComparison.Ordinal) && model.Effects[i].TargetKind == WarEffectTargetKind.Side)
                { satVictim = (byte)model.Effects[i].TargetId; break; }
        int removed = model.RemoveEffectsBySource(sourceId);
        if (removed > 0)
        {
            if (satVictim != 0)
                ApplySatLossMorale(satVictim);
            MarkAndBroadcastOpsChange();
        }
        return removed;
    }

    private bool HasActiveSideStat(int targetSideId, string stat)
    {
        for (int i = 0; i < model.Effects.Count; i++)
        {
            Effect e = model.Effects[i];
            if (e.TargetKind == WarEffectTargetKind.Side && e.TargetId == targetSideId &&
                string.Equals(e.Stat, stat, StringComparison.OrdinalIgnoreCase) && !ZoneCaptureRules.IsExpired(e, model.GameTime))
                return true;
        }
        return false;
    }

    private void ApplySatLossMorale(byte satVictim)
    {
        if (satVictim == 0) return;
        WarTheaterRules.AdjustMorale(model, satVictim, -5f);
        foreach (byte s in model.SideStates.Keys) if (s != satVictim) WarTheaterRules.AdjustMorale(model, s, 4f);
        SyncSideMoraleEffects();
    }

    private void EmitOpsContractHost(byte side, int zoneId, string sourceLabel, float x, float z)
    {
        if (!GameAccess.IsServer() || !model.HasGraph || !Living) return;
        int hunts = model.Contracts.Count;
        WarTheaterRules.EmitOpsContract(model, side, zoneId, sourceLabel, x, z);
        // Said once for a new hunt: further missions from a zone already on the list are no news.
        bool fresh = model.Contracts.Count > hunts;
        string label = string.IsNullOrWhiteSpace(sourceLabel) ? "EW truck" : sourceLabel;
        string notice = "Enemy " + label + " active" + (model.TryGetZone(zoneId, out Zone zone) && !string.IsNullOrEmpty(zone.Name) ? " near " + zone.Name : string.Empty);
        if (fresh) NotifyPeers(s => s != 0 && s != side, HudTone.Caution, notice);
        if (fresh && side != GetLocalSide())
        {
            WarState.RecordCausalFeedback(notice, model.GameTime);
            if (!Application.isBatchMode && HudBus.Bound && GetLocalSide() != 0) HudBus.Notice("theater", HudTone.Caution, notice, null);
        }
        MarkAndBroadcastOpsChange();
    }

    private void TellSide(byte side, string sentence)
    {
        NotifyPeers(s => s == side, HudTone.Caution, sentence);
        if (side != GetLocalSide()) return;
        WarState.RecordCausalFeedback(sentence, model.GameTime);
        if (HudBus.Bound) HudBus.Notice("theater", HudTone.Caution, sentence, null);
    }

    private void MarkAndBroadcastOpsChange()
    {
        // One operation can spend points and change several effects. Publish the
        // final state on the next Update without postponing the periodic full sync.
        model.MarkDirty();
        opsPending = true;
    }

    internal byte LocalSide => GetLocalSide();
    private byte GetLocalSide() => GameAccess.TryGetLocalFaction(out FactionHQ hq) ? sideMap.SideOf(hq) : (byte)0;

    private WarSeatView GetSeatView(byte side)
    {
        if (side == 0) return new WarSeatView(0, false, string.Empty, 0UL, false, false);
        ulong localId = LocalPlayerId();
        if (GameAccess.IsServer()) return commands.GetSeatView(side, localId, GameManager.gameState == GameState.Multiplayer);
        if (remoteSeats.TryGetValue(side, out WarSeatSnapshot rs))
            return new WarSeatView(
                side,
                rs.HasPlayerSeat,
                rs.HolderName,
                rs.HolderPlayerId,
                (!rs.HasPlayerSeat && !rs.SeatLocked) || rs.HolderPlayerId == localId,
                false,
                rs.SeatLocked);
        return new WarSeatView(side, false, string.Empty, 0UL, true, false, false);
    }

    private WarOrderResult TakeSeatLocal()
    {
        byte side = GetLocalSide();
        if (side == 0) return new WarOrderResult(false, "Join a faction to claim the command seat");
        if (!GameAccess.IsServer()) return SendRemoteOrder(new WarOrderMessage { Action = (byte)WarOrderAction.TakeSeat, Side = side }, "Command seat requested");
        (ulong id, string name) = LocalIdentity();
        WarOrderResult r = commands.TakeSeat(side, id, name, generalAi, isHost: true); FinishLocalAction(ref r); return r;
    }

    private WarOrderResult SetSeatLockedLocal(bool locked)
    {
        byte side = GetLocalSide();
        if (side == 0) return new WarOrderResult(false, "No faction selected");
        if (!GameAccess.IsServer()) return new WarOrderResult(false, "Only the host can lock or unlock the command seat");
        (ulong id, _) = LocalIdentity();
        WarOrderResult r = commands.SetSeatLocked(side, id, isHost: true, locked);
        FinishLocalAction(ref r);
        return r;
    }

    private WarOrderResult ReleaseSeatLocal()
    {
        byte side = GetLocalSide();
        if (side == 0) return new WarOrderResult(false, "No faction selected");
        if (!GameAccess.IsServer()) return SendRemoteOrder(new WarOrderMessage { Action = (byte)WarOrderAction.ReleaseSeat, Side = side }, "Seat release requested");
        (ulong id, _) = LocalIdentity();
        WarOrderResult r = commands.ReleaseSeat(side, id, isHost: true, generalAi); FinishLocalAction(ref r); return r;
    }

    private WarOrderResult AppointSeatLocal(ulong targetPlayerId)
    {
        byte side = GetLocalSide();
        if (side == 0) return new WarOrderResult(false, "No faction selected");
        if (!GameAccess.IsServer()) return new WarOrderResult(false, "Only the host can appoint the command seat");
        WarOrderResult r = AppointSeatHost(side, targetPlayerId, true);
        FinishLocalAction(ref r); return r;
    }

    private WarOrderPreview PreviewOrderLocal(WarOrder order) => WarOrders.PreviewOrder(model, generalAi, order);

    private WarOrderResult SubmitOrderLocal(WarOrder order)
    {
        byte side = GetLocalSide();
        if (side == 0 || (order.Side != 0 && order.Side != side))
            return new WarOrderResult(false, "Select a front in your faction");
        order.Side = side;
        if (!GameAccess.IsServer())
        {
            WarOrderPreview preview = PreviewOrderLocal(order);
            if (!preview.Valid) return new WarOrderResult(false, preview.SummaryLine);
            return SendRemoteOrder(new WarOrderMessage
            {
                Action = (byte)WarOrderAction.ExecuteOrder, Side = order.Side, Verb = (byte)order.Verb, FrontId = order.FrontId,
                ZoneId = order.ZoneId, RegimentId = order.RegimentId, TargetFrontId = order.TargetFrontId,
                Posture = (byte)order.Posture, Aggressiveness = (byte)order.Aggressiveness, IsAirAssault = order.IsAirAssault,
                Directive = order.Directive, GroupIds = order.GroupIds,
            }, "Order sent. Awaiting command");
        }
        (ulong id, _) = LocalIdentity();
        WarOrderResult r = ExecuteOrderHost(id, GameManager.gameState == GameState.SinglePlayer, order);
        FinishLocalAction(ref r); return r;
    }

    private WarOrderResult ExecuteOrderHost(ulong actorId, bool isSingleplayer, WarOrder order)
    {
        WarOrderResult r = commands.ExecuteOrder(model, generalAi, actorId, isSingleplayer, order);
        if (r.Accepted && order.GroupIds is { Length: > 0 })
            CommandGroupsHost(order.Side, actorId, isSingleplayer, order.GroupIds, WarGroupMission.Frontline, order.FrontId, null);
        return r;
    }

    private WarOrderResult SetDoctrineLocal(byte side, WarDoctrine doctrine)
    {
        byte localSide = GetLocalSide();
        if (side == 0) side = localSide;
        if (side == 0 || side != localSide) return new WarOrderResult(false, "Join the faction to set doctrine");
        if (!GameAccess.IsServer()) return SendRemoteOrder(new WarOrderMessage { Action = (byte)WarOrderAction.SetDoctrine, Side = side, Doctrine = (byte)doctrine }, "Doctrine order sent");
        WarOrderResult res = commands.SetDoctrine(model, side, LocalPlayerId(), GameManager.gameState == GameState.SinglePlayer, doctrine);
        if (res.Accepted) sideEconomyForceSync = true;
        FinishLocalAction(ref res);
        return res;
    }

    private WarGeneralView[] ReadGeneralsView(byte side) =>
        WarReconIntel.BuildGeneralsView(model, side, GetLocalSide());

    private WarIntelFowView ReadIntelFowView(byte side) =>
        WarReconIntel.BuildIntelFowView(model, side != 0 ? side : GetLocalSide());

    private WarOrderResult DeployGroupLocal(
        WarGroupTemplate template, int spawnZoneId, int assignFrontId, bool allowEmergencyBuy)
    {
        byte side = GetLocalSide();
        if (side == 0) return new WarOrderResult(false, "Join a faction to deploy battle groups");
        if (!GameAccess.IsServer())
            return SendRemoteOrder(new WarOrderMessage
            {
                Action = (byte)WarOrderAction.DeployGroup,
                Side = side,
                Template = (byte)template,
                ZoneId = spawnZoneId,
                FrontId = assignFrontId,
                Flag = allowEmergencyBuy,
            }, "Deploying battle group");
        WarOrderResult r = commands.DeployGroup(
            model, side, LocalPlayerId(), GameManager.gameState == GameState.SinglePlayer,
            template, spawnZoneId, assignFrontId, allowEmergencyBuy, DeployGroupHost);
        FinishLocalAction(ref r);
        return r;
    }

    private WarOrderResult CommandGroupsLocal(int[] groupIds, WarGroupMission? mission, int targetId, WarGroupStance? stance)
    {
        byte side = GetLocalSide();
        if (side == 0) return new WarOrderResult(false, "Join a faction to command battle groups");
        if (!GameAccess.IsServer())
            return SendRemoteOrder(new WarOrderMessage
            {
                Action = (byte)WarOrderAction.CommandGroup,
                Side = side,
                GroupIds = groupIds,
                Mission = mission.HasValue ? (byte)mission.Value : WarNet.KeepOwn,
                ZoneId = targetId,
                Stance = stance.HasValue ? (byte)stance.Value : WarNet.KeepOwn,
            }, "Sending battle group order");
        WarOrderResult r = CommandGroupsHost(
            side, LocalPlayerId(), GameManager.gameState == GameState.SinglePlayer, groupIds, mission, targetId, stance);
        FinishLocalAction(ref r);
        return r;
    }

    private WarOrderResult CommandGroupsHost(
        byte side, ulong actorId, bool isSingleplayer, int[] groupIds, WarGroupMission? mission, int targetId, WarGroupStance? stance) =>
        commands.CommandGroups(model, side, actorId, isSingleplayer, groupIds, mission, targetId, stance,
            groupId => GroundControlBridge.WakeGroup(groupId, clearHoldPosition: true));

    private WarAirDoctrineView ReadAirDoctrineLocal(byte side)
    {
        if (side == 0 || !IsAvailable())
            return new WarAirDoctrineView(side, WarAirPriority.Balanced, WarFormationSize.Flight4);
        bool airDirectorReady = airDirector != null && (airDirector is not UnityEngine.Object airObj || airObj != null);
        if (GameAccess.IsServer() && airDirectorReady)
            return airDirector.ReadDoctrineView(model, sideMap, side);

        WarAirDoctrineState doc = model.TryGetAirDoctrine(side, out WarAirDoctrineState existing)
            ? existing
            : new WarAirDoctrineState(side);
        int activePkgs = 0;
        int activeAir = 0;
        for (int i = 0; i < model.AirPackages.Count; i++)
        {
            WarAirPackage p = model.AirPackages[i];
            if (p.Side != side || p.AliveCount <= 0) continue;
            activePkgs++;
            activeAir += p.AliveCount;
        }
        int maxAc = 16, readyFixed = 0, readyRotary = 0;
        if (model.TryGetAirDoctrineTelemetry(side, out WarAirDoctrineSnapshot tel))
        {
            if (tel.MaxAircraft > 0) maxAc = tel.MaxAircraft;
            readyFixed = tel.ReadyAirframesFixed;
            readyRotary = tel.ReadyAirframesRotary;
        }
        return new WarAirDoctrineView(
            side, doc.Priority, doc.FormationSize, activePkgs, activeAir,
            maxAircraft: maxAc,
            readyAirframesFixed: readyFixed,
            readyAirframesRotary: readyRotary);
    }

    private WarOrderResult LaunchAirPackageLocal(
        WarAirPackageKind kind, int targetFrontId, int targetZoneId, int baseZoneId, WarFormationSize size)
    {
        byte side = GetLocalSide();
        if (side == 0) return new WarOrderResult(false, "Join a faction to launch air packages");
        if (!GameAccess.IsServer())
            return SendRemoteOrder(new WarOrderMessage
            {
                Action = (byte)WarOrderAction.LaunchAirPackage,
                Side = side,
                AirPackageKind = (byte)kind,
                FrontId = targetFrontId,
                ZoneId = targetZoneId,
                BaseZoneId = baseZoneId,
                FormationSize = (byte)size,
            }, "Launching air package");
        WarOrderResult r = LaunchAirPackageHost(
            side, LocalPlayerId(), GameManager.gameState == GameState.SinglePlayer, kind, targetFrontId, targetZoneId, baseZoneId, size);
        FinishLocalAction(ref r);
        return r;
    }

    private WarOrderResult LaunchAirPackageHost(
        byte side, ulong actorId, bool isSingleplayer,
        WarAirPackageKind kind, int targetFrontId, int targetZoneId, int baseZoneId, WarFormationSize size)
    {
        if (!GameAccess.IsServer() || !model.HasGraph)
            return new WarOrderResult(false, "Theater not active");
        if (!Living || commands.SeatsClosed)
            return new WarOrderResult(false, "Living war is off. STR only watches this mission");
        if (airDirector == null || (airDirector is UnityEngine.Object airObj && airObj == null))
            return new WarOrderResult(false, "Air director not active");
        if (kind > WarAirPackageKind.HeloAirAssault)
            return new WarOrderResult(false, "Unknown air package kind");
        if (!commands.EnsureSeatAuthority(side, actorId, isSingleplayer, generalAi, out WarOrderResult denied))
            return denied;

        WarFormationSize chosenSize = size switch
        {
            WarFormationSize.Pair2 => WarFormationSize.Pair2,
            WarFormationSize.Flight4 => WarFormationSize.Flight4,
            WarFormationSize.Package6 => WarFormationSize.Package6,
            _ => model.TryGetAirDoctrine(side, out WarAirDoctrineState doc) ? doc.FormationSize : WarFormationSize.Flight4,
        };
        return airDirector.TryLaunchPackage(
            model, sideMap, side, kind, targetFrontId, targetZoneId, baseZoneId, chosenSize, playerOrdered: true);
    }

    private WarOrderResult SetAirDoctrineLocal(byte side, WarAirPriority priority, WarFormationSize size)
    {
        byte localSide = GetLocalSide();
        if (side == 0) side = localSide;
        if (side == 0 || side != localSide)
            return new WarOrderResult(false, "Join the faction to set air doctrine");
        if (!GameAccess.IsServer())
            return SendRemoteOrder(new WarOrderMessage
            {
                Action = (byte)WarOrderAction.SetAirDoctrine,
                Side = side,
                AirPriority = (byte)priority,
                FormationSize = (byte)size,
            }, "Updating air doctrine");
        WarOrderResult r = commands.SetAirDoctrine(
            model, side, LocalPlayerId(), GameManager.gameState == GameState.SinglePlayer, priority, size, SetAirDoctrineHost);
        FinishLocalAction(ref r);
        return r;
    }

    private WarOrderResult SetAirDoctrineHost(byte side, WarAirPriority priority, WarFormationSize size) =>
        airDirector != null
            ? airDirector.SetDoctrine(model, side, priority, size)
            : ApplyAirDoctrineFallback(side, priority, size);

    private WarOrderResult ApplyAirDoctrineFallback(byte side, WarAirPriority priority, WarFormationSize size)
    {
        WarAirDoctrineState doc = model.GetOrCreateAirDoctrine(side);
        doc.Priority = priority;
        doc.FormationSize = size;
        model.MarkCountersDirty();
        return new WarOrderResult(true, $"Air doctrine: {priority} ({(int)size}-ship)");
    }

    private WarOrderResult ApplyEconomyPresetLocal(byte side, WarEconomyPreset preset)
    {
        byte localSide = GetLocalSide();
        if (side == 0) side = localSide;
        if (side == 0 || side != localSide)
            return new WarOrderResult(false, "Join the faction to apply economy preset");
        if (!GameAccess.IsServer())
            return SendRemoteOrder(new WarOrderMessage
            {
                Action = (byte)WarOrderAction.ApplyEconomyPreset,
                Side = side,
                EconomyPreset = (byte)preset,
            }, "Applying economy preset");
        WarOrderResult r = commands.ApplyEconomyPreset(
            model, side, LocalPlayerId(), GameManager.gameState == GameState.SinglePlayer, preset);
        if (r.Accepted) sideEconomyForceSync = true;
        FinishLocalAction(ref r);
        return r;
    }

    // PHASE-2C-REMOVE: legacy brigade deploy forwards to unified Battle Group deploy.
    private WarOrderResult DeployBrigadeLocal(
        WarBrigadeTemplate template, int spawnZoneId, int assignFrontId, bool allowEmergencyBuy) =>
        DeployGroupLocal(WarBrigadeCatalog.MapLegacyTemplate(template), spawnZoneId, assignFrontId, allowEmergencyBuy);

    // PHASE-2C-REMOVE: legacy brigade command forwards to unified Battle Group command.
    private WarOrderResult CommandBrigadeLocal(
        int brigadeId,
        WarBrigadeMission mission,
        int targetId,
        WarBrigadeStance stance,
        float microX,
        float microZ,
        int focusUnitId)
    {
        WarGroupMission mappedMission = mission switch
        {
            WarBrigadeMission.Fallback => WarGroupMission.Fallback,
            WarBrigadeMission.Garrison => WarGroupMission.Garrison,
            WarBrigadeMission.Reserve => WarGroupMission.Reserve,
            _ => WarGroupMission.Frontline,
        };
        WarGroupStance mappedStance = stance switch
        {
            WarBrigadeStance.Aggressive => WarGroupStance.Aggressive,
            WarBrigadeStance.Defensive => WarGroupStance.Defensive,
            WarBrigadeStance.HoldFire => WarGroupStance.HoldFire,
            _ => WarGroupStance.Balanced,
        };
        return CommandGroupsLocal(new[] { brigadeId }, mappedMission, targetId, mappedStance);
    }

    private WarOrderResult RejoinFrontLocal(int brigadeId)
    {
        byte side = GetLocalSide();
        if (side == 0) return new WarOrderResult(false, "Join a faction first");
        if (!GameAccess.IsServer())
            return SendRemoteOrder(new WarOrderMessage
            {
                Action = (byte)WarOrderAction.RejoinFront,
                Side = side,
                BrigadeId = brigadeId,
            }, "Returning brigade to front");
        WarOrderResult r = commands.RejoinFront(model, side, LocalPlayerId(), GameManager.gameState == GameState.SinglePlayer, brigadeId);
        FinishLocalAction(ref r);
        return r;
    }

    private WarOrderResult DrawFrontLineLocal(int frontIdOrZero, bool isFallback, WarPoint[] points)
    {
        byte side = GetLocalSide();
        if (side == 0) return new WarOrderResult(false, "Join a faction first");
        if (!GameAccess.IsServer())
            return SendRemoteOrder(new WarOrderMessage
            {
                Action = (byte)WarOrderAction.DrawFrontLine,
                Side = side,
                FrontId = frontIdOrZero,
                Flag = isFallback,
                ControlPoints = Front.ClampControlPoints(points),
            }, "Drawing front line");
        WarOrderResult r = commands.DrawFrontLine(
            model, side, LocalPlayerId(), GameManager.gameState == GameState.SinglePlayer, frontIdOrZero, isFallback, points);
        FinishLocalAction(ref r);
        return r;
    }

    private WarOrderResult DeleteFrontLineLocal(int frontId)
    {
        byte side = GetLocalSide();
        if (side == 0) return new WarOrderResult(false, "Join a faction first");
        if (!GameAccess.IsServer())
            return SendRemoteOrder(new WarOrderMessage
            {
                Action = (byte)WarOrderAction.DeleteFrontLine,
                Side = side,
                FrontId = frontId,
            }, "Deleting front line");
        WarOrderResult r = commands.DeleteFrontLine(
            model, side, LocalPlayerId(), GameManager.gameState == GameState.SinglePlayer, frontId, generalAi);
        FinishLocalAction(ref r);
        return r;
    }

    private WarOrderResult AssignGeneralLocal(int generalId, WarGeneralAttachmentKind kind, int targetId)
    {
        byte side = GetLocalSide();
        if (side == 0) return new WarOrderResult(false, "Join a faction first");
        if (!GameAccess.IsServer())
            return SendRemoteOrder(new WarOrderMessage
            {
                Action = (byte)WarOrderAction.AssignGeneral,
                Side = side,
                GeneralId = generalId,
                AttachmentKind = (byte)kind,
                AttachmentTargetId = targetId,
            }, "Assigning commander");
        WarOrderResult r = AssignGeneralHost(side, LocalPlayerId(), GameManager.gameState == GameState.SinglePlayer, generalId, kind, targetId);
        FinishLocalAction(ref r);
        return r;
    }

    private WarOrderResult AssignGeneralHost(
        byte side, ulong actorId, bool isSingleplayer, int generalId, WarGeneralAttachmentKind kind, int targetId)
    {
        bool requiresAir = false;
        WarGeneral g = model.FindGeneral(generalId);
        if (g != null && kind != WarGeneralAttachmentKind.Unassigned && TryResolveAssignmentDest(side, kind, targetId, out float destX, out float destZ))
            requiresAir = WarGeneralTransitService.RequiresAirTransit(model, g, destX, destZ);

        WarOrderResult res = commands.AssignGeneral(model, side, actorId, isSingleplayer, generalId, kind, targetId, requiresAir);
        if (res.Accepted)
            generalTransit.Tick(model, FindHqForSide, IsPrimevaFaction, Time.time, routeScheduler);
        return res;
    }

    private bool TryResolveAssignmentDest(byte side, WarGeneralAttachmentKind kind, int targetId, out float x, out float z)
    {
        x = z = 0f;
        if (kind == WarGeneralAttachmentKind.Front)
        {
            Front fr = WarOrders.FindSideFront(model, side, targetId);
            if (fr != null && model.TryGetZone(fr.HqZoneId, out Zone hqZ)) { x = hqZ.X; z = hqZ.Z; return true; }
            if (fr != null && fr.ControlPoints != null && fr.ControlPoints.Length > 0)
            {
                int mid = fr.ControlPoints.Length / 2;
                x = fr.ControlPoints[mid].X; z = fr.ControlPoints[mid].Z; return true;
            }
            return false;
        }
        if (kind == WarGeneralAttachmentKind.TheaterHq)
        {
            for (int i = 0; i < model.Zones.Count; i++)
                if (model.Zones[i].Owner == side && (model.Zones[i].Kind == WarZoneKind.Airbase || i == model.Zones.Count - 1))
                { x = model.Zones[i].X; z = model.Zones[i].Z; return true; }
            return false;
        }
        if (model.TryGetZone(targetId, out Zone zn)) { x = zn.X; z = zn.Z; return true; }
        return false;
    }

    private WarOrderResult FortifyZoneLocal(int zoneId)
    {
        byte side = GetLocalSide();
        if (side == 0) return new WarOrderResult(false, "Join a faction first");
        if (!GameAccess.IsServer())
            return SendRemoteOrder(new WarOrderMessage
            {
                Action = (byte)WarOrderAction.FortifyZone,
                Side = side,
                ZoneId = zoneId,
            }, "Fortifying sector");
        WarOrderResult r = FortifyZoneHost(side, LocalPlayerId(), GameManager.gameState == GameState.SinglePlayer, zoneId);
        FinishLocalAction(ref r);
        return r;
    }

    private WarOrderResult FortifyZoneHost(byte side, ulong actorId, bool isSingleplayer, int zoneId)
    {
        return commands.FortifyZone(model, side, actorId, isSingleplayer, zoneId, (s, zId) =>
        {
            if (!model.TryGetZone(zId, out Zone z) || z.Owner != s)
                return new WarOrderResult(false, "Select an owned zone to fortify");
            FactionHQ hq = FindHqForSide(s);
            if (hq == null)
                return new WarOrderResult(false, "Faction HQ unavailable");

            float cityBonus = 1f;
            for (int i = 0; i < model.Generals.Count; i++)
            {
                WarGeneral g = model.Generals[i];
                if (g.Side == s && g.Status == WarGeneralStatus.Ready &&
                    g.AttachmentKind == WarGeneralAttachmentKind.City && g.AttachmentTargetId == zId)
                {
                    cityBonus = 1.5f;
                    break;
                }
            }

            if (ZoneGarrisonManager.Instance != null &&
                ZoneGarrisonManager.Instance.FortifyZone(zId, hq, 4, cityBonus))
            {
                return new WarOrderResult(true, $"Fortifying {z.Name} garrison{(cityBonus > 1f ? " (City Command bonus)" : "")}");
            }

            // Fallback domain defense boost if no urban shells exist in the zone.
            string src = "fortify:zone:" + z.Id;
            model.RemoveEffectsBySource(src);
            model.AddOrUpdateEffect(new Effect(
                model.AllocateEffectId(), src, WarEffectTargetKind.Zone, z.Id,
                "defense", WarEffectOp.Multiply, 1.20f, model.GameTime + 300f, $"Fortified {z.Name}"));
            return new WarOrderResult(true, $"Field fortifications ordered at {z.Name}");
        });
    }

    internal WarCategoryProductionView ReadCategoryProductionView(byte side) =>
        WarCategoryProduction.BuildView(model, side, FactoryOrdersEnabled());

    internal WarEconomyTelemetryView ReadEconomyTelemetryView(byte side) =>
        WarEconomyModel.BuildView(model, side);

    internal WarFocusTreeView ReadFocusTreeView(byte side) =>
        WarFocusTree.BuildView(model, side);

    internal WarOrderResult AdjustCategoryAllocationLocal(byte side, WarProductionCategory category, int delta)
    {
        byte localSide = GetLocalSide();
        if (side == 0) side = localSide;
        if (side == 0 || side != localSide)
            return new WarOrderResult(false, "Join the faction to adjust production");
        bool isSpHost = GameAccess.IsServer() && GameManager.gameState == GameState.SinglePlayer;
        if (!isSpHost)
        {
            WarSeatView seat = GetSeatView(side);
            if (!seat.HasPlayerSeat || !seat.LocalCanTake)
                return new WarOrderResult(false, "Take command to change output");
        }
        if (!GameAccess.IsServer())
            return SendRemoteOrder(new WarOrderMessage
            {
                Action = (byte)WarOrderAction.SetCategoryAllocation,
                Side = side,
                Category = (byte)category,
                FactoryChange = delta,
            }, "Updating production allocation");
        WarOrderResult result = commands.AdjustCategoryAllocation(
            model, side, LocalPlayerId(), GameManager.gameState == GameState.SinglePlayer, category, delta);
        if (result.Accepted) sideEconomyForceSync = true;
        FinishLocalAction(ref result);
        return result;
    }

    internal WarOrderResult StartFocusLocal(byte side, int focusId)
    {
        byte localSide = GetLocalSide();
        if (side == 0) side = localSide;
        if (side == 0 || side != localSide)
            return new WarOrderResult(false, "Join the faction to select a focus");
        bool isSpHost = GameAccess.IsServer() && GameManager.gameState == GameState.SinglePlayer;
        if (!isSpHost)
        {
            WarSeatView seat = GetSeatView(side);
            if (!seat.HasPlayerSeat || !seat.LocalCanTake)
                return new WarOrderResult(false, "Take command first");
        }
        if (!GameAccess.IsServer())
            return SendRemoteOrder(new WarOrderMessage
            {
                Action = (byte)WarOrderAction.StartFocus,
                Side = side,
                FocusId = focusId,
            }, "Starting national focus");
        WarOrderResult result = commands.StartFocus(
            model, side, LocalPlayerId(), GameManager.gameState == GameState.SinglePlayer, focusId);
        if (result.Accepted) sideEconomyForceSync = true;
        FinishLocalAction(ref result);
        return result;
    }

    private WarOrderResult AcceptContractLocal(int contractId)
    {
        byte side = GetLocalSide();
        if (side == 0) return new WarOrderResult(false, "Join a faction first");
        if (!GameAccess.IsServer()) return SendRemoteOrder(new WarOrderMessage { Action = (byte)WarOrderAction.AcceptContract, Side = side, ContractId = contractId }, "Contract accept sent");
        (ulong id, string name) = LocalIdentity();
        WarOrderResult res = commands.AcceptContract(model, side, contractId, id, name); FinishLocalAction(ref res); return res;
    }

    private WarOrderResult CancelContractLocal(int contractId)
    {
        byte side = GetLocalSide();
        if (side == 0) return new WarOrderResult(false, "Join a faction first");
        if (!GameAccess.IsServer()) return SendRemoteOrder(new WarOrderMessage { Action = (byte)WarOrderAction.CancelContract, Side = side, ContractId = contractId }, "Contract cancel sent");
        (ulong id, _) = LocalIdentity();
        WarOrderResult res = commands.CancelContract(model, side, contractId, id, isHost: true); FinishLocalAction(ref res); return res;
    }

    private WarOrderResult SendRemoteOrder(WarOrderMessage msg, string pendingText)
    {
        bool sent = net != null && net.SendOrderToServer(msg);
        return new WarOrderResult(sent, sent ? pendingText : "Not connected to host");
    }

    private void FinishLocalAction(ref WarOrderResult result)
    {
        // Every order verb ends here, so whichever one took the seat tells the pilot.
        result = commands.NoteSeatTaken(result);
        if (!string.IsNullOrEmpty(result.CausalSentence)) WarState.RecordCausalFeedback(result.CausalSentence, model.GameTime);
        if (result.Accepted)
        {
            PlayDuringFeedback();
            SyncGroupSteering();
            PublishChanges(Time.unscaledTime, forceSnapshot: false);
        }
        if (HudBus.Bound && !string.IsNullOrEmpty(result.CausalSentence))
            HudBus.Notice("theater", result.Accepted ? HudTone.Info : HudTone.Caution, result.CausalSentence, null);
    }

    private static void PlayDuringFeedback() { if (!Application.isBatchMode) ChatterBus.Chime(); }

    private bool HasSideZonesOrSeat(byte side)
    {
        for (int i = 0; i < model.Zones.Count; i++) if (model.Zones[i].Owner == side) return true;
        return commands.GetOrCreateSeat(side).HasPlayerSeat;
    }

    private static ulong LocalPlayerId() =>
        GameManager.GetLocalPlayer(out Player local) && local != null ? PlayerIdentity.Of(local) : (GameAccess.IsServer() ? 1UL : 0UL);

    private static (ulong Id, string Name) LocalIdentity()
    {
        if (GameManager.GetLocalPlayer(out Player local) && local != null)
        {
            string name = local.GetDisplayName(PlayerNameContext.Other);
            return (PlayerIdentity.Of(local), string.IsNullOrWhiteSpace(name) ? "Commander" : name);
        }
        return (GameAccess.IsServer() ? 1UL : 0UL, "Commander");
    }

    private WarOrderResult AppointSeatHost(byte side, ulong playerId, bool isHost)
    {
        if (!isHost) return new WarOrderResult(false, "Only the host can appoint the command seat");
        if (playerId == 0UL) return commands.AppointSeat(side, 0UL, string.Empty, true, generalAi);
        Player player = FindFactionPlayer(side, playerId);
        if (player == null) return new WarOrderResult(false, "Select a connected player in your faction");
        return commands.AppointSeat(side, playerId, player.GetDisplayName(PlayerNameContext.Other), true, generalAi);
    }

    // A disconnected or transferred commander must not keep the old faction's seat locked.
    private void ReleaseVacantSeats()
    {
        if (GameManager.gameState != GameState.Multiplayer) return;
        NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
        if (network == null || network.Server == null || !network.Server.Active) return;
        for (byte side = 1; side < MaxTrackedSides; side++)
        {
            GeneralSeatState seat = commands.GetOrCreateSeat(side);
            if (!seat.HasPlayerSeat || FindFactionPlayer(side, seat.HolderPlayerId) != null) continue;
            string holder = seat.HolderName; // releasing the seat clears it
            WarOrderResult released = commands.ReleaseSeat(side, seat.HolderPlayerId, true, generalAi);
            model.MarkDirty();
            // Held fronts start moving again now, so say why.
            if (released.Accepted) TellSide(side, holder + " left the command seat. Our AI general resumes command.");
        }
    }

    private Player FindFactionPlayer(byte side, ulong playerId)
    {
        if (GameManager.GetLocalPlayer(out Player local) && local != null && PlayerIdentity.Of(local) == playerId && SideOf(local.HQ) == side)
            return local;
        NetworkManagerNuclearOption netMgr = GameAccess.NetworkManagerOrNull;
        NetworkServer server = netMgr != null ? netMgr.Server : null;
        if (server != null && server.Active)
        {
            IReadOnlyList<INetworkPlayer> players = server.AuthenticatedPlayers;
            for (int i = 0; i < players.Count; i++)
                if (players[i] != null && players[i].IsConnected && players[i].TryGetPlayer<Player>(out Player p) &&
                    p != null && PlayerIdentity.Of(p) == playerId && SideOf(p.HQ) == side)
                    return p;
        }
        return null;
    }

    private bool IsAvailable() => MissionManager.IsRunning && model.HasGraph && (GameAccess.IsServer() || remoteSynced);
    private static float CurrentMissionTime() { MissionManager mm = NetworkSceneSingleton<MissionManager>.i; return mm != null ? mm.MissionTime : Time.timeSinceLevelLoad; }
}
