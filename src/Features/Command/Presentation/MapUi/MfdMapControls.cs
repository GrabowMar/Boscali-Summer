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

internal static class MfdMapControls
{
    internal const string Name = "NOAvionics.MapControls";
    internal const float HeaderHeight = 28f;
    internal const float RowHeight = 28f, RowPitch = 32f;
    private const float Pad = 6f, Gap = 12f, ContentHeight = RowPitch * 2f + RowHeight, ScrollbarHeight = 8f;
    private const float ExpandedHeight = HeaderHeight + Pad * 2f + ContentHeight + ScrollbarHeight;
    private static RectTransform root, body, view;
    private static AvScrollView viewScroll;
    private static AvTicker ticker;
    private static AvFrame frame;
    private static Image header, headerRail, rule, slotDivider, theaterRule;
    private static TMP_Text title, status, theaterLine;
    private static AvControl collapse, strToggle, frontsToggle, operationToggle, sortiesToggle;
    private static Vector2 laidSize;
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

    private static void Build(Canvas canvas)
    {
        Reset();
        root = AvLay.Child((RectTransform)canvas.transform, Name);
        AvLay.Nest(root, true);
        ticker = root.gameObject.AddComponent<AvTicker>();
        frame = AvFrame.Add(root, "Frame", AvChamfer.Diagonal(6f));
        AvLay.Fill(frame.rectTransform);
        frame.raycastTarget = true;
        frame.Stroke = 1f;
        frame.Bracket = 8f;
        header = AvLay.Solid(root, "Header", Color.clear);
        AvSurfaceGradient.ApplyHeader(header);
        headerRail = AvLay.Solid(root, "HeaderRail", Color.clear);
        title = AvText.Make(root, "Title", AvTextRole.Head, "MAP CONTROLS", TextAlignmentOptions.MidlineLeft);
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
        collapse.Help = "Collapse map controls to return their space to the map. The active tool stays armed.";
        rule = AvLay.Solid(root, "HeaderRule", Color.clear);
        rule.raycastTarget = false;

        body = AvLay.Child(root, "Body");
        view = AvLay.Child(body, "View");
        viewScroll = new AvScrollView(view, true);

        viewScroll.Scroll.horizontal = true;
        viewScroll.Scroll.vertical = false;
        viewScroll.Scroll.verticalScrollbar = null;
        viewScroll.Scroll.horizontalScrollbar = viewScroll.Bar;
        viewScroll.Scroll.horizontalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
        viewScroll.Bar.direction = Scrollbar.Direction.LeftToRight;
        AvLay.Fill((RectTransform)viewScroll.Bar.transform.Find("Track"));
        AvLay.Fill((RectTransform)viewScroll.Bar.transform.Find("Area/Handle/Thumb"));
        SelectionSlot = AvLay.Child(viewScroll.Content, "SelectionSlot");
        ViewSlot = AvLay.Child(viewScroll.Content, "ViewSlot");
        TheaterSlot = AvLay.Child(viewScroll.Content, "TheaterSlot");
        slotDivider = AvLay.Solid(viewScroll.Content, "SlotDivider", Color.clear);
        theaterRule = AvLay.Solid(viewScroll.Content, "TheaterRule", Color.clear);
        BuildTheaterStrip();
        Footer = new AvFooter(viewScroll.Content);
        root.gameObject.AddComponent<AvHelpScope>().Footer = Footer;
        ticker.Register(Footer);
        ticker.Register(new AvRestyleHook(Restyle));
        ticker.Add(-1, AvTickRate.Fast, Tick);
        MapUiPointer.Register(root);
        Restyle();
    }

    private static void Layout()
    {
        laidSize = root.sizeDelta;
        laidFolded = Folded;
        float width = laidSize.x;
        AvLay.Place(header.rectTransform, 1f, 1f, width - 2f, HeaderHeight - 1f);
        AvLay.Place(headerRail.rectTransform, 1f, 4f, 3f, HeaderHeight - 8f);
        AvLay.Place(title.rectTransform, 10f, 0f, 122f, HeaderHeight);
        AvLay.Place(collapse.Rect, width - 34f, 2f, 28f, HeaderHeight - 4f);
        AvLay.Place(rule.rectTransform, 8f, HeaderHeight - 1f, width - 16f, 1f);
        LayoutHeader();
        float inner = Mathf.Max(1f, width - Pad * 2f);
        float height = ContentHeight + ScrollbarHeight;
        AvLay.Place(body, Pad, HeaderHeight + Pad, inner, height);
        AvLay.Fill(view);
        viewScroll.Place(inner, height);
        AvLay.Place((RectTransform)viewScroll.Bar.transform, 0f, ContentHeight, inner, ScrollbarHeight);
        AvLay.Place(viewScroll.Viewport, 0f, 0f, inner, ContentHeight);
        float contentWidth = Mathf.Max(1040f, inner);
        float selectionWidth = Mathf.Clamp((contentWidth - Gap) * .52f, 520f, 650f);
        float viewX = selectionWidth + Gap;
        AvLay.Place(SelectionSlot, 0f, 0f, selectionWidth, RowPitch + RowHeight);
        AvLay.Place(slotDivider.rectTransform, selectionWidth + Gap * 0.5f, 2f, 1f, RowPitch + RowHeight - 4f);
        AvLay.Place(ViewSlot, viewX, 0f, contentWidth - viewX, RowPitch + RowHeight);
        AvLay.Place(theaterRule.rectTransform, 0f, RowPitch * 2f - 3f, contentWidth, 1f);
        AvLay.Place(TheaterSlot, 0f, RowPitch * 2f, selectionWidth, RowHeight);
        LayoutTheaterStrip(selectionWidth);
        Footer.Place(new AvSlot(viewX, RowPitch * 2f + 2f, contentWidth - viewX, RowHeight - 4f));
        float offset = viewScroll.Content.anchoredPosition.x;
        AvLay.Place(viewScroll.Content, 0f, 0f, contentWidth, ContentHeight);
        viewScroll.Content.anchoredPosition = new Vector2(Mathf.Clamp(offset, Mathf.Min(0f, inner - contentWidth), 0f), 0f);
        collapse.SetIcon(Folded ? AvIcon.ChevronUp : AvIcon.ChevronDown);
    }

