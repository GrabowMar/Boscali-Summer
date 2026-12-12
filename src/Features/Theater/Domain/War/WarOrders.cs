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
        if (order.Aggressiveness > WarAggressiveness.Rush || order.Posture > WarPosture.FallBack)
            return Invalid(order, "Unknown posture or tempo");
        return order.Verb switch
        {
            WarVerbKind.Directive => PreviewDirective(model, ai, order),
            WarVerbKind.Posture => PreviewPosture(model, order),
            WarVerbKind.Offensive => PreviewOffensive(model, ai, order),
            WarVerbKind.Reassign => PreviewReassign(model, order),
            WarVerbKind.Aggressiveness => PreviewAggressiveness(model, ai, order),
            _ => Invalid(order, "Unknown order"),
        };
    }

    private static WarOrderPreview PreviewDirective(WarModel model, WarGeneralAi ai, WarOrder order)
    {
        Front front = FindSideFront(model, order.Side, order.FrontId);
        if (front == null) return Invalid(order, "Select a valid front");
        WarDirective plan = order.Directive;
        if (!plan.IsValid) return Invalid(order, "Check the front orders and objective");
        Offensive active = ActiveOperation(model, front);
        string line = plan.Intent switch
        {
            WarIntent.Auto => "Staff chooses objectives and timing",
            WarIntent.Advance => "Keep advancing on staff-selected objectives",
            WarIntent.Hold => "Hold the line and stop advances",
            WarIntent.Withdraw => "Fall back and conserve strength",
            _ => string.Empty,
        };
        int[] path = Array.Empty<int>();
        float odds = ComputeFrontOdds(model, front), eta = 0f;
        if (plan.Intent == WarIntent.Secure)
        {
            if (!model.TryGetZone(plan.ObjectiveId, out Zone target) || target.Owner == order.Side)
                return Invalid(order, "Choose an enemy or neutral objective");
            path = BuildPathToZone(model, order.Side, front, target.Id);
            if (path.Length == 0) return Invalid(order, "No route within 3 zones");
            model.TryGetZone(path[0], out Zone first);
            odds = ComputeTargetOdds(model, front, first);
            eta = ai?.BuildUpDurationFor(order.Aggressiveness) ?? WarGeneralAi.DefaultBuildUpDurationS;
            bool continuing = SameObjective(front, plan, active);
            if (continuing) eta = active.Phase == WarOffensivePhase.BuildUp ? eta * (1f - active.Progress) : 0f;
            string timing = LaunchStatus(model, front, active, eta);
            string firstLeg = first.Id == target.Id ? string.Empty : $" at {first.Name}";
            string approach = plan.AirAssault ? "Air assault" : "Secure";
            line = $"{approach} {target.Name}, then hold · {odds:0.0}x{firstLeg} · {timing}";
        }
        else if (!plan.AllowsOffensive && active != null)
            line += " · ends current operation";
        else if (plan.Intent == WarIntent.Advance && active == null)
            line += " · " + LaunchStatus(model, front, null, ai?.BuildUpDurationFor(order.Aggressiveness) ?? WarGeneralAi.DefaultBuildUpDurationS);
        if (plan.Priority == WarPriority.Main)
            for (int i = 0; i < model.Fronts.Count; i++)
            {
                Front other = model.Fronts[i];
                if (other.Side == front.Side && other.Id != front.Id && other.Directive.Priority == WarPriority.Main)
                    line += $" · replaces {WarGeneralAi.FormatFrontLabel(model, other)} as main effort";
            }
        return new WarOrderPreview(true, order.Verb, front.Id, plan.ObjectiveId, 0, 0, plan.Posture, order.Aggressiveness, odds, eta, line, path);
    }

    internal static Offensive ActiveOperation(WarModel model, Front front)
    {
        for (int i = 0; i < model.Offensives.Count; i++)
        {
            Offensive op = model.Offensives[i];
            if (op.Side == front.Side && op.FrontId == front.Id) return op;
        }
        return null;
    }

    internal static bool SameObjective(Front front, WarDirective next, Offensive active) =>
        active != null && front.Directive.Intent == WarIntent.Secure &&
        front.Directive.ObjectiveId == next.ObjectiveId && active.IsAirAssault == next.AirAssault;

    internal static string LaunchStatus(WarModel model, Front front, Offensive active, float buildup)
    {
        if (WarTheaterRules.IsFrontPlanFrozen(model, front.Id)) return "waiting for HQ";
        if (active == null)
        {
            if (!WarGeneralAi.HasCapacity(model, front.Side)) return "queued for a free operation slot";
            if (model.TryGetPool(front.Side, out Pool pool) && pool.Balance < WarSupplyLogic.OffensiveLaunchCost)
                return $"queued for {WarSupplyLogic.OffensiveLaunchCost:0} pool";
        }
        else if (active.Phase == WarOffensivePhase.Cooldown || active.Phase == WarOffensivePhase.Exhausted)
            return "queued until regrouped";
        string cost = active != null ? "funded" : $"{WarSupplyLogic.OffensiveLaunchCost:0} pool";
        return buildup > 0f ? $"{cost} · {WarGeneralAi.FormatEta(buildup)} buildup" : cost;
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
        order.Directive = front.Directive;
        order.Directive.Intent = WarIntent.Secure;
        order.Directive.ObjectiveId = order.ZoneId;
        order.Directive.AirAssault = order.IsAirAssault;
        order.Aggressiveness = front.Aggressiveness;
        return PreviewDirective(model, ai, order);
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
        string summary = order.Aggressiveness + " · " + TempoEffect(order.Aggressiveness);
        return new WarOrderPreview(true, WarVerbKind.Aggressiveness, front.Id, 0, 0, 0, front.Posture, order.Aggressiveness, ComputeFrontOdds(model, front), buildupS, summary);
    }

    internal static string TempoEffect(WarAggressiveness tempo) => tempo switch
    {
        WarAggressiveness.Careful => "longer buildup, waits for favorable odds",
        WarAggressiveness.Rush => "shorter buildup, accepts lower readiness",
        _ => "standard buildup and readiness",
    };

    internal static Front FindSideFront(WarModel model, byte side, int frontId)
    { for (int i = 0; i < model.Fronts.Count; i++) if (model.Fronts[i].Id == frontId && model.Fronts[i].Side == side) return model.Fronts[i]; return null; }

    internal static Regiment FindSideRegiment(WarModel model, byte side, int regimentId)
    { for (int i = 0; i < model.Regiments.Count; i++) if (model.Regiments[i].Id == regimentId && model.Regiments[i].Side == side) return model.Regiments[i]; return null; }

    internal static int[] BuildPathToZone(WarModel model, byte side, Front front, int targetZoneId)
    {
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
        return new WarOrderResult(true, "Command seat taken · staff runs delegated fronts");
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
            WarVerbKind.Directive or WarVerbKind.Posture or WarVerbKind.Offensive => ApplyDirective(model, ai, order, preview),
            WarVerbKind.Reassign => ApplyReassign(model, ai, order, preview),
            WarVerbKind.Aggressiveness => ApplyAggressiveness(model, ai, order),
            _ => new WarOrderResult(false, "Unknown order"),
        };
    }

    private static WarOrderResult ApplyDirective(WarModel model, WarGeneralAi ai, WarOrder order, WarOrderPreview preview)
    {
        Front front = WarOrders.FindSideFront(model, order.Side, order.FrontId);
        WarDirective plan = order.Directive;
        // The cockpit shortcuts change only intent. Keep the rest of the front's orders.
        if (order.Verb != WarVerbKind.Directive)
        {
            plan = front.Directive;
            plan.Intent = order.Verb == WarVerbKind.Offensive ? WarIntent.Secure : order.Posture switch
            {
                WarPosture.Attack => WarIntent.Advance,
                WarPosture.FallBack => WarIntent.Withdraw,
                _ => WarIntent.Hold,
            };
            plan.ObjectiveId = plan.Intent == WarIntent.Secure ? order.ZoneId : 0;
            plan.AirAssault = plan.Intent == WarIntent.Secure && order.IsAirAssault;
            order.Aggressiveness = front.Aggressiveness;
        }
        if (ai == null) return new WarOrderResult(false, "Staff unavailable");
        if (plan.Priority == WarPriority.Main)
            for (int i = 0; i < model.Fronts.Count; i++)
            {
                Front other = model.Fronts[i];
                if (other.Side != front.Side || other.Id == front.Id || other.Directive.Priority != WarPriority.Main) continue;
                WarDirective demoted = other.Directive;
                demoted.Priority = WarPriority.Normal;
                other.Directive = demoted;
            }

        Offensive active = WarOrders.ActiveOperation(model, front);
        bool continuing = WarOrders.SameObjective(front, plan, active);
        front.Directive = plan;
        ai.ChangeTempo(front, active, order.Aggressiveness);
        front.Posture = plan.Intent == WarIntent.Auto && active != null ? WarPosture.Attack : plan.Posture;
        if (!plan.AllowsOffensive && active != null)
            ai.CancelOperation(model, active);
        else if (plan.Intent == WarIntent.Secure && !continuing)
            ai.RequestObjective(model, front, active, preview.PathZoneIds);
        ai.RequestReview(front.Side);
        string label = WarGeneralAi.FormatFrontLabel(model, front);
        string feedback = plan.Intent switch
        {
            WarIntent.Secure when model.TryGetZone(plan.ObjectiveId, out Zone goal) =>
                $"{label} · secure {goal.Name}, then hold" +
                (WarOrders.ActiveOperation(model, front) == null ? " · queued" : string.Empty),
            WarIntent.Advance => $"{label} · advance at staff discretion",
            WarIntent.Withdraw => $"{label} · falling back",
            WarIntent.Hold => $"{label} · holding the line",
            _ => $"{label} · delegated to staff",
        };
        front.PlanSentence = feedback;
        model.MarkGeometryDirty();
        return new WarOrderResult(true, feedback);
    }

    private static WarOrderResult ApplyReassign(WarModel model, WarGeneralAi ai, WarOrder order, WarOrderPreview preview)
    {
        Regiment reg = WarOrders.FindSideRegiment(model, order.Side, order.RegimentId);
        Front dest = WarOrders.FindSideFront(model, order.Side, order.TargetFrontId);
        reg.FrontId = dest.Id; reg.TargetFrontId = dest.Id; reg.EtaSeconds = preview.EtaSeconds;
        ai?.MarkPinnedRegiment(reg.Id, dest.Id);
        model.SyncRegimentLinksToFronts();
        string destLabel = WarGeneralAi.FormatFrontLabel(model, dest, dest.Id);
        model.MarkGeometryDirty();
        return new WarOrderResult(true, preview.HasGapWarning ? $"Regiment {reg.Id} moving to {destLabel} (origin front thin)" : $"Regiment {reg.Id} moving to {destLabel}");
    }

    private static WarOrderResult ApplyAggressiveness(WarModel model, WarGeneralAi ai, WarOrder order)
    {
        Front front = WarOrders.FindSideFront(model, order.Side, order.FrontId);
        if (ai == null) front.Aggressiveness = order.Aggressiveness;
        else ai.ChangeTempo(front, WarOrders.ActiveOperation(model, front), order.Aggressiveness);
        string label = WarGeneralAi.FormatFrontLabel(model, front, front.Id);
        string detail = WarOrders.TempoEffect(order.Aggressiveness);
        model.MarkGeometryDirty();
        return new WarOrderResult(true, $"{label} set to {order.Aggressiveness} — {detail}");
    }

    public WarOrderResult AdjustProduction(WarModel model, byte side, ulong actor, string key, int expectedCount, int delta,
        Func<byte, string, int, int, WarOrderResult> apply)
    {
        if (side == 0 || !model.HasGraph || apply == null) return new WarOrderResult(false, "Production unavailable");
        GeneralSeatState seat = GetOrCreateSeat(side);
        if (!seat.HasPlayerSeat || seat.HolderPlayerId != actor)
            return new WarOrderResult(false, "Take the command seat to change output");
        if (string.IsNullOrWhiteSpace(key) || key.Length > 128 || expectedCount < 0 ||
            (delta != -1 && delta != 1) || (delta < 0 && expectedCount == 0))
            return new WarOrderResult(false, "Invalid factory allocation");
        return apply(side, key, expectedCount, delta);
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
