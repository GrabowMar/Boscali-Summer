using System;
using UnityEngine;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Features.Theater.Runtime;

/// <summary>
/// Finds a flat, clear spot on a city building's roof for a gun emplacement by casting rays at it, picks which gun goes
/// there, and measures how far the roof extends.
/// </summary>
internal static class RooftopPlacement
{
    internal const string NamePrefix = ZoneGarrisonManager.NamePrefix + "Roof:";
    internal const int MaxBuildings = 96;
    internal const int MaxPerZone = 6;

    internal const float MinRoofSpan = 10f;
    private static readonly string[] Keys = { "Emplacement1_MG", "Emplacement1_ATGM", "Emplacement1_23mm", "Emplacement1_MANPADS" };

    internal static BuildingDefinition ResolveDefinition(int slot, int seed, int tier)
    {
        if (Encyclopedia.i == null || Encyclopedia.i.buildings == null) return null;
        string key = Keys[GarrisonComposition.DefinitionIndex(slot, seed, tier, Keys.Length)];
        BuildingDefinition fallback = null;
        foreach (BuildingDefinition definition in Encyclopedia.i.buildings)
        {
            if (definition == null || definition.buildingType != BuildingType.DEF || definition.unitPrefab == null) continue;
            if (string.Equals(definition.jsonKey, key, StringComparison.OrdinalIgnoreCase)) return definition;
            if (fallback == null && string.Equals(definition.jsonKey, Keys[0], StringComparison.OrdinalIgnoreCase)) fallback = definition;
        }
        return fallback;
    }

    internal static string BuildMarkerName(string name, Vector4 roofExtents) =>
        GarrisonMarkerInfo.Append(name, roofExtents.x, roofExtents.y, roofExtents.z, roofExtents.w);

    private static readonly System.Collections.Generic.List<Collider> scratchProbes = new System.Collections.Generic.List<Collider>(16);
    private static readonly System.Collections.Generic.List<Collider> scratchExisting = new System.Collections.Generic.List<Collider>(16);
    private static readonly System.Collections.Generic.List<GameObject> scratchTemporary = new System.Collections.Generic.List<GameObject>(8);
    private static readonly Vector3[] scratchFootprint = new Vector3[9];
    private const int MaxCandidates = 49;
    private const int FootprintPoints = 9;
    private static readonly Vector3[] candCenters = new Vector3[MaxCandidates];
    private static readonly float[] candHighs = new float[MaxCandidates];
    private static readonly float[] candDistances = new float[MaxCandidates];
    private static readonly RaycastRequest[] obsRequests = new RaycastRequest[MaxCandidates * FootprintPoints];
    private static readonly RaycastHit[] obsHits = new RaycastHit[MaxCandidates * FootprintPoints];
    private static readonly float[] tempRayDist = new float[FootprintPoints];

