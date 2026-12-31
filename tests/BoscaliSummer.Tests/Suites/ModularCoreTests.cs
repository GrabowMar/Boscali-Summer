using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using BepInEx.Configuration;
using BepInEx.Logging;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Assets;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Core.Settings;
using BoscaliSummer.Core.Ui;
using UnityEngine;

namespace BoscaliSummer.Tests.Suites;

internal static class ModularCoreTests
{
    private sealed class DynamicExtension : BoscaliExtension
    {
        private readonly string id;
        private readonly string displayName;
        private readonly bool clientOnly;
        private readonly Func<bool> available;
        private readonly Action onIsAvailable;
        private ConfigEntry<bool> setting;

        public int ConfigureCalls { get; private set; }
        public int InstallCalls { get; private set; }
        public int RollbackCalls { get; private set; }
        public bool SawOverlayAtIsAvailable { get; private set; }
        public bool SawOverlayAtInstall { get; private set; }

        public DynamicExtension(
            string id,
            string displayName,
            bool clientOnly = false,
            Func<bool> available = null,
            Action onIsAvailable = null)
        {
            this.id = id;
            this.displayName = displayName;
            this.clientOnly = clientOnly;
            this.available = available;
            this.onIsAvailable = onIsAvailable;
        }

        public override string Id => id;
        public override string DisplayName => displayName;
        public override bool ClientOnly => clientOnly;

        protected override void ConfigureSettings(SettingsRegistry settings)
        {
            ConfigureCalls++;
            setting = settings.File.Bind("ModularTest", id + "_Flag", true, "dynamic modular test setting");
        }

        protected override bool IsEnabled(SettingsRegistry settings)
        {
            SawOverlayAtIsAvailable = AssetStore.MountedOverlays.Count > 0;
            onIsAvailable?.Invoke();
            return (setting == null || setting.Value) && (available == null || available());
        }

        public override void Install(ModuleContext ctx)
        {
            InstallCalls++;
            SawOverlayAtInstall = AssetStore.MountedOverlays.Count > 0;
            ctx.OnTeardown(() => RollbackCalls++);
        }
    }

