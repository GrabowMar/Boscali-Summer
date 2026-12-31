using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Patches;

namespace BoscaliSummer.Features.Command.Presentation;

// Bottom-left SELECT pill (with dropdown menus and contextual selection/TAKE CONTROL actions)
// and compact top-center armed-picker prompt pill inside columns.Map.
internal static class MfdMapControls
{
    internal const string Name = "NOAvionics.MapControls";
    private const string SelectName = "NOAvionics.MapSelect";
    private const string SelectMenuName = "NOAvionics.MapSelectMenu";
    private const string PromptName = "NOAvionics.MapPickerPill";

    internal const float HeaderHeight = 36f;
    internal const float RowHeight = 28f, RowPitch = 32f;

    private const float Inset = 12f;
    private const float SelectHeight = 34f;
    private const float IconBtnW = 28f;
    private const float IconBtnH = 24f;
    private const float ChipModeW = 48f;
    private const float ChipSideW = 72f;
    private const float IconGap = 3f;
    private const float MenuWidth = 152f;
    private const float MenuRowH = 32f;
    private const float MenuPad = 6f;
    private const float MenuGap = 2f;

    private static RectTransform root, selectRoot, selectMenu, promptRoot;
    private static AvTicker ticker;
    private static AvFrame selectPlate, selectMenuPlate, promptPlate;
    private static Image selectSep1, selectSep2, selectSep3;
    private static TMP_Text selectIcon, boxSideIcon, trackCountIcon, trackCountText, promptIcon, promptText;
    private static AvControl clickToggle, dragToggle, boxDrop, frameBtn, typeBtn, clearBtn, controlBtn;
    private static readonly List<MenuOption> menuOptions = new List<MenuOption>(3);

