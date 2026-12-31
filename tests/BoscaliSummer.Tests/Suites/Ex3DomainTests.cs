using System;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class Ex3DomainTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("EX-3 Rys Domain (Rig, Gait, Mobility State Machine & AI Hop)");

        TestRunner.Run("Ex3Rig: pivots, leg lengths and rest angles agree, and the feet leave the suspension ray's tunnel free", () =>
        {
            TestRunner.AssertNear(GroundSpecs.Ex3.RideHeightM, Ex3Rig.RideHeight, 1e-4f, "EX-3 ride height matches Ex3Rig");
            TestRunner.AssertNear(6400f, Ex3MobilityConfig.MassKg, 1e-2f, "Combat mass 6400 kg");
            TestRunner.AssertNear(116.0f, Ex3MobilityConfig.TotalMaxKn, 1e-2f, "Peak thrust 116 kN (2x48 + 2x10)");
            TestRunner.Assert(Ex3MobilityConfig.TwrPeak > 1.80f && Ex3MobilityConfig.TwrPeak < 1.95f, $"Peak T/W {Ex3MobilityConfig.TwrPeak:0.000}");
            TestRunner.Assert(GroundGuns.Ex3Auto20.AntiMissile < 0.35f, "20 mm waits for player trigger");

            BipedRig b = Ex3Rig.Biped;
            (float[] From, float[] To, float Length, float RestDeg, string Name)[] bones =
            {
                (Ex3Rig.Thigh, Ex3Rig.Shin, b.Thigh, b.ThighRest, "thigh"), (Ex3Rig.Shin, Ex3Rig.Foot, b.Shin, b.ShinRest, "shin"),
                (Ex3Rig.Foot, Ex3Rig.Toe, b.Tarsus, b.TarsusRest, "foot"),
            };
            foreach (var bone in bones)
            {
                float down = bone.From[1] - bone.To[1], ahead = bone.To[2] - bone.From[2];
                TestRunner.AssertNear(MathF.Sqrt(down * down + ahead * ahead), bone.Length, 1e-3f, bone.Name + " length from its pivots");
                TestRunner.AssertNear(MathF.Atan2(ahead, down) * 180f / MathF.PI, bone.RestDeg, 0.05f, bone.Name + " rest angle from its pivots");
            }
            TestRunner.AssertNear(Ex3Rig.Toe[1] + Ex3Rig.RideHeight, b.PivotHeight, 1e-3f, "ankle over the sole");
            TestRunner.AssertNear(Ex3Rig.Toe[2], b.HipZ + b.RestReach, 1e-3f, "foot ahead of the hip");
            TestRunner.AssertNear(1f, Length(Ex3Rig.JetAxis), 1e-3f, "jet axis is a unit vector");
            TestRunner.AssertNear(1f, Length(Ex3Rig.HeelJetAxis), 1e-3f, "heel jet axis is a unit vector");
            float inner = Ex3Rig.SoleXMin - b.Side; // turned in place, the foot also swings its corner in
            TestRunner.Assert(inner >= Ex3Rig.LegInnerXMin, $"innermost sole edge {inner:0.000} m clears the ray");

            Mw9Pose rest = new Mw9Walker(null, b).Step(1f / 60f, 0f, 0f);
            foreach (Mw9Leg leg in new[] { rest.Left, rest.Right })
                TestRunner.Assert(leg.Within && MathF.Abs(leg.Hip) + MathF.Abs(leg.Knee) + MathF.Abs(leg.Ankle) + MathF.Abs(leg.Splay) < 0.1f, "standing still is the art's rest pose");
        });

        TestRunner.Run("Ex3 walk: planted feet do not slide and joints stay in range from a stand to 29 m/s, in turns and backwards", () =>
        {
            (float Speed, float Yaw, float Seconds)[] drive =
            {
                (0f, 0f, 1f), (2f, 0f, 4f), (8f, 0f, 4f), (24.4f, 0f, 6f), (29f, 0f, 4f), (10f, 40f, 6f), (0f, 0f, 5f), (0f, 60f, 4f), (-3f, 0f, 4f), (0f, 0f, 3f),
            };
            foreach (float dt in new[] { 1f / 60f, 1f / 120f })
            {
                var hull = new GroundDomainTests.Mw9Hull(Ex3Rig.Biped, Ex3GaitSolver.SprintSink, 1.2f);
                foreach (var (speed, yaw, seconds) in drive) hull.Drive(seconds, dt, speed, yaw);
                TestRunner.Assert(!hull.Stepping, "EX-3 comes to a stand");
            }
        });

        TestRunner.Run("Ex3GaitSolver: crouch, leap, touchdown on a planted foot, slide, slam and raised buckler", () =>
        {
            const float dt = 1f / 60f;
            var solver = new Ex3GaitSolver();
            Ex3Pose Hold(float seconds, Ex3Motion m)
            {
                Ex3Pose p = default;
                m.MovedZ = m.HeightM > 0f ? 0f : m.Forward * dt;
                for (float t = 0f; t < seconds; t += dt) p = solver.Step(dt, m);
                return p;
            }

            Ex3Pose stand = Hold(1f, default);
            TestRunner.Assert(stand.LeftDown && stand.RightDown && MathF.Abs(stand.Y) < 0.03f && stand.Air < 0.01f, "stands on both feet");
            Ex3Pose crouch = Hold(1f, new Ex3Motion { Crouch = true });
            TestRunner.Assert(crouch.Y < -0.35f && crouch.LeftDown && crouch.RightDown, $"crouch lowers the pelvis, {crouch.Y:0.00} m");

            Hold(2f, new Ex3Motion { Forward = 12f });
            Ex3Pose up = Hold(0.6f, new Ex3Motion { Mode = Ex3FlightMode.Jump, HeightM = 6f, Forward = 12f, Up = 8f });
            TestRunner.Assert(up.Air > 0.95f && !up.LeftDown && !up.RightDown, "hangs its legs in the air");
            Hold(0.5f, new Ex3Motion { Mode = Ex3FlightMode.Jump, HeightM = 4f, Forward = 12f, Up = -13f });

            float deepest = 0f;
            bool stood = false;
            for (int i = 0; i < 12; i++)
            {
                Ex3Pose p = solver.Step(dt, new Ex3Motion { Forward = 12f, MovedZ = 12f * dt });
                stood |= p.LeftDown || p.RightDown;
                deepest = MathF.Min(deepest, p.Y);
            }
            TestRunner.Assert(stood, "comes down on a foot, not on its strides");
            TestRunner.Assert(deepest < -0.2f, $"the legs take up the landing, {deepest:0.00} m");
            Hold(2f, new Ex3Motion { Forward = 12f });
            TestRunner.Assert(MathF.Abs(solver.Dip) < 0.02f, "and push back up");

            Ex3Pose slide = Hold(0.6f, new Ex3Motion { Mode = Ex3FlightMode.Slide, Forward = 20f });
            TestRunner.Assert(slide.Y < -0.4f && slide.Left.Hip > slide.Right.Hip + 30f, "slides low with one leg ahead");
            Ex3Pose cruise = Hold(0.6f, new Ex3Motion { Mode = Ex3FlightMode.Cruise, HeightM = 30f, Forward = 50f });
            Ex3Pose hover = Hold(0.8f, new Ex3Motion { Mode = Ex3FlightMode.Hover, HeightM = 30f });
            TestRunner.Assert(cruise.Lean > 8f && cruise.Gimbal > 8f && hover.Gimbal < -8f, "leans into the flight; the jets blow aft in cruise and down in hover");

            Hold(0.4f, new Ex3Motion { Mode = Ex3FlightMode.Slam, HeightM = 20f, Up = -38f });
            deepest = 0f;
            for (int i = 0; i < 15; i++) deepest = MathF.Min(deepest, solver.Step(dt, new Ex3Motion { Deflector = true }).Y);
            TestRunner.Assert(deepest < -0.4f, $"a slam drives it into its knees, {deepest:0.00} m");
            Ex3Pose slam = Hold(0.5f, new Ex3Motion { Deflector = true });
            TestRunner.Assert(slam.Buckler > 0.9f && slam.ArmL < -45f, "raises the left arm behind the field");
        });

        TestRunner.Run("Ex3Footing: bumps and slopes do not throw a walking machine into its jets, a leap or an edge does", () =>
        {
            const float dt = 0.02f;
            var walk = new Ex3Footing();
            for (int i = 0; i < 50; i++) TestRunner.Assert(walk.Step(dt, 0.02f, true), "stands");
            for (int i = 0; i < 6; i++) TestRunner.Assert(walk.Step(dt, 0.6f, true), "a dip for 0.12 s keeps the footing");
            TestRunner.Assert(walk.Step(dt, 0.1f, true), "and is over");
            bool lost = false;
            for (int i = 0; i < 20; i++) lost |= !walk.Step(dt, 0.7f, true);
            TestRunner.Assert(lost, "a long step down loses it");
            walk = default;
            walk.Step(dt, 0f, true);
            TestRunner.Assert(!walk.Step(dt, 5f, true), "an edge loses it at once");

            var leap = new Ex3Footing();
            leap.Step(dt, 0f, true);
            TestRunner.Assert(!leap.Step(dt, 0.29f, false), "a leap is off the ground in its first step");
            leap.Step(dt, 0.6f, false);
            TestRunner.Assert(leap.Step(dt, 0.3f, false), "and has it back when it comes down");
        });

        TestRunner.Run("Ex3MobilityMachine: a key pressed between two steps is not lost, and counts once", () =>
        {
            var m = new Ex3MobilityMachine();
            var ground = new Ex3EnvSample { Grounded = true, PlayerControlled = true, HeightAboveSeaM = 20f, Forward = Vec3.Forward, Right = Vec3.Right };
            var waiting = new Ex3AbilityInput { Flags = Ex3ActionFlags.JumpPressed | Ex3ActionFlags.JumpHeld, Seq = 1 };
            for (uint seq = 2; seq < 5; seq++) waiting = m.Keep(in waiting, new Ex3AbilityInput { MoveForward = 1f, Seq = seq });
            TestRunner.AssertEqual(Ex3ActionFlags.JumpPressed, waiting.Flags, "The press waits, the key let go does not");
            TestRunner.Assert(waiting.MoveForward == 1f, "The rest is the newest frame's");
            m.Step(0.02f, in waiting, in ground, out Ex3MobilityCommand cmd);
            TestRunner.AssertNear(Ex3MobilityConfig.RocketJumpMps, cmd.VerticalImpulseMps, 1e-3f, "It jumps");
            waiting = m.Keep(in waiting, new Ex3AbilityInput { Seq = 5 });
            TestRunner.AssertEqual(Ex3ActionFlags.None, waiting.Flags, "And does not jump again");
        });

        TestRunner.Run("Ex3MobilityMachine: jump/double-jump, dash charges, flight heat lockout, hover, slide, slam, deflector", () =>
        {
            var m = new Ex3MobilityMachine();
            uint seq = 1;
            Ex3EnvSample ground = new Ex3EnvSample
            {
                Grounded = true,
                PlayerControlled = true,
                AglMeters = 0f,
                HeightAboveSeaM = 20f,
                Forward = Vec3.Forward,
                Right = Vec3.Right,
            };

            // Ground jump
            var jumpIn = new Ex3AbilityInput { Flags = Ex3ActionFlags.JumpPressed | Ex3ActionFlags.JumpHeld, Seq = seq++ };
            m.Step(0.02f, in jumpIn, in ground, out Ex3MobilityCommand cmd);
            TestRunner.AssertNear(Ex3MobilityConfig.RocketJumpMps, cmd.VerticalImpulseMps, 1e-3f, "Rocket jump impulse");
            TestRunner.Assert(cmd.TriggerJumpFx && cmd.Mode == Ex3FlightMode.Jump, "Jump FX and mode");

            // Double jump in air
            Ex3EnvSample air = ground;
            air.Grounded = false;
            air.AglMeters = 5f;
            var dblIn = new Ex3AbilityInput { Flags = Ex3ActionFlags.JumpPressed, Seq = seq++ };
            m.Step(0.02f, in dblIn, in air, out cmd);
            TestRunner.AssertNear(Ex3MobilityConfig.DoubleJumpMps, cmd.VerticalImpulseMps, 1e-3f, "Double jump impulse");

            // A held key lights the jets only when the leap has slowed; the boost key does at once
            var held = new Ex3MobilityMachine();
            held.Step(0.02f, in jumpIn, in ground, out _);
            Ex3EnvSample rising = ground;
            rising.Grounded = false;
            rising.VerticalSpeedMps = 12f;
            var hold = new Ex3AbilityInput { Flags = Ex3ActionFlags.JumpHeld, Seq = seq++ };
            held.Step(0.02f, in hold, in rising, out cmd);
            TestRunner.AssertEqual(Ex3FlightMode.Jump, cmd.Mode, "Still leaping at 12 m/s");
            rising.VerticalSpeedMps = 3f;
            held.Step(0.02f, in hold, in rising, out cmd);
            TestRunner.AssertEqual(Ex3FlightMode.Cruise, cmd.Mode, "The jets take over near the top");
            rising.VerticalSpeedMps = 15f;
            held.Step(0.02f, in hold, in rising, out cmd);
            TestRunner.AssertEqual(Ex3FlightMode.Cruise, cmd.Mode, "And stay lit while they climb");

            // Third jump denied before landing
            var triIn = new Ex3AbilityInput { Flags = Ex3ActionFlags.JumpPressed, Seq = seq++ };
            m.Step(0.02f, in triIn, in air, out cmd);
            TestRunner.AssertNear(0f, cmd.VerticalImpulseMps, 1e-3f, "No triple jump before landing");

            // Reset on landing
            m.Step(0.02f, default, in ground, out _);

            // Two dash charges + recharge
            var dash1 = new Ex3AbilityInput { MoveForward = 1f, Flags = Ex3ActionFlags.DashPressed, Seq = seq++ };
            m.Step(0.02f, in dash1, in ground, out cmd);
            TestRunner.Assert(cmd.TriggerDashFx && cmd.Mode == Ex3FlightMode.Dash && cmd.DriveOverride.ClearSuspensionRay, "Dash 1 fires & clears ray");
            TestRunner.AssertEqual((byte)1, m.DashCharges, "1 dash charge left");

            var dash2 = new Ex3AbilityInput { MoveRight = 1f, Flags = Ex3ActionFlags.DashPressed, Seq = seq++ };
            m.Step(0.02f, in dash2, in ground, out cmd);
            TestRunner.AssertEqual((byte)0, m.DashCharges, "0 dash charges left");

            var dash3 = new Ex3AbilityInput { MoveForward = 1f, Flags = Ex3ActionFlags.DashPressed, Seq = seq++ };
            m.Step(0.02f, in dash3, in ground, out cmd);
            TestRunner.Assert(!cmd.TriggerDashFx, "Empty dash denied");

            for (int i = 0; i < 40; i++) m.Step(0.1f, default, in ground, out _); // 4.0 s >= 3.5 s recharge
            TestRunner.Assert(m.DashCharges >= 1, "Dash recharged after 4.0 s");

            // Cruise flight heats up and locks out safely
            m.SetRefueled();
            var cruiseToggle = new Ex3AbilityInput { Flags = Ex3ActionFlags.CruiseTogglePressed, Seq = seq++ };
            m.Step(0.02f, in cruiseToggle, in ground, out cmd);
            TestRunner.AssertEqual(Ex3FlightMode.Cruise, cmd.Mode, "Cruise toggle enters Cruise");
            Ex3EnvSample lowWater = air;
            lowWater.HeightAboveSeaM = 1.5f;
            var idle = new Ex3AbilityInput { MoveForward = 1f, Seq = seq++ };
            m.Step(0.05f, in idle, in lowWater, out cmd);
            TestRunner.Assert(cmd.TargetVelocity.Y >= 4f, "Water clearance floor nudges cruise upward");
            TestRunner.Assert(cmd.TargetVelocity.Length <= Ex3MobilityConfig.FlightMaxSpeedMps + 0.05f, "Flight capped within 55 m/s");

            bool hitOverheat = false;
            for (int i = 0; i < 120; i++)
            {
                m.Step(0.1f, in idle, in air, out cmd);
                if (m.Overheated) { hitOverheat = true; break; }
            }
            TestRunner.Assert(hitOverheat, "Sustained flight triggers thermal overheat lockout");

            // Cool back down on ground
            for (int i = 0; i < 60; i++) m.Step(0.1f, default, in ground, out _);
            TestRunner.Assert(!m.Overheated, "Thermal lockout clears after ground cooldown");

            // Hover toggle
            var hoverIn = new Ex3AbilityInput { Flags = Ex3ActionFlags.HoverTogglePressed, Seq = seq++ };
            m.Step(0.02f, in hoverIn, in air, out cmd);
            TestRunner.AssertEqual(Ex3FlightMode.Hover, cmd.Mode, "Q enters Hover");
            TestRunner.Assert(cmd.DriveOverride.SuppressStationarySleep && cmd.DriveOverride.SkipUprightTorque, "Hover guards sleep and upright torque");

            // Ground boost slide
            m.Reset();
            Ex3EnvSample sprinting = ground;
            sprinting.SpeedMps = 18f;
            var slideIn = new Ex3AbilityInput { MoveForward = 1f, Flags = Ex3ActionFlags.CrouchHeld, Seq = seq++ };
            m.Step(0.02f, in slideIn, in sprinting, out cmd);
            TestRunner.AssertEqual(Ex3FlightMode.Slide, cmd.Mode, "Crouch while sprinting starts Boost-Slide");
            TestRunner.AssertNear(Ex3MobilityConfig.SlidePelvisDropM, cmd.DriveOverride.PivotHeightOffsetM, 1e-3f, "Slide pelvis drop");

            // Ground slam ignored below 6 m, triggered >= 6 m AGL
            m.Reset();
            Ex3EnvSample lowAir = air;
            lowAir.AglMeters = 4.0f;
            var slamTry = new Ex3AbilityInput { Flags = Ex3ActionFlags.SlamPressed | Ex3ActionFlags.CrouchHeld, Seq = seq++ };
            m.Step(0.02f, in slamTry, in lowAir, out cmd);
            TestRunner.Assert(cmd.Mode != Ex3FlightMode.Slam, "Slam blocked below 6 m AGL");

            Ex3EnvSample highAir = air;
            highAir.AglMeters = 12.0f;
            slamTry.Seq = seq++;
            m.Step(0.02f, in slamTry, in highAir, out cmd);
            TestRunner.AssertEqual(Ex3FlightMode.Slam, cmd.Mode, "Slam starts >= 6 m AGL");
            uint prevShake = cmd.Telemetry.ShakeSeq;
            m.Step(0.02f, default, in ground, out cmd);
            TestRunner.Assert(cmd.TriggerSlamImpact && cmd.Telemetry.ShakeSeq > prevShake, "Slam impact triggers shockwave & shake edge");

            // Deflector buckler pulse & cooldown
            var deflIn = new Ex3AbilityInput { Flags = Ex3ActionFlags.DeflectorPressed, Seq = seq++ };
            m.Step(0.02f, in deflIn, in ground, out cmd);
            TestRunner.Assert(cmd.TriggerDeflectorFx && m.DeflectorActive, "Deflector activates");
            TestRunner.AssertNear(0.40f, m.DamageMultiplier, 1e-3f, "Deflector reduces damage by 60%");
            for (int i = 0; i < 30; i++) m.Step(0.1f, default, in ground, out _);
            TestRunner.Assert(!m.DeflectorActive, "Deflector expires after 2.5 s");
        });

        TestRunner.Run("Ex3AiJumpDomain: conservative cooldown/arc/bound and water/cliff rejection", () =>
        {
            var query = new Ex3AiHopQuery
            {
                UnitId = 42,
                NowS = 20f,
                Grounded = true,
                HasTarget = true,
                TargetRangeM = 900f,
                ForwardDir = Vec3.Forward,
                FlankDir = Vec3.Right,
            };

            // Safe landing succeeds inside locked bands
            Ex3AiHopPlan plan = Ex3AiJumpDomain.Evaluate(in query, 10f, 0, _ => (true, 12f, 1.5f, 8f));
            TestRunner.Assert(plan.ShouldHop, "Safe flanking hop accepted");
            TestRunner.Assert(plan.ApexM >= 8f && plan.ApexM <= 12f, $"Apex {plan.ApexM:0.0} m in 8..12");
            TestRunner.Assert(plan.BoundM >= 25f && plan.BoundM <= 45f, $"Bound {plan.BoundM:0.0} m in 25..45");
            TestRunner.Assert(plan.NextCooldownS >= 10f && plan.NextCooldownS <= 16f, $"Cooldown {plan.NextCooldownS:0.0} s in 10..16");

            // Rejects cooldown, airborne, water, and cliff
            TestRunner.Assert(!Ex3AiJumpDomain.Evaluate(in query, 25f, 0, _ => (true, 12f, 0f, 0f)).ShouldHop, "On cooldown rejected");
            Ex3AiHopQuery airborne = query; airborne.Grounded = false;
            TestRunner.Assert(!Ex3AiJumpDomain.Evaluate(in airborne, 0f, 0, _ => (true, 12f, 0f, 0f)).ShouldHop, "Airborne rejected");
            TestRunner.Assert(!Ex3AiJumpDomain.Evaluate(in query, 0f, 0, _ => (true, 1.0f, 0f, 0f)).ShouldHop, "Water landing rejected");
            TestRunner.Assert(!Ex3AiJumpDomain.Evaluate(in query, 0f, 0, _ => (true, 12f, 15f, 5f)).ShouldHop, "Cliff drop rejected");
            TestRunner.Assert(!Ex3AiJumpDomain.Evaluate(in query, 0f, 0, _ => (true, 12f, 2f, 45f)).ShouldHop, "Steep slope rejected");

            // Triggers on stuck or fresh damage even without target
            Ex3AiHopQuery stuck = new Ex3AiHopQuery { UnitId = 7, NowS = 30f, Grounded = true, StuckS = 2.1f, ForwardDir = Vec3.Forward };
            TestRunner.Assert(Ex3AiJumpDomain.Evaluate(in stuck, 0f, 1, _ => (true, 8f, 0f, 2f)).ShouldHop, "Stuck vault accepted");
            Ex3AiHopQuery hurt = new Ex3AiHopQuery { UnitId = 7, NowS = 30f, Grounded = true, TimeSinceDamageS = 0.5f, ForwardDir = Vec3.Forward };
            TestRunner.Assert(Ex3AiJumpDomain.Evaluate(in hurt, 0f, 2, _ => (true, 8f, 0f, 2f)).ShouldHop, "Damage evasion hop accepted");
        });

        TestRunner.Run("Ex3AiJumpDomain: only a mech that wants to go counts as stuck", () =>
        {
            TestRunner.AssertNear(2.02f, Ex3AiJumpDomain.StuckFor(2f, 0.02f, true, 0.8f, 0f), 1e-4f, "Pushing and not moving");
            TestRunner.AssertNear(2.02f, Ex3AiJumpDomain.StuckFor(2f, 0.02f, true, -1f, 0f), 1e-4f, "Backing up and not moving");
            TestRunner.AssertNear(0f, Ex3AiJumpDomain.StuckFor(2f, 0.02f, true, 0f, 0f), 1e-4f, "Parked or told to hold");
            TestRunner.AssertNear(0f, Ex3AiJumpDomain.StuckFor(2f, 0.02f, false, 0.8f, 0f), 1e-4f, "Asleep or in the air");
            TestRunner.AssertNear(0f, Ex3AiJumpDomain.StuckFor(2f, 0.02f, true, 0.8f, 5f), 1e-4f, "On its way");
        });

        TestRunner.Run("Ex3Footing: a fall is caught, a stance on a slope is left alone", () =>
        {
            TestRunner.Assert(!Ex3Footing.Toppling(4f, 4f, 0f), "A light lean on the flat");
            TestRunner.Assert(Ex3Footing.Toppling(15f, 15f, 0f), "Tripping on the flat");
            TestRunner.Assert(!Ex3Footing.Toppling(30f, 0f, 30f) && !Ex3Footing.Toppling(0f, 30f, 30f) && !Ex3Footing.Toppling(15f, 15f, 30f), "Any stance between plumb and the slope");
            TestRunner.Assert(Ex3Footing.Toppling(45f, 15f, 30f) && Ex3Footing.Toppling(15f, 45f, 30f), "Falling down the slope and back up it");
        });

        TestRunner.EndSuite();
    }

    private static float Length(float[] v) => MathF.Sqrt(v[0] * v[0] + v[1] * v[1] + v[2] * v[2]);
}
