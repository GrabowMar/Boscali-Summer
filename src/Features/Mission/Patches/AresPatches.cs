using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Features.Mission.Runtime;

namespace BoscaliSummer.Features.Mission.Patches;

internal static class AresPatches
{
    internal static readonly Type[] All =
    {
        typeof(AresUnitDamagePatch), typeof(AresAircraftDamagePatch), typeof(AresShockwavePatch),
        typeof(AresGForceDamagePatch), typeof(AresWaterDamagePatch), typeof(AresBlackoutPatch), typeof(AresFuelPatch)
    };
}

[HarmonyPatch(typeof(Unit), nameof(Unit.RpcDamage))]
internal static class AresUnitDamagePatch
{
    private static bool Prefix(Unit __instance)
    {
        try { return !AresCheats.Protects(__instance); }
        catch (Exception e) { PatchGuard.Report("Mission.AresUnitDamage", e); return true; }
    }
}

[HarmonyPatch(typeof(Aircraft), nameof(Aircraft.RpcDamage))]
internal static class AresAircraftDamagePatch
{
    private static bool Prefix(Aircraft __instance)
    {
        try { return !AresCheats.Protects(__instance); }
        catch (Exception e) { PatchGuard.Report("Mission.AresAircraftDamage", e); return true; }
    }
}

[HarmonyPatch]
internal static class AresShockwavePatch
{
    private static bool Prepare() => GameRefs.NativeCore.UnitPartTakeShockwave != null || GameRefs.NativeCore.AeroPartTakeShockwave != null;

    private static IEnumerable<MethodBase> TargetMethods()
    {
        if (GameRefs.NativeCore.UnitPartTakeShockwave != null)
            yield return GameRefs.NativeCore.UnitPartTakeShockwave;
        if (GameRefs.NativeCore.AeroPartTakeShockwave != null)
            yield return GameRefs.NativeCore.AeroPartTakeShockwave;
    }

    private static bool Prefix(UnitPart __instance)
    {
        try { return __instance == null || !AresCheats.Protects(__instance.parentUnit); }
        catch (Exception e) { PatchGuard.Report("Mission.AresShockwave", e); return true; }
    }
}

[HarmonyPatch(typeof(Pilot), nameof(Pilot.TakeGForceDamage))]
internal static class AresGForceDamagePatch
{
    private static bool Prefix(Pilot __instance)
    {
        try
        {
            return !(AresCheats.God && AresCheats.Active && __instance != null &&
                     __instance.aircraft != null && GameManager.IsLocalAircraft(__instance.aircraft));
        }
        catch (Exception e) { PatchGuard.Report("Mission.AresGForceDamage", e); return true; }
    }
}

[HarmonyPatch(typeof(Pilot), nameof(Pilot.TakeWaterDamage))]
internal static class AresWaterDamagePatch
{
    private static bool Prefix(Pilot __instance)
    {
        try
        {
            return !(AresCheats.God && AresCheats.Active && __instance != null &&
                     __instance.aircraft != null && GameManager.IsLocalAircraft(__instance.aircraft));
        }
        catch (Exception e) { PatchGuard.Report("Mission.AresWaterDamage", e); return true; }
    }
}

[HarmonyPatch(typeof(GLOC), nameof(GLOC.SimulateGLOC))]
internal static class AresBlackoutPatch
{
    private static bool Prefix(ref float __result)
    {
        try
        {
            if (!AresCheats.NoBlackout || !AresCheats.Active) return true;
            __result = 1f;
            return false;
        }
        catch (Exception e) { PatchGuard.Report("Mission.AresBlackout", e); return true; }
    }
}

[HarmonyPatch(typeof(Aircraft), nameof(Aircraft.UseFuel))]
internal static class AresFuelPatch
{
    private static void Prefix(Aircraft __instance, ref float fuelDrawn)
    {
        try
        {
            if (AresCheats.Fuel && AresCheats.Active && __instance != null && GameManager.IsLocalAircraft(__instance))
                fuelDrawn = 0f;
        }
        catch (Exception e) { PatchGuard.Report("Mission.AresFuel", e); }
    }
}
