using System;
using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

/// <summary>
/// Unit tests for the SA-74N three-act atmospheric arc, balanced exposure stop-down, altitude fog floor, organic cloud
/// clearance curve, deterministic power-grid blackout cascade, and NuclearAtmosphereState contract.
/// </summary>
internal static class Sa74AtmosphereTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("SA-74N Nuclear Atmosphere, Cloud Clearance & Power Grid Collapse");

        TestRunner.Run("Sa74AtmosphereModel starts at neutral identity at T=0 and guards non-finite inputs", () =>
        {
            Sa74AtmosphereSample zero = Sa74AtmosphereModel.Evaluate(0f, 74000f, 0f, 0f, false);
            TestRunner.AssertNear(0f, zero.Firestorm01, 1e-5f, "T=0 firestorm 0");
            TestRunner.AssertNear(0f, zero.AshDark01, 1e-5f, "T=0 ashDark 0");
            TestRunner.AssertNear(0f, zero.Winter01, 1e-5f, "T=0 winter 0");
            TestRunner.AssertNear(1f, zero.SunDim, 1e-5f, "T=0 sunDim 1");
            TestRunner.AssertNear(1f, zero.AmbientScale, 1e-5f, "T=0 ambientScale 1");
            TestRunner.AssertNear(0f, zero.FogFloorDensity, 1e-6f, "T=0 fogFloor 0");
            TestRunner.AssertNear(0f, zero.Saturation, 1e-5f, "T=0 saturation 0");

            Sa74AtmosphereSample bad = Sa74AtmosphereModel.Evaluate(float.NaN, float.PositiveInfinity, float.NaN, float.NaN, false);
            TestRunner.AssertNear(1f, bad.SunDim, 1e-5f, "NaN age yields neutral sunDim");
            TestRunner.AssertNear(0f, Sa74AtmosphereModel.YieldFactor(float.NaN), 1e-5f, "NaN yield factor is 0");
            TestRunner.AssertNear(0f, Sa74AtmosphereModel.FirestormCurve(-5f, false), 1e-5f, "negative age firestorm is 0");
        });

        TestRunner.Run("Sa74AtmosphereModel progresses cleanly through firestorm dusk (T+2min) to cold nuclear winter (T+12min)", () =>
        {
            Sa74AtmosphereSample firestorm = Sa74AtmosphereModel.Evaluate(120f, 74000f, 0f, 200f, false);
            Sa74AtmosphereSample winter = Sa74AtmosphereModel.Evaluate(720f, 74000f, 0f, 200f, false);

            // Firestorm phase: strong warm firestorm glow, reddened sun, active warm bloom, bruised copper fog.
            TestRunner.Assert(firestorm.Firestorm01 > 0.85f, $"T+120s firestorm strong ({firestorm.Firestorm01:F2})");
            TestRunner.Assert(firestorm.SunTintR > firestorm.SunTintG && firestorm.SunTintG > firestorm.SunTintB,
                "firestorm sun reddens physically (R > G > B)");
            TestRunner.Assert(firestorm.HorizonGlowStrength > 0.70f, $"firestorm horizon glow strong ({firestorm.HorizonGlowStrength:F2})");
            TestRunner.Assert(firestorm.FogR > firestorm.FogB, "firestorm fog shifts warm amber-copper");
            TestRunner.Assert(firestorm.AmbientEquatorR > firestorm.AmbientSkyR, "trilight equator warmer/brighter than zenith in firestorm");
            TestRunner.Assert(firestorm.BloomIntensity > 0.50f, $"firestorm retains HDR ember bloom ({firestorm.BloomIntensity:F2})");

            // Mature nuclear winter: firestorm subsides, cold slate palette with preserved contrast (never muddy -52 grey soup).
            TestRunner.Assert(winter.Winter01 > 0.95f, $"T+720s winter mature ({winter.Winter01:F2})");
            TestRunner.Assert(winter.Firestorm01 < 0.55f, $"T+720s firestorm subsiding ({winter.Firestorm01:F2})");
            TestRunner.Assert(winter.FogB >= winter.FogR, "mature winter fog cools into slate-ash");
            TestRunner.Assert(winter.Saturation >= -40f && winter.Saturation <= -25f,
                $"winter saturation stays controlled without muddy monochrome crush ({winter.Saturation:F1})");
            TestRunner.Assert(winter.Contrast >= 14f, $"winter preserves strong silhouette contrast ({winter.Contrast:F1})");
            TestRunner.Assert(winter.SunDim <= 0.35f && winter.SunDim >= 0.14f, $"winter sun dimmed into cold floor ({winter.SunDim:F2})");
            TestRunner.Assert(winter.BloomIntensity >= 0.30f, $"winter keeps subtle HDR ember bloom ({winter.BloomIntensity:F2})");

            // Water bursts drastically suppress land firestorm & crater bounce.
            Sa74AtmosphereSample water = Sa74AtmosphereModel.Evaluate(120f, 74000f, 0f, 200f, true);
            TestRunner.Assert(water.Firestorm01 < firestorm.Firestorm01 * 0.2f, "water burst suppresses land firestorm");
            TestRunner.AssertNear(0f, water.HorizonGlowStrength, 1e-5f, "water burst has zero horizon firestorm glow");
            TestRunner.AssertNear(0f, water.CraterBounceStrength, 1e-5f, "water burst has zero crater ember bounce");
        });

        TestRunner.Run("Early T+0..22s stays completely fog-free and high airbursts stay cleaner than surface craters", () =>
        {
            // During T+0..22s (both surface & 4 km airburst), no nuclear ash fog or firestorm haze washes out the sky.
            Sa74AtmosphereSample earlySurface = Sa74AtmosphereModel.Evaluate(10f, 74000f, 0f, 1800f, false, 0f);
            Sa74AtmosphereSample earlyAirburst = Sa74AtmosphereModel.Evaluate(4.5f, 74000f, 0f, 1800f, false, 4000f);
            TestRunner.AssertNear(0f, earlySurface.FogFloorDensity, 1e-6f, "T+10s surface has zero ash fog floor");
            TestRunner.AssertNear(0f, earlySurface.FogBlend, 1e-5f, "T+10s surface has zero ash fog blend");
            TestRunner.AssertNear(0f, earlyAirburst.FogFloorDensity, 1e-6f, "T+4.5s airburst has zero ash fog floor");
            TestRunner.AssertNear(1f, earlyAirburst.FogScale, 1e-5f, "T+4.5s airburst has identity fog scale");
            TestRunner.AssertNear(0f, earlyAirburst.AshDark01, 1e-5f, "T+4.5s airburst has zero ash dark");

            // At T+120s, a 4 km airburst produces noticeably cleaner air than a surface crater burst.
            Sa74AtmosphereSample surface120 = Sa74AtmosphereModel.Evaluate(120f, 74000f, 0f, 200f, false, 0f);
            Sa74AtmosphereSample airburst120 = Sa74AtmosphereModel.Evaluate(120f, 74000f, 0f, 200f, false, 4000f);
            TestRunner.Assert(Sa74AtmosphereModel.AirburstCleanFactor(4000f, 74000f) > 0.95f, "4 km 74 Mt burst recognized as clean airburst");
            TestRunner.AssertNear(0f, Sa74AtmosphereModel.AirburstCleanFactor(0f, 74000f), 1e-5f, "surface burst clean factor 0");
            TestRunner.Assert(airburst120.FogFloorDensity < surface120.FogFloorDensity * 0.55f,
                $"4 km airburst fog floor cleaner than surface ({airburst120.FogFloorDensity:F6} < {surface120.FogFloorDensity:F6})");
            TestRunner.Assert(airburst120.AshDark01 < surface120.AshDark01 * 0.75f,
                $"4 km airburst ash load cleaner than surface ({airburst120.AshDark01:F2} < {surface120.AshDark01:F2})");
        });

        TestRunner.Run("EarlyFireballContrast drives raking fireball illumination across opaque dip and steps down daylight ambient", () =>
        {
            Sa74AtmosphereModel.EarlyFireballContrast(0.45f, 74000f, 7500f, 0f, false, out float dipDrive, out float dipSun, out float dipAmb);
            Sa74AtmosphereModel.EarlyFireballContrast(4.5f, 74000f, 18000f, 0f, false, out float p2Drive, out float p2Sun, out float p2Amb);
            Sa74AtmosphereModel.EarlyFireballContrast(30f, 74000f, 7500f, 0f, false, out float lateDrive, out float lateSun, out float lateAmb);
            Sa74AtmosphereModel.EarlyFireballContrast(0.45f, 74000f, 7500f, 0f, true, out float redDrive, out float _, out float _);
            TestRunner.Assert(dipDrive > 0.40f, $"T+0.45s opaque dip keeps raking fireball light active ({dipDrive:F2})");
            TestRunner.Assert(dipSun < 0.75f && dipAmb < 0.80f, $"T+0.45s steps down competing sun ({dipSun:F2}) & ambient ({dipAmb:F2})");
            TestRunner.Assert(p2Drive > 0.35f && p2Sun < 0.80f && p2Amb < 0.82f, $"T+4.5s Peak 2 drives dramatic contrast ({p2Drive:F2})");
            TestRunner.AssertNear(0f, lateDrive, 1e-5f, "T+30s early contrast cleanly finishes");
            TestRunner.AssertNear(1f, lateSun, 1e-5f, "T+30s early sun yield back to 1");
            TestRunner.AssertNear(1f, lateAmb, 1e-5f, "T+30s early ambient yield back to 1");
            TestRunner.Assert(redDrive < dipDrive * 0.45f, $"ReducedFlashes curbs early fireball contrast ({redDrive:F2})");
        });

        TestRunner.Run("AltitudeFogFloor chokes low altitude while thinning cleanly at cruise altitude and capping humid-map fog", () =>
        {
            float ground = Sa74AtmosphereModel.AltitudeFogFloor(0.9f, 0.8f, 100f);
            float mid = Sa74AtmosphereModel.AltitudeFogFloor(0.9f, 0.8f, 3500f);
            float high = Sa74AtmosphereModel.AltitudeFogFloor(0.9f, 0.8f, 12000f);
            TestRunner.Assert(ground >= 0.00020f && ground <= 0.00030f, $"low-altitude ash haze apocalyptic yet crater-legible ({ground:F6})");
            TestRunner.Assert(mid < ground * 0.65f, $"mid-altitude thins cleanly ({mid:F6} < {ground:F6})");
            TestRunner.Assert(high < mid * 0.55f && high > 0.00004f, $"high-altitude retains clear anvil silhouettes ({high:F6})");
            TestRunner.AssertNear(0f, Sa74AtmosphereModel.AltitudeFogFloor(0f, 0f, 100f), 1e-6f, "zero ash/firestorm gives zero fog floor");

            // Cloudy/humid map (baseFog=0.00022) must never multiply by FogScale=5.6 into an opaque 0.0012 wall hiding the crater.
            float cloudyCapped = Sa74AtmosphereModel.CappedAftermathFogDensity(0.00022f, 5.6f, ground);
            TestRunner.Assert(cloudyCapped >= ground && cloudyCapped <= 0.00035f, $"cloudy map aftermath fog stays capped ({cloudyCapped:F6})");
            float clearLifted = Sa74AtmosphereModel.CappedAftermathFogDensity(0.000015f, 4.5f, ground);
            TestRunner.AssertNear(ground, clearLifted, 1e-6f, "clear map lifts cleanly to altitude fog floor");
            float stormPreserved = Sa74AtmosphereModel.CappedAftermathFogDensity(0.00050f, 3.0f, ground);
            TestRunner.AssertNear(0.00050f, stormPreserved, 1e-6f, "heavier existing storm fog is never thinned");
        });

        TestRunner.Run("BalancedIrisStopEv prevents double stop-down when ExposureController is already dark", () =>
        {
            float fullDay = Sa74AtmosphereModel.BalancedIrisStopEv(1f, 0f, 0f, false);
            float alreadyStopped = Sa74AtmosphereModel.BalancedIrisStopEv(1f, 0f, -2.2f, false);
            float night = Sa74AtmosphereModel.BalancedIrisStopEv(1f, 1f, 0f, false);
            float reduced = Sa74AtmosphereModel.BalancedIrisStopEv(1f, 0f, 0f, true);
            TestRunner.Assert(fullDay < -1.5f && fullDay > -2.1f, $"daytime iris stop strong without pitch-black crush ({fullDay:F2})");
            TestRunner.Assert(alreadyStopped > fullDay * 0.5f, $"backs off cleanly when native auto-exposure already stopped ({alreadyStopped:F2})");
            TestRunner.Assert(night > fullDay * 0.45f, $"night eases stop-down ({night:F2})");
            TestRunner.Assert(reduced > fullDay * 0.40f, $"ReducedFlashes caps iris stop ({reduced:F2})");
            TestRunner.AssertNear(0f, Sa74AtmosphereModel.BalancedIrisStopEv(float.NaN, 0f, 0f, false), 1e-5f, "NaN thermal stop is 0");
        });

        TestRunner.Run("Sa74ClearanceCurve caps ring radius and relaxes organically into nuclear winter overcast", () =>
        {
            Sa74ClearanceCurve.Evaluate(25f, 74000f, 22000f, out float rEarly, out float sEarly, out float eEarly);
            Sa74ClearanceCurve.Evaluate(400f, 74000f, 150000f, out float rLate, out float sLate, out float eLate);
            TestRunner.AssertNear(22000f, rEarly, 1f, "early clearance tracks shock front");
            TestRunner.Assert(sEarly >= 0.80f && sEarly <= 0.96f, $"early clearance punch strong ({sEarly:F2})");
            TestRunner.Assert(eEarly >= rEarly * 0.35f, $"early rim wide enough for ragged organic edge ({eEarly:F0} m)");
            TestRunner.Assert(rLate <= 48000f, $"late hole capped below full map ({rLate:F0} m)");
            TestRunner.Assert(sLate < 0.40f && sLate >= 0.20f, $"late hole relaxes back into ash overcast ({sLate:F2})");
            TestRunner.Assert(eLate >= rLate * 0.50f, $"late rim widens softly ({eLate:F0} m)");
        });

        TestRunner.Run("Sa74BlackoutModel pulses EMP locally, cascades outward behind shock, and resolves instantly for late joiners", () =>
        {
            TestRunner.AssertNear(0f, Sa74BlackoutModel.GridDeadness01(0f, 1f), 1e-5f, "T=0 grid alive");
            TestRunner.AssertNear(1f, Sa74BlackoutModel.GridDeadness01(15f, 1f), 1e-5f, "T+15s grid dead");

            // Near GZ (inside EMP radius): dead after 1.35 s regardless of seed.
            for (int seed = 1; seed <= 20; seed++)
                TestRunner.Assert(!Sa74BlackoutModel.IsGridLit(8000f, 1200f, 1.5f, 1f, seed, false),
                    $"EMP zone entity {seed} dead by T+1.5s");

            // Far outer base (80 km): still lit at T+5s before shock/cascade arrives, dead for late joiner at T+40s.
            TestRunner.Assert(Sa74BlackoutModel.IsGridLit(80000f, 6000f, 5f, 1f, 77, false), "far base lit before shock/cascade");
            for (int seed = 1; seed <= 20; seed++)
                TestRunner.Assert(!Sa74BlackoutModel.IsGridLit(80000f, 120000f, 40f, 1f, seed, false),
                    $"late-joiner outer entity {seed} dead immediately at T+40s");

            // Deterministic: identical inputs produce identical output.
            bool a = Sa74BlackoutModel.IsGridLit(12000f, 900f, 0.55f, 1f, 42, false);
            bool b = Sa74BlackoutModel.IsGridLit(12000f, 900f, 0.55f, 1f, 42, false);
            TestRunner.AssertEqual(a, b, "blackout flicker deterministic");
        });

        TestRunner.Run("StemLightningPulse01 and FirestormFlicker stay bounded and respect ReducedFlashes", () =>
        {
            TestRunner.AssertNear(0f, Sa74AtmosphereModel.StemLightningPulse01(5f, 5f, 1f, 1u), 1e-5f, "no stem lightning before T+16s");
            TestRunner.AssertNear(0f, Sa74AtmosphereModel.StemLightningPulse01(400f, 400f, 1f, 1u), 1e-5f, "no stem lightning after T+280s");
            float peak = 0f;
            for (int i = 0; i < 600; i++)
            {
                float t = 25f + i * 0.1f;
                float p = Sa74AtmosphereModel.StemLightningPulse01(t, t, 1f, 1u);
                TestRunner.Assert(p >= 0f && p <= 1f, $"stem pulse bounded at t={t:F1}");
                if (p > peak) peak = p;
            }
            TestRunner.Assert(peak > 0.25f, $"stem lightning fires during mature dirty-thunderstorm window (peak={peak:F2})");
            TestRunner.AssertNear(1f, Sa74AtmosphereModel.FirestormFlicker(12.3f, true), 1e-5f, "ReducedFlashes disables firestorm flicker");
            float flick = Sa74AtmosphereModel.FirestormFlicker(12.3f, false);
            TestRunner.Assert(flick >= 0.84f && flick <= 1.16f, $"firestorm flicker stays in gentle range ({flick:F3})");
        });

        TestRunner.Run("NuclearAtmosphereState publishes cleanly and resets via Sa74ControlState.ResetForScene", () =>
        {
            NuclearAtmosphereState.Clear();
            int v0 = NuclearAtmosphereState.Version;
            TestRunner.Assert(!NuclearAtmosphereState.Active, "cleared state is inactive");
            NuclearAtmosphereState.Publish(new NuclearAtmosphereSnapshot(
                active: true, flash01: 0.7f, thermal01: 0.8f, ion01: 0.2f,
                firestorm01: 0.6f, ashDark01: 0.5f, winter01: 0.3f, night01: 0.1f,
                radiationStrength: 0.4f, localFallout: 0.25f, blackout01: 0.9f, fireballTempK: 5200f,
                primarySiteLocalPos: new Vector3(10f, 20f, 30f), primarySiteGlobalPos: new Vector3(100f, 20f, 300f),
                primaryFireballAltM: 2400f, primaryFireballRadiusM: 1200f, primarySiteAge: 45f,
                primaryYieldKt: 74000f, primaryYieldScale: 1f, primaryIsWaterBurst: false,
                stemLightning01: 0.55f, primaryFireballColor: new Color(1f, 0.7f, 0.3f, 1f),
                sunDim: 0.4f, sunTint: new Color(1f, 0.5f, 0.2f, 1f), ambientScale: 0.6f,
                fogDensity: 0.0003f, fogColor: new Color(0.4f, 0.3f, 0.25f, 1f),
                horizonGlowColor: new Color(1f, 0.35f, 0.1f, 1f), horizonGlowStrength: 0.75f,
                ashOvercast01: 0.65f, craterEmberGlow: 0.8f));
            TestRunner.Assert(NuclearAtmosphereState.Active, "published state is active");
            TestRunner.Assert(NuclearAtmosphereState.Version > v0, "version increments on publish");
            TestRunner.AssertNear(5200f, NuclearAtmosphereState.FireballTempK, 1e-3f, "FireballTempK round-trip");
            TestRunner.AssertNear(0.9f, NuclearAtmosphereState.Blackout01, 1e-5f, "Blackout01 round-trip");
            TestRunner.AssertNear(0.65f, NuclearAtmosphereState.AshOvercast01, 1e-5f, "AshOvercast01 round-trip");

            Sa74ControlState.ResetForScene();
            TestRunner.Assert(!NuclearAtmosphereState.Active, "ResetForScene clears NuclearAtmosphereState");
            TestRunner.AssertNear(1f, NuclearAtmosphereState.SunDim, 1e-5f, "ResetForScene restores SunDim=1");
        });

        TestRunner.EndSuite();
    }
}
