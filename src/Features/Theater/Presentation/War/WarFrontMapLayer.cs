using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Theater.Presentation.War;

[DefaultExecutionOrder(1002)]
internal sealed class WarFrontMapLayer : MonoBehaviour, ISceneService
{
    private const int QuadCapacity = 6144;
    private const int MaxPolylinePoints = 512;
    private const int MaxFrontLinks = 64;

    private static readonly Rgba NeutralColor = new Rgba(0.64f, 0.70f, 0.76f, 0.90f);
    private static readonly Rgba FriendlyColor = new Rgba(0.20f, 0.62f, 0.98f, 0.96f);
    private static readonly Rgba HostileColor = new Rgba(0.94f, 0.27f, 0.24f, 0.96f);
    private static readonly Rgba ExtraFactionColor = new Rgba(0.96f, 0.72f, 0.22f, 0.96f);
    private static readonly Rgba ExtraFactionAltColor = new Rgba(0.76f, 0.44f, 0.96f, 0.96f);

    private static readonly Rgba CasingColor = new Rgba(0.03f, 0.05f, 0.08f, 0.90f);
    private static readonly Rgba FrontCoreColor = new Rgba(0.96f, 0.98f, 1.00f, 0.94f);
    private static readonly Rgba NeutralFrontCoreColor = new Rgba(0.84f, 0.89f, 0.94f, 0.82f);
    private static readonly Rgba ContestedLinkColor = new Rgba(0.92f, 0.80f, 0.52f, 0.34f);
    private static readonly Rgba NeutralLinkColor = new Rgba(0.62f, 0.70f, 0.78f, 0.22f);

    private readonly Dictionary<int, int> zoneIndexById = new Dictionary<int, int>(64);
    private readonly Dictionary<int, int> linkIndexById = new Dictionary<int, int>(128);

    private readonly float[] polyX = new float[MaxPolylinePoints];
    private readonly float[] polyY = new float[MaxPolylinePoints];
    private readonly float[] normX = new float[MaxPolylinePoints];
    private readonly float[] normY = new float[MaxPolylinePoints];

    private readonly float[] linkMidX = new float[MaxFrontLinks];
    private readonly float[] linkMidY = new float[MaxFrontLinks];
    private readonly float[] linkDirX = new float[MaxFrontLinks];
    private readonly float[] linkDirY = new float[MaxFrontLinks];

    private RectTransform mapRoot;
    private AvVector vector;

    private bool wasVisible;
    private int lastWarRevision = -1;
    private bool lastProjected;
    private int lastProjectionRevision = -1;
    private float lastScreenScale = -1f;
    private float lastFactor = -1f;
    private FactionHQ lastHq;

    public void ResetForScene()
    {
        if (mapRoot != null)
            Destroy(mapRoot.gameObject);
        mapRoot = null;
        vector = null;
        wasVisible = false;
        lastWarRevision = -1;
        lastProjected = false;
        lastProjectionRevision = -1;
        lastScreenScale = -1f;
        lastFactor = -1f;
        lastHq = null;
        zoneIndexById.Clear();
        linkIndexById.Clear();
    }

    private void OnDestroy() => ResetForScene();

