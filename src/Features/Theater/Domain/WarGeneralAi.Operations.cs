using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain;

/// <summary>Attacks: which town can be won and with whom, when it may start, and when it is over.</summary>
internal sealed partial class WarGeneralAi
{
    private const float TownM = 3000f;
    private const float LookStepM = 4000f;
    private const float GatherAgainS = 15f;
    private const float FeedEveryS = 30f;
    private const float NoSupplyS = 60f;
    private const float MaxWaitS = 900f;
    // The steerer says how far a group has to go up to 3 s after it got its order.
    private const float OrderReadS = 5f;
    private const float InContactM = 2000f;

    /// <summary>What the general keeps in mind about an operation besides what its offensive shows everyone.</summary>
    private sealed class Operation
    {
        /// <summary>The town it is after now; the next one on the path is a decision of its own.</summary>
        public int TargetId;
        /// <summary>It goes for a town that a player named, and ends there.</summary>
        public bool Ordered;
        /// <summary>Time in the phase, not counting halts, and how long that may be.</summary>
        public float PhaseS, LimitS;
        /// <summary>Time the side has looked for this attack or stood ready for it: the longer, the less it asks for.</summary>
        public float WaitedS;
        public float LowOddsS, NoSupplyS;
        public float FirstStrength;
        public float NextCallAt;
    }

    /// <summary>The groups that attack for an operation, as they stand now.</summary>
    private struct Attackers
    {
        public int Count;
        /// <summary>What is counted on, what of it is in place, and what else is on its way.</summary>
        public float Strength, InPlace, Coming;
        public float Readiness, FarthestM;
    }

    private readonly Dictionary<int, Operation> operations = new Dictionary<int, Operation>(8);
    private readonly Dictionary<(byte Side, int ZoneId), float> failedAt = new Dictionary<(byte Side, int ZoneId), float>(16);

    // The force the last Gather put together.
    private readonly List<BattleGroup> force = new List<BattleGroup>(16);
    private readonly List<(BattleGroup Group, Approach From, float Metres)> spare = new List<(BattleGroup Group, Approach From, float Metres)>(16);
    // The enemies an attack has to get past, each place once.
    private readonly List<(float X, float Z, float Power)> ahead = new List<(float X, float Z, float Power)>(8);
    private float forceStrength, forceMetres, forceOdds;
    // By objective: why the last look at an ordered attack did not start it.
    private readonly Dictionary<int, string> heldBack = new Dictionary<int, string>(8);

    /// <summary>A seated player named the town: the attack goes in whatever the odds, and only the player calls it off.</summary>
    private bool IsOrdered(WarObjective order) => IsPlayerSeated(order.Side) && order.Directive.Intent == WarIntent.Secure;

    /// <summary>Whose orders an attack follows: those about its goal when a player named that, else those about the town it is after now.</summary>
    private static WarObjective OrderOf(WarModel model, Offensive off) =>
        model.FindObjective(off.Side, off.GoalZoneId) is { Directive: { Intent: WarIntent.Secure } } goal
            ? goal : model.FindObjective(off.Side, GetCurrentTargetZoneId(model, off));

    // ---- Choice --------------------------------------------------------------------------------------------------

    private bool HasRoomForAttack(WarModel model, byte side)
    {
        if (IsPlayerSeated(side)) return HasCapacity(model, side);
        CountGroups(model, side);
        return CountSideOffensives(model, side) < WarAttackRules.AttacksAtATime(fighting, model.SideStat(side, "max_offensives"));
    }

    /// <summary>
    /// The best attack a side can win now. While none has the odds it settles on a goal, sends its spare groups there,
    /// and asks for a little less every minute.
    /// </summary>
    private bool TryPickBestPlan(WarModel model, byte side, SidePlannerState st, out WarObjective best, out int[] path)
    {
        best = null;
        path = null;
        float bestScore = float.NegativeInfinity, bestWish = 0f;
        int goalId = 0;
        SurveyApproaches(model, side);
        for (int i = 0; i < model.Objectives.Count; i++)
        {
            WarObjective o = model.Objectives[i];
            WarDirective plan = o.Directive;
            if (o.Side != side || o.Task != WarObjectiveTask.Seize || !plan.AllowsOffensive || WarTheaterRules.IsFrozen(model, o) ||
                WarOrders.OperationAt(model, side, o.ZoneId) != null || !model.TryGetZone(o.ZoneId, out Zone town)) continue;
            float priority = (1 - plan.PriorityRank) * 20f;
            if (plan.Intent == WarIntent.Secure)
            {
                // A town that was named outranks whatever the staff thinks of, and nothing takes its place.
                int[] route = WarOrders.BuildPathToZone(model, side, o.ZoneId, plan.AirAssault);
                if (route.Length == 0 || !model.TryGetZone(route[0], out Zone first) || TakeUp(model, o, first, route) ||
                    150f + priority <= bestScore || !CanMount(model, o, first, st)) continue;
                (best, bestScore, path) = (o, 150f + priority, route);
                continue;
            }
            float prospect = Prospect(model, o, town);
            if (prospect <= 0f) continue;
            float score = priority + WorthOf(model, side, town) * prospect;
            float wish = o.ZoneId == st.GoalZoneId ? 1.2f * score : score;
            if (wish > bestWish) (bestWish, goalId) = (wish, o.ZoneId);
            if (score <= bestScore || !IsStrongEnough(model, o, st)) continue;
            (best, bestScore, path) = (o, score, new[] { o.ZoneId });
        }
        st.GoalZoneId = best == null ? goalId : 0;
        return best != null;
    }

