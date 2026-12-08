using System;
using System.Collections.Generic;
using BepInEx.Logging;
using Mirage;
using Newtonsoft.Json.Linq;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain.TheaterOps;
using BoscaliSummer.Features.Theater.Domain.Trenches;
using BoscaliSummer.Features.Theater.Domain.War;
using BoscaliSummer.Features.Theater.Runtime.TheaterOps;
using BoscaliSummer.Features.Theater.Runtime.Trenches;
using BoscaliSummer.Features.Theater.Runtime.UrbanCombat;
using BoscaliSummer.Features.Theater.Visuals.Trenches;

namespace BoscaliSummer.Features.Theater.Runtime.War;

[DefaultExecutionOrder(60)]
internal sealed class WarSpineService : MonoBehaviour, ISceneService
{
    internal static WarSpineService Active { get; private set; }

    private const float UpdateIntervalSeconds = 1.5f;
    private const float SnapshotHeartbeatSeconds = 20f;
    private const float MinUnitSearchRadiusM = 2500f;
    private const int MaxTrackedSides = 16;
    private const int UnitSweepSliceBudget = 32;

    private readonly WarModel model = new WarModel();
    private readonly WarGeneralAi generalAi = new WarGeneralAi();
    private readonly WarCommandController commands = new WarCommandController();
    private readonly WarSupplyLogistics supplyLogistics = new WarSupplyLogistics();
    private readonly WarSideMap sideMap = new WarSideMap();
    private readonly Dictionary<int, Airbase> zoneAirbases = new Dictionary<int, Airbase>(16);
    private readonly Dictionary<int, List<Building>> zoneBuildings = new Dictionary<int, List<Building>>(16);
    private readonly Dictionary<byte, WarSeatSnapshot> remoteSeats = new Dictionary<byte, WarSeatSnapshot>(4);
    private readonly List<WarZoneDelta> zoneDeltas = new List<WarZoneDelta>(32);
    private readonly List<WarLinkDelta> linkDeltaScratch = new List<WarLinkDelta>(64);
    private readonly List<WarPoolSnapshot> poolScratch = new List<WarPoolSnapshot>(8);
    private readonly List<WarRegimentDelta> regimentDeltaScratch = new List<WarRegimentDelta>(32);
    private readonly List<WarOffensiveDelta> offensiveDeltaScratch = new List<WarOffensiveDelta>(8);
    private readonly List<WarUnitInput> unitInputs = new List<WarUnitInput>(256);
    private List<WarUnitInput> stagingUnitInputs = new List<WarUnitInput>(256);
    private List<WarUnitInput> committedUnitInputs = new List<WarUnitInput>(256);

    private float[] zoneSidePower = Array.Empty<float>();
    private float[] stagingZoneSidePower = Array.Empty<float>();
    private float[] zoneSearchRadiusSq = Array.Empty<float>();
    private byte[] prevOwners = Array.Empty<byte>();
    private float[] prevStrengths = Array.Empty<float>();
    private float[] prevSupplies = Array.Empty<float>();
    private float[] prevHolds = Array.Empty<float>();
    private byte[] prevCandidates = Array.Empty<byte>();
    private float[] prevLinkFlows = Array.Empty<float>();
    private readonly Dictionary<int, (float Readiness, float Eta)> prevRegiments = new Dictionary<int, (float, float)>(64);
    private readonly Dictionary<int, (WarOffensivePhase Phase, float Progress, float BuildUp)> prevOffensives = new Dictionary<int, (WarOffensivePhase, float, float)>(8);
    private readonly Dictionary<byte, (float Balance, float Income, float Spent)> prevPools = new Dictionary<byte, (float, float, float)>(8);

    private WarNet net;
    private WarRegimentSteerer steerer;
    private TrenchInstancedRenderer trenchVisuals;
    private WarStateAdapters adapters;
    private ManualLogSource logger;
    private float nextUpdate;
    private float lastTickTime;
    private float nextHeartbeat;
    private int lastStructuralHash;
    private bool remoteSynced;
    private JObject pendingRestore;
    private int nextOpsEffectId = 900000;
    private int sweepCursor;
    private bool hasCommittedSweep;

    private readonly Dictionary<int, Building> frontHqUnits = new Dictionary<int, Building>(8);
    private readonly Dictionary<int, int> frontHqUnitToFront = new Dictionary<int, int>(8);
    private readonly Dictionary<int, (float Penalty, float Until)> zoneKillPenalties = new Dictionary<int, (float, float)>(16);
    private readonly Dictionary<byte, (int Count, float WindowStart)> sideLossWindows = new Dictionary<byte, (int, float)>(4);
    private readonly HashSet<int> activeTrenchLinkIds = new HashSet<int>();
    private readonly HashSet<int> launchedAirAssaultIds = new HashSet<int>();
    private readonly Dictionary<byte, FactionHQ> sideHqCache = new Dictionary<byte, FactionHQ>(8);
    private readonly Dictionary<int, string> seaObjectiveKeys = new Dictionary<int, string>(16);
    private BuildingDefinition hqBuildingDef;
    private bool hqDefSearched;
    private int prevSidesHash;
    private int prevContractsHash;
    private int prevWorldEventHash;
    private int prevFlaresHash;
    private int prevFrontMetaHash;
    private float[] prevLinkEntrench = Array.Empty<float>();

    internal bool HasGraph => model.HasGraph;
    internal static int ActiveGeometryRevision => Active != null ? Active.model.GeometryRevision : WarState.Revision;
    internal WarModel Model => model;
    internal WarRegimentSteerer Steerer => steerer;
    internal WarSupplyLogistics Supply => supplyLogistics;
    internal WarStateAdapters Adapters => adapters ??= new WarStateAdapters(this);

    private void Awake()
    {
        Active = this;
        adapters ??= new WarStateAdapters(this);
        BindWarState();
    }

    internal void Configure(WarNet warNet, WarRegimentSteerer regimentSteerer, ManualLogSource log, TrenchInstancedRenderer trenches = null)
    {
        net = warNet;
        steerer = regimentSteerer;
        trenchVisuals = trenches;
        logger = log;
        adapters ??= new WarStateAdapters(this);
        BindWarState();
    }

