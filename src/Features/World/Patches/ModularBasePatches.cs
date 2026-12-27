using System;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.World.Runtime;

namespace BoscaliSummer.Features.World.Patches;

[HarmonyPatch(typeof(Encyclopedia), "AfterLoad", new Type[] { })]
internal static class ModularBaseEncyclopediaPatch
{
    private static void Prefix(Encyclopedia __instance)
    {
        try
        {
            if (__instance != null && __instance.ships != null)
                __instance.ships.RemoveAll(d => d != null && d.jsonKey != null &&
                    d.jsonKey.StartsWith("BS_Base_", StringComparison.Ordinal));
        }
        catch (Exception e) { PatchGuard.Report("ModularBases.EncyclopediaPrefix", e); }
    }

    [HarmonyBefore("com.nikkorap.blueprinter")]
    private static void Postfix(Encyclopedia __instance)
    {
        try { ModularBaseTemplates.EnsureDefinitions(__instance); }
        catch (Exception e) { PatchGuard.Report("ModularBases.Definitions", e); }
    }
}

[HarmonyPatch(typeof(NetworkManagerNuclearOption), "RegisterPrefabs")]
internal static class ModularBasePrefabPatch
{
    private static void Postfix()
    {
        try { ModularBaseTemplates.EnsureRegistered(force: true); }
        catch (Exception e) { PatchGuard.Report("ModularBases.RegisterPrefabs", e); }
    }
}

// Flat, Mountain, and Sea modular bases use their own structural destruction rules and must never falsely sink or capsize.
[HarmonyPatch(typeof(Ship), "CheckShipBuoyancy")]
internal static class ModularBaseAfloatPatch
{
    [HarmonyPrefix]
    private static bool Prefix(Ship __instance)
    {
        try
        {
            if (__instance == null) return true;
            return !__instance.TryGetComponent(out ModularBaseController _);
        }
        catch (Exception e) { PatchGuard.Report("ModularBases.Afloat", e); return true; }
    }
}

// Destroyed modular base ruins persist permanently for the duration of the match.
[HarmonyPatch(typeof(Ship), "WaitRemove")]
internal static class ModularBaseDespawnPatch
{
    [HarmonyPrefix]
    private static bool Prefix(Ship __instance, ref UniTask __result)
    {
        try
        {
            if (__instance == null || !__instance.TryGetComponent(out ModularBaseController _))
                return true;
            __result = default;
            return false;
        }
        catch (Exception e) { PatchGuard.Report("ModularBases.Despawn", e); return true; }
    }
}

// Nearby friendly engineering repairs feed a bounded share into the nearest standing base's finite reserve pool.
[HarmonyPatch(typeof(Building), nameof(Building.Repair), new[] { typeof(Unit), typeof(float) })]
internal static class ModularBaseRepairContributionPatch
{
    [HarmonyPostfix]
    private static void Postfix(Building __instance, float strength)
    {
        try
        {
            ModularBaseService service = ModularBaseService.Active;
            if (service == null || __instance == null || strength <= 0f) return;
            GlobalPosition gp = __instance.transform.GlobalPosition();
            byte side = FactionSideMap.SideOf(__instance);
            if (side == 0) return;
            service.TryContributeExternalRepair(new Vector3(gp.x, gp.y, gp.z), side, strength);
        }
        catch (Exception e) { PatchGuard.Report("ModularBases.RepairContribution", e); }
    }
}
