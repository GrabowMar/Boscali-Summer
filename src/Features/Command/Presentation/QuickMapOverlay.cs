using System;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation;

internal sealed class QuickMapOverlay
{
    private const int VectorCapacity = 600;
    private const int MaxRings = 3;
    private const float Margin = 2f;
    private const float TelemetryInterval = 0.1f;

    internal readonly struct Navigation
    {
        public readonly float ViewHeading, HalfFov;
        public readonly string Fix;
        public readonly Vector2 Offset;

        public Navigation(float viewHeading, float halfFov, string fix, Vector2 offset)
        {
            ViewHeading = viewHeading;
            HalfFov = halfFov;
            Fix = fix;
            Offset = offset;
        }
    }

    private RectTransform root;
    private CanvasGroup group;
    private AvVector chromeVector;
    private AvVector ringsVector;
    private AvVector navigationVector;
    private TMP_Text fixLabel;
    private TMP_Text topLeft, topRight, bottomLeft, bottomRight, northLabel;
    private readonly TMP_Text[] ringLabels = new TMP_Text[MaxRings];

    private float lastSide = -1f, lastRingPx = -1f, lastTurnDeg = float.NaN, lastHdgDeg = float.NaN;
    private int lastRings = -1, lastInkArgb;
    private bool lastNorthUp, lastImperial;
    private float nextTelemetryUpdate, lastTelemetryScale;
    private string lastTopLeft = "", lastTopRight = "", lastBottomLeft = "", lastBottomRight = "";

    internal RectTransform Layer => root;
    public float LastRingStepMetres { get; private set; }
    public string LastNearestBase { get; private set; } = "";
    public string LastGrid { get; private set; } = "";

    public bool Ensure(RectTransform mapRoot)
    {
        if (root != null)
        {
            if (root.parent != mapRoot) root.SetParent(mapRoot, false);
            return true;
        }
        if (mapRoot == null) return false;
        Destroy();

        if (!VanillaHudStyle.TryHudFont(out TMP_FontAsset font, out Material mat))
        {
            font = LeftHudStack.Font != null ? LeftHudStack.Font : TMP_Settings.defaultFontAsset;
            mat = font != null ? VanillaHudStyle.Glow(font.material) : null;
        }

        var go = new GameObject("BoscaliQuickMapOverlay", typeof(RectTransform), typeof(CanvasGroup));
        root = (RectTransform)go.transform;
        root.SetParent(mapRoot, false);
        Stretch(root);
        AvLay.Nest(root, false);
        group = go.GetComponent<CanvasGroup>();
        group.ignoreParentGroups = true;
        group.interactable = group.blocksRaycasts = false;
        group.alpha = 0f;

        var maskGo = new GameObject("RingsMask", typeof(RectTransform), typeof(RectMask2D));
        var maskRect = (RectTransform)maskGo.transform;
        maskRect.SetParent(root, false);
        Stretch(maskRect);

        RectTransform ringsCenter = CenterOrigin(maskRect, "RingsCenter");
        ringsVector = AvVector.Create(ringsCenter, "Rings", VectorCapacity, HudGlow.Stroke, HudGlow.Alpha);
        navigationVector = AvVector.Create(ringsCenter, "Navigation", 36, HudGlow.Stroke, HudGlow.Alpha);

        RectTransform chromeCenter = CenterOrigin(root, "ChromeCenter");
        chromeVector = AvVector.Create(chromeCenter, "Chrome", 240, HudGlow.Stroke, HudGlow.Alpha);

        topLeft = MakeText(root, "TopLeft", font, mat, TextAlignmentOptions.TopLeft, HudType.Label, bold: true);
        PlaceEdgeLabel(topLeft.rectTransform, 0f, 1f, new Vector2(0f, 1f), new Vector2(24f, -6f), new Vector2(360f, 18f));

        topRight = MakeText(root, "TopRight", font, mat, TextAlignmentOptions.TopRight, HudType.Label, bold: true);
        PlaceEdgeLabel(topRight.rectTransform, 1f, 1f, new Vector2(1f, 1f), new Vector2(-24f, -6f), new Vector2(220f, 18f));

        bottomLeft = MakeText(root, "BottomLeft", font, mat, TextAlignmentOptions.BottomLeft, HudType.Label, bold: true);
        PlaceEdgeLabel(bottomLeft.rectTransform, 0f, 0f, new Vector2(0f, 0f), new Vector2(24f, 6f), new Vector2(420f, 18f));

        bottomRight = MakeText(root, "BottomRight", font, mat, TextAlignmentOptions.BottomRight, HudType.Label, bold: false);
        PlaceEdgeLabel(bottomRight.rectTransform, 1f, 0f, new Vector2(1f, 0f), new Vector2(-24f, 6f), new Vector2(220f, 18f));

        northLabel = MakeText(root, "North", font, mat, TextAlignmentOptions.Center, HudType.Body, bold: true);
        Anchor(northLabel.rectTransform, 0.5f, 0.5f, Vector2.zero, new Vector2(24f, 20f));
        northLabel.text = "N";

        for (int i = 0; i < MaxRings; i++)
        {
            ringLabels[i] = MakeText(root, "Ring" + i, font, mat, TextAlignmentOptions.BottomLeft, HudType.Label, bold: false);
            Anchor(ringLabels[i].rectTransform, 0.5f, 0.5f, Vector2.zero, new Vector2(72f, 18f));
            ringLabels[i].gameObject.SetActive(false);
        }

        fixLabel = MakeText(root, "NavigationFix", font, mat, TextAlignmentOptions.Center, HudType.Label, bold: true);
        Anchor(fixLabel.rectTransform, .5f, .5f, Vector2.zero, new Vector2(44f, 18f));
        fixLabel.gameObject.SetActive(false);

        go.SetActive(false);
        return true;
    }

