using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Patches;
using BoscaliSummer.Features.Command.Runtime;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

// Top-left LAYERS pill, bottom-left SELECT pill (with dropdown menus and contextual selection actions),
// and compact top-center armed-picker prompt pill inside columns.Map.
internal static class MfdMapControls
{
    internal const string Name = "NOAvionics.MapControls";
    private const string LayersName = "NOAvionics.MapLayers";
    private const string SelectName = "NOAvionics.MapSelect";
    private const string SelectMenuName = "NOAvionics.MapSelectMenu";
    private const string PromptName = "NOAvionics.MapPickerPill";
    private const string TipName = "NOAvionics.MapToolbarTip";

    internal const float HeaderHeight = 36f;
    internal const float RowHeight = 28f, RowPitch = 32f;

    private const float Inset = 12f;
    private const float LayersHeight = 36f;
    private const float SelectHeight = 36f;
    private const float IconBtnW = 28f;
    private const float IconBtnH = 26f;
    private const float IconGap = 3f;
    private const float MenuWidth = 152f;
    private const float MenuRowH = 28f;
    private const float MenuPad = 6f;
    private const float MenuGap = 2f;

    private static RectTransform root, layers, selectRoot, selectMenu, promptRoot, tipRoot;
    private static AvTicker ticker;
    private static AvFrame layersPlate, selectPlate, selectMenuPlate, promptPlate, tipPlate;
    private static Image layersSep, selectSep1, selectSep2;
    private static TMP_Text layersIcon, theaterLine;
    private static TMP_Text selectIcon, boxSideIcon, trackCountIcon, trackCountText, promptIcon, promptText, tipTitle, tipDetail;
    private static AvControl strToggle, frontsToggle, operationToggle, sortiesToggle;
    private static AvControl roadsToggle, controlToggle, supplyToggle, industryToggle, threatToggle, minisToggle;
    private static AvControl clickToggle, dragToggle, boxDrop, frameBtn, typeBtn, clearBtn;
    private static readonly List<MenuOption> menuOptions = new List<MenuOption>(3);

    private static float nextRead;
    private static string lastTheaterLine;
    private static bool selectMenuOpen;
    private static int lastStyleGen = -1;
    private static int lastTrackCount = -1;
    private static bool lastAdds = true, lastBoxes;
    private static MapBoxSide lastBoxSide = MapBoxSide.All;
    private static string lastPrompt;
    private static RectTransform activeTipAnchor;
    private static Func<string> activeTipTitle, activeTipDetail;
    private static FactionHQ cachedFactionHq;
    private static Faction cachedFaction;
    private static string cachedFactionTag = "";
    private static bool cachedTheaterValid;
    private static bool cachedWarAvail, cachedWarEnabled, cachedHasSeat;
    private static byte cachedLocalSide;
    private static int cachedFrontCount;
    private static string cachedVmFaction;
    private static object cachedWarObj;

    private sealed class MenuOption
    {
        public RectTransform Rect;
        public AvFrame Frame;
        public TMP_Text Label;
        public TMP_Text Check;
        public AvHit Hit;
        public bool Hover;
        public bool Active;
        public Action Invoke;
    }

    private sealed class MapTipTrigger : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public RectTransform Anchor;
        public Func<string> Title;
        public Func<string> Detail;

