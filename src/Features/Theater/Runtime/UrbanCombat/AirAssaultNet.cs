using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Net;

namespace BoscaliSummer.Features.Theater.Runtime.UrbanCombat;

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

/// <summary>Host: the squad is back aboard; station ammo is not synced by the game.</summary>
[NetworkMessage]
internal struct RopeExfilDone
{
    public byte Protocol;
    public uint AircraftId;
    public byte Count;
}

internal sealed class AirAssaultNet : MonoBehaviour, ISceneService
{
    internal const byte ProtocolVersion = 1;
    private const float RequestInterval = 2f;

    private readonly SenderThrottle throttle = new SenderThrottle();
    private float nextPrune;

    public bool CanRequestExfil =>
        MissionProfile.AllowsModule("urban-combat") &&
        GameManager.GetLocalAircraft(out Aircraft aircraft) &&
        AirAssaultController.Instance != null && AirAssaultController.Instance.CanExfil(aircraft);

    internal static void WriteRequest(NetworkWriter writer, RopeExfilRequest value) =>
        writer.WriteByte(value.Protocol);

    internal static RopeExfilRequest ReadRequest(NetworkReader reader) =>
        new RopeExfilRequest { Protocol = reader.ReadByte() };

    internal static void WriteEvent(NetworkWriter writer, RopeExfilEvent value)
    {
        writer.WriteByte(value.Protocol);
        writer.WritePackedUInt32(value.AircraftId);
        writer.WriteSingle(value.X);
        writer.WriteSingle(value.Y);
        writer.WriteSingle(value.Z);
        writer.WriteByte(value.Count);
        writer.WriteSingle(value.Height);
    }

    internal static RopeExfilEvent ReadEvent(NetworkReader reader)
    {
        byte protocol = reader.ReadByte();
        if (protocol != ProtocolVersion) return new RopeExfilEvent { Protocol = protocol };
        return new RopeExfilEvent
        {
            Protocol = protocol,
            AircraftId = reader.ReadPackedUInt32(),
            X = reader.ReadSingle(),
            Y = reader.ReadSingle(),
            Z = reader.ReadSingle(),
            Count = reader.ReadByte(),
            Height = reader.ReadSingle(),
        };
    }

    internal static void WriteDone(NetworkWriter writer, RopeExfilDone value)
    {
        writer.WriteByte(value.Protocol);
        writer.WritePackedUInt32(value.AircraftId);
        writer.WriteByte(value.Count);
    }

    internal static RopeExfilDone ReadDone(NetworkReader reader)
    {
        byte protocol = reader.ReadByte();
        if (protocol != ProtocolVersion) return new RopeExfilDone { Protocol = protocol };
        return new RopeExfilDone { Protocol = protocol, AircraftId = reader.ReadPackedUInt32(), Count = reader.ReadByte() };
    }

    public void ResetForScene() => throttle.Clear();

    internal void BroadcastExfilDone(Aircraft aircraft, int count)
    {
        NetworkManagerNuclearOption networkManager = GameAccess.NetworkManagerOrNull;
        NetworkServer server = networkManager != null ? networkManager.Server : null;
        if (server == null || !server.Active) return;
        server.SendToAll(new RopeExfilDone { Protocol = ProtocolVersion, AircraftId = aircraft.persistentID.Id, Count = (byte)count },
            authenticatedOnly: true, excludeLocalPlayer: true);
    }

    public void RequestExfil()
    {
        if (!MissionProfile.AllowsModule("urban-combat") ||
            !GameManager.GetLocalAircraft(out Aircraft aircraft) || aircraft == null) return;
        if (GameAccess.IsServer())
        {
            Exfil(aircraft);
            return;
        }
        NetworkManagerNuclearOption networkManager = GameAccess.NetworkManagerOrNull;
        NetworkClient client = networkManager != null ? networkManager.Client : null;
        if (!NetHub.CanSendToServer(client)) return;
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
            Protocol = ProtocolVersion,
            AircraftId = aircraft.persistentID.Id,
            X = site.x,
            Y = site.y,
            Z = site.z,
            Count = (byte)count,
            Height = height,
        }, authenticatedOnly: true, excludeLocalPlayer: true);
    }

    private void Update()
    {
        if (Time.unscaledTime < nextPrune) return;
        nextPrune = Time.unscaledTime + 1f;
        throttle.Prune(Time.unscaledTime);
    }

    internal void ReceiveRequest(INetworkPlayer sender, RopeExfilRequest message)
    {
        if (!GameAccess.IsServer() || message.Protocol != ProtocolVersion ||
            !MissionProfile.AllowsModule("urban-combat") || sender == null || !sender.IsAuthenticated ||
            !sender.IsConnected || !sender.TryGetPlayer<Player>(out Player player) || player == null || player.HQ == null) return;
        Aircraft aircraft = player.Aircraft;
        if (aircraft == null || aircraft.disabled || aircraft.NetworkHQ != player.HQ) return;
        ulong actorId = PlayerIdentity.Of(player);
        if (actorId == PlayerIdentity.None) actorId = (ulong)aircraft.persistentID.Id;
        if (!throttle.Allow(actorId, Time.unscaledTime, RequestInterval)) return;
        Exfil(aircraft);
    }

    internal void ReceiveEvent(INetworkPlayer sender, RopeExfilEvent message)
    {
        NetworkManagerNuclearOption networkManager = GameAccess.NetworkManagerOrNull;
        NetworkClient client = networkManager != null ? networkManager.Client : null;
        if (GameAccess.IsServer() || message.Protocol != ProtocolVersion ||
            !MissionProfile.AllowsModule("urban-combat") || client == null || !client.Active || !client.IsConnected ||
            sender == null || !sender.IsAuthenticated || !sender.IsConnected || !ReferenceEquals(sender, client.Player)) return;
        if (message.Count == 0 || message.Count > 32 ||
            !float.IsFinite(message.X) || !float.IsFinite(message.Y) || !float.IsFinite(message.Z) ||
            !float.IsFinite(message.Height) || message.Height < 0f || message.Height > 500f)
            return;
        if (!UnitRegistry.TryGetUnit(new PersistentID { Id = message.AircraftId }, out Unit unit) ||
            !(unit is Aircraft aircraft) || aircraft.disabled) return;
        if (AirAssaultController.Instance != null)
            AirAssaultController.Instance.PlayExfil(aircraft, new Vector3(message.X, message.Y, message.Z), message.Count, message.Height);
    }

    internal void ReceiveDone(INetworkPlayer sender, RopeExfilDone message)
    {
        NetworkManagerNuclearOption networkManager = GameAccess.NetworkManagerOrNull;
        NetworkClient client = networkManager != null ? networkManager.Client : null;
        if (GameAccess.IsServer() || message.Protocol != ProtocolVersion || message.Count == 0 || message.Count > 32 ||
            client == null || !client.Active || !client.IsConnected ||
            sender == null || !sender.IsAuthenticated || !sender.IsConnected || !ReferenceEquals(sender, client.Player)) return;
        if (!UnitRegistry.TryGetUnit(new PersistentID { Id = message.AircraftId }, out Unit unit) || !(unit is Aircraft aircraft)) return;
        if (AirAssaultController.Instance != null) AirAssaultController.Instance.RefillFromHost(aircraft, message.Count);
    }
}
