// Adapted from KuanMi/UnityDLSSNR (MIT License, Copyright (c) 2026 KuanMi)
// https://github.com/Kuan-Mi/UnityDLSSNR
// Loads UnityRHI.dll + NGX DLLs safely from BepInEx cache (never modifying the game directory)
// and registers UnityRHI with UnityPlayer.dll so Unity invokes UnityPluginLoad(IUnityInterfaces*).

using System;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using BepInEx;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Core.Effects.Dlss;

internal static unsafe class DlssNativeLoader
{
    private const uint LoadLibrarySearchDllLoadDir = 0x00000100;
    private const uint LoadLibrarySearchDefaultDirs = 0x00001000;
    private const string CacheSubfolder = "dlss";

    private static readonly string[] PackedDlls =
    {
        "NRI.dll",
        "D3D12HeapHook.dll",
        "nvngx_dlss.dll",
        "nvngx_dlssg.dll",
        "UnityRHI.dll",
    };

    private static readonly string[] OptionalDropInDlls =
    {
        "nvngx_dlssnr.dll",
        "nvngx_dlss.dll",
        "nvngx_dlssg.dll",
    };

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void RegisterPluginByHModuleFn(IntPtr hModule);

    private static bool preloadStarted;
    private static bool loadFinalized;
    private static volatile bool unpackFinished;
    private static bool unpackOk;
    private static string unpackError = string.Empty;
    private static string pendingTargetDir = string.Empty;
    private static Task unpackTask;
    private static IntPtr nriModule;
    private static IntPtr unityRhiModule;

    internal static DlssNativeStatus Status { get; private set; } = DlssNativeStatus.NotInitialized;
    internal static string StatusDetail { get; private set; } = "Not initialized";
    internal static string CacheDirectory { get; private set; } = string.Empty;
    internal static bool IsReady => Status == DlssNativeStatus.Ready;
    internal static bool IsDlssAvailable { get; private set; }
    internal static bool IsDlssNrAvailable { get; private set; }
    internal static bool IsFrameGenAvailable { get; private set; }
    internal static bool IsSwapChainProxyActive { get; private set; }

    internal static void BeginPreload()
    {
        if (preloadStarted) return;
        preloadStarted = true;

        if (Application.isBatchMode)
        {
            loadFinalized = true;
            SetStatus(DlssNativeStatus.BatchMode, "Disabled in headless batch mode.");
            return;
        }

        if (IntPtr.Size != 8 || RuntimeInformation.OSDescription.IndexOf("Windows", StringComparison.OrdinalIgnoreCase) < 0 &&
            Application.platform != RuntimePlatform.WindowsPlayer &&
            Application.platform != RuntimePlatform.WindowsEditor)
        {
            loadFinalized = true;
            SetStatus(DlssNativeStatus.NotWindows, "DLSS requires Windows x64.");
            return;
        }

        if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D12)
        {
            loadFinalized = true;
            SetStatus(DlssNativeStatus.NotD3D12,
                $"DLSS requires Direct3D 12 (active API: {SystemInfo.graphicsDeviceType}). Launch with -force-d3d12.");
            return;
        }

        string stamp = ComputePackStamp();
        string targetDir = Path.Combine(Paths.CachePath, "BoscaliSummer", CacheSubfolder, stamp);
        string pluginDir = Path.GetDirectoryName(typeof(DlssNativeLoader).Assembly.Location) ?? string.Empty;
        string configDir = Paths.ConfigPath;

        pendingTargetDir = targetDir;
        CacheDirectory = targetDir;

        if (ArePackedDllsCached(targetDir))
        {
            CopyDropInOverrides(targetDir, pluginDir, configDir);
            unpackOk = true;
            unpackError = string.Empty;
            unpackFinished = true;
            FinishLoadOnMainThread(targetDir);
            return;
        }

