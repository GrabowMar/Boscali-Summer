using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ai.Flight.Control;
using BoscaliSummer.Core.Ai.Flight.Game;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Runtime;

namespace BoscaliSummer.Features.Wing.Presentation;

/// <summary>
/// The Wing panel's ORDERS tab: runs the command card, evasive REACT buttons, order queue and Skywell resupply, greys out
/// orders with the reason, and picks which wingman alert to show.
/// </summary>
internal sealed class WmcTactical : IWmcPage
{
    private const float FlashSeconds = 0.35f;
    private static readonly AvIcon[] ReactIcons =
    {
        AvIcon.ArrowLeft, AvIcon.ArrowRight, AvIcon.ArrowUp, AvIcon.ChartArrows, AvIcon.Line,
    };

    private WmcWingTable table;
    private AvFlow flow;
    private int page, cueKey = int.MinValue, queueKey = int.MinValue, callCell = -1, alertCount = -1, alertKey = int.MinValue;
    private WmcContext last;
    private bool relayout, helosShown, gridBuilt, reactOn = true;
    private readonly bool[] tableOpen = { false, false, false, false, false };
    private readonly List<uint> pickMembers = new List<uint>(WcSnapshot.MaxMembers);
    private float flashUntil;
    private readonly Alert[] alerts = new Alert[AlertList.Max];
    private string alertText, callBlocker, reactWhy;
    private WmcArmedAlert armedAlert;
    private AvCard noWingCard;
    private WmcCommandCard card;
    private WmcQueueLane queue;
    private AvButtons skywell;
    private WmcLabeledButtons reactRow;
    private readonly AvControl[] grid = new AvControl[OrderGrid.Rows * OrderGrid.Columns], react = new AvControl[5];
    private readonly GridCell[] shownCells = new GridCell[OrderGrid.Rows * OrderGrid.Columns];
    private readonly string[] shownTips = new string[OrderGrid.Rows * OrderGrid.Columns];
    private readonly bool[] shownEnabled = new bool[OrderGrid.Rows * OrderGrid.Columns];
    private readonly int[] ledBits = new int[32];
    private readonly ConfirmGate dismissGate = new ConfirmGate(), queueGate = new ConfirmGate();
    private readonly StringBuilder lineText = new StringBuilder(96);
    private int elementMask, elementCount;
    public string Hint => last != null && last.Client ? "Orders are host only for now." : "";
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
        table.SeatsAllowed = page == WmcTabs.Orders;
        table.ScopeAllowed = page != WmcTabs.Supply;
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

    private void FlashScope() =>
        flashUntil = (AvMotion.ReducedMotion || (WingSettings.Instance != null && WingSettings.Instance.ReduceMotion.Value)) ? 0f : Time.unscaledTime + FlashSeconds;
    private void OpenSupply() => WmcPanel.Instance?.Show(WmcTabs.Supply);

    private string AlertLine(in Alert a, WmcContext c)
    {
        Unit u = WmcContext.UnitOf(a.Id);
        string callsign = u is Aircraft air && !c.Client ? WingPilotRoster.Of(air)?.Callsign : null;
        return AlertList.Word(a.Kind) + "  " + WingRows.Number(a.Slot) + (string.IsNullOrEmpty(callsign) ? "" : " " + callsign) + " · " + AlertList.Detail(a);
    }

    private string AlertWord(out AvState state)
    {
        if (alertCount <= 0) { state = AvState.Ready; return MfdStrings.Wing.AllClear; }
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
        armedAlert = f.Add(new WmcArmedAlert(f.Content, Here, () => last?.Map.Disarm()));
        armedAlert.Rect.gameObject.SetActive(false);
        skywell = f.Buttons(new AvControl.Spec(MfdStrings.Overlays.WingSkywellResupply, PressSkywell, AvButtonStyle.Default, AvIcon.Truck));
        skywell.SetShown(false);
        noWingCard = f.Add(new AvCard(f.Content, f.Ticker, f.Inner, brackets: true));
        noWingCard.SetHighlight(AvInk.Hairline.WithAlpha(0.65f), AvInk.Select.WithAlpha(0.85f));
        MfdPlateArt wingArt = AvLay.Child(noWingCard.Rect, "WingPlate").gameObject.AddComponent<MfdPlateArt>();
        if (MfdPlates.Apply(wingArt, MfdPlate.Flight))
        {
            wingArt.color = MfdPlates.Tint(background: true).WithAlpha(0.35f);
            wingArt.rectTransform.anchorMin = new Vector2(1f, 0f);
            wingArt.rectTransform.anchorMax = new Vector2(1f, 1f);
            wingArt.rectTransform.pivot = new Vector2(1f, 0.5f);
            wingArt.rectTransform.sizeDelta = new Vector2(96f, -4f);
            wingArt.rectTransform.anchoredPosition = new Vector2(-2f, 0f);
        }
        AvNote emptyNote = noWingCard.Flow.Add(new AvNote(noWingCard.Flow.Content, AvTextRole.Head));
        emptyNote.Set(MfdStrings.Wing.WmcNoWingTitle);
        AvNote emptyHint = noWingCard.Flow.Add(new AvNote(noWingCard.Flow.Content, AvTextRole.ProseSmall));
        emptyHint.Set(MfdStrings.Wing.WmcNoWingHint);
        BuildGrid(f);
    }

    private void PressSkywell()
    {
        if (last == null || !last.CanOrder) return;
        WmcUi.Order(last, () =>
        {
            bool cancel = skywell.Controls[0].Latched;
            WingOrders.Run(cancel ? WingOrder.Of(OrderKind.SkywellCancel) : WingOrder.Of(OrderKind.SkywellRearm, last.Scope));
        });
    }

