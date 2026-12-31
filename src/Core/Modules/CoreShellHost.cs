using System;
using BepInEx.Logging;
using UnityEngine;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Core.Modules;

internal readonly struct CoreShellConfig
{
    public readonly GameObject RuntimeRoot;
    public readonly SceneLifecycle SceneLifecycle;
    public readonly CoreLoop CoreLoop;
    public readonly SettingsRegistry Settings;
    public readonly ServiceRegistry Services;
    public readonly HostSettingsBoard HostSettings;
    public readonly ClientSettingsBoard ClientSettings;
    public readonly ManualLogSource RootLog;
    public readonly ManualLogSource CoreLog;

    public CoreShellConfig(
        GameObject runtimeRoot,
        SceneLifecycle sceneLifecycle,
        CoreLoop coreLoop,
        SettingsRegistry settings,
        ServiceRegistry services,
        HostSettingsBoard hostSettings,
        ClientSettingsBoard clientSettings,
        ManualLogSource rootLog,
        ManualLogSource coreLog)
    {
        RuntimeRoot = runtimeRoot;
        SceneLifecycle = sceneLifecycle;
        CoreLoop = coreLoop;
        Settings = settings;
        Services = services;
        HostSettings = hostSettings;
        ClientSettings = clientSettings;
        RootLog = rootLog;
        CoreLog = coreLog;
    }
}

/// <summary>
/// Owns the non-kernel core shell services and UI panels around module loading so <see cref="BoscaliMod"/> stays
/// focused on extension graph orchestration while preserving exact HELP tab-0 and two-phase teardown ordering.
/// </summary>
internal sealed class CoreShellHost : IDisposable
{
    private readonly GameObject runtimeRoot;
    private readonly SceneLifecycle sceneLifecycle;
    private readonly CoreLoop coreLoop;
    private readonly SettingsRegistry settings;
    private readonly HostSettingsBoard hostSettings;
    private readonly ClientSettingsBoard clientSettings;
    private readonly ManualLogSource coreLog;

    private MfdPageHost mfdPageHost;
    private ThreatPictureService threatPicture;
    private IMiscTab helpTab;
    private UiSettingsBridge uiBridge;
    private SettingsMfdPanel settingsPanel;
    private MiscMfdPanel miscPanel;
    private MissionPrompt missionPrompt;
    private bool panelsReleased;
    private bool disposed;

    public CoreShellHost(in CoreShellConfig config)
    {
        runtimeRoot = config.RuntimeRoot != null ? config.RuntimeRoot : throw new ArgumentNullException(nameof(config.RuntimeRoot));
        sceneLifecycle = config.SceneLifecycle != null ? config.SceneLifecycle : throw new ArgumentNullException(nameof(config.SceneLifecycle));
        coreLoop = config.CoreLoop != null ? config.CoreLoop : throw new ArgumentNullException(nameof(config.CoreLoop));
        settings = config.Settings ?? throw new ArgumentNullException(nameof(config.Settings));
        if (config.Services == null) throw new ArgumentNullException(nameof(config.Services));
        hostSettings = config.HostSettings ?? throw new ArgumentNullException(nameof(config.HostSettings));
        clientSettings = config.ClientSettings ?? throw new ArgumentNullException(nameof(config.ClientSettings));
        coreLog = config.CoreLog ?? throw new ArgumentNullException(nameof(config.CoreLog));

        mfdPageHost = new MfdPageHost();
        sceneLifecycle.Register("core", mfdPageHost, 58);
        coreLoop.RegisterRunner("core", mfdPageHost, TickMask.Frame);

        if (settings.Intel.Enabled.Value)
        {
            var picture = new ThreatPictureService();
            threatPicture = picture;
            picture.Configure(settings.Intel);
            sceneLifecycle.Register("core", picture, 49);
            coreLoop.RegisterRunner("core", picture, TickMask.Frame);
            config.Services.Add(picture);
            config.RootLog?.LogInfo("Intel: threat picture installed (PreWarIntel=" + settings.Intel.PreWarIntel.Value + ").");
        }

        if (!Application.isBatchMode)
        {
            // Before the features load, so HELP is the first tab of the MISC window.
            KeyHints hints = this.runtimeRoot.AddComponent<KeyHints>();
            hints.Configure(this.settings, this.clientSettings);
            this.sceneLifecycle.Register("core", hints, 60);
            var tab = new HelpMiscTab(hints);
            helpTab = tab;
            MiscTabRegistry.Add(tab);
        }
    }

