using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ai.Flight.Control;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Networking;
using BoscaliSummer.Features.Wing.Runtime;

namespace BoscaliSummer.Features.Wing.Presentation.Wmc;

internal sealed class WmcTactical : IWmcPage
{
    private const float FlashSeconds = 0.35f;

    private WmcWingTable table;
    private AvFlow flow;
    private int page, cueKey = int.MinValue, queueKey = int.MinValue, callCell = -1, alertCount = -1, alertKey = int.MinValue;
    private WmcContext last;
    private bool relayout, referenceOpen, helosShown, gridBuilt, reactOn = true;
    private readonly bool[] tableOpen = { true, false, false, false, false };
    private readonly List<uint> pickMembers = new List<uint>(WcSnapshot.MaxMembers);
    private float flashUntil;
    private readonly Alert[] alerts = new Alert[AlertList.Max];
    private string alertText, callBlocker, reactWhy;
    private AvRow cueRow;
    private AvControl here, cancel;
    private WmcCommandCard card;
    private WmcQueueLane queue;
    private AvButtons referenceToggle;
    private WmcLabeledButtons reactRow;
    private readonly AvControl[] grid = new AvControl[OrderGrid.Rows * OrderGrid.Columns], react = new AvControl[5];
    private readonly GridCell[] shownCells = new GridCell[OrderGrid.Rows * OrderGrid.Columns];
    private readonly string[] shownTips = new string[OrderGrid.Rows * OrderGrid.Columns];
    private readonly bool[] shownEnabled = new bool[OrderGrid.Rows * OrderGrid.Columns];
    private readonly int[] ledBits = new int[32];
    private readonly ConfirmGate dismissGate = new ConfirmGate(), queueGate = new ConfirmGate();
    private readonly StringBuilder lineText = new StringBuilder(96);
    private static readonly string[] LedWords = new string[16];

    static WmcTactical()
    {
        for (int bits = 0; bits < LedWords.Length; bits++)
        {
            string s = "";
            for (int e = 0; e < ElementRoster.MaxElements; e++) if ((bits & (1 << e)) != 0) s += ElementRoster.Letter(e);
            LedWords[bits] = s;
        }
    }

    public WmcWingTable Table => table;
    public string Hint => last != null && last.Client ? "Orders are host only for now."
        : last == null || last.Count == 0 ? ""
        : "SCOPE picks who: ALL, an element, or a flight-list row (shift adds). A profile sets how they fight.";
    public string Alert => alertText;

    public void Build(AvFlow pageFlow, AvTicker pageTicker, int index) { flow = pageFlow; BuildOrders(flow); }
    public void Shown(WmcContext c) { }

    public WmcWingTable BuildBand(RectTransform root)
    {
        table = new WmcWingTable(root);
        table.ElementPicked = PickElement; table.RowPicked = PickRow; table.SummaryPicked = ToggleTable;
        table.SupplyPicked = OpenSupply; table.CallPicked = CallFromRoster;
        return table;
    }

    public void RefreshBand(WmcContext c, int shownPage)
    {
        last = c; page = Mathf.Clamp(shownPage, 0, tableOpen.Length - 1);
        LaunchRequest draft = default;
        if (page == WmcTabs.Orders || c.Count == 0)
            callBlocker = c.CanOrder ? OrderExecutor.CallBlocker(c.Wing, out draft) : WmcPostureActions.Cannot(c);
        RefreshAlertList(c);
        table.FlashUntil = flashUntil;
        table.SeatsAllowed = table.ScopeAllowed = page != WmcTabs.Supply;
        table.SetMode(c.Count > 0, !tableOpen[page]);
        if (c.Count == 0) table.SetCallAvailability(c, callBlocker, draft);
        table.Refresh(c, AlertWord(out AvState alertAs), alertAs);
    }

    public void Refresh(WmcContext c)
    {
        last = c; RefreshOrders(c);
        if (!relayout) return;
        relayout = false; flow.RequestRelayout();
    }

    private void ToggleTable() { tableOpen[page] = !tableOpen[page]; table.SetMode(true, !tableOpen[page]); }

    private void PickElement(int e)
    {
        if (last == null) return;
        pickMembers.Clear();
        for (int i = 0; i < last.Count; i++) if (last.Rows[i].Element == e) pickMembers.Add(last.Rows[i].Id);
        if (pickMembers.Count > 0) last.Selection.SelectElement(e, pickMembers);
        last.Rescope();
    }

    private void PickRow(int index, bool shift)
    {
        uint id = table.IdAt(index);
        if (last == null || id == 0u) return;
        if (shift) last.Selection.Toggle(id); else last.Selection.SelectOnly(id);
        last.Rescope();
    }

    private void FlashScope() => flashUntil = WmcMotion.Reduced ? 0f : Time.unscaledTime + FlashSeconds;
    private void OpenSupply() => WmcPanel.Instance?.Show(WmcTabs.Supply);

    private string AlertLine(in Alert a, WmcContext c)
    {
        Unit u = WmcContext.UnitOf(a.Id);
        string callsign = u is Aircraft air && !c.Client ? WingPilotRoster.Of(air)?.Callsign : null;
        return AlertList.Word(a.Kind) + "  " + WingRows.Number(a.Slot) + (string.IsNullOrEmpty(callsign) ? "" : " " + callsign) + " · " + AlertList.Detail(a);
    }

    private string AlertWord(out AvState state)
    {
        if (alertCount <= 0) { state = AvState.Ready; return "ALL CLEAR"; }
        Alert a = alerts[0];
        state = a.Kind <= AlertKind.Damaged ? AvState.Danger : AvState.Caution;
        return AlertList.Word(a.Kind) + " " + WingRows.Number(a.Slot) + (alertCount > 1 ? " +" + AvNum.Fixed(alertCount - 1, 0) : "");
    }

    private void RefreshAlertList(WmcContext c)
    {
        alertCount = AlertList.Fill(c.Rows, c.Count, c.Client ? null : c.Wing?.Events, c.MissionTime, alerts);
        int key = alertCount > 0 && alerts[0].Kind <= AlertKind.Damaged ? AlertKeyOf(alerts[0]) : 0;
        if (key != alertKey) { alertKey = key; alertText = key != 0 ? AlertLine(alerts[0], c) : null; }
    }

    private static int AlertKeyOf(in Alert a) => (int)a.Kind * 1000003 + (int)(a.Id % 1000003u) + a.Slot * 7 + (int)a.Why * 131 + 1;

    private void BuildOrders(AvFlow f)
    {
        cueRow = f.Add(new AvRow(f.Content));
        here = cueRow.AddTrailing(new AvControl.Spec("HERE", Here)); here.Help = "Orbit or hold where the scope is now.";
        cancel = cueRow.AddTrailing(new AvControl.Spec("CANCEL", () => last?.Map.Disarm(), AvButtonStyle.Quiet)); cancel.Help = "Disarm the map order (Esc does too).";
        cueRow.Rect.gameObject.SetActive(false);
        referenceToggle = f.Buttons(new AvControl.Spec("SHOW COMMAND REFERENCE", ToggleReference, AvButtonStyle.Quiet, AvIcon.ChevronDown));
        referenceToggle.Controls[0].Cue = AvUiCue.Navigate;
        BuildGrid(f);
    }

    private void BuildGrid(AvFlow f)
    {
        card = f.Add(new WmcCommandCard(f.Content, PressCell));
        for (int k = 0; k < grid.Length; k++) grid[k] = card.Cells[k];
        SetGrid(false);
        var reactSpecs = new AvControl.Spec[react.Length];
        for (int i = 0; i < react.Length; i++) { int k = i; reactSpecs[i] = new AvControl.Spec(OrderGrid.React[i].Label, () => PressReact(k)); }
        reactRow = f.Add(new WmcLabeledButtons(f.Content, OrderGrid.ReactLabel, WmcState.Of(OrderGrid.ReactRail), reactSpecs));
        for (int i = 0; i < react.Length; i++) { react[i] = reactRow.Controls[i]; react[i].Help = OrderGrid.React[i].Tip; }
        queue = f.Add(new WmcQueueLane(f.Content, RunQueue, ClearQueue));
        queue.SetHint("SHIFT + MAP ORDER ADDS"); queue.Rect.gameObject.SetActive(false);
        queue.Run.Help = "Run the plan steps queued in this lane, element by element.";
        queue.Clear.Help = "Empty the queued plan (a running one stops first: press twice).";
        UpdateReference(true);
    }

