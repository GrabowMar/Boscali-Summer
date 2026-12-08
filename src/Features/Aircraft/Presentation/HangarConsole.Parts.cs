using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Airframes.Presentation;

// The two native-screen pieces the console layout copies: the airframe tile grid and the row of hardpoint dropdowns
// (whose cells also lay out the TUNING parts).
internal sealed partial class HangarConsole
{
    // Silhouette, code, airframes you own (R: reserved) and the faction's stock, tinted by state like the native tiles
    // (ready: yours and here, caution: yours elsewhere, info: here to buy, muted: neither).
    private sealed class AirframeTiles : AvPart
    {
        private const float TileW = 66f, TileH = 58f;

        private sealed class Tile
        {
            public RectTransform Rect;
            public AvFrame Frame;
            public Image Icon;
            public TMP_Text Code, Owned, Stock;
            public AvHelpTip Tip;
            public AvState State = AvState.Inert;
            public bool Hover;
        }

        private readonly List<Tile> tiles = new List<Tile>(24);
        private readonly Action<int> pick;
        private int count, selected = -1;

        public AirframeTiles(RectTransform parent, Action<int> pick)
        {
            Rect = AvLay.Child(parent, "AirframeTiles");
            this.pick = pick;
        }

        public void SetCount(int n)
        {
            while (tiles.Count < n) tiles.Add(MakeTile(tiles.Count));
            if (n == count) return;
            count = n;
            for (int i = 0; i < tiles.Count; i++) tiles[i].Rect.gameObject.SetActive(i < n);
            Changed();
        }

        public int Selected
        {
            set
            {
                if (selected == value) return;
                selected = value;
                Restyle();
            }
        }

        public void Bind(int i, Sprite icon, string code, string owned, string stock, AvState state, string help)
        {
            Tile t = tiles[i];
            if (t.Icon.sprite != icon) t.Icon.sprite = icon;
            t.Icon.enabled = icon != null;
            AvText.Set(t.Code, code);
            AvText.Set(t.Owned, owned);
            AvText.Set(t.Stock, stock);
            if (t.Tip == null) t.Tip = AvHelpTip.Attach(t.Frame.gameObject, help, t.Code);
            else if (t.Tip.Text != help) t.Tip.Text = help;
            if (t.State == state) return;
            t.State = state;
            Paint(t, i == selected);
        }

        private Tile MakeTile(int index)
        {
            var t = new Tile { Rect = AvLay.Child(Rect, "Tile" + index) };
            t.Frame = AvFrame.Add(t.Rect, "Frame", AvChamfer.Diagonal(4f));
            AvLay.Fill(t.Frame.rectTransform);
            t.Frame.raycastTarget = true;
            var go = new GameObject("Icon", typeof(RectTransform), typeof(CanvasRenderer));
            go.transform.SetParent(t.Rect, false);
            t.Icon = go.AddComponent<Image>();
            t.Icon.preserveAspect = true;
            t.Icon.raycastTarget = false;
            t.Owned = AvText.Make(t.Rect, "Owned", AvTextRole.DataSmall, "", TextAlignmentOptions.TopLeft);
            t.Stock = AvText.Make(t.Rect, "Stock", AvTextRole.DataSmall, "", TextAlignmentOptions.TopRight);
            t.Code = AvText.Make(t.Rect, "Code", AvTextRole.Micro, "", TextAlignmentOptions.Center);
            AvText.Fit(t.Owned, false);
            AvText.Fit(t.Stock, false);
            AvText.Fit(t.Code, false);
            AvLay.Place(t.Owned.rectTransform, 5f, 3f, TileW * .5f - 5f, 14f);
            AvLay.Place(t.Stock.rectTransform, TileW * .5f, 3f, TileW * .5f - 5f, 14f);
            AvLay.Place(t.Icon.rectTransform, 14f, 13f, TileW - 28f, 26f);
            AvLay.Place(t.Code.rectTransform, 2f, TileH - 18f, TileW - 4f, 15f);
            AvHit hit = AvHit.On(t.Frame);
            hit.Hover = h => { t.Hover = h; Paint(t, index == selected); };
            hit.Click = e => { if (e == null || e.button == PointerEventData.InputButton.Left) pick(index); };
            Paint(t, false);
            return t;
        }

