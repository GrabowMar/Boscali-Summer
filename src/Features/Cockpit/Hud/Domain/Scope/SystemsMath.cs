using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.Hud.Domain.Scope
{
    internal enum SystemsHeadline : byte { Nominal, Structure, Joker, FuelLeak, EngineOut, Bingo, Fire }

    internal static class SystemsMath
    {
        public static ScopeTone ToneOf(HudTone tone) => tone == HudTone.Warning ? ScopeTone.Red : tone == HudTone.Caution ? ScopeTone.Amber : ScopeTone.Ink;

        public static ScopeTone ToneOf(LampState state) => state == LampState.Warning ? ScopeTone.Red : state == LampState.Caution ? ScopeTone.Amber : ScopeTone.Ink;

        public static int Percent(float level01) => (int)Math.Round(Math.Max(0f, Math.Min(1f, level01)) * 100f, MidpointRounding.AwayFromZero);

        public static SystemsHeadline Headline(in DamageState d, in FuelState f)
        {
            if ((d.Flags & DamageFlags.Fire) != 0) return SystemsHeadline.Fire;
            if (f.Valid && f.Bingo) return SystemsHeadline.Bingo;
            if (d.EnginesOut > 0) return SystemsHeadline.EngineOut;
            if ((d.Flags & DamageFlags.FuelLeak) != 0) return SystemsHeadline.FuelLeak;
            if (f.Valid && f.Joker) return SystemsHeadline.Joker;
            if (d.DetachedRatio >= HudDamage.StructureCaution) return SystemsHeadline.Structure;
            return SystemsHeadline.Nominal;
        }

        public static ScopeTone HeadlineTone(SystemsHeadline h, in DamageState d) =>
            h == SystemsHeadline.Fire || h == SystemsHeadline.Bingo || h == SystemsHeadline.EngineOut ? ScopeTone.Red
            : h == SystemsHeadline.Nominal ? ScopeTone.Dim
            : h == SystemsHeadline.Structure && d.DetachedRatio >= HudDamage.StructureWarning ? ScopeTone.Red
            : ScopeTone.Amber;

        private static readonly string[] EngineOut = { "ENG OUT", "ENG 1 OUT", "ENG 2 OUT", "ENG 3 OUT", "ENG 4 OUT" };

        public static string HeadlineText(SystemsHeadline h, in DamageState d)
        {
            switch (h)
            {
                case SystemsHeadline.Fire: return "FIRE";
                case SystemsHeadline.Bingo: return "BINGO";
                case SystemsHeadline.EngineOut: return d.Engines > 1 && d.EnginesOut < d.Engines && d.EnginesOut < EngineOut.Length ? EngineOut[d.EnginesOut] : EngineOut[0];
                case SystemsHeadline.FuelLeak: return "FUEL LEAK";
                case SystemsHeadline.Joker: return "JOKER";
                case SystemsHeadline.Structure: return "STR " + (100 - Percent(d.DetachedRatio)) + "%";
                default: return "NOMINAL";
            }
        }

        public static bool SameDamage(in DamageState a, in DamageState b) =>
            a.Flags == b.Flags && a.Engines == b.Engines && a.EnginesOut == b.EnginesOut && Percent(a.DetachedRatio) == Percent(b.DetachedRatio) &&
            a.EngineSlots == b.EngineSlots && a.EngineOut == b.EngineOut && a.Leak == b.Leak && a.Fire == b.Fire && a.WingLoss == b.WingLoss;

        public static byte SideOf(float lateralM, float centreBand) =>
            (byte)(lateralM < -centreBand ? ZoneSide.Left : lateralM > centreBand ? ZoneSide.Right : ZoneSide.Centre);

        public const float GaugeLiveG = 2.5f, GaugeHoldSeconds = 3f;

        public static bool GaugeLive(float g, float now, ref float lastAt)
        {
            if (Math.Abs(g) >= GaugeLiveG) lastAt = now;
            return now - lastAt <= GaugeHoldSeconds;
        }

        public static string SkyWord(float cover) => cover < 0.1f ? "CLR" : cover < 0.3f ? "FEW" : cover < 0.6f ? "SCT" : cover < 0.9f ? "BKN" : "OVC";

        public static int WindFromDegrees(float deg)
        {
            int d = (int)Math.Round(((deg % 360f) + 360f) % 360f, MidpointRounding.AwayFromZero) % 360;
            return d == 0 ? 360 : d;
        }
    }
}