    private void SetGrid(bool helos)
    {
        if (gridBuilt && helos == helosShown) return;
        gridBuilt = true; helosShown = helos;
        for (int r = 0; r < OrderGrid.Rows; r++)
            for (int col = 0; col < OrderGrid.Columns; col++)
            {
                int k = r * OrderGrid.Columns + col;
                GridCell cell = OrderGrid.At(r, col, helos);
                if (shownCells[k].Id == cell.Id) continue;
                shownCells[k] = cell;
                if (cell.Order == GridOrder.Call) callCell = k;
                shownTips[k] = null; card.SetFace(k, cell.Label, cell.Input);
                grid[k].SetStyle(cell.Order == GridOrder.Dismiss ? AvButtonStyle.Danger : AvButtonStyle.Default);
            }
    }

    private void PressCell(int k)
    {
        if (last == null) return;
        GridCell cell = shownCells[k];
        if (!cell.Built) return;
        WmcMotion.Punch(grid[k]);
        if (cell.Map != MapMode.Off) { if (last.Map.Mode == cell.Map) last.Map.Disarm(); else last.Map.Arm(last, cell.Map); return; }
        WmcUi.Order(last, () =>
        {
            WingScope scoped = last.Scope;
            switch (cell.Order)
            {
                case GridOrder.Detach: Detach(); break;
                case GridOrder.Dismiss:
                    if (!dismissGate.Press("dismiss", Time.unscaledTime)) { WingToast.Show("Release every wingman to the game's AI? Press DISMISS again"); return; }
                    WingCommands.Dismiss();
                    break;
                default: WingCommands.RunGrid(cell.Order, scoped); break;
            }
            FlashScope();
        });
    }

    private void PressReact(int i)
    {
        WmcMotion.Punch(react[i]);
        WmcUi.Order(last, () => { WingOrders.Run(new WingOrder { Kind = OrderKind.Maneuver, Number = OrderGrid.React[i].Number, Scope = last.Scope }); FlashScope(); });
    }

    private void Detach()
    {
        if (last.Scope.Kind == ScopeKind.Wing) { WingToast.Show("Select the wingmen to detach"); return; }
        if (!Centroid(out Vec3 c, out _)) return;
        Waypoint at = Waypoint.At(c.X, c.Z); at.Altitude = c.Y;
        WingOrders.Run(WingOrder.Tasked(WingTask.Orbit(at), last.Scope));
    }

    private void Here()
    {
        if (last == null) return;
        MapMode mode = last.Map.Mode;
        if (mode != MapMode.Orbit && mode != MapMode.Hold) return;
        WmcUi.Order(last, () =>
        {
            if (!Centroid(out Vec3 c, out Vec3 v)) return;
            Waypoint at = Waypoint.At(c.X, c.Z); at.Altitude = c.Y;
            WingTask task = mode == MapMode.Hold ? WingTask.Hold(at, Vec3.HeadingDeg(v)) : WingTask.Orbit(at);
            if (WingOrders.Run(WingOrder.Tasked(task, last.Scope)).Accepted) { last.Map.Disarm(); FlashScope(); }
        });
    }

    private bool Centroid(out Vec3 pos, out Vec3 vel)
    {
        pos = vel = Vec3.Zero;
        if (last?.Wing == null) return false;
        int n = 0;
        foreach (WingMember m in last.Wing.Members)
        {
            if (m.Released || !m.Alive || m.Aircraft == null) continue;
            int i = WingRows.IndexOf(last.Rows, last.Count, m.Aircraft.persistentID.Id);
            if (i < 0 || !last.InScope(last.Rows[i])) continue;
            pos += m.Last.Pos; vel += m.Last.Vel; n++;
        }
        if (n == 0) return false;
        pos *= 1f / n; vel *= 1f / n;
        return true;
    }

    private void RefreshOrders(WmcContext c)
    {
        if (c.Count > 0) referenceOpen = false;
        UpdateReference(c.Count == 0);
        RefreshCue(c);
        HelosInScope(c, out bool anyHelo, out bool allHelo, out bool heloInWing);
        SetGrid(allHelo);
        bool scoped = c.Scope.Kind != ScopeKind.Wing;
        ComputeLeds(c);
        for (int k = 0; k < grid.Length; k++)
        {
            GridCell cell = shownCells[k];
            bool availableType = heloInWing || allHelo || (cell.Order != GridOrder.Land && cell.Order != GridOrder.Cargo);
            card.SetShown(k, availableType && (c.Count > 0 || cell.Order != GridOrder.Call));
            string why = OrderGrid.Why(cell, c.CanOrder, c.Count, scoped, anyHelo);
            if (why == null && cell.Order == GridOrder.Call) why = callBlocker;
            bool on = why == null; string tip = why ?? cell.Tip;
            if (on != shownEnabled[k] || tip != shownTips[k]) { shownEnabled[k] = on; shownTips[k] = tip; grid[k].Interactable = on; grid[k].Help = tip; }
            grid[k].Latched = cell.Map != MapMode.Off ? c.Map.Mode == cell.Map
                : cell.Order == GridOrder.Ecm ? JammingInScope(c)
                : cell.Order == GridOrder.Dismiss && dismissGate.IsArmed("dismiss", Time.unscaledTime);
            card.SetLed(k, LedWords[ledBits[(int)cell.Order] & 15]);
        }
        RefreshReact(c); RefreshQueue(c);
    }

    private void ToggleReference() { if (last == null || last.Count > 0) return; referenceOpen = !referenceOpen; UpdateReference(true); flow.Relayout(); }

    private void UpdateReference(bool empty)
    {
        referenceToggle.SetShown(empty);
        AvControl toggle = referenceToggle.Controls[0];
        if (toggle.Latched != referenceOpen)
        {
            toggle.Latched = referenceOpen;
            toggle.Label = referenceOpen ? "HIDE COMMAND REFERENCE" : "SHOW COMMAND REFERENCE";
            toggle.SetIcon(referenceOpen ? AvIcon.ChevronUp : AvIcon.ChevronDown);
        }
        bool show = !empty || referenceOpen;
        card.SetShown(show); reactRow.SetShown(show);
    }

    private void CallFromRoster() { if (last != null && last.CanOrder && callBlocker == null && callCell >= 0) PressCell(callCell); }

    private void ComputeLeds(WmcContext c)
    {
        Array.Clear(ledBits, 0, ledBits.Length);
        for (int e = 0; e < ElementRoster.MaxElements; e++)
        {
            if (!c.HasElement(e)) continue;
            int bit = 1 << e;
            WingPlanner p = c.Wing != null && !c.Client && c.Wing.Roster.InUse(e) ? c.Wing.PlannerOf(e) : null;
            WingTask t = p != null && p.Active ? p.Current : null;
            GridOrder o = GridOrder.FormUp;
            if (t != null)
            {
                string word = AreaGuard.Word(t);
                switch (t.Kind)
                {
                    case TaskKind.Move: case TaskKind.Route: o = GridOrder.Move; break;
                    case TaskKind.Patrol: o = word == "SWEEP" ? GridOrder.Sweep : GridOrder.Patrol; break;
                    case TaskKind.Orbit: o = word == "CAP" ? GridOrder.Cap : GridOrder.Orbit; break;
                    case TaskKind.Hold: o = GridOrder.Hold; break;
                }
            }
            ledBits[(int)o] |= bit;
        }
        for (int i = 0; i < c.Count; i++)
        {
            var duty = (MemberDuty)c.Rows[i].Duty; int bit = 1 << (c.Rows[i].Element & 3);
            if (duty == MemberDuty.Recovering) ledBits[(int)GridOrder.Rtb] |= bit;
            else if (duty == MemberDuty.Engaged) ledBits[(int)GridOrder.Engage] |= bit;
        }
    }

    private void RefreshCue(WmcContext c)
    {
        MapMode mode = c.Map.Mode; bool armed = mode != MapMode.Off, showHere = armed && (mode == MapMode.Orbit || mode == MapMode.Hold);
        if (here.gameObject.activeSelf != showHere) here.gameObject.SetActive(showHere);
        if (cancel.gameObject.activeSelf != armed) cancel.gameObject.SetActive(armed);
        if (cueRow.Rect.gameObject.activeSelf != armed) { cueRow.Rect.gameObject.SetActive(armed); relayout = true; }
        int key = armed ? 1000 + (int)mode : 3000;
        if (key == cueKey) return;
        cueKey = key;
        if (armed) cueRow.Set(AvStates.Glyph(AvState.Caution) + WmcWords.Banner(mode), "", "", AvState.Caution);
        relayout = true;
    }

    private void RefreshReact(WmcContext c)
    {
        bool flying = false;
        for (int i = 0; i < c.Count && !flying; i++) flying = c.InScope(c.Rows[i]) && (MemberDuty)c.Rows[i].Duty == MemberDuty.Formation;
        bool on = c.CanOrder && flying;
        string why = !c.CanOrder ? "Orders are host only for now" : "Nobody in scope is flying in formation";
        if (on == reactOn && (on || ReferenceEquals(why, reactWhy))) return;
        reactOn = on; reactWhy = why;
        for (int i = 0; i < react.Length; i++) { react[i].Interactable = on; react[i].Help = on ? OrderGrid.React[i].Tip : why; }
    }

