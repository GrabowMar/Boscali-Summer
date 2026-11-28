using System;

namespace BoscaliSummer.Features.Hud.Domain.Scope
{
    internal enum ThreatCue : byte
    {
        Clear,
        Spike,
        Lock,

        Done,

        Inbound,

        Beam,
        Chaff,
        Flare,
    }

    internal static class ThreatMath
    {
        public const float RingSeconds = 20f, RingCap = 22f;

        public const float BeamTolerance = 4f;

        public const float ChaffNowS = 5f;

        public const float WarnS = 7f;

        public const float SideSwitch = 30f;

        public const float GhostS = 2.6f, GhostFadeS = 1.5f;

        public static float Norm360(float deg) => (deg % 360f + 360f) % 360f;

        public static float Norm180(float deg)
        {
            float d = Norm360(deg);
            return d > 180f ? d - 360f : d;
        }

        public static float RingFrac(float ttiS)
        {
            float v = float.IsNaN(ttiS) ? RingCap : ttiS < 0f ? 0f : ttiS > RingCap ? RingCap : ttiS;
            return (float)Math.Sqrt(v / RingSeconds);
        }

        public static bool Warn(float ttiS) => !float.IsNaN(ttiS) && ttiS <= WarnS;

        public static int BeamSide(float bearingDeg, int previous)
        {
            float b = Norm360(bearingDeg);
            int nearer = b < 180f ? 1 : -1;
            if (previous == 0 || nearer == previous) return previous == 0 ? nearer : previous;
            return Math.Abs(BeamOff(b, previous)) - Math.Abs(BeamOff(b, nearer)) >= SideSwitch ? nearer : previous;
        }

        public static float BeamOff(float bearingDeg, int side) => Norm180((side > 0 ? 90f : 270f) - bearingDeg);

        public static bool Beamed(float off) => Math.Abs(off) <= BeamTolerance;

        public static int Nearest(ThreatMissile[] missiles, int count)
        {
            int best = -1;
            for (int i = 0; i < count; i++)
            {
                if (!missiles[i].Live) continue;
                if (best < 0 || Sooner(missiles[i], missiles[best])) best = i;
            }
            return best;
        }

        private static bool Sooner(in ThreatMissile a, in ThreatMissile b)
        {
            bool ka = !float.IsNaN(a.TtiS), kb = !float.IsNaN(b.TtiS);
            if (ka != kb) return ka;
            if (ka && a.TtiS != b.TtiS) return a.TtiS < b.TtiS;
            if (a.RangeM != b.RangeM) return a.RangeM < b.RangeM;
            return a.Id < b.Id;
        }

        public static ThreatCue Cue(bool hasNear, in ThreatMissile near, bool recentDefeat, bool locked, bool spiked)
        {
            if (hasNear)
            {
                if (near.Class == ThreatSeeker.Ir) return ThreatCue.Flare;
                if (near.Class == ThreatSeeker.Other) return ThreatCue.Inbound;
                float off = BeamOff(near.BearingDeg, near.BeamSide == 0 ? BeamSide(near.BearingDeg, 0) : near.BeamSide);
                bool late = !float.IsNaN(near.TtiS) && near.TtiS <= ChaffNowS;
                return Beamed(off) || late ? ThreatCue.Chaff : ThreatCue.Beam;
            }
            if (recentDefeat) return ThreatCue.Done;
            if (locked) return ThreatCue.Lock;
            return spiked ? ThreatCue.Spike : ThreatCue.Clear;
        }

        public static float GhostFade(float defeatedS) => 1f - Math.Min(1f, Math.Max(0f, (defeatedS - GhostFadeS) / (GhostS - GhostFadeS)));

        public static ThreatSeeker ClassOf(string seeker) =>
            seeker == "IR" ? ThreatSeeker.Ir : seeker == "SARH" || seeker == "ARH" ? ThreatSeeker.Radar : ThreatSeeker.Other;

        public static string RangeDetail(float metres, BoscaliSummer.Ui.Pure.AvUnits units) => ScopeStr.Distance("RANGE", metres, units, 16).ToString();

        public const int FullTags = 2;

        public const float SpokeNearM = 5000f, SpokeFarM = 60000f;

        public static float SpokeIn(float rangeM)
        {
            float u = float.IsNaN(rangeM) ? 1f : Math.Min(1f, Math.Max(0f, (rangeM - SpokeNearM) / (SpokeFarM - SpokeNearM)));
            return 0.4f + 0.46f * u;
        }

        public static bool Outranks(in ThreatEmitter a, in ThreatEmitter b) => a.Lock != b.Lock ? a.Lock : a.RangeM < b.RangeM;

        public static int Rank(ThreatEmitter[] emitters, int count, int i)
        {
            int rank = 0;
            for (int j = 0; j < count; j++)
                if (j != i && (Outranks(emitters[j], emitters[i]) || (j < i && !Outranks(emitters[i], emitters[j])))) rank++;
            return rank;
        }

        public const int TagChars = 12;

        public static int TagName(string name, Span<char> into) => TagName(name, into, TagChars);

        public static int TagName(string name, Span<char> into, int max)
        {
            if (string.IsNullOrEmpty(name) || max < 1) return 0;
            int a = 0, b = name.Length;
            while (a < b && name[a] == ' ') a++;
            while (b > a && name[b - 1] == ' ') b--;
            int len = b - a;
            if (len > max)
            {
                int cut = max;
                if (name[a + cut] != ' ')
                    while (cut > 0 && name[a + cut - 1] != ' ') cut--;
                while (cut > 0 && name[a + cut - 1] == ' ') cut--;
                len = cut > 0 ? cut : max;
            }
            for (int i = 0; i < len; i++) into[i] = name[a + i];
            return len;
        }
    }
}
