using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Support.Domain;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Visuals;

/// <summary>
/// Terrain-draped temporary wear overlay for the open truck laager: organic noise-modulated compacted earth and
/// gravel-dusted clearings under the CP, truck pads and kit clusters, sharp twin vehicle tyre ruts with darkened
/// wheel troughs and dusty track berms, worn desire-path foot trails, and a trampled rear staging turnaround.
/// Zero concrete slabs, ring roads, painted stalls, curbs or wall-base AO. Uses a pooled 512² CPU mask painted on a
/// worker thread once per site/plot-set (never on module arrival, loss, field-work damage or repair), draped cleanly
/// onto native global terrain height with zero floating-origin cliff spikes.
/// </summary>
internal static class OpsBaseGround
{
    private const int GridN = 48;
    private const int GridStride = GridN + 1;
    private const int GridVertCount = GridStride * GridStride;
    private const int TexSize = 512;
    private const float LiftM = 0.048f;
    private const float EdgeSinkM = -0.24f;
    private const float GroundCullHeight = 0.008f;

    private static readonly List<(float X, float Z)> ControlScratch = new List<(float X, float Z)>(8);
    private static readonly List<(float X, float Z)> CurveScratch = new List<(float X, float Z)>(64);

    // Reusable static scratch buffers so rebuilding a site overlay allocates zero transient pixel or grid buffers.
    private static readonly Color32[] PixelScratch = new Color32[TexSize * TexSize];
    private static readonly float[] WearScratch = new float[TexSize * TexSize];
    private static readonly float[] ToneScratch = new float[TexSize * TexSize];
    private static readonly Vector3[] VertScratch = new Vector3[GridVertCount];
    private static readonly Vector2[] UvScratch = new Vector2[GridVertCount];
    private static readonly float[] HeightScratch = new float[GridVertCount];
    private static readonly bool[] ValidScratch = new bool[GridVertCount];
    private static readonly bool[] NextValidScratch = new bool[GridVertCount];
    private static readonly RaycastRequest[] RayRequestScratch = new RaycastRequest[GridVertCount];
    private static readonly RaycastHit[] RayHitScratch = new RaycastHit[GridVertCount];
    private static readonly int[] GridTris = BuildGridTriangles();

    internal sealed class Surface
    {
        public GameObject Go;
        public MeshFilter Filter;
        public LODGroup LodGroup;
        public Mesh Mesh, NextMesh;
        public Texture2D Albedo;
        public Material Material;
        public Color Dirt;
        public float Cx, Cz, HalfSpan;

        public void Dispose()
        {
            Filter = null;
            LodGroup = null;
            if (Go != null) { UnityEngine.Object.Destroy(Go); Go = null; }
            if (Mesh != null) { UnityEngine.Object.Destroy(Mesh); Mesh = null; }
            if (NextMesh != null) { UnityEngine.Object.Destroy(NextMesh); NextMesh = null; }
            if (Albedo != null) { UnityEngine.Object.Destroy(Albedo); Albedo = null; }
            if (Material != null) { UnityEngine.Object.Destroy(Material); Material = null; }
        }
    }

    // The painter owns the shared scratch buffers while it runs, so one surface is painted at a time.
    private static Task painting;
    private static Surface painted;

    /// <summary>Hands a finished picture to its surface. False while the painter is still at work.</summary>
    internal static bool FinishPaint()
    {
        if (painting == null) return true;
        if (!painting.IsCompleted) return false;
        Task done = painting;
        Surface s = painted;
        painting = null;
        painted = null;
        if (done.IsFaulted) { ModLog.WarnOnce("OpsBaseGround.Paint", done.Exception.GetBaseException()); return true; }
        if (s.Go == null) return true;

        s.Albedo.SetPixels32(PixelScratch);
        s.Albedo.Apply(updateMipmaps: true);
        if (s.NextMesh == null) return true;
        // A grown mesh waits for the picture painted for it, so the old patch stays up until both can change together.
        if (s.Filter != null) s.Filter.sharedMesh = s.NextMesh;
        if (s.Mesh != null) UnityEngine.Object.Destroy(s.Mesh);
        s.Mesh = s.NextMesh;
        s.NextMesh = null;
        if (s.LodGroup != null) s.LodGroup.RecalculateBounds();
        return true;
    }

