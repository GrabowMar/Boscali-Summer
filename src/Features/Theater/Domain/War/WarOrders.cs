using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain.War;

internal sealed class GeneralSeatState
{
    public byte Side { get; }
    public bool HasPlayerSeat { get; set; }
    public ulong HolderPlayerId { get; set; }
    public string HolderName { get; set; } = string.Empty;
    public GeneralSeatState(byte side) => Side = side;
    public WarSeatView ToView(ulong localPlayerId, bool canAppointSeat) =>
        new(Side, HasPlayerSeat, HolderName, HolderPlayerId, !HasPlayerSeat || HolderPlayerId == localPlayerId, canAppointSeat);
}

internal static class WarOrders
{
    public static WarOrderPreview PreviewOrder(WarModel model, WarGeneralAi ai, WarOrder order)
    {
        if (model == null || !model.HasGraph || order.Side == 0) return Invalid(order, "Theater not active");
        return order.Verb switch
        {
            WarVerbKind.Posture => PreviewPosture(model, order),
            WarVerbKind.Offensive => PreviewOffensive(model, ai, order),
            WarVerbKind.Reassign => PreviewReassign(model, order),
            WarVerbKind.Aggressiveness => PreviewAggressiveness(model, ai, order),
            _ => Invalid(order, "Unknown order"),
        };
    }

    private static WarOrderPreview PreviewPosture(WarModel model, WarOrder order)
    {
        Front front = FindSideFront(model, order.Side, order.FrontId);
        if (front == null) return Invalid(order, "Select a valid front");
        string label = WarGeneralAi.FormatFrontLabel(model, front, front.Id);
        string line = order.Posture switch { WarPosture.Hold => $"{label}: Dig in & hold line", WarPosture.Attack => $"{label}: Press forward along front", WarPosture.FallBack => $"{label}: Yield ground, conserve force", _ => label };
        return new WarOrderPreview(true, WarVerbKind.Posture, front.Id, 0, 0, 0, order.Posture, front.Aggressiveness, ComputeFrontOdds(model, front), 0f, line);
    }

    private static WarOrderPreview PreviewOffensive(WarModel model, WarGeneralAi ai, WarOrder order)
    {
        Front front = FindSideFront(model, order.Side, order.FrontId);
        if (front == null) return Invalid(order, "Select a valid front");
        if (!model.TryGetZone(order.ZoneId, out Zone target)) return Invalid(order, "Pick a target zone");
        if (target.Owner == order.Side) return Invalid(order, "Target must be hostile or neutral");
        int[] path = BuildPathToZone(model, order.Side, front, order.ZoneId);
        if (path.Length == 0) return Invalid(order, "No route within 3 zones");
        float odds = ComputeTargetOdds(model, front, target), buildupS = ai != null ? ai.BuildUpDurationFor(front.Aggressiveness) : WarGeneralAi.DefaultBuildUpDurationS;
        string summary = $"{target.Name}: {(order.IsAirAssault ? "Air Assault · " : "")}{odds:0.0}x odds · {WarGeneralAi.FormatEta(buildupS)} buildup";
        return new WarOrderPreview(true, WarVerbKind.Offensive, front.Id, target.Id, 0, 0, front.Posture, front.Aggressiveness, odds, buildupS, summary, path);
    }

    private static WarOrderPreview PreviewReassign(WarModel model, WarOrder order)
    {
        Regiment reg = FindSideRegiment(model, order.Side, order.RegimentId);
        if (reg == null) return Invalid(order, "Select a regiment");
        Front dest = FindSideFront(model, order.Side, order.TargetFrontId);
        if (dest == null) return Invalid(order, "Select a destination front");
        if (dest.Id == reg.FrontId) return Invalid(order, "Regiment already on that front");
        float etaS = ComputeMoveEta(model, reg, dest);
        bool gapWarning = WillLeaveOriginGap(model, reg);
        string summary = $"Reg {reg.Id} -> {WarGeneralAi.FormatFrontLabel(model, dest, dest.Id)} ({WarGeneralAi.FormatEta(etaS)}){(gapWarning ? " — origin gap!" : "")}";
        return new WarOrderPreview(true, WarVerbKind.Reassign, reg.FrontId, dest.HqZoneId, dest.Id, reg.Id, dest.Posture, dest.Aggressiveness, 1f, etaS, summary, null, gapWarning);
    }

