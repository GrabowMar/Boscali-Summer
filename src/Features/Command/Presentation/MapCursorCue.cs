using TMPro;
using UnityEngine;
using BoscaliSummer.Features.Command;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Runtime;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// Draws the hints beside the mouse on the big map: the label saying what a click does, brackets on the hovered contact,
/// the ruler line from the range mark, and the growing selection circle.
/// </summary>
internal static class MapCursorCue
{
    private const float PillHeight = 22f;
    private const float RulerLabelHeight = 22f;

    private static RectTransform host;
    private static AvVector vector;
    private static RectTransform pillRect;
    private static AvFrame pillFrame;
    private static TMP_Text pillText;
    private static RectTransform rulerRect;
    private static AvFrame rulerFrame;
    private static TMP_Text rulerText;
    private static string lastPill = "", lastRuler = "";
    private static Color lastPillTone, lastRulerTone;
    private static RectTransform cachedViewport;
    private static Canvas cachedCanvas;
    private static int lastDistance;
    private static string distanceLabel;
    internal static bool AreaVisible { get; private set; }

    internal static void Tick(DynamicMap map)
    {
        AreaVisible = false;
        if (map == null || !DynamicMap.mapMaximized || map.mapBackground == null)
        {
            Hide();
            return;
        }
        RectTransform viewport = map.mapBackground.rectTransform;
        // SatelliteOverlay.Attach keeps its opaque terrain above all native viewport children.
        // Draw inside its contact canvas, after the symbols, so the preview cannot sit under the map.
        SatelliteOverlay satellite = MfdTerrainRelief.IsDrawing ? SatelliteOverlay.Active : null;
        RectTransform chrome = satellite != null ? satellite.rectTransform : MapSelectionDeck.ChromeLayer(viewport);
        if (chrome == null) { Hide(); return; }
        if (host == null || host.parent != chrome) Build(chrome);
        if (SelectionArea.Tracking && host.GetSiblingIndex() != chrome.childCount - 1) host.SetAsLastSibling();
        AvBind.Active(host, true);

        AvQuadBuffer b = vector.Buffer;
        b.Clear();

        if (cachedViewport != viewport || cachedCanvas == null)
        {
            cachedViewport = viewport;
            cachedCanvas = viewport.GetComponentInParent<Canvas>();
        }
        Camera uiCam = MapUiPointer.UiCamera(cachedCanvas);
        Rect bounds = viewport.rect;
        Vector2 mouseScreen = Input.mousePosition;
        bool hasMouse = RectTransformUtility.ScreenPointToLocalPointInRectangle(viewport, mouseScreen, uiCam, out Vector2 mouseLocal);

        Color accent = AvStyleHost.FuiColor("select", AvTheme.Accent);
        Color warn = AvStyleHost.FuiColor("caution", AvTheme.Warning);
        Color friendly = AvStyleHost.FuiColor("friendly", AvTheme.Friendly);
        Color ink = AvStyleHost.FuiColor("ink", AvTheme.TextPrimary);

        if (SelectionArea.Tracking)
        {
            AvBind.Active(rulerRect, false);
            Vector2 origin = new Vector2((float)SelectionArea.X, (float)SelectionArea.Z);
            if (!TryProjectWorld(map, viewport, new GlobalPosition(origin.x, 0f, origin.y), out Vector2 anchor) ||
                !bounds.Contains(anchor) || !host.gameObject.activeInHierarchy)
            {
                SelectionArea.Cancel();
                Hide();
                return;
            }
            if (SelectionArea.Previewing) DrawArea(map, viewport, b, bounds, origin, anchor, accent);
            PlaceBadge(pillRect, pillFrame, pillText, ref lastPill, ref lastPillTone,
                bounds, anchor + new Vector2(18f, -18f), AreaLabel(), accent, ink, PillHeight, centered: false);
            vector.Commit();
            AreaVisible = SelectionArea.Previewing;
            return;
        }

        bool showCue = CommandSettings.Current?.MapCursor?.Value != false;

        if (showCue && MapCursor.OverMap && !ReliefNavigator.Turning && !ReliefNavigator.Grabbing &&
            MfdMapInteractions.BoxDragging == MapBoxMode.None && !MapPicker.IsBusy)
        {
            UnitMapIcon contact = MapCursor.HoveredContact; // airfields ring themselves
            if (contact != null && contact.iconImage != null &&
                ToHost(viewport, uiCam, contact.iconImage.transform.position, out Vector2 iconPos))
            {
                bool selected = map.selectedIcons != null && map.selectedIcons.Contains(contact);
                Color bracketInk = selected ? warn : accent;
                DrawBrackets(b, bounds, iconPos, 15f, 5.5f, 1.8f, bracketInk);
            }
        }

        if (ReliefNavigator.Turning && MfdTerrainRelief.IsDrawing &&
            MfdTerrainRelief.TryProjectModel(ReliefNavigator.OrbitAnchor, out Vector2 pivot))
        {
            float px = pivot.x - bounds.xMin, py = pivot.y - bounds.yMin;
            Rgba ringInk = accent.WithAlpha(.9f).ToRgba();
            AvStrokes.Ring(b, px, py, 12f, 24, 1.6f, ringInk);
            AvStrokes.DashedRing(b, px, py, 20f, 12, .5f, 1.2f, accent.WithAlpha(.55f).ToRgba());
            AvStrokes.Line(b, px - 16f, py, px - 8f, py, 1.4f, ringInk);
            AvStrokes.Line(b, px + 8f, py, px + 16f, py, 1.4f, ringInk);
            AvStrokes.Line(b, px, py - 16f, px, py - 8f, 1.4f, ringInk);
            AvStrokes.Line(b, px, py + 8f, px, py + 16f, 1.4f, ringInk);
        }

        bool rulerShown = false;
        if (MfdMapInteractions.Mark.HasValue && MapCursor.OverMap && hasMouse &&
            !ReliefNavigator.Turning && !ReliefNavigator.Grabbing &&
            TryProjectWorld(map, viewport, MfdMapInteractions.Mark.Value, out Vector2 markLocal) &&
            map.TryGetCursorCoordinates(out GlobalPosition ground))
        {
            Vector2 a = new Vector2(markLocal.x - bounds.xMin, markLocal.y - bounds.yMin);
            Vector2 c = new Vector2(mouseLocal.x - bounds.xMin, mouseLocal.y - bounds.yMin);
            if ((c - a).sqrMagnitude > 144f)
            {
                AvStrokes.DashedLine(b, a.x, a.y, c.x, c.y, 7f, 5f, 1.5f, accent.WithAlpha(.78f).ToRgba());
                AvStrokes.Ring(b, c.x, c.y, 4.5f, 12, 1.4f, accent.ToRgba());
                string leg = MfdMapInteractions.LegText(MfdMapInteractions.Mark.Value, ground);
                PlaceBadge(rulerRect, rulerFrame, rulerText, ref lastRuler, ref lastRulerTone,
                    bounds, (markLocal + mouseLocal) * .5f, leg, accent, ink, RulerLabelHeight, centered: true);
                rulerShown = true;
            }
        }
        AvBind.Active(rulerRect, rulerShown);

        bool pillShown = false;
        if (showCue && hasMouse)
        {
            string label = ResolvePill(map, accent, warn, friendly, out Color pillTone);
            if (!string.IsNullOrEmpty(label))
            {
                PlaceBadge(pillRect, pillFrame, pillText, ref lastPill, ref lastPillTone,
                    bounds, mouseLocal + new Vector2(18f, -18f), label, pillTone, ink, PillHeight, centered: false);
                pillShown = true;
            }
        }
        AvBind.Active(pillRect, pillShown);

        vector.Commit();
    }

