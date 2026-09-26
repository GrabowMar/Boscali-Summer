using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Config;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Net;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Session.Domain;

namespace BoscaliSummer.Features.Session.Networking
{
    [NetworkMessage]
    internal struct SessionHello
    {
        public byte Protocol;
        public string Version;

        public string Maps;
    }

    [NetworkMessage]
    internal struct HostSettingsMessage
    {
        public byte Protocol;
        public string Version;

        public string Map;
        public byte Flags;
        public string[] Keys;
        public string[] Values;
    }

    internal sealed class SessionNet : MonoBehaviour
    {
        internal const byte ProtocolVersion = 2;

        internal const byte FlagReply = 1;

        internal const byte FlagComplete = 2;

        private const string HudChannel = "session";
        private const float RegistrationInterval = 0.5f;
        private const float HelloInterval = 4f;
        private const int HelloAttempts = 4;
        private const float HelloSpacing = 2f;
        private const float FlushInterval = 0.5f;
        private const int MaximumPeers = 64;
        private const int MaximumVersionLength = 32;
        private const int MaximumMapsLength = 160;

        private readonly Dictionary<string, ConfigEntryBase> allowed =
            new Dictionary<string, ConfigEntryBase>(StringComparer.Ordinal);
        private readonly Dictionary<string, ConfigEntryBase> switches =
            new Dictionary<string, ConfigEntryBase>(StringComparer.Ordinal);
        private readonly List<string> switchMismatches = new List<string>();
        private readonly HashSet<ConfigEntryBase> owned = new HashSet<ConfigEntryBase>();
        private readonly HashSet<ConfigEntryBase> dirty = new HashSet<ConfigEntryBase>();
        private readonly Dictionary<INetworkPlayer, float> peers = new Dictionary<INetworkPlayer, float>();

        private readonly Dictionary<INetworkPlayer, string> peerMaps = new Dictionary<INetworkPlayer, string>();
        private readonly Dictionary<INetworkPlayer, float> turnedAway = new Dictionary<INetworkPlayer, float>();
        private readonly List<INetworkPlayer> leaving = new List<INetworkPlayer>();
        private const float TurnAwayDelay = 1.5f;
        private string checkedMap = "";
        private float nextMapCheck;
        private readonly List<INetworkPlayer> dropped = new List<INetworkPlayer>();
        private readonly List<KeyValuePair<string, string>> outgoing = new List<KeyValuePair<string, string>>();
        private readonly HostValueLedger ledger = new HostValueLedger();
        private ConfigEntryBase[] entries = Array.Empty<ConfigEntryBase>();
        private ConfigEntryBase[] switchEntries = Array.Empty<ConfigEntryBase>();
        private Func<string, string> readLocal;
        private Action<string, string> writeLocal;

        private ConfigFile config;
        private HandlerSlot serverSlot, clientSlot;
        private HandlerSlot ServerHandlers => serverSlot ??= HandlerSlot.Of<SessionHello>(ReceiveHello);
        private HandlerSlot ClientHandlers => clientSlot ??= HandlerSlot.Of<HostSettingsMessage>(ReceiveSettings);
        private float nextRegistration;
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
        private static bool serializersInstalled;

        public void Configure(ConfigEntryBase[] hostOwned, ConfigEntryBase[] moduleSwitches)
        {
            entries = hostOwned ?? Array.Empty<ConfigEntryBase>();
            switchEntries = moduleSwitches ?? Array.Empty<ConfigEntryBase>();
            for (int i = 0; i < switchEntries.Length; i++)
                if (switchEntries[i] != null) switches[HostAuthority.Key(switchEntries[i])] = switchEntries[i];
            for (int i = 0; i < entries.Length; i++)
            {
                ConfigEntryBase entry = entries[i];
                if (entry == null) continue;
                config = config ?? entry.ConfigFile;
                allowed[HostAuthority.Key(entry)] = entry;
                owned.Add(entry);
            }
            readLocal = ReadLocal;
            writeLocal = WriteLocal;
            if (config != null) config.SettingChanged += OnSettingChanged;
            InstallSerializers();
        }

