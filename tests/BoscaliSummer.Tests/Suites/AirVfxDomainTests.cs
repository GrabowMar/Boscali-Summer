using System;
using System.IO;
using BoscaliSummer.Core.Effects.Immersion;

namespace BoscaliSummer.Tests.Suites;

internal static class AirVfxDomainTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Air, Countermeasures & Minor Combat VFX (Flares, Engines, Wakes, Sparks)");

        TestRunner.Run("FlareVfxMath: flicker, ignition/burnout envelope, angular core floor and light ranking", () =>
        {
            for (int i = 0; i < 40; i++)
            {
                float flk = FlareVfxMath.IncandescentFlicker(i * 0.07f, 0.37f);
                TestRunner.Assert(flk >= 0.72f && flk <= 1.28f, $"flicker bounded ({flk})");
            }
            TestRunner.AssertFinite(FlareVfxMath.IncandescentFlicker(float.NaN, float.NaN), "NaN flicker guarded");

            float ignition = FlareVfxMath.BurnEnvelope(0.01f, 3.5f);
            float steady = FlareVfxMath.BurnEnvelope(1.2f, 2.3f);
            float dying = FlareVfxMath.BurnEnvelope(3.4f, 0.08f);
            float outBurn = FlareVfxMath.BurnEnvelope(4.0f, 0f);
            TestRunner.Assert(ignition > steady && steady > dying && dying > 0f, "ignition flash > steady > dying > 0");
            TestRunner.Assert(ignition <= 1.20f, "ignition spike restrained against tail blowout");
            TestRunner.AssertEqual(0f, outBurn, "burnt-out flare has zero envelope");

            float ejectClear = FlareVfxMath.DispenserClearance(0f, 0.35f);
            float midClear = FlareVfxMath.DispenserClearance(0.175f, 0.35f);
            float fullClear = FlareVfxMath.DispenserClearance(0.5f, 0.35f);
            TestRunner.Assert(ejectClear >= 0.24f && ejectClear < midClear && midClear < fullClear && fullClear <= 1.001f,
                "dispenser clearance ramps halo and point light smoothly after ejection");

            float nearCore = FlareVfxMath.CoreRadius(30f, 0.5f, 1f);
            float farCore = FlareVfxMath.CoreRadius(2000f, 0.5f, 1f);
            TestRunner.Assert(farCore > nearCore, "distant flare applies angular size floor");
            TestRunner.Assert(FlareVfxMath.CoreRadius(99999f, 0.5f, 1f) <= FlareVfxMath.MaxCoreMeters + 1e-3f, "core radius capped");
            TestRunner.Assert(FlareVfxMath.HaloRadius(nearCore, 1f) > nearCore * 2f, "halo larger than core");

            FlareVfxMath.CoreColor(1f, 1f, false, 0f, 0f, 0f, out float cr, out float cg, out float cb, out float ca);
            TestRunner.Assert(cr > cg && cg > cb && ca > 0.9f, "standard flare is warm-white/gold");

            FlareVfxMath.SmokeColor(0.2f, 0.9f, false, 0f, 0f, 0f, out float srHot, out float sgHot, out float sbHot, out _);
            FlareVfxMath.SmokeColor(0.2f, 0.0f, false, 0f, 0f, 0f, out float srCold, out float sgCold, out float sbCold, out _);
            TestRunner.Assert(srHot > srCold && srHot > sbHot, "thermal backlight warms fresh flare smoke even at night");

            int sparksOff = FlareVfxMath.SparkEmitCount(0f, 200f, 0.05f, 0f, out _);
            int sparksOn = FlareVfxMath.SparkEmitCount(1.0f, 200f, 0.05f, 0f, out float nextCarry);
            TestRunner.AssertEqual(0, sparksOff, "zero sparkScale emits no sparks");
            TestRunner.Assert(sparksOn >= 1 && nextCarry >= 0f && nextCarry < 1f, "positive sparkScale emits sparks with fractional carry");

            float frontNear = FlareVfxMath.LightPriorityScore(20f * 20f, 2f, true, 250f);
            float behindNear = FlareVfxMath.LightPriorityScore(20f * 20f, 2f, false, 250f);
            float frontFar = FlareVfxMath.LightPriorityScore(180f * 180f, 2f, true, 250f);
            float outRange = FlareVfxMath.LightPriorityScore(300f * 300f, 2f, true, 250f);
            TestRunner.Assert(frontNear > behindNear && frontNear > frontFar && frontFar > 0f, "light ranking prefers visible nearby flares");
            TestRunner.AssertEqual(0f, outRange, "out-of-range flare claims no light");
        });

        TestRunner.Run("EngineVfxMath: nozzle glow, Mach plume altitude expansion, ignition burst and vanilla attenuation", () =>
        {
            float smallNozzle = EngineVfxMath.EstimateNozzleRadius(45000f, 0f);
            float heavyNozzle = EngineVfxMath.EstimateNozzleRadius(190000f, 0f);
            TestRunner.Assert(heavyNozzle > smallNozzle && smallNozzle >= EngineVfxMath.MinNozzleRadiusM && heavyNozzle <= EngineVfxMath.MaxNozzleRadiusM,
                "thrust-based nozzle radius scales monotonically in bounds");
            TestRunner.AssertNear(0.52f, EngineVfxMath.EstimateNozzleRadius(50000f, 0.52f), 1e-4f, "measured nozzle extent preferred when valid");

            float idleGlow = EngineVfxMath.NozzleGlowLevel(0.25f, 0.1f, 0f);
            float dryMilGlow = EngineVfxMath.NozzleGlowLevel(0.95f, 0.90f, 0f);
            float fullAbGlow = EngineVfxMath.NozzleGlowLevel(1.0f, 1.0f, 1.0f);
            TestRunner.AssertEqual(0f, idleGlow, "idle engine has no nozzle glow");
            TestRunner.Assert(dryMilGlow > 0.25f && fullAbGlow > dryMilGlow, "dry mil glows softly, full AB glows brightest");

            float burstLit = EngineVfxMath.IgnitionBurstStep(0.02f, 0.25f, 0f, 0.016f);
            float burstDecayed = EngineVfxMath.IgnitionBurstStep(0.9f, 0.9f, burstLit, 0.25f);
            TestRunner.Assert(burstLit > 0.5f && burstDecayed < burstLit * 0.4f, "AB ignition triggers transient pop that decays smoothly");

            EngineVfxMath.PlumeDimensions(1f, 0.46f, 1.0f, 0f, 1f, out float slCoreR, out float slCoreL, out float slOutR, out float slOutL);
            EngineVfxMath.PlumeDimensions(1f, 0.46f, 0.28f, 0f, 1f, out float hiCoreR, out float hiCoreL, out float hiOutR, out float hiOutL);
            TestRunner.Assert(hiCoreR > slCoreR && hiOutR > slOutR && hiOutL > slOutL, "high-altitude low density expands supersonic exhaust plume");
            TestRunner.Assert(slOutR > slCoreR && slOutL > slCoreL, "outer shear sheath wraps inner Mach-diamond core");

            EngineVfxMath.PlumeColors(1f, 0f, 1f, 1f, out float cr, out float cg, out float cb, out float ca,
                out float or, out float og, out float ob, out float oa);
            TestRunner.Assert(ca >= 0.55f && ca <= 0.78f && oa >= 0.14f && oa <= 0.35f && or > og && og > ob,
                "full AB renders restrained crisp core + translucent amber shear sheath without bloom blowout");
            TestRunner.Assert(cr <= 1.22f && cg <= 1.22f && cb <= 1.22f && or <= 0.85f,
                "full AB HDR peak stays capped so URP bloom stays tight to the plume");
            TestRunner.Assert(cb > ob * 2f, "inner shock core runs hotter/bluer than amber outer sheath");

            EngineVfxMath.NozzleGlowColor(1f, 1f, out float gr, out float gg, out float gb);
            TestRunner.Assert(gr <= 1.45f && gr > gg && gg > gb, "AB inner nozzle glow stays warm and bloom-disciplined");

            EngineVfxMath.ClampVanillaNozzleGlow(24f, 12f, 6f, 2, out float vnr, out float vng, out float vnb);
            TestRunner.Assert(vnr <= 1.41f && vnr > vng && vng > vnb && vng > 0.65f,
                "vanilla nozzleGlowRenderer HDR emission is clamped while preserving chromaticity");
            EngineVfxMath.ClampVanillaNozzleGlow(24f, 12f, 6f, 0, out float t0r, out _, out _);
            TestRunner.AssertNear(24f, t0r, 1e-3f, "Performance tier leaves vanilla nozzle glow untouched");

            TestRunner.AssertNear(1f, EngineVfxMath.VanillaFlameMultiplier(1, 1f), 1e-4f, "Tier 0/1 keeps vanilla flame unattenuated");
            TestRunner.AssertNear(0f, EngineVfxMath.VanillaFlameMultiplier(2, 1f), 1e-4f, "Tier 2+ fully suppresses muddy vanilla pink rings near camera");
            TestRunner.AssertNear(1f, EngineVfxMath.VanillaFlameMultiplier(3, 0f), 1e-4f, "far LOD fades attenuation cleanly back to 1");
        });

        TestRunner.Run("SurfaceWakeMath & RunwaySurfaceMath: dust, rotor hover wash, coastal humidity floor and impact culling", () =>
        {
            TestRunner.AssertEqual(0f, SurfaceWakeMath.LowPassDustIntensity(30f, 5f, 10f), "slow flight makes no fast dust wake");
            TestRunner.Assert(SurfaceWakeMath.LowPassDustIntensity(180f, 8f, 12f) > 0.5f, "fast low pass kicks strong dust wake");
            TestRunner.AssertEqual(0f, SurfaceWakeMath.LowPassDustIntensity(200f, 80f, 10f), "high altitude makes no dust wake");

            float hoverLow = SurfaceWakeMath.HoverWashIntensity(5f, 2f, 7f, 0.95f, 0.8f);
            float hoverFast = SurfaceWakeMath.HoverWashIntensity(5f, 50f, 7f, 0.95f, 0.8f);
            float hoverHigh = SurfaceWakeMath.HoverWashIntensity(40f, 2f, 7f, 0.95f, 0.8f);
            float hoverOff = SurfaceWakeMath.HoverWashIntensity(5f, 2f, 7f, 0.1f, 0.8f);
            TestRunner.Assert(hoverLow > 0.5f, "hovering rotorcraft near ground kicks radial dust ring");
            TestRunner.AssertEqual(0f, hoverFast, "hover wash fades out at high forward speed");
            TestRunner.AssertEqual(0f, hoverHigh, "hover wash vanishes above rotor ground-effect ceiling");
            TestRunner.AssertEqual(0f, hoverOff, "unspun rotor produces zero hover dust");

            float clearLowHum = SurfaceWakeMath.EffectiveVapourHumidity(0.15f, 400f);
            float clearHighHum = SurfaceWakeMath.EffectiveVapourHumidity(0.15f, 9000f);
            TestRunner.Assert(VapourMath.CondensationGate(clearLowHum, 400f) > 0.35f,
                "coastal baseline humidity ensures clear-day low-altitude high-G turns condense visibly");
            TestRunner.Assert(clearLowHum > clearHighHum, "coastal humidity baseline tapers with altitude");
            TestRunner.AssertNear(0.85f, SurfaceWakeMath.EffectiveVapourHumidity(0.85f, 400f), 1e-4f, "storm humidity overrides coastal floor");

            TestRunner.Assert(SurfaceWakeMath.IsMajorExplosionName("NukeExplosion_20kt"), "nukes recognized as major explosions");
            TestRunner.Assert(SurfaceWakeMath.IsMajorExplosionName("FuelDepotBombBlast"), "bomb/fuel blasts recognized as major");
            TestRunner.Assert(!SurfaceWakeMath.IsMajorExplosionName("BulletHit_Armor"), "bullet impacts are minor");
            TestRunner.AssertEqual(0f, SurfaceWakeMath.ImpactCullRange(14000f, true), "major explosions never distance-culled");
            TestRunner.AssertNear(14000f, SurfaceWakeMath.ImpactCullRange(14000f, false), 1e-3f, "minor impacts obey profile cull range");

            TestRunner.Assert(SurfaceWakeMath.ArmorSparkCount(40f, 350f, 1f) >= 6, "near impact spawns crisp spark cluster");
            TestRunner.AssertEqual(0, SurfaceWakeMath.ArmorSparkCount(400f, 350f, 1f), "impact outside range spawns zero sparks");

            TestRunner.Assert(RunwaySurfaceMath.AdvanceWetness(0f, 1f, 15f) > 0.4f, "rain wets runway");
            TestRunner.Assert(RunwaySurfaceMath.SprayStrength(60f, 0.8f, 0.7f) > 0.3f, "fast wet roll throws spray");
            TestRunner.Assert(RunwaySurfaceMath.TouchdownIntensity(-3.5f, 55f) > 0.4f, "hard touchdown puffs tyre smoke");
        });

        TestRunner.Run("CockpitAtmosphereMath: in-cloud scatter, storm mood, MFD pop, visor mist/frost, and cloud vapour spike", () =>
        {
            // 1. Sunlit cloud immersion bathes cockpit in cool silver-white scatter (bounded <= 0.34).
            CockpitAtmosphereMath.EvaluateCockpitScatter(0.45f, 0.95f, 0.80f, 0.10f, 0f, 0.25f, 0.3f, 0f,
                out float cloudInt, out float cr, out float cg, out float cb, out float cloudGloom, out float cloudW);
            TestRunner.Assert(cloudInt >= 0.18f && cloudInt <= 0.34f && cb > cr && cloudW > 0.85f && cloudGloom < 0.2f,
                $"sunlit cloud bathes cockpit in bounded cool silver-white scatter (int={cloudInt:0.00}, rgb={cr:0.00}/{cg:0.00}/{cb:0.00})");

            // 2. Heavy dark storm suppresses bright white scatter and deepens overcast gloom so MFDs & lightning pop.
            CockpitAtmosphereMath.EvaluateCockpitScatter(0.35f, 0.65f, 0.85f, 0.95f, 0.85f, 0.05f, 0.1f, 0f,
                out float stormInt, out _, out _, out _, out float stormGloom, out _);
            TestRunner.Assert(stormGloom > 0.75f && stormInt < cloudInt * 0.45f,
                "dark storm cloud suppresses bright scatter and raises overcast gloom");
            TestRunner.Assert(CockpitAtmosphereMath.StormCloudBounceScale(0.8f, 0.9f) > 1.4f,
                "in-cloud storm droplets amplify cockpit lightning bounce");
            TestRunner.Assert(CockpitAtmosphereMath.AutoFloodLevel(0f, stormGloom) > 0.15f &&
                CockpitAtmosphereMath.AutoFloodLevel(0f, 0f) == 0f,
                "auto cockpit flood lifts subtly under dark storms without firing in clear daylight");

            // 3. Golden hour direct sun creates warm amber canopy bounce without over-brightening gauges.
            CockpitAtmosphereMath.EvaluateCockpitScatter(0.10f, 0.80f, 0f, 0f, 0f, 0.95f, 0.90f, 0f,
                out float goldInt, out float gr, out float gg, out float gb, out _, out float goldCloudW);
            TestRunner.Assert(goldInt >= 0.10f && goldInt <= 0.25f && gr > gg && gg > gb && goldCloudW < 0.05f,
                "golden-hour direct sun adds warm amber directional canopy bounce");

            // 4. MFD glow boosts meaningfully under storm gloom even during daytime ambient.
            float clearMfd = CockpitAtmosphereMath.MfdGlowBoost(0.85f, 0f, 0f);
            float stormMfd = CockpitAtmosphereMath.MfdGlowBoost(0.85f, stormGloom, 0.85f);
            TestRunner.Assert(stormMfd > clearMfd + 0.04f && stormMfd <= 1.15f,
                $"MFD glow pops under dark storm gloom (clear={clearMfd:0.000}, storm={stormMfd:0.000})");

            // 5. Peripheral visor mist/frost reacts to cloud moisture & cold high altitude, clears in sunlit dry air.
            float clearLowMist = CockpitAtmosphereMath.VisorAtmosphericMistTarget(0f, 0f, 18f, true, 300f, 200f);
            float inCloudMist = CockpitAtmosphereMath.VisorAtmosphericMistTarget(0.75f, 0.1f, 8f, true, 2200f, 220f);
            float highColdFrost = CockpitAtmosphereMath.VisorAtmosphericMistTarget(0.6f, 0f, -26f, true, 9500f, 260f);
            TestRunner.AssertEqual(0f, clearLowMist, "warm clear low-alt air adds zero visor mist");
            TestRunner.Assert(inCloudMist > 0.25f && inCloudMist <= 0.58f, "in-cloud flying forms peripheral visor mist");
            TestRunner.Assert(highColdFrost > inCloudMist && highColdFrost <= 0.58f, "cold high-altitude cloud adds bounded rim frost");
            float built = CockpitAtmosphereMath.StepAtmosphericMist(0f, inCloudMist, 1.5f, 0.1f);
            float clearedSun = CockpitAtmosphereMath.StepAtmosphericMist(built, 0f, 1.5f, 1f);
            float clearedShade = CockpitAtmosphereMath.StepAtmosphericMist(built, 0f, 1.5f, 0f);
            TestRunner.Assert(built > 0.1f && clearedSun < clearedShade && clearedShade < built,
                "visor mist accumulates smoothly and evaporates faster in bright sunlight");

            // 6. Visor optics shift reflect/tint between sunlit golden hour and storm clouds.
            CockpitAtmosphereMath.EvaluateVisorOptics(0.10f, 0.9f, 0.95f, 0f, 0f, 0.9f,
                out float sunRefl, out float sr2, out _, out float sb2);
            CockpitAtmosphereMath.EvaluateVisorOptics(0.35f, 0.2f, 0.05f, 0.8f, 0.85f, 0.6f,
                out float stormRefl, out float str, out _, out float stb);
            TestRunner.Assert(sunRefl > stormRefl && sr2 > sb2 && stb > str,
                "visor optics warm in golden sun and cool into slate in storm clouds");

            // 7. In-cloud vapour humidity saturates and lingers briefly on cloud breakout.
            float carryIn = CockpitAtmosphereMath.StepCloudHumidityCarry(0f, 0.55f, 0.016f);
            float carryOut1s = CockpitAtmosphereMath.StepCloudHumidityCarry(carryIn, 0f, 1.0f);
            float carryOut15s = CockpitAtmosphereMath.StepCloudHumidityCarry(carryIn, 0f, 15.0f);
            TestRunner.Assert(carryIn > 0.95f && carryOut1s > 0.55f && carryOut1s < carryIn && carryOut15s < 0.01f,
                "cloud moisture carry saturates on entry and lingers ~2.6 s after breakout");
            float breakoutHum = CockpitAtmosphereMath.InCloudVapourHumidity(0.18f, 0.20f, 0f, carryOut1s);
            TestRunner.Assert(breakoutHum > 0.55f && VapourMath.CondensationGate(breakoutHum, 2500f) > 0.55f,
                "cloud-breakout moisture carry spikes Vapour condensation gate in sunlight");
        });

        TestRunner.Run("Source hygiene: WorldFx zero per-frame ConfigEntry reads, FlareField preserves burnout, EngineVfxField MPB-only", () =>
        {
            string worldFx = File.ReadAllText(TestRepo.Path("src", "Core", "Effects", "Immersion", "WorldFx.cs"));
            int tickIdx = worldFx.IndexOf("public void Tick(", StringComparison.Ordinal);
            TestRunner.Assert(tickIdx > 0, "WorldFx.Tick found");
            string tickBody = worldFx.Substring(tickIdx);
            TestRunner.Assert(!tickBody.Contains(".Value"), "WorldFx.Tick reads zero ConfigEntry.Value properties per frame");

            string flareField = File.ReadAllText(TestRepo.Path("src", "Core", "Effects", "Immersion", "FlareField.cs"));
            TestRunner.Assert(!flareField.Contains("flarePs.Stop("), "FlareField keeps vanilla flareParticles.isPlaying true for burnout/ACMI/IRSource lifecycle");
            TestRunner.Assert(flareField.Contains("TryClaimPointLight"), "FlareField budgets dynamic point lights via FxFrame");
            TestRunner.Assert(flareField.Contains("ParticleSystemCullingMode.AlwaysSimulate"), "FlareField prevents off-screen Datum origin culling");

            string engineField = File.ReadAllText(TestRepo.Path("src", "Core", "Effects", "Immersion", "EngineVfxField.cs"));
            TestRunner.Assert(engineField.Contains("SetPropertyBlock"), "EngineVfxField drives renderers via MaterialPropertyBlock");
            TestRunner.Assert(engineField.Contains("ClampVanillaNozzleGlow"), "EngineVfxField clamps uncapped vanilla nozzleGlowRenderer HDR emission");
            TestRunner.Assert(engineField.Contains("BoscaliSummer.Fx.Thrust.thrust_shock_diamond.png"), "EngineVfxField reuses packed core-fx.bsa thrust textures (0 extra VRAM)");
            TestRunner.Assert(!engineField.Contains("renderer.material"), "EngineVfxField never clones renderer.material");

            string chaff = File.ReadAllText(TestRepo.Path("src", "Core", "Effects", "Fx", "ChaffVisuals.cs"));
            TestRunner.Assert(chaff.Contains("MaterialPool.GetOrCreate"), "ChaffVisuals shares pooled metallic foil material");

            string surfaceFx = File.ReadAllText(TestRepo.Path("src", "Core", "Effects", "Fx", "SurfaceFx.cs"));
            TestRunner.Assert(surfaceFx.Contains("HideFlags.HideAndDontSave"), "SurfaceFx procedural textures survive scene unloads");

            string combatMinor = File.ReadAllText(TestRepo.Path("src", "Core", "Effects", "Immersion", "CombatMinorFx.cs"));
            TestRunner.Assert(combatMinor.Contains("checkedOutIds.Remove("), "CombatMinorFx guards ObjectPool against double-release on reused BulletSim slots");

            string lightPoints = File.ReadAllText(TestRepo.Path("src", "Core", "Effects", "Immersion", "LightPointsAndCityLights.cs"));
            TestRunner.Assert(lightPoints.Contains("if (dotTexture != null) Object.Destroy(dotTexture);"), "LightPoints destroys procedural dotTexture on Release");

            string cockpitImm = File.ReadAllText(TestRepo.Path("src", "Core", "Effects", "Immersion", "CockpitImmersionService.cs"));
            int immTickIdx = cockpitImm.IndexOf("public void Tick(", StringComparison.Ordinal);
            TestRunner.Assert(immTickIdx > 0 && !cockpitImm.Substring(immTickIdx).Contains(".Value"),
                "CockpitImmersionService.Tick reads zero ConfigEntry.Value properties per frame");

            string cockpitPilot = File.ReadAllText(TestRepo.Path("src", "Core", "Effects", "Immersion", "CockpitPilot.cs"));
            int pilotTickIdx = cockpitPilot.IndexOf("internal void Tick(", StringComparison.Ordinal);
            TestRunner.Assert(pilotTickIdx > 0 && !cockpitPilot.Substring(pilotTickIdx).Contains(".Value"),
                "CockpitPilot.Tick and LateTick read zero ConfigEntry.Value properties per frame");
        });

        TestRunner.EndSuite();
    }
}
