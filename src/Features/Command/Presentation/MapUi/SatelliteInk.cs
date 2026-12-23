using System.Collections.Generic;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.Ui;
using UnityEngine;
using UnityEngine.UI;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

// The lens is a second mesh beneath the contacts. Paths are clipped before entering the vertex buffer.
internal sealed partial class SatelliteInk : MaskableGraphic
{
    internal static readonly Color32 FrontInk = new Color32(222, 226, 218, 228);
    internal static readonly Color32 PressureInk = new Color32(221, 193, 145, 242);
    internal static readonly Color32 FriendlyBankInk = new Color32(145, 201, 224, 255);
    internal static readonly Color32 HostileBankInk = new Color32(229, 162, 148, 255);
    internal static readonly Color32 LandingZoneInk = new Color32(150, 232, 168, 255);
    private const float LandingZoneRadius = 12f;
    internal const int MaximumOwnershipMarks = 512;
    private const float BankBaseMeters = 250f, BankDesiredScreenPx = 50f, BankOffset = 4.2f, ToothHeight = 3.4f;
    private static readonly Color32 FrontCasing = new Color32(18, 27, 33, 161);
    private const float HighTracePressure = .35f;
    private const int MaximumFrontSegments = 640;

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
    private MeasuredLines measured;
    internal int FrontSegments { get; private set; }
    internal int HotFrontSegments { get; private set; }
    internal bool MeasuredFront { get; private set; }
    internal int Segments => strokes.Count;
    internal float Pixel => pixel;
    internal int OwnershipMarkCount => bankMarks.Count;
    private struct BankMark
    {
        internal Vector2 Center, Along, ToFriendly, FriendlyWorld, HostileWorld;
        internal byte Alpha;
    }
    private readonly List<BankMark> bankMarks = new List<BankMark>(128);
    internal bool GetOwnershipMark(int i, out Vector2 friendlyWorld, out Vector2 hostileWorld,
        out Vector2 friendlyPoint, out Vector2 hostilePoint)
    {
        friendlyWorld = hostileWorld = friendlyPoint = hostilePoint = default;
        if ((uint)i >= (uint)bankMarks.Count) return false;
        BankMark mark = bankMarks[i];
        friendlyWorld = mark.FriendlyWorld;
        hostileWorld = mark.HostileWorld;
        friendlyPoint = mark.Center + mark.ToFriendly * (BankOffset * pixel);
        hostilePoint = mark.Center - mark.ToFriendly * ((BankOffset + ToothHeight) * pixel);
        return true;
    }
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
            // WarFrontMapLayer now renders fronts, plans, brigades, and pins inside NOAvionics.TheaterLayers.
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
        bankMarks.Clear();
        FrontSegments = HotFrontSegments = 0;
        OpsSiteCount = OpsBaseCount = OpsEffectCount = OpsMissionCount = DrawnOpsMask = OpsLinkCount = OpsLaunchSeconds = 0;
        AwaitingPass = false;
        MeasuredFront = false;
        signature = 2166136261;
        SatelliteOverlay.Hash(ref signature, (int)SatelliteOverlay.Mode);
        SatelliteOverlay.Hash(ref signature, unifiedWarActive ? 1 : 0);
        if (!unifiedWarActive)
        {
            Front();
            StrategicPlans();
        }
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

