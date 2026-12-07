using System;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

internal static partial class VanillaMfdRebuild
{
    private static MfdPagingGrid AddGrid(AvFlow flow, MfdPagingGrid grid)
    {
        flow.Add(grid);
        grid.SizeChanged = flow.RequestRelayout;
        return grid;
    }

    private static MfdPagingGrid AddGrid(AvFlow flow, int columns, int rows, bool pager = true,
        bool readOnly = false, float rowHeight = 0f, bool tile = false, bool words = true,
        Func<int, AvIcon> glyphs = null, string emptyMessage = null, Action<int> onRightClick = null)
    {
        var grid = AddGrid(flow, new MfdPagingGrid(flow.Content, columns, rows, pager, readOnly, rowHeight, tile, words));
        if (glyphs != null) grid.SetGlyphs(glyphs);
        if (emptyMessage != null) grid.SetEmptyMessage(emptyMessage);
        if (onRightClick != null) grid.SetRightClick(onRightClick);
        return grid;
    }

    private sealed class MfdPagingGrid : AvPart
    {
        private readonly AvCell[] cells;
        private readonly float[] placedHeights;
        private readonly Sprite[] lastSprites;
        private readonly bool[] hasSprite, hasGlyph;
        private readonly AvIcon[] lastGlyphs;
        private readonly string[] lastHelps;
        private readonly int columns, rows, perPage;
        private readonly bool readOnly, pagerEnabled, tile;
        private readonly float rowHeight;
        private readonly TMP_Text empty, pageLabel;
        private readonly AvControl prev, next;

        private int page, count, lastCount = -1, lastPage = -1, lastSizeKey = -1;
        private float placedColumn;
        private bool interactable = true;
        private Func<int, string> label, subFn, detailFn;
        private Func<int, bool> selected, enabledFn;
        private Action<int> clicked;
        private Func<int, Sprite> iconFn;
        private Func<int, AvIcon> glyphFn;

        public Action SizeChanged;

        public MfdPagingGrid(RectTransform parent, int columns, int rows, bool pager = true,
            bool readOnly = false, float rowHeight = 0f, bool tile = false, bool words = true)
        {
            this.tile = tile;
            this.columns = Mathf.Max(1, columns);
            this.rows = Mathf.Max(1, rows);
            this.readOnly = readOnly;
            pagerEnabled = pager;
            this.rowHeight = rowHeight > 0f ? rowHeight : AvGridTokens.ToolCell;
            perPage = this.columns * this.rows;

            Rect = AvLay.Child(parent, "Grid");
            cells = new AvCell[perPage];
            lastSprites = new Sprite[perPage];
            hasSprite = new bool[perPage];
            lastGlyphs = new AvIcon[perPage];
            hasGlyph = new bool[perPage];
            lastHelps = new string[perPage];
            placedHeights = new float[this.rows];
            string onWord = readOnly || !words ? "" : "ON", offWord = readOnly || !words ? "" : "OFF";
            for (int i = 0; i < perPage; i++)
            {
                int slot = i;
                cells[i] = AvCell.Toggle(Rect, "", "", () => IsSelected(slot), _ => Click(slot), onWord, offWord, tile: tile);
                AvLay.Show(cells[i].Rect, false);
            }
            empty = AvText.Make(Rect, "Empty", AvTextRole.ProseSmall, "NO ENTRIES", TextAlignmentOptions.Center, true);
            if (pagerEnabled)
            {
                prev = AvControl.Make(Rect, new AvControl.Spec("PREV", () => Go(page - 1), AvButtonStyle.Quiet, AvIcon.ChevronLeft));
                next = AvControl.Make(Rect, new AvControl.Spec("NEXT", () => Go(page + 1), AvButtonStyle.Quiet, AvIcon.ChevronRight, true));
                pageLabel = AvText.Make(Rect, "Range", AvTextRole.DataSmall, "", TextAlignmentOptions.Center);
            }
        }

