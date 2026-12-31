using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Net;

namespace BoscaliSummer.Core.Game;

/// <summary>A joined pilot's JETTISON STORES: only the host empties stations. It names no aircraft; the host takes the sender's own.</summary>
[NetworkMessage]
internal struct JettisonRequest
{
    public byte Protocol;
}

/// <summary>The loaded missiles, bombs and rocket pods that hang in the open, and dropping them.</summary>
internal static class ExternalStores
{
    private const byte ProtocolVersion = 1;
    private const float AirborneRadarAlt = 0.2f;
    private static readonly SenderThrottle throttle = new SenderThrottle();

    private static bool IsExternal(WeaponMount m) =>
        m != null && !m.turret && !m.missileBay && !m.radar && !m.tailHook && !m.slingloadHook &&
        !m.countermeasure && !m.Cargo && !m.Troops && !m.GunAmmo && (m.info == null || !m.info.gun);

    // Loaded missiles, bombs and rocket pods of a station that hang in the open. The others of its kind may sit in a bay.
    internal static int Outside(WeaponStation s)
    {
        int n = 0;
        if (s == null) return n;
        foreach (Weapon w in s.Weapons)
            if (w != null && (w is MountedMissile || w is MissileLauncher) && w.GetAmmoTotal() > 0 && IsExternal(w.mount) &&
                (w.hardpoint == null || w.hardpoint.bayDoors == null || w.hardpoint.bayDoors.Length == 0)) n++;
        return n;
    }

    /// <summary>Drops them from the aircraft the local player flies.</summary>
    internal static void Jettison(Aircraft a)
    {
        if (a == null || a.disabled) return;
        NetHub net = NetHub.Live;
        if (GameAccess.IsServer()) Drop(a);
        else if (net != null) net.SendToServer(new JettisonRequest { Protocol = ProtocolVersion });
    }

    internal static void Write(NetworkWriter writer, JettisonRequest message) => writer.WriteByte(message.Protocol);

    internal static JettisonRequest Read(NetworkReader reader) => new JettisonRequest { Protocol = reader.ReadByte() };

    internal static void OnPeerDisconnected(INetworkPlayer peer)
    {
        if (peer == null) return;
        throttle.Remove(NetChannels.PeerKey(peer));
        if (peer.TryGetPlayer<Player>(out Player player) && player != null)
            throttle.Remove(PlayerIdentity.Of(player));
    }

    internal static void Clear() => throttle.Clear();

    internal static void Receive(INetworkPlayer sender, JettisonRequest message)
    {
        if (!GameAccess.IsServer() || message.Protocol != ProtocolVersion || !NetChannels.TryResolveSender(sender, out Player player)) return;
        Aircraft a = player.Aircraft;
        if (a == null || a.Owner != sender || a.disabled || a.radarAlt < AirborneRadarAlt) return;
        float now = Time.unscaledTime;
        throttle.Prune(now);
        if (!throttle.Allow(NetChannels.SenderKey(sender, player), now, 1f)) return;
        Drop(a);
    }

    // Empties the stations the way the game's own missions do: every peer hears of it, and the aircraft can be rearmed.
    private static void Drop(Aircraft a)
    {
        for (int i = 0; i < a.weaponStations.Count; i++)
        {
            WeaponStation s = a.weaponStations[i];
            int outside = Outside(s);
            if (outside == 0) continue;
            s.Weapons.RemoveAll(w => w == null); // went down with a wing
            s.AccountAmmo();
            // The game takes missiles from the outermost in, so the ones left are those in the bays.
            float left = s.Weapons[0] is MountedMissile ? Mathf.Clamp01((s.Ammo - outside) / (float)s.Weapons.Count) : 0f;
            s.SetAmmoLevel(left);
            a.RpcSetStationAmmoLevel((byte)i, left);
        }
        a.RequestRearm();
    }
}