    private void BuildGrid(AvFlow f)
    {
        card = f.Add(new WmcCommandCard(f.Content, PressCell));
        for (int k = 0; k < grid.Length; k++) grid[k] = card.Cells[k];
        SetGrid(false);
        var reactSpecs = new AvControl.Spec[react.Length];
        for (int i = 0; i < react.Length; i++) { int k = i; reactSpecs[i] = new AvControl.Spec(OrderGrid.React[i].Label, () => PressReact(k), AvButtonStyle.Default, ReactIcons[i]); }
        reactRow = f.Add(new WmcLabeledButtons(f.Content, OrderGrid.ReactLabel, reactSpecs));
        for (int i = 0; i < react.Length; i++)
        {
            react[i] = reactRow.Controls[i];
            if (react[i].Glyph != null)
            {
                react[i].Glyph.rectTransform.anchoredPosition = new Vector2(6f, 0f);
                react[i].SetLabelInsets(21f, 0f, 5f, 0f);
            }
        }
        queue = f.Add(new WmcQueueLane(f.Content, RunQueue, ClearQueue));
        queue.Rect.gameObject.SetActive(false);
        card.SetShown(false); reactRow.SetShown(false);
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
                shownTips[k] = null; card.SetFace(k, cell.Label, cell.Input, IconFor(cell.Order), cell.Order == GridOrder.Dismiss);
                grid[k].SetStyle(cell.Order == GridOrder.Dismiss ? AvButtonStyle.Danger : AvButtonStyle.Default);
                grid[k].SetRadius(0f);
                card.SyncIconColor(k);
            }
    }

    private static AvIcon IconFor(GridOrder order) => order switch
    {
        GridOrder.Attack => AvIcon.Crosshair,
        GridOrder.MyTarget => AvIcon.Target,
        GridOrder.Splash => AvIcon.Burst,
        GridOrder.Engage => AvIcon.Swords,
        GridOrder.Break => AvIcon.ArrowBackUp,
        GridOrder.ClearSix => AvIcon.Shield,
        GridOrder.Ecm => AvIcon.WaveSine,
        GridOrder.FormUp => AvIcon.Formation,
        GridOrder.Move => AvIcon.FlightPath,
        GridOrder.Orbit => AvIcon.Refresh,
        GridOrder.Hold => AvIcon.Anchor,
        GridOrder.Patrol => AvIcon.Radar2,
        GridOrder.Cap => AvIcon.Plane,
        GridOrder.Sweep => AvIcon.RadarDish,
        GridOrder.Scout => AvIcon.Eye,
        GridOrder.Escort => AvIcon.ShieldLock,
        GridOrder.Rtb => AvIcon.Runway,
        GridOrder.Refit => AvIcon.Bolt,
        GridOrder.Land => AvIcon.ArrowDown,
        GridOrder.Cargo => AvIcon.Truck,
        GridOrder.TakeOff => AvIcon.ArrowUp,
        GridOrder.Rescue => AvIcon.Parachute,
        GridOrder.Detach => AvIcon.Unlink,
        GridOrder.Call => AvIcon.Radio,
        GridOrder.Bogey => AvIcon.Hostile,
        GridOrder.Dismiss => AvIcon.X,
        _ => AvIcon.None,
    };

    private void PressCell(int k)
    {
        if (last == null) return;
        GridCell cell = shownCells[k];
        if (!cell.Built) return;
        if (cell.Map != MapMode.Off) { if (last.Map.Mode == cell.Map) last.Map.Disarm(); else last.Map.Arm(last, cell.Map); return; }
        WmcUi.Order(last, () =>
        {
            WingScope scoped = last.Scope;
            switch (cell.Order)
            {
                case GridOrder.Detach: Detach(); break;
                case GridOrder.Dismiss:
                    if (!dismissGate.Press("dismiss", Time.unscaledTime)) { WingToast.Show(MfdStrings.Wing.ReleaseEveryWingmanToTheGameS); return; }
                    WingCommands.Dismiss();
                    break;
                default: WingCommands.RunGrid(cell.Order, scoped); break;
            }
            FlashScope();
        });
    }

    private void PressReact(int i)
    {
        WmcUi.Order(last, () => { WingOrders.Run(new WingOrder { Kind = OrderKind.Maneuver, Number = OrderGrid.React[i].Number, Scope = last.Scope }); FlashScope(); });
    }

    private void Detach()
    {
        if (last.Scope.Kind == ScopeKind.Wing) { WingToast.Show(MfdStrings.Wing.SelectTheWingmenToDetach); return; }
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
        bool showGrid = c.Count > 0;
        if (card.Shown != showGrid) { card.SetShown(showGrid); reactRow.SetShown(showGrid); relayout = true; }
        if (noWingCard != null && noWingCard.Shown == showGrid) { noWingCard.SetShown(!showGrid); relayout = true; }
        bool booked = WingRosterState.WingOrders.SkywellActive;
        skywell.SetShown(c.CanOrder && (booked || (WingRosterState.WingOrders.SkywellAvailable && !AircraftCapabilityState.Skywell.Carried)));
        AvControl button = skywell.Controls[0];
        button.Latched = booked;
        button.Label = booked ? "Skywell  /  cancel" : "Skywell  /  resupply";
        RefreshCue(c);
        if (!showGrid) { RefreshQueue(c); return; }
        HelosInScope(c, out bool anyHelo, out bool allHelo, out bool heloInWing);
        SetGrid(allHelo);
        bool scoped = c.Scope.Kind != ScopeKind.Wing;
        ComputeLeds(c);
        for (int k = 0; k < grid.Length; k++)
        {
            GridCell cell = shownCells[k];
            bool availableType = heloInWing || allHelo || (cell.Order != GridOrder.Land && cell.Order != GridOrder.Cargo);
            card.SetShown(k, c.Count > 0 || cell.Order != GridOrder.Call);
            string why = OrderGrid.Why(cell, c.CanOrder, c.Count, scoped, anyHelo);
            if (why == null && cell.Order == GridOrder.Call) why = callBlocker;
            bool on = why == null; string tip = why ?? cell.Tip;
            if (on != shownEnabled[k] || tip != shownTips[k])
            {
                shownEnabled[k] = on; shownTips[k] = tip;
                grid[k].Interactable = on;
                AvTip.Set(grid[k].Rect, tip);
            }
            bool mapArmed = cell.Map != MapMode.Off && c.Map.Mode == cell.Map;
            bool ecmOn = cell.Order == GridOrder.Ecm && JammingInScope(c);
            bool dismissArmed = cell.Order == GridOrder.Dismiss && dismissGate.IsArmed("dismiss", Time.unscaledTime);
            grid[k].Armed = mapArmed || dismissArmed;
            grid[k].Latched = mapArmed || ecmOn || dismissArmed;
            card.SyncIconColor(k);
            int activeMask = on && availableType ? (ledBits[(int)cell.Order] != 0 ? ledBits[(int)cell.Order] : elementMask) : 0;
            card.SetDots(k, elementCount, elementMask, activeMask, on && availableType);
        }
        RefreshReact(c); RefreshQueue(c);
    }

    private void CallFromRoster() { if (last != null && last.CanOrder && callBlocker == null && callCell >= 0) PressCell(callCell); }

    private void ComputeLeds(WmcContext c)
    {
        Array.Clear(ledBits, 0, ledBits.Length);
        elementMask = 0; elementCount = 0;
        for (int e = 0; e < ElementRoster.MaxElements; e++)
        {
            if (!c.HasElement(e)) continue;
            int bit = 1 << e;
            elementMask |= bit; elementCount++;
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
        AvBind.Active(armedAlert.Here, showHere);
        AvBind.Active(armedAlert.Cancel, armed);
        if (AvBind.Active(armedAlert.Rect, armed)) relayout = true;
        int key = armed ? 1000 + (int)mode : 3000;
        if (key == cueKey) return;
        cueKey = key;
        if (armed) armedAlert.Set(MfdStrings.Wing.Armed(TitleWord(MapOrders.Label(mode))), ArmedDetail(mode));
        relayout = true;
    }

    private static string TitleWord(string s) => string.IsNullOrEmpty(s) ? "" : char.ToUpperInvariant(s[0]) + (s.Length > 1 ? s.Substring(1).ToLowerInvariant() : "");

    private static string ArmedDetail(MapMode mode)
    {
        switch (mode)
        {
            case MapMode.Attack: return "RMB enemy · SHIFT+RMB add target · ESC cancel";
            case MapMode.Route: return "RMB map to drop waypoints · ESC cancel";
            case MapMode.Cap:
            case MapMode.Sweep: return "RMB click/drag area · SHIFT+RMB queue · ESC cancel";
            default: return "RMB point on map · SHIFT+RMB queue · ESC cancel";
        }
    }

    private void RefreshReact(WmcContext c)
    {
        bool flying = false;
        for (int i = 0; i < c.Count && !flying; i++) flying = c.InScope(c.Rows[i]) && (MemberDuty)c.Rows[i].Duty == MemberDuty.Formation;
        bool on = c.CanOrder && flying;
        string why = !c.CanOrder ? "Orders are host only for now" : "Nobody in scope is flying in formation";
        if (on == reactOn && (on || string.Equals(why, reactWhy, StringComparison.Ordinal))) return;
        reactOn = on; reactWhy = why;
        for (int i = 0; i < react.Length; i++)
        {
            react[i].Interactable = on;
            AvTip.Set(react[i].Rect, on ? null : why);
        }
    }

    private void RefreshQueue(WmcContext c)
    {
        WingPlans plans = c.CanOrder ? WingPlans.Instance : null;
        WingPlan plan = plans?.Plan; int steps = 0;
        if (plan != null) for (int l = 0; l < WingPlan.Lanes; l++) steps += plan.Steps[l].Count;
        bool show = plans != null && (steps > 0 || plans.Running);
        if (AvBind.Active(queue.Rect, show)) relayout = true;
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
        lineText.Append("<color=#").Append(ColorUtility.ToHtmlStringRGB(QueueColor(e))).Append('>').Append(ElementRoster.Letter(e)).Append("</color> ");
        WingPlanner p = c.Wing != null && !c.Client && c.Wing.Roster.InUse(e) ? c.Wing.PlannerOf(e) : null;
        lineText.Append("now ").Append(p == null ? (e == 0 ? "Form up" : WmcText.Unknown)
            : !p.Active ? "Form up" : TaskCard.Short(p.Current, p.Leg, p.Lead != null ? p.Lead.Position : Vec3.Zero, p.Lead != null ? p.Lead.Speed : 0f));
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
        return lineText.ToString();
    }

    private static Color QueueColor(int e) => WmcMapOverlay.ElementColor(e);

    private void RunQueue()
    {
        WingPlans plans = WingPlans.Instance;
        if (plans == null || plans.Running || last == null || !last.CanOrder) return;
        var errors = plans.Execute();
        WingToast.Show(errors != null && errors.Count > 0 ? MfdStrings.Wing.Plan(errors[0]) : MfdStrings.Wing.PlanRunning);
        queueKey = int.MinValue;
    }

    private void ClearQueue()
    {
        WingPlans plans = WingPlans.Instance;
        if (plans == null || last == null || !last.CanOrder) return;
        if (plans.Running && !queueGate.Press("clear", Time.unscaledTime)) { WingToast.Show(MfdStrings.Wing.ClearAgainToStopTheRunningPlan); return; }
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

/// <summary>
/// The amber bar on the ORDERS tab while an order waits for a click on the map: what to click, CANCEL, and for ORBIT and
/// HOLD a HERE button that uses the wingmen's present position.
/// </summary>
internal sealed class WmcArmedAlert : AvPart
{
    private const float  IconSize = 18f, BtnH = 26f, HereW = 50f, CancelW = 58f;
    private readonly AvFrame frame;
    private readonly TMP_Text icon, title, sub;
    public readonly AvControl Here, Cancel;
    private bool placed;
    private AvSlot lastSlot;

    public WmcArmedAlert(RectTransform parent, Action onHere, Action onCancel)
    {
        Rect = AvLay.Child(parent, "ArmedAlert");
        frame = AvFrame.Add(Rect, "Frame", default);
        frame.Radius = 0f; frame.Stroke = 1f; frame.Bracket = 0f;
        AvLay.Fill(frame.rectTransform);
        icon = AvIcons.Make(Rect, AvIcon.Crosshair, IconSize, Color.white);
        title = AvText.Make(Rect, "Title", AvTextRole.Head, "", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(title, false); title.overflowMode = TextOverflowModes.Ellipsis;
        sub = AvText.Make(Rect, "Sub", AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(sub, false); sub.overflowMode = TextOverflowModes.Ellipsis;
        Here = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Wing.Here, onHere, AvButtonStyle.Default));
        Here.SingleLine(); Here.Bracket = 0f;
        Cancel = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Wing.Cancel, onCancel, AvButtonStyle.Quiet));
        Cancel.SingleLine(); Cancel.Bracket = 0f;
        Restyle();
    }

    public void Set(string titleText, string subText)
    {
        bool changed = AvText.Set(title, titleText) | AvText.Set(sub, subText);
        if (changed && placed) Place(lastSlot);
    }

    public override float Measure(float width) => 50f;

    public override void Place(AvSlot s)
    {
        base.Place(s); lastSlot = s; placed = true;
        float right = s.W - 8f;
        AvLay.Place(Cancel.Rect, right - CancelW, (s.H - BtnH) * 0.5f, CancelW, BtnH);
        right -= CancelW + 4f;
        if (Here.gameObject.activeSelf)
        {
            AvLay.Place(Here.Rect, right - HereW, (s.H - BtnH) * 0.5f, HereW, BtnH);
            right -= HereW + 4f;
        }
        AvLay.Place(icon.rectTransform, 12f, (s.H - IconSize) * 0.5f, IconSize, IconSize);
        float tx = 12f + IconSize + 10f, tw = Mathf.Max(20f, right - tx - 4f);
        AvLay.Place(title.rectTransform, tx, 7f, tw, 18f);
        AvLay.Place(sub.rectTransform, tx, 25f, tw, 16f);
    }

    public override void Restyle()
    {
        Color am = AvInk.State(AvState.Caution);
        frame.Paint(am.WithAlpha(0.08f), Color.clear);
        frame.SetLeftBar(3f, am);
        icon.color = am;
        title.color = AvInk.Ink;
        sub.color = AvInk.Dim;
        Here.Restyle(); Cancel.Restyle();
    }
}

