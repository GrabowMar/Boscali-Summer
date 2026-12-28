using System;
using BoscaliSummer.Core.Ai.Flight.Control;
using BoscaliSummer.Core.Ai.Flight.Ground;
using BoscaliSummer.Core.Ai.Tactical;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Wing.Domain;

internal static class WingRecruitRules
{
    public static string Refusal(
        bool wingReady,
        bool playerFlying,
        int membersCount,
        int pendingTotal,
        int maxMembers,
        bool targetAvailable,
        bool isPlayerControlled,
        bool sameHq,
        bool alreadyMember,
        bool targetFlying,
        float radarAlt,
        float minHeight,
        bool localSim)
    {
        if (!wingReady) return "Wing Command is not ready";
        if (!playerFlying) return "Not flying";
        if (membersCount + pendingTotal >= maxMembers) return "the wing is full";
        if (!targetAvailable) return "it is no longer available";
        if (isPlayerControlled) return "a player flies it";
        if (!sameHq) return "it is not in your faction";
        if (alreadyMember) return "it is already in the wing";
        if (!targetFlying) return "it has no pilot to fly it";
        if (radarAlt < minHeight) return "it must be airborne";
        if (!localSim) return "this host does not fly it";
        return null;
    }
}

internal static class WingLeaveRules
{
    public static string Reason(
        bool released,
        bool aircraftMissing,
        bool aircraftDisabled,
        string unitState,
        bool pilotMissing,
        bool pilotDead,
        bool ejected,
        bool ours,
        string currentStateName)
    {
        if (released) return "released";
        if (aircraftMissing) return "aircraft gone";
        if (aircraftDisabled) return $"aircraft disabled ({unitState})";
        if (pilotMissing) return "no pilot";
        if (pilotDead) return "pilot dead";
        if (ejected) return "pilot ejected";
        return ours ? "unknown" : $"pilot state now {(string.IsNullOrEmpty(currentStateName) ? "none" : currentStateName)}";
    }
}

internal static class WingFormationPolicy
{
    public static FormationUse WantedUse(bool escorting, AirframeClass leaderClass) =>
        escorting ? FormationUse.Escort
        : leaderClass == AirframeClass.Rotary ? FormationUse.Rotary : FormationUse.Jet;

    public static string FallbackShape(FormationUse wanted, bool anyRotary, string rotaryDefault, string jetDefault) =>
        wanted == FormationUse.Escort ? FormationSelection.EscortDefaultId(anyRotary)
        : wanted == FormationUse.Rotary ? rotaryDefault : jetDefault;
}

internal static class WingDoctrineScope
{
    public static void ApplyAxisToElements(
        ElementRoster roster, ElementSettings settings, in WingDoctrine rootDoctrine, int element, DoctrineAxis axis, byte value)
    {
        for (int e = 1; e < ElementRoster.MaxElements; e++)
        {
            if (!roster.InUse(e)) continue;
            if (settings.HasDoctrine(e)) { if (element < 0) settings.SetDoctrine(e, settings.DoctrineOf(e, rootDoctrine).With(axis, value)); }
            else if (element == 0) settings.SetDoctrine(e, rootDoctrine);
        }
    }

    public static void ApplyProfileToElements(
        ElementRoster roster, ElementSettings settings, in WingDoctrine rootDoctrine, int element, in WingDoctrine profile)
    {
        for (int e = 1; e < ElementRoster.MaxElements; e++)
        {
            if (!roster.InUse(e)) continue;
            if (settings.HasDoctrine(e)) { if (element < 0) settings.SetDoctrine(e, profile); }
            else if (element == 0) settings.SetDoctrine(e, rootDoctrine);
        }
    }
}

internal static class WingTacticsMath
{
    public static void ClosingAndAspect(Vec3 to, Vec3 ownVel, Vec3 targetVel, out float closing, out float aspectDeg)
    {
        Vec3 rel = targetVel - ownVel;
        float d = Math.Max(to.Length, 1f);
        closing = -Vec3.Dot(rel, to / d);
        if (targetVel.SqrLength <= 1f) { aspectDeg = 180f; return; }
        if (to.SqrLength <= 1e-12f) { aspectDeg = 0f; return; }
        double denom = Math.Sqrt((double)targetVel.SqrLength * to.SqrLength);
        double cos = denom > 0.0 ? Math.Max(-1.0, Math.Min(1.0, Vec3.Dot(targetVel, -to) / denom)) : 1.0;
        aspectDeg = (float)(Math.Acos(cos) * 180.0 / Math.PI);
    }

    public static float SpreadBonus(bool isMine, bool isMateTarget, bool menacesFriend)
    {
        float bonus = isMine ? AirTactics.KeepBonus : 1f;
        if (isMateTarget) bonus *= AirTactics.PairBonus;
        if (menacesFriend) bonus *= AirTactics.CoverBonus;
        return bonus;
    }

    public static bool HoldsFormation(BehaviourId b) =>
        b == BehaviourId.StationKeep || b == BehaviourId.Rejoin || b == BehaviourId.HoldOverhead || b == BehaviourId.Trail;

