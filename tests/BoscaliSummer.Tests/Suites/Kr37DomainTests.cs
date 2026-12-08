using System;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class Kr37DomainTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("16. KR-37 Rosomakha & KRD-9 Domain Math");

        TestRunner.Run("Airframe 32 AeroParts sum cleanly to 23,000 kg and non-critical booms", () =>
        {
            TestRunner.AssertEqual(32, Kr37Domain.ExteriorParts.Length, "32 exterior AeroParts");
            float sum = 0f;
            bool boomLCritical = true;
            bool boomRCritical = true;
            bool cockpitHas17Mm = false;
            foreach (var p in Kr37Domain.ExteriorParts)
            {
                sum += p.MassKg;
                if (p.Name == "BS_KR37_Boom_L") boomLCritical = p.Critical;
                if (p.Name == "BS_KR37_Boom_R") boomRCritical = p.Critical;
                if (p.Name == "BS_KR37_Fuselage_Cockpit") cockpitHas17Mm = p.ArmorThicknessMm >= 17f;
            }
            TestRunner.Assert(Math.Abs(sum - Kr37Domain.EmptyMassKg) < 0.01f, $"Empty mass sum {sum} == 23000");
            TestRunner.Assert(!boomLCritical && !boomRCritical, "Tail booms must be non-critical");
            TestRunner.Assert(cockpitHas17Mm, "Cockpit tub must carry >= 17mm armor");
        });

        TestRunner.Run("Fuel tank groups sum to 9,800 kg and VAL 22.5% fuel stays under VTO MTOW", () =>
        {
            TestRunner.AssertEqual(4, Kr37Domain.FuelTankGroups.Length, "4 fuel tank groups");
            float fuel = 0f;
            foreach (var t in Kr37Domain.FuelTankGroups) fuel += t.CapacityKg;
            TestRunner.Assert(Math.Abs(fuel - Kr37Domain.FuelInternalKg) < 0.01f, $"Fuel sum {fuel} == 9800");
            float valFuel = Kr37Domain.FuelInternalKg * Kr37Domain.ValPresetFuelRatio;
            float valKrd9 = Kr37Domain.DorsalCellCount * Kr37Domain.Krd9MassKg; // 1120 kg
            float valExt = 2f * 105f + 2f * 385f; // 2x AAM + 2x RKT = 980 kg
            float valTow = Kr37Domain.OewKg + valFuel + valKrd9 + valExt; // ~28005 kg
            TestRunner.Assert(Kr37Domain.FitsVtoMtow(valTow), $"VAL TOW {valTow:F0} <= {Kr37Domain.VtoMtowKg}");
        });

        TestRunner.Run("Hover moment balance 17.01*3.69 vs 16.72*3.76 and AB lockout <= 0.3", () =>
        {
            float front = Kr37Domain.HoverMomentFrontTfM;
            float rear = Kr37Domain.HoverMomentRearTfM;
            TestRunner.Assert(Math.Abs(front - 62.7669f) < 0.05f, $"Front moment {front}");
            TestRunner.Assert(Math.Abs(rear - 62.8672f) < 0.05f, $"Rear moment {rear}");
            TestRunner.Assert(Kr37Domain.HoverMomentImbalanceFraction < 0.005f, "Hover moment balanced within 0.5%");

            TestRunner.Assert(Kr37Domain.IsAfterburnerLockedOut(0.0f), "Hover axis 0 locks out AB");
            TestRunner.Assert(Kr37Domain.IsAfterburnerLockedOut(0.3f), "Boundary axis 0.3 locks out AB");
            TestRunner.Assert(!Kr37Domain.IsAfterburnerLockedOut(0.5f), "STO axis 0.5 allows AB");
            TestRunner.Assert(!Kr37Domain.IsAfterburnerLockedOut(1.0f), "Cruise axis 1.0 allows AB");
        });

        TestRunner.Run("3-bearing swivel nozzle kinematics satisfy symmetry and vertical-plane alignment", () =>
        {
            foreach (float theta in new[] { 0f, 32f, 45f, 90f })
            {
                var l = Kr37Domain.Compute3BsmAngles(theta, isPort: true);
                var r = Kr37Domain.Compute3BsmAngles(theta, isPort: false);
                TestRunner.Assert(Math.Abs(l.Phi1Deg + r.Phi1Deg) < 0.01f, $"Phi1 symmetric at {theta}");
                TestRunner.Assert(Math.Abs(l.Phi2Deg + r.Phi2Deg) < 0.01f, $"Phi2 symmetric at {theta}");
                TestRunner.Assert(Math.Abs(l.Phi3Deg + r.Phi3Deg) < 0.01f, $"Phi3 symmetric at {theta}");
            }
            var hoverL = Kr37Domain.Compute3BsmAngles(90f, isPort: true);
            TestRunner.Assert(Math.Abs(hoverL.Phi1Deg) < 0.1f && Math.Abs(hoverL.Phi2Deg) < 0.1f && Math.Abs(hoverL.Phi3Deg) < 0.1f,
                "At theta=90, two 45-deg elbows add inline (0, 0, 0)");
            var cruiseL = Kr37Domain.Compute3BsmAngles(0f, isPort: true);
            TestRunner.Assert(Math.Abs(Math.Abs(cruiseL.Phi2Deg) - 180f) < 0.1f, "At theta=0, |phi2|=180 deg");
            var stoL = Kr37Domain.Compute3BsmAngles(32f, isPort: true);
            TestRunner.Assert(stoL.Phi2Deg < -90f && stoL.Phi2Deg > -180f, "At theta=32, phi2 smoothly intermediate");
        });

        TestRunner.Run("Wing-fold interlocks and takeoff auto-unfold checks", () =>
        {
            TestRunner.Assert(Kr37Domain.EvaluateWingFoldBlock(isAirborne: false, speedMs: 0f, gearDeployed: true) == null,
                "Allowed parked on deck with gear down");
            TestRunner.Assert(Kr37Domain.EvaluateWingFoldBlock(isAirborne: true, speedMs: 0f, gearDeployed: true) != null,
                "Blocked while airborne");
            TestRunner.Assert(Kr37Domain.EvaluateWingFoldBlock(isAirborne: false, speedMs: 25f, gearDeployed: true) != null,
                "Blocked above 18 m/s");
            TestRunner.Assert(Kr37Domain.EvaluateWingFoldBlock(isAirborne: false, speedMs: 0f, gearDeployed: false) != null,
                "Blocked with gear retracted");
            TestRunner.Assert(Kr37Domain.ShouldAutoUnfold(isFolded: true, isAirborne: false, gearDeployed: true, throttle: 0.85f, speedMs: 5f),
                "High throttle triggers auto-unfold protection");
        });

        TestRunner.Run("Dorsal KRD-9 launch envelope, 8.0m motor hold, and T+0.45s wing unfold", () =>
        {
            TestRunner.Assert(Kr37Domain.CanLaunchDorsalKrd9(0.75f, 0.8f, isHovering: false, out _), "Subsonic level valid");
            TestRunner.Assert(Kr37Domain.CanLaunchDorsalKrd9(0.05f, 0.1f, isHovering: true, out _), "Hover overrides low G");
            TestRunner.Assert(!Kr37Domain.CanLaunchDorsalKrd9(0.86f, 1.0f, isHovering: false, out string machBlk) && machBlk != null,
                "Mach > 0.85 blocked");
            TestRunner.Assert(!Kr37Domain.CanLaunchDorsalKrd9(0.50f, 0.25f, isHovering: false, out _), "Low G < 0.3 blocked");
            TestRunner.Assert(!Kr37Domain.CanLaunchDorsalKrd9(0.50f, 1.25f, isHovering: false, out _), "High G > 1.2 blocked");

            TestRunner.Assert(!Kr37Domain.ShouldIgniteKrd9Motor(7.99f), "Motor held below 8.0m");
            TestRunner.Assert(Kr37Domain.ShouldIgniteKrd9Motor(8.00f), "Motor ignites at >= 8.0m");

            TestRunner.Assert(!Kr37Domain.IsKrd9WingUnfolded(0.44f), "Wing stowed before T+0.45s");
            TestRunner.Assert(Kr37Domain.IsKrd9WingUnfolded(0.45f), "Wing unfolds at T+0.45s");
            TestRunner.Assert(Math.Abs(Kr37Domain.ComputeKrd9WingStowDeg(0.20f) - 90f) < 0.01f, "Stowed angle 90 deg");
            TestRunner.Assert(Math.Abs(Kr37Domain.ComputeKrd9WingStowDeg(0.60f)) < 0.01f, "Deployed angle 0 deg");
        });
    }
}
