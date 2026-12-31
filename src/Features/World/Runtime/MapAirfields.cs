using System;
using System.Collections.Generic;
using System.Linq;
using Mirage;
using NuclearOption.SavedMission;
using RoadPathfinding;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Features.World.Domain;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.World.Runtime;

/// <summary>
/// Builds a custom map's planned airbases: solid paving, runway, taxiways and exits, service points, landing pads, runway
/// lights, hangars and tower, on a copied game airbase.
/// </summary>
internal static class MapAirfields
{
    private const float PavingHeight = .30f; // the bake's PaveUp and mapgen.civil.PAVE_UP

    internal static void Build(MapManifest map, int index, Transform pad, Airbase donor, List<NetworkIdentity> identities, MapSettings[] vanilla = null)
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
        PhysicsMaterial ground = GameAssets.i != null ? GameAssets.i.terrainMaterial : null;
        Transform surfacePad = pad.Find("surface");
        if (surfacePad != null && surfacePad.TryGetComponent(out MeshCollider meshCol) && meshCol.sharedMesh != null)
        {
            Bounds b = meshCol.sharedMesh.bounds;
            // The bake's paving ends 7 m beside the outer lanes, where planes swing wide, and inside the shelters at its far side. Wheels that drop off
            // its edge break their legs, so the solid ground reaches 20 m past all of these.
            void Reach(Vector3 point)
            {
                point = surfacePad.InverseTransformPoint(point);
                point.y = b.center.y;
                if (b.SqrDistance(point) < 30f * 30f) b.Encapsulate(new Bounds(point, Vector3.one * 40f));
            }
            for (int i = 0; i + 2 < strip.taxi.Length; i += 3) Reach(ReadPoint(strip.taxi, i));
            foreach ((MapManifest.Structure structure, _) in Facilities(map, index))
                if (!structure.scenery && Encyclopedia.i.TryGetPrefab(structure.type, out GameObject prefab) && IsHangar(prefab))
                    Reach(new Vector3(structure.x, structure.y, structure.z));
            Object.DestroyImmediate(meshCol);
            BoxCollider box = surfacePad.gameObject.AddComponent<BoxCollider>();
            box.center = new Vector3(b.center.x, PavingHeight - 0.5f, b.center.z);
            box.size = new Vector3(Mathf.Max(1f, b.size.x), 1f, Mathf.Max(1f, b.size.z));
        }
        // LandingGear treats any collider whose material is not the terrain's as tarmac (no dust, no sinking, taxi
        // and brake grip), so the paved slab gets its own material while everything else keeps the ground's.
        PhysicsMaterial tarmac = Tarmac(ground);
        foreach (Collider collider in pad.GetComponentsInChildren<Collider>(true))
            if (collider.enabled)
            {
                collider.gameObject.layer = PhysicsLayers.Statics;
                if (collider.transform == surfacePad && tarmac != null) collider.sharedMaterial = tarmac;
                else if (ground != null) collider.sharedMaterial = ground;
            }
        if (!strip.Based) DressPaving(pad, map, strip, vanilla);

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
        airbase.runways = Array.Empty<Airbase.Runway>();
        if (!strip.Based) BuildRunway(airbase, saved, strip);
        var protectedNodes = new List<Vector3>();
        if (saved.runways.Count > 0)
        {
            SavedRunway mainRunway = saved.runways[0];
            protectedNodes.Add(mainRunway.Start.AsVector3());
            protectedNodes.Add(mainRunway.End.AsVector3());
            if (mainRunway.exitPoints != null)
            {
                for (int i = 0; i < mainRunway.exitPoints.Length; i++)
                    protectedNodes.Add(mainRunway.exitPoints[i].AsVector3());
            }
        }
        float[] services = strip.service ?? Array.Empty<float>();
        for (int i = 0; i + 2 < services.Length; i += 3)
            protectedNodes.Add(ReadPoint(services, i));

        airbase.taxiNetwork = saved.roads = TaxiNetwork(strip.taxi, protectedNodes);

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
        if (strip.Based) BuildPads(airbase, saved, strip);

