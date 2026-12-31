using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Patches;

namespace BoscaliSummer.Features.Command.Presentation;

// Top-right VIEW smoked-glass toolbar (+ ? mouse/key popover), bottom-right LEGEND · SCALE pill,
// and compact cursor telemetry strip perched above the legend pill.
internal static class ReliefMapHud
{
    private const float Inset = 12f;
    private const float ViewH = 34f;
    private const float LegendH = 40f;
    private const float TelemetryH = 26f;
    private const float TelemetryMinW = 420f;
    private const float BtnH = 24f;
    private const float ModeBtnW = 38f;
    private const float IconBtnW = 26f;
    private const float IconGap = 3f;
    private const float ZoomWellW = 38f;
    private const float TiltW = 28f;
    private const float TiltLiveW = 76f;
    private const float FollowW = 28f;
    private const float HelpW = 28f;
    private const float LegendShapesW = 92f;
    private const float LegendScaleX = 104f;
    private const float PopoverW = 376f;
    private const float PopoverH = 92f;

    private static readonly float[] NiceKm = { 0.5f, 1f, 2f, 5f, 10f, 20f, 25f, 50f, 100f };
    private static readonly char[] GridSeparators = { ' ', '\n', '\r', '\t' };
    private static readonly char[] telBuf = new char[160];

    private static RectTransform overlay, viewRoot, legendRoot, telemetryRoot, helpPopover;
    private static AvFrame viewFrame, legendFrame, telemetryFrame, helpFrame;
    private static AvControl modeBtn, northBtn, topBtn, fitBtn, zoomOutBtn, zoomInBtn, tiltBtn, followBtn, helpBtn;
    private static Image sep0, sep1, sep2, legendSep;
    private static TMP_Text needle, zoomLabel, tiltPitchLabel;
    private static float tiltStartX;

    private static AvVector compassVector, topVector, tiltVector, legendVector, scaleVector;
    private static TMP_Text scaleLabel, telemetryLabel;
    private static TMP_Text helpHeader;
    private static readonly TMP_Text[] helpKeys = new TMP_Text[8];
    private static readonly TMP_Text[] helpDescs = new TMP_Text[8];
    private static readonly AvFrame[] helpKeyBoxes = new AvFrame[8];

    private static float lastBarPx = -1f, lastScaleKm = -1f, nextRead;
    private static string lastDistText = "5 km", lastScaleGrid = "";
    private static ulong lastTelHash;
    private static int lastTheme = -1, lastRev = -1, lastZoom10 = -1, lastZoomLabel10 = -1, lastPitchDeg = -1, lastTiltLabelDeg = -1;
    private static bool lastDrawing, lastLayoutDrawing, lastTopDown, lastFollow, lastOwnAlive, lastTiltedLayout, lastTiltedLabel, helpOpen;
    private static bool follow2D;
    private static float lastFollow2DZoom = -1f;
    private static Vector2 lastFollow2DOffset;
    private static Rect lastMapArea;

    // Cached grid & telemetry quantization keys to avoid per-tick string allocations when idle.
    private static bool hasCachedGrid;
    private static bool lastGridFromCursor;
    private static float lastGridX, lastGridZ;
    private static string cachedGridCode = "--";
    private static int lastTelQx = int.MinValue, lastTelQz = int.MinValue, lastTelQe = int.MinValue, lastTelQs = int.MinValue;
    private static int lastTelLegKind = -1, lastTelBrg = -1, lastTelKm10 = -1;
    private static string lastTelGrid = "";

    internal static float ViewWidth => viewRoot != null ? viewRoot.sizeDelta.x : 340f;


    private static float LegendBottom(float width) =>
        width < MfdMapControls.SelectionWidth + (legendRoot == null ? 210f : legendRoot.sizeDelta.x) + 3f * Inset
            ? Inset + 42f : Inset;

    internal static void SyncLayout(Canvas canvas, Rect mapArea)
    {
        if (canvas == null || !DynamicMap.mapMaximized) return;
        var layer = (RectTransform)canvas.transform;
        if (overlay == null || overlay.parent != layer) Build(layer);
        lastMapArea = mapArea;

        AvBind.SiblingLast(overlay);
        PlaceCorners(mapArea);
    }

    internal static void Tick(DynamicMap map)
    {
        if (map == null || !DynamicMap.mapMaximized || map.maximizedMapCanvas == null)
        {
            Hide();
            return;
        }
        var layer = (RectTransform)map.maximizedMapCanvas.transform;
        if (overlay == null || overlay.parent != layer) Build(layer);

        if (lastMapArea.width <= 1f && MfdLayout.TryResolve(map.maximizedMapCanvas, out MfdLayout.Columns cols))
            lastMapArea = cols.Map;

        bool show = MfdMapControls.Shown && lastMapArea.width > 1f;
        SetActiveRegistered(viewRoot, show);
        SetActiveRegistered(legendRoot, show);
        if (!show)
        {
            AvBind.Active(telemetryRoot, false);
            CloseHelp();
            return;
        }

        PlaceCorners(lastMapArea);
        WatchHelpPopover();

        bool restyle = AvStyleHost.FuiGeneration != lastTheme;
        if (restyle)
        {
            lastTheme = AvStyleHost.FuiGeneration;
            Restyle();
        }

        bool drawing = MfdTerrainRelief.IsDrawing;
        Aircraft own = null;
        bool ownAlive = GameManager.GetLocalAircraft(out own) && own != null && !own.disabled;
        if (drawing)
        {
            follow2D = false;
        }
        else if (follow2D)
        {
            if (!ownAlive)
            {
                follow2D = false;
            }
            else
            {
                float curZoom2D = map.GetZoomLevel();
                if (!Mathf.Approximately(curZoom2D, lastFollow2DZoom))
                {
                    Center2DOnAircraft(map, own, curZoom2D);
                }
                else if ((map.positionOffset - lastFollow2DOffset).sqrMagnitude > 4f)
                {
                    follow2D = false;
                }
                else
                {
                    Center2DOnAircraft(map, own, curZoom2D);
                }
            }
        }

        int rev = drawing ? MfdTerrainRelief.ViewRevision : -1;
        bool topDown = !drawing || ReliefNavigator.IsTopDown;
        bool following = drawing ? ReliefNavigator.Following : follow2D;
        float zoom = drawing ? MfdTerrainRelief.Zoom : map.GetZoomLevel();
        int zoom10 = Mathf.RoundToInt(zoom * 10f);
        int pitchDeg = drawing && !topDown ? Mathf.RoundToInt(MfdTerrainRelief.Pitch) : -1;

        if (restyle || rev != lastRev || drawing != lastDrawing || topDown != lastTopDown ||
            following != lastFollow || ownAlive != lastOwnAlive || zoom10 != lastZoom10 || pitchDeg != lastPitchDeg)
        {
            lastRev = rev;
            lastDrawing = drawing;
            lastTopDown = topDown;
            lastFollow = following;
            lastOwnAlive = ownAlive;
            lastZoom10 = zoom10;
            lastPitchDeg = pitchDeg;
            RefreshViewToolbar(drawing, topDown, following, ownAlive, zoom, pitchDeg);
        }

        if (Time.unscaledTime >= nextRead)
        {
            nextRead = Time.unscaledTime + 0.08f;
            RefreshScaleAndTelemetry(map, drawing, ownAlive ? own : null);
        }
    }

