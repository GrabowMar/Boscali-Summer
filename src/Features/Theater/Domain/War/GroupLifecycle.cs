using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain.War;

/// <summary>A ground vehicle that belongs to no battle group.</summary>
internal struct Stray
{
    public float X;
    public float Z;
    public byte Side;
    /// <summary>The town it guards as a base defence of the mission; 0 when it is free to drive.</summary>
    public int Post;
    public bool Taken;
}

/// <summary>How battle groups form, fill up, merge and get raised from stock. Host only.</summary>
internal static class GroupLifecycle
{
    /// <summary>How close a vehicle has to be to a group, or to other strays, to belong to them.</summary>
    public const float JoinM = 900f;
    /// <summary>Strays form and join groups up to this size; packets and mergers may go further.</summary>
    public const int JoinUpTo = 14;
    // The steerer leaves a garrison vehicle at its post only within 1500 m of the town and of the leader's post.
    public const float PostToTownM = 1450f;
    public const float PostClusterM = 750f;
    public const float LoneStrayS = 90f;
    public const float LoneStrayReachM = 5000f;

    public const float PacketEveryS = 40f;
    public const int PacketSize = 4;
    public const float PacketReachM = 15000f;
    /// <summary>No replacements come out of a town with a known enemy this near.</summary>
    public const float QuietM = 3000f;

    public const float RemnantShare = 0.4f;
    public const float RemnantReachM = 2500f;

    public const float StockReadyS = 60f;
    public const float DeployEveryS = 90f;
    /// <summary>Fighting groups for every air defence group, and for every artillery group.</summary>
    public const int FightingPerSupport = 4;
    /// <summary>With this many ground vehicles, times the army size, an AI side raises no more groups.</summary>
    public const int VehiclesPerSide = 450;

    public static bool InContact(BattleGroup g) =>
        g.Activity is WarGroupActivity.Fight or WarGroupActivity.Assault or WarGroupActivity.Withdraw;

