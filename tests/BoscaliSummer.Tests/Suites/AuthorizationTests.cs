using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Support.Domain;
using BoscaliSummer.Features.Wing.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class AuthorizationTests
{
    private sealed class Flat : IOpsGround
    {
        public bool TryHeight(float x, float z, out float y)
        {
            y = 0f;
            return true;
        }
    }

    public static void Run()
    {
        TestRunner.BeginSuite("11c. OPS Authorizations, Base Paths & Skill Perks");

        TestRunner.Run("AuthorizationCatalog: 3 lanes x 6 grades, stable ids, grade 1 free, clearance then mastery", () =>
        {
            TestRunner.AssertEqual(18, AuthorizationCatalog.All.Length, "18 authorizations");
            var names = new HashSet<string>();
            for (int i = 0; i < AuthorizationCatalog.All.Length; i++)
            {
                AuthorizationDef a = AuthorizationCatalog.All[i];
                TestRunner.AssertEqual((byte)i, a.Id, "ids run in order");
                TestRunner.AssertEqual(i / 6, (int)a.LaneId, $"{a.Name} lane");
                TestRunner.AssertEqual(i % 6 + 1, (int)a.Grade, $"{a.Name} grade");
                TestRunner.AssertEqual(AuthorizationCatalog.Lanes[i / 6], a.Lane, $"{a.Name} lane word");
                TestRunner.AssertEqual(a.Grade == 1 ? 0 : 1, (int)a.Cost, $"{a.Name} costs a pick except grade 1");
                TestRunner.Assert(!string.IsNullOrEmpty(a.Name) && !string.IsNullOrEmpty(a.Description) && !string.IsNullOrEmpty(a.Icon), $"{a.Name} is described");
                TestRunner.Assert(names.Add(a.Name), $"{a.Name} is unique");
                TestRunner.AssertEqual(a.Grade <= AuthorizationCatalog.ClearedGrades, a.IsClearance, $"{a.Name}: grades 1-3 clear a tier, 4-6 are mastery");
                if (a.IsClearance) TestRunner.AssertNear(a.Grade, a.Effect.Amount, 1e-6f, $"{a.Name} clears the tier of its grade");
                TestRunner.AssertEqual(i, AuthorizationCatalog.IdOf(a.LaneId, a.Grade), "IdOf inverts the layout");
                byte want = a.Grade == 1 ? AuthorizationCatalog.NoPrerequisite : (byte)(i - 1);
                TestRunner.AssertEqual(want, AuthorizationCatalog.PrerequisiteOf(a.Id), $"{a.Name} follows the grade before it");
            }

            // The names and slots are what players and saved picks know them by.
            TestRunner.AssertEqual("RECON PASS", AuthorizationCatalog.All[0].Name, "id 0");
            TestRunner.AssertEqual("4TH MODULE SLOT", AuthorizationCatalog.All[5].Name, "id 5");
            TestRunner.AssertEqual("ELINT SWEEP", AuthorizationCatalog.All[6].Name, "id 6");
            TestRunner.AssertEqual("EMP", AuthorizationCatalog.All[11].Name, "id 11");
            TestRunner.AssertEqual("JTAC LASE", AuthorizationCatalog.All[12].Name, "id 12");
            TestRunner.AssertEqual("TIER ONE", AuthorizationCatalog.All[17].Name, "id 17");

            int slots = 0;
            for (int i = 0; i < AuthorizationCatalog.All.Length; i++) if (AuthorizationCatalog.All[i].Effect.Kind == AuthEffectKind.Slot) slots++;
            TestRunner.AssertEqual(1, slots, "one authorization adds a module slot");
        });

        TestRunner.Run("AuthorizationCatalog text: each clearance names the module it clears, each mastery states its number", () =>
        {
            WarOpsFamily[] families = { WarOpsFamily.Space, WarOpsFamily.Cyber, WarOpsFamily.Sof };
            for (int lane = 0; lane < 3; lane++)
            {
                for (int grade = 1; grade <= 3; grade++)
                {
                    string module = OpsDoctrine.Def(OpsDoctrine.Branch(families[lane], grade)).Name;
                    AuthorizationDef a = AuthorizationCatalog.Get((AuthLane)lane, grade);
                    TestRunner.Assert(a.Description.StartsWith("CLEARS " + module + ":", StringComparison.Ordinal),
                        $"{a.Name} clears the {module}: \"{a.Description}\"");
                    TestRunner.AssertEqual("TIER " + grade, a.Tag, $"{a.Name} tag");
                }
                for (int grade = 4; grade <= 6; grade++)
                {
                    AuthorizationDef a = AuthorizationCatalog.Get((AuthLane)lane, grade);
                    int pct = (int)MathF.Round(a.Effect.Amount * 100f);
                    string number = a.Effect.Kind == AuthEffectKind.Slot ? "1 more module" : pct + "%";
                    TestRunner.Assert(a.Description.Contains(number, StringComparison.Ordinal), $"{a.Name} states {number}: \"{a.Description}\"");
                    if (a.Effect.Kind == AuthEffectKind.Cost)
                    {
                        TestRunner.Assert(a.Description.Contains("% less OP.", StringComparison.Ordinal),
                            $"{a.Name} states OP discount: \"{a.Description}\"");
                        TestRunner.Assert(!a.Description.Contains("Pool", StringComparison.OrdinalIgnoreCase),
                            $"{a.Name} does not mention Pool: \"{a.Description}\"");
                    }
                    TestRunner.AssertEqual(grade == 6 ? "CAPSTONE" : "MASTERY", a.Tag, $"{a.Name} tag");
                }
            }
        });

        TestRunner.Run("AuthorizationState keeps the saved pick bits: grade 1 free, picks follow the chain and spend points", () =>
        {
            var s = new AuthorizationState();
            TestRunner.AssertEqual(1, s.GradeOf("SPACE"), "grade 1 is held from the start");
            TestRunner.AssertEqual(0, s.SpentPoints, "nothing spent");
            TestRunner.Assert(!s.CanUnlock(2, 5), "OVERWATCH needs SAT CAMERA first");
            TestRunner.AssertEqual(AuthorizationView.BlockGrade, s.BlockOf(2, 5), "blocked by the grade before it");
            TestRunner.AssertEqual(AuthorizationView.BlockPoints, s.BlockOf(1, 0), "blocked by having no pick");
            TestRunner.Assert(s.TryUnlock(1, 1), "SAT CAMERA with one pick");
            TestRunner.AssertEqual(2u, s.Mask, "pick id 1 is bit 1");
            TestRunner.AssertEqual(2, s.GradeOf("SPACE"), "space grade 2");
            TestRunner.AssertEqual(1, s.GradeOf("CYBER"), "lanes are separate");
            TestRunner.Assert(!s.TryUnlock(2, 1), "the only pick is spent");
            TestRunner.Assert(s.TryUnlock(2, 2), "OVERWATCH with two picks earned");
            TestRunner.AssertEqual(6u, s.Mask, "bits 1 and 2");
            TestRunner.AssertEqual(2, s.SpentPoints, "two picks spent");
            TestRunner.AssertEqual(0, s.AvailablePoints(2), "none left");

            // A mask saved before the rename still reads the same.
            var saved = new AuthorizationState((1u << 7) | (1u << 8) | (1u << 12));
            TestRunner.AssertEqual(3, saved.GradeOf("CYBER"), "DECOY BARRAGE and RADAR BLIND");
            TestRunner.AssertEqual(1, saved.GradeOf("SOF"), "JTAC LASE is the free grade, bit 12 adds nothing");
            TestRunner.Assert(!new AuthorizationState().ForceUnlock(200), "an unknown id is refused");

            TestRunner.AssertEqual(1, AuthorizationPoints.Earned(250, 250, 7), "first pick at 250");
            TestRunner.AssertEqual(1, AuthorizationPoints.Earned(749, 250, 7), "second pick costs 500 more");
            TestRunner.AssertEqual(2, AuthorizationPoints.Earned(750, 250, 7), "second pick at 750");
            TestRunner.AssertEqual(6, AuthorizationPoints.Earned(5250, 250, 7), "six picks at 5250");
            TestRunner.AssertEqual(6, AuthorizationPoints.Earned(1000000, 250, 7), "score picks stop at six");
            TestRunner.AssertEqual(6, AuthorizationPoints.EarnedForPilot(2000, 500, 250, 7, 3), "three by score, three bonus picks");
            TestRunner.AssertEqual(250, AuthorizationPoints.RemainingToNext(0, 250), "score to the first pick");
        });

        TestRunner.Run("OpsAuthority clearance: lane grades clear tiers 1-3, Fires is never gated, reasons name the authorization", () =>
        {
            OpsAuthority novice = OpsAuthority.Novice;
            TestRunner.Assert(novice.Clears(WarOpsFamily.Space, 1) && novice.Clears(WarOpsFamily.Cyber, 1) && novice.Clears(WarOpsFamily.Sof, 1), "tier 1 is free");
            TestRunner.Assert(!novice.Clears(WarOpsFamily.Space, 2) && !novice.Clears(WarOpsFamily.Cyber, 3) && !novice.Clears(WarOpsFamily.Sof, 2), "higher tiers need picks");
            for (int tier = 1; tier <= 3; tier++) TestRunner.Assert(novice.Clears(WarOpsFamily.Fires, tier), $"Fires tier {tier} has no lane");
            TestRunner.AssertEqual("Needs SAT CAMERA (SPACE 2)", novice.LockReason(WarOpsFamily.Space, 2), "space tier 2");
            TestRunner.AssertEqual("Needs RADAR BLIND (CYBER 3)", novice.LockReason(WarOpsFamily.Cyber, 3), "cyber tier 3");
            TestRunner.AssertEqual("Needs RECON TEAM (SOF 2)", novice.LockReason(WarOpsFamily.Sof, 2), "sof tier 2");
            TestRunner.AssertEqual(string.Empty, novice.LockReason(WarOpsFamily.Space, 1), "a cleared tier has no reason");
            TestRunner.AssertEqual(string.Empty, novice.LockReason(WarOpsFamily.Fires, 3), "Fires has no reason");

            OpsAuthority mixed = OpsAuthority.Of(2, 1, 3);
            TestRunner.Assert(mixed.Clears(WarOpsFamily.Space, 2) && !mixed.Clears(WarOpsFamily.Space, 3), "space 2");
            TestRunner.Assert(!mixed.Clears(WarOpsFamily.Cyber, 2), "cyber 1");
            TestRunner.Assert(mixed.Clears(WarOpsFamily.Sof, 3), "sof 3");
            TestRunner.AssertEqual("SPACE 2 · CYBER 1 · SOF 3", mixed.Summary, "summary line");

            for (int tier = 1; tier <= 3; tier++)
            {
                TestRunner.Assert(OpsAuthority.Cleared.Clears(WarOpsFamily.Space, tier) && OpsAuthority.Cleared.Clears(WarOpsFamily.Cyber, tier) &&
                    OpsAuthority.Cleared.Clears(WarOpsFamily.Sof, tier), $"Cleared clears tier {tier}");
            }

            OpsAuthority clamped = OpsAuthority.Of(0, 9, -1);
            TestRunner.Assert(clamped.Space == 1 && clamped.Cyber == 6 && clamped.Sof == 1, "grades clamp to 1-6");
            TestRunner.Assert(ReferenceEquals(OpsAuthority.Of(2, 3, 4), OpsAuthority.Of(2, 3, 4)), "one shared instance per grade triple");
            TestRunner.Assert(ReferenceEquals(OpsAuthority.Of(3, 3, 3), OpsAuthority.Cleared), "Cleared is grades 3-3-3");
        });

        TestRunner.Run("Starfall needs SPACE 4, says so, and with progression off no mission is locked", () =>
        {
            TestRunner.Assert(OpsDefinitions.TryGetAction(WarOpsActionId.TungstenRod, out OpsActionDef heavy), "the rod is defined");
            OpsActionDef starfall = OpsOrders.Configure(heavy, 1);
            TestRunner.Assert(OpsAuthority.Cleared.Clears(heavy) && !OpsAuthority.Cleared.Clears(starfall), "SPACE 3 drops the heavy rod only");
            TestRunner.AssertEqual("Needs STARFALL (SPACE 4)", OpsAuthority.Cleared.LockReason(starfall), "the reason names it");
            TestRunner.Assert(OpsAuthority.Of(4, 1, 1).Clears(starfall), "SPACE 4 drops both");
            foreach (OpsActionDef def in OpsDefinitions.AllActions)
                for (byte mode = 0; mode < 2; mode++)
                    if (OpsOrders.Valid(def.ActionId, mode))
                        TestRunner.Assert(OpsAuthority.Open.Clears(OpsOrders.Configure(def, mode)), $"{def.Label} mode {mode} is open");
        });

        TestRunner.Run("OpsAuthority mastery: grades 4-6 stack per lane, never leak across lanes, Fires has none", () =>
        {
            foreach (OpsAuthority plain in new[] { OpsAuthority.Cleared, OpsAuthority.Novice, OpsAuthority.Of(1, 1, 3) })
            {
                for (int f = 0; f < 4; f++) AssertFactors(plain, (WarOpsFamily)f, 1f, 1f, 1f, 1f);
                TestRunner.AssertEqual(0, plain.ExtraSlots, "no extra slots without mastery");
            }

            AssertFactors(OpsAuthority.Of(4, 1, 1), WarOpsFamily.Space, cost: 1f, cooldown: 0.8f, range: 1f, duration: 1f);
            AssertFactors(OpsAuthority.Of(5, 1, 1), WarOpsFamily.Space, cost: 1f, cooldown: 0.8f, range: 1f, duration: 1.3f);
            AssertFactors(OpsAuthority.Of(6, 1, 1), WarOpsFamily.Space, cost: 1f, cooldown: 0.8f, range: 1f, duration: 1.3f);
            TestRunner.AssertEqual(0, OpsAuthority.Of(5, 1, 1).ExtraSlots, "the slot comes with grade 6");
            TestRunner.AssertEqual(1, OpsAuthority.Of(6, 1, 1).ExtraSlots, "4TH MODULE SLOT");

            AssertFactors(OpsAuthority.Of(1, 4, 1), WarOpsFamily.Cyber, cost: 0.8f, cooldown: 1f, range: 1f, duration: 1f);
            AssertFactors(OpsAuthority.Of(1, 5, 1), WarOpsFamily.Cyber, cost: 0.8f, cooldown: 1f, range: 1f, duration: 1.3f);
            AssertFactors(OpsAuthority.Of(1, 6, 1), WarOpsFamily.Cyber, cost: 0.8f, cooldown: 1f, range: 1.4f, duration: 1.3f);

            AssertFactors(OpsAuthority.Of(1, 1, 4), WarOpsFamily.Sof, cost: 1f, cooldown: 0.8f, range: 1f, duration: 1f);
            AssertFactors(OpsAuthority.Of(1, 1, 5), WarOpsFamily.Sof, cost: 1f, cooldown: 0.8f, range: 1.25f, duration: 1f);
            AssertFactors(OpsAuthority.Of(1, 1, 6), WarOpsFamily.Sof, cost: 0.75f, cooldown: 0.8f, range: 1.25f, duration: 1f);

            // One lane's mastery touches no other lane, and Fires (no lane) never changes.
            AssertFactors(OpsAuthority.Of(6, 1, 1), WarOpsFamily.Cyber, 1f, 1f, 1f, 1f);
            AssertFactors(OpsAuthority.Of(1, 1, 6), WarOpsFamily.Space, 1f, 1f, 1f, 1f);
            AssertFactors(OpsAuthority.Maximum, WarOpsFamily.Fires, 1f, 1f, 1f, 1f);
            TestRunner.AssertEqual(1, OpsAuthority.Maximum.ExtraSlots, "the bypass holds every mastery");

            TestRunner.AssertEqual(string.Empty, OpsAuthority.Cleared.Mastery, "no mastery below grade 4");
            TestRunner.AssertEqual("STARFALL", OpsAuthority.Of(4, 1, 1).Mastery, "one held mastery");
            TestRunner.AssertEqual("STARFALL · ORBITAL ROD · 4TH MODULE SLOT · SIPHON · SAM NET DOWN · SABOTAGE STRIKE", OpsAuthority.Of(6, 5, 4).Mastery,
                "held mastery by lane, then grade");
        });

        TestRunner.Run("OpsAuthority with a command aircraft: X1.5 reach outside Space, cheaper and quicker calls, grades unchanged", () =>
        {
            OpsAuthority ground = OpsAuthority.Of(1, 6, 1), up = ground.WithC2();
            AssertFactors(up, WarOpsFamily.Fires, cost: 0.85f, cooldown: 0.8f, range: 1.5f, duration: 1f);
            AssertFactors(up, WarOpsFamily.Cyber, cost: 0.85f * 0.8f, cooldown: 0.8f, range: 1.5f * 1.4f, duration: 1.3f);
            AssertFactors(up, WarOpsFamily.Space, cost: 0.85f, cooldown: 0.8f, range: 1f, duration: 1f);
            TestRunner.Assert(up.C2Up && !ground.C2Up && up.Summary == ground.Summary && !up.Clears(WarOpsFamily.Space, 2), "the mast grants no tier");
            TestRunner.Assert(ReferenceEquals(up, ground.WithC2()) && ReferenceEquals(up, up.WithC2()) && !ReferenceEquals(up, ground), "one shared instance per state");
        });

        TestRunner.Run("OpsAuthority.Apply scales only the lane's missions and leaves the rest alone", () =>
        {
            TestRunner.Assert(OpsDefinitions.TryGetAction(WarOpsActionId.JamRadar, out OpsActionDef jam), "jam def");
            OpsActionDef best = OpsAuthority.Maximum.Apply(jam);
            TestRunner.AssertNear(jam.Cost * 0.8f, best.Cost, 1e-3f, "SIPHON: cyber missions cost 20% less");
            TestRunner.AssertNear(jam.DurationS * 1.3f, best.DurationS, 1e-3f, "SAM NET DOWN: they last 30% longer");
            TestRunner.AssertNear(jam.RangeM * 1.4f, best.RangeM, 1f, "EMP: they reach 40% farther");
            TestRunner.AssertNear(jam.CooldownS, best.CooldownS, 1e-3f, "no cyber cooldown mastery");
            TestRunner.AssertEqual(jam.ActionId, best.ActionId, "same mission");
            TestRunner.AssertEqual(jam.MinTier, best.MinTier, "same tier");
            TestRunner.AssertEqual(jam.EffectTag, best.EffectTag, "same effect");

            TestRunner.Assert(OpsDefinitions.TryGetAction(WarOpsActionId.Barrage, out OpsActionDef barrage), "barrage def");
            OpsActionDef same = OpsAuthority.Maximum.Apply(barrage);
            TestRunner.Assert(same.Cost == barrage.Cost && same.RangeM == barrage.RangeM && same.CooldownS == barrage.CooldownS && same.DurationS == barrage.DurationS,
                "Fires has no lane, so its missions are unchanged");
            OpsActionDef untouched = OpsAuthority.Novice.Apply(jam);
            TestRunner.Assert(untouched.Cost == jam.Cost && untouched.RangeM == jam.RangeM, "a novice runs missions as defined");

            TestRunner.Assert(OpsDefinitions.TryGetAction(WarOpsActionId.Lase, out OpsActionDef lase), "lase def");
            OpsActionDef raid = OpsAuthority.Of(1, 1, 5).Apply(lase);
            TestRunner.AssertNear(lase.RangeM * 1.25f, raid.RangeM, 1f, "DIRECT ACTION: the team reaches 25% farther");
            TestRunner.AssertNear(lase.CooldownS * 0.8f, raid.CooldownS, 1e-3f, "SABOTAGE STRIKE: and strikes again sooner");
        });

        TestRunner.Run("OpsDoctrine.CanBuild honours authorizations: tiers need their grade, Fires and the core are open, slots grow with mastery", () =>
        {
            Expect(1, Lv(0, 0, 0, 0, 0), OpsModule.GroundStation, OpsAuthority.Novice, true, "");
            Expect(1, Lv(0, 1, 0, 0, 0), OpsModule.TrackingArray, OpsAuthority.Novice, false, "Needs SAT CAMERA (SPACE 2)");
            Expect(1, Lv(0, 1, 0, 0, 0), OpsModule.TrackingArray, OpsAuthority.Of(2, 1, 1), true, "");
            Expect(1, Lv(0, 0, 1, 0, 0), OpsModule.NetworkCell, OpsAuthority.Novice, false, "Needs DECOY BARRAGE (CYBER 2)");
            Expect(1, Lv(0, 0, 0, 1, 0), OpsModule.AirCell, OpsAuthority.Novice, false, "Needs RECON TEAM (SOF 2)");
            Expect(1, Lv(1, 0, 0, 0, 0), OpsModule.FireDirection, OpsAuthority.Novice, true, "");
            Expect(2, Lv(0, 0, 0, 0, 0), OpsModule.LogisticsHub, OpsAuthority.Novice, false, "LOGISTICS HUB is built");

            // The structural rules answer before the authorization does.
            Expect(1, Lv(0, 2, 0, 0, 0), OpsModule.LaunchComplex, OpsAuthority.Novice, false, "Needs LOGISTICS HUB");
            Expect(2, Lv(0, 2, 0, 0, 0), OpsModule.LaunchComplex, OpsAuthority.Novice, false, "Needs OVERWATCH (SPACE 3)");
            Expect(2, Lv(0, 2, 0, 0, 0), OpsModule.LaunchComplex, OpsAuthority.Of(3, 1, 1), true, "");
            Expect(2, Lv(0, 0, 0, 0, 0), OpsModule.TrackingArray, OpsAuthority.Of(2, 1, 1), false, "Needs GROUND STATION");

            // No authority at all means every tier is cleared: the old rules stand.
            Expect(2, Lv(0, 2, 0, 0, 0), OpsModule.LaunchComplex, null, true, "");

            TestRunner.AssertEqual(7, OpsDoctrine.Slots(3, OpsAuthority.Cleared), "the fortified FOB holds 7");
            TestRunner.AssertEqual(8, OpsDoctrine.Slots(3, OpsAuthority.Of(6, 1, 1)), "4TH MODULE SLOT adds one");
            TestRunner.AssertEqual(0, OpsDoctrine.Slots(0, OpsAuthority.Maximum), "no core, no slots, whatever the mastery");
            TestRunner.AssertEqual(5, OpsDoctrine.Slots(2, null), "no authority is the plain slots");

            Expect(3, Lv(3, 2, 1, 1, 0), OpsModule.AirCell, OpsAuthority.Cleared, false, "All 7 slots used");
            Expect(3, Lv(3, 2, 1, 1, 0), OpsModule.AirCell, OpsAuthority.Of(6, 3, 2), true, "");
            Expect(3, Lv(3, 2, 1, 2, 0), OpsModule.NetworkCell, OpsAuthority.Of(6, 3, 3), false, "All 8 slots used");
            Expect(2, Lv(1, 1, 1, 1, 0), OpsModule.DataCenter, OpsAuthority.Of(6, 1, 1), false, "Needs NETWORK CELL");
        });

        TestRunner.Run("The skill line: three modules in order, counted in slots, hub for tier 3, never gated by a lane", () =>
        {
            OpsModule[] line = { OpsModule.AidStation, OpsModule.FlightSchool, OpsModule.TacticsCell };
            for (int level = 1; level <= 3; level++)
            {
                TestRunner.AssertEqual(line[level - 1], OpsDoctrine.SkillModule(level), $"skill level {level}");
                OpsModuleDef d = OpsDoctrine.Def(line[level - 1]);
                TestRunner.Assert(d.IsSkill && !d.IsCore && !d.IsOpsBranch && d.Level == level && d.Branch == OpsDoctrine.SkillBranch, $"{d.Name} is level {level} of the skill line");
                TestRunner.AssertEqual(OpsPath.Skill, d.Path, $"{d.Name} path");
                TestRunner.Assert(d.Cost > 0f && d.TruckKeys.Length > 0 && !string.IsNullOrEmpty(d.Role), $"{d.Name} has a cost, a truck and a role");
            }

            Expect(1, Lv(0, 0, 0, 0, 0), OpsModule.AidStation, OpsAuthority.Novice, true, "");
            Expect(1, Lv(0, 0, 0, 0, 0), OpsModule.FlightSchool, OpsAuthority.Novice, false, "Needs AID STATION");
            Expect(1, Lv(0, 0, 0, 0, 2), OpsModule.TacticsCell, OpsAuthority.Novice, false, "Needs LOGISTICS HUB");
            Expect(2, Lv(0, 0, 0, 0, 2), OpsModule.TacticsCell, OpsAuthority.Novice, true, "");
            Expect(1, Lv(1, 1, 1, 0, 0), OpsModule.AidStation, OpsAuthority.Novice, false, "No free slot: build LOGISTICS HUB");
            Expect(1, Lv(0, 0, 0, 0, 1), OpsModule.AidStation, OpsAuthority.Novice, false, "AID STATION is built");

            var state = new OpsDoctrineState(3, 1, 2, 3, 0, 5, 2);
            TestRunner.AssertEqual(2, state.LevelOf(OpsDoctrine.SkillBranch), "skill level");
            TestRunner.AssertEqual(1, state.LevelOf((int)WarOpsFamily.Fires), "fires level");
            TestRunner.AssertEqual(2, state.LevelOf((int)WarOpsFamily.Space), "space level");
            TestRunner.AssertEqual(3, state.LevelOf((int)WarOpsFamily.Cyber), "cyber level");
            TestRunner.AssertEqual(0, state.LevelOf(9), "no such line");
            TestRunner.AssertEqual(3, state.Branches, "three OPS branches stand");
            TestRunner.AssertEqual(0, new OpsDoctrineState(3, 0, 0, 0, 0, 3, 3).Branches, "the skill line runs no missions, so it is no branch");
            TestRunner.AssertNear(1f, OpsDoctrine.CooldownFactor(new OpsDoctrineState(3, 0, 0, 0, 0, 3, 3)), 1e-5f, "and earns no combined-arms bonus");
        });

        TestRunner.Run("Base paths partition the 24 modules: COMMAND 15, OPS 6, SKILL 3, each on one subpath", () =>
        {
            var count = new int[OpsPaths.Count];
            for (int m = 0; m < OpsDoctrine.ModuleCount; m++)
            {
                var module = (OpsModule)m;
                OpsModuleDef d = OpsDoctrine.Def(module);
                OpsPath path = OpsPaths.Of(module);
                count[(int)path]++;
                TestRunner.AssertEqual(path, OpsPaths.PathOf(OpsPaths.SubpathOf(module)), $"{module}: its subpath belongs to its path");
                bool listed = false;
                ReadOnlySpan<OpsSubpath> lines = OpsPaths.Subpaths(path);
                for (int i = 0; i < lines.Length; i++) listed |= lines[i] == d.Subpath;
                TestRunner.Assert(listed, $"{module}: {d.Subpath} is a line of {path}");

                OpsSubpath want = d.IsCore ? OpsSubpath.Strategic
                    : d.IsFortify ? OpsSubpath.Fortification
                    : d.IsSecurity ? OpsSubpath.Security
                    : d.IsSkill ? (d.Subpath == OpsSubpath.Wing ? OpsSubpath.Wing : OpsSubpath.Pilot)
                    : d.Family switch
                    {
                        WarOpsFamily.Fires => OpsSubpath.Artillery,
                        WarOpsFamily.Space => OpsSubpath.Space,
                        WarOpsFamily.Cyber => OpsSubpath.EwCyber,
                        _ => OpsSubpath.SpecOps,
                    };
                TestRunner.AssertEqual(want, d.Subpath, $"{module} subpath");
            }
            TestRunner.AssertEqual(15, count[(int)OpsPath.Command], "COMMAND: core track, Fires, SOF, Fortification, Security");
            TestRunner.AssertEqual(6, count[(int)OpsPath.Ops], "OPS: Space, Cyber");
            TestRunner.AssertEqual(3, count[(int)OpsPath.Skill], "SKILL: the skill line");
            for (int p = 0; p < OpsPaths.Count; p++) TestRunner.AssertEqual(count[p], OpsPaths.Capacity((OpsPath)p), $"{(OpsPath)p} capacity is its module count");

            var s = new OpsDoctrineState(2, 1, 3, 1, 2, 7, 1, 2, 1);
            TestRunner.AssertEqual(8, OpsPaths.Standing(OpsPath.Command, s), "core 2 + fires 1 + sof 2 + fortify 2 + security 1");
            TestRunner.AssertEqual(4, OpsPaths.Standing(OpsPath.Ops, s), "space 3 + cyber 1");
            TestRunner.AssertEqual(1, OpsPaths.Standing(OpsPath.Skill, s), "skill 1");
            TestRunner.AssertEqual("STRATEGIC 2 · FORTIFICATION 2 · SECURITY 1 · ARTILLERY 1 · SPEC OPS 2", OpsPaths.Lines(OpsPath.Command, in s), "command lines");
            TestRunner.AssertEqual("SPACE 3 · EW / CYBER 1", OpsPaths.Lines(OpsPath.Ops, in s), "ops lines");
            TestRunner.AssertEqual("1 of 3 buildings standing", OpsPaths.Lines(OpsPath.Skill, in s), "skill lines");
            TestRunner.AssertEqual("COMMAND", OpsPaths.Name(OpsPath.Command), "command name");
            TestRunner.AssertEqual("OPS", OpsPaths.Name(OpsPath.Ops), "ops name");
            TestRunner.AssertEqual("SKILL", OpsPaths.Name(OpsPath.Skill), "skill name");
            TestRunner.AssertEqual("EW / CYBER", OpsPaths.Name(OpsSubpath.EwCyber), "subpath name");
        });

        TestRunner.Run("Skill perks: each building grants its own, BasePerk mirrors the wing's PilotPerk, names agree", () =>
        {
            string[] baseNames = Enum.GetNames(typeof(BasePerk)), pilotNames = Enum.GetNames(typeof(PilotPerk));
            TestRunner.AssertEqual(pilotNames.Length, baseNames.Length, "one BasePerk per PilotPerk");
            for (int i = 0; i < pilotNames.Length; i++)
            {
                TestRunner.AssertEqual(pilotNames[i], baseNames[i], $"perk {i}");
                TestRunner.AssertEqual(i, (int)(BasePerk)i, $"BasePerk {baseNames[i]} keeps its ordinal");
                TestRunner.AssertEqual(PilotPerks.Name((PilotPerk)i), OpsSkillPerks.Name((BasePerk)i), $"{pilotNames[i]} display name");
            }

            uint seen = 0u;
            for (int m = 0; m < OpsDoctrine.ModuleCount; m++)
            {
                var module = (OpsModule)m;
                uint grants = OpsSkillPerks.Grants(module);
                if (!OpsDoctrine.Def(module).IsSkill) { TestRunner.AssertEqual(0u, grants, $"{module} grants nothing"); continue; }
                TestRunner.Assert(grants != 0u, $"{module} grants perks");
                TestRunner.AssertEqual(0u, seen & grants, $"{module} grants no perk another building does");
                seen |= grants;
            }
            TestRunner.AssertEqual(BaseBenefitState.Bit(BasePerk.Toughness) | BaseBenefitState.Bit(BasePerk.Commando), OpsSkillPerks.Grants(OpsModule.AidStation), "aid station");
            TestRunner.Assert(OpsSkillPerks.Has(OpsSkillPerks.Grants(OpsModule.FlightSchool), BasePerk.FastLearner), "flight school teaches fast");
            TestRunner.Assert(OpsSkillPerks.Has(OpsSkillPerks.Grants(OpsModule.TacticsCell), BasePerk.Countermeasures), "tactics cell has the countermeasures lesson");
            TestRunner.AssertEqual(0u, OpsSkillPerks.GrantedAtLevel(0), "no building, no perks");
            TestRunner.AssertEqual(OpsSkillPerks.Grants(OpsModule.AidStation), OpsSkillPerks.GrantedAtLevel(1), "one building");
            TestRunner.AssertEqual(OpsSkillPerks.Grants(OpsModule.AidStation) | OpsSkillPerks.Grants(OpsModule.FlightSchool), OpsSkillPerks.GrantedAtLevel(2), "two buildings");
            TestRunner.AssertEqual(seen, OpsSkillPerks.GrantedAtLevel(3), "all three");
            TestRunner.AssertEqual(seen, OpsSkillPerks.GrantedAtLevel(9), "there is no fourth");
            TestRunner.AssertEqual("TOUGHNESS · COMMANDO", OpsSkillPerks.Describe(OpsSkillPerks.Grants(OpsModule.AidStation)), "aid station line");
            TestRunner.AssertEqual(string.Empty, OpsSkillPerks.Describe(0u), "no perks, no line");
        });

        TestRunner.Run("BaseBenefitState publishes the host's per-owner perk masks and ignores unowned and unbound reads", () =>
        {
            try
            {
                BaseBenefitState.ClearBindings();
                TestRunner.Assert(!BaseBenefitState.Available, "unbound");
                TestRunner.AssertEqual(0u, BaseBenefitState.PerkMask(42UL), "an unbound read is empty");

                uint toughness = BaseBenefitState.Bit(BasePerk.Toughness);
                BaseBenefitState.PerkMaskProvider = owner => owner == 42UL ? toughness : 0u;
                TestRunner.Assert(BaseBenefitState.Available, "bound");
                TestRunner.Assert(BaseBenefitState.Has(42UL, BasePerk.Toughness), "the owner has the perk");
                TestRunner.Assert(!BaseBenefitState.Has(42UL, BasePerk.Ghost), "and nothing else");
                TestRunner.Assert(!BaseBenefitState.Has(7UL, BasePerk.Toughness), "another player does not");
                BaseBenefitState.PerkMaskProvider = _ => uint.MaxValue;
                TestRunner.AssertEqual(0u, BaseBenefitState.PerkMask(0UL), "nobody's base grants anything to no player");

                int before = BaseBenefitState.Revision;
                BaseBenefitState.Changed(true);
                TestRunner.Assert(BaseBenefitState.Revision != before, "a change bumps the revision");
                TestRunner.Assert(BaseBenefitState.AnyPerks, "and says whether any base grants a perk");
                BaseBenefitState.Changed(false);
                TestRunner.Assert(!BaseBenefitState.AnyPerks, "until none does");
                BaseBenefitState.Changed(true);
                BaseBenefitState.ClearBindings();
                TestRunner.Assert(!BaseBenefitState.AnyPerks && !BaseBenefitState.Available, "clearing the bindings empties it");
            }
            finally
            {
                BaseBenefitState.ClearBindings();
            }
        });

        TestRunner.Run("OpsPlanner offers the player's mastery and refuses uncleared tiers, naming the authorization", () =>
        {
            var sites = new List<OpsSiteRecord>
            {
                new OpsSiteRecord { Id = 1, Side = 1, Kind = WarOpsSiteKind.DataCenter, Family = WarOpsFamily.Cyber, ZoneId = 1, Alive = true, Health01 = 1f, Tier = 3 },
            };
            var choices = new List<WarOpsActionChoice>(8);

            OpsPlanner.ComputeActionsAt(sites, 1, 2, 5000f, 0f, 100f, 10f, "Radar", true, choices, authority: OpsAuthority.Novice);
            TestRunner.AssertEqual(2, choices.Count, "the data center offers blackout and net attack");
            for (int i = 0; i < choices.Count; i++)
            {
                TestRunner.Assert(!choices[i].Available, $"{choices[i].ActionId} is closed to a novice");
                TestRunner.Assert(choices[i].PreviewLine.Contains("Needs ", StringComparison.Ordinal), $"{choices[i].ActionId} says what it needs: {choices[i].PreviewLine}");
            }

            OpsPlanner.ComputeActionsAt(sites, 1, 2, 5000f, 0f, 100f, 10f, "Radar", true, choices, authority: OpsAuthority.Of(1, 2, 1));
            for (int i = 0; i < choices.Count; i++)
            {
                bool tier2 = choices[i].ActionId == WarOpsActionId.CommsBlackout;
                TestRunner.AssertEqual(tier2, choices[i].Available, $"{choices[i].ActionId} with cyber grade 2");
            }

            OpsPlanner.ComputeActionsAt(sites, 1, 2, 5000f, 0f, 100f, 10f, "Radar", true, choices);
            TestRunner.AssertEqual(2, choices.Count, "no authority is the old picker");
            for (int i = 0; i < choices.Count; i++) TestRunner.Assert(choices[i].Available, $"{choices[i].ActionId} is open without an authority");

            OpsPlanner.ComputeActionsAt(sites, 1, 2, 5000f, 0f, 100f, 10f, "Radar", true, choices, authority: OpsAuthority.Maximum);
            TestRunner.AssertEqual(2, choices.Count, "the bypass offers both");
            for (int i = 0; i < choices.Count; i++)
            {
                TestRunner.Assert(OpsDefinitions.TryGetAction(choices[i].ActionId, out OpsActionDef plain), "def");
                TestRunner.Assert(choices[i].Available, $"{choices[i].ActionId} is open");
                float wantCost = OpsEconomy.EffectiveOpCost(plain.Cost, OpsAuthority.Maximum.CostFactor(plain.Family), 1f);
                TestRunner.AssertNear(wantCost, choices[i].Cost, 1e-3f, $"{choices[i].ActionId} costs rounded 20% less OP with SIPHON");
                TestRunner.Assert(choices[i].PreviewLine.Contains("-" + OpsEconomy.FormatOp(wantCost), StringComparison.Ordinal),
                    $"{choices[i].ActionId} preview shows rounded OP cost: {choices[i].PreviewLine}");
                TestRunner.AssertNear(plain.RangeM * 1.4f, choices[i].RangeM, 1f, $"{choices[i].ActionId} reaches 40% farther with EMP");
            }

            // DIRECT ACTION puts a target 45 km out inside the team's reach (40 km stock).
            var camp = new List<OpsSiteRecord>
            {
                new OpsSiteRecord { Id = 2, Side = 1, Kind = WarOpsSiteKind.SofCamp, Family = WarOpsFamily.Sof, ZoneId = 1, Alive = true, Health01 = 1f, Tier = 3 },
            };
            OpsPlanner.ComputeActionsAt(camp, 1, 2, 45000f, 0f, 100f, 10f, "Far", true, choices);
            TestRunner.AssertEqual(0, choices.Count, "45 km is beyond a stock team");
            OpsPlanner.ComputeActionsAt(camp, 1, 2, 45000f, 0f, 100f, 10f, "Far", true, choices, authority: OpsAuthority.Of(1, 1, 5));
            TestRunner.Assert(choices.Count > 0, "but inside a DIRECT ACTION team's reach");
        });

        TestRunner.Run("OpsBaseLayout plots the skill line evenly across the radial ring around the central hub", () =>
        {
            var ground = new Flat();
            var plots = new List<OpsPlot>();
            OpsModule[] order =
            {
                OpsModule.CommandPost, OpsModule.LogisticsHub, OpsModule.AidStation, OpsModule.FlightSchool, OpsModule.TacticsCell,
            };
            for (int i = 0; i < order.Length; i++)
            {
                TestRunner.Assert(OpsBaseLayout.TryPlan(ground, plots, order[i], 77, out OpsPlot plot), $"{order[i]} finds a plot");
                plots.Add(plot);
            }
            TestRunner.AssertEqual((sbyte)0, OpsBaseLayout.PreferredSide(OpsModule.AidStation), "the skill line has no side of its own");
            int left = 0, right = 0;
            for (int i = 0; i < plots.Count; i++)
            {
                if (plots[i].Ring > 0)
                {
                    if (plots[i].Side < 0) left++;
                    else right++;
                }
                for (int j = i + 1; j < plots.Count; j++)
                {
                    float dx = plots[i].X - plots[j].X, dz = plots[i].Z - plots[j].Z;
                    TestRunner.Assert(MathF.Sqrt(dx * dx + dz * dz) >= 14.5f, $"{plots[i].Module} and {plots[j].Module} keep clear radial separation");
                }
            }
            TestRunner.Assert(Math.Abs(left - right) <= 1, $"radial semicircles stay balanced ({left} west, {right} east)");

            var pieces = new List<OpsPiece>();
            for (int i = 0; i < plots.Count; i++) OpsBaseLayout.Expand(plots[i], 77, ground, pieces);
            TestRunner.Assert(pieces.Count >= 20, $"the skill buildings dress their plots ({pieces.Count} props)");
        });

        TestRunner.EndSuite();
    }

    private static void AssertFactors(OpsAuthority a, WarOpsFamily family, float cost, float cooldown, float range, float duration)
    {
        TestRunner.AssertNear(cost, a.CostFactor(family), 1e-4f, $"{a.Summary} {family} cost");
        TestRunner.AssertNear(cooldown, a.CooldownFactor(family), 1e-4f, $"{a.Summary} {family} cooldown");
        TestRunner.AssertNear(range, a.RangeFactor(family), 1e-4f, $"{a.Summary} {family} range");
        TestRunner.AssertNear(duration, a.DurationFactor(family), 1e-4f, $"{a.Summary} {family} duration");
    }

    private static byte[] Lv(byte fires, byte space, byte cyber, byte sof, byte skill) => new[] { fires, space, cyber, sof, skill };

    private static void Expect(byte core, byte[] levels, OpsModule module, OpsAuthority authority, bool ok, string reason)
    {
        bool got = OpsDoctrine.CanBuild(core, levels, module, authority, out string why);
        TestRunner.AssertEqual(ok, got, $"{module} at core {core} [{string.Join(",", levels)}]");
        TestRunner.AssertEqual(reason, why, $"{module} reason");
    }
}
