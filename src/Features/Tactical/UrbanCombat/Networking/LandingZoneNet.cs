using System;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Net;
using BoscaliSummer.Features.UrbanCombat.Runtime;

namespace BoscaliSummer.Features.UrbanCombat.Networking
{
    [NetworkMessage]
    internal struct LandingZoneOrder
    {
        public byte Protocol;
        public bool HasZone;
        public float X, Z;
    }

    [NetworkMessage]
    internal struct LandingZoneEvent
    {
        public byte Protocol;
        public uint AircraftId;
        public bool HasZone;
        public float X, Y, Z;
    }

    internal sealed class LandingZoneNet : MonoBehaviour, ISceneService, ILandingZone
    {
        internal const byte ProtocolVersion = 1;
        private const float OrderInterval = 0.5f;

        private readonly SenderThrottle throttle = new SenderThrottle();
        private HandlerSlot serverSlot, clientSlot;
        private HandlerSlot ServerHandlers => serverSlot ??= HandlerSlot.Of<LandingZoneOrder>(ReceiveOrder);
        private HandlerSlot ClientHandlers => clientSlot ??= HandlerSlot.Of<LandingZoneEvent>(ReceiveEvent);
        private float nextRegistration;

        private GlobalPosition? local;
        private Aircraft localFrom;
        private bool localBound;

        public bool HasLocal => TryGetLocal(out _);

        public bool TryGetLocal(out GlobalPosition point)
        {
            point = default;
            if (!local.HasValue) return false;
            if (!localBound)
            {
                point = local.Value;
                return true;
            }
            if (localFrom == null || localFrom.disabled || !GameManager.GetLocalAircraft(out Aircraft me) || me != localFrom)
            {
                local = null;
                localFrom = null;
                localBound = false;
                return false;
            }
            point = local.Value;
            return true;
        }

        private void Awake()
        {
            MirageSerializers.Install<LandingZoneOrder>(
                (Action<NetworkWriter, LandingZoneOrder>)((writer, value) =>
                {
                    writer.WriteByte(value.Protocol);
                    writer.WriteBoolean(value.HasZone);
                    writer.WriteSingle(value.X);
                    writer.WriteSingle(value.Z);
                }),
                (Func<NetworkReader, LandingZoneOrder>)(reader =>
                {
                    byte protocol = reader.ReadByte();
                    if (protocol != ProtocolVersion) return new LandingZoneOrder { Protocol = protocol };
                    return new LandingZoneOrder
                    {
                        Protocol = protocol, HasZone = reader.ReadBoolean(),
                        X = reader.ReadSingle(), Z = reader.ReadSingle(),
                    };
                }));
            MirageSerializers.Install<LandingZoneEvent>(
                (Action<NetworkWriter, LandingZoneEvent>)((writer, value) =>
                {
                    writer.WriteByte(value.Protocol);
                    writer.WritePackedUInt32(value.AircraftId);
                    writer.WriteBoolean(value.HasZone);
                    writer.WriteSingle(value.X);
                    writer.WriteSingle(value.Y);
                    writer.WriteSingle(value.Z);
                }),
                (Func<NetworkReader, LandingZoneEvent>)(reader =>
                {
                    byte protocol = reader.ReadByte();
                    if (protocol != ProtocolVersion) return new LandingZoneEvent { Protocol = protocol };
                    return new LandingZoneEvent
                    {
                        Protocol = protocol, AircraftId = reader.ReadPackedUInt32(), HasZone = reader.ReadBoolean(),
                        X = reader.ReadSingle(), Y = reader.ReadSingle(), Z = reader.ReadSingle(),
                    };
                }));
        }

        public void ResetForScene()
        {
            local = null;
            localFrom = null;
            localBound = false;
            throttle.Clear();
            LandingZones.Clear();
        }

        public void SetLocal(GlobalPosition point)
        {
            if (!float.IsFinite(point.x) || !float.IsFinite(point.y) || !float.IsFinite(point.z)) return;
            NetworkManagerNuclearOption networkManager = GameAccess.NetworkManagerOrNull;
            NetworkClient client = networkManager != null ? networkManager.Client : null;
            if (!GameAccess.IsServer() && (client == null || !client.Active || !client.IsConnected || client.Player == null || !client.Player.IsAuthenticated)) return;
            if (!GameManager.GetLocalAircraft(out Aircraft aircraft) || aircraft == null || aircraft.disabled)
            {
                float y = AirAssaultController.HaloGroundAt(new Vector3(point.x, 0f, point.z));
                local = new GlobalPosition(point.x, y, point.z);
                localFrom = null;
                localBound = false;
                return;
            }
            local = point;
            localFrom = aircraft;
            localBound = true;
            LandingZones.Order(aircraft, point);
            Send(aircraft, true, point.x, point.z);
        }

