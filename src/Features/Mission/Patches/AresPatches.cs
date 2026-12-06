using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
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
    private static bool Prefix(Unit __instance) => !AresCheats.Protects(__instance);
}

[HarmonyPatch(typeof(Aircraft), nameof(Aircraft.RpcDamage))]
internal static class AresAircraftDamagePatch
{
    private static bool Prefix(Aircraft __instance) => !AresCheats.Protects(__instance);
}

[HarmonyPatch]
internal static class AresShockwavePatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        if (GameRefs.NativeCore.UnitPartTakeShockwave != null)
            yield return GameRefs.NativeCore.UnitPartTakeShockwave;
        if (GameRefs.NativeCore.AeroPartTakeShockwave != null)
            yield return GameRefs.NativeCore.AeroPartTakeShockwave;
    }

    private static bool Prefix(UnitPart __instance) => !AresCheats.Protects(__instance.parentUnit);
}

[HarmonyPatch(typeof(Pilot), nameof(Pilot.TakeGForceDamage))]
internal static class AresGForceDamagePatch
{
    private static bool Prefix(Pilot __instance) =>
        !(AresCheats.Active && AresCheats.God && __instance.aircraft != null && GameManager.IsLocalAircraft(__instance.aircraft));
}

[HarmonyPatch(typeof(Pilot), nameof(Pilot.TakeWaterDamage))]
internal static class AresWaterDamagePatch
{
    private static bool Prefix(Pilot __instance) =>
        !(AresCheats.Active && AresCheats.God && __instance.aircraft != null && GameManager.IsLocalAircraft(__instance.aircraft));
}

[HarmonyPatch(typeof(GLOC), nameof(GLOC.SimulateGLOC))]
internal static class AresBlackoutPatch
{
    private static bool Prefix(ref float __result)
    {
        if (!AresCheats.Active || !AresCheats.NoBlackout) return true;
        __result = 1f;
        return false;
    }
}

[HarmonyPatch(typeof(Aircraft), nameof(Aircraft.UseFuel))]
internal static class AresFuelPatch
{
    private static void Prefix(Aircraft __instance, ref float fuelDrawn)
    {
        if (AresCheats.Active && AresCheats.Fuel && GameManager.IsLocalAircraft(__instance)) fuelDrawn = 0f;
    }
}
