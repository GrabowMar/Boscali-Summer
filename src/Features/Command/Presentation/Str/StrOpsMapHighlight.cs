using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.Str;

internal sealed class StrOpsMapHighlight
{
    private const int QuadCapacity = 384;

    private RectTransform mapRoot;
    private AvVector vector;
    private bool wasShown;
    private int lastZoneId;
    private bool lastHasAction;
    private WarOpsFamily lastFamily;
    private float lastRangeM;
    private bool lastProjected;
    private int lastProjectionRev = -1;
    private float lastFactor = -1f;
    private float lastScale = -1f;

    public void Sync(bool show, in WarZoneView zone, bool hasStagedAction, WarOpsFamily family = WarOpsFamily.Fires, float rangeM = 0f, byte side = 0)
    {
        if (!show || zone.Id == 0 || Application.isBatchMode)
        {
            Hide();
            return;
        }

        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null || map.mapImage == null || !DynamicMap.mapMaximized)
        {
            Hide();
            return;
        }

        if (mapRoot == null && !EnsureLayer(map))
            return;

        if (!mapRoot.gameObject.activeSelf)
            mapRoot.gameObject.SetActive(true);

        if (mapRoot.parent != map.mapImage.transform)
            AttachToMapImage(map.mapImage.transform);

        bool projected = CommandOverlayState.MapProjection.IsActive;
        int projRev = projected ? CommandOverlayState.MapProjection.Revision : 0;
        float factor = map.mapDisplayFactor;
        float screenScale = Mathf.Abs(mapRoot.lossyScale.x);

        if (!float.IsFinite(screenScale) || screenScale < 0.001f ||
            (!projected && (!float.IsFinite(factor) || factor <= 1e-6f)))
        {
            Hide();
            return;
        }

        bool scaleChanged = lastScale < 0f ||
            Mathf.Abs(screenScale - lastScale) > Mathf.Max(0.0005f, lastScale * 0.01f);
        bool factorChanged = !Mathf.Approximately(factor, lastFactor);

        bool dirty = !wasShown ||
                     zone.Id != lastZoneId ||
                     hasStagedAction != lastHasAction ||
                     (hasStagedAction && (family != lastFamily || !Mathf.Approximately(rangeM, lastRangeM))) ||
                     projected != lastProjected ||
                     projRev != lastProjectionRev ||
                     scaleChanged ||
                     factorChanged;

        if (!dirty) return;

        wasShown = true;
        lastZoneId = zone.Id;
        lastHasAction = hasStagedAction;
        lastFamily = family;
        lastRangeM = rangeM;
        lastProjected = projected;
        lastProjectionRev = projRev;
        lastFactor = factor;
        lastScale = screenScale;

