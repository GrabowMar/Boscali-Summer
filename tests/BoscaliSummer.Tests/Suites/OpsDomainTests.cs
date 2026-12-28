using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Support.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class OpsDomainTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("11. Support OPS Domain (Definitions, Planner & AI)");

        TestRunner.Run("FOB ground is enemy held only when the nearest zone is another side's", () =>
        {
            var zones = new[]
            {
                new WarZoneView(1, "Own", WarZoneKind.Airbase, 0f, 0f, 1500f, 1, 0, 1f, 1f, 0f),
                new WarZoneView(2, "Theirs", WarZoneKind.Airbase, 6000f, 0f, 1500f, 2, 0, 1f, 1f, 0f),
                new WarZoneView(3, "Open", WarZoneKind.Airbase, 0f, 9000f, 1500f, 0, 0, 1f, 1f, 0f),
            };
            TestRunner.Assert(!OpsPlanner.EnemyHeld(zones, 1, 1000f, 0f), "own ground");
            TestRunner.Assert(OpsPlanner.EnemyHeld(zones, 1, 5000f, 0f), "enemy ground");
            TestRunner.Assert(!OpsPlanner.EnemyHeld(zones, 1, 0f, 8000f), "neutral ground");
            TestRunner.Assert(!OpsPlanner.EnemyHeld(Array.Empty<WarZoneView>(), 1, 0f, 0f), "no zones");

            TestRunner.AssertNear(5000f, OpsPlanner.FrontDistanceM(zones, 1, 1000f, 0f), 1e-2f, "the front is the nearest zone another side holds");
            TestRunner.AssertNear(1000f, OpsPlanner.FrontDistanceM(zones, 2, 1000f, 0f), 1e-2f, "for the other side too");
            TestRunner.Assert(float.IsInfinity(OpsPlanner.FrontDistanceM(new[] { zones[0], zones[2] }, 1, 0f, 0f)), "neutral ground is no front");
        });

        TestRunner.Run("OpsDefinitions enables all 13 WarOpsActionId entries across 4 families and 6 site kinds", () =>
        {
            IReadOnlyList<OpsActionDef> all = OpsDefinitions.AllActions;
            TestRunner.AssertEqual(13, all.Count, "all 13 OPS actions defined");

            var seenActions = new HashSet<WarOpsActionId>();
            var seenFamilies = new HashSet<WarOpsFamily>();
            var seenSites = new HashSet<WarOpsSiteKind>();
            var seenTags = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < all.Count; i++)
            {
                OpsActionDef d = all[i];
                TestRunner.Assert(seenActions.Add(d.ActionId), $"unique ActionId {d.ActionId}");
                TestRunner.Assert(d.Enabled, $"{d.ActionId} is enabled in M6");
                seenFamilies.Add(d.Family);
                seenSites.Add(d.RequiredSite);
                TestRunner.Assert(!string.IsNullOrEmpty(d.Label), $"{d.ActionId} has label");
                TestRunner.Assert(!string.IsNullOrEmpty(d.EffectStat), $"{d.ActionId} has EffectStat");
                TestRunner.Assert(seenTags.Add(d.EffectTag), $"{d.ActionId} has unique EffectTag {d.EffectTag}");
                TestRunner.Assert(d.Cost > 0f && d.DurationS > 0f && d.RangeM > 0f && d.CooldownS > 0f,
                    $"{d.ActionId} has positive cost/duration/range/cooldown");
            }

            TestRunner.AssertEqual(4, seenFamilies.Count, "all 4 OPS families covered");
            TestRunner.AssertEqual(6, seenSites.Count, "all 6 OPS site kinds covered");

            TestRunner.Assert(OpsDefinitions.TryGetAction(WarOpsActionId.JamRadar, out OpsActionDef jam), "JamRadar present");
            TestRunner.AssertEqual(WarOpsSiteKind.EwTruck, jam.RequiredSite, "JamRadar requires EwTruck");
            TestRunner.AssertEqual("air_defense", jam.EffectStat, "JamRadar targets air_defense");
            TestRunner.AssertNear(0.55f, jam.EffectFactor, 1e-4f, "JamRadar factor is 0.55");

            TestRunner.Assert(OpsDefinitions.TryGetAction(WarOpsActionId.AdNetDown, out OpsActionDef adNet), "AdNetDown present");
            TestRunner.AssertNear(0.20f, adNet.EffectFactor, 1e-4f, "AdNetDown air_defense drop is 0.20");
            TestRunner.Assert(OpsDefinitions.TryGetAction(WarOpsActionId.CommsBlackout, out OpsActionDef blackout), "CommsBlackout present");
            TestRunner.AssertEqual("comms_blackout", blackout.EffectStat, "CommsBlackout targets comms_blackout");
            TestRunner.Assert(OpsDefinitions.TryGetAction(WarOpsActionId.Lase, out OpsActionDef lase), "Lase present");
            TestRunner.AssertEqual("strike_accuracy", lase.EffectStat, "Lase targets strike_accuracy");
        });

        TestRunner.Run("OpsPlanner enforces range filter, <= 4 balanced choices, and Before preview", () =>
        {
            List<OpsSiteRecord> sites = CreateAllSixSites(side: 1);
            var choices = new List<WarOpsActionChoice>(8);

            // Hostile front zone in range of all 6 sites: <= 4 choices, balanced across all 4 families
            OpsPlanner.ComputeActionsAt(sites, 1, 2, 5000f, 0f, 100f, 10f, "Primeva Radar", true, choices);
            TestRunner.AssertEqual(OpsPlanner.MaxContextualChoices, choices.Count, "4 choices when all 4 families in range");

            var families = new HashSet<WarOpsFamily>();
            for (int i = 0; i < choices.Count; i++)
            {
                families.Add(choices[i].Family);
                TestRunner.Assert(choices[i].Available, $"{choices[i].ActionId} available");
                string expectedCost = "-" + OpsEconomy.FormatOp(choices[i].Cost);
                TestRunner.Assert(choices[i].PreviewLine.Contains(expectedCost, StringComparison.Ordinal),
                    $"{choices[i].ActionId} PreviewLine includes OP cost ({expectedCost}): {choices[i].PreviewLine}");
                TestRunner.Assert(!choices[i].PreviewLine.Contains("POOL", StringComparison.Ordinal),
                    $"{choices[i].ActionId} PreviewLine does not mention POOL: {choices[i].PreviewLine}");
            }
            TestRunner.AssertEqual(4, families.Count, "contextual picker surfaces 1 choice per family when all 4 available");

            // Friendly zone filters out offensive strike/jam actions, keeps defensive recon/watch/ASAT
            OpsPlanner.ComputeActionsAt(sites, 1, 1, 5000f, 0f, 100f, 10f, "Boscali Main", false, choices);
            TestRunner.Assert(choices.Count > 0 && choices.Count <= OpsPlanner.MaxContextualChoices,
                $"friendly zone returns <= 4 defensive/space choices (got {choices.Count})");
            for (int i = 0; i < choices.Count; i++)
            {
                TestRunner.Assert(choices[i].ActionId != WarOpsActionId.Barrage &&
                    choices[i].ActionId != WarOpsActionId.AdNetDown,
                    $"friendly zone omits offensive action {choices[i].ActionId}");
            }

            // Range filter: at 60km, only DataCenter (80km) and LaunchPad ASAT (200km) remain in range
            OpsPlanner.ComputeActionsAt(sites, 1, 2, 60000f, 0f, 100f, 10f, "Deep Airbase", true, choices);
            TestRunner.Assert(choices.Count > 0 && choices.Count <= OpsPlanner.MaxContextualChoices, "long-range cyber/space choices present");
            for (int i = 0; i < choices.Count; i++)
            {
                TestRunner.Assert(choices[i].Family == WarOpsFamily.Cyber || choices[i].Family == WarOpsFamily.Space,
                    $"60km target only includes Cyber or Space (got {choices[i].ActionId})");
            }

            // Beyond every ground asset's reach (250km) and outside the satellite's 30km footprint, no actions apply
            OpsPlanner.ComputeActionsAt(sites, 1, 2, 250000f, 0f, 100f, 10f, "Far Zone", true, choices);
            TestRunner.AssertEqual(0, choices.Count, "250km target outside satellite 30km footprint offers 0 choices until repositioned");

            // Repositioning the satellite over the 250km target immediately brings Orbital Scan and GMTI into footprint
            sites[2].X = 250000f;
            OpsPlanner.ComputeActionsAt(sites, 1, 2, 250000f, 0f, 100f, 10f, "Far Zone", true, choices);
            TestRunner.Assert(choices.Count > 0, "repositioned satellite brings far target into footprint");
            for (int i = 0; i < choices.Count; i++)
                TestRunner.Assert(choices[i].ActionId == WarOpsActionId.ReconPass || choices[i].ActionId == WarOpsActionId.MoverTracking,
                    $"repositioned satellite offers Orbital Scan / GMTI (got {choices[i].ActionId})");
            sites[2].X = 0f;

            // Insufficient OP keeps choices visible as unavailable with reason
            OpsPlanner.ComputeActionsAt(sites, 1, 2, 5000f, 0f, 5f, 10f, "Primeva Radar", true, choices);
            TestRunner.Assert(choices.Count > 0, "low OP still shows in-range choices");
            for (int i = 0; i < choices.Count; i++)
            {
                TestRunner.Assert(!choices[i].Available, $"{choices[i].ActionId} marked unavailable when OP < Cost");
                TestRunner.Assert(choices[i].PreviewLine.Contains("Need ", StringComparison.Ordinal) &&
                    choices[i].PreviewLine.Contains(" OP", StringComparison.Ordinal),
                    $"{choices[i].ActionId} low-OP preview states OP requirement: {choices[i].PreviewLine}");
            }

            // Destroyed site omits its actions
            for (int i = 0; i < sites.Count; i++) sites[i].Alive = false;
            OpsPlanner.ComputeActionsAt(sites, 1, 2, 5000f, 0f, 100f, 10f, "Primeva Radar", true, choices);
            TestRunner.AssertEqual(0, choices.Count, "all sites destroyed returns 0 choices");
        });

        TestRunner.Run("OpsPlanner.TrySelectSite handles cooldown/busy and site-death cancellation", () =>
        {
            List<OpsSiteRecord> sites = CreateAllSixSites(side: 1);
            TestRunner.Assert(OpsDefinitions.TryGetAction(WarOpsActionId.Barrage, out OpsActionDef barrage), "Barrage def");

            // Busy site rejected until ActiveUntilGameTime, then CooldownUntilGameTime
            sites[1].HasActiveAction = true;
            sites[1].ActiveUntilGameTime = 30f;
            sites[1].CooldownUntilGameTime = 50f;
            TestRunner.Assert(!OpsPlanner.TrySelectSite(sites, 1, barrage, 5000f, 0f, 20f, out _, out string busyReason),
                "busy Artillery rejected");
            TestRunner.Assert(busyReason.StartsWith("Busy", StringComparison.Ordinal), "busy reason reported");

            TestRunner.Assert(!OpsPlanner.TrySelectSite(sites, 1, barrage, 5000f, 0f, 35f, out _, out string cdReason),
                "cooldown Artillery rejected");
            TestRunner.Assert(cdReason.StartsWith("Cooldown", StringComparison.Ordinal), "cooldown reason reported");

            TestRunner.Assert(OpsPlanner.TrySelectSite(sites, 1, barrage, 5000f, 0f, 55f, out OpsSiteRecord ready, out _),
                "Artillery ready after cooldown");
            TestRunner.AssertEqual(sites[1].Id, ready.Id, "Artillery site selected");

            // Destroyed Artillery cannot fire
            sites[1].Alive = false;
            TestRunner.Assert(!OpsPlanner.TrySelectSite(sites, 1, barrage, 5000f, 0f, 60f, out _, out _),
                "destroyed Artillery cannot execute Barrage");
        });

        TestRunner.Run("OpsPlanner.TryPlanForOffensive selects across all 4 families and avoids duplicate tags", () =>
        {
            List<OpsSiteRecord> sites = CreateAllSixSites(side: 1);
            // Add an enemy satellite so ASAT is tactically relevant too
            sites.Add(new OpsSiteRecord
            {
                Id = 99, Side = 2, Kind = WarOpsSiteKind.Satellite, Family = WarOpsFamily.Space,
                ZoneId = 2, X = 10000f, Z = 0f, Alive = true, Health01 = 1f
            });

            var zones = new[]
            {
                new WarZoneView(1, "Boscali Main", WarZoneKind.Airbase, 0f, 0f, 1500f, 1, 0, 0.8f, 1f, 0f),
                new WarZoneView(2, "Primeva Radar", WarZoneKind.Airbase, 6000f, 0f, 1500f, 2, 0, 0.75f, 0.9f, 0f),
            };
            var effects = new List<WarEffectView>();
            var pickedFamilies = new HashSet<WarOpsFamily>();
            var pickedActions = new HashSet<WarOpsActionId>();

            // Simulate sequential AI planning steps (all 6 sites in parallel, then advancing past cooldown)
            float gt = 10f;
            for (int step = 0; step < 8; step++)
            {
                if (step == 6) gt = 120f;
                var snap = new WarSnapshotView(
                    step + 1, gt, zones, Array.Empty<WarLinkView>(), Array.Empty<WarFrontLineView>(),
                    Array.Empty<WarFrontView>(), Array.Empty<WarRegimentView>(),
                    Array.Empty<WarOffensiveView>(), effects);

                bool picked = OpsPlanner.TryPlanForOffensive(
                    sites, snap, 1, 1, 2, 100f, gt,
                    out WarOpsActionId act, out int rz, out _, out _);
                TestRunner.Assert(picked, $"AI step {step} picks an OPS action");
                TestRunner.AssertEqual(2, rz, "resolved target zone is 2");
                TestRunner.Assert(pickedActions.Add(act), $"AI step {step} does not repeat active action {act}");

                OpsDefinitions.TryGetAction(act, out OpsActionDef def);
                pickedFamilies.Add(def.Family);

                // Mark site busy and add active effect just like OpsService does
                OpsPlanner.TrySelectSite(sites, 1, def, 6000f, 0f, gt, out OpsSiteRecord chosenSite, out _);
                chosenSite.HasActiveAction = true;
                chosenSite.ActiveAction = act;
                chosenSite.ActiveUntilGameTime = gt + def.DurationS;
                chosenSite.CooldownUntilGameTime = gt + def.CooldownS;
                effects.Add(new WarEffectView(
                    step + 1, "ops_site_" + chosenSite.Id, WarEffectTargetKind.Zone, 2,
                    def.EffectStat, def.EffectOp, def.EffectFactor, gt + def.DurationS + 200f, def.EffectTag));
            }

            TestRunner.AssertEqual(4, pickedFamilies.Count, "AI general utilizes all 4 OPS families (Fires, Space, Cyber, SOF)");
        });

        TestRunner.Run("OpsDefinitions.EffectiveCost & OpsPlanner honor Shadow War (0.70x), Monsoon (1.15x), integer OP rounding & 0.50x floor", () =>
        {
            TestRunner.AssertNear(14f, OpsDefinitions.EffectiveCost(20f, 0.70f), 1e-4f, "Shadow War discounts 20 OP Barrage to 14 OP");
            TestRunner.AssertNear(14f, OpsDefinitions.EffectiveCost(12f, 1.15f), 1e-4f, "Monsoon raises 12 OP WatchPost (13.8) to integer 14 OP");
            TestRunner.AssertNear(12f, OpsDefinitions.EffectiveCost(10f, 1.15f), 1e-4f, "10 OP x 1.15 rounds to integer 12 OP");
            TestRunner.AssertNear(10f, OpsDefinitions.EffectiveCost(20f, 0.25f), 1e-4f, "EffectiveCost clamps discounts at 0.50x floor");

            var sites = new List<OpsSiteRecord>
            {
                new OpsSiteRecord { Id = 2, Side = 1, Kind = WarOpsSiteKind.Artillery, Family = WarOpsFamily.Fires, ZoneId = 1, X = 0f, Z = 0f, Alive = true, Health01 = 1f },
            };

            var normal = new List<WarOpsActionChoice>(4);
            OpsPlanner.ComputeActionsAt(sites, 1, 2, 6000f, 0f, poolBalance: 15f, gameTime: 10f, "Bravo", true, normal, m5Only: false, costFactor: 1f);
            WarOpsActionChoice barrageNorm = normal.Find(c => c.ActionId == WarOpsActionId.Barrage);
            TestRunner.Assert(!barrageNorm.Available && MathF.Abs(barrageNorm.Cost - 20f) < 1e-4f, "at 15 OP normal cost, 20 OP Barrage is unavailable");
            TestRunner.Assert(barrageNorm.PreviewLine.Contains("-20 OP", StringComparison.Ordinal), "normal preview reports -20 OP");

            var shadow = new List<WarOpsActionChoice>(4);
            OpsPlanner.ComputeActionsAt(sites, 1, 2, 6000f, 0f, poolBalance: 15f, gameTime: 10f, "Bravo", true, shadow, m5Only: false, costFactor: 0.70f);
            WarOpsActionChoice barrageShadow = shadow.Find(c => c.ActionId == WarOpsActionId.Barrage);
            TestRunner.Assert(barrageShadow.Available && MathF.Abs(barrageShadow.Cost - 14f) < 1e-4f, "at 15 OP with Shadow War (0.70x), 14 OP Barrage is available");
            TestRunner.Assert(barrageShadow.PreviewLine.Contains("-14 OP", StringComparison.Ordinal), "discounted preview reports -14 OP");

            // Combined mastery + theater factor clamps at the 0.50x floor inside ComputeActionsAt.
            var cyber = new List<OpsSiteRecord>
            {
                new OpsSiteRecord { Id = 5, Side = 1, Kind = WarOpsSiteKind.DataCenter, Family = WarOpsFamily.Cyber, ZoneId = 1, X = 0f, Z = 0f, Alive = true, Health01 = 1f, Tier = 3 },
            };
            var floored = new List<WarOpsActionChoice>(4);
            OpsPlanner.ComputeActionsAt(cyber, 1, 2, 6000f, 0f, poolBalance: 100f, gameTime: 10f, "Bravo", true, floored, m5Only: false, costFactor: 0.50f, authority: OpsAuthority.Maximum);
            WarOpsActionChoice adNet = floored.Find(c => c.ActionId == WarOpsActionId.AdNetDown);
            TestRunner.AssertNear(19f, adNet.Cost, 1e-4f, "SIPHON (0.80x) * 0.50x floors at 0.50x: 38 OP -> 19 OP");

            var zones = new[]
            {
                new WarZoneView(1, "Alpha", WarZoneKind.Airbase, 0f, 0f, 1500f, 1, 0, 0.8f, 1f, 0f),
                new WarZoneView(2, "Bravo", WarZoneKind.Town, 6000f, 0f, 1500f, 2, 0, 0.7f, 1f, 0f),
            };
            var snap = new WarSnapshotView(1, 10f, zones, Array.Empty<WarLinkView>(), Array.Empty<WarFrontLineView>(),
                Array.Empty<WarFrontView>(), Array.Empty<WarRegimentView>(), Array.Empty<WarOffensiveView>(), Array.Empty<WarEffectView>());

            bool aiNormal = OpsPlanner.TryPlanForOffensive(sites, snap, 1, 1, 2, 14f, 10f, out _, out _, out _, out _, costFactor: 1f);
            bool aiShadow = OpsPlanner.TryPlanForOffensive(sites, snap, 1, 1, 2, 14f, 10f, out WarOpsActionId planned, out _, out _, out _, costFactor: 0.70f);
            TestRunner.Assert(!aiNormal, "AI cannot plan its 20 OP Barrage with 14 OP at 1.0x");
            TestRunner.Assert(aiShadow && planned == WarOpsActionId.Barrage, "AI plans Barrage (14 OP) with 14 OP under Shadow War");
        });

        TestRunner.Run("OpsOrbit holds stationary station, smoothly interpolates Delta-V burns, and clamps to theater", () =>
        {
            var st = new OpsSatOrbitState
            {
                BurnFromX = -10000f, BurnFromZ = 0f,
                StationX = 20000f, StationZ = 15000f,
                BurnStart = 100f, BurnEnd = 110f,
                DazzledUntil = 120f,
            };

            OpsOrbit.Evaluate(in st, 100f, out float x0, out float z0, out bool b0, out float p0);
            TestRunner.Assert(b0 && MathF.Abs(x0 + 10000f) < 1e-3f && MathF.Abs(z0) < 1e-3f && MathF.Abs(p0) < 1e-3f,
                "burn starts at BurnFrom");

            OpsOrbit.Evaluate(in st, 105f, out float xm, out float zm, out bool bm, out float pm);
            TestRunner.Assert(bm && MathF.Abs(xm - 5000f) < 1e-2f && MathF.Abs(zm - 7500f) < 1e-2f && MathF.Abs(pm - 0.5f) < 1e-3f,
                "burn midpoint is symmetric midpoint");

            OpsOrbit.Evaluate(in st, 110f, out float x1, out float z1, out bool b1, out float p1);
            TestRunner.Assert(!b1 && MathF.Abs(x1 - 20000f) < 1e-3f && MathF.Abs(z1 - 15000f) < 1e-3f && MathF.Abs(p1 - 1f) < 1e-3f,
                "burn arrives and holds at Station");

            TestRunner.AssertEqual(OpsOrbit.DazzledFootprintM, OpsOrbit.ActivePassiveRadius(in st, 115f), "dazzled halves passive footprint");
            TestRunner.AssertEqual(OpsOrbit.FootprintM, OpsOrbit.ActivePassiveRadius(in st, 125f), "undazzled restores full passive footprint");

            TestRunner.Assert(OpsOrbit.Covers(20000f, 15000f, 20000f + 29000f, 15000f), "point inside 30km footprint is covered");
            TestRunner.Assert(!OpsOrbit.Covers(20000f, 15000f, 20000f + 31000f, 15000f), "point outside 30km footprint is not covered");

            OpsOrbit.ClampToTheater(999999f, -999999f, 100000f, 80000f, out float cx, out float cz);
            TestRunner.AssertNear(44000f, cx, 1e-2f, "clamps X inside theater margin");
            TestRunner.AssertNear(-34000f, cz, 1e-2f, "clamps Z inside theater margin");

            TestRunner.AssertNear(OpsOrbit.MinTransitS, OpsOrbit.ComputeTransitSeconds(0f, 0f, 5000f, 0f), 1e-3f, "short burn clamps to MinTransitS");
            TestRunner.AssertNear(OpsOrbit.MaxTransitS, OpsOrbit.ComputeTransitSeconds(0f, 0f, 250000f, 0f), 1e-3f, "long burn clamps to MaxTransitS");
            TestRunner.AssertNear(OpsOrbit.NoFobTransitS, OpsOrbit.ComputeTransitSeconds(0f, 0f, 250000f, 0f, noFob: true), 1e-3f, "NO-FOB uses fast 5s transit");

            TestRunner.AssertEqual(OpsOrbit.FootprintM, Range(WarOpsActionId.ReconPass), "Orbital Scan range equals satellite footprint");
            TestRunner.AssertEqual(OpsOrbit.FootprintM, Range(WarOpsActionId.MoverTracking), "GMTI range equals satellite footprint");
            TestRunner.AssertEqual(1000000f, Range(WarOpsActionId.TungstenRod), "Tungsten Rod uplink from pad is global (footprint checked against satellite)");
        });

        TestRunner.Run("OpsOrbit.InitialStation picks contested zones, StarfallOffset is deterministic, FormatMgrs formats grid", () =>
        {
            var zones = new[]
            {
                new WarZoneView(1, "Boscali Main", WarZoneKind.Airbase, -30000f, 0f, 2000f, 1, 0, 1f, 1f, 0f),
                new WarZoneView(2, "Contested Bridge", WarZoneKind.Town, 10000f, 5000f, 2000f, 2, 1, 0.5f, 0.8f, 0f),
                new WarZoneView(3, "Primeva Rear", WarZoneKind.Airbase, 35000f, 0f, 2000f, 2, 0, 1f, 1f, 0f),
            };
            OpsOrbit.InitialStation(1, zones, 120000f, 120000f, out float sx, out float sz);
            TestRunner.AssertNear(10000f, sx, 1e-2f, "initial station parks over contested zone X");
            TestRunner.AssertNear(5000f, sz, 1e-2f, "initial station parks over contested zone Z");

            OpsOrbit.StarfallOffset(0, 42.5f, out float o0x, out float o0z);
            OpsOrbit.StarfallOffset(1, 42.5f, out float o1x, out float o1z);
            OpsOrbit.StarfallOffset(2, 42.5f, out float o2x, out float o2z);
            TestRunner.AssertNear(0f, o0x, 1e-3f, "Starfall rod 0 is at aimpoint");
            TestRunner.AssertNear(OpsOrbit.StarfallSpreadM, MathF.Sqrt(o1x * o1x + o1z * o1z), 1e-2f, "Starfall rod 1 at spread radius");
            TestRunner.AssertNear(OpsOrbit.StarfallSpreadM, MathF.Sqrt(o2x * o2x + o2z * o2z), 1e-2f, "Starfall rod 2 at spread radius");

            string mgrs = OpsOrbit.FormatMgrs(12345f, -6789f);
            TestRunner.Assert(mgrs.StartsWith("38T ", StringComparison.Ordinal) && mgrs.Length == 14, $"valid MGRS format: {mgrs}");
        });

        TestRunner.Run("OpsRoute flies direct when clear, dog-legs around a circle on the leg, not around one over either end, none through a wall", () =>
        {
            var none = new List<(float X, float Z, float R)>();
            TestRunner.Assert(OpsRoute.TryRoute(0f, 0f, 20000f, 0f, none, out bool leg, out _, out _) && !leg, "a clear leg is flown direct");

            var ship = new List<(float X, float Z, float R)> { (10000f, 500f, 4000f) };
            TestRunner.Assert(!OpsRoute.LegClear(0f, 0f, 20000f, 0f, ship), "a circle across the leg blocks it");
            TestRunner.Assert(OpsRoute.TryRoute(0f, 0f, 20000f, 0f, ship, out leg, out float vx, out float vz) && leg, "a dog-leg exists");
            TestRunner.Assert(OpsRoute.LegClear(0f, 0f, vx, vz, ship) && OpsRoute.LegClear(vx, vz, 20000f, 0f, ship), "both legs clear the circle");
            TestRunner.Assert(vz < 0f, "the corner swings to the side away from the circle");

            var atGoal = new List<(float X, float Z, float R)> { (20000f, 0f, 4000f) };
            TestRunner.Assert(OpsRoute.TryRoute(0f, 0f, 20000f, 0f, atGoal, out leg, out _, out _) && !leg, "a circle over the goal cannot be flown around");
            TestRunner.Assert(!OpsRoute.LegClear(19000f, 0f, 19000f, 0f, atGoal), "a point inside a circle is not clear");

            var overStart = new List<(float X, float Z, float R)> { (0f, 0f, 3000f), (10000f, 500f, 4000f) };
            TestRunner.Assert(OpsRoute.TryRoute(0f, 0f, 20000f, 0f, overStart, out leg, out float sx, out float sz) && leg, "a circle over the start does not stop the dog-leg");
            TestRunner.Assert(OpsRoute.LegClear(0f, 0f, sx, sz, ship) && OpsRoute.LegClear(sx, sz, 20000f, 0f, ship), "that dog-leg still clears the circle on the leg");

            var wall = new List<(float X, float Z, float R)>();
            for (int z = -40000; z <= 40000; z += 5000) wall.Add((10000f, z, 4000f));
            TestRunner.Assert(!OpsRoute.TryRoute(0f, 0f, 20000f, 0f, wall, out _, out _, out _), "no route through a wall of circles");
        });

        TestRunner.Run("OpsPlanner gates actions by branch level (the module that unlocks each); the satellite works at its ground station's level", () =>
        {
            List<OpsSiteRecord> sites = CreateAllSixSites(side: 1);
            OpsSiteRecord arty = sites[1], sat = sites[2], pad = sites[3];
            arty.Tier = 0;
            TestRunner.Assert(!Select(sites, WarOpsActionId.Barrage, out _, out string why), "no truck parked: nothing fires");
            TestRunner.AssertEqual("Setting up", why, "a branch whose first truck is still driving in says it is setting up");

            arty.Tier = 1;
            TestRunner.Assert(Select(sites, WarOpsActionId.Barrage, out _, out _), "tier 1 fires a barrage");
            TestRunner.Assert(!Select(sites, WarOpsActionId.SmokeEmp, out _, out why), "tier 1 has no smoke/EMP");
            TestRunner.AssertEqual("Needs FIRE DIRECTION", why, "the reason names the module that unlocks it");
            TestRunner.Assert(!Select(sites, WarOpsActionId.PrecisionStrike, out _, out why), "tier 1 has no precision round");
            TestRunner.AssertEqual("Needs PRECISION CELL", why, "precision needs the level-3 module");

            sites.Add(new OpsSiteRecord { Id = 7, Side = 1, Kind = WarOpsSiteKind.Artillery, X = 9000f, Alive = true, Health01 = 1f, Tier = 3 });
            TestRunner.Assert(Select(sites, WarOpsActionId.Barrage, out OpsSiteRecord near, out _) && near.Id == arty.Id, "the nearest camp fires when its tier is enough");
            TestRunner.Assert(Select(sites, WarOpsActionId.PrecisionStrike, out OpsSiteRecord far, out _) && far.Id == 7, "precision skips the near tier-1 camp for the tier-3 one");

            pad.Tier = 1;
            sites.Add(new OpsSiteRecord { Id = 8, Side = 2, Kind = WarOpsSiteKind.LaunchPad, Alive = true, Health01 = 1f, Tier = 3 });
            TestRunner.Assert(Select(sites, WarOpsActionId.ReconPass, out _, out _), "a tier-1 launch site tasks a recon pass");
            TestRunner.Assert(!Select(sites, WarOpsActionId.MoverTracking, out _, out _), "the enemy's tier-3 launch site does not count");
            TestRunner.Assert(!Select(sites, WarOpsActionId.AsatLaunch, out _, out why), "a tier-1 launch site has no ASAT");
            TestRunner.AssertEqual("Needs LAUNCH COMPLEX", why, "the ASAT needs the launch complex");
            pad.Tier = 3;
            TestRunner.Assert(Select(sites, WarOpsActionId.MoverTracking, out _, out _) && Select(sites, WarOpsActionId.AsatLaunch, out _, out _),
                "a tier-3 launch site tasks GMTI and fires the ASAT");
            pad.Alive = false;
            TestRunner.Assert(!Select(sites, WarOpsActionId.ReconPass, out _, out why), "a dead launch site drops the uplink");
            TestRunner.AssertEqual("Uplink offline", why, "the satellite reports its uplink");
            TestRunner.AssertEqual(0, OpsPlanner.TierOf(sites, sat), "no live launch site is tier 0");

        });

        TestRunner.Run("Missions cover at least 5 km, and shells take a time of flight a pilot can use", () =>
        {
            OpsDefinitions.TryGetAction(WarOpsActionId.JamRadar, out OpsActionDef jam);
            TestRunner.AssertNear(OpsOrders.MinRadiusM, OpsOrders.EffectRadiusM(jam, 0f), 1e-3f, "a point with no zone");
            TestRunner.AssertNear(OpsOrders.MinRadiusM, OpsOrders.EffectRadiusM(jam, 1500f), 1e-3f, "a small town");
            TestRunner.AssertNear(8000f, OpsOrders.EffectRadiusM(jam, 8000f), 1e-3f, "a wide sector keeps its own size");
            TestRunner.AssertNear(2f * OpsOrders.MinRadiusM, OpsOrders.EffectRadiusM(OpsOrders.Configure(jam, 1), 0f), 1e-3f, "the jam pulse doubles it");

            foreach (OpsActionDef d in OpsDefinitions.AllActions)
            {
                bool shells = d.Family == WarOpsFamily.Fires;
                foreach (float range in new[] { 0f, 9000f, d.RangeM })
                {
                    float s = OpsOrders.FlightSeconds(d.ActionId, range);
                    TestRunner.Assert(shells ? s >= 8f && s <= 26f : s == 0f, $"{d.ActionId} over {range:0} m flies {s:0.0} s");
                }
                if (shells) TestRunner.Assert(OpsOrders.FlightSeconds(d.ActionId, d.RangeM) > OpsOrders.FlightSeconds(d.ActionId, 0f), $"{d.ActionId} takes longer to a far target");
            }
        });

        TestRunner.Run("OpsPlanner spends a side's anti-satellite shot on the satellite of another side", () =>
        {
            // The service hands the planner each side's own sites, the others' apart.
            var own = new List<OpsSiteRecord>
            {
                new OpsSiteRecord { Id = 4, Side = 1, Kind = WarOpsSiteKind.LaunchPad, Family = WarOpsFamily.Space, ZoneId = 1, Alive = true, Health01 = 1f, Tier = 3 },
            };
            var theirs = new List<OpsSiteRecord>
            {
                new OpsSiteRecord { Id = 9, Side = 2, Kind = WarOpsSiteKind.Satellite, Family = WarOpsFamily.Space, ZoneId = 2, Alive = true, Health01 = 1f },
            };
            var zones = new[]
            {
                new WarZoneView(1, "Alpha", WarZoneKind.Airbase, 0f, 0f, 1500f, 1, 0, 0.8f, 1f, 0f),
                new WarZoneView(2, "Bravo", WarZoneKind.Town, 6000f, 0f, 1500f, 2, 0, 0.7f, 1f, 0f),
            };
            var snap = new WarSnapshotView(1, 10f, zones, Array.Empty<WarLinkView>(), Array.Empty<WarFrontLineView>(),
                Array.Empty<WarFrontView>(), Array.Empty<WarRegimentView>(), Array.Empty<WarOffensiveView>(), Array.Empty<WarEffectView>());
            TestRunner.Assert(!OpsPlanner.TryPlanForOffensive(own, snap, 1, 1, 2, 100f, 10f, out _, out _, out _, out _), "no satellite in sight, nothing to shoot");
            TestRunner.Assert(OpsPlanner.TryPlanForOffensive(own, snap, 1, 1, 2, 100f, 10f, out WarOpsActionId act, out _, out _, out _, enemySites: theirs) &&
                act == WarOpsActionId.AsatLaunch, "their satellite is a target");
            theirs[0].Alive = false;
            TestRunner.Assert(!OpsPlanner.TryPlanForOffensive(own, snap, 1, 1, 2, 100f, 10f, out _, out _, out _, out _, enemySites: theirs), "a dead one is not");
        });

        TestRunner.Run("The AI commander plays by the branch rules: scouts before it shells, saves up, varies its missions, and burns its data center only in the attack", () =>
        {
            var zones = new[]
            {
                new WarZoneView(1, "Alpha", WarZoneKind.Airbase, 0f, 0f, 1500f, 1, 0, 0.8f, 1f, 0f),
                new WarZoneView(2, "Bravo", WarZoneKind.Town, 6000f, 0f, 1500f, 2, 0, 0.7f, 1f, 0f),
            };
            WarSnapshotView Snap(WarOffensivePhase phase) => new WarSnapshotView(1, 10f, zones, Array.Empty<WarLinkView>(),
                Array.Empty<WarFrontLineView>(), Array.Empty<WarFrontView>(), Array.Empty<WarRegimentView>(),
                new[] { new WarOffensiveView(1, 1, 1, phase, 0f, 0f, false, new[] { 2 }) }, Array.Empty<WarEffectView>());
            WarOpsActionId? Plan(OpsSiteRecord[] sites, WarOffensivePhase phase, bool blind, float op = 100f) => OpsPlanner.TryPlanForOffensive(
                sites, Snap(phase), 1, 1, 2, op, 10f, out WarOpsActionId act, out _, out _, out _, blind: blind) ? act : (WarOpsActionId?)null;

            var gun = new OpsSiteRecord { Id = 2, Side = 1, Kind = WarOpsSiteKind.Artillery, Family = WarOpsFamily.Fires, Alive = true, Health01 = 1f, Tier = 1 };
            var uplink = new OpsSiteRecord { Id = 4, Side = 1, Kind = WarOpsSiteKind.LaunchPad, Family = WarOpsFamily.Space, Alive = true, Health01 = 1f, Tier = 1 };
            var satellite = new OpsSiteRecord { Id = 8, Side = 1, Kind = WarOpsSiteKind.Satellite, Family = WarOpsFamily.Space, Alive = true, Health01 = 1f };
            var both = new[] { gun, uplink, satellite };
            TestRunner.AssertEqual(WarOpsActionId.Barrage, Plan(both, WarOffensivePhase.BuildUp, blind: false), "targets found: shell them");
            TestRunner.AssertEqual(WarOpsActionId.ReconPass, Plan(both, WarOffensivePhase.BuildUp, blind: true), "nothing found: look first");
            TestRunner.AssertEqual(WarOpsActionId.Barrage, Plan(new[] { gun }, WarOffensivePhase.BuildUp, blind: true), "nothing to look with: shell the area");
            TestRunner.Assert(Plan(both, WarOffensivePhase.BuildUp, blind: false, op: 16f) == null, "it saves for the shells rather than buy another scan");

            gun.Tier = 3;
            gun.ActiveAction = WarOpsActionId.Barrage;
            gun.ActiveFrom = 1f;
            TestRunner.AssertEqual(WarOpsActionId.PrecisionStrike, Plan(new[] { gun }, WarOffensivePhase.BuildUp, blind: false), "after a barrage the guns do something else");
            gun.ActiveAction = WarOpsActionId.PrecisionStrike;
            TestRunner.AssertEqual(WarOpsActionId.Barrage, Plan(new[] { gun }, WarOffensivePhase.BuildUp, blind: false), "and come back to it");

            var center = new OpsSiteRecord { Id = 5, Side = 1, Kind = WarOpsSiteKind.DataCenter, Family = WarOpsFamily.Cyber, Alive = true, Health01 = 1f, TraceAt = 10f, Trace = 60f };
            var hack = new[] { center };
            TestRunner.AssertEqual(WarOpsActionId.CommsBlackout, Plan(hack, WarOffensivePhase.BuildUp, blind: false), "it takes the hack that still fits under the trace");
            center.Trace = 80f;
            TestRunner.Assert(Plan(hack, WarOffensivePhase.BuildUp, blind: false) == null, "then it lets the line go quiet");
            TestRunner.Assert(Plan(hack, WarOffensivePhase.Attack, blind: false) != null, "in the attack it takes the risk");
        });

        TestRunner.Run("OpsCall offers only missions that can hurt the target, and steps through the ones that can go", () =>
        {
            foreach (OpsAim aim in (OpsAim[])Enum.GetValues(typeof(OpsAim)))
            {
                WarOpsActionId[] missions = OpsCall.Missions(aim);
                bool ship = aim == OpsAim.Ship || aim == OpsAim.RadarShip, radar = aim == OpsAim.Place || aim == OpsAim.Radar || aim == OpsAim.RadarShip;
                TestRunner.Assert(missions.Length > 0, $"{aim} has a mission");
                TestRunner.AssertEqual(missions.Length, new HashSet<WarOpsActionId>(missions).Count, $"{aim} lists each mission once");
                foreach (WarOpsActionId id in missions)
                {
                    TestRunner.Assert(OpsDefinitions.TryGetAction(id, out OpsActionDef d) && d.Enabled, $"{aim}: {id} can be called");
                    TestRunner.Assert(id != WarOpsActionId.TungstenRod, $"{aim}: the rod is released from the map only");
                    TestRunner.Assert(!ship || d.Family != WarOpsFamily.Sof && id != WarOpsActionId.AdNetDown, $"{aim}: {id} does nothing to a ship");
                    TestRunner.Assert(radar || id != WarOpsActionId.JamRadar, $"{aim}: there is no radar to jam");
                }
            }

            foreach ((string others, int rounds, string expected) in new[] { ("", 8, "M"), ("ABC", 8, "MAMBMCM"), ("ABCDEFGH", 4, "MAMBCDEFGH") })
            {
                var targets = new List<char>(others);
                OpsCall.FavourMark(targets, 'M', rounds);
                TestRunner.AssertEqual(expected, new string(targets.ToArray()), $"{rounds} rounds, the mark and {others.Length} round it");
            }

            OpsQuote Q(string reason) => new OpsQuote(WarOpsActionId.Barrage, "X", 1f, reason);
            var quotes = new List<OpsQuote> { Q("Cooldown 9s"), Q(null), Q("No FOB"), Q(null) };
            TestRunner.AssertEqual(1, OpsCall.Next(quotes, -1), "opens on the first that can go");
            TestRunner.AssertEqual(3, OpsCall.Next(quotes, 1), "steps over the ones that cannot");
            TestRunner.AssertEqual(1, OpsCall.Next(quotes, 3), "goes round");
            quotes = new List<OpsQuote> { Q("No FOB"), Q("No FOB") };
            TestRunner.AssertEqual(0, OpsCall.Next(quotes, -1), "none can go: the best one, with its reason");
            TestRunner.AssertEqual(0, OpsCall.Next(quotes, 0), "and it stays there");
        });

        TestRunner.Run("The trace: hacks raise it, quiet lets it fade, and hacking back to back burns the FOB", () =>
        {
            OpsActionDef blackout = Mission(WarOpsActionId.CommsBlackout, 0), relay = Mission(WarOpsActionId.CommsBlackout, 1);
            OpsActionDef adNet = Mission(WarOpsActionId.AdNetDown, 0), both = Mission(WarOpsActionId.AdNetDown, 1);
            TestRunner.Assert(OpsTrace.CostOf(blackout) < OpsTrace.CostOf(relay) && OpsTrace.CostOf(adNet) < OpsTrace.CostOf(both), "the wider mode leaves more");
            foreach (OpsActionDef def in OpsDefinitions.AllActions)
                TestRunner.Assert(OpsTrace.CostOf(def) > 0f == (def.RequiredSite == WarOpsSiteKind.DataCenter), $"{def.Label}: only the data center can be traced");

            float two = OpsTrace.CostOf(blackout) + OpsTrace.CostOf(adNet);
            TestRunner.Assert(!OpsTrace.Burns(OpsTrace.CostOf(blackout), adNet), "one of each stays hidden");
            TestRunner.Assert(OpsTrace.Burns(two, blackout), "a third at once fills it");
            TestRunner.Assert(!OpsTrace.Burns(OpsTrace.Full, Mission(WarOpsActionId.JamRadar, 0)), "the jammer truck never burns the FOB");
            TestRunner.AssertNear(two - OpsTrace.FadePerMinute, OpsTrace.At(two, 100f, 160f), 1e-3f, "a quiet minute");
            TestRunner.AssertNear(two, OpsTrace.At(two, 100f, 90f), 1e-3f, "a clock behind the stamp adds nothing");
            TestRunner.AssertNear(0f, OpsTrace.At(two, 100f, 1e6f), 1e-3f, "gone in the end, and never below zero");

            foreach (OpsActionDef hack in new[] { blackout, relay, adNet, both })
            {
                int hidden = 0;
                for (float trace = 0f; hidden < 10 && !OpsTrace.Burns(trace, hack); hidden++)
                    trace = OpsTrace.At(trace + OpsTrace.CostOf(hack), 0f, hack.CooldownS);
                TestRunner.Assert(hidden is >= 1 and <= 4, $"{hack.Label} as fast as it recharges: {hidden} before the one that burns");
            }
        });

        TestRunner.Run("The guns need eyes: what the side has found decides where rounds go, and the pilot hears it", () =>
        {
            TestRunner.Assert(OpsGunnery.FoundSpreadM * 2f < OpsGunnery.LostSpreadM, "an old sighting is shelled much wider");
            TestRunner.AssertEqual("1 target found", OpsGunnery.EyesNote(1, 4), "one in sight");
            TestRunner.AssertEqual("3 targets found", OpsGunnery.EyesNote(3, 0), "several in sight");
            TestRunner.AssertEqual("2 last sightings", OpsGunnery.EyesNote(0, 2), "only old sightings");
            TestRunner.AssertEqual("no eyes on target, area fire", OpsGunnery.EyesNote(0, 0), "nothing found");

            float samHere = OpsGunnery.PrecisionScore(0f, lased: false, radar: true, airDefence: true, opsUnitOrGun: false, site: false);
            float lasedFar = OpsGunnery.PrecisionScore(5000f, lased: true, radar: false, airDefence: false, opsUnitOrGun: false, site: false);
            float samFar = OpsGunnery.PrecisionScore(5000f, lased: false, radar: false, airDefence: true, opsUnitOrGun: false, site: false);
            float truckHere = OpsGunnery.PrecisionScore(0f, lased: false, radar: false, airDefence: false, opsUnitOrGun: false, site: false);
            TestRunner.Assert(lasedFar > samHere, "a lased target comes first wherever it stands");
            TestRunner.Assert(samHere > truckHere && truckHere > samFar, "then the better kind, unless it is much farther off");
        });

        TestRunner.Run("The team stays in: it is still out there when its camp can take the next call", () =>
        {
            foreach (OpsActionDef def in OpsDefinitions.AllActions)
            {
                if (def.Family != WarOpsFamily.Sof) continue;
                TestRunner.Assert(def.CooldownS - def.DurationS < OpsOrders.TeamHoldS / 2f, $"{def.Label} leaves time for another");
                float reach = OpsOrders.TeamReachM(def.RangeM);
                TestRunner.Assert(reach >= OpsOrders.MinRadiusM && reach < def.RangeM / 2f, $"{def.Label}: on foot it covers its own area, far less than the helicopter");
            }
            for (byte mode = 0; mode < 2; mode++)
                TestRunner.Assert(OpsOrders.ChargeFuseS < Mission(WarOpsActionId.Sabotage, mode).DurationS, "the charge blows within the mission");
        });

        TestRunner.EndSuite();
    }

    private static OpsActionDef Mission(WarOpsActionId id, byte mode)
    {
        TestRunner.Assert(OpsDefinitions.TryGetAction(id, out OpsActionDef stock), $"{id} is defined");
        return OpsOrders.Configure(stock, mode);
    }

    private static bool Select(List<OpsSiteRecord> sites, WarOpsActionId id, out OpsSiteRecord site, out string why)
    {
        TestRunner.Assert(OpsDefinitions.TryGetAction(id, out OpsActionDef def), $"{id} is defined");
        return OpsPlanner.TrySelectSite(sites, 1, def, 0f, 0f, 0f, out site, out why);
    }

    private static float Range(WarOpsActionId id) => OpsDefinitions.TryGetAction(id, out OpsActionDef d) ? d.RangeM : -1f;

    private static List<OpsSiteRecord> CreateAllSixSites(byte side) => new List<OpsSiteRecord>
    {
        new OpsSiteRecord { Id = 1, Side = side, Kind = WarOpsSiteKind.EwTruck, Family = WarOpsFamily.Cyber, ZoneId = 1, X = 0f, Z = 0f, Alive = true, Health01 = 1f },
        new OpsSiteRecord { Id = 2, Side = side, Kind = WarOpsSiteKind.Artillery, Family = WarOpsFamily.Fires, ZoneId = 1, X = 0f, Z = 0f, Alive = true, Health01 = 1f },
        new OpsSiteRecord { Id = 3, Side = side, Kind = WarOpsSiteKind.Satellite, Family = WarOpsFamily.Space, ZoneId = 1, X = 0f, Z = 0f, Alive = true, Health01 = 1f },
        new OpsSiteRecord { Id = 4, Side = side, Kind = WarOpsSiteKind.LaunchPad, Family = WarOpsFamily.Space, ZoneId = 1, X = 0f, Z = 0f, Alive = true, Health01 = 1f },
        new OpsSiteRecord { Id = 5, Side = side, Kind = WarOpsSiteKind.DataCenter, Family = WarOpsFamily.Cyber, ZoneId = 1, X = 0f, Z = 0f, Alive = true, Health01 = 1f },
        new OpsSiteRecord { Id = 6, Side = side, Kind = WarOpsSiteKind.SofCamp, Family = WarOpsFamily.Sof, ZoneId = 1, X = 0f, Z = 0f, Alive = true, Health01 = 1f },
    };
}
