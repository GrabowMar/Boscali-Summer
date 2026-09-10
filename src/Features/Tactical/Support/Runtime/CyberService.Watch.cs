using BoscaliSummer.Features.Support.Domain.Cyber;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed partial class CyberService
    {
        internal bool TryBestSamNode(FactionHQ owner, out int nodeId)
        {
            nodeId = 0;
            if (!TryDesk(owner, out CyberDesk desk)) return false;
            float bestFront = float.PositiveInfinity;
            foreach (CyberNode n in desk.Visible)
                if (n.Kind == NodeKind.SamC2 && (nodeId == 0 || n.FrontDistance < bestFront || (n.FrontDistance == bestFront && n.Id < nodeId))) { nodeId = n.Id; bestFront = n.FrontDistance; }
            return nodeId != 0;
        }
    }
}