    private static string AreaLabel()
    {
        if (!SelectionArea.Previewing) return "Hold for area";
        int step = SelectionArea.Radius < 1000f ? 10 : 100;
        int metres = Mathf.RoundToInt(SelectionArea.Radius / step) * step;
        if (metres != lastDistance)
        {
            lastDistance = metres;
            string distance = metres < 1000 ? metres + " m" : AvNum.Fixed(metres * .001f, 1) + " km";
            distanceLabel = MfdStrings.Map.ReleaseToAdd(distance);
        }
        return distanceLabel;
    }

    private static void DrawArea(DynamicMap map, RectTransform viewport, AvQuadBuffer b, Rect bounds,
        Vector2 origin, Vector2 anchor, Color accent)
    {
        RectTransform sheet = MfdTerrainRelief.MapImageRect(map.mapImage);
        Matrix4x4 toLocal = viewport.worldToLocalMatrix * sheet.localToWorldMatrix;
        Rgba stroke = accent.ToRgba();
        Rgba casing = AvStyleHost.FuiColor("ground", AvTheme.Ground).WithAlpha(.9f).ToRgba();
        const int steps = 72;
        bool started = false;
        Vector2 previous = default;
        for (int i = 0; i <= steps; i++)
        {
            float angle = (2f * Mathf.PI / steps) * i;
            Vector2 point = origin + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * SelectionArea.Radius;
            if (MfdTerrainRelief.IsDrawing)
            {
                if (!MfdTerrainRelief.TryProject(point.x, point.y, default, out point))
                {
                    started = false;
                    continue;
                }
            }
            else point *= map.mapDisplayFactor;
            Vector2 next = toLocal.MultiplyPoint3x4(point);
            Vector2 a = previous, end = next;
            if (started && SatelliteInk.ClipSegment(bounds, ref a, ref end))
            {
                a -= bounds.min;
                end -= bounds.min;
                AvStrokes.Line(b, a.x, a.y, end.x, end.y, 3.8f, casing);
                AvStrokes.Line(b, a.x, a.y, end.x, end.y, 1.8f, stroke);
            }
            started = true;
            previous = next;
        }
        Vector2 center = anchor - bounds.min;
        AvStrokes.Ring(b, center.x, center.y, 4f, 12, 3f, casing);
        AvStrokes.Ring(b, center.x, center.y, 4f, 12, 1.5f, stroke);
    }

