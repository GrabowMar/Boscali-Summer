using System;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Cockpit.Domain;

namespace BoscaliSummer.Tests.Suites;

/// <summary>Offline unit and closed-loop simulation tests for clean-room Mouse Aim flight control, camera, and HUD math.</summary>
public static class MouseAimTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Mouse Aim Domain (Flight Director, Camera & HUD)");

        TestRunner.Run("mouse delta sign conventions and InvertY match Unity LH screen basis", () =>
        {
            var cfg = MouseAimConfig.Default;
            cfg.Enabled = true;
            var st = default(MouseAimControllerState);
            MouseAimSolver.Anchor(ref st, Vec3.Forward, Vec3.Up);

            // Mouse RIGHT -> AimDir rotates toward +X (camRight).
            MouseAimSolver.ApplyMouseDelta(ref st, in cfg, 10f, 0f, 1f / 60f, 60f, 60f, Vec3.Right, Vec3.Up);
            TestRunner.Assert(st.AimDir.X > 0.1f, $"mouse right should increase AimDir.X, got {st.AimDir}");
            TestRunner.AssertNear(0f, st.AimDir.Y, 1e-4f, "pure right keeps Y=0");
            TestRunner.AssertNear(1f, st.AimDir.Length, 1e-4f, "AimDir stays unit length");

            // Mouse UP (InvertY = false) -> AimDir rotates toward +Y (camUp).
            MouseAimSolver.Anchor(ref st, Vec3.Forward, Vec3.Up);
            MouseAimSolver.ApplyMouseDelta(ref st, in cfg, 0f, 10f, 1f / 60f, 60f, 60f, Vec3.Right, Vec3.Up);
            TestRunner.Assert(st.AimDir.Y > 0.1f, $"mouse up should increase AimDir.Y, got {st.AimDir}");
            TestRunner.AssertNear(0f, st.AimDir.X, 1e-4f, "pure up keeps X=0");

            // InvertY = true flips vertical direction.
            cfg.InvertY = true;
            MouseAimSolver.Anchor(ref st, Vec3.Forward, Vec3.Up);
            MouseAimSolver.ApplyMouseDelta(ref st, in cfg, 0f, 10f, 1f / 60f, 60f, 60f, Vec3.Right, Vec3.Up);
            TestRunner.Assert(st.AimDir.Y < -0.1f, $"InvertY mouse up should decrease AimDir.Y, got {st.AimDir}");
        });

        TestRunner.Run("FOV sensitivity scaling keeps screen-pixel reticle travel invariant across zoom", () =>
        {
            var cfg = MouseAimConfig.Default;
            cfg.Enabled = true;

            // Use a fast swipe (>45 deg/s) so precision curve is in its 1.0 linear plateau.
            var stWide = default(MouseAimControllerState);
            MouseAimSolver.Anchor(ref stWide, Vec3.Forward, Vec3.Up);
            MouseAimSolver.ApplyMouseDelta(ref stWide, in cfg, 2.0f, 0f, 1f / 60f, 60f, 60f, Vec3.Right, Vec3.Up);
            float angWide = MathF.Atan2(stWide.AimDir.X, stWide.AimDir.Z);

            var stZoom = default(MouseAimControllerState);
            MouseAimSolver.Anchor(ref stZoom, Vec3.Forward, Vec3.Up);
            MouseAimSolver.ApplyMouseDelta(ref stZoom, in cfg, 2.0f, 0f, 1f / 60f, 18f, 60f, Vec3.Right, Vec3.Up);
            float angZoom = MathF.Atan2(stZoom.AimDir.X, stZoom.AimDir.Z);

            // Screen NDC travel = tan(angle) / tan(FOV/2) should match tightly across 60 deg -> 18 deg zoom.
            float ndcWide = MathF.Tan(angWide) / MathF.Tan(60f * 0.5f * Scalar.Deg2Rad);
            float ndcZoom = MathF.Tan(angZoom) / MathF.Tan(18f * 0.5f * Scalar.Deg2Rad);
            TestRunner.Assert(angZoom < angWide * 0.35f, $"zoomed angular step {angZoom} should shrink vs wide {angWide}");
            TestRunner.AssertNear(ndcWide, ndcZoom, ndcWide * 0.02f, "screen-space NDC delta invariant across FOV");

            // Slow micro-movement applies continuous precision scaling without any deadzone cutoff.
            var stMicro = default(MouseAimControllerState);
            MouseAimSolver.Anchor(ref stMicro, Vec3.Forward, Vec3.Up);
            MouseAimSolver.ApplyMouseDelta(ref stMicro, in cfg, 0.05f, 0f, 1f / 60f, 60f, 60f, Vec3.Right, Vec3.Up);
            TestRunner.Assert(stMicro.AimDir.X > 0f, "tiny mouse input still moves AimDir (zero sticky deadzone)");
        });

        TestRunner.Run("the same hand movement turns the aim equally far at 40 and 144 fps", () =>
        {
            var cfg = MouseAimConfig.Default;
            cfg.Enabled = true;

            float Sweep(int fps)
            {
                var st = default(MouseAimControllerState);
                MouseAimSolver.Anchor(ref st, Vec3.Forward, Vec3.Up);
                int frames = fps / 4;
                for (int i = 0; i < frames; i++)
                    MouseAimSolver.ApplyMouseDelta(ref st, in cfg, 40f / frames, 0f, 1f / fps, 60f, 60f, Vec3.Right, Vec3.Up);
                return MathF.Atan2(st.AimDir.X, st.AimDir.Z);
            }

            float slow = Sweep(40);
            TestRunner.Assert(slow > 0.3f, $"a 40-unit sweep turns the aim, got {slow} rad");
            TestRunner.AssertNear(slow, Sweep(144), slow * 0.01f, "aim travel does not depend on the frame rate");
        });

        TestRunner.Run("vertical +/-90 deg climb and 360 deg loop have zero gimbal lock or camera flip", () =>
        {
            var cfg = MouseAimConfig.Default;
            cfg.Enabled = true;
            cfg.AutoLevel = MouseAimAutoLevel.Off;
            var st = default(MouseAimControllerState);
            MouseAimSolver.Anchor(ref st, Vec3.Forward, Vec3.Up);

            Vec3 camLook = Vec3.Forward;
            Vec3 camUp = Vec3.Up;
            Vec3 prevUp = Vec3.Up;
            bool sawZenith = false, sawInverted = false, sawNadir = false;
            float dt = 1f / 60f;

            // Pull straight up through a full 360-degree vertical loop using continuous mouse-up input.
            for (int i = 0; i < 360; i++)
            {
                Vec3 camRight = Vec3.Cross(camUp, camLook).Normalized;
                MouseAimSolver.ApplyMouseDelta(ref st, in cfg, 0f, 1.5f, dt, 60f, 60f, camRight, camUp);
                MouseAimSolver.StepCameraFrame(ref st, st.AimDir, st.AimDir, st.AimDir, dt, false, out camLook, out camUp);

                TestRunner.AssertFinite(st.AimDir.X, "AimDir.X");
                TestRunner.AssertFinite(st.AimDir.Y, "AimDir.Y");
                TestRunner.AssertFinite(st.AimDir.Z, "AimDir.Z");
                TestRunner.AssertNear(1f, st.AimDir.Length, 1e-3f, "AimDir unit length");
                TestRunner.AssertNear(1f, camUp.Length, 1e-3f, "camUp unit length");
                TestRunner.AssertNear(0f, Vec3.Dot(camLook, camUp), 1e-3f, "camUp orthogonal to camLook");

                if (i > 0)
                {
                    float stepDot = Vec3.Dot(prevUp, camUp);
                    TestRunner.Assert(stepDot > 0.96f, $"camera up jumped/flipped at step {i}: dot={stepDot:0.000}");
                }
                prevUp = camUp;

                if (st.AimDir.Y > 0.98f) sawZenith = true;
                if (st.AimDir.Z < -0.95f) sawInverted = true;
                if (st.AimDir.Y < -0.98f) sawNadir = true;
            }

            TestRunner.Assert(sawZenith && sawInverted && sawNadir,
                $"expected full loop through zenith/inverted/nadir (got {sawZenith}/{sawInverted}/{sawNadir})");

            // Solver right at exact +90 deg vertical climb stays finite with zero horizon roll flip.
            var tel = BaseJetTelemetry();
            tel.Forward = Vec3.Up;
            tel.Right = Vec3.Right;
            tel.Up = new Vec3(0f, 0f, -1f);
            st.AimDir = new Vec3(0f, 0.9659f, -0.2588f).Normalized; // 15 deg over top of loop
            MouseAimOutput outVert = MouseAimSolver.Step(ref st, in cfg, in tel, default, dt);
            TestRunner.Assert(outVert.Active, "active in vertical climb");
            TestRunner.Assert(outVert.PitchUp > 0.1f, $"should pull over loop top, got PitchUp={outVert.PitchUp}");
            TestRunner.AssertNear(0f, outVert.RollRight, 0.05f, "no roll flip at vertical zenith");
        });

        TestRunner.Run("fine-gunnery cone avoids roll hunting, caps yaw <= 0.28, and settles cleanly on 3-DOF plant", () =>
        {
            var cfg = MouseAimConfig.Default;
            cfg.Enabled = true;
            cfg.Preset = MouseAimPreset.Balanced;
            cfg.AutoLevel = MouseAimAutoLevel.Off;

            var st = default(MouseAimControllerState);
            MouseAimSolver.Anchor(ref st, Vec3.Forward, Vec3.Up);

            // Target 2 degrees right (inside Balanced 5 deg fine cone).
            float twoDeg = 2f * Scalar.Deg2Rad;
            st.AimDir = new Vec3(MathF.Sin(twoDeg), 0f, MathF.Cos(twoDeg)).Normalized;

            var plant = new Plant3Dof(Vec3.Forward, Vec3.Right, Vec3.Up, 150f);
            float maxAbsRoll = 0f, maxAbsYaw = 0f, maxOvershootDeg = 0f;
            float dt = 1f / 60f;

            for (int tick = 0; tick < 120; tick++)
            {
                MouseAimTelemetry tel = plant.ToTelemetry(fbwActive: true);
                MouseAimOutput o = MouseAimSolver.Step(ref st, in cfg, in tel, default, dt);
                maxAbsRoll = MathF.Max(maxAbsRoll, MathF.Abs(o.RollRight));
                maxAbsYaw = MathF.Max(maxAbsYaw, MathF.Abs(o.YawRight));

                plant.Step(o.PitchUp, o.RollRight, o.YawRight, dt);
                float signedYawErrDeg = MathF.Atan2(Vec3.Dot(st.AimDir, plant.Right), Vec3.Dot(st.AimDir, plant.Forward)) * Scalar.Rad2Deg;
                if (signedYawErrDeg < 0f)
                    maxOvershootDeg = MathF.Max(maxOvershootDeg, -signedYawErrDeg);
            }

            float finalErrDeg = MathF.Acos(Scalar.Clamp(Vec3.Dot(plant.Forward, st.AimDir), -1f, 1f)) * Scalar.Rad2Deg;
            TestRunner.AssertNear(0f, maxAbsRoll, 1e-4f, "zero roll hunting inside fine-gunnery cone");
            TestRunner.Assert(maxAbsYaw <= MouseAimSolver.MaxFineAimYaw + 0.05f, $"fine aim yaw bounded, got {maxAbsYaw:0.000}");
            TestRunner.Assert(finalErrDeg < 0.35f, $"3-DOF plant should converge onto aim, got err={finalErrDeg:0.00} deg");
            TestRunner.Assert(maxOvershootDeg < 0.35f, $"fine gunnery should not oscillate/overshoot, got {maxOvershootDeg:0.00} deg");
        });

        TestRunner.Run("anti-wobble sideslip damper monotonically damps lateral sideslip disturbance", () =>
        {
            var cfg = MouseAimConfig.Default;
            cfg.Enabled = true;
            var st = default(MouseAimControllerState);
            MouseAimSolver.Anchor(ref st, Vec3.Forward, Vec3.Up);

            // Inject +10 deg sideslip (wind from right -> nose left of velocity -> must yaw RIGHT to damp beta -> 0).
            var tel = BaseJetTelemetry();
            tel.SideslipDeg = 10f;
            MouseAimOutput first = MouseAimSolver.Step(ref st, in cfg, in tel, default, 1f / 60f);
            TestRunner.Assert(first.YawRight > 0.08f, $"positive sideslip must command positive YawRight to weathervane, got {first.YawRight:0.000}");

            // Closed-loop yaw/sideslip dynamics: betaDot = -r, rDot = 2.5*uYaw - 0.8*r.
            float betaRad = 10f * Scalar.Deg2Rad;
            float yawRate = 0f;
            float dt = 1f / 60f;
            float peakAbsBeta = MathF.Abs(betaRad);
            for (int i = 0; i < 180; i++)
            {
                tel.SideslipDeg = betaRad * Scalar.Rad2Deg;
                tel.YawRateR = yawRate;
                MouseAimOutput o = MouseAimSolver.Step(ref st, in cfg, in tel, default, dt);
                yawRate += (2.5f * o.YawRight - 0.8f * yawRate) * dt;
                betaRad -= yawRate * dt;
                peakAbsBeta = MathF.Max(peakAbsBeta, MathF.Abs(betaRad));
            }

            TestRunner.Assert(peakAbsBeta <= 10.5f * Scalar.Deg2Rad, $"sideslip must not diverge, peak={peakAbsBeta * Scalar.Rad2Deg:0.00} deg");
            TestRunner.Assert(MathF.Abs(betaRad) * Scalar.Rad2Deg < 0.8f, $"sideslip damped to near zero, got {betaRad * Scalar.Rad2Deg:0.00} deg");
        });

        TestRunner.Run("inverted flight respect in Gentle/Off and Split-S hysteresis without +/-180 chatter", () =>
        {
            var cfg = MouseAimConfig.Default;
            cfg.Enabled = true;
            cfg.AutoLevel = MouseAimAutoLevel.Gentle;

            // Aircraft rolled 175 deg inverted, aligned with aim.
            float invRad = 175f * Scalar.Deg2Rad;
            Vec3 rightInv = new Vec3(MathF.Cos(invRad), -MathF.Sin(invRad), 0f);
            Vec3 upInv = new Vec3(MathF.Sin(invRad), MathF.Cos(invRad), 0f);

            var tel = BaseJetTelemetry();
            tel.Forward = Vec3.Forward;
            tel.Right = rightInv;
            tel.Up = upInv;

            var st = default(MouseAimControllerState);
            MouseAimSolver.Anchor(ref st, tel.Forward, tel.Up);
            MouseAimOutput holdOut = MouseAimSolver.Step(ref st, in cfg, in tel, default, 1f / 60f);
            TestRunner.AssertNear(0f, holdOut.RollRight, 1e-4f, "Gentle Auto-Level must hold 175 deg inverted flight");

            // Shallow 25 deg bank with Gentle Auto-Level should gently roll upright (left, negative RollRight).
            float bankRad = 25f * Scalar.Deg2Rad;
            tel.Right = new Vec3(MathF.Cos(bankRad), -MathF.Sin(bankRad), 0f);
            tel.Up = new Vec3(MathF.Sin(bankRad), MathF.Cos(bankRad), 0f);
            MouseAimSolver.Anchor(ref st, tel.Forward, tel.Up);
            MouseAimOutput levelOut = MouseAimSolver.Step(ref st, in cfg, in tel, default, 1f / 60f);
            TestRunner.Assert(levelOut.RollRight < -0.02f && levelOut.RollRight > -0.6f,
                $"Gentle Auto-Level should gently roll shallow 25 deg right bank left, got {levelOut.RollRight:0.000}");

            // Off Auto-Level holds shallow 25 deg bank too.
            cfg.AutoLevel = MouseAimAutoLevel.Off;
            MouseAimOutput offOut = MouseAimSolver.Step(ref st, in cfg, in tel, default, 1f / 60f);
            TestRunner.AssertNear(0f, offOut.RollRight, 1e-4f, "Off Auto-Level holds shallow bank");

            // Split-S hysteresis: aiming 40 deg straight below nose oscillated +/-3 deg laterally must NOT flip roll sign.
            cfg.AutoLevel = MouseAimAutoLevel.Gentle;
            tel = BaseJetTelemetry();
            MouseAimSolver.Anchor(ref st, Vec3.Forward, Vec3.Up);
            float fortyDown = 40f * Scalar.Deg2Rad;
            st.AimDir = new Vec3(0.01f, -MathF.Sin(fortyDown), MathF.Cos(fortyDown)).Normalized;
            MouseAimOutput split1 = MouseAimSolver.Step(ref st, in cfg, in tel, default, 1f / 60f);
            float initialSign = MathF.Sign(split1.RollRight);
            TestRunner.Assert(initialSign != 0f, "Split-S 40 deg below nose initiates roll");

            // Cross slightly to the opposite side (-3 deg lateral within +/-15 deg hysteresis band).
            st.AimDir = new Vec3(-0.03f, -MathF.Sin(fortyDown), MathF.Cos(fortyDown)).Normalized;
            MouseAimOutput split2 = MouseAimSolver.Step(ref st, in cfg, in tel, default, 1f / 60f);
            TestRunner.AssertEqual(initialSign, MathF.Sign(split2.RollRight), "Split-S roll sign stays latched across +/-180 hysteresis");
            TestRunner.Assert((split2.EnvelopeFlags & MouseAimEnvelopeFlags.BankGated) != 0, "Split-S bank-gates pitch while rolling inverted");

            // Small downward aim (10 deg < PushMaxDeg=20 deg) pushes gentle negative-G without flipping inverted!
            MouseAimSolver.Anchor(ref st, Vec3.Forward, Vec3.Up);
            float tenDown = 10f * Scalar.Deg2Rad;
            st.AimDir = new Vec3(0f, -MathF.Sin(tenDown), MathF.Cos(tenDown)).Normalized;
            MouseAimOutput pushOut = MouseAimSolver.Step(ref st, in cfg, in tel, default, 1f / 60f);
            TestRunner.Assert(pushOut.PitchUp < -0.05f, $"small downward aim should push nose down, got {pushOut.PitchUp:0.000}");
            TestRunner.AssertNear(0f, pushOut.RollRight, 0.05f, "small downward aim must NOT roll inverted");
        });

        TestRunner.Run("keyboard override Smart/FollowNose/HoldAim sync, bank-hold timer, and smooth 0.18s release blend", () =>
        {
            var cfg = MouseAimConfig.Default;
            cfg.Enabled = true;
            cfg.OverrideSync = MouseAimOverrideSync.Smart;
            var tel = BaseJetTelemetry();
            var st = default(MouseAimControllerState);
            MouseAimSolver.Anchor(ref st, Vec3.Forward, Vec3.Up);

            // Pitch up override while aircraft pitches 45 deg nose up -> Smart mode tracks AimDir to live nose.
            float pitch45 = 45f * Scalar.Deg2Rad;
            tel.Forward = new Vec3(0f, MathF.Sin(pitch45), MathF.Cos(pitch45));
            tel.Up = new Vec3(0f, MathF.Cos(pitch45), -MathF.Sin(pitch45));
            var manualPitch = new MouseAimManualInput { PitchUp = 1f };

            float dt = 1f / 60f;
            MouseAimOutput ovrOut = default;
            for (int i = 0; i < 30; i++)
                ovrOut = MouseAimSolver.Step(ref st, in cfg, in tel, in manualPitch, dt);

            TestRunner.AssertEqual(1f, ovrOut.PitchUp, "immediate 100% pilot pitch authority on override");
            TestRunner.Assert((ovrOut.OverrideAxes & MouseAimOverrideAxes.Pitch) != 0, "Pitch override flag set");

            // Release key -> post-release AimDir error < 1 deg (zero snap-back!).
            MouseAimOutput rel1 = MouseAimSolver.Step(ref st, in cfg, in tel, default, dt);
            TestRunner.Assert(rel1.ErrorDeg < 1.0f, $"Smart release must eliminate snap-back, got error={rel1.ErrorDeg:0.00} deg");

            // Pure Roll override in Smart mode HOLDS world AimDir and starts bank-hold grace timer.
            tel = BaseJetTelemetry();
            MouseAimSolver.Anchor(ref st, Vec3.Forward, Vec3.Up);
            Vec3 aimBeforeRoll = new Vec3(0.3f, 0.1f, 0.95f).Normalized;
            st.AimDir = aimBeforeRoll;
            var manualRoll = new MouseAimManualInput { RollRight = 1f };
            MouseAimOutput rollOvr = MouseAimSolver.Step(ref st, in cfg, in tel, in manualRoll, dt);
            TestRunner.AssertEqual(1f, rollOvr.RollRight, "immediate 100% pilot roll authority");
            TestRunner.AssertNear(aimBeforeRoll.X, st.AimDir.X, 1e-4f, "Smart roll override preserves world AimDir");
            TestRunner.Assert(st.RollHoldTimer >= 0.70f, $"Roll override sets 0.75s bank-hold timer, got {st.RollHoldTimer:0.00}");

            // HoldAim mode keeps AimDir stationary even under Pitch override, and blends pitch torque smoothly over 0.18s after release.
            cfg.OverrideSync = MouseAimOverrideSync.HoldAim;
            MouseAimSolver.Anchor(ref st, Vec3.Forward, Vec3.Up);
            float aimUp30 = 30f * Scalar.Deg2Rad;
            st.AimDir = new Vec3(0f, MathF.Sin(aimUp30), MathF.Cos(aimUp30)).Normalized;
            tel = BaseJetTelemetry();
            MouseAimSolver.Step(ref st, in cfg, in tel, in manualPitch, dt);
            TestRunner.AssertNear(MathF.Sin(aimUp30), st.AimDir.Y, 1e-4f, "HoldAim preserves world AimDir under pitch override");

            MouseAimOutput firstRel = MouseAimSolver.Step(ref st, in cfg, in tel, default, dt);
            MouseAimOutput laterRel = default;
            for (int i = 0; i < 12; i++)
                laterRel = MouseAimSolver.Step(ref st, in cfg, in tel, default, dt);
            TestRunner.Assert(firstRel.PitchUp > 0.01f && laterRel.PitchUp > firstRel.PitchUp * 2f,
                $"release ramp eases authority in smoothly ({firstRel.PitchUp:0.000} -> {laterRel.PitchUp:0.000})");

            // FollowNose mode syncs AimDir even on pure Roll override.
            cfg.OverrideSync = MouseAimOverrideSync.FollowNose;
            tel = BaseJetTelemetry();
            MouseAimSolver.Anchor(ref st, Vec3.Forward, Vec3.Up);
            st.AimDir = new Vec3(0.5f, 0f, 0.866f).Normalized;
            for (int i = 0; i < 20; i++)
                MouseAimSolver.Step(ref st, in cfg, in tel, in manualRoll, dt);
            TestRunner.Assert(st.AimDir.Z > 0.99f, $"FollowNose syncs AimDir on roll override, got {st.AimDir}");
        });

        TestRunner.Run("dynamic-pressure gain scheduling (FBW vs raw aero) and AoA/G envelope ceiling + manual bypass + stall assist", () =>
        {
            var cfg = MouseAimConfig.Default;
            cfg.Enabled = true;
            cfg.EnvelopeLimit = true;
            float dt = 1f / 60f;

            // Raw aero (FbwActive = false): supersonic speed scales gain down cleanly vs low speed.
            var telSlow = BaseJetTelemetry();
            telSlow.FbwActive = false;
            telSlow.IasMps = 75f;
            var telFast = BaseJetTelemetry();
            telFast.FbwActive = false;
            telFast.IasMps = 420f;

            var stSlow = default(MouseAimControllerState);
            var stFast = default(MouseAimControllerState);
            MouseAimSolver.Anchor(ref stSlow, Vec3.Forward, Vec3.Up);
            MouseAimSolver.Anchor(ref stFast, Vec3.Forward, Vec3.Up);
            Vec3 slightUp = new Vec3(0f, MathF.Sin(3f * Scalar.Deg2Rad), MathF.Cos(3f * Scalar.Deg2Rad));
            stSlow.AimDir = slightUp;
            stFast.AimDir = slightUp;

            MouseAimOutput oSlow = MouseAimSolver.Step(ref stSlow, in cfg, in telSlow, default, dt);
            MouseAimOutput oFast = MouseAimSolver.Step(ref stFast, in cfg, in telFast, default, dt);
            TestRunner.Assert(oSlow.PitchUp > oFast.PitchUp * 2.0f,
                $"raw-aero dynamic-pressure schedule must lower supersonic gain (slow={oSlow.PitchUp:0.000}, fast={oFast.PitchUp:0.000})");

            // FBW active moderates q-scaling so it doesn't fight native FlyByWire.
            telSlow.FbwActive = true;
            telFast.FbwActive = true;
            MouseAimOutput oSlowFbw = MouseAimSolver.Step(ref stSlow, in cfg, in telSlow, default, dt);
            MouseAimOutput oFastFbw = MouseAimSolver.Step(ref stFast, in cfg, in telFast, default, dt);
            TestRunner.Assert(oSlowFbw.PitchUp > oFastFbw.PitchUp && oSlowFbw.PitchUp < oFastFbw.PitchUp * 2.0f,
                $"FBW-aware q-scaling stays moderated (slow={oSlowFbw.PitchUp:0.000}, fast={oFastFbw.PitchUp:0.000})");

            // Progressive AoA/G taper toward 0 as AoA approaches 95% AoaCrit, bypassed instantly on manual pitch.
            var telHighAoa = BaseJetTelemetry();
            telHighAoa.AoaCritDeg = 22f;
            telHighAoa.AoaDeg = 21.5f; // > 95% crit
            var stEnv = default(MouseAimControllerState);
            MouseAimSolver.Anchor(ref stEnv, Vec3.Forward, Vec3.Up);
            stEnv.AimDir = new Vec3(0f, 0.5f, 0.866f).Normalized; // 30 deg nose-up demand

            MouseAimOutput oClamped = MouseAimSolver.Step(ref stEnv, in cfg, in telHighAoa, default, dt);
            TestRunner.Assert((oClamped.EnvelopeFlags & MouseAimEnvelopeFlags.AoaLimit) != 0, "AoaLimit flag active");
            TestRunner.Assert(oClamped.Saturation01 > 0.85f, $"high AoA reports Saturation01={oClamped.Saturation01:0.00}");
            TestRunner.Assert(oClamped.PitchUp < 0.05f, $"soft AoA ceiling tapers positive pull near 0, got {oClamped.PitchUp:0.000}");

            // Manual keyboard pitch bypasses envelope limiter immediately.
            var manualPull = new MouseAimManualInput { PitchUp = 1f };
            MouseAimOutput oBypass = MouseAimSolver.Step(ref stEnv, in cfg, in telHighAoa, in manualPull, dt);
            TestRunner.AssertEqual(1f, oBypass.PitchUp, "manual keyboard pitch bypasses envelope ceiling");

            // Low-speed post-stall triggers StallAssist nose-down unload (positive AoA).
            var stStall = default(MouseAimControllerState);
            MouseAimSolver.Anchor(ref stStall, Vec3.Forward, Vec3.Up);
            stStall.AimDir = new Vec3(0f, 0.5f, 0.866f).Normalized;
            var telStall = BaseJetTelemetry();
            telStall.IasMps = 40f;
            telStall.StallSpeedMps = 45f;
            telStall.AoaCritDeg = 22f;
            telStall.AoaDeg = 27f;
            MouseAimOutput oStall = MouseAimSolver.Step(ref stStall, in cfg, in telStall, default, dt);
            TestRunner.Assert((oStall.EnvelopeFlags & MouseAimEnvelopeFlags.StallAssist) != 0, "StallAssist active on positive stall");
            TestRunner.Assert(oStall.PitchUp < -0.15f, $"positive StallAssist injects nose-down unload, got {oStall.PitchUp:0.000}");

            // High negative AoA (-21.5 deg) must limit further negative push WITHOUT choking nose-up recovery.
            var telNegAoa = BaseJetTelemetry();
            telNegAoa.AoaCritDeg = 22f;
            telNegAoa.AoaDeg = -21.5f;
            var stNegPush = default(MouseAimControllerState);
            MouseAimSolver.Anchor(ref stNegPush, Vec3.Forward, Vec3.Up);
            stNegPush.AimDir = new Vec3(0f, -MathF.Sin(12f * Scalar.Deg2Rad), MathF.Cos(12f * Scalar.Deg2Rad)).Normalized;
            MouseAimOutput oNegPush = MouseAimSolver.Step(ref stNegPush, in cfg, in telNegAoa, default, dt);
            TestRunner.Assert((oNegPush.EnvelopeFlags & MouseAimEnvelopeFlags.AoaLimit) != 0, "AoaLimit active on negative AoA");
            TestRunner.Assert(oNegPush.PitchUp > -0.05f, $"negative AoA ceiling tapers further negative push near 0, got {oNegPush.PitchUp:0.000}");

            var stNegRecover = default(MouseAimControllerState);
            MouseAimSolver.Anchor(ref stNegRecover, Vec3.Forward, Vec3.Up);
            stNegRecover.AimDir = new Vec3(0f, MathF.Sin(20f * Scalar.Deg2Rad), MathF.Cos(20f * Scalar.Deg2Rad)).Normalized;
            MouseAimOutput oNegRecover = MouseAimSolver.Step(ref stNegRecover, in cfg, in telNegAoa, default, dt);
            TestRunner.Assert(oNegRecover.PitchUp > 0.5f, $"negative AoA must NOT block nose-up recovery, got {oNegRecover.PitchUp:0.000}");

            // Low-speed negative-AoA stall triggers nose-up StallAssist unload toward zero AoA.
            var telNegStall = telStall;
            telNegStall.AoaDeg = -27f;
            var stNegStall = default(MouseAimControllerState);
            MouseAimSolver.Anchor(ref stNegStall, Vec3.Forward, Vec3.Up);
            stNegStall.AimDir = new Vec3(0f, -MathF.Sin(12f * Scalar.Deg2Rad), MathF.Cos(12f * Scalar.Deg2Rad)).Normalized;
            MouseAimOutput oNegStall = MouseAimSolver.Step(ref stNegStall, in cfg, in telNegStall, default, dt);
            TestRunner.Assert((oNegStall.EnvelopeFlags & MouseAimEnvelopeFlags.StallAssist) != 0, "StallAssist active on negative stall");
            TestRunner.Assert(oNegStall.PitchUp > 0.15f, $"negative StallAssist injects nose-up unload toward 0 AoA, got {oNegStall.PitchUp:0.000}");
        });

        TestRunner.Run("VTOL nozzle/speed C1 transition and Helicopter hover-to-cruise cyclic/yaw modes", () =>
        {
            var cfg = MouseAimConfig.Default;
            cfg.Enabled = true;
            float dt = 1f / 60f;

            // VTOL continuous sweep from vertical hover (90 deg nozzle, 5 m/s) to forward cruise (0 deg nozzle, 120 m/s).
            var stVtol = default(MouseAimControllerState);
            MouseAimSolver.Anchor(ref stVtol, Vec3.Forward, Vec3.Up);
            stVtol.AimDir = new Vec3(MathF.Sin(30f * Scalar.Deg2Rad), 0f, MathF.Cos(30f * Scalar.Deg2Rad)).Normalized;

            MouseAimOutput prev = default;
            float maxDelta = 0f;
            for (int step = 0; step <= 40; step++)
            {
                float t = step / 40f;
                var tel = BaseJetTelemetry();
                tel.IsVtol = true;
                tel.NozzleAngleDeg = Scalar.Lerp(90f, 0f, t);
                tel.IasMps = Scalar.Lerp(5f, 120f, t);
                MouseAimOutput o = MouseAimSolver.Step(ref stVtol, in cfg, in tel, default, dt);

                if (step == 0)
                {
                    TestRunner.AssertEqual(MouseAimState.ActiveVtolBlend, o.State, "VTOL hover state");
                    TestRunner.Assert(o.YawRight > 0.2f, $"VTOL hover yaws nose toward aim, got {o.YawRight:0.00}");
                }
                if (step == 40)
                {
                    TestRunner.AssertEqual(MouseAimState.ActiveFixedWing, o.State, "VTOL cruise transitions to FixedWing");
                    TestRunner.Assert(o.RollRight > 0.2f, $"VTOL cruise banks into turn, got {o.RollRight:0.00}");
                }
                if (step > 0)
                {
                    float d = MathF.Max(MathF.Abs(o.RollRight - prev.RollRight), MathF.Abs(o.YawRight - prev.YawRight));
                    maxDelta = MathF.Max(maxDelta, d);
                }
                prev = o;
            }
            TestRunner.Assert(maxDelta < 0.25f, $"VTOL transition must be continuous without cliff, max step={maxDelta:0.000}");

            // Helicopter hover vs cruise.
            var stHeli = default(MouseAimControllerState);
            MouseAimSolver.Anchor(ref stHeli, Vec3.Forward, Vec3.Up);
            stHeli.AimDir = new Vec3(MathF.Sin(25f * Scalar.Deg2Rad), 0f, MathF.Cos(25f * Scalar.Deg2Rad)).Normalized;

            var telHeliHover = BaseJetTelemetry();
            telHeliHover.IsHelicopter = true;
            telHeliHover.IasMps = 5f;
            MouseAimOutput hHover = MouseAimSolver.Step(ref stHeli, in cfg, in telHeliHover, default, dt);
            TestRunner.AssertEqual(MouseAimState.ActiveHelicopter, hHover.State, "Helicopter state");
            TestRunner.Assert(hHover.YawRight > 0.2f, $"Heli hover uses tail rotor yaw, got {hHover.YawRight:0.00}");
            TestRunner.AssertNear(0f, hHover.RollRight, 0.1f, "Heli hover holds level roll");

            var telHeliCruise = telHeliHover;
            telHeliCruise.IasMps = 55f;
            MouseAimOutput hCruise = MouseAimSolver.Step(ref stHeli, in cfg, in telHeliCruise, default, dt);
            TestRunner.Assert(hCruise.RollRight > 0.2f, $"Heli cruise uses coordinated cyclic bank, got {hCruise.RollRight:0.00}");
        });

        TestRunner.Run("ground, landing flare, UI suspend, and smooth 0.35s liftoff fade", () =>
        {
            var cfg = MouseAimConfig.Default;
            cfg.Enabled = true;
            float dt = 1f / 60f;
            var st = default(MouseAimControllerState);

            // Weight on wheels -> SuspendedGround, exact zero outputs.
            var telGround = BaseJetTelemetry();
            telGround.WeightOnWheels = true;
            telGround.GearDeployed = true;
            telGround.RadarAltM = 0.5f;
            telGround.IasMps = 10f;
            MouseAimOutput oGnd = MouseAimSolver.Step(ref st, in cfg, in telGround, default, dt);
            TestRunner.Assert(!oGnd.Active && oGnd.State == MouseAimState.SuspendedGround, "ground suspended");
            TestRunner.AssertEqual(0f, oGnd.PitchUp, "ground zero pitch");
            TestRunner.AssertEqual(0f, oGnd.VisibilityAlpha, "ground HUD hidden");

            // Landing flare (gear down, <25m AGL, sinking) -> SuspendedGround.
            var telFlare = BaseJetTelemetry();
            telFlare.GearDeployed = true;
            telFlare.RadarAltM = 12f;
            telFlare.IasMps = 55f;
            telFlare.TakeoffSpeedMps = 55f;
            telFlare.VelocityWorld = new Vec3(0f, -2.5f, 55f);
            MouseAimOutput oFlare = MouseAimSolver.Step(ref st, in cfg, in telFlare, default, dt);
            TestRunner.Assert(!oFlare.Active && oFlare.State == MouseAimState.SuspendedGround, "landing flare suspended");

            // Liftoff fades VisibilityAlpha smoothly over 0.35s.
            var telAir = BaseJetTelemetry();
            MouseAimOutput oLift1 = MouseAimSolver.Step(ref st, in cfg, in telAir, default, dt);
            TestRunner.Assert(oLift1.Active && oLift1.VisibilityAlpha > 0f && oLift1.VisibilityAlpha < 0.3f,
                $"liftoff ramps smoothly, first tick alpha={oLift1.VisibilityAlpha:0.00}");
            MouseAimOutput oLiftEnd = default;
            for (int i = 0; i < 25; i++)
                oLiftEnd = MouseAimSolver.Step(ref st, in cfg, in telAir, default, dt);
            TestRunner.AssertNear(1f, oLiftEnd.VisibilityAlpha, 1e-3f, "liftoff reaches full authority after 0.35s");

            // UI suspend > 0.4s re-anchors AimDir to live nose.
            st.AimDir = Vec3.Right;
            var telUi = BaseJetTelemetry();
            telUi.UiSuspended = true;
            for (int i = 0; i < 30; i++)
                MouseAimSolver.Step(ref st, in cfg, in telUi, default, dt);
            TestRunner.AssertNear(Vec3.Forward.Z, st.AimDir.Z, 1e-4f, "long UI suspend re-anchors AimDir to nose");
        });

        TestRunner.Run("HUD layout math handles off-screen 84% ellipse clamp, tether thresholds, breathing springs, and ReducedMotion", () =>
        {
            var anim = default(MouseAimHudAnimState);
            var snap = new MouseAimHudSnapshot
            {
                Visible = true,
                VisibilityAlpha = 1f,
                State = MouseAimState.ActiveFixedWing,
                ReticleStyle = MouseAimReticleStyle.Tactical,
                Opacity = 0.85f,
                ErrorDeg = 0.5f,
                Saturation01 = 0f,
                EnvelopeFlags = MouseAimEnvelopeFlags.None,
                OverrideAxes = MouseAimOverrideAxes.None,
            };

            // Aligned on-screen (<18 px sep): 16 px radius, zero tether, zero envelope arcs.
            MouseAimHudLayout aligned = MouseAimHudMath.ComputeLayout(
                in snap, 10f, 0f, true, 0f, 0f, true, 960f, 540f, 1f / 60f, reducedMotion: false, ref anim);
            TestRunner.Assert(aligned.Show && !aligned.OffScreen, "visible on-screen");
            TestRunner.AssertNear(16f, aligned.ReticleRadius, 0.1f, "aligned reticle contracts to 16px");
            TestRunner.Assert(!aligned.ShowTether, "tether hidden below 18px separation");
            TestRunner.Assert(!aligned.ShowEnvelopeArcs, "envelope arcs hidden when nominal");

            // Maneuvering with 60 px separation: expands to 22 px, tether fades in cleanly with trimmed endpoints.
            snap.ErrorDeg = 12f;
            MouseAimHudLayout man = default;
            for (int i = 0; i < 30; i++)
                man = MouseAimHudMath.ComputeLayout(
                    in snap, 60f, 0f, true, 0f, 0f, true, 960f, 540f, 1f / 60f, reducedMotion: false, ref anim);
            TestRunner.AssertNear(22f, man.ReticleRadius, 0.5f, "maneuvering reticle expands to 22px");
            TestRunner.Assert(man.ShowTether && man.TetherAlpha > 0.38f, $"tether visible over bright clouds at 60px separation, got {man.TetherAlpha:0.00}");
            TestRunner.Assert(man.TetherStartX > 0f && man.TetherEndX < 60f, "tether trimmed between boresight and reticle");
            TestRunner.AssertNear(0f, man.TetherAngleDeg, 0.1f, "tether points right (+0 deg)");

            // Off-screen (aim behind camera) clamps strictly onto 84% viewport ellipse.
            snap.ErrorDeg = 135f;
            MouseAimHudLayout off = MouseAimHudMath.ComputeLayout(
                in snap, -200f, -100f, false, 0f, 0f, true, 960f, 540f, 1f / 60f, reducedMotion: true, ref anim);
            TestRunner.Assert(off.OffScreen, "behind-camera aim marked OffScreen");
            float rx = 960f * MouseAimHudMath.EllipseMarginFraction;
            float ry = 540f * MouseAimHudMath.EllipseMarginFraction;
            float ellipseNorm = (off.ReticleX / rx) * (off.ReticleX / rx) + (off.ReticleY / ry) * (off.ReticleY / ry);
            TestRunner.AssertNear(1f, ellipseNorm, 1e-3f, "off-screen reticle clamped onto 84% ellipse");
            TestRunner.AssertEqual(135, off.OffBoreDeg, "off-bore degree tag falls back to ErrorDeg");

            // Free-Look off-screen uses camera viewOffBoreDeg instead of aircraft nose-to-aim ErrorDeg.
            snap.ErrorDeg = 2f;
            snap.FreeLookActive = true;
            MouseAimHudLayout offFree = MouseAimHudMath.ComputeLayout(
                in snap, 1200f, 0f, true, 0f, 0f, true, 960f, 540f, 1f / 60f, reducedMotion: true, ref anim, viewOffBoreDeg: 81.4f);
            TestRunner.Assert(offFree.OffScreen && offFree.FreeLookLocked, "free-look off-screen locked");
            TestRunner.AssertEqual(81, offFree.OffBoreDeg, "free-look off-screen reports camera view off-bore angle");
            snap.FreeLookActive = false;

            // Override steps radius outward +4px & marks dashed brackets with cloud-legible 0.55 alpha; Stall sets tier 2 + steady alpha in ReducedMotion.
            snap.ErrorDeg = 12f;
            snap.OverrideAxes = MouseAimOverrideAxes.Pitch;
            snap.Saturation01 = 0.9f;
            snap.EnvelopeFlags = MouseAimEnvelopeFlags.StallAssist;
            MouseAimHudLayout ovr = MouseAimHudMath.ComputeLayout(
                in snap, 40f, 0f, true, 0f, 0f, true, 960f, 540f, 1f / 60f, reducedMotion: true, ref anim);
            TestRunner.AssertNear(26f, ovr.ReticleRadius, 0.1f, "override snaps +4px immediately under ReducedMotion");
            TestRunner.AssertNear(0.55f * 0.85f, ovr.ReticleAlpha, 0.01f, "override bracket alpha legible over bright clouds");
            TestRunner.Assert(ovr.DashedBrackets && ovr.ShowOverrideTag, "override bracket and tag active");
            TestRunner.AssertEqual(2, ovr.SaturationTier, "warning saturation tier");
            TestRunner.AssertNear(ovr.MasterAlpha, ovr.StallPulseAlpha, 1e-4f, "ReducedMotion uses steady stall tint");
        });

        TestRunner.EndSuite();
    }

    private static MouseAimTelemetry BaseJetTelemetry() => new MouseAimTelemetry
    {
        Forward = Vec3.Forward,
        Right = Vec3.Right,
        Up = Vec3.Up,
        VelocityWorld = new Vec3(0f, 0f, 150f),
        IasMps = 150f,
        RefSpeedMps = 150f,
        StallSpeedMps = 45f,
        TakeoffSpeedMps = 55f,
        RadarAltM = 500f,
        AoaDeg = 2f,
        AoaCritDeg = 22f,
        SideslipDeg = 0f,
        LoadFactorG = 1f,
        MaxG = 9f,
        MaxRollRateRad = 3.5f,
        FbwActive = true,
    };

    /// <summary>Minimal 3-DOF Unity-LH rigidbody angular plant for deterministic closed-loop testing.</summary>
    private struct Plant3Dof
    {
        public Vec3 Forward, Right, Up;
        public float Speed;
        public float P, Q, R; // rad/s (+right roll, +nose up, +nose right)

        public Plant3Dof(Vec3 fwd, Vec3 right, Vec3 up, float speed)
        {
            Forward = fwd;
            Right = right;
            Up = up;
            Speed = speed;
            P = Q = R = 0f;
        }

        public void Step(float pitchCmd, float rollCmd, float yawCmd, float dt)
        {
            // First-order rate-command FBW plant matching Nuclear Option sign conventions.
            P += (3.2f * rollCmd - P) * (10f * dt);
            Q += (1.5f * pitchCmd - Q) * (8f * dt);
            R += (0.8f * yawCmd - R) * (8f * dt);

            // Unity LH small-angle kinematics: dF = +Q*U + R*R_axis, dU = -Q*F + P*R_axis, dR = -R*F - P*U.
            Vec3 dF = Up * (Q * dt) + Right * (R * dt);
            Vec3 dU = -Forward * (Q * dt) + Right * (P * dt);
            Forward = (Forward + dF).Normalized;
            Up = (Up + dU - Forward * Vec3.Dot(Up + dU, Forward)).Normalized;
            Right = Vec3.Cross(Up, Forward).Normalized;
        }

        public MouseAimTelemetry ToTelemetry(bool fbwActive) => new MouseAimTelemetry
        {
            Forward = Forward,
            Right = Right,
            Up = Up,
            VelocityWorld = Forward * Speed,
            IasMps = Speed,
            RefSpeedMps = 150f,
            StallSpeedMps = 45f,
            TakeoffSpeedMps = 55f,
            RadarAltM = 500f,
            AoaDeg = 2f,
            AoaCritDeg = 22f,
            SideslipDeg = 0f,
            LoadFactorG = 1f,
            MaxG = 9f,
            RollRateP = P,
            PitchRateQ = Q,
            YawRateR = R,
            MaxRollRateRad = 3.2f,
            FbwActive = fbwActive,
        };
    }
}
