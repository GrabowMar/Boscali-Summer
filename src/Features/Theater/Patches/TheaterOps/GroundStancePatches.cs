using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Runtime.War;

namespace BoscaliSummer.Features.Theater.Patches.TheaterOps;

/// <summary>
/// Pipeline 1 fire control (Turret.AssessTargetPriority): enforces HoldFire, Defensive range cap,
/// and FocusTarget override for brigade-managed units.
/// </summary>
[HarmonyPatch]
internal static class TurretStancePriorityPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.TurretAssessTargetPriority;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    [HarmonyAfter("com.marci.boscalisummer.module.aircraft")]
    private static bool Prefix(
        Turret __instance,
        Unit targetCandidate,
        ref float priorityThreshold,
        out float __state)
    {
        __state = -1f;
        try
        {
            if (__instance == null || __instance.manual || !GameAccess.IsServer() || !GroundControlBridge.HasAnyControl)
                return true;

            Unit owner = __instance.attachedUnit;
            if (owner == null || !GroundControlBridge.TryGetControl(owner.persistentID, out GroundUnitControlEntry ctrl))
                return true;

            if (ctrl.Stance == WarBrigadeStance.HoldFire)
                return false;

            if (targetCandidate == null || targetCandidate.disabled)
                return true;

            bool isFocus = ctrl.FocusTargetId.IsValid && targetCandidate.persistentID == ctrl.FocusTargetId;
            if (isFocus)
            {
                __state = priorityThreshold;
                priorityThreshold = 0f;
                return true;
            }

            if (ctrl.Stance == WarBrigadeStance.Defensive)
            {
                if (targetCandidate is Missile) return true;
                float weaponRange = ResolveTurretMaxRange(__instance);
                float cap = GroundControlBridge.DefensiveCapFor(targetCandidate, weaponRange);
                Vector3 delta = targetCandidate.transform.position - __instance.transform.position;
                if (delta.sqrMagnitude > cap * cap)
                    return false;
            }
        }
        catch (Exception e)
        {
            PatchGuard.Report("TheaterOps.TurretStancePriority", e);
        }
        return true;
    }

    [HarmonyPostfix]
    [HarmonyAfter("com.marci.boscalisummer.module.aircraft")]
    private static void Postfix(
        Turret __instance,
        Unit targetCandidate,
        ref float priorityThreshold,
        float __state)
    {
        if (__state < 0f || __instance == null) return;
        try
        {
            if (__instance.target == targetCandidate)
                priorityThreshold = Mathf.Max(priorityThreshold, __state + 1000f);
            else if (priorityThreshold == 0f)
                priorityThreshold = __state;
        }
        catch (Exception e)
        {
            PatchGuard.Report("TheaterOps.TurretStancePriorityPost", e);
        }
    }

    private static float ResolveTurretMaxRange(Turret turret)
    {
        float best = turret.maxRange;
        WeaponStation[] stations = turret.weaponStations;
        if (stations != null)
        {
            for (int i = 0; i < stations.Length; i++)
            {
                WeaponStation ws = stations[i];
                if (ws == null || ws.WeaponInfo == null) continue;
                float r = ws.WeaponInfo.targetRequirements.maxRange;
                if (r > best) best = r;
            }
        }
        return best;
    }
}

