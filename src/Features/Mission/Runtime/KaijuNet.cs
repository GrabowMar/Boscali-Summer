using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

[NetworkMessage]
internal struct KaijuState
{
    public byte Protocol, Gen, Move, Stage, Combo, Heat, Held;
    public float X, Y, Z, Lift, Yaw, Speed, StageTime, AimX, AimY, AimZ;
    public bool HasAim;
    /// <summary>One bit per broken zone, for a player who joins mid-fight.</summary>
    public uint Broken;
    public uint Driver;
    public ulong Waits;
}

/// <summary>Cinder shells leave the back, or with a count of 0 a carcass leaves the jaws.</summary>
[NetworkMessage]
internal struct KaijuShells
{
    public byte Protocol, Gen, Count;
    public float X, Y, Z, VX, VY, VZ;
}

/// <summary>What the player who drives the kaiju wants, client to host.</summary>
[NetworkMessage]
internal struct KaijuCommand
{
    public byte Protocol, Gen, Move;
    public bool Drive, Gallop, Hold;
    public float Yaw, Throttle, AimX, AimY, AimZ;
}

/// <summary>Sends the kaiju's state and shells from host to clients, a late joiner included, and the driver's order to the host.</summary>
internal static class KaijuNet
{
    internal const byte ProtocolVersion = 4;
    public const byte Gone = 255;
    private const float MinDriveIntervalS = 0.025f, MinMoveIntervalS = 0.04f;
    private static readonly SenderThrottle DriveThrottle = new SenderThrottle(64);
    private static readonly SenderThrottle MoveThrottle = new SenderThrottle(64);

    internal static void OnPeerDisconnected(INetworkPlayer peer)
    {
        if (peer == null) return;
        ulong peerKey = NetChannels.PeerKey(peer);
        DriveThrottle.Remove(peerKey);
        MoveThrottle.Remove(peerKey);
        if (peer.TryGetPlayer<Player>(out Player player) && player != null)
        {
            ulong id = PlayerIdentity.Of(player);
            if (id != PlayerIdentity.None)
            {
                DriveThrottle.Remove(id);
                MoveThrottle.Remove(id);
            }
        }
    }

    internal static void ClearThrottles()
    {
        DriveThrottle.Clear();
        MoveThrottle.Clear();
    }

    private static bool AllowCommand(ulong senderKey, float now, bool drive, byte move)
    {
        if (!drive) return true; // never drop a release packet
        SenderThrottle table = move != 0 ? MoveThrottle : DriveThrottle;
        float minInterval = move != 0 ? MinMoveIntervalS : MinDriveIntervalS;
        table.Prune(now);
        return table.Allow(senderKey, now, minInterval);
    }

    internal static void WriteState(NetworkWriter w, KaijuState v)
    {
        w.WriteByte(v.Protocol);
        w.WriteByte(v.Gen);
        w.WriteByte(v.Move);
        w.WriteByte(v.Stage);
        w.WriteByte(v.Combo);
        w.WriteByte(v.Heat);
        w.WriteByte(v.Held);
        w.WriteSingle(v.X); w.WriteSingle(v.Y); w.WriteSingle(v.Z);
        w.WriteSingle(v.Lift); w.WriteSingle(v.Yaw); w.WriteSingle(v.Speed); w.WriteSingle(v.StageTime);
        w.WriteSingle(v.AimX); w.WriteSingle(v.AimY); w.WriteSingle(v.AimZ);
        w.WriteBoolean(v.HasAim);
        w.WritePackedUInt32(v.Broken);
        w.WritePackedUInt32(v.Driver);
        w.WriteUInt64(v.Waits);
    }

    internal static KaijuState ReadState(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new KaijuState { Protocol = protocol };
        return new KaijuState
        {
            Protocol = protocol, Gen = r.ReadByte(), Move = r.ReadByte(), Stage = r.ReadByte(), Combo = r.ReadByte(),
            Heat = r.ReadByte(), Held = r.ReadByte(),
            X = r.ReadSingle(), Y = r.ReadSingle(), Z = r.ReadSingle(),
            Lift = r.ReadSingle(), Yaw = r.ReadSingle(), Speed = r.ReadSingle(), StageTime = r.ReadSingle(),
            AimX = r.ReadSingle(), AimY = r.ReadSingle(), AimZ = r.ReadSingle(), HasAim = r.ReadBoolean(),
            Broken = r.ReadPackedUInt32(), Driver = r.ReadPackedUInt32(), Waits = r.ReadUInt64(),
        };
    }

    internal static void WriteShells(NetworkWriter w, KaijuShells v)
    {
        w.WriteByte(v.Protocol);
        w.WriteByte(v.Gen);
        w.WriteByte(v.Count);
        w.WriteSingle(v.X); w.WriteSingle(v.Y); w.WriteSingle(v.Z);
        w.WriteSingle(v.VX); w.WriteSingle(v.VY); w.WriteSingle(v.VZ);
    }

