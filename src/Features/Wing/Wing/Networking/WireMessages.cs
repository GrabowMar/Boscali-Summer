using System;
using BoscaliSummer.Core.Util;

namespace BoscaliSummer.Features.Wing.Networking
{
    internal enum MessageKind : byte { None, Hello, HelloReply, Command, Ack, Snapshot, Event }

    internal static class WireCodec
    {
        public static void Header(ByteWriter w, MessageKind kind)
        {
            w.U8((byte)kind);
            w.U8(Protocol.Version);
        }

        public static ByteReader Open(byte[] b, int offset, int count, out MessageKind kind)
        {
            var r = new ByteReader(b, offset, count);
            byte k = r.U8();
            byte version = r.U8();
            kind = !r.Failed && version == Protocol.Version && k >= (byte)MessageKind.Hello && k <= (byte)MessageKind.Event
                ? (MessageKind)k : MessageKind.None;
            return r;
        }

        internal static bool Done(ByteReader r) => !r.Failed && r.Remaining == 0;
    }

    internal struct WcHello
    {
        public string ModVersion;
        public byte PerPlayer, Total;

        public void Encode(ByteWriter w)
        {
            WireCodec.Header(w, MessageKind.Hello);
            w.String(ModVersion);
            w.U8(PerPlayer);
            w.U8(Total);
        }

        public static bool TryDecode(ByteReader r, out WcHello m)
        {
            m = new WcHello { ModVersion = r.String(), PerPlayer = r.U8(), Total = r.U8() };
            return WireCodec.Done(r);
        }
    }

    internal struct WcHelloReply
    {
        public string ModVersion;

        public void Encode(ByteWriter w)
        {
            WireCodec.Header(w, MessageKind.HelloReply);
            w.String(ModVersion);
        }

        public static bool TryDecode(ByteReader r, out WcHelloReply m)
        {
            m = new WcHelloReply { ModVersion = r.String() };
            return WireCodec.Done(r);
        }
    }

    internal struct SnapshotMember
    {
        public uint Id;
        public byte Slot, Behaviour, Duty, Fuel, Ammo, Flags, Element;

        public byte Err10, Phase;
        public sbyte Closure;
    }

    internal struct WcSnapshot
    {
        public const int MaxMembers = 8;

        public uint Tick, Owner;
        public SnapshotMember[] Members;

        public void Encode(ByteWriter w)
        {
            WireCodec.Header(w, MessageKind.Snapshot);
            w.U32(Tick);
            w.U32(Owner);
            int n = Math.Min(Members?.Length ?? 0, MaxMembers);
            w.U8((byte)n);
            for (int i = 0; i < n; i++)
            {
                SnapshotMember s = Members[i];
                w.U32(s.Id);
                w.U8(s.Slot);
                w.U8(s.Behaviour);
                w.U8(s.Duty);
                w.U8(s.Fuel);
                w.U8(s.Ammo);
                w.U8(s.Flags);
                w.U8(s.Element);
                w.U8(s.Err10);
                w.U8((byte)s.Closure);
                w.U8(s.Phase);
            }
        }

        public static bool TryDecode(ByteReader r, out WcSnapshot m)
        {
            m = default;
            m.Tick = r.U32();
            m.Owner = r.U32();
            int n = r.U8();
            if (r.Failed || n > MaxMembers) return false;
            m.Members = new SnapshotMember[n];
            for (int i = 0; i < n; i++)
                m.Members[i] = new SnapshotMember
                {
                    Id = r.U32(), Slot = r.U8(), Behaviour = r.U8(), Duty = r.U8(), Fuel = r.U8(), Ammo = r.U8(), Flags = r.U8(),
                    Element = r.U8(), Err10 = r.U8(), Closure = (sbyte)r.U8(), Phase = r.U8(),
                };
            return WireCodec.Done(r);
        }
    }
}
