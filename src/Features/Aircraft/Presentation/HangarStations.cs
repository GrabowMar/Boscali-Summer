using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Presentation;

// Adaptive bottom hardpoint dock positioned directly above the horizontal sortie bar.
// Scales from 0 hidden -> 1 row (1-8) -> 2 compact rows (9-12) -> capped 2-row scrollable strip (13+ or narrow screens).
internal sealed class HangarStations
{
    private const float ToolWidth = 28f, ToolHeight = 28f, BarGap = 4f, MaxDockWidth = 1440f;

    private sealed class Tile : HangarCard
    {
        public WeaponSelector Station;
        private readonly TMP_Text caption, indexTag, name, count, glyph;
        private readonly Image picture, led;
        private bool filled, lastHasPicture, blocked, hasBound;
        private float width, height = HangarDockLayout.SingleRowTileHeight;
        private string rawCaption = "", rawName = "", lastCount = "";
        private WeaponMount lastMount;
        private WeaponSelector lastStation;

        protected override bool Grounded => true;

        public Tile(RectTransform parent) : base(parent, "Station")
        {
            led = AvLay.Solid(Rect, "Led", Color.clear);
            led.raycastTarget = false;
            caption = AvText.Make(Rect, "Caption", AvTextRole.ProseSmall);
            caption.raycastTarget = false;
            AvText.Fit(caption, false);
            indexTag = AvText.Make(Rect, "Index", AvTextRole.Micro, "01", TextAlignmentOptions.MidlineRight);
            indexTag.raycastTarget = false;
            AvText.Fit(indexTag, false);
            glyph = AvIcons.Make(Rect, AvIcon.Plus, 15f, Color.white);
            glyph.raycastTarget = false;
            picture = AvLay.Solid(Rect, "Weapon", Color.white);
            picture.preserveAspect = true;
            picture.raycastTarget = false;
            name = AvText.Make(Rect, "Name", AvTextRole.Head);
            name.raycastTarget = false;
            AvText.Fit(name, false);
            count = AvText.Make(Rect, "Count", AvTextRole.DataStrong, "", TextAlignmentOptions.MidlineRight);
            count.raycastTarget = false;
            AvText.Fit(count, false);
            Restyle();
        }

        public void Bind(WeaponSelector station, int index)
        {
            Station = station;
            WeaponMount mount = station.GetValue();
            bool isBlocked = !station.dropdown.interactable;
            string captionText = isBlocked ? station.hardpointSet.name : station.hardpointName.text;
            string countText = isBlocked || mount == null ? "" : HangarConsole.IsHold(mount) ? HangarConsole.LoadText(station) : HangarConsole.CountText(mount, station);
            if (hasBound && station == lastStation && mount == lastMount && isBlocked == blocked &&
                captionText == rawCaption && countText == lastCount)
                return;
            hasBound = true;
            lastStation = station;
            lastMount = mount;
            blocked = isBlocked;
            rawCaption = captionText ?? "";
            rawName = isBlocked ? MfdStrings.Hangar.StationBlocked : mount == null ? MfdStrings.Hangar.StationEmpty : HangarConsole.ShortName(mount);
            lastCount = countText ?? "";
            AvText.Set(indexTag, (index + 1).ToString("00"));
            AvText.Set(count, lastCount);
            Sprite icon = mount != null && mount.info != null ? mount.info.weaponIcon : null;
            HangarIcons.Show(picture, icon);
            bool hasPicture = icon != null;
            AvLay.Show(picture, hasPicture);
            AvIcons.Set(glyph, isBlocked ? AvIcon.Lock : mount == null ? AvIcon.Plus : HangarWeaponsPage.KindIcons[(int)HangarConsole.KindOf(mount)], 15f);
            AvLay.Show(glyph, !hasPicture);
            filled = mount != null;
            Available = !isBlocked;
            AvTip.Set(Rect, isBlocked ? MfdStrings.Hangar.StationBlockedTip
                : mount == null ? MfdStrings.Hangar.StationEmptyTip
                : MfdStrings.Hangar.StationFilledTip(HangarConsole.LongName(mount), lastCount));
            lastHasPicture = hasPicture;
            if (width > 0f) PlaceTexts();
            else
            {
                AvText.Set(caption, rawCaption);
                AvText.Set(name, rawName);
            }
            Restyle();
        }

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            width = slot.W;
            height = slot.H;
            PlaceTexts();
        }

