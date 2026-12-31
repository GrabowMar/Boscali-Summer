using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using BepInEx.Logging;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Features.Multiplayer.Domain;

namespace BoscaliSummer.Features.Multiplayer.Runtime;

[NetworkMessage]
internal struct SessionHello
{
    public byte Protocol;
    public string Version;
    public string Maps;
    public long Content;
}

[NetworkMessage]
internal struct HostSettingsMessage
{
    public byte Protocol;
    public string Version;
    public string Map;
    public byte Flags;
    public string DisabledBattlefield;
    public string[] Keys;
    public string[] Values;
}

/// <summary>
/// The handshake when a player joins: warns about another mod version, disconnects clients whose map or asset packs differ,
/// and lends the host's settings to clients for the session.
/// </summary>
internal sealed class SessionNet : MonoBehaviour
{
    internal const byte ProtocolVersion = 5;
    internal const byte FlagReply = 1;
    internal const byte FlagComplete = 2;
    internal const byte FlagBattlefield = 4;

    private const string HudChannel = "session";
    private const float HelloInterval = 4f;
    private const int HelloAttempts = 4;
    // A vanilla host error-charges every unknown message, so after the quick tries ask only now and then.
    private const float SilentHelloInterval = 30f;
    private const float HelloSpacing = 2f;
    private const float FlushInterval = 0.5f;
    private const float TurnAwayDelay = 1.5f;
    private const int MaximumPeers = 64;
    private const int MaximumVersionLength = 32;
    private const int MaximumMapsLength = 160;
    private const int MaximumDisabledLength = 512;

    private readonly Dictionary<string, ConfigEntryBase> allowed =
        new Dictionary<string, ConfigEntryBase>(StringComparer.Ordinal);
    private readonly Dictionary<string, ConfigEntryBase> switches =
        new Dictionary<string, ConfigEntryBase>(StringComparer.Ordinal);
    private readonly List<string> switchMismatches = new List<string>();
    private readonly HashSet<ConfigEntryBase> dirty = new HashSet<ConfigEntryBase>();
    // Transport authentication also succeeds for vanilla clients. Only a compatible
    // SessionHello enrolls a player in host settings broadcasts.
    private readonly Dictionary<INetworkPlayer, float> peers = new Dictionary<INetworkPlayer, float>();
    private readonly Dictionary<INetworkPlayer, ulong> peerKeys = new Dictionary<INetworkPlayer, ulong>();
    private readonly SenderThrottle helloThrottle = new SenderThrottle(MaximumPeers);
    private readonly Dictionary<INetworkPlayer, string> peerMaps = new Dictionary<INetworkPlayer, string>();
    private readonly Dictionary<INetworkPlayer, string> peerVersions = new Dictionary<INetworkPlayer, string>();
    private readonly Dictionary<INetworkPlayer, (float Due, bool ContentMismatch)> turnedAway =
        new Dictionary<INetworkPlayer, (float, bool)>();
    private readonly List<INetworkPlayer> leaving = new List<INetworkPlayer>();
    private readonly Dictionary<INetworkPlayer, float> retrySnapshotAt = new Dictionary<INetworkPlayer, float>();
    private readonly List<HostSettingsMessage> pendingReply = new List<HostSettingsMessage>();
    private const int MaximumReplyChunks = 64;
    private readonly List<KeyValuePair<string, string>> outgoing = new List<KeyValuePair<string, string>>();
    private readonly HostValueLedger ledger = new HostValueLedger();
    private readonly HashSet<ConfigEntryBase> sessionEntries = new HashSet<ConfigEntryBase>();

    private SettingsRegistry registry;
    private NetHub net;
    private INetworkPlayer sessionPlayer;
    private ManualLogSource logger;
    private Func<string, string> readLocal;
    private Action<string, string> writeLocal;

    private string checkedMap = "";
    private string hostVersion = "";
    private float nextMapCheck;
    private float nextHello;
    private float nextFlush;
    private int helloAttempts;
    private bool answered;
    private bool hostSilentShown;
    private bool versionShown;
    private bool mapShown;
    private bool savedSaveOnSet;
    private bool sessionActive;
    private bool applying;
    private MessageHandler serverHandler;
    private bool battlefieldDirty;

