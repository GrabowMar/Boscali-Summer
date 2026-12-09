using System;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;

namespace BoscaliSummer.Features.Cockpit.Domain.Scope;

internal enum StrikePhase : byte { Warn, Fall, Flight, Impact, Effect, Done }

internal static class StrikeMath
{
    public const int MaxTracks = 3;

    public const float Hold = 3.2f;

    public const float RodFall = 8f;

    public const float DangerCloseM = 1500f;

    public const float ConvergeSeconds = 3.2f;

    public const float TraceCaution = 60f, TraceWarning = 85f;

    public const float Top = 32f, BasePitch = 46f, LowerH = 100f, LowerRef = 174f, MaxPitch = 150f;

    public const float BesideLower = 140f;

    public static bool Kinetic(StrikeKind kind) => kind == StrikeKind.Rod || kind == StrikeKind.Prsm || kind == StrikeKind.Cruise;

    public static StrikePhase Phase(in StrikeTrack t)
    {
        if (t.Eta > 0f)
            return t.Kind == StrikeKind.Rod && t.Eta > RodFall ? StrikePhase.Warn : t.Kind == StrikeKind.Rod ? StrikePhase.Fall : StrikePhase.Flight;
        float since = -t.Eta;
        if (since < Hold) return StrikePhase.Impact;
        return since < t.Linger ? StrikePhase.Effect : StrikePhase.Done;
    }

    public static bool InFlight(in StrikeTrack t) => t.Eta > 0f;

    public static bool Live(in StrikeTrack t) => Phase(t) != StrikePhase.Done;

    public static float Along(in StrikeTrack t)
    {
        if (t.Eta <= 0f) return 1f;
        if (t.Kind == StrikeKind.Rod) return t.Eta >= RodFall ? 0f : 1f - t.Eta / RodFall;
        return Scalar.Clamp01(1f - t.Eta / Math.Max(0.1f, t.Lead));
    }

    public static float Curve(in StrikeTrack t)
    {
        float s = Along(t);
        return t.Kind == StrikeKind.Rod ? (float)Math.Pow(s, 1.7) : s;
    }

    public static float Dwell(in StrikeTrack t) => Scalar.Clamp01((t.Eta - RodFall) / Math.Max(1f, t.Lead - RodFall));

    public static int Leg(in StrikeTrack t) => 1 + Math.Min(Math.Max(0, t.Legs), (int)Math.Floor(Along(t) * (t.Legs + 1)));

    public static int LegCount(in StrikeTrack t) => Math.Max(0, t.Legs) + 1;

    public static int Soonest(StrikeTrack[] tracks, int count)
    {
        int best = -1;
        for (int i = 0; i < count && i < tracks.Length; i++)
            if (InFlight(tracks[i]) && (best < 0 || tracks[i].Eta < tracks[best].Eta)) best = i;
        return best;
    }

    public static bool Close(in StrikeTrack t) => Kinetic(t.Kind) && InFlight(t) && t.RangeM <= Math.Max(DangerCloseM, 3f * t.RadiusM);

    public static float Pitch(int n, float avail) => n <= 0 ? BasePitch : Math.Max(BasePitch, Math.Min(MaxPitch, (float)Math.Floor(avail / n)));

    public static float Start(int n, float pitch, float avail, bool lower) => lower ? Top : Top + Math.Max(0f, (avail - n * pitch) / 2f);

    public static float LowerTop(int tracks, float bodyH) => tracks > 0 ? bodyH - LowerH : Top + (bodyH - Top - LowerH) / 2f;

    public static float Depth(float pitch) => (pitch - 16f) / 30f;

    public static ScopeTone TraceTone(float trace) => trace >= TraceWarning ? ScopeTone.Red : trace >= TraceCaution ? ScopeTone.Amber : ScopeTone.Ink;

    public static float SatFill(float left, float total) => total <= 0f ? 0f : Scalar.Clamp01(left / total);

    public static bool SatLate(float left) => left > 0f && left < 4f;

    public const float AllocFull = 60f;
}

