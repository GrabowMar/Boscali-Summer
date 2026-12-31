using System;
using BoscaliSummer.Core.Ui.Pure;
using System.Collections.Generic;
using BoscaliSummer.Features.World.Domain;
using BoscaliSummer.Features.World.Visuals;

namespace BoscaliSummer.Tests.Suites;

internal static class CloudReducedTests
{
    private static CloudViewChange Steady(bool enabled = true, bool has = true, bool camera = true, bool target = true,
        bool size = true, int gap = 1, float travel = 3f, float turn = 1f, float fov = 0f, bool projection = true) =>
        new CloudViewChange(enabled, has, camera, target, size, gap, travel, turn, fov, projection);

    public static void Run()
    {
        TestRunner.BeginSuite("17. Reduced-resolution clouds (CloudReducedPlan, CloudHistoryGate, CloudJitter, CloudBlend, CloudRenderPlan, CloudTargetPlan)");

        TestRunner.Run("Plan keeps the shipped sizes: rays for a third of a 1080p screen, an image of two thirds, capped for bigger ones", () =>
        {
            void Is(int w, int h, float q, bool temporal, int ew, int eh, int iw, int ih)
            {
                CloudReducedSize s = CloudReducedPlan.Plan(w, h, q, temporal), image = CloudReducedPlan.Image(s, temporal);
                TestRunner.AssertEqual(ew, s.Width, $"{w}x{h}@{q} width");
                TestRunner.AssertEqual(eh, s.Height, $"{w}x{h}@{q} height");
                TestRunner.AssertEqual(iw, image.Width, $"{w}x{h}@{q} image width");
                TestRunner.AssertEqual(ih, image.Height, $"{w}x{h}@{q} image height");
            }
            Is(1920, 1080, 1f, true, 640, 360, 1280, 720);
            Is(2560, 1440, 1f, true, 640, 360, 1280, 720);
            Is(3840, 2160, 1f, true, 640, 360, 1280, 720);
            Is(1280, 720, 1f, true, 427, 240, 854, 480);
            Is(1920, 1080, 0.5f, true, 320, 180, 640, 360);
            Is(1920, 1080, 1f, false, 960, 540, 960, 540);
            Is(1536, 864, 1f, false, 768, 432, 768, 432);
            Is(1920, 1080, 0.75f, false, 720, 405, 720, 405);
            Is(1280, 720, 1f, false, 640, 360, 640, 360);
        });

        TestRunner.Run("Plan clamps quality, never collapses and never outgrows the cap", () =>
        {
            CloudReducedSize low = CloudReducedPlan.Plan(1920, 1080, -3f, true), floor = CloudReducedPlan.Plan(1920, 1080, CloudReducedPlan.MinQuality, true);
            TestRunner.AssertEqual(floor.Width, low.Width, "below the floor clamps up");
            CloudReducedSize high = CloudReducedPlan.Plan(1920, 1080, 9f, true), top = CloudReducedPlan.Plan(1920, 1080, 1f, true);
            TestRunner.AssertEqual(top.Width, high.Width, "above 1 clamps down");
            CloudReducedSize tiny = CloudReducedPlan.Plan(1, 1, 0.25f, true, 2);
            TestRunner.Assert(tiny.Width >= CloudReducedPlan.MinSide && tiny.Height >= CloudReducedPlan.MinSide, "tiny screen keeps a usable target");
            CloudReducedSize zero = CloudReducedPlan.Plan(0, -5, 1f, true);
            TestRunner.Assert(zero.Width >= CloudReducedPlan.MinSide && zero.Height >= CloudReducedPlan.MinSide, "bad sizes do not produce an empty target");
            foreach (int w in new[] { 640, 1366, 1920, 2560, 3440, 3840, 7680 })
                foreach (float q in new[] { 0.25f, 0.5f, 0.75f, 1f })
                {
                    int h = w * 9 / 16;
                    foreach (bool temporal in new[] { false, true })
                    {
                        CloudReducedSize s = CloudReducedPlan.Image(CloudReducedPlan.Plan(w, h, q, temporal), temporal);
                        TestRunner.Assert(temporal ? s.Width <= 1282 && s.Height <= 722 : s.Width <= 961 && s.Height <= 541, $"{w}x{h}@{q} stays inside the cap box ({s.Width}x{s.Height})");
                        TestRunner.AssertNear((float)w / h, (float)s.Width / s.Height, 0.03f, $"{w}x{h}@{q} aspect");
                    }
                }
        });

        TestRunner.Run("A refused allocation retries smaller, strictly and by a fixed share", () =>
        {
            CloudReducedSize a = CloudReducedPlan.Plan(1920, 1080, 1f, true, 0), b = CloudReducedPlan.Plan(1920, 1080, 1f, true, 1),
                c = CloudReducedPlan.Plan(1920, 1080, 1f, true, 2);
            TestRunner.Assert(a.Pixels > b.Pixels && b.Pixels > c.Pixels, "each attempt is smaller");
            TestRunner.AssertNear(0.7f, (float)b.Width / a.Width, 0.01f, "second attempt width share");
            TestRunner.AssertNear(0.49f, (float)c.Width / a.Width, 0.01f, "third attempt width share");
            TestRunner.AssertEqual(3, CloudReducedPlan.MaxAttempts, "attempt budget");
        });

        TestRunner.Run("Memory matches the cost the pool will see", () =>
        {
            long blended = CloudReducedPlan.Bytes(new CloudReducedSize(640, 360), true);
            TestRunner.AssertEqual(24_883_200L, blended, "temporal: the march and two images, 12 bytes a texel");
            TestRunner.AssertEqual(12_441_600L, CloudReducedPlan.Bytes(new CloudReducedSize(960, 540), false), "no history: the march and one image of its size");
            TestRunner.Assert(blended < 25L * 1024 * 1024, "a 1080p cloud image leaves a fifth of the pool's 32 MiB for the rest of the sky");
        });

        TestRunner.Run("An upscaler's shift of the screen is read off the projections", () =>
        {
            // A jitter of +0.25 pixels on 1280: a translation t = 2 * 0.25 / 1280 in clip space takes t from m02 (w is minus z).
            TestRunner.AssertNear(0.25f / 1280f, CloudJitter.ScreenShift(0f, -2f * 0.25f / 1280f), 1e-8f, "a quarter pixel right");
            TestRunner.AssertNear(-0.5f / 720f, CloudJitter.ScreenShift(0.1f, 0.1f + 2f * 0.5f / 720f), 1e-7f, "half a pixel back, off-axis camera");
            TestRunner.AssertEqual(0f, CloudJitter.ScreenShift(0.1f, 0.1f), "no upscaler, no shift");
            TestRunner.AssertEqual(0f, CloudJitter.ScreenShift(0f, float.NaN), "a broken projection does not move the clouds");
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
            TestRunner.AssertEqual(CloudHistoryReason.ProjectionChanged, CloudHistoryGate.Evaluate(Steady(projection: false)), "clip planes, aspect or off-axis projection changed");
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
            TestRunner.AssertEqual(CloudHistoryReason.ProjectionChanged, CloudHistoryGate.Evaluate(Steady(projection: false, gap: 9, travel: 1e9f)), "projection before gap and travel");
            TestRunner.AssertEqual(CloudHistoryReason.FrameGap, CloudHistoryGate.Evaluate(Steady(gap: 9, travel: 1e9f)), "gap before travel");
        });

        TestRunner.Run("Four frames send a ray through each image texel once, and each texel's own rays spread evenly in depth", () =>
        {
            var texels = new HashSet<(float, float)>();
            for (int frame = 7; frame < 11; frame++) texels.Add(CloudJitter.Shift(frame, true));
            TestRunner.AssertEqual(4, texels.Count, "four different texels in any four frames");
            foreach ((float x, float y) in texels) TestRunner.Assert(Math.Abs(x) == 0.25f && Math.Abs(y) == 0.25f, $"({x}, {y}) is the middle of an image texel");
            (float ax, float ay) = CloudJitter.Shift(0, true);
            (float bx, float by) = CloudJitter.Shift(1, true);
            TestRunner.Assert(ax == -bx && ay == -by, "opposite corners follow each other");

            var seen = new List<float>();
            for (int i = 0; i < 34 * CloudJitter.Cycle; i++)
            {
                float phase = CloudJitter.Phase(i, true);
                TestRunner.Assert(phase >= 0f && phase < 1f, $"phase {phase} outside [0,1)");
                if (i % CloudJitter.Cycle == 0) seen.Add(phase);
            }
            seen.Sort();
            float widest = seen[0] + 1f - seen[seen.Count - 1];
            for (int i = 1; i < seen.Count; i++) widest = Math.Max(widest, seen[i] - seen[i - 1]);
            TestRunner.Assert(widest < 2f / 34f, $"a texel's 34 rays leave a gap of {widest}: not low-discrepancy");
        });

        TestRunner.Run("A still picture is kept after it settled, and drawn again for any change", () =>
        {
            var gate = new CloudStillGate();
            float[] at = { 100f, 2000f, 0.5f }, tolerance = { 0.05f, 0.05f, 0.001f };
            bool Step(float[] values, int content = 1, bool usable = true) => gate.Step(values, tolerance, content, usable);
            bool Settle(float[] values)
            {
                bool still = false;
                for (int i = 0; i <= CloudStillGate.SettleFrames; i++) still = Step(values);
                return still;
            }
            for (int i = 0; i < CloudStillGate.SettleFrames; i++) TestRunner.Assert(!Step(at) && gate.Held == i, $"frame {i} is still settling");
            TestRunner.Assert(Step(at), "settled");
            TestRunner.Assert(Step(new[] { 100.04f, 2000f, 0.5f }), "within tolerance stays");
            TestRunner.Assert(!Step(new[] { 100.06f, 2000f, 0.5f }), "drift from where the spell started, not from last frame");
            TestRunner.Assert(Settle(at), "settles again");
            TestRunner.Assert(!Step(at, content: 2), "a new content stamp");
            TestRunner.Assert(Settle(at), "content 1 again");
            TestRunner.Assert(!Step(at, usable: false), "lightning, or no history");
            TestRunner.Assert(!Step(at), "starts over after it");
            TestRunner.Assert(Settle(at), "and settles");
            gate.Reset();
            TestRunner.Assert(!Step(at), "reset");
            TestRunner.Assert(!Step(new[] { float.NaN, 2000f, 0.5f }) && !Step(new[] { float.NaN, 2000f, 0.5f }), "a broken value is never still");
        });

        TestRunner.Run("The sky reflection is redrawn for a change, while a new sky settles, and once a minute", () =>
        {
            TestRunner.Assert(!SkyReflectionCadence.Due(100, 2, true), "never more often than the least time");
            TestRunner.Assert(SkyReflectionCadence.Due(100, 3, true), "changed light");
            TestRunner.Assert(!SkyReflectionCadence.Due(100, 59, false), "unchanged: kept");
            TestRunner.Assert(SkyReflectionCadence.Due(100, 60, false), "once a minute anyway");
            TestRunner.Assert(SkyReflectionCadence.Due(12, 3, false), "settling: every third second");
        });

        TestRunner.Run("Jitter holds still without the blend", () =>
        {
            TestRunner.AssertEqual(0f, CloudJitter.Phase(9, false), "no blend, no jitter");
            TestRunner.AssertEqual((0f, 0f), CloudJitter.Shift(5, false), "no blend, the ray stays in the middle");
        });

        TestRunner.Run("A still spell settles on the same rays", () =>
        {
            TestRunner.AssertEqual(3, CloudJitter.Step(9000, 3), "counted from where the spell began");
            TestRunner.AssertEqual(5000 & 1023, CloudJitter.Step(5000, -1), "a moving picture follows the frame");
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

        TestRunner.Run("CloudCacheAltitude buckets active ceilings cleanly and resists flight thrash", () =>
        {
            TestRunner.AssertNear(6030f, CloudCacheAltitude.BucketSpan(2500f), 1e-3f, "fair cumulus uses 6 km ceiling");
            TestRunner.AssertNear(10030f, CloudCacheAltitude.BucketSpan(7500f), 1e-3f, "congestus uses 10 km ceiling");
            TestRunner.AssertNear(16030f, CloudCacheAltitude.BucketSpan(14000f), 1e-3f, "storm anvil uses 16 km ceiling");
            TestRunner.AssertNear(16030f, CloudCacheAltitude.BucketSpan(float.NaN), 1e-3f, "NaN falls back safely to full ceiling");
            TestRunner.AssertNear(6030f, CloudCacheAltitude.BucketSpan(-500f), 1e-3f, "negative clamps to minimum bucket");

            // Non-whole flight step never shrinks (avoids thrashing), but expands immediately if a taller top enters.
            TestRunner.AssertNear(10030f, CloudCacheAltitude.ResolveSpan(10030f, 3000f, wholeRebuild: false), 1e-3f, "no shrink during steady flight");
            TestRunner.AssertNear(6030f, CloudCacheAltitude.ResolveSpan(10030f, 3000f, wholeRebuild: true), 1e-3f, "shrinks cleanly on whole rebuild");
            TestRunner.AssertNear(10030f, CloudCacheAltitude.ResolveSpan(6030f, 5900f, wholeRebuild: false), 1e-3f, "expands immediately before clipping");
            TestRunner.AssertNear(14030f, CloudCacheAltitude.ResolveSpan(10030f, 12000f, wholeRebuild: false), 1e-3f, "expands to storm ceiling");
            TestRunner.AssertNear(6030f, CloudCacheAltitude.ResolveSpan(float.NaN, 2500f, wholeRebuild: false), 1e-3f, "NaN current span resolves from the ceiling bucket");
            TestRunner.AssertNear(16030f, CloudCacheAltitude.ResolveSpan(10030f, float.PositiveInfinity, wholeRebuild: false), 1e-3f, "infinite top expands to the full ceiling");
        });

        TestRunner.Run("CloudClearMap gives every cache volume its own rows at each allocation level", () =>
        {
            foreach (int level in new[] { 0, 1, 2 })
            {
                int next = 0;
                int[] slices = { 96 >> level, 80 >> level, 64 >> level, 48 >> level };
                for (int c = 0; c < 4; c++)
                {
                    CloudClearMap.RowsOf(c, slices[c], out int first, out int count);
                    TestRunner.Assert(first >= next, $"volume {c} at level {level} starts after the one before it");
                    TestRunner.Assert(count * CloudClearMap.TilesAcross >= CloudClearMap.Layers(slices[c]), $"volume {c} has a tile for every layer");
                    TestRunner.AssertEqual(slices[c], CloudClearMap.Layers(slices[c]) * CloudClearMap.SlicesPerLayer, $"volume {c}: no slice left over");
                    next = first + count;
                }
                TestRunner.Assert(next <= CloudClearMap.Rows, "the map holds all four");
            }
        });

        TestRunner.Run("CloudCacheAltitude adaptive ceilings give finer low/mid slices and exact sqrt inverse", () =>
        {
            const int depth = 64;
            float span = CloudCacheAltitude.FullSpan;
            float prevHi = CloudCacheAltitude.FloorY - 1000f;
            for (int s = 0; s < depth; s++)
            {
                CloudCacheAltitude.SliceBounds(s, depth, CloudCacheAltitude.FloorY, span, CloudCacheAltitude.Power, out float lo, out float hi);
                TestRunner.Assert(hi > lo, $"slice {s} has positive thickness");
                if (s > 0) TestRunner.Assert(lo <= prevHi, $"slice {s} overlaps predecessor");
                prevHi = hi;
            }
            // Adaptive LowSpan (6 km) and MidSpan (10 km) ceilings tighten cumulus/congestus slices dramatically vs fixed 16 km.
            float lowY0 = CloudCacheAltitude.SliceY(32f / depth, CloudCacheAltitude.FloorY, CloudCacheAltitude.LowSpan, CloudCacheAltitude.Power);
            float lowY1 = CloudCacheAltitude.SliceY(33f / depth, CloudCacheAltitude.FloorY, CloudCacheAltitude.LowSpan, CloudCacheAltitude.Power);
            float fullY0 = CloudCacheAltitude.SliceY(32f / depth, CloudCacheAltitude.FloorY, CloudCacheAltitude.FullSpan, CloudCacheAltitude.Power);
            float fullY1 = CloudCacheAltitude.SliceY(33f / depth, CloudCacheAltitude.FloorY, CloudCacheAltitude.FullSpan, CloudCacheAltitude.Power);
            TestRunner.Assert((lowY1 - lowY0) < (fullY1 - fullY0) * 0.45f,
                $"low-span slice {lowY1 - lowY0:F1} m should be <45% of full-span {fullY1 - fullY0:F1} m");

            // Exact GPU CacheUvw inverse: ((y - FloorY) / span)^(1 / Power).
            foreach (float y in new[] { 500f, 1500f, 6000f, 12000f })
            {
                float ny = (y - CloudCacheAltitude.FloorY) / span;
                float v = (float)Math.Pow(ny, 1.0 / CloudCacheAltitude.Power);
                float roundTrip = CloudCacheAltitude.SliceY(v, CloudCacheAltitude.FloorY, span, CloudCacheAltitude.Power);
                TestRunner.AssertNear(y, roundTrip, 0.05f, $"GPU inverse round-trip at y={y}");
            }
            // Non-finite inputs stay finite.
            TestRunner.AssertNear(CloudCacheAltitude.FloorY, CloudCacheAltitude.SliceY(float.NaN, CloudCacheAltitude.FloorY, span, CloudCacheAltitude.Power), 1e-3f, "NaN v clamps safely to FloorY");
        });

        TestRunner.Run("Ladder.Mix stays continuous across the 0.02/0.98 hand-over boundaries", () =>
        {
            TestRunner.AssertNear(0.25f, Ladder.Mix(0.25f, 0.85f, 0.02f), 1e-5f, "low clamp");
            TestRunner.AssertNear(0.25f, Ladder.Mix(0.25f, 0.85f, 0.0201f), 1e-3f, "continuous past 0.02");
            TestRunner.AssertNear(0.85f, Ladder.Mix(0.25f, 0.85f, 0.9799f), 1e-3f, "continuous before 0.98");
            TestRunner.AssertNear(0.85f, Ladder.Mix(0.25f, 0.85f, 0.98f), 1e-5f, "high clamp");
            TestRunner.AssertNear(0.5f, Ladder.Mix(0.25f, 0.75f, 0.5f), 1e-5f, "midpoint preserved around mean");
        });

        TestRunner.Run("CloudNoise3D.GenerateDetail stays sub-Nyquist with full 4-channel dynamic range", () =>
        {
            const int n = 32;
            byte[] data = CloudNoise3D.GenerateDetail(n, 131);
            TestRunner.AssertEqual(n * n * n * 4, data.Length, "RGBA byte count");
            for (int ch = 0; ch < 4; ch++)
            {
                byte min = 255, max = 0;
                for (int i = ch; i < data.Length; i += 4)
                {
                    if (data[i] < min) min = data[i];
                    if (data[i] > max) max = data[i];
                }
                TestRunner.Assert(min <= 2 && max >= 253, $"channel {ch} spans full range [{min},{max}]");
            }
            // Sub-Nyquist check: highest Worley octave period must leave >= 4 texels per cell on a 64^3 texture.
            TestRunner.Assert(CloudNoise3D.MaxDetailCellPeriod <= 16, $"max detail cell period {CloudNoise3D.MaxDetailCellPeriod} must stay <= 16 for 64^3 (4 texels/cell)");
        });

        TestRunner.Run("SeaState keeps calm seas serene while storms build much rougher seas", () =>
        {
            float calmWind = SeaState.SeaWind(3.5f, 0.15f, 0f, 0f, 0f);
            float[] calmAmps = new float[SeaState.WaveCount];
            SeaState.Amplitudes(calmWind, calmAmps);
            float calmHs = SeaState.SignificantHeight(calmAmps);
            TestRunner.Assert(calmWind <= 4.5f, $"calm sea wind stays low ({calmWind:F2})");
            TestRunner.Assert(calmHs >= 0.5f && calmHs <= 1.2f, $"calm significant wave height stays serene ({calmHs:F2} m)");
            TestRunner.Assert(SeaState.Whitecaps(calmWind) < 0.002f, "calm sea has virtually no whitecaps");

            float stormWind = SeaState.SeaWind(14f, 1f, 1f, 0.8f, 16f);
            float[] stormAmps = new float[SeaState.WaveCount];
            SeaState.Amplitudes(stormWind, stormAmps);
            float stormHs = SeaState.SignificantHeight(stormAmps);
            TestRunner.Assert(stormWind >= 28f && stormWind <= 35f, $"severe storm wind reaches gale/storm force ({stormWind:F2} m/s)");
            TestRunner.Assert(stormHs >= 8.5f && stormHs <= SeaState.HeightCap + 0.01f, $"storm significant wave height builds dramatically ({stormHs:F2} m)");
            TestRunner.Assert(SeaState.Whitecaps(stormWind) >= 0.30f, $"storm whitecap coverage rises ({SeaState.Whitecaps(stormWind):F3})");
            TestRunner.Assert(SeaState.Ripples(stormWind) >= 1.40f, $"gale ripples exceed old 1.0 cap ({SeaState.Ripples(stormWind):F2})");
            TestRunner.Assert(SeaState.Streaks(stormWind) >= 0.95f, "storm windrows reach full strength");
            // 3-arg overload still works for callers without stormCore/gust.
            TestRunner.AssertNear(SeaState.SeaWind(5f, 0.5f, 0.2f), SeaState.SeaWind(5f, 0.5f, 0.2f, 0f, 0f), 1e-5f, "3-arg SeaWind matches 5-arg zero storm");
        });

        TestRunner.Run("SeaState dual-spectrum wind, spatial storm factor, and Gerstner convexity", () =>
        {
            // Calm ambient stays low and collapses storm peak to ambient when no storms exist.
            float amb = SeaState.AmbientSeaWind(3.5f, 0.2f);
            TestRunner.Assert(amb >= SeaState.CalmFloor && amb <= 5.5f, $"ambient calm wind bounded ({amb:F2})");
            TestRunner.AssertNear(amb, SeaState.StormPeakWind(amb, 0f, amb), 1e-4f, "calm sky collapses storm peak to ambient");
            TestRunner.AssertNear(SeaState.CalmFloor, SeaState.AmbientSeaWind(float.NaN, float.NaN), 1e-4f, "NaN ambient falls back safely");

            // Active nearby storm raises storm peak wind dramatically while ambient remains calm.
            float peak = SeaState.StormPeakWind(amb, 0.85f, amb);
            TestRunner.Assert(peak >= 24f && peak <= 35f, $"active storm cell raises storm peak wind ({peak:F2} m/s)");

            // Review Focus #1: dry fair-weather cumulus (cellShape=1, rain=0, no core/outflow) must NEVER trigger storm swells.
            TestRunner.AssertNear(0f, SeaState.SpatialStormFactor(1f, 0f, 0f, 0f), 1e-5f, "dry fair-weather cumulus yields 0 localStorm");
            TestRunner.AssertNear(0f, SeaState.SpatialStormFactor(float.NaN, float.PositiveInfinity, float.NaN, float.NaN), 1e-5f, "NaN/Inf SpatialStormFactor falls back to 0");
            TestRunner.AssertNear(amb, SeaState.StormPeakWind(amb, float.NaN, float.PositiveInfinity), 1e-4f, "NaN/Inf StormPeakWind stays finite");
            float stratRain = SeaState.SpatialStormFactor(0f, 0.6f, 0f, 0f);
            TestRunner.Assert(stratRain >= 0.40f && stratRain <= 0.55f, $"steady stratiform rain yields moderate chop ({stratRain:F3})");
            float convStorm = SeaState.SpatialStormFactor(0.85f, 0.7f, 0f, 0f);
            TestRunner.Assert(convStorm >= 0.88f && convStorm <= 1f, $"convective rain core reaches near-full storm ({convStorm:F3})");
            float coreOnly = SeaState.SpatialStormFactor(0f, 0f, 0.75f, 0f);
            TestRunner.AssertNear(0.75f, coreOnly, 1e-5f, "coreFoot-only drives local storm");
            float outflowOnly = SeaState.SpatialStormFactor(0.1f, 0f, 0f, 0.85f);
            TestRunner.Assert(outflowOnly >= 0.84f && outflowOnly <= 1f, $"outflow gust ring drives local storm ({outflowOnly:F3})");

            // Review Focus #2: across all localStorm blends t in [0, 1] up to max wind 35 m/s the sea never folds, or keeps 3.5 sigma clear of it.
            float[] baseAmps = new float[SeaState.WaveCount];
            float[] stormAmps = new float[SeaState.WaveCount];
            SeaState.Amplitudes(amb, baseAmps);
            SeaState.Amplitudes(35f, stormAmps);
            float qBase = SeaState.NormalizedSteepness(amb, baseAmps);
            float qStorm = SeaState.NormalizedSteepness(35f, stormAmps);
            for (int step = 0; step <= 4; step++)
            {
                float t = step * 0.25f;
                float leanSum = 0f, spread = 0f;
                for (int i = 0; i < SeaState.WaveCount; i++)
                {
                    float k = (float)(Math.PI * 2.0 / SeaState.Wavelength(i));
                    float qa = qBase * baseAmps[i] + (qStorm * stormAmps[i] - qBase * baseAmps[i]) * t;
                    leanSum += k * qa;
                    spread += 0.5f * k * qa * k * qa;
                }
                float threeAndAHalfSigma = 3.5f * (float)Math.Sqrt(spread);
                TestRunner.Assert(Math.Min(leanSum, threeAndAHalfSigma) <= 1f, $"the sea at t={t:F2} stays non-folding ({leanSum:F3}, {threeAndAHalfSigma:F3})");
            }
        });

        TestRunner.Run("SeaState ship bow spray and sea-skimming missile spray intensities stay bounded", () =>
        {
            TestRunner.AssertNear(0f, SeaState.ShipBowSprayIntensity(1f, 3f, 0.8f), 1e-5f, "stationary ship emits no bow spray");
            TestRunner.AssertNear(0f, SeaState.ShipBowSprayIntensity(12f, 0.8f, 0.2f), 1e-5f, "bow spray is continuous at stormIntensity=0.2 threshold");
            TestRunner.AssertNear(0f, SeaState.ShipBowSprayIntensity(float.NaN, 5f, 1f), 1e-5f, "NaN bow spray returns 0");
            float roughBow = SeaState.ShipBowSprayIntensity(12f, 5f, 0.8f);
            TestRunner.Assert(roughBow >= 0.45f && roughBow <= 1f, $"fast ship in heavy swell throws strong bow spray ({roughBow:F3})");

            TestRunner.AssertNear(0f, SeaState.MissileSprayIntensity(45f, 300f), 1e-5f, "high missile emits no sea spray");
            TestRunner.AssertNear(0f, SeaState.MissileSprayIntensity(10f, 30f), 1e-5f, "slow object emits no missile spray");
            TestRunner.AssertNear(0f, SeaState.MissileSprayIntensity(float.NaN, float.PositiveInfinity), 1e-5f, "NaN/Inf missile spray returns 0");
            float skimmer = SeaState.MissileSprayIntensity(6f, 280f);
            TestRunner.Assert(skimmer >= 0.60f && skimmer <= 1f, $"sea-skimming ASM at 6 m throws strong spray ({skimmer:F3})");
        });

        TestRunner.Run("WeatherField.FillNearestStormCores aligns storm cores to world coordinates under drift", () =>
        {
            float[] xs = new float[4], zs = new float[4], rings = new float[4], strengths = new float[4];

            var unbuilt = new WeatherField();
            TestRunner.AssertEqual(0, unbuilt.FillNearestStormCores(0f, 0f, 60000f, xs, zs, rings, strengths, 4), "unbuilt field returns 0");

            var field = new WeatherField();
            var stormKey = new WeatherKey(91u, 0f, dynamic: true, skyPin: 44);
            field.Build(stormKey, 0f, 40960f, 40960f, 15f, moving: true);
            TestRunner.AssertEqual(0, field.FillNearestStormCores(0f, 0f, 0f, xs, zs, rings, strengths, 4), "zero range returns 0");
            TestRunner.AssertEqual(0, field.FillNearestStormCores(float.NaN, 0f, 60000f, xs, zs, rings, strengths, 4), "NaN coord returns 0");
            int hugeCount = field.FillNearestStormCores(0f, 0f, 1e20f, xs, zs, rings, strengths, 4);
            TestRunner.Assert(hugeCount >= 1 && hugeCount <= 4, $"huge finite range does not overflow rings (got {hugeCount})");

            // Check drift coherence on same WeatherField instance (verifies stormCache stays aligned across moving Builds).
            float[] x0 = new float[4], z0 = new float[4], r0 = new float[4], s0 = new float[4];
            int count0 = field.FillNearestStormCores(0f, 0f, 80000f, x0, z0, r0, s0, 4);
            TestRunner.Assert(count0 >= 1 && count0 <= 4, $"t=0 supercell yields 1..4 storm cores (got {count0})");
            float drift = (float)(stormKey.OffsetAt(360f) - stormKey.OffsetAt(0f));
            float ux = field.Frame.UX, uz = field.Frame.UZ;

            field.Build(stormKey, 360f, 40960f, 40960f, 15f, moving: true);
            int stormCount = field.FillNearestStormCores(0f, 0f, 80000f, xs, zs, rings, strengths, 4);
            TestRunner.Assert(stormCount >= 1 && stormCount <= 4, $"t=360 supercell yields 1..4 storm cores (got {stormCount})");
            float prevD2 = -1f;
            for (int i = 0; i < stormCount; i++)
            {
                float d2 = xs[i] * xs[i] + zs[i] * zs[i];
                TestRunner.Assert(d2 >= prevD2 - 1e-2f, $"storm cores sorted ascending by distance ({i})");
                prevD2 = d2;
                TestRunner.Assert(rings[i] >= 3000f && rings[i] <= 12000f, $"core {i} ring radius realistic ({rings[i]:F0} m)");
                TestRunner.Assert(strengths[i] > 0.05f && strengths[i] <= 1f, $"core {i} strength bounded ({strengths[i]:F3})");
                // Review Focus #3: sampling WeatherField at returned world (x, z) must hit the actual storm rain/core under drift!
                WeatherPoint atCore = field.Sample(xs[i], zs[i]);
                TestRunner.Assert(atCore.RainRate > 5f && atCore.CoreDepth > 0.25f,
                    $"core {i} world coords ({xs[i]:F0},{zs[i]:F0}) align with drifted storm cell (rain={atCore.RainRate:F1}, core={atCore.CoreDepth:F2})");
            }
            // Verify drifted world position of the t=0 nearest core matches expected advection (-ux*drift, -uz*drift).
            WeatherPoint advected = field.Sample(x0[0] - ux * drift, z0[0] - uz * drift);
            TestRunner.Assert(advected.RainRate > 5f && advected.CoreDepth > 0.25f,
                $"t=0 core advects cleanly under dynamic drift (rain={advected.RainRate:F1}, core={advected.CoreDepth:F2})");

            // Cache invalidation on sky change: rebuilding same WeatherField as fair cumulus clears all storm cores.
            var fairKey = new WeatherKey(91u, 0f, dynamic: true, skyPin: 15);
            field.Build(fairKey, 120f, 40960f, 40960f, 15f, moving: true);
            int fairCount = field.FillNearestStormCores(0f, 0f, 60000f, xs, zs, rings, strengths, 4);
            TestRunner.AssertEqual(0, fairCount, "rebuilding field as fair cumulus invalidates cache and returns 0 cores");
        });

        TestRunner.Run("OvercastLook SkyHaze and GoldenHazeTint calibrate clear visibility and cruise golden hour", () =>
        {
            // VisibilityKm caps at 50 km in WeatherField: 50 km with zero extra haze must yield 0 sky haze (no stale 0.43 floor).
            TestRunner.AssertNear(0f, OvercastLook.SkyHaze(50f, 0f, 0f), 1e-5f, "clear 50 km visibility yields 0 sky haze");
            float clearLow = OvercastLook.SkyHaze(50f, 0.45f, 0f);
            float clearCruise = OvercastLook.SkyHaze(50f, 0.45f, 3800f);
            float misty = OvercastLook.SkyHaze(10f, 0.45f, 0f);
            TestRunner.Assert(clearLow > 0.12f && clearLow < 0.25f, $"default sea-level clear haze stays crisp ({clearLow:F3})");
            TestRunner.Assert(clearCruise < clearLow * 0.5f, $"sky haze thins cleanly at cruise altitude ({clearCruise:F3})");
            TestRunner.Assert(misty >= 0.90f && misty <= 1f, $"low visibility drives strong aerosol haze ({misty:F3})");
            TestRunner.AssertNear(0f, OvercastLook.SkyHaze(float.NaN, float.NaN, float.NaN), 1e-5f, "NaN SkyHaze stays finite");

            // Golden hour at 3800 m cruise still warms cold cyan-grey horizon fog instead of decaying away.
            float r = 0.45f, g = 0.52f, b = 0.62f;
            OvercastLook.GoldenHazeTint(0.45f, 0.08f, 0f, 3800f, ref r, ref g, ref b);
            TestRunner.Assert(r > 0.47f && b < 0.60f, $"golden haze warms 3800 m cruise fog (r={r:F3}, g={g:F3}, b={b:F3})");
            float rs = 0.45f, gs = 0.52f, bs = 0.62f;
            OvercastLook.GoldenHazeTint(0.45f, 0.08f, 1f, 3800f, ref rs, ref gs, ref bs);
            TestRunner.Assert(rs - 0.45f < (r - 0.45f) * 0.45f, "heavy storm shade suppresses golden tint");
        });

        TestRunner.Run("OvercastLook NightCloudDirect and NightCloudFill keep day unchanged and shift night to realistic cool dark range", () =>
        {
            // Daytime identity: sun direct and positive sunHeight fill are untouched.
            float dr = 1.0f, dg = 0.95f, db = 0.85f;
            OvercastLook.NightCloudDirect(false, ref dr, ref dg, ref db);
            TestRunner.AssertNear(1.0f, dr, 1e-5f, "daytime sun direct R untouched");
            TestRunner.AssertNear(0.85f, db, 1e-5f, "daytime sun direct B untouched");
            float ar = 0.4f, ag = 0.5f, ab = 0.6f, gr = 0.2f, gg = 0.22f, gb = 0.25f;
            OvercastLook.NightCloudFill(0.25f, ref ar, ref ag, ref ab, ref gr, ref gg, ref gb);
            TestRunner.AssertNear(0.4f, ar, 1e-5f, "daytime cloud ambient untouched");
            TestRunner.AssertNear(0.2f, gr, 1e-5f, "daytime cloud ground untouched");

            // Full moon: warm cream moon light becomes dimmer cool lunar silver-blue (B > G > R).
            float mr = 0.49f, mg = 0.48f, mb = 0.44f;
            OvercastLook.NightCloudDirect(true, ref mr, ref mg, ref mb);
            TestRunner.Assert(mr > 0.14f && mb < 0.28f, $"full moon scaled into realistic lunar sRGB range ({mr:F3},{mg:F3},{mb:F3})");
            TestRunner.Assert(mb > mg && mg > mr, $"moonlit clouds shift from warm tan to cool silver-blue ({mr:F3},{mg:F3},{mb:F3})");

            // Night fill: darkens ambient and ground bounce (ground darker than ambient) with cool midnight tint.
            float nar = 0.20f, nag = 0.20f, nab = 0.20f, ngr = 0.20f, ngg = 0.20f, ngb = 0.20f;
            OvercastLook.NightCloudFill(-0.30f, ref nar, ref nag, ref nab, ref ngr, ref ngg, ref ngb);
            TestRunner.Assert(nab > nar && nag > nar, $"night ambient shifts cool midnight blue ({nar:F3},{nag:F3},{nab:F3})");
            TestRunner.Assert(ngg < nag && ngr < 0.10f, $"night ground bounce drops deeper than sky ambient ({ngr:F3} < {nag:F3})");

            // Non-finite inputs clamp safely to zero.
            float br = float.NaN, bg = float.PositiveInfinity, bb = 0.5f;
            OvercastLook.NightCloudDirect(true, ref br, ref bg, ref bb);
            TestRunner.AssertNear(0f, br + bg + bb, 1e-5f, "NaN NightCloudDirect recovers cleanly to zero");
        });

        TestRunner.Run("CloudDynamicLightMath prioritizes top-4 lights, scales night/airbase glow, and rejects non-finite inputs", () =>
        {
            var slots = new CloudDynamicLight[CloudDynamicLightMath.MaxLights];
            int count = 0;
            // Insert 5 lights: 1 weak far light + 4 stronger lights -> weakest must be evicted.
            CloudDynamicLightMath.TryInsert(slots, ref count, 0f, 1000f, 0f,
                new CloudDynamicLight { X = 12000f, Y = 500f, Z = 0f, Radius = 600f, R = 0.3f, G = 0.2f, B = 0.1f, FlashWeight = 0f });
            CloudDynamicLightMath.TryInsert(slots, ref count, 0f, 1000f, 0f,
                new CloudDynamicLight { X = 400f, Y = 1000f, Z = 0f, Radius = 500f, R = 2.0f, G = 1.0f, B = 0.4f, FlashWeight = 0.2f });
            CloudDynamicLightMath.TryInsert(slots, ref count, 0f, 1000f, 0f,
                new CloudDynamicLight { X = 2000f, Y = 800f, Z = 0f, Radius = 2200f, R = 2.8f, G = 1.4f, B = 0.4f, FlashWeight = 1.0f });
            CloudDynamicLightMath.TryInsert(slots, ref count, 0f, 1000f, 0f,
                new CloudDynamicLight { X = 8000f, Y = 2500f, Z = 0f, Radius = 18000f, R = 5.5f, G = 3.5f, B = 1.8f, FlashWeight = 1.0f });
            CloudDynamicLightMath.TryInsert(slots, ref count, 0f, 1000f, 0f,
                new CloudDynamicLight { X = 600f, Y = 1100f, Z = 0f, Radius = 800f, R = 2.4f, G = 1.2f, B = 0.4f, FlashWeight = 0.3f });
            TestRunner.AssertEqual(CloudDynamicLightMath.MaxLights, count, "capped cleanly to 4 GPU slots");
            for (int i = 0; i < count; i++)
                TestRunner.Assert(slots[i].R > 1.5f, $"weak distant light evicted from slot {i} (R={slots[i].R:F2})");

            // Invalid/non-finite/negative-channel lights are rejected cleanly.
            TestRunner.AssertNear(0f, CloudDynamicLightMath.NearFade(20f, 480f), 0.01f, "own exhaust does not light the cloud around the camera");
            TestRunner.AssertNear(1f, CloudDynamicLightMath.NearFade(480f, 480f), 1e-5f, "a glow seen from outside keeps its light");
            float badScore = CloudDynamicLightMath.EvaluateScore(0f, 0f, 0f,
                new CloudDynamicLight { X = float.NaN, Y = 0f, Z = 0f, Radius = 1000f, R = 5f, G = 5f, B = 5f });
            TestRunner.AssertNear(0f, badScore, 1e-5f, "NaN dynamic light scores 0");
            float badCam = CloudDynamicLightMath.EvaluateScore(float.NaN, 0f, 0f,
                new CloudDynamicLight { X = 0f, Y = 0f, Z = 0f, Radius = 1000f, R = 5f, G = 5f, B = 5f, FlashWeight = float.NaN });
            TestRunner.AssertNear(0f, badCam, 1e-5f, "NaN camera/FlashWeight scores 0");
            float negCol = CloudDynamicLightMath.EvaluateScore(0f, 0f, 0f,
                new CloudDynamicLight { X = 0f, Y = 0f, Z = 0f, Radius = 1000f, R = 5f, G = -1f, B = 5f });
            TestRunner.AssertNear(0f, negCol, 1e-5f, "negative RGB channel light scores 0");

            // Airbase night skyglow is strictly off by day, peaks at night, and extinguishes under nuclear grid blackout.
            TestRunner.AssertNear(0f, CloudDynamicLightMath.AirbaseGlowWeight(0.20f), 1e-5f, "airbase cloud glow off in daytime");
            TestRunner.AssertNear(1f, CloudDynamicLightMath.AirbaseGlowWeight(-0.15f), 1e-5f, "airbase cloud glow active at night");
            TestRunner.AssertNear(0f, CloudDynamicLightMath.AirbaseGlowWithBlackout(-0.15f, 1f), 1e-5f, "nuclear blackout kills night airbase skyglow");
            TestRunner.AssertNear(0.5f, CloudDynamicLightMath.AirbaseGlowWithBlackout(-0.15f, 0.5f), 1e-5f, "partial blackout halves night airbase skyglow");
            TestRunner.Assert(CloudDynamicLightMath.NuclearLightRadius(1500f, 1f, 1f, 0f) >= 85000f, "peak nuclear flash light reaches blast-cleared cloud wall");
            TestRunner.Assert(CloudDynamicLightMath.NuclearLightRadius(1500f, 1f, 0f, 1f) >= 45000f, "firestorm light illuminates surrounding cloud deck");
            float nr = 12f, ng = 6f, nb = 2f;
            CloudDynamicLightMath.SoftClampNuclearLight(ref nr, ref ng, ref nb, 2.2f);
            TestRunner.Assert(nr < 2.2f && nr > 1.7f, $"soft-clamped nuclear light stays below white-clip ceiling ({nr:F2})");
            TestRunner.AssertNear(0.5f, ng / nr, 1e-4f, "soft clamp preserves molten hue ratio (G/R)");
            TestRunner.AssertNear(1f / 6f, nb / nr, 1e-4f, "soft clamp preserves molten hue ratio (B/R)");
            float badNr = float.NaN, badNg = 5f, badNb = 1f;
            CloudDynamicLightMath.SoftClampNuclearLight(ref badNr, ref badNg, ref badNb, 2.2f);
            TestRunner.AssertNear(0f, badNr + badNg + badNb, 1e-5f, "NaN nuclear light clamps cleanly to zero");
            TestRunner.Assert(CloudDynamicLightMath.NightBoost(-0.20f) > CloudDynamicLightMath.NightBoost(0.30f),
                "dynamic lights boost cleanly at night");

            // NuclearSkyMath stratospheric dust, low haze, smoky sun disc, and brooding crepuscular shafts.
            TestRunner.Assert(NuclearSkyMath.StratosphericDust(0.6f, 0.9f, 0.7f) > 18f, "nuclear dust pushes stratospheric scatter strongly");
            TestRunner.Assert(NuclearSkyMath.LowHazeBoost(1f, 0.9f, 0.7f) > 4f, "nuclear haze thickens low sky mist");
            float sr = 1f, sg = 0.95f, sb = 0.90f;
            NuclearSkyMath.ModulateSunDisc(0.8f, 0.9f, 0.2f, ref sr, ref sg, ref sb);
            TestRunner.Assert(sr < 0.5f && sr > sg && sg > sb, $"firestorm sun disc dims and reddens ({sr:F3},{sg:F3},{sb:F3})");
            float hr = 1f, hg = 0.9f, hb = 0.8f;
            float shaftFlash = NuclearSkyMath.ModulateSunShafts(0.8f, 0f, 0f, 0f, ref hr, ref hg, ref hb);
            TestRunner.AssertNear(0f, shaftFlash, 1e-5f, "prompt whiteout suppresses sun shafts");
            float shaftFire = NuclearSkyMath.ModulateSunShafts(0f, 0.6f, 0.9f, 0.1f, ref hr, ref hg, ref hb);
            TestRunner.Assert(shaftFire > 0.5f && hr > hg && hg > hb, $"firestorm sun shafts stay brooding crimson-amber ({shaftFire:F2})");
        });

        TestRunner.Run("SlabMath.Weights ramps morphology weights smoothly without a hard step at 0.05", () =>
        {
            float prevV = 0f;
            for (int step = 0; step <= 100; step++)
            {
                float t = step / 100f;
                var row = new SkyLayer { Streaks = 1f - t, Veil = t };
                SlabMath.Weights(row, out float wc, out float wr, out float ws, out float wv);
                TestRunner.AssertNear(1f, wc + wr + ws + wv, 1e-5f, $"weights normalised at t={t:F2}");
                TestRunner.Assert(wv >= prevV - 1e-6f, $"veil weight monotonic at t={t:F2}");
                TestRunner.Assert(wv - prevV < 0.03f, $"no hard step jump at t={t:F2} (delta={wv - prevV:F4})");
                prevV = wv;
            }
            // Below 0.02 stays zero so unused morphologies are skipped; steady-state archetypes above 0.08 are unchanged.
            SlabMath.Weights(new SkyLayer { Streaks = 0.99f, Veil = 0.01f }, out _, out _, out float sLow, out float vLow);
            TestRunner.AssertNear(1f, sLow, 1e-5f, "weight under 0.02 drops cleanly to zero");
            TestRunner.AssertNear(0f, vLow, 1e-5f, "tiny veil weight stays zero");
            SlabMath.Weights(new SkyLayer { Cells = 0.4f, Streaks = 0.6f }, out float cMix, out _, out float sMix, out _);
            TestRunner.AssertNear(0.4f, cMix, 1e-5f, "steady-state archetype cells preserved");
            TestRunner.AssertNear(0.6f, sMix, 1e-5f, "steady-state archetype streaks preserved");
        });

        TestRunner.Run("SkyParams ramps preserve streak aspect and ripple wavelength without mid-ramp cliffs", () =>
        {
            SkyParams ciFib = SkyLibrary.Get(1).Nominal;  // CirrusFibratus: Streaks=1, Aspect=5
            SkyParams csNeb = SkyLibrary.Get(3).Nominal;  // CirrostratusNebulosus: Streaks=0, Veil=1, Aspect=1
            SkyParams.LerpEnds(ciFib, csNeb, out SkyParams eA, out SkyParams eB);
            TestRunner.AssertNear(ciFib.High.Aspect, eB.High.Aspect, 1e-5f, "streakless destination inherits donor streak aspect");
            SkyParams mid = SkyParams.LerpBetween(eA, eB, 0.5f);
            TestRunner.AssertNear(ciFib.High.Aspect, mid.High.Aspect, 1e-5f, "CiFib->CsNeb ramp keeps constant aspect");

            SkyParams ciSpi = SkyLibrary.Get(8).Nominal;  // CirrusSpissatus: Streaks=0.6, Aspect=3
            SkyParams.LerpEnds(ciFib, ciSpi, out SkyParams sA, out SkyParams sB);
            float prevAspect = SkyParams.LerpBetween(sA, sB, 0f).High.Aspect;
            for (int step = 1; step <= 40; step++)
            {
                float aspect = SkyParams.LerpBetween(sA, sB, step / 40f).High.Aspect;
                TestRunner.Assert(Math.Abs(aspect - prevAspect) < 0.1f, $"smooth aspect ramp at step {step} (delta={Math.Abs(aspect - prevAspect):F3})");
                prevAspect = aspect;
            }

            SkyParams acUnd = SkyLibrary.Get(17).Nominal; // AcUndulatus: Ripples=0.8, RippleWavelength=900
            SkyParams asTr = SkyLibrary.Get(22).Nominal;  // AsTranslucidus: Ripples=0
            SkyParams.LerpEnds(acUnd, asTr, out SkyParams rA, out SkyParams rB);
            TestRunner.AssertNear(acUnd.Mid.RippleWavelength, rB.Mid.RippleWavelength, 1e-3f, "rippleless destination inherits donor wavelength");

            // Every shipped archetype's Aspect and AcUndulatus RippleWavelength sit outside the ladder crossfade band (single-tap steady state).
            foreach (float a in new[] { 1.0f, 1.4f, 3.0f, 4.0f, 5.0f, 7.0f })
            {
                Ladder.Split(Ladder.AspectRung(a), out float r0, out float w);
                TestRunner.Assert(w <= 0.02f || w >= 0.98f, $"aspect {a} resolves to a single rung (r0={r0}, w={w:F3})");
            }
            Ladder.Split(Ladder.RippleRung(900f), out float rr0, out float rw);
            TestRunner.Assert(rw <= 0.02f || rw >= 0.98f, $"AcUndulatus wavelength 900m resolves to a single rung (r0={rr0}, w={rw:F3})");
            TestRunner.AssertNear(900f, Ladder.RippleWaveAt(rr0), 1e-3f, "AcUndulatus wavelength rung is exact 900m");
            TestRunner.AssertNear(0f, Ladder.AspectRung(float.NaN), 1e-5f, "NaN aspect clamps safely to rung 0");
            TestRunner.AssertNear(0f, Ladder.RippleRung(float.NaN), 1e-5f, "NaN wavelength clamps safely to rung 0");
        });

        TestRunner.Run("Anchored set-pieces stand at the anchor and apart; unanchored ones stay out past the map", () =>
        {
            var into = new Superstructure[Superstructures.MaxCount];
            SkyParams storm = SkyLibrary.Instance(46, 1u);
            const float half = 40960f, ax = 1000f, az = 2000f;
            Superstructure Find(int n, byte set)
            {
                for (int i = 0; i < n; i++) if (into[i].Set == set) return into[i];
                throw new InvalidOperationException("set " + set + " missing");
            }
            float Gap(Superstructure s, float x, float z) => (float)Math.Sqrt((s.X - x) * (s.X - x) + (s.Z - z) * (s.Z - z));

            int n = Superstructures.Fill(into, 77u, storm, half, half, 90f, Superstructures.SupercellSet, true, ax, az);
            TestRunner.Assert(Gap(Find(n, Superstructures.SupercellSet), ax, az) < 1f, "a lone supercell stands on the anchor");

            n = Superstructures.Fill(into, 77u, storm, half, half, 90f, Superstructures.SupercellSet | Superstructures.StormEyeSet | Superstructures.SquallLineSet | Superstructures.LenticularSet, true, ax, az);
            Superstructure eye = Find(n, Superstructures.StormEyeSet), cell = Find(n, Superstructures.SupercellSet),
                line = Find(n, Superstructures.SquallLineSet), lens = Find(n, Superstructures.LenticularSet);
            TestRunner.Assert(Gap(eye, ax, az) < 1f, "the eye keeps the anchor");
            TestRunner.Assert(Math.Abs(Gap(cell, ax, az) - Superstructures.SetSpacing) < 1f && Math.Abs(Gap(lens, ax, az) - Superstructures.SetSpacing) < 1f &&
                Gap(cell, lens.X, lens.Z) > 1.9f * Superstructures.SetSpacing, "supercell and lenticulars step to either side of it");
            // Heading 90: the wind blows toward +x, so upwind is -x.
            TestRunner.Assert(Math.Abs(line.X - (ax - Superstructures.SetSpacing)) < 1f && Math.Abs(line.Z - az) < 1f, "the squall line stands upwind of them");

            n = Superstructures.Fill(into, 77u, storm, half, half, 90f, Superstructures.SupercellSet);
            TestRunner.Assert(Gap(Find(n, Superstructures.SupercellSet), 0f, 0f) >= half + 30000f - 1f, "without an anchor a forced supercell stays out past the map");
        });

        TestRunner.Run("A storm template raises its structure ahead of the camera; a plain one drops it; the map's own sets stay", () =>
        {
            uint seed = 1;
            while (WeatherClimate.Sets(WeatherClimate.Alpine, seed, WeatherKey.None) == 0) seed++;
            byte mapSets = WeatherClimate.Sets(WeatherClimate.Alpine, seed, WeatherKey.None);
            var basis = new WeatherKey(seed, 0f, false, climate: WeatherClimate.Alpine);
            const byte supercellDay = 43, mediocris = 14, eye = 47;
            TestRunner.Assert(SkyLibrary.Get(supercellDay).Sets == Superstructures.SupercellSet && SkyLibrary.Get(eye).Sets == Superstructures.StormEyeSet &&
                SkyLibrary.Get(mediocris).Sets == 0, "the storm templates carry their structures");

            WeatherKey cell = WeatherScenarios.PinTemplate(supercellDay, basis, true, 1000f, 2000f, 0f, 2f);
            TestRunner.Assert(cell.SkyPin == supercellDay && cell.Sets == (mapSets | Superstructures.SupercellSet), "the supercell joins the map's own sets");
            TestRunner.Assert(cell.HasAnchor && Math.Abs(cell.AnchorX - 1000f) < 1f && Math.Abs(cell.AnchorZ - 2000f - SkyLibrary.Get(supercellDay).Ahead) < 1f,
                "and stands ahead of the camera");

            WeatherKey plain = WeatherScenarios.PinTemplate(mediocris, cell, true, 1000f, 2000f, 0f, 1f);
            TestRunner.Assert(plain.SkyPin == mediocris && plain.Sets == mapSets && !plain.HasAnchor, "a plain sky drops the structure and keeps the map's sets");

            WeatherKey around = WeatherScenarios.PinTemplate(eye, plain, true, 1000f, 2000f, 0f, 1f);
            TestRunner.Assert(around.HasAnchor && Math.Abs(around.AnchorX - 1000f) < 1f && Math.Abs(around.AnchorZ - 2000f) < 1f, "the eye stands around the camera");
            TestRunner.Assert(!WeatherScenarios.PinTemplate(supercellDay, basis, false, 0f, 0f, 0f, 1f).HasAnchor, "without a camera there is no anchor");
            TestRunner.AssertEqual((int)mapSets, (int)WeatherScenarios.Apply(WeatherScenario.ResetAll, around, true, 0f, 0f, 0f, 1f).Sets,
                "AUTO brings the map's own sets back");
        });

        TestRunner.Run("Storms are towering cumulus or reach the tropopause, and only those carry an anvil", () =>
        {
            foreach (byte climate in new[] { WeatherClimate.None, WeatherClimate.Tropical, WeatherClimate.Alpine })
            {
                float air = CloudHeights.Tropopause(climate);
                int cumulus = 0, storms = 0, between = 0;
                var cells = new StormCell[StormLattice.MaxCandidates];
                for (uint seed = 1; seed <= 40; seed++)
                {
                    var field = new WeatherField();
                    field.Build(new WeatherKey(seed, 0f, false, climate: climate).WithSkyPin(43), 0f, 40000f, 40000f);
                    for (int gz = -4; gz <= 4; gz++)
                    for (int gx = -4; gx <= 4; gx++)
                    {
                        int n = StormLattice.ResolveCell(field.Lattice, gx, gz, cells);
                        for (int i = 0; i < n; i++)
                        {
                            float share = (cells[i].Base + cells[i].Depth) / air;
                            if (share > 0.92f) storms++; else if (share < 0.75f) cumulus++; else between++;
                            TestRunner.Assert(share <= 1.001f, "no storm outgrows the tropopause");
                            if (cells[i].Top < 0.75f * air) TestRunner.AssertNear(0f, cells[i].Anvil, 0f, "a tower below the tropopause has no anvil");
                        }
                    }
                }
                TestRunner.Assert(cumulus > 50 && storms > 50 && between < 0.2f * (cumulus + storms), $"climate {climate}: {cumulus} cumulus, {between} between, {storms} storms");
            }
        });

        TestRunner.Run("A pinned supercell keeps full meteorology without inflating CellShape or LowTop for Heroes()", () =>
        {
            // Compare the same quiet sky with and without SupercellSet so cumulus groupShape cannot mask SetStorm leakage.
            var baseKey = new WeatherKey(9u, 0f, false).WithSkyPin(7);
            var key = baseKey.WithSets(Superstructures.SupercellSet).WithAnchor(0f, 0f);
            var baseField = new WeatherField();
            var field = new WeatherField();
            baseField.Build(baseKey, 0f, 40000f, 40000f);
            field.Build(key, 0f, 40000f, 40000f);
            float air = CloudHeights.Tropopause(key.Climate);
            StormCell main = default; bool found = false;
            for (int i = 0; i < field.SetStormCount && !found; i++) { main = field.SetStormAt(i); found = Math.Abs(main.X - 0f) < 1f && main.K == 0; }
            TestRunner.Assert(found, "the main tower stands on the anchor");
            WeatherPoint plain = baseField.Sample(0f, 0f);
            WeatherPoint core = field.Sample(0f, 0f);
            TestRunner.Assert(core.RainRate > 60f && core.CoreDepth > 0.5f && core.LowCover > 0.5f, "set-piece storm keeps rain, core depth and cover");
            TestRunner.AssertNear(plain.CellShape, core.CellShape, 1e-5f, $"SetStorm does not change CellShape (plain={plain.CellShape:F3}, core={core.CellShape:F3})");
            TestRunner.AssertNear(plain.LowTop - plain.CloudBase, core.LowTop - core.CloudBase, 0.5f,
                $"SetStorm does not inflate storm depth/LowTop (plain={plain.LowTop - plain.CloudBase:F1}, core={core.LowTop - core.CloudBase:F1})");
            TestRunner.Assert(core.LowTop < 0.5f * air && main.Top > 0.9f * air && main.Anvil > 0.4f, "supercell metadata still reaches tropopause with anvil while LowTop stays low");

            var nearby = new StormCell[8];
            int nNear = field.NearestStorms(0f, 0f, 15000f, nearby);
            TestRunner.Assert(nNear >= 1, "NearestStorms still reports SetStorms");

            float[] xs = new float[4], zs = new float[4], rings = new float[4], strengths = new float[4];
            TestRunner.Assert(field.FillNearestStormCores(0f, 0f, 15000f, xs, zs, rings, strengths, 4) >= 1, "FillNearestStormCores still reports SetStorms");

            WeatherMath.HeadingToVector(field.PrevailingHeading, out float dx, out float dz);
            float reach = 3.6f * main.Radius;
            TestRunner.Assert(main.AnvilAt(dx * reach, dz * reach, dx, dz) > 0f && main.FootprintAt(reach) == 0f, "the anvil runs past the tower downwind");
            TestRunner.AssertNear(0f, main.AnvilAt(-dx * reach, -dz * reach, dx, dz), 0f, "and not upwind");
        });

        TestRunner.Run("A squall line is a wall of towers of uneven height behind its front", () =>
        {
            var into = new Superstructure[Superstructures.MaxCount];
            var cells = new StormCell[Superstructures.MaxStorms];
            int n = Superstructures.Fill(into, 5u, SkyLibrary.Instance(46, 1u), 40000f, 40000f, 90f, Superstructures.SquallLineSet, true, 0f, 0f);
            int count = 0, line = 0, tall = 0;
            for (int i = 0; i < n; i++) count = Superstructures.Storms(into[i], 5u, i, 1200f, 11800f, new TapeFrame(0f, 0f, 0f, 1f, 0f), cells, count);
            for (int i = 0; i < count; i++)
            {
                if (into[cells[i].Gz].Kind != SuperstructureKind.ShelfLine) continue;
                Superstructure s = into[cells[i].Gz];
                float ahead = (cells[i].X - s.X) * (float)Math.Sin(s.Heading) - (cells[i].Z - s.Z) * (float)Math.Cos(s.Heading);
                TestRunner.Assert(ahead <= -3399f && ahead >= -7001f, "a tower stands behind the front");
                line++;
                if (cells[i].Anvil > 0.5f) tall++;
            }
            TestRunner.Assert(line >= 15 && tall >= 4 && tall <= line - 3, $"{tall} of {line} towers are tall");
        });

        TestRunner.Run("Volumetric CloudShape, SlabMath non-pillar aspect, 16-bit top precision, and genus rows match contract", () =>
        {
            TestRunner.AssertNear(0.88f, SlabMath.LobeStand(0f), 1e-5f, "cumulus yScale widens lobes against pillar look");
            TestRunner.AssertNear(0.70f, SlabMath.LobeStand(1f), 1e-5f, "tower yScale stays sturdy and wider than legacy 0.4");
            TestRunner.Assert(SlabMath.LobeStand(0f) > SlabMath.LobeStand(0.5f) && SlabMath.LobeStand(0.5f) > SlabMath.LobeStand(1f), "yScale blends monotonically");
            TestRunner.AssertNear(1f, SlabMath.LobeWeightA + SlabMath.LobeWeightBroad + SlabMath.LobeWeightB + SlabMath.LobeWeightC, 1e-5f, "broad-mass weights sum to 1");
            TestRunner.AssertNear(0.48f, SlabMath.LobeBroadFreq, 1e-5f, "broad-mass octave frequency matches shader");

            // Non-anvil cumulus keep flat condensation bases and fuller rounded domes instead of narrow cones.
            float humProfMid = CloudShape.Profile(0.50f, CloudShape.LocalDome(0.96f, 0f), 0f);
            float humProfHigh = CloudShape.Profile(0.65f, CloudShape.LocalDome(0.96f, 0f), 0f);
            TestRunner.Assert(humProfMid > 0.65f && humProfHigh > 0.35f, $"rounded cumulus dome (mid={humProfMid:F3}, high={humProfHigh:F3})");
            TestRunner.AssertNear(0f, CloudShape.Profile(0f, 1f, 0f), 1e-6f, "profile vanishes at base");
            TestRunner.AssertNear(0f, CloudShape.Profile(1f, 1f, 0f), 1e-6f, "profile vanishes at top");
            TestRunner.Assert(CloudShape.Mass(0.7f, humProfMid, 0.1f) > CloudShape.Mass(0.7f, humProfMid, 0.5f), "base flare stays fuller near condensation level");

            // Deep storms preserve wide anvil flare while shallow clouds get no anvil.
            TestRunner.AssertNear(0f, CloudShape.LocalAnvil(1500f, 0.9f), 1e-6f, "shallow cumulus ignores genus anvil");
            TestRunner.AssertNear(1f, CloudShape.LocalDome(1.4f, 0f), 1e-6f, "non-anvil cumulus clamps dome to 1");
            TestRunner.Assert(CloudShape.Footprint(0.86f, 0.9f) > 2.5f, "deep storm anvil flares wide");
            TestRunner.AssertNear(0f, CloudShape.BaseGate(900f, 1000f, 60f), 1e-6f, "BaseGate cuts cleanly below base");
            TestRunner.AssertNear(1f, CloudShape.BaseGate(1100f, 1000f, 60f), 1e-6f, "BaseGate reaches full density above base");
            TestRunner.AssertNear(2f, StreetMath.Body(0.5f, 0f, 1f) * 4f, 1e-5f, "zero streets leaves body unchanged");
            TestRunner.Assert(StreetMath.Compress(1f) > 0.7f, "street compression aligns rows");

            // Restored genus rows for volumetric clouds while preserving CloudHeights bands.
            TestRunner.AssertNear(5f, SkyArchetypes.Genus(LowGenus.Cumulonimbus).LobeRung, 1e-5f, "Cumulonimbus LobeRung restored to 5");
            TestRunner.AssertNear(3f, SkyArchetypes.Genus(LowGenus.Congestus).LobeRung, 1e-5f, "Congestus LobeRung restored to 3");
            TestRunner.AssertNear(3500f, SkyArchetypes.Genus(LowGenus.Congestus).PuffDepth, 1e-3f, "Congestus PuffDepth restored for domes");

            // 16-bit top encoding eliminates 62.7 m 8-bit terracing (< 0.25 m step across 16000 m).
            float maxErr = 0f;
            for (float top = 500f; top <= 15900f; top += 37.3f)
            {
                int word = (int)(top / 16000f * 65535f + 0.5f);
                byte hi = (byte)(word >> 8), lo = (byte)(word & 255);
                float decoded = (hi * 256 + lo) / 65535f * 16000f;
                maxErr = Math.Max(maxErr, Math.Abs(decoded - top));
            }
            TestRunner.Assert(maxErr < 0.25f, $"16-bit top quantization error stays < 0.25 m (got {maxErr:F4} m)");
        });

        TestRunner.Run("Beads stay on parked glass and let go during the take-off run", () =>
        {
            TestRunner.Assert(CanopyShaderParams.Shear(8f, 1f) < 0.05f, "a breeze on the ramp leaves them");
            TestRunner.Assert(CanopyShaderParams.Shear(75f, 1f) > 0.8f, "take-off speed clears them");
            TestRunner.Assert(CanopyShaderParams.Shear(30f, 4f) > CanopyShaderParams.Shear(30f, 1f) + 0.2f, "G shakes them loose");
            TestRunner.Assert(CanopyShaderParams.Shear(400f, 9f) <= 1f && CanopyShaderParams.Shear(0f, 0f) == 0f, "within 0 and 1");
        });

        TestRunner.Run("The rain pictures tile and hold what the shader reads", () =>
        {
            const int n = RainTextures.Size;
            byte[] ground = RainTextures.Ground(7), streaks = RainTextures.Streaks(3);
            int step = 0, seam = 0, lit = 0;
            for (int y = 0; y < n; y++)
            {
                for (int x = 1; x < n; x++) step = Math.Max(step, Math.Abs(ground[4 * (y * n + x)] - ground[4 * (y * n + x - 1)]));
                seam = Math.Max(seam, Math.Abs(ground[4 * (y * n)] - ground[4 * (y * n + n - 1)]));
            }
            TestRunner.Assert(seam <= step, $"no seam where the ground tile repeats: {seam} against {step}");
            for (int i = 0; i < streaks.Length; i += 2) if (streaks[i] > 60) { lit++; TestRunner.Assert(streaks[i + 1] < 255, "a streak has a rank"); }
            TestRunner.Assert(lit > n * n / 50 && lit < n * n / 4, $"streaks with air between them: {lit}");
            TestRunner.Assert(RainVisualMath.StreakLength(9f) >= 0.3f && RainVisualMath.StreakLength(250f) <= 2.5f, "streaks one can see, at a hover and at speed");
        });

        TestRunner.Run("The weather console lists storms nearest first and its sky pictures fit their buffers", () =>
        {
            var field = new WeatherField();
            field.Build(new WeatherKey(5u, 0f, false, (byte)WeatherRegimeType.Broken, Superstructures.LocalStormSet | Superstructures.SquallLineSet, offset: 400000f), 600f, 50000f, 40000f);
            var model = new MetOfficeModel { Captured = true };
            model.StormCount = MetOfficeTapeFill.Storms(field, 3000f, -7000f, new StormCell[MetOfficeModel.MaxStorms], model.Storms);
            TestRunner.Assert(model.StormCount > 5, $"a storm day fills the list: {model.StormCount}");
            for (int i = 0; i < model.StormCount; i++)
            {
                MetStorm s = model.Storms[i];
                TestRunner.Assert(i == 0 || s.DistKm >= model.Storms[i - 1].DistKm, "nearest first");
                TestRunner.Assert(s.DistKm <= MetOfficeTapeFill.ReachKm && s.TopMetres > s.BaseMetres, "within reach, top over base");
            }
            MetOfficeTapeFill.Profile(model, field.Tape, field.Frame.S(3000f, -7000f));
            var strip = new AvQuadBuffer(3200);
            SkyPicture.Strip(strip, default, model, 46f, 0f, 1062f, 120f);
            TestRunner.Assert(strip.Count > 300 && !strip.Overflowed, $"the strip along the wind fits: {strip.Count}");
            for (int i = 0; i < SkyLibrary.Count; i++)
            {
                var card = new AvQuadBuffer(900);
                SkyPicture.Card(card, default, SkyLibrary.Get(i), 177f, 88f);
                TestRunner.Assert(!card.Overflowed, SkyLibrary.Get(i).Name + " fits its card");
                for (int k = 0; k < 4 * card.Count; k++) TestRunner.Assert(card.X[k] >= -0.01f && card.X[k] <= 177.01f && card.Y[k] >= -0.01f && card.Y[k] <= 88.01f, SkyLibrary.Get(i).Name + " stays inside its card");
            }
        });

        TestRunner.Run("Local storms put a few cells on an ordinary map and none without their switch", () =>
        {
            int total = 0, empty = 0;
            const int seeds = 60;
            for (uint seed = 1; seed <= seeds; seed++)
            {
                WeatherKey quiet = new WeatherKey(seed, 0f, false).WithSkyPin(7);
                var field = new WeatherField();
                field.Build(quiet, 0f, 50000f, 40000f);
                TestRunner.AssertEqual(0, field.ActiveCellCount(0f, 0f, 50000f), "a fair sky has no storms of its own");
                field.Build(quiet.WithSets(Superstructures.LocalStormSet), 0f, 50000f, 40000f);
                int cells = field.ActiveCellCount(0f, 0f, 50000f);
                total += cells;
                if (cells == 0) empty++;
                if (cells > 0)
                {
                    var nearest = new StormCell[4];
                    if (field.NearestStorms(0f, 0f, 50000f, nearest) > 0)
                    {
                        field.Frame.FromTape(nearest[0].X, nearest[0].Z, out float wx, out float wz);
                        WeatherPoint sp = field.Sample(wx, wz);
                        TestRunner.Assert(sp.CellShape > 0.3f && sp.LowTop > sp.CloudBase + 2000f,
                            $"LocalStormSet outbreak drives CellShape and LowTop (shape={sp.CellShape:F2}, depth={sp.LowTop - sp.CloudBase:F0})");
                    }
                }
            }
            float mean = total / (float)seeds;
            TestRunner.Assert(mean >= 2f && mean <= 6f && empty < seeds / 3, $"mean {mean:F1} active cells, {empty} of {seeds} maps empty");
            TestRunner.AssertEqual(0, WeatherClimate.Sets(WeatherClimate.Arctic, 3u, 1) & Superstructures.LocalStormSet, "never in the arctic");
        });

        TestRunner.EndSuite();
    }
}
