using System;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Net;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Presentation;
using BoscaliSummer.Features.Vanguard.Runtime;

namespace BoscaliSummer.Features.Vanguard.Networking
{
    [NetworkMessage]
    internal struct RemoraState
    {
        public byte Protocol;
        public uint Drone, Launcher;
        public byte Fired, Phase, Flares, Jams, Shots;
    }

    internal sealed class RemoraNet : ClientFeed<RemoraState>
    {
        internal const byte ProtocolVersion = 4;
        private const float ResendInterval = 2f;
        private float nextResend;

        private void Awake()
        {
            MirageSerializers.Strict.Install<RemoraState>(
                (Action<NetworkWriter, RemoraState>)((w, v) =>
                {
                    w.WriteByte(v.Protocol);
                    w.WritePackedUInt32(v.Drone);
                    w.WritePackedUInt32(v.Launcher);
                    w.WriteByte(v.Fired);
                    w.WriteByte(v.Phase);
                    w.WriteByte(v.Flares);
                    w.WriteByte(v.Jams);
                    w.WriteByte(v.Shots);
                }),
                (Func<NetworkReader, RemoraState>)(r =>
                {
                    byte protocol = r.ReadByte();
                    if (protocol != ProtocolVersion) return new RemoraState { Protocol = protocol };
                    return new RemoraState
                    {
                        Protocol = protocol, Drone = r.ReadPackedUInt32(), Launcher = r.ReadPackedUInt32(),
                        Fired = r.ReadByte(), Phase = r.ReadByte(), Flares = r.ReadByte(), Jams = r.ReadByte(), Shots = r.ReadByte(),
                    };
                }));
            RemoraBoard.Changed = Broadcast;
        }

        public override void ResetForScene() => RemoraBoard.Views.Clear();

        protected override void Update()
        {
            if (Time.unscaledTime >= nextResend && GameAccess.IsServer())
            {
                nextResend = Time.unscaledTime + ResendInterval;
                foreach (RemoraView view in RemoraBoard.Views.Values) Broadcast(view);
            }
            base.Update();
        }

        private static void Broadcast(RemoraView view)
        {
            NetFeed.Broadcast(new RemoraState
            {
                Protocol = ProtocolVersion, Drone = view.Drone, Launcher = view.Launcher,
                Fired = view.Fired, Phase = (byte)view.Phase, Flares = view.Flares, Jams = view.Jams, Shots = view.Shots,
            });
        }

        protected override void Receive(INetworkPlayer sender, RemoraState state)
        {
            if (state.Protocol != ProtocolVersion || GameAccess.IsServer() || state.Fired > 15 || state.Phase > (byte)RemoraPhase.Ram ||
                state.Flares > MantaRules.FlareBursts || state.Jams > RemoraArcher.JamBursts) return;
            RemoraBoard.Views[state.Drone] = new RemoraView
            {
                Drone = state.Drone, Launcher = state.Launcher, Fired = state.Fired, Phase = (RemoraPhase)state.Phase,
                Flares = state.Flares,
                Jams = state.Jams,
                Shots = state.Shots,
            };
        }

        protected override void OnDestroy()
        {
            base.OnDestroy();
            if (RemoraBoard.Changed == (Action<RemoraView>)Broadcast) RemoraBoard.Changed = null;
        }
    }
}
