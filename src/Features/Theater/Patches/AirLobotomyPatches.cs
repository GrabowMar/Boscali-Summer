using System;
using System.Collections.Generic;
using System.Reflection;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain;
using BoscaliSummer.Features.Theater.Runtime;

namespace BoscaliSummer.Features.Theater.Patches;

/// <summary>
/// Shared zero-allocation helpers & guards for Fixed-Wing and Rotary AI wingman lobotomy.
/// </summary>
internal static class AirLobotomyGuard
{
    private const float MissileWakeDurationS = 12f;

    internal static bool IsExcluded(Aircraft ac)
    {
        if (ac == null || ac.disabled) return true;
        if (ac.Player != null || ac.playerRef.Valid() || GameManager.IsLocalAircraft(ac))
            return true;
        PersistentID id = ac.persistentID;
        if (UnitLobotomyRuntime.IsPossessedFast(id))
            return true;
        if (WingRosterState.IsMember(id.GetHashCode()) || WingRosterState.WingOrders.IsMember(ac))
            return true;
        return false;
    }

    internal static Aircraft ReadAircraft(PilotBaseState state) =>
        state != null && GameRefs.LobotomyRefs.PilotBaseStateAircraftRef != null
            ? GameRefs.LobotomyRefs.PilotBaseStateAircraftRef(state)
            : null;

    internal static bool TryGetLobotomizedFollow(PilotBaseState state, out Aircraft ac, out AirUnitLobotomyEntry entry)
    {
        ac = null;
        entry = default;
        if (!UnitLobotomyRuntime.AirWingmanEnabled || !UnitLobotomyRuntime.IsServerCached || !AirLobotomyBridge.HasAny)
            return false;

        ac = ReadAircraft(state);
        if (ac == null || ac.disabled) return false;
        // Check AirLobotomyBridge FIRST to fast-reject untracked aircraft before IsExcluded checks (#77 P1 #4).
        if (!AirLobotomyBridge.TryGet(ac.persistentID, out entry) || entry.Mode != AirWingmanMode.LobotomizedFollow)
            return false;
        return !IsExcluded(ac);
    }

    internal static bool TryGetLobotomizedFollow(Pilot pilot, out Aircraft ac, out AirUnitLobotomyEntry entry)
    {
        ac = null;
        entry = default;
        if (!UnitLobotomyRuntime.AirWingmanEnabled || !UnitLobotomyRuntime.IsServerCached || !AirLobotomyBridge.HasAny)
            return false;
        if (pilot == null || pilot.dead || pilot.playerControlled)
            return false;

        ac = pilot.aircraft;
        if (ac == null || ac.disabled) return false;
        if (!AirLobotomyBridge.TryGet(ac.persistentID, out entry) || entry.Mode != AirWingmanMode.LobotomizedFollow)
            return false;
        return !IsExcluded(ac);
    }

    internal static bool HasImmediateMissileThreat(PilotBaseState state, Aircraft ac, bool checkFixedWingAlerts)
    {
        if (checkFixedWingAlerts && state is AIPilotCombatModes fw && GameRefs.LobotomyRefs.AiPilotCombatMissileAlertsRef != null)
        {
            List<Missile> alerts = GameRefs.LobotomyRefs.AiPilotCombatMissileAlertsRef(fw);
            if (alerts != null && alerts.Count > 0)
                return true;
        }

        MissileWarning warn = state != null && GameRefs.LobotomyRefs.PilotBaseStateMissileWarningRef != null
            ? GameRefs.LobotomyRefs.PilotBaseStateMissileWarningRef(state)
            : (ac != null ? ac.GetMissileWarningSystem() : null);

        if (warn != null && warn.IsWarning())
            return true;

        return false;
    }

