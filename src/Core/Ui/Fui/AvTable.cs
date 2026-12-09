using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

public readonly struct AvColumn<TRow>
{
    public string Header { get; }
    public float Weight { get; }
    public float FixedWidth { get; }
    public TextAlignmentOptions Align { get; }
    public Func<TRow, string> Text { get; }
    public Func<TRow, AvState> State { get; }

    public AvColumn(
        string header,
        Func<TRow, string> text,
        float weight = 1f,
        TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft,
        float fixedWidth = 0f,
        Func<TRow, AvState> state = null)
    {
        Header = header ?? "";
        Text = text;
        Weight = weight > 0f ? weight : 1f;
        Align = align;
        FixedWidth = fixedWidth > 0f ? fixedWidth : 0f;
        State = state;
    }
}

public sealed class AvTable<TRow> : AvPart
{
    private const float HeaderH = 22f, RowH = 26f, PadX = 8f, ColGap = 6f, BadgeW = 58f, BadgeGap = 6f;

    private readonly AvColumn<TRow>[] columns;
    private readonly Func<TRow, AvState> rowState;
    private readonly Func<TRow, string> rowBadge;
    private readonly Func<TRow, string> rowHelp;
    private readonly List<TRow> items = new List<TRow>(32);

    private readonly RectTransform headerRect;
    private readonly AvFrame headerBack;
    private readonly TMP_Text[] headerLabels;
    private readonly Image headerRule;
    private readonly bool showHeader;
    private readonly bool showBadge;
    private readonly AvPagedStack<RowPart> stack;
    private readonly AvNote emptyNote;

    private int selectedIndex = -1;
    private string emptyText = "NONE";

    public AvTable(
        RectTransform parent,
        AvTicker ticker,
        int pageSize,
        AvColumn<TRow>[] columns,
        Func<TRow, AvState> rowState = null,
        Func<TRow, string> rowBadge = null,
        Func<TRow, string> rowHelp = null)
    {
        this.columns = columns ?? Array.Empty<AvColumn<TRow>>();
        this.rowState = rowState;
        this.rowBadge = rowBadge;
        this.rowHelp = rowHelp;
        showBadge = rowBadge != null;

        Rect = AvLay.Child(parent, "Table");
        for (int i = 0; i < this.columns.Length; i++)
            if (!string.IsNullOrEmpty(this.columns[i].Header)) { showHeader = true; break; }

        if (showHeader)
        {
            headerRect = AvLay.Child(Rect, "Header");
            headerBack = AvFrame.Add(headerRect, "HeaderBack", new AvChamfer { TL = 3f, TR = 3f });
            headerBack.Stroke = 0f;
            headerLabels = new TMP_Text[this.columns.Length];
            for (int i = 0; i < this.columns.Length; i++)
            {
                headerLabels[i] = AvText.Make(headerRect, "H" + i, AvTextRole.Micro, this.columns[i].Header, this.columns[i].Align);
                AvText.Fit(headerLabels[i], false);
            }
            headerRule = AvLay.Solid(headerRect, "Rule", Color.clear);
        }

        stack = new AvPagedStack<RowPart>(
            Rect, ticker, Mathf.Clamp(pageSize, 1, AvList.MaxPageSize), 2f,
            (p, slot) => new RowPart(this, p, slot),
            (itemIndex, part) => part.Bind(itemIndex, items[itemIndex]),
            "Rows", AvList.MaxPageSize, pagerLead: 2f, startHidden: true, trailingGap: false);
        stack.Parent = this;

        emptyNote = new AvNote(Rect, AvTextRole.ProseSmall) { MinHeight = 20f };
        emptyNote.Parent = this;
        emptyNote.Set(emptyText);
        emptyNote.SetShown(true);

        Restyle();
    }

    public int Page => stack.Page;
    public int PageSize => stack.PageSize;
    public int Count => items.Count;

    public int SelectedIndex
    {
        get => selectedIndex;
        set
        {
            int next = value >= 0 && value < items.Count ? value : -1;
            if (selectedIndex == next) return;
            selectedIndex = next;
            Refresh();
        }
    }

    public string EmptyText
    {
        get => emptyText;
        set
        {
            emptyText = value ?? "";
            emptyNote.Set(emptyText);
            emptyNote.SetShown(items.Count == 0 && !string.IsNullOrEmpty(emptyText));
        }
    }

    public event Action<int, TRow> RowClicked;

    public bool TryGetSelected(out TRow row)
    {
        if (selectedIndex >= 0 && selectedIndex < items.Count)
        {
            row = items[selectedIndex];
            return true;
        }
        row = default;
        return false;
    }

    public void SetItems(IReadOnlyList<TRow> rows)
    {
        items.Clear();
        if (rows != null)
            for (int i = 0; i < rows.Count; i++) items.Add(rows[i]);
        if (selectedIndex >= items.Count) selectedIndex = -1;
        Refresh();
    }

