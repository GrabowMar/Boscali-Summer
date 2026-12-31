using System;
using System.Collections.Generic;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;

namespace BoscaliSummer.Core.Net;

/// <summary>
/// Registers and sends all mod network messages, tells features when a player joins, finishes loading or leaves, and
/// repeats join snapshots for late joiners.
/// </summary>
internal sealed class NetHub : MonoBehaviour, ISceneService
{
    private abstract class Binding
    {
        public MessageHandler BoundServer;
        public MessageHandler BoundClient;

        public abstract void AttachServer(MessageHandler handler);
        public abstract void DetachServer();
        public abstract void AttachClient(MessageHandler handler);
        public abstract void DetachClient();
    }

    private sealed class Binding<T> : Binding
    {
        public Action<INetworkPlayer, T> OnServer;
        public Action<INetworkPlayer, T> OnClient;

        public override void AttachServer(MessageHandler handler)
        {
            if (ReferenceEquals(handler, BoundServer)) return;
            DetachServer();
            BoundServer = handler;
            if (BoundServer != null && OnServer != null)
                BoundServer.RegisterHandler<T>((p, m) => OnServer?.Invoke(p, m), false);
        }

        public override void DetachServer()
        {
            if (BoundServer != null && OnServer != null)
            {
                try { BoundServer.UnregisterHandler<T>(); }
                catch (Exception ex) { ModLog.WarnOnce("NetHub.DetachServer", ex); }
            }
            BoundServer = null;
        }

        public override void AttachClient(MessageHandler handler)
        {
            if (ReferenceEquals(handler, BoundClient)) return;
            DetachClient();
            BoundClient = handler;
            if (BoundClient != null && OnClient != null)
                BoundClient.RegisterHandler<T>((p, m) => OnClient?.Invoke(p, m), false);
        }

        public override void DetachClient()
        {
            if (BoundClient != null && OnClient != null)
            {
                try { BoundClient.UnregisterHandler<T>(); }
                catch (Exception ex) { ModLog.WarnOnce("NetHub.DetachClient", ex); }
            }
            BoundClient = null;
        }
    }

    private readonly Dictionary<Type, Binding> bindings = new Dictionary<Type, Binding>();
    private readonly HashSet<Type> serializers = new HashSet<Type>();
    private NetworkServer subscribedServer;
    private NetworkClient subscribedClient;
    private MessageHandler currentServerHandler;
    private MessageHandler currentClientHandler;
    // Handlers detached by ResetForScene: Poll re-registers on the same object without telling listeners.
    private MessageHandler rebindServer;
    private MessageHandler rebindClient;
    private float nextPoll;
    private bool destroyed;
    private bool pruningPeers;

    public static NetHub Live { get; private set; }

    /// <summary>
    /// The server never answered the Boscali handshake, so it runs no or an incompatible Boscali Summer.
    /// Only slow session hellos continue. A vanilla server charges every unknown message against the sender.
    /// </summary>
    public static bool ServerSilent { get; set; }

    /// <summary>A remote player authenticated and has not loaded the map yet: only for state that needs no scene.</summary>
    public event Action<INetworkPlayer> PeerAuthenticated;

    /// <summary>
    /// A remote player authenticated and loaded the map: the game spawned its character. Scene state sent before
    /// that reaches a client that is still loading and is lost with the loading scene.
    /// </summary>
    public event Action<INetworkPlayer> ClientAuthenticated;

    /// <summary>A previously authenticated remote player disconnected from the server.</summary>
    public event Action<INetworkPlayer> PeerDisconnected;

    private struct ScheduledReplay
    {
        public INetworkPlayer Peer;
        public Action<INetworkPlayer> Send;
        public float DueAt;
    }

    private const int MaxScheduledReplays = 256;
    private readonly List<INetworkPlayer> joining = new List<INetworkPlayer>();
    private readonly HashSet<INetworkPlayer> connectedPeers = new HashSet<INetworkPlayer>();
    private readonly List<INetworkPlayer> droppedPeers = new List<INetworkPlayer>();
    private readonly List<ScheduledReplay> scheduledReplays = new List<ScheduledReplay>(8);

