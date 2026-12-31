using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// The shapes of the void and of the ground it takes: rocks cut flat on every side that do not touch, tied together with sinew, and hearts
/// that hang in cords. The same language as the bodies of its units (<see cref="FoldBodies"/>).
/// Vertex colour tells the shader what it is: red glows, green is pale and worn, blue sinks into the dark, alpha 0 is tissue.
/// </summary>
internal static class FoldMeshKit
{
    private const int PlateauVariants = 3;

    private static Mesh apertureTear;
    private static Mesh mistDisc;
    private static Mesh[] plateaus;
    private static Mesh[] bleedSlabs;
    private static Mesh geodesicRing;
    private static Mesh ceilingMonolith;
    private static Mesh floatingSlab;
    private static Mesh anchorBase;
    private static Mesh anchorHeart;
    private static Mesh anchorClaw;
    private static Mesh anchorStones;
    private static Mesh outerPylon;
    private static Mesh bleedPrism;
    private static Mesh debrisShard;

    internal static Mesh ApertureTear => apertureTear != null ? apertureTear : (apertureTear = BuildApertureTear());
    internal static Mesh MistDisc => mistDisc != null ? mistDisc : (mistDisc = BuildMistDisc());
    internal static Mesh GeodesicRing => geodesicRing != null ? geodesicRing : (geodesicRing = BuildRing());
    internal static Mesh CeilingMonolith => ceilingMonolith != null ? ceilingMonolith : (ceilingMonolith = BuildHangingRock());
    internal static Mesh FloatingSlab => floatingSlab != null ? floatingSlab : (floatingSlab = BuildFloatingRock());
    internal static Mesh AnchorBase => anchorBase != null ? anchorBase : (anchorBase = BuildAnchorBase());
    internal static Mesh AnchorHeart => anchorHeart != null ? anchorHeart : (anchorHeart = BuildAnchorHeart());
    internal static Mesh AnchorClaw => anchorClaw != null ? anchorClaw : (anchorClaw = BuildAnchorClaw());
    internal static Mesh AnchorStones => anchorStones != null ? anchorStones : (anchorStones = BuildAnchorStones());
    internal static Mesh OuterPylon => outerPylon != null ? outerPylon : (outerPylon = BuildOuterPylon());
    internal static Mesh BleedPrism => bleedPrism != null ? bleedPrism : (bleedPrism = BuildBleedMarker());
    internal static Mesh DebrisShard => debrisShard != null ? debrisShard : (debrisShard = BuildDebrisRock());

    internal static Mesh Plateau(int variant)
    {
        if (plateaus == null) plateaus = new Mesh[PlateauVariants];
        int idx = ((variant % PlateauVariants) + PlateauVariants) % PlateauVariants;
        if (plateaus[idx] == null) plateaus[idx] = BuildIsland(idx);
        return plateaus[idx];
    }

    internal static Mesh BleedSlab(int variant)
    {
        if (bleedSlabs == null) bleedSlabs = new Mesh[PlateauVariants];
        int idx = ((variant % PlateauVariants) + PlateauVariants) % PlateauVariants;
        if (bleedSlabs[idx] == null) bleedSlabs[idx] = BuildGroundRocks(idx);
        return bleedSlabs[idx];
    }

    internal static void Release()
    {
        DestroyMesh(ref apertureTear);
        DestroyMesh(ref mistDisc);
        DestroyMesh(ref geodesicRing);
        DestroyMesh(ref ceilingMonolith);
        DestroyMesh(ref floatingSlab);
        DestroyMesh(ref anchorBase);
        DestroyMesh(ref anchorHeart);
        DestroyMesh(ref anchorClaw);
        DestroyMesh(ref anchorStones);
        DestroyMesh(ref outerPylon);
        DestroyMesh(ref bleedPrism);
        DestroyMesh(ref debrisShard);
        if (plateaus != null)
        {
            for (int i = 0; i < plateaus.Length; i++) DestroyMesh(ref plateaus[i]);
            plateaus = null;
        }
        if (bleedSlabs != null)
        {
            for (int i = 0; i < bleedSlabs.Length; i++) DestroyMesh(ref bleedSlabs[i]);
            bleedSlabs = null;
        }
    }

