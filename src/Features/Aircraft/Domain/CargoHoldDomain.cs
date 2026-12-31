using System;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>
/// Cargo hold rules without game types: which shelf of the cargo page a vehicle stands on, in which order loads drop, and
/// how to load the same units again so that one of them drops sooner or later.
/// </summary>
internal static class CargoHoldDomain
{
    // A loadout with more loads than this does not reach the host (LoadoutWriters).
    internal const int MostLoads = 64;
    internal const int Supplies = 0, Light = 1, Armour = 2, Artillery = 3, AirDefence = 4;

    // By the game's VehicleType: truck, UGV, LCV, AFV, MBT, artillery, AAA, two kinds of SAM, radar. Below 0 is no vehicle.
    internal static int ShelfOf(int vehicleType) => vehicleType switch
    {
        < 0 => Supplies,
        <= 2 => Light,
        <= 4 => Armour,
        5 => Artillery,
        _ => AirDefence,
    };

    // The game drops the load whose middle is furthest aft, and of two alike the one loaded first.
    // depth is per unit. An infinite one never drops and stands at the end.
    internal static int[] DropOrder(int[] loadOrder, float[] depth)
    {
        var drops = (int[])loadOrder.Clone();
        for (int i = 1; i < drops.Length; i++)
        {
            int unit = drops[i], at = i;
            for (; at > 0 && depth[drops[at - 1]] > depth[unit]; at--) drops[at] = drops[at - 1];
            drops[at] = unit;
        }
        return drops;
    }

    // The game packs the floor by itself in the order of loading, so only another load order moves a unit. Of those that
    // put it on the wanted side (step below 0: sooner) the nearest place wins, then the one that leaves the others alone.
    // pack gives the depth per unit for a load order, or null when it does not fit. Null when no order does it.
    internal static int[] Move(int count, int unit, int step, Func<int[], float[]> pack)
    {
        var now = new int[count];
        for (int i = 0; i < count; i++) now[i] = i;
        float[] depth = pack(now);
        if (depth == null || step == 0 || (uint)unit >= (uint)count || float.IsPositiveInfinity(depth[unit])) return null;
        int[] before = DropOrder(now, depth), best = null;
        int from = Array.IndexOf(before, unit), least = int.MaxValue;
        for (int n = 0; n < 2 * count; n++)
        {
            int to = n % count;
            if (to == unit) continue;
            var tried = (int[])now.Clone();
            if (n < count)
            {
                // Taken out and put in elsewhere, the rest closes up.
                int way = to > unit ? 1 : -1;
                for (int i = unit; i != to; i += way) tried[i] = tried[i + way];
                tried[to] = unit;
            }
            else (tried[unit], tried[to]) = (tried[to], tried[unit]);
            depth = pack(tried);
            if (depth == null) continue;
            int[] after = DropOrder(tried, depth);
            int moved = Array.IndexOf(after, unit) - from;
            if (moved == 0 || moved > 0 != step > 0) continue;
            int cost = Math.Abs(moved) * count * count + Disorder(before, after, unit);
            if (cost >= least) continue;
            least = cost;
            best = tried;
        }
        return best;
    }

    // Pairs of other units that swapped places in the drop order.
    private static int Disorder(int[] before, int[] after, int unit)
    {
        var place = new int[after.Length];
        for (int i = 0; i < after.Length; i++) place[after[i]] = i;
        int swapped = 0;
        for (int i = 0; i < before.Length; i++)
            for (int j = i + 1; j < before.Length; j++)
                if (before[i] != unit && before[j] != unit && place[before[i]] > place[before[j]]) swapped++;
        return swapped;
    }
}
