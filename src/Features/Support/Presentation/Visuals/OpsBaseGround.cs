using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Support.Domain;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Visuals;

/// <summary>
/// Terrain-draped temporary wear overlay for the open truck laager: small compacted earth clearings under the CP and
/// standing pads plus feathered twin tyre ruts along the branching dirt tracks. Zero concrete slabs, ring roads,
/// painted stalls, curbs or wall-base AO. Uses a compact 256² CPU mask built once per site/plot-set (never rebuilt
/// on module arrival, loss, field-work damage or repair), draped closely (+0.04 m) onto the native terrain mesh.
/// </summary>
internal static class OpsBaseGround
{
    private const int GridN = 40;
    private const int TexSize = 256;
    private const float LiftM = 0.055f;
    private const float EdgeSinkM = -0.22f;

    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
    private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
    private static readonly int MetallicId = Shader.PropertyToID("_Metallic");
    private static readonly List<(float X, float Z)> WaypointScratch = new List<(float X, float Z)>(8);

    // Reusable scratch buffer so rebuilding a site overlay doesn't allocate 256KB+ per event.
    private static readonly Color32[] PixelScratch = new Color32[TexSize * TexSize];
    private static readonly float[] WearScratch = new float[TexSize * TexSize];

    internal sealed class Surface
    {
        public GameObject Go;
        public Mesh Mesh;
        public Texture2D Albedo;
        public Material Material;

        public void Dispose()
        {
            if (Go != null) { UnityEngine.Object.Destroy(Go); Go = null; }
            if (Mesh != null) { UnityEngine.Object.Destroy(Mesh); Mesh = null; }
            if (Albedo != null) { UnityEngine.Object.Destroy(Albedo); Albedo = null; }
            if (Material != null) { UnityEngine.Object.Destroy(Material); Material = null; }
        }
    }

    internal static void Rebuild(OpsBaseWire w, IReadOnlyList<OpsPlot> plots, Transform root, ref Surface surface)
    {
        if (surface != null) { surface.Dispose(); surface = null; }
        if (plots == null || plots.Count == 0 || root == null) return;

        OpsBaseLayout.Bounds(plots, out float xl, out float xr, out float zr, out float zf);
        float minX = MathF.Min(xl, -24f) - 10f;
        float maxX = MathF.Max(xr, 24f) + 10f;
        float minZ = MathF.Min(zr, OpsBaseLayout.RearStageZ * 0.6f) - 8f;
        float maxZ = MathF.Max(zf, OpsBaseLayout.FrontExitZ * 0.6f) + 8f;
        float halfSpan = 0.5f * MathF.Max(maxX - minX, maxZ - minZ);
        float cx = 0.5f * (minX + maxX);
        float cz = 0.5f * (minZ + maxZ);

        Vector3 originLocal = OpsService.World(w.X, w.Z, w.Heading, 0f, 0f).ToLocalPosition();
        var terrain = new OpsTerrain(w.X, w.Z, w.Heading);
        Mesh mesh = BuildDrapedGrid(w, terrain, cx, cz, halfSpan, originLocal);
        Texture2D albedo = BuildWearTexture(w, plots, cx, cz, halfSpan);
        Material mat = BuildMaterial(albedo);

        var go = new GameObject("FOB_GroundSurface");
        Transform t = go.transform;
        t.SetParent(root, false);
        t.SetPositionAndRotation(originLocal, Quaternion.identity);

        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = mat;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = true;

        surface = new Surface
        {
            Go = go,
            Mesh = mesh,
            Albedo = albedo,
            Material = mat,
        };
    }

