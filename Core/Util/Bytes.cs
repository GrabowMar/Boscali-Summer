using System;
using System.Text;

namespace BoscaliSummer.Core.Util
{
    internal static class Protocol
    {
        public const byte Version = 2;
        public const int MaxString = 64, MaxMessage = 1024;

        internal static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        internal static readonly UTF8Encoding Utf8Write = new UTF8Encoding(false, false);
    }

    internal sealed class ByteWriter
    {
        private readonly byte[] buffer;

        public ByteWriter(byte[] buffer) => this.buffer = buffer;

        public int Length { get; private set; }
        public bool Overflow { get; private set; }

        private bool Room(int n)
        {
            if (Overflow || Length + n > buffer.Length) Overflow = true;
            return !Overflow;
        }

        public void U8(byte v)
        {
            if (!Room(1)) return;
            buffer[Length++] = v;
        }

        public void U32(uint v)
        {
            if (!Room(4)) return;
            buffer[Length++] = (byte)v;
            buffer[Length++] = (byte)(v >> 8);
            buffer[Length++] = (byte)(v >> 16);
            buffer[Length++] = (byte)(v >> 24);
        }

        public void String(string s)
        {
            s = s ?? "";

            int bytes = 0, chars = 0;
            while (chars < s.Length)
            {
                char c = s[chars];
                bool pair = char.IsHighSurrogate(c) && chars + 1 < s.Length && char.IsLowSurrogate(s[chars + 1]);
                int width = pair ? 4 : c < 0x80 ? 1 : c < 0x800 ? 2 : 3;
                if (bytes + width > Protocol.MaxString) break;
                bytes += width;
                chars += pair ? 2 : 1;
            }
            if (!Room(1 + bytes)) return;
            buffer[Length++] = (byte)bytes;
            Length += Protocol.Utf8Write.GetBytes(s, 0, chars, buffer, Length);
        }
    }

    internal sealed class ByteReader
    {
        private readonly byte[] buffer;
        private readonly int end;
        private int at;

        public ByteReader(byte[] buffer, int offset, int count)
        {
            this.buffer = buffer;
            at = offset;
            end = offset + count;
        }

        public bool Failed { get; private set; }
        public int Remaining => Failed ? 0 : end - at;

        private bool Take(int n)
        {
            if (Failed || at + n > end) Failed = true;
            return !Failed;
        }

        public byte U8() => Take(1) ? buffer[at++] : (byte)0;

        public uint U32()
        {
            if (!Take(4)) return 0;
            uint v = (uint)(buffer[at] | (buffer[at + 1] << 8) | (buffer[at + 2] << 16) | (buffer[at + 3] << 24));
            at += 4;
            return v;
        }

        public string String()
        {
            int n = U8();
            if (Failed) return "";
            if (n > Protocol.MaxString || !Take(n))
            {
                Failed = true;
                return "";
            }
            try
            {
                string s = Protocol.Utf8.GetString(buffer, at, n);
                at += n;
                return s;
            }
            catch (ArgumentException)
            {
                Failed = true;
                return "";
            }
        }
    }
}