    private static string ResolvePill(DynamicMap map, Color accent, Color warn, Color friendly, out Color tone)
    {
        tone = accent;
        MapBoxMode dragging = MfdMapInteractions.BoxDragging;
        if (dragging != MapBoxMode.None)
        {
            tone = dragging == MapBoxMode.Drop ? warn : accent;
            int n = MfdMapInteractions.PreviewBoxCount(map, MfdMapInteractions.CurrentBoxScreenRect, dragging);
            return dragging == MapBoxMode.Drop ? MfdStrings.Map.BoxDrop(n) : MfdStrings.Map.BoxAdd(n);
        }
        if (ReliefNavigator.Grabbing || ReliefNavigator.Turning) return null;
        if (!MapCursor.OverMap) return null;
        if (MapPicker.IsBusy)
        {
            tone = warn;
            string prompt = MapPicker.Prompt ?? MfdStrings.Map.ArmedTool;
            int dot = prompt.IndexOf('\u00b7');
            if (dot < 0) dot = prompt.IndexOf(" - ", System.StringComparison.Ordinal);
            string shortVerb = dot > 0 ? prompt.Substring(0, dot).Trim() : prompt;
            if (shortVerb.Length > 20) shortVerb = shortVerb.Substring(0, 20);
            return MfdStrings.Map.RightPlaces(MfdStrings.Show(shortVerb));
        }
        if (MfdTerrainRelief.IsDrawing && (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)))
            return "Alt+drag: orbit and tilt";
        MapBoxMode box = MfdMapInteractions.BoxModeNow();
        if (box != MapBoxMode.None)
        {
            tone = box == MapBoxMode.Drop ? warn : accent;
            return box == MapBoxMode.Drop ? "Drag: box drop" : "Drag: box add";
        }

