using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Theater.Domain;

namespace BoscaliSummer.Tests.Suites;

/// <summary>What a commander's order about a town does, what it answers, and what the STR panel says about towns and groups.</summary>
internal static class StrOrdersTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("STR orders and panel");

        TestRunner.Run("an order about a town keeps the priority and the tempo it does not name", () =>
        {
            var war = new War();
            TestRunner.AssertEqual("Bravo: Careful · longer buildup, waits for favorable odds",
                war.Order(new WarOrder { Side = 1, Verb = WarVerbKind.Aggressiveness, ZoneId = 2, Aggressiveness = WarAggressiveness.Careful }), "tempo");
            TestRunner.AssertEqual("Bravo · MAIN EFFORT · AUTO", war.Priority(2, WarPriority.Main), "main effort");
            TestRunner.AssertEqual("Bravo · ATTACK · STAGING", war.Give(2, WarIntent.Secure), "attack");
            WarObjective bravo = war.Model.FindObjective(1, 2);
            TestRunner.AssertEqual("Careful,Main", bravo.Aggressiveness + "," + bravo.Directive.Priority, "both kept");

            int operation = war.Model.Offensives[0].Id;
            TestRunner.AssertEqual("Echo · MAIN EFFORT · AUTO", war.Priority(5, WarPriority.Main), "another main effort");
            TestRunner.AssertEqual("Secure,Normal", bravo.Directive.Intent + "," + bravo.Directive.Priority, "there is one a side, and the attack goes on");
            TestRunner.AssertEqual(operation, war.Model.Offensives[0].Id, "the same attack");
            TestRunner.AssertEqual("Echo · MAIN EFFORT OFF · AUTO", war.Priority(5, WarPriority.Normal), "off");

            TestRunner.AssertEqual("Bravo · LEFT ALONE", war.Give(2, WarIntent.Hold), "leave it alone");
            TestRunner.AssertEqual(0, war.Model.Offensives.Count, "that ends the attack");
            TestRunner.AssertEqual(WarAggressiveness.Careful, bravo.Aggressiveness, "the tempo is for the next one");

            TestRunner.AssertEqual("Alpha · HOLD", war.Give(1, WarIntent.Hold), "defend");
            TestRunner.AssertEqual("Alpha · WITHDRAW", war.Give(1, WarIntent.Withdraw), "withdraw");
            TestRunner.AssertEqual("Alpha · AUTO", war.Give(1, WarIntent.Auto), "the staff's again");
            TestRunner.Assert(!war.Model.FindObjective(1, 1).HasOrders, "no order left");
        });

        TestRunner.Run("the answer to an attack order names what it waits for", () =>
        {
            var war = new War();
            TestRunner.AssertEqual("Bravo · ATTACK · STAGING", war.Give(2, WarIntent.Secure), "begins");
            TestRunner.AssertEqual("Echo · ATTACK · NO ATTACK SLOT FREE", war.Give(5, WarIntent.Secure), "one attack at a time");
            war.Model.Offensives[0].Phase = WarOffensivePhase.Cooldown;
            TestRunner.AssertEqual("Bravo · ATTACK · REGROUPING", war.Give(2, WarIntent.Secure), "after an attack");
            war.Ai.CancelOperation(war.Model, war.Model.Offensives[0]);

            war.Model.SetPool(1, new Pool(5f, 0f, 0f));
            TestRunner.AssertEqual("Echo · ATTACK · WAITING: WAR POOL", war.Give(5, WarIntent.Secure), "no money");
            war.Model.SetPool(1, new Pool(200f, 0f, 0f));
            WarObjective echo = war.Model.FindObjective(1, 5);
            echo.FrozenUntilGameTime = 1000f;
            TestRunner.AssertEqual("Echo · ATTACK · WAITING: COMMANDER LOST", war.Give(5, WarIntent.Secure), "nobody to lead it");
            echo.FrozenUntilGameTime = 0f;
            war.Model.UpdateZoneMetrics(4, 0.8f, 0.1f);
            TestRunner.AssertEqual("Echo · ATTACK · WAITING: LOW SUPPLY", war.Give(5, WarIntent.Secure), "cut off");
            war.Give(5, WarIntent.Auto);

            war.Ai.CancelOperation(war.Model, war.Model.Offensives[0]);
            war.Model.FindGroup(101).AliveCount = 0;
            TestRunner.AssertEqual("Bravo · ATTACK · WAITING: NO BATTLE GROUP", war.Give(2, WarIntent.Secure), "nobody to attack with");
        });

        TestRunner.Run("an ordered attack takes the place of one the staff only prepares", () =>
        {
            var war = new War();
            war.Give(2, WarIntent.Secure);
            war.Model.FindObjective(1, 2).Directive = default;
            war.Model.TryGetPool(1, out Pool before);
            TestRunner.AssertEqual("Echo · ATTACK · STAGING", war.Give(5, WarIntent.Secure), "begins at once");
            war.Model.TryGetPool(1, out Pool after);
            TestRunner.AssertEqual(before.Balance, after.Balance, "with the money of the other");
            TestRunner.AssertEqual("1,5", war.Model.Offensives.Count + "," + war.Model.Offensives[0].GoalZoneId, "still one at a time");
        });

        TestRunner.Run("groups sent along join the attack and belong to the player", () =>
        {
            var war = new War();
            for (int id = 1; id <= 3; id++)
                war.Model.UpsertGroup(new BattleGroup(id, (byte)(id == 3 ? 2 : 1), $"G{id}", WarGroupTemplate.Armor,
                    mission: WarGroupMission.Reserve, aliveCount: 9, maxCount: 11, isAutoAdopted: true));
            TestRunner.AssertEqual("Bravo · 2 OF 3 GROUPS · ATTACK · STAGING", war.Give(2, WarIntent.Secure, new[] { 1, 2, 3 }), "answer");
            BattleGroup sent = war.Model.FindGroup(1);
            TestRunner.Assert(sent.TargetZoneId == 2 && sent.Mission == WarGroupMission.Objective, "on their way to the town");
            TestRunner.Assert(!sent.IsAutoAdopted, "no longer the staff's");
            TestRunner.Assert(war.Model.FindGroup(3).TargetZoneId == 0 && war.Model.FindGroup(3).IsAutoAdopted, "the enemy's group stays where it was");
            TestRunner.AssertEqual("Alpha · 1 GROUP · HOLD", war.Give(1, WarIntent.Hold, new[] { 1 }), "sent to a town of ours");

            string Command(int[] ids, WarGroupMission? mission, int town, WarGroupStance? stance = null) =>
                war.Cmd.CommandGroups(war.Model, 1, 1UL, true, ids, mission, town, stance).CausalSentence;
            TestRunner.AssertEqual("2 of 3 groups: garrison at Delta. That battle group no longer exists",
                Command(new[] { 1, 2, 9 }, WarGroupMission.Garrison, 4), "partly refused");
            TestRunner.AssertEqual("Bravo is not ours. Order an attack on it", Command(new[] { 1, 2 }, WarGroupMission.Garrison, 2), "refused");
            TestRunner.AssertEqual("That town does not exist", Command(new[] { 1 }, WarGroupMission.Garrison, 99), "no such town");
            TestRunner.AssertEqual("G1: reserve at Delta", Command(new[] { 1 }, WarGroupMission.Reserve, 0), "no town named: where it is at home");
            TestRunner.AssertEqual("G1: hold Alpha", Command(new[] { 1 }, WarGroupMission.Objective, 1), "hold");
            TestRunner.AssertEqual("G1: hold fire", Command(new[] { 1 }, null, 0, WarGroupStance.HoldFire), "stance");
            TestRunner.AssertEqual("Select a battle group", Command(Array.Empty<int>(), WarGroupMission.Reserve, 0), "nobody");
        });

        TestRunner.Run("a refusal says what is wrong", () =>
        {
            var war = new War();
            TestRunner.AssertEqual("Alpha is already ours", war.Refused(1, WarIntent.Secure), "own town");
            TestRunner.AssertEqual("Bravo is not ours", war.Refused(2, WarIntent.Withdraw), "enemy town");
            TestRunner.AssertEqual("Foxtrot is across the water. Order an air assault", war.Refused(6, WarIntent.Secure), "no road there");
            TestRunner.AssertEqual("Golf is out of reach. An attack goes 3 towns deep", war.Refused(7, WarIntent.Secure), "no way there");
            TestRunner.AssertEqual("Select an objective first", war.Refused(0, WarIntent.Secure), "no town");
            TestRunner.AssertEqual("That objective does not exist", war.Refused(99, WarIntent.Secure), "unknown town");
            TestRunner.AssertEqual("Alpha is ours. Tempo is for attacks", war.Cmd.ExecuteOrder(war.Model, war.Ai, 1UL, true,
                new WarOrder { Side = 1, Verb = WarVerbKind.Aggressiveness, ZoneId = 1, Aggressiveness = WarAggressiveness.Rush }).CausalSentence, "tempo");
        });

        TestRunner.Run("an attack across the water becomes an air assault by itself, but groups cannot be sent there", () =>
        {
            var war = new War();
            WarState.BindSeatAndOrders(() => 1, _ => default, () => default, () => default, _ => default,
                order => WarOrders.PreviewOrder(war.Model, war.Ai, order), _ => default);
            try
            {
                WarSnapshotView snap = war.Model.ToSnapshotView();
                bool ByAir(int town, int[] groups = null) => StrOrders.For(in snap, 1, town, WarIntent.Secure, groups).Directive.AirAssault;
                TestRunner.Assert(ByAir(6), "across the water");
                TestRunner.Assert(!ByAir(2), "there is a road");
                TestRunner.Assert(!ByAir(7), "no way there at all");
                TestRunner.Assert(!ByAir(6, new[] { 101 }), "vehicles do not fly");
                TestRunner.AssertEqual("Foxtrot · AIR ASSAULT · STAGING", war.Give(6, WarIntent.Secure), "answer");
            }
            finally
            {
                WarState.ClearBindings();
            }
        });

        TestRunner.Run("a refused order takes no seat; the order that takes it says so once", () =>
        {
            var war = new War();
            war.Refused(7, WarIntent.Secure);
            TestRunner.Assert(!war.Cmd.GetOrCreateSeat(1).HasPlayerSeat && !war.Ai.IsPlayerSeated(1), "refused");
            WarOrderResult took = war.Cmd.NoteSeatTaken(new WarOrderResult(true, war.Give(1, WarIntent.Hold)));
            TestRunner.AssertEqual("You now command your side (AI AUTO hands back) · Alpha · HOLD", took.CausalSentence, "the first order");
            TestRunner.AssertEqual("next", war.Cmd.NoteSeatTaken(new WarOrderResult(true, "next")).CausalSentence, "once");
        });

        TestRunner.Run("an attack that lost its way there stays queued for a seated player and is dropped without one", () =>
        {
            var war = new War();
            string told = null;
            war.Ai.Notify = (side, text) => told = side + " " + text;
            war.Model.SetPool(1, new Pool(5f, 0f, 0f));
            war.Give(5, WarIntent.Secure);
            war.Model.SetZoneOwner(4, 2);
            war.Ai.Tick(war.Model, 1.5f);
            TestRunner.AssertEqual("OUT OF REACH", war.Model.FindObjective(1, 5).PlanSentence, "seated");
            war.Ai.SetPlayerSeated(1, false);
            war.Ai.Tick(war.Model, 1.5f);
            TestRunner.Assert(war.Model.FindObjective(1, 5) == null, "nothing to do with it any more");
            TestRunner.AssertEqual("1 Our attack on Echo is dropped: out of reach", told, "the side hears of it");
        });

        TestRunner.Run("an order stays with its town whatever changes hands around it", () =>
        {
            var war = new War();
            war.Give(1, WarIntent.Hold);
            war.Give(5, WarIntent.Secure);
            int operation = war.Model.Offensives[0].Id;
            war.Model.SetZoneOwner(2, 1);
            TestRunner.AssertEqual(WarIntent.Hold, war.Model.FindObjective(1, 1).Directive.Intent, "a quiet town that was told to hold still does");
            TestRunner.AssertEqual(WarIntent.Secure, war.Model.FindObjective(1, 5).Directive.Intent, "the attack elsewhere");
            TestRunner.AssertEqual(operation, war.Model.Offensives[0].Id, "goes on");
            TestRunner.AssertEqual(WarObjectiveTask.Hold, war.Model.FindObjective(1, 2).Task, "the new town has to be held");
            TestRunner.AssertEqual(WarObjectiveTask.Seize, war.Model.FindObjective(1, 3).Task, "and the one behind it is in reach");

            war.Give(1, WarIntent.Withdraw);
            war.Model.SetZoneOwner(1, 2);
            TestRunner.Assert(!war.Model.FindObjective(1, 1).HasOrders, "a town that is lost takes its order along");
        });

        TestRunner.Run("attack wording moves in steps of 10 % and survives the trip as a byte", () =>
        {
            string Say(WarAttackWait wait, float assembled = 0f) => WarAttackText.Describe(WarOffensivePhase.BuildUp, wait, assembled);
            TestRunner.AssertEqual("STAGING 60%", Say(WarAttackWait.Assembling, 0.6f), "60 %");
            TestRunner.AssertEqual("STAGING 50%", Say(WarAttackWait.Assembling, 0.59f), "59 %");
            for (int tenths = 1; tenths <= 10; tenths++)
                TestRunner.AssertEqual($"STAGING {tenths}0%", Say(WarAttackWait.Assembling, (byte)MathF.Round(tenths * 25.5f) / 255f), "over the network");
            TestRunner.AssertEqual("STAGING", Say(WarAttackWait.None), "just begun");
            TestRunner.AssertEqual("WAITING: ODDS", Say(WarAttackWait.Odds, 0.9f), "odds");
            TestRunner.AssertEqual("WAITING: READINESS", Say(WarAttackWait.Readiness), "readiness");
            TestRunner.AssertEqual("WAITING: LOW SUPPLY", Say(WarAttackWait.Supply), "supply");
            TestRunner.AssertEqual("ATTACKING", WarAttackText.Describe(WarOffensivePhase.Attack, WarAttackWait.None, 1f), "attack");
            TestRunner.AssertEqual("WAITING: COMMANDER LOST", WarAttackText.Describe(WarOffensivePhase.Attack, WarAttackWait.CommanderLost, 1f), "an attack that is held up");
            TestRunner.AssertEqual("REGROUPING", WarAttackText.Describe(WarOffensivePhase.Exhausted, WarAttackWait.None, 1f), "after it");
        });

        TestRunner.Run("who stands at a town is said in words, and only what is known", () =>
        {
            string Forces(WarObjectiveView o) => StrGeneralSeatModel.Forces(in o);
            TestRunner.AssertEqual("NO GROUPS · DUG IN 57%", Forces(new WarObjectiveView(1, 1, WarObjectiveTask.Hold, entrench01: 0.57f)), "an empty town");
            TestRunner.AssertEqual("1 GROUP", Forces(new WarObjectiveView(1, 1, WarObjectiveTask.Hold, groupCount: 1, entrench01: 0.04f)), "singular, trench not worth a word");
            TestRunner.AssertEqual("5 GROUPS · ENEMY LIGHT · DUG IN 100%",
                Forces(new WarObjectiveView(1, 1, WarObjectiveTask.Hold, groupCount: 5, entrench01: 1f, enemyPower: 6.9f)), "a held town");
            TestRunner.AssertEqual("2 GROUPS · ENEMY STRONG", Forces(new WarObjectiveView(2, 1, WarObjectiveTask.Seize, groupCount: 2, enemyPower: 16f)), "a target");
            TestRunner.AssertEqual("NO GROUPS · ENEMY NOT SEEN", Forces(new WarObjectiveView(2, 1, WarObjectiveTask.Seize, entrench01: 0.5f)), "nobody has looked, and the trenches there are not ours alone");
        });

        TestRunner.Run("the objective list: the main effort first, then the most urgent, and only our own", () =>
        {
            WarObjectiveView[] objectives =
            {
                Hold(1), new WarObjectiveView(2, 1, WarObjectiveTask.Seize, planSentence: "STAGING"), Hold(4),
                Seize(5, new WarDirective { Intent = WarIntent.Secure, Priority = WarPriority.Main }), Hold(6, pressed: true), Seize(7),
                Seize(8, new WarDirective { Intent = WarIntent.Hold }), Hold(9, new WarDirective { Intent = WarIntent.Withdraw }),
                new WarObjectiveView(1, 2, WarObjectiveTask.Seize),
            };
            WarOffensiveView[] staging = { new WarOffensiveView(1, 1, WarOffensivePhase.BuildUp, 0f, 0f, false, new[] { 2 }, WarAttackWait.Assembling, 0.6f) };
            WarSnapshotView snap = Snapshot(objectives, offensives: staging, contested: 4);
            var rows = new List<StrObjectiveRow>();
            string List(in WarSnapshotView from)
            {
                StrGeneralSeatModel.CollectObjectives(in from, 1, rows);
                var text = new List<string>();
                foreach (StrObjectiveRow row in rows) text.Add(StrGeneralSeatModel.ZoneName(in from, row.View.ZoneId) + " " + row.Tag);
                return string.Join(" | ", text);
            }
            TestRunner.AssertEqual("Echo ATTACK ORDERED | Delta UNDER ATTACK | Foxtrot THREATENED | Bravo STAGING 60% | Alpha HOLD | Golf TARGET | India WITHDRAW | Hotel LEFT ALONE",
                List(in snap), "list");
            TestRunner.AssertEqual("6,5", StrGeneralSeatModel.PickObjective(rows, 6) + "," + StrGeneralSeatModel.PickObjective(rows, 99), "the picked one, else the first");

            WarObjectiveView[] target = { Seize(2) };
            WarOffensiveView[] attacking = { new WarOffensiveView(1, 1, WarOffensivePhase.Attack, 0.5f, 0f, false, new[] { 2, 7 }, WarAttackWait.None, 1f) };
            snap = Snapshot(target, offensives: attacking);
            TestRunner.AssertEqual("Bravo ATTACKING", List(in snap), "the first town on the way to the goal");
            snap = Snapshot(target, offensives: attacking, contested: 2);
            TestRunner.AssertEqual("Bravo CAPTURING", List(in snap), "nearly there");
            snap = Snapshot(new[] { new WarObjectiveView(2, 1, WarObjectiveTask.Seize, planSentence: WarAttackText.NextTarget) });
            TestRunner.AssertEqual("Bravo NEXT TARGET", List(in snap), "the staff's next choice");
        });

        TestRunner.Run("groups in contact come first, then the selected town's, the others and the rear", () =>
        {
            WarSnapshotView snap = Snapshot(groups: new[]
            {
                Group(1, mission: WarGroupMission.Garrison),
                Group(2, mission: WarGroupMission.Reserve),
                Group(3, town: 7, activity: WarGroupActivity.March),
                Group(4, town: 2),
                Group(5, town: 5),
                Group(6, town: 7, activity: WarGroupActivity.Withdraw),
                Group(7, town: 5, activity: WarGroupActivity.Fight),
                Group(8, town: 5, side: 2, activity: WarGroupActivity.Fight),
                Group(9, town: 5, alive: 0),
            });
            var sorted = new List<WarGroupView>();
            StrGeneralSeatModel.CollectSideGroups(in snap, 1, 5, sorted);
            TestRunner.AssertEqual("7,6,5,4,3,2,1", string.Join(",", sorted.ConvertAll(g => g.Id)), "order");
        });

        TestRunner.Run("a group's line says where it belongs, what it does and how far it has to go", () =>
        {
            WarSnapshotView snap = Snapshot();
            string Line(WarGroupView g) => StrGeneralSeatModel.GroupLine(in snap, in g, StrGeneralSeatModel.KmToGo(in g));
            TestRunner.AssertEqual("ATTACK BRAVO · MARCH 4 KM", Line(Group(1, town: 2, activity: WarGroupActivity.March, x: 1800f, destX: 5900f)), "march");
            TestRunner.AssertEqual("ALPHA · FALLING BACK 1 KM", Line(Group(1, town: 1, activity: WarGroupActivity.Withdraw, x: 800f, destX: 600f)), "withdraw");
            TestRunner.AssertEqual("ATTACK BRAVO · IN CONTACT", Line(Group(1, town: 2, activity: WarGroupActivity.Fight, destX: 5900f)), "a fight has no destination");
            TestRunner.AssertEqual("GARRISON ALPHA · MARCH 4 KM", Line(Group(1, town: 1, mission: WarGroupMission.Garrison, activity: WarGroupActivity.March, x: 1800f, destX: 5900f)), "garrison");
            TestRunner.AssertEqual("RESERVE · HOLDING", Line(Group(1, mission: WarGroupMission.Reserve, x: 1800f, destX: 5900f)), "stands");
            TestRunner.AssertEqual("ALPHA · DUG IN", Line(Group(1, town: 1, settled: true)), "in its position");
        });

        TestRunner.Run("staff report: what the list of towns does not show, and quiet when nothing is up", () =>
        {
            WarGroupView[] groups =
            {
                Group(1, town: 1, activity: WarGroupActivity.Withdraw), Group(2, town: 1, activity: WarGroupActivity.Withdraw),
                Group(3, mission: WarGroupMission.Reserve), Group(4, mission: WarGroupMission.Reserve, alive: 3),
            };
            WarSnapshotView snap = Snapshot(new[] { Hold(1), Hold(4), Hold(6), Seize(2) }, groups);
            TestRunner.AssertEqual("ALPHA · 2 GROUPS FALLING BACK | DELTA · SUPPLY 20% | 1 RESERVE GROUP READY", Report(in snap, 1), "the lowest supply only");
            snap = Snapshot(new[] { Hold(1, new WarDirective { Intent = WarIntent.Withdraw }) }, new[] { groups[0], groups[1] });
            TestRunner.AssertEqual(string.Empty, Report(in snap, 1), "a retreat that was ordered is no news");
            snap = Snapshot(new[] { Hold(1), Seize(2) }, new[] { Group(1, town: 1) });
            TestRunner.AssertEqual(string.Empty, Report(in snap, 1), "nothing to report");
        });

        TestRunner.Run("a refresh of 48 unchanged groups allocates nothing", () =>
        {
            var groups = new WarGroupView[96];
            for (int i = 0; i < groups.Length; i++)
                groups[i] = Group(i + 1, side: (byte)(1 + i % 2), town: i % 5, activity: (WarGroupActivity)(i % 6), x: i * 100f, destX: 9000f);
            WarSnapshotView snap = Snapshot(new[] { Hold(1), Hold(4), Seize(2), Seize(5) }, groups,
                new[] { new WarOffensiveView(1, 1, WarOffensivePhase.BuildUp, 0f, 0f, false, new[] { 2 }, WarAttackWait.Assembling, 0.6f) });
            var scratch = new StrGeneralSeatScratch();
            void Refresh()
            {
                StrGeneralSeatModel.CollectObjectives(in snap, 1, scratch.Objectives);
                StrGeneralSeatModel.CollectSideGroups(in snap, 1, 1, scratch.Groups);
                StrStaffReport.Collect(in snap, scratch.Objectives, scratch.Groups, scratch.Report);
            }
            Refresh();
            TestRunner.AssertEqual("4,48", scratch.Objectives.Count + "," + scratch.Groups.Count, "all of them are listed");
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 20; i++) Refresh();
            TestRunner.AssertEqual(0L, GC.GetAllocatedBytesForCurrentThread() - before, "bytes");
        });

        TestRunner.EndSuite();
    }

    /// <summary>
    /// Side 1 holds Alpha and Delta with a group of the staff in front of each, side 2 Bravo with Charlie behind it and
    /// Echo. Foxtrot lies across the water from Delta, and nothing leads to Golf.
    /// </summary>
    private sealed class War
    {
        public readonly WarModel Model = new WarModel();
        public readonly WarGeneralAi Ai = new WarGeneralAi { BuildUpDurationS = 20f };
        public readonly WarCommandController Cmd = new WarCommandController();

        public War()
        {
            Model.SetGraph(
                new[]
                {
                    new Zone(1, "Alpha", WarZoneKind.Airbase, 0f, 0f, owner: 1, strength: 0.8f),
                    new Zone(2, "Bravo", WarZoneKind.Town, 6000f, 0f, owner: 2, strength: 0.4f),
                    new Zone(3, "Charlie", WarZoneKind.Airbase, 12000f, 0f, owner: 2, strength: 0.4f),
                    new Zone(4, "Delta", WarZoneKind.Airbase, 0f, 40000f, owner: 1, strength: 0.8f),
                    new Zone(5, "Echo", WarZoneKind.Airbase, 6000f, 40000f, owner: 2, strength: 0.4f),
                    new Zone(6, "Foxtrot", WarZoneKind.Town, 0f, 60000f, owner: 2, strength: 0.4f),
                    new Zone(7, "Golf", WarZoneKind.Town, 0f, 90000f, owner: 2, strength: 0.4f),
                },
                new[] { new Link(1, 1, 2), new Link(2, 2, 3), new Link(3, 4, 5), new Link(4, 4, 6, isSeaOrAirFallback: true) },
                gameTime: 10f);
            Model.SetPool(1, new Pool(200f, 0f, 0f));
            Guard(101, town: 1, road: 1, z: 0f);
            Guard(104, town: 4, road: 3, z: 40000f);
        }

        private void Guard(int id, int town, int road, float z)
        {
            var guard = new BattleGroup(id, 1, "Guard", WarGroupTemplate.Armor, aliveCount: 11, maxCount: 11, z: z, isAutoAdopted: true);
            Model.UpsertGroup(guard);
            Model.Assign(guard, WarGroupMission.Objective, town, road);
        }

        public string Order(WarOrder order)
        {
            WarOrderResult r = Cmd.ExecuteOrder(Model, Ai, 1UL, isSingleplayer: true, order);
            TestRunner.Assert(r.Accepted, "refused: " + r.CausalSentence);
            return r.CausalSentence;
        }

        public string Give(int zoneId, WarIntent intent, int[] groupIds = null) =>
            Order(StrOrders.For(Model.ToSnapshotView(), 1, zoneId, intent, groupIds));

        public string Priority(int zoneId, WarPriority priority) =>
            Order(StrOrders.Priority(Model.ToSnapshotView(), 1, zoneId, priority));

        public string Refused(int zoneId, WarIntent intent)
        {
            WarOrderResult r = Cmd.ExecuteOrder(Model, Ai, 1UL, isSingleplayer: true, StrOrders.For(Model.ToSnapshotView(), 1, zoneId, intent));
            TestRunner.Assert(!r.Accepted, "accepted: " + r.CausalSentence);
            return r.CausalSentence;
        }
    }

    private static WarGroupView Group(
        int id, byte side = 1, int town = 0, WarGroupMission mission = WarGroupMission.Objective, int alive = 9,
        WarGroupActivity activity = WarGroupActivity.Hold, float x = 0f, float destX = 0f, bool settled = false) =>
        new(id, side, "G" + id, WarGroupTemplate.Armor, town, mission, WarGroupStance.Balanced, 1f, alive, 11, x, 0f,
            isSettledHold: settled, activity: activity, destX: destX);

    private static WarObjectiveView Hold(int town, WarDirective order = default, bool pressed = false) =>
        new(town, 1, WarObjectiveTask.Hold, order, pressed: pressed);

    private static WarObjectiveView Seize(int town, WarDirective order = default) => new(town, 1, WarObjectiveTask.Seize, order);

    private static WarSnapshotView Snapshot(
        WarObjectiveView[] objectives = null, WarGroupView[] groups = null, WarOffensiveView[] offensives = null, int contested = 0)
    {
        WarZoneView Town(int id, string name, float x, byte owner, float supply = 1f) =>
            new(id, name, WarZoneKind.Town, x, 0f, 500f, owner, (byte)(id == contested ? 3 - owner : 0), 0.5f, supply, id == contested ? 5f : 0f);
        return new WarSnapshotView(
            1, 1, 1, 0f,
            new[]
            {
                Town(1, "Alpha", 0f, 1), Town(2, "Bravo", 6000f, 2), Town(4, "Delta", 40000f, 1, 0.2f), Town(5, "Echo", 46000f, 2),
                Town(6, "Foxtrot", 60000f, 1, 0.3f), Town(7, "Golf", 66000f, 2), Town(8, "Hotel", 72000f, 2), Town(9, "India", 78000f, 1),
            },
            null, objectives, offensives, groups: groups);
    }

    private static string Report(in WarSnapshotView snap, byte side)
    {
        var objectives = new List<StrObjectiveRow>();
        var groups = new List<WarGroupView>();
        var lines = new List<StrReportLine>();
        StrGeneralSeatModel.CollectObjectives(in snap, side, objectives);
        StrGeneralSeatModel.CollectSideGroups(in snap, side, 0, groups);
        StrStaffReport.Collect(in snap, objectives, groups, lines);
        var text = new List<string>();
        foreach (StrReportLine line in lines) text.Add(StrStaffReport.Format(in snap, in line));
        return string.Join(" | ", text);
    }
}
