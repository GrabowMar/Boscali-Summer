using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.State;

internal static partial class WarState
{
    public delegate bool TryGetZoneHandler(int zoneId, out WarZoneView zone);
    public delegate bool TryGetPoolHandler(byte side, out WarPoolView pool);

    internal static readonly StateSlot<IWarCommandPort> CommandSlot = new StateSlot<IWarCommandPort>(
        "WarState.Command",
        onBound: p => { if (!ReferenceEquals(p, legacyCommand)) legacyCommand = null; });
    internal static readonly StateSlot<IWarOpsPort> OpsSlot = new StateSlot<IWarOpsPort>(
        "WarState.Ops",
        onBound: p => { if (!ReferenceEquals(p, legacyOps)) legacyOps = null; });
    internal static readonly StateSlot<IWarOpsHostPort> OpsHostSlot = new StateSlot<IWarOpsHostPort>(
        "WarState.OpsHost",
        onBound: p => { if (!ReferenceEquals(p, legacyOpsHost)) legacyOpsHost = null; });

    private static LegacyCommandOverlay legacyCommand;

    private static WarOrderPreview activePreview;
    private static int previewRevision;
    private static string lastCausalSentence = string.Empty;
    private static float lastCausalTime = -1f;

    public static bool Available { get { IWarCommandPort cmd = CommandSlot.Current; return cmd != null && cmd.Available; } }
    public static int Revision { get { IWarCommandPort cmd = CommandSlot.Current; return cmd != null ? cmd.Revision : 0; } }
    public static int TopologyRevision { get { IWarCommandPort cmd = CommandSlot.Current; return cmd != null ? cmd.TopologyRevision : Revision; } }
    public static int CountersRevision { get { IWarCommandPort cmd = CommandSlot.Current; return cmd != null ? cmd.CountersRevision : Revision; } }
    public static float GameTime { get { IWarCommandPort cmd = CommandSlot.Current; return cmd != null ? cmd.GameTime : 0f; } }
    public static WarSnapshotView Snapshot { get { IWarCommandPort cmd = CommandSlot.Current; return cmd != null ? cmd.Snapshot : WarSnapshotView.Empty; } }
    public static WarSnapshotView ViewerSnapshot { get { IWarCommandPort cmd = CommandSlot.Current; return cmd != null ? cmd.ViewerSnapshot : Snapshot; } }
    public static bool IsClusteredGroundUnit(uint persistentId)
    {
        if (persistentId == 0u) return false;
        IWarCommandPort cmd = CommandSlot.Current;
        return cmd != null && cmd.IsClusteredGroundUnit(persistentId);
    }

    public static WarOrderPreview ActivePreview => activePreview;
    public static int PreviewRevision => previewRevision;
    public static string LastCausalSentence => lastCausalSentence;

    public static WarWorldEventView ActiveWorldEvent => Snapshot.ActiveWorldEvent;
    public static IReadOnlyList<WarContractView> Contracts => Snapshot.Contracts;
    public static IReadOnlyList<WarBattleFlareView> BattleFlares => Snapshot.BattleFlares;

    public static bool TryGetLatestFlare(out WarBattleFlareView flare)
    {
        IReadOnlyList<WarBattleFlareView> list = BattleFlares;
        if (list != null && list.Count > 0)
        {
            flare = list[list.Count - 1];
            return true;
        }
        flare = default;
        return false;
    }

