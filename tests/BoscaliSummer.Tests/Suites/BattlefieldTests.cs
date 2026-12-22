using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain.TheaterOps;
using BoscaliSummer.Features.Theater.Domain.War;

namespace BoscaliSummer.Tests.Suites;

/// <summary>How battle groups move, fight and hold ground.</summary>
internal static class BattlefieldTests
{
    private const float Dt = 0.2f;

    private struct Car
    {
        public float X, Z, Hx, Hz, Mps;

        public Car(float x, float z, float hx, float hz)
        {
            (X, Z, Hx, Hz, Mps) = (x, z, hx, hz, 0f);
        }

        /// <summary>A vehicle that needs time to speed up, brake and turn.</summary>
        public void Drive(WarPoint aim, float wantedMps)
        {
            if (wantedMps > 0.01f)
                (Hx, Hz) = GroundGlidePolicy.TurnToward(Hx, Hz, aim.X - X, aim.Z - Z, GroundGlidePolicy.MaxTurnRadPerS * Dt);
            Mps = GroundGlidePolicy.StepSpeed(Mps, wantedMps, Dt);
            X += Hx * Mps * Dt;
            Z += Hz * Mps * Dt;
        }
    }

    public static void Run()
    {
        TestRunner.BeginSuite("Battlefield (columns, lines, drills, front held by troops)");

        TestRunner.Run("the trail keeps to the road the leader drove, also when another vehicle takes the lead", () =>
        {
            var trail = new ColumnTrail();
            for (float d = 0f; d <= 600f; d += 7f) Record(trail, Road(d));
            WarPoint behind = trail.At(trail.LeadM - 200f);
            WarPoint onRoad = Road(trail.LeadM - 200f);
            TestRunner.Assert(Distance(behind, onRoad) < 6f, $"200 m back lies on the road, off by {Distance(behind, onRoad):0.0}");
            TestRunner.Assert(trail.TryProject(100f, 25f, out float along, out float off), "point beside the road projects");
            TestRunner.AssertNear(100f, along, 3f, "metres along the road");
            TestRunner.AssertNear(25f, off, 1f, "metres off the road");

            WarPoint next = Road(trail.LeadM - 70f);
            trail.HandOver(next.X, next.Z);
            TestRunner.Assert(Distance(trail.Lead, next) < 0.5f, "new leader is the head of the column");
            TestRunner.Assert(Distance(trail.At(trail.LeadM - 100f), Road(trail.LeadM - 100f)) < 6f, "road behind it is kept");

            trail.Record(5000f, 5000f);
            TestRunner.AssertNear(0f, trail.LeadM, 0.01f, "a jump starts a new road");
        });

        TestRunner.Run("a column keeps its spacing round a bend and closes up behind a leader that stops", () =>
        {
            var trail = new ColumnTrail();
            var cars = new Car[10];
            for (int i = 0; i < cars.Length; i++) cars[i] = new Car(-60f * (i + 1), (i & 1) * 20f, 1f, 0f);
            for (float d = -700f; d <= 0f; d += 20f) trail.Record(d, 0f);

            float driven = 0f, worstOff = 0f, leaderMps = 0f;
            for (float t = 0f; t < 180f; t += Dt)
            {
                leaderMps = GroundGlidePolicy.StepSpeed(leaderMps, t < 90f ? 14f : 0f, Dt);
                driven += leaderMps * Dt;
                Record(trail, Road(driven));
                for (int i = 0; i < cars.Length; i++)
                {
                    TestRunner.Assert(GroupMarch.Follow(trail, leaderMps, (i + 1) * GroupMarch.SpacingM,
                        cars[i].X, cars[i].Z, cars[i].Mps, out WarPoint aim, out float wanted), "follows the trail");
                    cars[i].Drive(aim, wanted);
                    if (t < 60f) continue;
                    trail.TryProject(cars[i].X, cars[i].Z, out _, out float off);
                    worstOff = MathF.Max(worstOff, off);
                }
            }
            for (int i = 0; i < cars.Length; i++)
            {
                trail.TryProject(cars[i].X, cars[i].Z, out float along, out _);
                TestRunner.AssertNear((i + 1) * GroupMarch.SpacingM, trail.LeadM - along, 15f, $"car {i} behind the leader");
                TestRunner.Assert(cars[i].Mps < 0.1f, $"car {i} has stopped");
            }
            TestRunner.Assert(worstOff < 20f, $"nobody leaves the road by {worstOff:0} m");
        });

        TestRunner.Run("the leader waits for a strung out tail, not for one vehicle that is stuck", () =>
        {
            TestRunner.AssertNear(40f, Pace(0f, 5f, 10f, -20f, 20f, 0f, 3f, 1500f), 0.01f, "one vehicle is stuck far behind");
            TestRunner.Assert(Pace(250f, 300f, 400f, 500f) < 20f, "the whole tail is far behind");

            static float Pace(params float[] behind)
            {
                float stretch = 0f;
                foreach (float m in behind) stretch += GroupMarch.Lag(m) / behind.Length;
                return GroupMarch.WaitForTail(40f, stretch);
            }
        });

        TestRunner.Run("a line forms beside a moving leader, stops with it and stays put", () =>
        {
            var cars = new Car[7];
            for (int i = 0; i < cars.Length; i++) cars[i] = new Car(0f, -GroupMarch.SpacingM * (i + 1), 0f, 1f);
            float leaderZ = 0f;
            for (float t = 0f; t < 180f; t += Dt)
            {
                float mps = t < 120f ? 5f : 0f;
                leaderZ += mps * Dt;
                for (int i = 0; i < cars.Length; i++)
                {
                    (float right, float ahead) = GroupTactics.LinePlace(i + 1, GroupRow.Fighting, holding: false);
                    GroupMarch.KeepPlace(new WarPoint(right, leaderZ + ahead), 0f, mps, cars[i].X, cars[i].Z, cars[i].Mps,
                        out WarPoint aim, out float wanted);
                    cars[i].Drive(aim, wanted);
                }
            }
            for (int i = 0; i < cars.Length; i++)
            {
                (float right, float ahead) = GroupTactics.LinePlace(i + 1, GroupRow.Fighting, holding: false);
                float off = Distance(new WarPoint(cars[i].X, cars[i].Z), new WarPoint(right, leaderZ + ahead));
                TestRunner.Assert(off < GroupMarch.StayPutM && cars[i].Mps < 0.1f, $"car {i} stands {off:0} m from its place");
            }
        });

        TestRunner.Run("every vehicle of a full group has its own place, and trucks stay near a line that holds", () =>
        {
            foreach (bool holding in new[] { false, true })
            {
                var taken = new HashSet<(float, float)>();
                foreach (GroupRow row in new[] { GroupRow.Fighting, GroupRow.Cover, GroupRow.Support })
                    for (int rank = 0; rank < 8; rank++)
                    {
                        (float right, float ahead) = GroupTactics.LinePlace(rank, row, holding);
                        TestRunner.Assert(taken.Add((right, ahead)), $"{row} {rank} has a place of its own");
                        if (holding && row == GroupRow.Support && rank < 4)
                            TestRunner.Assert(ahead > -150f, "trucks can rearm the line");
                    }
            }
            var order = new HashSet<float>();
            for (int rank = 0; rank < WarRules.MaxVehiclesPerGroup; rank++)
                foreach (GroupRow row in new[] { GroupRow.Fighting, GroupRow.Cover, GroupRow.Support })
                    TestRunner.Assert(order.Add(GroupTactics.ColumnOrder(rank, row)), "no two vehicles share a place on the road");
        });

        TestRunner.Run("drills: march, spread out near the enemy, bound with fair odds, assault with good ones", () =>
        {
            var s = new GroupSituation
            {
                OwnPower = 10f, EnemyPower = 0f, EnemyMeters = float.PositiveInfinity, Alive01 = 1f, Moving = true,
                Attacking = true, MayWithdraw = true,
            };
            TestRunner.AssertEqual(WarGroupActivity.March, GroupTactics.Next(WarGroupActivity.Hold, 0f, in s), "no enemy: march");
            (s.EnemyPower, s.EnemyMeters) = (8f, 3000f);
            TestRunner.AssertEqual(WarGroupActivity.Deploy, GroupTactics.Next(WarGroupActivity.March, 9f, in s), "3 km: spread out");
            s.EnemyMeters = 1800f;
            TestRunner.AssertEqual(WarGroupActivity.Fight, GroupTactics.Next(WarGroupActivity.Deploy, 9f, in s), "fair odds: fight");
            TestRunner.Assert(!GroupTactics.HoldsGround(WarGroupActivity.Fight, 1f, in s), "an attack with fair odds goes on");
            s.EnemyPower = 14f;
            TestRunner.Assert(GroupTactics.HoldsGround(WarGroupActivity.Fight, 1f, in s), "with bad odds it stands and shoots");
            s.EnemyPower = 5f;
            TestRunner.AssertEqual(WarGroupActivity.Assault, GroupTactics.Next(WarGroupActivity.Fight, 9f, in s), "good odds: assault");
            s.EnemyPower = 7f;
            TestRunner.AssertEqual(WarGroupActivity.Assault, GroupTactics.Next(WarGroupActivity.Assault, 9f, in s), "it does not waver at once");
            s.Attacking = false;
            TestRunner.AssertEqual(WarGroupActivity.Fight, GroupTactics.Next(WarGroupActivity.Fight, 9f, in s), "a holding group fights");
            TestRunner.Assert(GroupTactics.HoldsGround(WarGroupActivity.Fight, 5f, in s), "a passing group stops to fight");
            TestRunner.Assert(!GroupTactics.HoldsGround(WarGroupActivity.Fight, 90f, in s), "but is not pinned for good");
            s.Alive01 = 0.3f;
            TestRunner.AssertEqual(WarGroupActivity.Withdraw, GroupTactics.Next(WarGroupActivity.Fight, 9f, in s), "worn down: pull back");
            s.Stance = WarGroupStance.Aggressive;
            TestRunner.AssertEqual(WarGroupActivity.Fight, GroupTactics.Next(WarGroupActivity.Fight, 9f, in s), "unless told to press on");
        });

        TestRunner.Run("a beaten group rests before it tries again instead of driving to and fro", () =>
        {
            const float enemyAt = 6000f, homeAt = 0f;
            float at = 1000f, since = 0f;
            int withdrawals = 0;
            WarGroupActivity now = WarGroupActivity.Hold;
            for (float t = 0f; t < 600f; t += 1.2f)
            {
                float meters = enemyAt - at;
                var s = new GroupSituation
                {
                    OwnPower = 4f, EnemyPower = meters < GroupTactics.AlertExitM ? 15f : 0f,
                    EnemyMeters = meters < GroupTactics.AlertExitM ? meters : float.PositiveInfinity,
                    Alive01 = 1f, Moving = true, Attacking = true, MayWithdraw = true,
                };
                WarGroupActivity next = GroupTactics.Next(now, t - since, in s);
                if (next != now)
                {
                    if (next == WarGroupActivity.Withdraw) withdrawals++;
                    (now, since) = (next, t);
                }
                at = now == WarGroupActivity.Withdraw ? MathF.Max(homeAt, at - 14f) : at + 14f;
            }
            TestRunner.Assert(withdrawals is > 0 and <= 4, $"{withdrawals} withdrawals in ten minutes");
        });

        TestRunner.Run("far vehicles glide: they slow for bends and stops, and turn no faster than a real one", () =>
        {
            TestRunner.AssertNear(70f / 3.6f, GroundGlidePolicy.TargetSpeedMps(70f, 200f, 0f, 1f, -1f), 0.01f, "open road");
            TestRunner.AssertNear(30f / 3.6f, GroundGlidePolicy.TargetSpeedMps(70f, 30f, 0f, 1f, -1f), 0.01f, "group pace");
            TestRunner.AssertNear(30f / 3.6f, GroundGlidePolicy.TargetSpeedMps(70f, 200f, 60f, 1f, -1f), 0.01f, "sharp bend");
            TestRunner.AssertNear(0f, GroundGlidePolicy.TargetSpeedMps(70f, 200f, 0f, 1f, 0f), 0.01f, "at its place");
            (float x, float z) = GroundGlidePolicy.TurnToward(0f, 1f, 1f, 0f, 0.1f);
            TestRunner.AssertNear(0.1f, MathF.Atan2(x, z), 1e-3f, "turns right by the limit");
            TestRunner.AssertNear(1f, x * x + z * z, 1e-3f, "heading keeps its length");
        });

        TestRunner.Run("the nearest threat ignores trucks and old sightings, the strength around it does not double count", () =>
        {
            var table = new KnownHostileTable(16);
            Add(table, 1, UnitClass.GroundVehicle, ForceRole.Truck, 100f, seenAt: 100f);
            Add(table, 2, UnitClass.GroundVehicle, ForceRole.Mbt, 900f, seenAt: 100f);
            Add(table, 3, UnitClass.GroundVehicle, ForceRole.Mbt, 400f, seenAt: -100f);
            Add(table, 4, UnitClass.Aircraft, ForceRole.Other, 50f, seenAt: 100f);
            Add(table, 5, UnitClass.GroundVehicle, ForceRole.Ifv, 5000f, seenAt: 100f);
            TestRunner.Assert(AreaIntelReader.TryNearestThreat(table, 0f, 0f, 3000f, 110f, out float x, out _, out float power), "found");
            TestRunner.AssertNear(900f, x, 0.1f, "the tank that was seen just now");
            TestRunner.AssertNear(ForceRoles.GroundWeight(ForceRole.Mbt) + ForceRoles.GroundWeight(ForceRole.Truck), power, 1e-3f, "known strength");
            TestRunner.Assert(!AreaIntelReader.TryNearestThreat(table, 0f, 9000f, 3000f, 110f, out _, out _, out _), "nothing there");
        });

        TestRunner.Run("a road through a third town is that town's road", () =>
        {
            // From A 6 km east, then 6 km north to B.
            var road = new[] { (0f, 0f), (6000f, 0f), (6000f, 6000f) };
            Zone Town(int id, float x, float z) => new Zone(id, "Town " + id, WarZoneKind.Town, x, z, radiusM: 1500f);
            Zone a = Town(1, 0f, 0f), b = Town(2, 6000f, 6000f);
            int OnTheWay(params Zone[] others) => FrontLineGeometry.TownOnTheWay(others, road, a, b);
            TestRunner.AssertEqual(-1, OnTheWay(a, b), "only the ends");
            TestRunner.AssertEqual(3, OnTheWay(a, b, Town(3, 6000f, 4000f), Town(4, 5000f, 1000f)), "the first one on the way");
            TestRunner.AssertEqual(-1, OnTheWay(a, b, Town(3, 3000f, 1600f)), "too far from the road");
            TestRunner.AssertEqual(-1, OnTheWay(a, b, Town(3, 800f, 1200f), Town(4, 6000f, 7000f)), "beside the start, behind the end");

            // Two towns next to each other: each road leads through the other one. The shorter road must stay.
            var edges = new[] { (0, 1), (0, 2), (1, 2) };
            var via = new[] { 2, 1, -1 };
            bool Through(int edge, params float[] roadM) => FrontLineGeometry.IsThroughRoad(edges, roadM, via, edge);
            TestRunner.Assert(!Through(0, 2000f, 3700f, 2300f), "the short road stays");
            TestRunner.Assert(Through(1, 2000f, 3700f, 2300f), "the long one is made of two others");
            TestRunner.Assert(!Through(1, float.PositiveInfinity, 3700f, 2300f), "unless one of them is no road");
            TestRunner.Assert(!Through(2, 2000f, 3700f, 2300f), "no town on the way");
        });

        TestRunner.Run("the front line lies where the troops are and clients draw the host's line", () =>
        {
            float gap = WarRules.FrontStandoffM / 10000f;
            TestRunner.AssertNear(0.5f, FrontLineGeometry.HeldRatio(float.NaN, float.NaN, 0.5f, 10000f), 1e-4f, "no troops: the towns decide");
            TestRunner.AssertNear(0.7f + gap, FrontLineGeometry.HeldRatio(0.7f, float.NaN, 0.5f, 10000f), 1e-4f, "troops hold ground ahead of a weak town");
            TestRunner.AssertNear(0.4f - gap, FrontLineGeometry.HeldRatio(0.1f, 0.4f, 0.5f, 10000f), 1e-4f, "and take it from the enemy");
            TestRunner.AssertNear(0.55f, FrontLineGeometry.HeldRatio(0.5f, 0.6f, 0.2f, 10000f), 1e-4f, "toe to toe: half way between them");

            (float X, float Z)[] bend = { (0f, 0f), (1000f, 0f), (1000f, 3000f) };
            float along = FrontLineGeometry.ProjectOnRoad(bend, 0f, 0f, 0f, 0f, 1200f, 1000f, out float off);
            TestRunner.AssertNear(0.5f, along, 1e-3f, "half way along the bent road");
            TestRunner.AssertNear(200f, off, 0.1f, "200 m beside it");

            WarModel host = TwoTowns(out WarModel client);
            float before = host.Links[0].CommittedFrontRatio;
            var group = new BattleGroup(7, side: 1, "1st ARM", WarGroupTemplate.Armor, aliveCount: 9, maxCount: 11)
            {
                Mission = WarGroupMission.Frontline, X = 7000f, Z = 100f,
            };
            host.UpsertGroup(group);
            for (int i = 0; i < 40; i++)
            {
                host.UpdateHeldLines();
                host.FlushFrontRebuildIfNeeded();
            }
            float line = host.Links[0].CommittedFrontRatio;
            TestRunner.Assert(before < 0.6f && line > 0.7f, $"the line moved up with the group: {before:0.00} -> {line:0.00}");

            client.ApplySnapshot(host.ExportSnapshot(includeStaticGraph: false));
            TestRunner.AssertNear(line, client.Links[0].CommittedFrontRatio, 1e-3f, "client line");
            TestRunner.AssertNear(host.FrontLines[0].Points[0].X, client.FrontLines[0].Points[0].X, 5f, "client map");

            group.Activity = WarGroupActivity.Withdraw;
            for (int i = 0; i < 40; i++)
            {
                host.UpdateHeldLines();
                host.FlushFrontRebuildIfNeeded();
            }
            TestRunner.AssertNear(before, host.Links[0].CommittedFrontRatio, 0.09f, "a group that pulls out gives the ground up");
        });

        TestRunner.Run("one order reaches every selected group and changes only what it says", () =>
        {
            WarModel model = TwoTowns(out _);
            var cmd = new WarCommandController();
            TestRunner.Assert(cmd.TakeSeat(1, 1UL, "Cmdr", null, isHost: true).Accepted, "take seat");
            for (int id = 1; id <= 3; id++)
                model.UpsertGroup(new BattleGroup(id, side: (byte)(id == 3 ? 2 : 1), $"G{id}", WarGroupTemplate.Armor, aliveCount: 9, maxCount: 11));
            model.FindGroup(1).Stance = WarGroupStance.Aggressive;

            var told = new List<int>();
            WarOrderResult r = cmd.CommandGroups(model, 1, 1UL, true, new[] { 1, 2, 3 }, WarGroupMission.Garrison, 1, null, told.Add);
            TestRunner.Assert(r.Accepted && told.Count == 2, "own groups take it, the enemy's does not");
            TestRunner.AssertEqual(WarGroupStance.Aggressive, model.FindGroup(1).Stance, "stance is left alone");
            TestRunner.AssertEqual(WarGroupMission.Garrison, model.FindGroup(2).Mission, "mission is set");

            r = cmd.CommandGroups(model, 1, 1UL, true, new[] { 1, 2 }, null, 0, WarGroupStance.HoldFire);
            TestRunner.Assert(r.Accepted, "stance order accepted");
            TestRunner.AssertEqual(WarGroupMission.Garrison, model.FindGroup(1).Mission, "mission is left alone");
            TestRunner.AssertEqual(WarGroupStance.HoldFire, model.FindGroup(2).Stance, "stance is set");
            TestRunner.Assert(!cmd.CommandGroups(model, 1, 1UL, true, Array.Empty<int>(), null, 0, null).Accepted, "nobody selected");
        });

        TestRunner.Run("route requests wait in line, one per vehicle, a few per frame", () =>
        {
            var queue = new WarRouteQueue();
            for (int id = 0; id < 10; id++) queue.Schedule(id % 6);
            TestRunner.AssertEqual(6, queue.Count, "one place per vehicle");
            int issued = 0;
            while (queue.TryTake(issued, 0L, out _)) issued++;
            TestRunner.AssertEqual(WarRouteQueue.MaxPerFrame, issued, "frame limit");
            TestRunner.Assert(queue.TryTake(0, long.MaxValue, out _), "a slow frame still makes progress");
            TestRunner.Assert(!queue.TryTake(1, long.MaxValue, out _), "but only by one");
        });

        TestRunner.EndSuite();
    }

