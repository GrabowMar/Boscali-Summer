using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Features.Mission.Domain;
using BoscaliSummer.Features.Mission.Runtime;

namespace BoscaliSummer.Features.Mission.Patches;

/// <summary>
/// The list of game patches for Fuzzball and Heavyweight: kill and cargo scoring, who may spawn what and where, no
/// factories, and no landing or ground units in Fuzzball.
/// </summary>
internal static class GamemodePatches
{
    internal static readonly Type[] Types =
    {
        typeof(GamemodeKillPatch), typeof(GamemodeCargoPatch), typeof(GamemodeTrySpawnAircraftPatch),
        typeof(GamemodeScorePatch), typeof(HeavyweightQueuedSpawnPatch),
        typeof(FuzzballAircraftListPatch), typeof(FuzzballCanSpawnPatch), typeof(FuzzballHangarsPatch),
        typeof(FuzzballDefinitionPatch), typeof(FuzzballSavedSpawnPatch),
        typeof(FuzzballCargoPatch), typeof(FuzzballUnitCargoPatch), typeof(FuzzballTroopsPatch), typeof(FuzzballDepotPatch),
        typeof(FuzzballPilotPatch), typeof(FuzzballSceneReadyPatch), typeof(CompetitiveFactoryPatch),
        typeof(FuzzballNoDeathMapPatch), typeof(FuzzballNoMoneyPatch), typeof(FuzzballNoAirbasePatch), typeof(FuzzballHuntPatch)
    };
}

[HarmonyPatch(typeof(MessageManager), nameof(MessageManager.RpcKillMessage))]
internal static class GamemodeKillPatch
{
    private static void Prefix(MessageManager __instance, PersistentID killerID, PersistentID killedID)
    {
        try
        {
            if (__instance != null && __instance.IsServer && GamemodeRuntime.Active != null)
                GamemodeRuntime.Active.Kill(killerID, killedID);
        }
        catch (Exception e) { PatchGuard.Report("Mission.GamemodeKill", e); }
    }
}

[HarmonyPatch(typeof(Spawner), nameof(Spawner.SpawnUnit), new[] { typeof(UnitDefinition), typeof(UnityEngine.Vector3),
    typeof(UnityEngine.Quaternion), typeof(UnityEngine.Vector3), typeof(Unit), typeof(Player) })]
internal static class GamemodeCargoPatch
{
    private static void Postfix(Spawner __instance, Unit __result, Unit owner, Player player)
    {
        try
        {
            if (__instance != null && __instance.IsServer && __result != null && GamemodeRuntime.Active != null)
                GamemodeRuntime.Active.CargoReleased(__result, owner, player);
        }
        catch (Exception e) { PatchGuard.Report("Mission.GamemodeCargo", e); }
    }
}

[HarmonyPatch(typeof(Airbase), nameof(Airbase.TrySpawnAircraft))]
internal static class GamemodeTrySpawnAircraftPatch
{
    [HarmonyPriority(Priority.First)]
    private static bool Prefix(Airbase __instance, Player player, AircraftDefinition definition,
        LiveryKey livery, Loadout loadout, float fuelLevel, ref Airbase.TrySpawnResult __result)
    {
        try
        {
            if (GamemodeRuntime.Competitive && GameAccess.IsServer() &&
                !(GamemodeRuntime.CanFly && GamemodeRuntime.Active != null && GamemodeRuntime.Active.AllowsHeavyweightSpawn(__instance, player)))
            {
                __result = new Airbase.TrySpawnResult(false, null, false);
                return false;
            }
            if (FuzzballFlight.Active)
            {
                __result = FuzzballFlight.Spawn(__instance, player, definition, livery, loadout, fuelLevel);
                return false;
            }
            return true;
        }
        catch (Exception e) { PatchGuard.Report("Mission.GamemodeTrySpawnAircraft", e); return true; }
    }
}

[HarmonyPatch(typeof(FactionHQ), nameof(FactionHQ.AddScore))]
internal static class GamemodeScorePatch
{
    private static bool Prefix()
    {
        try { return !GamemodeRuntime.Competitive; }
        catch (Exception e) { PatchGuard.Report("Mission.GamemodeScore", e); return true; }
    }
}

