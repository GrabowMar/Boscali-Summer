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
        if (order.Aggressiveness > WarAggressiveness.Rush) return Invalid(order, "Unknown tempo");
        if (!model.TryGetZone(order.ZoneId, out Zone town))
            return Invalid(order, order.ZoneId > 0 ? "That objective does not exist" : "Select an objective first");
        return order.Verb switch
        {
            WarVerbKind.Directive => PreviewDirective(model, ai, order, town),
            WarVerbKind.Aggressiveness => PreviewAggressiveness(ai, order, town),
            _ => Invalid(order, "Unknown order"),
        };
    }

    private static WarOrderPreview PreviewDirective(WarModel model, WarGeneralAi ai, WarOrder order, Zone town)
    {
        WarDirective plan = order.Directive;
        bool ours = town.Owner == order.Side;
        if (!plan.IsValid) return Invalid(order, "Unknown order");
        if (plan.Intent == WarIntent.Secure && ours) return Invalid(order, $"{town.Name} is already ours");
        if (plan.Intent == WarIntent.Withdraw && !ours) return Invalid(order, $"{town.Name} is not ours");

        int[] path = Array.Empty<int>();
        float odds = 0f, eta = 0f;
        string line = plan.Intent switch
        {
            WarIntent.Hold => ours ? $"Hold {town.Name} and keep its groups there" : $"Leave {town.Name} alone",
            WarIntent.Withdraw => $"Give up {town.Name} and pull its groups back",
            _ => ours ? $"Staff decides how to hold {town.Name}" : $"Staff decides whether to attack {town.Name}",
        };
        if (plan.Intent == WarIntent.Secure)
        {
            path = BuildPathToZone(model, order.Side, town.Id, plan.AirAssault);
            if (path.Length == 0)
                return Invalid(order, !plan.AirAssault && BuildPathToZone(model, order.Side, town.Id, byAir: true).Length > 0
                    ? $"{town.Name} is across the water. Order an air assault"
                    : $"{town.Name} is out of reach. An attack goes {WarRules.MaxPathZones} towns deep");
            model.TryGetZone(path[0], out Zone first);
            var wish = new WarObjective(order.Side, town.Id) { Directive = plan, Aggressiveness = order.Aggressiveness };
            Offensive active = OperationAt(model, order.Side, first.Id);
            eta = BuildUp(ai, order.Aggressiveness);
            if (active != null && active.IsAirAssault == plan.AirAssault) eta = active.Phase == WarOffensivePhase.BuildUp ? eta * (1f - active.Progress) : 0f;
            line = $"{(plan.AirAssault ? "Air assault" : "Secure")} {town.Name}, then hold";
            if (!plan.AirAssault)
            {
                odds = ai?.OddsOf(model, wish, first) ?? 0f;
                string firstLeg = first.Id == town.Id ? string.Empty : $" at {first.Name}";
                line += odds > 0f ? $" · {MathF.Min(odds, 9.9f):0.0}x{firstLeg}" : $" · no battle group in reach{firstLeg}";
            }
            line += " · " + LaunchStatus(model, model.FindObjective(order.Side, town.Id) ?? wish, active, eta);
        }
        else if (!plan.AllowsOffensive && !ours && OperationAt(model, order.Side, town.Id) != null)
            line += " · ends current operation";
        if (plan.Priority == WarPriority.Main)
            for (int i = 0; i < model.Objectives.Count; i++)
            {
                WarObjective other = model.Objectives[i];
                if (other.Side == order.Side && other.ZoneId != town.Id && other.Directive.Priority == WarPriority.Main &&
                    model.TryGetZone(other.ZoneId, out Zone before)) line += $" · replaces {before.Name} as main effort";
            }
        return new WarOrderPreview(true, order.Verb, town.Id, plan, order.Aggressiveness, odds, eta, line, path);
    }

    private static WarOrderPreview PreviewAggressiveness(WarGeneralAi ai, WarOrder order, Zone town) =>
        town.Owner == order.Side
            ? Invalid(order, $"{town.Name} is ours. Tempo is for attacks")
            : new WarOrderPreview(true, order.Verb, town.Id, default, order.Aggressiveness, 0f, BuildUp(ai, order.Aggressiveness),
                order.Aggressiveness + " · " + TempoEffect(order.Aggressiveness));

    private static float BuildUp(WarGeneralAi ai, WarAggressiveness tempo) =>
        ai?.BuildUpDurationFor(tempo) ?? WarGeneralAi.DefaultBuildUpDurationS;

    /// <summary>The attack of a side that is after a town now, or has it as its goal.</summary>
    internal static Offensive OperationAt(WarModel model, byte side, int zoneId)
    {
        for (int i = 0; i < model.Offensives.Count; i++)
        {
            Offensive op = model.Offensives[i];
            if (op.Side == side && (op.GoalZoneId == zoneId || WarGeneralAi.GetCurrentTargetZoneId(model, op) == zoneId)) return op;
        }
        return null;
    }

    /// <summary>Whether an attack on this town gathers or fights now, not one that rests or is still on its way there.</summary>
    internal static bool IsUnderWay(WarModel model, byte side, int zoneId) =>
        OperationAt(model, side, zoneId) is { Phase: WarOffensivePhase.BuildUp or WarOffensivePhase.Attack } off &&
        WarGeneralAi.GetCurrentTargetZoneId(model, off) == zoneId;

    private static string LaunchStatus(WarModel model, WarObjective order, Offensive active, float buildup)
    {
        string block = LaunchBlock(model, order, active);
        if (block.Length > 0) return block;
        string cost = active != null ? "funded"
            : WarGeneralAi.HasCapacity(model, order.Side) ? $"{WarSupplyLogic.OffensiveLaunchCost:0} pool"
            : "replaces a staff attack";
        return buildup > 0f ? $"{cost} · at least {WarGeneralAi.FormatEta(buildup)} to build up" : cost;
    }

    /// <summary>What keeps an attack from starting, however many groups there are for it; empty = nothing.</summary>
    internal static string LaunchBlock(WarModel model, WarObjective order, Offensive active)
    {
        if (WarTheaterRules.IsFrozen(model, order)) return WarAttackText.CommanderLost;
        if (active != null) return active.Phase > WarOffensivePhase.Attack ? WarAttackText.Regrouping : string.Empty;
        if (!WarGeneralAi.HasCapacity(model, order.Side))
            return WarGeneralAi.StaffAttackInWaiting(model, order.Side) == null ? WarAttackText.NoSlot : string.Empty;
        return model.TryGetPool(order.Side, out Pool pool) && pool.Balance < WarSupplyLogic.OffensiveLaunchCost ? WarAttackText.NoPool : string.Empty;
    }

    internal static string TempoEffect(WarAggressiveness tempo) => tempo switch
    {
        WarAggressiveness.Careful => "longer buildup, waits for favorable odds",
        WarAggressiveness.Rush => "shorter buildup, accepts lower readiness",
        _ => "standard buildup and readiness",
    };

    /// <summary>
    /// The towns an attack has to take on the way to a goal, the goal last; empty when that is ours or out of reach. It
    /// goes by road and around the towns that shall be left alone; an air assault flies straight to its goal.
    /// </summary>
    internal static int[] BuildPathToZone(WarModel model, byte side, int goalId, bool byAir = false)
    {
        if (!model.TryGetZone(goalId, out Zone goal) || goal.Owner == side) return Array.Empty<int>();
        // Backwards from the goal, to the first town that has one of ours next to it.
        var towards = new Dictionary<int, int>(16) { [goalId] = 0 };
        var queue = new Queue<(Zone Town, int Depth)>(16);
        queue.Enqueue((goal, 1));
        while (queue.Count > 0)
        {
            (Zone town, int depth) = queue.Dequeue();
            for (int i = 0; i < town.LinkIds.Length; i++)
            {
                if (!TryFollow(model, town, i, byAir, out Zone next) || next.Owner != side) continue;
                if (byAir) return new[] { goalId };
                var path = new int[depth];
                for (int k = 0, id = town.Id; k < depth; k++, id = towards[id]) path[k] = id;
                return path;
            }
            for (int i = 0; depth < WarRules.MaxPathZones && i < town.LinkIds.Length; i++)
                if (TryFollow(model, town, i, byAir, out Zone next) &&
                    model.FindObjective(side, next.Id) is not { Directive: { Intent: WarIntent.Hold } } && towards.TryAdd(next.Id, town.Id))
                    queue.Enqueue((next, depth + 1));
        }
        return Array.Empty<int>();
    }

    private static bool TryFollow(WarModel model, Zone town, int link, bool byAir, out Zone next)
    {
        next = null;
        return model.TryGetLink(town.LinkIds[link], out Link road) && (byAir || !road.IsSeaOrAirFallback) &&
            model.TryGetZone(road.ZoneA == town.Id ? road.ZoneB : road.ZoneA, out next);
    }

    private static WarOrderPreview Invalid(WarOrder order, string reason) =>
        new(false, order.Verb, order.ZoneId, order.Directive, order.Aggressiveness, 0f, 0f, reason);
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
        return new WarOrderResult(true, "Command seat taken · the staff handles every town you give no order for");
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
        // A refused order does not take the seat from the staff.
        if (!preview.Valid && isSingleplayer) return new WarOrderResult(false, preview.SummaryLine);
        if (!EnsureSeatAuthority(order.Side, actorId, isSingleplayer, ai, out WarOrderResult denied)) return denied;
        if (!preview.Valid) return new WarOrderResult(false, preview.SummaryLine);
        if (ai == null) return new WarOrderResult(false, "Staff unavailable");
        return order.Verb == WarVerbKind.Directive ? ApplyDirective(model, ai, order, preview) : ApplyAggressiveness(model, ai, order);
    }

    private static WarOrderResult ApplyDirective(WarModel model, WarGeneralAi ai, WarOrder order, WarOrderPreview preview)
    {
        byte side = order.Side;
        WarDirective plan = order.Directive;
        model.TryGetZone(order.ZoneId, out Zone town);
        bool ours = town.Owner == side, attack = plan.Intent == WarIntent.Secure;
        WarObjective objective = model.RequireObjective(side, town.Id);
        WarPriority before = objective.Directive.Priority;
        Offensive active = WarOrders.OperationAt(model, side, town.Id);

        if (plan.Priority == WarPriority.Main)
            for (int i = 0; i < model.Objectives.Count; i++)
            {
                WarObjective other = model.Objectives[i];
                if (other.Side != side || other == objective || other.Directive.Priority != WarPriority.Main) continue;
                WarDirective demoted = other.Directive;
                demoted.Priority = WarPriority.Normal;
                other.Directive = demoted;
            }
        objective.Directive = plan;
        ai.ChangeTempo(objective, active, ours ? WarAggressiveness.Balanced : order.Aggressiveness);
        model.RefreshObjectives();

        // Groups sent along are there before the attack counts its strength.
        int sent = 0, toSend = ours || attack ? order.GroupIds?.Length ?? 0 : 0;
        for (int i = 0; i < toSend; i++)
        {
            BattleGroup g = model.FindGroup(order.GroupIds[i]);
            if (g == null || g.Side != side) continue;
            GiveTask(model, ai, g, WarGroupMission.Objective, attack ? preview.PathZoneIds[0] : town.Id);
            sent++;
        }

        if (!plan.AllowsOffensive && active != null) ai.CancelOperation(model, active);
        else if (attack) ai.RequestAttack(model, objective, preview.PathZoneIds);
        ai.RequestReview(side);

        string answer = town.Name;
        if (plan.Priority != before)
            answer += plan.Priority == WarPriority.Main ? " · MAIN EFFORT" : before == WarPriority.Main ? " · MAIN EFFORT OFF" : string.Empty;
        if (toSend > 0)
            answer += (sent == toSend ? $" · {sent} GROUP" : $" · {sent} OF {toSend} GROUP") + (toSend == 1 ? string.Empty : "S");
        answer += plan.Intent switch
        {
            WarIntent.Secure => plan.AirAssault ? " · AIR ASSAULT" : " · ATTACK",
            WarIntent.Hold => ours ? " · HOLD" : " · LEFT ALONE",
            WarIntent.Withdraw => " · WITHDRAW",
            _ => " · AUTO",
        };
        objective.PlanSentence = ai.Describe(model, objective);
        if (attack) answer += " · " + objective.PlanSentence;
        model.MarkTopologyDirty();
        return new WarOrderResult(true, answer);
    }

    private static WarOrderResult ApplyAggressiveness(WarModel model, WarGeneralAi ai, WarOrder order)
    {
        model.TryGetZone(order.ZoneId, out Zone town);
        ai.ChangeTempo(model.RequireObjective(order.Side, town.Id), WarOrders.OperationAt(model, order.Side, town.Id), order.Aggressiveness);
        model.RefreshObjectives();
        model.MarkTopologyDirty();
        return new WarOrderResult(true, $"{town.Name}: {order.Aggressiveness} · {WarOrders.TempoEffect(order.Aggressiveness)}");
    }

    /// <summary>From now on the group is the player's: the staff neither borrows it nor calls it back.</summary>
    private static void GiveTask(WarModel model, WarGeneralAi ai, BattleGroup g, WarGroupMission mission, int zoneId)
    {
        g.IsAutoAdopted = false;
        ai?.Release(g);
        model.Assign(g, mission, zoneId);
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
        int objectiveZoneId,
        bool allowEmergencyBuy,
        Func<byte, WarGroupTemplate, int, int, bool, WarOrderResult> spawnApply = null)
    {
        if (model == null || !model.HasGraph)
            return new WarOrderResult(false, "Theater not active");
        if (!CheckSeatAuthority(side, actorId, isSingleplayer, out WarOrderResult denied))
            return denied;
        if ((byte)template >= WarGroupCatalog.GroupTemplateCount)
            return new WarOrderResult(false, "Unknown battle group template");
        if (!model.TryGetZone(spawnZoneId, out Zone spawnZone) || spawnZone.Owner != side)
            return new WarOrderResult(false, "Select a friendly deployment zone");
        if (objectiveZoneId != 0 && (!model.TryGetZone(objectiveZoneId, out Zone post) || post.Owner != side))
            return new WarOrderResult(false, "A new group starts in a town of ours");

        int sideCount = 0;
        for (int i = 0; i < model.Groups.Count; i++)
            if (model.Groups[i].Side == side) sideCount++;
        if (sideCount >= WarRules.MaxGroupsPerSide)
            return new WarOrderResult(false, $"Battle Group cap ({WarRules.MaxGroupsPerSide}) reached");

        if (spawnApply != null)
            return spawnApply(side, template, spawnZoneId, objectiveZoneId, allowEmergencyBuy);

        WarGroupTemplateDef def = WarGroupCatalog.GetGroupTemplate(template);
        int totalUnits = WarGroupCatalog.GetGroupTotalUnitCount(template, side);
        string name = model.NewGroupName(side, template);
        var group = new BattleGroup(
            model.AllocateGroupId(), side, name, template,
            targetZoneId: objectiveZoneId != 0 ? objectiveZoneId : spawnZoneId,
            mission: objectiveZoneId != 0 ? WarGroupMission.Objective
                : def.DefaultMission == WarGroupMission.Objective ? WarGroupMission.Reserve : def.DefaultMission,
            stance: WarGroupStance.Balanced,
            readiness: 1f,
            aliveCount: totalUnits,
            maxCount: totalUnits,
            x: spawnZone.X,
            z: spawnZone.Z,
            isAutoAdopted: false);
        model.UpsertGroup(group, topologyChange: objectiveZoneId != 0);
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
        model.TryGetZone(g.TargetZoneId, out Zone town);
        return g.Mission switch
        {
            WarGroupMission.Garrison => $"garrison at {town.Name}",
            WarGroupMission.Reserve => $"reserve at {town.Name}",
            _ => $"hold {town.Name}",
        };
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
        if (newMission is not (null or WarGroupMission.Objective or WarGroupMission.Garrison or WarGroupMission.Reserve) || newStance > WarGroupStance.HoldFire)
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

        Zone town = null;
        if (targetId > 0 && !model.TryGetZone(targetId, out town)) return new WarOrderResult(false, "That town does not exist");
        if (town != null && town.Owner != side) return new WarOrderResult(false, $"{town.Name} is not ours. Order an attack on it");
        town ??= model.HomeOf(g);
        if (town == null) return new WarOrderResult(false, "No town of ours is left");
        g.Stance = stance;
        GiveTask(model, boundAi, g, mission, town.Id);
        model.MarkCountersDirty();
        return new WarOrderResult(true, $"{g.Name}: {OrderText(model, g, mission: true)}");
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
