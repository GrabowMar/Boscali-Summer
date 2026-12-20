using System;
using System.Collections.Generic;
using System.Reflection;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain.TheaterOps;
using BoscaliSummer.Features.Theater.Runtime.TheaterOps;
using BoscaliSummer.Features.Theater.Runtime.War;

namespace BoscaliSummer.Features.Theater.Patches.TheaterOps;

/// <summary>
/// Shared zero-allocation helpers & guards for Fixed-Wing and Rotary AI wingman lobotomy.
/// </summary>
internal static class AirLobotomyGuard
{
    private const float MissileWakeDurationS = 12f;

    private static readonly AccessTools.FieldRef<object, Aircraft> PilotStateAircraftRef =
        Reflect.FieldRef<Aircraft>(typeof(PilotBaseState), "aircraft");
    private static readonly AccessTools.FieldRef<object, GlobalPosition> PilotStateDestinationRef =
        Reflect.FieldRef<GlobalPosition>(typeof(PilotBaseState), "destination");
    private static readonly AccessTools.FieldRef<object, MissileWarning> PilotStateMissileWarningRef =
        Reflect.FieldRef<MissileWarning>(typeof(PilotBaseState), "missileWarningSystem");
    private static readonly AccessTools.FieldRef<object, PilotBaseState.FuelChecker> PilotStateFuelCheckerRef =
        Reflect.FieldRef<PilotBaseState.FuelChecker>(typeof(PilotBaseState), "fuelChecker");

    private static readonly AccessTools.FieldRef<object, float> FixedWingTargetHeightRef =
        Reflect.FieldRef<float>(typeof(AIPilotCombatModes), "targetHeight");
    private static readonly AccessTools.FieldRef<object, List<Missile>> FixedWingMissileAlertsRef =
        Reflect.FieldRef<List<Missile>>(typeof(AIPilotCombatModes), "missileAlerts");

    private static readonly AccessTools.FieldRef<object, float> HeloDesiredHeightRef =
        Reflect.FieldRef<float>(typeof(AIHeloCombatState), "desiredHeight");
    private static readonly AccessTools.FieldRef<object, Vector3> HeloTargetVelRef =
        Reflect.FieldRef<Vector3>(typeof(AIHeloCombatState), "targetVel");

    private static readonly Action<AIPilotCombatModes> FixedWingEjectionCheckDelegate =
        BuildAction<AIPilotCombatModes>(GameRefs.LobotomyRefs.AiPilotCombatEjectionCheck, "AirLobotomy.FwEject");
    private static readonly Action<AIHeloCombatState> HeloEjectionCheckDelegate =
        BuildAction<AIHeloCombatState>(GameRefs.LobotomyRefs.AiHeloCombatEjectionCheck, "AirLobotomy.HeloEject");
    private static readonly Action<PilotBaseState> FindNearestAirbaseDelegate =
        BuildAction<PilotBaseState>(GameRefs.LobotomyRefs.PilotBaseStateFindNearestAirbase, "AirLobotomy.FindAirbase");
    private static readonly Action<AIPilotCombatModes> FixedWingChooseEvadeModeDelegate =
        BuildAction<AIPilotCombatModes>(GameRefs.LobotomyRefs.AiPilotCombatChooseEvadeMode, "AirLobotomy.ChooseEvade");
    private static readonly Action<AIHeloCombatState> HeloOn1sDelegate =
        BuildAction<AIHeloCombatState>(GameRefs.LobotomyRefs.AiHeloCombatOn1s, "AirLobotomy.HeloOn1s");
    private static readonly Func<PilotBaseState.FuelChecker, bool> FuelCheckerHasEnoughFuelDelegate =
        BuildFunc<PilotBaseState.FuelChecker, bool>(GameRefs.LobotomyRefs.FuelCheckerHasEnoughFuel, "AirLobotomy.FuelCheck");

    private static Action<T> BuildAction<T>(MethodInfo method, string key) where T : class
    {
        if (method == null) return null;
        try { return (Action<T>)Delegate.CreateDelegate(typeof(Action<T>), method); }
        catch (Exception ex)
        {
            ModLog.WarnOnce(key, ex);
            return null;
        }
    }

    private static Func<T, TResult> BuildFunc<T, TResult>(MethodInfo method, string key) where T : class
    {
        if (method == null) return null;
        try { return (Func<T, TResult>)Delegate.CreateDelegate(typeof(Func<T, TResult>), method); }
        catch (Exception ex)
        {
            ModLog.WarnOnce(key, ex);
            return null;
        }
    }

