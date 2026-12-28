using System.Collections.Generic;
using BoscaliSummer.Core.Ui;
using UnityEngine;
using UnityEngine.UI;

namespace BoscaliSummer.Features.Command.Presentation;

// The lens is a second mesh beneath the contacts. Paths are clipped before entering the vertex buffer.
internal sealed partial class SatelliteInk : MaskableGraphic
{
    internal static readonly Color32 LandingZoneInk = new Color32(150, 232, 168, 255);
    private const float LandingZoneRadius = 12f;

    private struct Stroke { internal Vector2 A, B; internal Color32 Ink; internal float Width; }
    private struct FillQuad { internal Vector2 A, B, C, D; internal Color32 CA, CB, CC, CD; }
    private readonly List<Stroke> strokes = new List<Stroke>(256);
    private readonly List<FillQuad> fills = new List<FillQuad>(256);
    private readonly WarMapPins planPins = new WarMapPins();
    private DynamicMap map;
    private Matrix4x4 toSurface;
    private Rect bounds;
    private float pixel, nextRead;
    private uint signature, previous;
    internal int Segments => strokes.Count;
    internal float Pixel => pixel;
    internal int OpsSiteCount { get; private set; }
    internal int OpsEffectCount { get; private set; }
    internal int OpsMissionCount { get; private set; }
    internal int DrawnOpsMask { get; private set; }
    private readonly (Vector2 Anchor, Vector2 Point, WarOpsSiteView Site)[] opsMarks = new (Vector2, Vector2, WarOpsSiteView)[64];
    private readonly int[] cluster = new int[64];
    private readonly Vector2[] slots = new Vector2[64];
    internal bool InView(Vector2 point) => bounds.Contains(point);
    internal void Invalidate() => nextRead = 0f;

    // Vanilla's camera cone lives under the opaque relief image, so it is redrawn here from the live camera pose.
    private const float ConeLength = 58f;
    private SatelliteCone cone;
    private int coneKey;

    private void UpdateCone()
    {
        bool on = false;
        Vector2 apex = default, left = default, right = default;
        CameraStateManager cams = SceneSingleton<CameraStateManager>.i;
        Camera cam = cams != null ? cams.mainCamera : null;
        if (map != null && cam != null && pixel > 0f)
        {
            GlobalPosition at = cams.transform.GlobalPosition();
            float heading = cams.transform.eulerAngles.y * Mathf.Deg2Rad;
            float aspect = cam.aspect > .1f ? cam.aspect : 1.78f;
            float half = Mathf.Clamp(Mathf.Atan(Mathf.Tan(cam.fieldOfView * .5f * Mathf.Deg2Rad) * aspect), .2f, 1.2f);
            if (ProjectAir(at, out apex) &&
                ConeEdgeDirection(at, heading - half, apex, out left) &&
                ConeEdgeDirection(at, heading + half, apex, out right))
            {
                on = true;
                left = apex + left * (ConeLength * pixel);
                right = apex + right * (ConeLength * pixel);
            }
        }
        int key = on ? 17 : 0;
        if (on)
        {
            key = key * 31 + Mathf.RoundToInt(apex.x * 4f);
            key = key * 31 + Mathf.RoundToInt(apex.y * 4f);
            key = key * 31 + Mathf.RoundToInt(left.x * 4f);
            key = key * 31 + Mathf.RoundToInt(left.y * 4f);
            key = key * 31 + Mathf.RoundToInt(right.x * 4f);
            key = key * 31 + Mathf.RoundToInt(right.y * 4f);
            key = key * 31 + Mathf.RoundToInt(pixel * 100f);
        }
        if (key == coneKey) return;
        coneKey = key;
        if (cone == null)
        {
            RectTransform host = AvLay.Child(rectTransform, "NOAvionics.SatelliteCone");
            AvLay.Fill(host);
            cone = host.gameObject.AddComponent<SatelliteCone>();
            cone.raycastTarget = false;
        }
        cone.Set(on, apex, left, right, pixel);
    }

