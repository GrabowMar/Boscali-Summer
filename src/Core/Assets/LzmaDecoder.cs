using System;
using System.Buffers;
using System.IO;
using System.Threading;

namespace BoscaliSummer.Core.Assets;

/// <summary>
/// Clean-room pure-C# streaming LZMA1 decoder implementing the public-domain LZMA1 specification.
/// Reads a 5-byte header [props, u32 LE dictSize] followed by a raw LZMA1 bitstream.
/// </summary>
internal static class LzmaDecoder
{
    internal const int PropertiesSize = 5;
    internal const int MaxPooledBufferBytes = 16 * 1024 * 1024;
    private const int SharedPoolMaxBytes = 1024 * 1024;
    private const uint MinDictSize = 4096;
    private const uint MaxDictSize = 64u * 1024 * 1024;
    private const int IoBufferBytes = 64 * 1024;

    // ArrayPool<byte>.Shared silently drops arrays > 1 MiB; keep a bounded 2-slot lock-free cache for
    // 1..16 MiB LZMA1 windows and T16+Deflate scratch buffers, trimmable on Main Menu return.
    private static byte[] largeSlot0;
    private static byte[] largeSlot1;

    internal static long PooledLargeBytes =>
        (Volatile.Read(ref largeSlot0)?.Length ?? 0L) + (Volatile.Read(ref largeSlot1)?.Length ?? 0L);

    internal static byte[] RentBuffer(int minLength)
    {
        if (minLength <= 0) return Array.Empty<byte>();
        if (minLength <= SharedPoolMaxBytes) return ArrayPool<byte>.Shared.Rent(minLength);
        if (minLength > MaxPooledBufferBytes) return new byte[minLength];

        byte[] hit = TryTakeSlot(ref largeSlot0, minLength) ?? TryTakeSlot(ref largeSlot1, minLength);
        return hit ?? new byte[minLength];
    }

    internal static void ReturnBuffer(byte[] buffer)
    {
        if (buffer == null || buffer.Length == 0) return;
        if (buffer.Length <= SharedPoolMaxBytes)
        {
            ArrayPool<byte>.Shared.Return(buffer);
            return;
        }
        if (buffer.Length > MaxPooledBufferBytes) return;
        if (ReferenceEquals(Volatile.Read(ref largeSlot0), buffer) ||
            ReferenceEquals(Volatile.Read(ref largeSlot1), buffer))
            return;

        if (Interlocked.CompareExchange(ref largeSlot0, buffer, null) == null) return;
        if (Interlocked.CompareExchange(ref largeSlot1, buffer, null) == null) return;

        // If both slots hold smaller buffers, keep the larger one so mixed 4..16 MiB callers stop reallocating.
        if (TryReplaceSmaller(ref largeSlot0, buffer)) return;
        TryReplaceSmaller(ref largeSlot1, buffer);
    }

    internal static void TrimPool()
    {
        Interlocked.Exchange(ref largeSlot0, null);
        Interlocked.Exchange(ref largeSlot1, null);
    }

    private static byte[] TryTakeSlot(ref byte[] slot, int minLength)
    {
        byte[] candidate = Interlocked.Exchange(ref slot, null);
        if (candidate == null) return null;
        if (candidate.Length >= minLength) return candidate;
        Interlocked.CompareExchange(ref slot, candidate, null);
        return null;
    }

    private static bool TryReplaceSmaller(ref byte[] slot, byte[] buffer)
    {
        byte[] existing = Volatile.Read(ref slot);
        return existing != null && existing.Length < buffer.Length &&
               ReferenceEquals(Interlocked.CompareExchange(ref slot, buffer, existing), existing);
    }

    private const uint KTopMask = 0x01000000u;
    private const int KNumBitModelTotalBits = 11;
    private const uint KBitModelTotal = 1u << KNumBitModelTotalBits;
    private const int KNumMoveBits = 5;
    private const ushort KProbInit = (ushort)(KBitModelTotal >> 1);

    private const int KNumStates = 12;
    private const int KNumPosStatesMax = 16;
    private const int KNumPosSlotBits = 6;
    private const int KNumLenToPosStates = 4;
    private const int KStartPosModelIndex = 4;
    private const int KEndPosModelIndex = 14;
    private const int KNumFullDistances = 1 << (KEndPosModelIndex >> 1);
    private const int KNumAlignBits = 4;
    private const int KAlignTableSize = 1 << KNumAlignBits;
    private const int KMatchMinLen = 2;
    private const int KNumLowLenBits = 3;
    private const int KNumMidLenBits = 3;
    private const int KNumHighLenBits = 8;