    private static void SetActiveRegistered(RectTransform rt, bool active)
    {
        if (rt == null || rt.gameObject.activeSelf == active) return;
        rt.gameObject.SetActive(active);
        if (active) MapUiPointer.Register(rt);
        else MapUiPointer.Unregister(rt);
    }

    private static void PlaceCorners(Rect map)
    {
        if (map.width <= 1f || map.height <= 1f) return;
        float bottom = LegendBottom(map.width);
        float right = map.xMax - Inset;
        if (viewRoot != null)
        {
            FitCorner(viewRoot, map.width);
            PlaceCorner(viewRoot, new Vector2(right, map.y - Inset));
        }
        if (helpPopover != null && helpOpen)
        {
            FitCorner(helpPopover, map.width);
            PlaceCorner(helpPopover, new Vector2(right, map.y - Inset - ViewH - 6f));
        }
        if (legendRoot != null)
            PlaceCorner(legendRoot, new Vector2(right, map.y - map.height + bottom));
        if (telemetryRoot != null && telemetryRoot.gameObject.activeSelf)
        {
            Vector2 size = new Vector2(Mathf.Min(TelemetryMinW, Mathf.Max(1f, map.width - Inset * 2f)), TelemetryH);
            if (telemetryRoot.sizeDelta != size) telemetryRoot.sizeDelta = size;
            PlaceCorner(telemetryRoot, new Vector2(right, map.y - map.height + bottom + LegendH + 6f));
        }
    }

    private static void PlaceCorner(RectTransform panel, Vector2 position)
    {
        if (panel.anchoredPosition != position) panel.anchoredPosition = position;
    }

    private static void FitCorner(RectTransform panel, float mapWidth)
    {
        float factor = Mathf.Clamp01((mapWidth - 2f * Inset) / Mathf.Max(1f, panel.sizeDelta.x));
        Vector3 scale = new Vector3(factor, factor, 1f);
        if (panel.localScale != scale) panel.localScale = scale;
    }

    private static void RefreshViewToolbar(bool drawing, bool topDown, bool following, bool ownAlive, float zoom, int pitchDeg)
    {
        if (modeBtn != null)
        {
            modeBtn.Label = drawing ? MfdStrings.Chrome.Chip3d : MfdStrings.Chrome.Chip2d;
            modeBtn.Latched = drawing;
            AvTip.Set(modeBtn.Rect, drawing ? MfdStrings.Chrome.SwitchTo2dMap : MfdStrings.Chrome.SwitchTo3dRelief);
        }

        float yaw = drawing ? MfdTerrainRelief.Yaw : 0f;
        if (needle != null) needle.rectTransform.localEulerAngles = new Vector3(0f, 0f, yaw);
        if (compassVector != null) compassVector.color = drawing ? Color.white : Color.white.WithAlpha(0.45f);

        northBtn.Interactable = drawing;
        topBtn.Interactable = drawing;
        topBtn.Latched = drawing && topDown;

        bool tilted = drawing && !topDown;
        tiltBtn.Interactable = drawing;
        tiltBtn.Latched = tilted;
        if (tilted != lastTiltedLabel || (tilted && pitchDeg != lastTiltLabelDeg))
        {
            lastTiltedLabel = tilted;
            lastTiltLabelDeg = pitchDeg;
            if (tiltPitchLabel != null)
            {
                tiltPitchLabel.gameObject.SetActive(tilted);
                if (tilted) AvText.Set(tiltPitchLabel, AvNum.Fixed(pitchDeg, 0) + " deg");
            }
            RedrawTiltVector(drawing, tilted);
        }
        RedrawTopVector(drawing, topDown);

        if (tilted != lastTiltedLayout || drawing != lastLayoutDrawing)
        {
            lastTiltedLayout = tilted;
            lastLayoutDrawing = drawing;
            LayoutRightToolbar(drawing, tilted);
        }

        followBtn.Interactable = ownAlive;
        followBtn.Latched = following;

        helpBtn.Latched = helpOpen;
        int zoom10 = Mathf.RoundToInt(zoom * 10f);
        if (zoom10 != lastZoomLabel10)
        {
            lastZoomLabel10 = zoom10;
            AvText.Set(zoomLabel, AvNum.Fixed(zoom, 1) + "x");
        }
    }

    private static void LayoutRightToolbar(bool drawing, bool tilted)
    {
        if (viewRoot == null || modeBtn == null || tiltBtn == null || followBtn == null || helpBtn == null) return;
        float x = 6f;
        float cy = -(ViewH - BtnH) * 0.5f;
        MfdChromeLay.Place(modeBtn.Rect, new Rect(x, cy, ModeBtnW, BtnH));
        x += ModeBtnW + IconGap;

        AvBind.Active(sep0.rectTransform, true);
        MfdChromeLay.Place(sep0.rectTransform, new Rect(x + 1f, -(ViewH - 18f) * 0.5f, 1f, 18f));
        x += 6f;

        // Prune dead 3D-only buttons when in 2D mode.
        AvBind.Active(northBtn.Rect, drawing);
        AvBind.Active(topBtn.Rect, drawing);
        if (drawing)
        {
            MfdChromeLay.Place(northBtn.Rect, new Rect(x, cy, IconBtnW, BtnH));
            x += IconBtnW + IconGap;
            MfdChromeLay.Place(topBtn.Rect, new Rect(x, cy, IconBtnW, BtnH));
            x += IconBtnW + IconGap;
        }
        MfdChromeLay.Place(fitBtn.Rect, new Rect(x, cy, IconBtnW, BtnH));
        x += IconBtnW + IconGap;

        MfdChromeLay.Place(sep1.rectTransform, new Rect(x + 1f, -(ViewH - 18f) * 0.5f, 1f, 18f));
        x += 6f;

        MfdChromeLay.Place(zoomOutBtn.Rect, new Rect(x, cy, IconBtnW, BtnH));
        x += IconBtnW + IconGap;
        MfdChromeLay.Place(zoomLabel.rectTransform, new Rect(x, -(ViewH - 22f) * 0.5f, ZoomWellW, 22f));
        x += ZoomWellW + IconGap;
        MfdChromeLay.Place(zoomInBtn.Rect, new Rect(x, cy, IconBtnW, BtnH));
        x += IconBtnW + IconGap;

        MfdChromeLay.Place(sep2.rectTransform, new Rect(x + 1f, -(ViewH - 18f) * 0.5f, 1f, 18f));
        x += 6f;

        tiltStartX = x;
        AvBind.Active(tiltBtn.Rect, drawing);
        if (drawing)
        {
            float tw = tilted ? TiltLiveW : TiltW;
            MfdChromeLay.Place(tiltBtn.Rect, new Rect(x, cy, tw, BtnH));
            x += tw + IconGap;
        }
        MfdChromeLay.Place(followBtn.Rect, new Rect(x, cy, FollowW, BtnH));
        x += FollowW + IconGap;
        MfdChromeLay.Place(helpBtn.Rect, new Rect(x, cy, HelpW, BtnH));
        x += HelpW + 6f;
        viewRoot.sizeDelta = new Vector2(x, ViewH);
    }