    /// <summary>300 m straight, then a bend of 90 degrees with a radius of 80 m, then straight on.</summary>
    private static WarPoint Road(float d)
    {
        const float straight = 300f, radius = 80f, bend = MathF.PI * 0.5f * radius;
        if (d <= straight) return new WarPoint(d, 0f);
        if (d >= straight + bend) return new WarPoint(straight + radius, radius + d - straight - bend);
        float angle = (d - straight) / radius;
        return new WarPoint(straight + MathF.Sin(angle) * radius, radius - MathF.Cos(angle) * radius);
    }

    private static void Record(ColumnTrail trail, WarPoint at) => trail.Record(at.X, at.Z);

    private static float Distance(WarPoint a, WarPoint b) =>
        MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

    private static void Add(KnownHostileTable table, uint id, UnitClass type, ForceRole role, float x, float seenAt)
    {
        var entry = new KnownHostile { Id = id, Class = type, Role = role, X = x, SpottedAt = seenAt };
        table.Upsert(in entry);
    }

    private static WarModel TwoTowns(out WarModel client)
    {
        var host = new WarModel();
        client = new WarModel();
        foreach (WarModel model in new[] { host, client })
            model.SetGraph(
                new[]
                {
                    new Zone(1, "West", WarZoneKind.Airbase, 0f, 0f, owner: 1, strength: 0.5f, supply: 1f),
                    new Zone(2, "East", WarZoneKind.Airbase, 10000f, 0f, owner: 2, strength: 0.5f, supply: 1f),
                },
                new[] { new Link(1, 1, 2, supplyFlow: 1f) },
                gameTime: 10f);
        return host;
    }
}
