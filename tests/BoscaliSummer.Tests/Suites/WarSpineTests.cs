using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain.War;

namespace BoscaliSummer.Tests.Suites;

internal static class WarSpineTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("10. War Spine Domain & Core State");

        TestRunner.Run("Graph building populates Zone.LinkIds, computes curved LengthM, builds Fronts & Regiments", () =>
        {
            var model = new WarModel();
            var z1 = new Zone(10, "Boscali Main", WarZoneKind.Airbase, 0f, 0f, owner: 1, strength: 0.7f);
            var z2 = new Zone(20, "Crossroads", WarZoneKind.Town, 3000f, 0f, owner: 1, strength: 0.5f);
            var z3 = new Zone(30, "Primeva Depot", WarZoneKind.Factory, 7000f, 4000f, owner: 2, strength: 0.5f);
            var z4 = new Zone(99, "Orphan", WarZoneKind.Port, 9000f, 9000f, owner: 2, strength: 0.5f);

            var l1 = new Link(1, 10, 20);
            var l2 = new Link(2, 20, 30, new[] { (3000f, 0f), (7000f, 0f), (7000f, 4000f) });
            var lBad = new Link(3, 20, 999);

            model.SetGraph(new[] { z1, z2, z3, z4 }, new[] { l1, l2, lBad }, gameTime: 15f);

            TestRunner.AssertEqual(4, model.Zones.Count, "all 4 valid zones kept");
            TestRunner.AssertEqual(2, model.Links.Count, "invalid endpoint link dropped");
            TestRunner.AssertEqual(1, z1.LinkIds.Length, "z1 has 1 link");
            TestRunner.AssertEqual(2, z2.LinkIds.Length, "z2 has 2 links");
            TestRunner.AssertEqual(0, z4.LinkIds.Length, "orphan z4 has 0 links");
            TestRunner.AssertNear(3000f, l1.LengthM, 1e-2f, "straight fallback length computed");
            TestRunner.AssertNear(8000f, l2.LengthM, 1e-2f, "curved Manhattan RoadPath length = 4000 + 4000");

            TestRunner.AssertEqual(1, model.FrontLines.Count, "one contested link component");
            TestRunner.AssertEqual(2, model.Fronts.Count, "two per-side Fronts created");

            Front bdfFront = model.Fronts[0].Side == 1 ? model.Fronts[0] : model.Fronts[1];
            TestRunner.AssertEqual(20, bdfFront.HqZoneId, "side 1 Front HQZoneId picks side-1 zone on component");

            var reg = new Regiment(1, side: 1, frontId: bdfFront.Id, role: WarRegimentRole.Line, readiness: 0.85f, zoneId: 20, unitIds: new[] { 101, 102 });
            model.UpsertRegiment(reg);
            TestRunner.AssertEqual(1, bdfFront.RegimentIds.Length, "regiment linked to Front.RegimentIds");
            TestRunner.AssertEqual(1, bdfFront.RegimentIds[0], "regiment id matches");

            var off = new Offensive(1, side: 1, frontId: bdfFront.Id, pathZoneIds: new[] { 20, 30, 99, 100 });
            TestRunner.AssertEqual(3, off.PathZoneIds.Length, "offensive path clamped to max 3 zones");
            model.UpsertOffensive(off);
            TestRunner.AssertEqual(1, model.Offensives.Count, "offensive stored");
        });

        TestRunner.Run("Connected-component splitting separates disconnected fronts and merges when bridged", () =>
        {
            var model = new WarModel();
            // North theater: B1(1) -- P1(2), South theater: B2(1) -- P2(2)
            // Connected only by friendly rear link B1--B2 and hostile rear link P1--P2.
            var b1 = new Zone(1, "B1", WarZoneKind.Airbase, 0f, 10000f, owner: 1, strength: 0.6f);
            var p1 = new Zone(2, "P1", WarZoneKind.Airbase, 5000f, 10000f, owner: 2, strength: 0.6f);
            var b2 = new Zone(3, "B2", WarZoneKind.Town, 0f, 0f, owner: 1, strength: 0.5f);
            var p2 = new Zone(4, "P2", WarZoneKind.Town, 5000f, 0f, owner: 2, strength: 0.5f);
            var nMid = new Zone(5, "MidNeutral", WarZoneKind.Port, 2500f, 5000f, owner: 0, strength: 0.2f);

            var links = new[]
            {
                new Link(1, 1, 2), // contested north (1,2)
                new Link(2, 3, 4), // contested south (1,2)
                new Link(3, 1, 3), // rear friendly (1,1)
                new Link(4, 2, 4), // rear hostile (2,2)
            };

            model.SetGraph(new[] { b1, p1, b2, p2 }, links);
            TestRunner.AssertEqual(2, model.FrontLines.Count, "disconnected north and south contested components stay split");
            TestRunner.AssertEqual(4, model.Fronts.Count, "2 sides x 2 components = 4 Fronts");

            // Preserve metadata across rebuild when an unrelated zone or strength updates
            model.Fronts[0].Posture = WarPosture.Attack;
            model.Fronts[0].CommanderId = 42;
            model.Fronts[0].Aggressiveness = WarAggressiveness.Rush;
            model.Fronts[0].PlanSentence = "Push North";

            // Now add neutral bridge: B1--MidNeutral(0)--P2 and B2--MidNeutral(0)
            var bridgedLinks = new[]
            {
                new Link(1, 1, 2),
                new Link(2, 3, 4),
                new Link(3, 1, 3),
                new Link(4, 2, 4),
                new Link(5, 1, 5), // (1,0)
                new Link(6, 5, 4), // (0,2)
                new Link(7, 3, 5), // (1,0)
            };
            model.SetGraph(new[] { b1, p1, b2, p2, nMid }, bridgedLinks);
            // Components: (1,2) north [link 1], (1,2) south [link 2], (1,0) [links 5,7], (2,0) [link 6]
            TestRunner.AssertEqual(4, model.FrontLines.Count, "neutral hub keeps (1,0) and (2,0) distinct from (1,2)");

            // Flip MidNeutral to Primeva (2): now links 5 (B1-N), 7 (B2-N) are (1,2) and link 2 (B2-P2) shares B2 with link 7,
            // while link 1 (B1-P1) shares B1 with link 5! So ALL (1,2) contested links [1, 5, 7, 2] merge into ONE component!
            TestRunner.Assert(model.SetZoneOwner(5, 2), "MidNeutral flips to side 2");
            TestRunner.AssertEqual(1, model.FrontLines.Count, "bridging zone merges north and south into 1 connected component");
            TestRunner.AssertEqual(4, model.FrontLines[0].LinkIds.Length, "merged component contains all 4 contested links");
            TestRunner.AssertEqual(2, model.Fronts.Count, "merged into 1 Front per side");
        });

        TestRunner.Run("Ratio projection along curved RoadPath & clamping away from endpoints", () =>
        {
            TestRunner.AssertNear(0.5f, FrontLineGeometry.ComputeStrengthRatio(0f, 0f), 1e-5f, "0/0 defaults to 0.5");
            TestRunner.AssertNear(0.5f, FrontLineGeometry.ComputeStrengthRatio(0.4f, 0.4f), 1e-5f, "equal strengths -> 0.5");
            TestRunner.AssertNear(WarRules.MaxFrontRatioBothPositive, FrontLineGeometry.ComputeStrengthRatio(0.99f, 0.01f), 1e-5f, "clamped below 1 when both > 0");
            TestRunner.AssertNear(WarRules.MinFrontRatioBothPositive, FrontLineGeometry.ComputeStrengthRatio(0.01f, 0.99f), 1e-5f, "clamped above 0 when both > 0");
            TestRunner.AssertNear(WarRules.MaxFrontRatioOneZero, FrontLineGeometry.ComputeStrengthRatio(0.8f, 0f), 1e-5f, "one zero clamps to MaxFrontRatioOneZero");
            TestRunner.AssertNear(WarRules.MinFrontRatioOneZero, FrontLineGeometry.ComputeStrengthRatio(0f, 0.8f), 1e-5f, "one zero clamps to MinFrontRatioOneZero");

            // L-shaped road: (0,0) -> (1000,0) -> (1000,1000), total length = 2000m
            var curved = new[] { (0f, 0f), (1000f, 0f), (1000f, 1000f) };
            (float x25, float z25) = FrontLineGeometry.SampleRoadPath(curved, 0f, 0f, 1000f, 1000f, 0.25f, out float tx25, out float tz25);
            TestRunner.AssertNear(500f, x25, 1e-2f, "ratio 0.25 sits halfway on first leg X");
            TestRunner.AssertNear(0f, z25, 1e-2f, "ratio 0.25 sits on first leg Z");
            TestRunner.AssertNear(1f, tx25, 1e-4f, "first leg tangent X = 1");
            TestRunner.AssertNear(0f, tz25, 1e-4f, "first leg tangent Z = 0");

            (float x75, float z75) = FrontLineGeometry.SampleRoadPath(curved, 0f, 0f, 1000f, 1000f, 0.75f, out float tx75, out float tz75);
            TestRunner.AssertNear(1000f, x75, 1e-2f, "ratio 0.75 sits on second leg X");
            TestRunner.AssertNear(500f, z75, 1e-2f, "ratio 0.75 sits halfway on second leg Z");
            TestRunner.AssertNear(0f, tx75, 1e-4f, "second leg tangent X = 0");
            TestRunner.AssertNear(1f, tz75, 1e-4f, "second leg tangent Z = 1");

            // Degenerate path stays finite
            (float xd, float zd) = FrontLineGeometry.SampleRoadPath(null, 50f, 50f, 50f, 50f, 0.5f, out float txd, out float tzd);
            TestRunner.Assert(float.IsFinite(xd) && float.IsFinite(zd) && float.IsFinite(txd) && float.IsFinite(tzd), "degenerate road stays finite");
        });

        TestRunner.Run("Polyline ordering & Chaikin smoothing for 1-link and scrambled multi-link fronts", () =>
        {
            // 1-link vertical road -> horizontal perpendicular front bar
            var modelSingle = new WarModel();
            modelSingle.SetGraph(
                new[]
                {
                    new Zone(1, "S", WarZoneKind.Airbase, 0f, 0f, owner: 1, strength: 0.5f),
                    new Zone(2, "N", WarZoneKind.Airbase, 0f, 10000f, owner: 2, strength: 0.5f),
                },
                new[] { new Link(1, 1, 2) });
            FrontLineComponent singleComp = modelSingle.FrontLines[0];
            TestRunner.AssertEqual(3, singleComp.Points.Length, "single link emits 3-point perpendicular front bar");
            TestRunner.AssertNear(5000f, singleComp.Points[1].Z, 1e-1f, "bar centered at road midpoint Z");
            TestRunner.Assert(MathF.Abs(singleComp.Points[0].X - singleComp.Points[2].X) >= WarRules.MinLinkWingHalfSpanM * 2f - 1f, "bar spans perpendicular X");

            // Scrambled 4-link zig-zag across X = 0..6000 -> must order monotonically without self-crossing
            var zones = new List<Zone>
            {
                new Zone(1, "B1", WarZoneKind.Airbase, 0f, 0f, owner: 1, strength: 0.5f),
                new Zone(2, "B2", WarZoneKind.Town, 4000f, 0f, owner: 1, strength: 0.5f),
                new Zone(3, "P1", WarZoneKind.Town, 2000f, 4000f, owner: 2, strength: 0.5f),
                new Zone(4, "P2", WarZoneKind.Airbase, 6000f, 4000f, owner: 2, strength: 0.5f),
                new Zone(5, "B3", WarZoneKind.Port, 8000f, 0f, owner: 1, strength: 0.5f),
            };
            // Scrambled IDs so naive ID order jumps across the map
            var links = new[]
            {
                new Link(10, 2, 4), // mid (5000, 2000)
                new Link(20, 1, 3), // mid (1000, 2000)
                new Link(30, 5, 4), // mid (7000, 2000)
                new Link(40, 2, 3), // mid (3000, 2000)
            };
            var modelMulti = new WarModel();
            modelMulti.SetGraph(zones, links);
            TestRunner.AssertEqual(1, modelMulti.FrontLines.Count, "all 4 links share component");
            (float X, float Z)[] pts = modelMulti.FrontLines[0].Points;
            TestRunner.Assert(pts.Length > 4, "Chaikin subdivision refines multi-link polyline");
            TestRunner.AssertNear(1000f, pts[0].X, 1f, "starts at westmost anchor X=1000");
            TestRunner.AssertNear(7000f, pts[pts.Length - 1].X, 1f, "ends at eastmost anchor X=7000");
            for (int i = 1; i < pts.Length; i++)
                TestRunner.Assert(pts[i].X >= pts[i - 1].X - 1e-2f, $"smoothed polyline advances monotonically in X at [{i}]");
        });

        TestRunner.Run("Capture hysteresis anti-flicker requires sustained margin above CaptureHoldMargin", () =>
        {
            var model = new WarModel();
            var z1 = new Zone(1, "Target", WarZoneKind.Town, 0f, 0f, owner: 1, strength: 0.5f);
            var z2 = new Zone(2, "Source", WarZoneKind.Airbase, 5000f, 0f, owner: 2, strength: 0.8f);
            model.SetGraph(new[] { z1, z2 }, new[] { new Link(1, 1, 2) });

            // Margin exactly equal to CaptureHoldMargin (0.15) does NOT advance capture
            TestRunner.Assert(!model.StepZoneCapture(1, contenderOwner: 2, contenderStrength: 0.65f, ownerStrength: 0.50f, dtSeconds: 20f),
                "margin <= CaptureHoldMargin never flips");
            TestRunner.AssertEqual((byte)0, z1.CandidateOwner, "no candidate when margin <= threshold");
            TestRunner.AssertNear(0f, z1.CaptureHoldSeconds, 1e-5f, "timer stays 0");

            // Hold above margin for 10.5s (7 * 1.5s) -> still owner 1
            for (int i = 0; i < 7; i++)
            {
                bool flipped = model.StepZoneCapture(1, contenderOwner: 2, contenderStrength: 0.75f, ownerStrength: 0.50f, dtSeconds: 1.5f);
                TestRunner.Assert(!flipped, $"not flipped at step {i + 1}");
            }
            TestRunner.AssertEqual((byte)1, z1.Owner, "still side 1 at 10.5s");
            TestRunner.AssertEqual((byte)2, z1.CandidateOwner, "candidate is side 2");
            TestRunner.AssertNear(10.5f, z1.CaptureHoldSeconds, 1e-4f, "accumulated 10.5s");

            // Transient dip resets timer cleanly
            model.StepZoneCapture(1, contenderOwner: 2, contenderStrength: 0.55f, ownerStrength: 0.50f, dtSeconds: 1.5f);
            TestRunner.AssertEqual((byte)0, z1.CandidateOwner, "transient dip clears candidate");
            TestRunner.AssertNear(0f, z1.CaptureHoldSeconds, 1e-4f, "transient dip resets timer to 0");

            // Resume hold for 10.5s -> must NOT flip (because timer reset!)
            for (int i = 0; i < 7; i++)
                TestRunner.Assert(!model.StepZoneCapture(1, contenderOwner: 2, contenderStrength: 0.80f, ownerStrength: 0.50f, dtSeconds: 1.5f),
                    "must hold full 12s after transient dip");

            // One more 1.5s step reaches 12.0s -> flips to side 2, rebuilds fronts (now both owner 2 -> 0 fronts!)
            TestRunner.Assert(model.StepZoneCapture(1, contenderOwner: 2, contenderStrength: 0.80f, ownerStrength: 0.50f, dtSeconds: 1.5f),
                "flips at 12.0s threshold");
            TestRunner.AssertEqual((byte)2, z1.Owner, "owner flipped to 2");
            TestRunner.AssertEqual((byte)0, z1.CandidateOwner, "candidate cleared on flip");
            TestRunner.AssertEqual(0, model.FrontLines.Count, "front cleared once both zones are side 2");

            // Sub-epsilon metric jitter does not churn Revision
            int revBefore = model.Revision;
            TestRunner.Assert(!model.UpdateZoneMetrics(1, z1.Strength + 0.0005f, z1.Supply), "sub-epsilon metric jitter ignored");
            TestRunner.AssertEqual(revBefore, model.Revision, "Revision unchanged on sub-epsilon jitter");
        });

        TestRunner.Run("Effect stacking, Freeze flag, and gameTime expiry pruning", () =>
        {
            var model = new WarModel();
            model.SetGraph(new[] { new Zone(1, "Z1", WarZoneKind.Factory, 0f, 0f, owner: 1) }, Array.Empty<Link>(), gameTime: 100f);

            model.AddOrUpdateEffect(new Effect(1, "ev:supply", WarEffectTargetKind.Zone, 1, "supply", WarEffectOp.Add, 0.25f, untilGameTime: 150f, label: "+supply"));
            model.AddOrUpdateEffect(new Effect(2, "sup:surge", WarEffectTargetKind.Zone, 1, "supply", WarEffectOp.Multiply, 1.5f, untilGameTime: 200f, label: "x1.5"));
            model.AddOrUpdateEffect(new Effect(3, "ev:ice", WarEffectTargetKind.Zone, 1, "supply", WarEffectOp.Freeze, 0f, untilGameTime: 120f, label: "freeze"));
            model.AddOrUpdateEffect(new Effect(4, "perm", WarEffectTargetKind.Zone, 1, "supply", WarEffectOp.Multiply, 0.8f, untilGameTime: float.PositiveInfinity, label: "perm"));
            model.AddOrUpdateEffect(new Effect(5, "other", WarEffectTargetKind.Zone, 2, "supply", WarEffectOp.Add, 99f, untilGameTime: 500f, label: "other zone"));

            float valAt100 = model.EvaluateStat(WarEffectTargetKind.Zone, 1, "supply", baseValue: 0.75f, out bool frozen100);
            TestRunner.Assert(frozen100, "Freeze effect active at t=100");
            // (0.75 + 0.25) * 1.5 * 0.8 = 1.2
            TestRunner.AssertNear(1.2f, valAt100, 1e-4f, "Add + Multiply stacking evaluates (base + add) * mult");

            int pruned120 = model.TickEffects(120f);
            TestRunner.AssertEqual(1, pruned120, "Freeze effect expired at exact UntilGameTime=120");
            float valAt120 = model.EvaluateStat(WarEffectTargetKind.Zone, 1, "supply", baseValue: 0.75f, out bool frozen120);
            TestRunner.Assert(!frozen120, "Freeze cleared after expiry");
            TestRunner.AssertNear(1.2f, valAt120, 1e-4f, "remaining effects still stack");

            int pruned160 = model.TickEffects(160f);
            TestRunner.AssertEqual(1, pruned160, "Add effect expired at t=160");
            float valAt160 = model.EvaluateStat(WarEffectTargetKind.Zone, 1, "supply", baseValue: 0.75f, out _);
            // 0.75 * 1.5 * 0.8 = 0.9
            TestRunner.AssertNear(0.9f, valAt160, 1e-4f, "permanent + remaining mult still active");
        });

        TestRunner.Run("Snapshot/Delta round-trip and WarState zero-alloc view bindings", () =>
        {
            var server = new WarModel();
            var z1 = new Zone(1, "Alpha", WarZoneKind.Airbase, 0f, 0f, owner: 1, strength: 0.6f, supply: 0.9f);
            var z2 = new Zone(2, "Bravo", WarZoneKind.Port, 4000f, 3000f, owner: 2, strength: 0.4f, supply: 0.7f);
            var l1 = new Link(1, 1, 2, new[] { (0f, 0f), (2000f, 3000f), (4000f, 3000f) }, supplyFlow: 0.8f, isSeaOrAirFallback: true);
            server.SetGraph(new[] { z1, z2 }, new[] { l1 }, gameTime: 42f);
            server.SetPool(1, new Pool(1200f, 60f, 300f));
            server.UpsertRegiment(new Regiment(7, side: 1, frontId: server.Fronts[0].Id, role: WarRegimentRole.Strike, readiness: 0.9f, zoneId: 1, targetFrontId: server.Fronts[0].Id, etaSeconds: 35f, unitIds: new[] { 11, 12 }));
            server.UpsertOffensive(new Offensive(3, side: 1, frontId: server.Fronts[0].Id, pathZoneIds: new[] { 1, 2 }, phase: WarOffensivePhase.Attack, progress: 0.35f, buildUpRemainingS: 0f, isAirAssault: true));
            server.AddOrUpdateEffect(new Effect(5, "sup:jam", WarEffectTargetKind.Front, server.Fronts[0].Id, "readiness", WarEffectOp.Multiply, 0.85f, untilGameTime: 180f, label: "ECM"));

            WarModelSnapshot snap = server.ExportSnapshot();

            var client = new WarModel();
            client.ApplySnapshot(snap);

            TestRunner.AssertEqual(server.Revision, client.Revision, "snapshot preserves Revision");
            TestRunner.AssertNear(server.GameTime, client.GameTime, 1e-4f, "snapshot preserves GameTime");
            TestRunner.AssertEqual(server.Zones.Count, client.Zones.Count, "snapshot zone count");
            TestRunner.AssertEqual(server.Links.Count, client.Links.Count, "snapshot link count");
            TestRunner.AssertEqual(3, client.Links[0].RoadPath.Length, "snapshot preserves curved RoadPath");
            TestRunner.Assert(client.Links[0].IsSeaOrAirFallback, "snapshot preserves IsSeaOrAirFallback");
            TestRunner.AssertEqual(server.Fronts.Count, client.Fronts.Count, "snapshot front count");
            TestRunner.AssertEqual(server.FrontLines.Count, client.FrontLines.Count, "snapshot frontline count");
            TestRunner.AssertEqual(1, client.Regiments.Count, "snapshot regiment count");
            TestRunner.AssertEqual(1, client.Offensives.Count, "snapshot offensive count");
            TestRunner.Assert(client.TryGetPool(1, out Pool cPool) && MathF.Abs(cPool.Balance - 1200f) < 1e-2f, "snapshot pool balance");
            TestRunner.AssertEqual(1, client.Effects.Count, "snapshot effect count");

            // Bind WarState to client model
            WarState.Bind(
                () => client.HasGraph,
                () => client.Revision,
                () => client.GameTime,
                client.ToSnapshotView,
                client.TryGetZoneView,
                client.TryGetPoolView,
                client.Reset);

            WarSnapshotView v1 = WarState.Snapshot;
            WarSnapshotView v2 = WarState.Snapshot;
            TestRunner.Assert(ReferenceEquals(v1.Zones, v2.Zones), "cached WarSnapshotView reuses list references across reads");
            TestRunner.Assert(WarState.TryGetZone(2, out WarZoneView z2View) && z2View.Kind == WarZoneKind.Port, "WarState.TryGetZone works");
            TestRunner.Assert(WarState.TryGetPool(1, out WarPoolView poolView) && MathF.Abs(poolView.IncomePerMin - 60f) < 1e-2f, "WarState.TryGetPool works");

            // Mismatched BaseRevision delta rejected
            var badDelta = new WarModelDelta { BaseRevision = server.Revision + 99, NewRevision = server.Revision + 100 };
            TestRunner.Assert(!client.ApplyDelta(badDelta), "mismatched BaseRevision delta rejected");

            // Valid delta flips zone 2 owner to 1 -> client automatically clears FrontLines & updates WarState
            var goodDelta = new WarModelDelta
            {
                BaseRevision = client.Revision,
                NewRevision = client.Revision + 1,
                GameTime = 55f,
                ZoneDeltas = new[]
                {
                    new WarZoneDelta { ZoneId = 2, Owner = 1, Strength = 0.7f, Supply = 0.8f, CaptureHoldSeconds = 0f, CandidateOwner = 0 },
                },
                LinkDeltas = new[]
                {
                    new WarLinkDelta { LinkId = 1, SupplyFlow = 1f },
                },
                Pools = new[]
                {
                    new WarPoolSnapshot { Side = 1, Balance = 1350f, IncomePerMin = 65f, SpentTotal = 300f },
                },
            };
            TestRunner.Assert(client.ApplyDelta(goodDelta), "valid delta applies cleanly");
            TestRunner.AssertEqual(0, WarState.Snapshot.FrontLines.Count, "delta owner flip rebuilds FrontLines to 0");
            TestRunner.Assert(WarState.TryGetPool(1, out WarPoolView updatedPool) && MathF.Abs(updatedPool.Balance - 1350f) < 1e-2f, "delta updates pool");

            WarState.ResetForScene();
            TestRunner.Assert(!WarState.Available, "ResetForScene clears graph so Available becomes false");
            WarState.ClearBindings();
            TestRunner.AssertEqual(0, WarState.Revision, "ClearBindings resets WarState");
        });

        TestRunner.EndSuite();
    }
}
