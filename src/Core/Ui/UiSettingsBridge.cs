using System;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Applies the panel theme, opacity, motion, hover help and sound settings to the live UI as soon as they change, and
/// supplies mission clock, local time and network role to the footer.
/// </summary>
internal sealed class UiSettingsBridge : ISceneService, IDisposable
{
    private UiSettings settings;
    private static int cachedMissionSec = -1;
    private static string cachedMissionText = "";
    private static int cachedLocalMin = -1;
    private static string cachedLocalText = "";

    public void Configure(UiSettings uiSettings)
    {
        settings = uiSettings;
        settings.AvionicsTheme.SettingChanged += OnChanged;
        settings.AvionicsReducedMotion.SettingChanged += OnChanged;
        settings.AvionicsCustomKeyHue.SettingChanged += OnChanged;
        settings.AvionicsCustomGlassHue.SettingChanged += OnChanged;
        settings.AvionicsCustomGlassTint.SettingChanged += OnChanged;
        settings.PanelClock.SettingChanged += OnChanged;
        settings.PanelHoverHelp.SettingChanged += OnChanged;
        settings.DeckOpacity.SettingChanged += OnChanged;
        settings.UiSoundVolume.SettingChanged += OnChanged;

        AvUiSound.Recorded = SfxClips.Get;
        AvUiSound.Route = source => { if (SoundManager.i != null) source.outputAudioMixerGroup = SoundManager.i.InterfaceMixer; };
        AvAmbient.Status = ReadStatus;
        AvStyleHost.ThemeChangeRequested = OnThemeRequested;
        AvTip.ChangeRequested = on => { if (settings != null) settings.PanelHoverHelp.Value = on; };
        Apply();
    }

    public void ResetForScene()
    {
        AvTip.Clear();
        AvType.ResetScene();
        cachedMissionSec = -1;
        cachedMissionText = "";
        cachedLocalMin = -1;
        cachedLocalText = "";
    }

    private void OnChanged(object sender, EventArgs e) => Apply();

    private void OnThemeRequested(AvThemeId id)
    {
        if (settings != null) settings.AvionicsTheme.Value = id;
    }

    private void Apply()
    {
        if (settings == null) return;
        int prevCustomGen = AvStyleHost.CustomGeneration;
        AvStyleHost.SetCustom(settings.AvionicsCustomKeyHue.Value,
            settings.AvionicsCustomGlassHue.Value, settings.AvionicsCustomGlassTint.Value);
        AvThemeId theme = settings.AvionicsTheme.Value;
        if (AvStyleHost.Theme != theme || AvStyleHost.FuiGeneration == 0 ||
            (prevCustomGen != AvStyleHost.CustomGeneration && theme == AvThemeId.Custom))
            AvStyleHost.SetTheme(theme);
        AvMotion.Configure(settings.AvionicsReducedMotion.Value);
        AvConsoleLook.Clock = settings.PanelClock.Value;
        AvTip.Enabled = settings.PanelHoverHelp.Value;
        if (!AvTip.Enabled) AvTip.Dismiss();
        AvConsoleLook.Opacity = settings.DeckOpacity.Value;
        AvUiSound.Volume = settings.UiSoundVolume.Value;
        AvConsoleLook.Changed();
        CommandOverlayState.NotifyAppearanceChanged();
    }

    private static string ReadStatus(int line)
    {
        switch (line)
        {
            case 0:
                if (!MissionTimeSource.TryNow(out float time)) return "";
                int sec = time < 0f ? -1 : (int)time;
                if (sec != cachedMissionSec)
                {
                    cachedMissionSec = sec;
                    cachedMissionText = "T+" + AvNum.Clock(time);
                }
                return cachedMissionText;
            case 1:
                LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
                if (level == null) return "";
                float hours = Mathf.Repeat(level.timeOfDay, 24f);
                int whole = (int)hours;
                int mins = (int)((hours - whole) * 60f);
                int key = whole * 60 + mins;
                if (key != cachedLocalMin)
                {
                    cachedLocalMin = key;
                    cachedLocalText = whole.ToString("00") + ":" + mins.ToString("00") + " LOCAL";
                }
                return cachedLocalText;
            default:
                return GameAccess.IsServer() ? "Net host" : "Net client";
        }
    }

    public void Dispose()
    {
        ScopeBus.Clear();
        if (AvAmbient.Status == (Func<int, string>)ReadStatus) AvAmbient.Status = null;
        if (AvStyleHost.ThemeChangeRequested == (Action<AvThemeId>)OnThemeRequested) AvStyleHost.ThemeChangeRequested = null;
        if (settings == null) return;
        settings.AvionicsTheme.SettingChanged -= OnChanged;
        settings.AvionicsReducedMotion.SettingChanged -= OnChanged;
        settings.AvionicsCustomKeyHue.SettingChanged -= OnChanged;
        settings.AvionicsCustomGlassHue.SettingChanged -= OnChanged;
        settings.AvionicsCustomGlassTint.SettingChanged -= OnChanged;
        settings.PanelClock.SettingChanged -= OnChanged;
        settings.PanelHoverHelp.SettingChanged -= OnChanged;
        AvTip.Clear();
        AvTip.Enabled = true;
        settings.DeckOpacity.SettingChanged -= OnChanged;
        settings.UiSoundVolume.SettingChanged -= OnChanged;
    }
}
