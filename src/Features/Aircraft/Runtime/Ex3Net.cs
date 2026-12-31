using System.Collections.Generic;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Net;
using BoscaliSummer.Core.State;
using Mirage;
using Mirage.Serialization;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

[NetworkMessage]
internal struct Ex3StateMsg
{
    public byte Protocol;
    public uint UnitId;
    public byte Mode;
    public byte StateFlags; // bit 0 grounded, bit 1 overheated, bit 2 deflector
    public byte FuelByte;
    public byte HeatByte;
    public byte DashCharges;
    public sbyte PelvisDropCm;
    public byte DorsalByte;
    public byte HeelByte;
    public byte FxEvent;    // 0 none, 1 jump, 2 dash, 3 slam, 4 deflector
    public ushort FxSeq;
}

[NetworkMessage]
internal struct Ex3IntentMsg
{
    public byte Protocol;
    public uint UnitId;
    public float MoveForward;
    public float MoveRight;
    public float LookYawDeg;
    public float LookPitchDeg;
    public Vec3 AimDir;
    public ushort Flags;
    public uint Seq;
}

// Mirrors EX-3 player intents to the server and authoritative mode/thermal/FX snapshots to modded clients & late joiners.
// Leaves UnitControlNet.cs / UnitControlInputMsg completely untouched (ProtocolVersion = 1).
internal static class Ex3Net
{
    internal const byte ProtocolVersion = 1;
    private const float IntentIntervalS = 0.033f;

    private static readonly SenderThrottle Throttle = new SenderThrottle(64);
    private static readonly HashSet<INetworkPlayer> ModdedPeers = new HashSet<INetworkPlayer>();
    private static readonly List<INetworkPlayer> DeadPeers = new List<INetworkPlayer>(8);
    private static NetHub subscribedHub;
    private static float lastClientSendTime;

    internal static void Register(ModuleContext ctx)
    {
        if (subscribedHub != null) subscribedHub.ModdedPeerHello -= OnModdedPeerHello;
        subscribedHub = ctx.Net;
        if (subscribedHub != null) subscribedHub.ModdedPeerHello += OnModdedPeerHello;

        ctx.AddNetMessage<Ex3StateMsg>(WriteState, ReadState, onClient: OnStateClient);
        ctx.AddNetMessage<Ex3IntentMsg>(WriteIntent, ReadIntent, onServer: OnIntentServer);
        ctx.BindPeerDisconnect(OnPeerDisconnect);
        ctx.BindPeerAuth(OnClientAuthenticated, waitForSceneReady: true);
        ctx.OnTeardown(Teardown);
    }

    internal static void Reset()
    {
        Throttle.Clear();
        ModdedPeers.Clear();
        DeadPeers.Clear();
        lastClientSendTime = 0f;
    }

    private static void Teardown()
    {
        if (subscribedHub != null)
        {
            subscribedHub.ModdedPeerHello -= OnModdedPeerHello;
            subscribedHub = null;
        }
        Reset();
    }

    internal static void BroadcastState(in Ex3StateMsg msg)
    {
        if (!GameAccess.IsServer() || NetHub.Live == null) return;
        ModdedPeers.UnionWith(NetHub.Live.Modded);
        if (ModdedPeers.Count == 0) return;
        DeadPeers.Clear();
        foreach (INetworkPlayer peer in ModdedPeers)
        {
            if (peer == null || !peer.IsConnected)
            {
                DeadPeers.Add(peer);
                continue;
            }
            if (!peer.IsAuthenticated || peer.IsHost) continue;
            NetHub.Live.SendTo(peer, msg);
        }
        for (int i = 0; i < DeadPeers.Count; i++) ModdedPeers.Remove(DeadPeers[i]);
        DeadPeers.Clear();
    }

    internal static void SendIntent(uint unitId, in Ex3AbilityInput input, bool immediate)
    {
        if (GameAccess.IsServer() || NetHub.Live == null) return;
        float now = Time.unscaledTime;
        if (!immediate && now - lastClientSendTime < IntentIntervalS) return;
        lastClientSendTime = now;
        NetHub.Live.SendToServer(new Ex3IntentMsg
        {
            Protocol = ProtocolVersion,
            UnitId = unitId,
            MoveForward = Mathf.Clamp(input.MoveForward, -1f, 1f),
            MoveRight = Mathf.Clamp(input.MoveRight, -1f, 1f),
            LookYawDeg = input.LookYawDeg,
            LookPitchDeg = input.LookPitchDeg,
            AimDir = input.AimDir,
            Flags = (ushort)input.Flags,
            Seq = input.Seq,
        });
    }

    internal static void WriteState(NetworkWriter w, Ex3StateMsg m)
    {
        w.WriteByte(m.Protocol);
        w.WritePackedUInt32(m.UnitId);
        w.WriteByte(m.Mode);
        w.WriteByte(m.StateFlags);
        w.WriteByte(m.FuelByte);
        w.WriteByte(m.HeatByte);
        w.WriteByte(m.DashCharges);
        w.WriteByte(unchecked((byte)m.PelvisDropCm));
        w.WriteByte(m.DorsalByte);
        w.WriteByte(m.HeelByte);
        w.WriteByte(m.FxEvent);
        w.WriteUInt16(m.FxSeq);
    }

