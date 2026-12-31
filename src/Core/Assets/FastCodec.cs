using System;
using System.Buffers;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using BoscaliSummer.Core.Assets.ThirdParty.K4osLz4;

namespace BoscaliSummer.Core.Assets;

/// <summary>
/// Pure-C# LZ4 envelope ("BSL4") and backwards-compatible stream reader supporting BSL4 LZ4, legacy GZip, and raw data.
/// Envelope layout: [4B magic 'B','S','L','4'][4B little-endian int32 rawLength][LZ4 block bytes].
/// </summary>
internal static class FastCodec
{
    internal const int HeaderBytes = 8;
    internal const int DefaultMaxOutputBytes = 64 * 1024 * 1024;
    internal const uint Bsl4Magic = 0x344C5342u; // "BSL4"

    private const long MaxLz4ExpansionFactor = 255L;
    private const int SharedPoolMaxBytes = 1024 * 1024;
    private const int LargePoolMaxBytes = 68 * 1024 * 1024;
    // ArrayPool<byte>.Shared silently drops buffers > 1 MiB; keep a tiny bounded pool for large map/heightmap encodes.
    private static readonly ArrayPool<byte> LargePool = ArrayPool<byte>.Create(LargePoolMaxBytes, 2);

    internal static bool IsLz4(ReadOnlySpan<byte> data) =>
        data.Length >= HeaderBytes
        && data[0] == (byte)'B'
        && data[1] == (byte)'S'
        && data[2] == (byte)'L'
        && data[3] == (byte)'4';

    internal static bool IsGZip(ReadOnlySpan<byte> data) =>
        data.Length >= 2 && data[0] == 0x1F && data[1] == 0x8B;

    internal static byte[] EncodeLz4(ReadOnlySpan<byte> raw)
    {
        if (raw.IsEmpty)
        {
            return new[] { (byte)'B', (byte)'S', (byte)'L', (byte)'4', (byte)0, (byte)0, (byte)0, (byte)0 };
        }

        int maxPacked = Lz4BlockCodec.MaximumOutputSize(raw.Length);
        if (maxPacked <= 0)
            throw new ArgumentOutOfRangeException(nameof(raw), "Input exceeds LZ4 block size limit.");

        ArrayPool<byte> pool = maxPacked > SharedPoolMaxBytes ? LargePool : ArrayPool<byte>.Shared;
        byte[] scratch = pool.Rent(maxPacked);
        try
        {
            int written = Lz4BlockCodec.Encode(raw, scratch.AsSpan(0, maxPacked));
            if (written <= 0)
                throw new InvalidOperationException("LZ4 block compression failed.");

            var output = new byte[HeaderBytes + written];
            output[0] = (byte)'B';
            output[1] = (byte)'S';
            output[2] = (byte)'L';
            output[3] = (byte)'4';
            BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(4, 4), raw.Length);
            Buffer.BlockCopy(scratch, 0, output, HeaderBytes, written);
            return output;
        }
        finally
        {
            pool.Return(scratch);
        }
    }

    internal static bool TryDecodeLz4(ReadOnlySpan<byte> packed, int maxOutputBytes, out byte[] raw)
    {
        raw = null;
        if (maxOutputBytes < 0 || !IsLz4(packed)) return false;

        int rawLength = BinaryPrimitives.ReadInt32LittleEndian(packed.Slice(4, 4));
        if (rawLength < 0 || rawLength > maxOutputBytes) return false;

        ReadOnlySpan<byte> payload = packed.Slice(HeaderBytes);
        if (rawLength == 0)
        {
            if (!payload.IsEmpty) return false;
            raw = Array.Empty<byte>();
            return true;
        }

        if (payload.IsEmpty || rawLength > MaxLz4ExpansionFactor * payload.Length)
            return false;

        var decoded = new byte[rawLength];
        if (Lz4BlockCodec.Decode(payload, decoded) != rawLength)
            return false;

        raw = decoded;
        return true;
    }

    internal static Stream OpenCompressedReadStream(
        byte[] data, int offset, int count, int maxOutputBytes = DefaultMaxOutputBytes)
    {
        if (data == null) throw new ArgumentNullException(nameof(data));
        if (offset < 0 || count < 0 || offset > data.Length - count)
            throw new ArgumentOutOfRangeException(offset < 0 ? nameof(offset) : nameof(count));
        if (maxOutputBytes < 0)
            throw new ArgumentOutOfRangeException(nameof(maxOutputBytes));

        ReadOnlySpan<byte> slice = data.AsSpan(offset, count);
        if (IsLz4(slice))
        {
            if (!TryDecodeLz4(slice, maxOutputBytes, out byte[] raw))
                throw new InvalidDataException("Invalid or oversized BSL4 LZ4 stream.");
            return new MemoryStream(raw, writable: false);
        }

        if (IsGZip(slice))
            return new GZipStream(new MemoryStream(data, offset, count, writable: false), CompressionMode.Decompress);

        return new MemoryStream(data, offset, count, writable: false);
    }
}
