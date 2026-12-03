using System;
using System.Linq;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Features.Maps.Patches;
using BoscaliSummer.Features.Maps.Runtime;

namespace BoscaliSummer.Features.Maps
{
    internal sealed class MapsModule : IModule
    {
        public ModuleMetadata Metadata => new ModuleMetadata("maps", "Custom maps");
        public Type[] PatchTypes => new[] { typeof(MapLoaderListPatch), typeof(MapEnablePatch), typeof(NewMissionTilesPatch), typeof(MapLaunchPatch), typeof(MapGroundPatch), typeof(MapForeignAirbasePatch), typeof(MapAirfieldGroundPatch), typeof(MapAirfieldGroundClientPatch), typeof(MapTaxiTiltPatch), typeof(MapTaxiRunwayExitPatch), typeof(MapGridPatch), typeof(MapLoadTimePatch), typeof(Runtime.Terrain.MapTerrainHeightBake.BakePatch) };

        // Generated airfields changed the order and meaning of the network map objects.
        private const int MapLayoutVersion = 2;

        private static string Entry(MapEntry entry) => entry.Manifest.prefabName + ":" + entry.Hash + "." + MapLayoutVersion;

        public void Install(ModuleContext context)
        {
            var missions = new MapMissions();
            MapLoadPatch.BeforeLoad += MapLoaderListPatch.EnsureListed;
            context.OnTeardown(() => MapLoadPatch.BeforeLoad -= MapLoaderListPatch.EnsureListed);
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

            MapClimate.Current = () => MapCatalog.Loaded()?.Manifest.climate;
            MapScenery.Configure(context.Logger);
            MapCatalog.Log = context.Logger;
            context.OnTeardown(() =>
            {
                BoscaliMission.ExtraGroups -= missions.Groups;
                BoscaliMission.Labels -= missions.Label;
                MapLaunchPatch.Resolve = null;
                MapBuilds.Catalog = MapBuilds.Hosted = () => "";
                MapClimate.Current = () => null;
                MapScenery.Configure(null);
                MapCatalog.Log = null;
                MapKitCatalog.Close();
            });
        }
    }
}