    private void LateUpdate()
    {
        if (Application.isBatchMode) return;

        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (!WarState.Available || map == null || map.mapImage == null || !DynamicMap.mapMaximized)
        {
            HideLayer();
            return;
        }

        if (mapRoot == null && !EnsureLayer(map))
            return;

        if (!mapRoot.gameObject.activeSelf)
            mapRoot.gameObject.SetActive(true);

        if (mapRoot.parent != map.mapImage.transform)
            AttachToMapImage(map.mapImage.transform);

        mapRoot.SetAsFirstSibling();

        bool projected = CommandOverlayState.MapProjection.IsActive;
        int projRev = projected ? CommandOverlayState.MapProjection.Revision : 0;
        float factor = map.mapDisplayFactor;
        float screenScale = Mathf.Abs(mapRoot.lossyScale.x);

        if (!float.IsFinite(screenScale) || screenScale < 0.001f ||
            (!projected && (!float.IsFinite(factor) || factor <= 1e-6f)))
        {
            HideLayer();
            return;
        }

        int warRev = WarState.Revision;
        FactionHQ hq = map.HQ;
        bool scaleChanged = lastScreenScale < 0f ||
            Mathf.Abs(screenScale - lastScreenScale) > Mathf.Max(0.0005f, lastScreenScale * 0.01f);
        bool factorChanged = !Mathf.Approximately(factor, lastFactor);

        bool dirty = !wasVisible ||
                     warRev != lastWarRevision ||
                     projected != lastProjected ||
                     projRev != lastProjectionRevision ||
                     scaleChanged ||
                     factorChanged ||
                     hq != lastHq;

        if (!dirty) return;

        wasVisible = true;
        lastWarRevision = warRev;
        lastProjected = projected;
        lastProjectionRevision = projRev;
        lastScreenScale = screenScale;
        lastFactor = factor;
        lastHq = hq;

        Rebuild(WarState.Snapshot, hq, projected, factor, 1f / screenScale);
    }

    private void HideLayer()
    {
        wasVisible = false;
        if (mapRoot != null && mapRoot.gameObject.activeSelf)
            mapRoot.gameObject.SetActive(false);
    }

    private bool EnsureLayer(DynamicMap map)
    {
        if (map == null || map.mapImage == null) return false;

        var rootGo = new GameObject("Boscali War Front Map Layer", typeof(RectTransform));
        mapRoot = (RectTransform)rootGo.transform;
        AttachToMapImage(map.mapImage.transform);

        CanvasGroup group = rootGo.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;

        vector = AvVector.Create(mapRoot, "WarFrontInk", QuadCapacity);
        vector.raycastTarget = false;
        vector.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        return true;
    }

    private void AttachToMapImage(Transform mapImageTransform)
    {
        mapRoot.SetParent(mapImageTransform, false);
        mapRoot.anchorMin = new Vector2(0.5f, 0.5f);
        mapRoot.anchorMax = new Vector2(0.5f, 0.5f);
        mapRoot.pivot = new Vector2(0.5f, 0.5f);
        mapRoot.sizeDelta = Vector2.zero;
        mapRoot.anchoredPosition = Vector2.zero;
        mapRoot.localScale = Vector3.one;
        mapRoot.localPosition = Vector3.zero;
    }

    private void Rebuild(WarSnapshotView snapshot, FactionHQ hq, bool projected, float factor, float px)
    {
        if (vector == null) return;

        AvQuadBuffer buf = vector.Buffer;
        buf.Clear();

        IReadOnlyList<WarZoneView> zones = snapshot.Zones;
        IReadOnlyList<WarLinkView> links = snapshot.Links;
        IReadOnlyList<WarFrontLineView> fronts = snapshot.FrontLines;

        zoneIndexById.Clear();
        for (int i = 0; i < zones.Count; i++)
            zoneIndexById[zones[i].Id] = i;

        linkIndexById.Clear();
        for (int i = 0; i < links.Count; i++)
            linkIndexById[links[i].Id] = i;

        byte localSide = ResolveLocalSide(hq);

        DrawLinks(buf, zones, links, projected, factor, px, localSide);
        DrawFrontLines(buf, zones, links, fronts, projected, factor, px, localSide);
        DrawZones(buf, zones, projected, factor, px, localSide);

        vector.Commit();
    }