[HarmonyPatch(typeof(Hangar), "SpawnAircraft")]
internal static class HeavyweightQueuedSpawnPatch
{
    private static bool Prefix(Hangar __instance, Player player)
    {
        try
        {
            if (GamemodeRuntime.Kind != GameModeKind.Heavyweight) return true;
            if (__instance != null && GamemodeRuntime.CanFly && player != null &&
                player.HQ == (__instance.attachedUnit != null ? __instance.attachedUnit.NetworkHQ : null) &&
                GamemodeRuntime.Active != null && GamemodeRuntime.Active.AllowsHeavyweightSpawn(__instance.parentAirbase, player)) return true;
            if (player != null && __instance != null && __instance.IsServer) player.RpcClearSpawnPending();
            return false;
        }
        catch (Exception e) { PatchGuard.Report("Mission.HeavyweightQueuedSpawn", e); return true; }
    }
}

[HarmonyPatch(typeof(Airbase), nameof(Airbase.GetAvailableAircraft))]
internal static class FuzzballAircraftListPatch
{
    private static bool Prefix(Airbase __instance, ref List<AircraftDefinition> __result)
    {
        try
        {
            if (!FuzzballFlight.Active) return true;
            __result = FuzzballFlight.AircraftFor(__instance);
            return false;
        }
        catch (Exception e) { PatchGuard.Report("Mission.FuzzballAircraftList", e); return true; }
    }
}

[HarmonyPatch(typeof(Airbase), nameof(Airbase.CanSpawnAircraft))]
internal static class FuzzballCanSpawnPatch
{
    private static bool Prefix(Airbase __instance, AircraftDefinition definition, ref bool __result)
    {
        try
        {
            if (!FuzzballFlight.Active) return true;
            __result = __instance != null && !__instance.disabled && FuzzballFlight.Allowed(__instance.CurrentHQ, definition);
            return false;
        }
        catch (Exception e) { PatchGuard.Report("Mission.FuzzballCanSpawn", e); return true; }
    }
}

[HarmonyPatch(typeof(Airbase), nameof(Airbase.AnyHangarsAvailable))]
internal static class FuzzballHangarsPatch
{
    private static bool Prefix(Airbase __instance, ref bool __result)
    {
        try
        {
            if (!FuzzballFlight.Active) return true;
            __result = FuzzballFlight.AircraftFor(__instance).Count > 0;
            return false;
        }
        catch (Exception e) { PatchGuard.Report("Mission.FuzzballHangars", e); return true; }
    }
}

[HarmonyPatch(typeof(UnitDefinition), nameof(UnitDefinition.IsAllowed))]
internal static class FuzzballDefinitionPatch
{
    private static void Postfix(UnitDefinition __instance, ref bool __result)
    {
        try
        {
            if (FuzzballFlight.Active && __result && FuzzballFlight.Surface(__instance)) __result = false;
        }
        catch (Exception e) { PatchGuard.Report("Mission.FuzzballDefinition", e); }
    }
}

[HarmonyPatch(typeof(Spawner), nameof(Spawner.SpawnSavedUnit))]
internal static class FuzzballSavedSpawnPatch
{
    private static bool Prefix(SavedUnit savedUnit)
    {
        try
        {
            return !FuzzballFlight.Active ||
                savedUnit is SavedAircraft || savedUnit is SavedMissile || savedUnit is SavedScenery;
        }
        catch (Exception e) { PatchGuard.Report("Mission.FuzzballSavedSpawn", e); return true; }
    }
}

[HarmonyPatch(typeof(MountedUnit), nameof(MountedUnit.Fire))]
internal static class FuzzballCargoPatch
{
    private static bool Prefix()
    {
        try { return !FuzzballFlight.Active; }
        catch (Exception e) { PatchGuard.Report("Mission.FuzzballCargo", e); return true; }
    }
}

// 0.35 carries ground vehicles and containers in UnitCargo; MountedUnit only rail-launches aircraft.
[HarmonyPatch(typeof(UnitCargo), nameof(UnitCargo.Fire))]
internal static class FuzzballUnitCargoPatch
{
    private static bool Prefix()
    {
        try { return !FuzzballFlight.Active; }
        catch (Exception e) { PatchGuard.Report("Mission.FuzzballUnitCargo", e); return true; }
    }
}

