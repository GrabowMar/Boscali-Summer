using System;
using HarmonyLib;
using NuclearOption.BuildScripts;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Gamemodes.Domain;
using BoscaliSummer.Features.Gamemodes.Runtime;

namespace BoscaliSummer.Features.Gamemodes.Patches
{
    internal static class GamemodePatches
    {
        internal static readonly Type[] Types = [typeof(GamemodeLaunchPatch), typeof(GamemodeKillPatch),
            typeof(GamemodeCargoPatch), typeof(GamemodeSpawnPhasePatch), typeof(GamemodeScorePatch),
            typeof(HeavyweightInfrastructurePatch), typeof(HeavyweightQueuedSpawnPatch)];
    }

    [HarmonyPatch(typeof(CommandLineArgParser), nameof(CommandLineArgParser.LoadMission))]
    internal static class GamemodeLaunchPatch
    {
        internal static Func<string, Mission> Resolve;

        [HarmonyAfter("com.marci.boscalisummer.module.scenario")]
        private static bool Prefix(string missionName, ref Mission __result)
        {
            const string scheme = "gamemode:";
            if (Resolve == null || missionName == null) return true;
            string id = missionName.StartsWith(scheme, StringComparison.OrdinalIgnoreCase) ? missionName.Substring(scheme.Length) : missionName;
            if (GamemodeMissionBuilder.FromId(id) == GameModeKind.None) return true;
            try
            {
                Mission mission = Resolve(id);
                if (mission == null) return true;
                __result = mission;
                return false;
            }
            catch (Exception e) { PatchGuard.Report("GamemodeLaunch", e); return true; }
        }
    }

    [HarmonyPatch(typeof(MessageManager), nameof(MessageManager.RpcKillMessage))]
    internal static class GamemodeKillPatch
    {
        private static void Prefix(MessageManager __instance, PersistentID killerID, PersistentID killedID)
        {
            if (__instance.IsServer && GamemodeRuntime.Active != null) GamemodeRuntime.Active.Kill(killerID, killedID);
        }
    }

    [HarmonyPatch(typeof(Spawner), nameof(Spawner.SpawnUnit), new[] { typeof(UnitDefinition), typeof(UnityEngine.Vector3),
        typeof(UnityEngine.Quaternion), typeof(UnityEngine.Vector3), typeof(Unit), typeof(Player) })]
    internal static class GamemodeCargoPatch
    {
        private static void Postfix(Spawner __instance, Unit __result, Unit owner, Player player)
        {
            if (__instance.IsServer && __result != null && GamemodeRuntime.Active != null) GamemodeRuntime.Active.CargoReleased(__result, owner, player);
        }
    }

    [HarmonyPatch(typeof(Airbase), nameof(Airbase.TrySpawnAircraft))]
    internal static class GamemodeSpawnPhasePatch
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(Airbase __instance, Player player, ref Airbase.TrySpawnResult __result)
        {
            if (!GamemodeRuntime.Competitive || !GameAccess.IsServer()) return true;
            if (GamemodeRuntime.CanFly && GamemodeRuntime.Active != null && GamemodeRuntime.Active.AllowsHeavyweightSpawn(__instance, player)) return true;
            __result = new Airbase.TrySpawnResult(false, null, false);
            return false;
        }
    }

    [HarmonyPatch(typeof(FactionHQ), nameof(FactionHQ.AddScore))]
    internal static class GamemodeScorePatch
    {
        private static bool Prefix() => !GamemodeRuntime.Competitive;
    }

    [HarmonyPatch(typeof(Hangar), "SpawnAircraft")]
    internal static class HeavyweightQueuedSpawnPatch
    {
        private static bool Prefix(Hangar __instance, Player player)
        {
            if (GamemodeRuntime.Kind != GameModeKind.Heavyweight) return true;
            if (GamemodeRuntime.CanFly && player != null && player.HQ == (__instance.attachedUnit != null ? __instance.attachedUnit.NetworkHQ : null) &&
                GamemodeRuntime.Active != null && GamemodeRuntime.Active.AllowsHeavyweightSpawn(__instance.parentAirbase, player)) return true;
            if (player != null && __instance.IsServer) player.RpcClearSpawnPending();
            return false;
        }
    }

    [HarmonyPatch(typeof(UnitPart), nameof(UnitPart.TakeDamage))]
    internal static class HeavyweightInfrastructurePatch
    {
        private static bool Prefix(UnitPart __instance) => GamemodeRuntime.Kind != GameModeKind.Heavyweight ||
            !(__instance.parentUnit is Building);
    }
}