    internal static void DestroyMesh(ref Mesh mesh)
    {
        if (mesh != null) Object.Destroy(mesh);
        mesh = null;
    }

    private static readonly Color Worn = new Color(0f, 0.95f, 0f, 1f), Side = new Color(0f, 0.30f, 0.05f, 1f), Low = new Color(0f, 0.08f, 0.85f, 1f);
    private static readonly Color Flesh = new Color(0f, 0f, 0.10f, 0f), Glow = new Color(1f, 0f, 0f, 1f);

    private sealed class RockBuilder
    {
        private readonly List<Vector3> verts = new List<Vector3>(2048);
        private readonly List<Vector3> norms = new List<Vector3>(2048);
        private readonly List<Vector2> uvs = new List<Vector2>(2048);
        private readonly List<Color> cols = new List<Color>(2048);
        private readonly List<int>[] subs;

        public RockBuilder(int submeshes = 1)
        {
            subs = new List<int>[submeshes];
            for (int i = 0; i < submeshes; i++) subs[i] = new List<int>(2048);
        }

        private void Add(Vector3 at, Vector3 normal, Vector2 uv, Color color, int submesh)
        {
            subs[submesh].Add(verts.Count);
            verts.Add(at); norms.Add(normal); uvs.Add(uv); cols.Add(color);
        }

        /// <summary>One rock. It is cut level at `lid` of its half height (above 1: not at all), and narrows downward by `taper`.</summary>
        public void Rock(Vector3 at, Vector3 half, Quaternion turn, int seed, float lid = 2f, float taper = 0f, int cuts = 18, int submesh = 0)
        {
            Vector3 Place(Vector3 p)
            {
                float k = 1f - taper * Mathf.Clamp01((0.35f - p.y) / 1.3f);
                return at + turn * Vector3.Scale(new Vector3(p.x * k, p.y, p.z * k), half);
            }
            Color Shade(Vector3 p, bool top) => top ? Worn : Color.Lerp(Side, Low, Mathf.Clamp01(0.25f - (turn * p).y * 0.75f));
            foreach ((Vector3 n, List<Vector3> face) in FoldBodies.Faces(seed, cuts, lid))
            {
                Vector3 middle = Vector3.zero;
                for (int i = 0; i < face.Count; i++) middle += face[i] / face.Count;
                Vector3 c = Place(middle), across = Vector3.Cross(Place(face[1]) - Place(face[0]), c - Place(face[0]));
                bool flip = Vector3.Dot(across, c - at) < 0f;
                bool top = across.sqrMagnitude > 0f && (flip ? -across : across).normalized.y > 0.72f;
                for (int i = 0; i < face.Count; i++)
                {
                    Vector3 a = face[i], b = face[(i + 1) % face.Count];
                    if (flip) (a, b) = (b, a);
                    Vector3 pa = Place(a), pb = Place(b), normal = Vector3.Cross(pb - pa, c - pa).normalized;
                    // How far in from the edge: the shader chips the edges pale.
                    Add(pa, normal, Vector2.zero, Shade(a, top), submesh);
                    Add(pb, normal, Vector2.zero, Shade(b, top), submesh);
                    Add(c, normal, new Vector2(0f, 1f), Shade(middle, top), submesh);
                }
            }
        }

