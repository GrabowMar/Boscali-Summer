using Mirage;
using Mirage.Serialization;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Net;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Runtime.UrbanCombat;

[NetworkMessage]
internal struct UrbanSiegeNotice
{
    public byte Protocol;
    public byte Kind;
    public string Zone;
    public int Remaining;
}

/// <summary>
/// The siege runs on the host; joined players get each event and raise it locally, so their HUD and radio say the same.
/// </summary>
internal static class UrbanSiegeNet
{
    private const byte ProtocolVersion = 1;
    private const int MaxZoneLength = 48;

    internal static void Relay(UrbanSiegeEventKind kind, string zoneName, int remaining)
    {
        if (!GameAccess.IsServer() || NetHub.Live == null) return;
        NetHub.Live.Broadcast(new UrbanSiegeNotice
        {
            Protocol = ProtocolVersion, Kind = (byte)kind, Zone = NetText.Clip(zoneName, MaxZoneLength), Remaining = remaining,
        });
    }

    internal static void Write(NetworkWriter w, UrbanSiegeNotice m)
    {
        w.WriteByte(m.Protocol);
        w.WriteByte(m.Kind);
        w.WriteString(m.Zone);
        w.WritePackedInt32(m.Remaining);
    }

    internal static UrbanSiegeNotice Read(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new UrbanSiegeNotice { Protocol = protocol };
        return new UrbanSiegeNotice { Protocol = protocol, Kind = r.ReadByte(), Zone = r.ReadString(), Remaining = r.ReadPackedInt32() };
    }

    internal static void Receive(INetworkPlayer sender, UrbanSiegeNotice m)
    {
        if (GameAccess.IsServer() || m.Protocol != ProtocolVersion || !NetHub.IsCurrentServerPeer(sender) ||
            m.Kind > (byte)UrbanSiegeEventKind.CityCleared) return;
        ZoneGarrisonManager.RaiseRemote((UrbanSiegeEventKind)m.Kind, NetText.Clip(m.Zone, MaxZoneLength), m.Remaining);
    }
}
