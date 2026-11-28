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
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Domain.Ui;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Wing.Presentation.Wmc
{
    internal interface IWmcPage
    {
        void Build(AvFlow flow, AvTicker ticker, int pageIndex);

        void Refresh(WmcContext c);

        string Hint { get; }

        string Alert { get; }

        void Shown(WmcContext c);
    }

    internal static class WmcState
    {
        public static AvState Of(string cls)
        {
            switch (cls)
            {
                case "danger": return AvState.Danger;
                case "warn":
                case "armed":
                case "caution": return AvState.Caution;
                case "live":
                case "ready": return AvState.Ready;
                case "info": return AvState.Info;
                default: return AvState.Inert;
            }
        }

        public static Color Color(string cls) => WmcDraw.RailColor(cls);
    }

    internal sealed class WmcSubPages : AvPart
    {
        private readonly AvFlow outer;
        private readonly AvFlow[] flows;
        private readonly RectTransform[] rects;
        private int current = -1;
        private AvControl[] tabs;

        public WmcSubPages(AvFlow outerFlow, int count)
        {
            outer = outerFlow;
            Rect = AvLay.Child(outerFlow.Content, "SubPages");
            flows = new AvFlow[count];
            rects = new RectTransform[count];
            for (int i = 0; i < count; i++)
            {
                rects[i] = AvLay.Child(Rect, "Sub" + i);
                flows[i] = new AvFlow(rects[i], outerFlow.Ticker, outerFlow.Width) { Host = this };
                rects[i].gameObject.SetActive(false);
            }
        }

        public static AvControl[] Tabs(AvFlow flow, string[] labels, AvIcon[] icons, Action<int> show)
        {
            var specs = new AvControl.Spec[labels.Length];
            for (int i = 0; i < specs.Length; i++)
            {
                int k = i;
                specs[i] = new AvControl.Spec(labels[i], () => show(k), AvButtonStyle.Quiet, icons[i]);
            }
            AvControl[] controls = flow.Buttons(specs).Controls;
            foreach (AvControl control in controls)
            {
                control.SingleLine();
                control.Cue = AvUiCue.Navigate;
            }
            return controls;
        }

        public static WmcSubPages AddTabbed(AvFlow flow, string[] labels, AvIcon[] icons)
        {
            var pages = new WmcSubPages(flow, labels.Length);
            pages.tabs = Tabs(flow, labels, icons, pages.Show);
            flow.Add(pages);
            pages.Show(0);
            return pages;
        }

        public int Current => current;

        public AvFlow Flow(int i) => flows[i];

        public void Show(int i)
        {
            if (i < 0 || i >= flows.Length || i == current) return;
            bool switching = current >= 0;
            if (switching)
            {
                WmcNameField.BlurAny();
                AvPopup.CloseAny();
            }
            current = i;
            for (int k = 0; k < rects.Length; k++)
            {
                rects[k].gameObject.SetActive(k == i);
                if (tabs != null) tabs[k].Latched = k == i;
            }

            if (switching && outer.Content.gameObject.activeInHierarchy) outer.Relayout();
            else outer.RequestRelayout();
        }

        public override float Measure(float width)
        {
            if (current < 0) return 0f;
            flows[current].EnsureLayout(width + 2f * AvGridTokens.Pad);
            return Mathf.Max(0f, flows[current].ContentHeight - 2f * AvGridTokens.Pad);
        }

        public override void Place(AvSlot slot)
        {
            float h = slot.H + 2f * AvGridTokens.Pad;
            float w = slot.W + 2f * AvGridTokens.Pad;
            AvLay.Place(Rect, slot.X - AvGridTokens.Pad, slot.Y - AvGridTokens.Pad, w, h);
            if (current >= 0) AvLay.Place(rects[current], 0f, 0f, w, h);
        }
    }

    internal sealed class WmcButtonGrid : AvPart
    {
        private readonly AvControl[] cells;
        private readonly int columns;
        private int shown;

        public WmcButtonGrid(RectTransform parent, int columnCount, int count, Func<int, AvControl.Spec> spec)
        {
            Rect = AvLay.Child(parent, "ButtonGrid");
            columns = Mathf.Max(1, columnCount);
            cells = new AvControl[count];
            for (int i = 0; i < count; i++)
            {
                cells[i] = AvControl.Make(Rect, spec(i));
                cells[i].gameObject.SetActive(false);
            }
        }

        public AvControl this[int i] => cells[i];

        public bool SetShownCount(int n)
        {
            n = Mathf.Clamp(n, 0, cells.Length);
            if (n == shown) return false;
            shown = n;
            for (int i = 0; i < cells.Length; i++)
                if (cells[i].gameObject.activeSelf != (i < n)) cells[i].gameObject.SetActive(i < n);
            return true;
        }

        public override float Measure(float width)
        {
            if (shown == 0) return 0f;
            float w = AvFlowMath.ColumnWidth(width, columns, AvGridTokens.Gap), lineH = AvGridTokens.Row;
            for (int i = 0; i < shown; i++) lineH = Mathf.Max(lineH, cells[i].PreferredHeight(w));
            int rows = (shown + columns - 1) / columns;
            return rows * Mathf.Ceil(lineH) + (rows - 1) * AvGridTokens.Gap;
        }

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            if (shown == 0) return;
            float w = AvFlowMath.ColumnWidth(slot.W, columns, AvGridTokens.Gap);
            int rows = (shown + columns - 1) / columns;
            float lineH = (slot.H - (rows - 1) * AvGridTokens.Gap) / rows;
            for (int i = 0; i < shown; i++)
                AvLay.Place(cells[i].Rect, i % columns * (w + AvGridTokens.Gap), i / columns * (lineH + AvGridTokens.Gap), w, lineH);
        }

        public override void Restyle()
        {
            foreach (AvControl c in cells) c.Restyle();
        }
    }

    internal sealed class WmcLabeledButtons : AvPart
    {
        private const float KeyW = 76f;
        private readonly TMP_Text key;
        private readonly Image rail;
        private readonly AvControl[] controls;
        private AvState state;

        public WmcLabeledButtons(RectTransform parent, string keyText, AvState railState, AvControl.Spec[] specs)
        {
            Rect = AvLay.Child(parent, "Buttons " + keyText);
            state = railState;
            rail = AvLay.Solid(Rect, "Rail", Color.clear);
            key = WmcSheet.Text(Rect, "Key", AvTextRole.Label, TextAlignmentOptions.MidlineLeft, keyText);
            controls = new AvControl[specs.Length];
            for (int i = 0; i < specs.Length; i++) controls[i] = AvControl.Make(Rect, specs[i]);
            Restyle();
        }

        public AvControl[] Controls => controls;

        public override float Measure(float width)
        {
            float w = AvFlowMath.ColumnWidth(width - KeyW, controls.Length, AvGridTokens.Gap / 2f), h = AvGridTokens.Row;
            foreach (AvControl c in controls) h = Mathf.Max(h, c.PreferredHeight(w));
            return Mathf.Ceil(h);
        }

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            float gap = AvGridTokens.Gap / 2f, w = AvFlowMath.ColumnWidth(slot.W - KeyW, controls.Length, gap);
            AvLay.Place(rail.rectTransform, 0f, 0f, 2f, slot.H);
            AvLay.Place(key.rectTransform, 8f, 0f, KeyW - 10f, slot.H);
            for (int i = 0; i < controls.Length; i++) AvLay.Place(controls[i].Rect, KeyW + i * (w + gap), 0f, w, slot.H);
        }

        public override void Restyle()
        {
            rail.color = WmcState.Color(AvStates.Class(state));
            key.color = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
            foreach (AvControl c in controls) c.Restyle();
        }
    }

    internal sealed class WmcLines : AvPart
    {
        private readonly TMP_Text[] lines;
        private readonly AvTextRole role;
        private readonly string colorClass;

        public WmcLines(RectTransform parent, int count, AvTextRole textRole = AvTextRole.ProseSmall, string cssClass = "row-sub")
        {
            Rect = AvLay.Child(parent, "Lines");
            role = textRole;
            colorClass = cssClass;
            lines = new TMP_Text[count];
            for (int i = 0; i < count; i++) lines[i] = AvText.Make(Rect, "Line" + i, role, "", TextAlignmentOptions.TopLeft, true);
            Restyle();
        }

        public bool Set(int i, string text)
        {
            if (i < 0 || i >= lines.Length) return false;
            text = text ?? "";
            if (lines[i].text == text) return false;
            lines[i].text = text;
            return true;
        }

        public override float Measure(float width)
        {
            float h = 0f;
            foreach (TMP_Text t in lines)
                if (t.text.Length > 0) h += AvText.Height(t, width) + 2f;
            return Mathf.Max(0f, h - 2f);
        }

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            float y = 0f;
            foreach (TMP_Text t in lines)
            {
                if (t.text.Length == 0) continue;
                float h = AvText.Height(t, slot.W);
                AvLay.Place(t.rectTransform, 0f, y, slot.W, h);
                y += h + 2f;
            }
        }

        public override void Restyle()
        {
            Color c = AvStyleHost.FuiInk(colorClass, AvTheme.Dim);
            foreach (TMP_Text t in lines) t.color = c;
        }
    }

    internal static class WmcPopup
    {
        public static Rect Area(RectTransform content, RectTransform anchor, int entries, float width = 0f)
        {
            Rect r = WmcKit.RectIn(content, anchor);
            float popupH = BezelLayout.PopupHeight(entries);
            var viewport = content.parent as RectTransform;
            float view = viewport != null ? viewport.rect.height : content.rect.height;
            float scrolled = Mathf.Max(0f, content.anchoredPosition.y);
            float depth = BezelLayout.PopupPlace(-r.y - scrolled, r.height, popupH, view, 0f, out float _) + scrolled;
            return new Rect(r.x, -depth, width > 0f ? width : r.width, popupH);
        }
    }
}
