using System;
using System.Collections.Generic;
using System.Linq;
using Mirage;
using NuclearOption.SavedMission;
using RoadPathfinding;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Features.Maps.Domain;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Maps.Runtime
{
    internal static class MapAirfields
    {
        private const float PavingHeight = .12f;

        internal static void Build(MapManifest map, int index, Transform pad, Airbase donor, List<NetworkIdentity> identities, MapSettingsManager manager = null)
        {
            MapManifest.Strip strip = map.strips[index];
            var root = Object.Instantiate(donor.gameObject, pad);
            root.name = "airbase_" + map.id + "_" + (index + 1);
            root.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            root.transform.localScale = Vector3.one;
            root.SetActive(true);

            // The donor supplies the game's network and capture components. All infrastructure follows this strip's plan.
            for (int i = root.transform.childCount - 1; i >= 0; i--)
                Object.DestroyImmediate(root.transform.GetChild(i).gameObject);
            foreach (Renderer renderer in root.GetComponents<Renderer>()) renderer.enabled = false;
            foreach (Collider collider in root.GetComponents<Collider>()) collider.enabled = false;
            PhysicMaterial ground = GameAssets.i != null ? GameAssets.i.terrainMaterial : null;
            Transform surfacePad = pad.Find("surface");
            if (surfacePad != null && surfacePad.TryGetComponent(out MeshCollider meshCol) && meshCol.sharedMesh != null)
            {
                Bounds b = meshCol.sharedMesh.bounds;
                Object.DestroyImmediate(meshCol);
                BoxCollider box = surfacePad.gameObject.AddComponent<BoxCollider>();
                box.center = new Vector3(b.center.x, PavingHeight - 0.5f, b.center.z);
                box.size = new Vector3(Mathf.Max(1f, b.size.x), 1f, Mathf.Max(1f, b.size.z));
            }
            foreach (Collider collider in pad.GetComponentsInChildren<Collider>(true))
                if (collider.enabled)
                {
                    collider.gameObject.layer = PhysicsLayers.Statics;
                    if (ground != null) collider.sharedMaterial = ground;
                }
            DressPaving(pad, strip, manager);

            var airbase = root.GetComponent<Airbase>();
            var saved = new SavedAirbase
            {
                UniqueName = map.displayName + " Strip " + (index + 1),
                DisplayName = string.IsNullOrEmpty(strip.name) ? map.displayName + " Strip " + (index + 1) : strip.name,
                CaptureRange = Mathf.Max(donor.airbaseSettings.CaptureRange, strip.length * .5f + 150f),
                CaptureDefense = donor.airbaseSettings.CaptureDefense,
            };
            airbase.airbaseSettings = saved;
            airbase.MapTower = null;
            airbase.selectionObjects = Array.Empty<GameObject>();
            airbase.runwayLights = RunwayLights(root.transform, strip, donor);
            airbase.center = Point(root.transform, "Centre", Vector3.zero);
            airbase.aircraftSelectionTransform = Point(root.transform, "Selection", Vector3.zero);
            Transform camera = Point(root.transform, "Field camera", new Vector3(-120f, 85f, -160f));
            camera.localRotation = Quaternion.LookRotation(-camera.localPosition);
            airbase.fixedCameraTransform = camera;
            airbase.taxiNetwork = saved.roads = TaxiNetwork(strip.taxi);
            BuildRunway(airbase, saved, strip);

            float[] services = strip.service ?? Array.Empty<float>();
            var points = new Transform[services.Length / 3];
            for (int i = 0; i < points.Length; i++)
            {
                var location = ReadPoint(services, i * 3);
                var point = Point(root.transform, "Service " + i, Vector3.zero);
                point.position = location;
                point.rotation = ServiceFacing(location, airbase.taxiNetwork, pad.rotation);
                points[i] = point;
                saved.ServicePoints.Add(new GlobalPosition(location));
            }
            airbase.servicePoints = points;
            airbase.verticalLandingPoints = Array.Empty<Airbase.VerticalLandingPoint>();
            if (strip.pad != null && strip.pad.Length >= 4)
            {
                var position = new GlobalPosition(ReadPoint(strip.pad, 0));
                var landing = new Airbase.VerticalLandingPoint { point = Point(root.transform, "Vertical landing", Vector3.zero), approachAngleRange = 180f };
                landing.point.SetPositionAndRotation(position.AsVector3(), Quaternion.Euler(0f, strip.pad[3], 0f));
                airbase.verticalLandingPoints = new[] { landing };
                saved.VerticalLandingPoints.Add(position);
            }

            identities.Add(root.GetComponent<NetworkIdentity>());
            int pens = BuildFacilities(map, index, pad, airbase, identities);
            MapCatalog.Log?.LogInfo($"[Maps] {saved.DisplayName}: {strip.length:F0} × {strip.width:F0} m runway, " +
                $"{airbase.taxiNetwork.roads.Count} taxi legs, {airbase.runways[0].exitPoints.Length} exits, {pens} aircraft buildings.");
        }

        private static void DressPaving(Transform pad, MapManifest.Strip strip, MapSettingsManager manager)
        {
            if (manager == null || strip.surface == "ice") return;
            if (!string.IsNullOrEmpty(strip.donor) && strip.donor != "none") return;
            string wanted = strip.surface == "asphalt" ? "asphalt" : "road_dirt";
            Dictionary<string, Material> borrowed = MapTowns.BorrowMaterials(manager, new[] { wanted });
            if (!borrowed.TryGetValue(wanted, out Material material) || material == null) return;
            foreach (string child in new[] { "runway", "shoulders", "apron", "taxi" })
            {
                Transform part = pad.Find(child);
                if (part == null) continue;
                MeshRenderer renderer = part.GetComponent<MeshRenderer>();
                if (renderer != null) renderer.sharedMaterial = material;
            }
        }

        private static void BuildRunway(Airbase airbase, SavedAirbase saved, MapManifest.Strip strip)
        {
            Transform root = airbase.transform;
            float half = strip.length * .5f;
            float direction = strip.oneWay < 0 ? -1f : 1f;
            var start = root.TransformPoint(new Vector3(0f, PavingHeight, -direction * half));
            var end = root.TransformPoint(new Vector3(0f, PavingHeight, direction * half));
            float heading = strip.heading + (direction < 0f ? 180f : 0f);
            float[] exits = strip.exits ?? Array.Empty<float>();
            var exitPositions = new List<GlobalPosition>();
            var exitHeadings = new List<float>();
            for (int i = 0; i + 3 < exits.Length; i += 4)
            {
                if (strip.oneWay != 0 && Mathf.Abs(Mathf.DeltaAngle(heading, exits[i + 3])) > 90f) continue;
                exitPositions.Add(new GlobalPosition(ReadPoint(exits, i)));
                exitHeadings.Add(exits[i + 3]);
            }
            // The runway ends are also taxi-network nodes. Keep them available when a landing overruns an intermediate exit.
            exitPositions.Add(new GlobalPosition(end));
            exitHeadings.Add(heading);
            if (strip.oneWay == 0)
            {
                exitPositions.Add(new GlobalPosition(start));
                exitHeadings.Add(heading + 180f);
            }
            var runway = new SavedRunway
            {
                Takeoff = true, Landing = true, Reversable = strip.oneWay == 0, Width = strip.width,
                Start = new GlobalPosition(start), End = new GlobalPosition(end), exitPoints = exitPositions.ToArray(),
            };
            var live = new Airbase.Runway
            {
                Takeoff = runway.Takeoff, Landing = runway.Landing, Reversable = runway.Reversable, width = runway.Width,
                Start = PlacedPoint(root, "Runway start", start, heading), End = PlacedPoint(root, "Runway end", end, heading + 180f),
                entryPoints = Array.Empty<Transform>(), exitPoints = new Transform[exitHeadings.Count],
            };
            for (int i = 0; i < live.exitPoints.Length; i++)
                live.exitPoints[i] = PlacedPoint(root, "Exit " + i, runway.exitPoints[i].AsVector3(), exitHeadings[i]);
            airbase.runways = new[] { live };
            saved.runways.Add(runway);
        }

        private static RoadNetwork TaxiNetwork(float[] layout)
        {
            var network = new RoadNetwork();
            for (int i = 0; i + 5 < layout.Length; i += 6)
            {
                Vector3 from = ReadPoint(layout, i);
                Vector3 to = ReadPoint(layout, i + 3);
                float length = (to - from).magnitude;
                if (length < .1f) continue;
                var road = new Road();
                int steps = Mathf.Max(1, Mathf.CeilToInt(length / 50f));
                for (int s = 0; s <= steps; s++)
                    road.AddPoint(new GlobalPosition(Vector3.Lerp(from, to, (float)s / steps)));
                road.CalcLength();
                network.roads.Add(road);
            }
            return network;
        }

        private static Renderer[] RunwayLights(Transform root, MapManifest.Strip strip, Airbase donor)
        {
            if (strip.surface != "asphalt") return Array.Empty<Renderer>();
            Airbase.Runway runway = donor.runways[0];
            Vector3 from = runway.Start.position, to = runway.End.position;
            Vector3 midpoint = (from + to) * .5f;
            Vector3 along = to - from;
            along.y = 0f;
            if (along.sqrMagnitude < 1f || runway.GetWidth() < 1f) return Array.Empty<Renderer>();

            // Some stock fixtures are baked into a single mesh. Move that mesh in the runway's frame, preserving
            // its materials and heights while moving both rows onto the authored pavement edges.
            Quaternion toRunway = Quaternion.Inverse(Quaternion.LookRotation(along));
            float widthScale = strip.width / runway.GetWidth();
            float lengthScale = strip.length / along.magnitude;
            Transform lights = Point(root, "Runway lights", Vector3.up * PavingHeight);
            var made = new List<Renderer>();
            Renderer[] registered = donor.runwayLights ?? Array.Empty<Renderer>();
            foreach (MeshRenderer original in donor.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!registered.Contains(original) && !original.sharedMaterials.Any(material => material != null && material.name == "MeshLight")) continue;
                if (!original.TryGetComponent(out MeshFilter mesh) || mesh.sharedMesh == null) continue;
                Vector3 scaledPos = toRunway * (original.transform.position - midpoint);
                scaledPos.x *= widthScale;
                scaledPos.z *= lengthScale;
                Transform part = Point(lights, original.name, scaledPos);
                part.localRotation = toRunway * original.transform.rotation;
                part.localScale = original.transform.lossyScale;
                part.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh.sharedMesh;
                var renderer = part.gameObject.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = original.sharedMaterials;
                renderer.renderingLayerMask = original.renderingLayerMask;
                renderer.additionalVertexStreams = original.additionalVertexStreams;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                var properties = new MaterialPropertyBlock();
                original.GetPropertyBlock(properties);
                renderer.SetPropertyBlock(properties);
                made.Add(renderer);
            }
            return made.ToArray();
        }

        private static Quaternion ServiceFacing(Vector3 at, RoadNetwork network, Quaternion fallback)
        {
            foreach (Road road in network.roads)
            {
                int last = road.points.Count - 1;
                if (last < 1) continue;
                Vector3 start = road.points[0].AsVector3(), end = road.points[last].AsVector3();
                if ((at - end).sqrMagnitude < .01f) return Quaternion.LookRotation(road.points[last - 1].AsVector3() - end);
                if ((at - start).sqrMagnitude < .01f) return Quaternion.LookRotation(road.points[1].AsVector3() - start);
            }
            return fallback;
        }

        private static int BuildFacilities(MapManifest map, int index, Transform root, Airbase baseAt, List<NetworkIdentity> identities)
        {
            int pens = 0;
            foreach ((MapManifest.Structure structure, int ordinal) in Facilities(map, index))
            {
                if (structure.scenery) continue;
                if (!Encyclopedia.i.TryGetPrefab(structure.type, out GameObject prefab) || prefab == null ||
                    !prefab.TryGetComponent<Building>(out _) || !prefab.TryGetComponent<NetworkIdentity>(out _))
                {
                    MapCatalog.Log?.LogWarning($"[Maps] {map.strips[index].name}: missing building prefab {structure.type}.");
                    continue;
                }
                GameObject made = Object.Instantiate(prefab, root);
                made.transform.SetPositionAndRotation(new Vector3(structure.x, structure.y, structure.z), Quaternion.Euler(0f, structure.yaw, 0f));
                var building = made.GetComponent<Building>();
                building.MapHQ = null;
                building.MapAirbase = baseAt;
                building.MapUniqueName = FacilityName(structure.type, ordinal);
                building.capturable = false;
                if (structure.type == "controlTower1" && baseAt.MapTower == null)
                {
                    baseAt.MapTower = building;
                    baseAt.airbaseSettings.Tower = building.MapUniqueName;
                }
                foreach (Hangar hangar in made.GetComponentsInChildren<Hangar>(true))
                {
                    hangar.parentAirbase = baseAt;
                    pens++;
                }
                made.SetActive(true);
                identities.Add(made.GetComponent<NetworkIdentity>());
            }
            return pens;
        }

        internal static string TowerName(MapManifest map, int index) => Facilities(map, index)
            .Where(item => !item.structure.scenery && item.structure.type == "controlTower1")
            .Select(item => FacilityName(item.structure.type, item.ordinal)).FirstOrDefault();

        private static IEnumerable<(MapManifest.Structure structure, int ordinal)> Facilities(MapManifest map, int index)
        {
            MapManifest.Structure[] structures = map.structures ?? Array.Empty<MapManifest.Structure>();
            for (int i = 0; i < structures.Length; i++)
                if (structures[i] != null && structures[i].airbase == index && !string.IsNullOrEmpty(structures[i].type))
                    yield return (structures[i], i);
        }

        private static string FacilityName(string type, int ordinal) => "bs_" + type + "_" + ordinal;

        private static Vector3 ReadPoint(float[] data, int index) => new Vector3(data[index], data[index + 1], data[index + 2]);

        private static Transform Point(Transform parent, string name, Vector3 local)
        {
            var point = new GameObject(name).transform;
            point.SetParent(parent, false);
            point.localPosition = local;
            return point;
        }

        private static Transform PlacedPoint(Transform parent, string name, Vector3 position, float heading)
        {
            Transform point = Point(parent, name, Vector3.zero);
            point.SetPositionAndRotation(position, Quaternion.Euler(0f, heading, 0f));
            return point;
        }
    }
}
