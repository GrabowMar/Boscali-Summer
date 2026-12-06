using HarmonyLib;
using BoscaliSummer.Features.Theater.Runtime.Nation;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Theater.Runtime.HighCommand;
using System.Reflection;
using BoscaliSummer.Features.Theater.Visuals.Trenches;
using System;
using NuclearOption.Jobs;
using BoscaliSummer.Features.Theater.Runtime.Trenches;

namespace BoscaliSummer.Features.Theater.Patches;

[HarmonyPatch]
internal static class NationFactoryPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.FactoryProduceUnit;
    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix(Factory __instance) => !NationService.Manages(__instance);
}

[HarmonyPatch(typeof(FactionHQ), nameof(FactionHQ.AddConvoy))]
internal static class NationConvoyDrawPatch
{
    private static void Prefix(FactionHQ __instance, Faction.ConvoyGroup convoy) => NationService.Draw(__instance, convoy);
}

[HarmonyPatch]
internal static class NationConvoyGatePatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.PlayerCmdPurchaseConvoy;

    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix(NuclearOption.Networking.Player __instance, int convoyIndex)
    {
        FactionHQ hq = __instance != null ? __instance.HQ : null;
        if (hq == null || hq.faction == null || !hq.faction.TryGetConvoyGroup(convoyIndex, out Faction.ConvoyGroup group)) return true;
        if (NationService.Covers(hq, group)) return true;
        NationService.Refuse(__instance, NationOutcome.NotProduced);
        return false;
    }
}

[HarmonyPatch]
internal static class NationKillPatch
{
    private static System.Reflection.MethodBase TargetMethod() => BoscaliSummer.Core.Game.NativeRpc.KillMessage();

    private static void Prefix(PersistentID killerID, PersistentID killedID) => NationService.NoteKill(killerID, killedID);
}

[HarmonyPatch(typeof(Unit), nameof(Unit.RecordDamage))]
internal static class HighCommandDamagePatch
{
    private static void Postfix(Unit __instance, PersistentID lastDamagedBy)
    {
        if (GameAccess.IsServer() && MissionProfile.AllowsModule("high-command") && HighCommandManager.Active != null)
            HighCommandManager.Active.RecordDamage(__instance, lastDamagedBy);
    }
}

[HarmonyPatch]
internal static class TrenchNestClientPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.BuildingOnStartClient;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(Building __instance)
    {
        if (MissionProfile.AllowsModule("trenches")) TrenchNestVisual.Strip(__instance);
    }
}

[HarmonyPatch]
internal static class TrenchNestServerPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.BuildingOnStartServer;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(Building __instance)
    {
        if (MissionProfile.AllowsModule("trenches")) TrenchNestVisual.Strip(__instance);
    }
}

[HarmonyPatch(typeof(DetectorManager), nameof(DetectorManager.RequestLoSCheck))]
internal static class TrenchWorksDetectionPatch
{
    private static bool Prefix(Unit target) =>
        !(MissionProfile.AllowsModule("trenches") &&
          target is Scenery scenery && scenery.UniqueName != null &&
          scenery.UniqueName.StartsWith(TrenchWorks.Prefix, StringComparison.Ordinal));
}
