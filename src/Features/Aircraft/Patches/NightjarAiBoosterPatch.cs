using HarmonyLib;
using NuclearOption.SavedMission;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Patches;

// The random pick for AI pilots never leaves a station empty, so every one of them carried the booster it never lights.
[HarmonyPatch(typeof(WeaponManager), nameof(WeaponManager.SelectAIAircraftWeapons))]
internal static class NightjarAiBoosterPatch
{
    private static void Postfix(Loadout __result)
    {
        for (int i = 0; i < __result.mounts.Count; i++)
        {
            WeaponMount pick = __result.mounts[i].WeaponMount;
            if (pick != null && pick.jsonKey == NightjarBooster.Key) __result.mounts[i] = Loadout.Mount.Empty;
        }
    }
}
