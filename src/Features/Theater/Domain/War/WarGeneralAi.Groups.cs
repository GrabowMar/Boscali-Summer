using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain.War;

/// <summary>Who holds which road, who rests, who waits in the rear, and who goes where next.</summary>
internal sealed partial class WarGeneralAi
{
    private const float CareEveryS = 5f;
    private const float StayS = 180f;
    private const float NoReplacementsS = 480f;
    private const float AtTownM = 2000f;

    private sealed class GroupRecord
    {
        public int Alive;
        /// <summary>What it is measured against: the most vehicles it has had.</summary>
        public int Full;
        /// <summary>Share of the group lost since readiness last took note.</summary>
        public float LostShare;
        public float GrewAt;
        public float MovedAt = float.NegativeInfinity;
        /// <summary>Too few left to fight; it rests until it is filled up again.</summary>
        public bool Worn;
        /// <summary>The road it holds, and the front and the list its slot was read from.</summary>
        public int LinkId, FrontId;
        public int[] Roads;
        /// <summary>The attack it was picked for, and the one it was driven out of.</summary>
        public int AttackId, LeftAttack;
    }

    /// <summary>One contested road of the side under review, seen from our end.</summary>
    private sealed class Road
    {
        public Front Front;
        public Link Link;
        public Zone Ours, Theirs;
        public float HoldX, HoldZ;
        public float Own, Enemy, Lent;
        public int Groups, LentGroups;
        /// <summary>The enemy is at our town, or fights the groups on the road and is clearly stronger.</summary>
        public bool Pressed;
        public bool InContact;
        /// <summary>An operation goes along it.</summary>
        public bool Busy;
        /// <summary>Nobody can get there.</summary>
        public bool Shut;

        // The enemy cannot drive over water, so a town by the sea needs nobody until somebody lands.
        public bool ByLand => !Link.IsSeaOrAirFallback;
        public float Need => Enemy - Own;
    }

    private readonly Dictionary<int, GroupRecord> records = new Dictionary<int, GroupRecord>(48);
    private readonly List<int> goneScratch = new List<int>(8);
    private readonly List<Road> roads = new List<Road>(16);
    private readonly List<Road> roadPool = new List<Road>(16);
    private readonly List<BattleGroup> idle = new List<BattleGroup>(16);
    // Of the side under review: groups fit to fight, and how many of them wait in the rear.
    private int fighting, resting;
    private bool ordersChanged, frontsChanged;

    // ---- What is known about a group -----------------------------------------------------------------------------

    private GroupRecord RecordOf(BattleGroup g)
    {
        if (!records.TryGetValue(g.Id, out GroupRecord rec))
            // A new group in the rear is still being filled; one found in the field is as strong as it ever was.
            records[g.Id] = rec = new GroupRecord
            {
                Alive = g.AliveCount, Full = g.Mission == WarGroupMission.Reserve ? g.MaxCount : g.AliveCount,
            };
        return rec;
    }

    /// <summary>A group that a seated player has raised or given a place is that player's alone.</summary>
    private bool Free(BattleGroup g) => g.IsAutoAdopted || !IsPlayerSeated(g.Side);

    private static bool CanFight(BattleGroup g) =>
        g.AliveCount > 0 && WarAttackRules.IsCombat(g.Template) && g.Activity != WarGroupActivity.Withdraw;

    /// <summary>A fighting group for the field; a garrison stays in its town for as long as that is ours.</summary>
    private static bool IsFieldGroup(WarModel model, BattleGroup g, byte side) =>
        g.Side == side && g.AliveCount > 0 && WarAttackRules.IsCombat(g.Template) &&
        (g.Mission != WarGroupMission.Garrison || !model.TryGetZone(g.TargetZoneId, out Zone town) || town.Owner != side);

