// Adapted from K4os.Compression.LZ4 by Milosz Krajewski (MIT License; see LICENSE.txt and NOTICE.txt).
// Upstream commit: a1cea9ce498cc38fd95944421ef6aa778c57595f
#pragma warning disable

using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace BoscaliSummer.Core.Assets.ThirdParty.K4osLz4;

/// <summary>
/// Self-contained pure-C# LZ4 block encoder (fast) and safe decoder adapted from K4os.Compression.LZ4 (x64 path).
/// Zero external NuGet or Unity dependencies; compatible with netstandard2.1 and net8.0.
/// </summary>
internal static unsafe class Lz4BlockCodec
{
    internal const int MaxInputSize = 0x7E000000;

    private const int LZ4_MEMORY_USAGE = 14;
    private const int LZ4_DISTANCE_MAX = 65535;
    private const int LZ4_DISTANCE_ABSOLUTE_MAX = 65535;
    private const int LZ4_HASHLOG = LZ4_MEMORY_USAGE - 2;
    private const int LZ4_HASH_SIZE_U32 = 1 << LZ4_HASHLOG;
    private const int ACCELERATION_DEFAULT = 1;

    private const int MINMATCH = 4;
    private const int WILDCOPYLENGTH = 8;
    private const int LASTLITERALS = 5;
    private const int MFLIMIT = 12;
    private const int MATCH_SAFEGUARD_DISTANCE = 2 * WILDCOPYLENGTH - MINMATCH;
    private const int LZ4_minLength = MFLIMIT + 1;

    private const int KB = 1 << 10;
    private const int ML_BITS = 4;
    private const uint ML_MASK = (1U << ML_BITS) - 1;
    private const int RUN_BITS = 8 - ML_BITS;
    private const uint RUN_MASK = (1U << RUN_BITS) - 1;

    private const int LZ4_64Klimit = 64 * KB + (MFLIMIT - 1);
    private const int LZ4_skipTrigger = 6;
    private const int ALGORITHM_ARCH = 8;

    private static readonly uint[] Inc32Table = { 0, 1, 2, 1, 0, 4, 4, 4 };
    private static readonly int[] Dec64Table = { 0, 0, 0, -1, -4, 1, 2, 3 };
    private static readonly uint[] DeBruijnBytePos =
    {
        0, 0, 0, 0, 0, 1, 1, 2,
        0, 3, 1, 3, 1, 4, 2, 7,
        0, 2, 3, 6, 1, 5, 3, 5,
        1, 3, 4, 4, 2, 5, 6, 7,
        7, 0, 1, 2, 3, 3, 4, 6,
        2, 6, 5, 5, 3, 4, 5, 6,
        7, 1, 2, 4, 6, 4, 4, 5,
        7, 2, 6, 5, 7, 6, 7, 7,
    };

    private enum TableType
    {
        ClearedTable = 0,
        ByPtr,
        ByU32,
        ByU16,
    }

    private enum LimitedOutputDirective
    {
        NotLimited = 0,
        LimitedOutput = 1,
    }

