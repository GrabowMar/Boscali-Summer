using System;
using BoscaliSummer.Core.Util;

namespace BoscaliSummer.Features.Hud.Domain
{
    internal static class CueText
    {
        public static string Plain(string rich) => TextClean.Plain(rich).ToUpperInvariant();

        public static bool Coloured(string rich) => rich != null && rich.Contains("<color", StringComparison.OrdinalIgnoreCase);

        public static bool HasStem(string plain, string stem)
        {
            int at = 0;
            while ((at = plain.IndexOf(stem, at, StringComparison.Ordinal)) >= 0)
            {
                if (at == 0 || !char.IsLetterOrDigit(plain[at - 1])) return true;
                at++;
            }
            return false;
        }

        private static bool HasAny(string plain, params string[] stems)
        {
            for (int i = 0; i < stems.Length; i++) if (HasStem(plain, stems[i])) return true;
            return false;
        }

        public static bool IsArmed(string plain) =>
            plain.Contains("SAFETY LOCK DISABLED") || plain.Contains("SAFETY OFF") ||
            plain.Contains("ENGAGE AT WILL") || HasStem(plain, "ARMED");

        private static bool IsFailure(string plain)
        {
            if (plain.Contains("HOLD FIRE") || plain.Contains("CEASE FIRE")) return false;
            return HasAny(plain, "FAIL", "FIRE", "LEAK", "DAMAGE", "DESTROY", "DETACH", "LOST", "OVERHEAT", "STALL", "MALFUNCTION", "UNABLE", "JAMMED", "SEVERED", "INOPERATIVE");
        }

        private static bool IsMoney(string plain) =>
            plain.Contains('$') || HasAny(plain, "FUNDS", "COST", "CREDIT", "SCORE", "ALLOCATION", "BONUS", "REWARD", "REFUND", "SORTIE") || IsScoreLine(plain);

        private static bool IsScoreLine(string plain)
        {
            int plus = plain.LastIndexOf('+');
            if (plus < 0 || plus >= plain.Length - 1) return false;
            for (int i = plus + 1; i < plain.Length; i++)
            {
                char c = plain[i];
                if (c == ' ' && i == plus + 1) continue;
                return char.IsDigit(c);
            }
            return false;
        }

        public static CueClass Classify(string plain, CueSource source, ref CueSeverity severity)
        {
            if (source == CueSource.Reserve) return CueClass.Rsv;
            if (source == CueSource.Allocation || source == CueSource.Score) return CueClass.Funds;
            if (severity == CueSeverity.Alert || IsFailure(plain))
            {
                if (severity == CueSeverity.Normal) severity = CueSeverity.Caution;
                return CueClass.Dmg;
            }
            if (HasAny(plain, "INSUFFICIENT") && severity == CueSeverity.Normal) severity = CueSeverity.Caution;
            if (IsMoney(plain)) return CueClass.Funds;
            if (HasAny(plain, "RADAR", "JAMMER", "JAMMING", "ECM", "GEAR", "ASSIST", "AUTOPILOT", "HOVER", "LIGHTS", "HOOK", "FLAPS")) return CueClass.Sys;
            if (HasAny(plain, "WEAPON", "SAFETY", "ARMED", "DISARMED", "ARMING", "REARM", "GUN", "TURRET", "MISSILE", "BOMB", "ROCKET", "AMMO", "CHAFF", "FLARE", "FIRE"))
            {
                if (severity == CueSeverity.Normal && IsArmed(plain)) severity = CueSeverity.Caution;
                return CueClass.Wpn;
            }
            return CueClass.Sys;
        }
    }

    internal static class CueFit
    {
        public const float MaxWidth = CueLayout.Width - CueLayout.TextInset - 2f * CueLayout.HugGap, BigSize = 16f, SmallSize = 14f, Advance = 0.65f;
        public static readonly int BigChars = (int)(MaxWidth / (Advance * BigSize)), SmallChars = (int)(MaxWidth / (Advance * SmallSize));

        public static string Fit(string plain, out float size)
        {
            if (plain.Length <= BigChars) { size = BigSize; return plain; }
            size = SmallSize;
            if (plain.Length <= SmallChars) return plain;
            int cut = SmallChars;
            while (cut > 0 && plain[cut] != ' ') cut--;
            if (cut == 0) return plain.Substring(0, SmallChars);
            return plain.Substring(0, cut).TrimEnd(' ', '-', ',', ':', ';', '(', '/');
        }
    }
}
