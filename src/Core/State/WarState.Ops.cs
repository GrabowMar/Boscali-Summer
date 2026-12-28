using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.State;

/// <summary>
/// The part of the war access point for OPS: sites, FOBs, the missions possible at a spot, calling one, operation points,
/// and the war pool charges of OPS.
/// </summary>
internal static partial class WarState
{
    private static LegacyOpsOverlay legacyOps;
    private static LegacyOpsHostOverlay legacyOpsHost;

    public static IReadOnlyList<WarOpsSiteView> OpsSites
    {
        get { IWarOpsPort ops = OpsSlot.Current; return ops != null ? (ops.OpsSites ?? Array.Empty<WarOpsSiteView>()) : Array.Empty<WarOpsSiteView>(); }
    }

    /// <summary>The FOBs a map should draw: the local player's own, the side's others, and the enemy's once found.</summary>
    public static IReadOnlyList<WarOpsBaseView> OpsBases
    {
        get { IWarOpsPort ops = OpsSlot.Current; return ops != null ? (ops.OpsBases ?? Array.Empty<WarOpsBaseView>()) : Array.Empty<WarOpsBaseView>(); }
    }

    /// <summary>The site belongs to the local player's own FOB, so its missions are theirs.</summary>
    public static bool OwnOpsSite(int siteId)
    {
        IReadOnlyList<WarOpsBaseView> bases = OpsBases;
        for (int i = 0; i < bases.Count; i++)
            if (bases[i].Own) return bases[i].Runs(siteId);
        return false;
    }

    public static int OpsRevision
    {
        get { IWarOpsPort ops = OpsSlot.Current; return ops != null ? ops.OpsRevision : 0; }
    }

    public static bool TrySpendPool(byte side, float cost)
    {
        IWarOpsHostPort host = OpsHostSlot.Current;
        return host != null && host.TrySpendPool(side, cost);
    }

    public static void AddOrUpdateEffect(WarEffectSpec spec)
    {
        IWarOpsHostPort host = OpsHostSlot.Current;
        if (host != null) host.AddOrUpdateEffect(spec);
    }

    public static int RemoveEffectsBySource(string sourceId)
    {
        IWarOpsHostPort host = OpsHostSlot.Current;
        return host != null ? host.RemoveEffectsBySource(sourceId) : 0;
    }

    /// <summary>Alerts the other sides to an OPS strike by <paramref name="side"/>. The position is the launcher's when it gave itself away.</summary>
    public static void EmitOpsContract(byte side, int zoneId, string sourceLabel, float x = float.NaN, float z = float.NaN)
    {
        IWarOpsHostPort host = OpsHostSlot.Current;
        if (host != null) host.EmitOpsContract(side, zoneId, sourceLabel, x, z);
    }

    public static IReadOnlyList<WarOpsActionChoice> GetOpsActionsAt(
        byte side, int zoneId, int linkId, int unitId, float x, float z)
    {
        IWarOpsPort ops = OpsSlot.Current;
        return ops != null ? (ops.GetOpsActionsAt(side, zoneId, linkId, unitId, x, z) ?? Array.Empty<WarOpsActionChoice>()) : Array.Empty<WarOpsActionChoice>();
    }

    public static WarOpsResult CallOpsAction(
        byte side, WarOpsActionId actionId, int zoneId, int linkId, int unitId, float x, float z)
    {
        IWarOpsPort ops = OpsSlot.Current;
        if (ops == null)
            return new WarOpsResult(false, "OPS not active");
        WarOpsResult res = ops.CallOpsAction(side, actionId, zoneId, linkId, unitId, x, z);
        if (!string.IsNullOrEmpty(res.CausalSentence))
            RecordCausalFeedback(res.CausalSentence, GameTime);
        return res;
    }

    public static void InvokeAiOpsPlanner(byte side, int frontId, int targetZoneId)
    {
        IWarOpsPort ops = OpsSlot.Current;
        if (ops != null) ops.PlanAiOps(side, frontId, targetZoneId);
    }

    public static bool TryGetOpsPoints(byte side, ulong playerId, out WarOpsOpView view)
    {
        IWarOpsPort ops = OpsSlot.Current;
        if (ops != null && side != 0)
            return ops.TryGetOpsPoints(side, playerId, out view);
        view = default;
        return false;
    }

    public static void NotifyContractCompleted(byte side, ulong completerPlayerId, WarContractKind kind)
    {
        IWarOpsPort ops = OpsSlot.Current;
        if (ops != null && side != 0) ops.OnContractCompleted(side, completerPlayerId, kind);
    }

    public static void BindOpsPort(IWarOpsPort port)
    {
        legacyOps = null;
        OpsSlot.Bind(port);
    }

    public static void BindOpsHostPort(IWarOpsHostPort port)
    {
        legacyOpsHost = null;
        OpsHostSlot.Bind(port);
    }

    // Support-only teardown: leaves CommandSlot and OpsHostSlot intact.
    public static void UnbindOps()
    {
        legacyOps = null;
        OpsSlot.Unbind();
    }

    // Theater-only teardown: leaves OpsSlot intact.
    public static void UnbindWarOpsHost()
    {
        legacyOpsHost = null;
        OpsHostSlot.Unbind();
    }

    // Transitional shims backed by LegacyOpsOverlay / LegacyOpsHostOverlay.
    public static void BindWarOpsHost(
        Func<byte, float, bool> onTrySpendPool,
        Action<WarEffectSpec> onAddOrUpdateEffect,
        Func<string, int> onRemoveEffectsBySource,
        Action<byte, int, string, float, float> onEmitOpsContract)
    {
        LegacyOpsHostOverlay o = EnsureLegacyOpsHost();
        o.trySpendPool = onTrySpendPool;
        o.addOrUpdateEffect = onAddOrUpdateEffect;
        o.removeEffectsBySource = onRemoveEffectsBySource;
        o.emitOpsContract = onEmitOpsContract;
    }