    private static void RefreshScaleAndTelemetry(DynamicMap map, bool drawing, Aircraft own)
    {
        if (map.mapBackground == null) return;

        bool hasCursor = false;
        GlobalPosition cursorPos = default;
        float cursorElev = 0f;
        bool hasElev = false;

        if (!MapUiPointer.OverControls())
        {
            if (drawing)
            {
                if (MfdTerrainRelief.TryInspectCursor(out cursorPos, out cursorElev))
                {
                    hasCursor = true;
                    hasElev = true;
                }
            }
            else if (map.TryGetCursorCoordinates(out cursorPos))
            {
                hasCursor = true;
            }
        }

        float mpp = drawing ? MfdTerrainRelief.MetresPerViewportPixel()
            : map.mapImage != null && map.mapDisplayFactor > 0f
                ? 1f / Mathf.Max(1e-5f, map.mapDisplayFactor * Mathf.Abs(map.mapImage.transform.lossyScale.x))
                : 0f;

        float canvasScale = legendRoot.lossyScale.x > 0f && map.mapBackground.rectTransform.lossyScale.x > 0f
            ? legendRoot.lossyScale.x / map.mapBackground.rectTransform.lossyScale.x : 1f;
        float mPerUnit = mpp * canvasScale;

        float barPx = 56f;
        string distText = "5 km";
        if (mPerUnit > 0f)
        {
            float kmPerUnit = mPerUnit / 1000f;
            float km = NiceKm[0];
            for (int i = 0; i < NiceKm.Length; i++)
                if (NiceKm[i] / kmPerUnit <= 78f) km = NiceKm[i];
            barPx = Mathf.Clamp(km / kmPerUnit, 28f, 80f);
            if (!Mathf.Approximately(km, lastScaleKm))
            {
                lastScaleKm = km;
                lastDistText = km < 1f ? AvNum.Fixed(km * 1000f, 0) + " m" : AvNum.Fixed(km, 0) + " km";
            }
            distText = lastDistText;
        }

        string grid = ReadGridCode(map, drawing, hasCursor, cursorPos, own);
        if (Mathf.Abs(barPx - lastBarPx) > 0.4f || distText != lastDistText || grid != lastScaleGrid || lastBarPx < 0f)
        {
            lastBarPx = barPx;
            lastDistText = distText;
            lastScaleGrid = grid;
            AvText.Set(scaleLabel, distText + " | " + grid);
            RedrawScaleBar(barPx);
            LayoutLegend();
        }

        UpdateTelemetryStrip(map, hasCursor, cursorPos, hasElev, cursorElev, grid, own);
    }

    private static string ReadGridCode(DynamicMap map, bool drawing, bool hasCursor, GlobalPosition cursorPos, Aircraft own)
    {
        if (map == null || map.gridLabels == null) return "--";

        GlobalPosition samplePos = default;
        bool hasSample = false;
        if (hasCursor)
        {
            samplePos = cursorPos;
            hasSample = true;
        }
        else if (drawing && MfdTerrainRelief.TryFocusPosition(out GlobalPosition focusPos))
        {
            samplePos = focusPos;
            hasSample = true;
        }
        else if (!drawing && map.mapDisplayFactor > 0f)
        {
            Vector2 offset = map.positionOffset + map.stationaryOffset;
            samplePos = new GlobalPosition(offset.x / map.mapDisplayFactor, 0f, offset.y / map.mapDisplayFactor);
            hasSample = true;
        }
        else if (own != null)
        {
            samplePos = own.GlobalPosition();
            hasSample = true;
        }

        if (hasSample && hasCachedGrid && hasCursor == lastGridFromCursor &&
            Mathf.Abs(samplePos.x - lastGridX) < 1f && Mathf.Abs(samplePos.z - lastGridZ) < 1f)
            return cachedGridCode;

        string code = hasSample ? ExtractGridToken(map.gridLabels.GetGridPosition(samplePos)) : null;
        if (code == null && !hasCursor && own != null)
            code = ExtractGridToken(map.gridLabels.GetGridPosition(own.GlobalPosition()));
        if (code == null && map.gridLabels.gridToolTip != null)
            code = ExtractGridToken(map.gridLabels.gridToolTip.text);

        cachedGridCode = code ?? "--";
        if (hasSample)
        {
            hasCachedGrid = true;
            lastGridFromCursor = hasCursor;
            lastGridX = samplePos.x;
            lastGridZ = samplePos.z;
        }
        else
        {
            hasCachedGrid = false;
        }
        return cachedGridCode;
    }

    private static string ExtractGridToken(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return null;
        int start = 0;
        int len = raw.Length;
        while (start < len && IsGridSeparator(raw[start])) start++;
        if (start >= len) return null;
        int end = start;
        while (end < len && !IsGridSeparator(raw[end])) end++;
        int tokenLen = end - start;
        if (tokenLen <= 0 || tokenLen > 6) return null;
        return start == 0 && end == len ? raw : raw.Substring(start, tokenLen);
    }

    private static bool IsGridSeparator(char c)
    {
        for (int i = 0; i < GridSeparators.Length; i++)
            if (GridSeparators[i] == c) return true;
        return false;
    }

