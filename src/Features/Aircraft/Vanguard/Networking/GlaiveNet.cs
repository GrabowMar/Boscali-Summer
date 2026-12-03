using System;
using Mirage;
using Mirage.Serialization;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Net;
using BoscaliSummer.Features.Vanguard.Runtime;

namespace BoscaliSummer.Features.Vanguard.Networking
{
    [NetworkMessage]
    internal struct GlaiveState
    {
        public byte Protocol;
        public uint MissileId, Shots, LasedId;
        public byte Phase, Spotted;
        public float Yaw,Pitch,Slide;
    }

    internal sealed class GlaiveNet : ClientFeed<GlaiveState>
    {
        internal const byte ProtocolVersion = 4;

        private void Awake()
        {
            MirageSerializers.Install<GlaiveState>(
                (Action<NetworkWriter,GlaiveState>)((w,v) =>
                {
                    w.WriteByte(v.Protocol);
                    w.WritePackedUInt32(v.MissileId);
                    w.WriteByte(v.Phase);
                    w.WriteSingle(v.Yaw); w.WriteSingle(v.Pitch);
                    w.WritePackedUInt32(v.Shots);
                    w.WriteSingle(v.Slide);
                    w.WriteByte(v.Spotted);
                    w.WritePackedUInt32(v.LasedId);
                }),
                (Func<NetworkReader,GlaiveState>)(r =>
                {
                    byte protocol=r.ReadByte();
                    if (protocol != ProtocolVersion) return new GlaiveState { Protocol=protocol };
                    return new GlaiveState
                    {
                        Protocol=protocol, MissileId=r.ReadPackedUInt32(), Phase=r.ReadByte(),
                        Yaw=r.ReadSingle(),Pitch=r.ReadSingle(),Shots=r.ReadPackedUInt32(),Slide=r.ReadSingle(),
                        Spotted=r.ReadByte(), LasedId=r.ReadPackedUInt32(),
                    };
                }));
        }

        public override void ResetForScene() => GlaiveDrone.ResetScene();

        protected override void Receive(INetworkPlayer sender, GlaiveState state)
        {
            if (state.Protocol != ProtocolVersion || GameAccess.IsServer() || state.Shots > Domain.GlaiveProfile.Rounds) return;
            if (!UnitRegistry.TryGetUnit(new PersistentID { Id=state.MissileId },out Unit unit) ||
                !(unit is Missile missile) || missile.disabled || missile.definition == null) return;
            GlaiveDrone drone = GlaiveDrone.Attach(missile);
            if (drone != null) drone.Receive(state);
        }
    }
}
