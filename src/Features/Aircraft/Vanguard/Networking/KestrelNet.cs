using System;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Net;
using BoscaliSummer.Features.Vanguard.Presentation;
using BoscaliSummer.Features.Vanguard.Runtime;

namespace BoscaliSummer.Features.Vanguard.Networking
{
    [NetworkMessage]
    internal struct KestrelState
    {
        public byte Protocol;
        public uint MissileId, StationLeft, LasedId;
        public byte Phase, Spotted;
    }

    internal sealed class KestrelNet : ClientFeed<KestrelState>
    {
        internal const byte ProtocolVersion = 1;

        private void Awake()
        {
            MirageSerializers.Strict.Install<KestrelState>(
                (Action<NetworkWriter, KestrelState>)((w, v) =>
                {
                    w.WriteByte(v.Protocol);
                    w.WritePackedUInt32(v.MissileId);
                    w.WriteByte(v.Phase);
                    w.WritePackedUInt32(v.StationLeft);
                    w.WriteByte(v.Spotted);
                    w.WritePackedUInt32(v.LasedId);
                }),
                (Func<NetworkReader, KestrelState>)(r =>
                {
                    byte protocol = r.ReadByte();
                    if (protocol != ProtocolVersion) return new KestrelState { Protocol = protocol };
                    return new KestrelState
                    {
                        Protocol = protocol, MissileId = r.ReadPackedUInt32(), Phase = r.ReadByte(),
                        StationLeft = r.ReadPackedUInt32(), Spotted = r.ReadByte(), LasedId = r.ReadPackedUInt32(),
                    };
                }));
        }

        protected override void Receive(INetworkPlayer sender, KestrelState state)
        {
            if (state.Protocol != ProtocolVersion || GameAccess.IsServer()) return;
            if (!UnitRegistry.TryGetUnit(new PersistentID { Id = state.MissileId }, out Unit unit) ||
                !(unit is Missile missile) || missile.disabled || missile.definition == null) return;
            KestrelDrone.Attach(missile)?.Receive(state);
        }
    }
}