    public void Configure(SettingsRegistry settingsRegistry, NetHub netHub, ManualLogSource log)
    {
        if (net != null) net.PeerDisconnected -= OnPeerDisconnected;
        if (registry != null && registry.File != null)
            registry.File.SettingChanged -= OnSettingChanged;
        MissionProfile.Changed -= OnProfileChanged;

        registry = settingsRegistry;
        net = netHub;
        logger = log;
        readLocal = ReadLocal;
        writeLocal = WriteLocal;
        if (net != null) net.PeerDisconnected += OnPeerDisconnected;
        if (registry != null && registry.File != null)
            registry.File.SettingChanged += OnSettingChanged;
        MissionProfile.Changed += OnProfileChanged;
    }

    /// <summary>Host: joined players whose Boscali Summer answered the handshake.</summary>
    internal int BoscaliPeers => peerVersions.Count;

    /// <summary>Host: of <see cref="BoscaliPeers"/>, those on another version.</summary>
    internal int PeersOnOtherVersion
    {
        get
        {
            int count = 0;
            foreach (KeyValuePair<INetworkPlayer, string> peer in peerVersions)
                if (!string.Equals(peer.Value, Plugin.PluginVersion, StringComparison.Ordinal)) count++;
            return count;
        }
    }

    internal string HostVersion => hostVersion;
    internal bool HostSilent => hostSilentShown;
    internal int HostValues => sessionActive ? ledger.Count : 0;

    private void SyncRegistry()
    {
        if (registry == null) return;
        IReadOnlyList<ConfigEntryBase> hostEntries = registry.HostEntries;
        IReadOnlyList<ConfigEntryBase> switchEntries = registry.SwitchEntries;

        allowed.Clear();
        for (int i = 0; i < hostEntries.Count; i++)
        {
            ConfigEntryBase entry = hostEntries[i];
            if (entry == null) continue;
            allowed[SettingsRegistry.Key(entry)] = entry;
            if (sessionActive) sessionEntries.Add(entry);
        }

        switches.Clear();
        for (int i = 0; i < switchEntries.Count; i++)
        {
            ConfigEntryBase entry = switchEntries[i];
            if (entry == null) continue;
            switches[SettingsRegistry.Key(entry)] = entry;
        }

        if (sessionActive) ConfigMenu.SetReadOnly(hostEntries, true);
    }

    private void Update()
    {
        if (registry == null) return;
        float now = Time.unscaledTime;
        NetworkManagerNuclearOption network = NetworkOrNull();
        if (TrackServer(network != null ? network.Server : null))
        {
            MissionProfile.ClearRemoteBattlefieldOverrides();
            CheckPeerMaps(now);
            if ((dirty.Count > 0 || battlefieldDirty) && now >= nextFlush && PushChanges())
                nextFlush = now + FlushInterval;
            return;
        }

        NetworkClient client = network != null ? network.Client : null;
        if (client == null || !client.Active || !client.IsConnected || client.Player == null ||
            !client.Player.IsConnected || !client.Player.IsAuthenticated)
        {
            TrackClient(null);
            MissionProfile.ClearRemoteBattlefieldOverrides();
            return;
        }
        TrackClient(client.Player);
        if (answered || now < nextHello || !GameManager.GetLocalPlayer<Player>(out Player local) || local == null)
            return;
        if (helloAttempts >= HelloAttempts && !hostSilentShown)
        {
            hostSilentShown = true;
            NetHub.ServerSilent = true;
            LogWarning("The host did not answer the session handshake; it runs an older " +
                "Boscali Summer or none. Host-owned settings stay at this client's values.");
            Notice(HudTone.Caution, "HOST DID NOT ANSWER",
                "The host runs an older Boscali Summer or none; host-run panels may stay empty.");
            nextHello = now + SilentHelloInterval;
            return;
        }
        helloAttempts++;
        nextHello = now + (hostSilentShown ? SilentHelloInterval : HelloInterval);
        // The slow hello is the sole exception to NetHub's silent-host send suppression.
        pendingReply.Clear();
        if (net == null) return;
        try
        {
            client.Player.Send(new SessionHello
            {
                Protocol = ProtocolVersion,
                Version = Plugin.PluginVersion,
                Maps = MapBuilds.Catalog(),
                Content = NetworkCatalogue.Signature,
            });
        }
        catch (Exception error) { ModLog.WarnOnce("SessionNet.Hello", error); }
    }