    public void ResetForScene()
    {
        model.Reset();
        generalAi.Reset();
        commands.Reset();
        supplyLogistics.Reset();
        sideMap.Clear();
        zoneAirbases.Clear();
        zoneBuildings.Clear();
        remoteSeats.Clear();
        zoneDeltas.Clear();
        linkDeltaScratch.Clear();
        poolScratch.Clear();
        regimentDeltaScratch.Clear();
        offensiveDeltaScratch.Clear();
        unitInputs.Clear();
        stagingUnitInputs.Clear();
        committedUnitInputs.Clear();
        prevRegiments.Clear();
        prevOffensives.Clear();
        prevPools.Clear();
        frontHqUnits.Clear();
        frontHqUnitToFront.Clear();
        zoneKillPenalties.Clear();
        sideLossWindows.Clear();
        activeTrenchLinkIds.Clear();
        launchedAirAssaultIds.Clear();
        sideHqCache.Clear();
        seaObjectiveKeys.Clear();
        hqBuildingDef = null;
        hqDefSearched = false;
        prevSidesHash = prevContractsHash = prevWorldEventHash = prevFlaresHash = prevFrontMetaHash = 0;
        if (adapters != null) adapters.Reset();
        if (trenchVisuals != null) trenchVisuals.ResetForScene();
        sweepCursor = 0;
        hasCommittedSweep = false;
        nextUpdate = 0f;
        lastTickTime = 0f;
        nextHeartbeat = 0f;
        lastStructuralHash = 0;
        remoteSynced = false;
        pendingRestore = null;
        nextOpsEffectId = 900000;
        if (steerer != null) steerer.ResetForScene();
        if (net != null) net.ResetForScene();
    }

    internal void TeardownReset()
    {
        ResetForScene();
        WarState.Unbind();
    }

    private void OnDestroy()
    {
        TeardownReset();
        if (ReferenceEquals(Active, this)) Active = null;
    }

    internal byte SideOf(FactionHQ hq) => sideMap.SideOf(hq);

    internal WarModelSnapshot ExportSnapshot() => model.ExportSnapshot();

    internal WarSeatSnapshot[] ExportSeats()
    {
        var list = new List<WarSeatSnapshot>(4);
        for (byte s = 1; s <= 8; s++)
        {
            if (!HasSideZonesOrSeat(s)) continue;
            GeneralSeatState st = commands.GetOrCreateSeat(s);
            list.Add(new WarSeatSnapshot { Side = s, HasPlayerSeat = st.HasPlayerSeat, HolderPlayerId = st.HolderPlayerId, HolderName = st.HolderName });
        }
        return list.Count > 0 ? list.ToArray() : Array.Empty<WarSeatSnapshot>();
    }

    internal void ClearRemoteView() { if (!GameAccess.IsServer()) { remoteSynced = false; remoteSeats.Clear(); model.Reset(); } }

    internal void ApplyRemoteSnapshot(WarModelSnapshot snapshot, WarSeatSnapshot[] seats)
    {
        if (GameAccess.IsServer() || snapshot == null) return;
        model.ApplySnapshot(snapshot);
        remoteSeats.Clear();
        if (seats != null) for (int i = 0; i < seats.Length; i++) if (seats[i].Side != 0) remoteSeats[seats[i].Side] = seats[i];
        remoteSynced = model.HasGraph; SyncTrenchVisuals(); adapters?.NotifyEventTick();
    }

    internal void ApplyRemoteDelta(WarModelDelta delta)
    { if (!GameAccess.IsServer() && delta != null && model.HasGraph) { model.ApplyDelta(delta); SyncTrenchVisuals(); adapters?.NotifyEventTick(); } }

    internal WarOrderResult ApplyNetworkOrder(ulong senderId, string senderName, bool senderIsHost, WarOrderMessage msg)
    {
        if (!GameAccess.IsServer() || !model.HasGraph) return new WarOrderResult(false, "Theater not active");
        WarOrderResult result = (WarOrderAction)msg.Action switch
        {
            WarOrderAction.TakeSeat => commands.TakeSeat(msg.Side, senderId, senderName, generalAi),
            WarOrderAction.ReleaseSeat => commands.ReleaseSeat(msg.Side, senderId, senderIsHost, generalAi),
            WarOrderAction.AppointSeat => commands.AppointSeat(msg.Side, msg.TargetPlayerId, ResolvePlayerName(msg.TargetPlayerId), senderIsHost, generalAi),
            WarOrderAction.ExecuteOrder => msg.Verb <= (byte)WarVerbKind.Aggressiveness && msg.Posture <= (byte)WarPosture.FallBack && msg.Aggressiveness <= (byte)WarAggressiveness.Rush
                ? commands.ExecuteOrder(model, generalAi, senderId, false, new WarOrder
                {
                    Side = msg.Side, Verb = (WarVerbKind)msg.Verb, FrontId = msg.FrontId, ZoneId = msg.ZoneId, RegimentId = msg.RegimentId,
                    TargetFrontId = msg.TargetFrontId, Posture = (WarPosture)msg.Posture, Aggressiveness = (WarAggressiveness)msg.Aggressiveness, IsAirAssault = msg.IsAirAssault,
                })
                : new WarOrderResult(false, "Invalid order parameters"),
            WarOrderAction.SetDoctrine => msg.Doctrine <= (byte)WarDoctrine.ShadowWar
                ? WarTheaterRules.SetDoctrine(model, msg.Side, (WarDoctrine)msg.Doctrine) : new WarOrderResult(false, "Invalid doctrine"),
            WarOrderAction.PickCabinetChoice => WarTheaterRules.PickCabinetChoice(model, msg.Side, msg.CardSerial, msg.ChoiceIndex, senderName),
            WarOrderAction.AcceptContract => commands.AcceptContract(model, msg.Side, msg.ContractId, senderId, senderName),
            WarOrderAction.CancelContract => commands.CancelContract(model, msg.Side, msg.ContractId, senderId, senderIsHost),
            _ => new WarOrderResult(false, "Unknown order action"),
        };
        if (result.Accepted) { if (steerer != null) steerer.SyncAssignments(model); lastStructuralHash = ComputeStructuralHash(); SnapshotBaseline(); }
        return result;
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
        return new JObject { ["revision"] = model.Revision, ["gameTime"] = model.GameTime, ["zones"] = zones, ["sides"] = sidesArr, ["links"] = linksArr };
    }

    internal void RestoreSaveStub(JToken token)
    {
        if (!(token is JObject obj)) return;
        if (model.HasGraph) ApplySaveStub(obj);
        else pendingRestore = obj;
    }

