using System;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Patches;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

// Keep the chart edge clear. One shared disclosure exposes the current view's layers and key.
internal static class SatelliteConsole
{
    private static readonly (AvIcon icon, string label)[] Modes =
    {
        (AvIcon.Map2, MfdStrings.Map.TacticalMap), (AvIcon.Truck, MfdStrings.Map.LogisticsMap),
        (AvIcon.CallDown, MfdStrings.Operations.OpsUpper)
    };
    private static readonly (WarOpsFamily family, AvIcon icon, string label)[] Families =
    {
        (WarOpsFamily.Space, AvIcon.Satellite, MfdStrings.Map.SpaceFilter),
        (WarOpsFamily.Cyber, AvIcon.Radar2, MfdStrings.Map.CyberFilter),
        (WarOpsFamily.Sof, AvIcon.Crosshair, MfdStrings.Map.SpecialOpsFilter),
        (WarOpsFamily.Fires, AvIcon.Bomb, MfdStrings.Map.FiresFilter)
    };
    private static readonly string[] CargoLabels = { MfdStrings.Map.Industry, MfdStrings.Map.TransportTracks, MfdStrings.Map.SupplyLinks };
    private static readonly AvControl[] navigation = new AvControl[6], filters = new AvControl[Families.Length];
    private static readonly TMP_Text[] cargo = new TMP_Text[3];
    private static readonly int[] lastCounts = { -1, -1, -1 };
    private static RectTransform root, body, tactical, logistics, ops;
    private static AvFrame surface, navigationWell;
    private static AvTabBar tabs;
    private static AvControl layers, roads, sensors, all;
    private static bool detailsOpen;
    private static TMP_Text focusLabel;
    private static SatelliteTerritoryKey key, sideKey;
    private static bool picking;
    private static SatelliteMapReadout readout;
    private static SatelliteMode? shown;
    private static WarOpsFamily? focused;
    private static int styleGeneration = -1;
    private static float width, height, nextRead;
    private const float Inset = 4f, Gap = 4f, Row = AvTabBar.TabHeight;
    private const float Stacked = 570f, ShortReadout = 854f, StackedKey = 610f;

    private static float HeaderHeight(float w) => w < Stacked ? 2f * Row + Gap :
        w < ShortReadout ? Row + 19f : Row;

    internal static int ModeCount => Modes.Length;
    internal static string Title(SatelliteMode mode) => Modes[(int)mode].label;
    internal static AvIcon Icon(SatelliteMode mode) => Modes[(int)mode].icon;

