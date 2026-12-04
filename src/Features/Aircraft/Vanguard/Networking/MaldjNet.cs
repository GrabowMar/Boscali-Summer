using System;
using Mirage;
using Mirage.Serialization;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Net;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Presentation;

namespace BoscaliSummer.Features.Vanguard.Networking
{
    [NetworkMessage]
    internal struct MaldjEvent
    {
        public byte Protocol, Kind;
        public uint Owner, Target;
        public Vector3 Position;
    }

    internal sealed class MaldjNet : ClientFeed<MaldjEvent>
    {
        internal const byte ProtocolVersion = 1;
        internal const byte TargetLost = 0, Burst = 1;

        private void Awake()
        {
            MirageSerializers.Install<MaldjEvent>(
                (Action<NetworkWriter, MaldjEvent>)((w, v) =>
                {
                    w.WriteByte(v.Protocol);
                    w.WriteByte(v.Kind);
                    w.WritePackedUInt32(v.Owner);
                    w.WritePackedUInt32(v.Target);
                    if (v.Kind == Burst) w.WriteVector3(v.Position);
                }),
                (Func<NetworkReader, MaldjEvent>)(r =>
                {
                    byte protocol = r.ReadByte();
                    if (protocol != ProtocolVersion) return new MaldjEvent { Protocol = protocol };
                    var message = new MaldjEvent
                    {
                        Protocol = protocol, Kind = r.ReadByte(), Owner = r.ReadPackedUInt32(), Target = r.ReadPackedUInt32(),
                    };
                    if (message.Kind == Burst) message.Position = r.ReadVector3();
                    return message;
                }));
        }

        public static void Send(byte kind, Unit owner, Unit target, GlobalPosition here)
        {
            if (!GameAccess.IsServer()) return;
            var message = new MaldjEvent
            {
                Protocol = ProtocolVersion, Kind = kind, Position = here.AsVector3(),
                Owner = owner != null ? owner.persistentID.Id : 0u,
                Target = target != null ? target.persistentID.Id : 0u,
            };
            Show(message);
            NetFeed.Broadcast(message);
        }

        protected override void Receive(INetworkPlayer sender, MaldjEvent message)
        {
            if (message.Protocol != ProtocolVersion || message.Kind > Burst || GameAccess.IsServer()) return;
            if (message.Kind == Burst && (!float.IsFinite(message.Position.x) || !float.IsFinite(message.Position.y) ||
                !float.IsFinite(message.Position.z))) return;
            Show(message);
        }

        private static void Show(MaldjEvent message)
        {
            if (message.Kind == Burst)
                MaldjPulse.Play(new GlobalPosition(message.Position.x, message.Position.y, message.Position.z));
            if (!GameManager.GetLocalAircraft(out Aircraft local) || local == null || local.disabled) return;
            bool affected = message.Kind == Burst && message.Target == local.persistentID.Id;
            if (affected)
                VisorEvents.EmpUntil = Mathf.Max(VisorEvents.EmpUntil, Time.time + MaldjShadow.BurstSeconds);
            if ((affected || message.Owner == local.persistentID.Id) && ModuleServices.TryGet(out IHudBoard board))
            {
                VanguardHudFeeds.DeclareChannel(MaldjHud.Channel, "SHADOW");
                board.Notice(MaldjHud.Channel, affected ? HudTone.Warning : HudTone.Info,
                    affected ? "EMP DISRUPTION" : message.Kind == Burst ? "SHADOW EMP BURST" : "SHADOW TARGET LOST",
                    message.Kind == Burst && !affected ? "TARGET ELECTRONICS JAMMED" : null);
            }
        }
    }
}
