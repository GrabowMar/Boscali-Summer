using System;
using System.Collections.Generic;
using Mirage;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using NuclearOption.SceneLoading;
using RoadPathfinding;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Features.World.Domain;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.World.Runtime;

/// <summary>
/// Assembles a custom map into a playable template: terrain, airbases, towns, water, roads, sea lanes and scenery,
/// borrowing materials and airbases from one of the game's own maps.
/// </summary>
internal static class MapBuilder
{
    private const int MapPrefix = 77;
    private static GameObject holder;

    internal static void DestroyHolder()
    {
        MapRailHolder.ClearAll();
        MapGround.ClearCachedStockMaterials();
        if (holder != null)
        {
            Object.Destroy(holder);
            holder = null;
        }
    }

    public static MapSettings Build(MapEntry entry, MapSettings[] vanilla)
    {
        MapManifest manifest = entry.Manifest;
        try
        {
            MapSettings donor = vanilla != null && vanilla.Length > 0 ? vanilla[0] : null;
            var asset = entry.Bundle.LoadAsset<GameObject>("MapRoot");
            if (donor == null || asset == null)
            {
                Plugin.Logger?.LogError("[Maps] " + manifest.displayName + " cannot be built: " +
                    (donor == null ? "the game has no map to borrow from." : "the bundle has no MapRoot."));
                return null;
            }
            if (holder == null)
            {
                holder = new GameObject("BoscaliMapTemplates");
                holder.SetActive(false);
                Object.DontDestroyOnLoad(holder);
            }
            GameObject root = Object.Instantiate(asset, holder.transform);
            root.name = manifest.prefabName;
            root.SetActive(false);

            var settings = root.AddComponent<MapSettings>();
            Fill(settings, entry, donor);
            MapRailNetwork rails = MapRailNetwork.FromManifest(manifest);
            MapRailHolder.Attach(root, manifest.prefabName, rails);
            if (entry.Manifest.terrain != null) GpuTerrain(root.transform, entry);
            int chunks = MarkTerrain(root.transform.Find("Terrain"), entry.Manifest.terrain != null);
            MapGround.Dress(root.transform.Find("Terrain"), entry, vanilla);
            List<NetworkIdentity> identities = BuildAirbases(root.transform.Find("Airfields"), entry, vanilla, settings.RoadNetwork.RoadNetwork);
            NetworkIdentity towns = MapTowns.Begin(root.transform, vanilla, manifest.townKit);
            if (towns != null)
            {
                identities.Add(towns);
                MapFieldCopy.Settle(towns.transform);
            }
            int strips = 0, liveIdentities = 0;
            for (int i = 0; i < identities.Count; i++)
            {
                NetworkIdentity id = identities[i];
                if (id == null) continue;
                liveIdentities++;
                if (id.GetComponent<Airbase>() != null) strips++;
            }
            // Copies of the donor scene's objects keep its scene ids and serialized _hasSpawned=true flag: clear both, or Mirage
            // treats cloned airbases/towns as duplicate scene objects, destroys them on Awake, and NREs in OnServerStopped().
            var hasSpawnedRef = GameRefs.MirageRefs.NetworkIdentityHasSpawnedRef;
            foreach (NetworkIdentity identity in root.GetComponentsInChildren<NetworkIdentity>(true))
            {
                identity.ClearSceneId();
                if (hasSpawnedRef != null) hasSpawnedRef(identity) = false;
            }
            var netObjects = new NetworkIdentity[liveIdentities];
            for (int i = 0, w = 0; i < identities.Count; i++)
                if (identities[i] != null) netObjects[w++] = identities[i];
            root.AddComponent<MapNetworkObjects>().Objects = netObjects;
            int lakes = Water(root.transform, manifest);
            MapHorizon.Attach(root.transform);
            MapVault.Attach(root.transform, manifest.id);
            MapBuilt.Attach(root.transform, manifest.id);
            MapAir.Attach(root, manifest.mission);
            SpaceSky.Attach(root, manifest.space);
            MapCaves.Attach(root.transform, manifest.id);
            ClauseNineLight.Attach(root.transform, manifest.id);
            MapGravity.Attach(root, manifest.gravity);
            MapAloft.Attach(root.transform, manifest);
            MapSky.Attach(root, manifest);
            MapTowns.DressRoads(root.transform.Find("Roads"), vanilla, manifest.space);
            MapTowns.DressPlots(root.transform.Find("Plots"), vanilla);
            MapSharedTextures.BindPlotMaterials(root.transform, entry);
            int scenery = MapScenery.Place(root.transform, entry);
            int buildings = MapTowns.End();
            MapGround.CarrySystems(root.transform, vanilla);
            Plugin.Logger?.LogInfo("[Maps] Built " + manifest.displayName + ": " + chunks + " terrain tiles, " + strips +
                " airstrips, " + (settings.SeaLanes != null ? settings.SeaLanes.RoadNetwork.roads.Count : 0) + " sea lane legs, " + scenery + " scenery items, " + buildings + " of them the game's buildings" +
                (lakes > 0 ? ", " + lakes + " lakes" : "") +
                (rails.HasRails ? ", " + rails.LineCount + " rail lines (" + rails.TotalKm.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " km)" : ""));
            return settings;
        }
        catch (Exception error)
        {
            Plugin.Logger?.LogError("[Maps] " + manifest.displayName + " could not be built: " + error);
            return null;
        }
    }

