using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Mission.Runtime;

internal enum FoldPart : byte { Slab, Boulder, Spike, Sinew, Heart }

/// <summary>One piece of a Fold body: a mesh, placed and stretched.</summary>
internal struct FoldSolid
{
    public FoldPart Part;
    public sbyte Rock;           // the breakable rock this piece is, or hangs from; -1 for what stays to the end
    public Vector3 At, Size;     // middle, and half extents; a sinew's Size is radius, radius, half length
    public Quaternion Turn;
    public float Heat;           // glow of the tissue before an attack
}

/// <summary>
/// The shapes of the two Fold units: angular rocks that do not touch, held together by sinew round a beating heart. A pose is worked out
/// from a few numbers each frame; there are no bones and no objects.
/// </summary>
internal static class FoldBodies
{
    internal const int MaxSolids = 48, StriderRocks = 13, ShardRocks = 10, Legs = 3;
    internal const float HeartHeight = 4.6f;

    private static readonly Vector3[] Shell =
    {
        new Vector3(-0.75f, -0.25f, 0.70f), new Vector3(0.80f, -0.15f, 0.62f), new Vector3(0.05f, 0.10f, -1f),
        new Vector3(-1f, 0.15f, -0.35f), new Vector3(1f, 0.05f, -0.45f), new Vector3(0.05f, -1f, -0.15f)
    };
    // The stones on its back: lean x and z, half length, half width.
    private static readonly Vector4[] Back =
    {
        new Vector4(-0.08f, -0.22f, 2.15f, 0.78f), new Vector4(-0.62f, -0.10f, 1.45f, 0.62f), new Vector4(0.55f, -0.30f, 1.70f, 0.66f), new Vector4(0.10f, -0.95f, 1.25f, 0.58f)
    };

