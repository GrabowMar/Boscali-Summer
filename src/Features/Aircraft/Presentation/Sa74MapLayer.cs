using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>
/// Draws SA-74N Flashback nuclear strikes on the map: missile track with time to impact, blast and burn rings, the
/// spreading shock front and the downwind FALLOUT plume.
/// </summary>
[DefaultExecutionOrder(103)]
internal sealed class Sa74MapLayer : TacticalMapLayerBase, ISceneService
{
    private const int RingSegments = 48;
    private const int ArcSamples = 24;
    private const int PlumeSegments = 28;

    private static readonly Rgba ShockColor = new Rgba(1.00f, 0.92f, 0.56f, 0.94f);
    private static readonly Rgba Severe20Color = new Rgba(1.00f, 0.24f, 0.14f, 0.92f);
    private static readonly Rgba Moderate5Color = new Rgba(1.00f, 0.58f, 0.18f, 0.78f);
    private static readonly Rgba Light1Color = new Rgba(0.96f, 0.76f, 0.36f, 0.48f);
    private static readonly Rgba ThermalColor = new Rgba(1.00f, 0.42f, 0.12f, 0.70f);
    private static readonly Rgba PlumeFill = new Rgba(0.92f, 0.66f, 0.18f, 0.16f);
    private static readonly Rgba PlumeCoreFill = new Rgba(0.96f, 0.48f, 0.14f, 0.22f);
    private static readonly Rgba PlumeEdge = new Rgba(0.98f, 0.76f, 0.24f, 0.80f);
    private static readonly Rgba PlumeCoreEdge = new Rgba(1.00f, 0.54f, 0.16f, 0.85f);
    private static readonly Rgba ArcPast = new Rgba(1.00f, 0.42f, 0.18f, 0.92f);
    private static readonly Rgba ArcAhead = new Rgba(1.00f, 0.22f, 0.18f, 0.72f);
    private static readonly Rgba PreviewZoneColor = new Rgba(1.00f, 0.28f, 0.16f, 0.48f);
    private static readonly Rgba ReticleColor = new Rgba(1.00f, 0.18f, 0.18f, 0.96f);
    private static readonly Rgba ChevronColor = new Rgba(1.00f, 0.92f, 0.48f, 0.98f);
    private static readonly Rgba TrefoilColor = new Rgba(1.00f, 0.82f, 0.16f, 0.98f);
    private static readonly Rgba TrefoilCore = new Rgba(0.06f, 0.04f, 0.02f, 0.94f);

    private static readonly float[] RingXs = new float[RingSegments];
    private static readonly float[] RingYs = new float[RingSegments];
    private static readonly bool[] RingOk = new bool[RingSegments];
    private static readonly float[] PlumeXs = new float[PlumeSegments];
    private static readonly float[] PlumeYs = new float[PlumeSegments];
    private static readonly bool[] PlumeOk = new bool[PlumeSegments];
    private static readonly float[] PolyAx = new float[12];
    private static readonly float[] PolyAy = new float[12];
    private static readonly float[] PolyBx = new float[12];
    private static readonly float[] PolyBy = new float[12];
    private static readonly Dictionary<int, string> MtLabels = new Dictionary<int, string>(8);
    private static readonly Dictionary<int, string> TtiLabels = new Dictionary<int, string>(128);

    private static string GetMtLabel(int mt)
    {
        if (!MtLabels.TryGetValue(mt, out string label))
        {
            if (MtLabels.Count >= 64) MtLabels.Clear();
            label = "SA-74N · " + mt + " MT";
            MtLabels[mt] = label;
        }
        return label;
    }

    private static string GetTtiLabel(int ttiSec)
    {
        if (!TtiLabels.TryGetValue(ttiSec, out string label))
        {
            if (TtiLabels.Count >= 512) TtiLabels.Clear();
            label = "SA-74N · TTI " + ttiSec + "S";
            TtiLabels[ttiSec] = label;
        }
        return label;
    }

