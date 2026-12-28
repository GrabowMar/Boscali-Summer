using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain;

/// <summary>Who holds which town, who rests, who waits in the rear, and who goes where next.</summary>
internal sealed partial class WarGeneralAi
{
    private const float CareEveryS = 5f;
    private const float StayS = 180f;
    private const float NoReplacementsS = 480f;
    private const float AtTownM = 2000f;
    /// <summary>A town stays under threat for this long after the last enemy was known near it.</summary>
    private const float CalmAfterS = 45f;
    /// <summary>How far past the place it holds a side looks down a road, at most to the middle of it.</summary>
    private const float LookoutM = 4000f;
    /// <summary>What an order to hold, and the main effort, add to a town's need: about a group.</summary>
    private const float OrderedNeed = 8f;

    private sealed class GroupRecord
    {
        public int Alive;
        /// <summary>What it is measured against: the most vehicles it has had.</summary>
        public int Full;
        /// <summary>Share of the group lost since readiness last took note.</summary>
        public float LostShare;
        public float GrewAt;
        /// <summary>When it got the task it has; never = nobody has given it one yet.</summary>
        public float MovedAt = float.NegativeInfinity;
        /// <summary>Too few left to fight; it rests until it is filled up again.</summary>
        public bool Worn;
        /// <summary>The attack it was picked for, and the one it was driven out of.</summary>
        public int AttackId, LeftAttack;
    }

    /// <summary>
    /// A way into a town of the side under review: a road from a town that is not ours or, without one, the town itself
    /// when it has to be held against whoever came another way.
    /// </summary>
    private sealed class Approach
    {
        public Zone Ours, Theirs;
        public Link Road;
        public WarDirective Plan;
        /// <summary>Where our groups stand on it, and where an attack along it forms up.</summary>
        public float HoldX, HoldZ, StartX, StartZ;
        public float Own, Enemy, Lent;
        public int Groups, LentGroups;
        /// <summary>The enemy is at our town, or fights the groups on the road and is clearly stronger.</summary>
        public bool Pressed;
        public bool InContact;
        /// <summary>An attack of ours goes along it.</summary>
        public bool Busy;
        /// <summary>Nobody can get there, or nobody shall.</summary>
        public bool Shut;

        /// <summary>An enemy could come along it; from a town of nobody none will.</summary>
        public bool Guarded => Theirs == null || Theirs.Owner != 0;
        /// <summary>Its groups stay, whatever the staff would like to do with them.</summary>
        public bool Keeps => Plan.Intent == WarIntent.Hold || Plan.Priority == WarPriority.Main;
        public float Need => Enemy - Own + (Guarded ? 0.5f : 0f) + (Keeps ? OrderedNeed : Plan.Priority == WarPriority.Economy ? -OrderedNeed : 0f);
    }

    private readonly Dictionary<int, GroupRecord> records = new Dictionary<int, GroupRecord>(48);
    private readonly Dictionary<(byte Side, int ZoneId), float> threatUntil = new Dictionary<(byte Side, int ZoneId), float>(32);
    private readonly List<int> goneScratch = new List<int>(8);
    private readonly List<Approach> approaches = new List<Approach>(16);
    private readonly List<Approach> approachPool = new List<Approach>(16);
    private readonly List<BattleGroup> idle = new List<BattleGroup>(16);
    // Of the side under review: groups fit to fight, and how many of them wait in the rear.
    private int fighting, resting;

    // ---- What is known about a group -----------------------------------------------------------------------------

    private GroupRecord RecordOf(BattleGroup g)
    {
        if (!records.TryGetValue(g.Id, out GroupRecord rec))
            // A new group is still being filled, and one out of a save finds its vehicles again; one found in the field is as strong as it ever was.
            records[g.Id] = rec = new GroupRecord { Alive = g.AliveCount, Full = g.PendingSpawns > 0 || g.Restored ? g.MaxCount : g.AliveCount };
        return rec;
    }

    /// <summary>A group that a seated player has raised or given a task is that player's alone.</summary>
    private bool Free(BattleGroup g) => g.IsAutoAdopted || !IsPlayerSeated(g.Side);

    /// <summary>A player's order takes a group out of whatever attack the staff had it in.</summary>
    internal void Release(BattleGroup g) => RecordOf(g).AttackId = 0;