    internal static void Decode(Stream input, Stream output, long outputLength)
    {
        if (input == null) throw new ArgumentNullException(nameof(input));
        if (output == null) throw new ArgumentNullException(nameof(output));
        if (outputLength < 0) throw new ArgumentOutOfRangeException(nameof(outputLength));

        Span<byte> header = stackalloc byte[PropertiesSize];
        if (!ReadExact(input, header))
            throw new InvalidDataException("Truncated LZMA1 properties header.");

        int props = header[0];
        if (props >= 225)
            throw new InvalidDataException("Invalid LZMA1 properties byte.");

        int lc = props % 9;
        int rem = props / 9;
        int lp = rem % 5;
        int pb = rem / 5;

        uint dictSizeRaw = BitConverter.ToUInt32(header.Slice(1, 4));
        if (dictSizeRaw < MinDictSize || dictSizeRaw > MaxDictSize)
            throw new InvalidDataException("LZMA1 dictionary size out of allowed bounds.");

        byte[] inBuf = ArrayPool<byte>.Shared.Rent(IoBufferBytes);
        byte[] window = null;
        try
        {
            window = RentBuffer((int)dictSizeRaw);
            var state = new DecoderState(input, output, lc, lp, pb, (int)dictSizeRaw, outputLength, inBuf, window);
            state.Run();
        }
        finally
        {
            ReturnBuffer(window);
            ArrayPool<byte>.Shared.Return(inBuf);
        }
    }

    internal static byte[] DecodeToBytes(ReadOnlySpan<byte> compressed, int outputLength)
    {
        if (outputLength < 0) throw new ArgumentOutOfRangeException(nameof(outputLength));
        using var inStream = new MemoryStream(compressed.ToArray(), writable: false);
        using var outStream = new MemoryStream(outputLength);
        Decode(inStream, outStream, outputLength);
        return outStream.Length == outputLength ? outStream.ToArray() : throw new InvalidDataException("LZMA1 decoded length mismatch.");
    }

    private static bool ReadExact(Stream s, Span<byte> dest)
    {
        int read = 0;
        while (read < dest.Length)
        {
            int n = s.Read(dest.Slice(read));
            if (n <= 0) return false;
            read += n;
        }
        return true;
    }

    private static void InitProbs(ushort[] arr)
    {
        for (int i = 0; i < arr.Length; i++) arr[i] = KProbInit;
    }

    private sealed class DecoderState
    {
        private readonly Stream input;
        private readonly Stream output;
        private readonly byte[] inBuf;
        private int inPos;
        private int inEnd;

        private readonly byte[] window;
        private readonly int windowSize;
        private int winPos;
        private int winStreamPos;
        private long outPos;
        private readonly long outLimit;

        private uint range = 0xFFFFFFFFu;
        private uint code;

        private readonly int lc;
        private readonly int litPosMask;
        private readonly int posStateMask;

        private readonly ushort[] isMatch = new ushort[KNumStates << 4];
        private readonly ushort[] isRep = new ushort[KNumStates];
        private readonly ushort[] isRepG0 = new ushort[KNumStates];
        private readonly ushort[] isRepG1 = new ushort[KNumStates];
        private readonly ushort[] isRepG2 = new ushort[KNumStates];
        private readonly ushort[] isRep0Long = new ushort[KNumStates << 4];
        private readonly ushort[] posSlot = new ushort[KNumLenToPosStates << KNumPosSlotBits];
        private readonly ushort[] posDecoders = new ushort[KNumFullDistances - KEndPosModelIndex];
        private readonly ushort[] posAlign = new ushort[KAlignTableSize];
        private readonly ushort[] litProbs;
        private readonly LenModel lenDec = new LenModel();
        private readonly LenModel repLenDec = new LenModel();

        public DecoderState(Stream input, Stream output, int lc, int lp, int pb, int dictSize, long outLimit, byte[] inBuf, byte[] window)
        {
            this.input = input;
            this.output = output;
            this.lc = lc;
            this.litPosMask = (1 << lp) - 1;
            this.posStateMask = (1 << pb) - 1;
            this.inBuf = inBuf;
            this.windowSize = dictSize;
            this.window = window;
            this.outLimit = outLimit;

            litProbs = new ushort[0x300 << (lc + lp)];
            InitProbs(isMatch);
            InitProbs(isRep);
            InitProbs(isRepG0);
            InitProbs(isRepG1);
            InitProbs(isRepG2);
            InitProbs(isRep0Long);
            InitProbs(posSlot);
            InitProbs(posDecoders);
            InitProbs(posAlign);
            InitProbs(litProbs);
            lenDec.Init();
            repLenDec.Init();
        }