    internal static Ex3StateMsg ReadState(NetworkReader r)
    {
        byte proto = r.ReadByte();
        if (proto != ProtocolVersion) return new Ex3StateMsg { Protocol = proto };
        return new Ex3StateMsg
        {
            Protocol = proto,
            UnitId = r.ReadPackedUInt32(),
            Mode = r.ReadByte(),
            StateFlags = r.ReadByte(),
            FuelByte = r.ReadByte(),
            HeatByte = r.ReadByte(),
            DashCharges = r.ReadByte(),
            PelvisDropCm = unchecked((sbyte)r.ReadByte()),
            DorsalByte = r.ReadByte(),
            HeelByte = r.ReadByte(),
            FxEvent = r.ReadByte(),
            FxSeq = r.ReadUInt16(),
        };
    }

    internal static void WriteIntent(NetworkWriter w, Ex3IntentMsg m)
    {
        w.WriteByte(m.Protocol);
        w.WritePackedUInt32(m.UnitId);
        w.WriteSingle(m.MoveForward);
        w.WriteSingle(m.MoveRight);
        w.WriteSingle(m.LookYawDeg);
        w.WriteSingle(m.LookPitchDeg);
        w.WriteSingle(m.AimDir.X);
        w.WriteSingle(m.AimDir.Y);
        w.WriteSingle(m.AimDir.Z);
        w.WriteUInt16(m.Flags);
        w.WritePackedUInt32(m.Seq);
    }

    internal static Ex3IntentMsg ReadIntent(NetworkReader r)
    {
        byte proto = r.ReadByte();
        if (proto != ProtocolVersion) return new Ex3IntentMsg { Protocol = proto };
        uint unitId = r.ReadPackedUInt32();
        float mf = r.ReadSingle();
        float mr = r.ReadSingle();
        float yaw = r.ReadSingle();
        float pitch = r.ReadSingle();
        float ax = r.ReadSingle();
        float ay = r.ReadSingle();
        float az = r.ReadSingle();
        ushort flags = r.ReadUInt16();
        uint seq = r.ReadPackedUInt32();
        if (!float.IsFinite(mf) || !float.IsFinite(mr) || !float.IsFinite(yaw) || !float.IsFinite(pitch) ||
            !float.IsFinite(ax) || !float.IsFinite(ay) || !float.IsFinite(az))
            return new Ex3IntentMsg { Protocol = 0 };
        return new Ex3IntentMsg
        {
            Protocol = proto,
            UnitId = unitId,
            MoveForward = Mathf.Clamp(mf, -1f, 1f),
            MoveRight = Mathf.Clamp(mr, -1f, 1f),
            LookYawDeg = yaw,
            LookPitchDeg = pitch,
            AimDir = new Vec3(ax, ay, az),
            Flags = flags,
            Seq = seq,
        };
    }

    private static void OnModdedPeerHello(INetworkPlayer peer)
    {
        if (!GameAccess.IsServer() || peer == null || !peer.IsConnected) return;
        ModdedPeers.Add(peer);
        if (!peer.IsHost) Ex3Runtime.ReplayStatesTo(peer);
    }

    private static void OnStateClient(INetworkPlayer sender, Ex3StateMsg msg)
    {
        if (GameAccess.IsServer() || sender == null || !NetHub.IsCurrentServerPeer(sender) || msg.Protocol != ProtocolVersion)
            return;
        Ex3Runtime.ApplyRemoteState(in msg);
    }

    private static void OnIntentServer(INetworkPlayer sender, Ex3IntentMsg msg)
    {
        if (!GameAccess.IsServer() || msg.Protocol != ProtocolVersion || msg.UnitId == 0)
            return;
        if (!NetChannels.TryResolveSender(sender, out _)) return;
        ModdedPeers.Add(sender);

        ulong peerKey = NetChannels.PeerKey(sender);
        float now = Time.unscaledTime;
        Throttle.Prune(now);
        if (!Throttle.Allow(peerKey, now, 0.016f)) return;
        if (!Ex3Runtime.Instance.IsAuthorizedPeer(msg.UnitId, peerKey)) return;

        var input = new Ex3AbilityInput
        {
            MoveForward = msg.MoveForward,
            MoveRight = msg.MoveRight,
            LookYawDeg = msg.LookYawDeg,
            LookPitchDeg = msg.LookPitchDeg,
            AimDir = msg.AimDir,
            Flags = (Ex3ActionFlags)msg.Flags,
            Seq = msg.Seq,
        };
        Ex3Runtime.SubmitRemoteIntent(msg.UnitId, in input);
    }

    private static void OnPeerDisconnect(INetworkPlayer player)
    {
        if (player == null) return;
        ModdedPeers.Remove(player);
        Throttle.Remove(NetChannels.PeerKey(player));
    }

    private static void OnClientAuthenticated(INetworkPlayer player)
    {
        if (!GameAccess.IsServer() || player == null || NetHub.Live == null) return;
        if (NetHub.Live.Modded.Contains(player)) ModdedPeers.Add(player);
        if (ModdedPeers.Contains(player) && !player.IsHost) Ex3Runtime.ReplayStatesTo(player);
    }
}
