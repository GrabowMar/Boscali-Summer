using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Tests.Suites;

internal static class SunOcclusionTests
{
    private static float ReversedRawDepth(float distance, float near, float far) =>
        (near * (far - distance)) / (distance * (far - near));

    private static float StandardRawDepth(float distance, float near, float far) =>
        1f - ReversedRawDepth(distance, near, far);

    public static void Run()
    {
        TestRunner.BeginSuite("Sun Glare Occlusion Math (Depth Probe & Combination)");

        TestRunner.Run("Linear01Depth decodes reversed-Z and standard-Z accurately across world and cockpit ranges", () =>
        {
            // World camera: near=0.2m, far=100000m
            TestRunner.AssertNear(1f, SunDiscMath.Linear01Depth(0f, 0.2f, 100000f, reversedZ: true), 1e-5f, "reversed-Z clear sky is 1");
            TestRunner.AssertNear(0.2f / 100000f, SunDiscMath.Linear01Depth(1f, 0.2f, 100000f, reversedZ: true), 1e-6f, "reversed-Z near plane");
            float roofRaw = ReversedRawDepth(1.2f, 0.2f, 100000f);
            TestRunner.Assert(SunDiscMath.Linear01Depth(roofRaw, 0.2f, 100000f, reversedZ: true) < SunDiscMath.SkyDepthThreshold,
                "layer-0 cockpit overhead roof at 1.2m blocks sky");
            float wingRaw = ReversedRawDepth(120f, 0.2f, 100000f);
            TestRunner.Assert(SunDiscMath.Linear01Depth(wingRaw, 0.2f, 100000f, reversedZ: true) < SunDiscMath.SkyDepthThreshold,
                "Groza wingtip at 120m blocks sky");
            float ridgeRaw = ReversedRawDepth(35000f, 0.2f, 100000f);
            TestRunner.AssertNear(0.35f, SunDiscMath.Linear01Depth(ridgeRaw, 0.2f, 100000f, reversedZ: true), 1e-3f,
                "distant mountain ridge at 35km decodes to 0.35");

            // Cockpit overlay camera: near=0.05m, far=10m
            TestRunner.AssertNear(1f, SunDiscMath.Linear01Depth(0f, 0.05f, 10f, reversedZ: true), 1e-5f, "cockpit cleared depth is open sky");
            float panelRaw = ReversedRawDepth(0.8f, 0.05f, 10f);
            TestRunner.AssertNear(0.08f, SunDiscMath.Linear01Depth(panelRaw, 0.05f, 10f, reversedZ: true), 1e-3f,
                "cockpit overhead switch panel at 0.8m decodes to 0.08");

            // Standard-Z (OpenGL)
            TestRunner.AssertNear(1f, SunDiscMath.Linear01Depth(1f, 0.2f, 100000f, reversedZ: false), 1e-5f, "standard-Z clear sky is 1");
            float stdRoof = StandardRawDepth(1.2f, 0.2f, 100000f);
            TestRunner.Assert(SunDiscMath.Linear01Depth(stdRoof, 0.2f, 100000f, reversedZ: false) < SunDiscMath.SkyDepthThreshold,
                "standard-Z cockpit roof blocks sky");

            // Guard invalid / non-finite parameters
            TestRunner.AssertNear(1f, SunDiscMath.Linear01Depth(float.NaN, 0.2f, 100000f, true), 1e-5f, "NaN depth fails open");
            TestRunner.AssertNear(1f, SunDiscMath.Linear01Depth(0.5f, 0f, 100f, true), 1e-5f, "zero near fails open");
            TestRunner.AssertNear(1f, SunDiscMath.Linear01Depth(0.5f, 10f, 5f, true), 1e-5f, "inverted near/far fails open");
        });

        TestRunner.Run("OpenFraction measures full, blocked, and partial sun disc occlusion", () =>
        {
            var clear = new float[16];
            TestRunner.AssertNear(1f, SunDiscMath.OpenFraction(clear, 16, 0.2f, 100000f, reversedZ: true), 1e-5f, "all sky -> 1");

            float solid = ReversedRawDepth(1.5f, 0.2f, 100000f);
            var occluded = new float[16];
            for (int i = 0; i < 16; i++) occluded[i] = solid;
            TestRunner.AssertNear(0f, SunDiscMath.OpenFraction(occluded, 16, 0.2f, 100000f, reversedZ: true), 1e-5f, "all solid -> 0");

            var halfBow = new float[16];
            for (int i = 0; i < 6; i++) halfBow[i] = solid;
            TestRunner.AssertNear(10f / 16f, SunDiscMath.OpenFraction(halfBow, 16, 0.2f, 100000f, reversedZ: true), 1e-5f, "partial bow -> 10/16");

            TestRunner.AssertNear(1f, SunDiscMath.OpenFraction(null, 0, 0.2f, 100000f, reversedZ: true), 1e-5f, "null buffer -> 1");
        });

        TestRunner.Run("PatchScaleBias maps bottom-left, top-left, scaled RTHandles, and edge clamping", () =>
        {
            SunDiscMath.PatchScaleBias(0.5f, 0.8f, 0.01f, 0.01f, 1f, 1f, topLeftOrigin: false,
                out float sx, out float sy, out float bx, out float by);
            TestRunner.AssertNear(0.02f, sx, 1e-5f, "bottom-left sx");
            TestRunner.AssertNear(0.02f, sy, 1e-5f, "bottom-left sy");
            TestRunner.AssertNear(0.49f, bx, 1e-5f, "bottom-left bx");
            TestRunner.AssertNear(0.79f, by, 1e-5f, "bottom-left by");

            SunDiscMath.PatchScaleBias(0.5f, 0.8f, 0.01f, 0.01f, 0.8f, 0.75f, topLeftOrigin: true,
                out sx, out sy, out bx, out by);
            TestRunner.AssertNear(0.02f * 0.8f, sx, 1e-5f, "top-left scaled sx");
            TestRunner.AssertNear(0.02f * 0.75f, sy, 1e-5f, "top-left scaled sy");
            TestRunner.AssertNear(0.49f * 0.8f, bx, 1e-5f, "top-left scaled bx");
            TestRunner.AssertNear(0.19f * 0.75f, by, 1e-5f, "top-left scaled by mirrors v=0.8 to 0.2");

            // Off-screen sun above top edge clamps to top strip [0.98, 1.0]
            SunDiscMath.PatchScaleBias(0.5f, 1.15f, 0.01f, 0.01f, 1f, 1f, topLeftOrigin: false,
                out sx, out sy, out bx, out by);
            TestRunner.AssertNear(0.98f, by, 1e-5f, "off-screen top clamps inside [0,1]");
            TestRunner.AssertNear(1.00f, by + sy, 1e-5f, "off-screen top upper bound is 1");
        });

        TestRunner.Run("CombineOcclusion handles world, cockpit, partial bows, off-screen, and fallback cases", () =>
        {
            // Terrain always blocks even if depth is open
            TestRunner.AssertNear(0f, SunDiscMath.CombineOcclusion(
                terrainBlocked: true, bodyBlocked: false, onScreen: true,
                worldFresh: true, worldOpen: 1f, cockpitExpected: true, cockpitFresh: true, cockpitOpen: 1f),
                1e-5f, "terrain blocks");

            // KY-44 Groza roof (layer 0 world depth = 0, colliderless so bodyBlocked = false)
            TestRunner.AssertNear(0f, SunDiscMath.CombineOcclusion(
                terrainBlocked: false, bodyBlocked: false, onScreen: true,
                worldFresh: true, worldOpen: 0f, cockpitExpected: true, cockpitFresh: true, cockpitOpen: 1f),
                1e-5f, "colliderless world-layer cockpit roof blocks glare");

            // Vanilla cockpit interior roof/dashboard (layer 3 cockpit depth = 0, world depth = 1, bodyBlocked = false)
            TestRunner.AssertNear(0f, SunDiscMath.CombineOcclusion(
                terrainBlocked: false, bodyBlocked: false, onScreen: true,
                worldFresh: true, worldOpen: 1f, cockpitExpected: true, cockpitFresh: true, cockpitOpen: 0f),
                1e-5f, "cockpit-camera opaque geometry blocks glare");

            // Clear canopy glass on screen (both depth buffers open = 1, even if coarse convex hull tripped bodyBlocked)
            TestRunner.AssertNear(1f, SunDiscMath.CombineOcclusion(
                terrainBlocked: false, bodyBlocked: true, onScreen: true,
                worldFresh: true, worldOpen: 1f, cockpitExpected: true, cockpitFresh: true, cockpitOpen: 1f),
                1e-5f, "clear glass stays visible when both depth probes are fresh and open");

            // Partial canopy bow occlusion preserves smooth fraction
            TestRunner.AssertNear(0.375f, SunDiscMath.CombineOcclusion(
                terrainBlocked: false, bodyBlocked: false, onScreen: true,
                worldFresh: true, worldOpen: 1f, cockpitExpected: true, cockpitFresh: true, cockpitOpen: 0.375f),
                1e-5f, "partial cockpit bow returns exact fraction");

            // External view (cockpit not expected) ignores stale cockpitOpen=0
            TestRunner.AssertNear(1f, SunDiscMath.CombineOcclusion(
                terrainBlocked: false, bodyBlocked: false, onScreen: true,
                worldFresh: true, worldOpen: 1f, cockpitExpected: false, cockpitFresh: true, cockpitOpen: 0f),
                1e-5f, "external view ignores cockpit slot");

            // Off-screen sun blocked by wing physics collider even when viewport edge is open sky
            TestRunner.AssertNear(0f, SunDiscMath.CombineOcclusion(
                terrainBlocked: false, bodyBlocked: true, onScreen: false,
                worldFresh: true, worldOpen: 1f, cockpitExpected: false, cockpitFresh: false, cockpitOpen: 1f),
                1e-5f, "off-screen physics collider blocks glare");

            // Pre-readback startup fallback respects bodyBlocked
            TestRunner.AssertNear(0f, SunDiscMath.CombineOcclusion(
                terrainBlocked: false, bodyBlocked: true, onScreen: true,
                worldFresh: false, worldOpen: 1f, cockpitExpected: false, cockpitFresh: false, cockpitOpen: 1f),
                1e-5f, "fallback before GPU readback uses bodyBlocked");
            TestRunner.AssertNear(1f, SunDiscMath.CombineOcclusion(
                terrainBlocked: false, bodyBlocked: false, onScreen: true,
                worldFresh: false, worldOpen: 1f, cockpitExpected: false, cockpitFresh: false, cockpitOpen: 1f),
                1e-5f, "fallback unoccluded when neither blocked");
        });

        TestRunner.EndSuite();
    }
}
