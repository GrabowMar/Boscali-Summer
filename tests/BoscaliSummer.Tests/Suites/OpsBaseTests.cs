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
            TestRunner.AssertNear(15f, OpsDoctrine.FoundCost, 1e-5f, "FoundCost is $15M");
            TestRunner.AssertNear(5f, OpsDoctrine.RelocateCost, 1e-5f, "RelocateCost is $5M");
            TestRunner.AssertNear(5f, OpsDoctrine.ReinforceCost, 1e-5f, "ReinforceCost is $5M");
            TestRunner.AssertNear(0.5f, OpsDoctrine.RebuildFactor, 1e-5f, "RebuildFactor is 0.5x");
            for (int i = 0; i < OpsDoctrine.ModuleCount; i++)
            {
                OpsModuleDef d = OpsDoctrine.Def((OpsModule)i);
                TestRunner.AssertEqual((OpsModule)i, d.Module, "table is in enum order");
                TestRunner.AssertNear(OpsEconomy.ModuleCostM(d.Branch, d.Level), d.Cost, 1e-5f, $"{d.Module} cost matches OpsEconomy $M");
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
                if (a.ActionId is WarOpsActionId.TungstenRod or WarOpsActionId.DropPod)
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

        TestRunner.Run("OpsDoctrine bonuses: Tier-3 gives +4.5 OP/m passive, three branches turn 10% faster, four 20%", () =>
        {
            var deep = new OpsDoctrineState(3, 3, 1, 0, 0, 4);
            TestRunner.AssertNear(4.5f, OpsEconomy.ModuleOpPerMin(OpsModule.PrecisionCell), 1e-5f, "tier-3 fires pays +4.5 OP/m passive");
            TestRunner.AssertNear(1f, OpsDoctrine.CooldownFactor(deep), 1e-5f, "two branches: no combined-arms bonus");
            TestRunner.AssertNear(0.9f, OpsDoctrine.CooldownFactor(new OpsDoctrineState(2, 1, 1, 1, 0, 3)), 1e-5f, "three branches");
            TestRunner.AssertNear(0.8f, OpsDoctrine.CooldownFactor(new OpsDoctrineState(3, 1, 1, 1, 1, 4)), 1e-5f, "four branches");
            TestRunner.Assert(typeof(OpsDoctrine).GetMethod("CostFactor") == null, "retired CostFactor stub stays deleted");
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

        TestRunner.Run("OpsBaseLayout recipes (primary & alt variants) stay in plot, use temp camp kit only, and keep 0.8 m spacing", () =>
        {
            var items = new List<(OpsProp Prop, float U, float V, float Yaw, bool Nested)>();
            var bad = new List<string>();
            int altCount = 0;
            void CheckSet(OpsModule mod, string tag)
            {
                if (items.Count < 4) bad.Add($"{mod}{tag} has too few props ({items.Count})");
                for (int i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    if (IsForbiddenWallOrSlabProp(it.Prop)) bad.Add($"{mod}{tag} uses forbidden walled/slab prop {it.Prop}");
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
                {
                    altCount++;
                    CheckSet((OpsModule)m, " [alt]");
                }
            }
            TestRunner.AssertEqual(OpsDoctrine.ModuleCount, altCount, "all 24 modules author an alt camp recipe");
            TestRunner.Assert(bad.Count == 0, string.Join("; ", bad));
        });

        TestRunner.Run("OpsBaseLayout batcher LOD/detail rules, footprint sanity, and iconic CommandPost kit", () =>
        {
            // Two-tier zero-VRAM hero shadow LOD thresholds stay strictly ordered.
            TestRunner.Assert(OpsBaseLayout.HeroShadowCullHeight < 1f &&
                              OpsBaseLayout.HeroShadowCullHeight > OpsBaseLayout.DetailCullHeight &&
                              OpsBaseLayout.DetailCullHeight > OpsBaseLayout.HeroCullHeight &&
                              OpsBaseLayout.HeroCullHeight > 0f,
                "LOD thresholds satisfy 1 > HeroShadowCull > DetailCull > HeroCull > 0");

            // Every enum prop has a valid prefab name and positive finite footprint.
            TestRunner.AssertEqual(72, OpsBaseLayout.PropCount, "all 72 append-only prop definitions intact");
            for (int i = 0; i < OpsBaseLayout.PropCount; i++)
            {
                var prop = (OpsProp)i;
                string prefab = OpsBaseLayout.PrefabName(prop);
                (float w, float d) = OpsBaseLayout.Foot(prop);
                TestRunner.Assert(prefab.StartsWith("OpsProp_", StringComparison.Ordinal) && prefab.Length > 8, $"{prop} prefab name valid");
                TestRunner.Assert(w > 0.2f && d > 0.2f && float.IsFinite(w) && float.IsFinite(d), $"{prop} footprint positive finite ({w:0.00}x{d:0.00})");
            }

            // Small camp clutter and ground pads MUST stay in the shadow-free Detail bucket.
            OpsProp[] mustBeDetail =
            {
                OpsProp.CratesS, OpsProp.Jerrycans, OpsProp.Drums, OpsProp.Pallets, OpsProp.GearPile,
                OpsProp.SandbagArc, OpsProp.Sandbag2, OpsProp.Sandbag4, OpsProp.SandbagCorner,
                OpsProp.FieldTable, OpsProp.WaterPoint, OpsProp.Wire6, OpsProp.CableDrums,
                OpsProp.AimingCircle, OpsProp.TableRadio, OpsProp.LzPanels, OpsProp.WreckedWall,
                OpsProp.ScrapBarricade, OpsProp.Berm6, OpsProp.HelipadMat,
            };
            for (int i = 0; i < mustBeDetail.Length; i++)
                TestRunner.Assert(OpsBaseLayout.IsDetailProp(mustBeDetail[i]), $"{mustBeDetail[i]} routes to shadow-free Detail batch");

            // Tall hero structures, tents, masts, revetments and craters stay in the Hero LOD bucket.
            OpsProp[] mustBeHero =
            {
                OpsProp.TentS, OpsProp.TentM, OpsProp.TentL, OpsProp.TentMNet, OpsProp.TentLNet, OpsProp.NetVehicle,
                OpsProp.BunkerCmd, OpsProp.BunkerGuard, OpsProp.CommsShelter, OpsProp.FuelFarm, OpsProp.MotorPool,
                OpsProp.Flagpole, OpsProp.MastWhips, OpsProp.MastLpda, OpsProp.MastLattice, OpsProp.RadarMastAd,
                OpsProp.Hesco3, OpsProp.Twall4, OpsProp.RevetmentU, OpsProp.RevetmentHeavy, OpsProp.AsatErector,
                OpsProp.Genset, OpsProp.CamoScreen, OpsProp.RubbleCrater,
            };
            for (int i = 0; i < mustBeHero.Length; i++)
                TestRunner.Assert(!OpsBaseLayout.IsDetailProp(mustBeHero[i]), $"{mustBeHero[i]} stays in Hero LOD batch");

            // Both primary and alternate CommandPost recipes present iconic aerial & close-up HQ kit.
            var cpPrimary = new List<(OpsProp Prop, float U, float V, float Yaw, bool Nested)>();
            var cpAlt = new List<(OpsProp Prop, float U, float V, float Yaw, bool Nested)>();
            OpsBaseLayout.RecipeItems(OpsModule.CommandPost, cpPrimary);
            TestRunner.Assert(OpsBaseLayout.AltRecipeItems(OpsModule.CommandPost, cpAlt), "CommandPost has alt recipe");
            bool Has(List<(OpsProp Prop, float U, float V, float Yaw, bool Nested)> list, OpsProp p)
            {
                for (int i = 0; i < list.Count; i++) if (list[i].Prop == p) return true;
                return false;
            }
            foreach (var variant in new[] { cpPrimary, cpAlt })
            {
                TestRunner.Assert(Has(variant, OpsProp.TentLNet) || Has(variant, OpsProp.NetVehicle), "CommandPost has netted hero command hide");
                TestRunner.Assert(Has(variant, OpsProp.Flagpole), "CommandPost has flagpole");
                TestRunner.Assert(Has(variant, OpsProp.MastWhips), "CommandPost has whip comms mast");
                TestRunner.Assert(Has(variant, OpsProp.FieldTable), "CommandPost has field briefing table");
                TestRunner.Assert(Has(variant, OpsProp.Genset), "CommandPost has field generator");
                TestRunner.Assert(Has(variant, OpsProp.CamoScreen), "CommandPost has flank camo screen");
                TestRunner.Assert(Has(variant, OpsProp.WaterPoint) && Has(variant, OpsProp.GearPile), "CommandPost has water point and gear");
            }
        });

        TestRunner.Run("OpsBaseLayout grows into dispersed cluster bands on flat ground, seeded, non-overlapping, zero slabs", () =>
        {
            var ground = new Ground();
            List<OpsPlot> plots = Grow(ground, 1234, OpsBaseLayout.FullBase);
            TestRunner.AssertEqual(OpsBaseLayout.FullBase.Length, plots.Count, "every module found a plot");

            TestRunner.AssertEqual((sbyte)0, plots[0].Ring, "command post sits at hub band 0");
            int band1 = 0, band2 = 0, east = 0, west = 0;
            for (int i = 1; i < plots.Count; i++)
            {
                if (plots[i].Ring == 1) band1++;
                else if (plots[i].Ring == 2) band2++;
                if (plots[i].Side > 0) east++; else west++;
                float rad = MathF.Sqrt(plots[i].X * plots[i].X + plots[i].Z * plots[i].Z);
                TestRunner.Assert(rad >= 18f && rad <= 68f, $"{plots[i].Module} stands in open laager dispersal range ({rad:0.0} m)");
                OpsModuleDef d = OpsDoctrine.Def(plots[i].Module);
                if (!d.IsCore && !d.IsDefense && !d.IsSkill && i <= 4)
                    TestRunner.AssertEqual(OpsBaseLayout.PreferredSide(plots[i].Module), plots[i].Side, $"{plots[i].Module} stands on its flank");
            }
            TestRunner.AssertEqual(6, band1, "close band fills its 6 loose pads before outer band");
            TestRunner.AssertEqual(3, band2, "remaining 3 modules disperse into outer band 2");
            TestRunner.Assert(east >= 3 && west >= 3, "dispersal covers both flanks");

            // Deterministic for the same seed, distinct for another seed.
            List<OpsPlot> again = Grow(ground, 1234, OpsBaseLayout.FullBase);
            for (int i = 0; i < plots.Count; i++)
                TestRunner.Assert(plots[i].Ring == again[i].Ring && plots[i].X == again[i].X && plots[i].Z == again[i].Z && plots[i].Yaw == again[i].Yaw,
                    $"{plots[i].Module} is placed the same from the same seed");
            List<OpsPlot> other = Grow(ground, 99, OpsBaseLayout.FullBase);
            bool differs = false;
            for (int i = 0; i < plots.Count; i++) differs |= plots[i].X != other[i].X || plots[i].Z != other[i].Z || plots[i].Yaw != other[i].Yaw;
            TestRunner.Assert(differs, "another seed varies the cluster layout");

            // Across 24 seeds, all 3 archetypes appear and no prop overlaps another plot or uses a concrete slab/apron.
            var seenArch = new HashSet<int>();
            for (int seed = 1; seed <= 24; seed++)
            {
                seenArch.Add(OpsBaseLayout.Archetype(seed));
                List<OpsPlot> grown = Grow(ground, seed, OpsBaseLayout.FullBase);
                var laid = new List<OpsPiece>();
                var owner = new List<int>();
                for (int i = 0; i < grown.Count; i++)
                {
                    int before = laid.Count;
                    OpsBaseLayout.Expand(grown[i], seed, ground, laid);
                    for (int k = before; k < laid.Count; k++)
                    {
                        TestRunner.Assert(!IsForbiddenWallOrSlabProp(laid[k].Prop), $"seed {seed}: {laid[k].Prop} must not appear in open laager");
                        owner.Add(i);
                    }
                    var recipe = new List<(OpsProp, float, float, float, bool)>();
                    OpsBaseLayout.RecipeItemsForSeed(grown[i].Module, seed, recipe);
                    TestRunner.Assert(laid.Count - before >= recipe.Count - 1, $"seed {seed}: {grown[i].Module} lays out its camp recipe cleanly ({laid.Count - before}/{recipe.Count})");
                }
                for (int i = 0; i < laid.Count; i++)
                {
                    OpsPiece p = laid[i];
                    if (OpsBaseLayout.IsGroundPad(p.Prop)) continue;
                    for (int j = i + 1; j < laid.Count; j++)
                    {
                        if (owner[i] == owner[j] || OpsBaseLayout.IsGroundPad(laid[j].Prop)) continue;
                        OpsPiece q = laid[j];
                        TestRunner.Assert(!OpsBaseLayout.Overlap(p.Prop, p.X, p.Z, p.Yaw, q.Prop, q.X, q.Z, q.Yaw),
                            $"seed {seed}: {p.Prop} of {grown[owner[i]].Module} overlaps {q.Prop} of {grown[owner[j]].Module}");
                    }
                }
            }
            TestRunner.AssertEqual(3, seenArch.Count, "all 3 seeded cluster archetypes exercised");
        });

        TestRunner.Run("OpsBaseLayout steers round woods and obstacles, and refuses steep ground", () =>
        {
            // A wood blocking the NE close cluster: base still founds and EW detachment steers to an open pad.
            var wood = new Ground { Blocked = (x, z) => x > 14f && x < 48f && z > 10f && z < 44f };
            var plots = new List<OpsPlot>();
            TestRunner.Assert(OpsBaseLayout.FoundingFits(wood, 7, out OpsPlot cp), "the base still fits beside the wood");
            plots.Add(cp);
            TestRunner.Assert(OpsBaseLayout.TryPlan(wood, plots, OpsModule.EwDetachment, 7, out OpsPlot ew), "the EW detachment steers to an open pad");
            plots.Add(ew);

            var pieces = new List<OpsPiece>();
            for (int i = 0; i < plots.Count; i++) OpsBaseLayout.Expand(plots[i], 7, wood, pieces);
            for (int i = 0; i < pieces.Count; i++)
                TestRunner.Assert(!wood.Blocked(pieces[i].X, pieces[i].Z), $"{pieces[i].Prop} stands clear of the wood");

            // Blocking the central rear dirt approach stops founding.
            var ditch = new Ground { Blocked = (x, z) => MathF.Abs(x) < 4f && z > -26f && z < -20f };
            TestRunner.Assert(!OpsBaseLayout.FoundingFits(ditch, 7, out _), "no base where the rear approach is cut");

            TestRunner.Assert(!OpsBaseLayout.FoundingFits(new Ground { Height = (_, z) => 0.2f * z }, 7, out _), "no base on a 1-in-5 slope");
            TestRunner.Assert(OpsBaseLayout.FoundingFits(new Ground { Height = (_, z) => 0.05f * z }, 7, out _), "a base on a gentle slope");
        });

        TestRunner.Run("OpsBaseLayout.PlanAll: fits full 16-module MaxBase across seeds 1..24 with zero defense-seat overlap and rejects cramped ground", () =>
        {
            var plots = new List<OpsPlot>();
            var seats = new List<OpsDefenseSlot>();
            OpsBaseLayout.DefenseSlots(plots, 3, 3, seats);
            TestRunner.AssertEqual(13, seats.Count, "all 13 fixed defense seats queried");

            for (int seed = 1; seed <= 24; seed++)
            {
                TestRunner.Assert(OpsBaseLayout.PlanAll(new Ground(), OpsBaseLayout.MaxBase, seed, plots), $"seed {seed}: 16-module MaxBase fits open ground");
                TestRunner.AssertEqual(OpsBaseLayout.MaxBase.Length, plots.Count, "one plot per module");
                for (int i = 0; i < plots.Count; i++)
                {
                    TestRunner.AssertEqual(OpsBaseLayout.MaxBase[i], plots[i].Module, $"plot {i} is the {OpsBaseLayout.MaxBase[i]}'s");
                    OpsBaseLayout.CargoSpot(plots[i], out float kx, out float kz);
                    for (int s = 0; s < seats.Count; s++)
                    {
                        float pd = MathF.Sqrt((plots[i].X - seats[s].X) * (plots[i].X - seats[s].X) + (plots[i].Z - seats[s].Z) * (plots[i].Z - seats[s].Z));
                        float kd = MathF.Sqrt((kx - seats[s].X) * (kx - seats[s].X) + (kz - seats[s].Z) * (kz - seats[s].Z));
                        TestRunner.Assert(pd >= OpsBaseLayout.DefensePadSepM - 1e-3f,
                            $"seed {seed}: {plots[i].Module} truck pad clears defense seat {seats[s].SlotId} ({pd:0.0} m >= {OpsBaseLayout.DefensePadSepM:0.0} m)");
                        TestRunner.Assert(kd >= OpsBaseLayout.DefenseKitSepM - 1e-3f,
                            $"seed {seed}: {plots[i].Module} kit cluster clears defense seat {seats[s].SlotId} ({kd:0.0} m >= {OpsBaseLayout.DefenseKitSepM:0.0} m)");
                    }
                }
            }

            // Blocking outer dispersal (r > 38 m) lets a CommandPost found, but rejects a full 10-module base.
            var cramped = new Ground { Blocked = (x, z) => x * x + z * z > 38f * 38f };
            TestRunner.Assert(!OpsBaseLayout.PlanAll(cramped, OpsBaseLayout.FullBase, 9, plots), "no full base when outer dispersal is blocked");
            TestRunner.Assert(OpsBaseLayout.PlanAll(cramped, new[] { OpsModule.CommandPost }, 9, plots) && plots.Count == 1, "a command post still founds on cramped ground");
        });

        TestRunner.Run("OpsBaseLayout localized FieldWorks: zero walls/gates/towers/slabs, Core L3 never auto-fortifies, WorkSlots stable", () =>
        {
            var ground = new Ground();
            List<OpsPlot> fullPlots = Grow(ground, 55, OpsBaseLayout.FullBase);
            var works = new List<OpsPiece>();

            // Unfortified Core L1..L3 emits zero walls, zero slabs, zero MG nests (Core L3 never auto-fortifies!).
            for (byte core = 1; core <= 3; core++)
            {
                works.Clear();
                OpsBaseLayout.FieldWorks(fullPlots, core, 0, 0, ground, works, 0, 55);
                TestRunner.AssertEqual(0, works.Count, $"Core L{core} with Fortify=0 emits zero field works");
            }

            // Security L2+ with Fortify=0 still adds the AD radar mast.
            works.Clear();
            OpsBaseLayout.FieldWorks(fullPlots, 2, 0, 2, ground, works, 0, 55);
            TestRunner.AssertEqual(1, Count(works, OpsProp.RadarMastAd), "Security L2+ adds RadarMastAd even at Fortify L0");

            // WorkSlots stay fixed at indices 0..11 across L1 -> L2 -> L3 upgrades.
            var ws1 = new List<OpsWorkSlot>();
            var ws2 = new List<OpsWorkSlot>();
            var ws3 = new List<OpsWorkSlot>();
            OpsBaseLayout.WorkSlots(fullPlots, 1, 0, 55, ws1);
            OpsBaseLayout.WorkSlots(fullPlots, 2, 1, 55, ws2);
            OpsBaseLayout.WorkSlots(fullPlots, 3, 3, 55, ws3);
            TestRunner.AssertEqual(4, ws1.Count, "Fortify L1 has 4 fixed work slots");
            TestRunner.AssertEqual(8, ws2.Count, "Fortify L2 has 8 fixed work slots");
            TestRunner.AssertEqual(OpsBaseLayout.WorkSlotCount, ws3.Count, "Fortify L3 has 12 fixed work slots");
            for (int i = 0; i < ws1.Count; i++)
                TestRunner.Assert(ws1[i].SlotId == i && ws1[i].X == ws2[i].X && ws1[i].Z == ws2[i].Z && ws2[i].X == ws3[i].X && ws2[i].Z == ws3[i].Z,
                    $"work slot {i} never shifts on L1->L2->L3");
            for (int i = 0; i < ws2.Count; i++)
                TestRunner.Assert(ws2[i].SlotId == i && ws2[i].X == ws3[i].X && ws2[i].Z == ws3[i].Z,
                    $"work slot {i} never shifts on L2->L3");

            // Fortify L1, L2, L3 never emit enclosing walls, gates, watchtowers, checkpoints, or slabs.
            for (byte fort = 1; fort <= 3; fort++)
            {
                works.Clear();
                OpsBaseLayout.FieldWorks(fullPlots, fort, fort, 2, ground, works, 0, 55);
                TestRunner.Assert(works.Count >= fort * 4, $"Fortify L{fort} emits localized field works");
                TestRunner.AssertEqual(1, Count(works, OpsProp.RadarMastAd), $"Fortify L{fort} + Security L2 emits AD radar mast");
                for (int i = 0; i < works.Count; i++)
                    TestRunner.Assert(!IsForbiddenWallOrSlabProp(works[i].Prop), $"Fortify L{fort} must not emit {works[i].Prop}");
            }
            works.Clear();
            OpsBaseLayout.FieldWorks(fullPlots, 1, 1, 0, ground, works, 0, 55);
            TestRunner.Assert(Count(works, OpsProp.SandbagArc) + Count(works, OpsProp.ScrapBarricade) >= 2, "L1 emits localized sandbag/scrap works");
            works.Clear();
            OpsBaseLayout.FieldWorks(fullPlots, 2, 2, 0, ground, works, 0, 55);
            TestRunner.Assert(Count(works, OpsProp.Hesco3) >= 2, "L2 emits spaced HESCO clusters");
            works.Clear();
            OpsBaseLayout.FieldWorks(fullPlots, 3, 3, 2, ground, works, 0, 55);
            TestRunner.Assert(Count(works, OpsProp.Twall4) >= 2 && Count(works, OpsProp.BunkerGuard) >= 1, "L3 emits localized T-wall redoubt + guard bunker");

            // Damaged work-slot bits replace only those seats with local WreckedWall rubble.
            var damaged = new List<OpsPiece>();
            OpsBaseLayout.FieldWorks(fullPlots, 3, 3, 2, ground, damaged, damagedMask: 0b0000_0000_0101, seed: 55);
            TestRunner.AssertEqual(2, Count(damaged, OpsProp.WreckedWall), "2 damaged work bits spawn 2 local WreckedWall ruins");
            TestRunner.Assert(damaged.Count < works.Count, "damaged seats drop their intact local works");

            // Destroyed plots emit charred RubbleCrater at CargoSpot (clear of parked truck); staging emits loose stores, zero PlotApron.
            var ruinPieces = new List<OpsPiece>();
            OpsBaseLayout.Stores(fullPlots[1], lost: true, ground, ruinPieces);
            TestRunner.AssertEqual(1, Count(ruinPieces, OpsProp.RubbleCrater), "destroyed plot spawns RubbleCrater");
            OpsBaseLayout.CargoSpot(fullPlots[1], out float csx, out float csz);
            TestRunner.AssertNear(csx, ruinPieces[0].X, 1e-3f, "RubbleCrater sits at CargoSpot X");
            TestRunner.AssertNear(csz, ruinPieces[0].Z, 1e-3f, "RubbleCrater sits at CargoSpot Z");
            float truckDist = MathF.Sqrt((csx - fullPlots[1].X) * (csx - fullPlots[1].X) + (csz - fullPlots[1].Z) * (csz - fullPlots[1].Z));
            TestRunner.Assert(truckDist > 9f, $"CargoSpot sits well clear of parked truck wheels ({truckDist:0.0} m)");
            var stagePieces = new List<OpsPiece>();
            OpsBaseLayout.Stores(fullPlots[1], lost: false, ground, stagePieces);
            TestRunner.AssertEqual(0, Count(stagePieces, OpsProp.PlotApron), "staging emits zero PlotApron concrete slab");
            TestRunner.Assert(stagePieces.Count >= 3, "staging emits loose pallets/gear/tarp");
        });

        TestRunner.Run("OpsBaseLayout defense slots (incl. Fortify=0/Security>0), branch tracks >10m, and FitsTruckPad OBB", () =>
        {
            var ground = new Ground();
            List<OpsPlot> plots = Grow(ground, 77, OpsBaseLayout.FullBase);
            var slots = new List<OpsDefenseSlot>();
            OpsBaseLayout.DefenseSlots(plots, 0, 0, slots);
            TestRunner.AssertEqual(0, slots.Count, "no defense upgrades = 0 live slots");
            OpsBaseLayout.DefenseSlots(plots, 0, 2, slots);
            TestRunner.AssertEqual(2, slots.Count, "Fortify=0 + Security=2 still deploys 2 mobile AA/radar escorts");
            OpsBaseLayout.DefenseSlots(plots, 1, 0, slots);
            TestRunner.AssertEqual(2, slots.Count, "Fortify L1 spawns 2 MG hides");
            OpsBaseLayout.DefenseSlots(plots, 2, 1, slots);
            TestRunner.AssertEqual(6, slots.Count, "Fortify L2 + Security L1 spawns 5 emplacements + 1 AA escort");
            OpsBaseLayout.DefenseSlots(plots, 3, 3, slots);
            TestRunner.AssertEqual(13, slots.Count, "Fortify L3 + Security L3 spawns 10 emplacements + 3 security escorts");
            for (int i = 0; i < slots.Count; i++)
                TestRunner.Assert(slots[i].SlotId >= 1 && slots[i].SlotId <= 13, $"slot {i} keeps SlotId in 1..13");

            // Branch tracks keep final alignment legs well beyond the 10 m game pathfinder cache threshold.
            var wps = new List<(float X, float Z)>();
            for (int i = 0; i < plots.Count; i++)
            {
                OpsBaseLayout.Approach(plots[i], out float ax, out float az);
                OpsBaseLayout.ParkAim(plots[i], out float px, out float pz);
                OpsBaseLayout.Merge(plots[i], out float mx, out float mz);
                float appLen = MathF.Sqrt((px - ax) * (px - ax) + (pz - az) * (pz - az));
                float mergeLen = MathF.Sqrt((mx - px) * (mx - px) + (mz - pz) * (mz - pz));
                TestRunner.AssertNear(OpsBaseLayout.ApproachDistM, appLen, 1e-3f, $"{plots[i].Module} Approach->ParkAim == 22 m");
                TestRunner.Assert(appLen > 10f, $"{plots[i].Module} Approach leg exceeds 10 m pathfinder threshold");
                TestRunner.AssertNear(OpsBaseLayout.MergeDistM, mergeLen, 1e-3f, $"{plots[i].Module} ParkAim->Merge == 14 m");

                OpsBaseLayout.InboundWaypoints(plots, plots[i], wps);
                TestRunner.AssertEqual(3, wps.Count, $"{plots[i].Module} has its own 3-point lane in");
                TestRunner.AssertNear(px, wps[wps.Count - 1].X, 1e-3f, "inbound route ends at ParkAim X");
                TestRunner.AssertNear(pz, wps[wps.Count - 1].Z, 1e-3f, "inbound route ends at ParkAim Z");

                OpsBaseLayout.OutboundWaypoints(plots, plots[i], wps);
                TestRunner.AssertEqual(4, wps.Count, $"{plots[i].Module} has 4-point outbound branch track");
                OpsBaseLayout.Exit(plots, out float ex, out float ez);
                TestRunner.AssertNear(ex, wps[wps.Count - 1].X, 1e-3f, "outbound route ends at Front Exit X");
                TestRunner.AssertNear(ez, wps[wps.Count - 1].Z, 1e-3f, "outbound route ends at Front Exit Z");
            }

            // FitsTruckPad checks OBB tolerance cleanly for stock trucks and wider/longer AFVs/SPAAGs.
            var pad = new OpsPlot(OpsModule.Battery, 1, 1, 20f, 10f, 0f);
            TestRunner.Assert(OpsBaseLayout.FitsTruckPad(pad, 20f, 10f, 0f, OpsBaseLayout.TruckHalfW, OpsBaseLayout.TruckHalfL), "centered truck fits");
            TestRunner.Assert(!OpsBaseLayout.FitsTruckPad(pad, 20f, 10f, 50f, OpsBaseLayout.TruckHalfW, OpsBaseLayout.TruckHalfL), "crooked 50 deg truck rejected");
            TestRunner.Assert(OpsBaseLayout.FitsTruckPad(pad, 21.8f, 11.2f, 10f, OpsBaseLayout.TruckHalfW, OpsBaseLayout.TruckHalfL), "small stock truck gets extra slack inside MaxTruck envelope");
            TestRunner.Assert(!OpsBaseLayout.FitsTruckPad(pad, 22.0f, 10f, 0f, OpsBaseLayout.MaxTruckHalfW, OpsBaseLayout.MaxTruckHalfL), "oversized AFV/SPAAG rejected when shifted 2.0 m laterally");
            TestRunner.Assert(!OpsBaseLayout.FitsTruckPad(pad, 20f, 12.6f, 0f, OpsBaseLayout.MaxTruckHalfW, OpsBaseLayout.MaxTruckHalfL), "oversized AFV/SPAAG rejected when shifted 2.6 m longitudinally");
        });

        TestRunner.Run("OpsBaseLayout lanes: no truck has to turn hard beside its pad, on any plot of 60 full bases", () =>
        {
            var plots = new List<OpsPlot>();
            var lane = new List<(float X, float Z)>();
            for (int seed = 0; seed < 60; seed++)
            {
                TestRunner.Assert(OpsBaseLayout.PlanAll(new Ground(), OpsBaseLayout.MaxBase, seed, plots), $"seed {seed} plans on flat ground");
                foreach (OpsPlot p in plots)
                {
                    OpsBaseLayout.InboundWaypoints(plots, in p, lane);
                    float turn = 0f;
                    for (int i = 1; i < lane.Count - 1; i++)
                    {
                        float inX = lane[i].X - lane[i - 1].X, inZ = lane[i].Z - lane[i - 1].Z, outX = lane[i + 1].X - lane[i].X, outZ = lane[i + 1].Z - lane[i].Z;
                        turn = MathF.Max(turn, MathF.Abs(MathF.Atan2(inX * outZ - inZ * outX, inX * outX + inZ * outZ)) * 180f / MathF.PI);
                        TestRunner.Assert(inX * inX + inZ * inZ >= 29.9f * 29.9f, $"seed {seed} {p.Module}: 30 m to settle on the lane");
                    }
                    // Over 60 degrees the game floors the throttle, over 90 it drops the goal.
                    TestRunner.Assert(turn < 45f, $"seed {seed} {p.Module} at {p.X:0}, {p.Z:0} turns {turn:0} degrees");
                }
            }
        });

        TestRunner.Run("OpsBaseLayout second go: a truck from afar aims short of its pad, one close by a little past it", () =>
        {
            TestRunner.Assert(OpsBaseLayout.SecondGoAhead(4f) > 2f, "close by, the game stops a truck 5 m before its goal");
            TestRunner.AssertNear(-4f, OpsBaseLayout.SecondGoAhead(25f), 0.01f, "from afar it rolls on, as on the way in");
            TestRunner.AssertNear(0f, OpsBaseLayout.SecondGoAhead(-3f), 0.01f, "past the pad there is no way back, so nothing further on");
        });

        TestRunner.Run("OpsBaseLayout adaptive micro-nudge siting, ApproachClear, and ScorePlots flatness ranking", () =>
        {
            var flat = new Ground();
            var plots = new List<OpsPlot>();
            TestRunner.Assert(OpsBaseLayout.PlanAll(flat, OpsBaseLayout.FullBase, 19, plots), "flat open ground plans FullBase");
            TestRunner.Assert(OpsBaseLayout.ApproachClear(flat), "flat ground has clear approach corridor");
            float flatScore = OpsBaseLayout.ScorePlots(flat, plots, out float flatSpread);
            TestRunner.Assert(flatSpread < 0.01f, "flat ground spread is zero");

            var gentle = new Ground { Height = (_, z) => 0.04f * z };
            float gentleScore = OpsBaseLayout.ScorePlots(gentle, plots, out _);
            TestRunner.Assert(gentleScore > flatScore, "ScorePlots ranks flat ground strictly better than sloped ground");

            var cutRear = new Ground { Blocked = (x, z) => MathF.Abs(x) < 4f && z < -48f && z > -56f };
            TestRunner.Assert(!OpsBaseLayout.ApproachClear(cutRear), "ApproachClear flags blocked rear lane");
            float cutScore = OpsBaseLayout.ScorePlots(cutRear, plots, out _);
            TestRunner.Assert(cutScore > flatScore + 3.0f, "ScorePlots penalizes blocked approach lane");

            // Pepper a band-1 spot with small boulders right on plot[1]'s centre: micro-nudge fallback still places all 10 modules!
            OpsPlot target = plots[1];
            var bouldered = new Ground
            {
                Blocked = (x, z) => MathF.Abs(x - target.X) < 3.5f && MathF.Abs(z - target.Z) < 3.5f,
            };
            var nudged = new List<OpsPlot>();
            TestRunner.Assert(OpsBaseLayout.PlanAll(bouldered, OpsBaseLayout.FullBase, 19, nudged), "micro-nudge fallback still fits all 10 modules around local boulders");
            TestRunner.AssertEqual(OpsBaseLayout.FullBase.Length, nudged.Count, "all modules placed with micro-nudge");
            for (int i = 0; i < nudged.Count; i++)
                TestRunner.Assert(!bouldered.Blocked(nudged[i].X, nudged[i].Z), $"{nudged[i].Module} pad clears the boulder");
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
            TestRunner.AssertEqual("Place FOB $15M", MfdStrings.Operations.PlaceFobFormat(OpsEconomy.FormatMoney(OpsDoctrine.FoundCost)), "place button ($15M)");
            TestRunner.AssertEqual("Move FOB $5M", MfdStrings.Operations.Move(OpsEconomy.FormatMoney(OpsDoctrine.RelocateCost)), "move button ($5M)");
            TestRunner.AssertEqual("Reinforce $5M", MfdStrings.Operations.Reinforce(OpsEconomy.FormatMoney(OpsDoctrine.ReinforceCost)), "reinforce button ($5M)");
            TestRunner.AssertEqual("Need $15M to found a FOB" + dot + "you have $8M", MfdStrings.Operations.NeedFundsToFound("$15M", "$8M"), "short of Funds to found");
            TestRunner.AssertEqual("Need $10M" + dot + "you have $4M", MfdStrings.Operations.NeedFunds("$10M", "$4M"), "short of Funds for module");
            TestRunner.AssertEqual("Need 20 OP" + dot + "you have 12 OP", MfdStrings.Operations.NeedOp("20 OP", "12 OP"), "short of OP for ability");

            TestRunner.AssertEqual("Your FOB" + dot + "Maris Airport" + dot + "Online",
                MfdStrings.ChartReadout.Fob(MfdStrings.ChartReadout.YourFob, "Maris Airport", MfdStrings.ChartReadout.FobOnline, null), "no progress");
            TestRunner.AssertEqual("Your FOB" + dot + "Maris Airport" + dot + "Setting up" + dot + "3 trucks inbound" + dot + "ETA 2:52",
                MfdStrings.ChartReadout.Fob(MfdStrings.ChartReadout.YourFob, "Maris Airport", MfdStrings.ChartReadout.FobSettingUp,
                    MfdStrings.ChartReadout.Trucks(3) + dot + MfdStrings.ChartReadout.Eta(172)), "with progress");
        });

        TestRunner.Run("The AI builds round a module its ground has no room for, and stops when nothing is left", () =>
        {
            var levels = new byte[OpsDoctrine.BranchCount];
            TestRunner.Assert(OpsDoctrine.TryNextAiModule(1, 1, levels, out OpsModule first), "a new base has a next step");
            TestRunner.Assert(OpsDoctrine.TryNextAiModule(1, 1, levels, out OpsModule second, 1u << (int)first) && second != first, $"without {first} it builds something else");
            TestRunner.Assert(!OpsDoctrine.TryNextAiModule(1, 1, levels, out _, uint.MaxValue), "no room for anything: it waits");
        });

        TestRunner.Run("OPS map prompts all tell the player to right-click: the button every map tool uses, never a left click or RMB", () =>
        {
            string[] prompts =
            {
                MfdStrings.Operations.PromptPlaceFob, MfdStrings.Operations.PromptMoveFob, MfdStrings.Operations.PromptTarget,
                MfdStrings.Operations.PromptAim("JAM RADAR"),
                MfdStrings.Operations.FooterPlaceFob, MfdStrings.Operations.FooterMoveFob,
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
                new WarOpsBaseView(6, 1, false, true, 11, 0f, 0f, 0f, WarOpsBasePhase.Online, 1, 0, 0f, 0f, new[] { 40 }),
                new WarOpsBaseView(7, 1, true, true, 12, 100f, 200f, 90f, WarOpsBasePhase.SettingUp, 0, 3, 147f, 172f, new[] { 41, 42 }),
            };
            WarState.BindOpsBases(() => bases);
            TestRunner.AssertEqual(2, WarState.OpsBases.Count, "the bound list");
            WarOpsBaseView b = WarState.OpsBases[1];
            TestRunner.Assert(b.Id == 7 && b.Side == 1 && b.Own && b.Tracked && b.ZoneId == 12, "identity");
            TestRunner.Assert(b.X == 100f && b.Z == 200f && b.Heading == 90f, "position");
            TestRunner.Assert(b.Phase == WarOpsBasePhase.SettingUp && b.Core == 0 && b.Inbound == 3 && b.FirstEta == 147f && b.LastEta == 172f, "progress");
            TestRunner.Assert(WarState.OwnOpsSite(42), "a site of the player's own FOB");
            TestRunner.Assert(!WarState.OwnOpsSite(40), "a teammate's site is not theirs");
            TestRunner.Assert(!WarState.OwnOpsSite(0), "nor is the satellite, which belongs to no FOB");
            WarState.ClearBindings();
            TestRunner.AssertEqual(0, WarState.OpsBases.Count, "ClearBindings drops the bases with the rest of OPS");
            TestRunner.Assert(!WarState.OwnOpsSite(42), "no base, no own site");
        });

        TestRunner.EndSuite();
    }

    private static OpsFobModule FobUp(OpsModule module) => new OpsFobModule(module, true, false, 0f);

    private static OpsFobModule FobInbound(OpsModule module, float eta) => new OpsFobModule(module, false, true, eta);

    private static bool IsForbiddenWallOrSlabProp(OpsProp prop) => prop is
        OpsProp.Watchtower or OpsProp.Gate or OpsProp.CheckpointHeavy or OpsProp.BarrierHesco6 or
        OpsProp.HescoDivider or OpsProp.JerseyBarrier6 or OpsProp.HubPad or OpsProp.PlotApron or
        OpsProp.RoadPlate or OpsProp.PadGravel;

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
