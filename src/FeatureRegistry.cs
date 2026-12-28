using System.Collections.Generic;

namespace BoscaliSummer;

/// <summary>The list of all switchable gameplay extensions the mod creates at start; an extension that is not listed here never loads.</summary>
internal static class FeatureRegistry
{
    public static FeatureModule[] Compose(SettingsRegistry settings)
    {
        FeatureModule[] candidates =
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

        var active = new List<FeatureModule>(candidates.Length);
        for (int i = 0; i < candidates.Length; i++)
        {
            FeatureModule candidate = candidates[i];
            if (candidate.IsAvailable(settings))
                active.Add(candidate);
        }
        return active.Count == candidates.Length ? candidates : active.ToArray();
    }
}
