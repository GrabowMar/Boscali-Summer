using System;
using System.Collections.Generic;
using System.Linq;
using BoscaliSummer.Core.Util;
using BoscaliSummer.Features.World.Domain;
using RoadPathfinding;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.World.Runtime;

/// <summary>
/// One of the game's own airports out of another of its maps, for a strip without a plan whose <c>donor</c> names an airbase there:
/// the base with its hangars, the runways, aprons and streets, the paint on them and the town round them. All of it is read from the
/// game's scene while that is open for the town kit; the mod ships nothing of it. What lay on the ground there lies on the ground here,
/// what stood on piers keeps its height over the runways, ramps lead from the one to the other, and what would hang over our shore stays away.
/// </summary>
internal static class MapFieldCopy
{
    public const float Lift = .12f;      // paving over our ground, which has no holes under it: enough not to flicker
    private const float Reach = 3200f;   // metres round the middle of the first runway
    private const float Lies = .3f, Stands = 3f;   // metres over the ground: up to the first a piece lies on it, from the second on it stands on its own

    private sealed class Paving
    {
        public Airbase Donor;
        public GameObject Model;
        public Mesh Mesh;                // heights over the ground
        public float[] Own;              // and over the runways
    }

    private struct House
    {
        public Airbase Donor;
        public GameObject Model;
        public Bounds Box;               // where it stood
    }

    private sealed class Street
    {
        public Airbase Donor;
        public Vector3[] Points;
        public float[] Own;
        public bool Bridge;
    }

    public static readonly List<Airbase> Airbases = new List<Airbase>();
    public static readonly List<Building> Buildings = new List<Building>();
    private static readonly List<Paving> paving = new List<Paving>();
    private static readonly List<House> houses = new List<House>();
    private static readonly List<Street> streets = new List<Street>();
    private static readonly List<(GameObject Model, Vector3 At, Quaternion Turn)> town = new List<(GameObject, Vector3, Quaternion)>();

    public static void Harvest(Scene scene, MapManifest manifest, Transform holder)
    {
        if (!scene.IsValid()) return;
        GameObject[] roots = scene.GetRootGameObjects();
        foreach (Airbase original in roots.SelectMany(r => r.GetComponentsInChildren<Airbase>(true)))
            if (manifest.strips.Any(s => !s.HasAirfieldPlan && original.name.Equals(s.donor, StringComparison.OrdinalIgnoreCase)))
                try
                {
                    Harvest(original, roots, holder);
                }
                catch (Exception error)   // an update of the game may change its airport: the strip then takes the nearest of the usual ones, and the map still loads
                {
                    Plugin.Logger?.LogError("[Maps] " + original.name + " could not be copied: " + error);
                    End();
                }
    }

