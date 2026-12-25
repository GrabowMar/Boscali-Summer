using System;
using System.Text;
using BepInEx.Configuration;
using UnityEngine.SceneManagement;
using BoscaliSummer.Features.World.Domain;
using BoscaliSummer.Features.World.Patches;
using BoscaliSummer.Features.World.Presentation;
using BoscaliSummer.Features.World.Runtime;
using BoscaliSummer.Features.World.Visuals;

namespace BoscaliSummer.Features.World;

internal sealed class WorldModule : BoscaliExtension
{
    private const int MapLayoutVersion = 2;

    private ConfigEntry<string> terrainMode;

    public override string Id => "world";
    public override string DisplayName => "Maps, Weather & Sea Structures";

    public override ModuleMetadata[] SubSystems => new[]
    {
        Subsystem("maps", "Custom maps"),
        Subsystem("sea-content", "Sea structure templates"),
        Subsystem("sea", "Sea structures"),
        Subsystem("weather", "Weather"),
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
        typeof(SeaEncyclopediaPatch),
        typeof(SeaPrefabPatch),
        typeof(FathomAfloatPatch),
        typeof(FathomMissilePatch),
        typeof(FathomWaterPatch),
        typeof(SeaFacilityCategoryPatch),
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

        // Maps
        var missions = new MapMissions();
        ctx.BindState(
            () =>
            {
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
                SceneManager.sceneLoaded += OnSceneLoaded;
            },
            () =>
            {
                SceneManager.sceneLoaded -= OnSceneLoaded;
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
                MapBuilder.DestroyHolder();
            });

        // Sea structures
        var seaSettings = new SeaStructureSettings(ctx.Settings("SeaStructures"));
        SeaStructureService seaService = ctx.AddComponent<SeaStructureService>();
        seaService.Configure(seaSettings);
        ctx.AddRunner(seaService, TickMask.Frame, NetRole.Any, resetOrder: 20);
        ctx.AddService(seaService);
        ctx.AddRunner(ctx.AddComponent<ClauseNineAboard>(), TickMask.Frame, NetRole.Any, resetOrder: 20);

        // Weather
        var weatherSettings = new WeatherSettings(ctx.Settings("Weather"));
        ctx.AddKey("WEATHER CONSOLE", "Open or close the host weather desk and front radar.", weatherSettings.ConsoleKey);

        var weatherNet = new WeatherNet();
        weatherNet.BindHub(ctx.Net);
        ctx.BindPeerAuth(weatherNet.OnPeerAuthenticated);
        ctx.AddRunner(weatherNet, TickMask.Frame, NetRole.Server, "weather");

        WeatherManager weather = ctx.AddSceneService<WeatherManager>(10);
        weather.Configure(weatherSettings, weatherNet, ctx.Logger);
        weather.RegisterClientEffects(ctx);

        var ocean = new OceanDressing();
        ocean.Configure(weatherSettings, weather, ctx.Logger);
        ctx.AddRunner(ocean, TickMask.Late, subsystem: "weather", resetOrder: 20);
        ctx.AddClientEffect(ocean);
        ctx.OnTeardown(ocean.Dispose);
        ctx.AddService(weather);

        ctx.AddNetMessage<WeatherSyncMessage>(WeatherNet.Write, WeatherNet.Read, onClient: weatherNet.ReceiveWeatherSync);
        if (!UnityEngine.Application.isBatchMode)
            ctx.AddMfdPage(new WeatherMfdPanel(weatherSettings, weather));

        ctx.BindState(
            () =>
            {
                WeatherState.BindEnvironment(weather.TryGet);
                WeatherState.BindSampler(weather.TrySampleView);
                WeatherState.BindCanopyGlass(CanopyGlassView.Resolve);
                WeatherState.ReducedFlashes = () => weatherSettings.ReducedFlashes.Value;
            },
            () =>
            {
                WeatherState.ClearBindings();
                CanopyGlassResolver.ResetForScene();
                HighAltitudeSky.Clear();
                WeatherClimate.Local = null;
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
