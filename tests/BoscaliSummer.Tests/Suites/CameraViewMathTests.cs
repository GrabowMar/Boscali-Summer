using System;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Cockpit.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class CameraViewMathTests
{
    // Roughly a small fighter, the Groza gunship and the paramotor, in their own space.
    private static readonly AirframeBox[] Shapes =
    {
        new AirframeBox(new Vec3(-6f, -1.5f, -9f), new Vec3(6f, 3f, 8f), new Vec3(0f, 1.2f, 3.5f)),
        new AirframeBox(new Vec3(-30f, -6f, -32f), new Vec3(30f, 14f, 30f), new Vec3(0f, 2f, 24f)),
        new AirframeBox(new Vec3(-4.7f, -1.3f, -1.3f), new Vec3(4.7f, 7.2f, 1.3f), new Vec3(0f, 0.4f, 0.2f)),
    };

    public static void Run()
    {
        TestRunner.BeginSuite("Camera View Math");

        TestRunner.Run("airframe-mounted views stand outside the airframe and look back over it", () =>
        {
            foreach (AirframeBox box in Shapes)
                foreach (ViewPose pose in new[] { CameraViewMath.Tail(box), CameraViewMath.Wingtip(box), CameraViewMath.Belly(box) })
                {
                    TestRunner.Assert(CameraViewMath.OutOfBox(box, pose.Position, 0.5f).Equals(pose.Position), "outside: " + pose.Position);
                    TestRunner.Assert(pose.LookAt.Z > pose.Position.Z - 0.01f || pose.Position.X > box.Max.X, "looks forward or inward");
                }
            TestRunner.Assert(CameraViewMath.Tail(Shapes[0]).Position.Z < Shapes[0].Min.Z, "tail camera behind the tail");
            TestRunner.Assert(CameraViewMath.Tail(Shapes[0]).Position.Y > Shapes[0].Max.Y, "and above the fin");
            TestRunner.Assert(CameraViewMath.Wingtip(Shapes[1]).Position.X > Shapes[1].Max.X, "past the wingtip");
            TestRunner.Assert(CameraViewMath.Belly(Shapes[1]).Position.Y < Shapes[1].Min.Y, "below the belly");
        });

        TestRunner.Run("a canopy overhead is seen whole, from level", () =>
        {
            AirframeBox kite = Shapes[2];
            TestRunner.Assert(kite.Overhead && !Shapes[0].Overhead && !Shapes[1].Overhead, "only the paramotor");
            ViewPose tail = CameraViewMath.Tail(kite);
            TestRunner.AssertNear(tail.Position.Y, tail.LookAt.Y, 0.001f, "level look");
            float half = tail.Fov * 0.5f;
            float depth = kite.Center.Z - tail.Position.Z;
            float up = (float)Math.Atan2(kite.Max.Y - tail.Position.Y, depth) * Scalar.Rad2Deg;
            TestRunner.Assert(up < half, "canopy inside the frame: " + up);
        });

        TestRunner.Run("pilot view keeps the helmet ahead of the camera and clears the nose", () =>
        {
            AirframeBox box = Shapes[0];
            Vec3 dir = CameraViewMath.PilotDirection(0, box.Eye.X);
            ViewPose open = CameraViewMath.Pilot(box, dir, 0f);
            ViewPose nose = CameraViewMath.Pilot(box, dir, 4f);
            ViewPose far = CameraViewMath.Pilot(box, dir, 50f);
            TestRunner.AssertNear(CameraViewMath.PilotNearest, (open.Position - box.Eye).Length, 0.01f, "open seat");
            TestRunner.AssertNear(4.4f, (nose.Position - box.Eye).Length, 0.01f, "just past the nose");
            TestRunner.AssertNear(CameraViewMath.PilotFarthest, (far.Position - box.Eye).Length, 0.01f, "capped");
            TestRunner.AssertNear(45f, open.Fov, 0.01f, "close in, the normal lens");
            TestRunner.AssertNear(2.07f, 2f * 4.4f * (float)System.Math.Tan(nose.Fov * System.Math.PI / 360.0), 0.01f, "further out, the helmet keeps its size");
            TestRunner.Assert(open.Position.Z > box.Eye.Z && open.LookAt.Z < open.Position.Z, "looking aft at the helmet");
            TestRunner.Assert(CameraViewMath.PilotDirection(0, -0.5f).X < 0f, "offset to the pilot's own side");
        });

        TestRunner.Run("ground camera sits ahead and beside, and moves once well passed", () =>
        {
            Vec3 at = new Vec3(100f, 500f, 100f), heading = new Vec3(0f, 0f, 200f);
            float ahead = CameraViewMath.Ahead(200f, 17f);
            Vec3 spot = CameraViewMath.GroundSpot(at, heading, 200f, 17f, 1f);
            TestRunner.AssertNear(ahead, spot.Z - at.Z, 0.01f, "ahead");
            TestRunner.Assert(spot.X > at.X, "to the right");
            TestRunner.Assert(CameraViewMath.GroundSpot(at, heading, 200f, 17f, -1f).X < at.X, "or to the left");
            TestRunner.Assert(!CameraViewMath.Passed(spot, at, heading, ahead), "not yet: still coming");
            TestRunner.Assert(!CameraViewMath.Passed(spot, spot + new Vec3(0f, 0f, ahead), heading, ahead), "not yet: just past");
            TestRunner.Assert(CameraViewMath.Passed(spot, spot + new Vec3(0f, 0f, ahead * 1.5f), heading, ahead), "passed");
            TestRunner.Assert(CameraViewMath.Passed(spot, spot + new Vec3(ahead * 4f, 0f, 0f), Vec3.Zero, ahead), "lost");
            TestRunner.AssertNear(30f, CameraViewMath.Ahead(0f, 2f), 0.01f, "hover floor");
        });

        TestRunner.Run("lens zooms in with distance, within limits", () =>
        {
            float near = CameraViewMath.LensFov(17f, 100f), far = CameraViewMath.LensFov(17f, 1000f);
            TestRunner.Assert(near > far, "tighter when farther");
            TestRunner.AssertNear(45f, CameraViewMath.LensFov(17f, 5f), 0.001f, "wide clamp");
            TestRunner.AssertNear(1.5f, CameraViewMath.LensFov(2f, 100000f), 0.001f, "long clamp");
        });

        TestRunner.Run("enemy view has both the target and the aircraft in the picture", () =>
        {
            Vec3 target = new Vec3(0f, 1000f, 0f);
            foreach (Vec3 own in new[] { new Vec3(0f, 1000f, -5000f), new Vec3(400f, 1600f, 300f), new Vec3(-200f, 400f, 0f) })
            {
                float fov = CameraViewMath.EnemyFov(8.5f, (own - target).Length);
                Vec3 camera = CameraViewMath.EnemyCamera(own, target, 8.5f, fov);
                Vec3 look = CameraViewMath.Between(camera, own, target, fov);
                TestRunner.Assert(Vec3.Dot(camera - target, own - target) < 0f, "behind the target");
                TestRunner.Assert(Angle(camera, look, own) < fov * 0.5f, "aircraft in frame");
                TestRunner.Assert(Angle(camera, look, target) < fov * 0.5f, "target in frame");
                TestRunner.Assert(Angle(camera, own, target) > 0.5f, "target does not cover the aircraft");
            }
        });

        TestRunner.Run("a ground target keeps the camera above it and the frame holds both", () =>
        {
            Vec3 target = new Vec3(0f, 50f, 0f), own = new Vec3(0f, 1500f, -2000f);
            float fov = CameraViewMath.EnemyFov(8.5f, (own - target).Length);
            Vec3 camera = CameraViewMath.EnemyCameraLow(own, target, 4f, fov);
            TestRunner.Assert(camera.Y > target.Y, "not underground");
            fov = CameraViewMath.HoldBoth(camera, own, target, fov);
            Vec3 look = CameraViewMath.Between(camera, own, target, fov);
            TestRunner.Assert(Angle(camera, look, own) < fov * 0.5f, "aircraft in frame");
            TestRunner.Assert(Angle(camera, look, target) < fov * 0.5f, "target in frame");
        });

        TestRunner.Run("chase camera trails the weapon, even straight down, and never sits in the airframe", () =>
        {
            ViewPose level = CameraViewMath.Chase(Vec3.Zero, Vec3.Forward, 0.2f, out Vec3 up);
            TestRunner.Assert(level.Position.Z < 0f && level.Position.Y > 0f && up.Y > 0.99f, "behind and above");
            ViewPose dive = CameraViewMath.Chase(Vec3.Zero, new Vec3(0f, -1f, 0f), 0.2f, out up);
            TestRunner.Assert(dive.Position.Y > 0f && Math.Abs(Vec3.Dot(up, new Vec3(0f, -1f, 0f))) < 0.01f, "stable diving");
            Vec3 inside = new Vec3(1f, 0f, -1f);
            TestRunner.AssertNear(Shapes[0].Max.Y + 0.5f, CameraViewMath.OutOfBox(Shapes[0], inside, 0.5f).Y, 0.001f, "lifted out");
        });

        TestRunner.EndSuite();
    }

    private static float Angle(Vec3 from, Vec3 a, Vec3 b) =>
        (float)Math.Acos(Scalar.Clamp(Vec3.Dot((a - from).Normalized, (b - from).Normalized), -1f, 1f)) * Scalar.Rad2Deg;
}
