using System;
using System.Globalization;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Domain.Economy;

namespace BoscaliSummer.Features.Wing.Domain.Ui.Wmc
{
    internal enum ThreatKind : byte { Air, AirDefence }

    internal struct ThreatRow
    {
        public uint Id;
        public ThreatKind Kind;
        public string Code;
        public float RangeM, BearingDeg;

        public bool Hot;
    }

    internal static class WingThreatList
    {
        public const int Max = 12;
        public const float RadiusMetres = 60000f, HotDeg = 60f;

        public static void Insert(ThreatRow[] into, ref int n, in ThreatRow r)
        {
            int cap = into.Length < Max ? into.Length : Max;
            int at = n;
            while (at > 0 && (into[at - 1].RangeM > r.RangeM || (into[at - 1].RangeM == r.RangeM && into[at - 1].Id > r.Id))) at--;
            if (at >= cap) return;
            int last = n < cap ? n : cap - 1;
            for (int j = last; j > at; j--) into[j] = into[j - 1];
            into[at] = r;
            if (n < cap) n++;
        }

        public static float Bearing(float dx, float dz) => Vec3.HeadingDeg(new Vec3(dx, 0f, dz));

        public static bool Hot(float headingDeg, float bearingToUsDeg)
        {
            float d = Math.Abs(((headingDeg - bearingToUsDeg) % 360f + 540f) % 360f - 180f);
            return d <= HotDeg;
        }

        public static string Text(in ThreatRow r)
        {
            string code = string.IsNullOrEmpty(r.Code) ? WmcText.Unknown : r.Code;
            int km = (int)Math.Round(r.RangeM / 1000f);
            int brg = (int)Math.Round(r.BearingDeg) % 360;
            string s = code + " · " + km.ToString(CultureInfo.InvariantCulture) + " KM · " + brg.ToString("000", CultureInfo.InvariantCulture);
            return r.Kind == ThreatKind.Air ? s + (r.Hot ? " · HOT" : " · COLD") : s;
        }
    }
}
