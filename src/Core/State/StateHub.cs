using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.State;

/// <summary>
/// Central registry for cross-extension state hubs. Pairing every hub's per-scene reset and teardown unbind in one
/// entry guarantees <see cref="CoreStateRegistry.ResetAll"/> and <see cref="CoreStateRegistry.ClearAllBindings"/>
/// never drift apart.
/// </summary>
internal static class StateHub
{
    private sealed class Channel
    {
        public string Name;
        public Action ResetForScene;
        public Action ClearBindings;
        public string ResetKey;
        public string ClearKey;
    }

    private static readonly List<Channel> channels = new List<Channel>(32);
    private static readonly Dictionary<string, int> byName = new Dictionary<string, int>(32, StringComparer.Ordinal);
    private static Channel[] snapshot = Array.Empty<Channel>();
    private static bool dirty;

    public static int Count => channels.Count;

    public static Action Register(string name, Action resetForScene, Action clearBindings)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("State channel name is required.", nameof(name));

        if (byName.TryGetValue(name, out int existingIndex))
        {
            Channel existing = channels[existingIndex];
            existing.ResetForScene = resetForScene;
            existing.ClearBindings = clearBindings;
            return () => Unregister(name);
        }

        byName[name] = channels.Count;
        channels.Add(new Channel
        {
            Name = name,
            ResetForScene = resetForScene,
            ClearBindings = clearBindings,
            ResetKey = "StateHub.Reset." + name,
            ClearKey = "StateHub.Clear." + name,
        });
        dirty = true;
        return () => Unregister(name);
    }

    public static bool IsRegistered(string name) =>
        !string.IsNullOrEmpty(name) && byName.ContainsKey(name);

    public static bool Unregister(string name)
    {
        if (string.IsNullOrEmpty(name) || !byName.TryGetValue(name, out int index)) return false;
        channels.RemoveAt(index);
        byName.Remove(name);
        for (int i = index; i < channels.Count; i++)
            byName[channels[i].Name] = i;
        dirty = true;
        return true;
    }

    public static void ResetAll()
    {
        Channel[] list = GetSnapshot();
        for (int i = 0; i < list.Length; i++)
        {
            Action reset = list[i].ResetForScene;
            if (reset == null) continue;
            try { reset(); }
            catch (Exception ex) { PatchGuard.Report(list[i].ResetKey, ex); }
        }
    }

    public static void ClearAllBindings()
    {
        Channel[] list = GetSnapshot();
        for (int i = 0; i < list.Length; i++)
        {
            Action clear = list[i].ClearBindings;
            if (clear == null) continue;
            try { clear(); }
            catch (Exception ex) { PatchGuard.Report(list[i].ClearKey, ex); }
        }
    }

    private static Channel[] GetSnapshot()
    {
        if (!dirty) return snapshot;
        dirty = false;
        snapshot = channels.Count == 0 ? Array.Empty<Channel>() : channels.ToArray();
        return snapshot;
    }
}

/// <summary>
/// Self-registering single-provider slot for new cross-extension bindings, eliminating manual static boilerplate.
/// </summary>
internal sealed class StateSlot<T> where T : class
{
    private T bound;

    public StateSlot(string name, Action onResetScene = null)
    {
        Name = name ?? throw new ArgumentNullException(nameof(name));
        StateHub.Register(Name, onResetScene, Unbind);
    }

    public string Name { get; }
    public T Current => bound;
    public bool Available => bound != null;

    public Action Bind(T value)
    {
        bound = value;
        return () =>
        {
            if (ReferenceEquals(bound, value)) bound = null;
        };
    }

    public void Unbind() => bound = null;
}