    /// <summary>
    /// Starts repainting the wear for <paramref name="plots"/>; call it only when <see cref="FinishPaint"/> is true. The
    /// draped mesh is sampled again only when a plot falls outside it, which is the costly part: true when that happened.
    /// </summary>
    internal static bool Refresh(
        OpsBaseWire w,
        List<OpsPlot> plots,
        OpsTerrain terrain,
        GlobalPosition originGlobal,
        Transform root,
        ref Surface surface)
    {
        if (plots.Count == 0)
        {
            if (surface != null) { surface.Dispose(); surface = null; }
            return false;
        }

        OpsBaseLayout.Bounds(plots, out float xl, out float xr, out float zr, out float zf);
        float minX = MathF.Min(xl, -24f) - 10f;
        float maxX = MathF.Max(xr, 24f) + 10f;
        float minZ = MathF.Min(zr, OpsBaseLayout.RearStageZ * 0.68f) - 8f;
        float maxZ = MathF.Max(zf, OpsBaseLayout.FrontExitZ * 0.62f) + 8f;

        try
        {
            if (surface == null)
            {
                surface = new Surface();
                Create(surface, w.Id, originGlobal.ToLocalPosition(), root);
            }
            Surface s = surface;
            float reach = MathF.Max(MathF.Max(s.Cx - minX, maxX - s.Cx), MathF.Max(s.Cz - minZ, maxZ - s.Cz));
            bool outgrown = reach > s.HalfSpan + 0.01f;
            if (outgrown)
            {
                s.HalfSpan = 0.5f * MathF.Max(maxX - minX, maxZ - minZ);
                s.Cx = 0.5f * (minX + maxX);
                s.Cz = 0.5f * (minZ + maxZ);
                if (s.NextMesh != null) UnityEngine.Object.Destroy(s.NextMesh);
                s.NextMesh = BuildDrapedGrid(w, s.Cx, s.Cz, s.HalfSpan, originGlobal);
            }

            int seed = w.Seed;
            var site = new List<OpsPlot>(plots);
            painted = s;
            painting = Task.Run(() => PaintWear(seed, site, s.Cx, s.Cz, s.HalfSpan, s.Dirt));
            return outgrown;
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("OpsBaseGround.Refresh", ex);
            if (surface != null) { surface.Dispose(); surface = null; }
            throw;
        }
    }

    private static void Create(Surface surface, int baseId, Vector3 originLocal, Transform root)
    {
        // Sample surrounding terrain biome hue softly so compacted earth blends into meadow/desert/ploughed fields.
        surface.Dirt = SampleDirtTint(originLocal, out bool hasTint);
        if (!hasTint) surface.Dirt = new Color(0.32f, 0.27f, 0.20f, 1f);
        surface.Albedo = new Texture2D(TexSize, TexSize, TextureFormat.RGBA32, mipChain: true)
        {
            name = "OpsBaseWear_" + baseId,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            anisoLevel = 4,
        };
        surface.Material = BuildMaterial(surface.Albedo);

        var go = new GameObject("FOB_GroundSurface");
        surface.Go = go;
        Transform t = go.transform;
        t.SetParent(root, false);
        t.SetPositionAndRotation(originLocal, Quaternion.identity);

        surface.Filter = go.AddComponent<MeshFilter>();
        MeshRenderer renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = surface.Material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = true;
        LODGroup lod = go.AddComponent<LODGroup>();
        lod.SetLODs(new[] { new LOD(GroundCullHeight, new Renderer[] { renderer }) });
        surface.LodGroup = lod;
    }

    private static int[] BuildGridTriangles()
    {
        var tris = new int[GridN * GridN * 6];
        int ti = 0;
        for (int iz = 0; iz < GridN; iz++)
        {
            for (int ix = 0; ix < GridN; ix++)
            {
                int a = iz * GridStride + ix;
                int b = a + 1;
                int c = a + GridStride;
                int d = c + 1;
                tris[ti++] = a;
                tris[ti++] = c;
                tris[ti++] = d;
                tris[ti++] = a;
                tris[ti++] = d;
                tris[ti++] = b;
            }
        }
        return tris;
    }

