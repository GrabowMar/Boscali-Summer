using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain;

internal sealed class GeneralSeatState
{
    public byte Side { get; }
    public bool HasPlayerSeat { get; set; }
    public ulong HolderPlayerId { get; set; }
    public string HolderName { get; set; } = string.Empty;
    public bool SeatLocked { get; set; }
    public GeneralSeatState(byte side) => Side = side;
    public WarSeatView ToView(ulong localPlayerId, bool canAppointSeat) =>
        new(Side, HasPlayerSeat, HolderName, HolderPlayerId,
            (!HasPlayerSeat && (!SeatLocked || canAppointSeat)) || HolderPlayerId == localPlayerId,
            canAppointSeat, SeatLocked);
}

/// <summary>
/// Previews a commander's order to a front before it is given: whether it is valid, the odds, travel time, path to the
/// target town and why an attack has not begun; changes nothing.
/// </summary>
internal static class WarOrders
{
    public static WarOrderPreview PreviewOrder(WarModel model, WarGeneralAi ai, WarOrder order)
    {
        if (model == null || !model.HasGraph || order.Side == 0) return Invalid(order, "Theater not active");
        if (order.Aggressiveness > WarAggressiveness.Rush || order.Posture > WarPosture.Breakthrough)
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
        if (front == null) return Invalid(order, NoFront(order.FrontId));
        WarDirective plan = order.Directive;
        if (!plan.IsValid) return Invalid(order, plan.Intent == WarIntent.Secure ? "Select an objective to attack" : "Invalid front order");
        if (front.IsFallbackLine && plan.Intent is WarIntent.Advance or WarIntent.Secure) return Invalid(order, FallbackLineHolds);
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
            if (!model.TryGetZone(plan.ObjectiveId, out Zone target)) return Invalid(order, "That objective does not exist");
            if (target.Owner == order.Side) return Invalid(order, $"{target.Name} is already ours");
            path = BuildPathToZone(model, order.Side, front, target.Id);
            if (path.Length == 0) return Invalid(order, $"{target.Name} is out of reach for this front. An attack goes 3 objectives deep");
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
        string block = LaunchBlock(model, front, active);
        if (block.Length > 0) return block;
        string cost = active != null ? "funded"
            : WarGeneralAi.HasCapacity(model, front.Side) ? $"{WarSupplyLogic.OffensiveLaunchCost:0} pool"
            : "replaces a staff attack";
        return buildup > 0f ? $"{cost} · at least {WarGeneralAi.FormatEta(buildup)} to build up" : cost;
    }

    /// <summary>How the front's attack stands or why it has not begun; empty when it begins with the next plan.</summary>
    internal static string AttackStatus(WarModel model, Front front, Offensive active)
    {
        if (!front.ExecutePlan) return WarAttackText.Paused;
        if (active == null && !HasCombatGroup(model, front.Id)) return WarAttackText.NoGroup;
        string block = LaunchBlock(model, front, active);
        if (block.Length > 0 || active == null) return block;
        // A new operation has no Wait before the general's next tick, but a cut supply line is known at once.
        bool cutOff = active.Wait is WarAttackWait.None or WarAttackWait.Assembling && active.Phase == WarOffensivePhase.BuildUp &&
            WarSupplyLogic.GetOffensiveSupplyFactor(model, active, front) < WarSupplyLogic.StallSupplyThreshold;
        return WarAttackText.Describe(active.Phase, cutOff ? WarAttackWait.Supply : active.Wait, active.Assembled);
    }

    private static string LaunchBlock(WarModel model, Front front, Offensive active)
    {
        if (WarTheaterRules.IsFrontPlanFrozen(model, front.Id)) return WarAttackText.HqFrozen;
        if (active != null)
            return active.Phase is WarOffensivePhase.Exhausted or WarOffensivePhase.Cooldown ? WarAttackText.Regrouping : string.Empty;
        if (!WarGeneralAi.HasCapacity(model, front.Side))
            return WarGeneralAi.StaffAttackInWaiting(model, front.Side) == null ? WarAttackText.NoSlot : string.Empty;
        return model.TryGetPool(front.Side, out Pool pool) && pool.Balance < WarSupplyLogic.OffensiveLaunchCost
            ? WarAttackText.NoPool
            : string.Empty;
    }

