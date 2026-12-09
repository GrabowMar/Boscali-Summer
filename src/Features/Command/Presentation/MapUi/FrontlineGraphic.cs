using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ai.Strategic;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

[RequireComponent(typeof(CanvasRenderer))]
[DefaultExecutionOrder(101)]
internal sealed class FrontlineGraphic : MaskableGraphic
{
    private const int MaximumTraces = FrontlineTraceLimits.MaximumTraces;

    private const int MaximumSmooth = FrontlineTraceLimits.MaximumPoints * 4;
    private const int MaximumSamples = 1600;
    private const int MaximumVertices = 30000;
    private const float StationStep = 5f;
    private const float WashWidth = 7f, CasingHalf = 1.7f, CoreHalf = .65f;
    private const float HotPressure = .35f;

    private static readonly Color32 Casing = new Color32(3, 8, 12, 225);
    private static readonly Color32 OwnWash = Alpha(TacticalSectorGrid.FriendlyTint, 96);
    private static readonly Color32 TheirWash = Alpha(TacticalSectorGrid.HostileTint, 96);
    private static readonly Color32 HotCore = new Color32(255, 203, 126, 250);

    internal static readonly Color32 Ink = new Color32(228, 241, 245, 245);

    private readonly FrontlineTracePoint[] raw = new FrontlineTracePoint[FrontlineTraceLimits.MaximumPoints];
    private readonly int[] lengths = new int[MaximumTraces];
    private readonly float[] pressures = new float[MaximumTraces];
    private readonly int[] order = new int[MaximumTraces];
    private readonly int[] ourSide = new int[MaximumTraces];
    private readonly bool[] closed = new bool[MaximumTraces];
    private readonly int[] smoothStart = new int[MaximumTraces];
    private readonly int[] bounds = new int[MaximumTraces + 1];

    private readonly Vector2[] pass = new Vector2[FrontlineTraceLimits.MaximumPoints * 2];
    private readonly Vector2[] world = new Vector2[MaximumSmooth];
    private readonly Vector2[] projected = new Vector2[MaximumSmooth];
    private readonly Vector2[] stations = new Vector2[MaximumSamples];

    private TacticalSectorGrid grid;
    private ulong drawnFrontlineHash;
    private bool reliefWasDrawing;
    private int reliefRevision;
    private int traceCount;

    private void LateUpdate()
    {
        bool drawing = MfdTerrainRelief.IsDrawing;
        int revision = MfdTerrainRelief.ViewRevision;
        if (drawing == reliefWasDrawing && revision == reliefRevision) return;
        reliefWasDrawing = drawing;
        reliefRevision = revision;
        SetVerticesDirty();
    }

    public void SetSource(TacticalSectorGrid source)
    {
        if (source == grid && (source == null || source.FrontlineHash == drawnFrontlineHash)) return;
        grid = source;
        drawnFrontlineHash = source != null ? source.FrontlineHash : 0UL;
        traceCount = source != null ? Prepare(source) : 0;
        SetVerticesDirty();
    }

    private int Prepare(TacticalSectorGrid source)
    {
        int count = source.CopyFrontlineTraces(raw, lengths, pressures);
        int rawAt = 0;
        for (int i = 0; i < count; i++)
        {
            int n = lengths[i], last = rawAt + n - 1;
            ourSide[i] = VoteSide(source, rawAt, n);
            float dx = raw[rawAt].X - raw[last].X, dz = raw[rawAt].Z - raw[last].Z;
            closed[i] = n > 3 && dx * dx + dz * dz < 1f;

            int slot = smoothStart[i] = rawAt * 4;
            for (int p = 0; p < n; p++) world[slot + p] = new Vector2(raw[rawAt + p].X, raw[rawAt + p].Z);
            int once = CornerCut(world, slot, n, pass, 0, closed[i]);
            lengths[i] = CornerCut(pass, 0, once, world, slot, closed[i]);
            rawAt += n;
        }

        for (int i = 0; i < count; i++)
        {
            int at = i - 1;
            while (at >= 0 && pressures[order[at]] < pressures[i]) { order[at + 1] = order[at]; at--; }
            order[at + 1] = i;
        }
        return count;
    }

