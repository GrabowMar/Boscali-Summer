using System;
using System.Runtime.CompilerServices;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;

namespace BoscaliSummer.Core.Net;

/// <summary>
/// Declarative host-authoritative command and client broadcast wrappers over <see cref="NetHub"/>, baking in
/// <see cref="GameAccess.IsServer"/>, authenticated <see cref="Player"/> resolution, per-sender <see cref="SenderThrottle"/>
/// with disconnect cleanup, <see cref="NetHub.IsCurrentServerPeer"/>, and <see cref="PatchGuard"/> fault isolation.
/// </summary>
internal static class NetChannels
{
    internal static bool TryResolveSender(INetworkPlayer sender, out Player player)
    {
        player = null;
        return sender != null && sender.IsAuthenticated && sender.IsConnected &&
            sender.TryGetPlayer<Player>(out player) && player != null;
    }

    internal static ulong PeerKey(INetworkPlayer peer) =>
        peer != null ? (uint)RuntimeHelpers.GetHashCode(peer) : 0UL;

    internal static ulong SenderKey(INetworkPlayer sender, Player player)
    {
        ulong id = PlayerIdentity.Of(player);
        return id != PlayerIdentity.None ? id : PeerKey(sender);
    }

    internal static Action<INetworkPlayer, TMsg> HostCommandHandler<TMsg>(
        ModuleContext ctx,
        float minIntervalS,
        Action<Player, TMsg> onHost,
        string subsystem = null,
        Func<Player, TMsg, ulong> throttleKey = null,
        int throttleCapacity = 64)
    {
        if (onHost == null) throw new ArgumentNullException(nameof(onHost));
        return HostCommandHandler<TMsg>(
            ctx,
            minIntervalS,
            (_, player, msg) => onHost(player, msg),
            subsystem,
            throttleKey,
            throttleCapacity);
    }

    internal static Action<INetworkPlayer, TMsg> HostCommandHandler<TMsg>(
        ModuleContext ctx,
        float minIntervalS,
        Action<INetworkPlayer, Player, TMsg> onHost,
        string subsystem = null,
        Func<Player, TMsg, ulong> throttleKey = null,
        int throttleCapacity = 64)
    {
        if (onHost == null) throw new ArgumentNullException(nameof(onHost));
        string tag = ctx != null ? ctx.ModuleId + "." + typeof(TMsg).Name : typeof(TMsg).Name;
        Action<INetworkPlayer, TMsg> handler = BuildHostHandler(
            ctx?.Net,
            tag,
            minIntervalS,
            onHost,
            subsystem,
            throttleKey,
            throttleCapacity,
            out Action cleanup);
        ctx?.OnTeardown(cleanup);
        return handler;
    }

    internal static Action<INetworkPlayer, TMsg> ServerBroadcastHandler<TMsg>(
        string tag,
        Action<TMsg> onClient,
        string subsystem = null)
    {
        if (onClient == null) throw new ArgumentNullException(nameof(onClient));
        string reportKey = "Net.Client." + (string.IsNullOrEmpty(tag) ? typeof(TMsg).Name : tag);

        return (sender, message) =>
        {
            if (GameAccess.IsServer()) return;
            if (!NetHub.IsCurrentServerPeer(sender)) return;
            if (!string.IsNullOrEmpty(subsystem) && !MissionProfile.AllowsModule(subsystem)) return;

            try
            {
                onClient(message);
            }
            catch (Exception ex)
            {
                PatchGuard.Report(reportKey, ex);
            }
        };
    }

    private static Action<INetworkPlayer, TMsg> BuildHostHandler<TMsg>(
        NetHub net,
        string tag,
        float minIntervalS,
        Action<INetworkPlayer, Player, TMsg> onHost,
        string subsystem,
        Func<Player, TMsg, ulong> throttleKey,
        int throttleCapacity,
        out Action cleanup)
    {
        string reportKey = "Net.Host." + (string.IsNullOrEmpty(tag) ? typeof(TMsg).Name : tag);
        var throttle = new SenderThrottle(throttleCapacity);

        void OnServerState(bool active)
        {
            if (!active) throttle.Clear();
        }

        void OnPeerDisconnected(INetworkPlayer peer)
        {
            if (peer == null) return;
            throttle.Remove(PeerKey(peer));
            if (peer.TryGetPlayer<Player>(out Player p) && p != null)
            {
                ulong id = PlayerIdentity.Of(p);
                if (id != PlayerIdentity.None) throttle.Remove(id);
            }
        }

        NetHub.ServerStateChanged += OnServerState;
        if (net != null) net.PeerDisconnected += OnPeerDisconnected;

        cleanup = () =>
        {
            NetHub.ServerStateChanged -= OnServerState;
            if (net != null) net.PeerDisconnected -= OnPeerDisconnected;
            throttle.Clear();
        };

        return (sender, message) =>
        {
            if (!GameAccess.IsServer()) return;
            if (!string.IsNullOrEmpty(subsystem) && !MissionProfile.AllowsModule(subsystem)) return;
            if (!TryResolveSender(sender, out Player player)) return;

            if (minIntervalS > 0f)
            {
                float now = Time.unscaledTime;
                throttle.Prune(now);
                ulong key = throttleKey != null ? throttleKey(player, message) : SenderKey(sender, player);
                if (!throttle.Allow(key, now, minIntervalS)) return;
            }

            try
            {
                onHost(sender, player, message);
            }
            catch (Exception ex)
            {
                PatchGuard.Report(reportKey, ex);
            }
        };
    }

    internal static Action RegisterHostCommand<TMsg>(
        NetHub net,
        string tag,
        float minIntervalS,
        Action<NetworkWriter, TMsg> write,
        Func<NetworkReader, TMsg> read,
        Action<Player, TMsg> onHost,
        string subsystem = null,
        Func<Player, TMsg, ulong> throttleKey = null,
        int throttleCapacity = 64)
    {
        if (onHost == null) throw new ArgumentNullException(nameof(onHost));
        return RegisterHostCommand(
            net,
            tag,
            minIntervalS,
            write,
            read,
            (_, player, msg) => onHost(player, msg),
            subsystem,
            throttleKey,
            throttleCapacity);
    }

    internal static Action RegisterHostCommand<TMsg>(
        NetHub net,
        string tag,
        float minIntervalS,
        Action<NetworkWriter, TMsg> write,
        Func<NetworkReader, TMsg> read,
        Action<INetworkPlayer, Player, TMsg> onHost,
        string subsystem = null,
        Func<Player, TMsg, ulong> throttleKey = null,
        int throttleCapacity = 64)
    {
        if (onHost == null) throw new ArgumentNullException(nameof(onHost));
        if (net == null) return () => { };

        Action<INetworkPlayer, TMsg> handleServer = BuildHostHandler(
            net,
            tag,
            minIntervalS,
            onHost,
            subsystem,
            throttleKey,
            throttleCapacity,
            out Action cleanup);
        Action unregister = net.RegisterMessage(write, read, onServer: handleServer);

        return () =>
        {
            cleanup();
            unregister?.Invoke();
        };
    }

    internal static Action RegisterServerBroadcast<TMsg>(
        NetHub net,
        string tag,
        Action<NetworkWriter, TMsg> write,
        Func<NetworkReader, TMsg> read,
        Action<TMsg> onClient,
        string subsystem = null)
    {
        if (onClient == null) throw new ArgumentNullException(nameof(onClient));
        if (net == null) return () => { };

        Action<INetworkPlayer, TMsg> handleClient = ServerBroadcastHandler(tag, onClient, subsystem);
        return net.RegisterMessage(write, read, onClient: handleClient);
    }
}