    private void Update()
    {
        if (!MissionManager.IsRunning || !GameAccess.IsServer()) return;
        float now = Time.unscaledTime;
        if (!model.HasGraph)
        {
            if (now < nextUpdate) return;
            nextUpdate = now + UpdateIntervalSeconds; lastTickTime = now;
            TryInitializeGraph(now);
            return;
        }
        StepUnitSweepSlice(UnitSweepSliceBudget);
        if (now < nextUpdate) return;
        nextUpdate = now + UpdateIntervalSeconds;
        float dt = lastTickTime > 0f ? Math.Clamp(now - lastTickTime, 0.1f, 5f) : UpdateIntervalSeconds;
        lastTickTime = now;
        StepServer(now, dt);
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
                            if (dx * dx + dz * dz <= zoneSearchRadiusSq[zi]) stagingZoneSidePower[zi * MaxTrackedSides + side] += power;
                        }
                }
            }
            if (steerer != null && unit is GroundVehicle gv) steerer.CollectSlicedVehicle(gv, sideMap, stagingUnitInputs, supplyLogistics.IsConvoyVehicle);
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
        if (pendingRestore != null) { ApplySaveStub(pendingRestore); pendingRestore = null; }
        EvaluateZones(0f, applyCaptureHysteresis: false);
        if (steerer != null) steerer.CollectUnitInputs(sideMap, unitInputs, supplyLogistics.IsConvoyVehicle); else unitInputs.Clear();
        committedUnitInputs.Clear(); committedUnitInputs.AddRange(unitInputs); hasCommittedSweep = true; sweepCursor = 0;
        generalAi.Tick(model, unitInputs, 0f, applyDomainCombat: false);
        SyncSideMoraleEffects(); SyncFrontHqUnits(); SyncTrenchVisuals();
        if (steerer != null) steerer.SyncAssignments(model);
        SnapshotBaseline(); lastStructuralHash = ComputeStructuralHash();
        if (net != null) net.BroadcastSnapshot();
        nextHeartbeat = now + SnapshotHeartbeatSeconds;
        logger?.LogInfo($"[War] Graph ready: {model.Zones.Count} zones, {model.Links.Count} links, {model.FrontLines.Count} front(s), {model.Regiments.Count} regiment(s).");
    }

    private void StepServer(float now, float dt)
    {
        int baseRevision = model.Revision;
        sideHqCache.Clear();
        model.SetGameTime(CurrentMissionTime());

        if (!hasCommittedSweep)
            StepUnitSweepSlice(int.MaxValue);

        EvaluateZones(dt, applyCaptureHysteresis: true);
        supplyLogistics.Tick(model, sideMap, now);
        IReadOnlyList<WarUnitInput> inputs = steerer != null ? (IReadOnlyList<WarUnitInput>)committedUnitInputs : unitInputs;
        if (steerer == null) unitInputs.Clear();
        generalAi.Tick(model, inputs, dt, applyDomainCombat: false);
        SyncFrontHqUnits();
        ApplyUrbanSiegeEffects();
        TriggerAirAssaultWaves();
        SyncNavalObjectives();
        SyncTrenchVisuals();
        adapters?.NotifyEventTick();
        if (steerer != null) steerer.SyncAssignments(model);

        int structuralHash = ComputeStructuralHash();
        if (structuralHash != lastStructuralHash)
        {
            lastStructuralHash = structuralHash;
            SnapshotBaseline();
            nextHeartbeat = now + SnapshotHeartbeatSeconds;
            if (net != null) net.BroadcastSnapshot();
        }
        else if (model.Revision != baseRevision)
        {
            WarModelDelta delta = BuildZoneDelta(baseRevision, model.Revision, model.GameTime);
            SnapshotBaseline();
            if (net != null) net.BroadcastDelta(delta);
        }
        else if (now >= nextHeartbeat)
        {
            nextHeartbeat = now + SnapshotHeartbeatSeconds;
            if (net != null) net.BroadcastSnapshot();
        }
    }

    private void EvaluateZones(float dt, bool applyCaptureHysteresis)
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
            List<Unit> all = UnitRegistry.allUnits;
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
                float ownerNorm = z.Owner != 0 ? Math.Clamp(friendlyPower / (friendlyPower + 8f), 0f, 1f) : 0f;
                float contenderNorm = topContenderSide != 0 ? Math.Clamp(topContenderPower / (topContenderPower + 8f), 0f, 1f) : 0f;
                if (model.StepZoneCapture(z.Id, topContenderSide, contenderNorm, ownerNorm, dt))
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

    private void SnapshotBaseline()
    {
        IReadOnlyList<Zone> zones = model.Zones; EnsureZoneBuffers(zones.Count);
        for (int i = 0; i < zones.Count; i++)
        { Zone z = zones[i]; prevOwners[i] = z.Owner; prevStrengths[i] = z.Strength; prevSupplies[i] = z.Supply; prevHolds[i] = z.CaptureHoldSeconds; prevCandidates[i] = z.CandidateOwner; }
        IReadOnlyList<Link> links = model.Links;
        if (prevLinkFlows.Length < links.Count) { prevLinkFlows = new float[links.Count]; prevLinkEntrench = new float[links.Count]; }
        for (int i = 0; i < links.Count; i++) { prevLinkFlows[i] = links[i].SupplyFlow; prevLinkEntrench[i] = links[i].EntrenchProgress; }
        prevSidesHash = ComputeSidesHash(); prevContractsHash = ComputeContractsHash(); prevWorldEventHash = ComputeWorldEventHash();
        prevFlaresHash = ComputeFlaresHash(); prevFrontMetaHash = ComputeFrontMetaHash();
        prevPools.Clear(); foreach (KeyValuePair<byte, Pool> kvp in model.Pools) prevPools[kvp.Key] = (kvp.Value.Balance, kvp.Value.IncomePerMin, kvp.Value.SpentTotal);
        prevRegiments.Clear(); for (int i = 0; i < model.Regiments.Count; i++) prevRegiments[model.Regiments[i].Id] = (model.Regiments[i].Readiness, model.Regiments[i].EtaSeconds);
        prevOffensives.Clear(); for (int i = 0; i < model.Offensives.Count; i++) prevOffensives[model.Offensives[i].Id] = (model.Offensives[i].Phase, model.Offensives[i].Progress, model.Offensives[i].BuildUpRemainingS);
    }

    private WarModelDelta BuildZoneDelta(int baseRevision, int newRevision, float gameTime)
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
                MathF.Abs(l.EntrenchProgress - prevLinkEntrench[i]) > WarRules.StrengthChangeEpsilon)
                linkDeltaScratch.Add(new WarLinkDelta { LinkId = l.Id, SupplyFlow = l.SupplyFlow, EntrenchProgress = l.EntrenchProgress });
        }

        poolScratch.Clear();
        foreach (KeyValuePair<byte, Pool> kvp in model.Pools)
            if (!prevPools.TryGetValue(kvp.Key, out var prev) || MathF.Abs(kvp.Value.Balance - prev.Balance) > 0.05f ||
                MathF.Abs(kvp.Value.IncomePerMin - prev.Income) > 0.05f || MathF.Abs(kvp.Value.SpentTotal - prev.Spent) > 0.05f)
                poolScratch.Add(new WarPoolSnapshot { Side = kvp.Key, Balance = kvp.Value.Balance, IncomePerMin = kvp.Value.IncomePerMin, SpentTotal = kvp.Value.SpentTotal });

        regimentDeltaScratch.Clear();
        IReadOnlyList<Regiment> regs = model.Regiments;
        for (int i = 0; i < regs.Count; i++)
        {
            Regiment r = regs[i];
            if (!prevRegiments.TryGetValue(r.Id, out var prev) || MathF.Abs(r.Readiness - prev.Readiness) > WarRules.StrengthChangeEpsilon || MathF.Abs(r.EtaSeconds - prev.Eta) > 0.5f)
                regimentDeltaScratch.Add(new WarRegimentDelta { RegimentId = r.Id, Readiness = r.Readiness, EtaSeconds = r.EtaSeconds });
        }

        offensiveDeltaScratch.Clear();
        IReadOnlyList<Offensive> offs = model.Offensives;
        for (int i = 0; i < offs.Count; i++)
        {
            Offensive o = offs[i];
            if (!prevOffensives.TryGetValue(o.Id, out var prev) || o.Phase != prev.Phase ||
                MathF.Abs(o.Progress - prev.Progress) > WarRules.StrengthChangeEpsilon || MathF.Abs(o.BuildUpRemainingS - prev.BuildUp) > 0.25f)
                offensiveDeltaScratch.Add(new WarOffensiveDelta { OffensiveId = o.Id, Phase = o.Phase, Progress = o.Progress, BuildUpRemainingS = o.BuildUpRemainingS });
        }

        bool sidesChanged = ComputeSidesHash() != prevSidesHash, contractsChanged = ComputeContractsHash() != prevContractsHash,
            worldChanged = ComputeWorldEventHash() != prevWorldEventHash, flaresChanged = ComputeFlaresHash() != prevFlaresHash;
        return new WarModelDelta
        {
            BaseRevision = baseRevision, NewRevision = newRevision, GameTime = gameTime,
            ZoneDeltas = zoneDeltas.Count > 0 ? zoneDeltas.ToArray() : Array.Empty<WarZoneDelta>(),
            LinkDeltas = linkDeltaScratch.Count > 0 ? linkDeltaScratch.ToArray() : Array.Empty<WarLinkDelta>(),
            Pools = poolScratch.Count > 0 ? poolScratch.ToArray() : Array.Empty<WarPoolSnapshot>(),
            RegimentDeltas = regimentDeltaScratch.Count > 0 ? regimentDeltaScratch.ToArray() : Array.Empty<WarRegimentDelta>(),
            OffensiveDeltas = offensiveDeltaScratch.Count > 0 ? offensiveDeltaScratch.ToArray() : Array.Empty<WarOffensiveDelta>(),
            FrontsChanged = ownerChanged || frontMetaChanged, Fronts = fronts,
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
                int id = (int?)item["id"] ?? 0;
                if (!model.TryGetZone(id, out Zone z)) continue;
                byte owner = (byte)((int?)item["owner"] ?? z.Owner);
                if (z.Kind != WarZoneKind.Airbase && owner != z.Owner) model.SetZoneOwner(z.Id, owner);
                model.UpdateZoneMetrics(z.Id, (float?)item["strength"] ?? z.Strength, (float?)item["supply"] ?? z.Supply);
            }
        if (obj["sides"] is JArray savedSides)
            for (int i = 0; i < savedSides.Count; i++)
            {
                if (!(savedSides[i] is JObject s)) continue;
                byte side = (byte)((int?)s["side"] ?? 0);
                if (side == 0) continue;
                float morale = (float?)s["morale"] ?? 50f;
                int doc = (int?)s["doctrine"] ?? 0;
                model.SetMorale(side, morale);
                WarTheaterRules.SyncMoraleEffect(model, side, morale);
                if (doc > 0 && doc <= (int)WarDoctrine.ShadowWar) WarTheaterRules.SetDoctrine(model, side, (WarDoctrine)doc);
            }
        if (obj["links"] is JArray savedLinks)
            for (int i = 0; i < savedLinks.Count; i++)
                if (savedLinks[i] is JObject l) model.UpdateLinkEntrench((int?)l["id"] ?? 0, (float?)l["entrench"] ?? 0f);
    }

    internal bool TryGetActiveOffensiveTarget(FactionHQ hq, out float x, out float z)
    {
        x = z = 0f;
        if (!model.HasGraph || hq == null) return false;
        byte side = sideMap.SideOf(hq);
        if (side == 0) return false;

        IReadOnlyList<Offensive> offs = model.Offensives;
        for (int i = 0; i < offs.Count; i++)
        {
            Offensive off = offs[i];
            if (off.Side != side || off.PathZoneIds.Length == 0) continue;
            if (off.Phase != WarOffensivePhase.BuildUp && off.Phase != WarOffensivePhase.Attack) continue;

            int targetId = off.PathZoneIds[0];
            for (int p = 0; p < off.PathZoneIds.Length; p++)
            {
                if (model.TryGetZone(off.PathZoneIds[p], out Zone pz) && pz.Owner != side)
                {
                    targetId = pz.Id;
                    break;
                }
            }
            if (model.TryGetZone(targetId, out Zone tz))
            {
                x = tz.X;
                z = tz.Z;
                return true;
            }
        }
        return false;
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
        if (side == 0) return false;

        IReadOnlyList<Offensive> offs = model.Offensives;
        for (int i = 0; i < offs.Count; i++)
        {
            Offensive off = offs[i];
            if (off.Side != side || off.PathZoneIds.Length == 0) continue;
            if (model.TryGetZone(off.PathZoneIds[0], out Zone z) && !string.IsNullOrEmpty(z.Name))
            {
                objectiveLabel = z.Name;
                return true;
            }
        }
        return false;
    }

    internal Unit TryGetFrontHqUnit(int frontId) =>
        frontHqUnits.TryGetValue(frontId, out Building b) && b != null && !b.disabled ? b : null;

    internal void OnUnitKilled(Unit victim)
    {
        if (!model.HasGraph || !GameAccess.IsServer() || victim == null) return;
        int vid = victim.GetInstanceID();
        byte killerSide = ResolveKillerSide(victim, out FactionHQ killerHq, out Player killerPlayer);
        if (frontHqUnitToFront.TryGetValue(vid, out int hqFrontId))
        {
            frontHqUnitToFront.Remove(vid); frontHqUnits.Remove(hqFrontId);
            WarTheaterRules.FreezeFrontHq(model, hqFrontId, killerSide); SyncSideMoraleEffects();
            if (HudBus.Bound) HudBus.Notice("theater", HudTone.Warning, "Front HQ destroyed — plan frozen 120s!", null);
        }
        byte victimSide = victim.NetworkHQ != null ? sideMap.SideOf(victim.NetworkHQ) : (byte)0;
        if (victimSide != 0)
        {
            var win = !sideLossWindows.TryGetValue(victimSide, out var w0) || model.GameTime - w0.WindowStart > 90f ? (1, model.GameTime) : (w0.Count + 1, w0.WindowStart);
            if (win.Item1 >= 8) { sideLossWindows[victimSide] = (0, model.GameTime); WarTheaterRules.OpenMilestoneCard(model, victimSide, WarCabinetCardKind.HeavyCasualties); }
            else sideLossWindows[victimSide] = win;
        }
        if (killerSide == 0 || !TryFindVictimZone(victim, out Zone z) || z.Owner == killerSide) return;

        bool inOffensive = false;
        for (int i = 0; i < model.Offensives.Count; i++)
        {
            Offensive o = model.Offensives[i];
            if (o.Side == killerSide && (o.Phase == WarOffensivePhase.BuildUp || o.Phase == WarOffensivePhase.Attack) && Array.IndexOf(o.PathZoneIds, z.Id) >= 0)
            { inOffensive = true; break; }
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
            if (HudBus.Bound) HudBus.Notice("theater", HudTone.Ready, $"{z.Name} weakened — Front advancing!", null);
        }
        for (int i = 0; i < model.Contracts.Count; i++)
        {
            WarContract c = model.Contracts[i];
            if (c.Side != killerSide || c.Status == WarContractStatus.Completed) continue;
            bool match = (c.Kind == WarContractKind.StrikeHq && hqFrontId > 0 && c.TargetFrontId == hqFrontId) ||
                         (c.Kind == WarContractKind.Sead && c.TargetZoneId == z.Id) ||
                         ((c.Kind == WarContractKind.HuntOps || c.Kind == WarContractKind.InterceptAsatSof) && c.TargetZoneId == z.Id && (victim is Building || victim is Aircraft));
            if (!match) continue;
            c.Progress = Zone.Clamp01(c.Progress + (c.Kind == WarContractKind.StrikeHq || victim is Building ? 1f : 0.35f));
            if (c.Progress >= 0.99f)
            {
                c.Status = WarContractStatus.Completed; c.Progress = 1f; c.ExpiresAt = model.GameTime + 15f;
                WarTheaterRules.AdjustMorale(model, killerSide, 4f); SyncSideMoraleEffects();
                if (killerHq != null && c.Money > 0) TreasuryCredit.Add(killerHq, c.Money);
                if (killerPlayer != null && c.Xp > 0) killerPlayer.AddAllocation(c.Xp);
                if (HudBus.Bound) HudBus.Notice("operations", HudTone.Ready, $"Contract complete: {c.Title}", null);
            }
            model.MarkDirty();
        }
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
        if (z.Kind == WarZoneKind.Airbase)
        {
            if (prevOwner != 0 && prevOwner != newOwner) WarTheaterRules.OpenMilestoneCard(model, prevOwner, WarCabinetCardKind.BaseLost, z.Name);
            if (newOwner != 0 && newOwner != prevOwner) WarTheaterRules.OpenMilestoneCard(model, newOwner, WarCabinetCardKind.OffensiveWon, z.Name);
        }
    }

    private void SyncSideMoraleEffects()
    {
        foreach (KeyValuePair<byte, Pool> kv in model.Pools) WarTheaterRules.SyncMoraleEffect(model, kv.Key, model.GetMorale(kv.Key));
    }

    private void SyncFrontHqUnits()
    {
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (spawner == null || !spawner.IsServer) return;
        for (int i = 0; i < model.Fronts.Count; i++)
        {
            Front f = model.Fronts[i];
            if (!f.HqAlive || f.HqZoneId == 0)
            {
                if (frontHqUnits.TryGetValue(f.Id, out Building oldB)) { if (oldB != null) frontHqUnitToFront.Remove(oldB.GetInstanceID()); frontHqUnits.Remove(f.Id); }
                continue;
            }
            if (frontHqUnits.TryGetValue(f.Id, out Building existing))
            {
                if (existing != null && !existing.disabled) { frontHqUnitToFront[existing.GetInstanceID()] = f.Id; continue; }
                if (existing != null) frontHqUnitToFront.Remove(existing.GetInstanceID());
                frontHqUnits.Remove(f.Id); WarTheaterRules.FreezeFrontHq(model, f.Id); SyncSideMoraleEffects();
                continue;
            }
            FactionHQ hq = FindHqForSide(f.Side);
            BuildingDefinition def = FindHqBuildingDef();
            if (hq == null || def == null || !model.TryGetZone(f.HqZoneId, out Zone hz)) continue;
            zoneAirbases.TryGetValue(hz.Id, out Airbase ab);
            float angle = (f.Id * 1.618f) * Mathf.PI;
            Vector3 dir = new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle)), anchor = new GlobalPosition(hz.X, 0f, hz.Z).ToLocalPosition();
            Quaternion rot = Quaternion.LookRotation(dir);
            if (!GroundPlacement.TryPlace(def, anchor + dir * (120f + (f.Id % 4) * 35f), rot, out Vector3 placed)) continue;
            Building b = spawner.SpawnBuilding(def.unitPrefab, placed.ToGlobalPosition(), rot, hq, ab, $"BoscaliSummer:FrontHQ:{f.Id}", false, null);
            if (b != null) { frontHqUnits[f.Id] = b; frontHqUnitToFront[b.GetInstanceID()] = f.Id; }
        }
    }

    private BuildingDefinition FindHqBuildingDef()
    {
        if (hqDefSearched) return hqBuildingDef;
        hqDefSearched = true;
        Encyclopedia enc = Encyclopedia.i;
        if (enc == null || enc.buildings == null) return null;
        BuildingType[] pref = { BuildingType.FAC, BuildingType.DEP, BuildingType.AMMO, BuildingType.HGR, BuildingType.CIV };
        int count = Math.Min(256, enc.buildings.Count);
        for (int p = 0; p < pref.Length && hqBuildingDef == null; p++)
            for (int i = 0; i < count; i++)
            {
                BuildingDefinition c = enc.buildings[i];
                if (c != null && c.buildingType == pref[p] && GroundPlacement.Usable(c) && c.unitPrefab.GetComponent<Building>() != null &&
                    (hqBuildingDef == null || c.value < hqBuildingDef.value))
                    hqBuildingDef = c;
            }
        return hqBuildingDef;
    }

    private void ApplyUrbanSiegeEffects()
    {
        if (!ZoneGarrisonManager.SiegeActive || ZoneGarrisonManager.Instance == null) return;
        for (int i = 0; i < model.Zones.Count; i++)
        {
            Zone z = model.Zones[i];
            if ((z.Kind != WarZoneKind.Town && z.Kind != WarZoneKind.Airbase) || !zoneAirbases.TryGetValue(z.Id, out Airbase ab) || ab == null) continue;
            string src = "urban:zone:" + z.Id;
            int tier = ZoneGarrisonManager.TierFor(ab);
            if (tier <= 0) { model.RemoveEffectsBySource(src); continue; }
            float factor = 1f + Math.Clamp(0.08f * tier * (ZoneGarrisonManager.IntactNestsFor(ab) / (float)Math.Max(1, ZoneGarrisonManager.InitialNestsFor(ab))) * ZoneGarrisonManager.SiegeScale, 0f, 0.50f);
            if (MathF.Abs(model.EvaluateStat(WarEffectTargetKind.Zone, z.Id, "defense", 1f, out _) - factor) > 0.02f)
            {
                model.RemoveEffectsBySource(src);
                model.AddOrUpdateEffect(new Effect(model.AllocateEffectId(), src, WarEffectTargetKind.Zone, z.Id, "defense", WarEffectOp.Multiply, factor, float.PositiveInfinity, $"Urban Garrison T{tier}"));
            }
        }
    }

    private void TriggerAirAssaultWaves()
    {
        if (ZoneGarrisonManager.Instance == null) return;
        for (int i = 0; i < model.Offensives.Count; i++)
        {
            Offensive off = model.Offensives[i];
            if (!off.IsAirAssault || off.Phase != WarOffensivePhase.Attack || off.PathZoneIds.Length == 0 || !launchedAirAssaultIds.Add(off.Id)) continue;
            if (!model.TryGetZone(off.PathZoneIds[0], out Zone tz)) continue;
            FactionHQ hq = FindHqForSide(off.Side);
            if (hq == null) continue;
            zoneAirbases.TryGetValue(tz.Id, out Airbase ab);
            ZoneGarrisonManager.Instance.TryDeployEncampment(new GlobalPosition(tz.X, 0f, tz.Z).ToLocalPosition(), hq, ab, 6, 0);
            model.EmitBattleFlare(tz.X, tz.Z, tz.Id, off.Side, 25f);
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
            string key = GetSeaObjectiveKey(l.Id);
            if (hqA != null) NavalFrontService.Active.SetObjective(hqA, key, mid, NavalRole.Patrol);
            if (hqB != null) NavalFrontService.Active.SetObjective(hqB, key, mid, NavalRole.Screen);
        }
    }

    private void SyncTrenchVisuals()
    {
        if (trenchVisuals == null) return;
        for (int i = 0; i < model.Links.Count; i++)
        {
            Link l = model.Links[i];
            if (l.IsSeaOrAirFallback) continue;
            if (l.EntrenchProgress >= WarTheaterRules.TrenchThreshold)
            {
                if (!activeTrenchLinkIds.Add(l.Id) || !model.TryGetZone(l.ZoneA, out Zone za) || !model.TryGetZone(l.ZoneB, out Zone zb)) continue;
                float mx = (za.X + zb.X) * 0.5f, mz = (za.Z + zb.Z) * 0.5f;
                Vector3 fwd = new Vector3(zb.X - za.X, 0f, zb.Z - za.Z);
                fwd = fwd.sqrMagnitude < 1f ? Vector3.forward : fwd.normalized;
                Vector3 side = new Vector3(-fwd.z, 0f, fwd.x);
                var curve = new Vector3[5]; var threat = new Vector3[5];
                for (int k = 0; k < 5; k++) { float off = (k - 2) * 35f; curve[k] = new Vector3(mx + side.x * off, 0f, mz + side.z * off); threat[k] = fwd; }
                TrenchLine tl = TrenchLine.FromNetwork(l.Id, za.Owner, l.EntrenchProgress >= 0.80f ? TrenchStage.Support : TrenchStage.FireTrench, curve, threat, null, null, null, null);
                trenchVisuals.SetLine(tl, new Color(0.55f, 0.45f, 0.32f, 1f));
            }
            else if (activeTrenchLinkIds.Remove(l.Id)) trenchVisuals.RemoveLine(l.Id);
        }
    }

    private string GetSeaObjectiveKey(int linkId)
    {
        if (!seaObjectiveKeys.TryGetValue(linkId, out string key))
        {
            key = "sea:" + linkId;
            seaObjectiveKeys[linkId] = key;
        }
        return key;
    }

    private FactionHQ FindHqForSide(byte side)
    {
        if (side == 0) return null;
        if (sideHqCache.TryGetValue(side, out FactionHQ cached) && cached != null)
            return cached;
        var hqs = FactionRegistry.GetAllHQs();
        if (hqs != null)
        {
            foreach (FactionHQ hq in hqs)
            {
                if (hq != null && sideMap.SideOf(hq) == side)
                {
                    sideHqCache[side] = hq;
                    return hq;
                }
            }
        }
        return null;
    }

    private WarBattleFlare[] CopyActiveFlares()
    {
        IReadOnlyList<WarBattleFlare> f = model.Flares;
        if (f.Count == 0) return Array.Empty<WarBattleFlare>();
        var copy = new WarBattleFlare[f.Count];
        for (int i = 0; i < f.Count; i++) copy[i] = f[i];
        return copy;
    }

    private int ComputeFrontMetaHash() { unchecked { int h = 17; for (int i = 0; i < model.Fronts.Count; i++) { Front f = model.Fronts[i]; h = h * 31 + f.Id + (int)f.Posture * 7 + (int)f.Aggressiveness * 13 + (f.HqAlive ? 1 : 0) + f.CommanderId + (int)f.CommanderTrait * 17 + (int)MathF.Round(f.FrozenUntilGameTime) + (f.PlanSentence != null ? StringComparer.Ordinal.GetHashCode(f.PlanSentence) : 0); } return h; } }
    private int ComputeSidesHash()
    {
        unchecked
        {
            IReadOnlyDictionary<byte, WarSideState> sides = model.SideStates;
            int h = 17 + sides.Count;
            foreach (KeyValuePair<byte, WarSideState> kv in sides)
            {
                WarSideState st = kv.Value;
                int serial = st.ActiveCard != null ? st.ActiveCard.Serial : 0;
                int chosen = st.ActiveCard != null ? st.ActiveCard.ChosenIndex : 0;
                h = h * 31 + st.Side + (int)MathF.Round(st.Morale * 10f) + (int)st.Doctrine * 7 + serial * 13 + chosen;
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
            int h = 17;
            for (int i = 0; i < model.Zones.Count; i++) h = h * 31 + model.Zones[i].Owner;
            h = h * 31 + ComputeFrontMetaHash() + ComputeSidesHash() + ComputeContractsHash() + ComputeWorldEventHash();
            for (byte s = 1; s <= 4; s++) { GeneralSeatState seat = commands.GetOrCreateSeat(s); h = h * 31 + (seat.HasPlayerSeat ? 1 : 0) + seat.HolderPlayerId.GetHashCode(); }
            for (int i = 0; i < model.Regiments.Count; i++) { Regiment r = model.Regiments[i]; h = h * 31 + r.Id + r.FrontId * 7 + (int)r.Role * 13 + r.ZoneId + r.UnitIds.Length; }
            for (int i = 0; i < model.Offensives.Count; i++) { Offensive o = model.Offensives[i]; h = h * 31 + o.Id + o.FrontId * 7 + o.PathZoneIds.Length + (o.IsAirAssault ? 1 : 0); }
            for (int i = 0; i < model.Effects.Count; i++) { Effect e = model.Effects[i]; h = h * 31 + e.Id + e.TargetId * 7 + (int)e.Op * 13 + (int)MathF.Round(e.Factor * 100f); }
            return h;
        }
    }

    private void BindWarState()
    {
        WarState.Bind(
            IsAvailable,
            () => model.Revision,
            () => model.GameTime,
            () => model.ToSnapshotView(),
            model.TryGetZoneView,
            model.TryGetPoolView,
            ResetForScene);
        WarState.BindSeatAndOrders(
            GetLocalSide,
            GetSeatView,
            TakeSeatLocal,
            ReleaseSeatLocal,
            AppointSeatLocal,
            PreviewOrderLocal,
            SubmitOrderLocal);
        WarState.BindWarOpsHost(
            TrySpendPoolHost,
            AddOrUpdateEffectHost,
            RemoveEffectsBySourceHost,
            EmitOpsContractHost);
        WarState.BindUnifiedLayers(
            side => model.GetMorale(side),
            side => model.GetDoctrine(side),
            SetDoctrineLocal,
            side => WarTheaterRules.GetOpsCostFactor(model, side),
            side => model.GetCabinetCardView(side),
            PickCabinetChoiceLocal,
            AcceptContractLocal,
            CancelContractLocal);
    }

    private bool TrySpendPoolHost(byte side, float cost)
    {
        if (!GameAccess.IsServer() || !model.HasGraph || !WarSupplyLogic.TrySpendOpsPool(model, side, cost)) return false;
        MarkAndBroadcastOpsChange();
        return true;
    }

    private void AddOrUpdateEffectHost(WarEffectSpec spec)
    {
        if (!GameAccess.IsServer() || !model.HasGraph) return;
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

    private void EmitOpsContractHost(byte side, int zoneId, string sourceLabel)
    {
        if (!GameAccess.IsServer() || !model.HasGraph) return;
        WarTheaterRules.EmitOpsContract(model, side, zoneId, sourceLabel);
        string label = string.IsNullOrWhiteSpace(sourceLabel) ? "EW truck" : sourceLabel;
        string zoneName = model.TryGetZone(zoneId, out Zone z) && !string.IsNullOrEmpty(z.Name) ? z.Name : "Zone " + zoneId;
        string notice = "Enemy " + label + " active near " + zoneName;
        WarState.RecordCausalFeedback(notice, model.GameTime);
        if (!Application.isBatchMode && HudBus.Bound) HudBus.Notice("theater", HudTone.Caution, notice, null);
        MarkAndBroadcastOpsChange();
    }

    private void MarkAndBroadcastOpsChange()
    {
        model.MarkDirty(); lastStructuralHash = ComputeStructuralHash(); SnapshotBaseline();
        nextHeartbeat = Time.unscaledTime + SnapshotHeartbeatSeconds;
        if (net != null) net.BroadcastSnapshot();
    }

    private byte GetLocalSide() => GameAccess.TryGetLocalFaction(out FactionHQ hq) ? sideMap.SideOf(hq) : (byte)0;

    private WarSeatView GetSeatView(byte side)
    {
        if (side == 0) return new WarSeatView(0, false, string.Empty, 0UL, false, false);
        ulong localId = LocalPlayerId();
        if (GameAccess.IsServer()) return commands.GetSeatView(side, localId, GameManager.gameState == GameState.Multiplayer);
        if (remoteSeats.TryGetValue(side, out WarSeatSnapshot rs))
            return new WarSeatView(side, rs.HasPlayerSeat, rs.HolderName, rs.HolderPlayerId, !rs.HasPlayerSeat || rs.HolderPlayerId == localId, false);
        return new WarSeatView(side, false, string.Empty, 0UL, true, false);
    }

    private WarOrderResult TakeSeatLocal()
    {
        byte side = GetLocalSide();
        if (side == 0) return new WarOrderResult(false, "Join a faction to claim command seat");
        if (!GameAccess.IsServer()) return SendRemoteOrder(new WarOrderMessage { Action = (byte)WarOrderAction.TakeSeat, Side = side }, "Command seat requested");
        (ulong id, string name) = LocalIdentity();
        WarOrderResult r = commands.TakeSeat(side, id, name, generalAi); FinishLocalAction(r); return r;
    }

    private WarOrderResult ReleaseSeatLocal()
    {
        byte side = GetLocalSide();
        if (side == 0) return new WarOrderResult(false, "No faction selected");
        if (!GameAccess.IsServer()) return SendRemoteOrder(new WarOrderMessage { Action = (byte)WarOrderAction.ReleaseSeat, Side = side }, "Seat release requested");
        (ulong id, _) = LocalIdentity();
        WarOrderResult r = commands.ReleaseSeat(side, id, isHost: true, generalAi); FinishLocalAction(r); return r;
    }

    private WarOrderResult AppointSeatLocal(ulong targetPlayerId)
    {
        byte side = GetLocalSide();
        if (side == 0) return new WarOrderResult(false, "No faction selected");
        if (!GameAccess.IsServer()) return new WarOrderResult(false, "Only host can appoint command seat");
        WarOrderResult r = commands.AppointSeat(side, targetPlayerId, ResolvePlayerName(targetPlayerId), isHost: true, generalAi);
        FinishLocalAction(r); return r;
    }

    private WarOrderPreview PreviewOrderLocal(WarOrder order) => WarOrders.PreviewOrder(model, generalAi, order);

    private WarOrderResult SubmitOrderLocal(WarOrder order)
    {
        if (order.Side == 0) order.Side = GetLocalSide();
        if (!GameAccess.IsServer())
        {
            WarOrderPreview preview = WarOrders.PreviewOrder(model, null, order);
            if (!preview.Valid) return new WarOrderResult(false, preview.SummaryLine);
            return SendRemoteOrder(new WarOrderMessage
            {
                Action = (byte)WarOrderAction.ExecuteOrder, Side = order.Side, Verb = (byte)order.Verb, FrontId = order.FrontId,
                ZoneId = order.ZoneId, RegimentId = order.RegimentId, TargetFrontId = order.TargetFrontId,
                Posture = (byte)order.Posture, Aggressiveness = (byte)order.Aggressiveness, IsAirAssault = order.IsAirAssault,
            }, "Order sent — awaiting command");
        }
        (ulong id, _) = LocalIdentity();
        WarOrderResult r = commands.ExecuteOrder(model, generalAi, id, GameManager.gameState == GameState.SinglePlayer, order);
        FinishLocalAction(r); return r;
    }

    private WarOrderResult SetDoctrineLocal(byte side, WarDoctrine doctrine)
    {
        if (side == 0) side = GetLocalSide();
        if (side == 0) return new WarOrderResult(false, "Join a faction to set doctrine");
        if (!GameAccess.IsServer()) return SendRemoteOrder(new WarOrderMessage { Action = (byte)WarOrderAction.SetDoctrine, Side = side, Doctrine = (byte)doctrine }, "Doctrine order sent");
        WarOrderResult res = WarTheaterRules.SetDoctrine(model, side, doctrine); FinishLocalAction(res); return res;
    }

    private WarOrderResult PickCabinetChoiceLocal(byte side, int cardSerial, int choiceIndex)
    {
        if (side == 0) side = GetLocalSide();
        if (side == 0) return new WarOrderResult(false, "Join a faction first");
        if (!GameAccess.IsServer()) return SendRemoteOrder(new WarOrderMessage { Action = (byte)WarOrderAction.PickCabinetChoice, Side = side, CardSerial = cardSerial, ChoiceIndex = choiceIndex }, "Cabinet choice sent");
        (_, string name) = LocalIdentity();
        WarOrderResult res = WarTheaterRules.PickCabinetChoice(model, side, cardSerial, choiceIndex, name); FinishLocalAction(res); return res;
    }

    private WarOrderResult AcceptContractLocal(int contractId)
    {
        byte side = GetLocalSide();
        if (side == 0) return new WarOrderResult(false, "Join a faction first");
        if (!GameAccess.IsServer()) return SendRemoteOrder(new WarOrderMessage { Action = (byte)WarOrderAction.AcceptContract, Side = side, ContractId = contractId }, "Contract accept sent");
        (ulong id, string name) = LocalIdentity();
        WarOrderResult res = commands.AcceptContract(model, side, contractId, id, name); FinishLocalAction(res); return res;
    }

    private WarOrderResult CancelContractLocal(int contractId)
    {
        byte side = GetLocalSide();
        if (side == 0) return new WarOrderResult(false, "Join a faction first");
        if (!GameAccess.IsServer()) return SendRemoteOrder(new WarOrderMessage { Action = (byte)WarOrderAction.CancelContract, Side = side, ContractId = contractId }, "Contract cancel sent");
        (ulong id, _) = LocalIdentity();
        WarOrderResult res = commands.CancelContract(model, side, contractId, id, isHost: true); FinishLocalAction(res); return res;
    }

    private WarOrderResult SendRemoteOrder(WarOrderMessage msg, string pendingText)
    {
        bool sent = net != null && net.SendOrderToServer(msg);
        return new WarOrderResult(sent, sent ? pendingText : "Not connected to host");
    }

    private void FinishLocalAction(WarOrderResult result)
    {
        if (!string.IsNullOrEmpty(result.CausalSentence)) WarState.RecordCausalFeedback(result.CausalSentence, model.GameTime);
        if (result.Accepted)
        {
            PlayDuringFeedback();
            if (steerer != null) steerer.SyncAssignments(model);
            lastStructuralHash = ComputeStructuralHash(); SnapshotBaseline();
            if (net != null) net.BroadcastSnapshot();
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

    private static string ResolvePlayerName(ulong playerId)
    {
        if (playerId == 0UL) return string.Empty;
        NetworkManagerNuclearOption netMgr = GameAccess.NetworkManagerOrNull;
        NetworkServer server = netMgr != null ? netMgr.Server : null;
        if (server != null && server.Active)
        {
            IReadOnlyList<INetworkPlayer> players = server.AuthenticatedPlayers;
            for (int i = 0; i < players.Count; i++)
                if (players[i] != null && players[i].TryGetPlayer<Player>(out Player p) && p != null && PlayerIdentity.Of(p) == playerId)
                {
                    string name = p.GetDisplayName(PlayerNameContext.Other);
                    return string.IsNullOrWhiteSpace(name) ? "Commander" : name;
                }
        }
        return "Player " + playerId;
    }

    private bool IsAvailable() => MissionManager.IsRunning && model.HasGraph && (GameAccess.IsServer() || remoteSynced);
    private static float CurrentMissionTime() { MissionManager mm = NetworkSceneSingleton<MissionManager>.i; return mm != null ? mm.MissionTime : Time.timeSinceLevelLoad; }
}