    private static Mesh BuildDrapedGrid(OpsBaseWire w, OpsTerrain terrain, float cx, float cz, float halfSpan, Vector3 originLocal)
    {
        int n = GridN;
        int vertCount = (n + 1) * (n + 1);
        var verts = new Vector3[vertCount];
        var uvs = new Vector2[vertCount];
        float step = (2f * halfSpan) / n;

        for (int iz = 0; iz <= n; iz++)
        {
            float v = iz / (float)n;
            float bz = cz - halfSpan + iz * step;
            bool borderZ = iz == 0 || iz == n;
            for (int ix = 0; ix <= n; ix++)
            {
                float u = ix / (float)n;
                float bx = cx - halfSpan + ix * step;
                bool border = borderZ || ix == 0 || ix == n;
                GlobalPosition gp = OpsService.World(w.X, w.Z, w.Heading, bx, bz);
                if (terrain != null && terrain.TryHeight(bx, bz, out float gy)) gp.y = gy;
                else if (MathF.Abs(gp.y) < 0.01f && MathF.Abs(originLocal.y) > 1f)
                {
                    Vector3 fallback = gp.ToLocalPosition() - originLocal;
                    fallback.y = border ? EdgeSinkM : LiftM;
                    int fIdx = iz * (n + 1) + ix;
                    verts[fIdx] = fallback;
                    uvs[fIdx] = new Vector2(u, v);
                    continue;
                }
                Vector3 local = gp.ToLocalPosition() - originLocal;
                local.y += border ? EdgeSinkM : LiftM;
                int idx = iz * (n + 1) + ix;
                verts[idx] = local;
                uvs[idx] = new Vector2(u, v);
            }
        }

        var tris = new int[n * n * 6];
        int ti = 0;
        for (int iz = 0; iz < n; iz++)
        {
            for (int ix = 0; ix < n; ix++)
            {
                int a = iz * (n + 1) + ix;
                int b = a + 1;
                int c = a + (n + 1);
                int d = c + 1;
                tris[ti++] = a;
                tris[ti++] = c;
                tris[ti++] = d;
                tris[ti++] = a;
                tris[ti++] = d;
                tris[ti++] = b;
            }
        }

        var mesh = new Mesh
        {
            name = "OpsBaseGround_" + w.Id,
            indexFormat = IndexFormat.UInt16,
        };
        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    private static Texture2D BuildWearTexture(OpsBaseWire w, IReadOnlyList<OpsPlot> plots, float cx, float cz, float halfSpan)
    {
        Array.Clear(WearScratch, 0, WearScratch.Length);
        float minX = cx - halfSpan;
        float minZ = cz - halfSpan;
        float span = 2f * halfSpan;
        float invSpan = TexSize / span;

        // 1. Irregular compacted earth clearing + subtle twin wheel-pad ruts under each standing pad & kit cluster.
        OpsPlot hub = plots[0];
        for (int i = 0; i < plots.Count; i++)
        {
            OpsPlot p = plots[i];
            StampEllipse(p.X, p.Z, 4.6f, 8.2f, p.Yaw, 0.78f, minX, minZ, invSpan);
            OpsBaseLayout.CargoSpot(in p, out float kx, out float kz);
            StampEllipse(kx, kz, 9.2f, 9.8f, p.Yaw, 0.64f, minX, minZ, invSpan);

            // Subtle worn foot/light-utility path tying close-band pads back to the Command Post.
            if (p.Ring == 1)
                StampSegment(hub.X, hub.Z, p.X, p.Z, 1.35f, 0.28f, minX, minZ, invSpan);

            // 2. Twin tyre-track ruts along the plot's real inbound/outbound branching dirt tracks.
            OpsBaseLayout.InboundWaypoints(plots, in p, WaypointScratch);
            StampTwinRuts(WaypointScratch, minX, minZ, invSpan, 0.66f);
            OpsBaseLayout.OutboundWaypoints(plots, in p, WaypointScratch);
            StampTwinRuts(WaypointScratch, minX, minZ, invSpan, 0.46f);
        }

        // Sample surrounding terrain biome hue softly so compacted earth blends into meadow/desert/ploughed fields.
        Color dirtBase = SampleDirtTint(w, out bool hasTint);
        if (!hasTint) dirtBase = new Color(0.32f, 0.27f, 0.21f, 1f);
        Color dirtDark = new Color(dirtBase.r * 0.68f, dirtBase.g * 0.66f, dirtBase.b * 0.62f, 1f);
        Color dirtLight = Color.Lerp(dirtBase, new Color(0.50f, 0.44f, 0.34f, 1f), 0.42f);

        int seed = w.Seed;
        for (int py = 0; py < TexSize; py++)
        {
            int row = py * TexSize;
            float bz = minZ + (py + 0.5f) / invSpan;
            float edgeY = EdgeFade(py, TexSize);
            for (int px = 0; px < TexSize; px++)
            {
                float wear = WearScratch[row + px];
                if (wear <= 0.01f) { PixelScratch[row + px] = new Color32(0, 0, 0, 0); continue; }
                float bx = minX + (px + 0.5f) / invSpan;
                float n = ValueNoise(bx * 0.26f, bz * 0.26f, seed);
                float n2 = ValueNoise(bx * 1.15f, bz * 1.15f, seed + 17);
                float n3 = ValueNoise(bx * 3.10f, bz * 3.10f, seed + 53);
                float alpha = Mathf.Clamp01((wear * (0.72f + 0.44f * n) - 0.12f) * 1.38f) * edgeY * EdgeFade(px, TexSize);
                if (alpha <= 0.01f) { PixelScratch[row + px] = new Color32(0, 0, 0, 0); continue; }
                Color mid = Color.Lerp(dirtBase, dirtLight, Mathf.Clamp01(0.20f + 0.52f * n2 + 0.22f * n3));
                Color col = Color.Lerp(mid, dirtDark, Mathf.Clamp01((wear - 0.38f) * 1.35f));
                PixelScratch[row + px] = new Color32(
                    (byte)Mathf.Clamp(Mathf.RoundToInt(col.r * 255f), 0, 255),
                    (byte)Mathf.Clamp(Mathf.RoundToInt(col.g * 255f), 0, 255),
                    (byte)Mathf.Clamp(Mathf.RoundToInt(col.b * 255f), 0, 255),
                    (byte)Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255));
            }
        }

        var tex = new Texture2D(TexSize, TexSize, TextureFormat.RGBA32, mipChain: true)
        {
            name = "OpsBaseWear_" + w.Id,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
        };
        tex.SetPixels32(PixelScratch);
        tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
        return tex;
    }