    private static int CornerCut(Vector2[] src, int from, int n, Vector2[] dst, int to, bool loop)
    {
        if (n < 3) { System.Array.Copy(src, from, dst, to, n); return n; }
        int w = to;
        if (!loop) dst[w++] = src[from];
        for (int p = from; p + 1 < from + n; p++)
        {
            Vector2 a = src[p], b = src[p + 1];
            dst[w++] = a * .75f + b * .25f;
            dst[w++] = a * .25f + b * .75f;
        }
        dst[w] = loop ? dst[to] : src[from + n - 1];
        return w + 1 - to;
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        if (grid == null || traceCount <= 0 || !isActiveAndEnabled) return;
        float worldSizeX = grid.WorldSizeX, worldSizeZ = grid.WorldSizeY;
        if (!(worldSizeX > 0f) || !(worldSizeZ > 0f)) return;
        Rect rect = rectTransform.rect;
        if (rect.width < 4f || rect.height < 4f) return;
        float scale = Mathf.Abs(transform.lossyScale.x);
        if (!(scale > 1e-4f)) scale = 1f;

        float total = 0f;
        for (int t = 0; t < traceCount; t++)
        {
            int s = smoothStart[t], e = s + lengths[t];
            for (int p = s; p < e; p++)
            {
                projected[p] = ToPixels(world[p], rect, worldSizeX, worldSizeZ, scale);
                if (p > s) total += (projected[p] - projected[p - 1]).magnitude;
            }
        }

        float density = Mathf.Max(StationStep, total / MaximumSamples);

        int written = 0;
        for (int t = 0; t < traceCount; t++)
        {
            int index = order[t];
            bounds[t] = written;
            if (written < MaximumSamples && lengths[index] >= 2)
                written = Sample(smoothStart[index], lengths[index], density, written);
            bounds[t + 1] = written;
        }
        Paint(vh, 1f / scale);
    }

    private int Sample(int from, int count, float density, int written)
    {
        float travel = 0f;
        for (int p = from; p + 1 < from + count && written < MaximumSamples; p++)
        {
            Vector2 a = projected[p], delta = projected[p + 1] - a;
            float segment = delta.magnitude;
            if (segment > .01f)
            {
                float at = travel;
                for (; at < segment && written < MaximumSamples; at += density)
                    stations[written++] = a + delta * (at / segment);
                travel = at - segment;
            }
        }
        if (written < MaximumSamples) stations[written++] = projected[from + count - 1];
        return written;
    }

    private void Paint(VertexHelper vh, float toLocal)
    {
        for (int t = 0; t < traceCount; t++)
        {
            int start = bounds[t], end = bounds[t + 1], count = end - start;
            if (count < 2) continue;
            if (vh.currentVertCount + count * 24 > MaximumVertices) return;

            int index = order[t], side = ourSide[index];
            bool hot = pressures[index] >= HotPressure, loop = closed[index];
            if (side != 0)
            {
                MapStroke.Band(vh, stations, start, end, toLocal, side, WashWidth, OwnWash, loop);
                MapStroke.Band(vh, stations, start, end, toLocal, -side, WashWidth, TheirWash, loop);
            }
            MapStroke.Ribbon(vh, stations, start, end, toLocal, CasingHalf, 1.2f, Casing, loop);
            MapStroke.Ribbon(vh, stations, start, end, toLocal, CoreHalf, .9f, hot ? HotCore : Ink, loop);
            if (side != 0) PaintTacticalMarks(vh, start, end, toLocal, -side, hot);
        }
    }

