using System;
using BoscaliSummer.Core.Ai.Flight.Guidance;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Tests.Suites;

internal static class HomeOrbitHoldTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("HomeOrbitHold (mothership drone-link orbit & hover)");

        TestRunner.Run("Fixed-wing capture places orbit center starboard with smooth forward-right entry", () =>
        {
            Vec3 pos = new Vec3(0f, 2500f, 1000f);
            Vec3 fwd = new Vec3(0f, 0f, 1f); // North
            HomeOrbitHold hold = HomeOrbitHold.Capture(pos, fwd, radarAlt: 2400f, isRotary: false);

            TestRunner.Assert(!hold.IsRotary, "fixed-wing hold is not rotary");
            TestRunner.AssertNear(HomeOrbitHold.DefaultOrbitRadiusM, hold.Center.X, 0.1f, "center placed starboard (+X)");
            TestRunner.AssertNear(1000f, hold.Center.Z, 0.1f, "center shares entry Z");
            TestRunner.AssertNear(2500f, hold.Altitude, 0.1f, "safe altitude preserved");

            Vec3 aim = hold.AimPoint(pos, 2400f, out bool climbing);
            TestRunner.Assert(!climbing, "not climbing at high AGL");
            Vec3 toAim = (aim - pos).Horizontal.Normalized;
            TestRunner.Assert(Vec3.Dot(toAim, fwd) > 0.8f, $"entry aim should point mostly forward (dot={Vec3.Dot(toAim, fwd):0.##})");
            TestRunner.Assert(toAim.X > 0.1f, $"entry aim should curve starboard (x={toAim.X:0.##})");
        });

        TestRunner.Run("Fixed-wing 600s simulated orbit stays bounded near launch instead of breaking 40 km link", () =>
        {
            // Attacker at 180 m/s hugs the 3.2 km orbit closely; fast jet at 260 m/s stays bounded on its bank-limited circle.
            static float SimulateMaxDrift(float speed, float bankTan, float seconds)
            {
                Vec3 launch = new Vec3(0f, 2500f, 2000f);
                Vec3 pos = launch;
                Vec3 vel = new Vec3(0f, 0f, speed);
                HomeOrbitHold hold = HomeOrbitHold.Capture(pos, vel.Normalized, radarAlt: 2500f, isRotary: false);

                float maxDist = 0f;
                float dt = 0.25f;
                float maxTurnRate = 9.81f * bankTan / speed;
                int steps = (int)(seconds / dt);

                for (int step = 0; step < steps; step++)
                {
                    Vec3 aim = hold.AimPoint(pos, 2500f, out _);
                    Vec3 wantDir = (aim - pos).Horizontal.Normalized;
                    Vec3 curDir = vel.Horizontal.Normalized;
                    float crossY = curDir.Z * wantDir.X - curDir.X * wantDir.Z;
                    float dot = Scalar.Clamp(Vec3.Dot(curDir, wantDir), -1f, 1f);
                    float angle = (float)Math.Atan2(crossY, dot);
                    float turn = Scalar.Clamp(angle, -maxTurnRate * dt, maxTurnRate * dt);
                    float c = (float)Math.Cos(turn);
                    float s = (float)Math.Sin(turn);
                    Vec3 nextDir = new Vec3(curDir.X * c + curDir.Z * s, 0f, -curDir.X * s + curDir.Z * c).Normalized;
                    vel = nextDir * speed;
                    pos = pos + vel * dt;

                    float dist = (pos - launch).Horizontal.Length;
                    if (dist > maxDist) maxDist = dist;
                }
                return maxDist;
            }

            float attackerMax = SimulateMaxDrift(speed: 180f, bankTan: 1.19f, seconds: 600f); // ~50 deg bank
            TestRunner.Assert(attackerMax < 8000f,
                $"attacker orbit must stay tightly bounded over 10 min (maxDist={attackerMax:0} m)");

            float fighterMax = SimulateMaxDrift(speed: 260f, bankTan: 1.19f, seconds: 600f); // ~50 deg bank -> R_min ~5.8 km, diameter ~11.6 km
            TestRunner.Assert(fighterMax < 14000f,
                $"fast fighter orbit must stay well inside 40 km link over 10 min (maxDist={fighterMax:0} m)");
        });

        TestRunner.Run("Low-altitude capture and rising terrain trigger safe altitude lift", () =>
        {
            Vec3 pos = new Vec3(100f, 120f, 200f);
            HomeOrbitHold hold = HomeOrbitHold.Capture(pos, Vec3.Forward, radarAlt: 50f, isRotary: false);
            TestRunner.AssertNear(370f, hold.Altitude, 0.1f, "capture lifts target altitude to 300 m AGL");

            Vec3 ridgePos = new Vec3(100f, 500f, 200f);
            Vec3 aim = hold.AimPoint(ridgePos, radarAlt: 120f, out bool climbing);
            TestRunner.Assert(climbing, "rising mountain triggers terrain climb");
            TestRunner.AssertNear(680f, aim.Y, 0.1f, "aim point climbs to 300 m above mountain");
        });

        TestRunner.Run("Rotary capture holds station at capture position with 80 m AGL floor", () =>
        {
            Vec3 pos = new Vec3(-400f, 60f, 800f);
            HomeOrbitHold hold = HomeOrbitHold.Capture(pos, Vec3.Right, radarAlt: 20f, isRotary: true);

            TestRunner.Assert(hold.IsRotary, "rotary flag preserved");
            TestRunner.AssertNear(-400f, hold.Center.X, 0.1f, "hover X stays at capture point");
            TestRunner.AssertNear(800f, hold.Center.Z, 0.1f, "hover Z stays at capture point");
            TestRunner.AssertNear(120f, hold.Altitude, 0.1f, "hover altitude raised to 80 m AGL");

            Vec3 aim = hold.AimPoint(new Vec3(-380f, 120f, 810f), radarAlt: 80f, out bool climbing);
            TestRunner.Assert(!climbing, "safe AGL does not climb");
            TestRunner.AssertNear(-400f, aim.X, 0.1f, "rotary aim returns to capture X");
            TestRunner.AssertNear(800f, aim.Z, 0.1f, "rotary aim returns to capture Z");
        });

        TestRunner.Run("HoldSpeed caps supersonic entry to corner cruise and protects against stall", () =>
        {
            float fast = HomeOrbitHold.HoldSpeed(currentSpeed: 380f, minAirframeSpeed: 75f, cornerSpeed: 220f);
            TestRunner.AssertNear(209f, fast, 0.5f, "caps fast jet entry to 0.95x corner speed");

            float slow = HomeOrbitHold.HoldSpeed(currentSpeed: 70f, minAirframeSpeed: 80f, cornerSpeed: 220f);
            TestRunner.AssertNear(108f, slow, 0.5f, "lifts slow entry to 1.35x min speed");

            float mid = HomeOrbitHold.HoldSpeed(currentSpeed: 165f, minAirframeSpeed: 80f, cornerSpeed: 220f);
            TestRunner.AssertNear(165f, mid, 0.5f, "preserves safe mid-band speed");
        });

        TestRunner.Run("Degenerate inputs produce finite, valid hold outputs", () =>
        {
            HomeOrbitHold hold = HomeOrbitHold.Capture(new Vec3(10f, 500f, 20f), Vec3.Zero, radarAlt: float.NaN, isRotary: false, radius: -5f);
            Vec3 aim = hold.AimPoint(hold.Center, float.PositiveInfinity, out bool climbing);
            TestRunner.Assert(!climbing, "infinite radarAlt does not climb");
            TestRunner.Assert(Scalar.IsFinite(aim.X) && Scalar.IsFinite(aim.Y) && Scalar.IsFinite(aim.Z), "aim point is finite");
            float spd = HomeOrbitHold.HoldSpeed(float.NaN, float.NaN, float.NaN);
            TestRunner.Assert(Scalar.IsFinite(spd) && spd >= HomeOrbitHold.MinHoldSpeedMps, "hold speed is finite and above floor");
        });
    }
}
