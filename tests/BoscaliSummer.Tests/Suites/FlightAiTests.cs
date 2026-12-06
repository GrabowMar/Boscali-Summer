using System;
using System.IO;
using BoscaliSummer.Core.Ai.Flight.Control;
using BoscaliSummer.Core.Ai.Flight.Ground;
using BoscaliSummer.Core.Ai.Flight.Guidance;
using BoscaliSummer.Core.Ai.Flight.Limits;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Tests.Suites;

internal static class FlightAiTests
{
    private static void AssertValidControlOutput(in ControlOutput o, string context)
    {
        TestRunner.AssertFinite(o.Pitch, context + " Pitch");
        TestRunner.AssertFinite(o.Roll, context + " Roll");
        TestRunner.AssertFinite(o.Yaw, context + " Yaw");
        TestRunner.AssertFinite(o.Throttle, context + " Throttle");
        TestRunner.AssertFinite(o.Brake, context + " Brake");
        TestRunner.AssertFinite(o.Aux, context + " Aux");
        TestRunner.Assert(o.Pitch >= -1f && o.Pitch <= 1f, $"{context} Pitch out of [-1,1]: {o.Pitch}");
        TestRunner.Assert(o.Roll >= -1f && o.Roll <= 1f, $"{context} Roll out of [-1,1]: {o.Roll}");
        TestRunner.Assert(o.Yaw >= -1f && o.Yaw <= 1f, $"{context} Yaw out of [-1,1]: {o.Yaw}");
        TestRunner.Assert(o.Throttle >= 0f && o.Throttle <= 1f, $"{context} Throttle out of [0,1]: {o.Throttle}");
        TestRunner.Assert(o.Brake >= 0f && o.Brake <= 1f, $"{context} Brake out of [0,1]: {o.Brake}");
    }

    private static AircraftState MakeJetState(Vec3 pos, Vec3 vel, float bankDeg = 0f, float nz = 1f, float radarAlt = 1000f)
    {
        float speed = vel.Length;
        float qbar = 0.5f * Isa.SeaLevelDensity * speed * speed;
        Vec3 fwd = speed > 1f ? vel.Normalized : Vec3.Forward;
        Vec3 right = Vec3.Cross(Vec3.Up, fwd).Normalized;
        if (right.SqrLength < 0.5f) right = Vec3.Right;
        Vec3 up = Vec3.Cross(fwd, right).Normalized;
        return new AircraftState
        {
            Pos = pos,
            Vel = vel,
            Acc = Vec3.Zero,
            Fwd = fwd,
            Up = up,
            Right = right,
            BankDeg = bankDeg,
            PitchDeg = speed > 1f ? (float)Math.Asin(Scalar.Clamp(vel.Y / speed, -1f, 1f)) * Scalar.Rad2Deg : 0f,
            GammaDeg = speed > 1f ? (float)Math.Asin(Scalar.Clamp(vel.Y / speed, -1f, 1f)) * Scalar.Rad2Deg : 0f,
            SideslipDeg = 0f,
            P = 0f,
            Q = 0f,
            R = 0f,
            Tas = speed,
            Qbar = qbar,
            Nz = nz,
            RadarAlt = radarAlt,
            Throttle = 0.6f,
            FbwActive = true,
            Dt = 1f / 60f
        };
    }

