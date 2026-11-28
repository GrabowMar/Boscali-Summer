using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Sof;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed partial class SupportManager
    {
        private SofService sof;
        private readonly SofMirror sofMirror = new SofMirror();
        private MirrorFeed<SofStateData> sofFeed;

        internal SofMirror SofMirror => sofMirror;

        internal MirrorFeed<SofStateData> SofFeed => sofFeed ??= new MirrorFeed<SofStateData>(sofMirror, SpaceCommandKind.SofSync);

        internal int SofSweep() => SendSpace(SpaceCommandKind.SofSweep, 0, null);

        internal int SofOrder(int slot, TeamVerb verb) => slot < 0 || slot >= SofRules.MaxTeams ? 0 : SendSpace(SpaceCommandKind.SofOrder, SofCodes.PackOrder(slot, verb), null);

        internal int SofMission(int slot, MissionKind kind, int targetId, float x, float z) =>
            slot < 0 || slot >= SofRules.MaxTeams || kind == MissionKind.None ? 0 :
            SendSpace(SpaceCommandKind.SofMission, 0, new[] { SofCodes.PackMission(slot, kind), kind == MissionKind.Recon ? SofCodes.PackPoint(x, z) : targetId });

        internal SofService Sof => sof;

        internal void AttachSof(SofService service) => sof = service;

        internal SofOutcome SofSpend(FactionHQ owner, ulong op, int cr, out int detail)
        {
            CyberOutcome o = CyberSpend(owner, op, cr, out detail);
            return o == CyberOutcome.None ? SofOutcome.None : o == CyberOutcome.LowCredit ? SofOutcome.LowCredit : o == CyberOutcome.Frozen ? SofOutcome.Frozen : SofOutcome.Unavailable;
        }

        internal void SofRefund(FactionHQ owner, ulong op, int cr) => CyberRefund(owner, op, cr);

        internal void SofPay(FactionHQ owner, ulong pilot, int cr)
        {
            if (owner == null || pilot == 0 || cr <= 0) return;
            RefundAllocation(FindPlayer(owner, pilot), cr);
        }

        internal bool PostSofPost(FactionHQ owner, SupportActionId action, int slot, float x, float z, ulong maker)
        {
            if (space == null || !space.TryGetDesk(owner, out TaskedDesk desk) || maker == 0) return false;
            TaskedResult r = maker == SpaceContacts.WatchOfficerId ? desk.PostWatchOfficerPackage(action, slot + 1, x, z) : desk.PostPackage(maker, action, slot + 1, x, z, 1f);
            return r.Outcome == TaskedOutcome.Posted;
        }

        internal void WithdrawSofPost(FactionHQ owner, SupportActionId action, int slot)
        {
            if (space != null && space.TryGetDesk(owner, out TaskedDesk desk)) desk.WithdrawPost(action, slot + 1);
        }
    }
}
