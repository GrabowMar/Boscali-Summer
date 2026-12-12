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
    internal const int MaximumOwnershipMarks = 40;
    private const float BankSpacing = 53f, BankOffset = 4.2f, ToothHeight = 3.4f;
    private static readonly Color32 FrontCasing = new Color32(18, 27, 33, 161);
    private const float HighTracePressure = .35f;
    private const int MaximumFrontSegments = 640;

    private struct Stroke { internal Vector2 A, B; internal Color32 Ink; internal float Width; }
    private readonly List<Stroke> strokes = new List<Stroke>(256);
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
    internal int OwnershipMarkCount { get; private set; }
    private struct BankMark
    {
        internal Vector2 Center, Along, ToFriendly, FriendlyWorld, HostileWorld;
    }
    private readonly BankMark[] bankMarks = new BankMark[MaximumOwnershipMarks];
    private int bankDataRevision = -1, bankViewRevision = -1, cachedBankCount;
    private Matrix4x4 bankSurface;
    private Rect bankBounds;
    private float bankPixel;
    internal bool GetOwnershipMark(int i, out Vector2 friendlyWorld, out Vector2 hostileWorld,
        out Vector2 friendlyPoint, out Vector2 hostilePoint)
    {
        friendlyWorld = hostileWorld = friendlyPoint = hostilePoint = default;
        if ((uint)i >= (uint)OwnershipMarkCount) return false;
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
    private static readonly Color32 ConeFill = new Color32(241, 220, 170, 46);
    private static readonly Color32 ConeEdge = new Color32(241, 220, 170, 230);
    private static readonly Color32 ConeCasing = new Color32(12, 24, 28, 150);
    private bool coneOn;
    private Vector2 coneApex, coneLeft, coneRight;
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
            if (Project(at.x, at.z, out apex) &&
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
        }
        coneOn = on; coneApex = apex; coneLeft = left; coneRight = right;
        if (key != coneKey) { coneKey = key; SetVerticesDirty(); }
    }

    private bool ConeEdgeDirection(GlobalPosition at, float angle, Vector2 apex, out Vector2 direction)
    {
        direction = default;
        if (!Project(at.x + Mathf.Sin(angle) * 1000f, at.z + Mathf.Cos(angle) * 1000f, out Vector2 far)) return false;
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
        planPins.Refresh(owner, rectTransform.parent as RectTransform, true, MapUiAccess.StrategicSide(owner),
            SatelliteOverlay.Mode == SatelliteMode.Logistics);
        if (!moved && Time.unscaledTime < nextRead) { UpdateCone(); return; }
        nextRead = Time.unscaledTime + (SatelliteOverlay.Mode == SatelliteMode.Ops ? .1f : .32f);
        map = owner;
        toSurface = rectTransform.worldToLocalMatrix * map.mapImage.transform.localToWorldMatrix;
        bounds = rectTransform.rect;
        pixel = 1f / Mathf.Max(.25f, canvas.rootCanvas.scaleFactor);
        strokes.Clear();
        FrontSegments = HotFrontSegments = OwnershipMarkCount = 0;
        OpsSiteCount = OpsBaseCount = OpsEffectCount = OpsMissionCount = DrawnOpsMask = OpsLinkCount = OpsLaunchSeconds = 0;
        AwaitingPass = false;
        MeasuredFront = false;
        signature = 2166136261;
        SatelliteOverlay.Hash(ref signature, (int)SatelliteOverlay.Mode);
        Front();
        StrategicPlans();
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
                Operations();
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
                    FrontlineTracePoint first = measured.Points[offset];
                    Vector2 a = new Vector2(first.X, first.Z);
                    for (int s = 1; s <= steps; s++)
                    {
                        FrontlineTracePoint next = measured.Points[offset + (int)((long)s * (length - 1) / steps)];
                        Vector2 b = new Vector2(next.X, next.Z);
                        measured.ClipToShore(a, b, hot);
                        a = b;
                    }
                }
                else DrawFrontPath(chord, length, steps);
            }
            offset += length;
        }
        if (MeasuredFront)
        {
            measured.Dirty = false;
            DrawDrySpans();
        }
        else FinishFront();
    }

    private void DrawDrySpans()
    {
        Vector2 lastWorld = default, lastProjected = default;
        bool haveLast = false;
        int view = MfdTerrainRelief.ViewRevision;
        bool placeMarks = bankDataRevision != measured.BankRevision || bankViewRevision != view ||
            bankSurface != toSurface || bankBounds != bounds || bankPixel != pixel;
        float spacing = BankSpacing * pixel, nextStation = spacing * .5f;
        int sampled = 0;
        for (int i = 0; i < measured.DrySpans.Count; i++)
        {
            var span = measured.DrySpans[i];
            bool continuous = haveLast && lastWorld.Equals(span.A);
            Vector2 a = lastProjected;
            bool haveA = continuous || Project(span.A.x, span.A.y, out a);
            if (!continuous) nextStation = spacing * .5f;
            haveLast = Project(span.B.x, span.B.y, out lastProjected);
            lastWorld = span.B;
            if (!haveA || !haveLast) continue;
            // Each span ends on its own piece of dry ground. Screen-space LOD must never join two shores.
            int before = strokes.Count;
            AddFrontStroke(a, lastProjected, span.Hot);
            if (span.Hot) HotFrontSegments += strokes.Count - before;
            if (placeMarks && OwnershipMarkCount < MaximumOwnershipMarks && sampled < MaximumOwnershipMarks * 3)
                PlaceBankStations(i, a, lastProjected, spacing, ref nextStation, ref sampled);
        }
        if (placeMarks)
        {
            cachedBankCount = OwnershipMarkCount;
            bankDataRevision = measured.BankRevision;
            bankViewRevision = view;
            bankSurface = toSurface;
            bankBounds = bounds;
            bankPixel = pixel;
        }
        else OwnershipMarkCount = cachedBankCount;
        SatelliteOverlay.Hash(ref signature, OwnershipMarkCount);
        for (int i = 0; i < OwnershipMarkCount; i++)
        {
            BankMark mark = bankMarks[i];
            SatelliteOverlay.Hash(ref signature, Mathf.RoundToInt(mark.Center.x * 2f));
            SatelliteOverlay.Hash(ref signature, Mathf.RoundToInt(mark.Center.y * 2f));
            SatelliteOverlay.Hash(ref signature, Mathf.RoundToInt(mark.ToFriendly.x * 32f));
            SatelliteOverlay.Hash(ref signature, Mathf.RoundToInt(mark.ToFriendly.y * 32f));
        }
        FinishFront();
    }

    private void PlaceBankStations(int index, Vector2 a, Vector2 b, float spacing, ref float next, ref int sampled)
    {
        Vector2 delta = b - a;
        float length = delta.magnitude;
        if (length <= .01f) return;
        float station = next;
        next = Mathf.Repeat(station - length, spacing);
        float start = 0f, end = 1f, margin = 10f * pixel;
        if (!Clip(-delta.x, a.x - bounds.xMin - margin, ref start, ref end) ||
            !Clip(delta.x, bounds.xMax - margin - a.x, ref start, ref end) ||
            !Clip(-delta.y, a.y - bounds.yMin - margin, ref start, ref end) ||
            !Clip(delta.y, bounds.yMax - margin - a.y, ref start, ref end)) return;
        station += Mathf.Max(0, Mathf.CeilToInt((start * length - station) / spacing)) * spacing;
        for (; station < length && station <= end * length && OwnershipMarkCount < MaximumOwnershipMarks &&
            sampled < MaximumOwnershipMarks * 3; station += spacing)
        {
            sampled++;
            float t = station / length;
            int bin = Mathf.Clamp(Mathf.RoundToInt(t * MeasuredLines.BankSteps), 0, MeasuredLines.BankSteps);
            var pair = measured.SampleBank(index, bin);
            if (pair.State != 2 || !Project(pair.Friendly.x, pair.Friendly.y, out Vector2 friendly) ||
                !Project(pair.Hostile.x, pair.Hostile.y, out Vector2 hostile)) continue;

            Vector2 along = delta / length;
            Vector2 normal = new Vector2(-along.y, along.x);
            float across = Vector2.Dot(friendly - hostile, normal);
            if (across < 0f) { across = -across; normal = -normal; }
            Vector2 sampleCenter = a + delta * (bin / (float)MeasuredLines.BankSteps);
            if (across < pixel || Vector2.Dot(friendly - sampleCenter, normal) < .15f * pixel ||
                Vector2.Dot(hostile - sampleCenter, normal) > -.15f * pixel) continue;

            var span = measured.DrySpans[index];
            Vector2 worldAlong = (span.B - span.A) * (pixel / length);
            // Undo tangent shear from an oblique projection before checking where the ink will land.
            Vector2 worldOut = ((pair.Friendly - pair.Hostile) * pixel -
                worldAlong * Vector2.Dot(friendly - hostile, along)) / across;
            Vector2 worldCenter = Vector2.Lerp(span.A, span.B, t);
            Vector2 f = worldCenter + worldOut * BankOffset, h = worldCenter - worldOut * BankOffset;
            Vector2 halfWidth = worldAlong * 4.5f;
            if (!MfdTerrainRelief.IsDryOnChart(worldCenter) || !MfdTerrainRelief.IsDryOnChart(f) ||
                !MfdTerrainRelief.IsDryOnChart(f - halfWidth) || !MfdTerrainRelief.IsDryOnChart(f + halfWidth) ||
                !MfdTerrainRelief.IsDryOnChart(h - halfWidth) || !MfdTerrainRelief.IsDryOnChart(h + halfWidth) ||
                !MfdTerrainRelief.IsDryOnChart(h - worldOut * (ToothHeight + 1f))) continue;
            bankMarks[OwnershipMarkCount++] = new BankMark { Center = a + delta * t, Along = along, ToFriendly = normal,
                FriendlyWorld = pair.Friendly, HostileWorld = pair.Hostile };
        }
    }

    // Center is the midpoint of the dash or the baseline of the outward-pointing tooth.
    internal static void DrawBankMark(VertexHelper vh, Vector2 center, Vector2 along, Vector2 outward, float pixel, bool friendly)
    {
        Vector2 halfWidth = along * (3.8f * pixel);
        Vector2 a = center - halfWidth, b = center + halfWidth;
        if (friendly)
        {
            SatelliteOverlay.Line(vh, a - along * (.45f * pixel), b + along * (.45f * pixel), 3.3f * pixel, FrontCasing);
            SatelliteOverlay.Line(vh, a, b, 2f * pixel, FriendlyBankInk);
            return;
        }
        Vector2 tip = center + outward * (ToothHeight * pixel);
        SatelliteOverlay.Line(vh, a, tip, 3.35f * pixel, FrontCasing);
        SatelliteOverlay.Line(vh, tip, b, 3.35f * pixel, FrontCasing);
        SatelliteOverlay.Line(vh, a, tip, 1.95f * pixel, HostileBankInk);
        SatelliteOverlay.Line(vh, tip, b, 1.95f * pixel, HostileBankInk);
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
        internal readonly List<(Vector2 A, Vector2 B, bool Hot)> DrySpans = new List<(Vector2, Vector2, bool)>(128);
        internal bool Dirty;
        internal int BankRevision;
        internal const int BankSteps = 8;
        internal struct BankSample { internal byte State; internal Vector2 Friendly, Hostile; }
        private readonly BankSample[] banks = new BankSample[MaximumFrontSegments * (BankSteps + 1)];
        private uint bankGridVersion;
        private FactionHQ lastHq;
        private TacticalSectorGrid lastGrid;
        private ulong lastHash;
        private float nextGridRead;

        internal int Read(FactionHQ hq)
        {
            if (hq == lastHq && Time.unscaledTime < nextGridRead) return Count;
            nextGridRead = Time.unscaledTime + 1f;
            TacticalSectorGrid grid = TheaterState.TerritoryRead(hq);
            ulong hash = grid?.FrontlineHash ?? 0UL;
            bool changed = hq != lastHq || grid != lastGrid || hash != lastHash;
            uint version = grid?.GridVersion ?? 0U;
            if (changed || bankGridVersion != version)
            {
                System.Array.Clear(banks, 0, DrySpans.Count * (BankSteps + 1));
                bankGridVersion = version;
                BankRevision++;
            }
            lastHq = hq;
            if (changed)
            {
                lastGrid = grid;
                lastHash = hash;
                Count = grid != null && grid.FrontlineSegmentCount > 0 ? grid.CopyFrontlineTraces(Points, Lengths, Pressures) : 0;
                DrySpans.Clear();
                Dirty = true;
            }
            return Count;
        }

        internal BankSample SampleBank(int spanIndex, int station)
        {
            ref BankSample result = ref banks[spanIndex * (BankSteps + 1) + station];
            if (result.State != 0) return result;
            result.State = 1;
            var span = DrySpans[spanIndex];
            Vector2 tangent = (span.B - span.A).normalized;
            Vector2 normal = new Vector2(-tangent.y, tangent.x);
            Vector2 at = Vector2.Lerp(span.A, span.B, station / (float)BankSteps);
            if (!MfdTerrainRelief.IsDryOnChart(at)) return result;

            // Sample close first. A wider pair can resolve a strip of genuinely contested cells.
            // If two observed pairs disagree, there is no trustworthy outward direction here.
            for (int i = 0; i < 2; i++)
            {
                Vector2 reach = normal * (lastGrid.CellSize * (i == 0 ? .8f : 1.65f));
                Vector2 left = at + reach, right = at - reach;
                if (!MfdTerrainRelief.IsDryOnChart(left) || !MfdTerrainRelief.IsDryOnChart(right)) break;
                SectorControl a = ControlAt(left), b = ControlAt(right);
                bool positive = a == SectorControl.Friendly && b == SectorControl.Hostile;
                if (!positive && !(a == SectorControl.Hostile && b == SectorControl.Friendly)) continue;
                if (result.State == 2)
                {
                    if (Vector2.Dot(result.Friendly - result.Hostile, positive ? reach : -reach) < 0f)
                        result.State = 1;
                    break;
                }
                result.State = 2;
                result.Friendly = positive ? left : right;
                result.Hostile = positive ? right : left;
            }
            return result;
        }

        private SectorControl ControlAt(Vector2 p) =>
            lastGrid.WorldToCell(p.x, p.y, out int col, out int row) ?
                lastGrid.GetSectorControl(col, row) : SectorControl.Neutral;

        internal void ClipToShore(Vector2 a, Vector2 b, bool hot)
        {
            if (DrySpans.Count >= MaximumFrontSegments) return;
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
                        if (DrySpans.Count == MaximumFrontSegments) return;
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
        if (!drafting && !tactical && !CommandOverlayState.StrPlanning) return;

        WarSnapshotView snapshot = WarState.Snapshot;
        for (int i = 0; i < snapshot.Fronts.Count && strokes.Count < 850; i++)
        {
            WarFrontView f = snapshot.Fronts[i];
            if (f.Side != side) continue;
            bool draft = drafting && preview.FrontId == f.Id;
            bool main = f.Directive.Priority == WarPriority.Main;
            bool selected = CommandOverlayState.StrPlanning && CommandOverlayState.SelectedFrontId == f.Id;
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
            if (s.Side != side || !s.Alive || s.Kind == WarOpsSiteKind.Satellite || !SatelliteOverlay.SupportsOps(s.Family)) continue;
            int before = strokes.Count;
            bool projected = Project(s.X, s.Z, out Vector2 center);
            if (plot.ArmedSiteId == s.Id && plot.ArmedRange > 0f)
                Range(new Vector3(s.X, 0f, s.Z), plot.ArmedRange, SatelliteOverlay.Gold, true);
            if (s.ActiveUntil > now && strokes.Count < 1850)
            {
                Mission(in s, center, projected, clock);
            }
            if (projected && InView(center))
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

    internal void Route(Vector3 origin, Vector2 destination, Color32 color)
    {
        if (Project(origin.x, origin.z, out Vector2 a) && Project(destination.x, destination.y, out Vector2 b))
            Add(a, b, 1.35f, color);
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
        for (int i = 0; i < OwnershipMarkCount && !dim; i++)
        {
            BankMark mark = bankMarks[i];
            Vector2 offset = mark.ToFriendly * (BankOffset * pixel);
            DrawBankMark(vh, mark.Center + offset, mark.Along, mark.ToFriendly, pixel, true);
            DrawBankMark(vh, mark.Center - offset, mark.Along, -mark.ToFriendly, pixel, false);
        }
        for (int i = FrontSegments; i < strokes.Count; i++)
        {
            Stroke s = strokes[i];
            byte halo = SatelliteOverlay.Mode == SatelliteMode.Ops ? (byte)(s.Ink.a * 140 / 255) : (byte)140;
            SatelliteOverlay.Line(vh, s.A, s.B, s.Width + pixel * 1.65f, new Color32(12, 24, 28, halo));
            SatelliteOverlay.Line(vh, s.A, s.B, s.Width, s.Ink);
        }
        if (!coneOn) return;
        SatelliteOverlay.Tri(vh, coneApex, coneLeft, coneRight, ConeFill);
        SatelliteOverlay.Line(vh, coneApex, coneLeft, pixel * 3.2f, ConeCasing);
        SatelliteOverlay.Line(vh, coneApex, coneRight, pixel * 3.2f, ConeCasing);
        SatelliteOverlay.Line(vh, coneApex, coneLeft, pixel * 1.4f, ConeEdge);
        SatelliteOverlay.Line(vh, coneApex, coneRight, pixel * 1.4f, ConeEdge);
    }
}