    private static Mesh BuildDrapedGrid(
        OpsBaseWire w,
        float cx,
        float cz,
        float halfSpan,
        GlobalPosition originGlobal)
    {
        float step = (2f * halfSpan) / GridN;
        float rad = w.Heading * Mathf.Deg2Rad;
        float cosH = MathF.Cos(rad);
        float sinH = MathF.Sin(rad);

        bool anyInvalid = false;
        bool hasAssets = GameAssets.i != null;
        if (hasAssets)
        {
            for (int iz = 0; iz <= GridN; iz++)
            {
                float v = iz / (float)GridN;
                float bz = cz - halfSpan + iz * step;
                int row = iz * GridStride;
                for (int ix = 0; ix <= GridN; ix++)
                {
                    float u = ix / (float)GridN;
                    float bx = cx - halfSpan + ix * step;
                    int idx = row + ix;
                    UvScratch[idx] = new Vector2(u, v);
                    float wx = w.X + bx * cosH + bz * sinH;
                    float wz = w.Z - bx * sinH + bz * cosH;
                    Vector3 origin = new GlobalPosition(wx, 0f, wz).ToLocalPosition() + Vector3.up * 10000f;
                    RayRequestScratch[idx] = new RaycastRequest(
                        origin, Vector3.down, 20000f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.UseGlobal, false);
                }
            }

            BatchRaycastService.ExecuteBatch(RayRequestScratch, RayHitScratch);

            var terrainMat = GameAssets.i.terrainMaterial;
            Collider lastHit = null;
            bool lastHitIsTerrain = false;
            for (int i = 0; i < GridVertCount; i++)
            {
                Collider col = RayHitScratch[i].collider;
                if (!ReferenceEquals(col, lastHit))
                {
                    lastHit = col;
                    lastHitIsTerrain = col != null && col.sharedMaterial == terrainMat && col.name != "surface";
                }
                if (lastHitIsTerrain)
                {
                    HeightScratch[i] = RayHitScratch[i].point.ToGlobalPosition().y;
                    ValidScratch[i] = true;
                }
                else
                {
                    HeightScratch[i] = originGlobal.y;
                    ValidScratch[i] = false;
                    anyInvalid = true;
                }
                NextValidScratch[i] = false;
            }
            Array.Clear(RayHitScratch, 0, GridVertCount);
        }
        else
        {
            for (int iz = 0; iz <= GridN; iz++)
            {
                float v = iz / (float)GridN;
                int row = iz * GridStride;
                for (int ix = 0; ix <= GridN; ix++)
                {
                    float u = ix / (float)GridN;
                    int idx = row + ix;
                    UvScratch[idx] = new Vector2(u, v);
                    HeightScratch[idx] = originGlobal.y;
                    ValidScratch[idx] = false;
                    NextValidScratch[idx] = false;
                }
            }
            anyInvalid = true;
        }

        // Smoothly relax any missed/non-terrain border vertices from valid terrain neighbors: zero cliff spikes or sea drops.
        if (anyInvalid)
        {
            for (int pass = 0; pass < 8; pass++)
            {
                bool stillMissing = false;
                for (int iz = 0; iz <= GridN; iz++)
                {
                    int row = iz * GridStride;
                    for (int ix = 0; ix <= GridN; ix++)
                    {
                        int idx = row + ix;
                        if (ValidScratch[idx]) continue;
                        float sum = 0f;
                        int cnt = 0;
                        if (ix > 0 && ValidScratch[idx - 1]) { sum += HeightScratch[idx - 1]; cnt++; }
                        if (ix < GridN && ValidScratch[idx + 1]) { sum += HeightScratch[idx + 1]; cnt++; }
                        if (iz > 0 && ValidScratch[idx - GridStride]) { sum += HeightScratch[idx - GridStride]; cnt++; }
                        if (iz < GridN && ValidScratch[idx + GridStride]) { sum += HeightScratch[idx + GridStride]; cnt++; }
                        if (cnt > 0)
                        {
                            HeightScratch[idx] = sum / cnt;
                            NextValidScratch[idx] = true;
                        }
                        else
                        {
                            stillMissing = true;
                        }
                    }
                }
                for (int i = 0; i < GridVertCount; i++)
                {
                    if (!NextValidScratch[i]) continue;
                    ValidScratch[i] = true;
                    NextValidScratch[i] = false;
                }
                if (!stillMissing) break;
            }
        }

        for (int iz = 0; iz <= GridN; iz++)
        {
            float bz = cz - halfSpan + iz * step;
            bool borderZ = iz == 0 || iz == GridN;
            int row = iz * GridStride;
            for (int ix = 0; ix <= GridN; ix++)
            {
                float bx = cx - halfSpan + ix * step;
                bool border = borderZ || ix == 0 || ix == GridN;
                int idx = row + ix;
                float lx = bx * cosH + bz * sinH;
                float lz = -bx * sinH + bz * cosH;
                float ly = (HeightScratch[idx] - originGlobal.y) + (border ? EdgeSinkM : LiftM);
                VertScratch[idx] = new Vector3(lx, ly, lz);
            }
        }

        var mesh = new Mesh
        {
            name = "OpsBaseGround_" + w.Id,
            indexFormat = IndexFormat.UInt16,
        };
        mesh.SetVertices(VertScratch);
        mesh.SetUVs(0, UvScratch);
        mesh.SetTriangles(GridTris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        mesh.UploadMeshData(markNoLongerReadable: true);
        return mesh;
    }

    /// <summary>Paints the wear into <c>PixelScratch</c>. Runs on a worker thread, so no Unity object may be touched here.</summary>
    private static void PaintWear(int seed, List<OpsPlot> plots, float cx, float cz, float halfSpan, Color dirtBase)
    {
        Array.Clear(WearScratch, 0, WearScratch.Length);
        Array.Clear(ToneScratch, 0, ToneScratch.Length);
        float minX = cx - halfSpan;
        float minZ = cz - halfSpan;
        float maxZ = cz + halfSpan;
        float span = 2f * halfSpan;
        float invSpan = TexSize / span;

        // 1. Rear staging turnaround + one shared organic main convoy spine feeding into the Command Post hub.
        OpsPlot hub = plots[0];
        OpsBaseLayout.CargoSpot(in hub, out float hubKx, out float hubKz);
        float stageZ = MathF.Max(minZ + 14f, OpsBaseLayout.RearStageZ * 0.54f);
        StampOrganicClearing(0f, stageZ, 9.8f, 10.8f, 0f, 0.50f, -0.22f, minX, minZ, invSpan, seed + 7);

        ControlScratch.Clear();
        ControlScratch.Add((0f, MathF.Max(minZ + 4f, stageZ - 18f)));
        ControlScratch.Add((0f, stageZ));
        ControlScratch.Add((hub.X * 0.45f, stageZ * 0.42f));
        ControlScratch.Add((hub.X, hub.Z));
        StampRoundedTwinRuts(ControlScratch, 11f, 0.85f, 0.60f, -0.46f, 0.32f, 0.88f, minX, minZ, invSpan, seed + 3);

        // Soft forward roll-out tapering naturally ahead of the Command Post hub (never a hard ray to map edge).
        OpsBaseLayout.Merge(in hub, out float hubMx, out float hubMz);
        ControlScratch.Clear();
        ControlScratch.Add((hub.X, hub.Z));
        ControlScratch.Add((hubMx, hubMz));
        ControlScratch.Add((hubMx * 0.35f, MathF.Min(maxZ - 8f, hubMz + 18f)));
        StampRoundedTwinRuts(ControlScratch, 9f, 0.55f, 0.42f, -0.34f, 0.24f, 0.15f, minX, minZ, invSpan, seed + 11);

        // 2. Per-plot compacted clearings, parked-truck tyre tracks, truck lanes & gentle desire-path trails.
        for (int i = 0; i < plots.Count; i++)
        {
            OpsPlot p = plots[i];
            bool isHub = i == 0;

            // Irregular compacted earth clearing under truck pad + dusty gravel work yard under kit cluster.
            StampOrganicClearing(p.X, p.Z, 4.5f, 7.9f, p.Yaw, 0.72f, -0.08f, minX, minZ, invSpan, seed + i * 29 + 3);
            OpsBaseLayout.CargoSpot(in p, out float kx, out float kz);
            StampOrganicClearing(kx, kz, isHub ? 10.4f : 8.6f, isHub ? 10.6f : 9.0f, p.Yaw, isHub ? 0.68f : 0.58f, 0.24f, minX, minZ, invSpan, seed + i * 29 + 11);

            // Short worn service apron tying the parked truck directly to its adjacent tent/equipment cluster.
            StampSegment(p.X, p.Z, kx, kz, 1.55f, 0.44f, 0.10f, minX, minZ, invSpan, seed + i * 13);

            // Grounded parked-wheel troughs right under the parked truck's tyres.
            StampParkedWheelRuts(in p, minX, minZ, invSpan, seed + i * 17);

            // Subtle curved foot-traffic desire paths linking the Command Post yard to nearby Ring-1 yards.
            if (p.Ring == 1)
                StampFootTrail(hubKx, hubKz, kx, kz, 0.85f, 0.26f, minX, minZ, invSpan, seed + i * 41);

            if (isHub) continue;

            // The lane the truck really drives, painted from the pad back so that it fades out towards the rear.
            OpsBaseLayout.InboundWaypoints(plots, in p, ControlScratch);
            ControlScratch.Reverse();
            StampRoundedTwinRuts(ControlScratch, 10.5f, 0.70f, 0.52f, -0.40f, 0.30f, 0.30f, minX, minZ, invSpan, seed + i * 19);

            // Short tapered outbound wheel roll-out fading organically past Merge (eliminates straight spider lines).
            OpsBaseLayout.ParkAim(in p, out float px, out float pz);
            OpsBaseLayout.Merge(in p, out float mx, out float mz);
            float rollDx = mx - px, rollDz = mz - pz;
            float rollLen = MathF.Max(1f, MathF.Sqrt(rollDx * rollDx + rollDz * rollDz));
            float tailX = mx + (rollDx / rollLen) * 9f - p.Side * 2.5f;
            float tailZ = mz + (rollDz / rollLen) * 9f + 2.5f;
            ControlScratch.Clear();
            ControlScratch.Add((px, pz));
            ControlScratch.Add((mx, mz));
            ControlScratch.Add((tailX, tailZ));
            StampRoundedTwinRuts(ControlScratch, 8.5f, 0.45f, 0.38f, -0.30f, 0.22f, 0.20f, minX, minZ, invSpan, seed + i * 19 + 9);
        }

        Color dirtDark = new Color(dirtBase.r * 0.64f, dirtBase.g * 0.62f, dirtBase.b * 0.58f, 1f);
        Color dirtDust = Color.Lerp(dirtBase, new Color(0.54f, 0.48f, 0.38f, 1f), 0.50f);

        for (int py = 0; py < TexSize; py++)
        {
            int row = py * TexSize;
            float bz = minZ + (py + 0.5f) / invSpan;
            float edgeY = EdgeFade(py, TexSize);
            for (int px = 0; px < TexSize; px++)
            {
                int idx = row + px;
                float wear = WearScratch[idx];
                if (wear <= 0.01f) { PixelScratch[idx] = new Color32(0, 0, 0, 0); continue; }

                float bx = minX + (px + 0.5f) / invSpan;
                float n1 = ValueNoise(bx * 0.24f, bz * 0.24f, seed);
                float n2 = ValueNoise(bx * 0.98f, bz * 0.98f, seed + 17);
                float n3 = ValueNoise(bx * 2.95f, bz * 2.95f, seed + 53);

                float alpha = Mathf.Clamp01((wear * (0.72f + 0.42f * n1) - 0.11f) * 1.32f) * edgeY * EdgeFade(px, TexSize);
                if (alpha <= 0.01f) { PixelScratch[idx] = new Color32(0, 0, 0, 0); continue; }

                float tone = ToneScratch[idx];
                float gravelGrain = Mathf.Clamp01(0.20f + 0.46f * n2 + 0.24f * n3 + MathF.Max(0f, tone) * 0.45f);
                Color mid = Color.Lerp(dirtBase, dirtDust, gravelGrain);
                float troughDark = Mathf.Clamp01(MathF.Max(0f, -tone) * 0.85f + MathF.Max(0f, wear - 0.56f) * 0.42f);
                Color col = Color.Lerp(mid, dirtDark, troughDark);

                PixelScratch[idx] = new Color32(
                    (byte)Mathf.Clamp(Mathf.RoundToInt(col.r * 255f), 0, 255),
                    (byte)Mathf.Clamp(Mathf.RoundToInt(col.g * 255f), 0, 255),
                    (byte)Mathf.Clamp(Mathf.RoundToInt(col.b * 255f), 0, 255),
                    (byte)Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255));
            }
        }
    }

