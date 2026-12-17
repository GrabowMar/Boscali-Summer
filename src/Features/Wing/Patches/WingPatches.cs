using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using NuclearOption.Networking;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Ai.Tactical;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Wing.Configuration;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Presentation;
using BoscaliSummer.Features.Wing.Presentation.Wmc;
using BoscaliSummer.Features.Wing.Runtime;

#pragma warning disable IDE0051

namespace BoscaliSummer.Features.Wing.Patches;

internal static class PatchManifest
{
    internal static readonly string[] Expected =
    {
        "Runway.IsAvailableForTakeoff",
        "Aircraft.StartEjectionSequence",
        "Pilot.SwitchState",
        "AIPilotLandingState.TouchedDown",
        "Pilot.ApplyDamage",
        "Missile.SetAimpoint",
        "FlareEjector.Fire",
        "RadarJammer.Fire",
        "PilotDismounted.OnStartServer",
        "PilotDismounted.UnitDisabled",
        "PilotDismounted.SetPilotState",
        "PilotDismounted.Capture",
        "Aircraft.UserCode_RpcJettisonCanopy_1196305304",
        "GameManager.FinishGame",
        "CombatAI.ChooseHQTarget",
        "AIPilotCombatModes.UseMissiles",
        "AIPilotCombatModes.FlyToTarget",
        "AIPilotCombatModes.RunEvadeMode",
        "DynamicMap.MapControls",
        "UnitMapIcon.ClickIcon",
        "MapIcon.UpdateColor",
        "UnitMapIcon.UpdateColor",
        "UnitMapIcon.SetIcon",
        "UnitMapIcon.UpdateIcon",
        "DynamicMap.ShouldShowAirbase",
        "HUDUnitMarker.UpdateColor",
        "Unit.RecordDamage",
        "Aircraft.FilterInputs",
    };

    internal static void Verify()
    {
        try
        {
            var harmony = new Harmony(Plugin.PluginGuid + ".module.wing");
            var names = new List<string>();
            foreach (MethodBase m in harmony.GetPatchedMethods())
                if (m != null) names.Add(m.DeclaringType?.Name + "." + m.Name);
            names.Sort(StringComparer.Ordinal);
            WingLog.Logger?.LogInfo($"Harmony patches installed: count={names.Count}");
            WingLog.Verbose($"Harmony patched {names.Count} method(s) for Wing: {string.Join(", ", names)}");
            foreach (string want in Expected)
                if (!names.Contains(want)) WingLog.Logger?.LogWarning($"Expected Harmony patch missing: {want}");
        }
        catch (Exception e) { WingLog.Logger?.LogWarning("[Patches] Wing patch inventory check failed: " + e.Message); }
    }
}

[HarmonyPatch(typeof(Unit), nameof(Unit.RecordDamage))]
internal static class SquadDamagePatch
{
    private static void Postfix(Unit __instance, PersistentID lastDamagedBy, float damageAmount)
    {
        try
        {
            if (MissionProfile.AllowsModule("squad") && GameAccess.IsServer() && SquadRuntime.Active != null)
                SquadRuntime.Active.RecordDamage(__instance, lastDamagedBy, damageAmount);
        }
        catch (Exception e) { PatchGuard.Report("Squad.RecordDamage", e); }
    }
}

internal static class SquadKillPatch
{
    internal static void RecordKill(Unit unit)
    {
        if (MissionProfile.AllowsModule("squad") && GameAccess.IsServer() && SquadRuntime.Active != null)
            SquadRuntime.Active.RecordKill(unit);
    }
}

[HarmonyPatch(typeof(Pilot), nameof(Pilot.ApplyDamage))]
internal static class SquadPilotDeathPatch
{
    private static void Prefix(Pilot __instance, out Player __state)
    {
        __state = null;
        try
        {
            __state = !MissionProfile.AllowsModule("squad") || __instance == null || __instance.dead || __instance.aircraft == null
                ? null : __instance.aircraft.Player;
        }
        catch (Exception e) { PatchGuard.Report("Squad.PilotDeathPrefix", e); }
    }

