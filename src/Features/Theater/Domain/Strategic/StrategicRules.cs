using System.Collections.Generic;

namespace BoscaliSummer.Features.Theater.Domain.Strategic;

internal static class ThreatLevelRules
{
    internal static byte Level(in TheaterCensus c, out TheaterThreatWhy why)
    {
        why = TheaterThreatWhy.None;
        if (!c.Known) return 0;
        int bases = c.BasesContested, sectors = c.SectorsContested, ours = c.AirFriendly, theirs = c.AirHostileTracked;
        bool airKnown = ours >= 0 && theirs >= 0;
        bool outnumbered = airKnown && theirs > ours;

        if (bases >= 2) { why = TheaterThreatWhy.BasesContested; return 1; }
        if (bases == 1 && outnumbered) { why = TheaterThreatWhy.BaseContested; return 1; }
        if (bases == 1) { why = TheaterThreatWhy.BaseContested; return 2; }
        if (airKnown && theirs >= 4 && theirs > 2 * ours) { why = TheaterThreatWhy.AirOutnumbered; return 2; }
        if (sectors >= 8) { why = TheaterThreatWhy.GroundContact; return 3; }
        if (outnumbered) { why = TheaterThreatWhy.AirOutnumbered; return 3; }
        if (theirs > 0) { why = TheaterThreatWhy.AirContact; return 4; }
        if (sectors >= 1) { why = TheaterThreatWhy.GroundContact; return 4; }
        if (bases >= 0 && airKnown && sectors >= 0) { why = TheaterThreatWhy.Nominal; return 5; }
        return 0;
    }
}

internal sealed class FactionMoraleState
{
    internal const float InitialMorale = 50f;
    internal const int MaximumFactions = 8;
    private readonly Dictionary<int, float> values = new Dictionary<int, float>();

    internal static float ContractMultiplier(float morale) =>
        morale >= 50f ? 1f + (morale - 50f) * 0.002f : 0.8f + morale * 0.004f;

    internal bool TryGet(int faction, out float morale)
    {
        if (values.TryGetValue(faction, out morale)) return true;
        if (values.Count >= MaximumFactions) return false;
        values.Add(faction, morale = InitialMorale);
        return true;
    }

    internal bool TrySet(int faction, float morale)
    {
        if (!float.IsFinite(morale) || morale < 0f || morale > 100f)
            return false;
        if (!TryGet(faction, out _)) return false;
        values[faction] = morale;
        return true;
    }

    internal void Reset() => values.Clear();
}
