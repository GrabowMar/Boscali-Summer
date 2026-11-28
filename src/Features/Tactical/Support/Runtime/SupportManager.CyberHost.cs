using NuclearOption.Networking;
using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed partial class SupportManager
    {
        private CyberService cyber;

        internal CyberService Cyber => cyber;

        internal void AttachCyber(CyberService service) => cyber = service;

        internal CyberOutcome CyberSpend(FactionHQ owner, ulong op, int cr, out int detail)
        {
            detail = 0;
            if (cr <= 0 || BypassRequirements) return CyberOutcome.None;

            if (op == SpaceContacts.WatchOfficerId) return CyberOutcome.None;
            Player player = FindPlayer(owner, op);
            if (player == null) return CyberOutcome.Unavailable;
            if (TrySpendAllocation(player, cr)) return CyberOutcome.None;
            detail = cr;
            return CyberOutcome.LowCredit;
        }

        internal void CyberRefund(FactionHQ owner, ulong op, int cr)
        {
            if (cr <= 0 || BypassRequirements || op == SpaceContacts.WatchOfficerId) return;
            RefundAllocation(FindPlayer(owner, op), cr);
        }

        internal CyberOutcome PostCyberPackage(FactionHQ owner, ulong op, in CyberNode node, in PackageDef def, float effort)
        {
            if (space == null || !space.TryGetDesk(owner, out TaskedDesk desk)) return CyberOutcome.NoBoard;

            TaskedResult r = op == SpaceContacts.WatchOfficerId ? desk.PostWatchOfficerPackage(def.Action, node.Id, node.X, node.Z)
                : desk.PostPackage(op, def.Action, node.Id, node.X, node.Z, effort);
            if (r.Outcome == TaskedOutcome.Posted) return CyberOutcome.None;
            if (r.Outcome == TaskedOutcome.NotPosted)

                return desk.Board.Count < 6 ? CyberOutcome.AlreadyPosted : CyberOutcome.BoardFull;
            return CyberOutcome.Unavailable;
        }
    }
}
