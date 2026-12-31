using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using BoscaliSummer.Core.Assets;
using BoscaliSummer.Core.Assets.ThirdParty.K4osLz4;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class FastCodecTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("FastCodec & K4os LZ4");

        TestRunner.Run("BSL4 round-trips 0B, 1B, 17B, 4KB, 64KB boundary, and 1MB repetitive & random", () =>
        {
            int[] sizes = { 0, 1, 17, 4096, 65546, 65547, 65548, 1024 * 1024 };
            var rng = new Random(20261229);

            foreach (int size in sizes)
            {
                byte[] rep = MakeRepetitive(size);
                byte[] packedRep = FastCodec.EncodeLz4(rep);
                TestRunner.Assert(FastCodec.IsLz4(packedRep), $"rep magic {size}");
                TestRunner.Assert(FastCodec.TryDecodeLz4(packedRep, size, out byte[] decRep), $"rep decode {size}");
                AssertBytesEqual(rep, decRep, $"rep {size}");
                if (size >= 4096)
                    TestRunner.Assert(packedRep.Length < size / 4, $"rep shrinks {size}");

                var rand = new byte[size];
                rng.NextBytes(rand);
                byte[] packedRand = FastCodec.EncodeLz4(rand);
                TestRunner.Assert(FastCodec.IsLz4(packedRand), $"rand magic {size}");
                TestRunner.Assert(FastCodec.TryDecodeLz4(packedRand, size, out byte[] decRand), $"rand decode {size}");
                AssertBytesEqual(rand, decRand, $"rand {size}");
            }
        });

        TestRunner.Run("Lz4BlockCodec enforces max bounds and rejects invalid raw blocks", () =>
        {
            TestRunner.AssertEqual(0, Lz4BlockCodec.MaximumOutputSize(-1), "negative max output");
            TestRunner.AssertEqual(0, Lz4BlockCodec.MaximumOutputSize(Lz4BlockCodec.MaxInputSize + 1), "oversize max output");
            TestRunner.AssertEqual(0, Lz4BlockCodec.Decode(ReadOnlySpan<byte>.Empty, Span<byte>.Empty), "empty decode");
            TestRunner.AssertEqual(-1, Lz4BlockCodec.Decode(new byte[] { 0x10 }, new byte[1]), "truncated literal");
            TestRunner.AssertEqual(-1, Lz4BlockCodec.Decode(new byte[] { 0x10, 0xAA, 0x00, 0x00 }, new byte[8]), "zero offset");
        });

        TestRunner.Run("TryDecodeLz4 rejects truncated, corrupt, trailing, and bomb payloads", () =>
        {
            byte[] sample = MakeRepetitive(4096);
            byte[] packed = FastCodec.EncodeLz4(sample);

            TestRunner.Assert(!FastCodec.TryDecodeLz4(ReadOnlySpan<byte>.Empty, 4096, out _), "empty rejected");
            TestRunner.Assert(!FastCodec.TryDecodeLz4(packed.AsSpan(0, 7), 4096, out _), "short header rejected");
            TestRunner.Assert(!FastCodec.TryDecodeLz4(packed.AsSpan(0, 8), 4096, out _), "empty payload non-zero raw rejected");
            TestRunner.Assert(!FastCodec.TryDecodeLz4(packed.AsSpan(0, packed.Length - 1), 4096, out _), "truncated payload rejected");
            TestRunner.Assert(!FastCodec.TryDecodeLz4(packed, 4095, out _), "maxOutputBytes bomb limit enforced");
            TestRunner.Assert(!FastCodec.TryDecodeLz4(packed, -1, out _), "negative maxOutputBytes rejected");

            byte[] badMagic = (byte[])packed.Clone();
            badMagic[3] = (byte)'X';
            TestRunner.Assert(!FastCodec.TryDecodeLz4(badMagic, 4096, out _), "bad magic rejected");

            byte[] negLen = (byte[])packed.Clone();
            BinaryPrimitives.WriteInt32LittleEndian(negLen.AsSpan(4, 4), -4);
            TestRunner.Assert(!FastCodec.TryDecodeLz4(negLen, 4096, out _), "negative rawLength rejected");

            byte[] trailing = new byte[packed.Length + 1];
            Buffer.BlockCopy(packed, 0, trailing, 0, packed.Length);
            TestRunner.Assert(!FastCodec.TryDecodeLz4(trailing, 4096, out _), "trailing byte rejected");

            byte[] emptyTrailing = { (byte)'B', (byte)'S', (byte)'L', (byte)'4', 0, 0, 0, 0, 0 };
            TestRunner.Assert(!FastCodec.TryDecodeLz4(emptyTrailing, 16, out _), "empty trailing byte rejected");

            byte[] forgedBomb = { (byte)'B', (byte)'S', (byte)'L', (byte)'4', 0, 0, 0, 0x04, 0x10, 0x41 };
            TestRunner.Assert(!FastCodec.TryDecodeLz4(forgedBomb, FastCodec.DefaultMaxOutputBytes, out _), "expansion bomb rejected before alloc");

            byte[] corruptVle = new byte[8 + 32];
            corruptVle[0] = (byte)'B';
            corruptVle[1] = (byte)'S';
            corruptVle[2] = (byte)'L';
            corruptVle[3] = (byte)'4';
            BinaryPrimitives.WriteInt32LittleEndian(corruptVle.AsSpan(4, 4), 1024);
            for (int i = 8; i < corruptVle.Length; i++) corruptVle[i] = 0xFF;
            TestRunner.Assert(!FastCodec.TryDecodeLz4(corruptVle, 1024, out _), "all-0xFF VLE rejected");
        });

        TestRunner.Run("OpenCompressedReadStream parity across BSL4, GZip, raw, and offset=5 slice", () =>
        {
            byte[] expected = MakeRepetitive(2048);
            byte[] lz4 = FastCodec.EncodeLz4(expected);
            byte[] gz = CompressGZip(expected);

            AssertBytesEqual(expected, ReadAll(FastCodec.OpenCompressedReadStream(lz4, 0, lz4.Length)), "BSL4 full");
            AssertBytesEqual(expected, ReadAll(FastCodec.OpenCompressedReadStream(gz, 0, gz.Length)), "GZip full");
            AssertBytesEqual(expected, ReadAll(FastCodec.OpenCompressedReadStream(expected, 0, expected.Length)), "Raw full");

            byte[] prefixed = Prefix5(lz4);
            AssertBytesEqual(expected, ReadAll(FastCodec.OpenCompressedReadStream(prefixed, 5, lz4.Length)), "BSL4 offset=5");
            byte[] prefixedGz = Prefix5(gz);
            AssertBytesEqual(expected, ReadAll(FastCodec.OpenCompressedReadStream(prefixedGz, 5, gz.Length)), "GZip offset=5");
            byte[] prefixedRaw = Prefix5(expected);
            AssertBytesEqual(expected, ReadAll(FastCodec.OpenCompressedReadStream(prefixedRaw, 5, expected.Length)), "Raw offset=5");

            AssertThrows<ArgumentNullException>(() => FastCodec.OpenCompressedReadStream(null, 0, 0), "null data");
            AssertThrows<ArgumentOutOfRangeException>(() => FastCodec.OpenCompressedReadStream(lz4, -1, 1), "negative offset");
            AssertThrows<ArgumentOutOfRangeException>(() => FastCodec.OpenCompressedReadStream(lz4, 0, lz4.Length + 1), "count past end");
            AssertThrows<InvalidDataException>(() => FastCodec.OpenCompressedReadStream(lz4, 0, lz4.Length, 100), "oversized BSL4");
        });

        TestRunner.Run("MapHeightCodec, MapForestCodec, and MapSceneryCodec round-trip BSL4 and legacy Deflate", () =>
        {
            const int res = 32;
            var samples = new ushort[res * res];
            var rng = new Random(99);
            for (int y = 0; y < res; y++)
            for (int x = 0; x < res; x++)
                samples[y * res + x] = (ushort)Math.Clamp(15000 + x * 40 + y * 55 + rng.Next(-60, 61), 0, 65535);

            byte[] heightLz4 = MapHeightCodec.EncodeR16(samples, res);
            TestRunner.Assert(FastCodec.IsLz4(heightLz4.AsSpan(MapHeightCodec.HeaderBytes)), "BSHG writes BSL4 payload");
            ushort[] heightDec = MapHeightCodec.DecodeR16(heightLz4, out int outRes);
            TestRunner.AssertEqual(res, outRes, "BSHG LZ4 res");
            for (int i = 0; i < samples.Length; i++)
                TestRunner.AssertEqual(samples[i], heightDec[i], $"BSHG LZ4 sample {i}");

            byte[] heightLegacy = BuildLegacyBshg(samples, res);
            TestRunner.Assert(!FastCodec.IsLz4(heightLegacy.AsSpan(MapHeightCodec.HeaderBytes)), "legacy BSHG uses Deflate");
            ushort[] heightLegacyDec = MapHeightCodec.DecodeR16(heightLegacy, out int legacyRes);
            TestRunner.AssertEqual(res, legacyRes, "BSHG Deflate res");
            for (int i = 0; i < samples.Length; i++)
                TestRunner.AssertEqual(samples[i], heightLegacyDec[i], $"BSHG Deflate sample {i}");

            var field = new TerrainField(samples, res, 20f, -100f, 1000f);
            var xz = new[] { -120.5f, 80.25f, 12.0f, -34.5f, 0f, 0f, 99.75f, 150.125f };
            byte[] forestLz4 = MapForestCodec.EncodePositions(xz, 4, 1.5f);
            TestRunner.Assert(FastCodec.IsLz4(forestLz4.AsSpan(MapForestCodec.HeaderBytes)), "BSF1 writes BSL4 payload");
            float[] forestDec = MapForestCodec.DecodeXZ(forestLz4, out int fCount, out float fSink);
            TestRunner.AssertEqual(4, fCount, "BSF1 LZ4 count");
            TestRunner.Assert(Math.Abs(fSink - 1.5f) < 1e-6f, "BSF1 LZ4 sink");

            byte[] forestLegacy = RewrapAsDeflate(forestLz4, MapForestCodec.HeaderBytes);
            float[] forestLegacyDec = MapForestCodec.DecodeXZ(forestLegacy, out int flCount, out float flSink);
            TestRunner.AssertEqual(4, flCount, "BSF1 Deflate count");
            TestRunner.Assert(Math.Abs(flSink - 1.5f) < 1e-6f, "BSF1 Deflate sink");
            for (int i = 0; i < forestDec.Length; i++)
                TestRunner.AssertEqual(forestDec[i], forestLegacyDec[i], $"BSF1 LZ4/Deflate parity {i}");

            var rawScenery = new byte[2 * 20];
            Buffer.BlockCopy(BitConverter.GetBytes(-50.0f), 0, rawScenery, 0, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(field.Nearest(-50.0f, 20.0f)), 0, rawScenery, 4, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(20.0f), 0, rawScenery, 8, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(1.2f), 0, rawScenery, 12, 4);
            rawScenery[16] = 4; rawScenery[17] = 1; rawScenery[18] = 0x34; rawScenery[19] = 0x12;

            Buffer.BlockCopy(BitConverter.GetBytes(40.0f), 0, rawScenery, 20, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(-15.25f), 0, rawScenery, 24, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(-60.0f), 0, rawScenery, 28, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(0.9f), 0, rawScenery, 32, 4);
            rawScenery[36] = 8; rawScenery[37] = 2; rawScenery[38] = 0x78; rawScenery[39] = 0x56;

            byte[] sceneryLz4 = MapSceneryCodec.EncodeFromRaw20(rawScenery, field);
            TestRunner.Assert(FastCodec.IsLz4(sceneryLz4.AsSpan(MapSceneryCodec.HeaderBytes)), "BSS1 writes BSL4 payload");
            MapSceneryCodec.DecodeToArrays(sceneryLz4, field, out float[] sx, out float[] sy, out float[] sz, out _, out byte[] sk, out _, out ushort[] syaw, out int seated);
            TestRunner.AssertEqual(1, seated, "BSS1 LZ4 seated");
            TestRunner.AssertEqual((byte)4, sk[0], "BSS1 LZ4 kind 0");
            TestRunner.AssertEqual((ushort)0x5678, syaw[1], "BSS1 LZ4 yaw 1");

            byte[] sceneryLegacy = RewrapAsDeflate(sceneryLz4, MapSceneryCodec.HeaderBytes);
            MapSceneryCodec.DecodeToArrays(sceneryLegacy, field, out float[] lsx, out float[] lsy, out float[] lsz, out _, out byte[] lsk, out _, out ushort[] lsyaw, out int lSeated);
            TestRunner.AssertEqual(seated, lSeated, "BSS1 Deflate seated");
            TestRunner.AssertEqual(sk[0], lsk[0], "BSS1 Deflate kind 0");
            TestRunner.AssertEqual(syaw[1], lsyaw[1], "BSS1 Deflate yaw 1");
            TestRunner.AssertEqual(sx[0], lsx[0], "BSS1 Deflate x[0]");
            TestRunner.AssertEqual(sy[1], lsy[1], "BSS1 Deflate y[1]");
            TestRunner.AssertEqual(sz[1], lsz[1], "BSS1 Deflate z[1]");
        });

        TestRunner.Run("ReliefCodec BMZ2/BMZ1 and BDX3/BDX2 round-trip bit-exact and reject corruption", () =>
        {
            const int side = 33;
            var enc = new ushort[side * side];
            for (int i = 0; i < enc.Length; i++) enc[i] = (ushort)(i % 11 == 0 ? 0 : (i * 29) % 18000);

            byte[] bmz1 = ReliefCodec.EncodeBmz1(side, 81920f, 81920f, -200f, enc);
            byte[] bmz2 = ReliefCodec.EncodeBmz2(side, 81920f, 81920f, -200f, enc);
            TestRunner.AssertEqual(ReliefCodec.Bmz2Magic, BinaryPrimitives.ReadUInt32LittleEndian(bmz2), "BMZ2 magic");

            using (var ms1 = new MemoryStream(bmz1))
            using (var ms2 = new MemoryStream(bmz2))
            {
                TestRunner.Assert(ReliefCodec.DecodeBmap(ms1, side, 0f, out float w1, out float h1, out float s1, out ushort[] d1), "BMZ1 decode");
                TestRunner.Assert(ReliefCodec.DecodeBmap(ms2, side, 0f, out float w2, out float h2, out float s2, out ushort[] d2), "BMZ2 decode");
                TestRunner.AssertEqual(w1, w2, "BMZ width parity");
                TestRunner.AssertEqual(h1, h2, "BMZ height parity");
                TestRunner.AssertEqual(s1, s2, "BMZ seaLevel parity");
                for (int i = 0; i < enc.Length; i++)
                {
                    TestRunner.AssertEqual(enc[i], d1[i], $"BMZ1 sample {i}");
                    TestRunner.AssertEqual(enc[i], d2[i], $"BMZ2 sample {i}");
                }
            }

            using (var badBmz2 = new MemoryStream(bmz2, 0, bmz2.Length - 1))
                TestRunner.Assert(!ReliefCodec.DecodeBmap(badBmz2, side, 0f, out _, out _, out _, out _), "truncated BMZ2 rejected");

            var rawDxt = new byte[21 * 8];
            new Random(42).NextBytes(rawDxt);
            var range = new byte[] { 10, 20, 30, 200, 210, 220 };
            byte[] bdx2 = ReliefCodec.EncodeBdx2(2, 3, 16, 16, 10, range, rawDxt);
            byte[] bdx3v2 = ReliefCodec.EncodeBdx3(2, 3, 16, 16, 10, range, rawDxt);
            byte[] bdx3v1 = ReliefCodec.EncodeBdx3(1, 3, 16, 16, 10, null, rawDxt);
            TestRunner.AssertEqual(ReliefCodec.Bdx3Magic, BinaryPrimitives.ReadUInt32LittleEndian(bdx3v2), "BDX3 magic");

            using (var ms2 = new MemoryStream(bdx2))
            using (var ms3v2 = new MemoryStream(bdx3v2))
            using (var ms3v1 = new MemoryStream(bdx3v1))
            {
                TestRunner.Assert(ReliefCodec.DecodeBdxt(ms2, 10, out _, out _, out _, out _, out byte[] r2, out byte[] d2), "BDX2 decode");
                TestRunner.Assert(ReliefCodec.DecodeBdxt(ms3v2, 10, out int v3, out int m3, out int w3, out int h3, out byte[] r3, out byte[] d3), "BDX3 v2 decode");
                TestRunner.Assert(ReliefCodec.DecodeBdxt(ms3v1, 10, out int v1, out _, out _, out _, out byte[] r1, out byte[] d1), "BDX3 v1 decode");
                TestRunner.AssertEqual(2, v3, "BDX3 v2 version");
                TestRunner.AssertEqual(3, m3, "BDX3 v2 mips");
                TestRunner.AssertEqual(16, w3, "BDX3 v2 width");
                TestRunner.AssertEqual(16, h3, "BDX3 v2 height");
                TestRunner.AssertEqual(1, v1, "BDX3 v1 version");
                TestRunner.Assert(r1 == null, "BDX3 v1 no rangeBytes");
                AssertBytesEqual(r2, r3, "BDX3 v2 rangeBytes");
                AssertBytesEqual(d2, d3, "BDX3 v2 data parity");
                AssertBytesEqual(rawDxt, d3, "BDX3 v2 exact");
                AssertBytesEqual(rawDxt, d1, "BDX3 v1 exact");
            }

            using (var badBdx3 = new MemoryStream(bdx3v2, 0, bdx3v2.Length - 2))
                TestRunner.Assert(!ReliefCodec.DecodeBdxt(badBdx3, 10, out _, out _, out _, out _, out _, out _), "truncated BDX3 rejected");
        });
    }

    private static byte[] MakeRepetitive(int size)
    {
        var data = new byte[size];
        for (int i = 0; i < size; i++)
            data[i] = (byte)((i % 37) + ((i >> 7) & 3));
        return data;
    }

    private static byte[] Prefix5(byte[] payload)
    {
        var prefixed = new byte[5 + payload.Length];
        prefixed[0] = (byte)'B';
        prefixed[1] = (byte)'S';
        prefixed[2] = (byte)'S';
        prefixed[3] = (byte)'M';
        prefixed[4] = 3;
        Buffer.BlockCopy(payload, 0, prefixed, 5, payload.Length);
        return prefixed;
    }

    private static byte[] CompressGZip(byte[] raw)
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true))
            gz.Write(raw, 0, raw.Length);
        return ms.ToArray();
    }

    private static byte[] CompressDeflate(byte[] raw)
    {
        using var ms = new MemoryStream();
        using (var ds = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true))
            ds.Write(raw, 0, raw.Length);
        return ms.ToArray();
    }

    private static byte[] BuildLegacyBshg(ushort[] samples, int res)
    {
        int n = res * res;
        var raw = new byte[n * 2];
        for (int y = 0; y < res; y++)
        for (int x = 0; x < res; x++)
        {
            int i = y * res + x;
            int pred = x == 0
                ? (y == 0 ? 0 : samples[i - res])
                : (y == 0 ? samples[i - 1] : (samples[i - 1] + samples[i - res]) >> 1);
            int diff = unchecked((short)(samples[i] - pred));
            ushort zz = (ushort)((diff << 1) ^ (diff >> 15));
            raw[i] = (byte)(zz >> 8);
            raw[n + i] = (byte)(zz & 0xFF);
        }
        byte[] deflated = CompressDeflate(raw);
        var output = new byte[MapHeightCodec.HeaderBytes + deflated.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(0, 4), MapHeightCodec.Magic);
        BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(4, 2), MapHeightCodec.Version);
        BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(6, 2), 0);
        BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(8, 4), res);
        BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(12, 4), deflated.Length);
        Buffer.BlockCopy(deflated, 0, output, MapHeightCodec.HeaderBytes, deflated.Length);
        return output;
    }

    private static byte[] RewrapAsDeflate(byte[] lz4Asset, int headerBytes)
    {
        TestRunner.Assert(FastCodec.TryDecodeLz4(lz4Asset.AsSpan(headerBytes), 16 * 1024 * 1024, out byte[] raw), "unwrap BSL4 payload");
        byte[] deflated = CompressDeflate(raw);
        var output = new byte[headerBytes + deflated.Length];
        Buffer.BlockCopy(lz4Asset, 0, output, 0, headerBytes);
        Buffer.BlockCopy(deflated, 0, output, headerBytes, deflated.Length);
        return output;
    }

    private static byte[] ReadAll(Stream stream)
    {
        using (stream)
        using (var ms = new MemoryStream())
        {
            stream.CopyTo(ms);
            return ms.ToArray();
        }
    }

    private static void AssertBytesEqual(byte[] expected, byte[] actual, string label)
    {
        TestRunner.Assert(expected != null && actual != null, label + " non-null");
        TestRunner.AssertEqual(expected.Length, actual.Length, label + " length");
        for (int i = 0; i < expected.Length; i++)
        {
            if (expected[i] != actual[i])
                TestRunner.Assert(false, $"{label} mismatch at {i}: expected {expected[i]}, got {actual[i]}");
        }
    }

    private static void AssertThrows<TException>(Action action, string label) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }
        TestRunner.Assert(false, $"{label} did not throw {typeof(TException).Name}");
    }
}
