using BepInEx.Configuration;

namespace BoscaliSummer.Features.Ares.Configuration
{
    internal sealed class AresSettings
    {
        public readonly ConfigEntry<bool> Enabled;

        public AresSettings(ConfigFile config)
        {
            Enabled = config.Bind("Ares", "Enabled", true,
                "ARES game-master console on the MISC screen: spawn and manage units, god powers and cheats. " +
                "Host only. Applies at the next launch.");
        }
    }
}
