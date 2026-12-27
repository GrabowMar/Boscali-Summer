using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.State;

internal readonly struct StateChannelInfo
{
    public readonly string Name;
    public readonly bool HasReset;
    public readonly bool HasClear;

    public StateChannelInfo(string name, bool hasReset, bool hasClear)
    {
        Name = name;
        HasReset = hasReset;
        HasClear = hasClear;
    }
}

internal readonly struct StatePortInfo
{
    public readonly string Name;
    public readonly string ContractType;
    public readonly string ProviderName;
    public readonly bool Bound;

    public StatePortInfo(string name, string contractType, string providerName, bool bound)
    {
        Name = name;
        ContractType = contractType;
        ProviderName = providerName;
        Bound = bound;
    }
}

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

    private sealed class PortEntry
    {
        public string Name;
        public string ContractType;
        public Func<bool> IsBound;
        public Func<string> ProviderName;
        public string FaultKey;
    }

    private static readonly List<Channel> channels = new List<Channel>(32);
    private static readonly Dictionary<string, int> byName = new Dictionary<string, int>(32, StringComparer.Ordinal);
    private static Channel[] snapshot = Array.Empty<Channel>();
    private static bool dirty;

    private static readonly List<PortEntry> ports = new List<PortEntry>(32);
    private static readonly Dictionary<string, int> portsByName = new Dictionary<string, int>(32, StringComparer.Ordinal);

    public static int Count => channels.Count;
    public static int PortCount => ports.Count;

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

    public static Action RegisterPort(string name, Type contractType, Func<bool> isBound, Func<string> providerName)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("State port name is required.", nameof(name));
        if (contractType == null) throw new ArgumentNullException(nameof(contractType));
        if (isBound == null) throw new ArgumentNullException(nameof(isBound));

        if (portsByName.TryGetValue(name, out int existingIndex))
        {
            PortEntry existing = ports[existingIndex];
            existing.ContractType = contractType.Name;
            existing.IsBound = isBound;
            existing.ProviderName = providerName;
            return () => UnregisterPort(name);
        }

        portsByName[name] = ports.Count;
        ports.Add(new PortEntry
        {
            Name = name,
            ContractType = contractType.Name,
            IsBound = isBound,
            ProviderName = providerName,
            FaultKey = "StateHub.Port." + name,
        });
        return () => UnregisterPort(name);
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

    public static bool UnregisterPort(string name)
    {
        if (string.IsNullOrEmpty(name) || !portsByName.TryGetValue(name, out int index)) return false;
        ports.RemoveAt(index);
        portsByName.Remove(name);
        for (int i = index; i < ports.Count; i++)
            portsByName[ports[i].Name] = i;
        return true;
    }

    public static StateChannelInfo[] SnapshotChannels()
    {
        if (channels.Count == 0) return Array.Empty<StateChannelInfo>();
        var result = new StateChannelInfo[channels.Count];
        for (int i = 0; i < channels.Count; i++)
        {
            Channel c = channels[i];
            result[i] = new StateChannelInfo(c.Name, c.ResetForScene != null, c.ClearBindings != null);
        }
        return result;
    }

    public static StatePortInfo[] SnapshotPorts()
    {
        if (ports.Count == 0) return Array.Empty<StatePortInfo>();
        var result = new StatePortInfo[ports.Count];
        for (int i = 0; i < ports.Count; i++)
        {
            PortEntry entry = ports[i];
            bool bound = false;
            string provider = string.Empty;
            try
            {
                bound = entry.IsBound();
                provider = entry.ProviderName != null ? (entry.ProviderName() ?? string.Empty) : string.Empty;
            }
            catch (Exception ex)
            {
                PatchGuard.Report(entry.FaultKey, ex);
            }
            result[i] = new StatePortInfo(entry.Name, entry.ContractType, provider, bound);
        }
        return result;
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
/// Self-registering single-provider slot for cross-extension port bindings with live port introspection.
/// </summary>
internal sealed class StateSlot<T> where T : class
{
    private readonly Action<T> onBound;
    private T bound;
    private string providerName = string.Empty;
    private long bindGeneration;

    public StateSlot(string name, Action onResetScene = null, Action<T> onBound = null)
    {
        Name = name ?? throw new ArgumentNullException(nameof(name));
        this.onBound = onBound;
        StateHub.Register(Name, onResetScene, Unbind);
        StateHub.RegisterPort(Name, typeof(T), () => bound != null, () => providerName);
    }

    public string Name { get; }
    public T Current => bound;
    public bool Available => bound != null;
    public string ProviderName => providerName;

    public Action Bind(T value, string providerName = null)
    {
        long token = ++bindGeneration;
        bound = value;
        this.providerName = value == null
            ? string.Empty
            : (string.IsNullOrEmpty(providerName) ? value.GetType().Name : providerName);
        onBound?.Invoke(value);
        return () =>
        {
            if (bindGeneration == token && ReferenceEquals(bound, value))
            {
                bound = null;
                this.providerName = string.Empty;
            }
        };
    }

    public void Unbind()
    {
        bindGeneration++;
        bound = null;
        providerName = string.Empty;
    }

    public void Unregister()
    {
        StateHub.Unregister(Name);
        StateHub.UnregisterPort(Name);
    }
}