    public static bool TryGetZone(int zoneId, out WarZoneView zone)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        if (cmd != null) return cmd.TryGetZone(zoneId, out zone);
        zone = default;
        return false;
    }

    public static bool TryGetPool(byte side, out WarPoolView pool)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        if (cmd != null) return cmd.TryGetPool(side, out pool);
        pool = default;
        return false;
    }

    public static void SetActivePreview(WarOrderPreview preview)
    {
        activePreview = preview;
        previewRevision++;
    }

    public static void ClearActivePreview()
    {
        if (!activePreview.Valid && string.IsNullOrEmpty(activePreview.SummaryLine)) return;
        activePreview = default;
        previewRevision++;
    }

    public static void RecordCausalFeedback(string sentence, float atGameTime)
    {
        if (string.IsNullOrEmpty(sentence)) return;
        lastCausalSentence = sentence;
        lastCausalTime = atGameTime;
    }

    public static void BindCommand(IWarCommandPort port)
    {
        legacyCommand = null;
        CommandSlot.Bind(port);
    }

    // Transitional shims backed by LegacyCommandOverlay so partial test bindings keep compiling.
    public static void Bind(
        Func<bool> onAvailable,
        Func<int> onRevision,
        Func<float> onGameTime,
        Func<WarSnapshotView> onSnapshot,
        TryGetZoneHandler onTryGetZone,
        TryGetPoolHandler onTryGetPool,
        Action onResetScene = null)
    {
        LegacyCommandOverlay o = EnsureLegacyCommand();
        o.available = onAvailable;
        o.revision = onRevision;
        o.gameTime = onGameTime;
        o.snapshot = onSnapshot;
        o.tryGetZone = onTryGetZone;
        o.tryGetPool = onTryGetPool;
        o.resetScene = onResetScene;
    }

    public static void BindRevisions(Func<int> onTopologyRevision, Func<int> onCountersRevision)
    {
        LegacyCommandOverlay o = EnsureLegacyCommand();
        o.topologyRevision = onTopologyRevision;
        o.countersRevision = onCountersRevision;
    }

    public static void BindViewerSnapshot(Func<WarSnapshotView> onViewerSnapshot) =>
        EnsureLegacyCommand().viewerSnapshot = onViewerSnapshot;

    public static void BindClustering(Func<uint, bool> onIsClusteredGroundUnit) =>
        EnsureLegacyCommand().isClusteredGroundUnit = onIsClusteredGroundUnit;

    private static LegacyCommandOverlay EnsureLegacyCommand()
    {
        if (legacyCommand == null)
            legacyCommand = new LegacyCommandOverlay();
        if (!ReferenceEquals(CommandSlot.Current, legacyCommand))
            CommandSlot.Bind(legacyCommand, nameof(LegacyCommandOverlay));
        return legacyCommand;
    }

    private static void ResetPreviewAndCausal()
    {
        activePreview = default;
        previewRevision++;
        lastCausalSentence = string.Empty;
        lastCausalTime = -1f;
    }

    // Theater teardown: clears command and ops-host ports while preserving independently owned OpsSlot.
    public static void Unbind()
    {
        legacyCommand = null;
        CommandSlot.Unbind();
        ResetPreviewAndCausal();
        UnbindWarOpsHost();
    }

    public static void ResetForScene()
    {
        ResetPreviewAndCausal();
        IWarCommandPort cmd = CommandSlot.Current;
        if (cmd != null) cmd.ResetScene();
    }

    public static void ClearBindings()
    {
        Unbind();
        // Support owns its bindings independently of the Theater module.
        UnbindOps();
    }

    private sealed class LegacyCommandOverlay : IWarCommandPort
    {
        public Func<bool> available;
        public Func<int> revision;
        public Func<int> topologyRevision;
        public Func<int> countersRevision;
        public Func<float> gameTime;
        public Func<WarSnapshotView> snapshot;
        public Func<WarSnapshotView> viewerSnapshot;
        public TryGetZoneHandler tryGetZone;
        public TryGetPoolHandler tryGetPool;
        public Action resetScene;
        public Func<uint, bool> isClusteredGroundUnit;

        public Func<byte> localSide;
        public Func<byte, WarSeatView> getSeat;
        public Func<WarOrderResult> takeSeat;
        public Func<WarOrderResult> releaseSeat;
        public Func<ulong, WarOrderResult> appointSeat;
        public Func<bool, WarOrderResult> setSeatLocked;
        public Func<WarOrder, WarOrderPreview> previewOrder;
        public Func<WarOrder, WarOrderResult> submitOrder;

        public Func<byte, WarStockpileUnitView[]> readStockpile;
        public Func<byte, WarBrigadeTemplateStatusView[]> readBrigadeTemplates;
        public Func<byte, WarGeneralView[]> readGenerals;
        public Func<byte, WarIntelFowView> readIntelFow;
        public DeployBrigadeHandler deployBrigade;
        public CommandBrigadeHandler commandBrigade;
        public Func<int, WarOrderResult> rejoinFront;
        public DrawFrontLineHandler drawFrontLine;
        public Func<int, WarOrderResult> deleteFrontLine;
        public AssignGeneralHandler assignGeneral;
        public Func<int, WarOrderResult> fortifyZone;

        public Func<byte, WarGroupTemplateStatusView[]> readGroupTemplates;
        public DeployGroupHandler deployGroup;
        public CommandGroupsHandler commandGroups;
        public Func<byte, WarAirDoctrineView> readAirDoctrine;
        public LaunchAirPackageHandler launchAirPackage;
        public SetAirDoctrineHandler setAirDoctrine;
        public Func<byte, WarEconomyPreset, WarOrderResult> applyEconomyPreset;

        public Func<byte, WarCategoryProductionView> readCategoryProduction;
        public Func<byte, WarProductionCategory, int, WarOrderResult> adjustCategoryAllocation;
        public Func<byte, WarEconomyTelemetryView> readEconomyTelemetry;
        public Func<byte, WarFocusTreeView> readFocusTree;
        public Func<byte, int, WarOrderResult> startFocus;

        public Func<byte, float> getMorale;
        public Func<byte, WarDoctrine> getDoctrine;
        public Func<byte, WarDoctrine, WarOrderResult> setDoctrine;
        public Func<byte, float> getOpsCostFactor;
        public Func<int, WarOrderResult> acceptContract;
        public Func<int, WarOrderResult> cancelContract;

        public bool Available => available != null && available();
        public int Revision => revision != null ? revision() : 0;
        public int TopologyRevision => topologyRevision != null ? topologyRevision() : Revision;
        public int CountersRevision => countersRevision != null ? countersRevision() : Revision;
        public float GameTime => gameTime != null ? gameTime() : 0f;
        public WarSnapshotView Snapshot => snapshot != null ? snapshot() : WarSnapshotView.Empty;
        public WarSnapshotView ViewerSnapshot => viewerSnapshot != null ? viewerSnapshot() : Snapshot;
        public bool IsClusteredGroundUnit(uint persistentId) => isClusteredGroundUnit != null && isClusteredGroundUnit(persistentId);
        public void ResetScene() => resetScene?.Invoke();

        public bool TryGetZone(int zoneId, out WarZoneView zone)
        {
            if (tryGetZone != null) return tryGetZone(zoneId, out zone);
            zone = default;
            return false;
        }

        public bool TryGetPool(byte side, out WarPoolView pool)
        {
            if (tryGetPool != null) return tryGetPool(side, out pool);
            pool = default;
            return false;
        }

        public byte LocalSide => localSide != null ? localSide() : (byte)0;
        public WarSeatView GetSeat(byte side) => getSeat != null ? getSeat(side) : new WarSeatView(side, false, string.Empty, 0UL, false, false);
        public WarOrderResult TakeSeat() => takeSeat != null ? takeSeat() : new WarOrderResult(false, "War Spine not active");
        public WarOrderResult ReleaseSeat() => releaseSeat != null ? releaseSeat() : new WarOrderResult(false, "War Spine not active");
        public WarOrderResult AppointSeat(ulong playerId) => appointSeat != null ? appointSeat(playerId) : new WarOrderResult(false, "War Spine not active");
        public WarOrderResult SetSeatLocked(bool locked) => setSeatLocked != null ? setSeatLocked(locked) : new WarOrderResult(false, "War Spine not active");
        public WarOrderPreview PreviewOrder(WarOrder order) => previewOrder != null ? previewOrder(order) : default;
        public WarOrderResult SubmitOrder(WarOrder order) => submitOrder != null ? submitOrder(order) : new WarOrderResult(false, "War Spine not active");

        public WarStockpileUnitView[] ReadStockpile(byte side) => readStockpile != null ? (readStockpile(side) ?? Array.Empty<WarStockpileUnitView>()) : Array.Empty<WarStockpileUnitView>();
        public WarBrigadeTemplateStatusView[] ReadBrigadeTemplates(byte side) => readBrigadeTemplates != null ? (readBrigadeTemplates(side) ?? Array.Empty<WarBrigadeTemplateStatusView>()) : Array.Empty<WarBrigadeTemplateStatusView>();
        public WarGeneralView[] ReadGenerals(byte side) => readGenerals != null ? (readGenerals(side) ?? Array.Empty<WarGeneralView>()) : Array.Empty<WarGeneralView>();
        public WarIntelFowView ReadIntelFow(byte side) => readIntelFow != null ? readIntelFow(side) : WarIntelFowView.Empty;
        public WarOrderResult DeployBrigade(WarBrigadeTemplate template, int spawnZoneId, int assignFrontId, bool allowEmergencyBuy) =>
            deployBrigade != null ? deployBrigade(template, spawnZoneId, assignFrontId, allowEmergencyBuy) : new WarOrderResult(false, "War Spine not active");
        public WarOrderResult CommandBrigade(int brigadeId, WarBrigadeMission mission, int targetId, WarBrigadeStance stance, float microX, float microZ, int focusUnitId) =>
            commandBrigade != null ? commandBrigade(brigadeId, mission, targetId, stance, microX, microZ, focusUnitId) : new WarOrderResult(false, "War Spine not active");
        public WarOrderResult RejoinFront(int brigadeId) => rejoinFront != null ? rejoinFront(brigadeId) : new WarOrderResult(false, "War Spine not active");
        public WarOrderResult DrawFrontLine(int frontIdOrZero, bool isFallback, WarPoint[] points) =>
            drawFrontLine != null ? drawFrontLine(frontIdOrZero, isFallback, points) : new WarOrderResult(false, "War Spine not active");
        public WarOrderResult DeleteFrontLine(int frontId) => deleteFrontLine != null ? deleteFrontLine(frontId) : new WarOrderResult(false, "War Spine not active");
        public WarOrderResult AssignGeneral(int generalId, WarGeneralAttachmentKind kind, int targetId) =>
            assignGeneral != null ? assignGeneral(generalId, kind, targetId) : new WarOrderResult(false, "War Spine not active");
        public WarOrderResult FortifyZone(int zoneId) => fortifyZone != null ? fortifyZone(zoneId) : new WarOrderResult(false, "War Spine not active");

        public WarGroupTemplateStatusView[] ReadGroupTemplates(byte side) => readGroupTemplates != null ? (readGroupTemplates(side) ?? Array.Empty<WarGroupTemplateStatusView>()) : Array.Empty<WarGroupTemplateStatusView>();
        public WarOrderResult DeployGroup(WarGroupTemplate template, int spawnZoneId, int assignFrontId, bool allowEmergencyBuy) =>
            deployGroup != null ? deployGroup(template, spawnZoneId, assignFrontId, allowEmergencyBuy) : new WarOrderResult(false, "War Spine not active");
        public WarOrderResult CommandGroups(int[] groupIds, WarGroupMission? mission, int targetId, WarGroupStance? stance) =>
            commandGroups != null ? commandGroups(groupIds, mission, targetId, stance) : new WarOrderResult(false, "War Spine not active");
        public WarAirDoctrineView ReadAirDoctrine(byte side) => readAirDoctrine != null ? readAirDoctrine(side) : new WarAirDoctrineView(side, WarAirPriority.Balanced, WarFormationSize.Flight4);
        public WarOrderResult LaunchAirPackage(WarAirPackageKind kind, int targetFrontId, int targetZoneId, int baseZoneId, WarFormationSize size) =>
            launchAirPackage != null ? launchAirPackage(kind, targetFrontId, targetZoneId, baseZoneId, size) : new WarOrderResult(false, "Air command not active");
        public WarOrderResult SetAirDoctrine(byte side, WarAirPriority priority, WarFormationSize size) =>
            setAirDoctrine != null ? setAirDoctrine(side, priority, size) : new WarOrderResult(false, "Air command not active");
        public WarOrderResult ApplyEconomyPreset(byte side, WarEconomyPreset preset) =>
            applyEconomyPreset != null ? applyEconomyPreset(side, preset) : new WarOrderResult(false, "Production unavailable");

        public WarCategoryProductionView ReadCategoryProduction(byte side) => readCategoryProduction != null ? readCategoryProduction(side) : default;
        public WarOrderResult AdjustCategoryAllocation(byte side, WarProductionCategory category, int deltaPoints) =>
            adjustCategoryAllocation != null ? adjustCategoryAllocation(side, category, deltaPoints) : new WarOrderResult(false, "Production unavailable");
        public WarEconomyTelemetryView ReadEconomyTelemetry(byte side) => readEconomyTelemetry != null ? readEconomyTelemetry(side) : default;
        public WarFocusTreeView ReadFocusTree(byte side) => readFocusTree != null ? readFocusTree(side) : default;
        public WarOrderResult StartFocus(byte side, int focusId) =>
            startFocus != null ? startFocus(side, focusId) : new WarOrderResult(false, "Focus tree unavailable");

        public float GetMorale(byte side) => getMorale != null ? getMorale(side) : 50f;
        public WarDoctrine GetDoctrine(byte side) => getDoctrine != null ? getDoctrine(side) : WarDoctrine.None;
        public WarOrderResult SetDoctrine(byte side, WarDoctrine doctrine) =>
            setDoctrine != null ? setDoctrine(side, doctrine) : new WarOrderResult(false, "War Spine not active");
        public float GetOpsCostFactor(byte side) => getOpsCostFactor != null ? getOpsCostFactor(side) : 1f;
        public WarOrderResult AcceptContract(int contractId) => acceptContract != null ? acceptContract(contractId) : new WarOrderResult(false, "War Spine not active");
        public WarOrderResult CancelContract(int contractId) => cancelContract != null ? cancelContract(contractId) : new WarOrderResult(false, "War Spine not active");
    }
}