/// <summary>
/// The flight strip above every Wing panel tab: lowest fuel and ammunition, threat state, and a foldable roster with each
/// wingman's callsign, type, task, fuel, ammo and damage.
/// </summary>
internal sealed class WmcWingTable : AvPart
{
    public const int MaxMembers = WcSnapshot.MaxMembers, MaxElements = ElementRoster.MaxElements;
    private const float StripH = 32f, ScopeH = 30f, HeadH = 22f, GroupH = 24f, RowH = 30f, Pad = 8f, Gap = 6f, RowGap = 0f;
    private const float NumW = 20f, NameW = 126f, TypeW = 72f, BarW = 22f, FuelColW = 64f, AmmoColW = 64f, PillW = 112f, PillH = 22f;
    private const int KindHead = 0, KindRow = 1;

    private sealed class Cell
    {
        public bool ShowFuelBar, ShowAmmoBar;
        public AvFrame Frame, DmgChip; public Image Rail, Hairline; public TMP_Text Num, Name, TypeIcon, Type, Task, Fuel, Ammo, Dmg;
        public AvGaugeGraphic FuelBar, AmmoBar; public uint Id; public int Key = int.MinValue, Element; public bool Selected, Styled, Hover, IsHead, Damaged;
    }

    private readonly Cell[] heads = new Cell[MaxElements], rows = new Cell[MaxMembers];
    private readonly RectTransform vitalsStrip, gaugeGroup;
    private readonly AvFrame sumFrame, sumPillFrame, sumPillDot, headBack;
    private readonly Image headRule;
    private readonly TMP_Text fuelIcon, fuelKey, fuelValue, ammoIcon, ammoKey, ammoValue, sumAlert;
    private readonly AvGaugeGraphic fuelBar, ammoBar;
    private Color trackColor = AvTheme.Hairline;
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
        vitalsStrip = AvLay.Child(Rect, "Vitals");
        gaugeGroup = AvLay.Child(vitalsStrip, "Fuel and ammunition");
        AvLay.Fill(gaugeGroup);
        sumFrame = AvFrame.Add(vitalsStrip, "Strip", default(AvChamfer)); sumFrame.Radius = 0f; sumFrame.Stroke = 0f;
        sumFrame.transform.SetAsFirstSibling();
        AvHit sh = AvHit.On(sumFrame); sh.Hover = h => { summaryHover = h; Restyle(); }; sh.Click = e => { if (collapsible) SummaryPicked?.Invoke(); };
        fuelIcon = AvIcons.Make(gaugeGroup, AvIcon.Gauge, 12f, Color.white);
        fuelKey = Label("FuelKey", AvTextRole.Label, parent: gaugeGroup); fuelValue = Label("FuelValue", AvTextRole.DataSmall, TextAlignmentOptions.MidlineRight, parent: gaugeGroup); fuelBar = SqdTone.MakeSegments(gaugeGroup, "Fuel", 10, 1.5f);
        ammoIcon = AvIcons.Make(gaugeGroup, AvIcon.Bomb, 12f, Color.white);
        ammoKey = Label("AmmoKey", AvTextRole.Label, parent: gaugeGroup); ammoValue = Label("AmmoValue", AvTextRole.DataSmall, TextAlignmentOptions.MidlineRight, parent: gaugeGroup); ammoBar = SqdTone.MakeSegments(gaugeGroup, "Ammo", 10, 1.5f);
        fuelKey.text = MfdStrings.Wing.FuelMin; ammoKey.text = MfdStrings.Wing.AmmoMin;
        sumPillFrame = AvFrame.Add(vitalsStrip, "StatusPill", default(AvChamfer)); sumPillFrame.Radius = 0f; sumPillFrame.Stroke = 0f; sumPillFrame.raycastTarget = false;
        sumPillDot = AvFrame.Add(vitalsStrip, "StatusDot", default(AvChamfer)); sumPillDot.Radius = 0f; sumPillDot.Stroke = 0f; sumPillDot.raycastTarget = false;
        sumAlert = Label("Status", AvTextRole.Label, parent: vitalsStrip);
        scopeBar = new WmcScopeBar(Rect, MfdStrings.Wing.Scope, () => { if (collapsible) SummaryPicked?.Invoke(); }) { Parent = this }; scopeBar.Rect.gameObject.SetActive(false);
        AvTip.Set(scopeBar.Rect, MfdStrings.Overlays.WingScopeBarTip);
        headBack = AvFrame.Add(Rect, "HeadBack", default(AvChamfer)); headBack.Stroke = 0f; headBack.raycastTarget = false;
        headRule = AvLay.Solid(Rect, "HeadRule", Color.clear);
        string[] words = { "#", "Callsign", "Type", "Task", "Fuel", "Ammo" };
        headings = new TMP_Text[words.Length];
        for (int i = 0; i < words.Length; i++)
        {
            headings[i] = Label("H" + words[i], AvTextRole.Label, i >= 4 ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.MidlineLeft);
            AvText.Set(headings[i], words[i]);
        }
        for (int e = 0; e < heads.Length; e++) heads[e] = MakeCell("Head" + e, true, e);
        for (int i = 0; i < rows.Length; i++) rows[i] = MakeCell("Row" + i, false, i);
        seats = new WmcRequisitionCard(Rect, () => CallPicked?.Invoke(), () => SupplyPicked?.Invoke()) { Parent = this };
        seats.Rect.gameObject.SetActive(false);
        Apply(); Restyle();
    }
    public uint IdAt(int r) => r >= 0 && r < rows.Length ? rows[r].Id : 0u;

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
        bool stripChanged = AvBind.Active(vitalsStrip, v.Count > 0);
        AvBind.Active(gaugeGroup, v.Count > 0);
        AvBind.Text(fuelValue, Value(WmcHeader.Fuel(v, out string fuel), "FUEL"));
        AvBind.Text(ammoValue, Value(WmcHeader.Ammo(v, out string ammo), "AMMO"));
        string threat = "inert";
        threatWord = v.Count > 0 ? WmcHeader.Threat(v, hostiles, out threat) : "";
        threatState = WmcState.Of(threat); fuelState = WmcState.Of(fuel); ammoState = WmcState.Of(ammo);
        SqdTone.SetBar(fuelBar, Percent(v.MinFuel) / 100f, GaugeInk(fuelState), trackColor);
        SqdTone.SetBar(ammoBar, Percent(v.MinAmmo) / 100f, GaugeInk(ammoState), trackColor);
        AvBind.Color(fuelIcon, IconInk(fuelState)); AvBind.Color(ammoIcon, IconInk(ammoState));
        AvBind.Color(fuelValue, ValueInk(fuelState)); AvBind.Color(ammoValue, ValueInk(ammoState));
        statusShown = null; ShowStatus();
        if (stripChanged) Resize();
    }

    private static int Percent(float f) => float.IsNaN(f) ? -1 : Mathf.RoundToInt(f * 100f);
    private static string Value(string chip, string word) =>
        chip.StartsWith(word + " MIN ", StringComparison.Ordinal) ? chip.Substring(word.Length + 5)
        : chip.StartsWith(word + " ", StringComparison.Ordinal) ? chip.Substring(word.Length + 1) : chip;
    private static Color GaugeInk(AvState s) => s == AvState.Inert ? Color.clear : WmcState.Color(Rail(s));
    private static Color IconInk(AvState s) => s == AvState.Inert ? AvInk.Muted : s == AvState.Ready ? AvInk.State(AvState.Info) : WmcState.Color(Rail(s));
    private static Color ValueInk(AvState s) => s == AvState.Ready || s == AvState.Inert ? AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary) : WmcState.Color(Rail(s));

    private void ShowStatus()
    {
        bool alert = alertState != AvState.Ready && !string.IsNullOrEmpty(alertWord);
        string raw = alert ? alertWord : threatWord.Length > 0 ? threatWord : alertWord ?? "";
        AvState state = alert ? alertState : threatWord.Length > 0 ? threatState : alertState;
        string word = FormatStatusPill(raw);
        Color c = state == AvState.Inert ? AvInk.Muted : WmcState.Color(Rail(state));
        sumPillFrame.Paint(c.WithAlpha(0.12f), Color.clear);
        sumPillDot.Paint(c, Color.clear);
        AvBind.Color(sumAlert, c);
        if (string.Equals(word, statusShown, StringComparison.Ordinal)) return;
        statusShown = word; AvBind.Text(sumAlert, word);
        bool has = word.Length > 0;
        AvBind.Active(sumPillFrame, has); AvBind.Active(sumPillDot, has); AvBind.Active(sumAlert, has);
    }

    private static string FormatStatusPill(string s)
    {
        if (string.IsNullOrEmpty(s) || s == "ALL CLEAR" || s == "THREAT CLEAR") return MfdStrings.Wing.Clear;
        if (s.StartsWith("THREAT ", StringComparison.Ordinal)) return s.Substring(7);
        return s;
    }

    private TMP_Text Label(string name, AvTextRole role, TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft, RectTransform parent = null)
    {
        TextMeshProUGUI t = AvText.Make(parent != null ? parent : Rect, name, role, "", align);
        AvText.Fit(t, false); t.overflowMode = TextOverflowModes.Ellipsis;
        return t;
    }

    private Cell MakeCell(string name, bool head, int index)
    {
        var c = new Cell { IsHead = head, Element = index };
        c.Frame = AvFrame.Add(Rect, name, default(AvChamfer)); c.Frame.Stroke = 0f;
        AvHit hit = AvHit.On(c.Frame); hit.Hover = h => { c.Hover = h; Style(c); };
        if (head) hit.Click = e => ElementPicked?.Invoke(index);
        else hit.Click = e => RowPicked?.Invoke(index, Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift));
        c.Rail = AvLay.Solid(Rect, name + "Rail", Color.clear);
        c.Hairline = AvLay.Solid(Rect, name + "Line", Color.clear);
        c.Num = Label(name + "Num", head ? AvTextRole.Label : AvTextRole.DataSmall);
        c.Name = Label(name + "Name", head ? AvTextRole.Label : AvTextRole.Head);
        c.Task = Label(name + "Task", head ? AvTextRole.ProseSmall : AvTextRole.Prose, head ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.MidlineLeft);
        if (!head)
        {
            c.TypeIcon = AvIcons.Make(Rect, AvIcon.Plane, 12f, Color.white);
            c.Type = Label(name + "Type", AvTextRole.DataSmall);
            c.Fuel = Label(name + "Fuel", AvTextRole.DataSmall, TextAlignmentOptions.MidlineRight);
            c.Ammo = Label(name + "Ammo", AvTextRole.DataSmall, TextAlignmentOptions.MidlineRight);
            c.DmgChip = AvFrame.Add(Rect, name + "DmgChip", default(AvChamfer)); c.DmgChip.Radius = 0f; c.DmgChip.Stroke = 0f; c.DmgChip.raycastTarget = false;
            c.Dmg = Label(name + "Dmg", AvTextRole.Micro, TextAlignmentOptions.Center);
            c.FuelBar = SqdTone.MakeSegments(Rect, name + "Fuel", 5, 1f); c.AmmoBar = SqdTone.MakeSegments(Rect, name + "Ammo", 5, 1f);
        }
        SetCellShown(c, false, true);
        return c;
    }

    private static void SetCellShown(Cell c, bool on, bool force = false)
    {
        if (!force && c.Frame.gameObject.activeSelf == on) return;
        AvBind.Active(c.Frame, on); AvBind.Active(c.Rail, on); AvBind.Active(c.Hairline, on); AvBind.Active(c.Num, on); AvBind.Active(c.Name, on); AvBind.Active(c.Task, on);
        if (c.IsHead) return;
        AvBind.Active(c.TypeIcon, on); AvBind.Active(c.Type, on); AvBind.Active(c.Fuel, on); AvBind.Active(c.Ammo, on);
        AvBind.Active(c.DmgChip, on && c.Damaged); AvBind.Active(c.Dmg, on && c.Damaged);
        AvBind.Active(c.FuelBar, on && c.ShowFuelBar); AvBind.Active(c.AmmoBar, on && c.ShowAmmoBar);
    }

    private void Apply()
    {
        scopeBar.SetCollapsed(collapsed);
        bool full = !collapsed;
        SetHeadings(full && last != null && last.Count > 0);
        if (!full)
        {
            foreach (Cell c in heads) SetCellShown(c, false);
            foreach (Cell c in rows) SetCellShown(c, false);
            AvBind.Active(seats.Rect, false);
        }
        shown = -1;
        if (last != null) Refresh(last, alertWord, alertState);
        Resize();
    }

    private void Resize() { Changed(); Resized?.Invoke(); }
    private void SetHeadings(bool on) { if (headBack.gameObject.activeSelf == on) return; AvBind.Active(headBack, on); AvBind.Active(headRule, on); foreach (TMP_Text t in headings) AvBind.Active(t, on); }

    private float ContentHeight()
    {
        float h = vitalsStrip.gameObject.activeSelf ? StripH : 0f;
        if (scopeOn) h += 6f + ScopeH;
        if (collapsed) return h;
        if (count > 0) h += 6f + HeadH;
        for (int i = 0; i < count; i++) h += RowGap + (kind[i] == KindHead ? GroupH : RowH);
        if (seatsOn) h += Gap + seats.Measure(measuredWidth);
        return h;
    }

    public override float Measure(float width) { measuredWidth = width; return ContentHeight(); }
    public override void Place(AvSlot s) { base.Place(s); Arrange(s.W); }

    private void Arrange(float width)
    {
        measuredWidth = width; float w = width, y = 0f;
        AvLay.Place(vitalsStrip, 0f, 0f, w, StripH);
        AvLay.Place(sumFrame.rectTransform, 0f, 0f, w, StripH);
        // Reserve stable space so the gauge lengths don't jump when the alert changes.
        float pillW = Mathf.Min(PillW, w * .26f);
        float innerW = Mathf.Max(120f, w - 2f * Pad);
        float gaugeAvail = Mathf.Max(72f, (innerW - pillW - 24f) * 0.5f);
        PlaceGauge(fuelIcon, fuelKey, fuelValue, fuelBar, Pad, gaugeAvail, 50f);
        PlaceGauge(ammoIcon, ammoKey, ammoValue, ammoBar, Pad + gaugeAvail + 12f, gaugeAvail, 54f);
        float px = w - Pad - pillW, py = (StripH - PillH) * 0.5f;
        AvLay.Place(sumPillFrame.rectTransform, px, py, pillW, PillH);
        AvLay.Place(sumPillDot.rectTransform, px + 8f, py + (PillH - 6f) * 0.5f, 6f, 6f);
        AvLay.Place(sumAlert.rectTransform, px + 18f, py, Mathf.Max(0f, pillW - 24f), PillH);
        if (vitalsStrip.gameObject.activeSelf) y += StripH;
        if (scopeOn) { y += 6f; scopeBar.Place(new AvSlot(0f, y, w, ScopeH)); y += ScopeH; }
        if (collapsed) return;
        Columns(w, out float xNum, out float xName, out float xType, out float xTask, out float taskW, out float xFuel, out float xAmmo);
        if (count > 0)
        {
            y += 6f; AvLay.Place(headBack.rectTransform, 0f, y, w, HeadH);
            AvLay.Place(headRule.rectTransform, 0f, y + HeadH - 1f, w, 1f);
            AvLay.Place(headings[0].rectTransform, xNum, y, NumW, HeadH); AvLay.Place(headings[1].rectTransform, xName, y, NameW, HeadH);
            AvLay.Place(headings[2].rectTransform, xType, y, TypeW, HeadH); AvLay.Place(headings[3].rectTransform, xTask, y, taskW, HeadH);
            AvLay.Place(headings[4].rectTransform, xFuel, y, FuelColW, HeadH); AvLay.Place(headings[5].rectTransform, xAmmo, y, AmmoColW, HeadH);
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

    private static void PlaceGauge(TMP_Text icon, TMP_Text key, TMP_Text value, AvGaugeGraphic bar, float x, float totalW, float keyW)
    {
        const float iconW = 12f, valW = 34f;
        float barW = Mathf.Max(20f, totalW - iconW - 3f - keyW - valW - 8f);
        AvBind.Place(icon.rectTransform, x, (StripH - iconW) * 0.5f, iconW, iconW);
        float kx = x + iconW + 3f;
        AvBind.Place(key.rectTransform, kx, 0f, keyW, StripH);
        AvBind.Place(bar.rectTransform, kx + keyW + 4f, (StripH - 5f) * 0.5f, barW, 5f);
        AvBind.Place(value.rectTransform, kx + keyW + 4f + barW + 4f, 0f, valW, StripH);
    }

    private static void Columns(float w, out float xNum, out float xName, out float xType, out float xTask, out float taskW, out float xFuel, out float xAmmo)
    {
        xNum = Pad; xName = xNum + NumW + Gap; xType = xName + NameW + Gap; xTask = xType + TypeW + Gap;
        xAmmo = w - Pad - AmmoColW; xFuel = xAmmo - Gap - FuelColW;
        taskW = Mathf.Max(40f, xFuel - Gap - xTask);
    }

    private static void PlaceHead(Cell c, float y, float w)
    {
        AvLay.Place(c.Frame.rectTransform, 0f, y, w, GroupH);
        AvLay.Place(c.Hairline.rectTransform, 0f, y + GroupH - 1f, w, 1f);
        AvLay.Place(c.Rail.rectTransform, 0f, y + 3f, 3f, GroupH - 6f);
        AvLay.Place(c.Num.rectTransform, Pad, y, 0f, GroupH);
        AvLay.Place(c.Name.rectTransform, Pad, y, w * 0.58f - Pad - Gap, GroupH);
        AvLay.Place(c.Task.rectTransform, w * 0.58f, y, w * 0.42f - Pad, GroupH);
    }

    private static void PlaceRow(Cell c, float y, float w)
    {
        Columns(w, out float xNum, out float xName, out float xType, out float xTask, out float taskW, out float xFuel, out float xAmmo);
        AvLay.Place(c.Frame.rectTransform, 0f, y, w, RowH);
        AvLay.Place(c.Hairline.rectTransform, 0f, y + RowH - 1f, w, 1f);
        AvLay.Place(c.Rail.rectTransform, 0f, y + 3f, 3f, RowH - 6f);
        AvLay.Place(c.Num.rectTransform, xNum, y, NumW, RowH);
        float nameW = c.Damaged ? NameW - 38f : NameW;
        AvLay.Place(c.Name.rectTransform, xName, y, nameW, RowH);
        PlaceDmg(c, xName, y);
        AvLay.Place(c.TypeIcon.rectTransform, xType, y + (RowH - 12f) * 0.5f, 12f, 12f);
        AvLay.Place(c.Type.rectTransform, xType + 15f, y, Mathf.Max(20f, TypeW - 15f), RowH);
        AvLay.Place(c.Task.rectTransform, xTask, y, taskW, RowH);
        float fy = y + (RowH - 5f) * 0.5f;
        bool hasFuelBar = c.ShowFuelBar;
        AvBind.Place(c.FuelBar.rectTransform, xFuel, fy, BarW, 5f);
        AvBind.Place(c.Fuel.rectTransform, hasFuelBar ? xFuel + BarW + 4f : xFuel, y, hasFuelBar ? FuelColW - BarW - 4f : FuelColW, RowH);
        bool hasAmmoBar = c.ShowAmmoBar;
        AvBind.Place(c.AmmoBar.rectTransform, xAmmo, fy, BarW, 5f);
        AvBind.Place(c.Ammo.rectTransform, hasAmmoBar ? xAmmo + BarW + 4f : xAmmo, y, hasAmmoBar ? AmmoColW - BarW - 4f : AmmoColW, RowH);
    }

    private static void PlaceDmg(Cell c, float xName, float y)
    {
        if (!c.Damaged) return;
        float nx = xName + Mathf.Min(NameW - 38f, AvText.Width(c.Name) + 6f);
        float cy = y + (RowH - 16f) * 0.5f;
        AvLay.Place(c.DmgChip.rectTransform, nx, cy, 32f, 16f);
        AvLay.Place(c.Dmg.rectTransform, nx, cy, 32f, 16f);
    }

    public override void Restyle()
    {
        Color surface = AvStyleHost.FuiColor("surface", AvTheme.Surface);
        sumFrame.Paint(summaryHover && collapsible ? AvInk.Raised : AvStyleHost.FuiColor("surface-sunken", AvInk.Ground), Color.clear);
        headBack.Paint(surface, Color.clear);
        headRule.color = AvInk.Hairline;
        Color key = AvInk.Dim;
        foreach (TMP_Text t in headings) t.color = key; fuelKey.color = ammoKey.color = key;
        trackColor = AvStyleHost.FuiFill("metric-track", AvTheme.Hairline);
        SqdTone.SetBar(fuelBar, fuelBar.Value, GaugeInk(fuelState), trackColor);
        SqdTone.SetBar(ammoBar, ammoBar.Value, GaugeInk(ammoState), trackColor);
        AvBind.Color(fuelIcon, IconInk(fuelState)); AvBind.Color(ammoIcon, IconInk(ammoState));
        AvBind.Color(fuelValue, ValueInk(fuelState)); AvBind.Color(ammoValue, ValueInk(ammoState));
        statusShown = null; ShowStatus(); scopeBar.Restyle();
        foreach (Cell c in heads) Style(c);
        foreach (Cell c in rows) { c.Key = int.MinValue; Style(c); }
        seats.Restyle();
    }

    private static string Rail(AvState s) => s == AvState.Danger ? "danger" : s == AvState.Caution ? "caution" : s == AvState.Ready ? "ready" : s == AvState.Info ? "info" : "inert";

    private void Style(Cell c)
    {
        Color picked = AvInk.Select;
        Color sunken = AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground);
        Color s2 = AvStyleHost.FuiColor("surface", AvTheme.Surface);
        Color s3 = AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised);
        bool flash = c.Selected && Time.unscaledTime < FlashUntil;
        Color back = c.IsHead ? (c.Selected ? Color.Lerp(sunken, AvInk.Select, 0.14f) : c.Hover ? s2 : sunken)
            : (c.Selected ? Color.Lerp(s3, picked, flash ? 0.25f : 0f) : c.Hover ? s2 : Color.clear);
        c.Frame.Paint(back, Color.clear);
        c.Hairline.color = AvInk.Hairline.WithAlpha(.48f);
        c.Rail.color = c.Selected ? picked : Color.clear;
        c.Num.color = c.Selected ? picked : AvInk.Dim;
        c.Name.color = c.IsHead ? c.Selected ? picked : AvInk.Dim : AvInk.Ink;
        if (c.IsHead) c.Task.color = AvInk.Dim;
        if (!c.IsHead) { c.TypeIcon.color = c.Selected ? AvInk.Ink : AvInk.Dim; c.Type.color = AvInk.Dim; c.DmgChip.Paint(AvInk.State(AvState.Danger).WithAlpha(0.14f), Color.clear); c.Dmg.color = AvInk.State(AvState.Danger); }
    }

    public void Refresh(WmcContext c, string alert, AvState alertAs)
    {
        last = c;
        if (c.Count == 0) alert = "";
        if (alert != alertWord || alertAs != alertState) { alertWord = alert; alertState = alertAs; statusShown = null; }
        ShowStatus();
        for (int e = 0; e < perElement.Length; e++) perElement[e] = 0;
        for (int i = 0; i < c.Count; i++) if (c.Rows[i].Element < perElement.Length) perElement[c.Rows[i].Element]++;
        scopeBar.SetCollapsed(collapsed);
        bool wantScope = c.Count > 0 && ScopeAllowed;
        if (wantScope != scopeOn) { scopeOn = wantScope; AvBind.Active(scopeBar.Rect, wantScope); shown = -1; }
        if (wantScope) scopeBar.Refresh(c);
        SetHeadings(!collapsed && c.Count > 0);
        if (collapsed)
        {
            ElementGroups.Order(c.Rows, c.Count, order);
            for (int i = 0; i < rows.Length; i++) rows[i].Id = i < c.Count ? c.Rows[order[i]].Id : 0u;
            if (count != 0 || shown == -1) { count = 0; shown = 0; Arrange(measuredWidth); Resize(); }
            return;
        }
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
        AvBind.Active(seats.Rect, wantSeats);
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
        if (reason == null) { seats.Set(draft.Type.unitName, Credits.Price(draft.Price), MfdStrings.Wing.LaunchFromFormat(WingRequisition.NameOf(draft.Field)), IconFactory.Aircraft(draft.Type), true); return; }
        // Only the reason: a heading that says so adds nothing, and the player knows when they are not flying.
        bool walking = c.Wing?.Player == null && c.Wing?.Leader == null;
        seats.Set(c.Client ? (c.Stale ? MfdStrings.Wing.AwaitingHost : MfdStrings.Wing.NoWingmen) : "", "",
            c.Client || walking ? "" : reason, null, false);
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
        AvText.Set(h.Name, "Element " + letter + (string.IsNullOrEmpty(name) || name == letter ? "" : " · " + Cut(name, 10)) + " · " + AvNum.Fixed(members, 0) + " " + MfdStrings.Wing.AircraftUpper);
        AvText.Set(h.Task, p == null ? (e == 0 ? "" : WmcText.Unknown) : !p.Active ? (e == 0 ? "" : MfdStrings.Wing.Form) : TaskCard.Short(p.Current, p.Leg, p.Lead != null ? p.Lead.Position : Vec3.Zero, p.Lead != null ? p.Lead.Speed : 0f));
        h.Task.color = AvInk.Dim;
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
        Identity(c, m, out string callsign, out string type, out bool helo);
        AvIcons.Set(v.TypeIcon, helo ? AvIcon.Helicopter : AvIcon.Plane, 12f);
        AvText.Set(v.Name, callsign); AvText.Set(v.Type, type);
        string code = target == null ? null : target.definition != null && !string.IsNullOrEmpty(target.definition.code) ? target.definition.code : target.unitName;
        AvText.Set(v.Task, MemberLine.Task(m, code));
        string rail = WmcStyle.Rail(WingRows.State(m));
        v.Task.color = rail == "danger" ? WmcState.Color("danger") : rail == "armed" ? WmcState.Color("caution") : AvInk.Dim;
        Color quiet = AvInk.Ink, ready = WmcState.Color("ready");
        var flags = (SnapshotFlags)m.Flags; string fuelRail = MemberLine.FuelRail(m.Flags);
        float fuel = WingRows.Fraction(m.Fuel), ammo = WingRows.Fraction(m.Ammo);
        int fuelPct = Mathf.RoundToInt(fuel * 100f), ammoPct = Mathf.RoundToInt(ammo * 100f);
        bool bingoOrJoker = (flags & (SnapshotFlags.Bingo | SnapshotFlags.Joker)) != 0;
        v.ShowFuelBar = !bingoOrJoker;
        AvBind.Active(v.FuelBar, v.ShowFuelBar);
        AvText.Set(v.Fuel, (flags & SnapshotFlags.Bingo) != 0 ? MfdStrings.Wing.Bingo : (flags & SnapshotFlags.Joker) != 0 ? MfdStrings.Wing.Joker : AvNum.Fixed(fuelPct, 0) + "%");
        AvBind.Color(v.Fuel, bingoOrJoker ? WmcState.Color("caution") : quiet);
        SqdTone.SetBar(v.FuelBar, fuelPct / 100f, fuelRail == "ready" ? ready : WmcState.Color(fuelRail), trackColor);
        bool win = (m.Flags & (byte)SnapshotFlags.Winchester) != 0;
        v.ShowAmmoBar = !win;
        AvBind.Active(v.AmmoBar, v.ShowAmmoBar);
        AvBind.Text(v.Ammo, win ? MfdStrings.Wing.Win : AvNum.Fixed(ammoPct, 0) + "%");
        AvBind.Color(v.Ammo, win ? WmcState.Color("danger") : quiet);
        SqdTone.SetBar(v.AmmoBar, ammoPct / 100f, win ? WmcState.Color("danger") : ready, trackColor);
        bool dmg = (m.Flags & (byte)SnapshotFlags.Damaged) != 0;
        if (v.Damaged != dmg) { v.Damaged = dmg; AvBind.Active(v.DmgChip, dmg); AvBind.Active(v.Dmg, dmg); }
        AvText.Set(v.Dmg, dmg ? MfdStrings.Wing.Dmg : "");
        Style(v);
        if (measuredWidth > 0f && v.Frame.gameObject.activeSelf)
        {
            float y = -v.Frame.rectTransform.anchoredPosition.y;
            Columns(measuredWidth, out _, out float xName, out _, out _, out _, out float xFuel, out float xAmmo);
            AvLay.Place(v.Name.rectTransform, xName, y, dmg ? NameW - 38f : NameW, RowH);
            PlaceDmg(v, xName, y);
            AvBind.Place(v.Fuel.rectTransform, !bingoOrJoker ? xFuel + BarW + 4f : xFuel, y, !bingoOrJoker ? FuelColW - BarW - 4f : FuelColW, RowH);
            AvBind.Place(v.Ammo.rectTransform, !win ? xAmmo + BarW + 4f : xAmmo, y, !win ? AmmoColW - BarW - 4f : AmmoColW, RowH);
        }
    }

    private void Identity(WmcContext c, in SnapshotMember m, out string callsign, out string type, out bool helo)
    {
        callsign = WingRows.Number(m.Slot); type = WmcText.Unknown; helo = false;
        Unit u = WmcContext.UnitOf(m.Id);
        Aircraft a = u as Aircraft;
        AircraftDefinition def = a != null ? a.definition : null;
        if (def != null && !string.IsNullOrEmpty(def.code)) type = def.code;
        WingMember wm = c.CanOrder ? c.MemberOf(m.Id) : null;
        if (wm != null && wm.Profile != null) helo = wm.Profile.Class != AirframeClass.FixedWing;
        else if (a != null) helo = ProfileReader.ClassOf(a) != AirframeClass.FixedWing;
        string cs = a != null && !c.Client ? WingPilotRoster.Of(a)?.Callsign : null;
        if (!string.IsNullOrEmpty(cs)) callsign = Cut(cs, 11);
    }
}