internal static class OpsScopeWords
{
    private static readonly string[] Names = { "KINETIC ROD", "PRSM STRIKE", "CRUISE SALVO", "EMP STRIKE", "DECOY BARRAGE" };
    private static readonly string[] Shorts = { "ROD", "PRSM", "CRUISE", "EMP", "DECOY" };
    private static readonly string[] Nodes = { "RDR", "C2", "RLY", "UPL", "DC" };
    private static readonly string[] Clocks = new string[3600];
    private static readonly string[,] Legs = new string[8, 8];

    public static string Name(StrikeKind kind) => Names[(int)kind];

    public static string Short(StrikeKind kind) => Shorts[(int)kind];

    public static string Node(ChainNodeKind kind) => Nodes[(int)kind];

    private static readonly string[] Hops = { "HOP RDR ", "HOP C2 ", "HOP RLY ", "HOP UPL ", "HOP DC " };
    private static readonly string[] Helds = { "HELD RDR", "HELD C2", "HELD RLY", "HELD UPL", "HELD DC" };

    public static string Hop(ChainNodeKind kind) => Hops[(int)kind];

    public static string Held(ChainNodeKind kind) => Helds[(int)kind];

    public static string Phase(in StrikeTrack t, StrikePhase phase)
    {
        switch (phase)
        {
            case StrikePhase.Warn: return "WARN";
            case StrikePhase.Fall: return "FALL";
            case StrikePhase.Impact: return t.Kind == StrikeKind.Prsm ? "SPLASH" : "IMPACT";
            case StrikePhase.Effect: return "ACTIVE";
            case StrikePhase.Done: return "DONE";
        }
        if (t.Kind != StrikeKind.Cruise || t.Legs <= 0) return "FLIGHT";
        int leg = StrikeMath.Leg(t), count = StrikeMath.LegCount(t);
        if (leg >= Legs.GetLength(0) || count >= Legs.GetLength(1)) return "FLIGHT";
        return Legs[leg, count] ?? (Legs[leg, count] = "LEG " + leg + "/" + count);
    }

    public static string Clock(float seconds)
    {
        int s = float.IsNaN(seconds) ? 0 : (int)Math.Ceiling(Math.Max(0f, Math.Min(3599f, seconds)));
        return Clocks[s] ?? (Clocks[s] = (s / 60) + ":" + (s % 60 < 10 ? "0" : "") + (s % 60));
    }

    public static string Perk(in PerkTile p) => p.State == PerkPhase.Ready ? "RDY" : p.State == PerkPhase.Armed ? "ARMED" : Clock(p.Cooldown);

    public static string Money(int credits)
    {
        if (credits < 1000) return "$" + Math.Max(0, credits);
        float k = credits / 1000f;
        return "$" + (k < 100f ? k.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) : ((int)k).ToString(System.Globalization.CultureInfo.InvariantCulture)) + "K";
    }

    public static string Multiplier(float multiplier) =>
        multiplier <= 0f || Math.Abs(multiplier - 1f) < 0.005f ? null : "x" + multiplier.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
}

internal enum LabelSpots : byte { Threat, Shot }

internal sealed class KeepOut
{
    public const int Capacity = 48;

    private readonly float[] box = new float[Capacity * 4];
    private int count, wedge = -1;

    public int Count => count;

    public void Clear() { count = 0; wedge = -1; }

    public void AddWedge(float x, float y, float w, float h)
    {
        if (count >= Capacity) return;
        wedge = count;
        Add(x, y, w, h);
    }

    public void Add(float x, float y, float w, float h)
    {
        if (count >= Capacity) return;
        int o = count++ * 4;
        box[o] = x; box[o + 1] = y; box[o + 2] = w; box[o + 3] = h;
    }

