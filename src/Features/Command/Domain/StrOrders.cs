using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Command.Domain;

/// <summary>Builds the orders for one town, so the panel, a right-click and a map tool mean the same.</summary>
internal static class StrOrders
{
    /// <summary>What to do with a town from now on. Its priority and tempo stay.</summary>
    public static WarOrder For(in WarSnapshotView snap, byte side, int zoneId, WarIntent intent, int[] groupIds = null)
    {
        WarOrder order = Keep(in snap, side, zoneId);
        order.Directive.Intent = intent;
        order.Directive.AirAssault = false;
        order.GroupIds = groupIds;
        if (intent != WarIntent.Secure || groupIds != null || WarState.PreviewOrder(order).Valid) return order;
        // No road of ours leads there, so it can only be taken from the air.
        WarOrder byAir = order;
        byAir.Directive.AirAssault = true;
        return WarState.PreviewOrder(byAir).Valid ? byAir : order;
    }

    public static WarOrder Priority(in WarSnapshotView snap, byte side, int zoneId, WarPriority priority)
    {
        WarOrder order = Keep(in snap, side, zoneId);
        order.Directive.Priority = priority;
        return order;
    }

    /// <summary>Sends battle groups to a town: they hold one of ours and attack any other.</summary>
    public static WarOrderResult Send(in WarSnapshotView snap, byte side, int[] groupIds, in WarZoneView town) =>
        town.Owner == side
            ? WarState.CommandGroups(groupIds, WarGroupMission.Objective, town.Id)
            : WarState.SubmitOrder(For(in snap, side, town.Id, WarIntent.Secure, groupIds));

    private static WarOrder Keep(in WarSnapshotView snap, byte side, int zoneId)
    {
        bool known = snap.TryGetObjective(side, zoneId, out WarObjectiveView now);
        return new WarOrder
        {
            Side = side,
            Verb = WarVerbKind.Directive,
            ZoneId = zoneId,
            Directive = now.Directive,
            Aggressiveness = known ? now.Aggressiveness : WarAggressiveness.Balanced,
        };
    }
}
