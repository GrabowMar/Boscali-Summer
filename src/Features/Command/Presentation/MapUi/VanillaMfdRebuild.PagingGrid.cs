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

    private sealed class MfdPagingGrid : AvPart
    {
        private readonly MfdIconCell[] cells;
        private readonly float[] placedHeights;
        private readonly int columns, rows, perPage;
        private readonly bool readOnly, pagerEnabled;
        private readonly float rowHeight;
        private readonly TMP_Text empty;
        private readonly AvControl prev, next;
        private readonly TMP_Text pageLabel;

        private int page, count;
        private Func<int, string> label;
        private Func<int, bool> selected;
        private Func<int, bool> enabledFn;
        private Action<int> clicked;
        private Func<int, Sprite> iconFn;
        private Func<int, string> subFn;
        private Func<int, string> detailFn;
        private Func<int, AvIcon> glyphFn;
        private readonly bool tile;
        private int lastSizeKey = -1;
        private float placedColumn;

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
            cells = new MfdIconCell[perPage];
            placedHeights = new float[this.rows];
            string onWord = readOnly || !words ? "" : "ON", offWord = readOnly || !words ? "" : "OFF";
            for (int i = 0; i < perPage; i++)
            {
                int slot = i;
                cells[i] = MfdIconCell.Toggle(Rect, () => IsSelected(slot), v => Click(slot), onWord, offWord, tile);
                cells[i].Rect.gameObject.SetActive(false);
            }
            empty = AvText.Make(Rect, "Empty", AvTextRole.ProseSmall, "NO ENTRIES", TextAlignmentOptions.Center, true);
            if (pagerEnabled)
            {
                prev = AvControl.Make(Rect, new AvControl.Spec("PREV", () => Go(page - 1), AvButtonStyle.Quiet, AvIcon.ChevronLeft));
                next = AvControl.Make(Rect, new AvControl.Spec("NEXT", () => Go(page + 1), AvButtonStyle.Quiet, AvIcon.ChevronRight, true));
                pageLabel = AvText.Make(Rect, "Range", AvTextRole.DataSmall, "", TextAlignmentOptions.Center);
            }
        }

        public MfdIconCell CellAt(int slot) => slot >= 0 && slot < cells.Length ? cells[slot] : null;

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

        public void SetGlyphs(Func<int, AvIcon> glyphs) { glyphFn = glyphs; }

        public void ResetPage() { page = 0; Refresh(); }

        public void SetEmptyMessage(string message)
        {
            if (AvText.Set(empty, message ?? "") && count == 0) Changed();
        }

        public void SetInteractable(bool on)
        {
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

        private int lastCount = -1, lastPage = -1;

        private void Refresh()
        {
            bool anyChanged = count != lastCount || page != lastPage;
            lastCount = count;
            lastPage = page;
            for (int i = 0; i < cells.Length; i++)
            {
                int index = CurrentIndex(i);
                bool exists = index >= 0 && index < count;
                MfdIconCell cell = cells[i];
                if (cell.Rect.gameObject.activeSelf != exists)
                {
                    cell.Rect.gameObject.SetActive(exists);
                    anyChanged = true;
                }
                if (!exists) continue;

                bool canUse = enabledFn == null || enabledFn(index);
                string text = label != null ? label(index) : "";
                anyChanged |= cell.SetTitle(text, subFn != null ? subFn(index) : "");
                anyChanged |= cell.SetIcon(iconFn != null ? iconFn(index) : null);
                if (tile) anyChanged |= cell.SetGlyph(glyphFn != null ? glyphFn(index) : AvIcon.None);
                cell.Interactable = canUse && !readOnly;

                cell.Help = detailFn != null ? detailFn(index) : text;
                cell.Refresh();
            }

            if (empty.gameObject.activeSelf != (count == 0))
            {
                empty.gameObject.SetActive(count == 0);
                anyChanged = true;
            }
            if (pageLabel != null)
            {
                string nextPage = count == 0 ? "—" : AvNum.Fixed(page + 1, 0) + " / " + AvNum.Fixed(PageCount, 0);
                if (!string.Equals(pageLabel.text, nextPage, StringComparison.Ordinal)) pageLabel.text = nextPage;
            }
            bool pager = PagerShown;
            if (prev != null)
            {
                if (prev.gameObject.activeSelf != pager) { prev.gameObject.SetActive(pager); anyChanged = true; }
                prev.Interactable = page > 0;
            }
            if (next != null)
            {
                if (next.gameObject.activeSelf != pager) { next.gameObject.SetActive(pager); anyChanged = true; }
                next.Interactable = page < PageCount - 1;
            }
            if (pageLabel != null && pageLabel.gameObject.activeSelf != pager)
            {
                pageLabel.gameObject.SetActive(pager);
                anyChanged = true;
            }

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
            float h = 0f;
            float column = AvFlowMath.ColumnWidth(width, columns, AvGridTokens.Gap);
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
                MfdIconCell cell = cells[i];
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
                AvLay.Place(empty.rectTransform, 0f, 0f, s.W, s.H);
                return;
            }
            float gridH = 0f;
            for (int row = 0; row < ShownRows(); row++)
            {
                if (row > 0) gridH += AvGridTokens.Gap;
                float height = MeasuredRowHeight(row, placedColumn);
                placedHeights[row] = height;
                for (int col = 0; col < columns; col++)
                {
                    var cell = cells[row * columns + col];
                    cell.Place(new AvSlot(col * (placedColumn + AvGridTokens.Gap), gridH, placedColumn, height));
                }
                gridH += height;
            }
            if (PagerShown)
            {
                float y = gridH + AvGridTokens.Gap;
                AvLay.Place(prev.Rect, 0f, y, 96f, AvGridTokens.Row);
                AvLay.Place(next.Rect, s.W - 96f, y, 96f, AvGridTokens.Row);
                AvLay.Place(pageLabel.rectTransform, 100f, y, s.W - 200f, AvGridTokens.Row);
            }
        }

        public override void Restyle()
        {
            foreach (MfdIconCell c in cells) c.Restyle();
            empty.color = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
            if (prev != null) prev.Restyle();
            if (next != null) next.Restyle();
        }
    }
}