    private static void StampEllipse(float cx, float cz, float rx, float rz, float yawDeg, float strength, float minX, float minZ, float invSpan)
    {
        float maxR = MathF.Max(rx, rz) + 2f;
        int x0 = Math.Clamp((int)MathF.Floor((cx - maxR - minX) * invSpan), 0, TexSize - 1);
        int x1 = Math.Clamp((int)MathF.Ceiling((cx + maxR - minX) * invSpan), 0, TexSize - 1);
        int z0 = Math.Clamp((int)MathF.Floor((cz - maxR - minZ) * invSpan), 0, TexSize - 1);
        int z1 = Math.Clamp((int)MathF.Ceiling((cz + maxR - minZ) * invSpan), 0, TexSize - 1);
        float r = yawDeg * (MathF.PI / 180f), c = MathF.Cos(r), s = MathF.Sin(r);
        for (int py = z0; py <= z1; py++)
        {
            float bz = minZ + (py + 0.5f) / invSpan - cz;
            int row = py * TexSize;
            for (int px = x0; px <= x1; px++)
            {
                float bx = minX + (px + 0.5f) / invSpan - cx;
                float lx = (bx * c - bz * s) / rx;
                float lz = (bx * s + bz * c) / rz;
                float d2 = lx * lx + lz * lz;
                if (d2 >= 1f) continue;
                float w = (1f - d2) * strength;
                if (w > WearScratch[row + px]) WearScratch[row + px] = w;
            }
        }
    }

    private static void StampTwinRuts(List<(float X, float Z)> wps, float minX, float minZ, float invSpan, float strength)
    {
        const float halfTrack = 1.15f;
        const float rutWidth = 1.05f;
        for (int i = 0; i < wps.Count - 1; i++)
        {
            float ax = wps[i].X, az = wps[i].Z;
            float bx = wps[i + 1].X, bz = wps[i + 1].Z;
            float dx = bx - ax, dz = bz - az;
            float len = MathF.Sqrt(dx * dx + dz * dz);
            if (len < 0.5f) continue;
            float nx = -dz / len, nz = dx / len;
            StampSegment(ax - nx * halfTrack, az - nz * halfTrack, bx - nx * halfTrack, bz - nz * halfTrack, rutWidth, strength, minX, minZ, invSpan);
            StampSegment(ax + nx * halfTrack, az + nz * halfTrack, bx + nx * halfTrack, bz + nz * halfTrack, rutWidth, strength, minX, minZ, invSpan);
            StampSegment(ax, az, bx, bz, 2.2f, strength * 0.34f, minX, minZ, invSpan);
        }
    }

