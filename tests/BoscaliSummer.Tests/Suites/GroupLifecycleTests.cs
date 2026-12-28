using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain;

namespace BoscaliSummer.Tests.Suites;

/// <summary>How battle groups form, fill up, merge and get raised from stock.</summary>
internal static class GroupLifecycleTests
{
    private const byte Us = 1, Them = 2;

    public static void Run()
    {
        TestRunner.BeginSuite("Group Lifecycle (packets, strays, posts, remnants, lost towns)");

        TestRunner.Run("replacements go to the weakest group that is out of contact", () =>
        {
            TestRunner.Assert(GroupLifecycle.WantsPacket(Depleted(6, 12)), "a depleted group that holds");
            foreach (WarGroupActivity contact in new[] { WarGroupActivity.Fight, WarGroupActivity.Assault, WarGroupActivity.Withdraw })
            {
                BattleGroup busy = Depleted(6, 12);
                busy.Activity = contact;
                TestRunner.Assert(!GroupLifecycle.WantsPacket(busy), "not during " + contact);
            }
            BattleGroup waiting = Depleted(6, 12);
            waiting.PendingSpawns = 2;
            TestRunner.Assert(!GroupLifecycle.WantsPacket(waiting), "one packet at a time");
            TestRunner.Assert(!GroupLifecycle.WantsPacket(Depleted(0, 12)), "a dead group stays dead");
            TestRunner.Assert(!GroupLifecycle.WantsPacket(Group(1, 12, 12)), "a full group");

            TestRunner.Assert(First(Depleted(4, 12), Depleted(8, 12)), "lower share first");
            BattleGroup reserve = Depleted(5, 12), front = Depleted(5, 12);
            reserve.Mission = WarGroupMission.Reserve;
            TestRunner.Assert(First(reserve, front), "equal: the reserve first");
            BattleGroup commanded = Depleted(5, 12), adopted = Depleted(5, 12);
            adopted.IsAutoAdopted = true;
            TestRunner.Assert(First(commanded, adopted, seated: true), "equal: the player's group first");
            TestRunner.Assert(!GroupLifecycle.GoesFirst(commanded, adopted, playerSeated: false), "no player, no preference");
            adopted.Mission = WarGroupMission.Reserve;
            TestRunner.Assert(First(adopted, commanded, seated: true), "the reserve comes before the player's group");
        });

        TestRunner.Run("only neighbours of one side form a group, and base defences only among themselves", () =>
        {
            var strays = new List<Stray> { At(0f), At(850f), At(950f), At(100f, side: Them), At(200f, post: 7), At(-300f) };
            var picked = new List<int>();
            GroupLifecycle.Cluster(strays, 0, picked);
            TestRunner.AssertEqual("0,1,5", string.Join(",", picked), "within 900 m of the first");

            strays.Add(At(900f, post: 7));
            strays.Add(At(1000f, post: 7));
            strays.Add(At(300f, post: 8));
            GroupLifecycle.Cluster(strays, 4, picked);
            TestRunner.AssertEqual("4,6", string.Join(",", picked), "posts of one town within 750 m");

            Stray taken = strays[1];
            taken.Taken = true;
            strays[1] = taken;
            GroupLifecycle.Cluster(strays, 0, picked);
            TestRunner.AssertEqual("0,5", string.Join(",", picked), "taken ones are left out");

            strays.Clear();
            for (int i = 0; i < 30; i++) strays.Add(At(10f * i));
            GroupLifecycle.Cluster(strays, 0, picked);
            TestRunner.AssertEqual(GroupLifecycle.JoinUpTo, picked.Count, "no more than a group");
        });

        TestRunner.Run("a stray joins the nearest group with room, and after a load the group it came from", () =>
        {
            WarModel model = Line(Us, Us, Them);
            Add(model, Group(1, 14, 14, x: 100f));
            Add(model, Group(2, 6, 12, x: 600f));
            TestRunner.AssertEqual(2, Nearest(model, 0f)?.Id ?? 0, "the nearest is full");
            model.FindGroup(2).PendingSpawns = 8;
            TestRunner.Assert(Nearest(model, 0f) == null, "ordered vehicles take room too");
            model.FindGroup(2).PendingSpawns = 0;
            TestRunner.Assert(Nearest(model, -400f) == null, "900 m at most");
            TestRunner.AssertEqual(2, Nearest(model, -400f, GroupLifecycle.LoneStrayReachM)?.Id ?? 0, "unless it has been alone for long");
            TestRunner.Assert(Nearest(model, 0f, side: Them) == null, "never with the enemy");

            Add(model, Group(3, 0, 12, x: -200f));
            TestRunner.AssertEqual(2, Nearest(model, 0f, rebinding: true)?.Id ?? 0, "nobody joins a dead group");
            model.FindGroup(3).Restored = true;
            TestRunner.AssertEqual(2, Nearest(model, 0f)?.Id ?? 0, "nor an empty one out of a save, later on");
            TestRunner.AssertEqual(3, Nearest(model, 0f, rebinding: true)?.Id ?? 0, "a saved group waits for its vehicles");
            TestRunner.AssertEqual(3, Nearest(model, -2500f, rebinding: true)?.Id ?? 0, "also for those further away");
            model.FindGroup(3).UnitIds = Ids(12);
            TestRunner.AssertEqual(2, Nearest(model, 0f, rebinding: true)?.Id ?? 0, "up to its old size");
        });

        TestRunner.Run("base defences stay a garrison at their posts until it gets a new task or loses the town", () =>
        {
            WarModel model = Line(Us, Us, Them);
            BattleGroup posts = model.AutoAdoptCluster(Us, Ids(6), 100f, 0f, 2, WarGroupTemplate.Armor, atPosts: true);
            TestRunner.AssertEqual(WarGroupMission.Garrison, posts.Mission, "a garrison, whatever its vehicles");
            TestRunner.AssertEqual(2, posts.TargetZoneId, "of its town");
            TestRunner.AssertEqual(6, posts.MaxCount, "nobody is missing");
            TestRunner.Assert(model.StandsAtPosts(posts) && !model.LeftPosts(posts), "stands at its posts");
            TestRunner.Assert(Nearest(model, 100f) == null, "nobody joins it");

            posts.Mission = WarGroupMission.Objective;
            TestRunner.Assert(!model.StandsAtPosts(posts), "a new task ends it");
            TestRunner.Assert(model.LeftPosts(posts) && !model.LeftPosts(posts), "and is reported once");
            posts.Mission = WarGroupMission.Garrison;
            TestRunner.Assert(!model.StandsAtPosts(posts), "for good");

            BattleGroup others = model.AutoAdoptCluster(Us, new[] { 501, 502, 503, 504 }, 0f, 0f, 2, WarGroupTemplate.Armor, atPosts: true);
            model.SetZoneOwner(2, Them);
            TestRunner.Assert(!model.StandsAtPosts(others) && model.LeftPosts(others), "a lost town ends it too");
            TestRunner.Assert(!model.StandsAtPosts(Group(9, 4, 4)), "an ordinary garrison has no posts");
        });

        TestRunner.Run("two worn-down groups close together go on as one", () =>
        {
            WarModel model = Line(Us, Us, Them);
            Add(model, Group(1, 3, 12, x: 0f, template: WarGroupTemplate.Armor));
            Add(model, Group(2, 4, 12, x: 300f));
            Add(model, Group(3, 4, 12, x: 1500f, template: WarGroupTemplate.Armor));
            TestRunner.Assert(GroupLifecycle.FindRemnants(model, Us, false, out BattleGroup into, out BattleGroup from), "found");
            TestRunner.AssertEqual("3,1", into.Id + "," + from.Id, "one kind, into the bigger");
            TestRunner.Assert(!GroupLifecycle.FindRemnants(model, Us, true, out _, out _), "a player's own groups are left alone");
            TestRunner.Assert(!GroupLifecycle.FindRemnants(model, Them, false, out _, out _), "nothing on the other side");

            string name = into.Name;
            GroupLifecycle.Merge(model, into, from);
            TestRunner.AssertEqual(2, model.Groups.Count, "one group less");
            TestRunner.Assert(ReferenceEquals(model.FindGroup(3), into) && into.Name == name, "id and name stay");
            TestRunner.AssertEqual("7,7,12", into.AliveCount + "," + into.UnitIds.Length + "," + into.MaxCount, "alive, vehicles, full strength");
            TestRunner.Assert(!GroupLifecycle.FindRemnants(model, Us, false, out _, out _), "7 of 12 is no remnant");

            Add(model, Group(4, 4, 12, x: 700f));
            TestRunner.Assert(GroupLifecycle.FindRemnants(model, Us, false, out _, out _), "2 and 4");
            model.FindGroup(4).Activity = WarGroupActivity.Fight;
            TestRunner.Assert(!GroupLifecycle.FindRemnants(model, Us, false, out _, out _), "not in contact");
            model.FindGroup(4).Activity = WarGroupActivity.Hold;
            model.FindGroup(4).X = 2900f;
            TestRunner.Assert(!GroupLifecycle.FindRemnants(model, Us, false, out _, out _), "not from afar");
        });

        TestRunner.Run("an AI side raises fighting groups first, then one of each support kind for every four", () =>
        {
            WarModel model = Line(Us, Us, Them);
            const int everything = 0b111111;
            TestRunner.AssertEqual(WarGroupTemplate.Armor, GroupLifecycle.NextTemplate(model, Us, everything), "to begin with");
            TestRunner.Assert(GroupLifecycle.NextTemplate(model, Us, 1 << (int)WarGroupTemplate.AirDefense) == null, "no support without fighting groups");
            TestRunner.Assert(GroupLifecycle.NextTemplate(model, Us, 1 << (int)WarGroupTemplate.Logistics) == null, "never a lone supply column");
            TestRunner.Assert(GroupLifecycle.NextTemplate(model, Us, 0) == null, "nothing in stock");

            var raised = new List<WarGroupTemplate>();
            for (int i = 0; i < 6; i++)
            {
                WarGroupTemplate next = GroupLifecycle.NextTemplate(model, Us, everything).Value;
                raised.Add(next);
                Add(model, Group(10 + i, 12, 12, template: next));
            }
            TestRunner.AssertEqual("Armor,Mechanized,AssaultRecon,Armor,AirDefense,FireSupport", string.Join(",", raised), "the order");
            TestRunner.AssertEqual(WarGroupTemplate.AssaultRecon,
                GroupLifecycle.NextTemplate(model, Us, everything & ~(1 << (int)WarGroupTemplate.Mechanized)), "the kind it has fewest of");
        });

        TestRunner.Run("new groups go behind the town with the fewest vehicles for its roads", () =>
        {
            WarModel model = Fork();
            Add(model, Group(1, 10, 12, town: 4));
            TestRunner.AssertEqual(6, GroupLifecycle.NeediestTown(model, Us).Id, "the empty one");
            BattleGroup ordered = Group(2, 8, 12, town: 6);
            Add(model, ordered);
            TestRunner.AssertEqual(6, GroupLifecycle.NeediestTown(model, Us).Id, "8 against 10");
            ordered.PendingSpawns = 4;
            TestRunner.AssertEqual(4, GroupLifecycle.NeediestTown(model, Us).Id, "vehicles on order count");
            model.RequireObjective(Us, 4).Directive = new WarDirective { Intent = WarIntent.Withdraw };
            TestRunner.AssertEqual(6, GroupLifecycle.NeediestTown(model, Us).Id, "nobody new for a town that is given up");

            model.TryGetZone(4, out Zone east);
            model.TryGetZone(6, out Zone north);
            TestRunner.AssertEqual(3, GroupLifecycle.RearOf(model, east).Id, "one town back on the road");
            TestRunner.AssertEqual(2, GroupLifecycle.RearOf(model, north).Id, "one town back");
            model.SetZoneOwner(3, Them);
            Add(model, Group(3, 9, 12, town: 2));
            model.RequireObjective(Us, 4).Directive = default;
            TestRunner.AssertEqual(4, GroupLifecycle.NeediestTown(model, Us).Id, "10 for two roads are fewer than 9 for one");
            TestRunner.AssertEqual(4, GroupLifecycle.RearOf(model, east).Id, "no town behind it");

            var strait = new WarModel();
            strait.SetGraph(new[] { Town(1, 0f, 0f, Us), Town(2, 9000f, 0f, Them) }, new[] { Sea(1, 1, 2) }, gameTime: 10f);
            TestRunner.Assert(GroupLifecycle.NeediestTown(strait, Us) == null, "nobody is raised to look across the water");
        });

        TestRunner.Run("when a town changes hands only the groups there and on its roads move, each to the nearest town of ours", () =>
        {
            WarModel model = Fork();
            BattleGroup east = Group(1, 10, 12, x: 9500f, town: 4), eastToo = Group(2, 10, 12, x: 9500f, town: 4), north = Group(3, 10, 12, town: 6),
                garrison = Group(4, 10, 12, x: 10000f, town: 4);
            garrison.Mission = WarGroupMission.Garrison;
            foreach (BattleGroup g in new[] { east, eastToo, north, garrison }) Add(model, g);
            model.Assign(east, WarGroupMission.Objective, 4, EastRoad);
            model.Assign(eastToo, WarGroupMission.Objective, 4, EastRoad);
            model.Assign(north, WarGroupMission.Objective, 6, NorthRoad);
            TestRunner.AssertEqual("0,1", east.Lane + "," + eastToo.Lane, "side by side on their road");

            model.SetZoneOwner(4, Them);
            TestRunner.AssertEqual("Objective,3,2", Task(east), "they hold the next town, on the road the enemy will come by");
            TestRunner.AssertEqual("0,1", east.Lane + "," + eastToo.Lane, "still side by side");
            TestRunner.AssertEqual("Reserve,3,0", Task(garrison), "a garrison without its town is a reserve");
            TestRunner.AssertEqual("Objective,6," + NorthRoad, Task(north), "nobody else notices");

            model.SetZoneOwner(7, Us);
            TestRunner.AssertEqual("Objective,6,0", Task(north), "no enemy on its road any more: it stays in its town");
        });

        TestRunner.Run("a new group gets the lowest number that nobody on its side has", () =>
        {
            WarModel model = Line(Us, Us, Them);
            string Number(byte side) => model.NewGroupName(side, WarGroupTemplate.Mechanized).Split(' ')[0];
            for (int id = 1; id <= 3; id++)
                Add(model, new BattleGroup(id, Us, model.NewGroupName(Us, WarGroupTemplate.Armor), WarGroupTemplate.Armor));
            TestRunner.AssertEqual("4th", Number(Us), "whatever the kind");
            model.RemoveGroup(2);
            TestRunner.AssertEqual("2nd", Number(Us), "the one that is free again");
            TestRunner.AssertEqual("1st", Number(Them), "each side counts for itself");
        });

        TestRunner.Run("vehicles on order count for their town and are not ordered twice", () =>
        {
            WarModel model = Line(Us, Us, Them);
            BattleGroup ordered = Group(1, 0, 12, template: WarGroupTemplate.Armor);
            ordered.PendingSpawns = 12;
            Add(model, ordered);
            TestRunner.AssertEqual("1,12", model.GroupsAt(Us, 2, out int vehicles) + "," + vehicles, "group and vehicles at the town");
            TestRunner.AssertEqual(0, WarGroupCatalog.ComputeGroupDeficits(model, Us, isPrimevaOverride: false).Count, "no deficit");
        });

        TestRunner.Run("fighting groups are combined arms, and no more than 5 of one type", () =>
        {
            foreach (WarGroupTemplate template in new[] { WarGroupTemplate.Armor, WarGroupTemplate.Mechanized, WarGroupTemplate.AssaultRecon })
                foreach (bool primeva in new[] { false, true })
                {
                    int total = 0, airDefense = 0, trucks = 0, ifvs = 0;
                    foreach (WarGroupSlotDef slot in WarGroupCatalog.GetGroupSlots(template, primeva ? Them : Us, primeva))
                    {
                        string where = $"{template} {slot.JsonKey}";
                        TestRunner.Assert(slot.Count <= 5, where + ": the game keeps no more in stock");
                        TestRunner.Assert(WarGroupCatalog.BelongsToFactionFamily(primeva ? Them : Us, slot.JsonKey, primeva), where + ": its own side's");
                        total += slot.Count;
                        if (WarGroupCatalog.IsAirDefenseVehicleKey(slot.JsonKey)) airDefense += slot.Count;
                        if (WarGroupCatalog.IsSupportVehicleKey(slot.JsonKey)) trucks += slot.Count;
                        if (slot.JsonKey.Contains("IFV")) ifvs += slot.Count;
                    }
                    TestRunner.Assert(total >= 12 && total <= 16, $"{template}: {total} vehicles");
                    TestRunner.AssertEqual("1,1", airDefense + "," + trucks, $"{template}: air defence and supply");
                    TestRunner.Assert(ifvs >= 4, $"{template}: {ifvs} IFVs");
                }
        });

        TestRunner.EndSuite();
    }