    /// <summary>The odds of an attack with everyone who would go along, for the preview of an order; 0 = there is nobody.</summary>
    internal float OddsOf(WarModel model, WarObjective order, Zone target)
    {
        SurveyApproaches(model, order.Side);
        Gather(model, order, target, 0);
        return forceOdds;
    }

    /// <summary>An attack that is on its way to the first town of an order goes on for the order; true when there is one, also while it regroups.</summary>
    private bool TakeUp(WarModel model, WarObjective order, Zone first, int[] path)
    {
        if (WarOrders.OperationAt(model, order.Side, first.Id) is not { } off) return false;
        if (off.Phase <= WarOffensivePhase.Attack && off.IsAirAssault == order.Directive.AirAssault) off.PathZoneIds = path;
        return true;
    }

    /// <summary>Whether the attack an order asks for can start now, and why not. An air assault a player ordered brings its own troops.</summary>
    private bool CanMount(WarModel model, WarObjective order, Zone target, SidePlannerState st)
    {
        heldBack.Remove(order.Key);
        bool ordered = IsOrdered(order);
        if (ordered && order.Directive.AirAssault) return true;
        Gather(model, order, target, 0);
        if (force.Count > 0 && (ordered || (Prospect(model, order, target) > 0f && IsStrongEnough(model, order, st)))) return true;
        heldBack[order.Key] = force.Count == 0 ? WarAttackText.NoGroup
            : WarSupplyLogic.GetAttackSupply(model, order.Side, target.Id) < WarSupplyLogic.StallSupplyThreshold ? WarAttackText.LowSupply
            : WarAttackText.Describe(WarOffensivePhase.BuildUp, WarAttackWait.Odds, 0f);
        return false;
    }

    /// <summary>Whether the force gathered last has the odds the side asks for by now.</summary>
    private bool IsStrongEnough(WarModel model, WarObjective order, SidePlannerState st) =>
        forceOdds >= WarAttackRules.NeededOdds(order.Aggressiveness, model.GameTime - st.LooksSince);

    /// <summary>What the worth of a town counts for when we attack it now, 0-1: the odds, the way there, and how it went last time.</summary>
    private float Prospect(WarModel model, WarObjective order, Zone target)
    {
        float worth = Remembered(model, order.Side, target);
        if (worth <= 0f || WarSupplyLogic.GetAttackSupply(model, order.Side, target.Id) < WarSupplyLogic.StallSupplyThreshold) return 0f;
        Gather(model, order, target, 0);
        return force.Count == 0 ? 0f : worth * WarAttackRules.Chance(forceOdds) * WarAttackRules.Nearness(forceMetres / force.Count) *
            WarAttackRules.Jitter(order.Side, target.Id, model.GameTime);
    }

    private float Remembered(WarModel model, byte side, Zone target) =>
        failedAt.TryGetValue((side, target.Id), out float at) ? WarAttackRules.Memory(model.GameTime - at) : 1f;

    /// <summary>
    /// Puts a force together against a town: the groups on the roads into it, then the nearest ones that can be
    /// spared until it is strong enough. Nobody is ordered yet.
    /// </summary>
    private void Gather(WarModel model, WarObjective order, Zone target, int operationId)
    {
        byte side = order.Side;
        bool ordered = IsOrdered(order);
        force.Clear();
        spare.Clear();
        ahead.Clear();
        forceStrength = forceMetres = forceOdds = 0f;
        int ways = 0;
        for (int i = 0; i < approaches.Count; i++)
        {
            Approach way = approaches[i];
            way.Lent = 0f;
            way.LentGroups = 0;
            if (way.Theirs != target) continue;
            LookAhead(side, target, way.HoldX, way.HoldZ);
            ways++;
        }
        if (ways == 0) return;

        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (g.Side != side || !CanFight(g)) continue;
            GroupRecord rec = RecordOf(g);
            bool member = (g.Mission == WarGroupMission.Objective && g.TargetZoneId == target.Id) || (operationId != 0 && rec.AttackId == operationId);
            WayInto(g, target, out float metres);
            if (!Free(g))
            {
                if (member) Join(g, metres);
                continue;
            }
            if ((rec.Worn && !ordered) || (operationId != 0 && rec.LeftAttack == operationId)) continue;
            if (g.TargetZoneId == target.Id || (member && metres <= WarAttackRules.MaxMarchM))
            {
                Join(g, metres);
                continue;
            }
            if (metres > WarAttackRules.MaxMarchM || IsInAttack(model, g)) continue;
            Approach from = ApproachOf(g);
            // A player who orders an attack means everyone in the towns next to it who has no enemy to face.
            if (from != null && (ordered ? !from.Pressed && LeadsFrom(from.Ours, target) : from.Theirs == target && !from.Keeps)) Join(g, metres);
            else if (metres <= WarAttackRules.ReachM && order.Directive.Priority != WarPriority.Economy &&
                g.Readiness >= WarAttackRules.NeededReadiness(order.Aggressiveness) &&
                (g.Mission == WarGroupMission.Reserve || (from != null && MayLend(model, from, g)))) spare.Add((g, from, metres));
        }