    private void TurnAwayIfMapDiffers(INetworkPlayer player, string hosted, float now)
    {
        if (turnedAway.ContainsKey(player) || !peerMaps.TryGetValue(player, out string maps) || !MapBuilds.Mismatch(hosted, maps)) return;
        turnedAway[player] = (now + TurnAwayDelay, false);
        LogWarning("Turning a client away: map " + MapBuilds.NameOf(hosted) + " differs from the host's build.");
    }

    private void CheckPeerMaps(float now)
    {
        if (now < nextMapCheck) return;
        nextMapCheck = now + 1f;
        helloThrottle.Prune(now);
        leaving.Clear();
        foreach (KeyValuePair<INetworkPlayer, float> pair in peers)
            if (pair.Key == null || !pair.Key.IsConnected || !pair.Key.IsAuthenticated) leaving.Add(pair.Key);
        for (int i = 0; i < leaving.Count; i++) RemovePeer(leaving[i]);

        leaving.Clear();
        if (peers.Count == 0) return;

        string hosted = MapBuilds.Hosted();
        if (hosted != checkedMap)
        {
            checkedMap = hosted;
            foreach (INetworkPlayer player in peerMaps.Keys) TurnAwayIfMapDiffers(player, hosted, now);
        }

        foreach (var due in turnedAway)
            if (now >= due.Value.Due) leaving.Add(due.Key);
        for (int i = 0; i < leaving.Count; i++)
        {
            INetworkPlayer player = leaving[i];
            // A map transition can finish during the warning delay. Asset pack
            // incompatibility, unlike a map mismatch, is independent of the scene.
            if (!turnedAway[player].ContentMismatch && !MapBuilds.Mismatch(hosted, peerMaps[player]))
            {
                turnedAway.Remove(player);
                continue;
            }
            RemovePeer(player);
            try { player.Disconnect(); }
            catch (Exception error) { LogWarning("Could not disconnect a client: " + error.Message); }
        }

        // A connected client stops requesting snapshots after its handshake. Retry
        // a missed delta only for that client, using the latest host values.
        leaving.Clear();
        if (retrySnapshotAt.Count == 0) return;
        foreach (var retry in retrySnapshotAt)
            if (now >= retry.Value) leaving.Add(retry.Key);
        for (int i = 0; i < leaving.Count; i++) SendSnapshot(leaving[i], hosted);
        leaving.Clear();
    }

    internal void OnPeerDisconnected(INetworkPlayer player) => RemovePeer(player);

    private void RemovePeer(INetworkPlayer player)
    {
        if (player == null) return;
        if (peerKeys.TryGetValue(player, out ulong key))
        {
            peerKeys.Remove(player);
            helloThrottle.Remove(key);
        }
        helloThrottle.Remove(PeerKey(player));
        peers.Remove(player);
        peerMaps.Remove(player);
        peerVersions.Remove(player);
        turnedAway.Remove(player);
        retrySnapshotAt.Remove(player);
    }

    // A restart can replace Mirage's handler without an intervening inactive
    // frame, even when the NetworkServer component itself survives.
    private bool TrackServer(NetworkServer server)
    {
        bool active = server != null && server.Active;
        MessageHandler handler = active ? server.MessageHandler : null;
        if (!ReferenceEquals(handler, serverHandler))
        {
            if (serverHandler != null) ClearServerState();
            serverHandler = handler;
        }
        if (active) TrackClient(null);
        return active;
    }

    private void ClearServerState()
    {
        peers.Clear();
        peerKeys.Clear();
        helloThrottle.Clear();
        peerMaps.Clear();
        peerVersions.Clear();
        turnedAway.Clear();
        retrySnapshotAt.Clear();
        leaving.Clear();
        nextMapCheck = nextFlush = 0;
        dirty.Clear();
        battlefieldDirty = false;
        checkedMap = "";
    }

    // A reconnect can replace the player between frames without an inactive client tick.
    private void TrackClient(INetworkPlayer player)
    {
        if (ReferenceEquals(sessionPlayer, player)) return;
        if (sessionActive) EndSession("left the server");
        pendingReply.Clear();
        sessionPlayer = player;
        answered = false;
        mapShown = false;
        helloAttempts = 0;
        hostSilentShown = false;
        NetHub.ServerSilent = false;
        hostVersion = "";
        versionShown = false;
        switchMismatches.Clear();
        nextHello = Time.unscaledTime + 1f;
    }

    private static NetworkManagerNuclearOption NetworkOrNull()
    {
        try { return GameAccess.NetworkManagerOrNull; }
        catch (Exception ex) { ModLog.WarnOnce("SessionNet.NetworkOrNull", ex); return null; }
    }

