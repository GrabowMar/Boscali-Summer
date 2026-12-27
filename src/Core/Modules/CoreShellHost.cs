using System;
using BepInEx.Logging;
using UnityEngine;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Core.Modules;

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
    private bool panelsReleased;
    private bool disposed;

    public CoreShellHost(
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
        this.runtimeRoot = runtimeRoot != null ? runtimeRoot : throw new ArgumentNullException(nameof(runtimeRoot));
        this.sceneLifecycle = sceneLifecycle != null ? sceneLifecycle : throw new ArgumentNullException(nameof(sceneLifecycle));
        this.coreLoop = coreLoop != null ? coreLoop : throw new ArgumentNullException(nameof(coreLoop));
        this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
        if (services == null) throw new ArgumentNullException(nameof(services));
        this.hostSettings = hostSettings ?? throw new ArgumentNullException(nameof(hostSettings));
        this.clientSettings = clientSettings ?? throw new ArgumentNullException(nameof(clientSettings));
        this.coreLog = coreLog ?? throw new ArgumentNullException(nameof(coreLog));

        mfdPageHost = new MfdPageHost();
        this.sceneLifecycle.Register("core", mfdPageHost, 58);
        this.coreLoop.RegisterRunner("core", mfdPageHost, TickMask.Frame);

        if (this.settings.Intel.Enabled.Value)
        {
            var picture = new ThreatPictureService();
            threatPicture = picture;
            picture.Configure(this.settings.Intel);
            this.sceneLifecycle.Register("core", picture, 49);
            this.coreLoop.RegisterRunner("core", picture, TickMask.Frame);
            services.Add(picture);
            rootLog?.LogInfo("Intel: threat picture installed (PreWarIntel=" + this.settings.Intel.PreWarIntel.Value + ").");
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

            clientSettings.AddKey("MISC MENU KEY",
                "Toggle the MISC (ARES / EXTRAS) window directly, including when AVIONICS (tactical map extension) is turned off.",
                settings.Core.MiscMenuKey, onPrompt: true);
            MiscWindow miscWindow = runtimeRoot.AddComponent<MiscWindow>();
            miscWindow.Configure(settings.Core.MiscMenuKey);
            sceneLifecycle.Register("core", miscWindow, 59);
            // Battle saves are single player, so never on a dedicated server.
            var autosave = new BattleAutosave();
            autosave.Configure(settings.Core.AutosaveMinutes);
            coreLoop.RegisterRunner("core", autosave, TickMask.Frame);

            ModuleMetadata[] systems = offered ?? Array.Empty<ModuleMetadata>();
            MissionPrompt prompt = runtimeRoot.AddComponent<MissionPrompt>();
            prompt.Offered = systems;
            settingsPanel.Systems = systems;
            prompt.Board = clientSettings;
        }
        return ReleasePanels;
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
