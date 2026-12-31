using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Core.Ai.Strategic;

/// <summary>
/// Pure C# extraction of smoothed strategic sector borders and off-thread RGBA32 coastline-masked
/// tint pixels from the zone-indexed <see cref="ControlTiles"/> grid.
/// </summary>
internal static class SectorBorders
{
    private const float InvSqrt3 = 0.577350269f;
    private const float QuantScale = 10f; // 0.1 m grid for deterministic shared hex vertex matching

    // Pointy-top odd-r hex vertex pairs matching ControlTiles.Next side indices 0..5:
    // 0=W (v4-v5), 1=E (v1-v2), 2=SE (v2-v3), 3=SW (v3-v4), 4=NE (v0-v1), 5=NW (v5-v0).
    private static readonly int[] SideVa = { 4, 1, 2, 3, 0, 5 };
    private static readonly int[] SideVb = { 5, 2, 3, 4, 1, 0 };

    private readonly struct VKey : IEquatable<VKey>, IComparable<VKey>
    {
        public readonly long X;
        public readonly long Z;

        public VKey(float x, float z)
        {
            X = (long)MathF.Round(x * QuantScale);
            Z = (long)MathF.Round(z * QuantScale);
        }

        public bool Equals(VKey other) => X == other.X && Z == other.Z;
        public override bool Equals(object obj) => obj is VKey other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(X, Z);

        public int CompareTo(VKey other)
        {
            int c = X.CompareTo(other.X);
            return c != 0 ? c : Z.CompareTo(other.Z);
        }
    }

    private readonly struct Pt : IEquatable<Pt>
    {
        public readonly float X;
        public readonly float Z;
        public readonly VKey Key;

        public Pt(float x, float z)
        {
            X = x;
            Z = z;
            Key = new VKey(x, z);
        }

        public Pt(float x, float z, VKey key)
        {
            X = x;
            Z = z;
            Key = key;
        }

        public bool Equals(Pt other) => Key.Equals(other.Key);
    }

    private readonly struct PairKey : IEquatable<PairKey>, IComparable<PairKey>
    {
        public readonly int A;
        public readonly int B;
        public readonly bool IsCoast;

        public PairKey(int a, int b, bool isCoast)
        {
            A = a;
            B = b;
            IsCoast = isCoast;
        }

        public bool Equals(PairKey other) => A == other.A && B == other.B && IsCoast == other.IsCoast;
        public override bool Equals(object obj) => obj is PairKey other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(A, B, IsCoast);

        public int CompareTo(PairKey other)
        {
            int c = A.CompareTo(other.A);
            if (c != 0) return c;
            c = B.CompareTo(other.B);
            return c != 0 ? c : IsCoast.CompareTo(other.IsCoast);
        }
    }

    private readonly struct RawSeg
    {
        public readonly Pt A;
        public readonly Pt B;

        public RawSeg(Pt a, Pt b)
        {
            A = a;
            B = b;
        }
    }