    private void DrawLinks(
        AvQuadBuffer buf,
        IReadOnlyList<WarZoneView> zones,
        IReadOnlyList<WarLinkView> links,
        bool projected,
        float factor,
        float px,
        byte localSide)
    {
        float minStepSq = (3.5f * px) * (3.5f * px);

        for (int i = 0; i < links.Count; i++)
        {
            if (buf.Overflowed) return;

            WarLinkView link = links[i];
            bool hasA = zoneIndexById.TryGetValue(link.ZoneA, out int idxA);
            bool hasB = zoneIndexById.TryGetValue(link.ZoneB, out int idxB);

            Rgba color = NeutralLinkColor;
            if (link.IsContested)
            {
                color = ContestedLinkColor;
            }
            else if (hasA && hasB)
            {
                byte ownerA = zones[idxA].Owner;
                byte ownerB = zones[idxB].Owner;
                if (ownerA != 0 && ownerA == ownerB)
                {
                    Rgba side = SideColor(ownerA, localSide);
                    color = MixRgb(NeutralLinkColor, side, 0.55f).WithAlpha(0.28f);
                }
            }

            if (link.IsSeaOrAirFallback)
                color = color.WithAlpha(color.A * 0.85f);

            float width = (link.IsSeaOrAirFallback ? 0.95f : 1.15f) * px;
            int pointCount = BuildLinkPolyline(link, hasA, hasB, zones, idxA, idxB, projected, factor, minStepSq);
            if (pointCount < 2) continue;

            if (link.IsSeaOrAirFallback)
            {
                float dash = 6f * px;
                float gap = 5f * px;
                for (int p = 0; p + 1 < pointCount; p++)
                    DrawCappedDash(buf, polyX[p], polyY[p], polyX[p + 1], polyY[p + 1], dash, gap, width, color);
            }
            else
            {
                for (int p = 0; p + 1 < pointCount; p++)
                    AvStrokes.Line(buf, polyX[p], polyY[p], polyX[p + 1], polyY[p + 1], width, color);
            }
        }
    }

    private int BuildLinkPolyline(
        in WarLinkView link,
        bool hasA,
        bool hasB,
        IReadOnlyList<WarZoneView> zones,
        int idxA,
        int idxB,
        bool projected,
        float factor,
        float minStepSq)
    {
        WarPoint[] path = link.RoadPath;
        if (path != null && path.Length >= 2)
        {
            int count = 0;
            for (int i = 0; i < path.Length && count < MaxPolylinePoints; i++)
            {
                if (!TryProject(projected, factor, path[i].X, path[i].Z, out float x, out float y))
                    continue;

                if (count > 0 && i < path.Length - 1)
                {
                    float dx = x - polyX[count - 1];
                    float dy = y - polyY[count - 1];
                    if (dx * dx + dy * dy < minStepSq) continue;
                }

                polyX[count] = x;
                polyY[count] = y;
                count++;
            }
            return count;
        }

        if (!hasA || !hasB) return 0;
        if (!TryProject(projected, factor, zones[idxA].X, zones[idxA].Z, out float ax, out float ay)) return 0;
        if (!TryProject(projected, factor, zones[idxB].X, zones[idxB].Z, out float bx, out float by)) return 0;
        polyX[0] = ax;
        polyY[0] = ay;
        polyX[1] = bx;
        polyY[1] = by;
        return 2;
    }

    private void DrawFrontLines(
        AvQuadBuffer buf,
        IReadOnlyList<WarZoneView> zones,
        IReadOnlyList<WarLinkView> links,
        IReadOnlyList<WarFrontLineView> fronts,
        bool projected,
        float factor,
        float px,
        byte localSide)
    {
        float minStepSq = (2.5f * px) * (2.5f * px);
        float flankOffset = 2.6f * px;
        float flankHalfW = 1.15f * px;
        float casingHalfW = 1.45f * px;
        float coreHalfW = 0.65f * px;

        for (int f = 0; f < fronts.Count; f++)
        {
            if (buf.Overflowed) return;

            WarFrontLineView front = fronts[f];
            WarPoint[] points = front.Points;
            if (points == null || points.Length < 2) continue;

            int count = ProjectPolyline(points, projected, factor, minStepSq);
            if (count < 2) continue;

            int refCount = CollectFrontLinkDirs(front, zones, links, projected, factor);
            ComputeJointNormals(count, refCount);

            Rgba sideAColor = SideColor(front.SideA, localSide).WithAlpha(0.88f);
            Rgba sideBColor = front.SideB != 0
                ? SideColor(front.SideB, localSide).WithAlpha(0.88f)
                : NeutralColor.WithAlpha(0.55f);
            Rgba coreColor = front.SideB != 0 ? FrontCoreColor : NeutralFrontCoreColor;

            // SideA flank (-normal), SideB flank (+normal), center casing, and bright core.
            EmitRibbon(buf, count, -flankOffset, flankHalfW, sideAColor);
            EmitRibbon(buf, count, flankOffset, flankHalfW, sideBColor);
            EmitRibbon(buf, count, 0f, casingHalfW, CasingColor);

            if (front.SideB != 0)
            {
                EmitRibbon(buf, count, 0f, coreHalfW, coreColor);
            }
            else
            {
                float dash = 6.5f * px;
                float gap = 4.5f * px;
                float coreWidth = coreHalfW * 2f;
                for (int i = 0; i + 1 < count; i++)
                    DrawCappedDash(buf, polyX[i], polyY[i], polyX[i + 1], polyY[i + 1], dash, gap, coreWidth, coreColor);
            }
        }
    }

