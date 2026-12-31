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
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain;

namespace BoscaliSummer.Features.Theater.Runtime;

/// <summary>
/// Host/client coordinator for the dynamic strategic sector war: zone &amp; sector capture hysteresis,
/// sector economy &amp; plant overlays, convoys, factories, AI &amp; player RTS army groups, named generals,
/// urban/trench hooks, contracts, and Protocol v14 multiplayer sync.
/// </summary>
[DefaultExecutionOrder(60)]
internal sealed partial class WarSpineService : MonoBehaviour, ISceneService, IWarCommandPort, IWarOpsHostPort
{
    internal static WarSpineService Active { get; private set; }

    private const float UpdateIntervalSeconds = 1.5f;
    private const float SideEconomyDeltaIntervalSeconds = 4.0f;
    private const int MaxTrackedSides = 16;
    private const int UnitSweepSliceBudget = 32;
    private static readonly long TickBudget = System.Diagnostics.Stopwatch.Frequency / 1000;

    private readonly WarModel model = new WarModel();
    private readonly WarGeneralAi generalAi = new WarGeneralAi();
    private readonly WarCommandController commands = new WarCommandController();
    private readonly WarSupplyLogistics supplyLogistics = new WarSupplyLogistics();
    private readonly WarGeneralTransitService generalTransit = new WarGeneralTransitService();
    private readonly WarSideMap sideMap = new WarSideMap();
    private readonly Dictionary<int, Airbase> zoneAirbases = new Dictionary<int, Airbase>(16);
    private readonly Dictionary<int, List<Building>> zoneBuildings = new Dictionary<int, List<Building>>(16);
    private readonly Dictionary<byte, WarSeatSnapshot> remoteSeats = new Dictionary<byte, WarSeatSnapshot>(4);
    private readonly List<WarZoneDelta> zoneDeltas = new List<WarZoneDelta>(32);
    private readonly List<WarLinkDelta> linkDeltaScratch = new List<WarLinkDelta>(64);
    private readonly List<WarSectorDelta> sectorDeltaScratch = new List<WarSectorDelta>(16);
    private readonly List<WarPoolSnapshot> poolScratch = new List<WarPoolSnapshot>(8);
    private readonly List<WarGroupDelta> groupDeltaScratch = new List<WarGroupDelta>(32);
    private readonly List<WarGeneralDelta> generalDeltaScratch = new List<WarGeneralDelta>(16);
    private readonly List<(Sector Sector, byte PrevOwner, byte NewOwner)> sectorFlipScratch = new List<(Sector, byte, byte)>(8);
    private readonly List<SectorEconomyOutput> econOutputScratch = new List<SectorEconomyOutput>(16);
    private readonly List<byte> sideListScratch = new List<byte>(4);
    private readonly List<int> clientClusterIdsScratch = new List<int>(256);
    private readonly SpatialGrid2D zoneGrid = new SpatialGrid2D(64);
    private readonly List<int> zoneCandidateScratch = new List<int>(16);
    private int zoneGridGraphId = -1;
    private float maxZoneSearchRadius;

    private float[] zoneSidePower = Array.Empty<float>();
    private float[] stagingZoneSidePower = Array.Empty<float>();
    private float[] zoneSearchRadiusSq = Array.Empty<float>();
    private byte[] prevOwners = Array.Empty<byte>();
    private float[] prevStrengths = Array.Empty<float>();
    private float[] prevSupplies = Array.Empty<float>();
    private float[] prevHolds = Array.Empty<float>();
    private byte[] prevCandidates = Array.Empty<byte>();
    private float[] prevLinkFlows = Array.Empty<float>();
    private float[] prevLinkEntrench = Array.Empty<float>();
    private readonly Dictionary<int, int> prevSectorHashes = new Dictionary<int, int>(16);
    private readonly Dictionary<int, (int SectorId, WarSectorOrderKind Order, float X, float Z, float Readiness, float Heading, int Alive, bool Settled, byte Mask,
        WarGroupActivity Activity, float DestX, float DestZ)> prevGroups =
        new Dictionary<int, (int, WarSectorOrderKind, float, float, float, float, int, bool, byte, WarGroupActivity, float, float)>(32);
    private readonly Dictionary<int, (WarGeneralStatus Status, float X, float Z, float Eta, byte Mask)> prevGenerals =
        new Dictionary<int, (WarGeneralStatus, float, float, float, byte)>(16);
    private readonly Dictionary<byte, (float Balance, float Income, float Spent)> prevPools =
        new Dictionary<byte, (float, float, float)>(8);

    private WarNet net;
    private WarRegimentSteerer steerer;
    private WarPlantService plantService;
    private WarFortressService fortressService;
    private WarStateAdapters adapters;
    private ManualLogSource logger;
    private float nextUpdate;
    private float lastTickTime;
    private float nextGraphTry;
    private int tickStage;
    private float tickNow;
    private float tickDt;
    private Action<GroundVehicle, GlobalPosition> routeScheduler;
    private float nextSideEconomySyncAt;
    private bool sideEconomyForceSync;
    private int lastStructuralHash;
    private int lastBroadcastGraphId;
    private int sentRevision;
    private bool baselineReady;
    private bool opsPending;
    private bool pendingInitSnapshot;
    private WarEffectSnapshot[] prevEffects = Array.Empty<WarEffectSnapshot>();
    private bool remoteSynced;
    private JObject pendingRestore;
    internal static int Restores { get; private set; }
    private int nextOpsEffectId = 900000;
    private int sweepCursor;
    private bool hasCommittedSweep;

    private readonly Dictionary<int, WarPoint[]> trenchLines = new Dictionary<int, WarPoint[]>(64);
    private readonly Dictionary<int, (float Penalty, float Until)> zoneKillPenalties = new Dictionary<int, (float, float)>(16);
    private readonly Dictionary<int, string> urbanEffectSources = new Dictionary<int, string>(16);
    private readonly Dictionary<byte, FactionHQ> sideHqCache = new Dictionary<byte, FactionHQ>(8);
    private int prevSidesHash;
    private int prevContractsHash;
    private int prevSectorOrdersHash;
    private int prevGroupsStructHash;
    private int prevGeneralsStructHash;

    /// <summary>Off (VanillaPlus default outside WarBox) keeps sectors, borders, capture views, HUD chip and OPS accrual read-only.</summary>
    internal static bool Living => MissionProfile.AllowsModule("living-war");

    internal bool HasGraph => model.HasGraph;
    internal WarModel Model => model;
    internal WarSupplyLogistics Supply => supplyLogistics;
    internal WarStateAdapters Adapters => adapters ??= new WarStateAdapters(this);

    private void Awake()
    {
        Active = this;
        commands.BindAi(generalAi);
        generalAi.KnownEnemyPower = KnownEnemyPower;
        generalAi.HasLiveUrbanNests = id => ZoneGarrisonManager.IntactNestsForZone(id) > 0;
        generalAi.Notify = TellSide;
        adapters ??= new WarStateAdapters(this);
    }

    internal void Configure(WarNet warNet, WarRegimentSteerer regimentSteerer, ManualLogSource log)
    {
        net = warNet;
        steerer = regimentSteerer;
        routeScheduler = steerer != null ? steerer.ScheduleRoadRoute : null;
        logger = log;
        adapters ??= new WarStateAdapters(this);
    }

    internal void SetPlantService(WarPlantService service) => plantService = service;
    internal void SetFortressService(WarFortressService service) => fortressService = service;

    /// <summary>Harmless no-op retained so untouched sibling callers (AirAssaultController) stay compiling without WarNoticeMessage.</summary>
    internal static void NotifyPeers(Func<byte, bool> to, HudTone tone, string title, string detail = null, string channel = "theater") { }

    /// <summary>Harmless no-op retained so untouched sibling callers (AirAssaultController) stay compiling without WarNoticeMessage.</summary>
    internal static void NotifyPilot(Player pilot, HudTone tone, string title, string detail = null, string channel = "theater") { }

    internal string SideDisplayName(byte side)
    {
        if (side == 0) return "ALL THEATER";
        string name = FactionSideMap.NameOfSide(side);
        if (!FactionHelper.EmptyOrNoFactionOrNeutral(name)) return name.ToUpperInvariant();
        return "SIDE " + side.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    public void ResetForScene()
    {
        ResetFactories();
        model.Reset();
        generalAi.Reset();
        commands.Reset();
        supplyLogistics.Reset();
        generalTransit.Reset();
        sideMap.Clear();
        zoneAirbases.Clear();
        zoneBuildings.Clear();
        remoteSeats.Clear();
        zoneDeltas.Clear();
        linkDeltaScratch.Clear();
        sectorDeltaScratch.Clear();
        poolScratch.Clear();
        groupDeltaScratch.Clear();
        generalDeltaScratch.Clear();
        sectorFlipScratch.Clear();
        econOutputScratch.Clear();
        sideListScratch.Clear();
        clientClusterIdsScratch.Clear();
        zoneGrid.Clear(0f);
        zoneCandidateScratch.Clear();
        zoneGridGraphId = -1;
        maxZoneSearchRadius = 0f;
        prevSectorHashes.Clear();
        prevGroups.Clear();
        prevGenerals.Clear();
        prevPools.Clear();
        trenchLines.Clear();
        zoneKillPenalties.Clear();
        urbanEffectSources.Clear();
        sideHqCache.Clear();
        if (stagingZoneSidePower.Length > 0) Array.Clear(stagingZoneSidePower, 0, stagingZoneSidePower.Length);
        prevSidesHash = prevContractsHash = prevSectorOrdersHash = prevGroupsStructHash = prevGeneralsStructHash = 0;
        adapters?.Reset();
        sweepCursor = 0;
        hasCommittedSweep = false;
        nextUpdate = lastTickTime = nextGraphTry = 0f;
        tickStage = 0;
        nextSideEconomySyncAt = 0f;
        sideEconomyForceSync = false;
        lastStructuralHash = lastBroadcastGraphId = sentRevision = 0;
        baselineReady = opsPending = pendingInitSnapshot = false;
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
        if (ownsCommand && ownsOpsHost) WarState.Unbind();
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

    internal WarModelSnapshot ExportJoinerSnapshot()
    {
        WarModelSnapshot snap = model.ExportSnapshot(includeStaticGraph: false);
        if (!baselineReady)
        {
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
                Side = s, HasPlayerSeat = st.HasPlayerSeat, HolderPlayerId = st.HolderPlayerId,
                HolderName = st.HolderName, SeatLocked = st.SeatLocked,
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
        SyncSectorBordersFromTerritory();
    }

    internal bool ApplyRemoteSnapshot(WarModelSnapshot snapshot, WarSeatSnapshot[] seats, int[] idle)
    {
        if (GameAccess.IsServer() || snapshot == null) return false;
        if (snapshot.GraphId != 0 && (!model.HasGraph || model.GraphId != snapshot.GraphId)) return false;
        model.LocalViewerSide = GetLocalSide();
        model.ApplySnapshot(snapshot);
        SyncSectorBordersFromTerritory();
        idleFactories.Clear();
        if (idle != null) idleFactories.UnionWith(idle);
        remoteSeats.Clear();
        if (seats != null) for (int i = 0; i < seats.Length; i++) if (seats[i].Side != 0) remoteSeats[seats[i].Side] = seats[i];
        remoteSynced = model.HasGraph;
        SyncClientGroundClustering();
        return true;
    }

    internal bool ApplyRemoteDelta(WarModelDelta delta)
    {
        if (GameAccess.IsServer() || delta == null || !model.HasGraph) return false;
        if (delta.GraphId != 0 && delta.GraphId != model.GraphId) return false;
        model.LocalViewerSide = GetLocalSide();
        if (!model.ApplyDelta(delta)) return false;
        if (delta.GroupsChanged) SyncClientGroundClustering();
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
            for (int k = 0; k < ids.Length; k++) if (ids[k] > 0) clientClusterIdsScratch.Add(ids[k]);
        }
        GroundControlBridge.SetClusteredGroundUnitIds(clientClusterIdsScratch);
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
                WarOrderAction.AcceptContract => commands.AcceptContract(model, msg.Side, msg.ContractId, senderId, senderName),
                WarOrderAction.CancelContract => commands.CancelContract(model, msg.Side, msg.ContractId, senderId, senderIsHost),
                WarOrderAction.AdjustProduction => commands.AdjustProduction(model, msg.Side, senderId, msg.ProductKey, msg.ExpectedCount, msg.FactoryChange, AdjustProductionHost),
                WarOrderAction.SetCategoryAllocation => msg.Category <= (byte)WarProductionCategory.SamSupport && (msg.FactoryChange == -1 || msg.FactoryChange == 1)
                    ? commands.AdjustCategoryAllocation(model, msg.Side, senderId, false, (WarProductionCategory)msg.Category, msg.FactoryChange)
                    : new WarOrderResult(false, "Invalid category allocation"),
                WarOrderAction.DeployGroupInSector => commands.DeployGroupInSector(model, msg.Side, senderId, false, (WarGroupTemplate)msg.Template, msg.SectorId, msg.Flag, DeployGroupHost),
                WarOrderAction.CommandGroupsToSector => CommandGroupsToSectorHost(
                    msg.Side, senderId, false, msg.GroupIds, msg.SectorId, (WarSectorOrderKind)msg.Order,
                    msg.Stance == WarNet.KeepOwn ? null : (WarGroupStance)msg.Stance),
                WarOrderAction.AssignGeneral => AssignGeneralHost(msg.Side, senderId, false, msg.GeneralId, (WarGeneralAttachmentKind)msg.AttachmentKind, msg.AttachmentTargetId),
                WarOrderAction.FortifySector => FortifySectorHost(msg.Side, senderId, false, msg.SectorId),
                WarOrderAction.ApplyEconomyPreset => commands.ApplyEconomyPreset(model, msg.Side, senderId, false, (WarEconomyPreset)msg.EconomyPreset),
                _ => new WarOrderResult(false, "Unknown order action"),
            };
            if (result.Accepted)
            {
                if (action == WarOrderAction.SetCategoryAllocation || action == WarOrderAction.ApplyEconomyPreset)
                    sideEconomyForceSync = true;
                SyncGroupSteering();
            }
        }
        finally { model.EndBatch(); }
        return result;
    }