    /// <summary>
    /// Maps each zone-indexed tile to its sector id (&gt;0 for land tiles, 0 for water/unassigned),
    /// then runs a 2-pass cleanup merging uninhabited &lt;3-tile land speckles into adjacent sectors.
    /// </summary>
    public static int[] MapTilesToSectors(ControlTiles tiles, IReadOnlyList<int> townSectorIds)
    {
        if (tiles == null || townSectorIds == null) return Array.Empty<int>();
        int count = tiles.Count;
        var map = new int[count];
        for (int t = 0; t < count; t++)
        {
            if (!tiles.IsLand(t)) continue;
            int town = tiles.TownOf(t);
            if (town >= 0 && town < townSectorIds.Count)
            {
                int sec = townSectorIds[town];
                if (sec > 0) map[t] = sec;
            }
        }

        var inhabited = new bool[count];
        int towns = tiles.TownCount;
        for (int i = 0; i < towns; i++)
        {
            (float tx, float tz) = tiles.TownPos(i);
            int at = tiles.At(tx, tz);
            if (at >= 0 && at < count) inhabited[at] = true;
        }

        var visited = new int[count];
        var comp = new List<int>(8);
        var queue = new Queue<int>(8);
        var adjCounts = new Dictionary<int, int>(6);

        for (int pass = 1; pass <= 2; pass++)
        {
            for (int t = 0; t < count; t++)
            {
                int sec = map[t];
                if (sec <= 0 || visited[t] == pass) continue;

                comp.Clear();
                queue.Clear();
                visited[t] = pass;
                queue.Enqueue(t);
                bool hasTown = false;

                while (queue.Count > 0)
                {
                    int cur = queue.Dequeue();
                    comp.Add(cur);
                    if (inhabited[cur]) hasTown = true;
                    for (int side = 0; side < 6; side++)
                    {
                        int n = tiles.Next(cur, side);
                        if (n < 0 || visited[n] == pass || map[n] != sec) continue;
                        visited[n] = pass;
                        queue.Enqueue(n);
                    }
                }

                if (hasTown || comp.Count >= 3) continue;

                adjCounts.Clear();
                for (int i = 0; i < comp.Count; i++)
                {
                    int cur = comp[i];
                    for (int side = 0; side < 6; side++)
                    {
                        int n = tiles.Next(cur, side);
                        if (n < 0) continue;
                        int ns = map[n];
                        if (ns <= 0 || ns == sec) continue;
                        adjCounts.TryGetValue(ns, out int prev);
                        adjCounts[ns] = prev + 1;
                    }
                }

                int bestSec = 0;
                int bestCount = 0;
                foreach (KeyValuePair<int, int> kv in adjCounts)
                {
                    if (kv.Value > bestCount || (kv.Value == bestCount && kv.Key < bestSec))
                    {
                        bestSec = kv.Key;
                        bestCount = kv.Value;
                    }
                }

                if (bestSec > 0)
                {
                    for (int i = 0; i < comp.Count; i++) map[comp[i]] = bestSec;
                }
            }
        }

        return map;
    }

    /// <summary>
    /// Extracts shared-edge-culled inter-sector frontier segments (and optional coastline edges)
    /// from <paramref name="tiles"/>, optionally applying 1-pass Chaikin smoothing with triple
    /// junctions strictly pinned so neighboring sectors stay crack-free.
    /// </summary>
    public static WarSectorBorderEdge[] Extract(
        ControlTiles tiles,
        int[] tileSectors,
        bool smoothChaikin = true,
        bool includeCoast = false)
    {
        if (tiles == null || tileSectors == null || tileSectors.Length != tiles.Count)
            return Array.Empty<WarSectorBorderEdge>();

        float hw = tiles.TileM * 0.5f;
        float r = tiles.TileM * InvSqrt3;
        float halfR = r * 0.5f;

        var byPair = new Dictionary<PairKey, List<RawSeg>>(32);
        var globalDeg = new Dictionary<VKey, int>(256);

        for (int t = 0; t < tileSectors.Length; t++)
        {
            int s = tileSectors[t];
            if (s <= 0) continue;

            (float cx, float cz) = tiles.Centre(t);
            for (int side = 0; side < 6; side++)
            {
                int n = tiles.Next(t, side);
                int ns = n >= 0 ? tileSectors[n] : 0;

                PairKey pair;
                if (ns > 0 && ns != s)
                {
                    if (s > ns) continue; // emit shared inter-sector frontier once
                    pair = new PairKey(s, ns, false);
                }
                else if (includeCoast && ns <= 0)
                {
                    pair = new PairKey(s, 0, true);
                }
                else
                {
                    continue;
                }

                Pt a = HexCorner(cx, cz, hw, r, halfR, SideVa[side]);
                Pt b = HexCorner(cx, cz, hw, r, halfR, SideVb[side]);

                if (!byPair.TryGetValue(pair, out List<RawSeg> list))
                    byPair[pair] = list = new List<RawSeg>(24);
                list.Add(new RawSeg(a, b));

                globalDeg.TryGetValue(a.Key, out int da);
                globalDeg[a.Key] = da + 1;
                globalDeg.TryGetValue(b.Key, out int db);
                globalDeg[b.Key] = db + 1;
            }
        }

        if (byPair.Count == 0) return Array.Empty<WarSectorBorderEdge>();

        var pairs = new List<PairKey>(byPair.Keys);
        pairs.Sort();

        var output = new List<WarSectorBorderEdge>(pairs.Count * 16);
        var chainPts = new List<Pt>(32);
        var smoothed = new List<Pt>(64);

        for (int p = 0; p < pairs.Count; p++)
        {
            PairKey pair = pairs[p];
            List<RawSeg> segs = byPair[pair];
            var adj = new Dictionary<VKey, List<int>>(segs.Count);
            var used = new bool[segs.Count];

            for (int i = 0; i < segs.Count; i++)
            {
                AddAdj(adj, segs[i].A.Key, i);
                AddAdj(adj, segs[i].B.Key, i);
            }

            // Sort vertex order deterministically before walking chains.
            var verts = new List<VKey>(adj.Keys);
            verts.Sort();

            // Pass 1: open chains starting at pinned triple junctions or degree != 2 vertices.
            for (int vi = 0; vi < verts.Count; vi++)
            {
                VKey v = verts[vi];
                List<int> inc = adj[v];
                if (inc.Count == 2 && globalDeg[v] < 3) continue;

                for (int k = 0; k < inc.Count; k++)
                {
                    int startSeg = inc[k];
                    if (used[startSeg]) continue;
                    WalkChain(segs, adj, globalDeg, used, v, startSeg, chainPts);
                    EmitChain(chainPts, pair, smoothChaikin, globalDeg, smoothed, output);
                }
            }

            // Pass 2: closed unpinned loops.
            for (int vi = 0; vi < verts.Count; vi++)
            {
                VKey v = verts[vi];
                List<int> inc = adj[v];
                for (int k = 0; k < inc.Count; k++)
                {
                    int startSeg = inc[k];
                    if (used[startSeg]) continue;
                    WalkChain(segs, adj, globalDeg, used, v, startSeg, chainPts);
                    EmitChain(chainPts, pair, smoothChaikin, globalDeg, smoothed, output);
                }
            }
        }

        return output.ToArray();
    }