/// <summary>
/// The grid of order buttons on the ORDERS tab, each with icon, wing key letter, a mark if it needs a map click or a second
/// press, and a row of dots for the wing's elements.
/// </summary>
internal sealed class WmcCommandCard : AvPart
{
    public const int Count = OrderGrid.Rows * OrderGrid.Columns;
    public const float Gutter = 56f;
    private const float KeyH = 42f, Gap = 4f, CapW = 17f, CapH = 15f, DotSize = 5f, DotGap = 2f;
    private const int Rows = OrderGrid.Rows, MaxDots = ElementRoster.MaxElements;

    public readonly AvControl[] Cells = new AvControl[Count];
    private readonly AvFrame[] caps = new AvFrame[Count];
    private readonly AvFrame[,] dots = new AvFrame[Count, MaxDots];
    private readonly TMP_Text[] keys = new TMP_Text[Count], marks = new TMP_Text[Count], icons = new TMP_Text[Count], labelTexts = new TMP_Text[Count], rowTags = new TMP_Text[Rows];
    private readonly bool[] isDismiss = new bool[Count];
    private float cellWidth;

    public WmcCommandCard(RectTransform parent, Action<int> press)
    {
        Rect = AvLay.Child(parent, "CommandCard");
        for (int r = 0; r < Rows; r++)
        {
            TextMeshProUGUI tag = AvText.Make(Rect, "RowTag" + r, AvTextRole.Label, OrderGrid.RowLabels[r], TextAlignmentOptions.MidlineLeft);
            AvText.Fit(tag, false); tag.overflowMode = TextOverflowModes.Ellipsis; rowTags[r] = tag;
        }
        for (int k = 0; k < Count; k++)
        {
            int i = k;
            AvControl cell = Cells[k] = AvControl.Make(Rect, new AvControl.Spec("", () => press(i)));
            cell.SingleLine(); cell.SetLabelInsets(8f, 3f, 22f, 18f); cell.Bracket = 0f;
            cell.SetRadius(0f);
            Transform labelT = cell.Rect.Find("Label");
            if (labelT != null && labelT.TryGetComponent<TMP_Text>(out var labelText))
            {
                labelText.alignment = TextAlignmentOptions.MidlineLeft;
                labelTexts[k] = labelText;
            }
            RectTransform r = cell.Rect;
            icons[k] = AvIcons.Make(r, AvIcon.None, 12f, Color.white);
            caps[k] = AvFrame.Add(r, "KeyCap", default(AvChamfer)); caps[k].Radius = 0f; caps[k].Stroke = 1f; caps[k].raycastTarget = false;
            TextMeshProUGUI kt = AvText.Make(r, "Key", AvTextRole.DataSmall, "", TextAlignmentOptions.Center); keys[k] = kt;
            TextMeshProUGUI mt = AvText.Make(r, "Input", AvTextRole.Micro, "", TextAlignmentOptions.MidlineLeft); AvText.Fit(mt, false); marks[k] = mt;
            for (int d = 0; d < MaxDots; d++)
            {
                AvFrame dot = AvFrame.Add(r, "Dot" + d, default(AvChamfer));
                dot.Radius = 0f; dot.Stroke = 0f; dot.raycastTarget = false;
                dot.gameObject.SetActive(false);
                dots[k, d] = dot;
            }
        }
        Restyle();
    }

