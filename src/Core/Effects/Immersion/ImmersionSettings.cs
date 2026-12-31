using System;
using BepInEx.Configuration;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Core.Effects.Immersion;

/// <summary>
/// Cockpit motion, audio, and accessibility switches in the Immersion config section, plus legacy visual keys driven by
/// the unified Visual Quality slider ([Effects] VisualQuality).
/// </summary>
internal sealed class ImmersionSettings
{
    public ConfigEntry<bool> Enabled { get; }
    public ConfigEntry<bool> HeadMotionEnabled { get; }
    public ConfigEntry<float> HeadMotionStrength { get; }
    public ConfigEntry<bool> ExtraShakeEnabled { get; }
    public ConfigEntry<float> ShakeStrength { get; }
    public ConfigEntry<bool> ComfortMotionEnabled { get; }
    public ConfigEntry<bool> SunGlareEnabled { get; }
    public ConfigEntry<bool> MfdGlowEnabled { get; }
    public ConfigEntry<bool> AirframeAudioEnabled { get; }
    public ConfigEntry<bool> SurfaceImmersionEnabled { get; }
    public ConfigEntry<bool> WindAudioEnabled { get; }
    public ConfigEntry<bool> SoftTonesEnabled { get; }
    public ConfigEntry<bool> VoiceWarningsEnabled { get; }
    public ConfigEntry<bool> MachBuffetEnabled { get; }
    public ConfigEntry<bool> PilotBreathingEnabled { get; }
    public ConfigEntry<bool> HelmetVisorEnabled { get; }
    public ConfigEntry<bool> PilotBodyEnabled { get; }
    public ConfigEntry<PilotModel> PilotModel { get; }
    public ConfigEntry<bool> PilotControlMotionEnabled { get; }
    public ConfigEntry<bool> PilotReflectionEnabled { get; }
    public ConfigEntry<int> KneeboardCard { get; }
    public ConfigEntry<bool> NearMissCrackEnabled { get; }
    public ConfigEntry<bool> CockpitMuffleEnabled { get; }
    public ConfigEntry<bool> ContrailsEnabled { get; }
    public ConfigEntry<bool> DustWakeEnabled { get; }
    public ConfigEntry<bool> ParkedAircraftEnabled { get; }
    public ConfigEntry<bool> AirfieldLightsEnabled { get; }
    public ConfigEntry<bool> CityLightsEnabled { get; }
    public ConfigEntry<bool> VapourEnabled { get; }
    public ConfigEntry<bool> MissileBoomEnabled { get; }
    public ConfigEntry<bool> ArTunnelEnabled { get; }
    public ConfigEntry<bool> SkyOpticsEnabled { get; }

