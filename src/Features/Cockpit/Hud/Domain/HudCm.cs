using System;

namespace BoscaliSummer.Features.Hud.Domain
{
    internal struct CmStation
    {
        public string Tag;
        public int Ammo, Max;

        public bool Chargeable;

        public byte Mask;

        public float Charge;
        public bool Active;

        public bool Selected;

        public int Icon;
    }

    internal enum CmLevel : byte { Ok, Low, Empty }

    internal static class HudCm
    {
        public const int MaxStations = 4;

        public const float LowShare = 0.25f;
        public const byte IrMask = 1, RadarMask = 2;

        public static byte MaskOf(bool ir, bool radar) => (byte)((ir ? IrMask : 0) | (radar ? RadarMask : 0));

        public static byte SeekerMask(string seeker) =>
            seeker == "IR" ? IrMask : seeker == "ARH" || seeker == "SARH" ? RadarMask : (byte)0;

        public static string TagOf(byte mask, bool chargeable, string name)
        {
            if ((mask & IrMask) != 0) return "IR";
            if ((mask & RadarMask) != 0) return chargeable ? "JAM" : "RDR";
            if (string.IsNullOrEmpty(name)) return "CM";
            string upper = name.Trim().ToUpperInvariant();
            return upper.Length <= 3 ? upper : upper.Substring(0, 3);
        }

        public static int CycleRank(string name, string[] cycle, int known)
        {
            for (int i = 0; i < known; i++) if (cycle[i] == name) return i;
            return known;
        }

        public static void CycleOrder(int[] rank, int count, int[] order)
        {
            for (int i = 0; i < count; i++) order[i] = i;
            for (int a = 1; a < count; a++)
                for (int b = a; b > 0 && rank[order[b]] < rank[order[b - 1]]; b--) (order[b], order[b - 1]) = (order[b - 1], order[b]);
        }

        public static CmLevel Level(in CmStation s)
        {
            if (s.Chargeable) return CmLevel.Ok;
            if (s.Ammo <= 0) return CmLevel.Empty;
            return s.Max > 0 && s.Ammo <= (int)Math.Ceiling(s.Max * LowShare) ? CmLevel.Low : CmLevel.Ok;
        }

        public static string Word(in CmStation s) => s.Tag == "IR" ? "FLR" : s.Tag == "RDR" ? "CHF" : s.Tag ?? "CM";
    }
}
