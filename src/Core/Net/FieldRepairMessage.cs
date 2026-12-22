using Mirage;
using Mirage.Serialization;

namespace BoscaliSummer.Core.Net;

/// <summary>What <see cref="FieldRepair"/> sends to the clients after a unit was repaired.</summary>
[NetworkMessage]
internal struct FieldRepairMessage
{
    internal const byte ProtocolVersion = 1;

    public byte Protocol;
    public uint Unit;
    /// <summary>One entry per <c>Unit.damageables</c>, the order the game's damage messages use; NaN where a part is gone.</summary>
    public float[] HitPoints;

    internal static void Write(NetworkWriter w, FieldRepairMessage v)
    {
        w.WriteByte(v.Protocol);
        w.WritePackedUInt32(v.Unit);
        w.WriteByte((byte)v.HitPoints.Length); // the game indexes damageables with a byte too
        foreach (float hitPoints in v.HitPoints) w.WriteSingle(hitPoints);
    }

    internal static FieldRepairMessage Read(NetworkReader r)
    {
        var v = new FieldRepairMessage { Protocol = r.ReadByte() };
        if (v.Protocol != ProtocolVersion) return v;
        v.Unit = r.ReadPackedUInt32();
        v.HitPoints = new float[r.ReadByte()];
        for (int i = 0; i < v.HitPoints.Length; i++) v.HitPoints[i] = r.ReadSingle();
        return v;
    }
}
