using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using NuclearOption.BuildScripts;
using NuclearOption.Effects;
using NuclearOption.MissionEditorScripts;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using NuclearOption.SceneLoading;
using UnityEngine;
using UnityEngine.SceneManagement;
using BoscaliSummer.Core.Ai.Flight.Game;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.World.Domain;
using BoscaliSummer.Features.World.Runtime;

namespace BoscaliSummer.Features.World.Patches;

using Mission = NuclearOption.SavedMission.Mission;

[HarmonyPatch(typeof(MapLoader))]
internal static class MapLoaderListPatch
{
    [HarmonyPrefix]
    [HarmonyPatch(nameof(MapLoader.TryResolveKey))]
    private static void Prefix(MapLoader __instance) => EnsureListed(__instance);

    internal static void EnsureListed(MapLoader loader)
    {
        try { MapCatalog.EnsureListed(loader); }
        catch (Exception e) { PatchGuard.Report("Maps.List", e); }
    }
}

// A map with its own sky lays its lights over the level's right after LevelInfo writes them; before the North Pole's night, which wins.
[HarmonyPatch(typeof(LevelInfo), "UpdateVisuals")]
internal static class MapSkyLightPatch
{
    [HarmonyPriority(Priority.High)]
    private static void Postfix(LevelInfo __instance)
    {
        try { MapSky.Light(__instance); }
        catch (Exception e) { PatchGuard.Report("Maps.SkyLight", e); }
    }
}

[HarmonyPatch(typeof(LevelInfo), nameof(LevelInfo.ApplyMapSettings))]
internal static class MapGroundPatch
{
    // Rebuilds BattlefieldGrid when map size changes and spawns our map's airbases/towns before map settings apply.
    private static void Prefix(LevelInfo __instance, MapSettings mapSettings)
    {
        try
        {
            if (__instance != null && mapSettings != null)
            {
                float had = BattlefieldGrid.mapSize, want = mapSettings.MapSize.x;
                if (Mathf.Abs(had - want) >= 1f && want > 0f && __instance.hashGridSize > 0f)
                {
                    int units = -1, obstacles = -1;
                    var grid = BattlefieldGrid.gridLookup;
                    if (grid != null)
                    {
                        units = 0;
                        obstacles = 0;
                        foreach (var cell in grid)
                        {
                            if (cell == null) continue;
                            if (cell.units != null) units += cell.units.Count;
                            if (cell.obstacles != null) obstacles += cell.obstacles.Count;
                        }
                    }
                    BattlefieldGrid.GenerateGrid(want, __instance.hashGridSize);
                    MapCatalog.Log?.LogInfo("[Maps] Battlefield grid rebuilt for " + want + " m (it was " + had + " m, cells of " + __instance.hashGridSize +
                        " m; it held " + units + " units and " + obstacles + " obstacles).");
                }
            }
        }
        catch (Exception e) { PatchGuard.Report("Maps.Grid", e); }

        try
        {
            if (mapSettings != null && mapSettings.TryGetComponent(out MapNetworkObjects network)) network.Spawn();
        }
        catch (Exception e) { PatchGuard.Report("Maps.Network", e); }
    }

    private static void Postfix(MapSettings mapSettings)
    {
        try { MapGround.Attach(mapSettings); }
        catch (Exception e) { PatchGuard.Report("Maps.Ground", e); }
    }
}

// Our maps' additive scene paths are not scenes: LoadScene builds the map and hands MapLoader a scene holding it.
[HarmonyPatch(typeof(MapLoader), nameof(MapLoader.TryLoadScene))]
internal static class MapScenePatch
{
    private static bool Prefix(string scenePath, IProgress<float> progress, ref UniTask<(bool, Scene)> __result)
    {
        if (scenePath == null || !scenePath.StartsWith(MapCatalog.ScenePrefix, StringComparison.Ordinal)) return true;
        __result = MapCatalog.LoadScene(scenePath, progress);
        return false;
    }
}

