using System;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class WorldEnvDomainTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("World environment visuals domain");

        TestRunner.Run("sea skim and hover downwash seamlessly cover 0..200 m/s over water", () =>
        {
            float skimLow = WaterSplashMath.SeaSkimIntensity(4.6f, 180f, 9f);
            TestRunner.Assert(skimLow > 0.85f && skimLow <= 1f, "4.6 m high-speed sea skim should produce strong spray, got " + skimLow);
            TestRunner.Assert(WaterSplashMath.SeaSkimIntensity(60f, 180f, 9f) == 0f, "high altitude stays dry");
            TestRunner.Assert(WaterSplashMath.SeaSkimIntensity(4.6f, 5f, 9f) == 0f, "stationary craft has no aerodynamic skim spray");

            float hover0 = WaterSplashMath.HoverDownwashIntensity(6f, 0f, 9f, poweredAirborne: true);
            float hover25 = WaterSplashMath.HoverDownwashIntensity(6f, 25f, 9f, poweredAirborne: true);
            float hover70 = WaterSplashMath.HoverDownwashIntensity(6f, 70f, 9f, poweredAirborne: true);
            TestRunner.Assert(hover0 > 0.80f, "hovering rotor/VTOL over water generates strong spray, got " + hover0);
            TestRunner.Assert(hover25 > 0.50f && hover25 < hover0, "hover wash tapers smoothly with airspeed");
            TestRunner.Assert(hover70 == 0f, "high-speed flight hands off completely to sea skim");
            TestRunner.Assert(WaterSplashMath.HoverDownwashIntensity(6f, 0f, 9f, poweredAirborne: false) == 0f, "unpowered hull does not emit downwash");
        });

        TestRunner.Run("canopy splash drive activates on sea skim, hover wash, and water impacts even in clear weather", () =>
        {
            float skimCanopy = WaterSplashMath.CanopySplashDrive(4.6f, 180f, 9f, true, overWater: true, impactBurst01: 0f);
            TestRunner.Assert(skimCanopy > 0.55f, "4.6 m sea skim should visibly wet canopy, got " + skimCanopy);
            float overLand = WaterSplashMath.CanopySplashDrive(4.6f, 180f, 9f, true, overWater: false, impactBurst01: 0f);
            TestRunner.Assert(overLand == 0f, "low pass over land does not trigger water splash");
            float hoverCanopy = WaterSplashMath.CanopySplashDrive(8f, 2f, 10f, true, overWater: true, impactBurst01: 0f);
            TestRunner.Assert(hoverCanopy > 0.45f, "hovering over lake/sea sprays canopy, got " + hoverCanopy);
            float impactNear = WaterSplashMath.ImpactSplashImpulse(45f, 500f, 18f);
            float impactFar = WaterSplashMath.ImpactSplashImpulse(800f, 500f, 18f);
            float impactHigh = WaterSplashMath.ImpactSplashImpulse(45f, 500f, 500f);
            TestRunner.Assert(impactNear > 0.5f && impactFar == 0f && impactHigh == 0f,
                $"impact splash impulse radial/height gating failed: near={impactNear}, far={impactFar}, high={impactHigh}");
            float singleStep = WaterSplashMath.DecaySplashPulse(1f, 1f);
            TestRunner.Assert(singleStep > 0.65f && singleStep < 0.76f, "single frame hitch clamps dt to 0.25s, got " + singleStep);
            float afterOneSecond = 1f;
            for (int step = 0; step < 4; step++) afterOneSecond = WaterSplashMath.DecaySplashPulse(afterOneSecond, 0.25f);
            TestRunner.Assert(afterOneSecond > 0.20f && afterOneSecond < 0.32f, "impact splash pulse decays smoothly over 1s, got " + afterOneSecond);
        });

        TestRunner.Run("open-water check accounts for fuselage spawnOffset.y over ocean, lakes, carrier decks, and runways", () =>
        {
            // Exact Revoker case from Phase 3A live flight: 6.8 m ASL, 2.6 m spawnOffset.y, 4.2 m belly radarAlt.
            bool revokerOcean = WaterSplashMath.IsOverOpenWater(6.8f, 2.6f, 4.2f, 42f, out float revBelly);
            TestRunner.Assert(revokerOcean && Math.Abs(revBelly - 4.2f) < 1e-4f,
                $"Revoker skimming ocean at 6.8m ASL / 4.2m radarAlt must register over water (got {revokerOcean}, belly={revBelly})");
            float revSplash = WaterSplashMath.CanopySplashDrive(revBelly, 252f, 9f, true, revokerOcean, 0f);
            TestRunner.Assert(revSplash >= 0.70f, $"Revoker 4.2m sea skim must produce unmistakable canopy splash, got {revSplash}");

            // Heavy bomber with 5.5 m belly offset skimming at 9.5 m ASL.
            bool bomberOcean = WaterSplashMath.IsOverOpenWater(9.5f, 5.5f, 4.0f, 42f, out float bomberBelly);
            TestRunner.Assert(bomberOcean && Math.Abs(bomberBelly - 4.0f) < 1e-4f, "heavy bomber belly offset recognized over water");

            // Helicopter hovering 6 m above an inland WaterBlock lake (7.8 m CoM above lake, 1.8 m gear offset).
            bool heliLake = WaterSplashMath.IsOverOpenWater(7.8f, 1.8f, 6.0f, 42f, out float heliBelly);
            TestRunner.Assert(heliLake && Math.Abs(heliBelly - 6.0f) < 1e-4f, "hovering helicopter over inland lake recognized");

            // Carrier deck (18 m deck, radarAlt = 0 m) and coastal runway (5 m ASL, radarAlt = 0 m) must NOT trigger!
            TestRunner.Assert(!WaterSplashMath.IsOverOpenWater(20.6f, 2.6f, 0.0f, 42f, out _), "carrier deck rejected");
            TestRunner.Assert(!WaterSplashMath.IsOverOpenWater(7.6f, 2.6f, 0.0f, 42f, out _), "coastal runway rejected");
        });

        TestRunner.Run("canopy tier budgets and high-G apparent gravity behave monotonically", () =>
        {
            TestRunner.Assert(WaterSplashMath.CanopySubstepCap(0) == 0 && WaterSplashMath.CanopySubstepCap(1) == 1 &&
                WaterSplashMath.CanopySubstepCap(2) == 2 && WaterSplashMath.CanopySubstepCap(3) == 3,
                "canopy substep caps scale cleanly across tiers");
            TestRunner.Assert(!WaterSplashMath.UseSceneRefraction(1, true) && WaterSplashMath.UseSceneRefraction(2, true) &&
                !WaterSplashMath.UseSceneRefraction(4, false),
                "scene refraction RT gated at Balanced+ and requires pipeline opaque texture");
            WaterSplashMath.ApparentGravity(0f, 30f, 0f, highGEnabled: false, out float lx, out float ly, out float lz);
            TestRunner.Assert(lx == 0f && Math.Abs(ly + 1f) < 1e-5f && lz == 0f, "non-High tier uses standard downward gravity");
            WaterSplashMath.ApparentGravity(0f, 30f, 0f, highGEnabled: true, out _, out float hy, out _);
            TestRunner.Assert(hy < -2.5f && hy >= -3.21f, "pulling upward acceleration increases apparent downward G on drops, got " + hy);
        });

        TestRunner.Run("tree wind sway scales monotonically with wind speed and tier with continuous phase", () =>
        {
            TreeWindParams off = TreeWindMath.Evaluate(12f, 4f, 5f, 0.5f, treeSwayTier: 0, prevPhase: 1f, dt: 0.016f);
            TestRunner.Assert(off.SwayAmpM == 0f && off.GustAmp01 == 0f && off.BacklitSss01 == 0f, "tier 0 disables tree sway");

            TreeWindParams calm = TreeWindMath.Evaluate(0f, 0f, 0f, 0f, treeSwayTier: 2, prevPhase: 0f, dt: 0.1f);
            TreeWindParams gale = TreeWindMath.Evaluate(20f, 0f, 10f, 0.8f, treeSwayTier: 2, prevPhase: 0f, dt: 0.1f);
            TestRunner.Assert(calm.SwayAmpM > 0.15f && gale.SwayAmpM > calm.SwayAmpM * 3f,
                $"wind amplitude grows from calm ({calm.SwayAmpM}) to gale ({gale.SwayAmpM})");
            TestRunner.Assert(calm.ShadowSway == 0f && calm.BacklitSss01 > 0.5f, "Balanced enables backlit leaves without shadow sway");

            TreeWindParams high = TreeWindMath.Evaluate(10f, 0f, 2f, 0.2f, treeSwayTier: 3, prevPhase: calm.PhaseTime, dt: 0.1f);
            TestRunner.Assert(high.ShadowSway == 1f && high.PhaseTime > calm.PhaseTime, "High enables shadow sway and advances phase smoothly");

            bool lowGust = TreeWindMath.AircraftGust(12f, 5f, 10f, out float rHover, out float bHover, out float tHover);
            bool highAlt = TreeWindMath.AircraftGust(120f, 200f, 10f, out _, out _, out _);
            TestRunner.Assert(lowGust && rHover >= 26f && bHover > 1.5f && tHover > 0.3f && !highAlt,
                "low aircraft generates bounded radial canopy gust while high aircraft does not");
        });

        TestRunner.Run("tier-scaled TreeLodBands respects meshPixels, farFactor, and farKept", () =>
        {
            TreeLodBands perf = TreeLodBands.For(1080f, 50f, 34.3f, 4000f, 1f, 2000f, 68f, 1.6f, 0.25f);
            TreeLodBands ultra = TreeLodBands.For(1080f, 50f, 34.3f, 4000f, 1f, 2000f, 42f, 3.2f, 0.40f);
            TestRunner.Assert(perf.Near < ultra.Near && perf.Far < ultra.Far && perf.FarKept < ultra.FarKept,
                $"Performance bands ({perf.Near}/{perf.Far}/{perf.FarKept}) must be tighter than Ultra ({ultra.Near}/{ultra.Far}/{ultra.FarKept})");
        });

        TestRunner.Run("in-cloud canopy condensation builds on penetration and clears smoothly in sunlit breakout", () =>
        {
            float c = 0f;
            for (int i = 0; i < 12; i++)
                c = WaterSplashMath.AdvanceCloudCondensation(c, cloudDensity01: 0.75f, speedMps: 180f, sunlight01: 0.1f, dt: 0.25f);
            TestRunner.Assert(c > 0.75f && c <= 1f, "3 s inside dense cloud at 180 m/s should coat canopy mist, got " + c);

            float afterBreakoutSun = c;
            float afterBreakoutDark = c;
            for (int i = 0; i < 16; i++)
            {
                afterBreakoutSun = WaterSplashMath.AdvanceCloudCondensation(afterBreakoutSun, cloudDensity01: 0f, speedMps: 180f, sunlight01: 1f, dt: 0.25f);
                afterBreakoutDark = WaterSplashMath.AdvanceCloudCondensation(afterBreakoutDark, cloudDensity01: 0f, speedMps: 180f, sunlight01: 0f, dt: 0.25f);
            }
            TestRunner.Assert(afterBreakoutSun < c * 0.25f && afterBreakoutSun < afterBreakoutDark,
                $"sunlit breakout clears faster than shaded air (sun={afterBreakoutSun}, dark={afterBreakoutDark})");
            TestRunner.Assert(WaterSplashMath.AdvanceCloudCondensation(0f, 0.02f, 200f, 1f, 0.25f) == 0f,
                "clear air below cloud threshold stays completely dry");
        });

        TestRunner.Run("canopy perimeter frost, in-cloud wisps, and flash glint gate cleanly across tiers and safety", () =>
        {
            float warm = WaterSplashMath.CloudPerimeterFrostTarget(12f, 0.8f, 1500f, 0.8f);
            float coldCloud = WaterSplashMath.CloudPerimeterFrostTarget(-10f, 0.8f, 3500f, 0.4f);
            float highAlt = WaterSplashMath.CloudPerimeterFrostTarget(-35f, 0f, 9500f, 0f);
            TestRunner.Assert(warm == 0f && coldCloud > 0.35f && coldCloud <= 0.65f && highAlt > 0.25f && highAlt <= 0.65f,
                $"perimeter frost bounds failed: warm={warm}, coldCloud={coldCloud}, highAlt={highAlt}");

            TestRunner.Assert(WaterSplashMath.CloudWispDrive(0.7f, 200f, canopyTier: 1) == 0f, "Low tier disables cloud wisps");
            TestRunner.Assert(WaterSplashMath.CloudWispDrive(0.05f, 200f, canopyTier: 3) == 0f, "clear air disables cloud wisps");
            TestRunner.Assert(WaterSplashMath.CloudWispDrive(0.7f, 10f, canopyTier: 3) == 0f, "hovering does not emit high-speed wisps");
            float fastCloud = WaterSplashMath.CloudWispDrive(0.65f, 210f, canopyTier: 2);
            TestRunner.Assert(fastCloud > 0.90f && fastCloud <= 1f, "Balanced+ fast flight in cloud activates wisps, got " + fastCloud);

            TestRunner.Assert(WaterSplashMath.CanopyFlashGlint(0.8f, reducedFlashes: true) == 0f, "ReducedFlashes suppresses canopy lightning glint");
            TestRunner.Assert(Math.Abs(WaterSplashMath.CanopyFlashGlint(0.8f, reducedFlashes: false) - 0.8f) < 1e-5f, "normal mode passes lightning glint");
        });
    }
}