    private static ulong PeerKey(INetworkPlayer sender)
    {
        if (sender.TryGetPlayer<Player>(out Player player) && player != null)
        {
            ulong id = PlayerIdentity.Of(player);
            if (id != PlayerIdentity.None) return id;
        }
        return 0x4000000000000000UL | unchecked((uint)RuntimeHelpers.GetHashCode(sender));
    }

    internal void ReceiveHello(INetworkPlayer sender, SessionHello hello)
    {
        if (registry == null || hello.Protocol != ProtocolVersion ||
            sender == null || sender.IsHost || !sender.IsAuthenticated || !sender.IsConnected)
            return;

        NetworkManagerNuclearOption network = NetworkOrNull();
        NetworkServer server = network != null ? network.Server : null;
        if (!TrackServer(server) || serverHandler == null) return;
        // A callback queued by the previous host may outlive its handler.
        IReadOnlyList<INetworkPlayer> players = server.AuthenticatedPlayers;
        int index = 0;
        while (index < players.Count && !ReferenceEquals(players[index], sender)) index++;
        if (index == players.Count) return;

        float now = Time.unscaledTime;
        ulong peerKey = PeerKey(sender);
        if (!helloThrottle.Allow(peerKey, now, HelloSpacing)) return;
        if (!peers.ContainsKey(sender) && peers.Count >= MaximumPeers) EvictOldestPeer();
        peers[sender] = now;
        peerKeys[sender] = peerKey;
        if (net != null) net.MarkModded(sender);

        if (!string.Equals(hello.Version, Plugin.PluginVersion, StringComparison.Ordinal))
            LogWarning("A client joined with Boscali Summer " + (hello.Version ?? "?") +
                "; this host runs " + Plugin.PluginVersion + ". Mismatched versions can break panels.");

        peerMaps[sender] = hello.Maps ?? "";
        peerVersions[sender] = hello.Version ?? "";
        string hosted = MapBuilds.Hosted();
        if (hello.Content != NetworkCatalogue.Signature)
        {
            bool pending = turnedAway.TryGetValue(sender, out var warning);
            turnedAway[sender] = (pending ? warning.Due : now + TurnAwayDelay, true);
            if (!pending) LogWarning("Turning a client away: its asset packs differ from the host's.");
        }
        else TurnAwayIfMapDiffers(sender, hosted, now);

        SendSnapshot(sender, hosted);
    }

    private void SendSnapshot(INetworkPlayer sender, string hosted)
    {
        retrySnapshotAt.Remove(sender);
        outgoing.Clear();
        IReadOnlyList<ConfigEntryBase> hostEntries = registry.HostEntries;
        for (int i = 0; i < hostEntries.Count; i++)
            if (hostEntries[i] != null)
                outgoing.Add(new KeyValuePair<string, string>(SettingsRegistry.Key(hostEntries[i]), hostEntries[i].GetSerializedValue()));

        IReadOnlyList<ConfigEntryBase> switchEntries = registry.SwitchEntries;
        for (int i = 0; i < switchEntries.Count; i++)
            if (switchEntries[i] != null)
                outgoing.Add(new KeyValuePair<string, string>(SettingsRegistry.Key(switchEntries[i]), switchEntries[i].GetSerializedValue()));

        string disabledBattlefield = MissionProfile.DisabledBattlefieldList;
        List<KeyValuePair<string[], string[]>> chunks = HostValueChunks.Split(outgoing);
        for (int i = 0; i < chunks.Count; i++)
        {
            byte flags = (byte)(FlagReply | (i == 0 ? FlagBattlefield : 0) | (i == chunks.Count - 1 ? FlagComplete : 0));
            if (!TrySend(sender, Message(flags, chunks[i], i == 0 ? disabledBattlefield : "", hosted))) break;
        }
    }

    private void EvictOldestPeer()
    {
        INetworkPlayer oldest = null;
        float oldestTime = float.MaxValue;
        foreach (KeyValuePair<INetworkPlayer, float> peer in peers)
        {
            if (peer.Key == null || !peer.Key.IsConnected || !peer.Key.IsAuthenticated)
            {
                oldest = peer.Key;
                break;
            }
            if (peer.Value >= oldestTime) continue;
            oldest = peer.Key;
            oldestTime = peer.Value;
        }
        if (oldest != null) RemovePeer(oldest);
    }