    public ImmersionSettings(ModuleContext ctx)
    {
        SettingsSection s = ctx.Settings("Immersion");
        const string Motion = "COCKPIT MOTION", Look = "COCKPIT VISUALS", Sound = "AUDIO", Accessibility = "IMMERSION";

        Enabled = s.ClientToggle("Enabled", true,
            "Master switch for cockpit immersion: head motion, camera vibrations, sun glare, and audio effects.",
            MfdStrings.Settings.ImmersionMaster,
            MfdStrings.Options.ImmersionEnabledTip,
            out ClientSettingToggle master, SettingsTab.Visuals, Accessibility);

        ComfortMotionEnabled = s.ClientToggle("ComfortMotionEnabled", false,
            "Reduce all added cockpit rotation to 25% and remove idle head breathing. Native camera motion is unchanged.",
            MfdStrings.Settings.ComfortMotion,
            MfdStrings.Options.ImmersionComfortMotionEnabledTip,
            SettingsTab.Visuals, Accessibility, null, master);

        HeadMotionEnabled = s.ClientToggle("HeadMotionEnabled", true,
            "Cockpit view: rotational head inertia under G-load, roll lead, yaw lead, and breathing motion.",
            MfdStrings.Settings.HeadMotion,
            MfdStrings.Options.ImmersionHeadMotionEnabledTip,
            out ClientSettingToggle head, SettingsTab.Visuals, Motion, null, master);

        ExtraShakeEnabled = s.ClientToggle("ExtraShakeEnabled", true,
            "Cockpit view: dynamic vibrations for gunfire recoil, touchdowns, and runway roll.",
            MfdStrings.Settings.ExtraShake,
            MfdStrings.Options.ImmersionExtraShakeEnabledTip,
            SettingsTab.Visuals, Motion, null, master);

        MachBuffetEnabled = s.ClientToggle("MachBuffetEnabled", true,
            "Cockpit view: transonic Mach aerodynamic buffeting vibrations (Mach 0.86 to 1.12) and sound barrier crossing bump.",
            MfdStrings.Settings.MachBuffet,
            MfdStrings.Options.ImmersionMachBuffetEnabledTip,
            SettingsTab.Visuals, Motion, null, master);

        PilotControlMotionEnabled = s.ClientToggle("PilotControlMotionEnabled", true,
            "Enable rudder foot movement, restrained breathing and G-load bracing. Hand attachment stays active; Comfort Motion reduces body motion.",
            MfdStrings.Settings.HandMotion,
            MfdStrings.Options.ImmersionPilotControlMotionEnabledTip,
            SettingsTab.Visuals, Motion, null, master);

        HeadMotionStrength = s.ClientLevel("HeadMotionStrength", 1f,
            "Strength of head inertia under G-forces.",
            0f, 2f, .1f, MfdStrings.Settings.HeadStrength, MfdStrings.Options.ImmersionHeadMotionStrengthTip,
            SettingsTab.Visuals, Motion, requires: head);

        ShakeStrength = s.ClientLevel("ShakeStrength", 1f,
            "Strength of the extra camera vibrations.",
            0f, 2f, .1f, MfdStrings.Settings.ShakeStrength, MfdStrings.Options.ImmersionShakeStrengthTip,
            SettingsTab.Visuals, Motion, requires: master);

        // Visual toggles collapsed into [Effects] VisualQuality slider; kept bound in .cfg for SimHooks & tripwire safety.
        SunGlareEnabled = s.Entry("SunGlareEnabled", true,
            "Legacy sun glare switch (driven by [Effects] VisualQuality; kept for config compatibility).");

        MfdGlowEnabled = s.Entry("MfdGlowEnabled", true,
            "Legacy MFD night glow switch (driven by [Effects] VisualQuality; kept for config compatibility).");

        HelmetVisorEnabled = s.Entry("HelmetVisorEnabled", true,
            "Legacy helmet visor switch (driven by [Effects] VisualQuality; kept for config compatibility).");

        ArTunnelEnabled = s.ClientToggle("ArTunnelEnabled", true,
            "On final in the cockpit view, the helmet draws green frames on the 3 degree glide path to the runway end ahead.",
            MfdStrings.Settings.ArApproachTunnel,
            MfdStrings.Options.ImmersionArTunnelEnabledTip,
            SettingsTab.Hud, "FLIGHT AIDS", null, master);

        SurfaceImmersionEnabled = s.Entry("SurfaceImmersionEnabled", true,
            "Legacy cockpit damage surface switch (driven by [Effects] VisualQuality; kept for config compatibility).");

        PilotBodyEnabled = s.Entry("PilotBodyEnabled", true,
            "Legacy cockpit pilot body switch (driven by [Effects] VisualQuality; kept for config & SimHooks compatibility).");

        PilotModel = s.ClientChoice("PilotModel", Immersion.PilotModel.Auto,
            "Which pilot model you wear, in the cockpit, seen from outside and on foot: Auto follows your side. Other players see the side's own.",
            MfdStrings.Settings.PilotModel,
            MfdStrings.Options.ImmersionPilotModelTip,
            new[] { MfdStrings.Settings.PilotModelAuto, "BDF", "PALA", "Meridian" },
            SettingsTab.Visuals, Look);

        PilotReflectionEnabled = s.Entry("PilotReflectionEnabled", false,
            "Legacy pilot windscreen reflection switch (driven by [Effects] VisualQuality; kept for config & SimHooks compatibility).");

        KneeboardCard = s.Entry("KneeboardCard", 0,
            "Cockpit kneeboard card: 0 writes the mission card, 1 and up pick a picture card. Choose it in SQD, then STUDIO.");

        AirframeAudioEnabled = s.ClientToggle("AirframeAudioEnabled", true,
            "Cockpit view: procedural airframe creaks and structural groans under violent G onsets.",
            MfdStrings.Settings.AirframeCreaks,
            MfdStrings.Options.ImmersionAirframeAudioEnabledTip,
            SettingsTab.Visuals, Sound, null, master);

        WindAudioEnabled = s.ClientToggle("WindAudioEnabled", true,
            "Cockpit view: procedural canopy wind rush and aerodynamic slipstream audio.",
            MfdStrings.Settings.CanopyWind,
            MfdStrings.Options.ImmersionWindAudioEnabledTip,
            SettingsTab.Visuals, Sound, null, master);

        PilotBreathingEnabled = s.ClientToggle("PilotBreathingEnabled", true,
            "Cockpit view: oxygen-mask breathing, anti-G straining grunts, G-suit hiss and a faint heartbeat near blackout, all paced by the game's own G-LOC model.",
            MfdStrings.Settings.PilotBreathing,
            MfdStrings.Options.ImmersionPilotBreathingEnabledTip,
            SettingsTab.Visuals, Sound, null, master);

        SoftTonesEnabled = s.ClientToggle("SoftTonesEnabled", true,
            "Reworked cockpit cues: modern stall horn, a soft bell and tick for radar warnings, and rounder, quieter interface clicks and RPM/VRS warnings. Native and custom missile alarms are unchanged.",
            MfdStrings.Settings.CockpitAlarms,
            MfdStrings.Options.ImmersionSoftTonesEnabledTip,
            SettingsTab.Visuals, Sound, null, master);
        SoftTones.Master = Enabled;
        SoftTones.Soft = SoftTonesEnabled;

        VoiceWarningsEnabled = s.ClientToggle("VoiceWarningsEnabled", true,
            "Voice warnings for your own aircraft in every view: PULL UP with a GPWS whoop, TERRAIN near the ground, OVER G, BINGO FUEL.",
            MfdStrings.Settings.VoiceWarnings,
            MfdStrings.Options.ImmersionVoiceWarningsEnabledTip,
            SettingsTab.Visuals, Sound, null, master);

        NearMissCrackEnabled = s.ClientToggle("NearMissCrackEnabled", true,
            "Supersonic rounds passing within 40 m of the camera snap with a sharp crack; heavy cannon rounds also jolt the view.",
            MfdStrings.Settings.NearMissCrack,
            MfdStrings.Options.ImmersionNearMissCrackEnabledTip,
            SettingsTab.Visuals, Sound, null, master);

        CockpitMuffleEnabled = s.ClientToggle("CockpitMuffleEnabled", true,
            "Cockpit view: outside explosions are heard through the canopy, with their top end cut.",
            MfdStrings.Settings.CanopyMuffle,
            MfdStrings.Options.ImmersionCockpitMuffleEnabledTip,
            SettingsTab.Visuals, Sound, null, master);

        ContrailsEnabled = s.Entry("ContrailsEnabled", true,
            "Legacy contrails switch (driven by [Effects] VisualQuality; kept for config compatibility).");

        DustWakeEnabled = s.Entry("DustWakeEnabled", true,
            "Legacy dust wake switch (driven by [Effects] VisualQuality; kept for config compatibility).");

        AirfieldLightsEnabled = s.Entry("AirfieldLightsEnabled", true,
            "Legacy airfield lights switch (driven by [Effects] VisualQuality; kept for config compatibility).");

        CityLightsEnabled = s.Entry("CityLightsEnabled", true,
            "Legacy city lights switch (driven by [Effects] VisualQuality; kept for config compatibility).");

        VapourEnabled = s.Entry("VapourEnabled", true,
            "Legacy aerodynamic vapour switch (driven by [Effects] VisualQuality; kept for config compatibility).");

        SkyOpticsEnabled = s.Entry("SkyOpticsEnabled", true,
            "Legacy sky optics switch (driven by [Effects] VisualQuality; kept for config compatibility).");

        MissileBoomEnabled = s.ClientToggle("MissileBoomEnabled", true,
            "A supersonic missile passing close by cracks with a sonic boom as its shock cone sweeps over the camera.",
            MfdStrings.Settings.MissileBoom,
            MfdStrings.Options.ImmersionMissileBoomEnabledTip,
            SettingsTab.Visuals, Sound, null, master);

        ParkedAircraftEnabled = s.ClientToggle("ParkedAircraftEnabled", true,
            "Parked AI aircraft switch their navigation lights off and leave the cockpit empty until they start up.",
            MfdStrings.Settings.QuietParkedAi,
            MfdStrings.Options.ImmersionParkedAircraftEnabledTip,
            SettingsTab.Visuals, Accessibility, null, master);

        EventHandler onPilotBodyChanged = (_, __) => FxBus.SetLegacyPilotBodyOverride(PilotBodyEnabled.Value);
        EventHandler onPilotReflChanged = (_, __) => FxBus.SetLegacyPilotReflectionOverride(PilotReflectionEnabled.Value);
        PilotBodyEnabled.SettingChanged += onPilotBodyChanged;
        PilotReflectionEnabled.SettingChanged += onPilotReflChanged;
        ctx.OnTeardown(() =>
        {
            PilotBodyEnabled.SettingChanged -= onPilotBodyChanged;
            PilotReflectionEnabled.SettingChanged -= onPilotReflChanged;
        });
    }
}
