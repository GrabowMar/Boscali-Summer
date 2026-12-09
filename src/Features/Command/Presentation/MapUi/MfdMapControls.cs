using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Patches;
using BoscaliSummer.Features.Command.Runtime;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

// The map-tools card (right column, under the feed) and the layers pill (bottom left).
internal static class MfdMapControls
{
    internal const string Name = "NOAvionics.MapControls";
    private const string LayersName = "NOAvionics.MapLayers";
    internal const float HeaderHeight = 36f;
    internal const float RowHeight = 28f, RowPitch = 32f;
    private const float Pad = 10f, Gap = 8f, LineHeight = 24f, LayersPad = 14f;
    private const float SelectionHeight = RowPitch * 2f + RowHeight, ViewHeight = RowPitch + RowHeight;
    private const float ExpandedHeight = HeaderHeight + SelectionHeight + Gap + ViewHeight + Gap + LineHeight + Pad;
    private static RectTransform root, body, layers;
    private static AvTicker ticker;
    private static AvFrame frame, layersPlate;
    private static Image rule;
    private static TMP_Text title, status, theaterLine, layersKey;
    private static AvControl collapse, strToggle, frontsToggle, operationToggle, sortiesToggle;
    private static Vector2 laidSize, laidLayers;
    private static bool laidFolded, layoutPending;
    private static float nextRead;
    private static string lastTheaterLine;

    internal static RectTransform Root => root;
    internal static RectTransform SelectionSlot { get; private set; }
    internal static RectTransform ViewSlot { get; private set; }
    internal static RectTransform TheaterSlot { get; private set; }
    internal static AvFooter Footer { get; private set; }
    internal static bool Folded { get; private set; }
    internal static bool Shown => root != null && root.gameObject.activeInHierarchy;

    internal static float Height(float canvasHeight) => Folded ? HeaderHeight : ExpandedHeight;

    internal static void Ensure(Canvas canvas, MfdLayout.Columns columns)
    {
        if (canvas == null) return;
        if (root == null || root.parent != canvas.transform) Build(canvas);
        PlaceLayers(columns.Layers);
        if (columns.Controls.height <= 0f)
        {
            if (root.gameObject.activeSelf) root.gameObject.SetActive(false);
            return;
        }
        root.anchorMin = root.anchorMax = new Vector2(.5f, .5f);
        root.pivot = new Vector2(0f, 1f);
        root.anchoredPosition = columns.Controls.position;
        root.sizeDelta = columns.Controls.size;
        root.localScale = Vector3.one;
        if (!root.gameObject.activeSelf) root.gameObject.SetActive(true);
        if (!MfdLayout.Near(laidSize, root.sizeDelta) || laidFolded != Folded) Layout();
        ShowPage();
        root.SetAsLastSibling();
        RequestRefresh();
    }

    private static void PlaceLayers(Rect area)
    {
        layers.anchorMin = layers.anchorMax = new Vector2(.5f, .5f);
        layers.pivot = new Vector2(0f, 1f);
        layers.anchoredPosition = area.position;
        layers.sizeDelta = area.size;
        layers.localScale = Vector3.one;
        if (!layers.gameObject.activeSelf) layers.gameObject.SetActive(true);
        layers.SetAsLastSibling();
        if (MfdLayout.Near(laidLayers, area.size)) return;
        laidLayers = area.size;
        float keyWidth = Mathf.Ceil(AvText.Width(layersKey)) + 10f;
        MfdChromeLay.Place(layersKey.rectTransform, new Rect(LayersPad, 0f, keyWidth, area.height));
        float stripX = LayersPad + keyWidth;
        MfdChromeLay.Place(TheaterSlot, new Rect(stripX, -(area.height - RowHeight) * .5f, Mathf.Max(1f, area.width - stripX - LayersPad), RowHeight));
        LayoutTheaterStrip(TheaterSlot.sizeDelta.x);
    }

