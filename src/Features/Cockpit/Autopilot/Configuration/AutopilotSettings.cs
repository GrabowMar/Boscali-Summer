using BepInEx.Configuration;
using BoscaliSummer.Features.Autopilot.Domain;

namespace BoscaliSummer.Features.Autopilot.Configuration
{
    internal sealed class AutopilotSettings
    {
        public ConfigEntry<bool> Enabled { get; }
        public ConfigEntry<bool> IlsHud { get; }
        public ConfigEntry<float> GlideslopeDegrees { get; }
        public ConfigEntry<KeyboardShortcut>[] HoldKeys { get; set; }

        public AutopilotSettings(ConfigFile config)
        {
            Enabled = config.Bind("Autopilot", "Enabled", true,
                "Your own aircraft's autopilot: the holds (LVL / HDG / ALT / VS / SPD / NAV, keys under [Keys] Autopilot*) and " +
                "AUTOLAND in the interaction menu. Client-local: flies only your aircraft, " +
                "never commands other aircraft, and yields to manual stick input.");
            IlsHud = config.Bind("Autopilot", "IlsHud", true,
                "When landing gear is down near a field, show the APPROACH page (runway funnel, " +
                "localizer / glideslope, speed) on the HUD's TAC BOARD while you fly the approach by hand.");
            GlideslopeDegrees = config.Bind("Autopilot", "GlideslopeDegrees", IlsGuidance.DefaultSlope,
                new ConfigDescription(
                    "ILS glideslope angle in degrees for the hand-flown APPROACH page (the landing autopilot flies its own slope).",
                    new AcceptableValueRange<float>(IlsGuidance.MinSlope, IlsGuidance.MaxSlope)));
        }

        public float Slope => IlsGuidance.ClampSlope(GlideslopeDegrees.Value);
    }
}
