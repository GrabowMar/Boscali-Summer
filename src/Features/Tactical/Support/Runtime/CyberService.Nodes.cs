using System.Collections.Generic;
using NuclearOption.Networking;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Support.Domain.Cyber;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed partial class CyberService
    {
        private const float NodeRefreshSeconds = 10f;
        private readonly List<Unit> enemyUplinks = new List<Unit>(8), enemyCenters = new List<Unit>(4);

        private sealed partial class FactionCyber
        {
            public readonly List<NodeObservation> Observed = new List<NodeObservation>(64);
            public readonly CyberObservations Observations = new CyberObservations();
            public float NextNodeRefresh;
        }

        partial void TickNodes(FactionCyber f, float now)
        {
            if (now < f.NextNodeRefresh) return;
            f.NextNodeRefresh = now + NodeRefreshSeconds;
            CollectEnemyAnchors(f.Owner);
            f.Observations.Build(f.Owner, manager.FactionKeyOf, IsAnchor, enemyUplinks, enemyCenters, f.Observed);
            f.Desk.Refresh(f.Observed);
        }

        private bool IsAnchor(Unit unit) => IsAnchorUnit(unit) || (space != null && space.Spawner.Owns(unit)) || (manager != null && manager.Sof != null && manager.Sof.IsCampUnit(unit));

        private void CollectEnemyAnchors(FactionHQ viewer)
        {
            enemyUplinks.Clear(); enemyCenters.Clear();
            foreach (var pair in factions)
            {
                if (pair.Key == viewer) continue;
                foreach (AnchorSlot s in pair.Value.Slots) if (s.Kind == AnchorKind.DataCenter && s.Unit != null) enemyCenters.Add(s.Unit);
            }
            if (space == null) return;
            var hqs = FactionRegistry.GetAllHQs();
            if (hqs == null) return;
            foreach (FactionHQ hq in hqs)
            {
                if (hq == null || hq == viewer) continue;
                foreach (Unit unit in space.UplinksFor(hq)) if (unit != null) enemyUplinks.Add(unit);
            }
        }

        internal bool HoldsAnyNode(FactionHQ owner)
        {
            if (!TryDesk(owner, out CyberDesk desk)) return false;
            foreach (CyberIntrusion x in desk.Network.Active) if (x.HeldCount > 0) return true;
            return false;
        }

        internal CyberResult Verb(Player player, CyberVerb verb, int target)
        {
            if (!GameAccess.IsServer() || player == null || player.HQ == null || manager?.Settings == null || !manager.Settings.Enabled.Value ||
                !manager.Settings.CyberEnabled.Value || !factions.TryGetValue(player.HQ, out FactionCyber f)) return new CyberResult(CyberOutcome.Unavailable);
            ulong op = PlayerIdentity.Of(player);
            if (op == PlayerIdentity.None) return new CyberResult(CyberOutcome.Unavailable);
            return verb == CyberVerb.Hop ? f.Desk.Hop(op, target) : verb == CyberVerb.Burn ? f.Desk.Burn(op, target) : verb == CyberVerb.Purge ? f.Desk.Purge(op) : f.Desk.Drop(op, target);
        }
    }
}