[HarmonyPatch(typeof(MountedTroops), nameof(MountedTroops.Fire))]
internal static class FuzzballTroopsPatch
{
    private static bool Prefix()
    {
        try { return !FuzzballFlight.Active; }
        catch (Exception e) { PatchGuard.Report("Mission.FuzzballTroops", e); return true; }
    }
}

[HarmonyPatch(typeof(VehicleDepot), nameof(VehicleDepot.TrySpawnVehicle))]
internal static class FuzzballDepotPatch
{
    private static bool Prefix(ref bool __result)
    {
        try
        {
            if (!FuzzballFlight.Active) return true;
            __result = false;
            return false;
        }
        catch (Exception e) { PatchGuard.Report("Mission.FuzzballDepot", e); return true; }
    }
}

[HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SpawnEjectingPilot))]
internal static class FuzzballPilotPatch
{
    private static bool Prefix(Aircraft __instance, PilotIndex pilotNumber)
    {
        try
        {
            if (!FuzzballFlight.Active) return true;
            if (__instance != null && __instance.IsServer && __instance.pilots != null &&
                pilotNumber.InRange(__instance.pilots.Length))
                __instance.pilots[pilotNumber.Index].ejected = true;
            return false;
        }
        catch (Exception e) { PatchGuard.Report("Mission.FuzzballPilot", e); return true; }
    }
}

[HarmonyPatch(typeof(NuclearOption.SavedMission.Mission), nameof(NuclearOption.SavedMission.Mission.OnSceneLoaded))]
internal static class FuzzballSceneReadyPatch
{
    private static void Postfix()
    {
        try { FuzzballFlight.SceneReady(); }
        catch (Exception e) { PatchGuard.Report("Mission.FuzzballSceneReady", e); }
    }
}

[HarmonyPatch]
internal static class CompetitiveFactoryPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.FactoryProduce;
    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix()
    {
        try { return !GamemodeRuntime.Competitive; }
        catch (Exception e) { PatchGuard.Report("Mission.CompetitiveFactory", e); return true; }
    }
}

// The next plane comes by itself, so the game's map pop-up after a death or an ejection would only cover it.
[HarmonyPatch(typeof(Player), nameof(Player.ShowMap))]
internal static class FuzzballNoDeathMapPatch
{
    private static bool Prefix()
    {
        try { return !FuzzballFlight.Active; }
        catch (Exception e) { PatchGuard.Report("Mission.FuzzballDeathMap", e); return true; }
    }
}

// Planes are free in this mode: the money line at the top only told how it pays for them behind the scenes.
[HarmonyPatch(typeof(AllocationDisplay), nameof(AllocationDisplay.Show))]
internal static class FuzzballNoMoneyPatch
{
    private static bool Prefix()
    {
        try { return !FuzzballFlight.Active; }
        catch (Exception e) { PatchGuard.Report("Mission.FuzzballNoMoney", e); return true; }
    }
}

// Nobody lands or rearms here: without a home field the game's own low-fuel and break-off rules never send a bot back.
[HarmonyPatch(typeof(AIPilotCombatModes), nameof(AIPilotCombatModes.FindNearestAirbase))]
internal static class FuzzballNoAirbasePatch
{
    private static bool Prefix(AIPilotCombatModes __instance)
    {
        try
        {
            if (!FuzzballFlight.Active) return true;
            __instance.nearestAirbase = null;
            return false;
        }
        catch (Exception e) { PatchGuard.Report("Mission.FuzzballNoAirbase", e); return true; }
    }
}

// With nothing to shoot, the game waits 15 s and then flies the bot home (or ejects it). Here it goes looking instead.
[HarmonyPatch(typeof(AIPilotCombatModes), nameof(AIPilotCombatModes.NoTarget))]
internal static class FuzzballHuntPatch
{
    private static bool Prefix(AIPilotCombatModes __instance, bool enterMode, bool checkMode)
    {
        try { return enterMode || !checkMode || !FuzzballFlight.Hunt(__instance); }
        catch (Exception e) { PatchGuard.Report("Mission.FuzzballHunt", e); return true; }
    }
}
