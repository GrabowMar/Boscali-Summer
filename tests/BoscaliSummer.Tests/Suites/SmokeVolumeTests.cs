using System;
using BoscaliSummer.Core.Effects.Fx;

namespace BoscaliSummer.Tests.Suites;

internal static class SmokeVolumeTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("35. Unified Pseudo-Volume Smoke Rules");

        TestRunner.Run("Classifies all 10 vanilla smoke materials and strips copy suffixes", () =>
        {
            TestRunner.AssertEqual(10, SmokeVolumeRules.SmokeMaterialNames.Length, "smoke material count");
            foreach (string name in SmokeVolumeRules.SmokeMaterialNames)
            {
                TestRunner.Assert(SmokeVolumeRules.IsSmokeMaterial(name), $"exact name {name}");
                TestRunner.Assert(SmokeVolumeRules.IsSmokeMaterial(name + " (Instance)"), $"instance clone {name}");
                TestRunner.Assert(SmokeVolumeRules.IsSmokeMaterial(name + " (Instance) (Instance)"), $"double instance clone {name}");
                TestRunner.AssertEqual(name, SmokeVolumeRules.NormalizeMaterialName(" " + name + " (Instance) "), "normalize");
                TestRunner.Assert(SmokeVolumeRules.IsSmokeMaterial(name + " (behind cloud deck)"), $"cloud-deck copy {name}");
            }

            TestRunner.Assert(!SmokeVolumeRules.IsSmokeMaterial(null), "null rejected");
            TestRunner.Assert(!SmokeVolumeRules.IsSmokeMaterial(""), "empty rejected");
            TestRunner.Assert(!SmokeVolumeRules.IsSmokeMaterial("BoscaliSummer.SmokePuff"), "mod smoke puff rejected");
            TestRunner.Assert(!SmokeVolumeRules.IsSmokeMaterial("smoke_midground_extra"), "near-miss rejected");
            TestRunner.Assert(!SmokeVolumeRules.IsSmokeMaterial("SMOKERIBBON"), "wrong case rejected");
            TestRunner.Assert(!SmokeVolumeRules.IsSmokeMaterial("smoke_background_nuclear_lit"), "nuclear restore copy stays vanilla");
            TestRunner.Assert(!SmokeVolumeRules.IsSmokeMaterial("(smoke_midground)"), "bare parentheses rejected");
            TestRunner.AssertEqual("steam", SmokeVolumeRules.NormalizeMaterialName("steam (Instance) (behind cloud deck)"), "stacked suffixes");
        });

        TestRunner.Run("Profiles stay in valid shader bounds and preserve visual ordering", () =>
        {
            foreach (string name in SmokeVolumeRules.SmokeMaterialNames)
            {
                SmokeMaterialProfile p = SmokeVolumeRules.ProfileFor(name);
                TestRunner.Assert(p.Density > 0f && p.Density <= 4f, $"{name} density");
                TestRunner.Assert(p.Brightness > 0f && p.Brightness <= 2.5f, $"{name} brightness");
                TestRunner.Assert(p.Erosion >= 0f && p.Erosion <= 0.95f, $"{name} erosion");
                TestRunner.Assert(p.Scatter >= 0f && p.Scatter <= 1f, $"{name} scatter");
                TestRunner.Assert(p.Softness >= 0.05f && p.Softness <= 8f, $"{name} softness");
                TestRunner.Assert(p.Shadow >= 0f && p.Shadow <= 1f, $"{name} shadow");
                TestRunner.Assert(p.Wrap >= 0f && p.Wrap <= 1f, $"{name} wrap");
                TestRunner.Assert(p.AmbientScale > 0f && p.AmbientScale <= 3f, $"{name} ambient");
                TestRunner.Assert(p.Glow >= 0f && p.Glow <= 2f, $"{name} glow");
                TestRunner.Assert(p.NearFadeEnd > SmokeVolumeRules.NearFadeStartMeters, $"{name} near fade");
                TestRunner.Assert(p.FarFade >= 1000f, $"{name} far fade");
            }

            SmokeMaterialProfile turb = SmokeVolumeRules.ProfileFor("smoke_midground_turbulent");
            SmokeMaterialProfile turbLight = SmokeVolumeRules.ProfileFor("smoke_midground_turbulent_light");
            SmokeMaterialProfile ribbon = SmokeVolumeRules.ProfileFor("smokeRibbon");
            SmokeMaterialProfile ribbonScatter = SmokeVolumeRules.ProfileFor("smokeRibbonScatter");
            SmokeMaterialProfile missile = SmokeVolumeRules.ProfileFor("smoke_missile");
            SmokeMaterialProfile bg = SmokeVolumeRules.ProfileFor("smoke_background");
            SmokeMaterialProfile fg = SmokeVolumeRules.ProfileFor("smoke_foreground");

            TestRunner.Assert(turb.Brightness < turbLight.Brightness, "turbulent darker than turbulent_light");
            TestRunner.Assert(ribbon.Brightness > turbLight.Brightness, "ribbon bright");
            TestRunner.Assert(ribbonScatter.Scatter > ribbon.Scatter, "ribbon scatter stronger");
            SmokeMaterialProfile steam = SmokeVolumeRules.ProfileFor("steam");
            TestRunner.Assert(bg.Softness > fg.Softness, "background softer depth fade than foreground");
            TestRunner.Assert(turb.Shadow > turbLight.Shadow, "dark turbulent smoke self-shadows more than the light one");
            TestRunner.Assert(ribbon.Shadow < bg.Shadow && missile.Shadow < bg.Shadow, "thin trails self-shadow less than thick columns");
            TestRunner.Assert(steam.Glow > 0f && steam.Shadow < ribbon.Shadow, "steam is self-lit and barely self-shadowed");
            TestRunner.Assert(SmokeVolumeRules.ProfileFor("not a smoke").Shadow == SmokeVolumeRules.ProfileFor("smoke_midground").Shadow,
                "unknown names fall back to midground, the mod's own smoke look");
        });

        TestRunner.Run("Quality density floor prevents transparent explosions on Low quality", () =>
        {
            float dLow = SmokeVolumeRules.QualityDensity(0.5f);
            float dMed = SmokeVolumeRules.QualityDensity(0.75f);
            float dHigh = SmokeVolumeRules.QualityDensity(1.0f);
            TestRunner.AssertNear(0.80f, dLow, 0.001f, "low density floor");
            TestRunner.Assert(dLow < dMed && dMed < dHigh, "density monotonic");
            TestRunner.AssertNear(1.0f, dHigh, 0.001f, "high density full");
            TestRunner.AssertNear(0.80f, SmokeVolumeRules.QualityDensity(-1f), 0.001f, "underflow clamped");
            TestRunner.AssertNear(1.0f, SmokeVolumeRules.QualityDensity(float.NaN), 0.001f, "NaN safe");

            TestRunner.Assert(SmokeVolumeRules.QualityFarFadeScale(0.5f) < SmokeVolumeRules.QualityFarFadeScale(1.0f), "far fade LOD scales");
            TestRunner.Assert(SmokeVolumeRules.QualityErosionScale(0.5f) < SmokeVolumeRules.QualityErosionScale(1.0f), "erosion scales");
            TestRunner.Assert(SmokeVolumeRules.QualityBlastPushScale(0.5f) < SmokeVolumeRules.QualityBlastPushScale(1.0f), "blast push scales");
        });

        TestRunner.Run("Impulse radius expands monotonically while heat decays to zero over lifetime", () =>
        {
            float rPrev = SmokeVolumeRules.ImpulseRadius(0f, 40f);
            float hPrev = SmokeVolumeRules.ImpulseHeat(0f);
            TestRunner.AssertNear(1.0f, hPrev, 0.001f, "initial heat");
            TestRunner.Assert(rPrev > 0f && rPrev < 40f, "initial radius compact");

            for (int step = 1; step <= 11; step++)
            {
                float age = SmokeVolumeRules.ImpulseLifetimeSeconds * (step / 11f);
                float r = SmokeVolumeRules.ImpulseRadius(age, 40f);
                float h = SmokeVolumeRules.ImpulseHeat(age);
                TestRunner.Assert(r >= rPrev, $"radius monotonic at {age}");
                TestRunner.Assert(h <= hPrev, $"heat monotonic at {age}");
                TestRunner.AssertFinite(r, "radius finite");
                TestRunner.AssertFinite(h, "heat finite");
                rPrev = r;
                hPrev = h;
            }

            TestRunner.AssertNear(0f, SmokeVolumeRules.ImpulseHeat(SmokeVolumeRules.ImpulseLifetimeSeconds), 0.001f, "expired heat");
            TestRunner.AssertNear(0f, SmokeVolumeRules.ImpulseHeat(10f), 0.001f, "post-lifetime heat");
            TestRunner.AssertNear(0f, SmokeVolumeRules.ImpulseRadius(1f, 0f), 0.001f, "zero base radius");
            TestRunner.AssertNear(0f, SmokeVolumeRules.ImpulseHeat(float.NaN), 0.001f, "NaN heat safe");
        });

        TestRunner.Run("Blast yield maps to bounded positive pulse radius", () =>
        {
            TestRunner.AssertNear(0f, SmokeVolumeRules.BlastPulseRadius(0f), 0.001f, "zero yield");
            TestRunner.AssertNear(0f, SmokeVolumeRules.BlastPulseRadius(-5f), 0.001f, "negative yield");
            TestRunner.AssertNear(0f, SmokeVolumeRules.BlastPulseRadius(float.NaN), 0.001f, "NaN yield");

            float small = SmokeVolumeRules.BlastPulseRadius(SmokeVolumeRules.VehicleBlastYield);
            float medium = SmokeVolumeRules.BlastPulseRadius(250f);
            float huge = SmokeVolumeRules.BlastPulseRadius(1_000_000f);
            TestRunner.Assert(small >= 20f && small < medium, "small < medium");
            TestRunner.Assert(medium < huge, "medium < huge");
            TestRunner.AssertNear(220f, huge, 0.001f, "huge capped");
        });

        TestRunner.EndSuite();
    }
}
