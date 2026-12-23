using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain.War;
using BoscaliSummer.Features.Theater.Runtime.TheaterOps;

namespace BoscaliSummer.Features.Theater.Runtime.War;

/// <summary>
/// Battle group steering. About once a second, and only a few groups per frame, a group reads its order, sizes up
/// the enemy, picks a drill (<see cref="GroupTactics"/>) and gives every vehicle a place. Only the leader drives a
/// road route; the others follow it through <see cref="GroundColumn"/>.
/// </summary>
internal sealed partial class WarRegimentSteerer
{
    private const float PassSeconds = 1.2f;
    private const float OrderMovedM = 120f;
    private const float ArriveM = 40f;
    private const float ArriveStoppedM = 150f;
    private const float SettleM = 30f;
    private const float StuckS = 20f;
    private const int MaxStalls = 3;
    private const float StallClearedM = 300f;
    private const float RetryS = 90f;
    private const float StuckLeaderS = 300f;

    private const int LanesAbreast = 5;
    private const float LaneWidthM = 500f;
    private const float EchelonM = 1000f;
    private const float BatterySpacingM = 700f;
    private const float AssemblyM = 3000f;
    private const float StormM = 550f;
    private const float StormWaitS = 45f;
    private const float FallbackBehindM = 1500f;

    private const float FriendsM = 3500f;
    private const float RefugeM = 1200f;
    private const float RejoinM = 450f;
    private const float GatherShare = 0.4f;
    private const float GatherS = 60f;
    private const float GatherWithinM = 1500f;
    private const float CloseEnoughM = 400f;
    private const float PostWithinM = 1500f;
    private const float ScatterS = 40f;
    private const float ScatterEveryS = 180f;
    private const float ScatterM = 45f;
    private const float OnBridgeM = 12f;
    private const float NearBridgeM = 300f; // room for the ends of a line to close up on the road
    private const float BridgeClearM = 550f; // the tail of a full column is over it

    private struct GroupOrder
    {
        /// <summary>Ordered place, before anyone has looked at the ground there.</summary>
        public float X, Z;
        public float FaceX, FaceZ;
        /// <summary>Groups with the same place stand side by side in lanes, five abreast.</summary>
        public int Lane;
        public float LaneM;
        /// <summary>Stand and rest on arrival.</summary>
        public bool Hold;
        public bool Attacking;
        /// <summary>Spread along this share of a drawn line.</summary>
        public Front Line;
        public float From01, To01;
        /// <summary>Spread round a town at this distance.</summary>
        public float RingM;
    }

    private sealed class Member
    {
        public int Id;
        public GroundVehicle Vehicle;
        public VehicleClass Class;
        public RearmVehicleAI Rearm;
        public GroupRow Row;
        public int Rank = -1;
        public GroundFollow Follow;
        public float PlaceA, PlaceB;
        public bool Settled;
        public float SettledX, SettledZ;
        public float StuckSince;
        /// <summary>It led the group and could not get on: another leads until then.</summary>
        public float NoLeadUntil;
        public float X, Z;
        public float Distance;
        public bool Seen;
        public bool Possessed;
        /// <summary>It held a position when the group got it, as base defences do.</summary>
        public bool Posted;
        public float PostX, PostZ;
    }

    private sealed class GroupState
    {
        public readonly GroundColumn Column = new GroundColumn();
        /// <summary>Leader first, then in the order they drive.</summary>
        public readonly List<Member> Members = new List<Member>(WarRules.MaxVehiclesPerGroup);
        public GroupOrder Order;
        public bool HasOrder;
        public float DestX, DestY, DestZ;
        public bool Arrived;
        public float ArrivedAt;
        public int Stalls;
        public float StallX, StallZ;
        /// <summary>No way through: try again then.</summary>
        public float RetryAt;
        public float ActivitySince;
        /// <summary>Vehicles the group last went forward with.</summary>
        public int Committed;
        public float TurnedAt;
        public float GatherSince;
        public float ScatteredAt = float.NegativeInfinity;
        public bool Bridge;
        public int Ordinal = -1;
        public long OrdinalKey;
        public int StormZoneId;
        public bool CloseIn;
        public int RoadZoneId, RoadId, Roads;
        public bool Standing;
        public float StandX, StandZ;
        public long FireKey;
        public float FireX, FireZ;
    }

    private readonly struct VehicleClass
    {
        public readonly ForceRole Role;
        public readonly bool Sensor;

        public VehicleClass(ForceRole role, bool sensor)
        {
            Role = role;
            Sensor = sensor;
        }

        public bool Fights => Role is ForceRole.Mbt or ForceRole.Ifv or ForceRole.Apc or ForceRole.AntiTank;
    }

    private enum Footing : byte { Unknown, Firm, Bad }

    private static readonly IComparer<Member> NearestFirst =
        Comparer<Member>.Create((a, b) => a.Distance.CompareTo(b.Distance));
    private static readonly Predicate<Member> Gone = m => !m.Seen;

    private readonly List<BattleGroup> passGroups = new List<BattleGroup>(64);
    private readonly Dictionary<int, GroupState> groupStates = new Dictionary<int, GroupState>(64);
    private readonly Dictionary<string, VehicleClass> classByKey = new Dictionary<string, VehicleClass>(64);
    private readonly HashSet<(long Key, int Ordinal)> takenOrdinals = new HashSet<(long Key, int Ordinal)>();
    private readonly List<Link> roadScratch = new List<Link>(8);
    private WarModel passModel;
    private int passIndex;
    private bool passChanged;

    /// <summary>Starts a new round over all groups; <see cref="Update"/> works through it a few groups per frame.</summary>
    internal void SyncGroups(WarModel model)
    {
        if (model == null || !model.HasGraph) return;
        if (!SteeringEnabled)
        {
            if (slots.Count > 0 || groupStates.Count > 0 || GroundControlBridge.HasAnyControl)
                ResetForScene();
            return;
        }

        if (passModel != null) return; // still at it

        passModel = model;
        passIndex = 0;
        passChanged = false;
        passGroups.Clear();
        IReadOnlyList<BattleGroup> groups = model.Groups;
        for (int i = 0; i < groups.Count; i++)
            if (groups[i]?.UnitIds != null && groups[i].UnitIds.Length > 0)
                passGroups.Add(groups[i]);

        RebuildFrontAndOffensiveMaps(model);
        frontMaxSlot.Clear();
        for (int i = 0; i < passGroups.Count; i++)
        {
            BattleGroup g = passGroups[i];
            if (g.FrontId <= 0 || !(g.Mission is WarGroupMission.Frontline or WarGroupMission.Fallback)) continue;
            if (g.FrontSlotIndex < 0)
                g.FrontSlotIndex = model.AssignStickyFrontSlot(g.FrontId, g.Side, g.Id);
            if (!frontMaxSlot.TryGetValue(g.FrontId, out int maxSlot) || g.FrontSlotIndex > maxSlot)
                frontMaxSlot[g.FrontId] = g.FrontSlotIndex;
        }
        AssignOrdinals();

        activeBridgeIds.Clear();
        clusteredUnitIdsScratch.Clear();
        seenGroupIds.Clear();
        seenDispatchUnits.Clear();
        seenIds.Clear();
        if (passGroups.Count == 0) EndPass();
    }