    public override float Measure(float width) => Rows * KeyH + (Rows - 1) * Gap;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        float w = cellWidth = AvFlowMath.ColumnWidth(s.W - Gutter, OrderGrid.Columns, Gap);
        for (int r = 0; r < Rows; r++) { float y = r * (KeyH + Gap); AvLay.Place(rowTags[r].rectTransform, 0f, y, Gutter - 4f, KeyH); }
        const float capY = 22f;
        for (int k = 0; k < Count; k++)
        {
            int r = k / OrderGrid.Columns, c = k % OrderGrid.Columns;
            AvLay.Place(Cells[k].Rect, Gutter + c * (w + Gap), r * (KeyH + Gap), w, KeyH);
            AvLay.Place(icons[k].rectTransform, w - 19f, 4f, 12f, 12f);
            AvLay.Place(caps[k].rectTransform, 8f, capY, CapW, CapH);
            AvLay.Place(keys[k].rectTransform, 8f, capY, CapW, CapH);
            PlaceDots(k);
        }
    }

    public void SetFace(int k, string label, GridInput input, AvIcon icon, bool dismiss = false)
    {
        isDismiss[k] = dismiss;
        Cells[k].Label = label;
        AvIcons.Set(icons[k], icon, 12f);
        AvText.Set(keys[k], k < ChordResolver.OrderKeys.Length ? ChordResolver.OrderKeys[k].ToString() : "");
        AvText.Set(marks[k], dismiss ? "×2" : input == GridInput.Point ? MfdStrings.Wing.Pt : input == GridInput.Target ? MfdStrings.Wing.Tgt : input == GridInput.Area ? MfdStrings.Wing.Area : "");
        marks[k].color = dismiss ? AvInk.State(AvState.Danger) : AvInk.Dim;
        SyncIconColor(k);
    }

    public void SyncIconColor(int k)
    {
        if (icons[k] == null) return;
        if (labelTexts[k] != null) icons[k].color = labelTexts[k].color.WithAlpha(0.88f);
        else icons[k].color = isDismiss[k] ? AvInk.State(AvState.Danger) : AvInk.Dim;
    }

    public void SetDots(int k, int elemCount, int elemMask, int activeMask, bool available)
    {
        int shownCount = Mathf.Clamp(elemCount, 0, MaxDots);
        Color onColor = AvInk.State(AvState.Ready);
        Color offColor = AvInk.Frame;
        int d = 0;
        for (int e = 0; e < MaxDots && d < shownCount; e++)
        {
            if ((elemMask & (1 << e)) == 0) continue;
            AvFrame dot = dots[k, d];
            AvBind.Active(dot, true);
            bool lit = available && (activeMask & (1 << e)) != 0;
            dot.Paint(lit ? onColor : offColor, Color.clear);
            d++;
        }
        for (; d < MaxDots; d++) AvBind.Active(dots[k, d], false);
        PlaceDots(k);
    }

    private void PlaceDots(int k)
    {
        float w = cellWidth > 0f ? cellWidth : 100f;
        int active = 0;
        for (int d = 0; d < MaxDots; d++) if (dots[k, d].gameObject.activeSelf) active++;
        float startX = w - 8f - active * DotSize - Mathf.Max(0, active - 1) * DotGap;
        float dotY = 27f;
        float markX = 8f + CapW + 4f;
        AvBind.Place(marks[k].rectTransform, markX, dotY - 5f, Mathf.Max(1f, startX - markX - 2f), CapH);
        for (int d = 0; d < active; d++) AvLay.Place(dots[k, d].rectTransform, startX + d * (DotSize + DotGap), dotY, DotSize, DotSize);
    }

    public void SetShown(int k, bool on) => AvBind.Active(Cells[k], on);

    public override void Restyle()
    {
        Color hint = AvInk.Dim;
        Color cap = AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground);
        for (int r = 0; r < Rows; r++) rowTags[r].color = AvInk.Dim;
        for (int k = 0; k < Count; k++)
        {
            Cells[k].Accent = null;
            Cells[k].Restyle();
            caps[k].Paint(cap, Color.clear);
            keys[k].color = AvInk.Ink;
            marks[k].color = isDismiss[k] ? AvInk.State(AvState.Danger) : hint;
            SyncIconColor(k);
        }
    }
}