    private static void UpdateTelemetryStrip(DynamicMap map, bool hasCursor, GlobalPosition pos,
        bool hasElev, float elev, string grid, Aircraft own)
    {
        if (telemetryRoot == null || telemetryLabel == null) return;
        if (!hasCursor)
        {
            AvBind.Active(telemetryRoot, false);
            return;
        }

        bool activated = AvBind.Active(telemetryRoot, true);

        int qx = Mathf.RoundToInt(pos.x * 0.01f);
        int qz = Mathf.RoundToInt(pos.z * 0.01f);
        int qe = hasElev ? Mathf.RoundToInt(elev) : int.MinValue;
        float slopeDeg = 0f;
        bool hasSlope = hasElev && MfdTerrainRelief.TrySlopeDegrees(pos, out slopeDeg);
        int qs = hasSlope ? Mathf.RoundToInt(slopeDeg) : int.MinValue;

        int legKind = 0; // 0 none, 1 mark, 2 own, 3 sel
        GlobalPosition refPos = default;
        if (MfdMapInteractions.Mark.HasValue)
        {
            legKind = 1;
            refPos = MfdMapInteractions.Mark.Value;
        }
        else if (own != null)
        {
            legKind = 2;
            refPos = own.GlobalPosition();
        }
        else if (TrySingleSelectionPos(map, out refPos))
        {
            legKind = 3;
        }

        int brg = 0, km10 = 0;
        if (legKind != 0)
        {
            brg = MapFix.Bearing(refPos.x, refPos.z, pos.x, pos.z);
            km10 = Mathf.RoundToInt(MapFix.Range(refPos.x, refPos.z, pos.x, pos.z) * 0.01f);
        }

        if (qx == lastTelQx && qz == lastTelQz && qe == lastTelQe && qs == lastTelQs &&
            legKind == lastTelLegKind && brg == lastTelBrg && km10 == lastTelKm10 &&
            grid == lastTelGrid)
        {
            if (activated) PlaceCorners(lastMapArea);
            return;
        }

        lastTelQx = qx;
        lastTelQz = qz;
        lastTelQe = qe;
        lastTelQs = qs;
        lastTelLegKind = legKind;
        lastTelBrg = brg;
        lastTelKm10 = km10;
        lastTelGrid = grid;

        int at = 0;
        if (!string.IsNullOrEmpty(grid) && grid != "--")
        {
            at = AvNumFormat.Append(telBuf, at, grid);
            at = AvNumFormat.Append(telBuf, at, " | ");
        }
        at = AvNumFormat.Append(telBuf, at, "X ");
        at = AvNumFormat.Write(telBuf, at, pos.x * 0.001f, 1, plusSign: true);
        at = AvNumFormat.Append(telBuf, at, "  Z ");
        at = AvNumFormat.Write(telBuf, at, pos.z * 0.001f, 1, plusSign: true);
        at = AvNumFormat.Append(telBuf, at, " km");

        if (hasElev)
        {
            at = AvNumFormat.Append(telBuf, at, " | ");
            at = AvNumFormat.Write(telBuf, at, elev, 0);
            at = AvNumFormat.Append(telBuf, at, " m");
            if (hasSlope)
            {
                at = AvNumFormat.Append(telBuf, at, " | SLP ");
                at = AvNumFormat.Write(telBuf, at, qs, 0);
                at = AvNumFormat.Append(telBuf, at, " deg");
            }
        }

        if (legKind != 0)
        {
            at = AvNumFormat.Append(telBuf, at, " | ");
            if (legKind == 1) at = AvNumFormat.Append(telBuf, at, "MARK ");
            else if (legKind == 3) at = AvNumFormat.Append(telBuf, at, "Sel ");
            if (brg < 100 && at < telBuf.Length) telBuf[at++] = '0';
            if (brg < 10 && at < telBuf.Length) telBuf[at++] = '0';
            at = AvNumFormat.Write(telBuf, at, brg, 0);
            at = AvNumFormat.Append(telBuf, at, " / ");
            at = AvNumFormat.Write(telBuf, at, km10 * 0.1f, 1);
            at = AvNumFormat.Append(telBuf, at, " km");
        }

        AvBind.Chars(telemetryLabel, telBuf, at, ref lastTelHash);
        PlaceCorners(lastMapArea);
    }

    private static bool TrySingleSelectionPos(DynamicMap map, out GlobalPosition pos)
    {
        pos = default;
        if (map == null || map.selectedIcons == null || map.selectedIcons.Count != 1) return false;
        if (!(map.selectedIcons[0] is UnitMapIcon icon) || icon.unit == null || icon.unit.disabled) return false;
        GameManager.GetLocalHQ(out FactionHQ hq);
        if (hq == null || icon.unit.NetworkHQ == hq)
        {
            pos = icon.unit.GlobalPosition();
            return true;
        }
        return hq.TryGetKnownPosition(icon.unit, out pos);
    }

    private static void RedrawScaleBar(float barPx)
    {
        if (scaleVector == null) return;
        AvQuadBuffer b = scaleVector.Buffer;
        b.Clear();
        Rgba ink = AvStyleHost.FuiColor("ink-dim", AvTheme.Dim).WithAlpha(0.92f).ToRgba();
        float x0 = 0f, x1 = barPx, y0 = 1.5f, y1 = 5.5f, y2 = 8.5f;
        float seg = (x1 - x0) * 0.25f;

        // 4-division alternating filled/hollow military graphic scale bar
        DrawSolidRect(b, x0, y0, seg, y1 - y0, ink);
        DrawSolidRect(b, x0 + seg * 2f, y0, seg, y1 - y0, ink);
        AvStrokes.Line(b, x0, y0, x1, y0, 1f, ink);
        AvStrokes.Line(b, x0, y1, x1, y1, 1f, ink);

        // End risers and division ticks
        AvStrokes.Line(b, x0 + 0.6f, y0, x0 + 0.6f, y2, 1.4f, ink);
        AvStrokes.Line(b, x0 + seg, y0, x0 + seg, y1 + 1f, 1f, ink);
        AvStrokes.Line(b, x0 + seg * 2f, y0, x0 + seg * 2f, y1 + 2f, 1.2f, ink);
        AvStrokes.Line(b, x0 + seg * 3f, y0, x0 + seg * 3f, y1 + 1f, 1f, ink);
        AvStrokes.Line(b, x1 - 0.6f, y0, x1 - 0.6f, y2, 1.4f, ink);
        scaleVector.Commit();
    }

    private static void RedrawLegendShapes()
    {
        if (legendVector == null) return;
        AvQuadBuffer b = legendVector.Buffer;
        b.Clear();

        Rgba ours = AvStyleHost.FuiColor("info", AvTheme.RailInfo).ToRgba();
        Rgba enemy = AvStyleHost.FuiColor("danger", AvTheme.Alert).ToRgba();
        Rgba neutral = AvStyleHost.FuiColor("ready", AvTheme.Friendly).ToRgba();
        Rgba unknown = AvStyleHost.FuiColor("caution", AvTheme.Warning).ToRgba();

        float cy = LegendH * 0.5f;
        // Ours: 12x9 blue rect with translucent fill + center pip
        DrawSolidRect(b, 12f, cy - 4.5f, 12f, 9f, ours.WithAlpha(0.22f));
        DrawRectOutline(b, 12f, cy - 4.5f, 12f, 9f, 1.5f, ours);
        DrawSolidRect(b, 17f, cy - 1f, 2f, 2f, ours);

        // Enemy: red diamond with translucent fill + center pip
        b.Add(43f, cy, 38f, cy + 5f, 33f, cy, 38f, cy - 5f,
            enemy.WithAlpha(0.22f), enemy.WithAlpha(0.22f), enemy.WithAlpha(0.22f), enemy.WithAlpha(0.22f));
        AvStrokes.Diamond(b, 38f, cy, 5f, 1.5f, enemy);
        DrawSolidRect(b, 37f, cy - 1f, 2f, 2f, enemy);

        // Neutral: 10x10 green square with translucent fill + center pip
        DrawSolidRect(b, 52f, cy - 5f, 10f, 10f, neutral.WithAlpha(0.22f));
        DrawRectOutline(b, 52f, cy - 5f, 10f, 10f, 1.5f, neutral);
        DrawSolidRect(b, 56f, cy - 1f, 2f, 2f, neutral);

        // Unknown: dashed amber circle with translucent fill + center crosshair
        AvStrokes.Ring(b, 76f, cy, 2.2f, 8, 4.4f, unknown.WithAlpha(0.22f));
        AvStrokes.DashedRing(b, 76f, cy, 5f, 6, 0.55f, 1.5f, unknown);
        AvStrokes.Line(b, 74f, cy, 78f, cy, 1f, unknown);
        AvStrokes.Line(b, 76f, cy - 2f, 76f, cy + 2f, 1f, unknown);

        legendVector.Commit();
    }