    private static void StampOrganicClearing(
        float cx,
        float cz,
        float rx,
        float rz,
        float yawDeg,
        float strength,
        float toneBias,
        float minX,
        float minZ,
        float invSpan,
        int seed)
    {
        float maxR = MathF.Max(rx, rz) * 1.28f + 2f;
        int x0 = Math.Clamp((int)MathF.Floor((cx - maxR - minX) * invSpan), 0, TexSize - 1);
        int x1 = Math.Clamp((int)MathF.Ceiling((cx + maxR - minX) * invSpan), 0, TexSize - 1);
        int z0 = Math.Clamp((int)MathF.Floor((cz - maxR - minZ) * invSpan), 0, TexSize - 1);
        int z1 = Math.Clamp((int)MathF.Ceiling((cz + maxR - minZ) * invSpan), 0, TexSize - 1);
        float r = yawDeg * (MathF.PI / 180f), c = MathF.Cos(r), s = MathF.Sin(r);
        for (int py = z0; py <= z1; py++)
        {
            float wz = minZ + (py + 0.5f) / invSpan;
            float bz = wz - cz;
            int row = py * TexSize;
            for (int px = x0; px <= x1; px++)
            {
                float wx = minX + (px + 0.5f) / invSpan;
                float bx = wx - cx;
                float lx = (bx * c - bz * s) / rx;
                float lz = (bx * s + bz * c) / rz;
                float d2 = lx * lx + lz * lz;
                if (d2 >= 1.55f) continue;

                // Two-octave organic radius perturbation breaks geometric ovals into natural trampled field patches.
                float nLo = ValueNoise(wx * 0.19f, wz * 0.19f, seed) - 0.5f;
                float nHi = ValueNoise(wx * 0.54f, wz * 0.54f, seed + 31) - 0.5f;
                float warped = d2 / MathF.Max(0.45f, 1f + 0.38f * nLo + 0.18f * nHi);
                if (warped >= 1f) continue;

                float falloff = 1f - warped;
                float w = falloff * strength;
                int idx = row + px;
                if (w > WearScratch[idx]) WearScratch[idx] = w;
                BlendTone(idx, toneBias * falloff);
            }
        }
    }