    private static int Water(Transform root, MapManifest manifest)
    {
        Transform water = root.Find("Water");
        int sheets = water != null ? water.childCount : 0;
        MapManifest.Water[] boxes = manifest.water ?? Array.Empty<MapManifest.Water>();
        if (water != null)
        {
            foreach (Renderer lake in water.GetComponentsInChildren<Renderer>(true)) lake.shadowCastingMode = ShadowCastingMode.Off;
            foreach (Collider solid in water.GetComponentsInChildren<Collider>(true)) solid.enabled = false;
        }
        if (boxes.Length == 0)
        {
            MapGround.ClearCachedStockMaterials();
            return sheets;
        }
        if (water == null)
        {
            water = new GameObject("Water").transform;
            water.SetParent(root, false);
        }
        // Old manifests keep their own sheets; a map that declares water boxes wears the inland map's lake look when the game has loaded it.
        Material look = MapGround.ConsumeWaterLakeMaterial();
        if (look != null)
            foreach (Renderer sheet in water.GetComponentsInChildren<Renderer>(true))
            {
                var looks = new Material[sheet.sharedMaterials.Length];
                for (int i = 0; i < looks.Length; i++) looks[i] = look;
                sheet.sharedMaterials = looks;
            }
        for (int n = 0; n < boxes.Length; n++)
        {
            MapManifest.Water box = boxes[n];
            // WaterBlock tests the unit cube in its own space (|x|,|y|,|z| < .5): scale = size, centre half a depth below the surface.
            var block = new GameObject("waterblock_" + (string.IsNullOrEmpty(box.kind) ? "water" : box.kind) + "_" + n).transform;
            block.SetParent(water, false);
            block.SetLocalPositionAndRotation(new Vector3(box.x, box.y - box.sy * .5f, box.z), Quaternion.Euler(0f, box.yaw, 0f));
            block.localScale = new Vector3(box.sx, box.sy, box.sz);
            block.gameObject.AddComponent<WaterBlock>();
        }
        Plugin.Logger?.LogInfo("[Maps] " + manifest.displayName + " has " + boxes.Length + " water blocks (" +
            (look != null ? "sheets in the game's Water_lake look" : "sheets keep the map's own look") + ").");
        return sheets;
    }

