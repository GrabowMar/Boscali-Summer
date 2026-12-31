using System;
using System.Globalization;
using System.Text;
using BepInEx.Configuration;
using UnityEngine.SceneManagement;
using BoscaliSummer.Features.World.Patches;

namespace BoscaliSummer.Features.World.Runtime;

/// <summary>
/// Switches the mod's own maps on: lists their patches, the Terrain drawing setting, their missions, and the map list and
/// hash used to compare host and client.
/// </summary>
internal sealed class MapsUnit : ExtensionUnit
{
    private const int MapLayoutVersion = 2;

    private ConfigEntry<string> terrainMode;

    public override string UnitId => "maps";

    public override Type[] PatchTypes => new[]
    {
        typeof(MapLoaderListPatch),
        typeof(NewMissionTilesPatch),
        typeof(MapLaunchPatch),
        typeof(MapGroundPatch),
        typeof(MapSkyLightPatch),
        typeof(MapScenePatch),
        typeof(MapTownFallPatch),
        typeof(MapForeignAirbasePatch),
        typeof(MapAirfieldGroundPatch),
        typeof(MapAirfieldGroundClientPatch),
        typeof(MapTaxiTiltPatch),
        typeof(TaxiCornerPatch),
        typeof(TakeoffDirectionPatch),
        typeof(TaxiQueuePatch),
        typeof(LandingSpotTakenPatch),
        typeof(LandingPadSpawnPatch),
        typeof(MapTaxiRunwayExitPatch),
        typeof(MapFreeCameraDivePatch),
        typeof(MapTerrainHeightBakePatch),
        typeof(MapScatterLoadPatch),
        typeof(TreeLodPatch),
        typeof(CaveForestPatch),
        typeof(CaveBoresightPatch),
        typeof(CaveWindowPatch),
        typeof(UndergroundAirbaseCapturePatch),
        typeof(UndergroundAirbaseCaptureStrengthPatch),
        typeof(HighPadPatch),
        typeof(HighPadHoverPatch),
        typeof(RoadUnderPositionPatch),
        typeof(RoadNetworkBuildPatch),
        typeof(SpaceLightPatch),
        typeof(SpaceEyesPatch),
        typeof(SpaceSeaPatch),
    };

    protected override void ConfigureSettings(SettingsRegistry settings)
    {
        terrainMode = settings.Section("Maps").Entry("Terrain", "auto",
            "How the ground of the mod's maps is drawn: auto (the GPU terrain when this machine runs it), gpu (always; an error " +
            "is logged when it cannot), mesh (the coarse fallback mesh, for bug reports). Collision is the same in every mode.",
            new AcceptableValueList<string>("auto", "gpu", "mesh"));
    }

    public override void Install(ModuleContext ctx)
    {
        EnsureSettings(ctx.Registry);

        var missions = new MapMissions();
        PortLease<IMapRailPort> railLease = ctx.BindPortLease(MapRailState.PortSlot);
        ctx.BindState(
            () =>
            {
                MapRailHolder.BindLease(railLease);
                MapLoadPatch.BeforeLoad += MapLoaderListPatch.EnsureListed;
                BoscaliMission.ExtraGroups += missions.Groups;
                BoscaliMission.Labels += missions.Label;
                MapLaunchPatch.Resolve = missions.Launch;
                MapBuilds.Catalog = BuildCatalogString;
                MapBuilds.Hosted = () =>
                {
                    var network = GameAccess.NetworkManagerOrNull;
                    var key = network != null ? network.MapKey : null;
                    MapEntry entry = key.HasValue ? MapCatalog.Find(key.Value.Path) : null;
                    return entry != null ? Entry(entry) : "";
                };
                MapBuilds.HasRelief = name => FindReliefEntry(name) != null;
                MapBuilds.ReliefGrid = name =>
                {
                    MapEntry entry = FindReliefEntry(name);
                    if (entry == null || entry.Field == null) return null;
                    return (513, entry.Manifest.sizeX, entry.Manifest.sizeY, 0f, entry.Field.BuildRelief513(entry.Manifest.sizeX, entry.Manifest.sizeY));
                };
                MapClimate.Current = () => MapCatalog.Loaded()?.Manifest.climate;
                MapScenery.Configure(ctx.Logger);
                MapCatalog.Log = ctx.Logger;
                MapTerrain.BindMode(terrainMode);
                MenuReturnCleanup.Register("world.maps", ReleaseMenuBundles, order: 50);
                SceneManager.sceneLoaded += OnSceneLoaded;
            },
            () =>
            {
                SceneManager.sceneLoaded -= OnSceneLoaded;
                MenuReturnCleanup.Unregister("world.maps");
                MapLoadPatch.BeforeLoad -= MapLoaderListPatch.EnsureListed;
                BoscaliMission.ExtraGroups -= missions.Groups;
                BoscaliMission.Labels -= missions.Label;
                MapLaunchPatch.Resolve = null;
                MapBuilds.Catalog = MapBuilds.Hosted = () => "";
                MapBuilds.HasRelief = _ => false;
                MapBuilds.ReliefGrid = _ => null;
                MapClimate.Current = () => null;
                MapTerrain.BindMode(null);
                MapScenery.Configure(null);
                MapCatalog.Log = null;
                MapForestCache.Clear();
                TreeLod.Clear();
                UndergroundAirbaseCapturePatch.Reset();
                MapCatalog.CloseOthers(null);
                MapKitCatalog.Close();
                MapTerrain.Close();
                MapRailHolder.BindLease(null);
                MapBuilder.DestroyHolder();
            });
    }

    private static void ReleaseMenuBundles()
    {
        MapCatalog.CloseUnused();
        MapKitCatalog.Close();
        MapTerrain.Close();
    }

    // Gravity and the aloft bundle's hash are in map.json, which the map bundle's hash does not cover: peers must agree on them too.
    private static string Entry(MapEntry entry) => entry.Manifest.prefabName + ":" + entry.Hash + "." + MapLayoutVersion +
        (entry.Manifest.gravity != 1f ? "." + entry.Manifest.gravity.ToString(CultureInfo.InvariantCulture) : "") +
        (entry.Manifest.aloft?.hash != null ? "." + entry.Manifest.aloft.hash.ToLowerInvariant() : "");

    private static string BuildCatalogString()
    {
        var all = MapCatalog.All;
        if (all == null || all.Count == 0) return "";
        var sb = new StringBuilder(all.Count * 32);
        for (int i = 0; i < all.Count; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append(Entry(all[i]));
        }
        return sb.ToString();
    }

    private static MapEntry FindReliefEntry(string mapAssetName)
    {
        if (string.IsNullOrEmpty(mapAssetName) || !mapAssetName.StartsWith("bs_", StringComparison.Ordinal) ||
            !mapAssetName.EndsWith("_map", StringComparison.Ordinal)) return null;
        string id = mapAssetName.Substring(3, mapAssetName.Length - 7);
        MapEntry loaded = MapCatalog.Loaded();
        if (loaded != null && string.Equals(loaded.Manifest.id, id, StringComparison.OrdinalIgnoreCase))
            return loaded;
        foreach (MapEntry entry in MapCatalog.All)
            if (string.Equals(entry.Manifest.id, id, StringComparison.OrdinalIgnoreCase)) return entry;
        return null;
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode != LoadSceneMode.Additive) MapCatalog.CloseUnusedIfNotPlaying();
    }
}