    private void RefreshQueue(WmcContext c)
    {
        WingPlans plans = c.CanOrder ? WingPlans.Instance : null;
        WingPlan plan = plans?.Plan; int steps = 0;
        if (plan != null) for (int l = 0; l < WingPlan.Lanes; l++) steps += plan.Steps[l].Count;
        bool show = plans != null && (steps > 0 || plans.Running);
        if (queue.Rect.gameObject.activeSelf != show) { queue.Rect.gameObject.SetActive(show); relayout = true; }
        if (!show) return;
        queue.Run.Interactable = steps > 0 && !plans.Running; queue.Clear.Interactable = steps > 0;
        int key = steps * 131 + (c.CanOrder ? 2 : 0) + (plans != null && plans.Running ? 4 : 0) + (plans != null && plans.Completed ? 8 : 0) + c.ScopeElement * 8191;
        PlanRunner runner = plans != null && (plans.Running || plans.Completed) ? plans.Runner : null;
        for (int e = 0; e < ElementRoster.MaxElements; e++)
        {
            if (!c.HasElement(e)) continue;
            WingPlanner p = c.Wing != null && !c.Client && c.Wing.Roster.InUse(e) ? c.Wing.PlannerOf(e) : null;
            key = key * 31 + (p != null && p.Active ? (int)p.Current.Kind + 1 : 0) + (plan != null ? plan.Steps[e].Count * 17 : 0);
            if (plan != null) for (int s = 0; s < plan.Steps[e].Count; s++) key = (key * 31 + (int)plan.Steps[e][s].Kind) * 7 + (runner != null ? (int)runner.State(e, s) : 0);
        }
        if (key == queueKey) return;
        queueKey = key; int line = 0;
        for (int e = 0; e < ElementRoster.MaxElements; e++) { if (!c.HasElement(e)) continue; queue.SetLine(line++, QueueLine(c, plans, e)); }
        for (int i = line; i < WmcQueueLane.Lines; i++) queue.SetLine(i, null);
        queue.SetCount(line); relayout = true;
    }

    private string QueueLine(WmcContext c, WingPlans plans, int e)
    {
        lineText.Length = 0;
        lineText.Append("<color=#").Append(ColorUtility.ToHtmlStringRGB(QueueColor(e))).Append('>').Append(ElementRoster.Letter(e)).Append("</color>  ");
        WingPlanner p = c.Wing != null && !c.Client && c.Wing.Roster.InUse(e) ? c.Wing.PlannerOf(e) : null;
        lineText.Append("NOW ").Append(p == null ? (e == 0 ? "FORM UP" : WmcText.Unknown)
            : !p.Active ? "FORM UP" : TaskCard.Short(p.Current, p.Leg, p.Lead != null ? p.Lead.Position : Vec3.Zero, p.Lead != null ? p.Lead.Speed : 0f));
        if (plans == null) return lineText.ToString();
        int shown = 0, hidden = 0;
        PlanRunner runner = plans.Running || plans.Completed ? plans.Runner : null;
        for (int s = 0; s < plans.Plan.Steps[e].Count; s++)
        {
            StepState st = runner != null ? runner.State(e, s) : StepState.Pending;
            if (st == StepState.Done || st == StepState.Skipped) continue;
            if (shown >= 3) { hidden++; continue; }
            lineText.Append(" → ").Append(PlanWords.Kind(plans.Plan.Steps[e][s].Kind)); shown++;
        }
        if (hidden > 0) lineText.Append(" +").Append(hidden);
        if (shown == 0) lineText.Append("  · NOTHING QUEUED");
        return lineText.ToString();
    }

    private static Color QueueColor(int e) =>
        e == 0 ? AvStyleHost.FuiColor("friendly", AvTheme.Friendly)
        : e == 1 ? AvStyleHost.FuiColor("caution", AvTheme.RailCaution)
        : e == 2 ? AvStyleHost.FuiColor("ready", AvTheme.RailReady) : AvStyleHost.FuiColor("info", AvTheme.RailInfo);

    private void RunQueue()
    {
        WingPlans plans = WingPlans.Instance;
        if (plans == null || plans.Running || last == null || !last.CanOrder) return;
        var errors = plans.Execute();
        WingToast.Show(errors != null && errors.Count > 0 ? "Plan: " + errors[0] : "Plan running");
        queueKey = int.MinValue;
    }

    private void ClearQueue()
    {
        WingPlans plans = WingPlans.Instance;
        if (plans == null || last == null || !last.CanOrder) return;
        if (plans.Running && !queueGate.Press("clear", Time.unscaledTime)) { WingToast.Show("CLEAR again to stop the running plan and drop it"); return; }
        plans.Clear(); queueKey = int.MinValue;
    }

    private static bool JammingInScope(WmcContext c)
    {
        if (c.Wing == null || c.Client) return false;
        foreach (WingMember m in c.Wing.Members)
        {
            if (float.IsNaN(m.JamUntil) || m.Aircraft == null) continue;
            int i = WingRows.IndexOf(c.Rows, c.Count, m.Aircraft.persistentID.Id);
            if (i >= 0 && c.InScope(c.Rows[i])) return true;
        }
        return false;
    }