    public void Present(RectTransform mapRoot, float alpha, float sidePx, float appliedScale, float displayFactor,
        bool northUp, bool imperial, float headingDeg, string grid, string nearestBase, float baseDistM, int baseBearingDeg,
        in Navigation navigation)
    {
        if (alpha <= 0.01f) { Hide(); return; }
        if (!Ensure(mapRoot)) return;
        if (!root.gameObject.activeSelf) root.gameObject.SetActive(true);
        if (root.GetSiblingIndex() != mapRoot.childCount - 1) root.SetAsLastSibling();
        float nextAlpha = Mathf.Clamp01(alpha);
        if (!Mathf.Approximately(group.alpha, nextAlpha)) group.alpha = nextAlpha;

        Color ink = VanillaHudStyle.Ink;
        Color inkHi = VanillaHudStyle.InkHi;
        Color inkDim = VanillaHudStyle.InkDim;

        float ringStepM = QuickMapMath.RingStepMetres(sidePx, displayFactor, appliedScale, northUp, imperial, out int ringCount, out float pxPerRing);
        grid = grid ?? "";
        nearestBase = nearestBase ?? "";
        bool ringLabelsDirty = ringStepM != LastRingStepMetres || imperial != lastImperial;
        bool telemetryDirty = ringLabelsDirty || northUp != lastNorthUp || appliedScale != lastTelemetryScale
            || grid != LastGrid || nearestBase != LastNearestBase;
        LastRingStepMetres = ringStepM;
        LastGrid = grid;
        LastNearestBase = nearestBase;

        Color32 ink32 = ink;
        int inkArgb = (ink32.a << 24) | (ink32.r << 16) | (ink32.g << 8) | ink32.b;

        float turnDeg = northUp ? 0f : headingDeg;
        bool layoutDirty = Mathf.Abs(sidePx - lastSide) > 0.5f
            || Mathf.Abs(pxPerRing - lastRingPx) > 0.5f
            || ringCount != lastRings
            || northUp != lastNorthUp
            || inkArgb != lastInkArgb;
        bool meshDirty = layoutDirty
            || float.IsNaN(lastTurnDeg) || Mathf.Abs(Mathf.DeltaAngle(turnDeg, lastTurnDeg)) > 0.25f
            || (northUp && (float.IsNaN(lastHdgDeg) || Mathf.Abs(Mathf.DeltaAngle(headingDeg, lastHdgDeg)) > 0.4f));

        if (meshDirty)
        {
            lastSide = sidePx;
            lastRingPx = pxPerRing;
            lastRings = ringCount;
            lastNorthUp = northUp;
            lastTurnDeg = turnDeg;
            lastHdgDeg = headingDeg;
            lastInkArgb = inkArgb;
            PaintVectors(sidePx, pxPerRing, ringCount, northUp, turnDeg, headingDeg, ink, inkHi);
        }
        if (layoutDirty || ringLabelsDirty)
        {
            lastImperial = imperial;
            PlaceLabels(sidePx, pxPerRing, ringCount, northUp, ringStepM, imperial, inkHi, ink);
        }
        PaintNavigation(navigation, sidePx, displayFactor * appliedScale, northUp, turnDeg, ink, inkHi);

        float now = Time.unscaledTime;
        if (telemetryDirty || now >= nextTelemetryUpdate)
        {
            nextTelemetryUpdate = now + TelemetryInterval;
            lastTelemetryScale = appliedScale;
            UpdateTelemetry(northUp, ringStepM, imperial, appliedScale, headingDeg, grid, nearestBase, baseDistM, baseBearingDeg, ink, inkHi, inkDim);
        }
    }

