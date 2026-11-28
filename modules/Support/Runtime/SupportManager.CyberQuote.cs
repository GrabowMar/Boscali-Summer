using BoscaliSummer.Core.Game;
using NuclearOption.Networking;

namespace BoscaliSummer.Modules.Support.Runtime
{
    internal sealed partial class SupportManager
    {
        internal bool CyberExploit(FactionHQ owner)
        {
            if (owner == null) return false;
            if (GameAccess.IsServer()) return cyber != null && cyber.HoldsAnyNode(owner);
            return cyberMirror.HoldsAnyNode && GameManager.GetLocalPlayer<Player>(out Player local) && local != null && ReferenceEquals(local.HQ, owner);
        }
    }
}