    internal static float Height(float width, float pixelsPerUnit)
    {
        float s = Mathf.Clamp(1f / Mathf.Max(.1f, pixelsPerUnit), 1f, 1.6f);
        float w = width / s;
        float details = w < StackedKey ? Row + Gap + SatelliteTerritoryKey.Height(w - Inset * 2f) : Row;
        return s * (2f * Inset + HeaderHeight(w) + (detailsOpen ? Gap + details : 0f));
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
        tabs = new AvTabBar(body, Modes, i => { SatelliteOverlay.SetMode((SatelliteMode)i); Sync(); });
        tabs.SetTip(0, "View the terrain, units and control boundaries.");
        tabs.SetTip(1, "Inspect resource deposits, industry, supply links and transport routes.");
        tabs.SetTip(2, "View operations and filter them by type.");
        readout = new SatelliteMapReadout(body);
        layers = Button(body, MfdStrings.Map.Layers, AvIcon.AdjustmentsHorizontal, ToggleDetails);
        layers.Rect.name = MfdStrings.Map.Layers;
        AvTip.Set(layers.Rect, "Show or hide the key and controls for this map view.");

        navigationWell = AvFrame.Add(body, "View tools", default);
        navigationWell.Stroke = 0f;
        navigation[0] = Button(body, "", AvIcon.ArrowUp, ReliefNavigator.North);
        navigation[1] = Button(body, "", AvIcon.Map2, ReliefNavigator.TogglePerspective);
        navigation[2] = Button(body, "", AvIcon.Maximize, ReliefNavigator.Fit);
        navigation[3] = Button(body, "", AvIcon.CurrentLocation, ReliefNavigator.ToggleFollow);
        navigation[4] = Button(body, "", AvIcon.Minus, () => ReliefMapHud.StepZoom(1f / 1.5f));
        navigation[5] = Button(body, "", AvIcon.Plus, () => ReliefMapHud.StepZoom(1.5f));
        string[] names = { MfdStrings.Map.NorthUp, MfdStrings.Map.TiltView, MfdStrings.Map.FitTheatre,
            MfdStrings.Map.FollowAircraft, MfdStrings.Map.ZoomOutLabel, MfdStrings.Map.ZoomInLabel };
        for (int i = 0; i < navigation.Length; i++)
        {
            navigation[i].Rect.name = names[i];
            AvTip.Set(navigation[i].Rect, names[i]);
            navigation[i].Flat = true;
            navigation[i].SetGlyphSize(17f);
        }

        tactical = AvLay.Child(body, "Tactical details");
        key = SatelliteTerritoryKey.Create(tactical);
        sideKey = SatelliteTerritoryKey.Create(body, true);
        sensors = Button(tactical, MfdStrings.Map.Sensors, AvIcon.Radar2, () =>
        {
            SatelliteOverlay.ToggleSensors();
            sensors.Latched = SatelliteOverlay.SensorsOn;
        });
        roads = Button(tactical, MfdStrings.Map.Roads, AvIcon.FlightPath, () =>
        {
            SatelliteOverlay.ToggleRoads();
            roads.Latched = SatelliteOverlay.RoadsOn;
        });

        AvTip.Set(roads.Rect, "Show or hide the road network.");
        AvTip.Set(sensors.Rect, "Show or hide sensor coverage on the map.");
        logistics = AvLay.Child(body, "Logistics details");
        for (int i = 0; i < cargo.Length; i++)
        {
            cargo[i] = AvText.Make(logistics, CargoLabels[i], AvTextRole.Prose);
            cargo[i].raycastTarget = false;
            cargo[i].richText = false;
            AvText.Fit(cargo[i], false);
            lastCounts[i] = -1;
        }

        ops = AvLay.Child(body, "OPS families");
        all = Button(ops, MfdStrings.Map.AllFamilies, AvIcon.LayersSubtract, SelectAll);
        for (int i = 0; i < Families.Length; i++)
        {
            var family = Families[i];
            filters[i] = Button(ops, family.label, family.icon, () =>
                SatelliteOverlay.SetOpsMask(SatelliteOverlay.OpsMask ^ (1 << (int)family.family)));
            AvTip.Set(filters[i].Rect, "Toggle " + family.label + " without changing the other filters.");
        }
        focusLabel = AvText.Make(ops, "Current family", AvTextRole.Head);
        focusLabel.raycastTarget = false;
    }

    private static AvControl Button(RectTransform parent, string label, AvIcon icon, Action click)
    {
        var control = AvControl.Make(parent, new AvControl.Spec(label, click, AvButtonStyle.Default, icon));
        control.SingleLine();
        control.SetLabelRole(AvTextRole.Prose);
        control.SetGlyphSize(15f);
        return control;
    }

    private static void ToggleDetails()
    {
        detailsOpen = !detailsOpen;
        MfdRailPatch.ReLayoutNow();
    }

    private static void SelectAll()
    {
        if (SatelliteOverlay.FocusedFamily.HasValue) SatelliteOverlay.SetMode(SatelliteMode.Ops);
        else SatelliteOverlay.SetOpsMask(SatelliteOverlay.OpsMask == 15 ? 0 : 15);
        Sync();
    }

