using System.Collections;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Theater.Runtime.Events;

namespace BoscaliSummer.Features.Theater.Networking.Events;

[NetworkMessage]
internal struct ActiveEventChanged
{
    public byte Protocol;
    public sbyte CatalogIndex;
    public int TargetFactionHash;
    public float StartedAtMissionTime;
    public float EndsAtMissionTime;
    public float EffectStrength;
}

internal sealed class EventsNet
{
    internal const byte ProtocolVersion = 6;

    private readonly EventsManager manager;

    public EventsNet(EventsManager owner) => manager = owner;

    public void Broadcast(sbyte catalogIndex, int targetFactionHash, float start, float end,
        float effectStrength)
    {
        if (!GameAccess.IsServer()) return;
        var networkManager = GameAccess.NetworkManagerOrNull;
        NetworkServer server = networkManager != null ? networkManager.Server : null;
        if (server == null || !server.Active) return;
        server.SendToAll(new ActiveEventChanged
        {
            Protocol = ProtocolVersion,
            CatalogIndex = catalogIndex,
            TargetFactionHash = targetFactionHash,
            StartedAtMissionTime = start,
            EndsAtMissionTime = end,
            EffectStrength = effectStrength,
        }, authenticatedOnly: true, excludeLocalPlayer: true);
    }

    internal void OnServerAuthenticated(INetworkPlayer player)
    {
        if (!GameAccess.IsServer() || player == null || manager == null) return;
        SendSnapshot(player);
        manager.StartCoroutine(SendLateJoinSnapshot(player));
    }

    private IEnumerator SendLateJoinSnapshot(INetworkPlayer player)
    {
        yield return new WaitForSecondsRealtime(3f);
        SendSnapshot(player);
    }

    private void SendSnapshot(INetworkPlayer player)
    {
        if (!GameAccess.IsServer() || player == null || !player.IsAuthenticated || manager == null) return;
        NetworkManagerNuclearOption net = GameAccess.NetworkManagerOrNull;
        NetworkServer server = net != null ? net.Server : null;
        if (server == null || !server.Active || ReferenceEquals(player, server.LocalPlayer)) return;
        if (!manager.TryGetSnapshot(out sbyte index, out int target, out float start, out float end, out float strength))
            return;
        player.Send(new ActiveEventChanged
        {
            Protocol = ProtocolVersion,
            CatalogIndex = index,
            TargetFactionHash = target,
            StartedAtMissionTime = start,
            EndsAtMissionTime = end,
            EffectStrength = strength,
        });
    }

    internal void ReceiveChanged(INetworkPlayer _, ActiveEventChanged message)
    {
        if (GameAccess.IsServer() || message.Protocol != ProtocolVersion || manager == null ||
            !MissionProfile.AllowsModule("events")) return;
        if (message.CatalogIndex >= 0 && (!float.IsFinite(message.StartedAtMissionTime) ||
            !float.IsFinite(message.EndsAtMissionTime) || message.EndsAtMissionTime < message.StartedAtMissionTime))
            return;
        manager.ApplyRemote(message.CatalogIndex, message.TargetFactionHash,
            message.StartedAtMissionTime, message.EndsAtMissionTime, message.EffectStrength);
    }

    internal static void Write(NetworkWriter w, ActiveEventChanged v)
    {
        w.WriteByte(v.Protocol);
        w.WriteByte((byte)v.CatalogIndex);
        w.WritePackedInt32(v.TargetFactionHash);
        w.WriteSingle(v.StartedAtMissionTime);
        w.WriteSingle(v.EndsAtMissionTime);
        w.WriteSingle(v.EffectStrength);
    }

    internal static ActiveEventChanged Read(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        var message = new ActiveEventChanged { Protocol = protocol };
        if (protocol != ProtocolVersion) return message;
        message.CatalogIndex = unchecked((sbyte)r.ReadByte());
        message.TargetFactionHash = r.ReadPackedInt32();
        message.StartedAtMissionTime = r.ReadSingle();
        message.EndsAtMissionTime = r.ReadSingle();
        message.EffectStrength = r.ReadSingle();
        return message;
    }
}