    private static bool First(BattleGroup a, BattleGroup b, bool seated = false) =>
        GroupLifecycle.GoesFirst(a, b, seated) && !GroupLifecycle.GoesFirst(b, a, seated);

    private static BattleGroup Nearest(
        WarModel model, float x, float reachM = GroupLifecycle.JoinM, byte side = Us, bool rebinding = false) =>
        GroupLifecycle.NearestWithRoom(model, side, x, 0f, reachM, GroupLifecycle.JoinUpTo, rebinding);

    private static Stray At(float x, byte side = Us, int post = 0) => new Stray { X = x, Side = side, Post = post };

    private static BattleGroup Depleted(int alive, int max)
    {
        BattleGroup g = Group(1, alive, max);
        g.NeededVehicleKeys = new[] { "MBT" };
        return g;
    }

    private static BattleGroup Group(int id, int alive, int max, float x = 0f, int town = 2,
        WarGroupTemplate template = WarGroupTemplate.Mechanized) =>
        new BattleGroup(id, Us, "Group " + id, template, targetZoneId: town, aliveCount: alive, maxCount: max, x: x, unitIds: Ids(alive, 100 * id));

    private static string Task(BattleGroup g) => g.Mission + "," + g.TargetZoneId + "," + g.RoadId;

    private static int[] Ids(int count, int from = 0)
    {
        var ids = new int[count];
        for (int i = 0; i < count; i++) ids[i] = from + i + 1;
        return ids;
    }