    private static void HelosInScope(WmcContext c, out bool any, out bool all, out bool inWing)
    {
        any = all = inWing = false;
        if (c.Wing == null || c.Client) return;
        bool jets = false;
        foreach (WingMember m in c.Wing.Members)
        {
            if (m.Released || m.Aircraft == null) continue;
            bool helo = m.Profile != null && m.Profile.Class != AirframeClass.FixedWing;
            if (helo) inWing = true;
            int i = WingRows.IndexOf(c.Rows, c.Count, m.Aircraft.persistentID.Id);
            if (i < 0 || !c.InScope(c.Rows[i])) continue;
            if (helo) any = true; else jets = true;
        }
        all = any && !jets;
    }
}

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

        public Bar(RectTransform parent, string name) { Track = AvLay.Solid(parent, name + "Track", Color.clear); Fill = AvLay.Solid(parent, name + "Fill", Color.clear); }
        public void Place(float x, float y, float w, float h) { width = w; AvLay.Place(Track.rectTransform, x, y, w, h); AvLay.Place(Fill.rectTransform, x, y, Mathf.Round(w * value), h); }
        public void Set(float v, Color ink) { v = float.IsNaN(v) ? 0f : Mathf.Clamp01(v); Fill.color = ink; if (Mathf.Abs(v - value) < 0.004f) return; value = v; Fill.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, Mathf.Round(width * v)); }
        public void SetShown(bool on) { Track.gameObject.SetActive(on); Fill.gameObject.SetActive(on); }
    }

    private sealed class Cell
    {
        public AvFrame Frame; public Image Rail; public TMP_Text Num, Name, Type, Task, Fuel, Ammo, Dmg;
        public Bar FuelBar, AmmoBar; public uint Id; public int Key = int.MinValue, Element; public bool Selected, Styled, Hover, IsHead;
    }

    private readonly Cell[] heads = new Cell[MaxElements], rows = new Cell[MaxMembers];
    private readonly AvFrame sumFrame, headBack;
    private readonly TMP_Text fuelKey, fuelValue, ammoKey, ammoValue, sumAlert, sumAction;
    private readonly Bar fuelBar, ammoBar;
    private readonly TMP_Text[] headings;
    private readonly WmcScopeBar scopeBar;
    private readonly WmcRequisitionCard seats;
    private readonly int[] order = new int[MaxMembers], kind = new int[MaxMembers + MaxElements], which = new int[MaxMembers + MaxElements], perElement = new int[MaxElements];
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
        AvHit sh = AvHit.On(sumFrame); sh.Hover = h => { summaryHover = h; Restyle(); }; sh.Click = e => { if (collapsible) SummaryPicked?.Invoke(); };
        AvHelpTip.Attach(sumFrame.gameObject, "The wing's lowest fuel and ammunition and its worst problem. Click to show or hide the flight list.");
        fuelKey = Label("FuelKey", AvTextRole.Micro); fuelValue = Label("FuelValue", AvTextRole.DataStrong, TextAlignmentOptions.MidlineRight); fuelBar = new Bar(Rect, "Fuel");
        ammoKey = Label("AmmoKey", AvTextRole.Micro); ammoValue = Label("AmmoValue", AvTextRole.DataStrong, TextAlignmentOptions.MidlineRight); ammoBar = new Bar(Rect, "Ammo");
        fuelKey.text = "FUEL MIN"; ammoKey.text = "AMMO MIN";
        sumAlert = Label("Status", AvTextRole.Head); sumAction = Label("StripAction", AvTextRole.Micro, TextAlignmentOptions.MidlineRight);
        scopeBar = new WmcScopeBar(Rect, "SCOPE") { Parent = this }; scopeBar.Rect.gameObject.SetActive(false);
        headBack = AvFrame.Add(Rect, "HeadBack", default(AvChamfer)); headBack.raycastTarget = false;
        string[] words = { "#", "CALLSIGN", "TYPE", "TASK", "FUEL", "AMMO" };
        headings = new TMP_Text[words.Length];
        for (int i = 0; i < words.Length; i++) { headings[i] = Label("H" + words[i], AvTextRole.Micro, i >= 4 ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.MidlineLeft); headings[i].text = words[i]; }
        for (int e = 0; e < heads.Length; e++) heads[e] = MakeCell("Head" + e, true, e);
        for (int i = 0; i < rows.Length; i++) rows[i] = MakeCell("Row" + i, false, i);
        seats = new WmcRequisitionCard(Rect, () => CallPicked?.Invoke(), () => SupplyPicked?.Invoke()) { Parent = this };
        seats.Rect.gameObject.SetActive(false);
        Apply(); Restyle();
    }

    public AvControl SupplyButton => seats.Supply;
    public uint IdAt(int r) => r >= 0 && r < rows.Length ? rows[r].Id : 0u;
    public bool Collapsed => collapsed;

    public void SetMode(bool collapsibleTable, bool isCollapsed)
    {
        bool c = collapsibleTable && isCollapsed;
        if (collapsible == collapsibleTable && collapsed == c) return;
        collapsible = collapsibleTable; collapsed = c; Apply();
    }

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
        threatState = WmcState.Of(threat); fuelState = WmcState.Of(fuel); ammoState = WmcState.Of(ammo);
        fuelBar.Set(v.MinFuel, GaugeInk(fuelState)); ammoBar.Set(v.MinAmmo, GaugeInk(ammoState));
        fuelValue.color = ValueInk(fuelState); ammoValue.color = ValueInk(ammoState);
        statusShown = null; ShowStatus();
    }

    private static int Percent(float f) => float.IsNaN(f) ? -1 : Mathf.RoundToInt(f * 100f);
    private static string Value(string chip, string word) =>
        chip.StartsWith(word + " MIN ", StringComparison.Ordinal) ? chip.Substring(word.Length + 5)
        : chip.StartsWith(word + " ", StringComparison.Ordinal) ? chip.Substring(word.Length + 1) : chip;
    private static Color GaugeInk(AvState s) => s == AvState.Inert ? Color.clear : WmcState.Color(Rail(s));
    private static Color ValueInk(AvState s) => s == AvState.Ready || s == AvState.Inert ? AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary) : WmcState.Color(Rail(s));

    private void ShowStatus()
    {
        bool alert = alertState != AvState.Ready && !string.IsNullOrEmpty(alertWord);
        string word = alert ? alertWord : threatWord.Length > 0 ? threatWord : alertWord ?? "";
        AvState state = alert ? alertState : threatWord.Length > 0 ? threatState : alertState;
        sumAlert.color = WmcState.Color(Rail(state));
        if (ReferenceEquals(word, statusShown)) return;
        statusShown = word; AvText.Set(sumAlert, word);
    }

    private TMP_Text Label(string name, AvTextRole role, TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft) => WmcSheet.Text(Rect, name, role, align);

    private Cell MakeCell(string name, bool head, int index)
    {
        var c = new Cell { IsHead = head, Element = index };
        c.Frame = AvFrame.Add(Rect, name, default(AvChamfer));
        AvHit hit = AvHit.On(c.Frame); hit.Hover = h => { c.Hover = h; Style(c); };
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
            c.FuelBar = new Bar(Rect, name + "Fuel"); c.AmmoBar = new Bar(Rect, name + "Ammo");
        }
        SetCellShown(c, false, true);
        return c;
    }

    private static void SetCellShown(Cell c, bool on, bool force = false)
    {
        if (!force && c.Frame.gameObject.activeSelf == on) return;
        c.Frame.gameObject.SetActive(on); c.Rail.gameObject.SetActive(on); c.Num.gameObject.SetActive(on); c.Name.gameObject.SetActive(on); c.Task.gameObject.SetActive(on);
        if (c.IsHead) return;
        c.Type.gameObject.SetActive(on); c.Fuel.gameObject.SetActive(on); c.Ammo.gameObject.SetActive(on); c.Dmg.gameObject.SetActive(on);
        c.FuelBar.SetShown(on); c.AmmoBar.SetShown(on);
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

    private void Resize() { Changed(); Resized?.Invoke(); }
    private void SetHeadings(bool on) { if (headBack.gameObject.activeSelf == on) return; headBack.gameObject.SetActive(on); foreach (TMP_Text t in headings) t.gameObject.SetActive(on); }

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

    public override float Measure(float width) { measuredWidth = width; return ContentHeight(); }
    public override void Place(AvSlot s) { base.Place(s); Arrange(s.W); }

    private void Arrange(float width)
    {
        measuredWidth = width; float w = width, y = 0f;
        AvLay.Place(sumFrame.rectTransform, 0f, 0f, w, StripH);
        PlaceGauge(fuelKey, fuelValue, fuelBar, Pad); PlaceGauge(ammoKey, ammoValue, ammoBar, Pad + GaugeW + 14f);
        float statusX = Pad + 2f * GaugeW + 30f, actionW = collapsible ? ActionW : 0f;
        AvLay.Place(sumAlert.rectTransform, statusX, 0f, Mathf.Max(0f, w - statusX - Pad - actionW), StripH);
        AvLay.Place(sumAction.rectTransform, w - Pad - ActionW, 0f, ActionW, StripH);
        y += StripH;
        if (scopeOn) { y += RowGap; scopeBar.Place(new AvSlot(0f, y, w, ScopeH)); y += ScopeH; }
        if (collapsed) return;
        Columns(w, out float xNum, out float xName, out float xType, out float xTask, out float taskW, out float xFuel, out float xAmmo, out _);
        if (count > 0)
        {
            y += RowGap; AvLay.Place(headBack.rectTransform, 0f, y, w, HeadH);
            AvLay.Place(headings[0].rectTransform, xNum, y, NumW, HeadH); AvLay.Place(headings[1].rectTransform, xName, y, NameW, HeadH);
            AvLay.Place(headings[2].rectTransform, xType, y, TypeW, HeadH); AvLay.Place(headings[3].rectTransform, xTask, y, taskW, HeadH);
            AvLay.Place(headings[4].rectTransform, xFuel, y, BarW, HeadH); AvLay.Place(headings[5].rectTransform, xAmmo, y, BarW, HeadH);
            y += HeadH;
        }
        for (int i = 0; i < count; i++)
        {
            y += RowGap;
            if (kind[i] == KindHead) { PlaceHead(heads[which[i]], y, w); y += GroupH; }
            else { PlaceRow(rows[which[i]], y, w); y += RowH; }
        }
        if (seatsOn) seats.Place(new AvSlot(0f, y + Gap, w, seats.Measure(w)));
    }

    private static void PlaceGauge(TMP_Text key, TMP_Text value, Bar bar, float x)
    { AvLay.Place(key.rectTransform, x, 5f, 64f, 16f); AvLay.Place(value.rectTransform, x + 40f, 5f, GaugeW - 40f, 16f); bar.Place(x, 26f, GaugeW, 4f); }

    private static void Columns(float w, out float xNum, out float xName, out float xType, out float xTask, out float taskW, out float xFuel, out float xAmmo, out float xDmg)
    { xNum = Pad + 4f; xName = xNum + NumW + Gap; xType = xName + NameW + Gap; xTask = xType + TypeW + Gap; xDmg = w - Pad - DmgW; xAmmo = xDmg - Gap - BarW; xFuel = xAmmo - 10f - BarW; taskW = Mathf.Max(0f, xFuel - 8f - xTask); }

    private static void PlaceHead(Cell c, float y, float w)
    {
        AvLay.Place(c.Frame.rectTransform, 0f, y, w, GroupH); AvLay.Place(c.Rail.rectTransform, 0f, y, 3f, GroupH);
        float x = Pad + 4f; AvLay.Place(c.Num.rectTransform, x, y, NumW, GroupH); x += NumW + Gap;
        AvLay.Place(c.Name.rectTransform, x, y, 190f, GroupH); AvLay.Place(c.Task.rectTransform, x + 190f, y, Mathf.Max(0f, w - x - 190f - Pad), GroupH);
    }

    private static void PlaceRow(Cell c, float y, float w)
    {
        Columns(w, out float xNum, out float xName, out float xType, out float xTask, out float taskW, out float xFuel, out float xAmmo, out float xDmg);
        AvLay.Place(c.Frame.rectTransform, 0f, y, w, RowH); AvLay.Place(c.Rail.rectTransform, 0f, y, 3f, RowH);
        AvLay.Place(c.Num.rectTransform, xNum, y, NumW, RowH); AvLay.Place(c.Name.rectTransform, xName, y, NameW, RowH);
        AvLay.Place(c.Type.rectTransform, xType, y, TypeW, RowH); AvLay.Place(c.Task.rectTransform, xTask, y, taskW, RowH);
        AvLay.Place(c.Fuel.rectTransform, xFuel, y + 3f, BarW, 16f); c.FuelBar.Place(xFuel, y + 22f, BarW, 3f);
        AvLay.Place(c.Ammo.rectTransform, xAmmo, y + 3f, BarW, 16f); c.AmmoBar.Place(xAmmo, y + 22f, BarW, 3f);
        AvLay.Place(c.Dmg.rectTransform, xDmg, y, DmgW, RowH);
    }

    public override void Restyle()
    {
        AvStyle row = AvStyleHost.FuiStyle("row");
        sumFrame.Paint(summaryHover && collapsible ? AvTheme.SurfaceRaised : AvStyleHost.FuiColor("surface", AvTheme.Surface), AvStyleHost.FuiColor("hairline", AvTheme.Hairline));
        headBack.Paint(AvStyleHost.Resolve(row.Background, AvTheme.SurfaceInert), Color.clear);
        Color key = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
        foreach (TMP_Text t in headings) t.color = key; fuelKey.color = ammoKey.color = key;
        sumAction.color = AvStyleHost.FuiColor("info", AvTheme.RailInfo);
        Color track = AvStyleHost.FuiFill("gauge-track", AvTheme.Hairline);
        fuelBar.Track.color = ammoBar.Track.color = track;
        fuelBar.Fill.color = GaugeInk(fuelState); ammoBar.Fill.color = GaugeInk(ammoState);
        fuelValue.color = ValueInk(fuelState); ammoValue.color = ValueInk(ammoState);
        statusShown = null; ShowStatus(); scopeBar.Restyle();
        foreach (Cell c in heads) Style(c);
        foreach (Cell c in rows) { c.FuelBar.Track.color = c.AmmoBar.Track.color = track; c.Key = int.MinValue; Style(c); }
        seats.Restyle();
    }

    private static string Rail(AvState s) => s == AvState.Danger ? "danger" : s == AvState.Caution ? "caution" : s == AvState.Ready ? "ready" : s == AvState.Info ? "info" : "inert";
    private static Color ElementColor(int e) => e == 0 ? AvStyleHost.FuiColor("friendly", AvTheme.Friendly) : e == 1 ? AvStyleHost.FuiColor("caution", AvTheme.RailCaution) : e == 2 ? AvStyleHost.FuiColor("ready", AvTheme.RailReady) : AvStyleHost.FuiColor("info", AvTheme.RailInfo);

    private void Style(Cell c)
    {
        Color element = ElementColor(c.Element); bool flash = c.Selected && Time.unscaledTime < FlashUntil;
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
        if (alert != alertWord || alertAs != alertState) { alertWord = alert; alertState = alertAs; statusShown = null; }
        ShowStatus();
        for (int e = 0; e < perElement.Length; e++) perElement[e] = 0;
        for (int i = 0; i < c.Count; i++) if (c.Rows[i].Element < perElement.Length) perElement[c.Rows[i].Element]++;
        AvText.Set(sumAction, collapsed ? "LIST +" : "LIST −");
        bool wantScope = c.Count > 0 && ScopeAllowed;
        if (wantScope != scopeOn) { scopeOn = wantScope; scopeBar.Rect.gameObject.SetActive(wantScope); shown = -1; }
        if (wantScope) scopeBar.Refresh(c);
        SetHeadings(!collapsed && c.Count > 0);
        if (collapsed) { if (count != 0 || shown == -1) { count = 0; shown = 0; Arrange(measuredWidth); Resize(); } return; }
        ElementGroups.Order(c.Rows, c.Count, order);
        int n = 0, r = 0, lastElement = -1, shapeKey = 0;
        for (int k = 0; k < c.Count; k++)
        {
            int ri = order[k], e = c.Rows[ri].Element;
            if (e != lastElement) { lastElement = e; if (n < kind.Length && e < heads.Length) { kind[n] = KindHead; which[n++] = e; } }
            if (r < rows.Length && n < kind.Length) { kind[n] = KindRow; which[n++] = r; FillRow(rows[r], c.Rows[ri], c); r++; }
        }
        for (int i = 0; i < n; i++) if (kind[i] == KindHead) FillHead(heads[which[i]], which[i], c);
        for (int i = 0; i < n; i++) shapeKey = shapeKey * 31 + kind[i] * 8 + which[i];
        bool wantSeats = c.Count == 0 && SeatsAllowed;
        if (seats.Rect.gameObject.activeSelf != wantSeats) seats.Rect.gameObject.SetActive(wantSeats);
        seatsOn = wantSeats;
        Span<bool> headOn = stackalloc bool[MaxElements], rowOn = stackalloc bool[MaxMembers];
        for (int i = 0; i < n; i++) if (kind[i] == KindHead) headOn[which[i]] = true; else rowOn[which[i]] = true;
        for (int e = 0; e < heads.Length; e++) SetCellShown(heads[e], headOn[e]);
        for (int i = 0; i < rows.Length; i++) { SetCellShown(rows[i], rowOn[i]); if (!rowOn[i]) rows[i].Id = 0u; }
        int sig = (shapeKey * 7 + n + (wantSeats ? 1000003 : 0)) * 2 + (scopeOn ? 1 : 0) + 1;
        if (n != count || sig != shown) { count = n; shown = sig; Arrange(measuredWidth); Resize(); }
    }

    public void SetCallAvailability(WmcContext c, string reason, in LaunchRequest draft)
    {
        if (reason == null) { seats.Set(draft.Type.unitName, Credits.Price(draft.Price), "Launch from " + WingRequisition.NameOf(draft.Field), IconFactory.Aircraft(draft.Type), true); return; }
        seats.Set(c.Client ? (c.Stale ? "AWAITING HOST" : "NO WINGMEN") : "CALL UNAVAILABLE", "", c.Client ? "The host manages the wing." : reason, null, false);
    }

    private void FillHead(Cell h, int e, WmcContext c)
    {
        int members = perElement[e];
        WingPlanner p = c.Wing != null && !c.Client && c.Wing.Roster.InUse(e) ? c.Wing.PlannerOf(e) : null;
        string name = c.Wing != null && !c.Client ? c.Wing.Roster.Name(e) : ElementRoster.Letter(e);
        int eta = p != null && p.Active ? (int)(p.Lead != null && p.Lead.Speed > 1f ? p.Leg * 100000 + Mathf.RoundToInt(Time.unscaledTime) : p.Leg) : -1;
        bool inScope = c.Scope.Kind == ScopeKind.Element && c.Scope.Element == e;
        int key = members * 1000003 + eta * 31 + (p != null && p.Active ? (int)p.Current.Kind + 1 : 0) + (name?.GetHashCode() ?? 0) + (inScope ? 1 << 28 : 0);
        if (!h.Styled || h.Selected != inScope) { h.Styled = true; h.Selected = inScope; Style(h); }
        if (key == h.Key) return;
        h.Key = key; string letter = ElementRoster.Letter(e);
        AvText.Set(h.Num, letter);
        AvText.Set(h.Name, (string.IsNullOrEmpty(name) || name == letter ? "ELEMENT " + letter : letter + " · " + Cut(name, 9)) + " · " + AvNum.Fixed(members, 0) + " AC");
        AvText.Set(h.Task, p == null ? (e == 0 ? "FORM · on you" : WmcText.Unknown) : !p.Active ? (e == 0 ? "FORM · on you" : "FORM") : TaskCard.Short(p.Current, p.Leg, p.Lead != null ? p.Lead.Position : Vec3.Zero, p.Lead != null ? p.Lead.Speed : 0f));
        h.Task.color = AvStyleHost.FuiColor("info", AvTheme.RailInfo);
    }

    private static string Cut(string s, int n) => s.Length <= n ? s : s.Substring(0, n);

    private void FillRow(Cell v, in SnapshotMember m, WmcContext c)
    {
        if (v.Id != m.Id) { v.Id = m.Id; v.Key = int.MinValue; }
        bool selected = c.Selection.Contains(m.Id) || (c.Scope.Kind == ScopeKind.Element && c.Scope.Element == m.Element);
        bool flash = selected && Time.unscaledTime < FlashUntil;
        WingMember wm = c.CanOrder ? c.MemberOf(m.Id) : null;
        Unit target = wm == null ? null : wm.AssignedTarget != null ? wm.AssignedTarget : wm.StandingTarget;
        if (target != null && target.disabled) target = null;
        int key = m.Slot * 131 + m.Duty * 17 + m.Behaviour * 7 + m.Flags + m.Fuel * 1031 + m.Ammo * 7 + m.Phase * 3 + m.Err10
            + (target != null ? (int)(target.persistentID.Id % 1000003u) * 257 : 0) + (selected ? 1 << 28 : 0) + (flash ? 1 << 29 : 0);
        if (key == v.Key) return;
        v.Key = key; v.Styled = true; v.Selected = selected; v.Element = m.Element;
        AvText.Set(v.Num, AvNum.Fixed(m.Slot + 2, 0));
        Identity(c, m, out string callsign, out string type);
        AvText.Set(v.Name, callsign); AvText.Set(v.Type, type);
        string code = target == null ? null : target.definition != null && !string.IsNullOrEmpty(target.definition.code) ? target.definition.code : target.unitName;
        AvText.Set(v.Task, MemberLine.Task(m, code));
        string rail = WmcStyle.Rail(WingRows.State(m));
        v.Task.color = WmcState.Color(rail == "inert" || rail == "locked" ? "info" : rail);
        Color quiet = AvStyleHost.FuiInk("row-sub", AvTheme.Dim), ready = WmcState.Color("ready");
        var flags = (SnapshotFlags)m.Flags; string fuelRail = MemberLine.FuelRail(m.Flags);
        float fuel = WingRows.Fraction(m.Fuel), ammo = WingRows.Fraction(m.Ammo);
        AvText.Set(v.Fuel, (flags & SnapshotFlags.Bingo) != 0 ? "BINGO" : (flags & SnapshotFlags.Joker) != 0 ? "JOKER" : AvNum.Fixed(Mathf.RoundToInt(fuel * 100f), 0) + "%");
        v.Fuel.color = fuelRail == "ready" ? quiet : WmcState.Color(fuelRail);
        v.FuelBar.Set(fuel, fuelRail == "ready" ? ready : WmcState.Color(fuelRail));
        bool win = (m.Flags & (byte)SnapshotFlags.Winchester) != 0;
        AvText.Set(v.Ammo, win ? "WIN" : AvNum.Fixed(Mathf.RoundToInt(ammo * 100f), 0) + "%");
        v.Ammo.color = win ? WmcState.Color("danger") : quiet;
        v.AmmoBar.Set(ammo, win ? WmcState.Color("danger") : ready);
        AvText.Set(v.Dmg, (m.Flags & (byte)SnapshotFlags.Damaged) != 0 ? "DMG" : ""); v.Dmg.color = WmcState.Color("caution");
        Style(v);
    }

    private void Identity(WmcContext c, in SnapshotMember m, out string callsign, out string type)
    {
        callsign = WingRows.Number(m.Slot); type = WmcText.Unknown;
        Unit u = WmcContext.UnitOf(m.Id);
        AircraftDefinition def = u is Aircraft a ? a.definition : null;
        if (def != null && !string.IsNullOrEmpty(def.code)) type = def.code;
        string cs = u is Aircraft air && !c.Client ? WingPilotRoster.Of(air)?.Callsign : null;
        if (!string.IsNullOrEmpty(cs)) callsign = Cut(cs, 11);
    }
}