    private static void Fill(MapSettings settings, MapEntry entry, MapSettings donor)
    {
        MapManifest m = entry.Manifest;
        settings.MapSize = new Vector2(m.sizeX, m.sizeY);
        settings.GridSizeX = m.gridX;
        settings.GridSizeY = m.gridY;
        settings.OffsetX = m.offsetX;
        settings.OffsetY = m.offsetY;
        settings.Latitude = m.latitude;
        settings.OceanBasecolor = entry.Bundle.LoadAsset<Texture2D>("ocean_color");
        settings.OceanDepthmap = entry.Bundle.LoadAsset<Texture2D>("ocean_depth");
        settings.TerrainColorMap = entry.Bundle.LoadAsset<Texture2D>("colormap");
        settings.MapImage = entry.Details.MapImage;
        settings.CameraPositionRotation = new PositionRotation
        {
            Position = new GlobalPosition(m.camera.x, m.camera.y, m.camera.z),
            Rotation = Quaternion.Euler(m.camera.pitch, m.camera.yaw, m.camera.roll),
        };
        var probe = new GameObject("ReflectionProbePoint");
        probe.transform.SetParent(settings.transform, false);
        probe.transform.localPosition = m.strips != null && m.strips.Length > 0 ? new Vector3(m.strips[0].x, m.strips[0].y + 200f, m.strips[0].z) : new Vector3(0f, 200f, 0f);
        settings.ReflectionProbePoint = probe.transform;
        settings.factionMusic = donor.factionMusic;
        settings.SeaLanes = SeaLanes(m);
        settings.RoadNetwork = Roads(m, settings.transform.Find("Roads"), settings.transform.Find("Rails"));
        entry.Owned.Add(settings.RoadNetwork);
        entry.Owned.Add(settings.SeaLanes);
    }

    private static RoadNetworkSO SeaLanes(MapManifest manifest)
    {
        var asset = ScriptableObject.CreateInstance<RoadNetworkSO>();
        asset.hideFlags = HideFlags.DontUnloadUnusedAsset;
        asset.RoadNetwork = new RoadNetwork();
        foreach (MapManifest.Lane lane in manifest.lanes ?? Array.Empty<MapManifest.Lane>())
            for (int i = 0; i + 3 < lane.points.Length; i += 2)
            {
                var road = new Road();
                road.AddPoint(new GlobalPosition(lane.points[i], 0f, lane.points[i + 1]));
                road.AddPoint(new GlobalPosition(lane.points[i + 2], 0f, lane.points[i + 3]));
                road.CalcLength();
                asset.RoadNetwork.roads.Add(road);
            }
        return asset;
    }

    private static RoadNetworkSO Roads(MapManifest manifest, Transform baked, Transform bakedRails)
    {
        var asset = ScriptableObject.CreateInstance<RoadNetworkSO>();
        asset.hideFlags = HideFlags.DontUnloadUnusedAsset;
        asset.RoadNetwork = new RoadNetwork();
        // The bake's bridge_N decks under Roads and Rails, in map metres; a deck's mesh reaches length/2 along its local z.
        var bridges = new List<(Vector2 At, float Reach)>();
        var railBridges = new List<(Vector2 At, float Reach)>();
        CollectBridges(baked, bridges);
        CollectBridges(bakedRails, railBridges);
        foreach (MapManifest.Way way in manifest.roads ?? Array.Empty<MapManifest.Way>())
            for (int i = 0; way != null && way.points != null && i + 5 < way.points.Length; i += 3)
            {
                var road = new Road();
                road.AddPoint(new GlobalPosition(way.points[i], way.points[i + 1], way.points[i + 2]));
                road.AddPoint(new GlobalPosition(way.points[i + 3], way.points[i + 4], way.points[i + 5]));
                var middle = new Vector2(way.points[i] + way.points[i + 3], way.points[i + 2] + way.points[i + 5]) * .5f;
                road.SetBridge(HitsBridge(bridges, middle));
                road.CalcLength();
                asset.RoadNetwork.roads.Add(road);
            }
        // Permanent railways join the game's road network so vehicle pathfinding and AI commanders can route armoured trains
        // along ground lines and across elevated viaducts (e.g. Kaizen's Freight Line).
        foreach (MapManifest.Rail rail in manifest.rails ?? Array.Empty<MapManifest.Rail>())
        {
            if (rail == null || rail.points == null || rail.points.Length < 6) continue;
            int count = rail.points.Length / 3;
            int segCount = rail.loop ? count : count - 1;
            for (int s = 0; s < segCount; s++)
            {
                int a = s * 3;
                int b = ((s + 1) % count) * 3;
                float ax = rail.points[a], ay = rail.points[a + 1], az = rail.points[a + 2];
                float bx = rail.points[b], by = rail.points[b + 1], bz = rail.points[b + 2];
                if (!float.IsFinite(ax + ay + az + bx + by + bz)) continue;
                float hdx = bx - ax, hdz = bz - az;
                if (hdx * hdx + hdz * hdz < 0.0025f) continue;
                var road = new Road();
                road.AddPoint(new GlobalPosition(ax, ay, az));
                road.AddPoint(new GlobalPosition(bx, by, bz));
                var middle = new Vector2(ax + bx, az + bz) * .5f;
                bool isBridge = rail.elevated || IsRailBridge(rail, railBridges, bridges, middle);
                road.SetBridge(isBridge);
                road.CalcLength();
                asset.RoadNetwork.roads.Add(road);
            }
        }
        return asset;
    }