        Rebuild(in zone, hasStagedAction, family, rangeM, side, projected, factor, 1f / screenScale);
    }

    public void Hide()
    {
        wasShown = false;
        lastZoneId = 0;
        if (mapRoot != null && mapRoot.gameObject.activeSelf)
            mapRoot.gameObject.SetActive(false);
    }

    public void Dispose()
    {
        if (mapRoot != null)
            Object.Destroy(mapRoot.gameObject);
        mapRoot = null;
        vector = null;
        wasShown = false;
        lastZoneId = 0;
        lastHasAction = false;
        lastProjected = false;
        lastProjectionRev = -1;
        lastFactor = -1f;
        lastScale = -1f;
    }

    private bool EnsureLayer(DynamicMap map)
    {
        if (map == null || map.mapImage == null) return false;
        var rootGo = new GameObject("Boscali Str Ops Highlight", typeof(RectTransform));
        mapRoot = (RectTransform)rootGo.transform;
        AttachToMapImage(map.mapImage.transform);
        AvLay.Nest(mapRoot, false);

        CanvasGroup group = rootGo.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;

        vector = AvVector.Create(mapRoot, "OpsTargetInk", QuadCapacity);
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

    private static void Rebuild(
        AvQuadBuffer buf,
        in WarZoneView zone,
        bool hasStagedAction,
        WarOpsFamily family,
        float rangeM,
        byte side,
        bool projected,
        float factor,
        float px)
    {
        if (!TryProject(projected, factor, zone.X, zone.Z, out float cx, out float cy))
            return;

        Rgba accent = AvStyleHost.FuiColor("select", AvTheme.Accent).ToRgba();
        float rOuter = 19f * px;
        AvStrokes.DashedRing(buf, cx, cy, rOuter, 12, 0.58f, 2.0f * px, accent);

        if (hasStagedAction)
        {
            AvStrokes.Ring(buf, cx, cy, 14.5f * px, 16, 1.4f * px, accent.WithAlpha(0.75f));
            DrawSiteRangeAndSightline(buf, in zone, cx, cy, family, rangeM, side, projected, factor, px, accent);
        }

        float t0 = 15.5f * px;
        float t1 = 22.5f * px;
        float w = 1.6f * px;
        AvStrokes.Line(buf, cx - t1, cy, cx - t0, cy, w, accent);
        AvStrokes.Line(buf, cx + t0, cy, cx + t1, cy, w, accent);
        AvStrokes.Line(buf, cx, cy - t1, cx, cy - t0, w, accent);
        AvStrokes.Line(buf, cx, cy + t0, cx, cy + t1, w, accent);
    }

    private void Rebuild(
        in WarZoneView zone,
        bool hasStagedAction,
        WarOpsFamily family,
        float rangeM,
        byte side,
        bool projected,
        float factor,
        float px)
    {
        if (vector == null) return;
        AvQuadBuffer buf = vector.Buffer;
        buf.Clear();
        Rebuild(buf, in zone, hasStagedAction, family, rangeM, side, projected, factor, px);
        vector.Commit();
    }

    private static void DrawSiteRangeAndSightline(
        AvQuadBuffer buf,
        in WarZoneView zone,
        float tx,
        float ty,
        WarOpsFamily family,
        float rangeM,
        byte side,
        bool projected,
        float factor,
        float px,
        Rgba accent)
    {
        if (side == 0) return;
        IReadOnlyList<WarOpsSiteView> sites = WarState.OpsSites;
        int bestIdx = -1;
        float bestD2 = float.MaxValue;
        for (int i = 0; i < sites.Count; i++)
        {
            WarOpsSiteView s = sites[i];
            if (!s.Alive || s.Side != side || s.Family != family) continue;
            float dx = s.X - zone.X, dz = s.Z - zone.Z;
            float d2 = dx * dx + dz * dz;
            if (d2 < bestD2) { bestD2 = d2; bestIdx = i; }
        }
        if (bestIdx < 0) return;

        WarOpsSiteView src = sites[bestIdx];
        if (!TryProject(projected, factor, src.X, src.Z, out float sx, out float sy)) return;

        AvStrokes.DashedLine(buf, sx, sy, tx, ty, 6f * px, 4f * px, 1.4f * px, accent.WithAlpha(0.68f));
        AvStrokes.Ring(buf, sx, sy, 9f * px, 12, 1.5f * px, accent);

        if (rangeM > 1000f && rangeM < 150000f && TryProject(projected, factor, src.X + rangeM, src.Z, out float rx, out float ry))
        {
            float rad = Mathf.Max(16f * px, Mathf.Sqrt((rx - sx) * (rx - sx) + (ry - sy) * (ry - sy)));
            AvStrokes.DashedRing(buf, sx, sy, rad, 36, 0.55f, 1.4f * px, accent.WithAlpha(0.62f));
        }
    }

    private static bool TryProject(bool projected, float factor, float wx, float wz, out float lx, out float ly)
    {
        if (projected) return CommandOverlayState.MapProjection.TryProject(wx, wz, out lx, out ly);
        lx = wx * factor;
        ly = wz * factor;
        return true;
    }
}