internal sealed class WmcCommandCard : AvPart
{
    public const int Count = OrderGrid.Rows * OrderGrid.Columns;
    public const float Gutter = 66f;
    private const float KeyH = 38f, Gap = 4f, CapW = 18f;
    private const int Rows = OrderGrid.Rows;

    public readonly AvControl[] Cells = new AvControl[Count];
    private readonly Image[] rails = new Image[Rows], leds = new Image[Count];
    private readonly AvFrame[] caps = new AvFrame[Count];
    private readonly TMP_Text[] keys = new TMP_Text[Count], marks = new TMP_Text[Count], ledText = new TMP_Text[Count], rowTags = new TMP_Text[Rows];
    private readonly float[] ledWidth = new float[Count];
    private float cellWidth;

    public WmcCommandCard(RectTransform parent, Action<int> press)
    {
        Rect = AvLay.Child(parent, "CommandCard");
        for (int r = 0; r < Rows; r++)
        {
            rowTags[r] = WmcSheet.Text(Rect, "RowTag" + r, AvTextRole.Head, TextAlignmentOptions.MidlineLeft); rowTags[r].text = OrderGrid.RowLabels[r];
            rails[r] = AvLay.Solid(Rect, "GroupRail" + r, Color.clear);
        }
        for (int k = 0; k < Count; k++)
        {
            int i = k;
            AvControl cell = Cells[k] = AvControl.Make(Rect, new AvControl.Spec("", () => press(i)));
            cell.SingleLine(); cell.SetLabelInsets(CapW + 10f, 0f, 4f, 0f); cell.Bracket = 0f;
            RectTransform r = cell.Rect;
            caps[k] = AvFrame.Add(r, "KeyCap", default(AvChamfer)); caps[k].raycastTarget = false;
            keys[k] = WmcSheet.Text(r, "Key", AvTextRole.DataStrong, TextAlignmentOptions.Center);
            marks[k] = WmcSheet.Text(r, "Input", AvTextRole.Micro, TextAlignmentOptions.MidlineRight); AvText.Size(marks[k], AvTypeScale.Floor);
            leds[k] = AvLay.Solid(r, "Led", Color.clear); ledText[k] = WmcSheet.Text(r, "LedText", AvTextRole.Micro, TextAlignmentOptions.Center);
            leds[k].gameObject.SetActive(false); ledText[k].gameObject.SetActive(false);
        }
        Restyle();
    }

