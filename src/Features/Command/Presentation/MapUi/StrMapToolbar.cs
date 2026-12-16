using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Runtime;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

// Slim persistent smoked-glass HoI4 theater command toolbar over the map viewport (works in 2D Flat & 3D Relief).
// Registers ONE coarse RectTransform in MapControlRects and survives folding the 4-tab STR drawer.
internal static class StrMapToolbar
{
    private const string RootName = "NOAvionics.StrMapToolbar";
    private const float BarHeight = 32f;
    private const float BtnHeight = 24f;
    private const float HintHeight = 20f;
    private const float HintGap = 4f;
    private const float PadX = 6f;
    private const float Gap = 3f;
    private const float SepW = 1f;
    private const float SepPad = 5f;
    private const float ReliefTopOffset = -30f;
    private const float FlatTopOffset = -54f;
    private const float TickerGap = 6f;
    private const float IconOnlyBtnW = 28f;
    private const float LabelBtnPad = 10f;
    private const float MomentumW = 44f;
    private const float MomentumH = 6f;

    private static readonly (AvIcon Icon, string Full, string Tip)[] TabSpecs =
    {
        (AvIcon.Swords, "ARMY", "Army tab — fronts, brigades and standing missions."),
        (AvIcon.BuildingFactory, "PROD", "Production tab — factory pool, resources and deployment."),
        (AvIcon.Star, "CMD", "Command tab — doctrine and officer assignments."),
        (AvIcon.Radar2, "INTEL", "Intel tab — force balance, trenches, sieges and recon."),
    };

    private static readonly (StrMapTool Tool, AvIcon Icon, string Full, string Tip)[] ToolSpecs =
    {
        (StrMapTool.DrawFront, AvIcon.Line, "FRONT", "Drag on map to draw a custom frontline."),
        (StrMapTool.DrawFallback, AvIcon.Shield, "FALLBK", "Drag on map to draw a fallback entrenchment line."),
        (StrMapTool.DrawOffensive, AvIcon.ArrowUpRight, "PUSH", "Drag onto a hostile objective to launch an offensive."),
        (StrMapTool.PlaceGarrison, AvIcon.Building, "GARR", "Click a friendly zone to garrison selected brigade(s)."),
        (StrMapTool.PlacePatrol, AvIcon.Radar2, "PATROL", "Click the map to set a patrol sector."),
        (StrMapTool.AssignGeneral, AvIcon.Star, "GEN", "Click a friendly front, factory or city to dispatch a general."),
    };

    private static readonly Vector3[] tickerCorners = new Vector3[4];

    private static RectTransform barRoot;
    private static AvFrame barPlate;
    private static RectTransform hintRoot;
    private static AvFrame hintPlate;
    private static Image hintRail;
    private static TMP_Text hintText;

    private static AvControl drawerBtn;
    private static AvControl seatBtn;
    private static readonly AvControl[] tabBtns = new AvControl[4];
    private static readonly AvControl[] toolBtns = new AvControl[6];
    private static AvControl execBtn;
    private static AvControl closeBtn;
    private static readonly Image[] seps = new Image[4];
    private static AvGaugeGraphic momentumBar;
    private static TMP_Text statusText;

    private static RectTransform cachedViewport;
    private static Canvas cachedCanvas;
    private static RectTransform tickerRect;
    private static float nextTickerScan;

    private static bool registeredRect;
    private static int lastStyleGen = -1;
    private static float lastVpWidth = -1f;
    private static bool lastCompactTabs;
    private static bool lastRelief;
    private static float lastTopY = float.NaN;
    private static float nextRefresh;
    private static int lastWarRev = -1;
    private static bool lastStrOpen;
    private static int lastActiveTab = -1;
    private static StrMapTool lastArmedTool;
    private static int lastSelectedBrigades = -1;
    private static int lastSelectedFront = -1;
    private static bool lastSeated;
    private static bool lastHasSeat;
    private static string lastSeatText = string.Empty;
    private static string lastExecText = string.Empty;
    private static string lastHint = string.Empty;

