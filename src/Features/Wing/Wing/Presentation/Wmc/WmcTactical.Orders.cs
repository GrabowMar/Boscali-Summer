using System.Text;
using UnityEngine;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Flight.Limits;
using BoscaliSummer.Core.Math;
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
using BoscaliSummer.Features.Wing.Networking;
using BoscaliSummer.Features.Wing.Runtime;
using BoscaliSummer.Features.Wing.Runtime.Chatter;
using BoscaliSummer.Features.Wing.Runtime.Personnel;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Wing.Presentation.Wmc
{
    internal sealed partial class WmcTactical
    {
        private AvRow cueRow;
        private AvControl here, cancel;
        private WmcScopeBar scopeBar;
        private WmcCommandCard card;
        private WmcQueueLane queue;
        private AvSection orderSection;
        private AvButtons referenceToggle;
        private WmcLabeledButtons reactRow;
        private bool referenceOpen;
        private int callCell = -1;
        private string callBlocker;
        private readonly AvControl[] grid = new AvControl[OrderGrid.Rows * OrderGrid.Columns];
        private readonly AvControl[] react = new AvControl[5];
        private readonly GridCell[] shownCells = new GridCell[OrderGrid.Rows * OrderGrid.Columns];
        private readonly string[] shownTips = new string[OrderGrid.Rows * OrderGrid.Columns];
        private readonly bool[] shownEnabled = new bool[OrderGrid.Rows * OrderGrid.Columns];
        private readonly int[] ledBits = new int[32];
        private readonly ConfirmGate dismissGate = new ConfirmGate();
        private readonly ConfirmGate queueGate = new ConfirmGate();
        private readonly StringBuilder lineText = new StringBuilder(96);
        private static readonly string[] LedWords = new string[16];
        private int cueKey = int.MinValue, queueKey = int.MinValue;
        private string reactWhy;
        private bool helosShown, gridBuilt, reactOn = true;

        private void BuildOrders(AvFlow f)
        {
            scopeBar = f.Add(new WmcScopeBar(f.Content, "ORDERS TO"));

            cueRow = f.Add(new AvRow(f.Content));
            here = cueRow.AddTrailing(new AvControl.Spec("HERE", Here));
            here.Help = "Orbit or hold where the scope is now.";
            cancel = cueRow.AddTrailing(new AvControl.Spec("CANCEL", () => last?.Map.Disarm(), AvButtonStyle.Quiet));
            cancel.Help = "Disarm the map order (Esc does too).";
            cueRow.Rect.gameObject.SetActive(false);

            referenceToggle = f.Buttons(new AvControl.Spec("SHOW COMMAND REFERENCE", ToggleReference, AvButtonStyle.Quiet, AvIcon.ChevronDown));
            referenceToggle.Controls[0].Cue = AvUiCue.Navigate;
            orderSection = f.Section(AvIcon.Flag, "ORDERS", "WING KEY + LETTER");
            BuildGrid(f);
        }

        private void BuildGrid(AvFlow f)
        {
            card = f.Add(new WmcCommandCard(f.Content, PressCell));
            for (int k = 0; k < grid.Length; k++) grid[k] = card.Cells[k];
            SetGrid(false);
            var reactSpecs = new AvControl.Spec[react.Length];
            for (int i = 0; i < react.Length; i++)
            {
                int k = i;
                reactSpecs[i] = new AvControl.Spec(OrderGrid.React[i].Label, () => PressReact(k));
            }
            reactRow = f.Add(new WmcLabeledButtons(f.Content, OrderGrid.ReactLabel, WmcState.Of(OrderGrid.ReactRail), reactSpecs));
            for (int i = 0; i < react.Length; i++)
            {
                react[i] = reactRow.Controls[i];
                react[i].Help = OrderGrid.React[i].Tip;
            }

            queue = f.Add(new WmcQueueLane(f.Content, RunQueue, ClearQueue));
            queue.SetHint("SHIFT + MAP ORDER ADDS");
            queue.Rect.gameObject.SetActive(false);
            queue.Run.Help = "Run the plan steps queued in this lane, element by element.";
            queue.Clear.Help = "Empty the queued plan (a running one stops first: press twice).";
            UpdateReference(true);
        }

        private void SetGrid(bool helos)
        {
            if (gridBuilt && helos == helosShown) return;
            gridBuilt = true;
            helosShown = helos;
            for (int r = 0; r < OrderGrid.Rows; r++)
                for (int col = 0; col < OrderGrid.Columns; col++)
                {
                    int k = r * OrderGrid.Columns + col;
                    GridCell cell = OrderGrid.At(r, col, helos);
                    if (shownCells[k].Id == cell.Id) continue;
                    shownCells[k] = cell;
                    if (cell.Order == GridOrder.Call) callCell = k;
                    shownTips[k] = null;
                    card.SetFace(k, cell.Label, cell.Input);
                }
        }

        private void PressCell(int k)
        {
            if (last == null) return;
            GridCell cell = shownCells[k];
            if (!cell.Built) return;
            WmcMotion.Punch(grid[k]);
            if (cell.Map != MapMode.Off)
            {
                if (last.Map.Mode == cell.Map) last.Map.Disarm();
                else last.Map.Arm(last, cell.Map);
                return;
            }
            WmcUi.Order(last, () =>
            {
                WingScope scoped = last.Scope;
                switch (cell.Order)
                {
                    case GridOrder.Detach: Detach(); break;
                    case GridOrder.Dismiss:
                        if (!dismissGate.Press("dismiss", Time.unscaledTime))
                        {
                            WingToast.Show("Release every wingman to the game's AI? Press DISMISS again");
                            return;
                        }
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
            WmcUi.Order(last, () =>
            {
                WingOrders.Run(new WingOrder { Kind = OrderKind.Maneuver, Number = OrderGrid.React[i].Number, Scope = last.Scope });
                FlashScope();
            });
        }

        private void Detach()
        {
            if (last.Scope.Kind == ScopeKind.Wing)
            {
                WingToast.Show("Select the wingmen to detach");
                return;
            }
            if (!Centroid(out Vec3 c, out _)) return;
            Waypoint at = Waypoint.At(c.X, c.Z);
            at.Altitude = c.Y;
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
                Waypoint at = Waypoint.At(c.X, c.Z);
                at.Altitude = c.Y;
                WingTask task = mode == MapMode.Hold ? WingTask.Hold(at, Vec3.HeadingDeg(v)) : WingTask.Orbit(at);
                if (WingOrders.Run(WingOrder.Tasked(task, last.Scope)).Accepted)
                {
                    last.Map.Disarm();
                    FlashScope();
                }
            });
        }

        private bool Centroid(out Vec3 pos, out Vec3 vel)
        {
            pos = vel = Vec3.Zero;
            if (last?.Wing == null) return false;
            int n = 0;
            foreach (WingMember m in last.Wing.Members)
            {
                if (m.Released || !m.Alive || (object)m.Aircraft == null) continue;
                uint id = m.Aircraft.persistentID.Id;
                int i = WingRows.IndexOf(last.Rows, last.Count, id);
                if (i < 0 || !last.InScope(last.Rows[i])) continue;
                pos += m.Last.Pos;
                vel += m.Last.Vel;
                n++;
            }
            if (n == 0) return false;
            pos *= 1f / n;
            vel *= 1f / n;
            return true;
        }

        private void RefreshOrders(WmcContext c)
        {
            if (c.Count > 0) referenceOpen = false;
            UpdateReference(c.Count == 0);
            scopeBar.SetShown(c.Count > 0);
            scopeBar.Refresh(c);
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
                bool on = why == null;
                string tip = why ?? cell.Tip;
                if (on != shownEnabled[k] || tip != shownTips[k])
                {
                    shownEnabled[k] = on;
                    shownTips[k] = tip;
                    grid[k].Interactable = on;
                    grid[k].Help = tip;
                }
                grid[k].Latched = cell.Map != MapMode.Off ? c.Map.Mode == cell.Map
                    : cell.Order == GridOrder.Ecm ? JammingInScope(c)
                    : cell.Order == GridOrder.Dismiss && dismissGate.IsArmed("dismiss", Time.unscaledTime);
                card.SetLed(k, LedWords[ledBits[(int)cell.Order] & 15]);
            }
            RefreshReact(c);
            RefreshQueue(c);
        }

        private void ToggleReference()
        {
            if (last == null || last.Count > 0) return;
            referenceOpen = !referenceOpen;
            UpdateReference(true);
            flow.Relayout();
        }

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
            orderSection.SetShown(show);
            card.SetShown(show);
            reactRow.SetShown(show);
        }

        private void CallFromRoster()
        {
            if (last != null && last.CanOrder && callBlocker == null && callCell >= 0) PressCell(callCell);
        }

        static WmcTactical()
        {
            for (int bits = 0; bits < LedWords.Length; bits++)
            {
                string s = "";
                for (int e = 0; e < ElementRoster.MaxElements; e++)
                    if ((bits & (1 << e)) != 0) s += ElementRoster.Letter(e);
                LedWords[bits] = s;
            }
        }

        private void ComputeLeds(WmcContext c)
        {
            System.Array.Clear(ledBits, 0, ledBits.Length);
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
                        case TaskKind.Move:
                        case TaskKind.Route: o = GridOrder.Move; break;
                        case TaskKind.Patrol: o = word == "SWEEP" ? GridOrder.Sweep : GridOrder.Patrol; break;
                        case TaskKind.Orbit: o = word == "CAP" ? GridOrder.Cap : GridOrder.Orbit; break;
                        case TaskKind.Hold: o = GridOrder.Hold; break;
                    }
                }
                ledBits[(int)o] |= bit;
            }
            for (int i = 0; i < c.Count; i++)
            {
                var duty = (MemberDuty)c.Rows[i].Duty;
                int bit = 1 << (c.Rows[i].Element & 3);
                if (duty == MemberDuty.Recovering) ledBits[(int)GridOrder.Rtb] |= bit;
                else if (duty == MemberDuty.Engaged) ledBits[(int)GridOrder.Engage] |= bit;
            }
        }

        private void RefreshCue(WmcContext c)
        {
            MapMode mode = c.Map.Mode;
            bool armed = mode != MapMode.Off;
            bool showHere = armed && (mode == MapMode.Orbit || mode == MapMode.Hold);
            if (here.gameObject.activeSelf != showHere) here.gameObject.SetActive(showHere);
            if (cancel.gameObject.activeSelf != armed) cancel.gameObject.SetActive(armed);
            if (cueRow.Rect.gameObject.activeSelf != armed)
            {
                cueRow.Rect.gameObject.SetActive(armed);
                relayout = true;
            }
            int key = armed ? 1000 + (int)mode : 3000;
            if (key == cueKey) return;
            cueKey = key;
            if (armed) cueRow.Set(AvStates.Glyph(AvState.Caution) + WmcWords.Banner(mode), "", "", AvState.Caution);
            relayout = true;
        }

        private void RefreshReact(WmcContext c)
        {
            bool flying = false;
            for (int i = 0; i < c.Count && !flying; i++)
                flying = c.InScope(c.Rows[i]) && (MemberDuty)c.Rows[i].Duty == MemberDuty.Formation;
            bool on = c.CanOrder && flying;
            string why = !c.CanOrder ? "Orders are host only for now" : "Nobody in scope is flying in formation";
            if (on == reactOn && (on || ReferenceEquals(why, reactWhy))) return;
            reactOn = on;
            reactWhy = why;
            for (int i = 0; i < react.Length; i++)
            {
                react[i].Interactable = on;
                react[i].Help = on ? OrderGrid.React[i].Tip : why;
            }
        }

        private void RefreshQueue(WmcContext c)
        {
            WingPlans plans = c.CanOrder ? WingPlans.Instance : null;
            WingPlan plan = plans?.Plan;
            int steps = 0;
            if (plan != null) for (int l = 0; l < WingPlan.Lanes; l++) steps += plan.Steps[l].Count;
            bool show = plans != null && (steps > 0 || plans.Running);
            if (queue.Rect.gameObject.activeSelf != show)
            {
                queue.Rect.gameObject.SetActive(show);
                relayout = true;
            }
            if (!show) return;
            queue.Run.Interactable = steps > 0 && !plans.Running;
            queue.Clear.Interactable = steps > 0;
            int key = steps * 131 + (c.CanOrder ? 2 : 0) + (plans != null && plans.Running ? 4 : 0) + (plans != null && plans.Completed ? 8 : 0)
                      + c.ScopeElement * 8191;

            PlanRunner runner = plans != null && (plans.Running || plans.Completed) ? plans.Runner : null;
            int lanes = 0;
            for (int e = 0; e < ElementRoster.MaxElements; e++)
            {
                if (!c.HasElement(e)) continue;
                lanes++;
                WingPlanner p = c.Wing != null && !c.Client && c.Wing.Roster.InUse(e) ? c.Wing.PlannerOf(e) : null;
                key = key * 31 + (p != null && p.Active ? (int)p.Current.Kind + 1 : 0) + (plan != null ? plan.Steps[e].Count * 17 : 0);

                if (plan != null)
                    for (int s = 0; s < plan.Steps[e].Count; s++)
                        key = (key * 31 + (int)plan.Steps[e][s].Kind) * 7 + (runner != null ? (int)runner.State(e, s) : 0);
            }
            if (key == queueKey) return;
            queueKey = key;
            int line = 0;
            for (int e = 0; e < ElementRoster.MaxElements; e++)
            {
                if (!c.HasElement(e)) continue;
                queue.SetLine(line++, QueueLine(c, plans, e));
            }
            for (int i = line; i < WmcQueueLane.Lines; i++) queue.SetLine(i, null);
            queue.SetCount(line);
            relayout = true;
        }

        private string QueueLine(WmcContext c, WingPlans plans, int e)
        {
            lineText.Length = 0;
            lineText.Append("<color=#").Append(ColorUtility.ToHtmlStringRGB(QueueColor(e))).Append('>').Append(ElementRoster.Letter(e)).Append("</color>  ");
            WingPlanner p = c.Wing != null && !c.Client && c.Wing.Roster.InUse(e) ? c.Wing.PlannerOf(e) : null;
            lineText.Append("NOW ").Append(p == null ? (e == 0 ? "FORM UP" : WmcText.Unknown)
                : !p.Active ? "FORM UP"
                : TaskCard.Short(p.Current, p.Leg, p.Lead != null ? p.Lead.Position : Vec3.Zero, p.Lead != null ? p.Lead.Speed : 0f));
            if (plans == null) return lineText.ToString();
            int shown = 0, hidden = 0;
            PlanRunner runner = plans.Running || plans.Completed ? plans.Runner : null;
            for (int s = 0; s < plans.Plan.Steps[e].Count; s++)
            {
                StepState st = runner != null ? runner.State(e, s) : StepState.Pending;
                if (st == StepState.Done || st == StepState.Skipped) continue;
                if (shown >= 3)
                {
                    hidden++;
                    continue;
                }
                lineText.Append(" → ").Append(PlanWords.Kind(plans.Plan.Steps[e][s].Kind));
                shown++;
            }
            if (hidden > 0) lineText.Append(" +").Append(hidden);
            if (shown == 0) lineText.Append("  · NOTHING QUEUED");
            return lineText.ToString();
        }

        private static Color QueueColor(int e) => e == 0 ? AvStyleHost.FuiColor("friendly", AvTheme.Friendly)
            : e == 1 ? AvStyleHost.FuiColor("caution", AvTheme.RailCaution) : e == 2 ? AvStyleHost.FuiColor("ready", AvTheme.RailReady)
            : AvStyleHost.FuiColor("info", AvTheme.RailInfo);

        private void RunQueue()
        {
            WingPlans plans = WingPlans.Instance;
            if (plans == null || plans.Running || last == null || !last.CanOrder) return;
            var errors = plans.Execute();
            if (errors != null && errors.Count > 0) WingToast.Show("Plan: " + errors[0]);
            else WingToast.Show("Plan running");
            queueKey = int.MinValue;
        }

        private void ClearQueue()
        {
            WingPlans plans = WingPlans.Instance;
            if (plans == null || last == null || !last.CanOrder) return;

            if (plans.Running && !queueGate.Press("clear", Time.unscaledTime))
            {
                WingToast.Show("CLEAR again to stop the running plan and drop it");
                return;
            }
            plans.Clear();
            queueKey = int.MinValue;
        }

        private static bool JammingInScope(WmcContext c)
        {
            if (c.Wing == null || c.Client) return false;
            foreach (WingMember m in c.Wing.Members)
            {
                if (float.IsNaN(m.JamUntil) || (object)m.Aircraft == null) continue;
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
                if (m.Released || (object)m.Aircraft == null) continue;
                bool helo = m.Profile != null && m.Profile.Class != AirframeClass.FixedWing;
                if (helo) inWing = true;
                int i = WingRows.IndexOf(c.Rows, c.Count, m.Aircraft.persistentID.Id);
                if (i < 0 || !c.InScope(c.Rows[i])) continue;
                if (helo) any = true;
                else jets = true;
            }
            all = any && !jets;
        }
    }
}
