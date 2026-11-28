using System;
using System.Text;

namespace BoscaliSummer.Features.Hud.Domain
{
    internal static class CueText
    {
        public static string Plain(string rich)
        {
            if (string.IsNullOrEmpty(rich)) return "";
            var sb = new StringBuilder(rich.Length);
            bool tag = false, gap = false;
            for (int i = 0; i < rich.Length; i++)
            {
                char c = rich[i];
                if (tag) { if (c == '>') tag = false; continue; }
                if (c == '<') { tag = true; continue; }
                if (char.IsWhiteSpace(c)) { gap = sb.Length > 0; continue; }
                if (gap) { sb.Append(' '); gap = false; }
                sb.Append(char.ToUpperInvariant(c));
            }
            return sb.ToString();
        }

        public static bool Coloured(string rich) => rich != null && rich.IndexOf("<color", StringComparison.OrdinalIgnoreCase) >= 0;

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
            plain.IndexOf("SAFETY LOCK DISABLED", StringComparison.Ordinal) >= 0 || plain.IndexOf("SAFETY OFF", StringComparison.Ordinal) >= 0 ||
            plain.IndexOf("ENGAGE AT WILL", StringComparison.Ordinal) >= 0 || HasStem(plain, "ARMED");

        private static bool IsFailure(string plain)
        {
            if (plain.IndexOf("HOLD FIRE", StringComparison.Ordinal) >= 0 || plain.IndexOf("CEASE FIRE", StringComparison.Ordinal) >= 0) return false;
            return HasAny(plain, "FAIL", "FIRE", "LEAK", "DAMAGE", "DESTROY", "DETACH", "LOST", "OVERHEAT", "STALL", "MALFUNCTION", "UNABLE", "JAMMED", "SEVERED", "INOPERATIVE");
        }

        private static bool IsMoney(string plain) =>
            plain.IndexOf('$') >= 0 || HasAny(plain, "FUNDS", "COST", "CREDIT", "SCORE", "ALLOCATION", "BONUS", "REWARD", "REFUND", "SORTIE") || IsScoreLine(plain);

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
