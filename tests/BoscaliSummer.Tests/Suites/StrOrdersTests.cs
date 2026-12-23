using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Theater.Domain.War;

namespace BoscaliSummer.Tests.Suites;

/// <summary>What a commander's order does, what it answers, and what the STR panel says about groups and fronts.</summary>
internal static class StrOrdersTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("STR orders and panel");

        TestRunner.Run("an order keeps the pace, the posture and the objective it does not name", () =>
        {
            var war = new War();
            Front front = war.Front(1);
            war.Order(new WarOrder { Side = 1, Verb = WarVerbKind.Aggressiveness, FrontId = front.Id, Aggressiveness = WarAggressiveness.Careful });
            war.Attack(front, 2);
            TestRunner.AssertEqual(WarAggressiveness.Careful, front.Aggressiveness, "an attack keeps the pace");

            war.Posture(front, WarPosture.Breakthrough);
            int operation = war.Model.Offensives[0].Id;
            TestRunner.AssertEqual(2, front.Directive.ObjectiveId, "a breakthrough keeps the objective");
            TestRunner.AssertEqual(WarAggressiveness.Rush, front.Aggressiveness, "a breakthrough hurries");
            TestRunner.AssertEqual(WarPriority.Main, front.Directive.Priority, "and is the main effort");

            war.Attack(front, 3);
            TestRunner.AssertEqual(WarPosture.Breakthrough, front.Posture, "a new objective keeps the breakthrough");
            TestRunner.AssertEqual(WarAggressiveness.Rush, front.Aggressiveness, "and its pace");
            TestRunner.AssertEqual(3, front.Directive.ObjectiveId, "new objective");
            TestRunner.Assert(war.Model.Offensives.Count == 1 && war.Model.Offensives[0].Id != operation, "one operation, for the new objective");

            WarDirective plan = front.Directive;
            plan.Support = WarSupport.Manual;
            war.Order(new WarOrder { Side = 1, Verb = WarVerbKind.Directive, FrontId = front.Id, Directive = plan, Aggressiveness = front.Aggressiveness });
            TestRunner.AssertEqual(WarPosture.Breakthrough, front.Posture, "a changed directive keeps the breakthrough");

            operation = war.Model.Offensives[0].Id;
            war.Posture(front, WarPosture.Advance);
            TestRunner.AssertEqual(WarAggressiveness.Balanced, front.Aggressiveness, "the hurry ends with the breakthrough");
            TestRunner.AssertEqual(3, front.Directive.ObjectiveId, "the objective stays");
            TestRunner.AssertEqual(operation, war.Model.Offensives[0].Id, "a change of pace does not start the attack again");

            war.Posture(front, WarPosture.Hold);
            TestRunner.Assert(front.Directive.Intent == WarIntent.Hold && front.Directive.ObjectiveId == 0 && war.Model.Offensives.Count == 0, "holding ends the attack");
            TestRunner.AssertEqual(WarAggressiveness.Balanced, front.Aggressiveness, "holding keeps the pace");
        });

        TestRunner.Run("the answer to an attack order names what it waits for", () =>
        {
            var war = new War();
            Front north = war.Front(1), south = war.Front(4);
            AssertStaging("Alpha Front · ADVANCE -> Bravo", war.Attack(north, 2), "begins");
            AssertStaging("ADVANCE -> Bravo", north.PlanSentence, "the front's own line leaves its name out");
            TestRunner.AssertEqual("Delta Front · ADVANCE -> Echo · NO ATTACK SLOT FREE", war.Attack(south, 5), "one attack at a time");

            war.Model.Offensives[0].Phase = WarOffensivePhase.Cooldown;
            TestRunner.AssertEqual("Alpha Front · ADVANCE -> Charlie · REGROUPING", war.Attack(north, 3), "after an attack");
            war.Ai.CancelOperation(war.Model, war.Model.Offensives[0]);
            TestRunner.AssertEqual("Alpha Front · ADVANCE -> Charlie", war.Posture(north, WarPosture.Advance), "begins with the next plan");

            war.Model.SetPool(1, new Pool(5f, 0f, 0f));
            TestRunner.AssertEqual("Delta Front · ADVANCE -> Echo · WAITING: WAR POOL", war.Attack(south, 5), "no money");
            war.Model.SetPool(1, new Pool(200f, 0f, 0f));
            war.Model.UpdateZoneMetrics(4, 0.8f, 0.1f);
            TestRunner.AssertEqual("Delta Front · ADVANCE -> Echo · WAITING: LOW SUPPLY", war.Attack(south, 5), "cut off");
            war.Model.UpdateZoneMetrics(4, 0.8f, 1f);
            war.Model.AddOrUpdateEffect(new Effect(9, "test:hq", WarEffectTargetKind.Front, south.Id, "plan", WarEffectOp.Freeze, 0f, 1000f));
            TestRunner.AssertEqual("Delta Front · ADVANCE -> Echo · WAITING: HQ FROZEN", war.Attack(south, 5), "no headquarters");

            TestRunner.AssertEqual("Alpha Front · FALL BACK", war.Posture(north, WarPosture.FallBack), "nothing to wait for");
            war.Model.FindGroup(101).AliveCount = 0;
            TestRunner.AssertEqual("Alpha Front · ADVANCE · WAITING: NO BATTLE GROUP", war.Posture(north, WarPosture.Advance), "nobody to attack with");
            war.Model.FindGroup(101).AliveCount = 11;
            TestRunner.AssertEqual("Alpha Front · MAIN EFFORT · BREAKTHROUGH · NO ATTACK SLOT FREE", war.Posture(north, WarPosture.Breakthrough), "main effort");
        });

        TestRunner.Run("an ordered attack takes the place of one the staff only prepares", () =>
        {
            var war = new War();
            Front north = war.Front(1), south = war.Front(4);
            war.Attack(north, 2);
            north.Directive = new WarDirective { Intent = WarIntent.Auto };
            war.Model.TryGetPool(1, out Pool before);
            AssertStaging("Delta Front · ADVANCE -> Echo", war.Attack(south, 5), "begins at once");
            war.Model.TryGetPool(1, out Pool after);
            TestRunner.AssertEqual(before.Balance, after.Balance, "with the money of the other");
            TestRunner.AssertEqual("1," + south.Id, war.Model.Offensives.Count + "," + war.Model.Offensives[0].FrontId, "still one at a time");
        });

        TestRunner.Run("groups sent along join the front and belong to the player", () =>
        {
            var war = new War();
            Front front = war.Front(1);
            for (int id = 1; id <= 3; id++)
                war.Model.UpsertGroup(new BattleGroup(id, (byte)(id == 3 ? 2 : 1), $"G{id}", WarGroupTemplate.Armor,
                    mission: WarGroupMission.Reserve, aliveCount: 9, maxCount: 11, isAutoAdopted: true));
            string answer = war.Order(new WarOrder { Side = 1, Verb = WarVerbKind.Offensive, FrontId = front.Id, ZoneId = 2, GroupIds = new[] { 1, 2, 3 } });
            AssertStaging("Alpha Front · 2 OF 3 GROUPS · ADVANCE -> Bravo", answer, "answer");
            BattleGroup sent = war.Model.FindGroup(1);
            TestRunner.Assert(sent.FrontId == front.Id && sent.Mission == WarGroupMission.Frontline, "on the front");
            TestRunner.Assert(!sent.IsAutoAdopted, "no longer the staff's");
            TestRunner.Assert(war.Model.FindGroup(3).FrontId == 0 && war.Model.FindGroup(3).IsAutoAdopted, "the enemy's group stays where it was");

            TestRunner.AssertEqual("2 of 3 groups: garrison at Delta. That battle group no longer exists",
                war.Cmd.CommandGroups(war.Model, 1, 1UL, true, new[] { 1, 2, 9 }, WarGroupMission.Garrison, 4, null).CausalSentence, "partly refused");
            TestRunner.AssertEqual("Bravo is not ours",
                war.Cmd.CommandGroups(war.Model, 1, 1UL, true, new[] { 1, 2 }, WarGroupMission.Garrison, 2, null).CausalSentence, "refused");
            TestRunner.AssertEqual("G1: hold fire",
                war.Cmd.CommandGroups(war.Model, 1, 1UL, true, new[] { 1 }, null, 0, WarGroupStance.HoldFire).CausalSentence, "stance");
        });

        TestRunner.Run("a refusal says what is wrong", () =>
        {
            var war = new War();
            Front front = war.Front(1);
            TestRunner.Assert(war.Cmd.DrawFrontLine(war.Model, 1, 1UL, true, 0, true, new[] { new WarPoint(-2000f, -500f), new WarPoint(-2000f, 500f) }).Accepted, "drawn");
            Front rear = null;
            foreach (Front f in war.Model.Fronts) if (f.Side == 1 && f.IsFallbackLine) rear = f;
            TestRunner.AssertEqual("A fallback line only holds. Attack from another front", war.Refused(rear.Id, 2), "fallback line");
            TestRunner.AssertEqual("Alpha is already ours", war.Refused(front.Id, 1), "own town");
            TestRunner.AssertEqual("Echo is out of reach for this front. An attack goes 3 objectives deep", war.Refused(front.Id, 5), "no road there");
            TestRunner.AssertEqual("Select a front first", war.Refused(0, 2), "no front");
            TestRunner.AssertEqual("That front no longer exists", war.Refused(99, 2), "front gone");
            TestRunner.AssertEqual("Only a line you drew can be deleted", war.Cmd.DeleteFrontLine(war.Model, 1, 1UL, true, front.Id).CausalSentence, "border");
        });

        TestRunner.Run("a refused front order takes no seat; the order that takes it says so once", () =>
        {
            var war = new War();
            war.Refused(war.Front(1).Id, 5);
            TestRunner.Assert(!war.Cmd.GetOrCreateSeat(1).HasPlayerSeat && !war.Ai.IsPlayerSeated(1), "refused");
            WarOrderResult took = war.Cmd.NoteSeatTaken(war.Cmd.ExecuteOrder(war.Model, war.Ai, 1UL, isSingleplayer: true,
                new WarOrder { Side = 1, Verb = WarVerbKind.Posture, FrontId = war.Front(1).Id, Posture = WarPosture.Hold }));
            TestRunner.Assert(took.CausalSentence.StartsWith("You now command your side (AI AUTO hands back) · ", StringComparison.Ordinal), took.CausalSentence);
            TestRunner.AssertEqual("next", war.Cmd.NoteSeatTaken(new WarOrderResult(true, "next")).CausalSentence, "once");
        });

        TestRunner.Run("an objective out of reach stays queued for a seated player and goes back to the staff without one", () =>
        {
            var war = new War();
            Front front = war.Front(1);
            string told = null;
            war.Ai.Notify = (side, text) => told = text;
            war.Ai.SetPlayerSeated(1, true);
            front.Directive = new WarDirective { Intent = WarIntent.Secure, ObjectiveId = 5 };
            war.Ai.Tick(war.Model, null, 1.5f);
            TestRunner.AssertEqual("QUEUED -> Echo: OUT OF REACH", front.PlanSentence, "seated");
            war.Ai.SetPlayerSeated(1, false);
            war.Ai.Tick(war.Model, null, 1.5f);
            TestRunner.Assert(front.Directive.Intent == WarIntent.Auto && told != null && told.Contains("Echo"), "released: " + told);
        });

        TestRunner.Run("a front that splits keeps the order to hold on both parts", () =>
        {
            var model = new WarModel();
            model.SetGraph(
                new[]
                {
                    new Zone(1, "North", WarZoneKind.Town, 0f, 0f, owner: 1), new Zone(2, "North over", WarZoneKind.Town, 6000f, 0f, owner: 2),
                    new Zone(3, "Middle", WarZoneKind.Town, 0f, 20000f, owner: 1),
                    new Zone(4, "South", WarZoneKind.Town, 0f, 40000f, owner: 1), new Zone(5, "South over", WarZoneKind.Town, 6000f, 40000f, owner: 2),
                },
                new[] { new Link(1, 1, 2), new Link(2, 3, 2), new Link(3, 3, 5), new Link(4, 4, 5) },
                gameTime: 10f);
            List<Front> Ours() { var own = new List<Front>(); foreach (Front f in model.Fronts) if (f.Side == 1) own.Add(f); return own; }
            TestRunner.AssertEqual(1, Ours().Count, "one front");
            Ours()[0].Directive = new WarDirective { Intent = WarIntent.Withdraw };
            model.SetZoneOwner(3, 2);
            TestRunner.AssertEqual(2, Ours().Count, "split");
            foreach (Front f in Ours()) TestRunner.AssertEqual(WarIntent.Withdraw, f.Directive.Intent, "both fall back");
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
            TestRunner.AssertEqual("PLAN PAUSED", Say(WarAttackWait.Paused), "paused");
            TestRunner.AssertEqual("ATTACKING", WarAttackText.Describe(WarOffensivePhase.Attack, WarAttackWait.None, 1f), "attack");
            TestRunner.AssertEqual("WAITING: HQ FROZEN", WarAttackText.Describe(WarOffensivePhase.Attack, WarAttackWait.HqFrozen, 1f), "an attack that is held up");
            TestRunner.AssertEqual("REGROUPING", WarAttackText.Describe(WarOffensivePhase.Exhausted, WarAttackWait.None, 1f), "after it");
        });

        TestRunner.Run("a front's strength is said in words, and only what is there", () =>
        {
            TestRunner.AssertEqual("NO GROUPS · DUG IN 57%", StrGeneralSeatModel.FrontForces(0, 0, 57), "an empty front");
            TestRunner.AssertEqual("1 GROUP · 1 UNIT", StrGeneralSeatModel.FrontForces(1, 1, 4), "singular, trench not worth a word");
            TestRunner.AssertEqual("5 GROUPS · 56 UNITS · DUG IN 100%", StrGeneralSeatModel.FrontForces(5, 56, 100), "a held front");
            TestRunner.AssertEqual("3 GROUPS", StrGeneralSeatModel.FrontForces(3, -1, 0), "units unknown");
        });

        TestRunner.Run("groups in contact come first, then the selected front, the others and the rear", () =>
        {
            WarSnapshotView snap = Snapshot(groups: new[]
            {
                Group(1, frontId: 0, mission: WarGroupMission.Garrison),
                Group(2, frontId: 0, mission: WarGroupMission.Reserve),
                Group(3, frontId: 7, activity: WarGroupActivity.March),
                Group(4, frontId: 2),
                Group(5, frontId: 5),
                Group(6, frontId: 7, activity: WarGroupActivity.Withdraw),
                Group(7, frontId: 5, activity: WarGroupActivity.Fight),
                Group(8, frontId: 5, side: 2, activity: WarGroupActivity.Fight),
                Group(9, frontId: 5, alive: 0),
            });
            var sorted = new List<WarGroupView>();
            StrGeneralSeatModel.CollectSideGroups(in snap, 1, 5, sorted);
            TestRunner.AssertEqual("7,6,5,4,3,2,1", string.Join(",", sorted.ConvertAll(g => g.Id)), "order");
        });

        TestRunner.Run("a group's line says where it belongs, what it does and where it goes", () =>
        {
            WarSnapshotView snap = Snapshot();
            string Line(WarGroupView g) => StrGeneralSeatModel.GroupLine(in snap, in g, StrGeneralSeatModel.KmToGo(in g));
            TestRunner.AssertEqual("FRONT #3 · MARCH → BRAVO 4 KM", Line(Group(1, frontId: 3, activity: WarGroupActivity.March, x: 1800f, destX: 5900f)), "march");
            TestRunner.AssertEqual("FRONT #3 · FALLING BACK → ALPHA 1 KM", Line(Group(1, frontId: 3, activity: WarGroupActivity.Withdraw, x: 800f, destX: 600f)), "withdraw");
            TestRunner.AssertEqual("FRONT #3 · IN CONTACT", Line(Group(1, frontId: 3, activity: WarGroupActivity.Fight, destX: 5900f)), "a fight has no destination");
            TestRunner.AssertEqual("GARRISON BRAVO · MARCH 4 KM", Line(Group(1, zone: 2, mission: WarGroupMission.Garrison, activity: WarGroupActivity.March, x: 1800f, destX: 5900f)), "the town is named once");
            TestRunner.AssertEqual("RESERVE · HOLDING", Line(Group(1, mission: WarGroupMission.Reserve, x: 1800f, destX: 5900f)), "stands");
        });

        TestRunner.Run("staff report: one line a front, most urgent first, quiet when nothing is up", () =>
        {
            var attack = new WarDirective { Intent = WarIntent.Secure, ObjectiveId = 2 };
            WarFrontView[] fronts =
            {
                Front(1, hq: 1, plan: attack), Front(2, hq: 4, plan: attack), Front(3, hq: 1), Front(4, hq: 4),
                Front(5, hq: 6, plan: attack, sentence: "QUEUED -> Bravo: NO ATTACK SLOT FREE"), Front(6, hq: 6, plan: attack, execute: false),
            };
            WarSnapshotView snap = Snapshot(
                fronts,
                new[]
                {
                    Group(1, frontId: 3, activity: WarGroupActivity.Withdraw), Group(2, frontId: 3, activity: WarGroupActivity.Withdraw),
                    Group(3, mission: WarGroupMission.Reserve), Group(4, mission: WarGroupMission.Reserve, alive: 3),
                },
                new[]
                {
                    new WarOffensiveView(1, 1, 1, WarOffensivePhase.BuildUp, 0f, 0f, false, new[] { 2 }, WarAttackWait.Assembling, 0.6f),
                    new WarOffensiveView(2, 1, 2, WarOffensivePhase.BuildUp, 0f, 0f, false, new[] { 2 }, WarAttackWait.Supply, 0.6f),
                },
                contested: 4);
            TestRunner.AssertEqual(
                "#2 DELTA UNDER ATTACK | #3 2 GROUPS FALLING BACK | #5 QUEUED → BRAVO: NO ATTACK SLOT FREE | #6 → BRAVO · PLAN PAUSED | #1 → BRAVO · STAGING 60% | #4 DELTA SUPPLY 20% | 1 RESERVE GROUP READY",
                Report(in snap, 1), "own report");

            WarOffensiveView[] attacking = { new WarOffensiveView(1, 1, 1, WarOffensivePhase.Attack, 0.5f, 0f, false, new[] { 2 }, WarAttackWait.None, 1f) };
            snap = Snapshot(new[] { Front(1, hq: 1, plan: attack) }, offensives: attacking);
            TestRunner.AssertEqual("#1 → BRAVO · ATTACKING", Report(in snap, 1), "under way");
            snap = Snapshot(new[] { Front(1, hq: 1, plan: attack) }, offensives: attacking, contested: 2);
            TestRunner.AssertEqual("#1 → BRAVO · CAPTURING", Report(in snap, 1), "nearly there");

            snap = Snapshot(new[] { Front(1, hq: 1), Front(2, hq: 1, plan: new WarDirective { Intent = WarIntent.Advance }, sentence: "ADVANCE") }, new[] { Group(1, frontId: 1) });
            TestRunner.AssertEqual(string.Empty, Report(in snap, 1), "nothing to report");
        });

        TestRunner.Run("a refresh of 48 unchanged groups allocates nothing", () =>
        {
            var groups = new WarGroupView[96];
            for (int i = 0; i < groups.Length; i++)
                groups[i] = Group(i + 1, side: (byte)(1 + i % 2), frontId: i % 5, activity: (WarGroupActivity)(i % 6), x: i * 100f, destX: 9000f);
            WarSnapshotView snap = Snapshot(new[] { Front(1, hq: 1), Front(2, hq: 4) }, groups);
            var scratch = new StrGeneralSeatScratch();
            void Refresh()
            {
                scratch.Fronts.Clear();
                for (int i = 0; i < snap.Fronts.Count; i++) scratch.Fronts.Add(snap.Fronts[i]);
                StrGeneralSeatModel.CollectSideGroups(in snap, 1, 1, scratch.Groups);
                StrStaffReport.Collect(in snap, 1, scratch.Fronts, scratch.Groups, scratch.Report);
            }
            Refresh();
            TestRunner.AssertEqual(48, scratch.Groups.Count, "all of them are listed");
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 20; i++) Refresh();
            TestRunner.AssertEqual(0L, GC.GetAllocatedBytesForCurrentThread() - before, "bytes");
        });

        TestRunner.EndSuite();
    }

    // The staff may know at once how much of the force is in place, so the share is left open.
    private static void AssertStaging(string plan, string actual, string label) =>
        TestRunner.Assert(actual.StartsWith(plan + " · STAGING", StringComparison.Ordinal), $"{label}: {actual}");

    /// <summary>Side 1 holds Alpha and Delta, side 2 holds Bravo with Charlie behind it, and Echo: two fronts a side, a group on each of ours.</summary>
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
                },
                new[] { new Link(1, 1, 2), new Link(2, 2, 3), new Link(3, 4, 5) },
                gameTime: 10f);
            Model.SetPool(1, new Pool(200f, 0f, 0f));
            foreach (int hq in new[] { 1, 4 })
                Model.UpsertGroup(new BattleGroup(100 + hq, 1, "Guard", WarGroupTemplate.Armor, frontId: Front(hq).Id,
                    aliveCount: 11, maxCount: 11, z: hq == 4 ? 40000f : 0f));
            Model.SyncGroupLinksToFronts();
        }

        public Front Front(int hqZoneId)
        {
            foreach (Front f in Model.Fronts) if (f.Side == 1 && f.HqZoneId == hqZoneId) return f;
            throw new InvalidOperationException($"no front at zone {hqZoneId}");
        }

        public string Order(WarOrder order)
        {
            WarOrderResult r = Cmd.ExecuteOrder(Model, Ai, 1UL, isSingleplayer: true, order);
            TestRunner.Assert(r.Accepted, "refused: " + r.CausalSentence);
            return r.CausalSentence;
        }

        public string Attack(Front front, int zoneId) =>
            Order(new WarOrder { Side = 1, Verb = WarVerbKind.Offensive, FrontId = front.Id, ZoneId = zoneId });

        public string Posture(Front front, WarPosture posture) =>
            Order(new WarOrder { Side = 1, Verb = WarVerbKind.Posture, FrontId = front.Id, Posture = posture });

        public string Refused(int frontId, int zoneId)
        {
            WarOrderResult r = Cmd.ExecuteOrder(Model, Ai, 1UL, isSingleplayer: true,
                new WarOrder { Side = 1, Verb = WarVerbKind.Offensive, FrontId = frontId, ZoneId = zoneId });
            TestRunner.Assert(!r.Accepted, "accepted: " + r.CausalSentence);
            return r.CausalSentence;
        }
    }

    private static WarGroupView Group(
        int id, byte side = 1, int frontId = 0, int zone = 0, WarGroupMission mission = WarGroupMission.Frontline, int alive = 9,
        WarGroupActivity activity = WarGroupActivity.Hold, float x = 0f, float destX = 0f) =>
        new(id, side, "G" + id, WarGroupTemplate.Armor, frontId, 0, zone, mission, WarGroupStance.Balanced, 1f, alive, 11, x, 0f,
            activity: activity, destX: destX);

    private static WarFrontView Front(int id, int hq, WarDirective plan = default, string sentence = "HOLD", bool execute = true) =>
        new(id, id, 1, plan.Posture, 0, hq, WarAggressiveness.Balanced, sentence, 1, 0, directive: plan, executePlan: execute);

    private static WarSnapshotView Snapshot(
        WarFrontView[] fronts = null, WarGroupView[] groups = null, WarOffensiveView[] offensives = null, int contested = 0)
    {
        WarZoneView Town(int id, string name, float x, byte owner, float supply) =>
            new(id, name, WarZoneKind.Town, x, 0f, 500f, owner, (byte)(id == contested ? 3 - owner : 0), 0.5f, supply, id == contested ? 5f : 0f);
        return new WarSnapshotView(
            1, 1, 1, 0f,
            new[] { Town(1, "Alpha", 0f, 1, 1f), Town(2, "Bravo", 6000f, 2, 1f), Town(4, "Delta", 40000f, 1, 0.2f), Town(6, "Golf", 60000f, 1, 0.3f) },
            null, null, fronts, null, offensives, null, null, null, default, null, groups, null, null, null, null, null);
    }

    private static string Report(in WarSnapshotView snap, byte side)
    {
        var fronts = new List<WarFrontView>();
        var groups = new List<WarGroupView>();
        var lines = new List<StrReportLine>();
        StrGeneralSeatModel.CollectSideFronts(in snap, side, fronts);
        StrGeneralSeatModel.CollectSideGroups(in snap, side, 0, groups);
        StrStaffReport.Collect(in snap, side, fronts, groups, lines);
        var text = new List<string>();
        foreach (StrReportLine line in lines) text.Add(StrStaffReport.Format(in snap, in line));
        return string.Join(" | ", text);
    }
}