    public static void Run()
    {
        TestRunner.BeginSuite("3. Core.Ai.Flight (FixedWingPipeline, ApproachLanding, AutopilotHold, GroundOps)");

        TestRunner.Run("FixedWingPipeline level cruise produces bounded finite ControlOutput", () =>
        {
            var profile = new AirframeProfile();
            var pipeline = new FixedWingPipeline();
            var state = MakeJetState(new Vec3(0f, 3000f, 0f), new Vec3(0f, 0f, 200f), radarAlt: 3000f);
            var intent = new FlightIntent
            {
                Ref = new RefState(new Vec3(0f, 3000f, 5000f), new Vec3(0f, 0f, 200f), Vec3.Zero),
                Limits = new SpeedLimits(80f, 300f, true, true),
                Precision = 1f,
                Aggression = 0.5f
            };
            var ctx = new LimitContext { FloorY = 0f, Clearance = 150f, Aggression = 0.5f };

            pipeline.Track(state, new ControlOutput { Throttle = profile.CruiseThrottle }, profile);
            for (int i = 0; i < 60; i++)
            {
                GuidanceCommand g = pipeline.Guide(intent, state, profile);
                ControlOutput o = pipeline.Step(g, state, ctx, profile, 1f / 60f);
                AssertValidControlOutput(o, $"level cruise step {i}");
                TestRunner.Assert(!pipeline.GcasActive, "level cruise at 3000m must not trigger GCAS");
                TestRunner.Assert(Math.Abs(o.Roll) < 0.05f, $"level straight flight roll near 0, got {o.Roll}");
            }
        });

        TestRunner.Run("FixedWingPipeline steep climb respects envelope & speed protection", () =>
        {
            var profile = new AirframeProfile();
            var pipeline = new FixedWingPipeline();

            var fast = MakeJetState(new Vec3(0f, 1500f, 0f), new Vec3(0f, 10f, 250f), radarAlt: 1500f);
            var climbIntent = new FlightIntent
            {
                Ref = new RefState(new Vec3(1200f, 4500f, 3000f), new Vec3(0f, 50f, 220f), Vec3.Zero),
                Limits = new SpeedLimits(80f, 300f, true, true),
                Precision = 1f,
                Aggression = 0.8f
            };
            var ctx = new LimitContext { FloorY = 0f, Clearance = 150f, Aggression = 0.8f };
            GuidanceCommand gFast = pipeline.Guide(climbIntent, fast, profile);
            ControlOutput oFast = pipeline.Step(gFast, fast, ctx, profile, 1f / 60f);
            AssertValidControlOutput(oFast, "steep climb high energy");
            TestRunner.Assert(pipeline.LastAttitude.Nz > 1f, "climbing turn requests positive Nz > 1");

            var slow = MakeJetState(new Vec3(0f, 1500f, 0f), new Vec3(0f, 25f, 65f), radarAlt: 1500f);
            GuidanceCommand gSlow = pipeline.Guide(climbIntent, slow, profile);
            ControlOutput oSlow = pipeline.Step(gSlow, slow, ctx, profile, 1f / 60f);
            AssertValidControlOutput(oSlow, "steep climb near stall");
            TestRunner.AssertEqual(ConstraintId.Envelope, pipeline.Report.SpeedBy, "low-speed climb engages envelope protection");
        });

        TestRunner.Run("TerrainFloor & ConstraintChain enforce terrain floor & GCAS pull-up", () =>
        {
            var floor = new TerrainFloor();
            TestRunner.Assert(float.IsNaN(floor.Update(float.NaN, 0.1f)), "initial NaN stays NaN");
            TestRunner.AssertNear(500f, floor.Update(500f, 0.1f), 1e-4f, "rising floor latches immediately");
            float decayed = floor.Update(100f, 2f);
            TestRunner.AssertNear(500f - TerrainFloor.FallRate * 2f, decayed, 1e-3f, "falling floor decays at FallRate");
            TestRunner.AssertNear(100f, floor.Update(100f, 100f), 1e-3f, "floor clamps at raw terrain");

            var profile = new AirframeProfile();
            var pipeline = new FixedWingPipeline();
            var diving = MakeJetState(new Vec3(0f, 240f, 0f), new Vec3(0f, -60f, 190f), bankDeg: 45f, nz: 0.5f, radarAlt: 140f);
            var diveIntent = new FlightIntent
            {
                Ref = new RefState(new Vec3(500f, 50f, 1000f), new Vec3(0f, -50f, 190f), Vec3.Zero),
                Limits = new SpeedLimits(80f, 300f, true, true),
                Precision = 1f,
                Aggression = 0.8f
            };
            var ctx = new LimitContext { FloorY = 100f, NearFloorY = 100f, HasNearFloor = true, Clearance = 150f, Aggression = 0.8f };
            pipeline.Track(diving, new ControlOutput { Throttle = 0.5f }, profile);
            GuidanceCommand g = pipeline.Guide(diveIntent, diving, profile);
            ControlOutput o = pipeline.Step(g, diving, ctx, profile, 1f / 60f);

            AssertValidControlOutput(o, "terrain GCAS");
            TestRunner.Assert(pipeline.GcasActive, "GCAS must trigger when sinking fast near terrain floor");
            TestRunner.Assert(pipeline.Report.GcasActive, "BindingReport marks GcasActive");
            TestRunner.AssertEqual(ConstraintId.Terrain, pipeline.Report.VerticalBy, "ConstraintChain sets VerticalBy=Terrain");
            TestRunner.Assert(pipeline.LastAttitude.Gcas, "AttitudeCommand marks Gcas=true");
            TestRunner.Assert(pipeline.LastAttitude.EnergyRate >= 50f, "GCAS commands energy climb >= 50");
            TestRunner.Assert(!o.Airbrake, "GCAS disables airbrake");

            float initialNz = pipeline.LastAttitude.Nz;
            for (int k = 0; k < 30; k++)
                o = pipeline.Step(g, diving, ctx, profile, 1f / 60f);
            AssertValidControlOutput(o, "terrain GCAS sustained");
            TestRunner.Assert(pipeline.LastAttitude.Nz > initialNz && pipeline.LastAttitude.Nz >= 1.5f,
                $"GCAS Nz slews up to pull-up >= 1.5g (got {pipeline.LastAttitude.Nz})");
            TestRunner.Assert(Math.Abs(pipeline.LastAttitude.BankDeg) < 45f, "GCAS rolls wings toward level");
        });

        TestRunner.Run("FixedWingPipeline handles zero-speed, zero-dt, and boundary inputs without NaN", () =>
        {
            var profile = new AirframeProfile();
            var pipeline = new FixedWingPipeline();
            var zero = MakeJetState(Vec3.Zero, Vec3.Zero, radarAlt: 0f);
            zero.Fwd = Vec3.Zero;
            zero.Up = Vec3.Zero;
            zero.Right = Vec3.Zero;
            var intent = new FlightIntent
            {
                Ref = new RefState(new Vec3(1000f, 1000f, 1000f), Vec3.Zero, Vec3.Zero),
                Limits = new SpeedLimits(0f, 300f, false, true)
            };
            var ctx = new LimitContext { FloorY = float.NaN };

            GuidanceCommand g = pipeline.Guide(intent, zero, profile);
            TestRunner.AssertFinite(g.Accel.X + g.Accel.Y + g.Accel.Z, "zero-speed Guidance Accel finite");
            TestRunner.AssertFinite(g.VelCmd.X + g.VelCmd.Y + g.VelCmd.Z, "zero-speed Guidance VelCmd finite");

            ControlOutput oZeroDt = pipeline.Step(g, zero, ctx, profile, 0f);
            AssertValidControlOutput(oZeroDt, "zero-speed zero-dt");
            ControlOutput oStep = pipeline.Step(g, zero, ctx, profile, 1f / 60f);
            AssertValidControlOutput(oStep, "zero-speed step");
        });

        TestRunner.Run("IlsGuidance & LandingEnergy & AutopilotLandPolicy edge cases", () =>
        {
            TestRunner.AssertNear(IlsGuidance.DefaultSlope, IlsGuidance.ClampSlope(float.NaN), 1e-5f, "NaN slope -> default");
            TestRunner.AssertNear(IlsGuidance.DefaultSlope, IlsGuidance.ClampSlope(float.PositiveInfinity), 1e-5f, "Inf slope -> default");
            TestRunner.AssertNear(IlsGuidance.MinSlope, IlsGuidance.ClampSlope(0.5f), 1e-5f, "clamp min slope");
            TestRunner.AssertNear(IlsGuidance.MaxSlope, IlsGuidance.ClampSlope(20f), 1e-5f, "clamp max slope");

            float locZero = IlsGuidance.LocalizerDegrees(15f, 0f);
            TestRunner.AssertFinite(locZero, "loc zero alongTrack");
            TestRunner.Assert(locZero > 0f, "positive crossTrack -> positive loc degrees");

            float gsZero = IlsGuidance.GlideslopeErrorDegrees(0f, 0f, 5f);
            TestRunner.AssertNear(-5f, gsZero, 1e-4f, "gs error at height 0, along 0");
            float onSlopeHeight = 1000f * (float)Math.Tan(5f * Scalar.Deg2Rad);
            TestRunner.AssertNear(0f, IlsGuidance.GlideslopeErrorDegrees(onSlopeHeight, 1000f, 5f), 1e-3f, "on 5-deg glideslope");

            TestRunner.AssertNear(80f, IlsGuidance.ManualTarget(80f, 60f, 200f), 1e-4f, "manual target >=150m");
            TestRunner.AssertNear(60f, IlsGuidance.ManualTarget(80f, 60f, 10f), 1e-4f, "manual target <=20m");
            TestRunner.AssertNear(70f, IlsGuidance.ManualTarget(80f, 60f, 85f), 1e-4f, "manual target midpoint");

            TestRunner.AssertEqual(ApproachStage.Rollout, IlsGuidance.ManualStage(true, 0f, 500f, 2f), "onGround -> Rollout");
            TestRunner.AssertEqual(ApproachStage.Flare, IlsGuidance.ManualStage(false, 0.5f, 400f, 3f), "near TD -> Flare");
            TestRunner.AssertEqual(ApproachStage.Intercept, IlsGuidance.ManualStage(false, 4f, 4000f, 30f), "wide loc -> Intercept");
            TestRunner.AssertEqual(ApproachStage.Glide, IlsGuidance.ManualStage(false, 0.5f, 4000f, 30f), "aligned -> Glide");

            var nanEnergy = LandingEnergy.Compute(float.NaN, 70f, 60f, 0.6f, 100f, false, false, false, 0f);
            TestRunner.AssertNear(0f, nanEnergy.Throttle, 1e-5f, "NaN energy throttle 0");
            TestRunner.AssertNear(0f, nanEnergy.Brake, 1e-5f, "NaN energy brake 0");

            var zeroSpdEnergy = LandingEnergy.Compute(0f, 70f, 60f, 0.6f, 100f, false, false, false, 0f);
            TestRunner.AssertFinite(zeroSpdEnergy.Throttle, "zero speed throttle finite");
            TestRunner.Assert(zeroSpdEnergy.Throttle >= 0.55f && zeroSpdEnergy.Throttle <= 1f, "stall protection boosts throttle");

            var rolloutEnergy = LandingEnergy.Compute(40f, 0f, 60f, 0.6f, 5f, false, true, false, 0f);
            TestRunner.AssertNear(0f, rolloutEnergy.Throttle, 1e-5f, "rollout throttle 0");
            TestRunner.AssertNear(1f, rolloutEnergy.Brake, 1e-5f, "rollout brake 1");

            var flareCarrier = LandingEnergy.Compute(65f, 70f, 60f, 0.8f, 30f, true, false, true, 0f);
            TestRunner.Assert(flareCarrier.Throttle <= 0.28f + 1e-5f, "carrier flare throttle capped at 0.28");

            TestRunner.AssertNear(60f, AutopilotLandPolicy.AdjustedLandingSpeed(0f, 10000f, 60f), 1e-5f, "zero mass fallback");
            TestRunner.AssertNear(60f, AutopilotLandPolicy.AdjustedLandingSpeed(float.NaN, 10000f, 60f), 1e-5f, "NaN mass fallback");
            TestRunner.AssertNear(0f, AutopilotLandPolicy.BrakeRamp(float.NaN), 1e-5f, "NaN brake ramp");
            TestRunner.Assert(AutopilotLandPolicy.Stopped(1.5f, 1.0f), "stopped below thresholds");
            TestRunner.Assert(AutopilotLandPolicy.ManualAxisOverride(float.NaN, 0f, 0f, 0.25f), "NaN axis override safe true");
        });

        TestRunner.Run("AutopilotSession, HoldGuidance, NavFollower & FixedWingPipeline cruise, safety disengage & zero-speed", () =>
        {
            var profile = new AirframeProfile();
            var session = new AutopilotSession();
            var nav = new NavFollower();
            var pipeline = new FixedWingPipeline();
            var state = MakeJetState(new Vec3(0f, 2000f, 0f), new Vec3(0f, 0f, 180f), radarAlt: 2000f);

            session.SetLateral(LateralHold.Heading, state);
            session.SetVertical(VerticalHold.Altitude, state);
            session.SetSpeed(true, state, 0.5f);
            session.Spec.HeadingDeg = 45f;
            session.Spec.AltitudeM = 2500f;
            session.Spec.SpeedMps = 200f;

            var pilotNeutral = new PilotInputs { Throttle = 0.5f };
            AutopilotTick tick = session.Step(state, pilotNeutral, profile.MinimumSpeed(1f), 1f / 60f);
            TestRunner.Assert(session.Engaged && tick.Disengaged == ApDisengage.None, "AP remains engaged in cruise");
            TestRunner.Assert(tick.WritePitch && tick.WriteRoll && tick.WriteYaw && tick.WriteThrottle, "all hold axes active");
            if (tick.Recaptured) pipeline.Track(state, new ControlOutput { Throttle = 0.5f }, profile);
            GuidanceCommand apGuide = HoldGuidance.Evaluate(session.Spec, state, profile);
            ControlOutput outAp = pipeline.Step(apGuide, state, new LimitContext { FloorY = float.NaN, Aggression = 0.5f }, profile, 1f / 60f);
            AssertValidControlOutput(outAp, "AutopilotSession + HoldGuidance + FixedWingPipeline cruise");

            var zero = MakeJetState(Vec3.Zero, Vec3.Zero, radarAlt: 500f);
            GuidanceCommand gZero = HoldGuidance.Evaluate(session.Spec, zero, profile);
            TestRunner.AssertFinite(gZero.Accel.X + gZero.Accel.Y + gZero.Accel.Z, "HoldGuidance zero-speed Accel finite");
            TestRunner.AssertFinite(gZero.VelCmd.X + gZero.VelCmd.Y + gZero.VelCmd.Z, "HoldGuidance zero-speed VelCmd finite");

            var slowState = MakeJetState(new Vec3(0f, 500f, 0f), new Vec3(0f, 0f, 20f), radarAlt: 500f);
            AutopilotTick slowTick = session.Step(slowState, pilotNeutral, profile.MinimumSpeed(1f), 1f / 60f);
            TestRunner.AssertEqual(ApDisengage.Slow, slowTick.Disengaged, "slow speed disengages AP");
            TestRunner.Assert(!session.Engaged, "AP disengaged flag cleared");

            nav.Load(new[]
            {
                new NavPoint { X = 0f, Z = 100f, Altitude = 150f, Speed = 180f },
                new NavPoint { X = 1000f, Z = 2000f, Altitude = 800f, Speed = 190f }
            }, 2);
            var navSpec = new HoldSpec { Lateral = LateralHold.Nav, Vertical = VerticalHold.Altitude, Speed = true };
            bool active1 = nav.Step(new Vec3(0f, 300f, 0f), 180f, 200f, 90f, ref navSpec);
            TestRunner.Assert(active1, "waypoint 0 captured and advances to waypoint 1");
            TestRunner.AssertEqual(1, nav.Index, "advanced to index 1");
            TestRunner.Assert(navSpec.AltitudeM >= 200f + NavFollower.Clearance, "NavFollower enforces terrain floor + clearance");

            HoldOrbit orbit = default;
            orbit.Begin(new Vec3(1000f, 500f, 1000f), 0f, Vec3.Zero);
            RefState orbRef = orbit.Step(new Vec3(1000f, 500f, 1000f), Vec3.Zero, 1f / 60f);
            TestRunner.AssertFinite(orbRef.Pos.X + orbRef.Pos.Y + orbRef.Pos.Z, "HoldOrbit zero-speed pos finite");
            TestRunner.AssertFinite(orbRef.Vel.X + orbRef.Vel.Y + orbRef.Vel.Z, "HoldOrbit zero-speed vel finite");

            string airframesJson = File.ReadAllText(TestRepo.Path("src", "Core", "Ai", "Flight", "airframes.json"));
            var lib = new ProfileLibrary();
            var libErrors = lib.AddLayer("airframes.json", airframesJson);
            TestRunner.AssertEqual(0, libErrors.Count, "real airframes.json ProfileLibrary load errors");
            var rejected = new System.Collections.Generic.List<string>();
            AirframeProfile derived = lib.Build(new ProfileInputs { UnitName = "FS-12 Revoker", Class = AirframeClass.FixedWing, MaxSpeed = 350f }, rejected);
            TestRunner.AssertEqual(0, rejected.Count, "airframes.json build rejected overrides");
            TestRunner.Assert(derived.MaxSpeed > 0f && float.IsFinite(derived.MaxSpeed), "derived profile finite MaxSpeed");
        });

        TestRunner.Run("GroundGuidance & GroundController & Rotary/Tiltwing pipelines stay finite and bounded", () =>
        {
            var profile = new AirframeProfile();
            var gCtrl = new GroundController();
            var taxiState = MakeJetState(new Vec3(0f, 0f, 0f), new Vec3(0f, 0f, 5f), radarAlt: 0f);
            Vec3[] path = { new Vec3(0f, 0f, 0f), new Vec3(0f, 0f, 200f), new Vec3(100f, 0f, 300f) };
            int progress = 0;
            GroundCommand cmd = GroundGuidance.Pursue(path, ref progress, taxiState, 150f);
            TestRunner.AssertFinite(cmd.Curvature, "GroundGuidance curvature finite");
            TestRunner.AssertFinite(cmd.Speed, "GroundGuidance speed finite");
            ControlOutput gOut = gCtrl.Step(cmd, taxiState, profile, 1f / 60f);
            AssertValidControlOutput(gOut, "GroundController taxi");

            var rotProfile = AirframeProfile.Derive(new ProfileInputs { Class = AirframeClass.Rotary, MaxSpeed = 90f, HoverCollective = 0.5f });
            var rot = FlightStack.NewPipeline(AirframeClass.Rotary);
            var rotState = MakeJetState(new Vec3(0f, 100f, 0f), new Vec3(0f, 0f, 10f), radarAlt: 100f);
            var rotIntent = new FlightIntent
            {
                Ref = new RefState(new Vec3(200f, 120f, 200f), new Vec3(10f, 0f, 10f), Vec3.Zero),
                Limits = new SpeedLimits(0f, 90f, false, true)
            };
            ControlOutput rotOut = rot.Step(rot.Guide(rotIntent, rotState, rotProfile), rotState, new LimitContext { FloorY = 0f, Clearance = 20f }, rotProfile, 1f / 60f);
            AssertValidControlOutput(rotOut, "RotaryPipeline");

            var tiltProfile = AirframeProfile.Derive(new ProfileInputs { Class = AirframeClass.Tiltwing, MaxSpeed = 160f, PublishedStallKmh = 140f });
            var tilt = FlightStack.NewPipeline(AirframeClass.Tiltwing);
            ControlOutput tiltOut = tilt.Step(tilt.Guide(rotIntent, rotState, tiltProfile), rotState, new LimitContext { FloorY = 0f, Clearance = 20f }, tiltProfile, 1f / 60f);
            AssertValidControlOutput(tiltOut, "TiltwingPipeline");
        });

        TestRunner.EndSuite();
    }
}