    public Action Attach(ModuleMetadata[] offered)
    {
        if (!Application.isBatchMode && !disposed)
        {
            var bridge = new UiSettingsBridge();
            uiBridge = bridge;
            bridge.Configure(settings.Ui);
            sceneLifecycle.Register("core", bridge, 48);

            settingsPanel = new SettingsMfdPanel(settings, hostSettings, clientSettings);
            miscPanel = new MiscMfdPanel();
            MfdPages.Add(settingsPanel);
            MfdPages.Add(miscPanel);

            clientSettings.AddKey(MfdStrings.Shell.MiscMenuKeyLabel,
                MfdStrings.Shell.MiscMenuKeyHelp,
                settings.Core.MiscMenuKey, onPrompt: true);
            MiscWindow miscWindow = runtimeRoot.AddComponent<MiscWindow>();
            miscWindow.Configure(settings.Core.MiscMenuKey);
            sceneLifecycle.Register("core", miscWindow, 59);
            // Battle saves are single player, so never on a dedicated server.
            var autosave = new BattleAutosave();
            autosave.Configure(settings.Core.AutosaveMinutes);
            coreLoop.RegisterRunner("core", autosave, TickMask.Frame);

            ModuleMetadata[] systems = offered ?? Array.Empty<ModuleMetadata>();
            missionPrompt = runtimeRoot.AddComponent<MissionPrompt>();
            missionPrompt.Offered = systems;
            settingsPanel.Systems = systems;
            missionPrompt.Board = clientSettings;
        }
        return ReleasePanels;
    }

    public void UpdateOffered(ModuleMetadata[] offered)
    {
        if (disposed) return;
        ModuleMetadata[] systems = offered ?? Array.Empty<ModuleMetadata>();
        if (missionPrompt != null) missionPrompt.Offered = systems;
        if (settingsPanel != null) settingsPanel.Systems = systems;
    }

    public void ResetPanels()
    {
        ResetPanel(settingsPanel);
        ResetPanel(miscPanel);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        ReleasePanels();

        if (mfdPageHost != null)
        {
            Cleanup("MFD host", mfdPageHost.Dispose);
            mfdPageHost = null;
        }
        if (uiBridge != null)
        {
            Cleanup("UI bridge", uiBridge.Dispose);
            uiBridge = null;
        }
        if (threatPicture != null)
        {
            Cleanup("threat picture", threatPicture.Dispose);
            threatPicture = null;
        }
        if (helpTab != null)
        {
            IMiscTab tab = helpTab;
            helpTab = null;
            Cleanup("help tab", () => MiscTabRegistry.Remove(tab));
        }
    }

    private void ReleasePanels()
    {
        if (panelsReleased) return;
        panelsReleased = true;

        if (settingsPanel != null)
        {
            Cleanup("settings listeners", settingsPanel.Release);
            MfdPages.Remove(settingsPanel);
            Cleanup("settings screen", settingsPanel.Reset);
            settingsPanel = null;
        }
        if (miscPanel != null)
        {
            MfdPages.Remove(miscPanel);
            Cleanup("miscellaneous screen", miscPanel.Reset);
            miscPanel = null;
        }
    }

    private static void ResetPanel(MfdPage page)
    {
        if (page == null) return;
        if (page.Screen != null && page.Screen.isActive)
            page.Screen.CloseScreen(page.Screen.transform.localPosition);
        page.Reset();
    }

    private void Cleanup(string stage, Action action)
    {
        try { action(); }
        catch (Exception error) { coreLog.LogError("Shutdown failed at " + stage + ": " + error); }
    }
}