[HarmonyPatch(typeof(MissionEditorNewMenuV2), "Awake")]
internal static class NewMissionTilesPatch
{
    private static void Prefix(ref NewMissionMapButton[] ___mapButtons, NewMissionMapButton ___mapButtonPrefab, RectTransform ___mapListParent)
    {
        try
        {
            MapLoader loader = MapLoader.i;  // game 0.35 dropped the menu's mapLoader field
            NewMissionMapButton[] buttons = ___mapButtons;
            MapCatalog.EnsureListed(loader);
            if (loader == null || buttons == null || buttons.Length == 0 || loader.Maps == null || buttons.Length >= loader.Maps.Length)
                return;
            NewMissionMapButton source = ___mapButtonPrefab != null ? ___mapButtonPrefab : buttons[0];
            Transform parent = ___mapListParent != null ? ___mapListParent : buttons[0].transform.parent;
            var tiles = new NewMissionMapButton[loader.Maps.Length];
            Array.Copy(buttons, tiles, buttons.Length);
            for (int i = buttons.Length; i < loader.Maps.Length; i++)
            {
                NewMissionMapButton tile = UnityEngine.Object.Instantiate(source, parent);
                tile.name = "MapTile_" + loader.Maps[i].JsonKey.Path;
                tile.SetMap(loader.Maps[i]);
                tiles[i] = tile;
            }
            ___mapButtons = tiles;
        }
        catch (Exception e) { PatchGuard.Report("Maps.NewMissionTiles", e); }
    }
}