    private void OnProfileChanged()
    {
        if (applying || peers.Count == 0) return;
        battlefieldDirty = true;
    }

    private void OnSettingChanged(object sender, SettingChangedEventArgs change)
    {
        if (applying || peers.Count == 0 || change?.ChangedSetting == null) return;
        dirty.Add(change.ChangedSetting);
    }

    private bool PushChanges()
    {
        outgoing.Clear();
        bool sendBattlefield = battlefieldDirty;
        battlefieldDirty = false;
        if (peers.Count == 0)
        {
            dirty.Clear();
            return false;
        }
        // Filter against the live registry once per batch. A module can unregister
        // an entry after its change event but before this flush.
        IReadOnlyList<ConfigEntryBase> hostEntries = registry.HostEntries;
        for (int i = 0; i < hostEntries.Count; i++)
        {
            ConfigEntryBase entry = hostEntries[i];
            if (entry != null && (sendBattlefield || dirty.Contains(entry)))
                outgoing.Add(new KeyValuePair<string, string>(SettingsRegistry.Key(entry), entry.GetSerializedValue()));
        }
        dirty.Clear();
        if (!sendBattlefield && outgoing.Count == 0) return false;

        string hosted = MapBuilds.Hosted();
        string disabledBattlefield = sendBattlefield ? MissionProfile.DisabledBattlefieldList : "";
        List<KeyValuePair<string[], string[]>> chunks = HostValueChunks.Split(outgoing);
        foreach (KeyValuePair<INetworkPlayer, float> peer in peers)
        {
            if (retrySnapshotAt.ContainsKey(peer.Key)) continue;
            for (int i = 0; i < chunks.Count; i++)
            {
                byte flags = i == 0 && sendBattlefield ? FlagBattlefield : (byte)0;
                if (!TrySend(peer.Key, Message(flags, chunks[i], i == 0 ? disabledBattlefield : "", hosted))) break;
            }
        }
        return true;
    }

    private static HostSettingsMessage Message(byte flags, KeyValuePair<string[], string[]> chunk, string disabledBattlefield, string hosted) =>
        new HostSettingsMessage
        {
            Protocol = ProtocolVersion,
            Version = Plugin.PluginVersion,
            Map = hosted,
            Flags = flags,
            DisabledBattlefield = disabledBattlefield ?? "",
            Keys = chunk.Key,
            Values = chunk.Value,
        };

    private bool TrySend(INetworkPlayer peer, HostSettingsMessage message)
    {
        if (peer == null || !peer.IsConnected || !peer.IsAuthenticated || net == null) return false;
        try
        {
            net.SendTo(peer, message);
            return true;
        }
        catch (Exception ex)
        {
            if (peer.IsConnected && peer.IsAuthenticated && peerVersions.ContainsKey(peer))
                retrySnapshotAt[peer] = Time.unscaledTime + HelloInterval;
            ModLog.WarnOnce("SessionNet.TrySend", ex);
            return false;
        }
    }