    private static void StampParkedWheelRuts(in OpsPlot p, float minX, float minZ, float invSpan, int seed)
    {
        const float halfTrack = 1.05f;
        const float halfLen = 4.4f;
        float r = p.Yaw * (MathF.PI / 180f), c = MathF.Cos(r), s = MathF.Sin(r);
        float rx = c * halfTrack, rz = -s * halfTrack;
        float fx = s * halfLen, fz = c * halfLen;
        StampSegment(p.X - rx - fx, p.Z - rz - fz, p.X - rx + fx, p.Z - rz + fz, 0.56f, 0.70f, -0.54f, minX, minZ, invSpan, seed);
        StampSegment(p.X + rx - fx, p.Z + rz - fz, p.X + rx + fx, p.Z + rz + fz, 0.56f, 0.70f, -0.54f, minX, minZ, invSpan, seed + 1);
    }

    private static void StampFootTrail(
        float ax,
        float az,
        float bx,
        float bz,
        float halfW,
        float strength,
        float minX,
        float minZ,
        float invSpan,
        int seed)
    {
        float dx = bx - ax, dz = bz - az;
        float len = MathF.Sqrt(dx * dx + dz * dz);
        if (len < 2.5f) return;
        float nx = -dz / len, nz = dx / len;
        float bow = (Hash01(seed, 3, seed) - 0.5f) * MathF.Min(5.2f, len * 0.22f);
        float cx = 0.5f * (ax + bx) + nx * bow;
        float cz = 0.5f * (az + bz) + nz * bow;
        const int steps = 8;
        float px = ax, pz = az;
        for (int s = 1; s <= steps; s++)
        {
            float t = s / (float)steps;
            float omt = 1f - t;
            float qx = omt * omt * ax + 2f * omt * t * cx + t * t * bx;
            float qz = omt * omt * az + 2f * omt * t * cz + t * t * bz;
            StampSegment(px, pz, qx, qz, halfW, strength, -0.18f, minX, minZ, invSpan, seed + s);
            px = qx;
            pz = qz;
        }
    }