    private static void Postfix(Pilot __instance, Player __state)
    {
        try
        {
            if (MissionProfile.AllowsModule("squad") && GameAccess.IsServer() && __state != null && __instance != null && __instance.dead && SquadRuntime.Active != null)
                SquadRuntime.Active.RecordPilotDeath(__state, __instance);
        }
        catch (Exception e) { PatchGuard.Report("Squad.PilotDeathPostfix", e); }
    }
}

[HarmonyPatch(typeof(Aircraft), nameof(Aircraft.FilterInputs))]
internal static class AircraftEngineMapPatch
{
    private static void Postfix(Aircraft __instance)
    {
        try
        {
            if (!MissionProfile.AllowsModule("progression") || (WingSettings.Instance != null && !WingSettings.Instance.ProgressionEnabled.Value)) return;
            ProgressionManager manager = ProgressionRuntime.Active;
            if (manager == null || !manager.HasTunes || __instance == null) return;
            float limit = PlaneEngineMap.ThrottleCeiling(manager.TuneFor(__instance));
            if (limit >= 1f) return;
            ControlInputs inputs = __instance.GetInputs();
            if (inputs != null && inputs.throttle > limit) inputs.throttle = limit;
        }
        catch (Exception e) { PatchGuard.Report("Progression.EngineMap", e); }
    }
}

[HarmonyPatch(typeof(HUDUnitMarker), "UpdateColor")]
internal static class WingHudTintUpdateColorPatch
{
    [HarmonyPostfix]
    private static void Postfix(HUDUnitMarker __instance)
    {
        try { if (__instance != null && MissionProfile.AllowsModule("wing")) WingHudTint.Apply(__instance); }
        catch (Exception e) { PatchGuard.Report("Wing.HudTint", e); }
    }
}

[HarmonyPatch]
internal static class WingMapIconColorPatch
{
    [HarmonyPrepare]
    private static bool Prepare() =>
        GameRefs.UiRefs.MapIconUpdateColor != null ||
        GameRefs.UiRefs.UnitMapIconUpdateColor != null ||
        GameRefs.UiRefs.UnitMapIconSetIcon != null ||
        GameRefs.UiRefs.UnitMapIconUpdateIcon != null;

    [HarmonyTargetMethods]
    private static IEnumerable<MethodBase> TargetMethods()
    {
        if (GameRefs.UiRefs.MapIconUpdateColor != null) yield return GameRefs.UiRefs.MapIconUpdateColor;
        if (GameRefs.UiRefs.UnitMapIconUpdateColor != null) yield return GameRefs.UiRefs.UnitMapIconUpdateColor;
        if (GameRefs.UiRefs.UnitMapIconSetIcon != null) yield return GameRefs.UiRefs.UnitMapIconSetIcon;
        if (GameRefs.UiRefs.UnitMapIconUpdateIcon != null) yield return GameRefs.UiRefs.UnitMapIconUpdateIcon;
    }

    [HarmonyPostfix]
    private static void Postfix(MapIcon __instance)
    {
        try
        {
            if (MissionProfile.AllowsModule("wing") && __instance is UnitMapIcon u && u != null && WingMarkers.RoleOf(u.unit, out _, out _) != WingMarkers.Role.None)
                WingMapTint.Apply(u);
        }
        catch (Exception e) { PatchGuard.Report("Wing.MapIconColor", e); }
    }
}

[HarmonyPatch(typeof(DynamicMap), "ShouldShowAirbase")]
internal static class WingShowAirbasePatch
{
    [HarmonyPostfix]
    internal static void Postfix(ref bool __result)
    {
        try
        {
            if (__result || !MissionProfile.AllowsModule("wing")) return;
            if (WmcPanel.Instance != null && WmcPanel.Instance.Visible) { __result = true; return; }
            WingService w = WingService.Instance;
            if (w == null) return;
            foreach (WingMember m in w.Members) if (m.Recovery != null) { __result = true; return; }
        }
        catch (Exception e) { PatchGuard.Report("Wing.ShowAirbase", e); }
    }
}

