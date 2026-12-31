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

    public static string LastCausalSentence => lastCausalSentence;
    public static float LastCausalTime => lastCausalTime;
    public static IReadOnlyList<WarContractView> Contracts => Snapshot.Contracts;

    public static bool TryGetZone(int zoneId, out WarZoneView zone)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        if (cmd != null) return cmd.TryGetZone(zoneId, out zone);
        zone = default;
        return false;
    }

    public static bool TryGetSector(int sectorId, out WarSectorView sector)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        if (cmd != null) return cmd.TryGetSector(sectorId, out sector);
        sector = default;
        return false;
    }

    public static bool TryGetSectorOfZone(int zoneId, out WarSectorView sector)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        if (cmd != null) return cmd.TryGetSectorOfZone(zoneId, out sector);
        sector = default;
        return false;
    }

    public static bool TryGetPool(byte side, out WarPoolView pool)
    {
        IWarCommandPort cmd = CommandSlot.Current;
        if (cmd != null) return cmd.TryGetPool(side, out pool);
        pool = default;
        return false;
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

    private static void ResetCausal()
    {
        lastCausalSentence = string.Empty;
        lastCausalTime = -1f;
    }

    // Theater teardown: clears command and ops-host ports while preserving independently owned OpsSlot.
    public static void Unbind()
    {
        legacyCommand = null;
        CommandSlot.Unbind();
        ResetCausal();
        UnbindWarOpsHost();
    }

    public static void ResetForScene()
    {
        ResetCausal();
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
        private static readonly WarOrderResult Inactive = new WarOrderResult(false, "War Spine not active");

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
        public Func<bool, WarOrderResult> lockSeat;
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

        public bool TryGetSector(int sectorId, out WarSectorView sector) =>
            Snapshot.TryGetSector(sectorId, out sector);

        public bool TryGetSectorOfZone(int zoneId, out WarSectorView sector) =>
            Snapshot.TryGetSectorOfZone(zoneId, out sector);

        public bool TryGetPool(byte side, out WarPoolView pool)
        {
            if (tryGetPool != null) return tryGetPool(side, out pool);
            pool = default;
            return false;
        }

        public byte LocalSide => localSide != null ? localSide() : (byte)0;
        public WarSeatView GetSeat(byte side) => getSeat != null ? getSeat(side) : new WarSeatView(side, false, string.Empty, 0UL, false, false);
        public WarOrderResult TakeSeat() => takeSeat != null ? takeSeat() : Inactive;
        public WarOrderResult ReleaseSeat() => releaseSeat != null ? releaseSeat() : Inactive;
        public WarOrderResult AppointSeat(ulong playerId) => appointSeat != null ? appointSeat(playerId) : Inactive;
        public WarOrderResult LockSeat(bool locked) => lockSeat != null ? lockSeat(locked) : Inactive;

        public WarStockpileUnitView[] ReadStockpile(byte side) => Array.Empty<WarStockpileUnitView>();
        public WarGeneralView[] ReadGenerals(byte side) => Array.Empty<WarGeneralView>();
        public WarGroupTemplateStatusView[] ReadGroupTemplates(byte side) => Array.Empty<WarGroupTemplateStatusView>();
        public WarCategoryProductionView ReadCategoryProduction(byte side) => default;
        public WarEconomyTelemetryView ReadEconomyTelemetry(byte side) => default;
        public float GetOpsCostFactor(byte side) => getOpsCostFactor != null ? getOpsCostFactor(side) : 1f;

        public WarOrderResult DeployGroupInSector(WarGroupTemplate template, int sectorId, bool allowEmergencyBuy) => Inactive;
        public WarOrderResult CommandGroupsToSector(int[] groupIds, int sectorId, WarSectorOrderKind order, WarGroupStance? stance) => Inactive;
        public WarOrderResult AssignGeneral(int generalId, WarGeneralAttachmentKind kind, int targetId) => Inactive;
        public WarOrderResult FortifySector(int sectorId) => Inactive;
        public WarOrderResult AcceptContract(int contractId) => acceptContract != null ? acceptContract(contractId) : Inactive;
        public WarOrderResult CancelContract(int contractId) => cancelContract != null ? cancelContract(contractId) : Inactive;
        public WarOrderResult AdjustProduction(byte side, string outputKey, int delta) => Inactive;
        public WarOrderResult SetCategoryAllocation(byte side, WarProductionCategory category, int deltaPoints) => Inactive;
        public WarOrderResult ApplyEconomyPreset(byte side, WarEconomyPreset preset) => Inactive;
        public void RequestResync() { }
    }
}