    private static void CollectBridges(Transform baked, List<(Vector2 At, float Reach)> dest)
    {
        if (baked == null) return;
        foreach (Transform deck in baked)
        {
            var filter = deck.name.StartsWith("bridge_", StringComparison.Ordinal) ? deck.GetComponent<MeshFilter>() : null;
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            if (mesh != null) dest.Add((new Vector2(deck.localPosition.x, deck.localPosition.z), mesh.bounds.extents.z));
        }
    }

    private static bool HitsBridge(List<(Vector2 At, float Reach)> bridges, Vector2 middle)
    {
        for (int b = 0; b < bridges.Count; b++)
            if (Vector2.Distance(bridges[b].At, middle) <= bridges[b].Reach) return true;
        return false;
    }

    private static bool IsRailBridge(
        MapManifest.Rail rail,
        List<(Vector2 At, float Reach)> railBridges,
        List<(Vector2 At, float Reach)> roadBridges,
        Vector2 middle)
    {
        if (rail.bridges != null)
        {
            for (int b = 0; b < rail.bridges.Length; b++)
            {
                MapManifest.RailBridge span = rail.bridges[b];
                if (span == null) continue;
                float reach = Mathf.Max(span.length * 0.5f + 10f, 10f);
                if (Vector2.Distance(new Vector2(span.x, span.z), middle) <= reach) return true;
            }
        }
        return HitsBridge(railBridges, middle) || HitsBridge(roadBridges, middle);
    }