    internal static bool TryPlace(GameObject shell, Bounds bounds, BuildingDefinition definition,
        out Vector3 position, out Quaternion rotation, out Vector4 roofExtents)
    {
        position = default;
        rotation = Quaternion.Euler(0f, shell.transform.eulerAngles.y, 0f);
        roofExtents = Vector4.zero;
        float halfX = Mathf.Max(4f, definition.width * 0.5f + 1.5f);
        float halfZ = Mathf.Max(4f, definition.length * 0.5f + 1.5f);
        var probes = scratchProbes;
        probes.Clear();
        var existingAll = scratchExisting;
        existingAll.Clear();
        var temporary = scratchTemporary;
        temporary.Clear();
        try
        {
            // Prefer existing enabled non-trigger colliders on root or children (zero PhysX bake, zero SyncTransforms).
            shell.GetComponentsInChildren(false, existingAll);
            bool hasMeshCollider = false;
            for (int i = 0; i < existingAll.Count; i++)
            {
                Collider col = existingAll[i];
                if (col == null || !col.enabled || col.isTrigger) continue;
                if (col is MeshCollider) hasMeshCollider = true;
                probes.Add(col);
            }

            if (!hasMeshCollider)
            {
                MeshFilter[] filters = shell.GetComponentsInChildren<MeshFilter>(true);
                for (int i = 0; i < filters.Length && temporary.Count < 8; i++)
                {
                    MeshFilter filter = filters[i];
                    if (filter.sharedMesh == null || !filter.gameObject.activeInHierarchy ||
                        filter.GetComponent<MeshRenderer>() == null) continue;
                    Vector3 scale = filter.transform.lossyScale;
                    if (scale.x <= 0f || scale.y <= 0f || scale.z <= 0f) continue;
                    if (!filter.sharedMesh.isReadable)
                    {
                        var box = filter.GetComponent<BoxCollider>();
                        if (box == null || !box.enabled || box.isTrigger) continue;
                        var go = new GameObject("BoscaliSummer.RoofProbe") { layer = 2 };
                        go.transform.SetParent(filter.transform, false);
                        temporary.Add(go);
                        var probe = go.AddComponent<BoxCollider>();
                        Bounds visible = filter.sharedMesh.bounds;
                        float bottom = box.center.y - box.size.y * .5f;
                        float top = Mathf.Max(bottom + .01f, visible.max.y);
                        probe.center = new Vector3(box.center.x, (bottom + top) * .5f, box.center.z);
                        probe.size = new Vector3(box.size.x, top - bottom, box.size.z);
                        probes.Add(probe);
                        continue;
                    }
                    if (probes.Count > 0) continue;
                    var mgo = new GameObject("BoscaliSummer.RoofProbe") { layer = 2 };
                    mgo.transform.SetParent(filter.transform, false);
                    temporary.Add(mgo);
                    var meshProbe = mgo.AddComponent<MeshCollider>();
                    meshProbe.sharedMesh = filter.sharedMesh;
                    probes.Add(meshProbe);
                }
            }
            if (probes.Count == 0) return false;

            if (temporary.Count > 0) Physics.SyncTransforms();
            float bestHeight = float.MinValue;
            float bestDistance = float.MaxValue;

            for (int fz = -1; fz <= 1; fz++)
                for (int fx = -1; fx <= 1; fx++)
                    scratchFootprint[(fz + 1) * 3 + fx + 1] = rotation * new Vector3(fx * halfX, 0f, fz * halfZ);
            int surviving = 0;
            int totalObsRays = 0;
            float probeDepth = bounds.size.y + 6f;
            for (int candidate = 0; candidate < MaxCandidates; candidate++)
            {
                int gx = candidate % 7 - 3, gz = candidate / 7 - 3;
                Vector3 center = new Vector3(bounds.center.x + gx * bounds.extents.x * 0.26f,
                    bounds.max.y + 3f, bounds.center.z + gz * bounds.extents.z * 0.26f);
                float low = float.MaxValue, high = float.MinValue;
                bool valid = true;
                for (int fp = 0; fp < FootprintPoints; fp++)
                {
                    var ray = new Ray(center + scratchFootprint[fp], Vector3.down);
                    bool found = false;
                    RaycastHit top = default;
                    for (int p = 0; p < probes.Count; p++)
                        if (probes[p].Raycast(ray, out RaycastHit hit, probeDepth) &&
                            (!found || hit.point.y > top.point.y)) { top = hit; found = true; }
                    if (!found || top.normal.y < 0.985f || top.point.y < bounds.center.y ||
                        top.point.y <= Datum.LocalSeaY + 1f)
                    { valid = false; break; }
                    tempRayDist[fp] = top.distance - 0.05f;
                    low = Mathf.Min(low, top.point.y);
                    high = Mathf.Max(high, top.point.y);
                }
                if (!valid || high - low > 0.25f) continue;

                candCenters[surviving] = center;
                candHighs[surviving] = high;
                candDistances[surviving] = gx * gx + gz * gz;
                int rayBase = surviving * FootprintPoints;
                for (int fp = 0; fp < FootprintPoints; fp++)
                {
                    obsRequests[rayBase + fp] = new RaycastRequest(
                        center + scratchFootprint[fp], Vector3.down, tempRayDist[fp],
                        (int)PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);
                }
                surviving++;
                totalObsRays += FootprintPoints;
            }

            if (totalObsRays > 0)
            {
                int hitCount = BatchRaycastService.ExecuteBatch(
                    obsRequests.AsSpan(0, totalObsRays), obsHits.AsSpan(0, totalObsRays));
                try
                {
                    Transform shellTransform = shell.transform;
                    for (int c = 0; c < surviving; c++)
                    {
                        float high = candHighs[c];
                        float distance = candDistances[c];
                        if (high < bestHeight || (Mathf.Abs(high - bestHeight) < 0.01f && distance >= bestDistance))
                            continue;

                        bool clear = true;
                        int rayBase = c * FootprintPoints;
                        for (int fp = 0; fp < FootprintPoints; fp++)
                        {
                            int idx = rayBase + fp;
                            if (idx >= hitCount) continue;
                            RaycastHit obstruction = obsHits[idx];
                            if (obstruction.collider != null &&
                                !(obstruction.transform == shellTransform || obstruction.transform.IsChildOf(shellTransform)))
                            { clear = false; break; }
                        }
                        if (!clear) continue;

                        bestHeight = high;
                        bestDistance = distance;
                        Vector3 center = candCenters[c];
                        position = new Vector3(center.x, high + 0.03f, center.z);
                    }
                }
                finally
                {
                    Array.Clear(obsHits, 0, totalObsRays);
                }
            }
            if (bestHeight <= float.MinValue) return false;
            roofExtents = MeasureRoofExtents(probes, position, rotation);
            return true;
        }
        finally
        {
            existingAll.Clear();
            probes.Clear();
            foreach (GameObject probe in temporary)
            {
                if (probe != null) { probe.SetActive(false); UnityEngine.Object.Destroy(probe); }
            }
        }
    }

    private static Vector4 MeasureRoofExtents(System.Collections.Generic.List<Collider> probes,
        Vector3 position, Quaternion rotation)
    {
        float minX = -Mathf.Max(2.5f, MeasureRoofExtent(probes, position, rotation, Vector3.left));
        float maxX = Mathf.Max(2.5f, MeasureRoofExtent(probes, position, rotation, Vector3.right));
        float minZ = -Mathf.Max(2.5f, MeasureRoofExtent(probes, position, rotation, Vector3.back));
        float maxZ = Mathf.Max(2.5f, MeasureRoofExtent(probes, position, rotation, Vector3.forward));
        return new Vector4(minX, maxX, minZ, maxZ);
    }

    private static float MeasureRoofExtent(System.Collections.Generic.List<Collider> probes,
        Vector3 position, Quaternion rotation, Vector3 localDirection)
    {
        float roofY = position.y - 0.03f;
        float extent = 0f;
        Vector3 direction = rotation * localDirection;
        for (float distance = 2f; distance <= 40f; distance += 2f)
        {
            var ray = new Ray(position + direction * distance + Vector3.up * 3f, Vector3.down);
            bool found = false;
            RaycastHit top = default;
            foreach (Collider probe in probes)
                if (probe.Raycast(ray, out RaycastHit hit, 8f) && (!found || hit.point.y > top.point.y))
                { top = hit; found = true; }
            if (!found || top.normal.y < 0.98f || Mathf.Abs(top.point.y - roofY) > 0.6f) break;
            extent = distance;
        }
        return extent;
    }
}
