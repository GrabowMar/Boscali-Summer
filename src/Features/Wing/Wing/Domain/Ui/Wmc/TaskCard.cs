using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Domain.Ground;
using BoscaliSummer.Features.Wing.Domain.Tasks;
namespace BoscaliSummer.Features.Wing.Domain.Ui.Wmc
{
    internal static class TaskCard
    {
        public static string Short(WingTask task, int leg, Vec3 lead, float leadSpeed)
        {
            if (task == null || task.Kind == TaskKind.Form) return "FORM";
            string kind = AreaGuard.Word(task) ?? task.Kind.ToString().ToUpperInvariant();
            int n = task.Points?.Length ?? 0;
            if (n == 0) return kind;
            bool path = task.Kind == TaskKind.Move || task.Kind == TaskKind.Route || task.Kind == TaskKind.Patrol;
            int i = path ? System.Math.Max(0, System.Math.Min(n - 1, leg)) : 0;
            Waypoint p = task.Points[i];
            float d = (new Vec3(p.X, 0f, p.Z) - lead.Horizontal).Length;
            string eta = "ETA " + (leadSpeed > 1f ? WmcText.Clock(d / leadSpeed) : WmcText.Unknown);
            if (path) return n > 1 ? kind + " · LEG " + (i + 1) + "/" + n + " · " + eta : kind + " · " + eta;
            return d <= WingPlanner.ArriveRadius ? kind + " · ON STATION" : kind + " · " + eta;
        }
    }
}