        private void Update()
        {
            float now = Time.unscaledTime;
            if (now >= nextRegistration)
            {
                nextRegistration = now + RegistrationInterval;
                Register();
            }

            bool server = GameAccess.IsServer();
            if (server)
            {
                if (sessionActive) EndSession("now hosting");
                CheckPeerMaps(now);
                if (dirty.Count > 0 && now >= nextFlush)
                {
                    nextFlush = now + FlushInterval;
                    PushChanges();
                }
                return;
            }

            NetworkClient client = ClientOrNull();
            if (client == null || !client.Active)
            {
                if (sessionActive) EndSession("left the server");
                ResetHandshake();
                return;
            }
            if (!client.IsConnected || client.Player == null || !client.Player.IsAuthenticated ||
                answered || now < nextHello || !GameManager.GetLocalPlayer<Player>(out Player local) || local == null)
                return;
            if (helloAttempts >= HelloAttempts)
            {
                if (!hostSilentShown)
                {
                    hostSilentShown = true;
                    Plugin.Logger?.LogWarning("[Session] The host did not answer the session handshake; it runs an older " +
                        "Boscali Summer or none. Host-owned settings stay at this client's values.");
                    Notice(HudTone.Caution, "HOST DID NOT ANSWER",
                        "The host runs an older Boscali Summer or none; host-run panels may stay empty.");
                }
                return;
            }
            helloAttempts++;
            nextHello = now + HelloInterval;
            client.Send(new SessionHello { Protocol = ProtocolVersion, Version = Plugin.PluginVersion, Maps = MapBuilds.Catalog() });
        }

        private void Register()
        {
            NetworkManagerNuclearOption network;
            try { network = GameAccess.NetworkManagerOrNull; }
            catch { return; }

            MessageHandler server = network != null && network.Server != null && network.Server.Active ? network.Server.MessageHandler : null;
            if (ServerHandlers.Swap(server)) peers.Clear();

            NetworkClient netClient = network != null ? network.Client : null;
            MessageHandler client = netClient != null ? netClient.MessageHandler : null;
            if (ClientHandlers.Swap(client))
            {
                if (sessionActive) EndSession("changed server");
                ResetHandshake();
            }
        }

        private void TurnAwayIfMapDiffers(INetworkPlayer player, string hosted, float now)
        {
            if (turnedAway.ContainsKey(player) || !peerMaps.TryGetValue(player, out string maps) || !MapBuilds.Mismatch(hosted, maps)) return;
            turnedAway[player] = now + TurnAwayDelay;
            Plugin.Logger?.LogWarning("[Session] Turning a client away: map " + MapBuilds.NameOf(hosted) + " differs from the host's build.");
        }

        private void CheckPeerMaps(float now)
        {
            if (now < nextMapCheck) return;
            nextMapCheck = now + 1f;
            string hosted = MapBuilds.Hosted();
            leaving.Clear();
            foreach (INetworkPlayer player in peerMaps.Keys)
                if (!peers.ContainsKey(player)) leaving.Add(player);
            foreach (INetworkPlayer player in leaving) peerMaps.Remove(player);
            if (hosted != checkedMap)
            {
                checkedMap = hosted;
                leaving.Clear();
                leaving.AddRange(peerMaps.Keys);
                foreach (INetworkPlayer player in leaving) TurnAwayIfMapDiffers(player, hosted, now);
            }
            leaving.Clear();
            foreach (KeyValuePair<INetworkPlayer, float> due in turnedAway)
                if (now >= due.Value) leaving.Add(due.Key);
            foreach (INetworkPlayer player in leaving)
            {
                turnedAway.Remove(player);
                peerMaps.Remove(player);
                try { player.Disconnect(); }
                catch (Exception error) { Plugin.Logger?.LogWarning("[Session] Could not disconnect a client: " + error.Message); }
            }
        }

        private void ResetHandshake()
        {
            answered = false;
            mapShown = false;
            helloAttempts = 0;
            hostSilentShown = false;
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
            catch { return null; }
        }

