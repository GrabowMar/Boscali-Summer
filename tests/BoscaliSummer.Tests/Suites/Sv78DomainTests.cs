using System;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class Sv78DomainTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("13. SV-78 Shearwater Stop-Fold, Stealth & Ops Domain");

        TestRunner.Run("AI tiltrotor tilt: forward to taxi and fly on, upright to lift off", () =>
        {
            TestRunner.AssertEqual(45f, Sv78AutoModeScheduler.AiHoverTiltDeg(true, 0.5f), "taxi rolls forward");
            TestRunner.AssertEqual(90f, Sv78AutoModeScheduler.AiHoverTiltDeg(true, 1f), "full throttle lifts off");
            TestRunner.AssertEqual(65f, Sv78AutoModeScheduler.AiHoverTiltDeg(false, 1f), "airborne gathers speed");
        });

        TestRunner.Run("4-blade diagonal indexing locks cleanly to 45 / 135 / 225 / 315 deg slots", () =>
        {
            TestRunner.AssertEqual(4, Sv78StopFoldState.BladeCount, "4 proprotor blades");
            TestRunner.Assert(Math.Abs(Sv78StopFoldState.NearestIndexDeg(45f) - 45f) < 0.01f, "45 deg snaps to 45");
            TestRunner.Assert(Math.Abs(Sv78StopFoldState.NearestIndexDeg(132f) - 135f) < 0.01f, "132 deg snaps to 135");
            TestRunner.Assert(Math.Abs(Sv78StopFoldState.NearestIndexDeg(229f) - 225f) < 0.01f, "229 deg snaps to 225");
            TestRunner.Assert(Math.Abs(Sv78StopFoldState.NearestIndexDeg(316f) - 315f) < 0.01f, "316 deg snaps to 315");
            TestRunner.Assert(Math.Abs(Sv78StopFoldState.NearestIndexDeg(-44f) - 315f) < 0.01f, "-44 deg snaps to 315");

            TestRunner.Assert(Sv78StopFoldState.IsPhaseIndexed(45f), "45 deg is indexed");
            TestRunner.Assert(Sv78StopFoldState.IsPhaseIndexed(135.1f), "135.1 deg is within tolerance");
            TestRunner.Assert(!Sv78StopFoldState.IsPhaseIndexed(90f), "90 deg cardinal slot is NOT indexed");
            TestRunner.Assert(!Sv78StopFoldState.IsPhaseIndexed(0f), "0 deg cardinal slot is NOT indexed");
        });

        TestRunner.Run("Forward Hover -> JetCruise conversion maintains clash-safe stow-leads-fold ordering", () =>
        {
            var s = new Sv78StopFoldState();
            s.Reset(Sv78StopFoldPhase.VtolHover, 90f);

            bool sawTilt = false, sawIndex = false, sawCruise = false;
            for (int step = 0; step < 300; step++)
            {
                s.Step(Sv78StopFoldPhase.StopFoldJetCruise, 0.05f);
                if (s.Phase == Sv78StopFoldPhase.TiltTransition) sawTilt = true;
                if (s.Phase == Sv78StopFoldPhase.FeatherAndIndexStop) sawIndex = true;
                if (s.Phase == Sv78StopFoldPhase.StopFoldJetCruise) sawCruise = true;

                // Clash-free mechanical invariant: never fold past 51 deg while stow roll is still below 72 deg!
                if (s.FoldDeg > 51f)
                    TestRunner.Assert(s.StowDeg >= Sv78StopFoldState.StowRollMaxDeg - 4.5f,
                        $"Clash safety violated: FoldDeg={s.FoldDeg:F1} while StowDeg={s.StowDeg:F1}");
            }

            TestRunner.Assert(sawTilt && sawIndex && sawCruise, "Passed sequentially through Tilt, IndexStop, and JetCruise");
            TestRunner.Assert(s.IsStowedAndStopped, "Converges to IsStowedAndStopped");
            TestRunner.Assert(s.IsIndexed, "Rotor stops on diagonal index slot");
            TestRunner.Assert(Math.Abs(s.FoldDeg - 90f) < 0.2f, $"FoldDeg={s.FoldDeg}");
            TestRunner.Assert(Math.Abs(s.StowDeg - Sv78StopFoldState.StowRollMaxDeg) < 0.2f, $"StowDeg={s.StowDeg}");
            TestRunner.Assert(Math.Abs(s.FanShare - 1f) < 0.01f, $"FanShare={s.FanShare}");
            TestRunner.Assert(Math.Abs(s.DragMultiplier - Sv78StopFoldState.CruiseDragMultiplier) < 0.01f,
                $"DragMultiplier={s.DragMultiplier}");
        });

        TestRunner.Run("Reverse JetCruise -> Hover unfolds blades clear of nacelle before unrolling stow", () =>
        {
            var s = new Sv78StopFoldState();
            s.Reset(Sv78StopFoldPhase.StopFoldJetCruise, 0f);

            for (int step = 0; step < 320; step++)
            {
                s.Step(Sv78StopFoldPhase.VtolHover, 0.05f);
                // Clash-free reverse invariant: blades stay rolled flat until FoldDeg opens back <= 50 deg!
                if (s.FoldDeg > 51f)
                    TestRunner.Assert(s.StowDeg >= Sv78StopFoldState.StowRollMaxDeg - 0.5f,
                        $"Reverse clash safety violated: FoldDeg={s.FoldDeg:F1} while StowDeg={s.StowDeg:F1}");
            }

            TestRunner.AssertEqual(Sv78StopFoldPhase.VtolHover, s.Phase, "Returns cleanly to VtolHover");
            TestRunner.Assert(Math.Abs(s.TiltDeg - 90f) < 0.5f, $"TiltDeg={s.TiltDeg}");
            TestRunner.Assert(s.FoldDeg <= 0.1f && s.StowDeg <= 0.1f && s.FeatherDeg <= 0.1f, "Blades fully unfolded & unfeathered");
            TestRunner.Assert(s.RotorRpmRatio >= 0.99f, $"Hover RPM restored ({s.RotorRpmRatio})");
            TestRunner.Assert(s.FanShare <= 0.01f, $"FanShare={s.FanShare}");
        });

        TestRunner.Run("Quiet-hover mode reduces target rotor RPM to 84% without exiting VtolHover", () =>
        {
            var s = new Sv78StopFoldState();
            s.Reset(Sv78StopFoldPhase.VtolHover, 90f);
            for (int i = 0; i < 60; i++) s.Step(Sv78StopFoldPhase.VtolHover, 0.05f, quietHover: true);
            TestRunner.Assert(Math.Abs(s.RotorRpmRatio - Sv78StopFoldState.QuietHoverRpmRatio) < 0.01f,
                $"Quiet hover RPM={s.RotorRpmRatio:F3} == {Sv78StopFoldState.QuietHoverRpmRatio}");
        });

        TestRunner.Run("Auto mode scheduler enforces 155 kt / 132 kt hysteresis and gear-down hover protection", () =>
        {
            TestRunner.AssertEqual(Sv78StopFoldPhase.VtolHover,
                Sv78AutoModeScheduler.ResolveTarget(Sv78FlightRequestMode.Auto, Sv78StopFoldPhase.VtolHover, 10f, 5f, gearDown: true),
                "Low slow with gear down stays Hover");
            TestRunner.AssertEqual(Sv78StopFoldPhase.TiltTransition,
                Sv78AutoModeScheduler.ResolveTarget(Sv78FlightRequestMode.Auto, Sv78StopFoldPhase.VtolHover, 30f, 40f, gearDown: false),
                "Above 26 m/s transitions to Tilt");
            TestRunner.AssertEqual(Sv78StopFoldPhase.StopFoldJetCruise,
                Sv78AutoModeScheduler.ResolveTarget(Sv78FlightRequestMode.Auto, Sv78StopFoldPhase.TiltTransition, 82f, 120f, gearDown: false),
                "Above 80 m/s (155 kt) enters StopFoldJetCruise");
            TestRunner.AssertEqual(Sv78StopFoldPhase.StopFoldJetCruise,
                Sv78AutoModeScheduler.ResolveTarget(Sv78FlightRequestMode.Auto, Sv78StopFoldPhase.StopFoldJetCruise, 74f, 120f, gearDown: false),
                "74 m/s stays in JetCruise due to 68 m/s hysteresis");
            TestRunner.AssertEqual(Sv78StopFoldPhase.TiltTransition,
                Sv78AutoModeScheduler.ResolveTarget(Sv78FlightRequestMode.Auto, Sv78StopFoldPhase.StopFoldJetCruise, 62f, 120f, gearDown: false),
                "Below 68 m/s (132 kt) unfolds back to TiltTransition");
            TestRunner.Assert(Sv78AutoModeScheduler.ResolveTransitionTiltFloorDeg(15f) == 60f, "Slow tilt floor 60 deg");
            TestRunner.Assert(Sv78AutoModeScheduler.ResolveTransitionTiltFloorDeg(76f) == 0f, "Wing-borne tilt floor 0 deg");
        });

        TestRunner.Run("Stealth suite computes dynamic FSS+DRFM RCS, DAIRCM QCL capacitor, and Q-Rotor damping", () =>
        {
            var st = new Sv78StealthSuiteState();

            // Stowed + DRFM Cancel -> ultra-low 0.003 RCS
            st.SetEmcon(Sv78EmconMode.DrfmCancel);
            st.Step(0.1f, stowedAndStopped: true, doorsOpen: false, gearDown: false, daircmTargetPresent: false, powered: true);
            TestRunner.Assert(Math.Abs(st.CurrentRcs - 0.003f) < 1e-5f, $"Stowed DRFM Cancel RCS={st.CurrentRcs:F4}");

            // Open plug doors + gear down increase signature realistically
            st.Step(0.1f, stowedAndStopped: false, doorsOpen: true, gearDown: true, daircmTargetPresent: false, powered: true);
            float expectedOpen = Sv78StealthSuiteState.RcsRotorsDrfmCancel +
                                 Sv78StealthSuiteState.RcsDoorsOpenPenalty +
                                 Sv78StealthSuiteState.RcsGearDownPenalty;
            TestRunner.Assert(Math.Abs(st.CurrentRcs - expectedOpen) < 1e-5f, $"Open doors+gear RCS={st.CurrentRcs:F4}");

            // Sustained DRFM Ghost drains capacitor into thermal cooldown (~13.9 s) -> falls back to PassiveLo
            st.SetEmcon(Sv78EmconMode.DrfmGhost);
            bool trippedOverheat = false;
            for (int i = 0; i < 150; i++)
            {
                st.Step(0.1f, stowedAndStopped: true, doorsOpen: false, gearDown: false, daircmTargetPresent: false, powered: true);
                if (st.DrfmOverheated)
                {
                    trippedOverheat = true;
                    break;
                }
            }
            TestRunner.Assert(trippedOverheat && st.DrfmOverheated, "Sustained DRFM Ghost trips thermal cooldown");
            TestRunner.AssertEqual(Sv78EmconMode.PassiveLo, st.EffectiveEmcon, "Overheated DRFM falls back to PassiveLo");
            TestRunner.Assert(Math.Abs(st.CurrentRcs - Sv78StealthSuiteState.RcsStowedPassive) < 1e-5f, "Passive stowed RCS=0.008");

            // The capacitor refills whole before the requested mode comes back, so it does not flicker
            for (int i = 0; i < 60; i++)
                st.Step(0.1f, stowedAndStopped: true, doorsOpen: false, gearDown: false, daircmTargetPresent: false, powered: true);
            TestRunner.AssertEqual(Sv78EmconMode.PassiveLo, st.EffectiveEmcon, "Half full it still waits");
            for (int i = 0; i < 60; i++)
                st.Step(0.1f, stowedAndStopped: true, doorsOpen: false, gearDown: false, daircmTargetPresent: false, powered: true);
            TestRunner.Assert(!st.DrfmOverheated && st.EffectiveEmcon == Sv78EmconMode.DrfmGhost,
                "DRFM recovers cleanly after cooling past threshold");

            // DAIRCM QCL lases threat until thermal budget exhausted, then recharges past threshold
            st.SetEmcon(Sv78EmconMode.PassiveLo);
            st.Step(0.1f, stowedAndStopped: true, doorsOpen: false, gearDown: false, daircmTargetPresent: true, powered: true);
            TestRunner.Assert(st.DaircmLasing, "DAIRCM lases inbound IR threat");
            bool trippedDaircm = false;
            for (int i = 0; i < 70; i++)
            {
                st.Step(0.1f, stowedAndStopped: true, doorsOpen: false, gearDown: false, daircmTargetPresent: true, powered: true);
                if (st.DaircmOverheated)
                {
                    trippedDaircm = true;
                    break;
                }
            }
            TestRunner.Assert(trippedDaircm && st.DaircmOverheated && !st.DaircmLasing, "DAIRCM trips overheat after sustained lasing");
            for (int i = 0; i < 40; i++)
                st.Step(0.1f, stowedAndStopped: true, doorsOpen: false, gearDown: false, daircmTargetPresent: false, powered: true);
            TestRunner.Assert(!st.DaircmOverheated && st.DaircmCharge >= Sv78StealthSuiteState.DaircmRecoverThreshold,
                "DAIRCM recovers cleanly after cooling");

            // Q-Rotor lowers acoustic & IR footprint in hover
            st.SetQuietRotor(true);
            st.Step(0.1f, stowedAndStopped: false, doorsOpen: false, gearDown: false, daircmTargetPresent: false, powered: true);
            TestRunner.Assert(st.CurrentAudioScale < 0.5f && st.CurrentIrScale < 0.5f,
                $"Q-Rotor suppresses audio ({st.CurrentAudioScale:F2}) & IR ({st.CurrentIrScale:F2})");
        });

        TestRunner.Run("DVEPS 94 GHz mmWave / LiDAR LZ slope classifier & 35 m TFR NOE pitch hold", () =>
        {
            TestRunner.AssertEqual("LZ CLEAR", Sv78StealthSuiteState.ClassifyLz(Sv78LzSurfaceKind.Land, 5f, 4f), "Flat low ground");
            TestRunner.AssertEqual("SLOPE CAUTION", Sv78StealthSuiteState.ClassifyLz(Sv78LzSurfaceKind.Land, 5f, 12f), "Moderate slope");
            TestRunner.AssertEqual("UNSAFE SLOPE", Sv78StealthSuiteState.ClassifyLz(Sv78LzSurfaceKind.Land, 5f, 22f), "Steep slope");
            TestRunner.AssertEqual("FAST-ROPE / LAND", Sv78StealthSuiteState.ClassifyLz(Sv78LzSurfaceKind.Rooftop, 22f, 2f), "Rooftop fast-rope");
            TestRunner.AssertEqual("RAPPEL OK", Sv78StealthSuiteState.ClassifyLz(Sv78LzSurfaceKind.Land, 60f, 15f), "High rappel hover");
            TestRunner.AssertEqual("WATER - NO ROPE", Sv78StealthSuiteState.ClassifyLz(Sv78LzSurfaceKind.Water, 15f, 0f), "Water blocks rope");
        });

        TestRunner.Run("Plug door (120 kt) and rescue hoist (87 kt) speed/damage safety interlocks", () =>
        {
            TestRunner.Assert(Sv78OpsSafety.CanOpenSideDoors(60f, centerPartIntact: true), "Doors open below 120 kt");
            TestRunner.Assert(!Sv78OpsSafety.CanOpenSideDoors(63f, centerPartIntact: true), "Doors blocked above 120 kt");
            TestRunner.Assert(!Sv78OpsSafety.CanOpenSideDoors(10f, centerPartIntact: false), "Doors blocked if cabin damaged");
            TestRunner.Assert(Sv78OpsSafety.ShouldAutoCloseSideDoors(67f, centerPartIntact: true), "Doors auto-seal above 128 kt");

            TestRunner.Assert(Sv78OpsSafety.CanDeployHoist(44f, centerPartIntact: true), "Hoist allowed below 87 kt");
            TestRunner.Assert(!Sv78OpsSafety.CanDeployHoist(48f, centerPartIntact: true), "Hoist blocked above 87 kt");
            TestRunner.Assert(Sv78OpsSafety.ShouldAutoStowHoist(52f, centerPartIntact: true), "Hoist auto-stows above 97 kt");
        });

        TestRunner.Run("Scissor torque-link math and 4 lore livery resolvers", () =>
        {
            var u = new Sv78Vec3(0f, 0.4f, 0f);
            var l = new Sv78Vec3(0f, 0.0f, 0f);
            var elb = Sv78LinkageMath.SolveScissorElbow(u, l, new Sv78Vec3(1f, 0f, 0f), 0.30f, 0.30f);
            TestRunner.Assert(Math.Abs(Sv78Vec3.Distance(u, elb) - 0.30f) < 0.005f, "Upper link preserves arm length");
            TestRunner.Assert(Math.Abs(Sv78Vec3.Distance(l, elb) - 0.30f) < 0.005f, "Lower link preserves arm length");
            TestRunner.Assert(elb.Z < -0.15f, "Elbow bends aft");

            TestRunner.AssertEqual(Sv78LiveryKind.Bdf, Sv78LinkageMath.ResolveLivery("", ""), "BDF without a faction");
            TestRunner.AssertEqual(Sv78LiveryKind.Pala, Sv78LinkageMath.ResolveLivery("Boscali", "PALA"), "the picked skin beats the faction");
            TestRunner.AssertEqual(Sv78LiveryKind.Bdf, Sv78LinkageMath.ResolveLivery("Primeva", "BDF"), "the picked skin beats the faction");
            TestRunner.AssertEqual(Sv78LiveryKind.Bdf, Sv78LinkageMath.ResolveLivery("Boscali", ""), "BDF faction fallback");
            TestRunner.AssertEqual(Sv78LiveryKind.Pala, Sv78LinkageMath.ResolveLivery("Primeva", ""), "PALA faction fallback");
            TestRunner.AssertEqual(Sv78LiveryKind.Pala, Sv78LinkageMath.ResolveLivery("Primeva", "Halyard Sand"), "a skin of an old save falls back to the faction");
            TestRunner.AssertEqual(Sv78LiveryKind.Bdf, Sv78LinkageMath.ResolveLivery("", "Columbian Night Charcoal"), "or to BDF");
        });
    }
}
