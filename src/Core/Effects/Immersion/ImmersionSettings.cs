using BepInEx.Configuration;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Core.Effects.Immersion;

internal enum PilotModelStyle
{
    Standard,
    Recon,
    Rescue,
    NightOps
}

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
    public ConfigEntry<float> HelmetCurvature { get; }
    public ConfigEntry<float> HelmetReflection { get; }
    public ConfigEntry<bool> PilotBodyEnabled { get; }
    public ConfigEntry<PilotModelStyle> PilotModel { get; }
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
    public ConfigEntry<bool> ForestVariationEnabled { get; }
    public ConfigEntry<bool> UnderbrushEnabled { get; }
    public ConfigEntry<bool> VapourEnabled { get; }
    public ConfigEntry<bool> MissileBoomEnabled { get; }
    public ConfigEntry<bool> CanopyFrostEnabled { get; }
    public ConfigEntry<bool> ArTunnelEnabled { get; }
    public ConfigEntry<bool> SkyOpticsEnabled { get; }

    public ImmersionSettings(ModuleContext ctx)
    {
        SettingsSection s = ctx.Settings("Immersion");
        const string Motion = "COCKPIT MOTION", Look = "COCKPIT VISUALS", Sound = "COCKPIT AUDIO", World = "WORLD FX";

        Enabled = s.ClientToggle("Enabled", true,
            "Master switch for cockpit immersion: head motion, camera vibrations, sun glare, and audio effects.",
            "IMMERSION MASTER",
            "Master switch for every cockpit immersion feature on this page and the world effects.",
            out ClientSettingToggle master, SettingsTab.Visuals, "IMMERSION");

        ComfortMotionEnabled = s.ClientToggle("ComfortMotionEnabled", false,
            "Reduce all added cockpit rotation to 25% and remove idle head breathing. Native camera motion is unchanged.",
            "COMFORT MOTION",
            "Reduce all added cockpit rotation to 25% and remove idle breathing. Individual switches still work.",
            SettingsTab.Visuals, "IMMERSION", null, master);

        HeadMotionEnabled = s.ClientToggle("HeadMotionEnabled", true,
            "Cockpit view: rotational head inertia under G-load, roll lead, yaw lead, and breathing motion.",
            "HEAD MOTION",
            "Cockpit view: rotational head inertia under G-load, roll lead, yaw lead, and breathing motion.",
            out ClientSettingToggle head, SettingsTab.Visuals, Motion, null, master);

        ExtraShakeEnabled = s.ClientToggle("ExtraShakeEnabled", true,
            "Cockpit view: dynamic vibrations for gunfire recoil, touchdowns, and runway roll.",
            "EXTRA SHAKE",
            "Cockpit view: dynamic vibrations for gunfire recoil, touchdowns, and runway roll.",
            SettingsTab.Visuals, Motion, null, master);

        MachBuffetEnabled = s.ClientToggle("MachBuffetEnabled", true,
            "Cockpit view: transonic Mach aerodynamic buffeting vibrations (Mach 0.86 - 1.12) and sound barrier crossing bump.",
            "MACH BUFFET",
            "Cockpit view: transonic Mach aerodynamic buffeting vibrations (Mach 0.86 - 1.12) and sound barrier crossing bump.",
            SettingsTab.Visuals, Motion, null, master);

        PilotControlMotionEnabled = s.ClientToggle("PilotControlMotionEnabled", true,
            "Enable rudder foot movement, restrained breathing and G-load bracing. Hand attachment stays active; Comfort Motion reduces body motion.",
            "HAND MOTION",
            "Hands follow reachable stick/throttle/collective controls; rudder feet, breathing and G-load bracing. Comfort Motion applies.",
            SettingsTab.Visuals, Motion, null, master);

        HeadMotionStrength = s.ClientLevel("HeadMotionStrength", 1f,
            "Strength of head inertia under G-forces.",
            0f, 2f, .1f, "HEAD STRENGTH", "Strength of cockpit head inertia under G-forces and angular rates.",
            SettingsTab.Visuals, Motion, requires: head);

        ShakeStrength = s.ClientLevel("ShakeStrength", 1f,
            "Strength of the extra camera vibrations.",
            0f, 2f, .1f, "SHAKE STRENGTH", "Strength of extra camera vibrations for gunfire, touchdowns, and Mach buffet.",
            SettingsTab.Visuals, Motion, requires: master);

        SunGlareEnabled = s.ClientToggle("SunGlareEnabled", true,
            "Glare and fine rays around the sun as the eye sees them, dimmer and redder at low sun, hidden by terrain, buildings, clouds and your own airframe.",
            "SUN GLARE",
            "Glare and fine rays around the sun as the eye sees them, dimmer and redder at low sun, hidden by terrain, buildings, clouds and your airframe.",
            SettingsTab.Visuals, Look, ClientPreset.Light, master);

        MfdGlowEnabled = s.ClientToggle("MfdGlowEnabled", true,
            "Cockpit view: MFD glass night boost so instruments glow at dusk and night.",
            "MFD NIGHT GLOW",
            "Cockpit view: MFD glass night boost so instruments glow at dusk and night.",
            SettingsTab.Visuals, Look, ClientPreset.Light, master);

        HelmetVisorEnabled = s.ClientToggle("HelmetVisorEnabled", true,
            "Cockpit view: near-future helmet-mounted display - curved visor, electrochromic sun tint, scratches lit by the sun, breath fog when breathing hard and visor reflections.",
            "HELMET VISOR",
            "Cockpit view: near-future helmet-mounted display - curved visor, electrochromic sun tint, breath fog, sun-lit scratches, visor and canopy reflections.",
            out ClientSettingToggle visor, SettingsTab.Visuals, Look, ClientPreset.Light, master);

        ArTunnelEnabled = s.ClientToggle("ArTunnelEnabled", true,
            "Cockpit view on final: the helmet draws green frames on the 3 degree glide path to the runway end ahead. Needs AirfieldLightsEnabled.",
            "AR APPROACH TUNNEL",
            "On final, the helmet draws green frames on the 3 degree glide path down to the runway ahead. Uses the AIRFIELD LIGHTS runways.",
            SettingsTab.Visuals, Look, null, master, () => AirfieldLightsEnabled.Value ? null : "Turn on AIRFIELD LIGHTS first.");

        CanopyFrostEnabled = s.ClientToggle("CanopyFrostEnabled", true,
            "Cloud or precipitation below freezing rimes the canopy from the frame inward and melts in warmer air; turbulent storm air also sparks faint St. Elmo's Fire along the frame.",
            "CANOPY FROST & CORONA",
            "Freezing cloud/rain rimes the canopy from the frame inward; intense storm air sparks faint St. Elmo's Fire along the windscreen frame.",
            SettingsTab.Visuals, Look, ClientPreset.Light, master);

        SurfaceImmersionEnabled = s.ClientToggle("SurfaceImmersionEnabled", true,
            "Cockpit view: subtle damage darkening on verified opaque cockpit material slots. Weather owns glass rain and cold moisture.",
            "DAMAGE SURFACES",
            "Cockpit view: subtle damage darkening on supported opaque cockpit materials. Weather owns glass moisture.",
            SettingsTab.Visuals, Look, ClientPreset.Light, master);

        PilotBodyEnabled = s.ClientToggle("PilotBodyEnabled", true,
            "Show your cockpit pilot's flight suit, arms, legs and strapped kneeboard in first person. Local presentation only.",
            "PILOT BODY",
            "Your first-person flight suit, arms, legs and strapped kneeboard. Only your own cockpit pilot changes.",
            out ClientSettingToggle body, SettingsTab.Visuals, Look, ClientPreset.Light, master);

        PilotModel = s.ClientChoice("PilotModel", PilotModelStyle.Standard,
            "Your cockpit pilot's suit appearance: Standard, Recon, Rescue or NightOps. Changes apply immediately in first person and stay on this machine.",
            "PILOT MODEL",
            "Choose your cockpit pilot's suit appearance. Applies immediately; saved on this machine.",
            new[] { "STANDARD", "RECON", "RESCUE", "NIGHT OPS" },
            SettingsTab.Visuals, Look, body);

        PilotReflectionEnabled = s.ClientToggle("PilotReflectionEnabled", false,
            "Faint pilot and helmet reflection on verified windscreen glass. Pilot-only 128/256 pixel capture capped at 10 Hz; works independently of body visibility.",
            "PILOT REFLECTION",
            "Faint pilot and helmet reflection on the windscreen; small pilot-only capture at most ten times per second.",
            SettingsTab.Visuals, Look, ClientPreset.Heavy, master);

        HelmetCurvature = s.ClientLevel("HelmetCurvature", .55f,
            "Cockpit view: spherical curvature of the helmet visor and the TAC BOARD on it. 0 is the old flat glass, 1 wraps hardest around the eye.",
            0f, 1f, .05f, "VISOR CURVE",
            "Spherical curvature of the visor and the TAC BOARD on it. 0% is flat glass.",
            SettingsTab.Visuals, Look, requires: visor);

        HelmetReflection = s.ClientLevel("HelmetReflection", 1f,
            "Cockpit view: visor and canopy reflections - Fresnel rim on the visor, pilot reflection and sun glint on the windscreen. 0 turns reflections off.",
            0f, 1f, .1f, "REFLECTIONS",
            "Visor rim, pilot reflection and sun glint on the windscreen. 0% turns them off.",
            SettingsTab.Visuals, Look, requires: master,
            gate: () => HelmetVisorEnabled.Value || PilotReflectionEnabled.Value
                ? null : "Turn on HELMET VISOR or PILOT REFLECTION first.");

        KneeboardCard = s.Entry("KneeboardCard", 0,
            "Cockpit kneeboard card: 0 writes the mission card, 1 and up pick a picture card. Choose it in SQD > STUDIO.");

        AirframeAudioEnabled = s.ClientToggle("AirframeAudioEnabled", true,
            "Cockpit view: procedural airframe creaks and structural groans under violent G onsets.",
            "AIRFRAME CREAKS",
            "Cockpit view: procedural airframe creaks and structural groans under violent G onsets.",
            SettingsTab.Visuals, Sound, null, master);

        WindAudioEnabled = s.ClientToggle("WindAudioEnabled", true,
            "Cockpit view: procedural canopy wind rush and aerodynamic slipstream audio.",
            "CANOPY WIND",
            "Cockpit view: procedural canopy wind rush and aerodynamic slipstream audio.",
            SettingsTab.Visuals, Sound, null, master);

        PilotBreathingEnabled = s.ClientToggle("PilotBreathingEnabled", true,
            "Cockpit view: oxygen-mask breathing, anti-G straining grunts, G-suit hiss and a faint heartbeat near blackout, all paced by the game's own G-LOC model.",
            "PILOT BREATHING",
            "Cockpit view: oxygen-mask breathing, anti-G straining grunts, G-suit hiss and a faint heartbeat near blackout, paced by the game's G-LOC model.",
            SettingsTab.Visuals, Sound, null, master);

        SoftTonesEnabled = s.ClientToggle("SoftTonesEnabled", true,
            "Reworked cockpit cues: modern missile lock / track / launch alarms and stall horn, a soft bell and tick for radar warnings, and rounder, quieter interface clicks and RPM/VRS warnings.",
            "COCKPIT ALARMS",
            "Modern missile lock, track and launch alarms and stall horn; soft radar bell and tick; rounder clicks and RPM/VRS warnings. Alarm changes apply from the next aircraft.",
            SettingsTab.Visuals, Sound, null, master);
        SoftTones.Master = Enabled;
        SoftTones.Soft = SoftTonesEnabled;

        VoiceWarningsEnabled = s.ClientToggle("VoiceWarningsEnabled", true,
            "Voice warnings for your own aircraft in every view: PULL UP (with a GPWS whoop) and TERRAIN near the ground, OVER G, BINGO FUEL.",
            "VOICE WARNINGS",
            "PULL UP with a GPWS whoop, TERRAIN, OVER G and BINGO FUEL for your own aircraft, in every view.",
            SettingsTab.Visuals, Sound, null, master);

        NearMissCrackEnabled = s.ClientToggle("NearMissCrackEnabled", true,
            "Supersonic rounds passing within 40 m of the camera snap with a sharp crack; heavy cannon rounds also jolt the view.",
            "NEAR-MISS CRACK",
            "Supersonic rounds passing within 40 m snap with a sharp crack; heavy cannon rounds also jolt the view.",
            SettingsTab.Visuals, Sound, null, master);

        CockpitMuffleEnabled = s.ClientToggle("CockpitMuffleEnabled", true,
            "Cockpit view: outside explosions are heard through the canopy, with their top end cut.",
            "CANOPY MUFFLE",
            "Cockpit view: outside explosions are heard through the canopy, with their top end cut.",
            SettingsTab.Visuals, Sound, null, master);

        ContrailsEnabled = s.ClientToggle("ContrailsEnabled", true,
            "Jet engines leave long white contrails above about 7.5 km, spreading and drifting with the wind.",
            "CONTRAILS",
            "Jet engines leave long white contrails above about 7.5 km, spreading and drifting with the wind.",
            SettingsTab.Visuals, World, ClientPreset.Light, master);

        DustWakeEnabled = s.ClientToggle("DustWakeEnabled", true,
            "Aircraft flying low over land kick up dust wakes, touchdown tire smoke and wet-runway spray (Weather's sea spray covers water).",
            "DUST & RUNWAY WAKE",
            "Low-flying dust wakes over land, touchdown tire smoke puffs and wet-runway rooster-tail spray.",
            SettingsTab.Visuals, World, ClientPreset.Light, master);

        AirfieldLightsEnabled = s.ClientToggle("AirfieldLightsEnabled", true,
            "Night airfield lighting: runway and taxiway edges, threshold bars, approach lights with a sequenced flasher, PAPI and the tower beacon.",
            "AIRFIELD LIGHTS",
            "At night: runway and taxiway edges, green/red threshold bars, approach lights with a running flasher, a PAPI glide-path guide and the tower beacon.",
            SettingsTab.Visuals, World, ClientPreset.Light, master);

        CityLightsEnabled = s.ClientToggle("CityLightsEnabled", true,
            "Night city lights: lit windows and sodium street lamps on map buildings, fading in at dusk; a destroyed building goes dark.",
            "CITY LIGHTS",
            "At night: lit windows and sodium street lamps on every town, fading in at dusk. A building that is destroyed goes dark.",
            SettingsTab.Visuals, World, ClientPreset.Light, master);

        ForestVariationEnabled = s.ClientToggle("ForestVariationEnabled", false,
            "Forest palette and noise scale variation using the native forest renderer. Client-local; applies now.",
            "FOREST VARIETY",
            "Forest palette and noise scale variation using the native forest renderer. Client-local; applies now.",
            SettingsTab.Visuals, "GROUND", ClientPreset.Heavy, master);

        UnderbrushEnabled = s.ClientToggle("UnderbrushEnabled", false,
            "Tunes nearby native shrub density and distant ground cover. Client-local; applies now.",
            "GROUND VEGETATION",
            "Tunes nearby native shrub density and distant ground cover. Client-local; applies now.",
            SettingsTab.Visuals, "GROUND", ClientPreset.Heavy, master);

        VapourEnabled = s.ClientToggle("VapourEnabled", true,
            "In humid air: a transonic vapour cone near Mach 1, wingtip vapour ribbons and over-wing condensation sheets in hard turns.",
            "VAPOUR",
            "In humid air: a vapour cone near Mach 1, wingtip ribbons and over-wing condensation sheets in high-G turns.",
            SettingsTab.Visuals, World, ClientPreset.Light, master);

        SkyOpticsEnabled = s.ClientToggle("SkyOpticsEnabled", true,
            "Halo and sundogs under thin cloud, rainbows opposite the sun in showers, a glory round your shadow above a cloud deck, and meteors on clear nights.",
            "SKY OPTICS",
            "Halo and sundogs under thin cloud, rainbows opposite the sun in showers, a glory round your shadow above a cloud deck, and meteors on clear nights.",
            SettingsTab.Visuals, World, ClientPreset.Light, master);

        MissileBoomEnabled = s.ClientToggle("MissileBoomEnabled", true,
            "A supersonic missile passing close by cracks with a sonic boom as its shock cone sweeps over the camera.",
            "MISSILE BOOM",
            "A supersonic missile passing close by cracks with a sonic boom as its shock cone sweeps over you.",
            SettingsTab.Visuals, World, null, master);

        ParkedAircraftEnabled = s.ClientToggle("ParkedAircraftEnabled", true,
            "Parked AI aircraft switch their navigation lights off and leave the cockpit empty until they start up.",
            "QUIET PARKED AI",
            "Parked AI aircraft switch navigation lights off and leave the cockpit empty until they start up.",
            SettingsTab.Visuals, World, null, master);
    }
}
