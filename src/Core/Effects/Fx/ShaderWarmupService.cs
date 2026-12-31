using System;
using System.IO;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace BoscaliSummer.Core.Effects.Fx;

/// <summary>
/// Opt-in progressive PSO warmup helper for Unity 6.3 GraphicsStateCollection traces.
/// Never traces in Release builds and never stalls boot unless a caller explicitly invokes WarmUpFromFileIfPresent.
/// </summary>
internal static class ShaderWarmupService
{
    private static bool capabilitiesLogged;
    private static GraphicsStateCollection activeCollection;
    private static JobHandle activeJob;
    private static bool hasJob;
    private static int statesPerStep = 8;
    private static string activePath;

    internal static bool IsWarmingUp => activeCollection != null && !activeCollection.isWarmedUp;
    internal static bool IsWarmedUp { get; private set; }
    internal static int CompletedCount => activeCollection != null ? activeCollection.completedWarmupCount : 0;
    internal static int TotalStateCount => activeCollection != null ? activeCollection.totalGraphicsStateCount : 0;

    internal static void LogCapabilitiesOnce()
    {
        if (capabilitiesLogged) return;
        capabilitiesLogged = true;
        Plugin.Logger?.LogInfo(
            "ShaderWarmup: api=" + SystemInfo.graphicsDeviceType +
            " parallelPSO=" + SystemInfo.supportsParallelPSOCreation +
            " graphicsStateCollection=available (trace disabled in Release builds).");
    }

    /// <summary>
    /// Loads a pre-traced GraphicsStateCollection from disk and prepares progressive warmup across frames.
    /// Returns true if warmup was started; returns false cleanly on missing file, unsupported API, or mismatch.
    /// </summary>
    internal static bool WarmUpFromFileIfPresent(string path, int statesPerFrame = 8)
    {
        LogCapabilitiesOnce();
        if (Application.isBatchMode || string.IsNullOrEmpty(path)) return false;
        if (!SystemInfo.supportsParallelPSOCreation)
        {
            Plugin.Logger?.LogInfo("ShaderWarmup: skipped '" + path + "' (supportsParallelPSOCreation=false on " + SystemInfo.graphicsDeviceType + ").");
            return false;
        }
        if (!File.Exists(path)) return false;

        Release();
        IsWarmedUp = false;
        GraphicsStateCollection collection = null;
        try
        {
            collection = new GraphicsStateCollection();
            if (!collection.LoadFromFile(path))
            {
                UnityEngine.Object.Destroy(collection);
                Plugin.Logger?.LogInfo("ShaderWarmup: could not load GraphicsStateCollection '" + path + "'.");
                return false;
            }
            if (collection.runtimePlatform != Application.platform ||
                collection.graphicsDeviceType != SystemInfo.graphicsDeviceType)
            {
                Plugin.Logger?.LogInfo(
                    "ShaderWarmup: skipped '" + path + "' (trace " + collection.runtimePlatform + "/" + collection.graphicsDeviceType +
                    " != runtime " + Application.platform + "/" + SystemInfo.graphicsDeviceType + ").");
                UnityEngine.Object.Destroy(collection);
                return false;
            }
            if (collection.totalGraphicsStateCount <= 0)
            {
                UnityEngine.Object.Destroy(collection);
                IsWarmedUp = true;
                return false;
            }

            activeCollection = collection;
            activePath = path;
            statesPerStep = System.Math.Max(1, statesPerFrame);
            hasJob = false;
            Plugin.Logger?.LogInfo(
                "ShaderWarmup: queued " + collection.totalGraphicsStateCount + " PSO states (" +
                collection.variantCount + " variants) from '" + path + "' at " + statesPerStep + "/frame.");
            return true;
        }
        catch (Exception ex)
        {
            if (collection != null) UnityEngine.Object.Destroy(collection);
            activeCollection = null;
            activePath = null;
            hasJob = false;
            ModLog.WarnOnce("ShaderWarmup.Load", ex);
            return false;
        }
    }

    /// <summary>
    /// Advances an in-progress warmup by one non-blocking chunk when the previous JobHandle has finished.
    /// Returns true while warmup is still in progress.
    /// </summary>
    internal static bool StepWarmUp()
    {
        if (activeCollection == null) return false;
        if (hasJob)
        {
            if (!activeJob.IsCompleted) return true;
            activeJob.Complete();
            hasJob = false;
        }
        if (activeCollection.isWarmedUp)
        {
            int total = activeCollection.totalGraphicsStateCount;
            string finishedPath = activePath;
            Release();
            IsWarmedUp = true;
            Plugin.Logger?.LogInfo("ShaderWarmup: finished " + total + " PSO states from '" + finishedPath + "'.");
            return false;
        }
        try
        {
            activeJob = activeCollection.WarmUpProgressively(statesPerStep, default);
            hasJob = true;
            return true;
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("ShaderWarmup.Step", ex);
            Release();
            return false;
        }
    }

    internal static void Release()
    {
        if (hasJob)
        {
            activeJob.Complete();
            hasJob = false;
            activeJob = default;
        }
        if (activeCollection != null)
        {
            UnityEngine.Object.Destroy(activeCollection);
            activeCollection = null;
        }
        activePath = null;
    }
}