    internal static bool IsExcluded(Aircraft ac)
    {
        if (ac == null || ac.disabled) return true;
        if (ac.Player != null || ac.playerRef.Valid() || GameManager.IsLocalAircraft(ac))
            return true;
        if (UnitLobotomyRuntime.IsPossessedFast(ac.persistentID))
            return true;
        if (WingRosterState.IsMember(ac.persistentID.GetHashCode()) || WingRosterState.WingOrders.IsMember(ac))
            return true;
        return false;
    }

    internal static Aircraft ReadAircraft(PilotBaseState state) =>
        state != null && PilotStateAircraftRef != null ? PilotStateAircraftRef(state) : null;

    internal static bool TryGetLobotomizedFollow(PilotBaseState state, out Aircraft ac, out AirUnitLobotomyEntry entry)
    {
        ac = null;
        entry = default;
        if (!UnitLobotomyRuntime.AirWingmanEnabled || !UnitLobotomyRuntime.IsServerCached || !AirLobotomyBridge.HasAny)
            return false;

        ac = ReadAircraft(state);
        if (ac == null || ac.disabled) return false;
        // Check AirLobotomyBridge FIRST to fast-reject non-package aircraft before IsExcluded checks (#77 P1 #4).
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
        if (checkFixedWingAlerts && state != null && FixedWingMissileAlertsRef != null)
        {
            List<Missile> alerts = FixedWingMissileAlertsRef(state);
            if (alerts != null && alerts.Count > 0)
                return true;
        }

        MissileWarning warn = state != null && PilotStateMissileWarningRef != null
            ? PilotStateMissileWarningRef(state)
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
        if (checkFixedWingAlerts && state is AIPilotCombatModes fw && FixedWingChooseEvadeModeDelegate != null)
            FixedWingChooseEvadeModeDelegate(fw);
        else if (!checkFixedWingAlerts && state is AIHeloCombatState helo && HeloOn1sDelegate != null)
            HeloOn1sDelegate(helo);

        return true;
    }

    internal static bool RunFixedWingOn5sSafety(AIPilotCombatModes state, Aircraft ac, AirUnitLobotomyEntry entry)
    {
        if (FixedWingEjectionCheckDelegate != null)
            FixedWingEjectionCheckDelegate(state);

        if (!HasEnoughFuel(state))
        {
            entry.Mode = AirWingmanMode.Rtb;
            AirLobotomyBridge.SetEntry(ac.persistentID, in entry);
            // Populate nearestAirbase immediately so vanilla RTB switches to AILandingState without a 10 s delay (#77 #4d).
            if (FindNearestAirbaseDelegate != null)
                FindNearestAirbaseDelegate(state);
            return false;
        }
        return true;
    }

    internal static bool RunHeloOn5sSafety(AIHeloCombatState state, Aircraft ac, AirUnitLobotomyEntry entry)
    {
        if (HeloEjectionCheckDelegate != null)
            HeloEjectionCheckDelegate(state);

        if (!HasEnoughFuel(state))
        {
            entry.Mode = AirWingmanMode.Rtb;
            AirLobotomyBridge.SetEntry(ac.persistentID, in entry);
            if (FindNearestAirbaseDelegate != null)
                FindNearestAirbaseDelegate(state);
            return false;
        }
        return true;
    }

    private static bool HasEnoughFuel(PilotBaseState state)
    {
        if (state == null || PilotStateFuelCheckerRef == null || FuelCheckerHasEnoughFuelDelegate == null)
            return true;
        PilotBaseState.FuelChecker checker = PilotStateFuelCheckerRef(state);
        return checker == null || FuelCheckerHasEnoughFuelDelegate(checker);
    }

    internal static void SetDestination(PilotBaseState state, GlobalPosition dest)
    {
        if (state != null && PilotStateDestinationRef != null)
            PilotStateDestinationRef(state) = dest;
    }

    internal static void SetFixedWingHeight(AIPilotCombatModes state, float height)
    {
        if (state != null && FixedWingTargetHeightRef != null)
            FixedWingTargetHeightRef(state) = height;
    }

    internal static void SetHeloSlotState(AIHeloCombatState state, float desiredHeight, Vector3 targetVel)
    {
        if (state == null) return;
        if (HeloDesiredHeightRef != null)
            HeloDesiredHeightRef(state) = desiredHeight;
        if (HeloTargetVelRef != null)
            HeloTargetVelRef(state) = targetVel;
    }
}

/// <summary>
/// Tracks per-aircraft physics-mode cooldowns and detached-part safety checks for L11.
/// </summary>
internal static class AirSimplePhysicsState
{
    private static readonly Dictionary<PersistentID, float> lastToggleAt = new Dictionary<PersistentID, float>(64);

    internal static void Reset()
    {
        lastToggleAt.Clear();
    }