    public static void BindOps(
        Func<IReadOnlyList<WarOpsSiteView>> onOpsSites,
        Func<int> onOpsRevision,
        Func<byte, int, int, int, float, float, IReadOnlyList<WarOpsActionChoice>> onGetActionsAt,
        Func<byte, WarOpsActionId, int, int, int, float, float, WarOpsResult> onCallAction)
    {
        LegacyOpsOverlay o = EnsureLegacyOps();
        o.getOpsSites = onOpsSites;
        o.getOpsRevision = onOpsRevision;
        o.getOpsActionsAt = onGetActionsAt;
        o.callOpsAction = onCallAction;
    }

    public static void BindOpsBases(Func<IReadOnlyList<WarOpsBaseView>> onOpsBases) =>
        EnsureLegacyOps().getOpsBases = onOpsBases;

    public static void BindOpsPoints(Func<byte, ulong, WarOpsOpView> reader) =>
        EnsureLegacyOps().getOpsPoints = reader;

    public static void BindContractCompleted(Action<byte, ulong, WarContractKind> handler) =>
        EnsureLegacyOps().onContractCompleted = handler;

    public static void RegisterAiOpsPlanner(Action<byte, int, int> onOffensiveStep)
    {
        if (onOffensiveStep == null)
        {
            if (legacyOps != null) legacyOps.aiOpsPlanner = null;
            return;
        }
        EnsureLegacyOps().aiOpsPlanner = onOffensiveStep;
    }

    private static LegacyOpsOverlay EnsureLegacyOps()
    {
        if (legacyOps == null)
            legacyOps = new LegacyOpsOverlay();
        if (!ReferenceEquals(OpsSlot.Current, legacyOps))
            OpsSlot.Bind(legacyOps, nameof(LegacyOpsOverlay));
        return legacyOps;
    }

    private static LegacyOpsHostOverlay EnsureLegacyOpsHost()
    {
        if (legacyOpsHost == null)
            legacyOpsHost = new LegacyOpsHostOverlay();
        if (!ReferenceEquals(OpsHostSlot.Current, legacyOpsHost))
            OpsHostSlot.Bind(legacyOpsHost, nameof(LegacyOpsHostOverlay));
        return legacyOpsHost;
    }

    private sealed class LegacyOpsOverlay : IWarOpsPort
    {
        public Func<IReadOnlyList<WarOpsSiteView>> getOpsSites;
        public Func<IReadOnlyList<WarOpsBaseView>> getOpsBases;
        public Func<int> getOpsRevision;
        public Func<byte, int, int, int, float, float, IReadOnlyList<WarOpsActionChoice>> getOpsActionsAt;
        public Func<byte, WarOpsActionId, int, int, int, float, float, WarOpsResult> callOpsAction;
        public Action<byte, int, int> aiOpsPlanner;
        public Func<byte, ulong, WarOpsOpView> getOpsPoints;
        public Action<byte, ulong, WarContractKind> onContractCompleted;

        public IReadOnlyList<WarOpsSiteView> OpsSites => getOpsSites != null ? getOpsSites() : Array.Empty<WarOpsSiteView>();
        public IReadOnlyList<WarOpsBaseView> OpsBases => getOpsBases != null ? getOpsBases() : Array.Empty<WarOpsBaseView>();
        public int OpsRevision => getOpsRevision != null ? getOpsRevision() : 0;

        public IReadOnlyList<WarOpsActionChoice> GetOpsActionsAt(byte side, int zoneId, int linkId, int unitId, float x, float z) =>
            getOpsActionsAt != null ? getOpsActionsAt(side, zoneId, linkId, unitId, x, z) : Array.Empty<WarOpsActionChoice>();

        public WarOpsResult CallOpsAction(byte side, WarOpsActionId actionId, int zoneId, int linkId, int unitId, float x, float z) =>
            callOpsAction != null ? callOpsAction(side, actionId, zoneId, linkId, unitId, x, z) : new WarOpsResult(false, "OPS not active");

        public void PlanAiOps(byte side, int frontId, int targetZoneId) => aiOpsPlanner?.Invoke(side, frontId, targetZoneId);

        public bool TryGetOpsPoints(byte side, ulong playerId, out WarOpsOpView view)
        {
            if (getOpsPoints != null)
            {
                view = getOpsPoints(side, playerId);
                return true;
            }
            view = default;
            return false;
        }

        public void OnContractCompleted(byte side, ulong completerPlayerId, WarContractKind kind) =>
            onContractCompleted?.Invoke(side, completerPlayerId, kind);
    }

    private sealed class LegacyOpsHostOverlay : IWarOpsHostPort
    {
        public Func<byte, float, bool> trySpendPool;
        public Action<WarEffectSpec> addOrUpdateEffect;
        public Func<string, int> removeEffectsBySource;
        public Action<byte, int, string, float, float> emitOpsContract;

        public bool TrySpendPool(byte side, float cost) => trySpendPool != null && trySpendPool(side, cost);
        public void AddOrUpdateEffect(WarEffectSpec spec) => addOrUpdateEffect?.Invoke(spec);
        public int RemoveEffectsBySource(string sourceId) => removeEffectsBySource != null ? removeEffectsBySource(sourceId) : 0;
        public void EmitOpsContract(byte side, int zoneId, string sourceLabel, float x, float z) => emitOpsContract?.Invoke(side, zoneId, sourceLabel, x, z);
    }
}
