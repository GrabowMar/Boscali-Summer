using System;
using System.Linq;
using HarmonyLib;
using NuclearOption.BuildScripts;
using NuclearOption.MissionEditorScripts;
using NuclearOption.SavedMission;
using NuclearOption.SceneLoading;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Features.Maps.Runtime;

namespace BoscaliSummer.Features.Maps.Patches
{
    [HarmonyPatch(typeof(MapLoader))]
    internal static class MapLoaderListPatch
    {
        [HarmonyPrefix]
        [HarmonyPatch(nameof(MapLoader.CanLoad))]
        [HarmonyPatch(nameof(MapLoader.TryGetMapName))]
        [HarmonyPatch(nameof(MapLoader.TryResolveKey))]
        private static void Prefix(MapLoader __instance) => EnsureListed(__instance);

        internal static void EnsureListed(MapLoader loader)
        {
            try { MapCatalog.EnsureListed(loader); }
            catch (Exception e) { PatchGuard.Report("Maps.List", e); }
        }
    }

    [HarmonyPatch(typeof(MapSettingsManager), nameof(MapSettingsManager.EnableMap))]
    internal static class MapEnablePatch
    {
        private static void Prefix(MapSettingsManager __instance, string mapName)
        {
            try { MapCatalog.EnsureEnabled(__instance, mapName); }
            catch (Exception e) { PatchGuard.Report("Maps.Enable", e); }
        }
    }

    [HarmonyPatch(typeof(LevelInfo), nameof(LevelInfo.ApplyMapSettings))]
    internal static class MapGroundPatch
    {
        private static void Postfix(MapSettings mapSettings)
        {
            try { MapGround.Attach(mapSettings); }
            catch (Exception e) { PatchGuard.Report("Maps.Ground", e); }
        }
    }

    [HarmonyPatch(typeof(MissionEditorNewMenuV2), "Awake")]
    internal static class NewMissionTilesPatch
    {
        private static void Prefix(MissionEditorNewMenuV2 __instance)
        {
            try
            {
                Traverse screen = Traverse.Create(__instance);
                var loader = screen.Field("mapLoader").GetValue<MapLoader>();
                var buttons = screen.Field("mapButtons").GetValue<NewMissionMapButton[]>();
                MapCatalog.EnsureListed(loader);
                if (loader == null || buttons == null || buttons.Length == 0) return;
                var prefab = screen.Field("mapButtonPrefab").GetValue<NewMissionMapButton>();
                var list = screen.Field("mapListParent").GetValue<RectTransform>();
                NewMissionMapButton source = prefab != null ? prefab : buttons[0];
                Transform parent = list != null ? list : buttons[0].transform.parent;
                var tiles = buttons.ToList();
                for (int i = tiles.Count; i < loader.Maps.Length; i++)
                {
                    NewMissionMapButton tile = UnityEngine.Object.Instantiate(source, parent);
                    tile.name = "MapTile_" + loader.Maps[i].PrefabName;
                    tile.SetMap(loader.Maps[i]);
                    tiles.Add(tile);
                }
                screen.Field("mapButtons").SetValue(tiles.ToArray());
            }
            catch (Exception e) { PatchGuard.Report("Maps.NewMissionTiles", e); }
        }
    }

    [HarmonyPatch(typeof(Mission), "SetupAirbase")]
    internal static class MapForeignAirbasePatch
    {
        private static void Prefix(Mission __instance)
        {
            try
            {
                if (__instance?.airbases == null || MapCatalog.Loaded() == null) return;
                var lookup = FactionRegistry.airbaseLookup;
                __instance.airbases.RemoveAll(a => a != null && a.IsOverride && !a.IsAttached() && !lookup.ContainsKey(a.UniqueName));
            }
            catch (Exception e) { PatchGuard.Report("Maps.ForeignAirbases", e); }
        }
    }

    [HarmonyPatch(typeof(CommandLineArgParser), nameof(CommandLineArgParser.LoadMission))]
    internal static class MapLaunchPatch
    {
        internal static Func<string, Mission> Resolve;

        [HarmonyAfter("com.marci.boscalisummer.module.scenario", "com.marci.boscalisummer.module.gamemodes")]
        private static bool Prefix(string missionName, ref Mission __result)
        {
            if (Resolve == null || string.IsNullOrEmpty(missionName)) return true;
            try
            {
                Mission mission = Resolve(missionName);
                if (mission == null) return true;
                __result = mission;
                return false;
            }
            catch (Exception e)
            {
                PatchGuard.Report("Maps.Launch", e);
                return true;
            }
        }
    }
}