/// <summary>
/// The row of buttons that chooses who gets the next order, the whole wing or one element, plus the button that folds the
/// roster table open or shut.
/// </summary>
internal sealed class WmcScopeBar : AvPart
{
    private const float KeyW = 44f, AllW = 40f, ChipMax = 112f, ChipGap = 4f, ListBtnW = 28f, ButtonH = 28f, ListBtnH = 26f;
    private readonly TMP_Text key;
    private readonly AvControl allChip, listToggle;
    private readonly AvControl[] elementChips = new AvControl[ElementRoster.MaxElements];
    private readonly bool[] chipInUse = new bool[ElementRoster.MaxElements];
    private readonly string[] chipNames = new string[ElementRoster.MaxElements];
    private readonly List<uint> members = new List<uint>();
    private int used;
    private float width, height = 30f;
    private WmcContext last;

    public WmcScopeBar(RectTransform parent, string keyText, Action onListToggle)
    {
        Rect = AvLay.Child(parent, "ScopeBar");
        TextMeshProUGUI kt = AvText.Make(Rect, "Key", AvTextRole.Label, keyText, TextAlignmentOptions.MidlineLeft); AvText.Fit(kt, false); kt.overflowMode = TextOverflowModes.Ellipsis; key = kt;
        allChip = MakePill(MfdStrings.Wing.All, PickAll, "Orders go to the whole wing.");
        for (int e = 0; e < elementChips.Length; e++)
        { int k = e; string letter = ElementRoster.Letter(e); elementChips[e] = MakePill(letter, () => PickElement(k), MfdStrings.Overlays.WingOrdersToElement(letter)); elementChips[e].gameObject.SetActive(false); }
        listToggle = AvControl.Make(Rect, new AvControl.Spec("", onListToggle, AvButtonStyle.Quiet, AvIcon.ListDetails));
        listToggle.SingleLine(); listToggle.Bracket = 0f;
        listToggle.SetRadius(0f);
        listToggle.SetGlyphSize(14f);
        listToggle.Latched = true;
        AvTip.Set(listToggle.Rect, MfdStrings.Overlays.WingRosterToggleTip);
        Restyle();
    }

