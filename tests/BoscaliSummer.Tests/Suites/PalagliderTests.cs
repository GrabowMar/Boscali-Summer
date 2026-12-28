using System;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Tests.Suites;

// Flies the Palaglider's force model as one rigid body, stepped as the game steps it, and compares it with the blueprint.
internal static class PalagliderTests
{
    internal sealed class Flight
    {
        internal const float Dt = .02f, Rho = 1.225f;
        internal Vector3 X = new Vector3(1f, 0f, 0f), Y = Vector3.up, Z = Vector3.forward, Velocity, Spin, Position, Wind;
        internal float Throttle, Pitch, Roll, Yaw, Brake, Wing = 1f, Ground = -999f, OnWheels;
        internal int Contacts;

        internal Flight(float speed, float sink = 0f) => Velocity = new Vector3(0f, -sink, speed);

        internal Vector3 Body(Vector3 w) => new Vector3(Vector3.Dot(w, X), Vector3.Dot(w, Y), Vector3.Dot(w, Z));
        internal Vector3 World(Vector3 b) => X * b.x + Y * b.y + Z * b.z;

        internal void Fly(float seconds, Action<Flight> each = null)
        {
            for (int i = 0; i < seconds / Dt; i++)
            {
                float turn = PalagliderDomain.Turning(Pitch, Roll);
                PalagliderDomain.Controls(Pitch, turn, out float left, out float right, out float bar);
                PalagliderDomain.Load load = PalagliderDomain.Forces(Body(Velocity - Wind), Spin, Rho, Throttle, left, right, bar, Wing, OnWheels);
                Vector3 force = load.Force, torque = load.Torque + PalagliderDomain.Servos(Spin, Body(Vector3.up), Speed, turn, Throttle, Wing * (1f - OnWheels));
                Vector3 up = Body(Vector3.up);
                Contacts = 0;
                for (int w0 = 0; w0 < 3; w0++)
                {
                    Vector3 at = PalagliderDomain.Wheels[w0] - up * PalagliderDomain.WheelRadius;
                    float depth = Ground - (Position + World(at)).y;
                    if (depth <= 0f) continue;
                    Contacts++;
                    Vector3 arm = at - PalagliderDomain.CenterOfMass;
                    Vector3 f = PalagliderDomain.WheelForce(depth, Body(Velocity) + Vector3.Cross(Spin, arm), up,
                        w0 == PalagliderDomain.NoseWheel ? PalagliderDomain.Steer(Yaw, Speed) : 0f, w0 == PalagliderDomain.NoseWheel ? 0f : Brake);
                    force += f; torque += Vector3.Cross(arm, f);
                }
                OnWheels = Mathf.MoveTowards(OnWheels, Contacts > 0 ? 1f : 0f, Dt / .5f);
                Wing = PalagliderDomain.Inflate(Wing, Velocity.magnitude, Contacts > 0, Dt);
                Velocity += (World(force) / PalagliderDomain.Mass + new Vector3(0f, -9.81f, 0f)) * Dt;
                Vector3 inertia = PalagliderDomain.Inertia;
                Spin += new Vector3(torque.x / inertia.x, torque.y / inertia.y, torque.z / inertia.z) * Dt;
                Vector3 w = World(Spin) * Dt;
                Vector3 y = Y + Vector3.Cross(w, Y), z = (Z + Vector3.Cross(w, Z)).normalized;
                X = Vector3.Cross(y, z).normalized;
                Y = Vector3.Cross(z, X);
                Z = z;
                Position += Velocity * Dt;
                each?.Invoke(this);
            }
        }

        internal float Speed => (Velocity - Wind).magnitude;
        internal float Climb => Velocity.y;
        internal float Bank => Mathf.Atan2(-X.y, Y.y) * Mathf.Rad2Deg;
        internal float Nose => Mathf.Atan2(Z.y, Mathf.Sqrt(Z.x * Z.x + Z.z * Z.z)) * Mathf.Rad2Deg;
        internal float Track => Mathf.Atan2(Velocity.x, Velocity.z) * Mathf.Rad2Deg;
    }

