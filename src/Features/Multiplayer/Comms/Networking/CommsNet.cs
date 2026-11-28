using System;
using System.Collections.Generic;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Net;
using BoscaliSummer.Features.Comms.Domain;
using BoscaliSummer.Features.Comms.Runtime;

namespace BoscaliSummer.Features.Comms.Networking
{
    [NetworkMessage]
    internal struct CommsUpMessage
    {
        public byte Protocol;
        public byte Op;
        public byte Channel;
        public byte Kind;
        public byte Style;
        public byte Size;
        public uint Target;
        public int[] Points;
        public string Text;
        public string[] Items;
    }

    [NetworkMessage]
    internal struct CommsDownMessage
    {
        public byte Protocol;
        public byte Event;
        public uint Id;
        public ulong Author;
        public string AuthorName;
        public int Faction;
        public byte Channel;
        public byte Kind;
        public byte Style;
        public byte Size;
        public byte Flags;
        public float Ttl;
        public int[] Points;
        public string Text;
        public string[] Items;
        public int[] Values;
        public ulong[] Players;
        public uint[] Ids;
    }

    internal sealed class CommsNet : MonoBehaviour
    {
        internal const byte ProtocolVersion = CommsWire.ProtocolVersion;

        private const int MaxRoster = 64;

        private CommsManager manager;
        private HandlerSlot serverSlot, clientSlot;
        private HandlerSlot ServerHandlers => serverSlot ??= HandlerSlot.Of<CommsUpMessage>(ReceiveUp);
        private HandlerSlot ClientHandlers => clientSlot ??= HandlerSlot.Of<CommsDownMessage>(ReceiveDown);
        private float nextRegistration;

        private readonly Dictionary<ulong, INetworkPlayer> roster = new Dictionary<ulong, INetworkPlayer>();
        private readonly List<ulong> dropped = new List<ulong>();

        public void Configure(CommsManager owner)
        {
            manager = owner;
            InstallSerializers();
        }

        public bool ClientActive
        {
            get
            {
                try
                {
                    NetworkClient client = ClientOf(GameAccess.NetworkManagerOrNull);
                    return client != null && client.Active && client.IsConnected && client.Player != null && client.Player.IsAuthenticated;
                }
                catch { return false; }
            }
        }

        public void ResetScene()
        {
            Unregister();
            roster.Clear();
            nextRegistration = 0f;
        }

        private void OnDestroy() => Unregister();

        private void Update()
        {
            if (Time.unscaledTime < nextRegistration) return;
            nextRegistration = Time.unscaledTime + 0.5f;

            NetworkManagerNuclearOption network;
            try { network = GameAccess.NetworkManagerOrNull; }
            catch { return; }

            MessageHandler server = network != null && network.Server != null && network.Server.Active ? network.Server.MessageHandler : null;
            NetworkClient netClient = ClientOf(network);
            MessageHandler client = netClient != null ? netClient.MessageHandler : null;
            if (ServerHandlers.Swap(server)) roster.Clear();
            if (ClientHandlers.Swap(client) && client != null && manager != null) manager.OnTransportChanged();
        }

        private static NetworkClient ClientOf(NetworkManagerNuclearOption network) => network != null ? network.Client : null;

        public bool SendUp(CommsIntent intent)
        {
            NetworkClient client;
            try { client = ClientOf(GameAccess.NetworkManagerOrNull); }
            catch { return false; }
            if (client == null || !client.Active || !client.IsConnected || client.Player == null || !client.Player.IsAuthenticated) return false;
            client.Send(new CommsUpMessage
            {
                Protocol = ProtocolVersion,
                Op = (byte)intent.Op,
                Channel = (byte)intent.Channel,
                Kind = intent.Kind,
                Style = intent.Style,
                Size = intent.Size,
                Target = intent.Target,
                Points = intent.Points,
                Text = intent.Text,
                Items = intent.Items,
            });
            return true;
        }

