using System;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Hud.Domain
{
    internal enum ThreatKind : byte { None, Spike, Lock, Missile }

    internal struct ThreatContact
    {
        public ThreatKind Kind;

        public string Name;

        public string Seeker;

        public bool Locked;
        public float RangeM, ClosureMps, TtiS;

        public float AgeS;

        public float BearingDeg, ElevationDeg;
    }

    internal static class ThreatRank
    {
        public const int MaxRows = 2;

        public const float MinClosureMps = 15f;

        public const float MaxTtiS = 99f;

        public static float Tti(float rangeM, float closureMps)
        {
            if (float.IsNaN(rangeM) || float.IsNaN(closureMps) || closureMps < MinClosureMps || rangeM < 0f) return float.NaN;
            float t = rangeM / closureMps;
            return t > MaxTtiS ? float.NaN : t;
        }

        public static int Compare(in ThreatContact a, in ThreatContact b)
        {
            if (a.Kind != b.Kind) return a.Kind > b.Kind ? -1 : 1;
            if (a.Kind == ThreatKind.Missile)
            {
                bool ta = !float.IsNaN(a.TtiS), tb = !float.IsNaN(b.TtiS);
                if (ta != tb) return ta ? -1 : 1;
                if (ta && a.TtiS != b.TtiS) return a.TtiS < b.TtiS ? -1 : 1;
                if (a.Locked != b.Locked) return a.Locked ? -1 : 1;
            }
            bool ra = !float.IsNaN(a.RangeM), rb = !float.IsNaN(b.RangeM);
            if (ra != rb) return ra ? -1 : 1;
            if (ra && a.RangeM != b.RangeM) return a.RangeM < b.RangeM ? -1 : 1;
            return a.AgeS < b.AgeS ? -1 : a.AgeS > b.AgeS ? 1 : 0;
        }

        public static int Insert(ThreatContact[] rows, int count, in ThreatContact c)
        {
            int at = 0;
            while (at < count && Compare(rows[at], c) <= 0) at++;
            if (at >= rows.Length) return count;
            int last = Math.Min(count, rows.Length - 1);
            for (int i = last; i > at; i--) rows[i] = rows[i - 1];
            rows[at] = c;
            return Math.Min(rows.Length, count + 1);
        }
    }
}
