using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Effects.PostFx;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class SkyCinemaDomainTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Sky Cinema Domain (Filmic Grade & Forked Lightning)");

        TestRunner.Run("CinematicGradeMath: T0 Performance disables grade yet clamps vanilla Bloom for GPU win", () =>
        {
            VisualProfile perf = VisualProfile.For(VisualTier.Performance, OptimizationTier.Balanced);
            var clearDay = new CinematicAtmosphere(sunHeight: 0.45f, cloudShade: 0f, precipitation: 0f, altitude: 1200f);
            var steady = new CinematicFlightCues(1f, 0f, 0f, 0f, 0.7f, isCockpit: true, reducedFlashes: false);
            var noDisp = default(CinematicDisplayOffsets);

            CinematicGradeFrame clamped = CinematicGradeMath.Evaluate(
                in perf, null, in clearDay, in steady, in noDisp,
                nativeBloomIntensity: 0.5f, nativeBloomThreshold: 1.3f, nativeBloomScatter: 0.65f, nativeBloomActive: true,
                nativeExposureEv: 0f, nativeLevelVignette: 0f, nativeLevelVignetteSmoothness: 0.35f,
                nativeGlocVignette: 0.40f, nativeGrainIntensity: 0f);

            TestRunner.Assert(clamped.VolumeEnabled, "volume stays active to clamp vanilla Bloom iterations/HQ");
            TestRunner.Assert(!clamped.ApplyGrade, "T0 Performance disables filmic grade");
            TestRunner.Assert(!clamped.ApplyAcesTonemapping, "T0 Performance does not force ACES");
            TestRunner.Assert(clamped.OverrideBloom && !clamped.OverrideBloomLook, "clamps bloom budget without look override");
            TestRunner.Assert(clamped.BloomMaxIterations <= 4, "T0 clamps Bloom maxIterations <= 4");
            TestRunner.Assert(!clamped.BloomHighQuality, "T0 disables Bloom highQualityFiltering");
            TestRunner.Assert(clamped.BloomDownscaleQuarter, "T0 uses Quarter-res Bloom downscale");

            // When native bloom is already inactive and no display offsets exist, volume turns completely off
            CinematicGradeFrame off = CinematicGradeMath.Evaluate(
                in perf, null, in clearDay, in steady, in noDisp,
                nativeBloomIntensity: 0f, nativeBloomThreshold: 1.3f, nativeBloomScatter: 0.65f, nativeBloomActive: false,
                nativeExposureEv: 0f, nativeLevelVignette: 0f, nativeLevelVignetteSmoothness: 0.35f,
                nativeGlocVignette: 0.40f, nativeGrainIntensity: 0f);
            TestRunner.Assert(!off.VolumeEnabled, "no active bloom or grade disables volume cleanly");
        });

        TestRunner.Run("CinematicGradeMath: golden hour warm harmony vs slate-blue storm (no brown crush)", () =>
        {
            VisualProfile bal = VisualProfile.For(VisualTier.Balanced, OptimizationTier.Balanced);
            var steady = new CinematicFlightCues(1f, 0f, 0f, 0f, 0.7f, isCockpit: true, reducedFlashes: false);
            var noDisp = default(CinematicDisplayOffsets);

            var golden = new CinematicAtmosphere(sunHeight: 0.08f, cloudShade: 0.05f, precipitation: 0f, altitude: 600f);
            CinematicGradeFrame gFrame = CinematicGradeMath.Evaluate(
                in bal, null, in golden, in steady, in noDisp,
                0.5f, 1.3f, 0.65f, true, 0f, 0f, 0.35f, 0.40f, 0f);

            TestRunner.Assert(gFrame.ApplyGrade && gFrame.ApplyAcesTonemapping, "Balanced enables ACES filmic grade");
            TestRunner.Assert(gFrame.GoldenAir > 0.6f, "low clear sun activates golden-hour weight");
            TestRunner.Assert(gFrame.HighlightR > gFrame.HighlightB, "golden hour warms highlights");
            TestRunner.Assert(gFrame.ShadowB > gFrame.ShadowR, "golden hour preserves cool shadow contrast");
            TestRunner.Assert(gFrame.Temperature > 3f, "golden hour warms white balance");
            TestRunner.Assert(!gFrame.OverrideGrain, "Balanced never applies film grain");

            // Heavy overcast storm (regression guard for baseline-09b muddy dark-brown crush)
            var storm = new CinematicAtmosphere(sunHeight: 0.12f, cloudShade: 0.92f, precipitation: 0.85f, altitude: 1500f);
            CinematicGradeFrame sFrame = CinematicGradeMath.Evaluate(
                in bal, null, in storm, in steady, in noDisp,
                0.5f, 1.3f, 0.65f, true, 0f, 0f, 0.35f, 0.40f, 0f);

            TestRunner.Assert(sFrame.Overcast > 0.85f, "heavy storm drives overcast weight");
            TestRunner.Assert(sFrame.ShadowB > sFrame.ShadowR, "storm shadows lean cool slate-blue, never brown");
            TestRunner.Assert(sFrame.HighlightB > sFrame.HighlightR, "storm highlights stay crisp steel-blue");
            TestRunner.Assert(sFrame.Temperature < 0f, "storm shifts white balance cool");
            TestRunner.Assert(sFrame.SmhShadowW >= -0.04f, "storm shadow lift stays gentle (never crushed like -0.11)");
            TestRunner.Assert(sFrame.SmhMidW >= 0f, "storm midtones never get pulled down");
            TestRunner.Assert(sFrame.VignetteIntensity <= 0.12f, "storm vignette stays heavily damped");
        });

        TestRunner.Run("CinematicGradeMath: smooth night-bloom damping & GLOC vignette yield safety", () =>
        {
            VisualProfile high = VisualProfile.For(VisualTier.High, OptimizationTier.Balanced);
            var night = new CinematicAtmosphere(sunHeight: -0.25f, cloudShade: 0.1f, precipitation: 0f, altitude: 2000f);
            var steady = new CinematicFlightCues(1f, 0f, 0f, 0f, 0.7f, isCockpit: true, reducedFlashes: false);
            var noDisp = default(CinematicDisplayOffsets);

            // Vanilla LevelInfo.UpdateBloom snaps intensity=3.0, threshold=0.3 at ambient <= 0.03
            CinematicGradeFrame nightFrame = CinematicGradeMath.Evaluate(
                in high, null, in night, in steady, in noDisp,
                nativeBloomIntensity: 3.0f, nativeBloomThreshold: 0.30f, nativeBloomScatter: 0.65f, nativeBloomActive: true,
                nativeExposureEv: 0f, nativeLevelVignette: 0.15f, nativeLevelVignetteSmoothness: 0.35f,
                nativeGlocVignette: 0.40f, nativeGrainIntensity: 0f);

            TestRunner.Assert(nightFrame.OverrideBloomLook, "High enables cinematic bloom look");
            TestRunner.Assert(nightFrame.BloomIntensity < 2.4f, "vanilla 3.0 night bloom cliff is smoothly tamed");
            TestRunner.Assert(nightFrame.BloomThreshold >= 0.62f, "night bloom threshold lifted to preserve HUD/runway crispness");
            TestRunner.Assert(nightFrame.OverrideVignette && nightFrame.VignetteIntensity <= CinematicGradeMath.MaxVignetteIntensity,
                "normal vignette active and capped <= 0.42");

            // Active GLOC blackout (vanilla CameraStateManager raises Vignette above 0.43 toward 1.0)
            CinematicGradeFrame glocFrame = CinematicGradeMath.Evaluate(
                in high, null, in night, in steady, in noDisp,
                nativeBloomIntensity: 0.5f, nativeBloomThreshold: 1.3f, nativeBloomScatter: 0.65f, nativeBloomActive: true,
                nativeExposureEv: 0f, nativeLevelVignette: 0f, nativeLevelVignetteSmoothness: 0.35f,
                nativeGlocVignette: 0.72f, nativeGrainIntensity: 0f);
            TestRunner.Assert(!glocFrame.OverrideVignette, "yields vignette immediately when vanilla GLOC tunnel vision is active");
        });

        TestRunner.Run("CinematicGradeMath: legacy overrides, dynamic cues, ReducedFlashes, film grain & curves", () =>
        {
            VisualProfile high = VisualProfile.For(VisualTier.High, OptimizationTier.Balanced);
            VisualProfile cine = VisualProfile.For(VisualTier.Cinematic, OptimizationTier.Balanced);
            VisualProfile bal = VisualProfile.For(VisualTier.Balanced, OptimizationTier.Balanced);
            var day = new CinematicAtmosphere(sunHeight: 0.35f, cloudShade: 0.2f, precipitation: 0f, altitude: 3000f);
            var combat = new CinematicFlightCues(gForce: 7.5f, afterburner01: 1f, explosionFlash01: 0.9f,
                stormFlash01: 0.7f, mach: 1.0f, isCockpit: true, reducedFlashes: false);
            var disp = new CinematicDisplayOffsets(enabled: true, contrast: 8f, saturation: 12f, temperature: -4f);

            // Legacy override false disables grade even on High, while keeping display offsets
            CinematicGradeFrame legacyOff = CinematicGradeMath.Evaluate(
                in high, legacyCinematicOverride: false, in day, in combat, in disp,
                0.5f, 1.3f, 0.65f, true, 0f, 0f, 0.35f, 0.40f, 0f);
            TestRunner.Assert(!legacyOff.ApplyGrade, "legacy override false disables cinematic grade");
            TestRunner.Assert(legacyOff.VolumeEnabled && legacyOff.OverrideContrast, "display offsets still apply on unified volume");
            TestRunner.Assert(legacyOff.OverrideSaturationMixer && legacyOff.SaturationScale > 1.1f, "display saturation folds into ChannelMixer");

            // High tier activates dynamic flight cues; ReducedFlashes suppresses blast/lightning flash exposure
            CinematicGradeFrame cueOn = CinematicGradeMath.Evaluate(
                in high, null, in day, in combat, default,
                0.5f, 1.3f, 0.65f, true, 0f, 0f, 0.35f, 0.40f, 0f);
            var combatSafe = new CinematicFlightCues(7.5f, 1f, 0.9f, 0.7f, 1.0f, isCockpit: true, reducedFlashes: true);
            CinematicGradeFrame cueSafe = CinematicGradeMath.Evaluate(
                in high, null, in day, in combatSafe, default,
                0.5f, 1.3f, 0.65f, true, 0f, 0f, 0.35f, 0.40f, 0f);

            TestRunner.Assert(cueOn.OverridePostExposure && cueOn.PostExposureDelta > 0.08f && cueOn.PostExposureDelta <= 0.22f,
                "blast/lightning impulse gives bounded exposure response on High+");
            TestRunner.Assert(cueSafe.PostExposureDelta < cueOn.PostExposureDelta * 0.4f,
                "ReducedFlashes suppresses flash exposure impulse");

            // Balanced tier keeps dynamic cues off
            CinematicGradeFrame balCue = CinematicGradeMath.Evaluate(
                in bal, null, in day, in combat, default,
                0.5f, 1.3f, 0.65f, true, 0f, 0f, 0.35f, 0.40f, 0f);
            TestRunner.Assert(!balCue.OverridePostExposure, "Balanced disables dynamic flash exposure impulse");

            // Cinematic tier adds restrained ultra-fine film grain <= MaxFilmGrain
            CinematicGradeFrame cineFrame = CinematicGradeMath.Evaluate(
                in cine, null, in day, in combat, default,
                0.5f, 1.3f, 0.65f, true, 0f, 0f, 0.35f, 0.40f, 0f);
            TestRunner.Assert(cineFrame.OverrideGrain && cineFrame.GrainIntensity > 0f && cineFrame.GrainIntensity <= CinematicGradeMath.MaxFilmGrain + 1e-4f,
                "Cinematic tier applies bounded film grain");

            // Curve knots remain finite and neutral at amount=0
            var lum = new float[5];
            var sat = new float[4];
            CinematicGradeMath.EvaluateCurveKnots(0f, 0.5f, lum, sat);
            for (int i = 0; i < lum.Length; i++) TestRunner.AssertNear(0.5f, lum[i], 1e-5f, "zero curve lum knot is neutral");
            CinematicGradeMath.EvaluateCurveKnots(1f, 0.8f, lum, sat);
            for (int i = 0; i < lum.Length; i++)
                TestRunner.Assert(Scalar.IsFinite(lum[i]) && lum[i] > 0.2f && lum[i] < 0.8f, "lum curve knot bounded");
            for (int i = 0; i < sat.Length; i++)
                TestRunner.Assert(Scalar.IsFinite(sat[i]) && sat[i] > 0.2f && sat[i] < 0.8f, "sat curve knot bounded");
        });

        TestRunner.Run("LightningBoltMath: classification, stepped leader, return stroke, restrikes & decay", () =>
        {
            var cg = new LightningEvent { X = 1000f, Y = 2600f, Z = 2000f, BottomY = 40f, Base = 1400f, Top = 8500f, Seed = 42u };
            TestRunner.Assert(LightningBoltMath.Classify(in cg, lightningTier: 1) == LightningKind.CloudToGround, "BottomY < Base -> CG");

            // In-cloud at tier 1 always SheetFlash; at tier 2+ yields deterministic mix of CC and SheetFlash
            int ccCount = 0, sheetCount = 0;
            for (uint s = 1; s <= 40; s++)
            {
                var ic = new LightningEvent { X = 0f, Y = 3000f, Z = 0f, BottomY = 1400f, Base = 1400f, Top = 8500f, Seed = s * 997u };
                TestRunner.Assert(LightningBoltMath.Classify(in ic, lightningTier: 1) == LightningKind.SheetFlash, "tier 1 in-cloud -> SheetFlash");
                LightningKind k = LightningBoltMath.Classify(in ic, lightningTier: 2);
                if (k == LightningKind.CloudToCloud) ccCount++;
                else if (k == LightningKind.SheetFlash) sheetCount++;
            }
            TestRunner.Assert(ccCount > 5 && sheetCount > 5, "tier 2+ mixes CC anvil crawlers and SheetFlash");

            // Stepped leader reveals progressively 0..0.042s
            LightningPulse leadEarly = LightningBoltMath.EvaluatePulse(0.005f, 42u, LightningKind.CloudToGround);
            LightningPulse leadMid = LightningBoltMath.EvaluatePulse(0.025f, 42u, LightningKind.CloudToGround);
            LightningPulse leadLate = LightningBoltMath.EvaluatePulse(0.040f, 42u, LightningKind.CloudToGround);
            TestRunner.Assert(leadEarly.Reveal01 > 0.1f && leadMid.Reveal01 > leadEarly.Reveal01 && leadLate.Reveal01 > leadMid.Reveal01,
                "stepped leader Reveal01 progresses downward");

            // Primary return stroke peaks right after leader connects
            LightningPulse peak = LightningBoltMath.EvaluatePulse(0.046f, 42u, LightningKind.CloudToGround);
            TestRunner.AssertNear(1f, peak.Reveal01, 1e-5f, "return stroke fully reveals bolt");
            TestRunner.Assert(peak.CoreGain > 0.75f && peak.WorldFlashGain > 0.75f, "return stroke delivers bright peak & world flash");

            // Ionized afterglow appears in cooling tail
            LightningPulse tail = LightningBoltMath.EvaluatePulse(0.45f, 42u, LightningKind.CloudToGround);
            TestRunner.Assert(tail.Afterglow01 > 0.25f, "cooling channel shifts toward ionized afterglow");

            // Expired / invalid ages return zero
            LightningPulse expired = LightningBoltMath.EvaluatePulse(LightningBoltMath.BoltLifetimeSeconds + 0.05f, 42u, LightningKind.CloudToGround);
            TestRunner.AssertNear(0f, expired.CoreGain + expired.HaloGain + expired.SheetGain, 1e-6f, "expired CG pulse is zero");
            LightningPulse nanPulse = LightningBoltMath.EvaluatePulse(float.NaN, 42u, LightningKind.CloudToGround);
            TestRunner.AssertNear(0f, nanPulse.CoreGain, 1e-6f, "NaN age returns zero");

            // SheetFlash has zero bolt core and active diffuse sheet glow
            LightningPulse sheet = LightningBoltMath.EvaluatePulse(0.04f, 42u, LightningKind.SheetFlash);
            TestRunner.AssertNear(0f, sheet.CoreGain, 1e-6f, "SheetFlash emits no bolt core");
            TestRunner.Assert(sheet.SheetGain > 0.4f, "SheetFlash illuminates clouds");
        });

        TestRunner.Run("LightningBoltMath: forked CG & horizontal CC geometry, world flash & horizon sheet light", () =>
        {
            var segs = new LightningSegment[LightningBoltMath.MaxSegmentsPerBolt];
            var cg = new LightningEvent { X = 3000f, Y = 2600f, Z = -2000f, BottomY = 30f, Base = 1500f, Top = 9000f, Seed = 12345u };

            // Tier 1: trunk only (16 segments, slanted)
            int n1 = LightningBoltMath.BuildBoltGeometry(in cg, LightningKind.CloudToGround, lightningTier: 1, segs,
                out _, out _, out _, out float botOx, out _, out float botOz);
            TestRunner.Assert(n1 == 16, "tier 1 CG writes 16 trunk segments");
            TestRunner.Assert(botOx * botOx + botOz * botOz > 100f, "CG channel has natural slant");

            // Tier 4: trunk + primary forks (depth 1) + secondary sub-forks (depth 2)
            int n4 = LightningBoltMath.BuildBoltGeometry(in cg, LightningKind.CloudToGround, lightningTier: 4, segs,
                out _, out _, out _, out _, out _, out _);
            TestRunner.Assert(n4 > 40 && n4 <= LightningBoltMath.MaxSegmentsPerBolt, "tier 4 CG builds rich forked bolt within cap");
            bool hasD0 = false, hasD1 = false, hasD2 = false;
            for (int i = 0; i < n4; i++)
            {
                LightningSegment s = segs[i];
                TestRunner.Assert(Scalar.IsFinite(s.Ax) && Scalar.IsFinite(s.Ay) && Scalar.IsFinite(s.Az)
                    && Scalar.IsFinite(s.Bx) && Scalar.IsFinite(s.By) && Scalar.IsFinite(s.Bz), "all CG vertices finite");
                TestRunner.Assert(s.RevealStart >= 0f && s.RevealEnd <= 1.001f && s.RevealEnd >= s.RevealStart, "monotonic reveal");
                if (s.Depth == 0) hasD0 = true;
                else if (s.Depth == 1) hasD1 = true;
                else if (s.Depth == 2) hasD2 = true;
            }
            TestRunner.Assert(hasD0 && hasD1 && hasD2, "tier 4 CG contains trunk, primary forks, and secondary sub-forks");

            // Cloud-to-Cloud anvil crawler spans horizontally above cloud base
            var cc = new LightningEvent { X = 0f, Y = 3000f, Z = 0f, BottomY = 1500f, Base = 1500f, Top = 9000f, Seed = 7777u };
            int ncc = LightningBoltMath.BuildBoltGeometry(in cc, LightningKind.CloudToCloud, lightningTier: 3, segs,
                out float tOx, out float tY, out float tOz, out float bOx, out float bY, out float bOz);
            float spanSq = (bOx - tOx) * (bOx - tOx) + (bOz - tOz) * (bOz - tOz);
            TestRunner.Assert(ncc >= 24 && spanSq >= 1400f * 1400f, "CC crawler spans horizontally across cloud deck");
            TestRunner.Assert(tY >= cc.Base && bY >= cc.Base, "CC crawler stays aloft above cloud base");

            // SheetFlash builds zero bolt segments
            TestRunner.Assert(LightningBoltMath.BuildBoltGeometry(in cc, LightningKind.SheetFlash, 4, segs,
                out _, out _, out _, out _, out _, out _) == 0, "SheetFlash produces zero bolt segments");

            // World flash falloff & night scaling
            float nearNight = LightningBoltMath.WorldFlashIntensity(2500f, 1f, sunHeight: -0.2f, isCloudToGround: true);
            float farNight = LightningBoltMath.WorldFlashIntensity(18000f, 1f, sunHeight: -0.2f, isCloudToGround: true);
            float nearDay = LightningBoltMath.WorldFlashIntensity(2500f, 1f, sunHeight: 0.4f, isCloudToGround: true);
            float outOfRange = LightningBoltMath.WorldFlashIntensity(LightningBoltMath.MaxWorldFlashRangeM + 100f, 1f, -0.2f, true);
            TestRunner.Assert(nearNight > farNight && nearNight > nearDay && farNight > 0f, "world flash attenuates with range and boosts at night");
            TestRunner.AssertNear(0f, outOfRange, 1e-6f, "world flash is zero beyond MaxWorldFlashRangeM");

            // Horizon & local sheet lightning synthesis
            TestRunner.Assert(LightningBoltMath.TryBuildSheetLight(in cc, LightningKind.SheetFlash, 0.85f,
                camX: 40000f, camY: 2000f, camZ: 0f, sunHeight: -0.15f, out CloudDynamicLight horizonLight),
                "40 km storm builds distant horizon sheet light");
            TestRunner.Assert(horizonLight.Radius >= 18000f && horizonLight.B > horizonLight.G && horizonLight.G > horizonLight.R,
                "horizon sheet light has broad anvil radius and electric blue-violet tint");
            TestRunner.Assert(!LightningBoltMath.TryBuildSheetLight(in cc, LightningKind.SheetFlash, 0.85f,
                camX: 130000f, camY: 2000f, camZ: 0f, sunHeight: -0.15f, out _),
                "130 km storm culled past MaxHorizonSheetRangeM");
        });

        TestRunner.Run("CinematicGradeMath: stratospheric compression, smooth storm transition & cloud-clearance steps", () =>
        {
            // Stratospheric sun disc compression (AirScattering.Disc concept): 1.0 below 6 km, <= 0.50 at 18 km
            TestRunner.AssertNear(1f, CinematicGradeMath.StratosphericDiscCompression(2000f), 1e-5f, "below 6 km uncompressed");
            TestRunner.AssertNear(1f, CinematicGradeMath.StratosphericDiscCompression(6000f), 1e-5f, "at 6 km boundary uncompressed");
            float midStrat = CinematicGradeMath.StratosphericDiscCompression(12000f);
            float highStrat = CinematicGradeMath.StratosphericDiscCompression(18000f);
            TestRunner.Assert(midStrat < 0.90f && midStrat > highStrat && highStrat >= 0.44f && highStrat <= 0.46f,
                "monotonically compresses disc above 6 km to ~0.45 at 18 km");

            // Stratospheric bloom compression raises threshold & damps intensity vs low-altitude day
            VisualProfile high = VisualProfile.For(VisualTier.High, OptimizationTier.Balanced);
            var steady = new CinematicFlightCues(1f, 0f, 0f, 0f, 0.8f, isCockpit: true, reducedFlashes: false);
            var lowDay = new CinematicAtmosphere(0.45f, 0f, 0f, altitude: 1000f);
            var stratDay = new CinematicAtmosphere(0.45f, 0f, 0f, altitude: 16500f);
            CinematicGradeFrame fLow = CinematicGradeMath.Evaluate(in high, null, in lowDay, in steady, default,
                0.5f, 1.3f, 0.65f, true, 0f, 0f, 0.35f, 0.40f, 0f);
            CinematicGradeFrame fStrat = CinematicGradeMath.Evaluate(in high, null, in stratDay, in steady, default,
                0.5f, 1.3f, 0.65f, true, 0f, 0f, 0.35f, 0.40f, 0f);
            TestRunner.Assert(fStrat.BloomIntensity < fLow.BloomIntensity && fStrat.BloomThreshold >= fLow.BloomThreshold,
                "stratospheric altitude compresses bloom intensity without clipping");

            // 0.65 s smooth atmosphere transition
            float s1 = CinematicGradeMath.SmoothAtmosphere(0f, 1f, 0.65f);
            TestRunner.Assert(s1 > 0.60f && s1 < 0.67f, "1 tau (~0.65 s) reaches ~63.2% of target");
            TestRunner.AssertNear(1f, CinematicGradeMath.SmoothAtmosphere(0f, 1f, 2.5f), 1e-5f, "large discontinuity dt snaps cleanly");

            // Altitude-clearance cloud raymarch step relaxation
            TestRunner.AssertNear(1f, CinematicGradeMath.CloudClearanceStepScale(2500f, 1500f, 6000f), 1e-5f, "inside deck keeps 1.0x steps");
            TestRunner.AssertNear(1f, CinematicGradeMath.CloudClearanceStepScale(1300f, 1500f, 6000f), 1e-5f, "within 300 m keeps 1.0x steps");
            float farAbove = CinematicGradeMath.CloudClearanceStepScale(8500f, 1500f, 6000f);
            float farBelow = CinematicGradeMath.CloudClearanceStepScale(50f, 2200f, 6000f);
            TestRunner.Assert(farAbove <= 0.83f && farAbove >= 0.81f, "far above cloud top relaxes steps to ~0.82x");
            TestRunner.Assert(farBelow <= 0.83f && farBelow >= 0.81f, "far below high deck relaxes steps to ~0.82x");
        });

        TestRunner.Run("CinematicGradeMath: in-cloud optical scatter, sun-shadow softening & breakout eye adaptation", () =>
        {
            // Clear sky: identity optics (no fog override, full direct sun, no Mie veil)
            InCloudOpticalState clear = CinematicGradeMath.EvaluateInCloudOptics(
                cloudDensity01: 0f, sunTransmission01: 1f, cloudShade01: 0f, precipitation01: 0f,
                sunHeight: 0.45f, stormFlash01: 0f, reducedFlashes: false);
            TestRunner.AssertNear(0f, clear.Immersion01, 1e-5f, "clear air immersion is 0");
            TestRunner.AssertNear(1f, clear.DirectSunScale, 1e-5f, "clear air keeps 100% direct sun");
            TestRunner.AssertNear(1f, clear.AmbientScatterBoost, 1e-5f, "clear air keeps 1.0x ambient");
            TestRunner.AssertNear(0f, clear.InCloudFogDensity, 1e-6f, "clear air adds zero in-cloud fog");

            // Thin sunlit cumulus edge: active Sun-in-Cloud Mie forward scatter halo
            InCloudOpticalState thinEdge = CinematicGradeMath.EvaluateInCloudOptics(
                cloudDensity01: 0.22f, sunTransmission01: 0.55f, cloudShade01: 0.15f, precipitation01: 0f,
                sunHeight: 0.35f, stormFlash01: 0f, reducedFlashes: false);
            TestRunner.Assert(thinEdge.SunMieHalo01 > 0.45f, "thin sunlit cloud edge activates broad Mie halo");
            TestRunner.Assert(thinEdge.DirectSunScale < 0.90f && thinEdge.DirectSunScale > 0.40f, "edge smoothly softens sun");

            // Deep sunlit cumulus interior: strong enveloping silver-white scatter & softened direct sun
            InCloudOpticalState deepCumulus = CinematicGradeMath.EvaluateInCloudOptics(
                cloudDensity01: 0.72f, sunTransmission01: 0.15f, cloudShade01: 0.25f, precipitation01: 0f,
                sunHeight: 0.40f, stormFlash01: 0f, reducedFlashes: false);
            TestRunner.Assert(deepCumulus.Immersion01 > 0.95f, "dense cumulus reaches full immersion");
            TestRunner.Assert(deepCumulus.DirectSunScale < 0.32f, "dense cloud softens harsh directional sun shadows");
            TestRunner.Assert(deepCumulus.AmbientScatterBoost > 1.20f, "sunlit cumulus lifts omnidirectional ambient scatter");
            TestRunner.Assert(deepCumulus.InCloudFogDensity > 0.0025f, "dense cloud wraps visibility in enveloping fog");
            TestRunner.Assert(deepCumulus.FogTintR > 0.65f && deepCumulus.FogTintB >= deepCumulus.FogTintR, "cumulus fog is luminous silver-white");

            // Storm cloud interior with lightning flash vs ReducedFlashes
            InCloudOpticalState stormFlash = CinematicGradeMath.EvaluateInCloudOptics(
                cloudDensity01: 0.70f, sunTransmission01: 0.05f, cloudShade01: 0.92f, precipitation01: 0.85f,
                sunHeight: 0.20f, stormFlash01: 0.90f, reducedFlashes: false);
            InCloudOpticalState stormSafe = CinematicGradeMath.EvaluateInCloudOptics(
                cloudDensity01: 0.70f, sunTransmission01: 0.05f, cloudShade01: 0.92f, precipitation01: 0.85f,
                sunHeight: 0.20f, stormFlash01: 0.90f, reducedFlashes: true);
            TestRunner.Assert(stormFlash.InCloudFlashLift01 > 0.80f && stormFlash.FogTintB > stormSafe.FogTintB + 0.25f,
                "storm lightning illuminates enveloping cloud mist in electric blue-white");
            TestRunner.AssertNear(0f, stormSafe.InCloudFlashLift01, 1e-5f, "ReducedFlashes zeroes in-cloud flash lift");
            TestRunner.Assert(stormSafe.FogTintR < 0.45f && stormSafe.FogTintB > stormSafe.FogTintR,
                "storm interior without flash stays brooding slate-blue");

            // Cloud-breakout eye adaptation: soak inside cloud -> pulse on sunlit breakout -> ~0.8s smooth decay
            float soak = 0f, pulse = 0f;
            for (int i = 0; i < 40; i++)
                CinematicGradeMath.StepCloudBreakout(0.65f, 0.10f, 0.35f, 0.05f, false, ref soak, ref pulse);
            TestRunner.Assert(soak > 0.55f && pulse == 0f, "flying 2 s inside cloud charges soak with no premature pulse");

            CinematicGradeMath.StepCloudBreakout(0.02f, 0.95f, 0.35f, 0.05f, false, ref soak, ref pulse);
            float peakPulse = pulse;
            TestRunner.Assert(peakPulse > 0.50f, "breaking out into sunlit sky fires breakout adaptation pulse");

            for (int i = 0; i < 16; i++)
                CinematicGradeMath.StepCloudBreakout(0.0f, 1.0f, 0.35f, 0.05f, false, ref soak, ref pulse);
            TestRunner.Assert(pulse < peakPulse * 0.45f && pulse > 0.05f, "breakout pulse decays smoothly over ~0.8 s");

            // ReducedFlashes suppresses breakout pulse cleanly
            float safeSoak = 0.8f, safePulse = 0f;
            CinematicGradeMath.StepCloudBreakout(0.0f, 1.0f, 0.35f, 0.05f, true, ref safeSoak, ref safePulse);
            TestRunner.AssertNear(0f, safePulse, 1e-6f, "ReducedFlashes suppresses cloud-breakout pulse");

            // Evaluate folds breakout pulse into bounded postExposure (<= 0.26 EV) and bloom reveal on Balanced+
            VisualProfile bal = VisualProfile.For(VisualTier.Balanced, OptimizationTier.Balanced);
            var steady = new CinematicFlightCues(1f, 0f, 0f, 0f, 0.7f, isCockpit: true, reducedFlashes: false);
            var breakoutAtmo = new CinematicAtmosphere(0.30f, 0.10f, 0f, 2500f, 0f, 0.02f, 0.95f, peakPulse);
            CinematicGradeFrame fBreak = CinematicGradeMath.Evaluate(in bal, null, in breakoutAtmo, in steady, default,
                0.5f, 1.3f, 0.65f, true, 0f, 0f, 0.35f, 0.40f, 0f);
            TestRunner.Assert(fBreak.OverridePostExposure && fBreak.PostExposureDelta > 0.10f && fBreak.PostExposureDelta <= 0.26f,
                "cloud breakout produces restrained bounded exposure reveal without washing out HUD");
        });

        TestRunner.EndSuite();
    }
}
