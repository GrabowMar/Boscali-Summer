using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.Support.Domain.Fronts
{
    internal static class FrontPlacement
    {
        internal readonly struct Base
        {
            public readonly int Id;
            public readonly float X, Z;
            public readonly bool Ours, Carrier, Land;

            public Base(int id, float x, float z, bool ours, bool carrier, bool land) { Id = id; X = x; Z = z; Ours = ours; Carrier = carrier; Land = land; }
        }

        private static float Dist(float ax, float az, float bx, float bz)
        {
            float dx = ax - bx, dz = az - bz;
            return (float)Math.Sqrt(dx * dx + dz * dz);
        }

        public static int NearestHeld(IReadOnlyList<Base> bases, float x, float z, float within, bool allowCarrier)
        {
            int best = -1; float bestD = within;
            for (int i = 0; i < bases.Count; i++)
            {
                Base b = bases[i];
                if (!b.Ours || (b.Carrier && !allowCarrier)) continue;
                float d = Dist(x, z, b.X, b.Z);
                if (d <= bestD) { bestD = d; best = i; }
            }
            return best;
        }

        public static bool OwnGround(IReadOnlyList<Base> bases, float x, float z)
        {
            bool ours = false; float bestD = float.PositiveInfinity;
            for (int i = 0; i < bases.Count; i++)
            {
                if (!bases[i].Land) continue;
                float d = Dist(x, z, bases[i].X, bases[i].Z);
                if (d < bestD) { bestD = d; ours = bases[i].Ours; }
            }
            return ours;
        }

        public static readonly float[] CampRings = { 400f, 800f, 1500f };
        public const int CampBearings = 12;

        public static void CampSpots(IReadOnlyList<Base> bases, float x, float z, List<(float X, float Z)> into) =>
            Spots(x, z, into, (cx, cz) => OwnGround(bases, cx, cz));

        public static void TruckSpots(IReadOnlyList<(float X, float Z)> centers, float x, float z, float reach, List<(float X, float Z)> into) =>
            Spots(x, z, into, (cx, cz) => WithinReach(centers, cx, cz, reach));

        private static void Spots(float x, float z, List<(float X, float Z)> into, Func<float, float, bool> keep)
        {
            into.Clear();
            if (keep(x, z)) into.Add((x, z));
            foreach (float r in CampRings)
                for (int step = 0; step < CampBearings; step++)
                {
                    double angle = step * 5 % CampBearings * 2.0 * Math.PI / CampBearings;
                    float cx = x + (float)(Math.Sin(angle) * r), cz = z + (float)(Math.Cos(angle) * r);
                    if (keep(cx, cz)) into.Add((cx, cz));
                }
        }

        public static bool WithinReach(IReadOnlyList<(float X, float Z)> centers, float x, float z, float reach)
        {
            for (int i = 0; i < centers.Count; i++) if (Dist(x, z, centers[i].X, centers[i].Z) <= reach) return true;
            return false;
        }
    }
}
