using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class GroundDomainTests
{
    private const double Deg = Math.PI / 180.0;

    // General reverse-knee leg fixture for solver invariants.
    private static readonly WalkerLegs Walker = new(3.4f, 1.6f, 0.3f, 2.0f, 2.0f, 0.5f, 1.8f, 0.4f, 0.6f, 0.08f);

    public static void Run()
    {
        TestRunner.BeginSuite("Ground Vehicle Domain (Specs, Suspension, Walker Legs, TW-7 Gait)");

        TestRunner.Run("GroundSpecs: Network order, donors, prefab hashes, models, and bounding radii", () =>
        {
            TestRunner.AssertEqual("ground", GroundSpecs.Subsystem, "One Aircraft subsystem gates every ground vehicle");
            string[] order = { "BS_HLTCommandPost", "BS_MSVCommandPost", "BS_RK6Lasica", "BS_TW7Volot", "BS_LDC8Roj", "BS_KolosCruiser", "BS_DLV2Sokolnik" };
            string[] donors = { "HLT-R", "Truck2-R", "AFV8_IFV", "AFV8_IFV", "Truck2-MLRS", "MBT", "Truck2-L" };
            TestRunner.AssertEqual(order.Length, GroundSpecs.All.Length, "Seven templates registered");

            var hashes = new HashSet<int>();
            for (int i = 0; i < order.Length; i++)
            {
                GroundSpec spec = GroundSpecs.All[i];
                TestRunner.AssertEqual(order[i], spec.JsonKey, "Network index order matches DESIGN");
                TestRunner.AssertEqual(donors[i], spec.DonorKey, spec.JsonKey + " clones expected donor");
                TestRunner.Assert(hashes.Add(spec.PrefabHash) && spec.PrefabHash != 0, spec.JsonKey + " unique PrefabHash");
                TestRunner.Assert(spec.MassKg > 0f && spec.RideHeightM > 0f && spec.Value > 0f, spec.JsonKey + " positive mass/ride/value");
                TestRunner.Assert(spec.Model.StartsWith(spec.ArtPrefix + ".", StringComparison.Ordinal), spec.JsonKey + " model under art prefix");
                TestRunner.Assert(spec.ArmorTier <= 6f, spec.JsonKey + " armor tier targetable by stock weapons");
            }

            TestRunner.AssertNear(0.9f, GroundSpecs.HltCommandPost.RideHeightM, 1e-4f, "HLT CP ride height");
            TestRunner.AssertNear(1.26f, GroundSpecs.MsvCommandPost.RideHeightM, 1e-4f, "MSV CP ride height");
            TestRunner.AssertEqual("BoscaliSummer.Ground.CpHlt.model", GroundSpecs.HltCommandPost.Model, "HLT CP model");
            TestRunner.AssertEqual("BoscaliSummer.Ground.CpMsv.model", GroundSpecs.MsvCommandPost.Model, "MSV CP model");
            TestRunner.AssertNear(3.4f, GroundSpecs.Tw7.RideHeightM, 1e-4f, "TW-7 hip ride height");

            // ComputeMaxRadius scales properly from small IFV through 7 m walker to 42 m land cruiser
            TestRunner.AssertNear(0f, GroundSpecs.HltCommandPost.ComputeMaxRadius(), 1e-5f, "CP keeps donor radius");
            float rk6R = GroundSpecs.Rk6.ComputeMaxRadius();
            float tw7R = GroundSpecs.Tw7.ComputeMaxRadius();
            float ldc8R = GroundSpecs.Ldc8.ComputeMaxRadius();
            float kolosR = GroundSpecs.Kolos.ComputeMaxRadius();
            TestRunner.Assert(rk6R >= 3.5f && rk6R <= 4.5f, $"RK-6 radius {rk6R:0.##}m");
            TestRunner.Assert(tw7R >= 4.4f && tw7R <= 5.0f, $"TW-7 tall radius {tw7R:0.##}m");
            TestRunner.Assert(ldc8R >= 8.0f && ldc8R <= 9.0f, $"LDC-8 radius {ldc8R:0.##}m");
            TestRunner.Assert(kolosR >= 22.0f && kolosR <= 24.5f, $"Kolos cruiser radius {kolosR:0.##}m");
        });

        TestRunner.Run("GroundSuspension: Vanilla sag, spring/damper scaling across all ground vehicles", () =>
        {
            TestRunner.AssertNear(0.1962f, GroundSuspension.Sag, 1e-3f, "stock sag g/50");
            GroundSuspension afv8 = GroundSuspension.Size(1.6f, 30000f);
            TestRunner.AssertNear(1.5e6f, afv8.SpringRate, 1f, "AFV8 spring rate");
            TestRunner.AssertNear(1.5e5f, afv8.DampingRate, 1f, "AFV8 damping rate");
            TestRunner.AssertNear(1.7962f, afv8.Travel, 1e-3f, "AFV8 travel");

            foreach (GroundSpec spec in GroundSpecs.All)
            {
                GroundSuspension s = GroundSuspension.Size(spec.RideHeightM, spec.MassKg);
                TestRunner.AssertNear(spec.RideHeightM, GroundSuspension.RestHeight(s.Travel, s.SpringRate, spec.MassKg), 1e-3f,
                    spec.JsonKey + " rests at ride height");
                TestRunner.Assert(spec.RideHeightM < 2f * s.Travel, spec.JsonKey + " inside active spring band");
                double zeta = s.DampingRate / (2.0 * Math.Sqrt((double)s.SpringRate * spec.MassKg));
                TestRunner.Assert(Math.Abs(zeta - 0.354) < 0.01, $"{spec.JsonKey} damping ratio zeta={zeta:0.###}");
            }

            TestRunner.AssertThrows<ArgumentOutOfRangeException>(() => GroundSuspension.Size(0f, 1000f), "zero ride height rejected");
            TestRunner.AssertThrows<ArgumentOutOfRangeException>(() => GroundSuspension.Size(1f, -5f), "negative mass rejected");
        });

        TestRunner.Run("GroundGait: Two-bone leg solver, shares, phase advance, and gait invariants", () =>
        {
            foreach (var (reach, lift, bob) in new[] { (0f, 0f, 0f), (0.9f, 0f, 0.05f), (-0.9f, 0f, 0f), (0.3f, 0.4f, -0.05f) })
            {
                LegPose pose = GroundGait.Leg(Walker, reach, lift, bob);
                float drop = Walker.HipHeight + bob - Walker.AnkleHeight - lift;
                double down = Math.Sqrt(drop * drop + Walker.FootOutset * Walker.FootOutset);
                (double forward, double depth) = Ankle(Walker, pose);
                TestRunner.Assert(pose.Reached, "target reachable");
                TestRunner.AssertNear(reach, (float)forward, 1e-3f, "ankle forward reach");
                TestRunner.AssertNear((float)down, (float)depth, 1e-3f, "ankle vertical drop");
                TestRunner.AssertNear(0f, pose.Hip + pose.Knee + pose.Ankle, 1e-4f, "sole stays level");
                TestRunner.Assert(pose.Knee > 0f, "reverse knee bends forward");
            }

            LegPose far = GroundGait.Leg(Walker, 6f, 0f, 0f);
            TestRunner.Assert(!far.Reached && float.IsFinite(far.Hip) && float.IsFinite(far.Knee), "out-of-reach clamps finite");

            GroundGait.Shares(0f, 0.5f, Walker.HalfSpan, out float left, out float right);
            TestRunner.AssertNear(1f, left, 1e-5f, "pivot right -> left forward");
            TestRunner.AssertNear(-1f, right, 1e-5f, "pivot right -> right back");

            float metresPerCycle = Walker.Stride / Walker.Duty;
            TestRunner.AssertNear(0.15f, GroundGait.Advance(0.9f, metresPerCycle * 0.25f, 0f, Walker), 1e-4f, "phase wraps [0,1)");
        });

        TestRunner.Run("TW-7 Volot: Rig geometry, joint limits across all paces/turns, and planted foot contact", () =>
        {
            WalkerLegs legs = GroundSpecs.Tw7Legs;
            TestRunner.AssertNear(GroundSpecs.Tw7.RideHeightM, legs.HipHeight, 1e-4f, "hip height == ride height");
            TestRunner.AssertNear((float)Math.Sqrt(0.83 * 0.83 + 1.07 * 1.07), legs.Thigh, 1e-3f, "thigh length");
            TestRunner.AssertNear((float)Math.Sqrt(0.83 * 0.83 + 0.52 * 0.52), legs.Shin, 1e-3f, "shin length");
            TestRunner.Assert(!legs.ReverseKnee, "TW-7 forward knee + rear ankle");

            LegPose rest = GroundGait.Leg(legs, 0f, 0f, 0f);
            TestRunner.Assert(rest.Reached, "TW-7 rest reachable");
            TestRunner.AssertNear(0.83f, (float)(legs.Thigh * Math.Sin(rest.Hip)), 1e-2f, "rest knee forward");
            TestRunner.AssertNear(1.07f, (float)(legs.Thigh * Math.Cos(rest.Hip)), 1e-2f, "rest knee drop");

            float[] paces = { 0f, 0.3f, 1f, 2.5f, 5f, 8f, 12.5f, 14f };
            (float L, float R)[] turns = { (1f, 1f), (1f, -1f), (-1f, 1f), (-1f, -1f), (1f, 0.4f) };
            foreach (float pace in paces)
            {
                foreach ((float shareL, float shareR) in turns)
                {
                    foreach (float idleSign in new[] { 0f, 1f, -1f })
                    {
                        float idle = idleSign * (1f - Math.Min(pace / legs.WalkSpeed, 1f));
                        WalkerLegs paced = GroundGait.Pace(legs, pace);
                        for (float phase = 0f; phase < 1f; phase += 0.02f)
                        {
                            WalkerPose pose = GroundGait.Solve(paced, phase, shareL, shareR, 0.035f * idle, 0.02f * idle);
                            foreach (LegPose leg in new[] { pose.Left, pose.Right })
                            {
                                double hip = (leg.Hip - rest.Hip) / Deg;
                                double knee = (leg.Knee - rest.Knee) / Deg;
                                double ankle = (leg.Ankle - rest.Ankle) / Deg;
                                TestRunner.Assert(leg.Reached, "TW-7 gait pose reachable");
                                TestRunner.Assert(Math.Abs(knee) <= 30.0, $"TW-7 knee {knee:0.##} deg within +-30");
                                TestRunner.Assert(hip >= -40.0 && hip <= 25.0, $"TW-7 hip {hip:0.##} deg within -40..+25");
                                if (leg.Lift == 0f)
                                    TestRunner.Assert(Math.Abs(ankle) <= 30.0, $"TW-7 planted ankle {ankle:0.##} deg within +-30");
                            }
                        }
                    }
                }
            }

            // Planted stance foot tracks ground speed without sliding
            foreach (float v in new[] { 0.8f, 2.5f, 6f, 12.5f })
            {
                WalkerLegs paced = GroundGait.Pace(legs, v);
                const float dt = 0.01f, phase = 0.05f;
                float next = GroundGait.Advance(phase, v * dt, 0f, paced);
                float slide = (GroundGait.Solve(paced, phase, 1f, 1f).Left.Reach -
                               GroundGait.Solve(paced, next, 1f, 1f).Left.Reach) / dt;
                TestRunner.Assert(Math.Abs(slide - v) < 0.002f * v, $"planted stance foot at {v} m/s");
            }
        });

        TestRunner.EndSuite();
    }

    private static (double Forward, double Down) Ankle(in WalkerLegs legs, LegPose pose) =>
        (legs.Thigh * Math.Sin(pose.Hip) + legs.Shin * Math.Sin(pose.Hip + pose.Knee),
         legs.Thigh * Math.Cos(pose.Hip) + legs.Shin * Math.Cos(pose.Hip + pose.Knee));
}