        private void PlaceTexts()
        {
            bool compactRow = height <= 52f;
            float topY = compactRow ? 2f : 3f;
            float topH = compactRow ? 16f : 17f;
            float bodyY = compactRow ? 20f : 23f;
            float bodyH = Mathf.Max(18f, height - bodyY - (compactRow ? 4f : 5f));

            float right = lastCount.Length > 0 ? Mathf.Min(width * 0.42f, AvText.Width(count) + 12f) : 8f;
            float drawn = width < 175f ? 28f : 44f;
            AvLay.Place(led.rectTransform, 8f, topY + 6f, 5f, 5f);
            AvLay.Place(indexTag, width - 26f, topY, 18f, topH);
            float capW = Mathf.Max(20f, width - 46f);
            AvLay.Place(caption, 18f, topY, capW, topH);
            HangarCard.FitClip(caption, rawCaption, capW);

            AvLay.Place(picture.rectTransform, 8f, bodyY, drawn, bodyH);
            AvLay.Place(glyph, 8f, bodyY, 18f, bodyH);
            float left = lastHasPicture ? drawn + 13f : 30f;
            float nameW = Mathf.Max(20f, width - left - right);
            AvLay.Place(name, left, bodyY, nameW, bodyH);
            HangarCard.FitClip(name, rawName, nameW);
            AvLay.Place(count, width - right, bodyY, Mathf.Max(0f, right - 8f), bodyH);
        }