    private static void Build(Canvas canvas)
    {
        Reset();
        var layer = (RectTransform)canvas.transform;
        root = AvLay.Child(layer, Name);
        AvLay.Nest(root, true);
        ticker = root.gameObject.AddComponent<AvTicker>();
        frame = MfdChromeLay.Glass(root, "Frame");
        AvLay.Fill(frame.rectTransform);
        frame.raycastTarget = true;
        title = AvText.Make(root, "Title", AvTextRole.Head, "MAP TOOLS", TextAlignmentOptions.MidlineLeft);
        AvText.Size(title, 15f);
        title.characterSpacing = 1f;
        title.raycastTarget = false;
        AvText.Fit(title, false);
        status = AvText.Make(root, "Status", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight);
        status.raycastTarget = false;
        AvText.Fit(status, false);
        status.overflowMode = TextOverflowModes.Ellipsis;
        collapse = AvControl.Make(root, new AvControl.Spec("", () => SetFolded(!Folded), AvButtonStyle.Quiet, AvIcon.ChevronDown));
        collapse.Rect.name = "Collapse";
        collapse.Bracket = 0f;
        collapse.Help = "Fold the map tools to their header. The active tool stays armed.";
        rule = AvLay.Solid(root, "HeaderRule", Color.clear);
        rule.raycastTarget = false;

        body = AvLay.Child(root, "Body");
        SelectionSlot = AvLay.Child(body, "SelectionSlot");
        ViewSlot = AvLay.Child(body, "ViewSlot");
        Footer = new AvFooter(body);

        layers = AvLay.Child(layer, LayersName);
        AvLay.Nest(layers, true);
        layersPlate = MfdChromeLay.Glass(layers, "Plate");
        AvLay.Fill(layersPlate.rectTransform);
        layersPlate.raycastTarget = true;
        layersKey = AvText.Make(layers, "Key", AvTextRole.Micro, "LAYERS", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(layersKey, false);
        layersKey.raycastTarget = false;
        TheaterSlot = AvLay.Child(layers, "TheaterSlot");
        BuildTheaterStrip();

        root.gameObject.AddComponent<AvHelpScope>().Footer = Footer;
        layers.gameObject.AddComponent<AvHelpScope>().Footer = Footer;
        ticker.Register(Footer);
        ticker.Register(new AvRestyleHook(Restyle));
        ticker.Add(-1, AvTickRate.Fast, Tick);
        MapUiPointer.Register(root);
        MapUiPointer.Register(layers);
        Restyle();
    }

    private static void Layout()
    {
        laidSize = root.sizeDelta;
        laidFolded = Folded;
        float width = laidSize.x, inner = Mathf.Max(1f, width - Pad * 2f);
        AvLay.Place(title.rectTransform, Pad + 2f, 0f, 122f, HeaderHeight);
        AvLay.Place(collapse.Rect, width - Pad - 28f, (HeaderHeight - 28f) * .5f, 28f, 28f);
        AvLay.Place(rule.rectTransform, Pad, HeaderHeight - 1f, inner, 1f);
        LayoutHeader();
        AvLay.Place(body, Pad, HeaderHeight + Gap * .5f, inner, SelectionHeight + Gap + ViewHeight + Gap + LineHeight);
        AvLay.Place(SelectionSlot, 0f, 0f, inner, SelectionHeight);
        AvLay.Place(ViewSlot, 0f, SelectionHeight + Gap, inner, ViewHeight);
        Footer.Place(new AvSlot(0f, SelectionHeight + Gap + ViewHeight + Gap, inner, LineHeight));
        collapse.SetIcon(Folded ? AvIcon.ChevronUp : AvIcon.ChevronDown);
    }

    private static void LayoutHeader()
    {
        if (root == null) return;
        float x = 132f;
        float right = root.sizeDelta.x - Pad - 34f;
        AvLay.Place(status.rectTransform, x, 0f, Mathf.Max(0f, right - x), HeaderHeight);
        status.enabled = right - x >= 70f;
    }

    private static void ShowPage()
    {
        body.gameObject.SetActive(!Folded);
        Footer.Rect.gameObject.SetActive(!Folded);
        rule.gameObject.SetActive(!Folded);
    }

    private static void Tick()
    {
        if (layers == null || !layers.gameObject.activeInHierarchy || Time.unscaledTime < nextRead) return;
        nextRead = Time.unscaledTime + .15f;
        RefreshTheaterStrip();
        if (!Shown) return;
        if (layoutPending) { layoutPending = false; Layout(); }
        string prompt = MapPicker.Prompt;
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        int count = map != null ? map.selectedIcons?.Count ?? 0 : 0;
        AvText.Set(status, !string.IsNullOrEmpty(prompt) ? prompt : count + (count == 1 ? " TRACK SELECTED" : " TRACKS SELECTED"));
        status.color = MapPicker.IsBusy ? AvInk.State(AvState.Caution) : AvInk.Dim;
        string viewStatus = !Folded ? MapSelectionDeck.StatusLine : null;
        if (!Folded)
        {
            string ambient = MfdTerrainRelief.IsDrawing
                ? "LMB: SELECT/PAN · WHEEL: ZOOM · RMB-DRAG: ORBIT · RMB: MENU"
                : "LMB: SELECT/PAN · WHEEL: ZOOM · DBL-CLICK: ZOOM · RMB: MENU";
            Footer.Set(!string.IsNullOrEmpty(prompt) ? prompt : !string.IsNullOrEmpty(viewStatus) ? viewStatus : MfdMapInteractions.Feedback ??
                ambient, MapPicker.IsBusy ? AvState.Caution : AvState.Inert);
        }
    }

    private static void BuildTheaterStrip()
    {
        strToggle = MakeTheaterButton("STR", ToggleStrMaster,
            "STR strategic overlay master switch. Lit = shown.");
        frontsToggle = MakeTheaterButton("FRONTS", ToggleFrontsLayer,
            "STR layer: unified frontline, trenches, zones and front HQs. Lit = shown.");
        operationToggle = MakeTheaterButton("OPERATION", ToggleOperationLayer,
            "STR layer: supply links, active offensives, regiments and order preview. Lit = shown.");
        sortiesToggle = MakeTheaterButton("SORTIES", ToggleSortiesLayer,
            "STR layer: OPS sites, cyber/SOF halos and battle flares. Lit = shown.");
        theaterLine = AvText.Make(TheaterSlot, "Line", AvTextRole.Micro, "", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(theaterLine, false);
        theaterLine.overflowMode = TextOverflowModes.Ellipsis;
        theaterLine.raycastTarget = false;
        lastTheaterLine = null;
    }

    private static AvControl MakeTheaterButton(string text, System.Action onClick, string help)
    {
        AvControl control = AvControl.Make(TheaterSlot, new AvControl.Spec(text, onClick, AvButtonStyle.Quiet));
        control.Bracket = 0f;
        control.Help = help;
        return control;
    }

    private static void ToggleStrMaster()
    {
        CommandOverlayState.SetWarLayerEnabled(!CommandOverlayState.WarLayerEnabled);
        RefreshTheaterStrip();
    }

    private static void ToggleFrontsLayer() => ToggleLayer(StrLayers.Fronts);
    private static void ToggleOperationLayer() => ToggleLayer(StrLayers.Operation);
    private static void ToggleSortiesLayer() => ToggleLayer(StrLayers.Sorties);

    private static void ToggleLayer(StrLayers layer)
    {
        StrViewHub hub = StrViewHub.Active;
        bool next;
        if (WarState.Available || hub == null)
        {
            next = layer == StrLayers.Fronts ? !CommandOverlayState.WarLayerFronts
                 : layer == StrLayers.Operation ? !CommandOverlayState.WarLayerOperation
                 : !CommandOverlayState.WarLayerSorties;
            if (next && !CommandOverlayState.WarLayerEnabled)
                CommandOverlayState.SetWarLayerEnabled(true);
        }
        else
        {
            StrUiState ui = hub.Ui;
            bool on = layer == StrLayers.Fronts ? ui.ShowFronts : layer == StrLayers.Operation ? ui.ShowOperation : ui.ShowSorties;
            next = !on;
        }
        if (layer == StrLayers.Fronts) CommandOverlayState.SetWarLayerFronts(next);
        else if (layer == StrLayers.Operation) CommandOverlayState.SetWarLayerOperation(next);
        else CommandOverlayState.SetWarLayerSorties(next);
        if (hub != null) hub.SetLayer(layer, next);
        RefreshTheaterStrip();
    }

    private static void LayoutTheaterStrip(float width)
    {
        if (strToggle == null || theaterLine == null) return;
        float total = strToggle.PreferredWidth + frontsToggle.PreferredWidth +
                      operationToggle.PreferredWidth + sortiesToggle.PreferredWidth + 44f;
        float maxButtons = Mathf.Max(180f, width - 160f);
        float scale = Mathf.Min(1f, maxButtons / total), x = 0f;
        x = PlaceTheaterButton(strToggle, x, scale);
        x = PlaceTheaterButton(frontsToggle, x, scale);
        x = PlaceTheaterButton(operationToggle, x, scale);
        x = PlaceTheaterButton(sortiesToggle, x, scale);
        AvLay.Place(theaterLine.rectTransform, x + 6f, 0f, Mathf.Max(1f, width - x - 6f), RowHeight);
    }

    private static float PlaceTheaterButton(AvControl control, float x, float scale)
    {
        float w = (control.PreferredWidth + 8f) * scale;
        AvLay.Place(control.Rect, x, 0f, w, RowHeight);
        return x + w + 4f * scale;
    }

    private static void RefreshTheaterStrip()
    {
        if (strToggle == null || theaterLine == null) return;
        bool masterOn = CommandOverlayState.WarLayerEnabled;
        StrViewHub hub = StrViewHub.Active;
        StrUiState ui = hub != null ? hub.Ui : default;
        bool frontsOn = masterOn && (WarState.Available || hub == null ? CommandOverlayState.WarLayerFronts : ui.ShowFronts);
        bool opOn = masterOn && (WarState.Available || hub == null ? CommandOverlayState.WarLayerOperation : ui.ShowOperation);
        bool sortiesOn = masterOn && (WarState.Available || hub == null ? CommandOverlayState.WarLayerSorties : ui.ShowSorties);

        strToggle.Latched = masterOn;
        frontsToggle.Latched = frontsOn;
        operationToggle.Latched = opOn;
        sortiesToggle.Latched = sortiesOn;

        string text = BuildTheaterLine(hub != null ? hub.Current : null);
        if (text != lastTheaterLine)
        {
            lastTheaterLine = text;
            AvText.Set(theaterLine, text);
        }
        theaterLine.color = masterOn ? AvInk.Dim : AvInk.Muted;
    }

    private static string BuildTheaterLine(StrViewModel vm)
    {
        string faction = vm != null && !string.IsNullOrEmpty(vm.FactionCode) ? vm.FactionCode : ResolveLocalFactionTag();
        if (WarState.Available)
        {
            byte side = WarState.LocalSide;
            WarSeatView seat = side != 0 ? WarState.GetSeat(side) : default;
            IReadOnlyList<WarFrontView> list = WarState.Snapshot.Fronts;
            int frontCount = 0;
            for (int i = 0; i < list.Count; i++)
                if (side == 0 || list[i].Side == side) frontCount++;
            string modeText = !CommandOverlayState.WarLayerEnabled ? "STR HIDDEN"
                : seat.HasPlayerSeat ? "CMD SEATED" : "AI COMMAND";
            string facPart = string.IsNullOrEmpty(faction) ? "" : " · " + faction;
            return modeText + facPart + " · " + frontCount.ToString(CultureInfo.InvariantCulture) + (frontCount == 1 ? " FRONT" : " FRONTS");
        }
        if (TheaterState.War != null && vm != null)
            return StrPanelText.LayerLine(vm);
        return string.IsNullOrEmpty(faction) ? "THEATER STANDBY" : "THEATER STANDBY · " + faction;
    }

    private static string ResolveLocalFactionTag()
    {
        if (!GameAccess.TryGetLocalFaction(out FactionHQ hq) || hq == null || hq.faction == null) return "";
        string tag = hq.faction.factionTag;
        if (!string.IsNullOrWhiteSpace(tag)) return tag.Trim().ToUpperInvariant();
        string name = hq.faction.factionName;
        return string.IsNullOrWhiteSpace(name) ? "" : name.Trim().ToUpperInvariant();
    }

    internal static void RequestRefresh() { nextRead = 0f; layoutPending = true; }

    internal static void SetFolded(bool folded)
    {
        if (Folded == folded) return;
        Folded = folded;
        Footer?.SetHint(null);
        MfdRailPatch.ReLayoutNow();
        if (root != null) { Layout(); ShowPage(); RequestRefresh(); }
        MfdRail.Refresh();
    }

    internal static void Open()
    {
        SetFolded(false);
        if (root == null && MfdRailPatch.IsApplied) MfdRailPatch.ReLayoutNow();
        RequestRefresh();
        MfdRail.Refresh();
    }

    private static void Restyle()
    {
        MfdChromeLay.PaintGlass(frame);
        MfdChromeLay.PaintGlass(layersPlate);
        if (rule != null) rule.color = AvStyleHost.FuiColor("hairline", AvTheme.Hairline);
        if (title != null) title.color = AvInk.Key;
        if (status != null) status.color = AvInk.Dim;
        if (layersKey != null) layersKey.color = AvInk.Muted;

        if (root != null)
            foreach (AvControl control in root.GetComponentsInChildren<AvControl>(true)) control.Restyle();
        if (layers != null)
            foreach (AvControl control in layers.GetComponentsInChildren<AvControl>(true)) control.Restyle();
    }

    internal static void Hide()
    {
        if (root != null) root.gameObject.SetActive(false);
        if (layers != null) layers.gameObject.SetActive(false);
    }

    internal static void Reset()
    {
        if (root != null)
        {
            MapUiPointer.Unregister(root);
            root.gameObject.SetActive(false);
            root.name = Name + ".Retired";
            Object.Destroy(root.gameObject);
        }
        if (layers != null)
        {
            MapUiPointer.Unregister(layers);
            layers.gameObject.SetActive(false);
            layers.name = LayersName + ".Retired";
            Object.Destroy(layers.gameObject);
        }
        root = body = layers = null;
        SelectionSlot = ViewSlot = TheaterSlot = null;
        Footer = null;
        ticker = null;
        frame = layersPlate = null;
        rule = null;
        title = status = theaterLine = layersKey = null;
        collapse = strToggle = frontsToggle = operationToggle = sortiesToggle = null;
        lastTheaterLine = null;
        laidSize = laidLayers = Vector2.zero;
    }
}