    private int ProjectPolyline(WarPoint[] points, bool projected, float factor, float minStepSq)
    {
        int count = 0;
        for (int i = 0; i < points.Length && count < MaxPolylinePoints; i++)
        {
            if (!TryProject(projected, factor, points[i].X, points[i].Z, out float x, out float y))
                continue;

            if (count > 0 && i < points.Length - 1)
            {
                float dx = x - polyX[count - 1];
                float dy = y - polyY[count - 1];
                if (dx * dx + dy * dy < minStepSq) continue;
            }

            polyX[count] = x;
            polyY[count] = y;
            count++;
        }
        return count;
    }

    private int CollectFrontLinkDirs(
        in WarFrontLineView front,
        IReadOnlyList<WarZoneView> zones,
        IReadOnlyList<WarLinkView> links,
        bool projected,
        float factor)
    {
        int[] linkIds = front.LinkIds;
        if (linkIds == null || linkIds.Length == 0) return 0;

        int refCount = 0;
        for (int i = 0; i < linkIds.Length && refCount < MaxFrontLinks; i++)
        {
            if (!linkIndexById.TryGetValue(linkIds[i], out int li)) continue;
            WarLinkView link = links[li];
            if (!zoneIndexById.TryGetValue(link.ZoneA, out int ia) ||
                !zoneIndexById.TryGetValue(link.ZoneB, out int ib))
                continue;

            WarZoneView za = zones[ia];
            WarZoneView zb = zones[ib];

            // Orient vector from SideA toward SideB.
            WarZoneView fromZone;
            WarZoneView toZone;
            if (za.Owner == front.SideA && zb.Owner == front.SideB)
            {
                fromZone = za;
                toZone = zb;
            }
            else if (zb.Owner == front.SideA && za.Owner == front.SideB)
            {
                fromZone = zb;
                toZone = za;
            }
            else
            {
                continue;
            }

            if (!TryProject(projected, factor, fromZone.X, fromZone.Z, out float fx, out float fy) ||
                !TryProject(projected, factor, toZone.X, toZone.Z, out float tx, out float ty))
                continue;

            float dx = tx - fx;
            float dy = ty - fy;
            float len = Mathf.Sqrt(dx * dx + dy * dy);
            if (len < 1e-4f) continue;

            linkMidX[refCount] = (fx + tx) * 0.5f;
            linkMidY[refCount] = (fy + ty) * 0.5f;
            linkDirX[refCount] = dx / len;
            linkDirY[refCount] = dy / len;
            refCount++;
        }

        return refCount;
    }

