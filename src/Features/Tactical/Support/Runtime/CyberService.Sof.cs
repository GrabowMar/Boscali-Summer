using System.Collections.Generic;
using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Sof;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed partial class CyberService
    {
        internal bool IsAnchorUnit(Unit unit)
        {
            if (spawner.Owns(unit)) return true;
            if (unit == null) return false;
            foreach (var pair in factions)
                if (pair.Key == unit.NetworkHQ)
                    foreach (AnchorSlot slot in pair.Value.Slots)
                        if (slot.Unit == unit) return true;
            return false;
        }

        internal bool HoldsNodeNear(FactionHQ owner, float x, float z, float metres)
        {
            if (!TryDesk(owner, out CyberDesk desk)) return false;
            foreach (CyberNode n in desk.Visible)
                if (desk.Network.Holds(n.Id) && CyberGraph.InReach(n.X, n.Z, x, z, metres)) return true;
            return false;
        }

        internal bool AddTraceCut(FactionHQ owner, int sourceId, float seconds)
        {
            if (!TryDesk(owner, out CyberDesk desk)) return false;
            return desk.Effects.Add(CyberPackages.Tap(manager.FactionKeyOf(owner), sourceId, seconds, SupportManager.MissionNow()));
        }

        internal int EnemyIntrusionCount(FactionHQ viewer)
        {
            int n = 0;
            foreach (var pair in factions) if (pair.Key != viewer) n += pair.Value.Desk.Network.Active.Count;
            return n;
        }

        internal void CollectEnemyAnchors(FactionHQ viewer, List<KeyValuePair<AnchorSub, Unit>> into)
        {
            foreach (var pair in factions)
            {
                if (pair.Key == viewer) continue;
                foreach (AnchorSlot s in pair.Value.Slots)
                    if (s.Unit != null) into.Add(new KeyValuePair<AnchorSub, Unit>(s.Kind == AnchorKind.EwTruck ? AnchorSub.EwTruck : AnchorSub.DataCenter, s.Unit));
            }
        }
    }
}
