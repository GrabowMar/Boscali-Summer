using System;
using System.Collections.Generic;
using System.Text;

namespace BoscaliSummer.Features.TheaterOps.Domain
{
    internal readonly struct Place
    {
        internal readonly string Id, Name;
        internal readonly float X, Z;
        internal readonly bool Owned;
        internal Place(string id, string name, float x, float z, bool owned) { Id = id; Name = name; X = x; Z = z; Owned = owned; }
    }

    internal static class PlaceNames
    {
        internal const char SectorPrefix = '@', BasePrefix = '#';
        internal const int MaximumName = 28;
        internal const float DescribeRadius = 8000f;
        private const int MaximumId = 95;

        private static readonly string[] Octants = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };

        internal static string SectorKey(string placeId) => Key(SectorPrefix, placeId);

        internal static string BaseKey(string placeId) => Key(BasePrefix, placeId);

        private static string Key(char prefix, string placeId)
        {
            if (string.IsNullOrEmpty(placeId)) return "";
            return prefix + (placeId.Length > MaximumId ? placeId.Substring(0, MaximumId) : placeId);
        }

        internal static string StripTags(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var builder = new StringBuilder(text.Length);
            bool gap = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '<')
                {
                    int close = text.IndexOf('>', i + 1);
                    if (close >= 0) { i = close; continue; }
                }
                if (char.IsWhiteSpace(c)) { gap = builder.Length > 0; continue; }
                if (char.IsControl(c)) continue;
                if (gap) { builder.Append(' '); gap = false; }
                builder.Append(c);
            }
            return builder.ToString();
        }

        internal static string Clip(string name, int max = MaximumName)
        {
            if (string.IsNullOrEmpty(name) || max <= 0) return "";
            string text = name.Trim();
            if (text.Length > max)
            {
                int cut = max;
                for (int i = max - 1; i >= max / 2 && i > 0; i--)
                    if (text[i] == ' ') { cut = i; break; }
                text = text.Substring(0, cut);
            }
            return text.TrimEnd(' ', '.');
        }

        internal static bool LooksAuthored(string displayName, string uniqueName)
        {
            if (string.IsNullOrWhiteSpace(displayName)) return false;
            if (string.Equals(displayName, uniqueName, StringComparison.Ordinal) || displayName.IndexOf('_') >= 0) return false;
            for (int i = 0; i < displayName.Length; i++)
                if (displayName[i] == ' ' || char.IsLower(displayName[i])) return true;
            return false;
        }

        internal static int Nearest(IReadOnlyList<Place> places, float x, float z, out float distance)
        {
            distance = -1f;
            if (places == null || !IsFinite(x) || !IsFinite(z)) return -1;
            int best = -1;
            double bestSquared = 0d;
            for (int i = 0; i < places.Count; i++)
            {
                Place p = places[i];
                if (!IsFinite(p.X) || !IsFinite(p.Z)) continue;
                double dx = p.X - x, dz = p.Z - z, squared = dx * dx + dz * dz;
                if (best < 0 || squared < bestSquared ||
                    squared == bestSquared && string.CompareOrdinal(p.Id, places[best].Id) < 0)
                {
                    best = i;
                    bestSquared = squared;
                }
            }
            if (best >= 0) distance = (float)Math.Sqrt(bestSquared);
            return best;
        }

        internal static string Describe(string placeName, float placeX, float placeZ, float x, float z)
        {
            string name = Clip(StripTags(placeName));
            if (name.Length == 0 || !IsFinite(placeX) || !IsFinite(placeZ) || !IsFinite(x) || !IsFinite(z)) return name;
            double east = (double)x - placeX, north = (double)z - placeZ;
            if (east * east + north * north <= (double)DescribeRadius * DescribeRadius) return name;
            string prefix = Compass((float)east, (float)north) + " OF ";
            return prefix + Clip(name, MaximumName - prefix.Length);
        }

        internal static string Compass(float eastMeters, float northMeters)
        {
            if (!IsFinite(eastMeters) || !IsFinite(northMeters)) return "";
            double degrees = Math.Atan2(eastMeters, northMeters) * 180d / Math.PI;
            int octant = (int)Math.Floor((degrees + 22.5d) / 45d);
            return Octants[((octant % 8) + 8) % 8];
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