    protected override string LayerObjectName => "Boscali SA-74N Map Layer";
    protected override int VectorCapacity => 6144;
    protected override bool LastSibling => true;
    protected override bool AllowInReliefProjection => true;
    protected override float AnimatedRedrawIntervalSeconds => 0.08f;
    protected override int MaxCallouts => Sa74Fallout.MaxSites * 2 + 4;

    protected override int DataRevision =>
        (Sa74IcbmService.ActiveFlights.Count * 397) ^ Sa74Fallout.Sites.Count;

    protected override bool ShouldDisplay(in TacticalMapViewport viewport) =>
        Sa74IcbmService.ActiveFlights.Count > 0 || Sa74Fallout.Sites.Count > 0;

    protected override void Populate(in TacticalMapViewport viewport, AvQuadBuffer b, float invScale)
    {
        HasAnimatedContent = true;
        Rect clipRect = ComputeVisibleClipRect(in viewport, invScale);
        float shockLimit = Sa74Fallout.ShockRadius;

        int shownSites = 0;
        for (int i = 0; i < Sa74Fallout.Sites.Count && shownSites < Sa74Fallout.MaxSites; i++)
        {
            Sa74Fallout.Site site = Sa74Fallout.Sites[i];
            float age = Mathf.Max(0f, Time.time - site.Started);
            float yieldKt = site.YieldKilotons > 0f ? site.YieldKilotons : Sa74BlastShape.DefaultYieldKt;
            float burstH = site.BurstHeightM;
            float windX = site.WindDirX;
            float windZ = site.WindDirZ;
            float wLen = Mathf.Sqrt(windX * windX + windZ * windZ);
            if (wLen > 0.05f) { windX /= wLen; windZ /= wLen; }
            else { windX = 1f; windZ = 0f; }

            Sa74BlastZones zones = Sa74BlastShape.ZoneRadii(yieldKt, burstH);

            DrawFalloutPlume(in viewport, b, site.Position, windX, windZ, yieldKt, age, invScale, clipRect);
            DrawRing(in viewport, b, site.Position, zones.Light1Psi, Light1Color, 1.15f * invScale, dashed: true, clipRect);
            DrawRing(in viewport, b, site.Position, zones.Thermal3rdDeg, ThermalColor, 1.4f * invScale, dashed: true, clipRect);
            DrawRing(in viewport, b, site.Position, zones.Moderate5Psi, Moderate5Color, 1.7f * invScale, dashed: false, clipRect);
            DrawRing(in viewport, b, site.Position, zones.Severe20Psi, Severe20Color, 2.2f * invScale, dashed: false, clipRect);

            float frontR = Sa74BlastShape.FrontRadius(age, yieldKt, shockLimit);
            if (frontR < shockLimit * 0.995f)
                DrawRing(in viewport, b, site.Position, frontR, ShockColor, 2.8f * invScale, dashed: false, clipRect);

            if (viewport.TryProject(site.Position.x, site.Position.z, out float gx, out float gy) &&
                clipRect.Contains(new Vector2(gx, gy)))
            {
                DrawNuclearSymbol(b, gx, gy, 13.5f * invScale, invScale);
                Vector2 pos = ClampLabelPos(gx + 14f * invScale, gy - 20f * invScale, invScale, clipRect);
                AddCallout(pos.x, pos.y, invScale, GetMtLabel(Mathf.RoundToInt(yieldKt / 1000f)), TrefoilColor);
                shownSites++;
            }
        }

        IReadOnlyList<Sa74IcbmFlight> flights = Sa74IcbmService.ActiveFlights;
        for (int i = 0; i < flights.Count && i < 4; i++)
            DrawFlight(in viewport, b, flights[i], invScale, clipRect);
    }