    private static WarOrderPreview PreviewAggressiveness(WarModel model, WarGeneralAi ai, WarOrder order)
    {
        Front front = FindSideFront(model, order.Side, order.FrontId);
        if (front == null) return Invalid(order, "Select a valid front");
        float buildupS = ai != null ? ai.BuildUpDurationFor(order.Aggressiveness) : WarGeneralAi.DefaultBuildUpDurationS;
        string summary = order.Aggressiveness switch { WarAggressiveness.Careful => "Careful — slower launch, lower losses", WarAggressiveness.Rush => "Rush — fastest launch, higher losses", _ => "Balanced — standard launch & losses" };
        return new WarOrderPreview(true, WarVerbKind.Aggressiveness, front.Id, 0, 0, 0, front.Posture, order.Aggressiveness, ComputeFrontOdds(model, front), buildupS, summary);
    }

    internal static Front FindSideFront(WarModel model, byte side, int frontId)
    { for (int i = 0; i < model.Fronts.Count; i++) if (model.Fronts[i].Id == frontId && model.Fronts[i].Side == side) return model.Fronts[i]; return null; }

    internal static Regiment FindSideRegiment(WarModel model, byte side, int regimentId)
    { for (int i = 0; i < model.Regiments.Count; i++) if (model.Regiments[i].Id == regimentId && model.Regiments[i].Side == side) return model.Regiments[i]; return null; }

    internal static int[] BuildPathToZone(WarModel model, byte side, Front front, int targetZoneId)
    {
        // Direct link from this front to targetZoneId -> use 1-3 hop offensive axis starting at targetZoneId.
        for (int i = 0; i < front.LinkIds.Length; i++)
        {
            if (!model.TryGetLink(front.LinkIds[i], out Link l)) continue;
            if ((l.ZoneA == targetZoneId && model.TryGetZone(l.ZoneB, out Zone zb) && zb.Owner == side) ||
                (l.ZoneB == targetZoneId && model.TryGetZone(l.ZoneA, out Zone za) && za.Owner == side))
                return WarGeneralAi.BuildAttackPath(model, side, targetZoneId);
        }

        // BFS up to 3 enemy/neutral hops from any friendly zone on this front to targetZoneId.
        var parent = new Dictionary<int, int>(16);
        var depth = new Dictionary<int, int>(16);
        var queue = new Queue<int>(16);

        for (int i = 0; i < front.LinkIds.Length; i++)
        {
            if (!model.TryGetLink(front.LinkIds[i], out Link l)) continue;
            int enemyId = model.TryGetZone(l.ZoneA, out Zone za) && za.Owner != side ? l.ZoneA
                : (model.TryGetZone(l.ZoneB, out Zone zb) && zb.Owner != side ? l.ZoneB : 0);
            if (enemyId != 0 && !depth.ContainsKey(enemyId))
            {
                depth[enemyId] = 1;
                parent[enemyId] = 0;
                queue.Enqueue(enemyId);
            }
        }

        while (queue.Count > 0)
        {
            int cur = queue.Dequeue();
            if (cur == targetZoneId)
                return ReconstructPath(parent, targetZoneId);

            int d = depth[cur];
            if (d >= 3 || !model.TryGetZone(cur, out Zone cz)) continue;

            for (int i = 0; i < cz.LinkIds.Length; i++)
            {
                if (!model.TryGetLink(cz.LinkIds[i], out Link l)) continue;
                int next = l.ZoneA == cur ? l.ZoneB : l.ZoneA;
                if (depth.ContainsKey(next) || !model.TryGetZone(next, out Zone nz) || nz.Owner == side) continue;
                depth[next] = d + 1;
                parent[next] = cur;
                queue.Enqueue(next);
            }
        }

        return Array.Empty<int>();
    }

    private static int[] ReconstructPath(Dictionary<int, int> parent, int endZoneId)
    {
        var list = new List<int>(3);
        int cur = endZoneId;
        while (cur != 0 && list.Count < 3)
        {
            list.Add(cur);
            parent.TryGetValue(cur, out cur);
        }
        list.Reverse();
        return list.ToArray();
    }

    private static float ComputeFrontOdds(WarModel model, Front front)
    {
        float friendly = 0.01f;
        float hostile = 0.01f;
        for (int i = 0; i < front.LinkIds.Length; i++)
        {
            if (!model.TryGetLink(front.LinkIds[i], out Link l)) continue;
            if (!model.TryGetZone(l.ZoneA, out Zone za) || !model.TryGetZone(l.ZoneB, out Zone zb)) continue;
            if (za.Owner == front.Side) friendly += za.Strength; else hostile += za.Strength;
            if (zb.Owner == front.Side) friendly += zb.Strength; else hostile += zb.Strength;
        }
        return Math.Clamp(friendly / hostile, 0.1f, 9.9f);
    }