        float perStrength = Odds(model, side, target, 1f);
        float enough = WarAttackRules.MassOdds / perStrength;
        int reserves = ordered ? int.MaxValue : resting - WarAttackRules.ReserveOf(fighting);
        while (forceStrength < enough && spare.Count > 0)
        {
            int pick = 0;
            for (int i = 1; i < spare.Count; i++)
                if (spare[i].Metres < spare[pick].Metres ||
                    (spare[i].Metres == spare[pick].Metres && spare[i].Group.Id < spare[pick].Group.Id)) pick = i;
            (BattleGroup g, Approach from, float metres) = spare[pick];
            spare.RemoveAt(pick);
            if (from == null)
            {
                if (--reserves < 0) continue;
            }
            else
            {
                // Nobody leaves a road the enemy would come in by.
                float lent = from.Lent + WarAttackRules.Strength(g);
                if (from.Own - lent < WarAttackRules.HoldingOdds * from.Enemy) continue;
                from.Lent = lent;
                from.LentGroups++;
            }
            Join(g, metres);
        }
        forceOdds = forceStrength * perStrength;
    }

    private void Join(BattleGroup group, float metres)
    {
        force.Add(group);
        forceStrength += WarAttackRules.Strength(group);
        forceMetres += metres;
    }

    /// <summary>A quiet road lends its groups to an attack elsewhere. One on its way there arrives first, and one in contact cannot just drive off.</summary>
    private bool MayLend(WarModel model, Approach way, BattleGroup g) =>
        !way.Busy && !way.Pressed && !way.Keeps && g.Activity == WarGroupActivity.Hold && IsInPlace(model, g) &&
        model.GameTime - RecordOf(g).MovedAt >= StayS;

    private bool LeadsFrom(Zone ours, Zone target)
    {
        for (int i = 0; i < approaches.Count; i++)
            if (approaches[i].Ours == ours && approaches[i].Theirs == target) return true;
        return false;
    }

    /// <summary>The way a group takes into a town: the one it is on, or else the nearest; null = there is none.</summary>
    private Approach WayInto(BattleGroup g, Zone target, out float metres)
    {
        Approach best = null;
        metres = float.PositiveInfinity;
        for (int i = 0; i < approaches.Count; i++)
        {
            Approach way = approaches[i];
            if (way.Theirs != target) continue;
            float distance = Distance(g.X, g.Z, way.StartX, way.StartZ);
            if (way.Road.Id != g.RoadId && distance >= metres) continue;
            best = way;
            metres = distance;
            if (way.Road.Id == g.RoadId) break;
        }
        return best;
    }

    /// <summary>Notes the strongest enemy known to stand between a place and a town. Those who come the same way meet the same enemy.</summary>
    private void LookAhead(byte side, Zone target, float fromX, float fromZ)
    {
        float way = Distance(fromX, fromZ, target.X, target.Z);
        (float X, float Z, float Power) worst = default;
        for (float at = LookStepM; at < way + 0.5f * LookStepM; at += LookStepM)
        {
            float x = target.X + (fromX - target.X) * at / way, z = target.Z + (fromZ - target.Z) * at / way;
            float power = KnownEnemyNear(side, x, z);
            if (power > worst.Power) worst = (x, z, power);
        }
        if (worst.Power <= 0f) return;
        for (int i = 0; i < ahead.Count; i++)
        {
            if (Distance(ahead[i].X, ahead[i].Z, worst.X, worst.Z) > LookStepM) continue;
            if (worst.Power > ahead[i].Power) ahead[i] = worst;
            return;
        }
        ahead.Add(worst);
    }

    /// <summary>Strength against the enemy that is known, or must be assumed, to stand in a town or on the ways there.</summary>
    private float Odds(WarModel model, byte side, Zone target, float strength)
    {
        EvaluateTargetCombatModifiers(model, target.Id, out float attack, out float defence);
        float town = KnownEnemyPower != null ? KnownEnemyPower(side, target.X, target.Z, TownM) : float.NaN, field = 0f;
        for (int i = 0; i < ahead.Count; i++) field += ahead[i].Power;
        float enemy = MathF.Max(field, float.IsNaN(town) ? WarAttackRules.DefendersOf(target) : town);
        return strength * attack / MathF.Max(0.5f, enemy * defence);
    }

    // ---- Phases --------------------------------------------------------------------------------------------------

    /// <summary>
    /// A player's order to take a town. An attack on its way there goes on for it; else a new one starts at once if it
    /// can, and if not the order stands and the staff starts it as soon as that changes.
    /// </summary>
    internal void RequestAttack(WarModel model, WarObjective order, int[] path)
    {
        byte side = order.Side;
        if (path.Length == 0 || !model.TryGetZone(path[0], out Zone target)) return;
        // To the same town another way: what the attack there has cost pays for the new one.
        Offensive other = WarOrders.OperationAt(model, side, target.Id);
        bool paid = other is { Phase: WarOffensivePhase.BuildUp or WarOffensivePhase.Attack } && other.IsAirAssault != order.Directive.AirAssault;
        if ((!paid && TakeUp(model, order, target, path)) || WarTheaterRules.IsFrozen(model, order)) return;
        TrackGroups(model);
        SurveyApproaches(model, side);
        if (!CanMount(model, order, target, GetSideState(side))) return;
        if (paid) Close(model, other);
        else if (HasCapacity(model, side))
        {
            if (!model.TryGetPool(side, out _))
                model.SetPool(side, new Pool(WarSupplyLogic.StartingPoolBalance, WarSupplyLogic.ComputeIncomePerMin(model, side), 0f));
            if (!WarSupplyLogic.TrySpendPool(model, side, WarSupplyLogic.OffensiveLaunchCost)) return;
        }
        else if (StaffAttackInWaiting(model, side) is { } staffs) Close(model, staffs); // paid for already
        else return;
        StartOperation(model, order, path);
    }

    private Offensive StartOperation(WarModel model, WarObjective order, int[] path)
    {
        var off = new Offensive(AllocateOffensiveId(model.Offensives), order.Side, path, WarOffensivePhase.BuildUp,
            0f, BuildUpDurationFor(order.Aggressiveness), order.Directive.AirAssault)
        {
            Wait = WarSupplyLogic.GetAttackSupply(model, order.Side, path[0]) < WarSupplyLogic.StallSupplyThreshold
                ? WarAttackWait.Supply : WarAttackWait.Assembling,
        };
        model.UpsertOffensive(off);
        SidePlannerState st = GetSideState(order.Side);
        var op = new Operation { WaitedS = model.GameTime - st.LooksSince };
        operations[off.Id] = op;
        st.LooksSince = model.GameTime;
        if (model.TryGetZone(path[0], out Zone target)) Assemble(model, off, order, target, op);
        return off;
    }

    /// <summary>Picks the groups the attack waits for, and sends them to their start lines.</summary>
    private void Assemble(WarModel model, Offensive off, WarObjective order, Zone target, Operation op)
    {
        op.TargetId = target.Id;
        op.LimitS = op.PhaseS + WarAttackRules.AssembleLimitS(Commit(model, off, order, target));
        for (int i = 0; i < force.Count; i++) RecordOf(force[i]).AttackId = off.Id;
    }

    /// <summary>
    /// Sends everyone who can be spared to the roads into a town and returns the longest way there. Of the others the
    /// staff's go back; guns, air defence and trucks that a player sent along come up behind.
    /// </summary>
    private float Commit(WarModel model, Offensive off, WarObjective order, Zone target)
    {
        SurveyApproaches(model, off.Side);
        Gather(model, order, target, off.Id);
        float longest = 0f;
        for (int i = 0; i < force.Count; i++)
        {
            BattleGroup g = force[i];
            Approach way = WayInto(g, target, out float metres);
            longest = MathF.Max(longest, metres);
            Send(model, g, way, RecordOf(g).AttackId);
        }
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (g.Side != off.Side || g.Mission != WarGroupMission.Objective || (g.TargetZoneId != target.Id && RecordOf(g).AttackId != off.Id) ||
                force.Contains(g)) continue;
            if (Free(g)) FallBack(model, g);
            else if (WayInto(g, target, out _) is { } way) Send(model, g, way, off.Id);
        }
        return longest;
    }

    private bool AdvanceOffensives(WarModel model, float dt)
    {
        bool changed = false;
        for (int i = model.Offensives.Count - 1; i >= 0; i--)
        {
            Offensive off = model.Offensives[i];
            if (!operations.TryGetValue(off.Id, out Operation op)) operations[off.Id] = op = new Operation();
            // Everyone draws the map anew on a change, so progress counts in steps of 5 %.
            var before = (off.Phase, off.Wait, (int)(off.Progress * 20f), (int)(off.Assembled * 10f), off.GoalZoneId);
            if (off.Phase > WarOffensivePhase.Attack) StepRest(model, off, dt);
            else if (IsPathTaken(model, off) && !(off.Phase == WarOffensivePhase.Attack && !op.Ordered && GoOn(model, off)))
            {
                StandDown(model, off, WarOffensivePhase.Cooldown);
            }
            else if (OrderOf(model, off) is not { Directive: { AllowsOffensive: true } } order)
            {
                CancelOperation(model, off);
                changed = true;
                continue;
            }
            else
            {
                op.Ordered = order.Directive.Intent == WarIntent.Secure;
                if (off.Phase == WarOffensivePhase.BuildUp) StepBuildUp(model, off, order, op, dt);
                else StepAttack(model, off, order, op, dt);
            }
            changed |= before != (off.Phase, off.Wait, (int)(off.Progress * 20f), (int)(off.Assembled * 10f), off.GoalZoneId);
        }
        return changed;
    }

    /// <summary>
    /// A town is taken. The force goes straight on to the best one behind it that it can have as well, and strings
    /// towns together like that up to the longest path an attack may have.
    /// </summary>
    private bool GoOn(WarModel model, Offensive off)
    {
        if (off.PathZoneIds.Length >= WarRules.MaxPathZones || !model.TryGetZone(off.GoalZoneId, out Zone taken)) return false;
        int next = 0;
        float best = 0f;
        for (int i = 0; i < taken.LinkIds.Length; i++)
        {
            if (!model.LeadsAcross(taken.LinkIds[i], off.Side) || !model.TryGetLink(taken.LinkIds[i], out Link road) ||
                !TryEnds(model, road, off.Side, out _, out Zone town) ||
                model.FindObjective(off.Side, town.Id) is not { Directive: { AllowsOffensive: true } } order || WarTheaterRules.IsFrozen(model, order) ||
                WarOrders.OperationAt(model, off.Side, town.Id) != null ||
                WarSupplyLogic.GetAttackSupply(model, off.Side, town.Id) < WarSupplyLogic.StallSupplyThreshold) continue;
            Attackers attackers = Measure(model, off, town, from: taken);
            float odds = Odds(model, off.Side, town, attackers.Strength);
            if (attackers.Count == 0 || attackers.FarthestM > WarAttackRules.MaxMarchM ||
                odds < WarAttackRules.NeededOdds(order.Aggressiveness, 0f)) continue;
            float worth = WorthOf(model, off.Side, town) * WarAttackRules.Chance(odds) * Remembered(model, off.Side, town);
            if (worth <= best) continue;
            best = worth;
            next = town.Id;
        }
        if (next == 0) return false;
        int[] path = off.PathZoneIds;
        Array.Resize(ref path, path.Length + 1);
        path[^1] = next;
        off.PathZoneIds = path;
        return true;
    }

    private void StepBuildUp(WarModel model, Offensive off, WarObjective order, Operation op, float dt)
    {
        model.TryGetZone(GetCurrentTargetZoneId(model, off), out Zone target);
        bool ordered = IsOrdered(order);
        if (op.TargetId != target.Id) Assemble(model, off, order, target, op);
        SendBeatenToRear(model, off, target);
        Attackers attackers = Measure(model, off, target);
        if (attackers.Count == 0 && !(off.IsAirAssault && ordered))
        {
            CancelOperation(model, off);
            return;
        }
        off.Assembled = attackers.Count > 0 ? attackers.InPlace / attackers.Strength : 1f;
        if (Halts(model, off, order, target, op, dt))
        {
            if (!ordered && op.NoSupplyS >= NoSupplyS) GiveUp(model, off, target);
            return;
        }

        op.PhaseS += dt;
        MaybeInvokeAiOps(model, GetSideState(off.Side), off);
        off.BuildUpRemainingS = MathF.Max(0f, off.BuildUpRemainingS - dt);
        off.Progress = Zone.Clamp01(1f - off.BuildUpRemainingS / MathF.Max(1f, BuildUpDurationFor(order.Aggressiveness)));
        off.Wait = WarAttackWait.Assembling;
        // The steerer needs a moment to say how far the groups have to go, so nobody asks before the shortest build-up is over.
        if (off.BuildUpRemainingS > 0f) return;

        // Nobody goes in on even terms while help is on its way.
        bool late = op.PhaseS >= op.LimitS;
        float neededOdds = WarAttackRules.NeededOdds(order.Aggressiveness, op.WaitedS) *
            (attackers.Coming > 0f && !late ? WarAttackRules.NoHelpFactor : 1f);
        float odds = Odds(model, off.Side, target, attackers.InPlace);
        off.Wait = ordered
            ? WarAttackRules.Gate(off.Assembled, late ? 0.01f : WarAttackRules.OrderedShare,
                attackers.Readiness, WarAttackRules.OrderedReadiness, 1f, 0f)
            : WarAttackRules.Gate(off.Assembled, late ? WarAttackRules.LateShare : WarAttackRules.AssembledShare,
                attackers.Readiness, WarAttackRules.NeededReadiness(order.Aggressiveness), odds, neededOdds);
        if (off.Wait == WarAttackWait.None)
        {
            for (int i = 0; i < model.Groups.Count; i++)
            {
                BattleGroup g = model.Groups[i];
                if (!Attacks(g, off, target.Id)) continue;
                // The attack goes without those who are far behind; they follow when they have come up.
                GroupRecord rec = RecordOf(g);
                rec.AttackId = off.Id;
                g.GoesIn = g.ToGoM <= InContactM && model.GameTime - rec.MovedAt >= OrderReadS;
            }
            off.Phase = WarOffensivePhase.Attack;
            off.Progress = 0f;
            GoFor(off, op, target, Measure(model, off, target));
            return;
        }
        if (off.Wait != WarAttackWait.Assembling) op.WaitedS += dt;
        if (ordered) return;
        // Those who are still on their way may turn the odds; without them there is nothing left to wait for.
        float leastOdds = WarAttackRules.LeastOdds(order.Aggressiveness);
        bool hopeless = off.Wait == WarAttackWait.Assembling ? late
            : op.PhaseS >= op.LimitS + MaxWaitS || (WarAttackRules.NeededOdds(order.Aggressiveness, op.WaitedS) <= leastOdds &&
                odds * (1f + attackers.Coming / attackers.InPlace) < leastOdds);
        if (hopeless)
        {
            GiveUp(model, off, target);
        }
        else if (model.GameTime >= op.NextCallAt)
        {
            op.NextCallAt = model.GameTime + GatherAgainS;
            Commit(model, off, order, target);
            if (force.Count == 0) CancelOperation(model, off);
        }
    }

    private void StepAttack(WarModel model, Offensive off, WarObjective order, Operation op, float dt)
    {
        bool ordered = IsOrdered(order);
        model.TryGetZone(GetCurrentTargetZoneId(model, off), out Zone target);
        SendBeatenToRear(model, off, target);
        if (op.TargetId != target.Id)
        {
            MoveOn(model, off, order, target, op.TargetId);
            if (IsDeserted(model, off, target, ordered))
            {
                StandDown(model, off, WarOffensivePhase.Cooldown);
                return;
            }
            GoFor(off, op, target, Measure(model, off, target));
        }
        if (IsDeserted(model, off, target, ordered))
        {
            Fail(model, off);
            return;
        }
        if (Halts(model, off, order, target, op, dt))
        {
            if (!ordered && op.NoSupplyS >= NoSupplyS) Fail(model, off);
            return;
        }
        op.PhaseS += dt * Math.Clamp(WarSupplyLogic.GetAttackSupply(model, off.Side, target.Id), 0.5f, 1.2f);
        MaybeInvokeAiOps(model, GetSideState(off.Side), off);

        Attackers attackers = Measure(model, off, target);
        float odds = Odds(model, off.Side, target, attackers.Strength);
        float limit = AttackMaxDurationS > 0f ? AttackMaxDurationS : op.LimitS;
        bool taking = target.CandidateOwner == off.Side && target.CaptureHoldSeconds > 0f;
        op.LowOddsS = odds < WarAttackRules.LostOdds && !ordered ? op.LowOddsS + dt : 0f;
        if (attackers.Readiness <= ExhaustedReadinessThreshold || op.LowOddsS >= WarAttackRules.LostOddsS || (op.PhaseS >= limit && !taking))
        {
            Fail(model, off);
            return;
        }
        off.Progress = Zone.Clamp01(op.PhaseS / MathF.Max(1f, limit));
        if (model.GameTime < op.NextCallAt) return;
        op.NextCallAt = model.GameTime + FeedEveryS;
        SurveyApproaches(model, off.Side);
        SendIn(model, off, target);
        if (odds < 1f || attackers.Strength < 0.6f * op.FirstStrength) CallReserve(model, off, target);
    }

    /// <summary>
    /// The attack turns to the next town of its path. Those who took the last one go straight in; the others come up
    /// first. After a load everyone who was sent goes in again.
    /// </summary>
    private void MoveOn(WarModel model, Offensive off, WarObjective order, Zone target, int takenId)
    {
        bool goesOn = model.TryGetZone(takenId, out Zone taken);
        if (goesOn) Commit(model, off, order, target);
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (g.Side != off.Side || g.Mission != WarGroupMission.Objective || g.TargetZoneId != target.Id || !WarAttackRules.IsCombat(g.Template)) continue;
            GroupRecord rec = RecordOf(g);
            g.GoesIn = !goesOn || (rec.AttackId == off.Id && Distance(g.X, g.Z, taken.X, taken.Z) <= TownM);
            rec.AttackId = off.Id;
        }
    }

    /// <summary>The attack on a town begins: its clock, and what it began with. Nobody here knows where helicopters come from.</summary>
    private void GoFor(Offensive off, Operation op, Zone target, in Attackers attackers)
    {
        op.TargetId = target.Id;
        op.FirstStrength = attackers.Strength;
        op.LimitS = WarAttackRules.AttackLimitS(off.IsAirAssault ? float.PositiveInfinity : attackers.FarthestM);
        op.LowOddsS = op.NoSupplyS = 0f;
        if (AttackMaxDurationS <= 0f) op.PhaseS = 0f;
    }

    private void StepRest(WarModel model, Offensive off, float dt)
    {
        off.BuildUpRemainingS = MathF.Max(0f, off.BuildUpRemainingS - dt);
        if (off.BuildUpRemainingS > 0f) return;
        if (off.Phase == WarOffensivePhase.Exhausted)
        {
            StandDown(model, off, WarOffensivePhase.Cooldown);
            return;
        }
        Close(model, off);
        SidePlannerState st = GetSideState(off.Side);
        st.NextPlanAt = MathF.Min(st.NextPlanAt, model.GameTime + 1f);
    }

    private void StandDown(WarModel model, Offensive off, WarOffensivePhase phase)
    {
        off.Phase = phase;
        off.Wait = WarAttackWait.None;
        off.BuildUpRemainingS = phase == WarOffensivePhase.Exhausted ? ExhaustedDurationS : CooldownDurationS;
        if (phase == WarOffensivePhase.Cooldown) off.Progress = 1f;
        SendHome(model, off);
    }

    /// <summary>The attack did not take its town, and nobody tries the same again for a while.</summary>
    private void Fail(WarModel model, Offensive off)
    {
        failedAt[(off.Side, GetCurrentTargetZoneId(model, off))] = model.GameTime;
        StandDown(model, off, WarOffensivePhase.Exhausted);
    }

    /// <summary>Calls an attack off before it began, to look for another one.</summary>
    private void GiveUp(WarModel model, Offensive off, Zone target)
    {
        failedAt[(off.Side, target.Id)] = model.GameTime;
        CancelOperation(model, off);
    }

    internal void CancelOperation(WarModel model, Offensive active)
    {
        Close(model, active);
        RequestReview(active.Side);
    }

    private void Close(WarModel model, Offensive off)
    {
        operations.Remove(off.Id);
        GetSideState(off.Side).LooksSince = model.GameTime;
        model.RemoveOffensive(off.Id);
        SendHome(model, off);
    }

    /// <summary>
    /// Nobody goes on for an attack that is over: those at its town stay if it is ours now, and else go back to our end of
    /// their road. A player's groups wait there for the next attack; Guide calls them back when none is ordered.
    /// </summary>
    private void SendHome(WarModel model, Offensive off)
    {
        int targetId = GetCurrentTargetZoneId(model, off);
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (g.Side != off.Side || g.Mission != WarGroupMission.Objective || (g.TargetZoneId != targetId && RecordOf(g).AttackId != off.Id)) continue;
            if (Free(g))
            {
                FallBack(model, g);
                continue;
            }
            Release(g);
            g.GoesIn = false;
        }
    }

    private void FallBack(WarModel model, BattleGroup g)
    {
        RecordOf(g).AttackId = 0;
        if (model.HomeOf(g) is not { } home || home.Id == g.TargetZoneId) return;
        Order(model, g, WarGroupMission.Objective, home.Id, model.LeadsAcross(g.RoadId, g.Side) ? g.RoadId : 0);
    }

    /// <summary>What stops an operation whatever its groups do; its clock stands still meanwhile.</summary>
    private static bool Halts(WarModel model, Offensive off, WarObjective order, Zone target, Operation op, float dt)
    {
        off.Wait = WarTheaterRules.IsFrozen(model, order) ? WarAttackWait.CommanderLost
            : WarSupplyLogic.GetAttackSupply(model, off.Side, target.Id) < WarSupplyLogic.StallSupplyThreshold ? WarAttackWait.Supply
            : WarAttackWait.None;
        op.NoSupplyS = off.Wait == WarAttackWait.Supply ? op.NoSupplyS + dt : 0f;
        return off.Wait != WarAttackWait.None;
    }

    /// <summary>Whether a group stands where it was sent, or has met the enemy so near to it that it cannot get there without attacking.</summary>
    private bool IsInPlace(WarModel model, BattleGroup g) => model.GameTime - RecordOf(g).MovedAt >= OrderReadS &&
        g.ToGoM <= (g.Activity is WarGroupActivity.Deploy or WarGroupActivity.Fight or WarGroupActivity.Assault ? InContactM : WarAttackRules.InPlaceM);

    /// <summary>Whether a group takes part in an attack as it stands: before it begins everyone who was sent, then those who have gone in.</summary>
    private static bool Attacks(BattleGroup g, Offensive off, int targetId) =>
        g.Side == off.Side && g.Mission == WarGroupMission.Objective && g.TargetZoneId == targetId && CanFight(g) &&
        (g.GoesIn || off.Phase == WarOffensivePhase.BuildUp);

    /// <summary>Whether an attack that is not over counts on this group.</summary>
    private bool IsInAttack(WarModel model, BattleGroup g)
    {
        int attackId = RecordOf(g).AttackId;
        for (int i = 0; i < model.Offensives.Count; i++)
        {
            Offensive off = model.Offensives[i];
            if (off.Side == g.Side && off.Phase <= WarOffensivePhase.Attack && (off.Id == attackId ||
                (g.Mission == WarGroupMission.Objective && g.TargetZoneId == GetCurrentTargetZoneId(model, off)))) return true;
        }
        return false;
    }

    /// <summary>Nobody takes part any more. An air assault a player ordered brings its own troops.</summary>
    private static bool IsDeserted(WarModel model, Offensive off, Zone target, bool ordered)
    {
        if (off.IsAirAssault && ordered) return false;
        for (int i = 0; i < model.Groups.Count; i++)
            if (Attacks(model.Groups[i], off, target.Id)) return false;
        return true;
    }

    private static bool IsAttacking(WarModel model, BattleGroup g)
    {
        for (int i = 0; i < model.Offensives.Count; i++)
        {
            Offensive off = model.Offensives[i];
            if (off.Phase == WarOffensivePhase.Attack && Attacks(g, off, GetCurrentTargetZoneId(model, off))) return true;
        }
        return false;
    }

    /// <param name="from">For an attack that would go on: the town taken last, and only the groups that are there.</param>
    private Attackers Measure(WarModel model, Offensive off, Zone target, Zone from = null)
    {
        var sum = new Attackers();
        ahead.Clear();
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            bool picked = RecordOf(g).AttackId == off.Id;
            if (from != null ? g.Side != off.Side || g.Mission != WarGroupMission.Objective || g.TargetZoneId != from.Id || !CanFight(g)
                : !Attacks(g, off, target.Id)) continue;
            float strength = WarAttackRules.Strength(g);
            bool there = IsInPlace(model, g);
            if (there) sum.InPlace += strength;
            else sum.Coming += strength;
            // Nobody waits for reinforcements; they count from when they are there.
            if (!there && !picked) continue;
            float metres = Distance(g.X, g.Z, target.X, target.Z);
            sum.Count++;
            sum.Strength += strength;
            sum.Readiness += g.Readiness;
            sum.FarthestM = MathF.Max(sum.FarthestM, metres);
            LookAhead(off.Side, target, g.X, g.Z);
        }
        sum.Readiness = sum.Count > 0 ? sum.Readiness / sum.Count : 1f;
        return sum;
    }

    /// <summary>Groups that were driven back are out of this attack and rest in the rear instead of going in again.</summary>
    private void SendBeatenToRear(WarModel model, Offensive off, Zone target)
    {
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (g.Side != off.Side || g.TargetZoneId != target.Id || g.Mission != WarGroupMission.Objective || g.AliveCount <= 0 ||
                g.Activity != WarGroupActivity.Withdraw || !WarAttackRules.IsCombat(g.Template) || !Free(g)) continue;
            RecordOf(g).LeftAttack = off.Id;
            Rest(model, g);
        }
    }

    /// <summary>Sends in the groups that have come up behind the attack.</summary>
    private void SendIn(WarModel model, Offensive off, Zone target)
    {
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (g.Side != off.Side || g.TargetZoneId != target.Id || g.Mission != WarGroupMission.Objective || g.GoesIn || !CanFight(g)) continue;
            GroupRecord rec = RecordOf(g);
            if (rec.Worn || !IsInPlace(model, g)) continue;
            rec.AttackId = off.Id;
            g.GoesIn = true;
        }
    }

    /// <summary>Calls the nearest reserve up behind an attack that runs low.</summary>
    private void CallReserve(WarModel model, Offensive off, Zone target)
    {
        BattleGroup best = null;
        Approach way = null;
        float bestM = WarAttackRules.ReachM;
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (g.Side != off.Side || g.Mission != WarGroupMission.Reserve || !CanFight(g) || !Free(g)) continue;
            GroupRecord rec = RecordOf(g);
            Approach into = WayInto(g, target, out float metres);
            if (into == null || rec.Worn || rec.LeftAttack == off.Id ||
                metres > bestM || (metres == bestM && best != null && g.Id > best.Id)) continue;
            best = g;
            bestM = metres;
            way = into;
        }
        if (best != null) Send(model, best, way, off.Id);
    }

    // ---- What the panel says ---------------------------------------------------------------------------------------

    private bool UpdateSentences(WarModel model)
    {
        bool changed = false;
        for (int i = 0; i < model.Objectives.Count; i++)
        {
            WarObjective o = model.Objectives[i];
            string text = Describe(model, o);
            if (string.Equals(o.PlanSentence, text, StringComparison.Ordinal)) continue;
            o.PlanSentence = text;
            changed = true;
        }
        return changed;
    }

    /// <summary>What the staff does about a town and what it waits for; empty when it only holds it. No clocks: the text goes to every client when it changes.</summary>
    internal string Describe(WarModel model, WarObjective o)
    {
        if (WarTheaterRules.IsFrozen(model, o)) return WarAttackText.CommanderLost;
        if (o.Task != WarObjectiveTask.Seize) return string.Empty;
        if (WarOrders.OperationAt(model, o.Side, o.ZoneId) is { } off) return WarAttackText.Describe(off.Phase, off.Wait, off.Assembled);
        if (o.Directive.Intent != WarIntent.Secure) return GetSideState(o.Side).GoalZoneId == o.ZoneId ? WarAttackText.NextTarget : string.Empty;
        return WarOrders.BuildPathToZone(model, o.Side, o.ZoneId, o.Directive.AirAssault).Length == 0 ? WarAttackText.OutOfReach
            : WarOrders.LaunchBlock(model, o, null) is { Length: > 0 } block ? block
            : heldBack.TryGetValue(o.Key, out string held) ? held : WarAttackText.Queued;
    }
}