    /// <summary>Tripod in its own frame: y up from the ground, z ahead. Feet are given in the same frame. Returns the number of pieces.</summary>
    internal static int Strider(FoldSolid[] to, Vector3[] feet, float look, float open, float time)
    {
        int n = 0;
        float beat = Beat(time, open);
        Vector3 heart = new Vector3(0.10f * Mathf.Sin(time * 0.7f), HeartHeight + 0.16f * Mathf.Sin(time * 1.3f), 0f);
        Heart(to, ref n, heart, new Vector3(0.95f, 1.15f, 0.95f) * (1f + 0.10f * beat + 0.12f * open), Quaternion.Euler(0f, look, 0f), open);
        for (int leg = 0; leg < Legs; leg++)
        {
            Vector3 outward = feet[leg] - heart;
            outward.y = 0f;
            outward = outward.sqrMagnitude > 0.01f ? outward.normalized : Vector3.forward;
            Vector3 hip = heart + outward * 1.35f + Vector3.up * 0.45f, knee = Vector3.Lerp(hip, feet[leg], 0.42f);
            knee.y = Mathf.Max(hip.y, feet[leg].y) + 2.3f;
            Vector3 thigh = (knee - hip).normalized, shin = (feet[leg] - knee).normalized, across = Vector3.Cross(outward, Vector3.up);
            Vector3 upper = knee - thigh * 0.45f, lower = knee + shin * 0.45f;
            Rock(to, ref n, FoldPart.Slab, -1, (hip + upper) * 0.5f, thigh, outward, 0.46f, 0.40f, (upper - hip).magnitude * 0.56f);
            // The spike's point is the foot.
            Rock(to, ref n, FoldPart.Spike, -1, (lower + feet[leg]) * 0.5f, shin, outward, 0.52f, 0.46f, (feet[leg] - lower).magnitude * 0.5f);
            Sinew(to, ref n, -1, heart, hip + thigh * 0.4f, 0.36f, 1.3f, open);
            Sinew(to, ref n, -1, upper - thigh * 0.35f + across * 0.22f, lower + shin * 0.5f + across * 0.24f, 0.22f, 1.5f, open);
            Sinew(to, ref n, -1, upper - thigh * 0.35f - across * 0.22f, lower + shin * 0.5f - across * 0.24f, 0.22f, 1.5f, open);
        }
        sbyte rock = 0;
        Quaternion aim = Quaternion.Euler(0f, look, 0f);
        for (int i = 0; i < Shell.Length; i++, rock++)
        {
            // The two front stones turn with its aim and part before it fires.
            Vector3 dir = Shell[i].normalized;
            if (i < 2) dir = (aim * (Shell[i] + new Vector3(Mathf.Sign(Shell[i].x) * 0.7f * open, 0f, -0.2f * open))).normalized;
            Vector3 at = heart + dir * (1.62f + 0.06f * beat + (i < 2 ? 0.75f : 0.35f) * open);
            Rock(to, ref n, (i & 1) == 0 ? FoldPart.Boulder : FoldPart.Slab, rock, at, Vector3.Cross(dir, Vector3.right + dir * 0.1f), dir, 0.98f, 0.46f, 1.12f);
            Sinew(to, ref n, rock, heart + dir * 0.6f, at - dir * 0.15f, 0.34f, 0.9f, open);
        }
        for (int i = 0; i < Back.Length; i++, rock++)
        {
            Vector4 b = Back[i];
            Vector3 dir = new Vector3(b.x + 0.03f * Mathf.Sin(time * 0.9f + i * 2f), 1f, b.y).normalized, root = heart + dir * (1.55f + 0.30f * open);
            Rock(to, ref n, FoldPart.Spike, rock, root + dir * b.z, dir, Vector3.back, b.w, b.w * 0.55f, b.z);
            Sinew(to, ref n, rock, heart + dir * 0.7f, root + dir * 0.55f, 0.36f, 1.2f, open);
        }
        // Small stones hang below and swing.
        for (int i = 0; i < 3; i++, rock++)
        {
            float a = i * 2.2f + 0.6f, drop = 1.5f + 0.45f * i;
            Vector3 from = heart + new Vector3(Mathf.Sin(a) * 0.9f, -1.3f, Mathf.Cos(a) * 0.9f);
            Vector3 hang = new Vector3(0.22f * Mathf.Sin(time * 1.7f + i * 2f), -1f, 0.22f * Mathf.Cos(time * 1.4f + i)).normalized;
            Rock(to, ref n, FoldPart.Boulder, rock, from + hang * drop, hang, Vector3.right, 0.26f, 0.22f, 0.36f);
            Sinew(to, ref n, rock, from + Vector3.up * 0.3f, from + hang * (drop - 0.15f), 0.13f, 1.6f, open);
        }
        return n;
    }