    /// <summary>Notes what the groups have lost and gained since the last tick, and the roads they hold.</summary>
    private void TrackGroups(WarModel model)
    {
        float now = model.GameTime;
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            GroupRecord rec = RecordOf(g);
            if (g.AliveCount < rec.Alive) rec.LostShare += 1f - (float)g.AliveCount / rec.Alive;
            rec.Full = Math.Max(rec.Full, g.AliveCount);
            bool worn = WarAttackRules.IsWorn(rec.Worn, g.AliveCount, rec.Full);
            if (g.AliveCount > rec.Alive || (worn && !rec.Worn)) rec.GrewAt = now;
            if (worn && now - rec.GrewAt >= NoReplacementsS)
            {
                rec.Full = g.AliveCount;
                worn = false;
            }
            rec.Worn = worn;
            rec.Alive = g.AliveCount;
            KeepRoad(model, g, rec);
        }
        if (records.Count <= model.Groups.Count) return;
        goneScratch.Clear();
        foreach (int id in records.Keys)
            if (model.FindGroup(id) == null) goneScratch.Add(id);
        for (int i = 0; i < goneScratch.Count; i++) records.Remove(goneScratch[i]);
    }

    /// <summary>
    /// Every captured town changes the fronts and their lists of roads, and with them what a slot stands for. A group
    /// gets the slot that keeps it on its road; when that road is behind the lines now it goes to the nearest one.
    /// </summary>
    private void KeepRoad(WarModel model, BattleGroup g, GroupRecord rec)
    {
        if (g.Mission is not (WarGroupMission.Frontline or WarGroupMission.Fallback) || g.FrontSlotIndex < 0) return;
        Front front = WarOrders.FindSideFront(model, g.Side, g.FrontId);
        int[] list = front?.LinkIds;
        if (rec.LinkId != 0 && rec.Roads != list && front?.IsPlayerDrawn != true)
        {
            bool seated = IsPlayerSeated(g.Side);
            if (list != null && Array.IndexOf(list, rec.LinkId) >= 0)
            {
                Order(g, g.Mission, front.Id, SlotOn(model, front, rec.LinkId, g), g.TargetZoneId);
            }
            else if (!seated || (front != null && rec.FrontId == front.Id))
            {
                MoveToNearestRoad(model, g, seated ? front : null);
                GetSideState(g.Side).NextCareAt = 0f;
                return;
            }
        }
        rec.FrontId = g.FrontId;
        rec.Roads = list;
        rec.LinkId = list == null || list.Length == 0 ? 0 : list[g.FrontSlotIndex % list.Length];
    }

    /// <summary>
    /// Puts a group on the nearest road of a front; null = of any front of its side. When that is too far the staff
    /// finds something else for it.
    /// </summary>
    private void MoveToNearestRoad(WarModel model, BattleGroup g, Front only)
    {
        Front front = null;
        Link road = null;
        Zone town = null;
        float nearestM = float.PositiveInfinity;
        for (int f = 0; f < model.Fronts.Count; f++)
        {
            Front candidate = model.Fronts[f];
            if (only != null ? candidate != only : candidate.Side != g.Side || candidate.IsPlayerDrawn || candidate.IsFallbackLine) continue;
            for (int i = 0; i < candidate.LinkIds.Length; i++)
            {
                if (!model.TryGetLink(candidate.LinkIds[i], out Link link) || !TryEnds(model, link, g.Side, out Zone ours, out _)) continue;
                (float x, float z) = HoldPlace(model, link, ours);
                // Over water only when there is nothing else.
                float metres = Distance(g.X, g.Z, x, z) + (link.IsSeaOrAirFallback ? 1e6f : 0f);
                if (metres < nearestM) (front, road, town, nearestM) = (candidate, link, ours, metres);
            }
        }
        if (road != null && (nearestM <= WarAttackRules.MaxMarchM || IsPlayerSeated(g.Side))) PostOn(model, g, front, road.Id, town, g.Mission);
        else (RecordOf(g).LinkId, RecordOf(g).AttackId) = (0, 0);
    }

    // ---- Orders ----------------------------------------------------------------------------------------------------

    private bool Order(BattleGroup g, WarGroupMission mission, int frontId, int slot, int zoneId)
    {
        if (g.Mission == mission && g.FrontId == frontId && g.FrontSlotIndex == slot && g.TargetZoneId == zoneId) return false;
        ordersChanged = true;
        frontsChanged |= g.FrontId != frontId;
        g.Mission = mission;
        g.FrontId = frontId;
        g.FrontSlotIndex = slot;
        g.TargetZoneId = zoneId;
        g.IsSettledHold = false;
        return true;
    }

    private bool FlushOrders(WarModel model)
    {
        if (!ordersChanged) return false;
        ordersChanged = false;
        model.SyncGroupLinksToFronts();
        return true;
    }

    private void PostOn(WarModel model, BattleGroup g, Front front, int linkId, Zone ours, WarGroupMission mission)
    {
        GroupRecord rec = RecordOf(g);
        if (rec.LinkId != linkId || float.IsNegativeInfinity(rec.MovedAt)) rec.MovedAt = model.GameTime;
        rec.LinkId = linkId;
        rec.FrontId = front.Id;
        rec.Roads = front.LinkIds;
        Order(g, mission, front.Id, SlotOn(model, front, linkId, g), ours.Id);
    }

    /// <summary>A place on one road of a front: the steerer takes the road from the slot's remainder and the lane from the rest.</summary>
    private static int SlotOn(WarModel model, Front front, int linkId, BattleGroup g)
    {
        int count = front.LinkIds.Length, index = Array.IndexOf(front.LinkIds, linkId);
        bool here = g.FrontId == front.Id && g.FrontSlotIndex >= 0;
        if (index < 0) return here ? g.FrontSlotIndex : model.AssignStickyFrontSlot(front.Id, front.Side, g.Id);
        if (here && g.FrontSlotIndex % count == index) return g.FrontSlotIndex;
        for (int slot = index; ; slot += count)
        {
            bool taken = false;
            for (int i = 0; i < model.Groups.Count && !taken; i++)
            {
                BattleGroup other = model.Groups[i];
                taken = other != g && other.Side == front.Side && other.FrontId == front.Id && other.FrontSlotIndex == slot;
            }
            if (!taken) return slot;
        }
    }

    /// <summary>To the nearest town of ours without an enemy next door, by way of the towns between when that is far.</summary>
    private void Rest(WarModel model, BattleGroup g)
    {
        if (IsOnTheWay(model, g) || (g.Mission == WarGroupMission.Reserve &&
            model.TryGetZone(g.TargetZoneId, out Zone at) && at.Owner == g.Side && IsSafe(model, at))) return;
        Zone nearest = NearestTown(model, g, safeOnly: false);
        if (nearest == null) return;
        Zone town = NearestTown(model, g, safeOnly: true) ?? nearest;
        if (Distance(g.X, g.Z, town.X, town.Z) > WarAttackRules.MaxMarchM) town = StopTowards(model, g, town.X, town.Z) ?? nearest;
        SendToRear(model, g, WarGroupMission.Reserve, town);
    }

    private void SendToRear(WarModel model, BattleGroup g, WarGroupMission mission, Zone town)
    {
        GroupRecord rec = RecordOf(g);
        rec.LinkId = rec.AttackId = 0;
        if (Order(g, mission, 0, -1, town.Id)) rec.MovedAt = model.GameTime;
    }

    /// <summary>A reserve that has not reached its town yet gets there before it is sent on.</summary>
    private static bool IsOnTheWay(WarModel model, BattleGroup g) =>
        g.Mission == WarGroupMission.Reserve && model.TryGetZone(g.TargetZoneId, out Zone town) && town.Owner == g.Side &&
        Distance(g.X, g.Z, town.X, town.Z) > AtTownM;

    private static bool IsSafe(WarModel model, Zone town)
    {
        for (int i = 0; i < town.LinkIds.Length; i++)
            if (model.TryGetLink(town.LinkIds[i], out Link link) && !link.IsSeaOrAirFallback &&
                model.TryGetZone(link.ZoneA == town.Id ? link.ZoneB : link.ZoneA, out Zone next) &&
                next.Owner != 0 && next.Owner != town.Owner) return false;
        return true;
    }

    private static Zone NearestTown(WarModel model, BattleGroup g, bool safeOnly)
    {
        Zone best = null;
        float bestM = float.PositiveInfinity;
        for (int i = 0; i < model.Zones.Count; i++)
        {
            Zone town = model.Zones[i];
            float metres = Distance(g.X, g.Z, town.X, town.Z);
            if (town.Owner != g.Side || metres >= bestM || (safeOnly && !IsSafe(model, town))) continue;
            best = town;
            bestM = metres;
        }
        return best;
    }

    /// <summary>The town of ours within one march that brings a group nearest to a place farther away; null = none on the way.</summary>
    private static Zone StopTowards(WarModel model, BattleGroup g, float x, float z)
    {
        Zone best = null;
        float bestM = Distance(g.X, g.Z, x, z) - AtTownM;
        for (int i = 0; i < model.Zones.Count; i++)
        {
            Zone town = model.Zones[i];
            float metres = Distance(town.X, town.Z, x, z);
            if (town.Owner != g.Side || metres >= bestM || Distance(g.X, g.Z, town.X, town.Z) > WarAttackRules.MaxMarchM) continue;
            best = town;
            bestM = metres;
        }
        return best;
    }

    // ---- Roads -----------------------------------------------------------------------------------------------------

    /// <summary>Lines a player drew are no fronts any more once the player is gone and no order is open on them.</summary>
    private bool InUse(Front front) => !front.IsFallbackLine &&
        (!front.IsPlayerDrawn || IsPlayerSeated(front.Side) || front.Directive.Intent is WarIntent.Secure or WarIntent.Advance);

    /// <summary>Looks at every contested road of a side: who holds it, and what is known to threaten it.</summary>
    private void SurveyRoads(WarModel model, byte side)
    {
        roads.Clear();
        CountGroups(model, side);
        for (int f = 0; f < model.Fronts.Count; f++)
        {
            Front front = model.Fronts[f];
            if (front.Side != side || front.IsPlayerDrawn || front.IsFallbackLine) continue;
            Offensive off = WarOrders.ActiveOperation(model, front);
            int target = off != null ? GetCurrentTargetZoneId(model, off) : 0;
            for (int l = 0; l < front.LinkIds.Length; l++)
            {
                if (!model.TryGetLink(front.LinkIds[l], out Link link) || !TryEnds(model, link, side, out Zone ours, out Zone theirs)) continue;
                float atTown = KnownEnemyNear(side, ours.X, ours.Z);
                if (roadPool.Count == roads.Count) roadPool.Add(new Road());
                Road road = roadPool[roads.Count];
                (road.Front, road.Link, road.Ours, road.Theirs) = (front, link, ours, theirs);
                (road.HoldX, road.HoldZ) = HoldPlace(model, link, ours);
                road.Own = 0f;
                road.Groups = 0;
                road.Enemy = atTown;
                road.Pressed = atTown > 1f || (ours.CandidateOwner != 0 && ours.CandidateOwner != side && ours.CaptureHoldSeconds > 0f);
                road.Busy = theirs.Id == target;
                road.InContact = road.Shut = false;
                if (road.ByLand)
                {
                    (float x, float z) = OnRoad(model, link, ours, LineFrom(link, ours));
                    road.Enemy = MathF.Max(atTown, KnownEnemyNear(side, x, z));
                }
                roads.Add(road);
            }
        }
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            Road road = IsFieldGroup(model, g, side) ? RoadOf(g) : null;
            if (road == null) continue;
            road.Groups++;
            road.Own += WarAttackRules.Strength(g);
            road.InContact |= g.Activity is WarGroupActivity.Fight or WarGroupActivity.Withdraw;
        }
        for (int i = 0; i < roads.Count; i++) roads[i].Pressed |= roads[i].InContact && roads[i].Own < 0.8f * roads[i].Enemy;
    }

    private void CountGroups(WarModel model, byte side)
    {
        fighting = resting = 0;
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (!IsFieldGroup(model, g, side) || RecordOf(g).Worn) continue;
            fighting++;
            if (g.Mission == WarGroupMission.Reserve) resting++;
        }
    }

    private float KnownEnemyNear(byte side, float x, float z)
    {
        float power = KnownEnemyPower != null ? KnownEnemyPower(side, x, z, TownM) : 0f;
        return float.IsNaN(power) ? 0f : power;
    }

    /// <summary>The road a group on the line holds, of those under review.</summary>
    private Road RoadOf(BattleGroup g)
    {
        if (g.Mission is not (WarGroupMission.Frontline or WarGroupMission.Fallback)) return null;
        int linkId = RecordOf(g).LinkId;
        for (int i = 0; i < roads.Count; i++)
            if (roads[i].Link.Id == linkId) return roads[i];
        return null;
    }

    private static bool TryEnds(WarModel model, Link link, byte side, out Zone ours, out Zone theirs)
    {
        ours = theirs = null;
        if (!model.TryGetZone(link.ZoneA, out Zone a) || !model.TryGetZone(link.ZoneB, out Zone b) ||
            (a.Owner == side) == (b.Owner == side)) return false;
        (ours, theirs) = a.Owner == side ? (a, b) : (b, a);
        return true;
    }

    /// <summary>Metres along a road from our end to the front line.</summary>
    private static float LineFrom(Link road, Zone ours) =>
        (road.ZoneA == ours.Id ? road.CommittedFrontRatio : 1f - road.CommittedFrontRatio) * road.LengthM;

    /// <summary>Where a road is held: a stand-off behind the front line, or in our town when it leads over water.</summary>
    private static (float X, float Z) HoldPlace(WarModel model, Link road, Zone ours) => road.IsSeaOrAirFallback
        ? (ours.X, ours.Z)
        : OnRoad(model, road, ours, MathF.Max(150f, LineFrom(road, ours) - WarRules.FrontStandoffM));

    /// <summary>A place on a road this far from our end; the steerer keeps the same distance from the towns.</summary>
    private static (float X, float Z) OnRoad(WarModel model, Link road, Zone ours, float metres)
    {
        model.TryGetZone(road.ZoneA, out Zone a);
        model.TryGetZone(road.ZoneB, out Zone b);
        float share = Math.Clamp(metres / MathF.Max(1f, road.LengthM), 0.02f, 0.98f);
        return FrontLineGeometry.SampleRoadPath(
            road.RoadPath, a.X, a.Z, b.X, b.Z, road.ZoneA == ours.Id ? share : 1f - share, out _, out _);
    }

    private static float Distance(float ax, float az, float bx, float bz) =>
        MathF.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));

    // ---- Care (sides without a player in the seat) -----------------------------------------------------------------

    /// <summary>
    /// Every few seconds: worn groups go to the rear, everyone else holds a road or waits in reserve. A group with a
    /// road keeps it; reserves go where the enemy is strongest, and no order is longer than one march.
    /// </summary>
    private void LookAfterGroups(WarModel model, byte side, SidePlannerState st)
    {
        if (model.GameTime < st.NextCareAt || model.Groups.Count == 0) return;
        st.NextCareAt = model.GameTime + CareEveryS;
        SurveyRoads(model, side);
        if (roads.Count == 0) return;

        idle.Clear();
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (!IsFieldGroup(model, g, side)) continue;
            GroupRecord rec = RecordOf(g);
            Road road = RoadOf(g);
            Front front = WarOrders.FindSideFront(model, side, g.FrontId);
            Offensive off = front != null ? WarOrders.ActiveOperation(model, front) : null;
            if (rec.Worn)
            {
                Leave(road, g);
                Rest(model, g);
            }
            else if (g.Mission == WarGroupMission.Reserve)
            {
                if (!operations.ContainsKey(rec.LeftAttack)) idle.Add(g);
            }
            else if ((off != null && off.Phase <= WarOffensivePhase.Attack && rec.AttackId == off.Id && Attacks(g, off)) ||
                (front != null && front.IsPlayerDrawn && InUse(front)))
            {
                // Part of the attack until it is over, wherever that takes it, or on a line that a player's order still stands for.
            }
            else if (road != null && !float.IsNegativeInfinity(rec.MovedAt) && Distance(g.X, g.Z, road.HoldX, road.HoldZ) <= WarAttackRules.MaxMarchM)
            {
                PostOn(model, g, road.Front, road.Link.Id, road.Ours, off != null ? g.Mission : WarGroupMission.Frontline);
            }
            else
            {
                Leave(road, g);
                idle.Add(g);
            }
        }

        int quota = WarAttackRules.ReserveOf(fighting);
        PostIdle(model, quota, st.GoalZoneId);
        for (int i = 0; i < idle.Count; i++) Rest(model, idle[i]);
        Spread(model, side, quota, st.GoalZoneId);
        MoveSupport(model, side);
    }

    private static void Leave(Road road, BattleGroup g)
    {
        if (road == null) return;
        road.Groups--;
        road.Own -= WarAttackRules.Strength(g);
    }

    /// <summary>The groups that hold the roads of a front, without those that Gather has lent out.</summary>
    private int GroupsOn(Front front)
    {
        int groups = 0;
        for (int i = 0; i < roads.Count; i++)
            if (roads[i].Front.Id == front.Id) groups += roads[i].Groups - roads[i].LentGroups;
        return groups;
    }

    /// <summary>A road the enemy could walk in on: they are there, or the whole front has nobody.</summary>
    private bool IsOpen(Road road) => road.ByLand && road.Groups == 0 && (road.Enemy > 1f || GroupsOn(road.Front) == 0);

    /// <summary>Towns under attack come first, then open roads; what is left beyond the reserve goes where the next town is to be taken.</summary>
    private void PostIdle(WarModel model, int quota, int goalZoneId)
    {
        while (idle.Count > 0)
        {
            Road road = null;
            int rank = 0;
            for (int i = 0; i < roads.Count; i++)
            {
                Road r = roads[i];
                int urgency = r.Shut ? 0 : r.Pressed && r.Need > 0f ? 5 : !r.ByLand ? 0 : IsOpen(r) ? 4
                    : idle.Count <= quota ? 0 : r.Busy || r.Theirs.Id == goalZoneId ? 3 : r.Groups == 0 ? 2 : 1;
                if (urgency == 0 || urgency < rank || (urgency == rank && r.Need <= road.Need)) continue;
                road = r;
                rank = urgency;
            }
            if (road == null) return;
            BattleGroup nearest = null;
            float nearestM = float.PositiveInfinity;
            for (int i = 0; i < idle.Count; i++)
            {
                BattleGroup g = idle[i];
                float metres = Distance(g.X, g.Z, road.HoldX, road.HoldZ);
                if (metres > nearestM || (metres == nearestM && g.Id > nearest.Id) || !CanGetTo(model, g, road)) continue;
                nearest = g;
                nearestM = metres;
            }
            if (nearest == null)
            {
                road.Shut = true;
                continue;
            }
            idle.Remove(nearest);
            Post(model, nearest, road);
        }
    }

    /// <summary>An open road, then a thin reserve, gets a group from a quiet road that has several.</summary>
    private void Spread(WarModel model, byte side, int quota, int goalZoneId)
    {
        while (true)
        {
            Road empty = null;
            for (int i = 0; i < roads.Count; i++)
                if (!roads[i].Shut && IsOpen(roads[i]) && (empty == null || roads[i].Enemy > empty.Enemy)) empty = roads[i];
            if (empty == null && idle.Count >= quota) return;

            BattleGroup best = null;
            float bestScore = float.PositiveInfinity;
            for (int i = 0; i < model.Groups.Count; i++)
            {
                BattleGroup g = model.Groups[i];
                if (g.Side != side || !CanFight(g) || g.Activity != WarGroupActivity.Hold || g.ToGoM > WarAttackRules.InPlaceM) continue;
                Road from = RoadOf(g);
                if (from == null || g.FrontId != from.Front.Id || from.Busy || from.Pressed || from.Theirs.Id == goalZoneId || from.Groups < (from.ByLand ? 2 : 1) ||
                    model.GameTime - RecordOf(g).MovedAt < StayS || (empty != null && !CanGetTo(model, g, empty))) continue;
                float score = empty != null ? Distance(g.X, g.Z, empty.HoldX, empty.HoldZ) : from.Need;
                if (score > bestScore || (score == bestScore && g.Id > best.Id)) continue;
                best = g;
                bestScore = score;
            }
            if (best != null)
            {
                Leave(RoadOf(best), best);
                if (empty != null)
                {
                    Post(model, best, empty);
                    continue;
                }
                Rest(model, best);
                idle.Add(best);
            }
            else if (empty != null) empty.Shut = true;
            else return;
        }
    }

    private static bool CanGetTo(WarModel model, BattleGroup g, Road road) =>
        Distance(g.X, g.Z, road.HoldX, road.HoldZ) <= WarAttackRules.MaxMarchM || IsOnTheWay(model, g) ||
        StopTowards(model, g, road.HoldX, road.HoldZ) != null;

    /// <summary>Sends a group to a road, or to the next town on the way when that is too far for one order.</summary>
    private void Post(WarModel model, BattleGroup g, Road road)
    {
        road.Groups++;
        road.Own += WarAttackRules.Strength(g);
        if (Distance(g.X, g.Z, road.HoldX, road.HoldZ) <= WarAttackRules.MaxMarchM)
        {
            // An attack that is under way is joined from behind: SendIn waits until they have come up.
            Offensive off = WarOrders.ActiveOperation(model, road.Front);
            bool behind = off != null && (!road.Busy || off.Phase == WarOffensivePhase.Attack);
            PostOn(model, g, road.Front, road.Link.Id, road.Ours, behind ? WarGroupMission.Fallback : WarGroupMission.Frontline);
            RecordOf(g).AttackId = behind && road.Busy ? off.Id : 0;
        }
        else if (!IsOnTheWay(model, g))
            SendToRear(model, g, WarGroupMission.Reserve, StopTowards(model, g, road.HoldX, road.HoldZ));
    }

    /// <summary>
    /// Artillery, air defence and trucks go along with the attack that is under way. Without one only newcomers get
    /// a place, where the need is greatest. Air defence that found its post in the mission stays there.
    /// </summary>
    private void MoveSupport(WarModel model, byte side)
    {
        Road main = null;
        for (int i = 0; i < roads.Count; i++)
        {
            Road road = roads[i];
            if (road.ByLand && (main == null || (road.Busy == main.Busy ? road.Need > main.Need : road.Busy))) main = road;
        }
        if (main == null) return;
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (g.Side != side || g.AliveCount <= 0 || WarAttackRules.IsCombat(g.Template)) continue;
            GroupRecord rec = RecordOf(g);
            bool newcomer = g.Mission != WarGroupMission.Garrison && float.IsNegativeInfinity(rec.MovedAt);
            if (!(main.Busy || newcomer) || model.GameTime - rec.MovedAt < StayS || !(newcomer || IsInPlace(model, g)) || GoesAlong(g) ||
                (g.Mission == WarGroupMission.Garrison && float.IsNegativeInfinity(rec.MovedAt))) continue;

            if (Distance(g.X, g.Z, main.Ours.X, main.Ours.Z) > WarAttackRules.MaxMarchM)
            {
                Zone stop = IsOnTheWay(model, g) ? null : StopTowards(model, g, main.Ours.X, main.Ours.Z);
                if (stop != null) SendToRear(model, g, WarGroupMission.Reserve, stop);
            }
            else if (g.Template == WarGroupTemplate.FireSupport)
            {
                PostOn(model, g, main.Front, main.Link.Id, main.Ours, WarGroupMission.Frontline);
            }
            else
            {
                SendToRear(model, g, g.Template == WarGroupTemplate.AirDefense ? WarGroupMission.Garrison : WarGroupMission.Reserve, main.Ours);
            }
        }
    }

    /// <summary>Whether a support group is already at the town that an attack goes out from.</summary>
    private bool GoesAlong(BattleGroup g)
    {
        for (int i = 0; i < roads.Count; i++)
            if (roads[i].Busy && roads[i].Ours.Id == g.TargetZoneId) return true;
        return false;
    }

    /// <summary>The player has left the seat: the stopped fronts go on, and so do the groups the player had placed.</summary>
    private void TakeOver(WarModel model, byte side)
    {
        for (int i = 0; i < model.Fronts.Count; i++)
        {
            Front front = model.Fronts[i];
            if (front.Side != side || front.IsFallbackLine) continue;
            front.ExecutePlan = true;
            WarDirective plan = front.Directive;
            if (plan.Intent is not (WarIntent.Hold or WarIntent.Withdraw)) continue;
            plan.Intent = WarIntent.Auto;
            front.Directive = plan;
            front.Posture = WarPosture.Hold;
        }
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (g.Side != side) continue;
            // Only a player's order sets a stance, and a stance order alone leaves a staff group the staff's.
            g.Stance = WarGroupStance.Balanced;
            // The staff never calls a garrison out of a town of ours: from the reserve it can.
            if (!g.IsAutoAdopted && g.Mission == WarGroupMission.Garrison && WarAttackRules.IsCombat(g.Template))
                Order(g, WarGroupMission.Reserve, 0, -1, g.TargetZoneId);
        }
    }
}
