using Mirage;
using Mirage.Serialization;
using BoscaliSummer.Core.Net;

namespace BoscaliSummer.Features.Wing.Runtime;

/// <summary>Which enemy aircraft fly the aces: the hunt marker, scope gauge and tail art need them on a joined player's machine.</summary>
[NetworkMessage]
internal struct AceMarksMessage
{
    public byte Protocol;
    /// <summary>The ace hunting the receiver, when one is.</summary>
    public string Callsign;
    public AceMark[] Marks;
}

internal struct AceMark
{
    public string Identity;
    public uint Aircraft;
    public bool HuntsYou;
}

/// <summary>
/// Wire format that tells a joined player's machine which enemy aircraft fly the aces and which one hunts them; writes and
/// reads the clipped, capped list of marks.
/// </summary>
internal static class AceMarkNet
{
    internal const byte ProtocolVersion = 1;
    internal const int MaxMarks = 32;

    internal static void Write(NetworkWriter w, AceMarksMessage m)
    {
        w.WriteByte(m.Protocol);
        w.WriteString(NetText.Clip(m.Callsign, 48));
        int count = m.Marks != null ? System.Math.Min(m.Marks.Length, MaxMarks) : 0;
        w.WriteByte((byte)count);
        for (int i = 0; i < count; i++)
        {
            w.WriteString(NetText.Clip(m.Marks[i].Identity, 96));
            w.WritePackedUInt32(m.Marks[i].Aircraft);
            w.WriteByte(m.Marks[i].HuntsYou ? (byte)1 : (byte)0);
        }
    }

    internal static AceMarksMessage Read(NetworkReader r)
    {
        var m = new AceMarksMessage { Protocol = r.ReadByte(), Marks = System.Array.Empty<AceMark>() };
        if (m.Protocol != ProtocolVersion) return m;
        m.Callsign = NetText.Clip(r.ReadString(), 48);
        int count = System.Math.Min((int)r.ReadByte(), MaxMarks);
        m.Marks = new AceMark[count];
        for (int i = 0; i < count; i++)
            m.Marks[i] = new AceMark
            {
                Identity = NetText.Clip(r.ReadString(), 96),
                Aircraft = r.ReadPackedUInt32(),
                HuntsYou = r.ReadByte() != 0,
            };
        return m;
    }
}
