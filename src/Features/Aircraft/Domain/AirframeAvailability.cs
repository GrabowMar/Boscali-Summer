using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.Airframes.Domain;

internal static class AirframeAvailability
{
    // Both availability queries run frequently and may share the same prefab array. Copy only on change.
    internal static T[] SetListed<T>(T[] available, T aircraft, bool allowed)
    {
        int first = Array.IndexOf(available, aircraft);
        if (first < 0)
        {
            if (!allowed) return available;
            Array.Resize(ref available, available.Length + 1);
            available[available.Length - 1] = aircraft;
            return available;
        }
        if (allowed && Array.LastIndexOf(available, aircraft) == first) return available;

        var trimmed = new List<T>(available.Length);
        for (int i = 0; i < available.Length; i++)
            if ((allowed && i == first) || !EqualityComparer<T>.Default.Equals(available[i], aircraft))
                trimmed.Add(available[i]);
        return trimmed.ToArray();
    }

    // An explicit zero in a mission or save is a stock decision. Only missing entries inherit stock.
    internal static int InitialStock(bool declared, bool restricted, int primary, int fallback = 0, int limit = int.MaxValue)
    {
        if (declared || restricted) return 0;
        return Math.Clamp(primary > 0 ? primary : fallback, 0, limit);
    }
}
