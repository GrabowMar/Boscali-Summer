using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Support.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class OpsBaseTests
{
    private sealed class Ground : IOpsGround
    {
        public Func<float, float, float> Height = (_, _) => 0f;
        public Func<float, float, bool> Blocked = (_, _) => false;

        public bool TryHeight(float x, float z, out float y)
        {
            y = Height(x, z);
            return !Blocked(x, z);
        }
    }

    public static void Run()
    {
        TestRunner.BeginSuite("11b. Support OPS Base (Doctrine & Layout)");

        TestRunner.Run("OpsDoctrine: 3 core steps, 4 OPS branches, skill, fortification and security tracks", () =>
        {
            TestRunner.AssertEqual(24, OpsDoctrine.ModuleCount, "24 modules total");
            for (int i = 0; i < OpsDoctrine.ModuleCount; i++)
            {
                OpsModuleDef d = OpsDoctrine.Def((OpsModule)i);
                TestRunner.AssertEqual((OpsModule)i, d.Module, "table is in enum order");
                TestRunner.Assert(d.Cost > 0f && d.TruckKeys.Length > 0 && !string.IsNullOrEmpty(d.Name), $"{d.Module} has a cost, a truck and a name");
            }
            for (int level = 1; level <= OpsDoctrine.MaxLevel; level++)
            {
                OpsModuleDef core = OpsDoctrine.Def(OpsDoctrine.Core(level));
                TestRunner.Assert(core.IsCore && core.Level == level, $"core level {level}");
                OpsModuleDef fort = OpsDoctrine.Def(OpsDoctrine.FortifyModule(level));
                TestRunner.Assert(fort.IsFortify && fort.IsDefense && !fort.UsesBranchSlot && fort.Level == level, $"fortify level {level}");
                OpsModuleDef sec = OpsDoctrine.Def(OpsDoctrine.SecurityModule(level));
                TestRunner.Assert(sec.IsSecurity && sec.IsDefense && !sec.UsesBranchSlot && sec.Level == level, $"security level {level}");
                for (int f = 0; f < 4; f++)
                {
                    OpsModuleDef b = OpsDoctrine.Def(OpsDoctrine.Branch((WarOpsFamily)f, level));
                    TestRunner.Assert(!b.IsCore && b.IsOpsBranch && b.UsesBranchSlot && b.Family == (WarOpsFamily)f && b.Level == level, $"{(WarOpsFamily)f} level {level} is {b.Module}");
                }
            }
            var unlocks = new HashSet<OpsModule>();
            IReadOnlyList<OpsActionDef> all = OpsDefinitions.AllActions;
            for (int i = 0; i < all.Count; i++)
            {
                OpsActionDef a = all[i];
                OpsModuleDef m = OpsDoctrine.Def(OpsDoctrine.UnlockOf(a));
                TestRunner.Assert(m.Family == a.Family && m.Level == a.MinTier, $"{a.ActionId} unlocks at {m.Module}");
                if (a.ActionId == WarOpsActionId.TungstenRod)
                    TestRunner.AssertEqual(OpsModule.LaunchComplex, m.Module, "extra action shares the launch complex");
                else
                    TestRunner.Assert(unlocks.Add(m.Module), $"unique module for {a.ActionId}");
            }
            TestRunner.AssertEqual(12, unlocks.Count, "all 12 branch modules unlock an action");
        });

        TestRunner.Run("OpsDoctrine.CanBuild: defense tracks gate on core level without consuming branch slots", () =>
        {
            // Even when all 3 branch slots at Core L1 are full, Fortification L1 and Security L1 can still be built.
            byte[] fullL1 = Lv7(1, 1, 1, 0, 0, 0, 0);
            Expect(1, fullL1, OpsModule.TeamHide, false, "No free slot: build LOGISTICS HUB");
            Expect(1, fullL1, OpsModule.PerimeterWire, true, "");
            Expect(1, fullL1, OpsModule.ShoradPost, true, "");
            Expect(1, fullL1, OpsModule.HescoWalls, false, "Needs PERIMETER WIRE");
            Expect(1, Lv7(1, 1, 1, 0, 0, 1, 1), OpsModule.HescoWalls, false, "Needs LOGISTICS HUB");
            Expect(1, Lv7(1, 1, 1, 0, 0, 1, 1), OpsModule.SamRadarScreen, false, "Needs LOGISTICS HUB");
            Expect(2, Lv7(1, 1, 1, 0, 0, 1, 1), OpsModule.HescoWalls, true, "");
            Expect(2, Lv7(1, 1, 1, 0, 0, 1, 1), OpsModule.SamRadarScreen, true, "");
            Expect(2, Lv7(2, 1, 1, 1, 0, 2, 2), OpsModule.HardenedBastion, false, "Needs FORTIFIED FOB");
            Expect(2, Lv7(2, 1, 1, 1, 0, 2, 2), OpsModule.CramAirShield, false, "Needs FORTIFIED FOB");
            // Even when all 7 slots at Core L3 are full, Fortification L3 and Security L3 remain buildable.
            byte[] fullL3 = Lv7(3, 2, 1, 1, 0, 2, 2);
            Expect(3, fullL3, OpsModule.AirCell, false, "All 7 slots used");
            Expect(3, fullL3, OpsModule.HardenedBastion, true, "");
            Expect(3, fullL3, OpsModule.CramAirShield, true, "");
        });

        TestRunner.Run("OpsDoctrine.CanBuild: found first, one level at a time, level 3 needs the hub, slots 3/5/7", () =>
        {
            TestRunner.AssertEqual(0, OpsDoctrine.Slots(0), "no base, no slots");
            TestRunner.AssertEqual(3, OpsDoctrine.Slots(1), "command post");
            TestRunner.AssertEqual(5, OpsDoctrine.Slots(2), "logistics hub");
            TestRunner.AssertEqual(7, OpsDoctrine.Slots(3), "fortified FOB");

            Expect(0, Lv(0, 0, 0, 0), OpsModule.CommandPost, true, "");
            Expect(0, Lv(0, 0, 0, 0), OpsModule.Battery, false, "Found a base first");
            Expect(0, Lv(0, 0, 0, 0), OpsModule.LogisticsHub, false, "Found a base first");
            Expect(1, Lv(0, 0, 0, 0), OpsModule.CommandPost, false, "COMMAND POST is built");
            Expect(1, Lv(0, 0, 0, 0), OpsModule.LogisticsHub, true, "");
            Expect(1, Lv(0, 0, 0, 0), OpsModule.FortifiedFob, false, "Needs LOGISTICS HUB");
            Expect(1, Lv(0, 0, 0, 0), OpsModule.FireDirection, false, "Needs BATTERY");
            Expect(1, Lv(0, 0, 0, 0), OpsModule.Battery, true, "");
            Expect(1, Lv(1, 0, 0, 0), OpsModule.Battery, false, "BATTERY is built");
            Expect(1, Lv(2, 0, 0, 0), OpsModule.PrecisionCell, false, "Needs LOGISTICS HUB");
            Expect(2, Lv(2, 0, 0, 0), OpsModule.PrecisionCell, true, "");
            Expect(1, Lv(1, 1, 1, 0), OpsModule.TeamHide, false, "No free slot: build LOGISTICS HUB");
            Expect(2, Lv(2, 1, 1, 1), OpsModule.NetworkCell, false, "No free slot: build FORTIFIED FOB");
            Expect(3, Lv(3, 2, 1, 1), OpsModule.AirCell, false, "All 7 slots used");
            Expect(3, Lv(3, 2, 1, 0), OpsModule.TeamHide, true, "");
        });

        TestRunner.Run("OpsDoctrine bonuses: a level-3 branch pays 25% less, three branches turn 10% faster, four 20%", () =>
        {
            var deep = new OpsDoctrineState(3, 3, 1, 0, 0, 4);
            TestRunner.AssertNear(0.75f, OpsDoctrine.CostFactor(deep, WarOpsFamily.Fires), 1e-5f, "fires specialist");
            TestRunner.AssertNear(1f, OpsDoctrine.CostFactor(deep, WarOpsFamily.Space), 1e-5f, "space level 1 pays full");
            TestRunner.AssertNear(1f, OpsDoctrine.CooldownFactor(deep), 1e-5f, "two branches: no combined-arms bonus");
            TestRunner.AssertNear(0.9f, OpsDoctrine.CooldownFactor(new OpsDoctrineState(2, 1, 1, 1, 0, 3)), 1e-5f, "three branches");
            TestRunner.AssertNear(0.8f, OpsDoctrine.CooldownFactor(new OpsDoctrineState(3, 1, 1, 1, 1, 4)), 1e-5f, "four branches");
        });

        TestRunner.Run("OpsDoctrine AI plans grow a legal base including defenses: deep on odd sides, wide on even ones", () =>
        {
            CheckAiPlan(1, new[]
            {
                OpsModule.CommandPost, OpsModule.Battery, OpsModule.PerimeterWire, OpsModule.EwDetachment, OpsModule.ShoradPost,
                OpsModule.FireDirection, OpsModule.LogisticsHub, OpsModule.HescoWalls, OpsModule.PrecisionCell, OpsModule.SamRadarScreen,
                OpsModule.NetworkCell, OpsModule.FortifiedFob, OpsModule.GroundStation, OpsModule.DataCenter,
            });
            CheckAiPlan(2, new[]
            {
                OpsModule.CommandPost, OpsModule.GroundStation, OpsModule.PerimeterWire, OpsModule.TeamHide, OpsModule.ShoradPost,
                OpsModule.Battery, OpsModule.LogisticsHub, OpsModule.HescoWalls, OpsModule.EwDetachment, OpsModule.SamRadarScreen,
                OpsModule.AirCell, OpsModule.FortifiedFob, OpsModule.TrackingArray, OpsModule.LaunchComplex,
            });
        });

        TestRunner.Run("OpsBaseLayout recipes (primary & alt variants) stay in their plot, clear of the truck, and 0.8 m apart", () =>
        {
            var items = new List<(OpsProp Prop, float U, float V, float Yaw, bool Nested)>();
            var bad = new List<string>();
            void CheckSet(OpsModule mod, string tag)
            {
                if (items.Count < 4) bad.Add($"{mod}{tag} has no recipe");
                for (int i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    OpsBaseLayout.HalfExtents(it.Prop, it.Yaw, out float hu, out float hv);
                    string at = $"{mod}{tag} {it.Prop} at ({it.U}, {it.V})";
                    if (it.U - hu < OpsBaseLayout.PlotU0 - 0.05f) bad.Add($"{at} crowds the truck (inner edge {it.U - hu:0.00})");
                    if (it.U + hu > OpsBaseLayout.PlotU1 + 0.05f) bad.Add($"{at} leaves the plot (outer edge {it.U + hu:0.00})");
                    if (MathF.Abs(it.V) + hv > OpsBaseLayout.PlotHalfV + 0.05f) bad.Add($"{at} leaves the plot (v edge {MathF.Abs(it.V) + hv:0.00})");
                    if (it.Nested) continue;
                    for (int j = i + 1; j < items.Count; j++)
                    {
                        var other = items[j];
                        if (!other.Nested && OpsBaseLayout.Overlap(it.Prop, it.U, it.V, it.Yaw, other.Prop, other.U, other.V, other.Yaw, -0.8f))
                            bad.Add($"{at} and {other.Prop} at ({other.U}, {other.V}) are closer than 0.8 m");
                    }
                }
            }
            for (int m = 0; m < OpsDoctrine.ModuleCount; m++)
            {
                items.Clear();
                OpsBaseLayout.RecipeItems((OpsModule)m, items);
                CheckSet((OpsModule)m, "");
                items.Clear();
                if (OpsBaseLayout.AltRecipeItems((OpsModule)m, items))
                    CheckSet((OpsModule)m, " [alt]");
            }
            TestRunner.Assert(bad.Count == 0, string.Join("; ", bad));
        });

        TestRunner.Run("OpsBaseLayout grows radially outward from the centre hub on flat ground, seeded and non-overlapping", () =>
        {
            var ground = new Ground();
            List<OpsPlot> plots = Grow(ground, 1234, FullBase);
            TestRunner.AssertEqual(FullBase.Length, plots.Count, "every module found a plot");

            // Ring 0 sits at the central command hub; Ring 1 expands radially around it; Ring 2 expands outward from Ring 1.
            TestRunner.AssertEqual((sbyte)0, plots[0].Ring, "command post sits at centre Ring 0");
            int ring1 = 0, ring2 = 0, east = 0, west = 0;
            for (int i = 1; i < plots.Count; i++)
            {
                if (plots[i].Ring == 1) ring1++;
                else if (plots[i].Ring == 2) ring2++;
                if (plots[i].Side > 0) east++; else west++;
                float rad = MathF.Sqrt(plots[i].X * plots[i].X + plots[i].Z * plots[i].Z);
                float expectR = plots[i].Ring == 1 ? OpsBaseLayout.Ring1PadR : OpsBaseLayout.Ring2PadR;
                TestRunner.Assert(MathF.Abs(rad - expectR) < 4.0f, $"{plots[i].Module} stands on ring {plots[i].Ring} radius ({rad:0.0} m)");
                OpsModuleDef d = OpsDoctrine.Def(plots[i].Module);
                if (!d.IsCore && !d.IsDefense && !d.IsSkill && i <= 4)
                    TestRunner.AssertEqual(OpsBaseLayout.PreferredSide(plots[i].Module), plots[i].Side, $"{plots[i].Module} stands on its branch's semicircle");
            }
            TestRunner.AssertEqual(6, ring1, "inner ring fills its 6 sectors before outer ring");
            TestRunner.AssertEqual(3, ring2, "remaining 3 modules expand into outer ring 2");
            TestRunner.Assert(east >= 3 && west >= 3, "radial expansion covers both semicircles");

            // Deterministic for the same seed, distinct for another seed.
            List<OpsPlot> again = Grow(ground, 1234, FullBase);
            for (int i = 0; i < plots.Count; i++)
                TestRunner.Assert(plots[i].Ring == again[i].Ring && plots[i].X == again[i].X && plots[i].Z == again[i].Z && plots[i].Yaw == again[i].Yaw,
                    $"{plots[i].Module} is placed the same from the same seed");
            List<OpsPlot> other = Grow(ground, 99, FullBase);
            bool differs = false;
            for (int i = 0; i < plots.Count; i++) differs |= plots[i].X != other[i].X || plots[i].Z != other[i].Z || plots[i].Yaw != other[i].Yaw;
            TestRunner.Assert(differs, "another seed jitters the radial plots");

            // Across 24 seeds, flat ground fits every prop (recipe + gravel pad + hub pad on CP) without dropping any.
            for (int seed = 1; seed <= 24; seed++)
            {
                List<OpsPlot> grown = Grow(ground, seed, FullBase);
                var laid = new List<OpsPiece>();
                for (int i = 0; i < grown.Count; i++)
                {
                    int before = laid.Count;
                    OpsBaseLayout.Expand(grown[i], seed, ground, laid);
                    var recipe = new List<(OpsProp, float, float, float, bool)>();
                    OpsBaseLayout.RecipeItemsForSeed(grown[i].Module, seed, recipe);
                    // Every plot (Ring 0 HubPad kerbs or Ring 1/2 PlotApron curb frame) emits 1 floor-less boundary frame.
                    TestRunner.AssertEqual(recipe.Count + 1, laid.Count - before, $"seed {seed}: {grown[i].Module} lays out its whole recipe and 3D plot curb frame");
                }
            }

            // No non-pad prop of one plot overlaps any non-pad prop of another plot.
            var pieces = new List<OpsPiece>();
            var owner = new List<int>();
            for (int i = 0; i < plots.Count; i++)
            {
                int before = pieces.Count;
                OpsBaseLayout.Expand(plots[i], 1234, ground, pieces);
                for (int k = before; k < pieces.Count; k++) owner.Add(i);
            }
            for (int i = 0; i < pieces.Count; i++)
            {
                OpsPiece p = pieces[i];
                if (OpsBaseLayout.IsGroundPad(p.Prop)) continue;
                for (int j = i + 1; j < pieces.Count; j++)
                {
                    if (owner[i] == owner[j] || OpsBaseLayout.IsGroundPad(pieces[j].Prop)) continue;
                    OpsPiece q = pieces[j];
                    TestRunner.Assert(!OpsBaseLayout.Overlap(p.Prop, p.X, p.Z, p.Yaw, q.Prop, q.X, q.Z, q.Yaw),
                        $"{p.Prop} of {plots[owner[i]].Module} overlaps {q.Prop} of {plots[owner[j]].Module}");
                }
            }
        });

        TestRunner.Run("OpsBaseLayout steers round woods and obstacles, and refuses steep ground", () =>
        {
            // A wood blocking the NE inner-ring sector: the base founds and EW detachment steers to another open sector.
            var wood = new Ground { Blocked = (x, z) => x > 14f && x < 48f && z > 10f && z < 44f };
            var plots = new List<OpsPlot>();
            TestRunner.Assert(OpsBaseLayout.FoundingFits(wood, 7, out OpsPlot cp), "the base still fits beside the wood");
            plots.Add(cp);
            TestRunner.Assert(OpsBaseLayout.TryPlan(wood, plots, OpsModule.EwDetachment, 7, out OpsPlot ew), "the EW detachment steers to an open sector");
            plots.Add(ew);

            var pieces = new List<OpsPiece>();
            for (int i = 0; i < plots.Count; i++) OpsBaseLayout.Expand(plots[i], 7, wood, pieces);
            for (int i = 0; i < pieces.Count; i++)
                TestRunner.Assert(!wood.Blocked(pieces[i].X, pieces[i].Z), $"{pieces[i].Prop} stands clear of the wood");

            // Blocking the central south gate spine stops founding.
            var ditch = new Ground { Blocked = (x, z) => MathF.Abs(x) < 4f && z > -26f && z < -20f };
            TestRunner.Assert(!OpsBaseLayout.FoundingFits(ditch, 7, out _), "no base where the south spine is cut");

            TestRunner.Assert(!OpsBaseLayout.FoundingFits(new Ground { Height = (_, z) => 0.2f * z }, 7, out _), "no base on a 1-in-5 slope");
            TestRunner.Assert(OpsBaseLayout.FoundingFits(new Ground { Height = (_, z) => 0.05f * z }, 7, out _), "a base on a gentle slope");
        });

        TestRunner.Run("OpsBaseLayout.PlanAll: fits a full 16-module fortified compound or rejects blocked ground", () =>
        {
            var plots = new List<OpsPlot>();
            OpsModule[] bigBase =
            {
                OpsModule.CommandPost, OpsModule.Battery, OpsModule.GroundStation, OpsModule.EwDetachment, OpsModule.TeamHide,
                OpsModule.PerimeterWire, OpsModule.ShoradPost, OpsModule.LogisticsHub, OpsModule.HescoWalls, OpsModule.SamRadarScreen,
                OpsModule.FireDirection, OpsModule.NetworkCell, OpsModule.FortifiedFob, OpsModule.HardenedBastion, OpsModule.CramAirShield, OpsModule.TrackingArray,
            };
            TestRunner.Assert(OpsBaseLayout.PlanAll(new Ground(), bigBase, 9, plots), "a 16-module fortified radial base fits open ground");
            TestRunner.AssertEqual(bigBase.Length, plots.Count, "one plot per module");
            for (int i = 0; i < plots.Count; i++)
                TestRunner.AssertEqual(bigBase[i], plots[i].Module, $"plot {i} is the {bigBase[i]}'s");

            // Blocking Ring 2 (r > 42 m) still lets a CommandPost found, but rejects a full 10-module base.
            var cramped = new Ground { Blocked = (x, z) => x * x + z * z > 42f * 42f };
            TestRunner.Assert(!OpsBaseLayout.PlanAll(cramped, OpsBaseLayout.FullBase, 9, plots), "no full base when Ring 2 is blocked");
            TestRunner.Assert(OpsBaseLayout.PlanAll(cramped, new[] { OpsModule.CommandPost }, 9, plots) && plots.Count == 1, "a command post still founds on cramped ground");
        });

        TestRunner.Run("OpsBaseLayout adaptive perimeter scales across Fortification L1-L3 with zero module overlap", () =>
        {
            var ground = new Ground();
            List<OpsPlot> smallPlots = Grow(ground, 55, new[] { OpsModule.CommandPost });
            List<OpsPlot> fullPlots = Grow(ground, 55, FullBase);

            Span<(float X, float Z)> smallPoly = stackalloc (float X, float Z)[OpsBaseLayout.PerimeterSides];
            Span<(float X, float Z)> fullPoly = stackalloc (float X, float Z)[OpsBaseLayout.PerimeterSides];
            OpsBaseLayout.PerimeterPolygon(smallPlots, smallPoly);
            OpsBaseLayout.PerimeterPolygon(fullPlots, fullPoly);
            TestRunner.Assert(fullPoly[0].Z > smallPoly[0].Z + 15f, "adaptive perimeter expands outward as rings grow");
            // Non-rectangular check: 12-sided polygon has varying radial distances / diagonal facets.
            float dx = MathF.Abs(fullPoly[2].X - fullPoly[1].X);
            float dz = MathF.Abs(fullPoly[2].Z - fullPoly[1].Z);
            TestRunner.Assert(dx > 5f && dz > 5f, "perimeter polygon has angled bastion facets, not a bare rectangle");

            var fence = new List<OpsPiece>();
            OpsBaseLayout.Perimeter(fullPlots, 1, 0, 0, ground, fence);
            TestRunner.AssertEqual(0, fence.Count, "unfortified Core L1 uses FOB-wide terrain ground with zero individual floor tiles or walls");
            TestRunner.AssertEqual(0, Count(fence, OpsProp.RoadPlate), "zero square RoadPlate tiles");
            TestRunner.AssertEqual(0, Count(fence, OpsProp.PadGravel), "zero square PadGravel tiles");
            fence.Clear();
            OpsBaseLayout.Perimeter(fullPlots, 2, 0, 0, ground, fence);
            TestRunner.AssertEqual(2, Count(fence, OpsProp.MgNest), "Core L2 adds two MG nests");
            TestRunner.Assert(Count(fence, OpsProp.ConexStack) >= 1, "Core L2 adds internal conex logistics stacks");

            // Fortify L1: wire, field gates, 4 watchtowers, internal Jersey plot dividers between built plots.
            fence.Clear();
            OpsBaseLayout.Perimeter(fullPlots, 1, 1, 0, ground, fence);
            TestRunner.AssertEqual(2, Count(fence, OpsProp.Gate), "L1 has front and rear gates");
            TestRunner.AssertEqual(4, Count(fence, OpsProp.Watchtower), "L1 has 4 corner watchtowers");
            TestRunner.Assert(Count(fence, OpsProp.Wire6) > 20, "L1 has continuous perimeter wire");
            TestRunner.Assert(Count(fence, OpsProp.JerseyBarrier6) >= 2, "L1 adds internal Jersey plot dividers");

            // Fortify L2: flush HESCO barrier walls + corner caps + outer wire apron + 4 guard pillboxes + internal HESCO dividers.
            fence.Clear();
            OpsBaseLayout.Perimeter(fullPlots, 2, 2, 0, ground, fence);
            TestRunner.AssertEqual(2, Count(fence, OpsProp.Gate), "L2 has gates");
            TestRunner.AssertEqual(4, Count(fence, OpsProp.BunkerGuard), "L2 has 4 corner guard pillboxes");
            TestRunner.Assert(Count(fence, OpsProp.BarrierHesco6) > 30, "L2 has flush continuous HESCO walls");
            TestRunner.Assert(Count(fence, OpsProp.HescoDivider) >= 2, "L2 upgrades plot dividers to HESCO blast walls");
            TestRunner.Assert(Count(fence, OpsProp.Wire6) > 20, "L2 adds layered outer wire apron");

            // Fortify L3: flush concrete T-walls, T-wall corners, heavy checkpoint gantries, guard bunkers, AD radar mast.
            fence.Clear();
            OpsBaseLayout.Perimeter(fullPlots, 3, 3, 2, ground, fence);
            TestRunner.AssertEqual(2, Count(fence, OpsProp.CheckpointHeavy), "L3 upgrades gates to heavy checkpoint gantries");
            TestRunner.Assert(Count(fence, OpsProp.Twall4) > 40, "L3 deploys flush continuous concrete T-walls");
            TestRunner.Assert(Count(fence, OpsProp.RadarMastAd) >= 1, "Security L2+ adds perimeter AD radar mast");

            // Destroyed plots emit charred RubbleCrater ruins; breached perimeter facets spawn WreckedWall rubble gaps.
            var ruinPieces = new List<OpsPiece>();
            OpsBaseLayout.Stores(fullPlots[1], lost: true, ground, ruinPieces);
            TestRunner.AssertEqual(1, Count(ruinPieces, OpsProp.RubbleCrater), "destroyed module plot spawns a RubbleCrater ruin");

            var breached = new List<OpsPiece>();
            OpsBaseLayout.Perimeter(fullPlots, 3, 3, 2, ground, breached, breachedMask: 0b0000_0000_0101, seed: 55);
            TestRunner.Assert(Count(breached, OpsProp.WreckedWall) >= 2, "breached perimeter edges spawn WreckedWall rubble");
            TestRunner.Assert(Count(breached, OpsProp.Twall4) < Count(fence, OpsProp.Twall4), "breached facets remove intact T-wall segments");

            var pieces = new List<OpsPiece>();
            for (int i = 0; i < fullPlots.Count; i++) OpsBaseLayout.Expand(fullPlots[i], 55, ground, pieces);
            var both = new List<OpsPiece>(pieces);
            OpsBaseLayout.Perimeter(fullPlots, 3, 3, 2, ground, both);
            for (int i = pieces.Count; i < both.Count; i++)
            {
                OpsPiece f = both[i];
                if (OpsBaseLayout.IsGroundPad(f.Prop)) continue;
                for (int j = 0; j < pieces.Count; j++)
                {
                    OpsPiece p = pieces[j];
                    if (OpsBaseLayout.IsGroundPad(p.Prop)) continue;
                    TestRunner.Assert(!OpsBaseLayout.Overlap(f.Prop, f.X, f.Z, f.Yaw, p.Prop, p.X, p.Z, p.Yaw),
                        $"{f.Prop} at ({f.X:0.0}, {f.Z:0.0}) overlaps {p.Prop} at ({p.X:0.0}, {p.Z:0.0})");
                }
            }
        });

        TestRunner.Run("OpsBaseLayout defense slots & ring-road truck routes scale cleanly", () =>
        {
            var ground = new Ground();
            List<OpsPlot> plots = Grow(ground, 77, FullBase);
            var slots = new List<OpsDefenseSlot>();
            OpsBaseLayout.DefenseSlots(plots, 0, 0, slots);
            TestRunner.AssertEqual(0, slots.Count, "no defense upgrades = 0 live slots");
            OpsBaseLayout.DefenseSlots(plots, 1, 0, slots);
            TestRunner.AssertEqual(2, slots.Count, "Fortify L1 spawns 2 MG emplacements");
            OpsBaseLayout.DefenseSlots(plots, 2, 1, slots);
            TestRunner.AssertEqual(6, slots.Count, "Fortify L2 + Security L1 spawns 5 emplacements + 1 AA escort");
            OpsBaseLayout.DefenseSlots(plots, 3, 3, slots);
            TestRunner.AssertEqual(13, slots.Count, "Fortify L3 + Security L3 spawns 10 emplacements + 3 security escorts");

            var wps = new List<(float X, float Z)>();
            for (int i = 0; i < plots.Count; i++)
            {
                OpsBaseLayout.InboundWaypoints(plots, plots[i], wps);
                TestRunner.Assert(wps.Count >= 4, $"{plots[i].Module} has a valid inbound ring-road route");
                OpsBaseLayout.ParkAim(plots[i], out float px, out float pz);
                TestRunner.AssertNear(px, wps[wps.Count - 1].X, 1e-3f, "inbound route ends at ParkAim X");
                TestRunner.AssertNear(pz, wps[wps.Count - 1].Z, 1e-3f, "inbound route ends at ParkAim Z");

                OpsBaseLayout.OutboundWaypoints(plots, plots[i], wps);
                TestRunner.Assert(wps.Count >= 4, $"{plots[i].Module} has a valid outbound ring-road route");
                OpsBaseLayout.Exit(plots, out float ex, out float ez);
                TestRunner.AssertNear(ex, wps[wps.Count - 1].X, 1e-3f, "outbound route ends at Front Exit X");
                TestRunner.AssertNear(ez, wps[wps.Count - 1].Z, 1e-3f, "outbound route ends at Front Exit Z");
            }
        });

        TestRunner.Run("OpsBaseLayout transforms: radial plots orient props outward and mirror left/right sides", () =>
        {
            var east = new OpsPlot(OpsModule.Battery, 1, 1, 28.5f, 0f, 0f);
            var west = new OpsPlot(OpsModule.Battery, 1, -1, -28.5f, 0f, 0f);
            OpsBaseLayout.TruckSpot(east, out float x, out float z, out float yaw);
            TestRunner.Assert(x == 28.5f && z == 0f && yaw == 0f, "east truck spot");
            OpsBaseLayout.TruckSpot(west, out x, out z, out yaw);
            TestRunner.Assert(x == -28.5f && z == 0f && yaw == 0f, "west truck spot");
            OpsBaseLayout.ToBase(west, 10f, 2f, 90f, out x, out z, out yaw);
            TestRunner.AssertNear(-38.5f, x, 1e-4f, "mirrored outward x");
            TestRunner.AssertNear(2f, z, 1e-4f, "forward z");
            TestRunner.AssertNear(270f, yaw, 1e-4f, "mirrored yaw");
            var turned = new OpsPlot(OpsModule.Battery, 1, 1, 20f, 20f, 45f);
            OpsBaseLayout.TruckSpot(turned, out x, out z, out yaw);
            TestRunner.Assert(x == 20f && z == 20f, "a plot turns about its truck pad");
            TestRunner.AssertNear(45f, yaw, 1e-4f, "and the truck turns with it");
        });

        TestRunner.Run("OpsFobStatus: setting up while only trucks are inbound, online once a module is up, moving whatever its trucks do, wrecked when none is left", () =>
        {
            TestRunner.AssertEqual(WarOpsBasePhase.Wrecked, OpsFobStatus.Read(null, false).Phase, "no module list");
            TestRunner.AssertEqual(WarOpsBasePhase.Wrecked, OpsFobStatus.Read(new List<OpsFobModule>(), false).Phase, "an empty base");

            // The three core trucks are ordered and none has arrived: the base is being set up, not "fortified".
            var modules = new List<OpsFobModule>
            {
                FobInbound(OpsModule.CommandPost, 147f), FobInbound(OpsModule.LogisticsHub, 160f), FobInbound(OpsModule.FortifiedFob, 172f),
            };
            OpsFobStatus s = OpsFobStatus.Read(modules, false);
            TestRunner.AssertEqual(WarOpsBasePhase.SettingUp, s.Phase, "founding");
            TestRunner.AssertEqual((byte)3, s.Inbound, "three trucks on the road");
            TestRunner.AssertEqual((byte)0, s.Standing, "nothing up yet");
            TestRunner.AssertEqual((byte)0, s.StandingCore, "no core step stands");
            TestRunner.AssertNear(147f, s.FirstEta, 1e-4f, "first truck");
            TestRunner.AssertNear(172f, s.LastEta, 1e-4f, "last truck");

            // The command post parks: online, with two trucks still coming.
            modules[0] = FobUp(OpsModule.CommandPost);
            s = OpsFobStatus.Read(modules, false);
            TestRunner.AssertEqual(WarOpsBasePhase.Online, s.Phase, "one module up");
            TestRunner.AssertEqual((byte)1, s.StandingCore, "command post stands");
            TestRunner.AssertEqual((byte)2, s.Inbound, "two still inbound");
            TestRunner.AssertNear(160f, s.FirstEta, 1e-4f, "next truck");
            TestRunner.AssertNear(172f, s.LastEta, 1e-4f, "last truck");

            TestRunner.AssertEqual(WarOpsBasePhase.Moving, OpsFobStatus.Read(modules, true).Phase, "moving beats online");
            TestRunner.AssertEqual(WarOpsBasePhase.Moving, OpsFobStatus.Read(new List<OpsFobModule> { FobInbound(OpsModule.CommandPost, 90f) }, true).Phase, "moving beats setting up");

            var lost = new List<OpsFobModule> { new OpsFobModule(OpsModule.CommandPost, false, false, 0f) };
            TestRunner.AssertEqual(WarOpsBasePhase.Wrecked, OpsFobStatus.Read(lost, false).Phase, "a lost module is neither up nor coming");
        });

        TestRunner.Run("OpsFobStatus core steps stand in a row from the first, branch modules never count, a truck out on a mission still stands", () =>
        {
            TestRunner.AssertEqual((byte)2, OpsFobStatus.Read(new List<OpsFobModule> { FobUp(OpsModule.CommandPost), FobUp(OpsModule.LogisticsHub) }, false).StandingCore, "steps 1 and 2");
            TestRunner.AssertEqual((byte)3, OpsFobStatus.Read(new List<OpsFobModule> { FobUp(OpsModule.FortifiedFob), FobUp(OpsModule.CommandPost), FobUp(OpsModule.LogisticsHub) }, false).StandingCore, "order in the list does not matter");
            TestRunner.AssertEqual((byte)0, OpsFobStatus.Read(new List<OpsFobModule> { FobUp(OpsModule.LogisticsHub), FobUp(OpsModule.FortifiedFob) }, false).StandingCore, "no command post, no core");
            TestRunner.AssertEqual((byte)1, OpsFobStatus.Read(new List<OpsFobModule> { FobUp(OpsModule.CommandPost), FobInbound(OpsModule.LogisticsHub, 80f), FobUp(OpsModule.FortifiedFob) }, false).StandingCore, "a gap stops the count");

            OpsFobStatus branchOnly = OpsFobStatus.Read(new List<OpsFobModule> { FobUp(OpsModule.Battery) }, false);
            TestRunner.AssertEqual((byte)0, branchOnly.StandingCore, "a battery is not a core step");
            TestRunner.AssertEqual(WarOpsBasePhase.Online, branchOnly.Phase, "but it keeps the base online");
            TestRunner.AssertEqual((byte)1, branchOnly.Standing, "and counts as up");
        });

        TestRunner.Run("OpsFobStatus: inbound trucks without an ETA still count, and a time left is never negative", () =>
        {
            OpsFobStatus s = OpsFobStatus.Read(new List<OpsFobModule> { FobInbound(OpsModule.Battery, 0f) }, false);
            TestRunner.AssertEqual((byte)1, s.Inbound, "counted");
            TestRunner.AssertNear(0f, s.FirstEta, 1e-4f, "but no first ETA");
            TestRunner.AssertNear(0f, s.LastEta, 1e-4f, "and no last ETA");
            TestRunner.AssertNear(40f, OpsFobStatus.Remaining(100f, 60f), 1e-4f, "time left");
            TestRunner.AssertNear(0f, OpsFobStatus.Remaining(50f, 60f), 1e-4f, "already due");
            TestRunner.AssertNear(0f, OpsFobStatus.Remaining(0f, 60f), 1e-4f, "unknown");
        });

        TestRunner.Run("OPS copy: the chart summary counts FOBs first, trucks and ETAs read naturally, and the FOB line names base, state and progress", () =>
        {
            const string dot = " \u00b7 ";
            TestRunner.AssertEqual("No operations in view", MfdStrings.ChartReadout.OpsSummary(0, 0, 0, 0, 0, false), "empty view");
            TestRunner.AssertEqual("1 FOB", MfdStrings.ChartReadout.OpsSummary(1, 0, 0, 0, 0, false), "a base alone");
            TestRunner.AssertEqual("2 FOBs", MfdStrings.ChartReadout.OpsSummary(2, 0, 0, 0, 0, false), "two bases");
            TestRunner.AssertEqual("1 FOB" + dot + "5 sites" + dot + "0 missions", MfdStrings.ChartReadout.OpsSummary(1, 5, 0, 0, 0, false), "base and sites");
            TestRunner.AssertEqual("1 site" + dot + "1 mission", MfdStrings.ChartReadout.OpsSummary(0, 1, 1, 0, 0, false), "no base in view");
            TestRunner.AssertEqual("0 sites" + dot + "2 missions", MfdStrings.ChartReadout.OpsSummary(0, 0, 2, 0, 0, false), "a mission with no site in view");

            TestRunner.AssertEqual("1 truck inbound", MfdStrings.Operations.TrucksInbound(1), "one truck");
            TestRunner.AssertEqual("3 trucks inbound", MfdStrings.Operations.TrucksInbound(3), "three trucks");
            TestRunner.AssertEqual("Setting up" + dot + "3 trucks inbound" + dot + "first in 2:27", MfdStrings.Operations.SettingUpTrucks("3 trucks inbound", "2:27"), "with a first ETA");
            TestRunner.AssertEqual("Setting up" + dot + "1 truck inbound", MfdStrings.Operations.SettingUpTrucks("1 truck inbound", null), "without one");
            TestRunner.AssertEqual("ETA 2:52", MfdStrings.Operations.EtaFormat("2:52"), "panel ETA");
            TestRunner.AssertEqual("ETA 2:05", MfdStrings.ChartReadout.Eta(125), "chart ETA pads the seconds");
            TestRunner.AssertEqual("PLACE FOB 30P", MfdStrings.Operations.PlaceFobFormat("30P"), "place button");
            TestRunner.AssertEqual("MOVE FOB 10P", MfdStrings.Operations.Move("10P"), "move button");
            TestRunner.AssertEqual("Need 30P to found a FOB" + dot + "you have 12P", MfdStrings.Operations.NeedPoolToFound("30P", "12P"), "short of Pool");

            TestRunner.AssertEqual("Your FOB" + dot + "Maris Airport" + dot + "Online",
                MfdStrings.ChartReadout.Fob(MfdStrings.ChartReadout.YourFob, "Maris Airport", MfdStrings.ChartReadout.FobOnline, null), "no progress");
            TestRunner.AssertEqual("Your FOB" + dot + "Maris Airport" + dot + "Setting up" + dot + "3 trucks inbound" + dot + "ETA 2:52",
                MfdStrings.ChartReadout.Fob(MfdStrings.ChartReadout.YourFob, "Maris Airport", MfdStrings.ChartReadout.FobSettingUp,
                    MfdStrings.ChartReadout.Trucks(3) + dot + MfdStrings.ChartReadout.Eta(172)), "with progress");
        });

        TestRunner.Run("OPS map prompts all tell the player to right-click: the button every map tool uses, never a left click or RMB", () =>
        {
            string[] prompts =
            {
                MfdStrings.Operations.PromptPlaceFob, MfdStrings.Operations.PromptMoveFob, MfdStrings.Operations.PromptTarget,
                MfdStrings.Operations.PromptAim("JAM RADAR"),
                MfdStrings.Operations.FooterPlaceFob, MfdStrings.Operations.FooterMoveFob, MfdStrings.Operations.FooterNoFob,
                MfdStrings.Operations.PickTargetRightClickAZoneOnTheMap, MfdStrings.Operations.PlaceFobHint,
                MfdStrings.Operations.RightClickOpenLevelGroundInYourTerritory, MfdStrings.Operations.RightClickNewGroundForTheWholeBase,
                MfdStrings.Operations.RightClickAZoneOnTheMap, MfdStrings.Operations.AimingRightClickAZoneOrCancel,
                MfdStrings.Operations.PressTaskOrRightClickAZone, MfdStrings.Operations.RightClickAnotherZone,
            };
            for (int i = 0; i < prompts.Length; i++)
            {
                TestRunner.Assert(prompts[i].IndexOf("right", StringComparison.OrdinalIgnoreCase) >= 0, $"\"{prompts[i]}\" says right-click");
                TestRunner.Assert(prompts[i].IndexOf("RMB", StringComparison.Ordinal) < 0, $"\"{prompts[i]}\" does not use the RMB abbreviation");
            }
            string aim = MfdStrings.Operations.AimEscCancels("Jam radar", MfdStrings.Operations.PressTaskOrRightClickAZone);
            TestRunner.Assert(aim.Contains("right-click", StringComparison.Ordinal) && aim.EndsWith("Esc cancels.", StringComparison.Ordinal), "the aim footer: " + aim);
        });

        TestRunner.Run("WarState.OpsBases hands the bound bases to any map layer and is empty once the OPS bindings are cleared", () =>
        {
            WarState.ClearBindings();
            TestRunner.AssertEqual(0, WarState.OpsBases.Count, "nothing bound yet");
            var bases = new List<WarOpsBaseView>
            {
                new WarOpsBaseView(7, 1, true, true, 12, 100f, 200f, 90f, WarOpsBasePhase.SettingUp, 0, 3, 147f, 172f),
            };
            WarState.BindOpsBases(() => bases);
            TestRunner.AssertEqual(1, WarState.OpsBases.Count, "the bound list");
            WarOpsBaseView b = WarState.OpsBases[0];
            TestRunner.Assert(b.Id == 7 && b.Side == 1 && b.Own && b.Tracked && b.ZoneId == 12, "identity");
            TestRunner.Assert(b.X == 100f && b.Z == 200f && b.Heading == 90f, "position");
            TestRunner.Assert(b.Phase == WarOpsBasePhase.SettingUp && b.Core == 0 && b.Inbound == 3 && b.FirstEta == 147f && b.LastEta == 172f, "progress");
            WarState.ClearBindings();
            TestRunner.AssertEqual(0, WarState.OpsBases.Count, "ClearBindings drops the bases with the rest of OPS");
        });

        TestRunner.EndSuite();
    }

    private static OpsFobModule FobUp(OpsModule module) => new OpsFobModule(module, true, false, 0f);

    private static OpsFobModule FobInbound(OpsModule module, float eta) => new OpsFobModule(module, false, true, eta);

    private static readonly OpsModule[] FullBase =
    {
        OpsModule.CommandPost, OpsModule.Battery, OpsModule.GroundStation, OpsModule.EwDetachment, OpsModule.TeamHide,
        OpsModule.LogisticsHub, OpsModule.FireDirection, OpsModule.NetworkCell, OpsModule.FortifiedFob, OpsModule.TrackingArray,
    };

    private static List<OpsPlot> Grow(IOpsGround ground, int seed, OpsModule[] modules)
    {
        var plots = new List<OpsPlot>();
        for (int i = 0; i < modules.Length; i++)
        {
            TestRunner.Assert(OpsBaseLayout.TryPlan(ground, plots, modules[i], seed, out OpsPlot p), $"{modules[i]} finds a plot");
            plots.Add(p);
        }
        return plots;
    }

    private static int Count(List<OpsPiece> pieces, OpsProp prop)
    {
        int n = 0;
        for (int i = 0; i < pieces.Count; i++) if (pieces[i].Prop == prop) n++;
        return n;
    }

    private static byte[] Lv(byte fires, byte space, byte cyber, byte sof) => new[] { fires, space, cyber, sof, (byte)0, (byte)0, (byte)0 };
    private static byte[] Lv7(byte fires, byte space, byte cyber, byte sof, byte skill, byte fortify, byte security) => new[] { fires, space, cyber, sof, skill, fortify, security };

    private static void Expect(byte core, byte[] levels, OpsModule module, bool ok, string reason)
    {
        bool got = OpsDoctrine.CanBuild(core, levels, module, out string why);
        TestRunner.AssertEqual(ok, got, $"{module} at core {core} [{string.Join(",", levels)}]");
        TestRunner.AssertEqual(reason, why, $"{module} reason");
    }

    private static void CheckAiPlan(byte side, OpsModule[] expected)
    {
        byte core = 0;
        var levels = new byte[OpsDoctrine.BranchCount];
        var got = new List<OpsModule>();
        while (got.Count < 24 && OpsDoctrine.TryNextAiModule(side, core, levels, out OpsModule next))
        {
            got.Add(next);
            OpsModuleDef d = OpsDoctrine.Def(next);
            if (d.IsCore) core = d.Level;
            else levels[d.Branch] = d.Level;
        }
        TestRunner.AssertEqual(expected.Length, got.Count, $"side {side} plan length");
        for (int i = 0; i < expected.Length; i++) TestRunner.AssertEqual(expected[i], got[i], $"side {side} step {i}");
    }
}
