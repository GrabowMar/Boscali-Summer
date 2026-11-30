using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Orders;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;
using BoscaliSummer.Features.Wing.Networking;
using BoscaliSummer.Features.Wing.Runtime;
using BoscaliSummer.Features.Wing.Runtime.Personnel;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Wing.Presentation.Wmc
{
    // The flight strip: the console's header band, shown above every tab. Wing vitals, who orders go to, then the roster.
    internal sealed class WmcWingTable : AvPart
    {
        public const int MaxMembers = WcSnapshot.MaxMembers, MaxElements = ElementRoster.MaxElements;
        private const float StripH = 36f, ScopeH = 30f, HeadH = 18f, GroupH = 22f, RowH = 30f, Pad = 8f, Gap = 4f, RowGap = 1f;
        private const float NumW = 22f, NameW = 104f, TypeW = 46f, BarW = 56f, DmgW = 30f, GaugeW = 124f, ActionW = 52f;
        private const int KindHead = 0, KindRow = 1;

        private sealed class Bar
        {
            public readonly Image Track, Fill;
            private float width, value;

            public Bar(RectTransform parent, string name)
            {
                Track = AvLay.Solid(parent, name + "Track", Color.clear);
                Fill = AvLay.Solid(parent, name + "Fill", Color.clear);
            }

            public void Place(float x, float y, float w, float h)
            {
                width = w;
                AvLay.Place(Track.rectTransform, x, y, w, h);
                AvLay.Place(Fill.rectTransform, x, y, Mathf.Round(w * value), h);
            }

            public void Set(float v, Color ink)
            {
                v = float.IsNaN(v) ? 0f : Mathf.Clamp01(v);
                Fill.color = ink;
                if (Mathf.Abs(v - value) < 0.004f) return;
                value = v;
                Fill.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, Mathf.Round(width * v));
            }

            public void SetShown(bool on)
            {
                Track.gameObject.SetActive(on);
                Fill.gameObject.SetActive(on);
            }
        }

        private sealed class Cell
        {
            public AvFrame Frame;
            public Image Rail;
            public TMP_Text Num, Name, Type, Task, Fuel, Ammo, Dmg;
            public Bar FuelBar, AmmoBar;
            public uint Id;
            public int Key = int.MinValue;
            public bool Selected, Styled, Hover;
            public bool IsHead;
            public int Element;
        }

        private readonly Cell[] heads = new Cell[MaxElements];
        private readonly Cell[] rows = new Cell[MaxMembers];
        private readonly AvFrame sumFrame, headBack;
        private readonly TMP_Text fuelKey, fuelValue, ammoKey, ammoValue, sumAlert, sumAction;
        private readonly Bar fuelBar, ammoBar;
        private readonly TMP_Text[] headings;
        private readonly WmcScopeBar scopeBar;
        private readonly WmcRequisitionCard seats;
        private readonly int[] order = new int[MaxMembers];
        private readonly int[] kind = new int[MaxMembers + MaxElements], which = new int[MaxMembers + MaxElements];
        private readonly int[] perElement = new int[MaxElements];
        private int count, shown = -1, vitalsKey = int.MinValue;
        private bool collapsed, collapsible, seatsOn, scopeOn, summaryHover;
        private float measuredWidth = AvTokens.PanelWidth - 16f;
        private string alertWord, threatWord = "", statusShown;
        private AvState alertState = AvState.Ready, threatState = AvState.Inert, fuelState = AvState.Inert, ammoState = AvState.Inert;
        private WmcContext last;

        public Action SummaryPicked, SupplyPicked, CallPicked, Resized;
        public Action<int> ElementPicked;
        public Action<int, bool> RowPicked;

        public float FlashUntil;

        public bool SeatsAllowed = true, ScopeAllowed = true;

        public WmcWingTable(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "WingTable");
            sumFrame = AvFrame.Add(Rect, "Strip", default(AvChamfer));
            AvHit sh = AvHit.On(sumFrame);
            sh.Hover = h => { summaryHover = h; Restyle(); };
            sh.Click = e => { if (collapsible) SummaryPicked?.Invoke(); };
            AvHelpTip.Attach(sumFrame.gameObject, "The wing's lowest fuel and ammunition and its worst problem. Click to show or hide the flight list.");
            fuelKey = Label("FuelKey", AvTextRole.Micro);
            fuelValue = Label("FuelValue", AvTextRole.DataStrong, TextAlignmentOptions.MidlineRight);
            fuelBar = new Bar(Rect, "Fuel");
            ammoKey = Label("AmmoKey", AvTextRole.Micro);
            ammoValue = Label("AmmoValue", AvTextRole.DataStrong, TextAlignmentOptions.MidlineRight);
            ammoBar = new Bar(Rect, "Ammo");
            fuelKey.text = "FUEL MIN";
            ammoKey.text = "AMMO MIN";
            sumAlert = Label("Status", AvTextRole.Head);
            sumAction = Label("StripAction", AvTextRole.Micro, TextAlignmentOptions.MidlineRight);
            scopeBar = new WmcScopeBar(Rect, "SCOPE") { Parent = this };
            scopeBar.Rect.gameObject.SetActive(false);
            headBack = AvFrame.Add(Rect, "HeadBack", default(AvChamfer));
            headBack.raycastTarget = false;
            string[] words = { "#", "CALLSIGN", "TYPE", "TASK", "FUEL", "AMMO" };
            headings = new TMP_Text[words.Length];
            for (int i = 0; i < words.Length; i++)
            {
                headings[i] = Label("H" + words[i], AvTextRole.Micro, i >= 4 ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.MidlineLeft);
                headings[i].text = words[i];
            }
            for (int e = 0; e < heads.Length; e++) heads[e] = MakeCell("Head" + e, true, e);
            for (int i = 0; i < rows.Length; i++) rows[i] = MakeCell("Row" + i, false, i);
            seats = new WmcRequisitionCard(Rect, () => CallPicked?.Invoke(), () => SupplyPicked?.Invoke()) { Parent = this };
            seats.Rect.gameObject.SetActive(false);

            Apply();
            Restyle();
        }

        public AvControl SupplyButton => seats.Supply;
        public uint IdAt(int r) => r >= 0 && r < rows.Length ? rows[r].Id : 0u;
        public bool Collapsed => collapsed;

        public void SetMode(bool collapsibleTable, bool isCollapsed)
        {
            bool c = collapsibleTable && isCollapsed;
            if (collapsible == collapsibleTable && collapsed == c) return;
            collapsible = collapsibleTable;
            collapsed = c;
            Apply();
        }

        // The wing's lowest fuel and ammunition and the air threat: the strip's two gauges and its status word.
        public void SetVitals(in WingVitals v, int hostiles)
        {
            int key = v.Count * 1000003 + Percent(v.MinFuel) * 10007 + Percent(v.MinAmmo) * 101 + (v.BingoSlot + 1) * 7919 + (v.JokerSlot + 1) * 613
                + (v.WinchesterSlot + 1) * 53 + (v.DefendingSlot + 1) * 17 + hostiles;
            if (key == vitalsKey) return;
            vitalsKey = key;
            AvText.Set(fuelValue, Value(WmcHeader.Fuel(v, out string fuel), "FUEL"));
            AvText.Set(ammoValue, Value(WmcHeader.Ammo(v, out string ammo), "AMMO"));
            string threat = "inert";
            threatWord = v.Count > 0 || hostiles > 0 ? WmcHeader.Threat(v, hostiles, out threat) : "";
            threatState = WmcState.Of(threat);
            fuelState = WmcState.Of(fuel);
            ammoState = WmcState.Of(ammo);
            fuelBar.Set(v.MinFuel, GaugeInk(fuelState));
            ammoBar.Set(v.MinAmmo, GaugeInk(ammoState));
            fuelValue.color = ValueInk(fuelState);
            ammoValue.color = ValueInk(ammoState);
            statusShown = null;
            ShowStatus();
        }

        private static int Percent(float f) => float.IsNaN(f) ? -1 : Mathf.RoundToInt(f * 100f);

        private static string Value(string chip, string word) =>
            chip.StartsWith(word + " MIN ", StringComparison.Ordinal) ? chip.Substring(word.Length + 5)
            : chip.StartsWith(word + " ", StringComparison.Ordinal) ? chip.Substring(word.Length + 1) : chip;

        private static Color GaugeInk(AvState s) => s == AvState.Inert ? Color.clear : WmcState.Color(Rail(s));

        private static Color ValueInk(AvState s) =>
            s == AvState.Ready || s == AvState.Inert ? AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary) : WmcState.Color(Rail(s));

        // The worst wing problem wins the status word; with none, the air threat does.
        private void ShowStatus()
        {
            bool alert = alertState != AvState.Ready && !string.IsNullOrEmpty(alertWord);
            string word = alert ? alertWord : threatWord.Length > 0 ? threatWord : alertWord ?? "";
            AvState state = alert ? alertState : threatWord.Length > 0 ? threatState : alertState;
            sumAlert.color = WmcState.Color(Rail(state));
            if (ReferenceEquals(word, statusShown)) return;
            statusShown = word;
            AvText.Set(sumAlert, word);
        }

        private TMP_Text Label(string name, AvTextRole role, TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft) => WmcSheet.Text(Rect, name, role, align);

        private Cell MakeCell(string name, bool head, int index)
        {
            var c = new Cell { IsHead = head, Element = index };
            c.Frame = AvFrame.Add(Rect, name, default(AvChamfer));
            AvHit hit = AvHit.On(c.Frame);
            hit.Hover = h => { c.Hover = h; Style(c); };
            if (head) hit.Click = e => ElementPicked?.Invoke(index);
            else hit.Click = e => RowPicked?.Invoke(index, Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift));
            AvHelpTip.Attach(c.Frame.gameObject, head ? "Orders go to this whole element." : "Click: orders go to this wingman. Shift-click: add or remove it.");
            c.Rail = AvLay.Solid(Rect, name + "Rail", Color.clear);
            c.Num = Label(name + "Num", head ? AvTextRole.Head : AvTextRole.DataStrong);
            c.Name = Label(name + "Name", head ? AvTextRole.Micro : AvTextRole.Head);
            c.Task = Label(name + "Task", head ? AvTextRole.Micro : AvTextRole.Label, head ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.MidlineLeft);
            if (!head)
            {
                AvText.Size(c.Name, 14f);
                c.Type = Label(name + "Type", AvTextRole.Micro);
                c.Fuel = Label(name + "Fuel", AvTextRole.DataSmall, TextAlignmentOptions.MidlineRight);
                c.Ammo = Label(name + "Ammo", AvTextRole.DataSmall, TextAlignmentOptions.MidlineRight);
                c.Dmg = Label(name + "Dmg", AvTextRole.Micro, TextAlignmentOptions.MidlineRight);
                c.FuelBar = new Bar(Rect, name + "Fuel");
                c.AmmoBar = new Bar(Rect, name + "Ammo");
            }
            SetCellShown(c, false, true);
            return c;
        }

        private static void SetCellShown(Cell c, bool on, bool force = false)
        {
            if (!force && c.Frame.gameObject.activeSelf == on) return;
            c.Frame.gameObject.SetActive(on);
            c.Rail.gameObject.SetActive(on);
            c.Num.gameObject.SetActive(on);
            c.Name.gameObject.SetActive(on);
            c.Task.gameObject.SetActive(on);
            if (c.IsHead) return;
            c.Type.gameObject.SetActive(on);
            c.Fuel.gameObject.SetActive(on);
            c.Ammo.gameObject.SetActive(on);
            c.Dmg.gameObject.SetActive(on);
            c.FuelBar.SetShown(on);
            c.AmmoBar.SetShown(on);
        }

        private void Apply()
        {
            sumAction.gameObject.SetActive(collapsible);
            bool full = !collapsed;
            SetHeadings(full && last != null && last.Count > 0);
            if (!full)
            {
                foreach (Cell c in heads) SetCellShown(c, false);
                foreach (Cell c in rows) SetCellShown(c, false);
                if (seats.Rect.gameObject.activeSelf) seats.Rect.gameObject.SetActive(false);
            }
            shown = -1;
            if (last != null) Refresh(last, alertWord, alertState);
            Resize();
        }

        private void Resize()
        {
            Changed();
            Resized?.Invoke();
        }

        private void SetHeadings(bool on)
        {
            if (headBack.gameObject.activeSelf == on) return;
            headBack.gameObject.SetActive(on);
            foreach (TMP_Text t in headings) t.gameObject.SetActive(on);
        }

        private float ContentHeight()
        {
            float h = StripH;
            if (scopeOn) h += RowGap + ScopeH;
            if (collapsed) return h;
            if (count > 0) h += RowGap + HeadH;
            for (int i = 0; i < count; i++) h += RowGap + (kind[i] == KindHead ? GroupH : RowH);
            if (seatsOn) h += Gap + seats.Measure(measuredWidth);
            return h;
        }

        public override float Measure(float width)
        {
            measuredWidth = width;
            return ContentHeight();
        }

        public override void Place(AvSlot s)
        {
            base.Place(s);
            Arrange(s.W);
        }

        private void Arrange(float width)
        {
            measuredWidth = width;
            float w = width, y = 0f;
            AvLay.Place(sumFrame.rectTransform, 0f, 0f, w, StripH);
            PlaceGauge(fuelKey, fuelValue, fuelBar, Pad);
            PlaceGauge(ammoKey, ammoValue, ammoBar, Pad + GaugeW + 14f);
            float statusX = Pad + 2f * GaugeW + 30f, actionW = collapsible ? ActionW : 0f;
            AvLay.Place(sumAlert.rectTransform, statusX, 0f, Mathf.Max(0f, w - statusX - Pad - actionW), StripH);
            AvLay.Place(sumAction.rectTransform, w - Pad - ActionW, 0f, ActionW, StripH);
            y += StripH;
            if (scopeOn)
            {
                y += RowGap;
                scopeBar.Place(new AvSlot(0f, y, w, ScopeH));
                y += ScopeH;
            }
            if (collapsed) return;
            Columns(w, out float xNum, out float xName, out float xType, out float xTask, out float taskW, out float xFuel, out float xAmmo, out float _);
            if (count > 0)
            {
                y += RowGap;
                AvLay.Place(headBack.rectTransform, 0f, y, w, HeadH);
                AvLay.Place(headings[0].rectTransform, xNum, y, NumW, HeadH);
                AvLay.Place(headings[1].rectTransform, xName, y, NameW, HeadH);
                AvLay.Place(headings[2].rectTransform, xType, y, TypeW, HeadH);
                AvLay.Place(headings[3].rectTransform, xTask, y, taskW, HeadH);
                AvLay.Place(headings[4].rectTransform, xFuel, y, BarW, HeadH);
                AvLay.Place(headings[5].rectTransform, xAmmo, y, BarW, HeadH);
                y += HeadH;
            }
            for (int i = 0; i < count; i++)
            {
                y += RowGap;
                if (kind[i] == KindHead)
                {
                    PlaceHead(heads[which[i]], y, w);
                    y += GroupH;
                }
                else
                {
                    PlaceRow(rows[which[i]], y, w);
                    y += RowH;
                }
            }
            if (seatsOn) seats.Place(new AvSlot(0f, y + Gap, w, seats.Measure(w)));
        }

        private static void PlaceGauge(TMP_Text key, TMP_Text value, Bar bar, float x)
        {
            AvLay.Place(key.rectTransform, x, 5f, 64f, 16f);
            AvLay.Place(value.rectTransform, x + 40f, 5f, GaugeW - 40f, 16f);
            bar.Place(x, 26f, GaugeW, 4f);
        }

        private static void Columns(float w, out float xNum, out float xName, out float xType, out float xTask, out float taskW,
            out float xFuel, out float xAmmo, out float xDmg)
        {
            xNum = Pad + 4f;
            xName = xNum + NumW + Gap;
            xType = xName + NameW + Gap;
            xTask = xType + TypeW + Gap;
            xDmg = w - Pad - DmgW;
            xAmmo = xDmg - Gap - BarW;
            xFuel = xAmmo - 10f - BarW;
            taskW = Mathf.Max(0f, xFuel - 8f - xTask);
        }

        private static void PlaceHead(Cell c, float y, float w)
        {
            AvLay.Place(c.Frame.rectTransform, 0f, y, w, GroupH);
            AvLay.Place(c.Rail.rectTransform, 0f, y, 3f, GroupH);
            float x = Pad + 4f;
            AvLay.Place(c.Num.rectTransform, x, y, NumW, GroupH);
            x += NumW + Gap;
            AvLay.Place(c.Name.rectTransform, x, y, 190f, GroupH);
            AvLay.Place(c.Task.rectTransform, x + 190f, y, Mathf.Max(0f, w - x - 190f - Pad), GroupH);
        }

        private static void PlaceRow(Cell c, float y, float w)
        {
            Columns(w, out float xNum, out float xName, out float xType, out float xTask, out float taskW, out float xFuel, out float xAmmo, out float xDmg);
            AvLay.Place(c.Frame.rectTransform, 0f, y, w, RowH);
            AvLay.Place(c.Rail.rectTransform, 0f, y, 3f, RowH);
            AvLay.Place(c.Num.rectTransform, xNum, y, NumW, RowH);
            AvLay.Place(c.Name.rectTransform, xName, y, NameW, RowH);
            AvLay.Place(c.Type.rectTransform, xType, y, TypeW, RowH);
            AvLay.Place(c.Task.rectTransform, xTask, y, taskW, RowH);
            AvLay.Place(c.Fuel.rectTransform, xFuel, y + 3f, BarW, 16f);
            c.FuelBar.Place(xFuel, y + 22f, BarW, 3f);
            AvLay.Place(c.Ammo.rectTransform, xAmmo, y + 3f, BarW, 16f);
            c.AmmoBar.Place(xAmmo, y + 22f, BarW, 3f);
            AvLay.Place(c.Dmg.rectTransform, xDmg, y, DmgW, RowH);
        }

        public override void Restyle()
        {
            AvStyle row = AvStyleHost.FuiStyle("row");
            sumFrame.Paint(summaryHover && collapsible ? AvTheme.SurfaceRaised : AvStyleHost.FuiColor("surface", AvTheme.Surface),
                AvStyleHost.FuiColor("hairline", AvTheme.Hairline));
            headBack.Paint(AvStyleHost.Resolve(row.Background, AvTheme.SurfaceInert), Color.clear);
            Color key = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
            foreach (TMP_Text t in headings) t.color = key;
            fuelKey.color = ammoKey.color = key;
            sumAction.color = AvStyleHost.FuiColor("info", AvTheme.RailInfo);
            Color track = AvStyleHost.FuiFill("gauge-track", AvTheme.Hairline);
            fuelBar.Track.color = ammoBar.Track.color = track;
            fuelBar.Fill.color = GaugeInk(fuelState);
            ammoBar.Fill.color = GaugeInk(ammoState);
            fuelValue.color = ValueInk(fuelState);
            ammoValue.color = ValueInk(ammoState);
            statusShown = null;
            ShowStatus();
            scopeBar.Restyle();
            foreach (Cell c in heads) Style(c);
            foreach (Cell c in rows)
            {
                c.FuelBar.Track.color = c.AmmoBar.Track.color = track;
                c.Key = int.MinValue;
                Style(c);
            }
            seats.Restyle();
        }

        private static string Rail(AvState s) =>
            s == AvState.Danger ? "danger" : s == AvState.Caution ? "caution" : s == AvState.Ready ? "ready" : s == AvState.Info ? "info" : "inert";

        private static Color ElementColor(int e)
        {
            switch (e)
            {
                case 0: return AvStyleHost.FuiColor("friendly", AvTheme.Friendly);
                case 1: return AvStyleHost.FuiColor("caution", AvTheme.RailCaution);
                case 2: return AvStyleHost.FuiColor("ready", AvTheme.RailReady);
                default: return AvStyleHost.FuiColor("info", AvTheme.RailInfo);
            }
        }

        private void Style(Cell c)
        {
            Color element = ElementColor(c.Element);
            bool flash = c.Selected && Time.unscaledTime < FlashUntil;
            Color surface = AvStyleHost.FuiColor(c.IsHead ? "surface" : "surface-inert", c.IsHead ? AvTheme.Surface : AvTheme.SurfaceInert);
            Color select = AvStyleHost.FuiColor("select", AvTheme.Accent);
            Color back = c.Selected ? Color.Lerp(surface, select, flash ? 0.4f : 0.22f) : c.Hover ? Color.Lerp(surface, Color.white, 0.07f) : surface;
            Color border = c.Selected ? select.WithAlpha(c.IsHead ? 1f : 0.55f) : c.Hover ? AvStyleHost.FuiColor("frame", AvTheme.Frame) : Color.clear;
            c.Frame.Paint(back, border);
            c.Rail.color = c.Selected ? select : c.IsHead ? element : element.WithAlpha(0.55f);
            Color sub = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
            c.Num.color = c.IsHead ? element : c.Selected ? select : sub;
            c.Name.color = AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary);
            if (!c.IsHead) c.Type.color = sub;
        }

        public void Refresh(WmcContext c, string alert, AvState alertAs)
        {
            last = c;
            if (c.Count == 0) alert = "";
            if (alert != alertWord || alertAs != alertState)
            {
                alertWord = alert;
                alertState = alertAs;
                statusShown = null;
            }
            ShowStatus();
            for (int e = 0; e < perElement.Length; e++) perElement[e] = 0;
            for (int i = 0; i < c.Count; i++)
                if (c.Rows[i].Element < perElement.Length) perElement[c.Rows[i].Element]++;
            AvText.Set(sumAction, collapsed ? "LIST +" : "LIST −");
            bool wantScope = c.Count > 0 && ScopeAllowed;
            if (wantScope != scopeOn)
            {
                scopeOn = wantScope;
                scopeBar.Rect.gameObject.SetActive(wantScope);
                shown = -1;
            }
            if (wantScope) scopeBar.Refresh(c);
            SetHeadings(!collapsed && c.Count > 0);
            if (collapsed)
            {
                if (count != 0 || shown == -1)
                {
                    count = 0;
                    shown = 0;
                    Arrange(measuredWidth);
                    Resize();
                }
                return;
            }

            ElementGroups.Order(c.Rows, c.Count, order);
            int n = 0, r = 0, lastElement = -1, shapeKey = 0;
            for (int k = 0; k < c.Count; k++)
            {
                int ri = order[k], e = c.Rows[ri].Element;
                if (e != lastElement)
                {
                    lastElement = e;
                    if (n < kind.Length && e < heads.Length)
                    {
                        kind[n] = KindHead;
                        which[n++] = e;
                    }
                }
                if (r < rows.Length && n < kind.Length)
                {
                    kind[n] = KindRow;
                    which[n++] = r;
                    FillRow(rows[r], c.Rows[ri], c);
                    r++;
                }
            }
            for (int i = 0; i < n; i++)
                if (kind[i] == KindHead) FillHead(heads[which[i]], which[i], c);
            for (int i = 0; i < n; i++) shapeKey = shapeKey * 31 + kind[i] * 8 + which[i];

            bool wantSeats = c.Count == 0 && SeatsAllowed;
            if (seats.Rect.gameObject.activeSelf != wantSeats) seats.Rect.gameObject.SetActive(wantSeats);
            seatsOn = wantSeats;

            Span<bool> headOn = stackalloc bool[MaxElements];
            Span<bool> rowOn = stackalloc bool[MaxMembers];
            for (int i = 0; i < n; i++)
            {
                if (kind[i] == KindHead) headOn[which[i]] = true;
                else rowOn[which[i]] = true;
            }
            for (int e = 0; e < heads.Length; e++) SetCellShown(heads[e], headOn[e]);
            for (int i = 0; i < rows.Length; i++)
            {
                SetCellShown(rows[i], rowOn[i]);
                if (!rowOn[i]) rows[i].Id = 0u;
            }
            int sig = (shapeKey * 7 + n + (wantSeats ? 1000003 : 0)) * 2 + (scopeOn ? 1 : 0) + 1;
            if (n != count || sig != shown)
            {
                count = n;
                shown = sig;
                Arrange(measuredWidth);
                Resize();
            }
        }

        public void SetCallAvailability(WmcContext c, string reason, in LaunchRequest draft)
        {
            if (reason == null)
            {
                seats.Set(draft.Type.unitName, Credits.Price(draft.Price), "Launch from " + WingRequisition.NameOf(draft.Field),
                    IconFactory.Aircraft(draft.Type), true);
                return;
            }
            string title = c.Client ? (c.Stale ? "AWAITING HOST" : "NO WINGMEN") : "CALL UNAVAILABLE";
            string detail = c.Client ? "The host manages the wing." : reason;
            seats.Set(title, "", detail, null, false);
        }

        private void FillHead(Cell h, int e, WmcContext c)
        {
            int members = perElement[e];
            WingPlanner p = c.Wing != null && !c.Client && c.Wing.Roster.InUse(e) ? c.Wing.PlannerOf(e) : null;
            string name = c.Wing != null && !c.Client ? c.Wing.Roster.Name(e) : ElementRoster.Letter(e);
            int eta = p != null && p.Active ? (int)(p.Lead != null && p.Lead.Speed > 1f ? p.Leg * 100000 + Mathf.RoundToInt(Time.unscaledTime) : p.Leg) : -1;
            bool inScope = c.Scope.Kind == ScopeKind.Element && c.Scope.Element == e;
            int key = members * 1000003 + eta * 31 + (p != null && p.Active ? (int)p.Current.Kind + 1 : 0) + (name?.GetHashCode() ?? 0) + (inScope ? 1 << 28 : 0);
            if (!h.Styled || h.Selected != inScope)
            {
                h.Styled = true;
                h.Selected = inScope;
                Style(h);
            }
            if (key == h.Key) return;
            h.Key = key;
            string letter = ElementRoster.Letter(e);
            string title = (string.IsNullOrEmpty(name) || name == letter ? "ELEMENT " + letter : letter + " · " + Cut(name, 9)) + " · " + AvNum.Fixed(members, 0) + " AC";
            AvText.Set(h.Num, letter);
            AvText.Set(h.Name, title);
            string task = p == null ? (e == 0 ? "FORM · on you" : WmcText.Unknown)
                : !p.Active ? (e == 0 ? "FORM · on you" : "FORM")
                : TaskCard.Short(p.Current, p.Leg, p.Lead != null ? p.Lead.Position : Vec3.Zero, p.Lead != null ? p.Lead.Speed : 0f);
            AvText.Set(h.Task, task);
            h.Task.color = AvStyleHost.FuiColor("info", AvTheme.RailInfo);
        }

        private static string Cut(string s, int n) => s.Length <= n ? s : s.Substring(0, n);

        private void FillRow(Cell v, in SnapshotMember m, WmcContext c)
        {
            if (v.Id != m.Id)
            {
                v.Id = m.Id;
                v.Key = int.MinValue;
            }
            bool selected = c.Selection.Contains(m.Id) || (c.Scope.Kind == ScopeKind.Element && c.Scope.Element == m.Element);
            bool flash = selected && Time.unscaledTime < FlashUntil;
            WingMember wm = c.CanOrder ? c.MemberOf(m.Id) : null;
            Unit target = wm == null ? null : wm.AssignedTarget != null ? wm.AssignedTarget : wm.StandingTarget;
            if (target != null && target.disabled) target = null;
            int key = m.Slot * 131 + m.Duty * 17 + m.Behaviour * 7 + m.Flags + m.Fuel * 1031 + m.Ammo * 7 + m.Phase * 3 + m.Err10
                + (target != null ? (int)(target.persistentID.Id % 1000003u) * 257 : 0) + (selected ? 1 << 28 : 0) + (flash ? 1 << 29 : 0);
            if (key == v.Key) return;
            v.Key = key;
            v.Styled = true;
            v.Selected = selected;
            v.Element = m.Element;
            AvText.Set(v.Num, AvNum.Fixed(m.Slot + 2, 0));
            Identity(c, m, out string callsign, out string type);
            AvText.Set(v.Name, callsign);
            AvText.Set(v.Type, type);
            string code = target == null ? null : target.definition != null && !string.IsNullOrEmpty(target.definition.code)
                ? target.definition.code : target.unitName;
            AvText.Set(v.Task, MemberLine.Task(m, code));
            string rail = WmcStyle.Rail(WingRows.State(m));
            v.Task.color = WmcState.Color(rail == "inert" || rail == "locked" ? "info" : rail);

            Color quiet = AvStyleHost.FuiInk("row-sub", AvTheme.Dim), ready = WmcState.Color("ready");
            var flags = (SnapshotFlags)m.Flags;
            string fuelRail = MemberLine.FuelRail(m.Flags);
            float fuel = WingRows.Fraction(m.Fuel), ammo = WingRows.Fraction(m.Ammo);
            AvText.Set(v.Fuel, (flags & SnapshotFlags.Bingo) != 0 ? "BINGO" : (flags & SnapshotFlags.Joker) != 0 ? "JOKER"
                : AvNum.Fixed(Mathf.RoundToInt(fuel * 100f), 0) + "%");
            v.Fuel.color = fuelRail == "ready" ? quiet : WmcState.Color(fuelRail);
            v.FuelBar.Set(fuel, fuelRail == "ready" ? ready : WmcState.Color(fuelRail));
            bool win = (m.Flags & (byte)SnapshotFlags.Winchester) != 0;
            AvText.Set(v.Ammo, win ? "WIN" : AvNum.Fixed(Mathf.RoundToInt(ammo * 100f), 0) + "%");
            v.Ammo.color = win ? WmcState.Color("danger") : quiet;
            v.AmmoBar.Set(ammo, win ? WmcState.Color("danger") : ready);
            bool dmg = (m.Flags & (byte)SnapshotFlags.Damaged) != 0;
            AvText.Set(v.Dmg, dmg ? "DMG" : "");
            v.Dmg.color = WmcState.Color("caution");
            Style(v);
        }

        private void Identity(WmcContext c, in SnapshotMember m, out string callsign, out string type)
        {
            callsign = WingRows.Number(m.Slot);
            type = WmcText.Unknown;
            Unit u = WmcContext.UnitOf(m.Id);
            AircraftDefinition def = u is Aircraft a ? a.definition : null;
            if (def != null && !string.IsNullOrEmpty(def.code)) type = def.code;
            string cs = u is Aircraft air && !c.Client ? WingPilotRoster.Of(air)?.Callsign : null;
            if (!string.IsNullOrEmpty(cs)) callsign = Cut(cs, 11);
        }
    }

    internal static class MemberLine
    {
        public static string Task(in SnapshotMember m, string targetCode)
        {
            var duty = (MemberDuty)m.Duty;
            if (duty == MemberDuty.Engaged && !string.IsNullOrEmpty(targetCode)) return "ATK " + targetCode;
            string state = WingRows.State(m);
            return duty == MemberDuty.Formation ? "FORM · " + state : state;
        }

        public static string FuelRail(byte flags)
        {
            var f = (SnapshotFlags)flags;
            return (f & SnapshotFlags.Bingo) != 0 ? "danger" : (f & SnapshotFlags.Joker) != 0 ? "armed" : "ready";
        }
    }

    internal static class WmcStyle
    {
        public static string Rail(string state)
        {
            switch (state)
            {
                case "FIGHT":
                case "DEFEND": return "danger";
                case "RTB":
                case "BEHIND":
                case "JOIN": return "armed";
                case "SLOT":
                case "HOLD":
                case "TRAIL": return "ready";
                case "GROUND":
                case "LANDED": return "locked";
                default: return "info";
            }
        }
    }

    internal static class ElementGroups
    {
        public static int Order(SnapshotMember[] rows, int count, int[] into)
        {
            for (int i = 0; i < count; i++) into[i] = i;

            for (int i = 1; i < count; i++)
            {
                int k = into[i], j = i - 1;
                while (j >= 0 && Before(rows[k], rows[into[j]]))
                {
                    into[j + 1] = into[j];
                    j--;
                }
                into[j + 1] = k;
            }
            return count;
        }

        private static bool Before(in SnapshotMember a, in SnapshotMember b) =>
            a.Element != b.Element ? a.Element < b.Element : a.Slot < b.Slot;
    }
}
