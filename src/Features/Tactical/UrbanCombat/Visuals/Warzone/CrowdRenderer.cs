using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.UrbanCombat.Domain;

namespace BoscaliSummer.Features.UrbanCombat.Visuals.Warzone
{
    internal sealed class CrowdRenderer
    {
        private const int MaxFactions = 4;
        private const int MaxBatchSize = 1023;

        private readonly Matrix4x4[][][][] buckets = new Matrix4x4[MaxFactions][][][];
        private readonly int[,,] counts = new int[MaxFactions, SoldierMeshes.LodCount, SoldierPoseTable.Count];
        private readonly Plane[] planes = new Plane[6];
        private int allocatedBatchSize;

        public int Visible { get; private set; }
        public int DrawCalls { get; private set; }

        public CrowdRenderer()
        {
            for (int f = 0; f < MaxFactions; f++)
            {
                buckets[f] = new Matrix4x4[SoldierMeshes.LodCount][][];
                for (int l = 0; l < SoldierMeshes.LodCount; l++)
                    buckets[f][l] = new Matrix4x4[SoldierPoseTable.Count][];
            }
        }

        public void Render(SoldierCrowd crowd, Camera cam, Vector3 originShift, float zoom, int budget)
        {
            Visible = 0;
            DrawCalls = 0;
            if (!SystemInfo.supportsInstancing || cam == null || crowd == null || crowd.LiveCount == 0 || budget <= 0)
                return;

            int cap = Mathf.Clamp(budget, 1, MaxBatchSize);
            if (cap > allocatedBatchSize) allocatedBatchSize = cap;

            GeometryUtility.CalculateFrustumPlanes(cam, planes);
            Vector3 camGlobal = cam.transform.position - originShift;
            System.Array.Clear(counts, 0, counts.Length);

            for (int i = 0; i < SoldierCrowd.Capacity; i++)
            {
                if (crowd.State[i] == SoldierState.Gone) continue;

                Vector3 gPos = crowd.Pos[i];
                float distSq = (gPos - camGlobal).sqrMagnitude;
                int lod = CrowdBudget.Lod(distSq, zoom);
                if (lod < 0) continue;

                Vector3 localPos = gPos + originShift;
                bool culled = false;
                for (int p = 0; p < planes.Length; p++)
                {
                    if (planes[p].GetDistanceToPoint(localPos) < -1.2f)
                    {
                        culled = true;
                        break;
                    }
                }
                if (culled) continue;

                int f = crowd.Faction[i];
                if (f < 0 || f >= MaxFactions) f = 0;
                int pose = (int)crowd.Pose[i];
                if (pose < 0 || pose >= SoldierPoseTable.Count) pose = 0;

                int c = counts[f, lod, pose];
                Matrix4x4[] arr = buckets[f][lod][pose];
                if (arr == null || arr.Length < allocatedBatchSize)
                {
                    arr = new Matrix4x4[allocatedBatchSize];
                    buckets[f][lod][pose] = arr;
                }
                if (c >= arr.Length) continue;

                float scale = 0.95f + (Deterministic.Hash(i, 17, 0) & 0xFF) * (0.10f / 255f);
                arr[c] = Matrix4x4.TRS(localPos, Quaternion.Euler(0f, crowd.Yaw[i] * Mathf.Rad2Deg, 0f),
                    new Vector3(scale, scale, scale));
                counts[f, lod, pose] = c + 1;
                Visible++;
            }

            for (int f = 0; f < MaxFactions; f++)
            {
                Material mat = null;
                for (int l = 0; l < SoldierMeshes.LodCount; l++)
                {
                    for (int p = 0; p < SoldierPoseTable.Count; p++)
                    {
                        int n = counts[f, l, p];
                        if (n <= 0) continue;
                        if (mat == null) mat = SoldierMeshes.MaterialFor(crowd.GetFactionHq(f));
                        if (mat == null || !SoldierMeshes.TryGet((SoldierPose)p, l, out Mesh mesh)) continue;
                        Graphics.DrawMeshInstanced(mesh, 0, mat, buckets[f][l][p], n, null,
                            ShadowCastingMode.Off, false, 0, null, LightProbeUsage.Off);
                        DrawCalls++;
                    }
                }
            }
        }
    }
}