    private static float ComputeTargetOdds(WarModel model, Front front, Zone target)
    {
        float friendly = 0.01f;
        if (model.TryGetZone(front.HqZoneId, out Zone hq)) friendly += hq.Strength;
        WarGeneralAi.EvaluateTargetCombatModifiers(model, target.Id, out float atkBonusMult, out float defModMult);
        return Math.Clamp((friendly * atkBonusMult) / MathF.Max(0.05f, target.Strength * defModMult), 0.1f, 9.9f);
    }

    private static float ComputeMoveEta(WarModel model, Regiment reg, Front dest)
    {
        if (!model.TryGetZone(reg.ZoneId, out Zone from) || !model.TryGetZone(dest.HqZoneId, out Zone to))
            return 0f;
        if (from.Id == to.Id) return 0f;
        float dx = to.X - from.X;
        float dz = to.Z - from.Z;
        return MathF.Sqrt(dx * dx + dz * dz) / WarGeneralAi.DefaultMarchSpeedMps;
    }

    private static bool WillLeaveOriginGap(WarModel model, Regiment moving)
    {
        if (moving.FrontId == 0) return false;
        int remaining = 0;
        for (int i = 0; i < model.Regiments.Count; i++)
        {
            Regiment r = model.Regiments[i];
            if (r.Id != moving.Id && r.Side == moving.Side && r.FrontId == moving.FrontId &&
                (r.Role == WarRegimentRole.Line || r.Role == WarRegimentRole.Strike)) remaining++;
        }
        return remaining < 1;
    }

    private static WarOrderPreview Invalid(WarOrder order, string reason) =>
        new(false, order.Verb, order.FrontId, order.ZoneId, order.TargetFrontId, order.RegimentId, order.Posture, order.Aggressiveness, 0f, 0f, reason);
}

internal sealed class WarCommandController
{
    private readonly Dictionary<byte, GeneralSeatState> seats = new Dictionary<byte, GeneralSeatState>(4);
    public void Reset() => seats.Clear();

    public GeneralSeatState GetOrCreateSeat(byte side)
    { if (!seats.TryGetValue(side, out GeneralSeatState seat)) { seat = new GeneralSeatState(side); seats[side] = seat; } return seat; }

    public WarSeatView GetSeatView(byte side, ulong localPlayerId, bool isHost) =>
        side == 0 ? new WarSeatView(0, false, string.Empty, 0UL, false, false) : GetOrCreateSeat(side).ToView(localPlayerId, isHost);

    public WarOrderResult TakeSeat(byte side, ulong playerId, string playerName, WarGeneralAi ai)
    {
        if (side == 0) return new WarOrderResult(false, "Take a side to claim command seat");
        GeneralSeatState seat = GetOrCreateSeat(side);
        if (seat.HasPlayerSeat && seat.HolderPlayerId != playerId) return new WarOrderResult(false, $"Command seat held by {seat.HolderName}");
        seat.HasPlayerSeat = true; seat.HolderPlayerId = playerId;
        seat.HolderName = string.IsNullOrWhiteSpace(playerName) ? "Commander" : playerName.Trim();
        ai?.SetPlayerSeated(side, true);
        return new WarOrderResult(true, "Command seat taken — AI general standing by");
    }

    public WarOrderResult ReleaseSeat(byte side, ulong actorId, bool isHost, WarGeneralAi ai)
    {
        if (side == 0) return new WarOrderResult(false, "No faction selected");
        GeneralSeatState seat = GetOrCreateSeat(side);
        if (!seat.HasPlayerSeat) return new WarOrderResult(false, "AI general already in command");
        if (seat.HolderPlayerId != actorId && !isHost) return new WarOrderResult(false, $"Command seat held by {seat.HolderName}");
        seat.HasPlayerSeat = false; seat.HolderPlayerId = 0UL; seat.HolderName = string.Empty;
        ai?.SetPlayerSeated(side, false);
        return new WarOrderResult(true, "Seat released — AI general resuming active plan");
    }