    private void Front()
    {
        // Use the same local control contour as the flat chart. A strategic front has no pressure reading.
        if (map.HQ != null)
        {
            measured ??= new MeasuredLines();
            MeasuredFront = measured.Read(map.HQ) > 0;
        }
        if (MeasuredFront && !measured.Dirty)
        {
            DrawDrySpans();
            return;
        }
        IReadOnlyList<WarFrontLineView> strategic = !MeasuredFront && WarState.Available ? WarState.Snapshot.FrontLines : null;
        int paths = MeasuredFront ? measured.Count : Mathf.Min(strategic?.Count ?? 0, FrontlineTraceLimits.MaximumTraces);
        long intervals = 0;
        for (int i = 0; i < paths; i++)
            intervals += Mathf.Max(0, (MeasuredFront ? measured.Lengths[i] : strategic[i].Points?.Length ?? 0) - 1);
        if (intervals == 0) return;

        // Reserve four bends per component so a long frontier cannot displace small isolated pockets.
        int sharedBudget = MaximumFrontSegments - 4 * paths;
        int offset = 0;
        for (int i = 0; i < paths; i++)
        {
            WarPoint[] chord = MeasuredFront ? null : strategic[i].Points;
            int length = MeasuredFront ? measured.Lengths[i] : chord?.Length ?? 0;
            if (length >= 2)
            {
                int steps = Mathf.Min(length - 1, 4 + (int)((long)(length - 1) * sharedBudget / intervals));
                bool hot = MeasuredFront && measured.Pressures[i] >= HighTracePressure;
                if (MeasuredFront)
                {
                    int smoothed = measured.SmoothTrace(offset, length);
                    for (int s = 0; s + 1 < smoothed; s++)
                        measured.ClipToShore(measured.SmoothPoints[s], measured.SmoothPoints[s + 1], hot);
                }
                else DrawFrontPath(chord, length, steps);
            }
            offset += length;
        }
        if (MeasuredFront)
        {
            measured.BuildDryPolylines();
            measured.Dirty = false;
            DrawDrySpans();
        }
        else FinishFront();
    }