    private static bool HasCombatGroup(WarModel model, int frontId)
    {
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (g.FrontId == frontId && g.AliveCount > 0 &&
                g.Template is WarGroupTemplate.Armor or WarGroupTemplate.Mechanized or WarGroupTemplate.AssaultRecon) return true;
        }
        return false;
    }

    private const string FallbackLineHolds = "A fallback line only holds. Attack from another front";

    internal static string NoFront(int frontId) => frontId > 0 ? "That front no longer exists" : "Select a front first";

    private static WarOrderPreview PreviewPosture(WarModel model, WarOrder order)
    {
        Front front = FindSideFront(model, order.Side, order.FrontId);
        if (front == null) return Invalid(order, NoFront(order.FrontId));
        if (front.IsFallbackLine && order.Posture is WarPosture.Advance or WarPosture.Breakthrough) return Invalid(order, FallbackLineHolds);
        string label = WarGeneralAi.FormatFrontLabel(model, front, front.Id);
        string line = order.Posture switch
        {
            WarPosture.Hold => $"{label}: Dig in and hold the line",
            WarPosture.Advance => $"{label}: Steady offensive advance",
            WarPosture.Breakthrough => $"{label}: High-tempo breakthrough assault",
            WarPosture.FallBack => $"{label}: Controlled fallback to rear positions",
            _ => label,
        };
        return new WarOrderPreview(true, WarVerbKind.Posture, front.Id, 0, 0, 0, order.Posture, front.Aggressiveness, ComputeFrontOdds(model, front), 0f, line);
    }

    private static WarOrderPreview PreviewOffensive(WarModel model, WarGeneralAi ai, WarOrder order)
    {
        Front front = FindSideFront(model, order.Side, order.FrontId);
        if (front == null) return Invalid(order, NoFront(order.FrontId));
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
        string summary = $"Reg {reg.Id} to {WarGeneralAi.FormatFrontLabel(model, dest, dest.Id)} ({WarGeneralAi.FormatEta(etaS)}){(gapWarning ? ". Origin gap!" : "")}";
        return new WarOrderPreview(true, WarVerbKind.Reassign, reg.FrontId, dest.HqZoneId, dest.Id, reg.Id, dest.Posture, dest.Aggressiveness, 1f, etaS, summary, null, gapWarning);
    }

    private static WarOrderPreview PreviewAggressiveness(WarModel model, WarGeneralAi ai, WarOrder order)
    {
        Front front = FindSideFront(model, order.Side, order.FrontId);
        if (front == null) return Invalid(order, NoFront(order.FrontId));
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

/// <summary>
/// Who holds each side's command seat, and the check and execution of orders from it: directives, battle groups, drawn
/// lines, production, focus, doctrine; also lets any pilot accept or drop contracts.
/// </summary>
internal sealed class WarCommandController
{
    private readonly Dictionary<byte, GeneralSeatState> seats = new Dictionary<byte, GeneralSeatState>(4);
    private WarGeneralAi boundAi;
    public void BindAi(WarGeneralAi ai) => boundAi = ai;
    public void Reset() { seats.Clear(); seatAutoTaken = false; }

    private bool seatAutoTaken;

    /// <summary>An order that took the seat for a single-player pilot says so in its reply, once.</summary>
    public WarOrderResult NoteSeatTaken(WarOrderResult result)
    {
        if (!seatAutoTaken) return result;
        seatAutoTaken = false;
        return new WarOrderResult(result.Accepted, "You now command your side (AI AUTO hands back) · " + result.CausalSentence);
    }

    /// <summary>Read-only war (living-war off): nobody takes or is given the seat, so no order runs.</summary>
    public bool SeatsClosed { get; set; }
    private const string SeatsClosedReason = "Living war is off. STR only watches this mission";

    public GeneralSeatState GetOrCreateSeat(byte side)
    { if (!seats.TryGetValue(side, out GeneralSeatState seat)) { seat = new GeneralSeatState(side); seats[side] = seat; } return seat; }

    public WarSeatView GetSeatView(byte side, ulong localPlayerId, bool isHost) =>
        side == 0 ? new WarSeatView(0, false, string.Empty, 0UL, false, false) : GetOrCreateSeat(side).ToView(localPlayerId, isHost);

    public WarOrderResult TakeSeat(byte side, ulong playerId, string playerName, WarGeneralAi ai, bool isHost = false)
    {
        if (ai != null) boundAi = ai;
        if (side == 0) return new WarOrderResult(false, "Take a side to claim the command seat");
        if (SeatsClosed) return new WarOrderResult(false, SeatsClosedReason);
        GeneralSeatState seat = GetOrCreateSeat(side);
        if (seat.SeatLocked && !isHost && seat.HolderPlayerId != playerId)
            return new WarOrderResult(false, "The host locked the command seat");
        if (seat.HasPlayerSeat && seat.HolderPlayerId != playerId) return new WarOrderResult(false, $"Command seat held by {seat.HolderName}");
        seat.HasPlayerSeat = true; seat.HolderPlayerId = playerId;
        seat.HolderName = string.IsNullOrWhiteSpace(playerName) ? "Commander" : playerName.Trim();
        (ai ?? boundAi)?.SetPlayerSeated(side, true);
        return new WarOrderResult(true, "Command seat taken · staff runs delegated fronts");
    }

    public WarOrderResult SetSeatLocked(byte side, ulong actorId, bool isHost, bool locked)
    {
        if (!isHost) return new WarOrderResult(false, "Only the host can lock or unlock the command seat");
        if (side == 0) return new WarOrderResult(false, "No faction selected");
        GeneralSeatState seat = GetOrCreateSeat(side);
        seat.SeatLocked = locked;
        return new WarOrderResult(true, locked ? "The host locked the command seat" : "Command seat unlocked");
    }

    public bool EnsureSeatAuthority(byte side, ulong actorId, bool isSingleplayer, WarGeneralAi ai, out WarOrderResult denied)
    {
        if (ai != null) boundAi = ai;
        if (side == 0)
        {
            denied = new WarOrderResult(false, "No faction selected");
            return false;
        }
        GeneralSeatState seat = GetOrCreateSeat(side);
        if (!seat.HasPlayerSeat)
        {
            if (isSingleplayer && !SeatsClosed)
            {
                seat.HasPlayerSeat = seatAutoTaken = true;
                seat.HolderPlayerId = actorId != 0UL ? actorId : 1UL;
                seat.HolderName = "Commander";
                (ai ?? boundAi)?.SetPlayerSeated(side, true);
            }
            else
            {
                denied = new WarOrderResult(false, SeatsClosed ? SeatsClosedReason : "Take command first");
                return false;
            }
        }
        if (seat.HolderPlayerId != actorId && !isSingleplayer)
        {
            denied = new WarOrderResult(false, $"Command seat held by {seat.HolderName}");
            return false;
        }
        denied = default;
        return true;
    }

    private bool CheckSeatAuthority(byte side, ulong actorId, bool isSingleplayer, out WarOrderResult denied) =>
        EnsureSeatAuthority(side, actorId, isSingleplayer, boundAi, out denied);

    public WarOrderResult ReleaseSeat(byte side, ulong actorId, bool isHost, WarGeneralAi ai)
    {
        if (side == 0) return new WarOrderResult(false, "No faction selected");
        GeneralSeatState seat = GetOrCreateSeat(side);
        if (!seat.HasPlayerSeat) return new WarOrderResult(false, "AI general already in command");
        if (seat.HolderPlayerId != actorId && !isHost) return new WarOrderResult(false, $"Command seat held by {seat.HolderName}");
        seat.HasPlayerSeat = false; seat.HolderPlayerId = 0UL; seat.HolderName = string.Empty;
        ai?.SetPlayerSeated(side, false);
        return new WarOrderResult(true, "Seat released. AI general resumes the active plan");
    }

    public WarOrderResult AppointSeat(byte side, ulong targetPlayerId, string targetName, bool isHost, WarGeneralAi ai)
    {
        if (!isHost) return new WarOrderResult(false, "Only the host can appoint the command seat");
        if (side == 0) return new WarOrderResult(false, "No faction selected");
        GeneralSeatState seat = GetOrCreateSeat(side);
        if (targetPlayerId != 0UL && SeatsClosed) return new WarOrderResult(false, SeatsClosedReason);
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
        WarOrderPreview preview = WarOrders.PreviewOrder(model, ai, order);
        // A refused front order does not take the seat from the staff.
        if (!preview.Valid && isSingleplayer) return new WarOrderResult(false, preview.SummaryLine);
        if (!EnsureSeatAuthority(order.Side, actorId, isSingleplayer, ai, out WarOrderResult denied)) return denied;
        if (!preview.Valid) return new WarOrderResult(false, preview.SummaryLine);
        return order.Verb switch
        {
            WarVerbKind.Directive or WarVerbKind.Posture or WarVerbKind.Offensive =>
                ApplyDirective(model, ai, actorId, isSingleplayer, order, preview),
            WarVerbKind.Reassign => ApplyReassign(model, ai, order, preview),
            WarVerbKind.Aggressiveness => ApplyAggressiveness(model, ai, order),
            _ => new WarOrderResult(false, "Unknown order"),
        };
    }

    private WarOrderResult ApplyDirective(
        WarModel model, WarGeneralAi ai, ulong actorId, bool isSingleplayer, WarOrder order, WarOrderPreview preview)
    {
        if (ai == null) return new WarOrderResult(false, "Staff unavailable");
        Front front = WarOrders.FindSideFront(model, order.Side, order.FrontId);
        Offensive active = WarOrders.ActiveOperation(model, front);
        WarDirective before = front.Directive, plan = order.Verb == WarVerbKind.Directive ? order.Directive : before;
        WarPosture posture = order.Posture;
        if (order.Verb == WarVerbKind.Posture)
        {
            bool attacks = posture is WarPosture.Advance or WarPosture.Breakthrough;
            // A change of pace keeps the objective the front was given.
            if (!attacks || plan.Intent != WarIntent.Secure ||
                WarOrders.BuildPathToZone(model, front.Side, front, plan.ObjectiveId).Length == 0)
            {
                plan.Intent = attacks ? WarIntent.Advance : posture == WarPosture.FallBack ? WarIntent.Withdraw : WarIntent.Hold;
                plan.ObjectiveId = 0;
                plan.AirAssault = false;
            }
            if (posture == WarPosture.Breakthrough) plan.Priority = WarPriority.Main;
            order.Aggressiveness = posture == WarPosture.Breakthrough ? WarAggressiveness.Rush : front.Aggressiveness;
        }
        else
        {
            if (order.Verb == WarVerbKind.Offensive)
            {
                plan.Intent = WarIntent.Secure;
                plan.ObjectiveId = order.ZoneId;
                plan.AirAssault = order.IsAirAssault;
                order.Aggressiveness = front.Aggressiveness;
            }
            posture = front.Posture == WarPosture.Breakthrough && plan.Intent is WarIntent.Secure or WarIntent.Advance
                ? WarPosture.Breakthrough
                : plan.Intent == WarIntent.Auto && active != null ? WarPosture.Advance : plan.Posture;
        }
        // Rush comes with a breakthrough and ends with it.
        if (front.Posture == WarPosture.Breakthrough && posture != WarPosture.Breakthrough && order.Aggressiveness == WarAggressiveness.Rush)
            order.Aggressiveness = WarAggressiveness.Balanced;

        // Groups sent along stand on the front before the attack counts its strength.
        int sent = 0, toSend = order.GroupIds?.Length ?? 0;
        if (toSend > 0)
            CommandGroups(model, front.Side, actorId, isSingleplayer, order.GroupIds, WarGroupMission.Frontline, front.Id, null, _ => sent++);
        if (plan.Priority == WarPriority.Main)
            for (int i = 0; i < model.Fronts.Count; i++)
            {
                Front other = model.Fronts[i];
                if (other.Side != front.Side || other.Id == front.Id || other.Directive.Priority != WarPriority.Main) continue;
                WarDirective demoted = other.Directive;
                demoted.Priority = WarPriority.Normal;
                other.Directive = demoted;
            }

        bool continuing = WarOrders.SameObjective(front, plan, active);
        front.Directive = plan;
        ai.ChangeTempo(front, active, order.Aggressiveness);
        front.Posture = posture;
        if (plan.AllowsOffensive) front.ExecutePlan = true;
        if (!plan.AllowsOffensive && active != null)
            ai.CancelOperation(model, active);
        else if (plan.Intent == WarIntent.Secure && order.Verb != WarVerbKind.Posture && !continuing)
            ai.RequestObjective(model, front, active, preview.PathZoneIds);
        ai.RequestReview(front.Side);

        string answer = WarGeneralAi.FormatFrontLabel(model, front);
        if (plan.Priority != before.Priority)
            answer += plan.Priority == WarPriority.Main ? " · MAIN EFFORT" : before.Priority == WarPriority.Main ? " · MAIN EFFORT OFF" : string.Empty;
        if (toSend > 0)
            answer += (sent == toSend ? $" · {sent} GROUP" : $" · {sent} OF {toSend} GROUP") + (toSend == 1 ? string.Empty : "S");
        string sentence = plan.Intent switch
        {
            WarIntent.Withdraw => "FALL BACK",
            WarIntent.Hold => "HOLD",
            WarIntent.Auto => "AUTO",
            _ => posture == WarPosture.Breakthrough ? "BREAKTHROUGH" : "ADVANCE",
        };
        if (plan.Intent is WarIntent.Secure or WarIntent.Advance)
        {
            active = WarOrders.ActiveOperation(model, front);
            int goalId = plan.Intent == WarIntent.Secure ? plan.ObjectiveId : active != null ? WarGeneralAi.GetCurrentTargetZoneId(model, active) : 0;
            if (model.TryGetZone(goalId, out Zone goal)) sentence += " -> " + goal.Name;
            string status = WarOrders.AttackStatus(model, front, active);
            if (status.Length > 0) sentence += " · " + status;
        }
        front.PlanSentence = sentence;
        model.MarkTopologyDirty();
        return new WarOrderResult(true, $"{answer} · {sentence}");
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
        return new WarOrderResult(true, preview.HasGapWarning ? $"Regiment {reg.Id} moving to {destLabel}. Origin front is thin" : $"Regiment {reg.Id} moving to {destLabel}");
    }

    private static WarOrderResult ApplyAggressiveness(WarModel model, WarGeneralAi ai, WarOrder order)
    {
        Front front = WarOrders.FindSideFront(model, order.Side, order.FrontId);
        if (ai == null) front.Aggressiveness = order.Aggressiveness;
        else ai.ChangeTempo(front, WarOrders.ActiveOperation(model, front), order.Aggressiveness);
        string label = WarGeneralAi.FormatFrontLabel(model, front, front.Id);
        string detail = WarOrders.TempoEffect(order.Aggressiveness);
        model.MarkGeometryDirty();
        return new WarOrderResult(true, $"{label} set to {order.Aggressiveness} · {detail}");
    }

    public WarOrderResult AdjustProduction(WarModel model, byte side, ulong actor, string key, int expectedCount, int delta,
        Func<byte, string, int, int, WarOrderResult> apply, bool isSingleplayer = false)
    {
        if (side == 0 || !model.HasGraph || apply == null) return new WarOrderResult(false, "Production unavailable");
        if (!CheckSeatAuthority(side, actor, isSingleplayer, out WarOrderResult denied))
            return denied;
        if (string.IsNullOrWhiteSpace(key) || key.Length > 128 || expectedCount < 0 ||
            (delta != -1 && delta != 1) || (delta < 0 && expectedCount == 0))
            return new WarOrderResult(false, "Invalid factory allocation");
        return apply(side, key, expectedCount, delta);
    }

    public WarOrderResult AdjustCategoryAllocation(
        WarModel model, byte side, ulong actorId, bool isSingleplayer, WarProductionCategory category, int delta)
    {
        if (model == null || !model.HasGraph || side == 0)
            return new WarOrderResult(false, "Production unavailable");
        if (!CheckSeatAuthority(side, actorId, isSingleplayer, out WarOrderResult denied))
            return denied;
        return WarCategoryProduction.AdjustPoints(model, side, category, delta);
    }

    public WarOrderResult StartFocus(WarModel model, byte side, ulong actorId, bool isSingleplayer, int focusId)
    {
        if (model == null || !model.HasGraph || side == 0)
            return new WarOrderResult(false, "Focus tree unavailable");
        if (!CheckSeatAuthority(side, actorId, isSingleplayer, out WarOrderResult denied))
            return denied;
        return WarFocusTree.StartFocus(model, side, focusId);
    }

    public WarOrderResult SetDoctrine(WarModel model, byte side, ulong actorId, bool isSingleplayer, WarDoctrine doctrine)
    {
        if (model == null || !model.HasGraph)
            return new WarOrderResult(false, "Theater not active");
        if (!CheckSeatAuthority(side, actorId, isSingleplayer, out WarOrderResult denied))
            return denied;
        if (doctrine > WarDoctrine.ShadowWar)
            return new WarOrderResult(false, "Invalid doctrine");
        return WarTheaterRules.SetDoctrine(model, side, doctrine);
    }

    public WarOrderResult ApplyEconomyPreset(WarModel model, byte side, ulong actorId, bool isSingleplayer, WarEconomyPreset preset)
    {
        if (model == null || !model.HasGraph)
            return new WarOrderResult(false, "Production unavailable");
        if (!CheckSeatAuthority(side, actorId, isSingleplayer, out WarOrderResult denied))
            return denied;
        return WarCategoryProduction.ApplyEconomyPreset(model, side, preset);
    }

    public WarOrderResult SetAirDoctrine(
        WarModel model,
        byte side,
        ulong actorId,
        bool isSingleplayer,
        WarAirPriority priority,
        WarFormationSize size,
        Func<byte, WarAirPriority, WarFormationSize, WarOrderResult> apply = null)
    {
        if (model == null || !model.HasGraph)
            return new WarOrderResult(false, "Theater not active");
        if (!CheckSeatAuthority(side, actorId, isSingleplayer, out WarOrderResult denied))
            return denied;
        if (priority > WarAirPriority.AirAssault)
            return new WarOrderResult(false, "Unknown air priority");
        WarFormationSize cleanSize = size switch
        {
            WarFormationSize.Pair2 => WarFormationSize.Pair2,
            WarFormationSize.Package6 => WarFormationSize.Package6,
            _ => WarFormationSize.Flight4,
        };
        if (apply != null)
            return apply(side, priority, cleanSize);

        WarAirDoctrineState doc = model.GetOrCreateAirDoctrine(side);
        doc.Priority = priority;
        doc.FormationSize = cleanSize;
        model.MarkDirty();
        return new WarOrderResult(true, $"Air doctrine: {priority} ({(int)cleanSize}-ship)");
    }

    public WarOrderResult DeployGroup(
        WarModel model,
        byte side,
        ulong actorId,
        bool isSingleplayer,
        WarGroupTemplate template,
        int spawnZoneId,
        int assignFrontId,
        bool allowEmergencyBuy,
        Func<byte, WarGroupTemplate, int, int, bool, WarOrderResult> spawnApply = null)
    {
        if (model == null || !model.HasGraph)
            return new WarOrderResult(false, "Theater not active");
        if (!CheckSeatAuthority(side, actorId, isSingleplayer, out WarOrderResult denied))
            return denied;
        if ((byte)template >= WarBrigadeCatalog.GroupTemplateCount)
            return new WarOrderResult(false, "Unknown battle group template");
        if (!model.TryGetZone(spawnZoneId, out Zone spawnZone) || spawnZone.Owner != side)
            return new WarOrderResult(false, "Select a friendly deployment zone");
        if (assignFrontId != 0 && WarOrders.FindSideFront(model, side, assignFrontId) == null)
            return new WarOrderResult(false, "Invalid destination front");

        int sideCount = 0;
        for (int i = 0; i < model.Groups.Count; i++)
            if (model.Groups[i].Side == side) sideCount++;
        if (sideCount >= WarRules.MaxGroupsPerSide)
            return new WarOrderResult(false, $"Battle Group cap ({WarRules.MaxGroupsPerSide}) reached");

        if (spawnApply != null)
            return spawnApply(side, template, spawnZoneId, assignFrontId, allowEmergencyBuy);

        WarGroupTemplateDef def = WarBrigadeCatalog.GetGroupTemplate(template);
        int totalUnits = WarBrigadeCatalog.GetGroupTotalUnitCount(template, side);
        int id = model.AllocateGroupId();
        string name = model.NewGroupName(side, template);
        Front assignedFront = assignFrontId != 0 ? WarOrders.FindSideFront(model, side, assignFrontId) : null;
        WarGroupMission mission = assignedFront != null
            ? (assignedFront.IsFallbackLine ? WarGroupMission.Fallback : WarGroupMission.Frontline)
            : def.DefaultMission;
        if (mission == WarGroupMission.Frontline && assignedFront == null)
            mission = WarGroupMission.Reserve;
        int slotIdx = assignedFront != null ? model.AssignStickyFrontSlot(assignedFront.Id, side, id) : -1;

        var group = new BattleGroup(
            id, side, name, template,
            frontId: assignedFront != null ? assignedFront.Id : 0,
            frontSlotIndex: slotIdx,
            targetZoneId: spawnZoneId,
            mission: mission,
            stance: WarGroupStance.Balanced,
            readiness: 1f,
            aliveCount: totalUnits,
            maxCount: totalUnits,
            x: spawnZone.X,
            z: spawnZone.Z,
            isAutoAdopted: false);
        model.UpsertGroup(group, topologyChange: assignedFront != null);
        return new WarOrderResult(true, $"Deployed {name} ({def.Label}) at {spawnZone.Name}");
    }

    /// <summary>One order for several groups. A null mission or stance leaves each group's own unchanged.</summary>
    public WarOrderResult CommandGroups(
        WarModel model, byte side, ulong actorId, bool isSingleplayer,
        int[] groupIds, WarGroupMission? mission, int targetId, WarGroupStance? stance, Action<int> onAccepted = null)
    {
        var last = new WarOrderResult(false, "Select a battle group");
        string refusal = string.Empty;
        int total = groupIds?.Length ?? 0, accepted = 0, toldId = 0;
        for (int i = 0; i < total; i++)
        {
            WarOrderResult r = CommandGroup(model, side, actorId, isSingleplayer, groupIds[i], mission, targetId, stance);
            if (r.Accepted)
            {
                accepted++;
                toldId = groupIds[i];
                onAccepted?.Invoke(toldId);
            }
            else if (refusal.Length == 0) refusal = r.CausalSentence;
            if (r.Accepted || accepted == 0) last = r;
        }
        if (accepted == 0 || total == 1) return last;
        string order = OrderText(model, model.FindGroup(toldId), mission.HasValue);
        return new WarOrderResult(true, accepted == total ? $"{total} groups: {order}" : $"{accepted} of {total} groups: {order}. {refusal}");
    }

    private static string OrderText(WarModel model, BattleGroup g, bool mission)
    {
        if (!mission) return g.Stance == WarGroupStance.HoldFire ? "hold fire" : g.Stance.ToString().ToLowerInvariant() + " stance";
        if (g.Mission is WarGroupMission.Frontline or WarGroupMission.Fallback)
            return "to " + WarGeneralAi.FormatFrontLabel(model, WarOrders.FindSideFront(model, g.Side, g.FrontId), g.FrontId);
        string place = g.Mission == WarGroupMission.Garrison ? "garrison" : "reserve";
        return model.TryGetZone(g.TargetZoneId, out Zone zone) && zone.Owner == g.Side ? $"{place} at {zone.Name}" : place;
    }

    public WarOrderResult CommandGroup(
        WarModel model,
        byte side,
        ulong actorId,
        bool isSingleplayer,
        int groupId,
        WarGroupMission? newMission,
        int targetId,
        WarGroupStance? newStance)
    {
        if (model == null || !model.HasGraph)
            return new WarOrderResult(false, "Theater not active");
        if (!CheckSeatAuthority(side, actorId, isSingleplayer, out WarOrderResult denied))
            return denied;
        if (newMission > WarGroupMission.Reserve || newStance > WarGroupStance.HoldFire)
            return new WarOrderResult(false, "Invalid battle group order");

        BattleGroup g = model.FindGroup(groupId);
        if (g == null || g.Side != side)
            return new WarOrderResult(false, "That battle group no longer exists");

        WarGroupStance stance = newStance ?? g.Stance;
        if (newMission is not WarGroupMission mission)
        {
            g.Stance = stance;
            model.MarkCountersDirty();
            return new WarOrderResult(true, $"{g.Name}: {OrderText(model, g, mission: false)}");
        }

        Front validatedFront = null;
        Zone validatedZone = null;
        switch (mission)
        {
            case WarGroupMission.Frontline:
            case WarGroupMission.Fallback:
                validatedFront = WarOrders.FindSideFront(model, side, targetId > 0 ? targetId : g.FrontId);
                if (validatedFront == null)
                    return new WarOrderResult(false, targetId > 0 ? WarOrders.NoFront(targetId) : $"Select a front for {g.Name}");
                break;

            case WarGroupMission.Garrison:
            case WarGroupMission.Reserve:
                if (targetId > 0)
                {
                    if (!model.TryGetZone(targetId, out validatedZone) || validatedZone.Owner != side)
                        return new WarOrderResult(false, validatedZone != null ? $"{validatedZone.Name} is not ours" : "Select a friendly zone");
                }
                break;
        }

        int prevFrontId = g.FrontId;
        g.Stance = stance;
        g.IsSettledHold = false;
        // Adopted groups are the staff's to merge, borrow or drop; one the player gave a place is not.
        g.IsAutoAdopted = false;

        switch (mission)
        {
            case WarGroupMission.Frontline:
            case WarGroupMission.Fallback:
                bool changedFront = g.FrontId != validatedFront.Id;
                g.FrontId = validatedFront.Id;
                g.TargetZoneId = validatedFront.HqZoneId;
                g.Mission = validatedFront.IsFallbackLine ? WarGroupMission.Fallback : targetId > 0 ? WarGroupMission.Frontline : mission;
                if (changedFront || g.FrontSlotIndex < 0)
                    g.FrontSlotIndex = model.AssignStickyFrontSlot(validatedFront.Id, side, g.Id);
                break;

            case WarGroupMission.Garrison:
            case WarGroupMission.Reserve:
                g.Mission = mission;
                g.FrontId = 0;
                g.FrontSlotIndex = -1;
                if (validatedZone != null)
                    g.TargetZoneId = validatedZone.Id;
                break;
        }

        model.SyncGroupLinksToFronts();
        if (g.FrontId != prevFrontId) model.MarkTopologyDirty();
        else model.MarkCountersDirty();
        return new WarOrderResult(true, $"{g.Name}: {OrderText(model, g, mission: true)}");
    }

    public WarOrderResult DeployBrigade(
        WarModel model,
        byte side,
        ulong actorId,
        bool isSingleplayer,
        WarBrigadeTemplate template,
        int spawnZoneId,
        int assignFrontId,
        bool allowEmergencyBuy,
        Func<byte, WarBrigadeTemplate, int, int, bool, WarOrderResult> spawnApply = null)
    {
        if (model == null || !model.HasGraph)
            return new WarOrderResult(false, "Theater not active");
        if (!CheckSeatAuthority(side, actorId, isSingleplayer, out WarOrderResult denied))
            return denied;
        if ((byte)template >= WarBrigadeCatalog.TemplateCount)
            return new WarOrderResult(false, "Unknown brigade template");
        if (!model.TryGetZone(spawnZoneId, out Zone spawnZone) || spawnZone.Owner != side)
            return new WarOrderResult(false, "Select a friendly deployment zone");
        if (assignFrontId != 0 && WarOrders.FindSideFront(model, side, assignFrontId) == null)
            return new WarOrderResult(false, "Invalid destination front");

        int sideCount = 0;
        for (int i = 0; i < model.Brigades.Count; i++)
            if (model.Brigades[i].Side == side) sideCount++;
        if (sideCount >= WarRules.MaxBrigadesPerSide)
            return new WarOrderResult(false, $"Brigade cap ({WarRules.MaxBrigadesPerSide}) reached");

        if (spawnApply != null)
            return spawnApply(side, template, spawnZoneId, assignFrontId, allowEmergencyBuy);

        WarBrigadeTemplateDef def = WarBrigadeCatalog.GetTemplate(template);
        int totalUnits = WarBrigadeCatalog.GetTotalUnitCount(template, side);
        int id = model.AllocateBrigadeId();
        string name = WarBrigadeCatalog.BuildDefaultBrigadeName(template, sideCount + 1);
        WarBrigadeMission mission = assignFrontId != 0 ? WarBrigadeMission.Frontline : def.DefaultMission;
        var brigade = new Brigade(
            id, side, name, template,
            frontId: assignFrontId,
            targetZoneId: spawnZoneId,
            targetLinkId: 0,
            mission: mission,
            stance: WarBrigadeStance.Balanced,
            readiness: 1f,
            aliveCount: totalUnits,
            maxCount: totalUnits,
            x: spawnZone.X,
            z: spawnZone.Z,
            isAutoAdopted: false);
        model.UpsertBrigade(brigade);
        return new WarOrderResult(true, $"Deployed {name} ({def.Label}) at {spawnZone.Name}");
    }

    public WarOrderResult CommandBrigade(
        WarModel model,
        byte side,
        ulong actorId,
        bool isSingleplayer,
        int brigadeId,
        WarBrigadeMission mission,
        int targetId,
        WarBrigadeStance stance,
        float microX,
        float microZ,
        int focusUnitId)
    {
        if (model == null || !model.HasGraph)
            return new WarOrderResult(false, "Theater not active");
        if (!CheckSeatAuthority(side, actorId, isSingleplayer, out WarOrderResult denied))
            return denied;
        if (mission > WarBrigadeMission.MicroOverride || stance > WarBrigadeStance.Defensive)
            return new WarOrderResult(false, "Invalid brigade order");
        if (!float.IsFinite(microX) || !float.IsFinite(microZ))
            return new WarOrderResult(false, "Invalid tactical coordinates");

        Brigade b = model.FindBrigade(brigadeId);
        if (b == null || b.Side != side)
            return new WarOrderResult(false, "Brigade not found");

        b.Stance = stance;
        b.Mission = mission;

        switch (mission)
        {
            case WarBrigadeMission.Frontline:
            case WarBrigadeMission.Fallback:
                if (targetId > 0)
                {
                    Front fr = WarOrders.FindSideFront(model, side, targetId);
                    if (fr == null) return new WarOrderResult(false, "Select a valid front");
                    b.FrontId = fr.Id;
                }
                b.HasMicroOrder = false;
                b.MicroTargetX = 0f;
                b.MicroTargetZ = 0f;
                b.FocusUnitId = 0;
                break;

            case WarBrigadeMission.Garrison:
            case WarBrigadeMission.Patrol:
            case WarBrigadeMission.FireSupport:
            case WarBrigadeMission.Reserve:
                if (targetId > 0)
                {
                    if (!model.TryGetZone(targetId, out _)) return new WarOrderResult(false, "Select a valid zone");
                    b.TargetZoneId = targetId;
                }
                b.HasMicroOrder = false;
                b.MicroTargetX = 0f;
                b.MicroTargetZ = 0f;
                b.FocusUnitId = 0;
                break;

            case WarBrigadeMission.ConvoyEscort:
                if (targetId > 0)
                {
                    if (!model.TryGetLink(targetId, out _)) return new WarOrderResult(false, "Select a valid supply link");
                    b.TargetLinkId = targetId;
                }
                b.HasMicroOrder = false;
                b.MicroTargetX = 0f;
                b.MicroTargetZ = 0f;
                b.FocusUnitId = 0;
                break;

            case WarBrigadeMission.MicroOverride:
                b.HasMicroOrder = true;
                b.MicroTargetX = microX;
                b.MicroTargetZ = microZ;
                b.FocusUnitId = focusUnitId;
                if (targetId > 0 && model.TryGetZone(targetId, out _))
                    b.TargetZoneId = targetId;
                break;
        }

        model.MarkGeometryDirty();
        return new WarOrderResult(true, $"{b.Name} ordered: {mission} ({stance})");
    }

    public WarOrderResult RejoinFront(WarModel model, byte side, ulong actorId, bool isSingleplayer, int brigadeId)
    {
        if (model == null || !model.HasGraph)
            return new WarOrderResult(false, "Theater not active");
        if (!CheckSeatAuthority(side, actorId, isSingleplayer, out WarOrderResult denied))
            return denied;

        Brigade b = model.FindBrigade(brigadeId);
        if (b == null || b.Side != side)
            return new WarOrderResult(false, "Brigade not found");

        b.HasMicroOrder = false;
        b.MicroTargetX = 0f;
        b.MicroTargetZ = 0f;
        b.FocusUnitId = 0;

        Front fr = b.FrontId > 0 ? WarOrders.FindSideFront(model, side, b.FrontId) : null;
        if (fr == null)
        {
            // Find nearest owned front.
            float bestD2 = float.MaxValue;
            for (int i = 0; i < model.Fronts.Count; i++)
            {
                Front cand = model.Fronts[i];
                if (cand.Side != side) continue;
                float d2 = model.TryGetZone(cand.HqZoneId, out Zone hq)
                    ? (hq.X - b.X) * (hq.X - b.X) + (hq.Z - b.Z) * (hq.Z - b.Z)
                    : 0f;
                if (d2 < bestD2) { bestD2 = d2; fr = cand; }
            }
        }

        if (fr != null)
        {
            b.FrontId = fr.Id;
            b.Mission = fr.IsFallbackLine ? WarBrigadeMission.Fallback : WarBrigadeMission.Frontline;
            model.MarkGeometryDirty();
            return new WarOrderResult(true, $"{b.Name} rejoined {WarGeneralAi.FormatFrontLabel(model, fr, fr.Id)}");
        }

        b.Mission = WarBrigadeMission.Reserve;
        model.MarkGeometryDirty();
        return new WarOrderResult(true, $"{b.Name} returned to reserve");
    }

    public WarOrderResult DrawFrontLine(
        WarModel model,
        byte side,
        ulong actorId,
        bool isSingleplayer,
        int frontIdOrZero,
        bool isFallback,
        WarPoint[] points)
    {
        if (model == null || !model.HasGraph)
            return new WarOrderResult(false, "Theater not active");
        if (!CheckSeatAuthority(side, actorId, isSingleplayer, out WarOrderResult denied))
            return denied;
        if (points == null || points.Length < 2 || points.Length > WarRules.MaxFrontControlPoints)
            return new WarOrderResult(false, $"Front line requires 2-{WarRules.MaxFrontControlPoints} control points");

        for (int i = 0; i < points.Length; i++)
            if (!float.IsFinite(points[i].X) || !float.IsFinite(points[i].Z))
                return new WarOrderResult(false, "Front line contains invalid coordinates");

        WarPoint[] clamped = Front.ClampControlPoints(points);
        float midX = clamped[clamped.Length / 2].X;
        float midZ = clamped[clamped.Length / 2].Z;
        int hqZoneId = FindNearestOwnedZoneId(model, side, midX, midZ);
        int[] nearbyLinks = CollectNearbyContestedLinks(model, side, clamped);

        Front target;
        if (frontIdOrZero > 0)
        {
            target = WarOrders.FindSideFront(model, side, frontIdOrZero);
            if (target == null)
                return new WarOrderResult(false, "Front not found");
            // Never flip an auto border front (ComponentId > 0) into IsPlayerDrawn — that creates duplicates on next rebuild.
            if (target.IsPlayerDrawn && target.ComponentId == 0)
            {
                target.IsFallbackLine = isFallback;
                target.ControlPoints = clamped;
                if (hqZoneId != 0) target.HqZoneId = hqZoneId;
                if (nearbyLinks.Length > 0) target.LinkIds = nearbyLinks;
                if (isFallback) target.Posture = WarPosture.FallBack;
                model.UpsertPlayerFront(target);
                return new WarOrderResult(true, isFallback ? $"Updated fallback line #{target.Id}" : $"Updated front line #{target.Id}");
            }
        }

        int id = model.AllocateFrontId();
        var directive = new WarDirective
        {
            Intent = isFallback ? WarIntent.Withdraw : WarIntent.Hold,
            Priority = WarPriority.Normal,
            Support = WarSupport.Auto,
        };
        target = new Front(
            id,
            side,
            componentId: 0,
            linkIds: nearbyLinks,
            regimentIds: Array.Empty<int>(),
            posture: isFallback ? WarPosture.FallBack : WarPosture.Hold,
            commanderId: 0,
            hqZoneId: hqZoneId,
            aggressiveness: WarAggressiveness.Balanced,
            planSentence: isFallback ? "FALLBACK LINE" : "HOLD",
            commanderName: string.Empty,
            commanderTrait: WarCommanderTrait.None,
            hqAlive: true,
            frozenUntilGameTime: 0f,
            isPlayerDrawn: true,
            isFallbackLine: isFallback,
            controlPoints: clamped,
            assignedGeneralId: 0,
            entrenchAvg01: 0f,
            executePlan: !isFallback)
        { Directive = directive };
        model.UpsertPlayerFront(target);
        return new WarOrderResult(true, isFallback ? $"Fallback line #{id} drawn ({clamped.Length} pts)" : $"Front line #{id} drawn ({clamped.Length} pts)");
    }

    public WarOrderResult DeleteFrontLine(WarModel model, byte side, ulong actorId, bool isSingleplayer, int frontId, WarGeneralAi ai = null)
    {
        if (model == null || !model.HasGraph)
            return new WarOrderResult(false, "Theater not active");
        if (!CheckSeatAuthority(side, actorId, isSingleplayer, out WarOrderResult denied))
            return denied;

        Front fr = WarOrders.FindSideFront(model, side, frontId);
        if (fr == null)
            return new WarOrderResult(false, "Front not found");
        if (!fr.IsPlayerDrawn)
            return new WarOrderResult(false, "Only a line you drew can be deleted");

        if (fr.AssignedGeneralId > 0)
            WarTheaterRules.AssignGeneral(model, side, fr.AssignedGeneralId, WarGeneralAttachmentKind.Unassigned, 0, instant: true);

        Offensive active = WarOrders.ActiveOperation(model, fr);
        if (active != null)
        {
            if (ai != null) ai.CancelOperation(model, active);
            else model.RemoveOffensive(active.Id);
        }

        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (g.Side == side && g.FrontId == frontId)
            {
                g.FrontId = 0;
                g.FrontSlotIndex = -1;
                g.Mission = WarGroupMission.Reserve;
                g.IsSettledHold = false;
            }
        }

        for (int i = 0; i < model.Brigades.Count; i++)
        {
            Brigade b = model.Brigades[i];
            if (b.Side == side && b.FrontId == frontId)
            {
                b.FrontId = 0;
                if (!b.HasMicroOrder) b.Mission = WarBrigadeMission.Reserve;
            }
        }

        for (int i = 0; i < model.Regiments.Count; i++)
        {
            Regiment r = model.Regiments[i];
            if (r.Side == side && r.FrontId == frontId)
            {
                r.FrontId = 0;
                if (r.TargetFrontId == frontId) r.TargetFrontId = 0;
            }
        }

        model.RemovePlayerFront(frontId);
        return new WarOrderResult(true, $"Deleted drawn front #{frontId}");
    }

    public WarOrderResult AssignGeneral(
        WarModel model,
        byte side,
        ulong actorId,
        bool isSingleplayer,
        int generalId,
        WarGeneralAttachmentKind kind,
        int targetId,
        bool requiresAirTransit = false)
    {
        if (model == null || !model.HasGraph)
            return new WarOrderResult(false, "Theater not active");
        if (!CheckSeatAuthority(side, actorId, isSingleplayer, out WarOrderResult denied))
            return denied;
        return WarTheaterRules.AssignGeneral(model, side, generalId, kind, targetId, requiresAirTransit, instant: false);
    }

    public WarOrderResult FortifyZone(
        WarModel model,
        byte side,
        ulong actorId,
        bool isSingleplayer,
        int zoneId,
        Func<byte, int, WarOrderResult> apply = null)
    {
        if (model == null || !model.HasGraph)
            return new WarOrderResult(false, "Theater not active");
        if (!CheckSeatAuthority(side, actorId, isSingleplayer, out WarOrderResult denied))
            return denied;
        if (!model.TryGetZone(zoneId, out Zone z) || z.Owner != side)
            return new WarOrderResult(false, "Select an owned zone to fortify");

        if (apply != null)
            return apply(side, zoneId);

        string src = "fortify:zone:" + z.Id;
        model.RemoveEffectsBySource(src);
        model.AddOrUpdateEffect(new Effect(
            model.AllocateEffectId(),
            src,
            WarEffectTargetKind.Zone,
            z.Id,
            "defense",
            WarEffectOp.Multiply,
            1.20f,
            model.GameTime + 300f,
            $"Fortified {z.Name}"));
        return new WarOrderResult(true, $"Fortifying {z.Name} (+20% defense)");
    }

    private static int FindNearestOwnedZoneId(WarModel model, byte side, float x, float z)
    {
        int bestId = 0;
        float bestD2 = float.MaxValue;
        for (int i = 0; i < model.Zones.Count; i++)
        {
            Zone zn = model.Zones[i];
            if (zn.Owner != side) continue;
            float dx = zn.X - x;
            float dz = zn.Z - z;
            float d2 = dx * dx + dz * dz;
            if (d2 < bestD2) { bestD2 = d2; bestId = zn.Id; }
        }
        return bestId;
    }

    private static int[] CollectNearbyContestedLinks(WarModel model, byte side, WarPoint[] pts)
    {
        var result = new List<int>(8);
        const float maxDistSq = 12000f * 12000f;
        for (int i = 0; i < model.Links.Count; i++)
        {
            Link l = model.Links[i];
            if (!model.TryGetZone(l.ZoneA, out Zone za) || !model.TryGetZone(l.ZoneB, out Zone zb)) continue;
            if (za.Owner == zb.Owner || (za.Owner != side && zb.Owner != side)) continue;
            float mx = (za.X + zb.X) * 0.5f;
            float mz = (za.Z + zb.Z) * 0.5f;
            for (int p = 0; p < pts.Length; p++)
            {
                float dx = pts[p].X - mx;
                float dz = pts[p].Z - mz;
                if (dx * dx + dz * dz <= maxDistSq)
                {
                    result.Add(l.Id);
                    break;
                }
            }
        }
        return result.Count > 0 ? result.ToArray() : Array.Empty<int>();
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
        c.ExpiresAt = MathF.Max(c.ExpiresAt, model.GameTime + WarTheaterRules.AcceptedContractSeconds);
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