        public AvCell CellAt(int slot) => slot >= 0 && slot < cells.Length ? cells[slot] : null;
        public int CurrentIndex(int slot) => page * perPage + slot;
        private int PageCount => Mathf.Max(1, Mathf.CeilToInt(count / (float)perPage));
        private bool PagerShown => pagerEnabled && PageCount > 1;

        private int ShownRows()
        {
            if (count == 0) return 1;
            if (PageCount > 1) return rows;
            return Mathf.Max(1, Mathf.CeilToInt(Mathf.Min(perPage, count) / (float)columns));
        }

        public void SetData(int newCount, Func<int, string> labels, Func<int, bool> isSelected,
            Action<int> onClick, Func<int, bool> isEnabled = null, Func<int, Sprite> icons = null,
            Func<int, string> details = null, Func<int, string> subs = null)
        {
            count = Mathf.Max(0, newCount);
            label = labels;
            selected = isSelected;
            clicked = onClick;
            enabledFn = isEnabled;
            iconFn = icons;
            subFn = subs;
            detailFn = details;
            int maxPage = Mathf.Max(0, PageCount - 1);
            if (page > maxPage) page = maxPage;
            Refresh();
        }

        public void SetGlyphs(Func<int, AvIcon> glyphs) => glyphFn = glyphs;

        public void SetRightClick(Action<int> onOnly)
        {
            for (int i = 0; i < cells.Length; i++)
            {
                int slot = i;
                cells[i].OnRightClick = () => onOnly(CurrentIndex(slot));
            }
        }

        public void ResetPage() { page = 0; Refresh(); }

        public void SetEmptyMessage(string message)
        {
            if (AvText.Set(empty, message ?? "") && count == 0) Changed();
        }

        public void SetInteractable(bool on)
        {
            if (interactable == on) return;
            interactable = on;
            if (on) { Refresh(); return; }
            for (int i = 0; i < cells.Length; i++) cells[i].Interactable = false;
            if (prev != null) prev.Interactable = false;
            if (next != null) next.Interactable = false;
        }

        private bool IsSelected(int slot)
        {
            int index = CurrentIndex(slot);
            return index >= 0 && index < count && !readOnly && selected != null && selected(index);
        }

        private void Go(int p) { page = Mathf.Clamp(p, 0, PageCount - 1); Refresh(); }

        private void Click(int slot)
        {
            int index = CurrentIndex(slot);
            if (readOnly || index < 0 || index >= count) return;
            if (enabledFn != null && !enabledFn(index)) return;
            clicked?.Invoke(index);
            Refresh();
        }

        private static void SetActive(Component c, bool visible, ref bool changed)
        {
            if (c == null || c.gameObject.activeSelf == visible) return;
            AvLay.Show(c, visible);
            changed = true;
        }

