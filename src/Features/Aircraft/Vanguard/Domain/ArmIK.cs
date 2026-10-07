using UnityEngine;

namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal static class ArmIK
    {
        public static Vector3 Elbow(Vector3 shoulder, Vector3 target, Vector3 pole, float upper, float lower, out Vector3 end)
        {
            Vector3 d = target - shoulder;
            float dist = d.magnitude;
            Vector3 dir = dist > 1e-4f ? d / dist : pole.sqrMagnitude > 1e-6f ? pole.normalized : Vector3.up;
            dist = Mathf.Clamp(dist, Mathf.Abs(upper - lower) + 1e-3f, upper + lower - 1e-3f);
            end = shoulder + dir * dist;
            float along = (upper * upper - lower * lower + dist * dist) / (2f * dist);
            float height = Mathf.Sqrt(Mathf.Max(0f, upper * upper - along * along));
            Vector3 perp = pole - dir * Vector3.Dot(pole, dir);
            if (perp.sqrMagnitude < 1e-6f) perp = Vector3.Cross(dir, Mathf.Abs(dir.y) < 0.9f ? Vector3.up : Vector3.right);
            return shoulder + dir * along + perp.normalized * height;
        }
    }
}
