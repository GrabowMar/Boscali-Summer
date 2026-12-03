using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;

namespace BoscaliSummer.Features.Effects.Buildings
{
    [HarmonyPatch]
    internal static class BuildingDestructPatch
    {
        private static readonly MethodInfo SpawnRubble = AccessTools.Method(typeof(MapBuilding), "SpawnDestroyedPrefab");

        private static MethodBase TargetMethod() => AccessTools.Method(typeof(MapBuilding), "Destruct");
        private static bool Prepare() => TargetMethod() != null;

        private static void Prefix(MapBuilding __instance, out BuildingDamage.DestructState __state)
        {
            __state = default;
            try
            {
                if (__instance == null) return;
                bool early = Time.timeSinceLevelLoad <= 10f;
                // A replay is the join/load loop re-applying kills that happened before we arrived.
                bool replay = early || (ReplayScope.Hooked && ReplayScope.Depth > 0);
                // Vanilla skips rubble in the first 10 s of a level, so ruins replayed on join (and early kills)
                // would be bare ground. The game's own spawn gives the same wreck, powerline cleanup and grid obstacle.
                // shortcut: synchronous inside the join loop; queue per frame if joins with hundreds of ruins hitch.
                if (early && __instance.destroyedPrefab != null && SpawnRubble != null) SpawnRubble.Invoke(__instance, null);
                if (BuildingDamage.Active != null) __state = BuildingDamage.Active.BeforeDestruct(__instance, !replay);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Effects.BuildingDestruct", e);
            }
        }

        private static void Postfix(BuildingDamage.DestructState __state)
        {
            try
            {
                if (__state.Valid && BuildingDamage.Active != null) BuildingDamage.Active.AfterDestruct(__state);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Effects.BuildingDestruct", e);
            }
        }

        // MapBuildingSet.OnStartClient is the only loop that replays earlier kills on a joining or loading peer.
        [HarmonyPatch]
        internal static class ReplayScope
        {
            internal static int Depth;
            internal static bool Hooked;

            private static MethodBase TargetMethod() => AccessTools.Method(typeof(MapBuildingSet), "OnStartClient");

            private static bool Prepare()
            {
                Hooked = TargetMethod() != null;
                return Hooked;
            }

            private static void Prefix() => Depth++;

            private static Exception Finalizer(Exception __exception)
            {
                if (Depth > 0) Depth--;
                return __exception;
            }
        }
    }
}
