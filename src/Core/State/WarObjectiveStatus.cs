namespace BoscaliSummer.Core.State;

/// <summary>How an objective stands, most urgent first.</summary>
internal enum WarObjectiveState : byte
{
    /// <summary>Our town, and it is changing hands.</summary>
    UnderAttack,
    /// <summary>Our town, with known enemy strength in reach of it.</summary>
    Threatened,
    Attacking,
    Preparing,
    /// <summary>Ordered, or the staff's next choice; nothing has started.</summary>
    Planned,
    Holding,
    Target,
    Withdrawing,
    LeftAlone,
}

/// <summary>The list, the pointer text and the map all read an objective here, so they cannot disagree about it.</summary>
internal static class WarObjectiveStatus
{
    public static bool IsBeingTaken(in WarZoneView town, byte side) =>
        town.Owner == side && town.CandidateOwner != 0 && town.CandidateOwner != side && town.CaptureHoldSeconds > 0f;

    /// <summary>The attack of a side that is after this town now, or has it as its goal.</summary>
    public static bool TryAttack(in WarSnapshotView snapshot, byte side, int zoneId, out WarOffensiveView attack)
    {
        for (int i = 0; i < snapshot.Offensives.Count; i++)
        {
            attack = snapshot.Offensives[i];
            if (attack.Side != side || attack.Phase == WarOffensivePhase.Cooldown) continue;
            if (attack.GoalZoneId == zoneId ||
                (WarMapRoute.TryNext(in snapshot, side, attack.PathZoneIds, out _, out WarZoneView next) && next.Id == zoneId)) return true;
        }
        attack = default;
        return false;
    }

    /// <param name="label">The state in capitals, with the reason when something waits.</param>
    public static WarObjectiveState Read(in WarSnapshotView snapshot, in WarObjectiveView objective, out string label)
    {
        WarIntent intent = objective.Directive.Intent;
        WarMapRoute.TryZone(in snapshot, objective.ZoneId, out WarZoneView town);
        if (town.Owner == objective.Side)
        {
            if (IsBeingTaken(in town, objective.Side)) { label = "UNDER ATTACK"; return WarObjectiveState.UnderAttack; }
            if (intent == WarIntent.Withdraw) { label = "WITHDRAW"; return WarObjectiveState.Withdrawing; }
            if (objective.Pressed) { label = "THREATENED"; return WarObjectiveState.Threatened; }
            label = "HOLD";
            return WarObjectiveState.Holding;
        }
        if (TryAttack(in snapshot, objective.Side, objective.ZoneId, out WarOffensiveView attack))
        {
            bool attacking = attack.Phase == WarOffensivePhase.Attack;
            label = attacking && town.CandidateOwner == objective.Side && town.CaptureHoldSeconds > 0f
                ? "CAPTURING" : WarAttackText.Describe(attack.Phase, attack.Wait, attack.Assembled);
            return attacking ? WarObjectiveState.Attacking : WarObjectiveState.Preparing;
        }
        // The host says in the plan sentence what an attack that has not begun waits for.
        if (intent == WarIntent.Secure || objective.PlanSentence.Length > 0)
        {
            label = objective.PlanSentence.Length > 0 ? objective.PlanSentence : "ATTACK ORDERED";
            return WarObjectiveState.Planned;
        }
        label = intent == WarIntent.Hold ? "LEFT ALONE" : "TARGET";
        return intent == WarIntent.Hold ? WarObjectiveState.LeftAlone : WarObjectiveState.Target;
    }
}
