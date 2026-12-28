using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class WarOverhaulDomainTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("War Overhaul Domain (Groups, FOW, Revisions, Economy)");

        TestRunner.Run("1. Macro Battle Group catalog defines 6 archetypes (8-16 vehicles) with BDF/PALA chassis & deficits", () =>
        {
            TestRunner.AssertEqual(6, WarGroupCatalog.GroupTemplateCount, "6 macro battle group templates");
            for (int t = 0; t < WarGroupCatalog.GroupTemplateCount; t++)
            {
                var tmpl = (WarGroupTemplate)t;
                int bdfCount = WarGroupCatalog.GetGroupTotalUnitCount(tmpl, side: 1, isPrimevaOverride: false);
                int palaCount = WarGroupCatalog.GetGroupTotalUnitCount(tmpl, side: 2, isPrimevaOverride: true);
                TestRunner.Assert(bdfCount >= 8 && bdfCount <= WarRules.MaxVehiclesPerGroup, $"{tmpl} BDF count {bdfCount} in [8..16]");
                TestRunner.Assert(palaCount >= 8 && palaCount <= WarRules.MaxVehiclesPerGroup, $"{tmpl} PALA count {palaCount} in [8..16]");
            }

            string[] bdfConvoys = WarGroupCatalog.GetSupplyConvoyTruckKeys(1, isPrimevaOverride: false);
            string[] palaConvoys = WarGroupCatalog.GetSupplyConvoyTruckKeys(2, isPrimevaOverride: true);
            TestRunner.Assert(bdfConvoys.Length > 0 && bdfConvoys[0].StartsWith("HLT-", StringComparison.OrdinalIgnoreCase), "BDF convoys use HLT trucks");
            TestRunner.Assert(palaConvoys.Length > 0 && palaConvoys[0].StartsWith("Truck2-", StringComparison.OrdinalIgnoreCase), "PALA convoys use Truck2 trucks");

            TestRunner.AssertEqual(WarGroupTemplate.Armor, WarGroupCatalog.ClassifyGroupTemplateFromKeys(new[] { "MBT", "MBT", "AFV8_IFV", "SPAAG2" }), "MBT cluster classifies as Armor");
            TestRunner.AssertEqual(WarGroupTemplate.FireSupport, WarGroupCatalog.ClassifyGroupTemplateFromKeys(new[] { "HLT-MART", "HLT-MART", "HLT-M" }), "ARTY cluster classifies as FireSupport");
            TestRunner.AssertEqual(WarGroupTemplate.AirDefense, WarGroupCatalog.ClassifyGroupTemplateFromKeys(new[] { "RadarSAM1", "AFV8_SAM", "SPAAG2", "HLT-R" }), "SAM cluster classifies as AirDefense");

            var model = BuildTwoZoneModel();
            var grp = new BattleGroup(1, side: 1, "1st ARM", WarGroupTemplate.Armor, aliveCount: 5, maxCount: 11);
            model.UpsertGroup(grp);
            Dictionary<string, int> deficits = WarGroupCatalog.ComputeGroupDeficits(model, side: 1, isPrimevaOverride: false);
            int totalDeficit = 0;
            foreach (int n in deficits.Values) totalDeficit += n;
            TestRunner.AssertEqual(6, totalDeficit, "depleted Armor group reports exact 6-vehicle deficit");
        });

        TestRunner.Run("2. BattleGroup lanes survive a removal & empty groups prune cleanly", () =>
        {
            var model = BuildTwoZoneModel();
            var cmd = new WarCommandController();
            var ai = new WarGeneralAi();
            TestRunner.Assert(cmd.TakeSeat(1, 1UL, "Cmdr", ai, isHost: true).Accepted, "take seat side 1");

            TestRunner.Assert(cmd.DeployGroup(model, 1, 1UL, true, WarGroupTemplate.Armor, 1, 1, false).Accepted, "deploy group 1");
            TestRunner.Assert(cmd.DeployGroup(model, 1, 1UL, true, WarGroupTemplate.Mechanized, 1, 1, false).Accepted, "deploy group 2");
            TestRunner.Assert(cmd.DeployGroup(model, 1, 1UL, true, WarGroupTemplate.AssaultRecon, 1, 1, false).Accepted, "deploy group 3");
            TestRunner.AssertEqual(3, model.Groups.Count, "3 groups created");
            TestRunner.AssertEqual("0,1,2", model.Groups[0].Lane + "," + model.Groups[1].Lane + "," + model.Groups[2].Lane, "side by side");

            int g1Id = model.Groups[0].Id;
            int g2Id = model.Groups[1].Id;
            int g3Id = model.Groups[2].Id;

            // Remove middle group: nobody else moves, and the next one takes the free lane.
            model.RemoveGroup(g2Id);
            TestRunner.AssertEqual("0,2", model.FindGroup(g1Id).Lane + "," + model.FindGroup(g3Id).Lane, "the others keep their lanes");
            TestRunner.Assert(cmd.DeployGroup(model, 1, 1UL, true, WarGroupTemplate.Armor, 1, 1, false).Accepted, "deploy group 4");
            TestRunner.AssertEqual(1, model.Groups[2].Lane, "the next one closes the gap");

            // CommandGroup transitions to Garrison & wakes SettledHold.
            model.FindGroup(g1Id).IsSettledHold = true;
            WarOrderResult garrison = cmd.CommandGroup(model, 1, 1UL, true, g1Id, WarGroupMission.Garrison, 1, WarGroupStance.Defensive);
            TestRunner.Assert(garrison.Accepted, "CommandGroup Garrison accepted");
            TestRunner.AssertEqual(WarGroupMission.Garrison, model.FindGroup(g1Id).Mission, "mission updated");
            TestRunner.AssertEqual(WarGroupStance.Defensive, model.FindGroup(g1Id).Stance, "stance updated");
            TestRunner.Assert(!model.FindGroup(g1Id).IsSettledHold, "CommandGroup clears IsSettledHold");

            // Empty dissolve: auto-adopted dissolves immediately; deployed dissolves after 15 s.
            BattleGroup autoGrp = model.AutoAdoptCluster(1, new[] { 901, 902, 903, 904 }, 500f, 0f, 1, WarGroupTemplate.Mechanized);
            TestRunner.Assert(autoGrp != null, "auto-adopted cluster created");
            autoGrp.AliveCount = 0;
            model.FindGroup(g3Id).AliveCount = 0;

            ai.Tick(model, dtSeconds: 1f);
            TestRunner.Assert(model.FindGroup(autoGrp.Id) == null, "empty auto-adopted group dissolves immediately");
            TestRunner.Assert(model.FindGroup(g3Id) != null, "empty deployed group survives first 1s");

            ai.Tick(model, dtSeconds: 10f);
            TestRunner.Assert(model.FindGroup(g3Id) != null, "empty deployed group still alive at 11s (<15s)");

            ai.Tick(model, dtSeconds: 6f);
            TestRunner.Assert(model.FindGroup(g3Id) == null, "empty deployed group dissolves after >=15s");
        });

        TestRunner.Run("Towns of one name say where they lie, the others keep theirs", () =>
        {
            Zone At(int id, string name, float x, float z) => new Zone(id, name, WarZoneKind.Factory, x, z);
            Zone[] zones = { At(1, "Depot", 0f, 30000f), At(2, "depot", 20000f, 21000f), At(3, "Harbour", 0f, 0f), At(4, "Depot", 9000f, 9000f), At(5, "Depot N", 0f, 5000f), At(6, "Depot", -9000f, 0f) };
            Zone.TellApart(zones);
            TestRunner.AssertEqual("Depot N 2|depot NE|Harbour|Depot NE 2|Depot N|Depot W", string.Join("|", Array.ConvertAll(zones, z => z.Name)), "each name once");
        });

        TestRunner.Run("3. Strength and supply of a town never redraw the map", () =>
        {
            var model = BuildTwoZoneModel();
            int topoBefore = model.TopologyRevision;
            for (int tick = 0; tick < 10; tick++)
            {
                model.UpdateZoneMetrics(1, tick % 2 == 0 ? 0.54f : 0.95f, 1f);
                model.UpdateZoneMetrics(2, tick % 2 == 0 ? 0.46f : 0.15f, 1f);
                WarSupplyLogic.TickSupplyAndPools(model, 1.5f);
            }
            TestRunner.AssertEqual(topoBefore, model.TopologyRevision, "TopologyRevision");
        });

        TestRunner.Run("4. SubdivideRoadPathForWire bounds every segment <= 50 km for 2m short wire encoding", () =>
        {
            WarPoint[] longRoad = { new WarPoint(0f, 0f), new WarPoint(120000f, 0f) };
            WarPoint[] wire = RoadGeometry.SubdivideRoadPathForWire(longRoad);
            TestRunner.Assert(wire.Length >= 4, $"120 km link subdivided into {wire.Length} points");
            for (int i = 1; i < wire.Length; i++)
            {
                float dx = MathF.Abs(wire[i].X - wire[i - 1].X);
                float dz = MathF.Abs(wire[i].Z - wire[i - 1].Z);
                TestRunner.Assert(dx <= RoadGeometry.MaxWireRoadStepM + 1f && dz <= RoadGeometry.MaxWireRoadStepM + 1f,
                    $"wire segment {i} delta ({dx:F0}, {dz:F0}) fits safely in 2m short");
            }
        });

        TestRunner.Run("5. WarReconIntel redacts enemy groups/air/offensives/objectives for viewers & side 0, and ToViewerSnapshotView protects host", () =>
        {
            var model = BuildTwoZoneModel();

            // Side 2 has an unspotted group, a spotted group, an unspotted air package, a spotted air package, an offensive, and a plan.
            var gHidden = new BattleGroup(10, 2, "PALA Hidden", WarGroupTemplate.Armor, targetZoneId: 2, x: 5123f, z: 456f, unitIds: new[] { 501, 502 });
            var gSpotted = new BattleGroup(11, 2, "PALA Spotted", WarGroupTemplate.Mechanized, targetZoneId: 2, x: 4847f, z: -263f, unitIds: new[] { 503, 504 });
            gSpotted.SetSpottedBy(1, true);
            model.UpsertGroup(gHidden);
            model.UpsertGroup(gSpotted);

            var airHidden = new WarAirPackage(20, 2, "RED 1", WarAirPackageKind.CapSweep, "fluid-four", false, targetZoneId: 1, x: 5500f, z: 100f);
            var airSpotted = new WarAirPackage(21, 2, "RED 2", WarAirPackageKind.CasStrike, "fluid-four", false, targetZoneId: 1, x: 3142f, z: 788f);
            airSpotted.SetSpottedBy(1, true);
            model.UpsertAirPackage(airHidden);
            model.UpsertAirPackage(airSpotted);

            model.FindObjective(2, 1).PlanSentence = "ATTACKING";
            model.UpsertOffensive(new Offensive(30, 2, new[] { 1 }));
            model.SetAssetsIntelForSide(1, new WarTheaterAssetsIntelView(1, 0, 4, 1, 2, 0));
            model.SetAssetsIntelForSide(2, new WarTheaterAssetsIntelView(2, 1, 6, 3, 2, 0));

            WarModelSnapshot raw = model.ExportSnapshot();

            // Unassigned joiner (side 0) sees ZERO groups, air packages, offensives, or assets intel.
            WarModelSnapshot side0 = WarReconIntel.FilterSnapshotForViewer(raw, viewerSide: 0);
            TestRunner.AssertEqual(0, side0.Groups.Length, "side 0 sees 0 groups");
            TestRunner.AssertEqual(0, side0.AirPackages.Length, "side 0 sees 0 air packages");
            TestRunner.AssertEqual(0, side0.Offensives.Length, "side 0 sees 0 offensives");
            TestRunner.AssertEqual(0, side0.Objectives.Length, "side 0 sees 0 objectives");
            TestRunner.AssertEqual(0, side0.AssetsIntel.FriendlyAirSorties, "side 0 sees zeroed AssetsIntel");

            // Side 1 viewer sees ONLY spotted enemy group & spotted enemy air package (redacted + 100m quantized), ZERO enemy offensives, ZERO enemy objectives!
            WarModelSnapshot side1 = WarReconIntel.FilterSnapshotForViewer(raw, viewerSide: 1, model.ExportAssetsIntelForSide(1));
            TestRunner.AssertEqual(1, side1.Groups.Length, "side 1 sees only the 1 spotted enemy group");
            TestRunner.AssertEqual(11, side1.Groups[0].Id, "spotted enemy group ID matches");
            TestRunner.AssertEqual(0, side1.Groups[0].UnitIds.Length, "enemy UnitIds redacted");
            TestRunner.AssertEqual(0, side1.Groups[0].TargetZoneId, "enemy TargetZoneId redacted");
            TestRunner.AssertNear(4800f, side1.Groups[0].X, 1e-2f, "enemy group X quantized to 100m");
            TestRunner.AssertNear(-300f, side1.Groups[0].Z, 1e-2f, "enemy group Z quantized to 100m");

            TestRunner.AssertEqual(1, side1.AirPackages.Length, "side 1 sees only the 1 spotted enemy air package");
            TestRunner.AssertEqual("HOSTILE FLIGHT", side1.AirPackages[0].Callsign, "enemy air callsign redacted");
            TestRunner.AssertNear(3100f, side1.AirPackages[0].X, 1e-2f, "enemy air X quantized to 100m");
            TestRunner.AssertEqual(0, side1.Offensives.Length, "enemy offensives stripped from side 1");
            TestRunner.AssertEqual(4, side1.AssetsIntel.FriendlyAirSorties, "side 1 gets per-side AssetsIntel");

            TestRunner.AssertEqual(4, raw.Objectives.Length, "each side holds a town and may take the other");
            TestRunner.Assert(side1.Objectives.Length == 2 && Array.TrueForAll(side1.Objectives, o => o.Side == 1), "enemy objectives stripped from side 1");

            // Host authoritative view keeps all groups while ToViewerSnapshotView(1) redacts enemy secrets.
            WarSnapshotView hostAuth = model.ToSnapshotView();
            WarSnapshotView hostViewer = model.ToViewerSnapshotView(1);
            TestRunner.AssertEqual(2, hostAuth.Groups.Length, "host ToSnapshotView remains authoritative");
            TestRunner.AssertEqual(1, hostViewer.Groups.Length, "host ToViewerSnapshotView(1) redacts unspotted enemy group");
            TestRunner.AssertEqual(0, hostViewer.Offensives.Count, "host ToViewerSnapshotView(1) redacts enemy offensive");
            TestRunner.AssertEqual("4,2", hostAuth.Objectives.Count + "," + hostViewer.Objectives.Count, "host ToViewerSnapshotView(1) redacts enemy objectives");

            // Delta redaction strips unspotted enemy GroupDelta & AirPackageDelta & enemy OffensiveDelta.
            var rawDelta = new WarModelDelta
            {
                GraphId = model.GraphId,
                BaseRevision = model.Revision,
                NewRevision = model.Revision + 1,
                GroupDeltas = new[]
                {
                    new WarGroupDelta { GroupId = 10, X = 5100f, Z = 400f, SpottedByMask = 0 },
                    new WarGroupDelta { GroupId = 11, X = 4860f, Z = -240f, SpottedByMask = 1 },
                },
                AirPackageDeltas = new[]
                {
                    new WarAirPackageDelta { PackageId = 20, X = 5500f, Z = 100f, SpottedByMask = 0 },
                    new WarAirPackageDelta { PackageId = 21, X = 3160f, Z = 740f, SpottedByMask = 1 },
                },
                OffensiveDeltas = new[] { new WarOffensiveDelta { OffensiveId = 30, Phase = WarOffensivePhase.Attack } },
                ObjectivesChanged = true,
                Objectives = raw.Objectives,
            };
            WarModelDelta side1Delta = WarReconIntel.FilterDeltaForViewer(rawDelta, 1, model, model.ExportAssetsIntelForSide(1));
            TestRunner.AssertEqual(1, side1Delta.GroupDeltas.Length, "unspotted enemy GroupDelta stripped");
            TestRunner.AssertEqual(11, side1Delta.GroupDeltas[0].GroupId, "spotted enemy GroupDelta kept");
            TestRunner.AssertNear(4900f, side1Delta.GroupDeltas[0].X, 1e-2f, "spotted GroupDelta X quantized to 100m");
            TestRunner.AssertEqual(1, side1Delta.AirPackageDeltas.Length, "unspotted enemy AirPackageDelta stripped");
            TestRunner.AssertEqual(0, side1Delta.OffensiveDeltas.Length, "enemy OffensiveDelta stripped");
            TestRunner.AssertEqual(2, side1Delta.Objectives.Length, "enemy objectives stripped from the delta");
        });

        TestRunner.Run("6. Split revisions (TopologyRevision vs CountersRevision) & WarGraphSnapshot + slim ApplySnapshot/Delta", () =>
        {
            var server = BuildTwoZoneModel();
            server.UpsertGroup(new BattleGroup(1, 1, "1st ARM", WarGroupTemplate.Armor, x: 1000f, z: 200f, aliveCount: 11, maxCount: 11));
            server.UpsertAirPackage(new WarAirPackage(1, 1, "VIPER 1", WarAirPackageKind.CapSweep, "fluid-four", false, x: 1500f, z: 500f, aliveCount: 4, plannedCount: 4));

            var client = new WarModel();
            WarGraphSnapshot graph = server.ExportGraphSnapshot();
            client.ApplyGraphSnapshot(graph);
            TestRunner.Assert(client.HasGraph && client.GraphId == server.GraphId, "client receives static graph with matching GraphId");
            TestRunner.AssertEqual(2, client.Zones.Count, "static zones loaded");
            TestRunner.AssertEqual(1, client.Links.Count, "static links loaded");

            WarModelSnapshot slimSnap = server.ExportSnapshot(includeStaticGraph: false);
            client.ApplySnapshot(slimSnap);
            TestRunner.AssertEqual("B-HQ", client.Zones[0].Name, "slim snapshot preserves static zone names");
            TestRunner.AssertEqual(1, client.Groups.Count, "slim snapshot loads BattleGroups");
            TestRunner.AssertEqual(1, client.AirPackages.Count, "slim snapshot loads AirPackages");

            int topoBefore = client.TopologyRevision;
            int countersBefore = client.CountersRevision;
            var counterDelta = new WarModelDelta
            {
                GraphId = client.GraphId,
                BaseRevision = client.Revision,
                NewRevision = client.Revision + 1,
                TopologyRevision = topoBefore,
                CountersRevision = countersBefore + 1,
                GameTime = client.GameTime + 1.5f,
                GroupDeltas = new[] { new WarGroupDelta { GroupId = 1, X = 1250f, Z = 240f, Readiness = 0.9f, HeadingDeg = 90f, AliveCount = 10 } },
                AirPackageDeltas = new[] { new WarAirPackageDelta { PackageId = 1, Phase = WarAirPhase.OnStation, X = 3000f, Z = 800f, HeadingDeg = 45f, AliveCount = 4 } },
            };
            TestRunner.Assert(client.ApplyDelta(counterDelta), "counter delta applies");
            TestRunner.AssertEqual(topoBefore, client.TopologyRevision, "counter delta MUST NOT bump TopologyRevision");
            TestRunner.Assert(client.CountersRevision > countersBefore, "counter delta bumps CountersRevision");
            TestRunner.AssertNear(1250f, client.FindGroup(1).X, 1e-2f, "GroupDelta updates position");
            TestRunner.AssertEqual(WarAirPhase.OnStation, client.AirPackages[0].Phase, "AirPackageDelta updates phase");
        });

        TestRunner.Run("7. Factory general factory_output (+20%) and Economy presets", () =>
        {
            var model = new WarModel();
            model.SetGraph(
                new[]
                {
                    new Zone(1, "B-HQ", WarZoneKind.Airbase, 0f, 0f, owner: 1),
                    new Zone(2, "B-Factory", WarZoneKind.Factory, 3000f, 0f, owner: 1),
                    new Zone(3, "P-Town", WarZoneKind.Town, 7000f, 0f, owner: 2),
                },
                new[] { new Link(1, 1, 2), new Link(2, 2, 3) },
                gameTime: 10f);

            WarEconomyModel.EnsureSideInitialized(model, 1);
            WarCategoryProduction.RecomputeDerivedMetrics(model, 1);
            float baseEff = model.GetOrCreateSideState(1).Production.IndustrialEfficiencyPct;

            WarTheaterRules.EnsureSideGeneralsAndEffects(model);
            int facGenId = WarGeneralCatalog.MakeGeneralId(1, 6);
            TestRunner.Assert(WarTheaterRules.AssignGeneral(model, 1, facGenId, WarGeneralAttachmentKind.Factory, 2, instant: true).Accepted, "assign Factory general");
            TestRunner.AssertNear(1.20f, model.EvaluateStat(WarEffectTargetKind.Zone, 2, "factory_output", 1f, out _), 1e-3f,
                "Factory general emits +20% factory_output on Factory zone");

            WarCategoryProduction.RecomputeDerivedMetrics(model, 1);
            float boostedEff = model.GetOrCreateSideState(1).Production.IndustrialEfficiencyPct;
            TestRunner.Assert(boostedEff > baseEff * 1.15f, $"Factory general boosts IndustrialEfficiencyPct ({baseEff:F1}% -> {boostedEff:F1}%)");

            // Economy presets
            var cmd = new WarCommandController();
            var ai = new WarGeneralAi();
            TestRunner.Assert(cmd.TakeSeat(1, 1UL, "Cmdr", ai, isHost: true).Accepted, "take seat side 1");
            TestRunner.Assert(cmd.ApplyEconomyPreset(model, 1, 1UL, true, WarEconomyPreset.ArmorSurge).Accepted, "ArmorSurge preset accepted");
            WarSideCategoryState prod = model.GetOrCreateSideState(1).Production;
            TestRunner.Assert(prod.Points[(int)WarProductionCategory.ArmorMech] > prod.Points[(int)WarProductionCategory.LightAir],
                "ArmorSurge emphasizes Armor/Mech points");
            TestRunner.Assert(cmd.ApplyEconomyPreset(model, 1, 1UL, true, WarEconomyPreset.AirBlitz).Accepted, "AirBlitz preset accepted");
            TestRunner.Assert(prod.Points[(int)WarProductionCategory.LightAir] > prod.Points[(int)WarProductionCategory.ArmorMech],
                "AirBlitz emphasizes Air points");
        });

        TestRunner.Run("8. WarModel.BeginBatch/EndBatch coalesces tick mutations & Link entrench buckets avoid TopologyRevision churn", () =>
        {
            var model = BuildTwoZoneModel();
            int revBefore = model.Revision;
            int topoBefore = model.TopologyRevision;
            int countersBefore = model.CountersRevision;

            model.BeginBatch();
            try
            {
                model.UpdateZoneMetrics(1, 0.55f, 0.95f);
                model.UpdateZoneMetrics(2, 0.45f, 0.90f);
                model.SetPool(1, new Pool(120f, 15f, 0f));
                model.SetPool(2, new Pool(110f, 12f, 0f));
                model.UpdateLinkEntrench(1, 0.01f); // 0 -> 1% crosses 0 so 1 topology tick
                model.MarkCountersDirty();
                model.MarkCountersDirty();
                model.MarkCountersDirty();
            }
            finally
            {
                model.EndBatch();
            }

            TestRunner.AssertEqual(revBefore + 1, model.Revision, "batched tick increments Revision exactly once");
            TestRunner.AssertEqual(topoBefore + 1, model.TopologyRevision, "batched tick increments TopologyRevision at most once");
            TestRunner.AssertEqual(countersBefore + 1, model.CountersRevision, "batched tick increments CountersRevision exactly once");

            // Sub-5% entrench step inside same bucket (0.01 -> 0.02 -> 0.03) must NOT bump TopologyRevision!
            int topoStable = model.TopologyRevision;
            model.UpdateLinkEntrench(1, 0.02f);
            model.UpdateLinkEntrench(1, 0.03f);
            TestRunner.AssertEqual(topoStable, model.TopologyRevision, "sub-5% entrench ticks do not churn TopologyRevision");
        });

        TestRunner.Run("9. Clusters found in the field take the road into the nearest town, AirDefense and Logistics stay behind it", () =>
        {
            var model = new WarModel();
            // Two towns under a road of the enemy's: North (Z = +12000) and South (Z = -12000).
            model.SetGraph(
                new[]
                {
                    new Zone(1, "North-B", WarZoneKind.Airbase, 0f, 12000f, owner: 1),
                    new Zone(2, "North-P", WarZoneKind.Airbase, 6000f, 12000f, owner: 2),
                    new Zone(3, "South-B", WarZoneKind.Town, 0f, -12000f, owner: 1),
                    new Zone(4, "South-P", WarZoneKind.Town, 6000f, -12000f, owner: 2),
                },
                new[]
                {
                    new Link(1, 1, 2),
                    new Link(2, 3, 4),
                    new Link(3, 1, 3),
                },
                gameTime: 10f);
            model.SetPool(1, new Pool(0f, 0f, 0f)); // no attack

            BattleGroup northGrp = model.AutoAdoptCluster(1, new[] { 101, 102, 103, 104 }, 1000f, 11800f, 1, WarGroupTemplate.Armor);
            BattleGroup southGrp = model.AutoAdoptCluster(1, new[] { 201, 202, 203, 204 }, 1000f, -11800f, 3, WarGroupTemplate.Mechanized);
            BattleGroup samGrp = model.AutoAdoptCluster(1, new[] { 301, 302, 303, 304 }, 200f, 12100f, 1, WarGroupTemplate.AirDefense);
            BattleGroup logGrp = model.AutoAdoptCluster(1, new[] { 401, 402, 403, 404 }, 200f, 12200f, 1, WarGroupTemplate.Logistics);
            new WarGeneralAi().Tick(model, dtSeconds: 1f);

            string Task(BattleGroup g) => g.Mission + "," + g.TargetZoneId + "," + g.RoadId;
            TestRunner.AssertEqual("Objective,1,1", Task(northGrp), "north cluster");
            TestRunner.AssertEqual("Objective,3,2", Task(southGrp), "south cluster");
            TestRunner.AssertEqual("Garrison,1,0", Task(samGrp), "AirDefense stays Garrison");
            TestRunner.Assert(logGrp.Mission == WarGroupMission.Reserve && logGrp.RoadId == 0, "Logistics stays in Reserve: " + Task(logGrp));
        });

        TestRunner.Run("10. SP seamless auto-seat on first order + explicit ReleaseSeat vs MP strict seat authority", () =>
        {
            var model = BuildTwoZoneModel();
            var ai = new WarGeneralAi();
            var cmd = new WarCommandController();
            cmd.BindAi(ai);
            var hold = new WarOrder { Side = 1, ZoneId = 1, Directive = new WarDirective { Intent = WarIntent.Hold } };

            // MP unseated order is strictly rejected.
            WarOrderResult mpDenied = cmd.ExecuteOrder(model, ai, 100UL, isSingleplayer: false, hold);
            TestRunner.Assert(!mpDenied.Accepted, "MP unseated order rejected");
            TestRunner.Assert(!cmd.GetOrCreateSeat(1).HasPlayerSeat, "MP denial leaves seat unheld");

            // SP first order auto-claims seat seamlessly and notifies bound WarGeneralAi.
            WarOrderResult spOk = cmd.ExecuteOrder(model, ai, 1UL, isSingleplayer: true, hold);
            TestRunner.Assert(spOk.Accepted, $"SP first order auto-seats and succeeds ({spOk.CausalSentence})");
            TestRunner.Assert(cmd.GetOrCreateSeat(1).HasPlayerSeat, "SP auto-seat marks HasPlayerSeat");
            TestRunner.Assert(ai.IsPlayerSeated(1), "SP auto-seat marks WarGeneralAi seated");

            // Explicit ReleaseSeat hands control back to AI until next order.
            TestRunner.Assert(cmd.ReleaseSeat(1, 1UL, isHost: true, ai).Accepted, "ReleaseSeat succeeds");
            TestRunner.Assert(!cmd.GetOrCreateSeat(1).HasPlayerSeat && !ai.IsPlayerSeated(1), "ReleaseSeat clears seat and AI flag");

            // SP second command (AdjustCategoryAllocation) also auto-claims seamlessly.
            WarOrderResult catOk = cmd.AdjustCategoryAllocation(model, 1, 1UL, isSingleplayer: true, WarProductionCategory.ArmorMech, 1);
            TestRunner.Assert(catOk.Accepted && cmd.GetOrCreateSeat(1).HasPlayerSeat && ai.IsPlayerSeated(1),
                "SP AdjustCategoryAllocation auto-claims seat");

            // SeatsClosed (living war off) still blocks SP auto-seat.
            cmd.ReleaseSeat(1, 1UL, isHost: true, ai);
            cmd.SeatsClosed = true;
            WarOrderResult closedRes = cmd.SetAirDoctrine(model, 1, 1UL, isSingleplayer: true, WarAirPriority.CloseAirSupport, WarFormationSize.Flight4);
            TestRunner.Assert(!closedRes.Accepted && !cmd.GetOrCreateSeat(1).HasPlayerSeat, "SeatsClosed blocks SP auto-seat");
        });

        TestRunner.Run("11. WarGroupCatalog Battle Group composition & missing summaries use readable labels (zero raw keys)", () =>
        {
            string[] rawKeys = { "AFV8_IFV", "AFV8_APC", "AFV8_SAM", "Linebreaker_IFV", "SPAAG2", "SPAAG1", "HLT-MART", "Truck2-MLRS", "UGVDozer1", "UGV1_grenade" };
            var emptyStock = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            for (byte side = 1; side <= 2; side++)
            {
                WarGroupTemplateStatusView[] statuses = WarGroupCatalog.ComputeAllGroupTemplateStatuses(side, emptyStock);
                TestRunner.AssertEqual(WarGroupCatalog.GroupTemplateCount, statuses.Length, $"all 6 templates computed for side {side}");
                for (int i = 0; i < statuses.Length; i++)
                {
                    WarGroupTemplateStatusView st = statuses[i];
                    TestRunner.Assert(!string.IsNullOrWhiteSpace(st.CompositionSummary), "composition non-empty");
                    TestRunner.Assert(st.MissingSummary.StartsWith("Need ", StringComparison.Ordinal) &&
                        st.MissingSummary.EndsWith(" more", StringComparison.Ordinal),
                        $"readable missing summary: {st.MissingSummary}");
                    for (int k = 0; k < rawKeys.Length; k++)
                    {
                        TestRunner.Assert(!st.CompositionSummary.Contains(rawKeys[k], StringComparison.Ordinal),
                            $"composition hides raw key {rawKeys[k]}: {st.CompositionSummary}");
                        TestRunner.Assert(!st.MissingSummary.Contains(rawKeys[k], StringComparison.Ordinal),
                            $"missing summary hides raw key {rawKeys[k]}: {st.MissingSummary}");
                    }
                }
            }
        });

        TestRunner.Run("12. FOW redacts enemy AirDoctrines & unspotted General.Status, ToViewerSnapshotView(0) redacts all, and client AirDoctrine telemetry syncs", () =>
        {
            var model = BuildTwoZoneModel();
            WarTheaterRules.EnsureSideGeneralsAndEffects(model);

            // Set up both sides' air doctrines with real telemetry and distinct AssetsIntel.
            model.GetOrCreateAirDoctrine(1).Priority = WarAirPriority.CloseAirSupport;
            model.SetAirDoctrineTelemetry(1, maxAircraft: 20, readyFixed: 14, readyRotary: 6);
            model.GetOrCreateAirDoctrine(2).Priority = WarAirPriority.AirSuperiority;
            model.SetAirDoctrineTelemetry(2, maxAircraft: 24, readyFixed: 18, readyRotary: 4);

            model.SetAssetsIntelForSide(1, new WarTheaterAssetsIntelView(2, 1, 8, 3, 2, 1));
            model.SetAssetsIntelForSide(2, new WarTheaterAssetsIntelView(5, 4, 12, 7, 2, 1));
            model.SetAssetsIntel(new WarTheaterAssetsIntelView(2, 1, 8, 3, 2, 1));

            // Put an unspotted side-2 general in transit and verify status is redacted for side 1.
            int g201 = WarGeneralCatalog.MakeGeneralId(2, 1);
            WarGeneral enemyGen = model.FindGeneral(g201);
            enemyGen.Status = WarGeneralStatus.InTransitAir;
            enemyGen.X = 4500f;
            enemyGen.Z = 900f;
            enemyGen.SpottedByMask = 0;

            model.UpsertGroup(new BattleGroup(1, 1, "1st ARM", WarGroupTemplate.Armor, aliveCount: 8, maxCount: 11));
            model.UpsertAirPackage(new WarAirPackage(1, 1, "VIPER 1", WarAirPackageKind.CapSweep, "fluid-four", false, aliveCount: 4, plannedCount: 4));

            // BuildIntelFowView uses per-side AssetsIntel (side 2 does NOT see host side 1's counts).
            WarIntelFowView side2Intel = WarReconIntel.BuildIntelFowView(model, 2);
            TestRunner.AssertEqual(12, side2Intel.AssetsIntel.FriendlyAirSorties, "BuildIntelFowView(2) reads side 2 AssetsIntel");
            TestRunner.AssertEqual(7, side2Intel.AssetsIntel.EnemyAirSpotted, "BuildIntelFowView(2) reads side 2 spotted enemy air");

            // ToViewerSnapshotView(0) MUST redact ALL secrets instead of leaking host god-view!
            WarSnapshotView unassignedView = model.ToViewerSnapshotView(0);
            TestRunner.AssertEqual(0, unassignedView.Groups.Length, "ToViewerSnapshotView(0) redacts all groups");
            TestRunner.AssertEqual(0, unassignedView.AirPackages.Length, "ToViewerSnapshotView(0) redacts all air packages");
            TestRunner.AssertEqual(0, unassignedView.AirDoctrines.Length, "ToViewerSnapshotView(0) redacts all air doctrines");
            TestRunner.AssertEqual(0, unassignedView.Generals.Length, "ToViewerSnapshotView(0) redacts all generals");
            TestRunner.AssertEqual(0, unassignedView.AssetsIntel.FriendlyAirSorties, "ToViewerSnapshotView(0) zeroes AssetsIntel");

            // ToViewerSnapshotView(1) hides enemy air doctrine and redacts unspotted enemy general Status.
            WarSnapshotView side1View = model.ToViewerSnapshotView(1);
            TestRunner.AssertEqual(1, side1View.AirDoctrines.Length, "ToViewerSnapshotView(1) keeps only friendly air doctrine");
            TestRunner.AssertEqual(20, side1View.AirDoctrines[0].MaxAircraft, "air doctrine carries MaxAircraft");
            TestRunner.AssertEqual(14, side1View.AirDoctrines[0].ReadyAirframesFixed, "air doctrine carries ReadyAirframesFixed");
            TestRunner.AssertEqual(6, side1View.AirDoctrines[0].ReadyAirframesRotary, "air doctrine carries ReadyAirframesRotary");
            bool foundEnemyGen = false;
            for (int i = 0; i < side1View.Generals.Length; i++)
            {
                if (side1View.Generals[i].Id == g201)
                {
                    foundEnemyGen = true;
                    TestRunner.AssertEqual(WarGeneralStatus.Ready, side1View.Generals[i].Status, "ToViewerSnapshotView(1) hides unspotted enemy general transit status");
                }
            }
            TestRunner.Assert(foundEnemyGen, "enemy general roster entry present");

            // Wire FilterSnapshotForViewer + client ApplySnapshot retains air doctrine telemetry and strips enemy doctrine & status.
            WarModelSnapshot raw = model.ExportSnapshot();
            WarModelSnapshot side1Wire = WarReconIntel.FilterSnapshotForViewer(raw, 1, model.ExportAssetsIntelForSide(1));
            TestRunner.AssertEqual(1, side1Wire.AirDoctrines.Length, "wire snapshot strips enemy AirDoctrine");
            TestRunner.AssertEqual(1, side1Wire.AirDoctrines[0].Side, "wire snapshot keeps viewer AirDoctrine");

            var client = new WarModel { LocalViewerSide = 1 };
            client.ApplySnapshot(side1Wire);
            TestRunner.Assert(client.TryGetAirDoctrineTelemetry(1, out WarAirDoctrineSnapshot cTel) &&
                cTel.MaxAircraft == 20 && cTel.ReadyAirframesFixed == 14 && cTel.ReadyAirframesRotary == 6,
                "client retains synced AirDoctrine telemetry after ApplySnapshot");
            TestRunner.AssertEqual(WarGeneralStatus.Ready, client.FindGeneral(g201).Status, "wire snapshot redacts unspotted enemy general Status");

            // FilterDeltaForViewer also filters AirDoctrines & GeneralDelta Status.
            var rawDelta = new WarModelDelta
            {
                GraphId = model.GraphId,
                BaseRevision = model.Revision,
                NewRevision = model.Revision + 1,
                AirDoctrinesChanged = true,
                AirDoctrines = raw.AirDoctrines,
                GeneralDeltas = new[] { new WarGeneralDelta { GeneralId = g201, Status = WarGeneralStatus.InTransitAir, X = 4500f, Z = 900f, SpottedByMask = 0 } },
            };
            WarModelDelta side1Delta = WarReconIntel.FilterDeltaForViewer(rawDelta, 1, model, model.ExportAssetsIntelForSide(1));
            TestRunner.AssertEqual(1, side1Delta.AirDoctrines.Length, "delta strips enemy AirDoctrine");
            TestRunner.AssertEqual(WarGeneralStatus.Ready, side1Delta.GeneralDeltas[0].Status, "delta redacts unspotted enemy general Status");
        });

        TestRunner.Run("13. CommandGroup checks the town before it touches the group", () =>
        {
            var model = new WarModel();
            model.SetGraph(
                new[]
                {
                    new Zone(1, "B-Rear", WarZoneKind.Airbase, 0f, 0f, owner: 1),
                    new Zone(2, "B-Forward", WarZoneKind.Town, 3000f, 0f, owner: 1),
                    new Zone(3, "P-Town", WarZoneKind.Town, 7000f, 0f, owner: 2),
                },
                new[] { new Link(1, 1, 2), new Link(2, 2, 3) },
                gameTime: 10f);
            var grp = new BattleGroup(1, 1, "1st ARM", WarGroupTemplate.Armor, targetZoneId: 1,
                mission: WarGroupMission.Reserve, stance: WarGroupStance.Defensive, aliveCount: 10, maxCount: 11, isSettledHold: true);
            model.UpsertGroup(grp);
            var cmd = new WarCommandController();
            bool Order(WarGroupMission mission, int town, WarGroupStance stance) =>
                cmd.CommandGroup(model, 1, 1UL, isSingleplayer: true, grp.Id, mission, town, stance).Accepted;
            string State() => $"{grp.Mission},{grp.TargetZoneId},{grp.Stance},{grp.IsSettledHold}";

            TestRunner.Assert(!Order(WarGroupMission.Objective, 9999, WarGroupStance.Aggressive), "no such town");
            TestRunner.AssertEqual("Reserve,1,Defensive,True", State(), "untouched");
            TestRunner.Assert(Order(WarGroupMission.Objective, 2, WarGroupStance.Aggressive), "a town of ours");
            TestRunner.AssertEqual("Objective,2,Aggressive,False", State(), "new task");
            TestRunner.Assert(!Order(WarGroupMission.Garrison, 3, WarGroupStance.HoldFire), "enemy town");
            TestRunner.AssertEqual("Objective,2,Aggressive,False", State(), "untouched");
        });

        TestRunner.EndSuite();
    }

    private static WarModel BuildTwoZoneModel()
    {
        var model = new WarModel();
        model.SetGraph(
            new[]
            {
                new Zone(1, "B-HQ", WarZoneKind.Airbase, 0f, 0f, owner: 1, strength: 0.5f, supply: 1f),
                new Zone(2, "P-HQ", WarZoneKind.Airbase, 6000f, 0f, owner: 2, strength: 0.5f, supply: 1f),
            },
            new[] { new Link(1, 1, 2, supplyFlow: 1f) },
            gameTime: 10f);
        return model;
    }
}
