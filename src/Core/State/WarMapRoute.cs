namespace BoscaliSummer.Core.State;

// Both map projections must agree on the live leg, including while ownership is changing.
internal readonly struct WarMapRoute
{
    public readonly WarZoneView Source;
    public readonly WarZoneView Target;
    public readonly int Step;

    private WarMapRoute(WarZoneView source, WarZoneView target, int step)
    {
        Source = source;
        Target = target;
        Step = step;
    }

    public static bool TryNext(in WarSnapshotView snapshot, byte side, int[] path, out int step, out WarZoneView target)
    {
        target = default;
        step = 0;
        if (side == 0 || path == null) return false;
        for (; step < path.Length; step++)
        {
            if (!TryZone(in snapshot, path[step], out target)) return false;
            if (target.Owner != side) return true;
        }
        target = default;
        return false;
    }

    /// <summary>The road an attack takes now: from the town it took last, or from the best of ours next to the target.</summary>
    public static bool TryResolve(in WarSnapshotView snapshot, byte side, int[] path, out WarMapRoute route)
    {
        route = default;
        if (!TryNext(in snapshot, side, path, out int step, out WarZoneView target)) return false;

        WarZoneView source = default;
        float best = float.NegativeInfinity;
        for (int i = 0; i < snapshot.Links.Count; i++)
        {
            WarLinkView link = snapshot.Links[i];
            int other = link.ZoneA == target.Id ? link.ZoneB : link.ZoneB == target.Id ? link.ZoneA : 0;
            if (other == 0 || !TryZone(in snapshot, other, out WarZoneView candidate) || candidate.Owner != side) continue;
            if (step > 0 && other == path[step - 1])
            {
                source = candidate;
                break;
            }
            float score = candidate.Strength - (link.IsSeaOrAirFallback ? 2f : 0f);
            if (score > best) { source = candidate; best = score; }
        }
        if (source.Id == 0) return false;
        route = new WarMapRoute(source, target, step);
        return true;
    }

    public static bool TryZone(in WarSnapshotView snapshot, int id, out WarZoneView zone)
    {
        for (int i = 0; i < snapshot.Zones.Count; i++)
        {
            zone = snapshot.Zones[i];
            if (zone.Id == id) return true;
        }
        zone = default;
        return false;
    }
}
