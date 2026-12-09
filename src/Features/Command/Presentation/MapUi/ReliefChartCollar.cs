using System;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

// Zero-alloc tactical C4ISR chart collar, corner datum brackets, edge graduation ticks,
// pooled grid coordinate micro-stamps, and centered upper-margin datum stamp inside columns.Map.
internal static class ReliefChartCollar
{
    private const float BezelInset = 4f;
    private const float BracketArm = 14f;
    private const float MajorTickLen = 7f;
    private const float MinorTickLen = 3.5f;
    private const float StampEdgeInset = 14f;
    private const int MaxEdgeStamps = 12;
    private const int VectorCapacity = 256;
    private const float DatumHeight = 20f;
    private const float DatumTopInset = 12f;

    private static readonly string[] ColLabels = { "A", "B", "C", "D", "E", "F", "G", "H", "I", "J", "K", "L" };
    private static readonly string[] RowLabels = { "0", "1", "2", "3", "4", "5", "6", "7", "8", "9", "10", "11" };
    private static readonly char[] datumBuf = new char[96];

    private static RectTransform root;
    private static CanvasGroup group;
    private static AvVector vector;
    private static readonly TMP_Text[] colStamps = new TMP_Text[MaxEdgeStamps];
    private static readonly TMP_Text[] rowStamps = new TMP_Text[MaxEdgeStamps];

    private static RectTransform datumRoot;
    private static AvFrame datumFrame;
    private static TMP_Text datumLabel;

    private static Rect lastMapArea;
    private static int lastTheme = -1, lastLiveTheme = -1, lastRev = -1;
    private static bool lastDrawing;
    private static float lastZoom2D = -1f, lastFactor2D = -1f, lastImageScale = -1f;
    private static Vector2 lastPan2D;
    private static bool vectorDirty = true;

    private static ulong lastDatumHash;
    private static bool lastDatumDrawing, lastDatumTopDown, lastDatumPickerBusy;
    private static int lastDatumYaw = int.MinValue, lastDatumPitch = int.MinValue, lastDatumPeak = int.MinValue;
    private static string lastDatumMapLabel = "";
    private static float lastDatumW = -1f;

    private static readonly Vector2[] samplePts = new Vector2[5];
    private static readonly Vector2[] edgeHits = new Vector2[4];

    internal static void SyncLayout(Canvas canvas, Rect mapArea)
    {
        lastMapArea = mapArea;
        if (canvas == null || !DynamicMap.mapMaximized) return;
        var layer = (RectTransform)canvas.transform;
        if (root == null || root.parent != layer)
            Build(layer);

        PlaceRoot(layer, mapArea);
        vectorDirty = true;
    }

    internal static void Tick(DynamicMap map, Rect mapArea, bool show)
    {
        if (mapArea.width > 1f) lastMapArea = mapArea;
        if (map == null || !DynamicMap.mapMaximized || map.maximizedMapCanvas == null)
        {
            Hide();
            return;
        }

        var layer = (RectTransform)map.maximizedMapCanvas.transform;
        if (root == null || root.parent != layer)
        {
            Build(layer);
            vectorDirty = true;
        }

        bool visible = show && lastMapArea.width > 1f && lastMapArea.height > 1f;
        AvBind.Active(root, visible);
        if (!visible) return;

        PlaceRoot(layer, lastMapArea);

        int theme = AvStyleHost.FuiGeneration;
        int liveTheme = AvTheme.LiveRevision;
        bool themeChanged = theme != lastTheme || liveTheme != lastLiveTheme;
        if (themeChanged)
        {
            lastTheme = theme;
            lastLiveTheme = liveTheme;
            Restyle();
            vectorDirty = true;
        }

        bool drawing = MfdTerrainRelief.IsDrawing;
        UpdateDatumStamp(drawing, themeChanged);
        int rev = drawing ? MfdTerrainRelief.ViewRevision : -1;
        float zoom2D = !drawing ? map.GetZoomLevel() : 0f;
        Vector2 pan2D = !drawing ? map.positionOffset + map.stationaryOffset : Vector2.zero;
        float factor2D = !drawing ? map.mapDisplayFactor : 0f;
        float imageScale = map.mapImage != null ? map.mapImage.transform.lossyScale.x : 0f;

        if (vectorDirty ||
            drawing != lastDrawing ||
            rev != lastRev ||
            !Mathf.Approximately(zoom2D, lastZoom2D) ||
            !Mathf.Approximately(factor2D, lastFactor2D) ||
            !Mathf.Approximately(imageScale, lastImageScale) ||
            Mathf.Abs(pan2D.x - lastPan2D.x) > 0.05f ||
            Mathf.Abs(pan2D.y - lastPan2D.y) > 0.05f)
        {
            vectorDirty = false;
            lastDrawing = drawing;
            lastRev = rev;
            lastZoom2D = zoom2D;
            lastFactor2D = factor2D;
            lastImageScale = imageScale;
            lastPan2D = pan2D;
            RebuildGeometry(map, drawing);
        }
    }

