using System;
using System.Collections.Generic;
using System.Linq;
using Mirage;
using NuclearOption.SavedMission;
using NuclearOption.SceneLoading;
using RoadPathfinding;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using BoscaliSummer.Core;
using BoscaliSummer.Features.Maps.Domain;

namespace BoscaliSummer.Features.Maps.Runtime
{
    internal static class MapBuilder
    {
        private const int MapPrefix = 77;
        private static GameObject holder;

        public static MapSettings Build(MapEntry entry, MapSettingsManager manager)
        {
            MapManifest manifest = entry.Manifest;
            try
            {
                MapSettings donor = manager.Maps.Where(m => m != null && m.Prefab != null && !MapGround.IsOurs(m.Prefab)).Select(m => m.Prefab).FirstOrDefault();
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
                if (entry.Manifest.terrain != null) GpuTerrain(root.transform, entry);
                int chunks = MarkTerrain(root.transform.Find("Terrain"));
                MapGround.Dress(root.transform.Find("Terrain"), entry, manager);
                List<NetworkIdentity> identities = BuildAirbases(root.transform.Find("Airfields"), entry, manager);
                NetworkIdentity towns = MapTowns.Begin(root.transform, manager);
                if (towns != null) identities.Add(towns);
                int strips = identities.Count(i => i != null && i.GetComponent<Airbase>() != null);
                var network = root.AddComponent<NetworkMap>();
                network.MapPrefix = MapPrefix;
                network.NetworkObjects = identities.ToArray();
                settings.NetworkMap = network;
                int lakes = Water(root.transform.Find("Water"));
                MapHorizon.Attach(root.transform);
                MapVault.Attach(root.transform);
                MapTowns.DressRoads(root.transform.Find("Roads"), manager);
                MapTowns.DressPlots(root.transform.Find("Plots"), manager);
                int scenery = MapScenery.Place(root.transform, entry);
                int buildings = MapTowns.End();
                Plugin.Logger?.LogInfo("[Maps] Built " + manifest.displayName + ": " + chunks + " terrain tiles, " + strips +
                    " airstrips, " + (settings.SeaLanes != null ? settings.SeaLanes.RoadNetwork.roads.Count : 0) + " sea lane legs, " + scenery + " scenery items, " + buildings + " of them the game's buildings" +
                    (lakes > 0 ? ", " + lakes + " lakes" : ""));
                return settings;
            }
            catch (Exception error)
            {
                Plugin.Logger?.LogError("[Maps] " + manifest.displayName + " could not be built: " + error);
                return null;
            }
        }

