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
namespace BoscaliSummer.Features.Wing.Presentation.Wmc
{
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
            if (c == null || !c.CanOrder || plans == null)
            {
                WingToast.Show(c != null && c.Client ? "WMC: orders are host only for now" : "Wing Command is not ready");
                return;
            }
            if (plans.Running)
            {
                WingToast.Show("The plan is running: CLEAR on ORDERS · QUEUE stops it before you add steps");
                return;
            }
            Waypoint at = Waypoint.At(point.x, point.z);

            float r = (kind == PlanKind.Cap || kind == PlanKind.Sweep) && radius > 0f ? AreaGuard.Clamp(radius) : 0f;
            var step = new PlanStep { Kind = kind, Points = new[] { at }, Radius = r };

            if (kind == PlanKind.Orbit || kind == PlanKind.Cap || kind == PlanKind.Sweep)
            {
                step.End = PlanEnd.Time;
                step.EndSeconds = 300f;
            }
            int lane = c.ScopeElement;
            plans.ForgetRun();
            if (!plans.Plan.Add(lane, step))
            {
                WingToast.Show("Lane " + ElementRoster.Letter(lane) + " is full (12 steps)");
                return;
            }
            WingToast.Show("Queued " + PlanWords.Kind(kind) + " on " + ElementRoster.Letter(lane) + " (" + plans.Plan.Steps[lane].Count + "): RUN starts the queue");
        }
    }
}