    public void Place(LabelSpots spots, float px, float py, float w, float h, ReadOnlySpan<float> segs, float xMin, float xMax, float yMin, float yMax,
        out float x, out float y, int preferSide = 0)
    {
        bool shot = spots == LabelSpots.Shot;
        int n = shot ? 8 : wedge < 0 ? 6 : 16;
        float bestCost = float.MaxValue;
        x = y = 0f;
        for (int i = 0; i < n; i++)
        {
            float dx, dy;
            if (i < (shot ? 8 : 6)) Spot(shot, i, w, h, out dx, out dy);
            else
            {
                int j = i - 6, side = (j >> 1) == 0 ? 0 : (j >> 1) == 1 ? -48 : (j >> 1) == 2 ? 48 : (j >> 1) == 3 ? -90 : 90;
                float cx = box[wedge * 4] + box[wedge * 4 + 2] / 2f - w / 2f + side;
                dx = cx - px;
                dy = (j & 1) == 0 ? box[wedge * 4 + 1] - h - py : box[wedge * 4 + 1] + box[wedge * 4 + 3] + 22f - py;
            }
            float rx = (float)Math.Round(Scalar.Clamp(px + dx, xMin, xMax - w)), ry = (float)Math.Round(Scalar.Clamp(py + dy, yMin, yMax - h));
            float cost = i * (shot ? 0.4f : 0.5f) + (preferSide < 0 && dx > 0f ? 3f : preferSide > 0 && dx < 0f ? 3f : 0f);
            if (!shot) cost += 0.3f * (float)Math.Sqrt((rx + w / 2f - px) * (rx + w / 2f - px) + (ry + h / 2f - py) * (ry + h / 2f - py));
            for (int k = 0; k < count; k++) cost += Overlap(rx, ry, w, h, box[k * 4], box[k * 4 + 1], box[k * 4 + 2], box[k * 4 + 3]) * (shot ? 0.35f : k == wedge ? 4f : 0.3f);
            for (int s = 0; s + 3 < segs.Length; s += 4) cost += SegHits(rx, ry, w, h, segs[s], segs[s + 1], segs[s + 2], segs[s + 3], shot ? 14 : 12) * (shot ? 10f : 12f);
            if (cost < bestCost) { bestCost = cost; x = rx; y = ry; }
        }
        Add(x, y, w, h);
    }

    public bool LeaderCrosses(float x1, float y1, float x2, float y2, float px, float py) => LeaderCrosses(x1, y1, x2, y2, px, py, count - 1);

    public bool LeaderCrosses(float x1, float y1, float x2, float y2, float px, float py, int own)
    {
        for (int k = 0; k < count; k++)
        {
            if (k == wedge || k == own) continue;
            float bx = box[k * 4], by = box[k * 4 + 1], bw = box[k * 4 + 2], bh = box[k * 4 + 3];
            if (Math.Abs(bx + bw / 2f - px) < 14f && Math.Abs(by + bh / 2f - py) < 14f) continue;
            if (SegHits(bx, by, bw, bh, x1, y1, x2, y2, 12) > 0) return true;
        }
        return false;
    }

    public bool Overprints(int index)
    {
        int o = index * 4;
        for (int k = 0; k < index; k++)
            if (k != wedge && Overlap(box[o], box[o + 1], box[o + 2], box[o + 3], box[k * 4], box[k * 4 + 1], box[k * 4 + 2], box[k * 4 + 3]) > 0f) return true;
        return false;
    }

    public const float Gap = 4f;

    public float OverlapCost(float x, float y, float w, float h)
    {
        float area = 0f;
        for (int k = 0; k < count; k++) area += Overlap(x - Gap, y - Gap, w + 2f * Gap, h + 2f * Gap, box[k * 4], box[k * 4 + 1], box[k * 4 + 2], box[k * 4 + 3]);
        return area;
    }

    private const float DegToRad = (float)(Math.PI / 180.0);