    internal static bool Visible => barRoot != null && barRoot.gameObject.activeInHierarchy;

    internal static void Sync(DynamicMap map, bool active)
    {
        if (map == null || !DynamicMap.mapMaximized || map.mapBackground == null || !active)
        {
            Hide();
            return;
        }

        RectTransform viewport = map.mapBackground.rectTransform;
        if (barRoot == null || barRoot.parent != viewport)
            Build(viewport);
        if (barRoot == null) return;

        if (!barRoot.gameObject.activeSelf) barRoot.gameObject.SetActive(true);
        if (!registeredRect)
        {
            MapControlRects.Register(barRoot);
            registeredRect = true;
        }

        int styleGen = AvStyleHost.FuiGeneration;
        if (styleGen != lastStyleGen)
        {
            lastStyleGen = styleGen;
            Restyle();
        }

        float vpWidth = viewport.rect.width;
        bool relief = MfdTerrainRelief.IsDrawing;
        float topY = ResolveTopOffset(viewport, relief);

        bool layoutNeeded =
            Mathf.Abs(vpWidth - lastVpWidth) >= 1f ||
            relief != lastRelief ||
            float.IsNaN(lastTopY) ||
            Mathf.Abs(topY - lastTopY) >= 0.5f;

        if (layoutNeeded)
        {
            lastVpWidth = vpWidth;
            lastRelief = relief;
            lastTopY = topY;
        }

        int warRev = WarState.Available ? WarState.Revision : -1;
        bool strOpen = MfdPanelDock.IsStrOpen();
        int activeTab = ResolveActiveStrTab(strOpen);
        StrMapTool armed = CommandOverlayState.ActiveStrTool;
        int selBrigades = CommandOverlayState.SelectedBrigadeIds.Count;
        int selFront = CommandOverlayState.SelectedFrontId;
        bool seated = StrCommanderController.LocalSeated;
        byte side = StrCommanderController.LocalSide;
        WarSeatView seat = side != 0 ? WarState.GetSeat(side) : default;
        float now = Time.unscaledTime;

        bool stateDirty =
            layoutNeeded ||
            warRev != lastWarRev ||
            strOpen != lastStrOpen ||
            activeTab != lastActiveTab ||
            armed != lastArmedTool ||
            selBrigades != lastSelectedBrigades ||
            selFront != lastSelectedFront ||
            seated != lastSeated ||
            seat.HasPlayerSeat != lastHasSeat ||
            now >= nextRefresh;

        if (stateDirty)
        {
            lastWarRev = warRev;
            lastStrOpen = strOpen;
            lastActiveTab = activeTab;
            lastArmedTool = armed;
            lastSelectedBrigades = selBrigades;
            lastSelectedFront = selFront;
            lastSeated = seated;
            lastHasSeat = seat.HasPlayerSeat;
            nextRefresh = now + 0.25f;
            bool labelsChanged = RefreshState(side, seat, seated, strOpen, activeTab, armed, selBrigades, selFront, topY);
            if (layoutNeeded || labelsChanged)
                LayoutBar(vpWidth, topY);
        }
        else if (layoutNeeded)
        {
            LayoutBar(vpWidth, topY);
        }

        // Keep toolbar above the map/hit-layer, but below any open MapContextCard.
        EnsureTopOrder(viewport);
    }

    internal static void Hide()
    {
        if (registeredRect && barRoot != null)
        {
            MapControlRects.Unregister(barRoot);
            registeredRect = false;
        }
        AvBind.Active(barRoot, false);
        AvBind.Active(hintRoot, false);
    }