    internal void ReceiveSettings(INetworkPlayer sender, HostSettingsMessage message)
    {
        if (registry == null || GameAccess.IsServer() || registry.File == null || !NetHub.IsCurrentServerPeer(sender))
            return;

        TrackClient(sender);
        if (message.Protocol != ProtocolVersion || message.Keys == null || message.Values == null ||
            message.Keys.Length != message.Values.Length || message.Keys.Length > HostValueChunks.MaximumEntries)
        {
            // A valid final chunk cannot repair a missing middle one. The next hello
            // requests a fresh reply from the same authenticated server.
            if ((message.Flags & FlagReply) != 0)
            {
                pendingReply.Clear();
                answered = false;
                ModLog.WarnOnce("SessionNet.InvalidReply", "Discarding an invalid host settings snapshot.");
            }
            return;
        }
        if ((message.Flags & FlagReply) != 0)
        {
            // Protocol 5 marks the first reply chunk with FlagBattlefield. Stage
            // the ordered reply before locking local settings or changing modules.
            if ((message.Flags & FlagBattlefield) != 0)
            {
                pendingReply.Clear();
                answered = false;
                helloAttempts = 0;
                nextHello = Time.unscaledTime + HelloInterval;
            }
            else if (pendingReply.Count == 0) return;
            if (pendingReply.Count >= MaximumReplyChunks)
            {
                pendingReply.Clear();
                ModLog.WarnOnce("SessionNet.Reply", "Host settings snapshot exceeded the chunk limit.");
                return;
            }
            pendingReply.Add(message);
            if ((message.Flags & FlagComplete) == 0) return;
            switchMismatches.Clear();
            try
            {
                for (int i = 0; i < pendingReply.Count; i++) ApplySettings(pendingReply[i]);
                answered = true;
            }
            finally { pendingReply.Clear(); }
            if (hostSilentShown)
            {
                hostSilentShown = false;
                NetHub.ServerSilent = false;
                LogInfo("The host answered the session handshake late; Boscali requests to the host resume.");
                Notice(HudTone.Ready, "HOST ANSWERED", "Host-run panels and requests work again.");
            }
            hostVersion = message.Version ?? "";
            if (!versionShown && !string.Equals(message.Version, Plugin.PluginVersion, StringComparison.Ordinal))
            {
                versionShown = true;
                string host = string.IsNullOrEmpty(message.Version) ? "?" : message.Version;
                LogWarning("Host runs Boscali Summer " + host + "; this client runs " + Plugin.PluginVersion + ".");
                Notice(HudTone.Caution, "BOSCALI SUMMER " + Plugin.PluginVersion + " · HOST " + host,
                    "Install the host's version so every panel matches.");
            }
            if (!mapShown && MapBuilds.Mismatch(message.Map, MapBuilds.Catalog()))
            {
                mapShown = true;
                Notice(HudTone.Caution, "MAP " + MapBuilds.NameOf(message.Map).ToUpperInvariant() + " DIFFERS FROM THE HOST'S BUILD",
                    "The host will end this connection. Install the host's Boscali Summer version.");
            }
            return;
        }
        // A broadcast can race the first reply. A complete snapshot includes
        // those values and is the first point at which the host owns settings.
        if (answered) ApplySettings(message);
    }

    private void ApplySettings(HostSettingsMessage message)
    {
        if (!sessionActive) BeginSession();
        if ((message.Flags & FlagBattlefield) != 0)
            MissionProfile.ApplyRemoteBattlefieldOverrides(MissionProfile.Parse(message.DisabledBattlefield));
        // Staged reply chunks are applied consecutively in one callback. The first
        // carries the profile, which can change which settings are registered.
        if ((message.Flags & FlagReply) == 0 || (message.Flags & FlagBattlefield) != 0)
            SyncRegistry();

        int changed = 0;
        applying = true;
        try
        {
            for (int i = 0; i < message.Keys.Length; i++)
            {
                if (!HostValueChunks.Fits(message.Keys[i], message.Values[i])) continue;
                if (switches.TryGetValue(message.Keys[i], out ConfigEntryBase own))
                {
                    if (!string.Equals(own.GetSerializedValue(), message.Values[i], StringComparison.OrdinalIgnoreCase))
                        switchMismatches.Add(own.Definition.Section.ToUpperInvariant() + " " +
                            (string.Equals(message.Values[i], "true", StringComparison.OrdinalIgnoreCase) ? "ON" : "OFF"));
                    continue;
                }
                if (ledger.Apply(message.Keys[i], message.Values[i], readLocal, writeLocal)) changed++;
            }
        }
        finally
        {
            applying = false;
        }
        if (changed > 0) LogInfo("Using " + changed + " host setting(s) for this session.");
        if ((message.Flags & (FlagReply | FlagComplete)) == (FlagReply | FlagComplete) && switchMismatches.Count > 0)
        {
            string list = string.Join(", ", switchMismatches);
            switchMismatches.Clear();
            LogWarning("The host's module switches differ from this client's: host has " + list +
                ". Match them in the config and restart the game.");
            Notice(HudTone.Caution, "HOST MODULES: " + list, "Match the host's module switches and restart.");
        }
    }

    private void BeginSession()
    {
        if (sessionActive || registry?.File == null) return;
        savedSaveOnSet = registry.File.SaveOnConfigSet;
        sessionActive = true;
        registry.File.SaveOnConfigSet = false;
    }