        protected override void Ink(Color ink, Color dim)
        {
            caption.color = dim;
            indexTag.color = Selected ? AvInk.Select : AvInk.Muted;
            led.color = blocked ? AvInk.State(AvState.Caution).WithAlpha(0.75f)
                : Selected ? AvInk.Select
                : filled ? AvInk.State(AvState.Ready)
                : AvInk.Hairline;
            name.color = filled ? ink : dim;
            count.color = ink;
            glyph.color = dim;
            picture.color = Selected ? AvInk.Select : ink;
        }
    }

    private readonly HangarScreen screen;
    private readonly HangarConsole model;
    private readonly RectTransform rect, tileHost;
    private readonly AvScrollView scrollView;
    private readonly AvFrame dockBar;
    private readonly TMP_Text dockIcon, dockLabel;
    private readonly Image dockRule;
    private readonly List<Tile> tiles = new();
    private readonly AvControl collapseBtn, undo, redo, strip;
    private float left, span, bottom, barLeft, barWidth, viewportH, labelMaxW;
    private HangarDockLayout layout;
    private int count, lastArmed = -1, lastTotal = -1;
    private bool collapsed, lastCanUndo, lastCanRedo, lastCarries, lastCollapsed, lastScrollable, hasDockSnap;
    private string rawDockLabel = "";
    private Tile pointed;

    internal float TopEdge => count <= 0 ? bottom + HangarScreen.Edge
        : collapsed ? bottom - ToolHeight
        : bottom - (ToolHeight + BarGap + viewportH);

    public HangarStations(HangarScreen screen, HangarConsole model, AvTicker ticker)
    {
        this.screen = screen;
        this.model = model;
        rect = AvLay.Child(screen.Root, "Stations");

        dockBar = AvFrame.Add(rect, "DockBar", default);
        dockBar.Radius = 0f;
        dockBar.Stroke = 1f;
        dockBar.Shade = 0.045f;
        dockBar.raycastTarget = true;

        collapseBtn = screen.Control(dockBar.rectTransform, new AvControl.Spec("", ToggleCollapsed, AvButtonStyle.Quiet, AvIcon.ChevronDown));
        collapseBtn.SetGlyphSize(13f);
        collapseBtn.Bracket = 0f;
        AvTip.Set(collapseBtn.Rect, MfdStrings.Hangar.HardpointsCollapseTip);

        dockIcon = AvIcons.Make(dockBar.rectTransform, AvIcon.Crosshair, 13f, Color.white);
        dockIcon.raycastTarget = false;
        dockLabel = AvText.Make(dockBar.rectTransform, "DockLabel", AvTextRole.Micro, "", TextAlignmentOptions.MidlineLeft);
        dockLabel.raycastTarget = false;
        AvText.Fit(dockLabel, false);
        dockRule = AvLay.Solid(dockBar.rectTransform, "DockRule", Color.clear);
        dockRule.raycastTarget = false;

        undo = screen.Control(rect, new AvControl.Spec("", () => model.Act(model.Undo), AvButtonStyle.Default, AvIcon.ArrowBackUp));
        redo = screen.Control(rect, new AvControl.Spec("", () => model.Act(model.Redo), AvButtonStyle.Default, AvIcon.ArrowBackUp));
        redo.Glyph.rectTransform.localScale = new Vector3(-1f, 1f, 1f);
        strip = screen.Control(rect, new AvControl.Spec(MfdStrings.Hangar.EmptyAll, () => model.Act(model.StripAll), AvButtonStyle.Default, AvIcon.Eraser));
        strip.SingleLine();
        strip.SetLabelRole(AvTextRole.Micro);
        AvTip.Set(undo.Rect, MfdStrings.Hangar.UndoTip);
        AvTip.Set(redo.Rect, MfdStrings.Hangar.RedoTip);
        AvTip.Set(strip.Rect, MfdStrings.Hangar.EmptyAllTip);

        tileHost = AvLay.Child(rect, "TileHost");
        scrollView = new AvScrollView(tileHost, true);

        ticker.Register(new AvRestyleHook(Restyle));
        Restyle();
    }

    private void ToggleCollapsed()
    {
        collapsed = !collapsed;
        AvIcons.Set(collapseBtn.Glyph, collapsed ? AvIcon.ChevronUp : AvIcon.ChevronDown, 13f);
        AvTip.Set(collapseBtn.Rect, collapsed ? MfdStrings.Hangar.HardpointsExpandTip : MfdStrings.Hangar.HardpointsCollapseTip);
        Arrange();
        UpdateDockLabel();
    }

    private void Restyle()
    {
        AvStyle c = AvStyleHost.FuiStyle("console");
        float a = Mathf.Clamp(AvConsoleLook.Opacity * 0.94f, 0.38f, 0.97f);
        Color back = AvStyleHost.Resolve(c.Background, AvTheme.SurfaceInert).WithAlpha(a);
        Color edge = AvStyleHost.Resolve(c.Border, AvTheme.Hairline).WithAlpha(0.75f);
        dockBar.Paint(back, edge);
        dockBar.SetLeftBar(2f, AvInk.Select);
        dockBar.SetTopSpecular(AvInk.Ink.WithAlpha(0.08f));
        dockIcon.color = AvInk.Select;
        dockLabel.color = AvInk.Dim;
        dockRule.color = AvInk.Hairline.WithAlpha(0.55f);
        collapseBtn.Restyle();
        scrollView.Restyle();
        foreach (Tile tile in tiles) tile.Restyle();
    }

    public void Place(float deckLeft, float deckRight, float bottomEdge)
    {
        left = deckLeft;
        span = Mathf.Max(0f, deckRight - deckLeft);
        bottom = bottomEdge;
        barWidth = Mathf.Min(span, MaxDockWidth);
        barLeft = left + Mathf.Max(0f, (span - barWidth) * 0.5f);
        Arrange();
    }

    private void Arrange()
    {
        bool visible = count > 0 && barWidth >= 140f;
        rect.gameObject.SetActive(visible);
        if (!visible) { viewportH = 0f; return; }

        layout = new HangarDockLayout(count, barWidth);
        if (layout.VisibleRows <= 0) { rect.gameObject.SetActive(false); viewportH = 0f; return; }

        viewportH = layout.VisibleRows * (layout.TileHeight + HangarDockLayout.Gap) - HangarDockLayout.Gap;
        float contentH = layout.TotalRows * (layout.TileHeight + HangarDockLayout.Gap) - HangarDockLayout.Gap;
        float totalH = collapsed ? ToolHeight : ToolHeight + BarGap + viewportH;
        float topY = bottom - totalH;
        float offsetX = Mathf.Max(0f, (barWidth - layout.BarWidth) * 0.5f);

        AvLay.Place(rect, barLeft, topY, barWidth, totalH);
        AvLay.Place(dockBar.rectTransform, offsetX, 0f, layout.BarWidth, ToolHeight);
        AvLay.Place(collapseBtn.Rect, 2f, 2f, 24f, ToolHeight - 4f);

        float stripW = Mathf.Clamp(strip.PreferredWidth + 14f, 96f, Mathf.Max(96f, layout.BarWidth - 2f * (ToolWidth + 4f) - 44f));
        float toolsW = stripW + 2f * (ToolWidth + 4f) + 6f;
        float toolsLeft = offsetX + Mathf.Max(28f, layout.BarWidth - toolsW);
        float labelStart = 48f;
        labelMaxW = Mathf.Max(0f, (toolsLeft - offsetX) - labelStart - 10f);
        bool showDockLabel = labelMaxW >= 72f;
        AvLay.Show(dockIcon, showDockLabel);
        AvLay.Show(dockLabel, showDockLabel);
        AvLay.Show(dockRule, showDockLabel);
        if (showDockLabel)
        {
            AvLay.Place(dockIcon, 30f, 7.5f, 13f, 13f);
            AvLay.Place(dockLabel, labelStart, 0f, labelMaxW, ToolHeight);
            AvLay.Place(dockRule.rectTransform, toolsLeft - offsetX - 5f, 6f, 1f, ToolHeight - 12f);
            if (rawDockLabel.Length > 0) HangarCard.FitClip(dockLabel, rawDockLabel, labelMaxW);
        }
        AvLay.Place(undo.Rect, toolsLeft + 2f, 2f, ToolWidth, ToolHeight - 4f);
        AvLay.Place(redo.Rect, toolsLeft + 2f + ToolWidth + 4f, 2f, ToolWidth, ToolHeight - 4f);
        AvLay.Place(strip.Rect, toolsLeft + 2f + 2f * (ToolWidth + 4f), 2f, stripW, ToolHeight - 4f);

        tileHost.gameObject.SetActive(!collapsed);
        if (collapsed) return;

        AvLay.Place(tileHost, offsetX, ToolHeight + BarGap, layout.BarWidth, viewportH);
        scrollView.Place(layout.BarWidth, viewportH);
        scrollView.Scroll.vertical = layout.Scrollable;
        scrollView.Scroll.verticalScrollbar = layout.Scrollable ? scrollView.Bar : null;
        scrollView.Bar.gameObject.SetActive(layout.Scrollable);
        if (!layout.Scrollable)
        {
            scrollView.Scroll.StopMovement();
            scrollView.Content.anchoredPosition = Vector2.zero;
        }
        AvLay.Place(scrollView.Content, 0f, 0f, layout.ContentWidth, Mathf.Max(viewportH, contentH));

        for (int i = 0; i < count; i++)
        {
            int col = i % layout.Columns;
            int row = i / layout.Columns;
            tiles[i].Place(new AvSlot(
                col * (layout.TileWidth + HangarDockLayout.Gap),
                row * (layout.TileHeight + HangarDockLayout.Gap),
                layout.TileWidth,
                layout.TileHeight));
        }
    }

    private void UpdateDockLabel()
    {
        rawDockLabel = collapsed ? MfdStrings.Hangar.HardpointsCollapsed(Mathf.Max(0, lastArmed), Mathf.Max(0, lastTotal))
            : layout.Scrollable ? MfdStrings.Hangar.HardpointsScrollable(Mathf.Max(0, lastArmed), Mathf.Max(0, lastTotal))
            : MfdStrings.Hangar.HardpointsArmed(Mathf.Max(0, lastArmed), Mathf.Max(0, lastTotal));
        if (labelMaxW >= 72f) HangarCard.FitClip(dockLabel, rawDockLabel, labelMaxW);
        else AvText.Set(dockLabel, rawDockLabel);
    }

    public void Refresh()
    {
        int next = 0, armed = 0;
        bool stationsOpen = screen.IsOpen("weapons");
        WeaponSelector chosen = model.Station;
        foreach (WeaponSelector station in model.Stations())
        {
            if (next == tiles.Count) tiles.Add(Make());
            Tile tile = tiles[next];
            tile.Bind(station, next);
            if (station.GetValue() != null && station.dropdown.interactable) armed++;
            bool isSelected = stationsOpen && station == chosen;
            tile.Selected = isSelected;
            tile.SetShown(true);
            next++;
        }
        for (int i = next; i < tiles.Count; i++) tiles[i].SetShown(false);
        if (count != next)
        {
            count = next;
            pointed = null;
            Arrange();
        }
        if (!hasDockSnap || armed != lastArmed || next != lastTotal || collapsed != lastCollapsed || layout.Scrollable != lastScrollable)
        {
            lastArmed = armed;
            lastTotal = next;
            lastCollapsed = collapsed;
            lastScrollable = layout.Scrollable;
            UpdateDockLabel();
        }
        bool canUndo = model.CanUndo, canRedo = model.CanRedo, carries = model.CarriesStores;
        if (!hasDockSnap || canUndo != lastCanUndo) { lastCanUndo = canUndo; undo.Interactable = canUndo; }
        if (!hasDockSnap || canRedo != lastCanRedo) { lastCanRedo = canRedo; redo.Interactable = canRedo; }
        if (!hasDockSnap || carries != lastCarries) { lastCarries = carries; strip.Interactable = carries; }
        hasDockSnap = true;
    }

    internal void StepStation(int delta)
    {
        if (count <= 0 || delta == 0) return;
        WeaponSelector current = model.Station;
        int idx = -1;
        for (int i = 0; i < count; i++)
            if (tiles[i].Station == current) { idx = i; break; }
        int dir = delta > 0 ? 1 : -1;
        for (int step = 1; step <= count; step++)
        {
            int next = (idx + dir * step + count * 4) % count;
            if (tiles[next].Station == null || !tiles[next].Available) continue;
            model.Station = tiles[next].Station;
            if (layout.Scrollable && !collapsed && scrollView.Scroll is AvSmoothScroll smooth)
                smooth.ScrollToRect(tiles[next].Rect, 6f);
            if (screen.IsOpen("weapons")) screen.Refresh();
            else screen.Open("weapons");
            return;
        }
    }

    private Tile Make()
    {
        var tile = new Tile(scrollView.Content);
        tile.Clicked = () =>
        {
            model.Station = tile.Station;
            if (layout.Scrollable && !collapsed && scrollView.Scroll is AvSmoothScroll smooth)
                smooth.ScrollToRect(tile.Rect, 6f);
            if (screen.IsOpen("weapons")) screen.Refresh();
            else screen.Open("weapons");
        };
        tile.RightClicked = () =>
        {
            if (tile.Station != null && tile.Available && tile.Station.GetValue() != null)
                model.Act(() => model.ClearStation(tile.Station));
        };
        tile.Pointed = on =>
        {
            if (on) pointed = tile;
            else if (pointed == tile) pointed = null;
        };
        return tile;
    }

    private Tile MarkedTile
    {
        get
        {
            if (pointed != null) return pointed;
            for (int i = 0; i < count; i++) if (tiles[i].Selected) return tiles[i];
            return null;
        }
    }

    internal WeaponSelector Marked => MarkedTile?.Station;

    internal Vector2 MarkedTop
    {
        get
        {
            if (collapsed || count <= 0 || !rect.gameObject.activeSelf) return default;
            Tile tile = MarkedTile;
            if (tile == null) return default;
            Vector3 world = tile.Rect.TransformPoint(new Vector3(tile.Rect.rect.center.x, tile.Rect.rect.yMax, 0f));
            Vector3 local = screen.Root.InverseTransformPoint(world);
            float x = Mathf.Clamp(local.x, barLeft, barLeft + layout.BarWidth);
            return new Vector2(x, HangarScreen.Height - TopEdge);
        }
    }
}