    public override float Measure(float width) => Rows * KeyH + (Rows - 1) * Gap;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        float w = cellWidth = AvFlowMath.ColumnWidth(s.W - Gutter, OrderGrid.Columns, Gap);
        for (int r = 0; r < Rows; r++) { float y = r * (KeyH + Gap); AvLay.Place(rails[r].rectTransform, 0f, y, 3f, KeyH); AvLay.Place(rowTags[r].rectTransform, 9f, y, Gutter - 11f, KeyH); }
        float capY = (KeyH - CapW) * 0.5f;
        for (int k = 0; k < Count; k++)
        {
            int r = k / OrderGrid.Columns, c = k % OrderGrid.Columns;
            AvLay.Place(Cells[k].Rect, Gutter + c * (w + Gap), r * (KeyH + Gap), w, KeyH);
            AvLay.Place(caps[k].rectTransform, 6f, capY, CapW, CapW); AvLay.Place(keys[k].rectTransform, 6f, capY, CapW, CapW);
            PlaceLed(k); AvLay.Place(marks[k].rectTransform, w - 40f, KeyH - 16f, 36f, 15f);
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
        if (leds[k].gameObject.activeSelf != on) { leds[k].gameObject.SetActive(on); ledText[k].gameObject.SetActive(on); }
        if (!on) return;
        AvText.Set(ledText[k], letters);
        float lw = 8f + 7f * letters.Length;
        if (Mathf.Abs(lw - ledWidth[k]) < 0.5f) return;
        ledWidth[k] = lw; PlaceLed(k);
    }

    private void PlaceLed(int k) { float lw = Mathf.Max(15f, ledWidth[k]), x = cellWidth - lw - 2f; AvLay.Place(leds[k].rectTransform, x, 2f, lw, 11f); AvLay.Place(ledText[k].rectTransform, x, 0f, lw, 15f); }
    public void SetShown(int k, bool on) { if (Cells[k].gameObject.activeSelf != on) Cells[k].gameObject.SetActive(on); }

    public override void Restyle()
    {
        Color hint = AvStyleHost.FuiInk("row-sub", AvTheme.Dim), ink = AvStyleHost.FuiColor("ground", AvTheme.TextInk);
        Color cap = AvStyleHost.FuiColor("surface-inert", AvTheme.SurfaceInert), capEdge = AvStyleHost.FuiColor("hairline", AvTheme.Hairline);
        for (int r = 0; r < Rows; r++)
        {
            Color rail = WmcState.Color(OrderGrid.RowRail(r)); rails[r].color = rail;
            rowTags[r].color = OrderGrid.RowRail(r) == "inert" ? hint : rail;
            for (int c = 0; c < OrderGrid.Columns; c++) Cells[r * OrderGrid.Columns + c].Accent = OrderGrid.RowRail(r) == "inert" ? (Color?)null : rail;
        }
        for (int k = 0; k < Count; k++)
        {
            Cells[k].Restyle(); caps[k].Paint(cap, capEdge); keys[k].color = AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary);
            marks[k].color = hint; leds[k].color = AvStyleHost.FuiColor("select", AvTheme.Accent); ledText[k].color = ink;
        }
    }
}

