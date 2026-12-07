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

        TestRunner.Run("OpsDefinitions enables all 12 WarOpsActionId entries across 4 families and 6 site kinds", () =>
        {
            IReadOnlyList<OpsActionDef> all = OpsDefinitions.AllActions;
            TestRunner.AssertEqual(12, all.Count, "all 12 OPS actions defined");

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
                TestRunner.Assert(choices[i].PreviewLine.Contains("POOL", StringComparison.Ordinal),
                    $"{choices[i].ActionId} PreviewLine includes cost");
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

            // Range filter: at 60km, only DataCenter (80km) and Space (200km) remain in range
            OpsPlanner.ComputeActionsAt(sites, 1, 2, 60000f, 0f, 100f, 10f, "Deep Airbase", true, choices);
            TestRunner.Assert(choices.Count > 0 && choices.Count <= OpsPlanner.MaxContextualChoices, "long-range cyber/space choices present");
            for (int i = 0; i < choices.Count; i++)
            {
                TestRunner.Assert(choices[i].Family == WarOpsFamily.Cyber || choices[i].Family == WarOpsFamily.Space,
                    $"60km target only includes Cyber or Space (got {choices[i].ActionId})");
            }

            // Out of ALL range (250km) -> 0 choices
            OpsPlanner.ComputeActionsAt(sites, 1, 2, 250000f, 0f, 100f, 10f, "Far Zone", true, choices);
            TestRunner.AssertEqual(0, choices.Count, "out-of-all-range returns 0 choices");

            // Insufficient Pool keeps choices visible as unavailable with reason
            OpsPlanner.ComputeActionsAt(sites, 1, 2, 5000f, 0f, 5f, 10f, "Primeva Radar", true, choices);
            TestRunner.Assert(choices.Count > 0, "low pool still shows in-range choices");
            for (int i = 0; i < choices.Count; i++)
                TestRunner.Assert(!choices[i].Available, $"{choices[i].ActionId} marked unavailable when Pool < Cost");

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

        TestRunner.Run("OpsDefinitions.EffectiveCost & OpsPlanner honor Shadow War (0.70x) and Monsoon (1.15x) ops_cost factors", () =>
        {
            TestRunner.AssertNear(14f, OpsDefinitions.EffectiveCost(20f, 0.70f), 1e-4f, "Shadow War discounts 20P Barrage to 14P");
            TestRunner.AssertNear(11.5f, OpsDefinitions.EffectiveCost(10f, 1.15f), 1e-4f, "Monsoon raises 10P WatchPost to 11.5P");

            var sites = new List<OpsSiteRecord>
            {
                new OpsSiteRecord { Id = 2, Side = 1, Kind = WarOpsSiteKind.Artillery, Family = WarOpsFamily.Fires, ZoneId = 1, X = 0f, Z = 0f, Alive = true, Health01 = 1f },
            };

            var normal = new List<WarOpsActionChoice>(4);
            OpsPlanner.ComputeActionsAt(sites, 1, 2, 6000f, 0f, poolBalance: 15f, gameTime: 10f, "Bravo", true, normal, m5Only: false, costFactor: 1f);
            WarOpsActionChoice barrageNorm = normal.Find(c => c.ActionId == WarOpsActionId.Barrage);
            TestRunner.Assert(!barrageNorm.Available && MathF.Abs(barrageNorm.Cost - 20f) < 1e-4f, "at 15P normal cost, 20P Barrage is unavailable");

            var shadow = new List<WarOpsActionChoice>(4);
            OpsPlanner.ComputeActionsAt(sites, 1, 2, 6000f, 0f, poolBalance: 15f, gameTime: 10f, "Bravo", true, shadow, m5Only: false, costFactor: 0.70f);
            WarOpsActionChoice barrageShadow = shadow.Find(c => c.ActionId == WarOpsActionId.Barrage);
            TestRunner.Assert(barrageShadow.Available && MathF.Abs(barrageShadow.Cost - 14f) < 1e-4f, "at 15P with Shadow War (0.70x), 14P Barrage is available");

            var zones = new[]
            {
                new WarZoneView(1, "Alpha", WarZoneKind.Airbase, 0f, 0f, 1500f, 1, 0, 0.8f, 1f, 0f),
                new WarZoneView(2, "Bravo", WarZoneKind.Town, 6000f, 0f, 1500f, 2, 0, 0.7f, 1f, 0f),
            };
            var snap = new WarSnapshotView(1, 10f, zones, Array.Empty<WarLinkView>(), Array.Empty<WarFrontLineView>(),
                Array.Empty<WarFrontView>(), Array.Empty<WarRegimentView>(), Array.Empty<WarOffensiveView>(), Array.Empty<WarEffectView>());

            bool aiNormal = OpsPlanner.TryPlanForOffensive(sites, snap, 1, 1, 2, 12f, 10f, out _, out _, out _, out _, costFactor: 1f);
            bool aiShadow = OpsPlanner.TryPlanForOffensive(sites, snap, 1, 1, 2, 12f, 10f, out WarOpsActionId planned, out _, out _, out _, costFactor: 0.70f);
            TestRunner.Assert(!aiNormal, "AI cannot plan 15P+ Fires op with 12P at 1.0x");
            TestRunner.Assert(aiShadow && planned == WarOpsActionId.SmokeEmp, "AI plans SmokeEmp (10.5P) with 12P under Shadow War");
        });

        TestRunner.EndSuite();
    }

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
