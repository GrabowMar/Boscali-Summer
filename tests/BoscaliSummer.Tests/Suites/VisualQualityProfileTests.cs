using System;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Cockpit.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class VisualQualityProfileTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("108. VisualQualityProfile, FrameBudgetPolicy & Tiered ClientTuningMath");

        TestRunner.Run("VisualProfile.For spans all 6x5 (VisualTier, OptimizationTier) combinations cleanly", () =>
        {
            for (int v = 0; v < VisualProfile.VisualTierCount; v++)
            {
                for (int o = 0; o < VisualProfile.OptimizationTierCount; o++)
                {
                    VisualProfile p = VisualProfile.For((VisualTier)v, (OptimizationTier)o, reducedFlashes: false);
                    TestRunner.AssertEqual((VisualTier)v, p.Visual, $"visual tier ({v},{o})");
                    TestRunner.AssertEqual((OptimizationTier)o, p.Optimization, $"opt tier ({v},{o})");
                    TestRunner.Assert(!p.ReducedFlashes, $"reduced flashes false ({v},{o})");
                    TestRunner.Assert(p.ParticleScale >= 0.35f && p.ParticleScale <= 1.25f, $"particle scale bounds ({v},{o})");
                    TestRunner.Assert(p.RenderTargetScale >= 0.5f && p.RenderTargetScale <= 1.0f, $"RT scale bounds ({v},{o})");
                    TestRunner.Assert(p.VoiceScale >= 0.5f && p.VoiceScale <= 1.0f, $"voice scale bounds ({v},{o})");
                    TestRunner.Assert(p.CloudHalfRes && p.CloudTemporal, $"clouds stay half-res + temporal ({v},{o})");
                    TestRunner.Assert(p.AirfieldLightsEnabled && p.MfdGlowEnabled, $"essential runway & cockpit glow stay on ({v},{o})");
                    TestRunner.Assert(p.FlareLightCap <= p.MaxFxPointLights, $"flare lights bounded by MaxFxPointLights ({v},{o})");
                    TestRunner.Assert(p.FireLightCap <= p.MaxFxPointLights, $"fire lights bounded by MaxFxPointLights ({v},{o})");
                }
            }
        });

        TestRunner.Run("Slider 1 (VisualTier) progressively increases visual budgets monotonically", () =>
        {
            VisualProfile prev = VisualProfile.For(VisualTier.Performance, OptimizationTier.Balanced);
            for (int v = 1; v < VisualProfile.VisualTierCount; v++)
            {
                VisualProfile cur = VisualProfile.For((VisualTier)v, OptimizationTier.Balanced);
                TestRunner.Assert(cur.FlareTier >= prev.FlareTier, $"FlareTier monotonic at {v}");
                TestRunner.Assert(cur.EnginePlumeTier >= prev.EnginePlumeTier, $"EnginePlumeTier monotonic at {v}");
                TestRunner.Assert(cur.ContrailSlots >= prev.ContrailSlots, $"ContrailSlots monotonic at {v}");
                TestRunner.Assert(cur.VapourMaxCraft >= prev.VapourMaxCraft, $"VapourMaxCraft monotonic at {v}");
                TestRunner.Assert(cur.CinematicStrength >= prev.CinematicStrength, $"CinematicStrength monotonic at {v}");
                TestRunner.Assert(cur.LightningTier >= prev.LightningTier, $"LightningTier monotonic at {v}");
                TestRunner.Assert(cur.CanopyTier >= prev.CanopyTier, $"CanopyTier monotonic at {v}");
                TestRunner.Assert(cur.TreeSwayTier >= prev.TreeSwayTier, $"TreeSwayTier monotonic at {v}");
                TestRunner.Assert(cur.TerrainLookTier >= prev.TerrainLookTier, $"TerrainLookTier monotonic at {v}");
                TestRunner.Assert(cur.OceanTier >= prev.OceanTier, $"OceanTier monotonic at {v}");
                TestRunner.Assert(cur.CloudNearSteps >= prev.CloudNearSteps, $"CloudNearSteps monotonic at {v}");
                TestRunner.Assert(cur.CloudFarSteps >= prev.CloudFarSteps, $"CloudFarSteps monotonic at {v}");
                TestRunner.Assert(cur.RainStreakMax >= prev.RainStreakMax, $"RainStreakMax monotonic at {v}");
                prev = cur;
            }

            VisualProfile balanced = VisualProfile.For(VisualTier.Balanced, OptimizationTier.Balanced);
            TestRunner.Assert(balanced.CanopyRainEnabled && balanced.OceanWavesEnabled && balanced.LightningEnabled &&
                balanced.SunShaftsEnabled && balanced.CinematicEnabled && balanced.TreeSwayTier >= 2 && balanced.TerrainLookTier >= 2,
                "Balanced default unlocks signature visual overhaul features");

            VisualProfile perf = VisualProfile.For(VisualTier.Performance, OptimizationTier.Balanced);
            TestRunner.Assert(!perf.CanopyRainEnabled && !perf.CinematicEnabled && !perf.LightningEnabled && !perf.SunShaftsEnabled,
                "Performance visual tier strips heavy optional visuals");
        });

        TestRunner.Run("Slider 2 (OptimizationTier) tightens CPU & cull budgets monotonically and Off disables throttling", () =>
        {
            VisualProfile off = VisualProfile.For(VisualTier.High, OptimizationTier.Off);
            TestRunner.AssertEqual(0f, off.VanillaParticleCullM, "Off disables vanilla particle cull");
            TestRunner.AssertEqual(0f, off.UnitSleepMeters, "Off disables distant unit sleep");
            TestRunner.AssertEqual(0f, off.TracerThinStartM, "Off disables distant tracer thinning");
            TestRunner.AssertEqual(1f, off.DisplayDetailScale, "Off keeps DisplayDetailScale = 1");
            TestRunner.AssertEqual(0, off.MinimapIconSkipFrames, "Off keeps minimap full rate");
            TestRunner.AssertEqual(0f, off.ShadowDistanceCapM, "Off keeps shadows uncapped");
            TestRunner.Assert(!off.DisableGrass && !off.SkipRemoteTurretSearch, "Off disables grass & turret skip");

            VisualProfile prev = VisualProfile.For(VisualTier.High, OptimizationTier.Light);
            for (int o = 2; o < VisualProfile.OptimizationTierCount; o++)
            {
                VisualProfile cur = VisualProfile.For(VisualTier.High, (OptimizationTier)o);
                TestRunner.Assert(cur.VanillaParticleCullM <= prev.VanillaParticleCullM, $"VanillaParticleCullM tighter at opt {o}");
                TestRunner.Assert(cur.MaxFxPointLights <= prev.MaxFxPointLights, $"MaxFxPointLights tighter at opt {o}");
                TestRunner.Assert(cur.UnitSleepMeters <= prev.UnitSleepMeters, $"UnitSleepMeters tighter at opt {o}");
                TestRunner.Assert(cur.DisplayDetailScale <= prev.DisplayDetailScale, $"DisplayDetailScale tighter at opt {o}");
                TestRunner.Assert(cur.MinimapIconSkipFrames >= prev.MinimapIconSkipFrames, $"MinimapIconSkipFrames higher at opt {o}");
                TestRunner.Assert(cur.ShipWakeCullM <= prev.ShipWakeCullM, $"ShipWakeCullM tighter at opt {o}");
                TestRunner.Assert(cur.TreeMeshPixels >= prev.TreeMeshPixels, $"TreeMeshPixels cheaper at opt {o}");
                TestRunner.Assert(cur.TerrainPixelError >= prev.TerrainPixelError, $"TerrainPixelError cheaper at opt {o}");
                prev = cur;
            }

            VisualProfile maxFps = VisualProfile.For(VisualTier.Cinematic, OptimizationTier.MaxFps);
            TestRunner.Assert(maxFps.DisableGrass && maxFps.LodBiasCap == 1.0f && maxFps.ShadowDistanceCapM == 1000f,
                "MaxFps applies grass off, LOD bias 1.0, and 1000 m shadow cap");
            TestRunner.AssertEqual(0f, maxFps.HeatHazeCullM, "MaxFps disables heat haze");
        });

        TestRunner.Run("ReducedFlashes suppresses lightning at every visual tier, and Clamp/Step helpers stay in bounds", () =>
        {
            for (int v = 0; v < VisualProfile.VisualTierCount; v++)
            {
                VisualProfile p = VisualProfile.For((VisualTier)v, OptimizationTier.Off, reducedFlashes: true);
                TestRunner.AssertEqual((byte)0, p.LightningTier, $"ReducedFlashes forces LightningTier 0 at {v}");
                TestRunner.Assert(!p.LightningEnabled, $"ReducedFlashes forces LightningEnabled false at {v}");
            }

            TestRunner.AssertEqual(VisualTier.Performance, VisualProfile.ClampVisual(-5), "ClampVisual low");
            TestRunner.AssertEqual(VisualTier.Cinematic, VisualProfile.ClampVisual(99), "ClampVisual high");
            TestRunner.AssertEqual(OptimizationTier.Off, VisualProfile.ClampOptimization(-1), "ClampOptimization low");
            TestRunner.AssertEqual(OptimizationTier.MaxFps, VisualProfile.ClampOptimization(42), "ClampOptimization high");

            TestRunner.AssertEqual(VisualTier.Low, VisualProfile.StepDownVisual(VisualTier.High, 2), "StepDownVisual 2");
            TestRunner.AssertEqual(VisualTier.Performance, VisualProfile.StepDownVisual(VisualTier.Low, 5), "StepDownVisual floors at Performance");
            TestRunner.AssertEqual(OptimizationTier.Aggressive, VisualProfile.StepUpOptimization(OptimizationTier.Balanced, 1), "StepUpOptimization +1");
            TestRunner.AssertEqual(OptimizationTier.MaxFps, VisualProfile.StepUpOptimization(OptimizationTier.MaxFps, 2), "StepUpOptimization caps at MaxFps");

            TestRunner.AssertEqual(0, VisualProfile.For(VisualTier.Low, OptimizationTier.Balanced).LegacyFxQualityBucket(), "Low -> bucket 0");
            TestRunner.AssertEqual(1, VisualProfile.For(VisualTier.Balanced, OptimizationTier.Balanced).LegacyFxQualityBucket(), "Balanced -> bucket 1");
            TestRunner.AssertEqual(2, VisualProfile.For(VisualTier.Ultra, OptimizationTier.Balanced).LegacyFxQualityBucket(), "Ultra -> bucket 2");
            TestRunner.AssertEqual(0, VisualProfile.For(VisualTier.Ultra, OptimizationTier.MaxFps).LegacyFxQualityBucket(), "MaxFps -> bucket 0");
        });

        TestRunner.Run("FrameBudgetPolicy steps 0 -> 1 -> 2 on sustained slow windows and steps back down smoothly on recovery", () =>
        {
            var policy = new FrameBudgetPolicy();
            TestRunner.AssertEqual(0, policy.Step, "initial step 0");
            TestRunner.Assert(!policy.Reduced, "initial Reduced false");

            // Warmup 4 s at slow frame time should not trigger anything
            FeedFrames(policy, 4.1f, 0.050f);
            TestRunner.AssertEqual(0, policy.Step, "still 0 during warmup");

            // 1 slow window (4 s @ 40 ms) is not enough
            FeedFrames(policy, 4.05f, 0.040f);
            TestRunner.AssertEqual(0, policy.Step, "1 slow window does not step yet");

            // 2nd consecutive slow window steps to 1
            FeedFrames(policy, 4.05f, 0.040f);
            TestRunner.AssertEqual(1, policy.Step, "2 slow windows step to 1");
            TestRunner.Assert(policy.Reduced, "Reduced true at step 1");

            // Deadband window (26 ms) resets streak and holds step 1
            FeedFrames(policy, 4.05f, 0.026f);
            TestRunner.AssertEqual(1, policy.Step, "deadband holds step 1");

            // 2 more slow windows step to 2 (MaxStep)
            FeedFrames(policy, 4.05f, 0.040f);
            FeedFrames(policy, 4.05f, 0.040f);
            TestRunner.AssertEqual(2, policy.Step, "steps up to MaxStep 2");

            // Additional slow windows clamp at MaxStep 2
            FeedFrames(policy, 4.05f, 0.040f);
            FeedFrames(policy, 4.05f, 0.040f);
            TestRunner.AssertEqual(2, policy.Step, "clamped at MaxStep 2");

            // 3 consecutive fast windows (< 20 ms) step down 2 -> 1
            FeedFrames(policy, 4.05f, 0.016f);
            FeedFrames(policy, 4.05f, 0.016f);
            TestRunner.AssertEqual(2, policy.Step, "2 fast windows not enough yet");
            FeedFrames(policy, 4.05f, 0.016f);
            TestRunner.AssertEqual(1, policy.Step, "3 fast windows step down to 1");

            // 3 more fast windows step down 1 -> 0
            FeedFrames(policy, 4.05f, 0.016f);
            FeedFrames(policy, 4.05f, 0.016f);
            FeedFrames(policy, 4.05f, 0.016f);
            TestRunner.AssertEqual(0, policy.Step, "recovers cleanly back to 0");
            TestRunner.Assert(!policy.Reduced, "Reduced false back at 0");

            policy.Reset();
            TestRunner.AssertEqual(0, policy.Step, "Reset clears Step");
        });

        TestRunner.Run("ClientTuningMath tiered ShouldSleep, TracerKeep and PlanLodBias honor hysteresis and bounds", () =>
        {
            TestRunner.Assert(!ClientTuningMath.ShouldSleep(20000f * 20000f, false, 0f), "sleepMeters 0 disables sleep");
            TestRunner.Assert(!ClientTuningMath.ShouldSleep(10500f * 10500f, false, 11000f), "awake below 11 km stays awake");
            TestRunner.Assert(ClientTuningMath.ShouldSleep(11200f * 11200f, false, 11000f), "awake above 11 km sleeps");
            TestRunner.Assert(ClientTuningMath.ShouldSleep(10400f * 10400f, true, 11000f), "sleeping at 10.4 km stays asleep (hysteresis)");
            TestRunner.Assert(!ClientTuningMath.ShouldSleep(9800f * 9800f, true, 11000f), "sleeping below 10.01 km wakes");

            TestRunner.AssertNear(1f, ClientTuningMath.TracerKeep(50000f * 50000f, true, 0f), 1e-4f, "thinStart 0 keeps all tracers");
            TestRunner.AssertNear(1f, ClientTuningMath.TracerKeep(3000f * 3000f, true, 4000f), 1e-4f, "near tracer kept 100%");
            TestRunner.Assert(ClientTuningMath.TracerKeep(5000f * 5000f, true, 4000f) < 1f, "mid tracer thinned");
            TestRunner.AssertNear(0f, ClientTuningMath.TracerKeep(19000f * 19000f, true, 4000f), 1e-4f, "very far tracer culled");

            TestRunner.AssertNear(1.0f, ClientTuningMath.PlanLodBias(2.0f, true, 1.0f), 1e-4f, "LOD bias capped to 1.0");
            TestRunner.AssertNear(2.0f, ClientTuningMath.RestoreLodBias(2.0f, 1.0f, 1.0f), 1e-4f, "LOD bias restored");
        });

        TestRunner.EndSuite();
    }

    private static void FeedFrames(FrameBudgetPolicy policy, float totalSeconds, float dt)
    {
        float fed = 0f;
        while (fed < totalSeconds)
        {
            policy.Observe(dt, active: true);
            fed += dt;
        }
    }
}
