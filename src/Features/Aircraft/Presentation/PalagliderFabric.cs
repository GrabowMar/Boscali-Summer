using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Presentation;

// Cloth whose corners are put in place every frame, drawn with the Palaglider's wing shader: seams, ripstop and the light shining
// through come with it. Every cell is a strip of its own, so the seams between them stay sharp. Say what there is with Cell, then
// Put the corners in the same order each frame: tip to tip, and nose to tail within that.
internal sealed class PalagliderFabric
{
    internal const int Across = 4; // corners over the width of a cell
    internal const float Top = 0f, Plain = .25f, Inside = .5f, Below = 1f; // the sides the shader tells apart

    private readonly List<Vector4> places = new List<Vector4>();
    private readonly List<Color32> sides = new List<Color32>();
    private readonly List<int> triangles = new List<int>();
    private readonly Mesh mesh;
    private Vector3[] corners;
    private int next;

    internal PalagliderFabric(string name, Transform parent, Material material)
    {
        mesh = new Mesh { name = "Palaglider_" + name };
        mesh.MarkDynamic();
        PalagliderVisuals.Show(mesh, parent, material, true);
    }

    // from, to: where it lies between the tips, -1 to 1; rows: nose to tail, 0 to 1; both also say where on the painted panels it is.
    internal void Cell(float from, float to, float[] rows, float chord, float side)
    {
        int first = places.Count;
        for (int c = 0; c < Across; c++)
            foreach (float f in rows)
            {
                float u = c / (Across - 1f);
                places.Add(new Vector4(u, f * chord, Mathf.Lerp(from, to, u), f));
                sides.Add(new Color(1f, side, .3f, 1f));
            }
        for (int c = 0; c < Across - 1; c++)
            for (int r = 0; r < rows.Length - 1; r++)
            {
                int a = first + c * rows.Length + r, b = a + rows.Length;
                triangles.AddRange(new[] { a, a + 1, b, b, a + 1, b + 1 });
            }
    }

    internal void Put(Vector3 corner)
    {
        corners ??= new Vector3[places.Count];
        corners[next++] = corner;
    }

    internal void Done()
    {
        next = 0;
        mesh.SetVertices(corners);
        if (mesh.GetIndexCount(0) == 0)
        {
            mesh.SetUVs(0, places);
            mesh.SetUVs(1, PalagliderCords.Fixed(corners.Length));
            mesh.SetColors(sides);
            mesh.SetTriangles(triangles, 0);
        }
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
    }

    internal void Release() => Object.Destroy(mesh);
}

// Cords and straps between points that move, drawn with the Palaglider's line shader: turned to the eye, never thinner than a pixel.
internal sealed class PalagliderCords
{
    private readonly List<int> lengths = new List<int>();
    private readonly List<Vector4> places = new List<Vector4>();
    private readonly List<Color> colors = new List<Color>();
    private readonly List<int> triangles = new List<int>();
    private readonly Mesh mesh;
    private Vector3[] ends, along;
    private int next;

    internal PalagliderCords(string name, Transform parent, Material material)
    {
        mesh = new Mesh { name = "Palaglider_" + name };
        mesh.MarkDynamic();
        PalagliderVisuals.Show(mesh, parent, material, false);
    }

    // The shader's word for a corner that is where it is said to be, not on the trike's wing.
    internal static Vector4[] Fixed(int corners)
    {
        var all = new Vector4[corners];
        System.Array.Fill(all, new Vector4(0f, 0f, 0f, -1f));
        return all;
    }

    internal void Cord(float radius, Color color, int points)
    {
        int first = places.Count;
        for (int i = 0; i < points; i++)
        {
            places.Add(new Vector4(-1f, radius));
            places.Add(new Vector4(1f, radius));
            colors.Add(color.linear);
            colors.Add(color.linear);
            int a = first + 2 * i;
            if (i > 0) triangles.AddRange(new[] { a - 2, a - 1, a, a, a - 1, a + 1 });
        }
        lengths.Add(points);
    }

    internal void Put(Vector3 point)
    {
        ends ??= new Vector3[places.Count];
        ends[next++] = point;
        ends[next++] = point;
    }

    internal void Done()
    {
        next = 0;
        along ??= new Vector3[ends.Length];
        int first = 0;
        foreach (int points in lengths)
        {
            for (int i = 0; i < points; i++)
            {
                Vector3 way = ends[first + 2 * Mathf.Min(i + 1, points - 1)] - ends[first + 2 * Mathf.Max(i - 1, 0)];
                along[first + 2 * i] = along[first + 2 * i + 1] = way.sqrMagnitude > 1e-8f ? way.normalized : Vector3.up;
            }
            first += 2 * points;
        }
        mesh.SetVertices(ends);
        mesh.SetNormals(along);
        if (mesh.GetIndexCount(0) == 0)
        {
            mesh.SetUVs(0, places);
            mesh.SetUVs(1, Fixed(ends.Length));
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
        }
        mesh.RecalculateBounds();
    }

    internal void Release() => Object.Destroy(mesh);
}
