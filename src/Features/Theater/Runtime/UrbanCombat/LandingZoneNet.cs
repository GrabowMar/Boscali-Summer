using System.Collections;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Net;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Runtime.UrbanCombat;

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

internal sealed class LandingZoneNet : MonoBehaviour, ISceneService
{
    internal const byte ProtocolVersion = 1;
    private const float OrderInterval = 0.5f;

    private readonly SenderThrottle throttle = new SenderThrottle();
    private float nextPrune;

    private GlobalPosition? local;
    private Aircraft localFrom;
    private bool localBound;

    public bool HasLocal => TryGetLocal(out _);

    public bool TryGetLocal(out GlobalPosition point)
    {
        point = default;
        if (!MissionProfile.AllowsModule("urban-combat") || !local.HasValue) return false;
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

    internal static void WriteOrder(NetworkWriter writer, LandingZoneOrder value)
    {
        writer.WriteByte(value.Protocol);
        writer.WriteBoolean(value.HasZone);
        writer.WriteSingle(value.X);
        writer.WriteSingle(value.Z);
    }

    internal static LandingZoneOrder ReadOrder(NetworkReader reader)
    {
        byte protocol = reader.ReadByte();
        if (protocol != ProtocolVersion) return new LandingZoneOrder { Protocol = protocol };
        return new LandingZoneOrder
        {
            Protocol = protocol,
            HasZone = reader.ReadBoolean(),
            X = reader.ReadSingle(),
            Z = reader.ReadSingle(),
        };
    }

    internal static void WriteEvent(NetworkWriter writer, LandingZoneEvent value)
    {
        writer.WriteByte(value.Protocol);
        writer.WritePackedUInt32(value.AircraftId);
        writer.WriteBoolean(value.HasZone);
        writer.WriteSingle(value.X);
        writer.WriteSingle(value.Y);
        writer.WriteSingle(value.Z);
    }

    internal static LandingZoneEvent ReadEvent(NetworkReader reader)
    {
        byte protocol = reader.ReadByte();
        if (protocol != ProtocolVersion) return new LandingZoneEvent { Protocol = protocol };
        return new LandingZoneEvent
        {
            Protocol = protocol,
            AircraftId = reader.ReadPackedUInt32(),
            HasZone = reader.ReadBoolean(),
            X = reader.ReadSingle(),
            Y = reader.ReadSingle(),
            Z = reader.ReadSingle(),
        };
    }

    public void ResetForScene()
    {
        StopAllCoroutines();
        local = null;
        localFrom = null;
        localBound = false;
        throttle.Clear();
        LandingZones.Clear();
    }

    internal void OnServerAuthenticated(INetworkPlayer player)
    {
        if (!GameAccess.IsServer() || player == null) return;
        SendSnapshot(player);
        StartCoroutine(SendLateJoinSnapshot(player));
    }

    private IEnumerator SendLateJoinSnapshot(INetworkPlayer player)
    {
        yield return new WaitForSecondsRealtime(3f);
        SendSnapshot(player);
    }

    private static void SendSnapshot(INetworkPlayer connection)
    {
        if (!GameAccess.IsServer() || !MissionProfile.AllowsModule("urban-combat") ||
            connection == null || !connection.IsAuthenticated || UnitRegistry.allAircraft == null)
            return;
        NetworkManagerNuclearOption net = GameAccess.NetworkManagerOrNull;
        NetworkServer server = net != null ? net.Server : null;
        if (server == null || !server.Active || ReferenceEquals(connection, server.LocalPlayer)) return;
        for (int i = 0; i < UnitRegistry.allAircraft.Count; i++)
        {
            Aircraft ac = UnitRegistry.allAircraft[i];
            if (ac == null || ac.disabled || !LandingZones.TryGet(ac, out GlobalPosition point)) continue;
            connection.Send(new LandingZoneEvent
            {
                Protocol = ProtocolVersion,
                AircraftId = ac.persistentID.Id,
                HasZone = true,
                X = point.x,
                Y = point.y,
                Z = point.z,
            });
        }
    }

    public void SetLocal(GlobalPosition point)
    {
        if (!MissionProfile.AllowsModule("urban-combat")) return;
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

    public float ReachM(bool halo, float heightAboveZone) =>
        halo ? LandingZoneReach.Halo(heightAboveZone) : LandingZoneReach.Glider(heightAboveZone);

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
            Protocol = ProtocolVersion,
            HasZone = hasZone,
            X = x,
            Z = z,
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
            Protocol = ProtocolVersion,
            AircraftId = aircraft.persistentID.Id,
            HasZone = hasZone,
            X = x,
            Y = y,
            Z = z,
        }, authenticatedOnly: true, excludeLocalPlayer: true);
    }

    private void Update()
    {
        if (!MissionProfile.AllowsModule("urban-combat"))
        {
            if (local.HasValue) ResetForScene();
            return;
        }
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
        if (Time.unscaledTime < nextPrune) return;
        nextPrune = Time.unscaledTime + 0.5f;
        throttle.Prune(Time.unscaledTime);
    }

    internal void ReceiveOrder(INetworkPlayer sender, LandingZoneOrder message)
    {
        if (!GameAccess.IsServer() || message.Protocol != ProtocolVersion ||
            !MissionProfile.AllowsModule("urban-combat") || sender == null || !sender.IsAuthenticated ||
            !sender.IsConnected || !sender.TryGetPlayer<Player>(out Player player) || player == null || player.HQ == null) return;
        Aircraft aircraft = player.Aircraft;
        if (aircraft == null || aircraft.disabled || aircraft.NetworkHQ != player.HQ) return;
        if (message.HasZone && (!float.IsFinite(message.X) || !float.IsFinite(message.Z))) return;
        ulong actorId = PlayerIdentity.Of(player);
        if (actorId == PlayerIdentity.None) actorId = (ulong)aircraft.persistentID.Id;
        if (!throttle.Allow(actorId, Time.unscaledTime, OrderInterval)) return;
        Apply(aircraft, message.HasZone, message.X, message.Z);
    }

    internal void ReceiveEvent(INetworkPlayer sender, LandingZoneEvent message)
    {
        NetworkManagerNuclearOption networkManager = GameAccess.NetworkManagerOrNull;
        NetworkClient client = networkManager != null ? networkManager.Client : null;
        if (GameAccess.IsServer() || message.Protocol != ProtocolVersion ||
            !MissionProfile.AllowsModule("urban-combat") || client == null || !client.Active || !client.IsConnected ||
            sender == null || !sender.IsAuthenticated || !sender.IsConnected || !ReferenceEquals(sender, client.Player)) return;
        if (message.HasZone && (!float.IsFinite(message.X) || !float.IsFinite(message.Y) || !float.IsFinite(message.Z))) return;
        if (!UnitRegistry.TryGetUnit(new PersistentID { Id = message.AircraftId }, out Unit unit) ||
            !(unit is Aircraft ac) || ac.disabled) return;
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

    private void OnDestroy() => ResetForScene();
}
