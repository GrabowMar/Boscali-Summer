using System;
using System.Collections.Generic;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

[NetworkMessage]
internal struct KaijuState
{
    public byte Protocol, Gen, Action, WalkPlayback;
    public float X, Y, Z, Yaw, Elapsed, AimX, AimY, AimZ;
    public bool HasAim;
    /// <summary>One bit per weak spot already destroyed, for a player who joins mid-fight.</summary>
    public uint Destroyed;
}

[NetworkMessage]
internal struct KaijuSpikes
{
    public byte Protocol;
    public uint[] Ids;
}

/// <summary>
/// Sends the kaiju's pose, attack and destroyed weak spots from host to clients, a late joiner included, and tells them
/// which missiles to restyle as spikes.
/// </summary>
internal static class KaijuNet
{
    internal const byte ProtocolVersion = 3;
    public const byte Gone = 255;

    private static readonly HashSet<uint> PendingSpikes = new HashSet<uint>();
    private static readonly List<uint> ResolvedSpikes = new List<uint>(16);
    private static float pendingUntil;

    internal static void WriteState(NetworkWriter w, KaijuState v)
    {
        w.WriteByte(v.Protocol);
        w.WriteByte(v.Gen);
        w.WriteByte(v.Action);
        w.WriteByte(v.WalkPlayback);
        w.WriteSingle(v.X); w.WriteSingle(v.Y); w.WriteSingle(v.Z);
        w.WriteSingle(v.Yaw); w.WriteSingle(v.Elapsed);
        w.WriteSingle(v.AimX); w.WriteSingle(v.AimY); w.WriteSingle(v.AimZ);
        w.WriteBoolean(v.HasAim);
        w.WritePackedUInt32(v.Destroyed);
    }

    internal static KaijuState ReadState(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new KaijuState { Protocol = protocol };
        return new KaijuState
        {
            Protocol = protocol, Gen = r.ReadByte(), Action = r.ReadByte(), WalkPlayback = r.ReadByte(),
            X = r.ReadSingle(), Y = r.ReadSingle(), Z = r.ReadSingle(), Yaw = r.ReadSingle(), Elapsed = r.ReadSingle(),
            AimX = r.ReadSingle(), AimY = r.ReadSingle(), AimZ = r.ReadSingle(), HasAim = r.ReadBoolean(),
            Destroyed = r.ReadPackedUInt32(),
        };
    }

    internal static void WriteSpikes(NetworkWriter w, KaijuSpikes v)
    {
        w.WriteByte(v.Protocol);
        int count = v.Ids != null ? System.Math.Min(v.Ids.Length, 64) : 0;
        w.WriteByte((byte)count);
        for (int i = 0; i < count; i++) w.WritePackedUInt32(v.Ids[i]);
    }

    internal static KaijuSpikes ReadSpikes(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new KaijuSpikes { Protocol = protocol };
        int raw = r.ReadByte();
        if (raw > 64) return new KaijuSpikes { Protocol = 0 };
        var ids = new uint[raw];
        for (int i = 0; i < ids.Length; i++) ids[i] = r.ReadPackedUInt32();
        return new KaijuSpikes { Protocol = protocol, Ids = ids };
    }

    internal static void Send(KaijuState state)
    {
        if (NetHub.Live == null) return;
        state.Protocol = ProtocolVersion;
        NetHub.Live.Broadcast(state, excludeLocalPlayer: true);
    }

    internal static void SendTo(INetworkPlayer peer, KaijuState state)
    {
        if (NetHub.Live == null || peer == null || !peer.IsAuthenticated || !peer.IsConnected) return;
        state.Protocol = ProtocolVersion;
        NetHub.Live.SendTo(peer, state);
    }

    internal static void SendSpikes(List<uint> ids)
    {
        if (NetHub.Live == null || ids == null || ids.Count == 0) return;
        var arr = new uint[ids.Count];
        ids.CopyTo(arr);
        NetHub.Live.Broadcast(new KaijuSpikes { Protocol = ProtocolVersion, Ids = arr }, excludeLocalPlayer: true);
    }

    internal static void FlushPendingSpikes()
    {
        if (PendingSpikes.Count == 0) return;
        if (Time.time > pendingUntil)
        {
            PendingSpikes.Clear();
            return;
        }
        ResolvedSpikes.Clear();
        foreach (uint id in PendingSpikes)
        {
            if (UnitRegistry.TryGetUnit(new PersistentID { Id = id }, out Unit unit) && unit is Missile missile)
            {
                KaijuBody.Restyle(missile);
                ResolvedSpikes.Add(id);
            }
        }
        for (int i = 0; i < ResolvedSpikes.Count; i++) PendingSpikes.Remove(ResolvedSpikes[i]);
        ResolvedSpikes.Clear();
    }

    internal static void ClearPendingSpikes() => PendingSpikes.Clear();

    private static bool IsAuthorizedServerMessage(INetworkPlayer sender)
    {
        if (GameAccess.IsServer() || sender == null || !sender.IsAuthenticated || !sender.IsConnected) return false;
        NetworkManagerNuclearOption network = GameAccess.NetworkManagerOrNull;
        NetworkClient client = network != null ? network.Client : null;
        return client != null && client.Active && client.IsConnected && ReferenceEquals(sender, client.Player);
    }

    internal static void OnState(INetworkPlayer sender, KaijuState state)
    {
        if (state.Protocol != ProtocolVersion || !IsAuthorizedServerMessage(sender) || KaijuDirector.Instance == null)
            return;
        if (state.Action != Gone && (state.Action > (byte)KaijuAction.Death ||
            !float.IsFinite(state.X) || !float.IsFinite(state.Y) || !float.IsFinite(state.Z) ||
            !float.IsFinite(state.Yaw) || !float.IsFinite(state.Elapsed) || state.Elapsed < 0f ||
            !float.IsFinite(state.AimX) || !float.IsFinite(state.AimY) || !float.IsFinite(state.AimZ)))
            return;
        KaijuDirector.Instance.Receive(state);
    }

    internal static void OnSpikes(INetworkPlayer sender, KaijuSpikes spikes)
    {
        if (spikes.Protocol != ProtocolVersion || spikes.Ids == null || !IsAuthorizedServerMessage(sender)) return;
        for (int i = 0; i < spikes.Ids.Length; i++)
        {
            uint id = spikes.Ids[i];
            if (UnitRegistry.TryGetUnit(new PersistentID { Id = id }, out Unit unit) && unit is Missile missile)
                KaijuBody.Restyle(missile);
            else
            {
                PendingSpikes.Add(id);
                pendingUntil = Time.time + 3f;
            }
        }
    }
}