    private void PaintTacticalMarks(VertexHelper vh, int start, int end, float toLocal, float enemySide, bool hot)
    {
        float accum = 14f;
        for (int i = start + 1; i < end - 1; i++)
        {
            if (vh.currentVertCount + 36 > MaximumVertices) return;
            Vector2 seg = stations[i] - stations[i - 1];
            float segLen = seg.magnitude;
            if (segLen < 0.01f) continue;
            accum += segLen;
            if (accum < 28f) continue;
            accum = 0f;

            Vector2 away = stations[i + 1] - stations[i - 1];
            float awayLen = away.magnitude;
            if (awayLen < 0.01f) continue;
            Vector2 tang = away / awayLen;
            Vector2 outDir = new Vector2(-tang.y, tang.x) * enemySide;
            Vector2 pos = stations[i] * toLocal;

            if (hot)
            {
                Vector2 tip = pos + outDir * (4.8f * toLocal);
                Vector2 wingA = pos + outDir * (1.2f * toLocal) + tang * (2.6f * toLocal);
                Vector2 wingB = pos + outDir * (1.2f * toLocal) - tang * (2.6f * toLocal);
                MapStroke.Segment(vh, wingA, tip, 1.15f * toLocal, 0.8f * toLocal, Casing);
                MapStroke.Segment(vh, wingB, tip, 1.15f * toLocal, 0.8f * toLocal, Casing);
                MapStroke.Segment(vh, wingA, tip, 0.62f * toLocal, 0.8f * toLocal, HotCore);
                MapStroke.Segment(vh, wingB, tip, 0.62f * toLocal, 0.8f * toLocal, HotCore);
            }
            else
            {
                Vector2 a = pos + outDir * (0.9f * toLocal);
                Vector2 b = pos + outDir * (3.6f * toLocal);
                MapStroke.Segment(vh, a, b, 1.1f * toLocal, 0.8f * toLocal, Casing);
                MapStroke.Segment(vh, a, b, 0.58f * toLocal, 0.8f * toLocal, Ink);
            }
        }
    }

    private int VoteSide(TacticalSectorGrid source, int start, int count)
    {
        if (count < 2) return 0;
        float reach = Mathf.Max(250f, source.CellSize * 1.2f);
        int vote = 0, stride = Mathf.Max(1, (count - 1) / 8);
        for (int p = start; p + 1 < start + count; p += stride)
        {
            float dx = raw[p + 1].X - raw[p].X, dz = raw[p + 1].Z - raw[p].Z, len = Mathf.Sqrt(dx * dx + dz * dz);
            if (len < 1f) continue;
            float mx = (raw[p].X + raw[p + 1].X) * .5f, mz = (raw[p].Z + raw[p + 1].Z) * .5f;
            float lx = -dz / len * reach, lz = dx / len * reach;
            vote += Side(source, mx + lx, mz + lz) - Side(source, mx - lx, mz - lz);
        }
        return vote > 0 ? 1 : vote < 0 ? -1 : 0;
    }

    private static int Side(TacticalSectorGrid source, float x, float z)
    {
        if (!source.WorldToCell(x, z, out int col, out int row)) return 0;
        SectorControl s = source.GetSectorControl(col, row);
        return s == SectorControl.Friendly ? 1 : s == SectorControl.Hostile ? -1 : 0;
    }

    private static Color32 Alpha(Color32 c, byte a) { c.a = a; return c; }

    private static Vector2 ToPixels(Vector2 point, Rect rect, float worldSizeX, float worldSizeZ, float scale)
    {
        if (MfdTerrainRelief.TryProject(point.x, point.y, rect, out Vector2 projected))
            return projected * scale;
        float u = Mathf.Clamp01(point.x / worldSizeX + 0.5f);
        float v = Mathf.Clamp01(point.y / worldSizeZ + 0.5f);
        return new Vector2(rect.xMin + u * rect.width, rect.yMin + v * rect.height) * scale;
    }
}
