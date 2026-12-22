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
    private static readonly AccessTools.FieldRef<object, MissileWarning> PilotStateMissileWarningRef =
        Reflect.FieldRef<MissileWarning>(typeof(PilotBaseState), "missileWarningSystem");
    private static readonly AccessTools.FieldRef<object, PilotBaseState.FuelChecker> PilotStateFuelCheckerRef =
        Reflect.FieldRef<PilotBaseState.FuelChecker>(typeof(PilotBaseState), "fuelChecker");

    private static readonly AccessTools.FieldRef<object, List<Missile>> FixedWingMissileAlertsRef =
        Reflect.FieldRef<List<Missile>>(typeof(AIPilotCombatModes), "missileAlerts");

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
        if (!AirLobotomyBridge.TryGet(ac.persistentID, out entry) || entry.Mode != AirWingmanMode.LobotomizedFollow || entry.Flight == null)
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
        if (!AirLobotomyBridge.TryGet(ac.persistentID, out entry) || entry.Mode != AirWingmanMode.LobotomizedFollow || entry.Flight == null)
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

    /// <summary>One physics step in formation: out of a missile's way first, then to its place. False leaves the step to the game.</summary>
    internal static bool FlyInFormation(PilotBaseState state, Aircraft ac, AirFlight flight, bool rotary)
    {
        TierPilot p = PilotTierState.Of(ac);
        if (p == null && WakeIfMissileThreat(state, ac, checkFixedWingAlerts: !rotary)) return false;
        if (!ac.airborne || ac.autopilot == null || !flight.TryPlace(ac, out GlobalPosition place)) return false;
        return p != null && AiEvasion.Fly(ac, p, rotary, place) || flight.Fly(ac);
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

/// <summary>L10 Fixed-Wing: a plane in formation is flown by its <see cref="AirFlight"/>.</summary>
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
            return !AirLobotomyGuard.TryGetLobotomizedFollow(pilot, out Aircraft ac, out AirUnitLobotomyEntry entry) ||
                !AirLobotomyGuard.FlyInFormation(__instance, ac, entry.Flight, rotary: false);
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

/// <summary>L10 Rotary: a helicopter in formation is flown by its <see cref="AirFlight"/>.</summary>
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
            return !AirLobotomyGuard.TryGetLobotomizedFollow(pilot, out Aircraft ac, out AirUnitLobotomyEntry entry) ||
                !AirLobotomyGuard.FlyInFormation(__instance, ac, entry.Flight, rotary: true);
        }
        catch (Exception ex)
        {
            PatchGuard.Report("TheaterOps.AirHeloFixedUpdate", ex);
            return true;
        }
    }
}

/// <summary>
/// A package member in a fight goes for the target its flight gave it. The game would swap it every five seconds for
/// whatever scores best on the whole map.
/// </summary>
[HarmonyPatch]
internal static class AirPackageTargetPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return GameRefs.LobotomyRefs.AiPilotCombatAssessHqTargets;
        yield return GameRefs.LobotomyRefs.AiHeloCombatAssessHqTargets;
    }

    [HarmonyPrefix]
    private static bool Prefix(PilotBaseState __instance)
    {
        try
        {
            Aircraft a = __instance.aircraft;
            if (!AirLobotomyBridge.HasAny || !AirLobotomyBridge.TryGet(a.persistentID, out AirUnitLobotomyEntry entry) ||
                entry.Mode != AirWingmanMode.Engaging || !entry.AssignedTargetId.IsValid)
                return true;
            if (!UnitRegistry.TryGetUnit(entry.AssignedTargetId, out Unit target) || target == null || target.disabled)
                return false;   // the flight hands out the next one within half a second

            TrackingInfo seen = a.NetworkHQ.GetTrackingData(entry.AssignedTargetId);
            WeaponManager weapons = a.weaponManager;
            if (seen == null || weapons.currentWeaponStation != null && weapons.currentWeaponStation.SalvoInProgress) return false;
            WeaponStation station = TheaterAirDirector.BestStation(a, seen, out float opportunity, out bool waiting);
            if (station != null) weapons.currentWeaponStation = station;
            bool addToList = true;
            if (__instance is AIPilotCombatModes plane)
            {
                if (!plane.allowTargetAssessment) return false;
                plane.targetSearchResults = new CombatAI.TargetSearchResults(target, station, opportunity, station == null && !waiting, waiting);
                if (station != null) plane.currentWeaponInfo = station.WeaponInfo;
                plane.timeWithoutTarget = 0f;
                if (plane.currentTarget == target) return false;
                plane.currentTarget = target;
                plane.currentTargetTracking = seen;
            }
            else if (__instance is AIHeloCombatState helo)
            {
                if (station != null) helo.currentWeaponInfo = station.WeaponInfo;
                helo.timeWithoutTarget = 0f;
                if (helo.currentTarget == target) return false;
                helo.currentTarget = target;
                helo.targetDist = float.MaxValue;
                helo.targetAngle = 180f;
                addToList = helo.combatMode != AIHeloCombatState.CombatMode.GunshipMode;
            }
            __instance.pilot.flightInfo.EnemyContact = true;
            weapons.ClearTargetList();
            if (addToList) weapons.AddTargetList(target);
            return false;
        }
        catch (Exception ex)
        {
            PatchGuard.Report("TheaterOps.AirPackageTarget", ex);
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