    internal static float GetLastToggle(PersistentID id) =>
        id.IsValid && lastToggleAt.TryGetValue(id, out float at) ? at : 0f;

    internal static void RecordToggle(PersistentID id, float now)
    {
        if (!id.IsValid) return;
        if (lastToggleAt.Count >= 256) lastToggleAt.Clear();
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
/// L10 Fixed-Wing: Skips ManageTarget / ThreatVector / ChooseCombatMode every 1s in LobotomizedFollow,
/// waking immediately to Engaging if a missile alert appears.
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

            if (AirLobotomyGuard.WakeIfMissileThreat(__instance, ac, checkFixedWingAlerts: true))
                return true;

            return false;
        }
        catch (Exception ex)
        {
            PatchGuard.Report("TheaterOps.AirFwOn1s", ex);
            return true;
        }
    }
}

/// <summary>
/// L10 Fixed-Wing: Drives lobotomized wingmen smoothly along their FormationCatalog slot via
/// Autopilot.AutoAim with 0-frame missile-evasion wake directly in FixedUpdateState.
/// </summary>
[HarmonyPatch]
internal static class AirFixedWingFixedUpdateLobotomyPatch
{
    private static MethodBase TargetMethod() => GameRefs.LobotomyRefs.AiPilotCombatFixedUpdate;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(AIPilotCombatModes __instance, Pilot pilot)
    {
        try
        {
            if (!AirLobotomyGuard.TryGetLobotomizedFollow(pilot, out Aircraft ac, out AirUnitLobotomyEntry entry))
                return true;

            // 0-frame missile-evasion wake (#13): never wait for 0.5s director tick on incoming missile!
            if (AirLobotomyGuard.WakeIfMissileThreat(__instance, ac, checkFixedWingAlerts: true))
                return true;

            if (!ac.airborne || ac.radarAlt < 1f || ac.autopilot == null)
                return true;

            float minAlt = Mathf.Max(ac.maxRadius + 30f, 80f);
            float targetAlt = Mathf.Clamp(entry.TargetAltitudeM > 0f ? entry.TargetAltitudeM : ac.radarAlt, minAlt, 8000f);
            float dtSlot = entry.SlotUpdatedAt > 0f ? Time.timeSinceLevelLoad - entry.SlotUpdatedAt : 0f;

            GlobalPosition acPos = ac.GlobalPosition();
            Vector3 fwd = ac.transform.forward;
            float corner = 180f;
            float landingSpd = 65f;
            if (ac.definition != null && ac.definition.aircraftParameters != null)
            {
                corner = ac.definition.aircraftParameters.cornerSpeed;
                landingSpd = ac.definition.aircraftParameters.landingSpeed;
            }

            UnitLobotomyPolicy.ComputeFixedWingSlotGuidance(
                entry.SlotWorldPos.x, entry.SlotWorldPos.y, entry.SlotWorldPos.z,
                entry.SlotVelocity.x, entry.SlotVelocity.y, entry.SlotVelocity.z,
                dtSlot,
                acPos.x, acPos.y, acPos.z,
                fwd.x, fwd.y, fwd.z,
                ac.speed,
                corner,
                landingSpd,
                out float aimX, out float aimY, out float aimZ,
                out float throttle);

            GlobalPosition aimPoint = new GlobalPosition(aimX, aimY, aimZ);
            AirLobotomyGuard.SetDestination(__instance, aimPoint);
            AirLobotomyGuard.SetFixedWingHeight(__instance, targetAlt);

            ControlInputs inputs = ac.GetInputs();
            if (inputs != null)
                inputs.throttle = throttle;

            // Always pass followTerrain: true (prevents mountain CFIT), aimVelocity: true (avoids gun-offset skew),
            // and targetVelocity: Vector3.zero (preserves wings-level upright bias in AutopilotPlane.cs:106-122).
            ac.autopilot.AutoAim(
                aimPoint,
                aimVelocity: true,
                ignoreCollisions: false,
                runwayAlign: false,
                effort: 0.35f,
                bankAllowed: 75f,
                followTerrain: true,
                altitudeHold: targetAlt,
                targetVelocity: Vector3.zero);

            return false;
        }
        catch (Exception ex)
        {
            PatchGuard.Report("TheaterOps.AirFwFixedUpdate", ex);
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

            if (AirLobotomyGuard.WakeIfMissileThreat(__instance, ac, checkFixedWingAlerts: false))
                return true;

            return false;
        }
        catch (Exception ex)
        {
            PatchGuard.Report("TheaterOps.AirHeloOn1s", ex);
            return true;
        }
    }
}

