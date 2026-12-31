using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using BoscaliSummer.Core.Assets;

namespace BoscaliSummer.Tests.Suites;

internal static class BsaV2Tests
{
    private const string LzmaEmptyB64 = "XQAQAAAAg//7///AAAAA";
    private const string LzmaOneB64 = "XQAQAAAALUH7////4AAAAA==";
    private const string LzmaTextB64 = "XQAQAAAAIRvKZkTfM7PF/NSE395pjhtl+PRGHc0S1CEckyX2CbS8o671EJehi4kUMUdlvmhbAPX5uwEISafxVf/+vwAA";
    private const string LzmaRand3kB64 = "XQAQAAAACZgS6bYPb7R9fOXi1tx9MbwmeXRG6ETE2B3fZsZwONOP++AAwr1JLD0mBq/gLTNeoyravmVltsEX2Myxi4BrcDsCku8ltzTRlGe2qhvilMRev0Bg0N4Nw32uVcSZBdpus11mKAhWSMqMQfJOjdSa8vpc+xm7eybT5tqMyngCwb65fdz3MTjtV0aI3Y0y45T13NsFA5LMdvZ9s5unw82MkGY66Uvhh+UMmGBCESa10ZutZpDHXDRtmG9zusyx1r76gvRlFvqJnU+7UdH4XBNFX85FfSDyKgjPHoYhr+PeTKyKDLw5yNB14uj1mEs2GLIaMtjdXjuY7iuTGtXzovsYbPDgQwTUR//88Wmg";