internal sealed class WmcScopeBar : AvPart
{
    private const float KeyW = 56f, TextW = 132f, AllW = 48f, ChipMax = 104f, ChipGap = 3f, Inset = 12f, ButtonH = 24f;
    private readonly AvFrame frame;
    private readonly TMP_Text key, scopeText;
    private readonly AvControl allChip;
    private readonly AvControl[] elementChips = new AvControl[ElementRoster.MaxElements];
    private readonly bool[] chipInUse = new bool[ElementRoster.MaxElements];
    private readonly string[] chipNames = new string[ElementRoster.MaxElements];
    private readonly List<uint> members = new List<uint>();
    private int scopeKey = int.MinValue, used;
    private string scopeLabelShown;
    private float width, height = AvGridTokens.Row;
    private WmcContext last;

    public WmcScopeBar(RectTransform parent, string keyText)
    {
        Rect = AvLay.Child(parent, "ScopeBar"); frame = WmcDraw.FillFrame(Rect);
        key = WmcSheet.Text(Rect, "Key", AvTextRole.Label, TextAlignmentOptions.MidlineLeft, keyText);
        scopeText = WmcSheet.Text(Rect, "Scope", AvTextRole.Label, TextAlignmentOptions.MidlineLeft);
        allChip = AvControl.Make(Rect, new AvControl.Spec("ALL", PickAll)); allChip.Help = "Orders go to the whole wing.";
        for (int e = 0; e < elementChips.Length; e++)
        { int k = e; elementChips[e] = AvControl.Make(Rect, new AvControl.Spec(ElementRoster.Letter(e), () => PickElement(k))); elementChips[e].gameObject.SetActive(false); }
        Restyle();
    }

    public override float Measure(float w) => 30f;

    public override void Place(AvSlot slot)
    {
        base.Place(slot); width = slot.W; height = slot.H;
        AvLay.Place(key.rectTransform, Inset, 0f, KeyW, height);
        AvLay.Place(scopeText.rectTransform, Inset + KeyW, 0f, TextW, height);
        AvLay.Place(allChip.Rect, AllX, (height - ButtonH) * 0.5f, AllW, ButtonH);
        PlaceChips();
    }

    private float AllX => Inset + KeyW + TextW + 4f;

    public override void Restyle()
    {
        AvStyle row = AvStyleHost.FuiStyle("row");
        frame.Paint(AvStyleHost.Resolve(row.Background, AvTheme.SurfaceInert), row.Border.HasValue ? AvStyleHost.Resolve(row.Border, Color.clear) : Color.clear);
        key.color = AvStyleHost.FuiInk("row-sub", AvTheme.Dim); scopeText.color = AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary);
        allChip.Restyle(); foreach (AvControl c in elementChips) c.Restyle();
    }

    private void PickAll() { if (last == null) return; last.Selection.Clear(); last.Rescope(); }

    public void PickElement(int e)
    {
        if (last == null) return;
        members.Clear();
        for (int i = 0; i < last.Count; i++) if (last.Rows[i].Element == e) members.Add(last.Rows[i].Id);
        if (members.Count > 0) last.Selection.SelectElement(e, members);
        last.Rescope();
    }

    public void Refresh(WmcContext c)
    {
        last = c;
        int inScope = Count(c), k = (int)c.Scope.Kind * 100000 + c.ScopeElement * 10000 + inScope * 100 + c.Selection.Count;
        if (k != scopeKey || !ReferenceEquals(scopeLabelShown, c.ScopeLabel))
        { scopeKey = k; scopeLabelShown = c.ScopeLabel; AvText.Set(scopeText, WmcWords.ScopeText(c.ScopeLabel, inScope)); }
        allChip.Latched = c.Scope.Kind == ScopeKind.Wing;
        bool changed = false; int n = 0;
        for (int e = 0; e < elementChips.Length; e++)
        {
            bool present = c.HasElement(e);
            string name = present && c.Wing != null && !c.Client ? c.Wing.Roster.Name(e) : ElementRoster.Letter(e);
            if (present != chipInUse[e] || !string.Equals(name, chipNames[e], StringComparison.Ordinal)) changed = true;
            chipInUse[e] = present; chipNames[e] = name; if (present) n++;
        }
        if (changed) { used = n; PlaceChips(); }
        for (int e = 0; e < elementChips.Length; e++) if (chipInUse[e]) elementChips[e].Latched = c.Scope.Kind == ScopeKind.Element && c.Scope.Element == e;
    }

    private void PlaceChips()
    {
        if (width <= 0f) return;
        float start = AllX + AllW + ChipGap, end = width - 4f;
        float w = used > 0 ? Mathf.Min(ChipMax, (end - start - ChipGap * (used - 1)) / used) : 0f;
        int k = 0;
        for (int e = 0; e < elementChips.Length; e++)
        {
            AvControl chip = elementChips[e];
            if (chip.gameObject.activeSelf != chipInUse[e]) chip.gameObject.SetActive(chipInUse[e]);
            if (!chipInUse[e]) continue;
            AvLay.Place(chip.Rect, start + k * (w + ChipGap), (height - ButtonH) * 0.5f, w, ButtonH);
            string letter = ElementRoster.Letter(e), name = chipNames[e];
            string full = !string.IsNullOrEmpty(name) && name != letter ? letter + " · " + name : letter;
            chip.Label = full.Length * 6.5f <= w - 12f ? full : letter; chip.Help = "Orders go to element " + full + ".";
            k++;
        }
    }

    public static int Count(WmcContext c)
    {
        switch (c.Scope.Kind)
        {
            case ScopeKind.Members: return c.Scope.Members?.Length ?? 0;
            case ScopeKind.Element: int n = 0; for (int i = 0; i < c.Count; i++) if (c.Rows[i].Element == c.Scope.Element) n++; return n;
            default: return c.Count;
        }
    }
}

internal static class WmcQueue
{
    public static bool TryKind(MapClick click, out PlanKind kind)
    {
        switch (click)
        {
            case MapClick.Move: kind = PlanKind.Move; return true;
            case MapClick.Orbit: kind = PlanKind.Orbit; return true;
            case MapClick.Cap: kind = PlanKind.Cap; return true;
            case MapClick.Sweep: kind = PlanKind.Sweep; return true;
            case MapClick.Land: kind = PlanKind.Land; return true;
            case MapClick.Cargo: kind = PlanKind.Cargo; return true;
            default: kind = PlanKind.Move; return false;
        }
    }

    public static void Append(WmcContext c, PlanKind kind, GlobalPosition point, float radius)
    {
        WingPlans plans = WingPlans.Instance;
        if (c == null || !c.CanOrder || plans == null) { WingToast.Show(c != null && c.Client ? "WMC: orders are host only for now" : "Wing Command is not ready"); return; }
        if (plans.Running) { WingToast.Show("The plan is running: CLEAR on ORDERS · QUEUE stops it before you add steps"); return; }
        Waypoint at = Waypoint.At(point.x, point.z);
        float r = (kind == PlanKind.Cap || kind == PlanKind.Sweep) && radius > 0f ? AreaGuard.Clamp(radius) : 0f;
        var step = new PlanStep { Kind = kind, Points = new[] { at }, Radius = r };
        if (kind == PlanKind.Orbit || kind == PlanKind.Cap || kind == PlanKind.Sweep) { step.End = PlanEnd.Time; step.EndSeconds = 300f; }
        int lane = c.ScopeElement; plans.ForgetRun();
        if (!plans.Plan.Add(lane, step)) { WingToast.Show("Lane " + ElementRoster.Letter(lane) + " is full (12 steps)"); return; }
        WingToast.Show("Queued " + PlanWords.Kind(kind) + " on " + ElementRoster.Letter(lane) + " (" + plans.Plan.Steps[lane].Count + "): RUN starts the queue");
    }
}

internal sealed class WmcQueueLane : AvPart
{
    public const int Lines = ElementRoster.MaxElements;
    private const float Pad = 6f, HeadH = 24f, LineH = 17f;
    private readonly AvFrame frame;
    private readonly TMP_Text title, hint;
    private readonly TMP_Text[] lines = new TMP_Text[Lines];
    public readonly AvControl Run, Clear;
    private int shownLines;

    public WmcQueueLane(RectTransform parent, Action run, Action clear)
    {
        Rect = AvLay.Child(parent, "QueueLane"); frame = WmcDraw.FillFrame(Rect, AvChamfer.Diagonal(6f));
        title = WmcSheet.Text(Rect, "Title", AvTextRole.Micro, TextAlignmentOptions.MidlineLeft, "QUEUE");
        hint = WmcSheet.Text(Rect, "Hint", AvTextRole.ProseSmall, TextAlignmentOptions.MidlineLeft);
        Run = AvControl.Make(Rect, new AvControl.Spec("RUN", run, AvButtonStyle.Quiet));
        Clear = AvControl.Make(Rect, new AvControl.Spec("CLEAR", clear, AvButtonStyle.Quiet));
        foreach (AvControl b in new[] { Run, Clear }) b.SingleLine();
        for (int i = 0; i < Lines; i++)
        {
            lines[i] = AvText.Make(Rect, "Lane" + i, AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineLeft);
            lines[i].richText = true; AvText.Fit(lines[i], false); lines[i].gameObject.SetActive(false);
        }
        Restyle();
    }

