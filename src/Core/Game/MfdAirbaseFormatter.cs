using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace BoscaliSummer.Core.Game
{
    /// <summary>
    /// Turns raw airbase names such as airbase_NE or AssaultCarrier1 into readable ones for pages and reports, and writes the
    /// line with runways, helipads and hangar status.
    /// </summary>
    internal static class MfdAirbaseFormatter
    {
        private const string UnitAirbasePrefixLiteral = "<UNIT_AIRBASE>++";
        private const string CloneSuffixLiteral = "(Clone)";
        private const int MaxCacheEntries = 256;

        private static readonly char[] SpaceSeparator = { ' ' };
        private static readonly object CacheSync = new object();
        private static readonly Dictionary<string, string> RawCache = new Dictionary<string, string>(MaxCacheEntries, StringComparer.Ordinal);

        private static readonly Regex IslandRegex = new Regex(
            @"^airbase_island(\d+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex CardinalRegex = new Regex(
            @"^airbase_([A-Za-z]+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex CarrierRegex = new Regex(
            @"^(AssaultCarrier|SmallCarrier|Carrier)(\d+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex CamelCaseRegex = new Regex(
            @"([a-z])([A-Z])",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex AlphaDigitRegex = new Regex(
            @"([a-zA-Z])(\d+)",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex TrailingSingleDigitRegex = new Regex(
            @"^(.*)\b(\d)$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public static void ClearCache()
        {
            lock (CacheSync)
            {
                RawCache.Clear();
            }
        }

        public static string Format(Airbase airbase)
        {
            if (airbase == null) return "AIRBASE";

            try
            {
                if (airbase.SavedAirbase != null && !string.IsNullOrWhiteSpace(airbase.SavedAirbase.DisplayName))
                {
                    return FormatRaw(airbase.SavedAirbase.DisplayName);
                }
            }
            catch (Exception ex)
            {
                ModLog.WarnOnce("MfdAirbaseFormatter.SavedAirbase", ex);
            }

            try
            {
                if (airbase.TryGetAttachedUnit(out Unit unit) && unit != null)
                {
                    if (!string.IsNullOrWhiteSpace(unit.UniqueName))
                        return FormatRaw(unit.UniqueName);
                    if (!string.IsNullOrWhiteSpace(unit.name))
                        return FormatRaw(unit.name);
                }
            }
            catch (Exception ex)
            {
                ModLog.WarnOnce("MfdAirbaseFormatter.AttachedUnit", ex);
            }

            try
            {
                if (airbase.MapTower != null && !string.IsNullOrWhiteSpace(airbase.MapTower.UniqueName))
                {
                    return FormatRaw(airbase.MapTower.UniqueName);
                }
            }
            catch (Exception ex)
            {
                ModLog.WarnOnce("MfdAirbaseFormatter.MapTower", ex);
            }

            return FormatRaw(airbase.name);
        }

        public static string FormatRaw(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "AIRBASE";

            lock (CacheSync)
            {
                if (RawCache.TryGetValue(raw, out string cached))
                    return cached;
            }

            string formatted = FormatRawUncached(raw);

            lock (CacheSync)
            {
                if (RawCache.Count >= MaxCacheEntries)
                    RawCache.Clear();
                RawCache[raw] = formatted;
            }

            return formatted;
        }

        private static string FormatRawUncached(string raw)
        {
            ReadOnlySpan<char> span = raw.AsSpan().Trim();
            if (span.StartsWith(UnitAirbasePrefixLiteral.AsSpan(), StringComparison.Ordinal))
                span = span.Slice(UnitAirbasePrefixLiteral.Length);
            if (span.EndsWith(CloneSuffixLiteral.AsSpan(), StringComparison.Ordinal))
                span = span.Slice(0, span.Length - CloneSuffixLiteral.Length);
            span = span.Trim();

            if (span.IsEmpty) return "AIRBASE";

            if (span.IndexOf(' ') >= 0 && span.IndexOf('_') < 0)
            {
                return span.Length == raw.Length ? raw : span.ToString();
            }

            string s = span.Length == raw.Length ? raw : span.ToString();

            Match mIsland = IslandRegex.Match(s);
            if (mIsland.Success)
            {
                int num = int.TryParse(mIsland.Groups[1].Value, out int n) ? n : 0;
                return "Island " + (num > 0 ? num.ToString("00") : mIsland.Groups[1].Value) + " Airfield";
            }

            Match mCardinal = CardinalRegex.Match(s);
            if (mCardinal.Success)
            {
                string tag = mCardinal.Groups[1].Value.ToUpperInvariant();
                switch (tag)
                {
                    case "NE": return "Northeast Airbase";
                    case "NW": return "Northwest Airbase";
                    case "SE": return "Southeast Airbase";
                    case "SW": return "Southwest Airbase";
                    case "N": return "North Airbase";
                    case "S": return "South Airbase";
                    case "E": return "East Airbase";
                    case "W": return "West Airbase";
                    case "MAIN": return "Main Airbase";
                    case "CENTRAL": return "Central Airfield";
                    case "BOSCALI_NORTH": return "North Boscali Airbase";
                    case "CITY": return "City Airfield";
                    default:
                        return char.ToUpperInvariant(tag[0]) + tag.Substring(1).ToLowerInvariant() + " Airbase";
                }
            }

            Match mCarrier = CarrierRegex.Match(s);
            if (mCarrier.Success)
            {
                string type = mCarrier.Groups[1].Value;
                string num = mCarrier.Groups[2].Value;
                if (int.TryParse(num, out int n)) num = n.ToString("00");
                string prefix = type.StartsWith("Assault", StringComparison.OrdinalIgnoreCase)
                    ? "Assault Carrier "
                    : type.StartsWith("Small", StringComparison.OrdinalIgnoreCase)
                    ? "Light Carrier "
                    : "Fleet Carrier ";
                return prefix + num;
            }

            string clean = s.Replace("_", " ");
            clean = CamelCaseRegex.Replace(clean, "$1 $2");
            clean = AlphaDigitRegex.Replace(clean, "$1 $2");

            string[] words = clean.Split(SpaceSeparator, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < words.Length; i++)
            {
                string w = words[i];
                if (w.Equals("airbase", StringComparison.OrdinalIgnoreCase)) words[i] = "Airbase";
                else if (w.Equals("heliport", StringComparison.OrdinalIgnoreCase)) words[i] = "Heliport";
                else if (w.Equals("carrier", StringComparison.OrdinalIgnoreCase)) words[i] = "Carrier";
                else if (w.Equals("highwaystrip", StringComparison.OrdinalIgnoreCase)) words[i] = "Highway Strip";
                else if (w.Equals("enrichmentplantnorth", StringComparison.OrdinalIgnoreCase)) words[i] = "Enrichment Plant North";
                else if (w.Length > 0)
                {
                    words[i] = char.ToUpperInvariant(w[0]) + (w.Length > 1 ? w.Substring(1).ToLowerInvariant() : "");
                }
            }

            string result = string.Join(" ", words);

            Match mTrailingDigit = TrailingSingleDigitRegex.Match(result);
            if (mTrailingDigit.Success)
            {
                result = mTrailingDigit.Groups[1].Value + "0" + mTrailingDigit.Groups[2].Value;
            }

            return result;
        }

        public static string OperationalTelemetry(Airbase airbase)
        {
            if (airbase == null) return "NO TELEMETRY";

            int runways = airbase.runways != null ? airbase.runways.Length : 0;
            int vpads = airbase.verticalLandingPoints != null ? airbase.verticalLandingPoints.Length : 0;
            bool hangars = airbase.AnyHangarsAvailable();
            bool isAttached = airbase.AttachedAirbase;

            string facility;
            if (runways > 0)
            {
                facility = runways == 1 ? "1 RUNWAY" : runways + " RUNWAYS";
            }
            else if (vpads > 0)
            {
                facility = vpads == 1 ? "1 HELIPAD" : vpads + " HELIPADS";
            }
            else
            {
                facility = "AERODROME";
            }

            string status = airbase.disabled ? "OFFLINE"
                : hangars ? "HANGARS READY"
                : "DEPOT READY";

            if (isAttached)
            {
                return facility + "  ·  NAVAL ASSET  ·  " + status;
            }

            return facility + "  ·  " + status;
        }
    }
}
