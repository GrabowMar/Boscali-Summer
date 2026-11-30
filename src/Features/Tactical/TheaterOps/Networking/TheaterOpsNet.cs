using System;
using System.Collections.Generic;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Net;
using BoscaliSummer.Features.TheaterOps.Domain;
using BoscaliSummer.Features.TheaterOps.Runtime;

namespace BoscaliSummer.Features.TheaterOps.Networking
{
    [NetworkMessage]
    internal struct TheaterPriorityQuery
    {
        public byte Protocol;
    }

    [NetworkMessage]
    internal struct TheaterPrioritySnapshot
    {
        public byte Protocol;
        public byte Active;
        public string Faction;
        public string Key;
        public string Label;
        public float X;
        public float Y;
        public float Z;
    }

    internal sealed class TheaterOpsNet : MonoBehaviour
    {
        internal const byte ProtocolVersion = 4;

        private const int MaximumEntries = 8;
        private const int MaximumFactionLength = TheaterPriorityService.MaximumFactionLength;
        private const int MaximumKeyLength = PriorityDirective.MaximumKeyLength;
        private const int MaximumLabelLength = PriorityDirective.MaximumLabelLength;
        private const int MaximumQueries = 64;
        private const float QueryInterval = 1f;
        private const float ClientQueryInterval = 4f;

        private TheaterPriorityService service;
        private HandlerSlot serverSlot, clientSlot;
        private HandlerSlot ServerHandlers => serverSlot ??= HandlerSlot.Of<TheaterPriorityQuery>(ReceiveQuery);
        private HandlerSlot ClientHandlers => clientSlot ??= HandlerSlot.Of<TheaterPrioritySnapshot>(ReceiveState);
        private readonly SenderThrottle nextQuery = new SenderThrottle(MaximumQueries);
        private readonly List<KeyValuePair<string, PriorityDirective>> buffer =
            new List<KeyValuePair<string, PriorityDirective>>(MaximumEntries);

        private float nextRegistration, lastClientQuery, nextFactionCheck;
        private bool queried;
        private FactionHQ queriedHq;

        public void Configure(TheaterPriorityService owner)
        {
            service = owner;
            InstallSerializers();
        }

        public void ResetScene()
        {
            ServerHandlers.Release();
            ClientHandlers.Release();
            queried = false;
            queriedHq = null;
            nextFactionCheck = 0f;
            nextRegistration = 0f;
            lastClientQuery = -10f;
            nextQuery.Clear();
        }

        private void Update()
        {
            float now = Time.unscaledTime;
            if (now < nextRegistration) return;
            nextRegistration = now + 0.5f;

            NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
            MessageHandler server = network != null && network.Server != null && network.Server.Active ? network.Server.MessageHandler : null;
            MessageHandler client = network != null && network.Client != null && network.Client.Active ? network.Client.MessageHandler : null;

            ServerHandlers.Swap(server);
            if (ClientHandlers.Swap(client)) queried = false;

            if (ClientHandlers.Current != null && queried && !GameAccess.IsServer() && now >= nextFactionCheck)
            {
                nextFactionCheck = now + 1f;
                GameManager.GetLocalHQ(out FactionHQ localHq);
                if (!ReferenceEquals(localHq, queriedHq)) queried = false;
            }

            if (ClientHandlers.Current != null && !queried && !GameAccess.IsServer() &&
                now - lastClientQuery >= ClientQueryInterval)
            {
                NetworkManagerNuclearOption networkManager = GameAccess.NetworkManagerOrNull;
                NetworkClient transport = networkManager != null ? networkManager.Client : null;
                if (transport != null && transport.Active && transport.IsConnected &&
                    transport.Player != null && transport.Player.IsAuthenticated)
                {
                    queried = true;
                    lastClientQuery = now;
                    GameManager.GetLocalHQ(out queriedHq);
                    transport.Send(new TheaterPriorityQuery { Protocol = ProtocolVersion });
                }
            }

            nextQuery.Prune(now);
        }

        private const int MaximumRecipients = 64;

        private static void SendToFaction<T>(NetworkServer server, string faction, T message)
        {
            IReadOnlyList<INetworkPlayer> players = server.AuthenticatedPlayers;
            int count = Math.Min(players.Count, MaximumRecipients);
            for (int i = 0; i < count; i++)
            {
                INetworkPlayer connection = players[i];
                if (connection == null || ReferenceEquals(connection, server.LocalPlayer) ||
                    !connection.TryGetPlayer<Player>(out Player player) || player == null ||
                    player.HQ == null || player.HQ.faction == null ||
                    !string.Equals(player.HQ.faction.factionName, faction, StringComparison.Ordinal))
                    continue;
                connection.Send(message);
            }
        }

