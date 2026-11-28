using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Chatter;
using BoscaliSummer.Features.Wing.Domain.Combat;
using BoscaliSummer.Features.Wing.Domain.Diagnostics;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Flight;
using BoscaliSummer.Features.Wing.Domain.Formation;
using BoscaliSummer.Features.Wing.Domain.Ground;
using BoscaliSummer.Features.Wing.Domain.Orders;
using BoscaliSummer.Features.Wing.Domain.Personnel;
using BoscaliSummer.Features.Wing.Domain.Plans;
using BoscaliSummer.Features.Wing.Domain.Pure;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Domain.Ui;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Wing.Presentation.Wmc
{
    internal sealed class WmcCommandCard : AvPart
    {
        public const int Count = OrderGrid.Rows * OrderGrid.Columns;
        private const float KeyH = 42f, Gap = 4f, LedW = 26f, Gutter = 62f;

        public readonly AvControl[] Cells = new AvControl[Count];
        private readonly Image[] rails = new Image[OrderGrid.Rows], leds = new Image[Count];
        private readonly TMP_Text[] keys = new TMP_Text[Count], marks = new TMP_Text[Count], ledText = new TMP_Text[Count];

        private readonly TMP_Text[] rowTags = new TMP_Text[OrderGrid.Rows];

        public WmcCommandCard(RectTransform parent, Action<int> press)
        {
            Rect = AvLay.Child(parent, "CommandCard");
            for (int r = 0; r < OrderGrid.Rows; r++)
            {
                rowTags[r] = Mark(Rect, "RowTag" + r, AvTextRole.Micro, TextAlignmentOptions.MidlineLeft);
                rowTags[r].text = OrderGrid.RowLabels[r];
                rails[r] = AvLay.Solid(Rect, "GroupRail" + r, Color.clear);
            }
            for (int k = 0; k < Count; k++)
            {
                int i = k;
                AvControl cell = Cells[k] = AvControl.Make(Rect, new AvControl.Spec("", () => press(i)));
                cell.SingleLine();
                cell.SetLabelInsets(5f, 17f, 5f, 3f);
                cell.Bracket = 0f;
                RectTransform r = cell.Rect;
                keys[k] = Mark(r, "Key", AvTextRole.DataSmall, TextAlignmentOptions.MidlineLeft);
                marks[k] = Mark(r, "Input", AvTextRole.Micro, TextAlignmentOptions.MidlineRight);
                leds[k] = AvLay.Solid(r, "Led", Color.clear);
                ledText[k] = Mark(r, "LedText", AvTextRole.Micro, TextAlignmentOptions.Center);
                leds[k].gameObject.SetActive(false);
                ledText[k].gameObject.SetActive(false);
            }
            Restyle();
        }

        private static TMP_Text Mark(RectTransform parent, string name, AvTextRole role, TextAlignmentOptions align) => WmcSheet.Text(parent, name, role, align);

        public override float Measure(float width) => Rows * KeyH + (Rows - 1) * Gap;

        private const int Rows = OrderGrid.Rows;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float w = AvFlowMath.ColumnWidth(s.W - Gutter, OrderGrid.Columns, Gap);
            for (int r = 0; r < OrderGrid.Rows; r++)
            {
                float y = r * (KeyH + Gap);
                AvLay.Place(rails[r].rectTransform, 0f, y + 5f, 2f, KeyH - 10f);
                AvLay.Place(rowTags[r].rectTransform, 5f, y, Gutter - 7f, KeyH);
            }
            for (int k = 0; k < Count; k++)
            {
                int r = k / OrderGrid.Columns, c = k % OrderGrid.Columns;
                float x = Gutter + c * (w + Gap), y = r * (KeyH + Gap);
                AvLay.Place(Cells[k].Rect, x, y, w, KeyH);
                AvLay.Place(keys[k].rectTransform, 6f, 2f, 15f, 15f);
                AvLay.Place(marks[k].rectTransform, w - 37f, 2f, 31f, 15f);
                AvLay.Place(leds[k].rectTransform, 23f, 3f, LedW, 13f);
                AvLay.Place(ledText[k].rectTransform, 23f, 2f, LedW, 15f);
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
            if (on) AvText.Set(ledText[k], letters);
        }

        public void SetShown(int k, bool on)
        {
            if (Cells[k].gameObject.activeSelf != on) Cells[k].gameObject.SetActive(on);
        }

        public override void Restyle()
        {
            Color hint = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
            Color ink = AvStyleHost.FuiColor("ground", AvTheme.TextInk);
            for (int k = 0; k < Count; k++)
            {
                Cells[k].Restyle();
                keys[k].color = hint;
                marks[k].color = hint;
                leds[k].color = AvStyleHost.FuiColor("select", AvTheme.Accent);
                ledText[k].color = ink;
            }
            for (int r = 0; r < OrderGrid.Rows; r++)
            {
                rails[r].color = WmcState.Color(OrderGrid.RowRail(r));
                rowTags[r].color = AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary);
            }
        }
    }
}