    private void DrawDrySpans()
    {
        bankMarks.Clear();
        for (int p = 0; p < measured.DryPolys.Count; p++)
        {
            var poly = measured.DryPolys[p];
            if (poly.Count < 2) continue;
            Vector2 prevProj = default;
            bool havePrev = false;
            for (int i = 0; i < poly.Count; i++)
            {
                Vector2 wp = measured.DryPolyPoints[poly.Start + i];
                if (!Project(wp.x, wp.y, out Vector2 curProj)) { havePrev = false; continue; }
                if (havePrev)
                {
                    int before = strokes.Count;
                    AddFrontStroke(prevProj, curProj, poly.Hot);
                    if (poly.Hot) HotFrontSegments += strokes.Count - before;
                }
                prevProj = curProj;
                havePrev = true;
            }
        }

        float mpp = MfdTerrainRelief.MetresPerViewportPixel() * pixel;
        if (mpp <= 0f || !float.IsFinite(mpp)) mpp = 120f;
        float targetMeters = BankDesiredScreenPx * mpp;
        float logVal = Mathf.Log(Mathf.Max(1f, targetMeters / BankBaseMeters), 2f);
        int octave = Mathf.FloorToInt(logVal);
        float frac = logVal - octave;
        float stepMeters = BankBaseMeters * Mathf.Pow(2f, octave);
        float oddAlpha = 1f - Mathf.SmoothStep(0.35f, 0.95f, frac);
        float margin = 14f * pixel;
        Rect padded = Rect.MinMaxRect(bounds.xMin - margin, bounds.yMin - margin, bounds.xMax + margin, bounds.yMax + margin);

        for (int p = 0; p < measured.DryPolys.Count && bankMarks.Count < MaximumOwnershipMarks; p++)
        {
            var poly = measured.DryPolys[p];
            if (poly.Count < 2) continue;
            float totalMeters = measured.DryPolyArc[poly.Start + poly.Count - 1];
            if (totalMeters < stepMeters * 0.5f) continue;

            int seg = 0;
            for (int n = 1; bankMarks.Count < MaximumOwnershipMarks; n++)
            {
                float s = n * stepMeters;
                if (s >= totalMeters - stepMeters * 0.25f) break;

                float alphaF = (n & 1) != 0 ? oddAlpha : 1f;
                if (alphaF < 0.02f) continue;

                while (seg + 1 < poly.Count - 1 && measured.DryPolyArc[poly.Start + seg + 1] < s) seg++;
                float s0 = measured.DryPolyArc[poly.Start + seg];
                float s1 = measured.DryPolyArc[poly.Start + seg + 1];
                float segLen = Mathf.Max(0.01f, s1 - s0);
                float t = Mathf.Clamp01((s - s0) / segLen);

                Vector2 wa = measured.DryPolyPoints[poly.Start + seg];
                Vector2 wb = measured.DryPolyPoints[poly.Start + seg + 1];
                Vector2 worldCenter = Vector2.Lerp(wa, wb, t);
                Vector2 worldTang = (wb - wa) / segLen;

                Vector2 na = measured.DryPolyNormal[poly.Start + seg];
                Vector2 nb = measured.DryPolyNormal[poly.Start + seg + 1];
                Vector2 worldOut = na + nb;
                if (worldOut.sqrMagnitude < 0.01f) worldOut = na.sqrMagnitude > 0.01f ? na : nb;
                if (worldOut.sqrMagnitude < 0.01f) continue;
                worldOut.Normalize();

                if (!Project(worldCenter.x, worldCenter.y, out Vector2 center) || !padded.Contains(center)) continue;
                if (!MfdTerrainRelief.IsDryOnChart(worldCenter)) continue;

                if (!Project(worldCenter.x + worldTang.x * 100f, worldCenter.y + worldTang.y * 100f, out Vector2 tangProj)) continue;
                Vector2 along = tangProj - center;
                if (along.sqrMagnitude < 1e-4f) continue;
                along.Normalize();

                if (!Project(worldCenter.x + worldOut.x * 100f, worldCenter.y + worldOut.y * 100f, out Vector2 outProj)) continue;
                Vector2 normal = new Vector2(-along.y, along.x);
                if (Vector2.Dot(outProj - center, normal) < 0f) normal = -normal;

                bankMarks.Add(new BankMark
                {
                    Center = center,
                    Along = along,
                    ToFriendly = normal,
                    FriendlyWorld = worldCenter + worldOut * 200f,
                    HostileWorld = worldCenter - worldOut * 200f,
                    Alpha = (byte)Mathf.RoundToInt(alphaF * 255f),
                });
            }
        }

        SatelliteOverlay.Hash(ref signature, bankMarks.Count);
        for (int i = 0; i < bankMarks.Count; i++)
        {
            BankMark mark = bankMarks[i];
            SatelliteOverlay.Hash(ref signature, Mathf.RoundToInt(mark.Center.x * 2f));
            SatelliteOverlay.Hash(ref signature, Mathf.RoundToInt(mark.Center.y * 2f));
            SatelliteOverlay.Hash(ref signature, Mathf.RoundToInt(mark.ToFriendly.x * 32f));
            SatelliteOverlay.Hash(ref signature, Mathf.RoundToInt(mark.ToFriendly.y * 32f));
            SatelliteOverlay.Hash(ref signature, mark.Alpha);
        }
        FinishFront();
    }

    // Center is the midpoint of the dash or the baseline of the outward-pointing tooth.
    internal static void DrawBankMark(VertexHelper vh, Vector2 center, Vector2 along, Vector2 outward, float pixel, bool friendly, byte alpha = 255)
    {
        Vector2 halfWidth = along * (3.8f * pixel);
        Vector2 a = center - halfWidth, b = center + halfWidth;
        Color32 casing = ScaleAlpha(FrontCasing, alpha);
        if (friendly)
        {
            SatelliteOverlay.Line(vh, a - along * (.45f * pixel), b + along * (.45f * pixel), 3.3f * pixel, casing);
            SatelliteOverlay.Line(vh, a, b, 2f * pixel, ScaleAlpha(FriendlyBankInk, alpha));
            return;
        }
        Color32 hostile = ScaleAlpha(HostileBankInk, alpha);
        Vector2 tip = center + outward * (ToothHeight * pixel);
        SatelliteOverlay.Line(vh, a, tip, 3.35f * pixel, casing);
        SatelliteOverlay.Line(vh, tip, b, 3.35f * pixel, casing);
        SatelliteOverlay.Line(vh, a, tip, 1.95f * pixel, hostile);
        SatelliteOverlay.Line(vh, tip, b, 1.95f * pixel, hostile);
    }

