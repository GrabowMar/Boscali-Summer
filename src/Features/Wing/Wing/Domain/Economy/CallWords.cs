using System.Globalization;

namespace BoscaliSummer.Features.Wing.Domain.Economy
{
    internal static class CallWords
    {
        public static string Launched(int n, string type, string field, string pilot, string cutShort) =>
            (n == 1 ? type : n.ToString(CultureInfo.InvariantCulture) + " × " + type) + " launching from " + field
            + (n == 1 && !string.IsNullOrEmpty(pilot) ? " · " + pilot : "")
            + (string.IsNullOrEmpty(cutShort) ? "" : " (then: " + cutShort + ")");

        public static string Refused(string type, string reason, string field = null) =>
            !string.IsNullOrEmpty(reason) ? "Cannot call " + type + ": " + reason : field + " could not launch " + type;
    }
}