    /// <summary>Joined players whose Boscali Summer said hello: mod messages may be sent to them unprompted.</summary>
    public readonly HashSet<INetworkPlayer> Modded = new HashSet<INetworkPlayer>();
    public event Action<INetworkPlayer> ModdedPeerHello;

    internal void MarkModded(INetworkPlayer peer)
    {
        if (peer != null && peer.IsConnected && Modded.Add(peer))
        {
            connectedPeers.Add(peer);
            Notify(ModdedPeerHello, peer, "hello");
        }
    }
    public static event Action<bool> ServerStateChanged;
    public static event Action<bool> ClientStateChanged;

    private void Awake()
    {
        destroyed = false;
        Live = this;
    }

    private void OnDestroy()
    {
        destroyed = true;
        DetachAll();
        bindings.Clear();
        ClientAuthenticated = null;
        PeerAuthenticated = null;
        PeerDisconnected = null;
        ModdedPeerHello = null;
        Modded.Clear();
        joining.Clear();
        connectedPeers.Clear();
        droppedPeers.Clear();
        scheduledReplays.Clear();
        pruningPeers = false;
        nextPoll = 0f;
        if (Live == this || Live == null)
        {
            if (Live == this) Live = null;
            ServerSilent = false;
            ServerStateChanged = null;
            ClientStateChanged = null;
        }
    }

    public void ResetForScene()
    {
        // A map load keeps the connection. Listeners hear false/true only for a side whose handler changed or
        // stopped: raising it on every load wiped per-connection state the host sends once, at authentication
        // (the Wing hello, OPS and landing-zone join snapshots).
        scheduledReplays.Clear();
        rebindServer = currentServerHandler;
        rebindClient = currentClientHandler;
        DetachAll(notify: false);
        // Mirage can flush queued snapshots as soon as the map finishes loading,
        // before Update. Rebind now and check again next frame if the manager changes.
        nextPoll = 0f;
        Poll();
        if (rebindServer != null && currentServerHandler == null)
        {
            joining.Clear();
            Modded.Clear();
            connectedPeers.Clear();
            droppedPeers.Clear();
            NotifyStateChanged(ServerStateChanged, false);
        }
        if (rebindClient != null && currentClientHandler == null) NotifyStateChanged(ClientStateChanged, false);
        rebindServer = rebindClient = null;
    }

    private void Update()
    {
        if (destroyed) return;
        float now = Time.unscaledTime;
        bool duePoll = now >= nextPoll || HasReadyJoiner();
        if (duePoll)
        {
            nextPoll = now + 0.5f;
            Poll();
            if (joining.Count > 0) RaiseLoadedJoiners();
        }
        if (scheduledReplays.Count > 0) DrainScheduledReplays(now);
    }

    // Both targeted join replies and routine scene broadcasts need the same gate.
    internal static bool SceneReady(INetworkPlayer player) =>
        player != null && player.IsConnected && player.IsAuthenticated &&
        player.SceneIsReady && player.HasCharacter;

    // Revalidate the server before dispatching a snapshot without polling it every frame during a long load.
    private bool HasReadyJoiner()
    {
        foreach (INetworkPlayer player in joining)
            if (SceneReady(player)) return true;
        return false;
    }

    public Action RegisterMessage<T>(
        Action<NetworkWriter, T> write,
        Func<NetworkReader, T> read,
        Action<INetworkPlayer, T> onServer = null,
        Action<INetworkPlayer, T> onClient = null)
    {
        if (destroyed) return () => { };

        Type key = typeof(T);
        if (serializers.Add(key))
        {
            Writer<T>.Write = write;
            Reader<T>.Read = read;
            MessagePacker.RegisterMessage<T>();
        }

        var binding = new Binding<T> { OnServer = onServer, OnClient = onClient };
        if (bindings.TryGetValue(key, out Binding previous))
        {
            previous.DetachServer();
            previous.DetachClient();
        }
        bindings[key] = binding;

        Poll();
        if (currentServerHandler != null) binding.AttachServer(currentServerHandler);
        if (currentClientHandler != null) binding.AttachClient(currentClientHandler);

        return () =>
        {
            if (bindings.TryGetValue(key, out Binding current) && ReferenceEquals(current, binding))
            {
                binding.DetachServer();
                binding.DetachClient();
                bindings.Remove(key);
            }
        };
    }