    internal static bool WakeIfMissileThreat(PilotBaseState state, Aircraft ac, bool checkFixedWingAlerts)
    {
        if (!HasImmediateMissileThreat(state, ac, checkFixedWingAlerts))
            return false;
        if (ac != null)
            AirLobotomyBridge.WakeToEngage(ac.persistentID, MissileWakeDurationS, Time.timeSinceLevelLoad);

        // Immediately arm vanilla evade/countermeasures on frame 0 instead of waiting up to 1 s for On1sCheck (#77 #4d).
        if (checkFixedWingAlerts && state is AIPilotCombatModes fw && GameRefs.LobotomyRefs.AiPilotCombatChooseEvadeModeFn != null)
            GameRefs.LobotomyRefs.AiPilotCombatChooseEvadeModeFn(fw);
        else if (!checkFixedWingAlerts && state is AIHeloCombatState helo && GameRefs.LobotomyRefs.AiHeloCombatOn1sFn != null)
            GameRefs.LobotomyRefs.AiHeloCombatOn1sFn(helo);

        return true;
    }

    internal static bool RunFixedWingOn5sSafety(AIPilotCombatModes state, Aircraft ac, AirUnitLobotomyEntry entry)
    {
        if (GameRefs.LobotomyRefs.AiPilotCombatEjectionCheckFn != null)
            GameRefs.LobotomyRefs.AiPilotCombatEjectionCheckFn(state);

        if (!HasEnoughFuel(state))
        {
            entry.Mode = AirWingmanMode.Rtb;
            AirLobotomyBridge.SetEntry(ac.persistentID, in entry);
            // Populate nearestAirbase immediately so vanilla RTB switches to AILandingState without a 10 s delay (#77 #4d).
            if (GameRefs.LobotomyRefs.PilotBaseStateFindNearestAirbaseFn != null)
                GameRefs.LobotomyRefs.PilotBaseStateFindNearestAirbaseFn(state);
            return false;
        }
        return true;
    }

    internal static bool RunHeloOn5sSafety(AIHeloCombatState state, Aircraft ac, AirUnitLobotomyEntry entry)
    {
        if (GameRefs.LobotomyRefs.AiHeloCombatEjectionCheckFn != null)
            GameRefs.LobotomyRefs.AiHeloCombatEjectionCheckFn(state);

        if (!HasEnoughFuel(state))
        {
            entry.Mode = AirWingmanMode.Rtb;
            AirLobotomyBridge.SetEntry(ac.persistentID, in entry);
            if (GameRefs.LobotomyRefs.PilotBaseStateFindNearestAirbaseFn != null)
                GameRefs.LobotomyRefs.PilotBaseStateFindNearestAirbaseFn(state);
            return false;
        }
        return true;
    }

    private static bool HasEnoughFuel(PilotBaseState state)
    {
        if (state == null ||
            GameRefs.LobotomyRefs.PilotBaseStateFuelCheckerRef == null ||
            GameRefs.LobotomyRefs.FuelCheckerHasEnoughFuelFn == null)
        {
            return true;
        }
        PilotBaseState.FuelChecker checker = GameRefs.LobotomyRefs.PilotBaseStateFuelCheckerRef(state);
        return checker == null || GameRefs.LobotomyRefs.FuelCheckerHasEnoughFuelFn(checker);
    }
}

/// <summary>
/// Tracks per-aircraft physics-mode cooldowns and detached-part safety checks for L11.
/// </summary>
internal static class AirSimplePhysicsState
{
    private static readonly Dictionary<PersistentID, float> lastToggleAt = new Dictionary<PersistentID, float>(64);
    private static readonly List<PersistentID> expiredToggleIds = new List<PersistentID>(64);

    internal static void Reset()
    {
        lastToggleAt.Clear();
        expiredToggleIds.Clear();
    }

    internal static float GetLastToggle(PersistentID id) =>
        id.IsValid && lastToggleAt.TryGetValue(id, out float at) ? at : 0f;