    private void ComputeJointNormals(int count, int refCount)
    {
        for (int i = 0; i < count; i++)
        {
            float inX = 0f, inY = 0f;
            if (i > 0)
            {
                float dx = polyX[i] - polyX[i - 1];
                float dy = polyY[i] - polyY[i - 1];
                float len = Mathf.Sqrt(dx * dx + dy * dy);
                if (len > 1e-5f) { inX = dx / len; inY = dy / len; }
            }

            float outX = 0f, outY = 0f;
            if (i + 1 < count)
            {
                float dx = polyX[i + 1] - polyX[i];
                float dy = polyY[i + 1] - polyY[i];
                float len = Mathf.Sqrt(dx * dx + dy * dy);
                if (len > 1e-5f) { outX = dx / len; outY = dy / len; }
            }

            float tx = inX + outX;
            float ty = inY + outY;
            float tLen = Mathf.Sqrt(tx * tx + ty * ty);
            if (tLen < 1e-5f)
            {
                tx = outX != 0f || outY != 0f ? outX : inX;
                ty = outX != 0f || outY != 0f ? outY : inY;
                tLen = Mathf.Sqrt(tx * tx + ty * ty);
            }

            float nx = tLen > 1e-5f ? -ty / tLen : 0f;
            float ny = tLen > 1e-5f ? tx / tLen : 1f;

            // Miter scale clamped to avoid spikes at sharp hairpins.
            float legX = outX != 0f || outY != 0f ? outX : inX;
            float legY = outX != 0f || outY != 0f ? outY : inY;
            float cos = Mathf.Abs(nx * -legY + ny * legX);
            float miter = 1f / Mathf.Max(0.55f, cos);
            nx *= miter;
            ny *= miter;

            normX[i] = nx;
            normY[i] = ny;
        }

        if (refCount <= 0) return;

        // Vote globally along the polyline so the normal stays consistent across the entire front.
        float vote = 0f;
        for (int i = 0; i < count; i++)
        {
            float px = polyX[i];
            float py = polyY[i];
            int best = 0;
            float bestDistSq = float.MaxValue;
            for (int r = 0; r < refCount; r++)
            {
                float dx = px - linkMidX[r];
                float dy = py - linkMidY[r];
                float dSq = dx * dx + dy * dy;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    best = r;
                }
            }
            vote += normX[i] * linkDirX[best] + normY[i] * linkDirY[best];
        }