    public bool PlaceRadar(float cx, float cy, float r, float bearing, float w, float h, ReadOnlySpan<float> spokes, float xMin, float xMax, float yMin, float yMax, out float x, out float y, bool atRim = true)
    {
        float rim = atRim ? r : 0f;
        float best = float.MaxValue;
        x = y = 0f;
        for (int i = 0; i < 6; i++)
        {
            float sx, sy, a = (i == 5 ? bearing : bearing + (i == 0 ? 0f : i == 1 ? 14f : i == 2 ? -14f : i == 3 ? 28f : -28f)) * DegToRad, sin = (float)Math.Sin(a), cos = (float)Math.Cos(a);
            if (i < 5) { sx = cx + sin * (r + 4f + w / 2f) - w / 2f; sy = cy - cos * (r + 4f + h / 2f) - h / 2f; }
            else { sx = cx + sin * (r - 22f) - w / 2f; sy = cy - cos * (r - 22f) - h / 2f; }
            float rx = (float)Math.Round(Scalar.Clamp(sx, xMin, xMax - w)), ry = (float)Math.Round(Scalar.Clamp(sy, yMin, yMax - h));
            float cost = i * 2f + (Math.Abs(rx - sx) + Math.Abs(ry - sy)) * 2f + OverlapCost(rx, ry, w, h) * 0.5f + Inside(rx, ry, w, h, cx, cy, rim);
            if (cost < best) { best = cost; x = rx; y = ry; }
        }
        float fx = x, fy = y;
        Free(w, h, spokes, xMin, xMax, yMin, yMax, ref x, ref y, cx, cy, rim);
        Add(x, y, w, h);
        return x != fx || y != fy;
    }

    public void Free(float w, float h, ReadOnlySpan<float> segs, float xMin, float xMax, float yMin, float yMax, ref float x, ref float y, float rimX = 0f, float rimY = 0f, float rimR = 0f)
    {
        float own = OverlapCost(x, y, w, h) * Dear + Hits(x, y, w, h, segs) * OnLine + Inside(x, y, w, h, rimX, rimY, rimR);
        if (own <= 0f) return;
        float stepX = Math.Max(4f, w / 2f), stepY = Math.Max(4f, h / 2f), best = own, bx = x, by = y;
        int cols = (int)Math.Ceiling(Math.Max(0f, xMax - w - xMin) / stepX) + 1, rows = (int)Math.Ceiling(Math.Max(0f, yMax - h - yMin) / stepY) + 1, bestAt = -1;
        // Same pick as scanning every cell in row order (cheapest, first wins ties), but the cells round the start go first,
        // so the distance term alone rules out most of the grid: the full scan cost ~110 us a label on a busy RWR page.
        int i0 = Math.Clamp((int)Math.Round((x - xMin) / stepX), 0, cols - 1), j0 = Math.Clamp((int)Math.Round((y - yMin) / stepY), 0, rows - 1);
        for (int pass = 0; pass < 2; pass++)
        {
            int jA = pass == 0 ? Math.Max(0, j0 - 4) : 0, jB = pass == 0 ? Math.Min(rows, j0 + 5) : rows;
            int iA = pass == 0 ? Math.Max(0, i0 - 2) : 0, iB = pass == 0 ? Math.Min(cols, i0 + 3) : cols;
            for (int j = jA; j < jB; j++)
            {
                float gy = (float)Math.Round(Scalar.Clamp(yMin + j * stepY, yMin, Math.Max(yMin, yMax - h)));
                for (int i = iA; i < iB; i++)
                {
                    float gx = (float)Math.Round(Scalar.Clamp(xMin + i * stepX, xMin, Math.Max(xMin, xMax - w)));
                    if (Math.Abs(gx - x) + Math.Abs(gy - y) > best) continue;
                    float cost = OverlapCost(gx, gy, w, h) * Dear + Hits(gx, gy, w, h, segs) * OnLine + Inside(gx, gy, w, h, rimX, rimY, rimR) + Math.Abs(gx - x) + Math.Abs(gy - y);
                    int at = j * cols + i;
                    if (cost < best || (cost == best && at < bestAt)) { best = cost; bestAt = at; bx = gx; by = gy; }
                }
            }
        }
        x = bx;
        y = by;
    }

    private const float Dear = 10000f, OnLine = 1000f;

    private const float RimSlack = 12f, InsideCost = 40f;

