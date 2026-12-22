using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using BepInEx.Logging;
using Mirage;
using Mirage.Serialization;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Core.Modules;

internal sealed class ModuleContext
{
    private readonly GameObject runtimeRoot;
    private readonly SceneLifecycle sceneLifecycle;
    private readonly List<Component> installedComponents = new List<Component>();
    private readonly List<Type> registeredServices = new List<Type>();
    private readonly List<HostSettingsTable> registeredHostTables = new List<HostSettingsTable>();
    private readonly List<ClientSetting> registeredClientSettings = new List<ClientSetting>();
    private readonly List<ClientKeySetting> registeredClientKeys = new List<ClientKeySetting>();
    private readonly List<ConfigEntryBase> registeredHostEntries = new List<ConfigEntryBase>();
    private readonly List<ConfigEntryBase> registeredSwitchEntries = new List<ConfigEntryBase>();
    private readonly List<IClientEffect> registeredEffects = new List<IClientEffect>();
    private readonly List<Action> teardown = new List<Action>();

    public string ModuleId { get; }
    public ManualLogSource Logger { get; }
    public SettingsRegistry Registry { get; }
    public ServiceRegistry Services { get; }
    public HostSettingsBoard HostSettings { get; }
    public ClientSettingsBoard ClientSettings { get; }
    public NetHub Net { get; }

    internal ModuleContext(
        string moduleId,
        GameObject runtimeRoot,
        SceneLifecycle sceneLifecycle,
        ManualLogSource logger,
        SettingsRegistry registry,
        ServiceRegistry services,
        HostSettingsBoard hostSettings,
        ClientSettingsBoard clientSettings,
        NetHub net)
    {
        ModuleId = moduleId;
        this.runtimeRoot = runtimeRoot;
        this.sceneLifecycle = sceneLifecycle;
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
            TrackClient,
            TrackKey,
            TrackHostTable,
            TrackHostEntry,
            TrackSwitchEntry);

    public T AddComponent<T>() where T : MonoBehaviour
    {
        T component = runtimeRoot.AddComponent<T>();
        installedComponents.Add(component);
        return component;
    }

    public T AddSceneService<T>(int resetOrder) where T : MonoBehaviour, ISceneService
    {
        T component = AddComponent<T>();
        sceneLifecycle.Register(ModuleId, component, resetOrder);
        return component;
    }

    public T AddMfdPage<T>(T page) where T : MfdPage
    {
        if (page == null) throw new ArgumentNullException(nameof(page));
        if (page.Log == null) page.Log = Logger;
        MfdPages.Add(page);
        OnTeardown(() => { MfdPages.Remove(page); page.Reset(); });
        return page;
    }

    public void AddService<T>(T service) where T : class
    {
        Services.Add(service);
        registeredServices.Add(typeof(T));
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
        registeredEffects.Add(effect);
    }

    public void AddKey(string label, string help, ConfigEntry<KeyCode> entry, bool onPrompt = true)
    {
        if (entry == null) return;
        registeredClientKeys.Add(ClientSettings.AddKey(label, help, entry, onPrompt));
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

    public void OnTeardown(Action action)
    {
        if (action != null) teardown.Add(action);
    }

    private void TrackClient(ClientSetting row)
    {
        if (row != null) registeredClientSettings.Add(ClientSettings.Add(row));
    }

    private void TrackKey(ClientKeySetting key)
    {
        if (key != null) registeredClientKeys.Add(ClientSettings.AddKey(key.Label, key.Help, key.Entry, key.OnPrompt));
    }

    private void TrackHostTable(HostSettingsTable table)
    {
        if (table == null) return;
        HostSettings.Add(table);
        registeredHostTables.Add(table);
    }

    private void TrackHostEntry(ConfigEntryBase entry)
    {
        if (entry == null) return;
        Registry.RegisterHostEntry(entry);
        registeredHostEntries.Add(entry);
    }

    private void TrackSwitchEntry(ConfigEntryBase entry)
    {
        if (entry == null) return;
        Registry.RegisterSwitchEntry(entry);
        registeredSwitchEntries.Add(entry);
    }

    internal void Rollback()
    {
        sceneLifecycle.Unregister(ModuleId);
        for (int i = teardown.Count - 1; i >= 0; i--)
        {
            try { teardown[i](); }
            catch (Exception error) { Logger.LogWarning("Module subscription teardown failed: " + error); }
        }
        teardown.Clear();

        for (int i = registeredEffects.Count - 1; i >= 0; i--)
        {
            IClientEffect effect = registeredEffects[i];
            FxBus.Unregister(effect);
            try { effect.ReleaseFx(); }
            catch (Exception error) { Logger.LogWarning("Client effect teardown failed: " + error); }
        }
        registeredEffects.Clear();

        for (int i = registeredHostTables.Count - 1; i >= 0; i--)
            HostSettings.Remove(registeredHostTables[i]);
        registeredHostTables.Clear();

        for (int i = registeredHostEntries.Count - 1; i >= 0; i--)
            Registry.UnregisterHostEntry(registeredHostEntries[i]);
        registeredHostEntries.Clear();

        for (int i = registeredSwitchEntries.Count - 1; i >= 0; i--)
            Registry.UnregisterSwitchEntry(registeredSwitchEntries[i]);
        registeredSwitchEntries.Clear();

        for (int i = registeredClientSettings.Count - 1; i >= 0; i--)
            ClientSettings.Remove(registeredClientSettings[i]);
        registeredClientSettings.Clear();

        for (int i = registeredClientKeys.Count - 1; i >= 0; i--)
            ClientSettings.Remove(registeredClientKeys[i]);
        registeredClientKeys.Clear();

        for (int i = registeredServices.Count - 1; i >= 0; i--)
            Services.Remove(registeredServices[i]);
        registeredServices.Clear();

        for (int i = installedComponents.Count - 1; i >= 0; i--)
        {
            Component component = installedComponents[i];
            if (component != null && component is MonoBehaviour behaviour)
            {
                try
                {
                    behaviour.enabled = false;
                    if (behaviour != null) behaviour.StopAllCoroutines();
                }
                catch (Exception error) { Logger.LogWarning("Module component disable failed: " + error); }
            }
        }

        for (int i = installedComponents.Count - 1; i >= 0; i--)
        {
            Component component = installedComponents[i];
            if (component != null && component is ISceneService sceneService)
            {
                try { sceneService.ResetForScene(); }
                catch (Exception error) { Logger.LogWarning("Module teardown reset failed: " + error); }
            }
        }

        for (int i = installedComponents.Count - 1; i >= 0; i--)
        {
            Component component = installedComponents[i];
            if (component == null) continue;
            try { UnityEngine.Object.DestroyImmediate(component); }
            catch (Exception error) { Logger.LogWarning("Module component destruction failed: " + error); }
        }
        installedComponents.Clear();
    }
}