        public void Route(CommsOutbound outbound)
        {
            if (!GameAccess.IsServer() || roster.Count == 0) return;
            CommsDownMessage message = ToMessage(outbound.Envelope);
            dropped.Clear();
            foreach (KeyValuePair<ulong, INetworkPlayer> pair in roster)
            {
                INetworkPlayer peer = pair.Value;
                if (peer == null || !peer.IsAuthenticated)
                {
                    dropped.Add(pair.Key);
                    continue;
                }
                if (outbound.Route != CommsRoute.All)
                {
                    if (!peer.TryGetPlayer<Player>(out Player player) || player == null) continue;
                    if (!outbound.Reaches(PlayerIdentity.Of(player), CommsIdentity.Faction(player))) continue;
                }
                try
                {
                    peer.Send(message);
                }
                catch (Exception)
                {
                    dropped.Add(pair.Key);
                }
            }
            for (int i = 0; i < dropped.Count; i++) roster.Remove(dropped[i]);
        }

        private void ReceiveUp(INetworkPlayer sender, CommsUpMessage message)
        {
            if (!GameAccess.IsServer() || message.Protocol != ProtocolVersion || sender == null ||
                !sender.IsAuthenticated || !sender.TryGetPlayer<Player>(out Player player) || player == null)
                return;

            ulong id = PlayerIdentity.Of(player);
            if (!roster.ContainsKey(id) && roster.Count >= MaxRoster) return;
            roster[id] = sender;

            if (manager != null) manager.HandleRemote(player, new CommsIntent
            {
                Op = (CommsOp)message.Op,
                Channel = (CommsChannel)message.Channel,
                Kind = message.Kind,
                Style = message.Style,
                Size = message.Size,
                Target = message.Target,
                Points = message.Points,
                Text = message.Text,
                Items = message.Items,
            });
        }

        private void ReceiveDown(INetworkPlayer _, CommsDownMessage message)
        {
            if (GameAccess.IsServer() || message.Protocol != ProtocolVersion) return;
            if (manager != null) manager.ApplyRemote(new CommsEnvelope
            {
                Event = (CommsEvent)message.Event,
                Id = message.Id,
                Author = message.Author,
                AuthorName = message.AuthorName,
                Faction = message.Faction,
                Channel = (CommsChannel)message.Channel,
                Kind = message.Kind,
                Style = message.Style,
                Size = message.Size,
                Flags = message.Flags,
                Ttl = message.Ttl,
                Points = message.Points,
                Text = message.Text,
                Items = message.Items,
                Values = message.Values,
                Players = message.Players,
                Ids = message.Ids,
            });
        }

        private void Unregister()
        {
            ServerHandlers.Release();
            ClientHandlers.Release();
        }

        private static CommsDownMessage ToMessage(CommsEnvelope e) => new CommsDownMessage
        {
            Protocol = ProtocolVersion,
            Event = (byte)e.Event,
            Id = e.Id,
            Author = e.Author,
            AuthorName = e.AuthorName,
            Faction = e.Faction,
            Channel = (byte)e.Channel,
            Kind = e.Kind,
            Style = e.Style,
            Size = e.Size,
            Flags = e.Flags,
            Ttl = e.Ttl,
            Points = e.Points,
            Text = e.Text,
            Items = e.Items,
            Values = e.Values,
            Players = e.Players,
            Ids = e.Ids,
        };

        private static bool serializersInstalled;

        private static void InstallSerializers()
        {
            if (serializersInstalled) return;
            serializersInstalled = true;
            MirageSerializers.Install<CommsUpMessage>((Action<NetworkWriter, CommsUpMessage>)CommsWire.WriteUp,
            (Func<NetworkReader, CommsUpMessage>)CommsWire.ReadUp);
            MirageSerializers.Install<CommsDownMessage>((Action<NetworkWriter, CommsDownMessage>)CommsWire.WriteDown,
            (Func<NetworkReader, CommsDownMessage>)CommsWire.ReadDown);
        }
    }
}