[HarmonyPatch(typeof(MapBuilding), nameof(MapBuilding.Destruct))]
internal static class MapTownFallPatch
{
    [HarmonyPriority(Priority.First)]   // the collapse and the ruin copy what the building shows
    private static void Prefix(MapBuilding __instance)
    {
        try { MapTownMerge.Release(__instance); }
        catch (Exception e) { PatchGuard.Report("Maps.TownFall", e); }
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

// Game 0.35's auto-host calls TryLoadMission directly, and LoadMission goes through it.
[HarmonyPatch(typeof(CommandLineArgParser), nameof(CommandLineArgParser.TryLoadMission))]
internal static class MapLaunchPatch
{
    internal static Func<string, Mission> Resolve;

    [HarmonyAfter("com.marci.boscalisummer.module.mission", "com.marci.boscalisummer.module.scenario", "com.marci.boscalisummer.module.gamemodes")]
    private static bool Prefix(string missionName, ref Mission mission, ref bool __result)
    {
        if (Resolve == null || string.IsNullOrEmpty(missionName)) return true;
        try
        {
            Mission resolved = Resolve(missionName);
            if (resolved == null) return true;
            mission = resolved;
            __result = true;
            return false;
        }
        catch (Exception e)
        {
            PatchGuard.Report("Maps.Launch", e);
            return true;
        }
    }
}

// Revetment spawn points sit ~1.5 m under the building base, and the baked terrain can rise above pad height, so on
// our maps each building hangar gets a "bs_spawn_ground" point on the ground under its spawn point (the original
// transform and its children, e.g. doors, stay put). Every peer computes it from the same static terrain: the server
// in Hangar.OnStartServer, clients in Hangar.OnStartClient, because a remote client places its own copy of a hangar-spawned
// aircraft at spawningHangar.GetSpawnTransform(). Clients finish MapLoader.Load before SceneReadyMessage, so the
// terrain colliders exist before any building spawns there. Ships/carriers are skipped (only Building hangars).
[HarmonyPatch]
internal static class MapAirfieldGroundPatch
{
    private const string GroundName = "bs_spawn_ground";
    private const float CastAbove = 30f;
    private const float CastLength = 40f;
    private const float MinLift = 0.02f;
    private const float MaxLift = 6f;
    private static readonly RaycastHit[] liftHits = new RaycastHit[16];

    private static MethodBase TargetMethod() => GameRefs.TheaterAndAiRefs.HangarOnStartServer;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(Hangar __instance)
    {
        try
        {
            if (__instance != null) LiftBuilding(__instance.GetComponentInParent<Building>());
        }
        catch (Exception e) { PatchGuard.Report("Maps.AirfieldGround", e); }
    }

    // Idempotent: a building whose hangars were already lifted (host runs both hooks) lifts and logs nothing.
    internal static void LiftBuilding(Building building)
    {
        if (building == null || MapCatalog.Loaded() == null) return;
        Hangar[] hangars = building.GetComponentsInChildren<Hangar>(true);
        if (hangars.Length == 0) return;
        // Game 0.35+: Mirage spawn values place the building before OnStartClient, so no startPosition snap is needed.
        Physics.SyncTransforms();
        float lifted = 0f;
        foreach (Hangar hangar in hangars) lifted = Mathf.Max(lifted, Lift(hangar, building.transform));
        if (lifted > 0f)
            MapCatalog.Log?.LogInfo("[Maps] " + building.name + ": hangar spawn raised " + lifted.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " m to the ground");
    }

    private static float Lift(Hangar hangar, Transform root)
    {
        Transform spawn = hangar.spawnTransform;
        if (spawn == null || spawn == root || spawn.parent == null || spawn.name == GroundName) return 0f;
        Vector3 at = spawn.position;
        float ground = float.NegativeInfinity;
        int hitCount = Physics.RaycastNonAlloc(
            at + Vector3.up * CastAbove,
            Vector3.down,
            liftHits,
            CastLength,
            PhysicsLayers.StaticsMask,
            QueryTriggerInteraction.Ignore);
        for (int i = 0; i < hitCount; i++)
        {
            RaycastHit hit = liftHits[i];
            if (hit.collider != null && !hit.collider.transform.IsChildOf(root) && hit.point.y > ground)
                ground = hit.point.y;
        }
        float lift = ground - at.y;
        if (lift <= MinLift || lift >= MaxLift) return 0f;
        Transform point = new GameObject(GroundName).transform;
        point.SetParent(spawn.parent, false);
        point.SetPositionAndRotation(new Vector3(at.x, ground, at.z), spawn.rotation);
        hangar.spawnTransform = point;
        return lift;
    }
}

[HarmonyPatch]
internal static class MapAirfieldGroundClientPatch
{
    private static MethodBase TargetMethod() => GameRefs.TheaterAndAiRefs.HangarOnStartClient;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(Hangar __instance)
    {
        try
        {
            if (__instance == null) return;
            MapAirfieldGroundPatch.LiftBuilding(__instance.GetComponentInParent<Building>());
        }
        catch (Exception e) { PatchGuard.Report("Maps.AirfieldGround", e); }
    }
}

// AIPilotTaxiState.EjectCheck (every 5 s) abandons a taxiing aircraft the moment its wings are banked past 2.87°. It is
// meant for an aircraft tipped over on the ground, but our baked airfields have small steps (hangar sills, apron and
// terrain seams) that roll a taxiing aircraft 3-5° for under a second, and the AI then gives up on a healthy plane.
// On our maps it bails only when the bank is past 5.7° on two checks in a row; vanilla maps keep the game's check.
[HarmonyPatch]
internal static class MapTaxiTiltPatch
{
    private const float TippedDot = 0.1f; // |dot(right, up)| = sin(bank): 5.7°
    private static readonly ConditionalWeakTable<AIPilotTaxiState, StrongBox<int>> Strikes = new ConditionalWeakTable<AIPilotTaxiState, StrongBox<int>>();

    private static MethodBase TargetMethod() => GameRefs.TheaterAndAiRefs.AiPilotTaxiEjectCheck;
    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix(AIPilotTaxiState __instance)
    {
        try
        {
            if (MapCatalog.Loaded() == null) return true;
            Aircraft aircraft = __instance.aircraft;
            if (aircraft == null || aircraft.cockpit == null || aircraft.cockpit.xform == null) return true;
            StrongBox<int> strikes = Strikes.GetValue(__instance, _ => new StrongBox<int>());
            bool tipped = Mathf.Abs(Vector3.Dot(aircraft.cockpit.xform.right, Vector3.up)) > TippedDot;
            strikes.Value = tipped ? strikes.Value + 1 : 0;
            if (strikes.Value >= 2) __instance.disembarking = true;
            return false;
        }
        catch (Exception e)
        {
            PatchGuard.Report("Maps.TaxiTilt", e);
            return true;
        }
    }
}

// The game's taxi pilot slows down for the turn after the next waypoint, never for the next one. Off a runway, or through the square corners of
// our lanes, it turned at 15 m/s and swung up to 19 m wide: off the paving, or into whatever stood there.
[HarmonyPatch(typeof(PathfindingAgent), nameof(PathfindingAgent.GetSteerpoint))]
internal static class TaxiCornerPatch
{
    private static void Postfix(PathfindingAgent __instance, GlobalPosition position, Vector3 forward, float speed, bool useLane, ref SteeringInfo? __result)
    {
        if (useLane || __result is not { } steer || __instance.waypoints.Count < 2 || __instance.unit is not Aircraft) return;
        if (speed * speed * .2f < FastMath.Distance(position, __instance.waypoints[0])) return;
        float turn = Vector3.Angle(forward, __instance.waypoints[1] - __instance.waypoints[0]);
        if (turn > steer.nextWaypointAngle) __result = new SteeringInfo(steer.steerVector, turn);
    }
}

// The game asks for the take-off direction again once the pilot stands at the runway's end. If another plane has turned the field around
// meanwhile, the pilot sets off the wrong way: from the end of the runway out onto the grass.
[HarmonyPatch(typeof(AIPilotTaxiState), "WaitingForTakeoffClearance")]
internal static class TakeoffDirectionPatch
{
    private static void Prefix(float destinationDist, Aircraft ___aircraft, Airbase.Runway.RunwayUsage? ___takeoffRunwayUsage)
    {
        if (destinationDist < 12f + ___aircraft.maxRadius && ___takeoffRunwayUsage is { } use) use.Runway.SetUsageDirection(use.Reverse);
    }
}

// The game looks for planes ahead once a second. At taxi speed that is 18 m of blind rolling: pilots ran into the tail of the queue at the runway.
[HarmonyPatch(typeof(AIPilotTaxiState), "CheckObstacles")]
internal static class TaxiQueuePatch
{
    private static void Prefix(ref float ___lastObstacleCheck)
    {
        if (Time.timeSinceLevelLoad - ___lastObstacleCheck >= .2f) ___lastObstacleCheck = float.MinValue;
    }
}

// The game only knows the helicopters that queue for a landing spot, not the one standing on it: a player's, or one that has just appeared on the
// same pad. Two of them wrecked each other there.
// shortcut: on a field with one pad the AI waits for as long as somebody stays on it; give it a second choice if that ever shows.
[HarmonyPatch(typeof(Airbase.VerticalLandingPoint), nameof(Airbase.VerticalLandingPoint.IsOccupied))]
internal static class LandingSpotTakenPatch
{
    // Whoever was shot down or flown away no longer holds the head of the queue.
    private static void Prefix(Airbase.VerticalLandingPoint __instance)
    {
        Queue<Aircraft> queue = __instance.GetLandingQueue();
        while (queue.TryPeek(out Aircraft first) &&
               (first == null || first.disabled || !FastMath.InRange(first.transform.position, __instance.point.position, 2000f)))
            queue.Dequeue();
    }

    private static void Postfix(Airbase.VerticalLandingPoint __instance, Aircraft querier, ref bool __result) =>
        __result = __result || Taken(__instance, querier, 10f);

    internal static bool Taken(Airbase.VerticalLandingPoint spot, Aircraft querier, float height)
    {
        foreach (Aircraft other in UnitRegistry.allAircraft)
        {
            if (other == null || other == querier) continue;
            Vector3 away = other.transform.position - spot.point.position;
            float reach = other.maxRadius + (querier != null ? querier.maxRadius : 10f);
            if (Mathf.Abs(away.y) < height && away.x * away.x + away.z * away.z < reach * reach) return true;
        }
        return false;
    }
}

// And no new one appears on a pad with somebody on it or right above it (nor an AI fixed-wing plane on a sea platform): the next hangar gets the order.
[HarmonyPatch(typeof(Hangar), nameof(Hangar.TrySpawnAircraft))]
internal static class LandingPadSpawnPatch
{
    // After PlayerSpawnPriorityPatch, which clears an AI helicopter away for a player.
    [HarmonyPriority(Priority.Last)]
    private static bool Prefix(Hangar __instance, Player player, AircraftDefinition definition)
    {
        try
        {
            if (__instance == null) return true;
            if (player == null && __instance.attachedUnit is Ship { definition: ShipDefinition { shipType: SeaFacility.PlatformType } })
            {
                Aircraft prefab = definition != null && definition.unitPrefab != null
                    ? definition.unitPrefab.GetComponent<Aircraft>()
                    : null;
                if (prefab == null || prefab.pilots == null || prefab.pilots.Length == 0 ||
                    prefab.pilots[0].pilotType is not (Pilot.PilotType.Helo or Pilot.PilotType.Tiltwing))
                    return false;
            }
        }
        catch (Exception e) { PatchGuard.Report("SeaStructures.Launch", e); }

        if (__instance.parentAirbase == null || __instance.spawnTransform == null) return true;
        foreach (Airbase.VerticalLandingPoint spot in __instance.parentAirbase.verticalLandingPoints)
            if (FastMath.InRange(spot.point.position, __instance.spawnTransform.position, 20f) && LandingSpotTakenPatch.Taken(spot, null, 30f)) return false;
        return true;
    }
}

[HarmonyPatch]
internal static class MapTaxiRunwayExitPatch
{
    private static MethodBase TargetMethod() => GameRefs.TheaterAndAiRefs.AiPilotTaxiSearchForAirbase;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(AIPilotTaxiState __instance)
    {
        try
        {
            Airbase airbase = __instance.airbase;
            Transform exit = __instance.exitTaxiPoint;
            if (airbase == null || exit == null || __instance.pathfinder == null || MapCatalog.Loaded() == null) return;
            Transform pad = airbase.transform.parent;
            if (pad == null || !pad.name.StartsWith("strip_", StringComparison.Ordinal)) return;
            // The initial rollout is along the runway to the selected exit. The game switches to taxi-network
            // routing there. Its call with a null network clears the path without setting a direct waypoint.
            __instance.pathfinder.Shortcut(exit.GlobalPosition());
        }
        catch (Exception e) { PatchGuard.Report("Maps.TaxiRunwayExit", e); }
    }
}

// The game holds the free camera above the water. Our maps have reefs, blue holes and a fault trench down there, so on them it may dive.
[HarmonyPatch(typeof(CameraFreeState), nameof(CameraFreeState.UpdateState))]
internal static class MapFreeCameraDivePatch
{
    private static void Prefix(CameraStateManager cam, out Vector3 __state) => __state = cam.transform.position;

    private static void Postfix(CameraStateManager cam, Vector3 __state)
    {
        try
        {
            Vector3 held = cam.transform.position;
            float y = __state.y + cam.cameraVelocity.y * Time.unscaledDeltaTime;
            if (y >= held.y - .01f || MapCatalog.Loaded() == null) return;
            if (__state.y >= Datum.LocalSeaY && cam.cameraVelocity.y >= 0f) return;   // above the water it rides the waves as ever, until it heads down
            if (AircraftCrashLogger.HasLogged && Input.GetKeyDown(KeyCode.C)) return;   // the game's jump to the last crash
            var top = new Vector3(held.x, held.y + 1f, held.z);
            if (Physics.Linecast(top, top + Vector3.down * 5000f, out RaycastHit floor, PhysicsLayers.StaticsMask)) y = Mathf.Max(y, floor.point.y + 1.7f);
            cam.transform.position = new Vector3(held.x, y, held.z);
        }
        catch (Exception e) { PatchGuard.Report("Maps.FreeCameraDive", e); }
    }
}

[HarmonyPatch(typeof(TerrainHeightMap), nameof(TerrainHeightMap.BakeWindow))]
internal static class MapTerrainHeightBakePatch
{
    private static void Prefix(TerrainHeightMap __instance, Vector2Int windowIndex)
    {
        try { MapTerrainHeightBake.Bake(__instance, windowIndex); }
        catch (Exception e) { PatchGuard.Report("Maps.TerrainHeight", e); }
    }
}

[HarmonyPatch(typeof(ScatterLoad))]
internal static class MapScatterLoadPatch
{
    [HarmonyPrefix]
    [HarmonyPatch(nameof(ScatterLoad.LoadPositionCount))]
    private static bool CountPrefix(TextAsset binaryData, ref int __result)
    {
        try
        {
            if (binaryData == null) return true;
            byte[] raw = binaryData.bytes;
            if (!MapForestCodec.IsCompressed(raw)) return true;
            __result = MapForestCodec.Count(raw);
            return false;
        }
        catch (Exception e)
        {
            PatchGuard.Report("Maps.ScatterCount", e);
            return true;
        }
    }

    [HarmonyPrefix]
    [HarmonyPatch(nameof(ScatterLoad.Load))]
    private static bool LoadPrefix(TextAsset binaryData, int positionCount, GraphicsBuffer targetBuffer)
    {
        try
        {
            if (binaryData == null || targetBuffer == null) return true;
            byte[] raw = binaryData.bytes;
            if (!MapForestCodec.IsCompressed(raw)) return true;
            TerrainField field = MapForestCache.FieldFor(binaryData);
            float[] xyz = MapForestCodec.DecodeXYZ(raw, field, out int total);
            int copy = Mathf.Min(positionCount, total);
            if (copy > 0)
            {
                var positions = new Vector3[copy];
                for (int i = 0; i < copy; i++)
                    positions[i] = new Vector3(xyz[i * 3], xyz[i * 3 + 1], xyz[i * 3 + 2]);
                targetBuffer.SetData(positions, 0, 0, copy);
            }
            return false;
        }
        catch (Exception e)
        {
            PatchGuard.Report("Maps.ScatterLoad", e);
            return true;
        }
    }
}

internal static class MapCaveGuard
{
    private static MapEntry cachedEntry;
    private static bool cachedHasCaves;

    internal static bool HasCaves()
    {
        MapEntry entry = MapCatalog.Loaded();
        if (!ReferenceEquals(entry, cachedEntry))
        {
            cachedEntry = entry;
            cachedHasCaves = entry != null && entry.Manifest != null &&
                entry.Manifest.caves != null && entry.Manifest.caves.nodes != null &&
                entry.Manifest.caves.nodes.Length > 0;
        }
        return cachedHasCaves;
    }
}

// Deep in a cave no tree and no grass shows, but for those on the fallen rock under a window. Blasts wait their turn.
[HarmonyPatch(typeof(DetailRenderer), "LateUpdate")]
internal static class CaveForestPatch
{
    private static bool Prefix()
    {
        try
        {
            if (!MapCaveGuard.HasCaves()) return true;
            return !CaveView.Buried(WorldEffectCamera.Main, CaveSight.Trees);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Maps.CaveForest", e);
            return true;
        }
    }
}

// Aiming a gun it climbs 2 m at a time for as long as it aims: under a roof, to half the headroom at most.
[HarmonyPatch(typeof(AutopilotHelo), nameof(AutopilotHelo.BoresightAim))]
internal static class CaveBoresightPatch
{
    private static void Prefix(AutopilotHelo __instance, ref float altitudeHold)
    {
        try
        {
            if (__instance == null || __instance.aircraft == null || !MapCaveGuard.HasCaves()) return;
            CaveRoutes caves = CaveFlight.Routes();
            if (caves == null) return;
            Vec3 at = __instance.aircraft.GlobalPosition().ToVec3();
            altitudeHold = Mathf.Min(altitudeHold, caves.Middle(at, CaveFlight.Ground(at)));
        }
        catch (Exception e) { PatchGuard.Report("Maps.CaveBoresight", e); }
    }
}

// Over a window of the caves the ground ahead is their floor, up to 2 km down: planes and helicopters passing over it keep to the height of its rim.
[HarmonyPatch(typeof(Autopilot), nameof(Autopilot.TerrainWaypoint))]
internal static class CaveWindowPatch
{
    private static void Postfix(Autopilot __instance, float altitudeTarget, ref float altitudeChange, ref GlobalPosition __result)
    {
        try
        {
            if (__instance == null || __instance.aircraft == null || !MapCaveGuard.HasCaves()) return;
            CaveRoutes caves = CaveFlight.Routes();
            if (caves == null || !caves.Lid(__result.x, __result.z, 0f, out float rim) || __result.y >= rim + altitudeTarget) return;
            __result.y = rim + altitudeTarget;
            altitudeChange = rim - __instance.aircraft.GlobalPosition().y;
        }
        catch (Exception e) { PatchGuard.Report("Maps.CaveWindow", e); }
    }
}

// An airbase inside a mountain (such as a subterranean hangar) cannot be captured by units standing on the plateau overhead.
[HarmonyPatch]
internal static class UndergroundAirbaseCapturePatch
{
    internal struct Scope
    {
        public bool Active;
        public float BaseY;
        public float SurfaceGroundY;
    }

    internal static bool Active;
    internal static float BaseY;
    internal static float SurfaceGroundY;

    internal static void Reset() => Active = false;

    private static MethodBase TargetMethod() => GameRefs.TheaterAndAiRefs.CaptureCheckForCapture;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static void Prefix(Capture __instance, out Scope __state)
    {
        __state = new Scope { Active = Active, BaseY = BaseY, SurfaceGroundY = SurfaceGroundY };
        Active = false;
        try
        {
            if (__instance == null || !(__instance.target is Airbase airbase) || airbase == null || airbase.AttachedAirbase) return;
            MapEntry entry = MapCatalog.Loaded();
            if (entry == null || entry.Field == null) return;
            Transform anchor = airbase.center != null ? airbase.center : airbase.transform;
            if (anchor == null) return;
            GlobalPosition pos = anchor.GlobalPosition();
            float groundY = entry.Field.Height(pos.x, pos.z);
            if (!UndergroundCapture.IsUnderground(pos.y, groundY)) return;
            Active = true;
            BaseY = pos.y;
            SurfaceGroundY = groundY;
        }
        catch (Exception e) { PatchGuard.Report("Maps.UndergroundCaptureScope", e); }
    }

    [HarmonyFinalizer]
    private static void Finalizer(Scope __state)
    {
        Active = __state.Active;
        BaseY = __state.BaseY;
        SurfaceGroundY = __state.SurfaceGroundY;
    }
}

[HarmonyPatch]
internal static class UndergroundAirbaseCaptureStrengthPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.UnitGetCaptureStrength;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    [HarmonyPriority(Priority.Last)]
    private static void Postfix(Unit __instance, ref float __result)
    {
        try
        {
            if (!UndergroundAirbaseCapturePatch.Active || __result <= 0f || __instance == null) return;
            if (!UndergroundCapture.WithinVerticalBand(__instance.GlobalPosition().y, UndergroundAirbaseCapturePatch.BaseY, UndergroundAirbaseCapturePatch.SurfaceGroundY))
                __result = 0f;
        }
        catch (Exception e) { PatchGuard.Report("Maps.UndergroundCaptureStrength", e); }
    }
}

// On a map above the air it is always a clear noon to the game: exposure, glare and the sun's strength follow from that. SpaceSky then turns
// the sun to where that sky has it and takes the air's own light away.
[HarmonyPatch(typeof(LevelInfo), "UpdateTimeOfDayLighting")]
internal static class SpaceLightPatch
{
    private static void Prefix(LevelInfo __instance, out float __state)
    {
        __state = __instance.timeOfDay;
        if (SpaceSky.Here != null) __instance.timeOfDay = 12f;
    }

    [HarmonyFinalizer]
    private static void Finalizer(LevelInfo __instance, float __state)
    {
        if (SpaceSky.Here == null) return;
        __instance.timeOfDay = __state;
        try { SpaceSky.Here.Light(__instance); }
        catch (Exception e) { PatchGuard.Report("Maps.SpaceLight", e); }
    }
}

// The eyes open in the moon's black shadows, and are dazzled on the way out: the game's exposure, night vision and target camera all go by this.
[HarmonyPatch(typeof(LevelInfo), nameof(LevelInfo.GetAmbientLight))]
internal static class SpaceEyesPatch
{
    private static void Postfix(ref float __result)
    {
        if (SpaceSky.Here != null) __result = SpaceSky.Here.Seen(__result);
    }
}

// Nor is there a sea below: a camera that sinks under the map's zero does not get the look of deep water.
[HarmonyPatch(typeof(WaterManager), nameof(WaterManager.IsUnderWater), new[] { typeof(Vector3), typeof(float) }, new[] { ArgumentType.Normal, ArgumentType.Out })]
internal static class SpaceSeaPatch
{
    private static void Postfix(ref bool __result, ref float depth)
    {
        if (!WeatherState.Airless) return;
        __result = false;
        depth = 0f;
    }
}
