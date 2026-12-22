using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using BoscaliSummer.Core.Assets;
using BoscaliSummer.Core.Ai.Flight.Control;
using BoscaliSummer.Core.Ai.Flight.Ground;
using BoscaliSummer.Core.Ai.Flight.Limits;
using BoscaliSummer.Core.Ai.Tactical;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Mission.Domain;
using BoscaliSummer.Features.Multiplayer.Domain;
using BoscaliSummer.Features.Theater.Domain.UrbanCombat;
using BoscaliSummer.Features.Wing.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class DomainLogicTests
{
    private sealed class MockScenarioStage : IScenarioStage
    {
        public readonly List<string> Events = new List<string>();
        public readonly List<string> Remembered = new List<string>();
        public bool Waiting { get; set; }
        public int FinishCalls { get; private set; }
        public string ActiveCountdownLabel { get; private set; }

        public float Say(ScenarioCast cast, string text, float seconds, string voice)
        {
            Events.Add($"say:{cast.Id}:{text}");
            return seconds;
        }

        public void Card(string title, string text, float seconds) => Events.Add($"card:{title}");
        public void Hint(string text, float seconds) => Events.Add($"hint:{text}");
        public void Dip() => Events.Add("dip");
        public void Video(string file) => Events.Add($"video:{file}");
        public void Clock(float hour) => Events.Add($"clock:{hour}");
        public void Enlist(ScenarioSide side) => Events.Add($"enlist:{side}");
        public void Seat(string aircraft, float x, float y, float z, float heading, float speed) => Events.Add($"seat:{aircraft}");
        public void Leave() => Events.Add("leave");
        public void Orders(string unit, string order, string target, float x, float z, float radius) => Events.Add($"orders:{unit}:{order}");
        public void Reply(string prompt, string peacemaker, string profiteer, float timeout) => Events.Add($"reply:{prompt}");
        public void Music(string file, float volume, bool loop) => Events.Add($"music:{file}:{loop}");
        public void Remember(string flag) => Remembered.Add(flag);
        public void Finish() { FinishCalls++; Events.Add("finish"); }
        public void Objectives(ActionKind verb, string[] names) => Events.Add($"obj:{verb}:{string.Join(",", names)}");
        public void Countdown(string label, float seconds)
        {
            ActiveCountdownLabel = label;
            Events.Add(label == null ? "countdown:stop" : $"countdown:{label}");
        }
    }

    private sealed class MockScenarioWorld : IScenarioWorld
    {
        public readonly HashSet<string> DestroyedUnits = new HashSet<string>(StringComparer.Ordinal);
        public readonly Dictionary<string, float> UnitHealth = new Dictionary<string, float>(StringComparer.Ordinal);
        public float Height { get; set; } = 1000f;
        public bool NearResult { get; set; }

        public bool Destroyed(string unit) => DestroyedUnits.Contains(unit);
        public float Health(string unit) => UnitHealth.TryGetValue(unit, out float h) ? h : -1f;
        public bool Near(float x, float z, float range) => NearResult;
    }

    public static void Run()
    {
        TestRunner.BeginSuite("8. Feature & GroundOps Domain Logic (Pure C#)");

        TestRunner.Run("GroundOpsMath: RotateStick, ClimbOutLimits, RunwayError, RefitSeconds & Landable", () =>
        {
            TestRunner.AssertNear(0f, GroundOpsMath.RotateStick(50f, 100f, 0f), 1e-5f, "below rotate threshold -> 0");
            TestRunner.AssertNear(1f, GroundOpsMath.RotateStick(110f, 100f, 0f), 1e-5f, "at/above force factor -> 1");
            TestRunner.AssertNear(0.5f, GroundOpsMath.RotateStick(80f, 100f, 8f), 1e-5f, "mid rotate proportional gain");
            TestRunner.AssertNear(0f, GroundOpsMath.RotateStick(80f, 100f, 12f), 1e-5f, "pitch above target clamps to 0");

            var state = new AircraftState { Pos = new Vec3(0f, 120f, 0f), RadarAlt = 30f };
            LimitContext noAir = GroundOpsMath.ClimbOutLimits(state, default, hasAir: false);
            TestRunner.AssertNear(90f, noAir.FloorY, 1e-4f, "ground floor without air context");
            TestRunner.AssertNear(GroundOpsMath.ClimbOutClearance, noAir.Clearance, 1e-4f, "climbout clearance");

            var highAir = new LimitContext { FloorY = 150f, CollisionBias = new Vec3(1f, 0f, 0f) };
            LimitContext withAir = GroundOpsMath.ClimbOutLimits(state, highAir, hasAir: true);
            TestRunner.AssertNear(150f, withAir.FloorY, 1e-4f, "air floor overrides lower ground");
            TestRunner.AssertNear(1f, withAir.CollisionBias.X, 1e-4f, "preserves collision bias");

            var nanAir = new LimitContext { FloorY = float.NaN };
            LimitContext fromNan = GroundOpsMath.ClimbOutLimits(state, nanAir, hasAir: true);
            TestRunner.AssertNear(90f, fromNan.FloorY, 1e-4f, "NaN air floor falls back to ground");

            var rwy = new RunwaySample
            {
                Start = new Vec3(0f, 0f, 0f),
                End = new Vec3(0f, 0f, 1000f),
                Width = 30f,
                Length = 1000f,
                Takeoff = true,
            };
            GroundOpsMath.RunwayError(new Vec3(15f, 0f, 200f), Vec3.Forward, rwy, reverse: false, out float hdg, out float lat);
            TestRunner.AssertNear(0f, hdg, 1e-3f, "aligned heading error 0");
            TestRunner.AssertNear(15f, lat, 1e-3f, "lateral offset right of forward runway is +15");
            GroundOpsMath.RunwayError(new Vec3(0f, 0f, 200f), Vec3.Forward, rwy, reverse: true, out float revHdg, out _);
            TestRunner.AssertNear(180f, Math.Abs(revHdg), 1e-3f, "reversed runway yields 180 deg heading error");

            TestRunner.AssertNear(GroundOpsMath.RefitBaseSeconds, GroundOpsMath.RefitSeconds(1.5f, 2f), 1e-4f, "clamps excess fuel/ammo to base refit");
            TestRunner.AssertNear(150f, GroundOpsMath.RefitSeconds(-0.5f, -1f), 1e-4f, "clamps negative fuel/ammo to max refit");
            TestRunner.AssertNear(90f, GroundOpsMath.RefitSeconds(0.5f, 0.5f), 1e-4f, "half fuel+ammo refit time");

            TestRunner.Assert(GroundOpsMath.Landable(true, 1f), "flat dry land is landable");
            TestRunner.Assert(!GroundOpsMath.Landable(false, 1f), "water is not landable");
            TestRunner.Assert(!GroundOpsMath.Landable(true, 0.90f), "steep slope (>15 deg) is not landable");
        });

        TestRunner.Run("GroundOpsMath: Runway query sizing, validation & path projection", () =>
        {
            TestRunner.AssertNear(40f, GroundOpsMath.FollowDistance(20f), 1e-4f, "follow gap minimum floor");
            TestRunner.AssertNear(60f, GroundOpsMath.FollowDistance(50f), 1e-4f, "follow gap extends with length");
            TestRunner.AssertNear(150f, GroundOpsMath.OrbitSpeed(100f, 180f), 1e-4f, "orbit speed >= 1.5 * minSpeed");
            TestRunner.AssertNear(0f, GroundOpsMath.MinRunwaySize(true, 22f, 800f, recheck: true), 1e-4f, "vertical recheck min runway 0");
            TestRunner.AssertNear(22f, GroundOpsMath.MinRunwaySize(true, 22f, 800f, recheck: false), 1e-4f, "vertical initial min runway = aircraft length");
            TestRunner.AssertNear(800f, GroundOpsMath.MinRunwaySize(false, 22f, 800f), 1e-4f, "fixed wing min runway = takeoff distance");
            TestRunner.AssertNear(0f, GroundOpsMath.LandingSpeedForQuery(true, 65f), 1e-4f, "vertical query speed 0");
            TestRunner.Assert(!GroundOpsMath.IsValidRunwaySpan(float.NaN), "NaN runway invalid");
            TestRunner.Assert(!GroundOpsMath.IsValidRunwaySpan(149f), "< 150m runway invalid");
            TestRunner.Assert(GroundOpsMath.IsValidRunwaySpan(150f) && GroundOpsMath.IsValidRunwaySpan(6000f), "exact boundary spans valid");
            TestRunner.Assert(!GroundOpsMath.IsValidRunwaySpan(6001f), "> 6000m runway invalid");

            Vec3[] path = { new Vec3(0f, 0f, 0f), new Vec3(0f, 0f, 100f), new Vec3(100f, 0f, 100f) };
            TestRunner.AssertNear(1f, GroundOpsMath.AlongSegment(Vec3.Zero, Vec3.Zero, new Vec3(5f, 0f, 0f)), 1e-4f, "degenerate segment returns 1");
            TestRunner.AssertNear(0.5f, GroundOpsMath.AlongSegment(path[0], path[1], new Vec3(10f, 0f, 50f)), 1e-4f, "projection ratio");
            TestRunner.AssertNear(10f, GroundOpsMath.SegmentDistance(path, 0, new Vec3(10f, 0f, 50f)), 1e-4f, "segment distance");
            Vec3 walked = GroundOpsMath.WalkPath(path, 0, path[0], 150f, extendEnd: false);
            TestRunner.AssertNear(50f, walked.X, 1e-3f, "walked onto second leg X");
            TestRunner.AssertNear(100f, walked.Z, 1e-3f, "walked onto second leg Z");
            Vec3 extended = GroundOpsMath.WalkPath(path, 0, path[0], 250f, extendEnd: true);
            TestRunner.AssertNear(150f, extended.X, 1e-3f, "extendEnd projects beyond final node");
        });

        TestRunner.Run("GarrisonMath: allocation clamping, deterministic shuffle, surrender & spatial bounds", () =>
        {
            TestRunner.Assert(GarrisonMath.IsCriticalName("Main_Hangar_01"), "critical hangar match");
            TestRunner.Assert(!GarrisonMath.IsCriticalName("SuburbanHouse"), "non-critical building");
            TestRunner.Assert(!GarrisonMath.IsCriticalName(null), "null building name safe");

            TestRunner.AssertNear(GarrisonMath.MinZoneSearchRadius, GarrisonMath.ZoneSearchRadius(200f), 1e-4f, "zone search radius floored");
            TestRunner.AssertNear(1150f, GarrisonMath.ZoneSearchRadius(1000f), 1e-4f, "zone search radius scaled");
            TestRunner.AssertNear(GarrisonMath.MinOwnedAirbaseRadius, GarrisonMath.OwnedAirbaseSearchRadius(100f), 1e-4f, "owned airbase radius floored");

            int wanted = GarrisonMath.ComputeFortifyAllocation(99, currentZoneDefenses: 3, maxPerZone: 5, out int syncMax, out int targetZone);
            TestRunner.AssertEqual(5, wanted, "fortify wanted clamped to maxPerZone");
            TestRunner.AssertEqual(GarrisonMath.MaxFortifySync, syncMax, "syncMax capped at MaxFortifySync");
            TestRunner.AssertEqual(5, targetZone, "targetZone capped at maxPerZone");
            TestRunner.AssertEqual(5, GarrisonMath.ComputeFortifyTargetCount(3, wanted: 4, placed: 1, maxPerZone: 5), "target count clamps to maxPerZone");

            TestRunner.AssertEqual(2, GarrisonMath.ComputeCaptureAllocation(4, maxPerZone: 5, currentTotalDefenses: 18, maxTotalDefenses: 20), "capture alloc bounded by global cap");
            TestRunner.AssertEqual(0, GarrisonMath.ComputeCaptureAllocation(4, maxPerZone: 5, currentTotalDefenses: 25, maxTotalDefenses: 20), "over global cap yields 0");

            uint seedA = GarrisonMath.ComputeCaptureSeed("Airbase_Alpha", 1, 2);
            uint seedB = GarrisonMath.ComputeCaptureSeed("Airbase_Alpha", 1, 2);
            uint seedC = GarrisonMath.ComputeCaptureSeed("Airbase_Alpha", 1, 3);
            TestRunner.AssertEqual(seedA, seedB, "deterministic capture seed");
            TestRunner.Assert(seedA != seedC, "generation perturbs seed");

            var listA = new List<int> { 1, 2, 3, 4, 5, 6, 7, 8 };
            var listB = new List<int> { 1, 2, 3, 4, 5, 6, 7, 8 };
            GarrisonMath.Shuffle(listA, 0u);
            GarrisonMath.Shuffle(listB, 0u);
            for (int i = 0; i < listA.Count; i++) TestRunner.AssertEqual(listA[i], listB[i], $"seed=0 deterministic shuffle [{i}]");

            TestRunner.Assert(GarrisonMath.IsZonePinnedAtFloor(0.2f, 0.21f), "within FloorPinMargin is pinned");
            TestRunner.Assert(!GarrisonMath.IsZonePinnedAtFloor(0f, 0f), "zero floor never pinned");
            TestRunner.Assert(GarrisonMath.IsPocketOverwhelmed(1.5f, 3.0f), "2x enemy strength >= 2 overwhelms");
            TestRunner.Assert(!GarrisonMath.IsPocketOverwhelmed(0.5f, 1.5f), "below PocketMinEnemyStrength does not overwhelm");

            float timer = GarrisonMath.AdvanceSurrenderTimer(10f, isolatedValid: true, overwhelmed: true, stepSeconds: 15f, out bool surrendered);
            TestRunner.Assert(surrendered && timer >= GarrisonMath.SurrenderSecondsThreshold, "surrender latches at threshold");
            float resetTimer = GarrisonMath.AdvanceSurrenderTimer(timer, isolatedValid: false, overwhelmed: true, stepSeconds: 2f, out bool resetSurr);
            TestRunner.Assert(!resetSurr && resetTimer == 0f, "losing isolation resets surrender timer");

            TestRunner.AssertNear(100f, GarrisonMath.AdjustBreachCompletion(100f, 0f, 1f, 2f), 1e-4f, "no suppression -> no speedup");
            TestRunner.AssertNear(98f, GarrisonMath.AdjustBreachCompletion(100f, 1f, 2f, 2f), 1e-4f, "suppression speeds breach completion");

            TestRunner.Assert(GarrisonMath.CanHoldForRespawn(true, true, true, 1, true, false, false, false), "eligible for respawn hold");
            TestRunner.Assert(!GarrisonMath.CanHoldForRespawn(true, true, true, GarrisonMath.MaxNestSpawns, true, false, false, false), "max spawns blocks respawn");
            TestRunner.Assert(!GarrisonMath.CanHoldForRespawn(true, true, true, 0, true, false, true, false), "nearby enemy blocks respawn");

            TestRunner.Assert(GarrisonMath.IsCandidateInRange(500f, 0f, 400f, 0f, 450f, 8f, 4f, 8f), "valid candidate shell in range");
            TestRunner.Assert(!GarrisonMath.IsCandidateInRange(500f, 0f, 460f, 0f, 450f, 8f, 4f, 8f), "center outside radius rejected");
            TestRunner.Assert(!GarrisonMath.IsCandidateInRange(0f, 0f, 0f, 0f, 450f, 5f, 4f, 8f), "narrow shell rejected");
            TestRunner.AssertEqual(2, GarrisonMath.BestTierInRange(1, 2, 3f, 4f, 25f), "higher tier inside radiusSq wins");
            TestRunner.AssertEqual(1, GarrisonMath.BestTierInRange(1, 3, 4f, 4f, 25f), "candidate outside radiusSq ignored");

            GarrisonMath.BuildDefenseNameParts("ROOF:", "NORTH", hasAirbase: true, 42, 3, 1, 2, "TAG", out string head, out string tail);
            TestRunner.AssertEqual("ROOF:NORTH:3:1", head, "airbase defense head");
            TestRunner.AssertEqual(":t2", tail, "airbase defense tail");
            TestRunner.AssertEqual("ROOF:NORTH:3:1r1:t2", GarrisonMath.BuildRespawnName(head, 1, tail), "respawn name");
            TestRunner.AssertEqual(", 3 rejected (1 no roof fit, 2 occupied)", GarrisonMath.FormatRejectionSummary(1, 2, 0), "rejection summary");

            long cellA = GarrisonMath.ShellCellKey(-1, 5);
            long cellB = GarrisonMath.ShellCellKey(-1, -5);
            long cellC = GarrisonMath.ShellCellKey(1, -5);
            TestRunner.Assert(cellA != cellB && cellB != cellC, "negative grid cell keys do not collide");
        });

        TestRunner.Run("PersonnelDecisions: PilotCareerRules, SarDecisionRules, TakeoverRules & PortraitFramingMath", () =>
        {
            var perks = new List<PilotPerk>();
            AwardOutcome noPromo = PilotCareerRules.ApplyAward(0, perks, 50, fastLearner: true, _ => 0, out int xp1);
            TestRunner.AssertEqual(75, noPromo.AppliedXp, "fastLearner 1.5x rounded XP");
            TestRunner.AssertEqual(75, xp1, "nextXp updated");
            TestRunner.Assert(!noPromo.Promoted && perks.Count == 0, "below Wingman threshold does not promote");

            AwardOutcome promo = PilotCareerRules.ApplyAward(xp1, perks, 100, fastLearner: false, _ => 0, out int xp2);
            TestRunner.Assert(promo.Promoted && promo.NewRank == WingRank.Wingman, "crosses 120 XP -> Wingman");
            TestRunner.AssertEqual(1, promo.NewPerkCount, "grants 1 perk at Wingman");
            TestRunner.Assert(xp2 == 175 && promo.GainedSummary.Contains("TOUGHNESS"), "summary names granted perk");

            bool[] free = { false, true, true };
            int[] xps = { 500, 100, 300 };
            TestRunner.AssertEqual(2, PilotCareerRules.PickUpcomingIndex(0, 3, i => free[i], i => xps[i]), "busy selected picks highest-XP free pilot");
            TestRunner.AssertEqual(1, PilotCareerRules.PickUpcomingIndex(1, 3, i => free[i], i => xps[i]), "keeps free selectedIndex");
            TestRunner.Assert(PilotCareerRules.CompareByXp(100, 1, 100, 2) < 0, "equal XP tie-breaks by lower index");

            TestRunner.AssertEqual("01:05", SarDecisionRules.FormatCountdown(64.1f), "FormatCountdown rounds up seconds");
            TestRunner.AssertEqual(SquadronWords.NoFunds,
                SarDecisionRules.LocalRecoveryRefusal(false, PilotRecoveryStatus.Downed, true, false, false, false, true, 5f, false, 10f),
                "missing player refuses paid local SAR");
            TestRunner.Assert(
                SarDecisionRules.LocalRecoveryRefusal(false, PilotRecoveryStatus.Downed, true, false, false, false, true, 5f, true, 5f) == null,
                "valid local SAR returns null refusal");
            TestRunner.Assert(SarDecisionRules.TryRollEscape(true, 0.59f, 100f, out float escAt) && Math.Abs(escAt - (100f + PilotPerks.EscapeDelay)) < 1e-3f,
                "commando roll < 0.60 schedules escape");
            TestRunner.Assert(!SarDecisionRules.TryRollEscape(true, 0.61f, 100f, out float failAt) && float.IsPositiveInfinity(failAt),
                "commando roll >= 0.60 fails escape");

            TestRunner.Assert(TakeoverRules.IsCandidate(true, false, false, false, true, false), "valid takeover candidate");
            TestRunner.Assert(!TakeoverRules.IsCandidate(true, false, true, false, true, false), "onGround excluded from takeover");
            TestRunner.AssertEqual("THREE", TakeoverRules.Callsign(3), "wing callsign 3");
            TestRunner.AssertEqual("#5", TakeoverRules.Callsign(5), "wing callsign >4");
            PortraitFramingMath.CropScaleOffset(200, 100, 100, 100, out float sx, out float sy, out float ox, out float oy);
            TestRunner.AssertNear(0.5f, sx, 1e-4f, "wide source crops scaleX=0.5");
            TestRunner.AssertNear(1f, sy, 1e-4f, "wide source keeps scaleY=1");
            TestRunner.AssertNear(0.25f, ox, 1e-4f, "wide source centers offsetX=0.25");
            TestRunner.AssertNear(0f, oy, 1e-4f, "wide source offsetY=0");
        });

        TestRunner.Run("WingServiceDecisions & EmblemDesign: recruitment, tactics, doctrine scope & heraldry", () =>
        {
            TestRunner.AssertEqual("the wing is full",
                WingRecruitRules.Refusal(true, true, 3, 1, 4, true, false, true, false, true, 100f, 10f, true),
                "pending + members at cap blocks recruit");
            TestRunner.Assert(
                WingRecruitRules.Refusal(true, true, 2, 1, 4, true, false, true, false, true, 100f, 10f, true) == null,
                "all recruit rules satisfied -> null");

            WingTacticsMath.ClosingAndAspect(new Vec3(0f, 0f, 1000f), new Vec3(0f, 0f, 200f), new Vec3(0f, 0f, -200f), out float closing, out float aspect);
            TestRunner.AssertNear(400f, closing, 1e-3f, "head-on closing speed 400");
            TestRunner.AssertNear(0f, aspect, 1e-3f, "head-on aspect 0 deg");
            WingTacticsMath.ClosingAndAspect(new Vec3(0f, 0f, 1000f), Vec3.Zero, Vec3.Zero, out _, out float staticAspect);
            TestRunner.AssertNear(180f, staticAspect, 1e-3f, "zero target velocity aspect 180");

            TestRunner.AssertEqual(TacticalExitReason.Winchester, WingTacticsMath.MapToExit(WingTacticsMath.MapFromExit(TacticalExitReason.Winchester)),
                "exit/transition round-trip");
            TestRunner.AssertEqual("still under the canopy", WingDutyRules.RescueBlockReason(false, 10f, 5f), "canopy check blocks rescue");
            TestRunner.Assert(WingDutyRules.IsSimulationGap(10.0, 9.5, 0.02f, 0.5f), "backwards clock is simulation gap");
            TestRunner.AssertEqual(-1, WingDutyRules.CollisionRank(engaged: true, landing: false, seat: 2), "engaged drops collision priority");

            var roster = new ElementRoster();
            roster.Add(10u);
            roster.Add(20u);
            roster.Add(30u);
            ScopeTarget detached = roster.Resolve(new WingScope { Kind = ScopeKind.Members, Members = new[] { 20u } });
            TestRunner.AssertEqual(1, detached.Element, "member 20 detached into element 1");
            var elemSettings = new ElementSettings();
            elemSettings.SetDoctrine(1, WingDoctrine.Escort);
            WingDoctrine rootDoc = WingDoctrine.Sweep;
            WingDoctrine custom = WingDoctrine.Reserve;
            WingDoctrineScope.ApplyProfileToElements(roster, elemSettings, rootDoc, element: -1, custom);
            TestRunner.AssertEqual(custom, elemSettings.DoctrineOf(1, rootDoc), "element=-1 updates overridden element");
            roster.Resolve(new WingScope { Kind = ScopeKind.Members, Members = new[] { 30u } });
            elemSettings.Forget(2);
            WingDoctrineScope.ApplyProfileToElements(roster, elemSettings, rootDoc, element: 0, custom);
            TestRunner.AssertEqual(rootDoc, elemSettings.DoctrineOf(2, rootDoc), "element=0 syncs unoverridden element to root");

            var emblem = new EmblemDesign(-1, EmblemDesign.DivisionCount + 2, 13, 1, 3, 1, 0, 107);
            TestRunner.AssertEqual(EmblemDesign.ShapeCount - 1, emblem.Shape, "negative shape wraps cleanly");
            TestRunner.AssertEqual(2, emblem.Division, "overflow division wraps cleanly");
            TestRunner.AssertEqual(7, emblem.Number, "overflow number wraps cleanly");
            string encoded = emblem.Encode();
            TestRunner.Assert(EmblemDesign.TryParse(encoded, out EmblemDesign parsed) && parsed == emblem, "EmblemDesign encode/parse round-trip");
            TestRunner.Assert(!EmblemDesign.TryParse("0.0.0.0.0.0.0.100", out _), "out-of-range layer fails TryParse");
            TestRunner.Assert(!EmblemDesign.TryParse("1.2.3", out _), "short token list fails TryParse");
            TestRunner.Assert(EmblemDesign.Hostile("ace-1") == EmblemDesign.Hostile("ace-1"), "Hostile emblem deterministic per identity");
            Rgba lowVis = EmblemDesign.Paint(1, EmblemFinish.LowVis);
            TestRunner.AssertNear(lowVis.R, lowVis.G, 1e-5f, "LowVis paint desaturates RGB");
            TestRunner.Assert(emblem.Blazon().Contains("PLAYING CARDS") && !emblem.Blazon().Contains("A PLAYING CARDS"),
                "plural charge omits singular article in Blazon");
        });

        TestRunner.Run("ScenarioParser & ScenarioRunner: script validation, luck, wait/flag/reply & save-resume", () =>
        {
            string script = @"
scenario op-test
title ""Operation Test""
base ""Base Mission""
cast lead command ""OVERLORD"" ""Command""
about
| Line one.
| Line two.
unit wing-1 like Viper at 100 200 300 heading=90 speed=180 side=bdf
objective obj-1 bdf ""Clear Zone"" destroy radar-1 radar-2 need=50%
then start obj-2
beat intro when start
say lead ""All units, check in.""
wait 2
flag ready
beat reply-beat when flag ready
reply choice-1 ""Report posture"" peacemaker=""Hold fire."" profiteer=""Weapons free."" as=lead timeout=10
beat done-beat when time 5 if=ready
finish
";
            ScenarioDef def = ScenarioParser.Parse("op-test.scenario", script);
            TestRunner.AssertEqual(0, def.Errors.Count, "valid scenario parses with 0 errors: " + string.Join("; ", def.Errors));
            TestRunner.AssertEqual("op-test", def.Id, "scenario id");
            TestRunner.AssertEqual("Line one. Line two.", def.About, "about multi-line merge");
            TestRunner.AssertNear(0.5f, def.Objectives[0].Percent, 1e-4f, "need=50% parsed");
            TestRunner.AssertEqual(3, def.Beats.Count, "3 beats parsed");
            TestRunner.AssertEqual("ready", def.Beats[2].If, "beat if=ready parsed");

            ScenarioDef badDef = ScenarioParser.Parse("bad.scenario", "beat empty when start\nsay nobody \"hi\"\nunit u1 like X at 1 2");
            TestRunner.Assert(badDef.Errors.Count >= 4, "invalid script reports missing headers, bad cast, empty beat, malformed unit");

            string luckScript = @"
scenario luck-test
title ""Luck Test""
base ""Base""
luck 2
cast lead command ""OVERLORD""
beat intro when start
say lead ""Go.""
wait 2
flag armed
beat hit when flag armed
reply q1 ""Engage?"" peacemaker=""Hold."" profiteer=""Strike!"" as=lead timeout=10
finish
";
            ScenarioDef luckDef = ScenarioParser.Parse("luck.scenario", luckScript);
            TestRunner.AssertEqual(0, luckDef.Errors.Count, "luck script clean");

            var stage = new MockScenarioStage();
            var world = new MockScenarioWorld();
            var runner = new ScenarioRunner(luckDef, stage) { World = world, Side = ScenarioSide.Bdf };

            TestRunner.Assert(runner.SpendLuck(), "first SpendLuck succeeds");
            TestRunner.Assert(runner.Flags.Contains("luck-1") && !runner.Flags.Contains("luck-out"), "luck-1 flag set");
            TestRunner.Assert(runner.SpendLuck() && runner.Flags.Contains("luck-out"), "second SpendLuck sets luck-out");
            TestRunner.Assert(!runner.SpendLuck(), "third SpendLuck exhausted -> false");

            runner.Raise(TriggerKind.Start);
            runner.Tick(0f);
            TestRunner.Assert(stage.Events.Contains("say:lead:Go."), "start beat executes Say action");
            TestRunner.Assert(!runner.Flags.Contains("armed"), "say hold blocks subsequent actions");

            runner.Tick(3f);
            TestRunner.Assert(!runner.Flags.Contains("armed"), "wait 2 holds flag until t=5");

            runner.Tick(5f);
            TestRunner.Assert(runner.Flags.Contains("armed"), "flag set once wait expires");
            TestRunner.Assert(!runner.Finished, "flag trigger fires on next Tick");

            runner.Tick(5.1f);
            TestRunner.Assert(runner.Finished && stage.FinishCalls == 1, "chained flag beat finishes scenario once");
            runner.Answer(peacemaker: true);
            TestRunner.Assert(runner.Flags.Contains("q1-peacemaker"), "reply answer records choice flag");
            TestRunner.Assert(stage.Remembered.Contains("peacemaker-1"), "reply answer remembers counter");

            ScenarioRunner.Saved saved = runner.Save();
            var resumed = new ScenarioRunner(luckDef, new MockScenarioStage());
            resumed.Resume(saved);
            TestRunner.Assert(resumed.Finished && resumed.LuckLeft == 0, "Resume restores Finished and LuckLeft");
            TestRunner.Assert(resumed.Flags.Contains("armed") && resumed.Flags.Contains("q1-peacemaker"), "Resume restores flags");
        });

        TestRunner.Run("Multiplayer Domain: StrokeCodec quantisation, delta encoding & simplification", () =>
        {
            TestRunner.AssertEqual(0, StrokeCodec.Quantise(float.NaN), "NaN quantises to 0");
            int qMax = (int)(StrokeCodec.WorldLimit / StrokeCodec.Quantum);
            TestRunner.AssertEqual(qMax, StrokeCodec.Quantise(StrokeCodec.WorldLimit * 2f), "upper quantise clamp");
            TestRunner.AssertEqual(-qMax, StrokeCodec.Quantise(-StrokeCodec.WorldLimit * 2f), "lower quantise clamp");

            int[] encoded = StrokeCodec.Encode(new[] { 0f, 0f, 1f, 1f, 100f, 200f });
            TestRunner.AssertEqual(4, encoded.Length, "deduplicates points within same quantum");
            TestRunner.Assert(StrokeCodec.Valid(encoded, 2, StrokeCodec.MaxPoints), "encoded stroke valid");
            TestRunner.Assert(!StrokeCodec.Valid(new[] { 1, 2, 3 }, 1, 10), "odd coordinate length invalid");
            TestRunner.Assert(!StrokeCodec.Valid(new[] { qMax + 1, 0 }, 1, 10), "out-of-world quantised coordinate invalid");

            int[] deltas = StrokeCodec.ToDeltas(encoded);
            int[] restored = StrokeCodec.FromDeltas(deltas);
            for (int i = 0; i < encoded.Length; i++) TestRunner.AssertEqual(encoded[i], restored[i], $"delta round-trip [{i}]");

            float[] dense = new float[500 * 2];
            for (int i = 0; i < 500; i++) { dense[i * 2] = i * 10f; dense[i * 2 + 1] = (i % 2) * 0.5f; }
            float[] simplified = StrokeCodec.Simplify(dense, 1f);
            TestRunner.Assert(simplified.Length / 2 <= StrokeCodec.MaxPoints && simplified.Length >= 4, "Simplify caps at MaxPoints");
        });

        TestRunner.Run("Multiplayer Domain: CommsAuthority routing/moderation & SessionPolicy ledgers/chunking", () =>
        {
            var auth = new CommsAuthority();
            var outbound = new List<CommsOutbound>();
            var alice = new CommsSender { Id = 1, Name = "  <Alice>\n1  ", Faction = 0, Moderator = false };
            var bob = new CommsSender { Id = 2, Name = "Bob", Faction = 0, Moderator = false };
            var host = new CommsSender { Id = 99, Name = "Host", Faction = 1, Moderator = true };

            auth.Handle(alice, new CommsIntent { Op = CommsOp.Place, Kind = (byte)CommsItemKind.Sticker, Points = StrokeCodec.Point(0, 0) }, 1f, outbound);
            TestRunner.Assert(outbound[0].Envelope.Text.Contains("REMOVED"), "stickers rejected");
            outbound.Clear();

            auth.Handle(alice, new CommsIntent { Op = CommsOp.Roll }, 1f, outbound);
            TestRunner.Assert(outbound[0].Envelope.Text.Contains("REMOVED"), "games/polls rejected");
            outbound.Clear();

            auth.Handle(alice, new CommsIntent
            {
                Op = CommsOp.Place,
                Channel = CommsChannel.Team,
                Kind = (byte)CommsItemKind.Label,
                Points = StrokeCodec.Point(1000f, 2000f),
                Text = "  sam   site <x>  "
            }, 2f, outbound);
            TestRunner.AssertEqual(1, outbound.Count, "label broadcast produced");
            CommsOutbound itemOut = outbound[0];
            TestRunner.AssertEqual("ALICE 1", itemOut.Envelope.AuthorName, "sender name strips <>/controls & uppercases");
            TestRunner.AssertEqual("SAM SITE X", itemOut.Envelope.Text, "label cleaned & uppercased");
            TestRunner.Assert(itemOut.Reaches(bob.Id, bob.Faction) && !itemOut.Reaches(host.Id, host.Faction), "team item reaches ally only");
            uint labelId = itemOut.Envelope.Id;
            outbound.Clear();

            auth.Handle(bob, new CommsIntent { Op = CommsOp.Erase, Target = labelId }, 3f, outbound);
            TestRunner.AssertEqual(CommsEvent.Notice, outbound[0].Envelope.Event, "unauthorized erase refused");
            outbound.Clear();

            auth.Handle(bob, new CommsIntent { Op = CommsOp.ClearAll }, 3.1f, outbound);
            TestRunner.AssertEqual(CommsEvent.Notice, outbound[0].Envelope.Event, "non-moderator ClearAll refused");
            outbound.Clear();

            auth.Handle(host, new CommsIntent { Op = CommsOp.Erase, Target = labelId }, 3.2f, outbound);
            TestRunner.AssertEqual(CommsEvent.Remove, outbound[0].Envelope.Event, "moderator erase removes item");
            outbound.Clear();

            auth.Handle(bob, new CommsIntent { Op = CommsOp.Sync }, 10f, outbound);
            TestRunner.AssertEqual(CommsEvent.Reset, outbound[0].Envelope.Event, "initial sync resets client board");
            outbound.Clear();
            auth.Handle(bob, new CommsIntent { Op = CommsOp.Sync }, 12f, outbound);
            TestRunner.Assert((outbound[0].Envelope.Flags & CommsFlags.Retry) != 0, "immediate re-sync returns Retry flag");
            outbound.Clear();

            auth.Rules.AllowDrawing = false;
            auth.Handle(alice, new CommsIntent
            {
                Op = CommsOp.Place,
                Channel = CommsChannel.Team,
                Kind = (byte)CommsItemKind.Stroke,
                Points = StrokeCodec.Encode(new[] { 0f, 0f, 100f, 100f })
            }, 20f, outbound);
            TestRunner.AssertEqual("HOST HAS DRAWING OFF", outbound[0].Envelope.Text, "AllowDrawing=false enforced");
            outbound.Clear();

            var store = new Dictionary<string, string>(StringComparer.Ordinal) { ["A/k1"] = "1", ["A/k2"] = "2" };
            var ledger = new HostValueLedger();
            TestRunner.Assert(ledger.Apply("A/k1", "99", k => store.TryGetValue(k, out string v) ? v : null, (k, v) => store[k] = v), "applies changed host value");
            TestRunner.Assert(!ledger.Apply("A/k1", "99", k => store[k], (k, v) => store[k] = v), "redundant host value is no-op");
            TestRunner.Assert(!ledger.Apply("Missing/k", "1", k => store.TryGetValue(k, out string v) ? v : null, (k, v) => store[k] = v), "missing key ignored");
            TestRunner.AssertEqual("99", store["A/k1"], "store updated");
            ledger.Restore((k, v) => store[k] = v);
            TestRunner.AssertEqual("1", store["A/k1"], "ledger Restore reverts to original");

            var entries = new List<KeyValuePair<string, string>>();
            for (int i = 0; i < HostValueChunks.MaximumEntries + 3; i++)
                entries.Add(new KeyValuePair<string, string>($"k{i}", $"v{i}"));
            entries.Add(new KeyValuePair<string, string>(new string('x', HostValueChunks.MaximumKeyLength + 1), "bad"));
            var chunks = HostValueChunks.Split(entries);
            TestRunner.AssertEqual(2, chunks.Count, "splits into 24 + 3 chunks while dropping oversized key");
            TestRunner.AssertEqual(HostValueChunks.MaximumEntries, chunks[0].Key.Length, "first chunk full");
            TestRunner.AssertEqual(3, chunks[1].Key.Length, "second chunk remainder");

            TestRunner.Assert(SpawnPriorityPolicy.CanEvict(true, true, false, true), "evicts close non-wing AI for player");
            TestRunner.Assert(!SpawnPriorityPolicy.CanEvict(true, true, true, true), "never evicts wing member");
            TestRunner.Assert(!SpawnPriorityPolicy.CanEvict(false, true, false, true), "never evicts without player request");
        });

        TestRunner.Run("CompactMeshCodec & EmblemMarks EAR2/EAR3: quantized mesh and delta-SDF decoding", () =>
        {
            // Half-float special & normal values
            TestRunner.AssertNear(0f, CompactMeshCodec.HalfToSingle(0x0000), 1e-7f, "f16 +0");
            TestRunner.AssertNear(1f, CompactMeshCodec.HalfToSingle(0x3C00), 1e-7f, "f16 1.0");
            TestRunner.AssertNear(-2f, CompactMeshCodec.HalfToSingle(0xC000), 1e-7f, "f16 -2.0");
            TestRunner.AssertNear(0.5f, CompactMeshCodec.HalfToSingle(0x3800), 1e-7f, "f16 0.5");
            TestRunner.AssertNear(6.103515625e-5f, CompactMeshCodec.HalfToSingle(0x0400), 1e-8f, "f16 min normal");
            TestRunner.AssertNear(5.960464478e-8f, CompactMeshCodec.HalfToSingle(0x0001), 1e-10f, "f16 min subnormal");

            // Positions, octahedral normals (both hemispheres), UVs, and zigzag delta varint indices
            using (var ms = new MemoryStream())
            {
                using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
                {
                    // 2 positions: min=(-1,-2,-3), span=(2,4,6) -> q=(0,65535) gives (-1,-2,-3) and (1,2,3)
                    w.Write((ushort)0); w.Write((ushort)65535);
                    w.Write((ushort)0); w.Write((ushort)65535);
                    w.Write((ushort)0); w.Write((ushort)65535);
                    // 2 octahedral normals: (0,0)->(0,0,+1) and (127,0)->(+1,0,0), plus negative z test via (-127,-127)->(0,0,-1)
                    w.Write((sbyte)0); w.Write((sbyte)127); w.Write((sbyte)-127);
                    w.Write((sbyte)0); w.Write((sbyte)0); w.Write((sbyte)-127);
                    // 2 f16 UVs: (0.5, 1.0) and (0.0, -2.0)
                    w.Write((ushort)0x3800); w.Write((ushort)0x0000);
                    w.Write((ushort)0x3C00); w.Write((ushort)0xC000);
                    // Delta indices: [0, 300, 299, 298, 50000, 1]
                    int[] expectedIdx = { 0, 300, 299, 298, 50000, 1 };
                    int prev = 0;
                    foreach (int idx in expectedIdx)
                    {
                        int d = idx - prev;
                        prev = idx;
                        uint zz = (uint)((d << 1) ^ (d >> 31));
                        while (zz >= 0x80) { w.Write((byte)((zz & 0x7F) | 0x80)); zz >>= 7; }
                        w.Write((byte)zz);
                    }
                }
                ms.Position = 0;
                using var r = new BinaryReader(ms);
                CompactMeshCodec.ReadQuantizedPositions(r, 2, -1f, -2f, -3f, 2f, 4f, 6f, out float[] px, out float[] py, out float[] pz);
                TestRunner.AssertNear(-1f, px[0], 1e-4f, "qpos[0].x");
                TestRunner.AssertNear(1f, px[1], 1e-4f, "qpos[1].x");
                TestRunner.AssertNear(2f, py[1], 1e-4f, "qpos[1].y");
                TestRunner.AssertNear(3f, pz[1], 1e-4f, "qpos[1].z");

                CompactMeshCodec.ReadOctNormals(r, 3, out float[] nx, out float[] ny, out float[] nz);
                TestRunner.AssertNear(1f, nz[0], 1e-3f, "oct +Z");
                TestRunner.AssertNear(1f, nx[1], 1e-3f, "oct +X");
                TestRunner.AssertNear(-1f, nz[2], 1e-3f, "oct -Z hemisphere fold");

                CompactMeshCodec.ReadHalfUvs(r, 2, out float[] u, out float[] v);
                TestRunner.AssertNear(0.5f, u[0], 1e-4f, "uv[0].u");
                TestRunner.AssertNear(1f, v[0], 1e-4f, "uv[0].v");
                TestRunner.AssertNear(-2f, v[1], 1e-4f, "uv[1].v");

                int[] gotIdx = CompactMeshCodec.ReadDeltaIndices(r, 6);
                int[] wantIdx = { 0, 300, 299, 298, 50000, 1 };
                for (int i = 0; i < wantIdx.Length; i++) TestRunner.AssertEqual(wantIdx[i], gotIdx[i], $"deltaIdx[{i}]");
            }

            // EmblemMarks EAR3 (128x128 row H-delta raw deflate) vs EAR2 parity
            const int cells = 64;
            byte[] rawPlanes = new byte[4 * cells * cells];
            for (int p = 0; p < 4; p++)
                for (int y = 0; y < cells; y++)
                    for (int x = 0; x < cells; x++)
                        rawPlanes[(p * cells + y) * cells + x] = (byte)(128 + p * 4 + (x % 9) - 4);
            byte[] deltaPlanes = (byte[])rawPlanes.Clone();
            for (int row = 0; row < 4 * cells; row++)
            {
                int start = row * cells;
                for (int col = cells - 1; col >= 1; col--)
                    deltaPlanes[start + col] = unchecked((byte)(rawPlanes[start + col] - rawPlanes[start + col - 1]));
            }
            byte[] MakeEar(byte verChar, byte[] payload)
            {
                byte[] deflated;
                using (var comp = new MemoryStream())
                {
                    using (var ds = new DeflateStream(comp, CompressionLevel.Optimal, leaveOpen: true))
                        ds.Write(payload, 0, payload.Length);
                    deflated = comp.ToArray();
                }
                using var outMs = new MemoryStream();
                using var bw = new BinaryWriter(outMs);
                bw.Write(new byte[] { (byte)'E', (byte)'A', (byte)'R', verChar, 1, (byte)(cells & 0xFF), (byte)(cells >> 8) });
                bw.Write(7 + 8);
                bw.Write(deflated.Length);
                bw.Write(deflated);
                return outMs.ToArray();
            }

            byte[] ear2 = MakeEar((byte)'2', rawPlanes);
            byte[] ear3 = MakeEar((byte)'3', deltaPlanes);
            EmblemMarks.Reset();
            EmblemMarks.Source = () => ear2;
            EmblemMarks.Sample(0, 0.1f, -0.2f, out float f2, out float g2, out float r2, out float l2);
            EmblemMarks.Reset();
            EmblemMarks.Source = () => ear3;
            EmblemMarks.Sample(0, 0.1f, -0.2f, out float f3, out float g3, out float r3, out float l3);
            EmblemMarks.Reset();
            EmblemMarks.Source = null;
            TestRunner.AssertNear(f2, f3, 1e-6f, "EAR3 figure matches EAR2 exactly");
            TestRunner.AssertNear(g2, g3, 1e-6f, "EAR3 gold matches EAR2 exactly");
            TestRunner.AssertNear(r2, r3, 1e-6f, "EAR3 red matches EAR2 exactly");
            TestRunner.AssertNear(l2, l3, 1e-6f, "EAR3 line matches EAR2 exactly");
        });

        TestRunner.Run("AresRoute: waypoints replace, queue and cycle", () =>
        {
            var route = new AresRoute<int>();
            route.Add(1, false, false);
            route.Add(2, true, false);
            TestRunner.AssertEqual(1, route.Current, "a queued point waits");
            TestRunner.Assert(route.Advance() && route.Current == 2, "then comes the next one");
            TestRunner.Assert(!route.Advance() && route.Done && route.Current == 2, "a finished route stays on its last point");
            route.Add(3, true, false);
            TestRunner.Assert(!route.Done && route.Current == 3, "queueing on a finished route goes on");
            route.Add(4, true, true);
            route.Advance();
            TestRunner.Assert(route.Advance() && route.Current == 1, "a cycling route starts over");
            route.Add(5, false, false);
            TestRunner.Assert(route.Count == 1 && route.Current == 5 && !route.Cycles, "a plain order drops the old route");
        });

        TestRunner.Run("AresMath.StrikeDropProfile: nuclear airbursts, ballistic fuse, cruise dive & standard drop", () =>
        {
            AresDropProfile nuke250 = AresMath.StrikeDropProfile(true, 16f, 500f, false, 0f, false);
            TestRunner.Assert(!nuke250.PreArm, "250kt bomb lets OpticalSeekerBomb arm after armDelay for native airburst");
            TestRunner.Assert(nuke250.SpawnHeightM > 3000f, $"250kt spawn height must exceed 16s fall + 500m fuse (got {nuke250.SpawnHeightM})");
            TestRunner.Assert(nuke250.DownwardSpeedMps <= 15f, "250kt drops slowly so fall time exceeds armDelay");
            TestRunner.AssertEqual(0f, nuke250.CustomAirburstHeightM, "250kt uses native altitudeFuseHeight");

            AresDropProfile nuke1kt = AresMath.StrikeDropProfile(true, 8f, 150f, false, 0f, false);
            TestRunner.Assert(!nuke1kt.PreArm, "1.5kt bomb lets OpticalSeekerBomb arm natively");
            TestRunner.Assert(nuke1kt.SpawnHeightM >= 1800f, $"1.5kt spawn height >= 1800m (got {nuke1kt.SpawnHeightM})");

            AresDropProfile tacNuke = AresMath.StrikeDropProfile(false, 0f, 0f, true, 250f, false);
            TestRunner.Assert(!tacNuke.PreArm, "Ballistic airburst does not pre-arm");
            TestRunner.Assert(tacNuke.SpawnHeightM >= 3600f && tacNuke.DownwardSpeedMps >= 300f, "Ballistic airburst dives fast from high altitude");
            TestRunner.AssertEqual(250f, tacNuke.CustomAirburstHeightM, "Ballistic airburst preserves 250m fuse height");

            AresDropProfile cruise = AresMath.StrikeDropProfile(false, 0f, 0f, false, 0f, true);
            TestRunner.Assert(cruise.PreArm && cruise.DownwardSpeedMps >= 200f, "Cruise missile stays well above 100 m/s stall threshold");

            AresDropProfile standard = AresMath.StrikeDropProfile(true, 0f, 0f, false, 0f, false);
            TestRunner.Assert(standard.PreArm && standard.SpawnHeightM == 1500f && standard.DownwardSpeedMps == 80f, "Standard bomb keeps 1500m / 80 m/s drop");
        });

        TestRunner.EndSuite();
    }
}