    /// <summary>
    /// The nearest group with room for one more vehicle, or null. Garrisons at their posts take nobody. While
    /// <paramref name="rebinding"/>, groups out of a save take the vehicles that stood around them, up to their old size.
    /// </summary>
    public static BattleGroup NearestWithRoom(WarModel model, byte side, float x, float z, float reachM, int upTo, bool rebinding)
    {
        BattleGroup nearest = null;
        float best = float.MaxValue;
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (g.Side != side || model.StandsAtPosts(g)) continue;
            bool saved = rebinding && g.Restored;
            int count = g.UnitIds.Length + g.PendingSpawns;
            if (count >= (saved ? g.MaxCount : upTo) || (count == 0 && !saved)) continue;
            float d2 = Distance2(g.X, g.Z, x, z);
            float reach = saved ? WarRules.AutoAdoptClusterRadiusM : reachM;
            if (d2 > reach * reach || d2 >= best) continue;
            best = d2;
            nearest = g;
        }
        return nearest;
    }

    /// <summary>Lists the seed and the free strays around it that could form a group with it.</summary>
    public static void Cluster(List<Stray> strays, int seed, List<int> picked)
    {
        picked.Clear();
        Stray first = strays[seed];
        picked.Add(seed);
        float reach = first.Post != 0 ? PostClusterM : JoinM;
        for (int i = 0; i < strays.Count && picked.Count < JoinUpTo; i++)
        {
            Stray other = strays[i];
            if (i == seed || other.Taken || other.Side != first.Side || other.Post != first.Post) continue;
            if (Distance2(first.X, first.Z, other.X, other.Z) <= reach * reach) picked.Add(i);
        }
    }

    /// <summary>Whether replacements may be sent to the group now.</summary>
    public static bool WantsPacket(BattleGroup g) =>
        g.AliveCount > 0 && g.PendingSpawns == 0 && g.NeededVehicleKeys.Length > 0 &&
        g.UnitIds.Length < WarRules.MaxVehiclesPerGroup && !InContact(g);

    /// <summary>Whether replacements go to <paramref name="a"/> before <paramref name="b"/>: the weaker group first, by tenths
    /// of its full strength; between equals the one in reserve, then the one a seated player commands.</summary>
    public static bool GoesFirst(BattleGroup a, BattleGroup b, bool playerSeated)
    {
        int tenthsA = 10 * a.AliveCount / Math.Max(1, a.MaxCount), tenthsB = 10 * b.AliveCount / Math.Max(1, b.MaxCount);
        if (tenthsA != tenthsB) return tenthsA < tenthsB;
        bool reserveA = a.Mission == WarGroupMission.Reserve;
        if (reserveA != (b.Mission == WarGroupMission.Reserve)) return reserveA;
        if (playerSeated && a.IsAutoAdopted != b.IsAutoAdopted) return b.IsAutoAdopted;
        return a.AliveCount * b.MaxCount < b.AliveCount * a.MaxCount;
    }

    /// <summary>The two worn-down groups of a side that should go on as one: of one kind if possible, then the closest pair.</summary>
    public static bool FindRemnants(WarModel model, byte side, bool playerSeated, out BattleGroup into, out BattleGroup from)
    {
        into = from = null;
        float best = float.MaxValue;
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup a = model.Groups[i];
            if (a.Side != side || !IsRemnant(model, a, playerSeated)) continue;
            for (int j = i + 1; j < model.Groups.Count; j++)
            {
                BattleGroup b = model.Groups[j];
                if (b.Side != side || !IsRemnant(model, b, playerSeated)) continue;
                float score = MathF.Sqrt(Distance2(a.X, a.Z, b.X, b.Z));
                if (score > RemnantReachM) continue;
                if (a.Template != b.Template) score += RemnantReachM;
                if (score >= best) continue;
                best = score;
                (into, from) = b.AliveCount > a.AliveCount ? (b, a) : (a, b);
            }
        }
        return into != null;
    }

    private static bool IsRemnant(WarModel model, BattleGroup g, bool playerSeated) =>
        g.AliveCount > 0 && g.PendingSpawns == 0 && g.AliveCount <= RemnantShare * g.MaxCount && !InContact(g) &&
        (g.IsAutoAdopted || !playerSeated) && !model.StandsAtPosts(g);

    public static void Merge(WarModel model, BattleGroup into, BattleGroup from)
    {
        into.Readiness += (from.Readiness - into.Readiness) * from.AliveCount / Math.Max(1, into.AliveCount + from.AliveCount);
        var ids = new int[into.UnitIds.Length + from.UnitIds.Length];
        into.UnitIds.CopyTo(ids, 0);
        from.UnitIds.CopyTo(ids, into.UnitIds.Length);
        into.UnitIds = ids;
        into.AliveCount += from.AliveCount;
        into.MaxCount = Math.Max(into.MaxCount, ids.Length);
        model.RemoveGroup(from.Id);
    }

    /// <summary>
    /// What a side raises next out of the kinds its stock covers (a bit for each): a support group when there are enough
    /// fighting groups for it, else the fighting kind it has the fewest of; null when neither can be had.
    /// </summary>
    public static WarGroupTemplate? NextTemplate(WarModel model, byte side, int covered)
    {
        Span<int> have = stackalloc int[WarBrigadeCatalog.GroupTemplateCount];
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (g.Side == side && !model.StandsAtPosts(g)) have[(int)g.Template]++;
        }
        int fighting = have[(int)WarGroupTemplate.Armor] + have[(int)WarGroupTemplate.Mechanized] + have[(int)WarGroupTemplate.AssaultRecon];
        WarGroupTemplate? next = null;
        for (int t = 0; t < have.Length; t++)
        {
            var template = (WarGroupTemplate)t;
            if ((covered & (1 << t)) == 0 || template == WarGroupTemplate.Logistics) continue;
            if (template is WarGroupTemplate.AirDefense or WarGroupTemplate.FireSupport)
            {
                if (fighting >= FightingPerSupport * (have[t] + 1)) return template;
            }
            else if (next == null || have[t] < have[(int)next.Value])
            {
                next = template;
            }
        }
        return next;
    }

    /// <summary>The front of a side with the fewest vehicles for each road to the enemy. Across the water there is nothing to do for them.</summary>
    public static Front NeediestFront(WarModel model, byte side)
    {
        Front neediest = null;
        float least = float.MaxValue;
        for (int i = 0; i < model.Fronts.Count; i++)
        {
            Front f = model.Fronts[i];
            if (f.Side != side || f.IsPlayerDrawn) continue;
            int roads = 0, vehicles = 0;
            for (int l = 0; l < f.LinkIds.Length; l++)
                if (TryOwnEnd(model, f.LinkIds[l], side, out _)) roads++;
            if (roads == 0) continue;
            for (int g = 0; g < model.Groups.Count; g++)
                if (model.Groups[g].FrontId == f.Id) vehicles += model.Groups[g].AliveCount + model.Groups[g].PendingSpawns;
            if ((float)vehicles / roads >= least) continue;
            least = (float)vehicles / roads;
            neediest = f;
        }
        return neediest;
    }

    /// <summary>The first town on the roads back from a front with only own towns around it; one at the front if there is none.</summary>
    public static int RearZone(WarModel model, Front front)
    {
        var seen = new HashSet<int>();
        var open = new Queue<int>();
        for (int i = 0; i < front.LinkIds.Length; i++)
            if (TryOwnEnd(model, front.LinkIds[i], front.Side, out int end) && seen.Add(end)) open.Enqueue(end);
        int atFront = open.Count > 0 ? open.Peek() : front.HqZoneId;
        while (open.Count > 0)
        {
            int id = open.Dequeue();
            if (!model.TryGetZone(id, out Zone zone)) continue;
            bool rear = true;
            for (int i = 0; i < zone.LinkIds.Length; i++)
            {
                if (!model.TryGetLink(zone.LinkIds[i], out Link link) || link.IsSeaOrAirFallback ||
                    !model.TryGetZone(link.ZoneA == id ? link.ZoneB : link.ZoneA, out Zone next)) continue;
                if (next.Owner != front.Side) rear = false;
                else if (seen.Add(next.Id)) open.Enqueue(next.Id);
            }
            if (rear) return id;
        }
        return atFront;
    }

    /// <summary>The town of a side at the end of a road; false for a link over water.</summary>
    private static bool TryOwnEnd(WarModel model, int linkId, byte side, out int zoneId)
    {
        zoneId = 0;
        if (!model.TryGetLink(linkId, out Link road) || road.IsSeaOrAirFallback) return false;
        if (model.TryGetZone(road.ZoneA, out Zone a) && a.Owner == side) zoneId = a.Id;
        else if (model.TryGetZone(road.ZoneB, out Zone b) && b.Owner == side) zoneId = b.Id;
        return zoneId != 0;
    }

    private static float Distance2(float ax, float az, float bx, float bz) => (ax - bx) * (ax - bx) + (az - bz) * (az - bz);
}