    public void SetItems(TRow[] rows, int count)
    {
        items.Clear();
        if (rows != null && count > 0)
        {
            int n = Mathf.Min(count, rows.Length);
            for (int i = 0; i < n; i++) items.Add(rows[i]);
        }
        if (selectedIndex >= items.Count) selectedIndex = -1;
        Refresh();
    }

    public void Reveal(int index)
    {
        if (index < 0 || index >= items.Count) return;
        stack.Reveal(index);
    }

    public void Refresh()
    {
        bool empty = items.Count == 0;
        emptyNote.SetShown(empty && !string.IsNullOrEmpty(emptyText));
        stack.SetCount(items.Count);
        Changed();
    }

    public override float Measure(float width)
    {
        float h = showHeader ? HeaderH + 3f : 0f;
        if (items.Count == 0)
            h += !string.IsNullOrEmpty(emptyText) ? emptyNote.Measure(width) : 0f;
        else
            h += stack.Measure(width);
        return h;
    }

    public override void Place(AvSlot s)
    {
        base.Place(s);
        float y = 0f;
        if (showHeader && headerRect != null)
        {
            AvLay.Place(headerRect, 0f, 0f, s.W, HeaderH);
            AvLay.Place(headerBack.rectTransform, 0f, 0f, s.W, HeaderH - 1f);
            PlaceColumns(s.W, (i, x, w) => AvLay.Place(headerLabels[i].rectTransform, x, 1f, w, HeaderH - 2f));
            AvLay.Place(headerRule.rectTransform, 0f, HeaderH - 1f, s.W, 1f);
            y = HeaderH + 3f;
        }
        if (items.Count == 0)
        {
            stack.Place(new AvSlot(0f, y, s.W, 0f));
            if (emptyNote.Shown) emptyNote.Place(new AvSlot(0f, y, s.W, emptyNote.Measure(s.W)));
        }
        else
        {
            stack.Place(new AvSlot(0f, y, s.W, stack.Measure(s.W)));
        }
    }

    public override void Restyle()
    {
        if (showHeader && headerLabels != null)
        {
            AvStyle hs = AvStyleHost.FuiStyle("card-header");
            if (headerBack != null) headerBack.Paint(AvStyleHost.Resolve(hs.Background, AvTheme.SurfaceRaised), Color.clear);
            Color cap = AvStyleHost.FuiInk("section-caption", AvTheme.Dim);
            for (int i = 0; i < headerLabels.Length; i++) headerLabels[i].color = cap;
            if (headerRule != null) headerRule.color = AvStyleHost.Resolve(hs.Border, AvStyleHost.FuiBorder("section", AvTheme.Hairline));
        }
        stack.Restyle();
        emptyNote.Restyle();
    }

    private void PlaceColumns(float rowWidth, Action<int, float, float> place)
    {
        int n = columns.Length;
        if (n == 0) return;
        float avail = Mathf.Max(0f, rowWidth - 2f * PadX - 4f - (showBadge ? BadgeW + BadgeGap : 0f) - (n - 1) * ColGap);
        float fixedSum = 0f, weightSum = 0f;
        for (int i = 0; i < n; i++)
        {
            if (columns[i].FixedWidth > 0f) fixedSum += columns[i].FixedWidth;
            else weightSum += columns[i].Weight;
        }
        float flex = Mathf.Max(0f, avail - fixedSum);
        float x = PadX + 4f;
        for (int i = 0; i < n; i++)
        {
            float w = columns[i].FixedWidth > 0f
                ? Mathf.Min(columns[i].FixedWidth, avail)
                : (weightSum > 0f ? flex * columns[i].Weight / weightSum : 0f);
            place(i, x, w);
            x += w + ColGap;
        }
    }

    private sealed class RowPart : AvPart
    {
        private readonly AvTable<TRow> owner;
        private readonly AvFrame frame;
        private readonly Image rail;
        private readonly TMP_Text[] cells;
        private readonly AvFrame badgeFrame;
        private readonly TMP_Text badgeText;
        private readonly AvHit hit;
        private AvHelpTip tip;

        private int itemIndex = -1;
        private TRow rowData;
        private AvState state = AvState.Inert;
        private bool hover;