    private Rect ComputeVisibleClipRect(in TacticalMapViewport viewport, float invScale)
    {
        bool projected = viewport.ProjectionActive;
        RectTransform surface = viewport.UseSurfaceMatrix && MapRoot != null ? MapRoot : viewport.MapImage;
        Rect rect = TransformRectToRoot(surface, squareToMinSide: !projected);

        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map != null)
        {
            RectTransform parentViewport = map.mapImage != null ? map.mapImage.transform.parent as RectTransform : null;
            if (parentViewport != null)
                rect = IntersectViewport(rect, parentViewport, squareToMinSide: !projected);
            RectTransform bgViewport = map.mapBackground != null ? map.mapBackground.rectTransform : null;
            if (bgViewport != null && bgViewport != parentViewport)
                rect = IntersectViewport(rect, bgViewport, squareToMinSide: !projected);
        }

        float pad = 3f * invScale;
        float topClear = 28f * invScale;
        if (rect.width > pad * 2f && rect.height > pad + topClear)
            rect = Rect.MinMaxRect(rect.xMin + pad, rect.yMin + pad, rect.xMax - pad, rect.yMax - topClear);

        if (!projected)
        {
            Vector2 span = TheaterFrame.Resolve();
            float halfW = span.x * 0.5f * viewport.DisplayFactor - pad;
            float halfH = span.y * 0.5f * viewport.DisplayFactor - pad;
            if (halfW > 0f && halfH > 0f)
            {
                float minX = Mathf.Max(rect.xMin, -halfW);
                float maxX = Mathf.Min(rect.xMax, halfW);
                float minY = Mathf.Max(rect.yMin, -halfH);
                float maxY = Mathf.Min(rect.yMax, halfH);
                rect = Rect.MinMaxRect(minX, minY, Mathf.Max(minX, maxX), Mathf.Max(minY, maxY));
            }
        }
        return rect;
    }

    private Rect TransformRectToRoot(RectTransform source, bool squareToMinSide)
    {
        if (source == null || MapRoot == null) return default;
        Rect vr = source.rect;
        if (squareToMinSide && vr.width > vr.height * 1.02f)
        {
            float halfSide = vr.height * 0.5f;
            Vector2 c = vr.center;
            vr = new Rect(c.x - halfSide, c.y - halfSide, vr.height, vr.height);
        }
        if (source == MapRoot) return vr;
        Vector3 worldMin = source.TransformPoint(new Vector3(vr.xMin, vr.yMin, 0f));
        Vector3 worldMax = source.TransformPoint(new Vector3(vr.xMax, vr.yMax, 0f));
        Vector3 localMin = MapRoot.InverseTransformPoint(worldMin);
        Vector3 localMax = MapRoot.InverseTransformPoint(worldMax);
        return Rect.MinMaxRect(
            Mathf.Min(localMin.x, localMax.x),
            Mathf.Min(localMin.y, localMax.y),
            Mathf.Max(localMin.x, localMax.x),
            Mathf.Max(localMin.y, localMax.y));
    }

    private Rect IntersectViewport(Rect current, RectTransform targetViewport, bool squareToMinSide)
    {
        if (targetViewport == null || MapRoot == null) return current;
        Rect local = TransformRectToRoot(targetViewport, squareToMinSide);
        float minX = Mathf.Max(current.xMin, local.xMin);
        float maxX = Mathf.Min(current.xMax, local.xMax);
        float minY = Mathf.Max(current.yMin, local.yMin);
        float maxY = Mathf.Min(current.yMax, local.yMax);
        return Rect.MinMaxRect(minX, minY, Mathf.Max(minX, maxX), Mathf.Max(minY, maxY));
    }

    private void DrawFlight(in TacticalMapViewport viewport, AvQuadBuffer b, Sa74IcbmFlight flight, float invScale, Rect clipRect)
    {
        var spec = new Sa74TrajectorySpec(
            new Vec3(flight.LaunchPos.x, flight.LaunchPos.y, flight.LaunchPos.z),
            new Vec3(flight.TargetPos.x, flight.TargetPos.y, flight.TargetPos.z),
            (byte)flight.Mode, flight.BurstHeightM, flight.YieldKt);
        float total = Mathf.Max(0.1f, flight.Duration);
        float elapsed = Mathf.Clamp(flight.Elapsed, 0f, total);

        float prevX = 0f, prevY = 0f;
        bool hasPrev = false;
        for (int s = 0; s <= ArcSamples; s++)
        {
            float t = total * s / ArcSamples;
            Sa74TrajectorySample pt = Sa74Trajectory.Evaluate(spec, t);
            if (!viewport.TryProject(pt.Pos.X, pt.Pos.Z, out float px, out float py))
            {
                hasPrev = false;
                continue;
            }
            if (hasPrev)
            {
                float x0 = prevX, y0 = prevY, x1 = px, y1 = py;
                if (ClipSegment(ref x0, ref y0, ref x1, ref y1, clipRect))
                {
                    if (t <= elapsed) AvStrokes.Line(b, x0, y0, x1, y1, 2.2f * invScale, ArcPast);
                    else AvStrokes.DashedLine(b, x0, y0, x1, y1, 7f * invScale, 5f * invScale, 1.8f * invScale, ArcAhead);
                }
            }
            prevX = px;
            prevY = py;
            hasPrev = true;
        }

        if (viewport.TryProject(flight.LaunchPos.x, flight.LaunchPos.z, out float lx, out float ly) &&
            clipRect.Contains(new Vector2(lx, ly)))
            AvStrokes.Diamond(b, lx, ly, 7f * invScale, 1.6f * invScale, ArcPast);

        GlobalPosition cur = flight.CurrentGlobalPos;
        if (viewport.TryProject(cur.x, cur.z, out float cx, out float cy) &&
            clipRect.Contains(new Vector2(cx, cy)))
        {
            Vec3 vel = flight.Sample.Vel;
            float angle = Mathf.Atan2(vel.Z, vel.X);
            DrawChevron(b, cx, cy, angle, 9f * invScale, 2.2f * invScale, ChevronColor);
        }

        Sa74BlastZones previewZones = Sa74BlastShape.ZoneRadii(flight.YieldKt, flight.BurstHeightM);
        DrawRing(in viewport, b, flight.TargetPos, previewZones.Moderate5Psi, PreviewZoneColor, 1.2f * invScale, dashed: true, clipRect);
        DrawRing(in viewport, b, flight.TargetPos, previewZones.Severe20Psi, PreviewZoneColor.WithAlpha(0.65f), 1.4f * invScale, dashed: true, clipRect);

        if (viewport.TryProject(flight.TargetPos.x, flight.TargetPos.z, out float tx, out float ty) &&
            clipRect.Contains(new Vector2(tx, ty)))
        {
            float pulse = 1f + 0.14f * Mathf.Sin(Time.unscaledTime * 6f);
            float r = 13f * invScale * pulse;
            AvStrokes.Diamond(b, tx, ty, r, 1.8f * invScale, ReticleColor);
            AvStrokes.Cross(b, tx, ty, r * 0.65f, 1.6f * invScale, ReticleColor);

            Vector2 pos = ClampLabelPos(tx + 14f * invScale, ty - 22f * invScale, invScale, clipRect);
            AddCallout(pos.x, pos.y, invScale, GetTtiLabel(Mathf.CeilToInt(flight.Sample.TimeToImpactS)), ReticleColor);
        }
    }

    private void DrawFalloutPlume(in TacticalMapViewport viewport, AvQuadBuffer b, GlobalPosition center, float windX, float windZ,
        float yieldKt, float age, float invScale, Rect clipRect)
    {
        if (age < 15f) return;
        float s = Sa74BlastShape.YieldScale(yieldKt);
        float gzRadius = 6000f * s;
        float reach = gzRadius + 55000f * s * Scalar.SmoothStep(15f, 450f, age);
        if (!viewport.TryProject(center.x, center.z, out float cx, out float cy)) return;

        DrawPlumeLobe(in viewport, b, center, cx, cy, windX, windZ, gzRadius, reach, 1f, 1f, invScale,
            PlumeFill, PlumeEdge, dashed: true, clipRect);
        DrawPlumeLobe(in viewport, b, center, cx, cy, windX, windZ, gzRadius * 0.7f, reach * 0.56f, 0.52f, 0.55f, invScale,
            PlumeCoreFill, PlumeCoreEdge, dashed: false, clipRect);

        float lxWorld = center.x + windX * (reach * 0.52f);
        float lzWorld = center.z + windZ * (reach * 0.52f);
        if (viewport.TryProject(lxWorld, lzWorld, out float lx, out float ly) &&
            clipRect.Contains(new Vector2(lx, ly)))
        {
            Vector2 pos = ClampLabelPos(lx, ly, invScale, clipRect);
            AddCallout(pos.x, pos.y, invScale, "FALLOUT", PlumeEdge);
        }
    }

    private static void DrawPlumeLobe(in TacticalMapViewport viewport, AvQuadBuffer b, GlobalPosition center, float cx, float cy,
        float windX, float windZ, float gzRadius, float reach, float widthScale, float lengthScale,
        float invScale, Rgba fill, Rgba edge, bool dashed, Rect clipRect)
    {
        float perpX = -windZ;
        float perpZ = windX;
        float upwind = gzRadius * 0.72f;
        float downwind = reach * lengthScale;

        for (int i = 0; i < PlumeSegments; i++)
        {
            float theta = i * (Mathf.PI * 2f / PlumeSegments);
            float cos = Mathf.Cos(theta);
            float sin = Mathf.Sin(theta);
            float along = cos >= 0f ? cos * downwind : cos * upwind;
            float belly = (gzRadius * 0.78f + 0.22f * reach * Scalar.SmoothStep(-0.35f, 0.45f, cos)) * widthScale;
            float cross = sin * belly;
            float wx = center.x + windX * along + perpX * cross;
            float wz = center.z + windZ * along + perpZ * cross;
            PlumeOk[i] = viewport.TryProject(wx, wz, out PlumeXs[i], out PlumeYs[i]);
        }

        for (int i = 0; i < PlumeSegments; i++)
        {
            int next = (i + 1) % PlumeSegments;
            if (!PlumeOk[i] || !PlumeOk[next]) continue;
            AddClippedTriangle(b, cx, cy, PlumeXs[i], PlumeYs[i], PlumeXs[next], PlumeYs[next], fill, clipRect);

            if (dashed && (i & 1) == 1) continue;
            float x0 = PlumeXs[i], y0 = PlumeYs[i], x1 = PlumeXs[next], y1 = PlumeYs[next];
            if (ClipSegment(ref x0, ref y0, ref x1, ref y1, clipRect))
                AvStrokes.Line(b, x0, y0, x1, y1, (dashed ? 1.3f : 1.4f) * invScale, edge);
        }
    }

    private static void AddClippedTriangle(AvQuadBuffer b, float x0, float y0, float x1, float y1, float x2, float y2,
        Rgba fill, Rect rect)
    {
        PolyAx[0] = x0; PolyAy[0] = y0;
        PolyAx[1] = x1; PolyAy[1] = y1;
        PolyAx[2] = x2; PolyAy[2] = y2;
        int n = 3;
        n = ClipPolyEdge(PolyAx, PolyAy, n, PolyBx, PolyBy, 0, rect.xMin);
        if (n < 3) return;
        n = ClipPolyEdge(PolyBx, PolyBy, n, PolyAx, PolyAy, 1, rect.xMax);
        if (n < 3) return;
        n = ClipPolyEdge(PolyAx, PolyAy, n, PolyBx, PolyBy, 2, rect.yMin);
        if (n < 3) return;
        n = ClipPolyEdge(PolyBx, PolyBy, n, PolyAx, PolyAy, 3, rect.yMax);
        if (n < 3) return;

        for (int i = 1; i + 1 < n; i++)
            b.Add(PolyAx[0], PolyAy[0], PolyAx[i], PolyAy[i], PolyAx[i + 1], PolyAy[i + 1], PolyAx[0], PolyAy[0],
                fill, fill, fill, fill);
    }

    private static int ClipPolyEdge(float[] inX, float[] inY, int count, float[] outX, float[] outY, int edge, float bound)
    {
        bool Inside(float x, float y) => edge switch
        {
            0 => x >= bound,
            1 => x <= bound,
            2 => y >= bound,
            _ => y <= bound
        };

        int outCount = 0;
        float px = inX[count - 1], py = inY[count - 1];
        bool pIn = Inside(px, py);
        for (int i = 0; i < count; i++)
        {
            float cx = inX[i], cy = inY[i];
            bool cIn = Inside(cx, cy);
            if (cIn != pIn && outCount < outX.Length)
            {
                float t = edge <= 1
                    ? (Mathf.Abs(cx - px) > 1e-6f ? (bound - px) / (cx - px) : 0f)
                    : (Mathf.Abs(cy - py) > 1e-6f ? (bound - py) / (cy - py) : 0f);
                outX[outCount] = px + (cx - px) * t;
                outY[outCount] = py + (cy - py) * t;
                outCount++;
            }
            if (cIn && outCount < outX.Length)
            {
                outX[outCount] = cx;
                outY[outCount] = cy;
                outCount++;
            }
            px = cx; py = cy; pIn = cIn;
        }
        return outCount;
    }

    private static void DrawRing(in TacticalMapViewport viewport, AvQuadBuffer b, GlobalPosition center, float radiusM,
        Rgba color, float strokeWidth, bool dashed, Rect clipRect)
    {
        if (radiusM <= 1f) return;
        for (int i = 0; i < RingSegments; i++)
        {
            float a = i * (Mathf.PI * 2f / RingSegments);
            RingOk[i] = viewport.TryProject(center.x + Mathf.Cos(a) * radiusM, center.z + Mathf.Sin(a) * radiusM,
                out RingXs[i], out RingYs[i]);
        }
        for (int i = 0; i < RingSegments; i++)
        {
            if (dashed && (i & 1) == 1) continue;
            int next = (i + 1) % RingSegments;
            if (!RingOk[i] || !RingOk[next]) continue;
            float x0 = RingXs[i], y0 = RingYs[i], x1 = RingXs[next], y1 = RingYs[next];
            if (ClipSegment(ref x0, ref y0, ref x1, ref y1, clipRect))
                AvStrokes.Line(b, x0, y0, x1, y1, strokeWidth, color);
        }
    }

    private static bool ClipSegment(ref float x0, ref float y0, ref float x1, ref float y1, Rect rect)
    {
        const int Inside = 0, Left = 1, Right = 2, Bottom = 4, Top = 8;
        int OutCode(float x, float y)
        {
            int code = Inside;
            if (x < rect.xMin) code |= Left;
            else if (x > rect.xMax) code |= Right;
            if (y < rect.yMin) code |= Bottom;
            else if (y > rect.yMax) code |= Top;
            return code;
        }

        int out0 = OutCode(x0, y0);
        int out1 = OutCode(x1, y1);
        for (int iter = 0; iter < 8; iter++)
        {
            if ((out0 | out1) == 0) return true;
            if ((out0 & out1) != 0) return false;
            int outcode = out0 != 0 ? out0 : out1;
            float x = 0f, y = 0f;
            float dx = x1 - x0, dy = y1 - y0;
            if ((outcode & Top) != 0)
            {
                if (Mathf.Abs(dy) < 1e-6f) return false;
                x = x0 + dx * (rect.yMax - y0) / dy;
                y = rect.yMax;
            }
            else if ((outcode & Bottom) != 0)
            {
                if (Mathf.Abs(dy) < 1e-6f) return false;
                x = x0 + dx * (rect.yMin - y0) / dy;
                y = rect.yMin;
            }
            else if ((outcode & Right) != 0)
            {
                if (Mathf.Abs(dx) < 1e-6f) return false;
                y = y0 + dy * (rect.xMax - x0) / dx;
                x = rect.xMax;
            }
            else if ((outcode & Left) != 0)
            {
                if (Mathf.Abs(dx) < 1e-6f) return false;
                y = y0 + dy * (rect.xMin - x0) / dx;
                x = rect.xMin;
            }

            if (outcode == out0) { x0 = x; y0 = y; out0 = OutCode(x0, y0); }
            else { x1 = x; y1 = y; out1 = OutCode(x1, y1); }
        }
        return (out0 | out1) == 0;
    }

    private static void DrawNuclearSymbol(AvQuadBuffer b, float cx, float cy, float r, float invScale)
    {
        AvStrokes.Ring(b, cx, cy, r * 1.15f, 16, 2.4f * invScale, TrefoilCore);
        AvStrokes.Ring(b, cx, cy, r * 1.15f, 16, 1.3f * invScale, TrefoilColor);
        for (int w = 0; w < 3; w++)
        {
            float a0 = w * (Mathf.PI * 2f / 3f) + 0.35f;
            float a1 = a0 + 1.05f;
            float x0 = cx + Mathf.Cos(a0) * r, y0 = cy + Mathf.Sin(a0) * r;
            float x1 = cx + Mathf.Cos(a1) * r, y1 = cy + Mathf.Sin(a1) * r;
            float i0x = cx + Mathf.Cos(a0) * (r * 0.28f), i0y = cy + Mathf.Sin(a0) * (r * 0.28f);
            float i1x = cx + Mathf.Cos(a1) * (r * 0.28f), i1y = cy + Mathf.Sin(a1) * (r * 0.28f);
            b.Add(i0x, i0y, x0, y0, x1, y1, i1x, i1y, TrefoilColor, TrefoilColor, TrefoilColor, TrefoilColor);
        }
        AvStrokes.Diamond(b, cx, cy, r * 0.28f, 1.6f * invScale, TrefoilCore);
    }

    private static void DrawChevron(AvQuadBuffer b, float cx, float cy, float angleRad, float size, float stroke, Rgba color)
    {
        float fx = Mathf.Cos(angleRad), fy = Mathf.Sin(angleRad);
        float rx = -fy, ry = fx;
        float tipX = cx + fx * size, tipY = cy + fy * size;
        float lx = cx - fx * (size * 0.7f) - rx * (size * 0.65f);
        float ly = cy - fy * (size * 0.7f) - ry * (size * 0.65f);
        float rpx = cx - fx * (size * 0.7f) + rx * (size * 0.65f);
        float rpy = cy - fy * (size * 0.7f) + ry * (size * 0.65f);
        AvStrokes.Line(b, lx, ly, tipX, tipY, stroke, color);
        AvStrokes.Line(b, rpx, rpy, tipX, tipY, stroke, color);
    }

    private static Vector2 ClampLabelPos(float x, float y, float invScale, Rect mapRect)
    {
        float minX = mapRect.xMin + 8f * invScale;
        float maxX = mapRect.xMax - 140f * invScale;
        float minY = mapRect.yMin + 14f * invScale;
        float maxY = mapRect.yMax - 14f * invScale;
        float cx = maxX > minX ? Mathf.Clamp(x, minX, maxX) : x;
        float cy = maxY > minY ? Mathf.Clamp(y, minY, maxY) : y;
        return new Vector2(cx, cy);
    }
}