        public void Run()
        {
            byte first = ReadByte();
            if (first != 0)
                throw new InvalidDataException("Invalid LZMA1 range coder leading byte.");
            for (int i = 0; i < 4; i++)
                code = (code << 8) | ReadByte();

            int state = 0;
            uint rep0 = 0, rep1 = 0, rep2 = 0, rep3 = 0;

            while (outPos < outLimit)
            {
                int posState = (int)outPos & posStateMask;
                if (DecodeBit(isMatch, (state << 4) + posState) == 0)
                {
                    byte prev = outPos == 0 ? (byte)0 : GetByte(0);
                    byte b = state < 7
                        ? DecodeLiteralNormal(prev)
                        : DecodeLiteralMatched(prev, GetByte(rep0));
                    PutByte(b);
                    state = state < 4 ? 0 : state < 10 ? state - 3 : state - 6;
                }
                else
                {
                    uint len;
                    if (DecodeBit(isRep, state) == 1)
                    {
                        if (DecodeBit(isRepG0, state) == 0)
                        {
                            if (DecodeBit(isRep0Long, (state << 4) + posState) == 0)
                            {
                                state = state < 7 ? 9 : 11;
                                if (outPos == 0 || rep0 >= outPos)
                                    throw new InvalidDataException("LZMA1 short-rep distance out of range.");
                                PutByte(GetByte(rep0));
                                continue;
                            }
                        }
                        else
                        {
                            uint dist;
                            if (DecodeBit(isRepG1, state) == 0)
                            {
                                dist = rep1;
                            }
                            else
                            {
                                if (DecodeBit(isRepG2, state) == 0)
                                {
                                    dist = rep2;
                                }
                                else
                                {
                                    dist = rep3;
                                    rep3 = rep2;
                                }
                                rep2 = rep1;
                            }
                            rep1 = rep0;
                            rep0 = dist;
                        }
                        len = repLenDec.Decode(this, posState) + KMatchMinLen;
                        state = state < 7 ? 8 : 11;
                    }
                    else
                    {
                        rep3 = rep2;
                        rep2 = rep1;
                        rep1 = rep0;
                        len = lenDec.Decode(this, posState) + KMatchMinLen;
                        state = state < 7 ? 7 : 10;
                        int lenToPosState = len - KMatchMinLen < KNumLenToPosStates
                            ? (int)(len - KMatchMinLen)
                            : KNumLenToPosStates - 1;
                        uint slot = DecodeBitTree(posSlot, lenToPosState << KNumPosSlotBits, KNumPosSlotBits);
                        if (slot >= KStartPosModelIndex)
                        {
                            int footerBits = (int)((slot >> 1) - 1);
                            rep0 = (2u | (slot & 1u)) << footerBits;
                            if (slot < KEndPosModelIndex)
                            {
                                rep0 += DecodeReverse(posDecoders, (int)rep0 - (int)slot - 1, footerBits);
                            }
                            else
                            {
                                rep0 += DecodeDirectBits(footerBits - KNumAlignBits) << KNumAlignBits;
                                rep0 += DecodeReverse(posAlign, 0, KNumAlignBits);
                                if (rep0 == 0xFFFFFFFFu)
                                    break;
                            }
                        }
                        else
                        {
                            rep0 = slot;
                        }
                    }

                    if (rep0 >= (uint)windowSize || rep0 >= outPos)
                        throw new InvalidDataException("LZMA1 match distance out of range.");
                    if (outPos + len > outLimit)
                        throw new InvalidDataException("LZMA1 match exceeds declared output length.");
                    CopyBlock(rep0, (int)len);
                }
            }

            Flush();
            if (outPos != outLimit)
                throw new InvalidDataException("LZMA1 stream ended before declared output length.");
        }

        private byte ReadByte()
        {
            if (inPos >= inEnd)
            {
                inPos = 0;
                inEnd = input.Read(inBuf, 0, IoBufferBytes);
                if (inEnd <= 0)
                    return 0;
            }
            return inBuf[inPos++];
        }

        private uint DecodeBit(ushort[] probs, int index)
        {
            uint prob = probs[index];
            uint bound = (range >> KNumBitModelTotalBits) * prob;
            uint bit;
            if (code < bound)
            {
                range = bound;
                probs[index] = (ushort)(prob + ((KBitModelTotal - prob) >> KNumMoveBits));
                bit = 0;
            }
            else
            {
                range -= bound;
                code -= bound;
                probs[index] = (ushort)(prob - (prob >> KNumMoveBits));
                bit = 1;
            }
            if (range < KTopMask)
            {
                code = (code << 8) | ReadByte();
                range <<= 8;
            }
            return bit;
        }

