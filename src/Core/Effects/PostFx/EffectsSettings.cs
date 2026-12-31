using System;
using BepInEx.Configuration;
using UnityEngine;
using BoscaliSummer.Core.Effects.Dlss;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Core.Effects.PostFx;

internal enum NvgLook { Vanilla, WhitePhosphor, Fused }

internal sealed class CinematicSettings
{
    public ConfigEntry<bool> Enabled { get; }
    public ConfigEntry<float> Strength { get; }
    public ConfigEntry<float> Bloom { get; }
    public ConfigEntry<float> Vignette { get; }
    public ConfigEntry<float> Grain { get; }

    public CinematicSettings(SettingsSection effects)
    {
        Strength = effects.Entry("CinematicStrength", 0.50f,
            "Legacy cinematic grade strength (driven by [Effects] VisualQuality; kept for config compatibility).",
            new AcceptableValueRange<float>(0.00f, 1.00f));

        Bloom = effects.Entry("CinematicBloom", 0.35f,
            "Legacy cinematic bloom strength (driven by [Effects] VisualQuality; kept for config compatibility).",
            new AcceptableValueRange<float>(0.00f, 1.00f));

        Vignette = effects.Entry("CinematicVignette", 0.25f,
            "Legacy lens vignette strength (driven by [Effects] VisualQuality; kept for config compatibility).",
            new AcceptableValueRange<float>(0.00f, 1.00f));

        Grain = effects.Entry("CinematicGrain", 0.15f,
            "Legacy film grain strength (driven by [Effects] VisualQuality; kept for config compatibility).",
            new AcceptableValueRange<float>(0.00f, 1.00f));
    }

    internal CinematicSettings(ConfigEntry<bool> enabled, ConfigEntry<float> strength, ConfigEntry<float> bloom,
        ConfigEntry<float> vignette, ConfigEntry<float> grain)
    {
        Enabled = enabled;
        Strength = strength;
        Bloom = bloom;
        Vignette = vignette;
        Grain = grain;
    }
}

/// <summary>
/// Unified Visual Quality slider ([Effects] VisualQuality), legacy colour grade compatibility keys, building damage
/// visuals, night vision look (GAME, WHITE, FUSED), and DLSS controls.
/// </summary>
internal sealed class EffectsSettings
{
    public ConfigEntry<VisualTier> VisualQuality { get; }
    public ConfigEntry<bool> Enabled { get; }
    public CinematicSettings Cinematic { get; }
    public ConfigEntry<float> Contrast { get; }
    public ConfigEntry<float> Saturation { get; }
    public ConfigEntry<float> Temperature { get; }
    public ConfigEntry<bool> ImpactScorchEnabled { get; }
    public ConfigEntry<NvgLook> NightVisionLook { get; }

    public ConfigEntry<DlssMode> DlssMode { get; }
    public ConfigEntry<DlssModelPreset> DlssModelPreset { get; }
    public ConfigEntry<float> DlssSharpness { get; }
    public ConfigEntry<bool> DlssMipBias { get; }
    public ConfigEntry<bool> DlssNrEnabled { get; }
    public ConfigEntry<DlssNrStyleMode> DlssNrStyle { get; }
    public ConfigEntry<float> DlssNrIntensity { get; }
    public ConfigEntry<float> DlssNrLocalTone { get; }
    public ConfigEntry<float> DlssNrLocalStructure { get; }
    public ConfigEntry<bool> DlssFgEnabled { get; }
    public ConfigEntry<ReflexMode> ReflexMode { get; }

