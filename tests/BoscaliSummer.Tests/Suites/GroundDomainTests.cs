using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class GroundDomainTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Ground Vehicle Domain (Specs, Suspension, TW-7 Gait)");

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
            TestRunner.AssertNear(GroundSpecs.Tw7.RideHeightM, Tw7Rig.HipHeight, 1e-4f, "the gait's hip height == ride height");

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

        TestRunner.Run("TW-7 gait: planted feet stay put and every joint stays in the model, whatever the hull does", () =>
        {
            // m/s, deg/s, seconds: stand, walk, run, stop, turn on the spot, reverse, run and turn, fast walk and turn, stop
            (float Speed, float Yaw, float Seconds)[] drive =
            {
                (0f, 0f, 1f), (2f, 0f, 4f), (13.9f, 0f, 6f), (0f, 0f, 5f), (0f, 40f, 4f), (-3f, 0f, 4f), (12.5f, 25f, 5f),
                (3.5f, -30f, 4f), (0f, 0f, 3f),
            };
            foreach (float dt in new[] { 1f / 60f, 1f / 30f })
            {
                var hull = new Hull();
                foreach (var (speed, yaw, seconds) in drive) hull.Drive(seconds, dt, speed, yaw);
            }
        });

        TestRunner.Run("TW-7 gait: longer strides with speed at under two steps a second, both feet off the ground only running", () =>
        {
            float last = 0f;
            foreach (float speed in new[] { 2f, 3.5f, 5f, 8f, 12.5f, 13.9f })
            {
                var hull = new Hull();
                hull.Drive(6f, 1f / 60f, speed, 0f);
                hull.Flight = hull.Steps = 0;
                hull.Drive(10f, 1f / 60f, speed, 0f);
                float rate = hull.Steps / 10f, cycle = speed * 2f / rate;
                TestRunner.Assert(rate <= 2f, $"{speed} m/s: {rate:0.00} steps a second");
                TestRunner.Assert(cycle > last + 0.5f, $"{speed} m/s: {cycle:0.0} m a cycle, after {last:0.0}");
                TestRunner.Assert(speed < 4f == (hull.Flight == 0), $"{speed} m/s: {hull.Flight} frames with both feet up");
                last = cycle;
            }
        });

        TestRunner.Run("TW-7 gait: after a jump of the hull a run carries on as a run", () =>
        {
            var walker = new Tw7Walker();
            Tw7Pose before = default;
            for (int i = 0; i < 180; i++) before = walker.Step(1f / 60f, 12.5f, 0f, 0f, 12.5f / 60f, 0f);
            Tw7Pose after = walker.Step(1f / 60f, 12.5f, 0f, 0f, 40f, 0f); // back inside 1 km, or a long frame
            TestRunner.Assert(walker.Stepping && walker.Pace > 12f, $"still running, pace {walker.Pace:0.0}");
            TestRunner.AssertNear(before.Lean, after.Lean, 0.5f, "keeps its lean");
        });

        TestRunner.Run("TW-7 gait: after a run the feet settle back to where they stand", () =>
        {
            var hull = new Hull();
            hull.Drive(5f, 1f / 60f, 12.5f, 0f);
            hull.Drive(3.2f + 2.5f, 1f / 60f, 0f, 0f); // 3.2 s to brake, then 2.5 s to settle
            TestRunner.Assert(!hull.Stepping, "stands");
            foreach ((Tw7Leg leg, float side) in new[] { (hull.Pose.Left, -1f), (hull.Pose.Right, 1f) })
            {
                TestRunner.Assert(leg.Planted, "foot down");
                TestRunner.AssertNear(side * Tw7Rig.HalfSpan, leg.X, 0.2f, "under its hip");
                TestRunner.AssertNear(Tw7Rig.RestReach, leg.Z, 0.2f, "where the model stands");
            }
        });

        TestRunner.EndSuite();
    }

    // A hull driving the walker as the game does: speed and turn rate ramp to what is asked, and the walker hears what
    // the hull moved. Every frame checks that planted feet have not moved on the ground and that the joint angles, which
    // the model takes, put the foot where the gait says.
    private sealed class Hull
    {
        private readonly Tw7Walker walker = new();
        private readonly (double X, double Z, double Yaw, bool Planted)[] feet = new (double, double, double, bool)[2];
        private readonly double[] brush = new double[2]; // m a swinging foot has travelled just off the ground
        private double x, z, heading; // in the world; heading in degrees, right positive
        private float speed, yaw, movedZ, turned;

        public Tw7Pose Pose;
        public int Flight, Steps;
        public bool Stepping => walker.Stepping;

        public void Drive(float seconds, float dt, float toSpeed, float toYaw)
        {
            for (float t = 0f; t < seconds; t += dt)
            {
                speed += Math.Clamp(toSpeed - speed, -4f * dt, 4f * dt);
                yaw += Math.Clamp(toYaw - yaw, -90f * dt, 90f * dt);
                x += movedZ * Math.Sin(heading * Math.PI / 180.0);
                z += movedZ * Math.Cos(heading * Math.PI / 180.0);
                heading += turned;
                Pose = walker.Step(dt, speed, yaw, 0f, movedZ, turned);
                movedZ = speed * dt;
                turned = yaw * dt;
                Check(0, Pose.Left, -1f);
                Check(1, Pose.Right, 1f);
                if (!Pose.Left.Planted && !Pose.Right.Planted) Flight++;
            }
        }

        private void Check(int i, in Tw7Leg leg, float side)
        {
            TestRunner.Assert(leg.Within, $"joints at {speed:0.0} m/s: hip {leg.Hip:0} knee {leg.Knee:0} ankle {leg.Ankle:0} toe {leg.Toe:0}");
            var (fx, fy, fz) = Foot(Pose, leg, side);
            TestRunner.Assert(Math.Abs(fx - leg.X) < 0.01f && Math.Abs(fy - leg.Y) < 0.01f && Math.Abs(fz - leg.Z) < 0.01f,
                $"angles put the foot at ({fx:0.00}, {fy:0.00}, {fz:0.00}), gait at ({leg.X:0.00}, {leg.Y:0.00}, {leg.Z:0.00})");

            double c = Math.Cos(heading * Math.PI / 180.0), s = Math.Sin(heading * Math.PI / 180.0);
            var now = (X: x + leg.X * c + leg.Z * s, Z: z - leg.X * s + leg.Z * c, Yaw: heading + leg.ToeYaw, leg.Planted);
            if (now.Planted && feet[i].Planted)
                TestRunner.Assert(Math.Abs(now.X - feet[i].X) < 0.005 && Math.Abs(now.Z - feet[i].Z) < 0.005 &&
                    Math.Abs(now.Yaw - feet[i].Yaw) < 0.1, $"planted foot slid at {speed:0.0} m/s, {yaw:0} deg/s");
            if (!now.Planted && feet[i].Planted) Steps++;
            if (!now.Planted && leg.Y < -Tw7Rig.HipHeight + Tw7Rig.PivotHeight + 0.05f)
                brush[i] += Math.Sqrt((now.X - feet[i].X) * (now.X - feet[i].X) + (now.Z - feet[i].Z) * (now.Z - feet[i].Z));
            if (now.Planted && !feet[i].Planted)
            {
                TestRunner.Assert(brush[i] < 0.6, $"foot brushed {brush[i]:0.00} m over the ground at {speed:0.0} m/s before landing");
                brush[i] = 0.0;
            }
            feet[i] = now;
        }

        // The foot pivot from the joint angles, as the scene's transforms compose them.
        private static (float X, float Y, float Z) Foot(in Tw7Pose pose, in Tw7Leg leg, float side)
        {
            float a = Tw7Rig.ThighRest + leg.Hip, b = Tw7Rig.ShinRest + leg.Hip + leg.Knee;
            float c = Tw7Rig.TarsusRest + leg.Hip + leg.Knee + leg.Ankle;
            float down = Tw7Rig.Thigh * Cos(a) + Tw7Rig.Shin * Cos(b) + Tw7Rig.Tarsus * Cos(c);
            float x = side * Tw7Rig.HalfSpan + down * Sin(leg.Splay), y = -down * Cos(leg.Splay);
            float z = Tw7Rig.Thigh * Sin(a) + Tw7Rig.Shin * Sin(b) + Tw7Rig.Tarsus * Sin(c);
            (x, y) = (x * Cos(pose.Roll) - y * Sin(pose.Roll), x * Sin(pose.Roll) + y * Cos(pose.Roll));
            (y, z) = (y * Cos(pose.Pitch) - z * Sin(pose.Pitch), y * Sin(pose.Pitch) + z * Cos(pose.Pitch));
            (x, z) = (x * Cos(pose.Yaw) + z * Sin(pose.Yaw), z * Cos(pose.Yaw) - x * Sin(pose.Yaw));
            return (x + pose.X, y + pose.Y, z + pose.Z);
        }

        private static float Sin(float degrees) => MathF.Sin(degrees * MathF.PI / 180f);
        private static float Cos(float degrees) => MathF.Cos(degrees * MathF.PI / 180f);
    }
}