    private static float Inside(float x, float y, float w, float h, float cx, float cy, float r)
    {
        if (r <= 0f) return 0f;
        float nx = Scalar.Clamp(cx, x, x + w) - cx, ny = Scalar.Clamp(cy, y, y + h) - cy;
        return Math.Max(0f, r - RimSlack - (float)Math.Sqrt(nx * nx + ny * ny)) * InsideCost;
    }

    private static int Hits(float x, float y, float w, float h, ReadOnlySpan<float> segs)
    {
        int hits = 0;
        for (int s = 0; s + 3 < segs.Length; s += 4)
        {
            if (Math.Max(segs[s], segs[s + 2]) < x - 1f || Math.Min(segs[s], segs[s + 2]) > x + w + 1f || Math.Max(segs[s + 1], segs[s + 3]) < y - 1f || Math.Min(segs[s + 1], segs[s + 3]) > y + h + 1f) continue;
            hits += SegHits(x, y, w, h, segs[s], segs[s + 1], segs[s + 2], segs[s + 3], 24);
        }
        return hits;
    }

    private static void Spot(bool shot, int i, float w, float h, out float dx, out float dy)
    {
        if (shot)
            switch (i)
            {
                case 0: dx = 11f; dy = -h / 2f; return;
                case 1: dx = 11f; dy = -h - 6f; return;
                case 2: dx = 11f; dy = 6f; return;
                case 3: dx = -11f - w; dy = -h / 2f; return;
                case 4: dx = -11f - w; dy = -h - 6f; return;
                case 5: dx = -11f - w; dy = 6f; return;
                case 6: dx = -w / 2f; dy = -h - 12f; return;
                default: dx = -w / 2f; dy = 12f; return;
            }
        switch (i)
        {
            case 0: dx = 12f; dy = -h - 4f; return;
            case 1: dx = 12f; dy = 4f; return;
            case 2: dx = -12f - w; dy = -h - 4f; return;
            case 3: dx = -12f - w; dy = 4f; return;
            case 4: dx = -w / 2f; dy = -h - 13f; return;
            default: dx = -w / 2f; dy = 13f; return;
        }
    }

    public void Get(int index, out float x, out float y, out float w, out float h)
    {
        int o = index * 4;
        x = box[o]; y = box[o + 1]; w = box[o + 2]; h = box[o + 3];
    }

    public int Untangle(ReadOnlySpan<float> anchors, ReadOnlySpan<int> own, int n, ReadOnlySpan<float> spokes, float cx = 0f, float cy = 0f, float r = 0f, float xMin = float.MinValue, float xMax = float.MaxValue)
    {
        rimX = cx; rimY = cy; rimR = r;
        int trades = 0;
        for (int pass = 0; pass < n * n; pass++)
        {
            bool changed = false;
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                {
                    int a = own[i] * 4, b = own[j] * 4;
                    if (!Cross(anchors[2 * i], anchors[2 * i + 1], a, anchors[2 * j], anchors[2 * j + 1], b)) continue;
                    float ay = (float)Math.Round(box[b + 1] + box[b + 3] / 2f - box[a + 3] / 2f), by = (float)Math.Round(box[a + 1] + box[a + 3] / 2f - box[b + 3] / 2f);

                    for (int mode = 0; mode < 2; mode++)
                    {
                        float ax = mode == 0 ? (float)Math.Round(box[b] + box[b + 2] / 2f - box[a + 2] / 2f) : box[a], bx = mode == 0 ? (float)Math.Round(box[a] + box[a + 2] / 2f - box[b + 2] / 2f) : box[b];
                        if (ax < xMin || bx < xMin || ax + box[a + 2] > xMax || bx + box[b + 2] > xMax) continue;
                        if (!CanTrade(ax, ay, a, bx, by, b, own[i], own[j], spokes)) continue;
                        box[a] = ax; box[a + 1] = ay; box[b] = bx; box[b + 1] = by;
                        trades++;
                        changed = true;
                        break;
                    }
                }
            if (!changed) break;
        }
        return trades;
    }