    public static (int Width, int Height) TintSize(float worldX, float worldZ, int maxPx = 512)
    {
        float maxWorld = MathF.Max(worldX, worldZ);
        if (maxWorld <= 0f || maxPx <= 0) return (1, 1);
        float scale = maxPx / maxWorld;
        return (System.Math.Max(1, (int)MathF.Round(worldX * scale)), System.Math.Max(1, (int)MathF.Round(worldZ * scale)));
    }

    /// <summary>
    /// Fills an RGBA32 byte buffer (<paramref name="width"/> * <paramref name="height"/> * 4)
    /// using the coastline mask cached inside <see cref="ControlTiles.Picture"/>. Pure C#, safe off-thread.
    /// </summary>
    public static void BuildTintPixels(
        ControlTiles tiles,
        int[] tileSectors,
        byte[] sectorOwnersById,
        byte viewerSide,
        int width,
        int height,
        byte[] rgba32,
        bool drawShoreRim = true,
        float friendlyAlpha = 0.08f,
        float hostileAlpha = 0.09f,
        float neutralAlpha = 0.04f,
        float rimAlpha = 0.45f,
        int selectedSectorId = 0,
        float selectedAlpha = 0.15f,
        ControlZones contestedControl = null,
        bool[] contestedBySectorId = null,
        float contestedGridStrength = 1.35f)
    {
        if (tiles == null || tileSectors == null || rgba32 == null || width <= 0 || height <= 0) return;
        int pixelCount = width * height;
        if (rgba32.Length < pixelCount * 4) return;

        (ushort[] picTile, byte[] picRim) = tiles.Picture();
        (int picW, int picH) = ControlTiles.PictureSize(tiles.WorldX, tiles.WorldZ);
        if (picW <= 0 || picH <= 0 || picTile.Length < picW * picH || picRim.Length < picW * picH) return;

        Color32[] hexTable = null;
        if (contestedControl != null && contestedBySectorId != null)
        {
            for (int i = 1; i < contestedBySectorId.Length; i++)
            {
                if (contestedBySectorId[i])
                {
                    hexTable = contestedControl.BuildHexLookup(contestedGridStrength, satellite: false);
                    break;
                }
            }
        }

        var isWater = new bool[pixelCount];
        for (int y = 0; y < height; y++)
        {
            int sy = System.Math.Clamp((int)((y + 0.5f) * picH / height), 0, picH - 1);
            int rowBase = y * width;
            int picRow = sy * picW;
            for (int x = 0; x < width; x++)
            {
                int sx = System.Math.Clamp((int)((x + 0.5f) * picW / width), 0, picW - 1);
                int dst = rowBase + x;
                int src = picRow + sx;
                int o = dst * 4;

                if (picRim[src] == ControlTiles.Water)
                {
                    isWater[dst] = true;
                    rgba32[o] = 0;
                    rgba32[o + 1] = 0;
                    rgba32[o + 2] = 0;
                    rgba32[o + 3] = 0;
                    continue;
                }

                int tileIdx = picTile[src];
                int sec = tileIdx < tileSectors.Length ? tileSectors[tileIdx] : 0;
                byte owner = sec > 0 && sectorOwnersById != null && sec < sectorOwnersById.Length
                    ? sectorOwnersById[sec]
                    : (byte)0;

                byte r, g, b;
                float a;
                if (owner != 0 && viewerSide != 0 && owner == viewerSide)
                {
                    r = 40;
                    g = 150;
                    b = 255;
                    a = sec == selectedSectorId && selectedSectorId > 0 ? selectedAlpha : friendlyAlpha;
                }
                else if (owner != 0)
                {
                    r = 255;
                    g = 70;
                    b = 54;
                    a = sec == selectedSectorId && selectedSectorId > 0 ? selectedAlpha : hostileAlpha;
                }
                else
                {
                    r = 170;
                    g = 185;
                    b = 200;
                    a = sec == selectedSectorId && selectedSectorId > 0 ? selectedAlpha : neutralAlpha;
                }

                if (hexTable != null && sec > 0 && sec < contestedBySectorId.Length && contestedBySectorId[sec])
                {
                    float da = sec == selectedSectorId && selectedSectorId > 0 ? 0.14f : 0.09f;
                    int rim = picRim[src] < 64 ? picRim[src] : 0;
                    byte look = contestedControl.LookAt(tileIdx);
                    int idx = look * 64 + rim;
                    if (look != 0 && idx < hexTable.Length)
                    {
                        Color32 hx = hexTable[idx];
                        float sa = hx.a * (1f / 255f);
                        float outA = sa + da * (1f - sa);
                        if (outA > 0.0001f)
                        {
                            float invOutA = 1f / outA;
                            r = (byte)System.Math.Clamp((int)MathF.Round((hx.r * sa + r * da * (1f - sa)) * invOutA), 0, 255);
                            g = (byte)System.Math.Clamp((int)MathF.Round((hx.g * sa + g * da * (1f - sa)) * invOutA), 0, 255);
                            b = (byte)System.Math.Clamp((int)MathF.Round((hx.b * sa + b * da * (1f - sa)) * invOutA), 0, 255);
                        }
                        a = outA;
                    }
                    else if (look == 0 && rim >= 54)
                    {
                        const float sa = 0.28f;
                        float outA = sa + da * (1f - sa);
                        float invOutA = 1f / outA;
                        r = (byte)System.Math.Clamp((int)MathF.Round((245f * sa + r * da * (1f - sa)) * invOutA), 0, 255);
                        g = (byte)System.Math.Clamp((int)MathF.Round((190f * sa + g * da * (1f - sa)) * invOutA), 0, 255);
                        b = (byte)System.Math.Clamp((int)MathF.Round((80f * sa + b * da * (1f - sa)) * invOutA), 0, 255);
                        a = outA;
                    }
                    else
                    {
                        a = da;
                    }
                }

                rgba32[o] = r;
                rgba32[o + 1] = g;
                rgba32[o + 2] = b;
                rgba32[o + 3] = ToByteAlpha(a);
            }
        }

        if (!drawShoreRim) return;
        byte rimByte = ToByteAlpha(rimAlpha);
        byte neutralRimByte = ToByteAlpha(rimAlpha * 0.6f);
        for (int y = 0; y < height; y++)
        {
            int rowBase = y * width;
            for (int x = 0; x < width; x++)
            {
                int dst = rowBase + x;
                if (isWater[dst]) continue;
                bool edge = (x > 0 && isWater[dst - 1])
                    || (x + 1 < width && isWater[dst + 1])
                    || (y > 0 && isWater[dst - width])
                    || (y + 1 < height && isWater[dst + width]);
                if (!edge) continue;

                int o = dst * 4;
                bool isNeutral = rgba32[o] == 170 && rgba32[o + 1] == 185 && rgba32[o + 2] == 200;
                byte target = isNeutral ? neutralRimByte : rimByte;
                if (target > rgba32[o + 3]) rgba32[o + 3] = target;
            }
        }
    }