    public static void Run()
    {
        TestRunner.BeginSuite("Modular Core (BoscaliCore Dynamic Registration, Late Availability, Multi-Overlay BsaIndex, Seam Contracts)");

        TestRunner.Run("Core boots standalone with 0 features, registers single & batch extensions dynamically, deduplicates IDs, and honors MissionProfile", () =>
        {
            string cfgPath = Path.Combine(Path.GetTempPath(), "boscali_modular_core_" + Guid.NewGuid().ToString("N") + ".cfg");
            bool savedBatch = Application.isBatchMode;
            BoscaliMod mod = null;
            try
            {
                Application.isBatchMode = false;
                AssetStore.MountedOverlays.Clear();
                MissionProfile.SetDisabled(null);

                var config = new ConfigFile(cfgPath, true);
                var settings = new SettingsRegistry(config);
                settings.Core.MissionDisabledModules.Value = "";
                var log = new ManualLogSource("ModularCoreTest");
                var warnings = new List<string>();
                log.LogEvent += (_, e) =>
                {
                    if ((e.Level & LogLevel.Warning) != 0) warnings.Add(e.Data?.ToString() ?? string.Empty);
                };

                // 1. Core-only boot with deferReport: true
                mod = BoscaliMod.Start(log, settings, compose: null, deferReport: true);
                BoscaliCore.Bind(mod, log);
                TestRunner.AssertEqual(0, MissionPrompt.LastCreated.Offered.Length, "Core-only boot offers 0 feature extensions");
                TestRunner.AssertEqual(0, SettingsMfdPanel.LastCreated.Systems.Length, "Core-only SettingsMfdPanel lists 0 systems");

                // 2. Single dynamic registration mounts overlay BEFORE IsAvailable/Install and updates Offered
                var alpha = new DynamicExtension("wing", "Wing Command");
                bool regAlpha = BoscaliCore.RegisterExtension(typeof(ModularCoreTests).Assembly, alpha, Plugin.PluginVersion);
                TestRunner.Assert(regAlpha, "RegisterExtension returns true for new module");
                TestRunner.Assert(alpha.SawOverlayAtIsAvailable, "overlay mounted before IsAvailable()");
                TestRunner.Assert(alpha.SawOverlayAtInstall, "overlay mounted before Install()");
                TestRunner.AssertEqual(1, alpha.ConfigureCalls, "ConfigureSettings ran once");
                TestRunner.AssertEqual(1, alpha.InstallCalls, "alpha installed once");
                TestRunner.Assert(MissionPrompt.LastCreated.Offered.Any(m => m.Id == "wing"), "MissionPrompt.Offered updated");
                TestRunner.Assert(SettingsMfdPanel.LastCreated.Systems.Any(m => m.Id == "wing"), "SettingsMfdPanel.Systems updated");

                // 3. Duplicate ID rejected cleanly
                var alphaDup = new DynamicExtension("wing", "Wing Duplicate");
                bool regDup = BoscaliCore.RegisterExtension(typeof(ModularCoreTests).Assembly, alphaDup, Plugin.PluginVersion);
                TestRunner.Assert(!regDup, "duplicate extension Id returns false");
                TestRunner.AssertEqual(0, alphaDup.InstallCalls, "duplicate extension never installed");

                // 4. Batch multi-feature registration (like BoscaliSummer.Systems / Maps)
                var beta = new DynamicExtension("support", "Support");
                var gamma = new DynamicExtension("radio", "Radio");
                int batchCount = BoscaliCore.RegisterExtensions(
                    typeof(ModularCoreTests).Assembly,
                    new FeatureModule[] { beta, gamma, alphaDup },
                    Plugin.PluginVersion);
                TestRunner.AssertEqual(2, batchCount, "batch registration accepted 2 unique extensions and skipped 1 duplicate");
                TestRunner.AssertEqual(1, beta.InstallCalls, "beta installed");
                TestRunner.AssertEqual(1, gamma.InstallCalls, "gamma installed");
                TestRunner.Assert(config.SaveOnConfigSet, "SaveOnConfigSet restored after deferred config save");
                TestRunner.AssertEqual(3, MissionPrompt.LastCreated.Offered.Length, "all 3 registered modules offered");
                TestRunner.AssertEqual(3, SettingsMfdPanel.LastCreated.Systems.Length, "all 3 registered modules in SettingsMfdPanel");

                // 5. MissionProfile toggle rolls back & reloads dynamically registered modules
                MissionProfile.SetDisabled(new[] { "wing" });
                TestRunner.AssertEqual(1, alpha.RollbackCalls, "MissionProfile disabled dynamically registered wing");
                TestRunner.AssertEqual(0, beta.RollbackCalls, "unaffected support stays installed");
                MissionProfile.SetDisabled(null);
                TestRunner.AssertEqual(2, alpha.InstallCalls, "re-enabling reloads dynamically registered wing");

                // 6. FinalizeModularStartup is idempotent
                mod.FinalizeModularStartup();
                mod.FinalizeModularStartup();

                // 7. Version mismatch emits warning without blocking load
                int warnBefore = warnings.Count;
                var delta = new DynamicExtension("command", "Command");
                TestRunner.Assert(BoscaliCore.RegisterExtension(typeof(ModularCoreTests).Assembly, delta, "9.9.9.9"), "version mismatch still registers");
                TestRunner.Assert(warnings.Count > warnBefore && warnings.Any(w => w.Contains("9.9.9.9", StringComparison.Ordinal)),
                    "version mismatch logs warning");

                // 8. Batch mode skips ClientOnly dynamic registrations
                Application.isBatchMode = true;
                var clientMod = new DynamicExtension("cockpit", "Cockpit", clientOnly: true);
                TestRunner.Assert(!BoscaliCore.RegisterExtension(typeof(ModularCoreTests).Assembly, clientMod, Plugin.PluginVersion),
                    "ClientOnly module skipped in batch mode");
                TestRunner.AssertEqual(0, clientMod.InstallCalls, "ClientOnly module never installed in batch mode");
                Application.isBatchMode = false;

                // 9. Unbind prevents post-shutdown registration
                BoscaliCore.Unbind(mod);
                var afterUnbind = new DynamicExtension("world", "World");
                TestRunner.Assert(!BoscaliCore.RegisterExtension(typeof(ModularCoreTests).Assembly, afterUnbind, Plugin.PluginVersion),
                    "RegisterExtension returns false after Unbind");
                TestRunner.AssertEqual(0, afterUnbind.InstallCalls, "unregistered module not installed after Unbind");
            }
            finally
            {
                Application.isBatchMode = savedBatch;
                if (mod != null)
                {
                    BoscaliCore.Unbind(mod);
                    mod.Dispose();
                }
                AssetStore.MountedOverlays.Clear();
                MissionProfile.SetDisabled(null);
                if (File.Exists(cfgPath)) File.Delete(cfgPath);
            }
        });

        TestRunner.Run("Late pack mount via BoscaliCore.RegisterPack reconciles previously unavailable extensions", () =>
        {
            string cfgPath = Path.Combine(Path.GetTempPath(), "boscali_modular_late_" + Guid.NewGuid().ToString("N") + ".cfg");
            bool savedBatch = Application.isBatchMode;
            BoscaliMod mod = null;
            try
            {
                Application.isBatchMode = false;
                AssetStore.MountedOverlays.Clear();
                MissionProfile.SetDisabled(null);

                var config = new ConfigFile(cfgPath, true);
                var settings = new SettingsRegistry(config);
                settings.Core.MissionDisabledModules.Value = "";
                var log = new ManualLogSource("LatePackTest");

                mod = BoscaliMod.Start(log, settings, compose: null, deferReport: true);
                BoscaliCore.Bind(mod, log);

                bool packPresent = false;
                var gated = new DynamicExtension("aircraft", "Aircraft", available: () => packPresent);
                TestRunner.Assert(!BoscaliCore.RegisterExtension(typeof(ModularCoreTests).Assembly, gated, Plugin.PluginVersion),
                    "unavailable extension queued rather than accepted immediately");
                TestRunner.AssertEqual(0, gated.InstallCalls, "unavailable extension not installed before pack arrives");
                TestRunner.AssertEqual(0, MissionPrompt.LastCreated.Offered.Length, "unavailable extension not offered yet");

                // Late data-pack mounts -> RegisterPack triggers ReconcileLateAvailability()
                packPresent = true;
                BoscaliCore.RegisterPack(typeof(ModularCoreTests).Assembly, Plugin.PluginVersion);
                TestRunner.AssertEqual(1, gated.InstallCalls, "late pack mount reconciles and installs queued extension");
                TestRunner.Assert(MissionPrompt.LastCreated.Offered.Any(m => m.Id == "aircraft"), "reconciled extension added to Offered");
                TestRunner.Assert(SettingsMfdPanel.LastCreated.Systems.Any(m => m.Id == "aircraft"), "reconciled extension added to SettingsMfdPanel");

                // Calling RegisterPack again is a no-op (does not double-install)
                BoscaliCore.RegisterPack(typeof(ModularCoreTests).Assembly, Plugin.PluginVersion);
                TestRunner.AssertEqual(1, gated.InstallCalls, "second RegisterPack does not re-install already reconciled extension");
            }
            finally
            {
                Application.isBatchMode = savedBatch;
                if (mod != null)
                {
                    BoscaliCore.Unbind(mod);
                    mod.Dispose();
                }
                AssetStore.MountedOverlays.Clear();
                MissionProfile.SetDisabled(null);
                if (File.Exists(cfgPath)) File.Delete(cfgPath);
            }
        });

        TestRunner.Run("BsaIndex multi-overlay mounting deduplicates canonical paths, resolves duplicate names first-wins, and yields load-order-independent Stamp", () =>
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "BoscaliMultiOverlay_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                byte[] coreData = Encoding.UTF8.GetBytes("core-ui-payload");
                byte[] sysData = Encoding.UTF8.GetBytes(new string('S', 512) + "-systems-payload");
                byte[] airData = Encoding.UTF8.GetBytes("aircraft-wing-payload");
                byte[] dupOverride = Encoding.UTF8.GetBytes("duplicate-should-be-ignored");

                string dllA = Path.Combine(tempDir, "BoscaliSummer.Core.dll");
                string dllB = Path.Combine(tempDir, "BoscaliSummer.Systems.dll");
                string dllC = Path.Combine(tempDir, "BoscaliSummer.Aircraft.dll");

                WriteOverlaidDllV1(dllA, ("Boscali.Core.Ui", 0, coreData), ("Boscali.Shared.Dup", 0, coreData));
                WriteOverlaidDllV2(dllB, ("Boscali.Systems.Hud", 0, BsaIndex.CodecDeflate, sysData, DeflateRaw(sysData)),
                    ("Boscali.Shared.Dup", 0, BsaIndex.CodecStore, dupOverride, dupOverride));
                WriteOverlaidDllV2(dllC, ("Boscali.Air.Wing", 1, BsaIndex.CodecDeflate, airData, DeflateRaw(airData)));

                var warn1 = new List<string>();
                using var idx1 = new BsaIndex(keepStreamsOpen: false);
                TestRunner.Assert(idx1.MountOverlay(dllA, warn1.Add), "mount dllA");
                TestRunner.Assert(idx1.MountOverlay(dllB, warn1.Add), "mount dllB");
                TestRunner.Assert(idx1.MountOverlay(dllC, warn1.Add), "mount dllC");
                TestRunner.AssertEqual(3, idx1.Containers, "3 distinct overlays mounted");
                TestRunner.AssertEqual(1, warn1.Count, "1 duplicate-entry warning across dllA/dllB");

                // Canonical-path dedup (same file via .. segment and different casing)
                string aliasA = Path.Combine(tempDir, ".", Path.GetFileName(dllA).ToLowerInvariant());
                TestRunner.Assert(idx1.MountOverlay(aliasA, warn1.Add), "repeat MountOverlay returns true idempotently");
                TestRunner.AssertEqual(3, idx1.Containers, "repeat MountOverlay does not increment Containers");
                TestRunner.AssertEqual(1, warn1.Count, "repeat MountOverlay emits no extra duplicate warning");

                TestRunner.AssertEqual(Convert.ToBase64String(coreData), Convert.ToBase64String(idx1.ReadBytes("Boscali.Core.Ui", 4096)), "dllA entry");
                TestRunner.AssertEqual(Convert.ToBase64String(sysData), Convert.ToBase64String(idx1.ReadBytes("Boscali.Systems.Hud", 4096)), "dllB v2 deflate entry");
                TestRunner.AssertEqual(Convert.ToBase64String(airData), Convert.ToBase64String(idx1.ReadBytes("Boscali.Air.Wing", 4096)), "dllC v2 bundle entry");
                TestRunner.AssertEqual(Convert.ToBase64String(coreData), Convert.ToBase64String(idx1.ReadBytes("Boscali.Shared.Dup", 4096)), "first-mounted wins on duplicate");

                // Stream extract with SHA-256 verification
                TestRunner.Assert(idx1.TryGet("Boscali.Systems.Hud", out BsaIndex.Entry sysEntry), "TryGet dllB entry");
                string extracted = Path.Combine(tempDir, "extracted.bin");
                TestRunner.Assert(idx1.ExtractEntryToFile(sysEntry, extracted, verifySha256: true), "ExtractEntryToFile succeeds with valid sha256");
                TestRunner.AssertEqual(Convert.ToBase64String(sysData), Convert.ToBase64String(File.ReadAllBytes(extracted)), "extracted bytes match");

                // Load-order-independent Stamp
                var warn2 = new List<string>();
                using var idx2 = new BsaIndex(keepStreamsOpen: false);
                TestRunner.Assert(idx2.MountOverlay(dllC, warn2.Add), "reverse mount dllC");
                TestRunner.Assert(idx2.MountOverlay(dllA, warn2.Add), "reverse mount dllA");
                TestRunner.Assert(idx2.MountOverlay(dllB, warn2.Add), "reverse mount dllB");
                TestRunner.AssertEqual(idx1.Stamp, idx2.Stamp, "Stamp is identical regardless of overlay mount order");
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        });