    private static void StampRoundedTwinRuts(
        List<(float X, float Z)> ctrl,
        float cornerRadius,
        float wobbleAmp,
        float strength,
        float rutTone,
        float shoulderTone,
        float fadeStartT,
        float minX,
        float minZ,
        float invSpan,
        int seed)
    {
        BuildRoundedCurve(ctrl, cornerRadius, wobbleAmp, seed, CurveScratch);
        if (CurveScratch.Count < 2) return;

        const float halfTrack = 1.05f;
        const float rutHalfW = 0.50f;
        const float shoulderHalfW = 2.35f;

        float totalLen = 0f;
        for (int i = 0; i < CurveScratch.Count - 1; i++)
        {
            float dx = CurveScratch[i + 1].X - CurveScratch[i].X;
            float dz = CurveScratch[i + 1].Z - CurveScratch[i].Z;
            totalLen += MathF.Sqrt(dx * dx + dz * dz);
        }
        if (totalLen < 0.5f) return;

        float walked = 0f;
        for (int i = 0; i < CurveScratch.Count - 1; i++)
        {
            float ax = CurveScratch[i].X, az = CurveScratch[i].Z;
            float bx = CurveScratch[i + 1].X, bz = CurveScratch[i + 1].Z;
            float dx = bx - ax, dz = bz - az;
            float segLen = MathF.Sqrt(dx * dx + dz * dz);
            if (segLen < 0.2f) continue;

            float tMid = (walked + 0.5f * segLen) / totalLen;
            walked += segLen;
            float taper = 1f;
            if (fadeStartT < 0.999f && tMid > fadeStartT)
            {
                float u = Math.Clamp((tMid - fadeStartT) / MathF.Max(1e-3f, 1f - fadeStartT), 0f, 1f);
                taper = (1f - u) * (1f - u);
            }
            if (taper <= 0.02f) continue;

            // Smooth tangent normals averaged with adjacent segments so twin ruts never kink at curve joints.
            GetCurveNormal(CurveScratch, i, out float nax, out float naz);
            GetCurveNormal(CurveScratch, i + 1, out float nbx, out float nbz);

            float segStr = strength * taper;
            StampSegment(ax, az, bx, bz, shoulderHalfW, segStr * 0.48f, shoulderTone * taper, minX, minZ, invSpan, seed + i * 3);
            StampSegment(ax - nax * halfTrack, az - naz * halfTrack, bx - nbx * halfTrack, bz - nbz * halfTrack, rutHalfW, segStr, rutTone * taper, minX, minZ, invSpan, seed + i * 3 + 1);
            StampSegment(ax + nax * halfTrack, az + naz * halfTrack, bx + nbx * halfTrack, bz + nbz * halfTrack, rutHalfW, segStr, rutTone * taper, minX, minZ, invSpan, seed + i * 3 + 2);
        }
    }