    private void EndSession(string reason)
    {
        if (!sessionActive || registry?.File == null)
        {
            MissionProfile.ClearRemoteBattlefieldOverrides();
            return;
        }
        // Module rollback unregisters settings but leaves them bound to the config file.
        // Include former entries for restoration only, never for incoming host updates.
        foreach (ConfigEntryBase entry in sessionEntries) allowed[SettingsRegistry.Key(entry)] = entry;
        applying = true;
        try
        {
            ledger.Restore(writeLocal);
            MissionProfile.ClearRemoteBattlefieldOverrides();
        }
        finally
        {
            ConfigMenu.SetReadOnly(new List<ConfigEntryBase>(sessionEntries), false);
            sessionEntries.Clear();
            allowed.Clear();
            registry.File.SaveOnConfigSet = savedSaveOnSet;
            sessionActive = false;
            applying = false;
        }
        try { registry.File.Save(); }
        catch (Exception e) { LogWarning("Could not save settings: " + e.Message); }
        LogInfo("Restored your own settings (" + reason + ").");
    }

    private string ReadLocal(string key) =>
        allowed.TryGetValue(key, out ConfigEntryBase entry) ? entry.GetSerializedValue() : null;

    private void WriteLocal(string key, string value)
    {
        if (!allowed.TryGetValue(key, out ConfigEntryBase entry)) return;
        try { entry.SetSerializedValue(value); }
        catch (Exception e) { LogWarning("Ignored host value for " + key + ": " + e.Message); }
    }

    private static void Notice(HudTone tone, string text, string detail) =>
        HudBus.Notice(HudChannel, tone, text, detail);

    private void LogInfo(string text) => (logger ?? Plugin.Logger)?.LogInfo("[Session] " + text);
    private void LogWarning(string text) => (logger ?? Plugin.Logger)?.LogWarning("[Session] " + text);

    private void OnApplicationQuit() => EndSession("quitting");

    private void OnDestroy()
    {
        EndSession("unloading");
        TrackClient(null);
        if (net != null) net.PeerDisconnected -= OnPeerDisconnected;
        MissionProfile.Changed -= OnProfileChanged;
        if (registry != null && registry.File != null) registry.File.SettingChanged -= OnSettingChanged;
        ClearServerState();
    }

    internal static void WriteHello(NetworkWriter w, SessionHello v)
    {
        w.WriteByte(v.Protocol);
        w.WriteString(NetText.Clip(v.Version, MaximumVersionLength));
        w.WriteString(NetText.Clip(v.Maps ?? "", MaximumMapsLength));
        w.WriteInt64(v.Content);
    }

    internal static SessionHello ReadHello(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new SessionHello { Protocol = protocol };
        return new SessionHello
        {
            Protocol = protocol,
            Version = NetText.Clip(r.ReadString(), MaximumVersionLength),
            Maps = NetText.Clip(r.ReadString(), MaximumMapsLength),
            Content = r.ReadInt64(),
        };
    }

    internal static void WriteSettings(NetworkWriter w, HostSettingsMessage v)
    {
        w.WriteByte(v.Protocol);
        w.WriteString(NetText.Clip(v.Version, MaximumVersionLength));
        w.WriteString(NetText.Clip(v.Map ?? "", MaximumMapsLength));
        w.WriteByte(v.Flags);
        w.WriteString(NetText.Clip(v.DisabledBattlefield ?? "", MaximumDisabledLength));
        int count = v.Keys == null || v.Values == null ? 0 : System.Math.Min(v.Keys.Length, v.Values.Length);
        if (count > HostValueChunks.MaximumEntries) count = HostValueChunks.MaximumEntries;
        w.WriteByte((byte)count);
        for (int i = 0; i < count; i++)
        {
            w.WriteString(v.Keys[i] ?? "");
            w.WriteString(v.Values[i] ?? "");
        }
    }

    internal static HostSettingsMessage ReadSettings(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        var message = new HostSettingsMessage { Protocol = protocol };
        if (protocol != ProtocolVersion) return message;
        message.Version = NetText.Clip(r.ReadString(), MaximumVersionLength);
        message.Map = NetText.Clip(r.ReadString(), MaximumMapsLength);
        message.Flags = r.ReadByte();
        message.DisabledBattlefield = NetText.Clip(r.ReadString(), MaximumDisabledLength);
        int count = r.ReadByte();
        if (count > HostValueChunks.MaximumEntries) return message;
        var keys = new string[count];
        var values = new string[count];
        for (int i = 0; i < count; i++)
        {
            keys[i] = NetText.Clip(r.ReadString(), HostValueChunks.MaximumKeyLength + 1);
            values[i] = NetText.Clip(r.ReadString(), HostValueChunks.MaximumValueLength + 1);
        }
        message.Keys = keys;
        message.Values = values;
        return message;
    }
}