    // The pilot's heading stays on the long lubber line. The short sector independently
    // follows the camera, so looking to either side does not rotate the flight reference.
    private void PaintNavigation(in Navigation nav, float side, float scale, bool northUp, float turn, Color ink, Color hi)
    {
        AvQuadBuffer b = navigationVector.Buffer;
        b.Clear();
        float ownY = northUp ? 0f : -side * QuickMapMath.DecenterShare;
        if (nav.HalfFov > 0f && nav.HalfFov < 90f && side >= 240f)
        {
            float radius = Mathf.Min(side * .10f, 76f);
            float axis = 90f + turn - nav.ViewHeading;
            Rgba mid = ink.ToRgba().WithAlpha(HudInk.LineMid);
            AvStrokes.Arc(b, 0f, ownY, radius, axis - nav.HalfFov, axis + nav.HalfFov, 18, HudStroke.Hairline, mid);
            for (int i = -1; i <= 1; i++)
            {
                float ray = (axis + i * nav.HalfFov) * Mathf.Deg2Rad;
                float dx = Mathf.Cos(ray), dy = Mathf.Sin(ray);
                float start = i == 0 ? radius - 4f : 14f;
                float end = i == 0 ? radius + 4f : radius;
                AvStrokes.Line(b, dx * start, ownY + dy * start, dx * end, ownY + dy * end,
                    i == 0 ? HudStroke.Heavy : HudStroke.Hairline, i == 0 ? hi.ToRgba() : mid);
            }
        }

        // In-frame airfields already have their own icon. Only a departing field needs a cue.
        bool visible = false;
        if (nav.Fix != null && QuickMapMath.TryNavigationCue(side, scale, northUp, turn, nav.Offset.x, nav.Offset.y,
                out float x, out float y, out bool pinned) && (pinned || nav.Fix != "RTB"))
        {
            visible = true;
            if (pinned)
            {
                float bearing = Mathf.Atan2(y - ownY, x) * Mathf.Rad2Deg;
                AvStrokes.Chevron(b, x, y, 11f, bearing, HudStroke.Heavy, hi.ToRgba());
            }
            else AvStrokes.Diamond(b, x, y, 7f, HudStroke.Standard, hi.ToRgba());

            float labelX = Mathf.Clamp(x, 70f - side * .5f, side * .5f - 70f);
            float labelY = y + (y < ownY ? -18f : 18f);
            if (Mathf.Abs(labelY) > side * .5f - 54f || RingOverlap(labelX, labelY))
                labelY = 2f * y - labelY;
            Vector2 at = new Vector2(labelX, labelY);
            if (fixLabel.rectTransform.anchoredPosition != at) fixLabel.rectTransform.anchoredPosition = at;
            if (fixLabel.color != hi) fixLabel.color = hi;
            if (fixLabel.text != nav.Fix) fixLabel.text = nav.Fix;
        }
        if (visible != fixLabel.gameObject.activeSelf) fixLabel.gameObject.SetActive(visible);
        navigationVector.Commit();
    }

