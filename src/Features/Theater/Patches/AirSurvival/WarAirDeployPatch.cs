using System;
using System.Reflection;
using HarmonyLib;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Theater.Runtime.War;

namespace BoscaliSummer.Features.Theater.Patches.AirSurvival;

/// <summary>
/// Suppresses vanilla FactionHQ.DeployAIAircraft's solo-plane drip spawner when AirFormations
/// and Living War are active so TheaterAirDirector owns cohesive 2/4/6-ship fixed-wing and
/// helicopter formation launches.
/// </summary>
[HarmonyPatch]
internal static class WarAirDeployPatch
{
    [HarmonyTargetMethod]
    private static MethodBase Target() => GameRefs.LobotomyRefs.FactionHqDeployAiAircraft;

    [HarmonyPrepare]
    private static bool Prepare() => Target() != null;

    [HarmonyPrefix]
    private static bool Prefix(FactionHQ __instance)
    {
        try
        {
            if (!GameAccess.IsServer() || __instance == null)
                return true;

            if (!TheaterAirDirector.SuppressVanillaDeploy || !WarSpineService.Living)
                return true;

            WarSpineService spine = WarSpineService.Active;
            TheaterAirDirector director = TheaterAirDirector.Active;
            if (spine == null || !spine.HasGraph || director == null)
                return true;

            return !director.OwnsFaction(__instance);
        }
        catch (Exception ex)
        {
            PatchGuard.Report("AirSurvival.WarAirDeploy", ex);
            return true;
        }
    }
}
