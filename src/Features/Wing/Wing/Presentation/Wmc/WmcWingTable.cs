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
    internal sealed class WmcWingTable : AvPart
    {
        public const int MaxMembers = WcSnapshot.MaxMembers, MaxElements = ElementRoster.MaxElements;
        private const float RowH = 27f, HeadH = 21f, SumH = 30f, Pad = 6f, Gap = 4f, RowGap = 1f;
        private const float NumW = 24f, NameW = 98f, TypeW = 44f, FuelW = 40f, AmmoW = 34f, DmgW = 36f;
        private const int KindHead = 0, KindRow = 1;

        private sealed class Cell
        {
            public AvFrame Frame;
            public Image Rail;
            public TMP_Text Num, Name, Type, Task, Fuel, Ammo, Dmg;
            public uint Id;
            public int Key = int.MinValue;
            public bool Selected, Styled, Hover;
            public bool IsHead;
            public int Element;
        }

        private readonly Cell[] heads = new Cell[MaxElements];
        private readonly Cell[] rows = new Cell[MaxMembers];
        private readonly AvFrame sumFrame, headBack;
        private readonly TMP_Text sumWing, sumElements, sumAlert, sumAction;
        private readonly TMP_Text hAll, hName, hType, hTask, hFuel, hAmmo, hDmg;
        private readonly TMP_Text[] headings;
        private readonly AvFrame allHit;
        private readonly WmcRequisitionCard seats;
        private readonly int[] order = new int[MaxMembers];
        private readonly int[] kind = new int[MaxMembers + MaxElements], which = new int[MaxMembers + MaxElements];
        private readonly int[] perElement = new int[MaxElements];
        private int count, shown = -1;
        private bool collapsed, collapsible, seatsOn, allLatched, summaryHover;
        private float measuredWidth = AvTokens.PanelWidth - 16f;
        private string alertWord;
        private AvState alertState = AvState.Ready;
        private WmcContext last;

        public Action AllPicked, SummaryPicked, SupplyPicked, CallPicked;
        public Action<int> ElementPicked;
        public Action<int, bool> RowPicked;

        public float FlashUntil;

        public WmcWingTable(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "WingTable");
            sumFrame = AvFrame.Add(Rect, "Summary", default(AvChamfer));
            AvHit sh = AvHit.On(sumFrame);
            sh.Hover = h => { summaryHover = h; Restyle(); };
            sh.Click = e => SummaryPicked?.Invoke();
            AvHelpTip.Attach(sumFrame.gameObject, "Show or hide the flight list. Orders go to the scope it outlines.");
            sumWing = Label("SumWing", AvTextRole.Label);
            sumElements = Label("SumElements", AvTextRole.Label);
            sumAlert = Label("SumAlert", AvTextRole.Label, TextAlignmentOptions.MidlineRight);
            sumAction = Label("SumAction", AvTextRole.Micro, TextAlignmentOptions.MidlineRight);
            headBack = AvFrame.Add(Rect, "HeadBack", default(AvChamfer));
            headBack.raycastTarget = false;
            allHit = AvFrame.Add(Rect, "AllHit", default(AvChamfer));
            AvHit ah = AvHit.On(allHit);
            ah.Click = e => AllPicked?.Invoke();
            AvHelpTip.Attach(allHit.gameObject, "Orders go to the whole wing.");
            hAll = Label("HAll", AvTextRole.Micro);
            hName = Label("HName", AvTextRole.Micro);
            hType = Label("HType", AvTextRole.Micro);
            hTask = Label("HTask", AvTextRole.Micro);
            hFuel = Label("HFuel", AvTextRole.Micro);
            hAmmo = Label("HAmmo", AvTextRole.Micro, TextAlignmentOptions.MidlineRight);
            hDmg = Label("HDmg", AvTextRole.Micro);
            hAll.text = "ALL";
            hName.text = "CALLSIGN";
            hType.text = "TYPE";
            hTask.text = "TASK";
            hFuel.text = "FUEL";
            hAmmo.text = "AMMO";
            hDmg.text = "DMG";
            headings = new[] { hAll, hName, hType, hTask, hFuel, hAmmo, hDmg };
            for (int e = 0; e < heads.Length; e++) heads[e] = MakeCell("Head" + e, true, e);
            for (int i = 0; i < rows.Length; i++) rows[i] = MakeCell("Row" + i, false, i);
            seats = new WmcRequisitionCard(Rect, () => CallPicked?.Invoke(), () => SupplyPicked?.Invoke()) { Parent = this };
            seats.Rect.gameObject.SetActive(false);

            Apply();
            Restyle();
        }

        public AvControl SupplyButton => seats.Supply;
        private AvControl CallButton => seats.Call;
        public uint IdAt(int r) => r >= 0 && r < rows.Length ? rows[r].Id : 0u;
        public bool Collapsed => collapsed;
        private int shownRows, shownHeads;

        public void SetMode(bool collapsibleTable, bool isCollapsed)
        {
            bool c = collapsibleTable && isCollapsed;
            if (collapsible == collapsibleTable && collapsed == c) return;
            collapsible = collapsibleTable;
            collapsed = c;
            Apply();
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
            c.Num = Label(name + "Num", head ? AvTextRole.Label : AvTextRole.DataSmall, TextAlignmentOptions.MidlineLeft);
            c.Name = Label(name + "Name", head ? AvTextRole.Micro : AvTextRole.Label);
            c.Task = Label(name + "Task", head ? AvTextRole.Micro : AvTextRole.Micro);
            if (!head)
            {
                c.Type = Label(name + "Type", AvTextRole.Micro);
                c.Fuel = Label(name + "Fuel", AvTextRole.DataSmall, TextAlignmentOptions.MidlineRight);
                c.Ammo = Label(name + "Ammo", AvTextRole.DataSmall, TextAlignmentOptions.MidlineRight);
                c.Dmg = Label(name + "Dmg", AvTextRole.Micro);
            }
            SetCellShown(c, false);
            return c;
        }

        private static void SetCellShown(Cell c, bool on)
        {
            if (c.Frame.gameObject.activeSelf == on) return;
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
        }

        private void Apply()
        {
            sumFrame.gameObject.SetActive(collapsible);
            sumWing.gameObject.SetActive(collapsible);
            sumElements.gameObject.SetActive(collapsible);
            sumAlert.gameObject.SetActive(collapsible);
            sumAction.gameObject.SetActive(collapsible);
            bool full = !collapsed;
            SetHeadings(full && last != null && last.Count > 0);
            if (!full)
            {
                foreach (Cell c in heads) SetCellShown(c, false);
                foreach (Cell c in rows) SetCellShown(c, false);
                if (seats.Rect.gameObject.activeSelf) seats.Rect.gameObject.SetActive(false);
            }
            if (last != null) Refresh(last, alertWord, alertState);
            Changed();
        }

        private void SetHeadings(bool on)
        {
            if (headBack.gameObject.activeSelf == on) return;
            headBack.gameObject.SetActive(on);
            allHit.gameObject.SetActive(on);
            foreach (TMP_Text t in headings) t.gameObject.SetActive(on);
        }

        private float ContentHeight()
        {
            float h = collapsible ? SumH + RowGap : 0f;
            if (collapsed) return Mathf.Max(0f, h - RowGap);
            if (count > 0) h += HeadH + RowGap;
            for (int i = 0; i < count; i++) h += RowH + RowGap;
            if (seatsOn) h += seats.Measure(measuredWidth) + RowGap;
            return Mathf.Max(0f, h - RowGap);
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
            if (collapsible)
            {
                AvLay.Place(sumFrame.rectTransform, 0f, y, w, SumH);
                AvLay.Place(sumWing.rectTransform, Pad + 4f, y, 112f, SumH);
                AvLay.Place(sumElements.rectTransform, Pad + 120f, y, 100f, SumH);
                AvLay.Place(sumAction.rectTransform, w - Pad - 96f, y, 96f, SumH);
                AvLay.Place(sumAlert.rectTransform, Pad + 224f, y, w - Pad - 96f - Pad - 224f - Gap, SumH);
                y += SumH + RowGap;
            }
            if (collapsed) return;
            AvLay.Place(headBack.rectTransform, 0f, y, w, HeadH);
            float x = Pad + 4f;
            AvLay.Place(allHit.rectTransform, 0f, y, NumW + Pad + 4f, HeadH);
            AvLay.Place(hAll.rectTransform, x, y, NumW, HeadH);
            x += NumW + Gap;
            AvLay.Place(hName.rectTransform, x, y, NameW, HeadH);
            x += NameW + Gap;
            AvLay.Place(hType.rectTransform, x, y, TypeW, HeadH);
            x += TypeW + Gap;
            float taskW = w - x - Pad - FuelW - AmmoW - DmgW - 3f * Gap;
            AvLay.Place(hTask.rectTransform, x, y, taskW, HeadH);
            x += taskW + Gap;
            AvLay.Place(hFuel.rectTransform, x, y, FuelW, HeadH);
            x += FuelW + Gap;
            AvLay.Place(hAmmo.rectTransform, x, y, AmmoW, HeadH);
            x += AmmoW + Gap;
            AvLay.Place(hDmg.rectTransform, x, y, DmgW, HeadH);
            if (count > 0) y += HeadH + RowGap;
            for (int i = 0; i < count; i++)
            {
                if (kind[i] == KindHead) PlaceHead(heads[which[i]], y, w);
                else PlaceRow(rows[which[i]], y, w);
                y += RowH + RowGap;
            }
            if (seatsOn)
            {
                float h = seats.Measure(w);
                seats.Place(new AvSlot(0f, y, w, h));
            }
        }

        private static void PlaceFrame(Cell c, float y, float w)
        {
            AvLay.Place(c.Frame.rectTransform, 0f, y, w, RowH);
            AvLay.Place(c.Rail.rectTransform, 0f, y, 2f, RowH);
        }

        private void PlaceHead(Cell c, float y, float w)
        {
            PlaceFrame(c, y, w);
            float x = Pad + 4f;
            AvLay.Place(c.Num.rectTransform, x, y, NumW, RowH);
            x += NumW + Gap;
            AvLay.Place(c.Name.rectTransform, x, y, NameW + Gap + TypeW, RowH);
            x += NameW + Gap + TypeW + Gap;
            AvLay.Place(c.Task.rectTransform, x, y, w - x - Pad, RowH);
        }

        private void PlaceRow(Cell c, float y, float w)
        {
            PlaceFrame(c, y, w);
            float x = Pad + 4f;
            AvLay.Place(c.Num.rectTransform, x, y, NumW, RowH);
            x += NumW + Gap;
            AvLay.Place(c.Name.rectTransform, x, y, NameW, RowH);
            x += NameW + Gap;
            AvLay.Place(c.Type.rectTransform, x, y, TypeW, RowH);
            x += TypeW + Gap;
            float taskW = w - x - Pad - FuelW - AmmoW - DmgW - 3f * Gap;
            AvLay.Place(c.Task.rectTransform, x, y, taskW, RowH);
            x += taskW + Gap;
            AvLay.Place(c.Fuel.rectTransform, x, y, FuelW, RowH);
            x += FuelW + Gap;
            AvLay.Place(c.Ammo.rectTransform, x, y, AmmoW, RowH);
            x += AmmoW + Gap;
            AvLay.Place(c.Dmg.rectTransform, x, y, DmgW, RowH);
        }

        public override void Restyle()
        {
            AvStyle row = AvStyleHost.FuiStyle("row");
            Color inert = AvStyleHost.Resolve(row.Background, AvTheme.SurfaceInert);
            sumFrame.Paint(summaryHover ? AvTheme.SurfaceRaised : AvStyleHost.FuiColor("surface", AvTheme.Surface),
                row.Border.HasValue ? AvStyleHost.Resolve(row.Border, Color.clear) : Color.clear);
            headBack.Paint(inert, Color.clear);
            allHit.Paint(Color.clear, Color.clear);
            Color key = AvStyleHost.FuiColor("info", AvTheme.RailInfo);
            foreach (TMP_Text t in headings) t.color = key;
            Color name = AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary);
            sumWing.color = name;
            sumElements.color = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
            sumAction.color = key;
            sumAlert.color = WmcState.Color(Rail(alertState));
            foreach (Cell c in heads) Style(c);
            foreach (Cell c in rows) Style(c);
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
            Color rail = ElementColor(c.Element);
            if (!c.IsHead) rail = rail.WithAlpha(0.55f);
            bool flash = c.Selected && Time.unscaledTime < FlashUntil;
            Color surface = AvStyleHost.FuiColor(c.IsHead ? "surface" : "surface-inert", c.IsHead ? AvTheme.Surface : AvTheme.SurfaceInert);
            Color select = AvStyleHost.FuiColor("select", AvTheme.Accent);
            Color back = c.Selected ? Color.Lerp(surface, select, flash ? 0.34f : c.IsHead ? 0.2f : 0.16f) : c.Hover ? Color.Lerp(surface, Color.white, 0.07f) : surface;
            Color border = c.Selected && c.IsHead ? select : c.Hover ? AvStyleHost.FuiColor("frame", AvTheme.Frame) : Color.clear;
            c.Frame.Paint(back, border);
            c.Rail.color = rail;
            Color name = AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary);
            Color sub = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
            c.Num.color = c.IsHead ? rail : sub;
            c.Name.color = name;
            if (!c.IsHead)
            {
                c.Type.color = sub;
            }
        }

        public void Refresh(WmcContext c, string alert, AvState alertAs)
        {
            last = c;
            if (c.Count == 0) alert = "";
            if (alert != alertWord || alertAs != alertState)
            {
                alertWord = alert;
                alertState = alertAs;
                AvText.Set(sumAlert, alert);
                sumAlert.color = WmcState.Color(Rail(alertAs));
            }
            for (int e = 0; e < perElement.Length; e++) perElement[e] = 0;
            for (int i = 0; i < c.Count; i++)
                if (c.Rows[i].Element < perElement.Length) perElement[c.Rows[i].Element]++;
            string letters = "";
            for (int e = 0; e < perElement.Length; e++)
                if (perElement[e] > 0) letters += (letters.Length > 0 ? " · " : "") + ElementRoster.Letter(e) + " " + perElement[e];
            AvText.Set(sumWing, "FLIGHT LIST · " + c.Count);
            AvText.Set(sumElements, letters);
            AvText.Set(sumAction, collapsed ? "SHOW +" : "HIDE −");
            SetHeadings(!collapsed && c.Count > 0);
            allLatched = c.Scope.Kind == ScopeKind.Wing;
            hAll.color = allLatched ? AvStyleHost.FuiColor("select", AvTheme.Accent) : AvStyleHost.FuiColor("info", AvTheme.RailInfo);
            if (collapsed)
            {
                if (count != 0) { count = 0; Changed(); }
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

            bool wantSeats = c.Count == 0;
            if (seats.Rect.gameObject.activeSelf != wantSeats) seats.Rect.gameObject.SetActive(wantSeats);
            seatsOn = wantSeats;

            int hn = 0, rn = 0;
            Span<bool> headOn = stackalloc bool[MaxElements];
            Span<bool> rowOn = stackalloc bool[MaxMembers];
            for (int i = 0; i < n; i++)
            {
                if (kind[i] == KindHead) { headOn[which[i]] = true; hn++; }
                else { rowOn[which[i]] = true; rn++; }
            }
            for (int e = 0; e < heads.Length; e++) SetCellShown(heads[e], headOn[e]);
            for (int i = 0; i < rows.Length; i++)
            {
                SetCellShown(rows[i], rowOn[i]);
                if (!rowOn[i]) rows[i].Id = 0u;
            }
            shownHeads = hn;
            shownRows = rn;
            int sig = shapeKey * 7 + n + (wantSeats ? 1000003 : 0);
            if (n != count || sig != shown)
            {
                count = n;
                shown = sig;
                Arrange(measuredWidth);
                Changed();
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
            if (!v.Styled || v.Selected != selected || flash)
            {
                v.Styled = true;
                v.Selected = selected;
            }
            v.Element = m.Element;
            AvText.Set(v.Num, AvNum.Fixed(m.Slot + 2, 0));
            Identity(c, m, out string callsign, out string type);
            AvText.Set(v.Name, callsign);
            AvText.Set(v.Type, type);
            string code = target == null ? null : target.definition != null && !string.IsNullOrEmpty(target.definition.code)
                ? target.definition.code : target.unitName;
            AvText.Set(v.Task, MemberLine.Task(m, code));
            string state = WingRows.State(m);
            v.Task.color = WmcState.Color(selected ? "live" : WmcStyle.Rail(state) == "inert" ? "info" : WmcStyle.Rail(state));

            var flags = (SnapshotFlags)m.Flags;
            string fuelRail = MemberLine.FuelRail(m.Flags);
            AvText.Set(v.Fuel, (flags & SnapshotFlags.Bingo) != 0 ? "BINGO" : (flags & SnapshotFlags.Joker) != 0 ? "JOKER"
                : AvNum.Fixed(Mathf.RoundToInt(WingRows.Fraction(m.Fuel) * 100f), 0) + "%");
            v.Fuel.color = fuelRail == "ready" ? AvStyleHost.FuiInk("row-sub", AvTheme.Dim) : WmcState.Color(fuelRail);
            bool win = (m.Flags & (byte)SnapshotFlags.Winchester) != 0;
            AvText.Set(v.Ammo, win ? "WIN" : AvNum.Fixed(Mathf.RoundToInt(WingRows.Fraction(m.Ammo) * 100f), 0) + "%");
            v.Ammo.color = win ? WmcState.Color("danger") : AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
            bool dmg = (m.Flags & (byte)SnapshotFlags.Damaged) != 0;
            AvText.Set(v.Dmg, dmg ? "DMG" : "—");
            v.Dmg.color = dmg ? WmcState.Color("caution") : AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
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
