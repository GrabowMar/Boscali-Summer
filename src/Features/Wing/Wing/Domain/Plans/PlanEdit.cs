using BoscaliSummer.Features.Wing.Domain.Tasks;
namespace BoscaliSummer.Features.Wing.Domain.Plans
{
    internal static class PlanEdit
    {
        public static float OrbitSeconds = 180f;

        public static bool EndPoint(PlanStep p, out float x, out float z)
        {
            x = z = 0f;
            if (p?.Points == null || p.Points.Length == 0 || p.Kind == PlanKind.Attack) return false;
            Waypoint w = p.Points[p.Points.Length - 1];
            x = w.X;
            z = w.Z;
            return true;
        }
    }
}
