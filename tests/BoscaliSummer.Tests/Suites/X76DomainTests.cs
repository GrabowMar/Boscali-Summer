using System;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class X76DomainTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("13. X-76 Sprint Stop-Fold, Interlocks & Linkage Kinematics");

        TestRunner.Run("4-phase Stop-Fold forward sequence reaches StopFoldJetCruise with 72 deg index & 0.52 drag", () =>
        {
            var sf = new X76StopFoldState();
            TestRunner.AssertEqual(X76StopFoldPhase.VtolHover, sf.Phase, "starts in VtolHover");
            TestRunner.AssertNear(90f, sf.TiltDeg, 1e-4f, "hover tilt 90 deg");
            TestRunner.AssertNear(1f, sf.DragMultiplier, 1e-4f, "hover drag multiplier 1.0");

            bool sawTilt = false, sawIndex = false;
            for (int i = 0; i < 600; i++)
            {
                sf.Step(X76StopFoldPhase.StopFoldJetCruise, 0.02f);
                if (sf.Phase == X76StopFoldPhase.TiltTransition) sawTilt = true;
                if (sf.Phase == X76StopFoldPhase.FeatherAndIndexStop) sawIndex = true;
                if (sf.IsStowedAndStopped) break;
            }

            TestRunner.Assert(sawTilt, "visited TiltTransition phase");
            TestRunner.Assert(sawIndex, "visited FeatherAndIndexStop phase");
            TestRunner.AssertEqual(X76StopFoldPhase.StopFoldJetCruise, sf.Phase, "reached StopFoldJetCruise");
            TestRunner.Assert(sf.IsStowedAndStopped, "blades stowed and rotor stopped");
            TestRunner.AssertNear(0f, sf.TiltDeg, 1e-3f, "cruise tilt 0 deg");
            TestRunner.AssertNear(90f, sf.FeatherDeg, 1e-3f, "blades feathered 90 deg");
            TestRunner.AssertNear(90f, sf.FoldDeg, 1e-3f, "blades folded 90 deg aft");
            TestRunner.AssertNear(1f, sf.PetalsClosed, 1e-3f, "pod petals closed");
            TestRunner.AssertNear(0f, sf.RotorRpmRatio, 1e-4f, "rotor RPM stopped");
            TestRunner.Assert(sf.IsIndexed, "rotor stopped on exact 72-deg 5-blade phase index");
            TestRunner.AssertNear(X76StopFoldState.CruiseDragMultiplier, sf.DragMultiplier, 1e-3f, "cruise drag drops to 0.52");
            TestRunner.AssertNear(1f, sf.JetShare, 1e-3f, "jet share reaches 1.0");
        });

        TestRunner.Run("Reverse Stop-Fold unfolds petals/blades, spools & unfeathers, and returns to VtolHover", () =>
        {
            var sf = new X76StopFoldState();
            sf.Reset(X76StopFoldPhase.StopFoldJetCruise);
            TestRunner.Assert(sf.IsStowedAndStopped, "seeded stowed");

            bool sawIndex = false, sawTilt = false;
            for (int i = 0; i < 600; i++)
            {
                sf.Step(X76StopFoldPhase.VtolHover, 0.02f);
                if (sf.Phase == X76StopFoldPhase.FeatherAndIndexStop) sawIndex = true;
                if (sf.Phase == X76StopFoldPhase.TiltTransition) sawTilt = true;
                if (sf.Phase == X76StopFoldPhase.VtolHover && sf.TiltDeg >= 89.9f && sf.RotorRpmRatio >= 0.99f) break;
            }

            TestRunner.Assert(sawIndex, "unfolded through FeatherAndIndexStop");
            TestRunner.Assert(sawTilt, "tilted back through TiltTransition");
            TestRunner.AssertEqual(X76StopFoldPhase.VtolHover, sf.Phase, "returned to VtolHover");
            TestRunner.AssertNear(90f, sf.TiltDeg, 0.5f, "hover tilt restored to 90 deg");
            TestRunner.AssertNear(0f, sf.FoldDeg, 1e-3f, "blades fully unfolded");
            TestRunner.AssertNear(0f, sf.FeatherDeg, 1e-3f, "blades unfeathered");
            TestRunner.AssertNear(0f, sf.PetalsClosed, 1e-3f, "pod petals opened");
            TestRunner.AssertNear(1f, sf.RotorRpmRatio, 1e-3f, "rotor spooled to 100%");
            TestRunner.AssertNear(1f, sf.DragMultiplier, 1e-3f, "drag multiplier restored to 1.0");
        });

        TestRunner.Run("5-blade 72 deg phase index snapping covers all 5 sectors", () =>
        {
            TestRunner.AssertNear(0f, X76StopFoldState.NearestIndexDeg(12f), 1e-4f, "12 -> 0");
            TestRunner.AssertNear(72f, X76StopFoldState.NearestIndexDeg(70f), 1e-4f, "70 -> 72");
            TestRunner.AssertNear(144f, X76StopFoldState.NearestIndexDeg(145f), 1e-4f, "145 -> 144");
            TestRunner.AssertNear(216f, X76StopFoldState.NearestIndexDeg(215f), 1e-4f, "215 -> 216");
            TestRunner.AssertNear(288f, X76StopFoldState.NearestIndexDeg(290f), 1e-4f, "290 -> 288");
            TestRunner.AssertNear(0f, X76StopFoldState.NearestIndexDeg(358f), 1e-4f, "358 -> 0 wrap");
            TestRunner.Assert(X76StopFoldState.IsPhaseIndexed(288.05f), "within tolerance");
            TestRunner.Assert(!X76StopFoldState.IsPhaseIndexed(250f), "mid-sector not indexed");
        });

        TestRunner.Run("Auto mode speed scheduling enforces hysteresis across hover, tilt, and jet cruise", () =>
        {
            TestRunner.AssertEqual(X76StopFoldPhase.VtolHover,
                X76AutoModeScheduler.ResolveTarget(X76FlightRequestMode.Auto, X76StopFoldPhase.VtolHover, 5f, 1f, true),
                "ground hover stays VtolHover");
            TestRunner.AssertEqual(X76StopFoldPhase.TiltTransition,
                X76AutoModeScheduler.ResolveTarget(X76FlightRequestMode.Auto, X76StopFoldPhase.VtolHover, 45f, 30f, false),
                "accelerating past 34 m/s schedules TiltTransition");
            TestRunner.AssertEqual(X76StopFoldPhase.StopFoldJetCruise,
                X76AutoModeScheduler.ResolveTarget(X76FlightRequestMode.Auto, X76StopFoldPhase.TiltTransition, 95f, 100f, false),
                "accelerating past 92 m/s schedules StopFoldJetCruise");
            TestRunner.AssertEqual(X76StopFoldPhase.StopFoldJetCruise,
                X76AutoModeScheduler.ResolveTarget(X76FlightRequestMode.Auto, X76StopFoldPhase.StopFoldJetCruise, 82f, 100f, false),
                "hysteresis keeps StopFoldJetCruise at 82 m/s (> 76 m/s)");
            TestRunner.AssertEqual(X76StopFoldPhase.TiltTransition,
                X76AutoModeScheduler.ResolveTarget(X76FlightRequestMode.Auto, X76StopFoldPhase.StopFoldJetCruise, 70f, 100f, false),
                "slowing below 76 m/s unfolds to TiltTransition");
            TestRunner.AssertEqual(X76StopFoldPhase.VtolHover,
                X76AutoModeScheduler.ResolveTarget(X76FlightRequestMode.Auto, X76StopFoldPhase.TiltTransition, 20f, 30f, true),
                "slowing below 26 m/s returns to VtolHover");
            TestRunner.AssertEqual(X76StopFoldPhase.StopFoldJetCruise,
                X76AutoModeScheduler.ResolveTarget(X76FlightRequestMode.JetCruise, X76StopFoldPhase.VtolHover, 10f, 30f, false),
                "manual JetCruise overrides speed");
        });

        TestRunner.Run("Rescue hoist and cargo ramp speed interlocks + auto-stow boundaries", () =>
        {
            TestRunner.Assert(X76OpsSafety.CanDeployHoist(40f, true), "hoist allowed at 40 m/s");
            TestRunner.Assert(!X76OpsSafety.CanDeployHoist(48f, true), "hoist blocked above 45 m/s");
            TestRunner.Assert(!X76OpsSafety.CanDeployHoist(10f, false), "hoist blocked when center fuselage damaged");
            TestRunner.Assert(!X76OpsSafety.ShouldAutoStowHoist(46f, true), "hoist hysteresis holds at 46 m/s");
            TestRunner.Assert(X76OpsSafety.ShouldAutoStowHoist(52f, true), "hoist auto-stows above 50 m/s");

            TestRunner.Assert(X76OpsSafety.CanOpenCargoRamp(90f, true), "ramp allowed at 90 m/s");
            TestRunner.Assert(!X76OpsSafety.CanOpenCargoRamp(98f, true), "ramp blocked above 95 m/s");
            TestRunner.Assert(X76OpsSafety.ShouldAutoCloseCargoRamp(105f, true), "ramp auto-closes above 102 m/s");
        });

        TestRunner.Run("Scissor linkage & hydraulic ramp cylinder stroke kinematics remain bounded and real", () =>
        {
            var upper = new X76Vec3(0f, 1.0f, 0f);
            var lower = new X76Vec3(0f, 0.4f, 0f);
            var elbow = X76LinkageMath.SolveScissorElbow(upper, lower, new X76Vec3(0f, 0f, -1f), 0.40f);
            TestRunner.AssertNear(0.40f, X76Vec3.Distance(upper, elbow), 1e-4f, "upper scissor length exact");
            TestRunner.AssertNear(0.40f, X76Vec3.Distance(lower, elbow), 1e-4f, "lower scissor length exact");
            TestRunner.Assert(elbow.Z < 0f, "scissor elbow bends aft (-Z)");

            var hinge = new X76Vec3(0.6f, -2.40f, -0.45f);
            var barrel = new X76Vec3(0.75f, -2.10f, 0.35f);
            var closedRod = new X76Vec3(0.70f, -3.55f, -0.42f);
            float t0 = X76LinkageMath.EvaluateRampCylinderStroke(barrel, hinge, closedRod, 0f, out float lenClosed);
            float tMid = X76LinkageMath.EvaluateRampCylinderStroke(barrel, hinge, closedRod, 16f, out float lenMid);
            float t1 = X76LinkageMath.EvaluateRampCylinderStroke(barrel, hinge, closedRod, 32f, out float lenOpen);
            TestRunner.AssertNear(0f, t0, 1e-4f, "closed stroke 0");
            TestRunner.AssertNear(0.5f, tMid, 1e-4f, "mid stroke 0.5");
            TestRunner.AssertNear(1f, t1, 1e-4f, "open stroke 1");
            TestRunner.Assert(lenMid > lenClosed && lenOpen > lenMid && lenOpen - lenClosed > 0.20f,
                "ramp opening extends cylinder monotonically");
        });

        TestRunner.Run("4-livery resolver selects DARPA, BDF, PALA, and SOF cleanly", () =>
        {
            TestRunner.AssertEqual(X76LiveryKind.Darpa, X76LinkageMath.ResolveLivery(null, null), "default DARPA");
            TestRunner.AssertEqual(X76LiveryKind.Bdf, X76LinkageMath.ResolveLivery("Boscali", null), "Boscali faction -> BDF");
            TestRunner.AssertEqual(X76LiveryKind.Pala, X76LinkageMath.ResolveLivery("Primeva", null), "Primeva faction -> PALA");
            TestRunner.AssertEqual(X76LiveryKind.Pala, X76LinkageMath.ResolveLivery("Boscali", "X76_PALA_Splinter"), "explicit PALA livery overrides faction");
            TestRunner.AssertEqual(X76LiveryKind.Darpa, X76LinkageMath.ResolveLivery("Boscali", "X76_DARPA_Charcoal"), "explicit DARPA livery overrides faction");
            TestRunner.AssertEqual(X76LiveryKind.Sof, X76LinkageMath.ResolveLivery("Boscali", "SOF Tactical Slate"), "explicit SOF livery resolves to Sof");
        });

        TestRunner.Run("Airspeed-scheduled TiltTransition holds lift-bearing tilt below wingborne speed", () =>
        {
            TestRunner.AssertNear(62f, X76AutoModeScheduler.ResolveTransitionTiltFloorDeg(0f), 1e-3f, "hover acceleration floor 62 deg");
            float midFloor = X76AutoModeScheduler.ResolveTransitionTiltFloorDeg(48f);
            TestRunner.Assert(midFloor > 35f && midFloor < 50f, "mid-speed floor supports combined rotor+wing lift");
            TestRunner.AssertNear(0f, X76AutoModeScheduler.ResolveTransitionTiltFloorDeg(92f), 1e-3f, "wingborne clears tilt floor to 0 deg");

            var sf = new X76StopFoldState();
            for (int i = 0; i < 150; i++)
                sf.Step(X76StopFoldPhase.StopFoldJetCruise, 0.02f, X76StopFoldState.HoverTiltDeg,
                    X76AutoModeScheduler.ResolveTransitionTiltFloorDeg(35f));

            TestRunner.AssertEqual(X76StopFoldPhase.TiltTransition, sf.Phase, "cannot enter Stop-Fold below wingborne speed");
            TestRunner.Assert(sf.TiltDeg >= 45f, "holds lift-bearing tilt at 35 m/s");
        });

        TestRunner.EndSuite();
    }
}