/// <summary>
/// L10 Rotary: Drives lobotomized helicopter wingmen smoothly along their FormationCatalog slot
/// via AutopilotHelo.AutoAim with velocity matching and 0-frame missile-evasion wake.
/// </summary>
[HarmonyPatch]
internal static class AirHeloFixedUpdateLobotomyPatch
{
    private static MethodBase TargetMethod() => GameRefs.LobotomyRefs.AiHeloCombatFixedUpdate;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(AIHeloCombatState __instance, Pilot pilot)
    {
        try
        {
            if (!AirLobotomyGuard.TryGetLobotomizedFollow(pilot, out Aircraft ac, out AirUnitLobotomyEntry entry))
                return true;

            // 0-frame missile-evasion wake (#13)
            if (AirLobotomyGuard.WakeIfMissileThreat(__instance, ac, checkFixedWingAlerts: false))
                return true;

            if (!ac.airborne || ac.radarAlt < 2f || ac.autopilot == null)
                return true;

            float minRadarAlt = ac.definition != null && ac.definition.aircraftParameters != null
                ? ac.definition.aircraftParameters.minimumRadarAlt
                : 30f;
            float desiredAlt = Mathf.Clamp(entry.TargetAltitudeM > 0f ? entry.TargetAltitudeM : 120f, minRadarAlt + 15f, 1000f);
            float dtSlot = entry.SlotUpdatedAt > 0f ? Time.timeSinceLevelLoad - entry.SlotUpdatedAt : 0f;
            bool isTiltwingOrVtol = ac.autopilot is AutopilotTiltwing ||
                pilot.pilotType == Pilot.PilotType.Tiltwing ||
                pilot.pilotType == Pilot.PilotType.VTOL;

            GlobalPosition acPos = ac.GlobalPosition();
            Vector3 fwd = ac.transform.forward;
            UnitLobotomyPolicy.ComputeRotarySlotAimPoint(
                isTiltwingOrVtol,
                entry.SlotWorldPos.x, entry.SlotWorldPos.y, entry.SlotWorldPos.z,
                entry.SlotVelocity.x, entry.SlotVelocity.y, entry.SlotVelocity.z,
                dtSlot,
                acPos.x, acPos.z,
                fwd.x, fwd.z,
                out float aimX, out float aimY, out float aimZ);

            GlobalPosition dest = new GlobalPosition(aimX, aimY, aimZ);
            AirLobotomyGuard.SetDestination(__instance, dest);
            AirLobotomyGuard.SetHeloSlotState(__instance, Mathf.Max(0f, desiredAlt - minRadarAlt), entry.SlotVelocity);

            ac.autopilot.AutoAim(dest, desiredAlt, Vector3.zero, entry.SlotVelocity, followTerrain: true);
            return false;
        }
        catch (Exception ex)
        {
            PatchGuard.Report("TheaterOps.AirHeloFixedUpdate", ex);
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

            bool isHuman = __instance.Player != null || __instance.playerRef.Valid() || GameManager.IsLocalAircraft(__instance);
            if (isHuman || UnitLobotomyRuntime.IsPossessedFast(__instance.persistentID))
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
            if (__instance.disabled)
            {
                __result = default;
                return false;
            }

            float now = Time.timeSinceLevelLoad;
            float minDist = UnitLobotomyRuntime.MinDistanceToPlayerMeters(__instance.GlobalPosition());
            bool allow = UnitLobotomyPolicy.EvaluateAirPhysicsMode(
                lobotomyEnabled: true,
                isPlayerOrLocal: false,
                isPossessed: false,
                currentlySimple: __instance.simplePhysics,
                disabled: __instance.disabled,
                hasDetachedParts: AirSimplePhysicsState.HasDetachedParts(__instance),
                minDistToObserverM: minDist,
                enterComplexM: UnitLobotomyRuntime.AirComplexPhysicsEnterM,
                absGForce: Mathf.Abs(__instance.gForce),
                now: now,
                lastToggleAt: AirSimplePhysicsState.GetLastToggle(__instance.persistentID),
                out bool targetSimple);

            if (!allow || targetSimple)
            {
                // CRITICAL (#13): SetPhysicsMode returns UniTask — must initialize __result before returning false.
                __result = default;
                return false;
            }

            AirSimplePhysicsState.RecordToggle(__instance.persistentID, now);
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

            bool isHuman = __instance.Player != null || __instance.playerRef.Valid() || GameManager.IsLocalAircraft(__instance);
            if (isHuman || UnitLobotomyRuntime.IsPossessedFast(__instance.persistentID))
                return;

            float minDist = UnitLobotomyRuntime.MinDistanceToPlayerMeters(__instance.GlobalPosition());
            if (minDist > enterM)
                return;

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
                lastToggleAt: AirSimplePhysicsState.GetLastToggle(__instance.persistentID),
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