    // At the camera's own height, so on a tilted map the cone starts at the aircraft's icon and not on the sea below it.
    private bool ProjectAir(GlobalPosition at, out Vector2 point)
    {
        if (!MfdTerrainRelief.TryProjectAirTrack(at, out point)) return false;
        point = toSurface.MultiplyPoint3x4(point);
        return float.IsFinite(point.x) && float.IsFinite(point.y);
    }

    private bool ConeEdgeDirection(GlobalPosition at, float angle, Vector2 apex, out Vector2 direction)
    {
        direction = default;
        if (!ProjectAir(new GlobalPosition(at.x + Mathf.Sin(angle) * 1000f, at.y, at.z + Mathf.Cos(angle) * 1000f), out Vector2 far)) return false;
        Vector2 delta = far - apex;
        if (delta.sqrMagnitude < .0001f) return false;
        direction = delta.normalized;
        return true;
    }

    protected override void OnDisable()
    {
        planPins.Hide();
        base.OnDisable();
    }

    protected override void OnDestroy()
    {
        planPins.Dispose();
        base.OnDestroy();
    }

    internal void Refresh(DynamicMap owner, bool moved)
    {
        bool unifiedWarActive = WarState.Available && CommandOverlayState.WarLayerEnabled &&
            CommandOverlayState.MapProjection.TheaterVectorHost != null;
        if (unifiedWarActive)
        {
            // WarMapLayer draws the towns, attacks and groups inside NOAvionics.TheaterLayers.
            planPins.Hide();
        }
        else
        {
            planPins.Refresh(owner, rectTransform.parent as RectTransform, true, MapUiAccess.StrategicSide(owner),
                SatelliteOverlay.Mode == SatelliteMode.Logistics);
        }
        if (!moved && Time.unscaledTime < nextRead) { UpdateCone(); return; }
        nextRead = Time.unscaledTime + (SatelliteOverlay.Mode == SatelliteMode.Ops ? .1f : .32f);
        map = owner;
        toSurface = rectTransform.worldToLocalMatrix * map.mapImage.transform.localToWorldMatrix;
        bounds = rectTransform.rect;
        pixel = 1f / Mathf.Max(.25f, canvas.rootCanvas.scaleFactor);
        strokes.Clear();
        fills.Clear();
        OpsSiteCount = OpsBaseCount = OpsEffectCount = OpsMissionCount = DrawnOpsMask = OpsLinkCount = OpsLaunchSeconds = 0;
        AwaitingPass = false;
        signature = 2166136261;
        SatelliteOverlay.Hash(ref signature, (int)SatelliteOverlay.Mode);
        SatelliteOverlay.Hash(ref signature, unifiedWarActive ? 1 : 0);
        switch (SatelliteOverlay.Mode)
        {
            case SatelliteMode.Tactical:
                if (SatelliteOverlay.SensorsOn) ThreatMapOverlay.DrawSatellite(this);
                if (SatelliteOverlay.RoadsOn) RoadMapOverlay.DrawSatellite(this);
                break;
            case SatelliteMode.Logistics:
                if (LogisticsMapOverlay.Active != null) LogisticsMapOverlay.Active.DrawSatellite(this, map);
                break;
            case SatelliteMode.Ops:
                BeginOpsCallouts();
                Operations();
                EndOpsCallouts();
                break;
        }
        if (SatelliteOverlay.Mode == SatelliteMode.Tactical && map.constructWaypoints != null)
        {
            Vector2 previousPoint = default;
            bool havePrevious = false;
            for (int i = 0; i < map.constructWaypoints.Count; i++)
            {
                GlobalPosition wp = map.constructWaypoints[i];
                if (!Project(wp.x, wp.z, out Vector2 point)) { havePrevious = false; continue; }
                if (havePrevious) Add(previousPoint, point, 1.65f, SatelliteOverlay.Gold);
                Node(point, 3.8f, SatelliteOverlay.Gold);
                previousPoint = point;
                havePrevious = true;
            }
        }
        if (SatelliteOverlay.Mode == SatelliteMode.Tactical && MfdMapInteractions.Mark is GlobalPosition mark && Project(mark.x, mark.z, out Vector2 markAt))
            Node(markAt, 6f, SatelliteOverlay.Gold);
        if (LandingZoneState.Available && LandingZoneState.TryGetLocal(out GlobalPosition zone) && Project(zone.x, zone.z, out Vector2 zoneAt))
            LandingZoneMark(zoneAt);
        if (signature != previous) { previous = signature; SetVerticesDirty(); }
        UpdateCone();
    }

