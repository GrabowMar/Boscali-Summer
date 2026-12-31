using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Core.Effects.Fx;

/// <summary>
/// Video memory budget for render textures such as camera feeds, previews, wet canopy and clouds: refuses one that would go
/// over the cap; the sky's cloud targets have a separate cap.
/// </summary>
internal static class FxRtPool
{
    internal const long CapBytes = 24L * 1024 * 1024;

    // The sky's cloud targets are the one big consumer (about 17 MB at 1080p). Drawn from the shared cap they left no room
    // for the small effects (a camera-sized canopy copy is 8 MB at 1080p), and which of them existed depended on who
    // allocated first, so the sky keeps a budget of its own.
    internal const long SkyCapBytes = 32L * 1024 * 1024;
    private const int MaxEntries = 48;

    private static readonly Dictionary<RenderTexture, long> owned =
        new Dictionary<RenderTexture, long>(MaxEntries);
    private static readonly HashSet<RenderTexture> sky = new HashSet<RenderTexture>();
    private static readonly List<RenderTexture> deadScratch = new List<RenderTexture>(8);
    private static long usedBytes, skyBytes;

    public static long SkyBytes => skyBytes;

    public static bool Own(RenderTexture target, bool skyTarget = false)
    {
        if (target == null) return false;
        long bytes = FxBudget.RtBytes(target.width, target.height,
            FxBudget.ColourBits(target.format), target.depth);
        if (owned.ContainsKey(target)) return true;
        if (owned.Count >= MaxEntries || (skyTarget ? skyBytes + bytes > SkyCapBytes : usedBytes + bytes > CapBytes))
            PruneDead();
        if (owned.Count >= MaxEntries) return false;
        if (skyTarget)
        {
            if (skyBytes + bytes > SkyCapBytes) return false;
            skyBytes += bytes;
            sky.Add(target);
        }
        else
        {
            if (usedBytes + bytes > CapBytes) return false;
            usedBytes += bytes;
        }
        owned[target] = bytes;
        return true;
    }

    public static void Disown(RenderTexture target)
    {
        if (target == null) return;
        if (!owned.TryGetValue(target, out long bytes)) return;
        owned.Remove(target);
        if (sky.Remove(target))
        {
            skyBytes -= bytes;
            if (skyBytes < 0) skyBytes = 0;
        }
        else
        {
            usedBytes -= bytes;
            if (usedBytes < 0) usedBytes = 0;
        }
    }

    public static void Describe(IDictionary<string, object> state)
    {
        if (state == null) return;
        state["fxRtBytes"] = usedBytes;
        state["fxRtSkyBytes"] = skyBytes;
        state["fxRtCount"] = owned.Count;
    }

    internal static void PruneDead()
    {
        if (owned.Count == 0) return;
        deadScratch.Clear();
        foreach (RenderTexture target in owned.Keys)
            if (target == null) deadScratch.Add(target);
        for (int i = 0; i < deadScratch.Count; i++)
        {
            RenderTexture dead = deadScratch[i];
            if (!owned.TryGetValue(dead, out long bytes)) continue;
            owned.Remove(dead);
            if (sky.Remove(dead))
            {
                skyBytes -= bytes;
                if (skyBytes < 0) skyBytes = 0;
            }
            else
            {
                usedBytes -= bytes;
                if (usedBytes < 0) usedBytes = 0;
            }
        }
        deadScratch.Clear();
    }

    internal static void ReleaseAll()
    {
        foreach (RenderTexture target in owned.Keys)
        {
            if (target != null)
            {
                target.Release();
                UnityEngine.Object.Destroy(target);
            }
        }
        owned.Clear();
        sky.Clear();
        deadScratch.Clear();
        usedBytes = 0;
        skyBytes = 0;
    }
}
