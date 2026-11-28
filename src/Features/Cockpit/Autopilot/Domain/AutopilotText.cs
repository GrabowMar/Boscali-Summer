using System.Globalization;
using System.Text;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Flight.Limits;

namespace BoscaliSummer.Features.Autopilot.Domain
{
    internal static class AutopilotText
    {
        public static string Status(in HoldSpec h, bool lateralOverride, bool verticalOverride, int navIndex, int navCount)
        {
            var sb = new StringBuilder();
            if (h.Lateral == LateralHold.Level) Part(sb, "LVL", lateralOverride);
            else if (h.Lateral == LateralHold.Nav)
                Part(sb, navCount > 0 && navIndex >= 0
                    ? "NAV " + (navIndex + 1).ToString(CultureInfo.InvariantCulture) + "/" + navCount.ToString(CultureInfo.InvariantCulture)
                    : "NAV", lateralOverride);
            else if (h.Lateral == LateralHold.Heading)
            {
                int hdg = (int)System.Math.Round(h.HeadingDeg) % 360;
                if (hdg < 0) hdg += 360;
                Part(sb, "HDG " + hdg.ToString("000", CultureInfo.InvariantCulture), lateralOverride);
            }
            if (h.Vertical == VerticalHold.Altitude)
                Part(sb, "ALT " + h.AltitudeM.ToString("0", CultureInfo.InvariantCulture), verticalOverride);
            else if (h.Vertical == VerticalHold.VerticalSpeed)
                Part(sb, "VS " + h.VerticalSpeedMps.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture), verticalOverride);
            if (h.Speed) Part(sb, "SPD " + (h.SpeedMps * 3.6f).ToString("0", CultureInfo.InvariantCulture), false);
            return sb.Length == 0 ? "" : "AP " + sb;
        }

        private static void Part(StringBuilder sb, string text, bool overridden)
        {
            if (sb.Length > 0) sb.Append("  ");
            sb.Append(overridden ? "(" + text + ")" : text);
        }
    }
}
