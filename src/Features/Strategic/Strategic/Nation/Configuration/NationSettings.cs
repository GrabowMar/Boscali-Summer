using BepInEx.Configuration;

namespace BoscaliSummer.Features.Strategic.Nation.Configuration
{
    internal sealed class NationSettings
    {
        public ConfigEntry<bool> Enabled { get; }
        public ConfigEntry<float> StartingStock { get; }
        public ConfigEntry<int> FactoryCost { get; }

        public NationSettings(ConfigFile config)
        {
            const string section = "Nation";
            Enabled = config.Bind(section, "Enabled", true,
                "Run the nation layer in Escalation, Terminal Control and Domination: factories produce the stock, and war support, a doctrine and the cabinet move the war.");
            StartingStock = config.Bind(section, "StartingStock", 0.5f,
                new ConfigDescription("Share of the mission's own aircraft and vehicle stock each faction starts with. The rest has to be produced.",
                    new AcceptableValueRange<float>(0.25f, 1f)));
            FactoryCost = config.Bind(section, "FactoryCost", 2500,
                new ConfigDescription("Faction funds a new factory costs.", new AcceptableValueRange<int>(1000, 20000)));
        }
    }
}