        private uint DecodeDirectBits(int numBits)
        {
            uint result = 0;
            for (int i = numBits; i != 0; i--)
            {
                range >>= 1;
                uint t = (code - range) >> 31;
                code -= range & (t - 1);
                result = (result << 1) | (1u - t);
                if (range < KTopMask)
                {
                    code = (code << 8) | ReadByte();
                    range <<= 8;
                }
            }
            return result;
        }

        private uint DecodeBitTree(ushort[] probs, int offset, int numBits)
        {
            int m = 1;
            for (int i = numBits; i != 0; i--)
                m = (m << 1) | (int)DecodeBit(probs, offset + m);
            return (uint)(m - (1 << numBits));
        }

        private uint DecodeReverse(ushort[] probs, int offset, int numBits)
        {
            int m = 1;
            uint symbol = 0;
            for (int i = 0; i < numBits; i++)
            {
                uint bit = DecodeBit(probs, offset + m);
                m = (m << 1) | (int)bit;
                symbol |= bit << i;
            }
            return symbol;
        }

        private int LiteralBase(byte prev) =>
            ((((int)outPos & litPosMask) << lc) + (prev >> (8 - lc))) * 0x300;

        private byte DecodeLiteralNormal(byte prev)
        {
            int offset = LiteralBase(prev);
            int symbol = 1;
            do
            {
                symbol = (symbol << 1) | (int)DecodeBit(litProbs, offset + symbol);
            }
            while (symbol < 0x100);
            return (byte)symbol;
        }

        private byte DecodeLiteralMatched(byte prev, byte matchByte)
        {
            int offset = LiteralBase(prev);
            int symbol = 1;
            int match = matchByte;
            do
            {
                int matchBit = (match >> 7) & 1;
                match <<= 1;
                uint bit = DecodeBit(litProbs, offset + ((1 + matchBit) << 8) + symbol);
                symbol = (symbol << 1) | (int)bit;
                if (matchBit != (int)bit)
                {
                    while (symbol < 0x100)
                        symbol = (symbol << 1) | (int)DecodeBit(litProbs, offset + symbol);
                    break;
                }
            }
            while (symbol < 0x100);
            return (byte)symbol;
        }

        private byte GetByte(uint distance)
        {
            int pos = winPos - (int)distance - 1;
            if (pos < 0) pos += windowSize;
            return window[pos];
        }

        private void PutByte(byte b)
        {
            window[winPos++] = b;
            outPos++;
            if (winPos >= windowSize) Flush();
        }

        private void CopyBlock(uint distance, int len)
        {
            int pos = winPos - (int)distance - 1;
            if (pos < 0) pos += windowSize;
            for (int i = 0; i < len; i++)
            {
                window[winPos++] = window[pos++];
                if (pos >= windowSize) pos = 0;
                outPos++;
                if (winPos >= windowSize) Flush();
            }
        }

        private void Flush()
        {
            int size = winPos - winStreamPos;
            if (size <= 0) return;
            output.Write(window, winStreamPos, size);
            if (winPos >= windowSize) winPos = 0;
            winStreamPos = winPos;
        }

        private sealed class LenModel
        {
            private readonly ushort[] choice = new ushort[2];
            private readonly ushort[] low = new ushort[KNumPosStatesMax << KNumLowLenBits];
            private readonly ushort[] mid = new ushort[KNumPosStatesMax << KNumMidLenBits];
            private readonly ushort[] high = new ushort[1 << KNumHighLenBits];

            public void Init()
            {
                InitProbs(choice);
                InitProbs(low);
                InitProbs(mid);
                InitProbs(high);
            }

            public uint Decode(DecoderState dec, int posState)
            {
                if (dec.DecodeBit(choice, 0) == 0)
                    return dec.DecodeBitTree(low, posState << KNumLowLenBits, KNumLowLenBits);
                uint sym = 1u << KNumLowLenBits;
                if (dec.DecodeBit(choice, 1) == 0)
                    return sym + dec.DecodeBitTree(mid, posState << KNumMidLenBits, KNumMidLenBits);
                sym += 1u << KNumMidLenBits;
                return sym + dec.DecodeBitTree(high, 0, KNumHighLenBits);
            }
        }
    }
}
