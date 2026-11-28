using System;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Net;
using BoscaliSummer.Features.Vanguard.Presentation;

namespace BoscaliSummer.Features.Vanguard.Networking
{
    [NetworkMessage]
    internal struct MaldxEvent
    {
        public byte Protocol, Kind;
        public uint Bait, Launcher, Site;
        public int Count;
    }

    internal sealed class MaldxNet : MonoBehaviour, ISceneService
    {
        internal const byte ProtocolVersion = 1;
        internal const byte Airborne = 0, Exposed = 1, Down = 2, Chaffed = 3;
        private HandlerSlot slot;
        private HandlerSlot ClientHandlers => slot ??= HandlerSlot.Of<MaldxEvent>(Receive);
        private float nextRegistration;

        private void Awake()
        {
            MirageSerializers.Strict.Install<MaldxEvent>(
                (Action<NetworkWriter, MaldxEvent>)((w, v) =>
                {
                    w.WriteByte(v.Protocol);
                    w.WriteByte(v.Kind);
                    w.WritePackedUInt32(v.Bait);
                    w.WritePackedUInt32(v.Launcher);
                    w.WritePackedUInt32(v.Site);
                    w.WritePackedInt32(v.Count);
                }),
                (Func<NetworkReader, MaldxEvent>)(r =>
                {
                    byte protocol = r.ReadByte();
                    if (protocol != ProtocolVersion) return new MaldxEvent { Protocol = protocol };
                    return new MaldxEvent
                    {
                        Protocol = protocol, Kind = r.ReadByte(), Bait = r.ReadPackedUInt32(),
                        Launcher = r.ReadPackedUInt32(), Site = r.ReadPackedUInt32(), Count = r.ReadPackedInt32(),
                    };
                }));
        }

        public void ResetForScene() { }

        private void Update()
        {
            NetFeed.Poll(ClientHandlers, ref nextRegistration);
        }

        internal static void Send(byte kind, Missile bait, Unit launcher, uint site, int count)
        {
            var e = new MaldxEvent
            {
                Protocol = ProtocolVersion, Kind = kind, Site = site, Count = count,
                Bait = bait != null ? bait.persistentID.Id : 0u,
                Launcher = launcher != null ? launcher.persistentID.Id : 0u,
            };
            MaldxHud.Show(e);
            NetFeed.Broadcast(e);
        }

        private void Receive(INetworkPlayer sender, MaldxEvent e)
        {
            if (e.Protocol != ProtocolVersion || GameAccess.IsServer() || e.Kind > Chaffed) return;
            MaldxHud.Show(e);
        }

        private void OnDestroy() => ClientHandlers.Release();
    }
}
