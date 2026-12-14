using System;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

// Compact bottom relief chart bar: mode tabs (Tactical / Logistics / OPS), live readout, and camera navigation tools.
internal static class SatelliteConsole
{
    private static readonly (AvIcon icon, string label)[] Modes =
    {
        (AvIcon.Map2, MfdStrings.Map.TacticalMap),
        (AvIcon.Truck, MfdStrings.Map.LogisticsMap),
        (AvIcon.CallDown, MfdStrings.Operations.OpsUpper),
    };

    private static readonly AvControl[] navigation = new AvControl[6];
    private static RectTransform root, body;
    private static AvFrame surface, navigationWell;
    private static AvTabBar tabs;
    private static SatelliteMapReadout readout;
    private static SatelliteMode? shown;
    private static bool picking;
    private static int styleGeneration = -1;
    private static float width, height, nextRead;
    private const float Inset = 4f, Gap = 4f, Row = AvTabBar.TabHeight;
    private const float Stacked = 570f, ShortReadout = 854f;

    private static float HeaderHeight(float w) => w < Stacked ? 2f * Row + Gap :
        w < ShortReadout ? Row + 19f : Row;

    internal static int ModeCount => Modes.Length;
    internal static string Title(SatelliteMode mode) => Modes[(int)mode].label;
    internal static AvIcon Icon(SatelliteMode mode) => Modes[(int)mode].icon;

    internal static float Height(float width, float pixelsPerUnit)
    {
        float s = Mathf.Clamp(1f / Mathf.Max(.1f, pixelsPerUnit), 1f, 1.6f);
        float w = width / s;
        return s * (2f * Inset + HeaderHeight(w));
    }

    internal static void Layout(Canvas canvas, Rect band)
    {
        if (canvas == null || band.height < 1f) { Hide(); return; }
        if (root == null || root.parent != canvas.transform) Build((RectTransform)canvas.transform);
        root.anchorMin = root.anchorMax = new Vector2(.5f, .5f);
        root.pivot = new Vector2(0, 1);
        root.anchoredPosition = new Vector2(band.x, band.y);
        root.sizeDelta = band.size;
        float scale = MfdLayout.ChartTextScale(canvas);
        width = band.width / scale;
        height = band.height / scale;
        AvLay.Place(body, 0, 0, width, height);
        body.localScale = new Vector3(scale, scale, 1);
        shown = null;
        Sync();
    }

    private static void Build(RectTransform canvas)
    {
        Reset();
        root = AvLay.Child(canvas, "NOAvionics.SatelliteConsole");
        AvLay.Nest(root, true);
        surface = MfdChromeLay.SmokedGlass(root, "Surface");
        AvLay.Fill(surface.rectTransform);
        surface.raycastTarget = true;
        MapUiPointer.Register(root);
        body = AvLay.Child(root, "Chart controls");
        tabs = new AvTabBar(body, Modes, i =>
        {
            var mode = (SatelliteMode)i;
            SatelliteOverlay.SetMode(mode);
            if (mode == SatelliteMode.Ops) SatelliteOverlay.SetOpsMask(15);
            Sync();
        });
        tabs.SetTip(0, "View the terrain, units and control boundaries.");
        tabs.SetTip(1, "Inspect resource deposits, industry, supply links and transport routes.");
        tabs.SetTip(2, "View all active operations on the map.");
        readout = new SatelliteMapReadout(body);

        navigationWell = AvFrame.Add(body, "View tools", default);
        navigationWell.Stroke = 0f;
        navigation[0] = Button(body, "", AvIcon.ArrowUp, ReliefNavigator.North);
        navigation[1] = Button(body, "", AvIcon.Map2, ReliefNavigator.TogglePerspective);
        navigation[2] = Button(body, "", AvIcon.Maximize, ReliefNavigator.Fit);
        navigation[3] = Button(body, "", AvIcon.CurrentLocation, ReliefNavigator.ToggleFollow);
        navigation[4] = Button(body, "", AvIcon.Minus, () => ReliefMapHud.StepZoom(1f / 1.5f));
        navigation[5] = Button(body, "", AvIcon.Plus, () => ReliefMapHud.StepZoom(1.5f));
        string[] names =
        {
            MfdStrings.Map.NorthUp, MfdStrings.Map.TiltView, MfdStrings.Map.FitTheatre,
            MfdStrings.Map.FollowAircraft, MfdStrings.Map.ZoomOutLabel, MfdStrings.Map.ZoomInLabel
        };
        for (int i = 0; i < navigation.Length; i++)
        {
            navigation[i].Rect.name = names[i];
            AvTip.Set(navigation[i].Rect, names[i]);
            navigation[i].Flat = true;
            navigation[i].SetGlyphSize(17f);
        }
    }

