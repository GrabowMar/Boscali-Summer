using System;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Net;
using BoscaliSummer.Features.UrbanCombat.Runtime;

namespace BoscaliSummer.Features.UrbanCombat.Networking
{
    [NetworkMessage]
    internal struct RopeExfilRequest
    {
        public byte Protocol;
    }

    [NetworkMessage]
    internal struct RopeExfilEvent
    {
        public byte Protocol;
        public uint AircraftId;
        public float X, Y, Z;
        public byte Count;
        public float Height;
    }

    internal sealed class AirAssaultNet : MonoBehaviour, ISceneService, IAirAssaultOrders
    {
        internal const byte ProtocolVersion = 1;
        private const float RequestInterval = 2f;

        private readonly SenderThrottle throttle = new SenderThrottle();
        private HandlerSlot serverSlot, clientSlot;
        private HandlerSlot ServerHandlers => serverSlot ??= HandlerSlot.Of<RopeExfilRequest>(ReceiveRequest);
        private HandlerSlot ClientHandlers => clientSlot ??= HandlerSlot.Of<RopeExfilEvent>(ReceiveEvent);
        private float nextRegistration;

        public bool CanRequestExfil =>
            GameManager.GetLocalAircraft(out Aircraft aircraft) && AirAssaultController.Instance != null && AirAssaultController.Instance.CanExfil(aircraft);

        private void Awake()
        {
            MirageSerializers.Install<RopeExfilRequest>(
                (Action<NetworkWriter, RopeExfilRequest>)((writer, value) => writer.WriteByte(value.Protocol)),
                (Func<NetworkReader, RopeExfilRequest>)(reader => new RopeExfilRequest { Protocol = reader.ReadByte() }));
            MirageSerializers.Install<RopeExfilEvent>(
                (Action<NetworkWriter, RopeExfilEvent>)((writer, value) =>
                {
                    writer.WriteByte(value.Protocol);
                    writer.WritePackedUInt32(value.AircraftId);
                    writer.WriteSingle(value.X);
                    writer.WriteSingle(value.Y);
                    writer.WriteSingle(value.Z);
                    writer.WriteByte(value.Count);
                    writer.WriteSingle(value.Height);
                }),
                (Func<NetworkReader, RopeExfilEvent>)(reader =>
                {
                    byte protocol = reader.ReadByte();
                    if (protocol != ProtocolVersion) return new RopeExfilEvent { Protocol = protocol };
                    return new RopeExfilEvent
                    {
                        Protocol = protocol, AircraftId = reader.ReadPackedUInt32(),
                        X = reader.ReadSingle(), Y = reader.ReadSingle(), Z = reader.ReadSingle(),
                        Count = reader.ReadByte(), Height = reader.ReadSingle(),
                    };
                }));
        }

        public void ResetForScene() => throttle.Clear();

        public void RequestExfil()
        {
            if (!GameManager.GetLocalAircraft(out Aircraft aircraft) || aircraft == null) return;
            if (GameAccess.IsServer())
            {
                Exfil(aircraft);
                return;
            }
            NetworkManagerNuclearOption networkManager = GameAccess.NetworkManagerOrNull;
            NetworkClient client = networkManager != null ? networkManager.Client : null;
            if (client == null || !client.Active || !client.IsConnected || client.Player == null || !client.Player.IsAuthenticated) return;
            client.Send(new RopeExfilRequest { Protocol = ProtocolVersion });
        }

        private static void Exfil(Aircraft aircraft)
        {
            AirAssaultController controller = AirAssaultController.Instance;
            if (controller == null || !controller.TryExfil(aircraft, out Vector3 site, out int count, out float height)) return;
            controller.PlayExfil(aircraft, site, count, height);
            NetworkManagerNuclearOption networkManager = GameAccess.NetworkManagerOrNull;
            NetworkServer server = networkManager != null ? networkManager.Server : null;
            if (server == null || !server.Active) return;
            server.SendToAll(new RopeExfilEvent
            {
                Protocol = ProtocolVersion, AircraftId = aircraft.persistentID.Id,
                X = site.x, Y = site.y, Z = site.z, Count = (byte)count, Height = height,
            }, authenticatedOnly: true, excludeLocalPlayer: true);
        }

        private void Update()
        {
            if (Time.unscaledTime < nextRegistration) return;
            nextRegistration = Time.unscaledTime + 0.5f;
            NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
            ServerHandlers.Swap(network != null && network.Server != null && network.Server.Active ? network.Server.MessageHandler : null);
            ClientHandlers.Swap(network != null && network.Client != null && network.Client.Active ? network.Client.MessageHandler : null);
            throttle.Prune(Time.unscaledTime);
        }

        private void ReceiveRequest(INetworkPlayer sender, RopeExfilRequest message)
        {
            if (message.Protocol != ProtocolVersion || !sender.IsAuthenticated ||
                !sender.TryGetPlayer<Player>(out Player player) || player == null) return;
            Aircraft aircraft = player.Aircraft;
            if (aircraft == null || aircraft.disabled) return;
            if (!throttle.Allow((ulong)aircraft.persistentID.Id, Time.unscaledTime, RequestInterval)) return;
            Exfil(aircraft);
        }

        private void ReceiveEvent(INetworkPlayer sender, RopeExfilEvent message)
        {
            if (GameAccess.IsServer() || message.Protocol != ProtocolVersion) return;
            if (!UnitRegistry.TryGetUnit(new PersistentID { Id = message.AircraftId }, out Unit unit) || !(unit is Aircraft aircraft)) return;
            if (AirAssaultController.Instance != null) AirAssaultController.Instance.PlayExfil(aircraft, new Vector3(message.X, message.Y, message.Z), message.Count, message.Height);
        }

        private void OnDestroy()
        {
            ServerHandlers.Release();
            ClientHandlers.Release();
        }
    }
}
