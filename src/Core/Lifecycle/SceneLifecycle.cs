using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BoscaliSummer.Core.Lifecycle;

internal interface ISceneService
{
    void ResetForScene();
}

/// <summary>
/// Calls ResetForScene on registered services, lowest order first, on each non-additive scene load, before each mission
/// load and after a module installs; logs slow or failing ones.
/// </summary>
internal sealed class SceneLifecycle : MonoBehaviour
{
    private sealed class Entry
    {
        public string ModuleId;
        public ISceneService Service;
        public int Order, Registration;
        public bool Retired;
    }

    private readonly List<Entry> entries = new List<Entry>();
    private Entry[] schedule;
    private int registration;

    internal event Action AfterResetAll;

    private void OnEnable() => SceneManager.sceneLoaded += SceneLoaded;
    private void OnDisable() => SceneManager.sceneLoaded -= SceneLoaded;

    internal void Register(string moduleId, ISceneService service, int order)
    {
        if (service == null) throw new ArgumentNullException(nameof(service));
        entries.Add(new Entry { ModuleId = moduleId, Service = service, Order = order, Registration = registration++ });
        schedule = null;
    }

    internal void Unregister(string moduleId)
    {
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            if (!string.Equals(entries[i].ModuleId, moduleId, StringComparison.Ordinal)) continue;
            entries[i].Retired = true;
            entries.RemoveAt(i);
            schedule = null;
        }
    }

    private void SceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode == LoadSceneMode.Additive) return;
        ResetAll();
    }

    internal void ResetAll()
    {
        ResetEntries(null);
        AfterResetAll?.Invoke();
    }

    internal void ResetModules(ISet<string> moduleIds)
    {
        if (moduleIds == null) throw new ArgumentNullException(nameof(moduleIds));
        ResetEntries(moduleIds);
    }

    private void ResetEntries(ISet<string> moduleIds)
    {
        if (schedule == null)
        {
            entries.Sort(CompareEntries);
            schedule = entries.ToArray();
        }

        // A reset may unload or install a module. Finish this pass in its original order, skipping removed services.
        foreach (Entry entry in schedule)
        {
            if (entry.Retired || (moduleIds != null && !moduleIds.Contains(entry.ModuleId))) continue;
            try
            {
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                entry.Service.ResetForScene();
                double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                if (ms >= 50) Plugin.Logger?.LogInfo("Slow scene reset: " + entry.Service.GetType().Name + " (" + entry.ModuleId + ") " + ms.ToString("0") + " ms");
            }
            catch (Exception e)
            {
                Plugin.Logger?.LogError("Scene reset failed for module '" + entry.ModuleId + "': " + e);
            }
        }
    }

    private static int CompareEntries(Entry left, Entry right)
    {
        int byOrder = left.Order.CompareTo(right.Order);
        if (byOrder != 0) return byOrder;
        int byModule = string.Compare(left.ModuleId, right.ModuleId, StringComparison.Ordinal);
        return byModule != 0 ? byModule : left.Registration.CompareTo(right.Registration);
    }
}
