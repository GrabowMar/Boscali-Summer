using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Ops;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed partial class CyberService
    {
        private int opsEffectSerial;

        internal event Action<FactionHQ, CyberEvent, int> Observed;

        internal bool DataCenterUp(FactionHQ owner) => TryDesk(owner, out CyberDesk desk) && desk.Anchors.DataCenterUp;

        internal bool TryDataCenterSpot(FactionHQ owner, out GlobalPosition spot, out Airbase parent)
        {
            spot = default; parent = null;
            if (owner == null || !factions.TryGetValue(owner, out FactionCyber f)) return false;
            foreach (AnchorSlot slot in f.Slots)
            {
                if (slot.Kind != AnchorKind.DataCenter || slot.Unit == null || f.Anchors.Health(slot.Kind, slot.Index) == AnchorHealth.Down) continue;
                spot = slot.Unit.transform.position.ToGlobalPosition();
                parent = slot.Parent;
                return true;
            }
            return false;
        }

        internal bool TryNodeTarget(FactionHQ owner, int nodeId, out OpTarget target)
        {
            target = default;
            if (!TryDesk(owner, out CyberDesk desk)) return false;
            foreach (CyberNode n in desk.Visible)
                if (n.Id == nodeId && n.Kind == NodeKind.SamC2) { target = new OpTarget(n.Id, n.X, n.Z, n.Victim); return true; }
            return false;
        }

        internal bool EnemyTruckWithin(int victimKey, float x, float z, float metres)
        {
            if (victimKey == 0) return false;
            var trucks = new List<EwSource>(AnchorRules.MaxTrucks);
            foreach (var pair in factions)
            {
                if (manager.FactionKeyOf(pair.Key) != victimKey) continue;
                pair.Value.Anchors.CopyTrucks(trucks);
                foreach (EwSource t in trucks) if (CyberGraph.InReach(t.X, t.Z, x, z, metres)) return true;
            }
            return false;
        }

        internal bool AddSamNetFail(FactionHQ owner, in OpTarget target, float seconds)
        {
            if (!TryDesk(owner, out CyberDesk desk) || !float.IsFinite(seconds) || seconds <= 0f) return false;
            float now = SupportManager.MissionNow();
            int id = 1000000 + (++opsEffectSerial);
            bool added = desk.Effects.Add(new CyberEffect(EffectKind.SamBlock, EffectSource.Package, id, manager.FactionKeyOf(owner), target.Victim, target.X, target.Z, 3000f, 0u, 1f, now + seconds));
            if (added) BlocksLive = true;
            return added;
        }

        private int VictimOf(FactionCyber f, CyberEvent e)
        {
            if (e.Kind != CyberEventKind.NodeHeld || e.Node != NodeKind.DataCenter) return 0;
            foreach (CyberNode n in f.Desk.Visible) if (n.Id == e.NodeId) return n.Victim;
            return 0;
        }
    }
}