        public void OnPointerEnter(PointerEventData eventData) => ShowToolbarTip(Anchor, Title, Detail);
        public void OnPointerExit(PointerEventData eventData) => HideToolbarTip(Anchor);
        private void OnDisable() => HideToolbarTip(Anchor);
    }

    internal static void BindToolbarTip(Component target, Func<string> title, Func<string> detail)
    {
        if (target == null) return;
        GameObject host = target.gameObject;
        RectTransform anchor = target as RectTransform ?? target.GetComponent<RectTransform>();
        if (target is AvControl ctrl)
        {
            AvHit hit = ctrl.GetComponentInChildren<AvHit>(true);
            if (hit != null) host = hit.gameObject;
            anchor = ctrl.Rect;
        }
        else if (target is Graphic g)
        {
            g.raycastTarget = true;
        }
        MapTipTrigger trig = host.GetComponent<MapTipTrigger>() ?? host.AddComponent<MapTipTrigger>();
        trig.Anchor = anchor;
        trig.Title = title;
        trig.Detail = detail;
    }

    internal static RectTransform Root => root;
    internal static RectTransform SelectionSlot { get; private set; }
    internal static RectTransform ViewSlot { get; private set; }
    internal static AvFooter Footer { get; private set; }
    internal static bool Folded { get; private set; }
    internal static bool Shown => root != null && root.gameObject.activeInHierarchy;
    internal static Rect MapArea { get; private set; }
    internal static float LayersWidth => layers != null ? layers.sizeDelta.x : 440f;

    internal static Rect GetLayersCollarExclusion(float mapH) =>
        layers != null && layers.gameObject.activeSelf
            ? new Rect(Inset - 4f, mapH - Inset - LayersHeight - 4f, layers.sizeDelta.x + 8f, LayersHeight + 8f)
            : default;

    internal static Rect GetSelectCollarExclusion() =>
        selectRoot != null && selectRoot.gameObject.activeSelf
            ? new Rect(Inset - 4f, Inset - 4f, selectRoot.sizeDelta.x + 8f, SelectHeight + 8f)
            : default;

    internal static Rect GetPromptCollarExclusion(float mapW, float mapH) =>
        promptRoot != null && promptRoot.gameObject.activeSelf
            ? new Rect(mapW * 0.5f - promptRoot.sizeDelta.x * 0.5f - 6f, mapH - Inset - 35f - 4f, promptRoot.sizeDelta.x + 12f, 38f)
            : default;

    internal static float Height(float canvasHeight) => 0f;

    internal static void Ensure(Canvas canvas, MfdLayout.Columns columns)
    {
        if (canvas == null) return;
        MapArea = columns.Map;
        if (root == null || root.parent != canvas.transform) Build(canvas);

        if (!root.gameObject.activeSelf) root.gameObject.SetActive(true);
        root.anchorMin = root.anchorMax = new Vector2(0.5f, 0.5f);
        root.pivot = new Vector2(0f, 1f);
        root.anchoredPosition = MfdLayout.TopLeftOf(columns.Map);
        root.sizeDelta = Vector2.zero;

        PlaceLayers(columns.Map);
        PlaceSelect(columns.Map);
        PlacePrompt(columns.Map);
        ReliefMapHud.SyncLayout(canvas, columns.Map);

        if (lastStyleGen != AvStyleHost.FuiGeneration) Restyle();
        RequestRefresh();
    }

    private static void Build(Canvas canvas)
    {
        Reset();
        var layer = (RectTransform)canvas.transform;
        root = AvLay.Child(layer, Name);
        AvLay.Nest(root, false);
        ticker = root.gameObject.AddComponent<AvTicker>();

        // Inactive slots so legacy MapSelectionDeck / MfdMapOrbitControls dock silently without drawing duplicate cards.
        SelectionSlot = AvLay.Child(root, "SelectionSlot");
        SelectionSlot.gameObject.SetActive(false);
        ViewSlot = AvLay.Child(root, "ViewSlot");
        ViewSlot.gameObject.SetActive(false);
        Footer = new AvFooter(root);
        Footer.Rect.gameObject.SetActive(false);

        BuildLayersPill(layer);
        BuildSelectPill(layer);
        BuildSelectMenu(layer);
        BuildPromptPill(layer);
        BuildToolbarTip(layer);

        root.gameObject.AddComponent<AvHelpScope>().Footer = Footer;
        ticker.Register(new AvRestyleHook(Restyle));
        ticker.Add(-1, AvTickRate.Fast, Tick);
        ticker.Frame = WatchMenu;
        MapUiPointer.Register(layers);
        MapUiPointer.Register(selectRoot);
        lastStyleGen = -1;
        Restyle();
    }

    private static void BuildLayersPill(RectTransform layer)
    {
        layers = AvLay.Child(layer, LayersName);
        AvLay.Nest(layers, true);
        layers.anchorMin = layers.anchorMax = new Vector2(0.5f, 0.5f);
        layers.pivot = new Vector2(0f, 1f);

        layersPlate = MfdChromeLay.SmokedGlass(layers, "Plate");
        AvLay.Fill(layersPlate.rectTransform);
        layersPlate.raycastTarget = true;

        layersIcon = AvIcons.Make(layers, AvIcon.LayersSubtract, 15f, Color.white);
        layersIcon.raycastTarget = false;

        strToggle = MakeIconTool(layers, AvIcon.World, ToggleStrMaster,
            "Strategic Overlay", "STR master switch. Cyan = active.");
        frontsToggle = MakeIconTool(layers, AvIcon.Flag, ToggleFrontsLayer,
            "Fronts & Zones", "Frontline, trenches, zones and front HQs.");
        operationToggle = MakeIconTool(layers, AvIcon.Swords, ToggleOperationLayer,
            "Operations & Logistics", "Supply links, active offensives and regiments.");
        sortiesToggle = MakeIconTool(layers, AvIcon.CallDown, ToggleSortiesLayer,
            "Sorties & Halos", "OPS sites, cyber/SOF halos and battle flares.");

        layersSep = AvLay.Solid(layers, "Sep", Color.clear);
        layersSep.raycastTarget = false;

        roadsToggle = MakeIconTool(layers, AvIcon.FlightPath, ToggleRoadsLayer,
            "Road Network", "Toggle 3D terrain road network overlay.");
        controlToggle = MakeIconTool(layers, AvIcon.Territory, ToggleControlLayer,
            "Control Field", "Toggle territorial faction control field.");
        supplyToggle = MakeIconTool(layers, AvIcon.Truck, ToggleSupplyLayer,
            "Supply Routes", "Toggle logistics supply flow routes.");
        industryToggle = MakeIconTool(layers, AvIcon.BuildingFactory, ToggleIndustryLayer,
            "Industry Sites", "Toggle industrial facilities and hubs.");
        threatToggle = MakeIconTool(layers, AvIcon.Sam, ToggleThreatLayer,
            "Threat Rings", "Toggle SAM and hostile threat envelopes.");
        minisToggle = MakeIconTool(layers, AvIcon.Tank, ToggleMinisLayer,
            "3D Unit Minis", "Toggle 3D unit silhouette models on relief.");

        // Hidden SimHook readout preserved for compatibility.
        theaterLine = AvText.Make(layers, "Line", AvTextRole.Micro, "", TextAlignmentOptions.MidlineLeft);
        MfdChromeLay.Place(theaterLine.rectTransform, new Rect(0f, 0f, 1f, 1f));
        theaterLine.enabled = false;
        theaterLine.raycastTarget = false;
        lastTheaterLine = null;
    }

    private static AvControl MakeIconTool(RectTransform parent, AvIcon icon, Action onClick, string tipTitleText, string tipDetailText)
    {
        AvControl c = AvControl.Make(parent, new AvControl.Spec("", onClick, AvButtonStyle.Quiet, icon));
        c.SetRadius(0f);
        c.Bracket = 0f;
        c.Flat = true;
        c.SetGlyphSize(15f);
        c.SetIcon(icon);
        BindToolbarTip(c, () => tipTitleText, () => tipDetailText);
        return c;
    }

    private static void BuildSelectPill(RectTransform layer)
    {
        selectRoot = AvLay.Child(layer, SelectName);
        AvLay.Nest(selectRoot, true);
        selectRoot.anchorMin = selectRoot.anchorMax = new Vector2(0.5f, 0.5f);
        selectRoot.pivot = new Vector2(0f, 0f);

        selectPlate = MfdChromeLay.SmokedGlass(selectRoot, "Plate");
        AvLay.Fill(selectPlate.rectTransform);
        selectPlate.raycastTarget = true;

        selectIcon = AvIcons.Make(selectRoot, AvIcon.Crosshair, 14f, Color.white);
        selectIcon.raycastTarget = false;

        clickToggle = AvControl.Make(selectRoot, new AvControl.Spec("", ToggleClickMode, AvButtonStyle.Quiet, AvIcon.Plus));
        clickToggle.SetRadius(0f);
        clickToggle.Bracket = 0f;
        clickToggle.Flat = true;
        clickToggle.SetGlyphSize(15f);
        clickToggle.SetIcon(AvIcon.Plus);
        BindToolbarTip(clickToggle,
            () => lastAdds ? "Click Adds" : "Click Replaces",
            () => lastAdds ? "Click adds track to selection." : "Click selects only that track.");

        dragToggle = AvControl.Make(selectRoot, new AvControl.Spec("", ToggleDragMode, AvButtonStyle.Quiet, AvIcon.ChartArrows));
        dragToggle.SetRadius(0f);
        dragToggle.Bracket = 0f;
        dragToggle.Flat = true;
        dragToggle.SetGlyphSize(15f);
        dragToggle.SetIcon(AvIcon.ChartArrows);
        BindToolbarTip(dragToggle,
            () => lastBoxes ? "Drag Box Select" : "Drag Pans Map",
            () => lastBoxes ? "Left-drag draws a selection box." : "Left-drag pans the tactical map.");

        boxDrop = AvControl.Make(selectRoot, new AvControl.Spec("", ToggleSelectMenu, AvButtonStyle.Quiet, AvIcon.ChevronDown));
        boxDrop.SetRadius(0f);
        boxDrop.Bracket = 0f;
        boxDrop.Flat = true;
        if (boxDrop.Glyph != null)
        {
            AvIcons.Set(boxDrop.Glyph, AvIcon.ChevronDown, 10f);
            RectTransform chev = boxDrop.Glyph.rectTransform;
            chev.anchorMin = chev.anchorMax = chev.pivot = new Vector2(1f, 0.5f);
            chev.sizeDelta = new Vector2(10f, 10f);
            chev.anchoredPosition = new Vector2(-4f, 0f);
        }
        boxSideIcon = AvIcons.Make(boxDrop.Rect, AvIcon.UsersGroup, 13.5f, Color.white);
        boxSideIcon.raycastTarget = false;
        RectTransform sideRt = boxSideIcon.rectTransform;
        sideRt.anchorMin = sideRt.anchorMax = sideRt.pivot = new Vector2(0f, 0.5f);
        sideRt.sizeDelta = new Vector2(14f, 14f);
        sideRt.anchoredPosition = new Vector2(6f, 0f);
        BindToolbarTip(boxDrop,
            () => lastBoxSide == MapBoxSide.Hostile ? "Box: Hostile Only"
                : lastBoxSide == MapBoxSide.Friendly ? "Box: Own Forces" : "Box: All Forces",
            () => "Filter tracks included in box selection.");

        selectSep1 = AvLay.Solid(selectRoot, "Sep1", Color.clear);
        selectSep1.raycastTarget = false;

        trackCountIcon = AvIcons.Make(selectRoot, AvIcon.Target, 12f, Color.white);
        trackCountIcon.raycastTarget = false;
        trackCountText = AvText.Make(selectRoot, "TrackCount", AvTextRole.DataSmall, "0", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(trackCountText, false);
        trackCountText.raycastTarget = false;

        selectSep2 = AvLay.Solid(selectRoot, "Sep2", Color.clear);
        selectSep2.raycastTarget = false;

        frameBtn = MakeIconTool(selectRoot, AvIcon.Focus2, MfdMapInteractions.FrameSelection,
            "Frame Selection", "Centre map camera on selected tracks.");
        typeBtn = MakeIconTool(selectRoot, AvIcon.Stack2, MfdMapInteractions.SelectSameType,
            "Select Same Type", "Select all visible tracks of same type and side.");
        clearBtn = MakeIconTool(selectRoot, AvIcon.X, MfdMapInteractions.ClearSelectionTool,
            "Clear Selection", "Deselect all selected map tracks.");
    }

    private static void BuildToolbarTip(RectTransform layer)
    {
        tipRoot = AvLay.Child(layer, TipName);
        AvLay.Nest(tipRoot, false);
        tipRoot.anchorMin = tipRoot.anchorMax = new Vector2(0.5f, 0.5f);
        tipRoot.pivot = new Vector2(0.5f, 0f);

        tipPlate = MfdChromeLay.SmokedGlass(tipRoot, "Plate");
        AvLay.Fill(tipPlate.rectTransform);
        tipPlate.raycastTarget = false;

        tipTitle = AvText.Make(tipRoot, "Title", AvTextRole.Label, "", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(tipTitle, false);
        tipTitle.raycastTarget = false;

        tipDetail = AvText.Make(tipRoot, "Detail", AvTextRole.Micro, "", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(tipDetail, false);
        tipDetail.raycastTarget = false;

        tipRoot.gameObject.SetActive(false);
    }

    private static void BuildSelectMenu(RectTransform layer)
    {
        selectMenu = AvLay.Child(layer, SelectMenuName);
        AvLay.Nest(selectMenu, true);
        selectMenu.anchorMin = selectMenu.anchorMax = new Vector2(0.5f, 0.5f);
        selectMenu.pivot = new Vector2(0f, 0f);

        selectMenuPlate = MfdChromeLay.SmokedGlass(selectMenu, "Plate");
        AvLay.Fill(selectMenuPlate.rectTransform);
        selectMenuPlate.raycastTarget = true;

        for (int i = 0; i < 3; i++)
        {
            RectTransform rt = AvLay.Child(selectMenu, "Opt " + i);
            AvFrame fr = AvFrame.Add(rt, "Frame", default);
            fr.Radius = 0f;
            fr.Stroke = 0f;
            AvLay.Fill(fr.rectTransform);

            TMP_Text lbl = AvText.Make(rt, "Label", AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(lbl, false);
            lbl.raycastTarget = false;
            MfdChromeLay.Place(lbl.rectTransform, new Rect(10f, 0f, MenuWidth - MenuPad * 2f - 30f, MenuRowH));

            TMP_Text chk = AvIcons.Make(rt, AvIcon.Check, 14f, Color.white);
            chk.raycastTarget = false;
            MfdChromeLay.Place(chk.rectTransform, new Rect(MenuWidth - MenuPad * 2f - 22f, -(MenuRowH - 14f) * 0.5f, 14f, 14f));

            var opt = new MenuOption { Rect = rt, Frame = fr, Label = lbl, Check = chk };
            AvHit hit = AvHit.On(fr);
            hit.Hover = h => { opt.Hover = h; PaintMenuOption(opt); };
            hit.Click = e =>
            {
                if (e.button != PointerEventData.InputButton.Left) return;
                opt.Invoke?.Invoke();
                CloseSelectMenu();
            };
            opt.Hit = hit;
            menuOptions.Add(opt);
        }
        selectMenu.gameObject.SetActive(false);
    }

    private static void BuildPromptPill(RectTransform layer)
    {
        promptRoot = AvLay.Child(layer, PromptName);
        AvLay.Nest(promptRoot, false);
        promptRoot.anchorMin = promptRoot.anchorMax = new Vector2(0.5f, 0.5f);
        promptRoot.pivot = new Vector2(0.5f, 1f);

        promptPlate = MfdChromeLay.SmokedGlass(promptRoot, "Plate");
        AvLay.Fill(promptPlate.rectTransform);

        promptIcon = AvIcons.Make(promptRoot, AvIcon.Crosshair, 14f, Color.white);
        promptIcon.raycastTarget = false;
        promptText = AvText.Make(promptRoot, "Text", AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(promptText, false);
        promptText.raycastTarget = false;

        promptRoot.gameObject.SetActive(false);
    }

    private static void PlaceLayers(Rect map)
    {
        if (layers == null) return;
        layers.anchoredPosition = new Vector2(map.x + Inset, map.y - Inset);
        if (!layers.gameObject.activeSelf) layers.gameObject.SetActive(true);

        float cy = -(LayersHeight - IconBtnH) * 0.5f;
        float x = 9f;
        MfdChromeLay.Place(layersIcon.rectTransform, new Rect(x, -(LayersHeight - 15f) * 0.5f, 15f, 15f));
        x += 20f;

        x = PlaceIconBtn(strToggle, x, cy, IconBtnW);
        x = PlaceIconBtn(frontsToggle, x, cy, IconBtnW);
        x = PlaceIconBtn(operationToggle, x, cy, IconBtnW);
        x = PlaceIconBtn(sortiesToggle, x, cy, IconBtnW);

        if (layersSep != null)
        {
            MfdChromeLay.Place(layersSep.rectTransform, new Rect(x + 3f, -(LayersHeight - 18f) * 0.5f, 1f, 18f));
            x += 9f;
        }

        x = PlaceIconBtn(roadsToggle, x, cy, IconBtnW);
        x = PlaceIconBtn(controlToggle, x, cy, IconBtnW);
        x = PlaceIconBtn(supplyToggle, x, cy, IconBtnW);
        x = PlaceIconBtn(industryToggle, x, cy, IconBtnW);
        x = PlaceIconBtn(threatToggle, x, cy, IconBtnW);
        x = PlaceIconBtn(minisToggle, x, cy, IconBtnW);

        layers.sizeDelta = new Vector2(x + 5f, LayersHeight);
        layers.SetAsLastSibling();
    }

    private static float PlaceIconBtn(AvControl ctrl, float x, float y, float w)
    {
        MfdChromeLay.Place(ctrl.Rect, new Rect(x, y, w, IconBtnH));
        return x + w + IconGap;
    }

    private static void PlaceSelect(Rect map)
    {
        if (selectRoot == null) return;
        selectRoot.anchoredPosition = new Vector2(map.x + Inset, map.y - map.height + Inset);
        if (!selectRoot.gameObject.activeSelf) selectRoot.gameObject.SetActive(true);
        LayoutSelectPill();
        selectRoot.SetAsLastSibling();
        if (selectMenuOpen && selectMenu != null) selectMenu.SetAsLastSibling();
    }

    private static void LayoutSelectPill()
    {
        if (selectRoot == null) return;
        float x = 9f;
        float cy = -(SelectHeight - IconBtnH) * 0.5f;

        MfdChromeLay.Place(selectIcon.rectTransform, new Rect(x, -(SelectHeight - 14f) * 0.5f, 14f, 14f));
        x += 19f;

        x = PlaceIconBtn(clickToggle, x, cy, IconBtnW);
        x = PlaceIconBtn(dragToggle, x, cy, IconBtnW);
        x = PlaceIconBtn(boxDrop, x, cy, 38f);

        MfdChromeLay.Place(selectSep1.rectTransform, new Rect(x + 2f, -(SelectHeight - 18f) * 0.5f, 1f, 18f));
        x += 8f;

        bool anySelected = lastTrackCount > 0;
        MfdChromeLay.Place(trackCountIcon.rectTransform, new Rect(x, -(SelectHeight - 12f) * 0.5f, 12f, 12f));
        x += 15f;
        float countW = Mathf.Max(14f, Mathf.Ceil(AvText.Width(trackCountText)) + 4f);
        MfdChromeLay.Place(trackCountText.rectTransform, new Rect(x, 0f, countW, SelectHeight));
        x += countW + 4f;

        selectSep2.gameObject.SetActive(anySelected);
        frameBtn.gameObject.SetActive(anySelected);
        typeBtn.gameObject.SetActive(anySelected);
        clearBtn.gameObject.SetActive(anySelected);

        if (anySelected)
        {
            MfdChromeLay.Place(selectSep2.rectTransform, new Rect(x, -(SelectHeight - 18f) * 0.5f, 1f, 18f));
            x += 7f;
            x = PlaceIconBtn(frameBtn, x, cy, IconBtnW);
            x = PlaceIconBtn(typeBtn, x, cy, IconBtnW);
            x = PlaceIconBtn(clearBtn, x, cy, IconBtnW);
        }

        selectRoot.sizeDelta = new Vector2(x + 5f, SelectHeight);
    }

    private static void PlacePrompt(Rect map)
    {
        if (promptRoot == null) return;
        string prompt = MapPicker.IsBusy ? MapPicker.Prompt : null;
        bool show = !string.IsNullOrEmpty(prompt);
        AvBind.Active(promptRoot, show);
        if (!show)
        {
            lastPrompt = null;
            return;
        }
        if (prompt != lastPrompt)
        {
            lastPrompt = prompt;
            AvText.Set(promptText, prompt + " · RMB place · Esc cancel");
        }
        float w = Mathf.Clamp(Mathf.Ceil(AvText.Width(promptText)) + 42f, 220f, Mathf.Max(220f, map.width - 580f));
        promptRoot.sizeDelta = new Vector2(w, 30f);
        promptRoot.anchoredPosition = new Vector2(map.x + map.width * 0.5f, map.y - Inset - 5f);
        MfdChromeLay.Place(promptIcon.rectTransform, new Rect(10f, -8f, 14f, 14f));
        MfdChromeLay.Place(promptText.rectTransform, new Rect(30f, 0f, w - 40f, 30f));
        promptRoot.SetAsLastSibling();
    }

    private static void ToggleSelectMenu()
    {
        if (selectMenuOpen) { CloseSelectMenu(); return; }
        selectMenuOpen = true;
        if (boxDrop != null) boxDrop.Latched = true;
        HideToolbarTip(boxDrop != null ? boxDrop.Rect : null);
        PopulateSelectMenu();
    }

    private static void ToggleClickMode()
    {
        var settings = CommandSettings.Current;
        if (settings != null && settings.MapClickAdds != null)
            settings.MapClickAdds.Value = !settings.MapClickAdds.Value;
        RequestRefresh();
        RefreshSelectPill();
        RefreshActiveTip();
    }

    private static void ToggleDragMode()
    {
        var settings = CommandSettings.Current;
        if (settings != null && settings.MapLeftDragBox != null)
            settings.MapLeftDragBox.Value = !settings.MapLeftDragBox.Value;
        RequestRefresh();
        RefreshSelectPill();
        RefreshActiveTip();
    }

    private static void PopulateSelectMenu()
    {
        if (selectMenu == null || selectRoot == null) return;
        var settings = CommandSettings.Current;
        MapBoxSide side = settings != null && settings.MapBoxSide != null ? settings.MapBoxSide.Value : MapBoxSide.All;

        SetOpt(0, "Box: all", side == MapBoxSide.All, () => { if (settings != null && settings.MapBoxSide != null) settings.MapBoxSide.Value = MapBoxSide.All; });
        SetOpt(1, "Box: hostile", side == MapBoxSide.Hostile, () => { if (settings != null && settings.MapBoxSide != null) settings.MapBoxSide.Value = MapBoxSide.Hostile; });
        SetOpt(2, "Box: own", side == MapBoxSide.Friendly, () => { if (settings != null && settings.MapBoxSide != null) settings.MapBoxSide.Value = MapBoxSide.Friendly; });

        for (int i = 0; i < menuOptions.Count; i++)
        {
            menuOptions[i].Rect.gameObject.SetActive(true);
            MfdChromeLay.Place(menuOptions[i].Rect, new Rect(MenuPad, -(MenuPad + i * (MenuRowH + MenuGap)), MenuWidth - MenuPad * 2f, MenuRowH));
            PaintMenuOption(menuOptions[i]);
        }

        float menuH = MenuPad * 2f + menuOptions.Count * MenuRowH + Mathf.Max(0, menuOptions.Count - 1) * MenuGap;
        selectMenu.sizeDelta = new Vector2(MenuWidth, menuH);
        float xOffset = boxDrop != null ? boxDrop.Rect.anchoredPosition.x : 80f;
        selectMenu.anchoredPosition = new Vector2(selectRoot.anchoredPosition.x + xOffset, selectRoot.anchoredPosition.y + SelectHeight + 6f);
        selectMenu.gameObject.SetActive(true);
        selectMenu.SetAsLastSibling();
        MapUiPointer.Register(selectMenu);
    }

    private static void SetOpt(int idx, string text, bool active, Action invoke)
    {
        MenuOption opt = menuOptions[idx];
        AvText.Set(opt.Label, text);
        opt.Active = active;
        opt.Hover = false;
        opt.Invoke = () => { invoke(); RequestRefresh(); RefreshSelectPill(); };
    }

    private static void CloseSelectMenu()
    {
        selectMenuOpen = false;
        if (boxDrop != null) boxDrop.Latched = false;
        if (selectMenu != null && selectMenu.gameObject.activeSelf)
        {
            selectMenu.gameObject.SetActive(false);
            MapUiPointer.Unregister(selectMenu);
        }
    }

    private static void WatchMenu()
    {
        if (!selectMenuOpen) return;
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            CloseSelectMenu();
            return;
        }
        if (!Input.GetMouseButtonDown(0) && !Input.GetMouseButtonDown(1)) return;
        Vector2 mouse = Input.mousePosition;
        if (!MapUiPointer.Contains(selectMenu, mouse) && !MapUiPointer.Contains(selectRoot, mouse))
            CloseSelectMenu();
    }

    internal static void ShowToolbarTip(RectTransform anchor, Func<string> titleFn, Func<string> detailFn)
    {
        if (tipRoot == null || anchor == null) return;
        activeTipAnchor = anchor;
        activeTipTitle = titleFn;
        activeTipDetail = detailFn;
        RefreshActiveTip();
    }

    internal static void HideToolbarTip(RectTransform anchor)
    {
        if (anchor != null && activeTipAnchor != null && anchor != activeTipAnchor) return;
        activeTipAnchor = null;
        activeTipTitle = null;
        activeTipDetail = null;
        if (tipRoot != null && tipRoot.gameObject.activeSelf) tipRoot.gameObject.SetActive(false);
    }

    private static void RefreshActiveTip()
    {
        if (tipRoot == null || activeTipAnchor == null || !activeTipAnchor.gameObject.activeInHierarchy)
        {
            if (tipRoot != null && tipRoot.gameObject.activeSelf) tipRoot.gameObject.SetActive(false);
            return;
        }

        string t = activeTipTitle != null ? activeTipTitle() : "";
        string d = activeTipDetail != null ? activeTipDetail() : "";
        if (string.IsNullOrEmpty(t) && string.IsNullOrEmpty(d))
        {
            tipRoot.gameObject.SetActive(false);
            return;
        }

        AvText.Set(tipTitle, t);
        AvText.Set(tipDetail, d);
        bool hasDetail = !string.IsNullOrEmpty(d);
        tipDetail.gameObject.SetActive(hasDetail);

        float w = Mathf.Clamp(Mathf.Max(AvText.Width(tipTitle), hasDetail ? AvText.Width(tipDetail) : 0f) + 18f, 96f, 260f);
        float h = hasDetail ? 38f : 22f;
        tipRoot.sizeDelta = new Vector2(w, h);
        MfdChromeLay.Place(tipTitle.rectTransform, new Rect(9f, -4f, w - 18f, 16f));
        if (hasDetail) MfdChromeLay.Place(tipDetail.rectTransform, new Rect(9f, -19f, w - 18f, 14f));

        RectTransform canvasRt = tipRoot.parent as RectTransform;
        if (canvasRt != null)
        {
            var corners = new Vector3[4];
            activeTipAnchor.GetWorldCorners(corners);
            Vector2 bl = canvasRt.InverseTransformPoint(corners[0]);
            Vector2 tr = canvasRt.InverseTransformPoint(corners[2]);
            float centerX = (bl.x + tr.x) * 0.5f;
            float mapCenterY = MapArea.width > 1f ? MapArea.y - MapArea.height * 0.5f : 0f;
            bool placeAbove = tr.y < mapCenterY;

            float minX = MapArea.width > 1f ? MapArea.x + 8f + w * 0.5f : centerX;
            float maxX = MapArea.width > 1f ? MapArea.xMax - 8f - w * 0.5f : centerX;
            float clampedX = minX <= maxX ? Mathf.Clamp(centerX, minX, maxX) : centerX;

            tipRoot.pivot = placeAbove ? new Vector2(0.5f, 0f) : new Vector2(0.5f, 1f);
            tipRoot.anchoredPosition = new Vector2(clampedX, placeAbove ? tr.y + 6f : bl.y - 6f);
        }

        PaintTip();
        tipRoot.gameObject.SetActive(true);
        tipRoot.SetAsLastSibling();
    }

    private static void PaintTip()
    {
        if (tipPlate == null) return;
        MfdChromeLay.PaintSmoked(tipPlate, solid: true);
        if (tipTitle != null) tipTitle.color = AvStyleHost.FuiColor("ink", AvTheme.TextPrimary);
        if (tipDetail != null) tipDetail.color = AvStyleHost.FuiColor("ink-dim", AvTheme.Dim);
    }

    private static void Tick()
    {
        if (layers == null || !layers.gameObject.activeInHierarchy) return;
        if (lastStyleGen != AvStyleHost.FuiGeneration) Restyle();
        if (Time.unscaledTime < nextRead) return;
        nextRead = Time.unscaledTime + 0.12f;

        RefreshTheaterStrip();
        RefreshSelectPill();
        PlacePrompt(MapArea);
    }

    private static void RefreshSelectPill()
    {
        if (selectRoot == null) return;

        var settings = CommandSettings.Current;
        bool adds = settings == null || settings.MapClickAdds == null || settings.MapClickAdds.Value;
        bool boxes = settings != null && settings.MapLeftDragBox != null && settings.MapLeftDragBox.Value;
        MapBoxSide side = settings != null && settings.MapBoxSide != null ? settings.MapBoxSide.Value : MapBoxSide.All;

        DynamicMap map = SceneSingleton<DynamicMap>.i;
        int total = map != null && map.selectedIcons != null ? map.selectedIcons.Count : 0;

        bool changed = total != lastTrackCount || adds != lastAdds || boxes != lastBoxes || side != lastBoxSide;
        if (!changed) return;

        lastTrackCount = total;
        lastAdds = adds;
        lastBoxes = boxes;
        lastBoxSide = side;

        clickToggle.SetIcon(adds ? AvIcon.Plus : AvIcon.Target);
        clickToggle.Latched = adds;
        dragToggle.SetIcon(boxes ? AvIcon.Maximize : AvIcon.ChartArrows);
        dragToggle.Latched = boxes;
        if (boxSideIcon != null)
        {
            AvIcons.Set(boxSideIcon, side == MapBoxSide.Hostile ? AvIcon.Hostile : side == MapBoxSide.Friendly ? AvIcon.Shield : AvIcon.UsersGroup, 13.5f);
            UpdateBoxIconColor(side);
        }

        AvText.Set(trackCountText, AvNum.Fixed(total, 0));
        Color countColor = total > 0
            ? AvStyleHost.FuiColor("picked", AvTheme.Picked)
            : AvStyleHost.FuiColor("ink-dim", AvTheme.Dim);
        trackCountText.color = countColor;
        if (trackCountIcon != null) trackCountIcon.color = countColor;

        LayoutSelectPill();
    }

    private static void UpdateBoxIconColor(MapBoxSide side)
    {
        if (boxSideIcon == null) return;
        boxSideIcon.color = side == MapBoxSide.Hostile
            ? AvStyleHost.FuiColor("danger", AvTheme.Alert)
            : side == MapBoxSide.Friendly
                ? AvStyleHost.FuiColor("select", AvTheme.Accent)
                : AvStyleHost.FuiColor("ink", AvTheme.TextPrimary);
    }

    private static void ToggleStrMaster()
    {
        CommandOverlayState.SetWarLayerEnabled(!CommandOverlayState.WarLayerEnabled);
        RefreshTheaterStrip();
    }

    private static void ToggleRoadsLayer()
    {
        RoadMapOverlay roads = RoadMapOverlay.Active;
        if (roads != null)
        {
            roads.SetVisible(!roads.Visible);
        }
        else
        {
            CommandSettings settings = CommandSettings.Current;
            if (settings != null && settings.MapRoads != null)
                settings.MapRoads.Value = !settings.MapRoads.Value;
        }
        RefreshTheaterStrip();
    }

    private static void ToggleControlLayer()
    {
        ComMapOverlay com = ComMapOverlay.Active;
        if (com != null) com.SetControlFieldVisible(!com.ControlFieldVisible);
        RefreshTheaterStrip();
    }

    private static void ToggleSupplyLayer()
    {
        LogisticsMapOverlay log = LogisticsMapOverlay.Active;
        if (log != null) log.SetSupplyVisible(!log.SupplyVisible);
        RefreshTheaterStrip();
    }

    private static void ToggleIndustryLayer()
    {
        LogisticsMapOverlay log = LogisticsMapOverlay.Active;
        if (log != null) log.SetIndustryVisible(!log.IndustryVisible);
        RefreshTheaterStrip();
    }

    private static void ToggleThreatLayer()
    {
        CommandSettings s = CommandSettings.Current;
        if (s != null && s.ThreatHeat != null) s.ThreatHeat.Value = !s.ThreatHeat.Value;
        RefreshTheaterStrip();
    }

    private static void ToggleMinisLayer()
    {
        CommandSettings s = CommandSettings.Current;
        if (s != null && s.MapMinis3D != null) s.MapMinis3D.Value = !s.MapMinis3D.Value;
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

        if (roadsToggle != null)
        {
            RoadMapOverlay roads = RoadMapOverlay.Active;
            bool roadsOn = roads != null
                ? roads.Visible
                : CommandSettings.Current != null && CommandSettings.Current.MapRoads != null && CommandSettings.Current.MapRoads.Value;
            roadsToggle.Latched = roadsOn;
        }
        ComMapOverlay com = ComMapOverlay.Active;
        LogisticsMapOverlay log = LogisticsMapOverlay.Active;
        CommandSettings settings = CommandSettings.Current;
        if (controlToggle != null) controlToggle.Latched = com != null && com.ControlFieldVisible;
        if (supplyToggle != null) supplyToggle.Latched = log != null && log.SupplyVisible;
        if (industryToggle != null) industryToggle.Latched = log != null && log.IndustryVisible;
        if (threatToggle != null) threatToggle.Latched = settings != null && settings.ThreatHeat != null && settings.ThreatHeat.Value;
        if (minisToggle != null) minisToggle.Latched = settings != null && settings.MapMinis3D != null && settings.MapMinis3D.Value;

        string text = BuildTheaterLine(hub != null ? hub.Current : null);
        if (text != lastTheaterLine)
        {
            lastTheaterLine = text;
            AvText.Set(theaterLine, text);
        }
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
            bool enabled = CommandOverlayState.WarLayerEnabled;
            if (cachedTheaterValid && cachedWarAvail && cachedWarEnabled == enabled &&
                cachedLocalSide == side && cachedHasSeat == seat.HasPlayerSeat &&
                cachedFrontCount == frontCount && cachedVmFaction == faction)
                return lastTheaterLine;
            cachedTheaterValid = true;
            cachedWarAvail = true;
            cachedWarEnabled = enabled;
            cachedLocalSide = side;
            cachedHasSeat = seat.HasPlayerSeat;
            cachedFrontCount = frontCount;
            cachedVmFaction = faction;
            string modeText = !enabled ? "STR HIDDEN"
                : seat.HasPlayerSeat ? "CMD SEATED" : "AI COMMAND";
            string facPart = string.IsNullOrEmpty(faction) ? "" : " · " + faction;
            return modeText + facPart + " · " + frontCount.ToString(CultureInfo.InvariantCulture) + (frontCount == 1 ? " FRONT" : " FRONTS");
        }
        if (TheaterState.War != null && vm != null)
        {
            cachedTheaterValid = false;
            return StrPanelText.LayerLine(vm);
        }
        if (cachedTheaterValid && !cachedWarAvail && cachedVmFaction == faction && cachedWarObj == null)
            return lastTheaterLine;
        cachedTheaterValid = true;
        cachedWarAvail = false;
        cachedWarObj = null;
        cachedVmFaction = faction;
        return string.IsNullOrEmpty(faction) ? "THEATER STANDBY" : "THEATER STANDBY · " + faction;
    }

    private static string ResolveLocalFactionTag()
    {
        if (!GameAccess.TryGetLocalFaction(out FactionHQ hq) || hq == null || hq.faction == null)
        {
            cachedFactionHq = null;
            cachedFaction = null;
            cachedFactionTag = "";
            return "";
        }
        if (hq == cachedFactionHq && hq.faction == cachedFaction) return cachedFactionTag;
        cachedFactionHq = hq;
        cachedFaction = hq.faction;
        string tag = hq.faction.factionTag;
        if (!string.IsNullOrWhiteSpace(tag)) cachedFactionTag = tag.Trim().ToUpperInvariant();
        else
        {
            string name = hq.faction.factionName;
            cachedFactionTag = string.IsNullOrWhiteSpace(name) ? "" : name.Trim().ToUpperInvariant();
        }
        return cachedFactionTag;
    }

    internal static void RequestRefresh()
    {
        nextRead = 0f;
        lastTrackCount = -1;
    }

    internal static void SetFolded(bool folded)
    {
        Folded = folded;
    }

    internal static void Open()
    {
        SetFolded(false);
        if (root == null && MfdRailPatch.IsApplied) MfdRailPatch.ReLayoutNow();
        RequestRefresh();
    }

    private static void Restyle()
    {
        lastStyleGen = AvStyleHost.FuiGeneration;
        MfdChromeLay.PaintSmoked(layersPlate);
        MfdChromeLay.PaintSmoked(selectPlate);
        MfdChromeLay.PaintSmoked(selectMenuPlate, solid: true);
        PaintTip();
        if (promptPlate != null)
        {
            Color caution = AvStyleHost.FuiColor("caution", AvTheme.Warning);
            Color bg = AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground).WithAlpha(0.94f);
            promptPlate.Paint(bg, caution.WithAlpha(0.85f));
            if (promptIcon != null) promptIcon.color = caution;
            if (promptText != null) promptText.color = AvStyleHost.FuiColor("ink", AvTheme.TextPrimary);
        }

        Color muted = AvStyleHost.FuiColor("ink-muted", AvTheme.Disabled);
        Color hairline = AvStyleHost.FuiColor("frame", AvTheme.Frame);
        if (layersIcon != null) layersIcon.color = muted;
        if (layersSep != null) layersSep.color = hairline;
        if (selectIcon != null) selectIcon.color = muted;
        if (selectSep1 != null) selectSep1.color = hairline;
        if (selectSep2 != null) selectSep2.color = hairline;
        Color countColor = lastTrackCount > 0
            ? AvStyleHost.FuiColor("picked", AvTheme.Picked)
            : AvStyleHost.FuiColor("ink-dim", AvTheme.Dim);
        if (trackCountText != null) trackCountText.color = countColor;
        if (trackCountIcon != null) trackCountIcon.color = countColor;
        UpdateBoxIconColor(lastBoxSide);

        RestyleControl(strToggle);
        RestyleControl(frontsToggle);
        RestyleControl(operationToggle);
        RestyleControl(sortiesToggle);
        RestyleControl(roadsToggle);
        RestyleControl(controlToggle);
        RestyleControl(supplyToggle);
        RestyleControl(industryToggle);
        RestyleControl(threatToggle);
        RestyleControl(minisToggle);
        RestyleControl(clickToggle);
        RestyleControl(dragToggle);
        RestyleControl(boxDrop);
        RestyleControl(frameBtn);
        RestyleControl(typeBtn);
        RestyleControl(clearBtn);
        for (int i = 0; i < menuOptions.Count; i++) PaintMenuOption(menuOptions[i]);
    }

    private static void RestyleControl(AvControl c)
    {
        if (c != null) c.Restyle();
    }

    private static void PaintMenuOption(MenuOption opt)
    {
        if (opt == null) return;
        Color ink = AvStyleHost.FuiColor("ink", AvTheme.TextPrimary);
        Color dim = AvStyleHost.FuiColor("ink-dim", AvTheme.Dim);
        Color select = AvStyleHost.FuiColor("select", AvTheme.Accent);
        Color hoverFill = AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised);

        opt.Frame.Paint(opt.Hover ? hoverFill : Color.clear, Color.clear);
        opt.Label.color = opt.Active || opt.Hover ? ink : dim;
        opt.Check.gameObject.SetActive(opt.Active);
        opt.Check.color = select;
    }

    internal static void Hide()
    {
        CloseSelectMenu();
        HideToolbarTip(null);
        if (root != null) root.gameObject.SetActive(false);
        if (layers != null) layers.gameObject.SetActive(false);
        if (selectRoot != null) selectRoot.gameObject.SetActive(false);
        if (promptRoot != null) promptRoot.gameObject.SetActive(false);
        ReliefMapHud.Hide();
    }

    internal static void Reset()
    {
        CloseSelectMenu();
        HideToolbarTip(null);
        if (layers != null) { MapUiPointer.Unregister(layers); UnityEngine.Object.Destroy(layers.gameObject); }
        if (selectRoot != null) { MapUiPointer.Unregister(selectRoot); UnityEngine.Object.Destroy(selectRoot.gameObject); }
        if (selectMenu != null) { MapUiPointer.Unregister(selectMenu); UnityEngine.Object.Destroy(selectMenu.gameObject); }
        if (promptRoot != null) UnityEngine.Object.Destroy(promptRoot.gameObject);
        if (tipRoot != null) UnityEngine.Object.Destroy(tipRoot.gameObject);
        if (root != null)
        {
            root.gameObject.SetActive(false);
            root.name = Name + ".Retired";
            UnityEngine.Object.Destroy(root.gameObject);
        }
        root = layers = selectRoot = selectMenu = promptRoot = tipRoot = null;
        SelectionSlot = ViewSlot = null;
        Footer = null;
        ticker = null;
        layersPlate = selectPlate = selectMenuPlate = promptPlate = tipPlate = null;
        layersSep = selectSep1 = selectSep2 = null;
        layersIcon = theaterLine = selectIcon = boxSideIcon = trackCountIcon = trackCountText = promptIcon = promptText = tipTitle = tipDetail = null;
        strToggle = frontsToggle = operationToggle = sortiesToggle = roadsToggle = null;
        controlToggle = supplyToggle = industryToggle = threatToggle = minisToggle = null;
        clickToggle = dragToggle = boxDrop = frameBtn = typeBtn = clearBtn = null;
        menuOptions.Clear();
        lastTheaterLine = lastPrompt = null;
        activeTipAnchor = null;
        activeTipTitle = null;
        activeTipDetail = null;
        cachedFactionHq = null;
        cachedFaction = null;
        cachedFactionTag = "";
        cachedTheaterValid = false;
        cachedVmFaction = null;
        cachedWarObj = null;
        selectMenuOpen = false;
        lastStyleGen = -1;
        lastTrackCount = -1;
        MapArea = default;
    }
}