    internal void ApplyRemoteOrderReply(bool accepted, string causalSentence)
    {
        if (GameAccess.IsServer() || string.IsNullOrEmpty(causalSentence)) return;
        WarState.RecordCausalFeedback(causalSentence, model.GameTime);
        if (accepted) PlayDuringFeedback();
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
        var linksArr = new JArray();
        for (int i = 0; i < model.Links.Count; i++)
            if (model.Links[i].EntrenchProgress > 0.01f)
                linksArr.Add(new JObject { ["id"] = model.Links[i].Id, ["entrench"] = model.Links[i].EntrenchProgress });
        byte local = GetLocalSide();
        return new JObject
        {
            ["version"] = 2,
            ["revision"] = model.Revision,
            ["gameTime"] = model.GameTime,
            ["seat"] = local != 0 && commands.GetOrCreateSeat(local).HasPlayerSeat ? local : (byte)0,
            ["zones"] = zones,
            ["sectors"] = SaveSectors(local),
            ["links"] = linksArr,
            ["idleFactories"] = JArray.FromObject(ExportIdleFactories()),
            ["pools"] = SavePools(),
            ["category"] = SaveCategoryAndEconomy(),
            ["generals"] = SaveGenerals(),
            ["groups"] = SaveBattleGroups(),
            ["contracts"] = SaveContracts(),
            ["plants"] = plantService != null ? plantService.CaptureSave() : null,
            ["fortresses"] = fortressService != null ? fortressService.CaptureSave() : null,
        };
    }

    internal void RestoreSaveStub(JToken token)
    {
        if (!(token is JObject obj)) return;
        if (!model.HasGraph) { pendingRestore = obj; return; }
        if (tickStage != 0) RunTick(long.MaxValue);
        ApplySaveStub(obj);
    }

    private void Update()
    {
        if (!MissionManager.IsRunning || !GameAccess.IsServer()) return;
        float now = Time.time;
        if (!model.HasGraph)
        {
            if (Time.unscaledTime < nextGraphTry) return;
            nextGraphTry = Time.unscaledTime + UpdateIntervalSeconds;
            nextUpdate = now + UpdateIntervalSeconds;
            lastTickTime = now;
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
        IReadOnlyList<Zone> zones = model.Zones;
        int zoneCount = zones.Count;
        if (zoneCount == 0) return;
        EnsureZoneBuffers(zoneCount);
        EnsureZoneGrid(zones, zoneCount);
        List<Unit> all = UnitRegistry.allUnits;
        int total = all != null ? all.Count : 0;
        if (total == 0)
        {
            Array.Clear(zoneSidePower, 0, zoneCount * MaxTrackedSides);
            Array.Clear(stagingZoneSidePower, 0, zoneCount * MaxTrackedSides);
            sweepCursor = 0;
            hasCommittedSweep = true;
            return;
        }
        int end = Math.Min(total, sweepCursor + budget);
        for (int u = sweepCursor; u < end; u++)
        {
            Unit unit = all[u];
            if (unit == null || unit.disabled || unit.NetworkHQ == null) continue;
            float power = EvaluateUnitPower(unit);
            if (power <= 0f) continue;
            byte side = sideMap.SideOf(unit.NetworkHQ);
            if (side == 0 || side >= MaxTrackedSides) continue;
            GlobalPosition pos = unit.GlobalPosition();
            if (!float.IsFinite(pos.x) || !float.IsFinite(pos.z)) continue;
            zoneGrid.QueryRadius(pos.x, pos.z, maxZoneSearchRadius, zoneCandidateScratch);
            for (int ci = 0; ci < zoneCandidateScratch.Count; ci++)
            {
                int zi = zoneCandidateScratch[ci];
                Zone z = zones[zi];
                if (unit is Building && side != z.Owner) continue;
                float dx = pos.x - z.X, dz = pos.z - z.Z;
                if (dx * dx + dz * dz <= zoneSearchRadiusSq[zi]) stagingZoneSidePower[zi * MaxTrackedSides + side] += power;
            }
        }
        sweepCursor = end;
        if (sweepCursor >= total)
        {
            Array.Copy(stagingZoneSidePower, zoneSidePower, zoneCount * MaxTrackedSides);
            Array.Clear(stagingZoneSidePower, 0, zoneCount * MaxTrackedSides);
            sweepCursor = 0;
            hasCommittedSweep = true;
        }
    }

    private void EnsureZoneGrid(IReadOnlyList<Zone> zones, int zoneCount)
    {
        if (zoneGridGraphId == model.GraphId && zoneGrid.Count == zoneCount) return;
        float maxR = 0f;
        for (int zi = 0; zi < zoneCount; zi++) { float r = Math.Max(zones[zi].RadiusM, WarRules.MinTownReachM); if (r > maxR) maxR = r; }
        maxZoneSearchRadius = maxR;
        zoneGrid.Clear(Math.Max(2000f, maxR));
        for (int zi = 0; zi < zoneCount; zi++) zoneGrid.Add(zi, zones[zi].X, zones[zi].Z);
        zoneGrid.Build();
        zoneGridGraphId = model.GraphId;
    }

    private void TryInitializeGraph(float now)
    {
        if (!WarGraphBuilder.TryBuild(sideMap, out WarGraphBuilder.BuiltGraph built)) return;
        zoneAirbases.Clear(); foreach (KeyValuePair<int, Airbase> kvp in built.ZoneAirbases) zoneAirbases[kvp.Key] = kvp.Value;
        zoneBuildings.Clear(); foreach (KeyValuePair<int, List<Building>> kvp in built.ZoneBuildings) zoneBuildings[kvp.Key] = kvp.Value;
        model.SetGraph(built.Zones, built.Links, CurrentMissionTime());
        trenchLines.Clear();
        EnsureZoneBuffers(model.Zones.Count);
        IReadOnlyList<Unit> sharedUnits = UnitRegistry.allUnits;
        model.BeginBatch();
        try
        {
            EvaluateZones(0f, applyCaptureHysteresis: false, sharedUnits);
            if (pendingRestore != null) { ApplySaveStub(pendingRestore); pendingRestore = null; }
            model.RefreshSectorRollups();
            SyncSectorEconomies();
            SyncSectorBordersFromTerritory();
            hasCommittedSweep = true;
            sweepCursor = 0;
            model.LocalViewerSide = GetLocalSide();
            commands.SeatsClosed = !Living;
        }
        finally { model.EndBatch(); }
        pendingInitSnapshot = true;
        tickNow = now;
        tickDt = 0f;
        tickStage = 2;
        model.BeginBatch();
        RunTick(TickBudget);
    }

    private void StepServer(float now, float dt)
    {
        if (tickStage != 0) RunTick(long.MaxValue);
        BeginTick(now, dt);
        RunTick(long.MaxValue);
    }

    private void BeginTick(float now, float dt) { tickNow = now; tickDt = dt; tickStage = 1; model.BeginBatch(); }

    private void RunTick(long budget)
    {
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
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
                ReleaseVacantSeats();
                EvaluateZones(tickDt, applyCaptureHysteresis: true, units);
                if (model.StepSectorCaptures(tickDt, model.GameTime, sectorFlipScratch) && living && model.GameTime > 5f)
                    AwardSectorCaptureBounties(sectorFlipScratch);
                model.RefreshSectorRollups();
                SyncSectorLinksTelemetry();
                break;
            case 2:
                commands.SeatsClosed = !living;
                // Living == true accrues supply & OPS pools inside generalAi.Tick; accrue read-only here when Living == false.
                if (!living) WarSupplyLogic.TickSupplyAndPools(model, tickDt);
                else supplyLogistics.Tick(model, sideMap, tickNow, PayAcceptedContract, routeScheduler);
                break;
            case 3:
                if (pendingInitSnapshot && living) TickGroupLifecycle(tickNow, units);
                if (living) generalAi.Tick(model, tickDt, true);
                SettleLapsedContracts();
                break;
            case 4:
                if (living) TickFactories(tickDt, tickNow, units);
                break;
            case 5:
                if (living && !pendingInitSnapshot) TickGroupLifecycle(tickNow, units);
                break;
            case 6:
                if (living) generalTransit.Tick(model, FindHqForSide, IsPrimevaFaction, tickNow, routeScheduler);
                break;
            case 7:
                if (plantService != null) plantService.ConsumeSharedSweep(units);
                if (fortressService != null)
                {
                    fortressService.ConsumeSharedSweep(units);
                    ApplyFortressStates();
                }
                SyncSectorEconomies();
                SyncSectorBordersFromTerritory();
                break;
            case 8:
                SyncTrenchDirectives();
                break;
            case 9:
                ApplyUrbanSiegeEffects();
                break;
            case 10:
                SyncNavalObjectives();
                break;
            case 11:
                UpdateSpottedMasks();
                break;
            case 12:
                if (living) SyncGroupSteering();
                break;
            default:
                bool forceSnap = pendingInitSnapshot;
                pendingInitSnapshot = false;
                tickStage = 0;
                model.EndBatch();
                PublishChanges(Time.unscaledTime, forceSnapshot: forceSnap);
                if (forceSnap)
                    logger?.LogInfo($"[War] Graph ready: {model.Sectors.Count} sectors, {model.Zones.Count} zones, {model.Links.Count} links, {model.Groups.Count} group(s), {model.Generals.Count} general(s).");
                break;
        }
    }

