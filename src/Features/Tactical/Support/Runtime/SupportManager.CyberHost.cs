using NuclearOption.Networking;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed partial class SupportManager
    {
        private CyberService cyber;
        private readonly CyberMirror cyberMirror = new CyberMirror();
        private MirrorFeed<CyberStateData> cyberFeed;

        internal CyberMirror CyberMirror => cyberMirror;

        internal MirrorFeed<CyberStateData> CyberFeed => cyberFeed ??= new MirrorFeed<CyberStateData>(cyberMirror, SpaceCommandKind.CyberSync);

        internal int CyberHop(int nodeId) => SendCyber(SpaceCommandKind.CyberHop, nodeId);

        internal int CyberBurn(int nodeId) => SendCyber(SpaceCommandKind.CyberBurn, nodeId);

        internal int CyberDrop(int nodeId) => SendCyber(SpaceCommandKind.CyberDrop, nodeId);

        internal int CyberPurge() => SendSpace(SpaceCommandKind.CyberPurge, 0, null);

        private int SendCyber(SpaceCommandKind kind, int nodeId) => nodeId < 0 ? 0 : SendSpace(kind, nodeId, null);

        internal bool CyberExploit(FactionHQ owner)
        {
            if (owner == null) return false;
            if (GameAccess.IsServer()) return cyber != null && cyber.HoldsAnyNode(owner);
            return cyberMirror.HoldsAnyNode && GameManager.GetLocalPlayer<Player>(out Player local) && local != null && ReferenceEquals(local.HQ, owner);
        }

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
