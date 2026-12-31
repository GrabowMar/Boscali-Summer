using System.Globalization;
using System.Text.RegularExpressions;

namespace BoscaliSummer.Core.Ai.Chatter;

/// <summary>Takes a spoken bearing call out of a line, so that the HUD can draw it: "Bandit, BRA 045, 22 kilometres, 3000 metres, hot. MiG."</summary>
internal static class ChatterPlace
{
    private static readonly Regex Call = new Regex(
        @"[\s,]*\bBRA (?<b>\d{1,3}), (?<r>\d+)(?<km> kilometres)?, (?<h>\d+) (?<u>metres|thousand)(?:, (?<a>hot|flanking|beaming|cold))?",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>The words that are left; place is null where the line holds no call.</summary>
    public static string Take(string text, out int bearing, out string place)
    {
        bearing = 0;
        place = null;
        Match m = Call.Match(text);
        if (!m.Success) return text;
        bearing = int.Parse(m.Groups["b"].Value, CultureInfo.InvariantCulture);
        place = m.Groups["b"].Value + "  " + m.Groups["r"].Value + (m.Groups["km"].Success ? "km" : "nm") + "  " +
            m.Groups["h"].Value + (m.Groups["u"].Value == "metres" ? "m" : "k ft") + (m.Groups["a"].Success ? "  " + m.Groups["a"].Value : "");
        return (text.Substring(0, m.Index) + text.Substring(m.Index + m.Length)).Trim(' ', ',');
    }
}
