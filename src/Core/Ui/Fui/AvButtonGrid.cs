using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Lays out buttons in equal columns that wrap into rows; a button can span several columns, and a grid given a smallest
/// column width drops columns on a narrow panel.
/// </summary>
public sealed class AvButtonGrid : AvPart
{
    private struct CellEntry
    {
        public AvControl Control;
        public int Span;
    }

    private readonly List<CellEntry> items = new List<CellEntry>(8);
    private readonly int columns;
    private readonly float minHeight;
    private readonly float gap;
    private readonly float minColumnWidth;

    public AvButtonGrid(RectTransform parent, int columns, float minHeight = AvGridTokens.Row, float gap = AvGridTokens.Gap)
        : this(parent, columns, minHeight, gap, 0f) { }

    public AvButtonGrid(RectTransform parent, int columns, float minHeight, float gap, float minColumnWidth)
    {
        this.columns = Mathf.Max(1, columns);
        this.minHeight = Mathf.Max(1f, minHeight);
        this.gap = Mathf.Max(0f, gap);
        this.minColumnWidth = Mathf.Max(0f, minColumnWidth);
        Rect = AvLay.Child(parent, "ButtonGrid");
    }
    public AvControl this[int index] => items[index].Control;

    public AvControl Add(AvControl.Spec spec, int span = 1, string cssClass = "control")
    {
        AvControl control = AvControl.Make(Rect, spec, cssClass);
        items.Add(new CellEntry
        {
            Control = control,
            Span = Mathf.Clamp(span, 1, columns),
        });
        Changed();
        return control;
    }

    private int ColumnsAt(float width) => minColumnWidth <= 0f ? columns
        : Mathf.Clamp(Mathf.FloorToInt((width + gap) / (minColumnWidth + gap)), 1, columns);

    public override float Measure(float width)
    {
        if (items.Count == 0) return 0f;
        int columnCount = ColumnsAt(width);
        int col = 0;
        float total = 0f;
        float rowH = 0f;
        bool anyRow = false;

        for (int i = 0; i < items.Count; i++)
        {
            CellEntry item = items[i];
            if (!item.Control.gameObject.activeSelf) continue;
            int span = Mathf.Min(item.Span, columnCount);
            if (col > 0 && col + span > columnCount)
            {
                total += (anyRow ? gap : 0f) + rowH;
                anyRow = true;
                col = 0;
                rowH = 0f;
            }
            float w = AvGridMath.CellWidth(width, columnCount, gap, span);
            float h = Mathf.Max(minHeight, item.Control.PreferredHeight(w));
            rowH = Mathf.Max(rowH, h);
            col += span;
        }

        if (col > 0)
            total += (anyRow ? gap : 0f) + rowH;
        return Mathf.Ceil(total);
    }

    public override void Place(AvSlot slot)
    {
        base.Place(slot);
        if (items.Count == 0) return;
        int columnCount = ColumnsAt(slot.W);

        int rowStart = 0;
        int col = 0;
        float y = 0f;
        float rowH = 0f;

        for (int i = 0; i < items.Count; i++)
        {
            CellEntry item = items[i];
            if (!item.Control.gameObject.activeSelf) continue;
            int span = Mathf.Min(item.Span, columnCount);
            if (col > 0 && col + span > columnCount)
            {
                PlaceRow(slot.W, columnCount, rowStart, i, y, rowH);
                y += rowH + gap;
                rowStart = i;
                col = 0;
                rowH = 0f;
            }
            float w = AvGridMath.CellWidth(slot.W, columnCount, gap, span);
            rowH = Mathf.Max(rowH, Mathf.Ceil(Mathf.Max(minHeight, item.Control.PreferredHeight(w))));
            col += span;
        }

        if (col > 0) PlaceRow(slot.W, columnCount, rowStart, items.Count, y, rowH);
    }

    private void PlaceRow(float width, int columnCount, int from, int to, float y, float rowH)
    {
        int col = 0;
        for (int i = from; i < to; i++)
        {
            CellEntry item = items[i];
            if (!item.Control.gameObject.activeSelf) continue;
            int span = Mathf.Min(item.Span, columnCount);
            AvSlot cell = AvGridMath.SlotAt(width, columnCount, col, span, y, rowH, gap);
            AvBind.Place(item.Control.Rect, cell);
            col += span;
        }
    }

    public override void Restyle()
    {
        for (int i = 0; i < items.Count; i++)
            items[i].Control.Restyle();
    }
}
