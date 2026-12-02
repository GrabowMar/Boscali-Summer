using UnityEngine;
using BoscaliSummer.Features.Trenches.Domain;

namespace BoscaliSummer.Features.Trenches.Runtime
{
    internal static class TrenchTerrain
    {
        public static bool TryGround(Vector3 global, out Vector3 ground)
            => TryTerrain(global, out ground, out float normalY) && TrenchTraceMath.IsBuildableGround(ground.y, normalY);

        public static bool TryGround(float x, float z, out Vector3 ground)
            => TryGround(new Vector3(x, 0f, z), out ground);

        public static bool TryTerrain(Vector3 global, out Vector3 ground, out float normalY)
        {
            bool hit = TryTerrainWithNormal(global.x, global.z, out ground, out Vector3 normal);
            normalY = hit ? normal.y : 0f;
            return hit;
        }

        public static bool TryTerrainWithNormal(float x, float z, out Vector3 ground, out Vector3 normal)
        {
            ground = default;
            normal = Vector3.up;
            Vector3 local = new GlobalPosition(x, 5000f, z).ToLocalPosition();
            if (GameAssets.i == null || GameAssets.i.terrainMaterial == null ||
                !Physics.Raycast(local, Vector3.down, out RaycastHit hit, 6000f,
                    (int)PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore) ||
                hit.collider == null || hit.collider.sharedMaterial != GameAssets.i.terrainMaterial)
                return false;
            ground = hit.point.ToGlobalPosition().AsVector3();
            normal = hit.normal;
            return true;
        }

        public static bool TryTerrain(float x, float z, out Vector3 ground)
            => TryTerrain(new Vector3(x, 0f, z), out ground, out _);

        public static Vector3 SnapToGround(Vector3 position)
            => TryTerrain(position, out Vector3 ground, out _) ? ground : position;
    }
}
