using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Net;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

[NetworkMessage]
internal struct TuningKitMessage
{
    public byte Protocol;
    public uint Unit;
    /// <summary>Bit 0 coating, bit 1 capacitor, bit 2 fuel cells.</summary>
    public byte Flags;
}

/// <summary>Marks an aircraft that already wears its shared parts, so a late joiner can be told.</summary>
internal sealed class TuningKitTag : MonoBehaviour
{
    internal byte Flags;
}

/// <summary>
/// The tuning parts that matter off the pilot's own machine: the coating (radar returns), the capacitor (jamming) and
/// the fuel cells (tanker). The pilot applies the whole kit; the host and the other players apply only these.
/// </summary>
internal static class TuningNet
{
    private const byte Version = 1;
    private static readonly string[] Shared = { "RAM", "CAP", "CFC" };

    public static void Write(NetworkWriter w, TuningKitMessage m)
    {
        w.WriteByte(m.Protocol);
        w.WritePackedUInt32(m.Unit);
        w.WriteByte(m.Flags);
    }

    public static TuningKitMessage Read(NetworkReader r)
    {
        var m = new TuningKitMessage { Protocol = r.ReadByte() };
        if (m.Protocol != Version) return m;
        m.Unit = r.ReadPackedUInt32();
        m.Flags = r.ReadByte();
        if (m.Flags == 0 || m.Flags >= 1 << 3) m.Protocol = 0;
        return m;
    }

    /// <summary>Called on the pilot's machine once their kit is on.</summary>
    internal static void Report(Aircraft aircraft, IReadOnlyList<string> parts)
    {
        byte flags = 0;
        for (int i = 0; i < parts.Count; i++)
            for (int bit = 0; bit < Shared.Length; bit++)
                if (parts[i] == Shared[bit]) flags |= (byte)(1 << bit);
        NetHub net = NetHub.Live;
        if (flags == 0 || net == null || !aircraft.persistentID.IsValid) return;
        var message = new TuningKitMessage { Protocol = Version, Unit = aircraft.persistentID.Id, Flags = flags };
        if (!GameAccess.IsServer()) net.SendToServer(message);
        else
        {
            Keep(aircraft, flags);
            net.Broadcast(message);
        }
    }

    // A player may only fit the aircraft they fly, and only once: any mix of these three parts is a legal build.
    internal static void FromOwner(INetworkPlayer sender, TuningKitMessage m)
    {
        if (!GameAccess.IsServer() || !MissionProfile.AllowsModule(AircraftTuning.ModuleId) || m.Protocol != Version ||
            sender == null || !sender.IsAuthenticated || !sender.IsConnected ||
            !sender.TryGetPlayer<Player>(out Player player) || player == null) return;
        var id = new PersistentID { Id = m.Unit };
        if (!id.TryGetUnit(out Unit unit) || !(unit is Aircraft aircraft) || player.Aircraft != aircraft ||
            aircraft.Owner != sender || aircraft.disabled || aircraft.TryGetComponent(out TuningKitTag _)) return;
        Fit(aircraft, m.Flags);
        NetHub net = NetHub.Live;
        if (net != null) net.Broadcast(m);
    }

    internal static void FromHost(INetworkPlayer sender, TuningKitMessage m)
    {
        if (GameAccess.IsServer() || !MissionProfile.AllowsModule(AircraftTuning.ModuleId) ||
            !NetHub.IsCurrentServerPeer(sender) || m.Protocol != Version) return;
        var id = new PersistentID { Id = m.Unit };
        // The pilot's own aircraft already wears the whole kit; re-applying only these three would strip the rest.
        if (id.TryGetUnit(out Unit unit) && unit is Aircraft aircraft && !aircraft.LocalSim) Fit(aircraft, m.Flags);
    }

    internal static void Replay(INetworkPlayer player)
    {
        NetHub net = NetHub.Live;
        if (net == null || !GameAccess.IsServer()) return;
        foreach (Unit unit in UnitRegistry.allUnits)
        {
            if (unit == null || unit.disabled || !unit.TryGetComponent(out TuningKitTag tag)) continue;
            net.SendTo(player, new TuningKitMessage { Protocol = Version, Unit = unit.persistentID.Id, Flags = tag.Flags });
        }
    }

    private static void Fit(Aircraft aircraft, byte flags)
    {
        var parts = new List<string>(Shared.Length);
        for (int bit = 0; bit < Shared.Length; bit++)
            if ((flags & (1 << bit)) != 0) parts.Add(Shared[bit]);
        AircraftTuning.Apply(aircraft, parts);
        Keep(aircraft, flags);
    }

    private static void Keep(Aircraft aircraft, byte flags)
    {
        if (!aircraft.TryGetComponent(out TuningKitTag tag)) tag = aircraft.gameObject.AddComponent<TuningKitTag>();
        tag.Flags = flags;
    }
}
