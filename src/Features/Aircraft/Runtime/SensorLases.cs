using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Net;
using Mirage;
using Mirage.Serialization;

namespace BoscaliSummer.Features.Airframes.Runtime;

[NetworkMessage]
internal struct SensorLaseState
{
    public byte Protocol;
    /// <summary>The aircraft or ground unit doing the marking.</summary>
    public uint Source;
    /// <summary>Everything it marks now; empty releases.</summary>
    public uint[] Targets;
}

/// <summary>
/// The game keeps its lase list per machine. Marks the host makes for a mod sensor are sent out and mirrored here, so a
/// joined player's laser weapons get their shoot cue.
/// </summary>
internal static class SensorLases
{
    private const byte Version = 1;
    private const int MaxTargets = 8;
    private static readonly Dictionary<uint, uint[]> sent = new Dictionary<uint, uint[]>();
    private static readonly List<uint> publishScratch = new List<uint>(MaxTargets);
    private static readonly Dictionary<uint, (FactionHQ Hq, List<Unit> Units)> mirrors =
        new Dictionary<uint, (FactionHQ Hq, List<Unit> Units)>();

    public static void Write(NetworkWriter w, SensorLaseState m)
    {
        w.WriteByte(m.Protocol);
        w.WritePackedUInt32(m.Source);
        uint[] targets = m.Targets;
        int count = targets != null ? System.Math.Min(targets.Length, MaxTargets) : 0;
        w.WriteByte((byte)count);
        for (int i = 0; i < count; i++) w.WritePackedUInt32(targets[i]);
    }

    public static SensorLaseState Read(NetworkReader r)
    {
        var m = new SensorLaseState { Protocol = r.ReadByte(), Targets = System.Array.Empty<uint>() };
        if (m.Protocol != Version) return m;
        m.Source = r.ReadPackedUInt32();
        int count = r.ReadByte();
        if (count > MaxTargets)
        {
            m.Protocol = 0;
            return m;
        }
        m.Targets = new uint[count];
        for (int i = 0; i < count; i++) m.Targets[i] = r.ReadPackedUInt32();
        return m;
    }

    /// <summary>Host: what this source marks now. Null or empty when it let go.</summary>
    internal static void Publish(uint source, IEnumerable<Unit> targets)
    {
        if (!GameAccess.IsServer()) return;
        publishScratch.Clear();
        if (targets is IList<Unit> list)
        {
            for (int i = 0; i < list.Count && publishScratch.Count < MaxTargets; i++)
            {
                Unit unit = list[i];
                if (unit != null && !unit.disabled) publishScratch.Add(unit.persistentID.Id);
            }
        }
        else if (targets != null)
        {
            foreach (Unit unit in targets)
                if (unit != null && !unit.disabled && publishScratch.Count < MaxTargets) publishScratch.Add(unit.persistentID.Id);
        }

        uint[] marked;
        if (publishScratch.Count > 0)
        {
            if (sent.TryGetValue(source, out uint[] existing) && SameIds(existing, publishScratch))
            {
                marked = existing;
            }
            else
            {
                marked = publishScratch.ToArray();
                sent[source] = marked;
            }
        }
        else
        {
            if (!sent.Remove(source)) return;
            marked = System.Array.Empty<uint>();
        }
        NetHub net = NetHub.Live;
        if (net != null) net.Broadcast(new SensorLaseState { Protocol = Version, Source = source, Targets = marked });
    }

    private static bool SameIds(uint[] existing, List<uint> current)
    {
        if (existing == null || existing.Length != current.Count) return false;
        for (int i = 0; i < existing.Length; i++)
            if (existing[i] != current[i]) return false;
        return true;
    }

    internal static void Replay(INetworkPlayer player)
    {
        NetHub net = NetHub.Live;
        if (net == null) return;
        foreach (KeyValuePair<uint, uint[]> pair in sent)
            net.SendTo(player, new SensorLaseState { Protocol = Version, Source = pair.Key, Targets = pair.Value });
    }

    internal static void Receive(INetworkPlayer sender, SensorLaseState m)
    {
        if (GameAccess.IsServer() || !NetHub.IsCurrentServerPeer(sender) || m.Protocol != Version || m.Targets == null) return;
        Release(m.Source);
        var id = new PersistentID { Id = m.Source };
        if (m.Targets.Length == 0 || !id.TryGetUnit(out Unit source) || source.NetworkHQ == null) return;
        var held = new List<Unit>(m.Targets.Length);
        foreach (uint target in m.Targets)
        {
            if (!UnitRegistry.TryGetUnit(new PersistentID { Id = target }, out Unit unit) || unit == null || unit.disabled) continue;
            source.NetworkHQ.UpdateLasedState(unit, true);
            unit.onDisableUnit += Drop;
            held.Add(unit);
        }
        mirrors[m.Source] = (source.NetworkHQ, held);
    }

    internal static void Reset()
    {
        foreach (uint source in new List<uint>(mirrors.Keys)) Release(source);
        sent.Clear();
    }

    private static void Release(uint source)
    {
        if (!mirrors.TryGetValue(source, out (FactionHQ Hq, List<Unit> Units) mirror)) return;
        mirrors.Remove(source);
        foreach (Unit unit in mirror.Units)
        {
            if (ReferenceEquals(unit, null)) continue;
            unit.onDisableUnit -= Drop;
            if (mirror.Hq != null) mirror.Hq.UpdateLasedState(unit, false);
        }
    }

    // A laser seeker throws on a destroyed unit left in the list.
    private static void Drop(Unit unit)
    {
        if (ReferenceEquals(unit, null)) return;
        unit.onDisableUnit -= Drop;
        foreach ((FactionHQ Hq, List<Unit> Units) mirror in mirrors.Values)
            for (int i = mirror.Units.Count - 1; i >= 0; i--)
            {
                if (!ReferenceEquals(mirror.Units[i], unit)) continue;
                if (mirror.Hq != null) mirror.Hq.UpdateLasedState(unit, false);
                mirror.Units.RemoveAt(i);
            }
    }
}
