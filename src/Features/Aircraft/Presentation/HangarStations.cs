using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Presentation;

// The weapon stations along the bottom, where the game has them. One tile for every station the native row shows,
// in its order, so stations another mod adds, hides or renames turn up here by themselves.
internal sealed class HangarStations
{
    private const float TileHeight = 58f, ToolWidth = 30f, ToolHeight = 28f;

    private sealed class Tile : HangarCard
    {
        public WeaponSelector Station;
        private readonly TMP_Text caption, indexTag, name, count, glyph;
        private readonly Image picture, led;
        private bool filled, lastHasPicture, blocked, hasBound;
        private float width;
        private string lastCount = "", lastCaption = "";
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
            glyph = AvIcons.Make(Rect, AvIcon.Plus, 16f, Color.white);
            glyph.raycastTarget = false;
            picture = AvLay.Solid(Rect, "Weapon", Color.white);
            picture.preserveAspect = true;
            picture.raycastTarget = false;
            name = AvText.Make(Rect, "Name", AvTextRole.Head);
            name.raycastTarget = false;
            AvText.Fit(name, false);
            name.overflowMode = TextOverflowModes.Ellipsis;
            count = AvText.Make(Rect, "Count", AvTextRole.DataStrong, "", TextAlignmentOptions.MidlineRight);
            count.raycastTarget = false;
            Restyle();
        }

