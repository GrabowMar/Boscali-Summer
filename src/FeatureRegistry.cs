using System.Collections.Generic;

namespace BoscaliSummer;

internal static class FeatureRegistry
{
    public static FeatureModule[] Compose(SettingsRegistry settings)
    {
        var modules = new List<FeatureModule>(10)
        {
            new Features.Airframes.AircraftModule(),
            new Features.Cockpit.CockpitModule(),
            new Features.Wing.WingModule(),
            new Features.Command.CommandModule(),
            new Features.Support.SupportModule(),
            new Features.Theater.TheaterModule(),
            new Features.World.WorldModule(),
            new Features.Radio.RadioModule(),
            new Features.Mission.MissionModule(),
            new Features.Multiplayer.MultiplayerModule(),
        };
        return modules.FindAll(m => m.IsAvailable(settings)).ToArray();
    }
}