    internal static void Hide()
    {
        AvBind.Active(root, false);
    }

    internal static void Reset()
    {
        if (root != null)
        {
            root.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(root.gameObject);
        }
        root = null;
        group = null;
        vector = null;
        for (int i = 0; i < MaxEdgeStamps; i++)
        {
            colStamps[i] = null;
            rowStamps[i] = null;
        }
        datumRoot = null;
        datumFrame = null;
        datumLabel = null;
        lastMapArea = default;
        lastTheme = lastLiveTheme = lastRev = -1;
        lastDrawing = false;
        lastZoom2D = lastFactor2D = lastImageScale = -1f;
        lastPan2D = default;
        vectorDirty = true;
        lastDatumHash = 0UL;
        lastDatumDrawing = lastDatumTopDown = lastDatumPickerBusy = false;
        lastDatumYaw = lastDatumPitch = lastDatumPeak = int.MinValue;
        lastDatumMapLabel = "";
        lastDatumW = -1f;
    }

    private static void Build(RectTransform layer)
    {
        Reset();
        var go = new GameObject("NOAvionics.ReliefChartCollar", typeof(RectTransform), typeof(CanvasGroup));
        root = (RectTransform)go.transform;
        root.SetParent(layer, false);
        root.anchorMin = root.anchorMax = new Vector2(0.5f, 0.5f);
        root.pivot = Vector2.zero;
        AvLay.Nest(root, false);

        group = go.GetComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;
        group.ignoreParentGroups = false;

        vector = AvVector.Create(root, "CollarVectors", VectorCapacity);
        vector.raycastTarget = false;

        for (int i = 0; i < MaxEdgeStamps; i++)
        {
            TMP_Text col = AvText.Make(root, "Col" + i, AvTextRole.Micro, ColLabels[i], TextAlignmentOptions.Center);
            col.raycastTarget = false;
            col.fontSize = 10.5f;
            col.fontStyle = FontStyles.Bold;
            AnchorCenter(col.rectTransform, 18f, 14f);
            col.gameObject.SetActive(false);
            colStamps[i] = col;

            TMP_Text row = AvText.Make(root, "Row" + i, AvTextRole.Micro, RowLabels[i], TextAlignmentOptions.Center);
            row.raycastTarget = false;
            row.fontSize = 10.5f;
            row.fontStyle = FontStyles.Bold;
            AnchorCenter(row.rectTransform, 18f, 14f);
            row.gameObject.SetActive(false);
            rowStamps[i] = row;
        }

        datumRoot = AvLay.Child(root, "DatumStamp");
        datumRoot.anchorMin = datumRoot.anchorMax = new Vector2(0f, 0f);
        datumRoot.pivot = new Vector2(0.5f, 1f);
        datumRoot.sizeDelta = new Vector2(260f, DatumHeight);

        datumFrame = MfdChromeLay.SmokedGlass(datumRoot, "Plate", 0f);
        datumFrame.Shadow = 0f;
        datumFrame.raycastTarget = false;
        AvLay.Fill(datumFrame.rectTransform);

        datumLabel = AvText.Make(datumRoot, "Text", AvTextRole.Micro, "", TextAlignmentOptions.Center);
        datumLabel.raycastTarget = false;
        AvLay.Fill(datumLabel.rectTransform);
        datumLabel.rectTransform.offsetMin = new Vector2(8f, 0f);
        datumLabel.rectTransform.offsetMax = new Vector2(-8f, 0f);
        AvText.Fit(datumLabel, false);

        datumRoot.gameObject.SetActive(false);

        EnsureSiblingBehindPills(layer);
        Restyle();
    }

