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
    private const float TileHeight = 58f, ToolWidth = 32f, ToolHeight = 28f;

    private sealed class Tile : HangarCard
    {
        public WeaponSelector Station;
        private readonly TMP_Text caption, name, count, glyph;
        private readonly Image picture;
        private bool filled, lastHasPicture;
        private float width;
        private string lastCount = "";

        protected override bool Grounded => true;

        public Tile(RectTransform parent) : base(parent, "Station")
        {
            caption = AvText.Make(Rect, "Caption", AvTextRole.ProseSmall);
            AvText.Fit(caption, false);
            glyph = AvIcons.Make(Rect, AvIcon.Plus, 16f, Color.white);
            picture = AvLay.Solid(Rect, "Weapon", Color.white);
            picture.preserveAspect = true;
            name = AvText.Make(Rect, "Name", AvTextRole.Head);
            AvText.Fit(name, false);
            name.overflowMode = TextOverflowModes.Ellipsis;
            count = AvText.Make(Rect, "Count", AvTextRole.DataStrong, "", TextAlignmentOptions.MidlineRight);
            Restyle();
        }

        public void Bind(WeaponSelector station)
        {
            Station = station;
            WeaponMount mount = station.GetValue();
            bool blocked = !station.dropdown.interactable;
            // The native row writes a dash over the name of a blocked station.
            AvText.Set(caption, blocked ? station.hardpointSet.name : station.hardpointName.text);
            string labelText = blocked ? MfdStrings.Hangar.StationBlocked : mount == null ? MfdStrings.Hangar.StationEmpty : HangarConsole.ShortName(mount);
            string countText = blocked || mount == null ? "" : HangarConsole.IsHold(mount) ? HangarConsole.LoadText(station) : HangarConsole.CountText(mount, station);
            AvText.Set(name, labelText);
            AvText.Set(count, countText);
            Sprite icon = mount != null && mount.info != null ? mount.info.weaponIcon : null;
            HangarIcons.Show(picture, icon);
            bool hasPicture = icon != null;
            AvLay.Show(picture, hasPicture);
            AvIcons.Set(glyph, blocked ? AvIcon.Lock : mount == null ? AvIcon.Plus : HangarWeaponsPage.KindIcons[(int)HangarConsole.KindOf(mount)], 16f);
            AvLay.Show(glyph, !hasPicture);
            filled = mount != null;
            Available = !blocked;
            AvTip.Set(Rect, blocked ? MfdStrings.Hangar.StationBlockedTip
                : mount == null ? MfdStrings.Hangar.StationEmptyTip
                : MfdStrings.Hangar.StationFilledTip(HangarConsole.LongName(mount), countText));
            if (width > 0f && (countText != lastCount || hasPicture != lastHasPicture))
            {
                lastCount = countText;
                lastHasPicture = hasPicture;
                PlaceTexts();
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
            AvLay.Place(caption, 10f, 4f, Mathf.Max(20f, width - 20f), 18f);
            AvLay.Place(picture.rectTransform, 10f, 25f, drawn, 26f);
            AvLay.Place(glyph, 10f, 25f, 20f, 26f);
            float left = picture.gameObject.activeSelf ? drawn + 16f : 34f;
            AvLay.Place(name, left, 23f, Mathf.Max(20f, width - left - right), 30f);
            AvLay.Place(count, width - right, 23f, Mathf.Max(0f, right - 10f), 30f);
        }

        protected override void Ink(Color ink, Color dim)
        {
            caption.color = dim;
            name.color = filled ? ink : dim;
            count.color = ink;
            glyph.color = dim;
            picture.color = Selected ? AvInk.Select : ink;
        }
    }

    private readonly HangarScreen screen;
    private readonly HangarConsole model;
    private readonly RectTransform rect;
    private readonly Image tools;
    private readonly List<Tile> tiles = new();
    private readonly AvControl undo, redo, strip;
    private float left, span;
    private HangarTiles grid;
    private int count;
    private Tile pointed;

    // Distance from the top of the screen to the top of the tiles.
    internal float TopEdge => HangarScreen.Bottom - grid.Rows * (TileHeight + HangarTiles.Gap) + HangarTiles.Gap - ToolHeight - 6f;

    public HangarStations(HangarScreen screen, HangarConsole model, AvTicker ticker)
    {
        this.screen = screen;
        this.model = model;
        rect = AvLay.Child(screen.Root, "Stations");
        tools = AvLay.Solid(rect, "Tools", Color.clear);
        undo = screen.Control(rect, new AvControl.Spec("", () => model.Act(model.Undo), AvButtonStyle.Quiet, AvIcon.ArrowBackUp));
        redo = screen.Control(rect, new AvControl.Spec("", () => model.Act(model.Redo), AvButtonStyle.Quiet, AvIcon.ArrowBackUp));
        redo.Glyph.rectTransform.localScale = new Vector3(-1f, 1f, 1f);
        strip = screen.Control(rect, new AvControl.Spec(MfdStrings.Hangar.EmptyAll, () => model.Act(model.StripAll), AvButtonStyle.Quiet, AvIcon.Eraser));
        AvTip.Set(undo.Rect, MfdStrings.Hangar.UndoTip);
        AvTip.Set(redo.Rect, MfdStrings.Hangar.RedoTip);
        AvTip.Set(strip.Rect, MfdStrings.Hangar.EmptyAllTip);
        ticker.Register(new AvRestyleHook(Restyle));
        Restyle();
    }

    private void Restyle()
    {
        tools.color = AvInk.Ground.WithAlpha(.86f);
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
        // Rows fill up from the bottom left, so a short last row does not leave a hole in the middle.
        for (int i = 0; i < count; i++)
            tiles[i].Place(new AvSlot(i % grid.Columns * (grid.Width + HangarTiles.Gap), top + i / grid.Columns * (TileHeight + HangarTiles.Gap),
                grid.Width, TileHeight));
        float right = grid.Columns * (grid.Width + HangarTiles.Gap) - HangarTiles.Gap;
        float stripW = Mathf.Clamp(strip.PreferredWidth + 14f, 112f, Mathf.Max(112f, span - 2f * (ToolWidth + 4f) - 8f));
        float toolsW = stripW + 2f * (ToolWidth + 4f) + 6f;
        float toolsLeft = Mathf.Max(0f, right - toolsW);
        AvLay.Place(tools.rectTransform, toolsLeft, 0f, toolsW, ToolHeight);
        AvLay.Place(undo.Rect, toolsLeft + 3f, 0f, ToolWidth, ToolHeight);
        AvLay.Place(redo.Rect, toolsLeft + 3f + ToolWidth + 4f, 0f, ToolWidth, ToolHeight);
        AvLay.Place(strip.Rect, toolsLeft + 3f + 2f * (ToolWidth + 4f), 0f, stripW, ToolHeight);
    }

    public void Refresh()
    {
        int next = 0;
        bool stationsOpen = screen.IsOpen("weapons");
        WeaponSelector chosen = model.Station;
        foreach (WeaponSelector station in model.Stations())
        {
            if (next == tiles.Count) tiles.Add(Make());
            Tile tile = tiles[next++];
            tile.Bind(station);
            tile.Selected = stationsOpen && station == chosen;
            tile.SetShown(true);
        }
        for (int i = next; i < tiles.Count; i++) tiles[i].SetShown(false);
        if (count != next) { count = next; pointed = null; Arrange(); }
        undo.Interactable = model.CanUndo;
        redo.Interactable = model.CanRedo;
        strip.Interactable = model.CarriesStores;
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

    // The top of its tile, from the bottom left corner of the screen.
    internal Vector2 MarkedTop
    {
        get
        {
            Tile tile = MarkedTile;
            if (tile == null) return default;
            Vector2 at = tile.Rect.anchoredPosition;
            return new Vector2(left + at.x + tile.Rect.sizeDelta.x * .5f, HangarScreen.Height - TopEdge + at.y);
        }
    }
}