    private void LandingZoneMark(Vector2 center)
    {
        const int steps = 20;
        Vector2 a = center + Vector2.right * (LandingZoneRadius * pixel);
        for (int i = 1; i <= steps; i++)
        {
            float angle = (2f * Mathf.PI / steps) * i;
            Vector2 b = center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * (LandingZoneRadius * pixel);
            Add(a, b, 1.7f, LandingZoneInk);
            a = b;
        }
        Node(center, 4f, LandingZoneInk);
    }

    private void Operations()
    {
        byte side = MapUiAccess.StrategicSide(map);
        if (!WarState.Available || side == 0 || side != WarState.LocalSide) return;
        plot.Clear();
        SupportMapMode.ReadPlot?.Invoke(side, plot);
        // A base belongs to every branch. Keep its flag and arriving trucks visible with all families hidden.
        Bases(side);
        if (SatelliteOverlay.EffectiveOpsMask == 0) return;
        var sites = WarState.OpsSites;
        float now = WarState.GameTime;
        float clock = ChartTime(now);
        if (SatelliteOverlay.SupportsOps(WarOpsFamily.Cyber)) Network(side);
        if (SatelliteOverlay.SupportsOps(WarOpsFamily.Space)) SpaceLayer(sites, side, now, clock);
        for (int i = 0; i < sites.Count && i < 256 && OpsSiteCount < opsMarks.Length; i++)
        {
            WarOpsSiteView s = sites[i];
            if (s.Side != side || !s.Alive && s.ActiveUntil <= now || s.Kind == WarOpsSiteKind.Satellite || !SatelliteOverlay.SupportsOps(s.Family)) continue;
            int before = strokes.Count;
            bool projected = Project(s.X, s.Z, out Vector2 center);
            if (plot.ArmedSiteId == s.Id && plot.ArmedRange > 0f)
                Range(new Vector3(s.X, 0f, s.Z), plot.ArmedRange, SatelliteOverlay.Gold, true);
            if (s.ActiveUntil > now && strokes.Count < 1850)
            {
                Mission(in s, center, projected, clock);
            }
            if (s.Alive && projected && InView(center))
            {
                opsMarks[OpsSiteCount++] = (center, center, s);
                DrawnOpsMask |= 1 << (int)s.Family;
            }
            if (strokes.Count > before) DrawnOpsMask |= 1 << (int)s.Family;
        }
        PlaceOpsSymbols();
        if (plot.Target is WarPoint target && Project(target.X, target.Z, out Vector2 at))
            Brackets(at, 13f, SatelliteOverlay.Gold);
    }

