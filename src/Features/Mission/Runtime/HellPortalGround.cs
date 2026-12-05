using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Mission.Runtime;

internal static class HellGroundEnvelope
{
    internal static int Raise(Vector3[] vertices, bool[] valid, int side, Matrix4x4 localToWorld, float rayTop, float clearance)
    {
        var lift = new float[vertices.Length];
        int samples = 0;
        for (int z = 0; z < side - 1; z++)
            for (int x = 0; x < side - 1; x++)
            {
                int a = z * side + x, b = a + side, c = a + 1, d = b + 1;
                if (valid != null && (!valid[a] || !valid[b] || !valid[c] || !valid[d])) continue;
                Vector3 wa = localToWorld.MultiplyPoint3x4(vertices[a]), wb = localToWorld.MultiplyPoint3x4(vertices[b]);
                Vector3 wc = localToWorld.MultiplyPoint3x4(vertices[c]), wd = localToWorld.MultiplyPoint3x4(vertices[d]);
                float min = Mathf.Min(Mathf.Min(wa.y, wb.y), Mathf.Min(wc.y, wd.y));
                float max = Mathf.Max(Mathf.Max(wa.y, wb.y), Mathf.Max(wc.y, wd.y));
                if (max - min > 60f) continue;
                Vector3 middle = (wb + wc) * .5f;
                samples++;
                if (!HellTerritory.Surface(new Vector3(middle.x, rayTop, middle.z), out RaycastHit hit, out _) || hit.normal.y < .5f) continue;
                float deficit = hit.point.y + clearance - middle.y;
                if (deficit <= 0f) continue;
                lift[a] = Mathf.Max(lift[a], deficit); lift[b] = Mathf.Max(lift[b], deficit);
                lift[c] = Mathf.Max(lift[c], deficit); lift[d] = Mathf.Max(lift[d], deficit);
            }
        Matrix4x4 worldToLocal = localToWorld.inverse;
        for (int i = 0; i < vertices.Length; i++)
            if (lift[i] > 0f) vertices[i] += worldToLocal.MultiplyVector(Vector3.up * lift[i]);
        return samples;
    }
}

internal sealed class HellPortalGround
{
    private sealed class Cut
    {
        public TerrainData Data;
        public int X, Z;
        public bool[,] Before;
    }

    private readonly List<Cut> cuts = new List<Cut>();

    public void Open(Vector3 center, float radius)
    {
        Close();
        try
        {
            foreach (Terrain terrain in Terrain.activeTerrains)
            {
                TerrainData data = terrain.terrainData;
                if (data == null || data.holesResolution == 0) continue;
                Vector3 local = center - terrain.transform.position;

                if (Mathf.Abs(terrain.SampleHeight(center) + terrain.transform.position.y - center.y) > 40f) continue;
                float r = radius * .78f;
                int resolution = data.holesResolution;
                int x = Mathf.Clamp(Mathf.FloorToInt((local.x - r) / data.size.x * resolution), 0, resolution);
                int z = Mathf.Clamp(Mathf.FloorToInt((local.z - r) / data.size.z * resolution), 0, resolution);
                int maxX = Mathf.Clamp(Mathf.CeilToInt((local.x + r) / data.size.x * resolution), 0, resolution);
                int maxZ = Mathf.Clamp(Mathf.CeilToInt((local.z + r) / data.size.z * resolution), 0, resolution);
                int width = maxX - x, height = maxZ - z;
                if (width <= 0 || height <= 0) continue;
                bool[,] before = data.GetHoles(x, z, width, height);
                var after = (bool[,])before.Clone();
                for (int row = 0; row < height; row++)
                    for (int col = 0; col < width; col++)
                    {
                        float dx = (x + col + .5f) * data.size.x / resolution - local.x;
                        float dz = (z + row + .5f) * data.size.z / resolution - local.z;
                        if (dx * dx + dz * dz < r * r) after[row, col] = false;
                    }
                cuts.Add(new Cut { Data = data, X = x, Z = z, Before = before });
                data.SetHoles(x, z, after);
            }
        }
        catch (System.Exception e) { Plugin.Logger.LogWarning("[Spooktober] terrain rift: " + e.Message); }
    }

    public void Close()
    {
        foreach (Cut cut in cuts)
            if (cut.Data != null)
                try { cut.Data.SetHoles(cut.X, cut.Z, cut.Before); }
                catch (System.Exception e) { Plugin.Logger.LogWarning("[Spooktober] restore terrain rift: " + e.Message); }
        cuts.Clear();
    }
}
