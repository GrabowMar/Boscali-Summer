using System;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

internal sealed class UiSettingsBridge : MonoBehaviour, ISceneService
{
    private UiSettings settings;
    private float jam;
    private float nextPoll;

    public void Configure(UiSettings uiSettings)
    {
        settings = uiSettings;
        settings.AvionicsTheme.SettingChanged += OnChanged;
        settings.AvionicsFxTier.SettingChanged += OnChanged;
        settings.AvionicsBlurBehind.SettingChanged += OnChanged;
        settings.AvionicsReducedMotion.SettingChanged += OnChanged;
        settings.AvionicsCustomKeyHue.SettingChanged += OnChanged;
        settings.AvionicsCustomGlassHue.SettingChanged += OnChanged;
        settings.AvionicsCustomGlassTint.SettingChanged += OnChanged;
        settings.DisplayEffects.SettingChanged += OnChanged;
        settings.DisplayAutoLight.SettingChanged += OnChanged;
        settings.DisplayGlass.SettingChanged += OnChanged;
        settings.DisplayScanlines.SettingChanged += OnChanged;
        settings.DisplayVignette.SettingChanged += OnChanged;
        settings.DisplayLife.SettingChanged += OnChanged;
        settings.PanelGrid.SettingChanged += OnChanged;
        settings.PanelOrders.SettingChanged += OnChanged;
        settings.PanelClock.SettingChanged += OnChanged;
        settings.PanelHoverHelp.SettingChanged += OnChanged;
        settings.DeckOpacity.SettingChanged += OnChanged;
        settings.UiSoundVolume.SettingChanged += OnChanged;

        AvUiSound.Recorded = SfxClips.Get;
        AvUiSound.Route = source => { if (SoundManager.i != null) source.outputAudioMixerGroup = SoundManager.i.InterfaceMixer; };
        AvFxDriver.GlitchSource = ReadGlitch;
        AvAmbient.Status = ReadStatus;
        Apply();
    }

    public void ResetForScene() => AvType.ResetScene();

    private void OnChanged(object sender, EventArgs e) => Apply();

    private void Apply()
    {
        if (settings == null) return;
        string custom = AvThemes.CustomPalette(settings.AvionicsCustomKeyHue.Value,
            settings.AvionicsCustomGlassHue.Value, settings.AvionicsCustomGlassTint.Value);
        bool customChanged = custom != AvStyleHost.CustomPalette;
        AvStyleHost.CustomPalette = custom;
        AvThemeId theme = settings.AvionicsTheme.Value;
        if (AvStyleHost.Theme != theme || AvStyleHost.FuiGeneration == 0 || (customChanged && theme == AvThemeId.Custom))
            AvStyleHost.SetTheme(theme);
        AvFxDriver.Configure(settings.AvionicsFxTier.Value, settings.AvionicsReducedMotion.Value);
        AvBlurSource.Enabled = settings.AvionicsBlurBehind.Value;
        AvDisplayGlass.Configure(
            settings.DisplayEffects.Value,
            settings.DisplayGlass.Value,
            settings.DisplayAutoLight.Value,
            settings.DisplayScanlines.Value,
            settings.DisplayVignette.Value);
        AvDisplayGlass.ConfigureLife(settings.DisplayLife.Value);
        AvConsoleLook.Grid = settings.PanelGrid.Value;
        AvConsoleLook.Orders = settings.PanelOrders.Value;
        AvConsoleLook.Clock = settings.PanelClock.Value;
        AvConsoleLook.HoverHelp = settings.PanelHoverHelp.Value;
        AvConsoleLook.Opacity = settings.DeckOpacity.Value;
        AvUiSound.Volume = settings.UiSoundVolume.Value;
        AvConsoleLook.Changed();
        CommandOverlayState.NotifyAppearanceChanged();
    }

    private float ReadGlitch()
    {
        if (Time.unscaledTime >= nextPoll)
        {
            nextPoll = Time.unscaledTime + 0.1f;
            bool jammed = GameManager.GetLocalAircraft(out Aircraft aircraft) && aircraft != null
                          && aircraft.radar is Radar radar && radar != null && radar.IsJammed();
            jam = jammed ? 1f : Mathf.Max(0f, jam - 0.25f);
        }
        return jam * 0.6f;
    }

    private static string ReadStatus(int line)
    {
        switch (line)
        {
            case 0:
                return MissionTimeSource.TryNow(out float time) ? "T+" + AvNum.Clock(time) : "";
            case 1:
                LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
                if (level == null) return "";
                float hours = Mathf.Repeat(level.timeOfDay, 24f);
                int whole = (int)hours;
                return whole.ToString("00") + ":" + ((int)((hours - whole) * 60f)).ToString("00") + " LOCAL";
            default:
                return GameAccess.IsServer() ? "NET HOST" : "NET CLIENT";
        }
    }

    private void OnDestroy()
    {
        if (AvAmbient.Status == (Func<int, string>)ReadStatus) AvAmbient.Status = null;
        if (AvFxDriver.GlitchSource == (Func<float>)ReadGlitch) AvFxDriver.GlitchSource = null;
        if (settings == null) return;
        settings.AvionicsTheme.SettingChanged -= OnChanged;
        settings.AvionicsFxTier.SettingChanged -= OnChanged;
        settings.AvionicsBlurBehind.SettingChanged -= OnChanged;
        settings.AvionicsReducedMotion.SettingChanged -= OnChanged;
        settings.AvionicsCustomKeyHue.SettingChanged -= OnChanged;
        settings.AvionicsCustomGlassHue.SettingChanged -= OnChanged;
        settings.AvionicsCustomGlassTint.SettingChanged -= OnChanged;
        settings.DisplayEffects.SettingChanged -= OnChanged;
        settings.DisplayAutoLight.SettingChanged -= OnChanged;
        settings.DisplayGlass.SettingChanged -= OnChanged;
        settings.DisplayScanlines.SettingChanged -= OnChanged;
        settings.DisplayVignette.SettingChanged -= OnChanged;
        settings.DisplayLife.SettingChanged -= OnChanged;
        settings.PanelGrid.SettingChanged -= OnChanged;
        settings.PanelOrders.SettingChanged -= OnChanged;
        settings.PanelClock.SettingChanged -= OnChanged;
        settings.PanelHoverHelp.SettingChanged -= OnChanged;
        settings.DeckOpacity.SettingChanged -= OnChanged;
        settings.UiSoundVolume.SettingChanged -= OnChanged;
    }
}