    internal static void Reset()
    {
        if (registeredRect && barRoot != null)
            MapControlRects.Unregister(barRoot);
        registeredRect = false;

        if (barRoot != null) UnityEngine.Object.Destroy(barRoot.gameObject);
        if (hintRoot != null) UnityEngine.Object.Destroy(hintRoot.gameObject);
        barRoot = null;
        barPlate = null;
        hintRoot = null;
        hintPlate = null;
        hintRail = null;
        hintText = null;
        drawerBtn = null;
        seatBtn = null;
        execBtn = null;
        closeBtn = null;
        momentumBar = null;
        statusText = null;
        Array.Clear(tabBtns, 0, tabBtns.Length);
        Array.Clear(toolBtns, 0, toolBtns.Length);
        Array.Clear(seps, 0, seps.Length);

        cachedViewport = null;
        cachedCanvas = null;
        tickerRect = null;
        nextTickerScan = 0f;
        lastStyleGen = -1;
        lastVpWidth = -1f;
        lastTopY = float.NaN;
        lastWarRev = -1;
        lastActiveTab = -1;
        lastSelectedBrigades = -1;
        lastSelectedFront = -1;
        lastCompactTabs = false;
        lastSeatText = string.Empty;
        lastExecText = string.Empty;
        lastHint = string.Empty;
    }