    private static void BuildRoundedCurve(
        List<(float X, float Z)> ctrl,
        float cornerRadius,
        float wobbleAmp,
        int seed,
        List<(float X, float Z)> into)
    {
        into.Clear();
        if (ctrl == null || ctrl.Count < 2) return;
        into.Add(ctrl[0]);

        // Round every interior corner with a quadratic Bezier fillet and subdivide long spans for smooth wobble.
        for (int i = 1; i < ctrl.Count - 1; i++)
        {
            (float ax, float az) = into[into.Count - 1];
            (float bx, float bz) = ctrl[i];
            (float cx, float cz) = ctrl[i + 1];

            float inDx = bx - ax, inDz = bz - az;
            float inLen = MathF.Sqrt(inDx * inDx + inDz * inDz);
            float outDx = cx - bx, outDz = cz - bz;
            float outLen = MathF.Sqrt(outDx * outDx + outDz * outDz);
            if (inLen < 0.5f || outLen < 0.5f) continue;

            float r = MathF.Min(cornerRadius, MathF.Min(inLen * 0.44f, outLen * 0.44f));
            float p0x = bx - (inDx / inLen) * r, p0z = bz - (inDz / inLen) * r;
            float p2x = bx + (outDx / outLen) * r, p2z = bz + (outDz / outLen) * r;

            AppendSubdividedLine(into, ax, az, p0x, p0z, 6.5f);
            const int arcSteps = 6;
            for (int s = 1; s <= arcSteps; s++)
            {
                float t = s / (float)arcSteps;
                float omt = 1f - t;
                float qx = omt * omt * p0x + 2f * omt * t * bx + t * t * p2x;
                float qz = omt * omt * p0z + 2f * omt * t * bz + t * t * p2z;
                into.Add((qx, qz));
            }
        }

        (float lastX, float lastZ) = into[into.Count - 1];
        (float endX, float endZ) = ctrl[ctrl.Count - 1];
        AppendSubdividedLine(into, lastX, lastZ, endX, endZ, 6.5f);

        // Apply gentle low-frequency lateral wobble vanishing smoothly at both endpoints so pads stay aligned.
        if (wobbleAmp <= 0.01f || into.Count < 4) return;
        float phase = Hash01(seed, 19, seed) * MathF.PI * 2f;
        float total = 0f;
        for (int i = 1; i < into.Count; i++)
        {
            float dx = into[i].X - into[i - 1].X, dz = into[i].Z - into[i - 1].Z;
            total += MathF.Sqrt(dx * dx + dz * dz);
        }
        if (total < 4f) return;

        float acc = 0f;
        for (int i = 1; i < into.Count - 1; i++)
        {
            float dx = into[i].X - into[i - 1].X, dz = into[i].Z - into[i - 1].Z;
            acc += MathF.Sqrt(dx * dx + dz * dz);
            float u = acc / total;
            float env = MathF.Sin(u * MathF.PI);
            env *= env;
            GetCurveNormal(into, i, out float nx, out float nz);
            float offset = MathF.Sin(acc * 0.13f + phase) * wobbleAmp * env;
            into[i] = (into[i].X + nx * offset, into[i].Z + nz * offset);
        }
    }

    private static void AppendSubdividedLine(List<(float X, float Z)> into, float ax, float az, float bx, float bz, float maxStep)
    {
        float dx = bx - ax, dz = bz - az;
        float len = MathF.Sqrt(dx * dx + dz * dz);
        if (len < 0.25f) return;
        int steps = Math.Max(1, (int)MathF.Ceiling(len / maxStep));
        for (int s = 1; s <= steps; s++)
        {
            float t = s / (float)steps;
            into.Add((ax + dx * t, az + dz * t));
        }
    }

    private static void GetCurveNormal(List<(float X, float Z)> pts, int i, out float nx, out float nz)
    {
        int prev = Math.Max(0, i - 1);
        int next = Math.Min(pts.Count - 1, i + 1);
        float dx = pts[next].X - pts[prev].X;
        float dz = pts[next].Z - pts[prev].Z;
        float len = MathF.Sqrt(dx * dx + dz * dz);
        if (len < 1e-4f) { nx = 1f; nz = 0f; return; }
        nx = -dz / len;
        nz = dx / len;
    }

    private static void StampSegment(
        float ax,
        float az,
        float bx,
        float bz,
        float halfW,
        float strength,
        float toneBias,
        float minX,
        float minZ,
        float invSpan,
        int seed)
    {
        float pad = halfW + 0.35f;
        float pad2 = pad * pad;
        float x0f = MathF.Min(ax, bx) - pad, x1f = MathF.Max(ax, bx) + pad;
        float z0f = MathF.Min(az, bz) - pad, z1f = MathF.Max(az, bz) + pad;
        int x0 = Math.Clamp((int)MathF.Floor((x0f - minX) * invSpan), 0, TexSize - 1);
        int x1 = Math.Clamp((int)MathF.Ceiling((x1f - minX) * invSpan), 0, TexSize - 1);
        int z0 = Math.Clamp((int)MathF.Floor((z0f - minZ) * invSpan), 0, TexSize - 1);
        int z1 = Math.Clamp((int)MathF.Ceiling((z1f - minZ) * invSpan), 0, TexSize - 1);
        float vx = bx - ax, vz = bz - az;
        float vv = MathF.Max(vx * vx + vz * vz, 1e-4f);
        for (int py = z0; py <= z1; py++)
        {
            float pz = minZ + (py + 0.5f) / invSpan;
            int row = py * TexSize;
            for (int px = x0; px <= x1; px++)
            {
                float wx = minX + (px + 0.5f) / invSpan;
                float t = Math.Clamp(((wx - ax) * vx + (pz - az) * vz) / vv, 0f, 1f);
                float dx = wx - (ax + vx * t), dz = pz - (az + vz * t);
                float dist2 = dx * dx + dz * dz;
                if (dist2 >= pad2) continue;

                // Subtle organic edge jitter keeps driven tracks from reading like ruler-straight lines.
                float jitter = (ValueNoise(wx * 0.45f, pz * 0.45f, seed) - 0.5f) * 0.28f;
                float effW = MathF.Max(0.22f, halfW * (1f + jitter));
                float d2 = dist2 / (effW * effW);
                if (d2 >= 1f) continue;

                float s = 1f - d2;
                float falloff = s * s * (3f - 2f * s);
                float w = falloff * strength;
                int idx = row + px;
                if (w > WearScratch[idx]) WearScratch[idx] = w;
                BlendTone(idx, toneBias * falloff);
            }
        }
    }