[HarmonyPatch(typeof(DynamicMap), "MapControls")]
internal static class WmcMapControlsPatch
{
    [HarmonyPrefix]
    private static bool Prefix(DynamicMap __instance)
    {
        try
        {
            if (!MissionProfile.AllowsModule("wing")) return true;
            bool run = !WmcMapInput.ConsumesNow();
            if (run) WmcMap.Apply(__instance);
            return run;
        }
        catch (Exception e) { PatchGuard.Report("Wing.MapControls", e); return true; }
    }
}

[HarmonyPatch(typeof(UnitMapIcon), nameof(UnitMapIcon.ClickIcon))]
internal static class WmcMapClickIconPatch
{
    [HarmonyPrefix]
    private static bool Prefix(UnitMapIcon __instance, MapIcon.ClickSource clickSource)
    {
        try { return !MissionProfile.AllowsModule("wing") || !WmcMapSelection.Take(__instance, clickSource); }
        catch (Exception e) { PatchGuard.Report("Wing.MapClickIcon", e); return true; }
    }
}

[HarmonyPatch(typeof(AIPilotLandingState), "TouchedDown")]
internal static class BounceGuard
{
    public static float BounceHeight = 6f;
    public static int Held { get; private set; }

    private static bool Prefix(AIPilotLandingState __instance, bool checkMode)
    {
        try
        {
            if (!MissionProfile.AllowsModule("wing") || checkMode || WingService.Instance == null || __instance == null) return true;
            Aircraft a = __instance.aircraft;
            if (a == null || a.radarAlt <= 1f || a.radarAlt > BounceHeight) return true;
            if (!WingService.Instance.Landing(a)) return true;
            if (Held++ % 50 == 0)
                WingLog.Logger?.LogInfo($"[Recovery] bounce held on the runway: radar alt {a.radarAlt:0.0}, speed {a.speed:0}, " +
                                       $"takeoff speed {a.GetAircraftParameters().takeoffSpeed:0}");
            return false;
        }
        catch (Exception e) { PatchGuard.Report("Wing.BounceGuard", e); return true; }
    }
}

[HarmonyPatch(typeof(Aircraft), nameof(Aircraft.StartEjectionSequence))]
internal static class EjectGuard
{
    private static readonly HashSet<Aircraft> logged = new HashSet<Aircraft>();
    public static int Blocked { get; private set; }

    private static bool Prefix(Aircraft __instance)
    {
        try
        {
            if (__instance == null || !MissionProfile.AllowsModule("wing")) return true;
            if (logged.Count >= 64) logged.RemoveWhere(a => a == null);
            if (SpawnService.Instance != null && SpawnService.Instance.IsPending(__instance) && !__instance.disabled)
            {
                Blocked++;
                if (logged.Add(__instance))
                {
                    string unitName = __instance.definition != null ? __instance.definition.unitName : __instance.name;
                    WingLog.Logger?.LogWarning($"[Ground] blocked a native ejection of {unitName} still spawning in");
                }
                return false;
            }
            if (WingService.Instance == null || !WingService.Instance.ProtectsFromEjection(__instance)) return true;
            WingService.Instance.EjectionBlocked(__instance);
            Blocked++;
            if (logged.Add(__instance))
            {
                string unitName = __instance.definition != null ? __instance.definition.unitName : __instance.name;
                WingLog.Logger?.LogWarning($"[Ground] blocked a native ejection of {unitName} under ground supervision");
            }
            return false;
        }
        catch (Exception e) { PatchGuard.Report("Wing.EjectGuard", e); return true; }
    }
}

