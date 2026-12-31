using Mirage;
using Mirage.Serialization;

namespace BoscaliSummer.Core.Net;

/// <summary>What <see cref="FieldRepair"/> sends to the clients after a unit was repaired.</summary>
[NetworkMessage]
internal struct FieldRepairMessage
{
    internal const byte ProtocolVersion = 2;

    public byte Protocol;
    public uint Unit;
    /// <summary>One entry per <c>Unit.damageables</c>, the order the game's damage messages use; NaN where a part is gone.</summary>
    public float[] HitPoints;
    /// <summary>A full repair: the owner also restores the tanks, fires, engines and pilot, which only their game simulates.</summary>
    public bool Systems;

    internal static void Write(NetworkWriter w, FieldRepairMessage v)
    {
        w.WriteByte(v.Protocol);
        w.WritePackedUInt32(v.Unit);
        w.WriteByte(v.Systems ? (byte)1 : (byte)0);
        int count = v.HitPoints == null ? 0 : System.Math.Min(v.HitPoints.Length, byte.MaxValue);
        w.WriteByte((byte)count); // the game indexes damageables with a byte too
        for (int i = 0; i < count; i++) w.WriteSingle(v.HitPoints[i]);
    }

    internal static FieldRepairMessage Read(NetworkReader r)
    {
        var v = new FieldRepairMessage { Protocol = r.ReadByte() };
        if (v.Protocol != ProtocolVersion) return v;
        v.Unit = r.ReadPackedUInt32();
        v.Systems = r.ReadByte() != 0;
        v.HitPoints = new float[r.ReadByte()];
        for (int i = 0; i < v.HitPoints.Length; i++) v.HitPoints[i] = r.ReadSingle();
        return v;
    }
}