    private static byte ToByteAlpha(float a) =>
        (byte)System.Math.Clamp((int)MathF.Round(a * 255f), 0, 255);

    private static Pt HexCorner(float cx, float cz, float hw, float r, float halfR, int index) => index switch
    {
        0 => new Pt(cx, cz + r),
        1 => new Pt(cx + hw, cz + halfR),
        2 => new Pt(cx + hw, cz - halfR),
        3 => new Pt(cx, cz - r),
        4 => new Pt(cx - hw, cz - halfR),
        _ => new Pt(cx - hw, cz + halfR),
    };

    private static void AddAdj(Dictionary<VKey, List<int>> adj, VKey key, int segIdx)
    {
        if (!adj.TryGetValue(key, out List<int> list))
            adj[key] = list = new List<int>(3);
        list.Add(segIdx);
    }

    private static void WalkChain(
        List<RawSeg> segs,
        Dictionary<VKey, List<int>> adj,
        Dictionary<VKey, int> globalDeg,
        bool[] used,
        VKey startVertex,
        int startSeg,
        List<Pt> chain)
    {
        chain.Clear();
        RawSeg first = segs[startSeg];
        used[startSeg] = true;
        if (first.A.Key.Equals(startVertex))
        {
            chain.Add(first.A);
            chain.Add(first.B);
        }
        else
        {
            chain.Add(first.B);
            chain.Add(first.A);
        }

        while (true)
        {
            VKey cur = chain[chain.Count - 1].Key;
            if (cur.Equals(startVertex)) break;
            if (globalDeg[cur] >= 3) break;
            List<int> inc = adj[cur];
            if (inc.Count != 2) break;

            int nextSeg = -1;
            for (int i = 0; i < inc.Count; i++)
            {
                if (!used[inc[i]]) { nextSeg = inc[i]; break; }
            }
            if (nextSeg < 0) break;

            used[nextSeg] = true;
            RawSeg seg = segs[nextSeg];
            chain.Add(seg.A.Key.Equals(cur) ? seg.B : seg.A);
        }
    }