    private static void GpuTerrain(Transform root, MapEntry entry)
    {
        MapManifest.TerrainInfo info = entry.Manifest.terrain;
        var decodeClock = System.Diagnostics.Stopwatch.StartNew();
        ushort[] samples;
        var heightBin = entry.Bundle.LoadAsset<TextAsset>("height_r16");
        if (heightBin != null)
        {
            samples = MapHeightCodec.DecodeR16(heightBin.bytes, out int decodedRes);
            Resources.UnloadAsset(heightBin);
            if (decodedRes != info.res || samples.Length != info.res * info.res)
                throw new InvalidOperationException("the bundle's compressed height_r16 does not match " + info.res + "²");
        }
        else
        {
            var height = entry.Bundle.LoadAsset<Texture2D>("height");
            if (height == null || height.width != info.res || height.height != info.res || height.format != TextureFormat.R16 || !height.isReadable)
                throw new InvalidOperationException("the bundle's GPU terrain lacks height_r16 or a readable " + info.res + "² R16 height");
            samples = height.GetPixelData<ushort>(0).ToArray();
            Resources.UnloadAsset(height);
        }
        double heightMs = decodeClock.Elapsed.TotalMilliseconds;

        var texture = new Texture2D(info.res, info.res, TextureFormat.R16, false, true) { name = "TerrainHeight", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        texture.SetPixelData(samples, 0);
        texture.Apply(false, true);

        float[] floats;
        var nodesClock = System.Diagnostics.Stopwatch.StartNew();
        var nodes = entry.Bundle.LoadAsset<TextAsset>("nodes");
        if (nodes != null)
        {
            byte[] raw = nodes.bytes;
            floats = new float[raw.Length / 4];
            Buffer.BlockCopy(raw, 0, floats, 0, floats.Length * 4);
            Resources.UnloadAsset(nodes);
        }
        else
        {
            int maxDepth = info.depth > 0 ? info.depth : TerrainQuadtree.MaxDepth(info.res * info.cell);
            var heights = new float[samples.Length];
            float invScale = info.span / 65535f;
            for (int i = 0; i < heights.Length; i++) heights[i] = samples[i] * invScale + info.floor;
            floats = TerrainQuadtree.BuildNodes(heights, info.res, maxDepth, info.cell);
        }
        double nodesMs = nodesClock.Elapsed.TotalMilliseconds;

        entry.Field = new TerrainField(samples, info.res, info.cell, info.floor, info.span);
        entry.HeightTexture = texture;
        entry.Owned.Add(texture);
        entry.Nodes = floats;
        PhysicsMaterial ground = GameAssets.i != null ? GameAssets.i.terrainMaterial : null;
        if (ground == null) throw new InvalidOperationException("the game's terrain physics material was not found");
        long before = MapCatalog.WorkingSetMiB();
        entry.Owned.Add(MapTerrainCollider.Build(root, entry.Field, info.holes, ground, out entry.ColliderMs));
        entry.ColliderWorkingSetMiB = MapCatalog.WorkingSetMiB() - before;
        Plugin.Logger?.LogInfo("[Maps] " + entry.Manifest.displayName + " collides on one TerrainCollider of " + entry.Field.ColliderSide + "² vertices (" + entry.Field.ColliderCell.ToString(System.Globalization.CultureInfo.InvariantCulture) + " m cells), built in " +
            entry.ColliderMs.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + " ms (height " +
            heightMs.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + " ms, nodes " +
            nodesMs.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + " ms, working set +" + entry.ColliderWorkingSetMiB + " MiB).");
    }

    private static int MarkTerrain(Transform terrain, bool allowEmpty)
    {
        if (terrain == null || (!allowEmpty && terrain.childCount == 0)) throw new InvalidOperationException("the bundle has no Terrain chunks");
        PhysicsMaterial ground = GameAssets.i != null ? GameAssets.i.terrainMaterial : null;
        if (ground == null) throw new InvalidOperationException("the game's terrain physics material was not found");
        foreach (Transform chunk in terrain)
        {
            foreach (Transform part in chunk.GetComponentsInChildren<Transform>(true)) part.gameObject.layer = PhysicsLayers.Statics;
            foreach (MeshCollider collider in chunk.GetComponentsInChildren<MeshCollider>(true)) collider.sharedMaterial = ground;
        }
        return terrain.childCount;
    }

    private static List<NetworkIdentity> BuildAirbases(Transform airfields, MapEntry entry, MapSettings[] vanilla, RoadNetwork network)
    {
        MapManifest manifest = entry.Manifest;
        var identities = new List<NetworkIdentity>();
        var fieldBuildings = new List<Building>();
        var donors = new List<Airbase>();
        if (vanilla != null)
        {
            foreach (MapSettings map in vanilla)
            {
                if (map == null) continue;
                foreach (Building b in map.GetComponentsInChildren<Building>(true))
                    if (b != null && b.MapAirbase != null) fieldBuildings.Add(b);
                foreach (Airbase a in map.GetComponentsInChildren<Airbase>(true))
                {
                    if (a == null || a.attachedUnit != null || a.runways == null || a.runways.Length == 0 ||
                        a.runways[0].Start == null || a.runways[0].End == null ||
                        Mathf.Abs(a.runways[0].Start.position.y - a.runways[0].End.position.y) >= 1f) continue;
                    for (int b = 0; b < fieldBuildings.Count; b++)
                        if (fieldBuildings[b].MapAirbase == a && fieldBuildings[b].GetComponentInChildren<Hangar>(true) != null)
                        { donors.Add(a); break; }
                }
            }
        }
        if (airfields == null || donors.Count == 0)
        {
            Plugin.Logger?.LogWarning("[Maps] No vanilla airbase to copy: " + manifest.displayName + " has no land bases, carriers still work.");
            return identities;
        }
        fieldBuildings.AddRange(MapFieldCopy.Buildings);

        for (int n = 0; n < manifest.strips.Length; n++)
        {
            MapManifest.Strip strip = manifest.strips[n];
            Transform pad = airfields.Find("strip_" + n);
            if (pad == null && strip.Based)
            {
                pad = new GameObject("strip_" + n).transform;
                pad.SetParent(airfields, false);
                pad.SetPositionAndRotation(new Vector3(strip.x, strip.y, strip.z), Quaternion.Euler(0f, strip.heading, 0f));
            }
            if (pad == null) continue;
            Airbase copied = MapFieldCopy.Airbases.Find(a => a.name.Equals(strip.donor, StringComparison.OrdinalIgnoreCase));
            Airbase donor = copied != null ? copied : donors.Find(a => a.name.Equals(strip.donor, StringComparison.OrdinalIgnoreCase));
            if (donor == null)
            {
                if (!strip.HasAirfieldPlan && !string.IsNullOrEmpty(strip.donor)) Plugin.Logger?.LogWarning("[Maps] " + strip.name + " wants the game's " + strip.donor + ", which none of its maps has: the nearest in length instead.");
                float bestDiff = float.PositiveInfinity;
                for (int d = 0; d < donors.Count; d++)
                {
                    float diff = Mathf.Abs(RunwaySpan(donors[d].runways[0]) - strip.length);
                    if (diff < bestDiff) { bestDiff = diff; donor = donors[d]; }
                }
            }
            if (strip.HasAirfieldPlan) { MapAirfields.Build(manifest, n, pad, donor, identities, vanilla); continue; }
            foreach (Renderer baked in pad.GetComponentsInChildren<Renderer>(true)) baked.enabled = false;
            foreach (Collider baked in pad.GetComponentsInChildren<Collider>(true)) baked.enabled = false;

            Vector3 pivot = (donor.runways[0].Start.position + donor.runways[0].End.position) * .5f;
            Vector3 along = donor.runways[0].End.position - donor.runways[0].Start.position;
            along.y = 0f;
            Vector3 forward = pad.forward;
            forward.y = 0f;
            Quaternion turn = Quaternion.Euler(0f, Vector3.SignedAngle(along, forward, Vector3.up), 0f);
            var target = new Vector3(strip.x, strip.y + (copied != null ? MapFieldCopy.Lift : 0f), strip.z);
            Vector3 Place(Vector3 p) => target + turn * (p - pivot);

            var copy = Object.Instantiate(donor.gameObject, airfields);
            copy.name = "airbase_" + manifest.id + "_" + (n + 1);
            copy.transform.SetPositionAndRotation(Place(donor.transform.position), turn * donor.transform.rotation);
            var airbase = copy.GetComponent<Airbase>();
            airbase.MapTower = null;
            if (airbase.taxiNetwork != null && airbase.taxiNetwork.roads != null)
                foreach (Road road in airbase.taxiNetwork.roads)
                {
                    for (int i = 0; i < road.points.Count; i++) road.points[i] = new GlobalPosition(Place(road.points[i].AsVector3()));
                    road.UpdateBB();
                    road.CalcLength();
                }

            int hangars = 0;
            for (int b = 0; b < fieldBuildings.Count; b++)
            {
                Building original = fieldBuildings[b];
                if (original.MapAirbase != donor) continue;
                var made = Object.Instantiate(original.gameObject, airfields);
                made.transform.SetPositionAndRotation(Place(original.transform.position), turn * original.transform.rotation);
                var building = made.GetComponent<Building>();
                building.MapAirbase = airbase;
                building.MapUniqueName = original.MapUniqueName + "_" + manifest.id + "_" + (n + 1);
                foreach (Hangar hangar in made.GetComponentsInChildren<Hangar>(true)) { hangar.parentAirbase = airbase; hangars++; }
                if (donor.MapTower == original) airbase.MapTower = building;
                var identity = made.GetComponent<NetworkIdentity>();
                if (identity != null) identities.Add(identity);
            }

            SavedAirbase saved = airbase.airbaseSettings;
            if (saved != null)
            {
                saved.UniqueName = manifest.displayName + " Strip " + (n + 1);
                saved.DisplayName = string.IsNullOrEmpty(strip.name) ? saved.UniqueName : strip.name;
                saved.faction = "";
                saved.Tower = airbase.MapTower != null ? airbase.MapTower.MapUniqueName : "";
            }
            identities.Add(copy.GetComponent<NetworkIdentity>());
            if (copied != null) MapFieldCopy.Lay(copied, airfields, Place, turn, entry.Field, network, strip.y);
            Plugin.Logger?.LogInfo($"[Maps] {manifest.displayName} Strip {n + 1}: the game's {donor.name} as is " +
                $"({RunwaySpan(donor.runways[0]):F0} m runway, {hangars} hangars).");
        }
        return identities;
    }

    private static float RunwaySpan(Airbase.Runway runway)
    {
        Vector3 along = runway.End.position - runway.Start.position;
        along.y = 0f;
        return along.magnitude;
    }
}

/// <summary>The map's airbases and towns on the network, as game 0.34's NetworkMap did: the server spawns each under a fixed
/// prefab hash, a client hands its own copy back when that spawn arrives. Every peer builds the same map, in the same order.</summary>
internal sealed class MapNetworkObjects : MonoBehaviour
{
    private const int MapPrefix = 77;
    public NetworkIdentity[] Objects = Array.Empty<NetworkIdentity>();
    private ClientObjectManager registered;