    internal static KaijuShells ReadShells(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new KaijuShells { Protocol = protocol };
        return new KaijuShells
        {
            Protocol = protocol, Gen = r.ReadByte(), Count = r.ReadByte(),
            X = r.ReadSingle(), Y = r.ReadSingle(), Z = r.ReadSingle(),
            VX = r.ReadSingle(), VY = r.ReadSingle(), VZ = r.ReadSingle(),
        };
    }

    internal static void WriteCommand(NetworkWriter w, KaijuCommand v)
    {
        w.WriteByte(v.Protocol);
        w.WriteByte(v.Gen);
        w.WriteByte(v.Move);
        w.WriteByte((byte)((v.Drive ? 1 : 0) | (v.Gallop ? 2 : 0) | (v.Hold ? 4 : 0)));
        w.WriteSingle(v.Yaw); w.WriteSingle(v.Throttle);
        w.WriteSingle(v.AimX); w.WriteSingle(v.AimY); w.WriteSingle(v.AimZ);
    }

    internal static KaijuCommand ReadCommand(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new KaijuCommand { Protocol = protocol };
        var v = new KaijuCommand { Protocol = protocol, Gen = r.ReadByte(), Move = r.ReadByte() };
        byte flags = r.ReadByte();
        v.Drive = (flags & 1) != 0;
        v.Gallop = (flags & 2) != 0;
        v.Hold = (flags & 4) != 0;
        v.Yaw = r.ReadSingle(); v.Throttle = r.ReadSingle();
        v.AimX = r.ReadSingle(); v.AimY = r.ReadSingle(); v.AimZ = r.ReadSingle();
        return v;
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

    internal static void SendShells(byte gen, Vector3 at, Vector3 velocity, int count)
    {
        if (NetHub.Live == null || !GhostSide.RemoteClients()) return;
        NetHub.Live.Broadcast(new KaijuShells
        {
            Protocol = ProtocolVersion, Gen = gen, Count = (byte)Mathf.Clamp(count, 0, byte.MaxValue),
            X = at.x, Y = at.y, Z = at.z, VX = velocity.x, VY = velocity.y, VZ = velocity.z,
        }, excludeLocalPlayer: true);
    }

    internal static void SendCommand(KaijuCommand command)
    {
        if (NetHub.Live == null) return;
        command.Protocol = ProtocolVersion;
        NetHub.Live.SendToServer(command);
    }

    private static bool FromServer(INetworkPlayer sender) =>
        !GameAccess.IsServer() && sender != null && NetHub.IsCurrentServerPeer(sender);

    private static bool Sane(float a, float b, float c) => float.IsFinite(a) && float.IsFinite(b) && float.IsFinite(c);

    private static bool KaijuAllowed => MissionProfile.AllowsModule("kaiju") && MissionProfile.AllowsModule("spooktober");

    internal static void OnState(INetworkPlayer sender, KaijuState s)
    {
        if (s.Protocol != ProtocolVersion || !FromServer(sender) || KaijuDirector.Instance == null) return;
        if (s.Move != Gone && (!KaijuAllowed || s.Move > (byte)KaijuMove.Death || s.Stage > (byte)KaijuStage.Recover || s.Combo > 2 ||
            !Sane(s.X, s.Y, s.Z) || !Sane(s.Lift, s.Yaw, s.Speed) || !Sane(s.AimX, s.AimY, s.AimZ) ||
            !float.IsFinite(s.StageTime) || s.StageTime < 0f)) return;
        KaijuDirector.Instance.Receive(s);
    }

    internal static void OnShells(INetworkPlayer sender, KaijuShells s)
    {
        if (s.Protocol != ProtocolVersion || !FromServer(sender) || !KaijuAllowed || KaijuDirector.Instance == null ||
            s.Count > 2 * KaijuBeast.ShellsPerChimney || !Sane(s.X, s.Y, s.Z) || !Sane(s.VX, s.VY, s.VZ)) return;
        KaijuBody body = KaijuDirector.Instance.Body;
        if (body != null && body.Gen == s.Gen) body.Fx.Launch(new Vector3(s.X, s.Y, s.Z), new Vector3(s.VX, s.VY, s.VZ), s.Count, 0f);
    }

    internal static void OnCommand(INetworkPlayer sender, KaijuCommand c)
    {
        if (c.Protocol != ProtocolVersion || !GameAccess.IsServer() || KaijuDirector.Instance == null ||
            sender == null || !sender.IsAuthenticated || !sender.IsConnected || c.Move > (byte)KaijuMove.Burrow ||
            !Sane(c.AimX, c.AimY, c.AimZ) || !float.IsFinite(c.Yaw) || !float.IsFinite(c.Throttle)) return;
        if (c.Drive && (!KaijuAllowed || !KaijuDirector.Instance.IsActive)) return;
        if (!sender.TryGetPlayer(out Player player) || player == null) return;
        if (!AllowCommand(NetChannels.SenderKey(sender, player), Time.unscaledTime, c.Drive, c.Move)) return;
        KaijuDirector.Instance.Command(player, c);
    }
}