/// <summary>
/// Pipeline 2 fire control (Turret.SetTargetFromController): clears radar-distributed targets
/// when a brigade unit is in HoldFire (or outside Defensive range cap).
/// </summary>
[HarmonyPatch]
internal static class TurretControllerStancePatch
{
    private static MethodBase TargetMethod() => GameRefs.TheaterAndAiRefs.TurretSetTargetFromController;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(Turret __instance, ref Unit target)
    {
        try
        {
            if (__instance == null || __instance.manual || !GameAccess.IsServer() || !GroundControlBridge.HasAnyControl)
                return true;

            Unit owner = __instance.attachedUnit;
            if (owner == null || !GroundControlBridge.TryGetControl(owner.persistentID, out GroundUnitControlEntry ctrl))
                return true;

            if (ctrl.Stance == WarBrigadeStance.HoldFire)
            {
                target = null;
                return true;
            }

            if (ctrl.Stance == WarBrigadeStance.Defensive && target != null && !(target is Missile))
            {
                bool isFocus = ctrl.FocusTargetId.IsValid && target.persistentID == ctrl.FocusTargetId;
                if (!isFocus)
                {
                    float cap = GroundControlBridge.DefensiveCapFor(target, __instance.maxRange);
                    Vector3 delta = target.transform.position - __instance.transform.position;
                    if (delta.sqrMagnitude > cap * cap)
                        target = null;
                }
            }
        }
        catch (Exception e)
        {
            PatchGuard.Report("TheaterOps.TurretControllerStance", e);
        }
        return true;
    }
}

/// <summary>
/// Pipeline 3 fire control (FireControl+QueuedAttack.Fire): cancels queued VLS/MLRS/SAM salvos
/// cleanly on HoldFire (and out-of-cap Defensive targets), keeping TrackingInfo.attackers balanced.
/// </summary>
[HarmonyPatch]
internal static class FireControlSalvoStancePatch
{
    private static MethodBase TargetMethod() => GameRefs.TheaterAndAiRefs.FireControlQueuedAttackFire;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(ref FireControl.QueuedAttack __instance, Unit attachedUnit)
    {
        try
        {
            if (!GameAccess.IsServer() || !GroundControlBridge.HasAnyControl || attachedUnit == null)
                return true;

            if (!GroundControlBridge.TryGetControl(attachedUnit.persistentID, out GroundUnitControlEntry ctrl))
                return true;

            if (ctrl.Stance == WarBrigadeStance.HoldFire)
            {
                if (__instance.trackingInfo != null)
                    __instance.Cancel(attachedUnit);
                return false;
            }

            if (ctrl.Stance == WarBrigadeStance.Defensive && __instance.target != null && !(__instance.target is Missile))
            {
                bool isFocus = ctrl.FocusTargetId.IsValid && __instance.target.persistentID == ctrl.FocusTargetId;
                if (!isFocus)
                {
                    float weaponRange = __instance.weaponStation != null && __instance.weaponStation.WeaponInfo != null
                        ? __instance.weaponStation.WeaponInfo.targetRequirements.maxRange
                        : 0f;
                    float cap = GroundControlBridge.DefensiveCapFor(__instance.target, weaponRange);
                    if (!FastMath.InRange(attachedUnit.GlobalPosition(), __instance.target.GlobalPosition(), cap))
                    {
                        if (__instance.trackingInfo != null)
                            __instance.Cancel(attachedUnit);
                        return false;
                    }
                }
            }
        }
        catch (Exception e)
        {
            PatchGuard.Report("TheaterOps.FireControlSalvoStance", e);
        }
        return true;
    }
}

/// <summary>
/// Shared target-scoring seam (CombatAI.AnalyzeTarget): scales opportunity by stance,
/// focus-target preference, and General/Doctrine combat weighting across all 3 firing pipelines.
/// </summary>
[HarmonyPatch]
internal static class CombatAiStanceWeightPatch
{
    private static MethodBase TargetMethod() => GameRefs.TheaterAndAiRefs.CombatAiAnalyzeTarget;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(Unit analyzer, TrackingInfo trackingInfo, ref OpportunityThreat __result)
    {
        try
        {
            if (!GameAccess.IsServer() || !GroundControlBridge.HasAnyControl ||
                analyzer == null || __result.opportunity == 0f)
                return;

            float scale = GroundControlBridge.GetOpportunityScale(analyzer, trackingInfo);
            if (scale != 1f)
                __result = new OpportunityThreat(__result.opportunity * scale, __result.threat);
        }
        catch (Exception e)
        {
            PatchGuard.Report("TheaterOps.CombatAiStanceWeight", e);
        }
    }
}