        public RowPart(AvTable<TRow> owner, RectTransform parent, int slot)
        {
            this.owner = owner;
            Rect = AvLay.Child(parent, "TableRow " + slot);
            frame = AvFrame.Add(Rect, "Frame", AvChamfer.Diagonal(3f));
            AvLay.Fill(frame.rectTransform);
            rail = AvLay.Solid(Rect, "Rail", Color.clear);

            cells = new TMP_Text[owner.columns.Length];
            for (int i = 0; i < cells.Length; i++)
            {
                cells[i] = AvText.Make(Rect, "C" + i, i == 0 ? AvTextRole.Label : AvTextRole.DataSmall, "", owner.columns[i].Align);
                AvText.Fit(cells[i], false);
            }

            if (owner.showBadge)
            {
                badgeFrame = AvFrame.Add(Rect, "Badge", AvChamfer.Diagonal(3f));
                badgeText = AvText.Make(Rect, "BadgeText", AvTextRole.Micro, "", TextAlignmentOptions.Center);
                AvText.Fit(badgeText, false);
            }

            hit = AvHit.On(frame);
            hit.Hover = h => { hover = h; Restyle(); };
            hit.Click = e =>
            {
                if (e.button != PointerEventData.InputButton.Left || itemIndex < 0) return;
                owner.SelectedIndex = itemIndex;
                owner.RowClicked?.Invoke(itemIndex, rowData);
            };
        }

        public void Bind(int index, TRow item)
        {
            itemIndex = index;
            rowData = item;
            state = owner.rowState != null ? owner.rowState(item) : AvState.Info;

            for (int i = 0; i < cells.Length; i++)
            {
                string val = owner.columns[i].Text != null ? owner.columns[i].Text(item) : "";
                AvText.Set(cells[i], val);
            }

            if (badgeText != null)
            {
                string badge = owner.rowBadge != null ? owner.rowBadge(item) : "";
                bool hasBadge = !string.IsNullOrEmpty(badge);
                AvBind.Active(badgeFrame, hasBadge);
                AvBind.Active(badgeText, hasBadge);
                AvText.Set(badgeText, badge);
            }

            if (owner.rowHelp != null)
            {
                string help = owner.rowHelp(item);
                if (tip == null) tip = AvHelpTip.Attach(frame.gameObject, help, cells.Length > 0 ? cells[0] : null);
                else tip.Text = help;
            }

            Restyle();
        }

        public override float Measure(float width) => RowH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            bool selected = itemIndex >= 0 && itemIndex == owner.selectedIndex;
            AvLay.Place(rail.rectTransform, 0f, 2f, selected ? 3f : 2f, s.H - 4f);
            owner.PlaceColumns(s.W, (i, x, w) => AvLay.Place(cells[i].rectTransform, x, 0f, w, s.H));
            if (badgeFrame != null && badgeText != null)
            {
                float bx = s.W - PadX - BadgeW;
                AvLay.Place(badgeFrame.rectTransform, bx, 4f, BadgeW, s.H - 8f);
                AvLay.Place(badgeText.rectTransform, bx + 2f, 4f, BadgeW - 4f, s.H - 8f);
            }
        }

        public override void Restyle()
        {
            bool selected = itemIndex >= 0 && itemIndex == owner.selectedIndex;
            string st = selected ? "armed" : hover ? "hover" : null;
            AvStyle r = AvStyleHost.FuiStyle("row", state, st);
            Color bg = AvStyleHost.Resolve(r.Background, AvTheme.SurfaceInert);
            Color edge = r.Border.HasValue ? AvStyleHost.Resolve(r.Border, Color.clear) : Color.clear;
            if (selected)
            {
                Color selectTint = AvStyleHost.FuiBorder("id-plate", AvInk.Select);
                Color raised = AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised);
                bg = Color.Lerp(raised, selectTint, hover ? 0.22f : 0.14f);
                edge = hover ? Color.Lerp(selectTint, AvInk.Ink, 0.35f) : selectTint;
                rail.rectTransform.sizeDelta = new Vector2(3f, Mathf.Max(0f, rail.rectTransform.sizeDelta.y));
                rail.color = selectTint;
            }
            else
            {
                if (!hover && (itemIndex & 1) == 1)
                {
                    Color sunken = AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground);
                    bg = Color.Lerp(bg, sunken, 0.42f);
                }
                rail.rectTransform.sizeDelta = new Vector2(2f, Mathf.Max(0f, rail.rectTransform.sizeDelta.y));
                rail.color = state == AvState.Inert ? Color.clear : AvInk.State(state);
            }
            frame.Paint(bg, edge);
            Color stateColor = AvInk.State(state);

            for (int i = 0; i < cells.Length; i++)
            {
                if (owner.columns[i].State != null && itemIndex >= 0)
                {
                    AvState cellState = owner.columns[i].State(rowData);
                    cells[i].color = AvStyleHost.FuiInk("row-value", cellState, AvTheme.TextPrimary);
                }
                else
                {
                    cells[i].color = i == 0
                        ? AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary)
                        : AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
                }
            }

            if (badgeFrame != null && badgeText != null)
            {
                badgeFrame.Paint(stateColor.WithAlpha(.16f), stateColor.WithAlpha(.45f));
                badgeText.color = stateColor;
            }
        }
    }
}