    private static void Harvest(Airbase original, GameObject[] roots, Transform holder)
    {
        Vector3 middle = (original.runways[0].Start.position + original.runways[0].End.position) * .5f;
        float level = original.runways.Average(r => (r.Start.position.y + r.End.position.y) * .5f);
        MeshRenderer[] ground = roots.SelectMany(r => r.GetComponentsInChildren<MeshRenderer>()).Where(r =>
            r.bounds.min.x < middle.x && r.bounds.max.x > middle.x && r.bounds.min.z < middle.z && r.bounds.max.z > middle.z).ToArray();
        MeshRenderer[] paved = ground.Where(r => r.sharedMaterials.Any(m => m != null && m.name.StartsWith("runway", StringComparison.Ordinal))).ToArray();
        Collider[] top = paved.Select(r => r.GetComponent<Collider>()).Where(c => c != null).ToArray();
        Collider[] land = ground.Except(paved).Select(r => r.GetComponent<Collider>()).Where(c => c != null).ToArray();
        bool Near(Vector3 p) => new Vector2(p.x - middle.x, p.z - middle.z).sqrMagnitude < Reach * Reach;

        // Metres over what carries this point. The land is cut out under all paving: where it is missing the paving carries, a lower one first.
        float Over(Vector3 p, float from)
        {
            float under = Below(land, p, 1000f);
            if (float.IsNaN(under)) under = Below(top, p, from - 2f);
            if (float.IsNaN(under)) under = Below(top, p, 1f);
            return float.IsNaN(under) ? 0f : p.y - under;
        }
        // Turns a height over the sea into one over the ground and returns the one over the runways.
        float Settle(ref Vector3 p, bool paint = false)
        {
            float over = paint ? Mathf.Max(p.y - Below(top, p, 1f), .006f) : Over(p, 0f), own = p.y - level;
            p.y = !paint && Mathf.Abs(over) < .05f ? 0f : over;   // paving lay up to 2 cm off its ground: flat again, or it hides its paint
            return own;
        }
        GameObject Clone(GameObject model, Vector3 at)
        {
            GameObject copy = Object.Instantiate(model, holder);
            copy.name = model.name;
            copy.transform.SetPositionAndRotation(at, model.transform.rotation);
            copy.transform.localScale = model.transform.lossyScale;
            return copy;
        }
        Vector3 Grounded(Vector3 p) => new Vector3(p.x, Over(p, 1000f), p.z);   // a building may stand sunk in the ground

        Airbase donor = Clone(original.gameObject, original.transform.position).GetComponent<Airbase>();
        var points = donor.GetComponentsInChildren<Transform>(true).Select(t => (t, at: t.position)).ToArray();
        foreach ((Transform point, Vector3 at) in points)
            point.position = new Vector3(at.x, at.y - level < 5f ? 0f : at.y - level, at.z);   // the camera's place keeps its height
        if (donor.taxiNetwork != null && donor.taxiNetwork.roads != null)
            foreach (Road road in donor.taxiNetwork.roads)
                for (int i = 0; i < road.points.Count; i++) road.points[i] = new GlobalPosition(road.points[i].x, 0f, road.points[i].z);
        donor.selectionObjects = Array.Empty<GameObject>();
        donor.runwayLights = Array.Empty<Renderer>();
        donor.MapTower = null;
        Airbases.Add(donor);

        foreach (Building building in roots.SelectMany(r => r.GetComponentsInChildren<Building>(true)).Where(b => b.MapAirbase == original))
        {
            var copy = Clone(building.gameObject, Grounded(building.transform.position)).GetComponent<Building>();
            copy.MapAirbase = donor;
            if (original.MapTower == building) donor.MapTower = copy;
            Buildings.Add(copy);
        }

        foreach (MapBuilding building in roots.SelectMany(r => r.GetComponentsInChildren<MapBuilding>()).Where(b => Near(b.transform.position)))
        {
            Renderer[] parts = building.GetComponentsInChildren<Renderer>();
            if (parts.Length == 0) continue;
            Bounds box = parts[0].bounds;
            foreach (Renderer part in parts) box.Encapsulate(part.bounds);
            houses.Add(new House { Donor = donor, Model = Clone(building.gameObject, Grounded(building.transform.position)), Box = box });
        }

        MapSettings map = roots.Select(r => r.GetComponent<MapSettings>()).FirstOrDefault(m => m != null);
        if (map != null && map.RoadNetwork != null)
            foreach (Road road in map.RoadNetwork.RoadNetwork.roads)
            {
                Vector3[] way = road.points.Select(p => p.AsVector3()).ToArray();
                if (way.Any(Near)) streets.Add(new Street { Donor = donor, Bridge = road.IsBridge(), Own = way.Select((_, i) => Settle(ref way[i])).ToArray(), Points = way });
            }

        foreach (MeshRenderer part in paved)
        {
            Mesh mesh = MeshReadback.ReadableCopy(part.GetComponent<MeshFilter>().sharedMesh, "the airport's paving");
            if (mesh == null) continue;   // a server without graphics: its aircraft roll on our own level ground
            Matrix4x4 there = part.transform.localToWorldMatrix, back = there.inverse;
            Vector3[] vertices = mesh.vertices;
            bool[] used = Keep(mesh, vertices.Select(v => Near(there.MultiplyPoint3x4(v))).ToArray());
            var own = new float[vertices.Length];
            bool paint = part.GetComponent<Collider>() == null;
            for (int i = 0; i < vertices.Length; i++)
            {
                if (!used[i]) continue;
                Vector3 p = there.MultiplyPoint3x4(vertices[i]);
                own[i] = Settle(ref p, paint);
                vertices[i] = back.MultiplyPoint3x4(p);
            }
            mesh.vertices = vertices;
            paving.Add(new Paving { Donor = donor, Model = Clone(part.gameObject, part.transform.position), Mesh = mesh, Own = own });
        }
        MapCatalog.Log?.LogInfo($"[Maps] {original.name} to copy: {Buildings.Count} buildings, {houses.Count} houses, {streets.Count} streets, {paving.Count} pieces of paving.");
    }