    private static AvControl Button(RectTransform parent, string label, AvIcon icon, Action click)
    {
        var control = AvControl.Make(parent, new AvControl.Spec(label, click, AvButtonStyle.Default, icon));
        control.SingleLine();
        control.SetLabelRole(AvTextRole.Prose);
        control.SetGlyphSize(15f);
        return control;
    }

    private static void Arrange(SatelliteMode mode)
    {
        shown = mode;
        picking = MapPicker.IsBusy;
        nextRead = 0f;
        float usable = Mathf.Max(1f, width - Inset * 2f);
        float top = Inset;
        bool stacked = width < Stacked;
        float navW = Mathf.Min(width >= ShortReadout ? 212f : 182f, usable * .48f);
        float maxTabW = stacked ? usable : Mathf.Max(160f, usable - navW - Gap * 2f);
        float tabW = Mathf.Min(width >= ShortReadout ? 316f : 280f, maxTabW);
        tabs.Place(new AvSlot(Inset, top, tabW, Row));
        if (tabs.Selected != (int)mode) tabs.Select((int)mode, false);

        float navX = width - Inset - navW;
        float navY = stacked ? top + Row + Gap : top;
        AvLay.Place(navigationWell.rectTransform, navX, navY, navW, Row);
        float navSlot = (navW - 5f * Gap - Gap) / navigation.Length;
        for (int i = 0; i < navigation.Length; i++)
            AvLay.Place(navigation[i].Rect, navX + i * (navSlot + Gap) + (i >= 4 ? Gap : 0), navY, navSlot, Row);

        bool secondLine = width < ShortReadout;
        float readX = secondLine ? Inset + 4f : Inset + tabW + 12f;
        float readEnd = secondLine && !stacked ? width - Inset : navX - Gap;
        float readY = secondLine ? top + Row + (stacked ? Gap : 0f) : top;
        float readHeight = secondLine && !stacked ? 19f : Row;
        AvLay.Place(readout.Text, readX, readY, Mathf.Max(1f, readEnd - readX), readHeight);
    }

    internal static void Sync()
    {
        if (root == null) return;
        AvBind.Active(root, true);
        var mode = SatelliteOverlay.Mode;
        if (shown != mode || picking != MapPicker.IsBusy) Arrange(mode);
        if (styleGeneration != AvStyleHost.FuiGeneration)
        {
            styleGeneration = AvStyleHost.FuiGeneration;
            surface.Paint(AvInk.Surface, Color.clear);
            surface.SetTopSpecular(AvInk.Hairline);
            navigationWell.Paint(AvStyleHost.FuiColor("surface-sunken", AvInk.Ground), Color.clear);
            readout.Text.color = AvInk.Ink;
            tabs.Restyle();
            foreach (var item in navigation) item.Restyle();
        }
        if (Time.unscaledTime < nextRead) return;
        nextRead = Time.unscaledTime + .15f;
        navigation[0].Glyph.rectTransform.localEulerAngles = new Vector3(0, 0, MfdTerrainRelief.Yaw);
        navigation[1].Latched = !ReliefNavigator.IsTopDown;
        navigation[3].Latched = ReliefNavigator.Following;
        readout.Sync(SceneSingleton<DynamicMap>.i, mode);
    }

    internal static void ObserverChanged()
    {
        nextRead = 0f;
        if (readout == null) return;
        readout.ResetObserver();
        if (root != null && root.gameObject.activeInHierarchy) Sync();
    }

    internal static void Hide() => AvBind.Active(root, false);

    internal static void Reset()
    {
        if (root != null) { MapUiPointer.Unregister(root); root.gameObject.SetActive(false); UnityEngine.Object.Destroy(root.gameObject); }
        root = null; body = null; surface = navigationWell = null; tabs = null; readout = null;
        Array.Clear(navigation, 0, navigation.Length);
        shown = null; picking = false; styleGeneration = -1; nextRead = 0f;
    }
}
