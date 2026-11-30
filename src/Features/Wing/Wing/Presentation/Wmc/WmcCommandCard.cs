using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Features.Wing.Domain.Pure;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Wing.Presentation.Wmc
{
    // The order pad: one row per kind of order, each button a key cap plus its name, tinted with its row's colour.
    internal sealed class WmcCommandCard : AvPart
    {
        public const int Count = OrderGrid.Rows * OrderGrid.Columns;
        public const float Gutter = 66f;
        private const float KeyH = 38f, Gap = 4f, CapW = 18f;
        private const int Rows = OrderGrid.Rows;

        public readonly AvControl[] Cells = new AvControl[Count];
        private readonly Image[] rails = new Image[Rows], leds = new Image[Count];
        private readonly AvFrame[] caps = new AvFrame[Count];
        private readonly TMP_Text[] keys = new TMP_Text[Count], marks = new TMP_Text[Count], ledText = new TMP_Text[Count];
        private readonly TMP_Text[] rowTags = new TMP_Text[Rows];
        private readonly float[] ledWidth = new float[Count];
        private float cellWidth;

        public WmcCommandCard(RectTransform parent, Action<int> press)
        {
            Rect = AvLay.Child(parent, "CommandCard");
            for (int r = 0; r < Rows; r++)
            {
                rowTags[r] = WmcSheet.Text(Rect, "RowTag" + r, AvTextRole.Head, TextAlignmentOptions.MidlineLeft);
                rowTags[r].text = OrderGrid.RowLabels[r];
                rails[r] = AvLay.Solid(Rect, "GroupRail" + r, Color.clear);
            }
            for (int k = 0; k < Count; k++)
            {
                int i = k;
                AvControl cell = Cells[k] = AvControl.Make(Rect, new AvControl.Spec("", () => press(i)));
                cell.SingleLine();
                cell.SetLabelInsets(CapW + 10f, 0f, 4f, 0f);
                cell.Bracket = 0f;
                RectTransform r = cell.Rect;
                caps[k] = AvFrame.Add(r, "KeyCap", default(AvChamfer));
                caps[k].raycastTarget = false;
                keys[k] = WmcSheet.Text(r, "Key", AvTextRole.DataStrong, TextAlignmentOptions.Center);
                marks[k] = WmcSheet.Text(r, "Input", AvTextRole.Micro, TextAlignmentOptions.MidlineRight);
                AvText.Size(marks[k], AvTypeScale.Floor);
                leds[k] = AvLay.Solid(r, "Led", Color.clear);
                ledText[k] = WmcSheet.Text(r, "LedText", AvTextRole.Micro, TextAlignmentOptions.Center);
                leds[k].gameObject.SetActive(false);
                ledText[k].gameObject.SetActive(false);
            }
            Restyle();
        }

        public override float Measure(float width) => Rows * KeyH + (Rows - 1) * Gap;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float w = cellWidth = AvFlowMath.ColumnWidth(s.W - Gutter, OrderGrid.Columns, Gap);
            for (int r = 0; r < Rows; r++)
            {
                float y = r * (KeyH + Gap);
                AvLay.Place(rails[r].rectTransform, 0f, y, 3f, KeyH);
                AvLay.Place(rowTags[r].rectTransform, 9f, y, Gutter - 11f, KeyH);
            }
            float capY = (KeyH - CapW) * 0.5f;
            for (int k = 0; k < Count; k++)
            {
                int r = k / OrderGrid.Columns, c = k % OrderGrid.Columns;
                AvLay.Place(Cells[k].Rect, Gutter + c * (w + Gap), r * (KeyH + Gap), w, KeyH);
                AvLay.Place(caps[k].rectTransform, 6f, capY, CapW, CapW);
                AvLay.Place(keys[k].rectTransform, 6f, capY, CapW, CapW);
                // Corners keep clear of the centred label: who is flying this order top right, what it needs bottom right.
                PlaceLed(k);
                AvLay.Place(marks[k].rectTransform, w - 40f, KeyH - 16f, 36f, 15f);
            }
        }

        public void SetFace(int k, string label, GridInput input)
        {
            Cells[k].Label = label;
            AvText.Set(keys[k], k < ChordResolver.OrderKeys.Length ? ChordResolver.OrderKeys[k].ToString() : "");
            AvText.Set(marks[k], input == GridInput.Point ? "PT" : input == GridInput.Target ? "TGT" : input == GridInput.Area ? "AREA" : "");
        }

        public void SetLed(int k, string letters)
        {
            bool on = !string.IsNullOrEmpty(letters);
            if (leds[k].gameObject.activeSelf != on)
            {
                leds[k].gameObject.SetActive(on);
                ledText[k].gameObject.SetActive(on);
            }
            if (!on) return;
            AvText.Set(ledText[k], letters);
            float lw = 8f + 7f * letters.Length;
            if (Mathf.Abs(lw - ledWidth[k]) < 0.5f) return;
            ledWidth[k] = lw;
            PlaceLed(k);
        }

        // Only as wide as its element letters, so it stays off the label.
        private void PlaceLed(int k)
        {
            float lw = Mathf.Max(15f, ledWidth[k]), x = cellWidth - lw - 2f;
            AvLay.Place(leds[k].rectTransform, x, 2f, lw, 11f);
            AvLay.Place(ledText[k].rectTransform, x, 0f, lw, 15f);
        }

        public void SetShown(int k, bool on)
        {
            if (Cells[k].gameObject.activeSelf != on) Cells[k].gameObject.SetActive(on);
        }

        public override void Restyle()
        {
            Color hint = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
            Color ink = AvStyleHost.FuiColor("ground", AvTheme.TextInk);
            Color cap = AvStyleHost.FuiColor("surface-inert", AvTheme.SurfaceInert), capEdge = AvStyleHost.FuiColor("hairline", AvTheme.Hairline);
            for (int r = 0; r < Rows; r++)
            {
                Color rail = WmcState.Color(OrderGrid.RowRail(r));
                rails[r].color = rail;
                rowTags[r].color = OrderGrid.RowRail(r) == "inert" ? hint : rail;
                for (int c = 0; c < OrderGrid.Columns; c++) Cells[r * OrderGrid.Columns + c].Accent = OrderGrid.RowRail(r) == "inert" ? (Color?)null : rail;
            }
            for (int k = 0; k < Count; k++)
            {
                Cells[k].Restyle();
                caps[k].Paint(cap, capEdge);
                keys[k].color = AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary);
                marks[k].color = hint;
                leds[k].color = AvStyleHost.FuiColor("select", AvTheme.Accent);
                ledText[k].color = ink;
            }
        }
    }
}
