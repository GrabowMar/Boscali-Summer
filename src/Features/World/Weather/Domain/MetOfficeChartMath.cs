using System;

namespace BoscaliSummer.Features.Weather.Domain
{
    internal static class MetChartMath
    {
        public const float RangeKm = 150f;

        public static float Fin(float v) => float.IsNaN(v) || float.IsInfinity(v) ? 0f : v;

        public static bool Nearest(float camX, float camZ, MetFront front, out float distKm, out float bearingDeg)
        {
            distKm = float.MaxValue; bearingDeg = 0f;
            if (front == null || front.Count < 2) return false;
            camX = Fin(camX); camZ = Fin(camZ);
            float bx = camX, bz = camZ;
            for (int i = 0; i + 1 < front.Count; i++)
            {
                float ax = front.X[i], az = front.Z[i], dx = front.X[i + 1] - ax, dz = front.Z[i + 1] - az;
                float len2 = dx * dx + dz * dz;
                float t = len2 < 1e-9f ? 0f : ((camX - ax) * dx + (camZ - az) * dz) / len2;
                t = t < 0f ? 0f : t > 1f ? 1f : t;
                float px = ax + dx * t, pz = az + dz * t;
                float d = (float)Math.Sqrt((px - camX) * (px - camX) + (pz - camZ) * (pz - camZ));
                if (d < distKm) { distKm = d; bx = px; bz = pz; }
            }
            bearingDeg = distKm < 1e-4f ? 0f : WeatherMath.VectorToHeading(bx - camX, bz - camZ);
            return true;
        }

        public static int NextFronts(MetOfficeModel m, int[] order, float[] distances)
        {
            int n = 0;
            for (int i = 0; i < m.FrontCount && n < order.Length; i++)
            {
                if (!Nearest(m.CamX, m.CamZ, m.Fronts[i], out float d, out _)) continue;
                int at = n++;
                while (at > 0 && distances[at - 1] > d) { order[at] = order[at - 1]; distances[at] = distances[at - 1]; at--; }
                order[at] = i; distances[at] = d;
            }
            return n;
        }
    }
}
