using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using BepInEx.Logging;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Core.Modules;

/// <summary>
/// What a module gets at install to register ticks, net messages, ports, settings, keys and pages; records an undo for each
/// and unwinds them in reverse at unload.
/// </summary>
internal sealed class ModuleContext
{
    private readonly GameObject runtimeRoot;
    private readonly SceneLifecycle sceneLifecycle;
    private readonly CoreLoop coreLoop;
    private readonly List<MonoBehaviour> components = new List<MonoBehaviour>();
    private readonly List<Action> teardown = new List<Action>();

    public string ModuleId { get; }
    public ManualLogSource Logger { get; }
    public SettingsRegistry Registry { get; }
    public ServiceRegistry Services { get; }
    public HostSettingsBoard HostSettings { get; }
    public ClientSettingsBoard ClientSettings { get; }
    public NetHub Net { get; }
    public CoreLoop Loop => coreLoop;
    public GameObject RuntimeRoot => runtimeRoot;
    public int InstalledUnits { get; private set; }
    public int BoundPorts { get; private set; }

    internal void RecordUnitInstalled() => InstalledUnits++;

    internal ModuleContext(
        string moduleId,
        GameObject runtimeRoot,
        SceneLifecycle sceneLifecycle,
        ManualLogSource logger,
        SettingsRegistry registry,
        ServiceRegistry services,
        HostSettingsBoard hostSettings,
        ClientSettingsBoard clientSettings,
        NetHub net,
        CoreLoop coreLoop = null)
    {
        ModuleId = moduleId;
        this.runtimeRoot = runtimeRoot;
        this.sceneLifecycle = sceneLifecycle;
        this.coreLoop = coreLoop;
        Logger = logger;
        Registry = registry;
        Services = services;
        HostSettings = hostSettings;
        ClientSettings = clientSettings;
        Net = net;
    }

    public SettingsSection Settings(string section = null) =>
        new SettingsSection(
            Registry,
            section ?? ModuleId,
            row =>
            {
                if (row == null) return;
                ClientSetting added = ClientSettings.Add(row);
                OnTeardown(() => ClientSettings.Remove(added));
            },
            key =>
            {
                if (key == null) return;
                ClientKeySetting added = ClientSettings.AddKey(key.Label, key.Help, key.Entry, key.OnPrompt);
                OnTeardown(() => ClientSettings.Remove(added));
            },
            table =>
            {
                if (table == null) return;
                HostSettings.Add(table);
                OnTeardown(() => HostSettings.Remove(table));
            },
            entry =>
            {
                if (entry == null) return;
                Registry.RegisterHostEntry(entry);
                OnTeardown(() => Registry.UnregisterHostEntry(entry));
            },
            entry =>
            {
                if (entry == null) return;
                Registry.RegisterSwitchEntry(entry);
                OnTeardown(() => Registry.UnregisterSwitchEntry(entry));
            },
            OnTeardown);

    public T AddComponent<T>() where T : MonoBehaviour
    {
        T component = runtimeRoot.AddComponent<T>();
        components.Add(component);
        return component;
    }

    public T AddSceneService<T>(int resetOrder) where T : MonoBehaviour, ISceneService
    {
        T component = AddComponent<T>();
        sceneLifecycle.Register(ModuleId, component, resetOrder);
        return component;
    }

    public T AddRunner<T>(
        T runner,
        TickMask ticks = TickMask.Frame,
        NetRole role = NetRole.Any,
        string subsystem = null,
        int resetOrder = 50) where T : class
    {
        if (runner == null) throw new ArgumentNullException(nameof(runner));
        if (runner is ISceneService sceneService && sceneLifecycle != null)
            sceneLifecycle.Register(ModuleId, sceneService, resetOrder);
        if (coreLoop != null && ticks != TickMask.None)
            OnTeardown(coreLoop.RegisterRunner(ModuleId, runner, ticks, role, subsystem));
        return runner;
    }