    public void Broadcast<T>(T message, bool excludeLocalPlayer = true)
    {
        NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
        NetworkServer server = network != null ? network.Server : null;
        if (server != null && server.Active)
            server.SendToAll(message, authenticatedOnly: true, excludeLocalPlayer: excludeLocalPlayer);
    }

    public void SendTo<T>(INetworkPlayer player, T message)
    {
        if (player == null || !player.IsConnected || !player.IsAuthenticated || !GameAccess.IsServer()) return;
        player.Send(message);
    }

    private static bool ConnectedToServer(NetworkClient client) =>
        client != null && client.Active && client.IsConnected &&
        client.Player != null && client.Player.IsConnected && client.Player.IsAuthenticated;

    internal static bool CanSendToServer(NetworkClient client) => !ServerSilent && ConnectedToServer(client);

    internal static bool IsCurrentServerPeer(INetworkPlayer sender)
    {
        NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
        NetworkClient client = network != null ? network.Client : null;
        return ConnectedToServer(client) && ReferenceEquals(sender, client.Player);
    }

    public void SendToServer<T>(T message)
    {
        NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
        NetworkClient client = network != null ? network.Client : null;
        if (CanSendToServer(client)) client.Player.Send(message);
    }

    public void ScheduleJoinReplay(
        INetworkPlayer peer,
        Action<INetworkPlayer> send,
        float firstDelayS = 3f,
        float secondDelayS = 9f)
    {
        if (destroyed || peer == null || send == null || !GameAccess.IsServer()) return;
        if (!peer.IsConnected || !peer.IsAuthenticated) return;
        NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
        NetworkClient client = network != null ? network.Client : null;
        if (client != null && ReferenceEquals(peer, client.Player)) return;

        float now = Time.unscaledTime;
        if (firstDelayS > 0f) EnqueueReplay(peer, send, now + firstDelayS);
        if (secondDelayS > 0f) EnqueueReplay(peer, send, now + secondDelayS);
    }

    public void ScheduleJoinReplay(
        INetworkPlayer peer,
        Action<INetworkPlayer> send,
        ReadOnlySpan<float> delaysFromNowS)
    {
        if (destroyed || peer == null || send == null || delaysFromNowS.Length == 0 || !GameAccess.IsServer()) return;
        if (!peer.IsConnected || !peer.IsAuthenticated) return;
        NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
        NetworkClient client = network != null ? network.Client : null;
        if (client != null && ReferenceEquals(peer, client.Player)) return;

        float now = Time.unscaledTime;
        for (int i = 0; i < delaysFromNowS.Length; i++)
        {
            float delay = delaysFromNowS[i];
            if (delay > 0f) EnqueueReplay(peer, send, now + delay);
        }
    }

    private void EnqueueReplay(INetworkPlayer peer, Action<INetworkPlayer> send, float dueAt)
    {
        if (scheduledReplays.Count >= MaxScheduledReplays) return;
        for (int i = 0; i < scheduledReplays.Count; i++)
        {
            ScheduledReplay existing = scheduledReplays[i];
            if (ReferenceEquals(existing.Peer, peer) && Equals(existing.Send, send) &&
                System.Math.Abs(existing.DueAt - dueAt) < 0.25f)
                return;
        }
        scheduledReplays.Add(new ScheduledReplay { Peer = peer, Send = send, DueAt = dueAt });
    }

    private void CancelScheduledReplays(INetworkPlayer peer)
    {
        for (int i = scheduledReplays.Count - 1; i >= 0; i--)
            if (ReferenceEquals(scheduledReplays[i].Peer, peer))
                scheduledReplays.RemoveAt(i);
    }

    private void DrainScheduledReplays(float now)
    {
        if (!GameAccess.IsServer())
        {
            scheduledReplays.Clear();
            return;
        }
        for (int i = scheduledReplays.Count - 1; i >= 0 && !destroyed; i--)
        {
            ScheduledReplay item = scheduledReplays[i];
            if (item.Peer == null || !item.Peer.IsConnected || !item.Peer.IsAuthenticated)
            {
                scheduledReplays.RemoveAt(i);
                continue;
            }
            if (now < item.DueAt) continue;
            scheduledReplays.RemoveAt(i);
            try { item.Send(item.Peer); }
            catch (Exception ex) { PatchGuard.Report("NetHub.JoinReplay", ex); }
            if (i > scheduledReplays.Count) i = scheduledReplays.Count;
        }
    }