    private static void EmitChain(
        List<Pt> chain,
        PairKey pair,
        bool smoothChaikin,
        Dictionary<VKey, int> globalDeg,
        List<Pt> smoothed,
        List<WarSectorBorderEdge> output)
    {
        if (chain.Count < 2) return;

        List<Pt> pts = chain;
        if (smoothChaikin && chain.Count >= 3)
        {
            smoothed.Clear();
            bool closed = chain[0].Key.Equals(chain[chain.Count - 1].Key) && globalDeg[chain[0].Key] < 3;
            if (closed)
            {
                int segCount = chain.Count - 1;
                for (int i = 0; i < segCount; i++)
                {
                    Pt a = chain[i];
                    Pt b = chain[i + 1];
                    smoothed.Add(Lerp(a, b, 0.25f));
                    smoothed.Add(Lerp(a, b, 0.75f));
                }
                smoothed.Add(smoothed[0]);
            }
            else
            {
                // Keep both endpoints (including all triple junctions) strictly pinned.
                smoothed.Add(chain[0]);
                int last = chain.Count - 1;
                for (int i = 0; i < last; i++)
                {
                    Pt a = chain[i];
                    Pt b = chain[i + 1];
                    if (i > 0) smoothed.Add(Lerp(a, b, 0.25f));
                    if (i < last - 1) smoothed.Add(Lerp(a, b, 0.75f));
                }
                smoothed.Add(chain[last]);
            }
            pts = smoothed;
        }

        for (int i = 0; i < pts.Count - 1; i++)
        {
            Pt a = pts[i];
            Pt b = pts[i + 1];
            output.Add(new WarSectorBorderEdge(a.X, a.Z, b.X, b.Z, pair.A, pair.B, pair.IsCoast));
        }
    }

    private static Pt Lerp(Pt a, Pt b, float t) =>
        new Pt(a.X + (b.X - a.X) * t, a.Z + (b.Z - a.Z) * t);
}
