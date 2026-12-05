using System;
using Mirage;
using Mirage.Serialization;

namespace BoscaliSummer.Features.Mission.Runtime;

[NetworkMessage]
internal struct KaijuState
{
    public byte Protocol, Gen, Action;
    public float X, Y, Z, Yaw, Elapsed, AimX, AimY, AimZ;
    public bool HasAim;
}

[NetworkMessage]
internal struct KaijuSpikes
{
    public byte Protocol;
    public uint[] Ids;
}

internal static class KaijuNet
{
    internal const byte ProtocolVersion = 1;
    public const byte Gone = 255;

    internal static void WriteState(NetworkWriter w, KaijuState v)
    {
        w.WriteByte(v.Protocol);
        w.WriteByte(v.Gen);
        w.WriteByte(v.Action);
        w.WriteSingle(v.X); w.WriteSingle(v.Y); w.WriteSingle(v.Z);
        w.WriteSingle(v.Yaw); w.WriteSingle(v.Elapsed);
        w.WriteSingle(v.AimX); w.WriteSingle(v.AimY); w.WriteSingle(v.AimZ);
        w.WriteBoolean(v.HasAim);
    }

    internal static KaijuState ReadState(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new KaijuState { Protocol = protocol };
        return new KaijuState
        {
            Protocol = protocol, Gen = r.ReadByte(), Action = r.ReadByte(),
            X = r.ReadSingle(), Y = r.ReadSingle(), Z = r.ReadSingle(), Yaw = r.ReadSingle(), Elapsed = r.ReadSingle(),
            AimX = r.ReadSingle(), AimY = r.ReadSingle(), AimZ = r.ReadSingle(), HasAim = r.ReadBoolean(),
        };
    }

    internal static void WriteSpikes(NetworkWriter w, KaijuSpikes v)
    {
        w.WriteByte(v.Protocol);
        int count = v.Ids != null ? Math.Min(v.Ids.Length, 64) : 0;
        w.WriteByte((byte)count);
        for (int i = 0; i < count; i++) w.WritePackedUInt32(v.Ids[i]);
    }

    internal static KaijuSpikes ReadSpikes(NetworkReader r)
    {
        byte protocol = r.ReadByte();
        if (protocol != ProtocolVersion) return new KaijuSpikes { Protocol = protocol };
        var ids = new uint[r.ReadByte()];
        for (int i = 0; i < ids.Length; i++) ids[i] = r.ReadPackedUInt32();
        return new KaijuSpikes { Protocol = protocol, Ids = ids };
    }

    internal static void Send(KaijuState state)
    {
        if (NetHub.Live == null) return;
        state.Protocol = ProtocolVersion;
        NetHub.Live.Broadcast(state, excludeLocalPlayer: true);
    }

    internal static void SendSpikes(uint[] ids)
    {
        if (NetHub.Live == null || ids == null || ids.Length == 0) return;
        NetHub.Live.Broadcast(new KaijuSpikes { Protocol = ProtocolVersion, Ids = ids }, excludeLocalPlayer: true);
    }

    internal static void OnState(INetworkPlayer sender, KaijuState state)
    {
        if (state.Protocol == ProtocolVersion && !GameAccess.IsServer() && KaijuDirector.Instance != null)
            KaijuDirector.Instance.Receive(state);
    }

    internal static void OnSpikes(INetworkPlayer sender, KaijuSpikes spikes)
    {
        if (spikes.Protocol != ProtocolVersion || GameAccess.IsServer() || spikes.Ids == null) return;
        foreach (uint id in spikes.Ids)
            if (UnitRegistry.TryGetUnit(new PersistentID { Id = id }, out Unit unit) && unit is Missile missile)
                KaijuBody.Restyle(missile);
    }
}
