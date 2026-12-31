using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using BoscaliSummer.Core.Assets;
using BoscaliSummer.Core.Modules;

namespace BoscaliSummer.Tests.Suites;

internal static class ZeroStrainStreamingTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Zero-Strain Streaming (Bounded 16 MiB Pool, BsaBundleCache.MarkInactive, MenuReturnCleanup, Phase 3 Contracts)");

        TestRunner.Run("LzmaDecoder bounded 16 MiB pool reuses large buffers, guards double-return, trims on demand, and serves DecodeT16Deflate", () =>
        {
            LzmaDecoder.TrimPool();
            TestRunner.AssertEqual(0L, LzmaDecoder.PooledLargeBytes, "pool starts empty after TrimPool");

            // <= 1 MiB delegates to ArrayPool.Shared and never occupies the large-buffer slots.
            byte[] small = LzmaDecoder.RentBuffer(64 * 1024);
            TestRunner.Assert(small.Length >= 64 * 1024, "small buffer satisfies minLength");
            LzmaDecoder.ReturnBuffer(small);
            TestRunner.AssertEqual(0L, LzmaDecoder.PooledLargeBytes, "small buffer not stored in large slots");

            // > 1 MiB and <= 16 MiB is retained in the 2-slot pool and reused by reference.
            const int twoMib = 2 * 1024 * 1024;
            const int fourMib = 4 * 1024 * 1024;
            byte[] bigA = LzmaDecoder.RentBuffer(twoMib);
            TestRunner.Assert(bigA.Length >= twoMib, "bigA length");
            LzmaDecoder.ReturnBuffer(bigA);
            TestRunner.Assert(LzmaDecoder.PooledLargeBytes >= twoMib, "bigA retained in pool");

            // Double-return of the exact same buffer must be a no-op (no slot duplication).
            long afterFirstReturn = LzmaDecoder.PooledLargeBytes;
            LzmaDecoder.ReturnBuffer(bigA);
            TestRunner.AssertEqual(afterFirstReturn, LzmaDecoder.PooledLargeBytes, "double-return ignored");

            byte[] bigAReused = LzmaDecoder.RentBuffer(twoMib);
            TestRunner.Assert(ReferenceEquals(bigA, bigAReused), "reused exact pooled reference");

            // Two simultaneous large rentals fill both slots on return.
            byte[] bigB = LzmaDecoder.RentBuffer(fourMib);
            LzmaDecoder.ReturnBuffer(bigAReused);
            LzmaDecoder.ReturnBuffer(bigB);
            TestRunner.Assert(LzmaDecoder.PooledLargeBytes >= twoMib + fourMib, "both pool slots populated");

            // Over MaxPooledBufferBytes (> 16 MiB) is allocated but never retained in the pool.
            LzmaDecoder.TrimPool();
            TestRunner.AssertEqual(0L, LzmaDecoder.PooledLargeBytes, "TrimPool clears both slots");
            byte[] oversize = LzmaDecoder.RentBuffer(LzmaDecoder.MaxPooledBufferBytes + 1);
            LzmaDecoder.ReturnBuffer(oversize);
            TestRunner.AssertEqual(0L, LzmaDecoder.PooledLargeBytes, "oversize buffer not retained");

            // Verify BsaIndex.DecodeT16Deflate roundtrips a > 1 MiB BSC3 payload cleanly using the bounded pool.
            string tempDir = Path.Combine(Path.GetTempPath(), "BoscaliT16Pool_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                const int planes = 80 * 1024; // 1.25 MiB + 16 B (> 1 MiB LOH threshold)
                byte[] rawT16 = new byte[16 + planes * 16];
                Encoding.ASCII.GetBytes("BSC3_POOL_TEST!!").CopyTo(rawT16, 0);
                for (int i = 0; i < planes * 16; i++)
                    rawT16[16 + i] = (byte)((i * 31 + (i >> 4)) & 0xFF);

                byte[] storedT16 = DeflateRaw(Transpose16(rawT16));
                WriteSingleV2(Path.Combine(tempDir, "t16.bsa"), "Mod.big.body_b", 0, BsaIndex.CodecT16Deflate, rawT16, storedT16);

                var warnings = new List<string>();
                using var index = new BsaIndex();
                index.Mount(tempDir, warnings.Add);
                TestRunner.AssertEqual(0, warnings.Count, "t16 mount warnings");
                byte[] decoded = index.ReadBytes("Mod.big.body_b", rawT16.Length + 64);
                TestRunner.Assert(decoded != null && decoded.Length == rawT16.Length, "t16 decoded length");
                TestRunner.AssertEqual(
                    Convert.ToHexString(SHA256.HashData(rawT16)),
                    Convert.ToHexString(SHA256.HashData(decoded)),
                    "t16 large payload sha256 match");
                TestRunner.Assert(LzmaDecoder.PooledLargeBytes >= rawT16.Length, "DecodeT16Deflate returned buffer to bounded pool");
            }
            finally
            {
                LzmaDecoder.TrimPool();
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
            TestRunner.AssertEqual(0L, LzmaDecoder.PooledLargeBytes, "TrimPool leaves zero retained bytes");
        });

        TestRunner.Run("BsaBundleCache.MarkInactive enables LRU eviction under skipActive=true and canonicalizes paths", () =>
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "BoscaliCacheActive_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            string path1 = null;
            string path2 = null;
            try
            {
                byte[] u1 = Encoding.UTF8.GetBytes("UnityFS\0first-cached-bundle-payload-for-mark-inactive-test!");
                byte[] u2 = Encoding.UTF8.GetBytes("UnityFS\0second-cached-bundle-payload-for-mark-inactive-test!!");
                string bsaPath = Path.Combine(tempDir, "cache_test.bsa");
                WritePairV2(bsaPath,
                    ("Mod.u1.bundle", 1, BsaIndex.CodecUnityUnwrappedDeflate, u1, DeflateRaw(u1)),
                    ("Mod.u2.bundle", 1, BsaIndex.CodecUnityUnwrappedDeflate, u2, DeflateRaw(u2)));

                var warnings = new List<string>();
                using var index = new BsaIndex();
                index.Mount(tempDir, warnings.Add);
                TestRunner.Assert(index.TryGet("Mod.u1.bundle", out BsaIndex.Entry e1), "u1 found");
                TestRunner.Assert(index.TryGet("Mod.u2.bundle", out BsaIndex.Entry e2), "u2 found");

                string cacheDir = Path.Combine(tempDir, "cache");
                path1 = BsaBundleCache.Materialize(index, e1, cacheDir, 1024 * 1024, warnings.Add);
                path2 = BsaBundleCache.Materialize(index, e2, cacheDir, 1024 * 1024, warnings.Add);
                TestRunner.Assert(path1 != null && path2 != null, "both bundles materialized");
                TestRunner.Assert(BsaBundleCache.IsActive(path1), "path1 active after materialize");
                TestRunner.Assert(BsaBundleCache.IsActive(path1.Replace('\\', '/')), "canonical slash match in IsActive");

                // While path1 is active, skipActive:true must protect it from LRU eviction.
                BsaBundleCache.Prune(cacheDir, path2, 10, warnings.Add, skipActive: true);
                TestRunner.Assert(File.Exists(path1), "active path1 protected under skipActive=true");

                // MarkInactive unblocks eviction cleanly.
                BsaBundleCache.MarkInactive(path1.Replace('\\', '/'));
                TestRunner.Assert(!BsaBundleCache.IsActive(path1), "path1 inactive after MarkInactive");
                BsaBundleCache.Prune(cacheDir, path2, 10, warnings.Add, skipActive: true);
                TestRunner.Assert(!File.Exists(path1), "inactive path1 evicted under skipActive=true");
                TestRunner.Assert(File.Exists(path2), "keepPath path2 preserved");
            }
            finally
            {
                BsaBundleCache.MarkInactive(path1);
                BsaBundleCache.MarkInactive(path2);
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        });

        TestRunner.Run("MenuReturnCleanup enforces Main Menu guard, deterministic (order, seq) execution, exception isolation, and re-entrancy guard", () =>
        {
            MenuReturnCleanup.Clear();
            MenuReturnCleanup.Configure(null, null);
            try
            {
                var log = new List<string>();
                int unloadCalls = 0;

                MenuReturnCleanup.Register("late.trim", () => log.Add("90"), order: 90);
                MenuReturnCleanup.Register("mid.b", () => log.Add("50b"), order: 50);
                MenuReturnCleanup.Register("early.pilot", () => log.Add("10"), order: 10);
                MenuReturnCleanup.Register("mid.a", () => log.Add("50a"), order: 50);
                TestRunner.AssertEqual(4, MenuReturnCleanup.RegisteredCount, "4 registered owners");

                // Re-registering same ownerId replaces in place (moves to newer sequence).
                MenuReturnCleanup.Register("mid.b", () => log.Add("50b-replaced"), order: 50);
                TestRunner.AssertEqual(4, MenuReturnCleanup.RegisteredCount, "replace preserves count");

                // Outside Main Menu (active match or Encyclopedia): must be a complete no-op.
                bool ranInMatch = MenuReturnCleanup.RunIfAtMainMenu(() => false, () => unloadCalls++);
                TestRunner.Assert(!ranInMatch, "blocked when not at Main Menu");
                TestRunner.AssertEqual(0, log.Count, "zero callbacks outside Menu");
                TestRunner.AssertEqual(0, unloadCalls, "zero UnloadUnusedAssets outside Menu");

                // At Main Menu: executes strictly in (order, seq) order, followed by single UnloadUnusedAssets.
                bool ranAtMenu = MenuReturnCleanup.RunIfAtMainMenu(() => true, () => unloadCalls++);
                TestRunner.Assert(ranAtMenu, "ran at Main Menu");
                TestRunner.AssertEqual("10,50a,50b-replaced,90", string.Join(",", log), "deterministic (order, seq) ordering");
                TestRunner.AssertEqual(1, unloadCalls, "single UnloadUnusedAssets sweep");

                // Exception isolation + re-entrancy guard.
                log.Clear();
                unloadCalls = 0;
                bool nestedRan = true;
                MenuReturnCleanup.Register("early.boom", () => throw new InvalidOperationException("synthetic boom"), order: 5);
                MenuReturnCleanup.Register("mid.reenter", () =>
                {
                    nestedRan = MenuReturnCleanup.RunIfAtMainMenu(() => true, () => unloadCalls++);
                    log.Add("reenter-checked");
                }, order: 40);

                bool ranWithFault = MenuReturnCleanup.RunIfAtMainMenu(() => true, () => unloadCalls++);
                TestRunner.Assert(ranWithFault, "run completes despite throwing callback");
                TestRunner.Assert(!nestedRan, "re-entrant RunIfAtMainMenu blocked");
                TestRunner.Assert(log.Contains("10") && log.Contains("reenter-checked") && log.Contains("90"), "subsequent callbacks still ran");
                TestRunner.AssertEqual(1, unloadCalls, "UnloadUnusedAssets still ran once");

                // Configured defaults + Unregister.
                log.Clear();
                unloadCalls = 0;
                MenuReturnCleanup.Unregister("early.boom");
                MenuReturnCleanup.Unregister("mid.reenter");
                MenuReturnCleanup.Unregister("early.pilot");
                MenuReturnCleanup.Configure(() => true, () => unloadCalls++);
                TestRunner.Assert(MenuReturnCleanup.RunIfAtMainMenu(), "configured RunIfAtMainMenu runs");
                TestRunner.Assert(!log.Contains("10") && log.Contains("90"), "unregistered owner skipped");
                TestRunner.AssertEqual(1, unloadCalls, "configured unload sweep ran");
            }
            finally
            {
                MenuReturnCleanup.Clear();
                MenuReturnCleanup.Configure(null, null);
            }
        });

        TestRunner.Run("Phase 3 zero-strain source contracts remain wired across Core, World, Mission, Support, Theater, and Aircraft", () =>
        {
            string repoRoot = FindRepoRoot();

            // P3-B Core contracts
            string assetStoreSrc = File.ReadAllText(Path.Combine(repoRoot, "src", "Core", "Effects", "AssetStore.cs"));
            TestRunner.Assert(assetStoreSrc.Contains("MaterializeBundleAsync("), "AssetStore exposes MaterializeBundleAsync");
            TestRunner.Assert(assetStoreSrc.Contains("UnloadBundle("), "AssetStore exposes sync UnloadBundle");
            TestRunner.Assert(assetStoreSrc.Contains("UnloadBundleAsync("), "AssetStore exposes UnloadBundleAsync");
            TestRunner.Assert(assetStoreSrc.Contains("WaitPendingUnloadAsync("), "AssetStore exposes WaitPendingUnloadAsync");
            TestRunner.Assert(assetStoreSrc.Contains("BsaBundleCache.MarkInactive"), "AssetStore marks bundles inactive on unload");
            TestRunner.Assert(!assetStoreSrc.Contains("using BepInEx"), "AssetStore remains BepInEx-free");

            string profileModSrc = File.ReadAllText(Path.Combine(repoRoot, "src", "Core", "Modules", "MissionProfileModule.cs"));
            TestRunner.Assert(profileModSrc.Contains("GameState.Menu"), "MenuReturnCleanup guards GameState.Menu (not Encyclopedia)");
            TestRunner.Assert(profileModSrc.Contains("LzmaDecoder.TrimPool"), "MissionProfileModule registers LzmaDecoder.TrimPool");
            TestRunner.Assert(profileModSrc.Contains("PilotAssets.Release"), "MissionProfileModule registers PilotAssets.Release");

            string burnScarSrc = File.ReadAllText(Path.Combine(repoRoot, "src", "Core", "Effects", "Fire", "BurnScarPool.cs"));
            TestRunner.Assert(burnScarSrc.Contains("AssetStore.ReleaseBundle(ForestResource, true)"), "BurnScarPool releases with unloadAllLoadedObjects=true");

            string pluginSrc = File.ReadAllText(Path.Combine(repoRoot, "src", "Plugin.cs"));
            TestRunner.Assert(pluginSrc.Contains("BoscaliSummer.bsa"), "Plugin.cs missing-asset diagnostic mentions BoscaliSummer.bsa");

            // P3-E World/Mission/Support/Theater contracts
            string mapCatalogSrc = File.ReadAllText(Path.Combine(repoRoot, "src", "Features", "World", "Runtime", "MapCatalog.cs"));
            TestRunner.Assert(mapCatalogSrc.Contains("WaitPendingUnloadAsync("), "MapCatalog awaits pending unload");
            TestRunner.Assert(mapCatalogSrc.Contains("MaterializeBundleAsync("), "MapCatalog uses MaterializeBundleAsync");
            TestRunner.Assert(mapCatalogSrc.Contains("LoadFromFileAsync("), "MapCatalog uses AssetBundle.LoadFromFileAsync");
            TestRunner.Assert(mapCatalogSrc.Contains("UnloadBundleAsync("), "MapCatalog unloads via UnloadBundleAsync");

            foreach (string rel in new[]
            {
                Path.Combine("src", "Features", "World", "Runtime", "MapsUnit.cs"),
                Path.Combine("src", "Features", "World", "Runtime", "WeatherUnit.cs"),
                Path.Combine("src", "Features", "Mission", "Runtime", "SpooktoberUnit.cs"),
                Path.Combine("src", "Features", "Support", "SupportModule.cs"),
                Path.Combine("src", "Features", "Theater", "Runtime", "TrenchesUnit.cs"),
            })
            {
                string txt = File.ReadAllText(Path.Combine(repoRoot, rel));
                TestRunner.Assert(txt.Contains("MenuReturnCleanup.Register(") && txt.Contains("MenuReturnCleanup.Unregister("),
                    rel + " registers and unregisters MenuReturnCleanup");
            }

            string mapAuxSrc = File.ReadAllText(Path.Combine(repoRoot, "src", "Features", "World", "Runtime", "MapCatalogAux.cs"));
            string mapTerrainSrc = File.ReadAllText(Path.Combine(repoRoot, "src", "Features", "World", "Runtime", "MapTerrain.cs"));
            TestRunner.Assert(mapAuxSrc.Contains("AssetStore.UnloadBundle("), "MapCatalogAux uses AssetStore.UnloadBundle");
            TestRunner.Assert(mapTerrainSrc.Contains("AssetStore.UnloadBundle("), "MapTerrain uses AssetStore.UnloadBundle");

            // P3-F Aircraft lazy clothing, GroundArt, AirframeInternals, Nightjar single-read, Sa74/Cloak menu cleanup
            string airUnitSrc = File.ReadAllText(Path.Combine(repoRoot, "src", "Features", "Aircraft", "Runtime", "AirframeCatalogueUnit.cs"));
            TestRunner.Assert(airUnitSrc.Contains("\"aircraft.pilot-clothing\"") && airUnitSrc.Contains("order: 10"),
                "AirframeCatalogueUnit registers pilot clothing cleanup at order 10 (before PilotAssets.Release at 50)");
            TestRunner.Assert(airUnitSrc.Contains("GroundArt.ReleaseTextures"), "AirframeCatalogueUnit registers GroundArt.ReleaseTextures");
            TestRunner.Assert(airUnitSrc.Contains("AirframeInternals.ReleaseLoadedMaps"), "AirframeCatalogueUnit registers AirframeInternals.ReleaseLoadedMaps");
            TestRunner.Assert(airUnitSrc.Contains("ReleaseAllInternalsBundles"), "AirframeCatalogueUnit releases tracked internals bundles on shutdown");

            string groundArtSrc = File.ReadAllText(Path.Combine(repoRoot, "src", "Features", "Aircraft", "Presentation", "GroundArt.cs"));
            TestRunner.Assert(groundArtSrc.Contains("LazyGroundTextureBinder"), "GroundArt defines LazyGroundTextureBinder");
            TestRunner.Assert(groundArtSrc.Contains("ReleaseTextures(") && groundArtSrc.Contains("EnsureTextures("), "GroundArt supports lazy EnsureTextures/ReleaseTextures");

            string internalsSrc = File.ReadAllText(Path.Combine(repoRoot, "src", "Features", "Aircraft", "Presentation", "AirframeInternals.cs"));
            TestRunner.Assert(internalsSrc.Contains("BindLazyMap(") && internalsSrc.Contains("ReleaseLoadedMaps("), "AirframeInternals supports lazy map binding and menu eviction");
            TestRunner.Assert(internalsSrc.Contains("Resources.UnloadAsset("), "AirframeInternals unloads tracked textures on menu return");

            string nightjarSrc = File.ReadAllText(Path.Combine(repoRoot, "src", "Features", "Aircraft", "Presentation", "NightjarVisuals.cs"));
            TestRunner.Assert(nightjarSrc.Contains("PackProblem(out byte[]"), "NightjarVisuals avoids duplicate AssetStore.Bytes read");

            foreach (string rel in new[]
            {
                Path.Combine("src", "Features", "Aircraft", "Runtime", "NightjarAndGigaflyUnit.cs"),
                Path.Combine("src", "Features", "Aircraft", "Runtime", "VanguardArsenalUnit.cs"),
            })
            {
                string txt = File.ReadAllText(Path.Combine(repoRoot, rel));
                TestRunner.Assert(txt.Contains("MenuReturnCleanup.Register(") && txt.Contains("MenuReturnCleanup.Unregister("),
                    rel + " registers and unregisters MenuReturnCleanup");
            }
        });

        TestRunner.EndSuite();
    }

    private static string FindRepoRoot()
    {
        for (string dir = AppContext.BaseDirectory; !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
            if (File.Exists(Path.Combine(dir, "BoscaliSummer.csproj")))
                return dir;
        throw new DirectoryNotFoundException("BoscaliSummer.csproj not found above " + AppContext.BaseDirectory);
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

    private static void WriteSingleV2(string path, string name, byte kind, byte codec, byte[] decoded, byte[] stored) =>
        WritePairV2(path, (name, kind, codec, decoded, stored));

    private static void WritePairV2(string path, params (string Name, byte Kind, byte Codec, byte[] Decoded, byte[] Stored)[] items)
    {
        using var data = new MemoryStream();
        data.Write(new byte[32], 0, 32);
        using var toc = new MemoryStream();
        foreach (var item in items)
        {
            byte[] sha = SHA256.HashData(item.Decoded);
            int align = item.Kind == 1 && item.Codec == 0 ? 4096 : 4;
            while ((data.Position % align) != 0) data.WriteByte(0);
            long offset = data.Position;
            data.Write(item.Stored, 0, item.Stored.Length);

            byte[] nameBytes = Encoding.UTF8.GetBytes(item.Name);
            toc.Write(BitConverter.GetBytes((ushort)(68 + nameBytes.Length)), 0, 2);
            toc.WriteByte(item.Kind);
            toc.WriteByte(item.Codec);
            toc.Write(BitConverter.GetBytes((ulong)offset), 0, 8);
            toc.Write(BitConverter.GetBytes((ulong)item.Decoded.Length), 0, 8);
            toc.Write(sha, 0, 32);
            toc.Write(BitConverter.GetBytes((ulong)item.Stored.Length), 0, 8);
            toc.Write(BitConverter.GetBytes((ulong)item.Decoded.Length), 0, 8);
            toc.Write(BitConverter.GetBytes((ushort)nameBytes.Length), 0, 2);
            toc.Write(nameBytes, 0, nameBytes.Length);
        }
        while ((data.Position & 15L) != 0) data.WriteByte(0);
        long tocOffset = data.Position;
        byte[] rawToc = toc.ToArray();
        data.Write(rawToc, 0, rawToc.Length);
        data.Position = 0;
        data.Write(Encoding.ASCII.GetBytes("BSA\0"), 0, 4);
        data.Write(BitConverter.GetBytes((ushort)2), 0, 2);
        data.Write(BitConverter.GetBytes((ushort)0), 0, 2);
        data.Write(BitConverter.GetBytes((ulong)tocOffset), 0, 8);
        data.Write(BitConverter.GetBytes((uint)rawToc.Length), 0, 4);
        data.Write(BitConverter.GetBytes((uint)items.Length), 0, 4);
        data.Write(BitConverter.GetBytes(0u), 0, 4);
        data.Write(BitConverter.GetBytes(0u), 0, 4);
        File.WriteAllBytes(path, data.ToArray());
    }
}