    private static void BlendTone(int idx, float tone)
    {
        // Strong negative tyre troughs always override positive dust berms so twin ruts stay sharp.
        if (tone < 0f)
        {
            if (tone < ToneScratch[idx]) ToneScratch[idx] = tone;
        }
        else if (ToneScratch[idx] >= 0f && tone > ToneScratch[idx])
        {
            ToneScratch[idx] = tone;
        }
    }

    private static Color SampleDirtTint(Vector3 worldLocal, out bool found)
    {
        found = false;
        if (!Physics.Raycast(worldLocal + Vector3.up * 20f, Vector3.down, out RaycastHit hit, 45f, PhysicsLayers.StaticsMask) ||
            hit.collider == null || !(hit.collider.TryGetComponent(out Renderer r) && r != null) ||
            r.sharedMaterial == null)
            return default;
        if (r.sharedMaterial.HasProperty(Core.Effects.ShaderIds.BaseColor))
        {
            Color c = r.sharedMaterial.GetColor(Core.Effects.ShaderIds.BaseColor);
            // Darken slightly into trampled earth matching the local biome.
            found = true;
            return new Color(Mathf.Lerp(c.r * 0.72f, 0.34f, 0.45f), Mathf.Lerp(c.g * 0.68f, 0.29f, 0.45f), Mathf.Lerp(c.b * 0.64f, 0.22f, 0.45f), 1f);
        }
        return default;
    }

    private static Shader ResolveLitShader()
    {
        // Prefer any active field-kit prop shader so ground wear never depends on retired/unused prefabs like OpsProp_hub_pad.
        if (SpaceBundleCache.TryGetPropMesh(OpsBaseLayout.PrefabName(OpsProp.TentLNet), out _, out Material[] mats, out _) &&
            TryFirstShader(mats, out Shader s))
            return s;
        for (int i = 0; i < OpsBaseVisual.Prefabs.Length; i++)
        {
            if (SpaceBundleCache.TryGetPropMesh(OpsBaseVisual.Prefabs[i], out _, out Material[] pm, out _) &&
                TryFirstShader(pm, out s))
                return s;
        }
        return SpaceBundleCache.OpsLitShader();
    }

    private static bool TryFirstShader(Material[] mats, out Shader shader)
    {
        if (mats != null)
        {
            for (int i = 0; i < mats.Length; i++)
            {
                if (mats[i] != null && mats[i].shader != null)
                {
                    shader = mats[i].shader;
                    return true;
                }
            }
        }
        shader = null;
        return false;
    }

    private static Material BuildMaterial(Texture2D albedo)
    {
        Shader shader = ResolveLitShader();
        var mat = new Material(shader) { name = "OpsBaseWearMat" };
        if (mat.HasProperty(Core.Effects.ShaderIds.BaseMap)) mat.SetTexture(Core.Effects.ShaderIds.BaseMap, albedo);
        if (mat.HasProperty(Core.Effects.ShaderIds.BaseColor)) mat.SetColor(Core.Effects.ShaderIds.BaseColor, Color.white);
        if (mat.HasProperty(Core.Effects.ShaderIds.Smoothness)) mat.SetFloat(Core.Effects.ShaderIds.Smoothness, 0.04f);
        if (mat.HasProperty(Core.Effects.ShaderIds.Metallic)) mat.SetFloat(Core.Effects.ShaderIds.Metallic, 0f);
        // Enable URP alpha-blended surface transparency so terrain bleeds cleanly through feathered wear edges.
        Core.Effects.MaterialPool.ConfigureTransparent(mat, zWrite: false);
        mat.renderQueue = (int)RenderQueue.Transparent - 25;
        AssetStore.UseGameShader(mat);
        return mat;
    }

    private static float EdgeFade(int i, int size)
    {
        float d = Math.Min(i, size - 1 - i) / (float)Math.Max(1, size / 12);
        return d >= 1f ? 1f : d;
    }

    private static float ValueNoise(float x, float z, int seed)
    {
        int ix = (int)MathF.Floor(x), iz = (int)MathF.Floor(z);
        float fx = x - ix, fz = z - iz;
        fx = fx * fx * (3f - 2f * fx);
        fz = fz * fz * (3f - 2f * fz);
        float a = Hash01(ix, iz, seed);
        float b = Hash01(ix + 1, iz, seed);
        float c = Hash01(ix, iz + 1, seed);
        float d = Hash01(ix + 1, iz + 1, seed);
        float ab = a + (b - a) * fx;
        float cd = c + (d - c) * fx;
        return ab + (cd - ab) * fz;
    }

    private static float Hash01(int x, int z, int seed)
    {
        uint h = (uint)(x * 374761393 + z * 668265263 + seed * 1442695041);
        h = (h ^ (h >> 13)) * 1274126177u;
        return ((h ^ (h >> 16)) & 0xFFFFFF) / 16777216f;
    }
}