    private static Color32 ScaleAlpha(Color32 c, byte alpha)
    {
        if (alpha < 255) c.a = (byte)(c.a * alpha / 255);
        return c;
    }

    private void FinishFront()
    {
        FrontSegments = strokes.Count;
        SatelliteOverlay.Hash(ref signature, FrontSegments);
    }

    private void DrawFrontPath(WarPoint[] chord, int length, int steps)
    {
        float minStep = 2.5f * pixel;
        Vector2 a = default;
        bool started = false;
        for (int s = 0; s <= steps; s++)
        {
            int index = (int)((long)s * (length - 1) / steps);
            if (!Project(chord[index].X, chord[index].Z, out Vector2 b)) { started = false; continue; }
            if (started)
            {
                float d2 = (b - a).sqrMagnitude;
                if (d2 < .0001f || (s < steps && d2 < minStep * minStep)) continue;
                AddFrontStroke(a, b, false);
            }
            a = b;
            started = true;
        }
    }

    private void AddFrontStroke(Vector2 a, Vector2 b, bool hot)
    {
        Vector2 delta = b - a;
        if (delta.sqrMagnitude < .0001f) return;
        Vector2 cap = delta * (.55f * pixel / delta.magnitude);
        Add(a - cap, b + cap, hot ? 2.2f : 1.4f, hot ? PressureInk : FrontInk);
    }

    private sealed class MeasuredLines
    {
        internal readonly FrontlineTracePoint[] Points = new FrontlineTracePoint[FrontlineTraceLimits.MaximumPoints];
        internal readonly int[] Lengths = new int[FrontlineTraceLimits.MaximumTraces];
        internal readonly float[] Pressures = new float[FrontlineTraceLimits.MaximumTraces];
        internal int Count;
        internal readonly Vector2[] SmoothPoints = new Vector2[FrontlineTraceLimits.MaximumPoints * 4];
        private readonly Vector2[] smoothWork = new Vector2[FrontlineTraceLimits.MaximumPoints * 2];
        internal readonly List<(Vector2 A, Vector2 B, bool Hot)> DrySpans = new List<(Vector2, Vector2, bool)>(256);
        internal readonly List<(int Start, int Count, bool Hot)> DryPolys = new List<(int, int, bool)>(64);
        internal readonly List<Vector2> DryPolyPoints = new List<Vector2>(1024);
        internal readonly List<float> DryPolyArc = new List<float>(1024);
        internal readonly List<Vector2> DryPolyNormal = new List<Vector2>(1024);
        internal bool Dirty;
        private FactionHQ lastHq;
        private TacticalSectorGrid lastGrid;
        private ulong lastHash;
        private uint lastGridVersion;
        private float nextGridRead;

        internal int Read(FactionHQ hq)
        {
            if (hq == lastHq && Time.unscaledTime < nextGridRead) return Count;
            nextGridRead = Time.unscaledTime + 1f;
            TacticalSectorGrid grid = TheaterState.TerritoryRead(hq);
            ulong hash = grid?.FrontlineHash ?? 0UL;
            uint version = grid?.GridVersion ?? 0U;
            bool changed = hq != lastHq || grid != lastGrid || hash != lastHash || version != lastGridVersion;
            lastHq = hq;
            if (changed)
            {
                lastGrid = grid;
                lastHash = hash;
                lastGridVersion = version;
                Count = grid != null && grid.FrontlineSegmentCount > 0 ? grid.CopyFrontlineTraces(Points, Lengths, Pressures) : 0;
                DrySpans.Clear();
                DryPolys.Clear();
                DryPolyPoints.Clear();
                DryPolyArc.Clear();
                DryPolyNormal.Clear();
                Dirty = true;
            }
            return Count;
        }

