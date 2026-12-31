using System;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class Sa74DomainTests
{
    private static float TopOf(Sa74CloudSample c) => c.CapAltitude + c.CapHeight * 0.5f;

    public static void Run()
    {
        TestRunner.BeginSuite("15. SA-74N ICBM & H-Bomb Domain Math");

        TestRunner.Run("Sa74BlastShape legacy compat and BurstHeightMeters presets", () =>
        {
            float r = Sa74BlastShape.Radius(163840f, 81920f);
            TestRunner.Assert(Math.Abs(r - 90112f) < 0.1f, "Map radius must exceed half longest side");
            TestRunner.AssertEqual(4000f, Sa74BlastShape.BurstHeightMeters(0), "Airburst height");
            TestRunner.AssertEqual(1200f, Sa74BlastShape.BurstHeightMeters(1), "LowAirburst height");
            TestRunner.AssertEqual(0f, Sa74BlastShape.BurstHeightMeters(2), "Surface height");
            TestRunner.Assert(Math.Abs(Sa74BlastShape.FrontRadius(Sa74BlastShape.ArrivalSeconds(r), r) - r) < 0.1f, "Legacy arrival inverse");
        });

        TestRunner.Run("Sa74BlastShape yield-scaled FrontRadius is monotonic and ArrivalSeconds is accurate inverse", () =>
        {
            float[] yields = { 15000f, 50000f, 74000f };
            foreach (float y in yields)
            {
                float prev = 0f;
                for (float t = 0f; t <= 200f; t += 2f)
                {
                    float r = Sa74BlastShape.FrontRadius(t, y, 120000f);
                    TestRunner.Assert(r >= prev, $"FrontRadius monotonic at y={y}, t={t}");
                    prev = r;
                }
                foreach (float d in new[] { 2000f, 12000f, 35000f, 75000f })
                {
                    float arrival = Sa74BlastShape.ArrivalSeconds(d, y);
                    float back = Sa74BlastShape.FrontRadius(arrival, y, 200000f);
                    TestRunner.Assert(Math.Abs(back - d) < 1f, $"Arrival inverse mismatch at y={y}, d={d}: got {back}");
                }
            }
            TestRunner.Assert(Sa74BlastShape.FrontRadius(10f, 74000f, 200000f) > Sa74BlastShape.FrontRadius(10f, 15000f, 200000f),
                "Higher yield expands shock faster");
        });

        TestRunner.Run("Sa74BlastShape OverpressurePsi Mach-stem enhancement and ZoneRadii consistency", () =>
        {
            float air15 = Sa74BlastShape.OverpressurePsi(15000f, 74000f, 4000f);
            float surf15 = Sa74BlastShape.OverpressurePsi(15000f, 74000f, 0f);
            TestRunner.Assert(air15 > surf15 * 1.4f, $"Optimal airburst should exhibit Mach stem enhancement ({air15} vs {surf15})");

            Sa74BlastZones zones = Sa74BlastShape.ZoneRadii(74000f, 4000f);
            TestRunner.Assert(zones.FireballMax > 5000f && zones.FireballMax < 5800f, "74 Mt fireball ~5.4 km");
            TestRunner.Assert(zones.Severe20Psi < zones.Moderate5Psi && zones.Moderate5Psi < zones.Light1Psi,
                "Overpressure zone radii ordered 20psi < 5psi < 1psi");
            TestRunner.Assert(Math.Abs(Sa74BlastShape.OverpressurePsi(zones.Moderate5Psi, 74000f, 4000f) - 5f) < 0.05f,
                "ZoneRadii.Moderate5Psi matches OverpressurePsi == 5");
            TestRunner.Assert(zones.MachTriplePoint > 2000f, "Airburst has Mach triple point");
            TestRunner.AssertEqual(0f, Sa74BlastShape.ZoneRadii(74000f, 0f).MachTriplePoint, "Surface burst has no Mach triple point");
        });

        TestRunner.Run("Sa74Flash DoubleFlash Bhangmeter curve and IonHalo timing", () =>
        {
            TestRunner.AssertEqual(0f, Sa74Flash.DoubleFlash(-1f, 74000f), "Negative age gives 0");
            TestRunner.Assert(Sa74Flash.DoubleFlash(0.01f, 74000f) > 0.78f, "Prompt peak 1");
            TestRunner.Assert(Sa74Flash.DoubleFlash(0.18f, 74000f) < 0.15f, "Shock-opaque dip");
            TestRunner.Assert(Sa74Flash.DoubleFlash(8.7f, 74000f) > 0.8f, "74 Mt Peak 2 around 8.7s");
            TestRunner.Assert(Sa74Flash.DoubleFlash(2.9f, 15000f) > Sa74Flash.DoubleFlash(2.9f, 74000f),
                "15 Mt reaches Peak 2 earlier than 74 Mt");
            float peak74 = Sa74Flash.ThermalPeakSeconds(74000f);
            TestRunner.Assert(peak74 > 8.4f && peak74 < 9.0f, $"Tsar-class second maximum near 7-9 s (got {peak74})");
            float peak10 = Sa74Flash.ThermalPeakSeconds(10000f);
            TestRunner.Assert(peak10 > 2.9f && peak10 < 3.5f, $"Ivy Mike's second maximum came at 3-3.5 s (got {peak10})");
            float peak20 = Sa74Flash.ThermalPeakSeconds(20f);
            TestRunner.Assert(peak20 > 0.13f && peak20 < 0.17f, $"A 20 kt burst keeps Glasstone and Dolan's 0.15 s (got {peak20})");
            TestRunner.Assert(Sa74Flash.FireballRadiance(8.7f, 74000f) > 11f && Sa74Flash.FireballRadiance(8.7f, 74000f) < 20f,
                "The fireball is many times brighter than a sunlit cloud at its second maximum");
            TestRunner.Assert(Sa74Flash.FireballRadiance(90f, 74000f) < 2f, "The fireball is a dull glow by 90 s");
            TestRunner.Assert(Sa74Flash.DoubleFlash(120f, 74000f) < 0.005f, "Radiative cooling decay");
            TestRunner.Assert(Sa74Flash.IonHalo(0.05f) > 0.5f && Sa74Flash.IonHalo(0.45f) == 0f, "N2 IonHalo 0..0.45s");
            TestRunner.Assert(Sa74Flash.ThermalPulse(0.01f, 74000f) < 0.1f, "ThermalPulse leaves the prompt spike to Dazzle");
        });

        TestRunner.Run("Sa74Flash screen exposure: white-out, recovery, thermal glare, range", () =>
        {
            TestRunner.AssertEqual(0f, Sa74Flash.ExposureStops(-1f, 74000f, 40000f, 1f), "Negative age gives 0");
            TestRunner.AssertEqual(0f, Sa74Flash.ExposureStops(0.1f, 74000f, float.NaN, 1f), "Non-finite distance gives 0");
            TestRunner.AssertEqual(1f, Sa74Flash.Dazzle(0.1f), "Display stays pegged through the first 0.15 s");
            TestRunner.Assert(Math.Abs(Sa74Flash.Dazzle(0.70f) - (float)Math.Exp(-1.0)) < 1e-4f, "Dazzle recovers with a 0.55 s time constant");

            float whiteout = Sa74Flash.ExposureStops(0.05f, 74000f, 40000f, 1f);
            TestRunner.Assert(whiteout >= 6f, $"First pulse pegs the display at 40 km (got {whiteout} stops)");
            float away = Sa74Flash.ExposureStops(0.05f, 74000f, 40000f, -1f);
            TestRunner.Assert(away > 1f && away < whiteout * 0.4f, $"Looking away dims the flash but never hides it (got {away})");
            TestRunner.Assert(Sa74Flash.ExposureStops(2.0f, 74000f, 40000f, 1f) < whiteout * 0.2f, "Eye has recovered two seconds on");

            float glare = Sa74Flash.ExposureStops(8.7f, 74000f, 40000f, 1f);
            TestRunner.Assert(glare >= 0.6f && glare <= 1.2f, $"74 Mt thermal maximum glares about a stop at 40 km, not enough to hide the ball (got {glare})");
            TestRunner.Assert(Sa74Flash.ExposureStops(0.05f, 74000f, 150000f, 1f) > 0.8f, "First pulse still dazzles at 150 km");
            TestRunner.Assert(Sa74Flash.ExposureStops(120f, 74000f, 5000f, 1f) < 0.01f, "Flash is gone after two minutes");
        });

        TestRunner.Run("Sa74CloudKinematics 74 Mt stratospheric cap/anvil, Wilson dome, and Mach stem", () =>
        {
            Sa74CloudSample airEarly = Sa74CloudKinematics.Evaluate(8f, 74000f, 4000f);
            TestRunner.Assert(airEarly.WilsonAlpha > 0.3f && airEarly.WilsonRadius > 4000f, "Wilson dome active early");
            TestRunner.Assert(airEarly.MachAlpha > 0.1f && airEarly.MachHeight > 0f, "Airburst produces Mach stem");
            TestRunner.Assert(airEarly.StemBaseGap > 100f, "Early airburst has stem base gap");

            // Glasstone and Dolan's rise table scaled to 74 Mt: ~26 km at 1 min, ~40 km at 2 min, ~57 km at ~4 min.
            float oneMinTop = TopOf(Sa74CloudKinematics.Evaluate(60f, 74000f, 0f));
            float twoMinTop = TopOf(Sa74CloudKinematics.Evaluate(120f, 74000f, 0f));
            float fourMinTop = TopOf(Sa74CloudKinematics.Evaluate(240f, 74000f, 0f));
            TestRunner.Assert(oneMinTop >= 22000f && oneMinTop <= 30000f, $"74 Mt cloud top at 1 min, 22-30 km (got {oneMinTop})");
            TestRunner.Assert(twoMinTop >= 36000f && twoMinTop <= 46000f, $"74 Mt cloud top at 2 min, 36-46 km (got {twoMinTop})");
            TestRunner.Assert(fourMinTop >= 50000f && fourMinTop <= 62000f, $"74 Mt cloud top at 4 min, 50-62 km (got {fourMinTop})");

            // Open record: Tsar Bomba (50 Mt) topped out near 64 km under a ~95 km cap; Ivy Mike and Bravo (10-15 Mt) near 40 km.
            Sa74CloudSample mature = Sa74CloudKinematics.Evaluate(900f, 74000f, 0f);
            float capTop = TopOf(mature);
            TestRunner.Assert(capTop >= 62000f && capTop <= 72000f, $"74 Mt settled cap top should be 62-72 km (got {capTop})");
            TestRunner.Assert(mature.AnvilRadius >= 60000f && mature.AnvilRadius <= 70000f, $"74 Mt anvil spans about 130 km, radius 60-70 km (got {mature.AnvilRadius})");
            // Actual 74 Mt settled cap height is ~24,510 m under the flat-anvil curve, so 24 km is the realistic lower bound.
            TestRunner.Assert(mature.CapHeight >= 24000f && mature.CapHeight <= 34000f, $"74 Mt head is ~24.5 km thick (got {mature.CapHeight})");
            TestRunner.Assert(mature.StemRadius >= 6800f && mature.StemRadius <= 8000f, $"74 Mt stem radius 6.8-8 km (got {mature.StemRadius})");
            float anvilRatio = mature.AnvilRadius / mature.StemRadius;
            TestRunner.Assert(anvilRatio >= 7.5f && anvilRatio <= 12f, $"74 Mt anvil-to-stem ratio 7.5-12x (got {anvilRatio})");
            Sa74CloudSample twoMin = Sa74CloudKinematics.Evaluate(120f, 74000f, 0f);
            TestRunner.Assert(twoMin.CapHeight / (2f * twoMin.CapRadius) > 0.45f, "The head is still a tall bulb at 2 min, not a pancake");
            Sa74CloudSample breakaway = Sa74CloudKinematics.Evaluate(0.4f, 74000f, 0f);
            TestRunner.Assert(breakaway.FireballRadius > 2400f && breakaway.FireballRadius < 3000f,
                $"74 Mt fireball breaks away at 2.7 km after 0.4 s (got {breakaway.FireballRadius})");
            Sa74CloudSample peakFb = Sa74CloudKinematics.Evaluate(12f, 74000f, 0f);
            TestRunner.Assert(peakFb.FireballRadius >= 5200f && peakFb.FireballRadius <= 5450f,
                $"74 Mt fireball reaches its full ~5.4 km radius near thermal peak (got {peakFb.FireballRadius})");
            TestRunner.Assert(Sa74CloudKinematics.Evaluate(20f, 74000f, 0f).FireballRadius > 3800f, "The fireball is ~5 km at 20 s");
            Sa74CloudSample bravo = Sa74CloudKinematics.Evaluate(900f, 15000f, 0f);
            float bravoTop = bravo.CapAltitude + bravo.CapHeight * 0.5f;
            TestRunner.Assert(bravoTop >= 36000f && bravoTop <= 46000f, $"15 Mt top follows Bravo's ~40 km (got {bravoTop})");
            TestRunner.Assert(mature.PedestalHeight >= 2200f && mature.PedestalHeight <= 3400f, $"74 Mt base-surge pedestal height 2.2-3.4 km (got {mature.PedestalHeight})");
            TestRunner.Assert(mature.PedestalRadius >= 9000f && mature.PedestalRadius <= 12000f, $"74 Mt base-surge pedestal radius 9-12 km (got {mature.PedestalRadius})");
            TestRunner.Assert(mature.OvershootHeight > 3500f && mature.OvershootRadius > 3000f && mature.OvershootRadius < mature.CapRadius,
                "Distinct central overshooting dome atop cap");
            TestRunner.AssertEqual(0f, mature.StemBaseGap, "Surface burst has zero stem gap");
            TestRunner.AssertEqual(0f, mature.MachAlpha, "Surface burst has zero Mach stem wall");
            TestRunner.Assert(mature.RollTurns > airEarly.RollTurns, "Toroidal RollTurns advances over time");

            Sa74CloudSample surf25 = Sa74CloudKinematics.Evaluate(25f, 74000f, 0f);
            TestRunner.Assert(surf25.CapRadius > surf25.FireballRadius * 1.15f,
                $"At t=25s CapRadius must widen well past FireballRadius ({surf25.CapRadius} vs {surf25.FireballRadius})");
            TestRunner.Assert(surf25.PedestalHeight >= 2200f, $"At t=25s pedestal already bridges base ({surf25.PedestalHeight})");

            Sa74CloudSample air15 = Sa74CloudKinematics.Evaluate(15f, 74000f, 4000f);
            TestRunner.Assert(air15.CapRadius > air15.FireballRadius && air15.StemBaseGap < 1000f && air15.PedestalHeight >= 2000f,
                $"Airburst t=15s cap/stem/pedestal bridge ground to cap (cap={air15.CapRadius}, fb={air15.FireballRadius}, gap={air15.StemBaseGap}, ped={air15.PedestalHeight})");

            Sa74CloudSample airMid = Sa74CloudKinematics.Evaluate(50f, 74000f, 4000f);
            Sa74CloudSample airLate = Sa74CloudKinematics.Evaluate(240f, 74000f, 4000f);
            TestRunner.Assert(airMid.StemBaseGap < 50f && airLate.StemBaseGap < 50f,
                $"Airburst stem connects early and stays on the ground (mid={airMid.StemBaseGap}, late={airLate.StemBaseGap})");
        });

        TestRunner.Run("Sa74CraterMath excavation, central rebound, seabed and high-airburst preservation", () =>
        {
            float seabed = Sa74CraterMath.SurfaceHeight(-25f, 10f, 0f, 0.2f, 0.5f, 74000f, 0f, 42u);
            TestRunner.AssertEqual(-25f, seabed, "Seabed stays untouched");

            float highAir = Sa74CraterMath.SurfaceHeight(50f, 50f, 0f, 0.2f, 0.5f, 74000f, 10000f, 42u);
            TestRunner.AssertEqual(50f, highAir, "High airburst (>1.8*fireballMax) leaves terrain untouched");

            float center = Sa74CraterMath.SurfaceHeight(800f, 800f, 0f, 0f, 0f, 74000f, 0f, 42u);
            float inner = Sa74CraterMath.SurfaceHeight(800f, 800f, 0f, 0.22f, 0f, 74000f, 0f, 42u);
            float rimA = Sa74CraterMath.SurfaceHeight(800f, 800f, 0f, 0.83f, 0.1f, 74000f, 0f, 42u);
            float rimB = Sa74CraterMath.SurfaceHeight(800f, 800f, 0f, 0.83f, 1.3f, 74000f, 0f, 42u);
            TestRunner.Assert(inner < 800f && center > inner, "Parabolic bowl with subtle central rebound peak");
            TestRunner.Assert(rimA > 800f && Math.Abs(rimA - rimB) > 0.1f, "Angular harmonic rim uplift and roughness");

            float shallowFloor = Sa74CraterMath.SurfaceHeight(150f, 150f, 0f, 0f, 0f, 74000f, 0f, 42u);
            TestRunner.Assert(Math.Abs(shallowFloor - 6f) < 0.01f, "Deep excavation clamps to seabed floor (seaY + 6)");
        });

        TestRunner.Run("Sa74Effects calibrated bombcalc/Glasstone validation and new models", () =>
        {
            // Overpressure cube-root scaling: 100 kt / 1 Mt / 20 Mt at 1.6 / 3.4 / 9.4 mi all ~3.4 psi.
            float op100 = Sa74BlastShape.OverpressurePsi(1.6f * 1609.344f, 100f, 0f);
            float op1m = Sa74BlastShape.OverpressurePsi(3.4f * 1609.344f, 1000f, 0f);
            float op20m = Sa74BlastShape.OverpressurePsi(9.4f * 1609.344f, 20000f, 0f);
            TestRunner.Assert(Math.Abs(op100 - 3.4f) <= 3.4f * 0.05f, $"100 kt surface @1.6 mi ~3.4 psi (got {op100})");
            TestRunner.Assert(Math.Abs(op1m - 3.4f) <= 3.4f * 0.05f, $"1 Mt surface @3.4 mi ~3.4 psi (got {op1m})");
            TestRunner.Assert(Math.Abs(op20m - 3.4f) <= 3.4f * 0.05f, $"20 Mt surface @9.4 mi ~3.4 psi (got {op20m})");

            // Fireball radius: calibrated to 20 Mt ~3.7 km, monotonic and >5 km at 74 Mt.
            float fb20 = Sa74BlastShape.FireballRadiusM(20000f);
            TestRunner.Assert(Math.Abs(fb20 - 3701f) <= 3701f * 0.15f, $"20 Mt fireball within 15% of 3701 m (got {fb20})");
            TestRunner.Assert(Sa74BlastShape.FireballRadiusM(74000f) > 5000f, "74 Mt fireball > 5 km");
            TestRunner.Assert(Sa74BlastShape.FireballRadiusM(15000f) < Sa74BlastShape.FireballRadiusM(50000f)
                && Sa74BlastShape.FireballRadiusM(50000f) < Sa74BlastShape.FireballRadiusM(74000f), "Fireball radius monotonic in yield");

            // Thermal fluence at 100 kt, 1.6 mi: air ~34 cal/cm2, surface ~24 cal/cm2 (bombcalc).
            float fluenceAir = Sa74Effects.ThermalFluenceCalCm2(1.6f * 1609.344f, 100f, 2000f);
            float fluenceSurf = Sa74Effects.ThermalFluenceCalCm2(1.6f * 1609.344f, 100f, 0f);
            TestRunner.Assert(Math.Abs(fluenceAir - 34f) <= 34f * 0.15f, $"100 kt @1.6 mi air fluence ~34 (got {fluenceAir})");
            TestRunner.Assert(Math.Abs(fluenceSurf - 24f) <= 24f * 0.15f, $"100 kt @1.6 mi surface fluence ~24 (got {fluenceSurf})");

            // Thermal radii: 100 kt air ~4.6 km; third-degree radii monotonic and >45/55 km for 50/74 Mt.
            float r3_100 = Sa74Effects.Thermal3rdDegreeRadiusM(100f, 2000f);
            TestRunner.Assert(Math.Abs(r3_100 - 4600f) <= 4600f * 0.15f, $"100 kt air third-degree radius ~4.6 km (got {r3_100})");
            float r3_15m = Sa74Effects.Thermal3rdDegreeRadiusM(15000f, 15000f);
            float r3_50m = Sa74Effects.Thermal3rdDegreeRadiusM(50000f, 15000f);
            float r3_74m = Sa74Effects.Thermal3rdDegreeRadiusM(74000f, 15000f);
            TestRunner.Assert(r3_15m < r3_50m && r3_50m < r3_74m, "Third-degree thermal radius monotonic 15<50<74 Mt");
            TestRunner.Assert(r3_50m > 45000f, $"50 Mt air third-degree radius > 45 km (got {r3_50m})");
            TestRunner.Assert(r3_74m > 55000f && r3_74m < 80000f, $"74 Mt air third-degree radius 55-80 km (got {r3_74m})");
            float r2_100 = Sa74Effects.ThermalSecondDegreeRadiusM(100f, 2000f);
            TestRunner.Assert(r2_100 > r3_100, "Second-degree radius exceeds third-degree radius at lower fluence");
            TestRunner.Assert(Math.Abs(Sa74Effects.ThermalRadiusM(100f, 2000f, 10f) - r3_100) < 0.01f, "Thermal radius at 10 cal/cm2 equals third-degree radius");

            // Crater profile: calibrated 20 Mt soil/rock dimensions, scaling, rock<soil, zero at high airburst.
            Sa74CraterProfile soil20 = Sa74Effects.CraterProfile(20000f, 0f);
            Sa74CraterProfile rock20 = Sa74Effects.CraterProfile(20000f, 0f, true);
            TestRunner.Assert(Math.Abs(soil20.DepthM - 257.5f) <= 257.5f * 0.10f, $"20 Mt soil crater depth ~257.5 m (got {soil20.DepthM})");
            TestRunner.Assert(Math.Abs(soil20.LipRadiusM - 1046f) <= 1046f * 0.10f, $"20 Mt soil lip radius ~1046 m (got {soil20.LipRadiusM})");
            TestRunner.Assert(Math.Abs(rock20.DepthM - 193f) <= 193f * 0.10f, $"20 Mt rock crater depth ~193 m (got {rock20.DepthM})");
            TestRunner.Assert(Math.Abs(rock20.LipRadiusM - 837f) <= 837f * 0.10f, $"20 Mt rock lip radius ~837 m (got {rock20.LipRadiusM})");
            TestRunner.Assert(rock20.DepthM < soil20.DepthM && rock20.LipRadiusM < soil20.LipRadiusM, "Rock crater smaller than soil");
            TestRunner.Assert(Math.Abs(soil20.ApparentRadiusM - 0.72f * soil20.LipRadiusM) < 0.5f, "Apparent radius is 0.72 of lip radius");
            TestRunner.Assert(Math.Abs(soil20.RimHeightM - 0.09f * soil20.DepthM) < 0.01f, "Rim height is 0.09 of depth");
            Sa74CraterProfile soil74 = Sa74Effects.CraterProfile(74000f, 0f);
            Sa74CraterProfile soil15 = Sa74Effects.CraterProfile(15000f, 0f);
            TestRunner.Assert(soil74.DepthM > soil15.DepthM && soil74.LipRadiusM > soil15.LipRadiusM, "Crater grows with yield");
            TestRunner.Assert(soil74.DepthM > 300f && soil74.LipRadiusM < 2000f, $"74 Mt crater depth >300 m and lip <2000 m ({soil74.DepthM}, {soil74.LipRadiusM})");
            Sa74CraterProfile highCrater = Sa74Effects.CraterProfile(74000f, 20000f);
            TestRunner.AssertEqual(0f, highCrater.DepthM, "High airburst has zero crater depth");
            TestRunner.AssertEqual(0f, highCrater.LipRadiusM, "High airburst has zero crater radius");
            foreach (float optYield in new[] { 74000f, 50f })
            {
                float optH = Sa74BlastShape.BurstHeightMeters(0, optYield);
                Sa74CraterProfile optCrater = Sa74Effects.CraterProfile(optYield, optH);
                Sa74BlastZones optZones = Sa74BlastShape.ZoneRadii(optYield, optH);
                TestRunner.AssertEqual(0f, optCrater.DepthM, $"Optimal {optYield} kt airburst has zero crater depth");
                TestRunner.AssertEqual(0f, optCrater.LipRadiusM, $"Optimal {optYield} kt airburst has zero crater radius");
                TestRunner.AssertEqual(0f, optZones.Crater, $"Optimal {optYield} kt airburst zone crater is zero (classified as airburst)");
                TestRunner.AssertEqual(200f, Sa74CraterMath.SurfaceHeight(200f, 200f, 0f, 0.2f, 0f, optYield, optH, 42u),
                    $"Optimal {optYield} kt airburst leaves terrain untouched");
            }
            Sa74CraterProfile airCrater = Sa74Effects.CraterProfile(74000f, 4000f);
            TestRunner.Assert(airCrater.DepthM > 0f && airCrater.DepthM < soil74.DepthM, "Airburst crater scaled down by contact factor");

            // Dynamic pressure via Rankine-Hugoniot: monotonic, ~0.6 psi at 5 psi OP, ~8 psi at 20 psi OP.
            float q5 = Sa74Effects.DynamicPressurePsi(5f);
            float q20 = Sa74Effects.DynamicPressurePsi(20f);
            TestRunner.AssertEqual(0f, Sa74Effects.DynamicPressurePsi(0f), "Zero overpressure gives zero dynamic pressure");
            TestRunner.AssertEqual(0f, Sa74Effects.DynamicPressurePsi(-3f), "Negative overpressure gives zero dynamic pressure");
            TestRunner.Assert(q5 >= 0.3f && q5 <= 1.2f, $"5 psi overpressure dynamic pressure 0.3-1.2 psi (got {q5})");
            TestRunner.Assert(q20 >= 4f && q20 <= 12f, $"20 psi overpressure dynamic pressure 4-12 psi (got {q20})");
            TestRunner.Assert(q20 < 20f, "Dynamic pressure below overpressure at 20 psi");
            float qPrev = 0f;
            for (float p = 1f; p <= 100f; p += 4f)
            {
                float q = Sa74Effects.DynamicPressurePsi(p);
                TestRunner.Assert(q > qPrev && float.IsFinite(q), $"Dynamic pressure monotonic finite at {p} psi");
                qPrev = q;
            }
            float qHuge = Sa74Effects.DynamicPressurePsi(1e30f);
            TestRunner.Assert(float.IsFinite(qHuge) && qHuge <= 100000f, "Huge overpressure stays finite and clamped");
            float opAt = Sa74BlastShape.OverpressurePsi(2000f, 15000f, 0f);
            TestRunner.Assert(Math.Abs(Sa74Effects.DynamicPressurePsi(2000f, 15000f, 0f) - Sa74Effects.DynamicPressurePsi(opAt)) < 1e-4f,
                "Distance overload matches overpressure overload");

            // Prompt radiation: low-yield Ground Zero fit plus NUKEMAP high-yield power law.
            float rad15 = Sa74Effects.PromptRadiation500RemRadiusM(15f);
            float rad1m = Sa74Effects.PromptRadiation500RemRadiusM(1000f);
            float rad15m = Sa74Effects.PromptRadiation500RemRadiusM(15000f);
            float rad50m = Sa74Effects.PromptRadiation500RemRadiusM(50000f);
            float rad74m = Sa74Effects.PromptRadiation500RemRadiusM(74000f);
            TestRunner.Assert(Math.Abs(rad15 - 990f) <= 990f * 0.15f, $"15 kt 500 rem radius ~990 m (got {rad15})");
            float highFit1m = 175.4f * (float)Math.Pow(1000.0, 0.315);
            TestRunner.Assert(rad1m > highFit1m && rad1m > 1700f && rad1m < 1900f,
                $"1 Mt low-yield fit dominates ({rad1m} vs high fit {highFit1m})");
            TestRunner.Assert(Math.Abs(rad15m - 3600f) <= 3600f * 0.10f, $"15 Mt 500 rem radius ~3.6 km (got {rad15m})");
            TestRunner.Assert(Math.Abs(rad50m - 5100f) <= 5100f * 0.10f, $"50 Mt 500 rem radius ~5.1 km (got {rad50m})");
            TestRunner.Assert(Math.Abs(rad74m - 6000f) <= 6000f * 0.06f, $"74 Mt 500 rem radius ~6.0 km (got {rad74m})");
            TestRunner.Assert(rad15 < rad15m && rad15m < rad50m && rad50m < rad74m, "Prompt radiation radius monotonic 15 kt < 15 < 50 < 74 Mt");
            TestRunner.AssertFinite(Sa74Effects.PromptRadiation500RemRadiusM(float.NaN), "Prompt radiation invalid yield finite");
            TestRunner.AssertFinite(Sa74Effects.PromptRadiation500RemRadiusM(float.PositiveInfinity), "Prompt radiation infinite yield finite");

            // Way-Wigner fallout decay ratios (2 h reference -> 10 h, 3 d, 30 d).
            float decay2h = Sa74Effects.FalloutDecayFactor(2f);
            float rel10h = Sa74Effects.FalloutDecayFactor(10f) / decay2h;
            float rel3d = Sa74Effects.FalloutDecayFactor(72f) / decay2h;
            float rel30d = Sa74Effects.FalloutDecayFactor(720f) / decay2h;
            TestRunner.Assert(Math.Abs(rel10h - 0.14f) <= 0.03f, $"Fallout 10 h / 2 h ~0.14 (got {rel10h})");
            TestRunner.Assert(Math.Abs(rel3d - 0.013f) <= 0.004f, $"Fallout 3 d / 2 h ~0.013 (got {rel3d})");
            TestRunner.Assert(Math.Abs(rel30d - 0.0008f) <= 0.0005f, $"Fallout 30 d / 2 h ~0.0008 (got {rel30d})");
            TestRunner.Assert(Math.Abs(Sa74Effects.FalloutDecayFactor(1f) - 1f) < 1e-4f, "Fallout decay normalized to 1 at 1 h");
            TestRunner.AssertEqual(0f, Sa74Effects.FalloutDecayFactor(float.NaN), "Invalid fallout hours gives 0");

            // Winter intensity scales with cube-root yield and ramps with age.
            float winter74 = Sa74Effects.WinterIntensity(1200f, 74000f);
            TestRunner.Assert(Math.Abs(winter74 - 1f) < 1e-3f, $"74 Mt winter intensity reaches 1 at 1200 s (got {winter74})");
            TestRunner.Assert(Sa74Effects.WinterIntensity(1200f, 15000f) < 0.7f, "15 Mt winter intensity below 0.7");
            TestRunner.Assert(Sa74Effects.WinterIntensity(300f, 74000f) < Sa74Effects.WinterIntensity(700f, 74000f)
                && Sa74Effects.WinterIntensity(700f, 74000f) < Sa74Effects.WinterIntensity(1200f, 74000f), "Winter intensity monotonic in age");
            TestRunner.AssertEqual(0f, Sa74Effects.WinterIntensity(float.NaN, 74000f), "Invalid winter age gives 0");
            TestRunner.AssertEqual(0f, Sa74Effects.WinterIntensity(1200f, float.NaN), "Invalid winter yield gives 0");
            TestRunner.AssertEqual(0f, Sa74Effects.WinterIntensity(1200f, -5f), "Negative winter yield gives 0");

            // Burst heights scale as cube root of yield and order airburst > low airburst > surface.
            float bhAir15 = Sa74BlastShape.BurstHeightMeters(0, 15000f);
            float bhAir50 = Sa74BlastShape.BurstHeightMeters(0, 50000f);
            float bhAir74 = Sa74BlastShape.BurstHeightMeters(0, 74000f);
            float bhLow15 = Sa74BlastShape.BurstHeightMeters(1, 15000f);
            float bhLow50 = Sa74BlastShape.BurstHeightMeters(1, 50000f);
            float bhLow74 = Sa74BlastShape.BurstHeightMeters(1, 74000f);
            TestRunner.Assert(bhAir15 < bhAir50 && bhAir50 < bhAir74, "Airburst height monotonic 15<50<74 Mt");
            TestRunner.Assert(bhLow15 < bhLow50 && bhLow50 < bhLow74, "Low airburst height monotonic 15<50<74 Mt");
            TestRunner.Assert(bhAir74 > bhLow74 && bhLow74 > Sa74BlastShape.BurstHeightMeters(2, 74000f), "Airburst > low airburst > surface");
            TestRunner.Assert(Math.Abs(bhAir15 - 5423f) <= 5423f * 0.05f, $"15 Mt airburst height ~5423 m (got {bhAir15})");
            TestRunner.Assert(Math.Abs(bhAir74 - 9231f) <= 9231f * 0.05f, $"74 Mt airburst height ~9231 m (got {bhAir74})");
            TestRunner.Assert(Math.Abs(bhLow74 - 2518f) <= 2518f * 0.05f, $"74 Mt low airburst height ~2518 m (got {bhLow74})");
            TestRunner.Assert(Math.Abs(Sa74BlastShape.OptimalBurstHeightM(74000f) - bhAir74) < 0.01f, "OptimalBurstHeightM matches airburst preset");
            TestRunner.AssertEqual(0f, Sa74BlastShape.BurstHeightMeters((byte)7, 74000f), "Invalid burst mode gives 0");
            TestRunner.AssertEqual(4000f, Sa74BlastShape.BurstHeightMeters(0), "Legacy one-arg airburst unchanged");
            TestRunner.AssertEqual(1200f, Sa74BlastShape.BurstHeightMeters(1), "Legacy one-arg low airburst unchanged");
            TestRunner.AssertEqual(0f, Sa74BlastShape.BurstHeightMeters(2), "Legacy one-arg surface unchanged");

            // Non-finite guards produce finite results.
            TestRunner.AssertFinite(Sa74BlastShape.OptimalBurstHeightM(float.NaN), "Optimal burst height finite");
            TestRunner.AssertFinite(Sa74BlastShape.FireballRadiusM(float.NaN), "Fireball radius finite");
            TestRunner.AssertFinite(Sa74Effects.Thermal3rdDegreeRadiusM(float.NaN, float.NaN), "Thermal radius finite");
            TestRunner.AssertEqual(0f, Sa74Effects.ThermalRadiusM(100f, 0f, float.NaN), "Invalid fluence gives 0 thermal radius");
            TestRunner.AssertEqual(0f, Sa74Effects.ThermalFluenceCalCm2(float.NaN, 100f, 0f), "Invalid distance gives 0 thermal fluence");
            TestRunner.AssertEqual(0f, Sa74Effects.DynamicPressurePsi(float.NaN), "Invalid overpressure gives 0 dynamic pressure");
            TestRunner.AssertFinite(Sa74Effects.CraterProfile(float.NaN, float.NaN).DepthM, "Invalid crater inputs finite");
        });

        TestRunner.Run("Sa74ExposureMath shock-arrival damage and fallout dose rate", () =>
        {
            float airBurst74 = Sa74BlastShape.OptimalBurstHeightM(74000f);
            foreach (float d in new[] { 0f, 500f, 1000f })
            {
                float ground = Sa74ExposureMath.DamageHealthMultiplier(d, 74000f, airBurst74, false);
                float air = Sa74ExposureMath.DamageHealthMultiplier(d, 74000f, airBurst74, true);
                TestRunner.Assert(ground > 1f, $"74 Mt airburst non-aircraft lethal at {d} m (got {ground})");
                TestRunner.Assert(air <= 0.78f + 1e-4f, $"Aircraft capped at 78% health loss at {d} m (got {air})");
                TestRunner.Assert(air > 0f && float.IsFinite(ground) && float.IsFinite(air), "Damage multipliers positive and finite");
            }

            Sa74BlastZones zones74 = Sa74BlastShape.ZoneRadii(74000f, airBurst74);
            float at5Psi = Sa74ExposureMath.DamageHealthMultiplier(zones74.Moderate5Psi, 74000f, airBurst74, true);
            TestRunner.Assert(at5Psi >= 0.4f && at5Psi <= 1.0f, $"5 psi radius aircraft multiplier 0.4-1.0 (got {at5Psi})");

            float prevGround = float.MaxValue, prevAir = float.MaxValue;
            for (float d = 0f; d <= 100000f; d += 1000f)
            {
                float ground = Sa74ExposureMath.DamageHealthMultiplier(d, 74000f, 0f, false);
                float air = Sa74ExposureMath.DamageHealthMultiplier(d, 74000f, 0f, true);
                TestRunner.Assert(ground <= prevGround + 1e-5f && air <= prevAir + 1e-5f,
                    $"Exposure damage non-increasing with distance at {d} m ({ground}, {air})");
                TestRunner.Assert(ground >= 0f && air >= 0f && float.IsFinite(ground) && float.IsFinite(air),
                    $"Exposure damage finite and non-negative at {d} m");
                prevGround = ground;
                prevAir = air;
            }

            TestRunner.AssertEqual(0f, Sa74ExposureMath.DamageHealthMultiplier(5000000f, 74000f, 0f, false), "Far distance ground gives 0");
            TestRunner.AssertEqual(0f, Sa74ExposureMath.DamageHealthMultiplier(5000000f, 74000f, 0f, true), "Far distance aircraft gives 0");
            TestRunner.AssertEqual(0f, Sa74ExposureMath.DamageHealthMultiplier(float.NaN, 74000f, 0f, false), "Non-finite distance gives 0");
            TestRunner.AssertEqual(0f, Sa74ExposureMath.DamageHealthMultiplier(-1f, 74000f, 0f, false), "Negative distance gives 0");

            float surf15 = Sa74ExposureMath.DamageHealthMultiplier(3000f, 15000f, 0f, false);
            float air15 = Sa74ExposureMath.DamageHealthMultiplier(3000f, 15000f, Sa74BlastShape.OptimalBurstHeightM(15000f), false);
            TestRunner.Assert(float.IsFinite(surf15) && surf15 >= 0f && float.IsFinite(air15) && air15 >= 0f,
                "Surface and airburst yield damage finite");
            float invalidYield = Sa74ExposureMath.DamageHealthMultiplier(3000f, float.NaN, 0f, false);
            TestRunner.Assert(float.IsFinite(invalidYield), "Invalid yield uses default and stays finite");
            float negativeHeight = Sa74ExposureMath.DamageHealthMultiplier(3000f, 15000f, -500f, false);
            float surfaceHeight = Sa74ExposureMath.DamageHealthMultiplier(3000f, 15000f, 0f, false);
            TestRunner.Assert(Math.Abs(negativeHeight - surfaceHeight) < 1e-4f, "Negative burst height clamps to surface");

            // Fallout dose rate from seconds since burst: Way-Wigner decay with 1 h reference.
            float dose1h = Sa74ExposureMath.FalloutDoseRateFactorFromSeconds(3600f);
            float dose2h = Sa74ExposureMath.FalloutDoseRateFactorFromSeconds(7200f);
            float dose10h = Sa74ExposureMath.FalloutDoseRateFactorFromSeconds(36000f);
            float dose3d = Sa74ExposureMath.FalloutDoseRateFactorFromSeconds(3f * 86400f);
            TestRunner.Assert(Math.Abs(dose1h - 1f) < 1e-4f, $"Fallout dose rate 1 h = 1 (got {dose1h})");
            TestRunner.Assert(dose2h < dose1h && dose10h < dose2h && dose3d < dose10h, "Fallout dose rate decays with time");
            float prev = float.MaxValue;
            for (float t = 0f; t <= 30f * 86400f; t += 6f * 3600f)
            {
                float dose = Sa74ExposureMath.FalloutDoseRateFactorFromSeconds(t);
                TestRunner.Assert(float.IsFinite(dose) && dose <= prev + 1e-6f, $"Fallout dose rate monotonic decreasing at {t} s");
                prev = dose;
            }
            TestRunner.Assert(float.IsFinite(Sa74ExposureMath.FalloutDoseRateFactorFromSeconds(-100f)), "Negative seconds clamped finite");
            TestRunner.AssertEqual(0f, Sa74ExposureMath.FalloutDoseRateFactorFromSeconds(float.NaN), "Non-finite seconds gives 0");
            TestRunner.AssertEqual(0f, Sa74ExposureMath.FalloutDoseRateFactorFromSeconds(float.PositiveInfinity), "Infinite seconds gives 0");
        });

        TestRunner.Run("Sa74Plume Exposure01 aligns downwind and attenuates crosswind/upwind", () =>
        {
            float downwind = Sa74Plume.Exposure01(18000f, 0f, 1f, 0f, 74000f, 300f);
            float upwind = Sa74Plume.Exposure01(-18000f, 0f, 1f, 0f, 74000f, 300f);
            float crosswind = Sa74Plume.Exposure01(18000f, 18000f, 1f, 0f, 74000f, 300f);
            TestRunner.Assert(downwind > 0.3f, $"Downwind exposure should be high (got {downwind})");
            TestRunner.Assert(downwind > upwind * 5f, "Downwind far exceeds upwind");
            TestRunner.Assert(downwind > crosswind * 3f, "Downwind far exceeds crosswind");
        });

        TestRunner.Run("Sa74Trajectory FullArc, Terminal, and Instant phases, apogee, and staging", () =>
        {
            var fullSpec = new Sa74TrajectorySpec(new Vec3(-75000f, 50f, 0f), new Vec3(0f, 20f, 0f), 0, 4000f, 74000f);
            Sa74TrajectorySample s0 = Sa74Trajectory.Evaluate(fullSpec, 0.5f);
            Sa74TrajectorySample s1 = Sa74Trajectory.Evaluate(fullSpec, 10f);
            Sa74TrajectorySample s2 = Sa74Trajectory.Evaluate(fullSpec, 36f);
            Sa74TrajectorySample sApogee = Sa74Trajectory.Evaluate(fullSpec, 52.5f);
            Sa74TrajectorySample sReentry = Sa74Trajectory.Evaluate(fullSpec, 76f);
            Sa74TrajectorySample sEnd = Sa74Trajectory.Evaluate(fullSpec, 85f);

            TestRunner.AssertEqual(Sa74IcbmPhase.ColdLaunch, s0.Phase, "ColdLaunch phase");
            TestRunner.Assert(!s0.Stage1Detached && s0.PlumeThrust01 == 0f, "Cold launch unlit before 1.1s");
            TestRunner.AssertEqual(Sa74IcbmPhase.Stage1Boost, s1.Phase, "Stage1Boost phase");
            TestRunner.AssertEqual(Sa74IcbmPhase.Stage2Ascent, s2.Phase, "Stage2Ascent phase");
            TestRunner.Assert(s2.Stage1Detached && s2.FairingDetached && !s2.Stage2Detached, "Stage 1 & fairing detached at 36s");
            TestRunner.Assert(sApogee.AltitudeM > 34000f && sApogee.AltitudeM < 38000f, $"Apogee ~36 km (got {sApogee.AltitudeM})");
            TestRunner.AssertEqual(Sa74IcbmPhase.TerminalReentry, sReentry.Phase, "TerminalReentry phase");
            TestRunner.Assert(sReentry.Stage3Detached && sReentry.PlasmaHeat01 > 0.2f, "Reentry plasma active");
            TestRunner.AssertEqual(Sa74IcbmPhase.Impact, sEnd.Phase, "Impact at 85s");
            TestRunner.Assert(Math.Abs(sEnd.Pos.Y - 4020f) < 1f && Math.Abs(sEnd.TimeToImpactS) < 0.01f, "Hits burst target");

            var termSpec = new Sa74TrajectorySpec(new Vec3(-32000f, 38000f, 0f), new Vec3(0f, 10f, 0f), 1, 0f, 74000f);
            Sa74TrajectorySample tStart = Sa74Trajectory.Evaluate(termSpec, 0f);
            Sa74TrajectorySample tEnd = Sa74Trajectory.Evaluate(termSpec, 22f);
            TestRunner.AssertEqual(Sa74IcbmPhase.TerminalReentry, tStart.Phase, "Terminal starts in reentry");
            TestRunner.Assert(Math.Abs(tStart.AltitudeM - 38000f) < 1f, "Terminal starts at 38 km");
            TestRunner.AssertEqual(Sa74IcbmPhase.Impact, tEnd.Phase, "Terminal impacts at 22s");

            var instSpec = new Sa74TrajectorySpec(new Vec3(0f, 0f, 0f), new Vec3(100f, 5f, 200f), 2, 1200f, 50000f);
            Sa74TrajectorySample inst = Sa74Trajectory.Evaluate(instSpec, 0f);
            TestRunner.AssertEqual(Sa74IcbmPhase.Impact, inst.Phase, "Instant mode impacts immediately");
            TestRunner.Assert(Math.Abs(inst.Pos.Y - 1205f) < 0.1f, "Instant mode preserves burst height");
        });

        TestRunner.Run("Sa74Trajectory Orbital climbs to orbit with staging and never reenters or impacts", () =>
        {
            const byte orbital = (byte)Sa74LaunchMode.Orbital;
            var spec = new Sa74TrajectorySpec(new Vec3(0f, 120f, 0f), new Vec3(Sa74Trajectory.OrbitalDownrangeM, 0f, 0f), orbital, 0f, 0f);
            TestRunner.AssertEqual(Sa74Trajectory.OrbitalDurationS, Sa74Trajectory.DurationSeconds(orbital), "Orbital duration");
            float prevAlt = float.MinValue, prevRange = float.MinValue;
            for (float t = 0f; t <= Sa74Trajectory.OrbitalDurationS + 5f; t += 0.25f)
            {
                Sa74TrajectorySample s = Sa74Trajectory.Evaluate(spec, t);
                TestRunner.Assert(s.AltitudeM >= prevAlt - 0.01f && s.Pos.X >= prevRange - 0.01f, $"Climbs and moves downrange monotonically (t={t})");
                TestRunner.Assert(s.PlasmaHeat01 == 0f && s.Phase != Sa74IcbmPhase.TerminalReentry && s.Phase != Sa74IcbmPhase.Impact, $"No reentry or impact (t={t})");
                TestRunner.Assert(s.Forward.Y > 0f, $"Always nose up (t={t})");
                prevAlt = s.AltitudeM; prevRange = s.Pos.X;
            }

            Sa74TrajectorySample pop = Sa74Trajectory.Evaluate(spec, 0.5f);
            Sa74TrajectorySample boost = Sa74Trajectory.Evaluate(spec, 30f);
            Sa74TrajectorySample staging = Sa74Trajectory.Evaluate(spec, Sa74Trajectory.OrbitalStage1SepS + 0.3f);
            Sa74TrajectorySample stage2 = Sa74Trajectory.Evaluate(spec, 80f);
            Sa74TrajectorySample upper = Sa74Trajectory.Evaluate(spec, 120f);
            Sa74TrajectorySample deployed = Sa74Trajectory.Evaluate(spec, 140f);
            Sa74TrajectorySample end = Sa74Trajectory.Evaluate(spec, Sa74Trajectory.OrbitalDurationS);

            TestRunner.AssertEqual(Sa74IcbmPhase.ColdLaunch, pop.Phase, "Silo ejection first");
            TestRunner.Assert(pop.PlumeThrust01 == 0f && pop.AltitudeM < 200f, "Unlit and low during ejection");
            TestRunner.Assert(boost.Phase == Sa74IcbmPhase.Stage1Boost && boost.PlumeThrust01 == 1f && !boost.Stage1Detached, "Stage 1 burning at 30 s");
            TestRunner.Assert(staging.Stage1Detached && staging.PlumeThrust01 == 0f && !staging.FairingDetached, "Coast gap at stage 1 separation");
            TestRunner.Assert(stage2.Phase == Sa74IcbmPhase.Stage2Ascent && stage2.FairingDetached && !stage2.Stage2Detached, "Stage 2 burning, fairing gone");
            TestRunner.Assert(upper.Phase == Sa74IcbmPhase.UpperStage && upper.Stage2Detached && upper.PlumeThrust01 == 1f && !upper.Stage3Detached, "Upper stage burning");
            TestRunner.Assert(deployed.Stage3Detached && deployed.PlumeThrust01 == 0f, "Payload separated after burnout");
            TestRunner.AssertEqual(Sa74IcbmPhase.Orbit, end.Phase, "Orbit at the end of the ascent");
            TestRunner.Assert(Math.Abs(end.AltitudeM - 118120f) < 1f && Math.Abs(end.Pos.X - Sa74Trajectory.OrbitalDownrangeM) < 1f, $"Insertion at 118 km over the target point (got {end.AltitudeM}, {end.Pos.X})");
            TestRunner.Assert(boost.AltitudeM > 6000f && boost.AltitudeM < 16000f, $"Gravity turn altitude at 30 s (got {boost.AltitudeM})");
        });

        TestRunner.Run("Sa74Look aftermath light: identity at rest, dimmer and redder with dust, eased at night", () =>
        {
            Sa74LookSample none = Sa74Look.Evaluate(0f, 0f, 0f);
            TestRunner.AssertEqual(1f, none.SunDim, "No aftermath leaves the sun alone");
            TestRunner.AssertEqual(1f, none.SunTintG, "No sun tint (green)");
            TestRunner.AssertEqual(1f, none.SunTintB, "No sun tint (blue)");
            TestRunner.AssertEqual(1f, none.AmbientScale, "No ambient change");
            TestRunner.AssertEqual(1f, none.FogScale, "No fog change");
            TestRunner.AssertEqual(0f, none.Saturation, "No saturation change");
            TestRunner.AssertEqual(0f, none.Contrast, "No contrast change");
            TestRunner.AssertEqual(0f, none.Temperature, "No white-balance shift");

            Sa74LookSample firestorm = Sa74Look.Evaluate(0.55f, 1f, 0f);
            Sa74LookSample winter = Sa74Look.Evaluate(1f, 0f, 0f);
            TestRunner.Assert(firestorm.SunDim > 0.3f && firestorm.SunDim < 0.6f, $"The firestorm dims the sun by about half (got {firestorm.SunDim})");
            TestRunner.Assert(winter.SunDim > 0.3f && winter.SunDim < 0.6f, $"Ash winter dims it about as much (got {winter.SunDim})");
            TestRunner.Assert(winter.SunTintB < winter.SunTintG && winter.SunTintG < 1f, "Dust takes the blue out of the sun before the green");
            TestRunner.Assert(firestorm.Temperature > 0f && winter.Temperature < 0f, "The firestorm grades warm, ash winter cool");
            TestRunner.Assert(winter.Saturation < firestorm.Saturation && winter.Saturation < -40f, "Ash winter is the most desaturated");
            TestRunner.Assert(firestorm.FogWarmth > winter.FogWarmth, "Only the firestorm warms the fog");
            TestRunner.Assert(winter.FogScale > 2.5f && firestorm.FogScale > 2.5f, "Both thicken the fog several times over");

            Sa74LookSample day = Sa74Look.Evaluate(1f, 1f, 0f);
            Sa74LookSample night = Sa74Look.Evaluate(1f, 1f, 1f);
            TestRunner.Assert(night.AmbientScale > day.AmbientScale && night.Contrast < day.Contrast, "A night mission stays playable: the grade eases");

            Sa74LookSample bad = Sa74Look.Evaluate(float.NaN, float.PositiveInfinity, float.NaN);
            TestRunner.AssertEqual(1f, bad.SunDim, "Non-finite input reads as no aftermath");

            for (float d = 0f; d <= 1.001f; d += 0.125f)
            {
                for (float f = 0f; f <= 1.001f; f += 0.125f)
                {
                    foreach (float n in new[] { 0f, 1f })
                    {
                        Sa74LookSample s = Sa74Look.Evaluate(d, f, n);
                        TestRunner.Assert(s.SunDim >= 0.2f && s.SunDim <= 1f, $"Sun dimming stays in 0.2..1 (d={d}, f={f})");
                        TestRunner.Assert(s.AmbientScale >= 0.499f && s.AmbientScale <= 1f, $"Ambient stays in 0.5..1 (d={d}, f={f}, n={n})");
                        TestRunner.Assert(s.SunTintB >= 0.4f && s.SunTintB <= s.SunTintG && s.SunTintG <= 1f, $"Sun tint stays ordered (d={d}, f={f})");
                        TestRunner.Assert(s.FogScale >= 1f && s.FogBlend >= 0f && s.FogBlend <= 1f, $"Fog only thickens (d={d}, f={f})");
                        TestRunner.Assert(s.ShadowCool >= 0f && s.ShadowCool <= 1f && s.HighlightWarm >= 0f && s.HighlightWarm <= 1f,
                            $"Split-tone strengths stay 0..1 (d={d}, f={f})");
                    }
                }
            }
        });

        TestRunner.Run("Sa74Ash fallout intensity, gusts and forward scatter", () =>
        {
            TestRunner.AssertEqual(0f, Sa74Ash.Intensity(0f, 1f, 0f), "Nothing falls before the ramp starts");
            TestRunner.Assert(Math.Abs(Sa74Ash.Intensity(1f, 1f, 0f) - 1f) < 1e-4f, "Full fall in the plume at ground zero");
            float thin = Sa74Ash.Intensity(1f, 0f, 400000f);
            TestRunner.Assert(thin > 0.29f && thin < 0.33f, $"Far from the plume it is a thin dusting that never quite stops (got {thin})");
            TestRunner.Assert(Sa74Ash.Intensity(1f, 0.8f, 50000f) > Sa74Ash.Intensity(1f, 0.2f, 50000f), "Heavier inside the plume");
            TestRunner.Assert(Sa74Ash.Intensity(1f, 0f, 5000f) > Sa74Ash.Intensity(1f, 0f, 90000f), "Heavier near ground zero");
            TestRunner.Assert(Sa74Ash.Intensity(0.5f, 0.5f, 30000f) < Sa74Ash.Intensity(1f, 0.5f, 30000f), "Follows the shared ramp");
            TestRunner.AssertEqual(0f, Sa74Ash.Intensity(float.NaN, 1f, 0f), "Non-finite input gives nothing");
            for (float t = 0f; t < 600f; t += 0.7f)
            {
                float gust = Sa74Ash.Gust(t);
                TestRunner.Assert(gust >= 0.8f - 1e-4f && gust <= 1f + 1e-4f, $"Gusts stay within 0.8..1 (t={t}, got {gust})");
            }
            TestRunner.Assert(Math.Abs(Sa74Ash.ForwardGain(-1f, 1f) - 1f) < 1e-4f, "No glow looking away from the sun");
            TestRunner.Assert(Math.Abs(Sa74Ash.ForwardGain(1f, 1f) - 2.8f) < 1e-3f, "Flakes glow 2.8x straight into the sun");
            TestRunner.Assert(Math.Abs(Sa74Ash.ForwardGain(1f, 0f) - 1f) < 1e-4f, "No glow when the sun is hidden");
        });

        TestRunner.Run("Sa74Ash flake sprites are soft shapes with a core, empty at the cell border", () =>
        {
            const int n = 48;
            for (int shape = 0; shape < Sa74Ash.FlakeShapes; shape++)
            {
                float sum = 0f, sumSq = 0f, peak = 0f, border = 0f, ring = 0f;
                int ringCount = 0;
                for (int y = 0; y < n; y++)
                {
                    for (int x = 0; x < n; x++)
                    {
                        float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f;
                        float a = Sa74Ash.FlakeAlpha(shape, u, v);
                        TestRunner.Assert(a >= 0f && a <= 1f, $"Alpha stays 0..1 (shape {shape}, u={u}, v={v}, got {a})");
                        sum += a;
                        sumSq += a * a;
                        peak = Math.Max(peak, a);
                        if (x == 0 || y == 0 || x == n - 1 || y == n - 1) border = Math.Max(border, a);
                        if (u * u + v * v > 0.85f * 0.85f) { ring += a; ringCount++; }
                    }
                }
                float mean = sum / (n * n);
                float spread = (float)Math.Sqrt(Math.Max(0f, sumSq / (n * n) - mean * mean));
                // A shape that leaves any alpha on the border draws its quad's edge, and a flat one draws a square: both were what a
                // Mathf.SmoothStep misused as a shader smoothstep gave (every cell a near-uniform 0.3..0.7).
                TestRunner.Assert(border < 0.003f, $"Shape {shape} is empty at the cell border (got {border})");
                TestRunner.Assert(ringCount > 0 && ring / ringCount < 0.03f, $"Shape {shape} is nearly empty in its outer ring (got {ring / Math.Max(1, ringCount)})");
                TestRunner.Assert(peak > 0.45f, $"Shape {shape} has a visible core (peak {peak})");
                TestRunner.Assert(mean > 0.06f && mean < 0.40f, $"Shape {shape} covers part of its cell, not all of it (mean {mean})");
                TestRunner.Assert(spread > 0.12f, $"Shape {shape} varies across its cell (spread {spread})");
            }
            TestRunner.AssertEqual(0f, Sa74Ash.FlakeAlpha(0, float.NaN, 0f), "Non-finite input gives nothing");
        });

        TestRunner.Run("NuclearCloudPlumes Publish, Clear, MaxPlumes cap, and HasYoungPlume", () =>
        {
            NuclearCloudPlumes.Clear();
            TestRunner.AssertEqual(0, NuclearCloudPlumes.Current.Length, "Cleared plumes empty");
            TestRunner.Assert(!NuclearCloudPlumes.HasYoungPlume, "Cleared plumes have no young plume");

            VolumetricMushroomPlume MakePlume(float age) => new VolumetricMushroomPlume(
                100f, 10f, -200f, age,
                22000f, 9500f, 7000f, 14000f,
                5000f, 4200f, 1950f, 0f,
                3000f, 8600f, 1.5f, 0.7f,
                6000f, 4500f, 4.0f, 1.0f,
                1f, 0f, 0f, 0f,
                0.5f, 0.2f, 1.0f);

            NuclearCloudPlumes.Publish(new[] { MakePlume(12f), MakePlume(80f) }, 7);
            TestRunner.AssertEqual(2, NuclearCloudPlumes.Current.Length, "Publish preserves active plume count");
            TestRunner.AssertEqual(7, NuclearCloudPlumes.Revision, "Publish records revision");
            TestRunner.Assert(NuclearCloudPlumes.HasYoungPlume, "Age 12s < 35s marks HasYoungPlume");

            NuclearCloudPlumes.Publish(new[] { MakePlume(35f), MakePlume(50f), MakePlume(90f), MakePlume(120f), MakePlume(150f) }, 8);
            TestRunner.AssertEqual(NuclearCloudPlumes.MaxPlumes, NuclearCloudPlumes.Current.Length, "Publish clamps to MaxPlumes = 4");
            TestRunner.Assert(!NuclearCloudPlumes.HasYoungPlume, "Ages >= 35s clear HasYoungPlume");

            NuclearCloudPlumes.Clear();
            TestRunner.AssertEqual(0, NuclearCloudPlumes.Current.Length, "Clear empties snapshot");
            TestRunner.AssertEqual(0, NuclearCloudPlumes.Revision, "Clear resets revision");
            TestRunner.Assert(!NuclearCloudPlumes.HasYoungPlume, "Clear resets HasYoungPlume");
        });

        TestRunner.Run("WeatherState.CloudVolume.IsActive delegate lifecycle", () =>
        {
            WeatherState.CloudVolume.Unbind();
            TestRunner.Assert(!WeatherState.CloudVolume.IsActive, "IsActive false when unbound");

            bool flag = false;
            WeatherState.CloudVolume.BindActive(() => flag);
            TestRunner.Assert(!WeatherState.CloudVolume.IsActive, "IsActive reflects false predicate");
            flag = true;
            TestRunner.Assert(WeatherState.CloudVolume.IsActive, "IsActive reflects true predicate");

            WeatherState.CloudVolume.Unbind();
            TestRunner.Assert(!WeatherState.CloudVolume.IsActive, "IsActive false after Unbind");

            WeatherState.CloudVolume.BindActive(() => true);
            TestRunner.Assert(WeatherState.CloudVolume.IsActive, "BindActive activates check");
            WeatherState.CloudVolume.Unbind();
            TestRunner.Assert(!WeatherState.CloudVolume.IsActive, "Unbind clears active check");
        });

        TestRunner.Run("Sa74ShockWaveMath HorizontalRingRadius and ShockRingAlpha", () =>
        {
            TestRunner.AssertEqual(0f, Sa74ShockWaveMath.HorizontalRingRadius(4000f, 4000f), "No ring before shock reaches layer");
            TestRunner.AssertEqual(0f, Sa74ShockWaveMath.HorizontalRingRadius(3000f, -4000f), "No ring below layer height");
            TestRunner.AssertEqual(0f, Sa74ShockWaveMath.HorizontalRingRadius(float.NaN, 100f), "Non-finite shock radius returns 0");
            TestRunner.AssertNear(3000f, Sa74ShockWaveMath.HorizontalRingRadius(5000f, 4000f), 1e-3f, "3-4-5 right triangle horizontal ring radius");
            TestRunner.AssertNear(5000f, Sa74ShockWaveMath.HorizontalRingRadius(5000f, 0f), 1e-3f, "Zero deltaHeight matches shock radius");

            TestRunner.AssertEqual(0f, Sa74ShockWaveMath.ShockRingAlpha(0f, 20000f, 2f, 20f), "Zero radius -> zero alpha");
            TestRunner.AssertEqual(0f, Sa74ShockWaveMath.ShockRingAlpha(5000f, 20000f, 0f, 20f), "Zero age -> zero alpha");
            float peak = Sa74ShockWaveMath.ShockRingAlpha(5000f, 20000f, 2f, 20f);
            TestRunner.Assert(peak > 0.9f && peak <= 1f, $"Active expanding ring peaks near 1 (got {peak})");
            TestRunner.AssertEqual(0f, Sa74ShockWaveMath.ShockRingAlpha(20000f, 20000f, 2f, 20f), "Ring fades to 0 at maxRadius");
            TestRunner.AssertEqual(0f, Sa74ShockWaveMath.ShockRingAlpha(5000f, 20000f, 20f, 20f), "Ring fades to 0 at fadeSeconds");
        });

        TestRunner.Run("Sa74Flash blackbody temperature, chromaticity, prompt minimum, and mesh crossfade mask", () =>
        {
            float tMin74 = Sa74Flash.PromptMinimumSeconds(74000f);
            float tPeak74 = Sa74Flash.ThermalPeakSeconds(74000f);
            float tMin15 = Sa74Flash.PromptMinimumSeconds(15000f);
            TestRunner.Assert(tMin74 > 0.7f && tMin74 < 1.3f && tMin74 < tPeak74 * 0.36f, $"74 Mt prompt minimum ~1 s (got {tMin74})");
            TestRunner.Assert(tMin15 < tMin74, "Lower yield reaches prompt minimum earlier");
            TestRunner.AssertFinite(Sa74Flash.PromptMinimumSeconds(float.NaN), "Non-finite yield prompt minimum finite");

            float temp0 = Sa74Flash.FireballTemperatureK(0f, 74000f);
            float tempDip = Sa74Flash.FireballTemperatureK(tMin74, 74000f);
            float tempPeak2 = Sa74Flash.FireballTemperatureK(tPeak74, 74000f);
            float tempLate = Sa74Flash.FireballTemperatureK(180f, 74000f);
            TestRunner.Assert(Math.Abs(temp0 - 9000f) < 1f, $"Actinic prompt peak ~9000 K (got {temp0})");
            TestRunner.Assert(Math.Abs(tempDip - 2800f) < 50f, $"Shock-opaque dip ~2800 K (got {tempDip})");
            TestRunner.Assert(Math.Abs(tempPeak2 - 7600f) < 50f, $"Peak 2 reheat ~7600 K (got {tempPeak2})");
            TestRunner.Assert(tempLate >= 1190f && tempLate <= 1300f, $"Late ember tail approaches ~1200 K (got {tempLate})");
            TestRunner.AssertEqual(0f, Sa74Flash.FireballTemperatureK(-1f, 74000f), "Negative age temperature is 0");
            TestRunner.AssertEqual(0f, Sa74Flash.FireballTemperatureK(float.NaN, 74000f), "NaN age temperature is 0");

            Vec3 actinic = Sa74Flash.BlackbodyRgb(9000f);
            Vec3 peak2 = Sa74Flash.BlackbodyRgb(6800f);
            Vec3 ember = Sa74Flash.BlackbodyRgb(1200f);
            TestRunner.Assert(actinic.Z > actinic.X && actinic.Z > 0.95f, $"9000 K actinic is blue-white (got {actinic})");
            TestRunner.Assert(peak2.X >= 0.95f && peak2.Y >= 0.90f && peak2.Z >= 0.80f, $"6800 K is blazing warm-white (got {peak2})");
            TestRunner.Assert(ember.X >= 0.95f && ember.Y < 0.20f && ember.Z < 0.05f, $"1200 K is deep ember red (got {ember})");
            TestRunner.AssertFinite(Sa74Flash.BlackbodyRgb(float.NaN).X, "NaN kelvin returns finite RGB");

            TestRunner.AssertEqual(1f, Sa74Flash.MeshFireballMask(1.0f, 74000f), "Hero mesh owns early fireball");
            float midMask = Sa74Flash.MeshFireballMask(5.0f, 74000f);
            TestRunner.Assert(midMask > 0.1f && midMask < 0.9f, $"Crossfade active at 5 s (got {midMask})");
            TestRunner.AssertEqual(0f, Sa74Flash.MeshFireballMask(7.0f, 74000f), "Mesh fully dissolved by 7 s");
            TestRunner.AssertEqual(0f, Sa74Flash.MeshFireballMask(-1f, 74000f), "Negative age mesh mask is 0");
        });

        TestRunner.Run("Sa74BlastShape PositivePhaseDurationSeconds, early anvil overhang, Wilson clearing, and StemLightningPulse", () =>
        {
            // Bombcalc anchor: 100 kt surface @ 1.6 mi -> ~1.70 s positive-phase duration.
            float pos100 = Sa74BlastShape.PositivePhaseDurationSeconds(1.6f * 1609.344f, 100f);
            TestRunner.Assert(Math.Abs(pos100 - 1.70f) <= 0.15f, $"100 kt @ 1.6 mi positive duration ~1.70 s (got {pos100})");
            float pos74Near = Sa74BlastShape.PositivePhaseDurationSeconds(5000f, 74000f);
            float pos74Far = Sa74BlastShape.PositivePhaseDurationSeconds(45000f, 74000f);
            float pos15Far = Sa74BlastShape.PositivePhaseDurationSeconds(45000f, 15000f);
            TestRunner.Assert(pos74Far > pos74Near && pos74Far > pos15Far, "Positive phase increases with distance and yield");
            TestRunner.Assert(Sa74BlastShape.PositivePhaseDurationSeconds(float.NaN, float.NaN) >= 0.25f, "Non-finite positive duration finite and positive");

            Sa74CloudSample twoMin = Sa74CloudKinematics.Evaluate(120f, 74000f, 0f);
            TestRunner.Assert(twoMin.AnvilRadius > twoMin.CapRadius * 1.35f, $"Stratospheric anvil boldly overhangs cap at 2 min ({twoMin.AnvilRadius} vs {twoMin.CapRadius})");
            TestRunner.Assert(twoMin.StemRadius >= 4800f, $"Stem is an imposing thick trunk by 2 min (got {twoMin.StemRadius})");
            TestRunner.AssertEqual(0f, Sa74CloudKinematics.Evaluate(11f, 74000f, 4000f).WilsonAlpha, "Wilson dome clears before 11 s at 74 Mt");

            TestRunner.AssertEqual(0f, Sa74CloudKinematics.StemLightningPulse(5f, 1u), "No stem lightning before 16 s");
            TestRunner.AssertEqual(0f, Sa74CloudKinematics.StemLightningPulse(300f, 1u), "No stem lightning after 280 s");
            float maxBolt = 0f;
            for (float t = 18f; t <= 160f; t += 0.05f)
            {
                float p = Sa74CloudKinematics.StemLightningPulse(t, 1u);
                TestRunner.Assert(p >= 0f && p <= 1f && float.IsFinite(p), $"Stem lightning pulse in 0..1 at t={t}");
                if (p > maxBolt) maxBolt = p;
            }
            TestRunner.Assert(maxBolt > 0.5f, $"Dirty-thunderstorm stem lightning fires crisp pulses (peak {maxBolt})");
        });

        TestRunner.EndSuite();
    }
}