    private static void Arrange(SatelliteMode mode)
    {
        shown = mode;
        picking = MapPicker.IsBusy;
        focused = SatelliteOverlay.FocusedFamily;
        nextRead = 0f;
        float usable = Mathf.Max(1f, width - Inset * 2f);
        float top = detailsOpen ? height - Inset - HeaderHeight(width) : Inset;
        bool stacked = width < Stacked;
        float layersW = width >= ShortReadout ? 92f : 78f;
        float tabW = Mathf.Min(width >= ShortReadout ? 316f : 280f, usable - layersW - Gap);
        tabs.Place(new AvSlot(Inset, top, tabW, Row));
        if (tabs.Selected != (int)mode) tabs.Select((int)mode, false);
        float layersX = stacked ? width - Inset - layersW : Inset + tabW + Gap;
        AvLay.Place(layers.Rect, layersX, top, layersW, Row);
        layers.Latched = detailsOpen;

        float navW = Mathf.Min(width >= ShortReadout ? 212f : 182f, usable * .48f);
        float navX = width - Inset - navW, navY = stacked ? top + Row + Gap : top;
        AvLay.Place(navigationWell.rectTransform, navX, navY, navW, Row);
        float navSlot = (navW - 5f * Gap - Gap) / navigation.Length;
        for (int i = 0; i < navigation.Length; i++)
            AvLay.Place(navigation[i].Rect, navX + i * (navSlot + Gap) + (i >= 4 ? Gap : 0), navY, navSlot, Row);

        bool secondLine = width < ShortReadout;
        float readX = secondLine ? Inset + 4f : layersX + layersW + 12f;
        float readEnd = secondLine && !stacked ? width - Inset : navX - Gap;
        float readY = secondLine ? top + Row + (stacked ? Gap : 0f) : top;
        float readHeight = secondLine && !stacked ? 19f : Row;
        float pairWidth = sideKey.PairWidth;
        bool showSides = mode == SatelliteMode.Tactical && !detailsOpen && !picking && readEnd - readX >= pairWidth + 192f;
        AvBind.Active(sideKey, showSides);
        if (showSides)
        {
            sideKey.Layout(readEnd - pairWidth, readY, pairWidth, readHeight);
            readEnd -= pairWidth + 8f;
        }
        AvLay.Place(readout.Text, readX, readY, Mathf.Max(1f, readEnd - readX), readHeight);

        AvBind.Active(tactical, detailsOpen && mode == SatelliteMode.Tactical);
        AvBind.Active(logistics, detailsOpen && mode == SatelliteMode.Logistics);
        AvBind.Active(ops, detailsOpen && mode == SatelliteMode.Ops);
        if (!detailsOpen) return;

        const float y = Inset;
        float contextH = Mathf.Max(1f, top - Gap - y);
        AvLay.Place(tactical, Inset, y, usable, contextH);
        AvLay.Place(logistics, Inset, y, usable, contextH);
        AvLay.Place(ops, Inset, y, usable, contextH);
        if (mode == SatelliteMode.Tactical)
        {
            const float toggleW = 80f;
            bool stackedKey = width < StackedKey;
            float toggleX = stackedKey ? 0f : usable - 2f * toggleW - Gap;
            float keyHeight = stackedKey ? contextH - Row - Gap : contextH;
            float toggleY = stackedKey ? keyHeight + Gap : (contextH - Row) * .5f;
            key.Layout(0f, 0f, stackedKey ? usable : toggleX - Gap, keyHeight);
            AvLay.Place(sensors.Rect, toggleX, toggleY, toggleW, Row);
            AvLay.Place(roads.Rect, toggleX + toggleW + Gap, toggleY, toggleW, Row);
        }
        else if (mode == SatelliteMode.Logistics)
        {
            float slot = Mathf.Min(164f, usable / cargo.Length);
            for (int i = 0; i < cargo.Length; i++)
                AvLay.Place(cargo[i], i * slot + 8f, 0, slot - 10f, contextH);
        }
        else
        {
            all.Label = focused.HasValue ? MfdStrings.Map.OpsOverview : MfdStrings.Map.AllFamilies;
            AvTip.Set(all.Rect, focused.HasValue ? "Return to the full operations map." : "Toggle all operation types together.");
            float allW = focused.HasValue ? 118f : Mathf.Min(60f, usable * .15f);
            AvLay.Place(all.Rect, 0, (contextH - Row) * .5f, allW, Row);
            AvBind.Active(focusLabel, focused.HasValue);
            float slot = Mathf.Min(102f, (usable - allW - Gap * filters.Length) / filters.Length);
            for (int i = 0; i < filters.Length; i++)
            {
                AvBind.Active(filters[i], !focused.HasValue);
                if (focused == Families[i].family) AvText.Set(focusLabel, MfdStrings.Map.FamilyOnly(Families[i].label));
                if (!focused.HasValue)
                    AvLay.Place(filters[i].Rect, allW + Gap + i * (slot + Gap), (contextH - Row) * .5f, slot, Row);
            }
            if (focused.HasValue) AvLay.Place(focusLabel, allW + 12f, 0, usable - allW - 14f, contextH);
        }
    }

