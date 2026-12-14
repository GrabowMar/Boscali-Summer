using System;
using System.Collections.Generic;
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
    private readonly HashSet<ConfigEntryBase> owned = new HashSet<ConfigEntryBase>();
    private readonly HashSet<ConfigEntryBase> dirty = new HashSet<ConfigEntryBase>();
    private readonly Dictionary<INetworkPlayer, float> peers = new Dictionary<INetworkPlayer, float>();
    private readonly SenderThrottle helloThrottle = new SenderThrottle(MaximumPeers);
    private readonly Dictionary<INetworkPlayer, string> peerMaps = new Dictionary<INetworkPlayer, string>();
    private readonly Dictionary<INetworkPlayer, string> peerVersions = new Dictionary<INetworkPlayer, string>();
    private readonly Dictionary<INetworkPlayer, float> turnedAway = new Dictionary<INetworkPlayer, float>();
    private readonly List<INetworkPlayer> leaving = new List<INetworkPlayer>();
    private readonly List<INetworkPlayer> dropped = new List<INetworkPlayer>();
    private readonly List<KeyValuePair<string, string>> outgoing = new List<KeyValuePair<string, string>>();
    private readonly HostValueLedger ledger = new HostValueLedger();

    private SettingsRegistry registry;
    private NetHub net;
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
    private bool wasServer;
    private bool battlefieldDirty;

    public void Configure(SettingsRegistry settingsRegistry, NetHub netHub, ManualLogSource log)
    {
        registry = settingsRegistry;
        net = netHub;
        logger = log;
        readLocal = ReadLocal;
        writeLocal = WriteLocal;
        SyncRegistry();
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

    internal void OnPeerAuthenticated(INetworkPlayer player)
    {
        if (player == null || !GameAccess.IsServer()) return;
        if (!peers.ContainsKey(player) && peers.Count >= MaximumPeers) EvictOldestPeer();
        peers[player] = Time.unscaledTime;
    }

    private void SyncRegistry()
    {
        if (registry == null) return;
        IReadOnlyList<ConfigEntryBase> hostEntries = registry.HostEntries;
        IReadOnlyList<ConfigEntryBase> switchEntries = registry.SwitchEntries;

        allowed.Clear();
        owned.Clear();
        for (int i = 0; i < hostEntries.Count; i++)
        {
            ConfigEntryBase entry = hostEntries[i];
            if (entry == null) continue;
            allowed[SettingsRegistry.Key(entry)] = entry;
            owned.Add(entry);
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
        bool server = GameAccess.IsServer();
        if (server)
        {
            wasServer = true;
            if (sessionActive) EndSession("now hosting");
            else MissionProfile.ClearRemoteBattlefieldOverrides();
            CheckPeerMaps(now);
            if ((dirty.Count > 0 || battlefieldDirty) && now >= nextFlush)
            {
                nextFlush = now + FlushInterval;
                PushChanges();
            }
            return;
        }

        if (wasServer)
        {
            wasServer = false;
            ClearServerState();
        }

        NetworkClient client = ClientOrNull();
        if (client == null || !client.Active)
        {
            if (sessionActive) EndSession("left the server");
            else MissionProfile.ClearRemoteBattlefieldOverrides();
            ResetHandshake();
            return;
        }
        if (!client.IsConnected || client.Player == null || !client.Player.IsAuthenticated ||
            answered || now < nextHello || !GameManager.GetLocalPlayer<Player>(out Player local) || local == null)
            return;
        if (helloAttempts >= HelloAttempts && !hostSilentShown)
        {
            hostSilentShown = true;
            NetHub.ServerSilent = true;
            LogWarning("The host did not answer the session handshake; it runs an older " +
                "Boscali Summer or none. Host-owned settings stay at this client's values.");
            Notice(HudTone.Caution, "HOST DID NOT ANSWER",
                "The host runs an older Boscali Summer or none; host-run panels may stay empty.");
        }
        helloAttempts++;
        nextHello = now + (helloAttempts > HelloAttempts ? SilentHelloInterval : HelloInterval);
        if (net != null)
            net.SendToServer(new SessionHello
            {
                Protocol = ProtocolVersion,
                Version = Plugin.PluginVersion,
                Maps = MapBuilds.Catalog(),
                Content = ContentPack.Signature,
            });
    }

    private void TurnAwayIfMapDiffers(INetworkPlayer player, string hosted, float now)
    {
        if (turnedAway.ContainsKey(player) || !peerMaps.TryGetValue(player, out string maps) || !MapBuilds.Mismatch(hosted, maps)) return;
        turnedAway[player] = now + TurnAwayDelay;
        LogWarning("Turning a client away: map " + MapBuilds.NameOf(hosted) + " differs from the host's build.");
    }

    private void CheckPeerMaps(float now)
    {
        if (now < nextMapCheck) return;
        nextMapCheck = now + 1f;
        helloThrottle.Prune(now);
        string hosted = MapBuilds.Hosted();

        leaving.Clear();
        foreach (KeyValuePair<INetworkPlayer, float> pair in peers)
            if (pair.Key == null || !pair.Key.IsAuthenticated) leaving.Add(pair.Key);
        for (int i = 0; i < leaving.Count; i++) RemovePeer(leaving[i]);

        leaving.Clear();
        foreach (INetworkPlayer player in peerMaps.Keys)
            if (!peers.ContainsKey(player)) leaving.Add(player);
        for (int i = 0; i < leaving.Count; i++) RemovePeer(leaving[i]);

        if (hosted != checkedMap)
        {
            checkedMap = hosted;
            leaving.Clear();
            leaving.AddRange(peerMaps.Keys);
            for (int i = 0; i < leaving.Count; i++) TurnAwayIfMapDiffers(leaving[i], hosted, now);
        }

        leaving.Clear();
        foreach (KeyValuePair<INetworkPlayer, float> due in turnedAway)
            if (now >= due.Value) leaving.Add(due.Key);
        for (int i = 0; i < leaving.Count; i++)
        {
            INetworkPlayer player = leaving[i];
            RemovePeer(player);
            try { player.Disconnect(); }
            catch (Exception error) { LogWarning("Could not disconnect a client: " + error.Message); }
        }
    }

    private void RemovePeer(INetworkPlayer player)
    {
        if (player == null) return;
        peers.Remove(player);
        peerMaps.Remove(player);
        peerVersions.Remove(player);
        turnedAway.Remove(player);
    }

    private void ClearServerState()
    {
        peers.Clear();
        helloThrottle.Clear();
        peerMaps.Clear();
        peerVersions.Clear();
        turnedAway.Clear();
        dirty.Clear();
        battlefieldDirty = false;
        checkedMap = "";
    }

    private void ResetHandshake()
    {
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

    private static NetworkClient ClientOrNull()
    {
        try
        {
            NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
            return network != null ? network.Client : null;
        }
        catch (Exception ex) { ModLog.WarnOnce("SessionNet.ClientOrNull", ex); return null; }
    }

    private static ulong PeerKey(INetworkPlayer sender) =>
        sender.TryGetPlayer<Player>(out Player player) && player != null
            ? PlayerIdentity.Of(player)
            : (0x4000000000000000UL | unchecked((uint)sender.GetHashCode()));

    internal void ReceiveHello(INetworkPlayer sender, SessionHello hello)
    {
        if (registry == null || !GameAccess.IsServer() || hello.Protocol != ProtocolVersion ||
            sender == null || !sender.IsAuthenticated || !sender.IsConnected)
            return;

        float now = Time.unscaledTime;
        if (!helloThrottle.Allow(PeerKey(sender), now, HelloSpacing)) return;
        if (!peers.ContainsKey(sender) && peers.Count >= MaximumPeers) EvictOldestPeer();
        peers[sender] = now;

        if (!string.Equals(hello.Version, Plugin.PluginVersion, StringComparison.Ordinal))
            LogWarning("A client joined with Boscali Summer " + (hello.Version ?? "?") +
                "; this host runs " + Plugin.PluginVersion + ". Mismatched versions can break panels.");

        peerMaps[sender] = hello.Maps ?? "";
        peerVersions[sender] = hello.Version ?? "";
        TurnAwayIfMapDiffers(sender, MapBuilds.Hosted(), now);
        if (hello.Content != ContentPack.Signature && !turnedAway.ContainsKey(sender))
        {
            turnedAway[sender] = now + TurnAwayDelay;
            LogWarning("Turning a client away: its asset packs differ from the host's.");
        }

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
            if (!TrySend(sender, Message(flags, chunks[i], i == 0 ? disabledBattlefield : ""))) break;
        }
    }

    private void EvictOldestPeer()
    {
        INetworkPlayer oldest = null;
        float oldestTime = float.MaxValue;
        foreach (KeyValuePair<INetworkPlayer, float> peer in peers)
        {
            if (peer.Key == null || !peer.Key.IsAuthenticated)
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
        if (applying || !GameAccess.IsServer() || peers.Count == 0) return;
        battlefieldDirty = true;
    }

    private void OnSettingChanged(object sender, SettingChangedEventArgs change)
    {
        if (applying || change?.ChangedSetting == null || !GameAccess.IsServer()) return;
        SyncRegistry();
        if (!owned.Contains(change.ChangedSetting)) return;
        dirty.Add(change.ChangedSetting);
    }

    private void PushChanges()
    {
        outgoing.Clear();
        bool sendBattlefield = battlefieldDirty;
        battlefieldDirty = false;
        if (sendBattlefield)
        {
            SyncRegistry();
            IReadOnlyList<ConfigEntryBase> hostEntries = registry.HostEntries;
            for (int i = 0; i < hostEntries.Count; i++)
                if (hostEntries[i] != null)
                    outgoing.Add(new KeyValuePair<string, string>(SettingsRegistry.Key(hostEntries[i]), hostEntries[i].GetSerializedValue()));
        }
        else
        {
            foreach (ConfigEntryBase entry in dirty)
                outgoing.Add(new KeyValuePair<string, string>(SettingsRegistry.Key(entry), entry.GetSerializedValue()));
        }
        dirty.Clear();
        if (peers.Count == 0) return;

        string disabledBattlefield = sendBattlefield ? MissionProfile.DisabledBattlefieldList : "";
        List<KeyValuePair<string[], string[]>> chunks = HostValueChunks.Split(outgoing);
        dropped.Clear();
        foreach (KeyValuePair<INetworkPlayer, float> peer in peers)
        {
            for (int i = 0; i < chunks.Count; i++)
            {
                byte flags = i == 0 && sendBattlefield ? FlagBattlefield : (byte)0;
                if (TrySend(peer.Key, Message(flags, chunks[i], i == 0 ? disabledBattlefield : ""))) continue;
                dropped.Add(peer.Key);
                break;
            }
        }
        for (int i = 0; i < dropped.Count; i++) RemovePeer(dropped[i]);
    }

    private static HostSettingsMessage Message(byte flags, KeyValuePair<string[], string[]> chunk, string disabledBattlefield) =>
        new HostSettingsMessage
        {
            Protocol = ProtocolVersion,
            Version = Plugin.PluginVersion,
            Map = MapBuilds.Hosted(),
            Flags = flags,
            DisabledBattlefield = disabledBattlefield ?? "",
            Keys = chunk.Key,
            Values = chunk.Value,
        };

    private bool TrySend(INetworkPlayer peer, HostSettingsMessage message)
    {
        if (peer == null || !peer.IsAuthenticated || net == null) return false;
        try
        {
            net.SendTo(peer, message);
            return true;
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("SessionNet.TrySend", ex);
            return false;
        }
    }

    internal void ReceiveSettings(INetworkPlayer sender, HostSettingsMessage message)
    {
        if (registry == null || GameAccess.IsServer() || message.Protocol != ProtocolVersion || registry.File == null ||
            sender == null || !sender.IsAuthenticated || !sender.IsConnected ||
            message.Keys == null || message.Values == null || message.Keys.Length != message.Values.Length ||
            message.Keys.Length > HostValueChunks.MaximumEntries)
            return;

        NetworkClient client = ClientOrNull();
        if (client == null || !client.Active || !client.IsConnected || !ReferenceEquals(sender, client.Player))
            return;

        if ((message.Flags & FlagReply) != 0)
        {
            answered = true;
            if (hostSilentShown)
            {
                hostSilentShown = false;
                NetHub.ServerSilent = false;
                LogInfo("The host answered the session handshake late; Boscali requests to the host resume.");
                Notice(HudTone.Ready, "HOST ANSWERED", "Host-run panels and requests are live again.");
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
        }

        if (!sessionActive) BeginSession();
        if ((message.Flags & FlagBattlefield) != 0)
            MissionProfile.ApplyRemoteBattlefieldOverrides(MissionProfile.Parse(message.DisabledBattlefield));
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
        SyncRegistry();
        savedSaveOnSet = registry.File.SaveOnConfigSet;
        sessionActive = true;
        registry.File.SaveOnConfigSet = false;
        ConfigMenu.SetReadOnly(registry.HostEntries, true);
    }

    private void EndSession(string reason)
    {
        if (!sessionActive || registry?.File == null)
        {
            MissionProfile.ClearRemoteBattlefieldOverrides();
            return;
        }
        SyncRegistry();
        applying = true;
        try
        {
            ledger.Restore(writeLocal);
        }
        finally
        {
            applying = false;
        }
        MissionProfile.ClearRemoteBattlefieldOverrides();
        ConfigMenu.SetReadOnly(registry.HostEntries, false);
        registry.File.SaveOnConfigSet = savedSaveOnSet;
        sessionActive = false;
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
        MissionProfile.ClearRemoteBattlefieldOverrides();
        MissionProfile.Changed -= OnProfileChanged;
        if (registry?.File != null) registry.File.SettingChanged -= OnSettingChanged;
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
        int count = v.Keys == null || v.Values == null ? 0 : Math.Min(v.Keys.Length, v.Values.Length);
        if (count > HostValueChunks.MaximumEntries) count = HostValueChunks.MaximumEntries;
        w.WriteByte((byte)count);
        for (int i = 0; i < count; i++)
        {
            w.WriteString(v.Keys[i]);
            w.WriteString(v.Values[i]);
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
            keys[i] = r.ReadString();
            values[i] = r.ReadString();
        }
        message.Keys = keys;
        message.Values = values;
        return message;
    }
}