    public static TransitionReason MapFromExit(TacticalExitReason r) => r switch
    {
        TacticalExitReason.Fuel => TransitionReason.Fuel,
        TacticalExitReason.NoTarget => TransitionReason.NoTarget,
        TacticalExitReason.Winchester => TransitionReason.Winchester,
        TacticalExitReason.Leash => TransitionReason.Leash,
        _ => TransitionReason.None,
    };

    public static TacticalExitReason MapToExit(TransitionReason r) => r switch
    {
        TransitionReason.Fuel => TacticalExitReason.Fuel,
        TransitionReason.NoTarget => TacticalExitReason.NoTarget,
        TransitionReason.Winchester => TacticalExitReason.Winchester,
        TransitionReason.Leash => TacticalExitReason.Leash,
        _ => TacticalExitReason.None,
    };
}

/// <summary>
/// Small rules the wing service asks: why a wingman cannot fight, react, land or fetch a downed pilot, who gives way in a
/// near collision, and top speed.
/// </summary>
internal static class WingDutyRules
{
    public static WingEventKind MapGroundEvent(GroundEventKind kind) => kind switch
    {
        GroundEventKind.Taxiing => WingEventKind.Taxiing,
        GroundEventKind.HoldingShort => WingEventKind.HoldingShort,
        GroundEventKind.LiningUp => WingEventKind.LiningUp,
        GroundEventKind.Rolling => WingEventKind.Rolling,
        GroundEventKind.Airborne => WingEventKind.Airborne,
        GroundEventKind.Rerouted => WingEventKind.Rerouted,
        GroundEventKind.Relocated => WingEventKind.Relocated,
        GroundEventKind.DepartureAborted => WingEventKind.DepartureAborted,
        GroundEventKind.Parked => WingEventKind.Parked,
        GroundEventKind.PulledAside => WingEventKind.PulledAside,
        GroundEventKind.Landed => WingEventKind.Landed,
        GroundEventKind.LandingFailed => WingEventKind.LandingFailed,
        GroundEventKind.Serviced => WingEventKind.Serviced,
        _ => WingEventKind.Reserved,
    };

    public static string CombatUnreadyReason(bool bingo, float fuel, float minFuel, float ammo) =>
        bingo || fuel <= minFuel ? "low on fuel" : ammo <= 0f ? "out of munitions" : null;

    public static string MemberCannotFightReason(bool onGround, bool recovering, bool settling, string unreadyReason) =>
        onGround ? "on the ground"
        : recovering ? "going home"
        : settling ? "landing at its point"
        : unreadyReason ?? "cannot enter combat";

    public static string MemberCannotReactReason(bool onGround, bool settling, bool recovering, bool engaged, bool inFormationState) =>
        onGround ? "on the ground"
        : settling ? "landed"
        : recovering ? "going home"
        : engaged ? "fighting"
        : !inFormationState ? "not in formation" : null;

    public static string SettleRefusal(bool hasFrame, int rotaryCount, int freeCount, int settledCount, bool cargoOnly)
    {
        if (!hasFrame) return "no formation to land from";
        if (rotaryCount == 0) return cargoOnly ? "no helicopter carries cargo" : "no helicopters in the wing";
        if (freeCount == 0) return "no helicopter free to land";
        if (settledCount == 0) return "no dry, level ground here";
        return null;
    }

    public static string RescuePickRefusal(bool hasSurvivor, int alreadyRescuingNumber, string unreachableReason) =>
        hasSurvivor ? null
        : alreadyRescuingNumber > 0 ? $"#{alreadyRescuingNumber} is already on the way"
        : unreachableReason ?? "no downed wing pilot on land";

    public static string RescueBlockReason(bool slung, float globalY, float radarAlt) =>
        slung ? "on another helicopter's sling"
        : globalY < 0.5f ? "down at sea"
        : radarAlt > 3f ? "still under the canopy" : null;

    public static Vec3 RescueStandoffDir(Vec3 toward, int side) => side switch
    {
        1 => new Vec3(toward.Z, 0f, -toward.X),
        2 => -toward,
        3 => new Vec3(-toward.Z, 0f, toward.X),
        _ => toward,
    };

    public static bool IsSimulationGap(double prevTime, double now, float dt, float minGap) =>
        !double.IsNaN(prevTime) && (now < prevTime || now - prevTime > Math.Max(dt * 1.5f, minGap));

    public static int CollisionRank(bool engaged, bool landing, int seat) => engaged || landing ? -1 : seat + 1;

    public static float EffectiveMaxSpeed(
        AirframeClass cls, float cruiseSpeed, bool afterburnerAllowed, bool hasAfterburner, float maxSpeed, float milSpeed) =>
        cls == AirframeClass.Rotary ? cruiseSpeed
        : afterburnerAllowed && hasAfterburner ? maxSpeed : milSpeed;

    public static float FirstConditionSampleDelay(int id, int maxSlots, float sampleSeconds) =>
        sampleSeconds * (1f - (id % maxSlots) / (float)maxSlots);
}
