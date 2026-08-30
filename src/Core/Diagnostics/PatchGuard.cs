using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.Diagnostics
{
    internal static class PatchGuard
    {
        private static readonly HashSet<string> reported = new HashSet<string>(StringComparer.Ordinal);

        public static void Report(string site, Exception error)
        {
            bool first;
            lock (reported) first = reported.Add(site);
            if (first)
                Plugin.Logger?.LogWarning(
                    "[" + site + "] patch body failed; further reports from this site are suppressed: " + error);
        }
    }
}