    private void SyncSectorLinksTelemetry()
    {
        float now = model.GameTime;
        for (int i = 0; i < model.SectorLinks.Count; i++)
        {
            SectorLink sl = model.SectorLinks[i];
            float interdictUntil = 0f;
            byte convoySide = 0;
            for (int j = 0; j < sl.ZoneLinkIds.Length; j++)
            {
                int lid = sl.ZoneLinkIds[j];
                float iu = supplyLogistics.GetInterdictedUntil(lid);
                if (iu > interdictUntil) interdictUntil = iu;
                if (convoySide == 0) convoySide = supplyLogistics.GetActiveConvoySide(lid);
            }
            sl.InterdictedUntil = interdictUntil > now ? interdictUntil : 0f;
            sl.HasActiveConvoy = convoySide != 0;
            sl.ActiveConvoySide = convoySide;
        }
    }

    private void SyncSectorEconomies()
    {
        IReadOnlyList<Sector> sectors = model.Sectors;
        if (sectors.Count == 0) return;

        float now = model.GameTime;
        model.CollectOwnersInto(sideListScratch);
        for (int s = 0; s < sideListScratch.Count; s++)
            WarEconomyModel.EnsureSideInitialized(model, sideListScratch[s]);

        // Evaluate owned sectors per side so WarEconomyModel receives exact SectorEconomyOutput lists.
        for (int s = 0; s < sideListScratch.Count; s++)
        {
            byte side = sideListScratch[s];
            WarSideState st = model.GetOrCreateSideState(side);
            econOutputScratch.Clear();
            for (int i = 0; i < sectors.Count; i++)
            {
                Sector sec = sectors[i];
                if (sec.Owner != side) continue;
                SectorEconomyOutput outVal = EvaluateSingleSector(sec, side, st.Economy, now);
                ApplySectorEconomyOutput(sec, outVal);
                econOutputScratch.Add(outVal);
            }
            WarEconomyModel.SetSideSectorOutputs(model, side, econOutputScratch);
            for (int i = 0; i < sectors.Count; i++)
            {
                Sector sec = sectors[i];
                if (sec.AnchorKind != WarSectorAnchorKind.Fortress) continue;
                SectorEconomyModel.PushFortressDefenseMod(
                    st.Economy.Modifiers, sec.Id, sec.Owner == side && sec.FortressIntact);
            }
        }

        // Also update neutral sectors so plant overlays & structural archetypes stay accurate.
        for (int i = 0; i < sectors.Count; i++)
        {
            Sector sec = sectors[i];
            if (sec.Owner != 0) continue;
            SectorEconomyOutput outVal = EvaluateSingleSector(sec, 0, null, now);
            ApplySectorEconomyOutput(sec, outVal);
        }
    }

    private SectorEconomyOutput EvaluateSingleSector(Sector sec, byte owner, WarSideEconomyState econ, float now)
    {
        bool frontline = false;
        bool underInterdiction = false;
        for (int i = 0; i < model.SectorLinks.Count; i++)
        {
            SectorLink sl = model.SectorLinks[i];
            if (sl.SectorA != sec.Id && sl.SectorB != sec.Id) continue;
            if (sl.InterdictedUntil > now) underInterdiction = true;
            if (owner != 0)
            {
                int otherId = sl.SectorA == sec.Id ? sl.SectorB : sl.SectorA;
                if (model.TryGetSector(otherId, out Sector other) && other.Owner != 0 && other.Owner != owner)
                    frontline = true;
            }
        }
        bool hasSceneFactories = econ != null && econ.FactoryBySector.Count > 0;
        SectorFactoryCount fac = default;
        if (econ != null) econ.FactoryBySector.TryGetValue(sec.Id, out fac);
        return SectorEconomyModel.EvaluateSector(
            model, sec.Id, owner, sec.ZoneIds, sec.NeighborSectorIds.Length,
            frontline, sec.Supply, underInterdiction, fac, WarResources.Plants, WarPlantService.RebuildLeftSeconds,
            hasSceneFactories);
    }

    private void ApplyFortressStates()
    {
        if (fortressService == null) return;
        bool changed = false;
        IReadOnlyList<Sector> sectors = model.Sectors;
        for (int i = 0; i < sectors.Count; i++)
        {
            Sector s = sectors[i];
            if (s.AnchorKind != WarSectorAnchorKind.Fortress) continue;
            if (!fortressService.GetFortressState(s.Id, out bool intact, out float fx, out float fz, out short rebuildSec))
                continue;
            if (s.FortressIntact != intact || s.FortressRebuildSec != rebuildSec ||
                MathF.Abs(s.FortressX - fx) > 2f || MathF.Abs(s.FortressZ - fz) > 2f)
            {
                s.FortressIntact = intact;
                s.FortressX = fx;
                s.FortressZ = fz;
                s.FortressRebuildSec = rebuildSec;
                changed = true;
            }
        }
        if (changed) model.MarkTopologyDirty();
    }

    private void AwardSectorCaptureBounties(List<(Sector Sector, byte PrevOwner, byte NewOwner)> flips)
    {
        byte localSide = GetLocalSide();
        float now = model.GameTime;
        for (int i = 0; i < flips.Count; i++)
        {
            (Sector sec, byte prevOwner, byte newOwner) = flips[i];
            if (sec == null) continue;
            if (newOwner != 0)
            {
                WarSideState st = model.GetOrCreateSideState(newOwner);
                SectorEconomyOutput outVal = EvaluateSingleSector(sec, newOwner, st.Economy, now);
                ApplySectorEconomyOutput(sec, outVal);
                int bounty = SectorEconomyModel.ComputeCaptureBountyM(
                    outVal, sec.AirbaseCount, sec.AnchorKind == WarSectorAnchorKind.Fortress);
                FactionHQ hq = FindHqForSide(newOwner);
                if (hq != null && bounty > 0) TreasuryCredit.Add(hq, bounty);
                if (newOwner == localSide)
                {
                    string tag = outVal.BonusTag.Length > 0 ? ", " + outVal.BonusTag : string.Empty;
                    WarState.RecordCausalFeedback(
                        $"CAPTURED {sec.Name}: +${bounty}M (+${outVal.CashPerMin}M/M{tag})", now);
                }
            }
            if (prevOwner != 0 && prevOwner == localSide && newOwner != localSide)
                WarState.RecordCausalFeedback($"LOST {sec.Name}", now);
        }
    }

    private static void ApplySectorEconomyOutput(Sector sec, in SectorEconomyOutput o)
    {
        sec.Archetype = o.Archetype;
        sec.BonusTag = o.BonusTag;
        sec.PlantMask = o.PlantMask;
        sec.PlantStandingMask = o.PlantStandingMask;
        sec.PlantRebuildSec = o.PlantRebuildSec;
        sec.Fuel = o.Fuel;
        sec.Munitions = o.Munitions;
        sec.Components = o.Components;
        sec.Nuclear = o.Nuclear;
        sec.GdpMillions = o.GdpMillions;
        sec.ManpowerPerMin = o.ManpowerPerMin;
        sec.CashPerMin = o.CashPerMin;
        sec.FactoryIntact = o.FactoryIntact;
        sec.FactoryDamaged = o.FactoryDamaged;
        sec.EconEfficiency01 = o.EconEfficiency01;
        sec.UnderInterdiction = o.UnderInterdiction;
        sec.ResourceMask = o.PlantStandingMask;
    }

    private void SyncSectorBordersFromTerritory()
    {
        TerritoryControlView view = TerritoryControlView.Active;
        if (view == null) return;
        if (view.CurrentTiles == null && GameAccess.TryGetLocalFaction(out FactionHQ hq))
            view.Read(hq);
        ControlTiles tiles = view.CurrentTiles;
        if (tiles != null) model.SyncSectorBorders(tiles);
    }

    internal void PublishChanges(float now, bool forceSnapshot = false)
    {
        opsPending = false;
        if (tickStage != 0) { model.EndBatch(); model.BeginBatch(); }
        if (net == null || !net.HasRemotePlayers()) { baselineReady = false; return; }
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
        WarModelDelta delta = BuildDelta(sentRevision, model.Revision, model.GameTime, now);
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
        if (!hasCommittedSweep) Array.Clear(zoneSidePower, 0, zoneCount * MaxTrackedSides);

        for (int i = 0; i < zoneCount; i++)
        {
            Zone z = zones[i];
            if (z.Kind == WarZoneKind.Airbase && zoneAirbases.TryGetValue(z.Id, out Airbase airbase) && airbase != null && !airbase.UnitDestroyed())
            {
                byte realOwner = sideMap.SideOf(airbase.CurrentHQ);
                if (realOwner != z.Owner) model.SetZoneOwner(z.Id, realOwner);
            }
            else if (!applyCaptureHysteresis && z.Kind != WarZoneKind.Airbase && zoneBuildings.TryGetValue(z.Id, out List<Building> buildings) && buildings != null)
            {
                byte bOwner = DominantLivingBuildingOwner(buildings);
                if (bOwner != 0 && bOwner != z.Owner) model.SetZoneOwner(z.Id, bOwner);
            }
        }

        if (!hasCommittedSweep && sharedUnits != null)
        {
            for (int u = 0; u < sharedUnits.Count; u++)
            {
                Unit unit = sharedUnits[u];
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
                    if (unit is Building && side != z.Owner) continue;
                    float dx = pos.x - z.X, dz = pos.z - z.Z;
                    if (dx * dx + dz * dz <= zoneSearchRadiusSq[zi]) zoneSidePower[zi * MaxTrackedSides + side] += power;
                }
            }
        }