    private static bool CanFight(BattleGroup g) =>
        g.AliveCount > 0 && WarAttackRules.IsCombat(g.Template) && g.Activity != WarGroupActivity.Withdraw;

    /// <summary>A fighting group for the field; a garrison stays in its town for as long as that is ours.</summary>
    private static bool IsFieldGroup(WarModel model, BattleGroup g, byte side) =>
        g.Side == side && g.AliveCount > 0 && WarAttackRules.IsCombat(g.Template) &&
        (g.Mission != WarGroupMission.Garrison || !model.TryGetZone(g.TargetZoneId, out Zone town) || town.Owner != side);

    /// <summary>Notes what the groups have lost and gained since the last tick.</summary>
    private void TrackGroups(WarModel model)
    {
        float now = model.GameTime;
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            GroupRecord rec = RecordOf(g);
            if (g.AliveCount < rec.Alive) rec.LostShare += 1f - (float)g.AliveCount / rec.Alive;
            rec.Full = Math.Max(rec.Full, g.AliveCount);
            bool worn = g.AliveCount > 0 && WarAttackRules.IsWorn(rec.Worn, g.AliveCount, rec.Full);
            if (g.AliveCount > rec.Alive || (worn && !rec.Worn)) rec.GrewAt = now;
            if (worn && now - rec.GrewAt >= NoReplacementsS)
            {
                rec.Full = g.AliveCount;
                worn = false;
            }
            rec.Worn = worn;
            rec.Alive = g.AliveCount;
        }
        if (records.Count <= model.Groups.Count) return;
        goneScratch.Clear();
        foreach (int id in records.Keys)
            if (model.FindGroup(id) == null) goneScratch.Add(id);
        for (int i = 0; i < goneScratch.Count; i++) records.Remove(goneScratch[i]);
    }

    // ---- Orders ----------------------------------------------------------------------------------------------------

    private void Order(WarModel model, BattleGroup g, WarGroupMission mission, int zoneId, int roadId = 0)
    {
        GroupRecord rec = RecordOf(g);
        bool same = g.Mission == mission && g.TargetZoneId == zoneId && g.RoadId == roadId;
        if (same && !float.IsNegativeInfinity(rec.MovedAt)) return;
        rec.MovedAt = model.GameTime;
        if (!same) model.Assign(g, mission, zoneId, roadId);
    }

    /// <summary>Along a way that is theirs to hold: an attack that has begun there is joined from behind, where SendIn finds them.</summary>
    private void Settle(WarModel model, BattleGroup g, Approach way)
    {
        if (way.Busy && !way.Keeps && Distance(g.X, g.Z, way.StartX, way.StartZ) <= WarAttackRules.MaxMarchM &&
            WarOrders.OperationAt(model, g.Side, way.Theirs.Id) is { Phase: WarOffensivePhase.Attack } off) Send(model, g, way, off.Id);
        else Hold(model, g, way);
    }

    /// <summary>To our end of a road, or into the town itself.</summary>
    private void Hold(WarModel model, BattleGroup g, Approach way)
    {
        RecordOf(g).AttackId = 0;
        Order(model, g, WarGroupMission.Objective, way.Ours.Id, way.Road?.Id ?? 0);
    }

    /// <summary>At the town on the other end; where the attack forms up until it is told to go in.</summary>
    private void Send(WarModel model, BattleGroup g, Approach way, int attackId)
    {
        RecordOf(g).AttackId = attackId;
        Order(model, g, WarGroupMission.Objective, way.Theirs.Id, way.Road.Id);
    }

    private void SendToRear(WarModel model, BattleGroup g, WarGroupMission mission, Zone town)
    {
        RecordOf(g).AttackId = 0;
        Order(model, g, mission, town.Id);
    }

    /// <summary>To the nearest town of ours that is safe, by way of the towns between when that is far.</summary>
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

    /// <summary>A reserve that has not reached its town yet gets there before it is sent on.</summary>
    private static bool IsOnTheWay(WarModel model, BattleGroup g) =>
        g.Mission == WarGroupMission.Reserve && model.TryGetZone(g.TargetZoneId, out Zone town) && town.Owner == g.Side &&
        Distance(g.X, g.Z, town.X, town.Z) > AtTownM;

    /// <summary>No enemy near it, and none next door.</summary>
    private static bool IsSafe(WarModel model, Zone town)
    {
        if (model.FindObjective(town.Owner, town.Id) is { Pressed: true }) return false;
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

    // ---- What threatens the towns ------------------------------------------------------------------------------------

    /// <summary>Notes which towns of a side have known enemies near them, or a landing in their streets, wherever they lie.</summary>
    private void WatchTowns(WarModel model, byte side)
    {
        bool changed = false;
        for (int i = 0; i < model.Zones.Count; i++)
        {
            Zone town = model.Zones[i];
            if (town.Owner != side) continue;
            if (town.IsBeingTaken || KnownEnemyNear(side, town.X, town.Z) > 1f) threatUntil[(side, town.Id)] = model.GameTime + CalmAfterS;
            bool pressed = threatUntil.TryGetValue((side, town.Id), out float until) && model.GameTime < until;
            if (pressed == (model.FindObjective(side, town.Id) is { Pressed: true })) continue;
            model.RequireObjective(side, town.Id).Pressed = pressed;
            changed = true;
        }
        if (!changed) return;
        model.RefreshObjectives();
        model.MarkTopologyDirty();
    }

    /// <summary>Looks at every way into the towns of a side: who holds it, and what is known to threaten it.</summary>
    private void SurveyApproaches(WarModel model, byte side)
    {
        approaches.Clear();
        CountGroups(model, side);
        for (int i = 0; i < model.Zones.Count; i++)
        {
            Zone town = model.Zones[i];
            if (town.Owner != side) continue;
            WarObjective objective = model.FindObjective(side, town.Id);
            float atTown = KnownEnemyNear(side, town.X, town.Z);
            int before = approaches.Count;
            for (int l = 0; l < town.LinkIds.Length; l++)
                if (model.LeadsAcross(town.LinkIds[l], side) && model.TryGetLink(town.LinkIds[l], out Link road))
                    AddApproach(model, town, objective, atTown, road);
            if (approaches.Count == before && objective != null && (objective.Pressed || objective.Directive.Intent == WarIntent.Hold))
                AddApproach(model, town, objective, atTown, null);
        }
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            Approach way = IsFieldGroup(model, g, side) ? ApproachOf(g) : null;
            if (way == null) continue;
            way.Groups++;
            way.Own += WarAttackRules.Strength(g);
            way.InContact |= g.Activity is WarGroupActivity.Fight or WarGroupActivity.Withdraw;
        }
        for (int i = 0; i < approaches.Count; i++) approaches[i].Pressed |= approaches[i].InContact && approaches[i].Own < 0.8f * approaches[i].Enemy;
    }

    private void AddApproach(WarModel model, Zone town, WarObjective objective, float atTown, Link road)
    {
        if (approachPool.Count == approaches.Count) approachPool.Add(new Approach());
        Approach way = approachPool[approaches.Count];
        approaches.Add(way);
        (way.Ours, way.Theirs, way.Road, way.Plan) = (town, null, road, objective?.Directive ?? default);
        (way.HoldX, way.HoldZ, way.Enemy) = (town.X, town.Z, atTown);
        (way.Own, way.Groups) = (0f, 0);
        way.Pressed = objective is { Pressed: true };
        way.InContact = way.Busy = false;
        way.Shut = way.Plan.Intent == WarIntent.Withdraw;
        if (road == null || !TryEnds(model, road, town.Owner, out _, out way.Theirs)) return;
        way.Busy = WarOrders.IsUnderWay(model, town.Owner, way.Theirs.Id);
        float holdM = RoadGeometry.HoldM(road.LengthM);
        (way.HoldX, way.HoldZ) = OnRoad(model, road, town, holdM);
        (way.StartX, way.StartZ) = OnRoad(model, road, town, RoadGeometry.FormUpM(road.LengthM));
        (float x, float z) = OnRoad(model, road, town, MathF.Min(holdM + LookoutM, 0.5f * road.LengthM));
        way.Enemy = MathF.Max(way.Enemy, KnownEnemyNear(town.Owner, x, z));
    }

    private static (float X, float Z) OnRoad(WarModel model, Link road, Zone from, float metres)
    {
        model.TryGetZone(road.ZoneA, out Zone a);
        model.TryGetZone(road.ZoneB, out Zone b);
        return RoadGeometry.At(road, a, b, a == from, metres);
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

    /// <summary>The way that a group holds or attacks along, of those under review.</summary>
    private Approach ApproachOf(BattleGroup g)
    {
        if (g.Mission != WarGroupMission.Objective) return null;
        for (int i = 0; i < approaches.Count; i++)
            if (approaches[i].Road != null ? approaches[i].Road.Id == g.RoadId : approaches[i].Ours.Id == g.TargetZoneId) return approaches[i];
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

    private static float Distance(float ax, float az, float bx, float bz) =>
        MathF.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));

    /// <summary>Notes for the whole side, in whole points, what stands against what at every town it holds or may take.</summary>
    private void NotePowers(WarModel model, byte side)
    {
        bool changed = false;
        for (int i = 0; i < model.Objectives.Count; i++)
        {
            WarObjective o = model.Objectives[i];
            if (o.Side != side || !model.TryGetZone(o.ZoneId, out Zone town)) continue;
            float own = 0f, enemy = 0f;
            for (int k = 0; k < model.Groups.Count; k++)
            {
                BattleGroup g = model.Groups[k];
                if (g.Side == side && g.TargetZoneId == town.Id && g.AliveCount > 0 && g.Mission != WarGroupMission.Reserve) own += WarAttackRules.Strength(g);
            }
            if (town.Owner != side)
            {
                float seen = KnownEnemyPower != null ? KnownEnemyPower(side, town.X, town.Z, TownM) : float.NaN;
                enemy = float.IsNaN(seen) ? WarAttackRules.DefendersOf(town) : seen;
            }
            else
            {
                enemy = KnownEnemyNear(side, town.X, town.Z);
                for (int k = 0; k < approaches.Count; k++)
                    if (approaches[k].Ours == town) enemy = MathF.Max(enemy, approaches[k].Enemy);
            }
            (own, enemy) = (MathF.Round(own), MathF.Round(enemy));
            if (own == o.OwnPower && enemy == o.EnemyPower) continue;
            (o.OwnPower, o.EnemyPower) = (own, enemy);
            changed = true;
        }
        if (changed) model.MarkCountersDirty();
    }

    // ---- Care --------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Every few seconds, also under a player in the seat: worn groups go to the rear, everyone else holds a town or waits
    /// in reserve. A group with a place keeps it; reserves go where the enemy is strongest, and no order is longer than
    /// one march. Groups that the player has given a task are left alone.
    /// </summary>
    private void LookAfterGroups(WarModel model, byte side, SidePlannerState st)
    {
        if (model.GameTime < st.NextCareAt) return;
        st.NextCareAt = model.GameTime + CareEveryS;
        WatchTowns(model, side);
        SurveyApproaches(model, side);
        NotePowers(model, side);

        idle.Clear();
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (g.Side == side && g.AliveCount > 0 && !Free(g)) Guide(model, g, ApproachOf(g));
            if (!IsFieldGroup(model, g, side) || !Free(g)) continue;
            GroupRecord rec = RecordOf(g);
            Approach way = ApproachOf(g);
            if (rec.Worn)
            {
                Leave(way, g);
                Rest(model, g);
            }
            else if (g.Mission == WarGroupMission.Reserve)
            {
                if (!operations.ContainsKey(rec.LeftAttack)) idle.Add(g);
            }
            else if (IsInAttack(model, g))
            {
                // Part of it until it is over, wherever that takes it.
            }
            else if (way != null && !way.Shut && !float.IsNegativeInfinity(rec.MovedAt) &&
                Distance(g.X, g.Z, way.HoldX, way.HoldZ) <= WarAttackRules.MaxMarchM)
            {
                Settle(model, g, way);
            }
            else
            {
                Leave(way, g);
                if (float.IsNegativeInfinity(rec.MovedAt) || !TakeRoad(model, g)) idle.Add(g);
            }
        }

        int quota = WarAttackRules.ReserveOf(fighting);
        PostIdle(model, quota, st.GoalZoneId);
        for (int i = 0; i < idle.Count; i++) Rest(model, idle[i]);
        Spread(model, side, quota, st.GoalZoneId);
        MoveSupport(model, side);
    }

    /// <summary>The player named the town; the staff only finds the road there, and calls the group back from an attack that is off.</summary>
    private void Guide(WarModel model, BattleGroup g, Approach way)
    {
        if (g.Mission != WarGroupMission.Objective || !model.TryGetZone(g.TargetZoneId, out Zone town)) return;
        if (town.Owner == g.Side)
        {
            if (way == null && WarAttackRules.IsCombat(g.Template) && !IsInAttack(model, g)) TakeRoad(model, g);
        }
        else if (WarOrders.OperationAt(model, g.Side, town.Id) == null && !IsOnOrder(model, g.Side, town.Id)) FallBack(model, g);
        else if (way == null && WayInto(g, town, out _) is { } into) Send(model, g, into, RecordOf(g).AttackId);
    }

    /// <summary>Whether an attack that the player has ordered would begin with this town.</summary>
    private static bool IsOnOrder(WarModel model, byte side, int zoneId)
    {
        for (int i = 0; i < model.Objectives.Count; i++)
        {
            WarObjective o = model.Objectives[i];
            if (o.Side == side && o.Directive.Intent == WarIntent.Secure &&
                Array.IndexOf(WarOrders.BuildPathToZone(model, side, o.ZoneId, o.Directive.AirAssault), zoneId) == 0) return true;
        }
        return false;
    }

    private static void Leave(Approach way, BattleGroup g)
    {
        if (way == null) return;
        way.Groups--;
        way.Own -= WarAttackRules.Strength(g);
    }

    /// <summary>Gives a group in a town of ours the way in there that needs it most.</summary>
    private bool TakeRoad(WarModel model, BattleGroup g)
    {
        Approach best = null;
        for (int i = 0; i < approaches.Count; i++)
        {
            Approach way = approaches[i];
            if (way.Ours.Id == g.TargetZoneId && !(way.Shut && Free(g)) && (best == null || way.Need > best.Need)) best = way;
        }
        if (best == null || Distance(g.X, g.Z, best.HoldX, best.HoldZ) > WarAttackRules.MaxMarchM) return false;
        best.Groups++;
        best.Own += WarAttackRules.Strength(g);
        Hold(model, g, best);
        return true;
    }

    /// <summary>The groups on the ways into a town, without those that Gather has lent out.</summary>
    private int HoldersOf(Zone town)
    {
        int groups = 0;
        for (int i = 0; i < approaches.Count; i++)
            if (approaches[i].Ours == town) groups += approaches[i].Groups - approaches[i].LentGroups;
        return groups;
    }

    /// <summary>A way the enemy could walk in by: they are there, or it leads from their town, or we were told to hold, and nobody does.</summary>
    private bool IsOpen(Approach way) => way.Groups == 0 && (way.Enemy > 1f ||
        ((way.Guarded || way.Plan.Intent == WarIntent.Hold) && HoldersOf(way.Ours) == 0));

    /// <summary>Towns under attack come first, then open ones; what is left beyond the reserve goes where the next town is to be taken.</summary>
    private void PostIdle(WarModel model, int quota, int goalZoneId)
    {
        while (idle.Count > 0)
        {
            Approach best = null;
            int rank = 0;
            for (int i = 0; i < approaches.Count; i++)
            {
                Approach way = approaches[i];
                int urgency = way.Shut ? 0 : way.Pressed && way.Need > 0f ? 5 : IsOpen(way) ? 4
                    : idle.Count <= quota ? 0 : way.Busy || (way.Theirs != null && way.Theirs.Id == goalZoneId) ? 3
                    : !way.Guarded ? 0 : way.Groups == 0 ? 2 : 1;
                if (urgency == 0 || urgency < rank || (urgency == rank && way.Need <= best.Need)) continue;
                best = way;
                rank = urgency;
            }
            if (best == null) return;
            BattleGroup nearest = null;
            float nearestM = float.PositiveInfinity;
            for (int i = 0; i < idle.Count; i++)
            {
                BattleGroup g = idle[i];
                float metres = Distance(g.X, g.Z, best.HoldX, best.HoldZ);
                if (metres > nearestM || (metres == nearestM && g.Id > nearest.Id) || !CanGetTo(model, g, best)) continue;
                nearest = g;
                nearestM = metres;
            }
            if (nearest == null)
            {
                best.Shut = true;
                continue;
            }
            idle.Remove(nearest);
            Post(model, nearest, best);
        }
    }

    /// <summary>An open town, then a thin reserve, gets a group from a quiet road that has several.</summary>
    private void Spread(WarModel model, byte side, int quota, int goalZoneId)
    {
        while (true)
        {
            Approach empty = null;
            for (int i = 0; i < approaches.Count; i++)
                if (!approaches[i].Shut && IsOpen(approaches[i]) && (empty == null || approaches[i].Need > empty.Need)) empty = approaches[i];
            if (empty == null && idle.Count >= quota) return;

            BattleGroup best = null;
            float bestScore = float.PositiveInfinity;
            for (int i = 0; i < model.Groups.Count; i++)
            {
                BattleGroup g = model.Groups[i];
                if (g.Side != side || !CanFight(g) || !Free(g) || g.Activity != WarGroupActivity.Hold || g.ToGoM > WarAttackRules.InPlaceM) continue;
                Approach from = ApproachOf(g);
                if (from == null || from.Busy || from.Pressed || from.Keeps || from.Theirs?.Id == goalZoneId || from.Groups < (from.Guarded ? 2 : 1) ||
                    model.GameTime - RecordOf(g).MovedAt < StayS || (empty != null && !CanGetTo(model, g, empty))) continue;
                float score = empty != null ? Distance(g.X, g.Z, empty.HoldX, empty.HoldZ) : from.Need;
                if (score > bestScore || (score == bestScore && g.Id > best.Id)) continue;
                best = g;
                bestScore = score;
            }
            if (best != null)
            {
                Leave(ApproachOf(best), best);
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

    private static bool CanGetTo(WarModel model, BattleGroup g, Approach way) =>
        Distance(g.X, g.Z, way.HoldX, way.HoldZ) <= WarAttackRules.MaxMarchM || IsOnTheWay(model, g) ||
        StopTowards(model, g, way.HoldX, way.HoldZ) != null;

    /// <summary>Sends a group to a way in, or to the next town towards it when that is too far for one order.</summary>
    private void Post(WarModel model, BattleGroup g, Approach way)
    {
        way.Groups++;
        way.Own += WarAttackRules.Strength(g);
        if (Distance(g.X, g.Z, way.HoldX, way.HoldZ) <= WarAttackRules.MaxMarchM) Settle(model, g, way);
        else if (!IsOnTheWay(model, g))
            SendToRear(model, g, WarGroupMission.Reserve, StopTowards(model, g, way.HoldX, way.HoldZ));
    }

    /// <summary>
    /// Artillery, air defence and trucks go along with the attack that is under way. Without one only newcomers get
    /// a place, where the need is greatest. Air defence that found its post in the mission stays there.
    /// </summary>
    private void MoveSupport(WarModel model, byte side)
    {
        Approach main = null;
        for (int i = 0; i < approaches.Count; i++)
        {
            Approach way = approaches[i];
            if (!way.Shut && (main == null || (way.Busy == main.Busy ? way.Need > main.Need : way.Busy))) main = way;
        }
        if (main == null) return;
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (g.Side != side || g.AliveCount <= 0 || WarAttackRules.IsCombat(g.Template) || !Free(g)) continue;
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
                Hold(model, g, main);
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
        for (int i = 0; i < approaches.Count; i++)
            if (approaches[i].Busy && approaches[i].Ours.Id == g.TargetZoneId) return true;
        return false;
    }

    /// <summary>The player has left the seat: only the attacks that were ordered still stand, and every group is the staff's again.</summary>
    private void TakeOver(WarModel model, byte side)
    {
        for (int i = 0; i < model.Objectives.Count; i++)
        {
            WarObjective o = model.Objectives[i];
            if (o.Side != side || o.Directive.Intent == WarIntent.Secure) continue;
            o.Directive = default;
            o.Aggressiveness = WarAggressiveness.Balanced;
        }
        model.RefreshObjectives();
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (g.Side != side) continue;
            // Only a player's order sets a stance, and a stance order alone leaves a staff group the staff's.
            g.Stance = WarGroupStance.Balanced;
            if (g.IsAutoAdopted) continue;
            g.IsAutoAdopted = true;
            // The staff never calls a garrison out of a town of ours: from the reserve it can.
            if (g.Mission == WarGroupMission.Garrison && WarAttackRules.IsCombat(g.Template)) Order(model, g, WarGroupMission.Reserve, g.TargetZoneId);
        }
    }
}
