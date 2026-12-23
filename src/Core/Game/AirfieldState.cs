using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Game;

/// <summary>Can this faction fly from this airfield now? Walks every hangar, so ask a few times a second at most.</summary>
internal static class AirfieldState
{
    internal static AirfieldUse Use(Airbase field, FactionHQ hq)
    {
        if (field.CurrentHQ != hq) return field.CurrentHQ != null ? AirfieldUse.Enemy : AirfieldUse.Neutral;
        if (field.disabled) return AirfieldUse.OutOfAction;
        if (!field.AnyHangarsAvailable()) return AirfieldUse.NoHangars;
        if (Types(field, null, out _) == 0) return AirfieldUse.NoAircraft;
        foreach (Hangar bay in field.hangars)
            if (bay != null && bay.Available) return AirfieldUse.Open;
        return AirfieldUse.Busy;
    }

    /// <summary>How many aircraft types its owner can take out of it, and whether <paramref name="wanted"/> is one.</summary>
    internal static int Types(Airbase field, AircraftDefinition wanted, out bool has)
    {
        int types = 0;
        has = false;
        foreach (AircraftDefinition type in field.GetAvailableAircraft())
        {
            // An April Fools aircraft stands in the hangars all year, but the game shows it only in its own missions.
            if (type == null || type.NotAllowed(MissionManager.AllowEventContent) || field.CurrentHQ.restrictedAircraft.Contains(type.jsonKey)) continue;
            types++;
            has |= type == wanted;
        }
        return types;
    }
}