    internal void Poll()
    {
        if (destroyed) return;

        NetworkManagerNuclearOption network;
        try { network = GameAccess.NetworkManagerOrNull; }
        catch (Exception ex) { network = null; ModLog.WarnOnce("NetHub.NetworkManager", ex); }

        NetworkServer server = network != null ? network.Server : null;
        NetworkClient client = network != null ? network.Client : null;

        bool serverActive = server != null && server.Active;
        if (serverActive)
        {
            if (!ReferenceEquals(subscribedServer, server))
            {
                if (subscribedServer != null)
                {
                    try { subscribedServer.Authenticated.RemoveListener(OnServerAuthenticated); }
                    catch (Exception ex) { ModLog.WarnOnce("NetHub.RemoveAuthListenerPoll", ex); }
                }
                subscribedServer = server;
                subscribedServer.Authenticated.AddListener(OnServerAuthenticated);
            }
        }
        else if (subscribedServer != null)
        {
            try { subscribedServer.Authenticated.RemoveListener(OnServerAuthenticated); }
            catch (Exception ex) { ModLog.WarnOnce("NetHub.RemoveAuthListenerStop", ex); }
            subscribedServer = null;
        }

        MessageHandler nextServer = serverActive ? server.MessageHandler : null;
        if (!ReferenceEquals(nextServer, currentServerHandler))
        {
            bool hadServer = currentServerHandler != null || rebindServer != null;
            bool sameHandler = nextServer != null && ReferenceEquals(nextServer, rebindServer);
            currentServerHandler = nextServer;
            foreach (Binding binding in bindings.Values)
            {
                if (nextServer != null) binding.AttachServer(nextServer);
                else binding.DetachServer();
            }
            if (!sameHandler) // the same handler a map load detached: nothing changed for listeners
            {
                if (hadServer)
                {
                    joining.Clear();
                    Modded.Clear();
                    connectedPeers.Clear();
                    droppedPeers.Clear();
                    scheduledReplays.Clear();
                }
                if (hadServer && nextServer != null)
                {
                    NotifyStateChanged(ServerStateChanged, false);
                    if (destroyed) return;
                    NotifyStateChanged(ServerStateChanged, true);
                }
                else NotifyStateChanged(ServerStateChanged, nextServer != null);
                // Mirage's Authenticated event does not replay peers who joined between
                // server startup and this poll. Seed once per handler, never on a map rebind.
                if (!destroyed && nextServer != null)
                {
                    IReadOnlyList<INetworkPlayer> players = server.AuthenticatedPlayers;
                    for (int i = 0; i < players.Count && !destroyed; i++) OnServerAuthenticated(players[i]);
                }
            }
            if (destroyed) return;
        }

        if (serverActive && (connectedPeers.Count > 0 || Modded.Count > 0))
            PruneDisconnectedPeers();

        MessageHandler nextClient = client != null ? client.MessageHandler : null;
        if (!ReferenceEquals(nextClient, currentClientHandler))
        {
            bool hadClient = currentClientHandler != null || rebindClient != null;
            bool sameHandler = nextClient != null && ReferenceEquals(nextClient, rebindClient);
            currentClientHandler = nextClient;
            foreach (Binding binding in bindings.Values)
            {
                if (nextClient != null) binding.AttachClient(nextClient);
                else binding.DetachClient();
            }
            if (!sameHandler) // the same handler a map load detached: nothing changed for listeners
            {
                if (hadClient && nextClient != null)
                {
                    NotifyStateChanged(ClientStateChanged, false);
                    if (destroyed) return;
                    NotifyStateChanged(ClientStateChanged, true);
                }
                else NotifyStateChanged(ClientStateChanged, nextClient != null);
            }
        }

        // Connect() makes a new MessageHandler: bind it there, before a message the server sends at authentication arrives.
        if (!ReferenceEquals(subscribedClient, client))
        {
            if (subscribedClient != null)
            {
                try { subscribedClient.Started.RemoveListener(OnClientStarted); }
                catch (Exception ex) { ModLog.WarnOnce("NetHub.RemoveClientStartedPoll", ex); }
            }
            subscribedClient = client;
            if (client != null) client.Started.AddListener(OnClientStarted);
        }
    }