[HarmonyPatch(typeof(Airbase.Runway), nameof(Airbase.Runway.IsAvailableForTakeoff))]
internal static class RunwayLockPatch
{
    private static void Postfix(Airbase.Runway __instance, Aircraft querier, ref bool __result)
    {
        try { if (__result && MissionProfile.AllowsModule("wing") && FieldRegistry.LockedAgainst(__instance, querier)) __result = false; }
        catch (Exception e) { PatchGuard.Report("Wing.RunwayLock", e); }
    }
}

[HarmonyPatch(typeof(Pilot), nameof(Pilot.SwitchState))]
internal static class SwitchStateGuard
{
    public static int Redirected { get; private set; }
    private static bool faulted;

    private static void Prefix(Pilot __instance, ref PilotBaseState state)
    {
        if (!MissionProfile.AllowsModule("wing")) return;
        WingService wing = WingService.Instance;
        if (wing == null || __instance == null || wing.Members.Count == 0) return;
        PilotBaseState asked = state;
        try
        {
            WingMember member = wing.MemberOf(__instance.aircraft);
            if (member == null || member.Released || !ReferenceEquals(member.Pilot, __instance) ||
                ReferenceEquals(state, __instance.playerState) || !member.CanControl) return;
            PilotBaseState ours = wing.LeaveNativeLanding(__instance, state) ?? wing.LeaveNativeCombat(__instance, state);
            if (ours != null && !ReferenceEquals(ours, state)) { state = ours; Redirected++; }
        }
        catch (Exception e)
        {
            state = asked;
            if (!faulted) { faulted = true; WingLog.Logger?.LogError("[Native] state switch supervision failed (the game's switch goes ahead): " + e); }
            return;
        }
        try { wing.TraceSwitch(__instance, asked, state); }
        catch (Exception e) { ModLog.WarnOnce("Wing.TraceSwitch", e); }
    }
}

[HarmonyPatch(typeof(Missile), nameof(Missile.SetAimpoint))]
internal static class WingLuckPatch
{
    [HarmonyPrefix]
    private static void Prefix(Missile __instance, ref GlobalPosition aimPoint)
    {
        try
        {
            if (MissionProfile.AllowsModule("wing") || MissionProfile.AllowsModule("squad"))
                WingSurvivalPerks.BiasGuidance(__instance, ref aimPoint);
        }
        catch (Exception e) { PatchGuard.Report("Wing.Luck", e); }
    }
}

[HarmonyPatch(typeof(FlareEjector), nameof(FlareEjector.Fire))]
internal static class WingFlareReflexPatch
{
    [HarmonyPrefix]
    internal static void Prefix(FlareEjector __instance, ref float ___ejectionInterval, out float? __state)
    {
        __state = ___ejectionInterval;
        try
        {
            if (__instance != null && (MissionProfile.AllowsModule("wing") || MissionProfile.AllowsModule("squad")) &&
                WingSurvivalPerks.Has(__instance.aircraft, PilotPerk.Countermeasures)) ___ejectionInterval *= 0.5f;
        }
        catch (Exception e) { PatchGuard.Report("Wing.FlareReflex", e); }
    }

    [HarmonyFinalizer]
    internal static void Finalizer(ref float ___ejectionInterval, float? __state) { if (__state.HasValue) ___ejectionInterval = __state.Value; }
}

[HarmonyPatch(typeof(RadarJammer), nameof(RadarJammer.Fire))]
internal static class WingEcmSpecialistPatch
{
    [HarmonyPrefix]
    internal static void Prefix(RadarJammer __instance, ref float ___jammingIntensity, out float? __state)
    {
        __state = ___jammingIntensity;
        try
        {
            if (__instance != null && (MissionProfile.AllowsModule("wing") || MissionProfile.AllowsModule("squad")) &&
                WingSurvivalPerks.Has(__instance.aircraft, PilotPerk.Countermeasures)) ___jammingIntensity *= 2.0f;
        }
        catch (Exception e) { PatchGuard.Report("Wing.EcmSpecialist", e); }
    }

    [HarmonyFinalizer]
    internal static void Finalizer(ref float ___jammingIntensity, float? __state) { if (__state.HasValue) ___jammingIntensity = __state.Value; }
}