    internal static void Sync()
    {
        if (root == null) return;
        AvBind.Active(root, true);
        var mode = SatelliteOverlay.Mode;
        if (shown != mode || focused != SatelliteOverlay.FocusedFamily || picking != MapPicker.IsBusy) Arrange(mode);
        if (styleGeneration != AvStyleHost.FuiGeneration)
        {
            styleGeneration = AvStyleHost.FuiGeneration;
            surface.Paint(AvInk.Surface, Color.clear);
            surface.SetTopSpecular(AvInk.Hairline);
            navigationWell.Paint(AvStyleHost.FuiColor("surface-sunken", AvInk.Ground), Color.clear);
            readout.Text.color = AvInk.Ink;
            foreach (TMP_Text label in cargo) label.color = AvInk.Ink;
            focusLabel.color = AvInk.Dim;
            tabs.Restyle();
            foreach (var item in navigation) item.Restyle();
            foreach (var item in filters) item.Restyle();
            layers.Restyle(); roads.Restyle(); sensors.Restyle(); all.Restyle();
        }
        if (Time.unscaledTime < nextRead) return;
        nextRead = Time.unscaledTime + .15f;
        navigation[0].Glyph.rectTransform.localEulerAngles = new Vector3(0, 0, MfdTerrainRelief.Yaw);
        navigation[1].Latched = !ReliefNavigator.IsTopDown;
        navigation[3].Latched = ReliefNavigator.Following;
        if (mode == SatelliteMode.Tactical)
        {
            roads.Latched = SatelliteOverlay.RoadsOn;
            sensors.Latched = SatelliteOverlay.SensorsOn;
        }
        else if (mode == SatelliteMode.Logistics)
        {
            var source = LogisticsMapOverlay.Active;
            SetCargo(0, source == null ? 0 : source.VisibleSiteCount);
            SetCargo(1, SatelliteOverlay.VisibleUnits);
            SetCargo(2, source == null ? 0 : source.SupplyLinkCount);
        }
        else
        {
            all.Latched = !focused.HasValue && SatelliteOverlay.OpsMask == 15;
            for (int i = 0; i < filters.Length; i++) filters[i].Latched = SatelliteOverlay.SupportsOps(Families[i].family);
        }
        readout.Sync(SceneSingleton<DynamicMap>.i, mode);
    }

    private static void SetCargo(int index, int count)
    {
        if (lastCounts[index] == count) return;
        lastCounts[index] = count;
        AvText.Set(cargo[index], MfdStrings.Map.MapCount(CargoLabels[index], count));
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
        root = null; body = null; surface = navigationWell = null; tabs = null; readout = null; key = sideKey = null;
        tactical = logistics = ops = null; layers = all = roads = sensors = null; detailsOpen = false; focusLabel = null;
        Array.Clear(navigation, 0, navigation.Length);
        Array.Clear(filters, 0, filters.Length);
        Array.Clear(cargo, 0, cargo.Length);
        for (int i = 0; i < lastCounts.Length; i++) lastCounts[i] = -1;
        shown = null; focused = null; styleGeneration = -1; nextRead = 0f;
    }
}