    private static int Hash(int index) => (MapPrefix << 24) | (index & 0xFFFFFF);

    internal void Spawn()
    {
        NetworkManagerNuclearOption net = NetworkManagerNuclearOption.i;
        if (net == null) return;
        if (net.Server.Active)
        {
            for (int i = 0; i < Objects.Length; i++)
                if (Objects[i] != null && !Objects[i].IsSpawned && !Objects[i].SpawnedFromInstantiate)
                    net.ServerObjectManager.Spawn(Objects[i], Hash(i));
        }
        else if (net.Client.Active && registered == null)
        {
            registered = net.ClientObjectManager;
            for (int i = 0; i < Objects.Length; i++)
            {
                NetworkIdentity mine = Objects[i];
                registered.UnregisterSpawnHandler(Hash(i));
                registered.RegisterSpawnHandler(Hash(i), (SpawnHandlerDelegate)(_ => mine), _ => { });
            }
        }
    }

    private void OnDestroy()
    {
        if (registered == null) return;
        for (int i = 0; i < Objects.Length; i++) registered.UnregisterSpawnHandler(Hash(i));
        registered = null;
    }
}

/// <summary>Activates a custom map's permanent railway index on the live map instance and clears it cleanly on unload.</summary>
internal sealed class MapRailHolder : MonoBehaviour
{
    private static readonly Dictionary<string, MapRailNetwork> templates = new Dictionary<string, MapRailNetwork>(StringComparer.Ordinal);
    private static PortLease<IMapRailPort> lease;
    private static MapRailHolder active;