    private void PruneDisconnectedPeers()
    {
        if (pruningPeers) return;
        pruningPeers = true;
        try
        {
            droppedPeers.Clear();
            foreach (INetworkPlayer peer in connectedPeers)
                if (peer == null || !peer.IsConnected || !peer.IsAuthenticated) droppedPeers.Add(peer);
            foreach (INetworkPlayer peer in Modded)
                if ((peer == null || !peer.IsConnected || !peer.IsAuthenticated) && !connectedPeers.Contains(peer))
                    droppedPeers.Add(peer);
            if (droppedPeers.Count == 0) return;

            for (int i = 0; i < droppedPeers.Count && !destroyed; i++)
            {
                INetworkPlayer peer = droppedPeers[i];
                connectedPeers.Remove(peer);
                Modded.Remove(peer);
                joining.Remove(peer);
                CancelScheduledReplays(peer);
                if (peer != null) Notify(PeerDisconnected, peer, "disconnect");
            }
        }
        finally
        {
            droppedPeers.Clear();
            pruningPeers = false;
        }
    }

    // Runs inside Mirage's Connect(): a throw here would abort the join.
    private void OnClientStarted()
    {
        try { Poll(); }
        catch (Exception ex) { ModLog.WarnOnce("NetHub.ClientStarted", ex); }
    }

    private void OnServerAuthenticated(INetworkPlayer player)
    {
        if (player == null || player.IsHost || !player.IsConnected || !player.IsAuthenticated ||
            joining.Contains(player)) return;
        connectedPeers.Add(player);
        joining.Add(player);
        Notify(PeerAuthenticated, player, "authentication");
    }

    // The game marks a joiner not ready while it loads the map and spawns its character once it reports ready.
    private void RaiseLoadedJoiners()
    {
        for (int i = joining.Count - 1; i >= 0; i--)
        {
            INetworkPlayer player = joining[i];
            bool connected = player != null && player.IsConnected && player.IsAuthenticated;
            if (connected && !SceneReady(player)) continue;
            joining.RemoveAt(i);
            if (!connected)
            {
                if (player != null)
                {
                    CancelScheduledReplays(player);
                    if (connectedPeers.Remove(player) | Modded.Remove(player))
                        Notify(PeerDisconnected, player, "disconnect");
                    if (destroyed || joining.Count < i) return;
                }
                continue;
            }
            Notify(ClientAuthenticated, player, "join");
            if (destroyed || joining.Count < i) return;
        }
    }

    private void DetachAll(bool notify = true)
    {
        if (subscribedServer != null)
        {
            try { subscribedServer.Authenticated.RemoveListener(OnServerAuthenticated); }
            catch (Exception ex) { ModLog.WarnOnce("NetHub.RemoveAuthListenerDetach", ex); }
            subscribedServer = null;
        }
        if (subscribedClient != null)
        {
            try { subscribedClient.Started.RemoveListener(OnClientStarted); }
            catch (Exception ex) { ModLog.WarnOnce("NetHub.RemoveClientStartedDetach", ex); }
            subscribedClient = null;
        }
        bool hadServer = currentServerHandler != null;
        bool hadClient = currentClientHandler != null;
        currentServerHandler = null;
        currentClientHandler = null;
        foreach (Binding binding in bindings.Values)
        {
            binding.DetachServer();
            binding.DetachClient();
        }
        if (notify && hadServer) NotifyStateChanged(ServerStateChanged, false);
        if (notify && hadClient) NotifyStateChanged(ClientStateChanged, false);
    }

    private static void NotifyStateChanged(Action<bool> handler, bool available) =>
        Notify(handler, available, "state");

    // Each feature sends its own snapshot. One failed listener must not skip the others.
    private static void Notify<T>(Action<T> handler, T value, string stage)
    {
        if (handler == null) return;
        foreach (Action<T> listener in handler.GetInvocationList())
        {
            try { listener(value); }
            catch (Exception e) { Plugin.Logger?.LogWarning("NetHub " + stage + " listener failed: " + e); }
        }
    }
}
