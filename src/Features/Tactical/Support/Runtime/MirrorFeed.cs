using BoscaliSummer.Modules.Support.Domain.Space;
using BoscaliSummer.Modules.Support.Networking;
using UnityEngine;

namespace BoscaliSummer.Modules.Support.Runtime
{
    internal sealed class MirrorFeed<T> where T : FactionStateData<T>, new()
    {
        private readonly FactionMirror<T> mirror;
        private readonly SpaceCommandKind sync;
        private bool wanted;
        private float nextSync;

        public MirrorFeed(FactionMirror<T> mirror, SpaceCommandKind sync) { this.mirror = mirror; this.sync = sync; }

        public void Receive(T data)
        {
            if (data == null || data.Protocol != SupportNet.ProtocolVersion) return;
            mirror.Apply(data, SupportNet.ProtocolVersion, SupportManager.MissionNow(), SupportManager.LocalFactionWire());
        }

        public void Want(bool on)
        {
            if (on && !wanted) nextSync = 0f;
            wanted = on;
        }

        public void Update(SupportNet network)
        {
            if (!wanted || mirror.Known) return;
            float t = Time.unscaledTime;
            if (t < nextSync) return;
            nextSync = t + 2f;
            network.RequestSpace(new SpaceCommand(SupportNet.ProtocolVersion, sync, 0));
        }
    }
}