    public string mapKey = "";  // public: the map stands as a template first, and only serialized fields copy to the live map
    private MapRailNetwork bound;

    internal static void BindLease(PortLease<IMapRailPort> portLease)
    {
        lease = portLease;
        if (lease != null && active != null && active.bound != null)
            lease.Set(active.bound);
    }

    internal static void Attach(GameObject root, string key, MapRailNetwork network)
    {
        if (root == null || string.IsNullOrEmpty(key) || network == null || !network.HasRails) return;
        templates[key] = network;
        root.AddComponent<MapRailHolder>().mapKey = key;
    }

    internal static void ClearAll()
    {
        active = null;
        MapRailNetwork.Active = null;
        lease?.Clear();
        templates.Clear();
    }

    private void OnEnable()
    {
        if (string.IsNullOrEmpty(mapKey) || !templates.TryGetValue(mapKey, out MapRailNetwork network)) return;
        bound = network;
        active = this;
        MapRailNetwork.Active = network;
        lease?.Set(network);
    }

    private void OnDisable() => Release();

    private void OnDestroy() => Release();

    private void Release()
    {
        if (active != this) return;
        active = null;
        if (ReferenceEquals(MapRailNetwork.Active, bound)) MapRailNetwork.Active = null;
        lease?.Clear();
        bound = null;
    }
}
