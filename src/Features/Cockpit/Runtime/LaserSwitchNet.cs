using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Net;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;

namespace BoscaliSummer.Features.Cockpit.Runtime;

[NetworkMessage]
internal struct LaserSwitchMessage
{
    public byte Protocol;
    public uint Aircraft;
    public bool On;
}

/// <summary>
/// The laser inhibit on every copy of an aircraft. The host's copy keeps lasing the targets its pilot holds, and the
/// host's laser seekers follow it, so a joined pilot's switch has to reach it.
/// </summary>
internal static class LaserSwitchNet
{
    internal sealed class SceneService : ISceneService
    {
        public void ResetForScene() => Reset();
    }

    private const byte Version = 1;
    private const float MinIntervalSeconds = 0.05f;
    // What the designator tracked before this machine inhibited it.
    private static readonly Dictionary<uint, int> saved = new Dictionary<uint, int>();
    private static readonly SenderThrottle throttle = new SenderThrottle(64);

    internal static void Reset()
    {
        saved.Clear();
        throttle.Clear();
    }

    internal static void OnPeerDisconnected(INetworkPlayer peer)
    {
        if (peer == null) return;
        throttle.Remove(NetChannels.PeerKey(peer));
        if (peer.TryGetPlayer<Player>(out Player player) && player != null)
        {
            ulong id = PlayerIdentity.Of(player);
            if (id != PlayerIdentity.None) throttle.Remove(id);
        }
    }

    public static void Write(NetworkWriter w, LaserSwitchMessage m)
    {
        w.WriteByte(m.Protocol);
        w.WritePackedUInt32(m.Aircraft);
        w.WriteBooleanExtension(m.On);
    }

    public static LaserSwitchMessage Read(NetworkReader r)
    {
        var m = new LaserSwitchMessage { Protocol = r.ReadByte() };
        if (m.Protocol != Version) return m;
        m.Aircraft = r.ReadPackedUInt32();
        m.On = r.ReadBooleanExtension();
        return m;
    }

    /// <summary>Called on the pilot's machine once their own designator is switched.</summary>
    internal static void Report(Aircraft aircraft, bool on)
    {
        NetHub net = NetHub.Live;
        if (net == null || aircraft == null || !aircraft.persistentID.IsValid) return;
        var message = new LaserSwitchMessage { Protocol = Version, Aircraft = aircraft.persistentID.Id, On = on };
        if (GameAccess.IsServer()) net.Broadcast(message);
        else net.SendToServer(message);
    }

    // A player may only switch the aircraft they fly.
    internal static void FromPilot(INetworkPlayer sender, LaserSwitchMessage m)
    {
        if (!GameAccess.IsServer() || m.Protocol != Version || !NetChannels.TryResolveSender(sender, out Player player)) return;
        Aircraft aircraft = player.Aircraft;
        if (aircraft == null || aircraft.persistentID.Id != m.Aircraft || aircraft.Owner != sender || aircraft.disabled) return;
        float now = UnityEngine.Time.unscaledTime;
        throttle.Prune(now);
        if (!throttle.Allow(NetChannels.SenderKey(sender, player), now, MinIntervalSeconds)) return;
        Apply(aircraft, m.On);
        NetHub net = NetHub.Live;
        if (net != null) net.Broadcast(m);
    }

    internal static void FromHost(INetworkPlayer sender, LaserSwitchMessage m)
    {
        if (GameAccess.IsServer() || m.Protocol != Version || !NetHub.IsCurrentServerPeer(sender) ||
            !new PersistentID { Id = m.Aircraft }.TryGetUnit(out Unit unit) || !(unit is Aircraft aircraft) ||
            GameManager.IsLocalAircraft(aircraft)) return;
        Apply(aircraft, m.On);
    }

    private static void Apply(Aircraft aircraft, bool on)
    {
        LaserDesignator designator = aircraft.GetLaserDesignator();
        var maxTargetsRef = GameRefs.AircraftRefs.LaserDesignatorMaxTargetsRef;
        if (designator == null || maxTargetsRef == null) return;
        uint id = aircraft.persistentID.Id;
        if (!on)
        {
            int cur = designator.GetMaxTargets();
            if (cur > 0) saved[id] = cur;
            maxTargetsRef(designator) = 0;
        }
        else if (saved.TryGetValue(id, out int before))
        {
            maxTargetsRef(designator) = before;
            saved.Remove(id);
        }
    }
}
