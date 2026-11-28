using System;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Net;
using BoscaliSummer.Features.Weather.Runtime;

namespace BoscaliSummer.Features.Weather.Networking
{
    internal sealed class WeatherNet : MonoBehaviour
    {
        public const byte ProtocolVersion = 9;

        private WeatherManager manager;
        private HandlerSlot clientSlot;
        private HandlerSlot ClientHandlers => clientSlot ??= HandlerSlot.Of<WeatherSyncMessage>(ReceiveWeatherSync);
        private float nextRegistration;
        private int knownPeers;
        private float resyncAt;
        private int resyncsLeft;
        private static bool serializersInstalled;

        public void Configure(WeatherManager owner)
        {
            manager = owner;
            InstallSerializers();
        }

        public void ArmResends()
        {
            resyncAt = Time.unscaledTime + 1f;
            resyncsLeft = 2;
        }

        public void ResetScene()
        {
            ClientHandlers.Release();
            nextRegistration = 0f;
            knownPeers = 0;
            resyncsLeft = 0;
        }

        private void Update()
        {
            if (Time.unscaledTime < nextRegistration) return;
            nextRegistration = Time.unscaledTime + 1.0f;

            NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
            MessageHandler server = network != null && network.Server != null && network.Server.Active ? network.Server.MessageHandler : null;
            MessageHandler client = network != null && network.Client != null ? network.Client.MessageHandler : null;

            WatchPeers(server != null ? network.Server : null);
            ClientHandlers.Swap(client);
        }

        private void WatchPeers(NetworkServer server)
        {
            int peers = server != null ? server.AuthenticatedPlayers?.Count ?? 0 : 0;
            if (peers > knownPeers) ArmResends();
            knownPeers = peers;
            if (resyncsLeft > 0 && Time.unscaledTime >= resyncAt)
            {
                resyncsLeft--;
                resyncAt = Time.unscaledTime + 3f;
                if (manager != null) manager.ResendSync();
            }
        }

        public void Broadcast(WeatherSyncMessage message)
        {
            if (!GameAccess.IsServer()) return;
            NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
            NetworkServer server = network != null ? network.Server : null;
            if (server == null || !server.Active) return;

            message.Protocol = ProtocolVersion;
            server.SendToAll(message, authenticatedOnly: true, excludeLocalPlayer: true);
        }

        private void ReceiveWeatherSync(INetworkPlayer sender, WeatherSyncMessage message)
        {
            if (message.Protocol != ProtocolVersion) return;
            if (manager != null) manager.ApplyNetworkSync(message);
        }

        private static void InstallSerializers()
        {
            if (serializersInstalled) return;
            serializersInstalled = true;

            MirageSerializers.Install<WeatherSyncMessage>((Action<NetworkWriter, WeatherSyncMessage>)((w, v) =>
            {
                w.WriteByte(v.Protocol);
                w.WriteSingle(v.TargetConditions);
                w.WriteSingle(v.TargetCloudHeight);
                w.WriteSingle(v.TargetWindX);
                w.WriteSingle(v.TargetWindZ);
                w.WriteSingle(v.TargetTurbulence);
                w.WritePackedUInt32(v.MissionTimeSeconds);
                w.WriteSingle(v.ForcedRain);
                w.WritePackedUInt32(v.FieldSeed);
                w.WriteByte(v.FieldStory);
                w.WriteByte(v.FieldSkyPin);
                w.WriteByte(v.FieldSalt);
                w.WriteByte(v.FieldMissionClass);
                w.WriteSingle(v.FieldOpeningBase);
                w.WriteSingle(v.FieldHeading);
                w.WriteSingle(v.FieldEpoch);
                w.WriteSingle(v.FieldOffset);
                w.WriteSingle(v.FieldSystemSpeed);
                w.WriteByte((byte)(v.FieldDynamic ? 1 : 0));
                w.WriteByte((byte)(v.FieldManual ? 1 : 0));
                w.WriteByte(v.FieldSets);
                w.WriteByte((byte)(v.FieldHasAnchor ? 1 : 0));
                w.WriteSingle(v.FieldAnchorX);
                w.WriteSingle(v.FieldAnchorZ);
                w.WriteSingle(v.FieldSetOriginSquall);
                w.WriteSingle(v.FieldSetOriginSupercell);
                w.WriteSingle(v.FieldSetOriginCell);
                w.WriteByte(v.FieldClimate);
            }),
            (Func<NetworkReader, WeatherSyncMessage>)(r =>
            {
                byte protocol = r.ReadByte();
                var message = new WeatherSyncMessage { Protocol = protocol };
                if (protocol != ProtocolVersion) return message;

                message.TargetConditions = r.ReadSingle();
                message.TargetCloudHeight = r.ReadSingle();
                message.TargetWindX = r.ReadSingle();
                message.TargetWindZ = r.ReadSingle();
                message.TargetTurbulence = r.ReadSingle();
                message.MissionTimeSeconds = r.ReadPackedUInt32();
                message.ForcedRain = r.ReadSingle();
                message.FieldSeed = r.ReadPackedUInt32();
                message.FieldStory = r.ReadByte();
                message.FieldSkyPin = r.ReadByte();
                message.FieldSalt = r.ReadByte();
                message.FieldMissionClass = r.ReadByte();
                message.FieldOpeningBase = r.ReadSingle();
                message.FieldHeading = r.ReadSingle();
                message.FieldEpoch = r.ReadSingle();
                message.FieldOffset = r.ReadSingle();
                message.FieldSystemSpeed = r.ReadSingle();
                message.FieldDynamic = r.ReadByte() != 0;
                message.FieldManual = r.ReadByte() != 0;
                message.FieldSets = r.ReadByte();
                message.FieldHasAnchor = r.ReadByte() != 0;
                message.FieldAnchorX = r.ReadSingle();
                message.FieldAnchorZ = r.ReadSingle();
                message.FieldSetOriginSquall = r.ReadSingle();
                message.FieldSetOriginSupercell = r.ReadSingle();
                message.FieldSetOriginCell = r.ReadSingle();
                message.FieldClimate = r.ReadByte();
                return message;
            }));
        }
    }
}