    private static void Add(WarModel model, BattleGroup group) => model.UpsertGroup(group);

    /// <summary>Towns 1, 2, 3... along one road, 5 km apart.</summary>
    private static WarModel Line(params byte[] owners)
    {
        var zones = new Zone[owners.Length];
        var links = new Link[owners.Length - 1];
        for (int i = 0; i < zones.Length; i++) zones[i] = Town(i + 1, 5000f * i, 0f, owners[i]);
        for (int i = 0; i < links.Length; i++) links[i] = new Link(i + 1, i + 1, i + 2, supplyFlow: 1f);
        var model = new WarModel();
        model.SetGraph(zones, links, gameTime: 10f);
        return model;
    }

    private const int EastRoad = 3, NorthRoad = 5;

    /// <summary>
    /// Ours: town 2 in the rear, the road 2-3-4 east to the enemy in 5, the road 2-6 north to the enemy in 7, and the
    /// island 1, with only the sea between it and town 5.
    /// </summary>
    private static WarModel Fork()
    {
        var model = new WarModel();
        model.SetGraph(
            new[]
            {
                Town(1, 15000f, -9000f, Us), Town(2, 0f, 0f, Us), Town(3, 5000f, 0f, Us), Town(4, 10000f, 0f, Us),
                Town(5, 15000f, 0f, Them), Town(6, 0f, 30000f, Us), Town(7, 0f, 40000f, Them),
            },
            new[]
            {
                new Link(1, 2, 3, supplyFlow: 1f), new Link(2, 3, 4, supplyFlow: 1f), new Link(EastRoad, 4, 5, supplyFlow: 1f),
                new Link(4, 2, 6, supplyFlow: 1f), new Link(NorthRoad, 6, 7, supplyFlow: 1f), Sea(6, 1, 5),
            },
            gameTime: 10f);
        return model;
    }

    private static Link Sea(int id, int a, int b) => new Link(id, a, b, supplyFlow: 1f, isSeaOrAirFallback: true);

    private static Zone Town(int id, float x, float z, byte owner) =>
        new Zone(id, "T" + id, WarZoneKind.Town, x, z, owner: owner, strength: 0.5f, supply: 1f);
}