    public WarOrderResult AppointSeat(byte side, ulong targetPlayerId, string targetName, bool isHost, WarGeneralAi ai)
    {
        if (!isHost) return new WarOrderResult(false, "Only host can appoint command seat");
        if (side == 0) return new WarOrderResult(false, "No faction selected");
        GeneralSeatState seat = GetOrCreateSeat(side);
        if (targetPlayerId == 0UL)
        {
            seat.HasPlayerSeat = false; seat.HolderPlayerId = 0UL; seat.HolderName = string.Empty;
            ai?.SetPlayerSeated(side, false);
            return new WarOrderResult(true, "Command seat returned to AI general");
        }
        string cleanName = string.IsNullOrWhiteSpace(targetName) ? $"Player {targetPlayerId}" : targetName.Trim();
        seat.HasPlayerSeat = true; seat.HolderPlayerId = targetPlayerId; seat.HolderName = cleanName;
        ai?.SetPlayerSeated(side, true);
        return new WarOrderResult(true, $"{cleanName} appointed to command seat");
    }

    public WarOrderResult ExecuteOrder(WarModel model, WarGeneralAi ai, ulong actorId, bool isSingleplayer, WarOrder order)
    {
        if (model == null || !model.HasGraph) return new WarOrderResult(false, "Theater not active");
        if (order.Side == 0) return new WarOrderResult(false, "No faction selected");
        GeneralSeatState seat = GetOrCreateSeat(order.Side);
        if (!seat.HasPlayerSeat) return new WarOrderResult(false, "Take command seat first");
        if (seat.HolderPlayerId != actorId && !isSingleplayer) return new WarOrderResult(false, $"Command seat held by {seat.HolderName}");
        WarOrderPreview preview = WarOrders.PreviewOrder(model, ai, order);
        if (!preview.Valid) return new WarOrderResult(false, preview.SummaryLine);
        return order.Verb switch
        {
            WarVerbKind.Posture => ApplyPosture(model, ai, order),
            WarVerbKind.Offensive => ApplyOffensive(model, ai, order, preview),
            WarVerbKind.Reassign => ApplyReassign(model, ai, order, preview),
            WarVerbKind.Aggressiveness => ApplyAggressiveness(model, ai, order),
            _ => new WarOrderResult(false, "Unknown order"),
        };
    }

    private static WarOrderResult ApplyPosture(WarModel model, WarGeneralAi ai, WarOrder order)
    {
        Front front = WarOrders.FindSideFront(model, order.Side, order.FrontId);
        front.Posture = order.Posture; ai?.MarkPlayerPosture(front.Id);
        string label = WarGeneralAi.FormatFrontLabel(model, front, front.Id);
        string causal = order.Posture switch
        {
            WarPosture.Hold => $"{label} dug in — holding line",
            WarPosture.Attack => $"{label} ordered to attack",
            WarPosture.FallBack => $"{label} falling back to preserve force",
            _ => $"{label} posture updated",
        };
        front.PlanSentence = causal; ai?.RecordAfterAction(order.Side, causal); model.MarkGeometryDirty();
        return new WarOrderResult(true, causal);
    }

    private static WarOrderResult ApplyOffensive(WarModel model, WarGeneralAi ai, WarOrder order, WarOrderPreview preview)
    {
        Front front = WarOrders.FindSideFront(model, order.Side, order.FrontId);
        model.TryGetZone(order.ZoneId, out Zone target);
        for (int i = model.Offensives.Count - 1; i >= 0; i--)
            if (model.Offensives[i].Side == order.Side && model.Offensives[i].FrontId == front.Id) model.RemoveOffensive(model.Offensives[i].Id);
        int offId = ai != null ? ai.AllocateOffensiveId(model.Offensives) : model.Offensives.Count + 1;
        float buildupS = ai != null ? ai.BuildUpDurationFor(front.Aggressiveness) : preview.EtaSeconds;
        var off = new Offensive(offId, order.Side, front.Id, preview.PathZoneIds, WarOffensivePhase.BuildUp, 0f, buildupS, order.IsAirAssault);
        front.Posture = WarPosture.Attack; ai?.MarkPlayerPosture(front.Id); ai?.MarkPlayerOffensive(offId); ai?.ResetOffensiveTimer(offId);
        model.UpsertOffensive(off);
        string targetName = target != null && !string.IsNullOrEmpty(target.Name) ? target.Name : $"Zone {order.ZoneId}";
        string eta = WarGeneralAi.FormatEta(buildupS);
        front.PlanSentence = $"{WarGeneralAi.FormatFrontLabel(model, front, front.Id)} building up for {targetName} ({eta})";
        model.MarkGeometryDirty();
        return new WarOrderResult(true, $"{targetName} targeted — {eta} build-up started");
    }