        public void ClearLocal()
        {
            NetworkManagerNuclearOption networkManager = GameAccess.NetworkManagerOrNull;
            NetworkClient client = networkManager != null ? networkManager.Client : null;
            if (!GameAccess.IsServer() && (client == null || !client.Active || !client.IsConnected || client.Player == null || !client.Player.IsAuthenticated)) return;
            local = null;
            localFrom = null;
            localBound = false;
            if (!GameManager.GetLocalAircraft(out Aircraft aircraft) || aircraft == null || aircraft.disabled) return;
            LandingZones.Order(aircraft, null);
            Send(aircraft, false, 0f, 0f);
        }

        public float ReachM(bool halo, float heightAboveZone) => halo ? LandingZoneReach.Halo(heightAboveZone) : LandingZoneReach.Glider(heightAboveZone);

        private void Send(Aircraft aircraft, bool hasZone, float x, float z)
        {
            if (GameAccess.IsServer())
            {
                Apply(aircraft, hasZone, x, z);
                return;
            }
            NetworkManagerNuclearOption networkManager = GameAccess.NetworkManagerOrNull;
            NetworkClient client = networkManager != null ? networkManager.Client : null;
            if (client == null || !client.Active || !client.IsConnected || client.Player == null || !client.Player.IsAuthenticated) return;
            client.Send(new LandingZoneOrder
            {
                Protocol = ProtocolVersion, HasZone = hasZone, X = x, Z = z,
            });
        }

        private void Apply(Aircraft aircraft, bool hasZone, float x, float z)
        {
            if (hasZone && (!float.IsFinite(x) || !float.IsFinite(z))) return;
            float y = hasZone ? AirAssaultController.HaloGroundAt(new Vector3(x, 0f, z)) : 0f;
            LandingZones.Order(aircraft, hasZone ? new GlobalPosition(x, y, z) : (GlobalPosition?)null);
            ResolveLocalHeight(aircraft, hasZone, x, y, z);
            Plugin.Logger.LogInfo(hasZone
                ? $"[Landing Zone] {aircraft.name} aims at ({x:0}, {z:0})."
                : $"[Landing Zone] {aircraft.name} cleared.");
            NetworkManagerNuclearOption networkManager = GameAccess.NetworkManagerOrNull;
            NetworkServer server = networkManager != null ? networkManager.Server : null;
            if (server == null || !server.Active) return;
            server.SendToAll(new LandingZoneEvent
            {
                Protocol = ProtocolVersion, AircraftId = aircraft.persistentID.Id,
                HasZone = hasZone, X = x, Y = y, Z = z,
            }, authenticatedOnly: true, excludeLocalPlayer: true);
        }

        private void Update()
        {
            if (local.HasValue && !localBound &&
                GameManager.GetLocalAircraft(out Aircraft spawned) && spawned != null && !spawned.disabled)
            {
                NetworkManagerNuclearOption net = GameAccess.NetworkManagerOrNull;
                NetworkClient client = net != null ? net.Client : null;
                if (GameAccess.IsServer() || (client != null && client.Active && client.IsConnected && client.Player != null && client.Player.IsAuthenticated))
                {
                    localFrom = spawned;
                    localBound = true;
                    LandingZones.Order(spawned, local.Value);
                    Send(spawned, true, local.Value.x, local.Value.z);
                }
            }
            if (Time.unscaledTime < nextRegistration) return;
            nextRegistration = Time.unscaledTime + 0.5f;
            NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
            ServerHandlers.Swap(network != null && network.Server != null && network.Server.Active ? network.Server.MessageHandler : null);
            ClientHandlers.Swap(network != null && network.Client != null && network.Client.Active ? network.Client.MessageHandler : null);
            throttle.Prune(Time.unscaledTime);
        }

        private void ReceiveOrder(INetworkPlayer sender, LandingZoneOrder message)
        {
            if (message.Protocol != ProtocolVersion || !sender.IsAuthenticated ||
                !sender.TryGetPlayer<Player>(out Player player) || player == null) return;
            Aircraft aircraft = player.Aircraft;
            if (aircraft == null || aircraft.disabled) return;
            if (!throttle.Allow((ulong)aircraft.persistentID.Id, Time.unscaledTime, OrderInterval)) return;
            Apply(aircraft, message.HasZone, message.X, message.Z);
        }

        private void ReceiveEvent(INetworkPlayer sender, LandingZoneEvent message)
        {
            if (GameAccess.IsServer() || message.Protocol != ProtocolVersion) return;
            if (!UnitRegistry.TryGetUnit(new PersistentID { Id = message.AircraftId }, out Unit unit)) return;
            LandingZones.Order(unit, message.HasZone
                ? new GlobalPosition(message.X, message.Y, message.Z)
                : (GlobalPosition?)null);
            ResolveLocalHeight(unit, message.HasZone, message.X, message.Y, message.Z);
        }

        private void ResolveLocalHeight(Unit launcher, bool hasZone, float x, float y, float z)
        {
            if (!hasZone || !localBound || localFrom == null || localFrom != launcher || !local.HasValue ||
                local.Value.x != x || local.Value.z != z || !float.IsFinite(y)) return;
            local = new GlobalPosition(x, y, z);
        }

        private void OnDestroy()
        {
            ServerHandlers.Release();
            ClientHandlers.Release();
        }
    }
}