    private static void StampSegment(float ax, float az, float bx, float bz, float halfW, float strength, float minX, float minZ, float invSpan)
    {
        float x0f = MathF.Min(ax, bx) - halfW, x1f = MathF.Max(ax, bx) + halfW;
        float z0f = MathF.Min(az, bz) - halfW, z1f = MathF.Max(az, bz) + halfW;
        int x0 = Math.Clamp((int)MathF.Floor((x0f - minX) * invSpan), 0, TexSize - 1);
        int x1 = Math.Clamp((int)MathF.Ceiling((x1f - minX) * invSpan), 0, TexSize - 1);
        int z0 = Math.Clamp((int)MathF.Floor((z0f - minZ) * invSpan), 0, TexSize - 1);
        int z1 = Math.Clamp((int)MathF.Ceiling((z1f - minZ) * invSpan), 0, TexSize - 1);
        float vx = bx - ax, vz = bz - az;
        float vv = MathF.Max(vx * vx + vz * vz, 1e-4f);
        float invW2 = 1f / (halfW * halfW);
        for (int py = z0; py <= z1; py++)
        {
            float pz = minZ + (py + 0.5f) / invSpan;
            int row = py * TexSize;
            for (int px = x0; px <= x1; px++)
            {
                float wx = minX + (px + 0.5f) / invSpan;
                float t = Math.Clamp(((wx - ax) * vx + (pz - az) * vz) / vv, 0f, 1f);
                float dx = wx - (ax + vx * t), dz = pz - (az + vz * t);
                float d2 = (dx * dx + dz * dz) * invW2;
                if (d2 >= 1f) continue;
                float w = (1f - d2) * strength;
                if (w > WearScratch[row + px]) WearScratch[row + px] = w;
            }
        }
    }

    private static Color SampleDirtTint(OpsBaseWire w, out bool found)
    {
        found = false;
        Vector3 worldLocal = OpsService.World(w.X, w.Z, w.Heading, 0f, 0f).ToLocalPosition();
        if (!Physics.Raycast(worldLocal + Vector3.up * 20f, Vector3.down, out RaycastHit hit, 45f) ||
            hit.collider == null || !(hit.collider.TryGetComponent(out Renderer r) && r != null) ||
            r.sharedMaterial == null)
            return default;
        if (r.sharedMaterial.HasProperty(BaseColorId))
        {
            Color c = r.sharedMaterial.GetColor(BaseColorId);
            // Darken slightly into trampled earth matching the local biome.
            found = true;
            return new Color(Mathf.Lerp(c.r * 0.72f, 0.34f, 0.45f), Mathf.Lerp(c.g * 0.68f, 0.29f, 0.45f), Mathf.Lerp(c.b * 0.64f, 0.22f, 0.45f), 1f);
        }
        return default;
    }

    private static Material BuildMaterial(Texture2D albedo)
    {
        Shader shader = SpaceBundleCache.OpsLitShader();
        var mat = new Material(shader) { name = "OpsBaseWearMat" };
        if (mat.HasProperty(BaseMapId)) mat.SetTexture(BaseMapId, albedo);
        if (mat.HasProperty(BaseColorId)) mat.SetColor(BaseColorId, Color.white);
        if (mat.HasProperty(SmoothnessId)) mat.SetFloat(SmoothnessId, 0.04f);
        if (mat.HasProperty(MetallicId)) mat.SetFloat(MetallicId, 0f);
        // Enable URP alpha-blended surface transparency so terrain bleeds cleanly through feathered wear edges.
        if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
        if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);
        if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
        mat.SetOverrideTag("RenderType", "Transparent");
        mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
        mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
        mat.renderQueue = (int)RenderQueue.Transparent - 25;
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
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