[HarmonyPatch]
internal static class WingKillMessagePatch
{
    private static bool Prepare() => TargetMethod() != null;
    private static MethodBase TargetMethod() => NativeRpc.KillMessage();
    [HarmonyPrefix]
    private static void Prefix(PersistentID killerID, PersistentID killedID)
    {
        try { if (MissionProfile.AllowsModule("wing")) WingKillCredit.Credit(killerID, killedID); }
        catch (Exception e) { PatchGuard.Report("Wing.KillMessage", e); }
    }
}

[HarmonyPatch(typeof(Pilot), nameof(Pilot.ApplyDamage))]
internal static class WingPilotFatalDamagePatch
{
    [HarmonyPrefix]
    private static void Prefix(Pilot __instance, ref float pierceDamage, ref float blastDamage,
        ref float fireDamage, ref float impactDamage, ref float ___hitPoints, PilotIndex ___pilotNumber)
    {
        try
        {
            if (__instance == null) return;
            if (___pilotNumber.IsPrimary && !__instance.dead && !__instance.ejected &&
                (MissionProfile.AllowsModule("wing") || MissionProfile.AllowsModule("squad")))
                WingSurvivalPerks.ProtectPilotDamage(__instance.aircraft, ref pierceDamage, ref blastDamage, ref fireDamage, ref impactDamage);
            if (!MissionProfile.AllowsModule("wing") || !___pilotNumber.IsPrimary || __instance.dead || __instance.ejected ||
                ___hitPoints - (pierceDamage + blastDamage + fireDamage + impactDamage) >= 0f) return;
            WingPilot pilot = WingPilotRoster.Of(__instance.aircraft);
            if (pilot == null) return;
            pilot.LossCause = ((pierceDamage > 0f ? "Projectile + " : "") + (blastDamage > 0f ? "Explosion + " : "") +
                (fireDamage > 0f ? "Fire + " : "") + (impactDamage > 0f ? "Impact / collision + " : "")).TrimEnd(' ', '+');
        }
        catch (Exception e) { PatchGuard.Report("Wing.PilotFatalDamage", e); }
    }
}

[HarmonyPatch]
internal static class WingPilotKillerPatch
{
    private static bool Prepare() => TargetMethod() != null;
    private static MethodBase TargetMethod() => NativeRpc.KillMessage();
    [HarmonyPrefix]
    private static void Prefix(PersistentID killerID, PersistentID killedID)
    {
        try { if (MissionProfile.AllowsModule("wing")) WingPilotRoster.RecordKiller(killedID, killerID); }
        catch (Exception e) { PatchGuard.Report("Wing.PilotKiller", e); }
    }
}

[HarmonyPatch(typeof(PilotDismounted), "OnStartServer")]
internal static class SurvivorSpawnPatch
{
    [HarmonyPrefix] private static void Prefix(PilotDismounted __instance) { try { if (MissionProfile.AllowsModule("wing")) WingSearchAndRescue.Track(__instance); } catch (Exception e) { PatchGuard.Report("Wing.SurvivorTrack", e); } }
    [HarmonyPostfix] private static void Postfix(PilotDismounted __instance) { try { if (MissionProfile.AllowsModule("squad")) WingSquad.OnSurvivorSpawn(__instance); } catch (Exception e) { PatchGuard.Report("Squad.SurvivorSpawn", e); } }
}

[HarmonyPatch(typeof(PilotDismounted), nameof(PilotDismounted.SetPilotState))]
internal static class SurvivorStatePatch
{
    [HarmonyPostfix] private static void Postfix(PilotDismounted __instance) { try { WingSquad.OnSurvivorStateOrDisable(__instance); } catch (Exception e) { PatchGuard.Report("Squad.SurvivorState", e); } }
}