    public void EveryFrame(
        Action tick,
        TickPhase phase = TickPhase.Update,
        NetRole role = NetRole.Any,
        string subsystem = null,
        string label = null)
    {
        if (tick == null || coreLoop == null) return;
        OnTeardown(coreLoop.RegisterEveryFrame(ModuleId, tick, phase, role, subsystem, label));
    }

    public void EveryFrame(
        Action<float> tick,
        TickPhase phase = TickPhase.Update,
        NetRole role = NetRole.Any,
        string subsystem = null,
        string label = null)
    {
        if (tick == null || coreLoop == null) return;
        OnTeardown(coreLoop.RegisterEveryFrame(ModuleId, tick, phase, role, subsystem, label));
    }

    public void Every(
        float intervalS,
        Action tick,
        NetRole role = NetRole.Any,
        string subsystem = null,
        bool unscaled = true,
        string label = null)
    {
        if (tick == null || coreLoop == null) return;
        OnTeardown(coreLoop.RegisterEvery(ModuleId, intervalS, tick, role, subsystem, unscaled, label));
    }

    public void BindState(Action bind, Action unbind)
    {
        bind?.Invoke();
        OnTeardown(unbind);
    }

    public void BindState(Action unbind) => OnTeardown(unbind);

    internal static Action BindSlotRaw<TPort>(
        StateSlot<TPort> slot,
        TPort provider,
        string moduleId,
        out bool overwritten,
        out string previousProvider) where TPort : class
    {
        overwritten = slot.Available &&
            (!ReferenceEquals(slot.Current, provider) || !string.Equals(slot.ProviderName, moduleId, StringComparison.Ordinal));
        previousProvider = overwritten ? slot.ProviderName : null;
        if (overwritten)
            ModLog.WarnOnce("BindPort." + slot.Name,
                $"Port '{slot.Name}' rebound from '{previousProvider}' to '{moduleId}' ({provider.GetType().Name}).");
        return slot.Bind(provider, moduleId);
    }

    public TPort BindPort<TPort>(StateSlot<TPort> slot, TPort provider) where TPort : class
    {
        if (slot == null) throw new ArgumentNullException(nameof(slot));
        if (provider == null) throw new ArgumentNullException(nameof(provider));
        string slotName = slot.Name;
        string moduleId = ModuleId;
        Action rawUnbind = BindSlotRaw(slot, provider, moduleId, out bool overwritten, out string previousProvider);
        Action unbind = () =>
        {
            bool wasCurrent = slot.Available && ReferenceEquals(slot.Current, provider);
            rawUnbind();
            if (wasCurrent && !slot.Available)
                DiagnosticTimeline.Record(DiagnosticEventKind.PortUnbound, slotName, moduleId);
        };
        try
        {
            OnTeardown(unbind);
            BoundPorts++;
            DiagnosticTimeline.Record(
                overwritten ? DiagnosticEventKind.PortOverwritten : DiagnosticEventKind.PortBound,
                slotName,
                overwritten ? previousProvider + " -> " + moduleId : moduleId);
        }
        catch
        {
            rawUnbind();
            throw;
        }
        return provider;
    }

    public PortLease<TPort> BindPortLease<TPort>(StateSlot<TPort> slot, TPort initialProvider = null) where TPort : class
    {
        if (slot == null) throw new ArgumentNullException(nameof(slot));
        var lease = new PortLease<TPort>(slot, ModuleId, () => BoundPorts++);
        OnTeardown(lease.Clear);
        if (initialProvider != null)
        {
            try { lease.Set(initialProvider); }
            catch { lease.Clear(); throw; }
        }
        return lease;
    }

    public void BindPeerAuth(Action<INetworkPlayer> handler, bool waitForSceneReady = true)
    {
        if (handler == null || Net == null) return;
        if (waitForSceneReady)
        {
            Net.ClientAuthenticated += handler;
            OnTeardown(() => Net.ClientAuthenticated -= handler);
        }
        else
        {
            Net.PeerAuthenticated += handler;
            OnTeardown(() => Net.PeerAuthenticated -= handler);
        }
    }

