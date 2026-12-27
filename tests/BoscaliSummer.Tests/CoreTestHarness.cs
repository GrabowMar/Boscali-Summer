using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.State;
using UnityEngine;

namespace BoscaliSummer.Tests;

/// <summary>
/// Reusable offline test fixture isolating cross-extension state hubs, diagnostics,
/// mission-profile overrides, and optional owned <see cref="CoreLoop"/> instances.
/// Registered <see cref="StateHub"/> channels stay registered (cleared and reset only).
/// </summary>
internal sealed class CoreTestHarness : IDisposable
{
    private readonly List<CoreLoop> ownedLoops = new List<CoreLoop>();
    private bool disposed;

    public CoreLoop Loop { get; private set; }

    public CoreTestHarness(bool createLoop = false)
    {
        Reset();
        if (createLoop)
            Loop = CreateLoop("CoreTestHarnessLoop");
    }

    public CoreTestHarness(CoreLoop ownedLoop)
    {
        if (ownedLoop != null)
        {
            ownedLoops.Add(ownedLoop);
            Loop = ownedLoop;
        }
        Reset();
    }

    public CoreLoop CreateLoop(string name = "CoreTestHarnessLoop")
    {
        var root = new GameObject(name);
        CoreLoop loop = root.AddComponent<CoreLoop>();
        ownedLoops.Add(loop);
        if (Loop == null) Loop = loop;
        return loop;
    }

    public void Own(CoreLoop loop)
    {
        if (loop == null || ownedLoops.Contains(loop)) return;
        ownedLoops.Add(loop);
        if (Loop == null) Loop = loop;
    }

    public void Reset()
    {
        for (int i = 0; i < ownedLoops.Count; i++)
        {
            CoreLoop loop = ownedLoops[i];
            if (loop != null) loop.ClearAll();
        }

        // CoreStateRegistry is a no-op stub offline, so also clear/reset StateHub
        // and the linked concrete hubs directly without unregistering any channels.
        CoreStateRegistry.ClearAllBindings();
        CoreStateRegistry.ResetAll();
        StateHub.ClearAllBindings();
        StateHub.ResetAll();
        WarState.ClearBindings();
        TheaterState.ClearBindings();
        WeatherState.ClearBindings();
        Sa74ControlState.ClearBindings();
        MissionProfile.SetRequiredDisabled(null);
        MissionProfile.SetDisabled(null);
        MissionProfile.ClearRemoteBattlefieldOverrides();
        ExtensionDiagnostics.Reset();
        DiagnosticTimeline.Clear();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Reset();
        for (int i = 0; i < ownedLoops.Count; i++)
        {
            CoreLoop loop = ownedLoops[i];
            if (loop != null && loop.gameObject != null)
                UnityEngine.Object.DestroyImmediate(loop.gameObject);
        }
        ownedLoops.Clear();
        Loop = null;
    }
}