    private bool RingOverlap(float x, float y)
    {
        for (int i = 0; i < ringLabels.Length; i++)
        {
            TMP_Text label = ringLabels[i];
            if (!label.gameObject.activeSelf) continue;
            Vector2 p = label.rectTransform.anchoredPosition;
            if (Mathf.Abs(p.y - y) < 18f && Mathf.Abs(p.x - x) < 58f) return true;
        }
        return false;
    }

    private void PaintVectors(float sidePx, float pxPerRing, int ringCount, bool northUp, float turnDeg, float headingDeg, Color ink, Color inkHi)
    {
        float half = sidePx * 0.5f - Margin;
        float ownY = northUp ? 0f : -sidePx * QuickMapMath.DecenterShare;
        Rgba baseInk = ink.ToRgba();
        Rgba hi = inkHi.ToRgba();
        Rgba low = baseInk.WithAlpha(HudInk.LineLow);
        Rgba mid = baseInk.WithAlpha(HudInk.LineMid);
        Rgba full = baseInk.WithAlpha(HudInk.LineFull);

        AvQuadBuffer cb = chromeVector.Buffer;
        cb.Clear();

        float x0 = -half, y0 = -half, w = half * 2f, h = half * 2f;
        AvStrokes.Line(cb, x0, y0, x0 + w, y0, HudStroke.Hairline, low);
        AvStrokes.Line(cb, x0, y0 + h, x0 + w, y0 + h, HudStroke.Hairline, low);
        AvStrokes.Line(cb, x0, y0, x0, y0 + h, HudStroke.Hairline, low);
        AvStrokes.Line(cb, x0 + w, y0, x0 + w, y0 + h, HudStroke.Hairline, low);
        AvStrokes.Bracket(cb, x0, y0, w, h, 18f, HudStroke.Standard, full);

        QuickMapMath.NorthEdgePoint(half, turnDeg, 36f, out float ex, out float ey, out float inX, out float inY, out float lblX, out float lblY);
        AvStrokes.Line(cb, ex, ey, inX, inY, HudStroke.Standard, hi);
        northLabel.rectTransform.anchoredPosition = new Vector2(lblX, lblY);

        AvQuadBuffer rb = ringsVector.Buffer;
        rb.Clear();

        AvStrokes.Ring(rb, 0f, ownY, 10f, 20, HudStroke.Standard, mid);
        float fwdRad = (northUp ? headingDeg : 0f) * Mathf.Deg2Rad;
        float fx = Mathf.Sin(fwdRad), fy = Mathf.Cos(fwdRad);
        float rx = fy, ry = -fx;

        // Ownship tactical delta cross at (0, ownY)
        AvStrokes.Line(rb, fx * 6.5f, ownY + fy * 6.5f, -fx * 4.5f + rx * 4.5f, ownY - fy * 4.5f + ry * 4.5f, HudStroke.Standard, hi);
        AvStrokes.Line(rb, fx * 6.5f, ownY + fy * 6.5f, -fx * 4.5f - rx * 4.5f, ownY - fy * 4.5f - ry * 4.5f, HudStroke.Standard, hi);
        AvStrokes.Line(rb, -rx * 4f, ownY - ry * 4f, rx * 4f, ownY + ry * 4f, HudStroke.Hairline, mid);
        AvStrokes.Line(rb, -fx * 5f, ownY - fy * 5f, fx * 8f, ownY + fy * 8f, HudStroke.Hairline, mid);

        AvStrokes.Line(rb, fx * 12f, ownY + fy * 12f, fx * sidePx, ownY + fy * sidePx, HudStroke.Hairline, low);

        for (int i = 1; i <= ringCount; i++)
        {
            float r = pxPerRing * i;
            int segs = Mathf.Clamp((int)(r * 0.25f), 28, 72);
            AvStrokes.DashedRing(rb, 0f, ownY, r, segs, 0.52f, HudStroke.Hairline, low);
        }

        // Mid-range tick pips along the heading lubber line
        if (ringCount > 0 && pxPerRing > 0f)
        {
            for (int i = 0; i < ringCount; i++)
            {
                float midR = pxPerRing * (i + 0.5f);
                if (midR < 14f) continue;
                float cx = fx * midR;
                float cy = ownY + fy * midR;
                AvStrokes.Line(rb, cx - rx * 3.5f, cy - ry * 3.5f, cx + rx * 3.5f, cy + ry * 3.5f, HudStroke.Hairline, mid);
            }

            // 30-degree azimuth ticks around the outer range ring
            float outerR = pxPerRing * ringCount;
            for (int deg = 0; deg < 360; deg += 30)
            {
                float azRad = (deg - turnDeg) * Mathf.Deg2Rad;
                float ax = Mathf.Sin(azRad), ay = Mathf.Cos(azRad);
                bool cardinal = deg % 90 == 0;
                float tickLen = cardinal ? 6f : 3.5f;
                AvStrokes.Line(rb, ax * (outerR - tickLen), ownY + ay * (outerR - tickLen),
                    ax * outerR, ownY + ay * outerR, cardinal ? HudStroke.Standard : HudStroke.Hairline, cardinal ? hi : mid);
            }
        }

        chromeVector.Commit();
        ringsVector.Commit();
    }