        if (vote < 0f)
        {
            for (int i = 0; i < count; i++)
            {
                normX[i] = -normX[i];
                normY[i] = -normY[i];
            }
        }
    }

    private void EmitRibbon(AvQuadBuffer buf, int count, float centerOffset, float halfWidth, Rgba color)
    {
        float r0 = centerOffset - halfWidth;
        float r1 = centerOffset + halfWidth;

        for (int i = 0; i + 1 < count; i++)
        {
            float ax = polyX[i], ay = polyY[i];
            float bx = polyX[i + 1], by = polyY[i + 1];
            float nax = normX[i], nay = normY[i];
            float nbx = normX[i + 1], nby = normY[i + 1];

            if (!buf.Add(
                    ax + nax * r0, ay + nay * r0,
                    bx + nbx * r0, by + nby * r0,
                    bx + nbx * r1, by + nby * r1,
                    ax + nax * r1, ay + nay * r1,
                    color, color, color, color))
                return;
        }
    }

    private void DrawZones(
        AvQuadBuffer buf,
        IReadOnlyList<WarZoneView> zones,
        bool projected,
        float factor,
        float px,
        byte localSide)
    {
        Rgba halo = CasingColor.WithAlpha(0.82f);

        for (int i = 0; i < zones.Count; i++)
        {
            if (buf.Overflowed) return;

            WarZoneView zone = zones[i];
            if (!TryProject(projected, factor, zone.X, zone.Z, out float cx, out float cy))
                continue;

            Rgba color = SideColor(zone.Owner, localSide);
            float w = 1.75f * px;
            float hw = w + 1.1f * px;

            switch (zone.Kind)
            {
                case WarZoneKind.Airbase:
                    AvStrokes.Ring(buf, cx, cy, 11f * px, 16, hw, halo);
                    AvStrokes.Ring(buf, cx, cy, 11f * px, 16, w, color);
                    break;

                case WarZoneKind.Town:
                    DrawSquare(buf, cx, cy, 6.5f * px, hw, halo);
                    DrawSquare(buf, cx, cy, 6.5f * px, w, color);
                    break;

                case WarZoneKind.Factory:
                    AvStrokes.Ring(buf, cx, cy, 7.5f * px, 6, hw, halo);
                    AvStrokes.Ring(buf, cx, cy, 7.5f * px, 6, w, color);
                    break;

                case WarZoneKind.Port:
                    AvStrokes.Diamond(buf, cx, cy, 8f * px, hw, halo);
                    AvStrokes.Line(buf, cx - 5f * px, cy - 9.5f * px, cx + 5f * px, cy - 9.5f * px, hw, halo);
                    AvStrokes.Diamond(buf, cx, cy, 8f * px, w, color);
                    AvStrokes.Line(buf, cx - 5f * px, cy - 9.5f * px, cx + 5f * px, cy - 9.5f * px, w, color);
                    break;

                default:
                    AvStrokes.DashedRing(buf, cx, cy, 8.5f * px, 8, 0.6f, hw, halo);
                    AvStrokes.DashedRing(buf, cx, cy, 8.5f * px, 8, 0.6f, w, color);
                    break;
            }

            if (zone.CandidateOwner != zone.Owner && zone.CaptureHoldSeconds > 0f)
            {
                Rgba contestColor = SideColor(zone.CandidateOwner, localSide).WithAlpha(0.92f);
                float rContest = (zone.Kind == WarZoneKind.Airbase ? 14.5f : 11.5f) * px;
                AvStrokes.DashedRing(buf, cx, cy, rContest, 10, 0.55f, 1.5f * px, contestColor);
            }
        }
    }

    private static void DrawSquare(AvQuadBuffer buf, float cx, float cy, float half, float width, Rgba color)
    {
        float x0 = cx - half, x1 = cx + half;
        float y0 = cy - half, y1 = cy + half;
        AvStrokes.Line(buf, x0, y0, x1, y0, width, color);
        AvStrokes.Line(buf, x1, y0, x1, y1, width, color);
        AvStrokes.Line(buf, x1, y1, x0, y1, width, color);
        AvStrokes.Line(buf, x0, y1, x0, y0, width, color);
    }

    private static void DrawCappedDash(
        AvQuadBuffer buf,
        float ax,
        float ay,
        float bx,
        float by,
        float dash,
        float gap,
        float width,
        Rgba color)
    {
        float dx = bx - ax;
        float dy = by - ay;
        float len = Mathf.Sqrt(dx * dx + dy * dy);
        if (len < 1e-4f) return;

        float step = dash + gap;
        if (len / step > 48f)
        {
            float scale = (len / 48f) / step;
            dash *= scale;
            gap *= scale;
        }
        AvStrokes.DashedLine(buf, ax, ay, bx, by, dash, gap, width, color);
    }

    private static bool TryProject(bool projected, float factor, float wx, float wz, out float lx, out float ly)
    {
        if (projected)
            return CommandOverlayState.MapProjection.TryProject(wx, wz, out lx, out ly);

        lx = wx * factor;
        ly = wz * factor;
        return true;
    }

    private static byte ResolveLocalSide(FactionHQ hq)
    {
        if (hq == null) return 0;
        int pf = PortraitFactions.Of(hq);
        if (pf == 0) return 1;
        if (pf == 1) return 2;
        return 0;
    }

    private static Rgba SideColor(byte side, byte localSide)
    {
        if (side == 0) return NeutralColor;
        if (localSide != 0)
        {
            if (side == localSide) return FriendlyColor;
            if (side <= 2) return HostileColor;
            return side == 3 ? ExtraFactionColor : ExtraFactionAltColor;
        }

        return side switch
        {
            1 => FriendlyColor,
            2 => HostileColor,
            3 => ExtraFactionColor,
            _ => ExtraFactionAltColor,
        };
    }

    private static Rgba MixRgb(Rgba a, Rgba b, float t) =>
        new Rgba(
            a.R + (b.R - a.R) * t,
            a.G + (b.G - a.G) * t,
            a.B + (b.B - a.B) * t,
            a.A + (b.A - a.A) * t);
}
