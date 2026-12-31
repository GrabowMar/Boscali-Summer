using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain;

namespace BoscaliSummer.Tests.Suites;

/// <summary>Tests SectorModifierStack, unified archetypes, plant overlay/revert, reserve imports, Defense preset, and sector supply propagation.</summary>
internal static class SectorEconomyTests
{
    private const byte Blu = 1, Red = 2;

    public static void Run()
    {
        TestRunner.BeginSuite("Sector Economy (ModifierStack, Archetypes, Plants, Supply & Presets)");

        TestRunner.Run("SectorModifierStack applies Flat -> additive Pct -> More -> clamp and removes cleanly by source", () =>
        {
            var stack = new SectorModifierStack();
            stack.Add(new SectorMod(SectorEconomyModel.StatFactoryOutput, SectorModKind.Flat, 0.20f, "flatA"));
            stack.Add(new SectorMod(SectorEconomyModel.StatFactoryOutput, SectorModKind.Pct, 0.25f, "pctA"));
            stack.Add(new SectorMod(SectorEconomyModel.StatFactoryOutput, SectorModKind.Pct, 0.15f, "pctB"));
            stack.Add(new SectorMod(SectorEconomyModel.StatFactoryOutput, SectorModKind.More, 0.50f, "moreA"));
            // (1.0 + 0.20) * (1.0 + 0.25 + 0.15) * 0.50 = 1.20 * 1.40 * 0.50 = 0.84
            TestRunner.AssertNear(0.84f, stack.Evaluate(SectorEconomyModel.StatFactoryOutput, 1f), 1e-4f, "exact evaluation order");

            // Clamps at [0.25, 2.00]
            stack.Add(new SectorMod(SectorEconomyModel.StatFactoryOutput, SectorModKind.Pct, 5.0f, "huge"));
            TestRunner.AssertNear(2.00f, stack.Evaluate(SectorEconomyModel.StatFactoryOutput, 1f), 1e-4f, "upper clamp 2.00");
            stack.RemoveBySource("huge");
            stack.RemoveBySource("flatA");
            stack.RemoveBySource("pctA");
            stack.RemoveBySource("pctB");
            stack.RemoveBySource("moreA");
            TestRunner.AssertNear(1.00f, stack.Evaluate(SectorEconomyModel.StatFactoryOutput, 1f), 1e-4f, "exact baseline restored");
        });

        TestRunner.Run("all 8 unified archetypes resolve and standing plants overlay then revert cleanly", () =>
        {
            foreach (WarSectorArchetype arch in Enum.GetValues(typeof(WarSectorArchetype)))
            {
                if (arch == WarSectorArchetype.None) continue;
                var stack = new SectorModifierStack();
                SectorEconomyModel.PushArchetypeMods(stack, 1, arch);
                TestRunner.Assert(stack.Count > 0, $"archetype {arch} pushes modifiers");
                stack.RemoveBySource(SectorEconomyModel.ArchetypeSourceId(1));
                TestRunner.AssertEqual(0, stack.Count, $"archetype {arch} removes cleanly");
            }

            byte fuelBit = (byte)(1 << (int)WarResource.Fuel);
            TestRunner.AssertEqual(WarSectorArchetype.FuelBasin,
                SectorEconomyModel.ResolveArchetype(WarSectorArchetype.IndustrialHub, fuelBit),
                "standing Fuel plant overlays structural IndustrialHub");
            TestRunner.AssertEqual(WarSectorArchetype.IndustrialHub,
                SectorEconomyModel.ResolveArchetype(WarSectorArchetype.IndustrialHub, 0),
                "destroyed Fuel plant reverts to IndustrialHub");
        });

        TestRunner.Run("EvaluateSector derives Fuel/Munitions/Components/Nuclear and cuts output when interdicted", () =>
        {
            var model = new WarModel();
            model.SetGraph(new[]
            {
                new Zone(1, "Alpha", WarZoneKind.Airbase, 0f, 0f, owner: Blu),
                new Zone(2, "Forge", WarZoneKind.Factory, 3000f, 0f, owner: Blu),
                new Zone(3, "Harbor", WarZoneKind.Port, 6000f, 0f, owner: Blu),
                new Zone(4, "Ops", WarZoneKind.OpsSite, 9000f, 0f, owner: Blu),
            }, new[] { new Link(1, 1, 2), new Link(2, 2, 3), new Link(3, 3, 4) }, gameTime: 10f);

            var fac = new SectorFactoryCount { Intact = 2, Damaged = 1 };
            SectorEconomyOutput full = SectorEconomyModel.EvaluateSector(
                model, 1, Blu, new[] { 1, 2, 3, 4 }, corridorDegree: 2, isFrontline: true,
                supply01: 1.0f, underInterdiction: false, factories: fac);
            SectorEconomyOutput dry = SectorEconomyModel.EvaluateSector(
                model, 1, Blu, new[] { 1, 2, 3, 4 }, corridorDegree: 2, isFrontline: true,
                supply01: 0.0f, underInterdiction: true, factories: fac);

            TestRunner.Assert(full.Fuel > 0 && full.Munitions > 0 && full.Components > 0 && full.Nuclear > 0, "all 4 resources derived");
            TestRunner.Assert(dry.Fuel < full.Fuel && dry.Munitions < full.Munitions, "cut supply drops yields");
            TestRunner.Assert(dry.UnderInterdiction, "interdiction flag propagated");
            TestRunner.AssertNear(0.50f, SectorEconomyModel.ComputeSupplyEfficiency(0f), 1e-4f, "supply eff floor 0.50");
            TestRunner.AssertNear(1.00f, SectorEconomyModel.ComputeSupplyEfficiency(0.60f), 1e-4f, "full supply at 0.60");
            TestRunner.AssertNear(0.75f, SectorEconomyModel.EvaluateSectorGarrisonDefense(WarSectorArchetype.None, 0.0f), 1e-4f, "cut-off defense 0.75");
            TestRunner.AssertNear(1.25f, SectorEconomyModel.EvaluateSectorGarrisonDefense(WarSectorArchetype.FortifiedGate, 1.0f), 1e-4f, "FortifiedGate +25%");
            TestRunner.AssertNear(0.50f, SectorEconomyModel.StrategicReserveImportFraction, 1e-4f, "50% reserve import floor");
        });

        TestRunner.Run("WarEconomyPreset.Defense keeps ordinal 3 and configures balanced defense focus", () =>
        {
            TestRunner.AssertEqual(3, (int)WarEconomyPreset.Defense, "Defense keeps wire ordinal 3");
            var model = new WarModel();
            model.SetGraph(new[] { new Zone(1, "A", WarZoneKind.Factory, 0, 0, owner: Blu) }, Array.Empty<Link>(), gameTime: 1f);
            TestRunner.Assert(WarCategoryProduction.ApplyEconomyPreset(model, Blu, WarEconomyPreset.Defense).Accepted, "apply Defense preset");
            WarSideCategoryState prod = model.GetOrCreateSideState(Blu).Production;
            TestRunner.AssertEqual(4, prod.Points[(int)WarProductionCategory.SamSupport], "Defense preset sets SAM/Support = 4");
            TestRunner.AssertEqual(2, prod.Points[(int)WarProductionCategory.ArmorMech], "Defense preset sets Armor/Mech = 2");
        });

        TestRunner.Run("WarPlantSites prefers distinct sectors before doubling up", () =>
        {
            var zones = new[]
            {
                new WarZoneView(1, "S1A", WarZoneKind.Factory, 0f, 0f, 1500f, Blu, 0, 0.8f, 1f, 0f, sectorId: 1),
                new WarZoneView(2, "S1B", WarZoneKind.Town, 1500f, 0f, 1500f, Blu, 0, 0.8f, 1f, 0f, sectorId: 1),
                new WarZoneView(3, "S2A", WarZoneKind.Factory, 15000f, 0f, 1500f, Blu, 0, 0.8f, 1f, 0f, sectorId: 2),
                new WarZoneView(4, "S3A", WarZoneKind.Airbase, 30000f, 0f, 1500f, Red, 0, 0.8f, 1f, 0f, sectorId: 3),
            };
            var taken = new HashSet<int> { 1 };
            var outList = new List<int>();
            WarPlantSites.Candidates(zones, WarResource.Fuel, outList, taken);
            TestRunner.Assert(outList.Count > 0, "candidates returned");
            TestRunner.AssertEqual(3, outList[0], "prefers untaken sector zone over taken sector");
        });

        TestRunner.Run("PropagateSectorSupply drops cut-off sectors and respects convoy interdiction and OpsCostFactor bounds", () =>
        {
            var model = new WarModel();
            model.SetGraph(new[]
            {
                new Zone(1, "Base", WarZoneKind.Factory, 0f, 0f, owner: Blu),
                new Zone(2, "Mid", WarZoneKind.Town, 5000f, 0f, owner: Blu),
                new Zone(3, "Cut", WarZoneKind.Town, 10000f, 0f, owner: Red),
                new Zone(4, "Iso", WarZoneKind.Town, 15000f, 0f, owner: Blu),
            }, new[] { new Link(1, 1, 2, lengthM: 5000f), new Link(2, 2, 3, lengthM: 5000f) }, gameTime: 10f);

            var ids = new[] { 1, 2, 3, 4 };
            var zids = new[] { new[] { 1 }, new[] { 2 }, new[] { 3 }, new[] { 4 } };
            var owners = new byte[] { Blu, Blu, Red, Blu };
            var linkViews = new[]
            {
                new WarSectorLinkView(1, 1, 2, 5000f, supplyFlow01: 0.25f, isSeaOrAirOnly: false, isFrontline: false, entrenchProgress01: 0f, zoneLinkIds: new[] { 1 }),
            };
            model.Links[0].SupplyFlow = 0.25f;
            var sup = new Dictionary<int, float>();
            WarSupplyLogic.PropagateSectorSupply(model, Blu, ids, zids, owners, linkViews, sup);
            TestRunner.Assert(sup[1] > 0.9f, "factory seed sector full supply");
            TestRunner.Assert(sup[2] > 0f && sup[2] < 0.3f, "interdicted corridor cuts downstream supply");
            TestRunner.AssertNear(0f, sup[4], 1e-4f, "disconnected sector isolated");

            float opsFactor = WarSupplyLogic.GetOpsCostFactor(model, Blu);
            TestRunner.Assert(opsFactor >= 0.85f && opsFactor <= 1.00f, $"OpsCostFactor {opsFactor} in [0.85, 1.00]");
        });

        TestRunner.Run("CivicCenter=9 eliminates empty sectors, neutral sectors preview CashPerMin>=2, and bounty clamps [$20M,$65M]", () =>
        {
            TestRunner.AssertEqual(9, (int)WarSectorArchetype.CivicCenter, "CivicCenter ordinal == 9");
            TestRunner.AssertEqual("CIV +25% MP", WarSectorArchetypeInfo.DefaultBonusTag(WarSectorArchetype.CivicCenter), "CivicCenter tag");
            TestRunner.Assert(!string.IsNullOrEmpty(WarSectorArchetypeInfo.BonusSummary(WarSectorArchetype.CivicCenter)), "CivicCenter summary non-empty");

            // Single town with zero special hubs resolves to CivicCenter (never empty None).
            var arch = SectorEconomyModel.ResolveStructuralArchetype(towns: 1, airbases: 0, factories: 0, ports: 0, corridorDegree: 1, enemyAdjacent: false);
            TestRunner.AssertEqual(WarSectorArchetype.CivicCenter, arch, "fallback archetype is CivicCenter");

            var model = new WarModel();
            model.SetGraph(new[] { new Zone(1, "Town", WarZoneKind.Town, 0f, 0f, owner: 0) }, Array.Empty<Link>(), gameTime: 10f);
            SectorEconomyOutput neutralOut = SectorEconomyModel.EvaluateSector(
                model, 1, owner: 0, new[] { 1 }, corridorDegree: 1, isFrontline: false,
                supply01: 0f, underInterdiction: false, factories: default);
            TestRunner.Assert(neutralOut.CashPerMin >= 2, $"neutral sector previews CashPerMin >= 2 (got {neutralOut.CashPerMin})");
            TestRunner.Assert(neutralOut.ManpowerPerMin > 0, "neutral sector previews Manpower");

            int minBounty = SectorEconomyModel.ComputeCaptureBountyM(in neutralOut, airbaseCount: 0);
            int fortBounty = SectorEconomyModel.ComputeCaptureBountyM(in neutralOut, airbaseCount: 0, fortressAnchor: true);
            int maxBounty = SectorEconomyModel.ComputeCaptureBountyM(in neutralOut, airbaseCount: 10, fortressAnchor: true);
            TestRunner.Assert(minBounty >= 20 && minBounty <= 65, $"min bounty {minBounty} in [20,65]");
            TestRunner.Assert(fortBounty >= minBounty, $"fortress bounty {fortBounty} >= non-fortress {minBounty}");
            TestRunner.AssertEqual(65, maxBounty, "capture bounty clamps at $65M");

            // Fortress defense modifier adds +35% and removes cleanly by source id.
            var fStack = new SectorModifierStack();
            SectorEconomyModel.PushFortressDefenseMod(fStack, 7, fortressIntact: true);
            TestRunner.AssertNear(1.35f, fStack.Evaluate(SectorEconomyModel.StatGarrisonDefense, 1f), 1e-4f, "fortress adds +35% def");
            SectorEconomyModel.PushFortressDefenseMod(fStack, 7, fortressIntact: false);
            TestRunner.AssertNear(1.00f, fStack.Evaluate(SectorEconomyModel.StatGarrisonDefense, 1f), 1e-4f, "breached fortress removes def mod");
            TestRunner.AssertNear(1.60f, SectorEconomyModel.EvaluateSectorGarrisonDefense(WarSectorArchetype.FortifiedGate, 1f, fortressIntact: true), 1e-4f, "FortifiedGate + Fortress = 1.60");
        });

        TestRunner.EndSuite();
    }
}