    private AvControl MakePill(string label, Action click, string help)
    {
        AvControl c = AvControl.Make(Rect, new AvControl.Spec(label, click, AvButtonStyle.Tab));
        c.SingleLine(); c.Bracket = 0f;
        c.SetRadius(0f);
        if (!string.IsNullOrEmpty(help)) AvTip.Set(c.Rect, help);
        return c;
    }

    public void SetCollapsed(bool collapsed) => listToggle.Latched = !collapsed;
    public override float Measure(float w) => 30f;

    public override void Place(AvSlot slot)
    {
        base.Place(slot); width = slot.W; height = slot.H;
        const float pad = 8f;
        AvLay.Place(key.rectTransform, pad, 0f, KeyW, height);
        AvLay.Place(allChip.Rect, pad + KeyW + 4f, (height - ButtonH) * 0.5f, AllW, ButtonH);
        AvLay.Place(listToggle.Rect, slot.W - pad - ListBtnW, (height - ListBtnH) * 0.5f, ListBtnW, ListBtnH);
        PlaceChips();
    }

    public override void Restyle()
    {
        key.color = AvInk.Dim;
        allChip.Restyle(); foreach (AvControl c in elementChips) c.Restyle();
        listToggle.Restyle();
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
        const float pad = 8f;
        float start = pad + KeyW + 4f + AllW + ChipGap, end = width - pad - ListBtnW - 6f;
        float maxW = used > 0 ? Mathf.Min(ChipMax, (end - start - ChipGap * (used - 1)) / used) : 0f;
        float x = start;
        for (int e = 0; e < elementChips.Length; e++)
        {
            AvControl chip = elementChips[e];
            AvBind.Active(chip, chipInUse[e]);
            if (!chipInUse[e]) continue;
            string letter = ElementRoster.Letter(e), name = chipNames[e];
            string full = !string.IsNullOrEmpty(name) && name != letter ? letter + " · " + name : letter;
            float naturalW = Mathf.Clamp(full.Length * 7.5f + 22f, 36f, maxW);
            bool fitsFull = full.Length * 6.5f <= naturalW - 14f;
            string label = fitsFull ? full : letter;
            float w = fitsFull ? naturalW : Mathf.Min(36f, maxW);
            AvBind.Place(chip.Rect, x, (height - ButtonH) * 0.5f, w, ButtonH);
            chip.Label = label;
            x += w + ChipGap;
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
        if (c == null || !c.CanOrder || plans == null) { WingToast.Show(c != null && c.Client ? MfdStrings.Wing.WmcOrdersAreHostOnlyForNow : MfdStrings.Wing.WingCommandIsNotReady); return; }
        if (plans.Running) { WingToast.Show(MfdStrings.Wing.ThePlanIsRunningClearOnOrders); return; }
        Waypoint at = Waypoint.At(point.x, point.z);
        float r = (kind == PlanKind.Cap || kind == PlanKind.Sweep) && radius > 0f ? AreaGuard.Clamp(radius) : 0f;
        var step = new PlanStep { Kind = kind, Points = new[] { at }, Radius = r };
        if (kind == PlanKind.Orbit || kind == PlanKind.Cap || kind == PlanKind.Sweep) { step.End = PlanEnd.Time; step.EndSeconds = 300f; }
        int lane = c.ScopeElement; plans.ForgetRun();
        if (!plans.Plan.Add(lane, step)) { WingToast.Show(MfdStrings.Wing.LaneIsFull12Steps(ElementRoster.Letter(lane))); return; }
        WingToast.Show(MfdStrings.Wing.QueuedOnRunStartsTheQueue(PlanWords.Kind(kind), ElementRoster.Letter(lane), plans.Plan.Steps[lane].Count));
    }
}

internal sealed class WmcQueueLane : AvPart
{
    public const int Lines = ElementRoster.MaxElements;
    private const float HeadH = 22f, BarPad = 6f, LineH = 20f;
    private readonly AvFrame frame;
    private readonly TMP_Text title;
    private readonly TMP_Text[] lines = new TMP_Text[Lines];
    public readonly AvControl Run, Clear;
    private int shownLines;

