using System.Collections.Generic;

namespace BoscaliSummer.Features.TheaterOps.Domain
{
    internal sealed class StaffLog
    {
        internal const int MaximumEntries = 8;
        internal const int MaximumTextLength = 64;

        private readonly List<string> entries = new List<string>(MaximumEntries);

        public IReadOnlyList<string> Entries => entries;
        public int Count => entries.Count;

        public bool Add(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            string line = text.Length > MaximumTextLength ? text.Substring(0, MaximumTextLength) : text;
            if (entries.Count > 0 && entries[0] == line) return false;
            entries.Insert(0, line);
            while (entries.Count > MaximumEntries) entries.RemoveAt(entries.Count - 1);
            return true;
        }
    }
}
