using System;
using System.Linq;
using BepInEx.Configuration;
using UnityEngine.SceneManagement;
using BoscaliSummer.Features.World.Domain;
using BoscaliSummer.Features.World.Patches;
using BoscaliSummer.Features.World.Presentation;
using BoscaliSummer.Features.World.Runtime;
using BoscaliSummer.Features.World.Visuals;

namespace BoscaliSummer.Features.World;

internal sealed class WorldModule : FeatureModule
{
    private const int MapLayoutVersion = 2;

    public override string Id => "world";
    public override string DisplayName => "Maps, Weather & Sea Structures";

    public override ModuleMetadata[] SubSystems => new[]
    {
        new ModuleMetadata("maps", "Custom maps"),
        new ModuleMetadata("sea-content", "Sea structure templates"),
        new ModuleMetadata("sea", "Sea structures"),
        new ModuleMetadata("weather", "Weather"),
    };

    public override Type[] PatchTypes => new[]
    {
        typeof(MapLoaderListPatch),
        typeof(NewMissionTilesPatch),
        typeof(MapLaunchPatch),
        typeof(MapGroundPatch),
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
        typeof(MapGridPatch),
        typeof(MapFreeCameraDivePatch),
        typeof(MapTerrainHeightBakePatch),
        typeof(MapScatterLoadPatch),
        typeof(TreeLodPatch),
        typeof(CaveAutoAimPatch),
        typeof(CaveHoverPatch), typeof(CaveForestPatch),
        typeof(CaveBoresightPatch),
        typeof(CaveWindowPatch),
        typeof(HighPadPatch),
        typeof(HighPadHoverPatch),
        typeof(RoadPathfindPatch),
        typeof(RoadUnderPositionPatch),
        typeof(RoadNetworkBuildPatch),
        typeof(SeaEncyclopediaPatch),
        typeof(SeaPrefabPatch),
        typeof(FathomAfloatPatch),
        typeof(FathomMissilePatch),
        typeof(FathomWaterPatch),
        typeof(SeaFacilityCategoryPatch),
        typeof(SeaFacilityLaunchPatch),
        typeof(ClauseNineStopPatch),
        typeof(ClauseNineGoAroundPatch),
        typeof(ClauseNineSpawnPatch),
        typeof(ClimbOutPatch),
        typeof(ParkedAircraftPatch),
        typeof(CloudSeekerPatch),
        typeof(RainRadarPatch),
        typeof(SkyReflectionPatch),
    };

    private static string Entry(MapEntry entry) => entry.Manifest.prefabName + ":" + entry.Hash + "." + MapLayoutVersion;

    public override void Install(ModuleContext ctx)
    {
        // Maps
        var missions = new MapMissions();
        MapLoadPatch.BeforeLoad += MapLoaderListPatch.EnsureListed;
        BoscaliMission.ExtraGroups += missions.Groups;
        BoscaliMission.Labels += missions.Label;
        MapLaunchPatch.Resolve = missions.Launch;
        MapBuilds.Catalog = () => string.Join(",", MapCatalog.All.Select(Entry));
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
        MapTerrain.BindMode(ctx.Settings("Maps").Entry("Terrain", "auto",
            "How the ground of the mod's maps is drawn: auto (the GPU terrain when this machine runs it), gpu (always; an error " +
            "is logged when it cannot), mesh (the coarse fallback mesh, for bug reports). Collision is the same in every mode.",
            new AcceptableValueList<string>("auto", "gpu", "mesh")));

        // Sea structures
        var seaSettings = new SeaStructureSettings(ctx.Settings("SeaStructures"));
        SeaStructureService seaService = ctx.AddSceneService<SeaStructureService>(20);
        seaService.Configure(seaSettings);
        ctx.AddService(seaService);
        ctx.AddSceneService<ClauseNineAboard>(20);

        // Weather
        var weatherSettings = new WeatherSettings(ctx.Settings("Weather"));
        ctx.AddKey("WEATHER CONSOLE", "Open or close the host weather desk and front radar.", weatherSettings.ConsoleKey);

        WeatherNet weatherNet = ctx.AddComponent<WeatherNet>();
        WeatherManager weather = ctx.AddSceneService<WeatherManager>(10);
        weather.Configure(weatherSettings, weatherNet, ctx.Logger, ctx.Net);
        weather.RegisterClientEffects(ctx);

        OceanDressing ocean = ctx.AddSceneService<OceanDressing>(20);
        ocean.Configure(weatherSettings, weather, ctx.Logger);
        ctx.AddClientEffect(ocean);
        ctx.AddService(weather);

        ctx.AddNetMessage<WeatherSyncMessage>(WeatherNet.Write, WeatherNet.Read, onClient: weatherNet.ReceiveWeatherSync);
        if (!UnityEngine.Application.isBatchMode)
            ctx.AddMfdPage(new WeatherMfdPanel(weatherSettings, weather));

        WeatherState.BindEnvironment(weather.TryGet);
        WeatherState.BindSampler(weather.TrySampleView);
        WeatherState.BindCanopyGlass(CanopyGlassView.Resolve);
        WeatherState.ReducedFlashes = () => weatherSettings.ReducedFlashes.Value;

        SceneManager.sceneLoaded += OnSceneLoaded;

        ctx.OnTeardown(() =>
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            WeatherState.ClearBindings();
            CanopyGlassResolver.ResetForScene();
            HighAltitudeSky.Clear();
            WeatherClimate.Local = null;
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
            MapCatalog.CloseOthers(null);
            MapKitCatalog.Close();
        });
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