        identities.Add(root.GetComponent<NetworkIdentity>());
        int pens = BuildFacilities(map, index, pad, airbase, identities);
        if (strip.Based)
        {
            OpenOntoPads(pad, airbase);
            MapCatalog.Log?.LogInfo($"[Maps] {saved.DisplayName}: {airbase.verticalLandingPoints.Length} pads, {pens} aircraft buildings.");
            return;
        }
        MapCatalog.Log?.LogInfo($"[Maps] {saved.DisplayName}: {strip.length:F0} × {strip.width:F0} m runway, " +
            $"{airbase.taxiNetwork.roads.Count} taxi legs, {airbase.runways[0].exitPoints.Length} exits, {pens} aircraft buildings.");
    }

    private static void BuildPads(Airbase airbase, SavedAirbase saved, MapManifest.Strip strip)
    {
        var landings = new Airbase.VerticalLandingPoint[strip.pads.Length / MapManifest.Strip.PadSize];
        for (int i = 0; i < landings.Length; i++)
        {
            int at = i * MapManifest.Strip.PadSize;
            Vector3 position = ReadPoint(strip.pads, at);
            landings[i] = new Airbase.VerticalLandingPoint
            {
                point = PlacedPoint(airbase.transform, "Pad " + i, position, strip.pads[at + 3]), size = strip.pads[at + 4], approachAngleRange = strip.pads[at + 5],
            };
            saved.VerticalLandingPoints.Add(new GlobalPosition(position));
            if (airbase.servicePoints.Length == 0) saved.ServicePoints.Add(new GlobalPosition(position));
        }
        airbase.verticalLandingPoints = landings;
        if (airbase.servicePoints.Length == 0) airbase.servicePoints = Array.ConvertAll(landings, landing => landing.point);
    }

    /// <summary>With no runway to taxi to, a hangar puts its aircraft straight on a pad, and only those that can lift off from one. Nobody lands on that pad: the game does not see an aircraft
    /// parked there, and the next one came down on top of it.</summary>
    private static void OpenOntoPads(Transform root, Airbase airbase)
    {
        Hangar[] hangars = root.GetComponentsInChildren<Hangar>(true);
        Airbase.VerticalLandingPoint[] pads = airbase.verticalLandingPoints;
        for (int i = 0; i < hangars.Length; i++)
        {
            Airbase.VerticalLandingPoint pad = pads[i * pads.Length / hangars.Length];
            hangars[i].spawnTransform = pad.point;
            hangars[i].waitForOpenBeforeSpawn = false;
            hangars[i].availableAircraft = Encyclopedia.i.aircraft
                .Where(a => a != null && !Core.Game.AirframeHookRegistry.IsSwitchedOff(a.jsonKey) && a.aircraftParameters != null && a.aircraftParameters.verticalLanding && Mathf.Max(a.length, a.width) * .5f < pad.size)
                .OrderBy(a => a.jsonKey, StringComparer.Ordinal).ToArray();
        }
        Airbase.VerticalLandingPoint[] free = pads.Where(pad => hangars.All(hangar => hangar.spawnTransform != pad.point)).ToArray();
        if (free.Length > 0) airbase.verticalLandingPoints = free;
    }

    private static PhysicsMaterial tarmac;

    internal static PhysicsMaterial Tarmac(PhysicsMaterial ground)
    {
        if (tarmac != null) return tarmac;
        if (ground == null) return null;
        tarmac = new PhysicsMaterial("bs_tarmac")
        {
            dynamicFriction = ground.dynamicFriction, staticFriction = ground.staticFriction, bounciness = ground.bounciness,
            frictionCombine = ground.frictionCombine, bounceCombine = ground.bounceCombine,
            hideFlags = HideFlags.DontUnloadUnusedAsset,
        };
        return tarmac;
    }

    private static void DressPaving(Transform pad, MapManifest map, MapManifest.Strip strip, MapSettings[] vanilla)
    {
        if (vanilla == null) return;
        if (!string.IsNullOrEmpty(strip.donor) && strip.donor != "none") return;
        Material pavement, runway;
        if (strip.surface == "asphalt")
        {
            var borrowed = MapTowns.BorrowMaterials(vanilla, new[] { "asphalt", "runway1" });
            borrowed.TryGetValue("asphalt", out pavement);
            borrowed.TryGetValue("runway1", out runway);
        }
        else
        {
            // The dirt-road material cuts holes through the wheel paths. Keep these strips opaque.
            pavement = runway = CompactedSurface(pad, MapCatalog.Find(map.prefabName), strip);
        }
        // RunwayMesh uses the game's 1:8 UVs. Keep our strip-specific marks and taxi paint on their own meshes.
        foreach (string child in new[] { "runway", "shoulders", "apron", "taxi" })
        {
            Material material = child == "runway" && runway != null ? runway : pavement;
            if (material == null) continue;
            Transform part = pad.Find(child);
            if (part == null) continue;
            MeshRenderer renderer = part.GetComponent<MeshRenderer>();
            if (renderer == null) continue;
            renderer.sharedMaterial = material;
            if (child == "runway")
                MapCatalog.Log?.LogInfo($"[Maps] {strip.name}: runway surface {material.name}.");
        }
    }

    private static readonly int AirstripId = Shader.PropertyToID("_Airstrip");
    private static readonly int DetailTexId = Shader.PropertyToID("_DetailTex");
    private static readonly int DetailNormalId = Shader.PropertyToID("_DetailNormal");
    private static readonly int StripGroundId = Shader.PropertyToID("_StripGround");
    private static readonly int StripTintId = Shader.PropertyToID("_StripTint");

    private static Material CompactedSurface(Transform pad, MapEntry entry, MapManifest.Strip strip)
    {
        Transform part = pad.Find("runway");
        if (entry == null || entry.GroundMaterial == null || part == null || !part.TryGetComponent(out MeshRenderer renderer)) return null;
        Material src = renderer.sharedMaterial;
        if (src == null || !src.HasProperty(AirstripId)) return null;

        // The strip's Overlay is balanced for the map's own mid-grey sand skin; the game's sand tile is far darker.
        if (!MapGround.Skin(entry, "sand", out Texture2D detail, out Texture2D normal) || normal == null ||
            !entry.GroundTextures.TryGetValue("_BS_Macro", out Texture macro)) return null;

        bool ice = strip.surface == "ice";
        var surface = new Material(src) { name = ice ? "MapIceStrip" : "MapGravelStrip", hideFlags = HideFlags.DontUnloadUnusedAsset };
        entry.Owned.Add(surface);
        surface.SetTexture(DetailTexId, detail);
        surface.SetTexture(DetailNormalId, normal);
        surface.SetTexture(StripGroundId, macro);
        surface.SetVector(AirstripId, new Vector4(strip.width * .5f, strip.length * .5f, ice ? 1f : 0f, 0f));
        // What TerrainLook makes of the map's colour, tiles included, at the lip.
        surface.SetVector(StripTintId, entry.Manifest.biome switch
        {
            "desert" => new Vector4(.655f, .71f, .955f, 0f),
            "tropical" => new Vector4(.775f, .65f, 1.07f, 0f),
            "arctic" => ice ? new Vector4(.37f, .42f, .48f, 0f) : new Vector4(.73f, .69f, .66f, 0f),
            _ => new Vector4(1f, 1f, 1f, 0f)
        });
        return surface;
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

    private static RoadNetwork TaxiNetwork(float[] layout, List<Vector3> protectedNodes)
    {
        var network = new RoadNetwork();
        if (layout == null || layout.Length < 6) return network;

        var segments = new List<(Vector3 from, Vector3 to, long ka, long kb)>();
        var positions = new Dictionary<long, Vector3>();
        var adjacency = new Dictionary<long, List<int>>();
        var seenEdges = new HashSet<(long, long)>();

        for (int i = 0; i + 5 < layout.Length; i += 6)
        {
            Vector3 from = ReadPoint(layout, i);
            Vector3 to = ReadPoint(layout, i + 3);
            if ((to - from).sqrMagnitude < .01f) continue;

            long ka = QuantizeNodeKey(from);
            long kb = QuantizeNodeKey(to);
            if (ka == kb) continue;
            (long lo, long hi) edgeKey = ka < kb ? (ka, kb) : (kb, ka);
            if (!seenEdges.Add(edgeKey)) continue;

            if (!positions.ContainsKey(ka)) positions[ka] = from;
            if (!positions.ContainsKey(kb)) positions[kb] = to;
            int edgeIndex = segments.Count;
            segments.Add((from, to, ka, kb));
            AddAdjacency(adjacency, ka, edgeIndex);
            AddAdjacency(adjacency, kb, edgeIndex);
        }

        var hardNodes = new HashSet<long>();
        foreach (KeyValuePair<long, List<int>> entry in adjacency)
        {
            if (entry.Value.Count != 2 || IsNearAny(positions[entry.Key], protectedNodes))
                hardNodes.Add(entry.Key);
        }

        var visited = new bool[segments.Count];
        foreach (long startKey in hardNodes)
        {
            if (!adjacency.TryGetValue(startKey, out List<int> incident)) continue;
            for (int i = 0; i < incident.Count; i++)
            {
                int edgeIndex = incident[i];
                if (!visited[edgeIndex])
                    network.roads.Add(BuildTaxiPolyline(startKey, edgeIndex, segments, positions, adjacency, hardNodes, visited));
            }
        }
        for (int edgeIndex = 0; edgeIndex < segments.Count; edgeIndex++)
        {
            if (!visited[edgeIndex])
                network.roads.Add(BuildTaxiPolyline(segments[edgeIndex].ka, edgeIndex, segments, positions, adjacency, hardNodes, visited));
        }
        return network;
    }

    private static Road BuildTaxiPolyline(
        long startKey,
        int firstEdge,
        List<(Vector3 from, Vector3 to, long ka, long kb)> segments,
        Dictionary<long, Vector3> positions,
        Dictionary<long, List<int>> adjacency,
        HashSet<long> hardNodes,
        bool[] visited)
    {
        var chain = new List<Vector3> { positions[startKey] };
        long current = startKey;
        int edgeIndex = firstEdge;

        while (edgeIndex >= 0 && !visited[edgeIndex])
        {
            visited[edgeIndex] = true;
            (Vector3 from, Vector3 to, long ka, long kb) seg = segments[edgeIndex];
            long nextKey = seg.ka == current ? seg.kb : seg.ka;
            Vector3 nextPos = seg.ka == current ? seg.to : seg.from;
            chain.Add(nextPos);
            current = nextKey;
            if (hardNodes.Contains(current) || current == startKey) break;

            List<int> incident = adjacency[current];
            int nextEdge = -1;
            for (int i = 0; i < incident.Count; i++)
            {
                if (!visited[incident[i]])
                {
                    nextEdge = incident[i];
                    break;
                }
            }
            edgeIndex = nextEdge;
        }

        var road = new Road();
        road.AddPoint(new GlobalPosition(chain[0]));
        for (int i = 0; i < chain.Count - 1; i++)
        {
            Vector3 a = chain[i];
            Vector3 b = chain[i + 1];
            float legLength = (b - a).magnitude;
            int steps = Mathf.Max(1, Mathf.CeilToInt(legLength / 50f));
            for (int s = 1; s <= steps; s++)
                road.AddPoint(new GlobalPosition(Vector3.Lerp(a, b, (float)s / steps)));
        }
        road.CalcLength();
        return road;
    }

    private static long QuantizeNodeKey(Vector3 p)
    {
        int qx = Mathf.RoundToInt(p.x * 10f);
        int qz = Mathf.RoundToInt(p.z * 10f);
        return ((long)qx << 32) | (uint)qz;
    }

    private static void AddAdjacency(Dictionary<long, List<int>> adjacency, long key, int edgeIndex)
    {
        if (!adjacency.TryGetValue(key, out List<int> list))
        {
            list = new List<int>();
            adjacency[key] = list;
        }
        list.Add(edgeIndex);
    }

    private static bool IsNearAny(Vector3 point, List<Vector3> targets)
    {
        if (targets == null) return false;
        for (int i = 0; i < targets.Count; i++)
        {
            float dx = point.x - targets[i].x;
            float dz = point.z - targets[i].z;
            if (dx * dx + dz * dz < .25f) return true;
        }
        return false;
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
            // Planes roll out of these: their floor belongs on the paving, not under it, as the generator has it by now (civil.PAVE_UP + 0.03).
            float floor = IsHangar(prefab) ? Mathf.Max(structure.y, map.strips[index].y + PavingHeight + .03f) : structure.y;
            made.transform.SetPositionAndRotation(new Vector3(structure.x, floor, structure.z), Quaternion.Euler(0f, structure.yaw, 0f));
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

    private static bool IsHangar(GameObject prefab) => prefab != null && prefab.GetComponentInChildren<Hangar>(true) != null;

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
