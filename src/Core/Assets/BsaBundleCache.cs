using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace BoscaliSummer.Core.Assets;

/// <summary>
/// Bounded on-demand LRU disk cache for compressed UnityFS bundles inside .bsa v2 archives so
/// AssetStore always opens bundles via AssetBundle.LoadFromFile (zero D3D12 LoadFromStream risk).
/// </summary>
internal static class BsaBundleCache
{
    internal const long DefaultMaxCacheBytes = 4L * 1024 * 1024 * 1024;
    private const string BundleSuffix = ".unityfs";
    private const string TempSuffix = ".tmp";
    private static readonly TimeSpan StaleTempAge = TimeSpan.FromMinutes(10);
    private static readonly ConcurrentDictionary<string, object> KeyLocks = new ConcurrentDictionary<string, object>(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, byte> ActivePaths = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
    private static int tempSeq;

    internal static void MarkInactive(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        ActivePaths.TryRemove(CanonicalPath(path), out _);
    }

    internal static bool IsActive(string path) =>
        !string.IsNullOrEmpty(path) && ActivePaths.ContainsKey(CanonicalPath(path));

    internal static string KeyFileName(BsaIndex.Entry entry)
    {
        string prefix = entry.Sha256 != null && entry.Sha256.Length >= 8
            ? ToLowerHex(entry.Sha256, 8)
            : "0000000000000000";
        return prefix + "_" + entry.OutputLength.ToString("x") + BundleSuffix;
    }

    internal static string Materialize(
        BsaIndex index,
        BsaIndex.Entry entry,
        string cacheDir,
        long maxCacheBytes = DefaultMaxCacheBytes,
        Action<string> warn = null)
    {
        if (index == null || string.IsNullOrEmpty(cacheDir) || entry.OutputLength <= 0)
            return null;

        string keyName = KeyFileName(entry);
        string target = CanonicalPath(Path.Combine(cacheDir, keyName));
        object gate = KeyLocks.GetOrAdd(target, _ => new object());
        lock (gate)
        {
            if (TryTouchValid(target, entry.OutputLength, warn))
            {
                ActivePaths.TryAdd(target, 0);
                return target;
            }

            string tmp = null;
            try
            {
                Directory.CreateDirectory(cacheDir);
                int seq = Interlocked.Increment(ref tempSeq);
                tmp = target + "." + seq + TempSuffix;
                if (!index.ExtractEntryToFile(entry, tmp, verifySha256: true))
                {
                    TryDelete(tmp);
                    return null;
                }

                if (TryTouchValid(target, entry.OutputLength, warn))
                {
                    TryDelete(tmp);
                    ActivePaths.TryAdd(target, 0);
                    return target;
                }

                ActivePaths.TryAdd(target, 0);
                bool moved = false;
                try
                {
                    if (File.Exists(target)) TryDelete(target);
                    File.Move(tmp, target);
                    tmp = null;
                    moved = true;
                }
                finally
                {
                    if (!moved) ActivePaths.TryRemove(target, out _);
                }
                TryTouch(target, warn);
                Prune(cacheDir, target, maxCacheBytes, warn, skipActive: true);
                return target;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidDataException)
            {
                if (tmp != null) TryDelete(tmp);
                if (TryTouchValid(target, entry.OutputLength, warn))
                {
                    ActivePaths.TryAdd(target, 0);
                    return target;
                }
                warn?.Invoke("bundle cache " + keyName + ": " + e.Message);
                return null;
            }
        }
    }

    internal static void Prune(string cacheDir, string keepPath, long maxCacheBytes, Action<string> warn = null, bool skipActive = false)
    {
        if (string.IsNullOrEmpty(cacheDir) || maxCacheBytes < 0) return;
        string[] files;
        try { files = Directory.GetFiles(cacheDir); }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return; }

        DateTime staleCutoff = DateTime.UtcNow - StaleTempAge;
        var entries = new List<(string Path, long Length, DateTime LastWriteUtc)>(files.Length);
        long total = 0;
        for (int i = 0; i < files.Length; i++)
        {
            string path = files[i];
            try
            {
                var info = new FileInfo(path);
                if (path.EndsWith(TempSuffix, StringComparison.OrdinalIgnoreCase))
                {
                    if (info.LastWriteTimeUtc < staleCutoff) TryDelete(path);
                    continue;
                }
                if (!path.EndsWith(BundleSuffix, StringComparison.OrdinalIgnoreCase))
                    continue;
                total += info.Length;
                entries.Add((path, info.Length, info.LastWriteTimeUtc));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                warn?.Invoke("cache sweep " + Path.GetFileName(path) + ": " + e.Message);
            }
        }

        if (total <= maxCacheBytes) return;
        string canonicalKeep = string.IsNullOrEmpty(keepPath) ? null : CanonicalPath(keepPath);
        entries.Sort((a, b) => a.LastWriteUtc.CompareTo(b.LastWriteUtc));
        for (int i = 0; i < entries.Count && total > maxCacheBytes; i++)
        {
            string canonicalEntry = CanonicalPath(entries[i].Path);
            if ((canonicalKeep != null && string.Equals(canonicalEntry, canonicalKeep, StringComparison.OrdinalIgnoreCase)) ||
                (skipActive && ActivePaths.ContainsKey(canonicalEntry)))
                continue;
            if (TryDelete(entries[i].Path))
                total -= entries[i].Length;
        }
    }

    private static string CanonicalPath(string path)
    {
        try { return Path.GetFullPath(path); }
        catch (Exception e) when (e is ArgumentException || e is IOException || e is NotSupportedException || e is UnauthorizedAccessException)
        {
            return path;
        }
    }

    private static bool TryTouchValid(string path, long expectedBytes, Action<string> warn)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length != expectedBytes) return false;
            TryTouch(path, warn);
            return true;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void TryTouch(string path, Action<string> warn)
    {
        try { File.SetLastWriteTimeUtc(path, DateTime.UtcNow); }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            warn?.Invoke("cache touch " + Path.GetFileName(path) + ": " + e.Message);
        }
    }

    private static bool TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
            return true;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string ToLowerHex(byte[] bytes, int count)
    {
        const string Hex = "0123456789abcdef";
        Span<char> chars = stackalloc char[count * 2];
        for (int i = 0; i < count; i++)
        {
            byte b = bytes[i];
            chars[i * 2] = Hex[b >> 4];
            chars[i * 2 + 1] = Hex[b & 0x0F];
        }
        return new string(chars);
    }
}
