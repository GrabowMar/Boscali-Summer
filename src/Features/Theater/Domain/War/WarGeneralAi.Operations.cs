using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain.War;

/// <summary>Attacks: which one can be won and with whom, when it may start, and when it is over.</summary>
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
    private readonly Dictionary<int, (string Verb, int ZoneId, string Why, int Percent, string Text)> sentences =
        new Dictionary<int, (string Verb, int ZoneId, string Why, int Percent, string Text)>(8);

    // The force the last Gather put together.
    private readonly List<BattleGroup> force = new List<BattleGroup>(16);
    private readonly List<(BattleGroup Group, Road From, float Metres)> spare = new List<(BattleGroup Group, Road From, float Metres)>(16);
    // Stands for an attack that is only thought about, to ask for its supply.
    private readonly Offensive draft = new Offensive(0, 0, 0, null) { PathZoneIds = new int[1] };
    // The enemies an attack has to get past, each place once.
    private readonly List<(float X, float Z, float Power)> ahead = new List<(float X, float Z, float Power)>(8);
    private float forceStrength, forceMetres, forceOdds;
    // Why the last look at a front's objective did not start the attack.
    private readonly Dictionary<int, string> heldBack = new Dictionary<int, string>(8);

    /// <summary>A war of towns alone, as in the rules tests: no battle groups, and nobody who could look for the enemy.</summary>
    private bool TownsOnly(WarModel model) => model.Groups.Count == 0 && KnownEnemyPower == null;

    /// <summary>A seated player named the town: the attack goes in whatever the odds, and only the player calls it off.</summary>
    private bool IsOrdered(Front front) =>
        IsPlayerSeated(front.Side) && front.Directive.Intent == WarIntent.Secure && front.Directive.ObjectiveId > 0;

    // ---- Choice --------------------------------------------------------------------------------------------------

    private bool HasRoomForAttack(WarModel model, byte side)
    {
        if (IsPlayerSeated(side) || TownsOnly(model)) return HasCapacity(model, side);
        CountGroups(model, side);
        float allowance = model.EvaluateStat(WarEffectTargetKind.Side, side, "max_offensives", 1f, out _);
        return CountSideOffensives(model, side) < WarAttackRules.AttacksAtATime(fighting, allowance);
    }

    /// <summary>
    /// The best attack a side can win now. While none has the odds it settles on a goal, sends its spare groups there,
    /// and asks for a little less every minute.
    /// </summary>
    private bool TryPickBestPlan(WarModel model, byte side, SidePlannerState st, out Front bestFront, out int[] path)
    {
        bestFront = null; path = Array.Empty<int>();
        float bestScore = float.NegativeInfinity, bestWish = 0f; int bestTargetId = 0, goalId = 0;
        SurveyRoads(model, side);
        for (int f = 0; f < model.Fronts.Count; f++)
        {
            Front front = model.Fronts[f];
            WarDirective plan = front.Directive;
            if (front.Side != side || !front.ExecutePlan || !InUse(front) || !plan.AllowsOffensive || WarTheaterRules.IsFrontPlanFrozen(model, front.Id) ||
                HasSideOffensiveOnFront(model, side, front.Id)) continue;
            // Explicit objectives outrank staff proposals. Priority breaks ties between
            // fronts with the same intent. Never substitute another goal for Secure.
            float priority = (1 - plan.PriorityRank) * 20f;
            if (plan.Intent == WarIntent.Secure)
            {
                if (150f + priority <= bestScore) continue;
                int[] route = WarOrders.BuildPathToZone(model, side, front, plan.ObjectiveId);
                if (route.Length > 0 && model.TryGetZone(route[0], out Zone first) && CanMount(model, front, first, st))
                {
                    bestScore = 150f + priority;
                    bestFront = front;
                    bestTargetId = plan.ObjectiveId;
                    path = route;
                }
                continue;
            }
            if (plan.Intent == WarIntent.Advance) priority += 60f;
            for (int l = 0; l < front.LinkIds.Length; l++)
            {
                if (!model.TryGetLink(front.LinkIds[l], out Link link) || !TryEnds(model, link, side, out Zone friendly, out Zone enemy)) continue;
                float prospect = Prospect(model, front, enemy);
                if (prospect <= 0f) continue;
                float score = priority + ScoreTargetZone(model, side, enemy, friendly, link) * prospect;
                float wish = enemy.Id == st.GoalZoneId ? 1.2f * score : score;
                if (wish > bestWish) { bestWish = wish; goalId = enemy.Id; }
                if (!IsStrongEnough(model, front, st)) continue;
                if (score > bestScore || (MathF.Abs(score - bestScore) <= 1e-4f && enemy.Id < bestTargetId))
                { bestScore = score; bestFront = front; bestTargetId = enemy.Id; }
            }
        }
        st.GoalZoneId = bestFront == null ? goalId : 0;
        if (bestFront == null || bestTargetId == 0) return false;
        if (bestFront.Directive.Intent != WarIntent.Secure) path = BuildAttackPath(model, side, bestTargetId);
        return path.Length > 0;
    }

    /// <summary>Whether a front can attack a town now. An air assault a player ordered brings its own troops.</summary>
    private bool CanMount(WarModel model, Front front, Zone target, SidePlannerState st)
    {
        bool ordered = IsOrdered(front);
        heldBack.Remove(front.Id);
        if (ordered && (TownsOnly(model) || front.Directive.AirAssault)) return true;
        Gather(model, front, target, 0);
        if (force.Count == 0 && !TownsOnly(model))
        {
            heldBack[front.Id] = "NO GROUPS IN REACH";
            return false;
        }
        if (ordered || (Prospect(model, front, target) > 0f && IsStrongEnough(model, front, st))) return true;
        draft.Side = front.Side;
        draft.PathZoneIds[0] = target.Id;
        heldBack[front.Id] = WarSupplyLogic.GetOffensiveSupplyFactor(model, draft, front) < WarSupplyLogic.StallSupplyThreshold
            ? "LOW SUPPLY" : "WAITING FOR ODDS";
        return false;
    }

    /// <summary>Whether the force gathered last has the odds the side asks for by now.</summary>
    private bool IsStrongEnough(WarModel model, Front front, SidePlannerState st) =>
        TownsOnly(model) || forceOdds >= WarAttackRules.NeededOdds(front.Aggressiveness, model.GameTime - st.LooksSince);

    /// <summary>What the worth of a town counts for when this front attacks it, 0-1: the odds, the way there, and how it went last time.</summary>
    private float Prospect(WarModel model, Front front, Zone target)
    {
        float worth = Remembered(model, front.Side, target);
        if (worth <= 0f || TownsOnly(model)) return worth;
        Gather(model, front, target, 0);
        draft.Side = front.Side;
        draft.PathZoneIds[0] = target.Id;
        if (force.Count == 0 || WarSupplyLogic.GetOffensiveSupplyFactor(model, draft, front) < WarSupplyLogic.StallSupplyThreshold) return 0f;
        return worth * WarAttackRules.Chance(forceOdds) * WarAttackRules.Nearness(forceMetres / force.Count) *
            WarAttackRules.Jitter(front.Side, target.Id, model.GameTime);
    }

    private float Remembered(WarModel model, byte side, Zone target) =>
        failedAt.TryGetValue((side, target.Id), out float at) ? WarAttackRules.Memory(model.GameTime - at) : 1f;

    /// <summary>
    /// Puts a force together against a town: the groups on the roads into it, then the nearest ones that can be
    /// spared until it is strong enough. Nobody is ordered yet.
    /// </summary>
    private void Gather(WarModel model, Front front, Zone target, int operationId)
    {
        byte side = front.Side;
        bool ordered = IsOrdered(front);
        force.Clear();
        spare.Clear();
        ahead.Clear();
        forceStrength = forceMetres = forceOdds = 0f;
        int ways = 0;
        for (int i = 0; i < roads.Count; i++)
        {
            roads[i].Lent = 0f;
            roads[i].LentGroups = 0;
            if (!LeadsTo(roads[i], target, ordered)) continue;
            LookAhead(side, target, roads[i].HoldX, roads[i].HoldZ);
            ways++;
        }
        if (ways == 0) return;

        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (g.Side != side || !CanFight(g)) continue;
            bool here = g.FrontId == front.Id && g.Mission is WarGroupMission.Frontline or WarGroupMission.Fallback;
            WayInto(g, target, ordered, out float metres);
            if (!Free(g))
            {
                if (here && g.Mission == WarGroupMission.Frontline) Join(g, metres);
                continue;
            }
            GroupRecord rec = RecordOf(g);
            bool member = operationId != 0 && rec.AttackId == operationId;
            if ((rec.Worn && !ordered) || (metres > WarAttackRules.MaxMarchM && !member) ||
                (operationId != 0 && rec.LeftAttack == operationId)) continue;
            Road from = RoadOf(g);
            // A player who sends a front means all of it that can get there.
            if (here && (from == null || from.Theirs.Id == target.Id || ordered)) Join(g, metres);
            else if (metres <= WarAttackRules.ReachM && front.Directive.Priority != WarPriority.Economy &&
                g.Readiness >= WarAttackRules.NeededReadiness(front.Aggressiveness) &&
                (g.Mission == WarGroupMission.Reserve || (from != null && MayLend(model, from, g, front)))) spare.Add((g, from, metres));
        }

        float perStrength = Odds(model, side, target, 1f);
        float enough = WarAttackRules.MassOdds / perStrength;
        int reserves = IsPlayerSeated(side) ? int.MaxValue : resting - WarAttackRules.ReserveOf(fighting);
        while (forceStrength < enough && spare.Count > 0)
        {
            int pick = 0;
            for (int i = 1; i < spare.Count; i++)
                if (spare[i].Metres < spare[pick].Metres ||
                    (spare[i].Metres == spare[pick].Metres && spare[i].Group.Id < spare[pick].Group.Id)) pick = i;
            (BattleGroup g, Road from, float metres) = spare[pick];
            spare.RemoveAt(pick);
            if (from == null)
            {
                if (--reserves < 0) continue;
            }
            else
            {
                // Nobody leaves a road the enemy would come in on, or the last place on another front.
                float lent = from.Lent + WarAttackRules.Strength(g);
                if (from.Own - lent < WarAttackRules.HoldingOdds * from.Enemy || (from.Front.Id != front.Id && GroupsOn(from.Front) < 2)) continue;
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

    /// <summary>
    /// A quiet road lends to its own front, and to others when it has no orders of its own; a line that a player drew
    /// keeps its groups. A group on its way there arrives first, and one in contact cannot just drive off.
    /// </summary>
    private bool MayLend(WarModel model, Road road, BattleGroup g, Front to) =>
        !road.Busy && !road.Pressed && g.Activity == WarGroupActivity.Hold && IsInPlace(model, g) && model.GameTime - RecordOf(g).MovedAt >= StayS &&
        (g.FrontId == to.Id || (g.FrontId == road.Front.Id && road.Front.Directive.Intent == WarIntent.Auto && road.Front.Directive.Priority != WarPriority.Main));

    /// <summary>Nobody drives over water, but a player may try.</summary>
    private static bool LeadsTo(Road road, Zone target, bool anyWay) => road.Theirs.Id == target.Id && (road.ByLand || anyWay);

    /// <summary>The road a group takes into a town: the one it is on, or else the nearest; null = there is none.</summary>
    private Road WayInto(BattleGroup g, Zone target, bool anyWay, out float metres)
    {
        Road best = null;
        metres = float.PositiveInfinity;
        int own = RecordOf(g).LinkId;
        for (int i = 0; i < roads.Count; i++)
        {
            Road road = roads[i];
            if (!LeadsTo(road, target, anyWay)) continue;
            float way = Distance(g.X, g.Z, road.HoldX, road.HoldZ);
            if (road.Link.Id != own && way >= metres) continue;
            best = road;
            metres = way;
            if (road.Link.Id == own) break;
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

    internal void RequestObjective(WarModel model, Front front, Offensive active, int[] path)
    {
        // Retarget a funded operation without paying twice. Regrouping still owns its
        // slot until cooldown ends. The standing order survives both kinds of wait.
        if (active != null && active.Phase is WarOffensivePhase.Exhausted or WarOffensivePhase.Cooldown) return;
        TrackGroups(model);
        if (active != null) CancelOperation(model, active);
        SurveyRoads(model, front.Side);
        if (path.Length == 0 || !model.TryGetZone(path[0], out Zone target) || !CanMount(model, front, target, GetSideState(front.Side)))
        {
            if (active != null) WarSupplyLogic.RefundPool(model, front.Side, WarSupplyLogic.OffensiveLaunchCost);
            return;
        }
        if (active == null)
        {
            if (WarTheaterRules.IsFrontPlanFrozen(model, front.Id)) return;
            if (HasCapacity(model, front.Side))
            {
                if (!model.TryGetPool(front.Side, out _))
                    model.SetPool(front.Side, new Pool(WarSupplyLogic.StartingPoolBalance, WarSupplyLogic.ComputeIncomePerMin(model, front.Side), 0f));
                if (!WarSupplyLogic.TrySpendPool(model, front.Side, WarSupplyLogic.OffensiveLaunchCost)) return;
            }
            else if (StaffAttackInWaiting(model, front.Side) is Offensive staffs) Close(model, staffs); // paid for already
            else return;
        }
        StartOperation(model, front, path);
        FlushOrders(model);
    }

    private Offensive StartOperation(WarModel model, Front front, int[] path)
    {
        // The staff's own attacks form up where the front holds its roads, out of the enemy's sight, and go forward from there.
        if (front.Directive.Intent != WarIntent.Auto) GoForward(front);
        var off = new Offensive(AllocateOffensiveId(model.Offensives), front.Side, front.Id, path, WarOffensivePhase.BuildUp,
            0f, BuildUpDurationFor(front.Aggressiveness), front.Directive.AirAssault)
        {
            Wait = WarAttackWait.Assembling,
            Assembled = TownsOnly(model) ? 1f : 0f,
        };
        model.UpsertOffensive(off);
        SidePlannerState st = GetSideState(front.Side);
        operations[off.Id] = new Operation { WaitedS = model.GameTime - st.LooksSince };
        st.LooksSince = model.GameTime;
        if (model.TryGetZone(path[0], out Zone target)) Assemble(model, off, front, target, operations[off.Id]);
        return off;
    }

    private static void GoForward(Front front)
    {
        if (front.Posture != WarPosture.Breakthrough) front.Posture = WarPosture.Advance;
    }

    /// <summary>Picks the groups the attack waits for, and sends them to their start lines.</summary>
    private void Assemble(WarModel model, Offensive off, Front front, Zone target, Operation op)
    {
        op.TargetId = target.Id;
        op.LimitS = op.PhaseS + WarAttackRules.AssembleLimitS(Commit(model, off, front, target));
        for (int i = 0; i < force.Count; i++) RecordOf(force[i]).AttackId = off.Id;
    }

    /// <summary>
    /// Sends everyone who can be spared to the roads into a town and returns the longest way there. The steerer takes
    /// every group of the front into an attack, so those that stay on the other roads are told to.
    /// </summary>
    private float Commit(WarModel model, Offensive off, Front front, Zone target)
    {
        if (TownsOnly(model)) return 0f;
        SurveyRoads(model, off.Side);
        Gather(model, front, target, off.Id);
        float longest = 0f;
        for (int i = 0; i < force.Count; i++)
        {
            BattleGroup g = force[i];
            Road way = WayInto(g, target, IsOrdered(front), out float metres);
            longest = MathF.Max(longest, metres);
            if (Free(g)) PostOn(model, g, front, way.Link.Id, way.Ours, WarGroupMission.Frontline);
        }
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (!Attacks(g, off) || !Free(g) || force.Contains(g)) continue;
            RecordOf(g).AttackId = 0;
            Order(g, WarGroupMission.Fallback, g.FrontId, g.FrontSlotIndex, g.TargetZoneId);
        }
        return longest;
    }

    private bool AdvanceOffensives(WarModel model, float dt, bool applyDomainCombat)
    {
        bool changed = false;
        for (int i = model.Offensives.Count - 1; i >= 0; i--)
        {
            Offensive off = model.Offensives[i];
            Front front = FrontOf(model, off);
            if (front == null || (!front.Directive.AllowsOffensive && off.Phase != WarOffensivePhase.Cooldown))
            {
                CancelOperation(model, off);
                changed = true;
                continue;
            }
            if (!operations.TryGetValue(off.Id, out Operation op)) operations[off.Id] = op = new Operation();
            // Everyone draws the map anew on a change, so progress counts in steps of 5 %.
            var before = (off.Phase, off.Wait, (int)(off.Progress * 20f), (int)(off.Assembled * 10f));
            if (off.Phase is WarOffensivePhase.Exhausted or WarOffensivePhase.Cooldown) StepRest(model, off, op, dt);
            else if (ArePathObjectivesCaptured(model, off)) StandDown(off, WarOffensivePhase.Cooldown);
            else if (off.Phase == WarOffensivePhase.BuildUp) StepBuildUp(model, off, front, op, dt);
            else StepAttack(model, off, front, op, dt, applyDomainCombat);
            changed |= before != (off.Phase, off.Wait, (int)(off.Progress * 20f), (int)(off.Assembled * 10f));
        }
        return changed;
    }

    /// <summary>
    /// The front an operation is fought on. A captured town splits fronts and merges them, so the staff's own attacks
    /// go along to the one with a road into the town they are after now.
    /// </summary>
    private Front FrontOf(WarModel model, Offensive off)
    {
        Front own = WarOrders.FindSideFront(model, off.Side, off.FrontId);
        int targetId = GetCurrentTargetZoneId(model, off);
        if (own != null && (off.Phase > WarOffensivePhase.Attack || own.IsPlayerDrawn || IsOrdered(own) || HasRoadInto(model, own, targetId))) return own;
        for (int i = 0; i < model.Fronts.Count; i++)
        {
            Front front = model.Fronts[i];
            if (front.Side != off.Side || front.IsPlayerDrawn || front.IsFallbackLine || !front.Directive.AllowsOffensive ||
                HasSideOffensiveOnFront(model, off.Side, front.Id) || !HasRoadInto(model, front, targetId)) continue;
            for (int g = 0; g < model.Groups.Count; g++)
            {
                BattleGroup group = model.Groups[g];
                if (group.Side == off.Side && group.FrontId == off.FrontId && (own == null || (Attacks(group, off) && Free(group))))
                    MoveToNearestRoad(model, group, front);
            }
            off.FrontId = front.Id;
            if (off.Phase == WarOffensivePhase.Attack) GoForward(front);
            return front;
        }
        return own;
    }

    private static bool HasRoadInto(WarModel model, Front front, int zoneId)
    {
        for (int i = 0; i < front.LinkIds.Length; i++)
            if (model.TryGetLink(front.LinkIds[i], out Link road) && TryEnds(model, road, front.Side, out _, out Zone theirs) &&
                theirs.Id == zoneId) return true;
        return false;
    }

    private void StepBuildUp(WarModel model, Offensive off, Front front, Operation op, float dt)
    {
        model.TryGetZone(GetCurrentTargetZoneId(model, off), out Zone target);
        bool ordered = IsOrdered(front), townsOnly = TownsOnly(model);
        if (op.TargetId != target.Id) Assemble(model, off, front, target, op);
        SendBeatenToRear(model, off);
        Attackers attackers = Measure(model, off, target);
        if (attackers.Count == 0 && !townsOnly && !(off.IsAirAssault && ordered))
        {
            CancelOperation(model, off);
            return;
        }
        off.Assembled = attackers.Count > 0 ? attackers.InPlace / attackers.Strength : 1f;
        if (Halts(model, off, front, op, dt))
        {
            if (!ordered && op.NoSupplyS >= NoSupplyS) GiveUp(model, off, target);
            return;
        }

        op.PhaseS += dt;
        MaybeInvokeAiOps(model, GetSideState(off.Side), off);
        off.BuildUpRemainingS = MathF.Max(0f, off.BuildUpRemainingS - dt);
        off.Progress = Zone.Clamp01(1f - off.BuildUpRemainingS / MathF.Max(1f, BuildUpDurationFor(front.Aggressiveness)));
        off.Wait = WarAttackWait.Assembling;
        // The steerer needs a moment to say how far the groups have to go, so nobody asks before the shortest build-up is over.
        if (off.BuildUpRemainingS > 0f) return;

        // Nobody goes in on even terms while help is on its way.
        bool late = op.PhaseS >= op.LimitS;
        CountGroups(model, off.Side);
        bool help = attackers.Coming > 0f || resting > WarAttackRules.ReserveOf(fighting);
        float neededOdds = WarAttackRules.NeededOdds(front.Aggressiveness, help ? 0f : op.WaitedS) *
            (help && !late ? WarAttackRules.NoHelpFactor : 1f);
        float odds = Odds(model, off.Side, target, attackers.InPlace);
        off.Wait = townsOnly ? (CanLaunchOffensive(model, off, front, ordered) ? WarAttackWait.None : WarAttackWait.Odds)
            : ordered ? WarAttackRules.Gate(off.Assembled, late ? 0.01f : WarAttackRules.OrderedShare,
                attackers.Readiness, WarAttackRules.OrderedReadiness, 1f, 0f)
            : WarAttackRules.Gate(off.Assembled, late ? WarAttackRules.LateShare : WarAttackRules.AssembledShare,
                attackers.Readiness, WarAttackRules.NeededReadiness(front.Aggressiveness), odds, neededOdds);
        if (off.Wait == WarAttackWait.None)
        {
            GoForward(front);
            HoldBackStragglers(model, off);
            off.Phase = WarOffensivePhase.Attack;
            off.Progress = 0f;
            op.PhaseS = 0f;
            GoFor(off, op, target, Measure(model, off, target));
            return;
        }
        if (off.Wait != WarAttackWait.Assembling) op.WaitedS += dt;
        if (ordered) return;
        // Those who are still on their way may turn the odds; without them there is nothing left to wait for.
        float leastOdds = WarAttackRules.LeastOdds(front.Aggressiveness);
        bool hopeless = townsOnly ? op.WaitedS >= BuildUpStallTimeoutS
            : off.Wait == WarAttackWait.Assembling ? late
            : op.PhaseS >= op.LimitS + MaxWaitS || (WarAttackRules.NeededOdds(front.Aggressiveness, op.WaitedS) <= leastOdds &&
                odds * (1f + attackers.Coming / attackers.InPlace) < leastOdds);
        if (hopeless)
        {
            GiveUp(model, off, target);
        }
        else if (model.GameTime >= op.NextCallAt)
        {
            op.NextCallAt = model.GameTime + GatherAgainS;
            Commit(model, off, front, target);
            if (force.Count == 0 && !townsOnly) CancelOperation(model, off);
        }
    }

    private void StepAttack(WarModel model, Offensive off, Front front, Operation op, float dt, bool applyDomainCombat)
    {
        bool ordered = IsOrdered(front), townsOnly = TownsOnly(model);
        SendBeatenToRear(model, off);
        HoldBackOthers(model, off);
        if (IsDeserted(model, off, ordered))
        {
            Fail(model, off);
            return;
        }
        if (Halts(model, off, front, op, dt))
        {
            if (!ordered && op.NoSupplyS >= NoSupplyS) Fail(model, off);
            return;
        }
        float step = dt * Math.Clamp(WarSupplyLogic.GetOffensiveSupplyFactor(model, off, front), 0.5f, 1.2f);
        op.PhaseS += step;
        MaybeInvokeAiOps(model, GetSideState(off.Side), off);
        if (applyDomainCombat) ApplyOffensiveCombat(model, off, step);
        if (ArePathObjectivesCaptured(model, off))
        {
            StandDown(off, WarOffensivePhase.Cooldown);
            return;
        }

        model.TryGetZone(GetCurrentTargetZoneId(model, off), out Zone target);
        Attackers attackers = Measure(model, off, target);
        float odds = townsOnly ? 1f : Odds(model, off.Side, target, attackers.Strength);
        if (op.TargetId != target.Id)
        {
            if (op.TargetId != 0 && !townsOnly)
            {
                // A town is taken. The next one is another attack, and only a good one is worth it.
                if (!ordered && (attackers.FarthestM > WarAttackRules.MaxMarchM || !HasRoadInto(model, front, target.Id) ||
                    Remembered(model, off.Side, target) <= 0f || odds < WarAttackRules.NeededOdds(front.Aggressiveness, 0f)))
                {
                    StandDown(off, WarOffensivePhase.Cooldown);
                    return;
                }
                // The force stays together, whatever roads it came by; those who are still behind it start anew.
                for (int i = 0; i < model.Groups.Count; i++)
                {
                    GroupRecord rec = RecordOf(model.Groups[i]);
                    if (Attacks(model.Groups[i], off)) rec.LinkId = 0;
                    else if (rec.AttackId == off.Id) rec.AttackId = 0;
                }
            }
            Commit(model, off, front, target);
            for (int i = 0; i < force.Count; i++)
                if (Free(force[i]) && RecordOf(force[i]).AttackId != off.Id) Follow(force[i], off);
            if (op.TargetId != 0 && IsDeserted(model, off, ordered))
            {
                StandDown(off, WarOffensivePhase.Cooldown);
                return;
            }
            GoFor(off, op, target, attackers);
        }

        float readiness = townsOnly ? AverageFrontStrikeReadiness(model, off.Side, off.FrontId) : attackers.Readiness;
        float limit = AttackMaxDurationS > 0f ? AttackMaxDurationS : op.LimitS;
        bool taking = AttackMaxDurationS <= 0f && target.CandidateOwner == off.Side && target.CaptureHoldSeconds > 0f;
        op.LowOddsS = odds < WarAttackRules.LostOdds && !ordered ? op.LowOddsS + dt : 0f;
        if (readiness <= ExhaustedReadinessThreshold || op.LowOddsS >= WarAttackRules.LostOddsS || (op.PhaseS >= limit && !taking))
        {
            Fail(model, off);
            return;
        }
        off.Progress = Zone.Clamp01(op.PhaseS / MathF.Max(1f, limit));
        if (townsOnly || model.GameTime < op.NextCallAt) return;
        op.NextCallAt = model.GameTime + FeedEveryS;
        SurveyRoads(model, off.Side);
        SendIn(model, off, target);
        if (odds < 1f || attackers.Strength < 0.6f * op.FirstStrength) CallReserve(model, off, front, target);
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

    private void StepRest(WarModel model, Offensive off, Operation op, float dt)
    {
        off.BuildUpRemainingS = MathF.Max(0f, off.BuildUpRemainingS - dt);
        if (off.BuildUpRemainingS > 0f) return;
        if (off.Phase == WarOffensivePhase.Exhausted)
        {
            StandDown(off, WarOffensivePhase.Cooldown);
            return;
        }
        Close(model, off);
        SidePlannerState st = GetSideState(off.Side);
        st.NextPlanAt = MathF.Min(st.NextPlanAt, model.GameTime + 1f);
    }

    private void StandDown(Offensive off, WarOffensivePhase phase)
    {
        off.Phase = phase;
        off.Wait = WarAttackWait.None;
        off.BuildUpRemainingS = phase == WarOffensivePhase.Exhausted ? ExhaustedDurationS : CooldownDurationS;
        if (phase == WarOffensivePhase.Cooldown) off.Progress = 1f;
    }

    /// <summary>The attack did not take its town, and nobody tries the same again for a while.</summary>
    private void Fail(WarModel model, Offensive off)
    {
        failedAt[(off.Side, GetCurrentTargetZoneId(model, off))] = model.GameTime;
        StandDown(off, WarOffensivePhase.Exhausted);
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
        FlushOrders(model);
    }

    /// <summary>Strikes an operation off. Groups that were held back or rested for its sake belong to the front again.</summary>
    private void Close(WarModel model, Offensive off)
    {
        operations.Remove(off.Id);
        GetSideState(off.Side).LooksSince = model.GameTime;
        model.RemoveOffensive(off.Id);
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (g.Side != off.Side || !WarAttackRules.IsCombat(g.Template) || !Free(g)) continue;
            if (g.FrontId == off.FrontId && g.Mission == WarGroupMission.Fallback)
                Order(g, WarGroupMission.Frontline, g.FrontId, g.FrontSlotIndex, g.TargetZoneId);
            else if (g.Mission == WarGroupMission.Reserve && RecordOf(g).LeftAttack == off.Id && IsPlayerSeated(g.Side))
                Order(g, WarGroupMission.Frontline, off.FrontId, model.AssignStickyFrontSlot(off.FrontId, g.Side, g.Id), g.TargetZoneId);
        }
    }

    /// <summary>What stops an operation whatever its groups do; its clock stands still meanwhile.</summary>
    private static bool Halts(WarModel model, Offensive off, Front front, Operation op, float dt)
    {
        off.Wait = !front.ExecutePlan ? WarAttackWait.Paused
            : WarTheaterRules.IsFrontPlanFrozen(model, front.Id) ? WarAttackWait.HqFrozen
            : WarSupplyLogic.GetOffensiveSupplyFactor(model, off, front) < WarSupplyLogic.StallSupplyThreshold ? WarAttackWait.Supply
            : WarAttackWait.None;
        op.NoSupplyS = off.Wait == WarAttackWait.Supply ? op.NoSupplyS + dt : 0f;
        return off.Wait != WarAttackWait.None;
    }

    /// <summary>Whether a group stands where it was sent, or has met the enemy so near to it that it cannot get there without attacking.</summary>
    private bool IsInPlace(WarModel model, BattleGroup g) => model.GameTime - RecordOf(g).MovedAt >= OrderReadS &&
        g.ToGoM <= (g.Activity is WarGroupActivity.Deploy or WarGroupActivity.Fight or WarGroupActivity.Assault ? InContactM : WarAttackRules.InPlaceM);

    private static bool Attacks(BattleGroup g, Offensive off) =>
        g.Side == off.Side && g.FrontId == off.FrontId && g.Mission == WarGroupMission.Frontline && CanFight(g);

    /// <summary>Nobody takes part any more. Towns alone fight without groups, and an air assault a player ordered brings its own troops.</summary>
    private bool IsDeserted(WarModel model, Offensive off, bool ordered)
    {
        if (TownsOnly(model) || (off.IsAirAssault && ordered)) return false;
        for (int i = 0; i < model.Groups.Count; i++)
            if (Attacks(model.Groups[i], off)) return false;
        return true;
    }

    private static bool IsAttacking(WarModel model, BattleGroup g)
    {
        for (int i = 0; i < model.Offensives.Count; i++)
            if (model.Offensives[i].Phase == WarOffensivePhase.Attack && Attacks(g, model.Offensives[i])) return true;
        return false;
    }

    private Attackers Measure(WarModel model, Offensive off, Zone target)
    {
        var sum = new Attackers();
        ahead.Clear();
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (!Attacks(g, off)) continue;
            float strength = WarAttackRules.Strength(g);
            bool there = IsInPlace(model, g);
            if (there) sum.InPlace += strength;
            else sum.Coming += strength;
            // Nobody waits for reinforcements; they count from when they are there.
            if (!there && RecordOf(g).AttackId != off.Id) continue;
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
    private void SendBeatenToRear(WarModel model, Offensive off)
    {
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (g.Side != off.Side || g.FrontId != off.FrontId || g.Mission != WarGroupMission.Frontline || g.AliveCount <= 0 ||
                g.Activity != WarGroupActivity.Withdraw || !WarAttackRules.IsCombat(g.Template) || !Free(g)) continue;
            RecordOf(g).LeftAttack = off.Id;
            Rest(model, g);
        }
    }

    /// <summary>The attack goes without those who are far behind.</summary>
    private void HoldBackStragglers(WarModel model, Offensive off)
    {
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (!Attacks(g, off) || !Free(g)) continue;
            if (g.ToGoM > InContactM) Follow(g, off);
            else RecordOf(g).AttackId = off.Id;
        }
    }

    /// <summary>Lets a group come up to the line first; SendIn sends it after the attack from there.</summary>
    private void Follow(BattleGroup g, Offensive off)
    {
        RecordOf(g).AttackId = off.Id;
        Order(g, WarGroupMission.Fallback, g.FrontId, g.FrontSlotIndex, g.TargetZoneId);
    }

    /// <summary>Groups that came to the front since, or that a new border put there, keep out of the attack.</summary>
    private void HoldBackOthers(WarModel model, Offensive off)
    {
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (Attacks(g, off) && Free(g) && RecordOf(g).AttackId != off.Id)
                Order(g, WarGroupMission.Fallback, g.FrontId, g.FrontSlotIndex, g.TargetZoneId);
        }
    }

    /// <summary>Sends in the groups that have come up behind the attack.</summary>
    private void SendIn(WarModel model, Offensive off, Zone target)
    {
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (g.Side != off.Side || g.FrontId != off.FrontId || g.Mission != WarGroupMission.Fallback || !CanFight(g) || !Free(g)) continue;
            GroupRecord rec = RecordOf(g);
            if (rec.AttackId == off.Id && !rec.Worn && RoadOf(g)?.Theirs.Id == target.Id && IsInPlace(model, g))
                Order(g, WarGroupMission.Frontline, g.FrontId, g.FrontSlotIndex, g.TargetZoneId);
        }
    }

    /// <summary>Calls the nearest reserve up behind an attack that runs low.</summary>
    private void CallReserve(WarModel model, Offensive off, Front front, Zone target)
    {
        BattleGroup best = null;
        Road way = null;
        float bestM = WarAttackRules.ReachM;
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (g.Side != off.Side || g.Mission != WarGroupMission.Reserve || !CanFight(g) || !Free(g)) continue;
            GroupRecord rec = RecordOf(g);
            Road road = WayInto(g, target, IsOrdered(front), out float metres);
            if (road == null || rec.Worn || rec.LeftAttack == off.Id ||
                metres > bestM || (metres == bestM && best != null && g.Id > best.Id)) continue;
            best = g;
            bestM = metres;
            way = road;
        }
        if (best == null) return;
        RecordOf(best).AttackId = off.Id;
        PostOn(model, best, front, way.Link.Id, way.Ours, WarGroupMission.Fallback);
    }

    // ---- What the panel says ---------------------------------------------------------------------------------------

    private bool UpdateFrontSentences(WarModel model)
    {
        bool changed = false;
        for (int i = 0; i < model.Fronts.Count; i++)
        {
            Front front = model.Fronts[i];
            (string verb, int zoneId, string why, int percent) = Describe(model, front);
            if (!sentences.TryGetValue(front.Id, out var said) || said.Verb != verb || said.ZoneId != zoneId || said.Why != why || said.Percent != percent)
            {
                string text = zoneId == 0 ? verb : $"{verb} -> {ZoneName(model, zoneId)}";
                if (why != null) text += ": " + (percent >= 0 ? $"{percent}% {why}" : why);
                sentences[front.Id] = said = (verb, zoneId, why, percent, text);
            }
            if (string.Equals(front.PlanSentence, said.Text, StringComparison.Ordinal)) continue;
            front.PlanSentence = said.Text;
            changed = true;
        }
        return changed;
    }

    /// <summary>What a front does and what it waits for. No clocks: the text goes to every client when it changes.</summary>
    private (string Verb, int ZoneId, string Why, int Percent) Describe(WarModel model, Front front)
    {
        if (WarTheaterRules.IsFrontPlanFrozen(model, front.Id)) return ("HQ FROZEN", 0, null, -1);
        Offensive off = WarOrders.ActiveOperation(model, front);
        if (off == null) return DescribeIdle(model, front);
        if (off.Phase == WarOffensivePhase.Exhausted) return ("REGROUPING", 0, null, -1);
        if (off.Phase == WarOffensivePhase.Cooldown) return ("HOLD", 0, null, -1);
        string verb = off.Phase == WarOffensivePhase.BuildUp ? "STAGING" : front.Posture == WarPosture.Breakthrough ? "BREAKTHROUGH" : "ATTACKING";
        int percent = off.Wait == WarAttackWait.Assembling && off.Assembled < 0.95f ? (int)(off.Assembled * 10f) * 10 : -1;
        string why = percent >= 0 ? "IN PLACE" : off.Wait switch
        {
            WarAttackWait.Supply => "LOW SUPPLY",
            WarAttackWait.Readiness => "LOW READINESS",
            WarAttackWait.Odds => "WAITING FOR ODDS",
            _ => null,
        };
        return (verb, GetCurrentTargetZoneId(model, off), why, percent);
    }

    private (string Verb, int ZoneId, string Why, int Percent) DescribeIdle(WarModel model, Front front)
    {
        if (front.IsFallbackLine) return ("FALLBACK LINE", 0, null, -1);
        WarDirective plan = front.Directive;
        if (plan.Intent == WarIntent.Secure)
            return ("QUEUED", plan.ObjectiveId,
                WarOrders.BuildPathToZone(model, front.Side, front, plan.ObjectiveId).Length == 0 ? "OUT OF REACH"
                : heldBack.TryGetValue(front.Id, out string held) ? held
                : WarSupplyLogic.CanAfford(model, front.Side, WarSupplyLogic.OffensiveLaunchCost) ? null : "LOW WAR POOL", -1);
        if (front.Posture == WarPosture.Breakthrough) return ("BREAKTHROUGH", 0, null, -1);
        if (front.Posture == WarPosture.FallBack || plan.Intent == WarIntent.Withdraw) return ("FALL BACK", 0, null, -1);
        return (plan.Intent == WarIntent.Advance ? "ADVANCE" : "HOLD", 0, null, -1);
    }

    private static string ZoneName(WarModel model, int zoneId) =>
        model.TryGetZone(zoneId, out Zone zone) && !string.IsNullOrEmpty(zone.Name) ? zone.Name : $"Zone {zoneId}";
}