    private static Flight Settled(float throttle = 0f, float pitch = 0f, float roll = 0f, float seconds = 60f)
    {
        var f = new Flight(PalagliderDomain.TrimSpeed) { Throttle = throttle, Pitch = pitch, Roll = roll };
        f.Fly(seconds);
        return f;
    }

    private static Flight Parked()
    {
        var f = new Flight(0f) { Ground = 0f, Position = new Vector3(0f, PalagliderDomain.HangHeight, 0f), Wing = 0f, OnWheels = 1f };
        f.Fly(2f);
        return f;
    }

    // Turn rate, bank and radius over the last seconds of a settled turn.
    private static (float bank, float radius, float sink, float wobble) Turn(float roll, float throttle, float pitch = 0f)
    {
        Flight f = Settled(throttle, pitch, roll, 40f);
        float turned = 0f, last = f.Track, low = 999f, high = -999f, speed = 0f, climb = 0f; int n = 0;
        f.Fly(20f, s =>
        {
            turned += Mathf.DeltaAngle(last, s.Track); last = s.Track; n++;
            low = Mathf.Min(low, s.Bank); high = Mathf.Max(high, s.Bank); climb += s.Climb;
            speed += Mathf.Sqrt(s.Velocity.x * s.Velocity.x + s.Velocity.z * s.Velocity.z);
        });
        float rate = turned / 20f * Mathf.Deg2Rad;
        return ((low + high) / 2f, speed / n / Mathf.Max(Mathf.Abs(rate), 1e-4f) * Mathf.Sign(rate), -climb / n, high - low);
    }