    private static WarOrderResult ApplyReassign(WarModel model, WarGeneralAi ai, WarOrder order, WarOrderPreview preview)
    {
        Regiment reg = WarOrders.FindSideRegiment(model, order.Side, order.RegimentId);
        Front dest = WarOrders.FindSideFront(model, order.Side, order.TargetFrontId);
        reg.FrontId = dest.Id; reg.TargetFrontId = dest.Id; reg.EtaSeconds = preview.EtaSeconds;
        ai?.MarkPinnedRegiment(reg.Id, dest.Id);
        for (int f = 0; f < model.Fronts.Count; f++)
        {
            Front fr = model.Fronts[f]; var ids = new List<int>(4);
            for (int r = 0; r < model.Regiments.Count; r++) if (model.Regiments[r].FrontId == fr.Id && model.Regiments[r].Side == fr.Side) ids.Add(model.Regiments[r].Id);
            fr.RegimentIds = ids.Count > 0 ? ids.ToArray() : Array.Empty<int>();
        }
        string destLabel = WarGeneralAi.FormatFrontLabel(model, dest, dest.Id);
        model.MarkGeometryDirty();
        return new WarOrderResult(true, preview.HasGapWarning ? $"Regiment {reg.Id} moving to {destLabel} (origin front thin)" : $"Regiment {reg.Id} moving to {destLabel}");
    }

    private static WarOrderResult ApplyAggressiveness(WarModel model, WarGeneralAi ai, WarOrder order)
    {
        Front front = WarOrders.FindSideFront(model, order.Side, order.FrontId);
        front.Aggressiveness = order.Aggressiveness;
        if (ai != null)
            for (int i = 0; i < model.Offensives.Count; i++)
            {
                Offensive off = model.Offensives[i];
                if (off.Side == order.Side && off.FrontId == front.Id && off.Phase == WarOffensivePhase.BuildUp)
                    off.BuildUpRemainingS = MathF.Min(off.BuildUpRemainingS, ai.BuildUpDurationFor(order.Aggressiveness));
            }
        string label = WarGeneralAi.FormatFrontLabel(model, front, front.Id);
        string detail = order.Aggressiveness switch { WarAggressiveness.Careful => "slower launch, lower losses", WarAggressiveness.Rush => "faster launch, higher losses", _ => "standard launch and losses" };
        model.MarkGeometryDirty();
        return new WarOrderResult(true, $"{label} set to {order.Aggressiveness} — {detail}");
    }

    public WarOrderResult AcceptContract(WarModel model, byte side, int contractId, ulong playerId, string playerName)
    {
        if (model == null || side == 0) return new WarOrderResult(false, "Theater not active");
        WarContract c = model.FindContract(contractId);
        if (c == null || c.Side != side) return new WarOrderResult(false, "Contract not available");
        if (c.Status != WarContractStatus.Offered) return new WarOrderResult(false, "Contract already accepted");
        int activeCount = 0;
        for (int i = 0; i < model.Contracts.Count; i++) if (model.Contracts[i].Side == side && model.Contracts[i].Status == WarContractStatus.Active) activeCount++;
        if (activeCount >= 2) return new WarOrderResult(false, "Active contract limit (2) reached");
        c.Status = WarContractStatus.Active; c.AcceptedByPlayerId = playerId;
        c.AcceptedByName = string.IsNullOrWhiteSpace(playerName) ? "Pilot" : playerName.Trim();
        model.MarkDirty();
        return new WarOrderResult(true, $"Contract accepted: {c.Title}");
    }

    public WarOrderResult CancelContract(WarModel model, byte side, int contractId, ulong playerId, bool isHost)
    {
        if (model == null || side == 0) return new WarOrderResult(false, "Theater not active");
        WarContract c = model.FindContract(contractId);
        if (c == null || c.Side != side) return new WarOrderResult(false, "Contract not found");
        if (c.Status != WarContractStatus.Active) return new WarOrderResult(false, "Contract not active");
        if (!isHost && c.AcceptedByPlayerId != 0UL && c.AcceptedByPlayerId != playerId) return new WarOrderResult(false, $"Contract held by {c.AcceptedByName}");
        c.Status = WarContractStatus.Offered; c.AcceptedByPlayerId = 0UL; c.AcceptedByName = string.Empty;
        model.MarkDirty();
        return new WarOrderResult(true, $"Contract released: {c.Title}");
    }
}