    internal static void RecordToggle(PersistentID id, float now)
    {
        if (!id.IsValid) return;
        if (lastToggleAt.Count >= 256)
        {
            expiredToggleIds.Clear();
            foreach (KeyValuePair<PersistentID, float> kv in lastToggleAt)
                if (now - kv.Value > 60f || kv.Value > now + 1f) expiredToggleIds.Add(kv.Key);
            for (int i = 0; i < expiredToggleIds.Count; i++)
                lastToggleAt.Remove(expiredToggleIds[i]);
            expiredToggleIds.Clear();
            if (lastToggleAt.Count >= 512) lastToggleAt.Clear();
        }
        lastToggleAt[id] = now;
    }

    internal static bool HasDetachedParts(Aircraft ac)
    {
        if (ac == null) return true;
        if (ac.partDamageTracker != null && ac.partDamageTracker.GetDetachedRatio() > 0f)
            return true;

        List<UnitPart> parts = ac.partLookup;
        if (parts != null)
        {
            for (int i = 0; i < parts.Count; i++)
            {
                UnitPart part = parts[i];
                if (part != null && part.IsDetached())
                    return true;
            }
        }
        return false;
    }
}

/// <summary>
/// L10 Fixed-Wing: Skips FindNearestAirbase every 10s while wingman is in LobotomizedFollow.
/// </summary>
[HarmonyPatch]
internal static class AirFixedWingOn10sLobotomyPatch
{
    private static MethodBase TargetMethod() => GameRefs.LobotomyRefs.AiPilotCombatOn10s;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(AIPilotCombatModes __instance)
    {
        try
        {
            return !AirLobotomyGuard.TryGetLobotomizedFollow(__instance, out _, out _);
        }
        catch (Exception ex)
        {
            PatchGuard.Report("TheaterOps.AirFwOn10s", ex);
            return true;
        }
    }
}

/// <summary>
/// L10 Fixed-Wing: Skips AssessHQTargets every 5s while preserving EjectionCheck and FuelChecker RTB.
/// </summary>
[HarmonyPatch]
internal static class AirFixedWingOn5sLobotomyPatch
{
    private static MethodBase TargetMethod() => GameRefs.LobotomyRefs.AiPilotCombatOn5s;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(AIPilotCombatModes __instance)
    {
        try
        {
            if (!AirLobotomyGuard.TryGetLobotomizedFollow(__instance, out Aircraft ac, out AirUnitLobotomyEntry entry))
                return true;

            // Preserve ejection and fuel safety; if fuel is low, wake to vanilla so RTB proceeds cleanly.
            return !AirLobotomyGuard.RunFixedWingOn5sSafety(__instance, ac, entry);
        }
        catch (Exception ex)
        {
            PatchGuard.Report("TheaterOps.AirFwOn5s", ex);
            return true;
        }
    }
}

/// <summary>
/// L10 Fixed-Wing: Skips ManageTarget / ThreatVector / ChooseCombatMode every 1s in LobotomizedFollow. A missile sends
/// a pilot without a tier back to the game's own evasion; the others dodge it from their place in the formation.
/// </summary>
[HarmonyPatch]
internal static class AirFixedWingOn1sLobotomyPatch
{
    private static MethodBase TargetMethod() => GameRefs.LobotomyRefs.AiPilotCombatOn1s;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(AIPilotCombatModes __instance)
    {
        try
        {
            if (!AirLobotomyGuard.TryGetLobotomizedFollow(__instance, out Aircraft ac, out _))
                return true;

            return PilotTierState.Of(ac) == null &&
                AirLobotomyGuard.WakeIfMissileThreat(__instance, ac, checkFixedWingAlerts: true);
        }
        catch (Exception ex)
        {
            PatchGuard.Report("TheaterOps.AirFwOn1s", ex);
            return true;
        }
    }
}