        TestRunner.Run("Modular Core and Feature seam source contracts remain intact", () =>
        {
            string modCs = Read("src", "Core", "BoscaliMod.cs");
            TestRunner.Assert(modCs.Split('\n').Length <= 400, "BoscaliMod.cs stays <= 400 LOC");

            string assetStore = Read("src", "Core", "Effects", "AssetStore.cs");
            AssertContains(assetStore, "private static BsaIndex index =", "AssetStore keeps private static index field for PatchProbe");
            AssertContains(assetStore, "internal static int MountRevision", "AssetStore exposes MountRevision");
            AssertContains(assetStore, "internal static bool MountOverlay(", "AssetStore exposes incremental MountOverlay");
            AssertContains(assetStore, "internal static bool ExtractToFile(", "AssetStore exposes streaming ExtractToFile");
            AssertContains(assetStore, "internal static bool TryGetSha256(", "AssetStore exposes TryGetSha256");
            TestRunner.Assert(!assetStore.Contains("using BepInEx", StringComparison.Ordinal), "AssetStore has zero BepInEx refs");

            string sfxClips = Read("src", "Core", "Effects", "Fx", "SfxClips.cs");
            AssertContains(sfxClips, "AssetStore.MountRevision", "SfxClips invalidates cache on AssetStore.MountRevision");

            string mapCatalog = Read("src", "Features", "World", "Runtime", "MapCatalog.cs");
            AssertContains(mapCatalog, "AssetStore.MountRevision", "MapCatalog invalidates cache on AssetStore.MountRevision");

            string lang = Read("src", "Core", "Avionics", "AvionicsLanguage.cs");
            AssertContains(lang, ".json.deflate", "AvionicsLanguage supports compressed .json.deflate resources");
            AssertContains(lang, "DecodeEmbedded(", "AvionicsLanguage exposes testable DecodeEmbedded");

            string dlss = Read("src", "Core", "Effects", "Dlss", "DlssNativeLoader.cs");
            AssertContains(dlss, "AssetStore.ExtractToFile(", "DlssNativeLoader streams via ExtractToFile");
            AssertContains(dlss, "FinalizeExtractedDll(", "DlssNativeLoader auto-detects raw MZ vs GZip");
            AssertContains(dlss, "ComputeStamp(", "DlssNativeLoader hashes DLSS entry SHA-256s for cache stamp");

            string catalogue = Read("src", "Core", "Game", "NetworkCatalogue.cs");
            AssertContains(catalogue, "if (!finalized || Signature == 0L) return;", "NetworkCatalogue leaves vanilla version untouched pre-AfterLoad or when vanilla-compatible");
            AssertContains(catalogue, "Priority.First", "NetworkCatalogue CapturePatch runs at Priority.First");

            string mission = Read("src", "Core", "Game", "BoscaliMission.cs");
            AssertContains(mission, "IEnumerable<string> offered = null", "BoscaliMission.Confirm preserves disabled IDs outside offered set");

            string sky = Read("src", "Features", "World", "Visuals", "SkyAtmosphereVisuals.cs");
            AssertContains(sky, "spaceBundle != null ?", "SkyAtmosphereVisuals uses explicit Unity != null check");
        });