        public void Bind(WeaponSelector station, int index)
        {
            Station = station;
            WeaponMount mount = station.GetValue();
            bool isBlocked = !station.dropdown.interactable;
            // The native row writes a dash over the name of a blocked station.
            string captionText = isBlocked ? station.hardpointSet.name : station.hardpointName.text;
            string countText = isBlocked || mount == null ? "" : HangarConsole.IsHold(mount) ? HangarConsole.LoadText(station) : HangarConsole.CountText(mount, station);
            if (hasBound && station == lastStation && mount == lastMount && isBlocked == blocked &&
                captionText == lastCaption && countText == lastCount)
                return;
            hasBound = true;
            lastStation = station;
            lastMount = mount;
            blocked = isBlocked;
            lastCaption = captionText;
            AvText.Set(indexTag, (index + 1).ToString("00"));
            AvText.Set(caption, captionText);
            string labelText = isBlocked ? MfdStrings.Hangar.StationBlocked : mount == null ? MfdStrings.Hangar.StationEmpty : HangarConsole.ShortName(mount);
            AvText.Set(name, labelText);
            AvText.Set(count, countText);
            Sprite icon = mount != null && mount.info != null ? mount.info.weaponIcon : null;
            HangarIcons.Show(picture, icon);
            bool hasPicture = icon != null;
            AvLay.Show(picture, hasPicture);
            AvIcons.Set(glyph, isBlocked ? AvIcon.Lock : mount == null ? AvIcon.Plus : HangarWeaponsPage.KindIcons[(int)HangarConsole.KindOf(mount)], 16f);
            AvLay.Show(glyph, !hasPicture);
            filled = mount != null;
            Available = !isBlocked;
            AvTip.Set(Rect, isBlocked ? MfdStrings.Hangar.StationBlockedTip
                : mount == null ? MfdStrings.Hangar.StationEmptyTip
                : MfdStrings.Hangar.StationFilledTip(HangarConsole.LongName(mount), countText));
            if (width > 0f && (countText != lastCount || hasPicture != lastHasPicture))
            {
                lastCount = countText;
                lastHasPicture = hasPicture;
                PlaceTexts();
            }
            else
            {
                lastCount = countText;
                lastHasPicture = hasPicture;
            }
            Restyle();
        }

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            width = slot.W;
            PlaceTexts();
        }

        private void PlaceTexts()
        {
            float right = count.text.Length > 0 ? Mathf.Min(width * 0.42f, AvText.Width(count) + 14f) : 10f;
            // On a narrow tile the name needs the room more than the picture does.
            float drawn = width < 190f ? 32f : 46f;
            AvLay.Place(led.rectTransform, 10f, 10f, 5f, 5f);
            AvLay.Place(indexTag, width - 28f, 4f, 20f, 16f);
            AvLay.Place(caption, 20f, 4f, Mathf.Max(20f, width - 50f), 18f);
            AvLay.Place(picture.rectTransform, 10f, 25f, drawn, 26f);
            AvLay.Place(glyph, 10f, 25f, 20f, 26f);
            float left = picture.gameObject.activeSelf ? drawn + 16f : 34f;
            AvLay.Place(name, left, 23f, Mathf.Max(20f, width - left - right), 30f);
            AvLay.Place(count, width - right, 23f, Mathf.Max(0f, right - 10f), 30f);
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
    private readonly RectTransform rect;
    private readonly AvFrame dockBar;
    private readonly TMP_Text dockIcon, dockLabel;
    private readonly Image dockRule;
    private readonly List<Tile> tiles = new();
    private readonly AvControl undo, redo, strip;
    private float left, span;
    private HangarTiles grid;
    private int count, lastArmed = -1, lastTotal = -1;
    private bool lastCanUndo, lastCanRedo, lastCarries, hasDockSnap;
    private Tile pointed;

    // Distance from the top of the screen to the top of the tiles.
    internal float TopEdge => HangarScreen.Bottom - grid.Rows * (TileHeight + HangarTiles.Gap) + HangarTiles.Gap - ToolHeight - 6f;

    public HangarStations(HangarScreen screen, HangarConsole model, AvTicker ticker)
    {
        this.screen = screen;
        this.model = model;
        rect = AvLay.Child(screen.Root, "Stations");
        dockBar = AvFrame.Add(rect, "DockBar", default);
        dockBar.Radius = 2f;
        dockBar.Stroke = 1f;
        dockBar.Shade = 0.05f;
        dockBar.raycastTarget = false;
        dockIcon = AvIcons.Make(dockBar.rectTransform, AvIcon.Crosshair, 14f, Color.white);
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
        AvTip.Set(undo.Rect, MfdStrings.Hangar.UndoTip);
        AvTip.Set(redo.Rect, MfdStrings.Hangar.RedoTip);
        AvTip.Set(strip.Rect, MfdStrings.Hangar.EmptyAllTip);
        ticker.Register(new AvRestyleHook(Restyle));
        Restyle();
    }

    private void Restyle()
    {
        dockBar.Paint(AvInk.Ground.WithAlpha(.90f), AvInk.Hairline.WithAlpha(.72f));
        dockBar.SetLeftBar(2f, AvInk.Select);
        dockBar.SetTopSpecular(AvInk.Ink.WithAlpha(.07f));
        dockIcon.color = AvInk.Select;
        dockLabel.color = AvInk.Dim;
        dockRule.color = AvInk.Hairline.WithAlpha(.55f);
        foreach (Tile tile in tiles) tile.Restyle();
    }

    public void Place(float from, float to)
    {
        left = from;
        span = to - from;
        bool visible = span >= 140f;
        rect.gameObject.SetActive(visible);
        if (!visible) return;
        Arrange();
    }

    private void Arrange()
    {
        grid = new HangarTiles(Mathf.Max(1, count), span);
        float height = HangarScreen.Bottom - TopEdge, top = height - grid.Rows * (TileHeight + HangarTiles.Gap) + HangarTiles.Gap;
        AvLay.Place(rect, left, TopEdge, span, height);
        // Horizontally center the dock when fewer tiles exist than fill the span.
        float barW = Mathf.Max(140f, grid.Columns * (grid.Width + HangarTiles.Gap) - HangarTiles.Gap);
        float offsetX = Mathf.Max(0f, (span - barW) * 0.5f);
        for (int i = 0; i < count; i++)
            tiles[i].Place(new AvSlot(offsetX + i % grid.Columns * (grid.Width + HangarTiles.Gap), top + i / grid.Columns * (TileHeight + HangarTiles.Gap),
                grid.Width, TileHeight));
        float stripW = Mathf.Clamp(strip.PreferredWidth + 14f, 108f, Mathf.Max(108f, barW - 2f * (ToolWidth + 4f) - 12f));
        float toolsW = stripW + 2f * (ToolWidth + 4f) + 6f;
        float toolsLeft = offsetX + Mathf.Max(0f, barW - toolsW);
        AvLay.Place(dockBar.rectTransform, offsetX, 0f, barW, ToolHeight);
        bool showDockLabel = toolsLeft - offsetX >= 110f;
        AvLay.Show(dockIcon, showDockLabel);
        AvLay.Show(dockLabel, showDockLabel);
        AvLay.Show(dockRule, showDockLabel);
        if (showDockLabel)
        {
            AvLay.Place(dockIcon, 10f, 7f, 14f, 14f);
            AvLay.Place(dockLabel, 28f, 0f, Mathf.Max(20f, toolsLeft - offsetX - 38f), ToolHeight);
            AvLay.Place(dockRule.rectTransform, toolsLeft - offsetX - 5f, 6f, 1f, ToolHeight - 12f);
        }
        AvLay.Place(undo.Rect, toolsLeft + 2f, 2f, ToolWidth, ToolHeight - 4f);
        AvLay.Place(redo.Rect, toolsLeft + 2f + ToolWidth + 4f, 2f, ToolWidth, ToolHeight - 4f);
        AvLay.Place(strip.Rect, toolsLeft + 2f + 2f * (ToolWidth + 4f), 2f, stripW, ToolHeight - 4f);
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
            tile.Selected = stationsOpen && station == chosen;
            tile.SetShown(true);
            next++;
        }
        for (int i = next; i < tiles.Count; i++) tiles[i].SetShown(false);
        if (count != next) { count = next; pointed = null; Arrange(); }
        if (!hasDockSnap || armed != lastArmed || next != lastTotal)
        {
            lastArmed = armed;
            lastTotal = next;
            AvText.Set(dockLabel, MfdStrings.Hangar.HardpointsArmed(armed, next));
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
            if (screen.IsOpen("weapons")) screen.Refresh();
            else screen.Open("weapons");
            return;
        }
    }

    private Tile Make()
    {
        var tile = new Tile(rect);
        tile.Clicked = () =>
        {
            model.Station = tile.Station;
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

    // The station whose pylons are lit up on the aircraft.
    internal WeaponSelector Marked => MarkedTile?.Station;

    // The top edge of the dock bar directly above the marked tile, from the bottom left corner of the screen.
    internal Vector2 MarkedTop
    {
        get
        {
            Tile tile = MarkedTile;
            if (tile == null) return default;
            Vector2 at = tile.Rect.anchoredPosition;
            return new Vector2(left + at.x + tile.Rect.sizeDelta.x * .5f, HangarScreen.Height - TopEdge);
        }
    }
}
