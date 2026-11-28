using BoscaliSummer.Features.Support.Domain.Sof;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed partial class SofService
    {
        internal bool TryGroundInfo(FactionHQ owner, uint key, out float value, out WatchKind kind)
        {
            value = 0f; kind = WatchKind.Other;
            if (owner == null || !factions.TryGetValue(owner, out FactionSof f) || !f.Obs.TryUnit(key, out Unit unit) || unit == null || unit.disabled) return false;
            UnitDefinition definition = unit.definition;
            if (definition == null) return false;
            value = definition.value;
            kind = WatchOfficerPolicy.KindOf(definition.code, definition.roleIdentity.antiSurface, definition.roleIdentity.antiAir);
            return true;
        }

        internal int FirstHeldId(FactionHQ owner) => TryDesk(owner, out SofDesk desk) && desk.Held.Count > 0 ? desk.Held[0].Id : 0;
    }
}
