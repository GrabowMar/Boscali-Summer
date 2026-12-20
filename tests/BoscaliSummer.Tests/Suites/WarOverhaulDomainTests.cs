using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain.War;

namespace BoscaliSummer.Tests.Suites;

internal static class WarOverhaulDomainTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("War Overhaul Domain (Groups, Fronts, FOW, Revisions, Economy)");

        TestRunner.Run("1. Macro Battle Group catalog defines 6 archetypes (8-16 vehicles) with BDF/PALA chassis & deficits", () =>
        {
            TestRunner.AssertEqual(6, WarBrigadeCatalog.GroupTemplateCount, "6 macro battle group templates");
            for (int t = 0; t < WarBrigadeCatalog.GroupTemplateCount; t++)
            {
                var tmpl = (WarGroupTemplate)t;
                int bdfCount = WarBrigadeCatalog.GetGroupTotalUnitCount(tmpl, side: 1, isPrimevaOverride: false);
                int palaCount = WarBrigadeCatalog.GetGroupTotalUnitCount(tmpl, side: 2, isPrimevaOverride: true);
                TestRunner.Assert(bdfCount >= 8 && bdfCount <= WarRules.MaxVehiclesPerGroup, $"{tmpl} BDF count {bdfCount} in [8..16]");
                TestRunner.Assert(palaCount >= 8 && palaCount <= WarRules.MaxVehiclesPerGroup, $"{tmpl} PALA count {palaCount} in [8..16]");
            }

            string[] bdfConvoys = WarBrigadeCatalog.GetSupplyConvoyTruckKeys(1, isPrimevaOverride: false);
            string[] palaConvoys = WarBrigadeCatalog.GetSupplyConvoyTruckKeys(2, isPrimevaOverride: true);
            TestRunner.Assert(bdfConvoys.Length > 0 && bdfConvoys[0].StartsWith("HLT-", StringComparison.OrdinalIgnoreCase), "BDF convoys use HLT trucks");
            TestRunner.Assert(palaConvoys.Length > 0 && palaConvoys[0].StartsWith("Truck2-", StringComparison.OrdinalIgnoreCase), "PALA convoys use Truck2 trucks");

            TestRunner.AssertEqual(WarGroupTemplate.Armor, WarBrigadeCatalog.ClassifyGroupTemplateFromKeys(new[] { "MBT", "MBT", "AFV8_IFV", "SPAAG2" }), "MBT cluster classifies as Armor");
            TestRunner.AssertEqual(WarGroupTemplate.FireSupport, WarBrigadeCatalog.ClassifyGroupTemplateFromKeys(new[] { "HLT-MART", "HLT-MART", "HLT-M" }), "ARTY cluster classifies as FireSupport");
            TestRunner.AssertEqual(WarGroupTemplate.AirDefense, WarBrigadeCatalog.ClassifyGroupTemplateFromKeys(new[] { "RadarSAM1", "AFV8_SAM", "SPAAG2", "HLT-R" }), "SAM cluster classifies as AirDefense");

            var model = BuildTwoZoneModel();
            var grp = new BattleGroup(1, side: 1, "1st ARM", WarGroupTemplate.Armor, aliveCount: 5, maxCount: 11);
            model.UpsertGroup(grp);
            Dictionary<string, int> deficits = WarBrigadeCatalog.ComputeGroupDeficits(model, side: 1, isPrimevaOverride: false);
            int totalDeficit = 0;
            foreach (int n in deficits.Values) totalDeficit += n;
            TestRunner.AssertEqual(6, totalDeficit, "depleted Armor group reports exact 6-vehicle deficit");
        });

        TestRunner.Run("2. BattleGroup sticky FrontSlotIndex survives removal & empty groups prune cleanly", () =>
        {
            var model = BuildTwoZoneModel();
            var cmd = new WarCommandController();
            var ai = new WarGeneralAi();
            TestRunner.Assert(cmd.TakeSeat(1, 1UL, "Cmdr", ai, isHost: true).Accepted, "take seat side 1");
            Front bdfFront = FindSideFront(model, 1);
            TestRunner.Assert(bdfFront != null, "BDF border front exists");

            TestRunner.Assert(cmd.DeployGroup(model, 1, 1UL, true, WarGroupTemplate.Armor, 1, bdfFront.Id, false).Accepted, "deploy group 1");
            TestRunner.Assert(cmd.DeployGroup(model, 1, 1UL, true, WarGroupTemplate.Mechanized, 1, bdfFront.Id, false).Accepted, "deploy group 2");
            TestRunner.Assert(cmd.DeployGroup(model, 1, 1UL, true, WarGroupTemplate.AssaultRecon, 1, bdfFront.Id, false).Accepted, "deploy group 3");
            TestRunner.AssertEqual(3, model.Groups.Count, "3 groups created");
            TestRunner.AssertEqual(0, model.Groups[0].FrontSlotIndex, "group 1 slot 0");
            TestRunner.AssertEqual(1, model.Groups[1].FrontSlotIndex, "group 2 slot 1");
            TestRunner.AssertEqual(2, model.Groups[2].FrontSlotIndex, "group 3 slot 2");

            int g1Id = model.Groups[0].Id;
            int g2Id = model.Groups[1].Id;
            int g3Id = model.Groups[2].Id;

            // Remove middle group: remaining groups must keep exact sticky slots 0 and 2!
            model.RemoveGroup(g2Id);
            TestRunner.AssertEqual(0, model.FindGroup(g1Id).FrontSlotIndex, "group 1 keeps slot 0");
            TestRunner.AssertEqual(2, model.FindGroup(g3Id).FrontSlotIndex, "group 3 keeps slot 2");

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

            ai.Tick(model, Array.Empty<WarUnitInput>(), dtSeconds: 1f);
            TestRunner.Assert(model.FindGroup(autoGrp.Id) == null, "empty auto-adopted group dissolves immediately");
            TestRunner.Assert(model.FindGroup(g3Id) != null, "empty deployed group survives first 1s");

            ai.Tick(model, Array.Empty<WarUnitInput>(), dtSeconds: 10f);
            TestRunner.Assert(model.FindGroup(g3Id) != null, "empty deployed group still alive at 11s (<15s)");

            ai.Tick(model, Array.Empty<WarUnitInput>(), dtSeconds: 6f);
            TestRunner.Assert(model.FindGroup(g3Id) == null, "empty deployed group dissolves after >=15s");
        });

        TestRunner.Run("3. Frontline EMA + deadband absorbs +/-5% strength jitter and defers rebuild to FlushFrontRebuildIfNeeded", () =>
        {
            var model = BuildTwoZoneModel();
            TestRunner.AssertEqual(1, model.FrontLines.Count, "1 border front line");
            int topoBefore = model.TopologyRevision;
            float anchorXBefore = model.FrontLines[0].Points[0].X;

            // Oscillate +/- 5% strength for 10 ticks -> committed ratio & polyline must NOT jitter!
            for (int tick = 0; tick < 10; tick++)
            {
                float s1 = tick % 2 == 0 ? 0.54f : 0.46f;
                float s2 = tick % 2 == 0 ? 0.46f : 0.54f;
                model.UpdateZoneMetrics(1, s1, 1f);
                model.UpdateZoneMetrics(2, s2, 1f);
                model.FlushFrontRebuildIfNeeded();
            }

            TestRunner.AssertEqual(topoBefore, model.TopologyRevision, "+/-5% jitter does not bump TopologyRevision");
            TestRunner.AssertNear(anchorXBefore, model.FrontLines[0].Points[0].X, 1e-2f, "front polyline stays motionless under +/-5% jitter");

            // Large sustained strength shift (0.95 vs 0.15) crosses EMA + deadband + 120m shift.
            for (int tick = 0; tick < 8; tick++)
            {
                model.UpdateZoneMetrics(1, 0.95f, 1f);
                model.UpdateZoneMetrics(2, 0.15f, 1f);
                model.FlushFrontRebuildIfNeeded();
            }

            TestRunner.Assert(model.TopologyRevision > topoBefore, "sustained shift commits new front topology");
            TestRunner.Assert(model.FrontLines[0].Points[0].X > anchorXBefore + 100f, "front anchor advances toward weakened enemy zone");
        });

        TestRunner.Run("4. Drawn frontlines keep ComponentId == 0, never duplicate auto fronts, and DeleteFrontLine cleans groups", () =>
        {
            var model = BuildTwoZoneModel();
            var cmd = new WarCommandController();
            TestRunner.Assert(cmd.TakeSeat(1, 1UL, "Cmdr", null, isHost: true).Accepted, "take seat side 1");
            Front autoFront = FindSideFront(model, 1);
            TestRunner.Assert(autoFront != null && autoFront.ComponentId > 0, "auto front has ComponentId > 0");

            WarPoint[] pts = { new WarPoint(1500f, -2000f), new WarPoint(1500f, 2000f) };
            // Passing auto front ID must NOT corrupt autoFront into IsPlayerDrawn; it allocates a new player front.
            WarOrderResult res = cmd.DrawFrontLine(model, 1, 1UL, true, autoFront.Id, isFallback: false, pts);
            TestRunner.Assert(res.Accepted, "DrawFrontLine accepted");
            TestRunner.Assert(!autoFront.IsPlayerDrawn && autoFront.ComponentId > 0, "auto border front untouched");

            Front drawn = null;
            for (int i = 0; i < model.Fronts.Count; i++)
                if (model.Fronts[i].Side == 1 && model.Fronts[i].IsPlayerDrawn) { drawn = model.Fronts[i]; break; }
            TestRunner.Assert(drawn != null && drawn.ComponentId == 0, "player-drawn front has ComponentId == 0");

            // Assign a BattleGroup to the drawn front, trigger RebuildFronts -> zero duplicates.
            TestRunner.Assert(cmd.DeployGroup(model, 1, 1UL, true, WarGroupTemplate.Mechanized, 1, drawn.Id, false).Accepted, "deploy group to drawn front");
            int frontCountBefore = model.Fronts.Count;
            model.MarkZoneMetricsChanged();
            model.FlushFrontRebuildIfNeeded();
            TestRunner.AssertEqual(frontCountBefore, model.Fronts.Count, "RebuildFronts preserves player front without duplicating auto front");

            // Delete drawn front -> group cleanly reassigned to Reserve with FrontId == 0 & FrontSlotIndex == -1.
            TestRunner.Assert(cmd.DeleteFrontLine(model, 1, 1UL, true, drawn.Id).Accepted, "DeleteFrontLine accepted");
            BattleGroup grp = model.Groups[0];
            TestRunner.AssertEqual(0, grp.FrontId, "deleted front unassigns group FrontId");
            TestRunner.AssertEqual(-1, grp.FrontSlotIndex, "deleted front resets FrontSlotIndex");
            TestRunner.AssertEqual(WarGroupMission.Reserve, grp.Mission, "deleted front moves group to Reserve");
        });

        TestRunner.Run("5. FrontLineGeometry.ComputeFacingNormal is invariant to draw direction", () =>
        {
            var model = BuildTwoZoneModel(); // Side 1 at X=0, Side 2 at X=6000
            WarPoint[] northToSouth = { new WarPoint(2000f, 3000f), new WarPoint(2000f, -3000f) };
            WarPoint[] southToNorth = { new WarPoint(2000f, -3000f), new WarPoint(2000f, 3000f) };

            (float nx1, float nz1) = FrontLineGeometry.ComputeFacingNormal(model, side: 1, northToSouth);
            (float nx2, float nz2) = FrontLineGeometry.ComputeFacingNormal(model, side: 1, southToNorth);

            TestRunner.Assert(nx1 > 0.9f, $"north->south normal points +X toward enemy ({nx1:F2}, {nz1:F2})");
            TestRunner.AssertNear(nx1, nx2, 1e-3f, "facing normal X identical regardless of draw direction");
            TestRunner.AssertNear(nz1, nz2, 1e-3f, "facing normal Z identical regardless of draw direction");
        });

        TestRunner.Run("6. SubdivideRoadPathForWire bounds every segment <= 50 km for 2m short wire encoding", () =>
        {
            WarPoint[] longRoad = { new WarPoint(0f, 0f), new WarPoint(120000f, 0f) };
            WarPoint[] wire = FrontLineGeometry.SubdivideRoadPathForWire(longRoad);
            TestRunner.Assert(wire.Length >= 4, $"120 km link subdivided into {wire.Length} points");
            for (int i = 1; i < wire.Length; i++)
            {
                float dx = MathF.Abs(wire[i].X - wire[i - 1].X);
                float dz = MathF.Abs(wire[i].Z - wire[i - 1].Z);
                TestRunner.Assert(dx <= FrontLineGeometry.MaxWireRoadStepM + 1f && dz <= FrontLineGeometry.MaxWireRoadStepM + 1f,
                    $"wire segment {i} delta ({dx:F0}, {dz:F0}) fits safely in 2m short");
            }
        });

        TestRunner.Run("7. WarReconIntel redacts enemy groups/air/offensives/fronts for viewers & side 0, and ToViewerSnapshotView protects host", () =>
        {
            var model = BuildTwoZoneModel();
            var cmd = new WarCommandController();
            TestRunner.Assert(cmd.TakeSeat(2, 2UL, "RedCmdr", null, isHost: true).Accepted, "take seat side 2");

            // Side 2 has an unspotted group, a spotted group, an unspotted air package, a spotted air package, an offensive, and a drawn fallback front.
            var gHidden = new BattleGroup(10, 2, "PALA Hidden", WarGroupTemplate.Armor, frontId: 2, targetZoneId: 2, x: 5123f, z: 456f, unitIds: new[] { 501, 502 });
            var gSpotted = new BattleGroup(11, 2, "PALA Spotted", WarGroupTemplate.Mechanized, frontId: 2, targetZoneId: 2, x: 4847f, z: -263f, unitIds: new[] { 503, 504 });
            gSpotted.SetSpottedBy(1, true);
            model.UpsertGroup(gHidden);
            model.UpsertGroup(gSpotted);

            var airHidden = new WarAirPackage(20, 2, "RED 1", WarAirPackageKind.CapSweep, "fluid-four", false, targetZoneId: 1, x: 5500f, z: 100f);
            var airSpotted = new WarAirPackage(21, 2, "RED 2", WarAirPackageKind.CasStrike, "fluid-four", false, targetZoneId: 1, x: 3142f, z: 788f);
            airSpotted.SetSpottedBy(1, true);
            model.UpsertAirPackage(airHidden);
            model.UpsertAirPackage(airSpotted);

            Front enemyFront = FindSideFront(model, 2);
            enemyFront.PlanSentence = "ADVANCE -> B-HQ";
            model.UpsertOffensive(new Offensive(30, 2, enemyFront.Id, new[] { 1 }));
            TestRunner.Assert(cmd.DrawFrontLine(model, 2, 2UL, true, 0, isFallback: true, new[] { new WarPoint(5500f, -1000f), new WarPoint(5500f, 1000f) }).Accepted,
                "enemy fallback drawn");
            model.SetAssetsIntelForSide(1, new WarTheaterAssetsIntelView(1, 0, 4, 1, 2, 0));
            model.SetAssetsIntelForSide(2, new WarTheaterAssetsIntelView(2, 1, 6, 3, 2, 0));

            WarModelSnapshot raw = model.ExportSnapshot();

            // Unassigned joiner (side 0) sees ZERO groups, air packages, offensives, or assets intel.
            WarModelSnapshot side0 = WarReconIntel.FilterSnapshotForViewer(raw, viewerSide: 0);
            TestRunner.AssertEqual(0, side0.Groups.Length, "side 0 sees 0 groups");
            TestRunner.AssertEqual(0, side0.AirPackages.Length, "side 0 sees 0 air packages");
            TestRunner.AssertEqual(0, side0.Offensives.Length, "side 0 sees 0 offensives");
            TestRunner.AssertEqual(0, side0.AssetsIntel.FriendlyAirSorties, "side 0 sees zeroed AssetsIntel");

            // Side 1 viewer sees ONLY spotted enemy group & spotted enemy air package (redacted + 100m quantized), ZERO enemy offensives, ZERO enemy drawn fallback fronts!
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

            for (int i = 0; i < side1.Fronts.Length; i++)
            {
                WarFrontSnapshot fr = side1.Fronts[i];
                if (fr.Side == 2)
                {
                    TestRunner.Assert(!fr.IsPlayerDrawn && !fr.IsFallbackLine, "enemy drawn/fallback fronts stripped");
                    TestRunner.AssertEqual(string.Empty, fr.PlanSentence, "enemy PlanSentence stripped");
                }
            }

            // Host authoritative view keeps all groups while ToViewerSnapshotView(1) redacts enemy secrets.
            WarSnapshotView hostAuth = model.ToSnapshotView();
            WarSnapshotView hostViewer = model.ToViewerSnapshotView(1);
            TestRunner.AssertEqual(2, hostAuth.Groups.Length, "host ToSnapshotView remains authoritative");
            TestRunner.AssertEqual(1, hostViewer.Groups.Length, "host ToViewerSnapshotView(1) redacts unspotted enemy group");
            TestRunner.AssertEqual(0, hostViewer.Offensives.Count, "host ToViewerSnapshotView(1) redacts enemy offensive");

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
            };
            WarModelDelta side1Delta = WarReconIntel.FilterDeltaForViewer(rawDelta, 1, model, model.ExportAssetsIntelForSide(1));
            TestRunner.AssertEqual(1, side1Delta.GroupDeltas.Length, "unspotted enemy GroupDelta stripped");
            TestRunner.AssertEqual(11, side1Delta.GroupDeltas[0].GroupId, "spotted enemy GroupDelta kept");
            TestRunner.AssertNear(4900f, side1Delta.GroupDeltas[0].X, 1e-2f, "spotted GroupDelta X quantized to 100m");
            TestRunner.AssertEqual(1, side1Delta.AirPackageDeltas.Length, "unspotted enemy AirPackageDelta stripped");
            TestRunner.AssertEqual(0, side1Delta.OffensiveDeltas.Length, "enemy OffensiveDelta stripped");
        });

        TestRunner.Run("8. Split revisions (TopologyRevision vs CountersRevision) & WarGraphSnapshot + slim ApplySnapshot/Delta", () =>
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

        TestRunner.Run("9. Static non-ETA Front.PlanSentence stays stable across buildup countdown ticks", () =>
        {
            var model = BuildTwoZoneModel();
            var ai = new WarGeneralAi { BuildUpDurationS = 20f };
            ai.Tick(model, Array.Empty<WarUnitInput>(), dtSeconds: 1f);
            Front f = FindSideFront(model, 1);
            TestRunner.Assert(f != null && f.PlanSentence.StartsWith("STAGING ->", StringComparison.Ordinal), $"initial staging sentence: {f?.PlanSentence}");
            string firstSentence = f.PlanSentence;

            ai.Tick(model, Array.Empty<WarUnitInput>(), dtSeconds: 4f);
            TestRunner.AssertEqual(firstSentence, f.PlanSentence, "PlanSentence does not churn with countdown seconds during buildup");
        });

        TestRunner.Run("10. Factory general factory_output (+20%), Economy presets, and WarPosture.Breakthrough", () =>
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

            // WarPosture.Breakthrough accepted by PreviewOrder and applies Rush tempo + Main priority.
            Front front = FindSideFront(model, 1);
            var breakthroughOrder = new WarOrder
            {
                Side = 1,
                Verb = WarVerbKind.Posture,
                FrontId = front.Id,
                Posture = WarPosture.Breakthrough,
            };
            WarOrderPreview preview = WarOrders.PreviewOrder(model, ai, breakthroughOrder);
            TestRunner.Assert(preview.Valid, $"Breakthrough preview valid ({preview.SummaryLine})");
            WarOrderResult exec = cmd.ExecuteOrder(model, ai, 1UL, true, breakthroughOrder);
            TestRunner.Assert(exec.Accepted, "Breakthrough order accepted");
            TestRunner.AssertEqual(WarPosture.Breakthrough, front.Posture, "front posture set to Breakthrough");
            TestRunner.AssertEqual(WarAggressiveness.Rush, front.Aggressiveness, "Breakthrough sets Rush tempo");
            TestRunner.AssertEqual(WarPriority.Main, front.Directive.Priority, "Breakthrough sets Main priority");
        });

        TestRunner.Run("11. WarModel.BeginBatch/EndBatch coalesces tick mutations & Link entrench buckets avoid TopologyRevision churn", () =>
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

        TestRunner.Run("12. AutoAdoptCluster distributes combat groups across nearest fronts & keeps AirDefense on Garrison", () =>
        {
            var model = new WarModel();
            // Two disconnected fronts: North (Z = +12000) and South (Z = -12000).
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

            Front northFront = null;
            Front southFront = null;
            for (int i = 0; i < model.Fronts.Count; i++)
            {
                Front f = model.Fronts[i];
                if (f.Side != 1) continue;
                if (f.HqZoneId == 1) northFront = f;
                else if (f.HqZoneId == 3) southFront = f;
            }
            TestRunner.Assert(northFront != null && southFront != null && northFront.Id != southFront.Id, "two distinct side-1 fronts exist");

            BattleGroup northGrp = model.AutoAdoptCluster(1, new[] { 101, 102, 103, 104 }, 1000f, 11800f, 1, WarGroupTemplate.Armor);
            BattleGroup southGrp = model.AutoAdoptCluster(1, new[] { 201, 202, 203, 204 }, 1000f, -11800f, 3, WarGroupTemplate.Mechanized);
            BattleGroup samGrp = model.AutoAdoptCluster(1, new[] { 301, 302, 303, 304 }, 200f, 12100f, 1, WarGroupTemplate.AirDefense);

            TestRunner.AssertEqual(northFront.Id, northGrp.FrontId, "north cluster assigned to North front");
            TestRunner.AssertEqual(southFront.Id, southGrp.FrontId, "south cluster assigned to South front (not piled onto Front #1)");
            TestRunner.AssertEqual(0, samGrp.FrontId, "AirDefense cluster keeps Garrison mission at home zone instead of piling on front");
            TestRunner.AssertEqual(WarGroupMission.Garrison, samGrp.Mission, "AirDefense stays Garrison");
        });

        TestRunner.Run("13. SP seamless auto-seat on first order + explicit ReleaseSeat vs MP strict seat authority", () =>
        {
            var model = BuildTwoZoneModel();
            var ai = new WarGeneralAi();
            var cmd = new WarCommandController();
            cmd.BindAi(ai);
            Front f = FindSideFront(model, 1);

            // MP unseated order is strictly rejected.
            WarOrderResult mpDenied = cmd.ExecuteOrder(model, ai, 100UL, isSingleplayer: false, new WarOrder
            {
                Side = 1, Verb = WarVerbKind.Posture, FrontId = f.Id, Posture = WarPosture.Advance,
            });
            TestRunner.Assert(!mpDenied.Accepted, "MP unseated order rejected");
            TestRunner.Assert(!cmd.GetOrCreateSeat(1).HasPlayerSeat, "MP denial leaves seat unheld");

            // SP first order auto-claims seat seamlessly and notifies bound WarGeneralAi.
            WarOrderResult spOk = cmd.ExecuteOrder(model, ai, 1UL, isSingleplayer: true, new WarOrder
            {
                Side = 1, Verb = WarVerbKind.Posture, FrontId = f.Id, Posture = WarPosture.Advance,
            });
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

        TestRunner.Run("14. ADVANCE/BREAKTHROUGH/ATTACK set ExecutePlan=true & player ATTACK launches in CanLaunchOffensive", () =>
        {
            var model = new WarModel();
            model.SetGraph(
                new[]
                {
                    new Zone(1, "B-HQ", WarZoneKind.Airbase, 0f, 0f, owner: 1, strength: 0.30f, supply: 1f),
                    new Zone(2, "P-Fort", WarZoneKind.Airbase, 6000f, 0f, owner: 2, strength: 0.95f, supply: 1f),
                },
                new[] { new Link(1, 1, 2, supplyFlow: 1f) },
                gameTime: 10f);

            var ai = new WarGeneralAi();
            var cmd = new WarCommandController();
            Front f = FindSideFront(model, 1);
            f.ExecutePlan = false;

            WarOrderResult advRes = cmd.ExecuteOrder(model, ai, 1UL, isSingleplayer: true, new WarOrder
            {
                Side = 1, Verb = WarVerbKind.Posture, FrontId = f.Id, Posture = WarPosture.Advance,
            });
            TestRunner.Assert(advRes.Accepted && f.ExecutePlan, "ADVANCE re-enables ExecutePlan");

            f.ExecutePlan = false;
            WarOrderResult atkRes = cmd.ExecuteOrder(model, ai, 1UL, isSingleplayer: true, new WarOrder
            {
                Side = 1, Verb = WarVerbKind.Offensive, FrontId = f.Id, ZoneId = 2,
            });
            TestRunner.Assert(atkRes.Accepted && f.ExecutePlan && f.Directive.Intent == WarIntent.Secure, "ATTACK arrow sets Secure and ExecutePlan=true");

            // Group with 0.45 readiness facing 0.95 fortress: AI caution blocks launch, player-ordered ATTACK launches!
            model.UpsertGroup(new BattleGroup(1, 1, "1st ARM", WarGroupTemplate.Armor, frontId: f.Id, frontSlotIndex: 0,
                targetZoneId: 1, mission: WarGroupMission.Frontline, readiness: 0.45f, aliveCount: 8, maxCount: 11));
            var off = new Offensive(1, 1, f.Id, new[] { 2 }, WarOffensivePhase.BuildUp, 1f, 0f);
            TestRunner.Assert(!WarGeneralAi.CanLaunchOffensive(model, off, f, playerOrdered: false), "AI caution holds against strong fortress");
            TestRunner.Assert(WarGeneralAi.CanLaunchOffensive(model, off, f, playerOrdered: true), "player ATTACK arrow launches once readiness >= 0.25");
        });

        TestRunner.Run("15. Duplicate same-HQ front labels are disambiguated while single-HQ keeps '<Name> Front'", () =>
        {
            var singleModel = BuildTwoZoneModel();
            Front singleFront = FindSideFront(singleModel, 1);
            TestRunner.AssertEqual("B-HQ Front", WarGeneralAi.FormatFrontLabel(singleModel, singleFront), "single front keeps '<Name> Front'");

            // Two real disconnected border fronts sharing the same friendly HQ zone 'Radar Station'
            // (enemy prong North Port vs neutral prong South Depot — the exact WarBox duplicate-name scenario).
            var dupModel = new WarModel();
            dupModel.SetGraph(
                new[]
                {
                    new Zone(1, "Radar Station", WarZoneKind.OpsSite, 0f, 0f, owner: 1),
                    new Zone(2, "North Port", WarZoneKind.Port, 0f, 6000f, owner: 2),
                    new Zone(3, "South Depot", WarZoneKind.Factory, 0f, -6000f, owner: 0),
                },
                new[] { new Link(1, 1, 2), new Link(2, 1, 3) },
                gameTime: 10f);

            Front fNorth = null;
            Front fSouth = null;
            for (int i = 0; i < dupModel.Fronts.Count; i++)
            {
                Front f = dupModel.Fronts[i];
                if (f.Side != 1 || f.IsFallbackLine) continue;
                if (f.LinkIds != null && Array.IndexOf(f.LinkIds, 1) >= 0) fNorth = f;
                else if (f.LinkIds != null && Array.IndexOf(f.LinkIds, 2) >= 0) fSouth = f;
            }
            TestRunner.Assert(fNorth != null && fSouth != null, "SetGraph creates two separate side-1 fronts at Radar Station");

            var fFallback = new Front(12, 1, 0, Array.Empty<int>(), Array.Empty<int>(), hqZoneId: 1, isPlayerDrawn: true, isFallbackLine: true,
                controlPoints: new[] { new WarPoint(-500f, 0f), new WarPoint(-500f, 500f) });
            dupModel.UpsertPlayerFront(fFallback);

            string lblNorth = WarGeneralAi.FormatFrontLabel(dupModel, fNorth);
            string lblSouth = WarGeneralAi.FormatFrontLabel(dupModel, fSouth);
            string lblFallback = WarGeneralAi.FormatFrontLabel(dupModel, fFallback);
            TestRunner.Assert(!string.Equals(lblNorth, lblSouth, StringComparison.Ordinal),
                $"duplicate same-HQ fronts get distinct labels ('{lblNorth}' vs '{lblSouth}')");
            TestRunner.Assert(lblNorth.Contains("North Port", StringComparison.Ordinal) && lblSouth.Contains("South Depot", StringComparison.Ordinal),
                $"disambiguated labels include opposing sectors ('{lblNorth}', '{lblSouth}')");
            TestRunner.AssertEqual("Radar Station Fallback", lblFallback, "fallback line formatted clearly");
        });

        TestRunner.Run("16. WarBrigadeCatalog Battle Group composition & missing summaries use readable labels (zero raw keys)", () =>
        {
            string[] rawKeys = { "AFV8_IFV", "AFV8_APC", "AFV8_SAM", "Linebreaker_IFV", "SPAAG2", "SPAAG1", "HLT-MART", "Truck2-MLRS", "UGVDozer1", "UGV1_grenade" };
            var emptyStock = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            for (byte side = 1; side <= 2; side++)
            {
                WarGroupTemplateStatusView[] statuses = WarBrigadeCatalog.ComputeAllGroupTemplateStatuses(side, emptyStock);
                TestRunner.AssertEqual(WarBrigadeCatalog.GroupTemplateCount, statuses.Length, $"all 6 templates computed for side {side}");
                for (int i = 0; i < statuses.Length; i++)
                {
                    WarGroupTemplateStatusView st = statuses[i];
                    TestRunner.Assert(!string.IsNullOrWhiteSpace(st.CompositionSummary), "composition non-empty");
                    TestRunner.Assert(st.MissingSummary.StartsWith("Need ", StringComparison.Ordinal) &&
                        st.MissingSummary.Contains("vehicle", StringComparison.Ordinal),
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

        TestRunner.Run("17. FOW redacts enemy AirDoctrines & unspotted General.Status, ToViewerSnapshotView(0) redacts all, and client AirDoctrine telemetry syncs", () =>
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

        TestRunner.Run("18. CommandGroup validates targetId before mutating group state & updates TargetZoneId on front assignment", () =>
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

            Front front = FindSideFront(model, 1);
            var grp = new BattleGroup(1, 1, "1st ARM", WarGroupTemplate.Armor, frontId: 0, frontSlotIndex: -1, targetZoneId: 1,
                mission: WarGroupMission.Reserve, stance: WarGroupStance.Defensive, aliveCount: 10, maxCount: 11, isSettledHold: true);
            model.UpsertGroup(grp, topologyChange: true);

            var cmd = new WarCommandController();

            // Invalid frontId MUST NOT mutate Stance, Mission, or IsSettledHold.
            WarOrderResult badFront = cmd.CommandGroup(model, 1, 1UL, isSingleplayer: true, grp.Id, WarGroupMission.Frontline, targetId: 9999, WarGroupStance.Aggressive);
            TestRunner.Assert(!badFront.Accepted, "invalid front rejected");
            TestRunner.AssertEqual(WarGroupMission.Reserve, grp.Mission, "Mission untouched on invalid front");
            TestRunner.AssertEqual(WarGroupStance.Defensive, grp.Stance, "Stance untouched on invalid front");
            TestRunner.Assert(grp.IsSettledHold, "IsSettledHold untouched on invalid front");

            // Valid front assignment sets FrontId, Mission, AND updates TargetZoneId to front.HqZoneId (2).
            WarOrderResult okFront = cmd.CommandGroup(model, 1, 1UL, isSingleplayer: true, grp.Id, WarGroupMission.Frontline, targetId: front.Id, WarGroupStance.Aggressive);
            TestRunner.Assert(okFront.Accepted, "valid front assignment accepted");
            TestRunner.AssertEqual(front.Id, grp.FrontId, "FrontId updated");
            TestRunner.AssertEqual(front.HqZoneId, grp.TargetZoneId, "TargetZoneId updated to front HQ zone");
            TestRunner.AssertEqual(WarGroupStance.Aggressive, grp.Stance, "Stance updated");

            // Invalid Garrison zone (enemy zone 3) MUST NOT strip FrontId or mutate Mission/Stance.
            WarOrderResult badZone = cmd.CommandGroup(model, 1, 1UL, isSingleplayer: true, grp.Id, WarGroupMission.Garrison, targetId: 3, WarGroupStance.HoldFire);
            TestRunner.Assert(!badZone.Accepted, "enemy Garrison zone rejected");
            TestRunner.AssertEqual(front.Id, grp.FrontId, "FrontId preserved on invalid zone");
            TestRunner.AssertEqual(WarGroupMission.Frontline, grp.Mission, "Mission preserved on invalid zone");
            TestRunner.AssertEqual(WarGroupStance.Aggressive, grp.Stance, "Stance preserved on invalid zone");
        });

        TestRunner.Run("19. RunAiGroupMissions keeps Logistics in Reserve & balances Reserve combat groups across fronts", () =>
        {
            var model = new WarModel();
            model.SetGraph(
                new[]
                {
                    new Zone(1, "North-B", WarZoneKind.Airbase, 0f, 10000f, owner: 1),
                    new Zone(2, "North-P", WarZoneKind.Town, 5000f, 10000f, owner: 2),
                    new Zone(3, "South-B", WarZoneKind.Airbase, 0f, -10000f, owner: 1),
                    new Zone(4, "South-P", WarZoneKind.Town, 5000f, -10000f, owner: 2),
                },
                new[] { new Link(1, 1, 2), new Link(2, 3, 4) },
                gameTime: 10f);

            var g1 = new BattleGroup(1, 1, "1st ARM", WarGroupTemplate.Armor, frontId: 0, targetZoneId: 1, mission: WarGroupMission.Reserve, aliveCount: 10, maxCount: 11, x: 0f, z: 9500f);
            var g2 = new BattleGroup(2, 1, "2nd MECH", WarGroupTemplate.Mechanized, frontId: 0, targetZoneId: 3, mission: WarGroupMission.Reserve, aliveCount: 10, maxCount: 12, x: 0f, z: -9500f);
            var gLog = new BattleGroup(3, 1, "1st LOG", WarGroupTemplate.Logistics, frontId: 0, targetZoneId: 1, mission: WarGroupMission.Reserve, aliveCount: 8, maxCount: 10, x: 0f, z: 0f);
            model.UpsertGroup(g1, topologyChange: true);
            model.UpsertGroup(g2, topologyChange: true);
            model.UpsertGroup(gLog, topologyChange: true);

            var ai = new WarGeneralAi();
            ai.Tick(model, Array.Empty<WarUnitInput>(), dtSeconds: 1f);

            TestRunner.Assert(g1.FrontId > 0 && g2.FrontId > 0 && g1.FrontId != g2.FrontId,
                $"combat Reserve groups distributed across both fronts (g1={g1.FrontId}, g2={g2.FrontId})");
            TestRunner.AssertEqual(WarGroupMission.Reserve, gLog.Mission, "Logistics group stays in Reserve (never sent to Frontline)");
            TestRunner.AssertEqual(0, gLog.FrontId, "Logistics group has FrontId == 0");

            // WarSupplyLogic.TickSupplyAndPools updates supply without calling eager front rebuild when zone strength didn't change.
            int topoBefore = model.TopologyRevision;
            WarSupplyLogic.TickSupplyAndPools(model, 1.5f);
            TestRunner.AssertEqual(topoBefore, model.TopologyRevision, "supply-only tick does not force TopologyRevision front rebuild");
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

    private static Front FindSideFront(WarModel model, byte side)
    {
        for (int i = 0; i < model.Fronts.Count; i++)
            if (model.Fronts[i].Side == side) return model.Fronts[i];
        return null;
    }
}