    private void PlaceLabels(float sidePx, float pxPerRing, int ringCount, bool northUp, float ringStepM, bool imperial, Color inkHi, Color inkDim)
    {
        float half = sidePx * 0.5f - Margin;
        float ownY = northUp ? 0f : -sidePx * QuickMapMath.DecenterShare;
        if (northLabel.color != inkHi) northLabel.color = inkHi;

        const float cos45 = 0.70710678f;
        float stepUnit = imperial ? ringStepM / 1852f : ringStepM / 1000f;
        string suffix = imperial ? " NM" : " KM";
        for (int i = 0; i < MaxRings; i++)
        {
            TMP_Text lbl = ringLabels[i];
            if (i >= ringCount || pxPerRing <= 0f)
            {
                if (lbl.gameObject.activeSelf) lbl.gameObject.SetActive(false);
                continue;
            }
            float r = pxPerRing * (i + 1);
            float lx = r * cos45 + 3f;
            float ly = ownY + r * cos45 + 2f;
            bool inside = lx > -half + 32f && lx < half - 54f && ly > -half + 26f && ly < half - 28f;
            if (!inside)
            {
                if (lbl.gameObject.activeSelf) lbl.gameObject.SetActive(false);
                continue;
            }
            if (!lbl.gameObject.activeSelf) lbl.gameObject.SetActive(true);
            Vector2 labelPos = new Vector2(lx, ly);
            if (lbl.rectTransform.anchoredPosition != labelPos) lbl.rectTransform.anchoredPosition = labelPos;
            if (lbl.color != inkDim) lbl.color = inkDim;
            float val = stepUnit * (i + 1);
            string text = (Mathf.Round(val)).ToString(CultureInfo.InvariantCulture) + (i == ringCount - 1 ? suffix : "");
            if (lbl.text != text) lbl.text = text;
        }
    }