[HarmonyPatch(typeof(PilotDismounted), nameof(PilotDismounted.UnitDisabled))]
internal static class SurvivorDisabledPatch
{
    [HarmonyPostfix] private static void Postfix(PilotDismounted __instance) { try { WingSquad.OnSurvivorStateOrDisable(__instance); } catch (Exception e) { PatchGuard.Report("Squad.SurvivorDisabled", e); } }
}

[HarmonyPatch(typeof(PilotDismounted), nameof(PilotDismounted.Capture))]
internal static class SurvivorCapturePatch
{
    [HarmonyPostfix] private static void Postfix(PilotDismounted __instance, Unit capturingUnit) { try { WingSquad.OnSurvivorCapture(__instance, capturingUnit); } catch (Exception e) { PatchGuard.Report("Squad.SurvivorCapture", e); } }
}

[HarmonyPatch(typeof(CombatAI), nameof(CombatAI.ChooseHQTarget))]
internal static class AceTargetPatch
{
    [HarmonyPostfix]
    private static void Postfix(Unit searcher, List<WeaponStation> stationList, ref CombatAI.TargetSearchResults __result)
    {
        try { if (MissionProfile.AllowsModule("squad")) WingSquad.TrySelectTarget(searcher, stationList, ref __result); }
        catch (Exception e) { PatchGuard.Report("Squad.AceTarget", e); }
    }
}

[HarmonyPatch]
internal static class WingTakeoverPatches
{
    [ThreadStatic] private static int playerLossDepth;

    internal static void EnterLossSuppression() => playerLossDepth++;
    internal static void ExitLossSuppression() => playerLossDepth--;

    [HarmonyPrefix, HarmonyPatch(typeof(Pilot), nameof(Pilot.ApplyDamage))]
    private static void BeforePilotDamage(Pilot __instance, float pierceDamage, float blastDamage,
        float fireDamage, float impactDamage, float ___hitPoints, PilotIndex ___pilotNumber, out bool __state)
    {
        float damage = pierceDamage + blastDamage + fireDamage + impactDamage;
        __state = MissionProfile.AllowsModule("wing") && ___pilotNumber.IsPrimary && !__instance.dead && !__instance.ejected &&
                  ___hitPoints - damage < 0f && GameManager.IsLocalAircraft(__instance.aircraft) && WingTakeover.CanSuppressPlayerLoss();
        if (__state) playerLossDepth++;
    }

    [HarmonyFinalizer, HarmonyPatch(typeof(Pilot), nameof(Pilot.ApplyDamage))]
    private static Exception AfterPilotDamage(Exception __exception, bool __state) { if (__state) playerLossDepth--; return __exception; }

    [HarmonyPrefix, HarmonyPatch(typeof(GameManager), nameof(GameManager.FinishGame))]
    private static bool BeforeFinishGame(GameResolution resolution)
    { if (!MissionProfile.AllowsModule("wing") || resolution != GameResolution.Defeat || playerLossDepth <= 0) return true; WingTakeover.MarkDefeatSuppressed(); return false; }
}

[HarmonyPatch]
internal static class WingTakeoverCanopyPatch
{
    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyTargetMethod]
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.AircraftRpcJettisonCanopy;

    [HarmonyPrefix]
    private static void BeforeCanopyJettison(Aircraft __instance, out bool __state)
    {
        __state = MissionProfile.AllowsModule("wing") && GameManager.IsLocalAircraft(__instance) && WingTakeover.CanSuppressPlayerLoss();
        if (__state) WingTakeoverPatches.EnterLossSuppression();
    }

    [HarmonyFinalizer]
    private static Exception AfterCanopyJettison(Exception __exception, bool __state)
    {
        if (__state) WingTakeoverPatches.ExitLossSuppression();
        return __exception;
    }
}

[HarmonyPatch(typeof(CombatAI), nameof(CombatAI.ChooseHQTarget))]
internal static class WingTargetPatch
{
    private static readonly List<WeaponStation> filtered = new List<WeaponStation>(16);
    private static bool confirmed;

    internal static void Reset() => filtered.Clear();

