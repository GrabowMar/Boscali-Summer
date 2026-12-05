using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Core.Effects.Immersion;

internal static class ForestClumpArt
{
    private const int SourceVertices = 76, SourceTriangles = 38;
    private static readonly Color32 FoliageTop = new Color32(255, 255, 255, 255);
    private static readonly Color32 FoliageMid = new Color32(204, 214, 198, 255);
    private static readonly Color32 FoliageBase = new Color32(142, 152, 136, 255);
    private static readonly Color32 BarkLight = new Color32(102, 86, 68, 255);
    private static readonly Color32 BarkDark = new Color32(62, 50, 38, 255);
    private static readonly int[,] CrownGrid =
    {
        { 0, 22, 6, 42, 14, 34, 4, 28 },
        { 48, 10, 56, 18, 44, 2, 52, 20 },
        { 12, 38, 24, 62, 8, 46, 26, 58 },
        { 54, 16, 36, 50, 60, 15, 40, 30 },
        { 3, 29, 11, 45, 7, 35, 1, 25 },
        { 49, 13, 57, 21, 41, 5, 53, 17 },
        { 19, 39, 31, 63, 9, 43, 27, 59 },
        { 55, 23, 37, 51, 61, 14, 47, 33 }
    };

    internal static Mesh Create(Mesh source)
    {
        if (source == null || source.name != "treecluster" || source.subMeshCount != 1 ||
            source.vertexCount != SourceVertices || source.GetIndexCount(0) != SourceTriangles * 3) return null;
        var vertices = new List<Vector3>(1500);
        var normals = new List<Vector3>(1500);
        var colors = new List<Color32>(1500);
        var uvs = new List<Vector2>(1500);
        var uv1s = new List<Vector2>(1500);
        var triangles = new List<int>(1500);
        var mesh = new Mesh { name = "Boscali Mixed Forest Clump", hideFlags = HideFlags.HideAndDontSave };
        foreach (int index in CrownPattern())
        {
            float cellX = (index & 7) - 3.5f, cellZ = (index >> 3) - 3.5f;
            uint seed = Hash(index);
            Vector2 center = new Vector2(cellX * 5.2f + (Unit(seed, 0) - .5f) * 3.1f,
                cellZ * 5.2f + (Unit(seed, 8) - .5f) * 3.1f);
            float height = Mathf.Lerp(.7f, 1.38f, Unit(seed, 16)), width = Mathf.Lerp(.78f, 1.24f, Unit(seed, 24));
            if (index % 5 == 0) Pine(center, height * 1.15f, width * .85f, seed);
            else Broadleaf(center, height, width, seed);
        }
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetColors(colors);
        mesh.SetUVs(0, uvs);
        mesh.SetUVs(1, uv1s);
        mesh.SetTriangles(triangles, 0);
        mesh.bounds = source.bounds;
        return mesh;

        void Broadleaf(Vector2 center, float height, float width, uint seed)
        {
            float leanX = (Unit(seed, 3) - .5f) * .8f, leanZ = (Unit(seed, 11) - .5f) * .8f;
            Vector3 root = new Vector3(center.x, 0f, center.y), fork = new Vector3(center.x + leanX, 6.2f * height, center.y + leanZ);
            Trunk(root, fork, .55f * width, .28f * width);
            for (int side = -1; side <= 1; side += 2)
                Trunk(Vector3.Lerp(root, fork, .72f), fork + new Vector3(side * 1.5f * width, 2.2f * height, -side * .7f * width),
                    .24f * width, .10f * width);
            for (int bough = 0; bough < 6; bough++)
            {
                float angle = Unit(seed, 14) * Mathf.PI * 2f + bough * 2.399963f;
                float reach = (bough == 0 ? .2f : Mathf.Sqrt(bough / 5f)) * 2.4f * width;
                Vector3 at = fork + new Vector3(Mathf.Cos(angle) * reach, (1.6f + Unit(seed, 4 + bough * 3) * 3.8f) * height,
                    Mathf.Sin(angle) * reach);
                Crown(at, (2.2f + Unit(seed, 12 + bough * 3) * 1.1f) * width, (1.9f + Unit(seed, 20 + bough * 2) * 1.2f) * height);
            }
        }

        void Pine(Vector2 center, float height, float width, uint seed)
        {
            Vector3 root = new Vector3(center.x, 0f, center.y), tip = new Vector3(center.x, 12.6f * height, center.y);
            Trunk(root, tip, .42f * width, .07f * width);
            for (int tier = 0; tier < 3; tier++)
            {
                float level = tier / 2f;
                Tier(new Vector3(center.x, (3.2f + level * 4.4f) * height, center.y),
                    (3.1f - level * 1.3f) * width, (4.3f - level * 1.1f) * height, Unit(seed, 6 + tier * 7) * Mathf.PI * 2f);
            }
        }

        void Trunk(Vector3 bottom, Vector3 top, float bottomRadius, float topRadius)
        {
            Vector3 axis = top - bottom, forward = Vector3.Cross(axis, Vector3.right).normalized, side = Vector3.Cross(axis, forward).normalized;
            int start = vertices.Count;
            for (int i = 0; i < 4; i++)
            {
                float angle = i * Mathf.PI * .5f;
                Vector3 ring = forward * Mathf.Cos(angle) + side * Mathf.Sin(angle);
                Vertex(bottom + ring * bottomRadius, (ring * .9f + Vector3.down * .2f).normalized, BarkDark, new Vector2(.25f, .06f), false);
                Vertex(top + ring * topRadius, (ring * .9f + Vector3.up * .2f).normalized, BarkLight, new Vector2(.25f, .18f), false);
            }
            for (int i = 0; i < 4; i++)
            {
                int a = start + i * 2, b = start + ((i + 1) & 3) * 2;
                Triangle(a, b, a + 1); Triangle(b, b + 1, a + 1);
            }
        }

        void Crown(Vector3 center, float radius, float vertical)
        {
            Vector3[] rings = { new Vector3(.75f, -.55f, .75f), new Vector3(1.02f, .05f, 1.02f), new Vector3(.68f, .62f, .68f) };
            Color32[] tints = { FoliageBase, FoliageMid, FoliageTop };
            int start = vertices.Count;
            for (int r = 0; r < 3; r++)
                for (int i = 0; i < 5; i++)
                {
                    float a = (i + r * .5f) * Mathf.PI * 2f / 5f;
                    Vector3 offset = new Vector3(Mathf.Cos(a) * radius * rings[r].x, vertical * rings[r].y, Mathf.Sin(a) * radius * rings[r].z);
                    Vertex(center + offset, (offset + Vector3.up * radius * .4f).normalized, tints[r], new Vector2(.55f, .68f), true);
                }
            int apex = Vertex(center + Vector3.up * (vertical * .96f), Vector3.up, FoliageTop, new Vector2(.68f, .86f), true);
            for (int r = 0; r < 2; r++)
                for (int i = 0; i < 5; i++)
                {
                    int a = start + r * 5 + i, b = start + r * 5 + (i + 1) % 5, c = a + 5, d = b + 5;
                    Triangle(a, b, c); Triangle(b, d, c);
                }
            for (int i = 0; i < 5; i++) Triangle(start + 10 + i, start + 10 + (i + 1) % 5, apex);
        }

        void Tier(Vector3 baseCenter, float radius, float height, float twist)
        {
            int start = vertices.Count;
            for (int i = 0; i < 5; i++)
            {
                float a = twist + i * Mathf.PI * 2f / 5f;
                Vector3 outward = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                Vertex(baseCenter + outward * radius, (outward * .85f + Vector3.up * .35f).normalized,
                    FoliageBase, new Vector2(.42f, .52f), true);
            }
            int apex = Vertex(baseCenter + Vector3.up * height, Vector3.up, FoliageTop, new Vector2(.65f, .84f), true);
            for (int i = 0; i < 5; i++) Triangle(start + i, start + (i + 1) % 5, apex);
        }

        int Vertex(Vector3 position, Vector3 normal, Color32 color, Vector2 uv, bool foliage)
        {
            int index = vertices.Count;
            vertices.Add(position); normals.Add(normal); colors.Add(color);
            uvs.Add(uv); uv1s.Add(new Vector2(foliage ? .85f : 0f, 0f));
            return index;
        }

        void Triangle(int a, int b, int c)
        {
            if (Vector3.Dot(Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]),
                    normals[a] + normals[b] + normals[c]) < 0f) { int swap = b; b = c; c = swap; }
            triangles.Add(a); triangles.Add(b); triangles.Add(c);
        }
    }

    private static IEnumerable<int> CrownPattern()
    {
        for (int row = 0; row < 8; row++)
            for (int col = 0; col < 8; col++)
                if (CrownGrid[row, col] < 16) yield return (row << 3) | col;
    }

    private static uint Hash(int value)
    {
        unchecked
        {
            uint h = (uint)(value + 1) * 747796405u + 2891336453u;
            h = ((h >> ((int)(h >> 28) + 4)) ^ h) * 277803737u;
            return h ^ (h >> 22);
        }
    }

    private static float Unit(uint value, int shift) => ((value >> shift) & 255u) / 255f;
}