    private static void DrawSolidRect(AvQuadBuffer b, float x, float y, float w, float h, Rgba c) =>
        b.Add(x, y, x + w, y, x + w, y + h, x, y + h, c, c, c, c);

    private static void DrawRectOutline(AvQuadBuffer b, float x, float y, float w, float h, float stroke, Rgba c)
    {
        AvStrokes.Line(b, x, y, x + w, y, stroke, c);
        AvStrokes.Line(b, x + w, y, x + w, y + h, stroke, c);
        AvStrokes.Line(b, x + w, y + h, x, y + h, stroke, c);
        AvStrokes.Line(b, x, y + h, x, y, stroke, c);
    }

    private static void FitView()
    {
        follow2D = false;
        if (MfdTerrainRelief.IsDrawing) { ReliefNavigator.Fit(); return; }
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null) return;
        map.SetZoomLevel(1f);
        MapFocus.To(0f, 0f, false);
        lastRev = -1;
        lastZoom10 = -1;
    }

    private static void SetTopDown()
    {
        if (!MfdTerrainRelief.IsDrawing) return;
        if (!ReliefNavigator.IsTopDown) ReliefNavigator.TogglePerspective();
        else ReliefNavigator.North();
    }

    private static void ToggleTilt()
    {
        if (!MfdTerrainRelief.IsDrawing) return;
        ReliefNavigator.TogglePerspective();
    }

    private static void ToggleFollow()
    {
        if (MfdTerrainRelief.IsDrawing)
        {
            ReliefNavigator.ToggleFollow();
            lastRev = -1;
            return;
        }
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null || !GameManager.GetLocalAircraft(out Aircraft own) || own == null || own.disabled)
        {
            follow2D = false;
            lastFollow = false;
            return;
        }
        follow2D = !follow2D;
        if (follow2D) Center2DOnAircraft(map, own, map.GetZoomLevel());
        lastRev = -1;
    }

    private static void Center2DOnAircraft(DynamicMap map, Aircraft own, float zoom)
    {
        GlobalPosition pos = own.GlobalPosition();
        if (!float.IsFinite(pos.x) || !float.IsFinite(pos.z)) return;
        if (MapFocus.To(pos.x, pos.z, false))
        {
            lastFollow2DOffset = map.positionOffset;
            lastFollow2DZoom = zoom;
        }
    }

    internal static void StepZoom(float factor)
    {
        if (MfdTerrainRelief.IsDrawing)
        {
            ReliefNavigator.StepZoom(MfdTerrainRelief.Rig, factor);
            lastRev = -1;
            return;
        }
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null) return;
        float nextZoom = Mathf.Clamp(map.GetZoomLevel() * factor, 1f, 20f);
        map.SetZoomLevel(nextZoom);
        if (follow2D && GameManager.GetLocalAircraft(out Aircraft own) && own != null && !own.disabled)
            Center2DOnAircraft(map, own, nextZoom);
        lastRev = -1;
        lastZoom10 = -1;
    }

    private static void Build(RectTransform layer)
    {
        Reset();
        // The map and the left toolbar have their own canvas. Keep the four right-hand
        // surfaces in one ordered canvas so moving the map cannot cover the controls.
        overlay = AvLay.Child(layer, "NOAvionics.ReliefHud");
        AvLay.Fill(overlay);
        AvLay.Nest(overlay, true);
        BuildViewToolbar(overlay);
        BuildHelpPopover(overlay);
        BuildLegendPill(overlay);
        BuildTelemetryStrip(overlay);

        lastTheme = -1;
        lastRev = -1;
        lastZoom10 = -1;
        lastPitchDeg = -1;
        lastBarPx = -1f;
        lastScaleKm = -1f;
        lastDistText = "5 km";
        lastScaleGrid = "";
        lastTelHash = 0UL;
        Restyle();
    }

    private static void ToggleMapMode()
    {
        CommandSettings s = CommandSettings.Current;
        if (s == null || s.MapRelief3D == null) return;
        s.MapRelief3D.Value = !s.MapRelief3D.Value;
        if (s.MapRelief3D.Value && s.MapTerrainImage != null && !s.MapTerrainImage.Value)
            s.MapTerrainImage.Value = true;
        CommandOverlayState.NotifyAppearanceChanged();
        lastRev = -1;
    }

    private static void BuildViewToolbar(RectTransform layer)
    {
        viewRoot = AvLay.Child(layer, "NOAvionics.ReliefViewPill");
        viewRoot.anchorMin = viewRoot.anchorMax = new Vector2(0.5f, 0.5f);
        viewRoot.pivot = new Vector2(1f, 1f);

        viewFrame = MfdChromeLay.SmokedGlass(viewRoot, "Back", 0f);
        AvLay.Fill(viewFrame.rectTransform);
        viewFrame.raycastTarget = true;

        float x = 6f;
        float cy = -(ViewH - BtnH) * 0.5f;

        modeBtn = AvControl.Make(viewRoot, new AvControl.Spec(MfdStrings.Chrome.Chip2d, ToggleMapMode, AvButtonStyle.Quiet));
        modeBtn.SetRadius(0f);
        modeBtn.Flat = true;
        modeBtn.SingleLine();
        modeBtn.SetLabelRole(AvTextRole.Micro);
        modeBtn.Bracket = 0f;
        MfdChromeLay.Place(modeBtn.Rect, new Rect(x, cy, ModeBtnW, BtnH));
        x += ModeBtnW + IconGap;

        sep0 = AvLay.Solid(viewRoot, "Sep0", Color.clear);
        sep0.raycastTarget = false;
        MfdChromeLay.Place(sep0.rectTransform, new Rect(x + 1f, -(ViewH - 18f) * 0.5f, 1f, 18f));
        x += 6f;

        northBtn = ToolbarIconBtn(viewRoot, AvIcon.ArrowUp, ReliefNavigator.North, ref x, cy, IconBtnW, 13f);
        needle = northBtn.Glyph;
        compassVector = AvVector.Create(northBtn.Rect, "CompassDial", 48);
        compassVector.rectTransform.SetSiblingIndex(1);

        topBtn = ToolbarIconBtn(viewRoot, AvIcon.None, SetTopDown, ref x, cy, IconBtnW, 14f);
        topVector = AvVector.Create(topBtn.Rect, "TopChart", 16);
        topVector.rectTransform.SetSiblingIndex(1);

        fitBtn = ToolbarIconBtn(viewRoot, AvIcon.Maximize, FitView, ref x, cy, IconBtnW, 15f);

        sep1 = AvLay.Solid(viewRoot, "Sep1", Color.clear);
        sep1.raycastTarget = false;
        MfdChromeLay.Place(sep1.rectTransform, new Rect(x + 1f, -(ViewH - 18f) * 0.5f, 1f, 18f));
        x += 6f;

        zoomOutBtn = ToolbarIconBtn(viewRoot, AvIcon.Minus, () => StepZoom(1f / 1.35f), ref x, cy, IconBtnW, 14f);

        zoomLabel = AvText.Make(viewRoot, "Zoom", AvTextRole.DataSmall, "1.0x", TextAlignmentOptions.Center);
        zoomLabel.raycastTarget = false;
        AvText.Fit(zoomLabel, false);
        MfdChromeLay.Place(zoomLabel.rectTransform, new Rect(x, -(ViewH - 22f) * 0.5f, ZoomWellW, 22f));
        x += ZoomWellW + IconGap;

        zoomInBtn = ToolbarIconBtn(viewRoot, AvIcon.Plus, () => StepZoom(1.35f), ref x, cy, IconBtnW, 14f);

        sep2 = AvLay.Solid(viewRoot, "Sep2", Color.clear);
        sep2.raycastTarget = false;
        MfdChromeLay.Place(sep2.rectTransform, new Rect(x + 1f, -(ViewH - 18f) * 0.5f, 1f, 18f));
        x += 6f;

        tiltStartX = x;
        tiltBtn = ToolbarIconBtn(viewRoot, AvIcon.None, ToggleTilt, ref x, cy, TiltW, 14f);
        tiltVector = AvVector.Create(tiltBtn.Rect, "TiltMountains", 16);
        tiltVector.rectTransform.SetSiblingIndex(1);
        tiltPitchLabel = AvText.Make(tiltBtn.Rect, "Pitch", AvTextRole.DataSmall, "", TextAlignmentOptions.Center);
        AvText.Size(tiltPitchLabel, AvTypeScale.Floor);
        tiltPitchLabel.raycastTarget = false;
        AvText.Fit(tiltPitchLabel, false);
        MfdChromeLay.Place(tiltPitchLabel.rectTransform, new Rect(22f, -1f, 50f, 22f));
        tiltPitchLabel.gameObject.SetActive(false);

        followBtn = ToolbarIconBtn(viewRoot, AvIcon.CurrentLocation, ToggleFollow, ref x, cy, FollowW, 15f);

        helpBtn = ToolbarIconBtn(viewRoot, AvIcon.QuestionMark, ToggleHelp, ref x, cy, HelpW, 14f);
        AvTip.Set(modeBtn.Rect, MfdStrings.Chrome.SwitchTo3dRelief);
        AvTip.Set(northBtn.Rect, MfdStrings.Map.NorthUp);
        AvTip.Set(topBtn.Rect, MfdStrings.CommandOverlay.ReliefTopViewTip);
        AvTip.Set(fitBtn.Rect, MfdStrings.Map.FitTheatre);
        AvTip.Set(zoomOutBtn.Rect, MfdStrings.Map.ZoomOutLabel);
        AvTip.Set(zoomInBtn.Rect, MfdStrings.Map.ZoomInLabel);
        AvTip.Set(tiltBtn.Rect, MfdStrings.Map.TiltView);
        AvTip.Set(followBtn.Rect, MfdStrings.Map.FollowAircraft);
        AvTip.Set(helpBtn.Rect, MfdStrings.CommandOverlay.ReliefHelpTip);

        lastTiltedLayout = false;
        lastLayoutDrawing = lastDrawing;
        LayoutRightToolbar(lastDrawing, false);
    }

    private static AvControl ToolbarIconBtn(RectTransform parent, AvIcon icon, System.Action onClick,
        ref float x, float y, float width, float glyphSize)
    {
        AvControl c = AvControl.Make(parent, new AvControl.Spec("", onClick, AvButtonStyle.Quiet, icon));
        c.SetRadius(0f);
        c.Flat = true;
        c.SingleLine();
        c.Bracket = 0f;
        c.SetGlyphSize(glyphSize);
        if (icon != AvIcon.None) c.SetIcon(icon);
        MfdChromeLay.Place(c.Rect, new Rect(x, y, width, BtnH));
        x += width + IconGap;
        return c;
    }

    private static void BuildHelpPopover(RectTransform layer)
    {
        helpPopover = AvLay.Child(layer, "NOAvionics.MapHelpPopover");
        AvLay.Nest(helpPopover, true);
        helpPopover.anchorMin = helpPopover.anchorMax = new Vector2(0.5f, 0.5f);
        helpPopover.pivot = new Vector2(1f, 1f);
        helpPopover.sizeDelta = new Vector2(PopoverW, PopoverH);

        helpFrame = MfdChromeLay.SmokedGlass(helpPopover, "Plate");
        AvLay.Fill(helpFrame.rectTransform);
        helpFrame.raycastTarget = true;

        helpHeader = AvText.Make(helpPopover, "Header", AvTextRole.Micro, MfdStrings.CommandOverlay.ReliefMouseAndKeys, TextAlignmentOptions.MidlineLeft);
        MfdChromeLay.Place(helpHeader.rectTransform, new Rect(12f, -6f, PopoverW - 24f, 22f));
        helpHeader.raycastTarget = false;
        AvText.Fit(helpHeader, false);

        string[] keys =
        {
            MfdStrings.CommandOverlay.ReliefKeyLmb, MfdStrings.CommandOverlay.ReliefKeyWheel,
            MfdStrings.CommandOverlay.ReliefKeyRmbDrag, MfdStrings.CommandOverlay.ReliefKeyRmb,
            MfdStrings.CommandOverlay.ReliefKeyWasd, MfdStrings.CommandOverlay.ReliefKeyQE,
            MfdStrings.CommandOverlay.ReliefKeyRF, MfdStrings.CommandOverlay.ReliefKeyHome,
        };
        string[] descs =
        {
            MfdStrings.CommandOverlay.ReliefDescSelectPan, MfdStrings.CommandOverlay.ReliefDescZoom,
            MfdStrings.CommandOverlay.ReliefDescOrbit, MfdStrings.CommandOverlay.ReliefDescMenu,
            MfdStrings.CommandOverlay.ReliefDescPan, MfdStrings.CommandOverlay.ReliefDescTurn,
            MfdStrings.CommandOverlay.ReliefDescTilt, MfdStrings.CommandOverlay.ReliefDescFit,
        };
        float[] xs = { 12f, 120f, 200f, 300f, 12f, 98f, 166f, 230f };
        float[] keyWs = { 32f, 40f, 56f, 32f, 38f, 28f, 26f, 38f };
        float[] ys = { 32f, 32f, 32f, 32f, 60f, 60f, 60f, 60f };

        for (int i = 0; i < 8; i++)
        {
            AvFrame kb = AvFrame.Add(helpPopover, "Key " + i, default);
            kb.Radius = 0f;
            kb.Stroke = 1f;
            kb.raycastTarget = false;
            MfdChromeLay.Place(kb.rectTransform, new Rect(xs[i], -ys[i], keyWs[i], 22f));
            helpKeyBoxes[i] = kb;

            TMP_Text kt = AvText.Make(kb.rectTransform, "K", AvTextRole.DataSmall, keys[i], TextAlignmentOptions.Center);
            AvText.Size(kt, AvTypeScale.Floor);
            kt.raycastTarget = false;
            AvLay.Fill(kt.rectTransform);
            AvText.Fit(kt, false);
            helpKeys[i] = kt;

            TMP_Text dt = AvText.Make(helpPopover, "Desc " + i, AvTextRole.ProseSmall, descs[i], TextAlignmentOptions.MidlineLeft);
            dt.raycastTarget = false;
            MfdChromeLay.Place(dt.rectTransform, new Rect(xs[i] + keyWs[i] + 4f, -ys[i], 70f, 22f));
            AvText.Fit(dt, false);
            helpDescs[i] = dt;
        }

        helpPopover.gameObject.SetActive(false);
    }

    private static void BuildLegendPill(RectTransform layer)
    {
        legendRoot = AvLay.Child(layer, "NOAvionics.ReliefScaleHud");
        legendRoot.anchorMin = legendRoot.anchorMax = new Vector2(0.5f, 0.5f);
        legendRoot.pivot = new Vector2(1f, 0f);

        legendFrame = MfdChromeLay.SmokedGlass(legendRoot, "Plate");
        AvLay.Fill(legendFrame.rectTransform);
        legendFrame.raycastTarget = false;

        legendVector = AvVector.Create(legendRoot, "Shapes", 64);

        legendSep = AvLay.Solid(legendRoot, "Sep", Color.clear);
        legendSep.raycastTarget = false;
        MfdChromeLay.Place(legendSep.rectTransform, new Rect(LegendShapesW, -(LegendH - 20f) * 0.5f, 1f, 20f));

        scaleVector = AvVector.Create(legendRoot, "ScaleBar", 24);
        RectTransform sv = scaleVector.rectTransform;
        sv.anchorMin = sv.anchorMax = sv.pivot = Vector2.zero;
        sv.anchoredPosition = new Vector2(LegendScaleX, 20f);
        sv.sizeDelta = new Vector2(84f, 10f);

        scaleLabel = AvText.Make(legendRoot, "ScaleText", AvTextRole.DataSmall, MfdStrings.Map.Value5Km, TextAlignmentOptions.MidlineLeft);
        scaleLabel.raycastTarget = false;
        AvText.Fit(scaleLabel, false);

        LayoutLegend();
    }

    private static void BuildTelemetryStrip(RectTransform layer)
    {
        telemetryRoot = AvLay.Child(layer, "NOAvionics.ReliefTelemetryHud");
        telemetryRoot.anchorMin = telemetryRoot.anchorMax = new Vector2(0.5f, 0.5f);
        telemetryRoot.pivot = new Vector2(1f, 0f);
        telemetryRoot.sizeDelta = new Vector2(TelemetryMinW, TelemetryH);

        telemetryFrame = MfdChromeLay.SmokedGlass(telemetryRoot, "Plate");
        AvLay.Fill(telemetryFrame.rectTransform);
        telemetryFrame.raycastTarget = false;

        telemetryLabel = AvText.Make(telemetryRoot, "Readout", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight);
        telemetryLabel.raycastTarget = false;
        AvLay.Fill(telemetryLabel.rectTransform);
        telemetryLabel.rectTransform.offsetMin = new Vector2(10f, 0f);
        telemetryLabel.rectTransform.offsetMax = new Vector2(-10f, 0f);
        AvText.Fit(telemetryLabel, false);

        telemetryRoot.gameObject.SetActive(false);
    }

    private static void LayoutLegend()
    {
        if (legendRoot == null || scaleLabel == null) return;
        float labelW = Mathf.Clamp(Mathf.Ceil(AvText.Width(scaleLabel)) + 6f, 84f, 132f);
        float blockW = Mathf.Max(lastBarPx > 0f ? lastBarPx : 56f, labelW);
        RectTransform sv = scaleVector.rectTransform;
        sv.anchorMin = sv.anchorMax = sv.pivot = Vector2.zero;
        sv.anchoredPosition = new Vector2(LegendScaleX, 20f);
        sv.sizeDelta = new Vector2(blockW, 10f);
        MfdChromeLay.Place(scaleLabel.rectTransform, new Rect(LegendScaleX, -15f, blockW, 22f));
        float totalW = LegendScaleX + blockW + 12f;
        legendRoot.sizeDelta = new Vector2(totalW, LegendH);
    }

    private static void ToggleHelp()
    {
        if (helpOpen) CloseHelp();
        else OpenHelp();
    }

    private static void OpenHelp()
    {
        helpOpen = true;
        if (helpPopover != null)
        {
            helpPopover.gameObject.SetActive(true);
            AvBind.SiblingLast(helpPopover);
            PlaceCorners(lastMapArea);
            MapUiPointer.Register(helpPopover);
        }
        if (helpBtn != null) helpBtn.Latched = true;
    }

    private static void CloseHelp()
    {
        helpOpen = false;
        if (helpPopover != null && helpPopover.gameObject.activeSelf)
        {
            helpPopover.gameObject.SetActive(false);
            MapUiPointer.Unregister(helpPopover);
        }
        if (helpBtn != null) helpBtn.Latched = false;
    }

    private static void WatchHelpPopover()
    {
        if (!helpOpen) return;
        if (Input.GetKeyDown(KeyCode.Escape)) { CloseHelp(); return; }
        if (!Input.GetMouseButtonDown(0) && !Input.GetMouseButtonDown(1)) return;
        Vector2 mouse = Input.mousePosition;
        if (!MapUiPointer.Contains(helpPopover, mouse) && !MapUiPointer.Contains(helpBtn.Rect, mouse))
            CloseHelp();
    }

    private static void Restyle()
    {
        MfdChromeLay.PaintTacticalBar(viewFrame, accentTop: true);
        MfdChromeLay.PaintTacticalBar(legendFrame, accentTop: false);
        MfdChromeLay.PaintTacticalBar(telemetryFrame, accentTop: false);
        MfdChromeLay.PaintTacticalBar(helpFrame, accentTop: true);

        Color dim = AvStyleHost.FuiColor("ink-dim", AvTheme.Dim);
        Color muted = AvStyleHost.FuiColor("ink-muted", AvTheme.Disabled);
        Color line2 = AvStyleHost.FuiColor("frame", AvTheme.Frame);
        Color sunken = AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground).WithAlpha(1f);

        if (sep0 != null) sep0.color = line2;
        if (sep1 != null) sep1.color = line2;
        if (sep2 != null) sep2.color = line2;
        if (legendSep != null) legendSep.color = line2;
        if (zoomLabel != null) zoomLabel.color = AvStyleHost.FuiColor("ink", AvTheme.TextPrimary);
        if (tiltPitchLabel != null) tiltPitchLabel.color = Color.Lerp(Color.white, AvStyleHost.FuiColor("select", AvTheme.Accent), 0.25f);
        if (scaleLabel != null) scaleLabel.color = dim;
        if (telemetryLabel != null) telemetryLabel.color = dim;
        if (helpHeader != null) helpHeader.color = muted;

        for (int i = 0; i < 8; i++)
        {
            if (helpKeyBoxes[i] != null) helpKeyBoxes[i].Paint(sunken, line2);
            if (helpKeys[i] != null) helpKeys[i].color = dim;
            if (helpDescs[i] != null) helpDescs[i].color = muted;
        }

        if (modeBtn != null) modeBtn.Restyle();
        if (northBtn != null) northBtn.Restyle();
        if (topBtn != null) topBtn.Restyle();
        if (fitBtn != null) fitBtn.Restyle();
        if (zoomOutBtn != null) zoomOutBtn.Restyle();
        if (zoomInBtn != null) zoomInBtn.Restyle();
        if (tiltBtn != null) tiltBtn.Restyle();
        if (followBtn != null) followBtn.Restyle();
        if (helpBtn != null) helpBtn.Restyle();

        RedrawCompassDial();
        RedrawTopVector(lastDrawing, lastTopDown);
        RedrawTiltVector(lastDrawing, lastDrawing && !lastTopDown);
        RedrawLegendShapes();
        lastBarPx = -1f;
    }

    private static void RedrawTopVector(bool drawing, bool topDown)
    {
        if (topVector == null) return;
        AvQuadBuffer b = topVector.Buffer;
        b.Clear();
        Color select = AvStyleHost.FuiColor("select", AvTheme.Accent);
        Color ink = drawing
            ? (topDown ? Color.Lerp(Color.white, select, 0.28f) : AvStyleHost.FuiColor("ink-dim", AvTheme.Dim))
            : AvStyleHost.FuiColor("ink-muted", AvTheme.Disabled).WithAlpha(0.55f);
        Rgba rgba = ink.ToRgba();
        DrawRectOutline(b, 8f, 7f, 12f, 12f, 1.4f, rgba);
        AvStrokes.Line(b, 14f, 10.5f, 14f, 15.5f, 1.2f, rgba);
        AvStrokes.Line(b, 11.5f, 13f, 16.5f, 13f, 1.2f, rgba);
        topVector.Commit();
    }

    private static void RedrawTiltVector(bool drawing, bool tilted)
    {
        if (tiltVector == null) return;
        AvQuadBuffer b = tiltVector.Buffer;
        b.Clear();
        Color select = AvStyleHost.FuiColor("select", AvTheme.Accent);
        Color ink = drawing
            ? (tilted ? Color.Lerp(Color.white, select, 0.28f) : AvStyleHost.FuiColor("ink-dim", AvTheme.Dim))
            : AvStyleHost.FuiColor("ink-muted", AvTheme.Disabled).WithAlpha(0.55f);
        Rgba rgba = ink.ToRgba();
        float ox = tilted ? 2f : 5f;
        AvStrokes.Line(b, ox + 1f, 8f, ox + 17f, 8f, 1.2f, rgba.WithAlpha(0.65f));
        AvStrokes.Line(b, ox + 2f, 8f, ox + 7f, 18f, 1.5f, rgba);
        AvStrokes.Line(b, ox + 7f, 18f, ox + 11f, 12f, 1.4f, rgba);
        AvStrokes.Line(b, ox + 11f, 12f, ox + 14f, 16f, 1.4f, rgba);
        AvStrokes.Line(b, ox + 14f, 16f, ox + 17f, 8f, 1.5f, rgba);
        tiltVector.Commit();
    }

    private static void RedrawCompassDial()
    {
        if (compassVector == null) return;
        AvQuadBuffer b = compassVector.Buffer;
        b.Clear();

        const float cx = 14f;
        const float cy = 13f;
        const float r = 10.5f;
        Rgba cardinalInk = Color.white.WithAlpha(0.28f).ToRgba();
        Rgba interInk = Color.white.WithAlpha(0.15f).ToRgba();
        Rgba northPip = AvStyleHost.FuiColor("select", AvInk.Select).ToRgba();

        AvStrokes.Ring(b, cx, cy, r, 24, 1f, interInk);
        for (int i = 0; i < 8; i++)
        {
            if (i == 2) continue; // 90 deg is North
            float rad = i * 45f * Mathf.Deg2Rad;
            float cos = Mathf.Cos(rad), sin = Mathf.Sin(rad);
            bool cardinal = (i & 1) == 0;
            float rIn = cardinal ? 8.2f : 9.0f;
            float rOut = cardinal ? 11.6f : 11.2f;
            AvStrokes.Line(b, cx + cos * rIn, cy + sin * rIn, cx + cos * rOut, cy + sin * rOut,
                cardinal ? 1.1f : 0.9f, cardinal ? cardinalInk : interInk);
        }
        AvStrokes.Line(b, cx, cy + 8.0f, cx, cy + 12.2f, 3.6f, northPip.WithAlpha(0.26f));
        AvStrokes.Line(b, cx, cy + 8.2f, cx, cy + 12.0f, 1.8f, northPip);

        compassVector.Commit();
    }

    internal static void Hide()
    {
        CloseHelp();
        SetActiveRegistered(viewRoot, false);
        SetActiveRegistered(legendRoot, false);
        AvBind.Active(telemetryRoot, false);
    }

    internal static void Reset()
    {
        CloseHelp();
        if (viewRoot != null)
        {
            MapUiPointer.Unregister(viewRoot);
            viewRoot.gameObject.SetActive(false);
            Object.Destroy(viewRoot.gameObject);
        }
        if (legendRoot != null)
        {
            MapUiPointer.Unregister(legendRoot);
            legendRoot.gameObject.SetActive(false);
            Object.Destroy(legendRoot.gameObject);
        }
        if (telemetryRoot != null)
        {
            telemetryRoot.gameObject.SetActive(false);
            Object.Destroy(telemetryRoot.gameObject);
        }
        if (helpPopover != null)
        {
            MapUiPointer.Unregister(helpPopover);
            helpPopover.gameObject.SetActive(false);
            Object.Destroy(helpPopover.gameObject);
        }
        viewRoot = legendRoot = telemetryRoot = helpPopover = null;
        if (overlay != null)
        {
            overlay.gameObject.SetActive(false);
            Object.Destroy(overlay.gameObject);
            overlay = null;
        }
        viewFrame = legendFrame = telemetryFrame = helpFrame = null;
        modeBtn = northBtn = topBtn = fitBtn = zoomOutBtn = zoomInBtn = tiltBtn = followBtn = helpBtn = null;
        sep0 = sep1 = sep2 = legendSep = null;
        needle = zoomLabel = tiltPitchLabel = scaleLabel = telemetryLabel = helpHeader = null;
        compassVector = topVector = tiltVector = legendVector = scaleVector = null;
        for (int i = 0; i < 8; i++) { helpKeys[i] = helpDescs[i] = null; helpKeyBoxes[i] = null; }
        lastBarPx = -1f;
        lastScaleKm = -1f;
        lastDistText = "5 km";
        lastScaleGrid = "";
        lastTelHash = 0UL;
        lastTheme = lastRev = lastZoom10 = lastZoomLabel10 = lastPitchDeg = lastTiltLabelDeg = -1;
        lastDrawing = lastLayoutDrawing = lastTopDown = lastFollow = lastOwnAlive = lastTiltedLayout = lastTiltedLabel = follow2D = helpOpen = false;
        lastFollow2DZoom = -1f;
        lastFollow2DOffset = default;
        hasCachedGrid = false;
        cachedGridCode = "--";
        lastTelQx = lastTelQz = lastTelQe = lastTelQs = int.MinValue;
        lastTelLegKind = lastTelBrg = lastTelKm10 = -1;
        lastTelGrid = "";
        lastMapArea = default;
    }
}
