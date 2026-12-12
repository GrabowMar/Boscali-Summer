using System;
using System.Collections.Generic;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class CloudReducedTests
{
    private static CloudViewChange Steady(bool enabled = true, bool has = true, bool camera = true, bool target = true,
        bool size = true, int gap = 1, float travel = 3f, float turn = 1f, float fov = 0f) =>
        new CloudViewChange(enabled, has, camera, target, size, gap, travel, turn, fov);

    public static void Run()
    {
        TestRunner.BeginSuite("17. Reduced-resolution clouds (CloudReducedPlan, CloudHistoryGate, CloudJitter, CloudBlend, CloudRenderPlan, CloudTargetPlan)");

        TestRunner.Run("Plan keeps the shipped sizes: half of a 1080p screen, capped for bigger ones", () =>
        {
            void Is(int w, int h, float q, int ew, int eh)
            {
                CloudReducedSize s = CloudReducedPlan.Plan(w, h, q);
                TestRunner.AssertEqual(ew, s.Width, $"{w}x{h}@{q} width");
                TestRunner.AssertEqual(eh, s.Height, $"{w}x{h}@{q} height");
            }
            Is(1920, 1080, 1f, 960, 540);
            Is(1536, 864, 1f, 768, 432);
            Is(2560, 1440, 1f, 960, 540);
            Is(3840, 2160, 1f, 960, 540);
            Is(1920, 1080, 0.75f, 720, 405);
            Is(1920, 1080, 0.5f, 480, 270);
            Is(1280, 720, 1f, 640, 360);
        });

        TestRunner.Run("Plan clamps quality, never collapses and never outgrows the cap", () =>
        {
            CloudReducedSize low = CloudReducedPlan.Plan(1920, 1080, -3f), floor = CloudReducedPlan.Plan(1920, 1080, CloudReducedPlan.MinQuality);
            TestRunner.AssertEqual(floor.Width, low.Width, "below the floor clamps up");
            CloudReducedSize high = CloudReducedPlan.Plan(1920, 1080, 9f), top = CloudReducedPlan.Plan(1920, 1080, 1f);
            TestRunner.AssertEqual(top.Width, high.Width, "above 1 clamps down");
            CloudReducedSize tiny = CloudReducedPlan.Plan(1, 1, 0.25f, 2);
            TestRunner.Assert(tiny.Width >= CloudReducedPlan.MinSide && tiny.Height >= CloudReducedPlan.MinSide, "tiny screen keeps a usable target");
            CloudReducedSize zero = CloudReducedPlan.Plan(0, -5, 1f);
            TestRunner.Assert(zero.Width >= CloudReducedPlan.MinSide && zero.Height >= CloudReducedPlan.MinSide, "bad sizes do not produce an empty target");
            foreach (int w in new[] { 640, 1366, 1920, 2560, 3440, 3840, 7680 })
                foreach (float q in new[] { 0.25f, 0.5f, 0.75f, 1f })
                {
                    int h = w * 9 / 16;
                    CloudReducedSize s = CloudReducedPlan.Plan(w, h, q);
                    TestRunner.Assert(s.Width <= 961 && s.Height <= 541, $"{w}x{h}@{q} stays inside the cap box ({s.Width}x{s.Height})");
                    TestRunner.AssertNear((float)w / h, (float)s.Width / s.Height, 0.02f, $"{w}x{h}@{q} aspect");
                }
        });

        TestRunner.Run("A refused allocation retries smaller, strictly and by a fixed share", () =>
        {
            CloudReducedSize a = CloudReducedPlan.Plan(1920, 1080, 1f, 0), b = CloudReducedPlan.Plan(1920, 1080, 1f, 1),
                c = CloudReducedPlan.Plan(1920, 1080, 1f, 2);
            TestRunner.Assert(a.Pixels > b.Pixels && b.Pixels > c.Pixels, "each attempt is smaller");
            TestRunner.AssertNear(0.7f, (float)b.Width / a.Width, 0.01f, "second attempt width share");
            TestRunner.AssertNear(0.49f, (float)c.Width / a.Width, 0.01f, "third attempt width share");
            TestRunner.AssertEqual(3, CloudReducedPlan.MaxAttempts, "attempt budget");
        });

        TestRunner.Run("Memory matches the cost the pool will see", () =>
        {
            var size = new CloudReducedSize(960, 540);
            TestRunner.AssertEqual(16_588_800L, CloudReducedPlan.Bytes(size, true), "temporal: five targets, 32 bytes a texel");
            TestRunner.AssertEqual(10_368_000L, CloudReducedPlan.Bytes(size, false), "no history: three targets, 20 bytes a texel");
            TestRunner.Assert(CloudReducedPlan.Bytes(size, true) < 18L * 1024 * 1024, "a 1080p cloud image stays under 18 MiB (the old one took 19.8)");
            TestRunner.Assert(CloudReducedPlan.Bytes(size, false) < CloudReducedPlan.Bytes(size, true), "history costs memory");
        });

        TestRunner.Run("History is reusable across ordinary flight and turns", () =>
        {
            TestRunner.AssertEqual(CloudHistoryReason.Reusable, CloudHistoryGate.Evaluate(Steady()), "steady");
            TestRunner.AssertEqual(CloudHistoryReason.Reusable, CloudHistoryGate.Evaluate(Steady(travel: 400f, turn: 30f, fov: 10f)), "fast");
            TestRunner.AssertEqual(CloudHistoryReason.Reusable, CloudHistoryGate.Evaluate(Steady(gap: CloudHistoryGate.MaxFrameGap)), "a few skipped frames");
            TestRunner.AssertEqual(CloudHistoryReason.Reusable, CloudHistoryGate.Evaluate(Steady(travel: 0f, turn: 0f)), "paused camera");
        });

        TestRunner.Run("History is dropped for every cut, and says why", () =>
        {
            TestRunner.AssertEqual(CloudHistoryReason.Disabled, CloudHistoryGate.Evaluate(Steady(enabled: false)), "blend off");
            TestRunner.AssertEqual(CloudHistoryReason.NoPrevious, CloudHistoryGate.Evaluate(Steady(has: false)), "first frame");
            TestRunner.AssertEqual(CloudHistoryReason.CameraChanged, CloudHistoryGate.Evaluate(Steady(camera: false)), "other camera");
            TestRunner.AssertEqual(CloudHistoryReason.TargetChanged, CloudHistoryGate.Evaluate(Steady(target: false)), "other target or viewport");
            TestRunner.AssertEqual(CloudHistoryReason.SizeChanged, CloudHistoryGate.Evaluate(Steady(size: false)), "targets rebuilt");
            TestRunner.AssertEqual(CloudHistoryReason.FrameGap, CloudHistoryGate.Evaluate(Steady(gap: CloudHistoryGate.MaxFrameGap + 1)), "frames skipped");
            TestRunner.AssertEqual(CloudHistoryReason.FrameGap, CloudHistoryGate.Evaluate(Steady(gap: 0)), "no frame between");
            TestRunner.AssertEqual(CloudHistoryReason.FrameGap, CloudHistoryGate.Evaluate(Steady(gap: -4)), "time went backwards");
            TestRunner.AssertEqual(CloudHistoryReason.Teleported, CloudHistoryGate.Evaluate(Steady(travel: CloudHistoryGate.MaxTravel + 1f)), "respawn");
            TestRunner.AssertEqual(CloudHistoryReason.Spun, CloudHistoryGate.Evaluate(Steady(turn: CloudHistoryGate.MaxTurn + 1f)), "view cut");
            TestRunner.AssertEqual(CloudHistoryReason.ZoomJump, CloudHistoryGate.Evaluate(Steady(fov: CloudHistoryGate.MaxFovChange + 1f)), "zoom jump");
        });

        TestRunner.Run("History gate never trusts a broken measurement", () =>
        {
            TestRunner.AssertEqual(CloudHistoryReason.Teleported, CloudHistoryGate.Evaluate(Steady(travel: float.NaN)), "NaN travel");
            TestRunner.AssertEqual(CloudHistoryReason.Teleported, CloudHistoryGate.Evaluate(Steady(travel: float.PositiveInfinity)), "infinite travel");
            TestRunner.AssertEqual(CloudHistoryReason.Spun, CloudHistoryGate.Evaluate(Steady(turn: float.NaN)), "NaN turn");
            TestRunner.AssertEqual(CloudHistoryReason.ZoomJump, CloudHistoryGate.Evaluate(Steady(fov: float.NaN)), "NaN fov");
        });

        TestRunner.Run("Gate reasons keep their precedence: structure before motion", () =>
        {
            TestRunner.AssertEqual(CloudHistoryReason.Disabled, CloudHistoryGate.Evaluate(Steady(enabled: false, has: false, travel: 1e9f)), "disabled wins");
            TestRunner.AssertEqual(CloudHistoryReason.NoPrevious, CloudHistoryGate.Evaluate(Steady(has: false, camera: false)), "no previous before camera");
            TestRunner.AssertEqual(CloudHistoryReason.CameraChanged, CloudHistoryGate.Evaluate(Steady(camera: false, size: false, gap: 99)), "camera before the rest");
            TestRunner.AssertEqual(CloudHistoryReason.FrameGap, CloudHistoryGate.Evaluate(Steady(gap: 9, travel: 1e9f)), "gap before travel");
        });

        TestRunner.Run("Jitter steps by the golden ratio and spreads evenly", () =>
        {
            float phase = 0f;
            var seen = new List<float>();
            for (int i = 0; i < 34; i++)
            {
                phase = CloudJitter.Next(phase, true);
                TestRunner.Assert(phase >= 0f && phase < 1f, $"phase {phase} outside [0,1)");
                seen.Add(phase);
            }
            seen.Sort();
            float widest = seen[0] + 1f - seen[seen.Count - 1];
            for (int i = 1; i < seen.Count; i++) widest = Math.Max(widest, seen[i] - seen[i - 1]);
            TestRunner.Assert(widest < 2f / 34f, $"34 frames leave a gap of {widest}: not low-discrepancy");
            TestRunner.AssertNear(CloudJitter.GoldenStep, CloudJitter.Next(0f, true), 1e-6f, "first step");
        });

        TestRunner.Run("Jitter holds still without the blend and survives bad input", () =>
        {
            TestRunner.AssertEqual(0f, CloudJitter.Next(0.4f, false), "no blend, no jitter");
            TestRunner.AssertEqual(0f, CloudJitter.Next(float.NaN, false), "no blend, NaN");
            float recovered = CloudJitter.Next(float.NaN, true);
            TestRunner.Assert(recovered >= 0f && recovered < 1f, "NaN phase restarts inside [0,1)");
            TestRunner.AssertNear(0.518034f, CloudJitter.Next(0.9f, true), 1e-5f, "wraps past 1");
            TestRunner.Assert(CloudJitter.Next(7.9f, true) < 1f, "large phase wraps");
        });

        TestRunner.Run("A set the composite reads is only ever rebuilt behind the full-resolution march", () =>
        {
            TestRunner.AssertEqual(CloudTargetStep.Keep, CloudTargetPlan.Decide(true, true, true), "fits: keep it");
            TestRunner.AssertEqual(CloudTargetStep.Keep, CloudTargetPlan.Decide(false, true, true), "fits while warming up: keep it");
            TestRunner.AssertEqual(CloudTargetStep.DrawThenRebuild, CloudTargetPlan.Decide(true, true, false),
                "on screen and no longer suits: draw with it, rebuild next frame");
            TestRunner.AssertEqual(CloudTargetStep.RebuildNow, CloudTargetPlan.Decide(false, true, false), "nobody reads it: rebuild now");
            TestRunner.AssertEqual(CloudTargetStep.RebuildNow, CloudTargetPlan.Decide(false, false, false), "nothing built yet: build now");
            TestRunner.AssertEqual(CloudTargetStep.RebuildNow, CloudTargetPlan.Decide(true, false, false), "lost targets cannot be drawn with: rebuild now");

            // The frames of one switch: live and unsuited, then hidden while rebuilt, then live on the new set.
            bool composited = true, fits = false;
            TestRunner.AssertEqual(CloudTargetStep.DrawThenRebuild, CloudTargetPlan.Decide(composited, true, fits), "frame 1");
            composited = false;
            TestRunner.AssertEqual(CloudTargetStep.RebuildNow, CloudTargetPlan.Decide(composited, true, fits), "frame 2 builds");
            composited = true; fits = true;
            TestRunner.AssertEqual(CloudTargetStep.Keep, CloudTargetPlan.Decide(composited, true, fits), "frame 3 shows the new set");
        });

        TestRunner.Run("The first frames of a history average, then the steady weight takes over", () =>
        {
            TestRunner.AssertNear(1f, CloudBlend.NewFrameWeight(0.08f, 0), 1e-6f, "no history: all of the new frame");
            TestRunner.AssertNear(0.5f, CloudBlend.NewFrameWeight(0.08f, 1), 1e-6f, "one frame held: a plain average of two");
            TestRunner.AssertNear(0.25f, CloudBlend.NewFrameWeight(0.08f, 3), 1e-6f, "three held: one in four");
            TestRunner.AssertNear(1f / 12f, CloudBlend.NewFrameWeight(0.08f, 11), 1e-6f, "eleven held: still averaging");
            TestRunner.AssertNear(0.08f, CloudBlend.NewFrameWeight(0.08f, 12), 1e-6f, "twelve held: the steady weight");
            TestRunner.AssertNear(0.08f, CloudBlend.NewFrameWeight(0.08f, 4000), 1e-6f, "long after: the steady weight");
            TestRunner.AssertNear(0.5f, CloudBlend.NewFrameWeight(0.5f, 1), 1e-6f, "a moving camera's weight is already as large");
            TestRunner.AssertNear(0.5f, CloudBlend.NewFrameWeight(0.5f, 400), 1e-6f, "and stays");
            TestRunner.AssertNear(1f, CloudBlend.NewFrameWeight(0.08f, -7), 1e-6f, "a negative count is no history");
            TestRunner.AssertNear(0.5f, CloudBlend.NewFrameWeight(float.NaN, 1), 1e-6f, "a bad steady weight falls back to averaging");
            float last = 1f;
            for (int held = 0; held < 40; held++)
            {
                float w = CloudBlend.NewFrameWeight(0.08f, held);
                TestRunner.Assert(w <= last + 1e-6f && w >= 0.08f - 1e-6f && w <= 1f, $"weight {w} at {held} held falls steadily to the floor");
                last = w;
            }
        });

        TestRunner.Run("Render mode follows settings and capability, never whether a frame ran", () =>
        {
            TestRunner.AssertEqual(CloudRenderMode.Hidden, CloudRenderPlan.Decide(true, true, true, false, false), "excluded camera");
            TestRunner.AssertEqual(CloudRenderMode.Hidden, CloudRenderPlan.Decide(true, false, true, false, true), "excluded camera, even with plumes");
            TestRunner.AssertEqual(CloudRenderMode.Full, CloudRenderPlan.Decide(false, false, false, false, false), "reduced off: full resolution");
            TestRunner.AssertEqual(CloudRenderMode.Full, CloudRenderPlan.Decide(false, false, true, true, false), "reduced off ignores a failed pass");
            TestRunner.AssertEqual(CloudRenderMode.Reduced, CloudRenderPlan.Decide(false, true, true, false, false), "reduced");
            TestRunner.AssertEqual(CloudRenderMode.Reduced, CloudRenderPlan.Decide(false, true, true, false, true), "reduced with plumes");
            TestRunner.AssertEqual(CloudRenderMode.Hidden, CloudRenderPlan.Decide(false, true, false, false, false), "no composite shader: native clouds");
            TestRunner.AssertEqual(CloudRenderMode.Hidden, CloudRenderPlan.Decide(false, true, true, true, false), "targets refused: native clouds");
            TestRunner.AssertEqual(CloudRenderMode.Full, CloudRenderPlan.Decide(false, true, false, false, true), "no composite shader but plumes: full resolution");
            TestRunner.AssertEqual(CloudRenderMode.Full, CloudRenderPlan.Decide(false, true, true, true, true), "targets refused but plumes: full resolution");
        });

        TestRunner.EndSuite();
    }
}