    public static void Run()
    {
        TestRunner.BeginSuite("Palaglider: flight against the blueprint");

        TestRunner.Run("Hands off it glides at 11 m/s, sinks 1.3 m/s; push is faster, pull is slower, neither falls", () =>
        {
            Flight trim = Settled(), fast = Settled(0f, 1f), slow = Settled(0f, -1f);
            TestRunner.AssertNear(PalagliderDomain.TrimSpeed, trim.Speed, .7f, "trim speed");
            TestRunner.AssertNear(1.30f, -trim.Climb, .15f, "trim sink");
            TestRunner.AssertNear(PalagliderDomain.FastSpeed, fast.Speed, .7f, "fast speed");
            TestRunner.AssertNear(2.1f, -fast.Climb, .3f, "fast sink");
            TestRunner.AssertNear(PalagliderDomain.StallSpeed, slow.Speed, .7f, "slow speed");
            TestRunner.Assert(-slow.Climb < 2f, $"full pull sinks {-slow.Climb}");
        });

        TestRunner.Run("Full power climbs at 3 m/s and a third holds height", () =>
        {
            TestRunner.AssertNear(2.96f, Settled(1f).Climb, .4f, "climb");
            TestRunner.AssertNear(0f, Settled(.3f).Climb, .3f, "level");
        });

        TestRunner.Run("Full stick turns in about 22 m, the same both ways, and levels out when let go", () =>
        {
            var right = Turn(1f, .3f);
            var left = Turn(-1f, .3f);
            TestRunner.AssertNear(43f, right.bank, 4f, "lean");
            TestRunner.AssertNear(22f, right.radius, 4f, "radius");
            TestRunner.AssertNear(-right.radius, left.radius, .5f, "left radius");
            TestRunner.Assert(right.wobble < 1f, $"wobble {right.wobble}");
            Flight f = Settled(.3f, 0f, 1f, 20f);
            f.Roll = 0f;
            f.Fly(8f);
            TestRunner.AssertNear(0f, f.Bank, 1f, "bank after letting go");
        });

        TestRunner.Run("Full stick never stalls half the wing, at any power, pulled or pushed", () =>
        {
            foreach (float throttle in new[] { 0f, .3f, 1f })
                foreach (float pitch in new[] { -1f, 0f, 1f })
                {
                    var t = Turn(1f, throttle, pitch);
                    TestRunner.Assert(t.radius > 15f && t.radius < 60f && t.bank > 10f && t.sink < 3f,
                        $"power {throttle}, stick {pitch}: lean {t.bank}, radius {t.radius}, sink {t.sink}");
                }
            foreach (float throttle in new[] { 0f, .3f, 1f })
                foreach (float held in new[] { 1f, 2f, 5f, 10f })
                {
                    Flight f = Settled(throttle, 0f, 1f, held);
                    f.Roll = -1f;
                    f.Fly(12f);
                    TestRunner.AssertNear(-43f, f.Bank, 5f, $"power {throttle}, full stick reversed after {held} s: lean");
                }
        });

        TestRunner.Run("Sudden full power and a 6 m/s side gust die out", () =>
        {
            Flight f = Settled(.3f);
            float most = 0f;
            f.Wind = new Vector3(6f, 0f, 0f);
            f.Fly(20f, s => most = Mathf.Max(most, Mathf.Abs(s.Bank)));
            TestRunner.Assert(most < 50f && Mathf.Abs(f.Bank) < 2f, $"gust: most {most}, end {f.Bank}");
            f = Settled(.3f);
            f.Throttle = 1f;
            most = 0f;
            f.Fly(40f, s => most = Mathf.Max(most, s.Nose));
            TestRunner.Assert(most < 38f, $"power swing {most}");
            TestRunner.AssertNear(21f, f.Nose, 2.5f, "nose at full power");
        });

        TestRunner.Run("Takes off within 25 m, shorter into wind", () =>
        {
            float Roll(float wind)
            {
                Flight f = Parked();
                f.Wind = new Vector3(0f, 0f, -wind);
                f.Throttle = 1f;
                float off = -1f;
                f.Fly(15f, s =>
                {
                    s.Pitch = s.Speed > 7.5f && s.Position.y < 3f ? -.5f : 0f;
                    if (off < 0f && s.Position.y > PalagliderDomain.HangHeight + .3f) off = s.Position.z;
                });
                TestRunner.Assert(f.Position.y > 10f, $"height after 15 s {f.Position.y}");
                return off;
            }
            float calm = Roll(0f), windy = Roll(3f);
            TestRunner.Assert(calm > 5f && calm < 25f && windy < calm, $"roll {calm}, in wind {windy}");
        });

        TestRunner.Run("Flares, lands softly on its wheels and stops upright within 15 m", () =>
        {
            Flight f = Settled();
            f.Position = new Vector3(0f, 12f, 0f);
            f.Ground = 0f;
            float down = -1f, sink = 0f;
            f.Fly(25f, s =>
            {
                s.Pitch = s.Position.y < 2.2f ? -1f : s.Position.y < 3.2f ? -.5f : 0f;
                if (s.Contacts == 0 || down >= 0f) return;
                down = s.Position.z; sink = -s.Velocity.y; s.Brake = 1f;
            });
            TestRunner.Assert(down > 0f && sink < 1f, $"touchdown sink {sink}");
            TestRunner.Assert(f.Position.z - down < 15f && Mathf.Abs(f.Velocity.z) < .1f, $"roll out {f.Position.z - down}");
            TestRunner.Assert(f.Contacts == 3 && Mathf.Abs(f.Bank) < 1f && Mathf.Abs(f.Nose) < 2f, "upright on three wheels");
        });

        TestRunner.Run("The head looks a little down ahead, level behind and straight up at the wing", () =>
        {
            TestRunner.AssertNear(12f, PalagliderDomain.HeadTilt(0f, 0f), .1f, "ahead");
            TestRunner.AssertNear(0f, PalagliderDomain.HeadTilt(0f, 180f), .1f, "behind");
            TestRunner.AssertNear(-90f, PalagliderDomain.HeadTilt(-65f, 0f), .1f, "wing");
            TestRunner.AssertNear(77f, PalagliderDomain.HeadTilt(65f, 0f), .1f, "boots");
        });

        TestRunner.Run("Parked in a strong wind the wing stays on the ground and the trike where it is", () =>
        {
            Flight f = Parked();
            f.Wind = new Vector3(0f, 0f, -12f);
            f.Brake = 1f;
            f.Fly(10f);
            TestRunner.Assert(f.Wing == 0f && Mathf.Abs(f.Position.z) < .3f, $"wing {f.Wing}, moved {f.Position.z}");
        });

        TestRunner.Run("On the ground right pedal turns it right without tipping", () =>
        {
            Flight f = Parked();
            f.Throttle = .25f;
            f.Yaw = 1f;
            f.Fly(4f);
            TestRunner.Assert(f.Track > 20f, $"track {f.Track}");
            f.Fly(10f);
            TestRunner.Assert(Mathf.Abs(f.Bank) < 5f, $"bank {f.Bank}");
        });

        TestRunner.EndSuite();
        RunMotion();
    }

