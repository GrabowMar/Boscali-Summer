using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.Ui.Pure;

public struct AvV2
{
    public float X, Y;
    public AvV2(float x, float y) { X = x; Y = y; }
}

public struct AvChamfer
{
    public float TL, TR, BR, BL;
    public static AvChamfer All(float c) => new AvChamfer { TL = c, TR = c, BR = c, BL = c };
    public static AvChamfer Diagonal(float c) => new AvChamfer { TR = c, BL = c };
}

public static class AvMeshMath
{
    private const float Tan225 = 0.41421356f;

    public static AvV2[] ChamferPolygon(float x0, float y0, float x1, float y1, AvChamfer c) =>
        ChamferPolygon(x0, y0, x1, y1, c, new AvV2[8]);

    public static AvV2[] ChamferPolygon(float x0, float y0, float x1, float y1, AvChamfer c, AvV2[] into)
    {
        float w = x1 - x0, h = y1 - y0, lim = System.Math.Max(0f, System.Math.Min(w, h) * 0.5f);
        float tl = System.Math.Clamp(c.TL, 0f, lim), tr = System.Math.Clamp(c.TR, 0f, lim), br = System.Math.Clamp(c.BR, 0f, lim), bl = System.Math.Clamp(c.BL, 0f, lim);
        into[0] = new AvV2(x0, y1 - tl); into[1] = new AvV2(x0 + tl, y1);
        into[2] = new AvV2(x1 - tr, y1); into[3] = new AvV2(x1, y1 - tr);
        into[4] = new AvV2(x1, y0 + br); into[5] = new AvV2(x1 - br, y0);
        into[6] = new AvV2(x0 + bl, y0); into[7] = new AvV2(x0, y0 + bl);
        return into;
    }

    public static AvChamfer Inset(AvChamfer c, float stroke)
    {
        float d = stroke * Tan225;
        return new AvChamfer
        {
            TL = c.TL > 0 ? System.Math.Max(0f, c.TL - d) : 0f, TR = c.TR > 0 ? System.Math.Max(0f, c.TR - d) : 0f,
            BR = c.BR > 0 ? System.Math.Max(0f, c.BR - d) : 0f, BL = c.BL > 0 ? System.Math.Max(0f, c.BL - d) : 0f,
        };
    }

    public static int SegmentsLit(int segments, float value01)
    {
        if (segments <= 0 || float.IsNaN(value01)) return 0;
        float v = value01 < 0 ? 0 : value01 > 1 ? 1 : value01;
        return System.Math.Min(segments, (int)System.Math.Floor(v * segments + 1e-4f));
    }
}

public static class AvPortalMath
{
    public static AvV2[] ClipToRect(AvV2[] poly, float x0, float y0, float x1, float y1)
    {
        var cur = new List<AvV2>(poly);
        for (int edge = 0; edge < 4 && cur.Count > 0; edge++)
        {
            var next = new List<AvV2>(cur.Count + 2);
            for (int i = 0; i < cur.Count; i++)
            {
                AvV2 a = cur[i], b = cur[(i + 1) % cur.Count];
                bool ai = Inside(a, edge, x0, y0, x1, y1), bi = Inside(b, edge, x0, y0, x1, y1);
                if (ai) next.Add(a);
                if (ai != bi) next.Add(Cross(a, b, edge, x0, y0, x1, y1));
            }
            cur = next;
        }
        return cur.ToArray();
    }

    private static bool Inside(AvV2 p, int edge, float x0, float y0, float x1, float y1)
    {
        switch (edge)
        {
            case 0: return p.X >= x0;
            case 1: return p.X <= x1;
            case 2: return p.Y >= y0;
            default: return p.Y <= y1;
        }
    }

    private static AvV2 Cross(AvV2 a, AvV2 b, int edge, float x0, float y0, float x1, float y1)
    {
        float dx = b.X - a.X, dy = b.Y - a.Y;
        if (edge < 2) { float x = edge == 0 ? x0 : x1, t = dx == 0f ? 0f : (x - a.X) / dx; return new AvV2(x, a.Y + dy * t); }
        float y = edge == 2 ? y0 : y1, u = dy == 0f ? 0f : (y - a.Y) / dy;
        return new AvV2(a.X + dx * u, y);
    }

    public static List<AvV2[]> HazardStripes(float x0, float y0, float x1, float y1, float period)
    {
        var list = new List<AvV2[]>();
        if (period < 2f || x1 <= x0 || y1 <= y0) return list;
        float h = y1 - y0, band = period * 0.5f;
        for (float x = x0 - h; x < x1; x += period)
        {
            AvV2[] s = ClipToRect(new[]
            {
                new AvV2(x, y0), new AvV2(x + band, y0), new AvV2(x + band + h, y1), new AvV2(x + h, y1),
            }, x0, y0, x1, y1);
            if (s.Length >= 3) list.Add(s);
        }
        return list;
    }

    public static string Serial(string id)
    {
        uint h = 2166136261u;
        foreach (char c in id ?? "") h = (h ^ c) * 16777619u;
        return "SN " + (h & 0xFFFFu).ToString("X4");
    }
}