        internal void BroadcastState(string faction, PriorityDirective? directive)
        {
            if (!GameAccess.IsServer()) return;
            NetworkManagerNuclearOption networkManager = GameAccess.NetworkManagerOrNull;
            NetworkServer server = networkManager != null ? networkManager.Server : null;
            if (server == null || !server.Active) return;
            SendToFaction(server, faction, StateOf(faction, directive));
        }

        private void ReceiveQuery(INetworkPlayer sender, TheaterPriorityQuery query)
        {
            if (!GameAccess.IsServer() || query.Protocol != ProtocolVersion || sender == null ||
                !sender.IsAuthenticated || !sender.TryGetPlayer<Player>(out Player player) || player == null ||
                !nextQuery.Allow(PlayerIdentity.Of(player), Time.unscaledTime, QueryInterval))
                return;

            if (player.HQ != null && player.HQ.faction != null)
            {
                string own = player.HQ.faction.factionName;
                int count = service.CopyDirectives(buffer);
                for (int i = 0; i < count; i++)
                    if (string.Equals(buffer[i].Key, own, StringComparison.Ordinal))
                        sender.Send(StateOf(buffer[i].Key, buffer[i].Value));
            }
        }

        private void ReceiveState(INetworkPlayer _, TheaterPrioritySnapshot state)
        {
            if (GameAccess.IsServer() || state.Protocol != ProtocolVersion) return;

            string faction = NetText.Clip(state.Faction, MaximumFactionLength);
            if (string.IsNullOrEmpty(faction)) return;

            if (state.Active == 0)
            {
                service.ApplyRemoteClear(faction);
                return;
            }

            service.ApplyRemote(
                faction, NetText.Clip(state.Key, MaximumKeyLength), NetText.Clip(state.Label, MaximumLabelLength),
                state.X, state.Y, state.Z);
        }

        private static TheaterPrioritySnapshot StateOf(string faction, PriorityDirective? directive)
        {
            if (!directive.HasValue)
                return new TheaterPrioritySnapshot { Protocol = ProtocolVersion, Faction = NetText.Clip(faction, MaximumFactionLength) };

            PriorityDirective value = directive.Value;
            return new TheaterPrioritySnapshot
            {
                Protocol = ProtocolVersion,
                Active = 1,
                Faction = NetText.Clip(faction, MaximumFactionLength),
                Key = NetText.Clip(value.Key, MaximumKeyLength),
                Label = NetText.Clip(value.Label, MaximumLabelLength),
                X = value.X,
                Y = value.Y,
                Z = value.Z,
            };
        }

        private void OnDestroy()
        {
            ServerHandlers.Release();
            ClientHandlers.Release();
        }

        private static void InstallSerializers()
        {
            MirageSerializers.Install<TheaterPriorityQuery>((Action<NetworkWriter, TheaterPriorityQuery>)((w, v) =>
            {
                w.WriteByte(v.Protocol);
            }),
            (Func<NetworkReader, TheaterPriorityQuery>)(r =>
            {
                byte protocol = r.ReadByte();
                return new TheaterPriorityQuery { Protocol = protocol };
            }));

            MirageSerializers.Install<TheaterPrioritySnapshot>((Action<NetworkWriter, TheaterPrioritySnapshot>)((w, v) =>
            {
                w.WriteByte(v.Protocol);
                w.WriteByte(v.Active);
                w.WriteString(NetText.Clip(v.Faction, MaximumFactionLength));
                if (v.Active == 0) return;
                w.WriteString(NetText.Clip(v.Key, MaximumKeyLength));
                w.WriteString(NetText.Clip(v.Label, MaximumLabelLength));
                w.WriteSingle(v.X);
                w.WriteSingle(v.Y);
                w.WriteSingle(v.Z);
            }),
            (Func<NetworkReader, TheaterPrioritySnapshot>)(r =>
            {
                byte protocol = r.ReadByte();
                var state = new TheaterPrioritySnapshot { Protocol = protocol };
                if (protocol != ProtocolVersion) return state;

                state.Active = r.ReadByte();
                state.Faction = r.ReadString();
                if (state.Active == 0) return state;
                state.Key = r.ReadString();
                state.Label = r.ReadString();
                state.X = r.ReadSingle();
                state.Y = r.ReadSingle();
                state.Z = r.ReadSingle();
                return state;
            }));
        }
    }
}
