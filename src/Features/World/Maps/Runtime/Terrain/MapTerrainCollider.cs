using System.Diagnostics;
using BoscaliSummer.Features.Maps.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Maps.Runtime.Terrain
{
    /// <summary>
    /// The ground's collision on a GPU-terrain map (kit docs/map-overhaul/R8-GPU-TERRAIN-DEM.md R8.1.7): one PhysX heightfield of
    /// (res + 1)² vertices at the field's cell, a vertex on every texel centre, so it meets the drawn surface at each one. It
    /// carries the game's terrain physics material on the Statics layer, which is how the game tells ground from anything
    /// else. Used in both render modes: gameplay never depends on how the ground is drawn.
    /// </summary>
    internal static class MapTerrainCollider
    {
        internal const string Name = "TerrainCollider";
        private const int Band = 256;   // rows per SetHeightsDelayLOD: 4 MiB of float[,] at a time

        /// <summary>Adds the collider under <paramref name="root"/> (map space) and returns its TerrainData, which the caller owns.</summary>
        public static TerrainData Build(Transform root, TerrainField field, float[] holes, PhysicMaterial ground, out double ms)
        {
            Stopwatch clock = Stopwatch.StartNew();
            var data = new TerrainData { name = "BoscaliTerrainCollider", heightmapResolution = field.ColliderSide };
            // Set after the resolution, which resets it: (res + 1) vertices span res cells.
            data.size = new Vector3(field.Res * field.Cell, field.Span, field.Res * field.Cell);
            bool hasHoles = holes != null && holes.Length >= 5;
            // Unity cannot sync a compressed runtime holes texture back to collision data.
            if (hasHoles) data.enableHolesTextureCompression = false;
            for (int row = 0; row < field.ColliderSide; row += Band) data.SetHeightsDelayLOD(0, row, field.ColliderRows(row, Band));
            foreach ((int i0, int j0, bool[,] surface) in field.HoleCells(holes)) data.SetHolesDelayLOD(i0, j0, surface);
            data.SyncHeightmap();
            if (hasHoles) data.SyncTexture(TerrainData.HolesTextureName);

            var go = new GameObject(Name) { layer = PhysicsLayers.Statics };
            go.transform.SetParent(root, false);
            go.transform.localPosition = new Vector3(field.Origin, field.Floor, field.Origin);
            var collider = go.AddComponent<TerrainCollider>();
            collider.terrainData = data;
            collider.sharedMaterial = ground;
            ms = clock.Elapsed.TotalMilliseconds;
            return data;
        }
    }
}
