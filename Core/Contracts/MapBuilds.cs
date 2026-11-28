using System;

namespace BoscaliSummer.Core.Contracts
{
    internal static class MapBuilds
    {
        internal static Func<string> Catalog = () => "";

        internal static Func<string> Hosted = () => "";

        internal static bool Mismatch(string hosted, string clientCatalog) =>
            !string.IsNullOrEmpty(hosted) && Array.IndexOf((clientCatalog ?? "").Split(','), hosted) < 0;

        internal static string NameOf(string entry)
        {
            int at = (entry ?? "").IndexOf(':');
            return at < 0 ? entry ?? "" : entry.Substring(0, at);
        }
    }
}