    public void BindPeerDisconnect(Action<INetworkPlayer> handler)
    {
        if (handler == null || Net == null) return;
        Net.PeerDisconnected += handler;
        OnTeardown(() => Net.PeerDisconnected -= handler);
    }

    public T AddMfdPage<T>(T page) where T : MfdPage
    {
        if (page == null) throw new ArgumentNullException(nameof(page));
        if (page.Log == null) page.Log = Logger;
        MfdPages.Add(page);
        OnTeardown(() =>
        {
            MfdPages.Remove(page);
            page.Reset();
        });
        return page;
    }

    public void AddService<T>(T service) where T : class
    {
        Services.Add(service);
        Type serviceType = typeof(T);
        OnTeardown(() => Services.Remove(serviceType));
    }

    public void AddMiscTab(IMiscTab tab)
    {
        if (tab == null) return;
        MiscTabRegistry.Add(tab);
        OnTeardown(() => MiscTabRegistry.Remove(tab));
    }

    public void AddRadialPage(IRadialMenuPage page)
    {
        if (page == null) return;
        RadialPageRegistry.Add(page);
        OnTeardown(() => RadialPageRegistry.Remove(page));
    }

    public void AddHangarPage(HangarPageEntry page)
    {
        if (page == null) return;
        HangarPageRegistry.Add(page);
        OnTeardown(() => HangarPageRegistry.Remove(page));
    }

    public void AddClientEffect(IClientEffect effect)
    {
        if (!FxBus.Register(effect))
            throw new InvalidOperationException("Client effect registration refused: " +
                (effect?.EffectId ?? "<null>"));
        OnTeardown(() =>
        {
            FxBus.Unregister(effect);
            effect.ReleaseFx();
        });
    }

    public void AddKey(string label, string help, ConfigEntry<KeyCode> entry, bool onPrompt = true)
    {
        if (entry == null) return;
        ClientKeySetting added = ClientSettings.AddKey(label, help, entry, onPrompt);
        OnTeardown(() => ClientSettings.Remove(added));
    }

    public void AddNetMessage<T>(
        Action<NetworkWriter, T> write,
        Func<NetworkReader, T> read,
        Action<INetworkPlayer, T> onServer = null,
        Action<INetworkPlayer, T> onClient = null)
    {
        if (Net == null) return;
        OnTeardown(Net.RegisterMessage(write, read, onServer, onClient));
    }

    public void AddHostCommand<TMsg>(
        float minIntervalS,
        Action<NetworkWriter, TMsg> write,
        Func<NetworkReader, TMsg> read,
        Action<Player, TMsg> onHost,
        string subsystem = null,
        Func<Player, TMsg, ulong> throttleKey = null,
        int throttleCapacity = 64)
    {
        if (Net == null || onHost == null) return;
        OnTeardown(NetChannels.RegisterHostCommand(
            Net,
            ModuleId + "." + typeof(TMsg).Name,
            minIntervalS,
            write,
            read,
            onHost,
            subsystem,
            throttleKey,
            throttleCapacity));
    }

    public void AddHostCommand<TMsg>(
        float minIntervalS,
        Action<NetworkWriter, TMsg> write,
        Func<NetworkReader, TMsg> read,
        Action<INetworkPlayer, Player, TMsg> onHost,
        string subsystem = null,
        Func<Player, TMsg, ulong> throttleKey = null,
        int throttleCapacity = 64)
    {
        if (Net == null || onHost == null) return;
        OnTeardown(NetChannels.RegisterHostCommand(
            Net,
            ModuleId + "." + typeof(TMsg).Name,
            minIntervalS,
            write,
            read,
            onHost,
            subsystem,
            throttleKey,
            throttleCapacity));
    }

    public void AddServerBroadcast<TMsg>(
        Action<NetworkWriter, TMsg> write,
        Func<NetworkReader, TMsg> read,
        Action<TMsg> onClient,
        string subsystem = null)
    {
        if (Net == null || onClient == null) return;
        OnTeardown(NetChannels.RegisterServerBroadcast(
            Net,
            ModuleId + "." + typeof(TMsg).Name,
            write,
            read,
            onClient,
            subsystem));
    }