        internal int SmoothTrace(int offset, int length)
        {
            int n = Mathf.Min(length, smoothWork.Length);
            if (n < 2) return 0;
            float dx = Points[offset].X - Points[offset + n - 1].X;
            float dz = Points[offset].Z - Points[offset + n - 1].Z;
            bool loop = n > 3 && dx * dx + dz * dz < 1f;
            for (int i = 0; i < n; i++) SmoothPoints[i] = new Vector2(Points[offset + i].X, Points[offset + i].Z);
            int pass1 = CornerCut(SmoothPoints, n, smoothWork, loop, smoothWork.Length);
            return CornerCut(smoothWork, pass1, SmoothPoints, loop, SmoothPoints.Length);
        }

        private static int CornerCut(Vector2[] src, int n, Vector2[] dst, bool loop, int maxDst)
        {
            if (n < 3) { int c = Mathf.Min(n, maxDst); System.Array.Copy(src, 0, dst, 0, c); return c; }
            int w = 0;
            if (!loop && w < maxDst) dst[w++] = src[0];
            for (int p = 0; p + 1 < n && w + 2 <= maxDst; p++)
            {
                Vector2 a = src[p], b = src[p + 1];
                dst[w++] = a * .75f + b * .25f;
                dst[w++] = a * .25f + b * .75f;
            }
            if (w < maxDst) dst[w++] = loop ? dst[0] : src[n - 1];
            return w;
        }

        internal void BuildDryPolylines()
        {
            DryPolys.Clear();
            DryPolyPoints.Clear();
            DryPolyArc.Clear();
            DryPolyNormal.Clear();
            if (DrySpans.Count == 0) return;

            int polyStart = -1;
            float accumArc = 0f;
            bool polyHot = false;
            Vector2 prevEnd = default;

            for (int i = 0; i < DrySpans.Count; i++)
            {
                var span = DrySpans[i];
                float segLen = (span.B - span.A).magnitude;
                if (segLen < 0.1f) continue;

                bool continuous = polyStart >= 0 && span.Hot == polyHot && (span.A - prevEnd).sqrMagnitude < 1f;
                if (!continuous)
                {
                    if (polyStart >= 0) FinalizePoly(polyStart, DryPolyPoints.Count - polyStart, polyHot);
                    polyStart = DryPolyPoints.Count;
                    polyHot = span.Hot;
                    accumArc = 0f;
                    DryPolyPoints.Add(span.A);
                    DryPolyArc.Add(0f);
                    DryPolyNormal.Add(Vector2.zero);
                }

                accumArc += segLen;
                DryPolyPoints.Add(span.B);
                DryPolyArc.Add(accumArc);
                DryPolyNormal.Add(Vector2.zero);
                prevEnd = span.B;
            }

            if (polyStart >= 0) FinalizePoly(polyStart, DryPolyPoints.Count - polyStart, polyHot);
        }

        private void FinalizePoly(int start, int count, bool hot)
        {
            if (count < 2) return;
            DryPolys.Add((start, count, hot));
            if (lastGrid == null) return;
            for (int i = 0; i < count; i++)
            {
                Vector2 p = DryPolyPoints[start + i];
                Vector2 prev = DryPolyPoints[start + Mathf.Max(0, i - 1)];
                Vector2 next = DryPolyPoints[start + Mathf.Min(count - 1, i + 1)];
                Vector2 tang = next - prev;
                if (tang.sqrMagnitude < 1e-4f) continue;
                tang.Normalize();
                Vector2 normal = new Vector2(-tang.y, tang.x);
                DryPolyNormal[start + i] = SampleFriendlyNormal(p, normal);
            }
        }