    private void PlaceOpsSymbols()
    {
        ulong grouped = 0;
        float gap = 21f * pixel;
        for (int i = 0; i < OpsSiteCount; i++)
        {
            ulong bit = 1UL << i;
            if ((grouped & bit) != 0) continue;
            grouped |= bit;
            cluster[0] = i;
            int count = 1;
            Vector2 sum = opsMarks[i].Anchor;
            // Compare actual projected anchors. Nearby sites separate naturally again as the map zooms in.
            for (int q = 0; q < count; q++)
                for (int j = i + 1; j < OpsSiteCount; j++)
                {
                    bit = 1UL << j;
                    if ((grouped & bit) != 0 || (opsMarks[cluster[q]].Anchor - opsMarks[j].Anchor).sqrMagnitude >= gap * gap) continue;
                    grouped |= bit;
                    cluster[count++] = j;
                    sum += opsMarks[j].Anchor;
                }
            if (count > 1) SpreadCluster(count, sum / count, gap);
            else if (NearBase(sum, gap, out Vector2 baseAt))
                opsMarks[i].Point = baseAt + Vector2.up * (baseAt.y + 2f * gap < bounds.yMax ? gap : -gap);
        }
        // All leaders sit under all symbols and stop short of the glyphs.
        for (int i = 0; i < OpsSiteCount; i++)
        {
            var m = opsMarks[i];
            Vector2 delta = m.Point - m.Anchor;
            if (delta.sqrMagnitude < 121f * pixel * pixel) continue;
            Vector2 unit = delta.normalized * pixel;
            Color32 leader = FamilyInk(m.Site.Family); leader.a = 110;
            Add(m.Anchor + unit * 2f, m.Point - unit * 8f, .9f, leader);
        }
        for (int i = 0; i < OpsSiteCount; i++)
        {
            var m = opsMarks[i];
            if (m.Site.Kind == WarOpsSiteKind.Satellite)
            {
                Orbiter(m.Point, FamilyInk(WarOpsFamily.Space));
                continue;
            }
            Color32 color = FamilyInk(m.Site.Family);
            if (m.Site.Phase != WarOpsSiteView.PhaseReady) color.a = 165;
            DrawSite(m.Point, m.Site.Kind, color);
        }
    }

