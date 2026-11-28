using System.Collections.Generic;
using static BoscaliSummer.Modules.Wing.Domain.WmcText;

namespace BoscaliSummer.Modules.Wing.Domain
{
    internal static class AdoptRow
    {
        public const int NoteChars = 38;

        public static bool Visible(int n, bool client) => n > 0 && !client;

        public static string Ask(int n, float price) => "Adopt " + N(n) + " aircraft for " + Credits.Price(price) + "? Press ADOPT again";

        public static string Note(int skipped, string reason)
        {
            if (skipped <= 0) return "FRIENDLY AI SELECTED ON THE MAP";
            string head = "+" + N(skipped) + " CANNOT JOIN";
            return string.IsNullOrEmpty(reason) ? head : WmcText.Cut(head + " · " + reason.ToUpperInvariant(), NoteChars);
        }

        public static string Key(IReadOnlyList<uint> ids) => string.Join(",", ids);
    }
}
