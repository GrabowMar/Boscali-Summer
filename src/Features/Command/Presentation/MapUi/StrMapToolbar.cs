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
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Runtime;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

// Slim persistent smoked-glass theater command toolbar over the map viewport (2D Flat & 3D Relief):
// When STR drawer is unfolded, renders a lean tool-only strip (Fold | ATTACK / DEFEND / AIR: <KIND> | [X])
// with zero duplication of the STR panel header. When folded, expands to full tabs + seat + momentum + $M.
// Strictly revision/event-driven (zero idle timer rebuilds).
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
    private const float FlatTopOffset = -30f;
    private const float TickerGap = 6f;
    private const float IconOnlyBtnW = 28f;
    private const float LabelBtnPad = 10f;
    private const float MomentumW = 46f;
    private const float MomentumH = 6f;

    private static readonly (AvIcon Icon, string Full, string Tip)[] TabSpecs =
    {
        (AvIcon.Swords, "THEATER", "Theater tab: fronts, postures, battle groups and momentum."),
        (AvIcon.Plane, "AIR", "Air & Ops tab: air doctrine, formation dispatch, live air packages and OPS."),
        (AvIcon.BuildingFactory, "HQ", "HQ & Intel tab: economy presets, deploy battle groups, officers and intel."),
    };

    private static readonly (StrMapTool Tool, AvIcon Icon, string Full, string Tip)[] ToolSpecs =
    {
        (StrMapTool.Attack, AvIcon.ArrowUpRight, "ATTACK", "Drag from a front onto a hostile objective to launch an offensive."),
        (StrMapTool.Defend, AvIcon.Shield, "DEFEND", "Click a friendly zone to garrison/fortify, or drag to draw a fallback line."),
        (StrMapTool.AirPackage, AvIcon.Formation, "AIR PKG", "Click a front or zone to dispatch a standing air formation package."),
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
    private static readonly AvControl[] tabBtns = new AvControl[3];
    private static readonly AvControl[] toolBtns = new AvControl[3];
    private static AvControl closeBtn;
    private static readonly Image[] seps = new Image[3];
    private static AvGaugeGraphic momentumBar;
    private static TMP_Text statusText;

    private static RectTransform cachedViewport;
    private static Canvas cachedCanvas;
    private static RectTransform tickerRect;
    private static float nextTickerScan;

    private static bool registeredRect;
    private static int lastStyleGen = -1;
    private static float lastVpWidth = -1f;
    private static bool lastRelief;
    private static float lastTopY = float.NaN;
    private static int lastWarRev = -1;
    private static int lastTopoRev = -1;
    private static int lastCountersRev = -1;
    private static bool lastStrOpen;
    private static int lastActiveTab = -1;
    private static StrMapTool lastArmedTool;
    private static int lastSelectedGroups = -1;
    private static int lastSelectedAirPkg = -1;
    private static int lastSelectedFront = -1;
    private static WarAirPackageKind lastPendingAirKind;
    private static WarGroupTemplate lastPendingGroupTpl;
    private static bool lastSeated;
    private static bool lastCanCommand;
    private static bool lastHasSeat;
    private static string lastSeatText = string.Empty;
    private static string lastAirBtnText = "AIR: CAP";
    private static string lastHint = string.Empty;

    internal static bool Visible => barRoot != null && barRoot.gameObject.activeInHierarchy;

    internal static float BottomOffsetFromTop =>
        !Visible || float.IsNaN(lastTopY)
            ? 0f
            : -lastTopY + BarHeight + (hintRoot != null && hintRoot.gameObject.activeSelf ? HintGap + HintHeight : 0f);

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
        int topoRev = WarState.Available ? WarState.TopologyRevision : -1;
        int countersRev = WarState.Available ? WarState.CountersRevision : -1;
        bool strOpen = MfdPanelDock.IsStrOpen();
        int activeTab = ResolveActiveStrTab(strOpen);
        StrMapTool armed = CommandOverlayState.ActiveStrTool;
        int selGroups = CommandOverlayState.SelectedGroupIds.Count;
        int selAirPkg = CommandOverlayState.SelectedAirPackageId;
        int selFront = CommandOverlayState.SelectedFrontId;
        WarAirPackageKind pendingAirKind = CommandOverlayState.PendingAirPackageKind;
        WarGroupTemplate pendingGroupTpl = CommandOverlayState.PendingGroupTemplate;
        bool seated = StrCommanderController.LocalSeated;
        bool canCommand = StrCommanderController.LocalCanCommand;
        byte side = StrCommanderController.LocalSide;
        WarSeatView seat = side != 0 ? WarState.GetSeat(side) : default;

        bool strOpenChanged = strOpen != lastStrOpen;
        bool stateDirty =
            layoutNeeded ||
            warRev != lastWarRev ||
            topoRev != lastTopoRev ||
            countersRev != lastCountersRev ||
            strOpenChanged ||
            activeTab != lastActiveTab ||
            armed != lastArmedTool ||
            selGroups != lastSelectedGroups ||
            selAirPkg != lastSelectedAirPkg ||
            selFront != lastSelectedFront ||
            pendingAirKind != lastPendingAirKind ||
            pendingGroupTpl != lastPendingGroupTpl ||
            seated != lastSeated ||
            canCommand != lastCanCommand ||
            seat.HasPlayerSeat != lastHasSeat;

        if (stateDirty)
        {
            lastWarRev = warRev;
            lastTopoRev = topoRev;
            lastCountersRev = countersRev;
            lastStrOpen = strOpen;
            lastActiveTab = activeTab;
            lastArmedTool = armed;
            lastSelectedGroups = selGroups;
            lastSelectedAirPkg = selAirPkg;
            lastSelectedFront = selFront;
            lastPendingAirKind = pendingAirKind;
            lastPendingGroupTpl = pendingGroupTpl;
            lastSeated = seated;
            lastCanCommand = canCommand;
            lastHasSeat = seat.HasPlayerSeat;

            bool labelsChanged = RefreshState(side, seat, seated, canCommand, strOpen, activeTab, armed, pendingAirKind, selGroups, selAirPkg, topY);
            if (layoutNeeded || strOpenChanged || labelsChanged)
                LayoutBar(vpWidth, topY, strOpen);
        }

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
        lastTopoRev = -1;
        lastCountersRev = -1;
        lastActiveTab = -1;
        lastSelectedGroups = -1;
        lastSelectedAirPkg = -1;
        lastSelectedFront = -1;
        lastSeated = false;
        lastCanCommand = false;
        lastSeatText = string.Empty;
        lastAirBtnText = "AIR: CAP";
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
        AvTip.Set(drawerBtn.Rect, "Fold or expand STR drawer. Commander Mode and map tools stay active.");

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
            string initialLabel = tool == StrMapTool.AirPackage ? lastAirBtnText : ToolSpecs[i].Full;
            toolBtns[i] = MakeButton(barRoot, initialLabel, ToolSpecs[i].Icon, () => StrCommanderController.ToggleTool(tool), AvButtonStyle.Quiet);
            AvTip.Set(toolBtns[i].Rect, ToolSpecs[i].Tip);
        }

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

    private static string ToolLabelFor(int index) =>
        ToolSpecs[index].Tool == StrMapTool.AirPackage ? lastAirBtnText : ToolSpecs[index].Full;

    private static float EstimateTotalWidth(bool slim, bool compactTabs, bool compactTools, bool showStatus, float statusW)
    {
        float w = PadX + 26f;
        if (slim)
        {
            w += SepPad + SepW + SepPad;
            for (int i = 0; i < toolBtns.Length; i++)
            {
                toolBtns[i].Label = compactTools ? "" : ToolLabelFor(i);
                w += MeasureButtonWidth(toolBtns[i], compactTools, minWidth: 66f) + Gap;
            }
            w += SepPad - Gap + SepW + SepPad + 24f + PadX;
            return w;
        }

        w += Gap + MeasureButtonWidth(seatBtn, iconOnly: false, minWidth: 60f) + SepPad + SepW + SepPad;
        for (int i = 0; i < tabBtns.Length; i++)
        {
            tabBtns[i].Label = compactTabs ? "" : TabSpecs[i].Full;
            w += MeasureButtonWidth(tabBtns[i], compactTabs, minWidth: 58f) + Gap;
        }
        w += SepPad - Gap + SepW + SepPad;
        for (int i = 0; i < toolBtns.Length; i++)
        {
            toolBtns[i].Label = compactTools ? "" : ToolLabelFor(i);
            w += MeasureButtonWidth(toolBtns[i], compactTools, minWidth: 66f) + Gap;
        }
        w += SepPad - Gap;
        if (showStatus)
            w += SepW + SepPad + MomentumW + 6f + statusW + Gap;
        w += 24f + PadX;
        return w;
    }

    private static void LayoutBar(float vpWidth, float topY, bool strOpen)
    {
        if (barRoot == null) return;

        bool slim = strOpen;
        float maxBarW = Mathf.Max(240f, vpWidth - 24f);
        bool showStatus = !slim && vpWidth >= 560f;
        float statusW = vpWidth >= 980f ? 68f : 56f;

        bool compactTabs = false;
        bool compactTools = false;
        float est = EstimateTotalWidth(slim, compactTabs: false, compactTools: false, showStatus, statusW);
        if (est > maxBarW)
        {
            compactTools = true;
            est = EstimateTotalWidth(slim, compactTabs: false, compactTools: true, showStatus, statusW);
        }
        if (!slim && est > maxBarW)
        {
            compactTabs = true;
            EstimateTotalWidth(slim, compactTabs: true, compactTools: true, showStatus, statusW);
        }

        float x = PadX;
        float btnY = -(BarHeight - BtnHeight) * 0.5f;
        float sepY = -(BarHeight - 16f) * 0.5f;

        MfdChromeLay.Place(drawerBtn.Rect, new Rect(x, btnY, 26f, BtnHeight));
        x += 26f;

        AvBind.Active(seatBtn.Rect, !slim);
        for (int i = 0; i < tabBtns.Length; i++)
            AvBind.Active(tabBtns[i].Rect, !slim);

        if (slim)
        {
            x += SepPad;
            AvBind.Active(seps[0], true);
            PlaceSep(0, ref x, sepY);
            AvBind.Active(seps[1], false);

            for (int i = 0; i < toolBtns.Length; i++)
            {
                toolBtns[i].Label = compactTools ? "" : ToolLabelFor(i);
                float toolW = MeasureButtonWidth(toolBtns[i], compactTools, minWidth: 66f);
                MfdChromeLay.Place(toolBtns[i].Rect, new Rect(x, btnY, toolW, BtnHeight));
                x += toolW + Gap;
            }
            x += SepPad - Gap;

            AvBind.Active(seps[2], true);
            PlaceSep(2, ref x, sepY);
            AvBind.Active(momentumBar, false);
            AvBind.Active(statusText, false);
        }
        else
        {
            x += Gap;
            float seatW = MeasureButtonWidth(seatBtn, iconOnly: false, minWidth: 60f);
            MfdChromeLay.Place(seatBtn.Rect, new Rect(x, btnY, seatW, BtnHeight));
            x += seatW + SepPad;

            AvBind.Active(seps[0], true);
            PlaceSep(0, ref x, sepY);

            for (int i = 0; i < tabBtns.Length; i++)
            {
                tabBtns[i].Label = compactTabs ? "" : TabSpecs[i].Full;
                float tabW = MeasureButtonWidth(tabBtns[i], compactTabs, minWidth: 58f);
                MfdChromeLay.Place(tabBtns[i].Rect, new Rect(x, btnY, tabW, BtnHeight));
                x += tabW + Gap;
            }
            x += SepPad - Gap;

            AvBind.Active(seps[1], true);
            PlaceSep(1, ref x, sepY);

            for (int i = 0; i < toolBtns.Length; i++)
            {
                toolBtns[i].Label = compactTools ? "" : ToolLabelFor(i);
                float toolW = MeasureButtonWidth(toolBtns[i], compactTools, minWidth: 66f);
                MfdChromeLay.Place(toolBtns[i].Rect, new Rect(x, btnY, toolW, BtnHeight));
                x += toolW + Gap;
            }
            x += SepPad - Gap;

            AvBind.Active(seps[2], showStatus);
            AvBind.Active(momentumBar, showStatus);
            AvBind.Active(statusText, showStatus);
            if (showStatus)
            {
                PlaceSep(2, ref x, sepY);
                MfdChromeLay.Place(momentumBar.rectTransform, new Rect(x, -(BarHeight - MomentumH) * 0.5f, MomentumW, MomentumH));
                x += MomentumW + 6f;
                MfdChromeLay.Place(statusText.rectTransform, new Rect(x, 0f, statusW, BarHeight));
                x += statusW + Gap;
            }
        }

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
        bool canCommand,
        bool strOpen,
        int activeTab,
        StrMapTool armed,
        WarAirPackageKind pendingAirKind,
        int selectedGroups,
        int selectedAirPkg,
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
        else if (canCommand)
        {
            nextSeatText = "AI AUTO";
            seatBtn.Latched = false;
            seatBtn.Interactable = true;
        }
        else if (!seat.HasPlayerSeat)
        {
            nextSeatText = seat.SeatLocked && !seat.CanAppointSeat ? "LOCK" : "TAKE";
            seatBtn.Latched = false;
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

        string nextAirText = "AIR: " + StrGeneralSeatModel.AirPackageKindShort(pendingAirKind);
        if (!string.Equals(nextAirText, lastAirBtnText, StringComparison.Ordinal))
        {
            lastAirBtnText = nextAirText;
            labelsChanged = true;
        }

        for (int i = 0; i < tabBtns.Length; i++)
            tabBtns[i].Latched = strOpen && activeTab == i;

        for (int i = 0; i < toolBtns.Length; i++)
        {
            toolBtns[i].Interactable = canCommand;
            toolBtns[i].Latched = canCommand && armed == ToolSpecs[i].Tool;
        }

        WarSnapshotView snap = WarState.ViewerSnapshot;

        // Canonical Momentum bar (same formula as THEATER tab).
        float momentumShare = StrGeneralSeatModel.ComputeMomentumShare(in snap, side);
        if (momentumBar != null) momentumBar.Value = momentumShare;

        if (statusText != null)
        {
            if (selectedGroups > 0)
            {
                AvText.Set(statusText, selectedGroups.ToString(CultureInfo.InvariantCulture) + " GRP");
                statusText.color = AvStyleHost.FuiColor("picked", AvTheme.Picked);
            }
            else if (selectedAirPkg > 0)
            {
                AvText.Set(statusText, "AIR PKG");
                statusText.color = AvInk.Select;
            }
            else if (WarState.TryGetPool(side, out WarPoolView pool))
            {
                AvText.Set(statusText, "$" + AvNum.Fixed(pool.Balance, 0) + "M");
                statusText.color = AvInk.Ink;
            }
            else
            {
                AvText.Set(statusText, AvNum.PercentWhole(momentumShare));
                statusText.color = AvInk.Dim;
            }
        }

        UpdateHintPill(armed, selectedGroups, topY);
        return labelsChanged;
    }

    private static void UpdateHintPill(StrMapTool armed, int selectedGroups, float topY)
    {
        string hint = ResolveHintText(armed, selectedGroups);
        if (string.IsNullOrEmpty(hint))
        {
            AvBind.Active(hintRoot, false);
            lastHint = string.Empty;
            return;
        }

        AvBind.Active(hintRoot, true);
        Color accent = armed switch
        {
            StrMapTool.Attack => AvInk.Hostile,
            StrMapTool.Defend => AvInk.State(AvState.Caution),
            StrMapTool.AirPackage => AvInk.Select,
            StrMapTool.DeployGroup => AvInk.Friendly,
            StrMapTool.AssignGeneral => AvStyleHost.FuiColor("picked", AvTheme.Picked),
            _ => AvStyleHost.FuiColor("picked", AvTheme.Picked),
        };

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

    private static string ResolveHintText(StrMapTool armed, int selectedGroups)
    {
        switch (armed)
        {
            case StrMapTool.Attack:
                return "DRAG FROM A FRONT ONTO A HOSTILE OBJECTIVE · RMB OR ESC CANCELS";
            case StrMapTool.Defend:
                return "CLICK FRIENDLY ZONE TO GARRISON/FORTIFY · OR DRAG FALLBACK LINE · RMB/ESC CANCELS";
            case StrMapTool.AirPackage:
                return "CLICK A FRONT OR ZONE TO LAUNCH " + AirKindShort(CommandOverlayState.PendingAirPackageKind) + " · RMB OR ESC CANCELS";
            case StrMapTool.DeployGroup:
                return "CLICK A FRIENDLY BASE OR FACTORY TO DEPLOY " + GroupTemplateShort(CommandOverlayState.PendingGroupTemplate) + " · RMB/ESC CANCELS";
            case StrMapTool.AssignGeneral:
                return "CLICK A FRIENDLY FRONT, FACTORY OR CITY TO ASSIGN OFFICER · RMB OR ESC CANCELS";
            default:
                if (selectedGroups > 0)
                    return selectedGroups.ToString(CultureInfo.InvariantCulture) +
                           (selectedGroups == 1 ? " BATTLE GROUP SELECTED" : " BATTLE GROUPS SELECTED") +
                           " · RMB FRONT/ZONE TO ASSIGN · RMB OPEN MAP FOR MENU · ESC CLEARS";
                return string.Empty;
        }
    }

    private static string AirKindShort(WarAirPackageKind kind) => kind switch
    {
        WarAirPackageKind.CapSweep => "CAP SWEEP",
        WarAirPackageKind.CasStrike => "CAS STRIKE",
        WarAirPackageKind.Sead => "SEAD FLIGHT",
        WarAirPackageKind.EscortedStrike => "ESCORTED STRIKE",
        WarAirPackageKind.HeloAttack => "HELO ATTACK",
        WarAirPackageKind.HeloGunshipEscort => "HELO ESCORT",
        WarAirPackageKind.HeloAirAssault => "AIR ASSAULT",
        _ => "AIR PACKAGE",
    };

    private static string GroupTemplateShort(WarGroupTemplate tpl) => tpl switch
    {
        WarGroupTemplate.Armor => "ARMOR GROUP",
        WarGroupTemplate.Mechanized => "MECH GROUP",
        WarGroupTemplate.AirDefense => "SHORAD GROUP",
        WarGroupTemplate.FireSupport => "ARTILLERY GROUP",
        WarGroupTemplate.AssaultRecon => "RECON GROUP",
        WarGroupTemplate.Logistics => "LOGISTICS GROUP",
        _ => "BATTLE GROUP",
    };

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