    // The seated pilot, metres from the point between the hang points (kit: build.py's marked points and the body's rest pose).
    private static readonly Vector3 Pelvis = new Vector3(0f, -.66f, -.03f), PegAnkle = new Vector3(.1639f, -1.043f, .684f);
    private const float UpperArm = .300f, Forearm = .262f, Arm = UpperArm + Forearm, Leg = .403f + .436f;

    private static void RunMotion()
    {
        TestRunner.BeginSuite("Palaglider: wing, pilot and engine");

        TestRunner.Run("The wing lies down completely, comes up middle first and ends overhead", () =>
        {
            Vector3 top = new Vector3(.258f, .49f, -.02f);
            TestRunner.AssertNear(0f, PalagliderMotion.Rise(0f, 0f), 1e-5f, "on the grass");
            TestRunner.AssertNear(1f, PalagliderMotion.Rise(1f, PalagliderMotion.LastDelay), 1e-5f, "tips when flying");
            TestRunner.Assert(PalagliderMotion.Rise(.4f, 0f) > PalagliderMotion.Rise(.4f, .5f) + .2f, "middle before tips");
            TestRunner.AssertNear(0f, (PalagliderMotion.RiserTop(top, 1f, 0f, 0f) - top).magnitude, 1e-4f, "risers when flying");
            TestRunner.Assert(PalagliderMotion.RiserTop(top, 0f, 0f, 0f).z < -.35f, "risers lie back when parked");
            TestRunner.AssertNear(top.magnitude, PalagliderMotion.Turn(top, .7f, -.3f).magnitude, 1e-4f, "turning keeps the length");
        });

        TestRunner.Run("Both hands reach the lap, the parked handles and a full pull, and stay out of the body", () =>
        {
            foreach (bool right in new[] { false, true })
                for (float reach = 0f; reach <= 1f; reach += .05f)
                    foreach (float pull in new[] { 0f, .5f, 1f })
                    {
                        Vector3 lean = PalagliderMotion.Turn(Vector3.up, PalagliderMotion.Recline * Mathf.Deg2Rad, 0f);
                        Vector3 shoulder = Pelvis + lean * .501f + new Vector3(right ? .178f : -.178f, 0f, 0f);
                        Vector3 fist = PalagliderMotion.Fist(right, reach, pull), wrist = PalagliderMotion.Wrist(fist, PalagliderMotion.Fingers(shoulder, fist));
                        float stretch = Vector3.Distance(shoulder, wrist), along = Mathf.Clamp(Vector3.Dot(wrist - Pelvis, lean), 0f, .55f);
                        TestRunner.Assert(stretch > .15f && stretch < Arm * .985f, $"right {right}, reach {reach}, pull {pull}: arm {stretch}");
                        TestRunner.Assert(Vector3.Distance(wrist, Pelvis + lean * along) > .2f, $"right {right}, reach {reach}, pull {pull}: wrist in the body");
                    }
        });

        TestRunner.Run("The elbows stay outside the swan-neck arms, with the hands on the lap, up and pulled, and only raised arms open the armpit", () =>
        {
            foreach (bool right in new[] { false, true })
                foreach ((float reach, float pull) in new[] { (0f, 0f), (1f, 0f), (1f, 1f) })
                {
                    float side = right ? 1f : -1f;
                    Vector3 shoulder = new Vector3(.178f * side, -.176f, -.161f), fist = PalagliderMotion.Fist(right, reach, pull);
                    Vector3 wrist = PalagliderMotion.Wrist(fist, PalagliderMotion.Fingers(shoulder, fist));
                    Vector3 elbow = Hx42CouchMath.Elbow(shoulder, wrist, UpperArm, Forearm, PalagliderMotion.ElbowPole(right, reach), out _);
                    TestRunner.Assert(elbow.x * side > .32f, $"right {right}, reach {reach}, pull {pull}: elbow at {elbow.x}");
                    float lift = PalagliderMotion.Raised(shoulder, elbow);
                    TestRunner.Assert(reach > .5f && pull < .5f ? lift > .95f : lift < .05f, $"right {right}, reach {reach}, pull {pull}: armpit opened by {lift}");
                }
        });

        TestRunner.Run("The throttle cable starts at the hand, ends at the frame and stays outside the elbow", () =>
        {
            var bends = new Vector3[7];
            Vector3 fist = new Vector3(.165f, -.545f, .185f), wrist = new Vector3(.165f, -.507f, .118f), elbow = new Vector3(.348f, -.379f, -.019f);
            PalagliderMotion.Cable(bends, fist, Vector3.forward, new Vector3(-1f, 0f, 0f), wrist, elbow);
            TestRunner.AssertNear(0f, (PalagliderMotion.Spline(bends, 0f) - (fist + new Vector3(.06f, 0f, 0f))).magnitude, 1e-4f, "at the grip");
            TestRunner.AssertNear(0f, (PalagliderMotion.Spline(bends, 1f) - PalagliderMotion.CableEnd).magnitude, 1e-3f, "at the clip");
            for (int i = 0; i <= 40; i++)
            {
                Vector3 at = PalagliderMotion.Spline(bends, i / 40f), arm = elbow - wrist;
                float along = Mathf.Clamp(Vector3.Dot(at - wrist, arm) / arm.sqrMagnitude, .2f, 1f);
                TestRunner.Assert(Vector3.Distance(at, wrist + arm * along) > .048f, $"{i / 40f:0.00} of the way: {Vector3.Distance(at, wrist + arm * along)} from the forearm");
            }
        });

        TestRunner.Run("The flight computer lies on the thigh and looks at the pilot's eye", () =>
        {
            Vector3 hip = new Vector3(-.092f, -.676f, -.026f), eye = new Vector3(0f, .072f, -.051f);
            foreach (Vector3 knee in new[] { new Vector3(-.174f, -.701f, .368f), new Vector3(-.149f, -.751f, .366f) })
            {
                Vector3 at = PalagliderMotion.Instrument(hip, knee, out Vector3 face);
                TestRunner.Assert(Vector3.Angle(face, eye - at) < 32f, $"seen from {Vector3.Angle(face, eye - at)} degrees off");
                TestRunner.Assert(Vector3.Distance(eye, at) < .80f && at.y > knee.y, $"{Vector3.Distance(eye, at)} m from the eye");
            }
        });

        TestRunner.Run("Two liveries: a known name decides, then the pilot's side, and anything unknown is BDF", () =>
        {
            TestRunner.Assert(PalagliderDomain.Liveries.Length == 2, "two liveries");
            TestRunner.Assert(PalagliderDomain.LiveryIndex("Primeva", "BDF") == 0 && PalagliderDomain.LiveryIndex("Boscali", "PALA") == 1, "the name comes first");
            TestRunner.Assert(PalagliderDomain.LiveryIndex("Primeva", null) == 1 && PalagliderDomain.LiveryIndex("PALA", "White and blue") == 1, "PALA's pilot");
            TestRunner.Assert(PalagliderDomain.LiveryIndex("Boscali", "White and blue") == 0 && PalagliderDomain.LiveryIndex(null, null) == 0, "everybody else");
        });

        TestRunner.Run("Boots reach the pegs with the knees bent, and hang in front of the seat", () =>
        {
            Vector3 hip = Pelvis + new Vector3(.092f, -.017f, 0f);
            TestRunner.Assert(Vector3.Distance(hip, PegAnkle) < Leg * .985f, $"to the pegs {Vector3.Distance(hip, PegAnkle)}");
            foreach (float swing in new[] { -.6f, 0f, .6f })
            {
                Vector3 loose = PalagliderMotion.LooseAnkle(true, .403f, .436f, swing, 0f, out Vector3 toe);
                TestRunner.Assert(loose.magnitude < Leg * .985f && loose.y < -.2f && loose.z > .2f && toe.z > .5f, $"swing {swing}: ankle {loose.y}, {loose.z}");
            }
        });

        TestRunner.Run("Whatever swings comes to rest at any frame rate", () =>
        {
            foreach (float dt in new[] { .004f, .02f, .05f, .3f })
            {
                float angle = .5f, rate = 0f;
                for (int i = 0; i < 1200; i++) PalagliderMotion.Swing(ref angle, ref rate, -.2f, 4.6f, .16f, dt);
                TestRunner.AssertNear(-.2f, angle, .02f, $"step {dt}");
            }
        });

        TestRunner.Run("The shape it tips over on hides from the wheels' rays and stays off the ground while it rolls", () =>
        {
            Vector3[] corners = PalagliderDomain.Outline();
            float Reach(Vector3 way) { float most = -999f; foreach (Vector3 c in corners) most = Mathf.Max(most, Vector3.Dot(c, way)); return most; }
            TestRunner.Assert(-Reach(new Vector3(0f, -1f, 0f)) + PalagliderDomain.HangHeight > PalagliderDomain.WheelTravel, "clear of the ground");
            for (int i = 0; i < 2000; i++) // evenly all round
            {
                float y = 1f - (i + .5f) / 1000f, flat = Mathf.Sqrt(1f - y * y), turn = i * 2.39996f;
                var way = new Vector3(Mathf.Cos(turn) * flat, y, Mathf.Sin(turn) * flat);
                foreach (Vector3 axle in PalagliderDomain.Wheels)
                    TestRunner.Assert(Vector3.Dot(axle + new Vector3(0f, .3f, 0f), way) < Reach(way), $"the ray over {axle} starts outside, towards {way}");
            }
        });

        TestRunner.Run("The starter turns the engine first; closed throttle or an empty tank stops it", () =>
        {
            var engine = new PalagliderEngine();
            float Hold(float throttle, bool fuel, float seconds)
            {
                float power = 0f;
                for (float t = 0f; t < seconds; t += .02f) power = engine.Step(throttle, fuel, .02f);
                return power;
            }
            TestRunner.AssertNear(0f, Hold(1f, true, .5f), 0f, "power while the starter turns");
            TestRunner.Assert(engine.Cranking && !engine.Running, "cranking");
            TestRunner.AssertNear(1f, Hold(1f, true, .3f), 0f, "power once it runs");
            TestRunner.Assert(!engine.Cranking && engine.Running, "running");
            Hold(0f, true, 3.5f);
            TestRunner.Assert(engine.Running, "idles for a while");
            Hold(0f, true, 1f);
            TestRunner.Assert(!engine.Running, "then stops");
            Hold(.4f, true, 1f);
            TestRunner.AssertNear(0f, Hold(.4f, false, .1f), 0f, "power without fuel");
            TestRunner.Assert(!engine.Running && !engine.Cranking, "an empty tank stops it");
        });

        TestRunner.EndSuite();
    }
}