    /// <summary>The flying one in its own frame, z ahead. Shut it is one cracked arrowhead of rock; open, the stones spread like a claw.</summary>
    internal static int Shard(FoldSolid[] to, float open, float bank, float time)
    {
        int n = 0;
        float o = Mathf.SmoothStep(0f, 1f, open), beat = Beat(time, open);
        Heart(to, ref n, Vector3.zero, new Vector3(0.85f, 0.75f, 1.35f) * (1f + 0.10f * beat + 0.22f * o), Quaternion.identity, open);
        sbyte rock = 0;
        // Two broad stones for wings.
        for (int s = -1; s <= 1; s += 2, rock++)
        {
            Vector3 dir = Vector3.Slerp(new Vector3(s, -0.05f, -0.75f), new Vector3(s, 0.15f, 0.10f), o).normalized;
            Vector3 at = new Vector3(s * (0.75f + 0.8f * o), 0f, -0.3f) + dir * 2.6f;
            Rock(to, ref n, FoldPart.Spike, rock, at, dir, Vector3.up, 1.35f, 0.34f, 2.75f);
            Sinew(to, ref n, rock, new Vector3(s * 0.4f, 0f, 0.3f), at - dir * 1.7f, 0.34f, 1.5f, open);
            Sinew(to, ref n, rock, new Vector3(s * 0.3f, 0f, -0.8f), at - dir * 1.2f + Vector3.back * 0.5f, 0.22f, 1.8f, open);
        }
        // Four short stones close the back.
        for (int i = 0; i < 4; i++, rock++)
        {
            Vector3 radial = Quaternion.Euler(0f, 0f, i * 90f) * Vector3.up;
            Vector3 dir = (Vector3.back * Mathf.Lerp(1f, 0.35f, o) + radial * Mathf.Lerp(0.05f, 1f, o)).normalized, at = radial * (0.72f + 0.75f * o) + dir * 1.45f;
            Rock(to, ref n, FoldPart.Spike, rock, at, dir, radial, 0.68f, 0.36f, 1.7f);
            Sinew(to, ref n, rock, radial * 0.35f + Vector3.back * 0.3f, at - dir * 0.9f, 0.28f, 1.2f, open);
        }
        // A tail of small stones on one sinew.
        Vector3 last = Vector3.back * 1.0f;
        for (int i = 0; i < 4; i++, rock++)
        {
            float sway = (0.10f + 0.10f * i) * Mathf.Sin(time * 2.6f - i * 0.8f);
            Vector3 next = last + new Vector3(sway - bank * 0.25f * i, 0.5f * sway, -1.35f).normalized * (1.65f - 0.15f * i);
            if (i == 0) next += Vector3.back * 1.1f;
            float size = 0.46f - 0.08f * i;
            Rock(to, ref n, FoldPart.Boulder, rock, next, next - last, Vector3.up, size, size * 0.8f, size * 1.4f);
            Sinew(to, ref n, rock, last, next, 0.20f - 0.03f * i, 1.8f, open);
            last = next;
        }
        // Four long stones make the point. They stay to the end.
        for (int i = 0; i < 4; i++)
        {
            Vector3 radial = Quaternion.Euler(0f, 0f, 45f + i * 90f + 20f * o * Mathf.Sin(time * 0.8f)) * Vector3.up;
            float lean = Mathf.Lerp(-4.5f, 40f, o) * Mathf.Deg2Rad;
            Vector3 dir = Vector3.forward * Mathf.Cos(lean) + radial * Mathf.Sin(lean), at = radial * (0.74f + 0.75f * o) + dir * 2.9f;
            Rock(to, ref n, FoldPart.Spike, -1, at, dir, radial, 0.80f, 0.42f, 3.5f);
            Sinew(to, ref n, -1, radial * 0.35f + Vector3.forward * 0.6f, at - dir * 2.0f, 0.34f, 1.3f, open);
            Sinew(to, ref n, -1, Vector3.forward * 1.1f, at - dir * 0.3f - radial * 0.2f, 0.16f, 2.4f, open);
        }
        return n;
    }

    // Two thumps and a rest, faster when it is about to strike.
    private static float Beat(float time, float open)
    {
        float t = time * (0.9f + 0.9f * open) % 1f;
        return Mathf.Exp(-60f * (t - 0.12f) * (t - 0.12f)) + 0.6f * Mathf.Exp(-60f * (t - 0.38f) * (t - 0.38f));
    }

    private static void Heart(FoldSolid[] to, ref int n, Vector3 at, Vector3 size, Quaternion turn, float heat) =>
        to[n++] = new FoldSolid { Part = FoldPart.Heart, Rock = -1, At = at, Size = size, Turn = turn, Heat = heat };

    private static void Rock(FoldSolid[] to, ref int n, FoldPart part, sbyte rock, Vector3 at, Vector3 along, Vector3 face, float width, float thick, float half) =>
        to[n++] = new FoldSolid { Part = part, Rock = rock, At = at, Turn = Quaternion.LookRotation(along, face), Size = new Vector3(width, thick, half) };

    private static void Sinew(FoldSolid[] to, ref int n, sbyte rock, Vector3 a, Vector3 b, float radius, float rest, float heat)
    {
        to[n] = Tie(a, b, radius, rest, heat);
        to[n++].Rock = rock;
    }