    private void SpreadCluster(int count, Vector2 center, float gap)
    {
        // Small groups fan around their location. Large bases use rows to bound their footprint.
        Vector2 extent = Vector2.zero;
        bool coincident = true;
        int cols = Mathf.CeilToInt(Mathf.Sqrt(count)), rows = (count + cols - 1) / cols;
        float radius = Mathf.Max(21f * pixel, gap / (2f * Mathf.Sin(Mathf.PI / count)));
        for (int i = 0; i < count; i++)
        {
            if ((opsMarks[cluster[i]].Anchor - center).sqrMagnitude > 4f * pixel * pixel) coincident = false;
            if (count <= 8)
            {
                float angle = 2f * Mathf.PI * i / count;
                slots[i] = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle)) * radius;
            }
            else slots[i] = new Vector2(i % cols - (cols - 1) * .5f, (rows - 1) * .5f - i / cols) * gap;
            extent = Vector2.Max(extent, new Vector2(Mathf.Abs(slots[i].x), Mathf.Abs(slots[i].y)));
        }
        extent += Vector2.one * (9f * pixel);
        center.x = Mathf.Clamp(center.x, bounds.xMin + extent.x, bounds.xMax - extent.x);
        center.y = Mathf.Clamp(center.y, bounds.yMin + extent.y, bounds.yMax - extent.y);
        ulong occupied = 0;
        for (int i = 0; i < count; i++)
        {
            int member = cluster[i], best = -1;
            if (coincident)
            {
                opsMarks[member].Point = center + slots[i];
                continue;
            }
            float distance = float.PositiveInfinity;
            Vector2 anchorOffset = opsMarks[member].Anchor - center;
            for (int s = 0; s < count; s++)
            {
                if ((occupied & (1UL << s)) != 0) continue;
                float sq = (slots[s] - anchorOffset).sqrMagnitude;
                if (sq + pixel * pixel < distance) { best = s; distance = sq; }
            }
            occupied |= 1UL << best;
            opsMarks[member].Point = center + slots[best];
        }
    }

    internal static Color32 FamilyInk(WarOpsFamily family) => family switch
    {
        WarOpsFamily.Fires => new Color32(237, 177, 139, 255),
        WarOpsFamily.Space => new Color32(152, 206, 232, 255),
        WarOpsFamily.Cyber => new Color32(197, 179, 220, 255),
        _ => new Color32(181, 207, 165, 255)
    };

    private void DrawSite(Vector2 p, WarOpsSiteKind kind, Color32 color)
    {
        Vector2 x = Vector2.right * 5f * pixel, y = Vector2.up * 5f * pixel;
        switch (kind)
        {
            case WarOpsSiteKind.Artillery:
                Add(p - x - y, p + y, 2f, color); Add(p + y, p + x - y, 2f, color); Add(p - y, p, 2f, color);
                break;
            case WarOpsSiteKind.LaunchPad:
                Add(p - x + y, p, 2f, color); Add(p, p + x + y, 2f, color);
                Add(p, p - y, 2f, color); Add(p - y - x, p - y + x, 2f, color);
                break;
            case WarOpsSiteKind.EwTruck:
                Node(p, 5f, color); Add(p, p + y * 1.5f, 1.6f, color);
                break;
            case WarOpsSiteKind.DataCenter:
                Box(p, 5f, color); Add(p - x, p + x, 1.5f, color);
                break;
            case WarOpsSiteKind.SofCamp:
                Box(p, 4.3f, color); Add(p - x * .5f, p + x * .5f, 1.6f, color);
                break;
        }
    }

    internal bool InspectOps(Vector2 at, out WarOpsSiteView site)
    {
        int closest = -1;
        float distance = 100f * pixel * pixel;
        for (int i = 0; i < OpsSiteCount; i++)
        {
            var mark = opsMarks[i];
            if (!SatelliteOverlay.SupportsOps(mark.Site.Family)) continue;
            float sq = (at - mark.Point).sqrMagnitude;
            if (sq < distance) { closest = i; distance = sq; }
        }
        site = closest >= 0 ? opsMarks[closest].Site : default;
        return closest >= 0;
    }

    internal void Box(Vector2 p, float size, Color32 color)
    {
        Vector2 x = Vector2.right * size * pixel, y = Vector2.up * size * pixel;
        Add(p-x-y,p-x+y,1.7f,color); Add(p-x+y,p+x+y,1.7f,color);
        Add(p+x+y,p+x-y,1.7f,color); Add(p+x-y,p-x-y,1.7f,color);
    }

    internal bool Project(float x, float z, out Vector2 point)
    {
        if (!MfdTerrainRelief.TryProject(x, z, default, out point)) return false;
        point = toSurface.MultiplyPoint3x4(point);
        return float.IsFinite(point.x) && float.IsFinite(point.y);
    }

    internal void Range(Vector3 origin, float metres, Color32 color, bool dashed)
    {
        if (metres < 1f) return;
        Vector2 a = default;
        bool started = false;
        const int steps = 64;
        for (int i = 0; i <= steps; i++)
        {
            float angle = (2f * Mathf.PI / steps) * i;
            if (!Project(origin.x + Mathf.Cos(angle) * metres, origin.z + Mathf.Sin(angle) * metres, out Vector2 b))
            { started = false; continue; }
            if (started && (!dashed || (i & 3) != 0)) Add(a, b, 1.45f, color);
            a = b; started = true;
        }
    }

    internal void Node(Vector2 p, float size, Color32 color)
    {
        Vector2 x = Vector2.right * size * pixel, y = Vector2.up * size * pixel;
        Add(p+y,p+x,1.7f,color); Add(p+x,p-y,1.7f,color);
        Add(p-y,p-x,1.7f,color); Add(p-x,p+y,1.7f,color);
    }

    internal void Add(Vector2 a, Vector2 b, float width, Color32 color)
    {
        // OPS reserves room for site glyphs after the live tracks. Even at 3200 cased lines this mesh uses <27k vertices.
        if (strokes.Count >= (SatelliteOverlay.Mode == SatelliteMode.Ops ? 3200 : 1400)) return;
        if (!ClipSegment(bounds, ref a, ref b)) return;
        float weight = width * pixel;
        strokes.Add(new Stroke { A = a, B = b, Width = weight, Ink = color });
        SatelliteOverlay.Hash(ref signature, Mathf.RoundToInt(a.x * 2f)); SatelliteOverlay.Hash(ref signature, Mathf.RoundToInt(a.y * 2f));
        SatelliteOverlay.Hash(ref signature, Mathf.RoundToInt(b.x * 2f)); SatelliteOverlay.Hash(ref signature, Mathf.RoundToInt(b.y * 2f));
        SatelliteOverlay.Hash(ref signature, color.GetHashCode()); SatelliteOverlay.Hash(ref signature, weight.GetHashCode());
    }

    private struct ClipVert { internal Vector2 P; internal Color32 C; }
    private static readonly ClipVert[] clipBufA = new ClipVert[8];
    private static readonly ClipVert[] clipBufB = new ClipVert[8];

    internal void AddQuad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color32 ca, Color32 cb, Color32 cc, Color32 cd)
    {
        if (fills.Count >= 1024) return;
        float minX = Mathf.Min(Mathf.Min(a.x, b.x), Mathf.Min(c.x, d.x));
        float maxX = Mathf.Max(Mathf.Max(a.x, b.x), Mathf.Max(c.x, d.x));
        float minY = Mathf.Min(Mathf.Min(a.y, b.y), Mathf.Min(c.y, d.y));
        float maxY = Mathf.Max(Mathf.Max(a.y, b.y), Mathf.Max(c.y, d.y));
        if (maxX < bounds.xMin || minX > bounds.xMax || maxY < bounds.yMin || minY > bounds.yMax) return;

        // Fast path: fully inside map bounds
        if (minX >= bounds.xMin && maxX <= bounds.xMax && minY >= bounds.yMin && maxY <= bounds.yMax)
        {
            PushFillQuad(a, b, c, d, ca, cb, cc, cd);
            return;
        }

        // Sutherland-Hodgman clip against bounds so zoomed swaths/discs never spill past the map edge.
        int n = 4;
        clipBufA[0] = new ClipVert { P = a, C = ca };
        clipBufA[1] = new ClipVert { P = b, C = cb };
        clipBufA[2] = new ClipVert { P = c, C = cc };
        clipBufA[3] = new ClipVert { P = d, C = cd };
        n = ClipPolyEdge(clipBufA, n, clipBufB, 0, bounds.xMin); if (n < 3) return;
        n = ClipPolyEdge(clipBufB, n, clipBufA, 1, bounds.xMax); if (n < 3) return;
        n = ClipPolyEdge(clipBufA, n, clipBufB, 2, bounds.yMin); if (n < 3) return;
        n = ClipPolyEdge(clipBufB, n, clipBufA, 3, bounds.yMax); if (n < 3) return;

        ClipVert root = clipBufA[0];
        for (int i = 1; i + 1 < n && fills.Count < 1024; i += 2)
        {
            ClipVert v1 = clipBufA[i];
            ClipVert v2 = clipBufA[i + 1];
            ClipVert v3 = i + 2 < n ? clipBufA[i + 2] : v2;
            PushFillQuad(root.P, v1.P, v2.P, v3.P, root.C, v1.C, v2.C, v3.C);
        }
    }

    private void PushFillQuad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color32 ca, Color32 cb, Color32 cc, Color32 cd)
    {
        fills.Add(new FillQuad { A = a, B = b, C = c, D = d, CA = ca, CB = cb, CC = cc, CD = cd });
        SatelliteOverlay.Hash(ref signature, Mathf.RoundToInt(a.x * 2f)); SatelliteOverlay.Hash(ref signature, Mathf.RoundToInt(a.y * 2f));
        SatelliteOverlay.Hash(ref signature, Mathf.RoundToInt(c.x * 2f)); SatelliteOverlay.Hash(ref signature, Mathf.RoundToInt(c.y * 2f));
        SatelliteOverlay.Hash(ref signature, ca.GetHashCode()); SatelliteOverlay.Hash(ref signature, cc.GetHashCode());
    }

    private static int ClipPolyEdge(ClipVert[] src, int count, ClipVert[] dst, int edge, float limit)
    {
        int outCount = 0;
        ClipVert prev = src[count - 1];
        float prevD = EdgeDist(prev.P, edge, limit);
        for (int i = 0; i < count; i++)
        {
            ClipVert cur = src[i];
            float curD = EdgeDist(cur.P, edge, limit);
            bool prevIn = prevD >= 0f, curIn = curD >= 0f;
            if (curIn != prevIn && outCount < dst.Length)
            {
                float denom = prevD - curD;
                float t = Mathf.Abs(denom) > 0.00001f ? Mathf.Clamp01(prevD / denom) : 0f;
                dst[outCount++] = new ClipVert
                {
                    P = Vector2.Lerp(prev.P, cur.P, t),
                    C = Color32.Lerp(prev.C, cur.C, t),
                };
            }
            if (curIn && outCount < dst.Length)
                dst[outCount++] = cur;
            prev = cur;
            prevD = curD;
        }
        return outCount;
    }

    private static float EdgeDist(Vector2 p, int edge, float limit) => edge switch
    {
        0 => p.x - limit,
        1 => limit - p.x,
        2 => p.y - limit,
        _ => limit - p.y,
    };

    internal void AddTri(Vector2 a, Vector2 b, Vector2 c, Color32 ca, Color32 cb, Color32 cc) =>
        AddQuad(a, b, c, c, ca, cb, cc, cc);

    internal static bool ClipSegment(Rect bounds, ref Vector2 a, ref Vector2 b)
    {
        Vector2 delta = b - a;
        float start = 0f, end = 1f;
        if (!Clip(-delta.x, a.x - bounds.xMin, ref start, ref end) || !Clip(delta.x, bounds.xMax - a.x, ref start, ref end) ||
            !Clip(-delta.y, a.y - bounds.yMin, ref start, ref end) || !Clip(delta.y, bounds.yMax - a.y, ref start, ref end)) return false;
        b = a + end * delta;
        a += start * delta;
        return true;
    }

    private static bool Clip(float p, float q, ref float start, ref float end)
    {
        if (Mathf.Abs(p) < .00001f) return q >= 0f;
        float t = q / p;
        if (p < 0f) start = Mathf.Max(start, t); else end = Mathf.Min(end, t);
        return start <= end;
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        // Translucent un-cased fills render beneath the crisp strokes (never darkened by stroke casings).
        for (int i = 0; i < fills.Count; i++)
        {
            FillQuad q = fills[i];
            int v = vh.currentVertCount;
            vh.AddVert(q.A, q.CA, Vector2.zero);
            vh.AddVert(q.B, q.CB, Vector2.zero);
            vh.AddVert(q.C, q.CC, Vector2.zero);
            vh.AddVert(q.D, q.CD, Vector2.zero);
            vh.AddTriangle(v, v + 1, v + 2);
            vh.AddTriangle(v, v + 2, v + 3);
        }
        for (int i = 0; i < strokes.Count; i++)
        {
            Stroke s = strokes[i];
            byte halo = SatelliteOverlay.Mode == SatelliteMode.Ops ? (byte)(s.Ink.a * 140 / 255) : (byte)140;
            SatelliteOverlay.Line(vh, s.A, s.B, s.Width + pixel * 1.65f, new Color32(12, 24, 28, halo));
            SatelliteOverlay.Line(vh, s.A, s.B, s.Width, s.Ink);
        }
    }
}

// The camera cone is its own small mesh: it follows the camera every frame and used to re-mesh the whole ink layer.
internal sealed class SatelliteCone : MaskableGraphic
{
    private static readonly Color32 ConeFill = new Color32(241, 220, 170, 16);
    private static readonly Color32 ConeEdge = new Color32(241, 220, 170, 230);
    private static readonly Color32 ConeCasing = new Color32(12, 24, 28, 150);
    private bool on;
    private Vector2 apex, left, right;
    private float pixel;

    internal void Set(bool show, Vector2 a, Vector2 l, Vector2 r, float px)
    {
        on = show; apex = a; left = l; right = r; pixel = px;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        if (!on) return;
        SatelliteOverlay.Tri(vh, apex, left, right, ConeFill);
        SatelliteOverlay.Line(vh, apex, left, pixel * 3.2f, ConeCasing);
        SatelliteOverlay.Line(vh, apex, right, pixel * 3.2f, ConeCasing);
        SatelliteOverlay.Line(vh, apex, left, pixel * 1.4f, ConeEdge);
        SatelliteOverlay.Line(vh, apex, right, pixel * 1.4f, ConeEdge);
    }
}
