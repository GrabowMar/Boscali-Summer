using System;
using System.Reflection;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using BoscaliSummer.Features.Airframes.Runtime;
using HarmonyLib;

namespace BoscaliSummer.Features.Airframes.Patches;

// The VX-77's other hooks are the CB-43's (Cb43Patches); only its paint swapper and its railgun are its own.

// The railgun fires only once its lift has put it all the way down.
[HarmonyPatch]
internal static class Vx77RailSafetyPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.GunFire;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(Gun __instance)
    {
        try
        {
            // Another peer's burst is a replay: only the peer flying the aircraft decides.
            if (__instance == null || __instance.info != Vx77Weapons.RailInfo || !(__instance.attachedUnit is Aircraft ac) || !ac.LocalSim)
                return true;
            return !ac.TryGetComponent(out Vx77Systems systems) || systems.GunOut;
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Vx77RailSafetyPatch), e);
            return true;
        }
    }
}

[HarmonyPatch]
internal static class Vx77LiveryPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.UnitPartSetLivery;

    [HarmonyPrepare]
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(UnitPart __instance)
    {
        if (!MissionProfile.AllowsModule(Vx77Domain.Subsystem)) return true;
        try
        {
            if (__instance == null || !(__instance.parentUnit is Aircraft ac) || !Vx77Template.Is(ac))
                return true;
            if (ac.TryGetComponent(out Vx77LiverySwapper swapper) && swapper != null)
                swapper.SyncFromNetworkKey();
            return false;
        }
        catch (Exception e)
        {
            PatchGuard.Report(nameof(Vx77LiveryPatch), e);
            return true;
        }
    }
}
