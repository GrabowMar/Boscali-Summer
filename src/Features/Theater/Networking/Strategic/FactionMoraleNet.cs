using System.Collections;
using System.Collections.Generic;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Theater.Domain.Strategic;
using BoscaliSummer.Features.Theater.Runtime.Strategic;

namespace BoscaliSummer.Features.Theater.Networking.Strategic;

[NetworkMessage]
internal struct FactionMoraleChanged
{
    public byte Protocol;
    public int FactionHash;
    public float Morale;
}

internal sealed class FactionMoraleNet : MonoBehaviour
{
    internal const byte ProtocolVersion = 1;
    private const float BroadcastInterval = 2f;
    private const float HeartbeatInterval = 15f;
    private const float ChangeThreshold = 0.1f;
    private const int MaximumFactions = FactionMoraleState.MaximumFactions;

    private readonly Dictionary<int, float> remote = new Dictionary<int, float>(MaximumFactions);
    private readonly Dictionary<int, float> sent = new Dictionary<int, float>(MaximumFactions);
    private TheaterStateService owner;
    private float nextBroadcast;
    private float nextHeartbeat;

    internal void Configure(TheaterStateService manager) => owner = manager;

    internal static void Write(NetworkWriter writer, FactionMoraleChanged value)
    {
        writer.WriteByte(value.Protocol);
        writer.WritePackedInt32(value.FactionHash);
        writer.WriteSingle(value.Morale);
    }

    internal static FactionMoraleChanged Read(NetworkReader reader)
    {
        byte protocol = reader.ReadByte();
        if (protocol != ProtocolVersion) return new FactionMoraleChanged { Protocol = protocol };
        return new FactionMoraleChanged
        {
            Protocol = protocol,
            FactionHash = reader.ReadPackedInt32(),
            Morale = reader.ReadSingle(),
        };
    }

    internal void OnClientState(bool active) => remote.Clear();

    internal void ResetScene()
    {
        StopAllCoroutines();
        remote.Clear();
        sent.Clear();
        nextBroadcast = nextHeartbeat = 0f;
    }

    private void OnDestroy() => ResetScene();

    internal void OnServerAuthenticated(INetworkPlayer player)
    {
        if (!GameAccess.IsServer() || player == null) return;
        SendSnapshot(player);
        StartCoroutine(SendLateJoinSnapshot(player));
    }

    private IEnumerator SendLateJoinSnapshot(INetworkPlayer player)
    {
        yield return new WaitForSecondsRealtime(3f);
        SendSnapshot(player);
    }

    private void SendSnapshot(INetworkPlayer player)
    {
        if (!GameAccess.IsServer() || !MissionManager.IsRunning || owner == null ||
            player == null || !player.IsAuthenticated) return;
        NetworkManagerNuclearOption net = GameAccess.NetworkManagerOrNull;
        NetworkServer server = net != null ? net.Server : null;
        if (server == null || !server.Active || ReferenceEquals(player, server.LocalPlayer)) return;
        var factions = FactionRegistry.GetAllHQs();
        if (factions == null) return;
        int inspected = 0;
        foreach (FactionHQ hq in factions)
        {
            if (++inspected > MaximumFactions) break;
            string name = hq != null && hq.faction != null ? hq.faction.factionName : null;
            if (string.IsNullOrEmpty(name) || !owner.Morale.TryGet(hq.GetInstanceID(), out float morale)) continue;
            player.Send(new FactionMoraleChanged
            {
                Protocol = ProtocolVersion,
                FactionHash = Hash(name),
                Morale = morale,
            });
        }
    }

    internal bool TryGet(string factionName, out float morale)
    {
        morale = 0f;
        return !string.IsNullOrEmpty(factionName) &&
            remote.TryGetValue(Hash(factionName), out morale);
    }

    private void Update()
    {
        if (!GameAccess.IsServer() || !MissionManager.IsRunning ||
            Time.unscaledTime < nextBroadcast || owner == null) return;
        nextBroadcast = Time.unscaledTime + BroadcastInterval;
        var networkManager = GameAccess.NetworkManagerOrNull;
        NetworkServer server = networkManager != null ? networkManager.Server : null;
        if (server == null || !server.Active) return;
        var factions = FactionRegistry.GetAllHQs();
        if (factions == null) return;
        bool heartbeat = Time.unscaledTime >= nextHeartbeat;
        if (heartbeat) nextHeartbeat = Time.unscaledTime + HeartbeatInterval;
        int inspected = 0;
        foreach (FactionHQ hq in factions)
        {
            if (++inspected > MaximumFactions) break;
            string name = hq != null && hq.faction != null ? hq.faction.factionName : null;
            if (string.IsNullOrEmpty(name) ||
                !owner.Morale.TryGet(hq.GetInstanceID(), out float morale)) continue;
            int hash = Hash(name);
            if (!heartbeat && sent.TryGetValue(hash, out float last) &&
                Mathf.Abs(morale - last) < ChangeThreshold) continue;
            if (sent.Count >= MaximumFactions && !sent.ContainsKey(hash)) sent.Clear();
            sent[hash] = morale;
            server.SendToAll(new FactionMoraleChanged
            {
                Protocol = ProtocolVersion,
                FactionHash = hash,
                Morale = morale,
            }, authenticatedOnly: true, excludeLocalPlayer: true);
        }
    }

    internal void Receive(INetworkPlayer _, FactionMoraleChanged message)
    {
        if (GameAccess.IsServer() || !MissionManager.IsRunning ||
            !MissionProfile.AllowsModule("strategic") ||
            message.Protocol != ProtocolVersion || message.FactionHash == 0 ||
            !float.IsFinite(message.Morale) ||
            message.Morale < 0f || message.Morale > 100f) return;
        if (remote.Count >= MaximumFactions && !remote.ContainsKey(message.FactionHash)) return;
        remote[message.FactionHash] = message.Morale;
    }

    private static int Hash(string name)
    {
        int hash = unchecked((int)Deterministic.HashString(name));
        return hash == 0 ? 1 : hash;
    }
}