        private static int Columns(float width) =>
            Mathf.Max(1, Mathf.FloorToInt((width + AvGridTokens.Gap) / (TileW + AvGridTokens.Gap)));

        public override float Measure(float width)
        {
            if (count == 0) return 0f;
            int columns = Columns(width), rows = (count + columns - 1) / columns;
            return rows * TileH + (rows - 1) * AvGridTokens.Gap;
        }

        public override void Place(AvSlot s)
        {
            base.Place(s);
            int columns = Columns(s.W);
            // Centred like the native grid, so a short last row still sits under the first.
            float used = Mathf.Min(count, columns) * (TileW + AvGridTokens.Gap) - AvGridTokens.Gap, left = (s.W - used) * .5f;
            for (int i = 0; i < count; i++)
                AvLay.Place(tiles[i].Rect, left + i % columns * (TileW + AvGridTokens.Gap),
                    i / columns * (TileH + AvGridTokens.Gap), TileW, TileH);
        }

        public override void Restyle()
        {
            for (int i = 0; i < tiles.Count; i++) Paint(tiles[i], i == selected);
        }

        private static void Paint(Tile t, bool on)
        {
            AvStyle c = AvStyleHost.FuiStyle("cell", on ? "on" : t.Hover ? "hover" : null);
            t.Frame.Paint(AvStyleHost.Resolve(c.Background, AvTheme.SurfaceInert), AvStyleHost.Resolve(c.Border, AvTheme.Hairline));
            Color ink = t.State == AvState.Inert ? AvInk.Muted : AvInk.State(t.State);
            t.Icon.color = ink;
            t.Owned.color = ink;
            t.Stock.color = AvInk.Muted;
            t.Code.color = on ? AvInk.Ink : t.State == AvState.Inert ? AvInk.Muted : AvInk.Dim;
        }
    }

    // A row of clickable cells, wrapping when narrow: a key over a value, a state rail, and for dropdowns a chevron.
    // STORES: one per station the game shows (livery first), a click opens the store list above it as the native
    // dropdowns do. TUNING: one per part, on when fitted.
    private sealed class CellStrip : AvPart
    {
        private const float CellH = 48f;

        private sealed class Cell
        {
            public RectTransform Rect;
            public AvFrame Frame;
            public Image Rail;
            public TMP_Text Key, Value, Chevron;
            public AvHit Hit;
            public AvHelpTip Tip;
            public AvState State = AvState.Inert;
            public bool Hover, Enabled = true, On;
        }

        private readonly List<Cell> cells = new List<Cell>(12);
        private readonly Action<int> open;
        private readonly bool chevrons;
        private readonly float minCellW;
        private int count, focus = -1;

        public CellStrip(RectTransform parent, string name, Action<int> open, bool chevrons, float minCellW)
        {
            Rect = AvLay.Child(parent, name);
            this.open = open;
            this.chevrons = chevrons;
            this.minCellW = minCellW;
        }

        public int Count => count;
        public RectTransform CellRect(int i) => cells[i].Rect;

        public void SetCount(int n)
        {
            while (cells.Count < n) cells.Add(MakeCell(cells.Count));
            if (n == count) return;
            count = n;
            for (int i = 0; i < cells.Count; i++) cells[i].Rect.gameObject.SetActive(i < n);
            Changed();
        }

        public int Focus
        {
            get => focus;
            set
            {
                if (focus == value) return;
                focus = value;
                Restyle();
            }
        }

        public void Bind(int i, string key, string value, AvState state, bool enabled, string help, bool on = false)
        {
            Cell c = cells[i];
            AvText.Set(c.Key, key);
            AvText.Set(c.Value, value);
            if (c.Tip == null) c.Tip = AvHelpTip.Attach(c.Frame.gameObject, help, c.Key);
            else if (c.Tip.Text != help) c.Tip.Text = help;
            if (c.State == state && c.Enabled == enabled && c.On == on) return;
            c.State = state;
            c.Enabled = enabled;
            c.On = on;
            c.Hit.Interactable = enabled;
            Paint(c, on || i == focus);
        }

