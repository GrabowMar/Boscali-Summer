using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Core.Game
{
    internal static class HostileContact
    {
        internal static bool TryRead(FactionHQ hq, Unit unit, float now, out GlobalPosition position)
        {
            position = default;
            if (hq == null || unit == null || hq.trackingDatabase == null) return false;
            if (!hq.trackingDatabase.TryGetValue(unit.persistentID, out TrackingInfo info) || info == null) return false;
            if (!(now - info.lastSpottedTime <= ContactWindow.FreshSeconds)) return false;
            position = info.lastKnownPosition;
            return true;
        }
    }
}