    public void DropCrossing(ReadOnlySpan<float> anchors, ReadOnlySpan<int> own, int n, Span<bool> drawn)
    {
        for (int i = 0; i < n; i++)
            for (int j = 0; j < i && drawn[i]; j++)
                if (drawn[j] && Cross(anchors[2 * i], anchors[2 * i + 1], own[i] * 4, anchors[2 * j], anchors[2 * j + 1], own[j] * 4)) drawn[i] = false;
    }

    private bool CanTrade(float ax, float ay, int a, float bx, float by, int b, int skipA, int skipB, ReadOnlySpan<float> spokes) =>
        !OnOthers(ax, ay, box[a + 2], box[a + 3], skipA, skipB) && !OnOthers(bx, by, box[b + 2], box[b + 3], skipA, skipB)
        && Overlap(ax - Gap, ay - Gap, box[a + 2] + 2f * Gap, box[a + 3] + 2f * Gap, bx, by, box[b + 2], box[b + 3]) <= 0f
        && Hits(ax, ay, box[a + 2], box[a + 3], spokes) + Hits(bx, by, box[b + 2], box[b + 3], spokes) <= Hits(box[a], box[a + 1], box[a + 2], box[a + 3], spokes) + Hits(box[b], box[b + 1], box[b + 2], box[b + 3], spokes)
        && Inside(ax, ay, box[a + 2], box[a + 3], rimX, rimY, rimR) + Inside(bx, by, box[b + 2], box[b + 3], rimX, rimY, rimR)
            <= Inside(box[a], box[a + 1], box[a + 2], box[a + 3], rimX, rimY, rimR) + Inside(box[b], box[b + 1], box[b + 2], box[b + 3], rimX, rimY, rimR);

    private float rimX, rimY, rimR;

    private bool Cross(float x1, float y1, int a, float x2, float y2, int b)
    {
        float ex1 = Scalar.Clamp(x1, box[a], box[a] + box[a + 2]), ey1 = Scalar.Clamp(y1, box[a + 1], box[a + 1] + box[a + 3]);
        float ex2 = Scalar.Clamp(x2, box[b], box[b] + box[b + 2]), ey2 = Scalar.Clamp(y2, box[b + 1], box[b + 1] + box[b + 3]);
        return SegmentsCross(x1, y1, ex1, ey1, x2, y2, ex2, ey2);
    }

    public static bool SegmentsCross(float ax, float ay, float bx, float by, float cx, float cy, float dx, float dy)
    {
        float d1 = Side(cx, cy, dx, dy, ax, ay), d2 = Side(cx, cy, dx, dy, bx, by), d3 = Side(ax, ay, bx, by, cx, cy), d4 = Side(ax, ay, bx, by, dx, dy);
        return d1 * d2 < 0f && d3 * d4 < 0f;
    }

    private static float Side(float ax, float ay, float bx, float by, float px, float py) => (bx - ax) * (py - ay) - (by - ay) * (px - ax);

    private bool OnOthers(float x, float y, float w, float h, int skipA, int skipB)
    {
        for (int k = 0; k < count; k++)
            if (k != skipA && k != skipB && Overlap(x - Gap, y - Gap, w + 2f * Gap, h + 2f * Gap, box[k * 4], box[k * 4 + 1], box[k * 4 + 2], box[k * 4 + 3]) > 0f) return true;
        return false;
    }

    public static float Overlap(float ax, float ay, float aw, float ah, float bx, float by, float bw, float bh)
    {
        float w = Math.Min(ax + aw, bx + bw) - Math.Max(ax, bx), h = Math.Min(ay + ah, by + bh) - Math.Max(ay, by);
        return w > 0f && h > 0f ? w * h : 0f;
    }

    public static int SegHits(float rx, float ry, float rw, float rh, float x1, float y1, float x2, float y2, int samples)
    {
        int hits = 0;
        for (int i = 0; i <= samples; i++)
        {
            float u = (float)i / samples, x = x1 + (x2 - x1) * u, y = y1 + (y2 - y1) * u;
            if (x >= rx - 1f && x <= rx + rw + 1f && y >= ry - 1f && y <= ry + rh + 1f) hits++;
        }
        return hits;
    }
}
