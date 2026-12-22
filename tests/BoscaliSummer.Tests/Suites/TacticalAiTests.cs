using System;
using System.Collections.Generic;
using System.IO;
using BoscaliSummer.Core.Ai.Flight.Control;
using BoscaliSummer.Core.Ai.Flight.Guidance;
using BoscaliSummer.Core.Ai.Tactical;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Tests.Suites;

internal static class TacticalAiTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("4. Core.Ai.Tactical (TargetAllocator, EngagementDoctrine, ThreatAssessor, FormationSolver)");

        TestRunner.Run("TargetAllocator deterministic assignment, PerTarget cap & load balancing", () =>
        {
            bool[] canAttack =
            {
                true, true,
                true, true,
                true, true,
                true, true,
            };
            float[] dist =
            {
                1000f, 5000f,
                4000f, 1200f,
                1500f, 4500f,
                3500f, 1400f
            };
            bool[] alive = { true, true };
            int[] current = { -1, -1, -1, -1 };
            float[] lost = { 0f, 0f, 0f, 0f };
            int[] resultA = new int[4];
            int[] resultB = new int[4];

            TargetAllocator.Assign(4, 2, canAttack, dist, alive, current, lost, 0.5f, resultA);
            Array.Clear(lost, 0, lost.Length);
            TargetAllocator.Assign(4, 2, canAttack, dist, alive, current, lost, 0.5f, resultB);

            for (int i = 0; i < 4; i++)
                TestRunner.AssertEqual(resultA[i], resultB[i], $"deterministic assignment [{i}]");

            TestRunner.AssertEqual(0, resultA[0], "m0 -> t0");
            TestRunner.AssertEqual(1, resultA[1], "m1 -> t1");
            TestRunner.AssertEqual(0, resultA[2], "m2 -> t0");
            TestRunner.AssertEqual(1, resultA[3], "m3 -> t1");
        });

        TestRunner.Run("TargetAllocator keep-hysteresis retains lost target until KeepSeconds expires", () =>
        {
            bool[] canAttack = { false, true };
            float[] dist = { 1000f, 1500f };
            bool[] alive = { true, true };
            int[] current = { 0 };
            float[] lost = { 0f };
            int[] result = new int[1];

            TargetAllocator.Assign(1, 2, canAttack, dist, alive, current, lost, 2f, result);
            TestRunner.AssertEqual(0, result[0], "retains target 0 at lost=2s");
            TestRunner.AssertNear(2f, lost[0], 1e-4f, "lost timer accumulates to 2s");

            TargetAllocator.Assign(1, 2, canAttack, dist, alive, current, lost, 2f, result);
            TestRunner.AssertEqual(0, result[0], "retains target 0 at lost=4s");

            TargetAllocator.Assign(1, 2, canAttack, dist, alive, current, lost, 1.5f, result);
            TestRunner.AssertEqual(1, result[0], "switches to target 1 after KeepSeconds expires");
            TestRunner.AssertNear(0f, lost[0], 1e-4f, "lost resets on target switch");

            current[0] = 1;
            alive[1] = false;
            canAttack[0] = true;
            TargetAllocator.Assign(1, 2, canAttack, dist, alive, current, lost, 0.1f, result);
            TestRunner.AssertEqual(0, result[0], "dead current target immediately reassigned");
        });

        TestRunner.Run("TargetSpread saturation scoring & AttackClaims", () =>
        {
            TestRunner.AssertEqual(1, TargetSpread.Capacity(0.4f), "capacity floor 1");
            TestRunner.AssertEqual(3, TargetSpread.Capacity(2.2f), "capacity ceil 3");
            TestRunner.AssertEqual(4, TargetSpread.Capacity(10f), "capacity capped at 4");

            float baseScore = TargetSpread.Score(2f, 0.5f, 3000f, 10000f, committed: 0, playerTarget: false, capacity: 2);
            float saturatedScore = TargetSpread.Score(2f, 0.5f, 3000f, 10000f, committed: 3, playerTarget: false, capacity: 2);
            float playerTargeted = TargetSpread.Score(2f, 0.5f, 3000f, 10000f, committed: 0, playerTarget: true, capacity: 2);
            float outOfRange = TargetSpread.Score(2f, 0.5f, 13000f, 10000f, committed: 0, playerTarget: false, capacity: 2);
            float zeroRange = TargetSpread.Score(2f, 0.5f, 0f, 10000f, committed: 0, playerTarget: false, capacity: 2);

            TestRunner.AssertFinite(zeroRange, "zero range score finite via MinRange");
            TestRunner.Assert(saturatedScore < baseScore, "committed > capacity penalizes score");
            TestRunner.Assert(playerTargeted < baseScore, "playerTarget penalty reduces score");
            TestRunner.Assert(outOfRange < baseScore, "range > 1.2 * maxRange reduces score");

            var claims = new AttackClaims();
            int s0 = claims.Claim(new uint[] { 10, 11 });
            int s1 = claims.Claim(new uint[] { 12 });
            TestRunner.Assert(claims.Active(s0) && claims.SetOf(10) == s0, "claim active");
            TestRunner.Assert(claims.Active(s1) && claims.SetOf(12) == s1, "second claim active");
            claims.Claim(new uint[] { 13 });
            claims.Claim(new uint[] { 14 });
            int s4 = claims.Claim(new uint[] { 15 });
            TestRunner.AssertEqual(-1, claims.SetOf(10), "LRU set evicted when > MaxSets");
            TestRunner.AssertEqual(s4, claims.SetOf(15), "new claim tracked");
        });

        TestRunner.Run("EngagementDoctrine odds/outnumbered evaluation, WingDoctrine & StandingFire", () =>
        {
            TestRunner.Assert(OutnumberedJudge.Outnumbered(hostiles: 4, members: 2, ratio: 1.5f), "4 vs 2 at 1.5x is outnumbered");
            TestRunner.Assert(!OutnumberedJudge.Outnumbered(hostiles: 2, members: 2, ratio: 1.5f), "2 vs 2 at 1.5x is NOT outnumbered");
            TestRunner.Assert(!OutnumberedJudge.Outnumbered(hostiles: 5, members: 0, ratio: 1.5f), "0 members never outnumbered");
            TestRunner.Assert(!OutnumberedJudge.Outnumbered(hostiles: 5, members: 2, ratio: 0f), "0 ratio disables check");

            var judge = new OutnumberedJudge();
            TestRunner.Assert(judge.Holds(4, 2, 1.5f), "Holds true when outnumbered");
            TestRunner.Assert(!judge.Update(4, 2, 1.5f, 2.0f), "dwell 2s < 5s does not trigger");
            TestRunner.Assert(judge.Update(4, 2, 1.5f, 3.1f), "dwell 5.1s >= 5s triggers retreat/hold");

            TestRunner.Assert(!judge.AllowEngage(4, 2, 1.5f, now: 100f), "first engage attempt refused");
            TestRunner.Assert(!judge.Overridden, "not yet overridden");
            TestRunner.Assert(judge.AllowEngage(4, 2, 1.5f, now: 105f), "second confirm within ConfirmSeconds overrides");
            TestRunner.Assert(judge.Overridden && !judge.Holds(4, 2, 1.5f), "override clears Holds");
            judge.Reset();
            TestRunner.Assert(!judge.Overridden && judge.Holds(4, 2, 1.5f), "Reset restores check");

            TestRunner.Assert(WingDoctrine.TryParse("Escort", out WingDoctrine escort), "parse Escort");
            TestRunner.AssertEqual("ESCORT", escort.PatternName, "Escort pattern name");
            TestRunner.AssertEqual(WingDoctrine.Sweep, escort.NextPattern(), "Escort -> Sweep");
            TestRunner.Assert(WingDoctrine.TryParse("Off,Press,Std,NoSpread,Air,Long,Missiles,Silent", out WingDoctrine custom), "parse 8-part custom");
            TestRunner.AssertEqual(MissileResponse.Break, custom.Response, "Guard=Off forces Response=Break");
            TestRunner.Assert(WingDoctrine.TryParse(custom.ToString(), out WingDoctrine roundTrip) && roundTrip == custom, "ToString/TryParse round-trip");

            TestRunner.Assert(StandingFire.Saturated(1, 1, 2f), "1 committed + 1 in flight saturates 2");
            TestRunner.Assert(!StandingFire.Saturated(1, 0, 2f), "1 committed does not saturate 2");
            TestRunner.Assert(CombatSupervisor.TakeBack(new CombatSituation { Ammo = 0f }, out TacticalExitReason exitReason) && exitReason == TacticalExitReason.Winchester, "Winchester exit reason");
        });

        TestRunner.Run("ThreatAssessor (ClearSix, DamageWatch, RadarDefenceGeometry, MissileDefence)", () =>
        {
            TestRunner.Assert(ClearSix.OnSix(new Vec3(0f, 0f, -1500f), Vec3.Forward, 6000f), "hostile behind within range is on six");
            TestRunner.Assert(!ClearSix.OnSix(new Vec3(0f, 0f, 1500f), Vec3.Forward, 6000f), "hostile ahead not on six");

            var watch = new DamageWatch();
            TestRunner.Assert(!watch.Update(9.5f, 10, false), "95% health not damaged");
            TestRunner.Assert(watch.Update(8.0f, 10, false) && watch.Damaged, "80% triggers Damaged");
            TestRunner.Assert(!watch.Update(8.7f, 10, false) && watch.Damaged, "87% stays Damaged below ClearAt 90%");
            watch.Update(9.2f, 10, false);
            TestRunner.Assert(!watch.Damaged, "92% clears Damaged");

            var (nx, nz, side) = RadarDefenceGeometry.Notch(1000f, 0f, 0f, 1f, 0f, 1f, true, 0);
            TestRunner.AssertNear(1f, (float)Math.Sqrt(nx * nx + nz * nz), 1e-4f, "notch vector unit length");
            TestRunner.Assert(side == 1 || side == -1, "valid notch side");
            var (nx0, nz0, _) = RadarDefenceGeometry.Notch(0f, 0f, 0f, 1f, 0f, 0f, false, 1);
            TestRunner.AssertFinite(nx0 + nz0, "zero-distance notch finite");

            var md = new MissileDefence();
            var threat = new MissileThreat { Present = true, Id = 7, Pos = new Vec3(0f, 1000f, 3000f), Eye = new Vec3(0f, 1000f, 3000f), Vel = new Vec3(0f, 0f, -600f), Seeker = WingMissileSeeker.Radar };
            var self = new AircraftState { Pos = new Vec3(0f, 1000f, 0f), Vel = new Vec3(0f, 0f, 200f), Fwd = Vec3.Forward };
            var home = new RefState(new Vec3(5000f, 1000f, 5000f), new Vec3(0f, 0f, 200f), Vec3.Zero);
            TestRunner.Assert(!md.Step(threat, self, home, 1f, 0.5f).Active, "waits during reaction delay");
            DefenceCommand dc = md.Step(threat, self, home, 1f, 0.6f);
            TestRunner.Assert(dc.Active && dc.Full, "activates radar notch defence after reaction delay");
            TestRunner.AssertFinite(dc.Ref.Pos.X + dc.Ref.Pos.Y + dc.Ref.Pos.Z, "defence ref pos finite");
            TestRunner.Assert(Math.Abs(dc.Ref.Pos.X) > 900f && dc.Ref.Pos.Y < 1000f, "notches across the missile's path, going down");
            TestRunner.Assert(new MissileDefence().Step(threat, self, home, 1f, 0.15f, tier: PilotTier.Legend).Active, "a legend reacts almost at once");
        });

        TestRunner.Run("FormationCatalog parses & validates real formations.json and rejects colliding slots", () =>
        {
            string json = TestRepo.Asset("WingCommand.formations.json");
            var errors = new List<string>();
            List<FormationDefinition> catalog = FormationCatalog.Parse(json, errors);
            TestRunner.AssertEqual(0, errors.Count, "real formations.json parse/validate errors");
            TestRunner.Assert(catalog.Count >= 10, $"loaded formations count={catalog.Count}");

            var bad = new FormationDefinition
            {
                Id = "too-close",
                SpacingMin = 40f,
                SpacingDefault = 80f,
                SpacingMax = 160f,
                Slots = new[]
                {
                    new SlotDef(0.1f, 0f, 0f),
                    new SlotDef(0.2f, 0f, 0f)
                }
            };
            TestRunner.Assert(!FormationCatalog.Validate(bad, out string reason), "colliding slots rejected by Validate");
            TestRunner.Assert(!string.IsNullOrEmpty(reason), "rejection reason provided");

            TestRunner.Assert(BoscaliSummer.Core.Util.JsonHelp.TryParseObject("// comment\n{\"a\": 1}", out _), "JsonHelp parses object with comments");
            TestRunner.Assert(!BoscaliSummer.Core.Util.JsonHelp.TryParseObject("[1, 2]", out _), "JsonHelp rejects JSON array");
            TestRunner.Assert(!BoscaliSummer.Core.Util.JsonHelp.TryParseObject("{\"a\":1} trailing", out _), "JsonHelp rejects trailing tokens");
            TestRunner.Assert(!BoscaliSummer.Core.Util.JsonHelp.TryParseObject("   ", out _), "JsonHelp rejects blank input");
        });

        TestRunner.Run("FormationSolver (SlotSolver & FormationWing) produces finite slots preserving separation & terrain floor", () =>
        {
            var errors = new List<string>();
            List<FormationDefinition> catalog = FormationCatalog.Parse(TestRepo.Asset("WingCommand.formations.json"), errors);
            FormationDefinition diamond = FormationCatalog.Find(catalog, "diamond");
            TestRunner.Assert(diamond != null, "diamond formation found");

            var wing = new FormationWing(diamond, 100f);
            var caps = new MemberCapability[3];
            for (int i = 0; i < 3; i++) caps[i] = new MemberCapability { MinSpeed = 80f, MaxSpeed = 300f };

            var leader = new AnchorSample
            {
                Kind = AnchorKind.Aircraft,
                Pos = new Vec3(0f, 2000f, 0f),
                Vel = new Vec3(0f, 0f, 180f),
                Fwd = Vec3.Forward,
                BankDeg = 0f,
                Present = true,
                Airborne = true
            };

            var members = new WingMemberInput[3];
            for (int i = 0; i < 3; i++)
            {
                members[i] = new WingMemberInput
                {
                    Id = i + 1,
                    Capability = caps[i],
                    Radius = 10f,
                    Role = FormationRole.Slot,
                    State = new AircraftState { Pos = new Vec3((i - 1) * 100f, 2000f, -100f * (i + 1)), Vel = leader.Vel, Fwd = Vec3.Forward, Tas = 180f }
                };
            }

            WingFrame straightFrame = wing.Update(leader, false, default, members, 3, null, 0, floorY: 1900f, clearance: 150f, leaderRadius: 10f, dt: 1f / 60f);
            float minSepLimit = FormationCatalog.MinSeparation * 100f - 1e-2f;
            for (int i = 0; i < 3; i++)
            {
                RefState r = straightFrame.Slots[i].Ref;
                TestRunner.AssertFinite(r.Pos.X + r.Pos.Y + r.Pos.Z, $"straight slot {i} pos finite");
                TestRunner.AssertFinite(r.Vel.X + r.Vel.Y + r.Vel.Z, $"straight slot {i} vel finite");
                TestRunner.AssertFinite(r.Acc.X + r.Acc.Y + r.Acc.Z, $"straight slot {i} acc finite");
                TestRunner.Assert(r.Pos.Y >= 2050f - 1e-3f, $"TerrainFlatten slot {i} Y={r.Pos.Y} >= 2050");

                float distToLeader = (r.Pos - straightFrame.Leader.Pos).Horizontal.Length;
                TestRunner.Assert(distToLeader >= minSepLimit, $"slot {i} horizontal separation from leader {distToLeader} >= {minSepLimit}");
                for (int j = i + 1; j < 3; j++)
                {
                    float sep = (r.Pos - straightFrame.Slots[j].Ref.Pos).Horizontal.Length;
                    TestRunner.Assert(sep >= minSepLimit, $"slot {i}-{j} horizontal separation {sep} >= {minSepLimit}");
                }
            }

            FormationDefinition spread = FormationCatalog.Find(catalog, "combat-spread");
            wing.SetFormation(spread, 250f);
            float angle = 0f;
            for (int step = 0; step < 60; step++)
            {
                float dt = 0.25f;
                angle += 0.08f * dt;
                float vx = (float)Math.Sin(angle) * 200f;
                float vz = (float)Math.Cos(angle) * 200f;
                leader.Pos += new Vec3(vx * dt, 0f, vz * dt);
                leader.Vel = new Vec3(vx, 0f, vz);
                leader.Fwd = leader.Vel.Normalized;
                leader.BankDeg = 45f;
                WingFrame f = wing.Update(leader, false, default, members, 3, null, 0, floorY: 500f, clearance: 150f, leaderRadius: 10f, dt: dt);
                for (int i = 0; i < 3; i++)
                {
                    RefState r = f.Slots[i].Ref;
                    TestRunner.AssertFinite(r.Pos.X + r.Pos.Y + r.Pos.Z, $"turn step {step} slot {i} pos");
                    TestRunner.AssertFinite(r.Vel.X + r.Vel.Y + r.Vel.Z, $"turn step {step} slot {i} vel");
                    TestRunner.AssertFinite(r.Acc.X + r.Acc.Y + r.Acc.Z, $"turn step {step} slot {i} acc");
                }
            }
        });

        TestRunner.EndSuite();
    }
}