        MapRightClick right = MfdMapInteractions.RightRule(map, MapCursor.HoveredContact != null);
        UnitMapIcon contact = MapCursor.HoveredContact;
        if (contact != null)
        {
            bool selected = map.selectedIcons != null && map.selectedIcons.Contains(contact);
            bool adds = CommandSettings.Current?.MapClickAdds?.Value != false ||
                MfdMapInteractions.ShiftHeld() || MfdMapInteractions.ControlHeld();
            if (selected && adds) { tone = warn; return "LMB: drop - RMB: menu"; }
            return adds ? "LMB: add - RMB: menu" : "LMB: select - RMB: menu";
        }
        AirbaseMapIcon airfield = MapCursor.HoveredAirbase;
        if (airfield != null) return AirfieldPill(map, airfield.airbase, warn, ref tone);
        if (SectorMapController.TryGetHoveredGroupSummary(out string grpName, out int grpAlive, out int grpMax))
        {
            tone = friendly;
            return grpName + " (" + grpAlive.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/" + grpMax.ToString(System.Globalization.CultureInfo.InvariantCulture) + ") - LMB select";
        }
        if (SectorMapController.TryGetHoveredSectorSummary(out _, out string secName, out int secCash, out bool secOurs, out bool hasGroups))
        {
            if (hasGroups)
            {
                tone = secOurs ? friendly : warn;
                return "RMB: menu - " + (secOurs ? MfdStrings.StrPanel.CtrlQuickGarrison : MfdStrings.StrPanel.CtrlQuickAttack) + " " + secName;
            }
            tone = secOurs ? friendly : accent;
            return secName + " (+$" + secCash.ToString(System.Globalization.CultureInfo.InvariantCulture) + "M) - " + MfdStrings.Chrome.CtxHintSelect;
        }
        if (right == MapRightClick.Wing) { tone = friendly; return "RMB: move wing"; }
        if (right == MapRightClick.Native) { tone = friendly; return "RMB: waypoint"; }
        return null;
    }

    private static string AirfieldPill(DynamicMap map, Airbase field, Color warn, ref Color tone)
    {
        if (!AirfieldState.Picking(map)) return "LMB: select - RMB: menu";
        AirfieldUse use = AirfieldState.Use(field, map.HQ);
        if (AirfieldLook.Usable(use)) return "LMB: fly from here - RMB: menu";
        tone = warn;
        return use switch
        {
            AirfieldUse.NoAircraft => "No aircraft here - RMB: menu",
            AirfieldUse.NoHangars => "No hangars left - RMB: menu",
            _ => "Out of action - RMB: menu"
        };
    }

    private static void DrawBrackets(AvQuadBuffer b, Rect bounds, Vector2 local, float half, float arm, float stroke, Color color)
    {
        float cx = local.x - bounds.xMin, cy = local.y - bounds.yMin;
        AvStrokes.Bracket(b, cx - half, cy - half, half * 2f, half * 2f, arm, stroke, color.ToRgba());
    }

    private static bool ToHost(RectTransform viewport, Camera uiCam, Vector3 worldPos, out Vector2 local)
    {
        Vector2 screen = RectTransformUtility.WorldToScreenPoint(uiCam, worldPos);
        return RectTransformUtility.ScreenPointToLocalPointInRectangle(viewport, screen, uiCam, out local) &&
            viewport.rect.Contains(local);
    }

    private static bool TryProjectWorld(DynamicMap map, RectTransform viewport, GlobalPosition world, out Vector2 local)
    {
        local = default;
        RectTransform sheet = MfdTerrainRelief.MapImageRect(map.mapImage);
        if (sheet == null) return false;
        Vector2 sheetPoint;
        if (MfdTerrainRelief.IsDrawing)
        {
            if (!MfdTerrainRelief.TryProject(world.x, world.z, sheet.rect, out sheetPoint)) return false;
        }
        else if (map.mapDisplayFactor > 0f)
        {
            sheetPoint = new Vector2(world.x, world.z) * map.mapDisplayFactor;
        }
        else return false;
        Vector3 p = viewport.InverseTransformPoint(sheet.TransformPoint(sheetPoint));
        local = (Vector2)p;
        return true;
    }

    private static void PlaceBadge(RectTransform rect, AvFrame frame, TMP_Text text,
        ref string lastText, ref Color lastTone, Rect bounds, Vector2 targetLocal, string value,
        Color border, Color ink, float height, bool centered)
    {
        AvBind.Active(rect, true);
        float w = rect.sizeDelta.x;
        if (value != lastText)
        {
            lastText = value;
            AvText.Set(text, value);
            w = Mathf.Clamp(Mathf.Ceil(AvText.Width(text)) + 14f, 44f, 310f);
            Vector2 nextSize = new Vector2(w, height);
            if (rect.sizeDelta != nextSize) rect.sizeDelta = nextSize;
            // The frame already stretches to its parent. A second size delta doubles
            // the plate and obscures other map symbols around the selected point.
        }
        if (lastTone != border)
        {
            lastTone = border;
            frame.Paint(AvStyleHost.FuiColor("ground", AvTheme.Ground).WithAlpha(.90f), border.WithAlpha(.85f));
            text.color = ink;
        }
        else if (text.color != ink)
        {
            text.color = ink;
        }
        float x = centered ? targetLocal.x - w * .5f : targetLocal.x;
        float y = centered ? targetLocal.y + height * .5f : targetLocal.y;
        x = Mathf.Clamp(x, bounds.xMin + 6f, bounds.xMax - w - 6f);
        y = Mathf.Clamp(y, bounds.yMin + height + 6f, bounds.yMax - 6f);
        Vector2 nextPos = new Vector2(x, y);
        if (rect.anchoredPosition != nextPos) rect.anchoredPosition = nextPos;
    }

    private static void Build(RectTransform chrome)
    {
        Reset();
        host = AvLay.Child(chrome, "NOAvionics.CursorCue");
        AvLay.Fill(host);
        if (!MfdTerrainRelief.IsDrawing) host.SetAsFirstSibling();

        vector = AvVector.Create(host, "Vector", 256, 1.2f, .22f);

        MakeBadge(host, "Pill", 120f, PillHeight, out pillRect, out pillFrame, out pillText);
        MakeBadge(host, "RulerLabel", 110f, RulerLabelHeight, out rulerRect, out rulerFrame, out rulerText);
        pillRect.gameObject.SetActive(false);
        rulerRect.gameObject.SetActive(false);
    }

    private static void MakeBadge(RectTransform parent, string name, float width, float height,
        out RectTransform rect, out AvFrame frame, out TMP_Text text)
    {
        rect = AvLay.Child(parent, name);
        rect.anchorMin = rect.anchorMax = new Vector2(.5f, .5f);
        rect.pivot = new Vector2(0f, 1f);
        rect.sizeDelta = new Vector2(width, height);

        frame = AvFrame.Add(rect, "Back", AvChamfer.Diagonal(3f));
        AvLay.Fill(frame.rectTransform);
        frame.Stroke = 1f;
        frame.raycastTarget = false;

        text = AvText.Make(rect, "Text", AvTextRole.Micro, "", TextAlignmentOptions.Center);
        AvLay.Fill(text.rectTransform);
        text.raycastTarget = false;
        AvText.Fit(text, false);
    }

    internal static void Hide()
    {
        AreaVisible = false;
        AvBind.Active(host, false);
        AvBind.Active(pillRect, false);
        AvBind.Active(rulerRect, false);
        lastPill = lastRuler = "";
    }

    internal static void Reset()
    {
        AreaVisible = false;
        if (host != null) { host.gameObject.SetActive(false); Object.Destroy(host.gameObject); }
        host = null;
        vector = null;
        pillRect = rulerRect = null;
        pillFrame = rulerFrame = null;
        pillText = rulerText = null;
        lastPill = lastRuler = "";
        lastPillTone = lastRulerTone = default;
        cachedViewport = null;
        cachedCanvas = null;
    }
}
