using System;
using System.Reflection;
using HarmonyLib;
using NuclearOption.NetworkTransforms;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Support.Visuals;

namespace BoscaliSummer.Features.Support.Patches;

[HarmonyPatch]
internal static class SpaceLaunchPadArtPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.BuildingOnStartClient;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(Building __instance)
    {
        try { if (__instance != null) SpacePadArt.Attach(__instance); }
        catch (Exception e) { PatchGuard.Report("Support.SpaceLaunchPadArt", e); }
    }
}

[HarmonyPatch]
internal static class SpaceOrbitalClientStartPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.MissileOnStartClient;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(Missile __instance)
    {
        if (!SpaceAsatRocket.Is(__instance)) return;
        try { SpaceAsatRocket.Attach(__instance); }
        catch (Exception e) { PatchGuard.Report("Support.SpaceOrbitalClientStart", e); }
    }
}

[HarmonyPatch]
internal static class SpaceOrbitalDetonatePatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.MissileRpcDetonate;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyAfter("com.marci.boscalisummer.module.fire-and-destruction", "com.marci.boscalisummer.module.effects")]
    private static bool Prefix(Missile __instance, ref bool armed)
    {
        if (!SpaceAsatRocket.Is(__instance)) return true;
        try
        {
            armed = false;
            if (__instance.TryGetComponent(out SpaceAsatRocket rocket)) rocket.Hide();
            return __instance.GetYield() > 200f;
        }
        catch (Exception e) { PatchGuard.Report("Support.SpaceOrbitalDetonate", e); return true; }
    }
}

[HarmonyPatch]
internal static class SpaceOrbitalMotionPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.MissileFixedUpdate;
    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix(Missile __instance)
    {
        if (!SpaceAsatRocket.Is(__instance)) return true;
        try { if (__instance.TryGetComponent(out SpaceAsatRocket rocket)) rocket.Drive(__instance); }
        catch (Exception e) { PatchGuard.Report("Support.SpaceOrbitalMotion", e); }
        return false;
    }
}

[HarmonyPatch]
internal static class SpaceOrbitalInterceptPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.MissileInterceptPriority;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(Missile __instance, ref float __result)
    {
        try { if (SpaceAsatRocket.Is(__instance) && __instance.speed > 5f) __result = 1f; }
        catch (Exception e) { PatchGuard.Report("Support.SpaceOrbitalIntercept", e); }
    }
}

[HarmonyPatch]
internal static class SpaceOrbitalDisarmPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.MissileArm;
    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix(Missile __instance)
    {
        try { return !SpaceAsatRocket.Is(__instance); }
        catch (Exception e) { PatchGuard.Report("Support.SpaceOrbitalDisarm", e); return true; }
    }
}

[HarmonyPatch]
internal static class SpaceOrbitalSnapshotPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.MissileNetworkTransformApplySnapshot;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(MissileNetworkTransform __instance)
    {
        try { if (__instance != null && SpaceAsatRocket.Is(__instance.Missile)) SpaceAsatRocket.KeepRemoteUpright(__instance.Missile); }
        catch (Exception e) { PatchGuard.Report("Support.SpaceOrbitalSnapshot", e); }
    }
}