    public static void Run()
    {
        TestRunner.BeginSuite("BSA v2 (LzmaDecoder, BsaIndex v2 codecs/dedup/compressed TOC, BsaBundleCache)");

        TestRunner.Run("LzmaDecoder matches Python LZMA1 vectors and rejects corrupt streams", () =>
        {
            byte[] empty = LzmaDecoder.DecodeToBytes(Convert.FromBase64String(LzmaEmptyB64), 0);
            TestRunner.AssertEqual(0, empty.Length, "empty LZMA1");

            byte[] one = LzmaDecoder.DecodeToBytes(Convert.FromBase64String(LzmaOneB64), 1);
            TestRunner.AssertEqual((byte)'Z', one[0], "single-byte LZMA1");

            byte[] expectedText = Encoding.UTF8.GetBytes(string.Concat(System.Linq.Enumerable.Repeat("Boscali Summer BSA v2 LZMA1 test payload! ", 40)));
            byte[] decText = LzmaDecoder.DecodeToBytes(Convert.FromBase64String(LzmaTextB64), expectedText.Length);
            TestRunner.AssertEqual(Convert.ToBase64String(expectedText), Convert.ToBase64String(decText), "text LZMA1");

            byte[] expectedRand = new byte[3072];
            for (int i = 0; i < expectedRand.Length; i++) expectedRand[i] = (byte)((i * 73 + 19) & 0xFF);
            byte[] decRand = LzmaDecoder.DecodeToBytes(Convert.FromBase64String(LzmaRand3kB64), expectedRand.Length);
            TestRunner.AssertEqual(Convert.ToBase64String(expectedRand), Convert.ToBase64String(decRand), "pseudo-random 3 KiB LZMA1");

            // Corrupt payload and wrong props must throw InvalidDataException.
            byte[] bad = Convert.FromBase64String(LzmaTextB64);
            bad[0] = 250;
            bool threw = false;
            try { LzmaDecoder.DecodeToBytes(bad, expectedText.Length); }
            catch (InvalidDataException) { threw = true; }
            TestRunner.Assert(threw, "invalid props rejected");

            byte[] trunc = Convert.FromBase64String(LzmaTextB64);
            threw = false;
            try { LzmaDecoder.DecodeToBytes(trunc.AsSpan(0, 12), expectedText.Length); }
            catch (InvalidDataException) { threw = true; }
            TestRunner.Assert(threw, "truncated LZMA1 rejected");
        });

        TestRunner.Run("BsaIndex reads v2 containers (all 6 codecs, compressed TOC, dedup, StreamBytes=logicalLength, overlay)", () =>
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "BoscaliBsaV2_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                byte[] rawStore = Encoding.UTF8.GetBytes("store-payload-verbatim");
                byte[] rawDeflate = Encoding.UTF8.GetBytes(new string('A', 512) + "deflate-end");
                byte[] rawT16 = new byte[16 + 64];
                Encoding.ASCII.GetBytes("BSC3_HDR_1234567").CopyTo(rawT16, 0);
                for (int i = 0; i < 64; i++) rawT16[16 + i] = (byte)(i & 15);
                byte[] rawLzma = Encoding.UTF8.GetBytes(string.Concat(System.Linq.Enumerable.Repeat("Boscali Summer BSA v2 LZMA1 test payload! ", 40)));
                byte[] fakeUnity = Encoding.UTF8.GetBytes("UnityFS\0fake-unwrapped-bundle-content-for-bsa-v2-test!");
                byte[] fakeUnityDef = Encoding.UTF8.GetBytes("UnityFS\0fake-deflated-bundle-content-for-bsa-v2-test!!");

                byte[] pStore = rawStore;
                byte[] pDeflate = DeflateRaw(rawDeflate);
                byte[] pT16 = DeflateRaw(Transpose16(rawT16));
                byte[] pLzma = Convert.FromBase64String(LzmaTextB64);
                byte[] pUnityLzma = Convert.FromBase64String(LzmaTextB64);
                byte[] pUnityDef = DeflateRaw(fakeUnityDef);

                string bsaPath = Path.Combine(tempDir, "test_v2.bsa");
                WriteV2(bsaPath, compressToc: true,
                    ("a.store", 0, BsaIndex.CodecStore, rawStore.Length, rawStore, pStore),
                    ("b.deflate", 0, BsaIndex.CodecDeflate, rawDeflate.Length, rawDeflate, pDeflate),
                    ("c.t16", 0, BsaIndex.CodecT16Deflate, rawT16.Length, rawT16, pT16),
                    ("d.lzma", 0, BsaIndex.CodecLzma1, rawLzma.Length, rawLzma, pLzma),
                    ("e.dup", 0, BsaIndex.CodecLzma1, rawLzma.Length, rawLzma, pLzma),
                    ("f.unity_lzma", 1, BsaIndex.CodecUnityUnwrappedLzma1, 99999, rawLzma, pUnityLzma),
                    ("g.unity_def", 1, BsaIndex.CodecUnityUnwrappedDeflate, 77777, fakeUnityDef, pUnityDef));

                var warnings = new List<string>();
                using var index = new BsaIndex(keepStreamsOpen: true);
                index.Mount(tempDir, warnings.Add);
                TestRunner.AssertEqual(0, warnings.Count, "no warnings mounting v2 bsa");

                TestRunner.AssertEqual(Convert.ToBase64String(rawStore), Convert.ToBase64String(index.ReadBytes("a.store", 1024)), "store roundtrip");
                TestRunner.AssertEqual(Convert.ToBase64String(rawDeflate), Convert.ToBase64String(index.ReadBytes("b.deflate", 4096)), "deflate roundtrip");
                TestRunner.AssertEqual(Convert.ToBase64String(rawT16), Convert.ToBase64String(index.ReadBytes("c.t16", 1024)), "t16+deflate roundtrip");
                TestRunner.AssertEqual(Convert.ToBase64String(rawLzma), Convert.ToBase64String(index.ReadBytes("d.lzma", 4096)), "lzma1 roundtrip");
                TestRunner.AssertEqual(Convert.ToBase64String(rawLzma), Convert.ToBase64String(index.ReadBytes("e.dup", 4096)), "dedup lzma1 roundtrip");

                TestRunner.Assert(index.TryGet("d.lzma", out BsaIndex.Entry eLzma), "d.lzma present");
                TestRunner.Assert(index.TryGet("e.dup", out BsaIndex.Entry eDup), "e.dup present");
                TestRunner.AssertEqual(eLzma.Offset, eDup.Offset, "dedup shares payload offset");

                TestRunner.Assert(index.TryGet("f.unity_lzma", out BsaIndex.Entry eUL), "f.unity_lzma present");
                TestRunner.AssertEqual(99999L, eUL.Length, "logicalLength preserved for MapCatalog.StreamBytes");
                TestRunner.AssertEqual((long)rawLzma.Length, eUL.OutputLength, "outputLength matches decoded size");

                TestRunner.Assert(index.TryGet("g.unity_def", out BsaIndex.Entry eUD), "g.unity_def present");
                TestRunner.AssertEqual(77777L, eUD.Length, "logicalLength preserved for unity deflate");

                // BsaBundleCache materialization, cache hit, concurrency, and LRU eviction
                string cacheDir = Path.Combine(tempDir, "cache");
                string path1 = BsaBundleCache.Materialize(index, eUL, cacheDir, 1024 * 1024, warnings.Add);
                string path2 = BsaBundleCache.Materialize(index, eUD, cacheDir, 1024 * 1024, warnings.Add);
                TestRunner.Assert(path1 != null && File.Exists(path1), "unity lzma materialized");
                TestRunner.Assert(path2 != null && File.Exists(path2), "unity def materialized");
                TestRunner.AssertEqual(Convert.ToBase64String(rawLzma), Convert.ToBase64String(File.ReadAllBytes(path1)), "materialized lzma content");
                TestRunner.AssertEqual(Convert.ToBase64String(fakeUnityDef), Convert.ToBase64String(File.ReadAllBytes(path2)), "materialized deflate content");

                Parallel.For(0, 8, _ =>
                {
                    string hit = BsaBundleCache.Materialize(index, eUL, cacheDir, 1024 * 1024, warnings.Add);
                    TestRunner.AssertEqual(path1, hit, "concurrent cache hit");
                });

                // Force LRU eviction keeping path2 (newest)
                BsaBundleCache.Prune(cacheDir, path2, 10);
                TestRunner.Assert(!File.Exists(path1), "older cache file evicted");
                TestRunner.Assert(File.Exists(path2), "keepPath retained during LRU prune");

                // SHA-256 mismatch must fail ExtractEntryToFile and leave no partial file
                var badEntry = new BsaIndex.Entry(eUL.File, eUL.Offset, eUL.Length, eUL.Kind, eUL.Codec, eUL.StoredLength, eUL.OutputLength, new byte[32]);
                string badOut = Path.Combine(tempDir, "bad.unityfs");
                TestRunner.Assert(!index.ExtractEntryToFile(badEntry, badOut, verifySha256: true), "bad sha256 rejected");
                TestRunner.Assert(!File.Exists(badOut), "failed extract deletes partial file");

                // MountOverlay with v2 container
                string overlayPath = Path.Combine(tempDir, "Mod.dll");
                byte[] bsaBytes = File.ReadAllBytes(bsaPath);
                using (var fs = File.Create(overlayPath))
                {
                    fs.Write(new byte[80], 0, 80);
                    fs.Write(bsaBytes, 0, bsaBytes.Length);
                    fs.Write(BitConverter.GetBytes(80UL), 0, 8);
                    fs.Write(BitConverter.GetBytes((ulong)bsaBytes.Length), 0, 8);
                    fs.Write(Encoding.ASCII.GetBytes("BSAPACK1"), 0, 8);
                }
                using var ov = new BsaIndex();
                TestRunner.Assert(ov.MountOverlay(overlayPath, warnings.Add), "v2 BSAPACK1 overlay mounts");
                TestRunner.AssertEqual(Convert.ToBase64String(rawT16), Convert.ToBase64String(ov.ReadBytes("c.t16", 1024)), "overlay t16 decode");
                _ = fakeUnity;
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        });

