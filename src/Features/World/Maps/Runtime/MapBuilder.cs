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
                int chunks = MarkTerrain(root.transform.Find("Terrain"));
                MapGround.Dress(root.transform.Find("Terrain"), entry, manager);
                List<NetworkIdentity> identities = BuildAirbases(root.transform.Find("Airfields"), entry, manager);
                NetworkIdentity towns = MapTowns.Begin(root.transform, manager);
                if (towns != null) identities.Add(towns);
                int strips = identities.Count - (towns != null ? 1 : 0);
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

        private static List<NetworkIdentity> BuildAirbases(Transform airfields, MapEntry entry, MapSettingsManager manager)
        {
            MapManifest manifest = entry.Manifest;
            var identities = new List<NetworkIdentity>();
            MapSettings[] vanilla = manager.Maps.Where(m => m != null && m.Prefab != null && !MapGround.IsOurs(m.Prefab))
                .Select(m => m.Prefab).ToArray();
            Airbase[] donors = vanilla.SelectMany(m => m.GetComponentsInChildren<Airbase>(true))
                .Where(a => a.runways != null && a.runways.Length == 1 && a.runways[0].Start != null && a.runways[0].End != null)
                .ToArray();
            if (airfields == null || donors.Length == 0)
            {
                Plugin.Logger?.LogWarning("[Maps] No vanilla airstrip to copy: " + manifest.displayName + " has no land bases, carriers still work.");
                return identities;
            }
            var materials = new Dictionary<string, Material>();
            foreach (MapSettings map in vanilla)
                foreach (MeshRenderer part in map.GetComponentsInChildren<MeshRenderer>(true))
                    foreach (Material material in part.sharedMaterials)
                        if (material != null && !materials.ContainsKey(material.name)) materials.Add(material.name, material);

            for (int n = 0; n < manifest.strips.Length; n++)
            {
                MapManifest.Strip strip = manifest.strips[n];
                Transform pad = airfields.Find("strip_" + n);
                if (pad == null) continue;
                bool paved = strip.surface == "asphalt";
                var donor = donors.FirstOrDefault(a => a.name.Equals(strip.donor, StringComparison.OrdinalIgnoreCase));
                if (donor == null && paved) donor = donors.FirstOrDefault(a => a.name == "airbase_desert1");
                if (donor == null) donor = donors
                    .OrderBy(a => a.name.StartsWith("highwaystrip", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                    .ThenBy(a => Mathf.Abs(RunwaySpan(a.runways[0]) - strip.length)).First();

                var copy = Object.Instantiate(donor.gameObject, airfields);
                copy.name = "airbase_" + manifest.id + "_" + (n + 1);
                var airbase = copy.GetComponent<Airbase>();
                airbase.MapTower = null;
                var runway = airbase.runways[0];
                Vector3 forward = pad.forward;
                Vector3 along = runway.End.position - runway.Start.position;
                along.y = 0f;
                float originalLength = along.magnitude;
                float originalWidth = runway.GetWidth();
                var midpoint = new Vector3(strip.x, strip.y + .15f, strip.z);
                Quaternion turn = Quaternion.FromToRotation(along, forward);
                copy.transform.rotation = turn * copy.transform.rotation;
                copy.transform.position += midpoint - (runway.Start.position + runway.End.position) * .5f;
                float length = paved && Mathf.Abs(originalLength - strip.length) < 1f ? originalLength : strip.length;
                float width = strip.width > 0f ? strip.width : originalWidth;
                runway.Start.position = midpoint - forward * (length * .5f);
                runway.End.position = midpoint + forward * (length * .5f);
                runway.width = width;
                foreach (Collider collider in copy.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
                // The donor's numbers and bars only fit a strip on its own bearing (either way) and of about its length.
                float bearing = Mathf.Abs(Mathf.DeltaAngle(Mathf.Atan2(along.x, along.z) * Mathf.Rad2Deg, strip.heading));
                float stretch = strip.length / originalLength;
                bool fits = Mathf.Min(bearing, 180f - bearing) <= 5f && stretch >= .9f && stretch <= 1.1f;
                bool painted = false;
                bool native = paved && MapAirfieldPaving.TryBorrow(airbase, pad, entry, strip, length / originalLength, width / originalWidth, fits, out painted);
                MapAirfieldPaving.Lights(airbase, pad, length / originalLength, width / originalWidth, paved);
                foreach (Collider collider in pad.GetComponentsInChildren<Collider>(true)) collider.gameObject.layer = PhysicsLayers.Statics;
                ExtendApron(pad, strip, PensReach(manifest, n));
                DressPaving(pad, materials, native, painted);

                airbase.taxiNetwork = Network(strip.taxi);
                Exits(airbase, runway, strip);
                Service(airbase, strip);
                Pads(airbase, strip);
                SavedAirbase saved = airbase.airbaseSettings;
                if (saved != null)
                {
                    saved.UniqueName = manifest.displayName + " Strip " + (n + 1);
                    saved.DisplayName = string.IsNullOrEmpty(strip.name) ? saved.UniqueName : strip.name;
                    saved.faction = "";
                    saved.Tower = "";
                    saved.roads = airbase.taxiNetwork;
                    saved.ServicePoints = Points(strip.service);
                    saved.VerticalLandingPoints = Points(strip.pad);
                    if (saved.runways != null && saved.runways.Count > 0 && saved.runways[0] != null)
                    {
                        SavedRunway layout = saved.runways[0];
                        layout.Width = width;
                        layout.Start = new GlobalPosition(runway.Start.position);
                        layout.End = new GlobalPosition(runway.End.position);
                        layout.exitPoints = runway.exitPoints.Select(p => new GlobalPosition(p.position)).ToArray();
                    }
                }
                identities.Add(copy.GetComponent<NetworkIdentity>());
                Plugin.Logger?.LogInfo($"[Maps] {manifest.displayName} Strip {n + 1}: {donor.name}, {length:F1} x {width:F1} m, " +
                    $"{(native ? painted ? "native runway and markings" : "native runway, generated markings" : "generated runway surface")}, local taxi and mission hangars.");
            }
            return identities;
        }

        // The baked apron slab (0.12 m above the strip) ends at along ±pave[0], through some revetments and shelters: a wheel
        // on each side banks the aircraft past 2.87° and the game's taxi AI abandons it. Extend the slab under every pen.
        private static void ExtendApron(Transform pad, MapManifest.Strip strip, float reach)
        {
            if (strip.pave == null || strip.pave.Length < 3 || strip.pave[0] <= 0f || strip.pave[2] <= strip.pave[1]) return;
            float half = Mathf.Max(strip.pave[0], reach), length = half - strip.pave[0];
            if (length <= 0f) return;
            // One box past each end of the baked slab, none coplanar with it; no PhysicMaterial, like the slab, so
            // LandingGear treats it as tarmac (terrainMaterial would make wheels sink and drag as on dirt).
            foreach (float end in new[] { -1f, 1f })
            {
                var extension = new GameObject("apron_extension").AddComponent<BoxCollider>();
                extension.transform.SetParent(pad, false);
                extension.gameObject.layer = PhysicsLayers.Statics;
                extension.center = new Vector3((strip.pave[1] + strip.pave[2]) * .5f, ApronTop - .5f, end * (strip.pave[0] + length * .5f));
                extension.size = new Vector3(strip.pave[2] - strip.pave[1], 1f, length);
            }
        }

        // How far along the strip its aircraft shelters reach, footprint included.
        private static float PensReach(MapManifest manifest, int n)
        {
            MapManifest.Strip strip = manifest.strips[n];
            float heading = strip.heading * Mathf.Deg2Rad, reach = 0f;
            foreach (MapManifest.Structure s in manifest.structures ?? Array.Empty<MapManifest.Structure>())
            {
                if (s == null || s.airbase != n || s.scenery || (s.type != "revetment1" && s.type != "shelter1" && s.type != "hangar_med")) continue;
                float along = (s.x - strip.x) * Mathf.Sin(heading) + (s.z - strip.z) * Mathf.Cos(heading);
                reach = Mathf.Max(reach, Mathf.Abs(along) + PenHalfFootprint);
            }
            return reach;
        }

        private const float ApronTop = .12f, PenHalfFootprint = 45f; // hangar_med is 80 m wide; a margin for the taxi stub

        private static float RunwaySpan(Airbase.Runway runway)
        {
            Vector3 along = runway.End.position - runway.Start.position;
            along.y = 0f;
            return along.magnitude;
        }

        private static void DressPaving(Transform pad, Dictionary<string, Material> materials, bool native, bool painted)
        {
            foreach (MeshRenderer baked in pad.GetComponentsInChildren<MeshRenderer>(true))
            {
                switch (baked.name)
                {
                    case "runway":
                    case "runway1":
                    case "asphalt_dirtedge":
                        Show(baked, materials, !native);
                        break;
                    case "marks":
                    case "runway_markings":
                    case "runway_skidmarks":
                        Show(baked, materials, !painted);
                        break;
                    case "apron":
                    case "taxi":
                    case "asphalt":
                        if (materials.TryGetValue("asphalt", out Material asphalt)) baked.sharedMaterial = asphalt;
                        break;
                }
            }
        }

        private static void Show(MeshRenderer baked, Dictionary<string, Material> materials, bool shown)
        {
            baked.enabled = shown;
            if (shown && materials.TryGetValue(baked.name, out Material surface)) baked.sharedMaterial = surface;
        }

        private static RoadNetwork Network(float[] flat)
        {
            var network = new RoadNetwork();
            for (int i = 0; flat != null && i + 5 < flat.Length; i += 6)
            {
                var road = new Road();
                road.AddPoint(new GlobalPosition(flat[i], flat[i + 1], flat[i + 2]));
                road.AddPoint(new GlobalPosition(flat[i + 3], flat[i + 4], flat[i + 5]));
                road.UpdateBB();
                road.CalcLength();
                network.roads.Add(road);
            }
            return network;
        }

        private static List<GlobalPosition> Points(float[] flat)
        {
            var list = new List<GlobalPosition>();
            for (int i = 0; flat != null && i + 2 < flat.Length; i += 3) list.Add(new GlobalPosition(flat[i], flat[i + 1], flat[i + 2]));
            return list;
        }

        private static void Exits(Airbase airbase, Airbase.Runway runway, MapManifest.Strip strip)
        {
            var made = new List<Transform>();
            for (int i = 0; strip.exits != null && i + 3 < strip.exits.Length; i += 4)
            {
                Transform exit = new GameObject("exit_" + made.Count).transform;
                exit.parent = airbase.transform;
                exit.SetPositionAndRotation(new Vector3(strip.exits[i], strip.exits[i + 1], strip.exits[i + 2]), Quaternion.Euler(0f, strip.exits[i + 3], 0f));
                made.Add(exit);
            }
            runway.exitPoints = made.Count > 0 ? made.ToArray() : new Transform[] { runway.Start, runway.End };
        }

        private static void Service(Airbase airbase, MapManifest.Strip strip)
        {
            Quaternion heading = Quaternion.Euler(0f, strip.heading + 90f, 0f); // nose out of the spur, toward the taxiway
            var points = new Transform[(strip.service?.Length ?? 0) / 3];
            for (int i = 0; i < points.Length; i++)
            {
                Transform point = new GameObject("service_" + i).transform;
                point.SetParent(airbase.transform, false);
                point.SetPositionAndRotation(new Vector3(strip.service[i * 3], strip.service[i * 3 + 1], strip.service[i * 3 + 2]), heading);
                points[i] = point;
            }
            airbase.servicePoints = points;
        }

        private static void Pads(Airbase airbase, MapManifest.Strip strip)
        {
            airbase.verticalLandingPoints = Array.Empty<Airbase.VerticalLandingPoint>();
            if (strip.pad == null || strip.pad.Length < 3) return;
            var pad = Airbase.VerticalLandingPoint.FromSaved(airbase, new GlobalPosition(strip.pad[0], strip.pad[1], strip.pad[2]));
            if (strip.pad.Length >= 4) pad.point.rotation = Quaternion.Euler(0f, strip.pad[3], 0f);
            airbase.verticalLandingPoints = new[] { pad };
        }
    }
}