    private static float nextRead;
    private static bool selectMenuOpen;
    private static int lastStyleGen = -1;
    private static int lastTrackCount = -1;
    private static bool lastAdds = true, lastBoxes;
    private static MapBoxSide lastBoxSide = MapBoxSide.All;
    private static bool lastControlAvail, lastControlRelease;
    private static UnitControlKind lastControlKind;
    private static PersistentID lastControlUnitId = PersistentID.None;
    private static string lastControlLabel = "";
    private static Unit controlTargetUnit;
    private static string lastPrompt;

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
    internal static bool Shown => root != null && root.gameObject.activeInHierarchy;
    internal static Rect MapArea { get; private set; }
    internal static float SelectionWidth => selectRoot != null ? selectRoot.sizeDelta.x : 180f;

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
            AvBind.Active(selectRoot, false);
            CommandOverlayState.AvionicsTakeControlVisible = false;
            ReliefMapHud.Hide();
            SatelliteConsole.Layout(mapCanvas, layout.Controls);
            PlacePrompt(layout.Map);
            return;
        }
        SatelliteConsole.Hide();
        PlaceSelect(layout.Map);
        PlacePrompt(layout.Map);
        ReliefMapHud.SyncLayout(mapCanvas, layout.Map);
        SyncTakeControlFlag();
    }

    internal static void Ensure(Canvas canvas, MfdLayout.Columns columns)
    {
        if (canvas == null) return;
        if (root == null || root.parent != canvas.transform) Build(canvas);
        mapCanvas = canvas;
        layout = columns;
        MapArea = columns.Map;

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
        ticker = root.gameObject.AddComponent<AvTicker>();

        // Inactive slots so legacy MapSelectionDeck / MfdMapOrbitControls dock silently without drawing duplicate cards.
        SelectionSlot = AvLay.Child(root, "SelectionSlot");
        SelectionSlot.gameObject.SetActive(false);
        ViewSlot = AvLay.Child(root, "ViewSlot");
        ViewSlot.gameObject.SetActive(false);

        BuildSelectPill(layer);
        BuildSelectMenu(layer);
        BuildPromptPill(layer);

        ticker.Register(new AvRestyleHook(Restyle));
        ticker.Add(-1, AvTickRate.Fast, Tick);
        ticker.Frame = WatchMenu;
        MapUiPointer.Register(selectRoot);
        lastStyleGen = -1;
        Restyle();
    }

    private static AvControl MakeIconTool(RectTransform parent, AvIcon icon, Action onClick, string label = "")
    {
        AvControl c = AvControl.Make(parent, new AvControl.Spec(label, onClick, AvButtonStyle.Quiet, icon));
        c.SingleLine();
        c.SetLabelRole(AvTextRole.Prose);
        c.SetRadius(0f);
        c.Bracket = 0f;
        c.Flat = true;
        c.SetGlyphSize(15f);
        c.SetIcon(icon);
        return c;
    }

    private static void BuildSelectPill(RectTransform layer)
    {
        selectRoot = AvLay.Child(layer, SelectName);
        AvLay.Nest(selectRoot, true);
        selectRoot.anchorMin = selectRoot.anchorMax = new Vector2(0.5f, 0.5f);
        selectRoot.pivot = new Vector2(0f, 0f);

        selectPlate = MfdChromeLay.SmokedGlass(selectRoot, "Plate", 0f);
        AvLay.Fill(selectPlate.rectTransform);
        selectPlate.raycastTarget = true;

        selectIcon = AvIcons.Make(selectRoot, AvIcon.Crosshair, 14f, Color.white);
        selectIcon.raycastTarget = false;

        clickToggle = AvControl.Make(selectRoot, new AvControl.Spec(MfdStrings.Chrome.ChipAdd, ToggleClickMode, AvButtonStyle.Quiet));
        clickToggle.SingleLine();
        clickToggle.SetLabelRole(AvTextRole.Micro);
        clickToggle.SetRadius(0f);
        clickToggle.Bracket = 0f;
        clickToggle.Flat = true;

        dragToggle = AvControl.Make(selectRoot, new AvControl.Spec(MfdStrings.Chrome.ChipPan, ToggleDragMode, AvButtonStyle.Quiet));
        dragToggle.SingleLine();
        dragToggle.SetLabelRole(AvTextRole.Micro);
        dragToggle.SetRadius(0f);
        dragToggle.Bracket = 0f;
        dragToggle.Flat = true;

        boxDrop = AvControl.Make(selectRoot, new AvControl.Spec(MfdStrings.Chrome.ChipAll, ToggleSelectMenu, AvButtonStyle.Quiet, AvIcon.ChevronDown));
        boxDrop.SingleLine();
        boxDrop.SetLabelRole(AvTextRole.Micro);
        boxDrop.SetRadius(0f);
        boxDrop.Bracket = 0f;
        boxDrop.Flat = true;
        if (boxDrop.Glyph != null)
        {
            AvIcons.Set(boxDrop.Glyph, AvIcon.ChevronDown, 12f);
            RectTransform chev = boxDrop.Glyph.rectTransform;
            chev.anchorMin = chev.anchorMax = chev.pivot = new Vector2(1f, 0.5f);
            chev.sizeDelta = new Vector2(12f, 12f);
            chev.anchoredPosition = new Vector2(-3f, 0f);
        }
        boxSideIcon = AvIcons.Make(boxDrop.Rect, AvIcon.UsersGroup, 13f, Color.white);
        boxSideIcon.raycastTarget = false;
        RectTransform sideRt = boxSideIcon.rectTransform;
        sideRt.anchorMin = sideRt.anchorMax = sideRt.pivot = new Vector2(0f, 0.5f);
        sideRt.sizeDelta = new Vector2(13f, 13f);
        sideRt.anchoredPosition = new Vector2(5f, 0f);

        selectSep1 = AvLay.Solid(selectRoot, "Sep1", Color.clear);
        selectSep1.raycastTarget = false;

        trackCountIcon = AvIcons.Make(selectRoot, AvIcon.Target, 12f, Color.white);
        trackCountIcon.raycastTarget = false;
        trackCountText = AvText.Make(selectRoot, "TrackCount", AvTextRole.Micro, "0 " + MfdStrings.Chrome.ChipSel, TextAlignmentOptions.MidlineLeft);
        AvText.Fit(trackCountText, false);
        trackCountText.raycastTarget = false;

        selectSep2 = AvLay.Solid(selectRoot, "Sep2", Color.clear);
        selectSep2.raycastTarget = false;

        frameBtn = MakeIconTool(selectRoot, AvIcon.Focus2, MfdMapInteractions.FrameSelection);
        typeBtn = MakeIconTool(selectRoot, AvIcon.Stack2, MfdMapInteractions.SelectSameType);
        clearBtn = MakeIconTool(selectRoot, AvIcon.X, MfdMapInteractions.ClearSelectionTool);

        selectSep3 = AvLay.Solid(selectRoot, "Sep3", Color.clear);
        selectSep3.raycastTarget = false;
        selectSep3.gameObject.SetActive(false);

        controlBtn = AvControl.Make(selectRoot, new AvControl.Spec(MfdStrings.Chrome.TakeControlUpper, InvokeSelectedUnitControl, AvButtonStyle.Primary, AvIcon.Pilot));
        controlBtn.SingleLine();
        controlBtn.SetLabelRole(AvTextRole.Micro);
        controlBtn.SetRadius(0f);
        controlBtn.Bracket = 0f;
        controlBtn.SetGlyphSize(13f);
        controlBtn.gameObject.SetActive(false);

        AvTip.Set(clickToggle.Rect, MfdStrings.Chrome.TipClickAdds);
        AvTip.Set(dragToggle.Rect, MfdStrings.Chrome.TipDragBox);
        AvTip.Set(boxDrop.Rect, MfdStrings.Chrome.TipBoxSide(MfdStrings.Map.BoxAll));
        AvTip.Set(frameBtn.Rect, MfdStrings.Chrome.TipFrameSelection);
        AvTip.Set(typeBtn.Rect, MfdStrings.Chrome.TipSelectSameType);
        AvTip.Set(clearBtn.Rect, MfdStrings.Chrome.TipClearSelection);
        AvTip.Set(controlBtn.Rect, MfdStrings.Chrome.TipTakeControl);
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

        x = PlaceIconBtn(clickToggle, x, cy, ChipModeW);
        x = PlaceIconBtn(dragToggle, x, cy, ChipModeW);
        x = PlaceIconBtn(boxDrop, x, cy, ChipSideW);

        MfdChromeLay.Place(selectSep1.rectTransform, new Rect(x + 2f, -(SelectHeight - 18f) * 0.5f, 1f, 18f));
        x += 8f;

        bool anySelected = lastTrackCount > 0;
        MfdChromeLay.Place(trackCountIcon.rectTransform, new Rect(x, -(SelectHeight - 12f) * 0.5f, 12f, 12f));
        x += 15f;
        float countW = Mathf.Max(34f, Mathf.Ceil(AvText.Width(trackCountText)) + 4f);
        MfdChromeLay.Place(trackCountText.rectTransform, new Rect(x, -(SelectHeight - 22f) * 0.5f, countW, 22f));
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

        bool showControl = lastControlAvail && controlBtn != null && selectSep3 != null;
        if (selectSep3 != null) selectSep3.gameObject.SetActive(showControl);
        if (controlBtn != null) controlBtn.gameObject.SetActive(showControl);
        if (showControl)
        {
            MfdChromeLay.Place(selectSep3.rectTransform, new Rect(x + 2f, -(SelectHeight - 18f) * 0.5f, 1f, 18f));
            x += 8f;
            float maxPillW = MapArea.width > 1f ? Mathf.Max(82f, MapArea.width - 2f * Inset - x - 8f) : 188f;
            float btnW = Mathf.Clamp(Mathf.Ceil(controlBtn.PreferredWidth) + 8f, Mathf.Min(82f, maxPillW), Mathf.Min(188f, maxPillW));
            MfdChromeLay.Place(controlBtn.Rect, new Rect(x, cy, btnW, IconBtnH));
            x += btnW + IconGap;
        }

        selectRoot.sizeDelta = new Vector2(x + 5f, SelectHeight);
        SyncTakeControlFlag();
    }

    private static void SyncTakeControlFlag()
    {
        CommandOverlayState.AvionicsTakeControlVisible =
            !satelliteChrome &&
            selectRoot != null &&
            selectRoot.gameObject.activeInHierarchy &&
            lastControlAvail;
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
        float top = Inset;
        float x = map.x + map.width * .5f;
        float rightRoom = !satelliteChrome ? ReliefMapHud.ViewWidth + Inset + 8f : Inset;
        if (!satelliteChrome && x + w * .5f > map.x + map.width - rightRoom)
            top = Mathf.Max(top, Inset + HeaderHeight + 6f);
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
        float desiredX = selectRoot.anchoredPosition.x + xOffset;
        RectTransform parentRt = selectMenu.parent as RectTransform;
        if (parentRt != null && parentRt.rect.width > MenuWidth + 12f)
        {
            float halfW = parentRt.rect.width * 0.5f;
            desiredX = Mathf.Clamp(desiredX, -halfW + 6f, halfW - MenuWidth - 6f);
        }
        selectMenu.anchoredPosition = new Vector2(desiredX, selectRoot.anchoredPosition.y + SelectHeight + 6f);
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
        if (selectMenuOpen && !MapUiPointer.Contains(selectMenu, mouse) && !MapUiPointer.Contains(selectRoot, mouse))
            CloseSelectMenu();
    }

    private static void Tick()
    {
        if (root == null || !root.gameObject.activeInHierarchy) return;
        if (lastStyleGen != AvStyleHost.FuiGeneration) Restyle();
        if (Time.unscaledTime < nextRead) return;
        nextRead = Time.unscaledTime + 0.12f;

        if (!satelliteChrome) RefreshSelectPill();
        else CommandOverlayState.AvionicsTakeControlVisible = false;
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

        Unit singleUnit = null;
        if (total == 1 && map != null && map.selectedIcons != null &&
            map.selectedIcons[0] is UnitMapIcon singleIcon &&
            singleIcon.unit != null && !singleIcon.unit.disabled)
        {
            singleUnit = singleIcon.unit;
        }

        UnitControlAction controlAction = default;
        bool controlAvail = singleUnit != null &&
            UnitControlState.TryGetMapAction(singleUnit, out controlAction) &&
            controlAction.Available;
        PersistentID controlUnitId = controlAvail ? singleUnit.persistentID : PersistentID.None;
        bool controlRelease = controlAvail && controlAction.IsRelease;
        UnitControlKind controlKind = controlAvail ? controlAction.Kind : UnitControlKind.None;
        string controlLabel = controlAvail
            ? (string.IsNullOrEmpty(controlAction.Label)
                ? (controlRelease ? MfdStrings.Chrome.ReleaseUpper : MfdStrings.Chrome.TakeControlUpper)
                : controlAction.Label.ToUpperInvariant())
            : "";

        bool changed = total != lastTrackCount || adds != lastAdds || boxes != lastBoxes || side != lastBoxSide ||
            controlAvail != lastControlAvail || controlRelease != lastControlRelease ||
            controlKind != lastControlKind || controlUnitId != lastControlUnitId ||
            !string.Equals(controlLabel, lastControlLabel, StringComparison.Ordinal);
        if (!changed) return;

        lastTrackCount = total;
        lastAdds = adds;
        lastBoxes = boxes;
        lastBoxSide = side;
        lastControlAvail = controlAvail;
        lastControlRelease = controlRelease;
        lastControlKind = controlKind;
        lastControlUnitId = controlUnitId;
        lastControlLabel = controlLabel;
        controlTargetUnit = controlAvail ? singleUnit : null;

        clickToggle.Label = adds ? MfdStrings.Chrome.ChipAdd : MfdStrings.Chrome.ChipOne;
        clickToggle.Latched = adds;
        dragToggle.Label = boxes ? MfdStrings.Chrome.ChipBox : MfdStrings.Chrome.ChipPan;
        dragToggle.Latched = boxes;
        if (boxSideIcon != null)
        {
            AvIcons.Set(boxSideIcon, side == MapBoxSide.Hostile ? AvIcon.Hostile : side == MapBoxSide.Friendly ? AvIcon.Shield : AvIcon.UsersGroup, 13f);
            UpdateBoxIconColor(side);
        }
        if (boxDrop != null)
        {
            boxDrop.Label = side == MapBoxSide.Hostile ? MfdStrings.Chrome.ChipFoe : side == MapBoxSide.Friendly ? MfdStrings.Chrome.ChipOwn : MfdStrings.Chrome.ChipAll;
            string sideText = side == MapBoxSide.Hostile ? MfdStrings.Map.BoxHostile : side == MapBoxSide.Friendly ? MfdStrings.Map.BoxOwn : MfdStrings.Map.BoxAll;
            AvTip.Set(boxDrop.Rect, MfdStrings.Chrome.TipBoxSide(sideText));
        }

        AvText.Set(trackCountText, AvNum.Fixed(total, 0) + " " + MfdStrings.Chrome.ChipSel);
        Color countColor = total > 0
            ? AvStyleHost.FuiColor("picked", AvTheme.Picked)
            : AvStyleHost.FuiColor("ink-dim", AvTheme.Dim);
        trackCountText.color = countColor;
        if (trackCountIcon != null) trackCountIcon.color = countColor;

        if (controlAvail && controlBtn != null)
        {
            controlBtn.Label = controlLabel;
            controlBtn.SetIcon(MfdMapInteractions.IconForControl(controlAction));
            controlBtn.SetStyle(controlRelease ? AvButtonStyle.Danger : AvButtonStyle.Primary);
        }

        LayoutSelectPill();
    }

    private static void InvokeSelectedUnitControl()
    {
        if (lastControlRelease)
            MfdMapInteractions.InvokeUnitControl(controlTargetUnit, true, "map-pill");
        else if (controlTargetUnit != null && !controlTargetUnit.disabled)
            MfdMapInteractions.InvokeUnitControl(controlTargetUnit, false, "map-pill");
        RequestRefresh();
        RefreshSelectPill();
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

    internal static void RequestRefresh()
    {
        nextRead = 0f;
        lastTrackCount = -1;
    }

    private static void Restyle()
    {
        lastStyleGen = AvStyleHost.FuiGeneration;
        MfdChromeLay.PaintTacticalBar(selectPlate, accentTop: true);
        MfdChromeLay.PaintTacticalBar(selectMenuPlate, accentTop: true);
        if (promptPlate != null)
        {
            Color caution = AvStyleHost.FuiColor("caution", AvTheme.Warning);
            Color bg = AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground).WithAlpha(0.94f);
            promptPlate.Paint(bg, Color.clear);
            promptPlate.SetLeftBar(3f, caution);
            if (promptIcon != null) promptIcon.color = caution;
            if (promptText != null) promptText.color = AvStyleHost.FuiColor("ink", AvTheme.TextPrimary);
        }

        Color muted = AvStyleHost.FuiColor("ink-muted", AvTheme.Disabled);
        Color hairline = AvStyleHost.FuiColor("frame", AvTheme.Frame);
        if (selectIcon != null) selectIcon.color = muted;
        if (selectSep1 != null) selectSep1.color = hairline;
        if (selectSep2 != null) selectSep2.color = hairline;
        if (selectSep3 != null) selectSep3.color = hairline;
        Color countColor = lastTrackCount > 0
            ? AvStyleHost.FuiColor("picked", AvTheme.Picked)
            : AvStyleHost.FuiColor("ink-dim", AvTheme.Dim);
        if (trackCountText != null) trackCountText.color = countColor;
        if (trackCountIcon != null) trackCountIcon.color = countColor;
        UpdateBoxIconColor(lastBoxSide);

        RestyleControl(clickToggle);
        RestyleControl(dragToggle);
        RestyleControl(boxDrop);
        RestyleControl(frameBtn);
        RestyleControl(typeBtn);
        RestyleControl(clearBtn);
        RestyleControl(controlBtn);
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

        AvRowChrome.Flat(opt.Frame, opt.Active, opt.Hover);
        opt.Label.color = opt.Active || opt.Hover ? ink : dim;
        opt.Check.gameObject.SetActive(opt.Active);
        opt.Check.color = select;
    }

    internal static void Hide()
    {
        satelliteChrome = false;
        CommandOverlayState.AvionicsTakeControlVisible = false;
        SatelliteConsole.Hide();
        CloseSelectMenu();
        if (root != null) root.gameObject.SetActive(false);
        if (selectRoot != null) selectRoot.gameObject.SetActive(false);
        if (promptRoot != null) promptRoot.gameObject.SetActive(false);
        ReliefMapHud.Hide();
    }

    internal static void Reset()
    {
        satelliteChrome = false;
        CommandOverlayState.AvionicsTakeControlVisible = false;
        mapCanvas = null;
        SatelliteConsole.Reset();
        CloseSelectMenu();
        if (selectRoot != null) { MapUiPointer.Unregister(selectRoot); UnityEngine.Object.Destroy(selectRoot.gameObject); }
        if (selectMenu != null) { MapUiPointer.Unregister(selectMenu); UnityEngine.Object.Destroy(selectMenu.gameObject); }
        if (promptRoot != null) UnityEngine.Object.Destroy(promptRoot.gameObject);
        if (root != null)
        {
            root.gameObject.SetActive(false);
            root.name = Name + ".Retired";
            UnityEngine.Object.Destroy(root.gameObject);
        }
        root = selectRoot = selectMenu = promptRoot = null;
        SelectionSlot = ViewSlot = null;
        ticker = null;
        selectPlate = selectMenuPlate = promptPlate = null;
        selectSep1 = selectSep2 = selectSep3 = null;
        selectIcon = boxSideIcon = trackCountIcon = trackCountText = promptIcon = promptText = null;
        clickToggle = dragToggle = boxDrop = frameBtn = typeBtn = clearBtn = controlBtn = null;
        controlTargetUnit = null;
        lastControlAvail = lastControlRelease = false;
        lastControlKind = UnitControlKind.None;
        lastControlUnitId = PersistentID.None;
        lastControlLabel = "";
        menuOptions.Clear();
        lastPrompt = null;
        selectMenuOpen = false;
        lastStyleGen = -1;
        lastTrackCount = -1;
        MapArea = default;
    }
}