        TestRunner.EndSuite();
    }

    private static byte[] DeflateRaw(byte[] raw)
    {
        using var ms = new MemoryStream();
        using (var ds = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true))
            ds.Write(raw, 0, raw.Length);
        return ms.ToArray();
    }

    private static byte[] Transpose16(byte[] raw)
    {
        var outBuf = new byte[raw.Length];
        Buffer.BlockCopy(raw, 0, outBuf, 0, 16);
        int planes = (raw.Length - 16) / 16;
        for (int p = 0; p < 16; p++)
            for (int i = 0; i < planes; i++)
                outBuf[16 + p * planes + i] = raw[16 + i * 16 + p];
        return outBuf;
    }

    private static void WriteV2(string path, bool compressToc, params (string Name, byte Kind, byte Codec, long Logical, byte[] Decoded, byte[] Stored)[] items)
    {
        using var data = new MemoryStream();
        data.Write(new byte[32], 0, 32);
        using var toc = new MemoryStream();
        var seen = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            byte[] sha = SHA256.HashData(item.Decoded);
            string key = item.Codec + ":" + item.Stored.Length + ":" + item.Decoded.Length + ":" + Convert.ToHexString(sha);
            if (!seen.TryGetValue(key, out long offset))
            {
                int align = item.Kind == 1 && item.Codec == 0 ? 16 : 4;
                while ((data.Position % align) != 0) data.WriteByte(0);
                offset = data.Position;
                data.Write(item.Stored, 0, item.Stored.Length);
                seen[key] = offset;
            }
            byte[] nameBytes = Encoding.UTF8.GetBytes(item.Name);
            toc.Write(BitConverter.GetBytes((ushort)(68 + nameBytes.Length)), 0, 2);
            toc.WriteByte(item.Kind);
            toc.WriteByte(item.Codec);
            toc.Write(BitConverter.GetBytes((ulong)offset), 0, 8);
            toc.Write(BitConverter.GetBytes((ulong)item.Logical), 0, 8);
            toc.Write(sha, 0, 32);
            toc.Write(BitConverter.GetBytes((ulong)item.Stored.Length), 0, 8);
            toc.Write(BitConverter.GetBytes((ulong)item.Decoded.Length), 0, 8);
            toc.Write(BitConverter.GetBytes((ushort)nameBytes.Length), 0, 2);
            toc.Write(nameBytes, 0, nameBytes.Length);
        }
        while ((data.Position & 15L) != 0) data.WriteByte(0);
        long tocOffset = data.Position;
        byte[] rawToc = toc.ToArray();
        byte[] storedToc = compressToc ? DeflateRaw(rawToc) : rawToc;
        uint tocUnpacked = compressToc ? (uint)rawToc.Length : 0u;
        data.Write(storedToc, 0, storedToc.Length);
        data.Position = 0;
        data.Write(Encoding.ASCII.GetBytes("BSA\0"), 0, 4);
        data.Write(BitConverter.GetBytes((ushort)2), 0, 2);
        data.Write(BitConverter.GetBytes((ushort)0), 0, 2);
        data.Write(BitConverter.GetBytes((ulong)tocOffset), 0, 8);
        data.Write(BitConverter.GetBytes((uint)storedToc.Length), 0, 4);
        data.Write(BitConverter.GetBytes((uint)items.Length), 0, 4);
        data.Write(BitConverter.GetBytes(tocUnpacked), 0, 4);
        data.Write(BitConverter.GetBytes(0u), 0, 4);
        File.WriteAllBytes(path, data.ToArray());
    }
}