    public EffectsSettings(ModuleContext ctx)
    {
        SettingsSection effects = ctx.Settings("Effects");

        VisualQuality = effects.Entry("VisualQuality", VisualProfile.DefaultVisual,
            "Progressive visual effects quality tier (Performance, Low, Balanced, High, Ultra, Cinematic). " +
            "Controls flares, engines, contrails, vapour, canopy droplets, tree sway, terrain shading, ocean, clouds, lightning and cinematic post-FX.");

        ConfigEntry<bool> cineEntry = effects.Entry("CinematicEnabled", false,
            "Legacy cinematic grade override (driven by [Effects] VisualQuality; kept for config & SimHooks compatibility).");

        var cineBase = new CinematicSettings(effects);
        Cinematic = new CinematicSettings(cineEntry, cineBase.Strength, cineBase.Bloom, cineBase.Vignette, cineBase.Grain);

        Enabled = effects.Entry("Enabled", false,
            "Optional manual display colour grade: contrast, saturation and warmth. Leaves exposure and G-LOC untouched.");

        Contrast = effects.Entry("Contrast", 6f,
            "Contrast offset (-25 to +25) while manual Effects grade is enabled.",
            new AcceptableValueRange<float>(-25f, 25f));

        Saturation = effects.Entry("Saturation", 4f,
            "Saturation offset (-40 to +40) while manual Effects grade is enabled.",
            new AcceptableValueRange<float>(-40f, 40f));

        Temperature = effects.Entry("Temperature", 4f,
            "Warmth offset (-30 cool to +30 warm) while manual Effects grade is enabled.",
            new AcceptableValueRange<float>(-30f, 30f));

        ImpactScorchEnabled = ctx.Settings("Buildings").Entry("ImpactScorchEnabled", true,
            "Legacy building damage visuals key (driven by [Effects] VisualQuality; kept for config compatibility).");

        NightVisionLook = ctx.Settings("QoL").ClientChoice("NightVisionLook", NvgLook.WhitePhosphor,
            "Night vision look: Vanilla keeps the game's green filter; WhitePhosphor uses crisp white-phosphor with auto-gating; " +
            "Fused adds amber thermal highlights on engines and vehicles.",
            MfdStrings.Settings.NightVision, MfdStrings.Options.QoLNightVisionLookTip,
            new[] { MfdStrings.Settings.Game, MfdStrings.Settings.White, MfdStrings.Settings.Fused }, SettingsTab.Hud, "FLIGHT AIDS");

        // DLSS SR/DLAA, NR & FG integration powered by UnityRHI / UnityDLSSNR by KuanMi (MIT License) & NVIDIA NGX.
        SettingsSection dlss = ctx.Settings("Dlss");
        const string dlssSection = "DLSS & UPSCALING";

        DlssMode = dlss.ClientChoice("Mode", Dlss.DlssMode.Off,
            "NVIDIA DLSS mode on the world camera (cockpit, MFDs and HUD stay native unjittered). " + MfdStrings.SettingsUi.DlssAttribution,
            MfdStrings.Settings.DlssMode, MfdStrings.SettingsUi.TipDlssMode,
            new[]
            {
                MfdStrings.Settings.Off,
                MfdStrings.Settings.DlssDlaa,
                MfdStrings.Settings.DlssQuality,
                MfdStrings.Settings.DlssBalanced,
                MfdStrings.Settings.DlssPerformance,
                MfdStrings.Settings.DlssUltraPerf,
            },
            SettingsTab.Performance, dlssSection,
            presets: new DlssMode?[] { Dlss.DlssMode.Dlaa, Dlss.DlssMode.Quality, Dlss.DlssMode.Performance },
            gate: DlssService.GetModeGate);

        DlssModelPreset = dlss.ClientChoice("ModelPreset", Dlss.DlssModelPreset.TransformerK,
            "DLSS model preset (TransformerK = DLSS 4 default, TransformerJ = alternate, DriverDefault = NGX default). " + MfdStrings.SettingsUi.DlssAttribution,
            MfdStrings.Settings.DlssModel, MfdStrings.SettingsUi.TipDlssModel,
            new[]
            {
                MfdStrings.Settings.DlssTransformerK,
                MfdStrings.Settings.DlssTransformerJ,
                MfdStrings.Settings.DlssDriverDefault,
            },
            SettingsTab.Performance, dlssSection, gate: DlssService.GetModeGate, visible: () => DlssService.ShowSrSubSettings);

        DlssSharpness = dlss.ClientLevel("Sharpness", 0.15f,
            "HDR-safe RCAS world sharpening strength (0 = disabled, 1 = maximum).",
            0f, 1f, 0.05f, MfdStrings.Settings.DlssSharpness, MfdStrings.SettingsUi.TipDlssSharpness,
            SettingsTab.Performance, dlssSection, v => Mathf.RoundToInt(v * 100f) + "%", gate: DlssService.GetModeGate, visible: () => DlssService.ShowSrSubSettings,
            presets: new float?[] { 0.20f, 0.15f, 0.25f });

        DlssMipBias = dlss.ClientToggle("MipBias", true,
            "Apply NVIDIA-recommended negative mipmap LOD bias on world textures during DLSS upscaling.",
            MfdStrings.Settings.DlssMipBias, MfdStrings.SettingsUi.TipDlssMipBias,
            SettingsTab.Performance, dlssSection, presets: new bool?[] { true, true, true }, gate: DlssService.GetModeGate, visible: () => DlssService.ShowSrSubSettings);

        DlssNrEnabled = dlss.ClientToggle("NrEnabled", false,
            "Enable optional DLSS 5 Neural Rendering before upscaling (requires user-supplied nvngx_dlssnr.dll). " + MfdStrings.SettingsUi.DlssAttribution,
            MfdStrings.Settings.DlssNr, MfdStrings.SettingsUi.TipDlssNr,
            out ClientSettingToggle nrRow, SettingsTab.Performance, dlssSection, gate: DlssService.GetNrGate, visible: () => DlssService.ShowNrToggle);

        DlssNrStyle = dlss.ClientChoice("NrStyle", DlssNrStyleMode.Default,
            "DLSS Neural Rendering style profile (Default, Natural, Cinematic).",
            MfdStrings.Settings.DlssNrStyle, MfdStrings.SettingsUi.TipDlssNrStyle,
            new[]
            {
                MfdStrings.Settings.DlssDefault,
                MfdStrings.Settings.DlssNatural,
                MfdStrings.Settings.DlssCinematic,
            },
            SettingsTab.Performance, dlssSection, requires: nrRow, gate: DlssService.GetNrGate, visible: () => DlssService.ShowNrSubSettings);

        DlssNrIntensity = dlss.ClientLevel("NrIntensity", 0.75f,
            "DLSS Neural Rendering overall intensity (0..1).",
            0f, 1f, 0.05f, MfdStrings.Settings.DlssNrIntensity, MfdStrings.SettingsUi.TipDlssNrIntensity,
            SettingsTab.Performance, dlssSection, v => Mathf.RoundToInt(v * 100f) + "%", requires: nrRow, ringGroup: "dlss-nr", gate: DlssService.GetNrGate, visible: () => DlssService.ShowNrSubSettings);

        DlssNrLocalTone = dlss.ClientLevel("NrLocalTone", 1f,
            "DLSS Neural Rendering local tone strength (0..1).",
            0f, 1f, 0.05f, MfdStrings.Settings.DlssNrTone, MfdStrings.SettingsUi.TipDlssNrTone,
            SettingsTab.Performance, dlssSection, v => Mathf.RoundToInt(v * 100f) + "%", requires: nrRow, ringGroup: "dlss-nr", gate: DlssService.GetNrGate, visible: () => DlssService.ShowNrSubSettings);

        DlssNrLocalStructure = dlss.ClientLevel("NrLocalStructure", 1f,
            "DLSS Neural Rendering local structure strength (0..1).",
            0f, 1f, 0.05f, MfdStrings.Settings.DlssNrStructure, MfdStrings.SettingsUi.TipDlssNrStructure,
            SettingsTab.Performance, dlssSection, v => Mathf.RoundToInt(v * 100f) + "%", requires: nrRow, ringGroup: "dlss-nr", gate: DlssService.GetNrGate, visible: () => DlssService.ShowNrSubSettings);

        DlssFgEnabled = dlss.ClientToggle("FgEnabled", false,
            "Enable optional DLSS-G Frame Generation (RTX 40+, requires early swapchain proxy preload). " + MfdStrings.SettingsUi.DlssAttribution,
            MfdStrings.Settings.DlssFg, MfdStrings.SettingsUi.TipDlssFg,
            SettingsTab.Performance, dlssSection, gate: DlssService.GetFgGate, visible: () => DlssService.ShowFgToggle);

        ReflexMode = dlss.ClientChoice("ReflexMode", Dlss.ReflexMode.Off,
            "NVIDIA Reflex low latency via system nvapi64.dll (Windows x64, NVIDIA D3D11/D3D12). " +
            "Auto-enables On while DLSS-G Frame Generation is active.",
            "NVIDIA Reflex",
            "Reduces input-to-display latency via driver sleep pacing on NVIDIA GPUs (D3D11/D3D12). " +
            "Boost keeps GPU clocks higher. Hidden when unavailable.",
            new[] { MfdStrings.Settings.Off, MfdStrings.SettingsUi.On, "Boost" },
            SettingsTab.Performance, dlssSection,
            presets: new ReflexMode?[] { Dlss.ReflexMode.On, Dlss.ReflexMode.Off, Dlss.ReflexMode.Boost },
            visible: () => ReflexNative.IsAvailable);
        FxBus.SetVisualTier(VisualQuality.Value, clearLegacyOverrides: false);
        EventHandler onVisualChanged = (_, __) => FxBus.SetVisualTier(VisualQuality.Value, clearLegacyOverrides: true);
        EventHandler onCineChanged = (_, __) => FxBus.SetLegacyCinematicOverride(cineEntry.Value);
        VisualQuality.SettingChanged += onVisualChanged;
        cineEntry.SettingChanged += onCineChanged;
        ctx.OnTeardown(() =>
        {
            VisualQuality.SettingChanged -= onVisualChanged;
            cineEntry.SettingChanged -= onCineChanged;
        });
    }
}