        TestRunner.EndSuite();
    }

    private static string Read(params string[] parts) => File.ReadAllText(TestRepo.Path(parts));

    private static void AssertContains(string text, string expected, string label) =>
        TestRunner.Assert(text.Contains(expected, StringComparison.Ordinal), label);

    private static byte[] DeflateRaw(byte[] raw)
    {
        using var ms = new MemoryStream();
        using (var ds = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true))
            ds.Write(raw, 0, raw.Length);
        return ms.ToArray();
    }

    private static void WriteOverlaidDllV1(string path, params (string Name, byte Kind, byte[] Payload)[] items)
    {
        using var data = new MemoryStream();
        data.Write(new byte[32], 0, 32);
        using var toc = new MemoryStream();
        foreach (var item in items)
        {
            while ((data.Position & 15L) != 0) data.WriteByte(0);
            long offset = data.Position;
            data.Write(item.Payload, 0, item.Payload.Length);
            byte[] sha = SHA256.HashData(item.Payload);
            byte[] nameBytes = Encoding.UTF8.GetBytes(item.Name);
            toc.Write(BitConverter.GetBytes((ushort)(52 + nameBytes.Length)), 0, 2);
            toc.WriteByte(item.Kind);
            toc.WriteByte(0);
            toc.Write(BitConverter.GetBytes((ulong)offset), 0, 8);
            toc.Write(BitConverter.GetBytes((ulong)item.Payload.Length), 0, 8);
            toc.Write(sha, 0, 32);
            toc.Write(BitConverter.GetBytes((ushort)nameBytes.Length), 0, 2);
            toc.Write(nameBytes, 0, nameBytes.Length);
        }
        while ((data.Position & 15L) != 0) data.WriteByte(0);
        long tocOffset = data.Position;
        byte[] tocBytes = toc.ToArray();
        data.Write(tocBytes, 0, tocBytes.Length);
        byte[] bsa = data.ToArray();
        Encoding.ASCII.GetBytes("BSA\0").CopyTo(bsa, 0);
        BitConverter.GetBytes((ushort)1).CopyTo(bsa, 4);
        BitConverter.GetBytes((ushort)0).CopyTo(bsa, 6);
        BitConverter.GetBytes((ulong)tocOffset).CopyTo(bsa, 8);
        BitConverter.GetBytes((uint)tocBytes.Length).CopyTo(bsa, 16);
        BitConverter.GetBytes((uint)items.Length).CopyTo(bsa, 20);
        AppendOverlay(path, bsa);
    }

    private static void WriteOverlaidDllV2(string path, params (string Name, byte Kind, byte Codec, byte[] Decoded, byte[] Stored)[] items)
    {
        using var data = new MemoryStream();
        data.Write(new byte[32], 0, 32);
        using var toc = new MemoryStream();
        foreach (var item in items)
        {
            while ((data.Position & 15L) != 0) data.WriteByte(0);
            long offset = data.Position;
            data.Write(item.Stored, 0, item.Stored.Length);
            byte[] sha = SHA256.HashData(item.Decoded);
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
        byte[] packedToc = DeflateRaw(rawToc);
        data.Write(packedToc, 0, packedToc.Length);
        byte[] bsa = data.ToArray();
        Encoding.ASCII.GetBytes("BSA\0").CopyTo(bsa, 0);
        BitConverter.GetBytes((ushort)2).CopyTo(bsa, 4);
        BitConverter.GetBytes((ushort)0).CopyTo(bsa, 6);
        BitConverter.GetBytes((ulong)tocOffset).CopyTo(bsa, 8);
        BitConverter.GetBytes((uint)packedToc.Length).CopyTo(bsa, 16);
        BitConverter.GetBytes((uint)items.Length).CopyTo(bsa, 20);
        BitConverter.GetBytes((uint)rawToc.Length).CopyTo(bsa, 24);
        BitConverter.GetBytes(0u).CopyTo(bsa, 28);
        AppendOverlay(path, bsa);
    }

    private static void AppendOverlay(string path, byte[] bsa)
    {
        using var fs = File.Create(path);
        fs.Write(new byte[80], 0, 80); // 16-aligned fake PE prefix >= 64 bytes
        fs.Write(bsa, 0, bsa.Length);
        fs.Write(BitConverter.GetBytes(80UL), 0, 8);
        fs.Write(BitConverter.GetBytes((ulong)bsa.Length), 0, 8);
        fs.Write(Encoding.ASCII.GetBytes("BSAPACK1"), 0, 8);
    }
}