    /// <summary>A sinew between two points: the further it is stretched, the thinner it gets.</summary>
    internal static FoldSolid Tie(Vector3 a, Vector3 b, float radius, float rest, float heat)
    {
        Vector3 d = b - a;
        float length = Mathf.Max(d.magnitude, 0.05f);
        radius *= Mathf.Clamp(Mathf.Sqrt(rest / length), 0.35f, 1.25f);
        return new FoldSolid
        {
            Part = FoldPart.Sinew, Rock = -1, At = (a + b) * 0.5f, Size = new Vector3(radius, radius, length * 0.5f), Heat = heat,
            Turn = Quaternion.LookRotation(d.sqrMagnitude > 1e-4f ? d : Vector3.up, Mathf.Abs(d.y) > length * 0.95f ? Vector3.right : Vector3.up)
        };
    }

    // ---- Meshes ----------------------------------------------------------------------------------------------------------
    // uv.x says what it is: 0 rock, 1 sinew, 2 heart. uv.y: for rock how far inside its facet, for a sinew the place along it.

    internal static Mesh Build(FoldPart part) => part switch
    {
        FoldPart.Slab => Stone("FoldSlab", 11, 18, 0f),
        FoldPart.Boulder => Stone("FoldBoulder", 29, 22, 0f),
        FoldPart.Spike => Stone("FoldSpike", 47, 17, 1f),
        FoldPart.Sinew => Strands(),
        _ => Muscle()
    };

    /// <summary>
    /// A stone is what is left when flat cuts are made into a block, so every face is flat and every edge is sharp. The list is reused from
    /// one face to the next. `lid` below 1 adds a level cut on top at that height.
    /// </summary>
    internal static IEnumerable<(Vector3 Normal, List<Vector3> Face)> Faces(int seed, int cuts, float lid = 2f)
    {
        var random = new System.Random(seed);
        float R(float a, float b) => a + (b - a) * (float)random.NextDouble();
        var planes = new List<Vector4>();
        for (int i = 0; i < cuts; i++)
        {
            float y = 1f - 2f * (i + 0.5f) / cuts, a = i * 2.39996f + R(-0.35f, 0.35f), r = Mathf.Sqrt(1f - y * y);
            Vector3 n = new Vector3(Mathf.Cos(a) * r, y + R(-0.2f, 0.2f), Mathf.Sin(a) * r).normalized;
            planes.Add(new Vector4(n.x, n.y, n.z, R(0.74f, 0.96f)));
        }
        if (lid < 1f) planes.Add(new Vector4(0f, 1f, 0f, lid));
        var face = new List<Vector3>();
        var next = new List<Vector3>();
        for (int p = 0; p < planes.Count; p++)
        {
            Vector3 n = planes[p];
            Vector3 u = Vector3.Cross(n, Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.right).normalized, v = Vector3.Cross(n, u), c = n * planes[p].w;
            face.Clear();
            face.Add(c + (u + v) * 4f); face.Add(c + (v - u) * 4f); face.Add(c - (u + v) * 4f); face.Add(c + (u - v) * 4f);
            for (int q = 0; q < planes.Count && face.Count > 2; q++)
            {
                if (q == p) continue;
                next.Clear();
                for (int i = 0; i < face.Count; i++)
                {
                    Vector3 a = face[i], b = face[(i + 1) % face.Count];
                    float da = Vector3.Dot(planes[q], a) - planes[q].w, db = Vector3.Dot(planes[q], b) - planes[q].w;
                    if (da <= 0f) next.Add(a);
                    if (da * db < 0f) next.Add(Vector3.Lerp(a, b, da / (da - db)));
                }
                (face, next) = (next, face);
            }
            if (face.Count > 2) yield return (n, face);
        }
    }

    private static Mesh Stone(string name, int seed, int cuts, float taper)
    {
        var verts = new List<Vector3>();
        var marks = new List<Vector2>();
        foreach ((Vector3 n, List<Vector3> face) in Faces(seed, cuts))
        {
            Vector3 middle = Vector3.zero;
            for (int i = 0; i < face.Count; i++) middle += face[i] / face.Count;
            for (int i = 0; i < face.Count; i++)
            {
                Vector3 a = Taper(face[i], taper), b = Taper(face[(i + 1) % face.Count], taper), m = Taper(middle, taper);
                if (Vector3.Dot(Vector3.Cross(b - a, m - a), n) < 0f) (a, b) = (b, a);
                verts.Add(a); marks.Add(Vector2.zero);
                verts.Add(b); marks.Add(Vector2.zero);
                verts.Add(m); marks.Add(new Vector2(0f, 1f));
            }
        }
        var order = new int[verts.Count];
        for (int i = 0; i < order.Length; i++) order[i] = i;
        return Finish(name, verts, null, marks, order);
    }