        private void Refresh()
        {
            bool anyChanged = count != lastCount || page != lastPage;
            lastCount = count;
            lastPage = page;
            for (int i = 0; i < cells.Length; i++)
            {
                int index = CurrentIndex(i);
                bool exists = index >= 0 && index < count;
                AvCell cell = cells[i];
                SetActive(cell.Rect, exists, ref anyChanged);
                if (!exists) continue;

                bool canUse = interactable && (enabledFn == null || enabledFn(index));
                string text = label != null ? label(index) : "";
                anyChanged |= cell.SetTitle(text, subFn != null ? subFn(index) : "");

                Sprite sprite = iconFn != null ? iconFn(index) : null;
                if (!hasSprite[i] || !ReferenceEquals(lastSprites[i], sprite))
                {
                    hasSprite[i] = true;
                    lastSprites[i] = sprite;
                    cell.SetSprite(sprite);
                    if (sprite == null && tile) hasGlyph[i] = false;
                    anyChanged = true;
                }
                if (tile && sprite == null)
                {
                    AvIcon glyph = glyphFn != null ? glyphFn(index) : AvIcon.None;
                    if (!hasGlyph[i] || lastGlyphs[i] != glyph)
                    {
                        hasGlyph[i] = true;
                        lastGlyphs[i] = glyph;
                        anyChanged |= cell.SetGlyph(glyph);
                    }
                }
                cell.Interactable = canUse && !readOnly;
                string help = detailFn != null ? detailFn(index) : text;
                if (!string.Equals(lastHelps[i], help, StringComparison.Ordinal))
                {
                    lastHelps[i] = help;
                    cell.Help = help;
                }
                cell.Refresh();
            }

            SetActive(empty, count == 0, ref anyChanged);
            if (pageLabel != null)
                AvText.Set(pageLabel, count == 0 ? "—" : AvNum.Fixed(page + 1, 0) + " / " + AvNum.Fixed(PageCount, 0));

            bool pager = PagerShown;
            SetActive(prev, pager, ref anyChanged);
            SetActive(next, pager, ref anyChanged);
            SetActive(pageLabel, pager, ref anyChanged);
            if (prev != null) prev.Interactable = page > 0;
            if (next != null) next.Interactable = page < PageCount - 1;

            if (anyChanged) Changed();

            int sizeKey = count == 0 ? 0 : ShownRows() * 2 + (pager ? 1 : 0);
            bool changedRows = sizeKey != lastSizeKey;
            for (int row = 0; !changedRows && placedColumn > 0f && count > 0 && row < ShownRows(); row++)
                changedRows = Mathf.Abs(placedHeights[row] - MeasuredRowHeight(row, placedColumn)) > .5f;
            if (changedRows)
            {
                lastSizeKey = sizeKey;
                SizeChanged?.Invoke();
            }
        }

        public override float Measure(float width)
        {
            if (count == 0) return Mathf.Max(rowHeight, AvText.Height(empty, width) + 4f);
            float h = 0f, column = AvFlowMath.ColumnWidth(width, columns, AvGridTokens.Gap);
            for (int row = 0; row < ShownRows(); row++)
                h += (row > 0 ? AvGridTokens.Gap : 0f) + MeasuredRowHeight(row, column);
            if (PagerShown) h += AvGridTokens.Gap + AvGridTokens.Row;
            return h;
        }

        private float MeasuredRowHeight(int row, float column)
        {
            float height = rowHeight;
            for (int i = row * columns; i < (row + 1) * columns; i++)
            {
                AvCell cell = cells[i];
                if (cell.Rect.gameObject.activeSelf) height = Mathf.Max(height, cell.Measure(column));
            }
            return height;
        }

        public override void Place(AvSlot s)
        {
            base.Place(s);
            placedColumn = AvFlowMath.ColumnWidth(s.W, columns, AvGridTokens.Gap);
            if (count == 0)
            {
                AvLay.Place(empty, 0f, 0f, s.W, s.H);
                return;
            }
            float gridH = 0f;
            for (int row = 0; row < ShownRows(); row++)
            {
                if (row > 0) gridH += AvGridTokens.Gap;
                float height = MeasuredRowHeight(row, placedColumn);
                placedHeights[row] = height;
                for (int col = 0; col < columns; col++)
                    cells[row * columns + col].Place(new AvSlot(col * (placedColumn + AvGridTokens.Gap), gridH, placedColumn, height));
                gridH += height;
            }
            if (PagerShown)
            {
                float y = gridH + AvGridTokens.Gap;
                AvLay.Place(prev.Rect, 0f, y, 96f, AvGridTokens.Row);
                AvLay.Place(next.Rect, s.W - 96f, y, 96f, AvGridTokens.Row);
                AvLay.Place(pageLabel, 100f, y, s.W - 200f, AvGridTokens.Row);
            }
        }

        public override void Restyle()
        {
            foreach (AvCell c in cells) c.Restyle();
            empty.color = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
            if (prev != null) prev.Restyle();
            if (next != null) next.Restyle();
        }
    }
}
