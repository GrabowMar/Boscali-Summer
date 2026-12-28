using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Theater.Runtime;
using BoscaliSummer.Features.Theater.Visuals;

namespace BoscaliSummer.Features.Theater.Patches;

/// <summary>
/// Starts an infantry drop or fast-rope when a pilot fires the troop weapon station of an aircraft, by passing the game's
/// troop release to the air assault controller.
/// </summary>
[HarmonyPatch]
internal static class MountedTroopsFirePatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.MountedTroopsFire;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(MountedTroops __instance, bool __runOriginal, Unit owner, Unit target, WeaponStation weaponStation, GlobalPosition aimpoint)
    {
        try
        {
            if (!__runOriginal || !MissionProfile.AllowsModule("urban-combat")) return;
            AirAssaultController controller = AirAssaultController.Instance;
            if (__instance == null || controller == null) return;
            Aircraft aircraft = owner as Aircraft;
            if (aircraft == null) aircraft = __instance.GetComponentInParent<Aircraft>();
            if (aircraft != null)
                controller.DeployFromWeaponStation(aircraft, __instance, weaponStation, target, aimpoint);
        }
        catch (Exception e) { PatchGuard.Report("UrbanCombat.MountedTroopsFire", e); }
    }
}

[HarmonyPatch]
internal static class TroopRearmPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return GameRefs.NativeCore.UnitRpcRearm;
        yield return GameRefs.NativeCore.UnitRearmReceived;
    }

    private static bool Prepare() => GameRefs.NativeCore.UnitRpcRearm != null && GameRefs.NativeCore.UnitRearmReceived != null;

    // A host runs both targets; the second finds the squad full.
    private static void Postfix(Unit __instance)
    {
        try { AirAssaultController.RefillOnRearm(__instance); }
        catch (Exception e) { PatchGuard.Report("UrbanCombat.TroopRearm", e); }
    }
}

[HarmonyPatch]
internal static class AirbaseCapturePatch
{
    private static MethodBase TargetMethod() => GameRefs.TheaterAndAiRefs.AirbaseCaptureFaction;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(Airbase __instance, FactionHQ newHQ)
    {
        try
        {
            if (!MissionProfile.AllowsModule("urban-combat") || __instance == null) return;
            if (ZoneGarrisonManager.Instance != null) ZoneGarrisonManager.Instance.ScheduleCapture(__instance, newHQ);
            InfantryEncampmentBuilder.OnAirbaseCaptured(__instance, newHQ);
        }
        catch (Exception e) { PatchGuard.Report("UrbanCombat.AirbaseCapture", e); }
    }
}

[HarmonyPatch]
internal static class GarrisonClientVisualPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.BuildingOnStartClient;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(Building __instance)
    {
        try
        {
            if (MissionProfile.AllowsModule("urban-combat") && __instance != null &&
                !string.IsNullOrEmpty(__instance.NetworkUniqueName) &&
                __instance.NetworkUniqueName.StartsWith(ZoneGarrisonManager.NamePrefix, StringComparison.Ordinal))
            {
                GarrisonVisual.Apply(__instance);
                NestRegistry.Add(__instance);
            }
        }
        catch (Exception e) { PatchGuard.Report("UrbanCombat.GarrisonVisual", e); }
    }
}