    public override float Measure(float width) => Pad + HeadH + shownLines * LineH + Pad;

    public override void Place(AvSlot s)
    {
        base.Place(s); float y = Pad, bw = 50f;
        AvLay.Place(title.rectTransform, Pad + 2f, y, 52f, HeadH);
        AvLay.Place(Clear.Rect, s.W - Pad - 56f, y + 2f, 56f, HeadH - 4f);
        AvLay.Place(Run.Rect, s.W - Pad - 56f - 3f - bw, y + 2f, bw, HeadH - 4f);
        AvLay.Place(hint.rectTransform, Pad + 58f, y, s.W - Pad - 56f - 3f - (bw + 3f) - Pad - 58f, HeadH);
        y += HeadH;
        for (int i = 0; i < Lines; i++) { AvLay.Place(lines[i].rectTransform, Pad + 2f, y, s.W - 2f * Pad - 4f, LineH); y += LineH; }
    }

    public void SetHint(string text) => AvText.Set(hint, text);
    public void SetLine(int i, string text) { bool on = text != null; if (lines[i].gameObject.activeSelf != on) lines[i].gameObject.SetActive(on); if (on) AvText.Set(lines[i], text); }
    public void SetCount(int n) { if (n == shownLines) return; shownLines = n; Changed(); }

    public override void Restyle()
    {
        WmcDraw.PaintCard(frame, "row", AvTheme.SurfaceInert);
        title.color = AvStyleHost.FuiColor("info", AvTheme.RailInfo); hint.color = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
        foreach (TMP_Text t in lines) t.color = AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary);
        Run.Restyle(); Clear.Restyle();
    }
}

internal sealed class WmcRequisitionCard : AvPart
{
    private const float Padding = 14f, Gap = 8f, IconSize = 50f, ButtonHeight = 42f;
    private readonly AvFrame frame;
    private readonly Image icon;
    private readonly TMP_Text title, price, detail;
    private float placedWidth;

    public AvControl Call { get; }
    public AvControl Supply { get; }

    public WmcRequisitionCard(RectTransform parent, Action call, Action supply)
    {
        Rect = AvLay.Child(parent, "RequisitionCard"); frame = WmcDraw.FillFrame(Rect, AvChamfer.Diagonal(6f)); frame.raycastTarget = false;
        icon = AvLay.Solid(Rect, "AirframeIcon", Color.white); icon.preserveAspect = true; icon.enabled = false;
        title = AvText.Make(Rect, "Airframe", AvTextRole.Headline, "", TextAlignmentOptions.TopLeft, true);
        price = AvText.Make(Rect, "Quote", AvTextRole.DataStrong, "", TextAlignmentOptions.MidlineRight, true); AvText.Size(price, AvTypeScale.Of(AvTextRole.Title).Size);
        detail = AvText.Make(Rect, "LaunchFieldOrBlocker", AvTextRole.Prose, "", TextAlignmentOptions.TopLeft, true); AvText.Size(detail, 16f);
        Call = AvControl.Make(Rect, new AvControl.Spec("CALL", call, AvButtonStyle.Primary)); Call.SetLabelRole(AvTextRole.Title);
        Call.Help = "Call one wingman using your current supply selection."; Call.gameObject.SetActive(false);
        Supply = AvControl.Make(Rect, new AvControl.Spec("OPEN SUPPLY", supply, AvButtonStyle.Primary)); Supply.SetLabelRole(AvTextRole.Title);
        Supply.Help = "View available aircraft, pilots, bases and equipment.";
        Restyle();
    }

    public void Set(string airframe, string quote, string locationOrReason, Sprite silhouette, bool ready)
    {
        bool changed = AvText.Set(title, airframe) | AvText.Set(price, quote) | AvText.Set(detail, locationOrReason);
        if (icon.sprite != silhouette) { icon.sprite = silhouette; icon.enabled = silhouette != null; changed = true; }
        if (Call.gameObject.activeSelf != ready) { Call.gameObject.SetActive(ready); Supply.SetStyle(ready ? AvButtonStyle.Default : AvButtonStyle.Primary); changed = true; }
        if (!changed) return;
        if (placedWidth > 0f) Layout(placedWidth, true);
        Changed();
    }

    public override float Measure(float width) => Layout(width, false);
    public override void Place(AvSlot slot) { base.Place(slot); placedWidth = slot.W; Layout(slot.W, true); }

    private float Layout(float width, bool place)
    {
        float inner = Mathf.Max(1f, width - 2f * Padding);
        bool showIcon = icon.sprite != null && inner >= 300f;
        float inset = showIcon ? IconSize + Gap : 0f, textWidth = Mathf.Max(1f, inner - inset);
        float priceWidth = Mathf.Min(AvText.Width(price) + 2f, textWidth * 0.45f);
        bool hasQuote = price.text.Length > 0, stackQuote = hasQuote && textWidth < 190f;
        float titleWidth = hasQuote && !stackQuote ? textWidth - priceWidth - Gap : textWidth;
        float titleHeight = Mathf.Max(28f, AvText.Height(title, titleWidth));
        float quoteHeight = hasQuote ? Mathf.Max(22f, AvText.Height(price, stackQuote ? textWidth : priceWidth)) : 0f;
        float headingHeight = stackQuote ? titleHeight + quoteHeight : Mathf.Max(titleHeight, quoteHeight);
        float detailHeight = Mathf.Max(20f, AvText.Height(detail, textWidth));
        float summaryHeight = Mathf.Max(showIcon ? IconSize : 0f, headingHeight + 3f + detailHeight);
        float actionY = Padding + summaryHeight + 12f, buttonWidth = Call.gameObject.activeSelf ? (inner - Gap) * 0.5f : inner;
        float buttonHeight = Mathf.Max(ButtonHeight, Supply.PreferredHeight(buttonWidth));
        if (place)
        {
            icon.enabled = showIcon;
            if (showIcon) AvLay.Place(icon.rectTransform, Padding, Padding + (summaryHeight - IconSize) * 0.5f, IconSize, IconSize);
            float left = Padding + inset;
            AvLay.Place(title.rectTransform, left, Padding, titleWidth, titleHeight);
            AvLay.Place(price.rectTransform, stackQuote ? left : width - Padding - priceWidth, stackQuote ? Padding + titleHeight : Padding,
                stackQuote ? textWidth : priceWidth, stackQuote ? quoteHeight : headingHeight);
            AvLay.Place(detail.rectTransform, left, Padding + headingHeight + 3f, textWidth, detailHeight);
            if (Call.gameObject.activeSelf) AvLay.Place(Call.Rect, Padding, actionY, buttonWidth, buttonHeight);
            AvLay.Place(Supply.Rect, width - Padding - buttonWidth, actionY, buttonWidth, buttonHeight);
        }
        return actionY + buttonHeight + Padding;
    }

    public override void Restyle()
    { WmcDraw.PaintCard(frame, "card", AvTheme.Surface); title.color = AvInk.Ink; price.color = AvInk.State(AvState.Ready); icon.color = AvInk.Ink; detail.color = AvInk.Dim; Call.Restyle(); Supply.Restyle(); }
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
    { var f = (SnapshotFlags)flags; return (f & SnapshotFlags.Bingo) != 0 ? "danger" : (f & SnapshotFlags.Joker) != 0 ? "armed" : "ready"; }
}

internal static class WmcStyle
{
    public static string Rail(string state) =>
        state == "FIGHT" || state == "DEFEND" ? "danger"
        : state == "RTB" || state == "BEHIND" || state == "JOIN" ? "armed"
        : state == "SLOT" || state == "HOLD" || state == "TRAIL" ? "ready"
        : state == "GROUND" || state == "LANDED" ? "locked" : "info";
}

internal static class ElementGroups
{
    public static int Order(SnapshotMember[] rows, int count, int[] into)
    {
        for (int i = 0; i < count; i++) into[i] = i;
        for (int i = 1; i < count; i++)
        {
            int k = into[i], j = i - 1;
            while (j >= 0 && Before(rows[k], rows[into[j]])) { into[j + 1] = into[j]; j--; }
            into[j + 1] = k;
        }
        return count;
    }

    private static bool Before(in SnapshotMember a, in SnapshotMember b) => a.Element != b.Element ? a.Element < b.Element : a.Slot < b.Slot;
}
