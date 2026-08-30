using BoscaliSummer.Core.Math;
namespace BoscaliSummer.Core.Flight.Guidance
{
    internal sealed class NavFollower
    {
        public static float MinCapture = 600f, LeadSeconds = 12f, Clearance = 150f;

        private NavPoint[] points = System.Array.Empty<NavPoint>();
        private Vec3 legFrom;
        private bool haveFrom;

        public int Count { get; private set; }
        public int Index { get; private set; }
        public bool Active { get; private set; }

        public static float CaptureRadius(float speed) => System.Math.Max(MinCapture, speed * LeadSeconds);

        public void Load(NavPoint[] route, int count)
        {
            int n = route == null ? 0 : System.Math.Min(count, route.Length);
            if (points.Length < n) points = new NavPoint[n];
            for (int i = 0; i < n; i++) points[i] = route[i];
            Count = n;
            Index = 0;
            Active = n > 0;
            haveFrom = false;
        }

        public bool Step(Vec3 position, float speed, float floorY, float minSpeed, ref HoldSpec spec)
        {
            if (!Active) return false;
            if (!haveFrom)
            {
                legFrom = new Vec3(position.X, 0f, position.Z);
                haveFrom = true;
            }
            Aim(position, floorY, minSpeed, ref spec);
            NavPoint p = points[Index];
            var point = new Vec3(p.X, 0f, p.Z);
            if (!Reached(position, point, CaptureRadius(speed))) return true;
            Vec3 leg = point - legFrom;
            legFrom = point;
            Index++;
            if (Index >= Count)
            {
                if (leg.Horizontal.SqrLength > 1f) spec.HeadingDeg = Vec3.HeadingDeg(leg);
                Active = false;
                spec.Lateral = LateralHold.Heading;
                return false;
            }
            Aim(position, floorY, minSpeed, ref spec);
            return true;
        }

        private bool Reached(Vec3 position, Vec3 point, float radius)
        {
            Vec3 at = new Vec3(position.X, 0f, position.Z);
            if ((point - at).SqrLength <= radius * radius) return true;
            Vec3 leg = point - legFrom;
            float length = leg.Length;
            return length > 1f && Vec3.Dot(at - legFrom, leg * (1f / length)) >= length;
        }

        private void Aim(Vec3 position, float floorY, float minSpeed, ref HoldSpec spec)
        {
            NavPoint p = points[Index];
            spec.HeadingDeg = Vec3.HeadingDeg(new Vec3(p.X - position.X, 0f, p.Z - position.Z));
            if (!float.IsNaN(p.Altitude))
                spec.AltitudeM = float.IsNaN(floorY) ? p.Altitude : System.Math.Max(p.Altitude, floorY + Clearance);
            if (!float.IsNaN(p.Speed)) spec.SpeedMps = System.Math.Max(p.Speed, minSpeed);
        }
    }
}
