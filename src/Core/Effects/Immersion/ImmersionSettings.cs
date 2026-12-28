using BepInEx.Configuration;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Core.Effects.Immersion;

/// <summary>
/// The player's switches for cockpit immersion and world effects in the Immersion config section: head motion, glare,
/// visor, pilot body, cockpit audio, contrails, night lights.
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
        const string Motion = "COCKPIT MOTION", Look = "COCKPIT VISUALS", Sound = "AUDIO", World = "WORLD FX";

        Enabled = s.ClientToggle("Enabled", true,
            "Master switch for cockpit immersion: head motion, camera vibrations, sun glare, and audio effects.",
            MfdStrings.Settings.ImmersionMaster,
            MfdStrings.Options.ImmersionEnabledTip,
            out ClientSettingToggle master, SettingsTab.Visuals, "IMMERSION");

        ComfortMotionEnabled = s.ClientToggle("ComfortMotionEnabled", false,
            "Reduce all added cockpit rotation to 25% and remove idle head breathing. Native camera motion is unchanged.",
            MfdStrings.Settings.ComfortMotion,
            MfdStrings.Options.ImmersionComfortMotionEnabledTip,
            SettingsTab.Visuals, "IMMERSION", null, master);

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

        SunGlareEnabled = s.ClientToggle("SunGlareEnabled", true,
            "Glare and fine rays around the sun as the eye sees them, dimmer and redder at low sun, hidden by terrain, buildings, clouds and your own airframe.",
            MfdStrings.Settings.SunGlare,
            MfdStrings.Options.ImmersionSunGlareEnabledTip,
            SettingsTab.Visuals, Look, ClientPreset.Light, master);

        MfdGlowEnabled = s.ClientToggle("MfdGlowEnabled", true,
            "Cockpit view: MFD glass night boost so instruments glow at dusk and night.",
            MfdStrings.Settings.MfdNightGlow,
            MfdStrings.Options.ImmersionMfdGlowEnabledTip,
            SettingsTab.Visuals, Look, ClientPreset.Light, master);

        HelmetVisorEnabled = s.ClientToggle("HelmetVisorEnabled", true,
            "Cockpit view: near-future helmet-mounted display with a curved visor, electrochromic sun tint, scratches lit by the sun, breath fog when breathing hard and visor reflections.",
            MfdStrings.Settings.HelmetVisor,
            MfdStrings.Options.ImmersionHelmetVisorEnabledTip,
            SettingsTab.Visuals, Look, ClientPreset.Light, master);

        ArTunnelEnabled = s.ClientToggle("ArTunnelEnabled", true,
            "On final in the cockpit view, the helmet draws green frames on the 3 degree glide path to the runway end ahead. Needs AirfieldLightsEnabled.",
            MfdStrings.Settings.ArApproachTunnel,
            MfdStrings.Options.ImmersionArTunnelEnabledTip,
            SettingsTab.Visuals, Look, null, master, () => AirfieldLightsEnabled.Value ? null : "Turn on AIRFIELD LIGHTS first.");

        SurfaceImmersionEnabled = s.ClientToggle("SurfaceImmersionEnabled", true,
            "Cockpit view: subtle damage darkening on verified opaque cockpit material slots. Weather handles glass rain and cold moisture.",
            MfdStrings.Settings.DamageSurfaces,
            MfdStrings.Options.ImmersionSurfaceImmersionEnabledTip,
            SettingsTab.Visuals, Look, ClientPreset.Light, master);

        PilotBodyEnabled = s.ClientToggle("PilotBodyEnabled", true,
            "Show your cockpit pilot's flight suit, arms, legs and strapped kneeboard in first person. Local presentation only.",
            MfdStrings.Settings.PilotBody,
            MfdStrings.Options.ImmersionPilotBodyEnabledTip,
            SettingsTab.Visuals, Look, ClientPreset.Light, master);

        PilotReflectionEnabled = s.ClientToggle("PilotReflectionEnabled", false,
            "Faint pilot and helmet reflection on verified windscreen glass. Pilot-only 128/256 pixel capture capped at 10 Hz; works independently of body visibility.",
            MfdStrings.Settings.PilotReflection,
            MfdStrings.Options.ImmersionPilotReflectionEnabledTip,
            SettingsTab.Visuals, Look, ClientPreset.Heavy, master);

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

        ContrailsEnabled = s.ClientToggle("ContrailsEnabled", true,
            "Jet engines leave long white contrails above about 7.5 km, spreading and drifting with the wind.",
            MfdStrings.Settings.Contrails,
            MfdStrings.Options.ImmersionContrailsEnabledTip,
            SettingsTab.Visuals, World, ClientPreset.Light, master);

        DustWakeEnabled = s.ClientToggle("DustWakeEnabled", true,
            "Aircraft flying low over land kick up dust wakes, touchdown tire smoke and wet-runway spray. Weather's sea spray covers water.",
            MfdStrings.Settings.DustRunwayWake,
            MfdStrings.Options.ImmersionDustWakeEnabledTip,
            SettingsTab.Visuals, World, ClientPreset.Light, master);

        AirfieldLightsEnabled = s.ClientToggle("AirfieldLightsEnabled", true,
            "Night airfield lighting: runway and taxiway edges, threshold bars, approach lights with a sequenced flasher, PAPI and the tower beacon.",
            MfdStrings.Settings.AirfieldLights,
            MfdStrings.Options.ImmersionAirfieldLightsEnabledTip,
            SettingsTab.Visuals, World, ClientPreset.Light, master);

        CityLightsEnabled = s.ClientToggle("CityLightsEnabled", true,
            "Night city lights: lit windows and sodium street lamps on map buildings, fading in at dusk; a destroyed building goes dark.",
            MfdStrings.Settings.CityLights,
            MfdStrings.Options.ImmersionCityLightsEnabledTip,
            SettingsTab.Visuals, World, ClientPreset.Light, master);

        VapourEnabled = s.ClientToggle("VapourEnabled", true,
            "In humid air: a transonic vapour cone near Mach 1, wingtip vapour ribbons and over-wing condensation sheets in hard turns.",
            MfdStrings.Settings.Vapour,
            MfdStrings.Options.ImmersionVapourEnabledTip,
            SettingsTab.Visuals, World, ClientPreset.Light, master);

        SkyOpticsEnabled = s.ClientToggle("SkyOpticsEnabled", true,
            "Halo and sundogs under thin cloud, rainbows opposite the sun in showers, a glory round your shadow above a cloud deck, and meteors on clear nights.",
            MfdStrings.Settings.SkyOptics,
            MfdStrings.Options.ImmersionSkyOpticsEnabledTip,
            SettingsTab.Visuals, "SKY", ClientPreset.Light, master);

        MissileBoomEnabled = s.ClientToggle("MissileBoomEnabled", true,
            "A supersonic missile passing close by cracks with a sonic boom as its shock cone sweeps over the camera.",
            MfdStrings.Settings.MissileBoom,
            MfdStrings.Options.ImmersionMissileBoomEnabledTip,
            SettingsTab.Visuals, Sound, null, master);

        ParkedAircraftEnabled = s.ClientToggle("ParkedAircraftEnabled", true,
            "Parked AI aircraft switch their navigation lights off and leave the cockpit empty until they start up.",
            MfdStrings.Settings.QuietParkedAi,
            MfdStrings.Options.ImmersionParkedAircraftEnabledTip,
            SettingsTab.Visuals, World, null, master);
    }
}