    private static void Prefix(Unit searcher, ref List<WeaponStation> stationList)
    {
        try
        {
            if (MissionProfile.AllowsModule("wing") && searcher is Aircraft a && WingService.Instance != null &&
                WingService.Instance.FilterStations(a, stationList, filtered)) stationList = filtered;
        }
        catch (Exception e) { PatchGuard.Report("Wing.TargetPrefix", e); }
    }

    private static void Postfix(Unit searcher, List<WeaponStation> stationList, ref CombatAI.TargetSearchResults __result)
    {
        try
        {
            if (!MissionProfile.AllowsModule("wing") || !(searcher is Aircraft a) || stationList == null || WingService.Instance == null) return;
            WingService wing = WingService.Instance;
            if (!confirmed && ReferenceEquals(stationList, filtered)) { confirmed = true; WingLog.Verbose("[Wing] target choice: the filtered station list reaches the postfix"); }
            Unit target = wing.AssignedTarget(a);
            if (target == null) { if (__result.target != null) wing.Spread(a, stationList, ref __result); wing.Veto(a, ref __result); return; }
            WingMember m = wing.MemberOf(a);
            if (target.disabled || a.NetworkHQ == null || m == null || !wing.AllowsTarget(m, target)) { wing.Veto(a, ref __result); return; }
            WingDoctrine doctrine = wing.DoctrineFor(m);
            TrackingInfo tracking = a.NetworkHQ.GetTrackingData(target.persistentID);
            if (tracking == null || !a.NetworkHQ.IsTargetPositionAccurate(target, WingService.TargetAccuracyMetres)) { wing.Veto(a, ref __result); return; }
            WeaponStation best = null; float opportunity = 0f;
            for (int i = 0; i < stationList.Count; i++)
            {
                WeaponStation w = stationList[i];
                if (!WingService.UsableBy(m, doctrine, w)) continue;
                float value = CombatAI.AnalyzeTarget(w, a, tracking, out _, 0f, -1f, 100f).opportunity;
                if (value <= opportunity) continue;
                opportunity = value; best = w;
            }
            if (best != null)
                __result = new CombatAI.TargetSearchResults(target, best, opportunity, __result.outOfAmmo, __result.waitingForAlliedAttacks);
            wing.Veto(a, ref __result);
        }
        catch (Exception e) { PatchGuard.Report("Wing.TargetPostfix", e); }
    }
}

[HarmonyPatch]
internal static class WingShotDisciplinePatch
{
    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyTargetMethod]
    private static MethodBase TargetMethod() => GameRefs.TheaterAndAiRefs.AiPilotCombatUseMissiles;

    private static void Prefix(AIPilotCombatModes __instance, bool checkMode)
    { if (MissionProfile.AllowsModule("wing") && !checkMode) try { WingService.HoldLongShot(__instance); } catch (Exception e) { PatchGuard.Report("Wing.HoldLongShot", e); } }
}

[HarmonyPatch]
internal static class WingFlyOffNosePatch
{
    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyTargetMethod]
    private static MethodBase TargetMethod() => GameRefs.TheaterAndAiRefs.AiPilotCombatFlyToTarget;

    private static void Postfix(AIPilotCombatModes __instance, bool checkMode)
    { if (MissionProfile.AllowsModule("wing") && checkMode) try { WingService.FlyOffNose(__instance); } catch (Exception e) { PatchGuard.Report("Wing.FlyOffNose", e); } }
}

[HarmonyPatch]
internal static class WingLastDitchPatch
{
    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyTargetMethod]
    private static MethodBase TargetMethod() => GameRefs.TheaterAndAiRefs.AiPilotCombatRunEvadeMode;

    private static void Postfix(AIPilotCombatModes __instance, ref GlobalPosition evadeDestination)
    { if (MissionProfile.AllowsModule("wing")) try { WingService.LastDitch(__instance, ref evadeDestination); } catch (Exception e) { PatchGuard.Report("Wing.LastDitch", e); } }
}
