using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Flight.Limits;
using BoscaliSummer.Core.Services;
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
using BoscaliSummer.Features.Wing.Runtime;
using BoscaliSummer.Features.Wing.Runtime.Chatter;
using BoscaliSummer.Features.Wing.Runtime.Personnel;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Wing.Presentation.Wmc
{
    internal sealed class WmcRoute : IWmcPage
    {
        private const string EmptyLegs = "NO POINTS · PRESS DRAW, THEN RIGHT-CLICK THE MAP";

        private AvFlow flow;
        private WmcContext last;
        private AvSection legsSection;
        private WmcLegTable legs;
        private AvStepper altStepper, spdStepper;
        private AvSegmented loopRow;
        private AvRow apRow;
        private AvControl apNav, apOff;
        private readonly RouteData data = new RouteData();
        private AvControl draw, action, del, skip, send, undo, clear;
        private string altText = "", spdText = "", legsShown, apNoteShown;
        private int loopValue = -1;

        public string Hint => "DRAW, then right-click the map to add points; SEND flies them. NAV flies your own aircraft along them.";

        public string Alert => null;

        public void Build(AvFlow pageFlow, AvTicker ticker, int pageIndex)
        {
            flow = pageFlow;
            legsSection = flow.Section(AvIcon.MapPin, "ROUTE", EmptyLegs);

            AvControl[] tools = flow.Buttons(
                new AvControl.Spec("DRAW", ToggleDraw, AvButtonStyle.Default, AvIcon.MapPin),
                new AvControl.Spec("UNDO", () => EditDraft(d => d.Undo())),
                new AvControl.Spec("CLEAR", () => EditDraft(d => d.Clear()))).Controls;
            draw = tools[0];
            undo = tools[1];
            clear = tools[2];
            draw.Help = "Right-click the map to add route points while DRAW is lit.";

            legs = flow.Add(new WmcLegTable(flow.Content, PickPoint));

            flow.Section(AvIcon.Pencil, "POINT", "THE SELECTED ONE, OR NEW POINTS");
            altStepper = flow.Add(new AvStepper(flow.Content, "ALTITUDE", () => altText, () => EditDraft(d => d.StepAltitude(-1)),
                () => EditDraft(d => d.StepAltitude(+1))));
            spdStepper = flow.Add(new AvStepper(flow.Content, "SPEED", () => spdText, () => EditDraft(d => d.StepSpeed(-1)),
                () => EditDraft(d => d.StepSpeed(+1))));
            altStepper.Minus.Help = altStepper.Plus.Help = "Altitude of the selected point, or of new route points (AUTO: the task's own).";
            spdStepper.Minus.Help = spdStepper.Plus.Help = "Speed of the selected point, or of new route points (AUTO: cruise).";
            AvControl[] edit = flow.Buttons(
                new AvControl.Spec("ACTION", () => EditDraft(d => d.CycleAction())),
                new AvControl.Spec("DEL PT", () => EditDraft(d => d.RemoveSelected()), AvButtonStyle.Default, AvIcon.X)).Controls;
            action = edit[0];
            del = edit[1];

            flow.Section(AvIcon.PlayerPlay, "FLY", "THE WING FLIES THE DRAFT");
            loopRow = flow.Add(AvSegmented.Strip(flow.Content, new[] { "ONCE", "LOOP", "PING-PONG" }, () => loopValue, SetLoop));
            string[] loopTips = { "Fly the route once.", "Fly the route round and round.", "Fly the route back and forth." };
            for (int i = 0; i < loopTips.Length; i++)
            {
                loopRow.Options[i].Help = loopTips[i];
            }
            AvControl[] fly = flow.Buttons(
                new AvControl.Spec("SEND TO WING", Send, AvButtonStyle.Primary, AvIcon.CircleCheck),
                new AvControl.Spec("SKIP LEG", () => WmcUi.Order(last, () => WingOrders.Run(WingOrder.Of(OrderKind.SkipLeg, last.Scope))))).Controls;
            send = fly[0];
            skip = fly[1];

            flow.Section(AvIcon.Plane, "MY AUTOPILOT", "NAV · COUPLED TO ROUTE");
            apRow = flow.Add(new AvRow(flow.Content));
            apNav = apRow.AddTrailing(new AvControl.Spec("NAV", PressNav));
            apOff = apRow.AddTrailing(new AvControl.Spec("AP OFF", PressOff, AvButtonStyle.Quiet));
            apNav.Help = "Fly the route you drew (or the scope's route when the draft is empty).";
            apOff.Help = "Autopilot off.";
        }

        public void Shown(WmcContext c)
        {
        }

        public void Refresh(WmcContext c)
        {
            last = c;
            RefreshRoute(c);
        }

        private void ToggleDraw()
        {
            if (last == null) return;
            last.Map.Arm(last, last.Map.Mode == MapMode.Route ? MapMode.Off : MapMode.Route);
        }

        private void EditDraft(System.Action<RouteDraft> edit)
        {
            if (last != null) edit(last.Draft);
        }

        private void SetLoop(int target)
        {
            if (last == null) return;
            for (int i = 0; i < 3 && (int)last.Draft.Loop != target; i++) last.Draft.CycleLoop();
        }

        private void PickPoint(int item)
        {
            if (last != null && !data.ReadOnly) last.Draft.Select(item);
        }

        private void Send()
        {
            WmcMotion.Punch(send);
            WmcUi.Order(last, () =>
            {
                if (!last.Draft.TryTask(out WingTask task, out string why))
                {
                    WingToast.Show(why);
                    return;
                }
                if (!WingOrders.Run(WingOrder.Tasked(task, last.Scope)).Accepted) return;
                last.Draft.Clear();
                if (last.Map.Mode == MapMode.Route) last.Map.Disarm();
            });
        }

        private void PressOff()
        {
            if (!ModuleServices.TryGet(out IPlayerAutopilot ap)) WingToast.Show("Autopilot unavailable");
            else ap.Command(AutopilotCommand.Off);
        }

        private void PressNav()
        {
            if (!ModuleServices.TryGet(out IPlayerAutopilot ap))
            {
                WingToast.Show("Autopilot unavailable");
                return;
            }
            RouteDraft d = last?.Draft;
            if (d != null && d.Count > 0)
            {
                var pts = new NavPoint[d.Count];
                for (int i = 0; i < pts.Length; i++) pts[i] = ToNav(d[i]);
                ap.EngageNav(pts, pts.Length);
                return;
            }
            WingPlanner p = last?.Wing != null && !last.Client && last.Wing.Roster.InUse(last.ScopeElement) ? last.Wing.PlannerOf(last.ScopeElement) : null;
            WingTask task = p != null && p.Active ? p.Current : null;
            bool path = task != null && (task.Kind == TaskKind.Move || task.Kind == TaskKind.Route || task.Kind == TaskKind.Patrol);
            NavPoint[] route = null;
            if (path)
            {
                route = new NavPoint[task.Points.Length];
                for (int i = 0; i < route.Length; i++) route[i] = ToNav(task.Points[i]);
            }
            ap.EngageNav(route, route != null ? route.Length : 0);
        }

        private static NavPoint ToNav(Waypoint w) => new NavPoint { X = w.X, Z = w.Z, Altitude = w.Altitude, Speed = w.Speed };

        private void Collect(WmcContext c, WingPlanner p)
        {
            data.Reset();
            RouteDraft d = c.Draft;
            Waypoint[] task = null;
            if (d.Count == 0 && p != null && p.Active && p.Current != null && p.Current.Points != null && p.Current.Points.Length > 0
                && (p.Current.Kind == TaskKind.Move || p.Current.Kind == TaskKind.Route || p.Current.Kind == TaskKind.Patrol))
                task = p.Current.Points;
            int n = task != null ? Mathf.Min(task.Length, RouteData.Max) : d.Count;
            data.Count = n;
            data.ReadOnly = task != null;
            data.Selected = task != null ? -1 : d.Selected;
            data.Current = task != null ? Mathf.Clamp(p.Leg, 0, n - 1) : -1;
            for (int i = 0; i < n; i++)
            {
                Waypoint wp = task != null ? task[i] : d[i];
                data.Alt[i] = float.IsNaN(wp.Altitude) ? "AUTO" : AvNum.Fixed(wp.Altitude, 0);
                data.Spd[i] = float.IsNaN(wp.Speed) ? "AUTO" : AvNum.Fixed(wp.Speed * 3.6f, 0);
                data.At[i] = RouteDraft.ActionText(wp);
            }
        }

        private void RefreshRoute(WmcContext c)
        {
            WingService w = c.Wing;
            WingPlanner p = w != null && !c.Client && w.Roster.InUse(c.ScopeElement) ? w.PlannerOf(c.ScopeElement) : null;
            RouteDraft d = c.Draft;
            draw.Latched = c.Map.Mode == MapMode.Route;
            draw.Interactable = c.CanOrder;
            Collect(c, p);
            Show(d);

            bool any = d.Count > 0, picked = d.Selected >= 0, canSkip = c.CanOrder && p != null && p.Active && p.Leg >= 0;
            Gate(action, picked, "Click a point row first", "The selected point's arrival: orbit 2 min, land, cargo, none.");
            Gate(del, picked, "Click a point row first", "Remove the selected point.");
            Gate(send, any && c.CanOrder, !c.CanOrder ? "Orders are host only for now" : "Add points first",
                "Fly the draft: one point is a MOVE, more a ROUTE; LOOP or PING-PONG makes a patrol.");
            Gate(undo, any, "The draft is empty", "Remove the last point.");
            Gate(clear, any, "The draft is empty", "Empty the draft.");
            Gate(skip, canSkip, "The scope has no route leg to skip", "The scope's task goes on to its next point now.");
            foreach (AvControl o in loopRow.Options) if (o.Interactable != any) o.Interactable = any;
            RefreshAutopilot();
        }

        private void Show(RouteDraft d)
        {
            legs.Show(data);
            string note;
            if (data.Count == 0) note = EmptyLegs;
            else if (data.ReadOnly) note = "FLYING · LEG " + AvNum.Fixed(data.Current + 1, 0) + "/" + AvNum.Fixed(data.Count, 0);
            else note = AvNum.Fixed(data.Count, 0) + " PTS · " + RouteDraft.LoopText(d.Loop);
            if (note != legsShown)
            {
                legsShown = note;
                legsSection.SetCaption(note);
            }
            float alt = d.Selected >= 0 ? d[d.Selected].Altitude : d.Altitude, spd = d.Selected >= 0 ? d[d.Selected].Speed : d.Speed;
            string altNow = RouteDraft.AltitudeText(alt), spdNow = RouteDraft.SpeedText(spd);
            if (altNow != altText)
            {
                altText = altNow;
                altStepper.Refresh();
            }
            if (spdNow != spdText)
            {
                spdText = spdNow;
                spdStepper.Refresh();
            }
            if ((int)d.Loop != loopValue)
            {
                loopValue = (int)d.Loop;
                loopRow.Refresh();
            }
        }

        private static void Gate(AvControl b, bool on, string why, string tip)
        {
            b.Interactable = on;
            string help = on ? tip : why;
            if (!ReferenceEquals(b.Help, help)) b.Help = help;
        }

        private void RefreshAutopilot()
        {
            if (!ModuleServices.TryGet(out IPlayerAutopilot ap))
            {
                SetApNote("AUTOPILOT UNAVAILABLE", AvState.Inert);
                return;
            }
            apNav.Latched = ap.NavActive;
            apOff.Latched = !ap.Engaged;
            string text = ap.Status;
            SetApNote(text.Length > 0 ? text : "AUTOPILOT DISENGAGED", text.Length > 0 ? AvState.Ready : AvState.Inert);
        }

        private void SetApNote(string text, AvState state)
        {
            if (text == apNoteShown) return;
            apNoteShown = text;
            apRow.Set(text, "", "", state);
            flow.RequestRelayout();
        }
    }
}