/// <summary>
/// L10 Rotary: Skips FindNearestAirbase every 10s while helo wingman is in LobotomizedFollow.
/// </summary>
[HarmonyPatch]
internal static class AirHeloOn10sLobotomyPatch
{
    private static MethodBase TargetMethod() => GameRefs.LobotomyRefs.AiHeloCombatOn10s;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(AIHeloCombatState __instance)
    {
        try
        {
            return !AirLobotomyGuard.TryGetLobotomizedFollow(__instance, out _, out _);
        }
        catch (Exception ex)
        {
            PatchGuard.Report("TheaterOps.AirHeloOn10s", ex);
            return true;
        }
    }
}

/// <summary>
/// L10 Rotary: Skips AssessHQTargets every 5s while preserving EjectionCheck and FuelChecker RTB.
/// </summary>
[HarmonyPatch]
internal static class AirHeloOn5sLobotomyPatch
{
    private static MethodBase TargetMethod() => GameRefs.LobotomyRefs.AiHeloCombatOn5s;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(AIHeloCombatState __instance)
    {
        try
        {
            if (!AirLobotomyGuard.TryGetLobotomizedFollow(__instance, out Aircraft ac, out AirUnitLobotomyEntry entry))
                return true;

            return !AirLobotomyGuard.RunHeloOn5sSafety(__instance, ac, entry);
        }
        catch (Exception ex)
        {
            PatchGuard.Report("TheaterOps.AirHeloOn5s", ex);
            return true;
        }
    }
}

/// <summary>
/// L10 Rotary: Skips 1s combat checks while in LobotomizedFollow, waking immediately on missile warning.
/// </summary>
[HarmonyPatch]
internal static class AirHeloOn1sLobotomyPatch
{
    private static MethodBase TargetMethod() => GameRefs.LobotomyRefs.AiHeloCombatOn1s;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(AIHeloCombatState __instance)
    {
        try
        {
            if (!AirLobotomyGuard.TryGetLobotomizedFollow(__instance, out Aircraft ac, out _))
                return true;

            return PilotTierState.Of(ac) == null &&
                AirLobotomyGuard.WakeIfMissileThreat(__instance, ac, checkFixedWingAlerts: false);
        }
        catch (Exception ex)
        {
            PatchGuard.Report("TheaterOps.AirHeloOn1s", ex);
            return true;
        }
    }
}

/// <summary>
/// L11: Gates Aircraft.SetPhysicsMode(bool) so non-player AI aircraft stay in single-Rigidbody
/// simplePhysics outside AirComplexPhysicsEnterM (default 2 km, down from vanilla 15 km),
/// and NEVER revert an already-complex aircraft back to simplePhysics (avoiding vanilla's
/// AeroPart.MergeWithParent FixedJoint/Destroy(rb) NRE storm on multi-joint VTOLs & damaged airframes).
/// </summary>
[HarmonyPatch]
internal static class AirSimplePhysicsSetModePatch
{
    private static MethodBase TargetMethod() => GameRefs.LobotomyRefs.AircraftSetPhysicsMode;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(Aircraft __instance, bool simplePhysics, ref UniTask __result)
    {
        try
        {
            if (!UnitLobotomyRuntime.Enabled || !UnitLobotomyRuntime.IsServerCached || __instance == null)
                return true;

            PersistentID id = __instance.persistentID;
            bool isHuman = __instance.Player != null || __instance.playerRef.Valid() || GameManager.IsLocalAircraft(__instance);
            if (isHuman || UnitLobotomyRuntime.IsPossessedFast(id))
                return true;

            // Never revert an already-complex aircraft back to simplePhysics (prevents FixedJoint/AeroPart NRE storm).
            if (simplePhysics)
            {
                if (!__instance.simplePhysics)
                {
                    __result = default;
                    return false;
                }
                return true;
            }

            // Promoting simple -> complex: allow only undamaged, intact AI aircraft inside AirComplexPhysicsEnterM.
            if (!__instance.simplePhysics || __instance.disabled)
            {
                __result = default;
                return false;
            }

            float enterM = UnitLobotomyRuntime.AirComplexPhysicsEnterM;
            float distSq = UnitLobotomyRuntime.MinDistanceSqToPlayer(__instance.GlobalPosition());
            if (enterM <= 0f || !float.IsFinite(distSq) || distSq > UnitLobotomyRuntime.AirComplexPhysicsEnterMSq)
            {
                __result = default;
                return false;
            }

            float now = Time.timeSinceLevelLoad;
            float minDist = Mathf.Sqrt(distSq);
            bool allow = UnitLobotomyPolicy.EvaluateAirPhysicsMode(
                lobotomyEnabled: true,
                isPlayerOrLocal: false,
                isPossessed: false,
                currentlySimple: true,
                disabled: false,
                hasDetachedParts: AirSimplePhysicsState.HasDetachedParts(__instance),
                minDistToObserverM: minDist,
                enterComplexM: enterM,
                absGForce: Mathf.Abs(__instance.gForce),
                now: now,
                lastToggleAt: AirSimplePhysicsState.GetLastToggle(id),
                out bool targetSimple);

            if (!allow || targetSimple)
            {
                // CRITICAL (#13): SetPhysicsMode returns UniTask — must initialize __result before returning false.
                __result = default;
                return false;
            }

            AirSimplePhysicsState.RecordToggle(id, now);
        }
        catch (Exception ex)
        {
            PatchGuard.Report("TheaterOps.AirSimplePhysicsSetMode", ex);
        }
        return true;
    }
}