        private Vector2 SampleFriendlyNormal(Vector2 at, Vector2 normal)
        {
            if (!MfdTerrainRelief.IsDryOnChart(at)) return Vector2.zero;
            Vector2 voted = Vector2.zero;
            for (int i = 0; i < 2; i++)
            {
                Vector2 reach = normal * (lastGrid.CellSize * (i == 0 ? .8f : 1.65f));
                Vector2 left = at + reach, right = at - reach;
                if (!MfdTerrainRelief.IsDryOnChart(left) || !MfdTerrainRelief.IsDryOnChart(right)) break;
                SectorControl a = ControlAt(left), b = ControlAt(right);
                bool positive = a == SectorControl.Friendly && b == SectorControl.Hostile;
                if (!positive && !(a == SectorControl.Hostile && b == SectorControl.Friendly)) continue;
                Vector2 dir = positive ? normal : -normal;
                if (voted != Vector2.zero && Vector2.Dot(voted, dir) < 0f) return Vector2.zero;
                voted = dir;
            }
            return voted;
        }

        private SectorControl ControlAt(Vector2 p) =>
            lastGrid.WorldToCell(p.x, p.y, out int col, out int row) ?
                lastGrid.GetSectorControl(col, row) : SectorControl.Neutral;

        internal void ClipToShore(Vector2 a, Vector2 b, bool hot)
        {
            if (DrySpans.Count >= MaximumFrontSegments * 2) return;
            Vector2 delta = b - a, previous = a, start = a;
            int probes = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(Mathf.Abs(delta.x), Mathf.Abs(delta.y)) / MfdTerrainRelief.ShoreProbeSpacing), 1, 64);
            bool dry = MfdTerrainRelief.IsDryOnChart(a);
            for (int i = 1; i <= probes; i++)
            {
                Vector2 p = i == probes ? b : a + delta * (i / (float)probes);
                bool nextDry = MfdTerrainRelief.IsDryOnChart(p);
                if (dry != nextDry)
                {
                    Vector2 land = dry ? previous : p, sea = dry ? p : previous;
                    for (int j = 0; j < 6; j++)
                    {
                        Vector2 mid = (land + sea) * .5f;
                        if (MfdTerrainRelief.IsDryOnChart(mid)) land = mid; else sea = mid;
                    }
                    if (dry)
                    {
                        DrySpans.Add((start, land, hot));
                        if (DrySpans.Count >= MaximumFrontSegments * 2) return;
                    }
                    else start = land;
                }
                previous = p;
                dry = nextDry;
            }
            if (dry) DrySpans.Add((start, b, hot));
        }
    }

    // The projected chart replaces the flat map. Keep active commitments in its tactical
    // lens, and show a draft in any lens while STR has an order under review.
    private void StrategicPlans()
    {
        if (!WarState.Available || !CommandOverlayState.WarLayerEnabled) return;
        byte side = MapUiAccess.StrategicSide(map);
        if (side == 0) return;
        WarOrderPreview preview = WarState.ActivePreview;
        bool drafting = preview.Valid && preview.Verb is WarVerbKind.Directive or WarVerbKind.Offensive;
        bool tactical = SatelliteOverlay.Mode == SatelliteMode.Tactical;
        if (!drafting && !tactical && !CommandOverlayState.IsCommanderActive) return;

        WarSnapshotView snapshot = WarState.ViewerSnapshot;
        for (int i = 0; i < snapshot.Fronts.Count && strokes.Count < 850; i++)
        {
            WarFrontView f = snapshot.Fronts[i];
            if (f.Side != side) continue;
            bool draft = drafting && preview.FrontId == f.Id;
            bool main = f.Directive.Priority == WarPriority.Main;
            bool selected = CommandOverlayState.IsCommanderActive && CommandOverlayState.SelectedFrontId == f.Id;
            if (!draft && !tactical && !selected) continue;
            if (CommandOverlayState.WarLayerFronts && !selected && (draft || main) &&
                WarMapRoute.TryZone(in snapshot, f.HqZoneId, out WarZoneView hq) && Project(hq.X, hq.Z, out Vector2 start))
                Box(start, 10f, SatelliteOverlay.Gold);

            if (!CommandOverlayState.WarLayerOperation) continue;
            if (!selected && !draft && !main && f.Directive.Intent is not (WarIntent.Secure or WarIntent.Advance)) continue;
            if (f.Directive.Intent == WarIntent.Secure &&
                WarMapRoute.TryZone(in snapshot, f.Directive.ObjectiveId, out WarZoneView goal) && goal.Owner != side &&
                Project(goal.X, goal.Z, out Vector2 destination))
                Node(destination, 13f, main ? SatelliteOverlay.Gold : FriendlyBankInk);
            for (int k = 0; k < snapshot.Offensives.Count; k++)
            {
                WarOffensiveView off = snapshot.Offensives[k];
                if (off.Side != side || off.FrontId != f.Id || off.Phase is WarOffensivePhase.Cooldown or WarOffensivePhase.Exhausted) continue;
                StrategicRoute(in snapshot, in f, off.PathZoneIds, false);
                break;
            }
            if (draft) StrategicRoute(in snapshot, in f, preview.PathZoneIds, true);
        }
    }

    private void StrategicRoute(in WarSnapshotView snapshot, in WarFrontView front, int[] path, bool draft)
    {
        if (!WarMapRoute.TryResolve(in snapshot, front.Id, front.Side, path, out WarMapRoute route) ||
            !Project(route.Source.X, route.Source.Z, out Vector2 a)) return;
        Color32 ink = draft ? SatelliteOverlay.Gold : FriendlyBankInk;
        for (int i = route.Step; i < path.Length; i++)
        {
            if (!WarMapRoute.TryZone(in snapshot, path[i], out WarZoneView zone) || !Project(zone.X, zone.Z, out Vector2 b)) return;
            if (draft && i == path.Length - 1) Node(b, 14f, ink);
            Vector2 delta = b - a;
            float length = delta.magnitude;
            if (length > 24f * pixel)
            {
                Vector2 along = delta * (pixel / length), normal = new Vector2(-along.y, along.x);
                Vector2 from = a + along * 10f, tip = b - along * 12f;
                if (i == route.Step && !draft) Add(from, tip, 2f, ink);
                else
                {
                    int count = Mathf.Clamp(Mathf.CeilToInt(length / (13f * pixel)), 1, 16);
                    Vector2 stride = (tip - from) / count;
                    for (int d = 0; d < count; d++) Add(from + d * stride, from + (d + .6f) * stride, 1.5f, ink);
                }
                Add(tip, tip - 7f * along + 4f * normal, 2f, ink);
                Add(tip, tip - 7f * along - 4f * normal, 2f, ink);
            }
            a = b;
            ink.a = 160;
        }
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
        // Translucent un-cased fills render beneath fronts and crisp strokes (never darkened by stroke casings).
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
        // Secondary views keep the tactical front as faint context.
        bool dim = SatelliteOverlay.Mode != SatelliteMode.Tactical;
        // Case the whole contour first so individual casings never interrupt the light line at joints.
        for (int i = 0; i < FrontSegments; i++)
        {
            Stroke s = strokes[i];
            Color32 casing = FrontCasing;
            if (dim) casing.a = (byte)(casing.a * .4f);
            SatelliteOverlay.Line(vh, s.A, s.B, s.Width + pixel * 1.4f, casing);
        }
        for (int i = 0; i < FrontSegments; i++)
        {
            Stroke s = strokes[i];
            Color32 line = s.Ink;
            if (dim) line.a = (byte)(line.a * .4f);
            SatelliteOverlay.Line(vh, s.A, s.B, s.Width, line);
        }
        for (int i = 0; i < bankMarks.Count && !dim; i++)
        {
            BankMark mark = bankMarks[i];
            Vector2 offset = mark.ToFriendly * (BankOffset * pixel);
            DrawBankMark(vh, mark.Center + offset, mark.Along, mark.ToFriendly, pixel, true, mark.Alpha);
            DrawBankMark(vh, mark.Center - offset, mark.Along, -mark.ToFriendly, pixel, false, mark.Alpha);
        }
        for (int i = FrontSegments; i < strokes.Count; i++)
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
