using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.DynamicOperations.Domain
{
    internal static class ObjectiveScopeRules
    {
        public const float StationHeightM = 50f;

        public const int MaxRings = 8;
        public const float RingReachM = 15000f;

        public static float DeadlineSeconds(string title) => title == OperationTitles.Title(OperationKind.Intercept) ? 600f : 1200f;

        public static bool GatedPhase(string title) =>
            title == "JOIN" || title == "COVER" || title == "HOLD" || title == "SURVEY" || title == "OBSERVE";

        public static bool Tracked(ObjectiveContact contact) => contact == ObjectiveContact.Fixed || contact == ObjectiveContact.Known;

        public static void Gates(float distanceM, float radiusM, float agl, ObjectiveContact contact, string blocker, out bool range, out bool alt, out bool los, out bool track)
        {
            range = distanceM <= radiusM;
            alt = agl >= StationHeightM;
            track = Tracked(contact);
            los = !(range && alt && track && !string.IsNullOrEmpty(blocker));
        }

        public static float Heading(float forwardX, float forwardZ) => (float)((Math.Atan2(forwardX, forwardZ) * 180.0 / Math.PI % 360.0 + 360.0) % 360.0);

        public static int PickRings(AirDefenceRing[] all, int count, float zoneX, float zoneZ, float ownX, float ownZ, AirDefenceRing[] into, float[] rank)
        {
            int n = 0;
            for (int i = 0; i < count && i < all.Length; i++)
            {
                AirDefenceRing ring = all[i];
                if (ring.Kind == AirDefenceKind.Sensor || !(ring.MaxRange > 0f) || float.IsNaN(ring.X) || float.IsNaN(ring.Z)) continue;
                float d = Math.Min(Scalar.Distance2D(ring.X, ring.Z, zoneX, zoneZ), Scalar.Distance2D(ring.X, ring.Z, ownX, ownZ));
                if (d - ring.MaxRange > RingReachM) continue;
                int at = n < into.Length ? n++ : -1;
                if (at < 0)
                {
                    int worst = 0;
                    for (int k = 1; k < into.Length; k++) if (rank[k] > rank[worst]) worst = k;
                    if (d >= rank[worst]) continue;
                    at = worst;
                }
                into[at] = ring;
                rank[at] = d;
            }
            return n;
        }
    }
}
