using System;
using Mirage;
using Mirage.Serialization;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Net;
using BoscaliSummer.Features.Vanguard.Runtime;

namespace BoscaliSummer.Features.Vanguard.Networking
{
    [NetworkMessage]
    internal struct AlexEjection
    {
        public byte Protocol, Pod, Cell;
        public uint Owner;
    }

    internal sealed class AlexNet : ClientFeed<AlexEjection>
    {
        internal const byte ProtocolVersion = 2;

        private void Awake()
        {
            MirageSerializers.Install<AlexEjection>(
                (Action<NetworkWriter, AlexEjection>)((w, message) =>
                {
                    w.WriteByte(message.Protocol);
                    w.WritePackedUInt32(message.Owner);
                    w.WriteByte(message.Pod);
                    w.WriteByte(message.Cell);
                }),
                (Func<NetworkReader, AlexEjection>)(r =>
                {
                    byte protocol = r.ReadByte();
                    return protocol != ProtocolVersion ? new AlexEjection { Protocol = protocol } : new AlexEjection
                    {
                        Protocol = protocol, Owner = r.ReadPackedUInt32(), Pod = r.ReadByte(), Cell = r.ReadByte(),
                    };
                }));
        }

        internal static void Publish(Aircraft owner, byte pod, byte cell) =>
            NetFeed.Broadcast(new AlexEjection { Protocol = ProtocolVersion, Owner = owner.persistentID.Id, Pod = pod, Cell = cell });

        protected override void Receive(INetworkPlayer sender, AlexEjection message)
        {
            if (message.Protocol != ProtocolVersion || GameAccess.IsServer()) return;
            if (UnitRegistry.TryGetUnit(new PersistentID { Id = message.Owner }, out Unit unit) && unit is Aircraft owner)
                AlexService.Mirror(owner, message.Pod, message.Cell);
        }
    }
}