    private enum VariableLengthError
    {
        LoopError = -2,
        InitialError = -1,
        Ok = 0,
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Lz4Stream
    {
        public fixed uint HashTable[LZ4_HASH_SIZE_U32];
        public uint CurrentOffset;
        public uint DictSize;
        public TableType Table;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int MaximumOutputSize(int inputLength) =>
        inputLength < 0 || inputLength > MaxInputSize ? 0 : inputLength + inputLength / 255 + 16;

    internal static int Encode(ReadOnlySpan<byte> source, Span<byte> target)
    {
        int sourceLength = source.Length;
        if (sourceLength <= 0) return 0;
        if (sourceLength > MaxInputSize || target.Length <= 0) return -1;

        fixed (byte* srcP = source)
        fixed (byte* dstP = target)
            return Encode(srcP, sourceLength, dstP, target.Length);
    }

    internal static int Encode(byte* source, int sourceLength, byte* target, int targetLength)
    {
        if (source == null || target == null || sourceLength < 0 || sourceLength > MaxInputSize || targetLength < 0)
            return -1;
        if (sourceLength == 0) return 0;
        if (targetLength == 0) return -1;

        Lz4Stream ctx;
        int encoded = LZ4_compress_fast_extState(&ctx, source, target, sourceLength, targetLength, ACCELERATION_DEFAULT);
        return encoded <= 0 ? -1 : encoded;
    }

    internal static int Decode(ReadOnlySpan<byte> source, Span<byte> target)
    {
        int sourceLength = source.Length;
        if (sourceLength <= 0) return target.Length == 0 ? 0 : -1;

        fixed (byte* srcP = source)
        fixed (byte* dstP = target)
            return Decode(srcP, sourceLength, dstP, target.Length);
    }

    internal static int Decode(byte* source, int sourceLength, byte* target, int targetLength)
    {
        if (source == null || sourceLength < 0 || targetLength < 0) return -1;
        if (target == null && targetLength > 0) return -1;
        if (sourceLength == 0) return targetLength == 0 ? 0 : -1;

        int decoded = LZ4_decompress_safe(source, target, sourceLength, targetLength);
        return decoded < 0 ? -1 : decoded;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ushort Peek2(void* p) => *(ushort*)p;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Poke2(void* p, ushort v) => *(ushort*)p = v;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint Peek4(void* p) => *(uint*)p;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Poke4(void* p, uint v) => *(uint*)p = v;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong Peek8(void* p) => *(ulong*)p;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Copy4(byte* target, byte* source) => *(uint*)target = *(uint*)source;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Copy8(byte* target, byte* source) => *(ulong*)target = *(ulong*)source;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Copy16(byte* target, byte* source)
    {
        Copy8(target + 0, source + 0);
        Copy8(target + 8, source + 8);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Copy18(byte* target, byte* source)
    {
        Copy8(target + 0, source + 0);
        Copy8(target + 8, source + 8);
        *(ushort*)(target + 16) = *(ushort*)(source + 16);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void WildCopy8(byte* target, byte* source, void* limit)
    {
        do
        {
            Copy8(target, source);
            target += sizeof(ulong);
            source += sizeof(ulong);
        }
        while (target < limit);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Copy(byte* target, byte* source, int length)
    {
        if (length > 0) Buffer.MemoryCopy(source, target, length, length);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Move(byte* target, byte* source, int length)
    {
        if (length > 0) Buffer.MemoryCopy(source, target, length, length);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Zero(byte* target, int length)
    {
        ulong* p = (ulong*)target;
        int q = length >> 3;
        for (int i = 0; i < q; i++) p[i] = 0;
        byte* b = (byte*)(p + q);
        int rem = length & 7;
        for (int i = 0; i < rem; i++) b[i] = 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint LZ4_hash4(uint sequence, TableType tableType)
    {
        int hashLog = tableType == TableType.ByU16 ? LZ4_HASHLOG + 1 : LZ4_HASHLOG;
        return unchecked((sequence * 2654435761u) >> (MINMATCH * 8 - hashLog));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint LZ4_hash5(ulong sequence, TableType tableType)
    {
        int hashLog = tableType == TableType.ByU16 ? LZ4_HASHLOG + 1 : LZ4_HASHLOG;
        return unchecked((uint)(((sequence << 24) * 889523592379ul) >> (64 - hashLog)));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint LZ4_hashPosition(void* p, TableType tableType)
    {
        if (tableType != TableType.ByU16)
            return LZ4_hash5(Peek8(p), tableType);
        return LZ4_hash4(Peek4(p), tableType);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void LZ4_putPositionOnHash(
        byte* p, uint h, void* tableBase, TableType tableType, byte* srcBase)
    {
        switch (tableType)
        {
            case TableType.ByPtr:
                ((byte**)tableBase)[h] = p;
                return;
            case TableType.ByU32:
                ((uint*)tableBase)[h] = (uint)(p - srcBase);
                return;
            case TableType.ByU16:
                ((ushort*)tableBase)[h] = (ushort)(p - srcBase);
                return;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void LZ4_putPosition(
        byte* p, void* tableBase, TableType tableType, byte* srcBase) =>
        LZ4_putPositionOnHash(p, LZ4_hashPosition(p, tableType), tableBase, tableType, srcBase);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void LZ4_putIndexOnHash(uint idx, uint h, void* tableBase, TableType tableType)
    {
        switch (tableType)
        {
            case TableType.ByU32:
                ((uint*)tableBase)[h] = idx;
                return;
            case TableType.ByU16:
                Debug.Assert(idx < 65536);
                ((ushort*)tableBase)[h] = (ushort)idx;
                return;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint LZ4_getIndexOnHash(uint h, void* tableBase, TableType tableType) =>
        tableType == TableType.ByU32 ? ((uint*)tableBase)[h] : ((ushort*)tableBase)[h];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte* LZ4_getPositionOnHash(
        uint h, void* tableBase, TableType tableType, byte* srcBase)
    {
        switch (tableType)
        {
            case TableType.ByPtr: return ((byte**)tableBase)[h];
            case TableType.ByU32: return ((uint*)tableBase)[h] + srcBase;
            default: return ((ushort*)tableBase)[h] + srcBase;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte* LZ4_getPosition(
        byte* p, void* tableBase, TableType tableType, byte* srcBase) =>
        LZ4_getPositionOnHash(LZ4_hashPosition(p, tableType), tableBase, tableType, srcBase);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint LZ4_NbCommonBytes(ulong val) =>
        DeBruijnBytePos[(uint)unchecked(((ulong)((long)val & -(long)val) * 0x0218A392CDABBD3Ful) >> 58)];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint LZ4_count(byte* pIn, byte* pMatch, byte* pInLimit)
    {
        const int STEPSIZE = ALGORITHM_ARCH;
        byte* pStart = pIn;

        if (pIn < pInLimit - (STEPSIZE - 1))
        {
            ulong diff = Peek8(pMatch) ^ Peek8(pIn);
            if (diff != 0)
                return LZ4_NbCommonBytes(diff);

            pIn += STEPSIZE;
            pMatch += STEPSIZE;
        }

        while (pIn < pInLimit - (STEPSIZE - 1))
        {
            ulong diff = Peek8(pMatch) ^ Peek8(pIn);
            if (diff != 0)
                return (uint)(pIn + LZ4_NbCommonBytes(diff) - pStart);

            pIn += STEPSIZE;
            pMatch += STEPSIZE;
        }

        if (pIn < pInLimit - 3 && Peek4(pMatch) == Peek4(pIn))
        {
            pIn += 4;
            pMatch += 4;
        }

        if (pIn < pInLimit - 1 && Peek2(pMatch) == Peek2(pIn))
        {
            pIn += 2;
            pMatch += 2;
        }

        if (pIn < pInLimit && *pMatch == *pIn)
            pIn++;

        return (uint)(pIn - pStart);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint LZ4_readVLE(
        byte** ip, byte* lencheck,
        bool loopCheck, bool initialCheck,
        VariableLengthError* error)
    {
        uint length = 0;
        uint s;
        if (initialCheck && (*ip >= lencheck))
        {
            *error = VariableLengthError.InitialError;
            return length;
        }

        do
        {
            s = **ip;
            (*ip)++;
            if (length > (uint)int.MaxValue - 255u)
            {
                *error = VariableLengthError.InitialError;
                return length;
            }
            length += s;
            if (loopCheck && (*ip >= lencheck))
            {
                *error = VariableLengthError.LoopError;
                return length;
            }
        }
        while (s == 255);

        return length;
    }

    private static int LZ4_compress_fast_extState(
        Lz4Stream* state, byte* source, byte* dest, int inputSize, int maxOutputSize, int acceleration)
    {
        Zero((byte*)state, sizeof(Lz4Stream));
        if (acceleration < 1) acceleration = ACCELERATION_DEFAULT;

        LimitedOutputDirective outputDirective = maxOutputSize >= MaximumOutputSize(inputSize)
            ? LimitedOutputDirective.NotLimited
            : LimitedOutputDirective.LimitedOutput;

        if (inputSize < LZ4_64Klimit)
        {
            return LZ4_compress_generic(
                state, source, dest, inputSize, maxOutputSize,
                outputDirective, TableType.ByU16, acceleration);
        }

        TableType tableType = sizeof(void*) < 8 && source > (byte*)LZ4_DISTANCE_MAX
            ? TableType.ByPtr
            : TableType.ByU32;
        return LZ4_compress_generic(
            state, source, dest, inputSize, maxOutputSize,
            outputDirective, tableType, acceleration);
    }

    private static int LZ4_compress_generic(
        Lz4Stream* cctx,
        byte* source,
        byte* dest,
        int inputSize,
        int maxOutputSize,
        LimitedOutputDirective outputDirective,
        TableType tableType,
        int acceleration)
    {
        byte* ip = source;
        uint startIndex = cctx->CurrentOffset;
        byte* @base = source - startIndex;
        byte* lowLimit = source;
        byte* anchor = source;
        byte* iend = ip + inputSize;
        byte* mflimitPlusOne = iend - MFLIMIT + 1;
        byte* matchlimit = iend - LASTLITERALS;

        byte* op = dest;
        byte* olimit = op + maxOutputSize;

        if ((uint)inputSize > (uint)MaxInputSize) return 0;
        if (tableType == TableType.ByU16 && inputSize >= LZ4_64Klimit) return 0;

        cctx->DictSize += (uint)inputSize;
        cctx->CurrentOffset += (uint)inputSize;
        cctx->Table = tableType;

        if (inputSize < LZ4_minLength) goto _last_literals;

        LZ4_putPosition(ip, cctx->HashTable, tableType, @base);
        ip++;
        uint forwardH = LZ4_hashPosition(ip, tableType);

        for (; ; )
        {
            byte* match;
            byte* token;

            if (tableType == TableType.ByPtr)
            {
                byte* forwardIp = ip;
                int step = 1;
                int searchMatchNb = acceleration << LZ4_skipTrigger;
                do
                {
                    uint h = forwardH;
                    ip = forwardIp;
                    forwardIp += step;
                    step = searchMatchNb++ >> LZ4_skipTrigger;

                    if (forwardIp > mflimitPlusOne) goto _last_literals;

                    match = LZ4_getPositionOnHash(h, cctx->HashTable, tableType, @base);
                    forwardH = LZ4_hashPosition(forwardIp, tableType);
                    LZ4_putPositionOnHash(ip, h, cctx->HashTable, tableType, @base);
                }
                while ((match + LZ4_DISTANCE_MAX < ip) || (Peek4(match) != Peek4(ip)));
            }
            else
            {
                byte* forwardIp = ip;
                int step = 1;
                int searchMatchNb = acceleration << LZ4_skipTrigger;
                do
                {
                    uint h = forwardH;
                    uint current = (uint)(forwardIp - @base);
                    uint matchIndex = LZ4_getIndexOnHash(h, cctx->HashTable, tableType);
                    ip = forwardIp;
                    forwardIp += step;
                    step = searchMatchNb++ >> LZ4_skipTrigger;

                    if (forwardIp > mflimitPlusOne) goto _last_literals;

                    match = @base + matchIndex;
                    forwardH = LZ4_hashPosition(forwardIp, tableType);
                    LZ4_putIndexOnHash(current, h, cctx->HashTable, tableType);

                    if ((tableType != TableType.ByU16 || LZ4_DISTANCE_MAX < LZ4_DISTANCE_ABSOLUTE_MAX)
                        && matchIndex + LZ4_DISTANCE_MAX < current)
                    {
                        continue;
                    }

                    if (Peek4(match) == Peek4(ip))
                        break;
                }
                while (true);
            }

            while ((ip > anchor) && (match > lowLimit) && (ip[-1] == match[-1]))
            {
                ip--;
                match--;
            }

            {
                uint litLength = (uint)(ip - anchor);
                token = op++;
                if (outputDirective == LimitedOutputDirective.LimitedOutput
                    && op + litLength + (2 + 1 + LASTLITERALS) + (litLength / 255) > olimit)
                {
                    return 0;
                }

                if (litLength >= RUN_MASK)
                {
                    int len = (int)(litLength - RUN_MASK);
                    *token = (byte)(RUN_MASK << ML_BITS);
                    for (; len >= 255; len -= 255) *op++ = 255;
                    *op++ = (byte)len;
                }
                else
                {
                    *token = (byte)(litLength << ML_BITS);
                }

                WildCopy8(op, anchor, op + litLength);
                op += litLength;
            }

        _next_match:
            Poke2(op, (ushort)(ip - match));
            op += 2;

            {
                uint matchCode = LZ4_count(ip + MINMATCH, match + MINMATCH, matchlimit);
                ip += matchCode + MINMATCH;

                if (outputDirective != LimitedOutputDirective.NotLimited
                    && op + (1 + LASTLITERALS) + (matchCode + 240) / 255 > olimit)
                {
                    return 0;
                }

                if (matchCode >= ML_MASK)
                {
                    *token += (byte)ML_MASK;
                    matchCode -= ML_MASK;
                    Poke4(op, 0xFFFFFFFF);
                    while (matchCode >= 4 * 255)
                    {
                        op += 4;
                        Poke4(op, 0xFFFFFFFF);
                        matchCode -= 4 * 255;
                    }

                    op += matchCode / 255;
                    *op++ = (byte)(matchCode % 255);
                }
                else
                {
                    *token += (byte)matchCode;
                }
            }

            anchor = ip;

            if (ip >= mflimitPlusOne) break;

            LZ4_putPosition(ip - 2, cctx->HashTable, tableType, @base);

            if (tableType == TableType.ByPtr)
            {
                match = LZ4_getPosition(ip, cctx->HashTable, tableType, @base);
                LZ4_putPosition(ip, cctx->HashTable, tableType, @base);
                if ((match + LZ4_DISTANCE_MAX >= ip) && (Peek4(match) == Peek4(ip)))
                {
                    token = op++;
                    *token = 0;
                    goto _next_match;
                }
            }
            else
            {
                uint h = LZ4_hashPosition(ip, tableType);
                uint current = (uint)(ip - @base);
                uint matchIndex = LZ4_getIndexOnHash(h, cctx->HashTable, tableType);
                match = @base + matchIndex;
                LZ4_putIndexOnHash(current, h, cctx->HashTable, tableType);
                if (((tableType == TableType.ByU16 && LZ4_DISTANCE_MAX == LZ4_DISTANCE_ABSOLUTE_MAX)
                        || matchIndex + LZ4_DISTANCE_MAX >= current)
                    && Peek4(match) == Peek4(ip))
                {
                    token = op++;
                    *token = 0;
                    goto _next_match;
                }
            }

            forwardH = LZ4_hashPosition(++ip, tableType);
        }

    _last_literals:
        {
            uint lastRun = (uint)(iend - anchor);
            if (outputDirective != LimitedOutputDirective.NotLimited
                && op + lastRun + 1 + ((lastRun + 255 - RUN_MASK) / 255) > olimit)
            {
                return 0;
            }

            if (lastRun >= RUN_MASK)
            {
                uint accumulator = lastRun - RUN_MASK;
                *op++ = (byte)(RUN_MASK << ML_BITS);
                for (; accumulator >= 255; accumulator -= 255) *op++ = 255;
                *op++ = (byte)accumulator;
            }
            else
            {
                *op++ = (byte)(lastRun << ML_BITS);
            }

            Copy(op, anchor, (int)lastRun);
            op += lastRun;
        }

        int result = (int)(op - dest);
        Debug.Assert(result > 0);
        return result;
    }

    private static int LZ4_decompress_safe(
        byte* src, byte* dst, int srcSize, int outputSize)
    {
        if (src == null) return -1;

        byte* ip = src;
        byte* iend = ip + srcSize;

        byte* op = dst;
        byte* oend = op + outputSize;
        byte* lowPrefix = dst;

        byte* shortiend = iend - 14 - 2;
        byte* shortoend = oend - 14 - 18;

        if (outputSize == 0)
            return srcSize == 1 && *ip == 0 ? 0 : -1;

        if (srcSize == 0) return -1;

        while (true)
        {
            uint token = *ip++;
            uint length = token >> ML_BITS;
            byte* match;
            uint offset;

            if (length != RUN_MASK && ip < shortiend && op <= shortoend)
            {
                Copy16(op, ip);
                op += length;
                ip += length;

                length = token & ML_MASK;
                offset = Peek2(ip);
                ip += 2;
                match = op - offset;

                if (length != ML_MASK && offset >= 8 && match >= lowPrefix)
                {
                    Copy18(op, match);
                    op += length + MINMATCH;
                    continue;
                }

                goto _copy_match;
            }

            if (length == RUN_MASK)
            {
                VariableLengthError error = VariableLengthError.Ok;
                length += LZ4_readVLE(&ip, iend - RUN_MASK, true, true, &error);
                if (error == VariableLengthError.InitialError) goto _output_error;
                if (length > (uint)(oend - op) || length > (uint)(iend - ip)) goto _output_error;
            }

            byte* cpy = op + length;
            if (cpy > oend - MFLIMIT || ip + length > iend - (2 + 1 + LASTLITERALS))
            {
                if (ip + length != iend || cpy > oend)
                    goto _output_error;

                Move(op, ip, (int)length);
                op += length;
                break;
            }

            WildCopy8(op, ip, cpy);
            ip += length;
            op = cpy;

            offset = Peek2(ip);
            ip += 2;
            match = op - offset;
            length = token & ML_MASK;

        _copy_match:
            if (offset == 0) goto _output_error;

            if (length == ML_MASK)
            {
                VariableLengthError error = VariableLengthError.Ok;
                length += LZ4_readVLE(&ip, iend - LASTLITERALS + 1, true, false, &error);
                if (error != VariableLengthError.Ok) goto _output_error;
                if (length > (uint)(oend - op)) goto _output_error;
            }

            length += MINMATCH;

            if (match < lowPrefix) goto _output_error;

            cpy = op + length;
            if (offset < 8)
            {
                op[0] = match[0];
                op[1] = match[1];
                op[2] = match[2];
                op[3] = match[3];
                match += Inc32Table[offset];
                Copy4(op + 4, match);
                match -= Dec64Table[offset];
            }
            else
            {
                Copy8(op, match);
                match += 8;
            }

            op += 8;

            if (cpy > oend - MATCH_SAFEGUARD_DISTANCE)
            {
                byte* oCopyLimit = oend - (WILDCOPYLENGTH - 1);
                if (cpy > oend - LASTLITERALS) goto _output_error;

                if (op < oCopyLimit)
                {
                    WildCopy8(op, match, oCopyLimit);
                    match += oCopyLimit - op;
                    op = oCopyLimit;
                }

                while (op < cpy) *op++ = *match++;
            }
            else
            {
                Copy8(op, match);
                if (length > 16) WildCopy8(op + 8, match + 8, cpy);
            }

            op = cpy;
        }

        return (int)(op - dst);

    _output_error:
        return -(int)(ip - src) - 1;
    }
}

#pragma warning restore