    // The spike narrows to a point at z = 1.
    private static Vector3 Taper(Vector3 p, float taper)
    {
        if (taper <= 0f) return p;
        float k = Mathf.Lerp(1.12f, 0.05f, Mathf.Pow(Mathf.Clamp01((p.z + 0.9f) / 1.85f), 1.35f));
        return new Vector3(p.x * k, p.y * k, p.z * 1.08f);
    }

    // Three strands twisted together that spread where they grip the rock.
    private static Mesh Strands()
    {
        const int sides = 5, steps = 12;
        var verts = new List<Vector3>();
        var normals = new List<Vector3>();
        var marks = new List<Vector2>();
        var order = new List<int>();
        for (int s = 0; s < 3; s++)
            for (int k = 0; k <= steps; k++)
            {
                float z = k / (float)steps, grip = Mathf.Pow(Mathf.Abs(z * 2f - 1f), 3f), a = s * 2.094f + z * 3.4f;
                Vector3 middle = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * Mathf.Lerp(0.30f, 1.05f, grip);
                float thick = Mathf.Lerp(0.36f, 0.62f, grip) * (s == 0 ? 1.15f : 0.85f);
                for (int i = 0; i <= sides; i++)
                {
                    float b = i * Mathf.PI * 2f / sides;
                    var n = new Vector3(Mathf.Cos(b), Mathf.Sin(b), 0f);
                    verts.Add(middle + n * thick + Vector3.forward * (z * 2f - 1f));
                    normals.Add(n);
                    marks.Add(new Vector2(1f, z));
                    if (k == steps || i == sides) continue;
                    int at = verts.Count - 1, up = at + sides + 1;
                    order.Add(at); order.Add(at + 1); order.Add(up);
                    order.Add(at + 1); order.Add(up + 1); order.Add(up);
                }
            }
        return Finish("FoldSinew", verts, normals, marks, order.ToArray());
    }

    // Lobes and folds of a muscle.
    private static Mesh Muscle()
    {
        const int rows = 18, around = 26;
        var verts = new List<Vector3>();
        var marks = new List<Vector2>();
        var order = new List<int>();
        for (int r = 0; r <= rows; r++)
            for (int i = 0; i <= around; i++)
            {
                float a = i % around * Mathf.PI * 2f / around, b = Mathf.PI * r / rows;
                var d = new Vector3(Mathf.Sin(b) * Mathf.Cos(a), Mathf.Cos(b), Mathf.Sin(b) * Mathf.Sin(a));
                float fold = 1f - 0.20f * Mathf.Pow(Mathf.Abs(Mathf.Sin(a * 1.5f + d.y * 1.8f)), 0.35f) + 0.12f * Mathf.Sin(d.x * 5f + d.y * 4f) * Mathf.Sin(d.z * 5f);
                verts.Add(d * fold * 1.05f);
                marks.Add(new Vector2(2f, r / (float)rows));
                if (r == rows || i == around) continue;
                int at = r * (around + 1) + i, below = at + around + 1;
                order.Add(at); order.Add(at + 1); order.Add(below);
                order.Add(at + 1); order.Add(below + 1); order.Add(below);
            }
        return Finish("FoldHeart", verts, null, marks, order.ToArray());
    }

    private static Mesh Finish(string name, List<Vector3> verts, List<Vector3> normals, List<Vector2> marks, int[] order)
    {
        var mesh = new Mesh { name = name };
        mesh.SetVertices(verts);
        mesh.SetUVs(0, marks);
        mesh.SetTriangles(order, 0);
        if (normals != null) mesh.SetNormals(normals);
        else mesh.RecalculateNormals();
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 4f);
        mesh.UploadMeshData(true);
        return mesh;
    }
}
