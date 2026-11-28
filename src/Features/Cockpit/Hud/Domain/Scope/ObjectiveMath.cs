using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Hud.Domain.Scope
{
    internal enum ObjectiveLine : byte { ContactLost, TooLow, NoSightline, NoTrack, Progress, Next }

    internal struct SamExposure
    {
        public float DistanceM, ReachM, MaskM, BearingDeg;
        public bool Inside;
    }

    internal static class ObjectiveMath
    {
        private static readonly float[] Ladder = { 1.2f, 2f, 3.2f, 5f, 8f, 12f, 20f, 32f, 50f, 80f, 130f, 200f };

        public const float ZoneShare = 0.4f;

        public const float OwnShare = 0.9f;

        public const float ConeCeilingM = 3000f;

        private static readonly float[] MetricBars = { 100f, 200f, 500f, 1000f, 2000f, 5000f, 10000f, 20000f, 50000f, 100000f };
        private static readonly float[] ImperialBars = { 926f, 1852f, 3704f, 9260f, 18520f, 37040f, 92600f };

        public static float ScaleBar(float pxPerKm, bool imperial, float maxPx)
        {
            float[] bars = imperial ? ImperialBars : MetricBars;
            float best = bars[0];
            for (int i = 0; i < bars.Length; i++) if (bars[i] / 1000f * pxPerKm <= maxPx) best = bars[i];
            return best;
        }

        public static float Need(float zoneRadiusKm, float ownDistanceKm) => Math.Max(zoneRadiusKm / ZoneShare, ownDistanceKm / OwnShare);

        public static float Range(float current, float need)
        {
            int cur = IndexOf(current);
            if (need > Ladder[cur]) return Ladder[Fit(need)];
            if (cur > 0 && need < Ladder[cur - 1] * 0.7f) return Ladder[Fit(need / 0.7f)];
            return Ladder[cur];
        }

        private static int Fit(float need)
        {
            for (int i = 0; i < Ladder.Length; i++) if (Ladder[i] >= need) return i;
            return Ladder.Length - 1;
        }

        private static int IndexOf(float range)
        {
            for (int i = 0; i < Ladder.Length; i++) if (Math.Abs(Ladder[i] - range) < 0.001f) return i;
            return Fit(range);
        }

        public static float Bearing(float dx, float dz) => (float)((Math.Atan2(dx, dz) * 180.0 / Math.PI % 360.0 + 360.0) % 360.0);

        public static float Relative(float bearing, float heading) => ((bearing - heading) % 360f + 360f) % 360f;

        public static float Distance(float ax, float az, float bx, float bz)
        {
            float dx = ax - bx, dz = az - bz;
            return (float)Math.Sqrt(dx * dx + dz * dz);
        }

        public static SamExposure Expose(in AirDefenceRing ring, float ownX, float ownZ, float agl)
        {
            float d = Distance(ownX, ownZ, ring.X, ring.Z), reach = ring.EffectiveRadius(agl);
            return new SamExposure
            {
                DistanceM = d, ReachM = reach, Inside = d < reach,
                MaskM = ring.MinAltitude > 0f && ring.MaxRange > 0f ? ring.MinAltitude * d / ring.MaxRange : 0f,
                BearingDeg = Bearing(ring.X - ownX, ring.Z - ownZ),
            };
        }

        public static bool Radar(in AirDefenceRing ring) => (ThreatPictureLimits.RadarConeMask & ThreatPictureLimits.Bit(ring.Kind)) != 0;

        public static int NearestRadar(AirDefenceRing[] rings, int count, float ownX, float ownZ)
        {
            int best = -1;
            float bestD = float.MaxValue;
            for (int i = 0; i < count && i < rings.Length; i++)
            {
                if (!Radar(rings[i])) continue;
                float d = Distance(ownX, ownZ, rings[i].X, rings[i].Z);
                if (d < bestD) { bestD = d; best = i; }
            }
            return best;
        }

        public static string Kind(AirDefenceKind kind) =>
            kind == AirDefenceKind.RadarSam ? "SAM" : kind == AirDefenceKind.IrSam ? "IR SAM" : kind == AirDefenceKind.Gun ? "GUN" : "SAM?";

        public static ObjectiveLine Line(in ObjectiveScope d)
        {
            if (!d.HasMarker || d.Contact == ObjectiveContact.Lost || d.Contact == ObjectiveContact.Unavailable) return ObjectiveLine.ContactLost;
            if (d.HasGates && d.GateRange)
            {
                if (!d.GateAlt) return ObjectiveLine.TooLow;
                if (!d.GateTrack) return ObjectiveLine.NoTrack;
                if (!d.GateLos) return ObjectiveLine.NoSightline;
            }
            return Progress(d) > 0f ? ObjectiveLine.Progress : ObjectiveLine.Next;
        }

        public static float Progress(in ObjectiveScope d) =>
            d.Phases != null && d.Current >= 0 && d.Current < d.PhaseCount && d.Current < d.Phases.Length ? Scalar.Clamp01(d.Phases[d.Current].Progress) : 0f;

        public static bool Warns(ObjectiveLine line) => line == ObjectiveLine.TooLow || line == ObjectiveLine.NoSightline || line == ObjectiveLine.NoTrack || line == ObjectiveLine.ContactLost;

        public static string LineWord(ObjectiveLine line) =>
            line == ObjectiveLine.ContactLost ? "CONTACT LOST" : line == ObjectiveLine.TooLow ? "TOO LOW - CLIMB" : line == ObjectiveLine.NoSightline ? "NO SIGHTLINE - CLIMB" :
            line == ObjectiveLine.NoTrack ? "NO FRESH TRACK" : null;

        public static string Contact(ObjectiveContact contact) =>
            contact == ObjectiveContact.Fixed ? "FIXED" : contact == ObjectiveContact.Known ? "KNOWN" : contact == ObjectiveContact.LastKnown ? "LAST KNOWN" : "LOST";

        public static int Wrap(string text, int width, string[] lines)
        {
            int n = 0, at = 0;
            while (text != null && n < lines.Length && width > 1)
            {
                while (at < text.Length && text[at] == ' ') at++;
                if (at >= text.Length) break;
                bool last = n == lines.Length - 1;
                int cut = Math.Min(text.Length, at + width);
                if (cut < text.Length)
                {
                    int limit = last ? at + width - 1 : cut;
                    int space = text.LastIndexOf(' ', limit, limit - at + 1);
                    cut = space > at ? space : limit;
                }
                string line = text.Substring(at, cut - at);
                lines[n++] = last && cut < text.Length ? line + "…" : line;
                at = cut;
            }
            return n;
        }

        public static bool DeadlineLow(float left) => left > 0f && left < 60f;
    }
}
