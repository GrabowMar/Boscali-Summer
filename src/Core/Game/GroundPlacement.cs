using RoadPathfinding;
using UnityEngine;

namespace BoscaliSummer.Core.Game
{
    /// <summary>
    /// Tests whether a vehicle or site can stand at a spot: dry, near-level terrain, nothing in the way, clear of runways,
    /// taxiways and pads, and returns the exact position.
    /// </summary>
    internal static class GroundPlacement
    {
        public static bool Usable(UnitDefinition definition) => definition != null && definition.unitPrefab != null &&
            definition.IsAllowed(MissionManager.AllowEventContent) &&
            Finite(definition.spawnOffset) && definition.spawnOffset.sqrMagnitude <= 400f &&
            float.IsFinite(definition.value) && definition.value > 0f &&
            float.IsFinite(definition.width) && definition.width > 0f && definition.width <= 20f &&
            float.IsFinite(definition.length) && definition.length > 0f && definition.length <= 25f &&
            float.IsFinite(definition.height) && definition.height > 0f && definition.height <= 20f;

        public static bool TryPlace(UnitDefinition definition, Vector3 desired, Quaternion rotation, out Vector3 position)
        {
            position = default;
            if (!Usable(definition)) return false;
            Vector3 offset = rotation * definition.spawnOffset;
            desired += new Vector3(offset.x, 0f, offset.z);
            if (!DryGround(desired, out Vector3 center)) return false;
            Vector3 half = new Vector3(definition.width * 0.5f + 1f, definition.height * 0.5f, definition.length * 0.5f + 1f);
            for (int i = 0; i < 4; i++)
            {
                Vector3 corner = center + rotation * new Vector3((i & 1) == 0 ? -half.x : half.x, 0f, (i & 2) == 0 ? -half.z : half.z);
                if (!DryGround(corner, out Vector3 hit) || Mathf.Abs(hit.y - center.y) > 1f) return false;
            }
            float clearance = Mathf.Max(definition.width, definition.length) * 0.5f + 16f;
            if (ObstructsAirfield(center, clearance)) return false;
            Vector3 volume = center + Vector3.up * (half.y + 0.15f);
            if (Physics.CheckBox(volume, half, rotation, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) return false;
            position = center + Vector3.up * (offset.y + 0.2f);
            return Finite(position);
        }

        /// <summary>
        /// Room for a vehicle that has just driven up: on the slope of the ground, where TryPlace asks for level building ground.
        /// </summary>
        internal static bool TryStand(UnitDefinition definition, Vector3 desired, Vector3 heading, out Vector3 position, out Quaternion rotation)
        {
            position = default;
            rotation = Quaternion.identity;
            if (!DryGround(desired, out Vector3 ground, out Vector3 up)) return false;
            if (ObstructsAirfield(ground, Mathf.Max(definition.width, definition.length) * 0.5f + 16f)) return false;
            rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(heading, up), up);
            Vector3 half = new Vector3(definition.width * 0.5f + 1f, definition.height * 0.5f, definition.length * 0.5f + 1f);
            // Clear of bumps: the ground is not level over the length of a vehicle.
            if (Physics.CheckBox(ground + up * (half.y + 0.7f), half, rotation, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) return false;
            position = ground + up * (definition.spawnOffset.y + 0.2f);
            return Finite(position);
        }

        public static bool DryGround(Vector3 desired, out Vector3 point) => DryGround(desired, out point, out _);

        private static bool DryGround(Vector3 desired, out Vector3 point, out Vector3 up)
        {
            point = default;
            up = Vector3.up;
            if (!Finite(desired) || GameAssets.i == null || GameAssets.i.terrainMaterial == null) return false;

            Vector3 from = desired + Vector3.up * 500f;
            RaycastHit hit = default;
            bool landed = false;
            for (int i = 0; i < 4 && Physics.Raycast(from, Vector3.down, out hit, 2000f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore); i++)
            {
                if (hit.collider == null || !(AircraftParts.OwnerOf(hit.collider) is Aircraft)) { landed = true; break; }
                from = hit.point + Vector3.down * 0.05f;
            }
            if (!landed || hit.collider == null || hit.collider.sharedMaterial != GameAssets.i.terrainMaterial ||
                hit.normal.y < 0.96f || hit.point.y <= Datum.LocalSeaY + 1f) return false;
            if (hit.collider.name == "surface") return false;
            point = hit.point;
            up = hit.normal;
            return Finite(point);
        }

        /// <summary>Bare, dry, level terrain (no roads, roofs, water or trees) with nothing standing on the square
        /// of half-size <paramref name="half"/>.</summary>
        internal static bool OpenGround(Vector3 desired, float half, float maxStep, float forestRadius, out Vector3 ground)
        {
            if (!DryGround(desired, out ground)) return false;
            for (int i = 0; i < 4; i++)
            {
                Vector3 corner = ground + new Vector3((i & 1) == 0 ? -half : half, 0f, (i & 2) == 0 ? -half : half);
                if (!DryGround(corner, out Vector3 hit) || Mathf.Abs(hit.y - ground.y) > maxStep) return false;
            }
            if (ObstructsAirfield(ground, half)) return false;
            GlobalPosition at = ground.ToGlobalPosition();
            if (ForestIndex.Shared.ContainsWithin(at.x, at.z, forestRadius)) return false;
            return !Physics.CheckBox(ground + Vector3.up * (maxStep + 5f), new Vector3(half, 3.5f, half), Quaternion.identity,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        }

        internal static bool ObstructsAirfield(Vector3 point, float clearance)
        {
            if (FactionRegistry.airbaseLookup == null) return false;
            foreach (Airbase airbase in FactionRegistry.airbaseLookup.Values)
            {
                if (airbase == null || airbase.center == null || airbase.AttachedAirbase) continue;
                Vector3 c = airbase.center.position;
                float dx = point.x - c.x, dz = point.z - c.z;
                float range = airbase.airbaseSettings != null ? airbase.airbaseSettings.CaptureRange : 0f;
                float bound = Mathf.Max(range, 1600f) + clearance + 100f;
                if (dx * dx + dz * dz > bound * bound) continue;

                if (airbase.runways != null)
                {
                    for (int i = 0; i < airbase.runways.Length; i++)
                    {
                        Airbase.Runway rwy = airbase.runways[i];
                        if (rwy == null || rwy.Start == null || rwy.End == null) continue;
                        Vector3 a = rwy.Start.position, b = rwy.End.position;
                        float sx = b.x - a.x, sz = b.z - a.z;
                        float lenSq = sx * sx + sz * sz;
                        if (lenSq < 1f) continue;
                        float len = Mathf.Sqrt(lenSq);
                        float ux = sx / len, uz = sz / len;
                        float px = point.x - a.x, pz = point.z - a.z;
                        float along = px * ux + pz * uz;
                        float across = Mathf.Abs(px * uz - pz * ux);
                        float halfW = Mathf.Max(rwy.GetWidth() * 0.5f, 20f) + 35f + clearance;
                        if (along >= -160f - clearance && along <= len + 160f + clearance && across <= halfW)
                            return true;
                    }
                }

                if (airbase.taxiNetwork?.roads != null)
                {
                    float taxiKeepoutSq = (28f + clearance) * (28f + clearance);
                    foreach (Road road in airbase.taxiNetwork.roads)
                    {
                        if (road?.points == null || road.points.Count < 2) continue;
                        for (int j = 0; j + 1 < road.points.Count; j++)
                        {
                            Vector3 p0 = road.points[j].ToLocalPosition();
                            Vector3 p1 = road.points[j + 1].ToLocalPosition();
                            if (SegmentDistanceSqXZ(point, p0, p1) <= taxiKeepoutSq) return true;
                        }
                    }
                }

                float padKeepoutSq = (35f + clearance) * (35f + clearance);
                if (airbase.servicePoints != null)
                {
                    for (int i = 0; i < airbase.servicePoints.Length; i++)
                    {
                        Transform sp = airbase.servicePoints[i];
                        if (sp == null) continue;
                        Vector3 p = sp.position;
                        float sdx = point.x - p.x, sdz = point.z - p.z;
                        if (sdx * sdx + sdz * sdz <= padKeepoutSq) return true;
                    }
                }

                if (airbase.verticalLandingPoints != null)
                {
                    for (int i = 0; i < airbase.verticalLandingPoints.Length; i++)
                    {
                        Transform vp = airbase.verticalLandingPoints[i].point;
                        if (vp == null) continue;
                        Vector3 p = vp.position;
                        float vdx = point.x - p.x, vdz = point.z - p.z;
                        if (vdx * vdx + vdz * vdz <= padKeepoutSq) return true;
                    }
                }
            }
            return false;
        }

        private static float SegmentDistanceSqXZ(Vector3 p, Vector3 a, Vector3 b)
        {
            float abx = b.x - a.x, abz = b.z - a.z;
            float lenSq = abx * abx + abz * abz;
            float t = lenSq > 1e-4f ? Mathf.Clamp01(((p.x - a.x) * abx + (p.z - a.z) * abz) / lenSq) : 0f;
            float dx = p.x - (a.x + abx * t), dz = p.z - (a.z + abz * t);
            return dx * dx + dz * dz;
        }

        private static bool Finite(Vector3 value) => float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
    }
}
