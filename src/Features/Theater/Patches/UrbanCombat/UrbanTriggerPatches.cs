using System.Reflection;
using HarmonyLib;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Theater.Runtime.UrbanCombat;
using BoscaliSummer.Features.Theater.Visuals.UrbanCombat;

namespace BoscaliSummer.Features.Theater.Patches.UrbanCombat;

[HarmonyPatch(typeof(MountedTroops), nameof(MountedTroops.Fire))]
internal static class MountedTroopsFirePatch
{
    private static bool Prepare() => AccessTools.Method(typeof(MountedTroops), nameof(MountedTroops.Fire)) != null;

    private static void Postfix(MountedTroops __instance, bool __runOriginal, Unit owner, Unit target, WeaponStation weaponStation, GlobalPosition aimpoint)
    {
        if (!__runOriginal || !MissionProfile.AllowsModule("urban-combat")) return;
        AirAssaultController controller = AirAssaultController.Instance;
        if (__instance == null || controller == null) return;
        Aircraft aircraft = owner as Aircraft;
        if (aircraft == null) aircraft = __instance.GetComponentInParent<Aircraft>();
        if (aircraft != null)
            controller.DeployFromWeaponStation(aircraft, __instance, weaponStation, target, aimpoint);
    }
}

[HarmonyPatch]
internal static class AirbaseCapturePatch
{
    private static MethodBase TargetMethod() => AccessTools.Method(typeof(Airbase), "CaptureFaction");
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(Airbase __instance, FactionHQ newHQ)
    {
        if (!MissionProfile.AllowsModule("urban-combat")) return;
        if (ZoneGarrisonManager.Instance != null) ZoneGarrisonManager.Instance.ScheduleCapture(__instance, newHQ);
        InfantryEncampmentBuilder.OnAirbaseCaptured(__instance, newHQ);
    }
}

[HarmonyPatch]
internal static class GarrisonClientVisualPatch
{
    private static MethodBase TargetMethod() => AccessTools.Method(typeof(Building), "OnStartClient");
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(Building __instance)
    {
        if (MissionProfile.AllowsModule("urban-combat") && __instance != null &&
            !string.IsNullOrEmpty(__instance.NetworkUniqueName) &&
            __instance.NetworkUniqueName.StartsWith(ZoneGarrisonManager.NamePrefix, System.StringComparison.Ordinal))
        {
            GarrisonVisual.Apply(__instance);
            NestRegistry.Add(__instance);
        }
    }
}