    public void OnTeardown(Action action)
    {
        if (action != null) teardown.Add(action);
    }

    /// <summary>Set while the whole mod is being disposed, as opposed to a module being switched off for one mission.</summary>
    internal static bool ShuttingDown;

    /// <summary>Teardown for what the game registers only once, at start: it must outlive a mission that switches the module off.</summary>
    public void OnShutdown(Action action)
    {
        if (action != null) OnTeardown(() => { if (ShuttingDown) action(); });
    }

    internal void Rollback()
    {
        if (sceneLifecycle != null) sceneLifecycle.Unregister(ModuleId);
        if (coreLoop != null) coreLoop.UnregisterModule(ModuleId);

        for (int i = components.Count - 1; i >= 0; i--)
        {
            MonoBehaviour behaviour = components[i];
            if (behaviour == null) continue;
            try
            {
                behaviour.enabled = false;
                if (behaviour != null) behaviour.StopAllCoroutines();
            }
            catch (Exception error)
            {
                Logger.LogWarning("Module component disable failed: " + error);
            }
        }

        for (int i = teardown.Count - 1; i >= 0; i--)
        {
            try { teardown[i](); }
            catch (Exception error) { Logger.LogWarning("Module teardown failed: " + error); }
        }
        teardown.Clear();

        for (int i = components.Count - 1; i >= 0; i--)
        {
            MonoBehaviour behaviour = components[i];
            if (behaviour != null && behaviour is ISceneService sceneService)
            {
                try { sceneService.ResetForScene(); }
                catch (Exception error) { Logger.LogWarning("Module teardown reset failed: " + error); }
            }
        }

        for (int i = components.Count - 1; i >= 0; i--)
        {
            MonoBehaviour behaviour = components[i];
            if (behaviour == null) continue;
            try { UnityEngine.Object.DestroyImmediate(behaviour); }
            catch (Exception error) { Logger.LogWarning("Module component destruction failed: " + error); }
        }
        components.Clear();
        BoundPorts = 0;
        InstalledUnits = 0;
    }
}

internal sealed class PortLease<TPort> where TPort : class
{
    private readonly StateSlot<TPort> slot;
    private readonly string moduleId;
    private readonly Action onFirstBind;
    private TPort current;
    private Action rawUnbind;
    private bool counted;

    internal PortLease(StateSlot<TPort> slot, string moduleId, Action onFirstBind)
    {
        this.slot = slot ?? throw new ArgumentNullException(nameof(slot));
        this.moduleId = moduleId;
        this.onFirstBind = onFirstBind;
    }

    public void Set(TPort provider)
    {
        if (provider == null)
        {
            Clear();
            return;
        }
        if (ReferenceEquals(current, provider) &&
            slot.Available &&
            ReferenceEquals(slot.Current, provider) &&
            string.Equals(slot.ProviderName, moduleId, StringComparison.Ordinal))
        {
            return;
        }

        Action nextUnbind = ModuleContext.BindSlotRaw(slot, provider, moduleId, out bool overwritten, out string previousProvider);
        current = provider;
        rawUnbind = nextUnbind;
        if (!counted)
        {
            counted = true;
            onFirstBind?.Invoke();
        }
        DiagnosticTimeline.Record(
            overwritten ? DiagnosticEventKind.PortOverwritten : DiagnosticEventKind.PortBound,
            slot.Name,
            overwritten ? previousProvider + " -> " + moduleId : moduleId);
    }

    public void Clear()
    {
        TPort prev = current;
        Action unbind = rawUnbind;
        current = null;
        rawUnbind = null;
        if (unbind == null) return;
        bool wasCurrent = prev != null && slot.Available && ReferenceEquals(slot.Current, prev);
        unbind();
        if (wasCurrent && !slot.Available)
            DiagnosticTimeline.Record(DiagnosticEventKind.PortUnbound, slot.Name, moduleId);
    }
}
