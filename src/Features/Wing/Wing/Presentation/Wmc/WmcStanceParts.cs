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
    internal static class StanceSlotWords
    {
        public static readonly string[] Targets = { "HOLD", "AIR", "GND", "BOTH", "COVER" };
        public static readonly string[] Reach = { "6K", "12K" };
        public static readonly string[] Radar = { "ON", "SILENT", "OFF" };
        public static readonly string[] Weapons = { "AUTO", "MSL", "GUN", "NO A-G" };

        private static string Pick(string[] words, byte v) => v < words.Length ? words[v] : "?";

        public static string Summary(byte[] axes)
        {
            if (axes == null || axes.Length < Stance.AxisCount) return "";
            string s = Pick(Targets, axes[(int)DoctrineAxis.Targets]) + " · " + Pick(Reach, axes[(int)DoctrineAxis.Reach]) + " · "
                + Pick(Radar, axes[(int)DoctrineAxis.Radar]);
            byte w = axes[(int)DoctrineAxis.Weapons];
            return w == 0 ? s : s + " · " + Pick(Weapons, w);
        }
    }

    internal sealed class WmcStanceSlots : AvPart
    {
        public const int Count = StanceBook.Slots;
        private const float CellH = 46f, SlimH = 24f, Gap = 4f;

        private sealed class Slot
        {
            public AvFrame Frame;
            public Image Rail;
            public TMP_Text Hint, Name, Detail;
            public bool On, Hover, Filled;
        }

        private readonly Slot[] slots;
        private readonly Action<int> pick;
        private readonly bool book;
        private int shown;

        public WmcStanceSlots(RectTransform parent, Action<int> picked, Action<int, AvHit> bind, int count = Count, bool isBook = false)
        {
            Rect = AvLay.Child(parent, "StanceSlots");
            pick = picked;
            book = isBook;
            shown = count;
            slots = new Slot[count];
            for (int i = 0; i < count; i++)
            {
                int k = i;
                var s = new Slot();
                s.Frame = AvFrame.Add(Rect, "Slot" + i, AvChamfer.Diagonal(4f));
                AvHit hit = AvHit.On(s.Frame);
                hit.Hover = h => { s.Hover = h; Style(s); };
                hit.Click = e => pick(k);
                bind?.Invoke(k, hit);
                s.Rail = AvLay.Solid(Rect, "SlotRail" + i, Color.clear);
                s.Hint = Text("Hint" + i, AvTextRole.DataSmall, TextAlignmentOptions.TopLeft);
                s.Hint.text = "W+" + (i + 1);
                s.Name = Text("Name" + i, AvTextRole.Label, TextAlignmentOptions.TopLeft);
                s.Detail = Text("Detail" + i, AvTextRole.ProseSmall, TextAlignmentOptions.TopLeft);
                slots[i] = s;
            }
            Restyle();
        }

        public void SetHelp(int i, string tip) => AvHelpTip.Attach(slots[i].Frame.gameObject, tip);

        private TMP_Text Text(string name, AvTextRole role, TextAlignmentOptions align) => WmcSheet.Text(Rect, name, role, align);

        private bool SlimRow => !book && !slots[3].Filled && !slots[4].Filled && !slots[5].Filled;

        public override float Measure(float width)
        {
            if (!book) return CellH + Gap + (SlimRow ? SlimH : CellH);
            int columns = Columns(width);
            int rows = (shown + columns - 1) / columns;
            return rows == 0 ? 0f : rows * (CellH + Gap) - Gap;
        }

        public bool SetShown(int n)
        {
            n = Mathf.Clamp(n, 0, slots.Length);
            if (n == shown) return false;
            shown = n;
            for (int i = 0; i < slots.Length; i++)
            {
                Slot s = slots[i];
                foreach (Component part in new Component[] { s.Frame, s.Rail, s.Hint, s.Name, s.Detail })
                    if (part.gameObject.activeSelf != (i < n)) part.gameObject.SetActive(i < n);
            }
            return true;
        }

        public void SetHint(int i, string hint) => AvText.Set(slots[i].Hint, hint);

        private int Columns(float width) => book ? Mathf.Clamp(Mathf.FloorToInt((width + Gap) / (180f + Gap)), 1, 3) : 3;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            int columns = Columns(s.W);
            float w = AvFlowMath.ColumnWidth(s.W, columns, Gap);
            for (int i = 0; i < slots.Length; i++)
            {
                float x = i % columns * (w + Gap), y = i / columns * (CellH + Gap);
                bool slim = i >= 3 && SlimRow;
                float h = slim ? SlimH : CellH;
                Slot c = slots[i];
                AvLay.Place(c.Frame.rectTransform, x, y, w, h);
                AvLay.Place(c.Rail.rectTransform, x, y, 2f, h);
                AvLay.Place(c.Hint.rectTransform, x + w - 38f, y + 4f, 32f, 18f);
                if (!book && c.Name.gameObject.activeSelf == slim) c.Name.gameObject.SetActive(!slim);
                AvLay.Place(c.Name.rectTransform, x + 8f, y + 4f, w - 50f, 18f);
                AvLay.Place(c.Detail.rectTransform, x + 8f, y + (slim ? 3f : 23f), w - (slim ? 50f : 16f), 18f);
            }
        }

        public void Set(int i, string name, string detail, bool filled, bool on)
        {
            Slot s = slots[i];
            AvText.Set(s.Name, filled ? name : "—");
            AvText.Set(s.Detail, detail);
            if (s.On == on && s.Filled == filled) return;
            bool slim = SlimRow;
            s.On = on;
            s.Filled = filled;
            Style(s);
            if (slim != SlimRow) Changed();
        }

        private void Style(Slot s)
        {
            Color key = AvStyleHost.FuiColor("info", AvTheme.RailInfo);
            Color accent = AvStyleHost.FuiColor("select", AvTheme.Accent);
            Color surface = AvStyleHost.FuiColor("surface", AvTheme.Surface);
            Color back = s.On ? Color.Lerp(surface, accent, 0.16f) : s.Hover ? Color.Lerp(surface, Color.white, 0.07f) : surface;
            Color border = s.On ? accent : AvStyleHost.FuiColor("frame", AvTheme.Frame);
            s.Frame.Paint(back, border);
            s.Rail.color = s.On ? accent : Color.clear;
            s.Hint.color = key;
            s.Name.color = s.Filled ? AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary) : AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
            s.Detail.color = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
        }

        public override void Restyle()
        {
            foreach (Slot s in slots) Style(s);
        }
    }

    internal sealed class WmcTuneRow : AvPart
    {
        private const float RowH = 32f, LabelW = 78f;
        private readonly TMP_Text label;
        private readonly AvControl[] options;
        private readonly string name;
        private bool edited;

        public AvControl[] Options => options;

        public WmcTuneRow(RectTransform parent, string labelText, string[] choices, Action<int> set)
        {
            Rect = AvLay.Child(parent, "Tune " + labelText);
            name = labelText;
            label = WmcSheet.Text(Rect, "Label", AvTextRole.Micro, TextAlignmentOptions.MidlineLeft, labelText);
            options = new AvControl[choices.Length];
            for (int i = 0; i < choices.Length; i++)
            {
                int k = i;
                options[i] = AvControl.Make(Rect, new AvControl.Spec(choices[i], () => set(k)));
                options[i].SingleLine();
            }
            Restyle();
        }

        public override float Measure(float width) => RowH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            AvLay.Place(label.rectTransform, 0f, 0f, LabelW, s.H);
            float w = AvFlowMath.ColumnWidth(s.W - LabelW, options.Length, 2f);
            for (int i = 0; i < options.Length; i++) AvLay.Place(options[i].Rect, LabelW + i * (w + 2f), 2f, w, s.H - 4f);
        }

        public void Show(int current, int baseValue, bool isEdited)
        {
            for (int i = 0; i < options.Length; i++)
            {
                options[i].Latched = i == current;
                options[i].Armed = isEdited && i == baseValue && i != current;
            }
            if (edited == isEdited) return;
            edited = isEdited;
            label.text = isEdited ? name + " *" : name;
            Restyle();
        }

        public override void Restyle()
        {
            label.color = edited ? AvStyleHost.FuiColor("caution", AvTheme.RailCaution) : AvStyleHost.FuiColor("info", AvTheme.RailInfo);
            foreach (AvControl o in options) o.Restyle();
        }
    }
}
