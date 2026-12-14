using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain.War;

/// <summary>Where each resource's single plant goes. Plants are dealt to the sides in turn, so on a two-side map
/// each starts with two, and sit deep in that side's own territory.</summary>
internal static class WarPlantSites
{
    /// <summary>Zone ids to try for <paramref name="kind"/>'s plant, best first: the owning side's towns, factories
    /// and ports deepest behind the front, then its airbases, then everyone else's zones. OPS sites never.</summary>
    internal static void Candidates(IReadOnlyList<WarZoneView> zones, WarResource kind, List<int> into)
    {
        into.Clear();
        if (zones == null) return;
        var sides = new List<byte>(4);
        for (int i = 0; i < zones.Count; i++)
            if (zones[i].Owner != 0 && !sides.Contains(zones[i].Owner)) sides.Add(zones[i].Owner);
        sides.Sort();
        byte owner = sides.Count > 0 ? sides[(int)kind % sides.Count] : (byte)0;

        var ranked = new List<(int tier, float depth, int id)>(zones.Count);
        for (int i = 0; i < zones.Count; i++)
        {
            WarZoneView z = zones[i];
            if (z.Kind == WarZoneKind.OpsSite || !float.IsFinite(z.X) || !float.IsFinite(z.Z)) continue;
            float depth = float.MaxValue;
            for (int j = 0; j < zones.Count; j++)
            {
                WarZoneView e = zones[j];
                if (e.Owner == 0 || e.Owner == z.Owner) continue;
                float dx = z.X - e.X, dz = z.Z - e.Z;
                depth = MathF.Min(depth, dx * dx + dz * dz);
            }
            int tier = (z.Owner == owner ? 0 : 2) + (z.Kind == WarZoneKind.Airbase ? 1 : 0);
            ranked.Add((tier, -depth, z.Id));
        }
        ranked.Sort();
        for (int i = 0; i < ranked.Count; i++) into.Add(ranked[i].id);
    }
}
