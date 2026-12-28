using System;
using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Core.Game
{
    /// <summary>
    /// Finds the civilian or map building at a point and measures its visible outline, height and ground spot, so fire, ruins
    /// and scorch marks fit its real size.
    /// </summary>
    internal static class BuildingFootprint
    {
        private static readonly List<Renderer> visibleRendererBuffer = new List<Renderer>(32);
        private static readonly List<Renderer> measureRendererBuffer = new List<Renderer>(32);

        public static void Measure(MapBuilding building, float? streetLevel,
            out GlobalPosition ruin, out Vector2 halfExtents, out Vector3 scar) =>
            Measure(building, streetLevel, out ruin, out halfExtents, out scar, out _);

        public static void Measure(MapBuilding building, float? streetLevel,
            out GlobalPosition ruin, out Vector2 halfExtents, out Vector3 scar, out float height)
        {
            ruin = building.transform.GlobalPosition();
            halfExtents = new Vector2(8f, 8f);
            height = 12f;
            measureRendererBuffer.Clear();
            building.GetComponentsInChildren(false, measureRendererBuffer);
            Bounds bounds = default;
            bool found = false;
            for (int i = 0; i < measureRendererBuffer.Count; i++)
            {
                Renderer renderer = measureRendererBuffer[i];
                if (renderer == null || renderer is ParticleSystemRenderer ||
                    !renderer.gameObject.activeInHierarchy) continue;
                if (!found) { bounds = renderer.bounds; found = true; }
                else bounds.Encapsulate(renderer.bounds);
            }
            measureRendererBuffer.Clear();
            if (found)
            {
                halfExtents = new Vector2(Mathf.Max(3f, bounds.extents.x), Mathf.Max(3f, bounds.extents.z));
                height = Mathf.Clamp(bounds.size.y, 4f, 90f);
                float ground = streetLevel ?? Mathf.Max(building.transform.position.y, bounds.min.y);
                Vector3 anchor = bounds.center;
                anchor.y = ground + 0.5f;
                ruin = anchor.ToGlobalPosition();
                scar = bounds.center;
                scar.y = ground + 0.2f;
            }
            else
            {
                scar = building.transform.position;
                scar.y += 0.2f;
            }
        }

        public static void FindBuildings(Vector3 position, Collider[] buffer,
            out Building networkBuilding, out MapBuilding mapBuilding)
        {
            networkBuilding = null;
            mapBuilding = null;
            int count = Physics.OverlapSphereNonAlloc(position, 5f, buffer);
            for (int i = 0; i < count; i++)
            {
                Collider collider = buffer[i];
                if (collider == null) continue;
                if (mapBuilding == null)
                    mapBuilding = collider.GetComponentInParent<MapBuilding>();
                if (networkBuilding == null)
                {
                    Building candidate = collider.GetComponentInParent<Building>();
                    if (candidate != null && !candidate.disabled)
                    {
                        BuildingDefinition definition = candidate.definition as BuildingDefinition;
                        if (definition != null && definition.buildingType == BuildingType.CIV)
                            networkBuilding = candidate;
                    }
                }
                if (networkBuilding != null && mapBuilding != null) return;
            }
        }

        public static GameObject Shell(Building networkBuilding, MapBuilding mapBuilding) =>
            networkBuilding != null ? networkBuilding.gameObject : mapBuilding != null ? mapBuilding.gameObject : null;

        public static Vector2 HalfExtents(Building networkBuilding, MapBuilding mapBuilding) =>
            TryVisibleBounds(Shell(networkBuilding, mapBuilding), out Bounds bounds)
                ? new Vector2(Mathf.Max(3f, bounds.extents.x), Mathf.Max(3f, bounds.extents.z))
                : new Vector2(8f, 8f);

        public static bool TryVisibleBounds(GameObject shell, out Bounds bounds)
        {
            bounds = default(Bounds);
            if (shell == null) return false;
            shell.GetComponentsInChildren(false, visibleRendererBuffer);
            bool found = false;
            for (int i = 0; i < visibleRendererBuffer.Count; i++)
            {
                Renderer renderer = visibleRendererBuffer[i];
                if (renderer == null || !renderer.enabled || renderer is ParticleSystemRenderer ||
                    !renderer.gameObject.activeInHierarchy) continue;
                string name = renderer.gameObject.name;
                if (name.Contains("rubble", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("wreck", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("destroyed", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("ruin", StringComparison.OrdinalIgnoreCase)) continue;
                if (!found) { bounds = renderer.bounds; found = true; }
                else bounds.Encapsulate(renderer.bounds);
            }
            visibleRendererBuffer.Clear();
            return found;
        }
    }
}