        private static int Water(Transform water)
        {
            if (water == null) return 0;
            foreach (Renderer lake in water.GetComponentsInChildren<Renderer>(true)) lake.shadowCastingMode = ShadowCastingMode.Off;
            foreach (Collider solid in water.GetComponentsInChildren<Collider>(true)) solid.enabled = false;
            return water.childCount;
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
            settings.RoadNetwork = Roads(m, settings.transform.Find("Roads"));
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

        private static RoadNetworkSO Roads(MapManifest manifest, Transform baked)
        {
            var asset = ScriptableObject.CreateInstance<RoadNetworkSO>();
            asset.hideFlags = HideFlags.DontUnloadUnusedAsset;
            asset.RoadNetwork = new RoadNetwork();
            // The bake's bridge_N decks under Roads, in map metres; a deck's mesh reaches length/2 along its local z.
            var bridges = new List<(Vector2 At, float Reach)>();
            foreach (Transform deck in baked != null ? baked.Cast<Transform>() : Enumerable.Empty<Transform>())
            {
                var filter = deck.name.StartsWith("bridge_", StringComparison.Ordinal) ? deck.GetComponent<MeshFilter>() : null;
                Mesh mesh = filter != null ? filter.sharedMesh : null;
                if (mesh != null) bridges.Add((new Vector2(deck.localPosition.x, deck.localPosition.z), mesh.bounds.extents.z));
            }
            foreach (MapManifest.Way way in manifest.roads ?? Array.Empty<MapManifest.Way>())
                for (int i = 0; way != null && way.points != null && i + 5 < way.points.Length; i += 3)
                {
                    var road = new Road();
                    road.AddPoint(new GlobalPosition(way.points[i], way.points[i + 1], way.points[i + 2]));
                    road.AddPoint(new GlobalPosition(way.points[i + 3], way.points[i + 4], way.points[i + 5]));
                    var middle = new Vector2(way.points[i] + way.points[i + 3], way.points[i + 2] + way.points[i + 5]) * .5f;
                    road.SetBridge(bridges.Any(b => Vector2.Distance(b.At, middle) <= b.Reach));
                    road.CalcLength();
                    asset.RoadNetwork.roads.Add(road);
                }
            return asset;
        }

        /// <summary>
        /// A GPU-terrain bundle (map.json <c>terrain</c>, kit docs/map-overhaul/R8-GPU-TERRAIN-DEM.md R8.1.9): keeps the base field
        /// on the CPU, reads the baked quadtree nodes, and adds the ground's
        /// TerrainCollider. The GPU draw itself is set up on the live map (<see cref="MapGround.Attach"/>).
        /// </summary>
        private static void GpuTerrain(Transform root, MapEntry entry)
        {
            MapManifest.TerrainInfo info = entry.Manifest.terrain;
            var height = entry.Bundle.LoadAsset<Texture2D>("height");
            var nodes = entry.Bundle.LoadAsset<TextAsset>("nodes");
            if (height == null || nodes == null || height.width != info.res || height.height != info.res || height.format != TextureFormat.R16 || !height.isReadable)
                throw new InvalidOperationException("the bundle's GPU terrain lacks a readable " + info.res + "² R16 height or its nodes");
            ushort[] samples = height.GetPixelData<ushort>(0).ToArray();
            // The game's texture quality drops the top mip of every mipmapped texture (QualitySettings.globalTextureMipmapLimit
            // was 1 in the T3 sim), so the bundle's 4096² texture is 2048² on the GPU and BS_Height's Loads read zeros. A
            // texture without mips keeps every texel: the GPU gets one made from the CPU copy, and the bundle's is let go.
            var texture = new Texture2D(info.res, info.res, TextureFormat.R16, false, true) { name = "TerrainHeight", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            texture.SetPixelData(samples, 0);
            texture.Apply(false, true);
            Resources.UnloadAsset(height);
            byte[] raw = nodes.bytes;
            var floats = new float[raw.Length / 4];
            Buffer.BlockCopy(raw, 0, floats, 0, floats.Length * 4);
            entry.Field = new TerrainField(samples, info.res, info.cell, info.floor, info.span);
            entry.HeightTexture = texture;
            entry.Owned.Add(texture);
            entry.Nodes = floats;
            PhysicMaterial ground = GameAssets.i != null ? GameAssets.i.terrainMaterial : null;
            if (ground == null) throw new InvalidOperationException("the game's terrain physics material was not found");
            long before = MapCatalog.WorkingSetMiB();
            entry.Owned.Add(Terrain.MapTerrainCollider.Build(root, entry.Field, info.holes, ground, out entry.ColliderMs));
            entry.ColliderWorkingSetMiB = MapCatalog.WorkingSetMiB() - before;
            Plugin.Logger?.LogInfo("[Maps] " + entry.Manifest.displayName + " collides on one TerrainCollider of " + entry.Field.ColliderSide + "² vertices, built in " +
                entry.ColliderMs.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + " ms (working set +" + entry.ColliderWorkingSetMiB + " MiB).");
        }

        /// <summary>The game knows ground by its physics material: grass, tree scatter and landing-gear sink all test for it. A GPU
        /// bundle's fallback chunks have no collider (its ground collides on the TerrainCollider), so here they only get the layer.</summary>
        private static int MarkTerrain(Transform terrain)
        {
            if (terrain == null || terrain.childCount == 0) throw new InvalidOperationException("the bundle has no Terrain chunks");
            PhysicMaterial ground = GameAssets.i != null ? GameAssets.i.terrainMaterial : null;
            if (ground == null) throw new InvalidOperationException("the game's terrain physics material was not found");
            foreach (Transform chunk in terrain)
            {
                foreach (Transform part in chunk.GetComponentsInChildren<Transform>(true)) part.gameObject.layer = PhysicsLayers.Statics;
                foreach (MeshCollider collider in chunk.GetComponentsInChildren<MeshCollider>(true)) collider.sharedMaterial = ground;
            }
            return terrain.childCount;
        }

        // Use the baked airport plan when present. Older strips without one use a complete stock airbase.
        private static List<NetworkIdentity> BuildAirbases(Transform airfields, MapEntry entry, MapSettingsManager manager)
        {
            MapManifest manifest = entry.Manifest;
            var identities = new List<NetworkIdentity>();
            MapSettings[] vanilla = manager.Maps.Where(m => m != null && m.Prefab != null && !MapGround.IsOurs(m.Prefab))
                .Select(m => m.Prefab).ToArray();
            Building[] fieldBuildings = vanilla.SelectMany(m => m.GetComponentsInChildren<Building>(true)).Where(b => b.MapAirbase != null).ToArray();
            Airbase[] donors = vanilla.SelectMany(m => m.GetComponentsInChildren<Airbase>(true))
                .Where(a => a.attachedUnit == null && a.runways != null && a.runways.Length > 0 && a.runways[0].Start != null && a.runways[0].End != null)
                // Our strips are flat: a sloped runway (airbase_island5 climbs 6 m) would dip under or stand above the terrain.
                .Where(a => Mathf.Abs(a.runways[0].Start.position.y - a.runways[0].End.position.y) < 1f)
                .Where(a => fieldBuildings.Any(b => b.MapAirbase == a && b.GetComponentInChildren<Hangar>(true) != null))
                .ToArray();
            if (airfields == null || donors.Length == 0)
            {
                Plugin.Logger?.LogWarning("[Maps] No vanilla airbase to copy: " + manifest.displayName + " has no land bases, carriers still work.");
                return identities;
            }

            for (int n = 0; n < manifest.strips.Length; n++)
            {
                MapManifest.Strip strip = manifest.strips[n];
                Transform pad = airfields.Find("strip_" + n);
                if (pad == null) continue;
                Airbase donor = donors.FirstOrDefault(a => a.name.Equals(strip.donor, StringComparison.OrdinalIgnoreCase));
                if (donor == null) donor = donors.OrderBy(a => Mathf.Abs(RunwaySpan(a.runways[0]) - strip.length)).First();
                if (strip.HasAirfieldPlan)
                {
                    MapAirfields.Build(manifest, n, pad, donor, identities, manager);
                    continue;
                }
                foreach (Renderer baked in pad.GetComponentsInChildren<Renderer>(true)) baked.enabled = false;
                foreach (Collider baked in pad.GetComponentsInChildren<Collider>(true)) baked.enabled = false;

                Vector3 pivot = (donor.runways[0].Start.position + donor.runways[0].End.position) * .5f;
                Vector3 along = donor.runways[0].End.position - donor.runways[0].Start.position;
                along.y = 0f;
                Vector3 forward = pad.forward;
                forward.y = 0f;
                Quaternion turn = Quaternion.Euler(0f, Vector3.SignedAngle(along, forward, Vector3.up), 0f);
                var target = new Vector3(strip.x, strip.y, strip.z);
                Vector3 Place(Vector3 p) => target + turn * (p - pivot);

                var copy = Object.Instantiate(donor.gameObject, airfields);
                copy.name = "airbase_" + manifest.id + "_" + (n + 1);
                copy.transform.SetPositionAndRotation(Place(donor.transform.position), turn * donor.transform.rotation);
                var airbase = copy.GetComponent<Airbase>();
                airbase.MapTower = null;
                // The taxi network is stored in world coordinates, so it does not follow the transform.
                foreach (Road road in airbase.taxiNetwork?.roads ?? new List<Road>())
                {
                    for (int i = 0; i < road.points.Count; i++) road.points[i] = new GlobalPosition(Place(road.points[i].AsVector3()));
                    road.UpdateBB();
                    road.CalcLength();
                }

                int hangars = 0;
                foreach (Building original in fieldBuildings.Where(b => b.MapAirbase == donor))
                {
                    var made = Object.Instantiate(original.gameObject, airfields);
                    made.transform.SetPositionAndRotation(Place(original.transform.position), turn * original.transform.rotation);
                    var building = made.GetComponent<Building>();
                    building.MapAirbase = airbase;
                    building.MapUniqueName = original.MapUniqueName + "_" + manifest.id + "_" + (n + 1);
                    foreach (Hangar hangar in made.GetComponentsInChildren<Hangar>(true))
                    {
                        hangar.parentAirbase = airbase;
                        hangars++;
                    }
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
}