        private void ReceiveHello(INetworkPlayer sender, SessionHello hello)
        {
            if (!GameAccess.IsServer() || hello.Protocol != ProtocolVersion || sender == null || !sender.IsAuthenticated)
                return;
            float now = Time.unscaledTime;
            if (peers.TryGetValue(sender, out float last) && now - last < HelloSpacing) return;
            if (!peers.ContainsKey(sender) && peers.Count >= MaximumPeers) EvictOldestPeer();
            peers[sender] = now;

            if (!string.Equals(hello.Version, Plugin.PluginVersion, StringComparison.Ordinal))
                Plugin.Logger?.LogWarning("[Session] A client joined with Boscali Summer " + (hello.Version ?? "?") +
                    "; this host runs " + Plugin.PluginVersion + ". Mismatched versions can break panels.");

            peerMaps[sender] = hello.Maps ?? "";
            TurnAwayIfMapDiffers(sender, MapBuilds.Hosted(), now);

            outgoing.Clear();
            for (int i = 0; i < entries.Length; i++)
                if (entries[i] != null) outgoing.Add(new KeyValuePair<string, string>(HostAuthority.Key(entries[i]), entries[i].GetSerializedValue()));

            for (int i = 0; i < switchEntries.Length; i++)
                if (switchEntries[i] != null) outgoing.Add(new KeyValuePair<string, string>(HostAuthority.Key(switchEntries[i]), switchEntries[i].GetSerializedValue()));
            List<KeyValuePair<string[], string[]>> chunks = HostValueChunks.Split(outgoing);
            for (int i = 0; i < chunks.Count; i++)
            {
                byte flags = (byte)(FlagReply | (i == chunks.Count - 1 ? FlagComplete : 0));
                if (!TrySend(sender, Message(flags, chunks[i]))) break;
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
            if (oldest != null) peers.Remove(oldest);
        }

        private void OnSettingChanged(object sender, SettingChangedEventArgs change)
        {
            if (applying || change?.ChangedSetting == null || !owned.Contains(change.ChangedSetting) ||
                !GameAccess.IsServer()) return;
            dirty.Add(change.ChangedSetting);
        }

        private void PushChanges()
        {
            outgoing.Clear();
            foreach (ConfigEntryBase entry in dirty)
                outgoing.Add(new KeyValuePair<string, string>(HostAuthority.Key(entry), entry.GetSerializedValue()));
            dirty.Clear();
            if (peers.Count == 0) return;

            List<KeyValuePair<string[], string[]>> chunks = HostValueChunks.Split(outgoing);
            dropped.Clear();
            foreach (KeyValuePair<INetworkPlayer, float> peer in peers)
            {
                for (int i = 0; i < chunks.Count; i++)
                {
                    if (TrySend(peer.Key, Message(0, chunks[i]))) continue;
                    dropped.Add(peer.Key);
                    break;
                }
            }
            for (int i = 0; i < dropped.Count; i++) peers.Remove(dropped[i]);
        }

        private static HostSettingsMessage Message(byte flags, KeyValuePair<string[], string[]> chunk) =>
            new HostSettingsMessage
            {
                Protocol = ProtocolVersion,
                Version = Plugin.PluginVersion,
                Map = MapBuilds.Hosted(),
                Flags = flags,
                Keys = chunk.Key,
                Values = chunk.Value
            };

        private static bool TrySend(INetworkPlayer peer, HostSettingsMessage message)
        {
            if (peer == null || !peer.IsAuthenticated) return false;
            try
            {
                peer.Send(message);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private void ReceiveSettings(INetworkPlayer _, HostSettingsMessage message)
        {
            if (GameAccess.IsServer() || message.Protocol != ProtocolVersion || config == null ||
                message.Keys == null || message.Values == null || message.Keys.Length != message.Values.Length ||
                message.Keys.Length > HostValueChunks.MaximumEntries)
                return;

            if ((message.Flags & FlagReply) != 0)
            {
                answered = true;
                if (!versionShown && !string.Equals(message.Version, Plugin.PluginVersion, StringComparison.Ordinal))
                {
                    versionShown = true;
                    string host = string.IsNullOrEmpty(message.Version) ? "?" : message.Version;
                    Plugin.Logger?.LogWarning("[Session] Host runs Boscali Summer " + host + "; this client runs " +
                        Plugin.PluginVersion + ".");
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
            if (changed > 0) Plugin.Logger?.LogInfo("[Session] Using " + changed + " host setting(s) for this session.");
            if ((message.Flags & (FlagReply | FlagComplete)) == (FlagReply | FlagComplete) && switchMismatches.Count > 0)
            {
                string list = string.Join(", ", switchMismatches);
                switchMismatches.Clear();
                Plugin.Logger?.LogWarning("[Session] The host's module switches differ from this client's: host has " + list +
                    ". Match them in the config and restart the game.");
                Notice(HudTone.Caution, "HOST MODULES: " + list, "Match the host's module switches and restart.");
            }
        }

        private void BeginSession()
        {
            if (sessionActive) return;
            savedSaveOnSet = config.SaveOnConfigSet;
            sessionActive = true;
            config.SaveOnConfigSet = false;
            ConfigMenu.SetReadOnly(entries, true);
        }

        private void EndSession(string reason)
        {
            if (!sessionActive || config == null) return;
            applying = true;
            try
            {
                ledger.Restore(writeLocal);
            }
            finally
            {
                applying = false;
            }
            ConfigMenu.SetReadOnly(entries, false);
            config.SaveOnConfigSet = savedSaveOnSet;
            sessionActive = false;
            try { config.Save(); }
            catch (Exception e) { Plugin.Logger?.LogWarning("[Session] Could not save settings: " + e.Message); }
            Plugin.Logger?.LogInfo("[Session] Restored your own settings (" + reason + ").");
        }

        private string ReadLocal(string key) =>
            allowed.TryGetValue(key, out ConfigEntryBase entry) ? entry.GetSerializedValue() : null;

        private void WriteLocal(string key, string value)
        {
            if (!allowed.TryGetValue(key, out ConfigEntryBase entry)) return;
            try { entry.SetSerializedValue(value); }
            catch (Exception e) { Plugin.Logger?.LogWarning("[Session] Ignored host value for " + key + ": " + e.Message); }
        }

        private static void Notice(HudTone tone, string text, string detail)
        {
            if (!ModuleServices.TryGet(out IHudBoard board)) return;
            board.Notice(HudChannel, tone, text, detail);
        }

        private void OnApplicationQuit() => EndSession("quitting");

        private void OnDestroy()
        {
            EndSession("unloading");
            if (config != null) config.SettingChanged -= OnSettingChanged;
            ServerHandlers.Release();
            ClientHandlers.Release();
            peers.Clear();
        }

        private static void InstallSerializers()
        {
            if (serializersInstalled) return;
            serializersInstalled = true;

            MirageSerializers.Install<SessionHello>((Action<NetworkWriter, SessionHello>)((w, v) =>
            {
                w.WriteByte(v.Protocol);
                w.WriteString(NetText.Clip(v.Version, MaximumVersionLength));
                w.WriteString(NetText.Clip(v.Maps ?? "", MaximumMapsLength));
            }),
            (Func<NetworkReader, SessionHello>)(r =>
            {
                byte protocol = r.ReadByte();
                if (protocol != ProtocolVersion) return new SessionHello { Protocol = protocol };
                return new SessionHello
                {
                    Protocol = protocol, Version = NetText.Clip(r.ReadString(), MaximumVersionLength),
                    Maps = NetText.Clip(r.ReadString(), MaximumMapsLength),
                };
            }));

            MirageSerializers.Install<HostSettingsMessage>((Action<NetworkWriter, HostSettingsMessage>)((w, v) =>
            {
                w.WriteByte(v.Protocol);
                w.WriteString(NetText.Clip(v.Version, MaximumVersionLength));
                w.WriteString(NetText.Clip(v.Map ?? "", MaximumMapsLength));
                w.WriteByte(v.Flags);
                int count = v.Keys == null || v.Values == null ? 0 : Math.Min(v.Keys.Length, v.Values.Length);
                if (count > HostValueChunks.MaximumEntries) count = HostValueChunks.MaximumEntries;
                w.WriteByte((byte)count);
                for (int i = 0; i < count; i++)
                {
                    w.WriteString(v.Keys[i]);
                    w.WriteString(v.Values[i]);
                }
            }),
            (Func<NetworkReader, HostSettingsMessage>)(r =>
            {
                byte protocol = r.ReadByte();
                var message = new HostSettingsMessage { Protocol = protocol };
                if (protocol != ProtocolVersion) return message;
                message.Version = NetText.Clip(r.ReadString(), MaximumVersionLength);
                message.Map = NetText.Clip(r.ReadString(), MaximumMapsLength);
                message.Flags = r.ReadByte();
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
            }));
        }
    }
}