    private static void EnsureSiblingBehindPills(RectTransform layer)
    {
        if (root == null || root.parent != layer) return;
        int targetIdx = layer.childCount - 1;
        if (MfdMapControls.Root != null && MfdMapControls.Root.parent == layer)
            targetIdx = Mathf.Min(targetIdx, MfdMapControls.Root.GetSiblingIndex());
        if (targetIdx >= 0 && root.GetSiblingIndex() > targetIdx)
            root.SetSiblingIndex(targetIdx);
    }

    private static void PlaceRoot(RectTransform layer, Rect mapArea)
    {
        if (root == null || mapArea.width <= 1f || mapArea.height <= 1f) return;
        Vector2 pos = new Vector2(mapArea.x, mapArea.y - mapArea.height);
        Vector2 size = new Vector2(mapArea.width, mapArea.height);
        if (root.anchoredPosition != pos)
        {
            root.anchoredPosition = pos;
            vectorDirty = true;
        }
        if (root.sizeDelta != size)
        {
            root.sizeDelta = size;
            vectorDirty = true;
        }
        EnsureSiblingBehindPills(layer);
    }

    private static void Restyle()
    {
        Color crispInk = AvStyleHost.FuiColor("ink", AvTheme.TextInk).WithAlpha(0.90f);
        Color muted = AvStyleHost.FuiColor("ink-muted", AvTheme.Disabled);
        for (int i = 0; i < MaxEdgeStamps; i++)
        {
            if (colStamps[i] != null) colStamps[i].color = crispInk;
            if (rowStamps[i] != null) rowStamps[i].color = crispInk;
        }
        if (datumFrame != null)
        {
            Color bg = AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground).WithAlpha(0.84f);
            Color rim = AvStyleHost.FuiColor("frame", AvTheme.Frame).WithAlpha(0.72f);
            datumFrame.Paint(bg, rim);
        }
        if (datumLabel != null) datumLabel.color = muted.WithAlpha(0.95f);
    }

    private static void RebuildGeometry(DynamicMap map, bool drawing)
    {
        if (vector == null || root == null) return;
        float w = lastMapArea.width;
        float h = lastMapArea.height;
        if (w <= BezelInset * 4f || h <= BezelInset * 4f)
        {
            HideAllStamps();
            vector.Buffer.Clear();
            vector.Commit();
            return;
        }

        float x0 = BezelInset;
        float y0 = BezelInset;
        float x1 = w - BezelInset;
        float y1 = h - BezelInset;
        float bw = x1 - x0;
        float bh = y1 - y0;

        AvQuadBuffer b = vector.Buffer;
        b.Clear();

        Rgba bezelInk = AvStyleHost.FuiColor("frame", AvTheme.Frame).WithAlpha(0.45f).ToRgba();
        Rgba bracketInk = AvStyleHost.FuiColor("select", AvTheme.Accent).WithAlpha(0.65f).ToRgba();
        Rgba datumCrossInk = AvStyleHost.FuiColor("ink-dim", AvTheme.Dim).WithAlpha(0.55f).ToRgba();
        Rgba majorTickInk = AvStyleHost.FuiColor("ink-dim", AvTheme.Dim).WithAlpha(0.72f).ToRgba();
        Rgba minorTickInk = AvStyleHost.FuiColor("ink-muted", AvTheme.Disabled).WithAlpha(0.42f).ToRgba();

        // Hairline inner chart bezel
        AvStrokes.Line(b, x0, y0, x1, y0, 1f, bezelInk);
        AvStrokes.Line(b, x0, y1, x1, y1, 1f, bezelInk);
        AvStrokes.Line(b, x0, y0, x0, y1, 1f, bezelInk);
        AvStrokes.Line(b, x1, y0, x1, y1, 1f, bezelInk);

        // 4 optical corner L-brackets + datum crosshairs
        AvStrokes.Bracket(b, x0, y0, bw, bh, BracketArm, 1.5f, bracketInk);
        DrawCornerDatumCrosshair(b, x0 + 6f, y0 + 6f, datumCrossInk);
        DrawCornerDatumCrosshair(b, x1 - 6f, y0 + 6f, datumCrossInk);
        DrawCornerDatumCrosshair(b, x0 + 6f, y1 - 6f, datumCrossInk);
        DrawCornerDatumCrosshair(b, x1 - 6f, y1 - 6f, datumCrossInk);

        int activeCols = 0;
        int activeRows = 0;

        if (TryGetMapSpan(map, out float sizeX, out float sizeZ))
        {
            // Compute exclusion rectangles in collar-local coords [0..w, 0..h]
            Rect layersExcl = MfdMapControls.GetLayersCollarExclusion(h);
            Rect selectExcl = MfdMapControls.GetSelectCollarExclusion();
            Rect promptExcl = MfdMapControls.GetPromptCollarExclusion(w, h);
            Rect viewExcl = ReliefMapHud.GetViewCollarExclusion(w, h);
            Rect legendExcl = ReliefMapHud.GetLegendCollarExclusion(w);
            Rect telExcl = ReliefMapHud.GetTelemetryCollarExclusion(w);
            Rect datumExcl = datumRoot != null && datumRoot.gameObject.activeSelf
                ? new Rect(datumRoot.anchoredPosition.x - datumRoot.sizeDelta.x * 0.5f - 6f, h - DatumTopInset - DatumHeight - 4f,
                    datumRoot.sizeDelta.x + 12f, DatumHeight + 8f)
                : default;

            // Major grid lines (11 lines for 10 sectors: -0.5 .. +0.5)
            for (int i = 0; i <= 10; i++)
            {
                float wx = (-0.5f + i * 0.1f) * sizeX;
                DrawGridLineTicks(map, drawing, true, wx, sizeZ, x0, y0, x1, y1, MajorTickLen, 1.3f, majorTickInk);

                float wz = (0.5f - i * 0.1f) * sizeZ;
                DrawGridLineTicks(map, drawing, false, wz, sizeX, x0, y0, x1, y1, MajorTickLen, 1.3f, majorTickInk);
            }

            // Half-sector minor edge ticks + sector center coordinate micro-stamps
            for (int i = 0; i < 10; i++)
            {
                float wxMid = (-0.45f + i * 0.1f) * sizeX;
                int hitCountX = ProjectGridLineToEdges(map, drawing, true, wxMid, sizeZ, x0, y0, x1, y1);
                for (int k = 0; k < hitCountX; k++)
                {
                    Vector2 hp = edgeHits[k];
                    DrawEdgeTick(b, hp, x0, y0, x1, y1, MinorTickLen, 1f, minorTickInk);
                    // Top edge column letters A..J
                    if (activeCols < MaxEdgeStamps && Mathf.Abs(hp.y - y1) < 0.25f)
                    {
                        float sx = hp.x;
                        float sy = y1 - StampEdgeInset;
                        Rect stampRect = new Rect(sx - 9f, sy - 7f, 18f, 14f);
                        if (!OverlapsAny(stampRect, layersExcl, viewExcl, selectExcl, legendExcl, telExcl, promptExcl, datumExcl))
                        {
                            TMP_Text lbl = colStamps[activeCols++];
                            AvBind.Text(lbl, ColLabels[i]);
                            lbl.rectTransform.anchoredPosition = new Vector2(sx, sy);
                            AvBind.Active(lbl, true);
                        }
                    }
                }

                float wzMid = (0.45f - i * 0.1f) * sizeZ;
                int hitCountZ = ProjectGridLineToEdges(map, drawing, false, wzMid, sizeX, x0, y0, x1, y1);
                for (int k = 0; k < hitCountZ; k++)
                {
                    Vector2 hp = edgeHits[k];
                    DrawEdgeTick(b, hp, x0, y0, x1, y1, MinorTickLen, 1f, minorTickInk);
                    // Left edge row digits 0..9
                    if (activeRows < MaxEdgeStamps && Mathf.Abs(hp.x - x0) < 0.25f)
                    {
                        float sx = x0 + StampEdgeInset;
                        float sy = hp.y;
                        Rect stampRect = new Rect(sx - 9f, sy - 7f, 18f, 14f);
                        if (!OverlapsAny(stampRect, layersExcl, viewExcl, selectExcl, legendExcl, telExcl, promptExcl, datumExcl))
                        {
                            TMP_Text lbl = rowStamps[activeRows++];
                            AvBind.Text(lbl, RowLabels[i]);
                            lbl.rectTransform.anchoredPosition = new Vector2(sx, sy);
                            AvBind.Active(lbl, true);
                        }
                    }
                }
            }
        }

        for (int i = activeCols; i < MaxEdgeStamps; i++) AvBind.Active(colStamps[i], false);
        for (int i = activeRows; i < MaxEdgeStamps; i++) AvBind.Active(rowStamps[i], false);

        vector.Commit();
    }

    private static void HideAllStamps()
    {
        for (int i = 0; i < MaxEdgeStamps; i++)
        {
            AvBind.Active(colStamps[i], false);
            AvBind.Active(rowStamps[i], false);
        }
    }

    private static void DrawCornerDatumCrosshair(AvQuadBuffer b, float cx, float cy, Rgba c)
    {
        const float arm = 3f;
        AvStrokes.Line(b, cx - arm, cy, cx + arm, cy, 1f, c);
        AvStrokes.Line(b, cx, cy - arm, cx, cy + arm, 1f, c);
    }

    private static void DrawGridLineTicks(DynamicMap map, bool drawing, bool verticalWorldLine, float fixedCoord, float spanOther,
        float x0, float y0, float x1, float y1, float tickLen, float stroke, Rgba ink)
    {
        int hits = ProjectGridLineToEdges(map, drawing, verticalWorldLine, fixedCoord, spanOther, x0, y0, x1, y1);
        for (int k = 0; k < hits; k++)
            DrawEdgeTick(vector.Buffer, edgeHits[k], x0, y0, x1, y1, tickLen, stroke, ink);
    }

    private static void DrawEdgeTick(AvQuadBuffer b, Vector2 p, float x0, float y0, float x1, float y1, float len, float stroke, Rgba c)
    {
        if (Mathf.Abs(p.y - y1) < 0.25f) AvStrokes.Line(b, p.x, y1, p.x, y1 - len, stroke, c);
        else if (Mathf.Abs(p.y - y0) < 0.25f) AvStrokes.Line(b, p.x, y0, p.x, y0 + len, stroke, c);
        else if (Mathf.Abs(p.x - x0) < 0.25f) AvStrokes.Line(b, x0, p.y, x0 + len, p.y, stroke, c);
        else if (Mathf.Abs(p.x - x1) < 0.25f) AvStrokes.Line(b, x1, p.y, x1 - len, p.y, stroke, c);
    }

    private static int ProjectGridLineToEdges(DynamicMap map, bool drawing, bool verticalWorldLine, float fixedCoord, float spanOther,
        float x0, float y0, float x1, float y1)
    {
        if (!drawing)
        {
            float half = spanOther * 0.5f;
            float ax = verticalWorldLine ? fixedCoord : -half;
            float az = verticalWorldLine ? -half : fixedCoord;
            float bx = verticalWorldLine ? fixedCoord : half;
            float bz = verticalWorldLine ? half : fixedCoord;
            if (!TryProjectToCollar(map, false, ax, az, out Vector2 pA) ||
                !TryProjectToCollar(map, false, bx, bz, out Vector2 pB))
                return 0;

            return ClipInfiniteLine(pA, pB, x0, y0, x1, y1);
        }

        int n = 5;
        int valid = 0;
        for (int i = 0; i < n; i++)
        {
            float t = -0.5f + i * 0.25f;
            float wx = verticalWorldLine ? fixedCoord : t * spanOther;
            float wz = verticalWorldLine ? t * spanOther : fixedCoord;
            if (!TryProjectToCollar(map, true, wx, wz, out samplePts[valid])) continue;
            valid++;
        }
        if (valid < 2) return 0;

        int hits = 0;
        // Crossing segments against bezel box
        for (int i = 0; i < valid - 1 && hits < 4; i++)
        {
            Vector2 a = samplePts[i], b = samplePts[i + 1];
            if (ClipSegment(a, b, x0, y0, x1, y1, out Vector2 c0, out Vector2 c1))
            {
                if (IsOnBezel(c0, x0, y0, x1, y1)) hits = AppendUniqueHit(c0, hits);
                if (hits < 4 && IsOnBezel(c1, x0, y0, x1, y1)) hits = AppendUniqueHit(c1, hits);
            }
        }

        // When zoomed out, the map ends inside the viewport: extend end rays out to the bezel edges.
        if (hits < 2 && InsideBox(samplePts[0], x0, y0, x1, y1))
        {
            if (RaycastBoxEdge(samplePts[1], samplePts[0] - samplePts[1], x0, y0, x1, y1, out Vector2 edgePt))
                hits = AppendUniqueHit(edgePt, hits);
        }
        if (hits < 2 && InsideBox(samplePts[valid - 1], x0, y0, x1, y1))
        {
            if (RaycastBoxEdge(samplePts[valid - 2], samplePts[valid - 1] - samplePts[valid - 2], x0, y0, x1, y1, out Vector2 edgePt))
                hits = AppendUniqueHit(edgePt, hits);
        }
        return hits;
    }

    private static int AppendUniqueHit(Vector2 pt, int count)
    {
        for (int i = 0; i < count; i++)
            if ((edgeHits[i] - pt).sqrMagnitude < 1f) return count;
        if (count < edgeHits.Length) edgeHits[count++] = pt;
        return count;
    }

    private static bool TryProjectToCollar(DynamicMap map, bool drawing, float worldX, float worldZ, out Vector2 collarPos)
    {
        collarPos = default;
        if (map == null || map.mapImage == null || root == null) return false;
        Vector2 imageLocal;
        if (drawing)
        {
            if (!MfdTerrainRelief.TryProject(worldX, worldZ, default, out imageLocal)) return false;
        }
        else
        {
            if (map.mapDisplayFactor <= 0f) return false;
            imageLocal = new Vector2(worldX, worldZ) * map.mapDisplayFactor;
        }

        Vector3 worldPt = map.mapImage.transform.TransformPoint(new Vector3(imageLocal.x, imageLocal.y, 0f));
        Vector3 localPt = root.InverseTransformPoint(worldPt);
        collarPos = new Vector2(localPt.x, localPt.y);
        return float.IsFinite(collarPos.x) && float.IsFinite(collarPos.y);
    }

    private static bool TryGetMapSpan(DynamicMap map, out float sizeX, out float sizeZ)
    {
        if (MfdTerrainRelief.TryMapSpanMeters(out sizeX, out sizeZ) && sizeX > 1f && sizeZ > 1f)
            return true;
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        MapSettings ms = level != null ? level.LoadedMapSettings : null;
        if (ms != null && ms.MapSize.x > 1f && ms.MapSize.y > 1f)
        {
            sizeX = ms.MapSize.x;
            sizeZ = ms.MapSize.y;
            return true;
        }
        if (map != null && map.mapDimension > 1f)
        {
            sizeX = sizeZ = map.mapDimension;
            return true;
        }
        sizeX = sizeZ = 0f;
        return false;
    }

    private static int ClipInfiniteLine(Vector2 a, Vector2 b, float x0, float y0, float x1, float y1)
    {
        float dx = b.x - a.x, dy = b.y - a.y;
        if (dx * dx + dy * dy < 1e-4f) return 0;
        float tMin = -1e6f, tMax = 1e6f;
        if (!ClipTest(-dx, a.x - x0, ref tMin, ref tMax)) return 0;
        if (!ClipTest(dx, x1 - a.x, ref tMin, ref tMax)) return 0;
        if (!ClipTest(-dy, a.y - y0, ref tMin, ref tMax)) return 0;
        if (!ClipTest(dy, y1 - a.y, ref tMin, ref tMax)) return 0;
        if (tMin > tMax) return 0;
        edgeHits[0] = new Vector2(a.x + tMin * dx, a.y + tMin * dy);
        edgeHits[1] = new Vector2(a.x + tMax * dx, a.y + tMax * dy);
        return (edgeHits[0] - edgeHits[1]).sqrMagnitude >= 1f ? 2 : 1;
    }

    private static bool ClipSegment(Vector2 a, Vector2 b, float x0, float y0, float x1, float y1, out Vector2 c0, out Vector2 c1)
    {
        c0 = a; c1 = b;
        float dx = b.x - a.x, dy = b.y - a.y;
        float tMin = 0f, tMax = 1f;
        if (!ClipTest(-dx, a.x - x0, ref tMin, ref tMax)) return false;
        if (!ClipTest(dx, x1 - a.x, ref tMin, ref tMax)) return false;
        if (!ClipTest(-dy, a.y - y0, ref tMin, ref tMax)) return false;
        if (!ClipTest(dy, y1 - a.y, ref tMin, ref tMax)) return false;
        if (tMin > tMax) return false;
        c0 = new Vector2(a.x + tMin * dx, a.y + tMin * dy);
        c1 = new Vector2(a.x + tMax * dx, a.y + tMax * dy);
        return true;
    }

    private static bool RaycastBoxEdge(Vector2 origin, Vector2 dir, float x0, float y0, float x1, float y1, out Vector2 hit)
    {
        hit = default;
        if (dir.sqrMagnitude < 1e-4f) return false;
        float tMin = 0f, tMax = 1e6f;
        if (!ClipTest(-dir.x, origin.x - x0, ref tMin, ref tMax)) return false;
        if (!ClipTest(dir.x, x1 - origin.x, ref tMin, ref tMax)) return false;
        if (!ClipTest(-dir.y, origin.y - y0, ref tMin, ref tMax)) return false;
        if (!ClipTest(dir.y, y1 - origin.y, ref tMin, ref tMax)) return false;
        if (tMax < 0f || tMax > 1e5f) return false;
        hit = origin + dir * tMax;
        return true;
    }

    private static bool ClipTest(float p, float q, ref float tMin, ref float tMax)
    {
        if (Mathf.Abs(p) < 1e-6f) return q >= 0f;
        float r = q / p;
        if (p < 0f)
        {
            if (r > tMax) return false;
            if (r > tMin) tMin = r;
        }
        else
        {
            if (r < tMin) return false;
            if (r < tMax) tMax = r;
        }
        return true;
    }

    private static bool InsideBox(Vector2 p, float x0, float y0, float x1, float y1) =>
        p.x > x0 + 0.5f && p.x < x1 - 0.5f && p.y > y0 + 0.5f && p.y < y1 - 0.5f;

    private static bool IsOnBezel(Vector2 p, float x0, float y0, float x1, float y1) =>
        Mathf.Abs(p.x - x0) < 0.25f || Mathf.Abs(p.x - x1) < 0.25f ||
        Mathf.Abs(p.y - y0) < 0.25f || Mathf.Abs(p.y - y1) < 0.25f;

    private static bool OverlapsAny(Rect r, Rect a, Rect b, Rect c, Rect d, Rect e, Rect f, Rect g) =>
        Overlaps(r, a) || Overlaps(r, b) || Overlaps(r, c) || Overlaps(r, d) || Overlaps(r, e) || Overlaps(r, f) || Overlaps(r, g);

    private static bool Overlaps(Rect a, Rect b) =>
        b.width > 0f && b.height > 0f && a.Overlaps(b);

    private static void UpdateDatumStamp(bool drawing, bool forceLayout)
    {
        if (datumRoot == null || datumLabel == null) return;
        bool pickerBusy = MapPicker.IsBusy;
        if (pickerBusy || !DynamicMap.mapMaximized)
        {
            if (AvBind.Active(datumRoot, false)) vectorDirty = true;
            lastDatumPickerBusy = pickerBusy;
            return;
        }

        string mapLabel = MfdTerrainRelief.ActiveMapLabel ?? "THEATER";
        bool topDown = !drawing || ReliefNavigator.IsTopDown;
        int yawDeg = drawing ? (((Mathf.RoundToInt(MfdTerrainRelief.Yaw) % 360) + 360) % 360) : 0;
        int pitchDeg = drawing && !topDown ? Mathf.RoundToInt(MfdTerrainRelief.Pitch) : -1;
        int peakM = Mathf.Max(0, Mathf.RoundToInt(MfdTerrainRelief.PeakElevationMeters));

        bool changed = forceLayout ||
            drawing != lastDatumDrawing ||
            topDown != lastDatumTopDown ||
            pickerBusy != lastDatumPickerBusy ||
            yawDeg != lastDatumYaw ||
            pitchDeg != lastDatumPitch ||
            peakM != lastDatumPeak ||
            !string.Equals(mapLabel, lastDatumMapLabel, StringComparison.Ordinal);

        if (changed)
        {
            lastDatumDrawing = drawing;
            lastDatumTopDown = topDown;
            lastDatumPickerBusy = pickerBusy;
            lastDatumYaw = yawDeg;
            lastDatumPitch = pitchDeg;
            lastDatumPeak = peakM;
            lastDatumMapLabel = mapLabel;

            int at = 0;
            at = AvNumFormat.Append(datumBuf, at, "CHART · ");
            at = AvNumFormat.Append(datumBuf, at, mapLabel);
            if (drawing && !topDown)
            {
                at = AvNumFormat.Append(datumBuf, at, " · 3D ");
                at = AvNumFormat.Write(datumBuf, at, pitchDeg, 0);
                at = AvNumFormat.Append(datumBuf, at, "° · HDG ");
                if (yawDeg < 100 && at < datumBuf.Length) datumBuf[at++] = '0';
                if (yawDeg < 10 && at < datumBuf.Length) datumBuf[at++] = '0';
                at = AvNumFormat.Write(datumBuf, at, yawDeg, 0);
                at = AvNumFormat.Append(datumBuf, at, "° · PK ");
                at = AvNumFormat.Write(datumBuf, at, peakM, 0);
                at = AvNumFormat.Append(datumBuf, at, "M");
            }
            else
            {
                at = AvNumFormat.Append(datumBuf, at, " · ORTHO N-UP");
                if (drawing && peakM > 0)
                {
                    at = AvNumFormat.Append(datumBuf, at, " · PK ");
                    at = AvNumFormat.Write(datumBuf, at, peakM, 0);
                    at = AvNumFormat.Append(datumBuf, at, "M");
                }
            }

            if (AvBind.Chars(datumLabel, datumBuf, at, ref lastDatumHash))
                lastDatumW = Mathf.Clamp(Mathf.Ceil(AvText.Width(datumLabel)) + 20f, 180f, 420f);
        }

        float mapW = lastMapArea.width;
        float mapH = lastMapArea.height;
        float w = lastDatumW > 0f ? lastDatumW : 260f;
        float leftLimit = 12f + MfdMapControls.LayersWidth + 10f;
        float rightLimit = mapW - 12f - ReliefMapHud.ViewWidth - 10f;
        float slotW = rightLimit - leftLimit;
        bool fitsBetweenPills = slotW >= w;

        if (!fitsBetweenPills)
        {
            if (AvBind.Active(datumRoot, false)) vectorDirty = true;
            return;
        }

        if (AvBind.Active(datumRoot, true)) vectorDirty = true;
        float centerX = (leftLimit + rightLimit) * 0.5f;
        Vector2 pos = new Vector2(centerX, mapH - DatumTopInset);
        Vector2 size = new Vector2(w, DatumHeight);
        if (datumRoot.anchoredPosition != pos)
        {
            datumRoot.anchoredPosition = pos;
            vectorDirty = true;
        }
        if (datumRoot.sizeDelta != size)
        {
            datumRoot.sizeDelta = size;
            vectorDirty = true;
        }
    }

    private static void AnchorCenter(RectTransform rt, float w, float h)
    {
        rt.anchorMin = rt.anchorMax = Vector2.zero;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(w, h);
        rt.localScale = Vector3.one;
    }
}
