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

    internal const float HeaderHeight = 36f;
    internal const float RowHeight = 28f, RowPitch = 32f;

    private const float Inset = 12f;
    private const float LayersHeight = 36f;
    private const float SelectHeight = 36f;
    private const float IconBtnW = 28f;
    private const float IconBtnH = 26f;
    private const float IconGap = 3f;
    private const float MenuWidth = 152f;
    private const float MenuRowH = 32f;
    private const float MenuPad = 6f;
    private const float MenuGap = 2f;

    private static RectTransform root, layers, selectRoot, selectMenu, promptRoot;
    private static AvTicker ticker;
    private static AvFrame layersPlate, selectPlate, selectMenuPlate, promptPlate;
    private static Image selectSep1, selectSep2;
    private static TMP_Text theaterLine;
    private static TMP_Text selectIcon, boxSideIcon, trackCountIcon, trackCountText, promptIcon, promptText;
    private static bool layersOpen;
    private static AvControl layersButton;
    private static readonly AvControl[] layerButtons = new AvControl[8];
    private static readonly TMP_Text[] layerHeadings = new TMP_Text[2];
    private static AvControl strToggle, frontsToggle, operationToggle, sortiesToggle;
    private static AvControl controlToggle, supplyToggle, industryToggle, threatToggle;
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

    internal static RectTransform Root => root;
    internal static RectTransform SelectionSlot { get; private set; }
    internal static RectTransform ViewSlot { get; private set; }
    internal static bool Folded { get; private set; }
    internal static bool Shown => root != null && root.gameObject.activeInHierarchy;
    internal static Rect MapArea { get; private set; }
    internal static float LayersWidth => layers != null ? layers.sizeDelta.x : 116f;
    internal static float SelectionWidth => selectRoot != null ? selectRoot.sizeDelta.x : 180f;

    private static float layerTextScale = 1f;
    private static Canvas mapCanvas;
    private static MfdLayout.Columns layout;
    private static bool satelliteChrome;

    internal static void SyncMap(DynamicMap map)
    {
        if (!Shown || mapCanvas == null) return;
        bool next = MfdTerrainRelief.IsDrawing;
        if (next != (layout.Controls.height > 0f)) MfdRailPatch.ReLayoutNow();
        if (next != satelliteChrome) PlaceMode(next);
        if (next) SatelliteConsole.Sync();
        else ReliefMapHud.Tick(map);
    }

    private static void PlaceMode(bool satellite)
    {
        satelliteChrome = satellite;
        if (satellite)
        {
            CloseSelectMenu();
            SetLayersOpen(false);
            AvBind.Active(layers, false); AvBind.Active(selectRoot, false); AvBind.Active(promptRoot, false);
            ReliefMapHud.Hide();
            SatelliteConsole.Layout(mapCanvas, layout.Controls);
            return;
        }
        SatelliteConsole.Hide();
        PlaceLayers(layout.Map);
        PlaceSelect(layout.Map);
        PlacePrompt(layout.Map);
        ReliefMapHud.SyncLayout(mapCanvas, layout.Map);
    }

    private static float LayersTop(float mapW, float layerW) =>
        mapW - Inset * 2f >= layerW + 370f ? Inset : Inset + LayersHeight + 6f;

    internal static float Height(float canvasHeight) => 0f;

    internal static void Ensure(Canvas canvas, MfdLayout.Columns columns)
    {
        if (canvas == null) return;
        if (root == null || root.parent != canvas.transform) Build(canvas);
        mapCanvas = canvas;
        layout = columns;
        MapArea = columns.Map;
        layerTextScale = MfdLayout.ChartTextScale(canvas);

        if (!root.gameObject.activeSelf) root.gameObject.SetActive(true);
        root.anchorMin = root.anchorMax = new Vector2(0.5f, 0.5f);
        root.pivot = new Vector2(0f, 1f);
        root.anchoredPosition = MfdLayout.TopLeftOf(columns.Map);
        root.sizeDelta = Vector2.zero;

        PlaceMode(MfdTerrainRelief.IsDrawing);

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

        BuildLayersPill(layer);
        BuildSelectPill(layer);
        BuildSelectMenu(layer);
        BuildPromptPill(layer);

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

        layersButton = MakeIconTool(layers, AvIcon.LayersSubtract, ToggleLayers, MfdStrings.Map.Layers);
        AvTip.Set(layersButton.Rect, "Show or hide the map overlay controls.");
        string[] groups = { MfdStrings.Map.Theater, MfdStrings.Map.Overlays };
        for (int i = 0; i < groups.Length; i++)
        {
            layerHeadings[i] = AvText.Make(layers, "LayerGroup " + i, AvTextRole.Head, groups[i]);
            layerHeadings[i].raycastTarget = false;
        }
        layerButtons[0] = strToggle = MakeIconTool(layers, AvIcon.World, ToggleStrMaster, MfdStrings.Map.Strategic);
        layerButtons[1] = frontsToggle = MakeIconTool(layers, AvIcon.Flag, ToggleFrontsLayer, MfdStrings.Map.Fronts);
        layerButtons[2] = operationToggle = MakeIconTool(layers, AvIcon.Swords, ToggleOperationLayer, MfdStrings.Map.Operations);
        layerButtons[3] = sortiesToggle = MakeIconTool(layers, AvIcon.CallDown, ToggleSortiesLayer, MfdStrings.Map.Sorties);
        layerButtons[4] = controlToggle = MakeIconTool(layers, AvIcon.Territory, ToggleControlLayer, MfdStrings.Map.Territory);
        layerButtons[5] = threatToggle = MakeIconTool(layers, AvIcon.Sam, ToggleThreatLayer, MfdStrings.Map.Threats);
        layerButtons[6] = supplyToggle = MakeIconTool(layers, AvIcon.Truck, ToggleSupplyLayer, MfdStrings.Map.Supply);
        layerButtons[7] = industryToggle = MakeIconTool(layers, AvIcon.BuildingFactory, ToggleIndustryLayer, MfdStrings.Map.Industry);

        // Hidden SimHook readout preserved for compatibility.
        theaterLine = AvText.Make(layers, "Line", AvTextRole.Micro, "", TextAlignmentOptions.MidlineLeft);
        MfdChromeLay.Place(theaterLine.rectTransform, new Rect(0f, 0f, 1f, 1f));
        theaterLine.enabled = false;
        theaterLine.raycastTarget = false;
        lastTheaterLine = null;
    }

    private static AvControl MakeIconTool(RectTransform parent, AvIcon icon, Action onClick, string label = "")
    {
        AvControl c = AvControl.Make(parent, new AvControl.Spec(label, onClick, AvButtonStyle.Quiet, icon));
        c.SingleLine();
        c.SetLabelRole(AvTextRole.Prose);
        c.SetRadius(2f);
        c.Bracket = 0f;
        c.Flat = true;
        c.SetGlyphSize(16f);
        c.SetIcon(icon);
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

        dragToggle = AvControl.Make(selectRoot, new AvControl.Spec("", ToggleDragMode, AvButtonStyle.Quiet, AvIcon.ChartArrows));
        dragToggle.SetRadius(0f);
        dragToggle.Bracket = 0f;
        dragToggle.Flat = true;
        dragToggle.SetGlyphSize(15f);
        dragToggle.SetIcon(AvIcon.ChartArrows);

        boxDrop = AvControl.Make(selectRoot, new AvControl.Spec("", ToggleSelectMenu, AvButtonStyle.Quiet, AvIcon.ChevronDown));
        boxDrop.SetRadius(0f);
        boxDrop.Bracket = 0f;
        boxDrop.Flat = true;
        if (boxDrop.Glyph != null)
        {
            AvIcons.Set(boxDrop.Glyph, AvIcon.ChevronDown, 12f);
            RectTransform chev = boxDrop.Glyph.rectTransform;
            chev.anchorMin = chev.anchorMax = chev.pivot = new Vector2(1f, 0.5f);
            chev.sizeDelta = new Vector2(12f, 12f);
            chev.anchoredPosition = new Vector2(-4f, 0f);
        }
        boxSideIcon = AvIcons.Make(boxDrop.Rect, AvIcon.UsersGroup, 13.5f, Color.white);
        boxSideIcon.raycastTarget = false;
        RectTransform sideRt = boxSideIcon.rectTransform;
        sideRt.anchorMin = sideRt.anchorMax = sideRt.pivot = new Vector2(0f, 0.5f);
        sideRt.sizeDelta = new Vector2(14f, 14f);
        sideRt.anchoredPosition = new Vector2(6f, 0f);

        selectSep1 = AvLay.Solid(selectRoot, "Sep1", Color.clear);
        selectSep1.raycastTarget = false;

        trackCountIcon = AvIcons.Make(selectRoot, AvIcon.Target, 12f, Color.white);
        trackCountIcon.raycastTarget = false;
        trackCountText = AvText.Make(selectRoot, "TrackCount", AvTextRole.DataStrong, "0", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(trackCountText, false);
        trackCountText.raycastTarget = false;

        selectSep2 = AvLay.Solid(selectRoot, "Sep2", Color.clear);
        selectSep2.raycastTarget = false;

        frameBtn = MakeIconTool(selectRoot, AvIcon.Focus2, MfdMapInteractions.FrameSelection);
        typeBtn = MakeIconTool(selectRoot, AvIcon.Stack2, MfdMapInteractions.SelectSameType);
        clearBtn = MakeIconTool(selectRoot, AvIcon.X, MfdMapInteractions.ClearSelectionTool);
        AvTip.Set(clickToggle.Rect, "Toggle whether a click adds to the current selection.");
        AvTip.Set(dragToggle.Rect, "Use left drag to draw a selection box.");
        AvTip.Set(boxDrop.Rect, "Choose which side a selection box includes.");
        AvTip.Set(frameBtn.Rect, "Fit the selected icons in the map view.");
        AvTip.Set(typeBtn.Rect, "Select icons of the same type.");
        AvTip.Set(clearBtn.Rect, "Clear the current selection.");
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

            TMP_Text lbl = AvText.Make(rt, "Label", AvTextRole.Prose, "", TextAlignmentOptions.MidlineLeft);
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
        promptText = AvText.Make(promptRoot, "Text", AvTextRole.Head, "", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(promptText, true);
        promptText.raycastTarget = false;

        promptRoot.gameObject.SetActive(false);
    }

    private static void PlaceLayers(Rect map)
    {
        if (layers == null) return;
        if (!layers.gameObject.activeSelf) layers.gameObject.SetActive(true);

        const float headerW = 110f, cellW = 118f, pad = 8f, row = 32f, gap = 4f, groupHeader = 25f;
        const float groupH = groupHeader + 2f * (row + gap) + 4f;
        MfdChromeLay.Place(layersButton.Rect, new Rect(3f, -3f, headerW - 6f, LayersHeight - 6f));
        for (int g = 0; g < layerHeadings.Length; g++)
        {
            float y = LayersHeight + g * groupH;
            AvBind.Active(layerHeadings[g], layersOpen);
            if (layersOpen)
                MfdChromeLay.Place(layerHeadings[g].rectTransform, new Rect(pad + 3f, -y, 2f * cellW, groupHeader));
            for (int n = 0; n < 4; n++)
            {
                AvControl button = layerButtons[g * 4 + n];
                AvBind.Active(button, layersOpen);
                if (layersOpen)
                    MfdChromeLay.Place(button.Rect, new Rect(pad + n % 2 * (cellW + gap),
                        -(y + groupHeader + n / 2 * (row + gap)), cellW, row));
            }
        }
        layers.sizeDelta = layersOpen
            ? new Vector2(2f * (cellW + pad) + gap, LayersHeight + layerHeadings.Length * groupH + 2f)
            : new Vector2(headerW, LayersHeight);
        float scale = Mathf.Min(layerTextScale, (map.width - 2f * Inset) / layers.sizeDelta.x);
        scale = Mathf.Max(.5f, Mathf.Min(scale, (map.height - 2f * Inset - LayersHeight) / layers.sizeDelta.y));
        layers.localScale = new Vector3(scale, scale, 1f);
        layers.anchoredPosition = new Vector2(map.x + Inset, map.y - LayersTop(map.width, layers.sizeDelta.x * scale));
        AvBind.SiblingLast(layers);
    }

    private static void ToggleLayers() => SetLayersOpen(!layersOpen);

    private static void SetLayersOpen(bool open)
    {
        if (layersOpen == open) return;
        layersOpen = open;
        if (layers == null || layersButton == null) return;
        layersButton.Latched = open;
        PlaceLayers(MapArea);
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
        AvBind.SiblingLast(selectRoot);
        if (selectMenuOpen && selectMenu != null) AvBind.SiblingLast(selectMenu);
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
            AvText.Set(promptText, MfdStrings.Map.RmbPlaceEscCancel(prompt));
        }
        float available = Mathf.Max(40f, map.width - 2f * Inset);
        float w = Mathf.Clamp(AvText.Width(promptText) + 44f, Mathf.Min(200f, available), available);
        float leftRoom = LayersWidth + Inset + 8f;
        float rightRoom = ReliefMapHud.ViewWidth + Inset + 8f;
        float top = Inset;
        float x = map.x + (map.width + leftRoom - rightRoom) * .5f;
        if (w > map.width - leftRoom - rightRoom)
        {
            top = LayersTop(map.width, LayersWidth) + layers.sizeDelta.y + 6f;
            x = map.x + map.width * .5f;
        }
        float h = Mathf.Max(30f, AvText.Height(promptText, w - 40f) + 10f);
        promptRoot.sizeDelta = new Vector2(w, h);
        promptRoot.anchoredPosition = new Vector2(x, map.y - top);
        MfdChromeLay.Place(promptIcon.rectTransform, new Rect(10f, -(h - 14f) * .5f, 14f, 14f));
        MfdChromeLay.Place(promptText.rectTransform, new Rect(30f, 0f, w - 40f, h));
        AvBind.SiblingLast(promptRoot);
    }

    private static void ToggleSelectMenu()
    {
        if (selectMenuOpen) { CloseSelectMenu(); return; }
        selectMenuOpen = true;
        if (boxDrop != null) boxDrop.Latched = true;
        PopulateSelectMenu();
    }

    private static void ToggleClickMode()
    {
        var settings = CommandSettings.Current;
        if (settings != null && settings.MapClickAdds != null)
            settings.MapClickAdds.Value = !settings.MapClickAdds.Value;
        RequestRefresh();
        RefreshSelectPill();
    }

    private static void ToggleDragMode()
    {
        var settings = CommandSettings.Current;
        if (settings != null && settings.MapLeftDragBox != null)
            settings.MapLeftDragBox.Value = !settings.MapLeftDragBox.Value;
        RequestRefresh();
        RefreshSelectPill();
    }

    private static void PopulateSelectMenu()
    {
        if (selectMenu == null || selectRoot == null) return;
        var settings = CommandSettings.Current;
        MapBoxSide side = settings != null && settings.MapBoxSide != null ? settings.MapBoxSide.Value : MapBoxSide.All;

        SetOpt(0, MfdStrings.Map.BoxAll, side == MapBoxSide.All, () => { if (settings != null && settings.MapBoxSide != null) settings.MapBoxSide.Value = MapBoxSide.All; });
        SetOpt(1, MfdStrings.Map.BoxHostile, side == MapBoxSide.Hostile, () => { if (settings != null && settings.MapBoxSide != null) settings.MapBoxSide.Value = MapBoxSide.Hostile; });
        SetOpt(2, MfdStrings.Map.BoxOwn, side == MapBoxSide.Friendly, () => { if (settings != null && settings.MapBoxSide != null) settings.MapBoxSide.Value = MapBoxSide.Friendly; });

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
        if (!selectMenuOpen && !layersOpen) return;
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            SetLayersOpen(false);
            CloseSelectMenu();
            return;
        }
        if (!Input.GetMouseButtonDown(0) && !Input.GetMouseButtonDown(1)) return;
        Vector2 mouse = Input.mousePosition;
        if (layersOpen && !MapUiPointer.Contains(layers, mouse)) SetLayersOpen(false);
        if (selectMenuOpen && !MapUiPointer.Contains(selectMenu, mouse) && !MapUiPointer.Contains(selectRoot, mouse))
            CloseSelectMenu();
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

        ComMapOverlay com = ComMapOverlay.Active;
        LogisticsMapOverlay log = LogisticsMapOverlay.Active;
        CommandSettings settings = CommandSettings.Current;
        if (controlToggle != null) controlToggle.Latched = com != null && com.ControlFieldVisible;
        if (supplyToggle != null) supplyToggle.Latched = log != null && log.SupplyVisible;
        if (industryToggle != null) industryToggle.Latched = log != null && log.IndustryVisible;
        if (threatToggle != null) threatToggle.Latched = settings != null && settings.ThreatHeat != null && settings.ThreatHeat.Value;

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
            string modeText = !enabled ? MfdStrings.Map.StrHidden
                : seat.HasPlayerSeat ? MfdStrings.Map.CmdSeated : MfdStrings.Map.AiCommand;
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
        if (promptPlate != null)
        {
            Color caution = AvStyleHost.FuiColor("caution", AvTheme.Warning);
            Color bg = AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground).WithAlpha(0.94f);
            promptPlate.Paint(bg, AvInk.Hairline);
            promptPlate.SetLeftBar(3f, caution);
            if (promptIcon != null) promptIcon.color = caution;
            if (promptText != null) promptText.color = AvStyleHost.FuiColor("ink", AvTheme.TextPrimary);
        }

        Color muted = AvStyleHost.FuiColor("ink-muted", AvTheme.Disabled);
        Color hairline = AvStyleHost.FuiColor("frame", AvTheme.Frame);
        if (selectIcon != null) selectIcon.color = muted;
        if (selectSep1 != null) selectSep1.color = hairline;
        if (selectSep2 != null) selectSep2.color = hairline;
        Color countColor = lastTrackCount > 0
            ? AvStyleHost.FuiColor("picked", AvTheme.Picked)
            : AvStyleHost.FuiColor("ink-dim", AvTheme.Dim);
        if (trackCountText != null) trackCountText.color = countColor;
        if (trackCountIcon != null) trackCountIcon.color = countColor;
        UpdateBoxIconColor(lastBoxSide);

        RestyleControl(layersButton);
        for (int i = 0; i < layerHeadings.Length; i++)
            if (layerHeadings[i] != null) layerHeadings[i].color = AvInk.Dim;
        RestyleControl(strToggle);
        RestyleControl(frontsToggle);
        RestyleControl(operationToggle);
        RestyleControl(sortiesToggle);
        RestyleControl(controlToggle);
        RestyleControl(supplyToggle);
        RestyleControl(industryToggle);
        RestyleControl(threatToggle);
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

        opt.Frame.Paint(opt.Active ? Color.Lerp(hoverFill, select, opt.Hover ? .18f : .10f)
            : opt.Hover ? hoverFill : Color.clear, Color.clear);
        opt.Frame.SetLeftBar(opt.Active ? 3f : 0f, select);
        opt.Label.color = opt.Active ? select : opt.Hover ? ink : dim;
        opt.Check.gameObject.SetActive(opt.Active);
        opt.Check.color = select;
    }

    internal static void Hide()
    {
        satelliteChrome = false;
        SatelliteConsole.Hide();
        CloseSelectMenu();
        SetLayersOpen(false);
        if (root != null) root.gameObject.SetActive(false);
        if (layers != null) layers.gameObject.SetActive(false);
        if (selectRoot != null) selectRoot.gameObject.SetActive(false);
        if (promptRoot != null) promptRoot.gameObject.SetActive(false);
        ReliefMapHud.Hide();
    }

    internal static void Reset()
    {
        satelliteChrome = false;
        mapCanvas = null;
        SatelliteConsole.Reset();
        CloseSelectMenu();
        if (layers != null) { MapUiPointer.Unregister(layers); UnityEngine.Object.Destroy(layers.gameObject); }
        if (selectRoot != null) { MapUiPointer.Unregister(selectRoot); UnityEngine.Object.Destroy(selectRoot.gameObject); }
        if (selectMenu != null) { MapUiPointer.Unregister(selectMenu); UnityEngine.Object.Destroy(selectMenu.gameObject); }
        if (promptRoot != null) UnityEngine.Object.Destroy(promptRoot.gameObject);
        if (root != null)
        {
            root.gameObject.SetActive(false);
            root.name = Name + ".Retired";
            UnityEngine.Object.Destroy(root.gameObject);
        }
        root = layers = selectRoot = selectMenu = promptRoot = null;
        SelectionSlot = ViewSlot = null;
        ticker = null;
        layersPlate = selectPlate = selectMenuPlate = promptPlate = null;
        selectSep1 = selectSep2 = null;
        theaterLine = selectIcon = boxSideIcon = trackCountIcon = trackCountText = promptIcon = promptText = null;
        strToggle = frontsToggle = operationToggle = sortiesToggle = null;
        controlToggle = supplyToggle = industryToggle = threatToggle = null;
        clickToggle = dragToggle = boxDrop = frameBtn = typeBtn = clearBtn = null;
        layersOpen = false;
        layersButton = null;
        Array.Clear(layerButtons, 0, layerButtons.Length);
        Array.Clear(layerHeadings, 0, layerHeadings.Length);
        menuOptions.Clear();
        lastTheaterLine = lastPrompt = null;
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
