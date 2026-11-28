using BoscaliSummer.Modules.Support.Domain.Ops;
using BoscaliSummer.Modules.Support.Domain.Space;
using UnityEngine;
using NuclearOption.Networking;

namespace BoscaliSummer.Modules.Support.Runtime
{
    /// <summary>
    /// OPERATIONS on the manager. Host side: the refund of a failed operation and the answer to the retired verbs. Client side: the mirror of the local player's own faction;
    /// a verdict arrives through <see cref="SpaceReplied"/> like every SPACE reply.
    /// </summary>
    internal sealed partial class SupportManager
    {
        private OpsService ops;
        private readonly OpsMirror opsMirror = new OpsMirror();
        private MirrorFeed<OpsStateData> opsFeed;

        internal OpsService Ops => ops;
        internal void AttachOps(OpsService service) => ops = service;

        /// <summary>The local player's faction OPERATIONS view as the host last told it (own faction only; flights are everyone's, pings the enemies').</summary>
        internal OpsMirror OpsMirror => opsMirror;

        /// <summary>The player (by identity) is still in the faction.</summary>
        internal bool InFaction(FactionHQ owner, ulong op) => FindPlayer(owner, op) != null;

        /// <summary>The faction's share of the map objectives it holds (held plus half the contested, over every ground airbase); the ASAT victim is the other faction with the chosen bird and the highest share.</summary>
        internal float ObjectiveShare(FactionHQ hq)
        {
            if (hq == null) return 0f;
            ObjectiveCount c = Census(hq);
            if (c.n <= 0) return float.NaN;
            return Mathf.Clamp01((Mathf.Max(0, c.held) + 0.5f * Mathf.Max(0, c.contested)) / c.n);
        }

        /// <summary>A cancelled or broken operation gives back what was put in: allocation to the member, funds to an AI faction.</summary>
        internal void OpsRefund(FactionHQ owner, ulong op, int cr)
        {
            if (cr <= 0 || BypassRequirements) return;
            if (op == SpaceContacts.WatchOfficerId) { owner?.AddFunds(cr); return; } // back into the treasury it came from
            RefundAllocation(FindPlayer(owner, op), cr);
        }

        /// <summary>A retired FUND, PLAN or CANCEL from a transport-authenticated player (host only): answered UNAVAILABLE, or OFFLINE without a desk.</summary>
        internal OpResult RunOpsVerb(Player player, in SpaceCommand command) =>
            ops != null ? ops.Verb(player, command) : new OpResult(OpOutcome.Unavailable);

        /// <summary>The NET or SOF page is on screen: while it is, the feed asks the host for a state.</summary>
        internal MirrorFeed<OpsStateData> OpsFeed => opsFeed ??= new MirrorFeed<OpsStateData>(opsMirror, SpaceCommandKind.OpSync);
    }
}
