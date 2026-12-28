using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain;

namespace BoscaliSummer.Tests.Suites;

/// <summary>What the general attacks, with whom, when it goes, and how it looks after its groups.</summary>
internal static class GeneralAiTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("AI general (odds, gates, reserves, an hour of war)");

        TestRunner.Run("the gate names what an attack waits for, and the odds asked for sink to a floor", () =>
        {
            TestRunner.AssertEqual(WarAttackWait.Assembling, WarAttackRules.Gate(0.6f, 0.7f, 0f, 0.55f, 0f, 1.35f), "too few in place");
            TestRunner.AssertEqual(WarAttackWait.Readiness, WarAttackRules.Gate(0.7f, 0.7f, 0.5f, 0.55f, 0f, 1.35f), "too tired");
            TestRunner.AssertEqual(WarAttackWait.Odds, WarAttackRules.Gate(1f, 0.7f, 0.6f, 0.55f, 1.3f, 1.35f), "too weak");
            TestRunner.AssertEqual(WarAttackWait.None, WarAttackRules.Gate(1f, 0.7f, 0.6f, 0.55f, 1.4f, 1.35f), "all is well");
            TestRunner.AssertNear(1.25f, WarAttackRules.NeededOdds(WarAggressiveness.Balanced, 60f), 1e-4f, "0.1 a minute");
            foreach ((WarAggressiveness tempo, float first, float least) in new[]
                     { (WarAggressiveness.Careful, 1.8f, 1f), (WarAggressiveness.Balanced, 1.35f, 0.9f), (WarAggressiveness.Rush, 1.05f, 0.8f) })
            {
                TestRunner.AssertNear(first, WarAttackRules.NeededOdds(tempo, 0f), 1e-4f, $"{tempo} at first");
                TestRunner.AssertNear(least, WarAttackRules.LeastOdds(tempo), 1e-4f, $"{tempo} at last");
            }
        });

        TestRunner.Run("a town nobody has looked at has the defenders its strength stands for", () =>
        {
            foreach (float power in new[] { 1f, 4f, 10f })
            {
                // As WarSpineService.EvaluateZones has it.
                float friendly = 10f * power;
                var town = new Zone(1, "Town", WarZoneKind.Town, 0f, 0f, 2, 0.25f + 0.75f * friendly / (friendly + 12f));
                TestRunner.AssertNear(power, WarAttackRules.DefendersOf(town), 0.01f, "defenders");
            }
            TestRunner.AssertEqual(0f, WarAttackRules.DefendersOf(new Zone(1, "Town", WarZoneKind.Town, 0f, 0f, 0, 0.9f)), "nobody defends a neutral town");
        });

        TestRunner.Run("a failed attack is not repeated for five minutes and forgotten after nine", () =>
        {
            TestRunner.AssertEqual(0f, WarAttackRules.Memory(299f), "five minutes");
            TestRunner.AssertNear(0.5f, WarAttackRules.Memory(420f), 0.01f, "seven minutes");
            TestRunner.AssertEqual(1f, WarAttackRules.Memory(541f), "nine minutes");
            for (int zone = 1; zone < 60; zone++)
            {
                float jitter = WarAttackRules.Jitter(1, zone, 610f);
                TestRunner.Assert(jitter is >= 0.95f and <= 1.05f, "the jitter stays small");
                TestRunner.AssertEqual(jitter, WarAttackRules.Jitter(1, zone, 890f), "the same for five minutes");
            }
        });

        TestRunner.Run("attacks at a time, reserves and worn groups by numbers", () =>
        {
            foreach ((int groups, int attacks, int reserve) in new[] { (1, 1, 0), (4, 1, 1), (7, 1, 1), (9, 1, 2), (12, 2, 2), (18, 3, 3), (24, 3, 5) })
            {
                TestRunner.AssertEqual(attacks, WarAttackRules.AttacksAtATime(groups, 1f), $"attacks of {groups} groups");
                TestRunner.AssertEqual(reserve, WarAttackRules.ReserveOf(groups), $"reserve of {groups} groups");
            }
            TestRunner.Assert(!WarAttackRules.IsWorn(false, 5, 10) && WarAttackRules.IsWorn(false, 4, 10), "under 45 % it goes to the rear");
            TestRunner.Assert(WarAttackRules.IsWorn(true, 7, 10) && !WarAttackRules.IsWorn(true, 8, 10), "over 75 % it is back");
        });

        TestRunner.Run("an attack waits for its groups, goes with the odds, and breaks off when they are gone", () =>
        {
            var war = new Skirmish { EnemyAtFord = 8f };
            BattleGroup first = war.Raise(1, -900f, 0f), second = war.Raise(1, -900f, 500f);
            war.Order(1, 3, WarIntent.Withdraw);
            first.ToGoM = second.ToGoM = 5000f;
            war.Pass(60f);
            Offensive off = war.Model.Offensives[0];
            WarObjective ford = war.Model.FindObjective(1, 4);
            TestRunner.AssertEqual(WarOffensivePhase.BuildUp, off.Phase, "nobody is there yet");
            TestRunner.AssertEqual("STAGING", ford.PlanSentence, "sentence");
            TestRunner.Assert((first.TargetZoneId, first.RoadId, first.GoesIn) == (4, 3, false), "it forms up on the road to the town");
            first.ToGoM = 0f;
            war.Pass(3f);
            string half = ford.PlanSentence;
            TestRunner.AssertEqual("STAGING 50%", half, "sentence");
            first.Power = 10.5f;
            war.Pass(3f);
            TestRunner.Assert(ReferenceEquals(half, ford.PlanSentence), "the text changes in steps of 10 %");

            second.ToGoM = 0f;
            war.Pass(3f);
            TestRunner.AssertEqual(WarOffensivePhase.Attack, off.Phase, "everybody is there and the odds are good");
            TestRunner.Assert(first.GoesIn && second.GoesIn, "they go in");
            TestRunner.AssertEqual("ATTACKING", ford.PlanSentence, "sentence");

            first.Power = second.Power = 2f;
            war.Pass(12f);
            TestRunner.AssertEqual(WarOffensivePhase.Attack, off.Phase, "a bad moment is not the end");
            war.Pass(12f);
            TestRunner.AssertEqual(WarOffensivePhase.Exhausted, off.Phase, "odds under 0.7 for 20 s are");
            TestRunner.Assert((first.TargetZoneId, first.RoadId, first.GoesIn) == (2, 3, false), "back to their end of the road");
            first.Power = second.Power = 10f;
            war.Pass(80f);
            TestRunner.AssertEqual(0, war.Model.Offensives.Count, "rested");
            war.Pass(180f);
            TestRunner.AssertEqual(0, war.Model.Offensives.Count, "the same town is left alone");
            war.Pass(300f);
            TestRunner.AssertEqual(1, war.Model.Offensives.Count, "until the memory fades");
        });

        TestRunner.Run("nobody attacks a town that cannot be taken, and a side without groups attacks nothing", () =>
        {
            var war = new Skirmish { EnemyAtFord = 50f };
            war.Pass(300f);
            TestRunner.AssertEqual(0, war.Model.Offensives.Count, "no groups, no offensive");
            war.Raise(1, -900f, 0f);
            war.Raise(1, -900f, 500f);
            for (int i = 0; i < 20; i++)
            {
                war.Pass(60f);
                TestRunner.AssertEqual(0, war.Model.Offensives.Count, "odds of 0.4");
            }
            war.EnemyAtFord = 0f;
            war.Pass(12f);
            TestRunner.AssertEqual(1, war.Model.Offensives.Count, "the enemy has left");
        });

        TestRunner.Run("a quiet town lends its groups to an attack elsewhere, one that was told to hold does not", () =>
        {
            foreach (bool told in new[] { false, true })
            {
                var war = new Skirmish { EnemyAtFord = 14f };
                foreach (float z in new[] { 0f, 9000f, 9500f }) war.Raise(1, -900f, z);
                war.Pass(6f);
                war.Order(1, 3, told ? WarIntent.Hold : WarIntent.Auto);
                int before = war.Model.GroupsAt(1, 3, out _);
                war.Pass(400f);
                TestRunner.AssertEqual(told ? before : before - 1, war.Model.GroupsAt(1, 3, out _), $"groups left at the hill, told to hold: {told}");
            }
        });

        TestRunner.Run("a town under threat gets a reserve, and the staff notices when it is over", () =>
        {
            var war = new Skirmish();
            for (int i = 0; i < 4; i++) war.Raise(1, -900f, 300f * i);
            war.EnemyAtFord = 100f;
            war.Pass(60f);
            int before = war.Model.GroupsAt(1, 2, out _);
            war.EnemyAtOurFord = 40f;
            war.Pass(12f);
            WarObjective ford = war.Model.FindObjective(1, 2);
            TestRunner.Assert(ford.Pressed && ford.EnemyPower == 40f, "it is under threat");
            TestRunner.Assert(war.Model.GroupsAt(1, 2, out _) > before, "the reserve comes");
            war.EnemyAtOurFord = 0f;
            war.Pass(60f);
            TestRunner.Assert(!ford.Pressed && ford.EnemyPower == 0f, "the threat is gone");
        });

        TestRunner.Run("an attack a player ordered goes whatever the odds and lasts until the player calls it off", () =>
        {
            var war = new Skirmish { EnemyAtFord = 100f };
            BattleGroup g = war.Raise(1, -900f, 0f);
            var command = new WarCommandController();
            command.TakeSeat(1, 7, "Player", war.Staff);
            WarOrderResult told = command.ExecuteOrder(war.Model, war.Staff, 7, false,
                new WarOrder { Side = 1, ZoneId = 4, Directive = new WarDirective { Intent = WarIntent.Secure }, Aggressiveness = WarAggressiveness.Balanced });
            TestRunner.Assert(told.Accepted, told.CausalSentence);
            war.Pass(200f);
            Offensive off = war.Model.Offensives[0];
            TestRunner.AssertEqual(WarOffensivePhase.Attack, off.Phase, "phase");
            TestRunner.Assert(command.CommandGroup(war.Model, 1, 7, false, g.Id, WarGroupMission.Reserve, 1, null).Accepted, "the group is called back");
            war.Pass(1.5f);
            TestRunner.AssertEqual(WarOffensivePhase.Exhausted, off.Phase, "an attack ends when its only group is taken away");
            war.Pass(90f);
            TestRunner.AssertEqual(0, war.Model.Offensives.Count, "no group, no attack");
            TestRunner.AssertEqual(WarAttackText.NoGroup, war.Model.FindObjective(1, 4).PlanSentence, "sentence");
        });

        TestRunner.Run("an attack of the staff goes on to the next town it can have, one that was ordered stops at its goal", () =>
        {
            foreach (bool ordered in new[] { false, true })
            {
                var war = new Skirmish();
                BattleGroup[] groups = { war.Raise(1, -900f, 0f), war.Raise(1, -900f, 500f), war.Raise(1, -900f, 1000f) };
                if (ordered) war.Order(1, 4, WarIntent.Secure);
                war.Pass(60f);
                foreach (BattleGroup g in groups) (g.X, g.Z) = (5000f, 0f);
                Offensive off = war.Model.Offensives[0];
                TestRunner.AssertEqual(WarOffensivePhase.Attack, off.Phase, "phase");
                war.Model.SetZoneOwner(4, 1);
                war.Pass(1.5f);
                TestRunner.AssertEqual(ordered ? WarOffensivePhase.Cooldown : WarOffensivePhase.Attack, off.Phase, $"ordered: {ordered}");
                TestRunner.AssertEqual(ordered ? 4 : 6, off.GoalZoneId, "goal");
            }
        });

        TestRunner.Run("a tired or beaten group is a weaker one: attacking under fire drains it, losses shock it, holding does not", () =>
        {
            var war = new Skirmish { EnemyAtFord = 1f };
            BattleGroup attacker = war.Raise(1, -900f, 0f), holder = war.Raise(1, -900f, 9000f);
            war.Pass(40f);
            TestRunner.AssertEqual(WarOffensivePhase.Attack, war.Model.Offensives[0].Phase, "phase");
            attacker.Activity = holder.Activity = WarGroupActivity.Fight;
            attacker.Readiness = holder.Readiness = 0.9f;
            war.Pass(60f);
            TestRunner.AssertNear(0.9f - 60f * WarGeneralAi.ContactDrainPerSec, attacker.Readiness, 0.01f, "attacker");
            TestRunner.AssertNear(0.9f, holder.Readiness, 0.01f, "holder");
            holder.AliveCount = 5;
            war.Pass(1.5f);
            TestRunner.AssertNear(0.9f - 0.5f * WarGeneralAi.LossShock, holder.Readiness, 0.01f, "half the group lost");
        });

        TestRunner.Run("a worn group rests in the nearest safe town until it is filled up, or for eight minutes", () =>
        {
            foreach (bool refill in new[] { true, false })
            {
                var war = new Skirmish { EnemyAtFord = 100f };
                BattleGroup worn = war.Raise(1, -900f, 0f);
                war.Raise(1, -900f, 500f);
                war.Raise(1, -900f, 1000f);
                war.Pass(6f);
                worn.AliveCount = 4;
                war.Pass(6f);
                TestRunner.Assert(worn.Mission == WarGroupMission.Reserve && worn.TargetZoneId == 1, "it goes home: the other towns have the enemy next door");
                (worn.X, worn.Z) = (-13000f, 4500f);
                war.Pass(400f);
                TestRunner.AssertEqual(WarGroupMission.Reserve, worn.Mission, "it rests");
                if (refill) worn.AliveCount = 8;
                war.Pass(refill ? 6f : 100f);
                TestRunner.AssertEqual(WarGroupMission.Objective, worn.Mission, refill ? "filled up" : "nobody comes");
            }
        });

        TestRunner.Run("a group that waits for its vehicles is not disbanded", () =>
        {
            var war = new Skirmish();
            BattleGroup ordered = war.Raise(1, -900f, 0f), gone = war.Raise(1, -900f, 500f), loaded = war.Raise(1, -900f, 1000f);
            ordered.AliveCount = gone.AliveCount = loaded.AliveCount = 0;
            ordered.PendingSpawns = 4;
            loaded.Restored = loaded.IsAutoAdopted = true;
            war.Pass(3f);
            TestRunner.Assert(war.Model.FindGroup(loaded.Id) != null, "one out of a save has yet to find its vehicles");
            TestRunner.Assert(war.Model.FindGroup(ordered.Id) != null && war.Model.FindGroup(gone.Id) == null, "only the empty one goes");
        });

        TestRunner.Run("the general leaves the groups alone that a player has placed", () =>
        {
            var war = new Skirmish { EnemyAtFord = 4f };
            war.Staff.SetPlayerSeated(1, true);
            BattleGroup placed = war.Raise(1, -900f, 0f), other = war.Raise(1, -900f, 500f), third = war.Raise(1, -900f, 1000f);
            placed.IsAutoAdopted = other.IsAutoAdopted = false;
            war.Model.Assign(placed, WarGroupMission.Garrison, 2);
            war.Model.Assign(other, WarGroupMission.Reserve, 1);
            war.Pass(120f);
            placed.AliveCount = 3;
            other.Activity = WarGroupActivity.Withdraw;
            war.Pass(600f);
            TestRunner.Assert((placed.Mission, placed.TargetZoneId) == (WarGroupMission.Garrison, 2) && (other.Mission, other.TargetZoneId) == (WarGroupMission.Reserve, 1),
                "the orders stand");
            TestRunner.AssertEqual(WarGroupMission.Objective, third.Mission, "the third one is the staff's to use");
        });

        TestRunner.Run("whoever a player sends stays with the attack: guns come along, and a new try needs no new order", () =>
        {
            var war = new Skirmish { EnemyAtFord = 100f };
            war.Model.SetPool(1, new Pool(1000f, 0f, 0f));
            BattleGroup tanks = war.Raise(1, -900f, 0f), guns = war.Raise(1, -900f, 500f, WarGroupTemplate.FireSupport), late = war.Raise(1, -900f, 1000f);
            var command = new WarCommandController();
            command.TakeSeat(1, 7, "Player", war.Staff);
            command.CommandGroup(war.Model, 1, 7, false, late.Id, WarGroupMission.Reserve, 1, null);
            void Tell(WarIntent intent, params int[] groups)
            {
                WarOrderResult told = command.ExecuteOrder(war.Model, war.Staff, 7, false, new WarOrder
                    { Side = 1, ZoneId = 4, Directive = new WarDirective { Intent = intent }, Aggressiveness = WarAggressiveness.Balanced, GroupIds = groups });
                TestRunner.Assert(told.Accepted, told.CausalSentence);
            }
            static string Task(BattleGroup g) => $"{g.Mission} {g.TargetZoneId} by {g.RoadId}{(g.GoesIn ? ", in" : "")}";

            Tell(WarIntent.Secure, tanks.Id, guns.Id);
            TestRunner.AssertEqual("Objective 4 by 3", Task(guns), "guns go along");
            war.Pass(60f);
            TestRunner.AssertEqual("Objective 4 by 3, in", Task(tanks), "the tanks attack");
            TestRunner.AssertEqual("Objective 4 by 3", Task(guns), "the guns stay behind them");

            (tanks.Activity, tanks.Readiness) = (WarGroupActivity.Fight, 0.1f);
            war.Pass(1.5f);
            TestRunner.AssertEqual(WarOffensivePhase.Exhausted, war.Model.Offensives[0].Phase, "phase");
            Tell(WarIntent.Secure, late.Id);
            war.Pass(65f);
            TestRunner.Assert(!WarOrders.IsUnderWay(war.Model, 1, 4), "the attack regroups");
            foreach (BattleGroup g in new[] { tanks, guns, late }) TestRunner.AssertEqual("Objective 4 by 3", Task(g), g.Name + " waits for the next one");

            (tanks.Activity, tanks.Readiness) = (WarGroupActivity.Hold, 1f);
            war.Pass(60f);
            TestRunner.AssertEqual("Objective 4 by 3, in", Task(tanks), "the tanks attack again");
            TestRunner.AssertEqual("Objective 4 by 3, in", Task(late), "and so does the group sent meanwhile");

            Tell(WarIntent.Hold);
            war.Pass(6f);
            foreach (BattleGroup g in new[] { tanks, guns, late }) TestRunner.AssertEqual("Objective 2 by 3", Task(g), g.Name + " is called off with the attack");
            TestRunner.Assert(!command.CommandGroup(war.Model, 1, 7, false, tanks.Id, (WarGroupMission)1, 2, null).Accepted, "a mission that is no more is refused");
        });

        TestRunner.Run("a player who leaves the seat hands the towns back, once", () =>
        {
            foreach ((int town, WarIntent given, WarIntent then) in new[]
                     {
                         (2, WarIntent.Hold, WarIntent.Auto), (3, WarIntent.Withdraw, WarIntent.Auto), (5, WarIntent.Hold, WarIntent.Auto),
                         (5, WarIntent.Secure, WarIntent.Secure),
                     })
            {
                var war = new Skirmish();
                war.Staff.SetPlayerSeated(1, true);
                WarObjective order = war.Order(1, town, given);
                war.Pass(3f);
                TestRunner.AssertEqual(given, order.Directive.Intent, "nobody touches it while the player is seated");
                war.Staff.SetPlayerSeated(1, false);
                war.Pass(3f);
                TestRunner.AssertEqual(then, order.Directive.Intent, $"{given} left behind");
                war.Order(1, town, WarIntent.Hold);
                war.Pass(3f);
                TestRunner.AssertEqual(WarIntent.Hold, order.Directive.Intent, "a later order stands");
            }
        });

        TestRunner.Run("a player who leaves the seat leaves no group in a garrison or holding its fire", () =>
        {
            var war = new Skirmish();
            war.Staff.SetPlayerSeated(1, true);
            BattleGroup garrison = war.Raise(1, -900f, 0f), mute = war.Raise(1, -900f, 500f), post = war.Raise(1, -900f, 1000f);
            (garrison.IsAutoAdopted, mute.IsAutoAdopted, post.IsAutoAdopted) = (false, false, true);
            war.Model.Assign(garrison, WarGroupMission.Garrison, 1);
            war.Model.Assign(post, WarGroupMission.Garrison, 1);
            mute.Stance = post.Stance = WarGroupStance.HoldFire;
            war.Pass(3f);
            war.Staff.SetPlayerSeated(1, false);
            war.Pass(3f);
            TestRunner.Assert(garrison.Mission != WarGroupMission.Garrison, "the garrison is the staff's again");
            TestRunner.AssertEqual(WarGroupStance.Balanced, mute.Stance, "fire is free");
            TestRunner.AssertEqual(WarGroupStance.Balanced, post.Stance, "also for a group that stayed the staff's");
            TestRunner.AssertEqual(WarGroupMission.Garrison, post.Mission, "a mission's own garrison stays");
        });

        TestRunner.Run("an attack order left behind says what it waits for", () =>
        {
            var war = new Skirmish { EnemyAtFord = 100f };
            war.Staff.SetPlayerSeated(1, true);
            war.Raise(1, -900f, 0f);
            WarObjective order = war.Order(1, 4, WarIntent.Secure);
            war.Staff.SetPlayerSeated(1, false);
            war.Pass(12f);
            TestRunner.AssertEqual("WAITING: ODDS", order.PlanSentence, "sentence");
        });

        TestRunner.Run("the same town by another way is not paid for twice", () =>
        {
            var war = new Skirmish();
            war.Staff.SetPlayerSeated(1, true);
            war.Raise(1, -900f, 0f);
            war.Model.SetPool(1, new Pool(100f, 0f, 0f));
            WarObjective order = war.Order(1, 4, WarIntent.Secure);
            war.Staff.RequestAttack(war.Model, order, new[] { 4 });
            order.Directive = new WarDirective { Intent = WarIntent.Secure, AirAssault = true };
            war.Staff.RequestAttack(war.Model, order, new[] { 4 });
            TestRunner.Assert(war.Model.Offensives.Count == 1 && war.Model.Offensives[0].IsAirAssault, "one attack, by air");
            TestRunner.Assert(war.Model.TryGetPool(1, out Pool pool) && pool.Balance == 100f - WarSupplyLogic.OffensiveLaunchCost, "paid once");
        });

        TestRunner.Run("an hour of war: attacks go with the odds, reach their towns and take some, and nobody drives across the map", () =>
        {
            var sum = new Tally();
            int wars = 0, moved = 0, firstSideEdge = 0, firstListedEdge = 0;
            foreach (bool thirdRoad in new[] { false, true })
            foreach (bool equal in new[] { false, true })
            for (int start = 0; start < 4; start++)
            {
                bool swapped = start % 2 == 1;
                var war = new WarGame(swapped, thirdRoad, equal, start, sum);
                int flips = sum.Flips;
                war.Play(3600f);
                wars++;
                if (sum.Flips > flips) moved++;
                int west = war.Held(west: true) - war.Held(west: false);
                firstSideEdge += swapped ? -west : west;
                if (equal) firstListedEdge += west;
                TestRunner.Assert(war.ReserveShare > 0.6f, $"a reserve only {war.ReserveShare:0.00} of the time");
            }
            int over = sum.Launched - sum.Running;
            Console.WriteLine($"    {wars} wars of an hour: {sum.Staged} attacks staged, {sum.Launched} launched, {sum.Won} won, {sum.BrokenOff} broken off, {sum.Running} under way, " +
                $"{sum.Reached} reached their town; staged {sum.StagedS / sum.Launched:0} s, fought {sum.FoughtS / over:0} s; {sum.Flips} towns taken in {moved} wars, " +
                $"each moved {(float)sum.MovedByFlips / sum.Flips:0.0} groups; " +
                $"longest order {sum.LongestM:0} m, {sum.Orders / sum.Group10Min:0.00} orders and {sum.TurnedRound / sum.Group10Min:0.00} turns per group in 10 min");
            TestRunner.Assert(2 * sum.Reached > over, $"{sum.Reached} of {over} attacks got to their town");
            TestRunner.Assert(moved >= wars / 2, $"towns changed hands in {moved} of {wars} wars");
            TestRunner.Assert(Math.Abs(firstSideEdge) <= wars && Math.Abs(firstListedEdge) <= wars / 2,
                $"nobody wins by their number ({firstSideEdge}) or by their place in the lists ({firstListedEdge})");
        });

        TestRunner.EndSuite();
    }

    /// <summary>
    /// The west has two roads to the east and holds both of its towns there as well as the enemy does.
    /// Nothing moves here by itself: a test sets where groups stand and what the west knows of the enemy.
    /// </summary>
    private sealed class Skirmish
    {
        public readonly WarModel Model = new WarModel();
        public readonly WarGeneralAi Staff = new WarGeneralAi();
        public float EnemyAtFord, EnemyAtOurFord;
        private int nextUnitId = 1;

        public Skirmish()
        {
            Model.SetGraph(
                new[]
                {
                    new Zone(1, "West Home", WarZoneKind.Airbase, -13000f, 4500f, 1, 0.8f), new Zone(2, "West Ford", WarZoneKind.Town, -5000f, 0f, 1, 0.8f),
                    new Zone(3, "West Hill", WarZoneKind.Town, -5000f, 9000f, 1, 0.8f), new Zone(4, "East Ford", WarZoneKind.Town, 5000f, 0f, 2, 0.8f),
                    new Zone(5, "East Hill", WarZoneKind.Town, 5000f, 9000f, 2, 0.8f), new Zone(6, "East Home", WarZoneKind.Airbase, 13000f, 4500f, 2, 0.8f),
                },
                new[]
                {
                    new Link(1, 1, 2, null, 9200f), new Link(2, 1, 3, null, 9200f), new Link(3, 2, 4, null, 10000f), new Link(4, 3, 5, null, 10000f),
                    new Link(5, 6, 4, null, 9200f), new Link(6, 6, 5, null, 9200f),
                });
            // The hill cannot be taken, and the east has nobody to send.
            Staff.KnownEnemyPower = (side, x, z, _) => side != 1 ? 100f
                : x < 500f ? (x < -4500f && z < 1000f ? EnemyAtOurFord : 0f) : z < 5000f ? EnemyAtFord : 100f;
        }

        public BattleGroup Raise(byte side, float x, float z, WarGroupTemplate template = WarGroupTemplate.Armor)
        {
            var ids = new int[10];
            for (int i = 0; i < ids.Length; i++) ids[i] = nextUnitId++;
            BattleGroup g = Model.AutoAdoptCluster(side, ids, x, z, 1, template);
            g.Readiness = 1f;
            g.Power = 10f;
            return g;
        }

        public WarObjective Order(byte side, int zoneId, WarIntent intent)
        {
            WarObjective order = Model.RequireObjective(side, zoneId);
            order.Directive = new WarDirective { Intent = intent };
            Model.RefreshObjectives();
            return order;
        }

        public void Pass(float seconds)
        {
            for (float end = Model.GameTime + seconds - 0.1f; Model.GameTime < end;) Staff.Tick(Model, 1.5f);
        }
    }

    private sealed class Tally
    {
        public int Staged, Launched, Won, BrokenOff, Running, Reached, Flips, MovedByFlips, TurnedRound, Orders;
        public float StagedS, FoughtS, LongestM, Group10Min;
    }

    /// <summary>
    /// Two staffs on a map that looks the same from both ends. Groups go where the steerer would send them and at its pace,
    /// use the real battle drills, wear each other down (Lanchester) and take towns by the real rule, while an umpire
    /// checks every order. How fast they wear down is a guess, the same for both.
    /// </summary>
    private sealed class WarGame
    {
        private const float Dt = 1.5f;
        private const float RoadBend = 1.12f;
        private const float SightM = 6000f;

        private sealed class Unit
        {
            public BattleGroup Group;
            public float Vehicles, PowerEach, X, Z, FaceX, FaceZ, ActivityS, ArrivedS;
            public bool HasOrder, Arrived, Attacking, CloseIn;
            public int StormZoneId, Lane, Committed;
            public GroupSituation Situation;
            public readonly float[] SeenAt = { -999f, -999f, -999f };
            public (WarGroupMission, int ZoneId, int RoadId) Told;
        }

        private sealed class Attack
        {
            public byte Side;
            public int Id, TargetId, Taken;
            public float StagedAt, LaunchedAt = -1f, EndedAt = -1f, ClosestM = float.PositiveInfinity;
            public bool Failed;
        }

        private readonly WarModel model = new WarModel();
        private readonly WarGeneralAi staff = new WarGeneralAi();
        private readonly Tally sum;
        private readonly List<Unit> units = new List<Unit>();
        private readonly List<Attack> attacks = new List<Attack>();
        private readonly float[] refillAt = { 0f, 60f, 60f }, raiseAt = { 0f, 300f, 300f };
        private readonly byte westSide, eastSide;
        private int step, nextUnitId = 1;
        private float reserveS;

        public float ReserveShare => reserveS / model.GameTime;

        /// <param name="start">Where the groups stand at first, around the same towns.</param>
        public WarGame(bool swapped, bool thirdRoad, bool equal, int start, Tally sum)
        {
            this.sum = sum;
            (westSide, eastSide) = swapped ? ((byte)2, (byte)1) : ((byte)1, (byte)2);

            // The east is the west turned by half a circle.
            (string Name, WarZoneKind Kind, float X, float Z)[] half =
            {
                ("Home", WarZoneKind.Airbase, 30500f, 0f), ("Works", WarZoneKind.Factory, 20000f, -8000f), ("Ford", WarZoneKind.Town, 19000f, 7500f),
                ("Ridge", WarZoneKind.Town, 7000f, -5500f), ("Mill", WarZoneKind.Town, 6000f, 5500f),
            };
            var zones = new List<Zone>();
            foreach ((string name, WarZoneKind kind, float x, float z) in half)
            {
                zones.Add(new Zone(zones.Count + 1, "West " + name, kind, -x, -z, westSide, 0.8f));
                zones.Add(new Zone(zones.Count + 1, "East " + name, kind, x, z, eastSide, 0.8f));
            }
            var links = new List<Link>();
            void Join(int a, int b) => links.Add(new Link(links.Count + 1, zones[a].Id, zones[b].Id, null,
                RoadBend * Metres(zones[a].X, zones[a].Z, zones[b].X, zones[b].Z)));
            for (int s = 0; s < 2; s++)
                foreach ((int a, int b) in new[] { (0, 1), (0, 2), (1, 3), (2, 4), (3, 4) }) Join(2 * a + s, 2 * b + s);
            Join(6, 9);
            Join(8, 7);
            if (thirdRoad) Join(8, 9);
            model.SetGraph(zones, links);
            staff.KnownEnemyPower = KnownEnemyPower;

            (WarGroupTemplate, int)[] strong =
            {
                (WarGroupTemplate.Armor, 3), (WarGroupTemplate.Mechanized, 3), (WarGroupTemplate.Mechanized, 4), (WarGroupTemplate.AssaultRecon, 4),
                (WarGroupTemplate.Armor, 1), (WarGroupTemplate.Mechanized, 2), (WarGroupTemplate.Armor, 0), (WarGroupTemplate.FireSupport, 1),
                (WarGroupTemplate.AirDefense, 0), (WarGroupTemplate.Logistics, 0),
            };
            (WarGroupTemplate, int)[] weak =
            {
                (WarGroupTemplate.Armor, 3), (WarGroupTemplate.Mechanized, 4), (WarGroupTemplate.AssaultRecon, 4), (WarGroupTemplate.Armor, 1),
                (WarGroupTemplate.Mechanized, 2), (WarGroupTemplate.Mechanized, 0), (WarGroupTemplate.FireSupport, 1), (WarGroupTemplate.AirDefense, 0),
                (WarGroupTemplate.Logistics, 0),
            };
            foreach (byte side in new[] { westSide, eastSide })
            {
                int raised = 0;
                float sign = side == westSide ? -1f : 1f;
                foreach ((WarGroupTemplate template, int town) in side == westSide || equal ? strong : weak)
                {
                    Raise(side, template, sign * (half[town].X + 300f + 250f * raised + 1200f * MathF.Sin(start * (raised + 1f))),
                        sign * (half[town].Z + 200f * raised + 1200f * MathF.Sin(start * (raised + 3.7f))));
                    raised++;
                }
            }
        }

        public void Play(float seconds)
        {
            while (model.GameTime < seconds)
            {
                Look();
                HoldTowns();
                model.BeginBatch();
                staff.Tick(model, step++ == 0 ? 0f : Dt);
                model.EndBatch();
                if (model.GameTime <= 0f) model.SetGameTime(0.01f);
                Watch();
                Refill();
                for (int i = 0; i < units.Count; i++) Drive(units[i], steer: (i + step) % 2 == 0);
                Fight();
            }
            foreach (Attack a in attacks) if (a.LaunchedAt >= 0f && a.EndedAt < 0f) sum.Running++;
        }

        public int Held(bool west)
        {
            int held = 0;
            foreach (Zone zone in model.Zones) if (zone.Owner == (west ? westSide : eastSide)) held++;
            return held;
        }

        // ---- The world -----------------------------------------------------------------------------------------

        private BattleGroup Raise(byte side, WarGroupTemplate template, float x, float z)
        {
            var ids = new int[10];
            for (int i = 0; i < ids.Length; i++) ids[i] = nextUnitId++;
            BattleGroup g = model.AutoAdoptCluster(side, ids, x, z, Nearest(x, z, side).Id, template);
            units.Add(new Unit
            {
                Group = g, Vehicles = ids.Length, X = x, Z = z,
                PowerEach = template switch
                {
                    WarGroupTemplate.Armor => 1f, WarGroupTemplate.Mechanized => 0.9f, WarGroupTemplate.AssaultRecon => 0.8f,
                    WarGroupTemplate.AirDefense => 0.7f, WarGroupTemplate.FireSupport => 0.5f, _ => 0.1f,
                },
                Told = (g.Mission, g.TargetZoneId, g.RoadId),
            });
            Publish(units[^1]);
            return g;
        }

        private static void Publish(Unit u)
        {
            u.Group.AliveCount = (int)MathF.Ceiling(u.Vehicles - 0.01f);
            u.Group.Power = MathF.Max(0f, u.Vehicles) * u.PowerEach;
            u.Group.X = u.X;
            u.Group.Z = u.Z;
        }

        private Zone Nearest(float x, float z, byte owner)
        {
            Zone best = null;
            foreach (Zone zone in model.Zones)
                if (zone.Owner == owner && (best == null || Metres(x, z, zone.X, zone.Z) < Metres(x, z, best.X, best.Z))) best = zone;
            return best;
        }

        private void Look()
        {
            foreach (Unit u in units)
                foreach (Unit other in units)
                    if (u.Group.Side != other.Group.Side && Metres(u.X, u.Z, other.X, other.Z) < SightM) u.SeenAt[other.Group.Side] = model.GameTime;
        }

        private float KnownEnemyPower(byte side, float x, float z, float radius)
        {
            float power = 0f;
            bool looked = false;
            foreach (Unit u in units)
            {
                float metres = Metres(u.X, u.Z, x, z);
                if (u.Group.Side == side) looked |= metres < SightM;
                else if (metres <= radius && model.GameTime - u.SeenAt[side] < 90f) power += u.Group.Power;
            }
            return looked || power > 0f ? power : float.NaN;
        }

        private void HoldTowns()
        {
            foreach (Zone zone in model.Zones)
            {
                float own = 15f, foes = 0f;
                foreach (Unit u in units)
                    if (Metres(u.X, u.Z, zone.X, zone.Z) <= 2500f)
                    {
                        if (u.Group.Side == zone.Owner) own += 6.3f * u.Group.Power;
                        else foes += 6.3f * u.Group.Power;
                    }
                model.UpdateZoneMetrics(zone.Id, 0.25f + 0.75f * own / (own + 12f) - 0.3f * foes / (foes + 12f), zone.Supply);
                if (zone.Kind == WarZoneKind.Airbase) continue;
                byte contender = foes >= 1.4f && foes - own > 0.2f * (foes + own) ? (byte)(3 - zone.Owner) : (byte)0;
                foreach (Unit u in units) u.Told = (u.Group.Mission, u.Group.TargetZoneId, u.Group.RoadId);
                if (!model.StepZoneCapture(zone.Id, contender, 1f, 0f, Dt)) continue;
                sum.Flips++;
                foreach (Unit u in units)
                {
                    if (u.Told == (u.Group.Mission, u.Group.TargetZoneId, u.Group.RoadId)) continue;
                    sum.MovedByFlips++;
                    if (u.Told.ZoneId != zone.Id && Array.IndexOf(zone.LinkIds, u.Told.RoadId) < 0) Foul($"the fall of {zone.Name} moves {u.Group.Name}, which has nothing to do with it");
                }
                foreach (Attack a in attacks)
                    if (a.Side == contender && a.LaunchedAt >= 0f && a.EndedAt < 0f && a.TargetId == zone.Id) a.Taken++;
            }
        }

        /// <summary>Four replacements a minute for the weakest group that is not in contact, and lost groups come back at home.</summary>
        private void Refill()
        {
            for (int i = units.Count - 1; i >= 0; i--)
                if (model.FindGroup(units[i].Group.Id) == null) units.RemoveAt(i);
            for (byte side = 1; side <= 2; side++)
            {
                Unit weakest = null;
                int groups = 0;
                foreach (Unit u in units)
                {
                    if (u.Group.Side != side) continue;
                    groups++;
                    if (u.Group.AliveCount is > 0 and < 9 && u.Group.Activity < WarGroupActivity.Fight &&
                        (weakest == null || u.Group.AliveCount < weakest.Group.AliveCount)) weakest = u;
                }
                if (model.GameTime >= refillAt[side])
                {
                    refillAt[side] = model.GameTime + 60f;
                    if (weakest != null)
                    {
                        weakest.Vehicles = MathF.Min(10f, weakest.Vehicles + 4f);
                        Publish(weakest);
                    }
                }
                if (groups < 10 && model.GameTime < raiseAt[side]) continue;
                raiseAt[side] = model.GameTime + 240f;
                foreach (Zone zone in model.Zones)
                {
                    if (groups >= 10 || zone.Kind != WarZoneKind.Airbase || zone.Owner != side) continue;
                    model.Assign(Raise(side, step % 2 == 0 ? WarGroupTemplate.Armor : WarGroupTemplate.Mechanized, zone.X, zone.Z), WarGroupMission.Reserve, zone.Id);
                }
            }
        }

        private void Fight()
        {
            foreach (Unit u in units)
            {
                if (u.Vehicles <= 0f) continue;
                Unit target = null;
                float nearest = 2200f;
                foreach (Unit foe in units)
                {
                    if (foe.Group.Side == u.Group.Side || foe.Vehicles <= 0f) continue;
                    float metres = Metres(u.X, u.Z, foe.X, foe.Z);
                    if (metres < nearest) (target, nearest) = (foe, metres);
                }
                if (target == null) continue;
                bool marching = u.Group.Activity is WarGroupActivity.March or WarGroupActivity.Withdraw;
                float cover = target.Group.Activity is WarGroupActivity.March or WarGroupActivity.Withdraw ? 1.3f : target.Attacking ? 1f : 0.8f;
                float aim = Math.Clamp((2200f - nearest) / 1400f, 0f, 1f);
                target.Vehicles -= 0.005f * u.Group.Power * (marching ? 0.5f : 1f) * cover * aim * aim * Dt;
            }
            foreach (Unit u in units) Publish(u);
        }

        // ---- The steerer ---------------------------------------------------------------------------------------

        private void Drive(Unit u, bool steer)
        {
            BattleGroup g = u.Group;
            if (g.AliveCount <= 0) return;
            float now = model.GameTime;
            if (steer) Steer(u, now);
            float toGo = Metres(u.X, u.Z, g.DestX, g.DestZ);
            float mps = g.Activity switch
            {
                WarGroupActivity.Fight when GroupTactics.HoldsGround(g.Activity, now - u.ActivityS, in u.Situation) => 0f,
                WarGroupActivity.Hold or WarGroupActivity.March or WarGroupActivity.Withdraw => 12f,
                _ => GroupTactics.PaceKmh(g.Activity) / 3.6f,
            };
            float way = MathF.Min(toGo, mps / RoadBend * Dt);
            if (!u.Arrived && toGo > 1f)
            {
                u.X += (g.DestX - u.X) / toGo * way;
                u.Z += (g.DestZ - u.Z) / toGo * way;
                toGo -= way;
            }
            if (u.HasOrder && !u.Arrived && toGo < 40f) (u.Arrived, u.ArrivedS) = (true, now);
            if (steer) g.ToGoM = u.Arrived ? 0f : toGo;
            Publish(u);
        }

        private void Steer(Unit u, float now)
        {
            BattleGroup g = u.Group;
            float foes = 0f, friends = 0f, foeM = float.PositiveInfinity;
            foreach (Unit other in units)
            {
                float metres = Metres(u.X, u.Z, other.X, other.Z);
                if (other == u || other.Vehicles <= 0f || metres > GroupTactics.AlertExitM) continue;
                if (other.Group.Side == g.Side)
                {
                    if (metres < 3500f) friends += other.Group.Power;
                    continue;
                }
                foes += other.Group.Power;
                foeM = MathF.Min(foeM, metres);
            }
            Zone refuge = model.HomeOf(g);
            bool away = g.Activity == WarGroupActivity.Withdraw || Metres(u.X, u.Z, refuge.X, refuge.Z) >= 1200f;
            if (u.Committed == 0 || (g.Activity == WarGroupActivity.Hold && now - u.ActivityS > GroupTactics.RefitMinS)) u.Committed = g.AliveCount;
            else if (g.Activity != WarGroupActivity.Withdraw) u.Committed = Math.Max(u.Committed, g.AliveCount);
            g.EnemyPower = foes;
            u.Situation = new GroupSituation
            {
                OwnPower = g.Power + friends, EnemyPower = foes, EnemyMeters = foeM, Alive01 = (float)g.AliveCount / u.Committed,
                Moving = !u.Arrived, Attacking = u.Attacking, MayWithdraw = away && g.Mission is WarGroupMission.Objective or WarGroupMission.Reserve,
                Stance = g.Stance,
            };
            WarGroupActivity next = GroupTactics.Next(g.Activity, now - u.ActivityS, in u.Situation);
            if (next != g.Activity)
            {
                if (g.Activity == WarGroupActivity.Withdraw) u.Committed = g.AliveCount;
                g.Activity = next;
                u.ActivityS = now;
            }
            if (next == WarGroupActivity.Withdraw) Go(u, refuge.X, refuge.Z, 0, 0f, attacking: false, beaten: true);
            else Follow(u, now);
        }

        private void Follow(Unit u, float now)
        {
            BattleGroup g = u.Group;
            model.TryGetZone(g.TargetZoneId, out Zone town);
            if (g.GoesIn && g.RoadId == 0)
            {
                Go(u, town.X, town.Z, g.Lane, 150f, attacking: true);
                return;
            }
            if (g.Mission != WarGroupMission.Objective || !model.LeadsAcross(g.RoadId, g.Side) || !WarAttackRules.IsCombat(g.Template))
            {
                Zone home = model.HomeOf(g);
                Go(u, home.X + 300f * MathF.Cos(g.Id * 2.4f), home.Z + 300f * MathF.Sin(g.Id * 2.4f), 0, 0f, attacking: false);
                return;
            }
            model.TryGetLink(g.RoadId, out Link road);
            Ends(road, g.Side, out Zone ours, out Zone theirs);
            float at = RoadGeometry.HoldM(road.LengthM);
            bool closing = false;
            if (town == theirs && !g.GoesIn && WarOrders.IsUnderWay(model, g.Side, theirs.Id))
            {
                // Whoever is further up the road already does not turn back to form up.
                float mine = RoadGeometry.ProjectOnRoad(null, ours.X, ours.Z, theirs.X, theirs.Z, u.X, u.Z, out float off) * road.LengthM;
                at = RoadGeometry.FormUpM(road.LengthM);
                if (off < 1500f) at = MathF.Max(at, MathF.Min(mine, road.LengthM - 1500f));
            }
            else if (town == theirs && g.GoesIn)
            {
                if (u.StormZoneId != town.Id) (u.StormZoneId, u.CloseIn) = (town.Id, false);
                else if (u.Arrived && u.Attacking && now - u.ArrivedS > 45f) u.CloseIn = true;
                closing = u.CloseIn;
                at = road.LengthM - 550f;
            }
            if (!g.GoesIn) u.StormZoneId = 0;
            (float x, float z) = closing ? (town.X, town.Z) : On(ours, theirs, road, at);
            Go(u, x, z, g.Lane, closing ? 150f : 500f, attacking: g.GoesIn, faceX: theirs.X - ours.X, faceZ: theirs.Z - ours.Z);
        }

        private void Go(Unit u, float x, float z, int lane, float laneM, bool attacking, float faceX = 0f, float faceZ = 1f, bool beaten = false)
        {
            u.Attacking = attacking;
            if (u.HasOrder && u.Lane == lane && Metres(x, z, u.FaceX, u.FaceZ) <= 120f) return;
            BattleGroup g = u.Group;
            float oldX = g.DestX - u.X, oldZ = g.DestZ - u.Z, metres = Metres(u.X, u.Z, x, z);
            (u.FaceX, u.FaceZ, u.Lane) = (x, z, lane);
            float length = MathF.Max(1f, Metres(0f, 0f, faceX, faceZ)), right = GroupTactics.Alternate(lane % 5) * laneM, back = lane / 5 * 1000f;
            x += (faceZ * right - faceX * back) / length;
            z -= (faceX * right + faceZ * back) / length;
            if (!beaten)
            {
                if (u.HasOrder && !u.Arrived && Metres(0f, 0f, oldX, oldZ) > 1000f && oldX * (x - u.X) + oldZ * (z - u.Z) < 0f) sum.TurnedRound++;
                // Whoever has lost their town goes to the nearest one left, however far that is.
                if (g.Mission != WarGroupMission.Reserve || g.TargetZoneId != Nearest(u.X, u.Z, g.Side).Id) sum.LongestM = MathF.Max(sum.LongestM, metres);
                if (sum.LongestM > 15000f) Foul($"{g.Name} is sent {metres:0} m away ({g.Mission} at {g.TargetZoneId} by road {g.RoadId})");
            }
            (u.HasOrder, u.Arrived, g.DestX, g.DestZ) = (true, false, x, z);
        }

        private static (float X, float Z) On(Zone ours, Zone theirs, Link road, float metres)
        {
            float share = Math.Clamp(metres / road.LengthM, 0.02f, 0.98f);
            return (ours.X + (theirs.X - ours.X) * share, ours.Z + (theirs.Z - ours.Z) * share);
        }

        private bool Ends(Link road, byte side, out Zone ours, out Zone theirs)
        {
            model.TryGetZone(road.ZoneA, out ours);
            model.TryGetZone(road.ZoneB, out theirs);
            if (ours.Owner != side) (ours, theirs) = (theirs, ours);
            return ours.Owner == side && theirs.Owner != side;
        }

        private static float Metres(float ax, float az, float bx, float bz) => MathF.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));

        // ---- The umpire ----------------------------------------------------------------------------------------

        private void Foul(string what) => throw new InvalidOperationException($"{model.GameTime / 60f:0.0} min: {what}");

        private void Watch()
        {
            float now = model.GameTime;
            sum.Group10Min += units.Count * Dt / 600f;
            var hasReserve = new bool[3];
            foreach (Unit u in units)
            {
                BattleGroup g = u.Group;
                if (g.AliveCount <= 0) continue;
                hasReserve[g.Side] |= g.Mission == WarGroupMission.Reserve && WarAttackRules.IsCombat(g.Template);
                var told = (g.Mission, g.TargetZoneId, g.RoadId);
                if (told != u.Told) sum.Orders++;
                u.Told = told;
            }
            for (int side = 1; side <= 2; side++) if (hasReserve[side]) reserveS += 0.5f * Dt;

            foreach (Offensive off in model.Offensives)
            {
                model.TryGetZone(WarGeneralAi.GetCurrentTargetZoneId(model, off), out Zone target);
                Attack a = attacks.Find(x => x.Id == off.Id);
                if (a == null)
                {
                    foreach (Attack old in attacks)
                        if (old.Failed && old.Side == off.Side && old.TargetId == target.Id && now - old.EndedAt < 300f)
                            Foul($"{target.Name} is attacked again after {now - old.EndedAt:0} s");
                    attacks.Add(a = new Attack { Id = off.Id, Side = off.Side, StagedAt = now });
                    sum.Staged++;
                }
                if (a.EndedAt >= 0f) continue;
                if (off.Phase > WarOffensivePhase.Attack)
                {
                    End(a, off.Phase == WarOffensivePhase.Exhausted);
                    continue;
                }
                a.TargetId = target.Id;
                float strength = 0f, nearestM = float.PositiveInfinity;
                foreach (Unit u in units)
                {
                    BattleGroup g = u.Group;
                    if (g.Side != off.Side || g.TargetZoneId != target.Id || g.Mission != WarGroupMission.Objective || g.AliveCount <= 0 ||
                        !WarAttackRules.IsCombat(g.Template) || g.Activity == WarGroupActivity.Withdraw ||
                        !(g.GoesIn || off.Phase == WarOffensivePhase.BuildUp)) continue;
                    strength += WarAttackRules.Strength(g);
                    nearestM = MathF.Min(nearestM, Metres(u.X, u.Z, target.X, target.Z));
                }
                if (strength <= 0f) Foul($"nobody takes part in the attack on {target.Name}");
                if (off.Phase == WarOffensivePhase.BuildUp) continue;
                if (a.Taken == 0) a.ClosestM = MathF.Min(a.ClosestM, nearestM);
                if (a.LaunchedAt >= 0f) continue;
                a.LaunchedAt = now;
                sum.Launched++;
                sum.StagedS += now - a.StagedAt;
                float known = KnownEnemyPower(off.Side, target.X, target.Z, 3000f);
                float odds = strength / MathF.Max(0.5f, float.IsNaN(known) ? WarAttackRules.DefendersOf(target) : known);
                if (odds < WarAttackRules.LeastOdds(WarAggressiveness.Balanced)) Foul($"{target.Name} is attacked with odds of {odds:0.00}");
                if (off.Assembled < (now - a.StagedAt < 90f ? WarAttackRules.AssembledShare : WarAttackRules.LateShare))
                    Foul($"{target.Name} is attacked with {off.Assembled:0.00} of the force after {now - a.StagedAt:0} s");
            }
            foreach (Attack a in attacks)
            {
                if (a.EndedAt >= 0f) continue;
                bool open = false;
                foreach (Offensive off in model.Offensives) open |= off.Id == a.Id;
                if (!open) End(a, failed: false);
            }
        }

        private void End(Attack a, bool failed)
        {
            (a.EndedAt, a.Failed) = (model.GameTime, failed);
            if (a.LaunchedAt < 0f) return;
            sum.FoughtS += a.EndedAt - a.LaunchedAt;
            if (a.Taken > 0) sum.Won++;
            else if (failed) sum.BrokenOff++;
            if (a.Taken > 0 || a.ClosestM <= 1000f) sum.Reached++;
        }
    }
}