        SetStatus(DlssNativeStatus.Initializing, "Unpacking DLSS native runtime...");
        unpackTask = Task.Run(() => UnpackWorker(targetDir, pluginDir, configDir));
    }

    internal static bool PollLoad()
    {
        if (loadFinalized) return IsReady;
        if (!preloadStarted || !unpackFinished) return false;

        if (!unpackOk)
        {
            loadFinalized = true;
            SetStatus(DlssNativeStatus.MissingAssets, unpackError);
            return false;
        }

        FinishLoadOnMainThread(pendingTargetDir);
        return IsReady;
    }

    internal static bool EnsureLoaded()
    {
        BeginPreload();
        if (loadFinalized) return IsReady;
        if (unpackTask != null && !unpackFinished)
            unpackTask.Wait(10000);
        return PollLoad();
    }

    private static void FinishLoadOnMainThread(string dir)
    {
        if (loadFinalized) return;
        loadFinalized = true;

        // Load NRI.dll first so UnityRHI.dll's static import resolves from the cache folder.
        string nriPath = Path.Combine(dir, "NRI.dll");
        string rhiPath = Path.Combine(dir, "UnityRHI.dll");
        uint flags = LoadLibrarySearchDllLoadDir | LoadLibrarySearchDefaultDirs;

        nriModule = LoadLibraryExW(nriPath, IntPtr.Zero, flags);
        if (nriModule == IntPtr.Zero)
        {
            int err = Marshal.GetLastWin32Error();
            SetStatus(DlssNativeStatus.LoadFailed, $"Failed to load NRI.dll (Win32 {err}).");
            return;
        }

        // In BepInEx late-load mode the swapchain already exists before UnityRHI loads,
        // so FG proxy wrapping is only possible when a preloader loaded UnityRHI early.
        IntPtr alreadyLoaded = GetModuleHandleW("UnityRHI.dll");
        bool wasPreloaded = alreadyLoaded != IntPtr.Zero;

        unityRhiModule = wasPreloaded ? alreadyLoaded : LoadLibraryExW(rhiPath, IntPtr.Zero, flags);
        if (unityRhiModule == IntPtr.Zero)
        {
            int err = Marshal.GetLastWin32Error();
            SetStatus(DlssNativeStatus.LoadFailed, $"Failed to load UnityRHI.dll (Win32 {err}).");
            return;
        }

        if (!wasPreloaded)
        {
            if (!RegisterWithUnityPlayer(unityRhiModule, out string regError))
            {
                SetStatus(DlssNativeStatus.PluginRegisterFailed, regError);
                return;
            }
        }

        int apiVersion;
        try
        {
            apiVersion = UnityRhiBridge.UnityRhiGetApiVersion();
        }
        catch (Exception ex)
        {
            SetStatus(DlssNativeStatus.ApiMismatch, $"UnityRHI export missing: {ex.Message}");
            return;
        }

        if (apiVersion != DlssMath.ExpectedApiVersion)
        {
            SetStatus(DlssNativeStatus.ApiMismatch,
                $"UnityRHI ABI mismatch (got {apiVersion}, expected {DlssMath.ExpectedApiVersion}).");
            return;
        }

        if (UnityRhiBridge.UnityRhiIsD3D12Active() == 0)
        {
            SetStatus(DlssNativeStatus.NotD3D12, "UnityRHI did not activate on D3D12 (check player.log for [UnityRHI]).");
            return;
        }

        IsDlssAvailable = UnityRhiBridge.UnityRhiGetNgxDlssAvailable() != 0;
        IsDlssNrAvailable = UnityRhiBridge.UnityRhiGetDlssNrAvailable() != 0;
        IsFrameGenAvailable = UnityRhiBridge.UnityRhiGetNgxFrameGenerationAvailable() != 0;
        IsSwapChainProxyActive = wasPreloaded && IsFrameGenAvailable;

        if (!IsDlssAvailable && !IsDlssNrAvailable)
        {
            int ngxInit = UnityRhiBridge.UnityRhiGetNgxInitResult();
            int dlssInit = UnityRhiBridge.UnityRhiGetNgxDlssInitResult();
            SetStatus(DlssNativeStatus.NgxUnavailable,
                $"NGX DLSS unavailable (NGX=0x{unchecked((uint)ngxInit):X8}, DLSS=0x{unchecked((uint)dlssInit):X8}).");
            return;
        }

        SetStatus(DlssNativeStatus.Ready,
            $"Ready (DLSS={IsDlssAvailable}, NR={IsDlssNrAvailable}, FG={IsFrameGenAvailable}, proxy={IsSwapChainProxyActive})");
        Plugin.Logger?.LogInfo($"[DLSS] {StatusDetail} | Powered by UnityRHI/UnityDLSSNR by KuanMi (MIT) & NVIDIA NGX.");
    }

    internal static void RefreshRuntimeCapabilities()
    {
        if (!IsReady) return;
        IsDlssAvailable = UnityRhiBridge.UnityRhiGetNgxDlssAvailable() != 0;
        IsDlssNrAvailable = UnityRhiBridge.UnityRhiGetDlssNrAvailable() != 0;
        IsFrameGenAvailable = UnityRhiBridge.UnityRhiGetNgxFrameGenerationAvailable() != 0;
    }

    private static bool ArePackedDllsCached(string targetDir)
    {
        if (string.IsNullOrEmpty(targetDir) || !Directory.Exists(targetDir)) return false;
        for (int i = 0; i < PackedDlls.Length; i++)
        {
            string outPath = Path.Combine(targetDir, PackedDlls[i]);
            if (!File.Exists(outPath) || new FileInfo(outPath).Length <= 1024)
                return false;
        }
        return true;
    }

    private static void UnpackWorker(string targetDir, string pluginDir, string configDir)
    {
        if (UnpackNativeBinaries(targetDir, out string error))
        {
            CopyDropInOverrides(targetDir, pluginDir, configDir);
            unpackOk = true;
            unpackError = string.Empty;
        }
        else
        {
            unpackOk = false;
            unpackError = error;
        }
        unpackFinished = true;
    }

    private static string ResolveLogicalName(string dllName)
    {
        string bare = "BoscaliSummer.Dlss." + dllName;
        if (AssetStore.Has(bare)) return bare;
        string gz = bare + ".gz";
        return AssetStore.Has(gz) ? gz : null;
    }

    private static bool UnpackNativeBinaries(string targetDir, out string error)
    {
        error = string.Empty;
        try
        {
            Directory.CreateDirectory(targetDir);
            for (int i = 0; i < PackedDlls.Length; i++)
            {
                string dllName = PackedDlls[i];
                string logicalName = ResolveLogicalName(dllName);
                if (logicalName == null)
                {
                    error = $"Missing packed DLSS asset: BoscaliSummer.Dlss.{dllName}[.gz]";
                    return false;
                }

                string outPath = Path.Combine(targetDir, dllName);
                if (File.Exists(outPath) && new FileInfo(outPath).Length > 1024)
                    continue;

                string tmpPath = outPath + ".tmp";
                if (!AssetStore.ExtractToFile(logicalName, tmpPath, verifySha256: true))
                {
                    TryDeleteTemp(tmpPath);
                    error = $"Failed to extract packed DLSS asset: {logicalName}";
                    return false;
                }

                if (!FinalizeExtractedDll(tmpPath, outPath, out error))
                    return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            error = $"Failed to unpack DLSS native DLLs: {ex.Message}";
            return false;
        }
    }

    // Detects raw PE ("MZ") vs GZip (1F 8B) by header magic and streams gunzip directly to disk without LOH buffers.
    internal static bool FinalizeExtractedDll(string tmpPath, string outPath, out string error)
    {
        error = string.Empty;
        string rawTmpPath = null;
        try
        {
            byte b0, b1;
            using (FileStream probe = File.OpenRead(tmpPath))
            {
                if (probe.Length < 2)
                {
                    error = "Extracted DLSS binary is truncated.";
                    TryDeleteTemp(tmpPath);
                    return false;
                }
                b0 = (byte)probe.ReadByte();
                b1 = (byte)probe.ReadByte();
            }

            if (b0 == 0x4D && b1 == 0x5A)
            {
                ReplaceFile(tmpPath, outPath);
                return true;
            }

            if (b0 == 0x1F && b1 == 0x8B)
            {
                rawTmpPath = outPath + ".raw.tmp";
                using (FileStream src = File.OpenRead(tmpPath))
                using (var gz = new GZipStream(src, CompressionMode.Decompress))
                using (FileStream dst = File.Create(rawTmpPath))
                {
                    gz.CopyTo(dst);
                }
                TryDeleteTemp(tmpPath);

                using (FileStream check = File.OpenRead(rawTmpPath))
                {
                    if (check.Length < 2 || check.ReadByte() != 0x4D || check.ReadByte() != 0x5A)
                    {
                        error = "Decompressed DLSS binary is not a valid PE image.";
                        TryDeleteTemp(rawTmpPath);
                        return false;
                    }
                }

                ReplaceFile(rawTmpPath, outPath);
                return true;
            }

            TryDeleteTemp(tmpPath);
            error = $"Unrecognized DLSS payload header (0x{b0:X2} 0x{b1:X2}).";
            return false;
        }
        catch (Exception ex)
        {
            TryDeleteTemp(tmpPath);
            if (rawTmpPath != null) TryDeleteTemp(rawTmpPath);
            error = $"Failed to finalize DLSS binary: {ex.Message}";
            return false;
        }
    }

    private static void ReplaceFile(string srcPath, string dstPath)
    {
        if (File.Exists(dstPath)) File.Delete(dstPath);
        File.Move(srcPath, dstPath);
    }

    private static void TryDeleteTemp(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            ModLog.WarnOnce("DlssNativeLoader.CleanupTemp", ex);
        }
    }

    private static void CopyDropInOverrides(string targetDir, string pluginDir, string configDir)
    {
        string[] candidateDirs =
        {
            Path.Combine(pluginDir, "dlss"),
            Path.Combine(configDir, "BoscaliSummer", "dlss"),
        };

        for (int d = 0; d < candidateDirs.Length; d++)
        {
            string sourceDir = candidateDirs[d];
            if (string.IsNullOrEmpty(sourceDir) || !Directory.Exists(sourceDir))
                continue;

            for (int i = 0; i < OptionalDropInDlls.Length; i++)
            {
                string dll = OptionalDropInDlls[i];
                string src = Path.Combine(sourceDir, dll);
                if (!File.Exists(src)) continue;
                try
                {
                    string dst = Path.Combine(targetDir, dll);
                    var srcInfo = new FileInfo(src);
                    if (!File.Exists(dst) || new FileInfo(dst).Length != srcInfo.Length ||
                        File.GetLastWriteTimeUtc(dst) < srcInfo.LastWriteTimeUtc)
                    {
                        File.Copy(src, dst, overwrite: true);
                        Plugin.Logger?.LogInfo($"[DLSS] Installed drop-in override: {dll} from {sourceDir}");
                    }
                }
                catch (Exception ex)
                {
                    ModLog.WarnOnce("DlssNativeLoader.DropIn:" + dll, ex);
                }
            }
        }
    }

    private static bool RegisterWithUnityPlayer(IntPtr hUnityRhi, out string error)
    {
        error = string.Empty;
        IntPtr basePtr = EngineHeapFix.GetModuleHandle("UnityPlayer.dll");
        if (basePtr == IntPtr.Zero)
        {
            error = "UnityPlayer.dll is not loaded.";
            return false;
        }

        byte* engine = (byte*)basePtr;
        int eLfanew = *(int*)(engine + 0x3C);
        int imageSize = *(int*)(engine + eLfanew + 0x50);
        var image = new ReadOnlySpan<byte>(engine, imageSize);

        int funcRva = -1;
        if (DlssMath.IsKnownRegisterPluginSignature(image, DlssMath.KnownRegisterPluginRva))
        {
            funcRva = DlssMath.KnownRegisterPluginRva;
        }
        else
        {
            funcRva = FindRegisterPluginRva(image, eLfanew);
        }

        if (funcRva <= 0)
        {
            error = "Could not locate UnityPlayer.dll RegisterPluginByHModule (engine build mismatch).";
            return false;
        }

        try
        {
            var register = Marshal.GetDelegateForFunctionPointer<RegisterPluginByHModuleFn>(
                new IntPtr(engine + funcRva));
            register(hUnityRhi);
            return true;
        }
        catch (Exception ex)
        {
            error = $"RegisterPluginByHModule threw: {ex.Message}";
            return false;
        }
    }

    // Dynamic fallback when UnityPlayer.dll shifts RVAs on a minor game patch:
    // find "UnityPluginLoad\0" in .rdata, locate its RIP-relative LEA in .text,
    // and map back to the enclosing function start in .pdata.
    private static int FindRegisterPluginRva(ReadOnlySpan<byte> image, int eLfanew)
    {
        int numSections = BitConverter.ToUInt16(image.Slice(eLfanew + 6, 2));
        int optHeaderSize = BitConverter.ToUInt16(image.Slice(eLfanew + 20, 2));
        int secOff = eLfanew + 24 + optHeaderSize;

        int textVa = 0, textSize = 0;
        int rdataVa = 0, rdataSize = 0;
        int pdataVa = 0, pdataSize = 0;

        for (int i = 0; i < numSections; i++)
        {
            int o = secOff + i * 40;
            uint vSize = BitConverter.ToUInt32(image.Slice(o + 8, 4));
            uint vAddr = BitConverter.ToUInt32(image.Slice(o + 12, 4));
            if (image[o] == '.' && image[o + 1] == 't' && image[o + 2] == 'e' && image[o + 3] == 'x' && image[o + 4] == 't')
            { textVa = (int)vAddr; textSize = (int)vSize; }
            else if (image[o] == '.' && image[o + 1] == 'r' && image[o + 2] == 'd' && image[o + 3] == 'a' && image[o + 4] == 't')
            { rdataVa = (int)vAddr; rdataSize = (int)vSize; }
            else if (image[o] == '.' && image[o + 1] == 'p' && image[o + 2] == 'd' && image[o + 3] == 'a' && image[o + 4] == 't')
            { pdataVa = (int)vAddr; pdataSize = (int)vSize; }
        }

        if (textVa == 0 || rdataVa == 0 || pdataVa == 0)
            return -1;

        ReadOnlySpan<byte> needle = Encoding.ASCII.GetBytes("UnityPluginLoad\0");
        int relStr = image.Slice(rdataVa, rdataSize).IndexOf(needle);
        if (relStr < 0) return -1;
        int strVa = rdataVa + relStr;

        int xrefVa = -1;
        int textEnd = textVa + textSize - 7;
        for (int va = textVa; va < textEnd; va++)
        {
            if ((image[va] == 0x48 || image[va] == 0x4C) && image[va + 1] == 0x8D && (image[va + 2] & 0xC7) == 0x05)
            {
                int disp = BitConverter.ToInt32(image.Slice(va + 3, 4));
                if (va + 7 + disp == strVa)
                {
                    if (xrefVa >= 0) return -1; // ambiguous
                    xrefVa = va;
                }
            }
        }
        if (xrefVa < 0) return -1;

        int pdataEnd = pdataVa + pdataSize - 12;
        for (int o = pdataVa; o <= pdataEnd; o += 12)
        {
            int begin = (int)BitConverter.ToUInt32(image.Slice(o, 4));
            int end = (int)BitConverter.ToUInt32(image.Slice(o + 4, 4));
            if (begin <= xrefVa && xrefVa < end && end - begin < 512)
            {
                // Confirm neighboring "UnitySetGraphicsDevice" and "UnityPluginUnload" xrefs exist in the same function.
                ReadOnlySpan<byte> unloadNeedle = Encoding.ASCII.GetBytes("UnityPluginUnload\0");
                int relUnload = image.Slice(rdataVa, rdataSize).IndexOf(unloadNeedle);
                if (relUnload < 0) return -1;
                int unloadVa = rdataVa + relUnload;
                for (int va = begin; va < end - 7; va++)
                {
                    if ((image[va] == 0x48 || image[va] == 0x4C) && image[va + 1] == 0x8D && (image[va + 2] & 0xC7) == 0x05)
                    {
                        int disp = BitConverter.ToInt32(image.Slice(va + 3, 4));
                        if (va + 7 + disp == unloadVa)
                            return begin;
                    }
                }
            }
        }
        return -1;
    }

    private static string ComputePackStamp()
    {
        return ComputeStamp(AssetStore.Stamp, dllName =>
        {
            string bare = "BoscaliSummer.Dlss." + dllName;
            if (AssetStore.TryGetSha256(bare, out byte[] sha)) return sha;
            return AssetStore.TryGetSha256(bare + ".gz", out sha) ? sha : null;
        });
    }

    // Hashes the 5 DLSS entries' SHA-256 digests so updating unrelated packs never invalidates the DLSS cache,
    // while updating a satellite DLSS pack always rotates the cache folder.
    internal static string ComputeStamp(string fallbackStamp, Func<string, byte[]> shaLookup)
    {
        const ulong offsetBasis = 14695981039346656037UL;
        const ulong prime = 1099511628211UL;
        ulong hash = offsetBasis;
        int matched = 0;

        if (shaLookup != null)
        {
            for (int i = 0; i < PackedDlls.Length; i++)
            {
                byte[] sha = shaLookup(PackedDlls[i]);
                if (sha == null || sha.Length == 0) continue;
                matched++;
                hash ^= (byte)i;
                hash *= prime;
                for (int j = 0; j < sha.Length; j++)
                {
                    hash ^= sha[j];
                    hash *= prime;
                }
            }
        }

        if (matched > 0) return hash.ToString("x16");
        if (string.IsNullOrEmpty(fallbackStamp)) return "dev";

        byte[] utf8 = Encoding.UTF8.GetBytes(fallbackStamp);
        for (int i = 0; i < utf8.Length; i++)
        {
            hash ^= utf8[i];
            hash *= prime;
        }
        return hash.ToString("x16");
    }

    private static void SetStatus(DlssNativeStatus status, string detail)
    {
        Status = status;
        StatusDetail = detail;
        if (status == DlssNativeStatus.Initializing)
            Plugin.Logger?.LogInfo($"[DLSS] {detail}");
        else if (status != DlssNativeStatus.Ready && status != DlssNativeStatus.BatchMode)
            Plugin.Logger?.LogWarning($"[DLSS] {detail}");
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryExW(string lpLibFileName, IntPtr hFile, uint dwFlags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string lpModuleName);
}
