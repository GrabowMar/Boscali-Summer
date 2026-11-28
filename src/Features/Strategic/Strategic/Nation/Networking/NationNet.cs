using System;
using System.Collections.Generic;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Net;
using BoscaliSummer.Features.Strategic.Nation.Domain;
using BoscaliSummer.Features.Strategic.Nation.Runtime;

namespace BoscaliSummer.Features.Strategic.Nation.Networking
{
    [NetworkMessage]
    internal struct NationIntent
    {
        public byte Protocol;
        public byte Verb;
        public int A, B;
    }

    [NetworkMessage]
    internal struct NationReply
    {
        public byte Protocol;
        public byte Outcome;
    }

    [NetworkMessage]
    internal struct NationSnapshot
    {
        public byte Protocol;
        public int FactionHash;
        public byte[] Payload;
        public int Count;
    }

    internal sealed class NationNet : MonoBehaviour
    {
        internal const byte ProtocolVersion = 2;
        private byte warnedProtocol;
        private const float SendInterval = 1f, HeartbeatInterval = 15f, IntentInterval = 0.4f;

        private NationService owner;
        private HandlerSlot serverSlot, clientSlot;
        private readonly SenderThrottle intents = new SenderThrottle();
        private float nextRegistration, nextSend, nextHeartbeat;

        private HandlerSlot ServerHandlers => serverSlot ??= HandlerSlot.Of<NationIntent>(ReceiveIntent);
        private HandlerSlot ClientHandlers => clientSlot ??= HandlerSlot.Of<NationSnapshot, NationReply>(ReceiveSnapshot, ReceiveReply);

        internal void Configure(NationService service)
        {
            owner = service;
            MirageSerializers.Install<NationIntent>(
                (Action<NetworkWriter, NationIntent>)((w, m) => { w.WriteByte(m.Protocol); w.WriteByte(m.Verb); w.WritePackedInt32(m.A); w.WritePackedInt32(m.B); }),
                (Func<NetworkReader, NationIntent>)(r =>
                {
                    byte protocol = r.ReadByte();
                    return protocol != ProtocolVersion ? new NationIntent { Protocol = protocol }
                        : new NationIntent { Protocol = protocol, Verb = r.ReadByte(), A = r.ReadPackedInt32(), B = r.ReadPackedInt32() };
                }));
            MirageSerializers.Install<NationReply>(
                (Action<NetworkWriter, NationReply>)((w, m) => { w.WriteByte(m.Protocol); w.WriteByte(m.Outcome); }),
                (Func<NetworkReader, NationReply>)(r =>
                {
                    byte protocol = r.ReadByte();
                    return protocol != ProtocolVersion ? new NationReply { Protocol = protocol } : new NationReply { Protocol = protocol, Outcome = r.ReadByte() };
                }));
            MirageSerializers.Install<NationSnapshot>(
                (Action<NetworkWriter, NationSnapshot>)((w, m) =>
                {
                    w.WriteByte(m.Protocol);
                    w.WritePackedInt32(m.FactionHash);
                    w.WriteBytesAndSize(m.Payload, 0, m.Count);
                }),
                (Func<NetworkReader, NationSnapshot>)(r =>
                {
                    byte protocol = r.ReadByte();
                    if (protocol != ProtocolVersion) return new NationSnapshot { Protocol = protocol };
                    int hash = r.ReadPackedInt32();
                    byte[] payload = r.ReadBytesAndSize(NationWire.MaxBytes);
                    return new NationSnapshot { Protocol = protocol, FactionHash = hash, Payload = payload, Count = payload?.Length ?? 0 };
                }));
        }

        private void OnDestroy()
        {
            ServerHandlers.Release();
            ClientHandlers.Release();
        }