    private static void Build(RectTransform viewport)
    {
        Reset();
        cachedViewport = viewport;
        FindTicker(viewport);

        barRoot = AvLay.Child(viewport, RootName);
        AvLay.Nest(barRoot, true);
        barRoot.anchorMin = barRoot.anchorMax = new Vector2(0.5f, 1f);
        barRoot.pivot = new Vector2(0.5f, 1f);
        barRoot.sizeDelta = new Vector2(640f, BarHeight);

        barPlate = MfdChromeLay.SmokedGlass(barRoot, "Plate");
        AvLay.Fill(barPlate.rectTransform);
        barPlate.raycastTarget = true;

        drawerBtn = MakeButton(barRoot, "", AvIcon.ChevronLeft, MfdColumnFold.ToggleStrDrawer, AvButtonStyle.Quiet);
        AvTip.Set(drawerBtn.Rect, "Fold or expand STR drawer — Commander Mode and map tools stay active.");

        seatBtn = MakeButton(barRoot, "TAKE", AvIcon.Crown, OnSeatClicked, AvButtonStyle.Quiet);
        AvTip.Set(seatBtn.Rect, "Take or release theater command seat.");

        for (int i = 0; i < seps.Length; i++)
        {
            seps[i] = AvLay.Solid(barRoot, "Sep " + i, AvInk.Hairline);
            seps[i].raycastTarget = false;
        }

        for (int i = 0; i < TabSpecs.Length; i++)
        {
            int tabIndex = i;
            tabBtns[i] = MakeButton(barRoot, TabSpecs[i].Full, TabSpecs[i].Icon, () => OnTabClicked(tabIndex), AvButtonStyle.Quiet);
            AvTip.Set(tabBtns[i].Rect, TabSpecs[i].Tip);
        }

        for (int i = 0; i < ToolSpecs.Length; i++)
        {
            StrMapTool tool = ToolSpecs[i].Tool;
            toolBtns[i] = MakeButton(barRoot, ToolSpecs[i].Full, ToolSpecs[i].Icon, () => StrCommanderController.ToggleTool(tool), AvButtonStyle.Quiet);
            AvTip.Set(toolBtns[i].Rect, ToolSpecs[i].Tip);
        }

        execBtn = MakeButton(barRoot, "EXEC", AvIcon.PlayerPlay, StrCommanderController.ToggleSelectedFrontExecute, AvButtonStyle.Quiet);
        AvTip.Set(execBtn.Rect, "Execute or halt the selected front's battle plan.");

        var barGo = new GameObject("Momentum", typeof(RectTransform), typeof(CanvasRenderer));
        barGo.transform.SetParent(barRoot, false);
        momentumBar = barGo.AddComponent<AvGaugeGraphic>();
        momentumBar.Shape = AvGaugeShape.Bar;
        momentumBar.raycastTarget = false;
        momentumBar.Value = 0.5f;

        statusText = AvText.Make(barRoot, "Status", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(statusText, false);
        statusText.raycastTarget = false;

        closeBtn = MakeButton(barRoot, "", AvIcon.X, StrCommanderController.ExitCommanderMode, AvButtonStyle.Quiet);
        AvTip.Set(closeBtn.Rect, "Exit Commander Mode and hide map toolbar.");

        // Live hint pill beneath the toolbar (non-blocking, visible only when a tool is armed or brigades selected).
        hintRoot = AvLay.Child(viewport, RootName + ".Hint");
        AvLay.Nest(hintRoot, false);
        hintRoot.anchorMin = hintRoot.anchorMax = new Vector2(0.5f, 1f);
        hintRoot.pivot = new Vector2(0.5f, 1f);
        CanvasGroup cg = hintRoot.gameObject.AddComponent<CanvasGroup>();
        cg.blocksRaycasts = false;
        cg.interactable = false;

        hintPlate = MfdChromeLay.SmokedGlass(hintRoot, "Plate");
        AvLay.Fill(hintPlate.rectTransform);
        hintRail = AvLay.Solid(hintRoot, "Rail", AvInk.Select);
        hintRail.raycastTarget = false;
        hintText = AvText.Make(hintRoot, "Text", AvTextRole.Micro, "", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(hintText, false);
        hintText.raycastTarget = false;
        hintRoot.gameObject.SetActive(false);

        lastStyleGen = -1;
        lastVpWidth = -1f;
        Restyle();
    }

    private static AvControl MakeButton(RectTransform parent, string label, AvIcon icon, Action onClick, AvButtonStyle style)
    {
        AvControl ctrl = AvControl.Make(parent, new AvControl.Spec(label, onClick, style, icon));
        ctrl.SingleLine();
        ctrl.SetLabelRole(AvTextRole.Micro);
        ctrl.SetRadius(2f);
        ctrl.Bracket = 0f;
        ctrl.Flat = true;
        ctrl.SetGlyphSize(13.5f);
        ctrl.SetIcon(icon);
        return ctrl;
    }

    private static float MeasureButtonWidth(AvControl ctrl, bool iconOnly, float minWidth)
    {
        if (iconOnly) return IconOnlyBtnW;
        return Mathf.Max(minWidth, Mathf.Ceil(ctrl.PreferredWidth) + LabelBtnPad);
    }

    private static float EstimateTotalWidth(bool compactTabs, bool compactTools, bool showStatus, float statusW)
    {
        float w = PadX + 26f + Gap + MeasureButtonWidth(seatBtn, iconOnly: false, minWidth: 62f) + SepPad + SepW + SepPad;
        for (int i = 0; i < tabBtns.Length; i++)
        {
            tabBtns[i].Label = compactTabs ? "" : TabSpecs[i].Full;
            w += MeasureButtonWidth(tabBtns[i], compactTabs, minWidth: 62f) + Gap;
        }
        w += SepPad - Gap + SepW + SepPad;
        for (int i = 0; i < toolBtns.Length; i++)
        {
            toolBtns[i].Label = compactTools ? "" : ToolSpecs[i].Full;
            w += MeasureButtonWidth(toolBtns[i], compactTools, minWidth: 64f) + Gap;
        }
        w += SepPad - Gap + SepW + SepPad;
        execBtn.Label = compactTabs ? "" : (string.IsNullOrEmpty(lastExecText) ? "EXEC" : lastExecText);
        w += MeasureButtonWidth(execBtn, compactTabs, minWidth: 62f) + SepPad;
        if (showStatus)
            w += SepW + SepPad + MomentumW + 6f + statusW + Gap;
        w += 24f + PadX;
        return w;
    }

    private static void LayoutBar(float vpWidth, float topY)
    {
        if (barRoot == null) return;

        float maxBarW = Mathf.Max(260f, vpWidth - 24f);
        bool showStatus = vpWidth >= 600f;
        float statusW = vpWidth >= 1020f ? 68f : 54f;

        bool compactTabs = false;
        bool compactTools = false;
        float est = EstimateTotalWidth(compactTabs: false, compactTools: false, showStatus, statusW);
        if (est > maxBarW)
        {
            compactTools = true;
            est = EstimateTotalWidth(compactTabs: false, compactTools: true, showStatus, statusW);
        }
        if (est > maxBarW)
        {
            compactTabs = true;
            EstimateTotalWidth(compactTabs: true, compactTools: true, showStatus, statusW);
        }
        lastCompactTabs = compactTabs;

        float x = PadX;
        float btnY = -(BarHeight - BtnHeight) * 0.5f;
        float sepY = -(BarHeight - 16f) * 0.5f;

        // Drawer fold/expand + Seat pill.
        MfdChromeLay.Place(drawerBtn.Rect, new Rect(x, btnY, 26f, BtnHeight));
        x += 26f + Gap;

        float seatW = MeasureButtonWidth(seatBtn, iconOnly: false, minWidth: 62f);
        MfdChromeLay.Place(seatBtn.Rect, new Rect(x, btnY, seatW, BtnHeight));
        x += seatW + SepPad;

        PlaceSep(0, ref x, sepY);

        // 4 STR drawer tab pills.
        for (int i = 0; i < tabBtns.Length; i++)
        {
            tabBtns[i].Label = compactTabs ? "" : TabSpecs[i].Full;
            float tabW = MeasureButtonWidth(tabBtns[i], compactTabs, minWidth: 62f);
            MfdChromeLay.Place(tabBtns[i].Rect, new Rect(x, btnY, tabW, BtnHeight));
            x += tabW + Gap;
        }
        x += SepPad - Gap;

        PlaceSep(1, ref x, sepY);

        // 6 Direct Map Tools.
        for (int i = 0; i < toolBtns.Length; i++)
        {
            toolBtns[i].Label = compactTools ? "" : ToolSpecs[i].Full;
            float toolW = MeasureButtonWidth(toolBtns[i], compactTools, minWidth: 64f);
            MfdChromeLay.Place(toolBtns[i].Rect, new Rect(x, btnY, toolW, BtnHeight));
            x += toolW + Gap;
        }
        x += SepPad - Gap;

        PlaceSep(2, ref x, sepY);

        // Execute plan button.
        execBtn.Label = compactTabs ? "" : (string.IsNullOrEmpty(lastExecText) ? "EXEC" : lastExecText);
        float execW = MeasureButtonWidth(execBtn, compactTabs, minWidth: 62f);
        MfdChromeLay.Place(execBtn.Rect, new Rect(x, btnY, execW, BtnHeight));
        x += execW + SepPad;

        // Momentum bar + status readout (hide on ultra-narrow viewports so bar fits cleanly).
        AvBind.Active(seps[3], showStatus);
        AvBind.Active(momentumBar, showStatus);
        AvBind.Active(statusText, showStatus);
        if (showStatus)
        {
            PlaceSep(3, ref x, sepY);
            MfdChromeLay.Place(momentumBar.rectTransform, new Rect(x, -(BarHeight - MomentumH) * 0.5f, MomentumW, MomentumH));
            x += MomentumW + 6f;
            MfdChromeLay.Place(statusText.rectTransform, new Rect(x, 0f, statusW, BarHeight));
            x += statusW + Gap;
        }

        // Exit commander mode button.
        MfdChromeLay.Place(closeBtn.Rect, new Rect(x, btnY, 24f, BtnHeight));
        x += 24f + PadX;

        float totalW = Mathf.Min(x, maxBarW);
        barRoot.sizeDelta = new Vector2(totalW, BarHeight);
        barRoot.anchoredPosition = new Vector2(0f, topY);
    }

    private static void PlaceSep(int index, ref float x, float sepY)
    {
        MfdChromeLay.Place(seps[index].rectTransform, new Rect(x, sepY, SepW, 16f));
        x += SepW + SepPad;
    }

    private static bool RefreshState(
        byte side,
        WarSeatView seat,
        bool seated,
        bool strOpen,
        int activeTab,
        StrMapTool armed,
        int selectedBrigades,
        int selectedFront,
        float topY)
    {
        if (barRoot == null) return false;

        drawerBtn.SetIcon(strOpen ? AvIcon.ChevronLeft : AvIcon.ChevronRight);
        drawerBtn.Latched = strOpen;

        string nextSeatText;
        if (seated)
        {
            nextSeatText = "SEAT";
            seatBtn.Latched = true;
            seatBtn.Interactable = true;
        }
        else if (!seat.HasPlayerSeat)
        {
            nextSeatText = seat.SeatLocked && !seat.CanAppointSeat ? "LOCK" : "TAKE";
            seatBtn.Latched = false;
            // A read-only war (living war off) never gives the seat, as the STR panel's TAKE SEAT says too.
            seatBtn.Interactable = seat.LocalCanTake && (!seat.SeatLocked || seat.CanAppointSeat) && MissionProfile.AllowsModule("living-war");
        }
        else
        {
            nextSeatText = "BUSY";
            seatBtn.Latched = false;
            seatBtn.Interactable = false;
        }
        bool labelsChanged = !string.Equals(nextSeatText, lastSeatText, StringComparison.Ordinal);
        if (labelsChanged)
        {
            lastSeatText = nextSeatText;
            seatBtn.Label = nextSeatText;
        }

        for (int i = 0; i < tabBtns.Length; i++)
            tabBtns[i].Latched = strOpen && activeTab == i;

        for (int i = 0; i < toolBtns.Length; i++)
        {
            toolBtns[i].Interactable = seated;
            toolBtns[i].Latched = seated && armed == ToolSpecs[i].Tool;
        }

        WarSnapshotView snap = WarState.Snapshot;
        bool executing = false;
        bool hasFront = false;
        IReadOnlyList<WarFrontView> fronts = snap.Fronts;
        for (int i = 0; i < fronts.Count; i++)
        {
            WarFrontView f = fronts[i];
            if (f.Side != side) continue;
            if (selectedFront > 0 ? f.Id == selectedFront : !hasFront)
            {
                hasFront = true;
                executing = f.ExecutePlan;
                if (selectedFront > 0) break;
            }
        }

        execBtn.Interactable = seated && hasFront;
        execBtn.Latched = seated && executing;
        execBtn.SetIcon(executing ? AvIcon.PlayerPause : AvIcon.PlayerPlay);
        string nextExecText = executing ? "HALT" : "EXEC";
        if (!string.Equals(nextExecText, lastExecText, StringComparison.Ordinal))
        {
            lastExecText = nextExecText;
            labelsChanged = true;
            if (!lastCompactTabs) execBtn.Label = nextExecText;
        }

        // Momentum bar & status readout.
        float friendlyShare = ComputeFriendlyZoneShare(in snap, side);
        if (momentumBar != null) momentumBar.Value = friendlyShare;

        if (statusText != null)
        {
            if (selectedBrigades > 0)
            {
                AvText.Set(statusText, selectedBrigades.ToString(CultureInfo.InvariantCulture) + " BRIG");
                statusText.color = AvStyleHost.FuiColor("picked", AvTheme.Picked);
            }
            else if (WarState.TryGetPool(side, out WarPoolView pool))
            {
                AvText.Set(statusText, "$" + AvNum.Fixed(pool.Balance, 0) + "M");
                statusText.color = AvInk.Ink;
            }
            else
            {
                AvText.Set(statusText, AvNum.PercentWhole(friendlyShare));
                statusText.color = AvInk.Dim;
            }
        }

        UpdateHintPill(armed, selectedBrigades, topY);
        return labelsChanged;
    }

    private static void UpdateHintPill(StrMapTool armed, int selectedBrigades, float topY)
    {
        string hint = ResolveHintText(armed, selectedBrigades);
        if (string.IsNullOrEmpty(hint))
        {
            AvBind.Active(hintRoot, false);
            lastHint = string.Empty;
            return;
        }

        AvBind.Active(hintRoot, true);
        Color accent = armed == StrMapTool.DrawOffensive
            ? AvInk.Hostile
            : armed == StrMapTool.DrawFallback
                ? AvInk.State(AvState.Caution)
                : armed != StrMapTool.None
                    ? AvInk.Select
                    : AvStyleHost.FuiColor("picked", AvTheme.Picked);

        hintRail.color = accent;
        hintText.color = AvInk.Ink;

        if (!string.Equals(hint, lastHint, StringComparison.Ordinal))
        {
            lastHint = hint;
            AvText.Set(hintText, hint);
        }

        float maxW = Mathf.Max(220f, lastVpWidth - 36f);
        float w = Mathf.Clamp(AvText.Width(hintText) + 22f, 180f, maxW);
        hintRoot.sizeDelta = new Vector2(w, HintHeight);
        hintRoot.anchoredPosition = new Vector2(0f, topY - BarHeight - HintGap);
        MfdChromeLay.Place(hintRail.rectTransform, new Rect(2f, -3f, 3f, HintHeight - 6f));
        MfdChromeLay.Place(hintText.rectTransform, new Rect(10f, 0f, w - 16f, HintHeight));
    }

    private static string ResolveHintText(StrMapTool armed, int selectedBrigades)
    {
        switch (armed)
        {
            case StrMapTool.DrawFront:
                return "DRAG TO DRAW FRONTLINE · RIGHT-CLICK OR ESC CANCELS";
            case StrMapTool.DrawFallback:
                return "DRAG TO DRAW FALLBACK LINE · RIGHT-CLICK OR ESC CANCELS";
            case StrMapTool.DrawOffensive:
                return "DRAG ONTO HOSTILE OBJECTIVE FOR OFFENSIVE ARROW · RIGHT-CLICK OR ESC CANCELS";
            case StrMapTool.AssignBrigade:
                return "CLICK A FRIENDLY FRONT TO ASSIGN BRIGADE · RIGHT-CLICK OR ESC CANCELS";
            case StrMapTool.PlaceGarrison:
                return "CLICK A FRIENDLY ZONE TO GARRISON · RIGHT-CLICK OR ESC CANCELS";
            case StrMapTool.PlacePatrol:
                return "CLICK MAP TO PLACE PATROL SECTOR · RIGHT-CLICK OR ESC CANCELS";
            case StrMapTool.AssignGeneral:
                return "CLICK A FRIENDLY FRONT, FACTORY OR CITY TO ASSIGN GENERAL · RIGHT-CLICK OR ESC CANCELS";
            default:
                if (selectedBrigades > 0)
                    return selectedBrigades.ToString(CultureInfo.InvariantCulture) +
                           (selectedBrigades == 1 ? " BRIGADE SELECTED" : " BRIGADES SELECTED") +
                           " · RMB MOVE / ATTACK / ASSIGN · ALT+RMB MENU · ESC CLEARS";
                return string.Empty;
        }
    }

    private static void OnSeatClicked()
    {
        byte side = StrCommanderController.LocalSide;
        if (side == 0) return;
        WarSeatView seat = WarState.GetSeat(side);
        if (seat.HasPlayerSeat && seat.LocalCanTake)
        {
            WarOrderResult res = WarState.ReleaseSeat();
            if (!string.IsNullOrEmpty(res.CausalSentence)) MfdMapInteractions.Echo(res.CausalSentence.ToUpperInvariant());
            return;
        }
        if (!seat.HasPlayerSeat && seat.LocalCanTake)
        {
            WarOrderResult res = WarState.TakeSeat();
            if (!string.IsNullOrEmpty(res.CausalSentence)) MfdMapInteractions.Echo(res.CausalSentence.ToUpperInvariant());
        }
    }

    private static void OnTabClicked(int tabIndex)
    {
        bool strOpen = MfdPanelDock.IsStrOpen();
        if (strOpen && ResolveActiveStrTab(true) == tabIndex)
        {
            MfdColumnFold.ToggleStrDrawer();
            return;
        }
        MfdColumnFold.OpenStrTab(tabIndex);
    }

    private static int ResolveActiveStrTab(bool strOpen)
    {
        if (!strOpen) return -1;
        MfdPage str = MfdPages.Find(MfdSlots.Str);
        return str != null && str.Console != null ? str.Console.CurrentPage : -1;
    }

    private static float ComputeFriendlyZoneShare(in WarSnapshotView snap, byte side)
    {
        IReadOnlyList<WarZoneView> zones = snap.Zones;
        if (zones == null || zones.Count == 0 || side == 0) return 0.5f;
        int own = 0;
        for (int i = 0; i < zones.Count; i++)
            if (zones[i].Owner == side) own++;
        return Mathf.Clamp01(own / (float)zones.Count);
    }

    private static void Restyle()
    {
        if (barRoot == null) return;
        MfdChromeLay.PaintSmoked(barPlate);
        MfdChromeLay.PaintSmoked(hintPlate);
        Color rule = AvInk.Hairline;
        for (int i = 0; i < seps.Length; i++)
            if (seps[i] != null) seps[i].color = rule;
        if (momentumBar != null)
        {
            momentumBar.Track = AvInk.Hostile.WithAlpha(0.90f);
            momentumBar.FillColor = momentumBar.FillEnd = AvInk.Friendly;
            momentumBar.SetVerticesDirty();
        }
        drawerBtn.Restyle();
        seatBtn.Restyle();
        execBtn.Restyle();
        closeBtn.Restyle();
        for (int i = 0; i < tabBtns.Length; i++) tabBtns[i].Restyle();
        for (int i = 0; i < toolBtns.Length; i++) toolBtns[i].Restyle();
    }

    private static void FindTicker(RectTransform viewport)
    {
        if (viewport == null) return;
        if (cachedCanvas == null || cachedViewport != viewport)
        {
            cachedViewport = viewport;
            Canvas c = viewport.GetComponentInParent<Canvas>();
            cachedCanvas = c != null && c.rootCanvas != null ? c.rootCanvas : c;
        }
        if (cachedCanvas == null) return;
        Transform rootTf = cachedCanvas.transform;
        for (int i = 0; i < rootTf.childCount; i++)
        {
            Transform child = rootTf.GetChild(i);
            if (child.name == "NOAvionics.NewsTicker")
            {
                tickerRect = child as RectTransform;
                return;
            }
        }
    }

    private static float ResolveTopOffset(RectTransform viewport, bool relief)
    {
        float baseline = relief ? ReliefTopOffset : FlatTopOffset;
        if (tickerRect == null)
        {
            float now = Time.unscaledTime;
            if (now >= nextTickerScan)
            {
                nextTickerScan = now + 1f;
                FindTicker(viewport);
            }
        }
        if (tickerRect == null || !tickerRect.gameObject.activeInHierarchy)
            return baseline;

        tickerRect.GetWorldCorners(tickerCorners);
        Vector3 localBottom = viewport.InverseTransformPoint(tickerCorners[0]);
        float belowTicker = localBottom.y - viewport.rect.yMax - TickerGap;
        return float.IsFinite(belowTicker) ? Mathf.Min(baseline, belowTicker) : baseline;
    }

    private static void EnsureTopOrder(RectTransform viewport)
    {
        if (barRoot == null || barRoot.parent != viewport) return;
        int last = viewport.childCount - 1;
        if (barRoot.GetSiblingIndex() < last - 1) barRoot.SetAsLastSibling();
        if (hintRoot != null && hintRoot.gameObject.activeSelf && hintRoot.GetSiblingIndex() < viewport.childCount - 1)
            hintRoot.SetAsLastSibling();
    }
}
