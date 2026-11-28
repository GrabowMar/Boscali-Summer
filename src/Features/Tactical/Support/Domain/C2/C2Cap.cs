using System;
using System.Globalization;
using BoscaliSummer.Features.Support.Domain.Calls;

namespace BoscaliSummer.Features.Support.Domain.C2
{
    internal static class C2Cap
    {
        public static string StateWord(in CallTile t)
        {
            switch (t.State)
            {
                case CallState.Ready: return "READY";
                case CallState.Armed: return "ARMED";
                case CallState.Pending: return "PENDING";
                case CallState.Locked: return "LOCKED";
                case CallState.LowCredit: return "LOW ALLOC";
                case CallState.Offline: return "OFFLINE";
                default:
                    return TryCooldownSeconds(t.StateWord, out int s) ? "COOL " + C2Words.Clock(s) : "COOL";
            }
        }

        public static bool StartsNegative(string words) =>
            words != null && words.StartsWith("NEGATIVE", StringComparison.Ordinal);

        private static bool TryCooldownSeconds(string word, out int seconds)
        {
            seconds = 0;
            if (string.IsNullOrEmpty(word) || word[word.Length - 1] != 's') return false;
            return int.TryParse(word.Substring(0, word.Length - 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out seconds);
        }
    }
}