        private void Update()
        {
            float now = Time.unscaledTime;
            if (now >= nextRegistration)
            {
                nextRegistration = now + 0.5f;
                NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
                if (ServerHandlers.Swap(network != null && network.Server != null && network.Server.Active ? network.Server.MessageHandler : null)) intents.Clear();
                ClientHandlers.Swap(network != null && network.Client != null && network.Client.Active ? network.Client.MessageHandler : null);
            }
            if (owner == null || !GameAccess.IsServer() || !MissionManager.IsRunning || now < nextSend) return;
            nextSend = now + SendInterval;
            bool heartbeat = now >= nextHeartbeat;
            if (heartbeat) nextHeartbeat = now + HeartbeatInterval;
            NetworkManagerNuclearOption networkManager = GameAccess.NetworkManagerOrNull;
            NetworkServer server = networkManager != null ? networkManager.Server : null;
            var hqs = FactionRegistry.GetAllHQs();
            if (server == null || !server.Active || hqs == null) return;
            int inspected = 0;
            foreach (FactionHQ hq in hqs)
            {
                if (++inspected > NationRules.MaxFactions) break;
                string name = hq != null && hq.faction != null ? hq.faction.factionName : null;
                if (string.IsNullOrEmpty(name) || !owner.TryPack(hq, heartbeat, out byte[] bytes)) continue;
                var snapshot = new NationSnapshot { Protocol = ProtocolVersion, FactionHash = Hash(name), Payload = bytes, Count = bytes.Length };
                IReadOnlyList<INetworkPlayer> players = server.AuthenticatedPlayers;
                for (int i = 0; i < players.Count; i++)
                {
                    INetworkPlayer connection = players[i];

                    if (connection == null || connection == server.LocalPlayer || !connection.TryGetPlayer<Player>(out Player player) ||
                        player == null || !ReferenceEquals(player.HQ, hq)) continue;
                    connection.Send(snapshot);
                }
            }
        }

        internal bool SendIntent(NationVerb verb, int a, int b)
        {
            NetworkManagerNuclearOption networkManager = GameAccess.NetworkManagerOrNull;
            NetworkClient client = networkManager != null ? networkManager.Client : null;
            if (client == null || !client.Active || !client.IsConnected || client.Player == null || !client.Player.IsAuthenticated) return false;
            client.Send(new NationIntent { Protocol = ProtocolVersion, Verb = (byte)verb, A = a, B = b });
            return true;
        }

        private void ReceiveIntent(INetworkPlayer sender, NationIntent intent)
        {
            if (!Same(intent.Protocol) || owner == null || !GameAccess.IsServer() || sender == null ||
                !sender.TryGetPlayer<Player>(out Player player) || player == null || player.HQ == null) return;

            NationOutcome outcome = !intents.Allow(PlayerIdentity.Of(player), Time.unscaledTime, IntentInterval) ? NationOutcome.Busy
                : intent.Verb > (byte)NationVerb.Decide ? NationOutcome.Unknown
                : owner.Apply(player.HQ, player, (NationVerb)intent.Verb, intent.A, intent.B);
            sender.Send(new NationReply { Protocol = ProtocolVersion, Outcome = (byte)outcome });
        }

        private bool Same(byte protocol)
        {
            if (protocol == ProtocolVersion) return true;
            if (warnedProtocol != protocol)
            {
                warnedProtocol = protocol;
                Plugin.Logger?.LogWarning("[Nation] a peer speaks nation protocol " + protocol + ", this mod " + ProtocolVersion + ": its nation messages are ignored (update both to the same build).");
            }
            return false;
        }

        internal void Reply(Player player, NationOutcome outcome)
        {
            NetworkManagerNuclearOption networkManager = GameAccess.NetworkManagerOrNull;
            NetworkServer server = networkManager != null ? networkManager.Server : null;
            INetworkPlayer connection = player != null ? player.Owner : null;
            if (server == null || connection == null) return;
            if (connection == server.LocalPlayer) { if (owner != null) owner.Answer(outcome); }
            else connection.Send(new NationReply { Protocol = ProtocolVersion, Outcome = (byte)outcome });
        }

        private void ReceiveReply(INetworkPlayer _, NationReply reply)
        {
            if (!Same(reply.Protocol) || owner == null || GameAccess.IsServer() || reply.Outcome > (byte)NationOutcome.NoSupport) return;
            owner.Answer((NationOutcome)reply.Outcome);
        }

        private void ReceiveSnapshot(INetworkPlayer _, NationSnapshot snapshot)
        {
            if (!Same(snapshot.Protocol) || owner == null || GameAccess.IsServer() || snapshot.Payload == null) return;

            if (!GameAccess.TryGetLocalFaction(out FactionHQ hq) || Hash(hq.faction.factionName) != snapshot.FactionHash) return;
            owner.Receive(snapshot.Payload, snapshot.Count);
        }

        private static int Hash(string name)
        {
            int hash = unchecked((int)Deterministic.HashString(name));
            return hash == 0 ? 1 : hash;
        }
    }
}
