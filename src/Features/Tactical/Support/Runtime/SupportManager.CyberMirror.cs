using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed partial class SupportManager
    {
        private readonly CyberMirror cyberMirror = new CyberMirror();
        private MirrorFeed<CyberStateData> cyberFeed;

        internal CyberMirror CyberMirror => cyberMirror;

        internal MirrorFeed<CyberStateData> CyberFeed => cyberFeed ??= new MirrorFeed<CyberStateData>(cyberMirror, SpaceCommandKind.CyberSync);

        internal int CyberHop(int nodeId) => SendCyber(SpaceCommandKind.CyberHop, nodeId);

        internal int CyberBurn(int nodeId) => SendCyber(SpaceCommandKind.CyberBurn, nodeId);

        internal int CyberDrop(int nodeId) => SendCyber(SpaceCommandKind.CyberDrop, nodeId);

        internal int CyberPurge() => SendSpace(SpaceCommandKind.CyberPurge, 0, null);

        private int SendCyber(SpaceCommandKind kind, int nodeId) => nodeId < 0 ? 0 : SendSpace(kind, nodeId, null);
    }
}
