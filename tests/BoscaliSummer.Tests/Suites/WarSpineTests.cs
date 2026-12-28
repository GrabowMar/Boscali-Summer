using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Theater.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class WarSpineTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("10. War Spine Domain & Core State");

        TestRunner.Run("Graph building populates Zone.LinkIds, computes curved LengthM and finds what each side fights for", () =>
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

            TestRunner.AssertEqual(4, model.Objectives.Count, "only the two towns on the contested road are fought over");
            TestRunner.AssertEqual("Hold,Seize", model.FindObjective(1, 20)?.Task + "," + model.FindObjective(1, 30)?.Task, "side 1");
            TestRunner.AssertEqual("Seize,Hold", model.FindObjective(2, 20)?.Task + "," + model.FindObjective(2, 30)?.Task, "side 2");

            var off = new Offensive(1, side: 1, pathZoneIds: new[] { 30, 99, 10, 100 });
            TestRunner.AssertEqual(3, off.PathZoneIds.Length, "offensive path clamped to max 3 zones");
            model.UpsertOffensive(off);
            TestRunner.AssertEqual(1, model.Offensives.Count, "offensive stored");
        });

        TestRunner.Run("Sampling a curved RoadPath by its length", () =>
        {
            // L-shaped road: (0,0) -> (1000,0) -> (1000,1000), total length = 2000m
            var curved = new[] { (0f, 0f), (1000f, 0f), (1000f, 1000f) };
            (float x25, float z25) = RoadGeometry.SampleRoadPath(curved, 0f, 0f, 1000f, 1000f, 0.25f, out float tx25, out float tz25);
            TestRunner.AssertNear(500f, x25, 1e-2f, "ratio 0.25 sits halfway on first leg X");
            TestRunner.AssertNear(0f, z25, 1e-2f, "ratio 0.25 sits on first leg Z");
            TestRunner.AssertNear(1f, tx25, 1e-4f, "first leg tangent X = 1");
            TestRunner.AssertNear(0f, tz25, 1e-4f, "first leg tangent Z = 0");

            (float x75, float z75) = RoadGeometry.SampleRoadPath(curved, 0f, 0f, 1000f, 1000f, 0.75f, out float tx75, out float tz75);
            TestRunner.AssertNear(1000f, x75, 1e-2f, "ratio 0.75 sits on second leg X");
            TestRunner.AssertNear(500f, z75, 1e-2f, "ratio 0.75 sits halfway on second leg Z");
            TestRunner.AssertNear(0f, tx75, 1e-4f, "second leg tangent X = 0");
            TestRunner.AssertNear(1f, tz75, 1e-4f, "second leg tangent Z = 1");

            // Degenerate path stays finite
            (float xd, float zd) = RoadGeometry.SampleRoadPath(null, 50f, 50f, 50f, 50f, 0.5f, out float txd, out float tzd);
            TestRunner.Assert(float.IsFinite(xd) && float.IsFinite(zd) && float.IsFinite(txd) && float.IsFinite(tzd), "degenerate road stays finite");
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

            // One more 1.5s step reaches 12.0s -> flips to side 2
            TestRunner.Assert(model.StepZoneCapture(1, contenderOwner: 2, contenderStrength: 0.80f, ownerStrength: 0.50f, dtSeconds: 1.5f),
                "flips at 12.0s threshold");
            TestRunner.AssertEqual((byte)2, z1.Owner, "owner flipped to 2");
            TestRunner.AssertEqual((byte)0, z1.CandidateOwner, "candidate cleared on flip");
            TestRunner.AssertEqual(0, model.Objectives.Count, "nothing is fought over once both zones are side 2");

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
            var z3 = new Zone(3, "Cape", WarZoneKind.Port, 0f, 9000f, owner: 1);
            var l1 = new Link(1, 1, 2, new[] { (0f, 0f), (2000f, 3000f), (4000f, 3000f) }, supplyFlow: 0.8f);
            var l2 = new Link(2, 2, 3, isSeaOrAirFallback: true);
            server.SetGraph(new[] { z1, z2, z3 }, new[] { l1, l2 }, gameTime: 42f);
            server.SetPool(1, new Pool(1200f, 60f, 300f));
            WarObjective order = server.FindObjective(1, 2);
            order.Directive = new WarDirective { Intent = WarIntent.Secure, Priority = WarPriority.Main };
            order.PlanSentence = "ATTACKING";
            server.UpsertGroup(new BattleGroup(7, side: 1, "1st Armor", WarGroupTemplate.Armor, targetZoneId: 1, readiness: 0.9f, aliveCount: 2, maxCount: 11, unitIds: new[] { 11, 12 }));
            server.UpsertOffensive(new Offensive(3, side: 1, pathZoneIds: new[] { 2 }, phase: WarOffensivePhase.Attack, progress: 0.35f, buildUpRemainingS: 0f, isAirAssault: true));
            server.AddOrUpdateEffect(new Effect(5, "sup:jam", WarEffectTargetKind.Objective, order.Key, "readiness", WarEffectOp.Multiply, 0.85f, untilGameTime: 180f, label: "ECM"));

            WarModelSnapshot snap = server.ExportSnapshot();

            var client = new WarModel();
            client.ApplySnapshot(snap);

            TestRunner.AssertEqual(server.Revision, client.Revision, "snapshot preserves Revision");
            TestRunner.AssertNear(server.GameTime, client.GameTime, 1e-4f, "snapshot preserves GameTime");
            TestRunner.AssertEqual(server.Zones.Count, client.Zones.Count, "snapshot zone count");
            TestRunner.AssertEqual(server.Links.Count, client.Links.Count, "snapshot link count");
            TestRunner.AssertEqual(3, client.Links[0].RoadPath.Length, "snapshot preserves curved RoadPath");
            TestRunner.Assert(!client.Links[0].IsSeaOrAirFallback && client.Links[1].IsSeaOrAirFallback, "snapshot preserves IsSeaOrAirFallback");
            TestRunner.AssertEqual("4,4", server.Objectives.Count + "," + client.Objectives.Count, "snapshot objective count");
            TestRunner.AssertEqual("Seize,Secure,Main,ATTACKING", client.FindObjective(1, 2) is { } seize
                ? $"{seize.Task},{seize.Directive.Intent},{seize.Directive.Priority},{seize.PlanSentence}" : null, "the order and what comes of it");
            TestRunner.AssertEqual(1, client.Groups.Count, "snapshot group count");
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

            // Valid delta flips zone 2 owner to 1 and brings the objectives that are left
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
                GroupDeltas = new[]
                {
                    new WarGroupDelta { GroupId = 7, X = 900f, Z = 120f, Readiness = 0.92f, AliveCount = 2, Activity = WarGroupActivity.March, DestX = 4000f, DestZ = 3000f },
                },
                ObjectivesChanged = true,
                OffensiveDeltas = new[]
                {
                    new WarOffensiveDelta { OffensiveId = 3, Phase = WarOffensivePhase.Cooldown, Progress = 0.65f, BuildUpRemainingS = 5f },
                },
            };
            TestRunner.Assert(client.ApplyDelta(goodDelta), "valid delta applies cleanly");
            TestRunner.AssertEqual(0, WarState.Snapshot.Objectives.Count, "the host says what is still fought over");
            TestRunner.Assert(WarState.TryGetPool(1, out WarPoolView updatedPool) && MathF.Abs(updatedPool.Balance - 1350f) < 1e-2f, "delta updates pool");
            TestRunner.Assert(client.Groups.Count == 1 && client.Groups[0].Readiness == 0.92f && client.Groups[0].X == 900f && client.Groups[0].Activity == WarGroupActivity.March, "delta moves the group");
            TestRunner.Assert(client.Offensives.Count == 1 && client.Offensives[0].Phase == WarOffensivePhase.Cooldown && MathF.Abs(client.Offensives[0].Progress - 0.65f) < 1e-3f && MathF.Abs(client.Offensives[0].BuildUpRemainingS - 5f) < 1e-3f, "delta updates offensive phase/progress");

            WarState.ResetForScene();
            TestRunner.Assert(!WarState.Available, "ResetForScene clears graph so Available becomes false");
            WarState.ClearBindings();
            TestRunner.AssertEqual(0, WarState.Revision, "ClearBindings resets WarState");
        });

        TestRunner.Run("Readiness comes back faster or not at all with the effects on a group's side, town and itself", () =>
        {
            WarModel model = OneRoad(townStrength: 0.9f);
            model.SetPool(1, new Pool(0f, 0f, 0f));
            BattleGroup guard = Guard(model, 1, town: 1, road: 1);
            guard.Readiness = 0.40f;
            var ai = new WarGeneralAi();

            model.AddOrUpdateEffect(new Effect(10, "sup:surge", WarEffectTargetKind.Side, 1, "readiness", WarEffectOp.Multiply, 2f, untilGameTime: 50f));
            ai.Tick(model, 2f);
            TestRunner.AssertNear(0.40f + WarGeneralAi.IdleReadinessPerSec * 2f * 2f, guard.Readiness, 1e-3f, "twice as fast");
            model.AddOrUpdateEffect(new Effect(11, "sup:jam", WarEffectTargetKind.Objective, WarObjectiveKey.Of(1, 1), "readiness", WarEffectOp.Multiply, 0.25f, untilGameTime: 50f));
            float before = guard.Readiness;
            ai.Tick(model, 2f);
            TestRunner.AssertNear(before + WarGeneralAi.IdleReadinessPerSec * 2f * 0.5f, guard.Readiness, 1e-3f, "half as fast at a jammed town");
            model.AddOrUpdateEffect(new Effect(12, "ev:freeze", WarEffectTargetKind.Group, guard.Id, "readiness", WarEffectOp.Freeze, 0f, untilGameTime: 50f));
            before = guard.Readiness;
            ai.Tick(model, 2f);
            TestRunner.AssertNear(before, guard.Readiness, 1e-5f, "not at all while frozen");
        });

        TestRunner.Run("Read-only war (living-war off): pools still earn, nobody plans, the seat stays closed", () =>
        {
            WarModel Build()
            {
                WarModel m = OneRoad(townStrength: 0.2f);
                Guard(m, 1, town: 1, road: 1);
                return m;
            }

            WarModel living = Build();
            new WarGeneralAi().Tick(living, 1f);
            TestRunner.AssertEqual(1, AttacksOf(living, 1), "control: the living war plans an offensive here");

            WarModel model = Build();
            var ai = new WarGeneralAi();
            ai.Tick(model, 1f, living: false);
            TestRunner.Assert(model.TryGetPool(1, out Pool first), "pool exists");
            float start = first.Balance;
            for (int s = 0; s < 40; s++)
                ai.Tick(model, 1.5f, living: false);
            TestRunner.AssertEqual(0, model.Offensives.Count, "no offensive planned");
            TestRunner.Assert(model.TryGetPool(1, out Pool after) && after.Balance > start, "the OPS pool keeps earning");

            var cmd = new WarCommandController { SeatsClosed = true };
            TestRunner.Assert(!cmd.TakeSeat(1, 1001UL, "PlayerOne", ai).Accepted, "the seat cannot be taken");
            TestRunner.Assert(!cmd.AppointSeat(1, 1001UL, "PlayerOne", true, ai).Accepted, "the host cannot appoint it");
            TestRunner.Assert(cmd.AppointSeat(1, 0UL, string.Empty, true, ai).Accepted, "returning it to the AI still works");
            TestRunner.Assert(!cmd.GetOrCreateSeat(1).HasPlayerSeat, "the seat stays with the AI");
        });

        TestRunner.Run("WarOrders seat control, MP authority, preview and answer through WarState & WarGeneralAi honoring", () =>
        {
            var model = new WarModel();
            model.SetGraph(
                new[]
                {
                    new Zone(1, "North B", WarZoneKind.Airbase, 0f, 10000f, owner: 1, strength: 0.7f),
                    new Zone(2, "North P", WarZoneKind.Town, 5000f, 10000f, owner: 2, strength: 0.4f),
                    new Zone(3, "Deep P", WarZoneKind.Factory, 10000f, 10000f, owner: 2, strength: 0.5f),
                    new Zone(4, "South B", WarZoneKind.Airbase, 0f, 0f, owner: 1, strength: 0.7f),
                    new Zone(5, "South P", WarZoneKind.Town, 5000f, 0f, owner: 2, strength: 0.5f),
                },
                new[]
                {
                    new Link(1, 1, 2),
                    new Link(2, 2, 3),
                    new Link(3, 4, 5),
                },
                gameTime: 10f);

            var ai = new WarGeneralAi { BuildUpDurationS = 20f };
            Guard(model, 101, town: 1, road: 1, z: 10000f);
            Guard(model, 104, town: 4, road: 3);

            var cmd = new WarCommandController();
            WarState.Bind(
                () => model.HasGraph,
                () => model.Revision,
                () => model.GameTime,
                model.ToSnapshotView,
                model.TryGetZoneView,
                model.TryGetPoolView,
                () => { model.Reset(); ai.Reset(); cmd.Reset(); });

            WarState.BindSeatAndOrders(
                () => (byte)1,
                side => cmd.GetSeatView(side, localPlayerId: 1001UL, isHost: true),
                () => cmd.TakeSeat(1, 1001UL, "PlayerOne", ai),
                () => cmd.ReleaseSeat(1, 1001UL, true, ai),
                targetId => cmd.AppointSeat(1, targetId, $"P{targetId}", true, ai),
                order => WarOrders.PreviewOrder(model, ai, order),
                order => cmd.ExecuteOrder(model, ai, 1001UL, isSingleplayer: false, order));

            WarSeatView initialSeat = WarState.GetSeat(1);
            TestRunner.AssertEqual(WarSeatMode.AiControlled, initialSeat.Mode, "default seat is AI controlled");
            TestRunner.Assert(initialSeat.LocalCanTake, "local player can take seat");

            // Unseated order rejected cleanly
            WarOrderResult unseatedRes = WarState.SubmitOrder(new WarOrder
            {
                Side = 1, ZoneId = 1, Directive = new WarDirective { Intent = WarIntent.Hold },
            });
            TestRunner.Assert(!unseatedRes.Accepted && unseatedRes.CausalSentence.Contains("command", StringComparison.OrdinalIgnoreCase),
                "unseated order requires taking command");

            // Non-host AppointSeat rejected, host AppointSeat works, playerTake works
            WarOrderResult nonHostAppoint = cmd.AppointSeat(1, 2002UL, "PlayerTwo", isHost: false, ai);
            TestRunner.Assert(!nonHostAppoint.Accepted, "non-host cannot appoint seat");

            TestRunner.Assert(WarState.TakeSeat().Accepted, "TakeSeat succeeds");
            TestRunner.AssertEqual(WarSeatMode.PlayerSeated, WarState.GetSeat(1).Mode, "seat now PlayerSeated");
            TestRunner.Assert(!cmd.TakeSeat(1, 2002UL, "PlayerTwo", ai).Accepted, "second player cannot steal occupied seat");

            // Tempo: preview and order (Rush -> 12s buildup)
            var rush = new WarOrder { Side = 1, Verb = WarVerbKind.Aggressiveness, ZoneId = 3, Aggressiveness = WarAggressiveness.Rush };
            WarOrderPreview rushPrev = WarState.PreviewOrder(rush);
            TestRunner.Assert(rushPrev.Valid && rushPrev.SummaryLine.Contains("Rush", StringComparison.Ordinal), "tempo preview names it");
            TestRunner.AssertNear(12f, rushPrev.EtaSeconds, 1e-2f, "Rush buildup is 12s");
            TestRunner.Assert(WarState.SubmitOrder(rush).Accepted && model.FindObjective(1, 3).Aggressiveness == WarAggressiveness.Rush, "tempo applied");

            // An attack on a town behind the first one: preview, order, the preview is gone
            var attack = new WarOrder
            {
                Side = 1, ZoneId = 3, Directive = new WarDirective { Intent = WarIntent.Secure }, Aggressiveness = WarAggressiveness.Rush,
            };
            WarOrderPreview attackPrev = WarState.PreviewOrder(attack);
            TestRunner.Assert(attackPrev.Valid, "2-hop attack preview valid");
            TestRunner.AssertEqual("2,3", string.Join(",", attackPrev.PathZoneIds), "by way of North P to Deep P");
            int prevRev0 = WarState.PreviewRevision;
            WarState.SetActivePreview(attackPrev);
            TestRunner.Assert(WarState.ActivePreview.Valid && WarState.PreviewRevision == prevRev0 + 1, "SetActivePreview updates ActivePreview");
            TestRunner.Assert(WarState.SubmitOrder(attack).Accepted && !WarState.ActivePreview.Valid, "SubmitOrder clears ActivePreview");
            TestRunner.Assert(WarState.LastCausalSentence.Contains("Deep P", StringComparison.Ordinal), "causal feedback recorded");
            TestRunner.AssertEqual(1, model.Offensives.Count, "player offensive created");
            int playerOffId = model.Offensives[0].Id;

            var withdraw = new WarOrder { Side = 1, ZoneId = 4, Directive = new WarDirective { Intent = WarIntent.Withdraw } };
            TestRunner.Assert(WarState.SubmitOrder(withdraw).Accepted, "South B is given up");
            ai.Tick(model, 2f);
            TestRunner.AssertEqual(playerOffId, model.Offensives[0].Id, "the staff goes on with the player's attack");
            TestRunner.AssertEqual(WarIntent.Withdraw, model.FindObjective(1, 4).Directive.Intent, "and leaves the order alone");

            // Release seat: the player's attack goes on, every other order goes back to the staff on the next tick
            TestRunner.Assert(WarState.ReleaseSeat().Accepted, "ReleaseSeat succeeds");
            TestRunner.AssertEqual(WarSeatMode.AiControlled, WarState.GetSeat(1).Mode, "seat returned to AI");
            ai.Tick(model, 2f);
            TestRunner.AssertEqual("1," + playerOffId, AttacksOf(model, 1) + "," + model.Offensives[0].Id, "the attack goes on");
            TestRunner.AssertEqual(WarIntent.Auto, model.FindObjective(1, 4).Directive.Intent, "the staff ends the retreat the player had ordered");

            // Host AppointSeat in MP
            TestRunner.Assert(WarState.AppointSeat(3003UL).Accepted && WarState.GetSeat(1).HolderPlayerId == 3003UL, "host AppointSeat assigns seat");
            TestRunner.Assert(WarState.AppointSeat(0UL).Accepted && !WarState.GetSeat(1).HasPlayerSeat, "AppointSeat(0) clears seat");

            WarState.ResetForScene();
            TestRunner.AssertEqual(string.Empty, WarState.LastCausalSentence, "ResetForScene clears LastCausalSentence");
            WarState.ClearBindings();
        });

        TestRunner.Run("WarSupplyLogic: factory capture cuts supply & cut-off zone drains strength rapidly", () =>
        {
            var model = new WarModel();
            var zFactory = new Zone(1, "B-Factory", WarZoneKind.Factory, 0f, 0f, owner: 1, strength: 0.8f, supply: 1f);
            var zTown = new Zone(2, "B-Town", WarZoneKind.Town, 4000f, 0f, owner: 1, strength: 0.8f, supply: 1f);
            var zPocket = new Zone(3, "B-Pocket", WarZoneKind.Town, 8000f, 0f, owner: 1, strength: 0.8f, supply: 1f);
            var zEnemy = new Zone(4, "P-Base", WarZoneKind.Airbase, 12000f, 0f, owner: 2, strength: 0.8f, supply: 1f);

            model.SetGraph(
                new[] { zFactory, zTown, zPocket, zEnemy },
                new[]
                {
                    new Link(1, 1, 2),
                    new Link(2, 2, 3),
                    new Link(3, 3, 4),
                });

            WarSupplyLogic.TickSupplyAndPools(model, 1f);
            TestRunner.Assert(zPocket.Supply > 0.7f, "pocket zone supplied when connected to Factory");

            // Enemy captures B-Town (link bridge), cutting off B-Pocket while B-Factory stays owned by side 1
            model.SetZoneOwner(2, 2);
            WarSupplyLogic.TickSupplyAndPools(model, 1f);
            TestRunner.Assert(zPocket.Supply <= WarSupplyLogic.CutOffSupplyThreshold, "cut-off pocket supply drops to <= CutOffSupplyThreshold");

            float strBefore = zPocket.Strength;
            for (int i = 0; i < 10; i++)
                WarSupplyLogic.TickSupplyAndPools(model, 1.5f);
            TestRunner.Assert(zPocket.Strength < strBefore - 0.30f, "cut-off pocket drains strength rapidly");

            // Also verify losing sole Factory leaves non-airbase Town cut off
            model.SetZoneOwner(1, 2);
            WarSupplyLogic.TickSupplyAndPools(model, 1f);
            TestRunner.Assert(zPocket.Supply <= WarSupplyLogic.CutOffSupplyThreshold, "zero factories & zero airbases leaves town cut off");
        });

        TestRunner.Run("WarSupplyLogic: a cut-off Factory does not stop the airbase supplying its own ground", () =>
        {
            var model = new WarModel();
            var zBase = new Zone(1, "Base", WarZoneKind.Airbase, 0f, 0f, owner: 1, strength: 0.8f);
            var zTown = new Zone(2, "Town", WarZoneKind.Town, 4000f, 0f, owner: 1, strength: 0.8f);
            var zEnemy = new Zone(3, "Enemy Town", WarZoneKind.Town, 8000f, 0f, owner: 2, strength: 0.5f);
            var zEnclave = new Zone(4, "Enclave Works", WarZoneKind.Factory, 12000f, 0f, owner: 1, strength: 0.8f);
            model.SetGraph(new[] { zBase, zTown, zEnemy, zEnclave },
                new[] { new Link(1, 1, 2), new Link(2, 2, 3), new Link(3, 3, 4) });

            WarSupplyLogic.TickSupplyAndPools(model, 1f);

            TestRunner.Assert(zTown.Supply > 0.7f, "town next to the airbase stays supplied");
            TestRunner.Assert(zEnclave.Supply > 0.7f, "the cut-off Factory still supplies itself");
        });

        TestRunner.Run("WarSupplyLogic: convoy interdiction on feeding link stalls offensive buildup", () =>
        {
            var model = new WarModel();
            var zFac = new Zone(1, "Rear Factory", WarZoneKind.Factory, 0f, 0f, owner: 1, strength: 0.9f);
            var zHq = new Zone(2, "Front Town", WarZoneKind.Town, 4000f, 0f, owner: 1, strength: 0.8f);
            var zTarget = new Zone(3, "Enemy Depot", WarZoneKind.Town, 8000f, 0f, owner: 2, strength: 0.4f);

            model.SetGraph(
                new[] { zFac, zHq, zTarget },
                new[]
                {
                    new Link(1, 1, 2, supplyFlow: 1f),
                    new Link(2, 2, 3, supplyFlow: 1f),
                });

            var ai = new WarGeneralAi { BuildUpDurationS = 20f };
            Guard(model, 1, town: 2, road: 2, x: 4000f);

            ai.Tick(model, 1f);
            TestRunner.AssertEqual(1, AttacksOf(model, 1), "side-1 offensive started in BuildUp");
            Offensive off = model.Offensives[0];
            float remBeforeCut = off.BuildUpRemainingS;

            // Interdict feeding rear link 1 via SupplyFlow drop + timed supply Effect
            model.UpdateLinkSupplyFlow(1, 0.25f);
            model.AddOrUpdateEffect(new Effect(50, "convoy:cut", WarEffectTargetKind.Link, 1, "supply", WarEffectOp.Multiply, 0.25f, untilGameTime: 40f));

            ai.Tick(model, 5f);
            TestRunner.Assert(zHq.Supply < WarSupplyLogic.StallSupplyThreshold, "interdicted feeding link drops HQ supply below stall threshold");
            TestRunner.AssertNear(remBeforeCut, off.BuildUpRemainingS, 1e-4f, "stalled offensive BuildUpRemainingS does not advance");
            TestRunner.AssertEqual("WAITING: LOW SUPPLY", model.FindObjective(1, 3).PlanSentence, "the town says what its attack waits for");

            // Restore convoy flow after Effect expires
            model.UpdateLinkSupplyFlow(1, 1f);
            ai.Tick(model, 40f); // gameTime becomes 46 -> Effect at 40 expires
            TestRunner.Assert(off.BuildUpRemainingS < remBeforeCut || off.Phase == WarOffensivePhase.Attack,
                "offensive resumes once feeding link supply recovers");
        });

        TestRunner.Run("WarSupplyLogic: Pool balance gates offensive launch vs replacement spend & pool_income Effect", () =>
        {
            var model = new WarModel();
            var zFac = new Zone(1, "B-Factory", WarZoneKind.Factory, 0f, 0f, owner: 1, strength: 0.8f);
            var zEnemy = new Zone(2, "P-Town", WarZoneKind.Town, 5000f, 0f, owner: 2, strength: 0.4f);
            model.SetGraph(new[] { zFac, zEnemy }, new[] { new Link(1, 1, 2) });

            // Seed low Pool below OffensiveLaunchCost (40), above ReplacementCost (15)
            model.SetPool(1, new Pool(balance: 20f, incomePerMin: 15f, spentTotal: 0f));
            var ai = new WarGeneralAi { BuildUpDurationS = 10f };
            BattleGroup guard = Guard(model, 1, town: 1, road: 1);
            guard.Readiness = 0.20f; // depleted -> triggers replacement spend (15f)

            ai.Tick(model, 1f);
            TestRunner.AssertEqual(0, AttacksOf(model, 1), "insufficient Pool blocks side-1 offensive launch");
            TestRunner.Assert(guard.Readiness > 0.40f, "replacement spent Pool to boost the depleted group");
            TestRunner.Assert(model.TryGetPool(1, out Pool pAfterReplace) && pAfterReplace.SpentTotal >= WarSupplyLogic.ReplacementCost - 0.1f,
                "Pool.SpentTotal records replacement spend");

            // Boost pool_income via Effect and advance time so Pool earns enough to launch offensive
            model.AddOrUpdateEffect(new Effect(70, "pol:bonds", WarEffectTargetKind.Side, 1, "pool_income", WarEffectOp.Multiply, 4f, untilGameTime: 200f));
            for (int i = 0; i < 12; i++)
                ai.Tick(model, 5f);
            TestRunner.Assert(AttacksOf(model, 1) >= 1, "side-1 offensive launches once Pool income replenishes balance >= OffensiveLaunchCost");
            TestRunner.Assert(model.TryGetPool(1, out Pool pAfterLaunch) && pAfterLaunch.SpentTotal >= WarSupplyLogic.ReplacementCost + WarSupplyLogic.OffensiveLaunchCost - 0.1f,
                "Pool.SpentTotal records both replacement and offensive launch cost");
        });

        TestRunner.Run("WarState M5 OPS bindings: RemoveEffectsBySource, AI OPS hook & Pool spend", () =>
        {
            var model = new WarModel();
            model.SetGraph(
                new[]
                {
                    new Zone(1, "Boscali Main", WarZoneKind.Airbase, 0f, 0f, owner: 1, strength: 0.8f),
                    new Zone(2, "Primeva Radar", WarZoneKind.Town, 5000f, 0f, owner: 2, strength: 0.4f),
                },
                new[] { new Link(1, 1, 2) },
                gameTime: 5f);

            var ai = new WarGeneralAi { BuildUpDurationS = 10f };
            Guard(model, 1, town: 1, road: 1);

            int nextEffectId = 100;
            WarState.Bind(
                () => model.HasGraph,
                () => model.Revision,
                () => model.GameTime,
                model.ToSnapshotView,
                model.TryGetZoneView,
                model.TryGetPoolView,
                () => { model.Reset(); ai.Reset(); });

            WarState.BindWarOpsHost(
                (side, cost) => WarSupplyLogic.TrySpendPool(model, side, cost),
                spec =>
                {
                    int eid = spec.Id > 0 ? spec.Id : nextEffectId++;
                    model.AddOrUpdateEffect(new Effect(eid, spec.SourceId, spec.TargetKind, spec.TargetId, spec.Stat, spec.Op, spec.Factor, spec.UntilGameTime, spec.Label));
                },
                sourceId => model.RemoveEffectsBySource(sourceId),
                (side, zoneId, label, x, z) => { });

            int aiCalls = 0;
            WarState.RegisterAiOpsPlanner((side, targetZoneId) =>
            {
                if (side != 1) return;
                if (WarState.TrySpendPool(side, 25f))
                {
                    aiCalls++;
                    WarState.AddOrUpdateEffect(new WarEffectSpec
                    {
                        SourceId = "ops:ew-truck-1",
                        TargetKind = WarEffectTargetKind.Zone,
                        TargetId = targetZoneId,
                        Stat = "air_defense",
                        Op = WarEffectOp.Multiply,
                        Factor = 0.4f,
                        UntilGameTime = model.GameTime + 60f,
                        Label = "Jam radar",
                    });
                }
            });

            for (int s = 0; s < 8; s++) ai.Tick(model, 1f); // it asks once half of the attackers are in place
            TestRunner.AssertEqual(1, aiCalls, "AI general invoked OPS hook and spent Pool during BuildUp");
            TestRunner.Assert(model.TryGetPool(1, out Pool pAfterOps) && pAfterOps.SpentTotal >= WarSupplyLogic.OffensiveLaunchCost + 25f - 0.1f,
                "Pool.SpentTotal includes AI OPS cost");
            TestRunner.AssertNear(0.4f, model.EvaluateStat(WarEffectTargetKind.Zone, 2, "air_defense", 1f, out _), 1e-4f,
                "air_defense jam Effect active on target zone");

            // Destroy EW truck -> RemoveEffectsBySource clears jam effect immediately
            int revBefore = model.Revision;
            int removed = WarState.RemoveEffectsBySource("ops:ew-truck-1");
            TestRunner.AssertEqual(1, removed, "RemoveEffectsBySource removed jam effect");
            TestRunner.Assert(model.Revision > revBefore, "RemoveEffectsBySource bumps Revision");
            TestRunner.AssertNear(1f, model.EvaluateStat(WarEffectTargetKind.Zone, 2, "air_defense", 1f, out _), 1e-4f,
                "air_defense restored to baseline after EW truck destroyed");

            // BindOps CallOpsAction causal feedback & unbind
            WarState.BindOps(
                () => Array.Empty<WarOpsSiteView>(),
                () => 1,
                (s, z, l, u, x, zz) => Array.Empty<WarOpsActionChoice>(),
                (s, act, z, l, u, x, zz) => new WarOpsResult(true, "EW truck jamming Primeva Radar"));
            WarOpsResult res = WarState.CallOpsAction(1, WarOpsActionId.JamRadar, 2, 0, 0, 5000f, 0f);
            TestRunner.Assert(res.Accepted && WarState.LastCausalSentence.Contains("Jamming", StringComparison.OrdinalIgnoreCase),
                "CallOpsAction records causal feedback");

            WarState.ClearBindings();
            TestRunner.AssertEqual(0, WarState.OpsSites.Count, "ClearBindings resets OpsSites");
        });

        TestRunner.Run("UnifiedLayer_Morale_Doctrines_And_ShadowWarOpsDiscount", () =>
        {
            var model = new WarModel();
            model.SetGraph(
                new[]
                {
                    new Zone(1, "Alpha", WarZoneKind.Airbase, 0f, 0f, owner: 1, strength: 0.9f),
                    new Zone(2, "Bravo", WarZoneKind.Town, 4000f, 0f, owner: 2, strength: 0.5f),
                    new Zone(3, "Charlie", WarZoneKind.Town, 8000f, 0f, owner: 2, strength: 0.5f),
                },
                new[] { new Link(1, 1, 2), new Link(2, 1, 3) },
                gameTime: 10f);

            WarTheaterRules.AdjustMorale(model, 1, 30f); // 50 + 30 = 80
            WarTheaterRules.SyncMoraleEffect(model, 1, model.GetMorale(1));
            TestRunner.AssertNear(80f, model.GetMorale(1), 1e-3f, "Morale updated to 80");
            TestRunner.Assert(model.EvaluateStat(WarEffectTargetKind.Side, 1, "readiness", 1f, out _) > 1.10f,
                "High morale boosts side readiness Effect");
            TestRunner.Assert(WarTheaterRules.ContractMultiplier(80f) > 1.0f, "Contract multiplier scales above 1 at high morale");

            // ShadowWar reduces OPS pool cost by 30%
            model.SetPool(1, new Pool(200f, 10f, 0f));
            WarOrderResult res = WarTheaterRules.SetDoctrine(model, 1, WarDoctrine.ShadowWar);
            TestRunner.Assert(res.Accepted, "SetDoctrine ShadowWar succeeds");
            TestRunner.AssertNear(0.70f, WarTheaterRules.GetOpsCostFactor(model, 1), 1e-4f, "ShadowWar gives 0.70x OPS cost");
            float before = model.TryGetPool(1, out Pool p0) ? p0.Balance : 0f;
            TestRunner.Assert(WarSupplyLogic.TrySpendOpsPool(model, 1, 50f), "TrySpendOpsPool succeeds");
            TestRunner.AssertNear(before - 35f, model.TryGetPool(1, out Pool p1) ? p1.Balance : 0f, 1e-3f, "ShadowWar spent 35 instead of 50");

            // TotalWar allows 2 concurrent offensives
            foreach (bool total in new[] { false, true })
            {
                var war = new WarModel();
                war.SetGraph(
                    new[]
                    {
                        new Zone(1, "Alpha", WarZoneKind.Airbase, 0f, 10000f, owner: 1, strength: 0.9f),
                        new Zone(2, "Bravo", WarZoneKind.Town, 5000f, 10000f, owner: 2, strength: 0.5f),
                        new Zone(3, "Charlie", WarZoneKind.Airbase, 0f, 0f, owner: 1, strength: 0.9f),
                        new Zone(4, "Delta", WarZoneKind.Town, 5000f, 0f, owner: 2, strength: 0.5f),
                    },
                    new[] { new Link(1, 1, 2), new Link(2, 3, 4) },
                    gameTime: 10f);
                war.SetPool(1, new Pool(200f, 0f, 0f));
                Guard(war, 1, town: 3, road: 2);
                if (total) WarTheaterRules.SetDoctrine(war, 1, WarDoctrine.TotalWar);
                var ai = new WarGeneralAi();
                var cmd = new WarCommandController();
                WarOrderResult Attack(int town, bool byAir) => cmd.ExecuteOrder(war, ai, 1UL, true,
                    new WarOrder { Side = 1, ZoneId = town, Directive = new WarDirective { Intent = WarIntent.Secure, AirAssault = byAir } });
                TestRunner.Assert(Attack(4, byAir: false).Accepted && !war.Offensives[0].IsAirAssault, "by road");
                WarOrderResult second = Attack(2, byAir: true);
                TestRunner.Assert(second.Accepted, "a second order is always taken");
                TestRunner.AssertEqual(total ? 2 : 1, AttacksOf(war, 1), $"attacks at a time, Total War {total}: {second.CausalSentence}");
                TestRunner.Assert(!total || war.Offensives[1].IsAirAssault, "and by air");
                TestRunner.AssertEqual(!total, second.CausalSentence.EndsWith(WarAttackText.NoSlot, StringComparison.Ordinal), "the answer says when it has to wait");
            }
        });

        TestRunner.Run("UnifiedLayer_HighCommand_Freeze", () =>
        {
            var model = new WarModel();
            model.SetGraph(
                new[]
                {
                    new Zone(1, "HQ Base", WarZoneKind.Airbase, 0f, 0f, owner: 1, strength: 0.9f),
                    new Zone(2, "Outpost", WarZoneKind.Town, 5000f, 0f, owner: 2, strength: 0.5f),
                },
                new[] { new Link(1, 1, 2) },
                gameTime: 20f);
            var ai = new WarGeneralAi();
            Guard(model, 1, town: 1, road: 1);
            WarGeneral Sent(params int[] towns)
            {
                for (int s = 0; s < 10; s++) // posts are looked at every 15 s
                {
                    ai.Tick(model, 2f);
                    foreach (int town in towns)
                        if (model.CommanderAt(1, town) is { } sent) return sent;
                }
                return null;
            }

            WarGeneral commander = Sent(1, 2);
            WarObjective hold = model.FindObjective(1, 1);
            TestRunner.Assert(commander != null && !string.IsNullOrEmpty(commander.Name) && commander.Trait != WarCommanderTrait.None,
                "the staff sends a named commander with a trait to a contested town");
            TestRunner.AssertEqual(WarGeneralStatus.Ready, commander.Status, "out of the reserve he is at his post at once");
            WarObjective led = model.FindObjective(1, commander.AttachmentTargetId);
            TestRunner.Assert(!WarTheaterRules.IsFrozen(model, led), "its plan runs");
            TestRunner.Assert(WarTheaterRules.MarkGeneralKia(model, commander.Id, killerSide: 2), "he is killed");
            TestRunner.Assert(WarTheaterRules.IsFrozen(model, led), "nobody plans at that town");
            TestRunner.Assert(!WarTheaterRules.IsFrozen(model, led == hold ? model.FindObjective(1, 2) : hold), "the other town is not concerned");
            TestRunner.Assert(Sent(led.ZoneId) is { IsInTransit: true }, "his successor has to travel there");
            model.TickEffects(model.GameTime + WarTheaterRules.HqFreezeSeconds + 1f);
            TestRunner.Assert(!WarTheaterRules.IsFrozen(model, led), "for two minutes");
        });

        TestRunner.Run("UnifiedLayer_Trenches_WorldEvents_Contracts_And_Sync", () =>
        {
            var model = new WarModel();
            model.SetGraph(
                new[]
                {
                    new Zone(1, "North", WarZoneKind.Airbase, 0f, 0f, owner: 1, strength: 0.8f),
                    new Zone(2, "Center", WarZoneKind.Town, 5000f, 0f, owner: 2, strength: 0.7f),
                    new Zone(3, "South", WarZoneKind.Airbase, 10000f, 0f, owner: 2, strength: 0.8f),
                },
                new[] { new Link(1, 1, 2), new Link(2, 2, 3) },
                gameTime: 25f);

            // A group in its position digs in, twice as fast with the Fortress doctrine.
            WarTheaterRules.TickTrenches(model, 40f);
            TestRunner.AssertNear(0f, model.Links[0].EntrenchProgress, 1e-5f, "nobody is there to dig");
            Guard(model, 1, town: 1, road: 1).IsSettledHold = true;
            WarTheaterRules.SetDoctrine(model, 1, WarDoctrine.Fortress);
            WarTheaterRules.TickTrenches(model, 40f);
            TestRunner.Assert(model.Links[0].EntrenchProgress >= WarTheaterRules.TrenchThreshold,
                "the held road is entrenched past the threshold");
            TestRunner.AssertNear(1.35f, model.EvaluateStat(WarEffectTargetKind.Link, 1, "defense", 1f, out _), 1e-3f,
                "Entrenched link grants 1.35x defense Effect");

            // World event & contracts + flares
            WarTheaterRules.StartMomentumWorldEvent(model);
            TestRunner.Assert(!string.IsNullOrEmpty(model.ActiveWorldEvent.Id), "Momentum world event started");
            TestRunner.Assert(!string.IsNullOrEmpty(model.ActiveWorldEvent.PosterId), "World event has poster asset ID");

            WarTheaterRules.EmitOpsContract(model, 2, 1, "ASAT Battery");
            WarTheaterRules.TickContracts(model);
            TestRunner.Assert(model.Contracts.Count > 0, "Contracts generated for the war and enemy OPS");

            // A kill completes the hunt nearest to it, whichever sector the launcher was firing at.
            WarTheaterRules.EmitOpsContract(model, 2, 2, "Artillery", 21000f, 500f);
            WarContract near = WarTheaterRules.NearestHunt(model, 1, 20000f, 0f, offeredToo: true);
            TestRunner.Assert(WarTheaterRules.NearestHunt(model, 1, 20000f, 0f, offeredToo: false) == null, "an AI kill finishes no hunt nobody accepted");
            TestRunner.Assert(near != null && near.X == 21000f && near.Kind == WarContractKind.HuntOps, "the hunt marked nearest to the kill");
            near.Status = WarContractStatus.Completed;
            WarContract next = WarTheaterRules.NearestHunt(model, 1, 20000f, 0f, offeredToo: true);
            TestRunner.Assert(next != null && next.Id != near.Id && next.Kind == WarContractKind.InterceptAsatSof, "a hunt already done is passed over");
            TestRunner.Assert(WarTheaterRules.NearestHunt(model, 2, 20000f, 0f, offeredToo: true) == null, "the side that called the mission has no hunt for it");

            model.EmitBattleFlare(5000f, 0f, 2, 1, 20f);
            TestRunner.AssertEqual(1, model.Flares.Count, "Battle flare emitted");

            // Snapshot sync preserves all unified state
            WarModelSnapshot snap = model.ExportSnapshot();
            var client = new WarModel();
            client.ApplySnapshot(snap);
            TestRunner.AssertEqual(WarDoctrine.Fortress, client.GetDoctrine(1), "Snapshot syncs Doctrine");
            TestRunner.AssertEqual(model.Contracts.Count, client.Contracts.Count, "Snapshot syncs Contracts");
            TestRunner.AssertEqual(model.ActiveWorldEvent.Id, client.ActiveWorldEvent.Id, "Snapshot syncs WorldEvent");
            TestRunner.AssertNear(model.Links[0].EntrenchProgress, client.Links[0].EntrenchProgress, 1e-4f, "Snapshot syncs EntrenchProgress");
            TestRunner.AssertEqual(1, client.Flares.Count, "Snapshot syncs BattleFlares");

            // WarState unified bindings
            WarState.BindSeatAndOrders(() => (byte)1, _ => default, null, null, null, null, null);
            WarState.BindUnifiedLayers(
                client.GetMorale, client.GetDoctrine,
                (s, d) => WarTheaterRules.SetDoctrine(client, s, d),
                s => WarTheaterRules.GetOpsCostFactor(client, s),
                id => new WarOrderResult(true, $"Accepted {id}"),
                id => new WarOrderResult(true, $"Canceled {id}"));
            WarState.Bind(() => client.HasGraph, () => client.Revision, () => client.GameTime,
                client.ToSnapshotView, client.TryGetZoneView, client.TryGetPoolView, client.Reset);

            TestRunner.AssertEqual(WarDoctrine.Fortress, WarState.ActiveDoctrine, "WarState.ActiveDoctrine exposes bound side doctrine");
            TestRunner.Assert(WarState.TryGetLatestFlare(out WarBattleFlareView flare) && flare.ZoneId == 2, "WarState.TryGetLatestFlare returns flare");
            TestRunner.Assert(WarState.Contracts.Count > 0, "WarState.Contracts exposes synced contracts");
            TestRunner.Assert(WarState.AcceptContract(client.Contracts[0].Id).Accepted, "WarState.AcceptContract delegates cleanly");

            WarState.ClearBindings();
        });

        TestRunner.Run("OPS combat modifiers (attack_odds, air_defense, strike_accuracy, recon, early_warning) feed WarOrders & combat", () =>
        {
            var model = new WarModel();
            model.SetGraph(
                new[]
                {
                    new Zone(1, "Alpha", WarZoneKind.Airbase, 0f, 0f, owner: 1, strength: 0.70f, supply: 1f),
                    new Zone(2, "Bravo", WarZoneKind.Town, 6000f, 0f, owner: 2, strength: 0.70f, supply: 1f),
                },
                new[] { new Link(1, 1, 2) },
                gameTime: 10f);

            var ai = new WarGeneralAi();
            Guard(model, 1, town: 1, road: 1);

            WarGeneralAi.EvaluateTargetCombatModifiers(model, 2, out float baseAtk, out float baseDef);
            TestRunner.AssertNear(1f, baseAtk, 1e-4f, "baseline atk modifier is 1.0");
            TestRunner.AssertNear(1f, baseDef, 1e-4f, "baseline def modifier is 1.0");

            var order = new WarOrder { Side = 1, ZoneId = 2, Directive = new WarDirective { Intent = WarIntent.Secure } };
            WarOrderPreview basePrev = WarOrders.PreviewOrder(model, ai, order);
            TestRunner.Assert(basePrev.Valid && basePrev.OddsRatio > 0f, "baseline offensive preview valid");

            model.AddOrUpdateEffect(new Effect(901, "ops:1:sat:1", WarEffectTargetKind.Zone, 2, "attack_odds", WarEffectOp.Multiply, 1.20f, 120f, "recon_odds"));
            model.AddOrUpdateEffect(new Effect(902, "ops:1:sat:1", WarEffectTargetKind.Zone, 2, "recon", WarEffectOp.Add, 1f, 120f, "recon_pass"));
            model.AddOrUpdateEffect(new Effect(903, "ops:1:sof:2", WarEffectTargetKind.Zone, 2, "strike_accuracy", WarEffectOp.Add, 0.35f, 120f, "sof_lase"));
            model.AddOrUpdateEffect(new Effect(904, "ops:1:dc:3", WarEffectTargetKind.Zone, 2, "air_defense", WarEffectOp.Multiply, 0.20f, 120f, "ad_net_down"));

            WarGeneralAi.EvaluateTargetCombatModifiers(model, 2, out float boostedAtk, out float reducedDef);
            TestRunner.Assert(boostedAtk > 1.6f, "recon + lase boost atk modifier");
            TestRunner.Assert(reducedDef < 0.70f, "ad_net_down reduces def modifier");

            WarOrderPreview opsPrev = WarOrders.PreviewOrder(model, ai, order);
            TestRunner.Assert(opsPrev.OddsRatio > basePrev.OddsRatio * 2.0f, "OPS modifiers raise WarOrders offensive odds preview");

            model.AddOrUpdateEffect(new Effect(905, "ops:1:sof:2", WarEffectTargetKind.Zone, 1, "early_warning", WarEffectOp.Add, 1f, 120f, "sof_watch"));
            WarGeneralAi.EvaluateTargetCombatModifiers(model, 1, out _, out float warnDef);
            TestRunner.Assert(warnDef > 1.14f, "early_warning boosts defended zone resilience");
        });

        TestRunner.Run("OPS source tags prevent friendly self-hunt contracts and deduplicate EmitOpsContract", () =>
        {
            var model = new WarModel();
            model.SetGraph(
                new[]
                {
                    new Zone(1, "Alpha", WarZoneKind.Airbase, 0f, 0f, owner: 1, strength: 0.70f, supply: 1f),
                    new Zone(2, "Bravo", WarZoneKind.Town, 6000f, 0f, owner: 2, strength: 0.70f, supply: 1f),
                },
                new[] { new Link(1, 1, 2) },
                gameTime: 10f);

            // Friendly WatchPost on own zone 1 must NOT create a self-hunt contract.
            model.AddOrUpdateEffect(new Effect(910, "ops:1:sof:3", WarEffectTargetKind.Zone, 1, "early_warning", WarEffectOp.Add, 1f, 300f, "sof_watch"));
            WarTheaterRules.TickContracts(model);
            for (int i = 0; i < model.Contracts.Count; i++)
            {
                WarContract c = model.Contracts[i];
                TestRunner.Assert(!(c.Side == 1 && c.TargetZoneId == 1 && (c.Kind == WarContractKind.HuntOps || c.Kind == WarContractKind.InterceptAsatSof)),
                    "friendly OPS on own zone must not create self-hunt contract");
            }

            // Hostile SOF on side 1's zone 1 creates exactly one InterceptAsatSof contract even when EmitOpsContract is also called.
            model.AddOrUpdateEffect(new Effect(911, "ops:2:sof:9", WarEffectTargetKind.Zone, 1, "recon", WarEffectOp.Add, 1f, 300f, "sof_watch"));
            WarTheaterRules.TickContracts(model);
            WarTheaterRules.EmitOpsContract(model, emitterSide: 2, zoneId: 1, sourceLabel: "SOF CAMP");

            int opsCount = 0;
            bool sawIntercept = false;
            for (int i = 0; i < model.Contracts.Count; i++)
            {
                WarContract c = model.Contracts[i];
                if (c.Side == 1 && c.TargetZoneId == 1 && (c.Kind == WarContractKind.HuntOps || c.Kind == WarContractKind.InterceptAsatSof))
                {
                    opsCount++;
                    if (c.Kind == WarContractKind.InterceptAsatSof) sawIntercept = true;
                }
            }
            TestRunner.AssertEqual(1, opsCount, "TickContracts + EmitOpsContract deduplicate per-zone OPS contracts");
            TestRunner.Assert(sawIntercept, "hostile SOF tag classifies as InterceptAsatSof");
        });

        TestRunner.Run("An accepted contract gets a full clock and runs out; convoy contracts name a road convoys drive", () =>
        {
            var model = new WarModel();
            model.SetGraph(
                new[]
                {
                    new Zone(1, "Rear", WarZoneKind.Airbase, 0f, 0f, owner: 1),
                    new Zone(2, "Staging", WarZoneKind.Town, 5000f, 0f, owner: 1),
                    new Zone(3, "Target", WarZoneKind.Town, 10000f, 0f, owner: 2),
                },
                new[] { new Link(1, 2, 3), new Link(2, 1, 2) },
                gameTime: 10f);
            model.UpsertOffensive(new Offensive(1, side: 1, pathZoneIds: new[] { 3 }));
            WarTheaterRules.TickContracts(model);

            WarContract escort = null;
            for (int i = 0; i < model.Contracts.Count; i++)
                if (model.Contracts[i].Side == 1 && model.Contracts[i].Kind == WarContractKind.ConvoyEscort) escort = model.Contracts[i];
            TestRunner.Assert(escort != null && escort.TargetLinkId == 2, "the escort names the friendly road, not the road into the target");
            TestRunner.Assert(!WarTheaterRules.IsEscortEarned(model, escort), "both ends are held, but no convoy drove it");
            escort.Escorted = true;
            TestRunner.Assert(WarTheaterRules.IsEscortEarned(model, escort), "a convoy drove a held road");
            escort.Side = 2;
            TestRunner.Assert(!WarTheaterRules.IsEscortEarned(model, escort), "a road the side does not hold earns nothing");
            escort.Side = 1;

            model.TickEffects(escort.ExpiresAt - 5f);
            TestRunner.Assert(new WarCommandController().AcceptContract(model, 1, escort.Id, 7UL, "Pilot").Accepted, "accepted late");
            TestRunner.AssertNear(model.GameTime + WarTheaterRules.AcceptedContractSeconds, escort.ExpiresAt, 1e-2f, "the clock restarts");

            model.TickEffects(escort.ExpiresAt + 1f);
            WarTheaterRules.TickContracts(model);
            TestRunner.Assert(model.FindContract(escort.Id) == null, "an accepted contract does not outlive its clock");
            TestRunner.Assert(model.LapsedContracts.Contains(escort), "and is handed over to be settled");
        });

        TestRunner.Run("The treasury income shown is the income paid, and upkeep that is never charged is not shown", () =>
        {
            var model = new WarModel();
            model.SetGraph(
                new[] { new Zone(1, "Alpha", WarZoneKind.Airbase, 0f, 0f, owner: 1), new Zone(2, "Bravo", WarZoneKind.Town, 6000f, 0f, owner: 2) },
                new[] { new Link(1, 1, 2) },
                gameTime: 10f);
            WarEconomyModel.TickSide(model, 1, 0f, advanceFundsLocally: false);
            WarSideState side = model.GetOrCreateSideState(1);
            float gross = side.Economy.IncomePerMin / WarEconomyModel.TreasuryShare(
                WarCategoryProduction.ComputeShare(side.Production, WarProductionCategory.Economy));
            TestRunner.Assert(side.Economy.IncomePerMin > 0f && side.Economy.IncomePerMin < gross, "only part of the gross income is paid");
            TestRunner.AssertNear(0f, side.Economy.UpkeepPerMin, 1e-5f, "no upkeep is shown");
            TestRunner.AssertNear(side.Economy.IncomePerMin, side.Economy.NetCashflowPerMin, 1e-5f, "net is what comes in");
        });

        TestRunner.Run("Destroying a side's last factory building never raises its production", () =>
        {
            var prod = new WarSideCategoryState();
            WarCategoryProduction.CountFactories(prod, intact: 0, damaged: 0, factoryZones: 5);
            TestRunner.AssertEqual(5, prod.IntactFactories, "no factory buildings on the map: the zones produce");
            WarCategoryProduction.CountFactories(prod, intact: 2, damaged: 0, factoryZones: 5);
            WarCategoryProduction.CountFactories(prod, intact: 1, damaged: 0, factoryZones: 5);
            TestRunner.AssertEqual(1, prod.DamagedFactories, "a destroyed building counts as damaged");
            WarCategoryProduction.CountFactories(prod, intact: 0, damaged: 0, factoryZones: 5);
            TestRunner.AssertEqual(1, prod.IntactFactories, "one line survives, not one per zone");
            TestRunner.AssertEqual(2, prod.DamagedFactories, "both are down");
            WarCategoryProduction.CountFactories(prod, intact: 0, damaged: 0, factoryZones: 0);
            TestRunner.AssertEqual(0, prod.IntactFactories, "nothing left to produce with");
        });

        TestRunner.Run("A bombed factory does not stop the AI building for its losses", () =>
        {
            var model = new WarModel();
            model.SetGraph(
                new[] { new Zone(1, "Alpha", WarZoneKind.Airbase, 0f, 0f, owner: 1), new Zone(2, "Bravo", WarZoneKind.Airbase, 9000f, 0f, owner: 2) },
                new[] { new Link(1, 1, 2) },
                gameTime: 35f);
            WarSideCategoryState prod = model.GetOrCreateSideState(2).Production;
            prod.DamagedFactories = 1;
            model.UpsertGroup(new BattleGroup(1, side: 2, "Guard", WarGroupTemplate.Armor, aliveCount: 5, maxCount: 11));
            int armor = prod.Points[(int)WarProductionCategory.ArmorMech];
            new WarGeneralAi().Tick(model, 10f);
            TestRunner.AssertEqual(armor + 1, prod.Points[(int)WarProductionCategory.ArmorMech], "the armour deficit comes first");
        });


        TestRunner.Run("A hunt contract marks the launcher that gave itself away, else only the sector it hits", () =>
        {
            WarContract Hunt(float x, float z)
            {
                var model = new WarModel();
                model.SetGraph(
                    new[]
                    {
                        new Zone(1, "Alpha", WarZoneKind.Airbase, 500f, 700f, owner: 1, strength: 0.70f, supply: 1f),
                        new Zone(2, "Bravo", WarZoneKind.Town, 6000f, 0f, owner: 2, strength: 0.70f, supply: 1f),
                    },
                    new[] { new Link(1, 1, 2) },
                    gameTime: 10f);
                WarTheaterRules.EmitOpsContract(model, emitterSide: 2, zoneId: 1, sourceLabel: "ARTILLERY", x, z);
                WarContract hunt = null;
                foreach (WarContract c in model.Contracts) if (c.Kind == WarContractKind.HuntOps) hunt = c;
                TestRunner.Assert(hunt != null && hunt.Side == 1, "the side under fire gets the hunt");
                return hunt;
            }

            WarContract seen = Hunt(9000f, -4000f);
            TestRunner.Assert(seen.X == 9000f && seen.Z == -4000f, "marked where the truck stands");
            WarContract unseen = Hunt(float.NaN, float.NaN);
            TestRunner.Assert(unseen.X == 500f && unseen.Z == 700f, "nothing seen: the sector it hits");
        });

        TestRunner.Run("WarIntel groups modifiers by source, folds local ones, tallies forces and orders offensives", () =>
        {
            var zones = new[]
            {
                new WarZoneView(1, "Home Base", WarZoneKind.Airbase, 0f, 0f, 1000f, 1, 1, 0.8f, 0.9f, 0f),
                new WarZoneView(2, "Crossroads", WarZoneKind.Town, 3000f, 0f, 800f, 1, 1, 0.5f, 0.5f, 0f),
                new WarZoneView(3, "Depot", WarZoneKind.Factory, 6000f, 0f, 800f, 2, 2, 0.6f, 0.4f, 0f),
                new WarZoneView(4, "Far Field", WarZoneKind.Airbase, 9000f, 0f, 1000f, 2, 2, 0.6f, 0.4f, 0f),
            };
            var links = new[] { new WarLinkView(7, 2, 3, 3000f, 1f, false, true, null) };
            var groups = new[]
            {
                new WarGroupView(100, 1, "A", WarGroupTemplate.Armor, 2, WarGroupMission.Objective, WarGroupStance.Balanced, 1f, 12, 12, 3000f, 0f),
                new WarGroupView(101, 1, "B", WarGroupTemplate.Armor, 1, WarGroupMission.Reserve, WarGroupStance.Balanced, 0.5f, 8, 12, 0f, 0f),
                new WarGroupView(102, 1, "C", WarGroupTemplate.Armor, 1, WarGroupMission.Reserve, WarGroupStance.Balanced, 1f, 0, 12, 0f, 0f),
                new WarGroupView(200, 2, "D", WarGroupTemplate.Armor, 3, WarGroupMission.Objective, WarGroupStance.Balanced, 0.4f, 10, 12, 6000f, 0f),
            };
            var offensives = new[]
            {
                new WarOffensiveView(1, 1, WarOffensivePhase.Attack, 0.42f, 0f, false, new[] { 2, 3, 4 }),
                new WarOffensiveView(2, 2, WarOffensivePhase.BuildUp, 0f, 65f, true, new[] { 2 }),
                new WarOffensiveView(3, 2, WarOffensivePhase.Cooldown, 0f, 0f, false, new[] { 1 }),
            };
            var effects = new[]
            {
                new WarEffectView(1, "general:101", WarEffectTargetKind.Objective, WarObjectiveKey.Of(1, 2), "trench_speed", WarEffectOp.Multiply, 1.25f, float.PositiveInfinity, "Engineer (+25% Trench)"),
                new WarEffectView(2, "general:102", WarEffectTargetKind.Objective, WarObjectiveKey.Of(1, 3), "trench_speed", WarEffectOp.Multiply, 1.25f, float.PositiveInfinity, "Engineer (+25% Trench)"),
                new WarEffectView(3, "general:201", WarEffectTargetKind.Objective, WarObjectiveKey.Of(2, 3), "attack_power", WarEffectOp.Multiply, 1.2f, float.PositiveInfinity, "Spearhead (+20% Atk)"),
                new WarEffectView(4, "trench:link:7", WarEffectTargetKind.Link, 7, "defense", WarEffectOp.Multiply, 1.3f, float.PositiveInfinity, "Entrenched Hold"),
                new WarEffectView(5, "ops:1:space", WarEffectTargetKind.Side, 2, "recon", WarEffectOp.Add, 1f, 160f, "Recon Pass"),
                new WarEffectView(6, "world_event", WarEffectTargetKind.Side, 1, "supply", WarEffectOp.Multiply, 0.7f, 50f, "Expired Shortage"),
            };
            var snap = new WarSnapshotView(1, 1, 1, 100f, zones, links, null, offensives, effects, groups: groups);

            TestRunner.AssertEqual((byte)2, WarIntel.EnemyOf(in snap, 1), "enemy side");
            WarSideTally us = WarIntel.Tally(in snap, 1), them = WarIntel.Tally(in snap, 2);
            TestRunner.AssertEqual(2, us.Zones, "own zones");
            TestRunner.AssertEqual(1, us.Airbases, "own airbases");
            TestRunner.AssertEqual("2,20", us.Groups + "," + us.Units, "own groups with vehicles, and those");
            TestRunner.AssertEqual(1, us.Offensives, "own live offensives");
            TestRunner.AssertNear(0.75f, us.Readiness01, 0.001f, "own readiness");
            TestRunner.AssertEqual(1, them.Offensives, "cooldown offensive not counted");

            var rows = new List<NationModifier>();
            var terms = new List<NationModifierTerm>();
            WarIntel.CollectNationModifiers(in snap, 1, 1.1f, rows, terms);
            TestRunner.AssertEqual(2, rows.Count, "morale + one row for the ground; the expired event is dropped");
            TestRunner.AssertEqual("Morale", rows[0].Source, "morale's contract pay is listed as a modifier");
            TestRunner.AssertEqual("+10% contract pay", terms[rows[0].First].Text, "pay multiplier text");
            TestRunner.AssertEqual(NationModifierKind.Local, rows[1].Kind, "what lies on towns and roads folds into one row, last");
            TestRunner.AssertEqual("3 local effects", terms[rows[1].First].Text, "the contested link counts as ours");
            TestRunner.AssertEqual("Engineer  +25% entrenching  x2\nEntrenched Hold  +30% defense", rows[1].Detail, "copies merge in the detail");
            WarIntel.CollectNationModifiers(in snap, 2, 1f, rows, terms);
            TestRunner.AssertEqual(2, rows.Count, "enemy: one op + its row for the ground");
            TestRunner.AssertEqual("Recon Pass", rows[0].Source, "our op on the enemy side");
            TestRunner.AssertEqual("+1 recon", terms[rows[0].First].Text, "add effect text");
            TestRunner.AssertNear(160f, rows[0].Until, 1e-3f, "a timed source keeps its end time");
            TestRunner.AssertEqual("Spearhead  +20% attack\nEntrenched Hold  +30% defense", rows[1].Detail, "enemy commander trait");

            var strike = new WarSnapshotView(1, 1, 1, 100f, zones, links, null, offensives,
                new[] { new WarEffectView(9, "world_event", WarEffectTargetKind.Side, 2, "supply", WarEffectOp.Multiply, 0.8f, 200f, "Dock Strike") },
                activeWorldEvent: new WarWorldEventView("dock_strike", "Dock Strike", "Stevedores walk out.", "", 2, 80f, 200f));
            WarIntel.CollectNationModifiers(in strike, 2, 1f, rows, terms);
            TestRunner.Assert(rows.Count == 1 && rows[0].Kind == NationModifierKind.Event, "the live event is a modifier row");
            TestRunner.Assert(terms[rows[0].First].Text == "-20% supply" && terms[rows[0].First].Tone < 0, "event effect hurts the target");
            WarIntel.CollectNationModifiers(in strike, 1, 1f, rows, terms);
            TestRunner.Assert(rows.Count == 1 && terms[rows[0].First].Text == "Other side only", "a live event that misses us still shows");
            TestRunner.AssertNear(200f, rows[0].Until, 1e-3f, "and counts down to its end");

            var neutral = new WarSnapshotView(1, 1, 1, 100f, zones, links, null, offensives, new[]
            {
                new WarEffectView(12, "trait:1", WarEffectTargetKind.Side, 1, "supply", WarEffectOp.Multiply, 1f, float.PositiveInfinity, "Neutral trait"),
                new WarEffectView(13, "doc:1", WarEffectTargetKind.Side, 1, "recon", WarEffectOp.Add, 0f, float.PositiveInfinity, "Neutral doctrine"),
            });
            WarIntel.CollectNationModifiers(in neutral, 1, 1f, rows, terms);
            TestRunner.AssertEqual(0, rows.Count, "an effect that changes nothing gets no row and does not break the Politics tab");

            var offs = new List<WarOffensiveRow>();
            WarIntel.CollectOffensives(in snap, 1, offs);
            TestRunner.AssertEqual(2, offs.Count, "cooldown offensive hidden");
            TestRunner.Assert(!offs[0].Ours && offs[1].Ours, "enemy offensive listed first");
            TestRunner.AssertEqual("CROSSROADS · AIR", offs[0].Objective, "enemy air assault on our zone");
            TestRunner.AssertEqual("STAGING", offs[0].Phase, "build-up phase");
            TestRunner.AssertEqual("1:05", offs[0].Progress, "build-up countdown");
            TestRunner.AssertEqual(3, offs[1].TargetZoneId, "target skips zones already held");
            TestRunner.AssertEqual("42%", offs[1].Progress, "assault progress");
        });

        TestRunner.Run("Vehicle families, vehicles no group gets, and what a depleted group asks the factories for", () =>
        {
            TestRunner.Assert(WarGroupCatalog.BelongsToFactionFamily(1, "AFV8_IFV"), "AFV8 belongs to BDF");
            TestRunner.Assert(!WarGroupCatalog.BelongsToFactionFamily(1, "Linebreaker_IFV"), "Linebreaker excluded from BDF");
            TestRunner.Assert(WarGroupCatalog.BelongsToFactionFamily(2, "Truck2-MLRS"), "Truck2-MLRS belongs to PALA");
            TestRunner.Assert(!WarGroupCatalog.BelongsToFactionFamily(2, "HLT-MART"), "HLT-MART excluded from PALA");
            TestRunner.Assert(WarGroupCatalog.BelongsToFactionFamily(1, "UGVDozer1") && WarGroupCatalog.BelongsToFactionFamily(2, "UGVDozer1"),
                "UGVDozer1 shared across both factions");

            for (int i = 0; i < WarGroupCatalog.ExcludedVehicleKeys.Length; i++)
                TestRunner.Assert(WarGroupCatalog.IsExcludedVehicle(WarGroupCatalog.ExcludedVehicleKeys[i]),
                    $"excluded vehicle rejected: {WarGroupCatalog.ExcludedVehicleKeys[i]}");
            TestRunner.Assert(WarGroupCatalog.IsExcludedVehicle("BS_AT86Bulwark"), "no factory builds an armoured train of 85 m");
            foreach (string key in new[] { "BS_TK79Sirocco", "BS_BV72Jackal", "BS_KR375Barge" })
            {
                TestRunner.Assert(!WarGroupCatalog.BelongsToFactionFamily(1, key) && !WarGroupCatalog.BelongsToFactionFamily(2, key), key + " is the militias': no army builds it");
                TestRunner.Assert(!WarGroupCatalog.IsExcludedVehicle(key), key + " joins a group when a mission puts it on the map");
            }
            TestRunner.Assert(!WarGroupCatalog.IsExcludedVehicle("MBT") && !WarGroupCatalog.IsExcludedVehicle("HLT-MART"),
                "valid mobile vehicles allowed");

            // Auto-adoption, deficits, and deficit-biased factory picker
            var model = new WarModel();
            model.SetGraph(
                new[]
                {
                    new Zone(1, "B-Base", WarZoneKind.Airbase, 0f, 0f, owner: 1),
                    new Zone(2, "P-Base", WarZoneKind.Airbase, 6000f, 0f, owner: 2),
                },
                new[] { new Link(1, 1, 2) },
                gameTime: 10f);

            BattleGroup adopted = model.AutoAdoptCluster(1, new[] { 501, 502 }, 500f, 0f, 1, WarGroupTemplate.Armor);
            TestRunner.Assert(adopted != null && adopted.IsAutoAdopted && adopted.AliveCount == 2 && adopted.MaxCount == WarGroupCatalog.GetGroupTotalUnitCount(WarGroupTemplate.Armor, 1),
                "vehicles without a group become a depleted one");
            TestRunner.Assert(model.AutoAdoptCluster(1, new[] { 501, 502 }, 500f, 0f, 1, WarGroupTemplate.Armor) == null,
                "nobody is adopted twice");

            Dictionary<string, int> deficits = WarGroupCatalog.ComputeGroupDeficits(model, 1);
            TestRunner.Assert(deficits.TryGetValue("MBT", out int mbtDef) && mbtDef >= 2, "a depleted armor group lacks MBTs");

            int cursor = 0;
            var candidates = new[] { "LCV45", "AFV8_APC", "MBT" };
            int pick = WarCategoryProduction.PickDeficitBiasedIndex(candidates, deficits, ref cursor);
            TestRunner.AssertEqual(2, pick, "deficit-biased picker selects highest-deficit MBT before round-robin");
        });

        TestRunner.Run("A locked seat, and what only its holder may do", () =>
        {
            WarModel model = OneRoad(townStrength: 0.4f);
            var ai = new WarGeneralAi { BuildUpDurationS = 10f };
            var cmd = new WarCommandController();

            TestRunner.Assert(!cmd.SetSeatLocked(1, 200UL, isHost: false, locked: true).Accepted, "non-host cannot lock seat");
            TestRunner.Assert(cmd.SetSeatLocked(1, 100UL, isHost: true, locked: true).Accepted, "host locks seat");
            WarSeatView lockedNonHostView = cmd.GetSeatView(1, localPlayerId: 200UL, isHost: false);
            TestRunner.Assert(lockedNonHostView.SeatLocked && !lockedNonHostView.LocalCanTake, "locked seat hides LocalCanTake for non-host");
            TestRunner.Assert(!cmd.TakeSeat(1, 200UL, "Client", ai, isHost: false).Accepted, "non-host TakeSeat blocked while locked");
            TestRunner.Assert(cmd.TakeSeat(1, 100UL, "Host", ai, isHost: true).Accepted, "host can take locked seat");

            foreach (ulong player in new[] { 200UL, 100UL })
            {
                bool holder = player == 100UL;
                TestRunner.AssertEqual(holder, cmd.SetDoctrine(model, 1, player, false, WarDoctrine.TotalWar).Accepted, "doctrine");
                TestRunner.AssertEqual(holder, cmd.DeployGroup(model, 1, player, false, WarGroupTemplate.Mechanized, 1, 1, false).Accepted, "a new group");
                TestRunner.AssertEqual(holder ? 1 : 0, model.Groups.Count, "groups");
                TestRunner.AssertEqual(holder, cmd.FortifyZone(model, 1, player, false, 1).Accepted, "fortify");
                TestRunner.AssertEqual(holder, cmd.ExecuteOrder(model, ai, player, false,
                    new WarOrder { Side = 1, ZoneId = 1, Directive = new WarDirective { Intent = WarIntent.Hold } }).Accepted, "an order about a town");
            }
            TestRunner.AssertEqual("1,Objective", model.Groups[0].TargetZoneId + "," + model.Groups[0].Mission, "the group has its town");
            TestRunner.Assert(!cmd.CommandGroup(model, 1, 200UL, false, model.Groups[0].Id, WarGroupMission.Reserve, 0, null).Accepted, "nobody else moves it");
            TestRunner.Assert(model.EvaluateStat(WarEffectTargetKind.Zone, 1, "defense", 1f, out _) > 1.15f, "FortifyZone adds defense bonus");
        });

        TestRunner.Run("Wave2A_FixedGenerals_TransitPause_ArrivalBonus_And_PermanentKia", () =>
        {
            var model = new WarModel();
            model.SetGraph(
                new[]
                {
                    new Zone(1, "B-HQ", WarZoneKind.Airbase, 0f, 0f, owner: 1),
                    new Zone(2, "B-Plant", WarZoneKind.Factory, 4000f, 0f, owner: 1),
                    new Zone(3, "P-Outpost", WarZoneKind.Town, 8000f, 0f, owner: 2),
                },
                new[] { new Link(1, 1, 2), new Link(2, 2, 3) },
                gameTime: 10f);

            WarTheaterRules.EnsureSideGeneralsAndEffects(model);
            int bdfCount = 0, palaCount = 0;
            for (int i = 0; i < model.Generals.Count; i++)
            {
                if (model.Generals[i].Side == 1) bdfCount++;
                else if (model.Generals[i].Side == 2) palaCount++;
            }
            TestRunner.AssertEqual(7, bdfCount, "BDF has exact fixed roster of 7 officers");
            TestRunner.AssertEqual(7, palaCount, "PALA has exact fixed roster of 7 officers");

            // Assign Industrial Director (Slot 6 = id 106) to B-Plant -> enters transit, bonus paused!
            int facGenId = WarGeneralCatalog.MakeGeneralId(1, 6);
            WarOrderResult assignRes = WarTheaterRules.AssignGeneral(model, 1, facGenId, WarGeneralAttachmentKind.Factory, 2, requiresAirTransit: false);
            TestRunner.Assert(assignRes.Accepted, "AssignGeneral to Factory succeeds");
            WarGeneral facGen = model.FindGeneral(facGenId);
            TestRunner.AssertEqual(WarGeneralStatus.InTransitRoad, facGen.Status, "general enters InTransitRoad");
            TestRunner.AssertNear(1.0f, model.EvaluateStat(WarEffectTargetKind.Zone, 2, "factory_output", 1f, out _), 1e-4f,
                "bonus is paused during road transit");

            // Complete transit -> status Ready, factory_output bonus activates!
            WarTheaterRules.CompleteGeneralTransit(model, facGenId);
            TestRunner.AssertEqual(WarGeneralStatus.Ready, facGen.Status, "general is Ready on arrival");
            TestRunner.AssertNear(1.20f, model.EvaluateStat(WarEffectTargetKind.Zone, 2, "factory_output", 1f, out _), 1e-3f,
                "Factory general grants +20% factory_output upon arrival");

            // Spot enemy general (id 202) -> VipStrike emitted; unspotted enemy general (id 203) emits ZERO VipStrike!
            int enemyVipId = WarGeneralCatalog.MakeGeneralId(2, 2);
            WarReconIntel.SetGeneralSpotted(model, enemyVipId, spotterSide: 1, spotted: true);
            WarTheaterRules.TickContracts(model);
            int vipCount = 0;
            for (int i = 0; i < model.Contracts.Count; i++)
                if (model.Contracts[i].Side == 1 && model.Contracts[i].Kind == WarContractKind.VipStrike) vipCount++;
            TestRunner.AssertEqual(1, vipCount, "exactly 1 VipStrike contract emitted for the sole spotted enemy general");

            // Permanent KIA: strips effects, -10 morale, +5 killer morale, completes VipStrike, rejects re-assign
            float bdfMoraleBefore = model.GetMorale(1);
            float palaMoraleBefore = model.GetMorale(2);
            TestRunner.Assert(WarTheaterRules.MarkGeneralKia(model, enemyVipId, killerSide: 1), "MarkGeneralKia succeeds");
            WarGeneral deadGen = model.FindGeneral(enemyVipId);
            TestRunner.AssertEqual(WarGeneralStatus.Kia, deadGen.Status, "status permanently Kia");
            TestRunner.AssertNear(palaMoraleBefore - 10f, model.GetMorale(2), 1e-3f, "victim morale drops by 10");
            TestRunner.AssertNear(bdfMoraleBefore + 5f, model.GetMorale(1), 1e-3f, "killer morale rises by 5");
            bool vipCompleted = false;
            for (int i = 0; i < model.Contracts.Count; i++)
                if (model.Contracts[i].Side == 1 && model.Contracts[i].Kind == WarContractKind.VipStrike && model.Contracts[i].Status == WarContractStatus.Completed)
                    vipCompleted = true;
            TestRunner.Assert(vipCompleted, "KIA enemy general completes matching VipStrike contract");
            TestRunner.Assert(!WarTheaterRules.AssignGeneral(model, 2, enemyVipId, WarGeneralAttachmentKind.TheaterHq, 0).Accepted,
                "KIA general cannot be reassigned");
        });

        TestRunner.Run("Wave2A_AllOrNothing_AiDelegation_And_FowRecon_SnapshotDeltaRoundTrip", () =>
        {
            var model = new WarModel();
            model.SetGraph(
                new[]
                {
                    new Zone(1, "B-HQ", WarZoneKind.Airbase, 0f, 0f, owner: 1, strength: 0.8f),
                    new Zone(2, "B-Plant", WarZoneKind.Factory, 3000f, 0f, owner: 1, strength: 0.7f),
                    new Zone(3, "P-Urban", WarZoneKind.Town, 7000f, 0f, owner: 2, strength: 0.6f),
                    new Zone(4, "P-HQ", WarZoneKind.Airbase, 11000f, 0f, owner: 2, strength: 0.8f),
                },
                new[] { new Link(1, 1, 2), new Link(2, 2, 3), new Link(3, 3, 4) },
                gameTime: 35f);

            var ai = new WarGeneralAi();
            var cmd = new WarCommandController();

            // Side 1 is player-seated; Side 2 is unseated (full AI theater control)
            TestRunner.Assert(cmd.TakeSeat(1, 100UL, "Commander", ai, isHost: true).Accepted, "side 1 seated");
            var side1PtsBefore = (int[])model.GetOrCreateSideState(1).Production.Points.Clone();
            TestRunner.Assert(cmd.DeployGroup(model, 1, 100UL, false, WarGroupTemplate.Armor, 2, 0, false).Accepted, "deploy a side 1 group");
            BattleGroup posted = model.Groups[0];
            TestRunner.Assert(cmd.CommandGroup(model, 1, 100UL, false, posted.Id, WarGroupMission.Garrison, 2, WarGroupStance.HoldFire).Accepted, "post it");

            // Advance 10s so unseated Side 2 AI assigns generals, selects doctrine, and adjusts focus/production
            ai.Tick(model, 10f);

            // Seated Side 1: zero AI tampering with sliders, focus, doctrine, or the player's group
            WarSideState s1 = model.GetOrCreateSideState(1);
            for (int c = 0; c < WarCategoryProduction.CategoryCount; c++)
                TestRunner.AssertEqual(side1PtsBefore[c], s1.Production.Points[c], $"seated AI did not touch slider [{c}]");
            TestRunner.AssertEqual(0, s1.Focus.ActiveFocusId, "seated AI did not pick focus");
            TestRunner.AssertEqual(WarDoctrine.None, s1.Doctrine, "seated AI did not pick doctrine");
            TestRunner.Assert(posted.Mission == WarGroupMission.Garrison && posted.TargetZoneId == 2 && posted.Stance == WarGroupStance.HoldFire,
                "seated AI leaves a group alone that the player has posted");

            // Unseated Side 2: AI selected doctrine & focus and dispatched officers
            WarSideState s2 = model.GetOrCreateSideState(2);
            TestRunner.Assert(s2.Doctrine != WarDoctrine.None, "unseated AI picked a doctrine");
            TestRunner.Assert(s2.Focus.ActiveFocusId != 0, "unseated AI started a national focus");
            bool side2DispatchedAny = false;
            for (int i = 0; i < model.Generals.Count; i++)
                if (model.Generals[i].Side == 2 && model.Generals[i].AttachmentKind != WarGeneralAttachmentKind.Unassigned)
                    side2DispatchedAny = true;
            TestRunner.Assert(side2DispatchedAny, "unseated AI assigned generals");

            // FOW Recon Intel + Urban SiegeSupport contract + Snapshot/Delta v8 filtering & round-trip
            WarReconIntel.RecordObservation(model, viewerSide: 1, zoneId: 3, observedUnits: 12, confidence01: 0.92f,
                trenchStage: 2, urbanTier: 3, intactNests: 5, initialNests: 8);
            WarReconIntel.RecordObservation(model, viewerSide: 2, zoneId: 2, observedUnits: 6, confidence01: 0.70f);
            model.SetAssetsIntel(new WarTheaterAssetsIntelView(2, 1, 6, 3, 4, 1));

            WarTheaterRules.TickContracts(model);
            bool hasSiege = false, hasAnyUnspottedVip = false;
            for (int i = 0; i < model.Contracts.Count; i++)
            {
                WarContract c = model.Contracts[i];
                if (c.Side == 1 && c.Kind == WarContractKind.SiegeSupport && c.TargetZoneId == 3) hasSiege = true;
                if (c.Side == 1 && (c.Kind == WarContractKind.VipStrike || c.Kind == WarContractKind.StrikeHq)) hasAnyUnspottedVip = true;
            }
            TestRunner.Assert(hasSiege, "urban recon triggers SiegeSupport contract");
            TestRunner.Assert(!hasAnyUnspottedVip, "zero unspotted VIP/HQ contracts leaked");

            // Decay recon widens estimate band
            WarReconZone rzBefore = model.FindReconZone(1, 3);
            int spreadBefore = rzBefore.EstimatedUnitsMax - rzBefore.EstimatedUnitsMin;
            WarReconIntel.DecayRecon(model, 240f);
            TestRunner.Assert(rzBefore.Confidence01 < 0.50f && (rzBefore.EstimatedUnitsMax - rzBefore.EstimatedUnitsMin) > spreadBefore,
                "recon decay lowers confidence and widens unit estimate band");

            // FOW-filtered snapshot round-trip for viewer side 1
            WarModelSnapshot rawSnap = model.ExportSnapshot();
            WarModelSnapshot side1Snap = WarReconIntel.FilterSnapshotForViewer(rawSnap, viewerSide: 1);
            var client = new WarModel { LocalViewerSide = 1 };
            client.ApplySnapshot(side1Snap);

            TestRunner.AssertEqual(1, client.Groups.Count, "v8 snapshot syncs groups");
            TestRunner.AssertEqual(14, client.Generals.Count, "v8 snapshot syncs all fixed generals");
            TestRunner.AssertEqual(1, client.ReconZones.Count, "FOW filter strips enemy side recon zones");
            TestRunner.AssertEqual(4, client.AssetsIntel.ActiveTrenchLines, "v8 snapshot syncs AssetsIntel");

            WarIntelFowView fow = WarReconIntel.BuildIntelFowView(client, 1);
            TestRunner.AssertEqual(0, fow.SpottedGenerals.Length, "unspotted enemy generals hidden in FOW view");
            for (int i = 0; i < client.Generals.Count; i++)
                if (client.Generals[i].Side == 2)
                    TestRunner.Assert(client.Generals[i].X == 0f && client.Generals[i].Z == 0f, "unspotted enemy general coordinates redacted on wire");

            // ApplyDelta with GroupDelta + GeneralDelta
            int g101 = WarGeneralCatalog.MakeGeneralId(1, 1);
            var delta = new WarModelDelta
            {
                BaseRevision = client.Revision,
                NewRevision = client.Revision + 1,
                GameTime = client.GameTime + 1.5f,
                GroupDeltas = new[] { new WarGroupDelta { GroupId = posted.Id, X = 4200f, Z = 150f, Readiness = 0.77f, AliveCount = 4 } },
                GeneralDeltas = new[] { new WarGeneralDelta { GeneralId = g101, Status = WarGeneralStatus.InTransitRoad, X = 1200f, Z = 50f, TransitEtaS = 14f, SpottedByMask = 0 } },
                AssetsIntelChanged = true,
                AssetsIntel = new WarAssetsIntelSnapshot { NavalPatrols = 3, NavalScreens = 2, FriendlyAirSorties = 8, EnemyAirSpotted = 4, ActiveTrenchLines = 5, ActiveUrbanSieges = 2 },
            };
            TestRunner.Assert(client.ApplyDelta(delta), "v8 delta applies cleanly");
            BattleGroup synced = client.FindGroup(posted.Id);
            TestRunner.Assert(synced != null && MathF.Abs(synced.X - 4200f) < 1e-2f && synced.AliveCount == 4, "GroupDelta updates position and alive count");
            WarGeneral syncedGen = client.FindGeneral(g101);
            TestRunner.Assert(syncedGen != null && syncedGen.Status == WarGeneralStatus.InTransitRoad && MathF.Abs(syncedGen.X - 1200f) < 1e-2f, "GeneralDelta updates transit state and position");
            TestRunner.AssertEqual(2, client.AssetsIntel.ActiveUrbanSieges, "delta updates AssetsIntel");
        });

        TestRunner.Run("Focus tree: tiers open in order, a fork closes its rival, bonuses land and sum", () =>
        {
            for (byte side = 1; side <= 2; side++)
            {
                WarFocusNodeDef[] all = WarFocusTree.GetNodesForSide(side);
                TestRunner.AssertEqual(WarFocusTree.FocusCountPerSide, all.Length, "22 focuses per side");
                for (int i = 0; i < all.Length; i++)
                {
                    WarFocusNodeDef d = all[i];
                    TestRunner.AssertEqual(i + 1, d.Id, "ids stay 1..22 in order: they are saved mask bits");
                    TestRunner.Assert(!string.IsNullOrEmpty(d.Effects), d.Title + " describes its bonuses");
                    int rivals = 0;
                    bool fed = d.Tier == 0;
                    foreach (WarFocusNodeDef n in all)
                    {
                        if (n.Lane != d.Lane || n.Id == d.Id) continue;
                        if (n.Tier == d.Tier) rivals++;
                        if (n.Tier + 1 == d.Tier) fed = true;
                    }
                    TestRunner.Assert(rivals <= 1 && fed, d.Title + ": a tier is one focus or an either-or pair, under a filled tier");
                }
            }

            var model = new WarModel();
            WarSideFocusState focus = model.GetOrCreateSideState(1).Focus;
            WarFocusNodeDef[] bdf = WarFocusTree.GetNodesForSide(1);
            WarFocusStatus Status(int id) => WarFocusTree.EvaluateNodeStatus(focus, bdf, WarFocusTree.FindNode(1, id));

            TestRunner.AssertEqual(WarFocusStatus.Available, Status(1), "tier 0 open");
            TestRunner.AssertEqual(WarFocusStatus.Locked, Status(2), "tier 1 locked");
            TestRunner.Assert(!WarFocusTree.StartFocus(model, 1, 2).Accepted, "locked focus refused");
            TestRunner.Assert(WarFocusTree.StartFocus(model, 1, 1).Accepted, "tier 0 starts");
            TestRunner.Assert(!WarFocusTree.StartFocus(model, 1, 8).Accepted, "one focus at a time");
            float synthetic = model.GetOrCreateSideState(1).Production.SyntheticCapacity;
            WarFocusTree.TickFocus(model, 1, 45f);
            TestRunner.AssertEqual(0, focus.ActiveFocusId, "focus completes after its duration");
            TestRunner.Assert(WarFocusTree.IsCompleted(focus.CompletedMask, 1), "completion lands in the saved mask");
            TestRunner.AssertNear(synthetic + 0.5f, model.GetOrCreateSideState(1).Production.SyntheticCapacity, 1e-4f, "one-time plants paid");

            TestRunner.Assert(Status(2) == WarFocusStatus.Available && Status(3) == WarFocusStatus.Available, "both fork picks open");
            TestRunner.Assert(WarFocusTree.StartFocus(model, 1, 3).Accepted, "fork pick starts");
            TestRunner.AssertEqual(WarFocusStatus.MutuallyExcluded, Status(2), "rival closes while the pick runs");
            WarFocusTree.TickFocus(model, 1, 60f);
            TestRunner.AssertEqual(WarFocusStatus.MutuallyExcluded, Status(2), "rival stays closed");
            TestRunner.Assert(!WarFocusTree.StartFocus(model, 1, 2).Accepted, "closed focus refused");
            TestRunner.AssertEqual(WarFocusStatus.Available, Status(4), "next tier opens through either pick");

            TestRunner.AssertNear(1.10f, model.SideStat(1, "factory_output"), 1e-4f, "factory bonus is a war effect");
            TestRunner.AssertNear(1.35f, model.SideStat(1, "resource_yield"), 1e-4f, "yield bonus is a war effect");
            TestRunner.AssertNear(1.05f, model.SideStat(1, "light_air"), 1e-4f, "faction trait in force");
            TestRunner.AssertEqual("+10% factory output · +0.5 synthetic plants", WarFocusTree.FindNode(1, 1).Effects, "effects text");
            WarSnapshotView focusSnap = model.ToSnapshotView();
            var nation = new List<NationModifier>();
            var nationTerms = new List<NationModifierTerm>();
            WarIntel.CollectNationModifiers(in focusSnap, 1, 1f, nation, nationTerms);
            TestRunner.Assert(nation.Count == 2 && nation[0].Source == "Faction trait" && nation[1].Source == "National focus",
                "trait and focuses are separate sources on the board");
            TestRunner.AssertEqual("+5% income", nationTerms[nation[0].First].Text, "trait terms in stat order");
            TestRunner.AssertEqual("+10% factory output", nationTerms[nation[1].First].Text, "focus terms in stat order");
            WarFocusTreeView view = WarFocusTree.BuildView(model, 1);
            TestRunner.AssertEqual(WarFocusTree.FocusCountPerSide, view.Nodes.Length, "view lists every focus");
        });

        TestRunner.Run("Resource plants: one per resource, dealt to the sides, feeding whoever holds the territory", () =>
        {
            var model = new WarModel();
            var a1 = new Zone(1, "A1", WarZoneKind.Airbase, 0f, 0f, owner: 1);
            var t1 = new Zone(2, "T1", WarZoneKind.Town, 2000f, 0f, owner: 1);
            var f1 = new Zone(3, "F1", WarZoneKind.Factory, 4000f, 0f, owner: 1);
            var ops = new Zone(4, "OPS", WarZoneKind.OpsSite, 1000f, 1000f, owner: 1);
            var mid = new Zone(5, "Mid", WarZoneKind.Town, 10000f, 0f, owner: 0);
            var p2 = new Zone(6, "P2", WarZoneKind.Port, 16000f, 0f, owner: 2);
            var t2 = new Zone(7, "T2", WarZoneKind.Town, 18000f, 0f, owner: 2);
            var a2 = new Zone(8, "A2", WarZoneKind.Airbase, 20000f, 0f, owner: 2);
            model.SetGraph(new[] { a1, t1, f1, ops, mid, p2, t2, a2 }, Array.Empty<Link>());
            WarSnapshotView snap = model.ToSnapshotView();

            var oil = new List<int>();
            WarPlantSites.Candidates(snap.Zones, WarResource.Oil, oil);
            TestRunner.AssertEqual(2, oil[0], "oil goes deepest into side 1's towns and factories");
            TestRunner.Assert(oil.IndexOf(1) > oil.IndexOf(3), "airbases only after the side's other zones");
            TestRunner.Assert(!oil.Contains(4), "never on an OPS site");
            var pick = new List<int>();
            WarPlantSites.Candidates(snap.Zones, WarResource.Metals, pick);
            TestRunner.AssertEqual(7, pick[0], "metals go to side 2");
            WarPlantSites.Candidates(snap.Zones, WarResource.RareEarths, pick);
            TestRunner.AssertEqual(2, pick[0], "rare earths back to side 1");
            WarPlantSites.Candidates(snap.Zones, WarResource.Uranium, pick);
            TestRunner.AssertEqual(7, pick[0], "uranium to side 2");

            try
            {
                WarResources.Plants[(int)WarResource.Oil] = new WarPlantView { Known = true, Standing = true, ZoneId = 2 };
                TestRunner.AssertEqual(WarResources.Yield(WarResource.Oil), WarResources.Supply(in snap, 1, WarResource.Oil), "holder gets the output");
                TestRunner.AssertEqual(0, WarResources.Supply(in snap, 2, WarResource.Oil), "the other side gets none");
                WarEconomyModel.TickSide(model, 1, 0f);
                WarResourceBalanceView held = model.GetOrCreateSideState(1).Economy.Resources[(int)WarResource.Oil];
                TestRunner.AssertEqual((held.Demand * 3 + 3) / 4 + WarResources.Yield(WarResource.Oil), held.BaseSupply, "plant output on top of imports");

                WarResources.Plants[(int)WarResource.Oil].Standing = false;
                TestRunner.AssertEqual(0, WarResources.Supply(in snap, 1, WarResource.Oil), "a destroyed plant feeds nobody");
                WarEconomyModel.TickSide(model, 1, 0f);
                WarResourceBalanceView lost = model.GetOrCreateSideState(1).Economy.Resources[(int)WarResource.Oil];
                TestRunner.AssertEqual((lost.Demand * 3 + 3) / 4, lost.BaseSupply, "imports alone cover three quarters of demand");
                TestRunner.Assert(lost.Efficiency >= 0.75f, "losing a plant slows production but never stops it");
            }
            finally
            {
                WarResources.ClearPlants();
            }
        });

        TestRunner.Run("WarModel.TryParseOpsSourceSide parses canonical OPS source tags and rejects neutral or malformed ids", () =>
        {
            TestRunner.Assert(WarModel.TryParseOpsSourceSide("ops:1:sof:3", out byte s1) && s1 == 1, "parses side 1 sof source");
            TestRunner.Assert(WarModel.TryParseOpsSourceSide("ops:2:asat", out byte s2) && s2 == 2, "parses side 2 asat source");
            TestRunner.Assert(WarModel.TryParseOpsSourceSide("ops:12:fires:99", out byte s12) && s12 == 12, "parses multi-digit side");

            foreach (string bad in new[] { null, "", "ops:", "ops:0:site:5", "ops:1", "ops::sof", "ops:-1:sof", "ops:+1:sof", "ops: 1:sof", "ops:256:sof", "ops:abc:sof", "war:1:sof" })
            {
                TestRunner.Assert(!WarModel.TryParseOpsSourceSide(bad, out byte parsed) && parsed == 0,
                    "rejects invalid or neutral sourceId: " + (bad ?? "<null>"));
            }
        });

        TestRunner.EndSuite();
    }

    /// <summary>Our airbase at one end of a road, a town of side 2 at the other.</summary>
    private static WarModel OneRoad(float townStrength)
    {
        var model = new WarModel();
        model.SetGraph(
            new[]
            {
                new Zone(1, "Alpha", WarZoneKind.Airbase, 0f, 0f, owner: 1, strength: 0.9f),
                new Zone(2, "Bravo", WarZoneKind.Town, 6000f, 0f, owner: 2, strength: townStrength),
            },
            new[] { new Link(1, 1, 2) },
            gameTime: 10f);
        return model;
    }

    /// <summary>A group of the staff at full strength, on its road in front of a town of side 1.</summary>
    private static BattleGroup Guard(WarModel model, int id, int town, int road, float x = 0f, float z = 0f)
    {
        var guard = new BattleGroup(id, 1, "Guard", WarGroupTemplate.Armor, aliveCount: 11, maxCount: 11, x: x, z: z, isAutoAdopted: true) { Power = 10f };
        model.UpsertGroup(guard);
        model.Assign(guard, WarGroupMission.Objective, town, road);
        return guard;
    }

    private static int AttacksOf(WarModel model, byte side)
    {
        int count = 0;
        for (int i = 0; i < model.Offensives.Count; i++)
            if (model.Offensives[i].Side == side) count++;
        return count;
    }
}