    /// <summary>Lays the paving on our ground and notes where the town goes: only what has level ground under every corner.</summary>
    public static void Lay(Airbase donor, Transform airfields, Func<Vector3, Vector3> place, Quaternion turn, TerrainField field, RoadNetwork network, float level)
    {
        if (field == null) return;
        bool Level(Vector3 p) => field.Height(p.x, p.z) > level - .1f;
        float floor = level + Lift;
        Vector3 Down(Vector3 p, float own) => new Vector3(p.x, Mathf.Lerp(p.y + field.Height(p.x, p.z) - level, floor + own, Mathf.InverseLerp(Lies, Stands, p.y - floor)), p.z);

        int faces = 0;
        foreach (Paving part in paving.Where(q => q.Donor == donor))
        {
            GameObject made = Object.Instantiate(part.Model, airfields);
            made.name = part.Model.name;
            made.transform.SetPositionAndRotation(place(part.Model.transform.position), turn * part.Model.transform.rotation);
            Matrix4x4 here = made.transform.localToWorldMatrix, back = here.inverse;
            Mesh mesh = Object.Instantiate(part.Mesh);
            Vector3[] vertices = mesh.vertices;
            var good = new bool[vertices.Length];
            for (int i = 0; i < vertices.Length; i++)
            {
                Vector3 p = here.MultiplyPoint3x4(vertices[i]);
                good[i] = Level(p);
                vertices[i] = back.MultiplyPoint3x4(Down(p, part.Own[i]));
            }
            bool[] used = Keep(mesh, good);
            int spare = Math.Max(Array.IndexOf(used, true), 0);
            for (int i = 0; i < vertices.Length; i++) if (!used[i]) vertices[i] = vertices[spare];   // what is left out must not widen the box
            mesh.vertices = vertices;
            mesh.RecalculateBounds();
            for (int sub = 0; sub < mesh.subMeshCount; sub++) faces += (int)mesh.GetIndexCount(sub) / 3;
            made.GetComponent<MeshFilter>().sharedMesh = mesh;
            var solid = made.GetComponent<MeshCollider>();
            if (solid == null) continue;
            solid.sharedMesh = mesh;
            solid.sharedMaterial = MapAirfields.Tarmac(GameAssets.i != null ? GameAssets.i.terrainMaterial : null);
        }

        foreach (House house in houses.Where(q => q.Donor == donor))
        {
            Vector3 a = house.Box.min, b = house.Box.max;
            if (!Level(place(a)) || !Level(place(b)) || !Level(place(new Vector3(a.x, a.y, b.z))) || !Level(place(new Vector3(b.x, a.y, a.z)))) continue;
            Vector3 at = place(house.Model.transform.position);
            town.Add((house.Model, at + Vector3.up * (field.Height(at.x, at.z) - level), turn * house.Model.transform.rotation));
        }

        int roads = 0;
        foreach (Street street in streets.Where(q => q.Donor == donor))
        {
            var road = new Road();
            void Close()
            {
                if (road.points.Count > 1)
                {
                    road.SetBridge(street.Bridge);
                    road.CalcLength();
                    network.roads.Add(road);
                    roads++;
                }
                road = new Road();
            }
            for (int i = 0; i < street.Points.Length; i++)
            {
                Vector3 p = place(street.Points[i]);
                if (Level(p)) road.AddPoint(new GlobalPosition(Down(p, street.Own[i])));
                else Close();
            }
            Close();
        }
        MapCatalog.Log?.LogInfo($"[Maps] {donor.name} laid: {faces} faces of paving, {town.Count} of its houses, {roads} streets.");
    }

    /// <summary>The airport's own town joins the map's, so its houses fall and are merged like every other.</summary>
    public static void Settle(Transform set)
    {
        foreach ((GameObject model, Vector3 at, Quaternion turn) in town)
            Object.Instantiate(model, set).transform.SetPositionAndRotation(at, turn);
        town.Clear();
    }

    public static void End()
    {
        foreach (Paving part in paving) Object.Destroy(part.Mesh);
        paving.Clear();
        houses.Clear();
        streets.Clear();
        town.Clear();
        Airbases.Clear();
        Buildings.Clear();
    }

    private static float Below(Collider[] solids, Vector3 p, float from)
    {
        float best = float.NaN;
        var ray = new Ray(new Vector3(p.x, p.y + from, p.z), Vector3.down);
        foreach (Collider solid in solids)
            if (solid.Raycast(ray, out RaycastHit hit, 5000f) && !(hit.point.y <= best)) best = hit.point.y;
        return best;
    }

    // Drops every triangle with a corner that is not good; returns which vertices are still in use.
    private static bool[] Keep(Mesh mesh, bool[] good)
    {
        var used = new bool[good.Length];
        for (int sub = 0; sub < mesh.subMeshCount; sub++)
        {
            int[] corners = mesh.GetTriangles(sub);
            int kept = 0;
            for (int t = 0; t + 2 < corners.Length; t += 3)
            {
                int a = corners[t], b = corners[t + 1], c = corners[t + 2];
                if (!good[a] || !good[b] || !good[c]) continue;
                used[a] = used[b] = used[c] = true;
                corners[kept++] = a;
                corners[kept++] = b;
                corners[kept++] = c;
            }
            Array.Resize(ref corners, kept);
            mesh.SetTriangles(corners, sub, false);
        }
        return used;
    }
}
