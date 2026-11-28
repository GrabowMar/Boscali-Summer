using UnityEngine;
using NuclearOption.Networking;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed partial class SupportManager
    {
        private OpsService ops;
        private readonly OpsMirror opsMirror = new OpsMirror();
        private MirrorFeed<OpsStateData> opsFeed;

        internal OpsService Ops => ops;
        internal void AttachOps(OpsService service) => ops = service;

        internal OpsMirror OpsMirror => opsMirror;

        internal bool InFaction(FactionHQ owner, ulong op) => FindPlayer(owner, op) != null;

        internal float ObjectiveShare(FactionHQ hq)
        {
            if (hq == null) return 0f;
            ObjectiveCount c = Census(hq);
            if (c.n <= 0) return float.NaN;
            return Mathf.Clamp01((Mathf.Max(0, c.held) + 0.5f * Mathf.Max(0, c.contested)) / c.n);
        }

        internal void OpsRefund(FactionHQ owner, ulong op, int cr)
        {
            if (cr <= 0 || BypassRequirements) return;
            if (op == SpaceContacts.WatchOfficerId) { owner?.AddFunds(cr); return; }
            RefundAllocation(FindPlayer(owner, op), cr);
        }

        internal OpResult RunOpsVerb(Player player, in SpaceCommand command) =>
            ops != null ? ops.Verb(player, command) : new OpResult(OpOutcome.Unavailable);

        internal MirrorFeed<OpsStateData> OpsFeed => opsFeed ??= new MirrorFeed<OpsStateData>(opsMirror, SpaceCommandKind.OpSync);
    }
}