    private static void LayoutHeader()
    {
        if (root == null) return;
        float x = 148f;
        float right = root.sizeDelta.x - 46f;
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
        if (!Shown || Time.unscaledTime < nextRead) return;
        nextRead = Time.unscaledTime + .15f;
        if (layoutPending) { layoutPending = false; Layout(); }
        string prompt = MapPicker.Prompt;
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        int count = map != null ? map.selectedIcons?.Count ?? 0 : 0;
        AvText.Set(status, !string.IsNullOrEmpty(prompt) ? prompt : count + (count == 1 ? " TRACK SELECTED" : " TRACKS SELECTED"));
        status.color = MapPicker.IsBusy ? AvInk.State(AvState.Caution) : AvInk.Dim;
        string viewStatus = !Folded ? MapSelectionDeck.StatusLine : null;
        if (!Folded)
        {
            RefreshTheaterStrip();
            string ambient = MfdTerrainRelief.IsDrawing
                ? "LMB: SELECT/PAN · WHEEL: ZOOM · RMB-DRAG / ALT-DRAG: ORBIT · RMB: MENU"
                : "LMB: SELECT/PAN · WHEEL: ZOOM · DBL-CLICK: ZOOM · RMB: MENU";
            Footer.Set(!string.IsNullOrEmpty(prompt) ? prompt : !string.IsNullOrEmpty(viewStatus) ? viewStatus : MfdMapInteractions.Feedback ??
                ambient, MapPicker.IsBusy ? AvState.Caution : AvState.Inert);
        }
    }

    private static void BuildTheaterStrip()
    {
        strToggle = MakeTheaterButton("STR", ToggleStrMaster,
            "STR strategic overlay master switch. Lit = shown.", AvButtonStyle.Default);
        frontsToggle = MakeTheaterButton("FRONTS", ToggleFrontsLayer,
            "STR layer: unified frontline, trenches, zones and front HQs. Lit = shown.", AvButtonStyle.Quiet);
        operationToggle = MakeTheaterButton("OPERATION", ToggleOperationLayer,
            "STR layer: supply links, active offensives, regiments and order preview. Lit = shown.", AvButtonStyle.Quiet);
        sortiesToggle = MakeTheaterButton("SORTIES", ToggleSortiesLayer,
            "STR layer: OPS sites, cyber/SOF halos and battle flares. Lit = shown.", AvButtonStyle.Quiet);
        theaterLine = AvText.Make(TheaterSlot, "Line", AvTextRole.Micro, "", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(theaterLine, false);
        theaterLine.overflowMode = TextOverflowModes.Ellipsis;
        theaterLine.raycastTarget = false;
        lastTheaterLine = null;
    }

    private static AvControl MakeTheaterButton(string text, System.Action onClick, string help, AvButtonStyle style)
    {
        AvControl control = AvControl.Make(TheaterSlot, new AvControl.Spec(text, onClick, style));
        control.Bracket = 3f;
        control.SetLabelRole(AvTextRole.DataSmall);
        control.SingleLine();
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
        theaterLine.color = masterOn ? AvInk.Dim : AvInk.Dim.WithAlpha(0.85f);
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
        if (frame != null)
        {
            frame.Paint(AvInk.Ground.WithAlpha(.95f), AvInk.Frame.WithAlpha(.85f));
            frame.BracketColor = AvInk.Select.WithAlpha(0.65f);
            frame.SetVerticesDirty();
        }
        if (header != null) header.color = AvInk.Raised.WithAlpha(.9f);
        if (headerRail != null) headerRail.color = AvInk.Key;
        if (rule != null) rule.color = AvInk.Frame.WithAlpha(.65f);
        if (slotDivider != null) slotDivider.color = AvInk.Hairline.WithAlpha(.6f);
        if (theaterRule != null) theaterRule.color = AvInk.Hairline.WithAlpha(.6f);
        if (title != null) title.color = AvInk.Key;
        if (status != null) status.color = AvInk.Dim;

        if (root != null)
            foreach (AvControl control in root.GetComponentsInChildren<AvControl>(true)) control.Restyle();
        viewScroll?.Restyle();
    }

    internal static void Hide()
    {
        if (root != null) root.gameObject.SetActive(false);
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
        root = body = view = null;
        SelectionSlot = ViewSlot = TheaterSlot = null;
        Footer = null;
        viewScroll = null;
        ticker = null;
        frame = null;
        header = headerRail = rule = slotDivider = theaterRule = null;
        title = status = theaterLine = null;
        collapse = strToggle = frontsToggle = operationToggle = sortiesToggle = null;
        lastTheaterLine = null;
        laidSize = Vector2.zero;
    }
}