    public WmcQueueLane(RectTransform parent, Action run, Action clear)
    {
        Rect = AvLay.Child(parent, "QueueLane");
        TextMeshProUGUI tt = AvText.Make(Rect, "Title", AvTextRole.Head, MfdStrings.Wing.Queue, TextAlignmentOptions.MidlineLeft); AvText.Fit(tt, false); tt.overflowMode = TextOverflowModes.Ellipsis; title = tt;
        frame = AvFrame.Add(Rect, "Frame", default(AvChamfer)); frame.Radius = 0f; frame.Stroke = 0f;
        Run = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Wing.Run, run, AvButtonStyle.Quiet)); Run.SingleLine(); Run.Bracket = 0f;
        Clear = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Wing.ClearLabel, clear, AvButtonStyle.Quiet)); Clear.SingleLine(); Clear.Bracket = 0f;
        for (int i = 0; i < Lines; i++)
        {
            lines[i] = AvText.Make(Rect, "Lane" + i, AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineLeft);
            lines[i].richText = true; AvText.Fit(lines[i], false); lines[i].overflowMode = TextOverflowModes.Ellipsis; lines[i].gameObject.SetActive(false);
        }
        Restyle();
    }

    public override float Measure(float width) => HeadH + 6f + Mathf.Max(32f, shownLines * LineH + 2f * BarPad);

    public override void Place(AvSlot s)
    {
        base.Place(s);
        AvLay.Place(title.rectTransform, 0f, 0f, s.W, HeadH);
        float barY = HeadH + 6f, barH = Mathf.Max(32f, s.H - barY);
        AvLay.Place(frame.rectTransform, 0f, barY, s.W, barH);
        const float runW = 44f, clearW = 48f;
        float btnY = barY + (barH - 26f) * 0.5f;
        AvLay.Place(Clear.Rect, s.W - 4f - clearW, btnY, clearW, 26f);
        AvLay.Place(Run.Rect, s.W - 4f - clearW - 2f - runW, btnY, runW, 26f);
        float textW = Mathf.Max(40f, s.W - 10f - clearW - runW - 14f);
        float ly = barY + (shownLines <= 1 ? (barH - LineH) * 0.5f : BarPad);
        for (int i = 0; i < Lines; i++) AvLay.Place(lines[i].rectTransform, 10f, ly + i * LineH, textW, LineH);
    }

    public void SetLine(int i, string text) { bool on = text != null; AvBind.Active(lines[i], on); if (on) AvBind.Text(lines[i], text); }
    public void SetCount(int n) { if (n == shownLines) return; shownLines = n; Changed(); }

    public override void Restyle()
    {
        frame.Paint(AvStyleHost.FuiColor("surface", AvTheme.Surface), AvInk.Hairline.WithAlpha(0.45f));
        title.color = AvInk.Ink;
        foreach (TMP_Text t in lines) t.color = AvInk.Dim;
        Run.Restyle(); Clear.Restyle();
    }
}

/// <summary>
/// The card under the flight strip on the ORDERS tab while the wing is empty: aircraft silhouette, price and launch field,
/// or why a call is refused, with buttons to call or open SUPPLY.
/// </summary>
internal sealed class WmcRequisitionCard : AvPart
{
    private const float Padding = 14f, Gap = 8f, IconSize = 78f, ButtonHeight = 38f;
    private readonly AvFrame frame, silhouetteWell;
    private readonly Image icon;
    private readonly TMP_Text title, detail;
    private string lastQuote;
    private float placedWidth;

    public AvControl Call { get; }
    public AvControl Supply { get; }

    public WmcRequisitionCard(RectTransform parent, Action call, Action supply)
    {
        Rect = AvLay.Child(parent, "RequisitionCard"); frame = AvFrame.Add(Rect, "Frame", default(AvChamfer)); frame.Radius = 0f; frame.Stroke = 1f; AvLay.Fill(frame.rectTransform); frame.raycastTarget = false;
        silhouetteWell = AvFrame.Add(Rect, "AirframeWell", default(AvChamfer));
        silhouetteWell.Radius = silhouetteWell.Stroke = 0f;
        silhouetteWell.raycastTarget = false;
        silhouetteWell.enabled = false;
        icon = AvLay.Solid(Rect, "AirframeIcon", Color.white); icon.preserveAspect = true; icon.enabled = false;
        title = AvText.Make(Rect, "Airframe", AvTextRole.Headline, "", TextAlignmentOptions.MidlineLeft, true);
        detail = AvText.Make(Rect, "LaunchFieldOrBlocker", AvTextRole.Prose, "", TextAlignmentOptions.TopLeft, true);
        Call = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Wing.CallWingman, call, AvButtonStyle.Primary, AvIcon.Radio)); Call.SetLabelRole(AvTextRole.Title);
        Call.gameObject.SetActive(false);
        Supply = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Wing.OpenSupply, supply, AvButtonStyle.Primary, AvIcon.Truck)); Supply.SetLabelRole(AvTextRole.Head);
        AvTip.Set(Call.Rect, MfdStrings.Overlays.WingCallTip);
        AvTip.Set(Supply.Rect, MfdStrings.Overlays.WingSupplyTip);
        Restyle();
    }

    public void Set(string airframe, string quote, string locationOrReason, Sprite silhouette, bool ready)
    {
        bool changed = AvText.Set(title, airframe) | AvText.Set(detail, locationOrReason);
        if (lastQuote != quote)
        {
            lastQuote = quote;
            Call.Label = string.IsNullOrEmpty(quote) ? MfdStrings.Wing.CallWingman : MfdStrings.Wing.CallAtPrice(quote);
            changed = true;
        }
        if (icon.sprite != silhouette) { icon.sprite = silhouette; icon.enabled = silhouette != null; changed = true; }
        if (AvBind.Active(Call, ready)) { Supply.SetStyle(ready ? AvButtonStyle.Default : AvButtonStyle.Primary); changed = true; }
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
        float textWidth = showIcon ? inner - IconSize - Gap : inner;
        float titleHeight = string.IsNullOrEmpty(title.text) ? 0f : Mathf.Max(30f, AvText.Height(title, textWidth));
        float detailHeight = string.IsNullOrEmpty(detail.text) ? 0f : Mathf.Max(20f, AvText.Height(detail, textWidth));
        float detailTop = titleHeight > 0f ? titleHeight + 3f : 0f;
        float summaryHeight = Mathf.Max(showIcon ? 62f : 0f, detailTop + detailHeight);
        float actionY = Padding + summaryHeight + (summaryHeight > 0f ? 8f : 0f);
        bool canCall = Call.gameObject.activeSelf;
        bool stack = canCall && inner < 235f;
        float secondaryW = canCall && !stack ? Mathf.Clamp(inner * .31f, 92f, 148f) : inner;
        float primaryW = stack ? inner : Mathf.Max(1f, inner - secondaryW - Gap);
        float buttonHeight = Mathf.Max(ButtonHeight, Supply.PreferredHeight(secondaryW));
        if (canCall) buttonHeight = Mathf.Max(buttonHeight, Call.PreferredHeight(primaryW));
        if (place)
        {
            silhouetteWell.enabled = icon.enabled = showIcon;
            if (showIcon)
            {
                float x = width - Padding - IconSize;
                AvLay.Place(silhouetteWell.rectTransform, x, Padding, IconSize, summaryHeight);
                AvLay.Place(icon.rectTransform, x + 5f, Padding + 5f, IconSize - 10f, summaryHeight - 10f);
            }
            AvLay.Place(title.rectTransform, Padding, Padding, textWidth, titleHeight);
            AvLay.Place(detail.rectTransform, Padding, Padding + detailTop, textWidth, detailHeight);
            if (canCall) AvLay.Place(Call.Rect, Padding, actionY, primaryW, buttonHeight);
            AvLay.Place(Supply.Rect, width - Padding - secondaryW, stack ? actionY + buttonHeight + Gap : actionY, secondaryW, buttonHeight);
        }
        if (stack) actionY += buttonHeight + Gap;
        return actionY + buttonHeight + Padding;
    }

    public override void Restyle()
    {

        frame.Paint(AvStyleHost.FuiColor("surface", AvTheme.Surface), AvInk.Hairline.WithAlpha(0.45f));

        silhouetteWell.Paint(AvStyleHost.FuiColor("surface-sunken", AvInk.Ground), Color.clear);
        silhouetteWell.SetBracket(5f, AvInk.Dim.WithAlpha(.52f));
        AvBind.Color(title, AvInk.Ink); AvBind.Color(icon, Color.Lerp(AvInk.Ink, AvInk.Select, .38f)); AvBind.Color(detail, AvInk.Dim); Call.Restyle(); Supply.Restyle();
    }
}

internal static class MemberLine
{
    public static string Task(in SnapshotMember m, string targetCode)
    {
        var duty = (MemberDuty)m.Duty;
        if (duty == MemberDuty.Engaged && !string.IsNullOrEmpty(targetCode)) return "ATK " + targetCode;
        string state = WingRows.State(m);
        return duty == MemberDuty.Formation ? "Form · " + state : state;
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
