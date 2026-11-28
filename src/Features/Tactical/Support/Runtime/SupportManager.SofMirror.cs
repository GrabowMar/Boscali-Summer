using BoscaliSummer.Features.Support.Domain.Sof;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed partial class SupportManager
    {
        private readonly SofMirror sofMirror = new SofMirror();
        private MirrorFeed<SofStateData> sofFeed;

        internal SofMirror SofMirror => sofMirror;

        internal MirrorFeed<SofStateData> SofFeed => sofFeed ??= new MirrorFeed<SofStateData>(sofMirror, SpaceCommandKind.SofSync);

        internal int SofSweep() => SendSpace(SpaceCommandKind.SofSweep, 0, null);

        internal int SofOrder(int slot, TeamVerb verb) => slot < 0 || slot >= SofRules.MaxTeams ? 0 : SendSpace(SpaceCommandKind.SofOrder, SofCodes.PackOrder(slot, verb), null);

        internal int SofMission(int slot, MissionKind kind, int targetId, float x, float z) =>
            slot < 0 || slot >= SofRules.MaxTeams || kind == MissionKind.None ? 0 :
            SendSpace(SpaceCommandKind.SofMission, 0, new[] { SofCodes.PackMission(slot, kind), kind == MissionKind.Recon ? SofCodes.PackPoint(x, z) : targetId });
    }
}
