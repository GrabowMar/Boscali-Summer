using Mirage;
using Mirage.Serialization;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Net;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Visuals;

namespace BoscaliSummer.Features.Theater.Runtime;

[NetworkMessage]
internal struct UrbanSiegeNotice
{
    public byte Protocol;
    public byte Kind;
    public string Zone;
    public int Remaining;
    public string Defender;
}

[NetworkMessage]
internal struct UrbanBreachNotice
{
    public byte Protocol;
    public uint Nest;
}

/// <summary>
/// The siege runs on the host; joined players get each event and raise it locally, so their HUD and radio say the same.
/// </summary>
internal static class UrbanSiegeNet
{
    private const byte ProtocolVersion = 1;
    private const int MaxZoneLength = 48;
    private const int MaxFactionLength = 32;

    internal static void Relay(UrbanSiegeEventKind kind, string zoneName, int remaining, FactionHQ defender)
    {
        if (!GameAccess.IsServer() || !MissionProfile.AllowsModule("urban-combat") || NetHub.Live == null) return;
        NetHub.Live.Broadcast(new UrbanSiegeNotice
        {
            Protocol = ProtocolVersion, Kind = (byte)kind, Zone = NetText.Clip(zoneName, MaxZoneLength), Remaining = remaining,
            Defender = defender != null && defender.faction != null ? NetText.Clip(defender.faction.factionName, MaxFactionLength) : string.Empty,
        });
    }

    internal static void Write(NetworkWriter w, UrbanSiegeNotice m)
    {
        w.WriteByte(m.Protocol);
        w.WriteByte(m.Kind);
        w.WriteString(NetText.Clip(m.Zone, MaxZoneLength));
        w.WritePackedInt32(m.Remaining);
        w.WriteString(NetText.Clip(m.Defender, MaxFactionLength));
    }

    internal static UrbanSiegeNotice Read(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new UrbanSiegeNotice { Protocol = protocol };
        return new UrbanSiegeNotice
        {
            Protocol = protocol,
            Kind = r.ReadByte(),
            Zone = NetText.Clip(r.ReadString(), MaxZoneLength),
            Remaining = r.ReadPackedInt32(),
            Defender = NetText.Clip(r.ReadString(), MaxFactionLength),
        };
    }

    /// <summary>The breach flag lives on the host's marking only; a joined player's map pip and rooftop need it too.</summary>
    internal static void RelayBreach(Unit nest)
    {
        if (!GameAccess.IsServer() || !MissionProfile.AllowsModule("urban-combat") || NetHub.Live == null || nest == null) return;
        NetHub.Live.Broadcast(new UrbanBreachNotice { Protocol = ProtocolVersion, Nest = nest.persistentID.Id });
    }

    internal static void WriteBreach(NetworkWriter w, UrbanBreachNotice m)
    {
        w.WriteByte(m.Protocol);
        w.WritePackedUInt32(m.Nest);
    }

    internal static UrbanBreachNotice ReadBreach(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        return new UrbanBreachNotice { Protocol = protocol, Nest = protocol == ProtocolVersion ? r.ReadPackedUInt32() : 0u };
    }

    internal static void ReceiveBreach(INetworkPlayer sender, UrbanBreachNotice m)
    {
        if (GameAccess.IsServer() || m.Protocol != ProtocolVersion || !MissionProfile.AllowsModule("urban-combat") ||
            !NetHub.IsCurrentServerPeer(sender) ||
            !new PersistentID { Id = m.Nest }.TryGetUnit(out Unit nest) ||
            !nest.TryGetComponent(out OccupiedBuildingMarking marking)) return;
        marking.SetBreaching(true); // ends with the nest, as on the host
    }

    internal static void Receive(INetworkPlayer sender, UrbanSiegeNotice m)
    {
        if (GameAccess.IsServer() || m.Protocol != ProtocolVersion || !MissionProfile.AllowsModule("urban-combat") ||
            !NetHub.IsCurrentServerPeer(sender) ||
            m.Kind > (byte)UrbanSiegeEventKind.CityCleared) return;
        ZoneGarrisonManager.RaiseRemote((UrbanSiegeEventKind)m.Kind, NetText.Clip(m.Zone, MaxZoneLength), m.Remaining,
            string.IsNullOrEmpty(m.Defender) ? null : FactionRegistry.HqFromName(m.Defender));
    }
}