        private Cell MakeCell(int index)
        {
            var c = new Cell { Rect = AvLay.Child(Rect, "Cell" + index) };
            c.Frame = AvFrame.Add(c.Rect, "Frame", AvChamfer.Diagonal(4f));
            AvLay.Fill(c.Frame.rectTransform);
            c.Frame.raycastTarget = true;
            c.Rail = AvLay.Solid(c.Rect, "Rail", Color.clear);
            c.Key = AvText.Make(c.Rect, "Key", AvTextRole.Micro, "");
            c.Value = AvText.Make(c.Rect, "Value", AvTextRole.Data, "");
            AvText.Fit(c.Key, false);
            AvText.Fit(c.Value, false);
            c.Value.overflowMode = TextOverflowModes.Ellipsis;
            c.Chevron = AvIcons.Make(c.Rect, AvIcon.ChevronUp, AvGridTokens.IconInline, Color.white);
            c.Chevron.gameObject.SetActive(chevrons);
            c.Hit = AvHit.On(c.Frame);
            c.Hit.Hover = h => { c.Hover = h; Paint(c, c.On || index == focus); };
            c.Hit.Click = e => { if (e == null || e.button == PointerEventData.InputButton.Left) open(index); };
            Paint(c, false);
            return c;
        }

        private int PerRow(float width) =>
            Mathf.Clamp(Mathf.FloorToInt((width + AvGridTokens.Gap) / (minCellW + AvGridTokens.Gap)), 1, Mathf.Max(1, count));

        public override float Measure(float width)
        {
            if (count == 0) return 0f;
            int perRow = PerRow(width), rows = (count + perRow - 1) / perRow;
            return rows * CellH + (rows - 1) * AvGridTokens.Gap;
        }

        public override void Place(AvSlot s)
        {
            base.Place(s);
            if (count == 0) return;
            int perRow = PerRow(s.W);
            float w = AvFlowMath.ColumnWidth(s.W, perRow, AvGridTokens.Gap);
            for (int i = 0; i < count; i++)
            {
                Cell c = cells[i];
                AvLay.Place(c.Rect, i % perRow * (w + AvGridTokens.Gap), i / perRow * (CellH + AvGridTokens.Gap), w, CellH);
                AvLay.Place(c.Rail.rectTransform, 0f, 3f, 2f, CellH - 6f);
                AvLay.Place(c.Key.rectTransform, 10f, 5f, Mathf.Max(0f, w - 20f), 14f);
                AvLay.Place(c.Value.rectTransform, 10f, 22f, Mathf.Max(0f, w - (chevrons ? 36f : 20f)), 20f);
                AvLay.Place(c.Chevron.rectTransform, w - 24f, 23f, 16f, 18f);
            }
        }

        public override void Restyle()
        {
            for (int i = 0; i < cells.Count; i++) Paint(cells[i], cells[i].On || i == focus);
        }

        private static void Paint(Cell c, bool on)
        {
            AvStyle s = AvStyleHost.FuiStyle("cell", !c.Enabled ? "disabled" : on ? "on" : c.Hover ? "hover" : null);
            c.Frame.Paint(AvStyleHost.Resolve(s.Background, AvTheme.SurfaceInert), AvStyleHost.Resolve(s.Border, AvTheme.Hairline));
            Color state = AvInk.State(c.State);
            c.Rail.color = c.State == AvState.Inert ? Color.clear : state;
            c.Key.color = AvStyleHost.FuiInk("metric-key", AvTheme.RailInfo);
            c.Value.color = !c.Enabled ? AvInk.Muted : c.State == AvState.Caution || c.State == AvState.Danger ? state : AvInk.Ink;
            c.Chevron.color = !c.Enabled ? AvInk.Muted.WithAlpha(0f) : on ? AvStyleHost.FuiFill("cell-led", AvTheme.RailInert, "on") : AvInk.Dim;
        }
    }
}