        /// <summary>Three strands twisted together that spread where they grip the rock.</summary>
        public void Sinew(Vector3 a, Vector3 b, float radius, int submesh = 0)
        {
            Vector3 along = b - a, side = Vector3.Cross(along, Mathf.Abs(along.normalized.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            Vector3 other = Vector3.Cross(along, side).normalized;
            for (int s = 0; s < 3; s++)
            {
                float twist = s * 2.094f, thick = s == 0 ? 0.62f : 0.46f;
                Tube(9, 5, k =>
                {
                    float grip = Mathf.Pow(Mathf.Abs(k * 2f - 1f), 3f), at = twist + k * 3.4f;
                    return a + along * k + (side * Mathf.Cos(at) + other * Mathf.Sin(at)) * (radius * Mathf.Lerp(0.42f, 1.25f, grip));
                }, k => radius * thick * Mathf.Lerp(0.75f, 1.5f, Mathf.Pow(Mathf.Abs(k * 2f - 1f), 3f)), Flesh, submesh);
            }
        }

        public void Tube(int steps, int sides, Func<float, Vector3> path, Func<float, float> radius, Color color, int submesh)
        {
            (Vector3 at, Vector3 normal) Point(int k, int i)
            {
                float t = k / (float)steps, a = i * Mathf.PI * 2f / sides;
                Vector3 along = (path(t + 0.01f) - path(t - 0.01f)).normalized;
                Vector3 u = Vector3.Cross(along, Mathf.Abs(along.y) < 0.95f ? Vector3.up : Vector3.right).normalized;
                Vector3 n = u * Mathf.Cos(a) + Vector3.Cross(along, u) * Mathf.Sin(a);
                return (path(t) + n * radius(t), n);
            }
            Surface(steps, sides, Point, color, submesh);
        }

        /// <summary>Lobes and folds of a muscle.</summary>
        public void Heart(Vector3 at, Vector3 half, int submesh)
        {
            Vector3 Lobe(float row, float turn)
            {
                float a = turn * Mathf.PI * 2f, b = Mathf.PI * Mathf.Clamp(row, 0.001f, 0.999f);
                var d = new Vector3(Mathf.Sin(b) * Mathf.Cos(a), Mathf.Cos(b), Mathf.Sin(b) * Mathf.Sin(a));
                float fold = 1f - 0.20f * Mathf.Pow(Mathf.Abs(Mathf.Sin(a * 1.5f + d.y * 1.8f)), 0.35f) + 0.12f * Mathf.Sin(d.x * 5f + d.y * 4f) * Mathf.Sin(d.z * 5f);
                return Vector3.Scale(d * fold, half);
            }
            const int rows = 20, around = 30;
            (Vector3, Vector3) Point(int k, int i)
            {
                float r = k / (float)rows, t = i / (float)around;
                Vector3 p = Lobe(r, t), n = Vector3.Cross(Lobe(r + 0.01f, t) - Lobe(r - 0.01f, t), Lobe(r, t + 0.01f) - Lobe(r, t - 0.01f)).normalized;
                return (at + p, Vector3.Dot(n, p) < 0f ? -n : n);
            }
            Surface(rows, around, Point, Flesh, submesh);
        }

        // A smooth skin over a grid. Each triangle is turned to face the way its normals do.
        private void Surface(int steps, int sides, Func<int, int, (Vector3 At, Vector3 Normal)> point, Color color, int submesh)
        {
            void Tri((Vector3 At, Vector3 Normal) a, (Vector3 At, Vector3 Normal) b, (Vector3 At, Vector3 Normal) c, float k0, float k1, float k2)
            {
                if (Vector3.Dot(Vector3.Cross(b.At - a.At, c.At - a.At), a.Normal + b.Normal + c.Normal) < 0f) { (b, c) = (c, b); (k1, k2) = (k2, k1); }
                Add(a.At, a.Normal, new Vector2(1f, k0), color, submesh);
                Add(b.At, b.Normal, new Vector2(1f, k1), color, submesh);
                Add(c.At, c.Normal, new Vector2(1f, k2), color, submesh);
            }
            for (int k = 0; k < steps; k++)
                for (int i = 0; i < sides; i++)
                {
                    float near = k / (float)steps, far = (k + 1) / (float)steps;
                    var a = point(k, i); var b = point(k, i + 1); var c = point(k + 1, i); var d = point(k + 1, i + 1);
                    Tri(a, b, c, near, near, far);
                    Tri(b, d, c, near, far, far);
                }
        }

        public Mesh Build(string name)
        {
            var mesh = new Mesh { name = name };
            if (verts.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(cols);
            mesh.subMeshCount = subs.Length;
            for (int i = 0; i < subs.Length; i++) mesh.SetTriangles(subs[i], i);
            mesh.RecalculateBounds();
            return mesh;
        }
    }

    // ---- 1. Chiseled Vertical Geometric Diamond Aperture Tear ----------------------------------------------
    // Matches FoldAperture.shader contract: clean single-layer double-sided gently concave plane with uv in [0,1]^2.
    private static Mesh BuildApertureTear()
    {
        const int cols = 8, rows = 12;
        var verts = new Vector3[(cols + 1) * (rows + 1)];
        var norms = new Vector3[verts.Length];
        var uvs = new Vector2[verts.Length];
        var tris = new int[cols * rows * 6];

        for (int y = 0; y <= rows; y++)
        {
            float v = y / (float)rows;
            float py = (v * 2f - 1f) * 1.48f;
            for (int x = 0; x <= cols; x++)
            {
                float u = x / (float)cols;
                float px = (u * 2f - 1f) * 0.96f;
                float nx = u * 2f - 1f, ny = v * 2f - 1f;
                float r2 = Mathf.Clamp01(nx * nx + ny * ny);
                float bowZ = -0.10f * (1f - r2);
                int i = y * (cols + 1) + x;
                verts[i] = new Vector3(px, py, bowZ);
                norms[i] = Vector3.forward;
                uvs[i] = new Vector2(u, v);
            }
        }

        int t = 0;
        for (int y = 0; y < rows; y++)
        {
            for (int x = 0; x < cols; x++)
            {
                int i = y * (cols + 1) + x;
                tris[t++] = i;
                tris[t++] = i + cols + 1;
                tris[t++] = i + 1;
                tris[t++] = i + 1;
                tris[t++] = i + cols + 1;
                tris[t++] = i + cols + 2;
            }
        }

        var mesh = new Mesh { name = "FoldApertureDiamond" };
        mesh.vertices = verts;
        mesh.normals = norms;
        mesh.uv = uvs;
        mesh.triangles = tris;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    // Horizontal circular mist deck (radius=1, uv centered at (0.5, 0.5) for Boscali/FoldMist radial fade).
    private static Mesh BuildMistDisc()
    {
        const int segs = 32;
        var verts = new Vector3[segs + 1];
        var norms = new Vector3[segs + 1];
        var uvs = new Vector2[segs + 1];
        var tris = new int[segs * 3];
        verts[0] = Vector3.zero;
        norms[0] = Vector3.up;
        uvs[0] = new Vector2(0.5f, 0.5f);
        for (int i = 0; i < segs; i++)
        {
            float a = i * (Mathf.PI * 2f / segs);
            float c = Mathf.Cos(a), s = Mathf.Sin(a);
            verts[i + 1] = new Vector3(c, 0f, s);
            norms[i + 1] = Vector3.up;
            uvs[i + 1] = new Vector2(0.5f + c * 0.5f, 0.5f + s * 0.5f);
            int next = (i + 1) % segs;
            tris[i * 3] = 0;
            tris[i * 3 + 1] = next + 1;
            tris[i * 3 + 2] = i + 1;
        }
        var mesh = new Mesh { name = "FoldMistDisc" };
        mesh.vertices = verts;
        mesh.normals = norms;
        mesh.uv = uvs;
        mesh.triangles = tris;
        mesh.RecalculateBounds();
        return mesh;
    }

    // ---- The void ---------------------------------------------------------------------------------------------------------

    private static Vector3 Around(float degrees, float radius, float y) =>
        new Vector3(Mathf.Cos(degrees * Mathf.Deg2Rad) * radius, y, Mathf.Sin(degrees * Mathf.Deg2Rad) * radius);

    private static float Vary(int seed, float low, float high) => Mathf.Lerp(low, high, Hash01(seed));

    // An island: level on top at y = 0 out to at least 0.6, crags along the rim, and stones that hang below on sinew.
    private static Mesh BuildIsland(int variant)
    {
        var b = new RockBuilder();
        int seed = 101 + variant * 57;
        // Broken in two well off the middle, where an anchor may stand.
        bool split = variant != 1;
        Quaternion q = Quaternion.Euler(0f, variant == 0 ? 0f : 140f, 0f);
        b.Rock(q * new Vector3(split ? -0.08f : 0f, -0.14f, 0f), new Vector3(split ? 0.96f : 1.04f, 0.66f, 1.02f), q * Quaternion.Euler(0f, seed, 0f), seed, lid: 0.212f, taper: 0.55f, cuts: 34);
        if (split)
        {
            b.Rock(q * new Vector3(1.04f, -0.24f, 0.05f), new Vector3(0.30f, 0.46f, 0.62f), q * Quaternion.Euler(0f, 8f, 7f), seed + 1, lid: 0.35f, taper: 0.5f, cuts: 24);
            for (int i = 0; i < 4; i++)
            {
                float z = -0.36f + i * 0.24f, y = -0.16f - Vary(seed + i, 0f, 0.20f);
                b.Sinew(q * new Vector3(0.52f, y - 0.05f, z), q * new Vector3(0.92f, y, z + 0.06f), 0.040f);
            }
        }
        for (int i = 0; i < 7; i++)
        {
            int r = seed + i * 13;
            float turn = i * 51.4f + Vary(r, -14f, 14f);
            float up = i % 3 == 0 ? Vary(r + 1, 0.06f, 0.16f) : Vary(r + 1, -0.24f, -0.06f);
            b.Rock(Around(turn, Vary(r + 2, 0.88f, 0.98f), up - 0.22f), new Vector3(Vary(r + 3, 0.15f, 0.25f), Vary(r + 4, 0.26f, 0.46f), Vary(r + 5, 0.14f, 0.24f)),
                Quaternion.Euler(Vary(r + 6, -12f, 12f), -turn, Vary(r + 7, -14f, 14f)), r, taper: 0.4f, cuts: 16);
        }
        for (int i = 0; i < 5; i++)
        {
            int r = seed + 200 + i * 17;
            float turn = i * 72f + Vary(r, -20f, 20f), out0 = Vary(r + 1, 0.20f, 0.55f), drop = Vary(r + 2, 0.95f, 1.40f);
            Vector3 stone = Around(turn, out0 + 0.08f, -drop);
            if (i < 3)
            {
                b.Rock(Around(turn, out0, -0.72f), new Vector3(0.20f, 0.50f, 0.18f), Quaternion.Euler(Vary(r + 3, -9f, 9f), turn, Vary(r + 4, -9f, 9f)), r, taper: 0.85f, cuts: 15);
                continue;
            }
            b.Rock(stone, new Vector3(0.13f, 0.19f, 0.12f), Quaternion.Euler(10f, turn, -12f), r, taper: 0.3f, cuts: 16);
            b.Sinew(Around(turn, out0 * 0.8f, -0.45f), stone + Vector3.up * 0.08f, 0.045f);
        }
        return b.Build("FoldIsland_" + variant);
    }

    // A ring of rocks that a pilot flies through (bore 0.78), held by the sinew between them, with a thread of light round the inside.
    private static Mesh BuildRing()
    {
        const int count = 13;
        var b = new RockBuilder(2);
        for (int i = 0; i < count; i++)
        {
            float turn = i * 360f / count, wide = Vary(i * 7 + 3, 0.15f, 0.215f), deep = Vary(i * 7 + 4, 0.10f, 0.165f);
            Vector3 At(float degrees, float radius) => new Vector3(Mathf.Cos(degrees * Mathf.Deg2Rad), Mathf.Sin(degrees * Mathf.Deg2Rad), 0f) * radius;
            b.Rock(At(turn, 0.82f + deep), new Vector3(deep, wide, Vary(i * 7 + 5, 0.08f, 0.13f)), Quaternion.Euler(0f, 0f, turn), 311 + i, cuts: 17);
            float next = turn + 360f / count;
            for (int k = -1; k <= 1; k += 2)
                b.Sinew(At(turn + 6f, 0.92f) + Vector3.forward * (0.035f * k), At(next - 6f, 0.92f) + Vector3.forward * (0.030f * k), 0.017f);
        }
        b.Tube(52, 5, t => new Vector3(Mathf.Cos(t * Mathf.PI * 2f), Mathf.Sin(t * Mathf.PI * 2f), 0f) * (0.815f + 0.010f * Mathf.Sin(t * Mathf.PI * 26f)), _ => 0.0075f, Glow, 1);
        return b.Build("FoldRing");
    }

    // Hangs from y = 0 to y = -1: a sheaf of long stones, and one that dangles from it.
    private static Mesh BuildHangingRock()
    {
        var b = new RockBuilder();
        b.Rock(new Vector3(0f, -0.38f, 0f), new Vector3(0.38f, 0.46f, 0.36f), Quaternion.Euler(0f, 20f, 3f), 401, taper: 0.88f, cuts: 26);
        b.Rock(new Vector3(0.29f, -0.27f, 0.12f), new Vector3(0.19f, 0.34f, 0.20f), Quaternion.Euler(-5f, 70f, 6f), 402, taper: 0.85f);
        b.Rock(new Vector3(-0.27f, -0.32f, -0.13f), new Vector3(0.18f, 0.38f, 0.19f), Quaternion.Euler(5f, 130f, -6f), 403, taper: 0.88f);
        b.Rock(new Vector3(-0.08f, -0.22f, 0.30f), new Vector3(0.17f, 0.26f, 0.16f), Quaternion.Euler(-8f, 200f, 0f), 404, taper: 0.8f);
        b.Rock(new Vector3(0.04f, -0.92f, 0.02f), new Vector3(0.08f, 0.085f, 0.08f), Quaternion.Euler(9f, 40f, 12f), 405, taper: 0.5f);
        b.Sinew(new Vector3(0.02f, -0.70f, 0f), new Vector3(0.04f, -0.88f, 0.02f), 0.026f);
        b.Sinew(new Vector3(0.26f, -0.44f, 0.10f), new Vector3(0.05f, -0.58f, 0.02f), 0.022f);
        b.Sinew(new Vector3(-0.25f, -0.50f, -0.11f), new Vector3(-0.03f, -0.64f, -0.01f), 0.022f);
        return b.Build("FoldHangingRock");
    }

    // Cover in the air: two standing stones, one held over the other. Fills -0.5 to 0.5.
    private static Mesh BuildFloatingRock()
    {
        var b = new RockBuilder();
        b.Rock(new Vector3(-0.05f, -0.22f, 0f), new Vector3(0.44f, 0.30f, 0.46f), Quaternion.Euler(0f, 0f, 5f), 501, taper: 0.75f, cuts: 24);
        b.Rock(new Vector3(0.05f, 0.24f, 0.02f), new Vector3(0.36f, 0.27f, 0.38f), Quaternion.Euler(180f, 40f, 8f), 502, taper: 0.6f, cuts: 22);
        b.Rock(new Vector3(0.38f, 0.02f, -0.20f), new Vector3(0.13f, 0.12f, 0.15f), Quaternion.Euler(10f, 80f, 20f), 503);
        b.Rock(new Vector3(-0.36f, 0.13f, 0.22f), new Vector3(0.11f, 0.09f, 0.13f), Quaternion.Euler(-10f, 10f, -15f), 504);
        for (int i = 0; i < 5; i++) b.Sinew(Around(i * 72f + 15f, 0.21f, -0.02f), Around(i * 72f + 30f, 0.17f, 0.10f), 0.030f);
        b.Sinew(new Vector3(0.18f, -0.02f, -0.08f), new Vector3(0.36f, 0.01f, -0.18f), 0.024f);
        b.Sinew(new Vector3(-0.18f, 0.12f, 0.12f), new Vector3(-0.34f, 0.13f, 0.21f), 0.022f);
        return b.Build("FoldFloatingRock");
    }

    // ---- An anchor: a heart hung in cords over a broken stone, inside a claw of rock -----------------------------------------

    private static Mesh BuildAnchorBase()
    {
        var b = new RockBuilder();
        b.Rock(new Vector3(0f, -0.16f, 0f), new Vector3(0.72f, 0.42f, 0.70f), Quaternion.identity, 601, lid: 0.55f, taper: -0.2f, cuts: 26);
        for (int i = 0; i < 6; i++)
        {
            float turn = i * 60f + Vary(i + 610, -9f, 9f), tall = i % 2 == 0 ? 0.62f : 0.36f;
            // They lean in over the middle, and the cords spring from their tips.
            b.Rock(Around(turn, 0.98f, tall * 0.35f), new Vector3(0.20f, tall, 0.24f), Quaternion.Euler(0f, -turn, 0f) * Quaternion.Euler(0f, 0f, 20f + 180f), 611 + i, taper: 0.7f);
            b.Sinew(Around(turn, 0.80f, tall * 0.95f), Around(turn + 14f, 0.12f, 1.62f), 0.045f);
        }
        return b.Build("FoldAnchorBase");
    }

    private static Mesh BuildAnchorHeart()
    {
        var b = new RockBuilder(2);
        b.Heart(Vector3.zero, new Vector3(0.46f, 0.50f, 0.46f), 1);
        for (int i = 0; i < 4; i++)
        {
            float turn = i * 90f + 20f, y = (i & 1) == 0 ? 0.20f : -0.22f;
            b.Rock(Around(turn, 0.70f, y), new Vector3(0.09f, 0.25f, 0.15f), Quaternion.Euler(0f, -turn, (i & 1) == 0 ? 12f : -12f), 651 + i, cuts: 20);
            b.Sinew(Around(turn, 0.36f, y * 0.8f), Around(turn, 0.66f, y), 0.06f);
        }
        return b.Build("FoldAnchorHeart");
    }

    private static Mesh BuildAnchorClaw()
    {
        var b = new RockBuilder();
        for (int i = 0; i < 4; i++)
        {
            float turn = i * 90f + 45f;
            Quaternion facing = Quaternion.Euler(0f, -turn, 0f);
            // Point up and leaning out above, point down below.
            b.Rock(Around(turn, 1.02f, 0.70f), new Vector3(0.12f, 0.74f, 0.17f), facing * Quaternion.Euler(0f, 0f, 180f - 11f), 671 + i, taper: 0.9f, cuts: 20);
            b.Rock(Around(turn, 0.96f, -0.50f), new Vector3(0.11f, 0.42f, 0.19f), facing * Quaternion.Euler(0f, 0f, -9f), 681 + i, taper: 0.9f);
            b.Sinew(Around(turn, 0.97f, 0.12f), Around(turn, 0.96f, -0.20f), 0.045f);
        }
        return b.Build("FoldAnchorClaw");
    }

    private static Mesh BuildAnchorStones()
    {
        var b = new RockBuilder();
        for (int i = 0; i < 9; i++)
        {
            float size = Vary(i + 700, 0.045f, 0.11f);
            b.Rock(Around(i * 40f + Vary(i + 710, -12f, 12f), Vary(i + 720, 1.25f, 1.60f), Vary(i + 730, -0.35f, 0.45f)),
                new Vector3(size, size * 1.35f, size * 0.85f), Quaternion.Euler(i * 40f, i * 70f, 0f), 701 + i, cuts: 14);
        }
        return b.Build("FoldAnchorStones");
    }

    // ---- What it puts on the ground outside ----------------------------------------------------------------------------------

    // y = 0 is the ground; the heart hangs at 0.69 between the foot and the spike.
    private static Mesh BuildOuterPylon()
    {
        var b = new RockBuilder(2);
        b.Rock(new Vector3(0f, 0.04f, 0f), new Vector3(0.34f, 0.34f, 0.32f), Quaternion.Euler(0f, 0f, 180f), 801, taper: 0.45f, cuts: 22);
        b.Rock(new Vector3(0.30f, 0f, 0.10f), new Vector3(0.14f, 0.22f, 0.16f), Quaternion.Euler(0f, 30f, 168f), 802, taper: 0.6f);
        b.Rock(new Vector3(-0.24f, -0.02f, -0.18f), new Vector3(0.15f, 0.20f, 0.14f), Quaternion.Euler(0f, 80f, 195f), 803, taper: 0.6f);
        b.Rock(new Vector3(0f, 1.16f, 0f), new Vector3(0.17f, 0.36f, 0.16f), Quaternion.Euler(0f, 20f, 180f), 804, taper: 0.9f, cuts: 22);
        b.Heart(new Vector3(0f, 0.69f, 0f), new Vector3(0.13f, 0.15f, 0.13f), 1);
        for (int i = 0; i < 3; i++)
        {
            float turn = i * 120f + 20f;
            b.Sinew(Around(turn, 0.13f, 0.32f), Around(turn + 25f, 0.04f, 0.60f), 0.022f);
            b.Sinew(Around(turn + 60f, 0.04f, 0.78f), Around(turn + 80f, 0.09f, 0.98f), 0.020f);
            b.Rock(Around(turn, 0.34f, 0.72f), new Vector3(0.05f, 0.20f, 0.075f), Quaternion.Euler(0f, -turn, -9f), 811 + i, taper: 0.7f);
        }
        return b.Build("FoldOuterPylon");
    }

    // Two stones held apart, over a base the Fold has taken.
    private static Mesh BuildBleedMarker()
    {
        var b = new RockBuilder(2);
        b.Rock(new Vector3(0f, -0.44f, 0f), new Vector3(0.22f, 0.36f, 0.20f), Quaternion.identity, 851, taper: 0.88f, cuts: 20);
        b.Rock(new Vector3(0f, 0.50f, 0f), new Vector3(0.21f, 0.42f, 0.20f), Quaternion.Euler(0f, 50f, 180f), 852, taper: 0.9f, cuts: 20);
        for (int i = 0; i < 3; i++) b.Sinew(Around(i * 120f, 0.09f, -0.16f), Around(i * 120f + 40f, 0.09f, 0.18f), 0.030f);
        b.Heart(Vector3.zero, new Vector3(0.055f, 0.08f, 0.055f), 1);
        return b.Build("FoldBleedMarker");
    }

    private static Mesh BuildDebrisRock()
    {
        var b = new RockBuilder();
        b.Rock(Vector3.zero, new Vector3(0.62f, 0.42f, 0.50f), Quaternion.Euler(10f, 24f, -8f), 871, cuts: 20);
        return b.Build("FoldDebrisRock");
    }

    // Rock thrust up out of the ground. It goes down to -1.15, so none of it floats on a slope.
    private static Mesh BuildGroundRocks(int variant)
    {
        var b = new RockBuilder();
        int seed = 901 + variant * 20, count = variant == 2 ? 2 : 4;
        for (int i = 0; i < count; i++)
        {
            int r = seed + i;
            float size = i == 0 ? 1f : Vary(r, 0.42f, 0.66f);
            Vector3 at = i == 0 ? new Vector3(0f, -0.35f, 0f) : Around(i * 118f + variant * 40f, 0.66f, -0.45f);
            b.Rock(at, new Vector3(0.56f * size, 1.25f * size, 0.46f * size), Quaternion.Euler(Vary(r + 5, -16f, 16f), i * 65f, 180f + Vary(r + 6, -18f, 18f)), r, taper: 0.55f, cuts: 18);
            if (i > 0) b.Sinew(new Vector3(at.x * 0.3f, 0.30f, at.z * 0.3f), new Vector3(at.x, 0.02f, at.z), 0.05f);
        }
        return b.Build("FoldGroundRocks_" + variant);
    }

    private static float Hash01(int seed)
    {
        unchecked
        {
            uint x = (uint)seed * 747796405u + 2891336453u;
            x = ((x >> ((int)((x >> 28) + 4u))) ^ x) * 277803737u;
            x ^= x >> 22;
            return (x & 0x00FFFFFFu) / 16777215f;
        }
    }
}