    private void UpdateTelemetry(bool northUp, float ringStepM, bool imperial, float appliedScale, float headingDeg,
        string grid, string nearestBase, float baseDistM, int baseBearingDeg, Color ink, Color inkHi, Color inkDim)
    {
        string mode = northUp ? "NORTH UP" : "HDG UP";
        string stepText = QuickMapMath.FormatRingStep(ringStepM, imperial);
        string tl = string.IsNullOrEmpty(stepText)
            ? "QUICK MAP  ·  " + mode
            : "QUICK MAP  ·  " + mode + "  ·  " + stepText + "/RING";
        if (!string.Equals(tl, lastTopLeft, StringComparison.Ordinal)) { lastTopLeft = tl; topLeft.text = tl; }
        if (topLeft.color != inkHi) topLeft.color = inkHi;

        string zoomText = QuickMapMath.FormatZoom(appliedScale);
        string tr = string.IsNullOrEmpty(grid) ? zoomText : grid + "  ·  " + zoomText;
        if (!string.Equals(tr, lastTopRight, StringComparison.Ordinal)) { lastTopRight = tr; topRight.text = tr; }
        if (topRight.color != ink) topRight.color = ink;

        int hdg = (((Mathf.RoundToInt(headingDeg) % 360) + 360) % 360);
        string hdgStr = "HDG " + hdg.ToString("000", CultureInfo.InvariantCulture) + "°";
        string bl = string.IsNullOrEmpty(nearestBase)
            ? hdgStr
            : hdgStr + "  ·  RTB " + nearestBase.ToUpperInvariant() + " " + QuickMapMath.FormatRange(baseDistM, imperial) + " " + baseBearingDeg.ToString("000", CultureInfo.InvariantCulture) + "°";
        if (!string.Equals(bl, lastBottomLeft, StringComparison.Ordinal)) { lastBottomLeft = bl; bottomLeft.text = bl; }
        if (bottomLeft.color != ink) bottomLeft.color = ink;

        const string br = "± ZOOM  ·  N NORTH";
        if (!string.Equals(br, lastBottomRight, StringComparison.Ordinal)) { lastBottomRight = br; bottomRight.text = br; }
        if (bottomRight.color != inkDim) bottomRight.color = inkDim;
    }

    public void Hide()
    {
        nextTelemetryUpdate = 0f;
        if (group != null && group.alpha != 0f) group.alpha = 0f;
        if (root != null && root.gameObject.activeSelf) root.gameObject.SetActive(false);
    }

    public void Destroy()
    {
        if (root != null) UnityEngine.Object.Destroy(root.gameObject);
        root = null;
        group = null;
        chromeVector = null;
        ringsVector = null;
        navigationVector = null;
        fixLabel = null;
        topLeft = topRight = bottomLeft = bottomRight = northLabel = null;
        for (int i = 0; i < ringLabels.Length; i++) ringLabels[i] = null;
        lastSide = lastRingPx = -1f;
        lastTurnDeg = lastHdgDeg = float.NaN;
        lastRings = -1;
        lastInkArgb = 0;
        nextTelemetryUpdate = lastTelemetryScale = 0f;
        lastTopLeft = lastTopRight = lastBottomLeft = lastBottomRight = "";
        LastRingStepMetres = 0f;
        LastNearestBase = "";
        LastGrid = "";
    }

    private static TMP_Text MakeText(Transform parent, string name, TMP_FontAsset font, Material mat, TextAlignmentOptions align, float size, bool bold)
    {
        TextMeshProUGUI t = HudText.Make(parent, name, font, mat, align, size);
        t.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
        t.characterSpacing = HudType.Tracking(HudType.StepOf(size));
        return t;
    }

    private static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = rt.offsetMax = Vector2.zero;
    }

    private static RectTransform CenterOrigin(Transform parent, string name)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = Vector2.zero;
        rt.sizeDelta = Vector2.zero;
        return rt;
    }

    private static void PlaceEdgeLabel(RectTransform rt, float ax, float ay, Vector2 pivot, Vector2 pos, Vector2 size)
    {
        rt.anchorMin = rt.anchorMax = new Vector2(ax, ay);
        rt.pivot = pivot;
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
    }

    private static void Anchor(RectTransform rt, float ax, float ay, Vector2 pos, Vector2 size)
    {
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(ax, ay);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
    }
}
