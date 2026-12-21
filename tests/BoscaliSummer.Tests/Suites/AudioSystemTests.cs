using System;
using System.IO;
using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class AudioSystemTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("22. Missile Audio, Culling & Threat Compatibility");

        TestRunner.Run("AudioCullingRules never blocks active 3D loops (missiles, waking aircraft at 2100m, long-range FX)", () =>
        {
            TestRunner.AssertEqual(
                AudioPlayDecision.Block,
                AudioCullingRules.EvaluateSpatialPlay(enabled: false, exemptGameState: false, spatialBlend: 1f, hasCamera: true, isLoop: true, distSq: 100f, maxDistance: 1000f),
                "disabled AudioSource is blocked");

            // AI aircraft woken by DistantAudioCuller at AirWakeDist (2050m > 1500m) must be allowed to play its engine loop.
            TestRunner.AssertEqual(
                AudioPlayDecision.Allow,
                AudioCullingRules.EvaluateSpatialPlay(enabled: true, exemptGameState: false, spatialBlend: 1f, hasCamera: true, isLoop: true, distSq: 2050f * 2050f, maxDistance: 1200f),
                "waking aircraft loop at 2050m is allowed");

            // BVR missile launched at 6000m with maxDistance=1000m loop must start so it becomes audible on flyby.
            TestRunner.AssertEqual(
                AudioPlayDecision.Allow,
                AudioCullingRules.EvaluateSpatialPlay(enabled: true, exemptGameState: false, spatialBlend: 1f, hasCamera: true, isLoop: true, distSq: 6000f * 6000f, maxDistance: 1000f),
                "distant missile motor/flight loop at 6000m is allowed");

            // FiresRodDescent loop at 4000m (maxDistance=45000m) is allowed.
            TestRunner.AssertEqual(
                AudioPlayDecision.Allow,
                AudioCullingRules.EvaluateSpatialPlay(enabled: true, exemptGameState: false, spatialBlend: 0.82f, hasCamera: true, isLoop: true, distSq: 4000f * 4000f, maxDistance: 45000f),
                "FiresRodDescent loop at 4000m is allowed");
        });

        TestRunner.Run("AudioCullingRules allows 2D, near one-shots, in-range explosions, and exempts distant missile burns while culling distant gunfire", () =>
        {
            TestRunner.AssertEqual(
                AudioPlayDecision.Allow,
                AudioCullingRules.EvaluateSpatialPlay(enabled: true, exemptGameState: false, spatialBlend: 0f, hasCamera: true, isLoop: false, distSq: 25000f * 25000f, maxDistance: 500f),
                "2D cockpit/UI sound is always allowed");

            TestRunner.AssertEqual(
                AudioPlayDecision.Allow,
                AudioCullingRules.EvaluateSpatialPlay(enabled: true, exemptGameState: false, spatialBlend: 1f, hasCamera: true, isLoop: false, distSq: 1400f * 1400f, maxDistance: 500f),
                "3D one-shot within 1500m guard is allowed");

            TestRunner.AssertEqual(
                AudioPlayDecision.Allow,
                AudioCullingRules.EvaluateSpatialPlay(enabled: true, exemptGameState: false, spatialBlend: 1f, hasCamera: true, isLoop: false, distSq: 3300f * 3300f, maxDistance: 3000f),
                "long-range one-shot within 1.15x maxDistance (3450m) is allowed");

            // Beyond 1.15x maxDistance (e.g. 5000m vs maxDistance 3000m): blocks distant turret gunfire, allows sustained missile booster burns (VG_Apogee ASHM_Booster).
            TestRunner.AssertEqual(
                AudioPlayDecision.AllowIfMissile,
                AudioCullingRules.EvaluateSpatialPlay(enabled: true, exemptGameState: false, spatialBlend: 1f, hasCamera: true, isLoop: false, distSq: 5000f * 5000f, maxDistance: 3000f),
                "distant non-loop beyond maxDistance defers to missile exemption check");
        });

        TestRunner.Run("AudioCullingRules wakes only loops that were running, never a gun's firing loop", () =>
        {
            TestRunner.Assert(AudioCullingRules.ResumeOnWake(wasPlaying: true, playOnAwake: false, isWeapon: false), "running engine loop resumes");
            TestRunner.Assert(AudioCullingRules.ResumeOnWake(wasPlaying: false, playOnAwake: true, isWeapon: false), "play-on-awake ambience resumes");
            TestRunner.Assert(!AudioCullingRules.ResumeOnWake(wasPlaying: false, playOnAwake: false, isWeapon: false), "idle loop stays silent");
            TestRunner.Assert(!AudioCullingRules.ResumeOnWake(wasPlaying: false, playOnAwake: false, isWeapon: true), "idle gun stays silent");
            TestRunner.Assert(!AudioCullingRules.ResumeOnWake(wasPlaying: true, playOnAwake: false, isWeapon: true), "mid-burst gun is not restarted");
        });

        TestRunner.Run("MissileThreatRules maps custom seeker names to valid ThreatList keys and guards seekerMode 0", () =>
        {
            TestRunner.AssertEqual("IR", MissileThreatRules.ResolveFallbackSeekerKey("IIR"), "Imaging IR maps to IR");
            TestRunner.AssertEqual("IR", MissileThreatRules.ResolveFallbackSeekerKey("Dual-band Thermal"), "Thermal maps to IR");
            TestRunner.AssertEqual("Laser", MissileThreatRules.ResolveFallbackSeekerKey("Optical / Laser"), "Optical / Laser maps to Laser");
            TestRunner.AssertEqual("Laser", MissileThreatRules.ResolveFallbackSeekerKey("SALH"), "SALH maps to Laser");
            TestRunner.AssertEqual("Optical", MissileThreatRules.ResolveFallbackSeekerKey("EO/TV"), "EO/TV maps to Optical");
            TestRunner.AssertEqual("ARAD", MissileThreatRules.ResolveFallbackSeekerKey("Anti-Radiation"), "Anti-Radiation maps to ARAD");
            TestRunner.AssertEqual("SARH", MissileThreatRules.ResolveFallbackSeekerKey("Semi-Active Radar"), "Semi-Active maps to SARH");
            TestRunner.AssertEqual("ARH", MissileThreatRules.ResolveFallbackSeekerKey("CustomSeeker"), "Unknown seeker defaults to ARH");
            TestRunner.AssertEqual("ARH", MissileThreatRules.ResolveFallbackSeekerKey(""), "Empty seeker defaults to ARH");

            TestRunner.AssertEqual((byte)3, MissileThreatRules.NormalizeSeekerModeByte(0), "uninitialized seekerMode 0 normalizes to passive (3) to prevent alarmClips[-1]");
            TestRunner.AssertEqual((byte)1, MissileThreatRules.NormalizeSeekerModeByte(1), "activeLock (1) preserved");
            TestRunner.AssertEqual((byte)2, MissileThreatRules.NormalizeSeekerModeByte(2), "activeSearch (2) preserved");
            TestRunner.AssertEqual((byte)3, MissileThreatRules.NormalizeSeekerModeByte(3), "passive (3) preserved");
        });

        TestRunner.Run("Missile alarms are additive/preserved (MissileAlarmSoftPatch removed) and Wasp uses valid ThreatList seeker key", () =>
        {
            string immersionPatches = File.ReadAllText(TestRepo.Path("src/Core/Effects/Immersion/ImmersionPatches.cs"));
            string coreModules = File.ReadAllText(TestRepo.Path("src/Core/Effects/CoreEffectsModules.cs"));
            string waspStore = File.ReadAllText(TestRepo.Path("src/Features/Aircraft/Runtime/WaspHornetStore.cs"));

            TestRunner.Assert(!immersionPatches.Contains("class MissileAlarmSoftPatch"), "MissileAlarmSoftPatch must not replace vanilla/custom missile alarms");
            TestRunner.Assert(!coreModules.Contains("MissileAlarmSoftPatch"), "ImmersionCoreModule must not register MissileAlarmSoftPatch");
            TestRunner.Assert(!waspStore.Contains("\"Optical / Laser\""), "WaspSmartSeeker must use a valid ThreatList key instead of 'Optical / Laser'");
        });

        TestRunner.Run("WeatherAudioModel generates environmental gale wind on ramp/exterior and ducks in high-speed cockpit flight", () =>
        {
            WeatherAmbienceMix calm = WeatherAudioModel.Evaluate(new WeatherAmbienceInput
            {
                WindSpeedMps = 1.5f, Exposure01 = 1f, Cockpit = false, HeightAboveGroundM = 5f, TimeSeconds = 10f
            });
            TestRunner.Assert(calm.WindGain < 0.01f, "calm 1.5 m/s breeze stays quiet");

            WeatherAmbienceMix rampGale = WeatherAudioModel.Evaluate(new WeatherAmbienceInput
            {
                WindSpeedMps = 22f, GustMps = 8f, Turbulence01 = 0.6f, WindRightDot = 0.7f,
                Exposure01 = 1f, Cockpit = false, HeightAboveGroundM = 4f, TimeSeconds = 12f
            });
            TestRunner.Assert(rampGale.WindGain > 0.12f && rampGale.WindGain <= 0.36f, $"exterior gale wind audible ({rampGale.WindGain})");
            TestRunner.Assert(rampGale.WindCutoffHz > 1600f, "exterior gale wind has open frequency cutoff");
            TestRunner.Assert(rampGale.WindPan > 0.08f && rampGale.WindPan <= 0.35f, "wind from right pans subtly right");

            WeatherAmbienceMix cockpitParkedGale = WeatherAudioModel.Evaluate(new WeatherAmbienceInput
            {
                WindSpeedMps = 22f, GustMps = 8f, Turbulence01 = 0.6f,
                Exposure01 = 1f, Cockpit = true, AirspeedMps = 0f, HeightAboveGroundM = 4f, TimeSeconds = 12f
            });
            TestRunner.Assert(cockpitParkedGale.WindGain > 0.03f && cockpitParkedGale.WindGain < rampGale.WindGain,
                "parked cockpit hears muffled gale wind");
            TestRunner.Assert(cockpitParkedGale.WindCutoffHz < rampGale.WindCutoffHz, "canopy muffles parked gale wind");

            WeatherAmbienceMix cockpitFastFlight = WeatherAudioModel.Evaluate(new WeatherAmbienceInput
            {
                WindSpeedMps = 22f, GustMps = 8f, Exposure01 = 1f, Cockpit = true, AirspeedMps = 120f, HeightAboveGroundM = 600f, TimeSeconds = 12f
            });
            TestRunner.AssertEqual(0f, cockpitFastFlight.WindGain, "environmental wind ducks to 0 in fast cockpit flight so CanopyWindAudio owns slipstream");
        });

        TestRunner.Run("WeatherAudioModel layers muffled outside storm rush under cockpit rain patter and keeps blizzard snow audible", () =>
        {
            WeatherAmbienceMix heavyCockpitRain = WeatherAudioModel.Evaluate(new WeatherAmbienceInput
            {
                Rain01 = 0.85f, Snow01 = 0f, WindSpeedMps = 14f, Exposure01 = 1f, Cockpit = true, AirspeedMps = 60f, TimeSeconds = 5f
            });
            TestRunner.Assert(heavyCockpitRain.PatterGain > 0.25f, "heavy cockpit rain has strong canopy patter");
            TestRunner.Assert(heavyCockpitRain.RushGain > 0.03f && heavyCockpitRain.RushGain < heavyCockpitRain.PatterGain,
                "heavy cockpit rain layers muffled exterior storm body underneath patter");
            TestRunner.Assert(heavyCockpitRain.RushCutoffHz <= 1300f, "cockpit exterior storm layer is low-passed through canopy");

            WeatherAmbienceMix blizzardExt = WeatherAudioModel.Evaluate(new WeatherAmbienceInput
            {
                Rain01 = 0.8f, Snow01 = 1f, WindSpeedMps = 18f, GustMps = 6f, Exposure01 = 1f, Cockpit = false, HeightAboveGroundM = 8f, TimeSeconds = 8f
            });
            TestRunner.Assert(blizzardExt.WindGain > 0.12f, "blizzard snow drives strong wintry wind howl");
            TestRunner.Assert(blizzardExt.RushGain > 0.015f, "blizzard snow retains soft sleet/snow rush texture");
        });

        TestRunner.Run("WeatherAudioModel drives ocean surf over water by sea state and altitude, silent over land or high altitude", () =>
        {
            WeatherAmbienceMix lowStormSea = WeatherAudioModel.Evaluate(new WeatherAmbienceInput
            {
                OverWater = true, SeaAltitudeM = 18f, WindSpeedMps = 20f, Rain01 = 0.5f, Cockpit = false, Exposure01 = 1f, TimeSeconds = 4f
            });
            WeatherAmbienceMix lowCalmSea = WeatherAudioModel.Evaluate(new WeatherAmbienceInput
            {
                OverWater = true, SeaAltitudeM = 18f, WindSpeedMps = 4f, Rain01 = 0f, Cockpit = false, Exposure01 = 1f, TimeSeconds = 4f
            });
            WeatherAmbienceMix highSea = WeatherAudioModel.Evaluate(new WeatherAmbienceInput
            {
                OverWater = true, SeaAltitudeM = 650f, WindSpeedMps = 20f, Cockpit = false, Exposure01 = 1f, TimeSeconds = 4f
            });
            WeatherAmbienceMix overLand = WeatherAudioModel.Evaluate(new WeatherAmbienceInput
            {
                OverWater = false, SeaAltitudeM = 18f, WindSpeedMps = 20f, Cockpit = false, Exposure01 = 1f, TimeSeconds = 4f
            });

            TestRunner.Assert(lowStormSea.OceanGain > lowCalmSea.OceanGain && lowCalmSea.OceanGain > 0.02f,
                "stormy sea surf is louder than calm sea swell, both audible at 18m");
            TestRunner.AssertEqual(0f, highSea.OceanGain, "ocean surf fades completely by 650m altitude");
            TestRunner.AssertEqual(0f, overLand.OceanGain, "ocean surf is silent over land");
        });

        TestRunner.Run("WeatherAudioModel stages thunder into close sharp crack, mid roll, and deep distant rumble", () =>
        {
            ThunderStageProfile closeExt = WeatherAudioModel.EvaluateThunder(450f, cockpit: false, seed: 42u);
            ThunderStageProfile closeCockpit = WeatherAudioModel.EvaluateThunder(450f, cockpit: true, seed: 42u);
            ThunderStageProfile farExt = WeatherAudioModel.EvaluateThunder(16000f, cockpit: false, seed: 42u);

            TestRunner.Assert(closeExt.CrackGain > 0.35f, "close 450m lightning strike triggers sharp transient crack");
            TestRunner.Assert(closeCockpit.CrackGain > 0.15f && closeCockpit.CrackCutoffHz < closeExt.CrackCutoffHz,
                "cockpit muffles close thunder crack cutoff");
            TestRunner.Assert(closeCockpit.CockpitShake > 0.5f, "close strike shakes cockpit");
            TestRunner.AssertEqual(0f, farExt.CrackGain, "distant 16km strike has zero close crack");
            TestRunner.Assert(farExt.BodyPitch < closeExt.BodyPitch - 0.12f, "distant 16km strike pitches down into deep rumble");
            TestRunner.Assert(farExt.BodyCutoffHz < 1200f && closeExt.BodyCutoffHz > 4500f, "atmospheric absorption low-passes distant thunder");
        });

        TestRunner.Run("WeatherAmbienceSynth generates finite, normalized, seamless procedural wind, ocean, and thunder-crack clips", () =>
        {
            float[] wind = WeatherAmbienceSynth.GenerateWindLoop(22050, 4f, 0xA11CEu);
            float[] ocean = WeatherAmbienceSynth.GenerateOceanLoop(22050, 6f, 0x5EA01u);
            float[] crack = WeatherAmbienceSynth.GenerateThunderCrack(22050, 0.7f, 0xB017u);

            VerifyBuffer(wind, 22050 * 4, seamlessLoop: true, "wind");
            VerifyBuffer(ocean, 22050 * 6, seamlessLoop: true, "ocean");
            VerifyBuffer(crack, (int)Math.Round(22050 * 0.7f), seamlessLoop: false, "thunder-crack");
        });
    }

    private static void VerifyBuffer(float[] buf, int expectedLen, bool seamlessLoop, string label)
    {
        TestRunner.Assert(buf != null && buf.Length == expectedLen, $"{label} buffer length matches expected {expectedLen}");
        float peak = 0f;
        double energy = 0.0;
        for (int i = 0; i < buf.Length; i++)
        {
            float s = buf[i];
            TestRunner.Assert(float.IsFinite(s) && Math.Abs(s) <= 1.0f, $"{label} sample {i} finite and within [-1, 1]");
            if (Math.Abs(s) > peak) peak = Math.Abs(s);
            energy += s * s;
        }
        double rms = Math.Sqrt(energy / buf.Length);
        TestRunner.Assert(peak >= 0.75f && peak <= 0.96f, $"{label} peak normalized ({peak:F3})");
        TestRunner.Assert(rms >= 0.04, $"{label} has non-trivial acoustic energy (rms={rms:F3})");
        if (seamlessLoop)
        {
            float boundaryJump = Math.Abs(buf[0] - buf[buf.Length - 1]);
            TestRunner.Assert(boundaryJump < 0.08f, $"{label} loop boundary is click-free (jump={boundaryJump:F4})");
        }
    }
}