    private void SteerGroups(int count)
    {
        long started = Stopwatch.GetTimestamp();
        float now = Time.timeSinceLevelLoad;
        long budget = Stopwatch.Frequency / 1000; // 1 ms; after a hitch the count alone would steer everyone at once
        for (; count > 0 && passIndex < passGroups.Count && Stopwatch.GetTimestamp() - started < budget; count--)
            SteerGroup(passGroups[passIndex++], now);
        if (passIndex >= passGroups.Count) EndPass();

        float ms = (float)((Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency);
        if (ms > MaxSteerTickMs) MaxSteerTickMs = ms;
    }

    private void EndPass()
    {
        if (passChanged) passModel.MarkCountersDirty();
        passModel = null;
        passGroups.Clear();
        GroundControlBridge.PruneMissing(activeBridgeIds);
        GroundControlBridge.SetClusteredGroundUnitIds(clusteredUnitIdsScratch);
        PruneStaleRuntimeEntries();
    }

    /// <summary>Groups that share a town or a battery area each keep their own number there; newcomers fill the gaps.</summary>
    private void AssignOrdinals()
    {
        takenOrdinals.Clear();
        for (int round = 0; round < 2; round++)
        {
            for (int i = 0; i < passGroups.Count; i++)
            {
                BattleGroup g = passGroups[i];
                GroupState st = StateOf(g.Id);
                long key = ((long)g.Side << 40) | ((long)g.Mission << 32) |
                    (uint)(g.Mission is WarGroupMission.Garrison or WarGroupMission.Reserve ? g.TargetZoneId : g.FrontId);
                if (g.Template == WarGroupTemplate.FireSupport) key |= 1L << 48;
                if (round == 0)
                {
                    if (st.OrdinalKey != key || st.Ordinal < 0 || !takenOrdinals.Add((key, st.Ordinal))) st.Ordinal = -1;
                }
                else if (st.Ordinal < 0)
                {
                    st.OrdinalKey = key;
                    st.Ordinal = 0;
                    while (!takenOrdinals.Add((key, st.Ordinal))) st.Ordinal++;
                }
            }
        }
    }

    private void SteerGroup(BattleGroup group, float now)
    {
        WarModel model = passModel;
        if (!model.TryGetGroup(group.Id, out BattleGroup current) || !ReferenceEquals(current, group)) return;
        seenGroupIds.Add(group.Id);
        GroupState st = StateOf(group.Id);
        List<Member> members = st.Members;
        int added = CollectMembers(group, members);
        int alive = members.Count;
        if (alive == 0)
        {
            group.Power = 0f;
            if (group.AliveCount == 0) return;
            group.AliveCount = 0;
            passChanged = true;
            return;
        }

        float centerX = 0f, centerZ = 0f, power = 0f, slowest = float.PositiveInfinity;
        int together = 0;
        for (int i = 0; i < alive; i++)
        {
            Member m = members[i];
            power += ForceRoles.GroundWeight(m.Class.Role);
            slowest = MathF.Min(slowest, m.Vehicle.GetTopSpeed());
            if (m.Follow == GroundFollow.Route) continue;
            centerX += m.X;
            centerZ += m.Z;
            together++;
        }
        centerX /= Math.Max(1, together);
        centerZ /= Math.Max(1, together);

        Member leader = ChooseLeader(group, members, centerX, centerZ, now);
        if (leader == null) return; // players drive all of them
        if (together == 0)
        {
            centerX = leader.X;
            centerZ = leader.Z;
        }
        group.LeaderUnitId = leader.Id;
        FormOrder(st, leader, added);
        st.Column.SetLeader(leader.Vehicle);

        Front front = group.FrontId > 0 && frontLookup.TryGetValue(group.FrontId, out Front foundFront) &&
            foundFront.Side == group.Side ? foundFront : null;
        Offensive offensive = front != null && offensiveByFront.TryGetValue(OffensiveKey(group.Side, front.Id), out Offensive found)
            ? found : null;

        // What is the enemy doing?
        FactionHQ hq = spine != null ? spine.FindHqForSide(group.Side) : null;
        float enemyX = 0f, enemyZ = 0f, enemyPower = 0f;
        bool contact = hq != null && ThreatPictureService.Active != null && ThreatPictureService.Active.TryGetNearestThreat(
            hq.GetInstanceID(), leader.X, leader.Z, GroupTactics.AlertExitM, out enemyX, out enemyZ, out enemyPower);
        bool hasRefuge = TryRefuge(model, group, front, centerX, centerZ, out GroupOrder pullBack);
        float inDrill = now - st.ActivitySince;
        if (st.Committed == 0 || (group.Activity == WarGroupActivity.Hold && inDrill > GroupTactics.RefitMinS))
            st.Committed = alive;
        else if (group.Activity != WarGroupActivity.Withdraw)
            st.Committed = Math.Max(st.Committed, alive);
        group.Power = power;
        group.EnemyPower = enemyPower;
        var situation = new GroupSituation
        {
            OwnPower = power + FriendsNearby(group, leader),
            EnemyPower = enemyPower,
            EnemyMeters = contact ? Distance(leader.X, leader.Z, enemyX, enemyZ) : float.PositiveInfinity,
            Alive01 = (float)alive / st.Committed,
            Moving = !st.Arrived,
            Attacking = st.Order.Attacking,
            MayWithdraw = hasRefuge && group.Mission is WarGroupMission.Frontline or WarGroupMission.Reserve,
            Stance = group.Stance,
        };
        WarGroupActivity activity = GroupTactics.Next(group.Activity, inDrill, in situation);
        if (activity != group.Activity)
        {
            if (group.Activity == WarGroupActivity.Withdraw) st.Committed = alive;
            group.Activity = activity;
            st.ActivitySince = now;
            inDrill = 0f;
            passChanged = true;
        }

        // Where to?
        if (st.RetryAt > 0f && now >= st.RetryAt) st.HasOrder = false;
        TakeOrder(st, leader, activity == WarGroupActivity.Withdraw
            ? pullBack
            : ResolveOrder(model, group, st, front, offensive, leader, centerX, centerZ, now));
        float toGo = st.HasOrder ? Distance(leader.X, leader.Z, st.DestX, st.DestZ) : 0f;
        if (st.Arrived)
        {
            if (toGo > ArriveStoppedM + 60f) st.Arrived = false;
        }
        else if (st.HasOrder && (toGo < ArriveM ||
            (toGo < ArriveStoppedM && leader.Vehicle.speed < 1f && !HasRoute(leader.Vehicle))))
        {
            st.Arrived = true;
            st.ArrivedAt = now;
        }

        // How to move? In a column near a bridge, and without a stop on it.
        float toBridge = MetresToBridge(leader.X, leader.Z);
        bool onBridge = toBridge < OnBridgeM;
        if (toBridge < NearBridgeM) st.Bridge = true;
        else if (toBridge > BridgeClearM) st.Bridge = false;

        // Before a long road, wait for those who are close by. The others catch up.
        int coming = 0;
        for (int i = 0; i < alive; i++)
            if (members[i].Follow == GroundFollow.Route && !PlayerOwned(members[i].Vehicle) &&
                Distance(members[i].X, members[i].Z, leader.X, leader.Z) < GatherWithinM)
                coming++;
        if (coming <= GatherShare * alive) st.GatherSince = 0f;
        else if (st.GatherSince == 0f) st.GatherSince = now;
        bool gathering = st.GatherSince > 0f && now - st.GatherSince < GatherS && toGo > GatherWithinM &&
            activity == WarGroupActivity.March;
        // Hit on the road without a known enemy near: aircraft or artillery. Get off the road.
        if (activity == WarGroupActivity.March && now - st.Column.HitAt < 3f && now - st.ScatteredAt > ScatterEveryS)
            st.ScatteredAt = now;
        bool scatter = activity == WarGroupActivity.March && !st.Arrived && !st.Bridge && now - st.ScatteredAt < ScatterS;
        bool halted = !st.Arrived && !onBridge &&
            (gathering || scatter || GroupTactics.HoldsGround(activity, inDrill, in situation));
        bool deployed = !st.Arrived && !st.Bridge && GroupTactics.IsDeployed(activity);

        GroundColumn column = st.Column;
        column.Halted = halted;
        column.Bounding = deployed && !halted && activity == WarGroupActivity.Fight;
        if (contact) FaceEnemy(st, leader, enemyX, enemyZ, now);

        float damageWeight = ComputeGroupCombatWeight(model, group, front);
        bool settled = st.Arrived && st.Order.Hold;
        DriveLeader(group, st, leader, halted, now);

        float lag = 0f;
        int marching = 0;
        for (int i = 0; i < alive; i++)
        {
            Member m = members[i];
            if (m.Possessed) continue;
            if (m.Rearm != null) NeutralizeRearmAiHijack(m.Rearm);
            bool isLeader = ReferenceEquals(m, leader);
            var place = new WarPoint(st.DestX, st.DestZ);
            if (!isLeader)
            {
                PlaceFollower(group, st, m, leader, deployed, scatter, now, out place, out float behind);
                if (m.Follow == GroundFollow.Column && !PlayerOwned(m.Vehicle))
                {
                    lag += GroupMarch.Lag(behind);
                    marching++;
                }
            }
            Publish(group, st, m, isLeader, place, damageWeight, toGo);
        }

        float pace = 0.9f * slowest;
        float drillKmh = GroupTactics.PaceKmh(activity);
        if (drillKmh > 0f) pace = MathF.Min(pace, drillKmh);
        column.PaceKmh = GroupMarch.WaitForTail(pace, marching > 0 ? lag / marching : 0f);

        // Report.
        float faceX = st.Arrived ? st.Order.FaceX : deployed ? column.HeadingX : leader.Vehicle.transform.forward.x;
        float faceZ = st.Arrived ? st.Order.FaceZ : deployed ? column.HeadingZ : leader.Vehicle.transform.forward.z;
        float heading = MathF.Atan2(faceX, faceZ) * (180f / MathF.PI);
        passChanged |= MathF.Abs(group.X - centerX) > 20f || MathF.Abs(group.Z - centerZ) > 20f ||
            group.AliveCount != alive || group.IsSettledHold != settled;
        group.X = centerX;
        group.Z = centerZ;
        group.HeadingDeg = heading < 0f ? heading + 360f : heading;
        group.AliveCount = alive;
        group.IsSettledHold = settled;
        group.DestX = st.DestX;
        group.DestZ = st.DestZ;
        group.ToGoM = st.Arrived ? 0f : toGo;
    }

    /// <summary>Brings the member list up to date and returns how many joined; they are at the end of the list.</summary>
    private int CollectMembers(BattleGroup group, List<Member> members)
    {
        for (int i = 0; i < members.Count; i++) members[i].Seen = false;
        int known = members.Count;
        int[] ids = group.UnitIds;
        for (int i = 0; i < ids.Length; i++)
        {
            if (!UnitRegistry.TryGetUnit(new PersistentID { Id = (uint)ids[i] }, out Unit unit) ||
                !(unit is GroundVehicle gv) || gv == null || gv.disabled || !gv.IsServer || gv.IsSlung() || gv.UnitCommand == null)
                continue;
            GlobalPosition at = gv.GlobalPosition();
            if (!float.IsFinite(at.x) || !float.IsFinite(at.z)) continue;

            Member m = null;
            for (int k = 0; k < known && m == null; k++)
                if (members[k].Id == ids[i]) m = members[k];
            if (m == null)
            {
                VehicleClass type = ClassOf(gv);
                m = new Member
                {
                    Id = ids[i],
                    Class = type,
                    Rearm = type.Role == ForceRole.Truck ? gv.GetComponentInChildren<RearmVehicleAI>(true) : null,
                    Posted = gv.GetHoldPosition(),
                    PostX = at.x,
                    PostZ = at.z,
                };
                members.Add(m);
            }
            m.Vehicle = gv;
            m.X = at.x;
            m.Z = at.z;
            m.Seen = true;
            m.Possessed = UnitControlState.IsUnitPossessed(gv.persistentID);
            if (!m.Possessed) clusteredUnitIdsScratch.Add(ids[i]);
        }

        int added = members.Count - known;
        members.RemoveAll(Gone);
        return Math.Min(added, members.Count);
    }

    private VehicleClass ClassOf(GroundVehicle gv)
    {
        string key = gv.definition != null && gv.definition.jsonKey != null ? gv.definition.jsonKey : string.Empty;
        if (classByKey.TryGetValue(key, out VehicleClass known)) return known;

        ForceRole role = gv.definition == null ? ForceRole.Other : ForceRoles.Classify(
            gv.definition.code, false, gv.definition.roleIdentity.antiSurface, gv.definition.roleIdentity.antiAir);
        if (WarBrigadeCatalog.IsSupportVehicleKey(key) || gv.GetComponentInChildren<RearmVehicleAI>(true) != null)
            role = ForceRole.Truck;
        known = new VehicleClass(role, WarBrigadeCatalog.IsSensorVehicleKey(key));
        classByKey[key] = known;
        return known;
    }

    /// <summary>
    /// Only a vehicle that is with the group leads it, not a replacement at the other end of the map. The leader stays
    /// until it dies or a better one is there. Then the next suitable vehicle in the column takes over; a new group
    /// starts from the one in its middle. A vehicle a player has moved gets no route from the war, so it leads only
    /// when there is no other.
    /// </summary>
    private static Member ChooseLeader(
        BattleGroup group, List<Member> members, float centerX, float centerZ, float now)
    {
        for (int i = 0; i < members.Count; i++)
            if (members[i].Id == group.LeaderUnitId && !PlayerOwned(members[i].Vehicle))
                (centerX, centerZ) = (members[i].X, members[i].Z);

        Member pick = null;
        float best = float.NegativeInfinity;
        for (int i = 0; i < members.Count; i++)
        {
            Member m = members[i];
            if (m.Possessed) continue;
            float away = Distance(m.X, m.Z, centerX, centerZ);
            float value = (away < GroupMarch.JoinM ? 10000f : 0f) + 1000f * LeaderScore(m.Class, group.Template) +
                (m.Id == group.LeaderUnitId ? 500f : group.LeaderUnitId > 0 ? -i : -0.01f * away) -
                (PlayerOwned(m.Vehicle) ? 100000f : 0f) - (now < m.NoLeadUntil ? 5000f : 0f);
            if (value <= best) continue;
            pick = m;
            best = value;
        }
        return pick;
    }

    private static int LeaderScore(in VehicleClass type, WarGroupTemplate template)
    {
        bool wanted = template switch
        {
            WarGroupTemplate.AirDefense => type.Role == ForceRole.AirDefence,
            WarGroupTemplate.FireSupport => type.Role == ForceRole.Artillery,
            WarGroupTemplate.Logistics => type.Role == ForceRole.Truck,
            _ => type.Fights,
        };
        return wanted ? 3 : type.Fights ? 2 : type.Role == ForceRole.Truck ? 0 : 1;
    }

    /// <summary>Leader first, newcomers last and nearest first. A rank stays with its vehicle, so losses leave gaps in a
    /// line instead of sending everyone to a new place.</summary>
    private static void FormOrder(GroupState st, Member leader, int added)
    {
        List<Member> members = st.Members;
        int firstNew = members.Count - added;
        int at = members.IndexOf(leader);
        if (at > 0)
        {
            members.RemoveAt(at);
            members.Insert(0, leader);
            if (at >= firstNew) firstNew++;
        }
        firstNew = Math.Max(1, firstNew);
        if (firstNew < members.Count)
        {
            for (int i = firstNew; i < members.Count; i++)
                members[i].Distance = Distance(members[i].X, members[i].Z, leader.X, leader.Z);
            members.Sort(firstNew, members.Count - firstNew, NearestFirst);
        }
        AssignRanks(members);
    }

    private static void AssignRanks(List<Member> members)
    {
        int fighting = 1, cover = 0, support = 0; // one bit per taken rank; the leader has the first in the front row
        for (int i = 0; i < members.Count; i++)
        {
            Member m = members[i];
            GroupRow row = RowOf(m.Class.Role, members[0].Class.Role);
            if (row != m.Row)
            {
                m.Row = row;
                m.Rank = -1;
            }
            if (i == 0) m.Rank = 0;
            else if (m.Rank >= 0 && !TakeRank(row, m.Rank, ref fighting, ref cover, ref support)) m.Rank = -1;
        }
        for (int i = 1; i < members.Count; i++)
        {
            Member m = members[i];
            if (m.Rank >= 0) continue;
            m.Rank = 0;
            while (!TakeRank(m.Row, m.Rank, ref fighting, ref cover, ref support)) m.Rank++;
        }
    }

    private static bool TakeRank(GroupRow row, int rank, ref int fighting, ref int cover, ref int support)
    {
        ref int taken = ref fighting;
        if (row == GroupRow.Cover) taken = ref cover;
        else if (row == GroupRow.Support) taken = ref support;
        int bit = 1 << (rank & 31);
        if ((taken & bit) != 0) return false;
        taken |= bit;
        return true;
    }

    private static GroupRow RowOf(ForceRole role, ForceRole leaderRole) =>
        role == leaderRole || leaderRole == ForceRole.Truck ? GroupRow.Fighting
        : role == ForceRole.Truck ? GroupRow.Support
        : role is ForceRole.AirDefence or ForceRole.Artillery ? GroupRow.Cover
        : GroupRow.Fighting;

    private float FriendsNearby(BattleGroup group, Member leader)
    {
        float power = 0f;
        for (int i = 0; i < passGroups.Count; i++)
        {
            BattleGroup other = passGroups[i];
            if (other.Side == group.Side && other.Id != group.Id &&
                Distance(other.X, other.Z, leader.X, leader.Z) < FriendsM)
                power += other.Power;
        }
        return power;
    }

    /// <summary>The line turns toward the enemy, but not after every vehicle that moves over there.</summary>
    private static void FaceEnemy(GroupState st, Member leader, float enemyX, float enemyZ, float now)
    {
        ComputeHeading(leader.X, leader.Z, enemyX, enemyZ, out float x, out float z);
        if (now - st.TurnedAt < 10f || x * st.Column.HeadingX + z * st.Column.HeadingZ > 0.9f) return;
        st.Column.HeadingX = x;
        st.Column.HeadingZ = z;
        st.TurnedAt = now;
    }

    /// <summary>Takes over a changed order and finds firm ground for the leader close to the ordered place.</summary>
    private void TakeOrder(GroupState st, Member leader, in GroupOrder order)
    {
        if (st.HasOrder && order.Line?.Id == st.Order.Line?.Id && order.Lane == st.Order.Lane &&
            Distance(order.X, order.Z, st.Order.X, st.Order.Z) <= OrderMovedM)
        {
            st.Order = order with { X = st.Order.X, Z = st.Order.Z, FaceX = st.Order.FaceX, FaceZ = st.Order.FaceZ };
            return;
        }

        int side = GroupTactics.Alternate(order.Lane % LanesAbreast);
        float depth = order.Lane / LanesAbreast * EchelonM;
        float x = order.X, z = order.Z, y = 0f;
        Footing footing = Footing.Bad;
        if (KeepsPost(in order, leader))
        {
            (x, y, z) = (leader.PostX, leader.Vehicle.GlobalPosition().y, leader.PostZ);
            footing = Footing.Firm;
        }
        for (int attempt = 0; attempt < 4 && footing == Footing.Bad; attempt++)
        {
            // In the lane, then closer to the road, then on the road behind the others, then well short of a bridge there.
            float right = attempt >= 2 ? 0f : side * order.LaneM / (attempt + 1);
            float back = depth + (attempt >= 2 ? Math.Abs(side) * 450f + (attempt - 2) * 600f : 0f);
            x = order.X + order.FaceZ * right - order.FaceX * back;
            z = order.Z - order.FaceX * right - order.FaceZ * back;
            footing = CheckGround(x, z, out y);
        }
        if (footing == Footing.Unknown) return; // no rays left in this frame: look again next time
        if (footing == Footing.Bad && leader.Vehicle.pathfinder != null)
        {
            GlobalPosition dry = leader.Vehicle.pathfinder.GetDryPosition(
                leader.Vehicle.GlobalPosition(), new GlobalPosition(order.X, 0f, order.Z));
            (x, y, z) = (dry.x, dry.y, dry.z);
        }

        // A group that leaves its position forms up afresh, so the gaps close.
        if (st.Arrived)
        {
            for (int i = 1; i < st.Members.Count; i++) st.Members[i].Rank = -1;
            AssignRanks(st.Members);
        }
        st.Order = order;
        st.HasOrder = true;
        st.DestX = x;
        st.DestY = y;
        st.DestZ = z;
        st.Arrived = false;
        st.Stalls = 0;
        st.RetryAt = 0f;
    }

    private void DriveLeader(BattleGroup group, GroupState st, Member leader, bool halted, float now)
    {
        GroundVehicle gv = leader.Vehicle;
        int id = gv.GetInstanceID();
        seenIds.Add(id);
        seenDispatchUnits.Add(id);
        VehicleDispatchState state = DispatchStateOf(id);
        state.IsExternalRoute = false;
        leader.Follow = GroundFollow.Slot;
        Settle(leader, st.Arrived && st.Order.Hold, group.Template == WarGroupTemplate.FireSupport);

        EnsureSlot(id, gv);
        if (slots.TryGetValue(id, out SlotState slot))
        {
            slot.DesiredX = slot.FallbackX = st.DestX;
            slot.DesiredZ = slot.FallbackZ = st.DestZ;
            slot.Destination = new GlobalPosition(st.DestX, st.DestY, st.DestZ);
            slot.HasDestination = st.HasOrder;
            slot.NeedsRaycast = false;
        }

        if (!st.HasOrder || st.Arrived || PlayerOwned(gv))
        {
            // Whatever comes next needs a new route.
            state.PendingVehicle = null;
            state.HasIssued = false;
            state.LastProgressAt = now;
            return;
        }

        if (halted || Distance(leader.X, leader.Z, state.LastProgressX, state.LastProgressZ) >= StallProgressMinMoveM)
        {
            state.LastProgressX = leader.X;
            state.LastProgressZ = leader.Z;
            state.LastProgressAt = now;
        }
        // Stalls far apart are not one dead end.
        if (st.Stalls > 0 && Distance(leader.X, leader.Z, st.StallX, st.StallZ) > StallClearedM) st.Stalls = 0;
        if (!halted && IsVehicleSleeping(gv))
            GroundControlBridge.TryWakeUnit(gv.persistentID, clearHoldPosition: true);

        bool stalled = (state.HasIssued || HasRoute(gv)) && now - state.LastProgressAt >= WarRules.LeaderStallTimeoutS &&
            now - state.LastIssuedAt >= WarRules.LeaderStallTimeoutS;
        bool closeEnough = Distance(leader.X, leader.Z, st.DestX, st.DestZ) < CloseEnoughM;
        if (stalled) (st.StallX, st.StallZ) = (leader.X, leader.Z);
        if (stalled && (++st.Stalls >= MaxStalls || closeEnough))
        {
            // There is no way there now. Stand here, and if it is far off, try again later with another leader.
            if (!closeEnough) leader.NoLeadUntil = now + StuckLeaderS;
            st.DestX = leader.X;
            st.DestZ = leader.Z;
            st.RetryAt = closeEnough ? 0f : now + RetryS;
            return;
        }
        if (stalled || !state.HasIssued || Distance(st.DestX, st.DestZ, state.LastIssuedX, state.LastIssuedZ) > 10f)
        {
            if (stalled)
            {
                gv.pathfinder?.ClearDestination(); // or the same target is taken for no change
                state.LastProgressAt = now;
            }
            ScheduleRoute(state, id, gv, new GlobalPosition(st.DestX, st.DestY, st.DestZ));
        }
    }

    private void ScheduleRoute(VehicleDispatchState state, int id, GroundVehicle gv, GlobalPosition to)
    {
        state.PendingVehicle = gv;
        state.PendingDestination = to;
        state.CommandTime = gv.UnitCommand.GetCommandCached().time;
        routes.Schedule(id);
    }

    /// <summary>Chooses how a follower finds its way and where its place is.</summary>
    private void PlaceFollower(
        BattleGroup group, GroupState st, Member m, Member leader, bool deployed, bool scatter, float now,
        out WarPoint place, out float behind)
    {
        ColumnTrail trail = st.Column.Trail;
        st.Column.Refresh(now);
        GroundVehicle gv = m.Vehicle;
        float columnM = ColumnPlace(st.Members, m) * GroupMarch.SpacingM;
        bool onTrail = trail.TryProject(m.X, m.Z, out float along, out float off);
        behind = trail.LeadM - columnM - along;
        place = !st.Arrived ? new WarPoint(leader.X, leader.Z)
            : KeepsPost(in st.Order, m) ? new WarPoint(m.PostX, m.PostZ)
            : OnFirmGround(st, ArrivedPlace(group, st, m), columnM);
        float toPlace = Distance(m.X, m.Z, place.X, place.Z);
        GroundFollow before = m.Follow;

        bool wasFar = before == GroundFollow.Route;
        bool far = toPlace > (wasFar ? RejoinM : GroupMarch.JoinM) &&
            !(onTrail && off <= (wasFar ? 0.5f : 1f) * GroupMarch.JoinM);
        if (far)
        {
            m.Follow = GroundFollow.Route;
            Settle(m, false, false);
            RouteTo(m, place, st.DestY, now);
            return;
        }
        if (wasFar)
        {
            if (gv.pathfinder != null && !gv.pathfinder.IsOnBridge() && !gv.commandedDestination)
                gv.pathfinder.ClearDestination();
            if (dispatchByUnit.TryGetValue(gv.GetInstanceID(), out VehicleDispatchState done)) done.HasIssued = false;
        }

        if (st.Arrived)
        {
            // Stay on the road until abreast of the place, then turn off to it.
            if (onTrail && off < 60f && trail.TryProject(place.X, place.Z, out float leave, out _) && along < leave - 40f)
            {
                m.Follow = GroundFollow.Column;
                m.PlaceA = trail.LeadM - leave;
                behind = 0f;
            }
            else
            {
                m.Follow = GroundFollow.Slot;
            }
        }
        else if (scatter)
        {
            m.Follow = GroundFollow.Slot;
            place = BesideTheRoad(trail, trail.LeadM - columnM, (m.Rank & 1) == 0 ? ScatterM : -ScatterM);
            toPlace = Distance(m.X, m.Z, place.X, place.Z);
        }
        else if (deployed && TryLinePlace(st, leader, m, before == GroundFollow.Line, out place))
        {
            m.Follow = GroundFollow.Line;
            toPlace = Distance(m.X, m.Z, place.X, place.Z);
        }
        else
        {
            m.Follow = GroundFollow.Column;
            m.PlaceA = columnM;
        }

        bool rests = st.Arrived && st.Order.Hold && m.Follow == GroundFollow.Slot;
        if (!rests) m.StuckSince = 0f;
        bool settle = rests && HasSettled(m, place, toPlace, now);
        Settle(m, settle, group.Template == WarGroupTemplate.FireSupport);

        bool leaderMoves = leader.Vehicle.speed > 0.5f;
        bool mustMove = !settle && (m.Follow == GroundFollow.Column
            ? behind > 15f || leaderMoves
            : toPlace > GroupMarch.StayPutM || (leaderMoves && m.Follow == GroundFollow.Line));
        if (mustMove && !PlayerOwned(gv) && IsVehicleSleeping(gv))
            GroundControlBridge.TryWakeUnit(gv.persistentID, clearHoldPosition: true);
    }

    /// <summary>In place, or stuck on the way there. Either way it stays until its place moves.</summary>
    private static bool HasSettled(Member m, WarPoint place, float toPlace, float now)
    {
        if (m.Settled) return Distance(place.X, place.Z, m.SettledX, m.SettledZ) < GroupMarch.StayPutM;

        bool stands = MathF.Abs(m.Vehicle.speed) < StationarySpeedThresholdMps;
        if (!stands) m.StuckSince = 0f;
        else if (m.StuckSince == 0f) m.StuckSince = now;
        if (toPlace > (stands ? GroupMarch.StayPutM : SettleM) && !(stands && now - m.StuckSince > StuckS)) return false;
        m.SettledX = place.X;
        m.SettledZ = place.Z;
        return true;
    }

    private static void Settle(Member m, bool settle, bool guns)
    {
        GroundVehicle gv = m.Vehicle;
        m.Settled = settle;
        if (PlayerOwned(gv) || gv.GetHoldPosition() == settle) return;
        gv.SetHoldPosition(settle);
        if (!settle) GroundControlBridge.WeighAnchor(gv);
        else if (guns) gv.StowTurrets(false);
    }

    /// <summary>A player has told this vehicle where to be.</summary>
    private static bool PlayerOwned(GroundVehicle gv) => gv.commandedDestination || gv.GetHoldOrderedByPlayer();

    /// <summary>A road route of its own for a vehicle too far away to follow the column.</summary>
    private void RouteTo(Member m, WarPoint to, float y, float now)
    {
        GroundVehicle gv = m.Vehicle;
        if (PlayerOwned(gv)) return;
        int id = gv.GetInstanceID();
        seenDispatchUnits.Add(id);
        VehicleDispatchState state = DispatchStateOf(id);
        state.IsExternalRoute = false;
        bool drives = MathF.Abs(gv.speed) > 1f;
        if (state.HasIssued)
        {
            if (now - state.LastIssuedAt < StuckS) return;
            if (drives && Distance(to.X, to.Z, state.LastIssuedX, state.LastIssuedZ) < 400f) return;
        }
        if (!drives) gv.pathfinder?.ClearDestination();
        if (IsVehicleSleeping(gv)) GroundControlBridge.TryWakeUnit(gv.persistentID, clearHoldPosition: true);
        ScheduleRoute(state, id, gv, new GlobalPosition(to.X, y, to.Z));
    }

    /// <summary>How many vehicles drive ahead of this one.</summary>
    private static int ColumnPlace(List<Member> members, Member m)
    {
        float mine = GroupTactics.ColumnOrder(m.Rank, m.Row);
        int ahead = 1; // the leader
        for (int i = 1; i < members.Count; i++)
        {
            float other = GroupTactics.ColumnOrder(members[i].Rank, members[i].Row);
            if (other < mine) ahead++;
        }
        return ahead;
    }

    /// <summary>A garrison leaves its vehicles at the posts they held, also on a pier or a slope where no order would send them.</summary>
    private static bool KeepsPost(in GroupOrder order, Member m) =>
        order.RingM > 0f && m.Posted && Distance(m.PostX, m.PostZ, order.X, order.Z) < PostWithinM;

    private static WarPoint ArrivedPlace(BattleGroup group, GroupState st, Member m)
    {
        ref readonly GroupOrder order = ref st.Order;
        if (order.Line != null)
        {
            WarPoint[] points = order.Line.ControlPoints;
            float length = MathF.Max(1f, PolylineLength(points));
            float step = MathF.Min(100f, (order.To01 - order.From01) * length / Math.Max(1, st.Members.Count)) / length;
            bool front = m.Row == GroupRow.Fighting;
            float at = 0.5f * (order.From01 + order.To01) + GroupTactics.Alternate(front ? m.Rank : m.Rank + 1) * step * (front ? 1f : 3f);
            SamplePolyline(points, Math.Clamp(at, order.From01, order.To01), out float lineX, out float lineZ, out _, out _);
            float tuck = front ? 0f : m.Row == GroupRow.Cover ? 40f : 90f;
            return new WarPoint(lineX - order.FaceX * tuck, lineZ - order.FaceZ * tuck);
        }
        if (order.RingM > 0f)
        {
            // Steps of the golden angle spread any number of vehicles evenly, and losses move nobody.
            int index = m.Row == GroupRow.Fighting ? m.Rank : m.Rank + (m.Row == GroupRow.Cover ? 11 : 17);
            float angle = group.Id * 0.7f + index * 2.39996f;
            float radius = order.RingM * (m.Row == GroupRow.Fighting ? 1f : m.Row == GroupRow.Cover ? 0.75f : 0.55f);
            return new WarPoint(order.X + MathF.Cos(angle) * radius, order.Z + MathF.Sin(angle) * radius);
        }
        (float right, float ahead) = GroupTactics.LinePlace(m.Rank, m.Row, order.Hold);
        return new WarPoint(
            st.DestX + order.FaceZ * right + order.FaceX * ahead,
            st.DestZ - order.FaceX * right + order.FaceZ * ahead);
    }

    private WarPoint OnFirmGround(GroupState st, WarPoint place, float columnM)
    {
        if (CheckGround(place.X, place.Z, out _) != Footing.Bad) return place;
        var half = new WarPoint(0.5f * (place.X + st.DestX), 0.5f * (place.Z + st.DestZ));
        if (CheckGround(half.X, half.Z, out _) != Footing.Bad) return half;
        // The leader has driven here, so a vehicle can stand here.
        return st.Column.Trail.At(st.Column.Trail.LeadM - columnM);
    }

    private WarPoint BesideTheRoad(ColumnTrail trail, float alongM, float right)
    {
        WarPoint at = trail.At(alongM);
        WarPoint next = trail.At(alongM + ColumnTrail.SpacingM);
        ComputeHeading(at.X, at.Z, next.X, next.Z, out float x, out float z);
        for (int attempt = 0; attempt < 2; attempt++, right = -right)
        {
            var beside = new WarPoint(at.X + z * right, at.Z - x * right);
            if (CheckGround(beside.X, beside.Z, out _) != Footing.Bad) return beside;
        }
        return at;
    }

    /// <summary>Place in the line that moves with the leader; false when the ground there or on the way is no good.</summary>
    private bool TryLinePlace(GroupState st, Member leader, Member m, bool inLine, out WarPoint place)
    {
        (float right, float ahead) = GroupTactics.LinePlace(m.Rank, m.Row, holding: false);
        GroundColumn column = st.Column;
        place = new WarPoint(
            leader.X + column.HeadingZ * right + column.HeadingX * ahead,
            leader.Z - column.HeadingX * right + column.HeadingZ * ahead);
        Footing there = CheckGround(place.X, place.Z, out _);
        Footing way = there == Footing.Bad ? there : CheckGround(0.5f * (place.X + m.X), 0.5f * (place.Z + m.Z), out _);
        if (there == Footing.Bad || way == Footing.Bad || (!inLine && (there == Footing.Unknown || way == Footing.Unknown)))
            return false;
        m.PlaceA = right;
        m.PlaceB = ahead;
        return true;
    }

    private void Publish(
        BattleGroup group, GroupState st, Member m, bool isLeader, WarPoint place, float damageWeight, float toGo)
    {
        PersistentID id = m.Vehicle.persistentID;
        if (!id.IsValid) return;
        activeBridgeIds.Add(id);

        GroundLobotomyFlags flags = GroundLobotomyFlags.ManagedByWar | GroundLobotomyFlags.SuppressSidecar |
            (isLeader ? GroundLobotomyFlags.IsGroupLeader : GroundLobotomyFlags.IsGroupFollower);
        if (isLeader || m.Class.Sensor || m.Class.Role == ForceRole.AirDefence) flags |= GroundLobotomyFlags.IsSensorLead;
        if (m.Settled) flags |= GroundLobotomyFlags.SettledHold;
        if (UnitLobotomyRuntime.IsGroundFarLod(m.Vehicle.GlobalPosition())) flags |= GroundLobotomyFlags.FarLod;

        var at = new Vector3(place.X, st.DestY, place.Z);
        var entry = new GroundUnitControlEntry
        {
            GroupId = group.Id,
            GroupStance = group.Stance,
            Flags = flags,
            Column = st.Column,
            Follow = m.Follow,
            PlaceA = m.PlaceA,
            PlaceB = m.PlaceB,
            Rank = m.Rank,
            SlotWorldTarget = at,
            DamageWeightMult = damageWeight,
            DirectWaypointActive = isLeader && !st.Arrived && toGo > 6f,
            DirectDestPos = at,
        };
        GroundControlBridge.SetUnitControl(id, in entry);
    }

    private GroupState StateOf(int groupId)
    {
        if (!groupStates.TryGetValue(groupId, out GroupState state))
            groupStates[groupId] = state = new GroupState();
        return state;
    }

    private VehicleDispatchState DispatchStateOf(int unitId)
    {
        if (!dispatchByUnit.TryGetValue(unitId, out VehicleDispatchState state))
        {
            state = dispatchPool.Count > 0 ? dispatchPool.Pop() : new VehicleDispatchState();
            state.Reset();
            dispatchByUnit[unitId] = state;
        }
        return state;
    }

    private static bool HasRoute(GroundVehicle gv) =>
        gv.pathfinder != null && gv.pathfinder.nodes.Count + gv.pathfinder.waypoints.Count > 0;

    private static float Distance(float ax, float az, float bx, float bz) =>
        MathF.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));

    // ---- Orders -------------------------------------------------------------------------------------------------

    private GroupOrder ResolveOrder(
        WarModel model, BattleGroup group, GroupState st, Front front, Offensive offensive, Member leader,
        float x, float z, float now)
    {
        if (group.Mission is WarGroupMission.Garrison or WarGroupMission.Reserve)
            return RearOrder(model, group, st, front, leader, x, z);
        if (group.Template == WarGroupTemplate.FireSupport)
            return BatteryOrder(model, group, st, front, offensive, x, z);

        if (front != null && front.Posture == WarPosture.FallBack && !front.IsFallbackLine &&
            TryFindNearestFallbackFront(model, group.Side, x, z, out Front fallback))
            return DrawnLineOrder(model, group, fallback, pressM: 0f);

        bool pushes = front != null && group.Mission == WarGroupMission.Frontline && front.ExecutePlan && !front.IsFallbackLine &&
            front.Posture is WarPosture.Advance or WarPosture.Breakthrough && !WarTheaterRules.IsFrontPlanFrozen(model, front.Id);
        // Without supply an attack stays on the ground it has won, as it does when it is over.
        bool regroups = offensive != null && (offensive.Phase is WarOffensivePhase.Exhausted or WarOffensivePhase.Cooldown ||
            (offensive.Phase == WarOffensivePhase.Attack &&
             WarSupplyLogic.GetOffensiveSupplyFactor(model, offensive, front) < WarSupplyLogic.StallSupplyThreshold));

        if (pushes && !regroups && offensive != null && offensive.PathZoneIds.Length > 0 &&
            model.TryGetZone(WarGeneralAi.GetCurrentTargetZoneId(model, offensive), out Zone target) &&
            target.Owner != group.Side)
        {
            st.Standing = false;
            return AttackOrder(model, group, st, front, target, x, z, offensive.Phase == WarOffensivePhase.BuildUp, now);
        }

        // A front with an objective but no operation waits for a free slot or for money, behind its line.
        bool presses = pushes && offensive == null && front.Directive.Intent != WarIntent.Secure;
        GroupOrder order;
        if (front?.ControlPoints != null && front.ControlPoints.Length >= 2)
            order = DrawnLineOrder(model, group, front, presses ? (front.Posture == WarPosture.Breakthrough ? 1400f : 800f) : 0f);
        else if (!TryHoldRoad(model, group, front, presses, out order))
            return RearOrder(model, group, st, front, leader, x, z);

        // After an attack hold the ground that was won.
        if (!regroups || !st.HasOrder)
        {
            st.Standing = false;
            return order;
        }
        if (!st.Standing)
        {
            st.Standing = true;
            st.StandX = leader.X;
            st.StandZ = leader.Z;
        }
        if (Distance(st.StandX, st.StandZ, order.X, order.Z) > 2500f) return order;
        return new GroupOrder { X = st.StandX, Z = st.StandZ, FaceX = order.FaceX, FaceZ = order.FaceZ, Hold = true };
    }

    /// <summary>Garrisons ring their town, or stay at the posts the mission gave them; reserves park around it.</summary>
    private static GroupOrder RearOrder(
        WarModel model, BattleGroup group, GroupState st, Front front, Member leader, float x, float z)
    {
        if (!TryResolveStagingZone(model, group, front, x, z, out Zone town))
            return new GroupOrder { X = x, Z = z, FaceZ = 1f, Hold = true };
        bool posted = leader.Posted && Distance(leader.PostX, leader.PostZ, town.X, town.Z) < PostWithinM;
        if (group.Mission == WarGroupMission.Garrison)
            return new GroupOrder
            {
                X = posted ? leader.PostX : town.X, Z = posted ? leader.PostZ : town.Z, FaceZ = 1f, Hold = true,
                Lane = posted ? 0 : st.Ordinal, LaneM = 80f,
                RingM = Math.Clamp(town.RadiusM * 0.22f, 180f, 320f) + 130f * st.Ordinal,
            };
        float angle = st.Ordinal * 2.4f;
        float radius = MathF.Min(900f, 250f + 90f * st.Ordinal);
        return new GroupOrder
        {
            X = town.X + MathF.Cos(angle) * radius, Z = town.Z + MathF.Sin(angle) * radius,
            FaceX = MathF.Cos(angle), FaceZ = MathF.Sin(angle), Hold = true,
        };
    }

    private GroupOrder BatteryOrder(
        WarModel model, BattleGroup group, GroupState st, Front front, Offensive offensive, float x, float z)
    {
        ResolveFireSupportAnchor(model, group, front, offensive, st, x, z,
            out float atX, out float atZ, out float faceX, out float faceZ);
        return new GroupOrder
        {
            X = atX, Z = atZ, FaceX = faceX, FaceZ = faceZ, Hold = true, Lane = st.Ordinal, LaneM = BatterySpacingM,
        };
    }

    private GroupOrder DrawnLineOrder(WarModel model, BattleGroup group, Front line, float pressM)
    {
        int total = frontMaxSlot.TryGetValue(line.Id, out int max) ? max + 1 : 1;
        int slot = (group.FrontSlotIndex >= 0 ? group.FrontSlotIndex : group.Id) % total;
        var order = new GroupOrder { From01 = (float)slot / total, To01 = (float)(slot + 1) / total };
        SamplePolyline(line.ControlPoints, 0.5f * (order.From01 + order.To01), out order.X, out order.Z, out _, out _);
        order.FaceX = line.FacingX;
        order.FaceZ = line.FacingZ;
        if (MathF.Abs(order.FaceX) + MathF.Abs(order.FaceZ) < 1e-3f)
            (order.FaceX, order.FaceZ) = FrontLineGeometry.ComputeFacingNormal(model, line.Side, line.ControlPoints, line.LinkIds);
        if (pressM > 0f)
        {
            order.X += order.FaceX * pressM;
            order.Z += order.FaceZ * pressM;
            order.Attacking = true;
            return order;
        }
        order.Line = line;
        order.Hold = true;
        return order;
    }

    /// <summary>
    /// Holds a contested road a stand-off behind the front line. A front told to advance that has no attack planned
    /// goes up to the line instead, and the line moves on with it.
    /// </summary>
    private static bool TryHoldRoad(WarModel model, BattleGroup group, Front front, bool presses, out GroupOrder order)
    {
        order = default;
        if (front == null || front.LinkIds.Length == 0) return false;
        int slot = group.FrontSlotIndex >= 0 ? group.FrontSlotIndex : Math.Abs(group.Id);
        if (!model.TryGetLink(front.LinkIds[slot % front.LinkIds.Length], out Link road) ||
            !TryFriendlyEnd(model, road, group.Side, out bool friendIsA)) return false;

        float line = (friendIsA ? road.CommittedFrontRatio : 1f - road.CommittedFrontRatio) * road.LengthM;
        float behind = group.Mission == WarGroupMission.Fallback || front.Posture == WarPosture.FallBack ? FallbackBehindM
            : presses ? 0f
            : WarRules.FrontStandoffM;
        order = OnRoad(model, road, friendIsA, MathF.Max(150f, line - behind));
        order.Lane = slot / front.LinkIds.Length;
        order.LaneM = LaneWidthM;
        order.Hold = !presses;
        order.Attacking = presses;
        return true;
    }

    /// <summary>
    /// An attack forms up a few kilometres short of the town, goes in to storming distance in lanes on every road
    /// that leads there from our side, and closes in on the centre if the town still holds out.
    /// </summary>
    private GroupOrder AttackOrder(
        WarModel model, BattleGroup group, GroupState st, Front front, Zone target, float x, float z, bool assembling, float now)
    {
        if (st.StormZoneId != target.Id)
        {
            st.StormZoneId = target.Id;
            st.CloseIn = false;
        }
        else if (!assembling && st.Arrived && st.Order.Attacking && now - st.ArrivedAt > StormWaitS)
        {
            st.CloseIn = true;
        }

        int lane = group.FrontSlotIndex >= 0 ? group.FrontSlotIndex : st.Ordinal;
        GroupOrder order;
        if (!TryApproachRoad(model, group, st, front, target, lane, x, z, out Link road, out bool friendIsA))
        {
            ComputeHeading(x, z, target.X, target.Z, out float faceX, out float faceZ);
            float shortBy = assembling ? AssemblyM : StormM;
            order = new GroupOrder { X = target.X - faceX * shortBy, Z = target.Z - faceZ * shortBy, FaceX = faceX, FaceZ = faceZ };
        }
        else
        {
            float at = road.LengthM - StormM;
            if (assembling)
            {
                float line = (friendIsA ? road.CommittedFrontRatio : 1f - road.CommittedFrontRatio) * road.LengthM;
                at = MathF.Min(line - 300f, road.LengthM - AssemblyM);
                // Never turn back for it.
                float mine = ProjectOnLink(model, road, x, z, out float off) * road.LengthM;
                if (!friendIsA) mine = road.LengthM - mine;
                if (off < 1500f) at = MathF.Max(at, MathF.Min(mine, road.LengthM - 1500f));
            }
            order = OnRoad(model, road, friendIsA, at);
        }

        order.Lane = lane / Math.Max(1, st.Roads);
        order.LaneM = LaneWidthM;
        order.Hold = assembling;
        order.Attacking = !assembling;
        if (st.CloseIn && !assembling)
        {
            order.X = target.X;
            order.Z = target.Z;
            order.LaneM = 150f;
        }
        return order;
    }

    /// <summary>A road into the town from one of ours that does not lead past it. Three groups or more use them all.</summary>
    private bool TryApproachRoad(
        WarModel model, BattleGroup group, GroupState st, Front front, Zone target, int lane, float x, float z,
        out Link road, out bool friendIsA)
    {
        if (st.RoadZoneId == target.Id && model.TryGetLink(st.RoadId, out road) &&
            TryFriendlyEnd(model, road, group.Side, out friendIsA)) return true;

        road = null;
        friendIsA = false;
        roadScratch.Clear();
        ComputeHeading(target.X, target.Z, x, z, out float toUsX, out float toUsZ);
        float best = float.NegativeInfinity;
        for (int i = 0; i < target.LinkIds.Length; i++)
        {
            if (!model.TryGetLink(target.LinkIds[i], out Link link) || !TryFriendlyEnd(model, link, group.Side, out bool endA)) continue;
            model.TryGetZone(endA ? link.ZoneA : link.ZoneB, out Zone ours);
            ComputeHeading(target.X, target.Z, ours.X, ours.Z, out float dx, out float dz);
            float along = dx * toUsX + dz * toUsZ;
            if (along > 0.2f) roadScratch.Add(link);
            if (along <= best) continue;
            best = along;
            road = link;
        }
        if (road == null) return false;

        st.Roads = 1;
        if (roadScratch.Count > 1 && front?.GroupIds != null && front.GroupIds.Length >= 3)
        {
            st.Roads = roadScratch.Count;
            road = roadScratch[lane % roadScratch.Count];
        }
        st.RoadZoneId = target.Id;
        st.RoadId = road.Id;
        return TryFriendlyEnd(model, road, group.Side, out friendIsA);
    }

    /// <summary>The town a beaten group falls back to; none when it is already there.</summary>
    private static bool TryRefuge(WarModel model, BattleGroup group, Front front, float x, float z, out GroupOrder order)
    {
        order = default;
        if (!TryResolveStagingZone(model, group, front, x, z, out Zone town)) return false;
        if (group.Activity != WarGroupActivity.Withdraw && Distance(x, z, town.X, town.Z) < RefugeM) return false;
        float angle = group.Id * 2.4f;
        order.X = town.X + MathF.Cos(angle) * 300f;
        order.Z = town.Z + MathF.Sin(angle) * 300f;
        ComputeHeading(town.X, town.Z, x, z, out order.FaceX, out order.FaceZ);
        order.Hold = true;
        return true;
    }

    private static bool TryFriendlyEnd(WarModel model, Link road, byte side, out bool friendIsA)
    {
        friendIsA = model.TryGetZone(road.ZoneA, out Zone a) && a.Owner == side;
        return model.TryGetZone(road.ZoneB, out Zone b) && a != null && (friendIsA || b.Owner == side);
    }

    /// <summary>A place on the road this far from our end of it, facing the other end.</summary>
    private static GroupOrder OnRoad(WarModel model, Link road, bool friendIsA, float fromOursM)
    {
        model.TryGetZone(road.ZoneA, out Zone a);
        model.TryGetZone(road.ZoneB, out Zone b);
        float share = Math.Clamp(fromOursM / MathF.Max(1f, road.LengthM), 0.02f, 0.98f);
        var order = new GroupOrder();
        (order.X, order.Z) = FrontLineGeometry.SampleRoadPath(
            road.RoadPath, a.X, a.Z, b.X, b.Z, friendIsA ? share : 1f - share, out _, out _);
        Zone enemy = friendIsA ? b : a;
        ComputeHeading(order.X, order.Z, enemy.X, enemy.Z, out order.FaceX, out order.FaceZ);
        return order;
    }

    private static float ProjectOnLink(WarModel model, Link road, float x, float z, out float offM)
    {
        model.TryGetZone(road.ZoneA, out Zone a);
        model.TryGetZone(road.ZoneB, out Zone b);
        return FrontLineGeometry.ProjectOnRoad(road.RoadPath, a.X, a.Z, b.X, b.Z, x, z, out offM);
    }
}