        for (int zi = 0; zi < zoneCount; zi++)
        {
            Zone z = zones[zi];
            int row = zi * MaxTrackedSides;
            float friendlyPower = z.Owner != 0 && z.Owner < MaxTrackedSides ? zoneSidePower[row + z.Owner] : 0f;
            byte topContender = 0;
            float topPower = 0f;
            for (int s = 1; s < MaxTrackedSides; s++)
            {
                if (s == z.Owner) continue;
                float p = zoneSidePower[row + s];
                if (p > topPower) { topPower = p; topContender = (byte)s; }
            }

            float nextStrength = z.Owner == 0
                ? Zone.Clamp01(0.25f - 0.15f * (topPower / (topPower + 12f)))
                : Zone.Clamp01(0.25f + 0.75f * (friendlyPower / (friendlyPower + 12f)) - 0.30f * (topPower / (topPower + 12f)));

            if (applyCaptureHysteresis && z.Owner != 0 && z.Supply <= WarSupplyLogic.CutOffSupplyThreshold)
                nextStrength = MathF.Min(nextStrength, z.Strength);

            if (zoneKillPenalties.TryGetValue(z.Id, out (float Penalty, float Until) kp))
            {
                if (model.GameTime < kp.Until) nextStrength = MathF.Max(0.05f, nextStrength - kp.Penalty);
                else zoneKillPenalties.Remove(z.Id);
            }

            nextStrength = model.EvaluateStat(WarEffectTargetKind.Zone, z.Id, "strength", nextStrength, out bool frozen);
            nextStrength = frozen ? z.Strength : (z.Owner != 0 ? Math.Clamp(nextStrength, 0.05f, 1f) : Zone.Clamp01(nextStrength));
            model.UpdateZoneMetrics(z.Id, nextStrength, z.Supply);

            if (applyCaptureHysteresis && z.Kind != WarZoneKind.Airbase)
            {
                byte contender = ZoneCaptureRules.HasCaptureLead(topPower, friendlyPower) ? topContender : (byte)0;
                model.StepZoneCapture(z.Id, contender, 1f, 0f, dt);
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
        if (unit is GroundVehicle) return Math.Max(1f, unit.CaptureStrength + 1f) * UnitHealthRatio(unit);
        if (unit is Building) return (unit.definition is BuildingDefinition bd && bd.buildingType == BuildingType.DEF ? 2.5f : 1.0f) * UnitHealthRatio(unit);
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
        int req = zoneCount * MaxTrackedSides;
        if (zoneSidePower.Length < req) { zoneSidePower = new float[req]; stagingZoneSidePower = new float[req]; }
        if (zoneSearchRadiusSq.Length < zoneCount) zoneSearchRadiusSq = new float[zoneCount];
        for (int i = 0; i < zoneCount; i++) { float r = Math.Max(model.Zones[i].RadiusM, WarRules.MinTownReachM); zoneSearchRadiusSq[i] = r * r; }
        if (prevOwners.Length < zoneCount)
        { prevOwners = new byte[zoneCount]; prevStrengths = new float[zoneCount]; prevSupplies = new float[zoneCount]; prevHolds = new float[zoneCount]; prevCandidates = new byte[zoneCount]; }
    }

    private void SnapshotBaseline(WarEffectSnapshot[] effects, float now, bool updateSides)
    {
        baselineReady = true;
        prevEffects = effects;
        sentRevision = model.Revision;
        EnsureZoneBuffers(model.Zones.Count);
        for (int i = 0; i < model.Zones.Count; i++)
        { Zone z = model.Zones[i]; prevOwners[i] = z.Owner; prevStrengths[i] = z.Strength; prevSupplies[i] = z.Supply; prevHolds[i] = z.CaptureHoldSeconds; prevCandidates[i] = z.CandidateOwner; }
        if (prevLinkFlows.Length < model.Links.Count) { prevLinkFlows = new float[model.Links.Count]; prevLinkEntrench = new float[model.Links.Count]; }
        for (int i = 0; i < model.Links.Count; i++) { prevLinkFlows[i] = model.Links[i].SupplyFlow; prevLinkEntrench[i] = model.Links[i].EntrenchProgress; }
        prevSectorHashes.Clear();
        for (int i = 0; i < model.Sectors.Count; i++) prevSectorHashes[model.Sectors[i].Id] = HashSector(model.Sectors[i]);
        if (updateSides) { prevSidesHash = ComputeSidesHash(); sideEconomyForceSync = false; nextSideEconomySyncAt = now + SideEconomyDeltaIntervalSeconds; }
        prevContractsHash = ComputeContractsHash();
        prevSectorOrdersHash = ComputeSectorOrdersHash();
        prevGroupsStructHash = ComputeGroupsStructHash();
        prevGeneralsStructHash = ComputeGeneralsStructHash();
        prevPools.Clear(); foreach (KeyValuePair<byte, Pool> kvp in model.Pools) prevPools[kvp.Key] = (kvp.Value.Balance, kvp.Value.IncomePerMin, kvp.Value.SpentTotal);
        prevGroups.Clear();
        for (int i = 0; i < model.Groups.Count; i++)
        { BattleGroup g = model.Groups[i]; prevGroups[g.Id] = (g.AssignedSectorId, g.SectorOrder, g.X, g.Z, g.Readiness, g.HeadingDeg, g.AliveCount, g.IsSettledHold, g.SpottedByMask, g.Activity, g.DestX, g.DestZ); }
        prevGenerals.Clear();
        for (int i = 0; i < model.Generals.Count; i++) { WarGeneral g = model.Generals[i]; prevGenerals[g.Id] = (g.Status, g.X, g.Z, g.TransitEtaS, g.SpottedByMask); }
    }

    private WarModelDelta BuildDelta(int baseRevision, int newRevision, float gameTime, float now)
    {
        zoneDeltas.Clear();
        for (int i = 0; i < model.Zones.Count; i++)
        {
            Zone z = model.Zones[i];
            if (z.Owner == prevOwners[i] && MathF.Abs(z.Strength - prevStrengths[i]) <= WarRules.StrengthChangeEpsilon &&
                MathF.Abs(z.Supply - prevSupplies[i]) <= WarRules.StrengthChangeEpsilon && MathF.Abs(z.CaptureHoldSeconds - prevHolds[i]) <= 0.05f && z.CandidateOwner == prevCandidates[i])
                continue;
            zoneDeltas.Add(new WarZoneDelta { ZoneId = z.Id, Owner = z.Owner, Strength = z.Strength, Supply = z.Supply, CaptureHoldSeconds = z.CaptureHoldSeconds, CandidateOwner = z.CandidateOwner });
        }

        linkDeltaScratch.Clear();
        for (int i = 0; i < model.Links.Count; i++)
        {
            Link l = model.Links[i];
            if (i >= prevLinkFlows.Length || MathF.Abs(l.SupplyFlow - prevLinkFlows[i]) > WarRules.StrengthChangeEpsilon || MathF.Abs(l.EntrenchProgress - prevLinkEntrench[i]) > WarRules.StrengthChangeEpsilon)
                linkDeltaScratch.Add(new WarLinkDelta { LinkId = l.Id, SupplyFlow = l.SupplyFlow, EntrenchProgress = l.EntrenchProgress });
        }

        sectorDeltaScratch.Clear();
        for (int i = 0; i < model.Sectors.Count; i++)
        {
            Sector s = model.Sectors[i];
            if (prevSectorHashes.TryGetValue(s.Id, out int ph) && ph == HashSector(s)) continue;
            sectorDeltaScratch.Add(new WarSectorDelta
            {
                SectorId = s.Id, Archetype = s.Archetype, BonusTag = s.BonusTag, Owner = s.Owner, ContenderOwner = s.ContenderOwner,
                CaptureProgress01 = s.CaptureProgress01, IsContested = s.IsContested, Supply01 = s.Supply, Strength01 = s.Strength,
                UrbanTier = s.UrbanTier, HasTrenchLine = s.HasTrenchLine, ResourceMask = s.ResourceMask,
                PlantMask = s.PlantMask, PlantStandingMask = s.PlantStandingMask, PlantRebuildSec = s.PlantRebuildSec,
                Fuel = s.Fuel, Munitions = s.Munitions, Components = s.Components, Nuclear = s.Nuclear,
                GdpMillions = s.GdpMillions, ManpowerPerMin = s.ManpowerPerMin, CashPerMin = s.CashPerMin, FactoryIntact = s.FactoryIntact,
                FactoryDamaged = s.FactoryDamaged, EconEfficiency01 = s.EconEfficiency01, UnderInterdiction = s.UnderInterdiction,
                FortressIntact = s.FortressIntact, FortressX = s.FortressX, FortressZ = s.FortressZ, FortressRebuildSec = s.FortressRebuildSec,
            });
        }

        poolScratch.Clear();
        foreach (KeyValuePair<byte, Pool> kvp in model.Pools)
            if (!prevPools.TryGetValue(kvp.Key, out var p) || MathF.Abs(kvp.Value.Balance - p.Balance) > 0.05f ||
                MathF.Abs(kvp.Value.IncomePerMin - p.Income) > 0.05f || MathF.Abs(kvp.Value.SpentTotal - p.Spent) > 0.05f)
                poolScratch.Add(new WarPoolSnapshot { Side = kvp.Key, Balance = kvp.Value.Balance, IncomePerMin = kvp.Value.IncomePerMin, SpentTotal = kvp.Value.SpentTotal });

        groupDeltaScratch.Clear();
        bool groupsChanged = ComputeGroupsStructHash() != prevGroupsStructHash;
        if (!groupsChanged)
        {
            for (int i = 0; i < model.Groups.Count; i++)
            {
                BattleGroup g = model.Groups[i];
                if (!prevGroups.TryGetValue(g.Id, out var p) || g.AssignedSectorId != p.SectorId || g.SectorOrder != p.Order ||
                    MathF.Abs(g.X - p.X) > 20f || MathF.Abs(g.Z - p.Z) > 20f || MathF.Abs(g.Readiness - p.Readiness) > WarRules.StrengthChangeEpsilon ||
                    MathF.Abs(g.HeadingDeg - p.Heading) > 8f || g.AliveCount != p.Alive || g.IsSettledHold != p.Settled ||
                    g.SpottedByMask != p.Mask || g.Activity != p.Activity || MathF.Abs(g.DestX - p.DestX) > 60f || MathF.Abs(g.DestZ - p.DestZ) > 60f)
                {
                    groupDeltaScratch.Add(new WarGroupDelta
                    {
                        GroupId = g.Id, AssignedSectorId = g.AssignedSectorId, SectorOrder = g.SectorOrder,
                        X = g.X, Z = g.Z, Readiness = g.Readiness, HeadingDeg = g.HeadingDeg, AliveCount = g.AliveCount,
                        IsSettledHold = g.IsSettledHold, SpottedByMask = g.SpottedByMask, Activity = g.Activity, DestX = g.DestX, DestZ = g.DestZ,
                    });
                }
            }
        }

        generalDeltaScratch.Clear();
        bool generalsChanged = ComputeGeneralsStructHash() != prevGeneralsStructHash;
        if (!generalsChanged)
        {
            for (int i = 0; i < model.Generals.Count; i++)
            {
                WarGeneral g = model.Generals[i];
                if (!prevGenerals.TryGetValue(g.Id, out var p) || g.Status != p.Status || g.SpottedByMask != p.Mask ||
                    MathF.Abs(g.X - p.X) > 15f || MathF.Abs(g.Z - p.Z) > 15f || MathF.Abs(g.TransitEtaS - p.Eta) > 1f)
                    generalDeltaScratch.Add(new WarGeneralDelta { GeneralId = g.Id, Status = g.Status, X = g.X, Z = g.Z, TransitEtaS = g.TransitEtaS, SpottedByMask = g.SpottedByMask });
            }
        }

        WarGroupSnapshot[] fullGroups = Array.Empty<WarGroupSnapshot>();
        if (groupsChanged && model.Groups.Count > 0)
        { fullGroups = new WarGroupSnapshot[model.Groups.Count]; for (int i = 0; i < model.Groups.Count; i++) fullGroups[i] = WarModel.ExportGroup(model.Groups[i]); }

        WarGeneralSnapshot[] fullGenerals = Array.Empty<WarGeneralSnapshot>();
        if (generalsChanged && model.Generals.Count > 0)
        { fullGenerals = new WarGeneralSnapshot[model.Generals.Count]; for (int i = 0; i < model.Generals.Count; i++) fullGenerals[i] = WarModel.ExportGeneral(model.Generals[i]); }

        WarEffectSnapshot[] effects = model.ExportEffects(prevEffects);
        bool effectsChanged = !ReferenceEquals(effects, prevEffects);
        bool ordersChanged = ComputeSectorOrdersHash() != prevSectorOrdersHash;
        bool sidesChanged = (sideEconomyForceSync || now >= nextSideEconomySyncAt) && ComputeSidesHash() != prevSidesHash;
        bool contractsChanged = ComputeContractsHash() != prevContractsHash;

        return new WarModelDelta
        {
            GraphId = model.GraphId, BaseRevision = baseRevision, NewRevision = newRevision,
            TopologyRevision = model.TopologyRevision, CountersRevision = model.CountersRevision, GameTime = gameTime,
            ZoneDeltas = zoneDeltas.Count > 0 ? zoneDeltas.ToArray() : Array.Empty<WarZoneDelta>(),
            LinkDeltas = linkDeltaScratch.Count > 0 ? linkDeltaScratch.ToArray() : Array.Empty<WarLinkDelta>(),
            SectorDeltas = sectorDeltaScratch.Count > 0 ? sectorDeltaScratch.ToArray() : Array.Empty<WarSectorDelta>(),
            Pools = poolScratch.Count > 0 ? poolScratch.ToArray() : Array.Empty<WarPoolSnapshot>(),
            GroupDeltas = groupDeltaScratch.Count > 0 ? groupDeltaScratch.ToArray() : Array.Empty<WarGroupDelta>(),
            GeneralDeltas = generalDeltaScratch.Count > 0 ? generalDeltaScratch.ToArray() : Array.Empty<WarGeneralDelta>(),
            EffectsChanged = effectsChanged, Effects = effectsChanged ? effects : Array.Empty<WarEffectSnapshot>(),
            SectorOrdersChanged = ordersChanged, SectorOrders = ordersChanged ? model.ExportSectorOrders() : Array.Empty<WarSectorOrderSnapshot>(),
            GroupsChanged = groupsChanged, Groups = fullGroups,
            GeneralsChanged = generalsChanged, Generals = fullGenerals,
            SidesChanged = sidesChanged, Sides = sidesChanged ? model.ExportSides() : Array.Empty<WarSideSnapshot>(),
            ContractsChanged = contractsChanged, Contracts = contractsChanged ? model.ExportContracts() : Array.Empty<WarContractSnapshot>(),
        };
    }

    internal bool TryGetMainEffortLabel(string factionName, out string objectiveLabel)
    {
        objectiveLabel = null;
        if (!model.HasGraph || string.IsNullOrEmpty(factionName)) return false;
        byte side = SideByName(factionName);
        if (side == 0) return false;
        for (int i = 0; i < model.Sectors.Count; i++)
        {
            Sector s = model.Sectors[i];
            if (s.Owner != side && (s.IsContested || model.GetSectorOrder(side, s.Id) == WarSectorOrderKind.Attack))
            { objectiveLabel = s.Name; return true; }
        }
        return false;
    }

    internal bool TryGetActiveOffensiveTarget(FactionHQ hq, out float x, out float z)
    {
        x = z = 0f;
        if (!model.HasGraph || hq == null) return false;
        byte side = sideMap.SideOf(hq);
        if (side == 0) return false;
        Sector best = null;
        float bestProg = -1f;
        for (int i = 0; i < model.Sectors.Count; i++)
        {
            Sector s = model.Sectors[i];
            if (s.Owner == side) continue;
            bool ordered = model.GetSectorOrder(side, s.Id) == WarSectorOrderKind.Attack;
            if (!ordered && !(s.IsContested && s.ContenderOwner == side)) continue;
            if (best == null || (ordered && model.GetSectorOrder(side, best.Id) != WarSectorOrderKind.Attack) || s.CaptureProgress01 > bestProg)
            {
                best = s;
                bestProg = s.CaptureProgress01;
            }
        }
        if (best == null) return false;
        x = best.CenterX;
        z = best.CenterZ;
        return true;
    }

    internal bool TryGetNearestStagingPoint(FactionHQ hq, GlobalPosition from, out float x, out float z)
    {
        x = z = 0f;
        if (TryGetActiveOffensiveTarget(hq, out x, out z)) return true;
        if (!model.HasGraph || hq == null) return false;
        byte side = sideMap.SideOf(hq);
        if (side == 0) return false;
        Sector nearest = model.NearestOwnSector(side, from.x, from.z);
        if (nearest == null) return false;
        x = nearest.CenterX;
        z = nearest.CenterZ;
        return true;
    }

    internal Unit TryGetGeneralUnit(int generalId) => generalTransit.TryGetPhysicalUnit(generalId);

    internal void OnUnitKilled(Unit victim)
    {
        if (!model.HasGraph || !GameAccess.IsServer() || victim == null) return;
        byte killerSide = ResolveKillerSide(victim, out FactionHQ killerHq, out Player killerPlayer);

        if (generalTransit.HandleUnitKilled(model, victim, killerSide, out WarGeneral killedGen))
        {
            if (killerSide != 0 && killerHq != null)
            {
                string vipTag = "vip:" + killedGen.Id;
                for (int i = 0; i < model.Contracts.Count; i++)
                {
                    WarContract c = model.Contracts[i];
                    if (c.Side == killerSide && c.Kind == WarContractKind.VipStrike && c.Status != WarContractStatus.Completed &&
                        string.Equals(c.SourceTag, vipTag, StringComparison.Ordinal))
                        CompleteContract(c, killerHq, killerPlayer);
                }
            }
        }

        byte victimSide = victim.NetworkHQ != null ? sideMap.SideOf(victim.NetworkHQ) : (byte)0;
        if (victimSide != 0)
        {
            int crew = victim.definition != null && victim.definition.manpower > 0f
                ? Math.Max(1, (int)MathF.Round(victim.definition.manpower))
                : (victim is GroundVehicle ? 4 : victim is Aircraft ? 2 : 1);
            WarEconomyModel.RecordCasualties(model, victimSide, crew);
        }

        // PlantStrike contract completion when a physical resource plant is destroyed.
        if (killerSide != 0 && WarPlantService.IsPlant(victim) && TryFindVictimZone(victim, out Zone pz))
        {
            int pSector = model.GetSectorIdOfZone(pz.Id);
            for (int i = 0; i < model.Contracts.Count; i++)
            {
                WarContract c = model.Contracts[i];
                if (c.Side != killerSide || c.Status == WarContractStatus.Completed || c.Kind != WarContractKind.PlantStrike) continue;
                if (c.TargetZoneId == pz.Id || (pSector > 0 && c.SectorId == pSector))
                    CompleteContract(c, killerHq, killerPlayer);
            }
        }

        if (killerSide != 0 && victimSide != 0 && victimSide != killerSide && SupportFrontState.IsOpsAsset(victim))
        {
            GlobalPosition at = victim.GlobalPosition();
            WarContract hunt = WarTheaterRules.NearestHunt(model, killerSide, at.x, at.z, offeredToo: killerPlayer != null);
            if (hunt != null) CompleteContract(hunt, killerHq, killerPlayer);
        }

        if (killerSide == 0 || !TryFindVictimZone(victim, out Zone z) || z.Owner == killerSide) return;
        if (killerPlayer != null)
        {
            float delta = victim is Building ? 0.08f : 0.05f;
            float prevPen = zoneKillPenalties.TryGetValue(z.Id, out var kp) && model.GameTime < kp.Until ? kp.Penalty : 0f;
            zoneKillPenalties[z.Id] = (MathF.Min(0.45f, prevPen + delta), model.GameTime + 45f);
            model.UpdateZoneMetrics(z.Id, MathF.Max(0.05f, z.Strength - delta), z.Supply);
        }

        for (int i = 0; i < model.Contracts.Count; i++)
        {
            WarContract c = model.Contracts[i];
            if (c.Side != killerSide || c.Status == WarContractStatus.Completed) continue;
            if (killerPlayer == null && c.Status != WarContractStatus.Active) continue;
            bool match = (c.Kind == WarContractKind.Sead && c.TargetZoneId == z.Id) ||
                         (c.Kind == WarContractKind.Cas && c.TargetZoneId == z.Id && victim is GroundVehicle) ||
                         (c.Kind == WarContractKind.SiegeSupport && c.TargetZoneId == z.Id && (victim is Building || victim is GroundVehicle)) ||
                         ((c.Kind == WarContractKind.HuntOps || c.Kind == WarContractKind.InterceptAsatSof) && c.TargetZoneId == z.Id && (victim is Building || victim is Aircraft));
            if (!match) continue;
            c.Progress = Zone.Clamp01(c.Progress + (victim is Building ? 1f : 0.35f));
            if (c.Progress >= 0.99f) CompleteContract(c, killerHq, killerPlayer);
            model.MarkDirty();
        }
    }

    private void CompleteContract(WarContract c, FactionHQ killerHq, Player killerPlayer)
    {
        c.Status = WarContractStatus.Completed;
        c.Progress = 1f;
        c.ExpiresAt = model.GameTime + 15f;
        if (killerHq != null && c.Money > 0) TreasuryCredit.Add(killerHq, c.Money);
        if (killerPlayer != null && c.Xp > 0) killerPlayer.AddAllocation(c.Xp);
        WarState.NotifyContractCompleted(c.Side, killerPlayer != null ? PlayerIdentity.Of(killerPlayer) : c.AcceptedByPlayerId, c.Kind);
        if (c.Side == GetLocalSide()) WarState.RecordCausalFeedback($"Contract complete: {c.Title}", model.GameTime);
        model.MarkDirty();
    }

    private void SettleLapsedContracts()
    {
        for (int i = 0; i < model.LapsedContracts.Count; i++)
        {
            WarContract c = model.LapsedContracts[i];
            if (c.Kind == WarContractKind.ConvoyEscort && WarTheaterRules.IsEscortEarned(model, c))
            {
                model.UpsertContract(c);
                PayAcceptedContract(c);
            }
            else if (c.Side == GetLocalSide())
            {
                WarState.RecordCausalFeedback($"Contract expired: {c.Title}", model.GameTime);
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
            float r = MathF.Max(z.RadiusM * 1.25f, WarRules.MinTownReachM), dx = pos.x - z.X, dz = pos.z - z.Z, d2 = dx * dx + dz * dz;
            if (d2 <= r * r && d2 < bestD2) { bestD2 = d2; zone = z; }
        }
        return zone != null;
    }

    private void SyncTrenchDirectives()
    {
        if (!GameAccess.IsServer() || !model.HasGraph) return;
        TrenchWarDirectiveFeed feed = GroundControlBridge.TrenchDirectives;
        feed.BeginDirectiveUpdate(1f);

        for (int i = 0; i < model.Links.Count; i++)
        {
            Link road = model.Links[i];
            if (road.IsSeaOrAirFallback || !model.TryGetZone(road.ZoneA, out Zone a) || !model.TryGetZone(road.ZoneB, out Zone b) ||
                a.Owner == 0 || b.Owner == 0 || a.Owner == b.Owner) continue;
            AddTrench(feed, road, a, b, fromA: true);
            AddTrench(feed, road, a, b, fromA: false);
        }
        feed.EndDirectiveUpdate();

        for (int i = 0; i < model.Links.Count; i++)
        {
            Link l = model.Links[i];
            if (feed.TryGetLinkProgress(l.Id, out float linkProg, out _) && linkProg > l.EntrenchProgress + WarRules.StrengthChangeEpsilon)
                model.UpdateLinkEntrench(l.Id, linkProg);
        }

        for (int i = 0; i < model.Sectors.Count; i++)
        {
            Sector s = model.Sectors[i];
            bool trenched = false;
            for (int j = 0; j < model.SectorLinks.Count; j++)
            {
                SectorLink sl = model.SectorLinks[j];
                if ((sl.SectorA == s.Id || sl.SectorB == s.Id) && sl.EntrenchProgress >= WarTheaterRules.TrenchThreshold)
                { trenched = true; break; }
            }
            s.HasTrenchLine = trenched;
        }
    }

    private void AddTrench(TrenchWarDirectiveFeed feed, Link road, Zone a, Zone b, bool fromA)
    {
        Zone ours = fromA ? a : b;
        byte side = ours.Owner;
        FactionHQ hq = FindHqForSide(side);
        if (hq == null) return;
        int secId = model.GetSectorIdOfZone(ours.Id);
        if (model.GetSectorOrder(side, secId) == WarSectorOrderKind.Attack) return;

        int key = road.Id * 2 + (fromA ? 0 : 1);
        if (!trenchLines.TryGetValue(key, out WarPoint[] line))
        {
            const float half = 300f;
            float at = MathF.Min(RoadGeometry.HoldM(road.LengthM) + 200f, road.LengthM * 0.4f);
            (float x0, float z0) = RoadGeometry.At(road, a, b, fromA, at - 60f);
            (float x1, float z1) = RoadGeometry.At(road, a, b, fromA, at + 60f);
            float dx = x1 - x0, dz = z1 - z0, length = MathF.Sqrt(dx * dx + dz * dz);
            if (length < 1f) return;
            float x = (x0 + x1) * 0.5f, z = (z0 + z1) * 0.5f, sx = -dz / length * half, sz = dx / length * half;
            trenchLines[key] = line = new[] { new WarPoint(x - sx, z - sz), new WarPoint(x + sx, z + sz) };
        }

        bool engineers = HasEngineers(side, ours.Id, line[0]);
        float speed = engineers ? 1.45f : 1f;
        feed.AddDirective(ours.Id, road.Id, side, hq, engineers, 0.70f, speed, line);
    }

    private bool HasEngineers(byte side, int zoneId, WarPoint near)
    {
        const float rSq = 2800f * 2800f;
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (g.Side != side || g.AliveCount <= 0 || (g.Template != WarGroupTemplate.AssaultRecon && g.Template != WarGroupTemplate.Logistics)) continue;
            float dx = g.X - near.X, dz = g.Z - near.Z;
            if (g.TargetZoneId == zoneId || dx * dx + dz * dz <= rSq) return true;
        }
        return false;
    }

    private void ApplyUrbanSiegeEffects()
    {
        if (!ZoneGarrisonManager.SiegeActive || ZoneGarrisonManager.Instance == null) return;
        ZoneGarrisonManager garrisons = ZoneGarrisonManager.Instance;

        for (int i = 0; i < model.Sectors.Count; i++) model.Sectors[i].UrbanTier = 0;

        for (int i = 0; i < model.Zones.Count; i++)
        {
            Zone z = model.Zones[i];
            if (z.Kind != WarZoneKind.Town && z.Kind != WarZoneKind.Airbase && z.Kind != WarZoneKind.Port) continue;
            if (z.Kind == WarZoneKind.Town)
            {
                FactionHQ ownerHq = z.Owner != 0 ? FindHqForSide(z.Owner) : null;
                garrisons.EnsureTownZone(z.Id, z.Name, new GlobalPosition(z.X, 0f, z.Z).ToLocalPosition(), z.RadiusM, ownerHq);
            }
            if (!urbanEffectSources.TryGetValue(z.Id, out string src)) urbanEffectSources[z.Id] = src = "urban:zone:" + z.Id;
            int tier = ZoneGarrisonManager.TierForZone(z.Id);
            if (tier <= 0 && zoneAirbases.TryGetValue(z.Id, out Airbase ab) && ab != null) tier = ZoneGarrisonManager.TierFor(ab);
            if (model.TryGetSectorOfZone(z.Id, out Sector sec) && tier > sec.UrbanTier) sec.UrbanTier = (byte)Math.Clamp(tier, 0, 255);
            if (tier <= 0) { model.RemoveEffectsBySource(src); continue; }

            int intact = ZoneGarrisonManager.IntactNestsForZone(z.Id);
            int initial = ZoneGarrisonManager.InitialNestsForZone(z.Id);
            float baseBonus = 0.08f * tier * (intact / (float)Math.Max(1, initial)) * ZoneGarrisonManager.SiegeScale;
            float groupBonus = 0f;
            for (int gIdx = 0; gIdx < model.Groups.Count; gIdx++)
            {
                BattleGroup grp = model.Groups[gIdx];
                if (grp.Side == z.Owner && grp.AliveCount > 0 && grp.Mission == WarGroupMission.Garrison && grp.TargetZoneId == z.Id)
                    groupBonus += grp.Template is WarGroupTemplate.AssaultRecon or WarGroupTemplate.Armor ? 0.14f : 0.08f;
            }
            float factor = 1f + Math.Clamp(baseBonus + groupBonus, 0f, 0.65f);
            if (MathF.Abs(model.EvaluateStat(WarEffectTargetKind.Zone, z.Id, "defense", 1f, out _) - factor) > 0.02f)
            {
                model.RemoveEffectsBySource(src);
                model.AddOrUpdateEffect(new Effect(model.AllocateEffectId(), src, WarEffectTargetKind.Zone, z.Id, "defense",
                    WarEffectOp.Multiply, factor, float.PositiveInfinity, $"Urban Garrison T{tier}"));
            }
        }
    }

    private void UpdateSpottedMasks()
    {
        float now = Time.timeSinceLevelLoad;
        for (int i = 0; i < model.Groups.Count; i++) model.Groups[i].SpottedByMask = 0;
        model.CollectOwnersInto(sideListScratch);
        for (int s = 0; s < sideListScratch.Count; s++)
        {
            byte viewerSide = sideListScratch[s];
            FactionHQ viewerHq = FindHqForSide(viewerSide);
            if (viewerHq == null || viewerHq.trackingDatabase == null) continue;
            var trackingDb = viewerHq.trackingDatabase;
            for (int gi = 0; gi < model.Groups.Count; gi++)
            {
                BattleGroup g = model.Groups[gi];
                if (g.Side == viewerSide || g.UnitIds == null) continue;
                for (int u = 0; u < g.UnitIds.Length; u++)
                {
                    if (g.UnitIds[u] <= 0) continue;
                    var pid = new PersistentID { Id = (uint)g.UnitIds[u] };
                    if (trackingDb.TryGetValue(pid, out TrackingInfo ti) && ti != null && (ti.Observed() || (now - ti.lastSpottedTime) <= 60f))
                    { g.SetSpottedBy(viewerSide, true); break; }
                }
            }
        }
    }

    private void SyncNavalObjectives()
    {
        if (NavalFrontService.Active == null) return;
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        if (level == null || level.seaLanes == null) return;
        for (int i = 0; i < model.SectorLinks.Count; i++)
        {
            SectorLink sl = model.SectorLinks[i];
            if (!sl.IsSeaOrAirOnly || !model.TryGetSector(sl.SectorA, out Sector sa) || !model.TryGetSector(sl.SectorB, out Sector sb)) continue;
            if (sa.Owner == 0 || sb.Owner == 0 || sa.Owner == sb.Owner) continue;
            var mid = new GlobalPosition((sa.CenterX + sb.CenterX) * 0.5f, 0f, (sa.CenterZ + sb.CenterZ) * 0.5f);
            FactionHQ hqA = FindHqForSide(sa.Owner), hqB = FindHqForSide(sb.Owner);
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
        if (sideHqCache.TryGetValue(side, out FactionHQ cached) && cached != null) return cached;
        FactionHQ found = FactionSideMap.FindHqForSide(side);
        if (found != null) sideHqCache[side] = found;
        return found;
    }

    private byte SideByName(string name)
    {
        if (string.IsNullOrEmpty(name)) return 0;
        var hqs = FactionRegistry.GetAllHQs();
        if (hqs != null)
            foreach (FactionHQ hq in hqs)
                if (hq != null && hq.faction != null && string.Equals(hq.faction.factionName, name, StringComparison.OrdinalIgnoreCase))
                    return sideMap.SideOf(hq);
        return 0;
    }

    private static int HashSector(Sector s)
    {
        unchecked
        {
            int h = 17 + s.Id;
            h = h * 31 + (int)s.Archetype + s.Owner * 7 + s.ContenderOwner * 13 + (s.IsContested ? 257 : 0);
            h = h * 31 + (int)MathF.Round(s.CaptureProgress01 * 25f) + (int)MathF.Round(s.Supply * 20f) * 7 + (int)MathF.Round(s.Strength * 20f) * 13;
            h = h * 31 + s.UrbanTier * 3 + (s.HasTrenchLine ? 1 : 0) + s.PlantMask * 5 + s.PlantStandingMask * 11 + s.PlantRebuildSec;
            h = h * 31 + s.Fuel + s.Munitions * 3 + s.Components * 7 + s.Nuclear * 13 + s.GdpMillions + s.ManpowerPerMin + s.CashPerMin * 17;
            h = h * 31 + s.FactoryIntact * 5 + s.FactoryDamaged * 11 + (int)MathF.Round(s.EconEfficiency01 * 20f) + (s.UnderInterdiction ? 19 : 0);
            h = h * 31 + (s.FortressIntact ? 29 : 0) + s.FortressRebuildSec * 3 + (int)MathF.Round(s.FortressX * 0.05f) + (int)MathF.Round(s.FortressZ * 0.05f);
            return h;
        }
    }

    private int ComputeSectorOrdersHash()
    {
        unchecked
        {
            int h = 17 + model.SectorOrders.Count * 31;
            for (int i = 0; i < model.SectorOrders.Count; i++)
            { SectorSideOrder o = model.SectorOrders[i]; h = h * 31 + o.Side + o.SectorId * 7 + (int)o.Kind * 19; }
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
                h = h * 31 + g.Id + g.Side * 7 + g.TargetZoneId * 19 + g.AssignedSectorId * 23 + (int)g.SectorOrder * 3;
                h = h * 31 + (int)g.Template * 5 + (int)g.Mission * 23 + (int)g.Stance * 29 + g.MaxCount + g.LeaderUnitId * 3 + g.UnitIds.Length * 11 + g.SpottedByMask * 37;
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
            { WarGeneral g = model.Generals[i]; h = h * 31 + g.Id + (int)g.AttachmentKind * 7 + g.AttachmentTargetId * 13 + (int)g.Status * 19 + g.PhysicalUnitId; }
            return h;
        }
    }

    private int ComputeSidesHash()
    {
        unchecked
        {
            int h = 17 + model.SideStates.Count;
            foreach (KeyValuePair<byte, WarSideState> kv in model.SideStates)
            {
                WarSideState st = kv.Value;
                h = h * 31 + st.Side + st.Production.IntactFactories * 3 + st.Production.DamagedFactories * 5 +
                    (int)MathF.Round(st.Production.SyntheticCapacity * 100f) + (int)MathF.Round(st.Production.IndustrialEfficiencyPct * 10f) * 7;
                for (int c = 0; c < WarCategoryProduction.CategoryCount; c++) h = h * 31 + st.Production.Points[c] + st.Production.CategoryStocks[c] * 7;
                h = h * 31 + (int)MathF.Round(st.Economy.GdpMillions) + (int)MathF.Round(st.Economy.Funds) + st.Economy.ManpowerCasualties;
                h = h * 31 + (int)MathF.Floor(st.Economy.NextHistorySampleAt);
            }
            return h;
        }
    }

    private int ComputeContractsHash()
    {
        unchecked
        {
            int h = 17 + model.Contracts.Count;
            for (int i = 0; i < model.Contracts.Count; i++)
            { WarContract c = model.Contracts[i]; h = h * 31 + c.Id + (int)c.Status * 7 + (int)MathF.Round(c.Progress * 20f) + c.AcceptedByPlayerId.GetHashCode(); }
            return h;
        }
    }

    private int ComputeStructuralHash()
    {
        unchecked
        {
            int h = 17 + model.GraphId * 31;
            for (byte s = 1; s < MaxTrackedSides; s++)
            { GeneralSeatState seat = commands.GetOrCreateSeat(s); h = h * 31 + (seat.HasPlayerSeat ? 1 : 0) + (seat.SeatLocked ? 2 : 0) + seat.HolderPlayerId.GetHashCode(); }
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
            SyncSectorBordersFromTerritory();
            return model.ToSnapshotView();
        }
    }

    WarSnapshotView IWarCommandPort.ViewerSnapshot
    {
        get
        {
            byte side = GetLocalSide();
            model.LocalViewerSide = side;
            SyncSectorBordersFromTerritory();
            return GameAccess.IsServer() ? model.ToViewerSnapshotView(side) : model.ToSnapshotView();
        }
    }

    bool IWarCommandPort.TryGetZone(int zoneId, out WarZoneView zone) => model.TryGetZoneView(zoneId, out zone);
    bool IWarCommandPort.TryGetSector(int sectorId, out WarSectorView sector) => model.TryGetSectorView(sectorId, out sector);
    bool IWarCommandPort.TryGetSectorOfZone(int zoneId, out WarSectorView sector) => model.TryGetSectorOfZoneView(zoneId, out sector);
    bool IWarCommandPort.TryGetPool(byte side, out WarPoolView pool) => model.TryGetPoolView(side, out pool);
    void IWarCommandPort.ResetScene() => ResetForScene();
    bool IWarCommandPort.IsClusteredGroundUnit(uint persistentId) => GroundControlBridge.IsClusteredGroundUnit(persistentId);

    byte IWarCommandPort.LocalSide => GetLocalSide();
    WarSeatView IWarCommandPort.GetSeat(byte side) => GetSeatView(side);
    WarOrderResult IWarCommandPort.TakeSeat() => TakeSeatLocal();
    WarOrderResult IWarCommandPort.ReleaseSeat() => ReleaseSeatLocal();
    WarOrderResult IWarCommandPort.AppointSeat(ulong playerId) => AppointSeatLocal(playerId);
    WarOrderResult IWarCommandPort.LockSeat(bool locked) => SetSeatLockedLocal(locked);

    WarStockpileUnitView[] IWarCommandPort.ReadStockpile(byte side) => ReadStockpileView(side);
    WarGeneralView[] IWarCommandPort.ReadGenerals(byte side) => ReadGeneralsView(side);
    WarGroupTemplateStatusView[] IWarCommandPort.ReadGroupTemplates(byte side) => ReadGroupTemplatesView(side);
    WarCategoryProductionView IWarCommandPort.ReadCategoryProduction(byte side) => WarCategoryProduction.BuildView(model, side, FactoryOrdersEnabled());
    WarEconomyTelemetryView IWarCommandPort.ReadEconomyTelemetry(byte side) => WarEconomyModel.BuildView(model, side);
    float IWarCommandPort.GetOpsCostFactor(byte side) => WarTheaterRules.GetOpsCostFactor(model, side);

    WarOrderResult IWarCommandPort.DeployGroupInSector(WarGroupTemplate template, int sectorId, bool allowEmergencyBuy) => DeployGroupInSectorLocal(template, sectorId, allowEmergencyBuy);
    WarOrderResult IWarCommandPort.CommandGroupsToSector(int[] groupIds, int sectorId, WarSectorOrderKind order, WarGroupStance? stance) => CommandGroupsToSectorLocal(groupIds, sectorId, order, stance);
    WarOrderResult IWarCommandPort.AssignGeneral(int generalId, WarGeneralAttachmentKind kind, int targetId) => AssignGeneralLocal(generalId, kind, targetId);
    WarOrderResult IWarCommandPort.FortifySector(int sectorId) => FortifySectorLocal(sectorId);
    WarOrderResult IWarCommandPort.AcceptContract(int contractId) => AcceptContractLocal(contractId);
    WarOrderResult IWarCommandPort.CancelContract(int contractId) => CancelContractLocal(contractId);
    WarOrderResult IWarCommandPort.AdjustProduction(byte side, string outputKey, int delta) => AdjustProductionHost(side, outputKey, 0, delta);
    WarOrderResult IWarCommandPort.SetCategoryAllocation(byte side, WarProductionCategory category, int deltaPoints) => AdjustCategoryAllocationLocal(side, category, deltaPoints);
    WarOrderResult IWarCommandPort.ApplyEconomyPreset(byte side, WarEconomyPreset preset) => ApplyEconomyPresetLocal(side, preset);
    void IWarCommandPort.RequestResync() => net?.RequestResyncFromServer();

    bool IWarOpsHostPort.TrySpendPool(byte side, float cost) => TrySpendPoolHost(side, cost);
    void IWarOpsHostPort.AddOrUpdateEffect(WarEffectSpec spec) => AddOrUpdateEffectHost(spec);
    int IWarOpsHostPort.RemoveEffectsBySource(string sourceId) => RemoveEffectsBySourceHost(sourceId);
    void IWarOpsHostPort.EmitOpsContract(byte side, int zoneId, string sourceLabel, float x, float z) => EmitOpsContractHost(side, zoneId, sourceLabel, x, z);

    private bool TrySpendPoolHost(byte side, float cost)
    {
        if (!GameAccess.IsServer() || !model.HasGraph || !WarSupplyLogic.TrySpendOpsPool(model, side, cost)) return false;
        MarkAndBroadcastOpsChange();
        return true;
    }

    private void AddOrUpdateEffectHost(WarEffectSpec spec)
    {
        if (!GameAccess.IsServer() || !model.HasGraph) return;
        model.AddOrUpdateEffect(new Effect(spec.Id != 0 ? spec.Id : nextOpsEffectId++, spec.SourceId, spec.TargetKind, spec.TargetId, spec.Stat, spec.Op, spec.Factor, spec.UntilGameTime, spec.Label));
        MarkAndBroadcastOpsChange();
    }

    private int RemoveEffectsBySourceHost(string sourceId)
    {
        if (!GameAccess.IsServer() || !model.HasGraph) return 0;
        int removed = model.RemoveEffectsBySource(sourceId);
        if (removed > 0) MarkAndBroadcastOpsChange();
        return removed;
    }

    private void EmitOpsContractHost(byte side, int zoneId, string sourceLabel, float x, float z)
    {
        if (!GameAccess.IsServer() || !model.HasGraph || !Living) return;
        int before = model.Contracts.Count;
        WarTheaterRules.EmitOpsContract(model, side, zoneId, sourceLabel, x, z);
        if (model.Contracts.Count > before && side != GetLocalSide() && GetLocalSide() != 0)
            WarState.RecordCausalFeedback($"Enemy {(string.IsNullOrWhiteSpace(sourceLabel) ? "EW truck" : sourceLabel)} active", model.GameTime);
        MarkAndBroadcastOpsChange();
    }

    private void TellSide(byte side, string sentence)
    {
        if (side == GetLocalSide() && !string.IsNullOrEmpty(sentence))
            WarState.RecordCausalFeedback(sentence, model.GameTime);
    }

    private void MarkAndBroadcastOpsChange() { model.MarkDirty(); opsPending = true; }

    internal byte LocalSide => GetLocalSide();
    private byte GetLocalSide() => GameAccess.TryGetLocalFaction(out FactionHQ hq) ? sideMap.SideOf(hq) : (byte)0;

    private WarSeatView GetSeatView(byte side)
    {
        if (side == 0) return new WarSeatView(0, false, string.Empty, 0UL, false, false);
        ulong localId = LocalPlayerId();
        if (GameAccess.IsServer()) return commands.GetSeatView(side, localId, GameManager.gameState == GameState.Multiplayer);
        if (remoteSeats.TryGetValue(side, out WarSeatSnapshot rs))
            return new WarSeatView(side, rs.HasPlayerSeat, rs.HolderName, rs.HolderPlayerId, (!rs.HasPlayerSeat && !rs.SeatLocked) || rs.HolderPlayerId == localId, false, rs.SeatLocked);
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
        WarOrderResult r = commands.SetSeatLocked(side, id, isHost: true, locked); FinishLocalAction(ref r); return r;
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
        WarOrderResult r = AppointSeatHost(side, targetPlayerId, true); FinishLocalAction(ref r); return r;
    }

    private WarGeneralView[] ReadGeneralsView(byte side)
    {
        byte viewer = GetLocalSide();
        var list = new List<WarGeneralView>(WarGeneralCatalog.RosterSizePerSide);
        bool own = viewer == 0 || viewer == side;
        for (int i = 0; i < model.Generals.Count; i++)
        {
            WarGeneral g = model.Generals[i];
            if (g.Side != side) continue;
            if (!own && !g.IsSpottedBy(viewer)) continue;
            list.Add(g.ToView(viewer));
        }
        return list.Count > 0 ? list.ToArray() : Array.Empty<WarGeneralView>();
    }

    private WarOrderResult DeployGroupInSectorLocal(WarGroupTemplate template, int sectorId, bool allowEmergencyBuy)
    {
        byte side = GetLocalSide();
        if (side == 0) return new WarOrderResult(false, "Join a faction to deploy army groups");
        if (!GameAccess.IsServer())
            return SendRemoteOrder(new WarOrderMessage { Action = (byte)WarOrderAction.DeployGroupInSector, Side = side, Template = (byte)template, SectorId = sectorId, Flag = allowEmergencyBuy }, "Deploying army group");
        WarOrderResult r = commands.DeployGroupInSector(model, side, LocalPlayerId(), GameManager.gameState == GameState.SinglePlayer, template, sectorId, allowEmergencyBuy, DeployGroupHost);
        FinishLocalAction(ref r);
        return r;
    }

    private WarOrderResult CommandGroupsToSectorLocal(int[] groupIds, int sectorId, WarSectorOrderKind order, WarGroupStance? stance)
    {
        byte side = GetLocalSide();
        if (side == 0) return new WarOrderResult(false, "Join a faction to command army groups");
        if (!GameAccess.IsServer())
            return SendRemoteOrder(new WarOrderMessage { Action = (byte)WarOrderAction.CommandGroupsToSector, Side = side, GroupIds = groupIds, SectorId = sectorId, Order = (byte)order, Stance = stance.HasValue ? (byte)stance.Value : WarNet.KeepOwn }, "Sending army group order");
        WarOrderResult r = CommandGroupsToSectorHost(side, LocalPlayerId(), GameManager.gameState == GameState.SinglePlayer, groupIds, sectorId, order, stance);
        FinishLocalAction(ref r);
        return r;
    }

    private WarOrderResult CommandGroupsToSectorHost(byte side, ulong actorId, bool isSp, int[] groupIds, int sectorId, WarSectorOrderKind order, WarGroupStance? stance) =>
        commands.CommandGroupsToSector(model, side, actorId, isSp, groupIds, sectorId, order, stance, groupId => GroundControlBridge.WakeGroup(groupId, clearHoldPosition: true));

    private WarOrderResult ApplyEconomyPresetLocal(byte side, WarEconomyPreset preset)
    {
        byte localSide = GetLocalSide();
        if (side == 0) side = localSide;
        if (side == 0 || side != localSide) return new WarOrderResult(false, "Join the faction to apply economy preset");
        if (!GameAccess.IsServer())
            return SendRemoteOrder(new WarOrderMessage { Action = (byte)WarOrderAction.ApplyEconomyPreset, Side = side, EconomyPreset = (byte)preset }, "Applying economy preset");
        WarOrderResult r = commands.ApplyEconomyPreset(model, side, LocalPlayerId(), GameManager.gameState == GameState.SinglePlayer, preset);
        if (r.Accepted) sideEconomyForceSync = true;
        FinishLocalAction(ref r);
        return r;
    }

    private WarOrderResult AssignGeneralLocal(int generalId, WarGeneralAttachmentKind kind, int targetId)
    {
        byte side = GetLocalSide();
        if (side == 0) return new WarOrderResult(false, "Join a faction first");
        if (!GameAccess.IsServer())
            return SendRemoteOrder(new WarOrderMessage { Action = (byte)WarOrderAction.AssignGeneral, Side = side, GeneralId = generalId, AttachmentKind = (byte)kind, AttachmentTargetId = targetId }, "Assigning commander");
        WarOrderResult r = AssignGeneralHost(side, LocalPlayerId(), GameManager.gameState == GameState.SinglePlayer, generalId, kind, targetId);
        FinishLocalAction(ref r);
        return r;
    }

    private WarOrderResult AssignGeneralHost(byte side, ulong actorId, bool isSp, int generalId, WarGeneralAttachmentKind kind, int targetId)
    {
        bool requiresAir = false;
        WarGeneral g = model.FindGeneral(generalId);
        if (g != null && kind != WarGeneralAttachmentKind.Unassigned && TryResolveAssignmentDest(side, kind, targetId, out float dx, out float dz))
            requiresAir = WarGeneralTransitService.RequiresAirTransit(model, g, dx, dz);
        WarOrderResult res = commands.AssignGeneral(model, side, actorId, isSp, generalId, kind, targetId, requiresAir);
        if (res.Accepted) generalTransit.Tick(model, FindHqForSide, IsPrimevaFaction, Time.time, routeScheduler);
        return res;
    }

    private bool TryResolveAssignmentDest(byte side, WarGeneralAttachmentKind kind, int targetId, out float x, out float z)
    {
        x = z = 0f;
        if (kind == WarGeneralAttachmentKind.Sector && model.TryGetSector(targetId, out Sector sec))
        { x = sec.CenterX; z = sec.CenterZ; return true; }
        if (kind == WarGeneralAttachmentKind.Group && model.TryGetGroup(targetId, out BattleGroup grp))
        { x = grp.X; z = grp.Z; return true; }
        if (kind == WarGeneralAttachmentKind.TheaterHq)
        {
            for (int i = 0; i < model.Zones.Count; i++)
                if (model.Zones[i].Owner == side && (model.Zones[i].Kind == WarZoneKind.Airbase || i == model.Zones.Count - 1))
                { x = model.Zones[i].X; z = model.Zones[i].Z; return true; }
        }
        return false;
    }

    private WarOrderResult FortifySectorLocal(int sectorId)
    {
        byte side = GetLocalSide();
        if (side == 0) return new WarOrderResult(false, "Join a faction first");
        if (!GameAccess.IsServer())
            return SendRemoteOrder(new WarOrderMessage { Action = (byte)WarOrderAction.FortifySector, Side = side, SectorId = sectorId }, "Fortifying sector");
        WarOrderResult r = FortifySectorHost(side, LocalPlayerId(), GameManager.gameState == GameState.SinglePlayer, sectorId);
        FinishLocalAction(ref r);
        return r;
    }

    private WarOrderResult FortifySectorHost(byte side, ulong actorId, bool isSp, int sectorId)
    {
        return commands.FortifySector(model, side, actorId, isSp, sectorId, (s, zoneId) =>
        {
            if (!model.TryGetZone(zoneId, out Zone z) || z.Owner != s)
                return new WarOrderResult(false, "No owned zone in sector to fortify");
            FactionHQ hq = FindHqForSide(s);
            if (hq == null) return new WarOrderResult(false, "Faction HQ unavailable");
            if (ZoneGarrisonManager.Instance != null && ZoneGarrisonManager.Instance.FortifyZone(zoneId, hq, 4, 1.25f))
                return new WarOrderResult(true, $"Fortifying {z.Name}");
            string src = "fortify:zone:" + z.Id;
            model.RemoveEffectsBySource(src);
            model.AddOrUpdateEffect(new Effect(model.AllocateEffectId(), src, WarEffectTargetKind.Zone, z.Id, "defense",
                WarEffectOp.Multiply, 1.20f, model.GameTime + 300f, $"Fortified {z.Name}"));
            return new WarOrderResult(true, $"Field fortifications ordered at {z.Name}");
        });
    }

    private WarOrderResult AdjustCategoryAllocationLocal(byte side, WarProductionCategory category, int delta)
    {
        byte localSide = GetLocalSide();
        if (side == 0) side = localSide;
        if (side == 0 || side != localSide) return new WarOrderResult(false, "Join the faction to adjust production");
        if (!GameAccess.IsServer())
            return SendRemoteOrder(new WarOrderMessage { Action = (byte)WarOrderAction.SetCategoryAllocation, Side = side, Category = (byte)category, FactoryChange = delta }, "Updating production allocation");
        WarOrderResult r = commands.AdjustCategoryAllocation(model, side, LocalPlayerId(), GameManager.gameState == GameState.SinglePlayer, category, delta);
        if (r.Accepted) sideEconomyForceSync = true;
        FinishLocalAction(ref r);
        return r;
    }

    private WarOrderResult AcceptContractLocal(int contractId)
    {
        byte side = GetLocalSide();
        if (side == 0) return new WarOrderResult(false, "Join a faction first");
        if (!GameAccess.IsServer()) return SendRemoteOrder(new WarOrderMessage { Action = (byte)WarOrderAction.AcceptContract, Side = side, ContractId = contractId }, "Contract accept sent");
        (ulong id, string name) = LocalIdentity();
        WarOrderResult r = commands.AcceptContract(model, side, contractId, id, name); FinishLocalAction(ref r); return r;
    }

    private WarOrderResult CancelContractLocal(int contractId)
    {
        byte side = GetLocalSide();
        if (side == 0) return new WarOrderResult(false, "Join a faction first");
        if (!GameAccess.IsServer()) return SendRemoteOrder(new WarOrderMessage { Action = (byte)WarOrderAction.CancelContract, Side = side, ContractId = contractId }, "Contract cancel sent");
        (ulong id, _) = LocalIdentity();
        WarOrderResult r = commands.CancelContract(model, side, contractId, id, isHost: true); FinishLocalAction(ref r); return r;
    }

    private WarOrderResult SendRemoteOrder(WarOrderMessage msg, string pendingText)
    {
        bool sent = net != null && net.SendOrderToServer(msg);
        return new WarOrderResult(sent, sent ? pendingText : "Not connected to host");
    }

    private void FinishLocalAction(ref WarOrderResult result)
    {
        result = commands.NoteSeatTaken(result);
        if (!string.IsNullOrEmpty(result.CausalSentence)) WarState.RecordCausalFeedback(result.CausalSentence, model.GameTime);
        if (result.Accepted) { PlayDuringFeedback(); SyncGroupSteering(); PublishChanges(Time.unscaledTime, forceSnapshot: false); }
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

    private void ReleaseVacantSeats()
    {
        if (GameManager.gameState != GameState.Multiplayer) return;
        NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
        if (network == null || network.Server == null || !network.Server.Active) return;
        for (byte side = 1; side < MaxTrackedSides; side++)
        {
            GeneralSeatState seat = commands.GetOrCreateSeat(side);
            if (!seat.HasPlayerSeat || FindFactionPlayer(side, seat.HolderPlayerId) != null) continue;
            string holder = seat.HolderName;
            WarOrderResult released = commands.ReleaseSeat(side, seat.HolderPlayerId, true, generalAi);
            model.MarkDirty();
            if (released.Accepted) TellSide(side, holder + " left the command seat. AI general resumes command.");
        }
    }

    private Player FindFactionPlayer(byte side, ulong playerId)
    {
        if (GameManager.GetLocalPlayer(out Player local) && local != null && PlayerIdentity.Of(local) == playerId && SideOf(local.HQ) == side) return local;
        NetworkManagerNuclearOption netMgr = GameAccess.NetworkManagerOrNull;
        NetworkServer server = netMgr != null ? netMgr.Server : null;
        if (server != null && server.Active)
        {
            IReadOnlyList<INetworkPlayer> players = server.AuthenticatedPlayers;
            for (int i = 0; i < players.Count; i++)
                if (players[i] != null && players[i].IsConnected && players[i].TryGetPlayer<Player>(out Player p) &&
                    p != null && PlayerIdentity.Of(p) == playerId && SideOf(p.HQ) == side) return p;
        }
        return null;
    }

    private bool IsAvailable() => MissionManager.IsRunning && model.HasGraph && (GameAccess.IsServer() || remoteSynced);
    private static float CurrentMissionTime() { MissionManager mm = NetworkSceneSingleton<MissionManager>.i; return mm != null ? mm.MissionTime : Time.timeSinceLevelLoad; }
}
