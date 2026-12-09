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
    private const string LayersMenuName = "NOAvionics.MapLayersMenu";
    private const string SelectName = "NOAvionics.MapSelect";
    private const string SelectMenuName = "NOAvionics.MapSelectMenu";
    private const string PromptName = "NOAvionics.MapPickerPill";

    internal const float HeaderHeight = 36f;
    internal const float RowHeight = 28f, RowPitch = 32f;

    private const float Inset = 12f;
    private const float LayersHeight = 40f;
    private const float SelectHeight = 34f;
    private const float PillBtnH = 26f;
    private const float NavBtnH = 32f;
    private const float MenuWidth = 164f;
    private const float LayersMenuWidth = 172f;
    private const float MenuRowH = 28f;
    private const float MenuPad = 6f;
    private const float MenuGap = 2f;

    private static RectTransform root, layers, layersMenu, selectRoot, selectMenu, promptRoot;
    private static AvTicker ticker;
    private static AvFrame layersPlate, layersMenuPlate, selectPlate, selectMenuPlate, promptPlate;
    private static Image layersSep, selectSep1, selectSep2;
    private static TMP_Text layersIcon, layersKey, theaterLine;
    private static TMP_Text selectIcon, selectKey, trackCountText, promptIcon, promptText;
    private static AvControl strToggle, frontsToggle, operationToggle, sortiesToggle;
    private static AvControl roadsToggle, intelDrop;
    private static AvControl clickDrop, dragDrop, boxDrop, frameBtn, typeBtn, clearBtn;
    private static readonly List<MenuOption> menuOptions = new List<MenuOption>(3);
    private static readonly List<MenuOption> layersMenuOptions = new List<MenuOption>(5);

    private static float nextRead;
    private static string lastTheaterLine;
    private static int openMenuKind = -1; // -1 none, 0 click, 1 drag, 2 box
    private static bool layersMenuOpen;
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
        BuildLayersMenu(layer);
        BuildSelectPill(layer);
        BuildSelectMenu(layer);
        BuildPromptPill(layer);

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

        layersIcon = AvIcons.Make(layers, AvIcon.LayersSubtract, 16f, Color.white);
        layersIcon.raycastTarget = false;
        layersKey = AvText.Make(layers, "Key", AvTextRole.Micro, "LAYERS", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(layersKey, false);
        layersKey.raycastTarget = false;

        strToggle = MakeLayerNav(layers, "Strategy", ToggleStrMaster,
            "STR strategic overlay master switch. Lit = shown.");
        frontsToggle = MakeLayerNav(layers, "Fronts", ToggleFrontsLayer,
            "STR layer: unified frontline, trenches, zones and front HQs. Lit = shown.");
        operationToggle = MakeLayerNav(layers, "Operations", ToggleOperationLayer,
            "STR layer: supply links, active offensives, regiments and order preview. Lit = shown.");
        sortiesToggle = MakeLayerNav(layers, "Sorties", ToggleSortiesLayer,
            "STR layer: OPS sites, cyber/SOF halos and battle flares. Lit = shown.");

        layersSep = AvLay.Solid(layers, "Sep", Color.clear);
        layersSep.raycastTarget = false;

        roadsToggle = MakeLayerNav(layers, "Roads", ToggleRoadsLayer,
            "Toggle road network overlay on 3D terrain relief.");
        roadsToggle.SetLabelInsets(7f, 0f, 7f, 0f);

        intelDrop = MakeLayerDrop(layers, "Intel", ToggleLayersMenu,
            "Toggle tactical map intelligence overlays.");

        // Hidden SimHook readout preserved for compatibility.
        theaterLine = AvText.Make(layers, "Line", AvTextRole.Micro, "", TextAlignmentOptions.MidlineLeft);
        MfdChromeLay.Place(theaterLine.rectTransform, new Rect(0f, 0f, 1f, 1f));
        theaterLine.enabled = false;
        theaterLine.raycastTarget = false;
        lastTheaterLine = null;
    }

    private static AvControl MakeLayerDrop(RectTransform parent, string label, Action onClick, string help)
    {
        AvControl c = AvControl.Make(parent, new AvControl.Spec(label, onClick, AvButtonStyle.Quiet, AvIcon.ChevronDown, iconRight: true));
        c.SetRadius(0f);
        c.Bracket = 0f;
        c.Flat = true;
        c.SetLabelRole(AvTextRole.Label);
        // The chevron is the control's first TMP child; styling that one left the label in tracked micro caps ("INTEL").
        foreach (TMP_Text txt in c.GetComponentsInChildren<TMP_Text>(true))
        {
            if (txt == c.Glyph) continue;
            txt.fontSize = 12f;
            txt.fontStyle = FontStyles.Normal;
            txt.characterSpacing = 0f;
        }
        if (c.Glyph != null)
        {
            AvIcons.Set(c.Glyph, AvIcon.ChevronDown, 12f);
            RectTransform g = c.Glyph.rectTransform;
            g.sizeDelta = new Vector2(12f, 12f);
            g.anchoredPosition = new Vector2(-6f, 0f);
        }
        c.SingleLine();
        c.SetLabelInsets(7f, 0f, 20f, 0f);
        c.Help = help;
        return c;
    }

    private static void BuildLayersMenu(RectTransform layer)
    {
        layersMenu = AvLay.Child(layer, LayersMenuName);
        AvLay.Nest(layersMenu, true);
        layersMenu.anchorMin = layersMenu.anchorMax = new Vector2(0.5f, 0.5f);
        layersMenu.pivot = new Vector2(0f, 1f);

        layersMenuPlate = MfdChromeLay.SmokedGlass(layersMenu, "Plate");
        AvLay.Fill(layersMenuPlate.rectTransform);
        layersMenuPlate.raycastTarget = true;

        for (int i = 0; i < 5; i++)
        {
            RectTransform rt = AvLay.Child(layersMenu, "Opt " + i);
            AvFrame fr = AvFrame.Add(rt, "Frame", default);
            fr.Radius = 0f;
            fr.Stroke = 0f;
            AvLay.Fill(fr.rectTransform);

            TMP_Text lbl = AvText.Make(rt, "Label", AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(lbl, false);
            lbl.raycastTarget = false;
            MfdChromeLay.Place(lbl.rectTransform, new Rect(10f, 0f, LayersMenuWidth - MenuPad * 2f - 30f, MenuRowH));

            TMP_Text chk = AvIcons.Make(rt, AvIcon.Check, 14f, Color.white);
            chk.raycastTarget = false;
            MfdChromeLay.Place(chk.rectTransform, new Rect(LayersMenuWidth - MenuPad * 2f - 22f, -(MenuRowH - 14f) * 0.5f, 14f, 14f));

            var opt = new MenuOption { Rect = rt, Frame = fr, Label = lbl, Check = chk };
            AvHit hit = AvHit.On(fr);
            hit.Hover = h => { opt.Hover = h; PaintMenuOption(opt); };
            hit.Click = e =>
            {
                if (e.button != PointerEventData.InputButton.Left) return;
                opt.Invoke?.Invoke();
                PopulateLayersMenu();
            };
            opt.Hit = hit;
            layersMenuOptions.Add(opt);
        }
        layersMenu.gameObject.SetActive(false);
    }

    private static AvControl MakeLayerNav(RectTransform parent, string label, Action onClick, string help)
    {
        AvControl c = AvControl.Make(parent, new AvControl.Spec(label, onClick, AvButtonStyle.Quiet));
        c.SetRadius(0f);
        c.Bracket = 0f;
        c.Flat = true;
        c.SetLabelRole(AvTextRole.Label);
        TMP_Text txt = c.GetComponentInChildren<TMP_Text>(true);
        if (txt != null)
        {
            txt.fontSize = 12f;
            txt.fontStyle = FontStyles.Normal;
            txt.characterSpacing = 0f;
        }
        c.SingleLine();
        c.Help = help;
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

        selectIcon = AvIcons.Make(selectRoot, AvIcon.Crosshair, 15f, Color.white);
        selectIcon.raycastTarget = false;
        selectKey = AvText.Make(selectRoot, "Key", AvTextRole.Micro, "SELECT", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(selectKey, false);
        selectKey.raycastTarget = false;

        clickDrop = MakePillDrop(selectRoot, "Click adds", () => ToggleSelectMenu(0),
            "What clicking a map track does: adds to selection or selects only that track.");
        dragDrop = MakePillDrop(selectRoot, "Drag pans", () => ToggleSelectMenu(1),
            "What dragging left mouse on bare map does: pans view or draws a selection box.");
        boxDrop = MakePillDrop(selectRoot, "Box: all", () => ToggleSelectMenu(2),
            "Which tracks a box selection includes.");

        selectSep1 = AvLay.Solid(selectRoot, "Sep1", Color.clear);
        selectSep1.raycastTarget = false;

        trackCountText = AvText.Make(selectRoot, "TrackCount", AvTextRole.DataSmall, "0 tracks", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(trackCountText, false);
        trackCountText.raycastTarget = false;

        selectSep2 = AvLay.Solid(selectRoot, "Sep2", Color.clear);
        selectSep2.raycastTarget = false;

        frameBtn = MakeSelectAction(selectRoot, "Frame", MfdMapInteractions.FrameSelection,
            "Centre the map on selected tracks.");
        typeBtn = MakeSelectAction(selectRoot, "Same type", MfdMapInteractions.SelectSameType,
            "Select all visible tracks of the same type and side.");
        clearBtn = MakeSelectAction(selectRoot, "Clear", MfdMapInteractions.ClearSelectionTool,
            "Clear current track selection.");
    }

    private static AvControl MakePillDrop(RectTransform parent, string label, Action onClick, string help)
    {
        AvControl c = AvControl.Make(parent, new AvControl.Spec(label, onClick, AvButtonStyle.Quiet, AvIcon.ChevronDown, iconRight: true));
        c.SetRadius(0f);
        c.Bracket = 0f;
        c.Flat = true;
        c.SingleLine();
        c.SetLabelRole(AvTextRole.ProseSmall);
        c.SetLabelInsets(8f, 0f, 22f, 0f);
        c.Help = help;
        return c;
    }

    private static AvControl MakeSelectAction(RectTransform parent, string label, Action onClick, string help)
    {
        AvControl c = AvControl.Make(parent, new AvControl.Spec(label, onClick, AvButtonStyle.Quiet));
        c.SetRadius(0f);
        c.Bracket = 0f;
        c.Flat = true;
        c.SingleLine();
        c.SetLabelRole(AvTextRole.ProseSmall);
        c.SetLabelInsets(7f, 0f, 7f, 0f);
        c.Help = help;
        return c;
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

        float x = 12f;
        MfdChromeLay.Place(layersIcon.rectTransform, new Rect(x, -(LayersHeight - 16f) * 0.5f, 16f, 16f));
        x += 20f;
        MfdChromeLay.Place(layersKey.rectTransform, new Rect(x, 0f, 44f, LayersHeight));
        x += 48f;

        x = PlaceLayerButton(strToggle, x, 64f);
        x = PlaceLayerButton(frontsToggle, x, 54f);
        x = PlaceLayerButton(operationToggle, x, 80f);
        x = PlaceLayerButton(sortiesToggle, x, 58f);

        if (layersSep != null)
        {
            MfdChromeLay.Place(layersSep.rectTransform, new Rect(x + 2f, -(LayersHeight - 18f) * 0.5f, 1f, 18f));
            x += 7f;
        }
        if (roadsToggle != null) x = PlaceLayerButton(roadsToggle, x, 52f);
        if (intelDrop != null) x = PlaceLayerButton(intelDrop, x, 58f);

        layers.sizeDelta = new Vector2(x + 2f, LayersHeight);
        layers.SetAsLastSibling();
        if (layersMenuOpen && layersMenu != null)
        {
            PositionLayersMenu(map);
            layersMenu.SetAsLastSibling();
        }
    }

    private static float PlaceLayerButton(AvControl ctrl, float x, float minWidth)
    {
        float w = Mathf.Max(minWidth, Mathf.Ceil(ctrl.PreferredWidth) + 6f);
        MfdChromeLay.Place(ctrl.Rect, new Rect(x, -(LayersHeight - NavBtnH) * 0.5f, w, NavBtnH));
        return x + w + 2f;
    }

    private static void PlaceSelect(Rect map)
    {
        if (selectRoot == null) return;
        selectRoot.anchoredPosition = new Vector2(map.x + Inset, map.y - map.height + Inset);
        if (!selectRoot.gameObject.activeSelf) selectRoot.gameObject.SetActive(true);
        LayoutSelectPill();
        selectRoot.SetAsLastSibling();
        if (openMenuKind >= 0 && selectMenu != null) selectMenu.SetAsLastSibling();
    }

    private static void LayoutSelectPill()
    {
        if (selectRoot == null) return;
        float x = 12f;
        float cy = -(SelectHeight - PillBtnH) * 0.5f;

        MfdChromeLay.Place(selectIcon.rectTransform, new Rect(x, -(SelectHeight - 15f) * 0.5f, 15f, 15f));
        x += 19f;
        MfdChromeLay.Place(selectKey.rectTransform, new Rect(x, 0f, 44f, SelectHeight));
        x += 48f;

        x = PlaceSelectDrop(clickDrop, x, cy, 86f);
        x = PlaceSelectDrop(dragDrop, x, cy, 86f);
        x = PlaceSelectDrop(boxDrop, x, cy, 80f);

        MfdChromeLay.Place(selectSep1.rectTransform, new Rect(x + 2f, -(SelectHeight - 18f) * 0.5f, 1f, 18f));
        x += 9f;

        bool anySelected = lastTrackCount > 0;
        float countW = Mathf.Max(56f, Mathf.Ceil(AvText.Width(trackCountText)) + 10f);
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
            x = PlaceSelectAct(frameBtn, x, cy, 52f);
            x = PlaceSelectAct(typeBtn, x, cy, 76f);
            x = PlaceSelectAct(clearBtn, x, cy, 48f);
        }

        selectRoot.sizeDelta = new Vector2(x + 6f, SelectHeight);
    }

    private static float PlaceSelectDrop(AvControl ctrl, float x, float y, float minWidth)
    {
        float w = Mathf.Max(minWidth, Mathf.Ceil(ctrl.PreferredWidth) + 6f);
        MfdChromeLay.Place(ctrl.Rect, new Rect(x, y, w, PillBtnH));
        return x + w + 4f;
    }

    private static float PlaceSelectAct(AvControl ctrl, float x, float y, float minWidth)
    {
        float w = Mathf.Max(minWidth, Mathf.Ceil(ctrl.PreferredWidth) + 6f);
        MfdChromeLay.Place(ctrl.Rect, new Rect(x, y, w, PillBtnH));
        return x + w + 2f;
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

    private static void ToggleSelectMenu(int kind)
    {
        if (openMenuKind == kind) { CloseSelectMenu(); return; }
        CloseLayersMenu();
        openMenuKind = kind;
        SyncSelectDropLatch();
        PopulateSelectMenu(kind);
    }

    private static void ToggleLayersMenu()
    {
        if (layersMenuOpen) { CloseLayersMenu(); return; }
        CloseSelectMenu();
        layersMenuOpen = true;
        if (intelDrop != null) intelDrop.Latched = true;
        PopulateLayersMenu();
    }

    private static void PopulateLayersMenu()
    {
        if (layersMenu == null || layers == null) return;
        ComMapOverlay com = ComMapOverlay.Active;
        LogisticsMapOverlay log = LogisticsMapOverlay.Active;
        CommandSettings settings = CommandSettings.Current;

        bool controlOn = com != null && com.ControlFieldVisible;
        bool supplyOn = log != null && log.SupplyVisible;
        bool industryOn = log != null && log.IndustryVisible;
        bool threatOn = settings != null && settings.ThreatHeat != null && settings.ThreatHeat.Value;
        bool minisOn = settings != null && settings.MapMinis3D != null && settings.MapMinis3D.Value;

        SetLayerOpt(0, "Control field", controlOn, () =>
        {
            ComMapOverlay c = ComMapOverlay.Active;
            if (c != null) c.SetControlFieldVisible(!c.ControlFieldVisible);
        });
        SetLayerOpt(1, "Supply routes", supplyOn, () =>
        {
            LogisticsMapOverlay l = LogisticsMapOverlay.Active;
            if (l != null) l.SetSupplyVisible(!l.SupplyVisible);
        });
        SetLayerOpt(2, "Industry sites", industryOn, () =>
        {
            LogisticsMapOverlay l = LogisticsMapOverlay.Active;
            if (l != null) l.SetIndustryVisible(!l.IndustryVisible);
        });
        SetLayerOpt(3, "Threat rings", threatOn, () =>
        {
            CommandSettings s = CommandSettings.Current;
            if (s != null && s.ThreatHeat != null) s.ThreatHeat.Value = !s.ThreatHeat.Value;
        });
        SetLayerOpt(4, "3D unit minis", minisOn, () =>
        {
            CommandSettings s = CommandSettings.Current;
            if (s != null && s.MapMinis3D != null) s.MapMinis3D.Value = !s.MapMinis3D.Value;
        });

        for (int i = 0; i < layersMenuOptions.Count; i++)
        {
            MfdChromeLay.Place(layersMenuOptions[i].Rect,
                new Rect(MenuPad, -(MenuPad + i * (MenuRowH + MenuGap)), LayersMenuWidth - MenuPad * 2f, MenuRowH));
            PaintMenuOption(layersMenuOptions[i]);
        }

        float menuH = MenuPad * 2f + layersMenuOptions.Count * MenuRowH + Mathf.Max(0, layersMenuOptions.Count - 1) * MenuGap;
        layersMenu.sizeDelta = new Vector2(LayersMenuWidth, menuH);
        PositionLayersMenu(MapArea);
        layersMenu.gameObject.SetActive(true);
        layersMenu.SetAsLastSibling();
        MapUiPointer.Register(layersMenu);
    }

    private static void PositionLayersMenu(Rect map)
    {
        if (layersMenu == null || layers == null) return;
        float xOffset = intelDrop != null ? intelDrop.Rect.anchoredPosition.x : 340f;
        float x = layers.anchoredPosition.x + xOffset;
        if (map.width > 1f) x = Mathf.Min(x, map.xMax - Inset - LayersMenuWidth);
        layersMenu.anchoredPosition = new Vector2(x, layers.anchoredPosition.y - LayersHeight - 6f);
    }

    private static void SetLayerOpt(int idx, string text, bool active, Action invoke)
    {
        MenuOption opt = layersMenuOptions[idx];
        AvText.Set(opt.Label, text);
        opt.Active = active;
        opt.Invoke = () => { invoke(); RequestRefresh(); };
    }

    private static void CloseLayersMenu()
    {
        layersMenuOpen = false;
        for (int i = 0; i < layersMenuOptions.Count; i++) layersMenuOptions[i].Hover = false;
        if (intelDrop != null) intelDrop.Latched = false;
        if (layersMenu != null && layersMenu.gameObject.activeSelf)
        {
            layersMenu.gameObject.SetActive(false);
            MapUiPointer.Unregister(layersMenu);
        }
    }

    private static void SyncSelectDropLatch()
    {
        if (clickDrop != null) clickDrop.Latched = openMenuKind == 0;
        if (dragDrop != null) dragDrop.Latched = openMenuKind == 1;
        if (boxDrop != null) boxDrop.Latched = openMenuKind == 2;
    }

    private static void PopulateSelectMenu(int kind)
    {
        if (selectMenu == null || selectRoot == null) return;
        var settings = CommandSettings.Current;
        bool adds = settings == null || settings.MapClickAdds == null || settings.MapClickAdds.Value;
        bool boxes = settings != null && settings.MapLeftDragBox != null && settings.MapLeftDragBox.Value;
        MapBoxSide side = settings != null && settings.MapBoxSide != null ? settings.MapBoxSide.Value : MapBoxSide.All;

        int count = kind == 2 ? 3 : 2;
        if (kind == 0)
        {
            SetOpt(0, "Click adds", adds, () => { if (settings != null && settings.MapClickAdds != null) settings.MapClickAdds.Value = true; });
            SetOpt(1, "Click only", !adds, () => { if (settings != null && settings.MapClickAdds != null) settings.MapClickAdds.Value = false; });
        }
        else if (kind == 1)
        {
            SetOpt(0, "Drag pans", !boxes, () => { if (settings != null && settings.MapLeftDragBox != null) settings.MapLeftDragBox.Value = false; });
            SetOpt(1, "Drag boxes", boxes, () => { if (settings != null && settings.MapLeftDragBox != null) settings.MapLeftDragBox.Value = true; });
        }
        else
        {
            SetOpt(0, "Box: all", side == MapBoxSide.All, () => { if (settings != null && settings.MapBoxSide != null) settings.MapBoxSide.Value = MapBoxSide.All; });
            SetOpt(1, "Box: hostile", side == MapBoxSide.Hostile, () => { if (settings != null && settings.MapBoxSide != null) settings.MapBoxSide.Value = MapBoxSide.Hostile; });
            SetOpt(2, "Box: own", side == MapBoxSide.Friendly, () => { if (settings != null && settings.MapBoxSide != null) settings.MapBoxSide.Value = MapBoxSide.Friendly; });
        }

        for (int i = 0; i < menuOptions.Count; i++)
        {
            bool active = i < count;
            menuOptions[i].Rect.gameObject.SetActive(active);
            if (active)
            {
                MfdChromeLay.Place(menuOptions[i].Rect, new Rect(MenuPad, -(MenuPad + i * (MenuRowH + MenuGap)), MenuWidth - MenuPad * 2f, MenuRowH));
                PaintMenuOption(menuOptions[i]);
            }
        }

        float menuH = MenuPad * 2f + count * MenuRowH + Mathf.Max(0, count - 1) * MenuGap;
        selectMenu.sizeDelta = new Vector2(MenuWidth, menuH);
        AvControl anchorCtrl = kind == 0 ? clickDrop : kind == 1 ? dragDrop : boxDrop;
        float xOffset = anchorCtrl != null ? anchorCtrl.Rect.anchoredPosition.x : 74f;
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
        opt.Invoke = () => { invoke(); RequestRefresh(); };
    }

    private static void CloseSelectMenu()
    {
        openMenuKind = -1;
        SyncSelectDropLatch();
        if (selectMenu != null && selectMenu.gameObject.activeSelf)
        {
            selectMenu.gameObject.SetActive(false);
            MapUiPointer.Unregister(selectMenu);
        }
    }

    private static void WatchMenu()
    {
        if (openMenuKind < 0 && !layersMenuOpen) return;
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            CloseSelectMenu();
            CloseLayersMenu();
            return;
        }
        if (!Input.GetMouseButtonDown(0) && !Input.GetMouseButtonDown(1)) return;
        Vector2 mouse = Input.mousePosition;
        if (openMenuKind >= 0 && !MapUiPointer.Contains(selectMenu, mouse) && !MapUiPointer.Contains(selectRoot, mouse))
            CloseSelectMenu();
        if (layersMenuOpen && !MapUiPointer.Contains(layersMenu, mouse) && !MapUiPointer.Contains(layers, mouse))
            CloseLayersMenu();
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

        clickDrop.Label = adds ? "Click adds" : "Click only";
        dragDrop.Label = boxes ? "Drag boxes" : "Drag pans";
        boxDrop.Label = side == MapBoxSide.Hostile ? "Box: hostile" : side == MapBoxSide.Friendly ? "Box: own" : "Box: all";

        AvText.Set(trackCountText, AvNum.Fixed(total, 0) + (total == 1 ? " track" : " tracks"));
        trackCountText.color = total > 0
            ? AvStyleHost.FuiColor("picked", AvTheme.Picked)
            : AvStyleHost.FuiColor("ink-dim", AvTheme.Dim);

        LayoutSelectPill();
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
        if (intelDrop != null) intelDrop.Latched = layersMenuOpen;
        if (layersMenuOpen) PopulateLayersMenu();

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
        MfdChromeLay.PaintSmoked(layersMenuPlate, solid: true);
        MfdChromeLay.PaintSmoked(selectPlate);
        MfdChromeLay.PaintSmoked(selectMenuPlate, solid: true);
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
        if (layersKey != null) layersKey.color = muted;
        if (layersSep != null) layersSep.color = hairline;
        if (selectIcon != null) selectIcon.color = muted;
        if (selectKey != null) selectKey.color = muted;
        if (selectSep1 != null) selectSep1.color = hairline;
        if (selectSep2 != null) selectSep2.color = hairline;
        if (trackCountText != null)
            trackCountText.color = lastTrackCount > 0
                ? AvStyleHost.FuiColor("picked", AvTheme.Picked)
                : AvStyleHost.FuiColor("ink-dim", AvTheme.Dim);

        RestyleControl(strToggle);
        RestyleControl(frontsToggle);
        RestyleControl(operationToggle);
        RestyleControl(sortiesToggle);
        RestyleControl(roadsToggle);
        RestyleControl(intelDrop);
        RestyleControl(clickDrop);
        RestyleControl(dragDrop);
        RestyleControl(boxDrop);
        RestyleControl(frameBtn);
        RestyleControl(typeBtn);
        RestyleControl(clearBtn);
        for (int i = 0; i < menuOptions.Count; i++) PaintMenuOption(menuOptions[i]);
        for (int i = 0; i < layersMenuOptions.Count; i++) PaintMenuOption(layersMenuOptions[i]);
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
        CloseLayersMenu();
        if (root != null) root.gameObject.SetActive(false);
        if (layers != null) layers.gameObject.SetActive(false);
        if (selectRoot != null) selectRoot.gameObject.SetActive(false);
        if (promptRoot != null) promptRoot.gameObject.SetActive(false);
        ReliefMapHud.Hide();
    }

    internal static void Reset()
    {
        CloseSelectMenu();
        CloseLayersMenu();
        if (layers != null) { MapUiPointer.Unregister(layers); UnityEngine.Object.Destroy(layers.gameObject); }
        if (layersMenu != null) { MapUiPointer.Unregister(layersMenu); UnityEngine.Object.Destroy(layersMenu.gameObject); }
        if (selectRoot != null) { MapUiPointer.Unregister(selectRoot); UnityEngine.Object.Destroy(selectRoot.gameObject); }
        if (selectMenu != null) { MapUiPointer.Unregister(selectMenu); UnityEngine.Object.Destroy(selectMenu.gameObject); }
        if (promptRoot != null) UnityEngine.Object.Destroy(promptRoot.gameObject);
        if (root != null)
        {
            root.gameObject.SetActive(false);
            root.name = Name + ".Retired";
            UnityEngine.Object.Destroy(root.gameObject);
        }
        root = layers = layersMenu = selectRoot = selectMenu = promptRoot = null;
        SelectionSlot = ViewSlot = null;
        Footer = null;
        ticker = null;
        layersPlate = layersMenuPlate = selectPlate = selectMenuPlate = promptPlate = null;
        layersSep = selectSep1 = selectSep2 = null;
        layersIcon = layersKey = theaterLine = selectIcon = selectKey = trackCountText = promptIcon = promptText = null;
        strToggle = frontsToggle = operationToggle = sortiesToggle = roadsToggle = intelDrop = null;
        clickDrop = dragDrop = boxDrop = frameBtn = typeBtn = clearBtn = null;
        menuOptions.Clear();
        layersMenuOptions.Clear();
        lastTheaterLine = lastPrompt = null;
        cachedFactionHq = null;
        cachedFaction = null;
        cachedFactionTag = "";
        cachedTheaterValid = false;
        cachedVmFaction = null;
        cachedWarObj = null;
        openMenuKind = -1;
        layersMenuOpen = false;
        lastStyleGen = -1;
        lastTrackCount = -1;
        MapArea = default;
    }
}
