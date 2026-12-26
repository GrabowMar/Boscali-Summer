using System;
using System.Threading;
using System.Threading.Tasks;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Tests.Suites;

internal static class AvionicsLibTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("87. AvionicsLib (SpringDamper, BallisticComputer, MapPicker & BezelRegistry)");

        TestRunner.Run("AvEase & SpringDamper converge smoothly, handle frame hitches, and wrap 360-degree headings along shortest arc", () =>
        {
            TestRunner.AssertNear(0f, AvEase.InverseLerp(5f, 5f, 5f), 1e-6f, "degenerate InverseLerp");
            TestRunner.AssertNear(0.25f, AvEase.InverseLerp(10f, 30f, 15f), 1e-6f, "InverseLerp midpoint");
            TestRunner.AssertNear(0.75f, AvEase.Wrap01(-0.25f), 1e-6f, "Wrap01 negative");
            TestRunner.AssertEqual(0f, AvEase.DampFactor(10f, -1f), "DampFactor negative dt");
            TestRunner.AssertEqual(0f, AvEase.DampFactor(10f, float.NaN), "DampFactor NaN dt");
            TestRunner.AssertNear(1f, AvEase.EaseOutExpo(1f), 1e-6f, "EaseOutExpo(1)");
            TestRunner.AssertNear(0f, AvEase.EaseInExpo(0f), 1e-6f, "EaseInExpo(0)");
            TestRunner.AssertNear(0.5f, AvEase.EaseInOutCubic(0.5f), 1e-6f, "EaseInOutCubic(0.5)");
            TestRunner.Assert(AvEase.EaseOutBack(0.6f) > 1f, "EaseOutBack overshoots past 1 before settling");

            // Critically damped (zeta = 1.0) monotonic convergence without overshoot, including a 0.2s hitch
            var spring = new SpringDamper(0f);
            float prev = spring.Value;
            spring.Step(100f, 0.2f, omega: 16f, zeta: 1.0f); // sub-stepped across hitch
            TestRunner.Assert(spring.Value > prev && spring.Value <= 100.01f, "critically damped hitch stays stable without blowup");
            for (int i = 0; i < 90; i++)
            {
                prev = spring.Value;
                spring.Step(100f, 1f / 60f, omega: 16f, zeta: 1.0f);
                TestRunner.Assert(spring.Value >= prev - 1e-4f && spring.Value <= 100.01f, "critically damped monotonic step");
            }
            TestRunner.Assert(spring.IsSettled(100f, 0.01f), "critically damped settled at target");
            TestRunner.AssertNear(100f, spring.Value, 0.01f, "settled value == 100");

            // 2D spring-damper
            var spring2D = new SpringDamper2D(-10f, 20f);
            for (int i = 0; i < 120; i++)
                spring2D.Step(50f, -30f, 1f / 60f, out _, out _, omega: 18f, zeta: 0.9f);
            TestRunner.Assert(spring2D.IsSettled(50f, -30f, 0.01f), "SpringDamper2D settles on both axes");

            // 360-degree shortest-arc wrap: 355 -> 5 degrees (+10 deg across North, never sweeping through 180)
            var heading = new SpringDamper(355f);
            for (int i = 0; i < 120; i++)
            {
                float h = heading.StepAngleDeg(5f, 1f / 60f, omega: 18f, zeta: 1.0f);
                TestRunner.Assert(h >= 0f && h < 360f, "StepAngleDeg stays normalized in [0, 360)");
                TestRunner.Assert(h >= 354.5f || h <= 6.0f, $"355->5 shortest arc stayed near North, got {h}");
            }
            TestRunner.AssertNear(5f, heading.Value, 0.02f, "355->5 converged to 5 deg");

            // Reverse wrap: 5 -> 355 degrees (-10 deg across North)
            heading.Snap(5f);
            for (int i = 0; i < 120; i++)
            {
                float h = heading.StepAngleDeg(355f, 1f / 60f, omega: 18f, zeta: 1.0f);
                TestRunner.Assert(h >= 354.0f || h <= 5.5f, $"5->355 shortest arc stayed near North, got {h}");
            }
            TestRunner.AssertNear(355f, heading.Value, 0.02f, "5->355 converged to 355 deg");
        });

        TestRunner.Run("BallisticComputer solves vacuum & quadratic-drag arcs, shooter velocity inheritance, moving-target lead, and CPA geometry", () =>
        {
            const float v0 = 400f;
            const float g = BallisticComputer.DefaultGravity;
            const float dx = 2400f;
            const float dy = 120f;

            // 1. Vacuum low-arc & high-arc analytical verification
            TestRunner.Assert(
                BallisticComputer.TrySolveVacuumPitch(dx, dy, v0, g, highArc: false, out float lowPitch, out float lowT),
                "low-arc vacuum solvable");
            TestRunner.Assert(
                BallisticComputer.TrySolveVacuumPitch(dx, dy, v0, g, highArc: true, out float highPitch, out float highT),
                "high-arc vacuum solvable");
            TestRunner.Assert(highPitch > lowPitch && highT > lowT, "high-arc has steeper pitch and longer flight time");

            float xLow = v0 * MathF.Cos(lowPitch) * lowT;
            float yLow = v0 * MathF.Sin(lowPitch) * lowT - 0.5f * g * lowT * lowT;
            TestRunner.AssertNear(dx, xLow, 0.5f, "vacuum x(t) hits dx");
            TestRunner.AssertNear(dy, yLow, 0.5f, "vacuum y(t) hits dy");

            TestRunner.Assert(
                !BallisticComputer.TrySolveVacuumPitch(50_000f, 0f, 100f, g, false, out _, out _),
                "unreachable vacuum range returns false");

            // 2. Quadratic drag increases required pitch & flight time and TryPointAtDistance matches target height
            var muzzle = new Vec3(100f, 50f, -200f);
            var staticTarget = muzzle + new Vec3(1800f, 40f, 900f);
            TestRunner.Assert(
                BallisticComputer.TrySolveIntercept(muzzle, 650f, staticTarget, Vec3.Zero, out BallisticArcSolution vacSol, dragCoef: 0f),
                "vacuum static intercept");
            TestRunner.Assert(
                BallisticComputer.TrySolveIntercept(muzzle, 650f, staticTarget, Vec3.Zero, out BallisticArcSolution dragSol, dragCoef: 0.18f),
                "dragged static intercept");
            TestRunner.Assert(dragSol.PitchRad > vacSol.PitchRad, "quadratic drag requires higher elevation angle than vacuum");
            TestRunner.Assert(dragSol.FlightTimeSeconds > vacSol.FlightTimeSeconds, "quadratic drag increases time of flight");

            float flatDist = MathF.Sqrt(1800f * 1800f + 900f * 900f);
            TestRunner.Assert(
                BallisticComputer.TryPointAtDistance(muzzle, dragSol.AimDirection, 650f, Vec3.Zero, flatDist, g, 0.18f, out Vec3 impact),
                "TryPointAtDistance reaches target horizontal range");
            TestRunner.AssertNear(staticTarget.X, impact.X, 1.0f, "dragged impact X");
            TestRunner.AssertNear(staticTarget.Z, impact.Z, 1.0f, "dragged impact Z");
            TestRunner.AssertNear(staticTarget.Y, impact.Y, 2.5f, "dragged impact Y matches target elevation");

            // 3. Shooter velocity inheritance & moving-target iterative lead
            var desiredFlight = new Vec3(0.8f, 0.1f, 0.6f).Normalized;
            var shooterVel = new Vec3(-35f, 5f, 20f);
            Vec3 barrel = BallisticComputer.BarrelDirection(desiredFlight, 500f, shooterVel, out float launchSpd);
            Vec3 netShellDir = (barrel * 500f + shooterVel).Normalized;
            TestRunner.AssertNear(desiredFlight.X, netShellDir.X, 1e-4f, "BarrelDirection compensates lateral shooter velocity X");
            TestRunner.AssertNear(desiredFlight.Y, netShellDir.Y, 1e-4f, "BarrelDirection compensates vertical shooter velocity Y");
            TestRunner.AssertNear(desiredFlight.Z, netShellDir.Z, 1e-4f, "BarrelDirection compensates forward shooter velocity Z");
            TestRunner.Assert(launchSpd > 100f, "positive net launch speed");

            var movingPos = new Vec3(1400f, 320f, 600f);
            var movingVel = new Vec3(-45f, 0f, 60f);
            TestRunner.Assert(
                BallisticComputer.TrySolveIntercept(
                    Vec3.Zero, 750f, movingPos, movingVel, out BallisticArcSolution leadSol,
                    shooterVel: new Vec3(25f, 0f, 10f), gravity: g, dragCoef: 0.12f, iterations: 6),
                "moving target + moving shooter + drag intercept converges");
            Vec3 expectedIntercept = movingPos + movingVel * leadSol.FlightTimeSeconds;
            TestRunner.AssertNear(expectedIntercept.X, leadSol.InterceptPoint.X, 0.5f, "moving target lead X");
            TestRunner.AssertNear(expectedIntercept.Z, leadSol.InterceptPoint.Z, 0.5f, "moving target lead Z");

            // 4. Proximity / airburst CPA helpers
            TestRunner.AssertNear(
                2.0f,
                BallisticComputer.ClosestApproachTime(new Vec3(0f, 3f, 20f), new Vec3(0f, 0f, -10f), maxTime: 5f),
                1e-4f,
                "CPA time for closing target");
            TestRunner.AssertEqual(
                0f,
                BallisticComputer.ClosestApproachTime(new Vec3(0f, 0f, 20f), new Vec3(0f, 0f, 10f), maxTime: 5f),
                "receding target clamps CPA time to 0");

            float segSqMid = BallisticComputer.ClosestApproachSegmentSq(new Vec3(0f, 0f, 0f), new Vec3(10f, 0f, 0f), new Vec3(4f, 3f, 0f), out float tMid);
            TestRunner.AssertNear(0.4f, tMid, 1e-5f, "segment CPA interior parameter");
            TestRunner.AssertNear(9f, segSqMid, 1e-4f, "segment CPA interior squared distance");

            BallisticComputer.ClosestApproachSegmentSq(new Vec3(0f, 0f, 0f), new Vec3(10f, 0f, 0f), new Vec3(-5f, 0f, 0f), out float tStart);
            BallisticComputer.ClosestApproachSegmentSq(new Vec3(0f, 0f, 0f), new Vec3(10f, 0f, 0f), new Vec3(25f, 0f, 0f), out float tEnd);
            TestRunner.AssertEqual(0f, tStart, "segment CPA clamps before start");
            TestRunner.AssertEqual(1f, tEnd, "segment CPA clamps past end");
        });

        TestRunner.Run("MapPicker & BezelRegistry enforce mutual exclusion and slot uniqueness under multi-threaded contention", () =>
        {
            const string ownerA = "test.picker.a";
            const string ownerB = "test.picker.b";
            try
            {
                MapPicker.Disarm(MapPicker.WingPoint);
                MapPicker.Disarm(MapPicker.Support);
                MapPicker.Disarm(ownerA);
                MapPicker.Disarm(ownerB);

                TestRunner.Assert(!MapPicker.TryArm("", MapPicker.GestureLeft, "x"), "empty owner rejected");
                TestRunner.Assert(!MapPicker.TryArm(ownerA, 99, "x"), "invalid gesture rejected");
                TestRunner.Assert(MapPicker.TryArm(ownerA, MapPicker.GestureRight, null), "valid arm succeeds");
                TestRunner.Assert(MapPicker.IsBusy && MapPicker.IsOwner(ownerA), "ownerA active");
                TestRunner.AssertEqual(MapPicker.GestureRight, MapPicker.Gesture, "gesture recorded");
                TestRunner.AssertEqual("ARMED · CLICK MAP", MapPicker.Prompt, "default prompt applied");

                TestRunner.Assert(!MapPicker.TryArm(ownerB, MapPicker.GestureLeft, "STEAL"), "second owner blocked while armed");
                MapPicker.Disarm(ownerB);
                TestRunner.Assert(MapPicker.IsOwner(ownerA), "foreign Disarm ignored");

                TestRunner.Assert(MapPicker.TryArm(ownerA, MapPicker.GestureLeft, "UPDATED"), "same owner can update gesture/prompt");
                TestRunner.AssertEqual(MapPicker.GestureLeft, MapPicker.Gesture, "updated gesture");
                TestRunner.AssertEqual("UPDATED", MapPicker.Prompt, "updated prompt");
                MapPicker.Disarm(ownerA);
                TestRunner.Assert(!MapPicker.IsBusy && MapPicker.Gesture == -1 && MapPicker.Prompt == null, "clean disarm state");

                // Concurrent contention stress test (distinct owner ID per parallel iteration)
                int overlapViolations = 0;
                Parallel.For(0, 64, i =>
                {
                    string id = "picker.thread." + i;
                    for (int round = 0; round < 20; round++)
                    {
                        if (MapPicker.TryArm(id, MapPicker.GestureLeft, "T"))
                        {
                            if (!MapPicker.IsOwner(id)) Interlocked.Increment(ref overlapViolations);
                            MapPicker.Disarm(id);
                        }
                    }
                });
                for (int k = 0; k < 64; k++) MapPicker.Disarm("picker.thread." + k);
                TestRunner.AssertEqual(0, overlapViolations, "zero MapPicker ownership races under parallel contention");
                TestRunner.Assert(!MapPicker.IsBusy, "all parallel MapPicker owners disarmed");

                // BezelRegistry deterministic fallback + concurrent slot uniqueness
                string[] ids = new string[8];
                for (int i = 0; i < ids.Length; i++) ids[i] = "test.bezel." + i;

                BezelRegistry.SlotFree freeExceptLeft0 = (left, idx) => !(left && idx == 0);
                TestRunner.Assert(
                    BezelRegistry.TryClaim(ids[0], preferLeft: true, leftCount: 2, rightCount: 2, freeExceptLeft0, out bool l0, out int s0),
                    "claim skips busy left:0 and takes left:1");
                TestRunner.Assert(l0 && s0 == 1, "claimed left:1");

                // Idempotent re-claim returns exact same slot even if counts shrink
                TestRunner.Assert(
                    BezelRegistry.TryClaim(ids[0], preferLeft: false, leftCount: 0, rightCount: 0, freeExceptLeft0, out bool l0Again, out int s0Again),
                    "idempotent re-claim succeeds");
                TestRunner.Assert(l0Again == l0 && s0Again == s0, "re-claim returns existing assignment");

                // Next preferLeft falls back to right column because left:0 is non-free and left:1 is taken
                TestRunner.Assert(
                    BezelRegistry.TryClaim(ids[1], preferLeft: true, leftCount: 2, rightCount: 1, freeExceptLeft0, out bool l1, out int s1),
                    "claim falls back to right column");
                TestRunner.Assert(!l1 && s1 == 0, "claimed right:0");

                // Exhausted columns return false
                TestRunner.Assert(
                    !BezelRegistry.TryClaim(ids[2], preferLeft: true, leftCount: 2, rightCount: 1, freeExceptLeft0, out _, out _),
                    "exhausted bezel slots return false");

                for (int i = 0; i < ids.Length; i++) BezelRegistry.Release(ids[i]);

                // Concurrent claim test: 8 threads competing for 6 total slots (3 left + 3 right)
                var assigned = new (bool Claimed, bool Left, int Slot)[8];
                Parallel.For(0, 8, i =>
                {
                    bool ok = BezelRegistry.TryClaim(ids[i], (i & 1) == 0, 3, 3, (_, _) => true, out bool side, out int idx);
                    assigned[i] = (ok, side, idx);
                });

                int claimedCount = 0;
                for (int i = 0; i < 8; i++)
                {
                    if (!assigned[i].Claimed) continue;
                    claimedCount++;
                    for (int j = i + 1; j < 8; j++)
                    {
                        if (!assigned[j].Claimed) continue;
                        bool collision = assigned[i].Left == assigned[j].Left && assigned[i].Slot == assigned[j].Slot;
                        TestRunner.Assert(!collision, $"duplicate bezel slot ({assigned[i].Left}:{assigned[i].Slot}) assigned concurrently");
                    }
                }
                TestRunner.AssertEqual(6, claimedCount, "exactly 6 of 8 concurrent callers claim the 6 available slots");
            }
            finally
            {
                MapPicker.Disarm(ownerA);
                MapPicker.Disarm(ownerB);
                for (int i = 0; i < 64; i++)
                    MapPicker.Disarm("picker.thread." + i);
                for (int i = 0; i < 8; i++)
                    BezelRegistry.Release("test.bezel." + i);
            }
        });

        TestRunner.Run("TextClean.Clip & IsValidSlug, AvAudioSynth DSP/source helpers, BallisticComputer.TrySolveStaticPoint, and CloudClearance.PublishChannel(IReadOnlyList)", () =>
        {
            // 1. TextClean.Clip & TextClean.IsValidSlug
            TestRunner.AssertEqual("", BoscaliSummer.Core.Util.TextClean.Clip(null, 8), "Clip(null) returns empty");
            TestRunner.AssertEqual("", BoscaliSummer.Core.Util.TextClean.Clip("BOSCALI", 0), "Clip(max=0) returns empty");
            TestRunner.AssertEqual("", BoscaliSummer.Core.Util.TextClean.Clip("BOSCALI", -4), "Clip(max<0) returns empty");
            TestRunner.AssertEqual("BDF", BoscaliSummer.Core.Util.TextClean.Clip("BDF", 8), "Clip preserves short string");
            TestRunner.AssertEqual("BOSCA", BoscaliSummer.Core.Util.TextClean.Clip("BOSCALI", 5), "Clip truncates at max");

            TestRunner.Assert(BoscaliSummer.Core.Util.TextClean.IsValidSlug("urban-combat"), "valid hyphenated slug");
            TestRunner.Assert(BoscaliSummer.Core.Util.TextClean.IsValidSlug("a0"), "valid short alphanumeric slug");
            TestRunner.Assert(!BoscaliSummer.Core.Util.TextClean.IsValidSlug(""), "empty slug rejected");
            TestRunner.Assert(!BoscaliSummer.Core.Util.TextClean.IsValidSlug("-leading"), "leading hyphen rejected");
            TestRunner.Assert(!BoscaliSummer.Core.Util.TextClean.IsValidSlug("trailing-"), "trailing hyphen rejected");
            TestRunner.Assert(!BoscaliSummer.Core.Util.TextClean.IsValidSlug("double--dash"), "consecutive hyphens rejected");
            TestRunner.Assert(!BoscaliSummer.Core.Util.TextClean.IsValidSlug("UpperCase"), "uppercase slug rejected");
            TestRunner.Assert(!BoscaliSummer.Core.Util.TextClean.IsValidSlug("sfx_clip", allowUnderscore: false), "underscore rejected by default");
            TestRunner.Assert(BoscaliSummer.Core.Util.TextClean.IsValidSlug("sfx_clip", allowUnderscore: true), "underscore accepted when allowUnderscore=true");
            TestRunner.Assert(!BoscaliSummer.Core.Util.TextClean.IsValidSlug(new string('a', 49), maxLength: 48), "over-length slug rejected");

            // 2. AvAudioSynth DSP & source configuration
            uint lcg = 0x12345678u;
            double noiseSum = 0.0;
            for (int i = 0; i < 2048; i++)
            {
                float n = BoscaliSummer.Core.Ui.AvAudioSynth.NextWhiteNoise(ref lcg);
                TestRunner.Assert(n >= -1f && n <= 1f, "NextWhiteNoise stays in [-1, 1]");
                noiseSum += n;
            }
            TestRunner.Assert(System.Math.Abs(noiseSum / 2048.0) < 0.08, "NextWhiteNoise is approximately zero-mean");

            TestRunner.AssertNear(0f, BoscaliSummer.Core.Ui.AvAudioSynth.SoftClipTanh(0f, 1.5f), 1e-6f, "SoftClipTanh(0) == 0");
            float clippedPos = BoscaliSummer.Core.Ui.AvAudioSynth.SoftClipTanh(4f, 1.5f);
            float clippedNeg = BoscaliSummer.Core.Ui.AvAudioSynth.SoftClipTanh(-4f, 1.5f);
            TestRunner.Assert(clippedPos > 0.99f && clippedPos <= 1f, "SoftClipTanh saturates smoothly <= 1");
            TestRunner.AssertNear(-clippedPos, clippedNeg, 1e-6f, "SoftClipTanh is odd-symmetric");

            var samples = new float[512];
            for (int i = 0; i < samples.Length; i++)
                samples[i] = 0.02f * MathF.Sin(i * 0.15f);
            samples[10] = 0.45f; // sharp transient spike above knee after gain
            BoscaliSummer.Core.Ui.AvAudioSynth.NormalizeRmsSoftKnee(samples, targetRms: 0.25f, knee: 0.8f);
            float maxAbs = 0f;
            double postSq = 0.0;
            for (int i = 0; i < samples.Length; i++)
            {
                float a = MathF.Abs(samples[i]);
                if (a > maxAbs) maxAbs = a;
                postSq += (double)samples[i] * samples[i];
            }
            float postRms = (float)System.Math.Sqrt(postSq / samples.Length);
            TestRunner.Assert(postRms > 0.1f, "NormalizeRmsSoftKnee boosts quiet buffer toward target RMS");
            TestRunner.Assert(maxAbs <= 1.0f, "NormalizeRmsSoftKnee soft-knee limits 3.6x transient peak to <= 1.0");

            TestRunner.Assert(BoscaliSummer.Core.Ui.AvAudioSynth.CreateMono("bad", 22050, null) == null, "CreateMono rejects null samples");
            TestRunner.Assert(BoscaliSummer.Core.Ui.AvAudioSynth.CreateMono("bad", 0, samples) == null, "CreateMono rejects non-positive sampleRate");
            UnityEngine.AudioClip mono = BoscaliSummer.Core.Ui.AvAudioSynth.CreateMono("ok", 22050, samples);
            TestRunner.Assert(mono != null && mono.hideFlags == UnityEngine.HideFlags.HideAndDontSave, "CreateMono sets HideAndDontSave");

            var go = new UnityEngine.GameObject("SynthSrc");
            var src = go.AddComponent<UnityEngine.AudioSource>();
            BoscaliSummer.Core.Ui.AvAudioSynth.Configure2D(src, loop: true, priority: 32);
            TestRunner.Assert(!src.playOnAwake && src.loop && src.spatialBlend == 0f && src.dopplerLevel == 0f && src.priority == 32, "Configure2D sets 2D fields");
            BoscaliSummer.Core.Ui.AvAudioSynth.Configure3D(src, minDistance: 15f, maxDistance: 900f, loop: false, priority: 96);
            TestRunner.Assert(!src.loop && src.spatialBlend == 1f && src.minDistance == 15f && src.maxDistance == 900f &&
                src.rolloffMode == UnityEngine.AudioRolloffMode.Logarithmic && src.priority == 96, "Configure3D sets 3D fields");

            // 3. BallisticComputer.TrySolveStaticPoint (public shared drag solver)
            var origin = new Vec3(0f, 100f, 0f);
            var target = new Vec3(1500f, 60f, 800f);
            TestRunner.Assert(
                BallisticComputer.TrySolveStaticPoint(
                    origin, target, launchSpeed: 550f, muzzleVelocity: 550f,
                    gravity: BallisticComputer.DefaultGravity, dragCoef: 0f, highArc: false,
                    out Vec3 vacAim, out float vacPitch, out float vacTof),
                "TrySolveStaticPoint vacuum solution");
            TestRunner.Assert(
                BallisticComputer.TrySolveStaticPoint(
                    origin, target, launchSpeed: 550f, muzzleVelocity: 550f,
                    gravity: BallisticComputer.DefaultGravity, dragCoef: 0.2f, highArc: false,
                    out Vec3 dragAim, out float dragPitch, out float dragTof),
                "TrySolveStaticPoint dragged solution");
            TestRunner.Assert(dragPitch > vacPitch && dragTof > vacTof && dragAim.Y > vacAim.Y,
                "TrySolveStaticPoint compensates quadratic drag with steeper pitch and longer TOF");
            TestRunner.Assert(
                !BallisticComputer.TrySolveStaticPoint(
                    origin, new Vec3(90_000f, 0f, 0f), launchSpeed: 120f, muzzleVelocity: 120f,
                    gravity: BallisticComputer.DefaultGravity, dragCoef: 0.2f, highArc: false,
                    out _, out _, out _),
                "TrySolveStaticPoint rejects out-of-range target");

            // 4. CloudClearance.PublishChannel(IReadOnlyList<CloudClearanceSphere>)
            try
            {
                CloudClearance.ClearAll();
                var list = new System.Collections.Generic.List<CloudClearanceSphere>
                {
                    new CloudClearanceSphere(0f, 500f, 0f, 1200f, 1f, 150f),
                    new CloudClearanceSphere(3000f, 600f, 0f, 900f, 0.8f, 100f),
                    new CloudClearanceSphere(6000f, 700f, 0f, 800f, 0.7f, 100f),
                    new CloudClearanceSphere(9000f, 800f, 0f, 750f, 0.6f, 100f),
                    new CloudClearanceSphere(12000f, 900f, 0f, 700f, 0.5f, 100f),
                };
                int revBefore = CloudClearance.Revision;
                CloudClearance.PublishChannel(CloudClearance.VanillaChannel, (System.Collections.Generic.IReadOnlyList<CloudClearanceSphere>)list, cacheStamp: 11, gpuStamp: 22);
                TestRunner.AssertEqual(CloudClearance.MaxSpheres, CloudClearance.Current.Length, "IReadOnlyList PublishChannel caps at MaxSpheres");
                TestRunner.Assert(CloudClearance.Revision != revBefore, "IReadOnlyList PublishChannel updates revision");
                TestRunner.AssertNear(0f, CloudClearance.Keep(CloudClearance.Current, 0f, 500f, 0f), 1e-5f, "published sphere clears cloud inside core");
            }
            finally
            {
                CloudClearance.ClearAll();
            }
        });

        TestRunner.EndSuite();
    }
}