/// <summary>
/// L11: Multi-observer promotion check on Aircraft.CheckRadarAlt (0.1s) for AI aircraft currently in
/// simplePhysics. Promotes undamaged, intact AI aircraft to complex physics when close to any human
/// player/camera (<= AirComplexPhysicsEnterM), and NEVER forces complex -> simple reversion.
/// </summary>
[HarmonyPatch]
internal static class AirSimplePhysicsCheckRadarAltPatch
{
    private static MethodBase TargetMethod() => GameRefs.LobotomyRefs.AircraftCheckRadarAlt;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(Aircraft __instance)
    {
        try
        {
            if (!UnitLobotomyRuntime.Enabled || !UnitLobotomyRuntime.IsServerCached ||
                __instance == null || __instance.disabled || !__instance.simplePhysics)
            {
                return;
            }

            float enterM = UnitLobotomyRuntime.AirComplexPhysicsEnterM;
            if (enterM <= 0f)
                return;

            PersistentID id = __instance.persistentID;
            bool isHuman = __instance.Player != null || __instance.playerRef.Valid() || GameManager.IsLocalAircraft(__instance);
            if (isHuman || UnitLobotomyRuntime.IsPossessedFast(id))
                return;

            float distSq = UnitLobotomyRuntime.MinDistanceSqToPlayer(__instance.GlobalPosition());
            if (!float.IsFinite(distSq) || distSq > UnitLobotomyRuntime.AirComplexPhysicsEnterMSq)
                return;

            float minDist = Mathf.Sqrt(distSq);
            float now = Time.timeSinceLevelLoad;
            bool shouldPromote = UnitLobotomyPolicy.EvaluateAirPhysicsMode(
                lobotomyEnabled: true,
                isPlayerOrLocal: false,
                isPossessed: false,
                currentlySimple: true,
                disabled: false,
                hasDetachedParts: AirSimplePhysicsState.HasDetachedParts(__instance),
                minDistToObserverM: minDist,
                enterComplexM: enterM,
                absGForce: Mathf.Abs(__instance.gForce),
                now: now,
                lastToggleAt: AirSimplePhysicsState.GetLastToggle(id),
                out bool targetSimple);

            if (shouldPromote && !targetSimple)
            {
                // Do NOT call RecordToggle here: AirSimplePhysicsSetModePatch.Prefix records the toggle
                // synchronously and would otherwise self-cancel promotion on cooldown (#77 #5).
                __instance.SetPhysicsMode(simplePhysics: false).Forget();
            }
        }
        catch (Exception ex)
        {
            PatchGuard.Report("TheaterOps.AirSimplePhysicsCheckRadarAlt", ex);
        }
    }
}
