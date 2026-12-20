using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Runtime.TheaterOps;
using BoscaliSummer.Features.Theater.Runtime.War;

namespace BoscaliSummer.Features.Theater.Patches.TheaterOps;

/// <summary>
/// Pipeline 1 fire control (Turret.AssessTargetPriority): enforces HoldFire and Defensive range cap
/// for Battle Group ground units (migrated to WarGroupStance).
/// </summary>
[HarmonyPatch]
internal static class TurretStancePriorityPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.TurretAssessTargetPriority;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    [HarmonyAfter("com.marci.boscalisummer.module.aircraft")]
    private static bool Prefix(Turret __instance, Unit targetCandidate)
    {
        try
        {
            if (__instance == null || __instance.manual || !UnitLobotomyRuntime.IsServerCached || !GroundControlBridge.HasAnyControl)
                return true;

            Unit owner = __instance.attachedUnit;
            if (owner == null || UnitLobotomyRuntime.IsPossessedFast(owner.persistentID) ||
                !GroundControlBridge.TryGetControl(owner.persistentID, out GroundUnitControlEntry ctrl))
                return true;

            if (ctrl.GroupStance == WarGroupStance.HoldFire)
                return false;

            if (targetCandidate == null || targetCandidate.disabled)
                return true;

            if (ctrl.GroupStance == WarGroupStance.Defensive)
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
/// when a Battle Group unit is in HoldFire (or outside Defensive range cap).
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
            if (__instance == null || __instance.manual || !UnitLobotomyRuntime.IsServerCached || !GroundControlBridge.HasAnyControl)
                return true;

            Unit owner = __instance.attachedUnit;
            if (owner == null || UnitLobotomyRuntime.IsPossessedFast(owner.persistentID) ||
                !GroundControlBridge.TryGetControl(owner.persistentID, out GroundUnitControlEntry ctrl))
                return true;

            if (ctrl.GroupStance == WarGroupStance.HoldFire)
            {
                target = null;
                return true;
            }

            if (ctrl.GroupStance == WarGroupStance.Defensive && target != null && !(target is Missile))
            {
                float cap = GroundControlBridge.DefensiveCapFor(target, __instance.maxRange);
                Vector3 delta = target.transform.position - __instance.transform.position;
                if (delta.sqrMagnitude > cap * cap)
                    target = null;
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
            if (!UnitLobotomyRuntime.IsServerCached || !GroundControlBridge.HasAnyControl || attachedUnit == null ||
                UnitLobotomyRuntime.IsPossessedFast(attachedUnit.persistentID))
                return true;

            if (!GroundControlBridge.TryGetControl(attachedUnit.persistentID, out GroundUnitControlEntry ctrl))
                return true;

            if (ctrl.GroupStance == WarGroupStance.HoldFire)
            {
                if (__instance.trackingInfo != null)
                    __instance.Cancel(attachedUnit);
                return false;
            }

            if (ctrl.GroupStance == WarGroupStance.Defensive && __instance.target != null && !(__instance.target is Missile))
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
            if (!UnitLobotomyRuntime.IsServerCached || !GroundControlBridge.HasAnyControl ||
                analyzer == null || __result.opportunity == 0f ||
                UnitLobotomyRuntime.IsPossessedFast(analyzer.persistentID))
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
